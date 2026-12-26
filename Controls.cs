using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace ManHinhTan
{
    static class Pal
    {
        // Tông đỏ: nền đỏ sẫm, điểm nhấn đỏ tươi (Pink), vàng ấm cho cảnh báo (Moon).
        public static readonly Color Bg = C(0x1C1013), Panel = C(0x28171B), Raise = C(0x3A2127), Hover = C(0x4D2A32), Line = C(0x5E3640), Text = C(0xFFF1F0), Muted = C(0xCBA7AA), Pink = C(0xFF5A5F), Moon = C(0xFFC98A), Ink = C(0x2A0A0E);
        static Color C(int v) { return Color.FromArgb(255, v >> 16, v >> 8 & 255, v & 255); }
        public static float S = 1;
        public static int I(double v) { return (int)Math.Round(v * S); }
        static readonly Dictionary<int, Font> fonts = new Dictionary<int, Font>();
        public static Font F(int px, bool bold = false) { int k = px * 2 + (bold ? 1 : 0); Font f; if (!fonts.TryGetValue(k, out f)) fonts[k] = f = Make(bold ? "Segoe UI Semibold" : "Segoe UI", px * S); return f; }
        static Font Make(string n, float px) { try { return new Font(n, px, GraphicsUnit.Pixel); } catch { return new Font(FontFamily.GenericSansSerif, px, GraphicsUnit.Pixel); } }
        public static GraphicsPath Round(RectangleF r, float d)
        {
            var p = new GraphicsPath(); d = Math.Min(d * 2, Math.Min(r.Width, r.Height));
            if (d < 1) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90); p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure(); return p;
        }
        public static void Fill(Graphics g, RectangleF r, float rad, Color c) { using (var p = Round(r, rad)) using (var b = new SolidBrush(c)) g.FillPath(b, p); }
        public static void Stroke(Graphics g, RectangleF r, float rad, Color c, float w) { using (var p = Round(r, rad)) using (var b = new Pen(c, w)) g.DrawPath(b, p); }
        public static void Str(Graphics g, string s, Font f, Color c, Rectangle r, TextFormatFlags fl) { if ((fl & (TextFormatFlags.HorizontalCenter | TextFormatFlags.Right)) == 0) { r.X += I(2); r.Width -= I(2); } TextRenderer.DrawText(g, s, f, r, c, fl | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis); }
        public const TextFormatFlags Left = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine, Center = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine, Right = TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
    }

    abstract class Ctl : Control
    {
        protected bool Hot, Down;
        protected Ctl() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true); BackColor = Pal.Bg; ForeColor = Pal.Text; }
        protected override void OnMouseEnter(EventArgs e) { Hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { Hot = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { Down = true; Focus(); Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { Down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }
        protected override void OnPaint(PaintEventArgs e) { e.Graphics.SmoothingMode = SmoothingMode.AntiAlias; Draw(e.Graphics); }
        protected abstract void Draw(Graphics g);
        protected bool KeyFocus { get { return Focused && ShowFocusCues; } }
        protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || k == Keys.Up || k == Keys.Down || base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { e.Handled = true; OnClick(EventArgs.Empty); } base.OnKeyDown(e); }
    }

    sealed class Btn : Ctl
    {
        public bool Primary, On, Tab;
        public Btn(string t) { Text = t; Cursor = Cursors.Hand; }
        protected override void Draw(Graphics g)
        {
            var r = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1); bool strong = Primary || On; float rad = Pal.I(8);
            if (Tab)
            {
                Pal.Str(g, Text, Pal.F(16, true), On ? Pal.Text : Hot ? Pal.Pink : Pal.Muted, ClientRectangle, Pal.Left);
                if (On) Pal.Fill(g, new RectangleF(Pal.I(2), Height - Pal.I(3), TextRenderer.MeasureText(Text, Pal.F(16, true), Size.Empty, TextFormatFlags.NoPadding).Width, Pal.I(3)), Pal.I(1), Pal.Pink);
            }
            else
            {
                Pal.Fill(g, r, rad, !Enabled ? Pal.Panel : strong ? (Hot ? ControlPaint.Light(Pal.Pink, .4f) : Pal.Pink) : Hot ? Pal.Hover : Pal.Raise);
                Pal.Str(g, Text, Pal.F(13, strong), !Enabled ? Pal.Muted : strong ? Pal.Ink : Pal.Text, ClientRectangle, Pal.Center);
            }
            if (KeyFocus) Pal.Stroke(g, r, rad, Pal.Moon, Pal.I(2));
        }
        public int Fit() { return TextRenderer.MeasureText(Text, Pal.F(13, true), Size.Empty, TextFormatFlags.NoPadding).Width + Pal.I(28); }
    }

    sealed class Toggle : Ctl
    {
        public bool On; public string Note = ""; public event Action Changed;
        public Toggle(string t, string note) { Text = t; Note = note; Cursor = Cursors.Hand; }
        protected override void OnClick(EventArgs e) { On = !On; Invalidate(); var c = Changed; if (c != null) c(); base.OnClick(e); }
        protected override void Draw(Graphics g)
        {
            int w = Pal.I(42), h = Pal.I(24); var r = new RectangleF(Width - w - 1, (Height - h) / 2, w, h);
            Pal.Fill(g, r, h / 2f, On ? Pal.Pink : Pal.Raise); float k = h - Pal.I(6);
            using (var b = new SolidBrush(On ? Pal.Ink : Pal.Muted)) g.FillEllipse(b, On ? r.Right - k - Pal.I(3) : r.X + Pal.I(3), r.Y + Pal.I(3), k, k);
            int tw = Width - w - Pal.I(16);
            if (Note.Length == 0) Pal.Str(g, Text, Pal.F(14), Pal.Text, new Rectangle(0, 0, tw, Height), Pal.Left);
            else { Pal.Str(g, Text, Pal.F(14), Pal.Text, new Rectangle(0, 0, tw, Height / 2), TextFormatFlags.Left | TextFormatFlags.Bottom | TextFormatFlags.SingleLine); Pal.Str(g, Note, Pal.F(12), Pal.Muted, new Rectangle(0, Height / 2 + Pal.I(1), tw, Height / 2), TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.SingleLine); }
            if (KeyFocus) Pal.Stroke(g, RectangleF.Inflate(r, 1, 1), h / 2f, Pal.Moon, Pal.I(2));
        }
    }

    sealed class Slider : Ctl
    {
        public int Min, Max, Value; public string Unit = ""; public event Action Changed;
        public Slider(string t, int min, int max, int v, string unit) { Text = t; Min = min; Max = max; Value = v; Unit = unit; Cursor = Cursors.Hand; }
        int L { get { return Pal.I(76); } } int R { get { return Width - Pal.I(56); } }
        public void Set(int v, bool fire = true) { v = Math.Max(Min, Math.Min(Max, v)); if (v == Value) return; Value = v; Invalidate(); var c = Changed; if (fire && c != null) c(); }
        void At(int x) { Set(Min + (int)Math.Round((Max - Min) * (double)(x - L) / Math.Max(1, R - L))); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) At(e.X); }
        protected override void OnMouseMove(MouseEventArgs e) { if (Down) At(e.X); base.OnMouseMove(e); }
        protected override void OnMouseWheel(MouseEventArgs e) { Set(Value + Math.Sign(e.Delta)); base.OnMouseWheel(e); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Down) Set(Value - 1); else if (e.KeyCode == Keys.Right || e.KeyCode == Keys.Up) Set(Value + 1); base.OnKeyDown(e); }
        protected override void Draw(Graphics g)
        {
            Pal.Str(g, Text, Pal.F(13), Pal.Muted, new Rectangle(0, 0, L - Pal.I(8), Height), Pal.Left);
            Pal.Str(g, Value + Unit, Pal.F(13), Pal.Text, new Rectangle(R + Pal.I(10), 0, Width - R - Pal.I(10), Height), Pal.Right);
            float x = L + (R - L) * (float)(Value - Min) / (Max - Min), y = Height / 2f, h = Pal.I(6), k = Pal.I(18);
            Pal.Fill(g, new RectangleF(L, y - h / 2, R - L, h), h / 2, Pal.Raise);
            if (x - L > 1) Pal.Fill(g, new RectangleF(L, y - h / 2, x - L, h), h / 2, Pal.Pink);
            using (var b = new SolidBrush(Pal.Text)) g.FillEllipse(b, x - k / 2, y - k / 2, k, k);
            if (KeyFocus) using (var p = new Pen(Pal.Moon, Pal.I(2))) g.DrawEllipse(p, x - k / 2, y - k / 2, k, k);
        }
    }

    // Nút bật tắt một thông số, hiện luôn số đang đo.
    sealed class Chip : Ctl
    {
        public readonly string Kind; public string Value = ""; public bool On;
        public Chip(string kind, string t) { Kind = kind; Text = t; Cursor = Cursors.Hand; }
        protected override void Draw(Graphics g)
        {
            Pal.Fill(g, new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), Pal.I(8), On ? Pal.Pink : Hot ? Pal.Hover : Pal.Raise);
            Pal.Str(g, Value, Pal.F(15, true), On ? Pal.Ink : Pal.Text, new Rectangle(Pal.I(4), Pal.I(5), Width - Pal.I(8), Pal.I(22)), Pal.Center);
            Pal.Str(g, Text, Pal.F(12), On ? Pal.Ink : Pal.Muted, new Rectangle(Pal.I(4), Pal.I(27), Width - Pal.I(8), Pal.I(18)), Pal.Center);
            if (KeyFocus) Pal.Stroke(g, new RectangleF(1, 1, Width - 3, Height - 3), Pal.I(8), Pal.Moon, Pal.I(2));
        }
    }

    // Khung xem trước đúng bằng những gì màn LCD đang hiện; kéo chữ thẳng trên này.
    sealed class Preview : Ctl
    {
        readonly Bitmap img = new Bitmap(Engine.W, Engine.H, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        public Engine Eng; public Func<Element, string> TextOf; public List<Element> Items = new List<Element>(); public Element Sel;
        public event Action Selected, Moved, Dropped; public string Hint;
        float ox, oy; bool drag, moved, over; int queued;
        public event Action<string> FileDropped;
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); try { Drop.Accept(Handle); } catch { } }
        protected override void WndProc(ref Message m) { if (m.Msg == 0x233) { var f = Drop.File(m.WParam); if (f != null && FileDropped != null) FileDropped(f); return; } base.WndProc(ref m); }
        float K { get { return (float)Width / Engine.W; } }
        public void FrameReady()
        {
            if (!IsHandleCreated || !Visible) return;
            if (Interlocked.Exchange(ref queued, 1) == 1) return;       // giao diện vẽ không kịp thì bỏ bớt, không dồn việc
            try { BeginInvoke((Action)(() => { queued = 0; Eng.CopyShown(img); Invalidate(); })); } catch { queued = 0; }
        }
        RectangleF Box(Graphics g, Element e) { var m = Engine.Measure(g, e, TextOf(e)); return new RectangleF(e.X - m.Width / 2 - 2, e.Y - m.Height / 2 - 1, m.Width + 4, m.Height + 2); }
        Element Hit(Point p)
        {
            using (var g = CreateGraphics()) for (int i = Items.Count - 1; i >= 0; i--) { var b = Box(g, Items[i]); if (b.Contains(p.X / K, p.Y / K)) return Items[i]; }
            return null;
        }
        public void Pick(Element e) { Sel = e; Invalidate(); var s = Selected; if (s != null) s(); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e); if (e.Button != MouseButtons.Left) return;
            var h = Hit(e.Location); if (h != Sel) Pick(h);
            if (h != null) { drag = true; moved = false; ox = e.X / K - h.X; oy = e.Y / K - h.Y; }
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (drag && Sel != null)
            {
                float x = Snap(e.X / K - ox, 160), y = Snap(e.Y / K - oy, 120); x = Math.Max(0, Math.Min(319, x)); y = Math.Max(0, Math.Min(239, y));
                if (x != Sel.X || y != Sel.Y) { Sel.X = x; Sel.Y = y; moved = true; Invalidate(); var m = Moved; if (m != null) m(); }
            }
            else { over = Hit(e.Location) != null; Cursor = over ? Cursors.SizeAll : Cursors.Default; }
        }
        static float Snap(float v, float mid) { v = (float)Math.Round(v); return Math.Abs(v - mid) <= 4 ? mid : v; }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (drag) { drag = false; Invalidate(); var d = Dropped; if (d != null && moved) d(); } }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (Sel != null)
            {
                float dx = e.KeyCode == Keys.Left ? -1 : e.KeyCode == Keys.Right ? 1 : 0, dy = e.KeyCode == Keys.Up ? -1 : e.KeyCode == Keys.Down ? 1 : 0;
                if (dx != 0 || dy != 0) { Sel.X = Math.Max(0, Math.Min(319, Sel.X + dx)); Sel.Y = Math.Max(0, Math.Min(239, Sel.Y + dy)); Invalidate(); if (Moved != null) Moved(); if (Dropped != null) Dropped(); e.Handled = true; }
            }
            base.OnKeyDown(e);
        }
        protected override void Draw(Graphics g)
        {
            using (var p = Pal.Round(new RectangleF(0, 0, Width, Height), Pal.I(12))) using (var b = new TextureBrush(img, WrapMode.Clamp))
            {
                g.InterpolationMode = InterpolationMode.Bilinear; b.ScaleTransform((float)Width / Engine.W, (float)Height / Engine.H); g.FillPath(b, p);
            }
            if (Sel != null && Items.Contains(Sel))
            {
                var r = Box(g, Sel); r = new RectangleF(r.X * K, r.Y * K, r.Width * K, r.Height * K); Pal.Stroke(g, r, Pal.I(4), Pal.Moon, Pal.I(2));
                if (drag) using (var pen = new Pen(Color.FromArgb(180, Pal.Moon), 1)) { if (Sel.X == 160) g.DrawLine(pen, Width / 2, 0, Width / 2, Height); if (Sel.Y == 120) g.DrawLine(pen, 0, Height / 2, Width, Height / 2); }
            }
            if (Hint != null) { var r = new Rectangle(0, Height - Pal.I(44), Width, Pal.I(44)); Pal.Fill(g, new RectangleF(Pal.I(12), Height - Pal.I(46), Width - Pal.I(24), Pal.I(34)), Pal.I(8), Color.FromArgb(225, Pal.Ink)); Pal.Str(g, Hint, Pal.F(13), Pal.Text, new Rectangle(Pal.I(20), Height - Pal.I(46), Width - Pal.I(40), Pal.I(34)), Pal.Center); }
        }
    }

    sealed class Tile { public string Id, Name, Image; public bool Add; }

    // Lưới hình: chỉ vẽ phần đang thấy, ảnh nạp ở luồng nền nên cuộn không khựng.
    sealed class Grid : Ctl
    {
        public List<Tile> Tiles = new List<Tile>(); public string Active, Busy, BusyText = ""; public event Action<Tile> Chosen; public event Action<Tile, Point> Menu;
        readonly Dictionary<string, Bitmap> cache = new Dictionary<string, Bitmap>(); readonly Queue<string> todo = new Queue<string>(); readonly HashSet<string> asked = new HashSet<string>();
        readonly System.Windows.Forms.Timer glide = new System.Windows.Forms.Timer { Interval = 15 }; readonly AutoResetEvent work = new AutoResetEvent(false);
        double pos, target; int hot = -1; bool bar; const int Cols = 3;
        public Grid()
        {
            Cursor = Cursors.Hand; glide.Tick += (s, e) => { double d = target - pos; if (Math.Abs(d) < 1) { pos = target; glide.Stop(); } else pos += d * 0.35; HotAt(PointToClient(MousePosition)); Invalidate(); };
            new Thread(Loader) { IsBackground = true, Name = "ảnh nhỏ", Priority = ThreadPriority.BelowNormal }.Start();
        }
        int Gap { get { return Pal.I(12); } } int CW { get { return (Width - Pal.I(14) - Gap * (Cols - 1)) / Cols; } } int PH { get { return CW * 3 / 4; } } int CH { get { return PH + Pal.I(26); } }
        int Total { get { return (Tiles.Count + Cols - 1) / Cols * (CH + Gap); } } double MaxPos { get { return Math.Max(0, Total - Height); } }
        Rectangle Cell(int i) { return new Rectangle(i % Cols * (CW + Gap), i / Cols * (CH + Gap) - (int)pos, CW, CH); }
        public void Reset(List<Tile> t, bool top) { Tiles = t; if (top) pos = target = 0; pos = target = Math.Min(target, MaxPos); hot = -1; Invalidate(); }
        public void Forget(string img) { lock (todo) { cache.Remove(img); asked.Remove(img); } Invalidate(); }
        void Loader()
        {
            while (true)
            {
                string f = null; lock (todo) if (todo.Count > 0) f = todo.Dequeue();
                if (f == null) { work.WaitOne(); continue; }
                Bitmap b = null;
                try { using (var s = new Bitmap(new MemoryStream(File.ReadAllBytes(f)))) { b = new Bitmap(CW, PH, System.Drawing.Imaging.PixelFormat.Format32bppPArgb); using (var g = Graphics.FromImage(b)) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality; g.DrawImage(s, new Rectangle(0, 0, CW, PH)); } } } catch { }
                lock (todo) if (b != null) cache[f] = b;
                try { if (IsHandleCreated) BeginInvoke((Action)Invalidate); } catch { }
            }
        }
        void HotAt(Point p) { int h = -1; for (int i = 0; i < Tiles.Count; i++) if (Cell(i).Contains(p)) { h = i; break; } hot = ClientRectangle.Contains(p) ? h : -1; }
        protected override void OnMouseWheel(MouseEventArgs e) { target = Math.Max(0, Math.Min(MaxPos, target - e.Delta / 120.0 * (CH + Gap) * 0.8)); glide.Start(); base.OnMouseWheel(e); }
        protected override void OnMouseMove(MouseEventArgs e) { if (bar) { target = pos = Math.Max(0, Math.Min(MaxPos, (double)e.Y / Height * Total - Height / 2.0)); Invalidate(); } else { int o = hot; HotAt(e.Location); if (o != hot) Invalidate(); } base.OnMouseMove(e); }
        protected override void OnMouseLeave(EventArgs e) { hot = -1; base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.X > Width - Pal.I(12) && MaxPos > 0) { bar = true; OnMouseMove(e); } }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e); if (bar) { bar = false; return; }
            HotAt(e.Location); if (hot < 0) return; var t = Tiles[hot];
            if (e.Button == MouseButtons.Left && Busy == null) { if (Chosen != null) Chosen(t); } else if (e.Button == MouseButtons.Right && !t.Add && Menu != null) Menu(t, e.Location);
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            int d = e.KeyCode == Keys.Left ? -1 : e.KeyCode == Keys.Right ? 1 : e.KeyCode == Keys.Up ? -Cols : e.KeyCode == Keys.Down ? Cols : 0;
            if (d != 0 && Tiles.Count > 0) { hot = Math.Max(0, Math.Min(Tiles.Count - 1, hot + d)); var c = Cell(hot); if (c.Top < 0) target = pos + c.Top; if (c.Bottom > Height) target = pos + c.Bottom - Height; pos = target; Invalidate(); }
            else if (e.KeyCode == Keys.Enter && hot >= 0 && Busy == null && Chosen != null) { Chosen(Tiles[hot]); e.Handled = true; return; }
            else base.OnKeyDown(e);
        }
        protected override void Draw(Graphics g)
        {
            bool ask = false;
            for (int i = 0; i < Tiles.Count; i++)
            {
                var r = Cell(i); if (r.Bottom < 0) continue; if (r.Top > Height) break;
                var t = Tiles[i]; var p = new RectangleF(r.X + 1, r.Y + 1, r.Width - 2, PH - 2); bool act = t.Id != null && t.Id == Active; Bitmap b = null;
                if (t.Add) { Pal.Fill(g, p, Pal.I(8), hot == i ? Pal.Hover : Pal.Panel); Pal.Stroke(g, p, Pal.I(8), Pal.Pink, Pal.I(1.5)); float cx = p.X + p.Width / 2, cy = p.Y + p.Height / 2, k = Pal.I(12); using (var pen = new Pen(Pal.Pink, Pal.I(3)) { StartCap = LineCap.Round, EndCap = LineCap.Round }) { g.DrawLine(pen, cx - k, cy, cx + k, cy); g.DrawLine(pen, cx, cy - k, cx, cy + k); } }
                else
                {
                    lock (todo) { cache.TryGetValue(t.Image, out b); if (b == null && asked.Add(t.Image)) { todo.Enqueue(t.Image); ask = true; } }
                    if (b == null) Pal.Fill(g, p, Pal.I(8), Pal.Panel);
                    else using (var path = Pal.Round(p, Pal.I(8))) using (var tb = new TextureBrush(b, WrapMode.Clamp)) { tb.TranslateTransform(r.X, r.Y); g.FillPath(tb, path); }
                    if (Busy == t.Id) { Pal.Fill(g, p, Pal.I(8), Color.FromArgb(190, Pal.Ink)); Pal.Str(g, BusyText, Pal.F(13, true), Pal.Text, Rectangle.Round(p), Pal.Center); }
                    if (act) Pal.Stroke(g, p, Pal.I(8), Pal.Pink, Pal.I(3)); else if (hot == i) Pal.Stroke(g, p, Pal.I(8), Pal.Muted, Pal.I(2));
                }
                Pal.Str(g, t.Name, Pal.F(12, act), act ? Pal.Pink : Pal.Muted, new Rectangle(r.X, r.Y + PH, r.Width, Pal.I(22)), Pal.Left);
            }
            if (ask) work.Set();
            if (MaxPos > 0) { float h = Math.Max(Pal.I(40), (float)Height * Height / Total), y = (float)(pos / MaxPos * (Height - h)); Pal.Fill(g, new RectangleF(Width - Pal.I(6), y, Pal.I(6), h), Pal.I(3), bar ? Pal.Muted : Pal.Line); }
        }
    }
}
