using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using LJTrainer.UI;

namespace LJTrainer.Core
{
    /// <summary>
    /// Independent, freely draggable, per-pixel transparent Win32 layered topmost window for the Mini Overlay.
    /// Runs SIMULTANEOUSLY alongside the Main Window (Settings / Trainer / Profile) and while minimized to tray,
    /// so every adjustment in Settings (scale slider, theme, trajectory mode, LJ fault highlighting, width guide)
    /// is visible live in real time without closing or morphing the main window.
    /// </summary>
    public static class MiniConsoleOverlayWindow
    {
        private const int GWL_EXSTYLE = -20;
        private const int WS_POPUP = unchecked((int)0x80000000);
        private const int WS_EX_LAYERED = 0x00080000;
        private const int WS_EX_TOPMOST = 0x00000008;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;

        private const int WM_NCHITTEST = 0x0084;
        private const int WM_LBUTTONDOWN = 0x0201;
        private const int WM_EXITSIZEMOVE = 0x0232;
        private const int WM_MOUSEACTIVATE = 0x0021;
        private const int MA_NOACTIVATE = 3;
        private const int HTCLIENT = 1;
        private const int HTCAPTION = 2;

        private const int SW_SHOWNOACTIVATE = 4;
        private const int SW_HIDE = 0;

        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOACTIVATE = 0x0010;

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

        private sealed class MiniLayeredForm : Form
        {
            public Rectangle BtnCloseRect;
            public Rectangle BtnThemeRect;
            public Rectangle BtnPrevRect;
            public Rectangle BtnNextRect;
            public Rectangle BtnPresetRect;

            public MiniLayeredForm()
            {
                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                StartPosition = FormStartPosition.Manual;
                TopMost = true;
                Text = "LJTrainer_MiniOverlay";
            }

            protected override bool ShowWithoutActivation => true;

            protected override CreateParams CreateParams
            {
                get
                {
                    var cp = base.CreateParams;
                    cp.Style = WS_POPUP;
                    cp.ExStyle |= WS_EX_LAYERED | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
                    return cp;
                }
            }

            private bool IsOverInteractiveButton(Point clientPt)
            {
                return BtnCloseRect.Contains(clientPt) ||
                       BtnThemeRect.Contains(clientPt) ||
                       BtnPrevRect.Contains(clientPt) ||
                       BtnNextRect.Contains(clientPt) ||
                       BtnPresetRect.Contains(clientPt);
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == WM_MOUSEACTIVATE)
                {
                    m.Result = (IntPtr)MA_NOACTIVATE;
                    return;
                }

                if (m.Msg == WM_NCHITTEST)
                {
                    int sx = (short)(m.LParam.ToInt64() & 0xFFFF);
                    int sy = (short)((m.LParam.ToInt64() >> 16) & 0xFFFF);
                    Point cPt = PointToClient(new Point(sx, sy));
                    m.Result = IsOverInteractiveButton(cPt) ? (IntPtr)HTCLIENT : (IntPtr)HTCAPTION;
                    return;
                }

                if (m.Msg == WM_LBUTTONDOWN)
                {
                    int cx = (short)(m.LParam.ToInt64() & 0xFFFF);
                    int cy = (short)((m.LParam.ToInt64() >> 16) & 0xFFFF);
                    Point pt = new(cx, cy);

                    if (BtnCloseRect.Contains(pt))
                    {
                        WindowOverlayManager.SetMiniOverlay(false);
                        return;
                    }
                    if (BtnThemeRect.Contains(pt))
                    {
                        AppConfig.Instance.OverlayLightTheme = !AppConfig.Instance.OverlayLightTheme;
                        AppConfig.Save();
                        InvalidateRender();
                        return;
                    }
                    if (BtnPrevRect.Contains(pt))
                    {
                        MiniConsoleOverlayView.StepSelectedJump(+1);
                        InvalidateRender();
                        return;
                    }
                    if (BtnNextRect.Contains(pt))
                    {
                        MiniConsoleOverlayView.StepSelectedJump(-1);
                        InvalidateRender();
                        return;
                    }
                    if (BtnPresetRect.Contains(pt))
                    {
                        GlobalRawMouseTracker.CyclePreset();
                        InvalidateRender();
                        return;
                    }
                }

                if (m.Msg == WM_EXITSIZEMOVE)
                {
                    if (IsHandleCreated && GetWindowRect(Handle, out var rect))
                    {
                        var cfg = AppConfig.Instance;
                        cfg.MiniWindowX = rect.Left;
                        cfg.MiniWindowY = rect.Top;
                        AppConfig.Save();
                    }
                }

                base.WndProc(ref m);
            }
        }

        private static MiniLayeredForm? _form;
        // Persistent zero-copy 32bpp DIBSection surface (eliminates per-frame GetHbitmap() + GDI leaks)
        private static IntPtr _memDc = IntPtr.Zero;
        private static IntPtr _hDib = IntPtr.Zero;
        private static IntPtr _oldBitmap = IntPtr.Zero;
        private static IntPtr _dibBits = IntPtr.Zero;
        private static Bitmap? _dibBitmap;
        private static int _bufW = 0;
        private static int _bufH = 0;

        // Cached fonts rebuilt only when MiniOverlayScale changes
        private static int _cachedScaleKey = -1;
        private static Font? _fHead;
        private static Font? _fRow;
        private static Font? _fSmall;
        private static Font? _fBig;
        private static Font? _fTrajNum;

        private static bool _visible = false;
        private static int _lastRenderHash = 0;
        private static long _lastTopmostTicks = 0;
        private static long _lastRenderTicks = 0;

        private static void EnsureFonts(float scale)
        {
            int key = (int)MathF.Round(scale * 100f);
            if (_cachedScaleKey == key && _fHead != null && _fRow != null && _fSmall != null && _fBig != null && _fTrajNum != null)
                return;

            DisposeFonts();
            float hudHeadSz  = Math.Clamp(MathF.Round(11.5f * scale), 9.5f, 18f);
            float hudRowSz   = Math.Clamp(MathF.Round(14.5f * scale), 11.5f, 22f);
            float hudSmallSz = Math.Clamp(MathF.Round(14.5f * scale), 11.5f, 22f);
            float hudBigSz   = Math.Clamp(MathF.Round(19.5f * scale), 14.5f, 29f);
            float trajNumSz  = Math.Clamp(10.5f * scale, 9f, 15f);

            _fHead    = new Font("Consolas", hudHeadSz,  FontStyle.Bold, GraphicsUnit.Pixel);
            _fRow     = new Font("Consolas", hudRowSz,   FontStyle.Bold, GraphicsUnit.Pixel);
            _fSmall   = new Font("Consolas", hudSmallSz, FontStyle.Bold, GraphicsUnit.Pixel);
            _fBig     = new Font("Consolas", hudBigSz,   FontStyle.Bold, GraphicsUnit.Pixel);
            _fTrajNum = new Font("Consolas", trajNumSz,  FontStyle.Bold, GraphicsUnit.Pixel);
            _cachedScaleKey = key;
        }

        private static void DisposeFonts()
        {
            _fHead?.Dispose();    _fHead = null;
            _fRow?.Dispose();     _fRow = null;
            _fSmall?.Dispose();   _fSmall = null;
            _fBig?.Dispose();     _fBig = null;
            _fTrajNum?.Dispose(); _fTrajNum = null;
            _cachedScaleKey = -1;
        }

        private static bool EnsureDibSurface(int w, int h)
        {
            if (_dibBitmap != null && _memDc != IntPtr.Zero && _hDib != IntPtr.Zero && _bufW == w && _bufH == h)
                return true;

            DisposeDibSurface();

            IntPtr screenDc = GetDC(IntPtr.Zero);
            try
            {
                _memDc = CreateCompatibleDC(screenDc);
                if (_memDc == IntPtr.Zero) return false;

                var bmi = new BITMAPINFO
                {
                    bmiHeader = new BITMAPINFOHEADER
                    {
                        biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                        biWidth = w,
                        biHeight = -h, // top-down DIB for direct GDI+ wrapping
                        biPlanes = 1,
                        biBitCount = 32,
                        biCompression = 0 // BI_RGB
                    }
                };

                _hDib = CreateDIBSection(_memDc, ref bmi, 0, out _dibBits, IntPtr.Zero, 0);
                if (_hDib == IntPtr.Zero || _dibBits == IntPtr.Zero)
                {
                    DisposeDibSurface();
                    return false;
                }

                _oldBitmap = SelectObject(_memDc, _hDib);
                _dibBitmap = new Bitmap(w, h, w * 4, PixelFormat.Format32bppPArgb, _dibBits);
                _bufW = w;
                _bufH = h;
                return true;
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        private static void DisposeDibSurface()
        {
            _dibBitmap?.Dispose();
            _dibBitmap = null;
            if (_memDc != IntPtr.Zero)
            {
                if (_oldBitmap != IntPtr.Zero)
                {
                    SelectObject(_memDc, _oldBitmap);
                    _oldBitmap = IntPtr.Zero;
                }
                if (_hDib != IntPtr.Zero)
                {
                    DeleteObject(_hDib);
                    _hDib = IntPtr.Zero;
                }
                DeleteDC(_memDc);
                _memDc = IntPtr.Zero;
            }
            _dibBits = IntPtr.Zero;
            _bufW = 0;
            _bufH = 0;
        }

        public static void InvalidateRender() => _lastRenderHash = 0;

        public static bool IsShouldBeVisible() => AppConfig.Instance.IsMiniOverlayMode;

        public static void SyncAndRender()
        {
            try
            {
                bool shouldShow = IsShouldBeVisible();
                if (!shouldShow)
                {
                    if (_form != null && _visible)
                    {
                        ShowWindow(_form.Handle, SW_HIDE);
                        _visible = false;
                    }
                    if (_dibBitmap != null)
                        DisposeDibSurface();
                    return;
                }

                var cfg = AppConfig.Instance;
                int winW = Math.Clamp(cfg.MiniWindowW, 160, 900);
                int winH = Math.Clamp(cfg.MiniWindowH, 120, 620);

                EnsureFormCreated(winW, winH, cfg);
                if (_form == null || !_form.IsHandleCreated) return;

                if (!_visible)
                {
                    ShowWindow(_form.Handle, SW_SHOWNOACTIVATE);
                    SetWindowPos(_form.Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
                    _visible = true;
                    _lastRenderHash = 0;
                }

                long nowTicks = Environment.TickCount64;
                if (nowTicks - _lastTopmostTicks > 1100)
                {
                    _lastTopmostTicks = nowTicks;
                    SetWindowPos(_form.Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
                }

                var recent = UserProfile.Instance.Cybershoke.RecentJumps;
                CS2ConsoleEvent? activeJump = null;
                int offset = 0;
                if (recent.Count > 0)
                {
                    offset = Math.Clamp(MiniConsoleOverlayView.SelectedJumpOffset, 0, recent.Count - 1);
                    activeJump = recent[offset];
                }

                bool showEmbeddedGuide = cfg.OverlayGuideEnabled && !cfg.OverlayGuideDetached && cfg.OverlayGuideVisualMode != 2;

                var hc = new HashCode();
                hc.Add(winW);
                hc.Add(winH);
                hc.Add((int)MathF.Round(cfg.MiniOverlayScale * 100f));
                hc.Add(cfg.OverlayLightTheme);
                hc.Add(cfg.OverlayTrajectoryMode);
                hc.Add(cfg.OverlayLjFaultHighlight);
                hc.Add(showEmbeddedGuide);
                hc.Add(recent.Count);
                hc.Add(offset);
                if (activeJump != null)
                {
                    hc.Add(activeJump.Distance);
                    hc.Add(activeJump.PreSpeed);
                    hc.Add(activeJump.Airpath);
                    hc.Add(activeJump.AvgGainEff);
                    hc.Add(activeJump.Strafes);
                    hc.Add(activeJump.StrafeBreakdown?.Count ?? 0);
                }
                if (showEmbeddedGuide)
                {
                    hc.Add(cfg.OverlayGuideVisualMode);
                    hc.Add(cfg.OverlayGuideGlowColorIndex);
                    hc.Add(cfg.OverlayGuideShowDegText);
                    hc.Add(cfg.OverlayGuideShowOvershoot);
                    hc.Add(cfg.OverlayGuideGhostPacer);
                    hc.Add((int)(cfg.OverlayGuideIdleOpacity * 100));
                    hc.Add((int)(cfg.OverlayGuideActiveOpacity * 100));
                    hc.Add((int)MathF.Round(GlobalRawMouseTracker.SignedSweepDeg * 4f));
                    hc.Add((int)MathF.Round(GlobalRawMouseTracker.GhostSignedDeg * 4f));
                    hc.Add((int)MathF.Round(GlobalRawMouseTracker.TargetGlowLevel * 20f));
                    hc.Add((int)MathF.Round(GlobalRawMouseTracker.OvershootGlowLevel * 20f));
                    hc.Add((int)(GlobalRawMouseTracker.CurrentTargetDeg * 10f));
                }
                int hash = hc.ToHashCode();

                if (hash == _lastRenderHash && _bufW == winW && _bufH == winH)
                    return;

                // Cap live guide redraws to ~90 Hz while resize/jump updates are instant
                if (nowTicks - _lastRenderTicks < 11 && _bufW == winW && _bufH == winH)
                    return;

                _lastRenderTicks = nowTicks;
                _lastRenderHash = hash;
                RenderAndBlit(winW, winH, cfg, activeJump, recent.Count, offset);
            }
            catch
            {
            }
        }

        private static void EnsureFormCreated(int winW, int winH, AppConfig cfg)
        {
            if (_form != null && !_form.IsDisposed) return;

            _form = new MiniLayeredForm();
            int x = cfg.MiniWindowX;
            int y = cfg.MiniWindowY;
            var vScreen = SystemInformation.VirtualScreen;
            if (x == int.MinValue || y == int.MinValue ||
                x < vScreen.Left - 50 || x > vScreen.Right - 40 ||
                y < vScreen.Top - 50 || y > vScreen.Bottom - 40)
            {
                var prim = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
                x = prim.Left + 24;
                y = prim.Top + 24;
                cfg.MiniWindowX = x;
                cfg.MiniWindowY = y;
            }

            _form.Bounds = new Rectangle(x, y, winW, winH);
            _ = _form.Handle;
        }

        private static float MeasureWidth(Graphics g, string text, Font font)
        {
            if (string.IsNullOrEmpty(text)) return 0f;
            return g.MeasureString(text, font, 1000, StringFormat.GenericTypographic).Width;
        }

        private static void DrawStr(Graphics g, string text, Font font, Brush brush, float x, float y)
        {
            g.DrawString(text, font, brush, x, y, StringFormat.GenericTypographic);
        }

        private static void RenderAndBlit(int winW, int winH, AppConfig cfg, CS2ConsoleEvent? activeJump, int totalJumps, int offset)
        {
            if (_form == null || !_form.IsHandleCreated) return;
            if (!EnsureDibSurface(winW, winH) || _dibBitmap == null || _memDc == IntPtr.Zero) return;

            float scale = Math.Clamp(cfg.MiniOverlayScale, 0.65f, 1.60f);
            bool light = cfg.OverlayLightTheme;

            Color ink = light ? Color.FromArgb(255, 10, 12, 14) : Color.FromArgb(255, 255, 255, 255);
            Color axisDot = light ? Color.FromArgb(80, 10, 12, 14) : Color.FromArgb(80, 255, 255, 255);
            Color errCol = light ? Color.FromArgb(255, 210, 18, 18) : Color.FromArgb(255, 255, 64, 64);

            EnsureFonts(scale);
            Font fHead  = _fHead!;
            Font fRow   = _fRow!;
            Font fSmall = _fSmall!;
            Font fBig   = _fBig!;
            float hudHeadSz  = fHead.Size;
            float hudSmallSz = fSmall.Size;
            float hudBigSz   = fBig.Size;

            using var bInk   = new SolidBrush(ink);
            using var bErr   = new SolidBrush(errCol);

            _form.BtnCloseRect = Rectangle.Empty;
            _form.BtnThemeRect = Rectangle.Empty;
            _form.BtnPrevRect = Rectangle.Empty;
            _form.BtnNextRect = Rectangle.Empty;
            _form.BtnPresetRect = Rectangle.Empty;

            using (var g = Graphics.FromImage(_dibBitmap))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);

                // Tiny 1-alpha hit layer so user can grab & drag overlay from anywhere cleanly
                using (var hitB = new SolidBrush(Color.FromArgb(1, 0, 0, 0)))
                {
                    g.FillRectangle(hitB, 0, 0, winW, winH);
                }

                int pad = 2;
                int row1H = (int)MathF.Ceiling(hudBigSz) + 1;

                int strafeCount = activeJump != null
                    ? Math.Clamp(Math.Max(activeJump.Strafes, activeJump.StrafeBreakdown?.Count ?? 0), 1, 16)
                    : 0;
                bool[] strafeDirs = activeJump != null
                    ? CS2ConsoleWatcher.ResolveStrafeDirections(activeJump, strafeCount)
                    : Array.Empty<bool>();

                LongJumpFaultReport ljFaults = (cfg.OverlayLjFaultHighlight && activeJump != null)
                    ? LongJumpAnalyzer.Analyze(activeJump, strafeCount)
                    : LongJumpFaultReport.Empty;

                // =====================================================================
                // ROW 1: [DISTANCE STR SYNC PRE] ................. [< 1/N >] [DK/LT] [X]
                // =====================================================================
                int curRightX = winW - pad;
                int btnGap = 2;
                int btnSmallW = Math.Max(14, (int)(15 * scale));

                int closeW = Math.Max(15, (int)(17 * scale));
                curRightX -= closeW;
                _form.BtnCloseRect = new Rectangle(curRightX, pad, closeW, row1H);
                DrawCenteredText(g, "X", fSmall, bInk, _form.BtnCloseRect);
                curRightX -= btnGap;

                string themeLbl = light ? "LT" : "DK";
                int themeW = Math.Max((int)MathF.Ceiling(MeasureWidth(g, themeLbl, fHead)) + 4, (int)(18 * scale));
                curRightX -= themeW;
                _form.BtnThemeRect = new Rectangle(curRightX, pad, themeW, row1H);
                DrawCenteredText(g, themeLbl, fHead, bInk, _form.BtnThemeRect);
                curRightX -= btnGap;

                if (totalJumps > 1)
                {
                    int nextX = curRightX - btnSmallW;
                    _form.BtnNextRect = new Rectangle(nextX, pad, btnSmallW, row1H);
                    DrawCenteredText(g, ">", fSmall, bInk, _form.BtnNextRect);

                    string navLbl = $"{offset + 1}/{totalJumps}";
                    int navW = (int)MathF.Ceiling(MeasureWidth(g, navLbl, fHead)) + 2;
                    int navX = nextX - navW;
                    DrawCenteredText(g, navLbl, fHead, bInk, new Rectangle(navX, pad, navW, row1H));

                    int prevX = navX - btnSmallW;
                    _form.BtnPrevRect = new Rectangle(prevX, pad, btnSmallW, row1H);
                    DrawCenteredText(g, "<", fSmall, bInk, _form.BtnPrevRect);
                    curRightX = prevX - btnGap;
                }

                if (activeJump != null)
                {
                    float hx = pad;
                    float hGap = MathF.Max(4f, 5f * scale);
                    string distStr = $"{activeJump.Distance:F2}u";
                    DrawStr(g, distStr, fBig, bInk, hx, pad);
                    hx += MeasureWidth(g, distStr, fBig) + hGap;

                    float subY = pad + (row1H - hudSmallSz) * 0.5f;
                    string midStr = $"{strafeCount}s {activeJump.Sync:F0}%";
                    if (hx + MeasureWidth(g, midStr, fSmall) < curRightX - 2)
                    {
                        DrawStr(g, midStr, fSmall, bInk, hx, subY);
                        hx += MeasureWidth(g, midStr, fSmall) + hGap;
                    }

                    if (activeJump.PreSpeed > 0f)
                    {
                        string preStr = $"PRE {activeJump.PreSpeed:F0}";
                        if (hx + MeasureWidth(g, preStr, fSmall) < curRightX - 2)
                        {
                            DrawStr(g, preStr, fSmall, ljFaults.PreRed ? bErr : bInk, hx, subY);
                        }
                    }
                }
                else
                {
                    DrawStr(g, "CS2 -condebug", fSmall, bInk, pad, pad + 2);
                }

                // =====================================================================
                // ROW 2: PROMINENT KEY METRICS (AP, EFF, MAX, H)
                // =====================================================================
                int row2Y = pad + row1H + 2;
                int row2H = activeJump != null ? ((int)MathF.Ceiling(hudSmallSz) + 1) : 0;

                if (activeJump != null)
                {
                    float mx = pad;
                    float mGap = MathF.Max(5f, 6f * scale);

                    void DrawMetric(string txt, bool isRed)
                    {
                        float tw = MeasureWidth(g, txt, fSmall);
                        if (mx + tw > winW - pad) return;
                        DrawStr(g, txt, fSmall, isRed ? bErr : bInk, mx, row2Y);
                        mx += tw + mGap;
                    }

                    if (activeJump.Airpath > 1.0f)
                        DrawMetric($"AP {activeJump.Airpath:F3}", ljFaults.ApRed);
                    if (activeJump.AvgGainEff > 0f)
                        DrawMetric($"EFF {activeJump.AvgGainEff:F0}%", ljFaults.EffRed);
                    if (activeJump.MaxSpeed > 0f)
                        DrawMetric($"MAX {activeJump.MaxSpeed:F0}", false);
                    if (activeJump.Height > 0f)
                        DrawMetric($"H {activeJump.Height:F1}", ljFaults.HeightRed);
                }

                // =====================================================================
                // BODY: Optional Left Trajectory + Ultra-Compact CS 1.6 KZ Strafe Table
                // =====================================================================
                bool showEmbeddedTraj = cfg.OverlayTrajectoryMode == 0;
                bool showEmbeddedGuide = cfg.OverlayGuideEnabled && !cfg.OverlayGuideDetached && cfg.OverlayGuideVisualMode != 2;
                bool showComplexNote = !string.IsNullOrEmpty(ljFaults.ComplexNote);

                int noteH = showComplexNote ? ((int)MathF.Ceiling(hudHeadSz) + 2) : 0;
                int guideH = showEmbeddedGuide ? (int)(20 * scale) : 0;
                int guideGap = showEmbeddedGuide ? 2 : 0;

                int bodyY = pad + row1H + (row2H > 0 ? (2 + row2H) : 0) + 2;
                int bodyH = Math.Max(40, winH - bodyY - pad - noteH - guideH - guideGap);

                int leftW = showEmbeddedTraj ? (int)(74 * scale) : 0;
                int rightX = showEmbeddedTraj ? (pad + leftW + 2) : pad;
                int rightW = Math.Max(40, winW - rightX - pad);

                int actualBottomY = bodyY + bodyH;
                if (activeJump != null)
                {
                    int tableUsedH = DrawCompactStrafeTable(g, activeJump, strafeDirs, ljFaults, rightX, bodyY, rightW, bodyH, scale, fRow, fHead, bInk, bErr);
                    actualBottomY = bodyY + tableUsedH;

                    if (showEmbeddedTraj)
                    {
                        int trajH = Math.Clamp(tableUsedH, Math.Min(bodyH, 80), bodyH);
                        DrawCompactTrajectory(g, activeJump, strafeDirs, pad, bodyY, leftW, trajH, scale, ink, axisDot, fHead);
                    }

                    if (showComplexNote)
                    {
                        int ny = Math.Min(winH - pad - guideH - guideGap - (int)hudHeadSz, actualBottomY + 2);
                        DrawStr(g, ljFaults.ComplexNote, fHead, bErr, pad, ny);
                        actualBottomY = ny + (int)MathF.Ceiling(hudHeadSz);
                    }
                }
                else
                {
                    int midY = bodyY + bodyH / 2 - (int)hudSmallSz;
                    string t1 = Loc.T("Waiting for CS2 jump", "Ожидание прыжка в CS2");
                    DrawStr(g, t1, fSmall, bInk, (winW - MeasureWidth(g, t1, fSmall)) * 0.5f, midY);
                    string t2 = Loc.T("Launch option: -condebug", "Параметр запуска: -condebug");
                    DrawStr(g, t2, fHead, bInk, (winW - MeasureWidth(g, t2, fHead)) * 0.5f, midY + hudSmallSz + 4);
                }

                if (showEmbeddedGuide)
                {
                    int guideY = Math.Min(winH - pad - guideH, actualBottomY + 4);
                    DrawEmbeddedWidthGuide(g, pad, guideY, winW - pad * 2, guideH, scale, cfg, ink, axisDot, errCol, fHead, fSmall);
                }
            }

            if (!GetWindowRect(_form.Handle, out var rect))
            {
                rect.Left = cfg.MiniWindowX;
                rect.Top = cfg.MiniWindowY;
            }

            IntPtr screenDc = GetDC(IntPtr.Zero);
            try
            {
                var size = new SIZE { cx = winW, cy = winH };
                var srcPt = new POINT { x = 0, y = 0 };
                var dstPt = new POINT { x = rect.Left, y = rect.Top };
                var blend = new BLENDFUNCTION
                {
                    BlendOp = AC_SRC_OVER,
                    BlendFlags = 0,
                    SourceConstantAlpha = 255,
                    AlphaFormat = AC_SRC_ALPHA
                };

                UpdateLayeredWindow(_form.Handle, screenDc, ref dstPt, ref size, _memDc, ref srcPt, 0, ref blend, ULW_ALPHA);
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        private static void DrawCenteredText(Graphics g, string text, Font font, Brush brush, Rectangle r)
        {
            float w = MeasureWidth(g, text, font);
            float h = font.Size;
            DrawStr(g, text, font, brush, r.X + (r.Width - w) * 0.5f, r.Y + (r.Height - h) * 0.5f);
        }

        private static int DrawCompactStrafeTable(
            Graphics g, CS2ConsoleEvent jmp, bool[] strafeDirs, LongJumpFaultReport ljFaults,
            int dx, int dy, int dw, int dh, float scale, Font fRow, Font fHead, Brush bInk, Brush bErr)
        {
            var breakdown = jmp.StrafeBreakdown;
            int strafeCount = strafeDirs.Length;
            int headH = (int)MathF.Ceiling(fHead.Size);
            int rowFontH = (int)MathF.Ceiling(fRow.Size);
            int availH = Math.Max(rowFontH, dh - (headH + 2));

            Font useRowFont = fRow;
            bool disposeCustomFont = false;
            int rowH = rowFontH + 2;
            if (strafeCount * rowH > availH)
            {
                float shrunk = Math.Clamp((float)availH / Math.Max(1, strafeCount) - 2f, 9.5f, fRow.Size);
                useRowFont = new Font("Consolas", shrunk, FontStyle.Bold, GraphicsUnit.Pixel);
                disposeCustomFont = true;
                rowFontH = (int)MathF.Ceiling(shrunk);
                rowH = rowFontH + 2;
            }

            try
            {
                var cIdx  = new string[strafeCount];
                var cSync = new string[strafeCount];
                var cAir  = new string[strafeCount];
                var cWid  = new string[strafeCount];
                var cGain = new string[strafeCount];
                var cLoss = new string[strafeCount];
                var cErr  = new string[strafeCount];

                float wIdx  = MeasureWidth(g, "#", fHead);
                float wSync = MeasureWidth(g, "SYNC", fHead);
                float wAir  = MeasureWidth(g, "AIR", fHead);
                float wWid  = MeasureWidth(g, "WID", fHead);
                float wGain = MeasureWidth(g, "GAIN", fHead);
                float wLoss = MeasureWidth(g, "LOSS", fHead);
                bool anyErr = false;

                for (int s = 0; s < strafeCount; s++)
                {
                    int sNum = s + 1;
                    string keyChar = strafeDirs[s] ? "D" : "A";
                    float sSync = jmp.Sync, sAir = 100f / strafeCount, sWidth = jmp.AvgWidth;
                    float sGain = 0f, sLoss = 0f, sOver = 0f, sBad = 0f, sDead = 0f;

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
                    if (!string.IsNullOrEmpty(errTag)) anyErr = true;

                    wIdx  = MathF.Max(wIdx,  MeasureWidth(g, cIdx[s],  useRowFont));
                    wSync = MathF.Max(wSync, MeasureWidth(g, cSync[s], useRowFont));
                    wAir  = MathF.Max(wAir,  MeasureWidth(g, cAir[s],  useRowFont));
                    wWid  = MathF.Max(wWid,  MeasureWidth(g, cWid[s],  useRowFont));
                    wGain = MathF.Max(wGain, MeasureWidth(g, cGain[s], useRowFont));
                    wLoss = MathF.Max(wLoss, MeasureWidth(g, cLoss[s], useRowFont));
                }

                float colGap = MathF.Max(4f, MathF.Round(4f * scale));
                float colIdxX  = dx;
                float colSyncX = colIdxX  + wIdx  + colGap;
                float colAirX  = colSyncX + wSync + colGap;
                float colWidX  = colAirX  + wAir  + colGap;
                float colGainX = colWidX  + wWid  + colGap;
                float colLossX = colGainX + wGain + colGap;
                float colErrX  = colLossX + wLoss + colGap;

                int py = dy;
                DrawStr(g, "#",    fHead, bInk, colIdxX,  py);
                DrawStr(g, "SYNC", fHead, bInk, colSyncX, py);
                DrawStr(g, "AIR",  fHead, bInk, colAirX,  py);
                DrawStr(g, "WID",  fHead, bInk, colWidX,  py);
                DrawStr(g, "GAIN", fHead, bInk, colGainX, py);
                DrawStr(g, "LOSS", fHead, bInk, colLossX, py);
                if (anyErr) DrawStr(g, "ERR", fHead, bInk, colErrX, py);
                py += headH + 2;

                for (int s = 0; s < strafeCount; s++)
                {
                    if (py + rowFontH > dy + dh + 1) break;
                    StrafeFaultCells sf = (s < ljFaults.StrafeFlags.Length) ? ljFaults.StrafeFlags[s] : StrafeFaultCells.None;

                    DrawStr(g, cIdx[s],  useRowFont, bInk, colIdxX,  py);
                    DrawStr(g, cSync[s], useRowFont, (sf & StrafeFaultCells.Sync) != 0 ? bErr : bInk, colSyncX, py);
                    DrawStr(g, cAir[s],  useRowFont, (sf & StrafeFaultCells.Air)  != 0 ? bErr : bInk, colAirX,  py);
                    DrawStr(g, cWid[s],  useRowFont, (sf & StrafeFaultCells.Wid)  != 0 ? bErr : bInk, colWidX,  py);
                    DrawStr(g, cGain[s], useRowFont, (sf & StrafeFaultCells.Gain) != 0 ? bErr : bInk, colGainX, py);
                    DrawStr(g, cLoss[s], useRowFont, (sf & StrafeFaultCells.Loss) != 0 ? bErr : bInk, colLossX, py);
                    if (anyErr && !string.IsNullOrEmpty(cErr[s]))
                        DrawStr(g, cErr[s], useRowFont, (sf & StrafeFaultCells.Err) != 0 ? bErr : bInk, colErrX, py);

                    py += rowH;
                }

                return Math.Max(headH + 2, py - dy);
            }
            finally
            {
                if (disposeCustomFont) useRowFont.Dispose();
            }
        }

        private static void DrawCompactTrajectory(
            Graphics g, CS2ConsoleEvent jmp, bool[] strafeDirs,
            int cx, int cy, int cw, int ch, float scale, Color ink, Color axisDot, Font fHead)
        {
            var points = MiniConsoleOverlayView.GenerateFlightPath(jmp, strafeDirs);
            int originY = cy + ch - 5;
            int targetY = cy + 5;
            if (originY <= targetY + 12) originY = targetY + 12;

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
            float usableW = MathF.Max(18f, cw - 18f * scale);
            float pxPerUnitX = Math.Clamp(usableW / spanX, 0.20f, 8.0f);
            float centerX = cx + cw * 0.5f;

            float MapX(float wx) => Math.Clamp(centerX + (wx - midX) * pxPerUnitX, cx + 2f, cx + cw - 2f);
            float MapY(float wy) => Math.Clamp(originY - wy * pxPerUnitY, targetY, originY);

            float axisX = MapX(0f);
            using (var axisPen = new Pen(axisDot, 1f) { DashPattern = new[] { 3f, 7f } })
            {
                g.DrawLine(axisPen, axisX, originY, axisX, targetY);
            }

            using var inkBrush = new SolidBrush(ink);
            g.FillEllipse(inkBrush, axisX - 2.2f, originY - 2.2f, 4.4f, 4.4f);

            if (points.Count >= 2)
            {
                var pts = new PointF[points.Count];
                for (int i = 0; i < points.Count; i++)
                    pts[i] = new PointF(MapX(points[i].Pos.X), MapY(points[i].Pos.Y));

                using var pathPen = new Pen(ink, Math.Clamp(2.1f * scale, 1.6f, 3.0f))
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round,
                    LineJoin = LineJoin.Round
                };
                g.DrawLines(pathPen, pts);

                int curIdx = -1;
                float lastLabelY = float.MaxValue;
                Font numFont = _fTrajNum ?? fHead;

                for (int i = 0; i < points.Count; i++)
                {
                    if (points[i].StrafeIndex != curIdx)
                    {
                        curIdx = points[i].StrafeIndex;
                        float nx = pts[i].X, ny = pts[i].Y;
                        if (MathF.Abs(ny - lastLabelY) < numFont.Size + 1f && curIdx > 0) continue;
                        lastLabelY = ny;

                        string tag = $"{curIdx + 1}";
                        float tw = MeasureWidth(g, tag, numFont);
                        bool isRight = curIdx < strafeDirs.Length ? strafeDirs[curIdx] : (curIdx % 2 == 0);
                        float ox = isRight ? 4f : -(tw + 3f);
                        float tx = Math.Clamp(nx + ox, cx + 1f, cx + cw - tw - 1f);
                        float ty = Math.Clamp(ny - numFont.Size * 0.5f, cy + 1f, originY - numFont.Size);
                        DrawStr(g, tag, numFont, inkBrush, tx, ty);
                    }
                }

                var land = pts[^1];
                g.FillEllipse(inkBrush, land.X - 2.5f, land.Y - 2.5f, 5.0f, 5.0f);

                if (Math.Abs(jmp.Deviation) > 0.05f)
                {
                    string devTag = $"{jmp.Deviation:+0.0;-0.0}u";
                    float dw = MeasureWidth(g, devTag, fHead);
                    float dtx = (land.X + 4f + dw <= cx + cw - 1f)
                        ? (land.X + 4f)
                        : MathF.Max(cx + 1f, land.X - dw - 4f);
                    DrawStr(g, devTag, fHead, inkBrush, dtx, MathF.Max(cy, land.Y - fHead.Size * 0.5f));
                }
            }
        }

        private static Color GetGlowRgb(AppConfig cfg, Color ink)
        {
            return cfg.OverlayGuideGlowColorIndex switch
            {
                1 => cfg.OverlayLightTheme ? Color.FromArgb(20, 170, 65) : Color.FromArgb(82, 240, 82),
                2 => cfg.OverlayLightTheme ? Color.FromArgb(185, 145, 0) : Color.FromArgb(232, 216, 74),
                3 => cfg.OverlayLightTheme ? Color.FromArgb(0, 145, 195) : Color.FromArgb(82, 224, 255),
                4 => cfg.OverlayLightTheme ? Color.FromArgb(200, 32, 32) : Color.FromArgb(255, 72, 72),
                5 => cfg.OverlayLightTheme ? Color.FromArgb(205, 95, 10) : Color.FromArgb(255, 143, 36),
                6 => cfg.OverlayLightTheme ? Color.FromArgb(100, 165, 12) : Color.FromArgb(168, 255, 53),
                7 => cfg.OverlayLightTheme ? Color.FromArgb(185, 30, 155) : Color.FromArgb(255, 85, 221),
                _ => ink
            };
        }

        private static void DrawEmbeddedWidthGuide(
            Graphics g, int x, int y, int w, int h, float scale, AppConfig cfg,
            Color ink, Color axisDot, Color errCol, Font fHead, Font fSmall)
        {
            float targetDeg = GlobalRawMouseTracker.CurrentTargetDeg;
            float tolDeg = GlobalRawMouseTracker.TargetToleranceDeg;
            float signedDeg = GlobalRawMouseTracker.SignedSweepDeg;
            float absDeg = MathF.Abs(signedDeg);
            float hitGlow = GlobalRawMouseTracker.TargetGlowLevel;
            float overGlow = cfg.OverlayGuideShowOvershoot ? GlobalRawMouseTracker.OvershootGlowLevel : 0f;
            Color glowRgb = GetGlowRgb(cfg, ink);

            string presetTxt = GlobalRawMouseTracker.CurrentPresetLabel;
            int presetW = cfg.OverlayGuideShowDegText
                ? Math.Max((int)(34 * scale), (int)MathF.Ceiling(MeasureWidth(g, presetTxt, fHead)) + 4)
                : 0;

            bool showLast = absDeg < 1.0f && GlobalRawMouseTracker.LastCompletedAnim > 0.05f;
            float dispDeg = showLast ? GlobalRawMouseTracker.LastCompletedDeg : absDeg;
            string degTxt = $"{dispDeg:F0}°";
            int rightW = cfg.OverlayGuideShowDegText
                ? Math.Max((int)(28 * scale), (int)MathF.Ceiling(MeasureWidth(g, "88°", fSmall)) + 2)
                : 0;

            if (cfg.OverlayGuideShowDegText && _form != null)
            {
                _form.BtnPresetRect = new Rectangle(x, y, presetW, h);
                using var bInk = new SolidBrush(ink);
                DrawCenteredText(g, presetTxt, fHead, bInk, _form.BtnPresetRect);
            }

            int sideGap = cfg.OverlayGuideShowDegText ? 4 : 0;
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
                Color activeRgb = isOver ? errCol : glowRgb;

                float curOp = idleOp + (activeOp - idleOp) * glowIntensity;
                byte barA = (byte)Math.Clamp((int)(255 * curOp), 0, 255);

                if (glowIntensity > 0.04f)
                {
                    for (int layer = 3; layer >= 1; layer--)
                    {
                        int exp = layer * 2;
                        byte haloA = (byte)Math.Clamp((int)(activeOp * glowIntensity * (75f / layer)), 0, 200);
                        using var hb = new SolidBrush(Color.FromArgb(haloA, activeRgb));
                        g.FillRectangle(hb, trackX - exp, barY - exp, trackW + exp * 2, barH + exp * 2);
                    }
                }

                if (barA > 1)
                {
                    Color bodyRgb = glowIntensity > 0.05f ? activeRgb : ink;
                    using var bb = new SolidBrush(Color.FromArgb(barA, bodyRgb));
                    g.FillRectangle(bb, trackX, barY, trackW, barH);
                }

                if (glowIntensity <= 0.05f && absDeg > 0.5f && idleOp > 0.01f)
                {
                    float progress = Math.Clamp(absDeg / MathF.Max(1f, targetDeg), 0f, 1f);
                    int fillW = (int)(trackW * 0.5f * progress);
                    byte progA = (byte)Math.Clamp((int)(255 * MathF.Min(0.60f, idleOp + 0.25f)), 25, 175);
                    using var pb = new SolidBrush(Color.FromArgb(progA, ink));
                    if (signedDeg > 0f) g.FillRectangle(pb, centerX, barY, Math.Max(1, fillW), barH);
                    else g.FillRectangle(pb, centerX - fillW, barY, Math.Max(1, fillW), barH);
                }

                byte tickA = (byte)Math.Clamp((int)(255 * MathF.Max(0.30f, curOp)), 35, 255);
                using var tp = new Pen(Color.FromArgb(tickA, glowIntensity > 0.1f ? activeRgb : ink), 1.2f);
                g.DrawLine(tp, centerX, barY - 2, centerX, barY + barH + 2);

                if (cfg.OverlayGuideGhostPacer && GlobalRawMouseTracker.ActiveDirRight != null)
                {
                    float ghostDeg = GlobalRawMouseTracker.GhostSignedDeg;
                    float gRatio = Math.Clamp(ghostDeg / MathF.Max(1f, targetDeg), -1f, 1f);
                    int ghostX = centerX + (int)MathF.Round(gRatio * (trackW * 0.5f));
                    bool onPace = MathF.Abs(signedDeg - ghostDeg) <= MathF.Max(3.5f, tolDeg);
                    Color gCol = onPace
                        ? (cfg.OverlayLightTheme ? Color.FromArgb(15, 175, 80) : Color.FromArgb(65, 245, 130))
                        : (cfg.OverlayLightTheme ? Color.FromArgb(205, 145, 0) : Color.FromArgb(255, 210, 60));
                    using var gp = new Pen(Color.FromArgb(235, gCol), 2.0f);
                    g.DrawLine(gp, ghostX, barY - 3, ghostX, barY + barH + 3);
                }
            }
            else
            {
                float maxScaleDeg = MathF.Max(60f, targetDeg + 18f);
                float halfW = trackW * 0.5f;
                float DegToX(float deg) => centerX + Math.Clamp(deg / maxScaleDeg, -1f, 1f) * halfW;

                using (var rp = new Pen(axisDot, 1.2f)) g.DrawLine(rp, trackX, midY, trackX + trackW, midY);
                using (var cp = new Pen(ink, 1.2f)) g.DrawLine(cp, centerX, midY - 4, centerX, midY + 4);

                int sqH = Math.Max(9, (int)(10 * scale));
                int sqTop = midY - sqH / 2;

                float lOuter = DegToX(-(targetDeg + tolDeg)), lInner = DegToX(-(targetDeg - tolDeg));
                int lSqW = Math.Max(7, (int)(lInner - lOuter));
                int lSqX = (int)((lOuter + lInner) * 0.5f) - lSqW / 2;

                float rInner = DegToX(targetDeg - tolDeg), rOuter = DegToX(targetDeg + tolDeg);
                int rSqW = Math.Max(7, (int)(rOuter - rInner));
                int rSqX = (int)((rInner + rOuter) * 0.5f) - rSqW / 2;

                bool inLeft = signedDeg <= -(targetDeg - tolDeg) && signedDeg >= -(targetDeg + tolDeg);
                bool inRight = signedDeg >= (targetDeg - tolDeg) && signedDeg <= (targetDeg + tolDeg);
                bool isOver = absDeg > targetDeg + tolDeg && cfg.OverlayGuideShowOvershoot;

                using var sqFill = new SolidBrush(Color.FromArgb((byte)(170 * activeOp), glowRgb));
                using var sqHitPen = new Pen(glowRgb, 1.4f);
                using var sqPen = new Pen(ink, 1.1f);

                if (inLeft) g.FillRectangle(sqFill, lSqX, sqTop, lSqW, sqH);
                g.DrawRectangle(inLeft ? sqHitPen : sqPen, lSqX, sqTop, lSqW, sqH);
                if (inRight) g.FillRectangle(sqFill, rSqX, sqTop, rSqW, sqH);
                g.DrawRectangle(inRight ? sqHitPen : sqPen, rSqX, sqTop, rSqW, sqH);

                if (cfg.OverlayGuideGhostPacer && GlobalRawMouseTracker.ActiveDirRight != null)
                {
                    float ghostDeg = GlobalRawMouseTracker.GhostSignedDeg;
                    int ghostX = (int)DegToX(ghostDeg);
                    int gHalfW = Math.Max(4, (int)(halfW * 0.045f));
                    bool onPace = MathF.Abs(signedDeg - ghostDeg) <= MathF.Max(3.5f, tolDeg);
                    Color gCol = onPace
                        ? (cfg.OverlayLightTheme ? Color.FromArgb(15, 175, 80) : Color.FromArgb(65, 245, 130))
                        : (cfg.OverlayLightTheme ? Color.FromArgb(205, 145, 0) : Color.FromArgb(255, 210, 60));
                    using var gf = new SolidBrush(Color.FromArgb(55, gCol));
                    using var gp = new Pen(Color.FromArgb(225, gCol), 1.3f);
                    g.FillRectangle(gf, ghostX - gHalfW, sqTop, gHalfW * 2, sqH);
                    g.DrawRectangle(gp, ghostX - gHalfW, sqTop, gHalfW * 2, sqH);
                }

                int curX = (int)DegToX(signedDeg);
                Color markerCol = isOver ? errCol : ((inLeft || inRight) ? glowRgb : ink);
                using var mb = new SolidBrush(markerCol);
                if (signedDeg > 0.3f) g.FillRectangle(mb, centerX, midY - 1, Math.Max(1, curX - centerX), 3);
                else if (signedDeg < -0.3f) g.FillRectangle(mb, curX, midY - 1, Math.Max(1, centerX - curX), 3);
                int knobH = Math.Max(11, (int)(12 * scale));
                g.FillRectangle(mb, curX - 1, midY - knobH / 2, 3, knobH);
            }

            if (cfg.OverlayGuideShowDegText)
            {
                bool isOverDeg = absDeg > targetDeg + tolDeg && cfg.OverlayGuideShowOvershoot;
                Color degCol = showLast
                    ? (GlobalRawMouseTracker.LastCompletedOver && cfg.OverlayGuideShowOvershoot ? errCol : (GlobalRawMouseTracker.LastCompletedHit ? glowRgb : ink))
                    : (isOverDeg ? errCol : (hitGlow > 0.1f ? glowRgb : ink));
                using var db = new SolidBrush(degCol);
                float dw = MeasureWidth(g, degTxt, fSmall);
                DrawStr(g, degTxt, fSmall, db, x + w - dw, y + (h - fSmall.Size) * 0.5f);
            }
        }

        public static void Dispose()
        {
            try
            {
                if (_form != null)
                {
                    if (_form.IsHandleCreated)
                    {
                        if (GetWindowRect(_form.Handle, out var rect))
                        {
                            var cfg = AppConfig.Instance;
                            cfg.MiniWindowX = rect.Left;
                            cfg.MiniWindowY = rect.Top;
                        }
                        ShowWindow(_form.Handle, SW_HIDE);
                    }
                    _form.Dispose();
                    _form = null;
                }
                DisposeDibSurface();
                DisposeFonts();
                _visible = false;
            }
            catch
            {
            }
        }
    }
}
