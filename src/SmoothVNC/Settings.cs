// SmoothVNC - a Windows VNC viewer for macOS Screen Sharing
// Copyright (c) 2026 Pradyumna DP. Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.IO;

namespace SmoothVnc
{
    /// <summary>Simple key=value settings in %APPDATA%\SmoothVNC\settings.ini.</summary>
    sealed class Settings
    {
        public string Host = "", User = "", Password = "";
        public int Port = 5900;
        public bool Remember = true;
        public bool CtrlIsCmd = true;
        public bool Fit = true;
        public Quality Quality = Quality.Auto;
        public int ScrollLines = 3;
        public int TypingDelayMs = 4;

        static string Dir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SmoothVNC"); } }
        static string FilePath { get { return Path.Combine(Dir, "settings.ini"); } }

        public static Settings Load()
        {
            var s = new Settings();
            try
            {
                if (!File.Exists(FilePath)) return s;
                var d = new Dictionary<string, string>();
                foreach (var line in File.ReadAllLines(FilePath))
                {
                    int i = line.IndexOf('=');
                    if (i > 0) d[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
                }
                string v;
                if (d.TryGetValue("host", out v)) s.Host = v;
                if (d.TryGetValue("port", out v)) int.TryParse(v, out s.Port);
                if (d.TryGetValue("user", out v)) s.User = v;
                if (d.TryGetValue("password", out v) && v.Length > 0) s.Password = Native.Unprotect(v);
                if (d.TryGetValue("remember", out v)) s.Remember = v == "1";
                if (d.TryGetValue("ctrlIsCmd", out v)) s.CtrlIsCmd = v == "1";
                if (d.TryGetValue("fit", out v)) s.Fit = v == "1";
                if (d.TryGetValue("quality", out v)) { Quality q; if (Enum.TryParse(v, out q)) s.Quality = q; }
                if (d.TryGetValue("scrollLines", out v)) int.TryParse(v, out s.ScrollLines);
                if (d.TryGetValue("typingDelayMs", out v)) int.TryParse(v, out s.TypingDelayMs);
                if (s.ScrollLines < 1) s.ScrollLines = 1;
            }
            catch { }
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                File.WriteAllLines(FilePath, new[]
                {
                    "host=" + Host, "port=" + Port, "user=" + User,
                    "password=" + (Remember && Password.Length > 0 ? Native.Protect(Password) : ""),
                    "remember=" + (Remember ? "1" : "0"),
                    "ctrlIsCmd=" + (CtrlIsCmd ? "1" : "0"),
                    "fit=" + (Fit ? "1" : "0"),
                    "quality=" + Quality,
                    "scrollLines=" + ScrollLines,
                    "typingDelayMs=" + TypingDelayMs,
                });
            }
            catch { }
        }
    }
}
