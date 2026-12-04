using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Raylib_cs;

namespace LJTrainer.Core
{
    public static class TrayManager
    {
        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("user32.dll", EntryPoint = "SendMessageW")]
        private static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
        private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        [DllImport("user32.dll", EntryPoint = "CallWindowProcW")]
        private static extern IntPtr CallWindowProc(IntPtr lpPrevWndFunc, IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        private const int SW_HIDE = 0;
        private const int SW_RESTORE = 9;
        private const int GWLP_WNDPROC = -4;
        private const uint WM_CLOSE = 0x0010;
        private const uint WM_SETICON = 0x0080;

        private static NotifyIcon? _notifyIcon;
        private static ContextMenuStrip? _contextMenu;
        private static System.Drawing.Font? _boldMenuFont;
        private static System.Drawing.Icon? _trayIcon;
        private static System.Drawing.Icon? _windowIcon;
        private static bool _isMinimizedToTray = false;
        private static bool _allowRealClose = false;
        private static IntPtr _prevWndProc = IntPtr.Zero;
        private static IntPtr _subclassedHwnd = IntPtr.Zero;
        private static WndProcDelegate? _wndProcDelegate;
        private static Action? _onRestore;
        private static Action? _onOpenSettings;
        private static Action? _onExit;
        private static Action? _onMinimizeToTray;

        public static bool IsMinimizedToTray => _isMinimizedToTray;

        public static void Initialize(Action onRestore, Action onOpenSettings, Action onExit, Action? onMinimizeToTray = null)
        {
            _onRestore = onRestore;
            _onOpenSettings = onOpenSettings;
            _onExit = onExit;
            _onMinimizeToTray = onMinimizeToTray;
            _allowRealClose = false;

            try
            {
                _contextMenu = new ContextMenuStrip();
                var itemOpen = new ToolStripMenuItem(Loc.T("Open kzprotool", "Открыть kzprotool"), null, (s, e) => RestoreFromTray());
                var itemSettings = new ToolStripMenuItem(Loc.T("Settings", "Настройки"), null, (s, e) => { RestoreFromTray(); _onOpenSettings?.Invoke(); });
                var itemSep = new ToolStripSeparator();
                var itemExit = new ToolStripMenuItem(Loc.T("Exit", "Выход"), null, (s, e) => { ExitApplication(); });

                _boldMenuFont = new System.Drawing.Font(itemOpen.Font, System.Drawing.FontStyle.Bold);
                itemOpen.Font = _boldMenuFont;

                _contextMenu.Items.Add(itemOpen);
                _contextMenu.Items.Add(itemSettings);
                _contextMenu.Items.Add(itemSep);
                _contextMenu.Items.Add(itemExit);

                _notifyIcon = new NotifyIcon
                {
                    Text = Loc.T("kzprotool - Jump tracker active", "kzprotool - Трекер прыжков активен"),
                    ContextMenuStrip = _contextMenu,
                    Visible = true
                };

                try
                {
                    _trayIcon = CreateCustomLJIcon();
                    _notifyIcon.Icon = _trayIcon;
                }
                catch
                {
                    _notifyIcon.Icon = SystemIcons.Application;
                }

                _notifyIcon.DoubleClick += (s, e) => RestoreFromTray();

                InstallCloseInterceptor();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[TrayManager] Init warning: {ex.Message}");
            }
        }

        private static void InstallCloseInterceptor()
        {
            if (IntPtr.Size != 8) return; // Win64
            try
            {
                unsafe
                {
                    IntPtr hwnd = (IntPtr)Raylib.GetWindowHandle();
                    if (hwnd == IntPtr.Zero || _prevWndProc != IntPtr.Zero) return;

                    _subclassedHwnd = hwnd;
                    _wndProcDelegate = CustomWndProc;
                    IntPtr newProc = Marshal.GetFunctionPointerForDelegate(_wndProcDelegate);
                    _prevWndProc = SetWindowLongPtr64(hwnd, GWLP_WNDPROC, newProc);
                }
            }
            catch { }
        }

        private static IntPtr CustomWndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            if (msg == WM_CLOSE && AppConfig.Instance.MinimizeToTrayOnClose && !_allowRealClose)
            {
                // Intercept WM_CLOSE before GLFW sets windowShouldClose so restoring from tray never loops
                _onMinimizeToTray?.Invoke();
                MinimizeToTray();
                return IntPtr.Zero;
            }
            return CallWindowProc(_prevWndProc, hWnd, msg, wParam, lParam);
        }

        public static void MinimizeToTray()
        {
            _isMinimizedToTray = true;
            unsafe
            {
                IntPtr hwnd = (IntPtr)Raylib.GetWindowHandle();
                if (hwnd != IntPtr.Zero)
                {
                    ShowWindow(hwnd, SW_HIDE);
                }
            }

            ShowBalloon(
                Loc.T("kzprotool minimized to tray", "kzprotool свернут в трей"),
                Loc.T("CS2 jump tracking, overlays, and hotkeys stay active in the background.", "Оверлей, горячие клавиши и захват прыжков CS2 продолжают работать в фоне."));
        }

        public static void RestoreFromTray()
        {
            _isMinimizedToTray = false;
            unsafe
            {
                IntPtr hwnd = (IntPtr)Raylib.GetWindowHandle();
                if (hwnd != IntPtr.Zero)
                {
                    ShowWindow(hwnd, SW_RESTORE);
                    SetForegroundWindow(hwnd);
                }
            }
            _onRestore?.Invoke();
        }

        public static void ShowBalloon(string title, string text, ToolTipIcon icon = ToolTipIcon.Info)
        {
            try
            {
                _notifyIcon?.ShowBalloonTip(2500, title, text, icon);
            }
            catch { }
        }

        public static void ExitApplication()
        {
            _allowRealClose = true;
            _isMinimizedToTray = false;
            Dispose();
            _onExit?.Invoke();
        }

        public static System.Drawing.Icon CreateCustomLJIcon()
        {
            // 1. Try extracting embedded application icon from executable (works in single-file standalone exe)
            try
            {
                string? exePath = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath))
                {
                    var extIcon = System.Drawing.Icon.ExtractAssociatedIcon(exePath);
                    if (extIcon != null) return extIcon;
                }
            }
            catch { }

            // 2. Try loading Assets/app_icon.ico
            try
            {
                string icoPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets", "app_icon.ico");
                if (!File.Exists(icoPath)) icoPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "app_icon.ico");
                if (File.Exists(icoPath))
                {
                    return new System.Drawing.Icon(icoPath);
                }
            }
            catch { }

            // 3. Crisp Programmatic Tray Icon (32x32) with safe native HICON cleanup
            using var bmp = new System.Drawing.Bitmap(32, 32);
            using (var g = System.Drawing.Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

                using var brushBg = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(14, 18, 24));
                g.FillRectangle(brushBg, 0, 0, 32, 32);

                using var penBorder = new System.Drawing.Pen(System.Drawing.Color.FromArgb(0, 229, 255), 2);
                g.DrawRectangle(penBorder, 1, 1, 30, 30);

                using var font = new System.Drawing.Font("Arial", 11, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Pixel);
                using var brushL = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(255, 255, 255));
                using var brushJ = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(0, 229, 255));

                g.DrawString("L", font, brushL, 4, 9);
                g.DrawString("J", font, brushJ, 15, 9);
            }

            IntPtr hIcon = bmp.GetHicon();
            try
            {
                using var tmp = System.Drawing.Icon.FromHandle(hIcon);
                return (System.Drawing.Icon)tmp.Clone();
            }
            finally
            {
                DestroyIcon(hIcon);
            }
        }

        public static void SetWindowCustomIcon()
        {
            try
            {
                unsafe
                {
                    IntPtr hwnd = (IntPtr)Raylib.GetWindowHandle();
                    if (hwnd == IntPtr.Zero) return;

                    _windowIcon?.Dispose();
                    _windowIcon = CreateCustomLJIcon();
                    SendMessage(hwnd, WM_SETICON, (IntPtr)0, _windowIcon.Handle); // ICON_SMALL
                    SendMessage(hwnd, WM_SETICON, (IntPtr)1, _windowIcon.Handle); // ICON_BIG
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[TrayManager] SetWindowIcon notice: {ex.Message}");
            }
        }

        public static void Dispose()
        {
            _allowRealClose = true;
            try
            {
                if (_subclassedHwnd != IntPtr.Zero && _prevWndProc != IntPtr.Zero && IntPtr.Size == 8)
                {
                    SetWindowLongPtr64(_subclassedHwnd, GWLP_WNDPROC, _prevWndProc);
                    _prevWndProc = IntPtr.Zero;
                    _subclassedHwnd = IntPtr.Zero;
                }
            }
            catch { }

            try
            {
                if (_notifyIcon != null)
                {
                    _notifyIcon.Visible = false;
                    _notifyIcon.Dispose();
                    _notifyIcon = null;
                }
                _contextMenu?.Dispose();
                _contextMenu = null;
                _boldMenuFont?.Dispose();
                _boldMenuFont = null;
                _trayIcon?.Dispose();
                _trayIcon = null;
                _windowIcon?.Dispose();
                _windowIcon = null;
            }
            catch { }
        }
    }
}
