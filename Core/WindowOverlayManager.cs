using System;
using System.Numerics;
using System.Runtime.InteropServices;
using Raylib_cs;

namespace LJTrainer.Core
{
    /// <summary>
    /// Coordinates the custom frameless main window (drag, 8-edge resize, taskbar-safe maximize/minimize)
    /// and the independent floating Mini Overlay window.
    /// </summary>
    public static class WindowOverlayManager
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X, Y; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int nIndex);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFO lpmi);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
        private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
        private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        private const int SM_XVIRTUALSCREEN = 76;
        private const int SM_YVIRTUALSCREEN = 77;
        private const int SM_CXVIRTUALSCREEN = 78;
        private const int SM_CYVIRTUALSCREEN = 79;
        private const int WM_NCLBUTTONDOWN = 0xA1;
        private const int HT_CAPTION = 0x2;
        private const int SW_MINIMIZE = 6;
        private const int GWL_STYLE = -16;
        private const long WS_MINIMIZEBOX = 0x00020000L;
        private const long WS_SYSMENU = 0x00080000L;
        private const uint MONITOR_DEFAULTTONEAREST = 2;
        private const uint SWP_NOZORDER = 0x0004;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_FRAMECHANGED = 0x0020;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOSIZE = 0x0001;
        private const int VK_LBUTTON = 0x01;

        public const int MinWindowW = 1024;
        public const int MinWindowH = 700;

        public static bool IsMini => AppConfig.Instance.IsMiniOverlayMode;
        public static bool IsMaximized { get; private set; } = false;
        public static bool IsResizing => _activeResizeEdge != ResizeEdge.None;

        private static RECT _restoreRect = new() { Left = 120, Top = 80, Right = 1500, Bottom = 940 };

        [Flags]
        private enum ResizeEdge
        {
            None = 0,
            Left = 1,
            Right = 2,
            Top = 4,
            Bottom = 8
        }

        private static ResizeEdge _activeResizeEdge = ResizeEdge.None;
        private static POINT _resizeStartCursor;
        private static RECT _resizeStartRect;
        private static MouseCursor _appliedCursor = MouseCursor.Default;

        private static IntPtr GetMainHwnd()
        {
            unsafe { return (IntPtr)Raylib.GetWindowHandle(); }
        }

        public static void InitializeCustomFramelessWindow()
        {
            try
            {
                IntPtr hwnd = GetMainHwnd();
                if (hwnd == IntPtr.Zero) return;

                // Keep taskbar click-to-minimize/restore working on an undecorated window
                long style = GetWindowLongPtr(hwnd, GWL_STYLE).ToInt64();
                long desired = style | WS_MINIMIZEBOX | WS_SYSMENU;
                if (desired != style)
                {
                    SetWindowLongPtr(hwnd, GWL_STYLE, new IntPtr(desired));
                    SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
                }

                if (GetWindowRect(hwnd, out var r))
                    _restoreRect = r;
            }
            catch { }
        }

        public static void MinimizeWindow()
        {
            IntPtr hwnd = GetMainHwnd();
            if (hwnd != IntPtr.Zero)
                ShowWindow(hwnd, SW_MINIMIZE);
        }

        public static void ToggleMaximize()
        {
            IntPtr hwnd = GetMainHwnd();
            if (hwnd == IntPtr.Zero) return;

            if (!IsMaximized)
            {
                if (GetWindowRect(hwnd, out var cur))
                    _restoreRect = cur;

                IntPtr hMon = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
                var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                if (GetMonitorInfoW(hMon, ref mi))
                {
                    int w = Math.Max(MinWindowW, mi.rcWork.Right - mi.rcWork.Left);
                    int h = Math.Max(MinWindowH, mi.rcWork.Bottom - mi.rcWork.Top);
                    SetWindowPos(hwnd, IntPtr.Zero, mi.rcWork.Left, mi.rcWork.Top, w, h, SWP_NOZORDER);
                    IsMaximized = true;
                }
            }
            else
            {
                int w = Math.Max(MinWindowW, _restoreRect.Right - _restoreRect.Left);
                int h = Math.Max(MinWindowH, _restoreRect.Bottom - _restoreRect.Top);
                var (nx, ny) = ClampToVirtualScreen(_restoreRect.Left, _restoreRect.Top, w, h);
                SetWindowPos(hwnd, IntPtr.Zero, nx, ny, w, h, SWP_NOZORDER);
                IsMaximized = false;
            }
        }

        public static bool UpdateWindowResizeEdges(int screenW, int screenH, bool blocked)
        {
            IntPtr hwnd = GetMainHwnd();
            if (hwnd == IntPtr.Zero || IsMaximized || blocked)
            {
                _activeResizeEdge = ResizeEdge.None;
                SetCursorIfChanged(MouseCursor.Default);
                return false;
            }

            if (_activeResizeEdge != ResizeEdge.None)
            {
                bool lmbDown = (GetAsyncKeyState(VK_LBUTTON) & 0x8000) != 0;
                if (!lmbDown)
                {
                    _activeResizeEdge = ResizeEdge.None;
                    SetCursorIfChanged(MouseCursor.Default);
                    SaveCurrentWindowPosition(saveConfig: true);
                    return false;
                }

                if (GetCursorPos(out var cur))
                {
                    int dx = cur.X - _resizeStartCursor.X;
                    int dy = cur.Y - _resizeStartCursor.Y;

                    int left = _resizeStartRect.Left;
                    int top = _resizeStartRect.Top;
                    int right = _resizeStartRect.Right;
                    int bottom = _resizeStartRect.Bottom;

                    if (_activeResizeEdge.HasFlag(ResizeEdge.Left))
                    {
                        left = Math.Min(_resizeStartRect.Right - MinWindowW, _resizeStartRect.Left + dx);
                    }
                    if (_activeResizeEdge.HasFlag(ResizeEdge.Right))
                    {
                        right = Math.Max(_resizeStartRect.Left + MinWindowW, _resizeStartRect.Right + dx);
                    }
                    if (_activeResizeEdge.HasFlag(ResizeEdge.Top))
                    {
                        top = Math.Min(_resizeStartRect.Bottom - MinWindowH, _resizeStartRect.Top + dy);
                    }
                    if (_activeResizeEdge.HasFlag(ResizeEdge.Bottom))
                    {
                        bottom = Math.Max(_resizeStartRect.Top + MinWindowH, _resizeStartRect.Bottom + dy);
                    }

                    int nw = Math.Max(MinWindowW, right - left);
                    int nh = Math.Max(MinWindowH, bottom - top);
                    SetWindowPos(hwnd, IntPtr.Zero, left, top, nw, nh, SWP_NOZORDER | SWP_NOACTIVATE);
                }
                return true;
            }

            Vector2 m = Raylib.GetMousePosition();
            const int grip = 6;
            ResizeEdge edge = ResizeEdge.None;
            if (m.X >= 0 && m.X <= screenW && m.Y >= 0 && m.Y <= screenH)
            {
                if (m.X <= grip) edge |= ResizeEdge.Left;
                else if (m.X >= screenW - grip) edge |= ResizeEdge.Right;

                if (m.Y <= grip) edge |= ResizeEdge.Top;
                else if (m.Y >= screenH - grip) edge |= ResizeEdge.Bottom;
            }

            MouseCursor cursor = edge switch
            {
                ResizeEdge.Left | ResizeEdge.Top or ResizeEdge.Right | ResizeEdge.Bottom => (MouseCursor)7, // MOUSE_CURSOR_RESIZE_NWSE
                ResizeEdge.Right | ResizeEdge.Top or ResizeEdge.Left | ResizeEdge.Bottom => (MouseCursor)8, // MOUSE_CURSOR_RESIZE_NESW
                ResizeEdge.Left or ResizeEdge.Right => (MouseCursor)5, // MOUSE_CURSOR_RESIZE_EW
                ResizeEdge.Top or ResizeEdge.Bottom => (MouseCursor)6, // MOUSE_CURSOR_RESIZE_NS
                _ => MouseCursor.Default
            };
            SetCursorIfChanged(cursor);

            if (edge != ResizeEdge.None && Raylib.IsMouseButtonPressed(MouseButton.Left))
            {
                if (GetCursorPos(out _resizeStartCursor) && GetWindowRect(hwnd, out _resizeStartRect))
                {
                    _activeResizeEdge = edge;
                    return true;
                }
            }

            return edge != ResizeEdge.None;
        }

        private static void SetCursorIfChanged(MouseCursor cursor)
        {
            if (_appliedCursor != cursor)
            {
                _appliedCursor = cursor;
                Raylib.SetMouseCursor(cursor);
            }
        }

        private static (int x, int y) ClampToVirtualScreen(int x, int y, int winW, int winH)
        {
            int vx = GetSystemMetrics(SM_XVIRTUALSCREEN);
            int vy = GetSystemMetrics(SM_YVIRTUALSCREEN);
            int vw = Math.Max(800, GetSystemMetrics(SM_CXVIRTUALSCREEN));
            int vh = Math.Max(600, GetSystemMetrics(SM_CYVIRTUALSCREEN));

            int minX = vx;
            int maxX = Math.Max(minX, vx + vw - Math.Min(winW, 120));
            int minY = vy;
            int maxY = Math.Max(minY, vy + vh - Math.Min(winH, 80));

            return (Math.Clamp(x, minX, maxX), Math.Clamp(y, minY, maxY));
        }

        public static void SaveCurrentWindowPosition(bool saveConfig = true)
        {
            IntPtr hwnd = GetMainHwnd();
            if (hwnd == IntPtr.Zero || IsIconic(hwnd) || IsMaximized) return;

            var cfg = AppConfig.Instance;
            var pos = Raylib.GetWindowPosition();
            int px = (int)MathF.Round(pos.X);
            int py = (int)MathF.Round(pos.Y);
            if (px <= -16000 || py <= -16000) return;

            bool changed = false;
            if (cfg.NormalWindowX != px || cfg.NormalWindowY != py)
            {
                cfg.NormalWindowX = px;
                cfg.NormalWindowY = py;
                changed = true;
            }

            int curW = Raylib.GetScreenWidth();
            int curH = Raylib.GetScreenHeight();
            if (curW >= MinWindowW && curH >= MinWindowH && (cfg.NormalWindowW != curW || cfg.NormalWindowH != curH))
            {
                cfg.NormalWindowW = curW;
                cfg.NormalWindowH = curH;
                changed = true;
            }

            if (changed && saveConfig)
            {
                AppConfig.Save();
            }
        }

        public static void RestoreSavedWindowStateOnStartup()
        {
            var cfg = AppConfig.Instance;
            if (cfg.NormalWindowX != int.MinValue && cfg.NormalWindowY != int.MinValue)
            {
                var (nx, ny) = ClampToVirtualScreen(cfg.NormalWindowX, cfg.NormalWindowY, cfg.NormalWindowW, cfg.NormalWindowH);
                Raylib.SetWindowPosition(nx, ny);
            }

            if (cfg.IsMiniOverlayMode)
            {
                MiniConsoleOverlayWindow.InvalidateRender();
                MiniConsoleOverlayWindow.SyncAndRender();
            }
        }

        public static void StartWindowDrag()
        {
            IntPtr hwnd = GetMainHwnd();
            if (hwnd == IntPtr.Zero) return;

            // Unsnap cleanly if currently maximized, keeping cursor proportionally centered on the restored title bar
            if (IsMaximized && GetCursorPos(out var cur))
            {
                int curW = Math.Max(MinWindowW, Raylib.GetScreenWidth());
                float ratioX = Math.Clamp(Raylib.GetMousePosition().X / curW, 0.1f, 0.85f);
                int rw = Math.Max(MinWindowW, _restoreRect.Right - _restoreRect.Left);
                int rh = Math.Max(MinWindowH, _restoreRect.Bottom - _restoreRect.Top);
                int nx = cur.X - (int)(rw * ratioX);
                int ny = cur.Y - 14;
                SetWindowPos(hwnd, IntPtr.Zero, nx, ny, rw, rh, SWP_NOZORDER);
                IsMaximized = false;
            }

            ReleaseCapture();
            SendMessage(hwnd, WM_NCLBUTTONDOWN, (IntPtr)HT_CAPTION, IntPtr.Zero);
            SaveCurrentWindowPosition(saveConfig: true);
        }

        public static void ToggleMiniOverlay()
        {
            SetMiniOverlay(!IsMini);
        }

        public static void RefreshMiniSizeIfActive()
        {
            MiniConsoleOverlayWindow.InvalidateRender();
            if (AppConfig.Instance.IsMiniOverlayMode)
            {
                MiniConsoleOverlayWindow.SyncAndRender();
            }
        }

        public static void ApplyMiniScale(float newScale)
        {
            var cfg = AppConfig.Instance;
            cfg.MiniOverlayScale = Math.Clamp(newScale, 0.65f, 1.60f);
            RefreshMiniSizeIfActive();
        }

        public static void SetMiniOverlay(bool enable)
        {
            var cfg = AppConfig.Instance;
            cfg.IsMiniOverlayMode = enable;
            AppConfig.Save();
            MiniConsoleOverlayWindow.InvalidateRender();
            MiniConsoleOverlayWindow.SyncAndRender();
        }

        public static void EnsureTopmost()
        {
            // Handled automatically by independent layered windows
        }
    }
}
