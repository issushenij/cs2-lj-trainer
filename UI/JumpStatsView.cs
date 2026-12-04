using System;
using System.Numerics;
using Raylib_cs;
using LJTrainer.Core;

namespace LJTrainer.UI
{
    public static class JumpStatsView
    {
        public static void Draw(JumpResult result, int x, int y, int width, int height)
        {
            Theme.DrawTechnicalBox(x, y, width, height, "CKZ JUMPSTATS TELEMETRY", Theme.Border, Theme.BgPanel);

            if (result == null || result.Distance <= 0)
            {
                string msg = "> NO JUMP TELEMETRY // ENGAGE [SPACE] TO RECORD JUMP <";
                int mw = Theme.MeasureText(msg, 13);
                Theme.DrawText(msg, x + (width - mw) / 2, y + height / 2 - 8, 13, Theme.TextDim);
                return;
            }

            float scale = MathF.Min(Math.Clamp(AppConfig.Instance.UiScale, 0.8f, 1.6f), 1.3f);
            Theme.BeginClip(x + 2, y + 16, width - 4, height - 18);

            int contentY = y + (int)(26 * scale);

            // Tier Banner & Summary
            Color tierCol = Theme.GetTierColor(result.Tier);
            string mainStat = $"{result.Distance:F2}u";
            Theme.DrawDisplayText(mainStat, x + 15, contentY, 26, Theme.NeonCyan);

            int distWidth = Theme.MeasureDisplayText(mainStat, 26);
            string tierText = $"[ {result.Tier.ToUpperInvariant()} ]";
            int tw = Theme.MeasureText(tierText, 11);
            int badgeW = tw + 18;
            int badgeH = Theme.GetScaledFontSize(11) + 10;
            Raylib.DrawRectangle(x + 25 + distWidth, contentY + 2, badgeW, badgeH, new Color(tierCol.R, tierCol.G, tierCol.B, (byte)35));
            Raylib.DrawRectangleLines(x + 25 + distWidth, contentY + 2, badgeW, badgeH, tierCol);
            Theme.DrawText(tierText, x + 25 + distWidth + (badgeW - tw) / 2, contentY + 2 + (badgeH - Theme.GetScaledFontSize(11)) / 2, 11, tierCol);

            // Sub-header stats row
            contentY += Theme.GetScaledFontSize(26) + 8;
            string overviewLine1 = $"ENGINE: {AppConfig.Instance.Mode} // STRAFES: {result.StrafeCount} // SYNC: {result.AvgSync:F1}% // PRE: {result.PreSpeed:F2} u/s // MAX: {result.MaxSpeed:F2} u/s // LOSS: {result.AvgLoss:F2} u/s";
            Theme.DrawText(Theme.TruncateText(overviewLine1, width - 30, 10), x + 15, contentY, 10, Theme.TextWhite);

            contentY += Theme.GetScaledFontSize(10) + 6;
            string wTag = result.W_Released ? "[OK] W-RELEASED" : "[WARN] W-HELD";
            Color wCol = result.W_Released ? Theme.NeonGreen : Theme.NeonRed;
            string overviewLine2 = $"DEV: {result.Deviation:F2}u | AIRPATH: {result.Airpath:F3} | EFF: {result.AvgGainEff:F1}% | BAD: {result.AvgBadAngles:F1}% | OV: {result.AvgOverlap:F1}% | DA: {result.AvgDeadAir:F1}% ";
            int wTagW = Theme.MeasureText(wTag, 9);
            string ov2Fit = Theme.TruncateText(overviewLine2, Math.Max(40, width - 36 - wTagW), 9);
            Theme.DrawText(ov2Fit, x + 15, contentY, 9, Theme.TextMuted);
            Theme.DrawText(wTag, x + 18 + Theme.MeasureText(ov2Fit, 9), contentY, 9, wCol);

            // Proportional 13-Column Table Headers
            contentY += Theme.GetScaledFontSize(9) + 10;
            int tableX = x + 12;
            int tableW = Math.Max(100, width - 24);
            int rowHeight = Math.Max(18, Theme.GetScaledFontSize(9) + 6);

            float[] weights = { 0.04f, 0.08f, 0.075f, 0.07f, 0.075f, 0.07f, 0.08f, 0.075f, 0.075f, 0.08f, 0.075f, 0.075f, 0.13f };
            string[] headers = { "#", "SYNC", "GAIN", "LOSS", "MAX", "AIR%", "BAD", "OV%", "DA%", "SWEEP", "AVG_G", "EFF%", "ANG_R" };
            int[] colW = new int[weights.Length];
            for (int c = 0; c < weights.Length; c++) colW[c] = (int)(tableW * weights[c]);

            Raylib.DrawRectangle(tableX, contentY, tableW, rowHeight, Theme.BgPanel);
            Raylib.DrawRectangleLines(tableX, contentY, tableW, rowHeight, Theme.Border);

            int cx = tableX + 4;
            for (int c = 0; c < headers.Length; c++)
            {
                Theme.DrawText(headers[c], cx, contentY + (rowHeight - Theme.GetScaledFontSize(8)) / 2, 8, Theme.TextMuted);
                cx += colW[c];
            }

            contentY += rowHeight + 2;
            int timelineReserve = Theme.GetScaledFontSize(9) * 3 + 26;
            int maxTableBottom = y + height - timelineReserve;

            // Strafe Rows
            for (int i = 0; i < result.Strafes.Count && contentY + rowHeight <= maxTableBottom; i++)
            {
                var s = result.Strafes[i];
                Color rowBg = (i % 2 == 0) ? Theme.BgPanel : Theme.BgDark;
                Raylib.DrawRectangle(tableX, contentY, tableW, rowHeight, rowBg);

                cx = tableX + 4;
                int ty = contentY + (rowHeight - Theme.GetScaledFontSize(9)) / 2;

                Color strafeColor = Theme.StrafeColors[i % Theme.StrafeColors.Length];
                Raylib.DrawRectangle(cx + 1, contentY + 5, 3, Math.Max(4, rowHeight - 10), strafeColor);
                Theme.DrawText($"{s.Number}", cx + 7, ty, 9, Theme.TextWhite);
                cx += colW[0];

                Color syncCol = s.Sync >= 85 ? Theme.NeonGreen : (s.Sync >= 70 ? Theme.NeonCyan : (s.Sync >= 50 ? Theme.NeonOrange : Theme.NeonRed));
                Theme.DrawText($"{s.Sync:F0}%", cx, ty, 9, syncCol);
                cx += colW[1];

                Theme.DrawText($"+{s.Gain:F1}", cx, ty, 9, Theme.NeonBlue);
                cx += colW[2];

                Color lossCol = s.Loss > 0.1f ? Theme.NeonRed : Theme.TextDim;
                Theme.DrawText($"-{s.Loss:F1}", cx, ty, 9, lossCol);
                cx += colW[3];

                Theme.DrawText($"{s.MaxSpeed:F0}", cx, ty, 9, Theme.TextWhite);
                cx += colW[4];

                Theme.DrawText($"{s.AirtimePct:F0}%", cx, ty, 9, Theme.TextMuted);
                cx += colW[5];

                Color badCol = s.BadAnglesPct > 25 ? Theme.NeonRed : (s.BadAnglesPct > 10 ? Theme.NeonOrange : Theme.NeonGreen);
                Theme.DrawText($"{s.BadAnglesPct:F0}%", cx, ty, 9, badCol);
                cx += colW[6];

                Color overCol = s.OverlapPct > 0 ? Theme.NeonRed : Theme.TextDim;
                Theme.DrawText($"{s.OverlapPct:F0}%", cx, ty, 9, overCol);
                cx += colW[7];

                Color deadCol = s.DeadAirPct > 5 ? Theme.NeonOrange : Theme.TextDim;
                Theme.DrawText($"{s.DeadAirPct:F0}%", cx, ty, 9, deadCol);
                cx += colW[8];

                Theme.DrawText($"{s.WidthDegrees:F1}°", cx, ty, 9, Theme.TextWhite);
                cx += colW[9];

                Theme.DrawText($"{s.AvgGainPerTick:F2}", cx, ty, 9, Theme.NeonCyan);
                cx += colW[10];

                Color effCol = s.GainEff >= 70 ? Theme.NeonGreen : (s.GainEff >= 50 ? Theme.NeonCyan : Theme.NeonOrange);
                Theme.DrawText($"{s.GainEff:F0}%", cx, ty, 9, effCol);
                cx += colW[11];

                Theme.DrawText($"{s.AngRatioAvg:+0.00;-0.00;0.00}|{s.AngRatioMed:+0.00;-0.00;0.00}", cx, ty, 8, Theme.TextMuted);

                contentY += rowHeight;
            }

            // Key Timeline Matrix
            contentY += 8;
            int lineStep = Theme.GetScaledFontSize(9) + 4;
            Theme.DrawText("KEY TIMELINE MATRIX:", tableX, contentY, 9, Theme.NeonCyan);
            contentY += lineStep;

            string leftLabel = "LEFT  (A) | ";
            string rightLabel = "RIGHT (D) | ";
            int lblW = Theme.MeasureText(rightLabel, 9);
            int maxTimelineW = Math.Max(40, tableW - lblW - 6);

            Theme.DrawText(leftLabel, tableX, contentY, 9, Theme.TextMuted);
            DrawTimelineText(result.LeftKeyTimeline, tableX + lblW, contentY, maxTimelineW, 'L', Theme.NeonCyan);

            contentY += lineStep;
            Theme.DrawText(rightLabel, tableX, contentY, 9, Theme.TextMuted);
            DrawTimelineText(result.RightKeyTimeline, tableX + lblW, contentY, maxTimelineW, 'R', Theme.NeonOrange);

            Theme.EndClip();
        }

        private static void DrawTimelineText(string timeline, int x, int y, int maxWidth, char keyChar, Color activeColor)
        {
            if (string.IsNullOrEmpty(timeline)) return;
            int step = Math.Max(6, Theme.MeasureText("W", 9));
            int cx = x;
            foreach (char c in timeline)
            {
                if (cx + step > x + maxWidth) break;
                Theme.DrawText(c == keyChar ? c.ToString() : ".", cx, y, 9, c == keyChar ? activeColor : Theme.TextDim);
                cx += step;
            }
        }
    }
}
