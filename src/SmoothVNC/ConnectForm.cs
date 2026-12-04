// SmoothVNC - a Windows VNC viewer for macOS Screen Sharing
// Copyright (c) 2026 Pradyumna DP. Licensed under the MIT License.

using System;
using System.Drawing;
using System.Windows.Forms;

namespace SmoothVnc
{
    sealed class ConnectForm : Form
    {
        readonly TextBox host = new TextBox(), user = new TextBox(), pass = new TextBox();
        readonly NumericUpDown port = new NumericUpDown { Minimum = 1, Maximum = 65535, Value = 5900 };
        readonly CheckBox remember = new CheckBox { Text = "Remember password (encrypted for your Windows account)", AutoSize = true };
        readonly Label error = new Label { ForeColor = Color.Firebrick, AutoSize = true, MaximumSize = new Size(380, 0) };
        readonly Settings s;

        public ConnectForm(Settings settings, string errorText = null)
        {
            s = settings;
            Text = "Connect to Mac";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Font = new Font("Segoe UI", 9.5f);
            Padding = new Padding(14);

            var t = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 280));
            Action<string, Control> row = (label, c) =>
            {
                t.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 8, 10, 4) });
                c.Dock = DockStyle.Fill; c.Margin = new Padding(0, 4, 0, 4);
                t.Controls.Add(c);
            };
            row("Mac address", host);
            row("Port", port);
            row("macOS username", user);
            row("Password", pass);
            pass.UseSystemPasswordChar = true;
            var hint = new Label
            {
                Text = "Leave the username empty if the Mac uses a separate VNC-only password.",
                AutoSize = true, ForeColor = SystemColors.GrayText, MaximumSize = new Size(380, 0), Margin = new Padding(0, 2, 0, 6)
            };
            t.Controls.Add(hint); t.SetColumnSpan(hint, 2);
            t.Controls.Add(remember); t.SetColumnSpan(remember, 2);
            t.Controls.Add(error); t.SetColumnSpan(error, 2);

            var ok = new Button { Text = "Connect", DialogResult = DialogResult.OK, AutoSize = true, Padding = new Padding(10, 2, 10, 2) };
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
            var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 10, 0, 0) };
            buttons.Controls.Add(cancel); buttons.Controls.Add(ok);
            t.Controls.Add(buttons); t.SetColumnSpan(buttons, 2);
            Controls.Add(t);
            AcceptButton = ok; CancelButton = cancel;

            host.Text = s.Host; port.Value = Math.Max(1, Math.Min(65535, s.Port));
            user.Text = s.User; pass.Text = s.Password; remember.Checked = s.Remember;
            error.Text = errorText ?? ""; error.Visible = !string.IsNullOrEmpty(errorText);

            // Accept "host:port" in the address box
            ok.Click += (o, e) =>
            {
                var h = host.Text.Trim();
                int colon = h.LastIndexOf(':');
                int p;
                if (colon > 0 && h.IndexOf(':') == colon && int.TryParse(h.Substring(colon + 1), out p)) { host.Text = h.Substring(0, colon); port.Value = Math.Max(1, Math.Min(65535, p)); }
                if (host.Text.Trim().Length == 0) { DialogResult = DialogResult.None; error.Text = "Enter the Mac's IP address or host name."; error.Visible = true; return; }
                s.Host = host.Text.Trim(); s.Port = (int)port.Value; s.User = user.Text.Trim();
                s.Password = pass.Text; s.Remember = remember.Checked;
                s.Save();
            };
            Shown += (o, e) => { if (host.Text.Length > 0 && pass.Text.Length == 0) pass.Focus(); };
        }
    }
}
