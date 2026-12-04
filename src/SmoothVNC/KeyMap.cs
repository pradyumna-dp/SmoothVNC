// SmoothVNC - a Windows VNC viewer for macOS Screen Sharing
// Copyright (c) 2026 Pradyumna DP. Licensed under the MIT License.

using System.Text;
using System.Windows.Forms;

namespace SmoothVnc
{
    /// <summary>
    /// Windows keys -> X11 keysyms. macOS Screen Sharing maps Alt_L -> Command and Meta_L -> Option.
    /// </summary>
    static class KeyMap
    {
        public const uint Shift = 0xffe1, Control = 0xffe3, Option = 0xffe7 /*Meta_L*/, Command = 0xffe9 /*Alt_L*/;
        public const uint Return = 0xff0d, Tab = 0xff09, BackSpace = 0xff08, Escape = 0xff1b, Space = 0x20;
        public const uint Up = 0xff52, Down = 0xff54, Left = 0xff51, Right = 0xff53;

        /// <param name="ctrlIsCmd">PC Ctrl acts as ⌘ and the Windows key acts as Control.</param>
        public static uint Special(Keys k, bool ctrlIsCmd)
        {
            switch (k)
            {
                case Keys.ShiftKey: case Keys.LShiftKey: case Keys.RShiftKey: return Shift;
                case Keys.ControlKey: case Keys.LControlKey: case Keys.RControlKey: return ctrlIsCmd ? Command : Control;
                case Keys.LWin: case Keys.RWin: return ctrlIsCmd ? Control : Option;
                case Keys.Menu: case Keys.LMenu: case Keys.RMenu: return ctrlIsCmd ? Option : Command;
                case Keys.Back: return BackSpace;
                case Keys.Tab: return Tab;
                case Keys.Return: return Return;
                case Keys.Escape: return Escape;
                case Keys.Space: return Space;
                case Keys.Delete: return 0xffff;
                case Keys.Insert: return 0xff63;
                case Keys.Home: return 0xff50;
                case Keys.End: return 0xff57;
                case Keys.PageUp: return 0xff55;
                case Keys.PageDown: return 0xff56;
                case Keys.Left: return Left;
                case Keys.Up: return Up;
                case Keys.Right: return Right;
                case Keys.Down: return Down;
                case Keys.CapsLock: return 0xffe5;
                case Keys.Apps: return 0xff67;
                case Keys.PrintScreen: return 0xff61;
                case Keys.Pause: return 0xff13;
                case Keys.Scroll: return 0xff14;
                case Keys.NumLock: return 0xff7f;
            }
            if (k >= Keys.F1 && k <= Keys.F24) return 0xffbe + (uint)(k - Keys.F1);
            return 0;
        }

        static readonly byte[] state = new byte[256];

        /// <summary>The character a key produces with the current Shift/Caps state but ignoring Ctrl/Alt/Win.</summary>
        public static char CharFor(Keys k)
        {
            Native.GetKeyboardState(state);
            state[0x11] = state[0xA2] = state[0xA3] = 0; // ctrl
            state[0x12] = state[0xA4] = state[0xA5] = 0; // alt
            state[0x5B] = state[0x5C] = 0;              // win
            var sb = new StringBuilder(8);
            uint vk = (uint)k;
            int n = Native.ToUnicodeEx(vk, Native.MapVirtualKey(vk, 0), state, sb, sb.Capacity, 4, Native.GetKeyboardLayout(0));
            if (n == 1 && sb[0] >= 0x20) return sb[0];
            return '\0';
        }

        public static uint ForChar(char c)
        {
            if (c == '\n') return Return;
            if (c == '\t') return Tab;
            if (c < 0x100) return c;
            return 0x01000000u | c;
        }

        /// <summary>Whether this character needs Shift on a US Mac keyboard layout.</summary>
        public static bool NeedsShift(char c)
        {
            return (c >= 'A' && c <= 'Z') || "~!@#$%^&*()_+{}|:\"<>?".IndexOf(c) >= 0;
        }
    }
}
