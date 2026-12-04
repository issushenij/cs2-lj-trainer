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
    /// Independent, freely draggable, per-pixel alpha Win32 layered topmost window for the 2D Jump Trajectory.
    /// Allows placing the flight path anywhere over CS2 completely separate from the strafe table.
    /// </summary>
    public static class DetachedTrajectoryOverlayWindow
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

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        private sealed class TrajLayeredForm : Form
        {
            public bool ClickThrough;

            public TrajLayeredForm()
            {
                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                StartPosition = FormStartPosition.Manual;
                TopMost = true;
                Text = "LJTrainer_DetachedTrajectory";
            }

            protected override bool ShowWithoutActivation => true;

            protected override CreateParams CreateParams
            {
                get
                {
                    var cp = base.CreateParams;
                    cp.Style = WS_POPUP;
                    cp.ExStyle |= WS_EX_LAYERED | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
                    if (ClickThrough) cp.ExStyle |= WS_EX_TRANSPARENT;
                    return cp;
                }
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
                    if (!ClickThrough)
                    {
                        m.Result = (IntPtr)HTCAPTION;
                        return;
                    }
                }

                if (m.Msg == WM_EXITSIZEMOVE)
                {
                    if (IsHandleCreated && GetWindowRect(Handle, out var rect))
                    {
                        var cfg = AppConfig.Instance;
                        cfg.OverlayTrajWindowX = rect.Left;
                        cfg.OverlayTrajWindowY = rect.Top;
                        AppConfig.Save();
                    }
                }

                base.WndProc(ref m);
            }
        }

        private static TrajLayeredForm? _form;
        private static Bitmap? _backBuffer;
        private static int _bufW = 0;
        private static int _bufH = 0;
        private static bool _visible = false;
        private static bool _lastClickThrough = false;
        private static int _lastRenderHash = 0;
        private static long _lastTopmostTicks = 0;

        public static bool IsShouldBeVisible()
        {
            var cfg = AppConfig.Instance;
            if (cfg.OverlayTrajectoryMode != 1) return false;
            return WindowOverlayManager.IsMini || cfg.OverlayTrajAlwaysOnTop;
        }

        public static void ResetPosition()
        {
            var cfg = AppConfig.Instance;
            var screen = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
            int w = Math.Clamp(cfg.OverlayTrajWindowW, 70, 280);
            int h = Math.Clamp(cfg.OverlayTrajWindowH, 120, 520);
            int x = screen.Left + Math.Max(20, screen.Width / 2 - 260 - w);
            int y = screen.Top + (screen.Height - h) / 2;

            cfg.OverlayTrajWindowX = x;
            cfg.OverlayTrajWindowY = y;
            AppConfig.Save();

            if (_form != null && _form.IsHandleCreated)
            {
                SetWindowPos(_form.Handle, HWND_TOPMOST, x, y, w, h, SWP_NOACTIVATE);
                _lastRenderHash = 0;
            }
        }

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
                    if (_backBuffer != null)
                    {
                        _backBuffer.Dispose();
                        _backBuffer = null;
                        _bufW = 0;
                        _bufH = 0;
                        _lastRenderHash = 0;
                    }
                    return;
                }

                var cfg = AppConfig.Instance;
                int winW = Math.Clamp(cfg.OverlayTrajWindowW, 70, 280);
                int winH = Math.Clamp(cfg.OverlayTrajWindowH, 120, 520);

                EnsureFormCreated(winW, winH, cfg);
                if (_form == null || !_form.IsHandleCreated) return;

                if (_lastClickThrough != cfg.OverlayTrajClickThrough)
                {
                    _lastClickThrough = cfg.OverlayTrajClickThrough;
                    _form.ClickThrough = _lastClickThrough;
                    int ex = GetWindowLong(_form.Handle, GWL_EXSTYLE);
                    ex = _lastClickThrough ? (ex | WS_EX_TRANSPARENT) : (ex & ~WS_EX_TRANSPARENT);
                    SetWindowLong(_form.Handle, GWL_EXSTYLE, ex);
                    SetWindowPos(_form.Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_FRAMECHANGED);
                    _lastRenderHash = 0;
                }

                if (!_visible)
                {
                    ShowWindow(_form.Handle, SW_SHOWNOACTIVATE);
                    SetWindowPos(_form.Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
                    _visible = true;
                    _lastRenderHash = 0;
                }

                long nowTicks = Environment.TickCount64;
                if (nowTicks - _lastTopmostTicks > 1200)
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

                var hc = new HashCode();
                hc.Add(winW);
                hc.Add(winH);
                hc.Add(cfg.OverlayLightTheme);
                hc.Add(cfg.OverlayTrajClickThrough);
                hc.Add(recent.Count);
                hc.Add(offset);
                if (activeJump != null)
                {
                    hc.Add(activeJump.Distance);
                    hc.Add(activeJump.Strafes);
                    hc.Add(activeJump.Deviation);
                    hc.Add(activeJump.Airpath);
                    hc.Add(activeJump.StrafeBreakdown?.Count ?? 0);
                }
                int hash = hc.ToHashCode();

                if (hash == _lastRenderHash && _bufW == winW && _bufH == winH)
                    return;

                _lastRenderHash = hash;
                RenderAndBlit(winW, winH, cfg, activeJump);
            }
            catch
            {
            }
        }

        private static void EnsureFormCreated(int winW, int winH, AppConfig cfg)
        {
            if (_form != null && !_form.IsDisposed) return;

            _form = new TrajLayeredForm { ClickThrough = cfg.OverlayTrajClickThrough };
            _lastClickThrough = cfg.OverlayTrajClickThrough;

            int x = cfg.OverlayTrajWindowX;
            int y = cfg.OverlayTrajWindowY;
            var vScreen = SystemInformation.VirtualScreen;
            if (x < vScreen.Left - 50 || x > vScreen.Right - 40 || y < vScreen.Top - 50 || y > vScreen.Bottom - 40)
            {
                var prim = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
                x = prim.Left + Math.Max(20, prim.Width / 2 - 260 - winW);
                y = prim.Top + (prim.Height - winH) / 2;
                cfg.OverlayTrajWindowX = x;
                cfg.OverlayTrajWindowY = y;
            }

            _form.Bounds = new Rectangle(x, y, winW, winH);
            _ = _form.Handle;
        }

        private static void RenderAndBlit(int winW, int winH, AppConfig cfg, CS2ConsoleEvent? jmp)
        {
            if (_form == null || !_form.IsHandleCreated) return;

            if (_backBuffer == null || _bufW != winW || _bufH != winH)
            {
                _backBuffer?.Dispose();
                _backBuffer = new Bitmap(winW, winH, PixelFormat.Format32bppPArgb);
                _bufW = winW;
                _bufH = winH;
            }

            using (var g = Graphics.FromImage(_backBuffer))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);

                Color ink = cfg.OverlayLightTheme ? Color.FromArgb(255, 10, 12, 14) : Color.FromArgb(255, 255, 255, 255);
                Color axisDot = cfg.OverlayLightTheme ? Color.FromArgb(90, 10, 12, 14) : Color.FromArgb(90, 255, 255, 255);

                // Minimal clickable drag alpha when unlocked so user can drag effortlessly
                if (!cfg.OverlayTrajClickThrough)
                {
                    using var hitBrush = new SolidBrush(Color.FromArgb(1, 0, 0, 0));
                    g.FillRectangle(hitBrush, 0, 0, winW, winH);
                }

                int pad = 4;
                int originY = winH - pad - 4;
                int targetY = pad + 4;

                if (jmp == null)
                {
                    int cx = winW / 2;
                    using var axisPen = new Pen(axisDot, 1f) { DashPattern = new[] { 3f, 6f } };
                    g.DrawLine(axisPen, cx, originY, cx, targetY);
                    using var font = new Font("Consolas", 9.5f, FontStyle.Bold, GraphicsUnit.Pixel);
                    using var brush = new SolidBrush(ink);
                    string lbl = "PATH";
                    var sz = g.MeasureString(lbl, font);
                    g.DrawString(lbl, font, brush, (winW - sz.Width) * 0.5f, (winH - sz.Height) * 0.5f);
                }
                else
                {
                    int strafeCount = Math.Clamp(Math.Max(jmp.Strafes, jmp.StrafeBreakdown?.Count ?? 0), 1, 16);
                    bool[] strafeDirs = CS2ConsoleWatcher.ResolveStrafeDirections(jmp, strafeCount);
                    var points = MiniConsoleOverlayView.GenerateFlightPath(jmp, strafeDirs);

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
                    float usableW = MathF.Max(20f, winW - 22f);
                    float pxPerUnitX = Math.Clamp(usableW / spanX, 0.20f, 8.0f);
                    float centerX = winW * 0.5f;

                    float MapX(float wx) => Math.Clamp(centerX + (wx - midX) * pxPerUnitX, 3f, winW - 3f);
                    float MapY(float wy) => Math.Clamp(originY - wy * pxPerUnitY, targetY, originY);

                    float axisX = MapX(0f);
                    using (var axisPen = new Pen(axisDot, 1f) { DashPattern = new[] { 3f, 7f } })
                    {
                        g.DrawLine(axisPen, axisX, originY, axisX, targetY);
                    }

                    using var inkBrush = new SolidBrush(ink);
                    g.FillEllipse(inkBrush, axisX - 2.5f, originY - 2.5f, 5f, 5f);

                    if (points.Count >= 2)
                    {
                        var pts = new PointF[points.Count];
                        for (int i = 0; i < points.Count; i++)
                        {
                            pts[i] = new PointF(MapX(points[i].Pos.X), MapY(points[i].Pos.Y));
                        }

                        using var pathPen = new Pen(ink, 2.2f)
                        {
                            StartCap = LineCap.Round,
                            EndCap = LineCap.Round,
                            LineJoin = LineJoin.Round
                        };
                        g.DrawLines(pathPen, pts);

                        int curIdx = -1;
                        float lastLabelY = float.MaxValue;
                        using var numFont = new Font("Consolas", 11f, FontStyle.Bold, GraphicsUnit.Pixel);

                        for (int i = 0; i < points.Count; i++)
                        {
                            var pt = points[i];
                            if (pt.StrafeIndex != curIdx)
                            {
                                curIdx = pt.StrafeIndex;
                                float nx = pts[i].X;
                                float ny = pts[i].Y;
                                if (MathF.Abs(ny - lastLabelY) < 12f && curIdx > 0) continue;
                                lastLabelY = ny;

                                string tag = $"{curIdx + 1}";
                                var sz = g.MeasureString(tag, numFont);
                                bool isRight = curIdx < strafeDirs.Length ? strafeDirs[curIdx] : (curIdx % 2 == 0);
                                float offsetX = isRight ? 4f : -(sz.Width + 2f);
                                float tx = Math.Clamp(nx + offsetX, 1f, winW - sz.Width - 1f);
                                float ty = Math.Clamp(ny - sz.Height * 0.5f, 1f, originY - sz.Height);
                                g.DrawString(tag, numFont, inkBrush, tx, ty);
                            }
                        }

                        var land = pts[^1];
                        g.FillEllipse(inkBrush, land.X - 2.8f, land.Y - 2.8f, 5.6f, 5.6f);

                        if (Math.Abs(jmp.Deviation) > 0.05f)
                        {
                            using var devFont = new Font("Consolas", 10f, FontStyle.Bold, GraphicsUnit.Pixel);
                            string devTag = $"{jmp.Deviation:+0.0;-0.0}u";
                            var sz = g.MeasureString(devTag, devFont);
                            float dx = (land.X + 4f + sz.Width <= winW - 1f)
                                ? (land.X + 4f)
                                : MathF.Max(1f, land.X - sz.Width - 4f);
                            g.DrawString(devTag, devFont, inkBrush, dx, MathF.Max(1f, land.Y - sz.Height * 0.5f));
                        }
                    }
                }
            }

            if (!GetWindowRect(_form.Handle, out var rect))
            {
                rect.Left = cfg.OverlayTrajWindowX;
                rect.Top = cfg.OverlayTrajWindowY;
            }

            IntPtr screenDc = GetDC(IntPtr.Zero);
            IntPtr memDc = CreateCompatibleDC(screenDc);
            IntPtr hBitmap = IntPtr.Zero;
            IntPtr oldBitmap = IntPtr.Zero;
            try
            {
                hBitmap = _backBuffer.GetHbitmap(Color.FromArgb(0));
                oldBitmap = SelectObject(memDc, hBitmap);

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

                UpdateLayeredWindow(_form.Handle, screenDc, ref dstPt, ref size, memDc, ref srcPt, 0, ref blend, ULW_ALPHA);
            }
            finally
            {
                if (oldBitmap != IntPtr.Zero) SelectObject(memDc, oldBitmap);
                if (hBitmap != IntPtr.Zero) DeleteObject(hBitmap);
                DeleteDC(memDc);
                ReleaseDC(IntPtr.Zero, screenDc);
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
                            cfg.OverlayTrajWindowX = rect.Left;
                            cfg.OverlayTrajWindowY = rect.Top;
                        }
                        ShowWindow(_form.Handle, SW_HIDE);
                    }
                    _form.Dispose();
                    _form = null;
                }
                _backBuffer?.Dispose();
                _backBuffer = null;
                _visible = false;
            }
            catch
            {
            }
        }
    }
}
