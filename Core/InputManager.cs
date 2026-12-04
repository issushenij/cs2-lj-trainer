using System;
using System.Numerics;
using Raylib_cs;

namespace LJTrainer.Core
{
    public class InputManager
    {
        public static InputManager Instance { get; } = new();

        public bool CursorLocked { get; private set; } = false;
        public float RawDeltaX { get; private set; }
        public float RawDeltaY { get; private set; }
        
        // Mouse Yaw & Pitch in degrees (matched to CS2 standard)
        public float DeltaYawDegrees { get; private set; }
        public float DeltaPitchDegrees { get; private set; }

        // Physical Keys
        public bool KeyA { get; private set; }
        public bool KeyD { get; private set; }
        public bool KeyW { get; private set; }
        public bool KeyS { get; private set; }
        public bool KeyJump { get; private set; }
        public bool KeyJumpPressed { get; private set; }
        public bool KeyDuck { get; private set; }
        public bool KeyRestart { get; private set; }

        // Virtual SOCD & One-Key Resolved Directional Keys
        public bool EffectiveKeyA { get; private set; }
        public bool EffectiveKeyD { get; private set; }

        // One-Key / SOCD Technique State
        public char OneKeyAnchorKey { get; private set; } = 'A';
        public char OneKeyTapKey { get; private set; } = 'D';
        public bool OneKeyAnchorHeld { get; private set; }
        public bool OneKeyTapDown { get; private set; }
        public bool OneKeyTapJustPressed { get; private set; }
        public bool OneKeyTapJustReleased { get; private set; }
        public bool OneKeyAnchorLost { get; private set; }

        private KeyboardKey _lastStrafeKeyPressed = KeyboardKey.Null;
        private bool _prevKeyA = false;
        private bool _prevKeyD = false;
        private bool _prevTapDown = false;
        private bool _skipNextMouseDelta = false;

        public void SetCursorLock(bool locked)
        {
            // Never call Raylib.EnableCursor() when already unlocked — GLFW warps the cursor to window center!
            if (CursorLocked == locked) return;

            if (locked)
            {
                _skipNextMouseDelta = true;
            }
            CursorLocked = locked;
            if (locked)
            {
                Raylib.DisableCursor();
            }
            else
            {
                Raylib.EnableCursor();
            }
            // GLFW DisableCursor/EnableCursor can overwrite or remove Win32 raw mouse registration;
            // immediately re-assert our unified RIDEV_INPUTSINK so both trainer and CS2 overlay guide work 100% of the time.
            GlobalRawMouseTracker.EnsureRegistered();
            GlobalRawMouseTracker.ClearTrainerDelta();
        }

        public void ToggleCursorLock()
        {
            SetCursorLock(!CursorLocked);
        }

        public void SetManualAnchorKey(char anchor)
        {
            if (anchor == 'A' || anchor == 'D')
            {
                OneKeyAnchorKey = anchor;
                OneKeyTapKey = anchor == 'A' ? 'D' : 'A';
            }
        }

        public void Update()
        {
            GlobalRawMouseTracker.ConsumeTrainerDelta(out int rawHwX, out int rawHwY);

            if (CursorLocked)
            {
                Vector2 rlDelta = Raylib.GetMouseDelta();
                if (_skipNextMouseDelta)
                {
                    _skipNextMouseDelta = false;
                    RawDeltaX = 0;
                    RawDeltaY = 0;
                    DeltaYawDegrees = 0;
                    DeltaPitchDegrees = 0;
                }
                else
                {
                    // Prefer true 1:1 hardware Win32 raw input counts (matches CS2 m_rawinput 1 and immune to GLFW/WinForms message conflicts);
                    // seamlessly fall back to Raylib.GetMouseDelta() if raw input is unavailable.
                    bool hasRawHw = rawHwX != 0 || rawHwY != 0;
                    RawDeltaX = hasRawHw ? rawHwX : rlDelta.X;
                    RawDeltaY = hasRawHw ? rawHwY : rlDelta.Y;

                    // CS2 Standard m_yaw / m_pitch (0.022f):
                    // Moving mouse RIGHT (delta.X > 0) -> Yaw increases (turns RIGHT)
                    // Moving mouse LEFT (delta.X < 0) -> Yaw decreases (turns LEFT)
                    DeltaYawDegrees = RawDeltaX * AppConfig.Instance.Sensitivity * AppConfig.Instance.YawFactor;

                    // Moving mouse UP (delta.Y < 0) -> Pitch increases (looks UP)
                    // Moving mouse DOWN (delta.Y > 0) -> Pitch decreases (looks DOWN)
                    DeltaPitchDegrees = -RawDeltaY * AppConfig.Instance.Sensitivity * 0.022f;
                }
            }
            else
            {
                RawDeltaX = 0;
                RawDeltaY = 0;
                DeltaYawDegrees = 0;
                DeltaPitchDegrees = 0;
            }

            bool rawA = Raylib.IsKeyDown(KeyboardKey.A);
            bool rawD = Raylib.IsKeyDown(KeyboardKey.D);
            KeyA = rawA;
            KeyD = rawD;

            bool aJustPressed = rawA && !_prevKeyA;
            bool dJustPressed = rawD && !_prevKeyD;
            _prevKeyA = rawA;
            _prevKeyD = rawD;

            KeyW = Raylib.IsKeyDown(KeyboardKey.W);
            KeyS = Raylib.IsKeyDown(KeyboardKey.S);
            KeyJump = Raylib.IsKeyDown(KeyboardKey.Space);
            KeyJumpPressed = Raylib.IsKeyPressed(KeyboardKey.Space) ||
                             (CursorLocked && (Raylib.GetMouseWheelMove() < 0 || Raylib.IsMouseButtonPressed(MouseButton.Left)));
            KeyDuck = Raylib.IsKeyDown(KeyboardKey.LeftControl) || Raylib.IsKeyDown(KeyboardKey.C);
            KeyRestart = Raylib.IsKeyPressed(KeyboardKey.R);

            var cfg = AppConfig.Instance;
            if (cfg.Technique == StrafeTechnique.OneKey)
            {
                // Pure Hardware/Software SOCD (Last-Input Priority / Null Binds):
                // Whichever key was pressed last takes 100% priority.
                if (aJustPressed) _lastStrafeKeyPressed = KeyboardKey.A;
                else if (dJustPressed) _lastStrafeKeyPressed = KeyboardKey.D;

                if (cfg.OneKeyAnchorMode == OneKeyAnchor.HoldA || cfg.OneKeyAnchorMode == OneKeyAnchor.HoldD)
                {
                    bool anchorIsA = cfg.OneKeyAnchorMode == OneKeyAnchor.HoldA;
                    OneKeyAnchorKey = anchorIsA ? 'A' : 'D';
                    OneKeyTapKey = anchorIsA ? 'D' : 'A';

                    bool anchorHeld = anchorIsA ? rawA : rawD;
                    bool tapHeld = anchorIsA ? rawD : rawA;

                    OneKeyAnchorHeld = anchorHeld;
                    OneKeyTapDown = tapHeld;

                    // SOCD resolution with explicit anchor:
                    // When both held, tap key overrides anchor (or last-input priority)
                    if (rawA && rawD)
                    {
                        EffectiveKeyA = !anchorIsA;
                        EffectiveKeyD = anchorIsA;
                    }
                    else
                    {
                        EffectiveKeyA = rawA;
                        EffectiveKeyD = rawD;
                    }

                    // Anchor lost if player taps the tap key while anchor was released
                    OneKeyAnchorLost = !anchorHeld && tapHeld;
                }
                else
                {
                    // Auto SOCD (Last-Input Priority)
                    if (rawA && rawD)
                    {
                        if (_lastStrafeKeyPressed == KeyboardKey.Null)
                            _lastStrafeKeyPressed = KeyboardKey.D;

                        EffectiveKeyA = _lastStrafeKeyPressed == KeyboardKey.A;
                        EffectiveKeyD = _lastStrafeKeyPressed == KeyboardKey.D;
                        OneKeyTapKey = _lastStrafeKeyPressed == KeyboardKey.A ? 'A' : 'D';
                        OneKeyAnchorKey = _lastStrafeKeyPressed == KeyboardKey.A ? 'D' : 'A';
                        OneKeyTapDown = true;
                        OneKeyAnchorHeld = true;
                    }
                    else if (rawA)
                    {
                        EffectiveKeyA = true;
                        EffectiveKeyD = false;
                        _lastStrafeKeyPressed = KeyboardKey.A;
                        OneKeyAnchorKey = 'A';
                        OneKeyTapKey = 'D';
                        OneKeyTapDown = false;
                        OneKeyAnchorHeld = true;
                    }
                    else if (rawD)
                    {
                        EffectiveKeyA = false;
                        EffectiveKeyD = true;
                        _lastStrafeKeyPressed = KeyboardKey.D;
                        OneKeyAnchorKey = 'D';
                        OneKeyTapKey = 'A';
                        OneKeyTapDown = false;
                        OneKeyAnchorHeld = true;
                    }
                    else
                    {
                        EffectiveKeyA = false;
                        EffectiveKeyD = false;
                        OneKeyTapDown = false;
                        OneKeyAnchorHeld = false;
                    }

                    OneKeyAnchorLost = false;
                }

                OneKeyTapJustPressed = OneKeyTapDown && !_prevTapDown;
                OneKeyTapJustReleased = !OneKeyTapDown && _prevTapDown;
                _prevTapDown = OneKeyTapDown;
            }
            else
            {
                // Classic Mode
                EffectiveKeyA = rawA;
                EffectiveKeyD = rawD;
                OneKeyAnchorHeld = false;
                OneKeyTapDown = false;
                OneKeyTapJustPressed = false;
                OneKeyTapJustReleased = false;
                OneKeyAnchorLost = false;
                _prevTapDown = false;
            }
        }
    }
}
