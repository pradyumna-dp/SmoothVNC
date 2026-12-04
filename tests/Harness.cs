// SmoothVNC test harness - Copyright (c) 2026 Pradyumna DP. MIT License.
using System;
using System.IO;
using System.Threading;
using SmoothVnc;

class Harness
{
    static int Main(string[] a)
    {
        // host port user pass encodings(csv|default) quality out.ppm
        var c = new RfbClient { LogToConsole = true };
        if (a[4] != "default") c.EncodingsOverride = Array.ConvertAll(a[4].Split(','), int.Parse);
        c.Quality = (Quality)Enum.Parse(typeof(Quality), a[5]);
        int updates = 0; DateTime last = DateTime.Now;
        c.FrameUpdated += r => { updates++; last = DateTime.Now; };
        c.CursorChanged += (hx, hy, w, h, px) => Console.WriteLine("[test] cursor " + w + "x" + h + " hot " + hx + "," + hy);
        c.ClipboardReceived += t => Console.WriteLine("[test] clipboard: " + t);
        c.Connect(a[0], int.Parse(a[1]), a[2], a[3]);
        Exception err = null;
        var th = new Thread(() => { try { c.Run(); } catch (Exception e) { err = e; } }) { IsBackground = true };
        th.Start();
        var start = DateTime.Now;
        while ((updates == 0 || (DateTime.Now - last).TotalMilliseconds < 1500) && (DateTime.Now - start).TotalSeconds < 20 && err == null) Thread.Sleep(50);
        if (a.Length > 7 && a[7] == "clip") { c.SendClipboard("hello from SmoothVNC"); Thread.Sleep(800); }
        if (err != null && !(err is IOException && updates > 0)) { Console.WriteLine("[test] ERROR " + err); return 1; }
        lock (c.FbLock)
        {
            using (var f = File.Create(a[6]))
            {
                var hdr = System.Text.Encoding.ASCII.GetBytes("P6\n" + c.Width + " " + c.Height + "\n255\n");
                f.Write(hdr, 0, hdr.Length);
                var buf = new byte[c.Width * c.Height * 3];
                for (int i = 0; i < c.Pixels.Length; i++) { int p = c.Pixels[i]; buf[i*3] = (byte)(p >> 16); buf[i*3+1] = (byte)(p >> 8); buf[i*3+2] = (byte)p; }
                f.Write(buf, 0, buf.Length);
            }
        }
        Console.WriteLine("[test] updates=" + updates + " bytes=" + c.BytesReceived);
        c.Dispose();
        return 0;
    }
}
