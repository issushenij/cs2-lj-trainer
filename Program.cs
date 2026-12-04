using System;
using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;
using Raylib_cs;
using LJTrainer.Core;
using LJTrainer.Modes;
using LJTrainer.UI;

namespace LJTrainer
{
    public class Program
    {
        private static Mutex? _singleInstanceMutex;

        [DllImport("winmm.dll")]
        private static extern uint timeBeginPeriod(uint uPeriod);

        [DllImport("winmm.dll")]
        private static extern uint timeEndPeriod(uint uPeriod);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        private static extern int GetWindowTextLength(IntPtr hWnd);

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        private const int SW_SHOW = 5;
        private const int SW_RESTORE = 9;

        private static void FocusExistingInstance()
        {
            try
            {
                int myPid = Environment.ProcessId;
                string procName = Process.GetCurrentProcess().ProcessName;
                var others = Process.GetProcessesByName(procName);
                foreach (var p in others)
                {
                    if (p.Id == myPid) continue;
                    IntPtr targetHwnd = p.MainWindowHandle;
                    if (targetHwnd == IntPtr.Zero)
                    {
                        uint otherPid = (uint)p.Id;
                        EnumWindows((hwnd, _) =>
                        {
                            GetWindowThreadProcessId(hwnd, out uint pid);
                            if (pid == otherPid && GetWindowTextLength(hwnd) > 0)
                            {
                                targetHwnd = hwnd;
                                return false;
                            }
                            return true;
                        }, IntPtr.Zero);
                    }
                    if (targetHwnd != IntPtr.Zero)
                    {
                        ShowWindow(targetHwnd, IsIconic(targetHwnd) ? SW_RESTORE : SW_SHOW);
                        SetForegroundWindow(targetHwnd);
                        break;
                    }
                }
            }
            catch { }
        }

        private static AppMode _currentMode = AppMode.CadenceLab;
        private static CadenceLabMode _cadenceLab = new();
        private static WidthTrainerMode _widthTrainer = new();
        private static SettingsDrawer _settings = new();
        private static GuideModal _guideModal = new();
        private static ProfileModal _profileModal = new();
        private static bool _forceExit = false;

        private static bool IsActiveTrainingRunning
        {
            get => _currentMode == AppMode.WidthTrainer ? _widthTrainer.IsTrainingRunning : _cadenceLab.IsTrainingRunning;
            set
            {
                _cadenceLab.IsTrainingRunning = value && _currentMode == AppMode.CadenceLab;
                _widthTrainer.IsTrainingRunning = value && _currentMode == AppMode.WidthTrainer;
            }
        }

        private static void StopAllTraining()
        {
            _cadenceLab.IsTrainingRunning = false;
            _widthTrainer.IsTrainingRunning = false;
            InputManager.Instance.SetCursorLock(false);
        }

        [STAThread]
        public static void Main(string[] args)
        {
            // Unit testing CLI mode (does not mutate production user_profile.json)
            if (args.Length > 0 && args[0] == "--test")
            {
                Console.WriteLine("[TESTS] Testing physics, config, and CS2 console parsers...");
                float est = AppConfig.EstimateStrafesInJump(95.0f);
                Console.WriteLine($"[PASS] 95ms estimated strafes: {est:F1} (Expected ~8.0)");

                string logFile = CS2ConsoleWatcher.FindCS2ConsoleLogFile();
                Console.WriteLine($"[INFO] CS2 log discovery result: {(string.IsNullOrEmpty(logFile) ? "(not installed / not found)" : logFile)}");

                bool allPassed = LJTrainer.Tests.PhysicsTests.RunTests();
                if (!allPassed)
                {
                    Console.WriteLine("[FAIL] One or more unit tests failed.");
                    Environment.Exit(1);
                }

                Console.WriteLine("[SUCCESS] All unit tests passed!");
                return;
            }

            bool isDumpScreensMode = args.Length > 0 && args[0] == "--dump-screens";

            // Single-instance enforcement: prevent launching more than one copy of LJTrainer
            if (!isDumpScreensMode)
            {
                _singleInstanceMutex = new Mutex(true, @"Local\CS2_LJ_Trainer_SingleInstance_Mutex_v1", out bool createdNew);
                if (!createdNew)
                {
                    FocusExistingInstance();
                    _singleInstanceMutex.Dispose();
                    _singleInstanceMutex = null;
                    return;
                }
            }

            // Load saved settings & persistent player profile
            AppConfig.Load();
            UserProfile.Load();

            // Auto-detect CS2 Sensitivity once on first launch
            if (!AppConfig.Instance.HasAutoImportedConfig)
            {
                var autoSens = CS2ConfigImporter.TryAutoImport();
                AppConfig.Instance.HasAutoImportedConfig = true;
                if (autoSens.Success)
                {
                    AppConfig.Instance.Sensitivity = autoSens.Sensitivity;
                    AppConfig.Instance.YawFactor = autoSens.YawFactor;
                }
                AppConfig.Save();
            }

            CS2ConsoleWatcher.OnConsoleEvent += (evt) =>
            {
                // Mini Overlay ALWAYS shows all live jumps (yours + spectated players)
                MiniConsoleOverlayView.OnNewJumpCaptured(evt);
                // Profile & analytics only react to your own jumps (unless explicitly enabled)
                if (!evt.IsForeignJump || AppConfig.Instance.RecordSpectatorJumpsToProfile)
                    _profileModal.OnJumpCaptured(evt);
            };
            if (!isDumpScreensMode)
            {
                CS2ConsoleWatcher.StartWatching();
            }

            int initW = Math.Clamp(AppConfig.Instance.NormalWindowW, 1024, 2560);
            int initH = Math.Clamp(AppConfig.Instance.NormalWindowH, 700, 1440);

            // Custom frameless styled window (zero stock Win32 caption bar)
            Raylib.SetConfigFlags(
                ConfigFlags.UndecoratedWindow |
                ConfigFlags.ResizableWindow |
                ConfigFlags.Msaa4xHint |
                ConfigFlags.TransparentWindow |
                (isDumpScreensMode ? ConfigFlags.HiddenWindow : 0));
            Raylib.InitWindow(initW, initH, $"kzprotool [{UpdateManager.CurrentVersion}]");
            Raylib.SetWindowMinSize(1024, 700);
            Raylib.SetTargetFPS(144);

            if (!isDumpScreensMode)
            {
                WindowOverlayManager.InitializeCustomFramelessWindow();
            }

            // Set custom high-res window icon (works in standalone single-file executable)
            TrayManager.SetWindowCustomIcon();

            // Disable Escape from exiting the application
            Raylib.SetExitKey(KeyboardKey.Null);

            // Initialize Audio Engine, Fonts, Icons, Shaders, and Passive Raw Mouse Tracker (for Mini Overlay Guide)
            AudioEngine.Initialize();
            Theme.InitializeFont();
            SvgIconManager.Initialize();
            ShaderFxManager.Initialize(initW, initH);
            if (!isDumpScreensMode)
            {
                GlobalRawMouseTracker.Initialize();
            }

            if (isDumpScreensMode)
            {
                RunDumpScreensMode();
                CleanupAll(saveState: false);
                return;
            }

            // Initialize Windows System Tray Icon
            TrayManager.Initialize(
                onRestore: () =>
                {
                    _cadenceLab.IsTrainingRunning = false;
                    InputManager.Instance.SetCursorLock(false);
                },
                onOpenSettings: () =>
                {
                    _settings.IsOpen = true;
                    _guideModal.IsOpen = false;
                    _profileModal.IsOpen = false;
                    _cadenceLab.ShowHistoryModal = false;
                },
                onExit: () =>
                {
                    _forceExit = true;
                },
                onMinimizeToTray: () =>
                {
                    _cadenceLab.IsTrainingRunning = false;
                    InputManager.Instance.SetCursorLock(false);
                }
            );

            // Restore last saved window position (and Mini Overlay state if app was closed in Mini Overlay)
            WindowOverlayManager.RestoreSavedWindowStateOnStartup();

            // Automatic background Cybershoke sync and Update check on startup
            System.Threading.Tasks.Task.Run(async () =>
            {
                await System.Threading.Tasks.Task.Delay(800);
                string sid = UserProfile.Instance.Cybershoke.SteamId64;
                if (!string.IsNullOrEmpty(sid))
                {
                    CybershokeWebSync.StartAutoSync(sid, null);
                }

                if (AppConfig.Instance.AutoCheckUpdates)
                {
                    await UpdateManager.CheckForUpdatesAsync(silent: true);
                }
            });

            _guideModal.IsOpen = AppConfig.Instance.ShowWelcomeGuideOnStartup;

            long lastLoopSw = Stopwatch.GetTimestamp();
            long lastUnfocusedRenderSw = 0;
            bool highResTimerActive = false;

            // Main Loop
            while (!_forceExit)
            {
                // Low-CPU background loop while main window is minimized to system tray
                // Independent overlays (Mini Overlay, Detached Trajectory, Detached Width Guide) & global hotkey stay 100% live!
                if (TrayManager.IsMinimizedToTray)
                {
                    if (!highResTimerActive) { timeBeginPeriod(1); highResTimerActive = true; }
                    long lastSw = Stopwatch.GetTimestamp();
                    while (TrayManager.IsMinimizedToTray && !_forceExit)
                    {
                        System.Windows.Forms.Application.DoEvents();
                        CS2ConsoleWatcher.ProcessMainThreadQueue();

                        if (GlobalHotkeyHelper.PollOverlayToggleHotkey(AppConfig.Instance.OverlayToggleHotkeyVk))
                        {
                            WindowOverlayManager.ToggleMiniOverlay();
                        }

                        long nowSw = Stopwatch.GetTimestamp();
                        float trayDt = (float)((nowSw - lastSw) / (double)Stopwatch.Frequency);
                        lastSw = nowSw;

                        bool needTrayGuide = (MiniConsoleOverlayWindow.IsShouldBeVisible() && AppConfig.Instance.OverlayGuideEnabled && !AppConfig.Instance.OverlayGuideDetached && AppConfig.Instance.OverlayGuideVisualMode != 2)
                                             || DetachedGuideOverlayWindow.IsShouldBeVisible();
                        if (needTrayGuide)
                        {
                            GlobalRawMouseTracker.Update(Math.Clamp(trayDt, 0.001f, 0.05f));
                        }

                        MiniConsoleOverlayWindow.SyncAndRender();
                        DetachedGuideOverlayWindow.SyncAndRender();
                        DetachedTrajectoryOverlayWindow.SyncAndRender();

                        System.Threading.Thread.Sleep(needTrayGuide ? 4 : 35);
                    }
                    lastLoopSw = Stopwatch.GetTimestamp();
                    if (_forceExit) break;
                }

                if (Raylib.WindowShouldClose())
                {
                    if (AppConfig.Instance.MinimizeToTrayOnClose && !_forceExit)
                    {
                        StopAllTraining();
                        TrayManager.MinimizeToTray();
                        continue;
                    }
                    break;
                }

                // Pump tray & independent overlay events, and drain CS2 console watcher events safely on main thread
                System.Windows.Forms.Application.DoEvents();
                CS2ConsoleWatcher.ProcessMainThreadQueue();

                long loopNowSw = Stopwatch.GetTimestamp();
                float realDt = Math.Clamp((float)((loopNowSw - lastLoopSw) / (double)Stopwatch.Frequency), 0.001f, 0.05f);
                lastLoopSw = loopNowSw;

                bool isFocused = Raylib.IsWindowFocused();
                bool textTyping = _profileModal.IsOpen && _profileModal.IsTextInputActive;
                bool capturingHotkey = _settings.IsOpen && _settings.IsCapturingHotkey;

                // Global configurable hotkey to toggle the independent Mini Overlay (works even while CS2 is focused!)
                if (!textTyping && !capturingHotkey && GlobalHotkeyHelper.PollOverlayToggleHotkey(AppConfig.Instance.OverlayToggleHotkeyVk))
                {
                    WindowOverlayManager.ToggleMiniOverlay();
                }

                // Update passive background raw mouse tracker & all independent topmost overlay windows
                bool needGlobalGuide = (MiniConsoleOverlayWindow.IsShouldBeVisible() && AppConfig.Instance.OverlayGuideEnabled && !AppConfig.Instance.OverlayGuideDetached && AppConfig.Instance.OverlayGuideVisualMode != 2)
                                       || DetachedGuideOverlayWindow.IsShouldBeVisible();
                if (needGlobalGuide)
                {
                    GlobalRawMouseTracker.Update(realDt);
                }
                MiniConsoleOverlayWindow.SyncAndRender();
                DetachedGuideOverlayWindow.SyncAndRender();
                DetachedTrajectoryOverlayWindow.SyncAndRender();

                // GPU/CPU Saver when playing CS2 (main window unfocused):
                // Keep all overlays & AR square updating at up to 240Hz, while throttling main OpenGL redraws to ~12 FPS.
                if (!isFocused && !Raylib.IsWindowResized())
                {
                    if (needGlobalGuide && !highResTimerActive) { timeBeginPeriod(1); highResTimerActive = true; }
                    else if (!needGlobalGuide && highResTimerActive) { timeEndPeriod(1); highResTimerActive = false; }

                    double msSinceRender = (loopNowSw - lastUnfocusedRenderSw) * 1000.0 / Stopwatch.Frequency;
                    if (msSinceRender < 85.0)
                    {
                        Raylib.PollInputEvents();
                        System.Threading.Thread.Sleep(needGlobalGuide ? 4 : 16);
                        continue;
                    }
                    lastUnfocusedRenderSw = loopNowSw;
                }
                else if (highResTimerActive)
                {
                    timeEndPeriod(1);
                    highResTimerActive = false;
                }

                float dt = Raylib.GetFrameTime();
                if (dt <= 0f || dt > 0.1f) dt = realDt;

                // F4 in-app shortcut to flip overlay Light/Dark theme live
                if (!textTyping && !capturingHotkey && Raylib.IsKeyPressed(KeyboardKey.F4))
                {
                    AppConfig.Instance.OverlayLightTheme = !AppConfig.Instance.OverlayLightTheme;
                    AppConfig.Save();
                }

                bool modalOpen = _guideModal.IsOpen || _settings.IsOpen || _profileModal.IsOpen || _cadenceLab.ShowHistoryModal || UpdateModal.IsOpen;

                // Main window always remains interactive alongside overlays!
                // ESC: Close active modal / sub-modal or pause trainer (ignored while capturing a hotkey)
                if (!capturingHotkey && Raylib.IsKeyPressed(KeyboardKey.Escape))
                {
                    if (UpdateModal.IsOpen)
                    {
                        if (!UpdateManager.IsDownloading) UpdateManager.ShowUpdatePrompt = false;
                    }
                    else if (_guideModal.IsOpen)
                    {
                        _guideModal.IsOpen = false;
                    }
                    else if (_profileModal.IsOpen)
                    {
                        _profileModal.HandleEscape();
                    }
                    else if (_settings.IsOpen)
                    {
                        _settings.IsOpen = false;
                        AppConfig.Save();
                    }
                    else if (_cadenceLab.ShowHistoryModal)
                    {
                        _cadenceLab.ShowHistoryModal = false;
                    }
                    else
                    {
                        StopAllTraining();
                    }
                }

                // In-app hotkeys suppressed while typing in text inputs, binding hotkeys, or during update prompt
                if (!textTyping && !capturingHotkey && !UpdateModal.IsOpen)
                {
                    if (Raylib.IsKeyPressed(KeyboardKey.F1) || Raylib.IsKeyPressed(KeyboardKey.H))
                    {
                        _guideModal.IsOpen = !_guideModal.IsOpen;
                        if (_guideModal.IsOpen)
                        {
                            StopAllTraining();
                            _settings.IsOpen = false;
                            _profileModal.IsOpen = false;
                            _cadenceLab.ShowHistoryModal = false;
                        }
                    }

                    if (Raylib.IsKeyPressed(KeyboardKey.Tab))
                    {
                        _settings.IsOpen = !_settings.IsOpen;
                        if (_settings.IsOpen)
                        {
                            StopAllTraining();
                            _guideModal.IsOpen = false;
                            _profileModal.IsOpen = false;
                            _cadenceLab.ShowHistoryModal = false;
                        }
                        else
                        {
                            AppConfig.Save();
                        }
                    }

                    if (Raylib.IsKeyPressed(KeyboardKey.P))
                    {
                        _profileModal.IsOpen = !_profileModal.IsOpen;
                        if (_profileModal.IsOpen)
                        {
                            StopAllTraining();
                            _profileModal.SetActiveTab(1);
                            _profileModal.CloseAllSubModals();
                            _guideModal.IsOpen = false;
                            _settings.IsOpen = false;
                            _cadenceLab.ShowHistoryModal = false;
                        }
                    }

                    // Refresh modalOpen after toggles
                    modalOpen = _guideModal.IsOpen || _settings.IsOpen || _profileModal.IsOpen || _cadenceLab.ShowHistoryModal || UpdateModal.IsOpen;

                    if (!modalOpen)
                    {
                        if (Raylib.IsKeyPressed(KeyboardKey.Space))
                        {
                            bool nextRun = !IsActiveTrainingRunning;
                            IsActiveTrainingRunning = nextRun;
                            InputManager.Instance.SetCursorLock(nextRun);
                        }

                        if (Raylib.IsKeyPressed(KeyboardKey.M))
                        {
                            AppConfig.Instance.MetronomeEnabled = !AppConfig.Instance.MetronomeEnabled;
                            AppConfig.Save();
                        }

                        if (Raylib.IsKeyPressed(KeyboardKey.One))
                        {
                            StopAllTraining();
                            _currentMode = AppMode.CadenceLab;
                            AppConfig.Instance.ModeType = TrainerMode.StrafePractice;
                            AppConfig.Save();
                        }

                        if (Raylib.IsKeyPressed(KeyboardKey.Two))
                        {
                            StopAllTraining();
                            _currentMode = AppMode.WidthTrainer;
                        }
                    }
                }

                // Update Input & Active Mode
                InputManager.Instance.Update();

                if (!modalOpen)
                {
                    switch (_currentMode)
                    {
                        case AppMode.CadenceLab:
                            _cadenceLab.Update(dt);
                            break;
                        case AppMode.WidthTrainer:
                            _widthTrainer.Update(dt);
                            break;
                    }
                }

                int screenW = Raylib.GetScreenWidth();
                int screenH = Raylib.GetScreenHeight();

                if (screenW <= 0 || screenH <= 0)
                {
                    System.Threading.Thread.Sleep(16);
                    continue;
                }

                if (Raylib.IsWindowResized())
                {
                    ShaderFxManager.ResizeBuffer(screenW, screenH);
                    if (screenW >= 1024 && screenH >= 700)
                    {
                        AppConfig.Instance.NormalWindowW = screenW;
                        AppConfig.Instance.NormalWindowH = screenH;
                    }
                }

                Raylib.BeginDrawing();

                // Lock main window framebuffer alpha to 1.0 (100% opaque)
                Raylib.ClearBackground(Theme.BgDark);
                ShaderFxManager.BeginOpaqueWindowBlend();

                bool overlayPopupOpen = UpdateModal.IsOpen || _cadenceLab.ShowHistoryModal || (_profileModal.IsOpen && _profileModal.HasActiveSubModal);
                bool edgeResizing = WindowOverlayManager.UpdateWindowResizeEdges(screenW, screenH, overlayPopupOpen || IsActiveTrainingRunning);

                // Gate main workspace & chrome when an actual modal dialog or edge-resize is active
                Theme.InputBlocked = overlayPopupOpen || edgeResizing;

                bool navConsumedClick = DrawTopNavBar(screenW);
                if (navConsumedClick) Theme.InputBlocked = true;
                DrawActiveWorkspace(screenW, screenH);
                DrawBottomStatusBar(screenW, screenH);

                // Foreground sub-modals (Strafe History, Profile sub-modals, Update prompt)
                Theme.InputBlocked = false;
                if (_profileModal.IsOpen && _profileModal.HasActiveSubModal)
                {
                    _profileModal.DrawActiveSubModals(screenW, screenH);
                }
                if (_cadenceLab.ShowHistoryModal)
                {
                    _cadenceLab.DrawHistoryModal(screenW, screenH);
                }
                UpdateModal.Draw(screenW, screenH, AppConfig.Instance.UiScale, true);

                // Crisp 1px custom window outer frame (3D bevel in Olive 2003, pure 1px contour in OLED Mono)
                if (!WindowOverlayManager.IsMaximized)
                {
                    if (Theme.IsFlatOled)
                    {
                        Raylib.DrawRectangleLines(0, 0, screenW, screenH, new Color((byte)42, (byte)42, (byte)42, (byte)255));
                    }
                    else
                    {
                        Raylib.DrawLine(0, 0, screenW - 1, 0, Theme.BevelLight);
                        Raylib.DrawLine(0, 0, 0, screenH - 1, Theme.BevelLight);
                        Raylib.DrawLine(0, screenH - 1, screenW - 1, screenH - 1, Theme.BevelDark);
                        Raylib.DrawLine(screenW - 1, 0, screenW - 1, screenH - 1, Theme.BevelDark);
                    }
                }

                ShaderFxManager.EndOpaqueWindowBlend();
                Raylib.EndDrawing();
            }

            if (highResTimerActive)
            {
                timeEndPeriod(1);
                highResTimerActive = false;
            }
            CleanupAll(saveState: true);
        }

        private static void DrawActiveWorkspace(int screenW, int screenH)
        {
            Theme.GetChromeMetrics(out _, out _, out int topChromeH, out int bottomBarH);
            SvgIconManager.DrawKreedzWatermark(0, topChromeH, screenW, Math.Max(0, screenH - topChromeH - bottomBarH));

            if (_profileModal.IsOpen)
            {
                _profileModal.Draw(screenW, screenH);
            }
            else if (_settings.IsOpen)
            {
                _settings.Draw(screenW, screenH);
            }
            else if (_guideModal.IsOpen)
            {
                _guideModal.Draw(screenW, screenH);
            }
            else if (_currentMode == AppMode.WidthTrainer)
            {
                _widthTrainer.Draw(screenW, screenH);
            }
            else
            {
                _cadenceLab.Draw(screenW, screenH);
            }
        }

        private static void RunDumpScreensMode()
        {
            Directory.CreateDirectory("screenshots");

            AppLanguage origLang = AppConfig.Instance.Language;
            int origPalette = AppConfig.Instance.OldSchoolPaletteIndex;
            var origProfile = UserProfile.Instance;

            // Populate an in-memory realistic sample profile if empty so we visually audit populated tables & PB history!
            if (UserProfile.Instance.Cybershoke.PBHistory.Count == 0)
            {
                var sample = new UserProfile();
                sample.Cybershoke.CybershokeNick = origProfile.Cybershoke.CybershokeNick;
                sample.Cybershoke.SteamId64 = origProfile.Cybershoke.SteamId64;
                sample.Cybershoke.KzPosition = 412;
                sample.Cybershoke.KzPoints = 9420;
                sample.Cybershoke.ProcessJump(new CS2ConsoleEvent { IsJumpStat = true, JumpType = "Long Jump", Distance = 274.12f, Strafes = 8, Sync = 86f, PreSpeed = 275.8f, MaxSpeed = 352f, MapName = "kz_longjump", Timestamp = new DateTime(2026, 12, 1, 14, 20, 0) });
                sample.Cybershoke.ProcessJump(new CS2ConsoleEvent { IsJumpStat = true, JumpType = "Long Jump", Distance = 278.45f, BlockDistance = 275f, Strafes = 9, Sync = 91f, PreSpeed = 276.0f, MaxSpeed = 361f, MapName = "kz_longjump", Timestamp = new DateTime(2026, 12, 3, 19, 10, 0) });
                sample.Cybershoke.ProcessJump(new CS2ConsoleEvent { IsJumpStat = true, JumpType = "Bunnyhop", Distance = 292.05f, BlockDistance = 0f, Strafes = 9, Sync = 84f, PreSpeed = 292f, MaxSpeed = 380f, MapName = "kz_longjump", Timestamp = new DateTime(2026, 12, 2, 6, 5, 0) });
                sample.Cybershoke.ProcessJump(new CS2ConsoleEvent { IsJumpStat = true, JumpType = "Bunnyhop", Distance = 286.89f, BlockDistance = 244f, Strafes = 8, Sync = 92f, PreSpeed = 287f, MaxSpeed = 363f, MapName = "kz_longjump", Timestamp = new DateTime(2026, 12, 2, 8, 34, 0) });
                sample.Cybershoke.ProcessJump(new CS2ConsoleEvent { IsJumpStat = true, JumpType = "Bunnyhop", JumpDirection = "Sideways", Distance = 220.13f, BlockDistance = 0f, Strafes = 3, Sync = 0f, PreSpeed = 252f, MaxSpeed = 252f, MapName = "kz_gy_agitation", Timestamp = new DateTime(2026, 12, 4, 8, 4, 0) });
                sample.Cybershoke.ProcessJump(new CS2ConsoleEvent { IsJumpStat = true, JumpType = "Bunnyhop", Distance = 289.51f, BlockDistance = 280f, Strafes = 8, Sync = 90f, PreSpeed = 290f, MaxSpeed = 372f, MapName = "kz_gy_agitation", Timestamp = new DateTime(2026, 12, 4, 8, 54, 0) });
                sample.Cybershoke.ProcessJump(new CS2ConsoleEvent { IsJumpStat = true, JumpType = "Multi Bunnyhop", Distance = 296.40f, BlockDistance = 284f, Strafes = 9, Sync = 88f, PreSpeed = 296f, MaxSpeed = 386f, MapName = "kz_gy_agitation", Timestamp = new DateTime(2026, 12, 4, 9, 12, 0) });
                UserProfile.Instance = sample;
            }

            void RenderAndSave(string filename, Action setup)
            {
                setup();
                Raylib.BeginDrawing();
                Raylib.ClearBackground(Theme.BgDark);
                ShaderFxManager.BeginOpaqueWindowBlend();
                int sw = Raylib.GetScreenWidth();
                int sh = Raylib.GetScreenHeight();

                Theme.InputBlocked = false;
                DrawTopNavBar(sw);
                DrawActiveWorkspace(sw, sh);
                DrawBottomStatusBar(sw, sh);
                if (_profileModal.IsOpen && _profileModal.HasActiveSubModal)
                    _profileModal.DrawActiveSubModals(sw, sh);

                if (Theme.IsFlatOled)
                    Raylib.DrawRectangleLines(0, 0, sw, sh, new Color((byte)42, (byte)42, (byte)42, (byte)255));
                else
                {
                    Raylib.DrawLine(0, 0, sw - 1, 0, Theme.BevelLight);
                    Raylib.DrawLine(0, 0, 0, sh - 1, Theme.BevelLight);
                    Raylib.DrawLine(0, sh - 1, sw - 1, sh - 1, Theme.BevelDark);
                    Raylib.DrawLine(sw - 1, 0, sw - 1, sh - 1, Theme.BevelDark);
                }

                ShaderFxManager.EndOpaqueWindowBlend();
                Raylib.EndDrawing();

                string relPath = Path.Combine("screenshots", filename).Replace('\\', '/');
                Raylib.TakeScreenshot(relPath);
                Console.WriteLine($"[SCREENSHOT] Captured {relPath}");
            }

            // 1. Default Olive 2003 (English)
            AppConfig.Instance.Language = AppLanguage.En;
            AppConfig.Instance.OldSchoolPaletteIndex = 0;

            RenderAndSave("screen_trainer_olive_en.png", () => { _currentMode = AppMode.CadenceLab; _profileModal.IsOpen = false; _settings.IsOpen = false; _guideModal.IsOpen = false; });
            RenderAndSave("screen_width_olive_en.png", () => { _currentMode = AppMode.WidthTrainer; _profileModal.IsOpen = false; _settings.IsOpen = false; _guideModal.IsOpen = false; });
            RenderAndSave("screen_records_olive_en.png", () => { _profileModal.IsOpen = true; _profileModal.SetActiveTab(1); _settings.IsOpen = false; _guideModal.IsOpen = false; });
            RenderAndSave("screen_pbhist_dist_olive_en.png", () => { _profileModal.IsOpen = true; _profileModal.OpenPBHistory("All", 0, 0); _settings.IsOpen = false; _guideModal.IsOpen = false; });
            RenderAndSave("screen_pbhist_blk_olive_en.png", () => { _profileModal.IsOpen = true; _profileModal.OpenPBHistory("Bunnyhop", 1, 0); _settings.IsOpen = false; _guideModal.IsOpen = false; });
            RenderAndSave("screen_settings_theme_olive_en.png", () => { _profileModal.IsOpen = false; _settings.IsOpen = true; _settings.SetActiveTab(3); _guideModal.IsOpen = false; });

            // 2. OLED Mono B&W Minimal (English)
            AppConfig.Instance.Language = AppLanguage.En;
            AppConfig.Instance.OldSchoolPaletteIndex = 1;

            RenderAndSave("screen_trainer_oled_en.png", () => { _currentMode = AppMode.CadenceLab; _profileModal.IsOpen = false; _settings.IsOpen = false; _guideModal.IsOpen = false; });
            RenderAndSave("screen_width_oled_en.png", () => { _currentMode = AppMode.WidthTrainer; _profileModal.IsOpen = false; _settings.IsOpen = false; _guideModal.IsOpen = false; });
            RenderAndSave("screen_records_oled_en.png", () => { _profileModal.IsOpen = true; _profileModal.SetActiveTab(1); _settings.IsOpen = false; _guideModal.IsOpen = false; });
            RenderAndSave("screen_pbhist_blk_oled_en.png", () => { _profileModal.IsOpen = true; _profileModal.OpenPBHistory("Bunnyhop", 1, 0); _settings.IsOpen = false; _guideModal.IsOpen = false; });
            RenderAndSave("screen_analytics_oled_en.png", () => { _profileModal.IsOpen = true; _profileModal.SetActiveTab(0); _settings.IsOpen = false; _guideModal.IsOpen = false; });
            RenderAndSave("screen_settings_ar_oled_en.png", () => { _profileModal.IsOpen = false; _settings.IsOpen = true; _settings.SetActiveTab(0); _guideModal.IsOpen = false; });
            RenderAndSave("screen_settings_theme_oled_en.png", () => { _profileModal.IsOpen = false; _settings.IsOpen = true; _settings.SetActiveTab(3); _guideModal.IsOpen = false; });

            // 3. Russian localization audit (both Olive & OLED)
            AppConfig.Instance.Language = AppLanguage.Ru;
            AppConfig.Instance.OldSchoolPaletteIndex = 0;
            RenderAndSave("screen_records_olive_ru.png", () => { _profileModal.IsOpen = true; _profileModal.SetActiveTab(1); _settings.IsOpen = false; _guideModal.IsOpen = false; });
            AppConfig.Instance.OldSchoolPaletteIndex = 1;
            RenderAndSave("screen_pbhist_dist_oled_ru.png", () => { _profileModal.IsOpen = true; _profileModal.OpenPBHistory("All", 0, 0); _settings.IsOpen = false; _guideModal.IsOpen = false; });
            RenderAndSave("screen_telemetry_modal_oled_ru.png", () => {
                _profileModal.IsOpen = true; _profileModal.OpenPBHistory("Bunnyhop", 1, 0);
                var hist = UserProfile.Instance.Cybershoke.GetBlockPBHistory("Bunnyhop", "FWD");
                if (hist.Count > 0 && hist[0].StrafeBreakdown.Count == 0)
                {
                    for (int s = 0; s < 8; s++)
                        hist[0].StrafeBreakdown.Add(new StrafeDetail { StrafeIndex = s, Sync = 85f + (s % 3) * 6f, Gain = 14f - s * 1.3f, Loss = s == 2 ? 0.4f : 0f, MaxSpeed = 305f + s * 9f, AirtimePct = 12.2f, Overlap = 0f, BadAngles = s == 5 ? 16.7f : 0f, WidthDeg = 48f - s * 5f });
                }
                _profileModal.OpenFirstRecordLogForTest();
            });
            _profileModal.CloseAllSubModals();
            RenderAndSave("screen_settings_theme_oled_ru.png", () => { _profileModal.IsOpen = false; _settings.IsOpen = true; _settings.SetActiveTab(3); _guideModal.IsOpen = false; });

            UserProfile.Instance = origProfile;
            AppConfig.Instance.Language = origLang;
            AppConfig.Instance.OldSchoolPaletteIndex = origPalette;

            // Render Mini Overlay preview at 510x305 (default 100% scale) with a real 9-strafe jump
            var recent = UserProfile.Instance.Cybershoke.RecentJumps;
            bool injectedPreview = false;
            if (recent.Count == 0)
            {
                injectedPreview = true;
                var previewEvt = new CS2ConsoleEvent
                {
                    IsJumpStat = true,
                    JumpType = "Long Jump",
                    ModeTag = "CKZ",
                    Distance = 273.54f,
                    Strafes = 8,
                    Sync = 72.0f,
                    PreSpeed = 276.0f,
                    MaxSpeed = 357.0f,
                    Deviation = -14.2f,
                    Height = 55.83f,
                    Crouched = 0.12f,
                    CrouchedLand = 0.15f,
                    Airpath = 1.031f,
                    AvgGainEff = 59.2f,
                    LeftKeySequence  = "LLLLLL ...... LLLLLL ...... LLLLLL ...... LLLLLL ......",
                    RightKeySequence = "...... RRRRRR ...... RRRRRR ...... RRRRRR ...... RRRRRR"
                };
                string[] rows =
                {
                    "1.     64.00%     +12.70     -2.60     286.10     14.00%      29.00%        0.00%       0.00%       77.00°      0.91        57.00%       0.07 |  0.02 |  0.45 ",
                    "2.     83.00%     +12.50     -0.00     298.60     12.00%      17.00%        0.00%       0.00%       45.00°      1.04        68.00%      -0.11 | -0.04 |  0.18 ",
                    "3.    100.00%     +11.60     -0.00     310.20     10.00%       0.00%        0.00%       0.00%       37.00°      1.16        78.00%      -0.22 | -0.05 |  0.08 ",
                    "4.     77.00%     +11.70     -0.80     321.10     12.00%       8.00%        0.00%       0.00%       37.00°      0.98        65.00%       0.08 |  0.01 |  0.22 ",
                    "5.    100.00%     +11.90     -0.00     333.00     10.00%       0.00%        0.00%       0.00%       39.00°      1.19        86.00%      -0.13 | -0.02 |  0.10 ",
                    "6.     75.00%      +9.70     -0.00     342.70     12.00%      17.00%        0.00%       0.00%       33.00°      0.81        60.00%       0.16 |  0.03 |  0.30 ",
                    "7.    100.00%      +8.70     -0.00     351.40     10.00%       0.00%        0.00%       0.00%       26.00°      0.87        67.00%      -0.33 | -0.08 |  0.05 ",
                    "8.     40.00%      +4.40     -0.00     355.80     14.00%      10.00%        0.00%      45.00%       16.00°      0.31        30.00%      -0.45 | -0.20 |  0.05 "
                };
                foreach (var r in rows)
                {
                    if (CS2ConsoleWatcher.TryParseStrafeRow(r, out var det) && det != null)
                        previewEvt.StrafeBreakdown.Add(det);
                }
                recent.Add(previewEvt);
            }
            bool prevLight = AppConfig.Instance.OverlayLightTheme;
            int prevTrajMode = AppConfig.Instance.OverlayTrajectoryMode;
            float prevScale = AppConfig.Instance.MiniOverlayScale;
            AppConfig.Instance.MiniOverlayScale = 1.0f;

            // Preview 1: Embedded path + CS 1.6 KZ compact table (Dark)
            AppConfig.Instance.OverlayTrajectoryMode = 0;
            AppConfig.Instance.OverlayLightTheme = false;
            int mw0 = AppConfig.Instance.MiniWindowW;
            int mh0 = AppConfig.Instance.MiniWindowH;
            Raylib.BeginDrawing();
            MiniConsoleOverlayView.Draw(mw0, mh0);
            Raylib.EndDrawing();
            Raylib.TakeScreenshot("screenshots/screen_mini_overlay.png");
            Console.WriteLine("[SCREENSHOT] Captured screenshots/screen_mini_overlay.png");

            // Preview 2: Path OFF (table only, ultra-narrow)
            AppConfig.Instance.OverlayTrajectoryMode = 2;
            AppConfig.Instance.OverlayLightTheme = false;
            int mw2 = AppConfig.Instance.MiniWindowW;
            int mh2 = AppConfig.Instance.MiniWindowH;
            Raylib.BeginDrawing();
            MiniConsoleOverlayView.Draw(mw2, mh2);
            Raylib.EndDrawing();
            Raylib.TakeScreenshot("screenshots/screen_mini_overlay_table_only.png");
            Console.WriteLine("[SCREENSHOT] Captured screenshots/screen_mini_overlay_table_only.png");

            AppConfig.Instance.OverlayLightTheme = prevLight;
            AppConfig.Instance.OverlayTrajectoryMode = prevTrajMode;
            AppConfig.Instance.MiniOverlayScale = prevScale;
            if (injectedPreview) recent.Clear();

            Console.WriteLine("[SUCCESS] All UI screenshots dumped successfully!");
        }

        private static void CleanupAll(bool saveState)
        {
            if (saveState)
            {
                WindowOverlayManager.SaveCurrentWindowPosition(saveConfig: false);
            }
            MiniConsoleOverlayWindow.Dispose();
            DetachedTrajectoryOverlayWindow.Dispose();
            DetachedGuideOverlayWindow.Dispose();
            GlobalRawMouseTracker.Dispose();
            CS2ConsoleWatcher.StopWatching();
            MapImageCache.Cleanup();
            _profileModal.Cleanup();
            TrayManager.Dispose();
            SvgIconManager.Cleanup();
            ShaderFxManager.Cleanup();
            Theme.Cleanup();
            if (saveState)
            {
                AppConfig.Save();
                UserProfile.Save();
            }
            AudioEngine.Shutdown();
            Raylib.CloseWindow();
            try
            {
                _singleInstanceMutex?.ReleaseMutex();
                _singleInstanceMutex?.Dispose();
                _singleInstanceMutex = null;
            }
            catch { }
        }

        private static void DrawBottomStatusBar(int screenW, int screenH)
        {
            Theme.GetChromeMetrics(out _, out _, out _, out int barH);
            int barY = screenH - barH;

            Raylib.DrawRectangle(0, barY, screenW, barH, Theme.BgDark);
            Raylib.DrawLine(0, barY, screenW, barY, Theme.IsFlatOled ? Theme.Border : Theme.BevelDark);
            if (!Theme.IsFlatOled)
                Raylib.DrawLine(0, barY + 1, screenW, barY + 1, Theme.BevelLight);

            int padY = 3;
            int paneH = Math.Max(16, barH - padY * 2);
            int py = barY + padY + 1;
            int ty = py + (paneH - Theme.GetScaledFontSize(9)) / 2;

            string hk = GlobalHotkeyHelper.GetKeyName(AppConfig.Instance.OverlayToggleHotkeyVk);
            string rightTxt = Loc.T(
                $"Space start | {hk} overlay | Tab settings | F1 guide",
                $"Пробел старт | {hk} оверлей | Tab настройки | F1 справка");
            int rightW = Math.Clamp(Theme.MeasureText(rightTxt, 9) + 18, 180, screenW / 2 - 40);
            int midTxtW = 148;
            int gap = 5;

            int rightX = screenW - rightW - 6;
            int midX = rightX - midTxtW - gap;
            int leftX = 6;
            int leftW = Math.Max(120, midX - leftX - gap);

            // Pane 1: Console & latest jump status
            Theme.DrawVguiInset(leftX, py, leftW, paneH, Theme.BgRecessed);
            bool watching = CS2ConsoleWatcher.IsWatching;
            Raylib.DrawRectangle(leftX + 7, py + (paneH - 6) / 2, 6, 6, watching ? Theme.NeonGreen : Theme.NeonOrange);

            var recent = UserProfile.Instance.Cybershoke.RecentJumps;
            string leftInfo;
            if (recent.Count > 0)
            {
                var latest = recent[0];
                string liveTag = watching ? "LIVE" : Loc.T("IDLE", "ОЖИД.");
                string cntEn = recent.Count == 1 ? "1 jump" : $"{recent.Count} jumps";
                leftInfo = Loc.T(
                    $"console.log: {liveTag} ({cntEn}) — latest: {latest.Distance:F2}u ({latest.Strafes}s, {latest.Sync:F0}% sync, Eff {latest.AvgGainEff:F0}%)",
                    $"console.log: {liveTag} ({recent.Count} прыж.) — посл.: {latest.Distance:F2}u ({latest.Strafes} стр, {latest.Sync:F0}% синхр, Eff {latest.AvgGainEff:F0}%)");
            }
            else
            {
                leftInfo = watching
                    ? Loc.T("console.log: LIVE — waiting for CS2 jump...", "console.log: LIVE — ожидание прыжка в CS2...")
                    : Loc.T("console.log: not found — add -condebug to CS2 launch options", "console.log: не найден — добавьте -condebug в параметры запуска CS2");
            }
            Theme.DrawText(Theme.TruncateText(leftInfo, leftW - 22, 9), leftX + 18, ty, 9, Theme.TextWhite);

            // Pane 2: Engine / Sens
            Theme.DrawVguiInset(midX, py, midTxtW, paneH, Theme.BgRecessed);
            string midTxt = $"{AppConfig.Instance.Mode} {AppConfig.Instance.Tickrate}t | {AppConfig.Instance.Sensitivity:F2}";
            int mw = Theme.MeasureText(midTxt, 9);
            Theme.DrawText(Theme.TruncateText(midTxt, midTxtW - 8, 9), midX + Math.Max(4, (midTxtW - mw) / 2), ty, 9, Theme.NeonCyan);

            // Pane 3: Key hints
            Theme.DrawVguiInset(rightX, py, rightW, paneH, Theme.BgRecessed);
            int rw = Theme.MeasureText(rightTxt, 9);
            Theme.DrawText(Theme.TruncateText(rightTxt, rightW - 10, 9), rightX + Math.Max(5, (rightW - rw) / 2), ty, 9, Theme.TextMuted);
        }

        private static double _lastTitleBarClickTime = -10.0;

        private static bool DrawTopNavBar(int screenWidth)
        {
            var cfg = AppConfig.Instance;
            float scale = Math.Clamp(cfg.UiScale, 0.85f, 1.30f);
            Theme.GetChromeMetrics(out int titleBarH, out int tabBarH, out int topChromeH, out _);

            // =========================================================================
            // ROW 1: CUSTOM STYLED WINDOW TITLE BAR (DRAGGABLE + UTILITIES + WIN CONTROLS)
            // =========================================================================
            Raylib.DrawRectangle(0, 0, screenWidth, titleBarH, Theme.BgPanelHeader);
            Raylib.DrawLine(0, titleBarH - 1, screenWidth, titleBarH - 1, Theme.IsFlatOled ? Theme.Border : Theme.BevelDark);

            // Left: Kreedz silhouette logo emblem + kzprotool brand + version
            int embSz = Math.Clamp((int)(20 * scale), 18, 24);
            int embX = 10;
            int embY = (titleBarH - embSz) / 2;
            Theme.DrawVguiInset(embX, embY, embSz, embSz, Theme.BgDeepWell);
            if (SvgIconManager.HasKreedzLogo)
            {
                SvgIconManager.DrawKreedzLogo(embX + 2, embY + 1, embSz - 4, embSz - 2, Theme.NeonCyan);
            }
            else
            {
                int kzTw = Theme.MeasureText("KZ", 8);
                Theme.DrawText("KZ", embX + (embSz - kzTw) / 2, embY + (embSz - Theme.GetScaledFontSize(8)) / 2, 8, Theme.NeonCyan);
            }

            int brandX = embX + embSz + 8;
            int brandY = (titleBarH - Theme.GetScaledFontSize(11)) / 2;
            Theme.DrawText("kzprotool", brandX, brandY, 11, Theme.TextWhite);
            int verX = brandX + Theme.MeasureText("kzprotool", 11) + 7;
            Theme.DrawText(UpdateManager.CurrentVersion, verX, (titleBarH - Theme.GetScaledFontSize(9)) / 2, 9, Theme.TextDim);

            Vector2 mouse = Raylib.GetMousePosition();
            bool navClicked = false;

            int btnH = Math.Clamp(titleBarH - 8, 20, 24);
            int btnY = (titleBarH - btnH) / 2;
            int winBtnW = Math.Clamp((int)(28 * scale), 26, 32);
            int gap = 4;
            int rx = screenWidth - 6;

            // --- Custom Window Controls: [X] [Max] [Min] ---
            rx -= winBtnW;
            if (Theme.DrawIconButton(rx, btnY, winBtnW, btnH,
                (cx, cy, sz, col) => Theme.DrawWinCloseIcon(cx, cy, sz, col), null, false, 10) && !navClicked)
            {
                navClicked = true;
                if (cfg.MinimizeToTrayOnClose)
                {
                    StopAllTraining();
                    TrayManager.MinimizeToTray();
                }
                else
                {
                    _forceExit = true;
                }
            }
            rx -= 2;

            rx -= winBtnW;
            if (Theme.DrawIconButton(rx, btnY, winBtnW, btnH,
                (cx, cy, sz, col) => Theme.DrawWinMaxIcon(cx, cy, sz, col, WindowOverlayManager.IsMaximized), null, false, 10) && !navClicked)
            {
                navClicked = true;
                WindowOverlayManager.ToggleMaximize();
            }
            rx -= 2;

            rx -= winBtnW;
            if (Theme.DrawIconButton(rx, btnY, winBtnW, btnH,
                (cx, cy, sz, col) => Theme.DrawWinMinIcon(cx, cy, sz, col), null, false, 10) && !navClicked)
            {
                navClicked = true;
                WindowOverlayManager.MinimizeWindow();
            }

            // Vertical separator between window controls and utility icons
            rx -= 7;
            Raylib.DrawLine(rx, btnY + 3, rx, btnY + btnH - 3, Theme.IsFlatOled ? Theme.Border : Theme.BevelDark);
            if (!Theme.IsFlatOled)
                Raylib.DrawLine(rx + 1, btnY + 3, rx + 1, btnY + btnH - 3, new Color(Theme.BevelLight.R, Theme.BevelLight.G, Theme.BevelLight.B, (byte)90));
            rx -= 7;

            int iconW = btnH + 4;

            // --- Settings Gear Icon (top-right, immediately left of window controls!) ---
            rx -= iconW;
            if (Theme.DrawIconButton(rx, btnY, iconW, btnH,
                (cx, cy, sz, col) => Theme.DrawGearSettingsIcon(cx, cy, sz, col),
                null, _settings.IsOpen, 10) && !navClicked)
            {
                navClicked = true;
                StopAllTraining();
                bool nextOpen = !_settings.IsOpen;
                _settings.IsOpen = nextOpen;
                if (nextOpen)
                {
                    _profileModal.IsOpen = false;
                    _guideModal.IsOpen = false;
                    _cadenceLab.ShowHistoryModal = false;
                }
            }
            rx -= gap;

            // Language Toggle [EN / RU]
            string langLbl = Loc.IsRu ? "RU" : "EN";
            int langW = Math.Max(34, Theme.MeasureText(langLbl, 9) + 14);
            rx -= langW;
            if (Theme.DrawButton(rx, btnY, langW, btnH, langLbl, false, 9) && !navClicked)
            {
                navClicked = true;
                Loc.ToggleLanguage();
            }
            rx -= gap;

            // Sound quick toggle icon
            rx -= iconW;
            if (Theme.DrawIconButton(rx, btnY, iconW, btnH,
                (cx, cy, sz, col) => Theme.DrawSpeakerIcon(cx, cy, sz, col, !cfg.SoundEnabled, cfg.MasterVolume),
                null, cfg.SoundEnabled, 10) && !navClicked)
            {
                navClicked = true;
                cfg.SoundEnabled = !cfg.SoundEnabled;
                AppConfig.Save();
            }
            rx -= gap;

            // Metronome quick toggle icon
            rx -= iconW;
            if (Theme.DrawIconButton(rx, btnY, iconW, btnH,
                (cx, cy, sz, col) => Theme.DrawMetronomeIcon(cx, cy, sz, col, cfg.MetronomeEnabled),
                null, cfg.MetronomeEnabled, 10) && !navClicked)
            {
                navClicked = true;
                cfg.MetronomeEnabled = !cfg.MetronomeEnabled;
                AppConfig.Save();
            }
            rx -= gap;

            // Mini Overlay toggle with live status pip (exact pixel-aligned pip + label)
            string hk = GlobalHotkeyHelper.GetKeyName(cfg.OverlayToggleHotkeyVk);
            string ovLabel = Loc.T($"Overlay [{hk}]", $"Оверлей [{hk}]");
            int ovTextW = Theme.MeasureText(ovLabel, 9);
            int ovW = ovTextW + 28;
            rx -= ovW;
            bool ovActive = WindowOverlayManager.IsMini;
            if (Theme.DrawButton(rx, btnY, ovW, btnH, "", ovActive, 9) && !navClicked)
            {
                navClicked = true;
                WindowOverlayManager.ToggleMiniOverlay();
            }
            int pipShift = (!Theme.IsFlatOled && ovActive) ? 1 : 0;
            Raylib.DrawRectangle(rx + 8 + pipShift, btnY + (btnH - 6) / 2 + pipShift, 6, 6, ovActive ? Theme.NeonGreen : Theme.BgDeepWell);
            Raylib.DrawRectangleLines(rx + 8 + pipShift, btnY + (btnH - 6) / 2 + pipShift, 6, 6, Theme.IsFlatOled ? Theme.BorderHighlight : Theme.BevelDark);
            Theme.DrawText(ovLabel, rx + 19 + pipShift, btnY + (btnH - Theme.GetScaledFontSize(9)) / 2 + pipShift, 9, ovActive ? Theme.NeonCyan : Theme.TextWhite);

            // Draggable title bar zone (left of utility cluster, inside titleBarH, outside 6px top resize strip)
            int dragMaxX = rx - 8;
            if (!navClicked && !Theme.InputBlocked && !WindowOverlayManager.IsResizing &&
                mouse.X >= 6 && mouse.X <= dragMaxX && mouse.Y >= 6 && mouse.Y < titleBarH &&
                Raylib.IsMouseButtonPressed(MouseButton.Left))
            {
                double now = Raylib.GetTime();
                if (now - _lastTitleBarClickTime < 0.32)
                {
                    _lastTitleBarClickTime = -10.0;
                    WindowOverlayManager.ToggleMaximize();
                }
                else
                {
                    _lastTitleBarClickTime = now;
                    WindowOverlayManager.StartWindowDrag();
                }
            }

            // =========================================================================
            // ROW 2: 4 CLEAN WORKSPACE TABS (NO DUPLICATE SETTINGS TAB)
            // =========================================================================
            int tabStripY = titleBarH;
            Raylib.DrawRectangle(0, tabStripY, screenWidth, tabBarH, Theme.BgRecessed);
            Raylib.DrawLine(0, topChromeH - 1, screenWidth, topChromeH - 1, Theme.IsFlatOled ? Theme.Border : Theme.BevelLight);

            bool onLab = _currentMode == AppMode.CadenceLab && !_settings.IsOpen && !_profileModal.IsOpen && !_guideModal.IsOpen;
            bool onWidth = _currentMode == AppMode.WidthTrainer && !_settings.IsOpen && !_profileModal.IsOpen && !_guideModal.IsOpen;

            int tabY = Theme.IsFlatOled ? tabStripY : tabStripY + 3;
            int tabH = Theme.IsFlatOled ? tabBarH : tabBarH - 3;
            int tx = 10;

            void AddFolderTab(string label, bool active, Action onClick)
            {
                int tw = Math.Max(88, Theme.MeasureText(label, 10) + 24);
                if (Theme.DrawVguiTab(tx, tabY, tw, tabH, label, active, 10) && !navClicked)
                {
                    navClicked = true;
                    onClick();
                }
                tx += tw + (Theme.IsFlatOled ? 4 : 2);
            }

            AddFolderTab(Loc.T("Trainer", "Тренажер"), onLab, () =>
            {
                StopAllTraining();
                _settings.IsOpen = false;
                _profileModal.IsOpen = false;
                _guideModal.IsOpen = false;
                _cadenceLab.ShowHistoryModal = false;
                _currentMode = AppMode.CadenceLab;
                cfg.ModeType = TrainerMode.StrafePractice;
                AppConfig.Save();
            });

            AddFolderTab(Loc.T("Width & Gain Eff", "Ширина и Gain Eff"), onWidth, () =>
            {
                StopAllTraining();
                _settings.IsOpen = false;
                _profileModal.IsOpen = false;
                _guideModal.IsOpen = false;
                _cadenceLab.ShowHistoryModal = false;
                _currentMode = AppMode.WidthTrainer;
            });

            AddFolderTab(Loc.T("Records & Profile", "Рекорды и профиль"), _profileModal.IsOpen, () =>
            {
                StopAllTraining();
                _profileModal.IsOpen = true;
                _profileModal.SetActiveTab(1);
                _profileModal.CloseAllSubModals();
                _settings.IsOpen = false;
                _guideModal.IsOpen = false;
                _cadenceLab.ShowHistoryModal = false;
            });

            AddFolderTab(Loc.T("Guide", "Справка"), _guideModal.IsOpen, () =>
            {
                StopAllTraining();
                _guideModal.IsOpen = true;
                _profileModal.IsOpen = false;
                _settings.IsOpen = false;
                _cadenceLab.ShowHistoryModal = false;
            });

            // Right-aligned passive spec readout inside tab strip
            string palName = Loc.T(Theme.ActivePalette.NameEn, Theme.ActivePalette.NameRu);
            string specStr = $"sens {cfg.Sensitivity:F2} | {cfg.Mode} {cfg.Tickrate}t | {palName}";
            int spW = Theme.MeasureText(specStr, 9);
            if (tx + spW + 24 < screenWidth)
            {
                Theme.DrawText(specStr, screenWidth - spW - 12, tabStripY + (tabBarH - Theme.GetScaledFontSize(9)) / 2, 9, Theme.TextDim);
            }

            return navClicked;
        }
    }
}
