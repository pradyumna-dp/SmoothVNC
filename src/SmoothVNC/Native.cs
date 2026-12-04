// SmoothVNC - a Windows VNC viewer for macOS Screen Sharing
// Copyright (c) 2026 Pradyumna DP. Licensed under the MIT License.

using System;
using System.Runtime.InteropServices;
using System.Text;

namespace SmoothVnc
{
    static class Native
    {
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] public static extern IntPtr GetKeyboardLayout(uint thread);
        [DllImport("user32.dll")] public static extern bool GetKeyboardState(byte[] state);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int ToUnicodeEx(uint vk, uint scan, byte[] state, StringBuilder buf, int bufSize, uint flags, IntPtr hkl);
        [DllImport("user32.dll")] public static extern uint MapVirtualKey(uint code, uint mapType);
        [DllImport("user32.dll")] public static extern short GetKeyState(int vk);

        // low-level keyboard hook (to capture Win key / Alt+Tab while the view is focused)
        public delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr hMod, uint thread);
        [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetModuleHandle(string name);
        [StructLayout(LayoutKind.Sequential)]
        public struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr extra; }

        // cursors
        [StructLayout(LayoutKind.Sequential)]
        public struct ICONINFO { public bool fIcon; public int xHotspot, yHotspot; public IntPtr hbmMask, hbmColor; }
        [DllImport("user32.dll")] public static extern IntPtr CreateIconIndirect(ref ICONINFO info);
        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateBitmap(int w, int h, uint planes, uint bpp, byte[] bits);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr h);

        // DPAPI (encrypts the saved password for the current Windows user)
        [StructLayout(LayoutKind.Sequential)] struct BLOB { public int cb; public IntPtr pb; }
        [DllImport("crypt32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CryptProtectData(ref BLOB inp, string desc, IntPtr ent, IntPtr res, IntPtr prompt, int flags, ref BLOB outp);
        [DllImport("crypt32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CryptUnprotectData(ref BLOB inp, IntPtr desc, IntPtr ent, IntPtr res, IntPtr prompt, int flags, ref BLOB outp);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr h);

        static byte[] Dpapi(byte[] data, bool protect)
        {
            var inp = new BLOB { cb = data.Length, pb = Marshal.AllocHGlobal(Math.Max(1, data.Length)) };
            Marshal.Copy(data, 0, inp.pb, data.Length);
            var outp = new BLOB();
            try
            {
                bool ok = protect ? CryptProtectData(ref inp, "SmoothVNC", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, ref outp)
                                  : CryptUnprotectData(ref inp, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, ref outp);
                if (!ok) return null;
                var r = new byte[outp.cb];
                Marshal.Copy(outp.pb, r, 0, outp.cb);
                return r;
            }
            finally { Marshal.FreeHGlobal(inp.pb); if (outp.pb != IntPtr.Zero) LocalFree(outp.pb); }
        }

        public static string Protect(string s)
        {
            try { var r = Dpapi(Encoding.UTF8.GetBytes(s), true); return r == null ? "" : Convert.ToBase64String(r); } catch { return ""; }
        }
        public static string Unprotect(string s)
        {
            try { var r = Dpapi(Convert.FromBase64String(s), false); return r == null ? "" : Encoding.UTF8.GetString(r); } catch { return ""; }
        }
    }
}
