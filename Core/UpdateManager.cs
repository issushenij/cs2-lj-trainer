using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace LJTrainer.Core
{
    public class GitHubReleaseInfo
    {
        public string TagName { get; set; } = "";
        public string Name { get; set; } = "";
        public string Body { get; set; } = "";
        public string HtmlUrl { get; set; } = "";
        public string DownloadUrl { get; set; } = "";
        public string ExeDownloadUrl { get; set; } = "";
        public long SizeBytes { get; set; } = 0;
    }

    public static class UpdateManager
    {
        public static string CurrentVersion { get; } = GetCurrentVersion();
        private const string RepoOwner = "issushenij";
        private const string RepoName = "cs2-lj-trainer";
        private const string ApiUrl = $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/latest";

        private static string GetCurrentVersion()
        {
            try
            {
                var asm = System.Reflection.Assembly.GetExecutingAssembly();
                var infoVer = asm.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>()?.InformationalVersion;
                if (!string.IsNullOrEmpty(infoVer))
                {
                    string clean = infoVer.Split('+')[0].Trim();
                    return clean.StartsWith("v", StringComparison.OrdinalIgnoreCase) ? clean : "v" + clean;
                }
                var ver = asm.GetName().Version;
                if (ver != null)
                {
                    return $"v{ver.Major}.{ver.Minor}.{ver.Build}";
                }
            }
            catch { }
            return "v1.2.0";
        }

        private static readonly HttpClient _apiClient = CreateClient(TimeSpan.FromSeconds(10));
        private static readonly HttpClient _downloadClient = CreateClient(TimeSpan.FromMinutes(10));

        private static HttpClient CreateClient(TimeSpan timeout)
        {
            var c = new HttpClient { Timeout = timeout };
            c.DefaultRequestHeaders.Add("User-Agent", "CS2-LJTrainer-App");
            return c;
        }

        private static int _checkingFlag = 0;
        private static int _downloadingFlag = 0;

        public static bool IsChecking => Volatile.Read(ref _checkingFlag) == 1;
        public static bool UpdateAvailable { get; private set; } = false;
        public static bool ShowUpdatePrompt { get; set; } = false;
        public static bool IsDownloading => Volatile.Read(ref _downloadingFlag) == 1;
        public static float DownloadProgress { get; private set; } = 0f;
        public static string StatusMessage { get; private set; } = "";
        public static GitHubReleaseInfo? LatestRelease { get; private set; } = null;

        public static async Task CheckForUpdatesAsync(bool silent = true)
        {
            if (Interlocked.Exchange(ref _checkingFlag, 1) == 1) return;
            if (!silent) StatusMessage = Loc.T("Checking for updates...", "Проверка обновлений...");

            try
            {
                using var response = await _apiClient.GetAsync(ApiUrl);
                if (response.IsSuccessStatusCode)
                {
                    string json = await response.Content.ReadAsStringAsync();
                    using var doc = JsonDocument.Parse(json);
                    var root = doc.RootElement;

                    string tag = root.TryGetProperty("tag_name", out var tEl) ? (tEl.GetString() ?? "") : "";
                    string name = root.TryGetProperty("name", out var nEl) ? (nEl.GetString() ?? tag) : tag;
                    string body = root.TryGetProperty("body", out var bEl) ? (bEl.GetString() ?? "") : "";
                    string htmlUrl = root.TryGetProperty("html_url", out var hEl) ? (hEl.GetString() ?? "") : "";

                    string exeDownloadUrl = "";
                    long size = 0;

                    if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var asset in assetsEl.EnumerateArray())
                        {
                            string aName = asset.TryGetProperty("name", out var anEl) ? (anEl.GetString() ?? "") : "";
                            string aUrl = asset.TryGetProperty("browser_download_url", out var auEl) ? (auEl.GetString() ?? "") : "";
                            long aSize = asset.TryGetProperty("size", out var sEl) ? sEl.GetInt64() : 0;

                            // Strictly accept standalone .exe assets only (never overwrite exe with raw .zip)
                            if (aName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(aUrl))
                            {
                                exeDownloadUrl = aUrl;
                                size = aSize;
                                break;
                            }
                        }
                    }

                    LatestRelease = new GitHubReleaseInfo
                    {
                        TagName = tag,
                        Name = name,
                        Body = body,
                        HtmlUrl = htmlUrl,
                        DownloadUrl = exeDownloadUrl,
                        ExeDownloadUrl = exeDownloadUrl,
                        SizeBytes = size
                    };

                    if (IsNewerVersion(tag, CurrentVersion))
                    {
                        UpdateAvailable = true;
                        ShowUpdatePrompt = true;
                        StatusMessage = Loc.T($"New version available: {tag}", $"Доступна новая версия: {tag}");
                    }
                    else
                    {
                        UpdateAvailable = false;
                        if (!silent) StatusMessage = Loc.T("You are on the latest version.", "У вас установлена последняя версия!");
                    }
                }
                else
                {
                    if (!silent) StatusMessage = Loc.T("Failed to check for updates.", "Не удалось проверить обновления.");
                }
            }
            catch (Exception ex)
            {
                if (!silent) StatusMessage = Loc.T("Connection error while checking updates.", "Ошибка соединения при проверке.");
                Debug.WriteLine($"[UpdateManager] Check failed: {ex.Message}");
            }
            finally
            {
                Volatile.Write(ref _checkingFlag, 0);
            }
        }

        public static bool IsNewerVersion(string remoteTag, string currentTag)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(remoteTag) || string.IsNullOrWhiteSpace(currentTag)) return false;

                string r = remoteTag.Trim().TrimStart('v', 'V').Trim();
                string c = currentTag.Trim().TrimStart('v', 'V').Trim();

                if (string.Equals(r, c, StringComparison.OrdinalIgnoreCase)) return false;

                // Split SemVer core version and optional pre-release suffix
                string rCore = r.Split('-', 2)[0];
                string cCore = c.Split('-', 2)[0];
                bool rIsPre = r.Contains('-');
                bool cIsPre = c.Contains('-');

                var rParts = rCore.Split('.', StringSplitOptions.RemoveEmptyEntries);
                var cParts = cCore.Split('.', StringSplitOptions.RemoveEmptyEntries);
                int maxLen = Math.Max(rParts.Length, cParts.Length);

                for (int i = 0; i < maxLen; i++)
                {
                    int rNum = (i < rParts.Length && int.TryParse(rParts[i], out int rp)) ? rp : 0;
                    int cNum = (i < cParts.Length && int.TryParse(cParts[i], out int cp)) ? cp : 0;

                    if (rNum > cNum) return true;
                    if (rNum < cNum) return false;
                }

                // Same numeric version: stable release > pre-release
                if (!rIsPre && cIsPre) return true;
                return false;
            }
            catch
            {
                return false;
            }
        }

        public static async Task PerformInAppUpdateAsync()
        {
            if (LatestRelease == null || string.IsNullOrEmpty(LatestRelease.ExeDownloadUrl))
            {
                StatusMessage = Loc.T("No .exe asset found in release.", "В релизе не найден исполняемый файл .exe.");
                return;
            }
            if (Interlocked.Exchange(ref _downloadingFlag, 1) == 1) return;

            DownloadProgress = 0.05f;
            StatusMessage = Loc.T("Downloading update...", "Скачивание обновления...");

            string appDir = AppDomain.CurrentDomain.BaseDirectory;
            string tempDir = Path.Combine(Path.GetTempPath(), "LJTrainer_Update_" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(tempDir);

            string downloadPath = Path.Combine(tempDir, "LJTrainer_update.exe");

            try
            {
                using (var response = await _downloadClient.GetAsync(LatestRelease.ExeDownloadUrl, HttpCompletionOption.ResponseHeadersRead))
                {
                    response.EnsureSuccessStatusCode();

                    long totalBytes = response.Content.Headers.ContentLength ?? (LatestRelease.SizeBytes > 0 ? LatestRelease.SizeBytes : -1);

                    using var stream = await response.Content.ReadAsStreamAsync();
                    using var fileStream = new FileStream(downloadPath, FileMode.Create, FileAccess.Write, FileShare.None);

                    byte[] buffer = new byte[81920];
                    long totalRead = 0;
                    int bytesRead;

                    while ((bytesRead = await stream.ReadAsync(buffer)) > 0)
                    {
                        await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead));
                        totalRead += bytesRead;
                        if (totalBytes > 0)
                        {
                            DownloadProgress = Math.Clamp((float)totalRead / totalBytes, 0.05f, 0.95f);
                        }
                    }

                    if (totalBytes > 0 && totalRead < totalBytes)
                    {
                        throw new IOException(Loc.T("Download interrupted before completion.", "Загрузка оборвалась не полностью."));
                    }
                }

                // Verify PE executable header ('M', 'Z') before replacing running binary
                byte[] magic = new byte[2];
                using (var checkFs = new FileStream(downloadPath, FileMode.Open, FileAccess.Read))
                {
                    if (checkFs.Length < 65536 || checkFs.Read(magic, 0, 2) < 2 || magic[0] != (byte)'M' || magic[1] != (byte)'Z')
                    {
                        throw new InvalidDataException(Loc.T("Downloaded file is not a valid Windows PE .exe.", "Скачанный файл не является корректным Windows PE .exe."));
                    }
                }

                DownloadProgress = 0.98f;
                StatusMessage = Loc.T("Preparing to restart...", "Подготовка к перезапуску...");

                UserProfile.Save();
                AppConfig.Save();

                string currentExe = Environment.ProcessPath ?? Path.Combine(appDir, "LJTrainer.exe");
                int currentPid = Environment.ProcessId;

                string updaterPsPath = Path.Combine(tempDir, "apply_update.ps1");
                string psScript = $@"
$pidToWait = {currentPid}
$targetExe = '{currentExe.Replace("'", "''")}'
$sourceExe = '{downloadPath.Replace("'", "''")}'
$tempDir   = '{tempDir.Replace("'", "''")}'

try {{
    $p = Get-Process -Id $pidToWait -ErrorAction SilentlyContinue
    if ($p) {{
        $p.WaitForExit(8000)
    }}
}} catch {{}}

Start-Sleep -Milliseconds 600

$copied = $false
for ($i = 0; $i -lt 10; $i++) {{
    try {{
        Copy-Item -Path $sourceExe -Destination $targetExe -Force -ErrorAction Stop
        $copied = $true
        break
    }} catch {{
        Start-Sleep -Milliseconds 500
    }}
}}

if ($copied) {{
    Start-Process -FilePath $targetExe -WorkingDirectory (Split-Path -Path $targetExe -Parent)
}}

Start-Sleep -Milliseconds 1000
Remove-Item -Path $tempDir -Recurse -Force -ErrorAction SilentlyContinue
";
                File.WriteAllText(updaterPsPath, psScript, System.Text.Encoding.UTF8);

                var psi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{updaterPsPath}\"",
                    UseShellExecute = true,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };

                Process.Start(psi);

                // Cleanly dispose tray icon and console watcher before exiting
                CS2ConsoleWatcher.StopWatching();
                TrayManager.Dispose();
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                Volatile.Write(ref _downloadingFlag, 0);
                StatusMessage = Loc.T("Update install error: ", "Ошибка установки обновления: ") + ex.Message;
                Debug.WriteLine($"[UpdateManager] Update failed: {ex}");
                try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
            }
        }
    }
}
