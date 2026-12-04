using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LJTrainer.Core
{
    /// <summary>
    /// Independent, freely draggable, per-pixel alpha Win32 layered topmost window for the Strafe Width Guide.
    /// Allows placing the glow bar or slider anywhere over CS2 (e.g. directly below the crosshair)
    /// completely separate from the jump trajectory / strafes overlay.
    /// </summary>
    public static class DetachedGuideOverlayWindow
    {
        private const int GWL_EXSTYLE = -20;
        private const int WS_POPUP = unchecked((int)0x80000000);
        private const int WS_EX_LAYERED = 0x00080000;
        private const int WS_EX_TOPMOST = 0x00000008;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int WS_EX_TRANSPARENT = 0x00000020;

        private const int WM_NCHITTEST = 0x0084;
        private const int WM_EXITSIZEMOVE = 0x0232;
        private const int WM_MOUSEACTIVATE = 0x0021;
        private const int MA_NOACTIVATE = 3;
        private const int HTCAPTION = 2;

        private const int SW_SHOWNOACTIVATE = 4;
        private const int SW_HIDE = 0;

        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_FRAMECHANGED = 0x0020;

        private const int ULW_ALPHA = 0x02;
        private const byte AC_SRC_OVER = 0x00;
        private const byte AC_SRC_ALPHA = 0x01;

        private static readonly IntPtr HWND_TOPMOST = new(-1);

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int x, y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct SIZE { public int cx, cy; }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct BLENDFUNCTION
        {
            public byte BlendOp;
            public byte BlendFlags;
            public byte SourceConstantAlpha;
            public byte AlphaFormat;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize,
            IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern IntPtr CreateCompatibleDC(IntPtr hDC);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern bool DeleteObject(IntPtr hObject);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFOHEADER
        {
            public uint biSize;
            public int biWidth;
            public int biHeight;
            public ushort biPlanes;
            public ushort biBitCount;
            public uint biCompression;
            public uint biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public uint biClrUsed;
            public uint biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFO
        {
            public BITMAPINFOHEADER bmiHeader;
            public uint bmiColors;
        }

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO pbmi, uint iUsage, out IntPtr ppvBits, IntPtr hSection, uint dwOffset);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        private sealed class GuideNativeWindow : NativeWindow
        {
            public GuideNativeWindow(int x, int y, int w, int h, bool clickThrough)
            {
                int exStyle = WS_EX_LAYERED | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
                if (clickThrough) exStyle |= WS_EX_TRANSPARENT;

                CreateHandle(new CreateParams
                {
                    Caption = "LJTrainerWidthGuide",
                    X = x,
                    Y = y,
                    Width = w,
                    Height = h,
                    Style = WS_POPUP,
                    ExStyle = exStyle
                });
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == WM_MOUSEACTIVATE)
                {
                    m.Result = (IntPtr)MA_NOACTIVATE;
                    return;
                }
                if (m.Msg == WM_NCHITTEST && !AppConfig.Instance.OverlayGuideClickThrough)
                {
                    m.Result = (IntPtr)HTCAPTION;
                    return;
                }
                if (m.Msg == WM_EXITSIZEMOVE)
                {
                    if (GetWindowRect(Handle, out RECT rc))
                    {
                        AppConfig.Instance.OverlayGuideWindowX = rc.Left;
                        AppConfig.Instance.OverlayGuideWindowY = rc.Top;
                        AppConfig.Save();
                    }
                }
                base.WndProc(ref m);
            }
        }

        private static GuideNativeWindow? _window;
        private static IntPtr _dibScreenDc = IntPtr.Zero;
        private static IntPtr _dibMemDc = IntPtr.Zero;
        private static IntPtr _dibHBitmap = IntPtr.Zero;
        private static IntPtr _dibOldBitmap = IntPtr.Zero;
        private static IntPtr _dibBits = IntPtr.Zero;
        private static Bitmap? _backBuffer;
        private static int _bufW = 0;
        private static int _bufH = 0;
        private static bool _visible = false;
        private static bool _lastClickThrough = false;
        private static bool _lastWasArMode = false;
        private static int _lastArOffsetY = 0;
        private static int _lastWinW = 0;
        private static int _lastWinH = 0;
        private static long _lastRenderStopwatch = 0;
        private static long _lastTopmostTicks = 0;
        private static int _lastVisualHash = 0;
        private static Font? _uiFont;

        private static void ReleaseDibBuffer()
        {
            try { _backBuffer?.Dispose(); } catch { }
            _backBuffer = null;
            if (_dibMemDc != IntPtr.Zero && _dibOldBitmap != IntPtr.Zero) SelectObject(_dibMemDc, _dibOldBitmap);
            if (_dibHBitmap != IntPtr.Zero) DeleteObject(_dibHBitmap);
            if (_dibMemDc != IntPtr.Zero) DeleteDC(_dibMemDc);
            if (_dibScreenDc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, _dibScreenDc);
            _dibScreenDc = IntPtr.Zero;
            _dibMemDc = IntPtr.Zero;
            _dibHBitmap = IntPtr.Zero;
            _dibOldBitmap = IntPtr.Zero;
            _dibBits = IntPtr.Zero;
            _bufW = 0;
            _bufH = 0;
        }

        private static bool EnsureDibBuffer(int winW, int winH)
        {
            if (_backBuffer != null && _bufW == winW && _bufH == winH && _dibMemDc != IntPtr.Zero && _dibBits != IntPtr.Zero)
                return true;

            ReleaseDibBuffer();

            _dibScreenDc = GetDC(IntPtr.Zero);
            if (_dibScreenDc == IntPtr.Zero) return false;
            _dibMemDc = CreateCompatibleDC(_dibScreenDc);
            if (_dibMemDc == IntPtr.Zero) { ReleaseDibBuffer(); return false; }

            var bmi = new BITMAPINFO
            {
                bmiHeader = new BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                    biWidth = winW,
                    biHeight = -winH, // Top-down DIB so GDI+ Bitmap wraps scan0 directly with zero copy!
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0 // BI_RGB
                }
            };

            _dibHBitmap = CreateDIBSection(_dibMemDc, ref bmi, 0, out _dibBits, IntPtr.Zero, 0);
            if (_dibHBitmap == IntPtr.Zero || _dibBits == IntPtr.Zero)
            {
                ReleaseDibBuffer();
                return false;
            }

            _dibOldBitmap = SelectObject(_dibMemDc, _dibHBitmap);
            _backBuffer = new Bitmap(winW, winH, winW * 4, PixelFormat.Format32bppPArgb, _dibBits);
            _bufW = winW;
            _bufH = winH;
            return true;
        }

        public static bool IsShouldBeVisible()
        {
            var cfg = AppConfig.Instance;
            if (!cfg.OverlayGuideEnabled) return false;
            if (cfg.OverlayGuideVisualMode != 2 && !cfg.OverlayGuideDetached) return false;
            return cfg.OverlayGuideAlwaysOnTop || WindowOverlayManager.IsMini;
        }

        public static void CenterOnScreen()
        {
            var cfg = AppConfig.Instance;
            var (winW, winH) = ComputeWindowSize(cfg);
            var screen = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
            cfg.OverlayGuideWindowX = screen.Left + (screen.Width - winW) / 2;
            cfg.OverlayGuideWindowY = screen.Top + (int)(screen.Height * 0.56f) - winH / 2;
            AppConfig.Save();

            if (_window != null && _window.Handle != IntPtr.Zero && cfg.OverlayGuideVisualMode != 2)
            {
                SetWindowPos(_window.Handle, HWND_TOPMOST, cfg.OverlayGuideWindowX, cfg.OverlayGuideWindowY, winW, winH, SWP_NOACTIVATE);
                _lastVisualHash = 0;
            }
        }

        private static (int w, int h) ComputeWindowSize(AppConfig cfg)
        {
            if (cfg.OverlayGuideVisualMode == 2)
            {
                var screen = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
                int arH = Math.Clamp(cfg.OverlayArBoxSize + 52, 84, 152);
                return (Math.Max(640, screen.Width), arH);
            }

            int glowPad = 14;
            int barW = Math.Clamp(cfg.OverlayGuideBarWidth, 140, 680);
            int barH = Math.Clamp(cfg.OverlayGuideBarThickness, 4, 24);
            int textExtra = cfg.OverlayGuideShowDegText ? 96 : 0;
            int winW = barW + glowPad * 2 + textExtra;
            int winH = Math.Max(34, barH + glowPad * 2);
            return (winW, winH);
        }

        public static void SyncAndRender()
        {
            bool wantVisible = IsShouldBeVisible();
            if (!wantVisible)
            {
                if (_visible && _window != null && _window.Handle != IntPtr.Zero)
                {
                    ShowWindow(_window.Handle, SW_HIDE);
                    _visible = false;
                }
                return;
            }

            var cfg = AppConfig.Instance;
            bool isArMode = cfg.OverlayGuideVisualMode == 2;
            bool effectiveClickThrough = isArMode || cfg.OverlayGuideClickThrough;
            var (winW, winH) = ComputeWindowSize(cfg);
            var screen = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);

            int targetX, targetY;
            if (isArMode)
            {
                targetX = screen.Left;
                targetY = screen.Top + (screen.Height - winH) / 2 + Math.Clamp(cfg.OverlayArOffsetY, -240, 240);
            }
            else
            {
                if (cfg.OverlayGuideWindowX < -2000 || cfg.OverlayGuideWindowY < -2000 ||
                    (cfg.OverlayGuideWindowX == -1 && cfg.OverlayGuideWindowY == -1))
                {
                    cfg.OverlayGuideWindowX = screen.Left + (screen.Width - winW) / 2;
                    cfg.OverlayGuideWindowY = screen.Top + (int)(screen.Height * 0.56f) - winH / 2;
                }
                targetX = cfg.OverlayGuideWindowX;
                targetY = cfg.OverlayGuideWindowY;
            }

            if (_window == null || _window.Handle == IntPtr.Zero)
            {
                try
                {
                    _window = new GuideNativeWindow(targetX, targetY, winW, winH, effectiveClickThrough);
                    _lastClickThrough = effectiveClickThrough;
                    _lastWasArMode = isArMode;
                    _lastArOffsetY = cfg.OverlayArOffsetY;
                    _lastWinW = winW;
                    _lastWinH = winH;
                    _lastVisualHash = 0;
                }
                catch
                {
                    return;
                }
            }

            IntPtr hwnd = _window.Handle;

            // Apply click-through flag changes dynamically (always click-through in Mode 2 AR Square!)
            if (_lastClickThrough != effectiveClickThrough)
            {
                _lastClickThrough = effectiveClickThrough;
                int ex = GetWindowLong(hwnd, GWL_EXSTYLE);
                int nextEx = effectiveClickThrough
                    ? (ex | WS_EX_TRANSPARENT | WS_EX_TOPMOST)
                    : ((ex & ~WS_EX_TRANSPARENT) | WS_EX_TOPMOST);
                SetWindowLong(hwnd, GWL_EXSTYLE, nextEx);
                SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_FRAMECHANGED);
                _lastVisualHash = 0;
            }

            // Reposition cleanly when switching between AR Mode 2 and Bar Modes 0/1 or changing AR Y-offset
            if (_lastWasArMode != isArMode || (isArMode && (_lastArOffsetY != cfg.OverlayArOffsetY || _lastWinW != winW || _lastWinH != winH)))
            {
                _lastWasArMode = isArMode;
                _lastArOffsetY = cfg.OverlayArOffsetY;
                SetWindowPos(hwnd, HWND_TOPMOST, targetX, targetY, winW, winH, SWP_NOACTIVATE);
                _lastVisualHash = 0;
            }

            if (!_visible)
            {
                ShowWindow(hwnd, SW_SHOWNOACTIVATE);
                SetWindowPos(hwnd, HWND_TOPMOST, targetX, targetY, winW, winH, SWP_NOACTIVATE);
                _visible = true;
                _lastVisualHash = 0;
            }

            long nowTicks = Environment.TickCount64;
            if (nowTicks - _lastTopmostTicks > 1000)
            {
                _lastTopmostTicks = nowTicks;
                SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            }

            // Sub-pixel hash (0.05 deg resolution = <0.8px on 1920px screen) so square glides with zero stair-stepping!
            int degQ = (int)MathF.Round(GlobalRawMouseTracker.SignedSweepDeg * 20f);
            int ghostQ = (int)MathF.Round(GlobalRawMouseTracker.GhostSignedDeg * 20f);
            int glowQ = (int)MathF.Round(GlobalRawMouseTracker.TargetGlowLevel * 24f);
            int overQ = (int)MathF.Round(GlobalRawMouseTracker.OvershootGlowLevel * 24f);
            int dirQ = GlobalRawMouseTracker.ActiveDirRight == null ? 0 : (GlobalRawMouseTracker.ActiveDirRight.Value ? 1 : -1);
            var hc = new HashCode();
            hc.Add(degQ);
            hc.Add(ghostQ);
            hc.Add(glowQ);
            hc.Add(overQ);
            hc.Add(dirQ);
            hc.Add(winW);
            hc.Add(winH);
            hc.Add(cfg.OverlayGuideVisualMode);
            hc.Add(cfg.OverlayLightTheme);
            hc.Add(cfg.OverlayGuideGlowColorIndex);
            hc.Add((int)(cfg.OverlayGuideIdleOpacity * 100));
            hc.Add((int)(cfg.OverlayGuideActiveOpacity * 100));
            hc.Add((int)(GlobalRawMouseTracker.CurrentTargetDeg * 10));
            hc.Add((int)(cfg.OverlayGuideToleranceDeg * 10));
            hc.Add(cfg.OverlayGuideShowDegText);
            hc.Add(effectiveClickThrough);
            hc.Add(cfg.OverlayGuideShowOvershoot);
            hc.Add(cfg.OverlayGuideGhostPacer);
            hc.Add(cfg.OverlayArFovMode);
            hc.Add(cfg.OverlayArBoxSize);
            hc.Add(cfg.OverlayArBorderThickness);
            hc.Add(cfg.OverlayArBoxStyle);
            hc.Add(cfg.OverlayArOutline);
            hc.Add(cfg.OverlayArTetherLine);
            hc.Add(cfg.OverlayArGhostSize);
            hc.Add(cfg.OverlayArOffsetY);
            int visualHash = hc.ToHashCode();

            if (visualHash == _lastVisualHash && _lastWinW == winW && _lastWinH == winH)
                return;

            // High-precision Stopwatch pacing: up to ~240 Hz in AR Mode 2 (4ms), ~120 Hz in bar modes (8ms)
            long swNow = Stopwatch.GetTimestamp();
            double elapsedMs = (swNow - _lastRenderStopwatch) * 1000.0 / Stopwatch.Frequency;
            double minIntervalMs = isArMode ? 3.8 : 7.5;
            if (elapsedMs < minIntervalMs && _lastWinW == winW && _lastWinH == winH)
                return;

            _lastRenderStopwatch = swNow;
            _lastVisualHash = visualHash;
            _lastWinW = winW;
            _lastWinH = winH;

            RenderLayeredBitmap(hwnd, targetX, targetY, winW, winH, isArMode, cfg);
        }

        private static Color GetGlowRgb(AppConfig cfg)
        {
            return cfg.OverlayGuideGlowColorIndex switch
            {
                1 => cfg.OverlayLightTheme ? Color.FromArgb(20, 170, 65) : Color.FromArgb(82, 240, 82),    // Classic Green
                2 => cfg.OverlayLightTheme ? Color.FromArgb(185, 145, 0) : Color.FromArgb(232, 216, 74),   // Classic Yellow
                3 => cfg.OverlayLightTheme ? Color.FromArgb(0, 145, 195) : Color.FromArgb(82, 224, 255),   // Classic Cyan
                4 => cfg.OverlayLightTheme ? Color.FromArgb(200, 32, 32) : Color.FromArgb(255, 72, 72),    // Classic Red
                5 => cfg.OverlayLightTheme ? Color.FromArgb(205, 95, 10) : Color.FromArgb(255, 143, 36),   // Classic Orange
                6 => cfg.OverlayLightTheme ? Color.FromArgb(100, 165, 12) : Color.FromArgb(168, 255, 53),  // Classic Lime
                7 => cfg.OverlayLightTheme ? Color.FromArgb(185, 30, 155) : Color.FromArgb(255, 85, 221),  // Classic Magenta
                _ => cfg.OverlayLightTheme ? Color.FromArgb(18, 20, 24) : Color.FromArgb(245, 247, 252)    // White / Monochrome
            };
        }

        private static void RenderLayeredBitmap(IntPtr hwnd, int targetX, int targetY, int winW, int winH, bool isArMode, AppConfig cfg)
        {
            if (!EnsureDibBuffer(winW, winH) || _backBuffer == null)
                return;

            // Ultra-fast zero-clear of the persistent DIB buffer directly in memory
            unsafe
            {
                new Span<byte>((void*)_dibBits, winW * winH * 4).Clear();
            }

            var bmp = _backBuffer;
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = isArMode ? SmoothingMode.HighSpeed : SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

                bool light = cfg.OverlayLightTheme;
                Color baseRgb = light ? Color.FromArgb(14, 16, 20) : Color.FromArgb(255, 255, 255);
                Color outlineRgb = light ? Color.FromArgb(230, 255, 255, 255) : Color.FromArgb(220, 0, 0, 0);
                Color glowRgb = GetGlowRgb(cfg);
                Color errRgb = light ? Color.FromArgb(215, 28, 28) : Color.FromArgb(255, 58, 58);

                float targetDeg = GlobalRawMouseTracker.CurrentTargetDeg;
                float tolDeg = GlobalRawMouseTracker.TargetToleranceDeg;
                float signedDeg = GlobalRawMouseTracker.SignedSweepDeg;
                float absDeg = MathF.Abs(signedDeg);
                float hitGlow = GlobalRawMouseTracker.TargetGlowLevel;
                float overGlow = cfg.OverlayGuideShowOvershoot ? GlobalRawMouseTracker.OvershootGlowLevel : 0f;

                float idleOp = Math.Clamp(cfg.OverlayGuideIdleOpacity, 0f, 0.65f);
                float activeOp = Math.Clamp(cfg.OverlayGuideActiveOpacity, 0.40f, 1.0f);

                if (isArMode)
                {
                    // =========================================================================
                    // MODE 2: HIGH-CONTRAST OUTLINED AR TARGET SQUARE + SUBTLE GHOST DOT
                    // Zero-copy persistent DIB rendering at up to 240Hz with CS2 crosshair-style
                    // dark/light contrast outline so it NEVER gets lost on bright or dark maps!
                    // =========================================================================
                    if (GlobalRawMouseTracker.ActiveDirRight != null)
                    {
                        float tanHalfFov = cfg.OverlayArFovMode switch
                        {
                            1 => 1.0f,        // 4:3 Stretched (90 deg hFOV)
                            2 => 1.2f,        // 16:10 (100.39 deg hFOV)
                            _ => 4.0f / 3.0f  // 16:9 Native (106.26 deg hFOV)
                        };
                        float focalPx = (winW * 0.5f) / tanHalfFov;
                        float cx = winW * 0.5f;
                        float cy = winH * 0.5f;

                        int boxSz = Math.Clamp(cfg.OverlayArBoxSize, 12, 80);
                        int thick = Math.Clamp(cfg.OverlayArBorderThickness, 1, 6);
                        int boxStyle = Math.Clamp(cfg.OverlayArBoxStyle, 0, 2);
                        bool drawOutline = cfg.OverlayArOutline;

                        // Symmetrically clamp displacement angle to [-TargetDeg .. +TargetDeg] AND visible screen bounds
                        // so the square NEVER leaves the screen even during a sharp turn!
                        float targetSign = GlobalRawMouseTracker.ActiveDirRight.Value ? 1f : -1f;
                        float maxAngleClamp = Math.Clamp(targetDeg, 10f, 52f);
                        float remDeg = Math.Clamp(targetSign * targetDeg - signedDeg, -maxAngleClamp, maxAngleClamp);

                        float minX = boxSz * 0.5f + thick + 6f;
                        float maxX = winW - boxSz * 0.5f - thick - 6f;
                        float boxCenterX = Math.Clamp(cx + focalPx * MathF.Tan(remDeg * MathF.PI / 180f), minX, maxX);

                        int bx = (int)MathF.Round(boxCenterX - boxSz * 0.5f);
                        int by = (int)MathF.Round(cy - boxSz * 0.5f);

                        bool isHit = GlobalRawMouseTracker.IsInTargetZone;
                        bool isOver = GlobalRawMouseTracker.IsOvershoot && cfg.OverlayGuideShowOvershoot;

                        Color sqRgb = isOver ? errRgb : (isHit ? glowRgb : baseRgb);
                        byte sqAlpha = (byte)Math.Clamp((int)(255 * activeOp), 140, 255);
                        byte outAlpha = (byte)Math.Clamp((int)(230 * activeOp), 120, 240);

                        // Subtle 1px lead hairline connecting crosshair edge -> square edge so peripheral vision NEVER loses the square!
                        if (cfg.OverlayArTetherLine)
                        {
                            float dxBox = boxCenterX - cx;
                            float deadZone = 14f;
                            float halfBox = boxSz * 0.5f + thick + 2f;
                            if (MathF.Abs(dxBox) > deadZone + halfBox + 4f)
                            {
                                float dirS = dxBox > 0f ? 1f : -1f;
                                float lx0 = cx + dirS * deadZone;
                                float lx1 = boxCenterX - dirS * halfBox;
                                byte tAlpha = (byte)Math.Clamp((int)(135 * activeOp), 70, 165);
                                if (drawOutline)
                                {
                                    using var tOut = new Pen(Color.FromArgb((byte)(tAlpha * 0.7f), outlineRgb), 3.0f);
                                    g.DrawLine(tOut, lx0, cy, lx1, cy);
                                }
                                using var tPen = new Pen(Color.FromArgb(tAlpha, sqRgb), 1.0f);
                                g.DrawLine(tPen, lx0, cy, lx1, cy);
                            }
                        }

                        // Optional fill (Style 2 = Filled always, or vivid brief hit-flash when reaching crosshair!)
                        if (boxStyle == 2)
                        {
                            byte fillA = (byte)Math.Clamp((int)((isHit || hitGlow > 0.25f ? 120 : 62) * activeOp), 25, 155);
                            using var fillB = new SolidBrush(Color.FromArgb(fillA, sqRgb));
                            g.FillRectangle(fillB, bx, by, boxSz, boxSz);
                        }
                        else if (isHit || hitGlow > 0.20f)
                        {
                            float pulse = MathF.Max(isHit ? 1.0f : 0f, hitGlow);
                            using var hitFill = new SolidBrush(Color.FromArgb((byte)Math.Clamp((int)(62 * pulse * activeOp), 16, 85), glowRgb));
                            g.FillRectangle(hitFill, bx + thick, by + thick, Math.Max(2, boxSz - thick * 2), Math.Max(2, boxSz - thick * 2));
                        }

                        if (boxStyle == 1)
                        {
                            // Style 1: Minimalist Tactical Corner Brackets
                            int cLen = Math.Clamp((int)(boxSz * 0.32f), 5, 24);
                            void DrawCorners(Pen pen, int ox, int oy, int sz, int len)
                            {
                                int rX = ox + sz, bY = oy + sz;
                                g.DrawLine(pen, ox, oy, ox + len, oy);
                                g.DrawLine(pen, ox, oy, ox, oy + len);
                                g.DrawLine(pen, rX - len, oy, rX, oy);
                                g.DrawLine(pen, rX, oy, rX, oy + len);
                                g.DrawLine(pen, ox, bY, ox + len, bY);
                                g.DrawLine(pen, ox, bY - len, ox, bY);
                                g.DrawLine(pen, rX - len, bY, rX, bY);
                                g.DrawLine(pen, rX, bY - len, rX, bY);
                            }

                            if (drawOutline)
                            {
                                using var outPen = new Pen(Color.FromArgb(outAlpha, outlineRgb), thick + 2f)
                                {
                                    StartCap = LineCap.Square, EndCap = LineCap.Square
                                };
                                DrawCorners(outPen, bx, by, boxSz, cLen);
                            }
                            using var mainPen = new Pen(Color.FromArgb(sqAlpha, sqRgb), thick)
                            {
                                StartCap = LineCap.Square, EndCap = LineCap.Square
                            };
                            DrawCorners(mainPen, bx, by, boxSz, cLen);
                        }
                        else
                        {
                            // Style 0 (Full Hollow Square) & Style 2 (Filled Square Border)
                            if (drawOutline)
                            {
                                using var outPen = new Pen(Color.FromArgb(outAlpha, outlineRgb), thick + 2f);
                                g.DrawRectangle(outPen, bx, by, boxSz, boxSz);
                            }
                            using var sqPen = new Pen(Color.FromArgb(sqAlpha, sqRgb), thick);
                            g.DrawRectangle(sqPen, bx, by, boxSz, boxSz);
                        }

                        // High-visibility Ghost Pacer Diamond/Pointer placed cleanly JUST BELOW the crosshair/square rail
                        // so it is NEVER hidden behind your CS2 crosshair and is effortlessly readable in peripheral vision!
                        if (cfg.OverlayGuideGhostPacer)
                        {
                            g.SmoothingMode = SmoothingMode.AntiAlias;
                            float ghostDeltaDeg = Math.Clamp(GlobalRawMouseTracker.GhostSignedDeg - signedDeg, -maxAngleClamp, maxAngleClamp);
                            float gSz = Math.Clamp(cfg.OverlayArGhostSize, 4, 14);
                            float halfG = gSz * 0.5f;
                            float ghostX = Math.Clamp(cx + focalPx * MathF.Tan(ghostDeltaDeg * MathF.PI / 180f), halfG + 6f, winW - halfG - 6f);
                            float ghostY = Math.Min(winH - halfG - 4f, cy + boxSz * 0.5f + halfG + 5f);

                            bool onPace = MathF.Abs(ghostDeltaDeg) <= MathF.Max(3.5f, tolDeg);
                            Color dotRgb = onPace
                                ? (light ? Color.FromArgb(15, 175, 80) : Color.FromArgb(74, 240, 140))
                                : (light ? Color.FromArgb(0, 145, 200) : Color.FromArgb(88, 210, 255));
                            byte dotAlpha = (byte)Math.Clamp((int)(245 * activeOp), 170, 255);

                            // Crisp upward pointer triangle (points right at the crosshair/rail above it!)
                            PointF[] tri =
                            {
                                new(ghostX, ghostY - halfG),
                                new(ghostX + halfG * 0.95f, ghostY + halfG * 0.85f),
                                new(ghostX - halfG * 0.95f, ghostY + halfG * 0.85f)
                            };
                            if (drawOutline)
                            {
                                using var outPen = new Pen(Color.FromArgb(outAlpha, outlineRgb), 2.4f) { LineJoin = LineJoin.Miter };
                                g.DrawPolygon(outPen, tri);
                            }
                            using var fillBrush = new SolidBrush(Color.FromArgb(dotAlpha, dotRgb));
                            g.FillPolygon(fillBrush, tri);
                        }
                    }
                }
                else
                {
                int glowPad = 14;
                int textHalf = cfg.OverlayGuideShowDegText ? 48 : 0;
                int barX = glowPad + textHalf;
                int barW = Math.Max(60, winW - glowPad * 2 - textHalf * 2);
                int barH = Math.Clamp(cfg.OverlayGuideBarThickness, 4, 24);
                int midY = winH / 2;
                int barY = midY - barH / 2;
                int centerX = barX + barW / 2;

                // Keep tiny hit-test alpha when unlocked so user can always grab & drag even at 0% idle opacity
                if (!cfg.OverlayGuideClickThrough && idleOp < 0.08f)
                {
                    using var dragBrush = new SolidBrush(Color.FromArgb(14, baseRgb));
                    g.FillRectangle(dragBrush, barX - 4, barY - 4, barW + 8, barH + 8);
                }

                if (cfg.OverlayGuideVisualMode == 1)
                {
                    // =========================================================================
                    // MODE 1: GLOW BAR (Dim while idle/turning, BRIGHT GLOW when target reached!)
                    // =========================================================================
                    bool isOver = overGlow > 0.05f && overGlow >= hitGlow;
                    float glowIntensity = isOver ? overGlow : hitGlow;
                    Color activeCol = isOver ? errRgb : glowRgb;

                    // Base dim bar
                    float curOp = idleOp + (activeOp - idleOp) * glowIntensity;
                    byte baseAlpha = (byte)Math.Clamp((int)(255 * curOp), 0, 255);

                    // Soft multi-layer outer glow halo when target reached (or overshoot)
                    if (glowIntensity > 0.04f)
                    {
                        for (int layer = 3; layer >= 1; layer--)
                        {
                            int expand = layer * 3;
                            byte haloA = (byte)Math.Clamp((int)(activeOp * glowIntensity * (75f / layer)), 0, 220);
                            using var haloBrush = new SolidBrush(Color.FromArgb(haloA, activeCol));
                            g.FillRectangle(haloBrush, barX - expand, barY - expand, barW + expand * 2, barH + expand * 2);
                        }
                    }

                    // Main bar body (dim when below target, vivid when target reached)
                    if (baseAlpha > 1)
                    {
                        Color bodyRgb = glowIntensity > 0.05f ? activeCol : baseRgb;
                        using var bodyBrush = new SolidBrush(Color.FromArgb(baseAlpha, bodyRgb));
                        g.FillRectangle(bodyBrush, barX, barY, barW, barH);
                    }

                    // Subtle inner directional progress fill while approaching target (keeps it intuitive without clutter)
                    if (glowIntensity <= 0.05f && absDeg > 0.5f && idleOp > 0.01f)
                    {
                        float progress = Math.Clamp(absDeg / MathF.Max(1f, targetDeg), 0f, 1f);
                        int fillW = (int)(barW * 0.5f * progress);
                        byte progA = (byte)Math.Clamp((int)(255 * MathF.Min(0.55f, idleOp + 0.22f)), 20, 160);
                        using var progBrush = new SolidBrush(Color.FromArgb(progA, baseRgb));
                        if (signedDeg > 0f)
                            g.FillRectangle(progBrush, centerX, barY, Math.Max(1, fillW), barH);
                        else
                            g.FillRectangle(progBrush, centerX - fillW, barY, Math.Max(1, fillW), barH);
                    }

                    // Tiny center notch
                    byte tickA = (byte)Math.Clamp((int)(255 * MathF.Max(0.25f, curOp)), 30, 220);
                    using var tickPen = new Pen(Color.FromArgb(tickA, glowIntensity > 0.1f ? activeCol : baseRgb), 1.2f);
                    g.DrawLine(tickPen, centerX, barY - 2, centerX, barY + barH + 2);

                    // Optional smooth ideal turn-speed Ghost Pacer on Glow Bar
                    if (cfg.OverlayGuideGhostPacer && GlobalRawMouseTracker.ActiveDirRight != null)
                    {
                        float ghostDeg = GlobalRawMouseTracker.GhostSignedDeg;
                        float gRatio = Math.Clamp(ghostDeg / MathF.Max(1f, targetDeg), -1f, 1f);
                        int ghostX = centerX + (int)MathF.Round(gRatio * (barW * 0.5f));
                        bool onPace = MathF.Abs(signedDeg - ghostDeg) <= MathF.Max(3.5f, tolDeg);
                        Color gRgb = onPace
                            ? (light ? Color.FromArgb(15, 175, 80) : Color.FromArgb(65, 245, 130))
                            : (light ? Color.FromArgb(205, 145, 0) : Color.FromArgb(255, 210, 60));
                        int gh = barH + 6;
                        using var gPen = new Pen(Color.FromArgb(235, gRgb), 2.0f);
                        g.DrawLine(gPen, ghostX, midY - gh / 2, ghostX, midY + gh / 2);
                    }
                }
                else
                {
                    // =========================================================================
                    // MODE 0: SLIDER WITH TARGET SQUARES
                    // =========================================================================
                    float maxScaleDeg = MathF.Max(60f, targetDeg + 18f);
                    float halfW = barW * 0.5f;
                    float DegToX(float deg) => centerX + Math.Clamp(deg / maxScaleDeg, -1f, 1f) * halfW;

                    byte railA = (byte)Math.Clamp((int)(255 * MathF.Max(0.25f, idleOp + 0.12f)), 40, 200);
                    using (var railPen = new Pen(Color.FromArgb(railA, baseRgb), 1.4f))
                    {
                        g.DrawLine(railPen, barX, midY, barX + barW, midY);
                        g.DrawLine(railPen, centerX, midY - 5, centerX, midY + 5);
                    }

                    int sqH = Math.Max(10, barH + 4);
                    int sqTop = midY - sqH / 2;

                    float lOuter = DegToX(-(targetDeg + tolDeg));
                    float lInner = DegToX(-(targetDeg - tolDeg));
                    int lSqW = Math.Max(8, (int)(lInner - lOuter));
                    int lSqX = (int)((lOuter + lInner) * 0.5f) - lSqW / 2;

                    float rInner = DegToX(targetDeg - tolDeg);
                    float rOuter = DegToX(targetDeg + tolDeg);
                    int rSqW = Math.Max(8, (int)(rOuter - rInner));
                    int rSqX = (int)((rInner + rOuter) * 0.5f) - rSqW / 2;

                    bool inLeft = signedDeg <= -(targetDeg - tolDeg) && signedDeg >= -(targetDeg + tolDeg);
                    bool inRight = signedDeg >= (targetDeg - tolDeg) && signedDeg <= (targetDeg + tolDeg);
                    bool isOver = absDeg > targetDeg + tolDeg && cfg.OverlayGuideShowOvershoot;

                    byte sqActiveA = (byte)Math.Clamp((int)(220 * activeOp), 80, 245);
                    using var sqPen = new Pen(Color.FromArgb(Math.Max((byte)140, railA), baseRgb), 1.2f);
                    using var sqHitPen = new Pen(Color.FromArgb(sqActiveA, glowRgb), 1.6f);
                    using var sqHitBrush = new SolidBrush(Color.FromArgb((byte)(sqActiveA * 0.65f), glowRgb));

                    if (inLeft) g.FillRectangle(sqHitBrush, lSqX, sqTop, lSqW, sqH);
                    g.DrawRectangle(inLeft ? sqHitPen : sqPen, lSqX, sqTop, lSqW, sqH);

                    if (inRight) g.FillRectangle(sqHitBrush, rSqX, sqTop, rSqW, sqH);
                    g.DrawRectangle(inRight ? sqHitPen : sqPen, rSqX, sqTop, rSqW, sqH);

                    // Optional smooth ideal turn-speed Ghost Pacer bracket
                    if (cfg.OverlayGuideGhostPacer && GlobalRawMouseTracker.ActiveDirRight != null)
                    {
                        float ghostDeg = GlobalRawMouseTracker.GhostSignedDeg;
                        int ghostX = (int)DegToX(ghostDeg);
                        int gHalfW = Math.Max(4, (int)(halfW * 0.045f));
                        bool onPace = MathF.Abs(signedDeg - ghostDeg) <= MathF.Max(3.5f, tolDeg);
                        Color gRgb = onPace
                            ? (light ? Color.FromArgb(15, 175, 80) : Color.FromArgb(65, 245, 130))
                            : (light ? Color.FromArgb(205, 145, 0) : Color.FromArgb(255, 210, 60));
                        using var gFill = new SolidBrush(Color.FromArgb(55, gRgb));
                        using var gPen = new Pen(Color.FromArgb(225, gRgb), 1.4f);
                        g.FillRectangle(gFill, ghostX - gHalfW, sqTop, gHalfW * 2, sqH);
                        g.DrawRectangle(gPen, ghostX - gHalfW, sqTop, gHalfW * 2, sqH);
                    }

                    int curX = (int)DegToX(signedDeg);
                    Color markerCol = isOver ? errRgb : ((inLeft || inRight) ? glowRgb : baseRgb);
                    byte markerA = (byte)Math.Clamp((int)(255 * activeOp), 120, 255);

                    using var trailBrush = new SolidBrush(Color.FromArgb((byte)(markerA * 0.8f), markerCol));
                    if (signedDeg > 0.3f)
                        g.FillRectangle(trailBrush, centerX, midY - 1, Math.Max(1, curX - centerX), 3);
                    else if (signedDeg < -0.3f)
                        g.FillRectangle(trailBrush, curX, midY - 1, Math.Max(1, centerX - curX), 3);

                    int knobH = Math.Max(12, barH + 6);
                    using var knobBrush = new SolidBrush(Color.FromArgb(markerA, markerCol));
                    g.FillRectangle(knobBrush, curX - 1, midY - knobH / 2, 3, knobH);
                }

                // Optional left target & right live degree text
                if (cfg.OverlayGuideShowDegText)
                {
                    _uiFont ??= new Font("Segoe UI", 9.5f, FontStyle.Bold, GraphicsUnit.Point);
                    float glowIntensity = MathF.Max(hitGlow, overGlow);
                    byte txtA = (byte)Math.Clamp((int)(255 * MathF.Max(idleOp + 0.15f, glowIntensity * activeOp)), 55, 250);
                    Color txtCol = overGlow > 0.1f ? errRgb : (hitGlow > 0.1f ? glowRgb : baseRgb);

                    using var leftBrush = new SolidBrush(Color.FromArgb((byte)Math.Clamp((int)(255 * MathF.Max(0.32f, idleOp + 0.15f)), 60, 220), baseRgb));
                    using var rightBrush = new SolidBrush(Color.FromArgb(txtA, txtCol));

                    string leftStr = GlobalRawMouseTracker.CurrentPresetLabel;
                    bool showLast = absDeg < 1.0f && GlobalRawMouseTracker.LastCompletedAnim > 0.05f;
                    float dispDeg = showLast ? GlobalRawMouseTracker.LastCompletedDeg : absDeg;
                    string rightStr = $"{dispDeg:F0}°";

                    var leftSz = g.MeasureString(leftStr, _uiFont);
                    var rightSz = g.MeasureString(rightStr, _uiFont);

                    g.DrawString(leftStr, _uiFont, leftBrush, Math.Max(2, barX - leftSz.Width - 6), midY - leftSz.Height / 2f);
                    g.DrawString(rightStr, _uiFont, rightBrush, barX + barW + 6, midY - rightSz.Height / 2f);
                }
                }
            }

            // Direct zero-copy push from persistent DIB DC to Win32 Layered Window!
            try
            {
                int dstX = targetX, dstY = targetY;
                if (!isArMode && GetWindowRect(hwnd, out RECT curRc))
                {
                    dstX = curRc.Left;
                    dstY = curRc.Top;
                }
                POINT ptDst = new() { x = dstX, y = dstY };
                SIZE sz = new() { cx = winW, cy = winH };
                POINT ptSrc = new() { x = 0, y = 0 };
                BLENDFUNCTION blend = new()
                {
                    BlendOp = AC_SRC_OVER,
                    BlendFlags = 0,
                    SourceConstantAlpha = 255,
                    AlphaFormat = AC_SRC_ALPHA
                };
                UpdateLayeredWindow(hwnd, _dibScreenDc, ref ptDst, ref sz, _dibMemDc, ref ptSrc, 0, ref blend, ULW_ALPHA);
            }
            catch { }
        }

        public static void Dispose()
        {
            _visible = false;
            try { ReleaseDibBuffer(); } catch { }
            try
            {
                _uiFont?.Dispose();
                _uiFont = null;
            }
            catch { }
            try
            {
                _window?.DestroyHandle();
                _window = null;
            }
            catch { }
        }
    }
}
