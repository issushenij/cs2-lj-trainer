using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Raylib_cs;
using LJTrainer.Core;

namespace LJTrainer.UI
{
    public static class Theme
    {
        // Dual-font Architecture: Display (Segoe UI Bold) + Mono (Consolas Bold)
        public static Font FontHudTiny       { get; private set; } // 11px native crisp font for compact overlay
        public static Font FontHudSmall      { get; private set; } // 13px native crisp font for overlay
        public static Font FontHudRegular    { get; private set; } // 15px native crisp font for overlay
        public static Font FontHudMedium     { get; private set; } // 20px crisp font for overlay
        public static Font FontDisplaySmall  { get; private set; } // ~24px
        public static Font FontDisplayMedium { get; private set; } // ~38px
        public static Font FontDisplayLarge  { get; private set; } // ~58px

        public static Font FontMonoSmall     { get; private set; } // ~22px
        public static Font FontMonoMedium    { get; private set; } // ~34px
        public static Font FontMonoLarge     { get; private set; } // ~52px

        public static bool HasCustomFont { get; private set; } = false;

        // Global UI input gate & active scissor clip stack (prevents click-through behind modals and outside scroll viewports)
        public static bool InputBlocked { get; set; } = false;
        private static readonly Stack<Rectangle> _clipStack = new();

        public static void BeginClip(int x, int y, int width, int height)
        {
            int w = Math.Max(0, width);
            int h = Math.Max(0, height);
            Rectangle rect = new(x, y, w, h);
            if (_clipStack.Count > 0)
            {
                Rectangle parent = _clipStack.Peek();
                float ix = MathF.Max(parent.X, rect.X);
                float iy = MathF.Max(parent.Y, rect.Y);
                float ir = MathF.Min(parent.X + parent.Width, rect.X + rect.Width);
                float ib = MathF.Min(parent.Y + parent.Height, rect.Y + rect.Height);
                rect = new Rectangle(ix, iy, MathF.Max(0, ir - ix), MathF.Max(0, ib - iy));
            }
            _clipStack.Push(rect);
            Raylib.BeginScissorMode((int)rect.X, (int)rect.Y, (int)rect.Width, (int)rect.Height);
        }

        public static void EndClip()
        {
            if (_clipStack.Count > 0) _clipStack.Pop();
            if (_clipStack.Count > 0)
            {
                Rectangle parent = _clipStack.Peek();
                Raylib.BeginScissorMode((int)parent.X, (int)parent.Y, (int)parent.Width, (int)parent.Height);
            }
            else
            {
                Raylib.EndScissorMode();
            }
        }

        public static bool IsPointInActiveClip(Vector2 p)
        {
            if (_clipStack.Count == 0) return true;
            Rectangle r = _clipStack.Peek();
            return p.X >= r.X && p.X <= r.X + r.Width && p.Y >= r.Y && p.Y <= r.Y + r.Height;
        }

        public static string TruncateText(string text, int maxWidth, int fontSize, bool isDisplay = false)
        {
            if (string.IsNullOrEmpty(text) || maxWidth <= 8) return "";
            int w = isDisplay ? MeasureDisplayText(text, fontSize) : MeasureText(text, fontSize);
            if (w <= maxWidth) return text;
            string ellipsis = "...";
            int ellW = isDisplay ? MeasureDisplayText(ellipsis, fontSize) : MeasureText(ellipsis, fontSize);
            if (ellW >= maxWidth) return "";
            int lo = 0, hi = text.Length;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                int mw = isDisplay ? MeasureDisplayText(text[..mid], fontSize) : MeasureText(text[..mid], fontSize);
                if (mw + ellW <= maxWidth) lo = mid;
                else hi = mid - 1;
            }
            return lo > 0 ? text[..lo] + ellipsis : "";
        }

        public static void InitializeFont()
        {
            try
            {
                // 1. High-precision Technical Display Font (Segoe UI Bold / Arial Bold - Complete Unicode & Cyrillic)
                string displayPath = @"C:\Windows\Fonts\segoeuib.ttf";
                if (!File.Exists(displayPath)) displayPath = @"C:\Windows\Fonts\arialbd.ttf";
                if (!File.Exists(displayPath)) displayPath = @"C:\Windows\Fonts\tahomabd.ttf";

                // 2. Monospace Technical Font (Consolas Bold - Data, telemetry, code)
                string monoPath = @"C:\Windows\Fonts\consolab.ttf";
                if (!File.Exists(monoPath)) monoPath = @"C:\Windows\Fonts\consola.ttf";
                if (!File.Exists(monoPath)) monoPath = @"C:\Windows\Fonts\courbd.ttf";

                var cpList = new HashSet<int>();
                for (int i = 32;     i <= 255;   i++) cpList.Add(i); // Basic Latin
                for (int i = 0x0100; i <= 0x024F; i++) cpList.Add(i); // Latin Ext
                for (int i = 0x0400; i <= 0x052F; i++) cpList.Add(i); // Cyrillic (Full Russian)
                for (int i = 0x2000; i <= 0x206F; i++) cpList.Add(i); // Punctuation
                for (int i = 0x2190; i <= 0x22FF; i++) cpList.Add(i); // Arrows & Math
                for (int i = 0x2500; i <= 0x257F; i++) cpList.Add(i); // Box Drawing
                for (int i = 0x2580; i <= 0x259F; i++) cpList.Add(i); // Blocks
                for (int i = 0x25A0; i <= 0x27BF; i++) cpList.Add(i); // Shapes

                int[] codepoints = new int[cpList.Count];
                cpList.CopyTo(codepoints);
                Array.Sort(codepoints);

                bool loadedAny = false;

                // Load Display Fonts
                if (File.Exists(displayPath))
                {
                    FontHudTiny = Raylib.LoadFontEx(displayPath, 11, codepoints, codepoints.Length);
                    Raylib.SetTextureFilter(FontHudTiny.Texture, TextureFilter.Bilinear);

                    FontHudSmall = Raylib.LoadFontEx(displayPath, 13, codepoints, codepoints.Length);
                    Raylib.SetTextureFilter(FontHudSmall.Texture, TextureFilter.Bilinear);

                    FontHudRegular = Raylib.LoadFontEx(displayPath, 15, codepoints, codepoints.Length);
                    Raylib.SetTextureFilter(FontHudRegular.Texture, TextureFilter.Bilinear);

                    FontHudMedium = Raylib.LoadFontEx(displayPath, 20, codepoints, codepoints.Length);
                    Raylib.SetTextureFilter(FontHudMedium.Texture, TextureFilter.Bilinear);

                    FontDisplaySmall = Raylib.LoadFontEx(displayPath, 24, codepoints, codepoints.Length);
                    Raylib.SetTextureFilter(FontDisplaySmall.Texture, TextureFilter.Bilinear);

                    FontDisplayMedium = Raylib.LoadFontEx(displayPath, 38, codepoints, codepoints.Length);
                    Raylib.SetTextureFilter(FontDisplayMedium.Texture, TextureFilter.Bilinear);

                    FontDisplayLarge = Raylib.LoadFontEx(displayPath, 58, codepoints, codepoints.Length);
                    Raylib.SetTextureFilter(FontDisplayLarge.Texture, TextureFilter.Bilinear);
                    loadedAny = true;
                }

                // Load Monospace Fonts with smooth Bilinear filtering
                if (File.Exists(monoPath))
                {
                    FontMonoSmall = Raylib.LoadFontEx(monoPath, 22, codepoints, codepoints.Length);
                    Raylib.SetTextureFilter(FontMonoSmall.Texture, TextureFilter.Bilinear);

                    FontMonoMedium = Raylib.LoadFontEx(monoPath, 34, codepoints, codepoints.Length);
                    Raylib.SetTextureFilter(FontMonoMedium.Texture, TextureFilter.Bilinear);

                    FontMonoLarge = Raylib.LoadFontEx(monoPath, 52, codepoints, codepoints.Length);
                    Raylib.SetTextureFilter(FontMonoLarge.Texture, TextureFilter.Bilinear);
                    loadedAny = true;
                }

                HasCustomFont = loadedAny;
            }
            catch
            {
                HasCustomFont = false;
            }
        }

        public static void Cleanup()
        {
            if (!HasCustomFont) return;
            static void SafeUnload(Font f) { if (f.Texture.Id > 0) Raylib.UnloadFont(f); }
            try
            {
                SafeUnload(FontHudTiny);
                SafeUnload(FontHudSmall);
                SafeUnload(FontHudRegular);
                SafeUnload(FontHudMedium);
                SafeUnload(FontDisplaySmall);
                SafeUnload(FontDisplayMedium);
                SafeUnload(FontDisplayLarge);
                SafeUnload(FontMonoSmall);
                SafeUnload(FontMonoMedium);
                SafeUnload(FontMonoLarge);
            }
            catch { }
            HasCustomFont = false;
        }

        private static Font GetDisplayFont(int scaledSize)
        {
            if (scaledSize <= 22) return FontDisplaySmall;
            if (scaledSize <= 38) return FontDisplayMedium;
            return FontDisplayLarge;
        }

        private static Font GetMonoFont(int scaledSize)
        {
            if (scaledSize <= 22) return FontMonoSmall;
            if (scaledSize <= 38) return FontMonoMedium;
            return FontMonoLarge;
        }

        public static int GetScaledFontSize(int baseSize)
        {
            float scale = Math.Clamp(AppConfig.Instance.UiScale, 0.8f, 1.6f);
            return Math.Max(8, (int)Math.Round(baseSize * scale));
        }

        // Standard Text (Uses Technical Monospace Font for OpenCode / Obsidian feel)
        public static void DrawText(string text, int x, int y, int fontSize, Color color)
        {
            if (string.IsNullOrEmpty(text)) return;
            int scaled = GetScaledFontSize(fontSize);
            if (HasCustomFont && FontMonoSmall.Texture.Id > 0)
                Raylib.DrawTextEx(GetMonoFont(scaled), text, new Vector2(x, y), scaled, 0.5f, color);
            else
                Raylib.DrawText(text, x, y, scaled, color);
        }

        // Display Header Text (Uses Bold Grotesk Bahnschrift Font)
        public static void DrawDisplayText(string text, int x, int y, int fontSize, Color color)
        {
            if (string.IsNullOrEmpty(text)) return;
            int scaled = GetScaledFontSize(fontSize);
            if (HasCustomFont && FontDisplaySmall.Texture.Id > 0)
                Raylib.DrawTextEx(GetDisplayFont(scaled), text, new Vector2(x, y), scaled, 1.0f, color);
            else
                Raylib.DrawText(text, x, y, scaled, color);
        }

        public static int MeasureText(string text, int fontSize)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            int scaled = GetScaledFontSize(fontSize);
            if (HasCustomFont && FontMonoSmall.Texture.Id > 0)
                return (int)Math.Ceiling(Raylib.MeasureTextEx(GetMonoFont(scaled), text, scaled, 0.5f).X);
            return Raylib.MeasureText(text, scaled);
        }

        public static int MeasureDisplayText(string text, int fontSize)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            int scaled = GetScaledFontSize(fontSize);
            if (HasCustomFont && FontDisplaySmall.Texture.Id > 0)
                return (int)Math.Ceiling(Raylib.MeasureTextEx(GetDisplayFont(scaled), text, scaled, 1.0f).X);
            return Raylib.MeasureText(text, scaled);
        }

        private static Font SelectOverlayFont(int fontSize, bool isDisplay)
        {
            if (!isDisplay && FontMonoSmall.Texture.Id > 0)
                return GetMonoFont(fontSize);

            if (fontSize <= 11 && FontHudTiny.Texture.Id > 0) return FontHudTiny;
            if (fontSize <= 13 && FontHudSmall.Texture.Id > 0) return FontHudSmall;
            if (fontSize <= 16 && FontHudRegular.Texture.Id > 0) return FontHudRegular;
            if (fontSize <= 22 && FontHudMedium.Texture.Id > 0) return FontHudMedium;
            return GetDisplayFont(fontSize);
        }

        public static void DrawOverlayText(string text, int x, int y, int fontSize, Color color, bool isDisplay = true)
        {
            if (string.IsNullOrEmpty(text)) return;
            int drawSize = Math.Clamp(fontSize, 9, 48);
            Font font = SelectOverlayFont(drawSize, isDisplay);

            if (HasCustomFont && font.Texture.Id > 0)
                Raylib.DrawTextEx(font, text, new Vector2(x, y), drawSize, 0.5f, color);
            else
                Raylib.DrawText(text, x, y, drawSize, color);
        }

        public static int MeasureOverlayText(string text, int fontSize, bool isDisplay = true)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            int drawSize = Math.Clamp(fontSize, 9, 48);
            Font font = SelectOverlayFont(drawSize, isDisplay);

            if (HasCustomFont && font.Texture.Id > 0)
                return (int)Math.Ceiling(Raylib.MeasureTextEx(font, text, drawSize, 0.5f).X);
            return Raylib.MeasureText(text, drawSize);
        }

        public static string TruncateOverlayText(string text, int maxWidth, int fontSize, bool isDisplay = true)
        {
            if (string.IsNullOrEmpty(text) || maxWidth <= 8) return "";
            if (MeasureOverlayText(text, fontSize, isDisplay) <= maxWidth) return text;
            string ellipsis = "..";
            int ellW = MeasureOverlayText(ellipsis, fontSize, isDisplay);
            if (ellW >= maxWidth) return "";
            int lo = 0, hi = text.Length;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (MeasureOverlayText(text[..mid], fontSize, isDisplay) + ellW <= maxWidth) lo = mid;
                else hi = mid - 1;
            }
            return lo > 0 ? text[..lo] + ellipsis : "";
        }

        public static int MeasureWrappedTextHeight(string text, int maxWidth, int fontSize, int lineSpacing)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            int scaledSize = GetScaledFontSize(fontSize);
            int totalH = 0;
            foreach (var para in text.Split('\n'))
            {
                if (string.IsNullOrWhiteSpace(para))
                {
                    totalH += scaledSize + lineSpacing;
                    continue;
                }
                string curLine = "";
                foreach (var word in para.Split(' '))
                {
                    string testLine = string.IsNullOrEmpty(curLine) ? word : $"{curLine} {word}";
                    if (MeasureText(testLine, fontSize) > maxWidth && !string.IsNullOrEmpty(curLine))
                    {
                        totalH += scaledSize + lineSpacing;
                        curLine = word;
                    }
                    else curLine = testLine;
                }
                if (!string.IsNullOrEmpty(curLine))
                    totalH += scaledSize + lineSpacing;
            }
            return totalH;
        }

        public static int DrawWrappedText(string text, int x, int y, int maxWidth, int fontSize, int lineSpacing, Color color)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            int scaledSize = GetScaledFontSize(fontSize);
            int curY = y;
            foreach (var para in text.Split('\n'))
            {
                if (string.IsNullOrWhiteSpace(para))
                {
                    curY += scaledSize + lineSpacing;
                    continue;
                }
                string curLine = "";
                foreach (var word in para.Split(' '))
                {
                    string testLine = string.IsNullOrEmpty(curLine) ? word : $"{curLine} {word}";
                    if (MeasureText(testLine, fontSize) > maxWidth && !string.IsNullOrEmpty(curLine))
                    {
                        DrawText(curLine, x, curY, fontSize, color);
                        curY += scaledSize + lineSpacing;
                        curLine = word;
                    }
                    else curLine = testLine;
                }
                if (!string.IsNullOrEmpty(curLine))
                {
                    DrawText(curLine, x, curY, fontSize, color);
                    curY += scaledSize + lineSpacing;
                }
            }
            return curY - y;
        }

        // -- CURATED 2-THEME ENGINE: OLIVE 2003 (DEFAULT) & OLED MONO (MINIMAL B&W) -
        public readonly struct VguiPalette
        {
            public readonly string NameEn;
            public readonly string NameRu;
            public readonly string DescEn;
            public readonly string DescRu;
            public readonly bool IsFlatOled;
            public readonly Color Chassis;       // Main window & idle control fill
            public readonly Color Panel;         // Secondary panel surface
            public readonly Color Header;        // Title / header bar
            public readonly Color Recessed;      // Sunken tabs, wells, status panes
            public readonly Color DeepWell;      // Numeric readouts, checkboxes, lists
            public readonly Color BevelLight;    // 1px top/left 3D highlight (or flat border in OLED)
            public readonly Color BevelDark;     // 1px bottom/right 3D shadow (or flat border in OLED)
            public readonly Color Border;        // Hairline dividers
            public readonly Color ButtonHover;   // Hover surface
            public readonly Color ButtonActive;  // Active/pressed surface
            public readonly Color Accent;        // Primary accent (gold in Olive, pure white in OLED)
            public readonly Color TextPrimary;   // Main legible text
            public readonly Color TextSecondary; // Secondary labels
            public readonly Color TextDim;       // Muted hints
            public readonly Color HudScreen;     // Recessed HUD / chart viewport
            public readonly Color HudGrid;       // Subtle coordinate grid (0 alpha in OLED)

            public VguiPalette(
                string nameEn, string nameRu, string descEn, string descRu, bool isFlatOled,
                Color chassis, Color panel, Color header, Color recessed, Color deepWell,
                Color bevelLight, Color bevelDark, Color border, Color buttonHover, Color buttonActive,
                Color accent, Color textPrimary, Color textSecondary, Color textDim,
                Color hudScreen, Color hudGrid)
            {
                NameEn = nameEn; NameRu = nameRu; DescEn = descEn; DescRu = descRu; IsFlatOled = isFlatOled;
                Chassis = chassis; Panel = panel; Header = header; Recessed = recessed; DeepWell = deepWell;
                BevelLight = bevelLight; BevelDark = bevelDark; Border = border;
                ButtonHover = buttonHover; ButtonActive = buttonActive;
                Accent = accent; TextPrimary = textPrimary; TextSecondary = textSecondary; TextDim = textDim;
                HudScreen = hudScreen; HudGrid = hudGrid;
            }
        }

        public static readonly VguiPalette[] Palettes =
        {
            // 0: Olive 2003 (Default authentic matte olive + warm gold + crisp 1px 3D bevels)
            new VguiPalette(
                "Olive 2003", "Олива 2003",
                "Classic tactical olive with 1px 3D bevels",
                "Классическая оливковая с 3D-фасками 1px",
                isFlatOled: false,
                chassis:       new Color(76,  88,  68,  255), // #4C5844
                panel:         new Color(70,  81,  62,  255), // #46513E
                header:        new Color(62,  73,  55,  255), // #3E4937
                recessed:      new Color(58,  67,  52,  255), // #3A4334
                deepWell:      new Color(41,  48,  36,  255), // #293024
                bevelLight:    new Color(136, 145, 128, 255), // #889180
                bevelDark:     new Color(38,  44,  33,  255), // #262C21
                border:        new Color(46,  54,  40,  255), // #2E3628
                buttonHover:   new Color(86,  99,  77,  255), // #56634D
                buttonActive:  new Color(58,  67,  52,  255), // #3A4334
                accent:        new Color(202, 187, 84,  255), // #CABB54
                textPrimary:   new Color(224, 230, 219, 255), // #E0E6DB
                textSecondary: new Color(176, 186, 168, 255), // #B0BAA8
                textDim:       new Color(140, 150, 132, 255), // #8C9684
                hudScreen:     new Color(22,  27,  20,  255), // #161B14
                hudGrid:       new Color(136, 160, 118, 22)
            ),
            // 1: OLED Mono (Pure #000000 B&W OLED minimalism — zero bevels, zero shadows, zero grids)
            new VguiPalette(
                "OLED Mono", "ЧБ OLED",
                "Pure #000000 B&W minimal, zero visual effects",
                "Чистый #000000 ЧБ минимализм без эффектов",
                isFlatOled: true,
                chassis:       new Color(0,   0,   0,   255), // #000000 Pure OLED black
                panel:         new Color(0,   0,   0,   255), // #000000
                header:        new Color(6,   6,   6,   255), // #060606
                recessed:      new Color(0,   0,   0,   255), // #000000
                deepWell:      new Color(8,   8,   8,   255), // #080808
                bevelLight:    new Color(38,  38,  38,  255), // #262626
                bevelDark:     new Color(38,  38,  38,  255), // #262626
                border:        new Color(34,  34,  34,  255), // #222222
                buttonHover:   new Color(18,  18,  18,  255), // #121212
                buttonActive:  new Color(24,  24,  24,  255), // #181818
                accent:        new Color(255, 255, 255, 255), // #FFFFFF
                textPrimary:   new Color(240, 240, 240, 255), // #F0F0F0
                textSecondary: new Color(144, 144, 144, 255), // #909090
                textDim:       new Color(88,  88,  88,  255), // #585858
                hudScreen:     new Color(0,   0,   0,   255), // #000000
                hudGrid:       new Color(0,   0,   0,   0)    // Zero grid in OLED Mono
            )
        };

        // 8 Old-School Crosshair / AR Width Guide Swatch Colors
        public static readonly Color[] OldSchoolGuideColors =
        {
            new(245, 247, 252, 255), // 0: White
            new(82,  240, 82,  255), // 1: Classic Green
            new(232, 216, 74,  255), // 2: Classic Yellow
            new(82,  224, 255, 255), // 3: Classic Cyan
            new(255, 72,  72,  255), // 4: Classic Red
            new(255, 143, 36,  255), // 5: Classic Orange
            new(168, 255, 53,  255), // 6: Classic Lime
            new(255, 85,  221, 255)  // 7: Classic Magenta
        };

        public static string GetGuideColorName(int idx) => idx switch
        {
            1 => Loc.T("Green", "Зеленый"),
            2 => Loc.T("Yellow", "Желтый"),
            3 => Loc.T("Cyan", "Циан"),
            4 => Loc.T("Red", "Красный"),
            5 => Loc.T("Orange", "Оранжевый"),
            6 => Loc.T("Lime", "Лайм"),
            7 => Loc.T("Magenta", "Пурпурный"),
            _ => Loc.T("White", "Белый")
        };

        public static VguiPalette ActivePalette => Palettes[Math.Clamp(AppConfig.Instance.OldSchoolPaletteIndex, 0, Palettes.Length - 1)];
        public static bool IsFlatOled => ActivePalette.IsFlatOled;
        public static bool IsLightChassis => false;

        public static Color BgDark          => ActivePalette.Chassis;
        public static Color BgPanel         => ActivePalette.Panel;
        public static Color BgPanelHeader   => ActivePalette.Header;
        public static Color BgRecessed      => ActivePalette.Recessed;
        public static Color BgDeepWell      => ActivePalette.DeepWell;
        public static Color BevelLight      => ActivePalette.BevelLight;
        public static Color BevelDark       => ActivePalette.BevelDark;
        public static Color Border          => ActivePalette.Border;
        public static Color BorderHighlight => IsFlatOled ? new Color(110, 110, 110, 255) : ActivePalette.BevelLight;

        // When true, text + status accents resolve to HUD-screen variants (charts / trajectory canvases)
        public static bool HudScope = false;

        public static Color TextWhite       => HudScope ? HudText : ActivePalette.TextPrimary;
        public static Color TextMuted       => HudScope ? HudMuted : ActivePalette.TextSecondary;
        public static Color TextDim         => HudScope ? (IsFlatOled ? new Color(96, 96, 96, 255) : new Color(118, 128, 112, 255)) : ActivePalette.TextDim;

        public static Color NeonCyan        => IsFlatOled ? new Color(255, 255, 255, 255) : (HudScope ? new Color(118, 214, 230, 255) : ActivePalette.Accent);
        public static Color BgButtonIdle    => ActivePalette.Chassis;
        public static Color BgButtonHover   => ActivePalette.ButtonHover;
        public static Color BgButtonActive  => ActivePalette.ButtonActive;

        // Recessed Dark HUD Viewport Tokens (pure B&W in OLED Mono)
        public static Color BgHudScreen     => ActivePalette.HudScreen;
        public static Color HudGrid         => ActivePalette.HudGrid;
        public static Color HudText         => IsFlatOled ? new Color(245, 245, 245, 255) : new Color(228, 234, 224, 255);
        public static Color HudMuted        => IsFlatOled ? new Color(136, 136, 136, 255) : new Color(146, 158, 139, 255);
        public static Color HudGold         => IsFlatOled ? new Color(255, 255, 255, 255) : new Color(232, 214, 78,  255);
        public static Color HudGreen        => IsFlatOled ? new Color(230, 230, 230, 255) : new Color(132, 220, 98,  255);
        public static Color HudRed          => IsFlatOled ? new Color(152, 152, 152, 255) : new Color(232, 92,  82,  255);

        // Status accents (strictly monochrome B&W in OLED Mono, authentic warm/tactical in Olive 2003)
        public static Color NeonGreen  => IsFlatOled ? new Color(255, 255, 255, 255) : new Color(132, 220, 98,  255);
        public static Color NeonGold   => IsFlatOled ? new Color(238, 238, 238, 255) : new Color(214, 192, 82,  255);
        public static Color NeonOrange => IsFlatOled ? new Color(166, 166, 166, 255) : new Color(234, 134, 62,  255);
        public static Color NeonRed    => IsFlatOled ? new Color(140, 140, 140, 255) : new Color(232, 90,  82,  255);
        public static Color NeonPurple => IsFlatOled ? new Color(224, 224, 224, 255) : new Color(182, 140, 236, 255);
        public static Color NeonBlue   => IsFlatOled ? new Color(204, 204, 204, 255) : new Color(118, 184, 240, 255);

        public static readonly Color[] StrafeColors =
        {
            new(112, 182, 240, 255),
            new(132, 220, 98,  255),
            new(232, 206, 80,  255),
            new(236, 134, 64,  255),
            new(182, 140, 236, 255),
            new(92,  218, 224, 255),
            new(172, 232, 74,  255),
            new(234, 88,  82,  255),
        };

        private static readonly Color[] OledStrafeColors =
        {
            new(255, 255, 255, 255),
            new(210, 210, 210, 255),
            new(240, 240, 240, 255),
            new(180, 180, 180, 255),
            new(225, 225, 225, 255),
            new(195, 195, 195, 255),
            new(245, 245, 245, 255),
            new(165, 165, 165, 255),
        };

        public static Color GetStrafeColor(int idx)
        {
            var arr = IsFlatOled ? OledStrafeColors : StrafeColors;
            return arr[Math.Abs(idx) % arr.Length];
        }

        public static Color GetTierColor(string tier)
        {
            if (IsFlatOled)
            {
                return tier.ToUpperInvariant() switch
                {
                    "WRECKER" or "MONSTER" or "WR TIER" or "OWNAGE" or "GODLIKE" => new Color(255, 255, 255, 255),
                    "PERFECT" or "IMPRESSIVE" => new Color(210, 210, 210, 255),
                    _ => TextMuted
                };
            }
            return tier.ToUpperInvariant() switch
            {
                "MONSTER" or "WR TIER" => NeonPurple,
                "HOLY SHIT"            => NeonRed,
                "OWNAGE" or "WICKED"   => NeonOrange,
                "GODLIKE"              => NeonGold,
                "PERFECT"              => NeonGreen,
                "IMPRESSIVE"           => NeonBlue,
                "DECENT"               => new Color(132, 188, 242, 255),
                _                      => TextMuted,
            };
        }

        // -- ADAPTIVE PRIMITIVES (Authentic 1px 3D VGUI2 in Olive / Flat 1px in OLED) -
        public static void DrawVguiOutset(int x, int y, int width, int height, Color? bgColor = null)
        {
            if (width <= 1 || height <= 1) return;
            Raylib.DrawRectangle(x, y, width, height, bgColor ?? BgDark);
            if (IsFlatOled)
            {
                Raylib.DrawRectangleLines(x, y, width, height, Border);
                return;
            }
            int rx = x + width - 1;
            int by = y + height - 1;
            Raylib.DrawLine(x, y, rx, y, BevelLight);
            Raylib.DrawLine(x, y, x, by, BevelLight);
            Raylib.DrawLine(x, by, rx, by, BevelDark);
            Raylib.DrawLine(rx, y, rx, by, BevelDark);
        }

        public static void DrawVguiInset(int x, int y, int width, int height, Color? bgColor = null)
        {
            if (width <= 1 || height <= 1) return;
            Raylib.DrawRectangle(x, y, width, height, bgColor ?? BgRecessed);
            if (IsFlatOled)
            {
                Raylib.DrawRectangleLines(x, y, width, height, Border);
                return;
            }
            int rx = x + width - 1;
            int by = y + height - 1;
            Raylib.DrawLine(x, y, rx, y, BevelDark);
            Raylib.DrawLine(x, y, x, by, BevelDark);
            Raylib.DrawLine(x, by, rx, by, BevelLight);
            Raylib.DrawLine(rx, y, rx, by, BevelLight);
        }

        public static void DrawVguiScreen(int x, int y, int width, int height, bool withGrid = true)
        {
            DrawVguiInset(x, y, width, height, BgHudScreen);
            if (!IsFlatOled && withGrid && width > 32 && height > 32)
            {
                Color gCol = HudGrid;
                int step = 28;
                for (int gx = x + step; gx < x + width - 2; gx += step)
                    Raylib.DrawLine(gx, y + 2, gx, y + height - 2, gCol);
                for (int gy = y + step; gy < y + height - 2; gy += step)
                    Raylib.DrawLine(x + 2, gy, x + width - 2, gy, gCol);
            }
        }

        public static void DrawVguiGroupBox(int x, int y, int width, int height, string title)
        {
            if (width <= 16 || height <= 16) return;
            int titleH = GetScaledFontSize(10);
            int topY = y + titleH / 2;
            int by = y + height - 1;

            if (IsFlatOled)
            {
                Raylib.DrawRectangleLines(x, topY, width, Math.Max(2, by - topY + 1), Border);
            }
            else
            {
                Color lightEtch = new Color(BevelLight.R, BevelLight.G, BevelLight.B, (byte)120);
                Raylib.DrawRectangleLines(x + 1, topY + 1, width - 2, Math.Max(2, by - topY - 1), lightEtch);
                Raylib.DrawRectangleLines(x, topY, width - 1, Math.Max(2, by - topY), BevelDark);
            }

            if (!string.IsNullOrEmpty(title))
            {
                string t = TruncateText(title, Math.Max(20, width - 28), 10);
                int tw = MeasureText(t, 10);
                int tx = x + 10;
                Raylib.DrawRectangle(tx - 4, y, tw + 8, titleH + 2, BgDark);
                DrawText(t, tx, y, 10, IsFlatOled ? TextMuted : NeonCyan);
            }
        }

        public static void DrawVguiNumericBox(int x, int y, int width, int height, string text, Color? textColor = null, int fontSize = 10)
        {
            DrawVguiInset(x, y, width, height, BgDeepWell);
            string disp = TruncateText(text, Math.Max(8, width - 8), fontSize);
            int tw = MeasureText(disp, fontSize);
            int th = GetScaledFontSize(fontSize);
            DrawText(disp, x + (width - tw) / 2, y + (height - th) / 2, fontSize, textColor ?? TextWhite);
        }

        public static bool DrawVguiTab(int x, int y, int width, int height, string label, bool active, int fontSize = 10, bool enabled = true)
        {
            Vector2 mouse = Raylib.GetMousePosition();
            bool canInteract = enabled && !InputBlocked && IsPointInActiveClip(mouse);

            if (IsFlatOled)
            {
                bool hoveredFlat = canInteract && mouse.X >= x && mouse.X <= x + width && mouse.Y >= y && mouse.Y <= y + height;
                if (hoveredFlat && !active)
                    Raylib.DrawRectangle(x, y + 1, width, height - 2, BgButtonHover);
                if (active)
                {
                    Raylib.DrawRectangle(x, y, width, height, BgDark);
                    Raylib.DrawLine(x, y + height - 2, x + width - 1, y + height - 2, NeonCyan);
                    Raylib.DrawLine(x, y + height - 1, x + width - 1, y + height - 1, NeonCyan);
                }

                string dispFlat = TruncateText(label, Math.Max(8, width - 12), fontSize);
                int twFlat = MeasureText(dispFlat, fontSize);
                int thFlat = GetScaledFontSize(fontSize);
                Color tcFlat = active ? TextWhite : (hoveredFlat ? new Color(210, 210, 210, 255) : TextMuted);
                DrawText(dispFlat, x + (width - twFlat) / 2, y + (height - thFlat) / 2, fontSize, tcFlat);
                return canInteract && hoveredFlat && Raylib.IsMouseButtonPressed(MouseButton.Left);
            }

            int ty = active ? y : y + 2;
            int th = active ? height : Math.Max(14, height - 2);
            bool hovered = canInteract && mouse.X >= x && mouse.X <= x + width && mouse.Y >= ty && mouse.Y <= ty + th;

            Color bg = active ? BgDark : (hovered ? BgPanel : BgRecessed);
            Raylib.DrawRectangle(x, ty, width, th + (active ? 1 : 0), bg);

            int rx = x + width - 1;
            int by = ty + th - 1;
            Color topHi = active ? BevelLight : new Color(BevelLight.R, BevelLight.G, BevelLight.B, (byte)155);
            Raylib.DrawLine(x, ty, rx, ty, topHi);
            Raylib.DrawLine(x, ty, x, by, topHi);
            Raylib.DrawLine(rx, ty, rx, by, BevelDark);
            if (!active)
            {
                Raylib.DrawLine(x, by, rx, by, BevelLight);
            }
            else
            {
                Raylib.DrawLine(x + 1, ty + th, rx - 1, ty + th, BgDark);
            }

            string disp = TruncateText(label, Math.Max(8, width - 12), fontSize);
            int tw = MeasureText(disp, fontSize);
            int textH = GetScaledFontSize(fontSize);
            Color tc = active ? NeonCyan : (hovered ? TextWhite : TextMuted);
            DrawText(disp, x + (width - tw) / 2, ty + (th - textH) / 2, fontSize, tc);

            return canInteract && hovered && Raylib.IsMouseButtonPressed(MouseButton.Left);
        }

        public static bool DrawVguiCheckbox(int x, int y, int width, int height, string label, bool value, bool enabled = true, int fontSize = 10)
        {
            Vector2 mouse = Raylib.GetMousePosition();
            bool canInteract = enabled && !InputBlocked && IsPointInActiveClip(mouse);
            bool hovered = canInteract && mouse.X >= x && mouse.X <= x + width && mouse.Y >= y && mouse.Y <= y + height;

            int boxSz = 14;
            int bx = x;
            int by = y + (height - boxSz) / 2;

            DrawVguiInset(bx, by, boxSz, boxSz, BgDeepWell);
            if (hovered || (IsFlatOled && value))
            {
                Raylib.DrawRectangleLines(bx, by, boxSz, boxSz, NeonCyan);
            }

            if (value)
            {
                Color chk = enabled ? NeonCyan : TextDim;
                if (IsFlatOled)
                {
                    Raylib.DrawRectangle(bx + 3, by + 3, boxSz - 6, boxSz - 6, chk);
                }
                else
                {
                    Raylib.DrawLineEx(new Vector2(bx + 3, by + 7), new Vector2(bx + 6, by + 10), 2.0f, chk);
                    Raylib.DrawLineEx(new Vector2(bx + 6, by + 10), new Vector2(bx + 11, by + 4), 2.0f, chk);
                }
            }

            if (!string.IsNullOrEmpty(label))
            {
                int lx = bx + boxSz + 8;
                int maxLW = Math.Max(12, width - boxSz - 10);
                string disp = TruncateText(label, maxLW, fontSize);
                int th = GetScaledFontSize(fontSize);
                Color tc = !enabled ? TextDim : (hovered ? TextWhite : (IsFlatOled ? new Color(216, 216, 216, 255) : TextWhite));
                DrawText(disp, lx, y + (height - th) / 2, fontSize, tc);
            }

            return canInteract && hovered && Raylib.IsMouseButtonPressed(MouseButton.Left);
        }

        public static float DrawVguiTickSlider(int x, int y, int width, int height, float val, float min, float max,
            string valueText, ref bool dragging, out bool released, float step = 0f, int valueBoxW = 58)
        {
            released = false;
            Vector2 mouse = Raylib.GetMousePosition();
            bool canInteract = !InputBlocked && IsPointInActiveClip(mouse);

            int valW = Math.Clamp(valueBoxW, 40, Math.Max(40, width / 2));
            int gap = 8;
            int trackX = x + 4;
            int trackW = Math.Max(44, width - valW - gap - 8);
            int trackH = IsFlatOled ? 2 : 4;
            int trackY = y + (height - trackH) / 2 - (IsFlatOled ? 0 : 2);

            bool hoverTrack = canInteract && mouse.X >= trackX - 6 && mouse.X <= trackX + trackW + 6 && mouse.Y >= y && mouse.Y <= y + height;
            if (hoverTrack && Raylib.IsMouseButtonPressed(MouseButton.Left))
                dragging = true;

            float newVal = val;
            if (dragging)
            {
                if (Raylib.IsMouseButtonDown(MouseButton.Left))
                {
                    float t = Math.Clamp((mouse.X - trackX) / (float)Math.Max(1, trackW), 0f, 1f);
                    float raw = min + t * (max - min);
                    if (step > 0.0001f)
                        raw = MathF.Round(raw / step) * step;
                    newVal = Math.Clamp(raw, min, max);
                }
                else
                {
                    dragging = false;
                    released = true;
                }
            }

            float ratio = (max > min) ? Math.Clamp((newVal - min) / (max - min), 0f, 1f) : 0f;

            if (IsFlatOled)
            {
                Raylib.DrawRectangle(trackX, trackY, trackW, 2, new Color(46, 46, 46, 255));
                int fillW = Math.Clamp((int)MathF.Round(trackW * ratio), 0, trackW);
                if (fillW > 0) Raylib.DrawRectangle(trackX, trackY, fillW, 2, NeonCyan);

                int thumbW = 6;
                int thumbH = 14;
                int tx = Math.Clamp(trackX + fillW - thumbW / 2, trackX - 2, trackX + trackW - thumbW + 2);
                int ty = trackY + 1 - thumbH / 2;
                Raylib.DrawRectangle(tx, ty, thumbW, thumbH, dragging || hoverTrack ? NeonCyan : new Color(210, 210, 210, 255));
            }
            else
            {
                DrawVguiInset(trackX, trackY, trackW, trackH, BgDeepWell);

                int tickCount = Math.Clamp(trackW / 16, 5, 13);
                int tickY = trackY + trackH + 3;
                for (int i = 0; i <= tickCount; i++)
                {
                    int txPos = trackX + (int)MathF.Round((float)i / tickCount * (trackW - 1));
                    Raylib.DrawLine(txPos, tickY, txPos, tickY + 3, BevelDark);
                    if (txPos + 1 < trackX + trackW)
                        Raylib.DrawLine(txPos + 1, tickY, txPos + 1, tickY + 3, new Color(BevelLight.R, BevelLight.G, BevelLight.B, (byte)110));
                }

                int thumbW = 10;
                int thumbH = 16;
                int tx = Math.Clamp(trackX + (int)MathF.Round(trackW * ratio) - thumbW / 2, trackX - 2, trackX + trackW - thumbW + 2);
                int ty = trackY + trackH / 2 - thumbH / 2;

                DrawVguiOutset(tx, ty, thumbW, thumbH, dragging ? ButtonHoverOrActive() : (hoverTrack ? BgButtonHover : BgDark));
                if (dragging)
                    Raylib.DrawRectangle(tx + 4, ty + 3, 2, thumbH - 6, NeonCyan);
            }

            int vx = x + width - valW;
            DrawVguiNumericBox(vx, y + 2, valW, Math.Max(18, height - 4), valueText, dragging ? NeonCyan : TextWhite, 10);

            return newVal;
        }

        private static Color ButtonHoverOrActive() => BgButtonHover;

        public static int DrawVguiColorSwatches(int x, int y, int width, int height, int selectedIdx)
        {
            int count = OldSchoolGuideColors.Length;
            int gap = 4;
            int sw = Math.Max(16, (width - (count - 1) * gap) / count);
            int sh = Math.Clamp(height, 18, 26);
            int sy = y + (height - sh) / 2;

            Vector2 mouse = Raylib.GetMousePosition();
            bool canInteract = !InputBlocked && IsPointInActiveClip(mouse);
            int result = selectedIdx;

            for (int i = 0; i < count; i++)
            {
                int sx = x + i * (sw + gap);
                int wThis = (i == count - 1) ? (x + width - sx) : sw;
                bool active = i == selectedIdx;
                bool hovered = canInteract && mouse.X >= sx && mouse.X <= sx + wThis && mouse.Y >= sy && mouse.Y <= sy + sh;

                if (active)
                {
                    DrawVguiInset(sx, sy, wThis, sh, BgDeepWell);
                    Raylib.DrawRectangle(sx + 2, sy + 2, Math.Max(2, wThis - 4), Math.Max(2, sh - 4), OldSchoolGuideColors[i]);
                    Raylib.DrawRectangleLines(sx, sy, wThis, sh, NeonCyan);
                }
                else
                {
                    DrawVguiOutset(sx, sy, wThis, sh, BgDark);
                    Raylib.DrawRectangle(sx + 2, sy + 2, Math.Max(2, wThis - 4), Math.Max(2, sh - 4), OldSchoolGuideColors[i]);
                    if (hovered) Raylib.DrawRectangleLines(sx, sy, wThis, sh, TextWhite);
                }

                if (hovered && Raylib.IsMouseButtonPressed(MouseButton.Left))
                    result = i;
            }
            return result;
        }

        public static bool DrawVguiPaletteCard(int x, int y, int width, int height, int paletteIdx, bool selected)
        {
            var pal = Palettes[Math.Clamp(paletteIdx, 0, Palettes.Length - 1)];
            Vector2 mouse = Raylib.GetMousePosition();
            bool canInteract = !InputBlocked && IsPointInActiveClip(mouse);
            bool hovered = canInteract && mouse.X >= x && mouse.X <= x + width && mouse.Y >= y && mouse.Y <= y + height;

            if (selected)
                DrawVguiInset(x, y, width, height, BgButtonActive);
            else
                DrawVguiOutset(x, y, width, height, hovered ? BgButtonHover : BgDark);

            // Mini 3-chip preview (Chassis + Recessed + Accent)
            int chipY = y + 8;
            int chipH = 14;
            int chipW = Math.Max(14, (width - 24) / 3);
            Raylib.DrawRectangle(x + 8, chipY, chipW, chipH, pal.Chassis);
            Raylib.DrawRectangleLines(x + 8, chipY, chipW, chipH, pal.BevelLight);
            Raylib.DrawRectangle(x + 8 + chipW + 4, chipY, chipW, chipH, pal.DeepWell);
            Raylib.DrawRectangleLines(x + 8 + chipW + 4, chipY, chipW, chipH, pal.BevelLight);
            Raylib.DrawRectangle(x + 8 + (chipW + 4) * 2, chipY, Math.Max(10, width - 16 - (chipW + 4) * 2), chipH, pal.Accent);

            string name = Loc.T(pal.NameEn, pal.NameRu);
            string desc = Loc.T(pal.DescEn, pal.DescRu);
            DrawText(TruncateText(name, width - 16, 11), x + 8, chipY + chipH + 8, 11, selected ? NeonCyan : TextWhite);
            DrawText(TruncateText(desc, width - 16, 8), x + 8, chipY + chipH + 8 + GetScaledFontSize(11) + 4, 8, TextMuted);

            if (selected)
                Raylib.DrawRectangleLines(x, y, width, height, NeonCyan);

            return canInteract && hovered && Raylib.IsMouseButtonPressed(MouseButton.Left);
        }

        // -- LEGACY COMPATIBILITY WRAPPERS ------------------------------------------
        public static void DrawObsidianCornerReticles(int x, int y, int width, int height, int offset = 8, int tickLen = 14, Color? color = null) { }

        public static void DrawBackdropBlur(int x, int y, int width, int height, int blurRadius = 8)
        {
            if (IsFlatOled) return; // Zero drop shadows in pure OLED minimal mode
            Raylib.DrawRectangle(x + 4, y + 4, width, height, new Color((byte)0, (byte)0, (byte)0, (byte)95));
        }

        public static void DrawTechnicalBox(int x, int y, int width, int height, string? title = null, Color? borderColor = null, Color? bgColor = null, bool drawReticles = true, Color? titleColor = null)
        {
            Color bg = bgColor ?? BgPanel;
            if (IsFlatOled)
            {
                Raylib.DrawRectangle(x, y, width, height, BgDark);
                Raylib.DrawRectangleLines(x, y, width, height, Border);
            }
            else
            {
                bool isDarkSurface = bg.R < 34 && bg.G < 38 && bg.B < 38;
                if (isDarkSurface)
                    DrawVguiInset(x, y, width, height, bg);
                else
                    DrawVguiOutset(x, y, width, height, bg);
            }

            if (!string.IsNullOrEmpty(title) && width > 48)
            {
                string cleanTitle = title.Trim('[', ']', ' ', '*');
                int maxTitleW = Math.Max(20, width - 20);
                string t = TruncateText(cleanTitle, maxTitleW, 9);
                int titleH = GetScaledFontSize(9);
                int headH = Math.Min(height - 2, Math.Max(18, titleH + 6));

                Raylib.DrawRectangle(x + 1, y + 1, Math.Max(0, width - 2), headH, BgPanelHeader);
                Raylib.DrawLine(x + 1, y + headH, x + width - 2, y + headH, IsFlatOled ? Border : BevelDark);

                Color tc = IsFlatOled ? TextMuted : (titleColor ?? NeonCyan);
                DrawText(t, x + 8, y + (headH - titleH) / 2, 9, tc);
            }
        }

        public static void DrawTuiFrame(int x, int y, int width, int height, string? title, Color borderColor, int charFontSize = 12, bool doubleLine = false)
            => DrawTechnicalBox(x, y, width, height, title, borderColor);

        public static void DrawTerminalFrame(int x, int y, int width, int height, string? title, Color accent, int charFontSize = 12)
            => DrawTechnicalBox(x, y, width, height, title, Border);

        public static void DrawGlassPanel(int x, int y, int width, int height, string? title = null)
            => DrawTechnicalBox(x, y, width, height, title, Border);

        public static void DrawPanel(int x, int y, int width, int height, string? title = null)
            => DrawTechnicalBox(x, y, width, height, title, Border);

        public static void DrawTerminalBadge(int x, int y, string label, Color color, int fontSize = 9)
            => DrawText(label, x, y, fontSize, color);

        public static void DrawCrtScanlines(int screenWidth, int screenHeight) { }

        // -- ADAPTIVE PUSH BUTTON (3D VGUI2 in Olive / Clean Flat 1px in OLED) ------
        public static bool DrawButton(int x, int y, int width, int height, string text,
            bool active = false, int fontSize = 11, bool enabled = true)
        {
            Vector2 mouse = Raylib.GetMousePosition();
            bool canInteract = enabled && !InputBlocked && IsPointInActiveClip(mouse);
            bool hovered = canInteract && mouse.X >= x && mouse.X <= x + width && mouse.Y >= y && mouse.Y <= y + height;
            bool pressing = hovered && Raylib.IsMouseButtonDown(MouseButton.Left);
            bool sunken = active || pressing;

            Color textCol;
            int shift;
            if (IsFlatOled)
            {
                Color bg = !enabled ? BgDark : (active ? BgButtonActive : (hovered ? BgButtonHover : BgDark));
                Color bdr = !enabled ? new Color(24, 24, 24, 255) : (active ? NeonCyan : (hovered ? BorderHighlight : Border));
                Raylib.DrawRectangle(x, y, width, height, bg);
                Raylib.DrawRectangleLines(x, y, width, height, bdr);
                textCol = !enabled ? TextDim : (active ? NeonCyan : (hovered ? TextWhite : new Color(196, 196, 196, 255)));
                shift = 0;
            }
            else
            {
                if (sunken)
                    DrawVguiInset(x, y, width, height, BgButtonActive);
                else
                    DrawVguiOutset(x, y, width, height, hovered ? BgButtonHover : (enabled ? BgButtonIdle : BgRecessed));
                textCol = !enabled ? TextDim : (active ? NeonCyan : TextWhite);
                shift = sunken ? 1 : 0;
            }

            int maxLabelW = Math.Max(8, width - 10);
            string displayLabel = TruncateText(text, maxLabelW, fontSize);
            int textWidth  = MeasureText(displayLabel, fontSize);
            int textHeight = GetScaledFontSize(fontSize);
            DrawText(displayLabel, x + (width - textWidth) / 2 + shift, y + (height - textHeight) / 2 + shift, fontSize, textCol);

            return canInteract && hovered && Raylib.IsMouseButtonPressed(MouseButton.Left);
        }

        // -- ADAPTIVE ICON BUTTON ---------------------------------------------------
        public static bool DrawIconButton(int x, int y, int width, int height,
            Action<int, int, int, Color> drawIcon, string? text, bool active = false, int fontSize = 11)
        {
            Vector2 mouse = Raylib.GetMousePosition();
            bool canInteract = !InputBlocked && IsPointInActiveClip(mouse);
            bool hovered = canInteract && mouse.X >= x && mouse.X <= x + width && mouse.Y >= y && mouse.Y <= y + height;
            bool pressing = hovered && Raylib.IsMouseButtonDown(MouseButton.Left);
            bool sunken = active || pressing;

            Color iconCol;
            int shift;
            if (IsFlatOled)
            {
                Raylib.DrawRectangle(x, y, width, height, active ? BgButtonActive : (hovered ? BgButtonHover : BgDark));
                Raylib.DrawRectangleLines(x, y, width, height, active ? NeonCyan : (hovered ? BorderHighlight : Border));
                iconCol = active ? NeonCyan : (hovered ? TextWhite : TextMuted);
                shift = 0;
            }
            else
            {
                if (sunken)
                    DrawVguiInset(x, y, width, height, BgButtonActive);
                else
                    DrawVguiOutset(x, y, width, height, hovered ? BgButtonHover : BgButtonIdle);
                iconCol = active ? NeonCyan : (hovered ? TextWhite : TextMuted);
                shift = sunken ? 1 : 0;
            }

            float scale = Math.Clamp(AppConfig.Instance.UiScale, 0.8f, 1.6f);
            int iconSize = (int)(14 * scale);

            if (string.IsNullOrEmpty(text))
            {
                drawIcon(x + width / 2 + shift, y + height / 2 + shift, iconSize, iconCol);
            }
            else
            {
                int gap = (int)(6 * scale);
                int maxLabelW = Math.Max(8, width - iconSize - gap - 8);
                string displayLabel = TruncateText(text, maxLabelW, fontSize);
                int textW = MeasureText(displayLabel, fontSize);
                int totalW = iconSize + gap + textW;
                int startX = x + (width - totalW) / 2 + shift;
                drawIcon(startX + iconSize / 2, y + height / 2 + shift, iconSize, iconCol);
                int textHeight = GetScaledFontSize(fontSize);
                DrawText(displayLabel, startX + iconSize + gap, y + (height - textHeight) / 2 + shift, fontSize, iconCol);
            }

            return canInteract && hovered && Raylib.IsMouseButtonPressed(MouseButton.Left);
        }

        // -- VGUI2 TOGGLE (Clean Checkbox-Backed Toggle Switch) ---------------------
        public static bool DrawToggleSwitch(int x, int y, int width, int height, bool value, bool enabled = true)
        {
            string lbl = value ? Loc.T("ON", "ВКЛ") : Loc.T("OFF", "ВЫКЛ");
            return DrawVguiCheckbox(x + Math.Max(0, width - 66), y, Math.Min(66, width), height, lbl, value, enabled, 10);
        }

        // -- VGUI2 SEGMENTED BUTTON STRIP -------------------------------------------
        public static int DrawSegmentedControl(int x, int y, int width, int height, string[] labels, int selectedIndex, int fontSize = 10)
        {
            if (labels == null || labels.Length == 0) return selectedIndex;
            int count = labels.Length;
            int gap = 3;
            int segW = (width - (count - 1) * gap) / count;
            int result = selectedIndex;

            for (int i = 0; i < count; i++)
            {
                int sx = x + i * (segW + gap);
                int sw = (i == count - 1) ? (x + width - sx) : segW;
                if (DrawButton(sx, y, sw, height, labels[i], i == selectedIndex, fontSize))
                    result = i;
            }
            return result;
        }

        // -- VGUI2 SLIDER WRAPPER ---------------------------------------------------
        public static float DrawSlider(int x, int y, int width, int height, float val, float min, float max,
            string valueText, ref bool dragging, out bool released, float step = 0f, int valueBoxW = 58)
            => DrawVguiTickSlider(x, y, width, height, val, min, max, valueText, ref dragging, out released, step, valueBoxW);

        // -- VGUI2 COMPACT STEPPER ([-] [VALUE] [+]) --------------------------------
        public static bool DrawStepper(int x, int y, int width, int height, string valueText, out int delta, int fontSize = 10)
        {
            delta = 0;
            int btnW = Math.Clamp(height, 24, 30);
            int valW = Math.Max(36, width - btnW * 2 - 4);
            bool clicked = false;

            if (DrawButton(x, y, btnW, height, "-", false, fontSize)) { delta = -1; clicked = true; }
            DrawVguiNumericBox(x + btnW + 2, y, valW, height, valueText, TextWhite, fontSize);
            if (DrawButton(x + btnW + valW + 4, y, btnW, height, "+", false, fontSize)) { delta = 1; clicked = true; }

            return clicked;
        }

        // -- SHARED UNIFIED WORKSPACE CHROME METRICS --------------------------------
        public static void GetChromeMetrics(out int titleBarH, out int tabBarH, out int topChromeH, out int bottomBarH)
        {
            float s = Math.Clamp(AppConfig.Instance.UiScale, 0.85f, 1.30f);
            titleBarH = (int)(32 * s);
            tabBarH = (int)(28 * s);
            topChromeH = titleBarH + tabBarH;
            bottomBarH = (int)(24 * s);
        }

        // -- CUSTOM FRAMELESS WINDOW CONTROL ICONS ----------------------------------
        public static void DrawWinMinIcon(int cx, int cy, int size, Color color)
        {
            int hw = Math.Max(4, size / 3);
            Raylib.DrawLine(cx - hw, cy + 2, cx + hw, cy + 2, color);
        }

        public static void DrawWinMaxIcon(int cx, int cy, int size, Color color, bool isMaximized)
        {
            int hw = Math.Max(4, size / 3);
            if (!isMaximized)
            {
                Raylib.DrawRectangleLines(cx - hw, cy - hw, hw * 2 + 1, hw * 2 + 1, color);
                Raylib.DrawLine(cx - hw, cy - hw + 1, cx + hw, cy - hw + 1, color);
            }
            else
            {
                int s = Math.Max(3, hw - 1);
                Raylib.DrawRectangleLines(cx - s + 2, cy - s - 1, s * 2, s * 2, color);
                Raylib.DrawRectangle(cx - s - 1, cy - s + 2, s * 2, s * 2, BgPanelHeader);
                Raylib.DrawRectangleLines(cx - s - 1, cy - s + 2, s * 2, s * 2, color);
            }
        }

        public static void DrawWinCloseIcon(int cx, int cy, int size, Color color)
        {
            int hw = Math.Max(4, size / 3);
            Raylib.DrawLineEx(new Vector2(cx - hw, cy - hw), new Vector2(cx + hw, cy + hw), 1.4f, color);
            Raylib.DrawLineEx(new Vector2(cx + hw, cy - hw), new Vector2(cx - hw, cy + hw), 1.4f, color);
        }

        // -- TOOLTIP -----------------------------------------------------------------
        public static void DrawTooltip(int mouseX, int mouseY, string title, string description, string proBenchmark)
        {
            float scale   = Math.Clamp(AppConfig.Instance.UiScale, 0.8f, 1.6f);
            int screenW   = Raylib.GetScreenWidth();
            int screenH   = Raylib.GetScreenHeight();
            int tooltipW  = Math.Min((int)(350 * scale), screenW - 24);
            int padX      = 12;
            int topPad    = Math.Max(22, GetScaledFontSize(9) + 12);
            int descH     = MeasureWrappedTextHeight(description, tooltipW - padX * 2, 10, 3);
            int benchH    = string.IsNullOrWhiteSpace(proBenchmark) ? 0 : (GetScaledFontSize(10) + 10);
            int tooltipH  = Math.Max((int)(78 * scale), topPad + descH + benchH + 10);

            int tx = mouseX + 14;
            int ty = mouseY - tooltipH - 8;

            if (tx + tooltipW > screenW - 10) tx = mouseX - tooltipW - 14;
            tx = Math.Clamp(tx, 10, Math.Max(10, screenW - tooltipW - 10));
            if (ty < 70) ty = mouseY + 20;
            ty = Math.Clamp(ty, 10, Math.Max(10, screenH - tooltipH - 10));

            DrawBackdropBlur(tx, ty, tooltipW, tooltipH, 4);
            DrawTechnicalBox(tx, ty, tooltipW, tooltipH, title, BorderHighlight, BgPanel, false);
            DrawWrappedText(description, tx + padX, ty + topPad, tooltipW - padX * 2, 10, 3, TextWhite);
            if (!string.IsNullOrWhiteSpace(proBenchmark))
            {
                string prefix = Loc.T("TARGET:", "ОРИЕНТИР:");
                DrawText($"{prefix} {proBenchmark}", tx + padX, ty + tooltipH - GetScaledFontSize(10) - 6, 10, NeonGold);
            }
        }

        // -- VECTOR ICONS (Technical Wireframe Style) -------------------------------
        public static void DrawMetronomeIcon(int cx, int cy, int size, Color color, bool active)
        {
            float s = size / 20.0f;
            Vector2 topL = new(cx - 3.0f * s, cy - 7.0f * s), topR = new(cx + 3.0f * s, cy - 7.0f * s);
            Vector2 botL = new(cx - 7.0f * s, cy + 7.0f * s), botR = new(cx + 7.0f * s, cy + 7.0f * s);
            Raylib.DrawLineV(topL, topR, color); Raylib.DrawLineV(topR, botR, color);
            Raylib.DrawLineV(botR, botL, color); Raylib.DrawLineV(botL, topL, color);
            Raylib.DrawLine(cx - (int)(8 * s), cy + (int)(8 * s), cx + (int)(8 * s), cy + (int)(8 * s), color);
            float rad = (active ? MathF.Sin((float)Raylib.GetTime() * 8.0f) * 24.0f : -14.0f) * (MathF.PI / 180.0f);
            float nl  = 13.0f * s;
            Vector2 pivot = new(cx, cy + 5.0f * s), tip = new(pivot.X + MathF.Sin(rad) * nl, pivot.Y - MathF.Cos(rad) * nl);
            Raylib.DrawLineV(pivot, tip, color);
            Vector2 bead = new(pivot.X + MathF.Sin(rad) * (nl * 0.65f), pivot.Y - MathF.Cos(rad) * (nl * 0.65f));
            Raylib.DrawCircleV(bead, 1.8f * s, color);
        }

        public static void DrawSpeakerIcon(int cx, int cy, int size, Color color, bool muted, float volume = 1.0f)
        {
            float s = size / 24.0f, ox = cx - 12.0f * s, oy = cy - 12.0f * s, sw = MathF.Max(1.4f, 1.5f * s);
            if (muted)
            {
                Raylib.DrawLineEx(new Vector2(ox + 4f * s, oy + 4f * s), new Vector2(ox + 20f * s, oy + 20f * s), sw + 0.2f, NeonRed);
                Raylib.DrawLineEx(new Vector2(ox + 10.6f * s, oy + 5f * s), new Vector2(ox + 13f * s, oy + 3f * s), sw, color);
                Raylib.DrawLineEx(new Vector2(ox + 13f * s, oy + 3f * s), new Vector2(ox + 13f * s, oy + 8f * s), sw, color);
                Raylib.DrawLineEx(new Vector2(ox + 7f * s, oy + 16f * s), new Vector2(ox + 5f * s, oy + 16f * s), sw, color);
                Raylib.DrawLineEx(new Vector2(ox + 5f * s, oy + 16f * s), new Vector2(ox + 3f * s, oy + 14f * s), sw, color);
                Raylib.DrawLineEx(new Vector2(ox + 3f * s, oy + 14f * s), new Vector2(ox + 3f * s, oy + 10f * s), sw, color);
                Raylib.DrawLineEx(new Vector2(ox + 13f * s, oy + 18f * s), new Vector2(ox + 13f * s, oy + 21f * s), sw, color);
                Raylib.DrawLineEx(new Vector2(ox + 13f * s, oy + 21f * s), new Vector2(ox + 10f * s, oy + 18.5f * s), sw, color);
            }
            else
            {
                Vector2 b1 = new(ox + 3.5f * s, oy + 9.5f * s), b2 = new(ox + 7f * s, oy + 8f * s);
                Vector2 b3 = new(ox + 13f * s, oy + 3f * s),   b4 = new(ox + 13f * s, oy + 21f * s);
                Vector2 b5 = new(ox + 7f * s, oy + 16f * s),   b6 = new(ox + 3.5f * s, oy + 14.5f * s);
                Raylib.DrawLineEx(b3, b4, sw, color); Raylib.DrawLineEx(b4, b5, sw, color);
                Raylib.DrawLineEx(b5, b6, sw, color); Raylib.DrawLineEx(b6, b1, sw, color);
                Raylib.DrawLineEx(b1, b2, sw, color); Raylib.DrawLineEx(b2, b3, sw, color);
                Vector2 wc = new(ox + 11.5f * s, oy + 12f * s);
                Raylib.DrawCircleSectorLines(wc, 5f * s, -38f, 38f, 10, color);
                if (volume > 0.4f) Raylib.DrawCircleSectorLines(wc, 8.5f * s, -45f, 45f, 12, color);
            }
        }

        public static void DrawProfileIcon(int cx, int cy, int size, Color color)
        {
            float s = size / 20.0f;
            Raylib.DrawCircleLines(cx, (int)(cy - 3.8f * s), 4.0f * s, color);
            Raylib.DrawCircleSectorLines(new Vector2(cx, cy + 7.8f * s), 7.5f * s, 200f, 340f, 14, color);
            bool isLinked = UserProfile.Instance.Cybershoke.IsLinked;
            Raylib.DrawRectangle(cx + (int)(5.5f * s), cy + (int)(4.5f * s), (int)(3.5f * s), (int)(3.5f * s), isLinked ? NeonGreen : NeonOrange);
        }

        public static void DrawGearSettingsIcon(int cx, int cy, int size, Color color)
        {
            float s = size / 22.0f;
            Vector2 center = new(cx, cy);
            Raylib.DrawCircleLines(cx, cy, 3.8f * s, color);
            Raylib.DrawCircleLines(cx, cy, 7.2f * s, color);
            for (int i = 0; i < 6; i++)
            {
                float angle = i * (MathF.PI / 3.0f), cos = MathF.Cos(angle), sin = MathF.Sin(angle);
                Vector2 p1 = new(cx + cos * 6.5f * s - sin * 1.8f * s, cy + sin * 6.5f * s + cos * 1.8f * s);
                Vector2 p2 = new(cx + cos * 9.5f * s - sin * 1.4f * s, cy + sin * 9.5f * s + cos * 1.4f * s);
                Vector2 p3 = new(cx + cos * 9.5f * s + sin * 1.4f * s, cy + sin * 9.5f * s - cos * 1.4f * s);
                Vector2 p4 = new(cx + cos * 6.5f * s + sin * 1.8f * s, cy + sin * 6.5f * s - cos * 1.8f * s);
                Raylib.DrawLineV(p1, p2, color);
                Raylib.DrawLineV(p2, p3, color);
                Raylib.DrawLineV(p3, p4, color);
            }
        }
    }
}
