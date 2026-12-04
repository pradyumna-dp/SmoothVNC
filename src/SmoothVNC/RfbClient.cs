// SmoothVNC - a Windows VNC viewer for macOS Screen Sharing
// Copyright (c) 2026 Pradyumna DP. Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Net.Sockets;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace SmoothVnc
{
    public class AuthFailedException : Exception { public AuthFailedException(string m) : base(m) { } }

    public enum Quality { Auto, Low, High, Lossless }

    /// <summary>RFB (VNC) protocol client. Runs its receive loop on the calling thread.</summary>
    public sealed class RfbClient : IDisposable
    {
        // ---- public state ----
        public int Width { get; private set; }
        public int Height { get; private set; }
        public string DesktopName { get; private set; }
        public int[] Pixels { get; private set; }          // 0x00RRGGBB, row-major
        public readonly object FbLock = new object();
        public long BytesReceived;
        public int SecurityTypeUsed { get; private set; }

        // ---- events (raised on the receive thread) ----
        public event Action<Rectangle> FrameUpdated;
        public event Action Resized;
        public event Action<string> ClipboardReceived;
        public event Action<int, int, int, int, int[]> CursorChanged; // hotX, hotY, w, h, argb
        public event Action Bell;

        TcpClient tcp;
        NetworkStream ns;
        BufferedStream rd;
        readonly object writeLock = new object();
        int minor;
        volatile bool closed;
        readonly Inflater zrle = new Inflater();
        readonly Inflater[] tightZ = { new Inflater(), new Inflater(), new Inflater(), new Inflater() };
        byte[] scratch = new byte[65536];
        public Quality Quality = Quality.Auto;
        public bool LogToConsole;
        public int[] EncodingsOverride;

        public void Connect(string host, int port, string user, string password, int timeoutMs = 10000)
        {
            tcp = new TcpClient();
            tcp.NoDelay = true;
            tcp.ReceiveBufferSize = 1 << 20;
            var ar = tcp.BeginConnect(host, port, null, null);
            if (!ar.AsyncWaitHandle.WaitOne(timeoutMs)) { tcp.Close(); throw new IOException("Connection timed out"); }
            tcp.EndConnect(ar);
            ns = tcp.GetStream();
            rd = new BufferedStream(ns, 1 << 16);
            tcp.ReceiveTimeout = 30000;
            Handshake(user ?? "", password ?? "");
            tcp.ReceiveTimeout = 0;
        }

        // ================= handshake =================
        void Handshake(string user, string password)
        {
            string ver = Encoding.ASCII.GetString(ReadBytes(12));
            if (!ver.StartsWith("RFB ")) throw new IOException("Not a VNC server: " + ver.Trim());
            int major = int.Parse(ver.Substring(4, 3));
            minor = int.Parse(ver.Substring(8, 3));
            if (major != 3) minor = 8;
            if (minor >= 8) minor = 8; else if (minor >= 7) minor = 7; else minor = 3;
            Write(Encoding.ASCII.GetBytes("RFB 003.00" + minor + "\n"));
            Log("server " + ver.Trim() + ", using 3." + minor);

            int sec;
            if (minor >= 7)
            {
                int n = ReadU8();
                if (n == 0) throw new IOException("Server refused: " + ReadString());
                var types = ReadBytes(n);
                Log("security types: " + string.Join(",", Array.ConvertAll(types, t => t.ToString())));
                var list = new List<byte>(types);
                if (list.Contains(30) && user.Length > 0) sec = 30;
                else if (list.Contains(2)) sec = 2;
                else if (list.Contains(1)) sec = 1;
                else if (list.Contains(30)) throw new AuthFailedException("This Mac needs your macOS username and password.");
                else throw new IOException("No supported security type (server offers " + string.Join(",", list) + ")");
                Write(new[] { (byte)sec });
            }
            else
            {
                sec = (int)ReadU32();
                if (sec == 0) throw new IOException("Server refused: " + ReadString());
            }
            SecurityTypeUsed = sec;

            if (sec == 2) VncAuth(password);
            else if (sec == 30) ArdAuth(user, password);

            if (sec != 1 || minor >= 8)
            {
                uint result = ReadU32();
                if (result != 0)
                {
                    string reason = minor >= 8 ? SafeReadString() : "";
                    throw new AuthFailedException("Authentication failed" + (reason.Length > 0 ? ": " + reason : " (wrong username or password?)"));
                }
            }

            Write(new byte[] { 1 }); // ClientInit: shared
            Width = ReadU16(); Height = ReadU16();
            ReadBytes(16); // server pixel format (we override it)
            DesktopName = Encoding.UTF8.GetString(ReadBytes((int)ReadU32()));
            Pixels = new int[Width * Height];
            Log("desktop '" + DesktopName + "' " + Width + "x" + Height);

            // 32bpp, depth 24, little endian, true colour, R<<16 G<<8 B
            var pf = new byte[20];
            pf[0] = 0; pf[4] = 32; pf[5] = 24; pf[6] = 0; pf[7] = 1;
            pf[8] = 0; pf[9] = 255; pf[10] = 0; pf[11] = 255; pf[12] = 0; pf[13] = 255;
            pf[14] = 16; pf[15] = 8; pf[16] = 0;
            Write(pf);
            SendEncodings();
            RequestUpdate(false);
        }

        void VncAuth(string password)
        {
            var challenge = ReadBytes(16);
            var key = new byte[8];
            var pw = Encoding.ASCII.GetBytes(password);
            for (int i = 0; i < 8 && i < pw.Length; i++) key[i] = ReverseBits(pw[i]);
            using (var des = new DESCryptoServiceProvider())
            {
                des.Mode = CipherMode.ECB; des.Padding = PaddingMode.None;
                ICryptoTransform enc;
                try { enc = des.CreateEncryptor(key, null); }
                catch (CryptographicException) { throw new AuthFailedException("This VNC password is not usable with DES (weak key). Please change it."); }
                using (enc) Write(enc.TransformFinalBlock(challenge, 0, 16));
            }
        }

        static byte ReverseBits(byte b)
        {
            int r = 0;
            for (int i = 0; i < 8; i++) if ((b & (1 << i)) != 0) r |= 1 << (7 - i);
            return (byte)r;
        }

        /// <summary>Apple Remote Desktop auth (security type 30): Diffie-Hellman + AES-128-ECB.</summary>
        void ArdAuth(string user, string password)
        {
            int gen = ReadU16();
            int keyLen = ReadU16();
            var prime = ReadBytes(keyLen);
            var serverPub = ReadBytes(keyLen);
            byte[] cipher, clientPubBytes;
            ArdCompute(gen, prime, serverPub, user, password, out cipher, out clientPubBytes);
            var msg = new byte[cipher.Length + clientPubBytes.Length];
            Buffer.BlockCopy(cipher, 0, msg, 0, cipher.Length);
            Buffer.BlockCopy(clientPubBytes, 0, msg, cipher.Length, clientPubBytes.Length);
            Write(msg);
        }

        public static void ArdCompute(int gen, byte[] primeBE, byte[] serverPubBE, string user, string password,
                                      out byte[] cipher, out byte[] clientPubBE)
        {
            int keyLen = primeBE.Length;
            var p = FromBE(primeBE);
            var spub = FromBE(serverPubBE);
            var rng = RandomNumberGenerator.Create();
            var privBytes = new byte[keyLen];
            rng.GetBytes(privBytes);
            var priv = FromBE(privBytes) % p;
            var cpub = BigInteger.ModPow(gen, priv, p);
            var shared = BigInteger.ModPow(spub, priv, p);
            byte[] key;
            using (var md5 = MD5.Create()) key = md5.ComputeHash(ToBE(shared, keyLen));

            var creds = new byte[128];
            rng.GetBytes(creds);
            var u = Encoding.UTF8.GetBytes(user);
            var pw = Encoding.UTF8.GetBytes(password);
            if (u.Length > 63 || pw.Length > 63) throw new AuthFailedException("Username or password too long (max 63 bytes).");
            Buffer.BlockCopy(u, 0, creds, 0, u.Length); creds[u.Length] = 0;
            Buffer.BlockCopy(pw, 0, creds, 64, pw.Length); creds[64 + pw.Length] = 0;
            using (var aes = Aes.Create())
            {
                aes.Mode = CipherMode.ECB; aes.Padding = PaddingMode.None; aes.Key = key;
                using (var enc = aes.CreateEncryptor()) cipher = enc.TransformFinalBlock(creds, 0, 128);
            }
            clientPubBE = ToBE(cpub, keyLen);
        }

        static BigInteger FromBE(byte[] be)
        {
            var le = new byte[be.Length + 1];
            for (int i = 0; i < be.Length; i++) le[i] = be[be.Length - 1 - i];
            return new BigInteger(le);
        }

        static byte[] ToBE(BigInteger v, int len)
        {
            var le = v.ToByteArray();
            var be = new byte[len];
            for (int i = 0; i < len && i < le.Length; i++) be[len - 1 - i] = le[i];
            return be;
        }

        // ================= client -> server =================
        public void SendEncodings()
        {
            var enc = new List<int>();
            if (EncodingsOverride != null) enc.AddRange(EncodingsOverride);
            else if (Quality == Quality.Lossless) { enc.Add(16); enc.Add(7); }
            else { enc.Add(7); enc.Add(16); }
            if (EncodingsOverride == null) { enc.Add(5); enc.Add(1); enc.Add(0); }
            enc.Add(-223);   // DesktopSize
            enc.Add(-239);   // Cursor
            int q = Quality == Quality.Low ? 3 : Quality == Quality.High ? 8 : 6;
            if (Quality != Quality.Lossless) enc.Add(-32 + q);   // JPEG quality level
            enc.Add(-256 + (Quality == Quality.Low ? 9 : 6));      // compression level
            var b = new byte[4 + enc.Count * 4];
            b[0] = 2; b[2] = (byte)(enc.Count >> 8); b[3] = (byte)enc.Count;
            for (int i = 0; i < enc.Count; i++) PutU32(b, 4 + i * 4, (uint)enc[i]);
            Write(b);
        }

        public void RequestUpdate(bool incremental)
        {
            var b = new byte[10];
            b[0] = 3; b[1] = (byte)(incremental ? 1 : 0);
            b[6] = (byte)(Width >> 8); b[7] = (byte)Width; b[8] = (byte)(Height >> 8); b[9] = (byte)Height;
            Write(b);
        }

        public void SendKey(uint keysym, bool down)
        {
            var b = new byte[8];
            b[0] = 4; b[1] = (byte)(down ? 1 : 0);
            PutU32(b, 4, keysym);
            Write(b);
        }

        public void SendPointer(int x, int y, int mask)
        {
            x = Math.Max(0, Math.Min(Width - 1, x)); y = Math.Max(0, Math.Min(Height - 1, y));
            var b = new byte[6];
            b[0] = 5; b[1] = (byte)mask;
            b[2] = (byte)(x >> 8); b[3] = (byte)x; b[4] = (byte)(y >> 8); b[5] = (byte)y;
            Write(b);
        }

        public void SendClipboard(string text)
        {
            var t = Encoding.GetEncoding("ISO-8859-1").GetBytes(text.Replace("\r\n", "\n"));
            var b = new byte[8 + t.Length];
            b[0] = 6; PutU32(b, 4, (uint)t.Length);
            Buffer.BlockCopy(t, 0, b, 8, t.Length);
            Write(b);
        }

        void Write(byte[] b)
        {
            if (closed) return;
            lock (writeLock) ns.Write(b, 0, b.Length);
        }

        // ================= receive loop =================
        public void Run()
        {
            while (!closed)
            {
                int type = ReadU8();
                switch (type)
                {
                    case 0: HandleUpdate(); break;
                    case 1: ReadU8(); ReadU16(); { int n = ReadU16(); ReadBytes(n * 6); } break;
                    case 2: var bh = Bell; if (bh != null) bh(); break;
                    case 3:
                        {
                            ReadBytes(3);
                            int len = (int)ReadU32();
                            if (len < 0 || len > 10 * 1024 * 1024) throw new IOException("Bad clipboard length");
                            var text = Encoding.GetEncoding("ISO-8859-1").GetString(ReadBytes(len));
                            var h = ClipboardReceived; if (h != null) h(text);
                        }
                        break;
                    default: throw new IOException("Unknown server message type " + type);
                }
            }
        }

        void HandleUpdate()
        {
            ReadU8();
            int n = ReadU16();
            int x0 = int.MaxValue, y0 = int.MaxValue, x1 = 0, y1 = 0;
            for (int i = 0; i < n; i++)
            {
                int x = ReadU16(), y = ReadU16(), w = ReadU16(), h = ReadU16();
                int enc = ReadS32();
                if (enc == -224) break; // LastRect
                bool pixels = true;
                switch (enc)
                {
                    case 0: DecodeRaw(x, y, w, h); break;
                    case 1: DecodeCopyRect(x, y, w, h); break;
                    case 5: DecodeHextile(x, y, w, h); break;
                    case 7: DecodeTight(x, y, w, h); break;
                    case 16: DecodeZrle(x, y, w, h); break;
                    case -223: Resize(w, h); pixels = false; x0 = 0; y0 = 0; x1 = w; y1 = h; break;
                    case -239: DecodeCursor(x, y, w, h); pixels = false; break;
                    default: throw new IOException("Server sent unsupported encoding " + enc);
                }
                if (pixels && w > 0 && h > 0)
                {
                    x0 = Math.Min(x0, x); y0 = Math.Min(y0, y);
                    x1 = Math.Max(x1, x + w); y1 = Math.Max(y1, y + h);
                }
            }
            RequestUpdate(true);
            if (x1 > x0 && y1 > y0)
            {
                var fu = FrameUpdated;
                if (fu != null) fu(new Rectangle(x0, y0, x1 - x0, y1 - y0));
            }
        }

        void Resize(int w, int h)
        {
            lock (FbLock) { Width = w; Height = h; Pixels = new int[w * h]; }
            Log("resized " + w + "x" + h);
            var r = Resized; if (r != null) r();
        }

        bool Clip(int x, int y, int w, int h) { return x >= 0 && y >= 0 && x + w <= Width && y + h <= Height; }

        void DecodeRaw(int x, int y, int w, int h)
        {
            int rowBytes = w * 4;
            var row = Scratch(rowBytes);
            var px = Pixels; bool ok = Clip(x, y, w, h);
            for (int r = 0; r < h; r++)
            {
                ReadExact(row, rowBytes);
                if (ok) Buffer.BlockCopy(row, 0, px, ((y + r) * Width + x) * 4, rowBytes);
            }
        }

        void DecodeCopyRect(int x, int y, int w, int h)
        {
            int sx = ReadU16(), sy = ReadU16();
            if (!Clip(x, y, w, h) || !Clip(sx, sy, w, h)) return;
            var px = Pixels; int W = Width;
            var tmp = new int[w * h];
            for (int r = 0; r < h; r++) Array.Copy(px, (sy + r) * W + sx, tmp, r * w, w);
            for (int r = 0; r < h; r++) Array.Copy(tmp, r * w, px, (y + r) * W + x, w);
        }

        void Fill(int x, int y, int w, int h, int c)
        {
            var px = Pixels; int W = Width;
            for (int r = 0; r < h; r++)
            {
                int o = (y + r) * W + x;
                for (int i = 0; i < w; i++) px[o + i] = c;
            }
        }

        void DecodeHextile(int rx, int ry, int rw, int rh)
        {
            int bg = 0, fg = 0;
            bool ok = Clip(rx, ry, rw, rh);
            var px = Pixels; int W = Width;
            var tile = new byte[16 * 16 * 4];
            for (int ty = ry; ty < ry + rh; ty += 16)
                for (int tx = rx; tx < rx + rw; tx += 16)
                {
                    int tw = Math.Min(16, rx + rw - tx), th = Math.Min(16, ry + rh - ty);
                    int sub = ReadU8();
                    if ((sub & 1) != 0)
                    {
                        ReadExact(tile, tw * th * 4);
                        if (ok) for (int r = 0; r < th; r++) Buffer.BlockCopy(tile, r * tw * 4, px, ((ty + r) * W + tx) * 4, tw * 4);
                        continue;
                    }
                    if ((sub & 2) != 0) bg = ReadPixel32();
                    if (ok) Fill(tx, ty, tw, th, bg);
                    if ((sub & 4) != 0) fg = ReadPixel32();
                    if ((sub & 8) != 0)
                    {
                        int count = ReadU8();
                        bool coloured = (sub & 16) != 0;
                        for (int s = 0; s < count; s++)
                        {
                            int c = coloured ? ReadPixel32() : fg;
                            int xy = ReadU8(), wh = ReadU8();
                            int sx = xy >> 4, sy = xy & 15, sw = (wh >> 4) + 1, sh = (wh & 15) + 1;
                            if (ok && sx + sw <= tw && sy + sh <= th) Fill(tx + sx, ty + sy, sw, sh, c);
                        }
                    }
                }
        }

        // ---------- ZRLE ----------
        void DecodeZrle(int rx, int ry, int rw, int rh)
        {
            int len = (int)ReadU32();
            var comp = ReadBytesInto(len);
            int outLen;
            var d = zrle.Inflate(comp, len, out outLen);
            int p = 0;
            bool ok = Clip(rx, ry, rw, rh);
            var px = Pixels; int W = Width;
            var pal = new int[128];
            for (int ty = ry; ty < ry + rh; ty += 64)
                for (int tx = rx; tx < rx + rw; tx += 64)
                {
                    int tw = Math.Min(64, rx + rw - tx), th = Math.Min(64, ry + rh - ty);
                    int sub = d[p++];
                    bool rle = (sub & 128) != 0;
                    int palSize = sub & 127;
                    if (!rle && palSize == 0)
                    {
                        for (int r = 0; r < th; r++)
                        {
                            int o = (ty + r) * W + tx;
                            for (int i = 0; i < tw; i++, p += 3) if (ok) px[o + i] = d[p] | (d[p + 1] << 8) | (d[p + 2] << 16);
                            if (!ok) { } // positions skipped
                        }
                        continue;
                    }
                    if (!rle && palSize == 1)
                    {
                        int c = d[p] | (d[p + 1] << 8) | (d[p + 2] << 16); p += 3;
                        if (ok) Fill(tx, ty, tw, th, c);
                        continue;
                    }
                    for (int i = 0; i < palSize; i++, p += 3) pal[i] = d[p] | (d[p + 1] << 8) | (d[p + 2] << 16);
                    if (!rle)
                    {
                        int bits = palSize <= 2 ? 1 : palSize <= 4 ? 2 : 4;
                        int mask = (1 << bits) - 1;
                        for (int r = 0; r < th; r++)
                        {
                            int o = (ty + r) * W + tx;
                            int shift = 8 - bits; int cur = d[p];
                            for (int i = 0; i < tw; i++)
                            {
                                int idx = (cur >> shift) & mask;
                                if (ok) px[o + i] = pal[idx];
                                shift -= bits;
                                if (shift < 0 && i + 1 < tw) { p++; cur = d[p]; shift = 8 - bits; }
                            }
                            p++;
                        }
                        continue;
                    }
                    // RLE
                    int total = tw * th, done = 0;
                    while (done < total)
                    {
                        int c, run = 1;
                        if (palSize == 0)
                        {
                            c = d[p] | (d[p + 1] << 8) | (d[p + 2] << 16); p += 3;
                            run = ReadRun(d, ref p);
                        }
                        else
                        {
                            int idx = d[p++];
                            c = pal[idx & 127];
                            if ((idx & 128) != 0) run = ReadRun(d, ref p);
                        }
                        if (run > total - done) run = total - done;
                        if (ok)
                            for (int k = 0; k < run; k++)
                            {
                                int pos = done + k;
                                px[(ty + pos / tw) * W + tx + pos % tw] = c;
                            }
                        done += run;
                    }
                }
        }

        static int ReadRun(byte[] d, ref int p)
        {
            int run = 1, b;
            do { b = d[p++]; run += b; } while (b == 255);
            return run;
        }

        // ---------- Tight ----------
        void DecodeTight(int x, int y, int w, int h)
        {
            int ctl = ReadU8();
            for (int i = 0; i < 4; i++) if ((ctl & (1 << i)) != 0) tightZ[i].Reset();
            int type = ctl >> 4;
            bool ok = Clip(x, y, w, h);
            if (type == 8)
            {
                var c = ReadBytes(3);
                if (ok) Fill(x, y, w, h, (c[0] << 16) | (c[1] << 8) | c[2]);
                return;
            }
            if (type == 9)
            {
                int len = ReadCompactLen();
                var jpg = ReadBytes(len);
                if (ok) BlitJpeg(jpg, x, y, w, h);
                return;
            }
            if (type > 9) throw new IOException("Unsupported Tight subtype " + type);
            int stream = type & 3;
            int filter = (type & 4) != 0 ? ReadU8() : 0;
            int palSize = 0; var pal = new int[256];
            int rawSize;
            if (filter == 1)
            {
                palSize = ReadU8() + 1;
                var pb = ReadBytes(palSize * 3);
                for (int i = 0; i < palSize; i++) pal[i] = (pb[i * 3] << 16) | (pb[i * 3 + 1] << 8) | pb[i * 3 + 2];
                rawSize = palSize == 2 ? ((w + 7) / 8) * h : w * h;
            }
            else rawSize = w * h * 3;
            byte[] d; int dl;
            if (rawSize < 12) { d = ReadBytes(rawSize); dl = rawSize; }
            else
            {
                int len = ReadCompactLen();
                var comp = ReadBytesInto(len);
                d = tightZ[stream].Inflate(comp, len, out dl, rawSize);
            }
            if (dl < rawSize) throw new IOException("Tight: short data");
            if (!ok) return;
            var px = Pixels; int W = Width;
            if (filter == 1)
            {
                if (palSize == 2)
                {
                    int rowB = (w + 7) / 8;
                    for (int r = 0; r < h; r++)
                        for (int i = 0; i < w; i++)
                            px[(y + r) * W + x + i] = pal[(d[r * rowB + i / 8] >> (7 - (i & 7))) & 1];
                }
                else
                    for (int r = 0; r < h; r++)
                        for (int i = 0; i < w; i++)
                            px[(y + r) * W + x + i] = pal[d[r * w + i]];
            }
            else if (filter == 2)
            {
                var prev = new int[w * 3]; var cur = new int[w * 3];
                for (int r = 0; r < h; r++)
                {
                    for (int i = 0; i < w; i++)
                        for (int c = 0; c < 3; c++)
                        {
                            int left = i > 0 ? cur[(i - 1) * 3 + c] : 0;
                            int up = prev[i * 3 + c];
                            int ul = i > 0 ? prev[(i - 1) * 3 + c] : 0;
                            int pred = left + up - ul;
                            if (pred < 0) pred = 0; else if (pred > 255) pred = 255;
                            cur[i * 3 + c] = (pred + d[(r * w + i) * 3 + c]) & 0xFF;
                        }
                    int o = (y + r) * W + x;
                    for (int i = 0; i < w; i++) px[o + i] = (cur[i * 3] << 16) | (cur[i * 3 + 1] << 8) | cur[i * 3 + 2];
                    var t = prev; prev = cur; cur = t;
                }
            }
            else
            {
                for (int r = 0; r < h; r++)
                {
                    int o = (y + r) * W + x, q = r * w * 3;
                    for (int i = 0; i < w; i++, q += 3) px[o + i] = (d[q] << 16) | (d[q + 1] << 8) | d[q + 2];
                }
            }
        }

        void BlitJpeg(byte[] jpg, int x, int y, int w, int h)
        {
            using (var ms = new MemoryStream(jpg))
            using (var img = new Bitmap(ms))
            {
                int iw = Math.Min(w, img.Width), ih = Math.Min(h, img.Height);
                var bd = img.LockBits(new Rectangle(0, 0, iw, ih), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
                try
                {
                    var px = Pixels; int W = Width;
                    for (int r = 0; r < ih; r++)
                        Marshal.Copy(new IntPtr(bd.Scan0.ToInt64() + (long)r * bd.Stride), px, (y + r) * W + x, iw);
                }
                finally { img.UnlockBits(bd); }
            }
        }

        int ReadCompactLen()
        {
            int b = ReadU8(); int len = b & 0x7F;
            if ((b & 0x80) != 0)
            {
                b = ReadU8(); len |= (b & 0x7F) << 7;
                if ((b & 0x80) != 0) len |= ReadU8() << 14;
            }
            return len;
        }

        // ---------- Cursor pseudo-encoding ----------
        void DecodeCursor(int hx, int hy, int w, int h)
        {
            var pix = ReadBytes(w * h * 4);
            int rowB = (w + 7) / 8;
            var mask = ReadBytes(rowB * h);
            var argb = new int[w * h];
            for (int r = 0; r < h; r++)
                for (int i = 0; i < w; i++)
                {
                    bool on = ((mask[r * rowB + i / 8] >> (7 - (i & 7))) & 1) != 0;
                    int o = (r * w + i) * 4;
                    int c = pix[o] | (pix[o + 1] << 8) | (pix[o + 2] << 16);
                    argb[r * w + i] = on ? unchecked((int)0xFF000000) | c : 0;
                }
            var cc = CursorChanged; if (cc != null) cc(hx, hy, w, h, argb);
        }

        // ================= low-level IO =================
        byte[] Scratch(int n) { if (scratch.Length < n) scratch = new byte[Math.Max(n, scratch.Length * 2)]; return scratch; }
        byte[] ReadBytesInto(int n) { var b = Scratch(n); ReadExact(b, n); return b; }

        void ReadExact(byte[] b, int n)
        {
            int off = 0;
            while (off < n)
            {
                int r = rd.Read(b, off, n - off);
                if (r <= 0) throw new IOException("Connection closed by server");
                off += r;
            }
            Interlocked.Add(ref BytesReceived, n);
        }

        byte[] ReadBytes(int n) { var b = new byte[n]; ReadExact(b, n); return b; }
        readonly byte[] small = new byte[4];
        int ReadU8() { ReadExact(small, 1); return small[0]; }
        int ReadU16() { ReadExact(small, 2); return (small[0] << 8) | small[1]; }
        uint ReadU32() { ReadExact(small, 4); return ((uint)small[0] << 24) | ((uint)small[1] << 16) | ((uint)small[2] << 8) | small[3]; }
        int ReadS32() { return unchecked((int)ReadU32()); }
        int ReadPixel32() { ReadExact(small, 4); return small[0] | (small[1] << 8) | (small[2] << 16); }
        string ReadString() { return Encoding.UTF8.GetString(ReadBytes((int)ReadU32())); }
        string SafeReadString() { try { return ReadString(); } catch { return ""; } }
        static void PutU32(byte[] b, int o, uint v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }

        void Log(string s) { if (LogToConsole) Console.WriteLine("[rfb] " + s); }

        public void Dispose()
        {
            closed = true;
            try { if (tcp != null) tcp.Close(); } catch { }
        }
    }
}
