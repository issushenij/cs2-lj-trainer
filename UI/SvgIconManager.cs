using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Raylib_cs;
using SkiaSharp;
using Svg.Skia;

namespace LJTrainer.UI
{
    public static class SvgIconManager
    {
        private static Texture2D? _texSpeakerHigh;
        private static Texture2D? _texSpeakerLow;
        private static Texture2D? _texSpeakerMute;
        private static Texture2D? _texLjLogo;
        private static Texture2D? _texKreedzLogo;
        private static Texture2D? _texKreedzWatermark;

        public const float KreedzAspect = 231.15f / 313.58f;

        public static void Initialize()
        {
            try
            {
                _texSpeakerHigh = LoadSvgIcon("speaker_high.svg", 64, 64);
                _texSpeakerLow = LoadSvgIcon("speaker_low.svg", 64, 64);
                _texSpeakerMute = LoadSvgIcon("speaker_mute.svg", 64, 64);
                _texLjLogo = LoadSvgIcon("lj_logo_white.svg", 256, 235);
                _texKreedzLogo = LoadSvgIcon("kreedz.svg", 128, 174);
                _texKreedzWatermark = LoadSvgIcon("kreedz.svg", 512, 695);
            }
            catch { }
        }

        private static Texture2D? LoadSvgIcon(string fileName, int width, int height)
        {
            // 1. Prefer embedded assembly resource (works in single-file standalone LJTrainer.exe)
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                string? resName = asm.GetManifestResourceNames()
                    .FirstOrDefault(n => n.EndsWith("." + fileName, StringComparison.OrdinalIgnoreCase));
                if (resName != null)
                {
                    using var stream = asm.GetManifestResourceStream(resName);
                    if (stream != null)
                    {
                        using var reader = new StreamReader(stream);
                        return RasterizeSvgContentToTexture(reader.ReadToEnd(), width, height);
                    }
                }
            }
            catch { }

            // 2. Fallback to disk Assets/icons/ or workspace root
            string[] candidates =
            {
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets", "icons", fileName),
                Path.Combine(Directory.GetCurrentDirectory(), "Assets", "icons", fileName),
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, fileName),
                Path.Combine(Directory.GetCurrentDirectory(), fileName)
            };
            foreach (var p in candidates)
            {
                if (File.Exists(p))
                {
                    return RasterizeSvgContentToTexture(File.ReadAllText(p), width, height);
                }
            }
            return null;
        }

        public static void DrawLjLogoSvg(int x, int y, int width, int height, Color tint)
        {
            if (_texLjLogo.HasValue && _texLjLogo.Value.Id > 0)
            {
                var tex = _texLjLogo.Value;
                Rectangle src = new(0, 0, tex.Width, tex.Height);
                Rectangle dest = new(x, y, width, height);
                Raylib.DrawTexturePro(tex, src, dest, System.Numerics.Vector2.Zero, 0.0f, tint);
            }
        }

        public static bool HasKreedzLogo => _texKreedzLogo.HasValue && _texKreedzLogo.Value.Id > 0;

        public static void DrawKreedzLogo(int x, int y, int boxW, int boxH, Color tint)
        {
            if (!_texKreedzLogo.HasValue || _texKreedzLogo.Value.Id <= 0) return;
            var tex = _texKreedzLogo.Value;

            float scale = MathF.Min((float)boxW / tex.Width, (float)boxH / tex.Height);
            float dw = tex.Width * scale;
            float dh = tex.Height * scale;
            float dx = x + (boxW - dw) * 0.5f;
            float dy = y + (boxH - dh) * 0.5f;

            Rectangle src = new(0, 0, tex.Width, tex.Height);
            Rectangle dest = new(dx, dy, dw, dh);
            Raylib.DrawTexturePro(tex, src, dest, System.Numerics.Vector2.Zero, 0.0f, tint);
        }

        /// <summary>
        /// Draws the subtle screen-space-aligned Kreedz silhouette watermark clipped to a panel/workspace region.
        /// Always anchored identically relative to the window so it aligns seamlessly across panel seams,
        /// sitting above panel surfaces and strictly behind all buttons, inputs, tables, and HUD screens.
        /// </summary>
        public static void DrawKreedzWatermark(int clipX, int clipY, int clipW, int clipH)
        {
            if (!_texKreedzWatermark.HasValue || _texKreedzWatermark.Value.Id <= 0) return;
            if (clipW <= 4 || clipH <= 4) return;

            int screenW = Raylib.GetScreenWidth();
            int screenH = Raylib.GetScreenHeight();
            if (screenW <= 100 || screenH <= 100) return;

            Theme.GetChromeMetrics(out _, out _, out int topChromeH, out int bottomBarH);
            int wsH = Math.Max(200, screenH - topChromeH - bottomBarH);

            float drawH = wsH * 1.04f;
            float drawW = drawH * KreedzAspect;
            float drawX = screenW - drawW * 0.94f;
            float drawY = topChromeH + (wsH - drawH) * 0.35f;

            // Quick intersection skip if clip rect does not overlap the watermark area at all
            if (clipX + clipW <= drawX || clipX >= drawX + drawW || clipY + clipH <= drawY || clipY >= drawY + drawH)
                return;

            var tex = _texKreedzWatermark.Value;
            Color tint = Theme.IsFlatOled
                ? new Color((byte)255, (byte)255, (byte)255, (byte)15)
                : new Color((byte)0, (byte)0, (byte)0, (byte)28);

            Theme.BeginClip(clipX, clipY, clipW, clipH);
            Rectangle src = new(0, 0, tex.Width, tex.Height);
            Rectangle dest = new(drawX, drawY, drawW, drawH);
            Raylib.DrawTexturePro(tex, src, dest, System.Numerics.Vector2.Zero, 0.0f, tint);
            Theme.EndClip();
        }

        private static unsafe Texture2D? RasterizeSvgContentToTexture(string svgContent, int width, int height)
        {
            try
            {
                // Replace black stroke/fill with pure white so Raylib Color tinting works cleanly
                svgContent = Regex.Replace(svgContent, @"(stroke|fill)=""(?:#000000|#000|black)""", @"$1=""#FFFFFF""", RegexOptions.IgnoreCase);
                // If an SVG path omits fill (defaults to black in SVG spec), force white so Raylib tinting works
                if (!svgContent.Contains("fill=", StringComparison.OrdinalIgnoreCase))
                {
                    svgContent = Regex.Replace(svgContent, @"<path\b", @"<path fill=""#FFFFFF""", RegexOptions.IgnoreCase);
                }

                using var svg = new SKSvg();
                using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(svgContent));
                var skPic = svg.Load(stream);

                if (skPic == null || skPic.CullRect.Width <= 0.001f || skPic.CullRect.Height <= 0.001f) return null;

                // Use Unpremul so Raylib's straight-alpha blending produces zero dark halos
                using var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
                using var canvas = new SKCanvas(bitmap);
                canvas.Clear(SKColors.Transparent);

                float scaleX = width / skPic.CullRect.Width;
                float scaleY = height / skPic.CullRect.Height;
                canvas.Scale(scaleX, scaleY);
                canvas.Translate(-skPic.CullRect.Left, -skPic.CullRect.Top);
                canvas.DrawPicture(skPic);
                canvas.Flush();

                var bytes = bitmap.Bytes;
                fixed (byte* ptr = bytes)
                {
                    Image rayImg = new Image
                    {
                        Data = ptr,
                        Width = width,
                        Height = height,
                        Mipmaps = 1,
                        Format = PixelFormat.UncompressedR8G8B8A8
                    };

                    Texture2D tex = Raylib.LoadTextureFromImage(rayImg);
                    Raylib.SetTextureFilter(tex, TextureFilter.Bilinear);
                    return tex;
                }
            }
            catch
            {
                return null;
            }
        }

        public static void DrawSpeakerSvg(int cx, int cy, int size, Color tint, bool muted, float volume = 1.0f)
        {
            Texture2D? targetTex = muted
                ? _texSpeakerMute
                : (volume > 0.4f ? _texSpeakerHigh : _texSpeakerLow);

            if (targetTex.HasValue && targetTex.Value.Id > 0)
            {
                var tex = targetTex.Value;
                Rectangle src = new(0, 0, tex.Width, tex.Height);
                Rectangle dest = new(cx - size / 2f, cy - size / 2f, size, size);
                Raylib.DrawTexturePro(tex, src, dest, System.Numerics.Vector2.Zero, 0.0f, tint);
            }
            else
            {
                Theme.DrawSpeakerIcon(cx, cy, size, tint, muted, volume);
            }
        }

        public static void Cleanup()
        {
            if (_texSpeakerHigh.HasValue && _texSpeakerHigh.Value.Id > 0) Raylib.UnloadTexture(_texSpeakerHigh.Value);
            if (_texSpeakerLow.HasValue && _texSpeakerLow.Value.Id > 0) Raylib.UnloadTexture(_texSpeakerLow.Value);
            if (_texSpeakerMute.HasValue && _texSpeakerMute.Value.Id > 0) Raylib.UnloadTexture(_texSpeakerMute.Value);
            if (_texLjLogo.HasValue && _texLjLogo.Value.Id > 0) Raylib.UnloadTexture(_texLjLogo.Value);
            if (_texKreedzLogo.HasValue && _texKreedzLogo.Value.Id > 0) Raylib.UnloadTexture(_texKreedzLogo.Value);
            if (_texKreedzWatermark.HasValue && _texKreedzWatermark.Value.Id > 0) Raylib.UnloadTexture(_texKreedzWatermark.Value);
            _texSpeakerHigh = null;
            _texSpeakerLow = null;
            _texSpeakerMute = null;
            _texLjLogo = null;
        }
    }
}
