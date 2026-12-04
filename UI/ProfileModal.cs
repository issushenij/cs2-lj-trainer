using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Raylib_cs;
using LJTrainer.Core;

namespace LJTrainer.UI
{
    public class ProfileModal
    {
        public bool IsOpen { get; set; } = false;
        private int _activeTab = 1; // 1 = Records & Live, 3 = PB History, 2 = KZ Maps, 0 = Analytics & 2D

        public void SetActiveTab(int tab) => _activeTab = tab;
        public void OpenPBHistory(string jumpType, int category, int dirFilter)
        {
            _selectedPbHistoryJumpType = string.IsNullOrEmpty(jumpType) ? "All" : jumpType;
            _pbHistoryCategory = Math.Clamp(category, 0, 1);
            _pbDirFilter = Math.Clamp(dirFilter, 0, 2);
            _pbHistoryScrollY = 0f;
            _activeTab = 3;
        }

        // Steam Avatar Texture cache
        private Texture2D? _avatarTexture = null;
        private bool _avatarAttempted = false;
        private string _lastLoadedAvatarSid = "";
        private bool _steamIdentityChecked = false;
        private string _cachedSteamNick = "";

        // Rank History Modal & Embedded PB History Tab state
        private bool _showRankHistoryModal = false;
        private float _pbHistoryScrollY = 0f;
        private string _selectedPbHistoryJumpType = "All";
        private int _pbHistoryCategory = 0; // 0 = Distance PBs (separate), 1 = Block PBs (separate)

        // Raw Console Log Inspection Modal
        private bool _showLogModal = false;
        private string _selectedLogTitle = "";
        private string _selectedLogContent = "";
        private List<StrafeDetail>? _selectedLogBreakdown = null;
        private (string Label, string Value)[] _selectedLogStats = Array.Empty<(string, string)>();
        private bool _showRawConsoleLog = false;
        private double _logCopiedUntil = -10.0;
        private float _logTableScrollY = 0f;
        private float _logRawScrollY = 0f;

        // Nickname & manual sync popup state
        private bool _isEditingNick = false;
        private string _nickBuffer = "";
        private string _rankBuffer = "";
        private string _importStatusMsg = "";
        private double _importStatusTime = 0;
        private int _activeInputIndex = 0;

        // Filter & scroll states
        private int _pbDirFilter = 0; // 0 = FWD, 1 = SW, 2 = BW
        private float _mapsScrollY = 0f;
        private float _rankHistoryScrollY = 0f;

        // Maps table search, filter & cache state
        private string _mapSearchQuery = "";
        private bool _isSearchingMaps = false;
        private int _mapSortMode = 0; // 0 = Points desc, 1 = Rank asc, 2 = Time asc, 3 = Attempts desc, 4 = Name asc
        private bool _filterOnlyTop100 = false;
        private List<KzMapRecord> _cachedSortedMaps = new();
        private string _lastMapFilterKey = "";
        private int _lastMapSourceCount = -1;

        // Analytics graph state (Per Jump Type!)
        private string _selectedGraphJumpType = "Long Jump";
        private int _graphMetric = 0; // 0 = Distance (Units), 1 = Sync (%), 2 = Pre-Speed (u/s), 3 = Overlap (%)
        private int _graphSampleSize = 20; // 10, 20, 50, 100 jumps sample size
        private int _selectedTrajectoryJumpIndex = -2; // -2 = Auto-follow freshest jump, -1 = Average ghost, -3 = Dedicated PB, 0..N = specific jump

        // Public modal/input state helpers for Program.cs hotkey routing
        public bool IsTextInputActive => IsOpen && (_isSearchingMaps || _isEditingNick);
        public bool HasActiveSubModal => _showLogModal || _showRankHistoryModal || _isEditingNick;

        public void HandleEscape()
        {
            if (_showLogModal) { _showLogModal = false; _logTableScrollY = 0f; _logRawScrollY = 0f; }
            else if (_showRankHistoryModal) { _showRankHistoryModal = false; }
            else if (_isEditingNick) { _isEditingNick = false; }
            else if (_isSearchingMaps) { _isSearchingMaps = false; }
            else
            {
                IsOpen = false;
                UserProfile.Save();
            }
        }

        public void Cleanup()
        {
            if (_avatarTexture.HasValue && _avatarTexture.Value.Id > 0)
            {
                try { Raylib.UnloadTexture(_avatarTexture.Value); } catch { }
                _avatarTexture = null;
            }
            _avatarAttempted = false;
            _lastLoadedAvatarSid = "";
        }

        // Tab transition animation state
        private float _tabTransitionProgress = 1.0f;

        // Progressive Console Path & Graph Drawing Animation
        private float _trajectoryDrawProgress = 1.0f;
        private int _lastAnimJumpIndex = -999;
        private string _lastAnimJumpType = "";
        private float _graphDrawProgress = 1.0f;
        private int _lastAnimMetric = -1;
        private string _lastAnimGraphJumpType = "";

        public void OnJumpCaptured(CS2ConsoleEvent evt)
        {
            if (!evt.IsJumpStat || evt.Distance <= 140f) return;
            string norm = CybershokeKzProfile.NormalizeJumpType(evt.JumpType);
            _selectedGraphJumpType = norm;
            _selectedTrajectoryJumpIndex = -2; // Follow freshest jump only inside trajectory tab
            _trajectoryDrawProgress = 0.0f;
            _graphDrawProgress = 0.0f;
            // Stay on current tab (do not force switch if user is browsing PBs or Maps)
        }

        public Texture2D? AvatarTexture => _avatarTexture;

        public void EnsureAvatarLoaded(string steamId64, string? nick = null)
        {
            // Never hammer Windows Registry / disk every frame when SteamID cannot be found
            if (_avatarAttempted && (string.IsNullOrEmpty(steamId64) || _lastLoadedAvatarSid == steamId64)) return;

            string? targetSid = !string.IsNullOrEmpty(steamId64) ? steamId64 : CS2ConfigImporter.DetectLocalSteamId64(nick);
            _avatarAttempted = true;
            if (string.IsNullOrEmpty(targetSid)) return;

            if (_lastLoadedAvatarSid == targetSid && _avatarTexture.HasValue && _avatarTexture.Value.Id > 0) return;

            if (_avatarTexture.HasValue && _avatarTexture.Value.Id > 0)
            {
                Raylib.UnloadTexture(_avatarTexture.Value);
                _avatarTexture = null;
            }

            _lastLoadedAvatarSid = targetSid;

            try
            {
                var searchPaths = new List<string>();
                if (OperatingSystem.IsWindows())
                {
                    try
                    {
                        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
                        if (key?.GetValue("SteamPath") is string regPath && !string.IsNullOrEmpty(regPath))
                        {
                            searchPaths.Add(Path.Combine(regPath.Replace('/', '\\'), "config", "avatarcache", $"{targetSid}.png"));
                        }
                    }
                    catch { }
                }
                searchPaths.Add($@"C:\Program Files (x86)\Steam\config\avatarcache\{targetSid}.png");
                searchPaths.Add($@"C:\Program Files\Steam\config\avatarcache\{targetSid}.png");
                searchPaths.Add($@"C:\Steam\config\avatarcache\{targetSid}.png");
                searchPaths.Add(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, $"{targetSid}.png"));

                foreach (var p in searchPaths)
                {
                    if (File.Exists(p))
                    {
                        var img = Raylib.LoadImage(p);
                        if (img.Width > 0)
                        {
                            Raylib.ImageResize(ref img, 80, 80);
                            _avatarTexture = Raylib.LoadTextureFromImage(img);
                            Raylib.SetTextureFilter(_avatarTexture.Value, TextureFilter.Bilinear);
                            Raylib.UnloadImage(img);
                            return;
                        }
                    }
                }
            }
            catch { }
        }

        public void DrawProfileAvatarIcon(int cx, int cy, int size, Color fallbackColor)
        {
            var cs = UserProfile.Instance.Cybershoke;
            string? nick = !string.IsNullOrEmpty(cs.CybershokeNick) && cs.CybershokeNick != "Player" ? cs.CybershokeNick : null;
            EnsureAvatarLoaded(cs.SteamId64, nick);

            if (_avatarTexture.HasValue && _avatarTexture.Value.Id > 0)
            {
                var tex = _avatarTexture.Value;
                int fullSize = Math.Max(18, (int)(26 * Math.Clamp(AppConfig.Instance.UiScale, 0.8f, 1.5f)));
                int x = cx - fullSize / 2;
                int y = cy - fullSize / 2;

                Raylib.DrawTexturePro(
                    tex,
                    new Rectangle(0, 0, tex.Width, tex.Height),
                    new Rectangle(x, y, fullSize, fullSize),
                    Vector2.Zero, 0f, Color.White);

                Raylib.DrawRectangleLines(x, y, fullSize, fullSize, new Color(Theme.NeonCyan.R, Theme.NeonCyan.G, Theme.NeonCyan.B, (byte)160));
                Raylib.DrawCircle(x + fullSize - 4, y + fullSize - 4, 3.0f, Theme.NeonGreen);
            }
            else
            {
                Theme.DrawProfileIcon(cx, cy, size, fallbackColor);
            }
        }

        public void Draw(int screenWidth, int screenHeight)
        {
            if (!IsOpen) return;

            MapImageCache.UpdateMainThread();

            var cfg = AppConfig.Instance;
            var prof = UserProfile.Instance;
            var cs = prof.Cybershoke;
            float scale = Math.Clamp(cfg.UiScale, 0.85f, 1.35f);
            float hdrS = MathF.Min(scale, 1.2f);
            float dt = Math.Clamp(Raylib.GetFrameTime(), 0.001f, 0.05f);

            // Resolve local Steam identity ONCE (never call Windows Registry / disk scans per frame!)
            if (!_steamIdentityChecked)
            {
                _steamIdentityChecked = true;
                if (string.IsNullOrEmpty(cs.CybershokeNick) || cs.CybershokeNick == "Player" || cs.CybershokeNick == "CS2_Player")
                {
                    string? detected = CS2ConfigImporter.DetectLocalSteamPersonaName();
                    if (!string.IsNullOrEmpty(detected)) cs.CybershokeNick = detected;
                }
                if (string.IsNullOrEmpty(cs.SteamId64))
                {
                    string? detectedSid = CS2ConfigImporter.DetectLocalSteamId64(cs.CybershokeNick);
                    if (!string.IsNullOrEmpty(detectedSid)) cs.SteamId64 = detectedSid;
                }
                _cachedSteamNick = !string.IsNullOrEmpty(cs.CybershokeNick) ? cs.CybershokeNick : "Player";
                EnsureAvatarLoaded(cs.SteamId64, _cachedSteamNick);
            }

            string myNick = !string.IsNullOrEmpty(cs.CybershokeNick) ? cs.CybershokeNick : (_cachedSteamNick.Length > 0 ? _cachedSteamNick : "Player");
            bool isModalActive = HasActiveSubModal;
            bool inputActive = !isModalActive && !Theme.InputBlocked;

            Theme.GetChromeMetrics(out _, out _, out int topChromeH, out int bottomBarH);
            int pad = 10;
            int wsX = pad;
            int wsY = topChromeH + 8;
            int wsW = Math.Max(600, screenWidth - pad * 2);
            int wsH = Math.Max(340, screenHeight - topChromeH - bottomBarH - 16);

            // =========================================================================
            // COMPACT VGUI2 PROFILE HEADER STRIP
            // =========================================================================
            int headerH = (int)(48 * hdrS);
            Theme.DrawVguiOutset(wsX, wsY, wsW, headerH, Theme.BgPanel);

            // 1. Left: Player Avatar & Steam Identity
            int avSize = (int)(34 * hdrS);
            int avX = wsX + 8;
            int avY = wsY + (headerH - avSize) / 2;

            Theme.DrawVguiInset(avX - 1, avY - 1, avSize + 2, avSize + 2, Theme.BgDeepWell);
            if (_avatarTexture.HasValue && _avatarTexture.Value.Id > 0)
            {
                Raylib.DrawTexturePro(
                    _avatarTexture.Value,
                    new Rectangle(0, 0, _avatarTexture.Value.Width, _avatarTexture.Value.Height),
                    new Rectangle(avX, avY, avSize, avSize),
                    Vector2.Zero, 0f, Color.White);
            }
            else
            {
                string initial = !string.IsNullOrEmpty(myNick) ? myNick[..1].ToUpper() : "P";
                int iw = Theme.MeasureText(initial, 14);
                Theme.DrawText(initial, avX + (avSize - iw) / 2, avY + (avSize - Theme.GetScaledFontSize(14)) / 2, 14, Theme.NeonCyan);
            }

            int nameX = avX + avSize + 10;
            int maxLeftW = Math.Min((int)(230 * hdrS), wsW / 3);
            string dispNick = Theme.TruncateText(myNick, maxLeftW, 13, true);
            Theme.DrawDisplayText(dispNick, nameX, wsY + headerH / 2 - (int)(13 * hdrS), 13, Theme.TextWhite);

            string sidStr = !string.IsNullOrEmpty(cs.SteamId64)
                ? Loc.T($"Steam: {cs.SteamId64} [Linked]", $"Steam: {cs.SteamId64} [Связан]")
                : Loc.T("Steam: [Not Linked]", "Steam: [Не привязан]");
            Theme.DrawText(Theme.TruncateText(sidStr, maxLeftW, 8), nameX, wsY + headerH / 2 + (int)(4 * hdrS), 8,
                !string.IsNullOrEmpty(cs.SteamId64) ? Theme.NeonGreen : Theme.NeonOrange);

            int leftTotalW = (nameX - wsX) + maxLeftW + 8;

            // 2. Right: Edit & Sync VGUI2 buttons
            int btnH = (int)(26 * hdrS);
            int btnY = wsY + (headerH - btnH) / 2;
            int syncBtnW = (int)(86 * hdrS);
            int editBtnW = (int)(74 * hdrS);

            int syncBtnX = wsX + wsW - 10 - syncBtnW;
            string syncLbl = CybershokeWebSync.IsSyncing ? "..." : Loc.T("Sync", "Синхр.");
            if (Theme.DrawButton(syncBtnX, btnY, syncBtnW, btnH, syncLbl, CybershokeWebSync.IsSyncing, 9, enabled: inputActive && !CybershokeWebSync.IsSyncing))
            {
                CybershokeWebSync.StartAutoSync(cs.SteamId64, (ok, msg) =>
                {
                    _importStatusMsg = ok ? msg : $"{Loc.T("Error", "Ошибка")}: {msg}";
                    _importStatusTime = Raylib.GetTime();
                });
            }

            int editBtnX = syncBtnX - editBtnW - 6;
            if (Theme.DrawButton(editBtnX, btnY, editBtnW, btnH, Loc.T("Edit", "Изм."), false, 9, enabled: inputActive))
            {
                _nickBuffer = cs.CybershokeNick ?? "";
                _rankBuffer = cs.KzPosition > 0 ? cs.KzPosition.ToString() : "";
                _activeInputIndex = 0;
                _isEditingNick = true;
            }

            // 3. Center: 3 Sunken VGUI2 Quick Stats Badges (KZ Rank, Points, KZ Maps)
            int availMidW = (editBtnX - (wsX + leftTotalW)) - 12;
            if (availMidW > 210)
            {
                int badgeH = (int)(34 * hdrS);
                int badgeY = wsY + (headerH - badgeH) / 2;

                int kzPos = cs.KzPosition;
                string posStr = kzPos > 0 ? $"#{kzPos}" : "---";
                string ptsStr = cs.KzPoints > 0 ? Loc.T($"{cs.KzPoints:N0} pts", $"{cs.KzPoints:N0} очк.") : "---";
                string mapsStr = cs.CompletedMaps.Count > 0 ? $"{cs.CompletedMaps.Count}" : "---";

                int badgeCount = 3;
                int badgeGap = (int)(8 * hdrS);
                int badgeW = Math.Clamp((availMidW - (badgeCount - 1) * badgeGap) / badgeCount, (int)(92 * hdrS), (int)(150 * hdrS));
                int curBx = wsX + leftTotalW + (availMidW - (badgeW * badgeCount + (badgeCount - 1) * badgeGap)) / 2;

                if (DrawHeaderBadge(ref curBx, badgeY, badgeW, badgeH, badgeGap, Loc.T("KZ Rank", "KZ Ранг"), posStr, Theme.NeonGold, clickable: inputActive && kzPos > 0))
                {
                    _showRankHistoryModal = true;
                }

                DrawHeaderBadge(ref curBx, badgeY, badgeW, badgeH, badgeGap, Loc.T("Points", "Очки"), ptsStr, Theme.NeonCyan, clickable: false);
                DrawHeaderBadge(ref curBx, badgeY, badgeW, badgeH, badgeGap, Loc.T("KZ Maps", "KZ Карты"), mapsStr, Theme.NeonGreen, clickable: false);
            }

            // =========================================================================
            // VGUI2 OVERLAPPING FOLDER SUB-TABS + SHEET
            // =========================================================================
            int subTabY = wsY + headerH + 6;
            int subTabH = (int)(26 * hdrS);
            int sheetY = subTabY + subTabH - 1;
            int sheetH = Math.Max(220, (wsY + wsH) - sheetY);

            // Draw outer VGUI2 sheet first so active tab merges cleanly into it
            // In OLED Mono, use a single crisp horizontal line under tabs (zero double/triple nested borders!)
            if (Theme.IsFlatOled)
            {
                Raylib.DrawLine(wsX, sheetY, wsX + wsW, sheetY, Theme.Border);
            }
            else
            {
                Theme.DrawVguiOutset(wsX, sheetY, wsW, sheetH, Theme.BgDark);
                SvgIconManager.DrawKreedzWatermark(wsX + 1, sheetY + 1, wsW - 2, sheetH - 2);
            }

            _tabTransitionProgress = MathF.Min(1.0f, _tabTransitionProgress + dt * 8.5f);

            (int TabId, string Label)[] profileTabs =
            {
                (1, Loc.T("1. Records & Live", "1. Рекорды и лента")),
                (3, Loc.T("2. PB History", "2. История рекордов")),
                (2, Loc.T("3. KZ Maps", "3. KZ Карты")),
                (0, Loc.T("4. Analytics & 2D", "4. Аналитика и 2D"))
            };

            int curTabX = wsX + 6;
            for (int t = 0; t < profileTabs.Length; t++)
            {
                var tab = profileTabs[t];
                int tw = Math.Max((int)(134 * hdrS), Theme.MeasureText(tab.Label, 10) + 22);
                if (Theme.DrawVguiTab(curTabX, subTabY, tw, subTabH, tab.Label, _activeTab == tab.TabId, 10, enabled: inputActive))
                {
                    if (_activeTab != tab.TabId)
                    {
                        _activeTab = tab.TabId;
                        _tabTransitionProgress = 0.0f;
                    }
                }
                curTabX += tw + (Theme.IsFlatOled ? 4 : 2);
            }

            if (Raylib.GetTime() - _importStatusTime < 5.0 && !string.IsNullOrEmpty(_importStatusMsg))
            {
                int statX = curTabX + 12;
                int statAvail = (wsX + wsW - 8) - statX;
                if (statAvail > 80)
                {
                    Color statCol = _importStatusMsg.Contains("Error", StringComparison.OrdinalIgnoreCase) || _importStatusMsg.Contains("Ошибка", StringComparison.OrdinalIgnoreCase)
                        ? Theme.NeonRed : Theme.NeonGreen;
                    string sText = Theme.TruncateText(_importStatusMsg, statAvail, 9);
                    Theme.DrawText(sText, statX, subTabY + (subTabH - Theme.GetScaledFontSize(9)) / 2, 9, statCol);
                }
            }

            // =========================================================================
            // ACTIVE TAB CONTENT RENDERER
            // =========================================================================
            int contentX = wsX + 10;
            int contentY = sheetY + 10;
            int contentW = wsW - 20;
            int contentH = Math.Max(180, sheetH - 20);

            if (_activeTab == 1)
            {
                DrawJumpPBsAndTelemetryTab(contentX, contentY, contentW, contentH, scale, prof, inputActive);
            }
            else if (_activeTab == 3)
            {
                DrawPBHistoryTab(contentX, contentY, contentW, contentH, scale, prof, inputActive);
            }
            else if (_activeTab == 2)
            {
                DrawKzMapsLeaderboardTab(contentX, contentY, contentW, contentH, scale, prof, inputActive);
            }
            else
            {
                try
                {
                    DrawDeepAnalyticsTab(contentX, contentY, contentW, contentH, scale, prof, inputActive);
                }
                catch (Exception ex)
                {
                    Theme.DrawVguiInset(contentX, contentY, contentW, contentH, Theme.BgDeepWell);
                    Theme.DrawText(Loc.T($"Analytics render error: {ex.Message}", $"Ошибка отображения аналитики: {ex.Message}"), contentX + 20, contentY + 28, 11, Theme.NeonRed);
                    Theme.DrawText(Loc.T("Data is collected in the background. Perform a jump in CS2 or the trainer.", "Данные собираются в фоне. Выполните прыжок в CS2 или в тренере."), contentX + 20, contentY + 52, 9, Theme.TextDim);
                }
            }
        }

        public void DrawActiveSubModals(int screenWidth, int screenHeight)
        {
            if (!IsOpen || !HasActiveSubModal) return;

            var prof = UserProfile.Instance;
            float scale = Math.Clamp(AppConfig.Instance.UiScale, 0.85f, 1.35f);

            if (_showRankHistoryModal)
            {
                DrawRankHistoryChainModal(screenWidth, screenHeight, scale, prof);
            }

            if (_showLogModal)
            {
                DrawConsoleLogModal(screenWidth, screenHeight, scale);
            }

            if (_isEditingNick)
            {
                DrawNickEditModal(screenWidth, screenHeight, scale, prof);
            }
        }

        // Public helper for --dump-screens visual verification of Jump Telemetry modal
        public void OpenFirstRecordLogForTest()
        {
            var hist = UserProfile.Instance.Cybershoke.GetBlockPBHistory("Bunnyhop", "FWD");
            if (hist.Count > 0) OpenConsoleLogForRecord(hist[0]);
        }

        public void CloseAllSubModals()
        {
            _showLogModal = false;
            _showRankHistoryModal = false;
            _isEditingNick = false;
        }

        private string GetActiveDirCode() => _pbDirFilter switch
        {
            1 => "SW",
            2 => "BW",
            _ => "FWD"
        };

        private void OpenConsoleLogForRecord(PBHistoryRecord rec)
        {
            _showLogModal = true;
            _logTableScrollY = 0f;
            _logRawScrollY = 0f;
            _logCopiedUntil = -10.0;
            string dirTag = rec.GetResolvedDirection();
            string blockTitle = rec.BlockDistance > 0 ? Loc.T($" [Block {rec.BlockDistance:F0}]", $" [Блок {rec.BlockDistance:F0}]") : "";
            _selectedLogTitle = $"{rec.GetBaseJumpType()} [{dirTag}]{blockTitle} — {rec.Distance:F2}u ({rec.TimestampStr})";
            _selectedLogContent = !string.IsNullOrEmpty(rec.RawConsoleLog)
                ? rec.RawConsoleLog
                : $"[CS2 Console] {rec.Distance:F4} units | {rec.Strafes} str | {rec.Sync:F1}% sync | {rec.PreSpeed:F1} pre | {rec.MaxSpeed:F1} max\nMap: {rec.MapName}\nDeviation: {rec.Deviation:F2} | Airpath: {rec.Airpath:F3}\nOverlap: {rec.AvgOverlap:F1}% | Bad Angles: {rec.AvgBadAngles:F1}%";
            _selectedLogBreakdown = rec.StrafeBreakdown;
            _showRawConsoleLog = (_selectedLogBreakdown == null || _selectedLogBreakdown.Count == 0);
            _selectedLogStats = BuildLogStats(rec.PreSpeed, rec.MaxSpeed, rec.Sync, rec.AvgOverlap, rec.AvgBadAngles, rec.Airpath, rec.Deviation);
        }

        private void OpenConsoleLogForJump(CS2ConsoleEvent jmp)
        {
            _showLogModal = true;
            _logTableScrollY = 0f;
            _logRawScrollY = 0f;
            _logCopiedUntil = -10.0;
            string blockTitle = jmp.BlockDistance > 0 ? Loc.T($" [Block {jmp.BlockDistance:F0}]", $" [Блок {jmp.BlockDistance:F0}]") : "";
            _selectedLogTitle = $"{jmp.JumpType}{blockTitle} — {jmp.Distance:F2}u";
            _selectedLogContent = !string.IsNullOrEmpty(jmp.RawLine)
                ? jmp.RawLine
                : $"[CS2 Console] {jmp.Distance:F4} units | {jmp.Strafes} str | {jmp.Sync:F1}% sync | {jmp.PreSpeed:F1} pre | {jmp.MaxSpeed:F1} max\nMap: {jmp.MapName}\nDeviation: {jmp.Deviation:F2} | Airpath: {jmp.Airpath:F3}\nOverlap: {jmp.AvgOverlap:F1}% | Bad Angles: {jmp.AvgBadAngles:F1}%";
            _selectedLogBreakdown = jmp.StrafeBreakdown;
            _showRawConsoleLog = (_selectedLogBreakdown == null || _selectedLogBreakdown.Count == 0);
            _selectedLogStats = BuildLogStats(jmp.PreSpeed, jmp.MaxSpeed, jmp.Sync, jmp.AvgOverlap, jmp.AvgBadAngles, jmp.Airpath, jmp.Deviation);
        }

        private static (string Label, string Value)[] BuildLogStats(float pre, float max, float sync, float ovl, float bad, float airpath, float dev)
        {
            return new[]
            {
                ("PRE", pre > 0 ? $"{pre:F1}" : "---"),
                ("MAX", max > 0 ? $"{max:F1}" : "---"),
                ("SYNC", sync > 0 ? $"{sync:F1}%" : "---"),
                ("OVERLAP", $"{ovl:F1}%"),
                ("BAD ANG", $"{bad:F1}%"),
                ("AIRPATH", airpath > 0 ? $"{airpath:F3}" : "---"),
                ("DEV", $"{dev:F1}")
            };
        }

        // =========================================================================
        // TAB 2 (EMBEDDED): CLEAN PB HISTORY TABLE (STRICT DISTANCE vs BLOCK SPLIT)
        // =========================================================================
        private void DrawPBHistoryTab(int x, int y, int w, int h, float scale, UserProfile prof, bool inputActive = true)
        {
            var cs = prof.Cybershoke;
            float uiS = MathF.Min(scale, 1.25f);
            Vector2 mouse = inputActive ? Raylib.GetMousePosition() : new Vector2(-99999, -99999);
            string dirCode = GetActiveDirCode();
            bool isBlockCat = (_pbHistoryCategory == 1);

            // No extra intermediate wrapper box (eliminates triple nested border!)
            // Row 1: Category Split [Distance PBs | Block PBs]  +  Direction Split [FWD | SW | BW]  +  Right Summary
            int pad = Theme.IsFlatOled ? 2 : 6;
            int bar1Y = y + 4;
            int btnH = (int)(24 * uiS);
            int cx = x + pad;

            string catDistLbl = Loc.T("Distance PBs", "Рекорды в длину");
            string catBlkLbl = Loc.T("Block PBs", "Рекорды на блоках");
            int catW = Math.Max((int)(122 * uiS), Math.Max(Theme.MeasureText(catDistLbl, 9), Theme.MeasureText(catBlkLbl, 9)) + 20);

            if (Theme.DrawButton(cx, bar1Y, catW, btnH, catDistLbl, _pbHistoryCategory == 0, 9, enabled: inputActive))
            {
                _pbHistoryCategory = 0;
                _pbHistoryScrollY = 0f;
            }
            cx += catW + 3;

            if (Theme.DrawButton(cx, bar1Y, catW, btnH, catBlkLbl, _pbHistoryCategory == 1, 9, enabled: inputActive))
            {
                _pbHistoryCategory = 1;
                _pbHistoryScrollY = 0f;
            }
            cx += catW + 14;

            // Direction filter [FWD] [SW] [BW]
            string[] dirLabels = { Loc.T("FWD", "Обычн."), Loc.T("SW", "Боком"), Loc.T("BW", "Спиной") };
            int dirW = (int)(54 * uiS);
            foreach (var dl in dirLabels) dirW = Math.Max(dirW, Theme.MeasureText(dl, 9) + 14);
            for (int d = 0; d < 3; d++)
            {
                if (Theme.DrawButton(cx, bar1Y, dirW, btnH, dirLabels[d], _pbDirFilter == d, 9, enabled: inputActive))
                {
                    _pbDirFilter = d;
                    _pbHistoryScrollY = 0f;
                }
                cx += dirW + 3;
            }

            // Strictly separated and sorted history list (LARGEST VALUE ALWAYS AT INDEX 0!)
            var history = isBlockCat
                ? cs.GetBlockPBHistory(_selectedPbHistoryJumpType, dirCode)
                : cs.GetDistancePBHistory(_selectedPbHistoryJumpType, dirCode);

            // Right summary readout
            int rightLimit = x + w - pad;
            if (rightLimit - cx > 120)
            {
                string summary;
                if (history.Count == 0)
                {
                    summary = Loc.T("0 records", "0 записей");
                }
                else if (isBlockCat)
                {
                    var top = history[0];
                    summary = Loc.T(
                        $"Best: {top.BlockDistance:F0} blk ({top.Distance:F2}u)  |  {history.Count} records",
                        $"Лучший: блок {top.BlockDistance:F0} ({top.Distance:F2}u)  |  записей: {history.Count}");
                }
                else
                {
                    var top = history[0];
                    summary = Loc.T(
                        $"Best: {top.Distance:F2}u  |  {history.Count} records",
                        $"Лучший: {top.Distance:F2}u  |  записей: {history.Count}");
                }
                string truncSum = Theme.TruncateText(summary, rightLimit - cx - 8, 9);
                int sw = Theme.MeasureText(truncSum, 9);
                Theme.DrawText(truncSum, rightLimit - sw, bar1Y + (btnH - Theme.GetScaledFontSize(9)) / 2, 9, Theme.NeonCyan);
            }

            // Row 2: Discipline filter pills [All | LJ | BH | MBH | WJ | LAD | LBH | JB]
            int bar2Y = bar1Y + btnH + 7;
            int pillH = (int)(22 * uiS);
            int px = x + pad;
            int allW = Math.Max((int)(52 * uiS), Theme.MeasureText(Loc.T("All", "Все"), 8) + 18);
            if (Theme.DrawButton(px, bar2Y, allW, pillH, Loc.T("All", "Все"), _selectedPbHistoryJumpType == "All", 8, enabled: inputActive))
            {
                _selectedPbHistoryJumpType = "All";
                _pbHistoryScrollY = 0f;
            }
            px += allW + 3;

            foreach (var jt in CybershokeKzProfile.StandardJumpTypes)
            {
                var (_, sc, _) = CybershokeKzProfile.GetJumpTypeMeta(jt);
                int jtW = Math.Max((int)(46 * uiS), Theme.MeasureText(sc, 8) + 16);
                if (Theme.DrawButton(px, bar2Y, jtW, pillH, sc, _selectedPbHistoryJumpType == jt, 8, enabled: inputActive))
                {
                    _selectedPbHistoryJumpType = jt;
                    _pbHistoryScrollY = 0f;
                }
                px += jtW + 3;
            }

            // Table Header
            int tblX = x + pad;
            int tblW = w - pad * 2;
            int tblHeadY = bar2Y + pillH + 8;
            int tblHeadH = (int)(24 * uiS);
            Theme.DrawVguiOutset(tblX, tblHeadY, tblW, tblHeadH, Theme.BgPanelHeader);

            // Proportional columns for Distance vs Block mode
            int[] cw;
            string[] headers;
            if (isBlockCat)
            {
                float[] pcts = { 0.04f, 0.13f, 0.13f, 0.10f, 0.08f, 0.05f, 0.06f, 0.06f, 0.16f, 0.12f, 0.07f };
                cw = new int[pcts.Length];
                for (int c = 0; c < pcts.Length; c++) cw[c] = (int)((tblW - 14) * pcts[c]);
                headers = new[]
                {
                    "#",
                    Loc.T("Discipline", "Дисциплина"),
                    Loc.T("Block PB", "Блок PB"),
                    Loc.T("Distance", "Дистанция"),
                    Loc.T("Gain", "Прирост"),
                    Loc.T("Str", "Стр"),
                    Loc.T("Sync", "Синхр"),
                    Loc.T("Pre", "Пре"),
                    Loc.T("Map", "Карта"),
                    Loc.T("Date", "Дата"),
                    Loc.T("Log", "Лог")
                };
            }
            else
            {
                float[] pcts = { 0.04f, 0.14f, 0.16f, 0.09f, 0.05f, 0.06f, 0.06f, 0.06f, 0.15f, 0.12f, 0.07f };
                cw = new int[pcts.Length];
                for (int c = 0; c < pcts.Length; c++) cw[c] = (int)((tblW - 14) * pcts[c]);
                headers = new[]
                {
                    "#",
                    Loc.T("Discipline", "Дисциплина"),
                    Loc.T("Distance PB", "Дистанция PB"),
                    Loc.T("Gain", "Прирост"),
                    Loc.T("Str", "Стр"),
                    Loc.T("Sync", "Синхр"),
                    Loc.T("Pre", "Пре"),
                    Loc.T("Max", "Макс"),
                    Loc.T("Map", "Карта"),
                    Loc.T("Date", "Дата"),
                    Loc.T("Log", "Лог")
                };
            }

            int hx = tblX + 8;
            int hty = tblHeadY + (tblHeadH - Theme.GetScaledFontSize(8)) / 2;
            for (int c = 0; c < headers.Length; c++)
            {
                Theme.DrawText(Theme.TruncateText(headers[c], Math.Max(14, cw[c] - 4), 8), hx, hty, 8, Theme.TextMuted);
                hx += cw[c];
            }

            // Table Body
            int listY = tblHeadY + tblHeadH + 1;
            int listH = Math.Max(60, (y + h - 10) - listY);
            Theme.DrawVguiInset(tblX, listY, tblW, listH, Theme.BgDeepWell);

            if (history.Count == 0)
            {
                string emptyTitle = isBlockCat
                    ? Loc.T("No Block PBs recorded for this filter", "Рекорды на блоках для этого фильтра отсутствуют")
                    : Loc.T("No Distance PBs recorded for this filter", "Рекорды в длину для этого фильтра отсутствуют");
                string emptySub = Loc.T(
                    "Perform jumps on a CS2 KZ server with -condebug enabled — records are sorted highest-first automatically.",
                    "Выполняйте прыжки на сервере CS2 KZ с параметром -condebug — рекорды автоматически сохраняются по убыванию.");
                int etw = Theme.MeasureText(emptyTitle, 11);
                int esw = Theme.MeasureText(emptySub, 9);
                int midY = listY + listH / 2 - 16;
                Theme.DrawText(emptyTitle, tblX + (tblW - etw) / 2, midY, 11, Theme.TextMuted);
                Theme.DrawText(emptySub, tblX + (tblW - esw) / 2, midY + 20, 9, Theme.TextDim);
                return;
            }

            // Track highest record per discipline (so when viewing "All", each discipline's #1 PB gets a clean PB tag)
            var bestPerType = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            int rowH = (int)(32 * uiS);
            int totalH = history.Count * rowH;
            float maxScroll = Math.Max(0, totalH - (listH - 4));

            if (inputActive && mouse.X >= tblX && mouse.X <= tblX + tblW && mouse.Y >= listY && mouse.Y <= listY + listH)
            {
                _pbHistoryScrollY -= Raylib.GetMouseWheelMove() * 42f;
                _pbHistoryScrollY = Math.Clamp(_pbHistoryScrollY, 0f, maxScroll);
            }

            int scrollReserve = maxScroll > 0 ? 8 : 0;
            Theme.BeginClip(tblX + 1, listY + 1, tblW - 2 - scrollReserve, listH - 2);

            for (int i = 0; i < history.Count; i++)
            {
                var rec = history[i];
                string baseType = rec.GetBaseJumpType();
                bool isTopPbForType = bestPerType.Add(baseType);

                int ry = listY + 2 + i * rowH - (int)_pbHistoryScrollY;
                if (ry + rowH < listY - 4 || ry > listY + listH + 4) continue;

                bool rowHover = inputActive && Theme.IsPointInActiveClip(mouse) &&
                                mouse.X >= tblX + 2 && mouse.X <= tblX + tblW - 2 - scrollReserve &&
                                mouse.Y >= ry && mouse.Y <= ry + rowH - 1;

                Color rowBg = rowHover
                    ? Theme.BgButtonHover
                    : (i % 2 == 0
                        ? Theme.BgDeepWell
                        : (Theme.IsFlatOled ? new Color((byte)10, (byte)10, (byte)10, (byte)255) : new Color(Theme.BgRecessed.R, Theme.BgRecessed.G, Theme.BgRecessed.B, (byte)110)));

                Raylib.DrawRectangle(tblX + 1, ry, tblW - 2 - scrollReserve, rowH - 1, rowBg);
                Raylib.DrawLine(tblX + 1, ry + rowH - 1, tblX + tblW - 2 - scrollReserve, ry + rowH - 1,
                    Theme.IsFlatOled ? new Color((byte)22, (byte)22, (byte)22, (byte)255) : new Color(Theme.Border.R, Theme.Border.G, Theme.Border.B, (byte)90));

                if (isTopPbForType)
                {
                    Raylib.DrawRectangle(tblX + 1, ry, 2, rowH - 1, Theme.NeonCyan);
                }

                var (tName, sCode, _) = CybershokeKzProfile.GetJumpTypeMeta(baseType);
                int rx = tblX + 8;
                int ty9 = ry + (rowH - Theme.GetScaledFontSize(9)) / 2;
                int ty8 = ry + (rowH - Theme.GetScaledFontSize(8)) / 2;
                int tyVal = ry + (rowH - Theme.GetScaledFontSize(11)) / 2;

                // Col 0: # or PB tag
                if (isTopPbForType)
                    Theme.DrawText("PB", rx, ty8, 8, Theme.NeonGold);
                else
                    Theme.DrawText($"{i + 1}", rx, ty8, 8, Theme.TextDim);
                rx += cw[0];

                // Col 1: Discipline
                string dispType = Theme.TruncateText($"{sCode}  {tName}", cw[1] - 6, 9);
                Theme.DrawText(dispType, rx, ty9, 9, isTopPbForType ? Theme.TextWhite : Theme.TextMuted);
                rx += cw[1];

                if (isBlockCat)
                {
                    // Col 2: Block PB
                    var (bTier, _, bCol, _) = GetBlockTier(baseType, rec.BlockDistance);
                    Color valCol = Theme.IsFlatOled ? (isTopPbForType ? Theme.TextWhite : Theme.TextMuted) : (isTopPbForType ? bCol : Theme.TextWhite);
                    Color tierCol = Theme.IsFlatOled ? Theme.TextDim : bCol;
                    string blkTxt = Loc.T($"{rec.BlockDistance:F0} blk", $"блок {rec.BlockDistance:F0}");
                    Theme.DrawDisplayText(blkTxt, rx, tyVal, 11, valCol);
                    int bw = Theme.MeasureDisplayText(blkTxt, 11);
                    if (bTier != "NORMAL" && cw[2] - bw > 34)
                    {
                        Theme.DrawText(Theme.TruncateText(bTier, cw[2] - bw - 8, 7), rx + bw + 5, ry + (rowH - Theme.GetScaledFontSize(7)) / 2, 7, tierCol);
                    }
                    rx += cw[2];

                    // Col 3: Jump Distance on that block
                    Theme.DrawText($"{rec.Distance:F2}u", rx, ty9, 9, Theme.TextWhite);
                    rx += cw[3];

                    // Col 4: Block Gain
                    string gainTxt = rec.BlockDelta > 0.01f
                        ? $"+{rec.BlockDelta:F0}"
                        : (rec.PreviousBlock <= 0f ? Loc.T("First", "Первый") : "---");
                    Theme.DrawText(gainTxt, rx, ty8, 8, rec.BlockDelta > 0.01f ? Theme.NeonGreen : Theme.TextDim);
                    rx += cw[4];

                    // Col 5: Str
                    Theme.DrawText($"{rec.Strafes}", rx, ty9, 9, Theme.TextWhite);
                    rx += cw[5];

                    // Col 6: Sync
                    Color syncCol = rec.Sync >= 80 ? Theme.NeonGreen : (rec.Sync >= 65 ? Theme.TextWhite : Theme.NeonOrange);
                    Theme.DrawText($"{rec.Sync:F0}%", rx, ty9, 9, syncCol);
                    rx += cw[6];

                    // Col 7: Pre
                    Theme.DrawText(rec.PreSpeed > 0 ? $"{rec.PreSpeed:F0}" : "---", rx, ty9, 9, Theme.TextMuted);
                    rx += cw[7];

                    // Col 8: Map
                    string mapStr = !string.IsNullOrEmpty(rec.MapName) ? rec.MapName : "---";
                    Theme.DrawText(Theme.TruncateText(mapStr, cw[8] - 6, 8), rx, ty8, 8, Theme.TextMuted);
                    rx += cw[8];

                    // Col 9: Date
                    Theme.DrawText(Theme.TruncateText(rec.TimestampStr, cw[9] - 6, 8), rx, ty8, 8, Theme.TextDim);
                    rx += cw[9];
                }
                else
                {
                    // Col 2: Distance PB
                    var (dTier, _, dCol, _) = GetKzTier(baseType, rec.Distance);
                    Color valCol = Theme.IsFlatOled ? (isTopPbForType ? Theme.TextWhite : Theme.TextMuted) : (isTopPbForType ? dCol : Theme.TextWhite);
                    Color tierCol = Theme.IsFlatOled ? Theme.TextDim : dCol;
                    string distTxt = $"{rec.Distance:F2}u";
                    Theme.DrawDisplayText(distTxt, rx, tyVal, 11, valCol);
                    int dw = Theme.MeasureDisplayText(distTxt, 11);
                    if (dTier != "NORMAL" && cw[2] - dw > 34)
                    {
                        Theme.DrawText(Theme.TruncateText(dTier, cw[2] - dw - 8, 7), rx + dw + 5, ry + (rowH - Theme.GetScaledFontSize(7)) / 2, 7, tierCol);
                    }
                    rx += cw[2];

                    // Col 3: Distance Gain
                    string gainTxt = rec.Delta > 0.01f
                        ? $"+{rec.Delta:F2}u"
                        : (rec.PreviousDistance <= 0f ? Loc.T("First", "Первый") : "---");
                    Theme.DrawText(gainTxt, rx, ty8, 8, rec.Delta > 0.01f ? Theme.NeonGreen : Theme.TextDim);
                    rx += cw[3];

                    // Col 4: Str
                    Theme.DrawText($"{rec.Strafes}", rx, ty9, 9, Theme.TextWhite);
                    rx += cw[4];

                    // Col 5: Sync
                    Color syncCol = rec.Sync >= 80 ? Theme.NeonGreen : (rec.Sync >= 65 ? Theme.TextWhite : Theme.NeonOrange);
                    Theme.DrawText($"{rec.Sync:F0}%", rx, ty9, 9, syncCol);
                    rx += cw[5];

                    // Col 6: Pre
                    Theme.DrawText(rec.PreSpeed > 0 ? $"{rec.PreSpeed:F0}" : "---", rx, ty9, 9, Theme.TextMuted);
                    rx += cw[6];

                    // Col 7: Max
                    Theme.DrawText(rec.MaxSpeed > 0 ? $"{rec.MaxSpeed:F0}" : "---", rx, ty9, 9, Theme.TextMuted);
                    rx += cw[7];

                    // Col 8: Map
                    string mapStr = !string.IsNullOrEmpty(rec.MapName) ? rec.MapName : "---";
                    Theme.DrawText(Theme.TruncateText(mapStr, cw[8] - 6, 8), rx, ty8, 8, Theme.TextMuted);
                    rx += cw[8];

                    // Col 9: Date
                    Theme.DrawText(Theme.TruncateText(rec.TimestampStr, cw[9] - 6, 8), rx, ty8, 8, Theme.TextDim);
                    rx += cw[9];
                }

                // Final Col: Clean Log button (also clicking anywhere on the row opens log!)
                int logBtnW = Math.Clamp(cw[^1] - 4, 40, 68);
                int logBtnH = Math.Max(18, rowH - 10);
                int logBtnY = ry + (rowH - logBtnH) / 2;
                bool logBtnClicked = Theme.DrawButton(rx, logBtnY, logBtnW, logBtnH, Loc.T("Log", "Лог"), false, 8, enabled: inputActive);
                if (logBtnClicked || (rowHover && Raylib.IsMouseButtonPressed(MouseButton.Left)))
                {
                    OpenConsoleLogForRecord(rec);
                }
            }

            Theme.EndClip();

            if (maxScroll > 0)
            {
                int sbX = tblX + tblW - 7;
                int sbY = listY + 2;
                int sbH = listH - 4;
                float thumbPct = Math.Clamp((float)listH / Math.Max(1, totalH), 0.14f, 1.0f);
                int thumbH = Math.Max(20, (int)(sbH * thumbPct));
                int thumbY = sbY + (int)((sbH - thumbH) * (_pbHistoryScrollY / maxScroll));
                Raylib.DrawRectangle(sbX, sbY, 5, sbH, Theme.BgRecessed);
                Raylib.DrawRectangle(sbX, thumbY, 5, thumbH, Theme.NeonCyan);
            }
        }

        // =========================================================================
        // CLEAN TABULAR KZ RANK HISTORY DIALOG
        // =========================================================================
        private void DrawRankHistoryChainModal(int screenWidth, int screenHeight, float scale, UserProfile prof)
        {
            var cs = prof.Cybershoke;
            float uiS = MathF.Min(scale, 1.2f);
            Vector2 mouse = Raylib.GetMousePosition();

            Raylib.DrawRectangle(0, 0, screenWidth, screenHeight, new Color(0, 0, 0, 175));

            int popW = Math.Min((int)(760 * uiS), screenWidth - 40);
            int popH = Math.Min((int)(520 * uiS), screenHeight - 50);
            int popX = (screenWidth - popW) / 2;
            int popY = (screenHeight - popH) / 2;

            Theme.DrawBackdropBlur(popX, popY, popW, popH, 10);
            Theme.DrawTechnicalBox(popX, popY, popW, popH, null, Theme.Border, Theme.BgDark, false);

            int pHeaderH = (int)(38 * uiS);
            Raylib.DrawRectangle(popX + 1, popY + 1, popW - 2, pHeaderH - 1, Theme.BgPanelHeader);
            Raylib.DrawLine(popX + 1, popY + pHeaderH, popX + popW - 2, popY + pHeaderH, Theme.Border);
            Theme.DrawText(Theme.TruncateText(Loc.T("KZ Rank History", "История KZ ранга"), popW - 120, 11),
                popX + 14, popY + (pHeaderH - Theme.GetScaledFontSize(11)) / 2, 11, Theme.NeonCyan);

            int closeBtnW = (int)(74 * uiS);
            int closeBtnH = (int)(24 * uiS);
            if (Theme.DrawButton(popX + popW - closeBtnW - 10, popY + (pHeaderH - closeBtnH) / 2, closeBtnW, closeBtnH, Loc.T("Close", "Закрыть"), false, 9))
            {
                _showRankHistoryModal = false;
                return;
            }

            var history = cs.RankHistory;
            int areaX = popX + 12;
            int areaY = popY + pHeaderH + 10;
            int areaW = popW - 24;
            int areaH = popH - pHeaderH - 22;

            if (history.Count == 0)
            {
                Theme.DrawVguiInset(areaX, areaY, areaW, areaH, Theme.BgDeepWell);
                string msg = Loc.T("Rank history is empty", "История изменения ранга пуста");
                Theme.DrawText(msg, areaX + (areaW - Theme.MeasureText(msg, 11)) / 2, areaY + areaH / 2 - 6, 11, Theme.TextMuted);
                return;
            }

            int thH = (int)(22 * uiS);
            Theme.DrawVguiOutset(areaX, areaY, areaW, thH, Theme.BgPanelHeader);
            float[] pcts = { 0.14f, 0.14f, 0.16f, 0.14f, 0.24f, 0.18f };
            int[] cw = new int[pcts.Length];
            for (int c = 0; c < pcts.Length; c++) cw[c] = (int)((areaW - 14) * pcts[c]);
            string[] hdrs = { Loc.T("Rank", "Ранг"), Loc.T("Delta", "Изм."), Loc.T("Points", "Очки"), Loc.T("Maps", "Карты"), Loc.T("Highlight Map", "Карта"), Loc.T("Date", "Дата") };
            int hx = areaX + 8;
            int hty = areaY + (thH - Theme.GetScaledFontSize(8)) / 2;
            for (int c = 0; c < hdrs.Length; c++) { Theme.DrawText(hdrs[c], hx, hty, 8, Theme.TextMuted); hx += cw[c]; }

            int listY = areaY + thH + 1;
            int listH = Math.Max(40, areaH - thH - 1);
            Theme.DrawVguiInset(areaX, listY, areaW, listH, Theme.BgDeepWell);

            int rowH = (int)(28 * uiS);
            int totalH = history.Count * rowH;
            float maxScroll = Math.Max(0, totalH - listH);
            if (mouse.X >= areaX && mouse.X <= areaX + areaW && mouse.Y >= listY && mouse.Y <= listY + listH)
            {
                _rankHistoryScrollY = Math.Clamp(_rankHistoryScrollY - Raylib.GetMouseWheelMove() * 36f, 0f, maxScroll);
            }

            Theme.BeginClip(areaX + 1, listY + 1, areaW - 2, listH - 2);
            // Show newest rank at top!
            for (int idx = 0; idx < history.Count; idx++)
            {
                int src = history.Count - 1 - idx;
                var rec = history[src];
                int ry = listY + 2 + idx * rowH - (int)_rankHistoryScrollY;
                if (ry + rowH < listY || ry > listY + listH) continue;

                if (idx % 2 == 1)
                    Raylib.DrawRectangle(areaX + 1, ry, areaW - 2, rowH - 1, Theme.IsFlatOled ? new Color((byte)10, (byte)10, (byte)10, (byte)255) : new Color(Theme.BgRecessed.R, Theme.BgRecessed.G, Theme.BgRecessed.B, (byte)100));

                int rx = areaX + 8;
                int ty = ry + (rowH - Theme.GetScaledFontSize(9)) / 2;
                Theme.DrawText($"#{rec.RankPosition}", rx, ty, 9, idx == 0 ? Theme.NeonGold : Theme.TextWhite); rx += cw[0];

                string dStr = rec.RankDelta > 0 ? $"+{rec.RankDelta}" : (rec.RankDelta < 0 ? $"{rec.RankDelta}" : (src == 0 ? Loc.T("Start", "Старт") : "0"));
                Color dCol = rec.RankDelta > 0 ? Theme.NeonGreen : (rec.RankDelta < 0 ? Theme.NeonRed : Theme.TextDim);
                Theme.DrawText(dStr, rx, ty, 9, dCol); rx += cw[1];

                Theme.DrawText($"{rec.Points:N0}", rx, ty, 9, Theme.TextWhite); rx += cw[2];
                Theme.DrawText($"{rec.MapsCompleted}", rx, ty, 9, Theme.TextMuted); rx += cw[3];
                Theme.DrawText(Theme.TruncateText(string.IsNullOrEmpty(rec.HighlightMap) ? "---" : rec.HighlightMap, cw[4] - 6, 8), rx, ty, 8, Theme.TextMuted); rx += cw[4];
                Theme.DrawText(Theme.TruncateText(rec.TimestampStr, cw[5] - 6, 8), rx, ty, 8, Theme.TextDim);
            }
            Theme.EndClip();
        }

        private void DrawConsoleLogModal(int screenWidth, int screenHeight, float scale)
        {
            float uiS = MathF.Min(scale, 1.25f);
            Vector2 mouse = Raylib.GetMousePosition();

            Raylib.DrawRectangle(0, 0, screenWidth, screenHeight, new Color(0, 0, 0, 175));

            bool hasBreakdown = _selectedLogBreakdown != null && _selectedLogBreakdown.Count > 0;
            int rowH = Math.Max(20, Theme.GetScaledFontSize(8) + 8);
            int thH = (int)(24 * uiS);
            int headH = (int)(38 * uiS);
            int kpiH = (int)(40 * uiS);
            int rawToggleH = (int)(28 * uiS);

            int desiredTblH = hasBreakdown
                ? Math.Clamp(thH + _selectedLogBreakdown!.Count * rowH + 6, (int)(110 * uiS), (int)(290 * uiS))
                : 0;
            int rawBlockH = _showRawConsoleLog ? (int)(185 * uiS) : 0;

            int popW = Math.Min((int)(820 * uiS), screenWidth - 36);
            int naturalH = headH + 14 + (Theme.GetScaledFontSize(12) + 10) + (kpiH + 10)
                           + (hasBreakdown ? (desiredTblH + 10) : 0)
                           + rawToggleH + (rawBlockH > 0 ? (rawBlockH + 8) : 0) + 14;
            int popH = Math.Min(Math.Max(naturalH, (int)(240 * uiS)), screenHeight - 40);
            int popX = (screenWidth - popW) / 2;
            int popY = (screenHeight - popH) / 2;

            // Click outside modal to close cleanly
            bool insideModal = mouse.X >= popX && mouse.X <= popX + popW && mouse.Y >= popY && mouse.Y <= popY + popH;
            if (!insideModal && Raylib.IsMouseButtonPressed(MouseButton.Left))
            {
                _showLogModal = false;
                return;
            }

            Theme.DrawBackdropBlur(popX, popY, popW, popH, 12);
            Theme.DrawTechnicalBox(popX, popY, popW, popH, null, Theme.Border, Theme.BgDark, true);

            // Header bar with Copy Log + crisp vector Close icon
            Raylib.DrawRectangle(popX + 1, popY + 1, popW - 2, headH - 1, Theme.BgPanelHeader);
            Raylib.DrawLine(popX + 1, popY + headH, popX + popW - 2, popY + headH, Theme.Border);

            int closeBtnW = Math.Clamp((int)(28 * uiS), 26, 32);
            int closeBtnH = Math.Clamp(headH - 10, 22, 26);
            int closeBtnX = popX + popW - closeBtnW - 8;
            int closeBtnY = popY + (headH - closeBtnH) / 2;
            if (Theme.DrawIconButton(closeBtnX, closeBtnY, closeBtnW, closeBtnH,
                (cx, cy, sz, col) => Theme.DrawWinCloseIcon(cx, cy, sz, col), null, false, 10))
            {
                _showLogModal = false;
                return;
            }

            bool isCopied = Raylib.GetTime() < _logCopiedUntil;
            string copyLbl = isCopied
                ? Loc.T("Copied", "Скопировано")
                : Loc.T("Copy Log", "Копировать лог");
            int copyBtnW = Math.Max((int)(108 * uiS), Theme.MeasureText(copyLbl, 9) + 20);
            int copyBtnX = closeBtnX - copyBtnW - 6;
            if (Theme.DrawButton(copyBtnX, closeBtnY, copyBtnW, closeBtnH, copyLbl, isCopied, 9, enabled: true))
            {
                try { Raylib.SetClipboardText(_selectedLogContent ?? ""); } catch { }
                _logCopiedUntil = Raylib.GetTime() + 2.0;
            }

            int titleAvail = Math.Max(80, copyBtnX - (popX + 14) - 10);
            Theme.DrawText(Theme.TruncateText(Loc.T("Jump Telemetry", "Телеметрия прыжка"), titleAvail, 11),
                popX + 14, popY + (headH - Theme.GetScaledFontSize(11)) / 2, 11, Theme.NeonCyan);

            int contentX = popX + 14;
            int contentW = popW - 28;
            int contentY = popY + headH + 12;

            // Jump headline
            Theme.DrawDisplayText(Theme.TruncateText(_selectedLogTitle, contentW, 13, true), contentX, contentY, 13, Theme.NeonGold);
            contentY += Theme.GetScaledFontSize(13) + 10;

            // Compact Horizontal Jump Summary KPI Strip
            if (_selectedLogStats.Length > 0)
            {
                Theme.DrawVguiInset(contentX, contentY, contentW, kpiH, Theme.BgDeepWell);
                int n = _selectedLogStats.Length;
                int cellW = contentW / n;
                for (int i = 0; i < n; i++)
                {
                    int cx = contentX + i * cellW;
                    if (i > 0)
                        Raylib.DrawLine(cx, contentY + 6, cx, contentY + kpiH - 6, Theme.IsFlatOled ? new Color((byte)28, (byte)28, (byte)28, (byte)255) : Theme.Border);
                    Theme.DrawText(_selectedLogStats[i].Label, cx + 10, contentY + 5, 7, Theme.TextDim);
                    Theme.DrawText(_selectedLogStats[i].Value, cx + 10, contentY + kpiH - Theme.GetScaledFontSize(10) - 5, 10, Theme.TextWhite);
                }
                contentY += kpiH + 10;
            }

            // Per-Strafe Breakdown Table (cleanly fitted to content, zero dead space)
            if (hasBreakdown)
            {
                int bottomReserve = rawToggleH + (_showRawConsoleLog ? (int)(130 * uiS) : 0) + 18;
                int maxTblH = Math.Max((int)(96 * uiS), (popY + popH - contentY) - bottomReserve);
                int tableH = Math.Min(desiredTblH, maxTblH);
                Theme.DrawVguiInset(contentX, contentY, contentW, tableH, Theme.BgDeepWell);

                float[] wPcts = { 0.08f, 0.11f, 0.11f, 0.10f, 0.11f, 0.11f, 0.12f, 0.13f, 0.13f };
                int[] cw = new int[wPcts.Length];
                for (int c = 0; c < wPcts.Length; c++) cw[c] = (int)((contentW - 16) * wPcts[c]);

                Raylib.DrawRectangle(contentX + 1, contentY + 1, contentW - 2, thH, Theme.BgPanelHeader);
                Raylib.DrawLine(contentX + 1, contentY + thH, contentX + contentW - 2, contentY + thH, Theme.Border);

                int hx = contentX + 10;
                int hty = contentY + (thH - Theme.GetScaledFontSize(8)) / 2;
                Theme.DrawText("STR", hx, hty, 8, Theme.NeonCyan); hx += cw[0];
                Theme.DrawText("SYNC", hx, hty, 8, Theme.TextMuted); hx += cw[1];
                Theme.DrawText("GAIN", hx, hty, 8, Theme.NeonGreen); hx += cw[2];
                Theme.DrawText("LOSS", hx, hty, 8, Theme.NeonRed); hx += cw[3];
                Theme.DrawText("MAX", hx, hty, 8, Theme.NeonGold); hx += cw[4];
                Theme.DrawText("AIR%", hx, hty, 8, Theme.TextMuted); hx += cw[5];
                Theme.DrawText("OV%", hx, hty, 8, Theme.TextMuted); hx += cw[6];
                Theme.DrawText("BAD%", hx, hty, 8, Theme.TextMuted); hx += cw[7];
                Theme.DrawText("WIDTH", hx, hty, 8, Theme.TextMuted);

                int rowsViewY = contentY + thH + 1;
                int rowsViewH = Math.Max(20, tableH - thH - 2);
                float maxTblScroll = Math.Max(0, _selectedLogBreakdown!.Count * rowH - rowsViewH);
                if (mouse.X >= contentX && mouse.X <= contentX + contentW && mouse.Y >= rowsViewY && mouse.Y <= rowsViewY + rowsViewH)
                {
                    _logTableScrollY = Math.Clamp(_logTableScrollY - Raylib.GetMouseWheelMove() * 30f, 0f, maxTblScroll);
                }

                Theme.BeginClip(contentX + 1, rowsViewY, contentW - 2, rowsViewH);
                for (int s = 0; s < _selectedLogBreakdown.Count; s++)
                {
                    int rY = rowsViewY + s * rowH - (int)_logTableScrollY;
                    if (rY + rowH < rowsViewY || rY > rowsViewY + rowsViewH) continue;

                    var st = _selectedLogBreakdown[s];
                    if (s % 2 == 1)
                        Raylib.DrawRectangle(contentX + 1, rY, contentW - 2, rowH, Theme.IsFlatOled ? new Color((byte)10, (byte)10, (byte)10, (byte)255) : new Color(Theme.Border.R, Theme.Border.G, Theme.Border.B, (byte)40));

                    int rx = contentX + 10;
                    int rty = rY + (rowH - Theme.GetScaledFontSize(8)) / 2;
                    Theme.DrawText($"S{st.StrafeIndex + 1}", rx, rty, 8, Theme.NeonCyan); rx += cw[0];

                    Color syncCol = st.Sync >= 80 ? Theme.NeonGreen : (st.Sync >= 65 ? Theme.TextWhite : Theme.NeonOrange);
                    Theme.DrawText($"{st.Sync:F1}%", rx, rty, 8, syncCol); rx += cw[1];

                    Theme.DrawText($"+{st.Gain:F1}", rx, rty, 8, Theme.NeonGreen); rx += cw[2];

                    Color lossCol = st.Loss > 1f ? Theme.NeonRed : Theme.TextDim;
                    Theme.DrawText($"-{st.Loss:F1}", rx, rty, 8, lossCol); rx += cw[3];

                    Theme.DrawText($"{st.MaxSpeed:F0}", rx, rty, 8, Theme.NeonGold); rx += cw[4];
                    Theme.DrawText($"{st.AirtimePct:F1}%", rx, rty, 8, Theme.TextWhite); rx += cw[5];

                    Color overCol = st.Overlap > 10f ? Theme.NeonRed : Theme.TextDim;
                    Theme.DrawText($"{st.Overlap:F1}%", rx, rty, 8, overCol); rx += cw[6];

                    Color badCol = st.BadAngles > 15f ? Theme.NeonOrange : Theme.TextDim;
                    Theme.DrawText($"{st.BadAngles:F1}%", rx, rty, 8, badCol); rx += cw[7];

                    Theme.DrawText($"{st.WidthDeg:F1}°", rx, rty, 8, Theme.TextWhite);
                }
                Theme.EndClip();

                contentY += tableH + 10;
            }

            // Collapsible Raw Console Log Strip (clean & hidden by default when table exists; 1-click Copy always available)
            string rawToggleLbl = _showRawConsoleLog
                ? Loc.T("Hide raw CS2 console output", "Скрыть сырой вывод консоли CS2")
                : Loc.T("Show raw CS2 console output", "Показать сырой вывод консоли CS2");
            int toggleBtnW = Math.Max((int)(210 * uiS), Theme.MeasureText(rawToggleLbl, 8) + 22);
            if (Theme.DrawButton(contentX, contentY, toggleBtnW, rawToggleH - 4, rawToggleLbl, _showRawConsoleLog, 8, enabled: true))
            {
                _showRawConsoleLog = !_showRawConsoleLog;
                _logRawScrollY = 0f;
            }

            string hintRight = Loc.T("Click Copy Log above to copy full CS2 console text", "Нажмите «Копировать лог» сверху для копирования в буфер");
            int hintW = Theme.MeasureText(hintRight, 8);
            if (contentW - toggleBtnW > hintW + 16)
            {
                Theme.DrawText(hintRight, contentX + contentW - hintW, contentY + (rawToggleH - 4 - Theme.GetScaledFontSize(8)) / 2, 8, Theme.TextDim);
            }
            contentY += rawToggleH + 4;

            if (_showRawConsoleLog)
            {
                int rawH = Math.Max(60, popY + popH - contentY - 12);
                Theme.DrawVguiScreen(contentX, contentY, contentW, rawH, false);

                string[] lines = (_selectedLogContent ?? "").Split('\n');
                int lineH = Math.Max(14, Theme.GetScaledFontSize(8) + 4);
                float maxRawScroll = Math.Max(0, lines.Length * lineH - (rawH - 12));
                if (mouse.X >= contentX && mouse.X <= contentX + contentW && mouse.Y >= contentY && mouse.Y <= contentY + rawH)
                {
                    _logRawScrollY = Math.Clamp(_logRawScrollY - Raylib.GetMouseWheelMove() * 30f, 0f, maxRawScroll);
                }

                Theme.BeginClip(contentX + 2, contentY + 2, contentW - 4, rawH - 4);
                for (int l = 0; l < lines.Length; l++)
                {
                    int textY = contentY + 6 + l * lineH - (int)_logRawScrollY;
                    if (textY + lineH < contentY || textY > contentY + rawH) continue;
                    string cleanLine = lines[l].TrimEnd('\r');
                    Theme.DrawText(Theme.TruncateText(cleanLine, contentW - 18, 8), contentX + 8, textY, 8, Theme.HudText);
                }
                Theme.EndClip();
            }
        }

        // =========================================================================
        // TAB 1: CLEAN 7-DISCIPLINE TABLE (SEPARATE DISTANCE & BLOCK PBS) + LIVE FEED
        // =========================================================================
        private void DrawJumpPBsAndTelemetryTab(int x, int y, int w, int h, float scale, UserProfile prof, bool inputActive = true)
        {
            var cs = prof.Cybershoke;
            float uiS = MathF.Min(scale, 1.25f);
            Vector2 mouse = inputActive ? Raylib.GetMousePosition() : new Vector2(-99999, -99999);

            int colGap = 14;
            int col1W = (int)(w * 0.60f);
            int col2W = w - col1W - colGap;
            int col1X = x;
            int col2X = col1X + col1W + colGap;

            if (Theme.IsFlatOled)
            {
                // Single-line minimal layout in OLED Mono (no redundant double/triple box borders!)
                Theme.DrawText(Loc.T("Personal Bests by Discipline", "Рекорды по дисциплинам"), col1X + 2, y + 2, 9, Theme.TextMuted);
                Raylib.DrawLine(col1X + col1W + colGap / 2, y, col1X + col1W + colGap / 2, y + h - 4, Theme.Border);
            }
            else
            {
                Theme.DrawTechnicalBox(col1X, y, col1W, h, Loc.T("Personal Bests by Discipline", "Рекорды по дисциплинам"), Theme.Border, Theme.BgPanel, false, Theme.NeonCyan);
                SvgIconManager.DrawKreedzWatermark(col1X + 1, y + 1, col1W - 2, h - 2);
            }

            int panelHeadH = Math.Max(18, Theme.GetScaledFontSize(9) + 6);
            int toolY = y + panelHeadH + 7;
            int btnH = (int)(22 * uiS);
            int padX = Theme.IsFlatOled ? 2 : 10;

            // Clean Direction Toggle [FWD | SW | BW] + History shortcut
            string[] dirLabels = { Loc.T("FWD", "Обычн."), Loc.T("SW", "Боком"), Loc.T("BW", "Спиной") };
            int bDirW = (int)(48 * uiS);
            foreach (var dl in dirLabels) bDirW = Math.Max(bDirW, Theme.MeasureText(dl, 8) + 14);
            int dirX = col1X + padX;
            for (int d = 0; d < 3; d++)
            {
                if (Theme.DrawButton(dirX, toolY, bDirW, btnH, dirLabels[d], _pbDirFilter == d, 8, enabled: inputActive))
                    _pbDirFilter = d;
                dirX += bDirW + 3;
            }

            string hintTxt = Loc.T("Click Distance or Block cell for full history", "Клик по ячейке открывает историю");
            int hintW = Theme.MeasureText(hintTxt, 8);
            int rightEdge = col1X + col1W - padX;
            if (rightEdge - dirX > hintW + 12)
            {
                Theme.DrawText(hintTxt, rightEdge - hintW, toolY + (btnH - Theme.GetScaledFontSize(8)) / 2, 8, Theme.TextDim);
            }

            // Structured Table Header: Discipline | Distance PB (separate) | Block PB (separate) | Avg / Jumps
            int tblX = col1X + padX;
            int tblW = col1W - padX * 2;
            int tblHeadY = toolY + btnH + 7;
            int tblHeadH = (int)(22 * uiS);
            Theme.DrawVguiOutset(tblX, tblHeadY, tblW, tblHeadH, Theme.BgPanelHeader);

            int cDiscW = (int)(tblW * 0.25f);
            int cDistW = (int)(tblW * 0.30f);
            int cBlkW  = (int)(tblW * 0.30f);
            int cAvgW  = tblW - cDiscW - cDistW - cBlkW;

            int hty = tblHeadY + (tblHeadH - Theme.GetScaledFontSize(8)) / 2;
            Theme.DrawText(Loc.T("Discipline", "Дисциплина"), tblX + 10, hty, 8, Theme.TextMuted);
            Theme.DrawText(Loc.T("Distance PB", "Рекорд в длину"), tblX + cDiscW + 10, hty, 8, Theme.TextMuted);
            Theme.DrawText(Loc.T("Block PB", "Рекорд на блоке"), tblX + cDiscW + cDistW + 10, hty, 8, Theme.TextMuted);
            Theme.DrawText(Loc.T("Avg / Count", "Сред. / Кол-во"), tblX + cDiscW + cDistW + cBlkW + 8, hty, 8, Theme.TextMuted);

            int bodyY = tblHeadY + tblHeadH + 1;
            int bodyH = Math.Max(200, (y + h - 10) - bodyY);
            Theme.DrawVguiInset(tblX, bodyY, tblW, bodyH, Theme.BgDeepWell);

            var jumpTypes = CybershokeKzProfile.StandardJumpTypes;
            int rowH = Math.Max(42, (bodyH - 2) / jumpTypes.Length);
            Color divCol = Theme.IsFlatOled ? new Color((byte)24, (byte)24, (byte)24, (byte)255) : new Color(Theme.Border.R, Theme.Border.G, Theme.Border.B, (byte)110);

            int distColX = tblX + cDiscW;
            int blkColX = distColX + cDistW;
            int avgColX = blkColX + cBlkW;

            // Vertical column guides between separate Distance PB and Block PB columns
            Raylib.DrawLine(distColX, bodyY + 1, distColX, bodyY + bodyH - 2, divCol);
            Raylib.DrawLine(blkColX, bodyY + 1, blkColX, bodyY + bodyH - 2, divCol);
            Raylib.DrawLine(avgColX, bodyY + 1, avgColX, bodyY + bodyH - 2, divCol);

            for (int i = 0; i < jumpTypes.Length; i++)
            {
                string jType = jumpTypes[i];
                var pb = cs.GetOrCreate(jType);
                var (typeName, shortCode, _) = CybershokeKzProfile.GetJumpTypeMeta(jType);

                int ry = bodyY + 1 + i * rowH;
                int thisRowH = (i == jumpTypes.Length - 1) ? (bodyY + bodyH - 1 - ry) : rowH;

                if (i % 2 == 1)
                {
                    Color altBg = Theme.IsFlatOled ? new Color((byte)9, (byte)9, (byte)9, (byte)255) : new Color(Theme.BgRecessed.R, Theme.BgRecessed.G, Theme.BgRecessed.B, (byte)90);
                    Raylib.DrawRectangle(tblX + 1, ry, tblW - 2, thisRowH - 1, altBg);
                }

                // Independent hover detection for Distance PB cell vs Block PB cell!
                bool hoverDistCell = inputActive && mouse.X >= distColX && mouse.X < blkColX && mouse.Y >= ry && mouse.Y < ry + thisRowH;
                bool hoverBlkCell  = inputActive && mouse.X >= blkColX && mouse.X < avgColX && mouse.Y >= ry && mouse.Y < ry + thisRowH;
                bool hoverDiscCell = inputActive && mouse.X >= tblX && mouse.X < distColX && mouse.Y >= ry && mouse.Y < ry + thisRowH;

                if (hoverDistCell)
                    Raylib.DrawRectangle(distColX + 1, ry, cDistW - 1, thisRowH - 1, Theme.BgButtonHover);
                if (hoverBlkCell)
                    Raylib.DrawRectangle(blkColX + 1, ry, cBlkW - 1, thisRowH - 1, Theme.BgButtonHover);
                if (hoverDiscCell)
                    Raylib.DrawRectangle(tblX + 1, ry, cDiscW - 1, thisRowH - 1, Theme.BgButtonHover);

                if (hoverDistCell && Raylib.IsMouseButtonPressed(MouseButton.Left))
                    OpenPBHistory(jType, 0, _pbDirFilter);
                else if (hoverBlkCell && Raylib.IsMouseButtonPressed(MouseButton.Left))
                    OpenPBHistory(jType, 1, _pbDirFilter);
                else if (hoverDiscCell && Raylib.IsMouseButtonPressed(MouseButton.Left))
                    OpenPBHistory(jType, 0, _pbDirFilter);

                if (i < jumpTypes.Length - 1)
                    Raylib.DrawLine(tblX + 1, ry + thisRowH - 1, tblX + tblW - 2, ry + thisRowH - 1, divCol);

                // Resolve strictly separate Distance PB and Block PB fields for the active direction
                float activeDist = _pbDirFilter == 1 ? pb.SwPBDist : (_pbDirFilter == 2 ? pb.BwPBDist : pb.PBDist);
                int distStrafes  = _pbDirFilter == 1 ? pb.SwPBStrafes : (_pbDirFilter == 2 ? pb.BwPBStrafes : pb.PBStrafes);
                float distSync   = _pbDirFilter == 1 ? pb.SwPBSync : (_pbDirFilter == 2 ? pb.BwPBSync : pb.PBSync);
                float distPre    = _pbDirFilter == 1 ? pb.SwPBPreSpeed : (_pbDirFilter == 2 ? pb.BwPBPreSpeed : pb.PBPreSpeed);

                float activeBlk  = _pbDirFilter == 1 ? pb.SwBlockPB : (_pbDirFilter == 2 ? pb.BwBlockPB : pb.BlockPB);
                float blkDist    = _pbDirFilter == 1 ? pb.SwBlockPBDistance : (_pbDirFilter == 2 ? pb.BwBlockPBDistance : pb.BlockPBDistance);
                int blkStrafes   = _pbDirFilter == 1 ? pb.SwBlockPBStrafes : (_pbDirFilter == 2 ? pb.BwBlockPBStrafes : pb.BlockPBStrafes);
                float blkSync    = _pbDirFilter == 1 ? pb.SwBlockPBSync : (_pbDirFilter == 2 ? pb.BwBlockPBSync : pb.BlockPBSync);

                int topLineY = ry + Math.Max(6, (thisRowH - Theme.GetScaledFontSize(14) - Theme.GetScaledFontSize(8) - 4) / 2);
                int subLineY = topLineY + Theme.GetScaledFontSize(14) + 3;

                // Col 1: Discipline
                Theme.DrawText(shortCode, tblX + 10, topLineY + 2, 10, Theme.NeonCyan);
                Theme.DrawText(Theme.TruncateText(typeName, cDiscW - 18, 8), tblX + 10, subLineY, 8, Theme.TextMuted);

                // Col 2: Distance PB (separate!)
                if (activeDist > 0f)
                {
                    var (dTier, _, dCol, _) = GetKzTier(jType, activeDist);
                    Color numCol = Theme.IsFlatOled ? Theme.TextWhite : dCol;
                    Color tagCol = Theme.IsFlatOled ? Theme.TextDim : dCol;
                    string distStr = $"{activeDist:F2}u";
                    Theme.DrawDisplayText(distStr, distColX + 10, topLineY, 14, numCol);
                    int dw = Theme.MeasureDisplayText(distStr, 14);
                    if (dTier != "NORMAL" && cDistW - dw > 42)
                        Theme.DrawText(Theme.TruncateText(dTier, cDistW - dw - 18, 7), distColX + 10 + dw + 6, topLineY + 5, 7, tagCol);

                    string meta = Loc.T($"{distStrafes} str · {distSync:F0}% · pre {distPre:F0}", $"{distStrafes} стр · {distSync:F0}% · пре {distPre:F0}");
                    Theme.DrawText(Theme.TruncateText(meta, cDistW - 18, 8), distColX + 10, subLineY, 8, Theme.TextDim);
                }
                else
                {
                    Theme.DrawText("---", distColX + 10, topLineY + 2, 12, Theme.TextDim);
                    Theme.DrawText(Loc.T("No distance PB", "Нет рекорда в длину"), distColX + 10, subLineY, 8, Theme.TextDim);
                }

                // Col 3: Block PB (strictly separate!)
                if (activeBlk > 0f)
                {
                    var (bTier, _, bCol, _) = GetBlockTier(jType, activeBlk);
                    Color numCol = Theme.IsFlatOled ? Theme.TextWhite : bCol;
                    Color tagCol = Theme.IsFlatOled ? Theme.TextDim : bCol;
                    string blkStr = Loc.T($"{activeBlk:F0} blk", $"блок {activeBlk:F0}");
                    Theme.DrawDisplayText(blkStr, blkColX + 10, topLineY, 14, numCol);
                    int bw = Theme.MeasureDisplayText(blkStr, 14);
                    if (bTier != "NORMAL" && cBlkW - bw > 42)
                        Theme.DrawText(Theme.TruncateText(bTier, cBlkW - bw - 18, 7), blkColX + 10 + bw + 6, topLineY + 5, 7, tagCol);

                    string bMeta = blkDist > 0f
                        ? Loc.T($"{blkDist:F2}u · {blkStrafes} str · {blkSync:F0}%", $"{blkDist:F2}u · {blkStrafes} стр · {blkSync:F0}%")
                        : Loc.T("Block record", "Рекорд на блоке");
                    Theme.DrawText(Theme.TruncateText(bMeta, cBlkW - 18, 8), blkColX + 10, subLineY, 8, Theme.TextDim);
                }
                else
                {
                    Theme.DrawText("---", blkColX + 10, topLineY + 2, 12, Theme.TextDim);
                    Theme.DrawText(Loc.T("No block PB", "Нет рекорда на блоке"), blkColX + 10, subLineY, 8, Theme.TextDim);
                }

                // Col 4: Avg & Total count
                string avgStr = pb.AvgDist > 0f ? $"{pb.AvgDist:F1}u" : "---";
                Theme.DrawText(avgStr, avgColX + 8, topLineY + 2, 10, Theme.TextWhite);
                string cntEn = pb.TotalJumps == 1 ? "1 jump" : $"{pb.TotalJumps} jumps";
                string cntStr = Loc.T(cntEn, $"{pb.TotalJumps} прыж.");
                Theme.DrawText(Theme.TruncateText(cntStr, cAvgW - 12, 8), avgColX + 8, subLineY, 8, Theme.TextDim);
            }

            // Right Column: Telemetry Summary & Clickable CS2 Live Feed
            if (Theme.IsFlatOled)
            {
                Theme.DrawText(Loc.T("Telemetry & CS2 Live Feed", "Телеметрия и лента CS2"), col2X + 2, y + 2, 9, Theme.TextMuted);
            }
            else
            {
                Theme.DrawTechnicalBox(col2X, y, col2W, h, Loc.T("Telemetry & CS2 Live Feed", "Телеметрия и лента CS2"), Theme.Border, Theme.BgPanel, false, Theme.NeonGold);
                SvgIconManager.DrawKreedzWatermark(col2X + 1, y + 1, col2W - 2, h - 2);
            }

            int ry2 = y + panelHeadH + 8;
            int rightPad = Theme.IsFlatOled ? 2 : 12;
            int tileGap = 8;
            int tileW = (col2W - rightPad * 2 - tileGap) / 2;
            int tileH = (int)(58 * uiS);

            float avgSync = cs.OverallAvgSync > 0 ? cs.OverallAvgSync : (prof.TotalStrafes > 0 ? prof.LifetimeAvgSync : 0f);
            float avgPre = cs.OverallAvgPreSpeed > 0 ? cs.OverallAvgPreSpeed : 0f;
            float avgOvr = cs.OverallAvgOverlap;
            float avgBad = cs.OverallAvgBadAngles;

            string syncStr = avgSync > 0 ? $"{avgSync:F1}%" : "---";
            string preStr = avgPre > 0 ? $"{avgPre:F1} u/s" : "---";
            string ovrStr = cs.TotalQualityJumps > 0 ? $"{avgOvr:F1}%" : "---";
            string badStr = cs.TotalQualityJumps > 0 ? $"{avgBad:F1}%" : "---";

            DrawQualityTile(col2X + rightPad, ry2, tileW, tileH, Loc.T("Avg Sync", "Средняя синхр."), syncStr, Loc.T("Quality jumps", "Зачетные прыжки"), avgSync > 0 ? Theme.NeonGreen : Theme.TextDim);
            DrawQualityTile(col2X + rightPad + tileW + tileGap, ry2, tileW, tileH, Loc.T("Avg Pre-Speed", "Средний престрейф"), preStr, Loc.T("Takeoff speed", "Скорость отрыва"), avgPre > 0 ? Theme.NeonCyan : Theme.TextDim);
            DrawQualityTile(col2X + rightPad, ry2 + tileH + tileGap, tileW, tileH, Loc.T("Overlap (A+D)", "Перекрытие (A+D)"), ovrStr, Loc.T("Share of airtime", "Доля в воздухе"), cs.TotalQualityJumps > 0 ? (avgOvr < 10f ? Theme.NeonGreen : Theme.NeonOrange) : Theme.TextDim);
            DrawQualityTile(col2X + rightPad + tileW + tileGap, ry2 + tileH + tileGap, tileW, tileH, Loc.T("Bad Angles", "Плохие углы"), badStr, Loc.T("Strafe loss share", "Доля потерь"), cs.TotalQualityJumps > 0 ? (avgBad < 15f ? Theme.NeonGreen : Theme.NeonOrange) : Theme.TextDim);

            ry2 += (tileH * 2 + tileGap * 2 + 4);

            int feedX = col2X + rightPad;
            int feedW = col2W - rightPad * 2;
            int feedH = Math.Max(60, h - (ry2 - y) - (Theme.IsFlatOled ? 4 : 10));
            Theme.DrawVguiInset(feedX, ry2, feedW, feedH, Theme.BgDeepWell);

            Theme.DrawText(Loc.T("Recent CS2 jumps (click row for log):", "Последние прыжки CS2 (клик для лога):"), feedX + 10, ry2 + 7, 8, Theme.TextMuted);

            var recentJumps = cs.RecentJumps;
            int jListY = ry2 + (int)(24 * uiS);
            int jListH = Math.Max(20, feedH - (int)(28 * uiS));
            int jRowH = (int)(25 * uiS);

            Theme.BeginClip(feedX + 2, jListY, feedW - 4, jListH);
            if (recentJumps.Count == 0)
            {
                Theme.DrawText(Loc.T("No live CS2 jumps detected", "Прыжки CS2 пока не обнаружены"), feedX + 10, jListY + 8, 9, Theme.TextMuted);
                Theme.DrawWrappedText(Loc.T("Perform a jump in CS2 (LJ, BH, MBH, WJ, LAJ) with the -condebug launch option.", "Выполните прыжок в CS2 (LJ, BH, MBH, WJ, LAJ) с параметром запуска -condebug."), feedX + 10, jListY + 26, feedW - 20, 8, 2, Theme.TextDim);
            }
            else
            {
                int maxDisplay = Math.Min(recentJumps.Count, Math.Max(1, jListH / jRowH));
                int pbBadgeW = (int)(34 * uiS);
                for (int i = 0; i < maxDisplay; i++)
                {
                    var jmp = recentJumps[i];
                    int jRowY = jListY + i * jRowH;

                    bool jHover = inputActive && Theme.IsPointInActiveClip(mouse) &&
                                  mouse.X >= feedX + 2 && mouse.X <= feedX + feedW - 2 &&
                                  mouse.Y >= jRowY && mouse.Y < jRowY + jRowH;
                    if (jHover)
                    {
                        Raylib.DrawRectangle(feedX + 2, jRowY, feedW - 4, jRowH - 1, Theme.BgButtonHover);
                        if (Raylib.IsMouseButtonPressed(MouseButton.Left))
                            OpenConsoleLogForJump(jmp);
                    }

                    var (_, shortCode, _) = CybershokeKzProfile.GetJumpTypeMeta(jmp.JumpType);
                    string dirRaw = jmp.JumpDirection?.Trim() ?? "";
                    string dirSuffix = (dirRaw.StartsWith("Side", StringComparison.OrdinalIgnoreCase) || dirRaw.Equals("SW", StringComparison.OrdinalIgnoreCase) || jmp.JumpType.Contains("(SW)", StringComparison.OrdinalIgnoreCase))
                        ? "SW"
                        : ((dirRaw.StartsWith("Back", StringComparison.OrdinalIgnoreCase) || dirRaw.Equals("BW", StringComparison.OrdinalIgnoreCase) || jmp.JumpType.Contains("(BW)", StringComparison.OrdinalIgnoreCase)) ? "BW" : "FWD");
                    string codeDisplay = dirSuffix != "FWD" ? $"{shortCode} {dirSuffix}" : shortCode;
                    var (_, _, distTierCol, _) = GetKzTier(jmp.JumpType, jmp.Distance);

                    int rxCur = feedX + 8;
                    int rty8 = jRowY + (jRowH - Theme.GetScaledFontSize(8)) / 2;
                    int rty11 = jRowY + (jRowH - Theme.GetScaledFontSize(11)) / 2;

                    Theme.DrawText(codeDisplay, rxCur, rty8, 8, Theme.NeonCyan);
                    rxCur += Math.Max((int)(46 * uiS), Theme.MeasureText(codeDisplay, 8) + 6);

                    string distTag = $"{jmp.Distance:F2}u";
                    Theme.DrawDisplayText(distTag, rxCur, rty11, 11, distTierCol);
                    rxCur += Math.Max((int)(60 * uiS), Theme.MeasureDisplayText(distTag, 11) + 8);

                    int rightBound = jmp.IsPB ? (feedX + feedW - pbBadgeW - 10) : (feedX + feedW - 8);
                    string blkPart = jmp.BlockDistance > 0 ? $"B:{jmp.BlockDistance:F0} · " : "";
                    string detailStr = Loc.T($"{blkPart}{jmp.Strafes} str · {jmp.Sync:F0}% · pre {jmp.PreSpeed:F0}", $"{blkPart}{jmp.Strafes} стр · {jmp.Sync:F0}% · пре {jmp.PreSpeed:F0}");
                    if (rightBound - rxCur > 24)
                    {
                        Theme.DrawText(Theme.TruncateText(detailStr, rightBound - rxCur, 8), rxCur, rty8, 8, Theme.TextDim);
                    }

                    if (jmp.IsPB)
                    {
                        int pbX = feedX + feedW - pbBadgeW - 6;
                        Theme.DrawText("PB", pbX + (pbBadgeW - Theme.MeasureText("PB", 8)) / 2, rty8, 8, Theme.NeonGold);
                    }
                }
            }
            Theme.EndClip();
        }

        private static void DrawQualityTile(int tx, int ty, int tw, int th, string title, string val, string sub, Color accent)
        {
            Theme.DrawVguiInset(tx, ty, tw, th, Theme.BgDeepWell);

            Theme.DrawText(Theme.TruncateText(title, tw - 18, 8), tx + 10, ty + 6, 8, Theme.TextDim);
            Theme.DrawDisplayText(Theme.TruncateText(val, tw - 18, 17, true), tx + 10, ty + (th - Theme.GetScaledFontSize(17)) / 2, 17, accent);
            Theme.DrawText(Theme.TruncateText(sub, tw - 18, 8), tx + 10, ty + th - Theme.GetScaledFontSize(8) - 5, 8, Theme.TextMuted);
        }

        private static bool DrawHeaderBadge(ref int x, int y, int w, int h, int gap, string label, string value, Color accent, bool clickable = false)
        {
            Vector2 mouse = Raylib.GetMousePosition();
            bool hover = clickable && !Theme.InputBlocked && mouse.X >= x && mouse.X <= x + w && mouse.Y >= y && mouse.Y <= y + h;

            if (hover)
                Theme.DrawVguiOutset(x, y, w, h, Theme.BgButtonHover);
            else
                Theme.DrawVguiInset(x, y, w, h, Theme.BgDeepWell);
            if (!Theme.IsFlatOled)
                Raylib.DrawRectangle(x + 1, y + 1, 2, h - 2, accent);

            float uiS = MathF.Min(Math.Clamp(AppConfig.Instance.UiScale, 0.8f, 1.6f), 1.25f);
            Theme.DrawText(Theme.TruncateText(label, w - 14, 8), x + (int)(8 * uiS), y + (int)(3 * uiS), 8, Theme.TextDim);
            Theme.DrawDisplayText(Theme.TruncateText(value, w - 14, 13, true), x + (int)(8 * uiS), y + h - Theme.GetScaledFontSize(13) - 3, 13, accent);

            bool clicked = hover && Raylib.IsMouseButtonPressed(MouseButton.Left);
            x += w + gap;
            return clicked;
        }

        private static float ParseMapTimeSeconds(string? timeStr)
        {
            if (string.IsNullOrWhiteSpace(timeStr)) return float.MaxValue;
            var parts = timeStr.Trim().Split(':');
            try
            {
                if (parts.Length == 2 &&
                    float.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float m) &&
                    float.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float s))
                {
                    return m * 60f + s;
                }
                if (parts.Length == 3 &&
                    float.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float h) &&
                    float.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float m3) &&
                    float.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float s3))
                {
                    return h * 3600f + m3 * 60f + s3;
                }
                if (float.TryParse(timeStr.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float raw))
                {
                    return raw;
                }
            }
            catch { }
            return float.MaxValue;
        }

        // =========================================================================
        // TAB 2: FULLY RESPONSIVE KZ MAPS LEADERBOARD TABLE WITH MAP THUMBNAILS
        // =========================================================================
        private void DrawKzMapsLeaderboardTab(int x, int y, int w, int h, float scale, UserProfile prof, bool inputActive = true)
        {
            var cs = prof.Cybershoke;
            var maps = cs.CompletedMaps;
            float uiS = MathF.Min(scale, 1.25f);
            Vector2 mouse = inputActive ? Raylib.GetMousePosition() : new Vector2(-99999, -99999);

            // No redundant outer wrapper box (eliminates triple nested border!)
            int pHeaderH = (int)(36 * uiS);
            if (!Theme.IsFlatOled)
            {
                Raylib.DrawRectangle(x + 1, y + 1, w - 2, pHeaderH - 1, Theme.BgPanelHeader);
                Raylib.DrawLine(x + 1, y + pHeaderH, x + w - 2, y + pHeaderH, Theme.Border);
            }

            int cx = x + 16;
            Theme.DrawText(Loc.T("Completed KZ Maps Leaderboard", "Таблица пройденных KZ карт"), cx, y + (pHeaderH - Theme.GetScaledFontSize(11)) / 2, 11, Theme.NeonCyan);

            int searchW = Math.Min((int)(260 * uiS), w / 3);
            int searchH = (int)(26 * uiS);
            int searchX = x + w - searchW - 16;
            int searchY = y + (pHeaderH - searchH) / 2;

            bool isHoverSearch = inputActive && mouse.X >= searchX && mouse.X <= searchX + searchW && mouse.Y >= searchY && mouse.Y <= searchY + searchH;
            if (inputActive && Raylib.IsMouseButtonPressed(MouseButton.Left))
            {
                _isSearchingMaps = isHoverSearch;
            }

            if (_isSearchingMaps && inputActive)
            {
                int key = Raylib.GetCharPressed();
                while (key > 0)
                {
                    if (key >= 32 && key <= 126 && _mapSearchQuery.Length < 30)
                        _mapSearchQuery += (char)key;
                    key = Raylib.GetCharPressed();
                }
                if (Raylib.IsKeyPressed(KeyboardKey.Backspace) && _mapSearchQuery.Length > 0)
                {
                    _mapSearchQuery = _mapSearchQuery[..^1];
                }
            }

            Theme.DrawVguiInset(searchX, searchY, searchW, searchH, Theme.BgDeepWell);
            if (_isSearchingMaps) Raylib.DrawRectangleLines(searchX, searchY, searchW, searchH, Theme.NeonCyan);

            int clearBtnW = !string.IsNullOrEmpty(_mapSearchQuery) ? (int)(20 * uiS) : 0;
            int maxSearchTextW = Math.Max(30, searchW - clearBtnW - 16);
            string searchDisplay = string.IsNullOrEmpty(_mapSearchQuery)
                ? (_isSearchingMaps ? "|" : Loc.T("Search map...", "Поиск карты..."))
                : Loc.T($"Search: {_mapSearchQuery}", $"Поиск: {_mapSearchQuery}");
            Color searchColor = string.IsNullOrEmpty(_mapSearchQuery) ? Theme.TextDim : Theme.TextWhite;
            Theme.DrawText(Theme.TruncateText(searchDisplay, maxSearchTextW, 9), searchX + 8, searchY + (searchH - Theme.GetScaledFontSize(9)) / 2, 9, searchColor);

            if (!string.IsNullOrEmpty(_mapSearchQuery))
            {
                int clearBtnX = searchX + searchW - clearBtnW - 4;
                int clearBtnY = searchY + (searchH - clearBtnW) / 2;
                if (Theme.DrawButton(clearBtnX, clearBtnY, clearBtnW, clearBtnW, "X", false, 8, enabled: inputActive))
                {
                    _mapSearchQuery = "";
                }
            }

            int toolY = y + pHeaderH + 8;
            int toolH = (int)(32 * uiS);
            Theme.DrawVguiInset(x + 16, toolY, w - 32, toolH, Theme.BgRecessed);

            int btnX = x + 22;
            int btnH = (int)(24 * uiS);
            int by = toolY + (toolH - btnH) / 2;

            string sortLbl = Loc.T("Sort:", "Сорт.:");
            Theme.DrawText(sortLbl, btnX, by + (btnH - Theme.GetScaledFontSize(9)) / 2, 9, Theme.TextMuted);
            btnX += Theme.MeasureText(sortLbl, 9) + 8;

            string[] sortLabels = { Loc.T("Points", "Очки"), Loc.T("Rank", "Топ"), Loc.T("Time", "Время"), Loc.T("Attempts", "Попытки"), Loc.T("Name", "Имя") };
            int sBtnW = Math.Clamp((w - 260) / 8, 56, (int)(78 * uiS));
            foreach (var sl in sortLabels) sBtnW = Math.Max(sBtnW, Theme.MeasureText(sl, 9) + 14);
            for (int sm = 0; sm < sortLabels.Length; sm++)
            {
                if (Theme.DrawButton(btnX, by, sBtnW, btnH, sortLabels[sm], _mapSortMode == sm, 9, enabled: inputActive))
                {
                    _mapSortMode = sm;
                }
                btnX += sBtnW + 4;
            }
            btnX += 4;

            string top100Lbl = Loc.T("Top-100 only", "Только топ-100");
            int top100BtnW = Math.Max(Math.Clamp((int)(96 * uiS), 74, 130), Theme.MeasureText(top100Lbl, 9) + 16);
            if (Theme.DrawButton(btnX, by, top100BtnW, btnH, top100Lbl, _filterOnlyTop100, 9, enabled: inputActive))
            {
                _filterOnlyTop100 = !_filterOnlyTop100;
            }

            int summaryAvailW = (x + w - 24) - (btnX + top100BtnW + 10);
            if (summaryAvailW > 90)
            {
                float totalMapPts = 0f;
                int top50Count = 0;
                for (int m = 0; m < maps.Count; m++)
                {
                    totalMapPts += maps[m].Points;
                    if (maps[m].RankOnMap is > 0 and <= 50) top50Count++;
                }
                string summaryStr = Theme.TruncateText(Loc.T($"Maps: {maps.Count} | {totalMapPts:F0} pts | Top-50: {top50Count}", $"Карт: {maps.Count} | {totalMapPts:F0} очк. | Топ-50: {top50Count}"), summaryAvailW, 9);
                int sumW = Theme.MeasureText(summaryStr, 9);
                Theme.DrawText(summaryStr, x + w - 24 - sumW, by + (btnH - Theme.GetScaledFontSize(9)) / 2, 9, Theme.NeonCyan);
            }

            int tableY = toolY + toolH + 8;
            int colHeaderH = (int)(24 * uiS);
            int tableAvailW = w - 32;

            Theme.DrawVguiOutset(x + 16, tableY, tableAvailW, colHeaderH, Theme.BgPanelHeader);

            // Subtract fixed thumbnail width before computing proportional columns so total width NEVER overflows!
            int colThumbW = (int)(58 * uiS);
            int remW = Math.Max(200, tableAvailW - colThumbW - 22);
            int colIdxW  = (int)(remW * 0.05f);
            int colNameW = (int)(remW * 0.27f);
            int colTimeW = (int)(remW * 0.14f);
            int colRankW = (int)(remW * 0.19f);
            int colAttW  = (int)(remW * 0.10f);
            int colPtsW  = (int)(remW * 0.11f);

            int thX = x + 22;
            int thY = tableY + (colHeaderH - Theme.GetScaledFontSize(8)) / 2;
            Theme.DrawText("#", thX, thY, 8, Theme.TextMuted); thX += colIdxW;
            Theme.DrawText(Loc.T("Map", "Карта"), thX + colThumbW + 4, thY, 8, Theme.TextMuted); thX += colThumbW + colNameW;
            Theme.DrawText(Loc.T("Time (PB)", "Время (PB)"), thX, thY, 8, Theme.TextMuted); thX += colTimeW;
            Theme.DrawText(Loc.T("Map Rank", "Место на карте"), thX, thY, 8, Theme.TextMuted); thX += colRankW;
            Theme.DrawText(Loc.T("Attempts", "Попытки"), thX, thY, 8, Theme.TextMuted); thX += colAttW;
            Theme.DrawText(Loc.T("Points", "Очки"), thX, thY, 8, Theme.TextMuted); thX += colPtsW;
            Theme.DrawText(Loc.T("Date", "Дата"), thX, thY, 8, Theme.TextMuted);

            int listY = tableY + colHeaderH + 2;
            int listH = Math.Max(60, h - (listY - y) - 10);
            Theme.DrawVguiInset(x + 16, listY - 1, tableAvailW, listH + 2, Theme.BgDeepWell);

            // Cache filtered & sorted map list so we don't allocate/sort 144x/sec
            string filterKey = $"{_mapSearchQuery}|{_filterOnlyTop100}|{_mapSortMode}";
            if (_lastMapFilterKey != filterKey || _lastMapSourceCount != maps.Count)
            {
                _lastMapFilterKey = filterKey;
                _lastMapSourceCount = maps.Count;

                IEnumerable<KzMapRecord> filtered = maps;
                if (!string.IsNullOrWhiteSpace(_mapSearchQuery))
                {
                    string q = _mapSearchQuery.Trim();
                    filtered = filtered.Where(m => m.MapName.Contains(q, StringComparison.OrdinalIgnoreCase));
                }
                if (_filterOnlyTop100)
                {
                    filtered = filtered.Where(m => m.RankOnMap > 0 && m.RankOnMap <= 100);
                }

                _cachedSortedMaps = _mapSortMode switch
                {
                    0 => filtered.OrderByDescending(m => m.Points).ToList(),
                    1 => filtered.OrderBy(m => m.RankOnMap > 0 ? m.RankOnMap : 999999).ToList(),
                    2 => filtered.OrderBy(m => ParseMapTimeSeconds(m.TimeStr)).ToList(),
                    3 => filtered.OrderByDescending(m => m.Attempts).ToList(),
                    4 => filtered.OrderBy(m => m.MapName, StringComparer.OrdinalIgnoreCase).ToList(),
                    _ => filtered.ToList()
                };
            }

            var sortedList = _cachedSortedMaps;
            int rowH = (int)(42 * uiS);
            int totalContentH = sortedList.Count * rowH;
            float maxScroll = Math.Max(0, totalContentH - listH);

            if (inputActive && mouse.X >= x + 16 && mouse.X <= x + w - 16 && mouse.Y >= listY && mouse.Y <= listY + listH)
            {
                _mapsScrollY -= Raylib.GetMouseWheelMove() * 45;
                _mapsScrollY = Math.Clamp(_mapsScrollY, 0, maxScroll);
            }

            Theme.BeginClip(x + 16, listY, tableAvailW, listH);
            if (sortedList.Count == 0)
            {
                string emptyTitle = string.IsNullOrWhiteSpace(_mapSearchQuery)
                    ? Loc.T("No completed KZ maps synced", "Пройденные KZ карты не синхронизированы")
                    : Loc.T("No maps match the search", "Карты по запросу не найдены");
                string emptySub = string.IsNullOrWhiteSpace(_mapSearchQuery)
                    ? Loc.T("Press Sync in the profile header or finish a map in CS2 with -condebug.", "Нажмите \"Синхр.\" в шапке профиля или пройдите карту в CS2 с -condebug.")
                    : Loc.T("Try changing the search filter.", "Попробуйте изменить фильтр поиска.");
                int etw = Theme.MeasureText(emptyTitle, 11);
                int esw = Theme.MeasureText(emptySub, 9);
                int midY = listY + listH / 2 - 18;
                Theme.DrawText(emptyTitle, x + 16 + (tableAvailW - etw) / 2, midY, 11, Theme.TextMuted);
                Theme.DrawText(emptySub, x + 16 + (tableAvailW - esw) / 2, midY + 20, 9, Theme.TextDim);
            }
            for (int i = 0; i < sortedList.Count; i++)
            {
                var map = sortedList[i];
                int ry = listY + i * rowH - (int)_mapsScrollY;

                if (ry + rowH < listY - 20 || ry > listY + listH + 20) continue;

                bool isHover = inputActive && Theme.IsPointInActiveClip(mouse) &&
                               mouse.X >= x + 16 && mouse.X <= x + w - 16 && mouse.Y >= ry && mouse.Y <= ry + rowH;
                Color rowBg = isHover ? Theme.BgButtonHover : (i % 2 == 0 ? Theme.BgDeepWell : new Color(Theme.BgRecessed.R, Theme.BgRecessed.G, Theme.BgRecessed.B, (byte)120));
                Raylib.DrawRectangle(x + 16, ry, tableAvailW, rowH - 2, rowBg);

                if (isHover)
                {
                    Raylib.DrawRectangleLines(x + 16, ry, tableAvailW, rowH - 2, Theme.NeonCyan);
                    Raylib.DrawRectangle(x + 16, ry, 3, rowH - 2, Theme.NeonCyan);
                }

                int rx = x + 22;

                Theme.DrawText($"{i + 1}", rx, ry + (rowH - Theme.GetScaledFontSize(9)) / 2, 9, Theme.TextDim);
                rx += colIdxW;

                int thumbW = (int)(50 * uiS);
                int thumbH = (int)(28 * uiS);
                int thumbY = ry + (rowH - thumbH) / 2;

                var mapTex = MapImageCache.GetMapTexture(map.MapName);
                if (mapTex.HasValue && mapTex.Value.Id > 0)
                {
                    Raylib.DrawTexturePro(
                        mapTex.Value,
                        new Rectangle(0, 0, mapTex.Value.Width, mapTex.Value.Height),
                        new Rectangle(rx, thumbY, thumbW, thumbH),
                        Vector2.Zero, 0f, Color.White);
                    Raylib.DrawRectangleLines(rx, thumbY, thumbW, thumbH, Theme.BevelDark);
                }
                else
                {
                    Theme.DrawVguiInset(rx, thumbY, thumbW, thumbH, Theme.BgRecessed);
                    string mapPh = Loc.T("Map", "Карта");
                    Theme.DrawText(mapPh, rx + (thumbW - Theme.MeasureText(mapPh, 8)) / 2, thumbY + (thumbH - Theme.GetScaledFontSize(8)) / 2, 8, Theme.TextDim);
                }

                int nameX = rx + colThumbW + 4;
                Color mapCol = map.RankOnMap is > 0 and <= 50 ? Theme.NeonGold : (map.RankOnMap is > 0 and <= 100 ? Theme.NeonGreen : Theme.TextWhite);
                Theme.DrawText(Theme.TruncateText(map.MapName, colNameW - 8, 10), nameX, ry + (rowH - Theme.GetScaledFontSize(10)) / 2, 10, mapCol);

                rx += colThumbW + colNameW;

                Theme.DrawText(Theme.TruncateText(map.TimeStr, colTimeW - 6, 10), rx, ry + (rowH - Theme.GetScaledFontSize(10)) / 2, 10, Theme.NeonCyan);
                rx += colTimeW;

                if (map.RankOnMap > 0)
                {
                    if (map.RankOnMap <= 50 || map.RankOnMap <= 100)
                    {
                        bool top50 = map.RankOnMap <= 50;
                        Color pCol = top50 ? Theme.NeonGold : Theme.NeonGreen;
                        int pillW = Math.Max(40, colRankW - 10);
                        int pillH = (int)(20 * uiS);
                        int py = ry + (rowH - pillH) / 2;
                        Theme.DrawVguiInset(rx, py, pillW, pillH, Theme.BgDeepWell);
                        Raylib.DrawRectangleLines(rx, py, pillW, pillH, pCol);
                        string pTxt = Theme.TruncateText(top50 ? $"T50 #{map.PositionStr}" : $"T100 #{map.PositionStr}", pillW - 10, 8);
                        Theme.DrawText(pTxt, rx + 5, py + (pillH - Theme.GetScaledFontSize(8)) / 2, 8, pCol);
                    }
                    else
                    {
                        Theme.DrawText(Theme.TruncateText($"#{map.PositionStr}", colRankW - 6, 9), rx, ry + (rowH - Theme.GetScaledFontSize(9)) / 2, 9, Theme.TextWhite);
                    }
                }
                else
                {
                    Theme.DrawText(Theme.TruncateText(map.PositionStr, colRankW - 6, 9), rx, ry + (rowH - Theme.GetScaledFontSize(9)) / 2, 9, Theme.TextDim);
                }
                rx += colRankW;

                Theme.DrawText(Loc.T($"{map.Attempts} att", $"{map.Attempts} поп."), rx, ry + (rowH - Theme.GetScaledFontSize(9)) / 2, 9, Theme.TextMuted);
                rx += colAttW;

                string ptsStr = map.Points > 0 ? $"+{map.Points:F1}" : "0.0";
                Theme.DrawText(ptsStr, rx, ry + (rowH - Theme.GetScaledFontSize(10)) / 2, 10, Theme.NeonGold);
                rx += colPtsW;

                int dateAvail = (x + 16 + tableAvailW) - rx - 10;
                if (dateAvail > 24)
                {
                    Theme.DrawText(Theme.TruncateText(map.DateStr, dateAvail, 8), rx, ry + (rowH - Theme.GetScaledFontSize(8)) / 2, 8, Theme.TextDim);
                }
            }
            Theme.EndClip();

            if (maxScroll > 0)
            {
                int sbX = x + w - 22;
                int sbY = listY;
                int sbH = listH;
                float thumbPct = Math.Clamp(listH / (float)totalContentH, 0.15f, 1.0f);
                int thumbH = (int)(sbH * thumbPct);
                int thumbY = sbY + (int)((sbH - thumbH) * (_mapsScrollY / maxScroll));
                Raylib.DrawRectangle(sbX, sbY, 4, sbH, Theme.BgRecessed);
                Raylib.DrawRectangle(sbX, thumbY, 4, thumbH, Theme.NeonCyan);
            }
        }

        // =========================================================================
        // TAB 3: DEEP AI & BIOMECHANICS ANALYTICS (PER-JUMP-TYPE FILTERED GRAPH & DRILLS)
        // =========================================================================
        private void DrawDeepAnalyticsTab(int x, int y, int w, int h, float scale, UserProfile prof, bool inputActive = true)
        {
            var cs = prof.Cybershoke;
            float uiS = MathF.Min(scale, 1.25f);
            Vector2 mouse = inputActive ? Raylib.GetMousePosition() : new Vector2(-99999, -99999);

            int colGap = 14;
            float splitRatio = w > 1200 ? 0.48f : 0.45f;
            int col1W = (int)(w * splitRatio);
            int col2W = w - col1W - colGap;
            int col1X = x;
            int col2X = col1X + col1W + colGap;

            if (!Theme.IsFlatOled)
            {
                Theme.DrawTechnicalBox(col1X, y, col1W, h, null, Theme.Border, Theme.BgPanel, false);
            }
            else
            {
                Raylib.DrawLine(col1X + col1W + colGap / 2, y, col1X + col1W + colGap / 2, y + h - 4, Theme.Border);
            }

            int pHeaderH = (int)(36 * uiS);
            if (!Theme.IsFlatOled)
            {
                Raylib.DrawRectangle(col1X + 1, y + 1, col1W - 2, pHeaderH - 1, Theme.BgPanelHeader);
                Raylib.DrawLine(col1X + 1, y + pHeaderH, col1X + col1W - 2, y + pHeaderH, Theme.Border);
            }

            string graphTitle = Loc.T("Progression Graph", "График прогресса");
            Theme.DrawText(graphTitle, col1X + 12, y + (pHeaderH - Theme.GetScaledFontSize(10)) / 2, 10, Theme.NeonCyan);

            string[] mNames = { Loc.T("Dist", "Дист"), Loc.T("Sync", "Синхр"), Loc.T("Pre", "Пре"), Loc.T("Ovl%", "Перекр%") };
            int gBtnH = (int)(22 * uiS);
            int gBtnW = Math.Clamp((col1W - Theme.MeasureText(graphTitle, 10) - 34) / 4, 42, (int)(66 * uiS));
            int gTotalW = gBtnW * 4 + 9;
            int gBtnX = col1X + col1W - gTotalW - 10;
            int gBtnY = y + (pHeaderH - gBtnH) / 2;

            for (int m = 0; m < 4; m++)
            {
                if (Theme.DrawButton(gBtnX, gBtnY, gBtnW, gBtnH, mNames[m], _graphMetric == m, 8, enabled: inputActive))
                {
                    _graphMetric = m;
                }
                gBtnX += gBtnW + 3;
            }

            // Jump Type Selector Pills (All 7 Standard Cybershoke Jump Types)
            int jToolY = y + pHeaderH + 6;
            int jToolH = (int)(24 * uiS);
            int availPillsW = col1W - 28;
            var quickTypes = CybershokeKzProfile.StandardJumpTypes;
            int jbW = Math.Max(36, (availPillsW - (quickTypes.Length - 1) * 3) / quickTypes.Length);
            int jbX = col1X + 14;

            foreach (var jt in quickTypes)
            {
                var (_, code, _) = CybershokeKzProfile.GetJumpTypeMeta(jt);
                if (Theme.DrawButton(jbX, jToolY, jbW, jToolH, $"[{code}]", _selectedGraphJumpType == jt, 8, enabled: inputActive))
                {
                    _selectedGraphJumpType = jt;
                    _selectedTrajectoryJumpIndex = -2;
                }
                jbX += jbW + 3;
            }

            int sampleToolY = jToolY + jToolH + 5;
            int sampleToolH = (int)(20 * uiS);
            string sampleLbl = Loc.T("Sample:", "Выборка:");
            Theme.DrawText(sampleLbl, col1X + 14, sampleToolY + (sampleToolH - Theme.GetScaledFontSize(8)) / 2, 8, Theme.TextMuted);

            int[] sampleSizes = { 10, 20, 50, 100 };
            int smBtnW = (int)(40 * uiS);
            int smBtnX = col1X + 14 + Theme.MeasureText(sampleLbl, 8) + 8;
            for (int sIdx = 0; sIdx < sampleSizes.Length; sIdx++)
            {
                int szVal = sampleSizes[sIdx];
                if (Theme.DrawButton(smBtnX, sampleToolY, smBtnW, sampleToolH, $"{szVal}", _graphSampleSize == szVal, 8, enabled: inputActive))
                {
                    _graphSampleSize = szVal;
                    _selectedTrajectoryJumpIndex = -2;
                }
                smBtnX += smBtnW + 4;
            }

            int cardH = (int)(78 * uiS);
            int graphY = sampleToolY + sampleToolH + 6;
            int cardY = y + h - cardH - 10;
            int graphW = col1W - 28;
            int graphH = Math.Max((int)(120 * uiS), cardY - graphY - 8);

            // Share the exact same jump list between TimelineGraph and 2D Trajectory Analyzer!
            var normFilter = CybershokeKzProfile.NormalizeJumpType(_selectedGraphJumpType);
            var sharedJumps = GetJumpHistoryForAnalytics(normFilter, cs, _graphSampleSize);

            try
            {
                Theme.HudScope = true;
                DrawTimelineGraph(col1X + 14, graphY, graphW, graphH, _graphMetric, normFilter, sharedJumps, scale, mouse, inputActive);
            }
            finally { Theme.HudScope = false; }
            DrawAdComparisonCard(col1X + 14, cardY, col1W - 28, cardH, uiS, prof);

            if (!Theme.IsFlatOled)
                Theme.DrawTechnicalBox(col2X, y, col2W, h, null, Theme.Border, Theme.BgPanel, false);
            try
            {
                Draw2DTrajectoryAnalyzer(col2X, y, col2W, h, normFilter, sharedJumps, cs, prof, scale, mouse, inputActive);
            }
            finally { Theme.HudScope = false; }
        }

        private static void DrawAdComparisonCard(int cx, int cy, int cw, int cardH, float uiS, UserProfile prof)
        {
            Theme.DrawTechnicalBox(cx, cy, cw, cardH, Loc.T("A vs D Biomechanics", "Биомеханика A и D"), Theme.Border, Theme.BgPanel, false, Theme.NeonCyan);

            int topPad = Math.Max(18, Theme.GetScaledFontSize(9) + 6) + 4;
            int halfW = (cw - 20) / 2;
            int ly = cy + topPad;
            int boxH = Math.Max(36, cardH - topPad - 6);

            Theme.DrawVguiInset(cx + 6, ly, halfW, boxH, Theme.BgDeepWell);
            Theme.DrawText(Loc.T("Left [A]:", "Влево [A]:"), cx + 12, ly + 4, 8, Theme.NeonCyan);
            Theme.DrawText(Theme.TruncateText(Loc.T($"Sync {prof.LeftAvgSync:F0}% | {prof.LeftAvgAngle:F1}°", $"Синхр {prof.LeftAvgSync:F0}% | {prof.LeftAvgAngle:F1}°"), halfW - 14, 8), cx + 12, ly + (int)(18 * uiS), 8, Theme.TextWhite);
            Theme.DrawText(Theme.TruncateText(Loc.T($"Overlap: {prof.LeftAvgOverlap:F1} ms", $"Перекрытие: {prof.LeftAvgOverlap:F1} мс"), halfW - 14, 8), cx + 12, ly + boxH - Theme.GetScaledFontSize(8) - 4, 8, Theme.TextDim);

            int rx = cx + 6 + halfW + 8;
            Theme.DrawVguiInset(rx, ly, halfW, boxH, Theme.BgDeepWell);
            Theme.DrawText(Loc.T("Right [D]:", "Вправо [D]:"), rx + 12, ly + 4, 8, Theme.NeonOrange);
            Theme.DrawText(Theme.TruncateText(Loc.T($"Sync {prof.RightAvgSync:F0}% | {prof.RightAvgAngle:F1}°", $"Синхр {prof.RightAvgSync:F0}% | {prof.RightAvgAngle:F1}°"), halfW - 14, 8), rx + 12, ly + (int)(18 * uiS), 8, Theme.TextWhite);
            Theme.DrawText(Theme.TruncateText(Loc.T($"Overlap: {prof.RightAvgOverlap:F1} ms", $"Перекрытие: {prof.RightAvgOverlap:F1} мс"), halfW - 14, 8), rx + 12, ly + boxH - Theme.GetScaledFontSize(8) - 4, 8, Theme.TextDim);
        }

        // Single canonical distance tier threshold source used everywhere (GetKzTier, Graph legend, 2D Trajectory, NextTier)
        public static (float Impressive, float Perfect, float Godlike, float Ownage, float Wrecker) GetTierThresholds(string jumpType)
        {
            return CybershokeKzProfile.NormalizeJumpType(jumpType) switch
            {
                "Bunnyhop"       => (275f, 280f, 286f, 292f, 295f),
                "Multi Bunnyhop" => (280f, 285f, 292f, 298f, 302f),
                "Weird Jump"     => (265f, 275f, 280f, 284f, 286f),
                "Ladder Jump"    => (160f, 170f, 180f, 190f, 195f),
                "Ladderhop"      => (255f, 265f, 270f, 274f, 278f),
                _                => (265f, 270f, 275f, 280f, 284f) // Long Jump, Jumpbug, SW, BW
            };
        }

        public static (string Name, string Badge, Color DotColor, Color GlowColor) GetKzTier(string jumpType, float dist)
        {
            var (impressiveDist, perfectDist, godlikeDist, ownageDist, wreckerDist) = GetTierThresholds(jumpType);

            if (Theme.IsFlatOled)
            {
                if (dist >= wreckerDist)    return ("WRECKER", "WRECKER", new Color((byte)255, (byte)255, (byte)255, (byte)255), Color.Blank);
                if (dist >= ownageDist)     return ("OWNAGE", "OWNAGE", new Color((byte)250, (byte)250, (byte)250, (byte)255), Color.Blank);
                if (dist >= godlikeDist)    return ("GODLIKE", "GODLIKE", new Color((byte)238, (byte)238, (byte)238, (byte)255), Color.Blank);
                if (dist >= perfectDist)    return ("PERFECT", "PERFECT", new Color((byte)216, (byte)216, (byte)216, (byte)255), Color.Blank);
                if (dist >= impressiveDist) return ("IMPRESSIVE", "IMPRESSIVE", new Color((byte)190, (byte)190, (byte)190, (byte)255), Color.Blank);
                return ("NORMAL", "NORMAL", Theme.TextMuted, Color.Blank);
            }

            if (dist >= wreckerDist)
                return ("WRECKER", "WRECKER", Theme.NeonPurple, new Color(213, 0, 249, 75));
            if (dist >= ownageDist)
                return ("OWNAGE", "OWNAGE", Theme.NeonGold, new Color(255, 215, 0, 75));
            if (dist >= godlikeDist)
                return ("GODLIKE", "GODLIKE", Theme.NeonRed, new Color(255, 23, 68, 75));
            if (dist >= perfectDist)
                return ("PERFECT", "PERFECT", Theme.NeonGreen, new Color(0, 230, 118, 45));
            if (dist >= impressiveDist)
                return ("IMPRESSIVE", "IMPRESSIVE", Theme.NeonCyan, new Color(0, 229, 255, 35));

            return ("NORMAL", "NORMAL", Theme.TextDim, Color.Blank);
        }

        public static (string Name, string Badge, Color DotColor, Color GlowColor) GetBlockTier(string jumpType, float blockDist)
        {
            string norm = CybershokeKzProfile.NormalizeJumpType(jumpType);

            float wreckerBlock, ownageBlock, godlikeBlock, perfectBlock, impressiveBlock;

            switch (norm)
            {
                case "Bunnyhop":
                    // CS2 BHOP Block Tiers
                    wreckerBlock = 286.0f;
                    ownageBlock = 282.0f;
                    godlikeBlock = 276.0f;
                    perfectBlock = 270.0f;
                    impressiveBlock = 264.0f;
                    break;

                case "Multi Bunnyhop":
                    // CS2 MBHOP Block Tiers
                    wreckerBlock = 292.0f;
                    ownageBlock = 288.0f;
                    godlikeBlock = 282.0f;
                    perfectBlock = 275.0f;
                    impressiveBlock = 268.0f;
                    break;

                case "Weird Jump":
                    // CS2 WJ Block Tiers
                    wreckerBlock = 278.0f;
                    ownageBlock = 274.0f;
                    godlikeBlock = 270.0f;
                    perfectBlock = 265.0f;
                    impressiveBlock = 258.0f;
                    break;

                case "Ladder Jump":
                    // CS2 Ladder Jump Block Tiers
                    wreckerBlock = 185.0f;
                    ownageBlock = 180.0f;
                    godlikeBlock = 170.0f;
                    perfectBlock = 160.0f;
                    impressiveBlock = 150.0f;
                    break;

                case "Ladderhop":
                    // CS2 Ladderhop Block Tiers
                    wreckerBlock = 274.0f;
                    ownageBlock = 270.0f;
                    godlikeBlock = 266.0f;
                    perfectBlock = 260.0f;
                    impressiveBlock = 252.0f;
                    break;

                case "Sideways Jump":
                case "Backwards Jump":
                case "Long Jump":
                case "Jumpbug":
                default:
                    // CS2 Block Tiers for LJ / SW / BW / JB:
                    // 275 блок - это Godlike
                    // WRECKER: 280+ (Purple)
                    // OWNAGE: 277 - 279 (Gold)
                    // GODLIKE: 274 - 276 (Red, т.е. 275 блок здесь)
                    // PERFECT: 268 - 273 (Green)
                    // IMPRESSIVE: 262 - 267 (Cyan)
                    wreckerBlock = 280.0f;
                    ownageBlock = 277.0f;
                    godlikeBlock = 274.0f;
                    perfectBlock = 268.0f;
                    impressiveBlock = 262.0f;
                    break;
            }

            if (Theme.IsFlatOled)
            {
                if (blockDist >= wreckerBlock)    return ("WRECKER", "WRECKER", new Color((byte)255, (byte)255, (byte)255, (byte)255), Color.Blank);
                if (blockDist >= ownageBlock)     return ("OWNAGE", "OWNAGE", new Color((byte)250, (byte)250, (byte)250, (byte)255), Color.Blank);
                if (blockDist >= godlikeBlock)    return ("GODLIKE", "GODLIKE", new Color((byte)238, (byte)238, (byte)238, (byte)255), Color.Blank);
                if (blockDist >= perfectBlock)    return ("PERFECT", "PERFECT", new Color((byte)216, (byte)216, (byte)216, (byte)255), Color.Blank);
                if (blockDist >= impressiveBlock) return ("IMPRESSIVE", "IMPRESSIVE", new Color((byte)190, (byte)190, (byte)190, (byte)255), Color.Blank);
                return ("NORMAL", "NORMAL", Theme.TextMuted, Color.Blank);
            }

            if (blockDist >= wreckerBlock)
                return ("WRECKER", "WRECKER", Theme.NeonPurple, new Color(213, 0, 249, 75));
            if (blockDist >= ownageBlock)
                return ("OWNAGE", "OWNAGE", Theme.NeonGold, new Color(255, 215, 0, 75));
            if (blockDist >= godlikeBlock)
                return ("GODLIKE", "GODLIKE", Theme.NeonRed, new Color(255, 23, 68, 75));
            if (blockDist >= perfectBlock)
                return ("PERFECT", "PERFECT", Theme.NeonGreen, new Color(0, 230, 118, 45));
            if (blockDist >= impressiveBlock)
                return ("IMPRESSIVE", "IMPRESSIVE", Theme.NeonCyan, new Color(0, 229, 255, 35));

            return ("NORMAL", "NORMAL", Theme.TextDim, Color.Blank);
        }

        private static List<CS2ConsoleEvent> GetJumpHistoryForAnalytics(string normFilter, CybershokeKzProfile cs, int sampleSize = 30)
        {
            // 1. Check persistent per-type jump history (keeps up to 200 jumps per type)
            var typeJumps = cs.GetJumpsForType(normFilter);
            if (typeJumps.Count > 0)
            {
                return typeJumps.Take(sampleSize).Reverse().ToList();
            }

            // 2. Fallback to RecentJumps buffer
            var filtered = cs.RecentJumps
                .Where(j => CybershokeKzProfile.NormalizeJumpType(j.JumpType) == normFilter && j.Distance > 140f)
                .ToList();

            if (filtered.Count > 0)
            {
                return filtered.Take(sampleSize).Reverse().ToList();
            }

            // Fallback: if user has a PB recorded from Cybershoke/Console, seed with initial point
            var pb = cs.GetOrCreate(normFilter);
            if (pb.PBDist > 0)
            {
                return new List<CS2ConsoleEvent>
                {
                    new()
                    {
                        JumpType = normFilter,
                        Distance = pb.PBDist,
                        Strafes = pb.PBStrafes > 0 ? pb.PBStrafes : 8,
                        Sync = pb.PBSync > 0 ? pb.PBSync : 80f,
                        PreSpeed = pb.PBPreSpeed > 0 ? pb.PBPreSpeed : 275f,
                        MaxSpeed = pb.PBMaxSpeed > 0 ? pb.PBMaxSpeed : 340f,
                        AvgOverlap = pb.AvgOverlap,
                        AvgBadAngles = pb.AvgBadAngles,
                        IsPB = true
                    }
                };
            }

            return new List<CS2ConsoleEvent>();
        }

        private void DrawTimelineGraph(int gx, int gy, int gw, int gh, int metric, string normFilter, List<CS2ConsoleEvent> jumps, float scale, Vector2 mouse, bool inputActive)
        {
            float uiS = MathF.Min(scale, 1.25f);
            Theme.DrawVguiScreen(gx, gy, gw, gh, false);

            var points = new List<float>(jumps.Count);
            var labels = new List<string>(jumps.Count);

            foreach (var jmp in jumps)
            {
                float val = metric switch
                {
                    0 => jmp.Distance,
                    1 => jmp.Sync,
                    2 => jmp.PreSpeed,
                    3 => jmp.AvgOverlap,
                    _ => jmp.Distance
                };
                points.Add(val);
                var jTier = GetKzTier(normFilter, jmp.Distance);
                labels.Add(Loc.T($"{jTier.Badge} {jmp.Distance:F2}u ({jmp.Sync:F0}% sync, {jmp.Strafes} str)", $"{jTier.Badge} {jmp.Distance:F2}u ({jmp.Sync:F0}% синхр, {jmp.Strafes} стр)"));
            }

            if (points.Count == 0)
            {
                string emptyMsg1 = Loc.T("No jump data recorded", "Данные прыжков отсутствуют");
                string emptyMsg2 = Loc.T("Perform jumps in CS2 to build the progression graph.", "Выполните прыжки в CS2 для графика прогресса.");
                int em1W = Theme.MeasureText(emptyMsg1, 10);
                int em2W = Theme.MeasureText(emptyMsg2, 8);
                Theme.DrawText(emptyMsg1, gx + (gw - em1W) / 2, gy + gh / 2 - 12, 10, Theme.TextMuted);
                Theme.DrawText(emptyMsg2, gx + (gw - em2W) / 2, gy + gh / 2 + 8, 8, Theme.TextDim);
                return;
            }

            float minVal = points.Min();
            float maxVal = points.Max();
            float valRange = Math.Max(maxVal - minVal, metric == 0 ? 8f : 10f);
            minVal -= valRange * 0.1f;
            maxVal += valRange * 0.1f;

            if (_lastAnimMetric != metric || _lastAnimGraphJumpType != normFilter)
            {
                _lastAnimMetric = metric;
                _lastAnimGraphJumpType = normFilter;
                _graphDrawProgress = 0.0f;
            }
            _graphDrawProgress = MathF.Min(1.0f, _graphDrawProgress + Raylib.GetFrameTime() * 2.2f);

            int padL = (int)(46 * uiS);
            int padR = (int)(14 * uiS);
            int padT = (int)(14 * uiS);
            int padB = (int)(24 * uiS);
            int plotW = Math.Max(40, gw - padL - padR);
            int plotH = Math.Max(40, gh - padT - padB);
            float baseLineY = gy + padT + plotH;

            Theme.BeginClip(gx + 1, gy + 1, gw - 2, gh - 2);

            for (int line = 0; line <= 4; line++)
            {
                float fract = line / 4f;
                int ly = gy + padT + (int)(plotH * (1f - fract));
                for (int dx = gx + padL; dx < gx + gw - padR; dx += 8)
                {
                    Raylib.DrawLine(dx, ly, dx + 3, ly, new Color(255, 255, 255, 18));
                }

                float lineVal = minVal + (maxVal - minVal) * fract;
                string unitLabel = metric switch { 0 => "u", 1 => "%", 2 => "u/s", 3 => "%", _ => "" };
                Theme.DrawText($"{lineVal:F0}{unitLabel}", gx + 4, ly - Theme.GetScaledFontSize(8) / 2, 8, Theme.TextDim);
            }

            Vector2[] screenPoints = new Vector2[points.Count];
            float stepX = points.Count > 1 ? (plotW / (float)(points.Count - 1)) : 0f;

            for (int i = 0; i < points.Count; i++)
            {
                float px = points.Count == 1 ? (gx + padL + plotW * 0.5f) : (gx + padL + i * stepX);
                float normY = (points[i] - minVal) / (maxVal - minVal);
                float py = gy + padT + plotH * (1f - normY);
                screenPoints[i] = new Vector2(px, py);
            }

            int visiblePtCount = Math.Max(1, (int)(screenPoints.Length * _graphDrawProgress));

            Color lineAccent = Theme.IsFlatOled ? new Color((byte)220, (byte)220, (byte)220, (byte)150) : new Color((byte)0, (byte)229, (byte)255, (byte)120);
            Color dropAccent = Theme.IsFlatOled ? new Color((byte)255, (byte)255, (byte)255, (byte)18) : new Color((byte)0, (byte)229, (byte)255, (byte)25);

            for (int i = 0; i < visiblePtCount; i++)
            {
                Vector2 pt = screenPoints[i];
                for (int dy = (int)pt.Y; dy < (int)baseLineY; dy += 6)
                {
                    Raylib.DrawLine((int)pt.X, dy, (int)pt.X, Math.Min((int)baseLineY, dy + 2), dropAccent);
                }
            }

            for (int i = 0; i < visiblePtCount - 1; i++)
            {
                Vector2 p1 = screenPoints[i];
                Vector2 p2 = screenPoints[i + 1];

                for (float sx = p1.X; sx < p2.X; sx += 4f)
                {
                    Raylib.DrawRectangle((int)sx, (int)p1.Y, 2, 2, lineAccent);
                }

                float yStart = MathF.Min(p1.Y, p2.Y);
                float yEnd = MathF.Max(p1.Y, p2.Y);
                for (float sy = yStart; sy < yEnd; sy += 4f)
                {
                    Raylib.DrawRectangle((int)p2.X, (int)sy, 2, 2, lineAccent);
                }
            }

            string? hoverTooltip = null;
            Vector2 tooltipPos = Vector2.Zero;
            float timeAnim = (float)Raylib.GetTime();

            for (int i = 0; i < visiblePtCount; i++)
            {
                Vector2 pt = screenPoints[i];
                bool isPtHover = inputActive && Vector2.Distance(mouse, pt) < 12f;
                bool isSelected = (_selectedTrajectoryJumpIndex == i);

                float jDist = jumps[i].Distance;
                var tier = GetKzTier(normFilter, jDist);
                Color nodeCol = tier.DotColor;

                if (isPtHover)
                {
                    hoverTooltip = labels[i];
                    tooltipPos = pt;

                    if (Raylib.IsMouseButtonPressed(MouseButton.Left))
                    {
                        _selectedTrajectoryJumpIndex = i;
                        _trajectoryDrawProgress = 0.0f;
                    }
                }

                float pulse = (!Theme.IsFlatOled && isSelected) ? (MathF.Sin(timeAnim * 5f) * 2.5f + 4.5f) : (isPtHover ? 3.5f : (isSelected ? 3.5f : 0f));
                if (pulse > 0)
                {
                    Color ringCol = Theme.IsFlatOled ? new Color((byte)255, (byte)255, (byte)255, (byte)130) : new Color((byte)0, (byte)229, (byte)255, (byte)100);
                    Raylib.DrawRectangleLines((int)pt.X - 5 - (int)pulse, (int)pt.Y - 5 - (int)pulse, 10 + (int)pulse * 2, 10 + (int)pulse * 2, ringCol);
                }

                Raylib.DrawRectangle((int)pt.X - 3, (int)pt.Y - 3, 6, 6, isSelected ? Theme.NeonGold : nodeCol);
                Raylib.DrawRectangleLines((int)pt.X - 4, (int)pt.Y - 4, 8, 8, isSelected ? Theme.TextWhite : Theme.Border);
                Raylib.DrawRectangle((int)pt.X - 1, (int)pt.Y - 1, 2, 2, Theme.TextWhite);
            }

            if (_graphDrawProgress < 0.99f && visiblePtCount > 0)
            {
                Vector2 headPt = screenPoints[visiblePtCount - 1];
                Raylib.DrawCircle((int)headPt.X, (int)headPt.Y, 5f, Theme.NeonCyan);
            }

            // Canonical legend derived directly from GetTierThresholds
            var (_, perfD, godD, ownD, wreckD) = GetTierThresholds(normFilter);
            string legendStr = $"W:{wreckD:F0}+ | O:{ownD:F0}+ | G:{godD:F0}+ | P:{perfD:F0}+";
            Theme.DrawText(Theme.TruncateText(legendStr, gw - padL - 8, 8), gx + padL, gy + gh - Theme.GetScaledFontSize(8) - 4, 8, Theme.TextDim);

            if (hoverTooltip != null)
            {
                int tipTextW = Theme.MeasureText(hoverTooltip, 8);
                int tipW = Math.Clamp(tipTextW + 14, 120, gw - 8);
                int tipH = Theme.GetScaledFontSize(8) + 10;
                int tx = Math.Clamp((int)tooltipPos.X - tipW / 2, gx + 4, gx + gw - tipW - 4);
                int ty = (int)tooltipPos.Y - tipH - 8;
                if (ty < gy + 4) ty = (int)tooltipPos.Y + 12;
                ty = Math.Clamp(ty, gy + 4, gy + gh - tipH - 4);

                Raylib.DrawRectangle(tx, ty, tipW, tipH, Theme.BgHudScreen);
                Raylib.DrawRectangleLines(tx, ty, tipW, tipH, Theme.NeonGold);
                Theme.DrawText(Theme.TruncateText(hoverTooltip, tipW - 10, 8), tx + 5, ty + (tipH - Theme.GetScaledFontSize(8)) / 2, 8, Theme.NeonGold);
            }

            Theme.EndClip();
        }

        private class TrajPoint
        {
            public Vector2 Pos;
            public int StrafeIndex;
            public float Speed;
            public float Sync;
            public bool IsOverlap;
            public bool IsBadAngle;
            public bool IsClean;
            public string Note = "";
        }

        private void Draw2DTrajectoryAnalyzer(int tx, int ty, int tw, int th, string normFilter, List<CS2ConsoleEvent> jumps, CybershokeKzProfile cs, UserProfile prof, float scale, Vector2 mouse, bool inputActive = true)
        {
            float uiS = MathF.Min(scale, 1.25f);
            if (!Theme.IsFlatOled)
            {
                Theme.DrawVguiOutset(tx, ty, tw, th, Theme.BgPanel);
                SvgIconManager.DrawKreedzWatermark(tx + 1, ty + 1, tw - 2, th - 2);
            }

            int headerH = (int)(36 * uiS);
            if (!Theme.IsFlatOled)
            {
                Raylib.DrawRectangle(tx + 1, ty + 1, tw - 2, headerH - 1, Theme.BgPanelHeader);
                Raylib.DrawLine(tx + 1, ty + headerH, tx + tw - 2, ty + headerH, Theme.BevelDark);
            }

            string trajTitle = Loc.T("2D Trajectory", "2D траектория");
            Theme.DrawText(trajTitle, tx + 12, ty + (headerH - Theme.GetScaledFontSize(10)) / 2, 10, Theme.NeonGold);

            int selBtnH = (int)(22 * uiS);
            int lastIdx = jumps.Count - 1;

            // Search full per-type history first (has StrafeBreakdown even for older PBs!)
            var perTypeHistory = cs.GetJumpsForType(normFilter);
            CS2ConsoleEvent? absolutePbJump = null;
            float maxFoundDist = -1;
            foreach (var j in perTypeHistory)
            {
                if (j.Distance > maxFoundDist)
                {
                    maxFoundDist = j.Distance;
                    absolutePbJump = j;
                }
            }

            var pbMeta = cs.GetOrCreate(normFilter);
            if (pbMeta.PBDist > 0f && pbMeta.PBDist > maxFoundDist)
            {
                maxFoundDist = pbMeta.PBDist;
                absolutePbJump = new CS2ConsoleEvent
                {
                    JumpType = normFilter,
                    Distance = pbMeta.PBDist,
                    Strafes = pbMeta.PBStrafes > 0 ? pbMeta.PBStrafes : 8,
                    Sync = pbMeta.PBSync > 0 ? pbMeta.PBSync : 80f,
                    PreSpeed = pbMeta.PBPreSpeed > 0 ? pbMeta.PBPreSpeed : 275f,
                    MaxSpeed = pbMeta.PBMaxSpeed > 0 ? pbMeta.PBMaxSpeed : 340f,
                    AvgOverlap = pbMeta.AvgOverlap,
                    AvgBadAngles = pbMeta.AvgBadAngles,
                    IsPB = true
                };
            }

            int pbJumpIdx = -1;
            if (absolutePbJump != null)
            {
                for (int k = 0; k < jumps.Count; k++)
                {
                    if (MathF.Abs(jumps[k].Distance - absolutePbJump.Distance) < 0.01f)
                    {
                        pbJumpIdx = k;
                        break;
                    }
                }
            }

            // Resolve activeJmp BEFORE drawing [LOG] button so [LOG] always opens the exact jump currently displayed
            CS2ConsoleEvent activeJmp;
            bool isAverageMode = (_selectedTrajectoryJumpIndex == -1);
            int activeIdx = _selectedTrajectoryJumpIndex;
            if (isAverageMode && jumps.Count > 0)
            {
                activeJmp = new CS2ConsoleEvent
                {
                    JumpType = normFilter,
                    Distance = jumps.Average(j => j.Distance),
                    Strafes = Math.Clamp((int)MathF.Round((float)jumps.Average(j => j.Strafes > 0 ? j.Strafes : 8)), 1, 16),
                    PreSpeed = jumps.Average(j => j.PreSpeed > 0 ? j.PreSpeed : 274.6f),
                    MaxSpeed = jumps.Average(j => j.MaxSpeed > 0 ? j.MaxSpeed : 335f),
                    Sync = jumps.Average(j => j.Sync > 0 ? j.Sync : 76f),
                    AvgOverlap = jumps.Average(j => j.AvgOverlap),
                    AvgBadAngles = jumps.Average(j => j.AvgBadAngles),
                    Deviation = jumps.Average(j => j.Deviation),
                    AvgWidth = jumps.Average(j => j.AvgWidth > 5f ? j.AvgWidth : 34f)
                };
            }
            else if (activeIdx == -3 && absolutePbJump != null)
            {
                activeJmp = absolutePbJump;
            }
            else
            {
                if (activeIdx == -2 || activeIdx < 0 || activeIdx >= jumps.Count) activeIdx = lastIdx;
                activeJmp = (lastIdx >= 0) ? jumps[activeIdx] : (absolutePbJump ?? new CS2ConsoleEvent { JumpType = normFilter, Distance = 0f, Strafes = 0 });
            }

            int curBtnRight = tx + tw - 10;
            int maxBtnBarW = Math.Max(160, tw - Theme.MeasureText(trajTitle, 10) - 28);
            int dynamicBtnW = Math.Clamp((maxBtnBarW - 12) / 4, 48, (int)(94 * uiS));
            int selBtnY = ty + (headerH - selBtnH) / 2;

            // [LOG]
            curBtnRight -= dynamicBtnW;
            if (Theme.DrawButton(curBtnRight, selBtnY, dynamicBtnW, selBtnH, Loc.T("Log", "Лог"), false, 8, enabled: inputActive && !isAverageMode && activeJmp.Distance > 0))
            {
                OpenConsoleLogForJump(activeJmp);
            }
            curBtnRight -= 4;

            // [AVG]
            curBtnRight -= dynamicBtnW;
            if (Theme.DrawButton(curBtnRight, selBtnY, dynamicBtnW, selBtnH, Loc.T("Avg", "Среднее"), isAverageMode, 8, enabled: inputActive && jumps.Count > 0))
            {
                _selectedTrajectoryJumpIndex = -1;
            }
            curBtnRight -= 4;

            // [PB]
            if (absolutePbJump != null)
            {
                curBtnRight -= dynamicBtnW;
                string pbLbl = $"PB {absolutePbJump.Distance:F0}u";
                bool isPbActive = (_selectedTrajectoryJumpIndex == -3 || (_selectedTrajectoryJumpIndex >= 0 && _selectedTrajectoryJumpIndex == pbJumpIdx));
                if (Theme.DrawButton(curBtnRight, selBtnY, dynamicBtnW, selBtnH, pbLbl, isPbActive, 8, enabled: inputActive))
                {
                    _selectedTrajectoryJumpIndex = (pbJumpIdx >= 0) ? pbJumpIdx : -3;
                }
                curBtnRight -= 4;
            }

            // [LAST]
            if (lastIdx >= 0)
            {
                curBtnRight -= dynamicBtnW;
                string freshLbl = Loc.T($"Last {jumps[lastIdx].Distance:F0}u", $"Посл. {jumps[lastIdx].Distance:F0}u");
                bool isFreshActive = (_selectedTrajectoryJumpIndex == -2 || _selectedTrajectoryJumpIndex == lastIdx);
                if (Theme.DrawButton(curBtnRight, selBtnY, dynamicBtnW, selBtnH, freshLbl, isFreshActive, 8, enabled: inputActive))
                {
                    _selectedTrajectoryJumpIndex = -2;
                }
            }

            float jumpDist = activeJmp.Distance;
            int jumpStrafes = activeJmp.Strafes > 0 ? activeJmp.Strafes : 8;
            float jumpPre = activeJmp.PreSpeed > 0 ? activeJmp.PreSpeed : 274.6f;
            float jumpMax = activeJmp.MaxSpeed > 0 ? activeJmp.MaxSpeed : 337.7f;
            float jumpSync = activeJmp.Sync > 0 ? activeJmp.Sync : 77.0f;
            float jumpOverlap = activeJmp.AvgOverlap;
            float jumpBad = activeJmp.AvgBadAngles;
            float jumpWidth = activeJmp.AvgWidth;

            bool startRight = ResolveStartRight(activeJmp);
            float leftRightBias = prof.RightAvgSync - prof.LeftAvgSync;
            var pathPoints = GenerateRealisticFlightPath(activeJmp, leftRightBias, startRight);

            float finalLateralDrift = pathPoints.Count > 0 ? pathPoints[^1].Pos.X : 0f;

            int bodyY = ty + headerH + 6;
            int bodyH = th - headerH - 12;
            int cvX = tx + 8;
            int cvY = bodyY;
            int cvW = tw - 16;
            int cvH = bodyH;

            Theme.HudScope = true;
            Theme.DrawVguiScreen(cvX, cvY, cvW, cvH, false);

            if (activeJmp.Distance <= 1.0f)
            {
                string noTitle = Loc.T("No jump data for 2D trajectory", "Нет данных прыжка для 2D траектории");
                string noSub = Loc.T("Perform a jump in CS2 to build the 2D trajectory and strafe analysis.", "Выполните прыжок в CS2 для построения траектории и анализа стрейфов.");
                int ntw = Theme.MeasureText(noTitle, 11);
                int nsw = Theme.MeasureText(noSub, 9);
                int midY = cvY + cvH / 2 - 16;
                Theme.DrawText(noTitle, cvX + (cvW - ntw) / 2, midY, 11, Theme.TextMuted);
                Theme.DrawText(noSub, cvX + (cvW - nsw) / 2, midY + 20, 9, Theme.TextDim);
                return;
            }

            int originX = cvX + (int)(cvW * 0.38f);
            int originY = cvY + cvH - 26;
            int targetY = cvY + 30;

            var (_, perfDist, godDist, ownDist, wreckDist) = GetTierThresholds(normFilter);

            float maxViewDist = MathF.Max(jumpDist + 6f, wreckDist + 6f);
            float pxPerUnitY = (originY - targetY) / maxViewDist;

            float maxCanvasHalfW = (cvW * 0.30f);
            float pxPerUnitX = Math.Clamp(pxPerUnitY * 1.5f, 0.7f, maxCanvasHalfW / 35.0f);

            var tiers = new (string Name, float Dist, Color Col)[]
            {
                ("PERFECT", perfDist, Theme.NeonGreen),
                ("GODLIKE", godDist, Theme.NeonRed),
                ("OWNAGE", ownDist, Theme.NeonGold),
                ("WRECKER", wreckDist, Theme.NeonPurple)
            };

            float gridStep = normFilter.Contains("Ladder") ? 10f : (maxViewDist > 275f ? 25f : 10f);
            for (float d = gridStep; d <= maxViewDist; d += gridStep)
            {
                int gy = originY - (int)(d * pxPerUnitY);
                if (gy < cvY + 12 || gy > originY) continue;

                bool isMajor = normFilter.Contains("Ladder") ? ((int)d % 20 == 0) : ((int)d % 50 == 0);
                for (int dx = cvX + 12; dx < cvX + cvW - 12; dx += 8)
                {
                    Raylib.DrawLine(dx, gy, dx + 3, gy, isMajor ? new Color(255, 255, 255, 22) : new Color(255, 255, 255, 10));
                }

                // Avoid colliding grid numbers with tier labels
                bool nearTier = false;
                foreach (var (_, tDist, _) in tiers)
                {
                    int tyCheck = originY - (int)(tDist * pxPerUnitY);
                    if (Math.Abs(gy - tyCheck) < 13) { nearTier = true; break; }
                }
                if (!nearTier)
                {
                    Theme.DrawText($"{d:F0}u", cvX + 14, gy - 8, 8, isMajor ? Theme.TextWhite : Theme.TextDim);
                }
            }

            Color axisCol = Theme.IsFlatOled ? new Color((byte)120, (byte)120, (byte)120, (byte)55) : new Color((byte)0, (byte)240, (byte)255, (byte)55);
            Color axisTxtCol = Theme.IsFlatOled ? Theme.TextDim : new Color((byte)0, (byte)240, (byte)255, (byte)90);
            for (int cy = originY; cy >= targetY; cy -= 8)
            {
                Raylib.DrawLine(originX, cy, originX, Math.Max(targetY, cy - 4), axisCol);
            }
            Theme.DrawText("X=0", originX + 5, targetY - 10, 8, axisTxtCol);

            float timeAnimNow = (float)Raylib.GetTime();
            int lastTierLabelY = int.MaxValue;

            foreach (var (tName, tDist, tCol) in tiers)
            {
                int tyLine = originY - (int)(tDist * pxPerUnitY);
                if (tyLine < cvY + 12 || tyLine > originY) continue;

                float diff = tDist - jumpDist;
                bool isCloseMiss = (diff > 0.01f && diff <= 3.0f);

                Color lineCol = isCloseMiss
                    ? (Theme.IsFlatOled ? new Color((byte)200, (byte)200, (byte)200, (byte)140) : tCol)
                    : new Color(tCol.R, tCol.G, tCol.B, (byte)45);
                for (int dx = cvX + 12; dx < cvX + cvW - 12; dx += 6)
                {
                    Raylib.DrawLine(dx, tyLine, dx + 3, tyLine, lineCol);
                }

                if (isCloseMiss && !Theme.IsFlatOled)
                {
                    float pulse = MathF.Sin(timeAnimNow * 6f) * 0.5f + 0.5f;
                    Raylib.DrawLine(cvX + 12, tyLine, cvX + cvW - 12, tyLine, new Color(tCol.R, tCol.G, tCol.B, (byte)(60 + pulse * 90)));
                }

                string tag = $"[{tName} {tDist:F0}u]";
                int tagW = Theme.MeasureText(tag, 8);
                int tagH = Theme.GetScaledFontSize(8) + 2;
                if (isCloseMiss || Math.Abs(tyLine - lastTierLabelY) >= 13)
                {
                    Raylib.DrawRectangle(cvX + 12, tyLine - tagH / 2, tagW + 4, tagH, Theme.BgHudScreen);
                    Theme.DrawText(tag, cvX + 14, tyLine - tagH / 2 + 1, 8, isCloseMiss ? tCol : new Color(tCol.R, tCol.G, tCol.B, (byte)155));
                    lastTierLabelY = tyLine;
                }

                if (isCloseMiss)
                {
                    string missText = Loc.T($"[-{diff:F2}u needed]", $"[не хватило {diff:F2}u]");
                    int missW = Theme.MeasureText(missText, 8) + 6;
                    int missH = Theme.GetScaledFontSize(8) + 4;
                    int mx = cvX + 14 + tagW + 8;
                    int my = tyLine - missH / 2;

                    Raylib.DrawRectangle(mx, my, missW, missH, Theme.BgHudScreen);
                    Raylib.DrawRectangleLines(mx, my, missW, missH, Theme.IsFlatOled ? Theme.BorderHighlight : tCol);
                    Theme.DrawText(missText, mx + 3, my + 2, 8, tCol);
                }
            }

            int jumpKey = (int)(activeJmp.Distance * 100) ^ (activeJmp.Strafes << 8) ^ (int)(activeJmp.Sync * 10) ^ (isAverageMode ? 0x5555 : 0);
            if (_lastAnimJumpIndex != jumpKey || _lastAnimJumpType != normFilter)
            {
                _lastAnimJumpIndex = jumpKey;
                _lastAnimJumpType = normFilter;
                _trajectoryDrawProgress = 0.0f;
            }
            _trajectoryDrawProgress = MathF.Min(1.0f, _trajectoryDrawProgress + Raylib.GetFrameTime() * 1.8f);

            Theme.BeginClip(cvX + 1, cvY + 1, cvW - 2, cvH - 2);

            // A. Draw Average Trajectory Ghost (skip duplicate ghost when already in Average mode)
            if (!isAverageMode)
            {
                var ghostJump = new CS2ConsoleEvent
                {
                    Distance = jumpDist,
                    Strafes = 8,
                    PreSpeed = 274.6f,
                    MaxSpeed = 335.0f,
                    Sync = 76.0f,
                    Deviation = 0.5f,
                    AvgWidth = 34.0f
                };
                var avgPath = GenerateRealisticFlightPath(ghostJump, leftRightBias * 0.4f, startRight);
                Color ghostDotCol = Theme.IsFlatOled ? new Color((byte)165, (byte)165, (byte)165, (byte)120) : new Color((byte)255, (byte)215, (byte)0, (byte)110);
                for (int i = 0; i < avgPath.Count - 1; i += 2)
                {
                    var p1 = avgPath[i].Pos;
                    int s1X = originX + (int)(p1.X * pxPerUnitX);
                    int s1Y = originY - (int)(p1.Y * pxPerUnitY);
                    Raylib.DrawRectangle(s1X - 1, s1Y - 1, 2, 2, ghostDotCol);
                }
            }

            int startHalf = (int)(16 * uiS);
            Raylib.DrawLineEx(new Vector2(originX - startHalf, originY), new Vector2(originX + startHalf, originY), 2.0f, Theme.NeonCyan);
            Raylib.DrawLine(originX - startHalf, originY - 3, originX - startHalf, originY + 4, Theme.NeonCyan);
            Raylib.DrawLine(originX + startHalf, originY - 3, originX + startHalf, originY + 4, Theme.NeonCyan);
            Theme.DrawText(Loc.T("Start", "Старт"), originX + startHalf + 4, originY - 4, 8, Theme.NeonCyan);

            TrajPoint? hoverPoint = null;

            if (pathPoints.Count > 1)
            {
                var smoothPath = new List<(Vector2 Pos, TrajPoint Pt)>(pathPoints.Count * 10);
                for (int i = 0; i < pathPoints.Count - 1; i++)
                {
                    var pt0 = (i > 0) ? pathPoints[i - 1] : pathPoints[i];
                    var pt1 = pathPoints[i];
                    var pt2 = pathPoints[i + 1];
                    var pt3 = (i + 2 < pathPoints.Count) ? pathPoints[i + 2] : pt2;

                    Vector2 p0 = new(originX + pt0.Pos.X * pxPerUnitX, originY - pt0.Pos.Y * pxPerUnitY);
                    Vector2 p1 = new(originX + pt1.Pos.X * pxPerUnitX, originY - pt1.Pos.Y * pxPerUnitY);
                    Vector2 p2 = new(originX + pt2.Pos.X * pxPerUnitX, originY - pt2.Pos.Y * pxPerUnitY);
                    Vector2 p3 = new(originX + pt3.Pos.X * pxPerUnitX, originY - pt3.Pos.Y * pxPerUnitY);

                    int steps = 10;
                    for (int st = 0; st < steps; st++)
                    {
                        float t = st / (float)steps;
                        float t2 = t * t;
                        float t3 = t2 * t;

                        Vector2 sp = 0.5f * (
                            (2f * p1) +
                            (-p0 + p2) * t +
                            (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 +
                            (-p0 + 3f * p1 - 3f * p2 + p3) * t3
                        );
                        smoothPath.Add((sp, pt1));
                    }
                }
                var lastPt = pathPoints[^1];
                smoothPath.Add((new Vector2(originX + lastPt.Pos.X * pxPerUnitX, originY - lastPt.Pos.Y * pxPerUnitY), lastPt));

                int countToDraw = Math.Clamp((int)(smoothPath.Count * _trajectoryDrawProgress), 1, smoothPath.Count);

                for (int i = 0; i < countToDraw; i++)
                {
                    var (sp, pt) = smoothPath[i];
                    Color segCol = isAverageMode ? Theme.NeonGold : Theme.GetStrafeColor(pt.StrafeIndex);

                    if (i > 0)
                    {
                        var (prevSp, _) = smoothPath[i - 1];
                        Raylib.DrawLine((int)prevSp.X, (int)prevSp.Y, (int)sp.X, (int)sp.Y, new Color((byte)segCol.R, (byte)segCol.G, (byte)segCol.B, (byte)60));
                    }

                    if (pt.IsOverlap)
                    {
                        Raylib.DrawRectangle((int)sp.X - 2, (int)sp.Y - 2, 5, 5, Theme.NeonRed);
                        if (!Theme.IsFlatOled)
                            Raylib.DrawRectangleLines((int)sp.X - 3, (int)sp.Y - 3, 7, 7, new Color(255, 60, 60, 160));
                    }
                    else if (pt.IsBadAngle)
                    {
                        Raylib.DrawRectangle((int)sp.X - 2, (int)sp.Y - 2, 5, 5, Theme.NeonOrange);
                        if (!Theme.IsFlatOled)
                            Raylib.DrawRectangleLines((int)sp.X - 3, (int)sp.Y - 3, 7, 7, new Color(255, 140, 0, 160));
                    }
                    else
                    {
                        Raylib.DrawRectangle((int)sp.X - 1, (int)sp.Y - 1, 3, 3, segCol);
                        if (i % 3 == 0) Raylib.DrawRectangle((int)sp.X, (int)sp.Y, 1, 1, Theme.TextWhite);
                    }

                    if (inputActive && Vector2.Distance(mouse, sp) < 10.0f)
                    {
                        hoverPoint = pt;
                    }
                }

                if (_trajectoryDrawProgress < 0.99f && countToDraw > 0)
                {
                    var (headSp, _) = smoothPath[countToDraw - 1];
                    Color hCol = Theme.NeonCyan;
                    Raylib.DrawCircle((int)headSp.X, (int)headSp.Y, 5.5f, new Color(hCol.R, hCol.G, hCol.B, (byte)180));
                    Raylib.DrawCircle((int)headSp.X, (int)headSp.Y, 2.5f, Theme.TextWhite);
                    Theme.DrawText("[>]", (int)headSp.X + 6, (int)headSp.Y - 4, 8, Theme.NeonCyan);
                }

                for (int i = 1; i < pathPoints.Count; i++)
                {
                    var pt1 = pathPoints[i];
                    if (pt1.StrafeIndex != pathPoints[i - 1].StrafeIndex)
                    {
                        int ptSmoothIdx = i * 10;
                        if (ptSmoothIdx > countToDraw) continue;

                        int s1X = originX + (int)(pt1.Pos.X * pxPerUnitX);
                        int s1Y = originY - (int)(pt1.Pos.Y * pxPerUnitY);
                        Color segCol = Theme.GetStrafeColor(pt1.StrafeIndex);

                        Raylib.DrawRectangle(s1X - 3, s1Y - 3, 6, 6, segCol);
                        Raylib.DrawRectangleLines(s1X - 4, s1Y - 4, 8, 8, Theme.TextWhite);
                        Raylib.DrawRectangle(s1X - 1, s1Y - 1, 2, 2, Theme.TextWhite);

                        string sLabel = $"S{pt1.StrafeIndex + 1}";
                        int labelW = Theme.MeasureText(sLabel, 8) + 8;
                        int labelH = Theme.GetScaledFontSize(8) + 4;

                        // Place badge on the outer side of the trajectory curve relative to actual position
                        bool placeLeft = pt1.Pos.X < 0;
                        int labelX = placeLeft ? (s1X - labelW - 6) : (s1X + 6);
                        int labelY = s1Y - labelH / 2;

                        Raylib.DrawRectangle(labelX, labelY, labelW, labelH, Theme.BgHudScreen);
                        Raylib.DrawRectangleLines(labelX, labelY, labelW, labelH, segCol);
                        Raylib.DrawRectangle(labelX, labelY, 3, labelH, segCol);
                        Theme.DrawText(sLabel, labelX + 5, labelY + 2, 8, Theme.TextWhite);
                    }
                }

                var landPt = pathPoints[^1].Pos;
                int finalLandX = originX + (int)(landPt.X * pxPerUnitX);
                int finalLandY = originY - (int)(landPt.Y * pxPerUnitY);

                if (countToDraw >= smoothPath.Count - 1)
                {
                    int landHalf = (int)(16 * uiS);
                    Raylib.DrawLineEx(new Vector2(finalLandX - landHalf, finalLandY), new Vector2(finalLandX + landHalf, finalLandY), 2.0f, Theme.NeonGold);
                    Raylib.DrawLine(finalLandX - landHalf, finalLandY - 3, finalLandX - landHalf, finalLandY + 4, Theme.NeonGold);
                    Raylib.DrawLine(finalLandX + landHalf, finalLandY - 3, finalLandX + landHalf, finalLandY + 4, Theme.NeonGold);
                    Theme.DrawText(Loc.T("Finish", "Финиш"), finalLandX + landHalf + 4, finalLandY - 4, 8, Theme.NeonGold);
                }

                if (MathF.Abs(finalLateralDrift) > 0.5f)
                {
                    Color devCol = MathF.Abs(finalLateralDrift) <= 6.0f ? Theme.NeonGreen : Theme.NeonOrange;
                    Raylib.DrawLineEx(new Vector2(originX, finalLandY), new Vector2(finalLandX, finalLandY), 1.5f, devCol);
                    string driftStr = finalLateralDrift >= 0 ? $"+{finalLateralDrift:F1}u" : $"-{MathF.Abs(finalLateralDrift):F1}u";
                    int dX = (originX + finalLandX) / 2 - Theme.MeasureText(driftStr, 8) / 2;
                    Theme.DrawText(driftStr, dX, finalLandY + 7, 8, devCol);
                }
            }

            Theme.EndClip();

            Theme.HudScope = false;
            if (hoverPoint != null && inputActive)
            {
                var hp = hoverPoint;
                if (hp.IsOverlap)
                    Theme.DrawTooltip((int)mouse.X, (int)mouse.Y, Loc.T("A+D Overlap Error", "Ошибка перекрытия A+D"), hp.Note, Loc.T("Kills air acceleration and loses horizontal distance", "Гасит ускорение в воздухе и съедает дистанцию"));
                else if (hp.IsBadAngle)
                    Theme.DrawTooltip((int)mouse.X, (int)mouse.Y, Loc.T("Bad Angle / Overshoot", "Плохой угол / перекрут"), hp.Note, Loc.T("Keep strafe angles around 30°-35° for max speed gain", "Держите угол стрейфа около 30°-35° для максимального прироста"));
                else
                    Theme.DrawTooltip((int)mouse.X, (int)mouse.Y, Loc.T($"Strafe S{hp.StrafeIndex + 1} Telemetry", $"Телеметрия стрейфа S{hp.StrafeIndex + 1}"), hp.Note, Loc.T($"Speed: {hp.Speed:F0} u/s | Sync: {hp.Sync:F0}%", $"Скорость: {hp.Speed:F0} u/s | Синхр: {hp.Sync:F0}%"));
            }
            Theme.HudScope = true;

            float targetTierDist = GetNextTierDistance(normFilter, jumpDist, out string nextTierName);
            float nearMissDelta = targetTierDist - jumpDist;
            if (nearMissDelta > 0.05f && nearMissDelta <= 4.0f && inputActive)
            {
                int tierLandY = originY - (int)(jumpDist * pxPerUnitY);
                if (Vector2.Distance(mouse, new Vector2(originX, tierLandY)) < 45f ||
                    (MathF.Abs(mouse.Y - tierLandY) < 35f && MathF.Abs(mouse.X - originX) < 70f))
                {
                    DrawTierNearMissCropBox(cvX, cvY, cvW, cvH, (int)mouse.X, (int)mouse.Y, jumpDist, targetTierDist, nextTierName, nearMissDelta, uiS);
                }
            }

            DrawTrajectoryHudOverlays(cvX, cvY, cvW, cvH, uiS, normFilter, activeJmp, jumpDist, jumpStrafes, jumpPre, jumpMax, jumpSync, jumpOverlap, jumpBad, finalLateralDrift, jumpWidth, startRight, isAverageMode, prof);
        }

        private static float GetNextTierDistance(string jumpType, float currentDist, out string tierName)
        {
            var (impressive, perfect, godlike, ownage, wrecker) = GetTierThresholds(jumpType);
            float[] thresholds = { impressive, perfect, godlike, ownage, wrecker };
            string[] names = { "IMPRESSIVE", "PERFECT", "GODLIKE", "OWNAGE", "WRECKER" };

            for (int i = 0; i < thresholds.Length; i++)
            {
                if (thresholds[i] > currentDist)
                {
                    tierName = names[i];
                    return thresholds[i];
                }
            }
            tierName = "WR TIER";
            return currentDist + 2.0f;
        }

        private static void DrawTierNearMissCropBox(int cvX, int cvY, int cvW, int cvH, int mx, int my, float jumpDist, float targetDist, string tierName, float delta, float scale)
        {
            int cropW = (int)(200 * scale);
            int cropH = (int)(110 * scale);
            int cropX = Math.Clamp(mx + 20, cvX + 10, cvX + cvW - cropW - 10);
            int cropY = Math.Clamp(my - cropH / 2, cvY + 10, cvY + cvH - cropH - 10);

            Theme.DrawVguiInset(cropX, cropY, cropW, cropH, Theme.BgHudScreen);
            Raylib.DrawRectangleLines(cropX, cropY, cropW, cropH, Theme.NeonGold);
            Theme.DrawText(Loc.T("Zoom 2.5x", "Увеличение 2.5x"), cropX + 8, cropY + 5, 8, Theme.NeonGold);

            int innerX = cropX + 12;
            int innerY = cropY + (int)(28 * scale);
            int innerW = cropW - 24;

            // Target Tier Threshold Line
            int tLineY = innerY + 10;
            Raylib.DrawLineEx(new Vector2(innerX, tLineY), new Vector2(innerX + innerW, tLineY), 1.5f, Theme.NeonCyan);
            Theme.DrawText($"[ {tierName}: {targetDist:F1}u ]", innerX + 4, tLineY - 10, 8, Theme.NeonCyan);

            // Actual Landing Line
            int lLineY = innerY + (int)(10 + Math.Min(delta, 3.5f) * 12.0f * scale);
            lLineY = Math.Clamp(lLineY, tLineY + 16, innerY + cropH - 34);
            Raylib.DrawLineEx(new Vector2(innerX, lLineY), new Vector2(innerX + innerW, lLineY), 2.0f, Theme.NeonGold);
            Theme.DrawText(Loc.T($"[ Landing: {jumpDist:F2}u ]", $"[ Приземление: {jumpDist:F2}u ]"), innerX + 4, lLineY + 3, 8, Theme.NeonGold);

            // Delta difference indicator
            string deltaStr = Loc.T($"-{delta:F2}u to tier", $"-{delta:F2}u до тира");
            Theme.DrawText(deltaStr, innerX + innerW - Theme.MeasureText(deltaStr, 8) - 4, (tLineY + lLineY) / 2 - 4, 8, Theme.NeonOrange);
        }

        private static bool ResolveStartRight(CS2ConsoleEvent jmp)
        {
            return CS2ConsoleWatcher.ResolveStrafeDirections(jmp, 1)[0];
        }

        private static void DrawTrajectoryHudOverlays(
            int cvX, int cvY, int cvW, int cvH, float uiS, string normFilter,
            CS2ConsoleEvent activeJmp, float jumpDist, int jumpStrafes, float jumpPre, float jumpMax, float jumpSync,
            float jumpOverlap, float jumpBad, float finalLateralDrift, float jumpWidth, bool startRight, bool isAverageMode, UserProfile prof)
        {
            string driftDir = finalLateralDrift > 0.5f ? "D" : (finalLateralDrift < -0.5f ? "A" : Loc.T("Center", "Центр"));
            Color driftAccent = MathF.Abs(finalLateralDrift) <= 6.0f ? Theme.NeonGreen : Theme.NeonOrange;

            // 1. Top-Right Telemetry Pill with subtle dark backdrop so text is always legible over grid/tier lines
            string blockSuffix = "";
            Color line1Col;
            if (activeJmp.BlockDistance > 0)
            {
                var (bTier, _, bCol, _) = GetBlockTier(normFilter, activeJmp.BlockDistance);
                blockSuffix = $" | B:{activeJmp.BlockDistance:F0} [{bTier}]";
                line1Col = bCol;
            }
            else
            {
                var (_, _, dCol, _) = GetKzTier(normFilter, jumpDist);
                line1Col = isAverageMode ? Theme.NeonGold : dCol;
            }

            string prefix = isAverageMode ? Loc.T("Avg ", "Сред. ") : "";
            string line1 = Loc.T($"{prefix}{normFilter}: {jumpDist:F2}u ({jumpStrafes} str){blockSuffix}", $"{prefix}{normFilter}: {jumpDist:F2}u ({jumpStrafes} стр){blockSuffix}");
            string line2 = Loc.T($"Pre: {jumpPre:F0} | Max: {jumpMax:F0} | Sync: {jumpSync:F0}%", $"Пре: {jumpPre:F0} | Макс: {jumpMax:F0} | Синхр: {jumpSync:F0}%");
            string widthText = jumpWidth > 10f ? $" | W: {jumpWidth:F0}°" : "";
            string line3 = $"dX: {MathF.Abs(finalLateralDrift):F1}u ({driftDir}){widthText}";

            int lineStep = Theme.GetScaledFontSize(8) + 4;
            int maxLineW = Math.Max(Theme.MeasureText(line1, 8), Math.Max(Theme.MeasureText(line2, 8), Theme.MeasureText(line3, 8)));
            int pillW = Math.Min(maxLineW + 16, cvW - 20);
            int pillH = lineStep * 3 + 10;
            int pillX = cvX + cvW - pillW - 8;
            int pillY = cvY + 6;

            Color hudBoxBg = Theme.IsFlatOled
                ? new Color((byte)0, (byte)0, (byte)0, (byte)235)
                : new Color(Theme.BgHudScreen.R, Theme.BgHudScreen.G, Theme.BgHudScreen.B, (byte)225);
            Color hudBoxBorder = Theme.IsFlatOled
                ? Theme.Border
                : new Color(Theme.Border.R, Theme.Border.G, Theme.Border.B, (byte)140);

            Raylib.DrawRectangle(pillX, pillY, pillW, pillH, hudBoxBg);
            Raylib.DrawRectangleLines(pillX, pillY, pillW, pillH, hudBoxBorder);

            Theme.DrawText(Theme.TruncateText(line1, pillW - 12, 8), pillX + 6, pillY + 4, 8, line1Col);
            Theme.DrawText(Theme.TruncateText(line2, pillW - 12, 8), pillX + 6, pillY + 4 + lineStep, 8, Theme.TextWhite);
            Theme.DrawText(Theme.TruncateText(line3, pillW - 12, 8), pillX + 6, pillY + 4 + lineStep * 2, 8, driftAccent);

            // 2. Bottom-Right Per-Strafe Status (USES REAL StrafeBreakdown WHEN AVAILABLE!)
            var breakdown = activeJmp.StrafeBreakdown;
            bool hasRealBreakdown = breakdown != null && breakdown.Count > 0;
            int countToDraw = Math.Min(10, hasRealBreakdown ? breakdown!.Count : jumpStrafes);
            int miniRowH = Math.Max(13, Theme.GetScaledFontSize(8) + 3);
            int hud3W = (int)(168 * uiS);
            int hud3H = Theme.GetScaledFontSize(8) + 8 + countToDraw * miniRowH + 4;
            int hud3X = cvX + cvW - hud3W - 8;
            int hud3Y = cvY + cvH - hud3H - 6;

            Raylib.DrawRectangle(hud3X - 4, hud3Y - 3, hud3W + 6, hud3H + 4, hudBoxBg);
            Raylib.DrawRectangleLines(hud3X - 4, hud3Y - 3, hud3W + 6, hud3H + 4, hudBoxBorder);

            string titleH = hasRealBreakdown ? Loc.T("Strafes (console):", "Стрейфы (консоль):") : Loc.T("Strafes (est.):", "Стрейфы (оценка):");
            int titleW = Theme.MeasureText(titleH, 8);
            Theme.DrawText(titleH, hud3X + hud3W - titleW - 2, hud3Y, 8, Theme.NeonGold);

            for (int s = 0; s < countToDraw; s++)
            {
                int sRowY = hud3Y + Theme.GetScaledFontSize(8) + 5 + s * miniRowH;
                if (sRowY + miniRowH > cvY + cvH - 4) break;

                bool isRight = (s % 2 == 0) ? startRight : !startRight;
                string sideKey = isRight ? "D" : "A";

                float sSync;
                string errTag;
                Color errCol;

                if (hasRealBreakdown)
                {
                    var d = breakdown![s];
                    sSync = d.Sync;
                    if (d.Overlap > 10f) { errTag = $"[OV {d.Overlap:F0}%]"; errCol = Theme.NeonRed; }
                    else if (d.BadAngles > 25f) { errTag = $"[BAD {d.BadAngles:F0}%]"; errCol = Theme.NeonOrange; }
                    else if (d.DeadAir > 15f) { errTag = $"[DA {d.DeadAir:F0}%]"; errCol = Theme.NeonGold; }
                    else { errTag = "[OK]"; errCol = Theme.NeonGreen; }
                }
                else
                {
                    sSync = jumpSync;
                    errTag = "[--]";
                    errCol = Theme.TextDim;
                }

                Color strCol = Theme.GetStrafeColor(s);

                int errW = Theme.MeasureText(errTag, 8);
                int errX = hud3X + hud3W - errW - 2;

                string syncText = $"{sSync:F0}%";
                int syncW = Theme.MeasureText(syncText, 8);
                int syncX = errX - syncW - 6;

                string strafeText = $"S{s + 1}({sideKey})";
                int strW = Theme.MeasureText(strafeText, 8);
                int strX = syncX - strW - 6;

                int dotX = strX - 6;
                Raylib.DrawCircle(dotX, sRowY + Theme.GetScaledFontSize(8) / 2, 2.5f, strCol);
                Theme.DrawText(strafeText, strX, sRowY, 8, Theme.TextWhite);
                Theme.DrawText(syncText, syncX, sRowY, 8, Theme.NeonCyan);
                Theme.DrawText(errTag, errX, sRowY, 8, errCol);
            }

            // 3. Bottom-Left Clean Legend (properly scaled vertical spacing & dynamic X)
            int legLineH = Theme.GetScaledFontSize(8) + 4;
            int legY2 = cvY + cvH - legLineH - 4;
            int legY1 = legY2 - legLineH;
            int col1X = cvX + 10;
            string legPath = Loc.T("S1..S8 Path", "S1..S8 Путь");
            int col2X = col1X + Theme.MeasureText(legPath, 8) + 22;

            Raylib.DrawLine(col1X, legY1 + 5, col1X + 8, legY1 + 5, Theme.NeonCyan);
            Theme.DrawText(legPath, col1X + 12, legY1, 8, Theme.NeonCyan);

            for (int dx = 0; dx < 8; dx += 3)
                Raylib.DrawLine(col2X + dx, legY1 + 5, col2X + dx + 1, legY1 + 5, Theme.NeonGold);
            Theme.DrawText(Loc.T("Ghost (Avg)", "Призрак (сред.)"), col2X + 12, legY1, 8, Theme.NeonGold);

            Raylib.DrawRectangle(col1X, legY2 + 3, 5, 5, Theme.NeonRed);
            Theme.DrawText(Loc.T("Overlap", "Перекрытие"), col1X + 12, legY2, 8, Theme.NeonRed);

            Raylib.DrawRectangle(col2X, legY2 + 3, 5, 5, Theme.NeonOrange);
            Theme.DrawText(Loc.T("Bad Angle", "Плохой угол"), col2X + 12, legY2, 8, Theme.NeonOrange);
        }

        private static List<TrajPoint> GenerateRealisticFlightPath(CS2ConsoleEvent jmp, float rightBias, bool startRight)
        {
            var points = new List<TrajPoint>();
            float distance = Math.Max(jmp.Distance, 50f);
            int strafes = Math.Clamp(jmp.Strafes, 1, 16);
            if (jmp.StrafeBreakdown != null && jmp.StrafeBreakdown.Count > strafes)
                strafes = Math.Clamp(jmp.StrafeBreakdown.Count, 1, 16);

            float preSpeed = jmp.PreSpeed > 0 ? jmp.PreSpeed : 274.6f;
            float maxSpeed = jmp.MaxSpeed > 0 ? jmp.MaxSpeed : 337.0f;
            float sync = jmp.Sync > 0 ? jmp.Sync : 75.0f;
            float deviation = jmp.Deviation;
            float avgWidth = jmp.AvgWidth > 10f ? jmp.AvgWidth : 35f;

            bool hasBreakdown = jmp.StrafeBreakdown != null && jmp.StrafeBreakdown.Count > 0;
            float[] strafeAirtimePcts = new float[strafes];
            float[] strafeWidths = new float[strafes];
            float[] strafeSyncs = new float[strafes];
            float[] strafeBadAngles = new float[strafes];
            float[] strafeOverlaps = new float[strafes];

            if (hasBreakdown)
            {
                float totalPct = 0f;
                for (int s = 0; s < strafes; s++)
                {
                    if (s < jmp.StrafeBreakdown!.Count)
                    {
                        var d = jmp.StrafeBreakdown[s];
                        strafeAirtimePcts[s] = d.AirtimePct > 0 ? d.AirtimePct : (100f / strafes);
                        strafeWidths[s] = d.WidthDeg > 0 ? d.WidthDeg : avgWidth;
                        strafeSyncs[s] = d.Sync > 0 ? d.Sync : sync;
                        strafeBadAngles[s] = d.BadAngles;
                        strafeOverlaps[s] = d.Overlap;
                    }
                    else
                    {
                        strafeAirtimePcts[s] = 100f / strafes;
                        strafeWidths[s] = avgWidth;
                        strafeSyncs[s] = sync;
                        strafeBadAngles[s] = jmp.AvgBadAngles;
                        strafeOverlaps[s] = jmp.AvgOverlap;
                    }
                    totalPct += strafeAirtimePcts[s];
                }
                if (totalPct > 0.001f)
                    for (int s = 0; s < strafes; s++) strafeAirtimePcts[s] /= totalPct;
                else
                    for (int s = 0; s < strafes; s++) strafeAirtimePcts[s] = 1f / strafes;
            }
            else
            {
                float totalW = 0f;
                for (int s = 0; s < strafes; s++)
                {
                    float ratio = strafes > 1 ? (float)s / (strafes - 1) : 0f;
                    float w = 1.35f - 0.65f * ratio;
                    strafeAirtimePcts[s] = w;
                    totalW += w;
                    strafeWidths[s] = avgWidth * (1.15f - 0.30f * ratio);
                    strafeSyncs[s] = sync;
                    strafeBadAngles[s] = jmp.AvgBadAngles;
                    strafeOverlaps[s] = jmp.AvgOverlap;
                }
                for (int s = 0; s < strafes; s++) strafeAirtimePcts[s] /= totalW;
            }

            float[] strafeStartY = new float[strafes];
            float[] strafeEndY = new float[strafes];
            float accumY = 0f;
            for (int s = 0; s < strafes; s++)
            {
                strafeStartY[s] = accumY;
                accumY += distance * strafeAirtimePcts[s];
                strafeEndY[s] = (s == strafes - 1) ? distance : accumY;
            }

            float targetDrift = Math.Clamp(deviation, -25f, 25f);
            if (MathF.Abs(deviation) < 0.05f && MathF.Abs(rightBias) > 4.0f)
            {
                targetDrift = (rightBias > 0 ? 1f : -1f) * 3.5f;
            }

            float currentSpeed = preSpeed;
            points.Add(new TrajPoint
            {
                Pos = new Vector2(0, 0),
                StrafeIndex = 0,
                Speed = currentSpeed,
                Sync = sync,
                IsClean = true,
                Note = Loc.T($"Jump start (Pre: {preSpeed:F0} u/s)", $"Старт прыжка (Пре: {preSpeed:F0} u/s)")
            });

            int ticksPerStrafe = 12;

            for (int s = 0; s < strafes; s++)
            {
                bool isRight = (s % 2 == 0) ? startRight : !startRight;
                float dir = isRight ? 1f : -1f;

                float sStartY = strafeStartY[s];
                float sLenY = strafeEndY[s] - sStartY;
                float sAngle = strafeWidths[s];
                float sSync = strafeSyncs[s];
                float sBad = strafeBadAngles[s];
                float sOver = strafeOverlaps[s];

                // Symmetric hand asymmetry bias for both signs of rightBias
                if (!isRight && rightBias > 0)
                    sAngle *= MathF.Max(0.72f, 1.0f - (rightBias * 0.012f));
                else if (isRight && rightBias < 0)
                    sAngle *= MathF.Max(0.72f, 1.0f - (-rightBias * 0.012f));

                float clampedAngle = Math.Clamp(sAngle, 15f, 90f);
                float rad = clampedAngle * (MathF.PI / 180f);
                float arcAmplitude = Math.Clamp(MathF.Sin(rad * 0.5f) * (sLenY * 0.38f), 6.0f, 24.0f);
                if (sBad > 20.0f) arcAmplitude *= (1.0f + (sBad - 20f) * 0.008f);

                for (int k = 1; k <= ticksPerStrafe; k++)
                {
                    float u = (float)k / ticksPerStrafe;
                    float curY = sStartY + sLenY * u;
                    float totalProgress = Math.Clamp(curY / distance, 0f, 1f);

                    float strafeWaveX = MathF.Sin(u * MathF.PI) * arcAmplitude * dir;

                    if (sOver > 15.0f && u < 0.30f)
                    {
                        strafeWaveX *= 0.35f;
                        currentSpeed = MathF.Max(255f, currentSpeed - 0.5f);
                    }
                    else
                    {
                        currentSpeed = MathF.Min(maxSpeed, currentSpeed + (0.95f * (sSync / 100.0f)));
                    }

                    float driftX = targetDrift * totalProgress;
                    float curX = strafeWaveX + driftX;

                    bool isOverlapTick = (sOver > 15.0f && u < 0.35f);
                    bool isBadAngleTick = (sBad > 25.0f && u > 0.35f && u < 0.75f);

                    string sideKey = isRight ? Loc.T("Key D", "Клавиша D") : Loc.T("Key A", "Клавиша A");
                    string note = isOverlapTick ? Loc.T($"S{s + 1} ({sideKey}) Overlap ({sOver:F0}%): A+D held together", $"S{s + 1} ({sideKey}) Перекрытие ({sOver:F0}%): залипание A+D") :
                                  (isBadAngleTick ? Loc.T($"S{s + 1} ({sideKey}) Bad Angle ({sBad:F0}%): angle cut {sAngle:F0}°", $"S{s + 1} ({sideKey}) Плохой угол ({sBad:F0}%): срез угла {sAngle:F0}°") :
                                  Loc.T($"S{s + 1} ({sideKey}): angle {sAngle:F0}°, {sSync:F0}% sync, {currentSpeed:F0} u/s, length {sLenY:F1}u", $"S{s + 1} ({sideKey}): угол {sAngle:F0}°, синхр {sSync:F0}%, {currentSpeed:F0} u/s, длина {sLenY:F1}u"));

                    points.Add(new TrajPoint
                    {
                        Pos = new Vector2(curX, curY),
                        StrafeIndex = s,
                        Speed = currentSpeed,
                        Sync = sSync,
                        IsOverlap = isOverlapTick,
                        IsBadAngle = isBadAngleTick,
                        IsClean = !isOverlapTick && !isBadAngleTick,
                        Note = note
                    });
                }
            }

            return points;
        }

        // =========================================================================
        // MANUAL SETTINGS & OPTIONS POPUP
        // =========================================================================
        private void DrawNickEditModal(int screenWidth, int screenHeight, float scale, UserProfile prof)
        {
            var cs = prof.Cybershoke;

            Raylib.DrawRectangle(0, 0, screenWidth, screenHeight, new Color(0, 0, 0, 150));

            int popW = (int)(540 * scale);
            int popH = (int)(320 * scale);
            int popX = (screenWidth - popW) / 2;
            int popY = (screenHeight - popH) / 2;

            Theme.DrawTechnicalBox(popX, popY, popW, popH, null, Theme.Border, Theme.BgDark, true);

            int pHeaderH = (int)(38 * scale);
            Raylib.DrawRectangle(popX, popY, popW, pHeaderH, Theme.BgPanelHeader);
            Raylib.DrawLine(popX, popY + pHeaderH, popX + popW, popY + pHeaderH, Theme.Border);
            Theme.DrawText(Theme.TruncateText(Loc.T("Nickname & Sync Settings", "Настройка никнейма и синхронизации"), popW - 32, 13), popX + 16, popY + (pHeaderH - Theme.GetScaledFontSize(13)) / 2, 13, Theme.NeonCyan);

            int cy = popY + pHeaderH + 16;

            Theme.DrawText(Theme.TruncateText(Loc.T("CS2 nickname (filters out other players):", "Никнейм в CS2 (для фильтрации других игроков):"), popW - 32, 10), popX + 16, cy, 10, Theme.NeonCyan);
            cy += (int)(16 * scale);
            int inpW = popW - 32;
            int inpH = (int)(30 * scale);

            Vector2 mouse = Raylib.GetMousePosition();
            Theme.DrawVguiInset(popX + 16, cy, inpW, inpH, Theme.BgDeepWell);
            if (_activeInputIndex == 0) Raylib.DrawRectangleLines(popX + 16, cy, inpW, inpH, Theme.NeonCyan);
            if (Raylib.IsMouseButtonPressed(MouseButton.Left) && mouse.X >= popX + 16 && mouse.X <= popX + 16 + inpW && mouse.Y >= cy && mouse.Y <= cy + inpH)
                _activeInputIndex = 0;
            Theme.DrawText(_nickBuffer, popX + 24, cy + (inpH - Theme.GetScaledFontSize(12)) / 2, 12, Theme.TextWhite);
            cy += inpH + (int)(14 * scale);

            Theme.DrawText(Loc.T("KZ leaderboard rank (#):", "KZ ранг в топе (#):"), popX + 16, cy, 10, Theme.NeonGold);
            cy += (int)(16 * scale);
            Theme.DrawVguiInset(popX + 16, cy, inpW, inpH, Theme.BgDeepWell);
            if (_activeInputIndex == 1) Raylib.DrawRectangleLines(popX + 16, cy, inpW, inpH, Theme.NeonGold);
            if (Raylib.IsMouseButtonPressed(MouseButton.Left) && mouse.X >= popX + 16 && mouse.X <= popX + 16 + inpW && mouse.Y >= cy && mouse.Y <= cy + inpH)
                _activeInputIndex = 1;
            Theme.DrawText(_rankBuffer, popX + 24, cy + (inpH - Theme.GetScaledFontSize(12)) / 2, 12, Theme.TextWhite);
            cy += inpH + (int)(20 * scale);

            int ch = Raylib.GetCharPressed();
            while (ch > 0)
            {
                if (_activeInputIndex == 0 && _nickBuffer.Length < 32) _nickBuffer += (char)ch;
                else if (_activeInputIndex == 1 && char.IsDigit((char)ch) && _rankBuffer.Length < 7) _rankBuffer += (char)ch;
                ch = Raylib.GetCharPressed();
            }
            if (Raylib.IsKeyPressed(KeyboardKey.Backspace))
            {
                if (_activeInputIndex == 0 && _nickBuffer.Length > 0) _nickBuffer = _nickBuffer[..^1];
                else if (_activeInputIndex == 1 && _rankBuffer.Length > 0) _rankBuffer = _rankBuffer[..^1];
            }
            if (Raylib.IsKeyPressed(KeyboardKey.Tab))
            {
                _activeInputIndex = (_activeInputIndex + 1) % 2;
            }

            int btnW = (popW - 40) / 2;
            int btnH = (int)(32 * scale);

            if (Theme.DrawButton(popX + 16, cy, btnW, btnH, Loc.T("Save [Enter]", "Сохранить [Enter]"), true, 11) || Raylib.IsKeyPressed(KeyboardKey.Enter))
            {
                if (!string.IsNullOrWhiteSpace(_nickBuffer)) cs.CybershokeNick = _nickBuffer.Trim();
                if (int.TryParse(_rankBuffer, out int rk) && rk > 0)
                {
                    cs.KzPosition = rk;
                    cs.GlobalRankPosition = rk;
                }
                UserProfile.Save();
                _isEditingNick = false;
            }

            if (Theme.DrawButton(popX + 24 + btnW, cy, btnW, btnH, Loc.T("Cancel [Esc]", "Отмена [Esc]"), false, 11))
            {
                _isEditingNick = false;
            }
        }
    }
}


