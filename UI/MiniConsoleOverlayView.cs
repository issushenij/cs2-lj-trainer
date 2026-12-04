using System;
using System.Collections.Generic;
using System.Numerics;
using Raylib_cs;
using LJTrainer.Core;

namespace LJTrainer.UI
{
    public static class MiniConsoleOverlayView
    {
        private static int _selectedJumpOffset = 0;
        public static int SelectedJumpOffset => _selectedJumpOffset;

        // Live overlay feed: shows ALL jumps (yours + spectated players) without polluting UserProfile!
        private static readonly List<CS2ConsoleEvent> _liveOverlayFeed = new();

        private static List<CS2ConsoleEvent> GetActiveOverlayFeed()
        {
            return _liveOverlayFeed.Count > 0 ? _liveOverlayFeed : UserProfile.Instance.Cybershoke.RecentJumps;
        }

        public static void StepSelectedJump(int delta)
        {
            int count = GetActiveOverlayFeed().Count;
            if (count <= 0) { _selectedJumpOffset = 0; return; }
            _selectedJumpOffset = Math.Clamp(_selectedJumpOffset + delta, 0, count - 1);
        }

        public struct MiniTrajPoint
        {
            public Vector2 Pos;
            public float Z;
            public int StrafeIndex;
            public float Speed;
            public float Sync;
            public float YawDeg;
            public bool IsOverlap;
            public bool IsBadAngle;
            public bool IsDeadAir;
        }

        private struct RawTick
        {
            public float T;
            public float X;
            public float Y;
            public float Z;
            public float Speed;
            public float YawDeg;
            public int StrafeIndex;
            public float Sync;
            public bool IsOverlap;
            public bool IsBadAngle;
            public bool IsDeadAir;
        }

        private readonly struct OverlayPalette
        {
            public readonly Color Ink;      // 100% max-contrast text & digits (Pure White in Dark, Pure Black in Light)
            public readonly Color AxisDot;  // Subtle centerline reference only
            public readonly Color Error;    // Used only for optional width-guide overshoot warning

            public static OverlayPalette Get(bool light)
            {
                if (light)
                {
                    return new OverlayPalette(
                        ink:     new Color((byte)10,  (byte)12,  (byte)14,  (byte)255),
                        axisDot: new Color((byte)10,  (byte)12,  (byte)14,  (byte)75),
                        error:   new Color((byte)210, (byte)18,  (byte)18,  (byte)255));
                }

                return new OverlayPalette(
                    ink:     new Color((byte)255, (byte)255, (byte)255, (byte)255),
                    axisDot: new Color((byte)255, (byte)255, (byte)255, (byte)75),
                    error:   new Color((byte)255, (byte)64,  (byte)64,  (byte)255));
            }

            private OverlayPalette(Color ink, Color axisDot, Color error)
            {
                Ink = ink;
                AxisDot = axisDot;
                Error = error;
            }
        }

        public static void OnNewJumpCaptured(CS2ConsoleEvent evt)
        {
            if (!evt.IsJumpStat || evt.Distance < 140f) return;
            _liveOverlayFeed.Insert(0, evt);
            if (_liveOverlayFeed.Count > 100) _liveOverlayFeed.RemoveAt(_liveOverlayFeed.Count - 1);
            _selectedJumpOffset = 0;
        }

        private static bool DrawCompactButton(int x, int y, int w, int h, string text, Color idleColor, Color hoverColor, int fontSize)
        {
            Vector2 mouse = Raylib.GetMousePosition();
            bool hovered = mouse.X >= x && mouse.X <= x + w && mouse.Y >= y && mouse.Y <= y + h;
            Color drawCol = hovered ? hoverColor : idleColor;

            int tw = Theme.MeasureOverlayText(text, fontSize);
            Theme.DrawOverlayText(text, x + (w - tw) / 2, y + (h - fontSize) / 2, fontSize, drawCol);
            if (hovered)
            {
                Raylib.DrawRectangle(x + 1, y + h - 1, Math.Max(4, w - 2), 1, drawCol);
            }

            return hovered && Raylib.IsMouseButtonPressed(MouseButton.Left);
        }

        public static void Draw(int screenWidth, int screenHeight)
        {
            var cfg = AppConfig.Instance;
            float scale = Math.Clamp(cfg.MiniOverlayScale, 0.65f, 1.60f);
            var pal = OverlayPalette.Get(cfg.OverlayLightTheme);

            // Crisp readable font sizes with CS 1.6 KZ ultra-tight 2px spacing
            int hudHead  = Math.Clamp((int)MathF.Round(12 * scale), 10, 18);
            int hudRow   = Math.Clamp((int)MathF.Round(15 * scale), 12, 22);
            int hudSmall = Math.Clamp((int)MathF.Round(15 * scale), 12, 22);
            int hudBig   = Math.Clamp((int)MathF.Round(20 * scale), 15, 30);

            // Always 100% transparent overlay background
            Raylib.ClearBackground(new Color((byte)0, (byte)0, (byte)0, (byte)0));

            ShaderFxManager.BeginOverlayBlend();

            var recentJumps = GetActiveOverlayFeed();
            int totalJumps = recentJumps.Count;
            CS2ConsoleEvent? activeJump = null;
            if (totalJumps > 0)
            {
                _selectedJumpOffset = Math.Clamp(_selectedJumpOffset, 0, totalJumps - 1);
                activeJump = recentJumps[_selectedJumpOffset];
            }

            int strafeCount = activeJump != null
                ? Math.Clamp(Math.Max(activeJump.Strafes, activeJump.StrafeBreakdown?.Count ?? 0), 1, 16)
                : 0;
            bool[] strafeDirs = activeJump != null
                ? CS2ConsoleWatcher.ResolveStrafeDirections(activeJump, strafeCount)
                : Array.Empty<bool>();

            // Calibrated Long Jump fault analysis (strictly LJ only, toggleable in Settings)
            LongJumpFaultReport ljFaults = (cfg.OverlayLjFaultHighlight && activeJump != null)
                ? LongJumpAnalyzer.Analyze(activeJump, strafeCount)
                : LongJumpFaultReport.Empty;

            // Minimal edge margins (2px!)
            int pad = 2;
            int row1H = hudBig + 1;
            bool anyHeaderBtnClicked = false;

            // =========================================================================
            // ROW 1: [DISTANCE STR SYNC PRE] ..................... [< 1/N >] [DK/LT] [X]
            // =========================================================================
            ShaderFxManager.BeginOverlayAlphaMode();

            int curRightX = screenWidth - pad;
            int btnGap = 2;
            int btnSmallW = Math.Max(12, (int)(14 * scale));

            // [X] Close overlay
            int closeW = Math.Max(14, (int)(16 * scale));
            curRightX -= closeW;
            if (DrawCompactButton(curRightX, pad, closeW, row1H, "X", pal.Ink, pal.Ink, hudSmall))
            {
                anyHeaderBtnClicked = true;
                WindowOverlayManager.SetMiniOverlay(false);
            }
            curRightX -= btnGap;

            // [DK / LT] Theme switch
            string themeLabel = cfg.OverlayLightTheme ? "LT" : "DK";
            int themeW = Math.Max(Theme.MeasureOverlayText(themeLabel, hudHead) + 4, (int)(18 * scale));
            curRightX -= themeW;
            if (DrawCompactButton(curRightX, pad, themeW, row1H, themeLabel, pal.Ink, pal.Ink, hudHead))
            {
                anyHeaderBtnClicked = true;
                cfg.OverlayLightTheme = !cfg.OverlayLightTheme;
                AppConfig.Save();
            }
            curRightX -= btnGap;

            // [< 1/N >] Jump navigation (only when >1 jump recorded)
            if (totalJumps > 1)
            {
                int nextBtnX = curRightX - btnSmallW;
                if (DrawCompactButton(nextBtnX, pad, btnSmallW, row1H, ">", pal.Ink, pal.Ink, hudSmall))
                {
                    anyHeaderBtnClicked = true;
                    if (_selectedJumpOffset > 0) _selectedJumpOffset--;
                }

                string navLabel = $"{_selectedJumpOffset + 1}/{totalJumps}";
                int nlW = Theme.MeasureOverlayText(navLabel, hudHead);
                int nlBoxW = nlW + 2;
                int nlBoxX = nextBtnX - nlBoxW;
                Theme.DrawOverlayText(navLabel, nlBoxX + (nlBoxW - nlW) / 2, pad + (row1H - hudHead) / 2, hudHead, pal.Ink);

                int prevBtnX = nlBoxX - btnSmallW;
                if (DrawCompactButton(prevBtnX, pad, btnSmallW, row1H, "<", pal.Ink, pal.Ink, hudSmall))
                {
                    anyHeaderBtnClicked = true;
                    if (_selectedJumpOffset < totalJumps - 1) _selectedJumpOffset++;
                }
                curRightX = prevBtnX - btnGap;
            }

            // Left Row 1 headline (drag handle zone)
            int maxRow1W = Math.Max(40, curRightX - pad - 2);
            if (activeJump != null)
            {
                int hx = pad;
                int hGap = Math.Max(4, (int)(5 * scale));
                string distStr = $"{activeJump.Distance:F2}u";
                Theme.DrawOverlayText(distStr, hx, pad, hudBig, pal.Ink);
                hx += Theme.MeasureOverlayText(distStr, hudBig) + hGap;

                int subY = pad + (row1H - hudSmall) / 2;
                string midStr = $"{strafeCount}s {activeJump.Sync:F0}%";
                if (hx + Theme.MeasureOverlayText(midStr, hudSmall) < curRightX - 2)
                {
                    Theme.DrawOverlayText(midStr, hx, subY, hudSmall, pal.Ink);
                    hx += Theme.MeasureOverlayText(midStr, hudSmall) + hGap;
                }

                if (activeJump.PreSpeed > 0f)
                {
                    string preStr = $"PRE {activeJump.PreSpeed:F0}";
                    int preW = Theme.MeasureOverlayText(preStr, hudSmall);
                    if (hx + preW < curRightX - 2)
                    {
                        Theme.DrawOverlayText(preStr, hx, subY, hudSmall, ljFaults.PreRed ? pal.Error : pal.Ink);
                    }
                }
            }
            else
            {
                Theme.DrawOverlayText(Theme.TruncateOverlayText("CS2 -condebug", maxRow1W, hudSmall), pad, pad + 2, hudSmall, pal.Ink);
            }

            // =========================================================================
            // ROW 2: PROMINENT KEY METRICS (AP, EFF, MAX, H) — 2px below Row 1
            // =========================================================================
            int row2Y = pad + row1H + 2;
            int row2H = activeJump != null ? (hudSmall + 1) : 0;

            if (activeJump != null)
            {
                int mx = pad;
                int mGap = Math.Max(5, (int)(6 * scale));

                void DrawTopMetric(string text, bool isRed)
                {
                    int tw = Theme.MeasureOverlayText(text, hudSmall);
                    if (mx + tw > screenWidth - pad) return;
                    Theme.DrawOverlayText(text, mx, row2Y, hudSmall, isRed ? pal.Error : pal.Ink);
                    mx += tw + mGap;
                }

                if (activeJump.Airpath > 1.0f)
                    DrawTopMetric($"AP {activeJump.Airpath:F3}", ljFaults.ApRed);
                if (activeJump.AvgGainEff > 0f)
                    DrawTopMetric($"EFF {activeJump.AvgGainEff:F0}%", ljFaults.EffRed);
                if (activeJump.MaxSpeed > 0f)
                    DrawTopMetric($"MAX {activeJump.MaxSpeed:F0}", false);
                if (activeJump.Height > 0f)
                    DrawTopMetric($"H {activeJump.Height:F1}", ljFaults.HeightRed);
            }

            ShaderFxManager.EndOverlayAlphaMode();

            // Drag window smoothly by holding LMB on header (Rows 1-2, avoiding right buttons)
            Vector2 mouse = Raylib.GetMousePosition();
            int dragZoneH = pad + row1H + (row2H > 0 ? (2 + row2H) : 0);
            if (!anyHeaderBtnClicked && Raylib.IsMouseButtonPressed(MouseButton.Left) && mouse.Y >= 0 && mouse.Y <= dragZoneH)
            {
                bool inRow1Buttons = mouse.Y <= pad + row1H && mouse.X >= curRightX;
                if (!inRow1Buttons)
                {
                    WindowOverlayManager.StartWindowDrag();
                }
            }

            // =========================================================================
            // BODY: Optional Left Trajectory (Mode 0) + CS 1.6 KZ Ultra-Compact Table
            // =========================================================================
            bool showEmbeddedTraj = cfg.OverlayTrajectoryMode == 0;
            bool showEmbeddedGuide = cfg.OverlayGuideEnabled && !cfg.OverlayGuideDetached && cfg.OverlayGuideVisualMode != 2;
            bool showComplexNote = !string.IsNullOrEmpty(ljFaults.ComplexNote);
            int noteH = showComplexNote ? (hudHead + 2) : 0;
            int guideH = showEmbeddedGuide ? (int)(20 * scale) : 0;
            int guideGap = showEmbeddedGuide ? 2 : 0;

            int bodyY = dragZoneH + 2;
            int bodyH = Math.Max(40, screenHeight - bodyY - pad - noteH - guideH - guideGap);

            int leftW = showEmbeddedTraj ? (int)(74 * scale) : 0;
            int rightX = showEmbeddedTraj ? (pad + leftW + 2) : pad;
            int rightW = Math.Max(40, screenWidth - rightX - pad);

            int actualContentBottomY = bodyY + bodyH;
            if (activeJump != null)
            {
                int tableUsedH = DrawCompactStrafeTable(activeJump, strafeDirs, ljFaults, rightX, bodyY, rightW, bodyH, scale, hudRow, hudHead, pal);
                actualContentBottomY = bodyY + tableUsedH;
                if (showEmbeddedTraj)
                {
                    int trajH = Math.Clamp(tableUsedH, Math.Min(bodyH, 80), bodyH);
                    DrawCompactTrajectory(activeJump, strafeDirs, pad, bodyY, leftW, trajH, scale, hudRow, hudHead, pal);
                }

                // Only shown for rare hidden/complex root causes (e.g. missed landing crouch or clean-sync mouse turn)
                if (showComplexNote)
                {
                    int ny = Math.Min(screenHeight - pad - guideH - guideGap - hudHead, actualContentBottomY + 2);
                    ShaderFxManager.BeginOverlayAlphaMode();
                    Theme.DrawOverlayText(Theme.TruncateOverlayText(ljFaults.ComplexNote, screenWidth - pad * 2, hudHead), pad, ny, hudHead, pal.Error);
                    ShaderFxManager.EndOverlayAlphaMode();
                    actualContentBottomY = ny + hudHead;
                }
            }
            else
            {
                DrawCompactWaiting(pad, bodyY, screenWidth - pad * 2, bodyH, hudSmall, hudHead, pal);
            }

            // Optional embedded width guide bar tucked tightly directly under the table
            if (showEmbeddedGuide)
            {
                int guideY = Math.Min(screenHeight - pad - guideH, actualContentBottomY + 4);
                DrawLiveWidthSlider(pad, guideY, screenWidth - pad * 2, guideH, scale, hudHead, hudSmall, pal, cfg);
            }

            ShaderFxManager.EndOverlayBlend();
        }

        private static void DrawCompactWaiting(int x, int y, int w, int h, int hudSmall, int hudHead, OverlayPalette pal)
        {
            int midY = y + h / 2 - hudSmall;
            ShaderFxManager.BeginOverlayAlphaMode();
            string t1 = Loc.T("Waiting for CS2 jump", "Ожидание прыжка в CS2");
            Theme.DrawOverlayText(t1, x + (w - Theme.MeasureOverlayText(t1, hudSmall)) / 2, midY, hudSmall, pal.Ink);
            string t2 = Loc.T("Launch option: -condebug", "Параметр запуска: -condebug");
            Theme.DrawOverlayText(t2, x + (w - Theme.MeasureOverlayText(t2, hudHead)) / 2, midY + hudSmall + 4, hudHead, pal.Ink);
            ShaderFxManager.EndOverlayAlphaMode();
        }

        private static void DrawCompactTrajectory(CS2ConsoleEvent jmp, bool[] strafeDirs, int cx, int cy, int cw, int ch, float scale, int hudRow, int hudHead, OverlayPalette pal)
        {
            Theme.BeginClip(cx, cy, cw, ch);

            int originY = cy + ch - 6;
            int targetY = cy + 6;
            if (originY <= targetY + 14) originY = targetY + 14;

            var points = GenerateFlightPath(jmp, strafeDirs);

            float jumpDist = Math.Max(jmp.Distance, 50f);
            float pxPerUnitY = (originY - targetY) / jumpDist;

            float minX = 0f, maxX = 0f;
            foreach (var pt in points)
            {
                if (pt.Pos.X < minX) minX = pt.Pos.X;
                if (pt.Pos.X > maxX) maxX = pt.Pos.X;
            }
            float midX = (minX + maxX) * 0.5f;
            float spanX = MathF.Max(14f, maxX - minX);
            float usableW = MathF.Max(20f, cw - 20f * scale);
            float pxPerUnitX = Math.Clamp(usableW / spanX, 0.20f, 8.0f);
            float centerX = cx + cw * 0.5f;

            float MapX(float worldX) => Math.Clamp(centerX + (worldX - midX) * pxPerUnitX, cx + 3, cx + cw - 3);
            float MapY(float worldY) => Math.Clamp(originY - worldY * pxPerUnitY, targetY, originY);

            int axisX = (int)MapX(0f);
            for (int y = originY; y >= targetY; y -= 10)
            {
                Raylib.DrawRectangle(axisX, y, 1, 3, pal.AxisDot);
            }

            Raylib.DrawCircle(axisX, originY, 2.4f * scale, pal.Ink);

            if (points.Count >= 2)
            {
                float lineThick = Math.Clamp(2.2f * scale, 1.8f, 3.2f);
                for (int i = 0; i < points.Count - 1; i++)
                {
                    var p0 = points[i];
                    var p1 = points[i + 1];
                    Raylib.DrawLineEx(
                        new Vector2(MapX(p0.Pos.X), MapY(p0.Pos.Y)),
                        new Vector2(MapX(p1.Pos.X), MapY(p1.Pos.Y)),
                        lineThick, pal.Ink);
                }

                int curIdx = -1;
                int lastLabelY = int.MaxValue;
                int numFont = Math.Max(11, hudRow - 2);
                int minLabelGap = numFont + 1;

                ShaderFxManager.BeginOverlayAlphaMode();
                for (int i = 0; i < points.Count; i++)
                {
                    var pt = points[i];
                    if (pt.StrafeIndex != curIdx)
                    {
                        curIdx = pt.StrafeIndex;
                        int nx = (int)MapX(pt.Pos.X);
                        int ny = (int)MapY(pt.Pos.Y);

                        if (Math.Abs(ny - lastLabelY) < minLabelGap && curIdx > 0) continue;
                        lastLabelY = ny;

                        string numTag = $"{curIdx + 1}";
                        int tagW = Theme.MeasureOverlayText(numTag, numFont);
                        bool isRight = curIdx < strafeDirs.Length ? strafeDirs[curIdx] : (curIdx % 2 == 0);
                        int offsetX = isRight ? 5 : -(tagW + 5);

                        int tx = Math.Clamp(nx + offsetX, cx + 1, cx + cw - tagW - 1);
                        int ty = Math.Clamp(ny - numFont / 2, cy + 1, originY - numFont);
                        Theme.DrawOverlayText(numTag, tx, ty, numFont, pal.Ink);
                    }
                }
                ShaderFxManager.EndOverlayAlphaMode();
            }

            int landX = points.Count > 0 ? (int)MapX(points[^1].Pos.X) : axisX;
            int landY = points.Count > 0 ? (int)MapY(points[^1].Pos.Y) : targetY;
            Raylib.DrawCircle(landX, landY, 2.8f * scale, pal.Ink);

            if (Math.Abs(jmp.Deviation) > 0.05f)
            {
                ShaderFxManager.BeginOverlayAlphaMode();
                string devTag = $"{jmp.Deviation:+0.0;-0.0}u";
                int dw = Theme.MeasureOverlayText(devTag, hudHead);
                int dx = (landX + 5 + dw <= cx + cw - 1) ? (landX + 5) : Math.Max(cx + 1, landX - dw - 5);
                Theme.DrawOverlayText(devTag, dx, Math.Max(cy, landY - hudHead / 2), hudHead, pal.Ink);
                ShaderFxManager.EndOverlayAlphaMode();
            }

            Theme.EndClip();
        }

        private static int DrawCompactStrafeTable(
            CS2ConsoleEvent jmp, bool[] strafeDirs, LongJumpFaultReport ljFaults,
            int dx, int dy, int dw, int dh, float scale, int hudRow, int hudHead, OverlayPalette pal)
        {
            Theme.BeginClip(dx, dy, dw, dh);
            ShaderFxManager.BeginOverlayAlphaMode();

            var breakdown = jmp.StrafeBreakdown;
            int strafeCount = strafeDirs.Length;

            int availH = Math.Max(hudRow, dh - (hudHead + 2));
            int rowFont = hudRow;
            int rowH = rowFont + 2; // Literally 2px vertical spacing between rows (CS 1.6 KZ style)
            if (strafeCount * rowH > availH)
            {
                rowFont = Math.Clamp(availH / Math.Max(1, strafeCount) - 2, 10, hudRow);
                rowH = rowFont + 2;
            }

            // Prepare row strings & measure exact tight column widths (zero dashes, 2px between columns!)
            var cIdx  = new string[strafeCount];
            var cSync = new string[strafeCount];
            var cAir  = new string[strafeCount];
            var cWid  = new string[strafeCount];
            var cGain = new string[strafeCount];
            var cLoss = new string[strafeCount];
            var cErr  = new string[strafeCount];

            int wIdx  = Theme.MeasureOverlayText("#", hudHead);
            int wSync = Theme.MeasureOverlayText("SYNC", hudHead);
            int wAir  = Theme.MeasureOverlayText("AIR", hudHead);
            int wWid  = Theme.MeasureOverlayText("WID", hudHead);
            int wGain = Theme.MeasureOverlayText("GAIN", hudHead);
            int wLoss = Theme.MeasureOverlayText("LOSS", hudHead);
            int wErr  = 0;
            bool anyErr = false;

            for (int s = 0; s < strafeCount; s++)
            {
                int sNum = s + 1;
                string keyChar = strafeDirs[s] ? "D" : "A";
                float sSync  = jmp.Sync;
                float sAir   = 100f / strafeCount;
                float sWidth = jmp.AvgWidth;
                float sGain  = 0f;
                float sLoss  = 0f;
                float sOver  = 0f;
                float sBad   = 0f;
                float sDead  = 0f;

                if (breakdown != null && s < breakdown.Count)
                {
                    var d = breakdown[s];
                    sNum   = d.StrafeIndex >= 0 ? (d.StrafeIndex + 1) : (s + 1);
                    sSync  = d.Sync;
                    sAir   = d.AirtimePct > 0f ? d.AirtimePct : sAir;
                    sWidth = d.WidthDeg > 0f ? d.WidthDeg : jmp.AvgWidth;
                    sGain  = d.Gain;
                    sLoss  = d.Loss;
                    sOver  = d.Overlap;
                    sBad   = d.BadAngles;
                    sDead  = d.DeadAir;
                }

                cIdx[s]  = $"{sNum}{keyChar}";
                cSync[s] = $"{sSync:F0}%";
                cAir[s]  = $"{sAir:F0}%";
                cWid[s]  = sWidth > 0f ? $"{sWidth:F0}°" : "--";
                cGain[s] = $"{sGain:+0.0;-0.0;0.0}";
                cLoss[s] = sLoss > 0.05f ? $"-{sLoss:F1}" : "0.0";

                string errTag = "";
                if (sOver > 5.0f) errTag = $"OV{sOver:F0}%";
                else if (sDead > 8.0f) errTag = $"DA{sDead:F0}%";
                else if (sBad > 18.0f) errTag = $"BA{sBad:F0}%";
                cErr[s] = errTag;

                wIdx  = Math.Max(wIdx,  Theme.MeasureOverlayText(cIdx[s],  rowFont));
                wSync = Math.Max(wSync, Theme.MeasureOverlayText(cSync[s], rowFont));
                wAir  = Math.Max(wAir,  Theme.MeasureOverlayText(cAir[s],  rowFont));
                wWid  = Math.Max(wWid,  Theme.MeasureOverlayText(cWid[s],  rowFont));
                wGain = Math.Max(wGain, Theme.MeasureOverlayText(cGain[s], rowFont));
                wLoss = Math.Max(wLoss, Theme.MeasureOverlayText(cLoss[s], rowFont));
                if (!string.IsNullOrEmpty(errTag))
                {
                    anyErr = true;
                    wErr = Math.Max(wErr, Theme.MeasureOverlayText(errTag, rowFont));
                }
            }
            if (anyErr) wErr = Math.Max(wErr, Theme.MeasureOverlayText("ERR", hudHead));

            // Ultra-tight horizontal gap between columns (zero dashes, crisp digit separation)
            int colGap = Math.Max(4, (int)MathF.Round(4 * scale));
            int colIdxX  = dx;
            int colSyncX = colIdxX  + wIdx  + colGap;
            int colAirX  = colSyncX + wSync + colGap;
            int colWidX  = colAirX  + wAir  + colGap;
            int colGainX = colWidX  + wWid  + colGap;
            int colLossX = colGainX + wGain + colGap;
            int colErrX  = colLossX + wLoss + colGap;

            int py = dy;
            Theme.DrawOverlayText("#",    colIdxX,  py, hudHead, pal.Ink);
            Theme.DrawOverlayText("SYNC", colSyncX, py, hudHead, pal.Ink);
            Theme.DrawOverlayText("AIR",  colAirX,  py, hudHead, pal.Ink);
            Theme.DrawOverlayText("WID",  colWidX,  py, hudHead, pal.Ink);
            Theme.DrawOverlayText("GAIN", colGainX, py, hudHead, pal.Ink);
            Theme.DrawOverlayText("LOSS", colLossX, py, hudHead, pal.Ink);
            if (anyErr)
                Theme.DrawOverlayText("ERR", colErrX, py, hudHead, pal.Ink);
            py += hudHead + 2;

            for (int s = 0; s < strafeCount; s++)
            {
                if (py + rowFont > dy + dh + 1) break;

                StrafeFaultCells sf = (s < ljFaults.StrafeFlags.Length) ? ljFaults.StrafeFlags[s] : StrafeFaultCells.None;

                Theme.DrawOverlayText(cIdx[s],  colIdxX,  py, rowFont, pal.Ink);
                Theme.DrawOverlayText(cSync[s], colSyncX, py, rowFont, (sf & StrafeFaultCells.Sync) != 0 ? pal.Error : pal.Ink);
                Theme.DrawOverlayText(cAir[s],  colAirX,  py, rowFont, (sf & StrafeFaultCells.Air)  != 0 ? pal.Error : pal.Ink);
                Theme.DrawOverlayText(cWid[s],  colWidX,  py, rowFont, (sf & StrafeFaultCells.Wid)  != 0 ? pal.Error : pal.Ink);
                Theme.DrawOverlayText(cGain[s], colGainX, py, rowFont, (sf & StrafeFaultCells.Gain) != 0 ? pal.Error : pal.Ink);
                Theme.DrawOverlayText(cLoss[s], colLossX, py, rowFont, (sf & StrafeFaultCells.Loss) != 0 ? pal.Error : pal.Ink);
                if (anyErr && !string.IsNullOrEmpty(cErr[s]))
                    Theme.DrawOverlayText(cErr[s], colErrX, py, rowFont, (sf & StrafeFaultCells.Err) != 0 ? pal.Error : pal.Ink);

                py += rowH;
            }

            ShaderFxManager.EndOverlayAlphaMode();
            Theme.EndClip();
            return Math.Max(hudHead + 2, py - dy);
        }

        private static Color ResolveGlowAccent(AppConfig cfg, OverlayPalette pal)
        {
            return cfg.OverlayGuideGlowColorIndex switch
            {
                1 => cfg.OverlayLightTheme ? new Color((byte)20, (byte)170, (byte)65, (byte)255) : new Color((byte)82, (byte)240, (byte)82, (byte)255),
                2 => cfg.OverlayLightTheme ? new Color((byte)185, (byte)145, (byte)0, (byte)255) : new Color((byte)232, (byte)216, (byte)74, (byte)255),
                3 => cfg.OverlayLightTheme ? new Color((byte)0, (byte)145, (byte)195, (byte)255) : new Color((byte)82, (byte)224, (byte)255, (byte)255),
                4 => cfg.OverlayLightTheme ? new Color((byte)200, (byte)32, (byte)32, (byte)255) : new Color((byte)255, (byte)72, (byte)72, (byte)255),
                5 => cfg.OverlayLightTheme ? new Color((byte)205, (byte)95, (byte)10, (byte)255) : new Color((byte)255, (byte)143, (byte)36, (byte)255),
                6 => cfg.OverlayLightTheme ? new Color((byte)100, (byte)165, (byte)12, (byte)255) : new Color((byte)168, (byte)255, (byte)53, (byte)255),
                7 => cfg.OverlayLightTheme ? new Color((byte)185, (byte)30, (byte)155, (byte)255) : new Color((byte)255, (byte)85, (byte)221, (byte)255),
                _ => pal.Ink
            };
        }

        private static void DrawLiveWidthSlider(int x, int y, int w, int h, float scale, int hudHead, int hudSmall, OverlayPalette pal, AppConfig cfg)
        {
            float targetDeg = GlobalRawMouseTracker.CurrentTargetDeg;
            float tolDeg = GlobalRawMouseTracker.TargetToleranceDeg;
            float signedDeg = GlobalRawMouseTracker.SignedSweepDeg;
            float absDeg = MathF.Abs(signedDeg);
            float hitGlow = GlobalRawMouseTracker.TargetGlowLevel;
            float overGlow = cfg.OverlayGuideShowOvershoot ? GlobalRawMouseTracker.OvershootGlowLevel : 0f;
            Color glowCol = ResolveGlowAccent(cfg, pal);

            string presetTxt = GlobalRawMouseTracker.CurrentPresetLabel;
            int presetW = cfg.OverlayGuideShowDegText
                ? Math.Max((int)(38 * scale), Theme.MeasureOverlayText(presetTxt, hudHead) + 6)
                : 0;

            bool showLast = absDeg < 1.0f && GlobalRawMouseTracker.LastCompletedAnim > 0.05f;
            float displayDeg = showLast ? GlobalRawMouseTracker.LastCompletedDeg : absDeg;
            string degTxt = $"{displayDeg:F0}°";
            int rightW = cfg.OverlayGuideShowDegText
                ? Math.Max((int)(30 * scale), Theme.MeasureOverlayText("88°", hudSmall) + 2)
                : 0;

            if (cfg.OverlayGuideShowDegText)
            {
                ShaderFxManager.BeginOverlayAlphaMode();
                if (DrawCompactButton(x, y, presetW, h, presetTxt, pal.Ink, pal.Error, hudHead))
                {
                    GlobalRawMouseTracker.CyclePreset();
                }
                ShaderFxManager.EndOverlayAlphaMode();
            }

            int sideGap = cfg.OverlayGuideShowDegText ? 5 : 0;
            int trackX = x + presetW + sideGap;
            int trackW = Math.Max(50, w - presetW - rightW - sideGap * 2);
            int centerX = trackX + trackW / 2;
            int midY = y + h / 2;

            float idleOp = Math.Clamp(cfg.OverlayGuideIdleOpacity, 0f, 0.65f);
            float activeOp = Math.Clamp(cfg.OverlayGuideActiveOpacity, 0.40f, 1.0f);
            int barH = Math.Clamp((int)(cfg.OverlayGuideBarThickness * Math.Clamp(scale, 0.80f, 1.25f)), 4, h - 2);
            int barY = midY - barH / 2;

            if (cfg.OverlayGuideVisualMode == 1)
            {
                bool isOver = overGlow > 0.05f && overGlow >= hitGlow;
                float glowIntensity = isOver ? overGlow : hitGlow;
                Color activeRgb = isOver ? pal.Error : glowCol;

                float curOp = idleOp + (activeOp - idleOp) * glowIntensity;
                byte barA = (byte)Math.Clamp((int)(255 * curOp), 0, 255);

                if (glowIntensity > 0.04f)
                {
                    for (int layer = 3; layer >= 1; layer--)
                    {
                        int exp = layer * 2;
                        byte haloA = (byte)Math.Clamp((int)(activeOp * glowIntensity * (75f / layer)), 0, 200);
                        Raylib.DrawRectangle(trackX - exp, barY - exp, trackW + exp * 2, barH + exp * 2,
                            new Color(activeRgb.R, activeRgb.G, activeRgb.B, haloA));
                    }
                }

                if (barA > 1)
                {
                    Color bodyRgb = glowIntensity > 0.05f ? activeRgb : pal.Ink;
                    Raylib.DrawRectangle(trackX, barY, trackW, barH, new Color(bodyRgb.R, bodyRgb.G, bodyRgb.B, barA));
                }

                if (glowIntensity <= 0.05f && absDeg > 0.5f && idleOp > 0.01f)
                {
                    float progress = Math.Clamp(absDeg / MathF.Max(1f, targetDeg), 0f, 1f);
                    int fillW = (int)(trackW * 0.5f * progress);
                    byte progA = (byte)Math.Clamp((int)(255 * MathF.Min(0.60f, idleOp + 0.25f)), 25, 175);
                    Color progCol = new(pal.Ink.R, pal.Ink.G, pal.Ink.B, progA);
                    if (signedDeg > 0f) Raylib.DrawRectangle(centerX, barY, Math.Max(1, fillW), barH, progCol);
                    else Raylib.DrawRectangle(centerX - fillW, barY, Math.Max(1, fillW), barH, progCol);
                }

                byte tickA = (byte)Math.Clamp((int)(255 * MathF.Max(0.30f, curOp)), 35, 255);
                Color tickRgb = glowIntensity > 0.1f ? activeRgb : pal.Ink;
                Raylib.DrawLine(centerX, barY - 2, centerX, barY + barH + 2, new Color(tickRgb.R, tickRgb.G, tickRgb.B, tickA));
            }
            else
            {
                float maxScaleDeg = MathF.Max(60f, targetDeg + 18f);
                float halfW = trackW * 0.5f;
                float DegToX(float deg) => centerX + Math.Clamp(deg / maxScaleDeg, -1f, 1f) * halfW;

                Raylib.DrawLine(trackX, midY, trackX + trackW, midY, pal.AxisDot);
                Raylib.DrawLine(centerX, midY - 4, centerX, midY + 4, pal.Ink);

                int sqH = Math.Max(10, (int)(11 * scale));
                int sqTop = midY - sqH / 2;

                float lOuter = DegToX(-(targetDeg + tolDeg));
                float lInner = DegToX(-(targetDeg - tolDeg));
                int lSqW = Math.Max(8, (int)(lInner - lOuter));
                int lSqX = (int)((lOuter + lInner) * 0.5f) - lSqW / 2;

                float rInner = DegToX(targetDeg - tolDeg);
                float rOuter = DegToX(targetDeg + tolDeg);
                int rSqW = Math.Max(8, (int)(rOuter - rInner));
                int rSqX = (int)((rInner + rOuter) * 0.5f) - rSqW / 2;

                bool inLeftSq = signedDeg <= -(targetDeg - tolDeg) && signedDeg >= -(targetDeg + tolDeg);
                bool inRightSq = signedDeg >= (targetDeg - tolDeg) && signedDeg <= (targetDeg + tolDeg);
                bool isOver = absDeg > targetDeg + tolDeg && cfg.OverlayGuideShowOvershoot;

                Color sqFill = new(glowCol.R, glowCol.G, glowCol.B, (byte)(170 * activeOp));
                if (inLeftSq) Raylib.DrawRectangle(lSqX, sqTop, lSqW, sqH, sqFill);
                Raylib.DrawRectangleLines(lSqX, sqTop, lSqW, sqH, inLeftSq ? glowCol : pal.Ink);

                if (inRightSq) Raylib.DrawRectangle(rSqX, sqTop, rSqW, sqH, sqFill);
                Raylib.DrawRectangleLines(rSqX, sqTop, rSqW, sqH, inRightSq ? glowCol : pal.Ink);

                int curX = (int)DegToX(signedDeg);
                Color markerCol = isOver ? pal.Error : ((inLeftSq || inRightSq) ? glowCol : pal.Ink);

                if (signedDeg > 0.3f) Raylib.DrawRectangle(centerX, midY - 1, Math.Max(1, curX - centerX), 3, markerCol);
                else if (signedDeg < -0.3f) Raylib.DrawRectangle(curX, midY - 1, Math.Max(1, centerX - curX), 3, markerCol);

                int knobH = Math.Max(12, (int)(13 * scale));
                Raylib.DrawRectangle(curX - 1, midY - knobH / 2, 3, knobH, markerCol);
            }

            if (cfg.OverlayGuideShowDegText)
            {
                bool isOverDeg = absDeg > targetDeg + tolDeg && cfg.OverlayGuideShowOvershoot;
                Color degCol = showLast
                    ? (GlobalRawMouseTracker.LastCompletedOver && cfg.OverlayGuideShowOvershoot ? pal.Error : (GlobalRawMouseTracker.LastCompletedHit ? glowCol : pal.Ink))
                    : (isOverDeg ? pal.Error : (hitGlow > 0.1f ? glowCol : pal.Ink));

                ShaderFxManager.BeginOverlayAlphaMode();
                int degTw = Theme.MeasureOverlayText(degTxt, hudSmall);
                Theme.DrawOverlayText(degTxt, x + w - degTw, y + (h - hudSmall) / 2, hudSmall, degCol);
                ShaderFxManager.EndOverlayAlphaMode();
            }
        }

        public static List<MiniTrajPoint> GenerateFlightPath(CS2ConsoleEvent jmp, bool[] strafeDirs)
        {
            var points = new List<MiniTrajPoint>();
            float distance = Math.Max(jmp.Distance, 50f);
            int strafes = strafeDirs.Length;
            var breakdown = jmp.StrafeBreakdown;

            float preSpeed = jmp.PreSpeed > 0 ? jmp.PreSpeed : 275f;
            float maxSpeed = jmp.MaxSpeed > 0 ? jmp.MaxSpeed : 340f;
            float sync = jmp.Sync > 0 ? jmp.Sync : 78f;
            float deviation = jmp.Deviation;
            float avgWidth = jmp.AvgWidth > 5f ? jmp.AvgWidth : 35f;
            float height = jmp.Height > 25f ? jmp.Height : 56.25f;
            float airpathRatio = jmp.Airpath > 1.0f ? jmp.Airpath : 1.020f;

            const float gravity = 800.0f;
            float vz0 = MathF.Sqrt(2.0f * gravity * height);
            float totalAirtime = (2.0f * vz0) / gravity;

            float[] airtimeFractions = new float[strafes];
            float[] widthDegs = new float[strafes];
            float[] syncs = new float[strafes];
            float[] badAngles = new float[strafes];
            float[] overlaps = new float[strafes];
            float[] deadAirs = new float[strafes];
            float[] targetSpeeds = new float[strafes];

            float airtimeSum = 0f;
            for (int s = 0; s < strafes; s++)
            {
                if (breakdown != null && s < breakdown.Count)
                {
                    var d = breakdown[s];
                    airtimeFractions[s] = d.AirtimePct > 0f ? d.AirtimePct : (100f / strafes);
                    widthDegs[s] = d.WidthDeg > 0f ? d.WidthDeg : avgWidth;
                    syncs[s] = d.Sync > 0f ? d.Sync : sync;
                    badAngles[s] = d.BadAngles;
                    overlaps[s] = d.Overlap;
                    deadAirs[s] = d.DeadAir;
                    targetSpeeds[s] = d.MaxSpeed > 0f ? d.MaxSpeed : (preSpeed + (maxSpeed - preSpeed) * ((s + 1f) / strafes));
                }
                else
                {
                    float ratio = strafes > 1 ? (float)s / (strafes - 1) : 0f;
                    airtimeFractions[s] = (1.30f - 0.60f * ratio);
                    widthDegs[s] = avgWidth * (1.10f - 0.25f * ratio);
                    syncs[s] = sync;
                    badAngles[s] = jmp.AvgBadAngles;
                    overlaps[s] = jmp.AvgOverlap;
                    deadAirs[s] = jmp.AvgDeadAir;
                    targetSpeeds[s] = preSpeed + (maxSpeed - preSpeed) * ((s + 1f) / strafes);
                }
                airtimeSum += airtimeFractions[s];
            }

            if (airtimeSum > 0.001f)
            {
                for (int s = 0; s < strafes; s++) airtimeFractions[s] /= airtimeSum;
            }

            var rawTicks = new List<RawTick>();
            float curT = 0f;
            float rawX = 0f;
            float rawY = 0f;
            float currentSpeed = preSpeed;

            float[] strafeHalfTurnRad = new float[strafes];
            for (int s = 0; s < strafes; s++)
            {
                float wRad = Math.Clamp(widthDegs[s], 2f, 95f) * (MathF.PI / 180.0f);
                float syncFactor = 0.32f + 0.36f * Math.Clamp(syncs[s] / 100.0f, 0f, 1f);
                strafeHalfTurnRad[s] = wRad * syncFactor * 0.5f;
            }

            float headingAngle = 0f;

            rawTicks.Add(new RawTick
            {
                T = 0f,
                X = 0f,
                Y = 0f,
                Z = 0f,
                Speed = preSpeed,
                YawDeg = 0f,
                StrafeIndex = 0,
                Sync = syncs[0]
            });

            for (int s = 0; s < strafes; s++)
            {
                bool isRight = strafeDirs[s];
                float dir = isRight ? 1f : -1f;

                float sDuration = MathF.Max(0.01f, totalAirtime * airtimeFractions[s]);
                float sSync = syncs[s];
                float sOver = overlaps[s];
                float sBad = badAngles[s];
                float sDead = deadAirs[s];
                float startSpeed = currentSpeed;
                float endSpeed = targetSpeeds[s];

                float startHeading = headingAngle;
                float targetHeading = dir * strafeHalfTurnRad[s];
                float deltaHeading = targetHeading - startHeading;

                int ticks = Math.Clamp((int)MathF.Round(sDuration * 128.0f), 8, 36);
                float dt = sDuration / ticks;

                for (int k = 1; k <= ticks; k++)
                {
                    float u = (float)k / ticks;
                    float uPrev = (float)(k - 1) / ticks;
                    curT += dt;

                    float z = MathF.Max(0f, vz0 * curT - 0.5f * gravity * curT * curT);
                    float stepFrac = 0.5f * (MathF.Cos(MathF.PI * uPrev) - MathF.Cos(MathF.PI * u));

                    bool isOverlapTick = (sOver > 10.0f && u < 0.35f);
                    bool isDeadAirTick = (sDead > 10.0f && u < 0.25f);
                    bool isBadAngleTick = (sBad > 20.0f && u > 0.30f && u < 0.75f);

                    float accelFactor = 1.0f;
                    if (isOverlapTick || isDeadAirTick) accelFactor = 0.08f;
                    else if (isBadAngleTick) accelFactor = 0.55f;

                    headingAngle += deltaHeading * stepFrac * accelFactor;

                    currentSpeed = startSpeed + (endSpeed - startSpeed) * u;
                    if (isOverlapTick) currentSpeed = MathF.Max(230f, currentSpeed - 0.8f);
                    if (isBadAngleTick) currentSpeed = MathF.Max(230f, currentSpeed - 0.4f);

                    rawX += currentSpeed * MathF.Sin(headingAngle) * dt;
                    rawY += currentSpeed * MathF.Cos(headingAngle) * dt;

                    rawTicks.Add(new RawTick
                    {
                        T = curT,
                        X = rawX,
                        Y = rawY,
                        Z = z,
                        Speed = currentSpeed,
                        YawDeg = headingAngle * (180.0f / MathF.PI),
                        StrafeIndex = s,
                        Sync = sSync,
                        IsOverlap = isOverlapTick,
                        IsBadAngle = isBadAngleTick,
                        IsDeadAir = isDeadAirTick
                    });
                }
            }

            if (rawTicks.Count < 2) return points;

            float finalRawY = MathF.Max(rawTicks[^1].Y, 1.0f);
            float scaleY = distance / finalRawY;

            float targetArcLength = distance * Math.Clamp(airpathRatio, 1.004f, 1.18f);
            float ComputeArcLength(float sx)
            {
                float arc = 0f;
                for (int i = 0; i < rawTicks.Count - 1; i++)
                {
                    float rdx = (rawTicks[i + 1].X - rawTicks[i].X) * sx;
                    float rdy = (rawTicks[i + 1].Y - rawTicks[i].Y) * scaleY;
                    arc += MathF.Sqrt(rdx * rdx + rdy * rdy);
                }
                return arc;
            }

            float lo = 0.25f, hi = 4.5f;
            for (int iter = 0; iter < 14; iter++)
            {
                float mid = (lo + hi) * 0.5f;
                if (ComputeArcLength(mid) < targetArcLength) lo = mid;
                else hi = mid;
            }
            float scaleX = (lo + hi) * 0.5f;

            float finalRawX = rawTicks[^1].X * scaleX;
            float totalT = MathF.Max(rawTicks[^1].T, 0.001f);
            bool applyDevDrift = MathF.Abs(deviation) <= 22.0f;

            for (int i = 0; i < rawTicks.Count; i++)
            {
                var rt = rawTicks[i];
                float progress = Math.Clamp(rt.T / totalT, 0f, 1f);
                float calibY = rt.Y * scaleY;
                float calibX = rt.X * scaleX;
                if (applyDevDrift)
                {
                    float driftFactor = MathF.Pow(progress, 1.3f);
                    calibX += (deviation - finalRawX) * driftFactor;
                }

                points.Add(new MiniTrajPoint
                {
                    Pos = new Vector2(calibX, calibY),
                    Z = rt.Z,
                    Speed = rt.Speed,
                    YawDeg = rt.YawDeg,
                    StrafeIndex = rt.StrafeIndex,
                    Sync = rt.Sync,
                    IsOverlap = rt.IsOverlap,
                    IsBadAngle = rt.IsBadAngle,
                    IsDeadAir = rt.IsDeadAir
                });
            }

            return points;
        }
    }
}
