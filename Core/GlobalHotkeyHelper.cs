using System;
using System.Runtime.InteropServices;

namespace LJTrainer.Core
{
    /// <summary>
    /// Global Win32 hotkey edge-trigger detector & interactive key-binding helper.
    /// Works even when CS2 is focused or the main LJTrainer window is minimized to the system tray.
    /// </summary>
    public static class GlobalHotkeyHelper
    {
        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        private static bool _prevOverlayHotkeyDown = false;
        private static int _lastPolledVk = -1;
        private static readonly bool[] _capturePrevDown = new bool[256];

        // Candidate virtual keys supported for user binding
        private static readonly int[] BindableVks =
        {
            // F1..F12
            0x70, 0x71, 0x72, 0x73, 0x74, 0x75, 0x76, 0x77, 0x78, 0x79, 0x7A, 0x7B,
            // Insert, Delete, Home, End, PgUp, PgDn, Pause, ScrollLock, CapsLock
            0x2D, 0x2E, 0x24, 0x23, 0x21, 0x22, 0x13, 0x91, 0x14,
            // Mouse X1 (Mouse4), X2 (Mouse5), Middle (Mouse3)
            0x04, 0x05, 0x06,
            // Numpad 0..9 and operators
            0x60, 0x61, 0x62, 0x63, 0x64, 0x65, 0x66, 0x67, 0x68, 0x69, 0x6A, 0x6B, 0x6D, 0x6E, 0x6F,
            // OEM punctuation (`~ - = [ ] \ ; ' , . /)
            0xC0, 0xBD, 0xBB, 0xDB, 0xDD, 0xDC, 0xBA, 0xDE, 0xBC, 0xBE, 0xBF,
            // Digits 0..9
            0x30, 0x31, 0x32, 0x33, 0x34, 0x35, 0x36, 0x37, 0x38, 0x39,
            // Letters A..Z
            0x41, 0x42, 0x43, 0x44, 0x45, 0x46, 0x47, 0x48, 0x49, 0x4A, 0x4B, 0x4C, 0x4D,
            0x4E, 0x4F, 0x50, 0x51, 0x52, 0x53, 0x54, 0x55, 0x56, 0x57, 0x58, 0x59, 0x5A
        };

        public static bool IsKeyDown(int vk)
        {
            if (vk <= 0 || vk >= 256) return false;
            return (GetAsyncKeyState(vk) & 0x8000) != 0;
        }

        /// <summary>
        /// Returns true on the single frame when the configured global overlay toggle hotkey is newly pressed.
        /// </summary>
        public static bool PollOverlayToggleHotkey(int vk)
        {
            if (vk <= 0 || vk >= 256)
            {
                _prevOverlayHotkeyDown = false;
                _lastPolledVk = vk;
                return false;
            }

            if (_lastPolledVk != vk)
            {
                _lastPolledVk = vk;
                _prevOverlayHotkeyDown = IsKeyDown(vk);
                return false;
            }

            bool downNow = IsKeyDown(vk);
            bool pressed = downNow && !_prevOverlayHotkeyDown;
            _prevOverlayHotkeyDown = downNow;
            return pressed;
        }

        public static void BeginKeyCapture()
        {
            for (int vk = 0; vk < 256; vk++)
            {
                _capturePrevDown[vk] = IsKeyDown(vk);
            }
        }

        /// <summary>
        /// Polls for any newly pressed bindable key during Settings hotkey capture.
        /// Returns: 1 = captured new key (out vk), -1 = cancelled (ESC), 2 = unbound (Backspace), 0 = still waiting.
        /// </summary>
        public static int PollKeyCapture(out int capturedVk)
        {
            capturedVk = 0;

            bool escDown = IsKeyDown(0x1B);
            bool escPressed = escDown && !_capturePrevDown[0x1B];
            _capturePrevDown[0x1B] = escDown;
            if (escPressed) return -1;

            bool bsDown = IsKeyDown(0x08);
            bool bsPressed = bsDown && !_capturePrevDown[0x08];
            _capturePrevDown[0x08] = bsDown;
            if (bsPressed) return 2;

            foreach (int vk in BindableVks)
            {
                bool down = IsKeyDown(vk);
                bool pressed = down && !_capturePrevDown[vk];
                _capturePrevDown[vk] = down;
                if (pressed)
                {
                    capturedVk = vk;
                    _lastPolledVk = vk;
                    _prevOverlayHotkeyDown = true;
                    return 1;
                }
            }

            return 0;
        }

        public static string GetKeyName(int vk)
        {
            if (vk <= 0) return Loc.T("None", "Нет");
            if (vk >= 0x70 && vk <= 0x7B) return $"F{vk - 0x6F}";
            if (vk >= 0x30 && vk <= 0x39) return ((char)vk).ToString();
            if (vk >= 0x41 && vk <= 0x5A) return ((char)vk).ToString();
            if (vk >= 0x60 && vk <= 0x69) return $"NUM{vk - 0x60}";

            return vk switch
            {
                0x04 => "MOUSE3",
                0x05 => "MOUSE4",
                0x06 => "MOUSE5",
                0x13 => "PAUSE",
                0x14 => "CAPS",
                0x21 => "PGUP",
                0x22 => "PGDN",
                0x23 => "END",
                0x24 => "HOME",
                0x2D => "INS",
                0x2E => "DEL",
                0x6A => "NUM*",
                0x6B => "NUM+",
                0x6D => "NUM-",
                0x6E => "NUM.",
                0x6F => "NUM/",
                0x91 => "SCRLK",
                0xBA => ";",
                0xBB => "=",
                0xBC => ",",
                0xBD => "-",
                0xBE => ".",
                0xBF => "/",
                0xC0 => "~",
                0xDB => "[",
                0xDC => "\\",
                0xDD => "]",
                0xDE => "'",
                _ => $"VK_{vk:X2}"
            };
        }
    }
}
