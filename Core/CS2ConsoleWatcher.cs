using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace LJTrainer.Core
{
    public class StrafeDetail
    {
        public int StrafeIndex { get; set; }
        public float Sync { get; set; }
        public float Gain { get; set; }
        public float Loss { get; set; }
        public float MaxSpeed { get; set; }
        public float AirtimePct { get; set; }
        public float BadAngles { get; set; }
        public float Overlap { get; set; }      // Percentage (%) of strafe ticks with A+D overlap
        public float DeadAir { get; set; }      // Percentage (%) of strafe ticks with no strafe key
        public float WidthDeg { get; set; }
        public float AvgGain { get; set; }
        public float GainEff { get; set; }
        public float AngRatioAvg { get; set; }
        public float AngRatioMed { get; set; }
        public float AngRatioMax { get; set; }
    }

    public class CS2ConsoleEvent
    {
        public DateTime Timestamp { get; set; } = DateTime.Now;
        [System.Text.Json.Serialization.JsonIgnore]
        public string RawLine { get; set; } = "";
        public string PlayerNick { get; set; } = "";
        [System.Text.Json.Serialization.JsonIgnore]
        public bool IsForeignJump { get; set; } = false;

        // Jump telemetry
        public bool IsJumpStat { get; set; }
        public float Distance { get; set; }
        public float BlockDistance { get; set; } = 0f;
        public float Sync { get; set; }
        public float PreSpeed { get; set; }
        public float MaxSpeed { get; set; }
        public int Strafes { get; set; }
        public float AvgOverlap { get; set; }   // Percentage (%) of airtime
        public float AvgBadAngles { get; set; } // Percentage (%) of airtime
        public float AvgDeadAir { get; set; }   // Percentage (%) of airtime
        public float Deviation { get; set; }
        public float Airpath { get; set; }
        public float AvgWidth { get; set; }
        public float AvgGainEff { get; set; }
        public float AvgLoss { get; set; }
        public float Offset { get; set; }
        public float Height { get; set; }
        public float Crouched { get; set; }     // Air crouch fraction (first value of X/Y Crouched)
        public float CrouchedLand { get; set; } // Landing crouch fraction (second value of X/Y Crouched)
        public bool HasCrouchData { get; set; }
        public bool WReleased { get; set; }
        public bool HasWReleaseData { get; set; }
        public string ModeTag { get; set; } = "CKZ";
        public string JumpType { get; set; } = "Long Jump";
        public string JumpDirection { get; set; } = "Forwards";
        public bool IsQualityJump { get; set; }
        public bool IsPB { get; set; }

        // Per-strafe breakdown table directly from console
        public List<StrafeDetail> StrafeBreakdown { get; set; } = new();
        public string LeftKeySequence { get; set; } = "";
        public string RightKeySequence { get; set; } = "";
        public string LeftMouseSequence { get; set; } = "";
        public string RightMouseSequence { get; set; } = "";

        // Map telemetry
        public bool IsMapChange { get; set; }
        public bool IsMapFinished { get; set; }
        public string MapName { get; set; } = "";
        public string FinishTime { get; set; } = "";
        public bool IsPro { get; set; }
    }

    public static class CS2ConsoleWatcher
    {
        private static CancellationTokenSource? _cts;
        private static string _currentLogPath = "";
        private static long _lastFilePosition = 0;
        private static bool _initialScanComplete = false;

        private static CS2ConsoleEvent? _pendingJumpEvt = null;
        private static DateTime _pendingJumpLastTouchUtc = DateTime.MinValue;
        private static volatile bool _rescanRequested = false;

        private readonly struct QueuedConsoleItem
        {
            public readonly CS2ConsoleEvent? Event;
            public readonly bool IsInitialScan;
            public readonly int? DetectedRank;
            public readonly long LogPosition;
            public readonly long LogLength;

            public QueuedConsoleItem(CS2ConsoleEvent? evt, bool isInit, int? rank = null, long pos = -1, long len = -1)
            {
                Event = evt;
                IsInitialScan = isInit;
                DetectedRank = rank;
                LogPosition = pos;
                LogLength = len;
            }
        }

        private static readonly ConcurrentQueue<QueuedConsoleItem> _mainThreadQueue = new();

        public static bool IsWatching { get; private set; } = false;
        public static string ActiveLogPath => _currentLogPath;
        public static int EventsCaptured { get; private set; } = 0;
        public static string CurrentMap { get; private set; } = "";
        public static string DetectedNick { get; private set; } = "";
        public static DateTime LastActivityTime { get; private set; } = DateTime.MinValue;

        public static event Action<CS2ConsoleEvent>? OnConsoleEvent;

        private static readonly HashSet<string> _knownJumpSignatures = new();

        public static string ComputeJumpSignature(CS2ConsoleEvent j)
        {
            string nick = (j.PlayerNick ?? "").Trim().ToLowerInvariant();
            return $"{nick}_{j.JumpType}_{j.Distance:F2}_{j.Strafes}_{j.Sync:F0}_{j.PreSpeed:F0}_{j.BlockDistance:F0}";
        }

        public static void InitializeFromProfile(CybershokeKzProfile cs)
        {
            _knownJumpSignatures.Clear();
            foreach (var kvp in cs.JumpHistoryPerType)
            {
                if (kvp.Value != null)
                {
                    foreach (var j in kvp.Value)
                    {
                        _knownJumpSignatures.Add(ComputeJumpSignature(j));
                    }
                }
            }
            foreach (var j in cs.RecentJumps)
            {
                _knownJumpSignatures.Add(ComputeJumpSignature(j));
            }
        }

        // "Player jumped 269.2057 units (Block: 260) with a Long Jump" (Supports Cyrillic, Chinese, Kanji, Special Chars)
        private static readonly Regex JumpedPattern = new(
            @"^(?:\[.*?\]\s*|\{.*?\}\s*|\(.*?\)\s*)?(.+?)\s+jumped\s+([0-9]+\.[0-9]+)\s+units(?:\s*\(?(?:Block|Блок):\s*([0-9]+(?:\.[0-9]+)?)\)?)?\s+with\s+a\s+([\p{L}\w\s\-]+)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        // "CKZ | 238 Block | 8 Strafes | 55.56% AvgSync | 275.38 Pre | 344.17 Max | 30.30% AvgBadAngles | 0.00% AvgOverlap | 14.14% AvgDeadAir | JumpDirection: Forwards"
        // Also supports VNL / SKZ / KZT / Classic modes
        private static readonly Regex CkzPattern = new(
            @"(CKZ|VNL|SKZ|KZT|Classic)\s*\|(?:\s*([0-9.]+)\s*(?:Block|Блок)\s*\|)?\s*(\d+)\s*Strafes\s*\|\s*([0-9.]+)%\s*AvgSync\s*\|\s*([0-9.]+)\s*Pre\s*\|\s*([0-9.]+)\s*Max(?:\s*\|\s*([0-9.]+)%\s*AvgBadAngles)?(?:\s*\|\s*([0-9.]+)%\s*AvgOverlap)?(?:\s*\|\s*([0-9.]+)%\s*AvgDeadAir)?(?:\s*\|\s*JumpDirection:\s*(\w+))?",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        // Cybershoke Line 3: "51.40 Deviation | 1.024 Airpath | 53.37% AvgGainEff | 0.00 AvgLoss | 33.83 deg AvgWidth | -0.42 Offset | 0.00/0.00 Crouched | 55.83 Height | W"
        private static readonly Regex CkzDetailsPattern = new(
            @"(-?[0-9.]+)\s*Deviation\s*\|\s*([0-9.]+)\s*Airpath(?:\s*\|\s*([0-9.]+)%\s*AvgGainEff)?(?:\s*\|\s*(-?[0-9.]+)\s*AvgLoss)?(?:\s*\|\s*([0-9.]+)[°\u00B0\s]*AvgWidth)?(?:\s*\|\s*(-?[0-9.]+)\s*Offset)?(?:\s*\|\s*([0-9.]+)(?:/([0-9.]+))?\s*Crouched)?(?:\s*\|\s*([0-9.]+)\s*Height)?",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        // Per-strafe breakdown row:
        // "1.  79.98%  +18.75  -0.00  294.72  16.10%  20.02%  0.00%  0.00%  73.08°  1.17  70.45%  -0.24 | -0.01 | -0.50"
        private static readonly Regex StrafeRowPattern = new(
            @"^\s*(\d+)\.\s+([0-9.]+)%\s+([+\-0-9.]+)\s+([+\-0-9.]+)\s+([0-9.]+)\s+([0-9.]+)%\s+([0-9.]+)%\s+([0-9.]+)%\s+([0-9.]+)%(?:\s+([0-9.]+)[°\u00B0]?)?(?:\s+([+\-0-9.]+))?(?:\s+([0-9.]+)%)?(?:\s+([+\-0-9.]+)\s*\|\s*([+\-0-9.]+)\s*\|\s*([+\-0-9.]+))?",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        // Key / Mouse Sequences
        private static readonly Regex LeftKeyPattern = new(@"^LEFT\s+KEY\s*\|\s*(.*)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex RightKeyPattern = new(@"^RIGHT\s+KEY\s*\|\s*(.*)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex LeftMousePattern = new(@"^LEFT\s+MOUSE\s*\|\s*(.*)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex RightMousePattern = new(@"^RIGHT\s+MOUSE\s*\|\s*(.*)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        // Generic JumpStats fallback: "[JumpStats] 272.5 u | 8 str | 78% sync | Pre: 274.5"
        private static readonly Regex GenericJumpStatsPattern = new(
            @"(?:\[JumpStats\]|\[KZ\])\s*(?:Distance:\s*)?([0-9]+\.[0-9]+)\s*(?:units|u)?\s*\|\s*(\d+)\s*(?:strafes|str)?\s*\|\s*([0-9.]+)%\s*(?:sync|AvgSync)?(?:\s*\|\s*(?:Pre:\s*)?([0-9.]+))?",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        // "[Client] Map: "kz_leto""
        private static readonly Regex MapChangePattern = new(
            @"\[Client\]\s+Map:\s+""([^""]+)""",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        // Map finish
        private static readonly Regex MapFinishPattern = new(
            @"(?:finished|completed|Time:)\s*(?:map\s+)?[""']?([a-zA-Z0-9_]+)[""']?\s+(?:in\s+)?([0-9:]+\.?[0-9]*)\s*(?:\(?(pro|tp)\)?)?",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        // Server stats / rank output from chat commands (!stats, !top, !profile, !rank)
        private static readonly Regex ServerStatsPattern = new(
            @"(?:\[KZ\]|\[CYBERSHOKE\]|\[CKZ\]|Global Rank).*?(?:Rank|Top|Место|#)\s*:?\s*#?([0-9]{1,6})",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public static void StartWatching()
        {
            if (IsWatching) return;

            _currentLogPath = FindCS2ConsoleLogFile();
            _cts = new CancellationTokenSource();
            IsWatching = true;

            Task.Run(() => WatchLoop(_cts.Token));
        }

        public static void ReScanFullLogFromBeginning()
        {
            _rescanRequested = true;
        }

        public static void StopWatching()
        {
            try { _cts?.Cancel(); } catch { }
            IsWatching = false;
        }

        /// <summary>
        /// Drains all console events parsed by the background watcher onto the calling (main) thread.
        /// Ensures zero concurrent mutation of UserProfile, UI state, or Raylib AudioEngine.
        /// </summary>
        public static void ProcessMainThreadQueue(bool suppressSave = false)
        {
            bool needsSave = false;
            bool playPbSound = false;
            int processed = 0;

            while (processed < 500 && _mainThreadQueue.TryDequeue(out var item))
            {
                processed++;

                if (item.LogPosition >= 0)
                {
                    UserProfile.Instance.LastLogPosition = item.LogPosition;
                    UserProfile.Instance.LastLogLength = item.LogLength;
                }

                if (item.DetectedRank.HasValue && item.DetectedRank.Value > 0)
                {
                    UserProfile.Instance.Cybershoke.GlobalRankPosition = item.DetectedRank.Value;
                    UserProfile.Instance.Cybershoke.IsLinked = true;
                    UserProfile.Instance.Cybershoke.LastSyncTime = DateTime.Now;
                    if (!item.IsInitialScan) needsSave = true;
                }

                if (item.Event != null)
                {
                    var evt = item.Event;
                    bool changed = ApplyEventToProfile(evt, item.IsInitialScan, out bool isNewPB);
                    if (changed) needsSave = true;
                    if (isNewPB && !evt.IsForeignJump && !item.IsInitialScan) playPbSound = true;

                    if (!item.IsInitialScan)
                    {
                        OnConsoleEvent?.Invoke(evt);
                    }
                }
            }

            if (playPbSound)
            {
                AudioEngine.PlayPBSound();
            }

            if (needsSave && !suppressSave)
            {
                UserProfile.SaveAsyncDebounced();
            }
        }

        /// <summary>
        /// Standalone testable parser for a single per-strafe console breakdown row.
        /// </summary>
        public static bool TryParseStrafeRow(string line, out StrafeDetail? detail)
        {
            detail = null;
            if (string.IsNullOrWhiteSpace(line)) return false;
            var m = StrafeRowPattern.Match(line);
            if (!m.Success) return false;

            int.TryParse(m.Groups[1].Value, out int sIdx);
            float.TryParse(m.Groups[2].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out float sSync);
            float.TryParse(m.Groups[3].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out float sGain);
            float.TryParse(m.Groups[4].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out float sLoss);
            float.TryParse(m.Groups[5].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out float sMax);
            float.TryParse(m.Groups[6].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out float sAirtime);
            float.TryParse(m.Groups[7].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out float sBad);
            float.TryParse(m.Groups[8].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out float sOver);
            float.TryParse(m.Groups[9].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out float sDead);
            float.TryParse(m.Groups[10].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out float sWidth);
            float.TryParse(m.Groups[11].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out float sAvgGain);
            float.TryParse(m.Groups[12].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out float sGainEff);
            float.TryParse(m.Groups[13].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out float sAngAvg);
            float.TryParse(m.Groups[14].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out float sAngMed);
            float.TryParse(m.Groups[15].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out float sAngMax);

            detail = new StrafeDetail
            {
                StrafeIndex = Math.Max(0, sIdx - 1),
                Sync = sSync,
                Gain = sGain,
                Loss = MathF.Abs(sLoss),
                MaxSpeed = sMax,
                AirtimePct = sAirtime,
                BadAngles = sBad,
                Overlap = sOver,
                DeadAir = sDead,
                WidthDeg = sWidth,
                AvgGain = sAvgGain,
                GainEff = sGainEff,
                AngRatioAvg = sAngAvg,
                AngRatioMed = sAngMed,
                AngRatioMax = sAngMax
            };
            return true;
        }

        /// <summary>
        /// Resolves the true direction (true = Right/D, false = Left/A) for every strafe
        /// from CS2 KZ console LEFT KEY / RIGHT KEY / LEFT MOUSE / RIGHT MOUSE sequences.
        /// </summary>
        public static bool[] ResolveStrafeDirections(CS2ConsoleEvent jmp, int strafeCount)
        {
            int count = Math.Clamp(strafeCount, 1, 32);
            bool[] dirs = new bool[count];

            string lKey = jmp.LeftKeySequence ?? "";
            string rKey = jmp.RightKeySequence ?? "";
            string lMouse = jmp.LeftMouseSequence ?? "";
            string rMouse = jmp.RightMouseSequence ?? "";

            string[] lKeyToks = lKey.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            string[] rKeyToks = rKey.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            string[] lMouseToks = lMouse.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            string[] rMouseToks = rMouse.Split(' ', StringSplitOptions.RemoveEmptyEntries);

            static int CountChars(string s, char c1, char c2)
            {
                int n = 0;
                foreach (char c in s) if (c == c1 || c == c2) n++;
                return n;
            }

            // Determine fallback starting direction from earliest active tick in key or mouse streams
            bool fallbackStartRight = true;
            int firstL = lKey.IndexOfAny(new[] { 'L', 'l', 'A', 'a' });
            int firstR = rKey.IndexOfAny(new[] { 'R', 'r', 'D', 'd' });
            if (firstL >= 0 && (firstR < 0 || firstL < firstR)) fallbackStartRight = false;
            else if (firstR >= 0 && (firstL < 0 || firstR < firstL)) fallbackStartRight = true;
            else
            {
                int firstLM = lMouse.IndexOfAny(new[] { 'M', 'm' });
                int firstRM = rMouse.IndexOfAny(new[] { 'M', 'm' });
                if (firstLM >= 0 && (firstRM < 0 || firstLM < firstRM)) fallbackStartRight = false;
                else if (firstRM >= 0 && (firstLM < 0 || firstRM < firstLM)) fallbackStartRight = true;
            }

            for (int s = 0; s < count; s++)
            {
                int scoreL = 0;
                int scoreR = 0;

                if (s < lKeyToks.Length) scoreL += CountChars(lKeyToks[s], 'L', 'l') + CountChars(lKeyToks[s], 'A', 'a');
                if (s < rKeyToks.Length) scoreR += CountChars(rKeyToks[s], 'R', 'r') + CountChars(rKeyToks[s], 'D', 'd');

                if (scoreL == scoreR)
                {
                    if (s < lMouseToks.Length) scoreL += CountChars(lMouseToks[s], 'M', 'm');
                    if (s < rMouseToks.Length) scoreR += CountChars(rMouseToks[s], 'M', 'm');
                }

                if (scoreL > scoreR) dirs[s] = false;
                else if (scoreR > scoreL) dirs[s] = true;
                else dirs[s] = (s == 0) ? fallbackStartRight : !dirs[s - 1];
            }

            return dirs;
        }

        private static async Task WatchLoop(CancellationToken token)
        {
            int retrySearchTicks = 0;

            while (!token.IsCancellationRequested)
            {
                try
                {
                    if (_rescanRequested)
                    {
                        _rescanRequested = false;
                        _lastFilePosition = 0;
                        _initialScanComplete = false;
                        _pendingJumpEvt = null;
                        _currentLogPath = FindCS2ConsoleLogFile();
                    }

                    // If no file yet, retry search every ~2 seconds
                    if (string.IsNullOrEmpty(_currentLogPath) || !File.Exists(_currentLogPath))
                    {
                        if (retrySearchTicks % 20 == 0)
                        {
                            string found = FindCS2ConsoleLogFile();
                            if (!string.IsNullOrEmpty(found))
                            {
                                _currentLogPath = found;
                                _lastFilePosition = 0;
                                _initialScanComplete = false;
                                _pendingJumpEvt = null;
                            }
                        }
                        retrySearchTicks++;
                    }

                    if (!string.IsNullOrEmpty(_currentLogPath) && File.Exists(_currentLogPath))
                    {
                        using var fs = new FileStream(_currentLogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

                        if (fs.Length < _lastFilePosition)
                        {
                            // File was truncated / recreated by CS2 restart
                            _lastFilePosition = 0;
                            _pendingJumpEvt = null;
                        }

                        bool skipFirstPartialLine = false;
                        if (!_initialScanComplete)
                        {
                            var prof = UserProfile.Instance;
                            if (prof.LastLogPosition > 0 && fs.Length >= prof.LastLogPosition && prof.LastLogLength == fs.Length)
                            {
                                _lastFilePosition = prof.LastLogPosition;
                                _initialScanComplete = true;
                            }
                            else if (prof.LastLogPosition > 0 && fs.Length >= prof.LastLogPosition)
                            {
                                _lastFilePosition = prof.LastLogPosition;
                            }
                            else
                            {
                                // First launch or file rotated: only scan the newest ~1MB of log from the tail
                                _lastFilePosition = Math.Max(0, fs.Length - 1024 * 1024);
                                skipFirstPartialLine = _lastFilePosition > 0;
                            }
                        }

                        if (fs.Length > _lastFilePosition)
                        {
                            // Read raw bytes so we never advance past an incomplete (non-\n-terminated) line
                            long toRead = fs.Length - _lastFilePosition;
                            int maxChunk = (int)Math.Min(toRead, 4 * 1024 * 1024);
                            byte[] buf = new byte[maxChunk];
                            fs.Seek(_lastFilePosition, SeekOrigin.Begin);
                            int bytesRead = fs.Read(buf, 0, maxChunk);

                            // Find last newline in the chunk
                            int lastNl = -1;
                            for (int i = bytesRead - 1; i >= 0; i--)
                            {
                                if (buf[i] == (byte)'\n')
                                {
                                    lastNl = i;
                                    break;
                                }
                            }

                            if (lastNl >= 0)
                            {
                                int completeBytes = lastNl + 1;
                                string chunkText = Encoding.UTF8.GetString(buf, 0, completeBytes);
                                _lastFilePosition += completeBytes;

                                bool isInit = !_initialScanComplete;
                                string[] lines = chunkText.Split('\n');
                                int startIdx = skipFirstPartialLine ? 1 : 0;

                                for (int i = startIdx; i < lines.Length; i++)
                                {
                                    string line = lines[i].TrimEnd('\r');
                                    if (line.Length > 0)
                                    {
                                        ParseLine(line, isInit);
                                    }
                                }

                                // During initial scan, flush trailing pending event immediately
                                if (isInit && _pendingJumpEvt != null)
                                {
                                    FlushPendingJump(isInit: true);
                                }

                                _initialScanComplete = true;
                                _mainThreadQueue.Enqueue(new QueuedConsoleItem(null, isInit, null, _lastFilePosition, fs.Length));
                            }
                        }
                    }

                    // Flush a live pending jump if no additional table lines arrived for 350ms
                    if (_pendingJumpEvt != null && (DateTime.UtcNow - _pendingJumpLastTouchUtc).TotalMilliseconds >= 350.0)
                    {
                        FlushPendingJump(isInit: false);
                    }
                }
                catch { }

                try
                {
                    // High responsiveness real-time polling (100ms)
                    await Task.Delay(100, token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }

        private static void FlushPendingJump(bool isInit)
        {
            if (_pendingJumpEvt == null) return;
            var evt = _pendingJumpEvt;
            _pendingJumpEvt = null;
            LastActivityTime = DateTime.Now;
            EventsCaptured++;
            _mainThreadQueue.Enqueue(new QueuedConsoleItem(evt, isInit));
        }

        private static string StripTimestamp(string line, out DateTime parsedTime)
        {
            parsedTime = DateTime.Now;
            // CS2 format: "08/20 04:07:59 message..."
            if (line.Length >= 15 && char.IsDigit(line[0]) && line[2] == '/' && line[5] == ' ' && line[8] == ':')
            {
                if (DateTime.TryParseExact(line[..14], "MM/dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
                {
                    parsedTime = new DateTime(DateTime.Now.Year, dt.Month, dt.Day, dt.Hour, dt.Minute, dt.Second);
                }
                return line[14..].TrimStart();
            }
            return line.TrimStart();
        }

        private static void ParseLine(string rawLine, bool isInitialScan)
        {
            if (string.IsNullOrWhiteSpace(rawLine)) return;

            string line = StripTimestamp(rawLine, out DateTime lineTime);

            // 1. Map Change
            var mMap = MapChangePattern.Match(line);
            if (mMap.Success)
            {
                CurrentMap = mMap.Groups[1].Value;
                LastActivityTime = DateTime.Now;
                var evt = new CS2ConsoleEvent { RawLine = rawLine, IsMapChange = true, MapName = CurrentMap, Timestamp = lineTime };
                EventsCaptured++;
                _mainThreadQueue.Enqueue(new QueuedConsoleItem(evt, isInitialScan));
                return;
            }

            // 2. Jump line 1 ("Player jumped 269.2057 units (Block: 260) with a Long Jump")
            var mJumped = JumpedPattern.Match(line);
            if (mJumped.Success)
            {
                if (_pendingJumpEvt != null)
                {
                    FlushPendingJump(isInitialScan);
                }

                string nick = mJumped.Groups[1].Value.Trim();
                float.TryParse(mJumped.Groups[2].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out float dist);
                float blockDist = 0f;
                if (mJumped.Groups[3].Success)
                {
                    float.TryParse(mJumped.Groups[3].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out blockDist);
                }
                string jType = mJumped.Groups[4].Value.Trim();

                if (!string.IsNullOrEmpty(nick))
                {
                    DetectedNick = nick;
                }

                _pendingJumpEvt = new CS2ConsoleEvent
                {
                    RawLine = rawLine,
                    PlayerNick = nick,
                    IsJumpStat = true,
                    Distance = dist,
                    BlockDistance = blockDist,
                    JumpType = jType,
                    MapName = CurrentMap,
                    Timestamp = lineTime
                };
                _pendingJumpLastTouchUtc = DateTime.UtcNow;
                return;
            }

            // 3. CKZ / VNL / SKZ Telemetry line 2
            var mCkz = CkzPattern.Match(line);
            if (mCkz.Success)
            {
                string modeTag = mCkz.Groups[1].Value.ToUpperInvariant();
                float blockFromCkz = 0f;
                if (mCkz.Groups[2].Success)
                {
                    float.TryParse(mCkz.Groups[2].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out blockFromCkz);
                }

                int.TryParse(mCkz.Groups[3].Value, out int strafes);
                float.TryParse(mCkz.Groups[4].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out float sync);
                float.TryParse(mCkz.Groups[5].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out float pre);
                float.TryParse(mCkz.Groups[6].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out float max);
                float.TryParse(mCkz.Groups[7].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out float badAngles);
                float.TryParse(mCkz.Groups[8].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out float overlap);
                float.TryParse(mCkz.Groups[9].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out float deadAir);
                string jumpDir = mCkz.Groups[10].Value;

                var evt = _pendingJumpEvt ?? new CS2ConsoleEvent
                {
                    RawLine = rawLine,
                    IsJumpStat = true,
                    MapName = CurrentMap,
                    Timestamp = lineTime
                };

                if (_pendingJumpEvt != null)
                {
                    evt.RawLine += "\n" + rawLine;
                }

                evt.ModeTag = modeTag;
                evt.Strafes = strafes;
                evt.Sync = sync;
                evt.PreSpeed = pre;
                evt.MaxSpeed = max;
                evt.AvgBadAngles = badAngles;
                evt.AvgOverlap = overlap;
                evt.AvgDeadAir = deadAir;
                if (!string.IsNullOrEmpty(jumpDir)) evt.JumpDirection = jumpDir;
                if (blockFromCkz > 0 && evt.BlockDistance <= 0) evt.BlockDistance = blockFromCkz;

                _pendingJumpEvt = evt;
                _pendingJumpLastTouchUtc = DateTime.UtcNow;
                LastActivityTime = DateTime.Now;
                return;
            }

            // 4. CKZ Details line 3 ("-11.51 Deviation | 1.016 Airpath | 43.26% AvgGainEff | 36.61° AvgWidth ...")
            var mDetails = CkzDetailsPattern.Match(line);
            if (mDetails.Success)
            {
                float.TryParse(mDetails.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out float deviation);
                float.TryParse(mDetails.Groups[2].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out float airpath);
                float.TryParse(mDetails.Groups[3].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out float avgGainEff);
                float.TryParse(mDetails.Groups[4].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out float avgLoss);
                float.TryParse(mDetails.Groups[5].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out float avgWidth);
                float.TryParse(mDetails.Groups[6].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out float offset);
                float.TryParse(mDetails.Groups[7].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out float crouchedAir);
                float.TryParse(mDetails.Groups[8].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out float crouchedLand);
                float.TryParse(mDetails.Groups[9].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out float height);
                bool hasWInfo = line.Contains("✓ W", StringComparison.Ordinal) ||
                                line.Contains("✗ W", StringComparison.Ordinal) ||
                                line.Contains("✘ W", StringComparison.Ordinal) ||
                                line.Contains("x W", StringComparison.OrdinalIgnoreCase);
                bool wRel = hasWInfo &&
                            !line.Contains("✗", StringComparison.Ordinal) &&
                            !line.Contains("✘", StringComparison.Ordinal) &&
                            !line.Contains("x W", StringComparison.OrdinalIgnoreCase);

                var evt = _pendingJumpEvt ?? new CS2ConsoleEvent
                {
                    RawLine = rawLine,
                    IsJumpStat = true,
                    MapName = CurrentMap,
                    Timestamp = lineTime
                };

                if (_pendingJumpEvt != null)
                {
                    evt.RawLine += "\n" + rawLine;
                }

                evt.Deviation = deviation;
                evt.Airpath = airpath;
                evt.AvgGainEff = avgGainEff;
                evt.AvgLoss = MathF.Abs(avgLoss);
                evt.AvgWidth = avgWidth;
                evt.Offset = offset;
                evt.Crouched = crouchedAir;
                evt.CrouchedLand = crouchedLand;
                evt.HasCrouchData = true;
                evt.Height = height;
                evt.WReleased = wRel;
                evt.HasWReleaseData = hasWInfo;

                _pendingJumpEvt = evt;
                _pendingJumpLastTouchUtc = DateTime.UtcNow;
                LastActivityTime = DateTime.Now;
                return;
            }

            // 5. Per-strafe breakdown table row (1. 79.98% +18.75 ...)
            if (_pendingJumpEvt != null && TryParseStrafeRow(line, out var strafeDetail) && strafeDetail != null)
            {
                _pendingJumpEvt.RawLine += "\n" + rawLine;
                _pendingJumpEvt.StrafeBreakdown.Add(strafeDetail);
                _pendingJumpLastTouchUtc = DateTime.UtcNow;
                LastActivityTime = DateTime.Now;
                return;
            }

            // 6. Key / Mouse Sequences & Table Headers / Separators
            if (_pendingJumpEvt != null)
            {
                var mLK = LeftKeyPattern.Match(line);
                if (mLK.Success) { _pendingJumpEvt.RawLine += "\n" + rawLine; _pendingJumpEvt.LeftKeySequence = mLK.Groups[1].Value.Trim(); _pendingJumpLastTouchUtc = DateTime.UtcNow; LastActivityTime = DateTime.Now; return; }

                var mRK = RightKeyPattern.Match(line);
                if (mRK.Success) { _pendingJumpEvt.RawLine += "\n" + rawLine; _pendingJumpEvt.RightKeySequence = mRK.Groups[1].Value.Trim(); _pendingJumpLastTouchUtc = DateTime.UtcNow; LastActivityTime = DateTime.Now; return; }

                var mLM = LeftMousePattern.Match(line);
                if (mLM.Success) { _pendingJumpEvt.RawLine += "\n" + rawLine; _pendingJumpEvt.LeftMouseSequence = mLM.Groups[1].Value.Trim(); _pendingJumpLastTouchUtc = DateTime.UtcNow; LastActivityTime = DateTime.Now; return; }

                var mRM = RightMousePattern.Match(line);
                if (mRM.Success)
                {
                    _pendingJumpEvt.RawLine += "\n" + rawLine;
                    _pendingJumpEvt.RightMouseSequence = mRM.Groups[1].Value.Trim();
                    FlushPendingJump(isInitialScan);
                    return;
                }

                if (line.StartsWith("#.") || line.StartsWith("Sync") || line.StartsWith("Strafe") ||
                    line.StartsWith("Airtime") || line.StartsWith("---") || line.StartsWith("===") ||
                    line.StartsWith("LEFT KEY") || line.StartsWith("RIGHT KEY") ||
                    line.StartsWith("LEFT MOUSE") || line.StartsWith("RIGHT MOUSE") ||
                    string.IsNullOrWhiteSpace(line))
                {
                    _pendingJumpEvt.RawLine += "\n" + rawLine;
                    _pendingJumpLastTouchUtc = DateTime.UtcNow;
                    LastActivityTime = DateTime.Now;
                    return;
                }

                // Unrelated line arrived -> flush pending jump
                FlushPendingJump(isInitialScan);
            }

            // 7. Generic JumpStats pattern
            var mGen = GenericJumpStatsPattern.Match(line);
            if (mGen.Success)
            {
                float.TryParse(mGen.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out float dist);
                int.TryParse(mGen.Groups[2].Value, out int strafes);
                float.TryParse(mGen.Groups[3].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out float sync);
                float.TryParse(mGen.Groups[4].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out float pre);

                var evt = new CS2ConsoleEvent
                {
                    RawLine = rawLine,
                    IsJumpStat = true,
                    Distance = dist,
                    Strafes = strafes,
                    Sync = sync,
                    PreSpeed = pre,
                    MapName = CurrentMap,
                    Timestamp = lineTime
                };

                LastActivityTime = DateTime.Now;
                EventsCaptured++;
                _mainThreadQueue.Enqueue(new QueuedConsoleItem(evt, isInitialScan));
                return;
            }

            // 8. Map Finish
            var mFinish = MapFinishPattern.Match(line);
            if (mFinish.Success)
            {
                var evt = new CS2ConsoleEvent
                {
                    RawLine = rawLine,
                    IsMapFinished = true,
                    MapName = mFinish.Groups[1].Value,
                    FinishTime = mFinish.Groups[2].Value,
                    IsPro = !mFinish.Groups[3].Value.Equals("tp", StringComparison.OrdinalIgnoreCase),
                    Timestamp = lineTime
                };
                LastActivityTime = DateTime.Now;
                EventsCaptured++;
                _mainThreadQueue.Enqueue(new QueuedConsoleItem(evt, isInitialScan));
                return;
            }

            // 9. Server Rank / Stats Output (from !stats, !top, !profile in chat)
            var mRank = ServerStatsPattern.Match(line);
            if (mRank.Success && int.TryParse(mRank.Groups[1].Value, out int rk) && rk > 0)
            {
                _mainThreadQueue.Enqueue(new QueuedConsoleItem(null, isInitialScan, rk));
            }
        }

        private static readonly HashSet<string> _dumpedForeignSignatures = new();
        private static readonly string ProJumpDumpPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "pro_jumps_dump.txt");

        public static bool IsEliteStudyJump(string jumpType, float dist)
        {
            return CybershokeKzProfile.NormalizeJumpType(jumpType) switch
            {
                "Long Jump"      => dist >= 284.0f,
                "Weird Jump"     => dist >= 290.0f,
                "Multi Bunnyhop" => dist >= 296.0f,
                "Bunnyhop"       => dist >= 292.0f,
                "Ladder Jump"    => dist >= 190.0f,
                "Ladderhop"      => dist >= 276.0f,
                "Jumpbug"        => dist >= 284.0f,
                _                => dist >= 286.0f
            };
        }

        private static void TryDumpEliteForeignJump(CS2ConsoleEvent evt, string sig)
        {
            if (!IsEliteStudyJump(evt.JumpType, evt.Distance)) return;
            if (!_dumpedForeignSignatures.Add(sig)) return;

            try
            {
                string blkPart = evt.BlockDistance > 0 ? $" | Block {evt.BlockDistance:F0}" : "";
                string mapPart = !string.IsNullOrEmpty(evt.MapName) ? $" | Map: {evt.MapName}" : "";
                string body = !string.IsNullOrWhiteSpace(evt.RawLine)
                    ? evt.RawLine.TrimEnd()
                    : $"{evt.PlayerNick} jumped {evt.Distance:F4} units with a {evt.JumpType} ({evt.Strafes} str, {evt.Sync:F1}% sync, Pre {evt.PreSpeed:F1}, Max {evt.MaxSpeed:F1})";

                string entry = $"=== [{evt.Timestamp:dd.MM.yyyy HH:mm:ss}] {evt.PlayerNick} | {evt.JumpType} ({evt.JumpDirection}) | {evt.Distance:F2}u{blkPart}{mapPart} ==={Environment.NewLine}{body}{Environment.NewLine}{Environment.NewLine}";
                File.AppendAllText(ProJumpDumpPath, entry, Encoding.UTF8);
            }
            catch { }
        }

        public static bool IsPlayerMatch(string jumpNick, string myNick)
        {
            if (string.IsNullOrWhiteSpace(jumpNick)) return true;
            if (string.IsNullOrWhiteSpace(myNick) || myNick == "CS2_Player" || myNick == "Player" || CybershokeKzProfile.IsBogusNickToken(myNick))
                return false;

            string cleanJump = CS2ConfigImporter.SanitizeNick(Regex.Replace(jumpNick, @"^\[.*?\]|\{.*?\}|\(.*?\)", "").Trim());
            string cleanMy = CS2ConfigImporter.SanitizeNick(Regex.Replace(myNick, @"^\[.*?\]|\{.*?\}|\(.*?\)", "").Trim());
            if (string.IsNullOrWhiteSpace(cleanJump) || string.IsNullOrWhiteSpace(cleanMy)) return false;

            if (string.Equals(cleanJump, cleanMy, StringComparison.OrdinalIgnoreCase)) return true;

            string simJump = cleanJump.Replace(" ", "").Replace("_", "").Replace(".", "");
            string simMy = cleanMy.Replace(" ", "").Replace("_", "").Replace(".", "");
            if (string.Equals(simJump, simMy, StringComparison.OrdinalIgnoreCase)) return true;

            return false;
        }

        private static bool ApplyEventToProfile(CS2ConsoleEvent evt, bool isInitialScan, out bool isNewPB)
        {
            isNewPB = false;
            var prof = UserProfile.Instance;
            var cs = prof.Cybershoke;

            if (evt.IsJumpStat && evt.Distance > 140.0f)
            {
                string sig = ComputeJumpSignature(evt);
                if (_knownJumpSignatures.Contains(sig))
                {
                    return false;
                }

                string targetNick = (!string.IsNullOrWhiteSpace(cs.CybershokeNick) &&
                                     cs.CybershokeNick != "CS2_Player" &&
                                     cs.CybershokeNick != "Player" &&
                                     !CybershokeKzProfile.IsBogusNickToken(cs.CybershokeNick))
                    ? cs.CybershokeNick
                    : DetectedNick;

                bool hasTargetNick = !string.IsNullOrWhiteSpace(targetNick) &&
                                     targetNick != "CS2_Player" &&
                                     targetNick != "Player" &&
                                     !CybershokeKzProfile.IsBogusNickToken(targetNick);

                bool isMe = string.IsNullOrEmpty(evt.PlayerNick) ||
                            !hasTargetNick ||
                            IsPlayerMatch(evt.PlayerNick, targetNick);

                evt.IsForeignJump = !isMe;

                if (isMe || AppConfig.Instance.RecordSpectatorJumpsToProfile)
                {
                    if (isMe && !string.IsNullOrEmpty(evt.PlayerNick) && !hasTargetNick && !CybershokeKzProfile.IsBogusNickToken(evt.PlayerNick))
                    {
                        cs.CybershokeNick = evt.PlayerNick;
                    }

                    _knownJumpSignatures.Add(sig);
                    isNewPB = cs.ProcessJump(evt, isInitialScan);
                    return true;
                }
                else
                {
                    // Foreign / spectator jump: never pollute user's profile or PBs!
                    // Keep elite study-worthy jumps (LJ 284+, WJ 290+, MBH 296+, etc.) in pro_jumps_dump.txt.
                    _knownJumpSignatures.Add(sig);
                    cs.ForeignJumpsFiltered++;
                    TryDumpEliteForeignJump(evt, sig);
                    return false;
                }
            }

            if (evt.IsMapFinished)
            {
                if (evt.IsPro) cs.MapsCompletedPro++;
                else cs.MapsCompletedTp++;
                cs.IsLinked = true;
                cs.LastSyncTime = DateTime.Now;
                return true;
            }

            return false;
        }

        public static string FindCS2GameDirectory()
        {
            if (!OperatingSystem.IsWindows()) return "";

            // 1. Check currently running cs2.exe process path (disposing all Process handles)
            System.Diagnostics.Process[]? procs = null;
            try
            {
                procs = System.Diagnostics.Process.GetProcessesByName("cs2");
                if (procs.Length > 0 && procs[0].MainModule?.FileName is string procPath)
                {
                    string? cur = Path.GetDirectoryName(procPath);
                    while (!string.IsNullOrEmpty(cur))
                    {
                        if (File.Exists(Path.Combine(cur, "game", "csgo", "console.log")) ||
                            Directory.Exists(Path.Combine(cur, "game", "csgo")))
                        {
                            return cur;
                        }
                        cur = Path.GetDirectoryName(cur);
                    }
                }
            }
            catch { }
            finally
            {
                if (procs != null)
                {
                    foreach (var p in procs)
                    {
                        try { p.Dispose(); } catch { }
                    }
                }
            }

            // 2. Check Steam Registry Keys
            string[] registryPaths = { @"Software\Valve\Steam", @"SOFTWARE\WOW6432Node\Valve\Steam", @"SOFTWARE\Valve\Steam" };
            foreach (var rPath in registryPaths)
            {
                try
                {
                    using var key = Registry.CurrentUser.OpenSubKey(rPath) ?? Registry.LocalMachine.OpenSubKey(rPath);
                    if (key?.GetValue("SteamPath") is string steamPath)
                    {
                        steamPath = steamPath.Replace('/', '\\');
                        string p1 = Path.Combine(steamPath, "steamapps", "common", "Counter-Strike Global Offensive");
                        if (Directory.Exists(p1)) return p1;

                        string vdfPath = Path.Combine(steamPath, "steamapps", "libraryfolders.vdf");
                        if (File.Exists(vdfPath))
                        {
                            foreach (var line in File.ReadAllLines(vdfPath))
                            {
                                var m = Regex.Match(line, "\"path\"\\s+\"([^\"]+)\"");
                                if (m.Success)
                                {
                                    string libPath = m.Groups[1].Value.Replace("\\\\", "\\").Replace('/', '\\');
                                    string cs2Path = Path.Combine(libPath, "steamapps", "common", "Counter-Strike Global Offensive");
                                    if (Directory.Exists(cs2Path)) return cs2Path;
                                }
                            }
                        }
                    }
                }
                catch { }
            }

            // 3. Scan all available drives for standard Steam library folders
            try
            {
                foreach (var drive in DriveInfo.GetDrives())
                {
                    if (!drive.IsReady) continue;
                    string d = drive.RootDirectory.FullName.TrimEnd('\\');

                    string[] candidates = {
                        $@"{d}\SteamLibrary\steamapps\common\Counter-Strike Global Offensive",
                        $@"{d}\Program Files (x86)\Steam\steamapps\common\Counter-Strike Global Offensive",
                        $@"{d}\Program Files\Steam\steamapps\common\Counter-Strike Global Offensive",
                        $@"{d}\Steam\steamapps\common\Counter-Strike Global Offensive",
                        $@"{d}\Games\SteamLibrary\steamapps\common\Counter-Strike Global Offensive",
                        $@"{d}\Games\Steam\steamapps\common\Counter-Strike Global Offensive",
                        $@"{d}\SteamGames\steamapps\common\Counter-Strike Global Offensive",
                    };

                    foreach (var p in candidates)
                    {
                        if (Directory.Exists(p)) return p;
                    }
                }
            }
            catch { }

            return "";
        }

        public static string FindCS2ConsoleLogFile()
        {
            if (!string.IsNullOrEmpty(AppConfig.Instance.CustomConsoleLogPath) && File.Exists(AppConfig.Instance.CustomConsoleLogPath))
            {
                return AppConfig.Instance.CustomConsoleLogPath;
            }

            string gameDir = FindCS2GameDirectory();
            if (string.IsNullOrEmpty(gameDir)) return "";

            string[] candidates =
            {
                Path.Combine(gameDir, "game", "csgo", "console.log"),
                Path.Combine(gameDir, "game", "csgo", "conlog.txt"),
                Path.Combine(gameDir, "game", "csgo", "console.txt"),
                Path.Combine(gameDir, "csgo", "console.log"),
                Path.Combine(gameDir, "csgo", "conlog.txt"),
            };

            foreach (var c in candidates)
            {
                if (File.Exists(c)) return c;
            }

            string defaultExpected = Path.Combine(gameDir, "game", "csgo", "console.log");
            if (Directory.Exists(Path.Combine(gameDir, "game", "csgo")))
            {
                return defaultExpected;
            }

            return "";
        }
    }
}
