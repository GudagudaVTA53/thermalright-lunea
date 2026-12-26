using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace ManHinhTan
{
    sealed class MainForm : Form
    {
        [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int n);
        [DllImport("user32")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
        [DllImport("shell32")] static extern int SHQueryUserNotificationState(out int s);
        [DllImport("user32", CharSet = CharSet.Unicode)] public static extern uint RegisterWindowMessage(string s);
        [DllImport("user32")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
        [DllImport("user32")] static extern bool ChangeWindowMessageFilterEx(IntPtr h, uint m, uint a, IntPtr s);
        struct RECT { public int L, T, R, B; }
        public static uint ShowMsg;

        readonly Settings cfg; readonly Engine eng; readonly Link link; readonly SensorReader sens; readonly bool test; bool startHidden, quitting;
        readonly Preview view = new Preview(); readonly Grid grid = new Grid(); readonly NotifyIcon tray = new NotifyIcon();
        readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer { Interval = 1000 }, saver = new System.Windows.Forms.Timer { Interval = 600 };
        readonly Panel pLook = new Panel(), pNum = new Panel(), pSet = new Panel(), edit = new Panel(); readonly Btn tLook, tNum, tSet, mine, kho, flip, killTrcc; readonly Slider bright;
        readonly Label status = new Label(), editHint = new Label(), editName = new Label(), drvNote = new Label(); Btn drvBtn;
        readonly List<Chip> chips = new List<Chip>(); Slider size; Btn bold, shadow, font, del; TextBox text; readonly List<Ctl> sw = new List<Ctl>(); Toggle auto; bool syncing;
        Theme cur; bool showKho;
        static readonly string[] Fonts = { "Segoe UI", "Segoe UI Black", "Bahnschrift", "Consolas", "Georgia", "Impact", "Comic Sans MS", "Segoe Print" };
        static readonly int[] Swatch = { 0xFFFFFF, 0xF6A9CB, 0xFFD79A, 0xCBB8F7, 0x8FD8FF, 0x8EF0B8, 0xFF7A7A, 0xFFB14A, 0x000000 };

        static int I(double v) { return Pal.I(v); }

        public MainForm(Settings c, Engine e, Link l, SensorReader s, bool hidden, bool testMode)
        {
            cfg = c; eng = e; link = l; sens = s; startHidden = hidden; test = testMode;
            using (var g = CreateGraphics()) Pal.S = test ? 1 : g.DpiX / 96f;
            Text = "Thermalright Lunéa"; BackColor = Pal.Bg; ForeColor = Pal.Text; Font = Pal.F(13); AutoScaleMode = AutoScaleMode.None; FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen; ClientSize = new Size(I(1000), I(640)); DoubleBuffered = true; KeyPreview = true;
            Icon = MakeIcon();

            view.SetBounds(I(24), I(24), I(480), I(360)); view.Eng = eng; view.TextOf = x => Engine.TextOf(x, sens.Latest, DateTime.Now); Controls.Add(view);
            eng.Frame += view.FrameReady; view.Selected += SyncEdit; view.Moved += () => eng.SetItems(cur.Items); view.Dropped += Dirty;
            Lab(status, this, 24, 394, 330, 30, 13, Pal.Muted); status.AutoEllipsis = true;
            flip = Add(this, new Btn("Lật ngược màn"), 372, 394, 132, 30); flip.On = cfg.Flip; flip.Click += (o, a) => { cfg.Flip = flip.On = !cfg.Flip; cfg.Save(); eng.Refresh(); flip.Invalidate(); };
            killTrcc = Add(this, new Btn("Tắt TRCC") { Primary = true }, 372, 394, 132, 30); killTrcc.Visible = false; killTrcc.Click += (o, a) => { killTrcc.Enabled = false; Bg(() => Trcc.Close(), ok => { killTrcc.Enabled = true; if (!ok) Say("Chưa tắt được TRCC. Tắt nó ở khay cạnh đồng hồ giúp mình."); }); };
            bright = Add(this, new Slider("Độ sáng", 10, 100, cfg.Brightness, "%"), 24, 430, 480, 30); bright.Changed += () => { cfg.Brightness = bright.Value; eng.Refresh(); saver.Stop(); saver.Start(); };

            edit.BackColor = Pal.Bg; edit.SetBounds(I(24), I(472), I(480), I(146)); Controls.Add(edit); BuildEdit();
            Lab(editHint, this, 24, 484, 480, 60, 13, Pal.Muted); editHint.TextAlign = ContentAlignment.TopLeft; editHint.Text = "Bấm vào chữ trên màn hình ở trên để đổi màu, đổi cỡ, hoặc kéo nó đi chỗ khác.\nKéo thả ảnh, GIF hay video vào đây để làm hình nền.";

            tLook = Tab("Hình nền", 536, 0); tNum = Tab("Chữ và số", 636, 1); tSet = Tab("Cài đặt", 746, 2);
            foreach (var p in new[] { pLook, pNum, pSet }) { p.BackColor = Pal.Bg; p.SetBounds(I(536), I(74), I(440), I(546)); Controls.Add(p); }
            mine = Add(pLook, new Btn("Của tôi") { On = true }, 0, 0, 92, 32); kho = Add(pLook, new Btn("Kho TRCC"), 100, 0, 100, 32);
            mine.Click += (o, a) => ShowList(false); kho.Click += (o, a) => ShowList(true);
            grid.SetBounds(0, I(44), I(440), I(502)); pLook.Controls.Add(grid); grid.Chosen += Choose; grid.Menu += TileMenu;
            BuildNumbers(); BuildSettings(); Page(0);

            var m = new ContextMenuStrip(); m.Items.Add("Mở Thermalright Lunéa", null, (o, a) => ShowMain()); m.Items.Add("Mở thư mục hình", null, (o, a) => Try(() => { Directory.CreateDirectory(Paths.Themes); Process.Start("explorer.exe", "\"" + Paths.Data + "\""); })); m.Items.Add(new ToolStripSeparator()); m.Items.Add("Thoát hẳn", null, (o, a) => { quitting = true; Close(); });
            tray.Icon = Icon; tray.Text = Text; tray.ContextMenuStrip = m; tray.DoubleClick += (o, a) => ShowMain(); tray.MouseClick += (o, a) => { if (a.Button == MouseButtons.Left) ShowMain(); }; tray.Visible = !test;

            view.FileDropped += AddFile;
            saver.Tick += (o, a) => { saver.Stop(); SaveNow(); }; tick.Tick += (o, a) => Try(Tick); tick.Start();
            sens.Updated += () => { try { if (IsHandleCreated && Visible && pNum.Visible) BeginInvoke((Action)SyncChips); } catch { } };
            Use(Theme.Load(cfg.Theme) ?? Theme.Load("lunea")); ShowList(false); Tick();
        }

        // ---------- dựng giao diện ----------
        static T Add<T>(Control p, T c, double x, double y, double w, double h) where T : Control { c.SetBounds(I(x), I(y), I(w), I(h)); p.Controls.Add(c); return c; }
        static void Lab(Label l, Control p, double x, double y, double w, double h, int px, Color c) { l.AutoSize = false; l.UseMnemonic = false; l.Font = Pal.F(px); l.ForeColor = c; l.BackColor = Pal.Bg; l.TextAlign = ContentAlignment.MiddleLeft; l.SetBounds(I(x), I(y), I(w), I(h)); p.Controls.Add(l); }
        Btn Tab(string t, int x, int i) { var b = new Btn(t) { Tab = true }; Add(this, b, x, 24, 90, 34); b.Click += (o, a) => Page(i); return b; }
        void Page(int i)
        {
            pLook.Visible = i == 0; pNum.Visible = i == 1; pSet.Visible = i == 2; tLook.On = i == 0; tNum.On = i == 1; tSet.On = i == 2; tLook.Invalidate(); tNum.Invalidate(); tSet.Invalidate();
            sens.ShowAll = i == 1 && Visible; if (i == 1) { sens.Wake(); SyncChips(); }
        }
        public void TestPage(int i) { Page(i); }
        public void TestKho() { ShowList(true); }
        public void TestSelect(int i) { view.Pick(cur.Items[i]); }

        void BuildEdit()
        {
            Lab(editName, edit, 0, 0, 200, 28, 14, Pal.Text); editName.Font = Pal.F(14, true);
            text = new TextBox { BorderStyle = BorderStyle.FixedSingle, BackColor = Pal.Raise, ForeColor = Pal.Text, Font = Pal.F(13), MaxLength = 60 }; Add(edit, text, 206, 2, 192, 26);
            text.TextChanged += (o, a) => Edit(x => x.Text = text.Text);
            del = Add(edit, new Btn("Xóa"), 408, 0, 72, 28); del.Click += (o, a) => { if (view.Sel == null) return; cur.Items.Remove(view.Sel); view.Pick(null); ItemsChanged(); };
            for (int i = 0; i < Swatch.Length; i++) { int v = Swatch[i]; var b = new Dot { C = Color.FromArgb(255, v >> 16, v >> 8 & 255, v & 255) }; Add(edit, b, i * 36, 38, 30, 30); b.Click += (o, a) => Edit(x => x.Color = b.C.ToArgb()); sw.Add(b); }
            var more = Add(edit, new Btn("Màu khác"), 336, 38, 144, 30); more.Click += (o, a) => { if (view.Sel == null) return; using (var d = new ColorDialog { FullOpen = true, Color = Color.FromArgb(view.Sel.Color) }) if (d.ShowDialog(this) == DialogResult.OK) Edit(x => x.Color = d.Color.ToArgb()); };
            size = Add(edit, new Slider("Cỡ chữ", 10, 120, 24, ""), 0, 76, 480, 30); size.Changed += () => { if (!syncing) Edit(x => x.Size = size.Value); };
            font = Add(edit, new Btn("Segoe UI"), 0, 114, 176, 30); bold = Add(edit, new Btn("Đậm"), 184, 114, 84, 30); shadow = Add(edit, new Btn("Đổ bóng"), 276, 114, 96, 30);
            bold.Click += (o, a) => Edit(x => x.Bold = !x.Bold); shadow.Click += (o, a) => Edit(x => x.Shadow = !x.Shadow);
            font.Click += (o, a) => { var m = new ContextMenuStrip(); var have = new HashSet<string>(FontFamily.Families.Select(f => f.Name)); foreach (var n in Fonts.Where(have.Contains)) { var k = n; var it = m.Items.Add(k, null, (q, r) => Edit(x => x.Font = k)); it.Font = new Font(k, I(14), GraphicsUnit.Pixel); } m.Show(font, new Point(0, font.Height)); };
        }
        sealed class Dot : Ctl { public Color C { get; set; } public bool On; public Dot() { Cursor = Cursors.Hand; } protected override void Draw(Graphics g) { var r = new RectangleF(Pal.I(4), Pal.I(4), Width - Pal.I(8), Height - Pal.I(8)); using (var b = new SolidBrush(C)) g.FillEllipse(b, r); if (On || Hot || KeyFocus) using (var p = new Pen(On ? Pal.Pink : Pal.Muted, Pal.I(2))) g.DrawEllipse(p, 1.5f, 1.5f, Width - 4, Height - 4); else if (C.GetBrightness() < .2) using (var p = new Pen(Pal.Muted, 1)) g.DrawEllipse(p, r); } }

        void BuildNumbers()
        {
            Action<string, int, string[]> row = (name, y, k) =>
            {
                var l = new Label(); Lab(l, pNum, 0, y, 60, 50, 14, Pal.Muted); l.Text = name;
                for (int i = 0; i < k.Length; i += 2) { var c = new Chip(k[i], k[i + 1]); Add(pNum, c, 64 + i / 2 * 95, y, 89, 50); c.Click += (o, a) => Flip(c.Kind); chips.Add(c); }
            };
            var h = new Label(); Lab(h, pNum, 0, 0, 440, 24, 13, Pal.Muted); h.Text = "Bấm để hiện hoặc ẩn trên màn hình.";
            row("Giờ", 34, new[] { "time", "Giờ", "date", "Ngày", "thu", "Thứ", "day", "Thứ (Anh)" });
            row("CPU", 98, new[] { "cpu.temp", "Nhiệt độ", "cpu.load", "Tải", "cpu.clock", "Xung", "cpu.power", "Điện" });
            row("GPU 1", 162, new[] { "gpu1.temp", "Nhiệt độ", "gpu1.load", "Tải", "gpu1.clock", "Xung", "gpu1.power", "Điện" });
            row("GPU 2", 226, new[] { "gpu2.temp", "Nhiệt độ", "gpu2.load", "Tải", "gpu2.clock", "Xung", "gpu2.power", "Điện" });
            row("RAM", 290, new[] { "ram.load", "Đang dùng", "ram.used", "Dung lượng" });
            var add = Add(pNum, new Btn("Thêm chữ của mình"), 64, 358, 184, 34); add.Click += (o, a) => { var e = new Element { Kind = "text", Text = "Chữ của mình", Size = 22, Shadow = true }; cur.Items.Add(e); view.Pick(e); ItemsChanged(); text.Focus(); text.SelectAll(); };
            Lab(drvNote, pNum, 0, 420, 440, 44, 13, Pal.Moon); drvNote.TextAlign = ContentAlignment.TopLeft; drvNote.Text = "Máy chưa có driver PawnIO nên chưa đọc được nhiệt độ, xung và điện của CPU. Các số còn lại vẫn chạy.";
            drvBtn = Add(pNum, new Btn("Cài driver"), 0, 470, 120, 32); drvBtn.Click += (o, a) => Try(() => { var f = Path.Combine(Paths.Data, "bin", "PawnIO_setup.exe"); Directory.CreateDirectory(Path.GetDirectoryName(f)); File.WriteAllBytes(f, Bundle.Bytes("lib/PawnIO_setup.exe")); Process.Start(f); Say("Cài xong thì thoát hẳn app rồi mở lại nhé."); });
            bool ok = SensorReader.DriverInstalled; drvNote.Visible = drvBtn.Visible = !ok;
        }

        void BuildSettings()
        {
            Func<string, string, int, bool, Action<bool>, Toggle> tg = (t, n, y, v, f) => { var x = new Toggle(t, n) { On = v }; Add(pSet, x, 0, y, 440, 46); x.Changed += () => f(x.On); return x; };
            auto = tg("Chạy cùng Windows", "Tự bật và nằm ở khay cạnh đồng hồ", 0, false, v => Bg(() => AutoStart.Set(v), ok => { if (!ok) { auto.On = !v; auto.Invalidate(); Say("Windows không cho đổi mục này."); } }));
            Bg(() => AutoStart.Enabled, v => { auto.On = v; auto.Invalidate(); });
            tg("Nhẹ máy khi chơi game", "Hình nền đứng yên, chỉ cập nhật giờ và nhiệt độ", 58, cfg.CalmInGame, v => { cfg.CalmInGame = v; cfg.Save(); });
            var fps = Add(pSet, new Slider("Độ mượt", 5, 30, cfg.MaxFps, " fps"), 0, 118, 440, 34); fps.Changed += () => { cfg.MaxFps = fps.Value; saver.Stop(); saver.Start(); };
            var l = new Label(); Lab(l, pSet, 0, 152, 440, 22, 12, Pal.Muted); l.Text = "24 fps là vừa mượt. Hạ xuống nếu muốn USB nhàn hơn nữa.";
            var h = new Label(); Lab(h, pSet, 0, 200, 440, 26, 15, Pal.Text); h.Font = Pal.F(15, true); h.Text = "Khi màn hình hiện sai";
            tg("Đổi thứ tự màu", "Bật khi màu trên tản khác màu xem trước", 234, cfg.Swap, v => { cfg.Swap = v; cfg.Save(); eng.Refresh(); });
            tg("Gửi hình kiểu chậm mà chắc", "Bật khi hình trên tản bị sọc hoặc lệch", 292, cfg.SafeSend, v => { cfg.SafeSend = v; cfg.Save(); link.Reopen = true; });
            var again = Add(pSet, new Btn("Kết nối lại màn hình"), 0, 356, 176, 34); again.Click += (o, a) => link.Reopen = true;
            var log = Add(pSet, new Btn("Mở nhật ký lỗi"), 186, 356, 140, 34); log.Click += (o, a) => Try(() => Process.Start("notepad.exe", "\"" + Path.Combine(Paths.Data, "log.txt") + "\""));
            var lic = Add(pSet, new Btn("Giấy phép thư viện"), 0, 402, 176, 34); lic.Click += (o, a) => Try(() => { var f = Path.Combine(Paths.Data, "giay-phep.txt"); File.WriteAllBytes(f, Bundle.Bytes("licenses.txt")); Process.Start("notepad.exe", "\"" + f + "\""); });
        }

        // ---------- theme ----------
        void Use(Theme t)
        {
            if (t == null) return; SaveNow(); cur = t; view.Items = t.Items; view.Sel = null; eng.Show(t); cfg.Theme = t.Id; cfg.Save(); grid.Active = showKho && t.Id.StartsWith("kho-") ? t.Id.Substring(4) : t.Id; grid.Invalidate(); Needs(); SyncEdit(); SyncChips();
        }
        void Needs() { sens.Needed = new HashSet<string>(cur.Items.Select(e => e.Kind)); sens.Wake(); }
        void ItemsChanged() { eng.SetItems(cur.Items); Needs(); SyncChips(); view.Invalidate(); Dirty(); }
        bool dirty; void Dirty() { dirty = true; saver.Stop(); saver.Start(); }
        void SaveNow()
        {
            cfg.Save(); if (!dirty || cur == null) return; dirty = false;
            Try(() => { cur.Save(); using (var b = new Bitmap(Engine.W, Engine.H, System.Drawing.Imaging.PixelFormat.Format32bppRgb)) { eng.CopyShown(b); b.Save(cur.Thumb, System.Drawing.Imaging.ImageFormat.Png); } grid.Forget(cur.Thumb); });
        }
        void ShowList(bool k)
        {
            showKho = k; mine.On = !k; kho.On = k; mine.Invalidate(); kho.Invalidate(); var l = new List<Tile>();
            if (!k) { l.Add(new Tile { Add = true, Name = "Thêm ảnh, GIF, video" }); foreach (var id in Theme.All()) { var t = Theme.Load(id); if (t != null) l.Add(new Tile { Id = id, Name = t.Name, Image = t.Thumb }); } }
            else if (Directory.Exists(Paths.Kho)) foreach (var f in Directory.GetFiles(Paths.Kho, "*.png").OrderBy(x => x)) { var n = Path.GetFileNameWithoutExtension(f); l.Add(new Tile { Id = n, Name = n, Image = f }); }
            grid.Active = cur == null ? null : k && cur.Id.StartsWith("kho-") ? cur.Id.Substring(4) : cur.Id; grid.Reset(l, true);
            if (k && l.Count == 0) Say("Chưa có kho hình. App chép ảnh xem trước từ TRCC ở " + Import.TrccData + ".");
        }
        public void RefreshList() { ShowList(showKho); }
        void Choose(Tile t)
        {
            if (t.Add) { using (var d = new OpenFileDialog { Title = "Chọn ảnh, GIF hoặc video", Filter = "Ảnh, GIF, video|*.png;*.jpg;*.jpeg;*.bmp;*.webp;*.gif;*.mp4;*.mov;*.mkv;*.webm;*.avi|Mọi file|*.*" }) if (d.ShowDialog(this) == DialogResult.OK) AddFile(d.FileName); return; }
            if (!showKho) { Use(Theme.Load(t.Id)); return; }
            var ready = Theme.Load("kho-" + t.Id); if (ready != null) { Use(ready); return; }
            Busy(t.Id, "Đang tải");
            Bg(() => Import.FromKho(t.Id, p => { try { BeginInvoke((Action)(() => { grid.BusyText = p < 0 ? "Đang chuyển" : "Đang tải " + p + "%"; grid.Invalidate(); })); } catch { } }), th => { Busy(null, ""); Use(th); }, () => Busy(null, ""));
        }
        void Busy(string id, string s) { grid.Busy = id; grid.BusyText = s; grid.Invalidate(); }
        void AddFile(string f)
        {
            if (grid.Busy != null) return; Busy("", ""); view.Hint = "Đang chuyển " + Path.GetFileName(f) + "…"; view.Invalidate();
            Action end = () => { Busy(null, ""); view.Hint = null; view.Invalidate(); };
            Bg(() => Import.FromFile(f), t => { end(); Use(t); Page(0); ShowList(false); }, end);
        }
        void TileMenu(Tile t, Point p)
        {
            if (showKho) return; var m = new ContextMenuStrip();
            m.Items.Add("Đổi tên", null, (o, a) => { var n = Ask("Tên mới", t.Name); if (string.IsNullOrWhiteSpace(n)) return; var th = t.Id == cur.Id ? cur : Theme.Load(t.Id); if (th == null) return; th.Name = n.Trim(); Try(th.Save); ShowList(false); });
            if (t.Id != "lunea") m.Items.Add("Xóa hình này", null, (o, a) =>
            {
                if (MessageBox.Show(this, "Xóa \"" + t.Name + "\" khỏi app? File gốc của bạn không bị đụng tới.", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                if (t.Id == cur.Id) { dirty = false; Use(Theme.Load("lunea")); }
                Bg(() => { Thread.Sleep(150); Directory.Delete(Path.Combine(Paths.Themes, t.Id), true); return true; }, x => ShowList(false));
            });
            m.Show(grid, p);
        }
        string Ask(string title, string val)
        {
            using (var f = new Form { Text = title, FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false, ClientSize = new Size(I(320), I(96)), StartPosition = FormStartPosition.CenterParent, BackColor = Pal.Bg, AutoScaleMode = AutoScaleMode.None })
            {
                var t = Add(f, new TextBox { Text = val, Font = Pal.F(14), BackColor = Pal.Raise, ForeColor = Pal.Text, BorderStyle = BorderStyle.FixedSingle, MaxLength = 60 }, 16, 14, 288, 28); var b = Add(f, new Btn("Lưu") { Primary = true }, 224, 54, 80, 30);
                b.Click += (o, a) => f.DialogResult = DialogResult.OK; t.KeyDown += (o, a) => { if (a.KeyCode == Keys.Enter) { a.SuppressKeyPress = true; f.DialogResult = DialogResult.OK; } }; return f.ShowDialog(this) == DialogResult.OK ? t.Text : null;
            }
        }

        // ---------- chữ ----------
        static string NameOf(string k)
        {
            string d = k.StartsWith("cpu") ? "CPU" : k.StartsWith("gpu1") ? "GPU 1" : k.StartsWith("gpu2") ? "GPU 2" : "RAM";
            if (k == "text") return "Chữ"; if (k == "time") return "Giờ"; if (k == "date") return "Ngày"; if (k == "day" || k == "thu") return "Thứ"; if (k == "ram.used") return "RAM đang dùng";
            return (k.EndsWith("temp") ? "Nhiệt độ " : k.EndsWith("load") ? "Tải " : k.EndsWith("clock") ? "Xung " : "Điện ") + d;
        }
        void Flip(string k)
        {
            if (cur == null) return; var old = cur.Items.FirstOrDefault(e => e.Kind == k);
            if (old != null) { cur.Items.RemoveAll(e => e.Kind == k); view.Pick(null); }
            else
            {
                var e = new Element { Kind = k, Size = k == "time" ? 48 : 22, Shadow = true }; if (k.StartsWith("cpu")) e.Text = "CPU "; else if (k.StartsWith("gpu2")) e.Text = "GPU2 "; else if (k.StartsWith("gpu1")) e.Text = sens.Latest.Gpus.Count > 1 ? "GPU1 " : "GPU "; else if (k.StartsWith("ram")) e.Text = "RAM ";
                for (int i = 0; i < 9; i++) { e.Y = 120 + (i % 2 == 0 ? 1 : -1) * ((i + 1) / 2) * 26; if (!cur.Items.Any(x => Math.Abs(x.Y - e.Y) < 22 && Math.Abs(x.X - 160) < 90)) break; }
                cur.Items.Add(e); view.Pick(e);
            }
            ItemsChanged();
        }
        void Edit(Action<Element> f) { if (syncing || view.Sel == null) return; f(view.Sel); eng.SetItems(cur.Items); view.Invalidate(); SyncEdit(); Dirty(); }
        void SyncEdit()
        {
            var e = view.Sel; edit.Visible = e != null; editHint.Visible = e == null; if (e == null) return; syncing = true;
            editName.Text = e.Kind == "text" ? "Nội dung chữ" : NameOf(e.Kind) + ", chữ đứng trước:"; if (text.Text != e.Text) text.Text = e.Text; size.Set((int)Math.Round(e.Size), false); size.Invalidate();
            foreach (Dot d in sw) { d.On = (d.C.ToArgb() | unchecked((int)0xFF000000)) == e.Color; d.Invalidate(); }
            bold.On = e.Bold; shadow.On = e.Shadow; bold.Invalidate(); shadow.Invalidate(); font.Text = e.Font.Length > 0 ? e.Font : "Segoe UI"; syncing = false;
        }
        void SyncChips()
        {
            var s = sens.Latest; var now = DateTime.Now;
            foreach (var c in chips) { bool on = cur != null && cur.Items.Any(e => e.Kind == c.Kind); var v = Engine.TextOf(new Element { Kind = c.Kind }, s, now); if (c.Kind.EndsWith("clock") && v.EndsWith(" MHz")) { double d; v = double.TryParse(v.Replace(" MHz", ""), out d) ? (d / 1000).ToString("0.0") + " GHz" : "--"; } if (on != c.On || v != c.Value) { c.On = on; c.Value = v; c.Invalidate(); } }
        }

        // ---------- nhịp chung ----------
        void Tick()
        {
            var st = link.State; bool trcc = st == LinkState.TrccBusy;
            if (killTrcc.Visible != trcc) { killTrcc.Visible = trcc; flip.Visible = !trcc; }
            if (Visible || test) { var s = trcc ? "TRCC đang giữ màn hình nên app chưa gửi được" : st == LinkState.Running ? (eng.Calm ? "Đang chạy, chế độ chơi game" : "Màn hình đang chạy, " + link.Fps + " fps") : link.Message; if (status.Text != s) { status.Text = s; status.ForeColor = st == LinkState.Running ? Pal.Muted : Pal.Moon; } }
            bool calm = !test && cfg.CalmInGame && InGame(); if (calm != eng.Calm) { eng.Calm = calm; sens.Calm = calm; eng.Refresh(); }
        }
        // Game phủ kín một màn hình. Trình duyệt xem phim toàn màn cũng được tính, chỉ làm hình nền đứng yên nên không sao.
        static bool InGame()
        {
            int q; if (SHQueryUserNotificationState(out q) == 0 && q == 3) return true;
            var h = GetForegroundWindow(); RECT r; if (h == IntPtr.Zero || !GetWindowRect(h, out r)) return false;
            var b = Screen.FromHandle(h).Bounds; if (r.L > b.Left || r.T > b.Top || r.R < b.Right || r.B < b.Bottom) return false;
            var c = new System.Text.StringBuilder(64); GetClassName(h, c, 64); var n = c.ToString();
            return n != "Progman" && n != "WorkerW" && n != "Shell_TrayWnd" && !n.StartsWith("Windows.UI.Core") && !(r.L < b.Left && r.T < b.Top);   // cửa sổ phóng to thường thò ra ngoài mép
        }
        void Say(string s) { MessageBox.Show(this, s, Text, MessageBoxButtons.OK, MessageBoxIcon.Information); }
        void Try(Action a) { try { a(); } catch (Exception e) { Paths.Log("ui: " + e); } }
        void Bg<T>(Func<T> f, Action<T> done, Action fail = null)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                T r = default(T); Exception ex = null; try { r = f(); } catch (Exception e) { ex = e; Paths.Log("nền: " + e); }
                for (int i = 0; i < 50 && !IsHandleCreated; i++) Thread.Sleep(100);
                try { BeginInvoke((Action)(() => { if (ex == null) done(r); else { if (fail != null) fail(); if (Visible) Say(ex.Message); } })); } catch { }
            });
        }
        void ShowMain() { Show(); WindowState = FormWindowState.Normal; Activate(); Page(pNum.Visible ? 1 : pSet.Visible ? 2 : 0); view.FrameReady(); Try(Tick); }
        protected override void SetVisibleCore(bool v) { if (startHidden) { startHidden = false; if (!IsHandleCreated) CreateHandle(); v = false; } base.SetVisibleCore(v); }
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e); if (test) return;
            Try(() => { int on = 1; if (DwmSetWindowAttribute(Handle, 20, ref on, 4) != 0) DwmSetWindowAttribute(Handle, 19, ref on, 4); });
            Try(() => { ChangeWindowMessageFilterEx(Handle, ShowMsg, 1, IntPtr.Zero); Drop.Accept(Handle); });
        }
        protected override void WndProc(ref Message m) { if (ShowMsg != 0 && m.Msg == (int)ShowMsg) ShowMain(); if (m.Msg == 0x233) { var f = Drop.File(m.WParam); if (f != null) AddFile(f); return; } base.WndProc(ref m); }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!quitting && !test && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; SaveNow(); Hide(); sens.ShowAll = false; if (!cfg.FirstRunDone) { cfg.FirstRunDone = true; cfg.Save(); tray.ShowBalloonTip(4000, Text, "App vẫn chạy ở khay cạnh đồng hồ. Chuột phải để thoát hẳn.", ToolTipIcon.None); } return; }
            Try(SaveNow); tray.Visible = false; base.OnFormClosing(e);
        }
        static Icon MakeIcon()
        {
            using (var b = new Bitmap(32, 32)) using (var g = Graphics.FromImage(b))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; Pal.Fill(g, new RectangleF(1, 4, 30, 24), 6, Pal.Raise); Pal.Stroke(g, new RectangleF(1.5f, 4.5f, 29, 23), 6, Pal.Pink, 2);
                using (var m = new SolidBrush(Pal.Moon)) g.FillEllipse(m, 9, 8, 15, 15); using (var m = new SolidBrush(Pal.Raise)) g.FillEllipse(m, 14, 6, 14, 14);
                return Icon.FromHandle(b.GetHicon());
            }
        }
    }

    // App chạy quyền quản trị nên phải nhận file kéo thả kiểu cũ, kiểu OLE bị Windows chặn.
    static class Drop
    {
        [DllImport("shell32")] static extern void DragAcceptFiles(IntPtr h, bool on);
        [DllImport("shell32", CharSet = CharSet.Unicode)] static extern uint DragQueryFile(IntPtr d, uint i, System.Text.StringBuilder s, uint n);
        [DllImport("shell32")] static extern void DragFinish(IntPtr d);
        [DllImport("user32")] static extern bool ChangeWindowMessageFilterEx(IntPtr h, uint m, uint a, IntPtr s);
        public static void Accept(IntPtr h) { foreach (uint m in new uint[] { 0x233, 0x4A, 0x49 }) ChangeWindowMessageFilterEx(h, m, 1, IntPtr.Zero); DragAcceptFiles(h, true); }
        public static string File(IntPtr d) { var s = new System.Text.StringBuilder(1024); uint n = DragQueryFile(d, 0, s, 1024); DragFinish(d); return n > 0 ? s.ToString() : null; }
    }

    static class Program
    {
        [DllImport("user32")] static extern bool SetProcessDPIAware();
        [STAThread] static int Main(string[] a) { Bundle.Hook(); return Real(a); }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static int Real(string[] a)
        {
#if TEST
            return Tests.Run(a);
#else
            try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Paths.Log("sập: " + e.ExceptionObject); Application.ThreadException += (s, e) => Paths.Log("ui: " + e.Exception);
            MainForm.ShowMsg = MainForm.RegisterWindowMessage("ThermalrightLunea.Show");
            bool first;
            using (var mx = new Mutex(true, "Global\\ThermalrightLunea", out first))
            {
                if (!first) { MainForm.PostMessage(new IntPtr(0xFFFF), MainForm.ShowMsg, IntPtr.Zero, IntPtr.Zero); return 0; }
                OldName.Move(); Paths.Log("mở app");
                Import.BuiltIn(); var cfg = Settings.Load();
                using (var sens = new SensorReader()) using (var link = new Link((out string why) => HidLcd.Open(cfg.SafeSend, out why))) using (var eng = new Engine(link, sens, cfg))
                {
                    sens.Start(); link.Start(); eng.Start(); var f = new MainForm(cfg, eng, link, sens, a.Contains("--tray"), false);
                    new Thread(() => { try { Import.CopyKho(); Import.FromTrccFolder(); Import.Ffmpeg(); } catch (Exception e) { Paths.Log("chép từ TRCC: " + e); } for (int i = 0; i < 50 && !f.IsHandleCreated; i++) Thread.Sleep(100); try { f.BeginInvoke((Action)f.RefreshList); } catch { } }) { IsBackground = true, Priority = ThreadPriority.BelowNormal }.Start();
                    Application.Run(f);
                }
                mx.ReleaseMutex();
            }
            return 0;
#endif
        }
    }
}
