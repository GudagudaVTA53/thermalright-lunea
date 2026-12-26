using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Principal;
using System.Text;
using System.Threading;

namespace ManHinhTan
{
    static class Paths
    {
        public static string Data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Thermalright Lunea");
        public static string Themes { get { return Path.Combine(Data, "Themes"); } }
        public static string Kho { get { return Path.Combine(Data, "Kho"); } }
        static readonly object L = new object();
        public static void Log(string s)
        {
            try
            {
                lock (L)
                {
                    Directory.CreateDirectory(Data);
                    var f = Path.Combine(Data, "log.txt");
                    if (File.Exists(f) && new FileInfo(f).Length > 300000) File.Delete(f);
                    File.AppendAllText(f, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + s + "\r\n");
                }
            }
            catch { }
        }
        public static void Write(string file, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            var t = file + ".tmp";
            File.WriteAllText(t, text, new UTF8Encoding(false));
            if (File.Exists(file)) File.Delete(file);
            File.Move(t, file);
        }
    }

    static class Bundle
    {
        static readonly Assembly Self = Assembly.GetExecutingAssembly();
        static readonly Dictionary<string, Assembly> Loaded = new Dictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase);
        public static void Hook()
        {
            AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
            {
                var n = new AssemblyName(e.Name).Name;
                lock (Loaded)
                {
                    Assembly a;
                    if (Loaded.TryGetValue(n, out a)) return a;
                    var b = Bytes("lib/" + n + ".dll");
                    if (b != null) Loaded[n] = a = Assembly.Load(b);
                    return a;
                }
            };
        }
        public static byte[] Bytes(string name)
        {
            using (var s = Self.GetManifestResourceStream(name))
            {
                if (s == null) return null;
                var m = new MemoryStream(); s.CopyTo(m); return m.ToArray();
            }
        }
    }

    static class AutoStart
    {
        const string Task = "ThermalrightLunea";
        public static bool Enabled { get { try { return Run("/query /tn " + Task) == 0; } catch { return false; } } }
        public static int Run(string args)
        {
            try
            {
                using (var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), args) { UseShellExecute = false, CreateNoWindow = true }))
                    return p.WaitForExit(10000) ? p.ExitCode : -1;
            }
            catch (Exception e) { Paths.Log("schtasks: " + e.Message); return -1; }
        }
        public static bool Set(bool on)
        {
            if (!on) return Run("/delete /f /tn " + Task) == 0;
            try
            {
                Directory.CreateDirectory(Paths.Data);
                Func<string, string> x = SecurityElement.Escape;
                var exe = Assembly.GetExecutingAssembly().Location; var sid = WindowsIdentity.GetCurrent().User.Value;
                var f = Path.Combine(Paths.Data, "task.xml");
                File.WriteAllText(f, "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\"><Triggers><LogonTrigger><Enabled>true</Enabled><UserId>" + x(sid) + "</UserId></LogonTrigger></Triggers><Principals><Principal id=\"Author\"><UserId>" + x(sid) + "</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals><Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><ExecutionTimeLimit>PT0S</ExecutionTimeLimit><Priority>5</Priority></Settings><Actions Context=\"Author\"><Exec><Command>" + x(exe) + "</Command><Arguments>--tray</Arguments></Exec></Actions></Task>", Encoding.Unicode);
                int rc = Run("/create /f /tn " + Task + " /xml \"" + f + "\"");
                File.Delete(f);
                return rc == 0;
            }
            catch (Exception e) { Paths.Log("autostart: " + e.Message); return false; }
        }
    }

    // Bản trước tên ManHinhTan: tắt nó, chuyển cài đặt và mục khởi động sang tên mới, dọn file exe cũ nằm cạnh.
    static class OldName
    {
        public static void Move()
        {
            try
            {
                foreach (var p in Process.GetProcessesByName("ManHinhTan")) using (p) { p.Kill(); p.WaitForExit(5000); }
                var old = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ManHinhTan");
                if (Directory.Exists(old) && !Directory.Exists(Paths.Data)) Directory.Move(old, Paths.Data);
                if (AutoStart.Run("/query /tn ManHinhTan") == 0 && AutoStart.Set(true)) AutoStart.Run("/delete /f /tn ManHinhTan");
                var exe = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "ManHinhTan.exe");
                if (File.Exists(exe)) File.Delete(exe);
            }
            catch (Exception e) { Paths.Log("chuyển tên cũ: " + e.Message); }
        }
    }

    sealed class Settings
    {
        public string Theme = "lunea";
        public int Brightness = 100, MaxFps = 24;
        public bool Flip, CalmInGame = true, Swap, SafeSend, FirstRunDone;
        static string F { get { return Path.Combine(Paths.Data, "caidat.txt"); } }
        public static Settings Load()
        {
            var s = new Settings();
            try
            {
                if (File.Exists(F)) foreach (var l in File.ReadAllLines(F))
                {
                    int i = l.IndexOf('='); if (i < 1) continue;
                    string k = l.Substring(0, i), v = l.Substring(i + 1); int n; int.TryParse(v, out n);
                    if (k == "theme" && v.Length > 0) s.Theme = v;
                    else if (k == "sang") s.Brightness = Math.Max(10, Math.Min(100, n));
                    else if (k == "fps") s.MaxFps = Math.Max(1, Math.Min(30, n));
                    else if (k == "lat") s.Flip = n == 1;
                    else if (k == "game") s.CalmInGame = n == 1;
                    else if (k == "doimau") s.Swap = n == 1;
                    else if (k == "antoan") s.SafeSend = n == 1;
                    else if (k == "first") s.FirstRunDone = n == 1;
                }
            }
            catch (Exception e) { Paths.Log("cài đặt: " + e.Message); }
            return s;
        }
        public void Save()
        {
            Func<bool, int> b = x => x ? 1 : 0;
            try { Paths.Write(F, "theme=" + Theme + "\nsang=" + Brightness + "\nfps=" + MaxFps + "\nlat=" + b(Flip) + "\ngame=" + b(CalmInGame) + "\ndoimau=" + b(Swap) + "\nantoan=" + b(SafeSend) + "\nfirst=" + b(FirstRunDone) + "\n"); }
            catch (Exception e) { Paths.Log("lưu cài đặt: " + e.Message); }
        }
    }

    sealed class Element
    {
        public string Kind, Text = "", Font = "";
        public float X = 160, Y = 120, Size = 24;
        public bool Bold = true, Shadow;
        public int Color = unchecked((int)0xFFFFFFFF);
        public Element Clone() { return (Element)MemberwiseClone(); }
        static string Esc(string s) { return s.Replace("\\", "\\\\").Replace("|", "\\p").Replace("\r", "").Replace("\n", "\\n"); }
        static string Un(string s)
        {
            var b = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
                if (s[i] == '\\' && i + 1 < s.Length) { i++; b.Append(s[i] == 'p' ? '|' : s[i] == 'n' ? '\n' : s[i]); } else b.Append(s[i]);
            return b.ToString();
        }
        public string Line() { var c = CultureInfo.InvariantCulture; return string.Join("|", Kind, X.ToString(c), Y.ToString(c), Size.ToString(c), Bold ? "1" : "0", Shadow ? "1" : "0", ((uint)Color).ToString("X8"), Esc(Font), Esc(Text)); }
        public static Element Parse(string l)
        {
            var p = l.Split('|'); if (p.Length < 9) return null;
            var c = CultureInfo.InvariantCulture; var e = new Element { Kind = p[0] }; uint col;
            if (!float.TryParse(p[1], NumberStyles.Float, c, out e.X) || !float.TryParse(p[2], NumberStyles.Float, c, out e.Y) || !float.TryParse(p[3], NumberStyles.Float, c, out e.Size) || !uint.TryParse(p[6], NumberStyles.HexNumber, c, out col)) return null;
            e.Size = Math.Max(8, Math.Min(140, e.Size)); e.Bold = p[4] == "1"; e.Shadow = p[5] == "1"; e.Color = (int)col; e.Font = Un(p[7]); e.Text = Un(p[8]);
            return e;
        }
    }

    sealed class Theme
    {
        public string Id, Name = "";
        public double Fps = 24;
        public List<Element> Items = new List<Element>();
        public string Dir { get { return Path.Combine(Paths.Themes, Id); } }
        public string Bg { get { return Path.Combine(Dir, "bg.bin"); } }
        public string Mask { get { return Path.Combine(Dir, "mask.png"); } }
        public string Thumb { get { return Path.Combine(Dir, "thumb.png"); } }
        public static Theme Load(string id)
        {
            var t = new Theme { Id = id };
            if (!File.Exists(t.Bg)) return null;
            var f = Path.Combine(t.Dir, "theme.txt");
            if (File.Exists(f)) foreach (var l in File.ReadAllLines(f))
            {
                if (l.StartsWith("name=")) t.Name = l.Substring(5);
                else if (l.StartsWith("fps=")) { double.TryParse(l.Substring(4), NumberStyles.Float, CultureInfo.InvariantCulture, out t.Fps); if (!(t.Fps >= 1 && t.Fps <= 60)) t.Fps = 24; }
                else if (l.StartsWith("el=")) { var e = Element.Parse(l.Substring(3)); if (e != null) t.Items.Add(e); }
            }
            return t;
        }
        public void Save()
        {
            Paths.Write(Path.Combine(Dir, "theme.txt"), "name=" + Name.Replace("\n", " ") + "\nfps=" + Fps.ToString("0.###", CultureInfo.InvariantCulture) + "\n" + string.Concat(Items.Select(e => "el=" + e.Line() + "\n")));
        }
        public static List<string> All()
        {
            if (!Directory.Exists(Paths.Themes)) return new List<string>();
            return new DirectoryInfo(Paths.Themes).GetDirectories().Where(d => File.Exists(Path.Combine(d.FullName, "bg.bin")) && !d.Name.EndsWith(".tmp"))
                .OrderByDescending(d => d.CreationTimeUtc).Select(d => d.Name).ToList();
        }
        public static List<Element> DefaultItems()
        {
            return new List<Element>
            {
                new Element { Kind = "time", X = 88, Y = 42, Size = 52, Shadow = true },
                new Element { Kind = "cpu.temp", Text = "CPU ", X = 72, Y = 212, Size = 26, Shadow = true, Color = unchecked((int)0xFFF6A9CB) },
                new Element { Kind = "gpu1.temp", Text = "GPU ", X = 246, Y = 212, Size = 26, Shadow = true, Color = unchecked((int)0xFFFFD79A) },
            };
        }
    }

    // Đưa ảnh, GIF, video và theme của TRCC về một dạng duy nhất: các khung 320x240 đã giải nén sẵn,
    // nên lúc chạy chỉ việc đọc ra gửi, không phải giải mã gì nữa.
    static class Import
    {
        const int W = Engine.W, H = Engine.H;
        public const int MaxSeconds = 60;
        static readonly object FfLock = new object();

        public static byte[] To565(Bitmap src)
        {
            using (var b = Fit(src))
            {
                var d = b.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
                var row = new int[W]; var r = new byte[W * H * 2];
                for (int y = 0, o = 0; y < H; y++)
                {
                    Marshal.Copy(d.Scan0 + y * d.Stride, row, 0, W);
                    for (int x = 0; x < W; x++, o += 2) { int p = row[x], v = (p >> 8 & 0xF800) | (p >> 5 & 0x7E0) | (p >> 3 & 0x1F); r[o] = (byte)v; r[o + 1] = (byte)(v >> 8); }
                }
                b.UnlockBits(d);
                return r;
            }
        }
        static Bitmap Fit(Image s)
        {
            var b = new Bitmap(W, H, PixelFormat.Format32bppRgb);
            using (var g = Graphics.FromImage(b))
            {
                g.Clear(Color.Black); g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                double k = Math.Max((double)W / s.Width, (double)H / s.Height); float w = (float)(s.Width * k), h = (float)(s.Height * k);
                using (var a = new ImageAttributes()) { a.SetWrapMode(WrapMode.TileFlipXY); g.DrawImage(s, new[] { new PointF((W - w) / 2, (H - h) / 2), new PointF((W + w) / 2, (H - h) / 2), new PointF((W - w) / 2, (H + h) / 2) }, new RectangleF(0, 0, s.Width, s.Height), GraphicsUnit.Pixel, a); }
            }
            return b;
        }
        public static Bitmap From565(byte[] f)
        {
            var b = new Bitmap(W, H, PixelFormat.Format32bppRgb); var px = new int[W * H];
            for (int i = 0; i < px.Length; i++) { int v = f[2 * i] | f[2 * i + 1] << 8; int r = v >> 11, g = v >> 5 & 63, c = v & 31; px[i] = (r << 3 | r >> 2) << 16 | (g << 2 | g >> 4) << 8 | (c << 3 | c >> 2); }
            Engine.Put(b, px); return b;
        }

        static string FreeId(string p) { var id = p; for (int i = 2; Directory.Exists(Path.Combine(Paths.Themes, id)); i++) id = p + "-" + i; return id; }

        static Theme Commit(string id, string name, double fps, List<Element> items, Action<string> fill)
        {
            var tmp = Path.Combine(Paths.Themes, id + ".tmp");
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            Directory.CreateDirectory(tmp);
            try
            {
                fill(tmp);
                var bg = Path.Combine(tmp, "bg.bin");
                if (!File.Exists(bg) || new FileInfo(bg).Length < Engine.FrameBytes) throw new Exception("File này không có hình nào đọc được.");
                if (!File.Exists(Path.Combine(tmp, "thumb.png")))
                {
                    var f = new byte[Engine.FrameBytes]; using (var s = File.OpenRead(bg)) s.Read(f, 0, f.Length);
                    using (var b = From565(f)) b.Save(Path.Combine(tmp, "thumb.png"), ImageFormat.Png);
                }
                var dir = Path.Combine(Paths.Themes, id);
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
                Directory.Move(tmp, dir);
                var t = new Theme { Id = id, Name = name, Fps = fps, Items = items }; t.Save();
                return t;
            }
            catch { try { Directory.Delete(tmp, true); } catch { } throw; }
        }

        public static Theme FromFile(string file, string id = null, string name = null)
        {
            name = name ?? Path.GetFileNameWithoutExtension(file);
            id = id ?? FreeId("cua-toi-" + DateTime.Now.ToString("yyMMdd-HHmmss"));
            var ext = Path.GetExtension(file).ToLowerInvariant();
            if (ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp")
                return Commit(id, name, 1, Theme.DefaultItems(), d => { using (var b = new Bitmap(file)) { Turn(b); File.WriteAllBytes(Path.Combine(d, "bg.bin"), To565(b)); } });
            var ff = Ffmpeg();
            if (ff == null && ext == ".gif") return Gif(file, id, name);
            if (ff == null) throw new Exception("Cần ffmpeg để mở loại file này. App lấy nó từ thư mục TRCC nhưng không tìm thấy.");
            bool still = ext == ".webp" || ext == ".avif" || ext == ".heic";
            return Commit(id, name, still ? 1 : 24, Theme.DefaultItems(), d =>
            {
                string err = RunFf(ff, "-v error -y -threads 2 -t " + MaxSeconds + " -i \"" + file + "\" -an -sn -vf \"" + (still ? "" : "fps=24,") + "scale=320:240:force_original_aspect_ratio=increase:flags=lanczos,crop=320:240\"" + (still ? " -frames:v 1" : "") + " -pix_fmt rgb565le -f rawvideo \"" + Path.Combine(d, "bg.bin") + "\"");
                if (err != null) throw new Exception("Không đọc được file này. " + err);
            });
        }

        static void Turn(Bitmap b)
        {
            try
            {
                if (!b.PropertyIdList.Contains(0x112)) return;
                int o = b.GetPropertyItem(0x112).Value[0];
                if (o == 3) b.RotateFlip(RotateFlipType.Rotate180FlipNone); else if (o == 6) b.RotateFlip(RotateFlipType.Rotate90FlipNone); else if (o == 8) b.RotateFlip(RotateFlipType.Rotate270FlipNone);
            }
            catch { }
        }

        static Theme Gif(string file, string id, string name)
        {
            return Commit(id, name, 24, Theme.DefaultItems(), d =>
            {
                using (var b = new Bitmap(file)) using (var o = File.Create(Path.Combine(d, "bg.bin")))
                {
                    int n = b.GetFrameCount(FrameDimension.Time); byte[] delays = null; try { delays = b.GetPropertyItem(0x5100).Value; } catch { }
                    double t = 0; int done = 0;
                    for (int i = 0; i < n && done < 24 * MaxSeconds; i++)
                    {
                        b.SelectActiveFrame(FrameDimension.Time, i); var f = To565(b);
                        int cs = delays != null && delays.Length >= 4 * i + 4 ? BitConverter.ToInt32(delays, 4 * i) : 10; t += (cs < 2 ? 10 : cs) / 100.0;
                        while (done < t * 24 && done < 24 * MaxSeconds) { o.Write(f, 0, f.Length); done++; }
                    }
                }
            });
        }

        static string RunFf(string exe, string args)
        {
            using (var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true }))
            {
                try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
                string err = null; var th = new Thread(() => { try { err = p.StandardError.ReadToEnd(); } catch { } }) { IsBackground = true }; th.Start();
                if (!p.WaitForExit(180000)) { try { p.Kill(); } catch { } return "Chuyển đổi quá lâu."; }
                th.Join(1000);
                if (p.ExitCode == 0) return null;
                Paths.Log("ffmpeg: " + err); return "";
            }
        }

        public static string TrccDir()
        {
            foreach (var p in new[] { @"D:\Thermalright\TRCCCAP", @"C:\Thermalright\TRCCCAP", @"D:\PhanMem\Thermalright\TRCCCAP", @"E:\Thermalright\TRCCCAP", @"C:\Program Files\Thermalright\TRCCCAP", @"C:\Program Files (x86)\Thermalright\TRCCCAP" })
                if (File.Exists(Path.Combine(p, "ffmpeg.exe"))) return p;
            return null;
        }
        public static string TrccData = @"C:\TRCCCAP\Data\USBLCD";
        public static string ExtraFfmpeg;   // cho bản chạy thử

        // Chép ffmpeg của TRCC về một lần, để sau này gỡ TRCC app vẫn chạy.
        public static string Ffmpeg()
        {
            lock (FfLock)
            {
                if (ExtraFfmpeg != null) return ExtraFfmpeg;
                var own = Path.Combine(Paths.Data, "bin", "ffmpeg.exe");
                if (File.Exists(own)) return own;
                var d = TrccDir(); if (d == null) return null;
                var src = Path.Combine(d, "ffmpeg.exe");
                try { Directory.CreateDirectory(Path.GetDirectoryName(own)); File.Copy(src, own + ".tmp", true); File.Move(own + ".tmp", own); return own; }
                catch (Exception e) { Paths.Log("chép ffmpeg: " + e.Message); return src; }
            }
        }

        public static Theme FromTrcc(string id, string name, Func<string, byte[]> file)
        {
            var dc = file("config1.dc"); var zt = file("Theme.zt"); double fps = 24;
            return Commit(id, name, zt == null ? 1 : ZtFps(zt, out fps), dc == null ? Theme.DefaultItems() : Dc(dc), d =>
            {
                using (var o = File.Create(Path.Combine(d, "bg.bin")))
                {
                    if (zt != null)
                    {
                        int n = BitConverter.ToInt32(zt, 1), p = 5 + 4 * n;
                        for (int i = 0; i < n && i < 1500 && p + 4 <= zt.Length; i++)
                        {
                            int len = BitConverter.ToInt32(zt, p); p += 4; if (len <= 0 || p + len > zt.Length) break;
                            using (var b = new Bitmap(new MemoryStream(zt, p, len))) { var f = To565(b); o.Write(f, 0, f.Length); }
                            p += len;
                        }
                    }
                    else { var bg = file("00.png"); if (bg == null) throw new Exception("Theme thiếu ảnh nền."); using (var b = new Bitmap(new MemoryStream(bg))) { var f = To565(b); o.Write(f, 0, f.Length); } }
                }
                var m = file("01.png"); if (m != null) File.WriteAllBytes(Path.Combine(d, "mask.png"), m);
                var th = file("Theme.png"); if (th != null) File.WriteAllBytes(Path.Combine(d, "thumb.png"), th);
            });
        }
        static double ZtFps(byte[] zt, out double fps)
        {
            if (zt.Length < 9 || zt[0] != 0xDC) throw new Exception("Theme.zt không đúng dạng.");
            int n = BitConverter.ToInt32(zt, 1); if (n < 1 || 5 + 4L * n > zt.Length) throw new Exception("Theme.zt bị hỏng.");
            int last = BitConverter.ToInt32(zt, 5 + 4 * (n - 1)); fps = n > 1 && last > 0 ? (n - 1) * 1000.0 / last : 24; return fps = Math.Max(1, Math.Min(60, fps));
        }

        static List<Element> Dc(byte[] b)
        {
            var r = new List<Element>();
            try
            {
                using (var s = new BinaryReader(new MemoryStream(b), Encoding.UTF8))
                {
                    if (s.ReadByte() != 0xDD) return Theme.DefaultItems();
                    s.ReadBoolean(); int n = s.ReadInt32();
                    for (int i = 0; i < n && i < 100; i++)
                    {
                        int mode = s.ReadInt32(), sub = s.ReadInt32(), x = s.ReadInt32(), y = s.ReadInt32(), main = s.ReadInt32(), item = s.ReadInt32();
                        s.ReadString(); float size = s.ReadSingle(); int style = s.ReadByte(), unit = s.ReadByte(); s.ReadByte();
                        int a = s.ReadByte(), cr = s.ReadByte(), cg = s.ReadByte(), cb = s.ReadByte(); var text = s.ReadString();
                        string k = mode == 1 ? "time" : mode == 2 ? "day" : mode == 3 ? "date" : mode == 4 ? "text" : Hw(main, item); if (k == null) continue;
                        r.Add(new Element { Kind = k, Text = k == "text" ? text : "", X = x, Y = y, Size = unit == 3 ? size * 96 / 72 : size, Bold = (style & 1) != 0, Color = a << 24 | cr << 16 | cg << 8 | cb });
                    }
                }
            }
            catch (Exception e) { Paths.Log("đọc config1.dc: " + e.Message); }
            return r;
        }
        static string Hw(int main, int item)
        {
            string d = main == 0 ? "cpu" : main == 1 ? "gpu1" : main == 2 ? "ram" : null;
            if (d == "ram") return "ram.load";
            return d == null ? null : item == 1 ? d + ".temp" : item == 2 ? d + ".load" : item == 3 ? d + ".clock" : item == 4 ? d + ".power" : null;
        }

        // Lần đầu mở: dựng theme Lunéa có sẵn và chép theme, ảnh xem trước của TRCC về thư mục riêng.
        public static void BuiltIn()
        {
            if (!File.Exists(Path.Combine(Paths.Themes, "lunea", "bg.bin"))) FromTrcc("lunea", "Lunéa ngủ trên mây", n => Bundle.Bytes("lunea/" + n));
        }
        public static void FromTrccFolder()
        {
            var dir = Path.Combine(TrccData, "Theme320240"); long own = Bundle.Bytes("lunea/Theme.zt").Length;
            if (Directory.Exists(dir)) foreach (var d in Directory.GetDirectories(dir))
            {
                try
                {
                    var id = "trcc-" + Path.GetFileName(d).ToLowerInvariant(); if (Directory.Exists(Path.Combine(Paths.Themes, id))) continue;
                    var z = Path.Combine(d, "Theme.zt"); if (File.Exists(z) && new FileInfo(z).Length == own) continue;
                    FromTrcc(id, "TRCC " + Path.GetFileName(d).Replace("Theme", ""), n => { var f = Path.Combine(d, n); return File.Exists(f) ? File.ReadAllBytes(f) : null; });
                }
                catch (Exception e) { Paths.Log("theme " + d + ": " + e.Message); }
            }
        }
        public static void CopyKho()
        {
            var web = Path.Combine(TrccData, "Web", "320240"); if (!Directory.Exists(web)) return;
            Directory.CreateDirectory(Paths.Kho);
            foreach (var f in Directory.GetFiles(web))
            {
                var fi = new FileInfo(f); var ext = fi.Extension.ToLowerInvariant();
                if (!(ext == ".png" && fi.Length > 1000) && ext != ".mp4") continue;
                var to = Path.Combine(Paths.Kho, fi.Name); if (!File.Exists(to)) try { File.Copy(f, to); } catch (Exception e) { Paths.Log("kho: " + e.Message); }
            }
        }

        public static Theme FromKho(string name, Action<int> progress)
        {
            var id = "kho-" + name; var have = Theme.Load(id); if (have != null) return have;
            var mp4 = Path.Combine(Paths.Kho, name + ".mp4");
            if (!File.Exists(mp4)) Download("http://www.czhorde.com/tr/bj320240/" + name + ".mp4", mp4, progress);
            progress(-1);
            return FromFile(mp4, id, "Kho " + name);
        }
        static void Download(string url, string to, Action<int> progress)
        {
            var q = (HttpWebRequest)WebRequest.Create(url); q.Timeout = 15000; q.ReadWriteTimeout = 15000; q.UserAgent = "Mozilla/5.0";
            var tmp = to + ".tmp";
            try
            {
                using (var r = q.GetResponse()) using (var s = r.GetResponseStream()) using (var o = File.Create(tmp))
                {
                    var b = new byte[65536]; long got = 0; int n;
                    while ((n = s.Read(b, 0, b.Length)) > 0)
                    {
                        if (got == 0 && (n < 8 || Encoding.ASCII.GetString(b, 4, 4) != "ftyp")) throw new Exception("không phải video");
                        o.Write(b, 0, n); got += n; if (got > 60000000) throw new Exception("file quá lớn");
                        if (r.ContentLength > 0) progress((int)(got * 100 / r.ContentLength));
                    }
                    if (got == 0 || (r.ContentLength > 0 && got != r.ContentLength)) throw new Exception("tải thiếu");
                }
                if (File.Exists(to)) File.Delete(to); File.Move(tmp, to);
            }
            catch (Exception e) { Paths.Log("tải " + url + ": " + e.Message); try { File.Delete(tmp); } catch { } throw new Exception("Không tải được hình từ máy chủ của TRCC. Thử lại sau."); }
        }
    }
}
