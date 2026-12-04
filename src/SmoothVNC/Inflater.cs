// SmoothVNC - a Windows VNC viewer for macOS Screen Sharing
// Copyright (c) 2026 Pradyumna DP. Licensed under the MIT License.

using System;

namespace SmoothVnc
{
    /// <summary>
    /// Minimal zlib/deflate decoder for VNC (ZRLE / Tight).
    /// VNC servers keep one zlib stream alive for the whole session and end every
    /// rectangle with Z_SYNC_FLUSH, so each chunk we receive ends on a block
    /// boundary. We decode whole blocks per chunk and keep the 32 KB history
    /// window between chunks.
    /// </summary>
    public sealed class Inflater
    {
        const int WSIZE = 32768, WMASK = WSIZE - 1;
        readonly byte[] win = new byte[WSIZE];
        int wpos;
        bool headerDone;

        byte[] inp; int ip, iend;
        uint bitbuf; int bitcnt;
        byte[] outb; int op;

        public void Reset() { wpos = 0; headerDone = false; }

        public byte[] Inflate(byte[] data, int len, out int outLen, int sizeHint = 0)
        {
            inp = data; ip = 0; iend = len; bitbuf = 0; bitcnt = 0;
            if (outb == null || outb.Length < Math.Max(sizeHint, 4096)) outb = new byte[Math.Max(sizeHint, 65536)];
            op = 0;
            if (!headerDone)
            {
                if (len < 2) throw new InvalidOperationException("zlib header missing");
                if ((data[0] & 0x0F) != 8) throw new InvalidOperationException("not a zlib stream");
                if ((data[1] & 0x20) != 0) throw new InvalidOperationException("zlib preset dictionary not supported");
                ip = 2; headerDone = true;
            }
            while (ip < iend)
            {
                int final = Bits(1);
                int type = Bits(2);
                if (type == 0) Stored();
                else if (type == 1) Codes(FixedLen, FixedDist);
                else if (type == 2) Dynamic();
                else throw new InvalidOperationException("bad deflate block type");
                if (final == 1) break;
            }
            outLen = op;
            return outb;
        }

        int Bits(int need)
        {
            uint val = bitbuf;
            while (bitcnt < need)
            {
                if (ip >= iend) throw new InvalidOperationException("deflate: out of input");
                val |= (uint)inp[ip++] << bitcnt;
                bitcnt += 8;
            }
            bitbuf = val >> need;
            bitcnt -= need;
            return (int)(val & ((1u << need) - 1));
        }

        void Put(byte b)
        {
            if (op == outb.Length) Array.Resize(ref outb, outb.Length * 2);
            outb[op++] = b;
            win[wpos] = b; wpos = (wpos + 1) & WMASK;
        }

        void Stored()
        {
            bitbuf = 0; bitcnt = 0; // byte align
            if (ip + 4 > iend) throw new InvalidOperationException("deflate: stored header");
            int len = inp[ip] | (inp[ip + 1] << 8);
            int nlen = inp[ip + 2] | (inp[ip + 3] << 8);
            ip += 4;
            if (len != (~nlen & 0xFFFF)) throw new InvalidOperationException("deflate: stored length mismatch");
            if (ip + len > iend) throw new InvalidOperationException("deflate: stored data");
            for (int i = 0; i < len; i++) Put(inp[ip + i]);
            ip += len;
        }

        sealed class Huff
        {
            public readonly short[] Count = new short[16];
            public readonly short[] Symbol;
            public Huff(int n) { Symbol = new short[n]; }
            public void Build(byte[] lengths, int off, int n)
            {
                Array.Clear(Count, 0, 16);
                for (int s = 0; s < n; s++) Count[lengths[off + s]]++;
                Count[0] = 0;
                var offs = new short[16];
                for (int l = 1; l < 16; l++) offs[l] = (short)(offs[l - 1] + Count[l - 1]);
                for (int s = 0; s < n; s++)
                    if (lengths[off + s] != 0) Symbol[offs[lengths[off + s]]++] = (short)s;
            }
        }

        int Decode(Huff h)
        {
            int code = 0, first = 0, index = 0;
            for (int len = 1; len < 16; len++)
            {
                code |= Bits(1);
                int count = h.Count[len];
                if (code - count < first) return h.Symbol[index + (code - first)];
                index += count; first += count; first <<= 1; code <<= 1;
            }
            throw new InvalidOperationException("deflate: bad code");
        }

        static readonly short[] LBase = { 3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 15, 17, 19, 23, 27, 31, 35, 43, 51, 59, 67, 83, 99, 115, 131, 163, 195, 227, 258 };
        static readonly short[] LExt = { 0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5, 0 };
        static readonly short[] DBase = { 1, 2, 3, 4, 5, 7, 9, 13, 17, 25, 33, 49, 65, 97, 129, 193, 257, 385, 513, 769, 1025, 1537, 2049, 3073, 4097, 6145, 8193, 12289, 16385, 24577 };
        static readonly short[] DExt = { 0, 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 8, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13 };
        static readonly byte[] Order = { 16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15 };

        static readonly Huff FixedLen = new Huff(288), FixedDist = new Huff(30);
        static Inflater()
        {
            var l = new byte[288];
            for (int i = 0; i < 144; i++) l[i] = 8;
            for (int i = 144; i < 256; i++) l[i] = 9;
            for (int i = 256; i < 280; i++) l[i] = 7;
            for (int i = 280; i < 288; i++) l[i] = 8;
            FixedLen.Build(l, 0, 288);
            var d = new byte[30];
            for (int i = 0; i < 30; i++) d[i] = 5;
            FixedDist.Build(d, 0, 30);
        }

        readonly Huff dynLen = new Huff(288), dynDist = new Huff(30), dynCode = new Huff(19);
        readonly byte[] lengths = new byte[320];

        void Dynamic()
        {
            int nlen = Bits(5) + 257, ndist = Bits(5) + 1, ncode = Bits(4) + 4;
            if (nlen > 286 || ndist > 30) throw new InvalidOperationException("deflate: bad counts");
            Array.Clear(lengths, 0, lengths.Length);
            for (int i = 0; i < ncode; i++) lengths[Order[i]] = (byte)Bits(3);
            dynCode.Build(lengths, 0, 19);
            int idx = 0;
            Array.Clear(lengths, 0, lengths.Length);
            while (idx < nlen + ndist)
            {
                int sym = Decode(dynCode);
                if (sym < 16) { lengths[idx++] = (byte)sym; continue; }
                byte len = 0; int rep;
                if (sym == 16)
                {
                    if (idx == 0) throw new InvalidOperationException("deflate: repeat with no previous");
                    len = lengths[idx - 1]; rep = 3 + Bits(2);
                }
                else if (sym == 17) rep = 3 + Bits(3);
                else rep = 11 + Bits(7);
                if (idx + rep > nlen + ndist) throw new InvalidOperationException("deflate: too many lengths");
                while (rep-- > 0) lengths[idx++] = len;
            }
            dynLen.Build(lengths, 0, nlen);
            dynDist.Build(lengths, nlen, ndist);
            Codes(dynLen, dynDist);
        }

        void Codes(Huff lencode, Huff distcode)
        {
            while (true)
            {
                int sym = Decode(lencode);
                if (sym < 256) { Put((byte)sym); continue; }
                if (sym == 256) return;
                sym -= 257;
                if (sym >= 29) throw new InvalidOperationException("deflate: bad length symbol");
                int len = LBase[sym] + Bits(LExt[sym]);
                int ds = Decode(distcode);
                if (ds >= 30) throw new InvalidOperationException("deflate: bad distance symbol");
                int dist = DBase[ds] + Bits(DExt[ds]);
                int from = (wpos - dist) & WMASK;
                for (int i = 0; i < len; i++)
                {
                    Put(win[from]);
                    from = (from + 1) & WMASK;
                }
            }
        }
    }
}
