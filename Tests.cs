using System; using System.Collections.Generic; using System.Diagnostics; using System.Drawing; using System.IO; using System.IO.Pipes; using System.Linq; using System.Threading; using System.Windows.Forms;
namespace ManHinhTan
{
    class FakeLcd : ILcd { public int Ms; public byte[] Last; public List<double> At = new List<double>(); Stopwatch sw = Stopwatch.StartNew(); public bool BigEndian { get { return false; } } public string Name { get { return "giả lập"; } } public bool Send(byte[] p) { At.Add(sw.Elapsed.TotalMilliseconds); Last = (byte[])p.Clone(); if (Ms > 0) Thread.Sleep(Ms); return true; } public void Dispose() { } }
    static class Tests
    {
        static int bad; static void Ok(bool c, string s) { Console.WriteLine((c ? "  ok   " : "  HONG ") + s); if (!c) bad++; }
        public static int Run(string[] a)
        {
            Paths.Data = Path.GetFullPath(a[1]); if (a[0] == "ui") return Ui(a); if (a[0] == "pipe") return Pipe();
            if (Directory.Exists(Paths.Data)) Directory.Delete(Paths.Data, true);
            // ghép + xoay
            var r = new Random(1); var bg = new byte[Engine.FrameBytes]; r.NextBytes(bg); var o = new int[320 * 240]; var w = new int[320 * 240]; var wire = new byte[Engine.FrameBytes];
            Func<byte[], int, int> px = (b, i) => b[2 * i] | b[2 * i + 1] << 8;
            Engine.Compose(bg, o, w, wire, 100, false, false); bool good = true; for (int y = 0; y < 240; y++) for (int x = 0; x < 320; x++) if (px(wire, x * 240 + 239 - y) != px(bg, y * 320 + x)) good = false; Ok(good, "xoay 90 độ, không sai màu");
            Engine.Compose(bg, o, w, wire, 100, true, false); good = true; for (int y = 0; y < 240; y++) for (int x = 0; x < 320; x++) if (px(wire, (319 - x) * 240 + y) != px(bg, y * 320 + x)) good = false; Ok(good, "lật 180 độ");
            for (int i = 0; i < o.Length; i++) o[i] = unchecked((int)0xFF00FF00); Engine.Compose(bg, o, w, wire, 100, false, true); Ok(wire[0] == 0x07 && wire[1] == 0xE0, "đè chữ + đổi thứ tự màu");
            var sw = Stopwatch.StartNew(); for (int i = 0; i < 300; i++) Engine.Compose(bg, o, w, wire, 80, false, false); Console.WriteLine("  ghép 1 hình: " + (sw.Elapsed.TotalMilliseconds / 300).ToString("0.00") + " ms");
            // theme
            sw.Restart(); Import.BuiltIn(); var t = Theme.Load("lunea"); Ok(t != null && t.Items.Count == 7 && new FileInfo(t.Bg).Length == 144L * Engine.FrameBytes, "theme Lunéa: 144 khung, " + t.Items.Count + " chữ, " + t.Fps.ToString("0.0") + " fps, " + sw.ElapsedMilliseconds + " ms");
            Ok(t.Items[3].Kind == "cpu.temp" && t.Items[3].X == 274 && Math.Abs(t.Items[3].Size - 25) < .1, "đọc đúng vị trí chữ của TRCC");
            t.Items.Add(new Element { Kind = "text", Text = "a|b\\c\nd", Font = "Consolas" }); t.Save(); var t2 = Theme.Load("lunea"); Ok(t2.Items[7].Text == "a|b\\c\nd", "lưu và mở lại chữ"); t.Items.RemoveAt(7); t.Save();
            Import.TrccData = a[2]; Import.FromTrccFolder(); Ok(Theme.All().Count == 1, "không nhập trùng theme Lunéa");
            Import.ExtraFfmpeg = "/usr/local/bin/ffmpeg";
            sw.Restart(); var v = Import.FromFile(a[3]); Ok(new FileInfo(v.Bg).Length % Engine.FrameBytes == 0 && new FileInfo(v.Bg).Length / Engine.FrameBytes > 40, "nhập mp4: " + new FileInfo(v.Bg).Length / Engine.FrameBytes + " khung, " + sw.ElapsedMilliseconds + " ms");
            Import.FromFile(a[4]); try { File.WriteAllText(Path.Combine(Paths.Data, "x.mp4"), "zz"); Import.FromFile(Path.Combine(Paths.Data, "x.mp4")); Ok(false, "file hỏng"); } catch (Exception e) { Ok(e.Message.StartsWith("Không đọc"), "file hỏng báo lỗi, không sập"); }
            Ok(!Directory.GetDirectories(Paths.Themes).Any(d => d.EndsWith(".tmp")), "không để lại rác");
            // nhịp chạy
            foreach (int ms in new[] { 0, 38, 120 })
            {
                var lcd = new FakeLcd { Ms = ms }; var cfg = new Settings(); var sens = new SensorReader(); var link = new Link((out string why) => { why = null; return lcd; }) { TrccRunning = () => false }; var eng = new Engine(link, sens, cfg);
                link.Start(); eng.Start(); eng.Show(t); Thread.Sleep(500); lcd.At.Clear(); var cpu = Process.GetCurrentProcess().TotalProcessorTime; Thread.Sleep(5000); cpu = Process.GetCurrentProcess().TotalProcessorTime - cpu; var d = lcd.At.ToArray(); var gaps = d.Skip(1).Zip(d, (x, y) => x - y).OrderBy(x => x).ToArray();
                Console.WriteLine("  màn nhận " + ms + " ms/hình: " + (d.Length / 5.0) + " fps, khoảng cách giữa " + gaps[gaps.Length / 2].ToString("0.0") + ", 99% " + gaps[gaps.Length * 99 / 100].ToString("0.0") + ", lâu nhất " + gaps.Last().ToString("0.0") + " ms, CPU " + (cpu.TotalMilliseconds / 50).ToString("0.0") + "% một nhân");
                if (ms < 40) Ok(d.Length > 110, "đủ 24 fps");
                eng.Calm = true; Thread.Sleep(600); lcd.At.Clear(); Thread.Sleep(3200); Ok(lcd.At.Count <= 4, "lúc chơi game chỉ gửi " + lcd.At.Count + " hình trong 3 giây"); eng.Calm = false; Thread.Sleep(500); lcd.At.Clear(); Thread.Sleep(1000); Ok(lcd.At.Count > (ms == 120 ? 5 : 20), "thoát game chạy lại");
                eng.Dispose(); link.Dispose();
            }
            Console.WriteLine(bad == 0 ? "TAT CA DAT" : bad + " LOI"); return bad;
        }
        // Màn giả qua named pipe: thử đúng đoạn mã ghi song song thật.
        static int Pipe()
        {
            var got = new List<byte[]>(); int swallow = 0; int shake = 0;
            var srv = new NamedPipeServerStream("lcdgia", PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 65536, 65536);
            swallow = 100;   // giả vờ còn đang chờ nốt khung hình cũ
            new Thread(() => { try { srv.WaitForConnection(); var b = new byte[513]; var frame = new List<byte>(); int left = 0;
                while (true) { int n = 0; while (n < 513) { int k = srv.Read(b, n, 513 - n); if (k <= 0) return; n += k; }
                    if (b[0] != 0) { Console.WriteLine("lệch gói"); return; }
                    if (swallow > 0) { swallow--; continue; }
                    if (left == 0 && b[1] == 0xDA && b[13] == 1 && b[5] == 0) { shake++; var x = new byte[513]; x[1] = 0xDA; x[2] = 0xDB; x[3] = 0xDC; x[4] = 0xDD; x[13] = 1; x[5] = 0; x[6] = 58; srv.Write(x, 0, 513); srv.Flush(); continue; }
                    if (left == 0 && b[1] == 0xDA && b[5] == 2) { left = 301; frame.Clear(); }
                    if (left > 0) { frame.AddRange(b.Skip(1)); if (--left == 0) lock (got) got.Add(frame.ToArray()); } } } catch (Exception e) { Console.WriteLine("srv " + e.Message); } }) { IsBackground = true }.Start();
            Thread.Sleep(300); HidLcd.TestPath = @"\\.\pipe\lcdgia"; string why; var sw = Stopwatch.StartNew(); var d = HidLcd.Open(false, out why); Ok(d != null && shake == 1, "bắt tay, kể cả khi màn đang kẹt giữa khung hình: " + why + " " + sw.ElapsedMilliseconds + " ms"); if (d == null) return 1;
            var r = new Random(2); var sent = new List<byte[]>(); for (int i = 0; i < 60; i++) { var f = new byte[Engine.FrameBytes]; r.NextBytes(f); sent.Add(f); if (!d.Send(f)) { Ok(false, "gửi " + i); break; } } Thread.Sleep(300);
            lock (got) { bool same = got.Count == 60; for (int i = 0; i < got.Count && same; i++) { same = BitConverter.ToInt32(got[i], 16) == 153600 && got[i].Length == 301 * 512; for (int k = 0; same && k < 153600; k++) if (got[i][20 + k] != sent[i][k]) same = false; } Ok(same, "60 hình tới nơi nguyên vẹn, đúng thứ tự: " + got.Count); }
            srv.Dispose(); Ok(!d.Send(sent[0]), "rút dây thì báo mất kết nối, không treo"); d.Dispose(); Console.WriteLine(HidLcd.Find().Count + " find"); HidLcd.TestPath = null; Ok(HidLcd.Find().Count == 0, "dò thiết bị HID không lỗi");
            Console.WriteLine(bad == 0 ? "TAT CA DAT" : bad + " LOI"); return bad;
        }
        static int Ui(string[] a)
        {
            Application.EnableVisualStyles(); Import.BuiltIn(); var cfg = Settings.Load(); var lcd = new FakeLcd { Ms = 30 }; var sens = new SensorReader(); var link = new Link((out string why) => { why = null; return lcd; }) { TrccRunning = () => false }; var eng = new Engine(link, sens, cfg);
            sens.Latest = new Snapshot { Cpu = new Device { Temp = 46, Load = 12, Clock = 4500, Power = 38 }, RamUsed = 21.4, RamTotal = 64, Gpus = new List<Device> { new Device { Temp = 51, Load = 34, Clock = 1807, Power = 96 }, new Device { Temp = 42, Load = 0, Clock = 210, Power = 9 } } };
            link.Start(); eng.Start(); var f = new MainForm(cfg, eng, link, sens, false, true); int step = 0; var tm = new System.Windows.Forms.Timer { Interval = 2500 };
            Action<string> shot = n => { var p = Process.Start("import", "-window root " + a[2] + "/" + n + ".png"); p.WaitForExit(); };
            tm.Tick += (o, e) => { step++; if (step == 1) { shot("1"); f.TestKho(); } else if (step == 2) { shot("2"); f.TestPage(1); f.TestSelect(1); } else if (step == 3) { shot("3"); f.TestPage(2); } else { shot("4"); eng.Dispose(); link.Dispose(); Environment.Exit(0); } }; tm.Start(); Application.Run(f); return 0;
        }
    }
}
