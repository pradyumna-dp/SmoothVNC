// SmoothVNC - a Windows VNC viewer for macOS Screen Sharing
// Copyright (c) 2026 Pradyumna DP. Licensed under the MIT License.

using System.Reflection;

namespace SmoothVnc
{
    static class AppInfo
    {
        public const string RepoUrl = "https://github.com/pradyumna-dp/smoothvnc";
        public const string Publisher = "Pradyumna DP";
        public const string Description = "A Windows VNC viewer for macOS Screen Sharing.";

        public static string Version
        {
            get
            {
                var a = (AssemblyInformationalVersionAttribute[])typeof(AppInfo).Assembly
                    .GetCustomAttributes(typeof(AssemblyInformationalVersionAttribute), false);
                return a.Length > 0 ? a[0].InformationalVersion : "dev";
            }
        }

        public static string Copyright
        {
            get
            {
                var a = (AssemblyCopyrightAttribute[])typeof(AppInfo).Assembly
                    .GetCustomAttributes(typeof(AssemblyCopyrightAttribute), false);
                return a.Length > 0 ? a[0].Copyright : "";
            }
        }
    }
}
