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
        public static readonly Color Back = Color.FromArgb(27, 28, 33), Panel = Color.FromArgb(38, 40, 47), Raised = Color.FromArgb(52, 55, 64), Line = Color.FromArgb(62, 66, 76);
        public static readonly Color Text = Color.FromArgb(238, 239, 242), Muted = Color.FromArgb(166, 171, 182), Warn = Color.FromArgb(240, 178, 84);
        // One colour per PC, the same everywhere in the app.
        static readonly Color[] pcs = { Color.FromArgb(98, 160, 245), Color.FromArgb(236, 158, 84), Color.FromArgb(173, 142, 240), Color.FromArgb(84, 194, 168), Color.FromArgb(236, 122, 150) };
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
        public static Font Font(string f, float px)
        {
            try { return new Font(f, px, GraphicsUnit.Pixel); }
            catch { return new Font(SystemFonts.MessageBoxFont.FontFamily, px, GraphicsUnit.Pixel); }
        }
        public static GraphicsPath Round(RectangleF r, float rad)
        {
            GraphicsPath g = new GraphicsPath(); float d = Math.Max(1, Math.Min(rad * 2, Math.Min(r.Width, r.Height)));
            g.AddArc(r.X, r.Y, d, d, 180, 90); g.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            g.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); g.AddArc(r.X, r.Bottom - d, d, d, 90, 90); g.CloseFigure();
            return g;
        }
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int n);
        public static void DarkFrame(IntPtr h) { try { int on = 1; DwmSetWindowAttribute(h, 20, ref on, 4); } catch { } }
    }

    // A form that draws its own controls. Coordinates are in 96-dpi units and scale with the screen.
    abstract class Canvas : Form
    {
        class Hit { public RectangleF R; public Action Do; public string Key; }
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
            Theme.DarkFrame(Handle);
        }
        protected abstract void Paint_();

        protected Font F(float size, bool bold = false)
        {
            string k = size + (bold ? "b" : ""); Font f;
            if (!fonts.TryGetValue(k, out f)) fonts[k] = f = Theme.Font(bold ? "Segoe UI Semibold" : "Segoe UI", size * K);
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
            int st = enabled ? Click_(key ?? s, r, a) : 0;
            Color b = primary && enabled ? Theme.Text : Theme.Raised;
            b = st == 1 ? Theme.Mix(b, primary ? Theme.Muted : Theme.Text, .13) : st == 2 ? Theme.Mix(b, Color.Black, .2) : b;
            Box(r, enabled ? b : Theme.Panel, 8);
            Text_(s, r, 14, !enabled ? Theme.Mix(Theme.Muted, Theme.Back, .4) : primary ? Theme.Back : Theme.Text, true, Mid);
        }
        protected float ButtonAt(string s, float x, float y, Action a, bool primary = false, bool enabled = true, string key = null)
        { float w = Measure(s, 14, true) + 28; Button(s, R(x, y, w, 36), a, primary, enabled, key); return x + w + 10; }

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
            G = g; G.SmoothingMode = SmoothingMode.AntiAlias; G.Clear(BackColor); hits.Clear();
            try { Paint_(); } catch (Exception x) { Log.Write("Paint: " + x); }
        }
        string At(Point p) { for (int i = hits.Count - 1; i >= 0; i--) if (hits[i].R.Contains(p)) return hits[i].Key; return ""; }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e); string h = At(e.Location);
            if (h != hover) { hover = h; Cursor = h == "" ? Cursors.Default : Cursors.Hand; Invalidate(); }
        }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (hover != "") { hover = ""; Invalidate(); } }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { pressed = At(e.Location); showFocus = false; Invalidate(); } }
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
        protected override void Dispose(bool d) { if (d) foreach (Font f in fonts.Values) f.Dispose(); base.Dispose(d); }
    }

    class MainWindow : Canvas
    {
        readonly Engine eng; readonly Config cfg; readonly Tray tray;
        int tab; string[] want; bool saving, showCode; string note = "";
        static readonly string[] tabs = { "Screens", "PCs", "Settings", "Monitors" };

        public MainWindow(Engine e, Tray t) : base(900, 660)
        {
            eng = e; cfg = e.Cfg; tray = t; Text = "DeskFlip"; KeyPreview = true; Icon = t.AppIcon;
        }

        public void Open(int page)
        {
            tab = page; want = null; saving = false; note = ""; showCode = false; ResetFocus();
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
            if (page == 3) Scan();
        }
        public void Changed() { if (Visible) Invalidate(); }
        protected override void OnFormClosing(FormClosingEventArgs e) { if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); return; } base.OnFormClosing(e); }

        protected override bool ProcessCmdKey(ref Message m, Keys k)
        {
            if (k == Keys.Escape) { if (saving) { saving = false; Invalidate(); } else Hide(); return true; }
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
        void Number(int n)
        {
            if (saving) { eng.SaveScene(n, string.Join(" | ", Want())); saving = false; Invalidate(); return; }
            foreach (KeyValuePair<int, string> s in eng.SceneList()) if (s.Key == n) { Hide(); eng.Do(n); return; }
        }

        protected override void Paint_()
        {
            List<string> all = eng.PCs(); foreach (string p in cfg.KnownPeers.Keys) all.Add(p); foreach (Peer p in eng.Net.All()) all.Add(p.Name); Theme.Know(all);
            float x = 28;
            for (int i = 0; i < tabs.Length; i++)
            {
                int n = i; float w = Measure(tabs[i], 15, true) + 28; RectangleF r = R(x, 18, w, 36);
                int st = Click_("tab" + i, r, delegate { Open(n); });
                if (tab == i) Box(r, Theme.Raised); else if (st > 0) Box(r, Theme.Panel);
                Text_(tabs[i], r, 15, tab == i ? Theme.Text : Theme.Muted, true, Mid); x += w + 4;
            }
            { RectangleF r = R(W - 28 - 122, 18, 122, 36); Button("Desk view", r, delegate { Hide(); tray.OpenDesk(); }, true); }
            int on = eng.Net.All().Count;
            Text_(on == 0 ? "No other PCs connected" : on + (on == 1 ? " PC" : " PCs") + " connected", R(W - 480, 18, 316, 36), 13, on == 0 ? Theme.Warn : Theme.Muted, false, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            float y = 76;
            string other = eng.OtherKeyboard();
            if (other != null)
            {
                Box(R(28, y, W - 56, 112), Theme.Mix(Theme.Panel, Theme.Warn, .12), 10, Theme.Warn);
                Text_("Which PC is your keyboard plugged into?", R(46, y + 10, 500, 24), 15, Theme.Text, true);
                Text_("Both PCs say it's them, so neither will take input from the other.", R(46, y + 32, 700, 20), 13, Theme.Muted);
                float bx = ButtonAt(cfg.Name + " (this PC)", 46, y + 62, delegate { tray.KeyboardIsHere(true); });
                ButtonAt(other, bx, y + 62, delegate { tray.KeyboardIsHere(false); });
                y += 126;
            }
            if (tab == 0) Screens(y); else if (tab == 1) Computers(y); else if (tab == 2) Options(y); else Monitors(y);
        }

        // ---- Screens

        void Screens(float y)
        {
            string[] w = Want(); List<string> pcs = eng.PCs();
            if (w.Length == 0)
            {
                Text_("DeskFlip doesn't know your monitors yet", R(28, y + 60, W - 56, 30), 20, Theme.Text, true, Mid);
                Text_("With this PC showing on them, open the Monitors page and choose Learn inputs.", R(28, y + 94, W - 56, 24), 14, Theme.Muted, false, Mid);
                Button("Open Monitors", R(W / 2 - 75, y + 136, 150, 36), delegate { Open(3); }, true); return;
            }
            bool tight = y > 100;
            float mw = Math.Min(w.Length == 1 ? 360 : 300, (W - 56 - 20 * (w.Length - 1)) / w.Length), mh = mw * (tight ? .34f : .5625f), x0 = (W - (mw * w.Length + 20 * (w.Length - 1))) / 2;
            for (int i = 0; i < w.Length; i++)
            {
                int n = i; float x = x0 + i * (mw + 20); RectangleF r = R(x, y, mw, mh); Color c = Theme.Pc(w[i]);
                int st = Click_("mon" + i, r, delegate { string[] v = Want(); int at = pcs.FindIndex(delegate(string p) { return Theme.Same(p, v[n]); }); v[n] = pcs[(at + 1) % pcs.Count]; }, 10);
                Box(r, Theme.Mix(Theme.Panel, c, st > 0 ? .34 : .26), 10, c, 2);
                Text_(w[i], R(x + 8, y + mh / 2 - 26, mw - 16, 34), 24, Theme.Text, true, Mid);
                Text_(Theme.Same(w[i], Live()[i]) ? "On screen now" : "Now showing " + Live()[i], R(x + 8, y + mh / 2 + 8, mw - 16, 20), 13, Theme.Mix(Theme.Muted, Theme.Text, .4), false, Mid);
                float cx = x, cw = (mw - 6 * (pcs.Count - 1)) / pcs.Count;
                foreach (string pc in pcs)
                {
                    string name = pc; bool sel = Theme.Same(pc, w[i]); RectangleF q = R(cx, y + mh + 10, cw, 34); Color pcol = Theme.Pc(pc);
                    int s2 = Click_("chip" + i + pc, q, delegate { Want()[n] = name; });
                    Box(q, sel ? pcol : s2 > 0 ? Theme.Raised : Theme.Panel, 8);
                    Text_(pc, q, 14, sel ? Theme.Back : Theme.Text, true, Mid); cx += cw + 6;
                }
            }
            y += mh + 60;
            bool diff = Differs();
            Button("Switch", R(W / 2 - 155, y, 150, 40), Switch, true, diff);
            Button(saving ? "Cancel" : "Save layout", R(W / 2 + 5, y, 150, 40), delegate { saving = !saving; }, false, true, "save");
            y += 58;
            Text_(saving ? "Pick a number for this layout" : "Saved layouts", R(28, y, 400, 24), 15, saving ? Theme.Warn : Theme.Text, true);
            Text_("Ctrl+Alt+number, or click", R(W - 328, y, 300, 24), 13, Theme.Muted, false, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            y += 34;
            Dictionary<int, string> have = new Dictionary<int, string>(); foreach (KeyValuePair<int, string> s in eng.SceneList()) have[s.Key] = s.Value;
            float bw = (W - 56 - 24) / 3, bh = tight ? 38 : 48;
            for (int i = 1; i <= 9; i++)
            {
                int n = i; RectangleF r = R(28 + (i - 1) % 3 * (bw + 12), y + (i - 1) / 3 * (bh + 10), bw, bh); string spec; bool has = have.TryGetValue(i, out spec);
                int st = has || saving ? Click_("scene" + i, r, delegate { Number(n); }) : 0;
                Box(r, st > 0 ? Theme.Raised : has ? Theme.Panel : Theme.Back, 8, has ? (Color?)null : Theme.Line);
                Text_(i.ToString(), R(r.X + 14, r.Y, 20, bh), 15, has ? Theme.Muted : Theme.Line, true);
                if (!has) { if (saving) Text_("Save here", R(r.X + 40, r.Y, 150, bh), 14, Theme.Muted); continue; }
                string[] who = spec.Split('|'); for (int j = 0; j < who.Length; j++) who[j] = who[j].Trim();
                string[] show = who; if (who.Length == 1) { show = new string[w.Length]; for (int j = 0; j < show.Length; j++) show[j] = who[0]; }
                Desk(R(r.X + 40, r.Y + bh / 2 - 9, 50, 18), show);
                Text_(who.Length == 1 ? who[0] : string.Join(" + ", who), R(r.X + 102, r.Y, bw - 140, bh), 14, Theme.Text, true);
                if (!saving) { RectangleF d = R(r.Right - 34, r.Y + bh / 2 - 13, 26, 26); int s3 = Click_("del" + i, d, delegate { eng.SaveScene(n, ""); }); Text_("\u00D7", d, 18, s3 > 0 ? Theme.Text : Theme.Mix(Theme.Muted, Theme.Panel, .4), false, Mid); }
            }
        }

        // ---- PCs

        void Computers(float y)
        {
            List<string> names = new List<string>(); names.Add(cfg.Name);
            foreach (Peer p in eng.Net.All()) names.Add(p.Name);
            foreach (string k in cfg.KnownPeers.Keys) if (!names.Exists(delegate(string x) { return Theme.Same(x, k); })) names.Add(k);
            string host = eng.HostName();
            foreach (string n in names)
            {
                if (y > H - 190) break;
                bool me = Theme.Same(n, cfg.Name); Peer p = me ? null : eng.Net.Find(n); bool up = me || p != null;
                Box(R(28, y, W - 56, 68), Theme.Panel, 10); Box(R(44, y + 14, 6, 40), up ? Theme.Pc(n) : Theme.Line, 3);
                Text_(n + (me ? "  (this PC)" : ""), R(64, y + 10, 400, 26), 17, Theme.Text, true);
                List<string> d = new List<string>(); foreach (Wire w in eng.WiresOf(n)) d.Add(Inputs.Name(w.Code));
                string s = !up ? "Offline" : !me && eng.IsFar(n) ? (p.Tail ? "Connected over Tailscale" : "On your network") + ". Its screens, windows and apps are in Desk view and the dock." : d.Count == 0 ? "Inputs not learned yet" : string.Join(" and ", d.ToArray());
                if (Theme.Same(n, host)) s = "Keyboard and mouse plugged in here.  " + s;
                Text_(s, R(64, y + 36, 560, 20), 13, up && d.Count == 0 && (me || !eng.IsFar(n)) ? Theme.Warn : Theme.Muted);
                if (me && !cfg.KeyboardHere) ButtonAt("My keyboard is plugged in here", W - 44 - Measure("My keyboard is plugged in here", 14, true) - 28, y + 16, delegate { tray.KeyboardIsHere(true); });
                y += 80;
            }
            y += 10;
            Text_("Add another PC", R(28, y, 400, 24), 15, Theme.Text, true);
            Wrap(Tail.Up && cfg.UseTailscale ? "Install DeskFlip on it and sign it in to Tailscale as " + Tail.Account + ". It shows up by itself, from anywhere. On the same network without Tailscale, use this pairing code. Treat it like a password." : "Install DeskFlip on it, then enter this pairing code. Treat it like a password: with it, someone on your network could control these PCs. With Tailscale on both PCs, no code is needed and distance doesn't matter.", R(28, y + 28, W - 56, 44), 13, Theme.Muted);
            y += 74;
            string c = Config.Grouped(cfg.PairingCode);
            Box(R(28, y, 330, 40), Theme.Panel, 8);
            Text_(showCode ? c : "\u2022\u2022\u2022\u2022\u2022  \u2022\u2022\u2022\u2022\u2022  \u2022\u2022\u2022\u2022\u2022  \u2022\u2022\u2022\u2022\u2022", R(44, y, 300, 40), 16, Theme.Text, true);
            ButtonAt(showCode ? "Hide" : "Show", 370, y + 2, delegate { showCode = !showCode; }, false, true, "code");
        }

        // ---- Settings

        void Toggle(int n, float top, string t, string d, bool on, Action flip)
        {
            float w = (W - 56 - 12) / 2, x = 28 + n % 2 * (w + 12), y = top + n / 2 * 70; RectangleF r = R(x, y, w, 62); int st = Click_(t, r, delegate { flip(); cfg.Save(); });
            Box(r, st > 0 ? Theme.Raised : Theme.Panel, 8);
            Text_(t, R(x + 14, y + 9, w - 84, 22), 15, Theme.Text, true); Text_(d, R(x + 14, y + 32, w - 80, 20), 12.5f, Theme.Muted);
            RectangleF s = R(r.Right - 58, y + 19, 44, 24); Box(s, on ? Theme.Text : Theme.Line, 12);
            Box(R(on ? s.Right - 21 : s.X + 3, s.Y + 3, 18, 18), on ? Theme.Back : Theme.Muted, 9);
        }
        string unlockNote = "";
        void FlipUnlock()
        {
            if (unlockNote == "One moment...") return; bool off = Secure.Installed; unlockNote = "One moment...";
            ThreadPool.QueueUserWorkItem(delegate { string e = ""; try { if (off) Secure.Disable(); else e = Secure.Enable(); } catch (Exception x) { e = x.Message; } unlockNote = e; if (e != "") Log.Write("Unlock: " + e); try { BeginInvoke((Action)Invalidate); } catch { } });
        }
        void Options(float y)
        {
            Toggle(0, y, "Move the mouse between PCs", "Push the pointer across the gap", cfg.CrossEdges, delegate { cfg.CrossEdges = !cfg.CrossEdges; });
            Toggle(1, y, "Share windows and apps", "Use one PC's programs on another", cfg.ShareWindows, delegate { cfg.ShareWindows = !cfg.ShareWindows; });
            Toggle(2, y, "Share the clipboard", "Password managers are skipped", cfg.ShareClipboard, delegate { cfg.ShareClipboard = !cfg.ShareClipboard; });
            Toggle(3, y, "Drag and copy files", "Up to " + cfg.MaxFileMB + " MB at a time", cfg.ShareFiles, delegate { cfg.ShareFiles = !cfg.ShareFiles; });
            Toggle(4, y, "Tailscale", !cfg.UseTailscale ? "Off" : Tail.Up ? "Signed in as " + Tail.Account : Tail.State, cfg.UseTailscale, delegate { cfg.UseTailscale = !cfg.UseTailscale; });
            Toggle(5, y, "Dock", "Rest the mouse on the top edge", cfg.Dock, delegate { cfg.Dock = !cfg.Dock; });
            Toggle(6, y, "Bring stranded windows along", "When this PC gives up a screen", cfg.BringWindows, delegate { cfg.BringWindows = !cfg.BringWindows; });
            Toggle(7, y, "Update by itself", "While nobody is using the PC", cfg.AutoUpdate, delegate { cfg.AutoUpdate = !cfg.AutoUpdate; });
            Toggle(8, y, "Keep my PCs awake together", "While you're using any of them", cfg.KeepAwake, delegate { cfg.KeepAwake = !cfg.KeepAwake; });
            Toggle(9, y, "Unlock from other PCs", unlockNote != "" ? unlockNote : Secure.Installed ? Secure.Ready ? "On. Ctrl+Alt+End is Ctrl+Alt+Del" : "Starting..." : "Adds a Windows service on this PC", Secure.Installed, FlipUnlock);
            y += 5 * 70 + 6;
            Text_("Version " + Updater.Version, R(28, y, 160, 36), 15, Theme.Text, true); Updater u = tray.Updates;
            float bx = ButtonAt(u.Ready ? "Update every PC" : "Check for updates", 160, y, delegate { if (u.Ready) u.InstallEverywhere(); else u.CheckAsync(); }, u.Ready); Text_(u.Note, R(bx + 4, y, W - bx - 32, 36), 13, Theme.Muted);
            y += 40;
            Text_("Shortcuts, with Ctrl+Alt held", R(28, y, 400, 24), 15, Theme.Text, true); y += 25;
            string[] k = { "1 to 9", "Saved layouts", "0", "Desk view", "Home", "All screens to the keyboard PC", "Page Up", "Left screen: next PC", "Page Down", "Right screen: next PC", "Enter", "Send window across, or back", "End", "Ctrl+Alt+Del on the PC you're using" };
            for (int i = 0; i < k.Length; i += 2) { float x = 28 + i / 2 % 2 * 420, yy = y + i / 4 * 22; Text_(k[i], R(x, yy, 90, 22), 13, Theme.Text, true); Text_(k[i + 1], R(x + 92, yy, 320, 22), 13, Theme.Muted); }
            y = H - 50; bx = 28;
            bx = ButtonAt("Settings file", bx, y, tray.OpenSettings); bx = ButtonAt("Log", bx, y, tray.OpenLog); bx = ButtonAt("Show the tips again", bx, y, delegate { cfg.Tips = true; cfg.Save(); Hide(); tray.OpenDesk(); }); bx = ButtonAt("Restart", bx, y, tray.Restart); ButtonAt("Quit", bx, y, tray.Quit);
        }

        // ---- Monitors

        class Found { public Mon M; public int Now = -1; public List<int> All = new List<int>(); public string Result = ""; }
        volatile List<Found> found = new List<Found>(); volatile bool busy;

        void Bg(Action a)
        {
            if (busy) return; busy = true; Invalidate();
            ThreadPool.QueueUserWorkItem(delegate { try { a(); } catch (Exception e) { note = "Error: " + e.Message; Log.Write("Monitors: " + e); } busy = false; try { BeginInvoke((Action)Invalidate); } catch { } });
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
            Text_(busy ? "Talking to the monitors..." : "What this PC can see", R(28, y, 500, 26), 17, Theme.Text, true); y += 36;
            int hidden = eng.HiddenDropped();
            int i = 0;
            foreach (Found f in found)
            {
                Found ff = f; i++; if (y > H - 170) break;
                Box(R(28, y, W - 56, 118), Theme.Panel, 10);
                Text_(i + "   " + (f.M.Model == "" ? "Unknown model" : f.M.Model), R(44, y + 10, 420, 26), 17, Theme.Text, true);
                Text_(f.M.Bounds.Width + " x " + f.M.Bounds.Height, R(W - 244, y + 10, 200, 26), 13, Theme.Muted, false, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
                if (f.Now < 0) Text_("Didn't answer. Turn on DDC/CI in the monitor's own menu, or bring this PC on screen first.", R(44, y + 38, W - 100, 22), 13, Theme.Warn);
                else Text_("Answers. This PC is on " + Inputs.Name(f.Now) + "." + (f.Result == "" ? "" : "  " + f.Result + "."), R(44, y + 38, W - 100, 22), 13, Theme.Muted);
                float x = 44;
                if (f.Now >= 0 && f.All.Count > 1)
                {
                    Text_("Try for 6 seconds", R(x, y + 70, 120, 36), 13, Theme.Muted); x += 122;
                    foreach (int c in f.All) if (c != f.Now && x < W - 180) { int cc = c; x = ButtonAt(Inputs.Name(c), x, y + 70, delegate { Try(ff, cc); }, false, !busy, "try" + i + "-" + c); }
                }
                y += 130;
            }
            if (!busy && found.Count == 0) { Text_("No monitors found.", R(28, y, 500, 24), 14, Theme.Warn); y += 30; }
            if (hidden > 0 && y < H - 110) { Wrap("Windows forgets a monitor while it shows another PC, so the other PC's windows have less room to work in. An HDMI dummy plug on that PC fixes it.", R(28, y, W - 56, 40), 13, Theme.Muted); }
            float bx = 28; y = H - 54;
            bx = ButtonAt("Learn inputs", bx, y, delegate { Bg(delegate { note = eng.LearnInputs(); }); }, true, !busy);
            bx = ButtonAt("Check again", bx, y, Scan, false, !busy);
            bx = ButtonAt("Copy report", bx, y, delegate { try { Clipboard.SetText(Report()); note = "Report copied. Paste it to Claude."; } catch { note = "The clipboard is busy. Try again."; } });
            Text_(note == "" ? "Learn inputs works while this PC is on screen." : note, R(bx + 4, y, W - bx - 32, 36), 13, Theme.Muted);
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
            ThreadPool.QueueUserWorkItem(delegate { Tail.Refresh(); try { BeginInvoke((Action)Invalidate); } catch { } });
        }
        void Field(TextBox t, float y, float size)
        {
            t.BorderStyle = BorderStyle.None; t.BackColor = Theme.Panel; t.ForeColor = Theme.Text; t.Font = F(size);
            t.Location = new Point((int)(46 * K), (int)(y * K)); t.Width = (int)(468 * K); Controls.Add(t);
        }
        void Choice(string key, float x, float y, float w, string t, string d, bool on, Action a)
        {
            RectangleF r = R(x, y, w, 74); int st = Click_(key, r, a);
            Box(r, on ? Theme.Raised : st > 0 ? Theme.Panel : Theme.Back, 8, on ? Theme.Text : Theme.Line, on ? 2 : 1);
            Text_(t, R(x + 14, y + 12, w - 28, 24), 15, Theme.Text, true); Text_(d, R(x + 14, y + 38, w - 28, 20), 13, Theme.Muted);
        }
        protected override void Paint_()
        {
            Text_("Welcome to DeskFlip", R(32, 24, 480, 36), 25, Theme.Text, true); Text_("Use all your PCs as if they were one.", R(32, 60, 480, 22), 14, Theme.Muted);
            Text_("What do you call this PC?", R(32, 94, 480, 22), 15, Theme.Text, true); Box(R(32, 122, 496, 46), Theme.Panel);
            Text_("Where are the keyboard and mouse you'll use?", R(32, 188, 480, 22), 15, Theme.Text, true);
            Choice("a", 32, 218, 242, "This PC", "Plugged in right here", keyboard, delegate { keyboard = true; });
            Choice("b", 286, 218, 242, "Another PC", "This one joins in", !keyboard, delegate { keyboard = false; });
            Text_("Connecting to your other PCs", R(32, 316, 480, 22), 15, Theme.Text, true);
            Wrap(Tail.Up ? "Tailscale is on, signed in as " + Tail.Account + ". Your other PCs on that account connect by themselves, wherever they are." : "PCs on this network connect with a pairing code. If you use Tailscale, they connect by themselves instead, wherever they are.", R(32, 342, 496, 44), 13, Theme.Muted);
            if (!askCode) ButtonAt("I have a pairing code", 32, 396, delegate { askCode = true; code.Visible = true; code.Focus(); });
            else { Text_("The code from your first PC", R(32, 412, 480, 22), 13, Theme.Muted); Box(R(32, 442, 496, 46), Theme.Panel); }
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
            if (r.Scenes.Count == 0) r.Scenes[1] = n;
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
            AutoScaleMode = AutoScaleMode.None; BackColor = Theme.Back; DoubleBuffered = true; Opacity = 0;
            left = (int)((26 + (owners.Length > 0 ? owners.Length * 44 + 14 : 0)) * k);
            using (Font a = Big()) using (Font b = Small())
            {
                Size s1 = TextRenderer.MeasureText(title, a), s2 = TextRenderer.MeasureText(detail, b);
                Size = new Size(Math.Min(screen.Width - 40, Math.Max(s1.Width, s2.Width) + left + (int)(26 * k)), s1.Height + s2.Height + (int)(34 * k));
            }
            Location = new Point(screen.Left + (screen.Width - Width) / 2, screen.Bottom - Height - (int)(110 * k));
            using (GraphicsPath g = Theme.Round(new RectangleF(0, 0, Width, Height), 14 * k)) Region = new Region(g);
            timer.Interval = 15; timer.Tick += Step; timer.Start();
        }
        Font Big() { return Theme.Font("Segoe UI Semibold", 24 * k); }
        Font Small() { return Theme.Font("Segoe UI", 15 * k); }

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
