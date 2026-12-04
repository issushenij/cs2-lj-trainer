using System;
using System.Collections.Generic;
using System.Numerics;
using Raylib_cs;
using LJTrainer.Core;

namespace LJTrainer.UI
{
    public struct WavePoint
    {
        public float MouseYawVelocity; // deg/s (+ = RIGHT/D, - = LEFT/A)
        public bool KeyA;
        public bool KeyD;
        public bool IsSync;
        public bool IsOverlap;
        public bool IsDeadAir;
        public float InstantGain;
        public float Dt;
    }

    public static class OscilloscopeView
    {
        private static readonly List<Vector2> _waveScratch = new(256);

        public static void Draw(List<WavePoint> history, int x, int y, int width, int height, float liveSync, float liveGain, float liveOverlapMs, float liveDeadAirMs)
        {
            float scale = MathF.Min(Math.Clamp(AppConfig.Instance.UiScale, 0.8f, 1.6f), 1.3f);
            Theme.DrawTechnicalBox(x, y, width, height, "LIVE SYNCHRONIZATION OSCILLOSCOPE", Theme.Border, Theme.BgPanel);

            int cardH = (int)(54 * scale);
            int topPad = (int)(32 * scale);
            int graphX = x + 12;
            int graphY = y + topPad;
            int graphW = Math.Max(40, width - 24);
            int graphH = Math.Max(60, height - topPad - cardH - 22);

            // Background of graph - deep matte black
            Raylib.DrawRectangle(graphX, graphY, graphW, graphH, Theme.BgDark);
            Raylib.DrawRectangleLines(graphX, graphY, graphW, graphH, Theme.Border);

            int midY = graphY + graphH / 2;
            int stripY = graphY + graphH - 6;

            Theme.BeginClip(graphX + 1, graphY + 1, graphW - 2, graphH - 2);

            // Center zero line
            Raylib.DrawLine(graphX, midY, graphX + graphW, midY, new Color(45, 45, 45, 180));

            if (history != null && history.Count > 1)
            {
                int count = history.Count;
                float stepX = (float)graphW / count;

                // 1. Draw Keyboard A & D background highlight bands (+ = RIGHT/D on top, - = LEFT/A on bottom)
                for (int i = 0; i < count; i++)
                {
                    var pt = history[i];
                    int px = (int)(graphX + i * stepX);
                    int pw = Math.Max(1, (int)MathF.Ceiling(stepX));

                    if (pt.IsOverlap)
                    {
                        Raylib.DrawRectangle(px, graphY + 1, pw, graphH - 2, new Color(240, 70, 70, 60));
                    }
                    else if (pt.KeyD)
                    {
                        Raylib.DrawRectangle(px, graphY + 1, pw, graphH / 2 - 1, new Color(245, 120, 40, 30));
                    }
                    else if (pt.KeyA)
                    {
                        Raylib.DrawRectangle(px, midY + 1, pw, graphH / 2 - 2, new Color(75, 170, 255, 30));
                    }
                }

                // 2. Draw Mouse Yaw Velocity Curve with Smooth Catmull-Rom Spline (maxVal = 500 deg/s)
                float maxVal = 500.0f;
                _waveScratch.Clear();
                float stepPointX = (float)graphW / Math.Max(1, count - 1);
                for (int i = 0; i < count; i++)
                {
                    var p = history[i];
                    float pyVal = midY - Math.Clamp(p.MouseYawVelocity / maxVal, -1.0f, 1.0f) * (graphH / 2 - 12);
                    _waveScratch.Add(new Vector2(graphX + i * stepPointX, pyVal));
                }

                if (_waveScratch.Count >= 2)
                {
                    int subDiv = 4;
                    for (int i = 0; i < _waveScratch.Count - 1; i++)
                    {
                        Vector2 p0 = i > 0 ? _waveScratch[i - 1] : _waveScratch[i];
                        Vector2 p1 = _waveScratch[i];
                        Vector2 p2 = _waveScratch[i + 1];
                        Vector2 p3 = i + 2 < _waveScratch.Count ? _waveScratch[i + 2] : p2;

                        var pt = history[i + 1];
                        Color waveCol = pt.IsOverlap ? Theme.NeonRed : (pt.IsSync ? Theme.NeonGreen : Theme.NeonOrange);

                        Vector2 prevSpline = p1;
                        for (int s = 1; s <= subDiv; s++)
                        {
                            float t = s / (float)subDiv;
                            float t2 = t * t;
                            float t3 = t2 * t;

                            Vector2 currSpline = 0.5f * (
                                (2f * p1) +
                                (-p0 + p2) * t +
                                (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 +
                                (-p0 + 3f * p1 - 3f * p2 + p3) * t3
                            );

                            Raylib.DrawLineEx(prevSpline, currSpline, 3.5f, new Color(waveCol.R, waveCol.G, waveCol.B, (byte)40));
                            Raylib.DrawLineEx(prevSpline, currSpline, 1.8f, waveCol);

                            prevSpline = currSpline;
                        }
                    }
                }

                // 3. Draw Sync Status strip at the bottom of graph
                for (int i = 0; i < count; i++)
                {
                    var pt = history[i];
                    int px = (int)(graphX + i * stepX);
                    int pw = Math.Max(1, (int)MathF.Ceiling(stepX));

                    Color syncCol = pt.IsOverlap ? Theme.NeonRed : (pt.IsSync ? Theme.NeonGreen : Theme.TextDim);
                    Raylib.DrawRectangle(px, stripY, pw, 5, syncCol);
                }
            }

            // Axis labels (right-aligned dynamically so they never overflow or collide with sync strip)
            int lblH = Theme.GetScaledFontSize(10);
            Theme.DrawText("0 deg/s", graphX + 6, midY - lblH / 2, 10, Theme.TextDim);
            string rightLbl = "+ TURN RIGHT (D)";
            string leftLbl = "- TURN LEFT (A)";
            Theme.DrawText(rightLbl, graphX + graphW - Theme.MeasureText(rightLbl, 10) - 8, graphY + 6, 10, Theme.NeonOrange);
            Theme.DrawText(leftLbl, graphX + graphW - Theme.MeasureText(leftLbl, 10) - 8, stripY - lblH - 4, 10, Theme.NeonCyan);

            Theme.EndClip();

            // Live Telemetry Cards at bottom (exact width alignment)
            int cardY = graphY + graphH + 10;
            int gap = 10;
            int cardW = (graphW - gap * 3) / 4;
            int lastCardW = graphW - (cardW + gap) * 3;

            DrawMeterCard(graphX, cardY, cardW, cardH, "LIVE SYNC", $"{liveSync:F1}%", liveSync >= 85 ? Theme.NeonGreen : (liveSync >= 65 ? Theme.NeonCyan : Theme.NeonRed));
            DrawMeterCard(graphX + cardW + gap, cardY, cardW, cardH, "LIVE GAIN", $"+{liveGain:F1} u/s", liveGain > 1.0f ? Theme.NeonGreen : Theme.NeonCyan);
            DrawMeterCard(graphX + (cardW + gap) * 2, cardY, cardW, cardH, "OVERLAP", $"{liveOverlapMs:F0} ms", liveOverlapMs > 0 ? Theme.NeonRed : Theme.NeonGreen);
            DrawMeterCard(graphX + (cardW + gap) * 3, cardY, lastCardW, cardH, "DEAD AIR", $"{liveDeadAirMs:F0} ms", liveDeadAirMs > 20 ? Theme.NeonOrange : Theme.TextMuted);
        }

        private static void DrawMeterCard(int x, int y, int width, int height, string label, string val, Color valCol)
        {
            Theme.DrawTechnicalBox(x, y, width, height, null, Theme.Border, Theme.BgPanel, false);
            Theme.DrawText(label, x + 10, y + 6, 9, Theme.TextMuted);
            Theme.DrawDisplayText(Theme.TruncateText(val, width - 20, 16, true), x + 10, y + height - Theme.GetScaledFontSize(16) - 6, 16, valCol);
        }
    }
}
