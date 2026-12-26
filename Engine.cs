using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace ManHinhTan
{
    // Ghép hình nền + chữ rồi giao cho Link. Chạy ở luồng riêng, giao diện có bận cũng không ảnh hưởng.
    sealed class Engine : IDisposable
    {
        public const int W = 320, H = 240, FrameBytes = W * H * 2;

        [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern IntPtr CreateWaitableTimerEx(IntPtr a, string n, uint f, uint access);
        [DllImport("kernel32")] static extern bool SetWaitableTimer(SafeWaitHandle h, ref long due, int period, IntPtr cb, IntPtr arg, bool resume);
        sealed class HiTimer : WaitHandle
        {
            public bool Ok;
            public HiTimer() { try { var h = CreateWaitableTimerEx(IntPtr.Zero, null, 2, 0x1F0003); if (h != IntPtr.Zero) { SafeWaitHandle = new SafeWaitHandle(h, true); Ok = true; } } catch { } }
            public bool Set(double ms) { long d = -(long)(ms * 10000); return SetWaitableTimer(SafeWaitHandle, ref d, 0, IntPtr.Zero, IntPtr.Zero, false); }
        }

        readonly Link link; readonly SensorReader sensors; readonly Settings cfg;
        readonly AutoResetEvent wake = new AutoResetEvent(false); readonly object gate = new object();
        volatile bool stop; Thread t;
        Theme next; List<Element> nextItems; bool themeDirty, itemsDirty, forceDirty;
        public volatile bool Calm;                       // đang chơi game: hình nền đứng yên, chỉ cập nhật số
        readonly int[] shown = new int[W * H];           // hình vừa ghép, cho khung xem trước
        public event Action Frame;
        public long Composed;
        public double ComposeMs;

        public Engine(Link l, SensorReader s, Settings c) { link = l; sensors = s; cfg = c; l.Connected += Refresh; s.Updated += () => wake.Set(); }
        public void Start() { t = new Thread(Run) { IsBackground = true, Name = "ghép hình", Priority = ThreadPriority.AboveNormal }; t.Start(); }
        public void Show(Theme th) { lock (gate) { next = th; nextItems = th.Items.Select(e => e.Clone()).ToList(); themeDirty = itemsDirty = true; } wake.Set(); }
        public void SetItems(IEnumerable<Element> l) { lock (gate) { nextItems = l.Select(e => e.Clone()).ToList(); itemsDirty = true; } wake.Set(); }
        public void Refresh() { lock (gate) forceDirty = true; wake.Set(); }
        public void CopyShown(Bitmap b) { lock (shown) Put(b, shown); }
        public static void Put(Bitmap b, int[] px) { var d = b.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.WriteOnly, b.PixelFormat); for (int y = 0; y < H; y++) Marshal.Copy(px, y * W, d.Scan0 + y * d.Stride, W); b.UnlockBits(d); }

        static readonly string[] Days = { "SUN", "MON", "TUE", "WED", "THU", "FRI", "SAT" }, Thu = { "Chủ nhật", "Thứ 2", "Thứ 3", "Thứ 4", "Thứ 5", "Thứ 6", "Thứ 7" };
        public static string TextOf(Element e, Snapshot s, DateTime now)
        {
            var c = CultureInfo.InvariantCulture;
            switch (e.Kind)
            {
                case "text": return e.Text;
                case "time": return e.Text + now.ToString("HH:mm", c);
                case "date": return e.Text + now.ToString("dd'/'MM", c);
                case "day": return e.Text + Days[(int)now.DayOfWeek];
                case "thu": return e.Text + Thu[(int)now.DayOfWeek];
                default: return e.Text + s.Get(e.Kind);
            }
        }
        static readonly Dictionary<string, bool> haveFont = new Dictionary<string, bool>();
        public static Font MakeFont(Element e)
        {
            var name = e.Font.Length > 0 ? e.Font : "Segoe UI"; var st = e.Bold ? FontStyle.Bold : FontStyle.Regular;
            try { return new Font(name, e.Size, st, GraphicsUnit.Pixel); } catch { }
            try { return new Font("Segoe UI", e.Size, st, GraphicsUnit.Pixel); } catch { return new Font(FontFamily.GenericSansSerif, e.Size, FontStyle.Regular, GraphicsUnit.Pixel); }
        }
        static StringFormat Fmt() { return new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoClip }; }
        public static SizeF Measure(Graphics g, Element e, string text) { using (var f = MakeFont(e)) using (var sf = Fmt()) return g.MeasureString(text.Length == 0 ? " " : text, f, 4000, sf); }

        static void DrawItem(Graphics g, Element e, string text)
        {
            if (text.Length == 0) return;
            using (var f = MakeFont(e)) using (var sf = Fmt())
            {
                var m = g.MeasureString(text, f, 4000, sf); float x = e.X - m.Width / 2, y = e.Y - m.Height / 2;
                if (e.Shadow) using (var b = new SolidBrush(Color.FromArgb(70, 0, 0, 0))) for (int dy = 0; dy <= 2; dy++) for (int dx = -1; dx <= 1; dx++) g.DrawString(text, f, b, x + dx, y + dy, sf);
                using (var b = new SolidBrush(Color.FromArgb(e.Color))) g.DrawString(text, f, b, x, y, sf);
            }
        }

        void Run()
        {
            var bg = new byte[FrameBytes]; var wire = new byte[FrameBytes]; var over = new int[W * H]; var work = new int[W * H]; var sw = Stopwatch.StartNew();
            var hi = new HiTimer(); var waits = hi.Ok ? new WaitHandle[] { wake, hi } : null;
            FileStream fs = null; Theme cur = null; List<Element> items = new List<Element>(); Bitmap mask = null; int count = 0, idx = -1; string key = null; double start = 0, due = 0;
            using (var layer = new Bitmap(W, H, PixelFormat.Format32bppPArgb))
            while (!stop)
            {
                double wait = 250;
                try
                {
                    bool redraw = false, newItems = false; Theme nt = null;
                    lock (gate)
                    {
                        if (themeDirty) { nt = next; themeDirty = false; }
                        if (itemsDirty) { items = nextItems; itemsDirty = false; newItems = true; }
                        if (forceDirty) { forceDirty = false; redraw = true; }
                    }
                    if (nt != null)
                    {
                        if (fs != null) { fs.Dispose(); fs = null; }
                        if (mask != null) { mask.Dispose(); mask = null; }
                        cur = nt; idx = -1;
                        fs = new FileStream(cur.Bg, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.None);
                        count = (int)(fs.Length / FrameBytes); start = due = sw.Elapsed.TotalMilliseconds;
                        if (File.Exists(cur.Mask)) using (var b = new Bitmap(new MemoryStream(File.ReadAllBytes(cur.Mask)))) { mask = new Bitmap(W, H, PixelFormat.Format32bppPArgb); using (var g = Graphics.FromImage(mask)) g.DrawImage(b, new Rectangle((W - b.Width) / 2, (H - b.Height) / 2, b.Width, b.Height)); }
                    }
                    if (fs == null || count == 0) { wake.WaitOne(250); continue; }

                    var now = DateTime.Now; var snap = sensors.Latest;
                    var texts = items.Select(e => TextOf(e, snap, now)).ToArray(); var k = string.Join("\u0001", texts);
                    if (newItems || nt != null || k != key)      // chữ chỉ vẽ lại khi có số đổi
                    {
                        key = k; redraw = true;
                        using (var g = Graphics.FromImage(layer))
                        {
                            g.Clear(Color.Transparent); g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit; g.SmoothingMode = SmoothingMode.AntiAlias;
                            if (mask != null) g.DrawImageUnscaled(mask, 0, 0);
                            for (int i = 0; i < items.Count; i++) DrawItem(g, items[i], texts[i]);
                        }
                        var d = layer.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
                        for (int y = 0; y < H; y++) Marshal.Copy(d.Scan0 + y * d.Stride, over, y * W, W);
                        layer.UnlockBits(d);
                    }

                    double tms = sw.Elapsed.TotalMilliseconds; bool anim = count > 1 && !Calm; double step = 1000.0 / Math.Max(1, Math.Min(cfg.MaxFps, cur.Fps));
                    if (anim)
                    {
                        if (tms >= due) { due += step; if (due < tms) due = tms + step; int n = (int)((tms - start) * cur.Fps / 1000) % count; if (n != idx) { idx = n; Load(fs, bg, idx); redraw = true; } }
                        wait = Math.Max(0.5, due - sw.Elapsed.TotalMilliseconds);
                    }
                    else
                    {
                        if (idx < 0) { idx = 0; Load(fs, bg, 0); redraw = true; }
                        start = tms - idx * 1000.0 / cur.Fps; due = tms;       // chơi game xong thì chạy tiếp từ khung đang dừng
                    }
                    if (redraw)
                    {
                        double a = sw.Elapsed.TotalMilliseconds;
                        Compose(bg, over, work, wire, cfg.Brightness, cfg.Flip, link.BigEndian ^ cfg.Swap);
                        link.Submit(wire); lock (shown) Buffer.BlockCopy(work, 0, shown, 0, work.Length * 4);
                        Composed++; ComposeMs = sw.Elapsed.TotalMilliseconds - a;
                        var f = Frame; if (f != null) f();
                        if (anim) wait = Math.Max(0.5, due - sw.Elapsed.TotalMilliseconds);
                    }
                }
                catch (Exception e) { Paths.Log("ghép hình: " + e); Thread.Sleep(500); }
                if (waits != null && wait < 200 && hi.Set(wait)) WaitHandle.WaitAny(waits); else wake.WaitOne((int)Math.Ceiling(wait));
            }
            if (fs != null) fs.Dispose();
        }

        static void Load(FileStream f, byte[] b, int i) { f.Position = (long)i * FrameBytes; int n = 0, r; while (n < b.Length && (r = f.Read(b, n, b.Length - n)) > 0) n += r; }

        public static unsafe void Compose(byte[] bg, int[] over, int[] work, byte[] wire, int bright, bool flip, bool be)
        {
            int m = bright * 256 / 100;
            fixed (byte* b0 = bg, w0 = wire) fixed (int* o0 = over, k0 = work)
            {
                ushort* s = (ushort*)b0, w = (ushort*)w0;
                for (int y = 0; y < H; y++)
                {
                    // Tấm nền gắn xoay 90 độ, nên hàng của hình thành cột của màn.
                    int di = flip ? 319 * H + y : H - 1 - y, inc = flip ? -H : H;
                    int* o = o0 + y * W, k = k0 + y * W; ushort* sp = s + y * W;
                    for (int x = 0; x < W; x++, di += inc)
                    {
                        int v = sp[x], r = v >> 11, g = v >> 5 & 63, b = v & 31;
                        r = r << 3 | r >> 2; g = g << 2 | g >> 4; b = b << 3 | b >> 2;
                        uint p = (uint)o[x], a = p >> 24;
                        if (a != 0)
                        {
                            int ia = 255 - (int)a;
                            r = Math.Min(255, (int)(p >> 16 & 255) + (r * ia + 127) / 255); g = Math.Min(255, (int)(p >> 8 & 255) + (g * ia + 127) / 255); b = Math.Min(255, (int)(p & 255) + (b * ia + 127) / 255);
                        }
                        k[x] = r << 16 | g << 8 | b;
                        if (m < 256) { r = r * m >> 8; g = g * m >> 8; b = b * m >> 8; }
                        int q = (r & 0xF8) << 8 | (g & 0xFC) << 3 | b >> 3;
                        w[di] = be ? (ushort)(q >> 8 | q << 8) : (ushort)q;
                    }
                }
            }
        }
        public void Dispose() { stop = true; wake.Set(); if (t != null) t.Join(2000); }
    }
}
