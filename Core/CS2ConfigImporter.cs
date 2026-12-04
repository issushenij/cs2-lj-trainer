using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace LJTrainer.Core
{
    public class CS2ConfigImportResult
    {
        public bool Success { get; set; }
        public float Sensitivity { get; set; } = 1.0f;
        public float YawFactor { get; set; } = 0.022f;
        public string SourceFilePath { get; set; } = "";
        public string Message { get; set; } = "";
    }

    public class CS2ProfileOption
    {
        public string AccountName { get; set; } = "";
        public string AccountId { get; set; } = "";
        public float Sensitivity { get; set; } = 1.0f;
        public float YawFactor { get; set; } = 0.022f;
        public string SourceFile { get; set; } = "";
        public DateTime LastModified { get; set; }
    }

    public static class CS2ConfigImporter
    {
        private static readonly HashSet<string> IgnoredDefaultConfigs = new(StringComparer.OrdinalIgnoreCase)
        {
            "config_default.cfg", "default.cfg", "controller.cfg", "controller_base.cfg",
            "steam_controller.cfg", "listenserver.cfg", "server.cfg", "valve.rc", "skill.cfg", "skill1.cfg"
        };

        private static HashSet<string> GetSteamRoots()
        {
            var steamRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (OperatingSystem.IsWindows())
            {
                try
                {
                    using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
                    if (key?.GetValue("SteamPath") is string regPath && !string.IsNullOrEmpty(regPath))
                        steamRoots.Add(regPath.Replace('/', '\\'));
                }
                catch { }

                try
                {
                    using var key = Registry.LocalMachine.OpenSubKey(@"Software\WOW6432Node\Valve\Steam");
                    if (key?.GetValue("InstallPath") is string regPath && !string.IsNullOrEmpty(regPath))
                        steamRoots.Add(regPath.Replace('/', '\\'));
                }
                catch { }
            }

            try
            {
                foreach (var drive in DriveInfo.GetDrives())
                {
                    if (!drive.IsReady) continue;
                    string d = drive.RootDirectory.FullName.TrimEnd('\\');
                    string[] candidates =
                    {
                        $@"{d}\Program Files (x86)\Steam",
                        $@"{d}\Program Files\Steam",
                        $@"{d}\Steam",
                        $@"{d}\SteamLibrary",
                        $@"{d}\Games\Steam"
                    };
                    foreach (var c in candidates)
                    {
                        if (Directory.Exists(c)) steamRoots.Add(c);
                    }
                }
            }
            catch { }

            return steamRoots;
        }

        private static List<(string steamId64, string personaName, string accountName, bool isMostRecent)> ParseLoginUsersVdf(string content)
        {
            var list = new List<(string, string, string, bool)>();
            // Line-based brace-balanced parser so PersonaNames containing '}' never break user blocks
            var lines = content.Split('\n');
            string? curSid = null;
            int depth = 0;
            string persona = "";
            string accName = "";
            bool mostRecent = false;

            foreach (var raw in lines)
            {
                string line = raw.Trim();
                if (string.IsNullOrEmpty(line) || line.StartsWith("//")) continue;

                if (curSid == null)
                {
                    var sidMatch = Regex.Match(line, @"^""(765611\d{11,14})""");
                    if (sidMatch.Success)
                    {
                        curSid = sidMatch.Groups[1].Value;
                        persona = "";
                        accName = "";
                        mostRecent = false;
                        depth = 0;
                        if (line.Contains('{')) depth++;
                    }
                    continue;
                }

                if (line == "{") { depth++; continue; }
                if (line == "}")
                {
                    depth--;
                    if (depth <= 0)
                    {
                        list.Add((curSid, persona, accName, mostRecent));
                        curSid = null;
                    }
                    continue;
                }

                var kv = Regex.Match(line, @"^""([^""]+)""\s+""(.*)""$");
                if (kv.Success)
                {
                    string k = kv.Groups[1].Value;
                    string v = kv.Groups[2].Value;
                    if (k.Equals("PersonaName", StringComparison.OrdinalIgnoreCase)) persona = v;
                    else if (k.Equals("AccountName", StringComparison.OrdinalIgnoreCase)) accName = v;
                    else if ((k.Equals("MostRecent", StringComparison.OrdinalIgnoreCase) ||
                              k.Equals("AllowAutoLogin", StringComparison.OrdinalIgnoreCase) ||
                              k.Equals("AutoLogin", StringComparison.OrdinalIgnoreCase)) && v == "1")
                    {
                        mostRecent = true;
                    }
                }
            }

            return list;
        }

        public static CS2ConfigImportResult TryAutoImport()
        {
            var candidatePaths = FindPotentialCS2ConfigFiles();

            foreach (var path in candidatePaths)
            {
                if (File.Exists(path))
                {
                    var result = ParseConfigFile(path);
                    if (result.Success)
                    {
                        return result;
                    }
                }
            }

            return new CS2ConfigImportResult
            {
                Success = false,
                Message = Loc.T("CS2 config not found automatically. Select the file path manually.", "Конфиг CS2 не найден автоматически. Укажите путь к файлу вручную.")
            };
        }

        public static List<CS2ProfileOption> GetDetectedProfiles()
        {
            var results = new List<CS2ProfileOption>();
            var candidatePaths = FindPotentialCS2ConfigFiles();
            var seenAccounts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var idToNick = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var steamRoots = GetSteamRoots();
            foreach (var root in steamRoots)
            {
                string loginPath = Path.Combine(root, "config", "loginusers.vdf");
                if (File.Exists(loginPath))
                {
                    try
                    {
                        string content = File.ReadAllText(loginPath, System.Text.Encoding.UTF8);
                        foreach (var (steamId64Str, persona, accName, _) in ParseLoginUsersVdf(content))
                        {
                            if (long.TryParse(steamId64Str, out long steamId64))
                            {
                                long accountId = steamId64 - 76561197960265728L;
                                string nick = !string.IsNullOrWhiteSpace(persona) ? SanitizeNick(persona) : accName;
                                if (!string.IsNullOrEmpty(nick))
                                    idToNick[accountId.ToString()] = nick;
                            }
                        }
                    }
                    catch { }
                }
            }

            foreach (var path in candidatePaths)
            {
                try
                {
                    var parsed = ParseConfigFile(path);
                    if (parsed.Success)
                    {
                        string uId;
                        var uMatch = Regex.Match(path, @"userdata[\\/]([0-9]+)[\\/]", RegexOptions.IgnoreCase);
                        if (uMatch.Success) uId = uMatch.Groups[1].Value;
                        else uId = Path.GetFileName(path);

                        if (!seenAccounts.Contains(uId))
                        {
                            seenAccounts.Add(uId);
                            string friendlyName = idToNick.TryGetValue(uId, out var fName) ? fName : uId;
                            results.Add(new CS2ProfileOption
                            {
                                AccountId = uId,
                                AccountName = friendlyName,
                                Sensitivity = parsed.Sensitivity,
                                YawFactor = parsed.YawFactor,
                                SourceFile = path,
                                LastModified = File.GetLastWriteTime(path)
                            });
                        }
                    }
                }
                catch { }
            }

            return results.OrderByDescending(r => r.LastModified).ToList();
        }

        public static List<string> FindPotentialCS2ConfigFiles()
        {
            var highPriority = new List<string>();
            var mediumPriority = new List<string>();
            var lowPriority = new List<string>();
            var steamRoots = GetSteamRoots();

            // Read libraryfolders.vdf from all detected Steam roots to discover custom libraries
            var libraryRoots = new HashSet<string>(steamRoots, StringComparer.OrdinalIgnoreCase);
            foreach (var root in steamRoots)
            {
                string vdfPath1 = Path.Combine(root, "steamapps", "libraryfolders.vdf");
                string vdfPath2 = Path.Combine(root, "config", "libraryfolders.vdf");
                foreach (var vdf in new[] { vdfPath1, vdfPath2 })
                {
                    if (File.Exists(vdf))
                    {
                        try
                        {
                            string vdfContent = File.ReadAllText(vdf);
                            var pathMatches = Regex.Matches(vdfContent, @"""path""\s+""([^""]+)""", RegexOptions.IgnoreCase);
                            foreach (Match m in pathMatches)
                            {
                                string p = m.Groups[1].Value.Replace(@"\\", @"\");
                                if (Directory.Exists(p)) libraryRoots.Add(p);
                            }
                        }
                        catch { }
                    }
                }
            }

            // 1. Userdata folders for CS2 AppID (730) - highest priority (real player convars)
            foreach (var root in libraryRoots)
            {
                string userdata = Path.Combine(root, "userdata");
                if (Directory.Exists(userdata))
                {
                    try
                    {
                        foreach (var uDir in Directory.GetDirectories(userdata))
                        {
                            string cs2CfgDir = Path.Combine(uDir, "730", "local", "cfg");
                            if (Directory.Exists(cs2CfgDir))
                            {
                                try
                                {
                                    foreach (var f in Directory.GetFiles(cs2CfgDir, "*convars*.vcfg")) highPriority.Add(f);
                                    foreach (var f in Directory.GetFiles(cs2CfgDir, "*.cfg")) mediumPriority.Add(f);
                                }
                                catch { }
                            }

                            string remoteDir = Path.Combine(uDir, "730", "remote");
                            if (Directory.Exists(remoteDir))
                            {
                                try
                                {
                                    foreach (var f in Directory.GetFiles(remoteDir, "*convars*.vcfg")) highPriority.Add(f);
                                    foreach (var f in Directory.GetFiles(remoteDir, "*.cfg")) mediumPriority.Add(f);
                                    string remoteCfg = Path.Combine(remoteDir, "cfg");
                                    if (Directory.Exists(remoteCfg))
                                    {
                                        foreach (var f in Directory.GetFiles(remoteCfg, "*convars*.vcfg")) highPriority.Add(f);
                                        foreach (var f in Directory.GetFiles(remoteCfg, "*.cfg")) mediumPriority.Add(f);
                                    }
                                }
                                catch { }
                            }
                        }
                    }
                    catch { }
                }

                // 2. Game common cfg: prioritize user autoexec.cfg, skip Valve default configs
                string gameCfgDir = Path.Combine(root, "steamapps", "common", "Counter-Strike Global Offensive", "game", "csgo", "cfg");
                if (Directory.Exists(gameCfgDir))
                {
                    try
                    {
                        foreach (var f in Directory.GetFiles(gameCfgDir, "*.cfg").Concat(Directory.GetFiles(gameCfgDir, "*.vcfg")))
                        {
                            string fn = Path.GetFileName(f);
                            if (IgnoredDefaultConfigs.Contains(fn) ||
                                fn.StartsWith("gamemode_", StringComparison.OrdinalIgnoreCase) ||
                                fn.StartsWith("controller_", StringComparison.OrdinalIgnoreCase) ||
                                fn.StartsWith("op0", StringComparison.OrdinalIgnoreCase))
                                continue;

                            if (fn.Equals("autoexec.cfg", StringComparison.OrdinalIgnoreCase))
                                mediumPriority.Add(f);
                            else
                                lowPriority.Add(f);
                        }
                    }
                    catch { }
                }
            }

            static IEnumerable<string> SortDistinct(IEnumerable<string> files) =>
                files.Where(File.Exists)
                     .Distinct(StringComparer.OrdinalIgnoreCase)
                     .OrderByDescending(File.GetLastWriteTime);

            return SortDistinct(highPriority)
                .Concat(SortDistinct(mediumPriority))
                .Concat(SortDistinct(lowPriority))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static readonly Regex SensLineRegex = new(
            @"(?<![a-zA-Z0-9_])""?sensitivity""?(?![a-zA-Z0-9_])\s+""?((?:\d+\.?\d*|\.\d+))""?",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex YawLineRegex = new(
            @"(?<![a-zA-Z0-9_])""?m_yaw""?(?![a-zA-Z0-9_])\s+""?((?:\d+\.?\d*|\.\d+))""?",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public static CS2ConfigImportResult ParseConfigFile(string filePath)
        {
            try
            {
                string[] lines = File.ReadAllLines(filePath);

                float? foundSens = null;
                float? foundYaw = null;

                // Scan line-by-line stripping // comments; last uncommented assignment wins (Source 2 behavior)
                foreach (var rawLine in lines)
                {
                    string line = rawLine;
                    int commentIdx = line.IndexOf("//", StringComparison.Ordinal);
                    if (commentIdx >= 0) line = line[..commentIdx];
                    if (string.IsNullOrWhiteSpace(line)) continue;

                    var sm = SensLineRegex.Match(line);
                    if (sm.Success && float.TryParse(sm.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsedSens))
                    {
                        if (parsedSens >= 0.01f && parsedSens <= 50.0f)
                            foundSens = parsedSens;
                    }

                    var ym = YawLineRegex.Match(line);
                    if (ym.Success && float.TryParse(ym.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsedYaw))
                    {
                        if (parsedYaw >= 0.0001f && parsedYaw <= 1.0f)
                            foundYaw = parsedYaw;
                    }
                }

                if (foundSens.HasValue)
                {
                    float sens = foundSens.Value;
                    float yaw = foundYaw ?? 0.022f;

                    return new CS2ConfigImportResult
                    {
                        Success = true,
                        Sensitivity = sens,
                        YawFactor = yaw,
                        SourceFilePath = filePath,
                        Message = Loc.T($"Imported: Sens {sens:F2}, m_yaw {yaw:F3} ({Path.GetFileName(filePath)})", $"Успешно импортировано: Sens {sens:F2}, m_yaw {yaw:F3} ({Path.GetFileName(filePath)})")
                    };
                }
            }
            catch (Exception ex)
            {
                return new CS2ConfigImportResult
                {
                    Success = false,
                    Message = Loc.T($"File read error: {ex.Message}", $"Ошибка чтения файла: {ex.Message}")
                };
            }

            return new CS2ConfigImportResult
            {
                Success = false,
                Message = Loc.T($"Parameter sensitivity not found in {Path.GetFileName(filePath)}.", $"Параметр sensitivity не найден в {Path.GetFileName(filePath)}.")
            };
        }

        public static string SanitizeNick(string? nick)
        {
            if (string.IsNullOrWhiteSpace(nick)) return "Player";
            string s = nick.Trim();

            // Targeted unicode escape decoding (\uXXXX only, does not corrupt literal backslashes)
            if (s.Contains(@"\u", StringComparison.Ordinal))
            {
                s = Regex.Replace(s, @"\\u([0-9a-fA-F]{4})", m =>
                    ((char)Convert.ToInt32(m.Groups[1].Value, 16)).ToString());
            }

            // Detect and fix UTF-8 decoded as ISO-8859-1 (Mojibake starting with Ð / Ñ / â / Ã)
            if (s.Contains('Ð') || s.Contains('Ñ') || s.Contains('â') || s.Contains('ã') || s.Contains('Ã'))
            {
                try
                {
                    byte[] bytes = System.Text.Encoding.Latin1.GetBytes(s);
                    string fixedStr = System.Text.Encoding.UTF8.GetString(bytes);
                    if (!string.IsNullOrWhiteSpace(fixedStr) && !fixedStr.Contains('\uFFFD'))
                    {
                        s = fixedStr;
                    }
                }
                catch { }
            }

            s = Regex.Replace(s, @"[\x00-\x1F\x7F]", "");
            return string.IsNullOrWhiteSpace(s) ? "Player" : s;
        }

        public static string? DetectLocalSteamPersonaName()
        {
            if (OperatingSystem.IsWindows())
            {
                try
                {
                    using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
                    if (key?.GetValue("LastGameNameUsed") is string lastGameName && !string.IsNullOrWhiteSpace(lastGameName))
                    {
                        return SanitizeNick(lastGameName);
                    }
                }
                catch { }
            }

            foreach (var root in GetSteamRoots())
            {
                string loginUsersPath = Path.Combine(root, "config", "loginusers.vdf");
                if (File.Exists(loginUsersPath))
                {
                    try
                    {
                        string content = File.ReadAllText(loginUsersPath, System.Text.Encoding.UTF8);
                        var users = ParseLoginUsersVdf(content);
                        string? mostRecentName = null;
                        string? firstName = null;

                        foreach (var (_, persona, _, isMostRecent) in users)
                        {
                            if (!string.IsNullOrWhiteSpace(persona))
                            {
                                string name = SanitizeNick(persona);
                                firstName ??= name;
                                if (isMostRecent) mostRecentName = name;
                            }
                        }

                        if (!string.IsNullOrEmpty(mostRecentName)) return mostRecentName;
                        if (!string.IsNullOrEmpty(firstName)) return firstName;
                    }
                    catch { }
                }
            }

            return null;
        }

        public static string? DetectLocalSteamId64(string? preferredNick = null)
        {
            var steamRoots = GetSteamRoots();

            // 1. Check Steam config\loginusers.vdf for exact PersonaName match or MostRecent / AllowAutoLogin
            foreach (var root in steamRoots)
            {
                string loginUsersPath = Path.Combine(root, "config", "loginusers.vdf");
                if (File.Exists(loginUsersPath))
                {
                    try
                    {
                        string content = File.ReadAllText(loginUsersPath, System.Text.Encoding.UTF8);
                        var users = ParseLoginUsersVdf(content);

                        string? exactMatchSid = null;
                        string? partialMatchSid = null;
                        string? mostRecentSid = null;

                        foreach (var (sid, rawPersona, _, isMostRecent) in users)
                        {
                            string persona = string.IsNullOrWhiteSpace(rawPersona) ? "" : SanitizeNick(rawPersona);

                            if (!string.IsNullOrEmpty(preferredNick) && !string.IsNullOrEmpty(persona))
                            {
                                if (persona.Equals(preferredNick, StringComparison.OrdinalIgnoreCase))
                                {
                                    exactMatchSid = sid;
                                }
                                else if (preferredNick.Length >= 3 && persona.Length >= 3 &&
                                         (preferredNick.Contains(persona, StringComparison.OrdinalIgnoreCase) ||
                                          persona.Contains(preferredNick, StringComparison.OrdinalIgnoreCase)))
                                {
                                    partialMatchSid ??= sid;
                                }
                            }

                            if (isMostRecent) mostRecentSid = sid;
                        }

                        if (!string.IsNullOrEmpty(exactMatchSid)) return exactMatchSid;
                        if (!string.IsNullOrEmpty(partialMatchSid)) return partialMatchSid;
                        if (!string.IsNullOrEmpty(mostRecentSid)) return mostRecentSid;
                    }
                    catch { }
                }
            }

            // 2. Fallback to userdata folders ordered by last modification
            foreach (var root in steamRoots)
            {
                string userdata = Path.Combine(root, "userdata");
                if (Directory.Exists(userdata))
                {
                    try
                    {
                        var orderedDirs = Directory.GetDirectories(userdata)
                            .Select(d => new DirectoryInfo(d))
                            .Where(d => uint.TryParse(d.Name, out uint aid) && aid > 0)
                            .OrderByDescending(d => d.LastWriteTime);

                        foreach (var dir in orderedDirs)
                        {
                            if (uint.TryParse(dir.Name, out uint accountId32))
                            {
                                ulong steamId64 = 76561197960265728UL + accountId32;
                                return steamId64.ToString();
                            }
                        }
                    }
                    catch { }
                }
            }

            return null;
        }
    }
}
