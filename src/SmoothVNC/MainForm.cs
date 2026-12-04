// SmoothVNC - a Windows VNC viewer for macOS Screen Sharing
// Copyright (c) 2026 Pradyumna DP. Licensed under the MIT License.

using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace SmoothVnc
{
    sealed class MainForm : Form
    {
        readonly Settings settings = Settings.Load();
        readonly VncView view = new VncView();
        readonly Panel host = new Panel { Dock = DockStyle.Fill, BackColor = Color.Black };
        readonly ToolStrip bar = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, RenderMode = ToolStripRenderMode.System, Padding = new Padding(6, 2, 6, 2) };
        readonly ToolStripButton btnConnect = new ToolStripButton("Connect…");
        readonly ToolStripButton btnFit = new ToolStripButton("Fit to window") { CheckOnClick = true };
        readonly ToolStripButton btnFull = new ToolStripButton("Full screen (F11)");
        readonly ToolStripButton btnPaste = new ToolStripButton("Paste to Mac (F9)") { ToolTipText = "Types your Windows clipboard text into the Mac" };
        readonly ToolStripButton btnCtrlCmd = new ToolStripButton("Ctrl = ⌘") { CheckOnClick = true, ToolTipText = "On: Ctrl acts as Command, Win key acts as Control, Alt acts as Option.\nOff: Alt acts as Command, Win key acts as Option." };
        readonly ToolStripDropDownButton ddKeys = new ToolStripDropDownButton("Mac keys");
        readonly ToolStripComboBox cbQuality = new ToolStripComboBox { DropDownStyle = ComboBoxStyle.DropDownList, AutoSize = false, Width = 110 };
        readonly ToolStripDropDownButton ddHelp = new ToolStripDropDownButton("Help");
        readonly ToolStripLabel status = new ToolStripLabel("Not connected") { Alignment = ToolStripItemAlignment.Right, ForeColor = Color.DimGray };
        readonly System.Windows.Forms.Timer statsTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        readonly System.Windows.Forms.Timer reconnectTimer = new System.Windows.Forms.Timer();

        RfbClient client;
        int generation;           // bumps on each connect/disconnect so stale threads are ignored
        bool userDisconnected = true;
        int reconnectAttempt;
        long lastBytes; int lastFrames;
        bool fullscreen; FormWindowState prevState; Rectangle prevBounds;
        string lastClipboardSent;
        IntPtr hook; Native.HookProc hookProc;

        public MainForm()
        {
            Text = "SmoothVNC";
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 9f);
            ClientSize = new Size(1280, 800);
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = false;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            view.Fit = settings.Fit; view.CtrlIsCmd = settings.CtrlIsCmd; view.ScrollLines = settings.ScrollLines;
            host.Controls.Add(view);
            ApplyFit();
            Controls.Add(host);
            Controls.Add(bar);

            var btnDisconnect = new ToolStripButton("Disconnect");
            bar.Items.AddRange(new ToolStripItem[] { btnConnect, btnDisconnect, new ToolStripSeparator(), btnFit, btnFull,
                new ToolStripSeparator(), btnPaste, btnCtrlCmd, ddKeys, new ToolStripSeparator(), new ToolStripLabel("Quality"), cbQuality, new ToolStripSeparator(), ddHelp, status });
            btnFit.Checked = settings.Fit; btnCtrlCmd.Checked = settings.CtrlIsCmd;
            cbQuality.Items.AddRange(new object[] { "Auto", "Low (fast)", "High", "Lossless" });
            cbQuality.SelectedIndex = (int)settings.Quality;

            btnConnect.Click += (o, e) => ShowConnect(null);
            btnDisconnect.Click += (o, e) => Disconnect("Disconnected");
            btnFit.CheckedChanged += (o, e) => { settings.Fit = view.Fit = btnFit.Checked; settings.Save(); ApplyFit(); };
            btnFull.Click += (o, e) => ToggleFullscreen();
            btnPaste.Click += (o, e) => PasteToMac();
            btnCtrlCmd.CheckedChanged += (o, e) => { view.ReleaseAll(); settings.CtrlIsCmd = view.CtrlIsCmd = btnCtrlCmd.Checked; settings.Save(); };
            cbQuality.SelectedIndexChanged += (o, e) => ChangeQuality((Quality)cbQuality.SelectedIndex);

            AddCombo("Spotlight  (⌘ Space)", KeyMap.Command, KeyMap.Space);
            AddCombo("Switch apps  (⌘ Tab)", KeyMap.Command, KeyMap.Tab);
            AddCombo("Mission Control  (⌃ ↑)", KeyMap.Control, KeyMap.Up);
            AddCombo("Screenshot area  (⌘ ⇧ 4)", KeyMap.Command, KeyMap.Shift, '4');
            AddCombo("Force Quit  (⌘ ⌥ Esc)", KeyMap.Command, KeyMap.Option, KeyMap.Escape);
            AddCombo("Lock screen  (⌃ ⌘ Q)", KeyMap.Control, KeyMap.Command, 'q');
            ddKeys.DropDownItems.Add(new ToolStripSeparator());
            ddKeys.DropDownItems.Add("Scroll speed: slower", null, (o, e) => SetScroll(-1));
            ddKeys.DropDownItems.Add("Scroll speed: faster", null, (o, e) => SetScroll(+1));

            ddHelp.DropDownItems.Add("Project on GitHub", null, (o, e) => OpenUrl(AppInfo.RepoUrl));
            ddHelp.DropDownItems.Add("Report a problem", null, (o, e) => OpenUrl(AppInfo.RepoUrl + "/issues/new/choose"));
            ddHelp.DropDownItems.Add(new ToolStripSeparator());
            ddHelp.DropDownItems.Add("About SmoothVNC", null, (o, e) => MessageBox.Show(this,
                "SmoothVNC " + AppInfo.Version + "\n" + AppInfo.Description + "\n\nPublisher: " + AppInfo.Publisher +
                "\n" + AppInfo.Copyright + "\nReleased under the MIT License.\n\n" + AppInfo.RepoUrl,
                "About SmoothVNC", MessageBoxButtons.OK, MessageBoxIcon.Information));

            view.LocalHotkey += k => { if (k == Keys.F11) ToggleFullscreen(); else if (k == Keys.F9) PasteToMac(); };
            statsTimer.Tick += (o, e) => UpdateStats();
            statsTimer.Start();
            reconnectTimer.Tick += (o, e) => { reconnectTimer.Stop(); if (!userDisconnected) Connect(); };

            Activated += (o, e) => { SyncClipboardToServer(); InstallHook(); };
            Deactivate += (o, e) => { RemoveHook(); view.ReleaseAll(); };
            Shown += (o, e) =>
            {
                if (settings.Host.Length > 0 && (settings.Password.Length > 0)) Connect();
                else ShowConnect(null);
            };
            FormClosing += (o, e) => { RemoveHook(); Disconnect(null); };
        }

        static void OpenUrl(string url)
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
        }

        void AddCombo(string label, params uint[] syms)
        {
            ddKeys.DropDownItems.Add(label, null, (o, e) => { view.SendCombo(syms); view.Focus(); });
        }

        void SetScroll(int delta)
        {
            settings.ScrollLines = Math.Max(1, Math.Min(20, settings.ScrollLines + delta));
            view.ScrollLines = settings.ScrollLines; settings.Save();
            status.Text = "Scroll speed " + settings.ScrollLines;
        }

        void ApplyFit()
        {
            host.AutoScroll = !view.Fit;
            if (view.Fit) { view.Dock = DockStyle.Fill; }
            else
            {
                view.Dock = DockStyle.None; view.Location = Point.Empty;
                var c = view.Client;
                view.Size = c != null ? new Size(c.Width, c.Height) : host.ClientSize;
            }
            view.Invalidate();
        }

        // ---------------- connection ----------------
        void ShowConnect(string error)
        {
            using (var f = new ConnectForm(settings, error))
                if (f.ShowDialog(this) == DialogResult.OK) Connect();
        }

        void Connect()
        {
            Disconnect(null);
            userDisconnected = false;
            int gen = ++generation;
            var c = new RfbClient { Quality = settings.Quality };
            client = c;
            view.Message = "Connecting to " + settings.Host + "…";
            view.Invalidate();
            status.Text = "Connecting…";
            string h = settings.Host, u = settings.User, p = settings.Password; int port = settings.Port;

            var t = new Thread(() =>
            {
                Exception err = null;
                try
                {
                    c.Connect(h, port, u, p);
                    Invoke((Action)(() =>
                    {
                        if (gen != generation) return;
                        reconnectAttempt = 0;
                        c.ClipboardReceived += text => Ui(() => OnServerClipboard(text));
                        view.Attach(c);
                        ApplyFit();
                        Text = (c.DesktopName ?? h) + " — SmoothVNC";
                        view.Focus();
                        lastClipboardSent = null; SyncClipboardToServer();
                    }));
                    c.Run();
                }
                catch (Exception ex) { err = ex; }
                Ui(() => OnConnectionEnded(gen, c, err));
            }) { IsBackground = true, Name = "rfb" };
            t.Start();
        }

        void OnConnectionEnded(int gen, RfbClient c, Exception err)
        {
            c.Dispose();
            if (gen != generation) return;
            view.Detach();
            client = null;
            if (userDisconnected) return;
            if (err is AuthFailedException)
            {
                userDisconnected = true;
                view.Message = err.Message; view.Invalidate();
                status.Text = "Login failed";
                ShowConnect(err.Message);
                return;
            }
            reconnectAttempt++;
            int delay = Math.Min(30, 2 * reconnectAttempt);
            string msg = (err != null ? err.Message : "Connection closed");
            view.Message = msg + "\n\nReconnecting in " + delay + " s…  (click Connect… to change settings)";
            view.Invalidate();
            status.Text = "Reconnecting…";
            reconnectTimer.Interval = delay * 1000;
            reconnectTimer.Start();
        }

        void Disconnect(string message)
        {
            userDisconnected = true;
            reconnectTimer.Stop();
            generation++;
            var c = client; client = null;
            view.ReleaseAll();
            view.Detach();
            if (c != null) c.Dispose();
            if (message != null) { view.Message = message; status.Text = message; Text = "SmoothVNC"; }
            view.Invalidate();
        }

        void Ui(Action a)
        {
            if (IsDisposed) return;
            try { BeginInvoke(a); } catch (InvalidOperationException) { }
        }

        void ChangeQuality(Quality q)
        {
            settings.Quality = q; settings.Save();
            var c = client;
            if (c == null) return;
            c.Quality = q;
            try { c.SendEncodings(); c.RequestUpdate(false); } catch { }
        }

        void UpdateStats()
        {
            var c = client;
            if (c == null || c.Pixels == null) { lastFrames = view.FramesPainted; return; }
            long b = Interlocked.Read(ref c.BytesReceived);
            long rate = b - lastBytes; lastBytes = b;
            int fps = view.FramesPainted - lastFrames; lastFrames = view.FramesPainted;
            status.Text = string.Format("{0}×{1} · {2} fps · {3}", c.Width, c.Height, fps,
                rate > 1 << 20 ? (rate / 1048576.0).ToString("0.0") + " MB/s" : (rate / 1024) + " KB/s");
        }

        // ---------------- clipboard ----------------
        void PasteToMac()
        {
            if (client == null) return;
            string text = "";
            try { if (Clipboard.ContainsText()) text = Clipboard.GetText(); } catch { }
            if (text.Length == 0) { status.Text = "Clipboard is empty"; return; }
            if (text.Length > 3000 &&
                MessageBox.Show(this, "Type " + text.Length + " characters into the Mac? This may take a while.", "Paste to Mac",
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            view.Focus();
            view.TypeText(text, settings.TypingDelayMs);
            status.Text = "Typing " + text.Length + " characters…";
        }

        void SyncClipboardToServer()
        {
            // macOS's built-in server usually ignores this, but other VNC servers use it.
            var c = client; if (c == null) return;
            try
            {
                if (!Clipboard.ContainsText()) return;
                var t = Clipboard.GetText();
                if (t == lastClipboardSent || t.Length > 1 << 20) return;
                lastClipboardSent = t;
                c.SendClipboard(t);
            }
            catch { }
        }

        void OnServerClipboard(string text)
        {
            try { lastClipboardSent = text; if (text.Length > 0) Clipboard.SetText(text); status.Text = "Copied from Mac"; } catch { }
        }

        // ---------------- full screen ----------------
        void ToggleFullscreen()
        {
            fullscreen = !fullscreen;
            if (fullscreen)
            {
                prevState = WindowState; prevBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                bar.Visible = false;
                FormBorderStyle = FormBorderStyle.None;
                WindowState = FormWindowState.Normal;
                Bounds = Screen.FromControl(this).Bounds;
            }
            else
            {
                FormBorderStyle = FormBorderStyle.Sizable;
                Bounds = prevBounds;
                WindowState = prevState;
                bar.Visible = true;
            }
            view.Focus();
        }

        // ---------------- system keys (Win key, Alt+Tab) ----------------
        void InstallHook()
        {
            if (hook != IntPtr.Zero) return;
            hookProc = HookCallback;
            try { hook = Native.SetWindowsHookEx(13 /*WH_KEYBOARD_LL*/, hookProc, Native.GetModuleHandle(null), 0); } catch { }
        }

        void RemoveHook()
        {
            if (hook == IntPtr.Zero) return;
            Native.UnhookWindowsHookEx(hook); hook = IntPtr.Zero;
        }

        IntPtr HookCallback(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code >= 0 && client != null && view.Focused && ContainsFocus)
            {
                var kb = (Native.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.KBDLLHOOKSTRUCT));
                var k = (Keys)kb.vkCode;
                int msg = wParam.ToInt32();
                bool down = msg == 0x100 || msg == 0x104, up = msg == 0x101 || msg == 0x105;
                bool alt = (kb.flags & 0x20) != 0;
                bool ctrl = (Native.GetKeyState(0x11) & 0x8000) != 0;
                bool grab = k == Keys.LWin || k == Keys.RWin
                            || (k == Keys.Tab && alt)
                            || (k == Keys.Escape && (alt || ctrl));
                if (grab && (down || up))
                {
                    view.HandleKey(k, down);
                    return (IntPtr)1;
                }
            }
            return Native.CallNextHookEx(hook, code, wParam, lParam);
        }
    }
}
