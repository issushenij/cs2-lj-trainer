using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Raylib_cs;

namespace LJTrainer.Core
{
    public static class MapImageCache
    {
        private static readonly string CacheDir = Path.Combine(AppContext.BaseDirectory, "cache", "maps");
        private static readonly ConcurrentDictionary<string, Texture2D?> _textureCache = new(StringComparer.OrdinalIgnoreCase);
        private static readonly ConcurrentDictionary<string, bool> _pendingDownloads = new(StringComparer.OrdinalIgnoreCase);
        private static readonly ConcurrentDictionary<string, byte> _queuedMainThreadLoads = new(StringComparer.OrdinalIgnoreCase);
        private static readonly ConcurrentQueue<(string MapName, string FilePath)> _texturesToLoadOnMainThread = new();
        private static readonly HttpClient _httpClient;

        static MapImageCache()
        {
            try
            {
                if (!Directory.Exists(CacheDir))
                {
                    Directory.CreateDirectory(CacheDir);
                }
            }
            catch { }

            _httpClient = new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(8)
            };
            _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");
        }

        private static void EnqueueMainThreadLoad(string cleanName, string filePath)
        {
            if (_queuedMainThreadLoads.TryAdd(cleanName, 0))
            {
                _texturesToLoadOnMainThread.Enqueue((cleanName, filePath));
            }
        }

        public static void UpdateMainThread()
        {
            // Load up to 4 pending textures per frame on the main thread
            int loadedThisFrame = 0;
            while (_texturesToLoadOnMainThread.TryDequeue(out var item) && loadedThisFrame < 4)
            {
                _queuedMainThreadLoads.TryRemove(item.MapName, out _);
                if (_textureCache.ContainsKey(item.MapName)) continue;

                if (File.Exists(item.FilePath))
                {
                    try
                    {
                        var img = Raylib.LoadImage(item.FilePath);
                        if (img.Width > 0 && img.Height > 0)
                        {
                            var tex = Raylib.LoadTextureFromImage(img);
                            Raylib.SetTextureFilter(tex, TextureFilter.Bilinear);
                            Raylib.UnloadImage(img);
                            _textureCache[item.MapName] = tex;
                            loadedThisFrame++;
                        }
                        else
                        {
                            _textureCache[item.MapName] = null;
                        }
                    }
                    catch
                    {
                        _textureCache[item.MapName] = null;
                    }
                }
            }
        }

        public static Texture2D? GetMapTexture(string mapName)
        {
            if (string.IsNullOrWhiteSpace(mapName)) return null;

            // Sanitize map name strictly to prevent path traversal
            string cleanName = Regex.Replace(mapName.Trim().ToLowerInvariant(), @"[^a-z0-9_\-]", "");
            if (string.IsNullOrEmpty(cleanName)) return null;

            if (_textureCache.TryGetValue(cleanName, out var tex))
            {
                return tex;
            }

            string jpgPath = Path.Combine(CacheDir, $"{cleanName}.jpg");
            string pngPath = Path.Combine(CacheDir, $"{cleanName}.png");
            if (File.Exists(jpgPath))
            {
                EnqueueMainThreadLoad(cleanName, jpgPath);
                return null;
            }
            if (File.Exists(pngPath))
            {
                EnqueueMainThreadLoad(cleanName, pngPath);
                return null;
            }

            // Trigger async multi-tier background resolver
            if (_pendingDownloads.TryAdd(cleanName, true))
            {
                Task.Run(async () =>
                {
                    string? downloadedPath = null;
                    try
                    {
                        // Tier 1: Query kztimerglobal API for workshop URL
                        try
                        {
                            string apiUrl = $"https://kztimerglobal.com/api/v2/maps/name/{cleanName}";
                            using var apiResp = await _httpClient.GetAsync(apiUrl);
                            if (apiResp.IsSuccessStatusCode)
                            {
                                string jsonStr = await apiResp.Content.ReadAsStringAsync();
                                using var doc = JsonDocument.Parse(jsonStr);
                                if (doc.RootElement.TryGetProperty("workshop_url", out var wsProp))
                                {
                                    string? wsUrl = wsProp.GetString();
                                    if (!string.IsNullOrEmpty(wsUrl) && wsUrl.Contains("id="))
                                    {
                                        var mMatch = Regex.Match(wsUrl, @"id=(\d+)");
                                        if (mMatch.Success)
                                        {
                                            string wsPageUrl = $"https://steamcommunity.com/sharedfiles/filedetails/?id={mMatch.Groups[1].Value}";
                                            using var pageResp = await _httpClient.GetAsync(wsPageUrl);
                                            if (pageResp.IsSuccessStatusCode)
                                            {
                                                string html = await pageResp.Content.ReadAsStringAsync();
                                                var imgMatch = Regex.Match(html, @"id=""previewImageMain""[^>]*src=""([^""]+)""");
                                                if (!imgMatch.Success)
                                                    imgMatch = Regex.Match(html, @"id=""previewImage""[^>]*src=""([^""]+)""");
                                                if (!imgMatch.Success)
                                                    imgMatch = Regex.Match(html, @"(https://steamuserimages-[^""]+)");

                                                if (imgMatch.Success)
                                                {
                                                    string imgUrl = imgMatch.Groups[1].Value.Replace("&amp;", "&");
                                                    downloadedPath = await TryDownloadImageAsync(imgUrl, cleanName);
                                                    if (downloadedPath != null)
                                                    {
                                                        EnqueueMainThreadLoad(cleanName, downloadedPath);
                                                        return;
                                                    }
                                                }
                                            }
                                        }
                                    }
                                }
                            }
                        }
                        catch { }

                        // Tier 2: Search Steam Workshop browse page directly
                        try
                        {
                            string searchUrl = $"https://steamcommunity.com/workshop/browse/?appid=730&searchtext={cleanName}";
                            using var sResp = await _httpClient.GetAsync(searchUrl);
                            if (sResp.IsSuccessStatusCode)
                            {
                                string html = await sResp.Content.ReadAsStringAsync();
                                var match = Regex.Match(html, @"class=""workshopItemPreviewImage ""[^>]*src=""([^""]+)""");
                                if (!match.Success)
                                    match = Regex.Match(html, @"(https://steamuserimages-[^""]+)");

                                if (match.Success)
                                {
                                    string imgUrl = match.Groups[1].Value.Replace("&amp;", "&");
                                    downloadedPath = await TryDownloadImageAsync(imgUrl, cleanName);
                                    if (downloadedPath != null)
                                    {
                                        EnqueueMainThreadLoad(cleanName, downloadedPath);
                                        return;
                                    }
                                }
                            }
                        }
                        catch { }

                        // Tier 3: Direct CDN Fallbacks
                        string[] candidateUrls = new[]
                        {
                            $"https://raw.githubusercontent.com/KZGlobalTeam/cs2kz-images/master/images/medium/{cleanName}.jpg",
                            $"https://raw.githubusercontent.com/KZGlobalTeam/cs2kz-images/master/images/large/{cleanName}.jpg",
                            $"https://raw.githubusercontent.com/KZGlobalTeam/map-images/master/images/medium/{cleanName}.jpg",
                            $"https://raw.githubusercontent.com/KZGlobalTeam/map-images/master/images/large/{cleanName}.jpg"
                        };

                        foreach (var url in candidateUrls)
                        {
                            downloadedPath = await TryDownloadImageAsync(url, cleanName);
                            if (downloadedPath != null)
                            {
                                EnqueueMainThreadLoad(cleanName, downloadedPath);
                                return;
                            }
                        }

                        // Cache negative result so missing map thumbnails do not trigger infinite 144 FPS HTTP retry storms
                        _textureCache.TryAdd(cleanName, null);
                    }
                    catch
                    {
                        _textureCache.TryAdd(cleanName, null);
                    }
                    finally
                    {
                        _pendingDownloads.TryRemove(cleanName, out _);
                    }
                });
            }

            return null;
        }

        private static async Task<string?> TryDownloadImageAsync(string url, string cleanName)
        {
            try
            {
                using var resp = await _httpClient.GetAsync(url);
                if (resp.IsSuccessStatusCode)
                {
                    var bytes = await resp.Content.ReadAsByteArrayAsync();
                    if (bytes.Length > 100)
                    {
                        bool isJpg = bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF;
                        bool isPng = bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47;
                        if (isJpg || isPng)
                        {
                            string ext = isPng ? ".png" : ".jpg";
                            string finalPath = Path.Combine(CacheDir, $"{cleanName}{ext}");
                            string tmpPath = finalPath + ".tmp";
                            await File.WriteAllBytesAsync(tmpPath, bytes);
                            File.Move(tmpPath, finalPath, overwrite: true);
                            return finalPath;
                        }
                    }
                }
            }
            catch { }
            return null;
        }

        public static void Cleanup()
        {
            foreach (var kvp in _textureCache)
            {
                if (kvp.Value.HasValue && kvp.Value.Value.Id > 0)
                {
                    Raylib.UnloadTexture(kvp.Value.Value);
                }
            }
            _textureCache.Clear();
            _queuedMainThreadLoads.Clear();
        }
    }
}
