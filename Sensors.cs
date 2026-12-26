using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.PawnIo;
using Microsoft.Win32;

namespace ManHinhTan
{
    sealed class Device { public string Label, Name; public float? Temp, Load, Clock, Power; }
    sealed class Snapshot
    {
        public Device Cpu; public List<Device> Gpus = new List<Device>(); public double RamUsed, RamTotal;
        static string N(float? v, string u) { return v.HasValue ? Math.Round(v.Value).ToString("0") + u : "--" + u; }
        public string Get(string kind)
        {
            if (kind == "ram.load") return RamTotal > 0 ? (RamUsed / RamTotal * 100).ToString("0") + "%" : "--%";
            if (kind == "ram.used") return RamUsed.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " GB";
            Device d = kind.StartsWith("cpu.") ? Cpu : kind.StartsWith("gpu1.") && Gpus.Count > 0 ? Gpus[0] : kind.StartsWith("gpu2.") && Gpus.Count > 1 ? Gpus[1] : null;
            d = d ?? new Device();
            switch (kind.Substring(kind.IndexOf('.') + 1)) { case "temp": return N(d.Temp, "°C"); case "load": return N(d.Load, "%"); case "clock": return N(d.Clock, " MHz"); case "power": return N(d.Power, " W"); }
            return "";
        }
    }

    sealed class NvidiaFast
    {
        struct Util { public uint Gpu, Mem; }
        [DllImport("nvml.dll")] static extern int nvmlInit_v2();
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetCount_v2(out uint n);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetHandleByIndex_v2(uint i, out IntPtr h);
        [DllImport("nvml.dll", CharSet = CharSet.Ansi)] static extern int nvmlDeviceGetName(IntPtr h, StringBuilder s, uint n);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetTemperature(IntPtr h, int sensor, out uint t);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetUtilizationRates(IntPtr h, out Util u);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetClockInfo(IntPtr h, int type, out uint mhz);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetPowerUsage(IntPtr h, out uint mw);
        readonly List<KeyValuePair<IntPtr, string>> cards = new List<KeyValuePair<IntPtr, string>>();
        public static NvidiaFast Open()
        {
            try
            {
                uint n; if (nvmlInit_v2() != 0 || nvmlDeviceGetCount_v2(out n) != 0 || n == 0) return null;
                var r = new NvidiaFast();
                for (uint i = 0; i < n; i++) { IntPtr h; if (nvmlDeviceGetHandleByIndex_v2(i, out h) != 0) continue; var s = new StringBuilder(96); r.cards.Add(new KeyValuePair<IntPtr, string>(h, nvmlDeviceGetName(h, s, 96) == 0 ? s.ToString() : "NVIDIA")); }
                return r.cards.Count > 0 ? r : null;
            }
            catch (Exception e) { Paths.Log("nvml: " + e.Message); return null; }
        }
        public void Read(List<Device> to, Func<string, bool> need)
        {
            for (int i = 0; i < cards.Count; i++)
            {
                var h = cards[i].Key; uint t; Util u; var k = "gpu" + (i + 1) + "."; var d = new Device { Label = "GPU " + (i + 1), Name = cards[i].Value };
                if (need(k + "temp") && nvmlDeviceGetTemperature(h, 0, out t) == 0) d.Temp = t;
                if (need(k + "load") && nvmlDeviceGetUtilizationRates(h, out u) == 0) d.Load = u.Gpu;
                if (need(k + "clock") && nvmlDeviceGetClockInfo(h, 0, out t) == 0) d.Clock = t;
                if (need(k + "power") && nvmlDeviceGetPowerUsage(h, out t) == 0) d.Power = t / 1000f;
                to.Add(d);
            }
        }
    }

    sealed class IntelFast
    {
        [DllImport("kernel32")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        readonly IntelMsr msr = new IntelMsr(); readonly Stopwatch sw = Stopwatch.StartNew(); readonly GroupAffinity core0 = GroupAffinity.Single((ushort)0, 0);
        string name; double unit, lastTime = -1; float tj; uint lastE; long pI, pT; float? load;
        public static IntelFast Open()
        {
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
                {
                    if (k == null || Convert.ToString(k.GetValue("VendorIdentifier")) != "GenuineIntel") return null;
                    var r = new IntelFast { name = Convert.ToString(k.GetValue("ProcessorNameString")).Replace("(R)", "").Replace("(TM)", "").Trim() }; uint a = 0, d = 0;
                    if (r.msr.ReadMsr(0x606, out a, out d) && a != 0) r.unit = 1.0 / (1 << (int)(a >> 8 & 0x1F));
                    if (r.msr.ReadMsr(0x1A2, out a, out d)) r.tj = a >> 16 & 0xFF;
                    if (r.tj < 60) r.tj = 100;
                    return r;
                }
            }
            catch (Exception e) { Paths.Log("intel: " + e.Message); return null; }
        }
        public Device Read(Func<string, bool> need)
        {
            var d = new Device { Label = "CPU", Name = name }; uint a, b;
            if (need("cpu.temp") && msr.ReadMsr(0x1B1, out a, out b) && (a & 0x80000000) != 0) d.Temp = tj - (a >> 16 & 0x7F);
            if (need("cpu.clock") && msr.ReadMsr(0x198, out a, out b, core0) && (a >> 8 & 0xFF) != 0) d.Clock = (a >> 8 & 0xFF) * 100f;
            if (need("cpu.power") && unit > 0 && msr.ReadMsr(0x611, out a, out b))
            {
                double t = sw.Elapsed.TotalSeconds, dt = t - lastTime;
                if (lastTime >= 0 && dt > 0.05 && dt < 60) d.Power = (float)((a - lastE) * unit / dt);
                lastE = a; lastTime = t;
            }
            long i, k, u;
            if (GetSystemTimes(out i, out k, out u)) { long t = k + u, dt = t - pT; if (pT > 0 && dt > 0) load = Math.Max(0, Math.Min(100, 100f * (dt - (i - pI)) / dt)); pT = t; pI = i; }
            d.Load = load; return d;
        }
    }

    sealed class SensorReader : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)] class MEM { public uint Len = 64, Load; public ulong TotalPhys, AvailPhys, a, b, c, d, e; }
        [DllImport("kernel32")] static extern bool GlobalMemoryStatusEx([In, Out] MEM m);
        public volatile Snapshot Latest = new Snapshot();
        public volatile bool ShowAll, Calm;             // ShowAll: đang mở tab số nên đọc hết
        public volatile HashSet<string> Needed = new HashSet<string>();
        public event Action Updated;
        readonly AutoResetEvent wake = new AutoResetEvent(false); volatile bool stop; Thread t;
        public static bool DriverInstalled { get { try { return Pawn(); } catch { return false; } } }
        [MethodImpl(MethodImplOptions.NoInlining)] static bool Pawn() { return PawnIo.IsInstalled; }
        public void Start() { t = new Thread(() => { try { Run(); } catch (Exception e) { Paths.Log("cảm biến: " + e); } }) { IsBackground = true, Name = "sensors", Priority = ThreadPriority.BelowNormal }; t.Start(); }
        public void Wake() { wake.Set(); }

        void Run()
        {
            var nv = NvidiaFast.Open(); var intel = IntelFast.Open(); Computer pc = null; string last = null; bool first = true;
            if (nv == null || intel == null) try { pc = new Computer { IsCpuEnabled = intel == null, IsGpuEnabled = nv == null }; pc.Open(); } catch (Exception e) { Paths.Log("lhm: " + e.Message); pc = null; }
            while (!stop)
            {
                try
                {
                    var need = Needed; bool all = ShowAll || first; first = false; Func<string, bool> n = k => all || need.Contains(k);
                    var s = new Snapshot(); var m = new MEM();
                    if (GlobalMemoryStatusEx(m)) { s.RamTotal = m.TotalPhys / 1073741824.0; s.RamUsed = (m.TotalPhys - m.AvailPhys) / 1073741824.0; }
                    if (intel != null) s.Cpu = intel.Read(n);
                    if (nv != null) nv.Read(s.Gpus, n);
                    if (pc != null) Slow(pc, s);
                    Latest = s; var u = Updated; if (u != null) u();
                }
                catch (Exception e) { if (e.Message != last) Paths.Log("đọc cảm biến: " + e); last = e.Message; }
                wake.WaitOne(Calm ? 2000 : 1000);
            }
            if (pc != null) try { pc.Close(); } catch { }
        }
        static float? Pick(IHardware h, SensorType t, params string[] names)
        {
            foreach (var n in names) foreach (var s in h.Sensors) if (s.SensorType == t && s.Name == n && s.Value.HasValue && !float.IsNaN(s.Value.Value)) return s.Value;
            return null;
        }
        static void Slow(Computer pc, Snapshot s)
        {
            foreach (var h in pc.Hardware)
            {
                if (h.HardwareType == HardwareType.Cpu && s.Cpu == null)
                {
                    h.Update();
                    var c = h.Sensors.Where(x => x.SensorType == SensorType.Clock && x.Value > 0 && x.Name.Contains("Core")).Select(x => x.Value.Value).ToList();
                    s.Cpu = new Device { Label = "CPU", Name = h.Name, Temp = Pick(h, SensorType.Temperature, "CPU Package", "Core (Tctl/Tdie)", "Core (Tdie)", "Core (Tctl)", "Core Max"), Load = Pick(h, SensorType.Load, "CPU Total"), Clock = c.Count > 0 ? c.Max() : (float?)null, Power = Pick(h, SensorType.Power, "CPU Package", "Package") };
                }
                else if (h.HardwareType == HardwareType.GpuNvidia || h.HardwareType == HardwareType.GpuAmd || h.HardwareType == HardwareType.GpuIntel)
                {
                    h.Update();
                    s.Gpus.Add(new Device { Label = "GPU " + (s.Gpus.Count + 1), Name = h.Name, Temp = Pick(h, SensorType.Temperature, "GPU Core"), Load = Pick(h, SensorType.Load, "GPU Core", "D3D 3D"), Clock = Pick(h, SensorType.Clock, "GPU Core"), Power = Pick(h, SensorType.Power, "GPU Package", "GPU PPT", "GPU Core", "GPU Power") });
                }
            }
        }
        public void Dispose() { stop = true; wake.Set(); if (t != null) t.Join(2000); }
    }
}
