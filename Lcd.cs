using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace ManHinhTan
{
    // Màn LCD trên tản: USB HID 0416:5302, 320x240, RGB565 xoay 90 độ.
    interface ILcd : IDisposable
    {
        bool BigEndian { get; }
        string Name { get; }
        bool Send(byte[] pixels);
    }

    sealed unsafe class HidLcd : ILcd
    {
        const int Payload = 512, Pixels = Engine.W * Engine.H * 2, Header = 20;
        const int Reports = (Pixels + Header + Payload - 1) / Payload;

        [StructLayout(LayoutKind.Sequential)] struct IfaceData { public int Size; public Guid Class; public int Flags; public IntPtr Reserved; }
        [DllImport("hid")] static extern void HidD_GetHidGuid(out Guid g);
        [DllImport("hid")] static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr p);
        [DllImport("hid")] static extern bool HidD_FreePreparsedData(IntPtr p);
        [DllImport("hid")] static extern int HidP_GetCaps(IntPtr p, [Out] ushort[] caps);
        [DllImport("setupapi", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr w, int flags);
        [DllImport("setupapi", SetLastError = true)] static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr dev, ref Guid g, int i, ref IfaceData d);
        [DllImport("setupapi", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref IfaceData d, IntPtr detail, int size, out int need, IntPtr dev);
        [DllImport("setupapi")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFile(string n, uint access, int share, IntPtr sec, int mode, uint flags, IntPtr t);
        [DllImport("kernel32", SetLastError = true)] static extern bool WriteFile(SafeFileHandle h, byte* b, int n, IntPtr done, NativeOverlapped* o);
        [DllImport("kernel32", SetLastError = true)] static extern bool ReadFile(SafeFileHandle h, byte* b, int n, IntPtr done, NativeOverlapped* o);
        [DllImport("kernel32", SetLastError = true)] static extern bool GetOverlappedResult(SafeFileHandle h, NativeOverlapped* o, out int n, bool wait);
        [DllImport("kernel32")] static extern bool CancelIoEx(SafeFileHandle h, NativeOverlapped* o);
        [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern IntPtr CreateEvent(IntPtr s, bool manual, bool set, string n);
        [DllImport("kernel32")] static extern bool ResetEvent(IntPtr h);
        [DllImport("kernel32")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32")] static extern int WaitForSingleObject(IntPtr h, int ms);

        const int MaxDepth = 4;
        readonly SafeFileHandle h;
        readonly int inLen, outLen, depth;
        readonly byte* buf;                 // toàn bộ khung hình, đã chèn sẵn byte đầu của từng gói
        readonly byte* inBuf;
        readonly NativeOverlapped* ov;      // MaxDepth ô để ghi, ô cuối để đọc
        readonly IntPtr[] ev = new IntPtr[MaxDepth + 1];
        bool dead;
        public bool BigEndian { get; private set; }
        public string Name { get; private set; }

        public static string TestPath;
        public static List<string> Find()
        {
            if (TestPath != null) return new List<string> { TestPath };
            var r = new List<string>();
            Guid g; HidD_GetHidGuid(out g);
            var set = SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, 0x12);
            if (set == new IntPtr(-1)) return r;
            try
            {
                for (int i = 0; i < 512; i++)
                {
                    var d = new IfaceData(); d.Size = Marshal.SizeOf(typeof(IfaceData));
                    if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref d)) break;
                    int need; SetupDiGetDeviceInterfaceDetail(set, ref d, IntPtr.Zero, 0, out need, IntPtr.Zero);
                    if (need < 8) continue;
                    var p = Marshal.AllocHGlobal(need);
                    try
                    {
                        Marshal.WriteInt32(p, IntPtr.Size == 8 ? 8 : 6);
                        if (!SetupDiGetDeviceInterfaceDetail(set, ref d, p, need, out need, IntPtr.Zero)) continue;
                        var path = Marshal.PtrToStringUni(p + 4);
                        if (path != null && path.IndexOf("vid_0416&pid_5302", StringComparison.OrdinalIgnoreCase) >= 0) r.Add(path);
                    }
                    finally { Marshal.FreeHGlobal(p); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
            return r;
        }

        // Trả về null và lý do nếu chưa dùng được.
        public static HidLcd Open(bool safe, out string why)
        {
            why = "Chưa thấy màn LCD. Kiểm tra dây USB của tản.";
            foreach (var path in Find())
            {
                HidLcd d = null;
                try
                {
                    d = new HidLcd(path, safe);
                    if (d.Handshake(out why)) return d;
                }
                catch (Exception e) { why = "Không mở được màn LCD: " + e.Message; Paths.Log("mở lcd: " + e.Message); }
                if (d != null) d.Dispose();
            }
            return null;
        }

        HidLcd(string path, bool safe)
        {
            depth = safe ? 1 : MaxDepth;
            h = CreateFile(path, 0xC0000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero);
            if (h.IsInvalid) throw new System.ComponentModel.Win32Exception();
            IntPtr pp; var caps = new ushort[32];
#if TEST
            caps[2] = caps[3] = 513; pp = IntPtr.Zero;
#else
            if (!HidD_GetPreparsedData(h, out pp)) { h.Dispose(); throw new Exception("không đọc được thông số HID"); }
            HidP_GetCaps(pp, caps); HidD_FreePreparsedData(pp);
#endif
            inLen = caps[2]; outLen = caps[3];
            if (outLen < Payload + 1 || inLen < 18) { h.Dispose(); throw new Exception("cổng HID không hợp: vào " + inLen + ", ra " + outLen); }
            buf = (byte*)Zeroed(Reports * outLen);
            inBuf = (byte*)Zeroed(inLen);
            ov = (NativeOverlapped*)Zeroed((MaxDepth + 1) * sizeof(NativeOverlapped));
            for (int i = 0; i < ev.Length; i++) { ev[i] = CreateEvent(IntPtr.Zero, true, false, null); ov[i].EventHandle = ev[i]; }
        }

        static IntPtr Zeroed(int n) { var p = Marshal.AllocHGlobal(n); for (int i = 0; i < n; i++) ((byte*)p)[i] = 0; return p; }

        bool Handshake(out string why)
        {
            why = "Màn LCD không trả lời. Rút dây USB của tản rồi cắm lại.";
            for (int tries = 0; tries < 3; tries++)
            {
                for (int i = 0; i < Reports * outLen; i++) buf[i] = 0;
                // Lần trước bị ngắt giữa khung hình thì màn còn chờ nốt dữ liệu: bù cho đủ một khung.
                if (tries == 1 && !Write(Reports)) return false;
                buf[1] = 0xDA; buf[2] = 0xDB; buf[3] = 0xDC; buf[4] = 0xDD; buf[13] = 1;
                if (!Write(1)) return false;
                var sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < 1200)
                {
                    int n = Read(1200 - (int)sw.ElapsedMilliseconds);
                    if (n <= 0) break;
                    if (n < 14 || inBuf[1] != 0xDA || inBuf[2] != 0xDB || inBuf[3] != 0xDC || inBuf[4] != 0xDD || inBuf[13] != 1) continue;
                    int pm = inBuf[6], sub = inBuf[5];
                    Paths.Log("màn LCD: PM=" + pm + " SUB=" + sub + " vào=" + inLen + " ra=" + outLen + " song song=" + depth);
                    if (!(pm == 5 || (pm >= 49 && pm <= 53) || pm == 58)) { why = "Màn này không phải loại 320x240 (mã " + pm + "), app chưa hỗ trợ."; return false; }
                    BigEndian = pm == 49;
                    Name = "320 x 240, mã " + pm;
                    return true;
                }
            }
            return false;
        }

        int Read(int ms)
        {
            var o = ov + MaxDepth; Reset(MaxDepth);
            int n;
            if (!ReadFile(h, inBuf, inLen, IntPtr.Zero, o) && Marshal.GetLastWin32Error() != 997) return -1;
            if (WaitForSingleObject(ev[MaxDepth], Math.Max(1, ms)) != 0) { CancelIoEx(h, o); GetOverlappedResult(h, o, out n, true); return 0; }
            return GetOverlappedResult(h, o, out n, false) ? n : -1;
        }

        void Reset(int i) { ResetEvent(ev[i]); ov[i] = new NativeOverlapped { EventHandle = ev[i] }; }

        bool Write(int count)
        {
            int sent = 0, done = 0, n; bool ok = true;
            while (done < count && ok)
            {
                while (sent < count && sent - done < depth)
                {
                    int s = sent % depth; Reset(s);
                    if (!WriteFile(h, buf + (long)sent * outLen, outLen, IntPtr.Zero, ov + s))
                    {
                        int e = Marshal.GetLastWin32Error();
                        if (e != 997) { ok = false; break; }
                    }
                    sent++;
                }
                if (!ok) break;
                int d = done % depth;
                if (WaitForSingleObject(ev[d], 1000) != 0) { ok = false; break; }
                bool good = GetOverlappedResult(h, ov + d, out n, false);
                done++;
                if (!good || n < outLen) ok = false;
            }
            if (!ok)
            {
                CancelIoEx(h, null);
                for (; done < sent; done++) GetOverlappedResult(h, ov + done % depth, out n, true);
                dead = true;
            }
            return ok;
        }

        public bool Send(byte[] px)
        {
            if (dead) return false;
            byte* head = stackalloc byte[Header] { 0xDA, 0xDB, 0xDC, 0xDD, 2, 0, 1, 0, 240, 0, 64, 1, 2, 0, 0, 0, 0, 0, 0, 0 };
            *(int*)(head + 16) = Pixels;
            for (int i = 0; i < Header; i++) buf[1 + i] = head[i];
            int src = 0, first = Payload - Header;
            Marshal.Copy(px, 0, (IntPtr)(buf + 1 + Header), first); src = first;
            for (int r = 1; r < Reports; r++)
            {
                int n = Math.Min(Payload, Pixels - src);
                Marshal.Copy(px, src, (IntPtr)(buf + (long)r * outLen + 1), n);
                for (int i = n; i < Payload; i++) buf[(long)r * outLen + 1 + i] = 0;
                src += n;
            }
            return Write(Reports);
        }

        public void Dispose()
        {
            h.Dispose();
            foreach (var e in ev) if (e != IntPtr.Zero) CloseHandle(e);
            Marshal.FreeHGlobal((IntPtr)buf); Marshal.FreeHGlobal((IntPtr)inBuf); Marshal.FreeHGlobal((IntPtr)ov);
        }
    }

    enum LinkState { Searching, Running, TrccBusy }

    // Luồng riêng để gửi hình. Luôn gửi hình mới nhất, không bao giờ xếp hàng nên không bị trễ dồn.
    sealed class Link : IDisposable
    {
        public delegate ILcd Opener(out string why);
        readonly Opener open;
        readonly object gate = new object();
        readonly AutoResetEvent fresh = new AutoResetEvent(false);
        byte[] pending = new byte[Engine.W * Engine.H * 2], sending = new byte[Engine.W * Engine.H * 2];
        bool has, haveAny;
        volatile bool stop, trccNow;
        Thread t;
        public volatile LinkState State = LinkState.Searching;
        public volatile string Message = "Đang tìm màn LCD";
        public volatile bool BigEndian, Reopen;
        public volatile int Fps, SendMs;
        public long Sent;
        public Func<bool> TrccRunning = Trcc.Running;
        public event Action Connected;

        public Link(Opener o) { open = o; }
        public void Start() { t = new Thread(Run) { IsBackground = true, Name = "lcd", Priority = ThreadPriority.AboveNormal }; t.Start(); }

        public void Submit(byte[] frame)
        {
            lock (gate) { Buffer.BlockCopy(frame, 0, pending, 0, frame.Length); has = haveAny = true; }
            fresh.Set();
        }

        void Run()
        {
            ILcd d = null; string lastWhy = null;
            var sw = Stopwatch.StartNew(); long lastTrcc = -9999, winStart = 0, busy = 0; int frames = 0; bool trcc = false; int logs = 0;
            while (!stop)
            {
                try
                {
                    if (d == null && sw.ElapsedMilliseconds - lastTrcc > 1000) { trccNow = TrccRunning(); lastTrcc = sw.ElapsedMilliseconds; }
                    else if (d != null && sw.ElapsedMilliseconds - lastTrcc > 3000) { lastTrcc = sw.ElapsedMilliseconds; ThreadPool.QueueUserWorkItem(_ => { try { trccNow = TrccRunning(); } catch { } }); } // dò ở luồng khác để không khựng hình
                    trcc = trccNow;
                    if (trcc)
                    {
                        if (d != null) { d.Dispose(); d = null; }
                        State = LinkState.TrccBusy; Message = "TRCC đang giữ màn hình"; Fps = 0;
                        lastTrcc = -9999; fresh.WaitOne(0); Thread.Sleep(500); continue;
                    }
                    if (Reopen) { Reopen = false; if (d != null) { d.Dispose(); d = null; } }
                    if (d == null)
                    {
                        string why; d = open(out why);
                        if (d == null)
                        {
                            State = LinkState.Searching; Message = why; Fps = 0;
                            if (why != lastWhy) Paths.Log(why); lastWhy = why;
                            for (int i = 0; i < 20 && !stop && !Reopen; i++) Thread.Sleep(100);
                            continue;
                        }
                        lastWhy = null; BigEndian = d.BigEndian; State = LinkState.Running; Message = d.Name;
                        winStart = sw.ElapsedMilliseconds; frames = 0; busy = 0; logs = 0;
                        var c = Connected; if (c != null) c();
                    }
                    bool got = fresh.WaitOne(1500);
                    if (stop) break;
                    lock (gate)
                    {
                        if (has) { var x = pending; pending = sending; sending = x; has = false; }
                        else if (got || !haveAny) continue;   // không có gì mới: 1,5 giây gửi lại hình cũ một lần để giữ màn
                    }
                    long a = sw.ElapsedMilliseconds;
                    if (!d.Send(sending)) { Paths.Log("mất kết nối màn LCD"); d.Dispose(); d = null; State = LinkState.Searching; Message = "Mất kết nối, đang nối lại"; Fps = 0; Thread.Sleep(300); continue; }
                    busy += sw.ElapsedMilliseconds - a; frames++; Interlocked.Increment(ref Sent);
                    long span = sw.ElapsedMilliseconds - winStart;
                    if (span >= 2000)
                    {
                        Fps = (int)Math.Round(frames * 1000.0 / span); SendMs = (int)(busy / frames);
                        if (logs++ < 3 || logs % 300 == 0) Paths.Log("gửi " + Fps + " hình/giây, mỗi hình " + SendMs + " ms");
                        winStart = sw.ElapsedMilliseconds; frames = 0; busy = 0;
                    }
                    Thread.Sleep(1);
                }
                catch (Exception e)
                {
                    Paths.Log("lcd: " + e); if (d != null) try { d.Dispose(); } catch { }
                    d = null; Thread.Sleep(1000);
                }
            }
            if (d != null) d.Dispose();
        }

        public void Dispose() { stop = true; fresh.Set(); if (t != null) t.Join(3000); }
    }

    static class Trcc
    {
        static readonly string[] Names = { "TRCC", "USBLCD", "USBLCDNEW" };
        public static bool Running()
        {
            var p = Process.GetProcessesByName("TRCC"); foreach (var x in p) x.Dispose(); return p.Length > 0;
        }
        public static bool Close()
        {
            foreach (var n in Names) foreach (var p in Process.GetProcessesByName(n)) using (p)
                try { p.Kill(); p.WaitForExit(3000); } catch (Exception e) { Paths.Log("tắt " + n + ": " + e.Message); }
            AutoStart.Run("/change /tn TRCCAppStartup /disable");   // bật lại được trong Task Scheduler hoặc trong TRCC
            return !Running();
        }
    }
}
