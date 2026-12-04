// SmoothVNC - a Windows VNC viewer for macOS Screen Sharing
// Copyright (c) 2026 Pradyumna DP. Licensed under the MIT License.

using System;
using System.Windows.Forms;

namespace SmoothVnc
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            try { if (Environment.OSVersion.Platform == PlatformID.Win32NT) Native.SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += (o, e) => MessageBox.Show(e.Exception.Message, "SmoothVNC", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            Application.Run(new MainForm());
        }
    }
}
