// The DeskFlip window, first-run setup and on-screen label. All drawn here, no designer files.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace DeskFlip
{
    static class Theme
    {
        // Nearly black, three steps of surface, and no colour that doesn't mean a PC.
        public static readonly Color Back = Color.FromArgb(16, 17, 19), Side = Color.FromArgb(21, 22, 25), Panel = Color.FromArgb(25, 27, 31), Raised = Color.FromArgb(38, 40, 46), Line = Color.FromArgb(44, 47, 53);
        public static readonly Color Text = Color.FromArgb(244, 245, 247), Muted = Color.FromArgb(152, 157, 168), Faint = Color.FromArgb(104, 109, 120), Warn = Color.FromArgb(242, 184, 96), Danger = Color.FromArgb(226, 82, 82);
        // One colour per PC, the same everywhere in the app.
        static readonly Color[] pcs = { Color.FromArgb(104, 164, 255), Color.FromArgb(244, 164, 92), Color.FromArgb(178, 148, 248), Color.FromArgb(86, 202, 174), Color.FromArgb(242, 128, 158) };
        public static readonly bool Eleven = Environment.OSVersion.Version.Build >= 22000;
        public static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
        static List<string> known = new List<string>();
        public static void Know(IEnumerable<string> names)
        {
            List<string> l = new List<string>();
            foreach (string n in names) if (!l.Exists(delegate(string x) { return Theme.Same(x, n); })) l.Add(n);
            l.Sort(StringComparer.OrdinalIgnoreCase); known = l;
        }
        public static Color Pc(string name)
        {
            int i = known.FindIndex(delegate(string x) { return Theme.Same(x, name); });
            return i < 0 ? Muted : pcs[i % pcs.Length];
        }
        public static Color Mix(Color a, Color b, double t) { return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t)); }
        static readonly Dictionary<string, string> faces = new Dictionary<string, string>();
        // The first of these fonts this PC has.
        static string Face(params string[] want)
        {
            lock (faces)
            {
                string got; if (faces.TryGetValue(want[0], out got)) return got;
                foreach (string f in want) try { using (FontFamily x = new FontFamily(f)) if (Same(x.Name, f)) { faces[want[0]] = f; return f; } } catch { }
                return faces[want[0]] = SystemFonts.MessageBoxFont.FontFamily.Name;
            }
        }
        public static Font Font(float px, bool bold, bool big)
        {
            string f = big ? Face("Segoe UI Variable Display Semib", "Segoe UI Semibold", "Segoe UI") : bold ? Face("Segoe UI Variable Text Semibold", "Segoe UI Variable Text Semib", "Segoe UI Semibold", "Segoe UI") : Face("Segoe UI Variable Text", "Segoe UI");
            return new Font(f, px, GraphicsUnit.Pixel);
        }
        public static GraphicsPath Round(RectangleF r, float rad)
        {
            GraphicsPath g = new GraphicsPath(); float d = Math.Max(1, Math.Min(rad * 2, Math.Min(r.Width, r.Height)));
            g.AddArc(r.X, r.Y, d, d, 180, 90); g.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            g.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); g.AddArc(r.X, r.Bottom - d, d, d, 90, 90); g.CloseFigure();
            return g;
        }
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int n);
        static int Rgb(Color c) { return c.R | c.G << 8 | c.B << 16; }
        // A title bar that's part of the window rather than a strip across it.
        public static void DarkFrame(IntPtr h, Color? bar = null) { try { int on = 1, c = Rgb(bar ?? Back), l = Rgb(Line); DwmSetWindowAttribute(h, 20, ref on, 4); if (bar != null) { DwmSetWindowAttribute(h, 35, ref c, 4); DwmSetWindowAttribute(h, 34, ref l, 4); } } catch { } }
        // Smooth corners and a shadow from Windows itself where it can, cut out by hand where it can't.
        public static void Float(Form f, float rad)
        {
            if (Eleven) try { int round = 2, l = Rgb(Line); if (DwmSetWindowAttribute(f.Handle, 33, ref round, 4) == 0) { DwmSetWindowAttribute(f.Handle, 34, ref l, 4); return; } } catch { }
            using (GraphicsPath g = Round(new RectangleF(0, 0, f.Width, f.Height), rad)) f.Region = new Region(g);
        }
        // People who've turned animations off in Windows get none here.
        [DllImport("user32.dll")] static extern bool SystemParametersInfo(int a, int b, out bool v, int c);
        static bool? moves; public static bool Moves { get { if (moves == null) { bool v; moves = !SystemParametersInfo(0x1042, 0, out v, 0) || v; } return moves.Value; } }
    }

    // A form that draws its own controls. Coordinates are in 96-dpi units and scale with the screen.
    abstract class Canvas : Form
    {
        class Hit { public RectangleF R; public Action Do; public string Key; public Action<float> Slide; }
        readonly List<Hit> hits = new List<Hit>();
        readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();
        string hover = "", pressed = ""; int focusAt = -1; bool showFocus;
        protected Graphics G; protected float K = 1; protected float W, H;

        protected Canvas(int w, int h)
        {
            AutoScaleMode = AutoScaleMode.None; DoubleBuffered = true; BackColor = Theme.Back; ForeColor = Theme.Text;
            FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen;
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) K = Math.Max(1f, g.DpiX / 96f);
            W = w; H = h; ClientSize = new Size((int)(w * K), (int)(h * K));
            Theme.DarkFrame(Handle, Theme.Back);
            ease.Interval = 15; ease.Tick += delegate { ease.Stop(); if (Visible) Invalidate(); };
        }
        protected abstract void Paint_();

        // ---- movement: values glide to where they should be, and only while something is changing

        readonly Dictionary<string, float> eased = new Dictionary<string, float>(); readonly System.Windows.Forms.Timer ease = new System.Windows.Forms.Timer(); int lastEase; float step = 1; bool moving; protected bool Settle = true;
        protected float To(string key, float want)
        {
            float v; if (Settle || !Theme.Moves || !eased.TryGetValue(key, out v)) { eased[key] = want; return want; }
            v += (want - v) * step; if (Math.Abs(want - v) < .012f) v = want; else moving = true; return eased[key] = v;
        }
        protected Color Glide(string key, Color a, Color b, bool on) { return Theme.Mix(a, b, To(key, on ? 1 : 0)); }

        protected Font F(float size, bool bold = false)
        {
            string k = size + (bold ? "b" : ""); Font f;
            if (!fonts.TryGetValue(k, out f)) fonts[k] = f = Theme.Font(size * K, bold, bold && size >= 19);
            return f;
        }
        protected RectangleF S(RectangleF r) { return new RectangleF(r.X * K, r.Y * K, r.Width * K, r.Height * K); }
        protected static RectangleF R(float x, float y, float w, float h) { return new RectangleF(x, y, w, h); }

        protected void Box(RectangleF r, Color fill, float rad = 8, Color? line = null, float lw = 1)
        {
            using (GraphicsPath p = Theme.Round(S(r), rad * K))
            {
                using (SolidBrush b = new SolidBrush(fill)) G.FillPath(b, p);
                if (line != null) using (Pen n = new Pen(line.Value, lw * K)) G.DrawPath(n, p);
            }
        }
        protected void Text_(string s, RectangleF r, float size, Color c, bool bold = false, TextFormatFlags f = TextFormatFlags.Left | TextFormatFlags.VerticalCenter)
        { TextRenderer.DrawText(G, s, F(size, bold), Rectangle.Round(S(r)), c, f | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis); }
        protected void Wrap(string s, RectangleF r, float size, Color c)
        { TextRenderer.DrawText(G, s, F(size), Rectangle.Round(S(r)), c, TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix); }
        protected float Measure(string s, float size, bool bold = false) { return TextRenderer.MeasureText(s, F(size, bold), Size.Empty, TextFormatFlags.NoPrefix).Width / K; }
        protected const TextFormatFlags Mid = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter;

        // Registers something clickable. Returns 0 idle, 1 hover, 2 pressed.
        protected int Click_(string key, RectangleF r, Action a, float rad = 8)
        {
            Hit h = new Hit(); h.R = S(r); h.Do = a; h.Key = key; hits.Add(h);
            if (showFocus && focusAt == hits.Count - 1)
                using (GraphicsPath p = Theme.Round(S(RectangleF.Inflate(r, 3, 3)), (rad + 3) * K)) using (Pen n = new Pen(Theme.Text, 2 * K)) G.DrawPath(n, p);
            return pressed == key && hover == key ? 2 : hover == key ? 1 : 0;
        }
        protected void Button(string s, RectangleF r, Action a, bool primary = false, bool enabled = true, string key = null)
        {
            int st = enabled ? Click_(key ?? s, r, a) : 0; float h = To("b" + (key ?? s), st > 0 ? 1 : 0);
            Color b = primary && enabled ? Theme.Mix(Theme.Text, Color.White, h) : Theme.Mix(Theme.Raised, Theme.Text, .10 * h); if (st == 2) b = Theme.Mix(b, Color.Black, .16);
            Box(r, enabled ? b : Theme.Panel, 9, primary || !enabled ? (Color?)null : Theme.Mix(Theme.Line, Theme.Text, .06));
            Text_(s, r, 13.5f, !enabled ? Theme.Faint : primary ? Theme.Back : Theme.Text, true, Mid);
        }
        protected float ButtonAt(string s, float x, float y, Action a, bool primary = false, bool enabled = true, string key = null)
        { float w = Measure(s, 13.5f, true) + 30; Button(s, R(x, y, w, 36), a, primary, enabled, key); return x + w + 8; }
        // Drag or click anywhere along it.
        protected void Slider(string key, RectangleF r, float v, Action<float> set)
        {
            int st = Click_(key, r, delegate { }, 10); hits[hits.Count - 1].Slide = set; float y = r.Y + r.Height / 2, x = r.X + 10 + (r.Width - 20) * Math.Max(0, Math.Min(1, v));
            Box(R(r.X, y - 3, r.Width, 6), Theme.Raised, 3); Box(R(r.X, y - 3, Math.Max(6, x - r.X), 6), Theme.Text, 3); float z = 18 + 3 * To("z" + key, st > 0 ? 1 : 0); Box(R(x - z / 2, y - z / 2, z, z), Theme.Text, z / 2, Theme.Side, 2);
        }
        bool Slid(Point p) { Hit h = pressed == "" ? null : hits.FindLast(delegate(Hit x) { return x.Key == pressed; }); if (h == null || h.Slide == null) return false; h.Slide(Math.Max(0, Math.Min(1, (p.X - h.R.X - 10 * K) / (h.R.Width - 20 * K)))); Invalidate(); return true; }
        // One of a list, from a menu under the button.
        protected void Menu_(string key, RectangleF r, string shown, List<string> of, Action<int> pick)
        {
            int st = Click_(key, r, delegate { ContextMenuStrip m = new ContextMenuStrip(); m.Renderer = new DarkMenu(); m.ShowImageMargin = false; m.BackColor = Theme.Panel; m.MaximumSize = new Size(0, (int)(420 * K)); for (int i = 0; i < of.Count; i++) { int n = i; ToolStripMenuItem t = new ToolStripMenuItem(of[i].Replace("&", "&&")); t.Padding = new Padding(4, 4, 4, 4); t.Click += delegate { pick(n); Invalidate(); }; m.Items.Add(t); } RectangleF q = S(r); m.Show(this, new Point((int)q.X, (int)q.Bottom + 4)); }, 9);
            Box(r, Glide("m" + key, Theme.Back, Theme.Raised, st > 0), 9, Theme.Line); Text_(shown, R(r.X + 12, r.Y, r.Width - 34, r.Height), 13.5f, Theme.Text, true); float cx = (r.Right - 18) * K, cy = (r.Y + r.Height / 2) * K, u = 4 * K; using (Pen n = new Pen(Theme.Muted, 1.4f * K)) G.DrawLines(n, new PointF[] { new PointF(cx - u, cy - u / 2), new PointF(cx, cy + u / 2), new PointF(cx + u, cy - u / 2) });
        }

        // Words that act: for things that matter less than a button.
        protected float LinkAt(string s, float x, float y, Action a, string key = null)
        { float w = Measure(s, 13); int st = Click_(key ?? s, R(x - 6, y, w + 12, 30), a, 6); Text_(s, R(x, y, w + 4, 30), 13, Glide("l" + (key ?? s), Theme.Muted, Theme.Text, st > 0)); return x + w + 24; }

        // A surface that things sit on.
        protected void Surface(RectangleF r, float rad = 14) { Box(r, Theme.Panel, rad, Theme.Line); }
        protected void Rule(float x, float y, float w) { using (Pen n = new Pen(Theme.Line, Math.Max(1, K * .75f))) { G.SmoothingMode = SmoothingMode.None; G.DrawLine(n, x * K, y * K, (x + w) * K, y * K); G.SmoothingMode = SmoothingMode.AntiAlias; } }

        // One choice out of a few, with the chosen one sliding into place.
        protected void Segments(string key, RectangleF r, List<string> names, string sel, Func<string, Color?> tint, Action<string> pick)
        {
            Box(r, Theme.Mix(Theme.Panel, Theme.Back, .35), 10, Theme.Line); float w = (r.Width - 6) / Math.Max(1, names.Count); int at = names.FindIndex(delegate(string x) { return Theme.Same(x, sel); });
            if (at >= 0) { Color? c = tint(names[at]); RectangleF q = R(r.X + 3 + To(key + "@", at) * w, r.Y + 3, w, r.Height - 6); Box(q, c == null ? Theme.Raised : Theme.Mix(Theme.Panel, c.Value, .30), 8, c == null ? Theme.Mix(Theme.Line, Theme.Text, .08) : Theme.Mix(Theme.Panel, c.Value, .62)); }
            for (int i = 0; i < names.Count; i++) { string n = names[i]; RectangleF q = R(r.X + 3 + i * w, r.Y + 3, w, r.Height - 6); int st = Click_(key + n, q, delegate { pick(n); }, 8); Text_(n, R(q.X + 4, q.Y, q.Width - 8, q.Height), 13.5f, i == at ? Theme.Text : Glide("s" + key + n, Theme.Muted, Theme.Text, st > 0), true, Mid); }
        }

        // A monitor, lit from inside in the colour of the PC it's showing. Returns the glass.
        protected RectangleF Monitor(RectangleF r, Color c, float glow, bool stand)
        {
            float e = Math.Max(3, r.Width * .012f);
            if (stand) { float cx = r.X + r.Width / 2, sw = r.Width * .10f; Box(R(cx - sw / 2, r.Bottom - 2, sw, r.Height * .085f), Theme.Mix(Theme.Panel, Theme.Line, .5), 1); Box(R(cx - sw * 1.35f, r.Bottom + r.Height * .075f, sw * 2.7f, Math.Max(3, r.Height * .02f)), Theme.Mix(Theme.Line, Theme.Text, .05), 2); }
            Box(r, Color.FromArgb(8, 9, 10), 10, Theme.Mix(Theme.Line, Theme.Text, .10)); RectangleF g = RectangleF.Inflate(r, -e, -e), s = S(g);
            using (GraphicsPath p = Theme.Round(s, 7 * K))
            {
                using (LinearGradientBrush b = new LinearGradientBrush(RectangleF.Inflate(s, 1, 1), Theme.Mix(Theme.Back, c, .10 + .06 * glow), Theme.Mix(Theme.Back, c, .30 + .10 * glow), 62f)) G.FillPath(b, p);
                GraphicsState was = G.Save(); G.SetClip(p, CombineMode.Intersect);
                using (GraphicsPath q = new GraphicsPath()) { q.AddEllipse(s.X + s.Width * .30f, s.Y + s.Height * .22f, s.Width * 1.05f, s.Height * 1.5f); using (PathGradientBrush b = new PathGradientBrush(q)) { b.CenterColor = Color.FromArgb((int)(110 + 50 * glow), c); b.SurroundColors = new Color[] { Color.FromArgb(0, c) }; G.FillPath(b, q); } }
                G.Restore(was);
            }
            return g;
        }

        // Small line drawings, so nothing depends on an icon font.
        protected void Glyph(string k, float x, float y, float z, Color c)
        {
            using (Pen n = new Pen(c, Math.Max(1, z / 12f) * K))
            {
                n.StartCap = n.EndCap = LineCap.Round; n.LineJoin = LineJoin.Round; float u = z / 16f * K, X = x * K, Y = y * K;
                Action<float, float, float, float> line = delegate(float a, float b, float d, float e) { G.DrawLine(n, X + a * u, Y + b * u, X + d * u, Y + e * u); };
                Action<float, float, float, float, float> box = delegate(float a, float b, float w, float h, float q) { using (GraphicsPath p = Theme.Round(new RectangleF(X + a * u, Y + b * u, w * u, h * u), q * u)) G.DrawPath(n, p); };
                if (k == "screens") { box(1, 3, 6.4f, 7.6f, 1.2f); box(8.6f, 3, 6.4f, 7.6f, 1.2f); line(3, 13.4f, 5.4f, 13.4f); line(10.6f, 13.4f, 13, 13.4f); }
                else if (k == "pc") { box(1.5f, 2.5f, 13, 8.6f, 1.6f); line(8, 11.2f, 8, 13.6f); line(5.2f, 13.8f, 10.8f, 13.8f); }
                else if (k == "settings") { line(2, 5, 6, 5); line(10, 5, 14, 5); line(2, 11, 4, 11); line(8, 11, 14, 11); G.DrawEllipse(n, X + 6.2f * u, Y + 3.2f * u, 3.6f * u, 3.6f * u); G.DrawEllipse(n, X + 4.2f * u, Y + 9.2f * u, 3.6f * u, 3.6f * u); }
                else if (k == "keys") { box(1, 3.6f, 14, 8.8f, 1.8f); foreach (float a in new float[] { 4, 6.7f, 9.3f, 12 }) line(a, 6.6f, a + .01f, 6.6f); line(5, 9.6f, 11, 9.6f); }
                else if (k == "plug") { box(1.5f, 2.5f, 13, 8.6f, 1.6f); line(5, 6.8f, 7, 8.6f); line(7, 8.6f, 11, 5); line(5.2f, 13.8f, 10.8f, 13.8f); }
                else if (k == "x") { line(4, 4, 12, 12); line(12, 4, 4, 12); }
                else if (k == "plus") { line(8, 3, 8, 13); line(3, 8, 13, 8); }
                else if (k == "search") { G.DrawEllipse(n, X + 2.5f * u, Y + 2.5f * u, 8 * u, 8 * u); line(9.6f, 9.6f, 13.5f, 13.5f); }
                else if (k == "lock") { box(3.2f, 7, 9.6f, 7, 1.6f); G.DrawArc(n, X + 5 * u, Y + 2 * u, 6 * u, 7 * u, 180, 180); line(5, 5.5f, 5, 7); line(11, 5.5f, 11, 7); }
                else if (k == "moon") { using (GraphicsPath p = new GraphicsPath()) { p.AddArc(X + 2.5f * u, Y + 2.5f * u, 11 * u, 11 * u, 40, 235); p.AddArc(X + 6.6f * u, Y + 1.2f * u, 8.6f * u, 8.6f * u, 235, -190); p.CloseFigure(); G.DrawPath(n, p); } }
                else if (k == "files") { box(3, 1.8f, 10, 12.4f, 1.6f); line(5.6f, 6, 10.4f, 6); line(5.6f, 9, 10.4f, 9); }
                else if (k == "back") { line(10, 3, 5, 8); line(5, 8, 10, 13); }
                else if (k == "go") { line(6, 3, 11, 8); line(11, 8, 6, 13); }
                else if (k == "sound") { line(2.5f, 6, 2.5f, 10); line(2.5f, 6, 5, 6); line(5, 6, 8.5f, 3); line(8.5f, 3, 8.5f, 13); line(8.5f, 13, 5, 10); line(5, 10, 2.5f, 10); G.DrawArc(n, X + 8 * u, Y + 4.5f * u, 5 * u, 7 * u, -60, 120); }
                else if (k == "sun") { G.DrawEllipse(n, X + 5.2f * u, Y + 5.2f * u, 5.6f * u, 5.6f * u); for (int a = 0; a < 8; a++) { double t = a * Math.PI / 4; line(8 + 4.8f * (float)Math.Cos(t), 8 + 4.8f * (float)Math.Sin(t), 8 + 6.4f * (float)Math.Cos(t), 8 + 6.4f * (float)Math.Sin(t)); } }
                else if (k == "clock") { G.DrawEllipse(n, X + 2 * u, Y + 2 * u, 12 * u, 12 * u); line(8, 4.8f, 8, 8); line(8, 8, 10.4f, 9.4f); }
                else if (k == "grid") { box(2, 2, 5, 5, 1); box(9, 2, 5, 5, 1); box(2, 9, 5, 5, 1); box(9, 9, 5, 5, 1); }
            }
        }
        // A key you'd press.
        protected float Cap(string s, float x, float y) { float w = Math.Max(30, Measure(s, 12.5f, true) + 18); Box(R(x, y + 1.5f, w, 28), Theme.Back, 7); Box(R(x, y, w, 27), Theme.Raised, 7, Theme.Mix(Theme.Line, Theme.Text, .12)); Text_(s, R(x, y, w, 26), 12.5f, Theme.Text, true, Mid); return x + w + 6; }

        // Little picture of the desk: one block per monitor, coloured by PC.
        protected void Desk(RectangleF r, string[] owners)
        {
            float gap = 3, w = (r.Width - gap * (owners.Length - 1)) / Math.Max(1, owners.Length);
            for (int i = 0; i < owners.Length; i++) Box(R(r.X + i * (w + gap), r.Y, w, r.Height), Theme.Pc(owners[i]), 3);
        }

        protected override void OnPaint(PaintEventArgs e) { Render(e.Graphics); }
        protected string KeyAt(Point p) { return At(p); }
        protected bool IsHover(string key) { return hover == key; }
        protected void ClearPress() { pressed = ""; }
        protected void Render(Graphics g)
        {
            G = g; G.SmoothingMode = SmoothingMode.AntiAlias; G.PixelOffsetMode = PixelOffsetMode.HighQuality; G.Clear(BackColor); hits.Clear();
            int now = Environment.TickCount; step = 1 - (float)Math.Exp(-Math.Min(60, Math.Max(8, unchecked(now - lastEase))) / 55.0); lastEase = now; moving = false;
            try { Paint_(); } catch (Exception x) { Log.Write("Paint: " + x); }
            Settle = false; if (moving) ease.Start();
        }
        string At(Point p) { for (int i = hits.Count - 1; i >= 0; i--) if (hits[i].R.Contains(p)) return hits[i].Key; return ""; }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e); if (e.Button == MouseButtons.Left && Slid(e.Location)) return; string h = At(e.Location);
            if (h != hover) { hover = h; Cursor = h == "" ? Cursors.Default : Cursors.Hand; Invalidate(); }
        }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (hover != "") { hover = ""; Invalidate(); } }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { pressed = At(e.Location); showFocus = false; Slid(e.Location); Invalidate(); } }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e); string p = pressed; pressed = "";
            if (e.Button == MouseButtons.Left && p != "" && p == At(e.Location)) { Hit h = hits.FindLast(delegate(Hit x) { return x.Key == p; }); if (h != null) h.Do(); }
            if (!IsDisposed) Invalidate();
        }
        protected override bool ProcessCmdKey(ref Message m, Keys k)
        {
            if ((k == Keys.Tab || k == (Keys.Tab | Keys.Shift)) && Controls.Count == 0 && hits.Count > 0)
            { focusAt = ((focusAt < 0 && k != Keys.Tab ? 0 : focusAt) + (k == Keys.Tab ? 1 : hits.Count - 1)) % hits.Count; showFocus = true; Invalidate(); return true; }
            if ((k == Keys.Space || k == Keys.Enter) && showFocus && focusAt >= 0 && focusAt < hits.Count) { hits[focusAt].Do(); if (!IsDisposed) Invalidate(); return true; }
            return base.ProcessCmdKey(ref m, k);
        }
        protected void ResetFocus() { focusAt = -1; showFocus = false; }
        protected override void Dispose(bool d) { if (d) { ease.Dispose(); foreach (Font f in fonts.Values) f.Dispose(); } base.Dispose(d); }
    }

    class MainWindow : Canvas
    {
        const float Nav = 204, L = Nav + 36;      // the sidebar, and where the page starts
        readonly Engine eng; readonly Config cfg; readonly Tray tray;
        int tab; string[] want; bool showCode; string note = "";
        static readonly string[] tabs = { "Screens", "PCs", "Settings", "Monitors", "Shortcuts", "Controls", "Automation" }, glyphs = { "screens", "pc", "settings", "plug", "keys", "sun", "clock" }; static readonly int[] order = { 0, 1, 5, 6, 2, 4, 3 };

        public MainWindow(Engine e, Tray t) : base(1000, 676)
        {
            eng = e; cfg = e.Cfg; tray = t; Text = "DeskFlip"; KeyPreview = true; Icon = t.AppIcon;
        }
        float PW { get { return W - L - 36; } }

        public void Open(int page)
        {
            if (!Visible) Settle = true;
            tab = page; one = sure = ""; want = null; note = ""; showCode = false; ResetFocus();
            Rectangle[] mine = eng.CurrentLayout.MyRects();
            if (!Visible && mine.Length > 0)
            {
                // On the screen in use, never on one that's showing another PC.
                Native.POINT c; Native.GetCursorPos(out c);
                Rectangle a = mine[0]; foreach (Rectangle m in mine) if (m.Contains(c.X, c.Y)) a = m;
                Location = new Point(a.Left + (a.Width - Width) / 2, a.Top + (a.Height - Height) / 2);
            }
            Show(); if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            TopMost = true; TopMost = false; Activate(); Invalidate();
            if (page == 3) Scan(); if (page == 5) eng.ReadLevels(); if (page == 6) programs = null;
        }
        public void Changed() { if (Visible) Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (volAt != 0) { volAt = 0; cfg.Save(); } }
        protected override void OnFormClosing(FormClosingEventArgs e) { if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); return; } base.OnFormClosing(e); }

        protected override bool ProcessCmdKey(ref Message m, Keys k)
        {
            if (k == Keys.Escape) { if (tab == 1 && one != "") { one = ""; Settle = true; Invalidate(); } else if (tab == 0 && Differs()) { want = null; Invalidate(); } else Hide(); return true; }
            if (tab == 0)
            {
                int n = k >= Keys.D1 && k <= Keys.D9 ? k - Keys.D0 : k >= Keys.NumPad1 && k <= Keys.NumPad9 ? k - Keys.NumPad0 : 0;
                if (n > 0) { Number(n); return true; }
                if (k == Keys.Enter && Differs()) { Switch(); return true; }
            }
            return base.ProcessCmdKey(ref m, k);
        }

        string[] Live() { return eng.CurrentLayout.Owners; }
        string[] Want() { string[] l = Live(); if (want == null || want.Length != l.Length) want = (string[])l.Clone(); return want; }
        bool Differs() { string[] l = Live(), w = Want(); for (int i = 0; i < l.Length; i++) if (!Theme.Same(l[i], w[i])) return true; return false; }
        void Switch() { eng.ApplyLayout(string.Join(" | ", Want())); want = null; Hide(); }
        void Number(int n) { foreach (KeyValuePair<int, string> s in eng.SceneList()) if (s.Key == n) { Hide(); eng.Do(n); return; } }

        protected override void Paint_()
        {
            List<string> all = eng.PCs(); foreach (string p in cfg.KnownPeers.Keys) all.Add(p); foreach (Peer p in eng.Net.All()) all.Add(p.Name); Theme.Know(all);
            // Sidebar
            using (SolidBrush b = new SolidBrush(Theme.Side)) G.FillRectangle(b, 0, 0, Nav * K, H * K); using (Pen n = new Pen(Theme.Line, Math.Max(1, K * .75f))) G.DrawLine(n, Nav * K, 0, Nav * K, H * K);
            float y = 24; int sel = Array.IndexOf(order, tab); Box(R(12, y + To("nav", sel) * 42, Nav - 24, 38), Theme.Raised, 10);
            for (int i = 0; i < order.Length; i++)
            {
                int n = order[i]; RectangleF r = R(12, y + i * 42, Nav - 24, 38); int st = Click_("tab" + n, r, delegate { Open(n); }, 10); Color c = tab == n ? Theme.Text : Glide("t" + n, Theme.Muted, Theme.Text, st > 0);
                Glyph(glyphs[n], r.X + 13, r.Y + 11, 16, c); Text_(tabs[n], R(r.X + 42, r.Y, r.Width - 50, 38), 14, c, true);
            }
            // Who's here
            List<string> pcs = new List<string>(); pcs.Add(cfg.Name); foreach (Peer p in eng.Net.All()) pcs.Add(p.Name); float py = H - 24 - pcs.Count * 28;
            foreach (string pc in pcs) { Box(R(26, py + 10, 8, 8), Theme.Pc(pc), 4); Text_(pc, R(44, py, Nav - 60, 28), 13, Theme.Muted); py += 28; }

            // Heading
            bool diff = tab == 0 && Differs(); Text_(tabs[tab], R(L - 2, 22, 300, 42), 25, Theme.Text, true);
            float bx = W - 36 - 104; Button("Desk view", R(bx, 25, 104, 36), delegate { Hide(); tray.OpenDesk(); }, !diff);
            if (diff) Button("Switch screens", R(bx - 142, 25, 132, 36), Switch, true);
            y = 88; string other = eng.OtherKeyboard();
            if (other != null)
            {
                Box(R(L, y, PW, 106), Theme.Mix(Theme.Panel, Theme.Warn, .09), 14, Theme.Mix(Theme.Panel, Theme.Warn, .5));
                Text_("Which PC is your keyboard plugged into?", R(L + 18, y + 10, 500, 24), 15, Theme.Text, true);
                Text_("Both PCs say it's them, so neither takes input from the other.", R(L + 18, y + 31, PW - 30, 20), 13, Theme.Muted);
                float ox = ButtonAt(cfg.Name + " (this PC)", L + 18, y + 58, delegate { tray.KeyboardIsHere(true); }); ButtonAt(other, ox, y + 58, delegate { tray.KeyboardIsHere(false); }); y += 124;
            }
            if (tab == 0) Screens(y); else if (tab == 1) Computers(y); else if (tab == 2) Options(y); else if (tab == 3) Monitors(y); else if (tab == 5) Controls_(y); else if (tab == 6) Automatic(y); else Shortcuts(y);
        }
        void Label_(string s, float x, float y) { Text_(s, R(x, y, 360, 22), 13, Theme.Muted, true); }

        // ---- Screens

        void Screens(float y)
        {
            string[] w = Want(), live = Live(); List<string> pcs = eng.PCs();
            if (w.Length == 0)
            {
                Surface(R(L, y, PW, 220)); Glyph("plug", L + PW / 2 - 17, y + 40, 34, Theme.Muted);
                Text_("DeskFlip doesn't know your monitors yet", R(L, y + 88, PW, 28), 19, Theme.Text, true, Mid);
                Text_("With this PC showing on them, let it learn which cables it's on.", R(L, y + 118, PW, 22), 13.5f, Theme.Muted, false, Mid); Button("Set up monitors", R(L + PW / 2 - 70, y + 154, 140, 36), delegate { Open(3); }, true); return;
            }
            bool tight = y > 120, tall = w.Length == 2 && eng.Stacked; float gap = 26, mw = Math.Min(w.Length == 1 ? 420 : 352, (PW - gap * (w.Length - 1)) / w.Length), mh = mw * (tight ? .36f : .5625f), x0 = L + (PW - (mw * w.Length + gap * (w.Length - 1))) / 2, foot = tight ? 26 : 38;
            if (tall) { mw = tight ? 190 : 256; mh = mw * .5625f; x0 = L + 40; gap = 14; }
            for (int i = 0; i < w.Length; i++)
            {
                int n = i; float x = tall ? x0 : x0 + i * (mw + gap), my = tall ? y + i * (mh + gap) : y; RectangleF r = R(x, my, mw, mh); bool same = Theme.Same(w[i], live[i]);
                int st = Click_("mon" + i, r, delegate { string[] v = Want(); int at = pcs.FindIndex(delegate(string p) { return Theme.Same(p, v[n]); }); v[n] = pcs[(at + 1) % pcs.Count]; }, 10);
                Monitor(r, Theme.Pc(w[i]), To("glow" + i, st > 0 ? 1 : 0), !tall || i == 1);
                Text_(w[i], R(x + 12, my + mh / 2 - 27, mw - 24, 36), tall ? 21 : 25, Theme.Text, true, Mid);
                Text_(same ? "On screen now" : "Showing " + live[i] + " until you switch", R(x + 12, my + mh / 2 + 9, mw - 24, 20), 13, Theme.Mix(Theme.Text, Theme.Pc(w[i]), .25), false, Mid);
                if (tall) Text_(eng.ScreenName(i), R(x + mw + 32, my + mh / 2 - 44, 200, 22), 13, Theme.Muted, true);
                Segments("seg" + i, tall ? R(x + mw + 30, my + mh / 2 - 18, Math.Min(PW - mw - 90, 340), 40) : R(x, y + mh + foot, mw, 40), pcs, w[i], delegate(string p) { return Theme.Pc(p); }, delegate(string p) { Want()[n] = p; });
            }
            y += tall ? 2 * mh + gap + 46 : mh + foot + 40 + (tight ? 20 : 34);
            Label_("Saved layouts", L, y); float head = y; bool crowded = false; Action hint = delegate { Text_("Ctrl+Alt and the number, from anywhere", R(W - 336, head, 300, 22), 13, Theme.Faint, false, TextFormatFlags.Right | TextFormatFlags.VerticalCenter); }; y += 32;
            List<KeyValuePair<int, string>> sc = eng.SceneList(); sc.Sort(delegate(KeyValuePair<int, string> a, KeyValuePair<int, string> b) { return a.Key.CompareTo(b.Key); });
            int free = 0; for (int i = 9; i >= 1; i--) if (!sc.Exists(delegate(KeyValuePair<int, string> k) { return k.Key == i; })) free = i;
            bool one = Array.TrueForAll(w, delegate(string q) { return Theme.Same(q, w[0]); }); string mine = one ? w[0] : string.Join(" | ", w); bool known = sc.Exists(delegate(KeyValuePair<int, string> k) { return Theme.Same(k.Value, mine); });
            float bw = (PW - 24) / 3, bh = tight ? 44 : 52; int at_ = 0;
            foreach (KeyValuePair<int, string> s in sc)
            {
                int n = s.Key; RectangleF r = R(L + at_ % 3 * (bw + 12), y + at_ / 3 * (bh + 10), bw, bh); at_++; string[] who = s.Value.Split('|'); for (int j = 0; j < who.Length; j++) who[j] = who[j].Trim();
                int st = Click_("scene" + n, r, delegate { Number(n); }, 12); bool hot = st > 0 || IsHover("del" + n); Box(r, Glide("sc" + n, Theme.Panel, Theme.Raised, hot), 12, Theme.Line);
                string[] show = who; if (who.Length == 1) { show = new string[w.Length]; for (int j = 0; j < show.Length; j++) show[j] = who[0]; }
                Text_(n.ToString(), R(r.X + 14, r.Y, 18, bh), 13.5f, Theme.Faint, true); Desk(R(r.X + 36, r.Y + bh / 2 - 8, 40, 16), show); bool with = eng.KeepsWindows(n); Text_(who.Length == 1 ? who[0] : string.Join(" + ", who), R(r.X + 86, r.Y, bw - (hot || with ? 122 : 94), bh), 13.5f, Theme.Text, true); if (with && !hot) Glyph("grid", r.Right - 28, r.Y + bh / 2 - 7, 14, Theme.Muted);
                if (hot) { RectangleF d = R(r.Right - 34, r.Y + bh / 2 - 13, 26, 26); int s3 = Click_("del" + n, d, delegate { eng.SaveScene(n, ""); }); Glyph("x", d.X + 6, d.Y + 6, 14, s3 > 0 ? Theme.Text : Theme.Muted); }
            }
            foreach (KeyValuePair<int, string> s in sc)
            {
                // The layout that's on the screens right now can bring its windows along.
                if (!Theme.Same(s.Value, mine) || string.Join("|", live) != string.Join("|", w)) continue; int n = s.Key; bool on = eng.KeepsWindows(n); float yy = y + ((at_ + (known ? 0 : 1)) + 2) / 3 * (bh + 10) + 4; if (yy + 58 > H - 8) { string t = "Bring programs and windows back with layout " + n + (on ? ": on" : ": off"); LinkAt(t, W - 42 - Measure(t, 13, false), head, delegate { eng.KeepWindows(n, !on); }, "keep"); crowded = true; break; }
                Surface(R(L, yy, PW, 58)); Switch_(R(L, yy, PW, 58), "Bring back programs and windows with layout " + n, on ? "Opens what's missing and puts every window where it is now, on each PC" : "What's open now and where, on each PC, and how bright the screens are", on, true, delegate { eng.KeepWindows(n, !on); });
                if (on) ButtonAt("Save again", L + PW - 180, yy + 11, delegate { eng.KeepWindows(n, true); }); break;
            }
            if (!crowded) hint();
            if (!known && free > 0) { RectangleF r = R(L + at_ % 3 * (bw + 12), y + at_ / 3 * (bh + 10), bw, bh); int st = Click_("save", r, delegate { eng.SaveScene(free, string.Join(" | ", Want())); }, 12); Box(r, Theme.Back, 12, Glide("save", Theme.Line, Theme.Muted, st > 0)); Glyph("plus", r.X + 14, r.Y + bh / 2 - 7, 14, Theme.Muted); Text_("Save this layout as " + free, R(r.X + 38, r.Y, bw - 46, bh), 13.5f, Theme.Muted, true); }
        }

        // ---- PCs

        string one = "";      // the PC being looked at, by key
        string Friendly(string name) { foreach (KeyValuePair<string, Friend> f in cfg.Friends) if (Theme.Same(f.Value.Name, name)) return f.Key; return ""; }
        void Computers(float y)
        {
            if (one != "" && eng.Trust.Of(one) != null) { OnePc(y); return; } one = "";
            // At the door
            foreach (Peer w in eng.Trust.Waiting())
            {
                Peer p = w; if (y > H - 260) break; bool old = p.Id == "", pau = !old && eng.Trust.Paused(p.Id); Box(R(L, y, PW, 70), Theme.Mix(Theme.Panel, Theme.Warn, .08), 14, Theme.Mix(Theme.Panel, Theme.Warn, .45)); Box(R(L + 16, y + 16, 38, 38), Theme.Mix(Theme.Panel, Theme.Warn, .22), 11); Glyph("pc", L + 26, y + 26, 18, Theme.Warn);
                Text_(p.Name + (old ? " needs an update" : pau ? " is disconnected" : eng.Trust.Late(p) ? " is waiting" : " wants to connect"), R(L + 70, y + 13, 380, 24), 15, Theme.Text, true); Text_(old ? "It has version " + (p.App == "" ? "?" : p.App) + ". Update it to connect again." : pau ? "You disconnected it." : eng.Trust.Late(p) ? "It's outside the hours you set for it." : "Both PCs should show " + eng.Trust.CompareWith(p) + ".", R(L + 70, y + 35, 420, 20), 13, Theme.Muted);
                if (!old && eng.Trust.Late(p)) { string k9 = p.Id; Button("Its page", R(L + PW - 116, y + 17, 100, 36), delegate { one = k9; Settle = true; }, false, true, "pg" + p.Id); }
                else if (!old) { Button(pau ? "Reconnect" : "Allow", R(L + PW - 116, y + 17, 100, 36), delegate { if (pau) eng.Trust.Resume(p.Id); else eng.Allow(p); }, true, true, "al" + p.Id); if (!pau) Button("Block", R(L + PW - 200, y + 17, 76, 36), delegate { eng.Trust.Remove(p.Id, p.Name); }, false, true, "bl" + p.Id); }
                else Button("Update it", R(L + PW - 116, y + 17, 100, 36), delegate { p.Send(Updater.To(Updater.Version)); note = "asked"; }, false, true, "up" + p.Name); y += 82;
            }
            List<string> names = new List<string>(); names.Add(cfg.Name);
            foreach (Peer p in eng.Net.All()) names.Add(p.Name);
            foreach (string k in cfg.KnownPeers.Keys) if (!names.Exists(delegate(string x) { return Theme.Same(x, k); })) names.Add(k);
            foreach (Friend f in cfg.Friends.Values) { string k = f.Name; if (!names.Exists(delegate(string x) { return Theme.Same(x, k); })) names.Add(k); }
            string host = eng.HostName(); List<string> sleepers = eng.Sleepers(); int fit = Math.Max(1, Math.Min(names.Count, (int)((H - y - 190) / 70))); Surface(R(L, y, PW, fit * 70));
            for (int i = 0; i < fit; i++)
            {
                string n = names[i]; bool me = Theme.Same(n, cfg.Name); Peer p = me ? null : eng.Net.Find(n); bool up = me || p != null, far = !me && eng.IsFar(n), locked = p != null && (p.State & PcState.Locked) != 0, naps = sleepers.Contains(n); Color c = up ? Theme.Pc(n) : Theme.Faint; string key = me ? "" : p != null ? p.Id : Friendly(n);
                if (key != "") { int st = Click_("one" + n, R(L + 4, y + 4, PW - 8, 62), delegate { one = key; Settle = true; }, 11); float h = To("one" + n, st > 0 ? 1 : 0); if (h > 0) Box(R(L + 4, y + 4, PW - 8, 62), Theme.Mix(Theme.Panel, Theme.Raised, h * .7), 11); Glyph("go", L + PW - 32, y + 28, 14, Theme.Faint); }
                if (i > 0) Rule(L + 70, y, PW - 70);
                Box(R(L + 16, y + 16, 38, 38), Theme.Mix(Theme.Panel, c, .20), 11); Glyph(locked ? "lock" : naps ? "moon" : "pc", L + 26, y + 26, 18, c);
                Text_(n + (me ? "  (this PC)" : ""), R(L + 70, y + 13, 330, 24), 15, up ? Theme.Text : Theme.Muted, true);
                List<string> d = new List<string>(); foreach (Wire w in eng.WiresOf(n)) d.Add(Inputs.Name(w.Code)); string cables = string.Join(" and ", d.ToArray()); Friend fr = key == "" ? null : eng.Trust.Of(key);
                string s = !up ? naps ? "Asleep or off" : "Offline" : locked ? "Locked" : far ? (p.Tail ? "Over Tailscale" : "On your network") + (p.Way != "" ? ", " + p.Way.Replace("through a Tailscale relay", "relayed") : "") : d.Count == 0 ? "Inputs not learned yet" : cables; if (Theme.Same(n, host)) s = "Keyboard and mouse are here.  " + s; if (fr != null && fr.Deny != "") s += ".  Limited"; if (fr != null && fr.Hear) s += ".  Its sound plays here";
                string go = me && !cfg.KeyboardHere ? "My keyboard is here" : naps ? "Wake" : locked ? "Unlock" : ""; float r_ = key != "" ? 48 : 16; Text_(s, R(L + 70, y + 35, PW - (go != "" ? 270 : 130), 20), 13, up && d.Count == 0 && !far ? Theme.Warn : Theme.Muted);
                if (go != "") { float gw = Measure(go, 13.5f, true) + 30; Button(go, R(L + PW - r_ - gw, y + 17, gw, 36), delegate { if (me) tray.KeyboardIsHere(true); else if (naps) eng.WakeOnly(n); else { Hide(); eng.Unlock(n, 0); } }, false, true, "go" + n); }
                y += 70;
            }
            y += 26; Label_("Add another PC", L, y); y += 30; bool tail = Tail.Up && cfg.UseTailscale; Surface(R(L, y, PW, 116));
            Wrap(tail ? "Install DeskFlip on it and sign in to Tailscale as " + Tail.Account + ". It finds this PC by itself, and you allow it here." : "Install DeskFlip on it and enter this pairing code, then allow it here. With Tailscale on both PCs you don't need the code, and distance doesn't matter.", R(L + 20, y + 16, PW - 40, 40), 13.5f, Theme.Text);
            string k2 = Config.Grouped(cfg.PairingCode); const float cw = 250; float cx = L + PW - 20 - 68 - 8 - 92 - 8 - cw; Text_(tail ? "Without Tailscale" : "Pairing code", R(L + 20, y + 66, cx - L - 26, 34), 13, Theme.Muted);
            Box(R(cx, y + 65, cw, 36), Theme.Back, 9, Theme.Line); Text_(showCode ? k2 : "\u2022\u2022\u2022\u2022\u2022  \u2022\u2022\u2022\u2022\u2022  \u2022\u2022\u2022\u2022\u2022  \u2022\u2022\u2022\u2022\u2022", R(cx, y + 65, cw, 36), 14, showCode ? Theme.Text : Theme.Muted, true, Mid);
            Button(showCode ? "Hide" : "Show", R(cx + cw + 8, y + 65, 68, 36), delegate { showCode = !showCode; }, false, true, "code"); Button("New code", R(L + PW - 112, y + 65, 92, 36), delegate { eng.ChangeCode(); showCode = true; eng.Hud("New pairing code", "Connected PCs have it already. Any that are off need it typed in, unless they use Tailscale.", false); }, false, true, "newcode");
            LinkAt("Who connected, and when", W - 36 - 160, H - 42, tray.OpenJournal);
            if (cfg.Blocked.Count > 0) { float bx = LinkAt(cfg.Blocked.Count == 1 ? "1 PC is blocked" : cfg.Blocked.Count + " PCs are blocked", L + 2, H - 42, delegate { }, "blk"); foreach (KeyValuePair<string, string> b in new Dictionary<string, string>(cfg.Blocked)) { string k = b.Key; if (bx > W - 400) break; bx = LinkAt("Unblock " + b.Value, bx, H - 42, delegate { eng.Trust.Unblock(k); }, "un" + k); } }
        }
        void OnePc(float y)
        {
            Friend f = eng.Trust.Of(one); string key = one, n = f.Name; Peer p = eng.Net.Find(n); if (p != null && p.Id != key) p = null; LinkAt("\u2190  All PCs", L, y - 14, delegate { one = ""; Settle = true; }, "allpcs"); y += 26; Color c = p != null ? Theme.Pc(n) : Theme.Faint;
            Box(R(L, y, 52, 52), Theme.Mix(Theme.Panel, c, .20), 15); Glyph("pc", L + 14, y + 14, 24, c); Text_(n, R(L + 70, y, 360, 30), 20, Theme.Text, true); Text_((p == null ? "Not connected" : p.Tail ? "Connected over Tailscale" : "Connected on this network") + (p != null && p.Way != "" ? ", " + p.Way : "") + (p != null && p.App != "" ? ", version " + p.App : ""), R(L + 70, y + 28, 400, 22), 13, Theme.Muted);
            Button("Remove", R(L + PW - 90, y + 8, 90, 36), delegate { if (sure != key) { sure = key; return; } sure = ""; eng.RemovePc(key, n); one = ""; }, false, true, "rm"); if (sure == key) Text_("Press again: it's cut off from all your PCs", R(L + PW - 400, y + 8, 298, 36), 13, Theme.Warn, false, TextFormatFlags.Right | TextFormatFlags.VerticalCenter); y += 68;
            float w = (PW - 20) / 2, b = L + w + 20; const float h = 51; Label_("What " + n + " may do on this PC", L, y); y += 28; Surface(R(L, y, w, 3 * h)); Surface(R(b, y, w, 3 * h));
            Action<float, float, string, string, char, bool> sw = delegate(float x, float yy, string t, string d, char k, bool first) { bool on = f.Deny.IndexOf(k) < 0; Switch_(R(x, yy, w, h), t, d, on, first, delegate { eng.Trust.Set(key, k, !on); }); };
            sw(L, y, "Use the keyboard and mouse", "Includes unlocking it", May.Control, true); sw(L, y + h, "See windows and screens", "And open programs, if it has control", May.Windows, false); sw(L, y + 2 * h, "Exchange files", "And find ones in Documents, Downloads...", May.Files, false);
            sw(b, y, "Read this PC's clipboard", "Gets what you copy here", May.ReadClip, true); sw(b, y + h, "Put things on this clipboard", "What you copy there can be pasted here", May.WriteClip, false); sw(b, y + 2 * h, "Hear this PC", "Play its sound over there", May.Hear, false);
            y += 3 * h + 13; Label_("When it may connect", L, y); y += 26; List<string> when = new List<string> { "Any time", "Weekdays 8 to 6", "Outside those", "This network only", "Ask me" }; const string wk = "awenk"; int wi = wk.IndexOf(f.When);
            if (f.Until != 0) { Text_("Visiting until " + new DateTime(f.Until, DateTimeKind.Utc).ToLocalTime().ToString("HH:mm") + ". Then it has to ask again.", R(L, y, PW - 160, 40), 13.5f, Theme.Text); Button("Let it stay", R(L + PW - 120, y + 2, 120, 36), delegate { f.Until = 0; f.Deny = ""; cfg.Save(); }); }
            else Segments("when", R(L, y, PW, 40), when, when[Math.Max(0, wi)], delegate(string q) { return null; }, delegate(string q) { eng.Trust.SetWhen(key, wk[when.IndexOf(q)]); });
            y += 40 + 12; Label_("Sound and calls", L, y); y += 26; Surface(R(L, y, PW, 2 * h + 22)); Switch_(R(L, y, PW, h), "Play it on this PC", p == null ? "Starts when it connects" : "And on its own speakers too", f.Hear, true, delegate { eng.Sound.Hear(key, !f.Hear); });
Rule(L + 18, y + h, PW - 18); float tw = PW / 3; y += h; Text_("Lend " + n + " what's plugged in here", R(L + 18, y + 8, 300, 20), 12.5f, Theme.Muted); { string t = f.Calls ? "Connect by itself during calls: on" : "Connect by itself during calls: off"; LinkAt(t, L + PW - 24 - Measure(t, 13, false), y + 4, delegate { eng.Sound.Follow(key, !f.Calls); }, "calls"); } y += 22;
            Switch_(R(L, y, tw, h), "Microphone", eng.Sound.MicId == key ? "Pick CABLE Output there" : p != null && (p.State & PcState.Cable) != 0 ? "Ready" : "Needs VB-CABLE", eng.Sound.MicId == key, true, delegate { eng.Sound.MicTo(eng.Sound.MicId == key ? null : p); });
            Switch_(R(L + tw, y, tw, h), "Camera", eng.Webcam.To == key ? "Pick DeskFlip Camera" : p != null && (p.State & PcState.Cam) != 0 ? "Ready" : "Needs Windows 11", eng.Webcam.To == key, true, delegate { eng.Webcam.Lend(eng.Webcam.To == key ? null : p); });
            Switch_(R(L + 2 * tw, y, tw, h), "Controller", eng.Pads.To == key ? "On" : "Needs ViGEmBus", eng.Pads.To == key, true, delegate { eng.Pads.Send(eng.Pads.To == key ? null : p); }); y -= h + 22;
            Gear(R(L, y + 2 * h + 30, PW, 36));
            if (f.Hear) { Slider("vol", R(b - 60, y + 6, w - 130, 40), f.Vol / 100f, delegate(float v) { f.Vol = (int)Math.Round(v * 100); volAt = Environment.TickCount; }); Button(f.Mute ? "Only here" : "Both", R(L + PW - 176, y + 8, 96, 36), delegate { eng.Sound.Hush(key, !f.Mute); }, false, true, "hush"); }
        }
        int volAt;
        // The speakers, microphone and webcam of this PC. Looked up in the background, since asking can take a moment.
        List<string> outs = new List<string>(), mics = new List<string>(), cams = new List<string>(); int gearAt; bool asking; readonly System.Windows.Forms.Timer meter = new System.Windows.Forms.Timer();
        void Gear(RectangleF r)
        {
            if (!asking && (gearAt == 0 || unchecked(Environment.TickCount - gearAt) > 4000))
            {
                asking = true;
                Later.Do(delegate
                {
                    List<string> a = new List<string>(), b = new List<string>(), c = new List<string>();
                    try { foreach (Sound.Item x in Sound.Devices(false)) if (!x.Name.StartsWith("CABLE")) a.Add(x.Name); foreach (Sound.Item x in Sound.Devices(true)) if (!x.Name.StartsWith("CABLE")) b.Add(x.Name); } catch (Exception e) { Log.Write("Sound devices: " + e.Message); }
                    try { c = Lens.Names(); } catch (Exception e) { Log.Write("Cameras: " + e.Message); }
                    try { BeginInvoke((Action)delegate { outs = a; mics = b; cams = c; gearAt = Environment.TickCount | 1; asking = false; Invalidate(); }); } catch { asking = false; }
                });
            }
            float w = (r.Width - 20) / 3; Pick_("speakers", R(r.X + 2 * (w + 10), r.Y, w, r.Height), "Speakers", outs, cfg.Speakers, delegate(string s) { cfg.Speakers = s; }); Pick_("mic", R(r.X, r.Y, w, r.Height), "Microphone", mics, cfg.Microphone, delegate(string s) { cfg.Microphone = s; }); Pick_("cam", R(r.X + w + 10, r.Y, w, r.Height), "Camera", cams, cfg.Camera, delegate(string s) { cfg.Camera = s; });
            // Say something, and see that it's heard.
            bool on = eng.Sound.MicId != ""; if (on) { float x = r.X + 10, l = w - 20; Box(R(x, r.Bottom + 5, l, 4), Theme.Raised, 2); float v = eng.Sound.Level / 100f; if (v > 0) Box(R(x, r.Bottom + 5, Math.Max(4, l * v), 4), Theme.Text, 2); }
            if (meter.Interval != 90) { meter.Interval = 90; meter.Tick += delegate { if (!Visible || one == "" || eng.Sound.MicId == "") meter.Stop(); else Invalidate(); }; } if (on && !meter.Enabled) meter.Start();
        }
        void Pick_(string key, RectangleF r, string what, List<string> of, string now, Action<string> set)
        {
            bool gone = now != "" && gearAt != 0 && !of.Contains(now); List<string> l = new List<string> { what == "Camera" ? "The first one" : "Whatever Windows uses" }; l.AddRange(of);
            Menu_("gear" + key, r, now == "" ? what + ": automatic" : gone ? what + ": unplugged" : now, l, delegate(int i) { set(i == 0 ? "" : l[i]); cfg.Save(); });
        }
        string sure = "";

        // ---- Settings

        void Switch_(RectangleF r, string t, string d, bool on, bool first, Action flip, string fix = null)
        {
            bool set = fix != null && cfg.Fixed.Contains(fix); if (set) d = "Set by your organization"; int st = set ? 0 : Click_(t, RectangleF.Inflate(r, -4, -4), delegate { flip(); cfg.Save(); }, 10); float h = To("h" + t, st > 0 ? 1 : 0), v = To("v" + t, on ? 1 : 0);
            if (h > 0) Box(RectangleF.Inflate(r, -4, -4), Theme.Mix(Theme.Panel, Theme.Raised, h * .7), 10); if (!first) Rule(r.X + 18, r.Y, r.Width - 18);
            float mid = (r.Height - 40) / 2; Text_(t, R(r.X + 18, r.Y + mid, r.Width - 92, 22), 14, Theme.Text, true); Text_(d, R(r.X + 18, r.Y + mid + 21, r.Width - 88, 20), 12.5f, Theme.Muted);
            RectangleF s = R(r.Right - 60, r.Y + r.Height / 2 - 12, 42, 24); Box(s, Theme.Mix(Theme.Raised, Theme.Text, v), 12, v > .5f ? (Color?)null : Theme.Mix(Theme.Line, Theme.Text, .18)); float z = 16 + 2 * v; Box(R(s.X + 4 - v + v * 18, s.Y + 12 - z / 2, z, z), Theme.Mix(Theme.Muted, Theme.Back, v), z / 2);
        }
        string unlockNote = "";
        void FlipUnlock()
        {
            if (unlockNote == "One moment...") return; bool off = Secure.Installed; unlockNote = "One moment...";
            Later.Do(delegate { string e = ""; try { if (off) Secure.Disable(); else e = Secure.Enable(); } catch (Exception x) { e = x.Message; } unlockNote = e; if (e != "") Log.Write("Unlock: " + e); try { BeginInvoke((Action)Invalidate); } catch { } });
        }
        void Options(float y)
        {
            float w = (PW - 20) / 2, a = L, b = L + w + 20; const float h = 58; float y0 = y;
            Label_("Sharing", a, y); y += 28; Surface(R(a, y, w, 4 * h));
            Switch_(R(a, y, w, h), "Move the mouse between PCs", "Push the pointer across the gap", cfg.CrossEdges, true, delegate { cfg.CrossEdges = !cfg.CrossEdges; }, "cross_edges");
            Switch_(R(a, y + h, w, h), "Windows and apps", "Use one PC's programs on another", cfg.ShareWindows, false, delegate { cfg.ShareWindows = !cfg.ShareWindows; }, "share_windows");
            Switch_(R(a, y + 2 * h, w, h), "Clipboard", "Password managers are skipped", cfg.ShareClipboard, false, delegate { cfg.ShareClipboard = !cfg.ShareClipboard; }, "share_clipboard");
            Switch_(R(a, y + 3 * h, w, h), "Files", "Drag or copy, up to " + (cfg.MaxFileMB >= 1024 ? cfg.MaxFileMB / 1024 + " GB" : cfg.MaxFileMB + " MB"), cfg.ShareFiles, false, delegate { cfg.ShareFiles = !cfg.ShareFiles; }, "share_files");
            float ya = y + 4 * h + 24; y = y0;
            Label_("Sleep and sign-in", b, y); y += 28; Surface(R(b, y, w, 2 * h));
            Switch_(R(b, y, w, h), "Keep PCs awake together", "While you're using any of them", cfg.KeepAwake, true, delegate { cfg.KeepAwake = !cfg.KeepAwake; }, "keep_awake");
            Switch_(R(b, y + h, w, h), "Unlock from other PCs", unlockNote != "" ? unlockNote : Secure.Installed ? Secure.Ready ? "And sign in to it after a restart" : "Starting..." : "Adds a Windows service to this PC", Secure.Installed, false, FlipUnlock);
            y += 2 * h + 24; Label_("On this PC", b, y); y += 28; Surface(R(b, y, w, 4 * h));
            Switch_(R(b, y, w, h), "Dock", "Rest the mouse on the top edge", cfg.Dock, true, delegate { cfg.Dock = !cfg.Dock; }, "dock");
            Switch_(R(b, y + h, w, h), "Gather my windows", "Onto the screen this PC still has", cfg.BringWindows, false, delegate { cfg.BringWindows = !cfg.BringWindows; });
            Switch_(R(b, y + 2 * h, w, h), "Clipboard history", "Ctrl+Alt+V. In memory only", cfg.History, false, delegate { cfg.History = !cfg.History; if (!cfg.History) eng.Clip.ForgetAll(); }, "history");
            Switch_(R(b, y + 3 * h, w, h), "Notifications", "Send this PC's to the others. Ctrl+Alt+N", cfg.ShareNotes, false, delegate { cfg.ShareNotes = !cfg.ShareNotes; }, "notifications");
            y = ya; Label_("Connection and updates", a, y); y += 28; Surface(R(a, y, w, 3 * h));
            Switch_(R(a, y, w, h), "Tailscale", !cfg.UseTailscale ? "Off" : Tail.Up ? "Signed in as " + Tail.Account : Tail.State, cfg.UseTailscale, true, delegate { cfg.UseTailscale = !cfg.UseTailscale; }, "use_tailscale");
            Switch_(R(a, y + h, w, h), "Update by itself", "While nobody is using the PC", cfg.AutoUpdate, false, delegate { cfg.AutoUpdate = !cfg.AutoUpdate; }, "auto_update");
            Switch_(R(a, y + 2 * h, w, h), "Try versions early", "New things first, rough edges too", cfg.TestVersions, false, delegate { cfg.TestVersions = !cfg.TestVersions; tray.Updates.CheckAsync(); }, "test_versions");
            Updater u = tray.Updates; y += 114; Text_("Version " + Updater.Version, R(b + 2, y + 10, 160, 24), 15, Theme.Text, true); Text_(u.Note == "" ? "Updates come from GitHub" : u.Note, R(b + 2, y + 33, w - 4, 20), 13, u.Ready ? Theme.Text : Theme.Muted);
            ButtonAt(u.Ready ? "Update every PC" : "Check for updates", b, y + 60, delegate { if (u.Ready) u.InstallEverywhere(); else u.CheckAsync(); }, u.Ready);
            if (Updater.Before != "") { string t = sure == "undo" ? "Yes, every PC" : "Back to " + Updater.Before; ButtonAt(t, b + w - Measure(t, 13.5f, true) - 30, y + 60, delegate { if (sure != "undo") { sure = "undo"; return; } sure = ""; u.GoBackEverywhere(); }); }
            float fx = L, fy = H - 42; fx = LinkAt("Settings file", fx, fy, tray.OpenSettings); fx = LinkAt("Report a problem", fx, fy, eng.Report); fx = LinkAt("Show the tips again", fx, fy, delegate { cfg.Tips = true; cfg.Save(); Hide(); tray.OpenDesk(); }); fx = LinkAt("Restart", fx, fy, tray.Restart); LinkAt("Quit", fx, fy, tray.Quit);
        }

        // ---- Controls: the things you'd reach for a button or a phone for

        string sureAll = "";
        void Controls_(float y)
        {
            float w = (PW - 20) / 2, b = L + w + 20; Label_("Monitors", L, y); y += 28; Surface(R(L, y, PW, 116));
            Glyph("sun", L + 20, y + 20, 18, Theme.Muted); Text_("Brightness", R(L + 50, y + 10, 100, 38), 14, Theme.Text, true); Slider("bright", R(L + 160, y + 9, PW - 260, 40), eng.Bright / 100f, delegate(float v) { eng.Level(0x10, (int)Math.Round(v * 100)); }); Text_(eng.Bright + "%", R(L + PW - 84, y + 10, 64, 38), 14, Theme.Muted, false, TextFormatFlags.Right | TextFormatFlags.VerticalCenter); Rule(L + 20, y + 58, PW - 20);
            Text_("Contrast", R(L + 50, y + 68, 100, 38), 14, Theme.Text, true); Slider("contrast", R(L + 160, y + 67, PW - 260, 40), eng.Contrast / 100f, delegate(float v) { eng.Level(0x12, (int)Math.Round(v * 100)); }); Text_(eng.Contrast + "%", R(L + PW - 84, y + 68, 64, 38), 14, Theme.Muted, false, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            y += 130; int n = eng.Net.All().Count + 1; Label_("Every PC at once", L, y); Text_(n == 1 ? "Only this one is connected" : n + " PCs, this one included", R(W - 336, y, 300, 22), 13, Theme.Faint, false, TextFormatFlags.Right | TextFormatFlags.VerticalCenter); y += 28; string[] act = { "lock", "Lock", "sleep", "Sleep", "restart", "Restart", "off", "Shut down" }; float bw = (PW - 36) / 4;
            for (int i = 0; i < 4; i++) { string a = act[i * 2]; bool ask = i > 0; Button(sureAll == a ? "Press again" : act[i * 2 + 1], R(L + i * (bw + 12), y, bw, 44), delegate { if (ask && sureAll != a) { sureAll = a; return; } sureAll = ""; eng.Run(a); }, sureAll == a, true, "all" + a); }
            y += 58; Label_("Quick tools", L, y); y += 28; bw = (PW - 24) / 3;
            Action<int, string, string, string, Action> tool = delegate(int i, string g, string t, string k, Action a) { RectangleF r = R(L + i * (bw + 12), y, bw, 62); int st = Click_("tool" + i, r, a, 12); Box(r, Glide("to" + i, Theme.Panel, Theme.Raised, st > 0), 12, Theme.Line); Glyph(g, r.X + 18, r.Y + 22, 18, Theme.Text); Text_(t, R(r.X + 50, r.Y + 10, bw - 60, 22), 14, Theme.Text, true); Text_(k, R(r.X + 50, r.Y + 31, bw - 60, 20), 12.5f, Theme.Muted); };
            tool(0, "search", "Find anything", "Ctrl+Alt+F", delegate { Hide(); eng.ShowFind(); }); tool(1, "files", "Clipboard history", "Ctrl+Alt+V", delegate { Hide(); eng.ShowHistory(); }); tool(2, "screens", "Copy this screen", "Ctrl+Alt+S", delegate { Hide(); Later.Do(delegate { Thread.Sleep(350); eng.Do(Engine.Shot); }); });
            y += 76; Label_("Your phone", L, y); y += 28; Phone ph = tray.Phone; Surface(R(L, y, PW, cfg.PhoneOn ? 180 : 58)); Switch_(R(L, y, PW, 58), "Phone remote", cfg.PhoneOn && !ph.On ? "Port " + Phone.Port + " is in use by another program" : "Switch screens, dim, lock and wake from your phone's browser", cfg.PhoneOn, true, delegate { cfg.PhoneOn = !cfg.PhoneOn; ph.Set(cfg.PhoneOn); }, "phone");
            if (cfg.PhoneOn) { Rule(L + 20, y + 58, PW - 20); Text_("Open " + address(ph) + " on your phone and type", R(L + 20, y + 64, 420, 30), 13.5f, Theme.Text); Text_(ph.Code.Substring(0, 3) + " " + ph.Code.Substring(3), R(L + PW - 220, y + 62, 200, 34), 23, Theme.Text, true, TextFormatFlags.Right | TextFormatFlags.VerticalCenter); int c = 0; lock (cfg.Phones) foreach (string q in cfg.Phones.Values) if (!q.StartsWith(Phone.ShareOnly)) c++; Text_(c == 0 ? "Same Wi-Fi, or Tailscale on both. It works once." : c + (c == 1 ? " phone" : " phones") + " connected", R(L + 20, y + 94, 400, 26), 13, Theme.Muted); float half = PW / 3; Switch_(R(L, y + 122, half, 58), "Send files here", "Photos and links too", cfg.PhoneGives, true, delegate { cfg.PhoneGives = !cfg.PhoneGives; }, "phone_files"); Switch_(R(L + half, y + 122, half, 58), "Watch the screen", "A card says so", cfg.PhoneSees, true, delegate { cfg.PhoneSees = !cfg.PhoneSees; }, "phone_sees"); Switch_(R(L + 2 * half, y + 122, half, 58), "Type and click", "Over Tailscale only", cfg.PhoneTypes, true, delegate { cfg.PhoneTypes = !cfg.PhoneTypes; }, "phone_types"); Rule(L + 20, y + 122, PW - 20); if (c > 0) LinkAt("Forget them", L + PW - 100, y + 93, delegate { lock (cfg.Phones) cfg.Phones.Clear(); cfg.Save(); }); }
        }
        string addr = ""; int addrAt; string address(Phone p) { if (addr == "" || unchecked(Environment.TickCount - addrAt) > 15000) { addr = p.Address(); addrAt = Environment.TickCount; } return addr; }

        // ---- Automation

        List<string> programs; int nWhen, nHour = 22, nMin, nDays, nDo, nPc, nSlot; string nApp = "", nExe = "";
        static readonly string[] dayWords = { "every day", "weekdays", "weekends" };
        void Actions(List<string> said, List<string> cmd)
        {
            foreach (KeyValuePair<int, string> s in eng.SceneList()) { said.Add("show " + s.Value.Replace(" | ", " + ")); cmd.Add("layout " + s.Key); }
            foreach (int v in new int[] { 10, 25, 40, 55, 70, 85, 100 }) { said.Add("set brightness to " + v + "%"); cmd.Add("brightness " + v); } said.Add("lock every PC"); cmd.Add("lock"); said.Add("put every PC to sleep"); cmd.Add("sleep"); said.Add("lock this PC"); cmd.Add("lock " + cfg.Name);
        }
        string Said(string c) { List<string> a = new List<string>(), b = new List<string>(); Actions(a, b); int i = b.IndexOf(c); return i >= 0 ? a[i] : c; }
        void Automatic(float y)
        {
            if (programs == null) { programs = eng.OpenPrograms(); if (programs.Count > 0) { if (nApp == "") nApp = programs[0]; if (nExe == "") nExe = programs[0]; } }
            Label_("Do something by itself", L, y); if (!cfg.KeyboardHere) Text_("Times run on the PC with the keyboard", R(W - 336, y, 300, 22), 13, Theme.Faint, false, TextFormatFlags.Right | TextFormatFlags.VerticalCenter); y += 28; const float h = 46; List<Rule> rules = cfg.Rules; int show = Math.Min(rules.Count, 4); Surface(R(L, y, PW, show * h + 62));
            for (int i = 0; i < show; i++) { Rule q = rules[i]; Glyph(q.App == null ? "clock" : "grid", L + 20, y + 15, 16, Theme.Muted); Text_(q.Said() + ", " + Said(q.Do), R(L + 50, y, PW - 110, h), 14, Theme.Text); Gone_("ar" + i, L + PW - 46, y + 10, delegate { List<Rule> z = new List<Rule>(cfg.Rules); z.Remove(q); cfg.Rules = z; cfg.Save(); }); y += h; Rule(L + 20, y, PW - 20); }
            float x = L + 16; Menu_("w", R(x, y + 13, 130, 36), nWhen == 0 ? "At a time" : "When I open", new List<string> { "At a time", "When I open" }, delegate(int i) { nWhen = i; }); x += 138;
            if (nWhen == 0) { List<string> hh = new List<string>(), mm = new List<string>(); for (int i = 0; i < 24; i++) hh.Add(i.ToString("00")); for (int i = 0; i < 60; i += 5) mm.Add(i.ToString("00")); Menu_("h", R(x, y + 13, 66, 36), hh[nHour], hh, delegate(int i) { nHour = i; }); x += 70; Menu_("mi", R(x, y + 13, 66, 36), mm[nMin], mm, delegate(int i) { nMin = i; }); x += 74; Menu_("d", R(x, y + 13, 114, 36), dayWords[nDays], new List<string>(dayWords), delegate(int i) { nDays = i; }); x += 122; }
            else { Menu_("ap", R(x, y + 13, 258, 36), nApp == "" ? "Open the program first" : nApp, programs, delegate(int i) { nApp = programs[i]; }); x += 266; }
            List<string> said = new List<string>(), cmd = new List<string>(); Actions(said, cmd); nDo = Math.Min(nDo, said.Count - 1); float aw = L + PW - 16 - 66 - 8 - x; Menu_("do", R(x, y + 13, aw, 36), said[nDo], said, delegate(int i) { nDo = i; });
            Button("Add", R(L + PW - 82, y + 13, 66, 36), delegate { Rule q = new Rule(); q.When = nWhen == 0 ? "time " + nHour.ToString("00") + ":" + (nMin * 5).ToString("00") + (nDays == 0 ? "" : " " + dayWords[nDays]) : "app " + nApp; q.Do = cmd[nDo]; if (nWhen == 0) { TimeSpan t = new TimeSpan(nHour, nMin * 5, 0); if (DateTime.Now.TimeOfDay > t) q.Fired = DateTime.Now.ToString("yyyyMMdd"); } List<Rule> z = new List<Rule>(cfg.Rules); z.Add(q); cfg.Rules = z; cfg.Save(); }, true, (nWhen == 0 || nApp != "") && rules.Count < 4, "addrule"); y += 62 + 26;

            Label_("Open a program where you want it", L, y); y += 28; List<Spot> spots = cfg.Spots; show = Math.Min(spots.Count, 4); Surface(R(L, y, PW, show * h + 62));
            for (int i = 0; i < show; i++) { Spot q = spots[i]; Box(R(L + 24, y + 19, 8, 8), Theme.Pc(q.Pc), 4); Text_(q.Exe + " opens on " + q.Pc + (eng.IsFar(q.Pc) ? "" : ", " + eng.ScreenName(q.Slot).ToLowerInvariant()), R(L + 50, y, PW - 110, h), 14, Theme.Text); Gone_("sp" + i, L + PW - 46, y + 10, delegate { List<Spot> z = new List<Spot>(cfg.Spots); z.Remove(q); cfg.Spots = z; cfg.Save(); }); y += h; Rule(L + 20, y, PW - 20); }
            List<string> pcs = eng.PCs(); foreach (Peer p in eng.Far()) pcs.Add(p.Name); nPc = Math.Min(nPc, pcs.Count - 1); List<string> sc = new List<string>(); for (int i = 0; i < Math.Max(1, eng.CurrentLayout.Owners.Length); i++) sc.Add(eng.ScreenName(i)); nSlot = Math.Min(nSlot, sc.Count - 1); x = L + 16; float each = (PW - 32 - 66 - 24) / 3;
            Menu_("ex", R(x, y + 13, each, 36), nExe == "" ? "Open the program first" : nExe, programs, delegate(int i) { nExe = programs[i]; }); x += each + 8; Menu_("pc", R(x, y + 13, each, 36), "on " + pcs[nPc], pcs, delegate(int i) { nPc = i; }); x += each + 8; Menu_("sl", R(x, y + 13, each, 36), sc[nSlot], sc, delegate(int i) { nSlot = i; });
            Button("Add", R(L + PW - 82, y + 13, 66, 36), delegate { Spot q = new Spot(); q.Exe = nExe; q.Pc = pcs[nPc]; q.Slot = nSlot; List<Spot> z = new List<Spot>(cfg.Spots); z.RemoveAll(delegate(Spot o) { return Theme.Same(o.Exe, q.Exe); }); z.Add(q); cfg.Spots = z; cfg.Save(); }, true, nExe != "" && spots.Count < 4, "addspot"); y += 62 + 14;
            if (y < H - 60) Wrap("Lists the programs that are open right now. For anything more, the settings file takes any command, and so do scripts: DeskFlipHand.exe /do layout 2", R(L, y, PW, 40), 13, Theme.Muted);
        }
        void Gone_(string key, float x, float y, Action a) { int st = Click_(key, R(x, y, 26, 26), a); Glyph("x", x + 6, y + 6, 14, st > 0 ? Theme.Text : Theme.Muted); }

        // ---- Shortcuts

        void Shortcuts(float y)
        {
            string[] k = { "1 \u2013 9", "Go to a saved layout", "0", "Desk view", "Home", "Put every screen on the PC with the keyboard", "Page Up", "Next PC on the first screen (left or top)", "Page Down", "Next PC on the last screen (right or bottom)", "Enter", "Send this window to the other PC's screen, or back", "End", "Ctrl+Alt+Del on the PC you're using", "V", "Clipboard history", "N", "Notifications from your PCs", "F", "Find a window, program, file or copied text on any PC", "S", "Copy a picture of this screen", "` ~", "Hold it to see the other PC's screen, let go to be back", "M", "Mute your microphone on every PC, or unmute it", "O", "Open the link you copied on the other PC", "Space", "Say what you want, like \"dim the screens\"", "Drag", "Move a window from another PC, from anywhere in it" };
            Text_("Hold Ctrl and Alt, then press:", R(L, y - 6, PW, 24), 13.5f, Theme.Muted); y += 26; const float h = 31.5f; Surface(R(L, y, PW, k.Length / 2 * h));
            for (int i = 0; i < k.Length; i += 2) { float yy = y + i / 2 * h; if (i > 0) Rule(L + 20, yy, PW - 20); Cap(k[i], L + 20, yy + 2); Text_(k[i + 1], R(L + 130, yy, PW - 150, h), 14, Theme.Text); }
            Text_("The mouse works too: rest it on the top edge for the dock, or let go of a window mid-flick to throw it to the next screen.", R(L, y + k.Length / 2 * h + 14, PW, 24), 13, Theme.Muted);
        }

        // ---- Monitors

        class Found { public Mon M; public int Now = -1; public List<int> All = new List<int>(); public string Result = ""; }
        volatile List<Found> found = new List<Found>(); volatile bool busy;

        void Bg(Action a)
        {
            if (busy) return; busy = true; Invalidate();
            Later.Do(delegate { try { a(); } catch (Exception e) { note = "Error: " + e.Message; Log.Write("Monitors: " + e); } busy = false; try { BeginInvoke((Action)Invalidate); } catch { } });
        }
        void Scan()
        {
            Bg(delegate
            {
                List<Found> l = new List<Found>();
                foreach (Mon m in eng.Monitors.List()) { Found f = new Found(); f.M = m; f.Now = eng.Monitors.GetInput(m); if (f.Now >= 0) f.All = Inputs.FromCapabilities(eng.Monitors.Capabilities(m)); l.Add(f); }
                found = l;
            });
        }
        void Try(Found f, int code)
        {
            Bg(delegate
            {
                int back = f.Now; bool ok = eng.Monitors.SetInput(f.M, code); Thread.Sleep(6000); bool home = false;
                for (int i = 0; i < 4 && !home; i++) { eng.Monitors.SetInput(f.M, back); Thread.Sleep(1500); home = eng.Monitors.GetInput(f.M) == back; }
                f.Result = Inputs.Name(code) + ": " + (ok ? "switched" : "no reply") + (home ? ", and came back" : ". It didn't come back by itself, so the PC you switch to has to be running DeskFlip");
            });
        }

        void Monitors(float y)
        {
            Text_(busy ? "Talking to the monitors..." : "What this PC can see over its video cables.", R(L, y - 6, PW, 24), 13.5f, Theme.Muted); y += 30; int hidden = eng.HiddenDropped(), i = 0;
            foreach (Found f in found)
            {
                Found ff = f; i++; bool more = f.Now >= 0 && f.All.Count > 1; float h = more ? 128 : 78; if (y + h > H - 110) break; Surface(R(L, y, PW, h));
                Box(R(L + 18, y + 20, 38, 38), Theme.Raised, 11); Glyph(f.Now < 0 ? "pc" : "plug", L + 28, y + 30, 18, f.Now < 0 ? Theme.Warn : Theme.Text);
                Text_(f.M.Model == "" ? "Monitor " + i : f.M.Model, R(L + 74, y + 16, PW - 260, 24), 15, Theme.Text, true); Text_(f.M.Bounds.Width + " \u00D7 " + f.M.Bounds.Height, R(L + PW - 220, y + 16, 200, 24), 13, Theme.Faint, false, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
                if (f.Now < 0) Text_("Didn't answer. Turn on DDC/CI in its own menu, or bring this PC on screen first.", R(L + 74, y + 39, PW - 94, 22), 13, Theme.Warn); else Text_("This PC is on " + Inputs.Name(f.Now) + "." + (f.Result == "" ? "" : "  " + f.Result + "."), R(L + 74, y + 39, PW - 94, 22), 13, Theme.Muted);
                if (more) { float x = L + 74; Text_("Try for 6 seconds", R(x, y + 74, 116, 36), 13, Theme.Faint); x += 116; foreach (int c in f.All) if (c != f.Now && x < W - 170) { int cc = c; x = ButtonAt(Inputs.Name(c), x, y + 74, delegate { Try(ff, cc); }, false, !busy, "try" + i + "-" + c); } }
                y += h + 12;
            }
            if (!busy && found.Count == 0) { Text_("No monitors found.", R(L, y, 500, 24), 14, Theme.Warn); y += 30; }
            if (hidden > 0 && y < H - 110) Wrap("Windows forgets a monitor while it shows another PC, so the other PC's windows have less room to work in. An HDMI dummy plug on that PC fixes it.", R(L, y, PW, 40), 13, Theme.Muted);
            float bx = L; y = H - 62;
            bx = ButtonAt("Learn inputs", bx, y, delegate { Bg(delegate { note = eng.LearnInputs(); }); }, false, !busy); bx = ButtonAt("Check again", bx, y, Scan, false, !busy);
            bx = ButtonAt("Copy report", bx, y, delegate { try { Clipboard.SetText(Report()); note = "Report copied."; } catch { note = "The clipboard is busy. Try again."; } });
            Text_(note == "" ? "Learn inputs works while this PC is on screen." : note, R(bx + 6, y, W - bx - 42, 36), 13, Theme.Muted);
        }

        public string Report()
        {
            StringBuilder b = new StringBuilder(); Layout l = eng.CurrentLayout;
            b.AppendLine("DeskFlip " + Application.ProductVersion + " on " + cfg.Name + ", " + Environment.OSVersion);
            b.AppendLine("keyboard here: " + cfg.KeyboardHere + ", in use: " + eng.Focus + ", share input: " + cfg.ShareInput + ", windows: " + cfg.ShareWindows + ", hotkey: " + cfg.Hotkey);
            b.AppendLine("tailscale: " + Tail.State + ", " + Tail.Mine().Count + " other PCs, drag helper: " + (eng.Hands != null && eng.Hands.Working)); b.AppendLine("this PC's inputs: " + Wire.Join(cfg.Wires));
            foreach (Peer p in eng.Net.All()) b.AppendLine("connected: " + p.Name + (p.KeyboardHere ? " (keyboard)" : "") + (p.Tail ? " (tailscale)" : "") + (eng.IsFar(p.Name) ? " (far)" : "") + " v" + p.App + ", inputs " + Wire.Join(p.Wires));
            for (int i = 0; i < l.Rects.Length; i++) b.AppendLine("windows monitor " + i + ": " + l.Rects[i] + " slot " + l.SlotOf[i]);
            b.AppendLine("owners: " + string.Join(", ", l.Owners));
            foreach (Found f in found) b.AppendLine("monitor: " + f.M.Model + " id " + f.M.Serial + " input " + f.Now + " lists " + string.Join(",", f.All.ConvertAll<string>(delegate(int x) { return x.ToString(); }).ToArray()) + " " + f.Result);
            foreach (KeyValuePair<int, string> s in eng.SceneList()) b.AppendLine("layout " + s.Key + ": " + s.Value);
            try { string[] t = System.IO.File.ReadAllLines(Log.FilePath); b.AppendLine("--- log"); for (int i = Math.Max(0, t.Length - 60); i < t.Length; i++) b.AppendLine(t[i]); } catch { }
            return b.ToString();
        }
    }

    // First run. Two questions; everything else sorts itself out.
    class SetupForm : Canvas
    {
        public Config Result;
        readonly TextBox name = new TextBox(), code = new TextBox();
        bool keyboard = true, askCode; string error = ""; readonly Config old;

        public SetupForm(Config prev) : base(560, 560)
        {
            old = prev; Text = "Set up DeskFlip"; TopMost = true; Field(name, 132, 17); Field(code, 452, 17); code.Visible = false;
            name.Text = prev != null && prev.Name != "" ? prev.Name : Config.CleanName(Environment.MachineName); name.MaxLength = 24; name.TabIndex = 0; code.TabIndex = 1; code.CharacterCasing = CharacterCasing.Upper;
            Shown += delegate { Activate(); name.Focus(); name.SelectAll(); };
            Later.Do(delegate { Tail.Refresh(); try { BeginInvoke((Action)Invalidate); } catch { } });
        }
        void Field(TextBox t, float y, float size)
        {
            t.BorderStyle = BorderStyle.None; t.BackColor = Theme.Panel; t.ForeColor = Theme.Text; t.Font = F(size);
            t.Location = new Point((int)(46 * K), (int)(y * K)); t.Width = (int)(468 * K); Controls.Add(t);
        }
        void Choice(string key, float x, float y, float w, string t, string d, bool on, Action a)
        {
            RectangleF r = R(x, y, w, 74); int st = Click_(key, r, a);
            Box(r, on ? Theme.Raised : Glide("c" + key, Theme.Back, Theme.Panel, st > 0), 12, on ? Theme.Text : Theme.Line, on ? 1.6f : 1);
            Text_(t, R(x + 14, y + 12, w - 28, 24), 15, Theme.Text, true); Text_(d, R(x + 14, y + 38, w - 28, 20), 13, Theme.Muted);
        }
        protected override void Paint_()
        {
            Text_("Welcome to DeskFlip", R(32, 24, 480, 36), 25, Theme.Text, true); Text_("Use all your PCs as if they were one.", R(32, 60, 480, 22), 14, Theme.Muted);
            Text_("What do you call this PC?", R(32, 94, 480, 22), 15, Theme.Text, true); Box(R(32, 122, 496, 46), Theme.Panel, 10, Theme.Line);
            Text_("Where are the keyboard and mouse you'll use?", R(32, 188, 480, 22), 15, Theme.Text, true);
            Choice("a", 32, 218, 242, "This PC", "Plugged in right here", keyboard, delegate { keyboard = true; });
            Choice("b", 286, 218, 242, "Another PC", "This one joins in", !keyboard, delegate { keyboard = false; });
            Text_("Connecting to your other PCs", R(32, 316, 480, 22), 15, Theme.Text, true);
            Wrap(Tail.Up ? "Tailscale is on, signed in as " + Tail.Account + ". Your other PCs on that account connect by themselves, wherever they are." : "PCs on this network connect with a pairing code. If you use Tailscale, they connect by themselves instead, wherever they are.", R(32, 342, 496, 44), 13, Theme.Muted);
            if (!askCode) ButtonAt("I have a pairing code", 32, 396, delegate { askCode = true; code.Visible = true; code.Focus(); });
            else { Text_("The code from your first PC", R(32, 412, 480, 22), 13, Theme.Muted); Box(R(32, 442, 496, 46), Theme.Panel, 10, Theme.Line); }
            if (error != "") Text_(error, R(32, 488, 496, 20), 13, Theme.Warn);
            Button("Start using DeskFlip", R(32, 508, 496, 42), Done, true);
        }
        protected override bool ProcessCmdKey(ref Message m, Keys k) { if (k == Keys.Enter) { Done(); return true; } return base.ProcessCmdKey(ref m, k); }

        void Done()
        {
            string n = Config.CleanName(name.Text), c = Config.NormalizeCode(code.Text);
            error = n == "" ? "Give this PC a name first." : c != "" && c.Length != 20 ? "The pairing code has 20 letters and numbers. That's " + c.Length + "." : !keyboard && c == "" && !Tail.Up ? "Without Tailscale, this PC needs the pairing code from your first one." : "";
            if (error != "") { if (!askCode && error.StartsWith("Without")) { askCode = true; code.Visible = true; } Invalidate(); return; }
            Config r = old ?? new Config();
            r.Name = n; r.PairingCode = c != "" ? c : Config.NormalizeCode(Config.NewPairingCode()); r.KeyboardHere = keyboard;
            if (r.Scenes.Count == 0) r.Scenes[1] = n; r.IdentityKey = r.IdentityKey == "" ? Identity.Create(2048) : r.IdentityKey;
            r.Save(); Result = r; DialogResult = DialogResult.OK;
        }
    }

    // Brief label at the bottom of each screen this PC owns. Never takes focus or clicks.
    class HudForm : Form
    {
        readonly string title, detail; readonly bool warn; readonly string[] owners;
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        readonly float k; readonly DateTime t0 = DateTime.UtcNow; readonly int left;

        public HudForm(Rectangle screen, string t, string d, bool w, string[] own)
        {
            title = t; detail = d; warn = w; owners = w ? new string[0] : own;
            k = Math.Max(1f, screen.Height / 1080f);
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None; BackColor = Theme.Side; DoubleBuffered = true; Opacity = 0;
            left = (int)((26 + (owners.Length > 0 ? owners.Length * 44 + 14 : 0)) * k);
            using (Font a = Big()) using (Font b = Small())
            {
                Size s1 = TextRenderer.MeasureText(title, a), s2 = TextRenderer.MeasureText(detail, b);
                Size = new Size(Math.Min(screen.Width - 40, Math.Max(s1.Width, s2.Width) + left + (int)(26 * k)), s1.Height + s2.Height + (int)(34 * k));
            }
            Location = new Point(screen.Left + (screen.Width - Width) / 2, screen.Bottom - Height - (int)(110 * k));
            Theme.Float(this, 14 * k);
            timer.Interval = 15; timer.Tick += Step; timer.Start();
        }
        Font Big() { return Theme.Font(21 * k, true, true); }
        Font Small() { return Theme.Font(14.5f * k, false, false); }

        // Monitors take a second or two to show a new input, so this stays up a while.
        void Step(object s, EventArgs e)
        {
            double t = (DateTime.UtcNow - t0).TotalSeconds, life = warn ? 5.5 : 3.2;
            if (t > life) { timer.Stop(); Close(); return; }
            Opacity = 0.97 * Math.Min(1, Math.Min(t / 0.12, (life - t) / 0.3));
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        { get { CreateParams c = base.CreateParams; c.ExStyle |= 0x08000000 | 0x80 | 0x20 | 0x8; return c; } }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            for (int i = 0; i < owners.Length; i++)
                using (GraphicsPath p = Theme.Round(new RectangleF((26 + i * 44) * k, Height / 2f - 12.5f * k, 40 * k, 25 * k), 4 * k)) using (SolidBrush b = new SolidBrush(Theme.Pc(owners[i]))) g.FillPath(b, p);
            using (Font f = Big()) using (Font s = Small())
            {
                int y = (int)(15 * k);
                TextRenderer.DrawText(g, title, f, new Point(left, y), warn ? Theme.Warn : Theme.Text, TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g, detail, s, new Point(left + (int)(2 * k), y + TextRenderer.MeasureText(title, f).Height), Theme.Muted, TextFormatFlags.NoPrefix);
            }
        }
        protected override void Dispose(bool d) { if (d) timer.Dispose(); base.Dispose(d); }
    }

    class DarkMenu : ToolStripProfessionalRenderer
    {
        class C : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground { get { return Theme.Panel; } }
            public override Color MenuBorder { get { return Theme.Line; } }
            public override Color MenuItemBorder { get { return Theme.Raised; } }
            public override Color MenuItemSelected { get { return Theme.Raised; } }
            public override Color ImageMarginGradientBegin { get { return Theme.Panel; } }
            public override Color ImageMarginGradientMiddle { get { return Theme.Panel; } }
            public override Color ImageMarginGradientEnd { get { return Theme.Panel; } }
            public override Color SeparatorDark { get { return Theme.Line; } }
            public override Color SeparatorLight { get { return Theme.Panel; } }
        }
        public DarkMenu() : base(new C()) { RoundedEdges = false; }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) { e.TextColor = e.Item.Enabled ? Theme.Text : Theme.Muted; base.OnRenderItemText(e); }
    }
}
