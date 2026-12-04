using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace LJTrainer.Core
{
    /// <summary>
    /// Passive Win32 Raw Input (RIDEV_INPUTSINK) mouse delta tracker for the live CS2 strafe width guide.
    /// Reads hardware mouse counts directly from Windows even while CS2 has window focus.
    /// Does NOT hook, modify, or touch the game process in any way.
    /// </summary>
    public static class GlobalRawMouseTracker
    {
        private const int WM_INPUT = 0x00FF;
        private const uint RID_INPUT = 0x10000003;
        private const uint RIM_TYPEMOUSE = 0;
        private const ushort MOUSE_MOVE_ABSOLUTE = 0x0001;
        private const uint RIDEV_INPUTSINK = 0x00000100;
        private const uint RIDEV_REMOVE = 0x00000001;
        private const ushort HID_USAGE_PAGE_GENERIC = 0x01;
        private const ushort HID_USAGE_GENERIC_MOUSE = 0x02;

        private const int VK_A = 0x41;
        private const int VK_D = 0x44;

        [StructLayout(LayoutKind.Sequential)]
        private struct RAWINPUTDEVICE
        {
            public ushort usUsagePage;
            public ushort usUsage;
            public uint dwFlags;
            public IntPtr hwndTarget;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RAWINPUTHEADER
        {
            public uint dwType;
            public uint dwSize;
            public IntPtr hDevice;
            public IntPtr wParam;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct RAWMOUSE
        {
            [FieldOffset(0)] public ushort usFlags;
            [FieldOffset(4)] public uint ulButtons;
            [FieldOffset(8)] public uint ulRawButtons;
            [FieldOffset(12)] public int lLastX;
            [FieldOffset(16)] public int lLastY;
            [FieldOffset(20)] public uint ulExtraInformation;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RAWINPUT_MOUSE
        {
            public RAWINPUTHEADER header;
            public RAWMOUSE mouse;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] pRawInputDevices, uint uiNumDevices, uint cbSize);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint GetRawInputData(IntPtr hRawInput, uint uiCommand, IntPtr pData, ref uint pcbSize, uint cbSizeHeader);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        private sealed class RawInputSinkWindow : NativeWindow
        {
            private static readonly IntPtr HWND_MESSAGE = new(-3);

            public RawInputSinkWindow()
            {
                CreateHandle(new CreateParams
                {
                    Caption = "LJTrainerRawMouseSink",
                    Parent = HWND_MESSAGE
                });
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == WM_INPUT)
                {
                    ProcessRawInput(m.LParam);
                }
                base.WndProc(ref m);
            }
        }

        private static RawInputSinkWindow? _sinkWindow;
        private static int _accumRawX = 0;
        private static int _trainerRawX = 0;
        private static int _trainerRawY = 0;
        private static bool _initialized = false;

        public static void EnsureRegistered()
        {
            if (!_initialized || _sinkWindow == null || _sinkWindow.Handle == IntPtr.Zero)
            {
                Initialize();
                return;
            }
            try
            {
                var rid = new RAWINPUTDEVICE[]
                {
                    new RAWINPUTDEVICE
                    {
                        usUsagePage = HID_USAGE_PAGE_GENERIC,
                        usUsage = HID_USAGE_GENERIC_MOUSE,
                        dwFlags = RIDEV_INPUTSINK,
                        hwndTarget = _sinkWindow.Handle
                    }
                };
                RegisterRawInputDevices(rid, 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
            }
            catch { }
        }

        public static void ClearTrainerDelta()
        {
            Interlocked.Exchange(ref _trainerRawX, 0);
            Interlocked.Exchange(ref _trainerRawY, 0);
        }

        public static void ConsumeTrainerDelta(out int dx, out int dy)
        {
            dx = Interlocked.Exchange(ref _trainerRawX, 0);
            dy = Interlocked.Exchange(ref _trainerRawY, 0);
        }

        // Quick-cycle presets and realistic 8-strafe LJ decay sequence
        private static readonly float[] QuickTargets = { 30f, 35f, 40f, 45f };
        private static readonly float[] DecayTargets = { 50f, 42f, 36f, 32f, 29f, 26f, 23f, 20f };

        // Live telemetry read by both embedded and detached width guides
        public static bool IsReady => _initialized;
        public static float SignedSweepDeg { get; private set; } = 0f;
        public static float GhostSignedDeg { get; private set; } = 0f;
        public static float CurrentAbsDeg => MathF.Abs(SignedSweepDeg);
        public static bool? ActiveDirRight { get; private set; } = null;
        public static int StrafeStepIndex { get; private set; } = 0;
        public static bool KeyADown { get; private set; } = false;
        public static bool KeyDDown { get; private set; } = false;

        public static float LastCompletedDeg { get; private set; } = 0f;
        public static bool LastCompletedHit { get; private set; } = false;
        public static bool LastCompletedOver { get; private set; } = false;
        public static float LastCompletedAnim { get; private set; } = 0f;

        // Smooth glow hold pulse (stays bright ~110ms when target reached so peripheral vision catches fast strafes)
        public static float TargetGlowLevel { get; private set; } = 0f;
        public static float OvershootGlowLevel { get; private set; } = 0f;

        private static float _idleSeconds = 0f;
        private static float _reverseAccumDeg = 0f;
        private static float _strafeElapsedSec = 0f;

        public static bool IsDecayPreset => AppConfig.Instance.OverlayGuideUseDecay;
        public static float TargetToleranceDeg => AppConfig.Instance.OverlayGuideToleranceDeg;

        public static float CurrentTargetDeg => IsDecayPreset
            ? DecayTargets[StrafeStepIndex % DecayTargets.Length]
            : AppConfig.Instance.OverlayGuideTargetDeg;

        public static bool IsInTargetZone
        {
            get
            {
                float t = CurrentTargetDeg;
                float tol = TargetToleranceDeg;
                float a = CurrentAbsDeg;
                return a >= (t - tol) && a <= (t + tol);
            }
        }

        public static bool IsOvershoot => CurrentAbsDeg > (CurrentTargetDeg + TargetToleranceDeg);

        public static string CurrentPresetLabel => IsDecayPreset
            ? $"S{StrafeStepIndex + 1}:{CurrentTargetDeg:F0}°"
            : $"{CurrentTargetDeg:F0}°";

        public static void CyclePreset()
        {
            var cfg = AppConfig.Instance;
            if (cfg.OverlayGuideUseDecay)
            {
                cfg.OverlayGuideUseDecay = false;
                cfg.OverlayGuideTargetDeg = QuickTargets[0];
            }
            else
            {
                int nextIdx = -1;
                for (int i = 0; i < QuickTargets.Length; i++)
                {
                    if (QuickTargets[i] > cfg.OverlayGuideTargetDeg + 0.5f)
                    {
                        nextIdx = i;
                        break;
                    }
                }
                if (nextIdx >= 0)
                {
                    cfg.OverlayGuideTargetDeg = QuickTargets[nextIdx];
                }
                else
                {
                    cfg.OverlayGuideUseDecay = true;
                }
            }
            AppConfig.Save();
            ResetLiveState();
        }

        public static void ResetLiveState()
        {
            SignedSweepDeg = 0f;
            GhostSignedDeg = 0f;
            ActiveDirRight = null;
            StrafeStepIndex = 0;
            _idleSeconds = 0f;
            _reverseAccumDeg = 0f;
            _strafeElapsedSec = 0f;
            LastCompletedAnim = 0f;
            TargetGlowLevel = 0f;
            OvershootGlowLevel = 0f;
        }

        public static void Initialize()
        {
            if (_initialized) return;
            try
            {
                _sinkWindow = new RawInputSinkWindow();
                var rid = new RAWINPUTDEVICE[]
                {
                    new RAWINPUTDEVICE
                    {
                        usUsagePage = HID_USAGE_PAGE_GENERIC,
                        usUsage = HID_USAGE_GENERIC_MOUSE,
                        dwFlags = RIDEV_INPUTSINK,
                        hwndTarget = _sinkWindow.Handle
                    }
                };

                _initialized = RegisterRawInputDevices(rid, 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
                if (!_initialized)
                {
                    _sinkWindow.DestroyHandle();
                    _sinkWindow = null;
                }
            }
            catch
            {
                _initialized = false;
            }
        }

        private static void ProcessRawInput(IntPtr hRawInput)
        {
            uint size = 0;
            uint headerSize = (uint)Marshal.SizeOf<RAWINPUTHEADER>();
            if (GetRawInputData(hRawInput, RID_INPUT, IntPtr.Zero, ref size, headerSize) != 0 || size == 0 || size > 256)
                return;

            IntPtr buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                if (GetRawInputData(hRawInput, RID_INPUT, buffer, ref size, headerSize) == size)
                {
                    var raw = Marshal.PtrToStructure<RAWINPUT_MOUSE>(buffer);
                    if (raw.header.dwType == RIM_TYPEMOUSE && (raw.mouse.usFlags & MOUSE_MOVE_ABSOLUTE) == 0)
                    {
                        if (raw.mouse.lLastX != 0)
                        {
                            Interlocked.Add(ref _accumRawX, raw.mouse.lLastX);
                            Interlocked.Add(ref _trainerRawX, raw.mouse.lLastX);
                        }
                        if (raw.mouse.lLastY != 0)
                        {
                            Interlocked.Add(ref _trainerRawY, raw.mouse.lLastY);
                        }
                    }
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        public static void Update(float frameDt)
        {
            var cfg = AppConfig.Instance;
            float safeDt = Math.Clamp(frameDt, 0.0005f, 0.1f);
            LastCompletedAnim = MathF.Max(0f, LastCompletedAnim - safeDt * 1.4f);

            int rawX = Interlocked.Exchange(ref _accumRawX, 0);
            KeyADown = (GetAsyncKeyState(VK_A) & 0x8000) != 0;
            KeyDDown = (GetAsyncKeyState(VK_D) & 0x8000) != 0;

            float deltaYawDeg = rawX * cfg.Sensitivity * cfg.YawFactor;
            float revThresh = Math.Clamp(cfg.OverlayGuideReversalFilterDeg, 0.3f, 5.0f);
            float idleReset = Math.Clamp(cfg.OverlayGuideIdleResetSec, 0.20f, 1.50f);

            if (MathF.Abs(deltaYawDeg) > 0.015f)
            {
                _idleSeconds = 0f;
                bool moveRight = deltaYawDeg > 0f;

                if (ActiveDirRight == null)
                {
                    ActiveDirRight = moveRight;
                    SignedSweepDeg = deltaYawDeg;
                    _reverseAccumDeg = 0f;
                    _strafeElapsedSec = 0f;
                }
                else if (moveRight == ActiveDirRight.Value)
                {
                    SignedSweepDeg += deltaYawDeg;
                    _reverseAccumDeg = 0f;
                }
                else
                {
                    _reverseAccumDeg += MathF.Abs(deltaYawDeg);
                    if (_reverseAccumDeg >= revThresh)
                    {
                        float prevAbs = MathF.Abs(SignedSweepDeg);
                        if (prevAbs >= 5.0f)
                        {
                            float target = CurrentTargetDeg;
                            float tol = TargetToleranceDeg;
                            float diff = prevAbs - target;
                            LastCompletedDeg = prevAbs;
                            LastCompletedHit = MathF.Abs(diff) <= tol;
                            LastCompletedOver = diff > tol;
                            LastCompletedAnim = 1.0f;

                            if (IsDecayPreset)
                            {
                                StrafeStepIndex = (StrafeStepIndex + 1) % DecayTargets.Length;
                            }
                        }

                        ActiveDirRight = moveRight;
                        SignedSweepDeg = moveRight ? _reverseAccumDeg : -_reverseAccumDeg;
                        _reverseAccumDeg = 0f;
                        _strafeElapsedSec = 0f;
                    }
                }

                SignedSweepDeg = Math.Clamp(SignedSweepDeg, -95f, 95f);
            }
            else
            {
                _idleSeconds += safeDt;
                if (_idleSeconds > idleReset)
                {
                    float decay = 1f - MathF.Exp(-14f * safeDt);
                    SignedSweepDeg *= (1f - decay);
                    if (MathF.Abs(SignedSweepDeg) < 0.15f)
                    {
                        SignedSweepDeg = 0f;
                        GhostSignedDeg = 0f;
                        ActiveDirRight = null;
                        StrafeStepIndex = 0;
                        _reverseAccumDeg = 0f;
                        _strafeElapsedSec = 0f;
                    }
                }
            }

            // Update smooth ideal turn-speed Ghost Pacer (matches CKZ optimal constant angular speed)
            if (ActiveDirRight != null)
            {
                _strafeElapsedSec += safeDt;
                float targetDeg = CurrentTargetDeg;
                float durMs = IsDecayPreset
                    ? ((StrafeStepIndex % DecayTargets.Length) == 0 ? 105f : 92f)
                    : Math.Clamp(cfg.TargetStrafeDurationMs, 65f, 145f);
                float idealOmega = targetDeg / MathF.Max(0.04f, durMs / 1000f);
                float gMag = MathF.Min(targetDeg, idealOmega * _strafeElapsedSec);
                GhostSignedDeg = (ActiveDirRight.Value ? 1f : -1f) * gMag;
            }
            else
            {
                GhostSignedDeg = 0f;
            }

            // Update smooth glow pulse levels for GlowBar visual mode
            bool hitNow = IsInTargetZone;
            bool overNow = IsOvershoot && cfg.OverlayGuideShowOvershoot;

            if (hitNow)
                TargetGlowLevel = 1.0f;
            else
                TargetGlowLevel = MathF.Max(0f, TargetGlowLevel - safeDt * 7.5f); // ~130ms clean visual afterglow

            if (overNow)
                OvershootGlowLevel = 1.0f;
            else
                OvershootGlowLevel = MathF.Max(0f, OvershootGlowLevel - safeDt * 7.5f);
        }

        public static void Dispose()
        {
            if (!_initialized) return;
            _initialized = false;
            try
            {
                var rid = new RAWINPUTDEVICE[]
                {
                    new RAWINPUTDEVICE
                    {
                        usUsagePage = HID_USAGE_PAGE_GENERIC,
                        usUsage = HID_USAGE_GENERIC_MOUSE,
                        dwFlags = RIDEV_REMOVE,
                        hwndTarget = IntPtr.Zero
                    }
                };
                RegisterRawInputDevices(rid, 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
            }
            catch { }

            try
            {
                _sinkWindow?.DestroyHandle();
                _sinkWindow = null;
            }
            catch { }
        }
    }
}
