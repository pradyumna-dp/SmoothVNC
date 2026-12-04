// SmoothVNC - a Windows VNC viewer for macOS Screen Sharing
// Copyright (c) 2026 Pradyumna DP. Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace SmoothVnc
{
    /// <summary>Displays the remote framebuffer (scaled or 1:1) and forwards mouse/keyboard.</summary>
    sealed class VncView : Control
    {
        RfbClient client;
        Bitmap bmp;
        readonly object dirtyLock = new object();
        Rectangle dirty = Rectangle.Empty;
        bool repaintPosted;
        Cursor remoteCursor, dotCursor;
        IntPtr remoteCursorHandle;
        readonly Dictionary<Keys, uint> keysDown = new Dictionary<Keys, uint>();
        int buttons;
        ImageAttributes tileAttr = new ImageAttributes();

        public bool Fit = true;
        public bool CtrlIsCmd = true;
        public int ScrollLines = 3;
        public string Message = "Not connected";
        public event Action<Keys> LocalHotkey;   // F9, F11 etc. handled by the main form
        public int FramesPainted;

        public VncView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                     ControlStyles.Selectable | ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
            BackColor = Color.FromArgb(24, 24, 27);
            tileAttr.SetWrapMode(WrapMode.TileFlipXY);
            dotCursor = MakeDotCursor();
            Cursor = Cursors.Default;
        }

        public RfbClient Client { get { return client; } }

        public void Attach(RfbClient c)
        {
            client = c;
            c.FrameUpdated += OnRemoteFrame;
            c.Resized += () => SafeInvoke(RebuildBitmap);
            c.CursorChanged += (hx, hy, w, h, argb) => SafeInvoke(() => SetRemoteCursor(hx, hy, w, h, argb));
            SafeInvoke(() => { RebuildBitmap(); Cursor = dotCursor; });
        }

        public void Detach()
        {
            client = null;
            keysDown.Clear(); buttons = 0;
            Cursor = Cursors.Default;
            Invalidate();
        }

        void SafeInvoke(Action a)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(a); } catch (InvalidOperationException) { }
        }

        // The bitmap wraps our own pinned pixel buffer, so updates are plain array copies.
        int[] bmpPixels;
        GCHandle bmpPin;

        void FreeBitmap()
        {
            if (bmp != null) { bmp.Dispose(); bmp = null; }
            if (bmpPin.IsAllocated) bmpPin.Free();
            bmpPixels = null;
        }

        void RebuildBitmap()
        {
            var c = client; if (c == null) return;
            lock (c.FbLock)
            {
                FreeBitmap();
                bmpPixels = new int[c.Width * c.Height];
                bmpPin = GCHandle.Alloc(bmpPixels, GCHandleType.Pinned);
                bmp = new Bitmap(c.Width, c.Height, c.Width * 4, PixelFormat.Format32bppRgb, bmpPin.AddrOfPinnedObject());
            }
            lock (dirtyLock) dirty = new Rectangle(0, 0, c.Width, c.Height);
            if (!Fit) Size = new Size(c.Width, c.Height);
            lock (dirtyLock) repaintPosted = false;
            FlushDirty();
            Invalidate();
        }

        void OnRemoteFrame(Rectangle r)
        {
            bool post;
            lock (dirtyLock)
            {
                dirty = dirty.IsEmpty ? r : Rectangle.Union(dirty, r);
                post = !repaintPosted; repaintPosted = true;
            }
            if (post) SafeInvoke(FlushDirty);
        }

        void FlushDirty()
        {
            Rectangle r;
            lock (dirtyLock) { r = dirty; dirty = Rectangle.Empty; repaintPosted = false; }
            var c = client;
            if (c == null || bmp == null || r.IsEmpty) return;
            lock (c.FbLock)
            {
                if (bmp.Width != c.Width || bmp.Height != c.Height) return;
                r.Intersect(new Rectangle(0, 0, c.Width, c.Height));
                if (r.IsEmpty) return;
                var px = c.Pixels; int W = c.Width;
                const int opaque = unchecked((int)0xFF000000);
                var dst = bmpPixels;
                for (int y = r.Top; y < r.Bottom; y++)
                {
                    int o = y * W + r.X, end = o + r.Width;
                    for (int i = o; i < end; i++) dst[i] = px[i] | opaque;
                }
            }
            var d = FbToView(r); d.Inflate(2, 2);
            Invalidate(d);
        }

        // ---------- geometry ----------
        void Geometry(out float scale, out float ox, out float oy)
        {
            if (bmp == null || !Fit) { scale = 1; ox = 0; oy = 0; return; }
            scale = Math.Min((float)ClientSize.Width / bmp.Width, (float)ClientSize.Height / bmp.Height);
            if (scale <= 0) scale = 1;
            ox = (ClientSize.Width - bmp.Width * scale) / 2f;
            oy = (ClientSize.Height - bmp.Height * scale) / 2f;
        }

        Rectangle FbToView(Rectangle r)
        {
            float s, ox, oy; Geometry(out s, out ox, out oy);
            return Rectangle.FromLTRB((int)Math.Floor(ox + r.Left * s), (int)Math.Floor(oy + r.Top * s),
                                      (int)Math.Ceiling(ox + r.Right * s), (int)Math.Ceiling(oy + r.Bottom * s));
        }

        Point ViewToFb(Point p)
        {
            float s, ox, oy; Geometry(out s, out ox, out oy);
            return new Point((int)((p.X - ox) / s), (int)((p.Y - oy) / s));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            if (bmp == null || client == null)
            {
                g.Clear(BackColor);
                TextRenderer.DrawText(g, Message, new Font("Segoe UI", 12f), ClientRectangle, Color.FromArgb(180, 180, 190),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
                return;
            }
            float s, ox, oy; Geometry(out s, out ox, out oy);
            var dest = new RectangleF(ox, oy, bmp.Width * s, bmp.Height * s);
            using (var bg = new SolidBrush(Color.Black))
            using (var region = new Region(ClientRectangle))
            {
                region.Exclude(Rectangle.Round(dest));
                g.FillRegion(bg, region);
            }
            if (Math.Abs(s - 1f) < 0.001f)
            {
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.DrawImage(bmp, (int)ox, (int)oy, bmp.Width, bmp.Height);
            }
            else
            {
                // Draw only the part of the framebuffer that covers the clip rectangle.
                var clip = e.ClipRectangle;
                float fx0 = Math.Max(0, (clip.Left - ox) / s - 2), fy0 = Math.Max(0, (clip.Top - oy) / s - 2);
                float fx1 = Math.Min(bmp.Width, (clip.Right - ox) / s + 2), fy1 = Math.Min(bmp.Height, (clip.Bottom - oy) / s + 2);
                if (fx1 > fx0 && fy1 > fy0)
                {
                    int sx = (int)fx0, sy = (int)fy0, sw = (int)Math.Ceiling(fx1) - sx, sh = (int)Math.Ceiling(fy1) - sy;
                    sw = Math.Min(sw, bmp.Width - sx); sh = Math.Min(sh, bmp.Height - sy);
                    var d = new RectangleF(ox + sx * s, oy + sy * s, sw * s, sh * s);
                    g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.DrawImage(bmp, new[] { d.Location, new PointF(d.Right, d.Top), new PointF(d.Left, d.Bottom) },
                                new RectangleF(sx, sy, sw, sh), GraphicsUnit.Pixel, tileAttr);
                }
            }
            FramesPainted++;
        }

        // ---------- mouse ----------
        void SendMouse(MouseEventArgs e, int extraMask = 0)
        {
            var c = client; if (c == null) return;
            var p = ViewToFb(e.Location);
            try { c.SendPointer(p.X, p.Y, buttons | extraMask); } catch { }
        }

        static int Bit(MouseButtons b)
        {
            switch (b) { case MouseButtons.Left: return 1; case MouseButtons.Middle: return 2; case MouseButtons.Right: return 4; }
            return 0;
        }

        protected override void OnMouseMove(MouseEventArgs e) { SendMouse(e); }
        protected override void OnMouseDown(MouseEventArgs e) { Focus(); buttons |= Bit(e.Button); SendMouse(e); }
        protected override void OnMouseUp(MouseEventArgs e) { buttons &= ~Bit(e.Button); SendMouse(e); }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            int bit = e.Delta > 0 ? 8 : 16;
            int clicks = Math.Max(1, Math.Abs(e.Delta) / 120) * ScrollLines;
            for (int i = 0; i < clicks; i++) { SendMouse(e, bit); SendMouse(e); }
        }

        // ---------- keyboard ----------
        protected override bool IsInputKey(Keys keyData) { return true; }
        protected override bool ProcessDialogKey(Keys keyData) { return false; }
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            // Swallow Alt/F10 so Windows doesn't treat them as menu keys while the Mac has focus.
            if (Focused && client != null && (keyData & Keys.KeyCode) != Keys.F11 && (keyData & Keys.KeyCode) != Keys.F9)
            {
                const int WM_KEYDOWN = 0x100, WM_SYSKEYDOWN = 0x104;
                if (msg.Msg == WM_KEYDOWN || msg.Msg == WM_SYSKEYDOWN) { OnKeyDown(new KeyEventArgs(keyData)); return true; }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void WndProc(ref Message m)
        {
            const int WM_SYSKEYUP = 0x105, WM_SYSCHAR = 0x106, WM_SYSDEADCHAR = 0x107;
            if (client != null)
            {
                // Without this, releasing Alt (= Option) would open the Windows window menu.
                if (m.Msg == WM_SYSKEYUP) { var k = (Keys)(m.WParam.ToInt64() & 0xFFFF); if (k != Keys.F11 && k != Keys.F9) HandleKey(k, false); return; }
                if (m.Msg == WM_SYSCHAR || m.Msg == WM_SYSDEADCHAR) return;
            }
            base.WndProc(ref m);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            e.Handled = true; e.SuppressKeyPress = true;
            var k = e.KeyCode;
            if (k == Keys.F11 || k == Keys.F9) { var h = LocalHotkey; if (h != null) h(k); return; }
            HandleKey(k, true);
        }

        protected override void OnKeyUp(KeyEventArgs e)
        {
            e.Handled = true; e.SuppressKeyPress = true;
            if (e.KeyCode == Keys.F11 || e.KeyCode == Keys.F9) return;
            HandleKey(e.KeyCode, false);
        }

        public void HandleKey(Keys k, bool down)
        {
            var c = client; if (c == null) return;
            uint sym;
            if (down)
            {
                sym = KeyMap.Special(k, CtrlIsCmd);
                if (sym == 0)
                {
                    char ch = KeyMap.CharFor(k);
                    if (ch == '\0') return;
                    sym = KeyMap.ForChar(ch);
                }
                keysDown[k] = sym;
            }
            else
            {
                if (!keysDown.TryGetValue(k, out sym)) return;
                keysDown.Remove(k);
            }
            try { c.SendKey(sym, down); } catch { }
        }

        public void ReleaseAll()
        {
            var c = client;
            foreach (var kv in keysDown) try { if (c != null) c.SendKey(kv.Value, false); } catch { }
            keysDown.Clear();
            if (buttons != 0 && c != null) { buttons = 0; try { c.SendPointer(0, 0, 0); } catch { } }
        }

        protected override void OnLostFocus(EventArgs e) { ReleaseAll(); base.OnLostFocus(e); }

        /// <summary>Types text into the Mac as key presses (clipboard sharing doesn't work with macOS's server).</summary>
        public void TypeText(string text, int delayMs)
        {
            var c = client; if (c == null || string.IsNullOrEmpty(text)) return;
            ReleaseAll();
            text = text.Replace("\r\n", "\n").Replace('\r', '\n');
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    foreach (char ch in text)
                    {
                        if (c != client) return;
                        uint sym = KeyMap.ForChar(ch);
                        bool shift = KeyMap.NeedsShift(ch);
                        if (shift) c.SendKey(KeyMap.Shift, true);
                        c.SendKey(sym, true); c.SendKey(sym, false);
                        if (shift) c.SendKey(KeyMap.Shift, false);
                        if (delayMs > 0) Thread.Sleep(delayMs);
                    }
                }
                catch { }
            });
        }

        /// <summary>Sends a key combination, e.g. Command+Space.</summary>
        public void SendCombo(params uint[] syms)
        {
            var c = client; if (c == null) return;
            try
            {
                foreach (var s in syms) c.SendKey(s, true);
                for (int i = syms.Length - 1; i >= 0; i--) c.SendKey(syms[i], false);
            }
            catch { }
        }

        // ---------- cursors ----------
        static Cursor MakeDotCursor()
        {
            var argb = new int[8 * 8];
            for (int y = 0; y < 8; y++) for (int x = 0; x < 8; x++)
                {
                    int dx = x - 3, dy = y - 3, d2 = dx * dx + dy * dy;
                    argb[y * 8 + x] = d2 <= 2 ? unchecked((int)0xFFFFFFFF) : d2 <= 5 ? unchecked((int)0xFF000000) : 0;
                }
            IntPtr h;
            return BuildCursor(3, 3, 8, 8, argb, out h) ?? Cursors.Cross;
        }

        void SetRemoteCursor(int hx, int hy, int w, int h, int[] argb)
        {
            if (client == null) return;
            if (w == 0 || h == 0) { Cursor = dotCursor; return; }
            IntPtr handle;
            var cur = BuildCursor(hx, hy, w, h, argb, out handle);
            if (cur == null) return;
            Cursor = cur;
            if (remoteCursor != null) { remoteCursor.Dispose(); Native.DestroyIcon(remoteCursorHandle); }
            remoteCursor = cur; remoteCursorHandle = handle;
        }

        static Cursor BuildCursor(int hx, int hy, int w, int h, int[] argb, out IntPtr handle)
        {
            handle = IntPtr.Zero;
            try
            {
                int maskRow = ((w + 15) / 16) * 2;
                var mask = new byte[maskRow * h];
                using (var color = new Bitmap(w, h, PixelFormat.Format32bppRgb))
                {
                    for (int y = 0; y < h; y++)
                        for (int x = 0; x < w; x++)
                        {
                            int p = argb[y * w + x];
                            bool opaque = ((uint)p >> 24) != 0;
                            color.SetPixel(x, y, opaque ? Color.FromArgb(p | unchecked((int)0xFF000000)) : Color.Black);
                            if (!opaque) mask[y * maskRow + x / 8] |= (byte)(0x80 >> (x & 7));
                        }
                    IntPtr hbmColor = color.GetHbitmap();
                    IntPtr hbmMask = Native.CreateBitmap(w, h, 1, 1, mask);
                    var info = new Native.ICONINFO { fIcon = false, xHotspot = hx, yHotspot = hy, hbmColor = hbmColor, hbmMask = hbmMask };
                    handle = Native.CreateIconIndirect(ref info);
                    Native.DeleteObject(hbmColor); Native.DeleteObject(hbmMask);
                    return handle == IntPtr.Zero ? null : new Cursor(handle);
                }
            }
            catch { return null; }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) FreeBitmap();
            base.Dispose(disposing);
        }
    }
}
