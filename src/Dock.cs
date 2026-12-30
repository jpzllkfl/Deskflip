// The bar at the top of the screen: every PC one click away. Rest the mouse on the top edge and it drops down.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace DeskFlip
{
    class Dock : Canvas
    {
        const float TW = 196, TH = 58, Pad = 9;
        readonly Engine eng; readonly Tray tray; readonly System.Windows.Forms.Timer watch = new System.Windows.Forms.Timer();
        readonly Tab tab = new Tab(); DateTime since = DateTime.MinValue, away = DateTime.MinValue; int slot = -1; Rectangle mon; string dropOn = "";
        List<string> pcs = new List<string>(); readonly Dictionary<string, Rectangle> tiles = new Dictionary<string, Rectangle>(); readonly object gate = new object();

        // The sliver that shows where the dock is. Clicks go straight through it.
        class Tab : Form
        {
            public Tab() { FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; AutoScaleMode = AutoScaleMode.None; BackColor = Color.FromArgb(150, 156, 168); Opacity = .55; MinimumSize = new Size(1, 1); }
            protected override bool ShowWithoutActivation { get { return true; } }
            protected override CreateParams CreateParams { get { CreateParams c = base.CreateParams; c.ExStyle |= 0x08000000 | 0x80 | 0x20 | 0x8; return c; } }
        }

        public Dock(Engine e, Tray t) : base(400, 80)
        {
            eng = e; tray = t; Text = "DeskFlip dock"; FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; BackColor = Theme.Side;
            IntPtr h = Handle; watch.Interval = 50; watch.Tick += delegate { try { Look(); } catch (Exception x) { Log.Write("Dock: " + x.Message); } }; watch.Start();
            if (eng.Hands != null) eng.Hands.DockPc = At;
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams { get { CreateParams c = base.CreateParams; c.ExStyle |= 0x08000000 | 0x80 | 0x8; return c; } }
        protected override void Dispose(bool d) { if (d) { watch.Dispose(); tab.Dispose(); } base.Dispose(d); }

        // The other PC whose tile is under a point, for dropping things on it.
        string At(Point p) { lock (gate) foreach (KeyValuePair<string, Rectangle> t in tiles) if (t.Value.Contains(p) && !Theme.Same(t.Key, eng.Cfg.Name)) return t.Key; return null; }

        void Look()
        {
            Layout l = eng.CurrentLayout; Native.POINT c; Native.GetCursorPos(out c); int i = l.IndexAt(c.X, c.Y);
            bool ok = eng.Cfg.Dock && !eng.Arranging && i >= 0 && l.IsVisible(c.X, c.Y);
            if (!ok) { if (Visible) Fold(); if (tab.Visible) tab.Hide(); return; }
            Rectangle m = l.Rects[i]; int w = (int)(120 * K), half = (int)(110 * K); bool full = Covered(m);
            if (!Visible)
            {
                Rectangle want = new Rectangle(m.X + (m.Width - w) / 2, m.Y, w, Math.Max(3, (int)(3 * K)));
                if (full) { if (tab.Visible) tab.Hide(); } else { if (tab.Bounds != want) tab.Bounds = want; if (!tab.Visible) { tab.Show(); tab.Bounds = want; } }
                bool there = c.Y <= m.Y + 1 && Math.Abs(c.X - m.X - m.Width / 2) <= half;
                if (!there) { since = DateTime.MinValue; return; }
                if (since == DateTime.MinValue) since = DateTime.UtcNow;
                if ((DateTime.UtcNow - since).TotalMilliseconds < 170) return;
                since = DateTime.MinValue; Unfold(m, l.SlotOf[i]); return;
            }
            bool inside = Rectangle.Inflate(Bounds, (int)(26 * K), (int)(26 * K)).Contains(c.X, c.Y);
            // A window let go over a tile goes to that PC.
            IntPtr moving = WindowShare.MovingWindow(); string over = moving != IntPtr.Zero ? At(new Point(c.X, c.Y)) ?? "" : "";
            if (moving != IntPtr.Zero) held = moving; if (over != dropOn) { string was = dropOn; dropOn = over; Invalidate(); if (moving == IntPtr.Zero && was != "" && held != IntPtr.Zero) Send(held, was); }
            if (moving == IntPtr.Zero) held = IntPtr.Zero;
            if (inside) { away = DateTime.MinValue; return; }
            if (away == DateTime.MinValue) away = DateTime.UtcNow; else if ((DateTime.UtcNow - away).TotalMilliseconds > 350) Fold();
        }
        IntPtr held;

        // Something is using this whole monitor, like a game or a film.
        bool Covered(Rectangle m)
        {
            IntPtr f = Native.GetForegroundWindow(); if (f == IntPtr.Zero || eng.Portals.Of(f) != null) return false;
            return (Native.GetWindowLong(f, -16) & 0xC00000) != 0xC00000 && eng.Windows.IsApp(f) && WindowShare.Bounds(f).Contains(m);
        }

        void Unfold(Rectangle m, int s)
        {
            mon = m; slot = s; tab.Hide(); pcs = eng.PCs(); foreach (Peer p in eng.Far()) pcs.Add(p.Name); foreach (string s0 in eng.Sleepers()) pcs.Add(s0); Theme.Know(pcs);
            pcs.Sort(delegate(string a, string b) { bool fa = eng.IsFar(a), fb = eng.IsFar(b); return fa != fb ? fa.CompareTo(fb) : StringComparer.OrdinalIgnoreCase.Compare(a, b); });
            W = Pad + pcs.Count * (TW + 8) + 118 + 104 + (tray.Updates.Ready ? 96 : 0) + Pad; H = TH + 2 * Pad; Size z = new Size((int)(W * K), (int)(H * K));
            Settle = true; Bounds = new Rectangle(m.X + (m.Width - z.Width) / 2, m.Y + (int)(8 * K), z.Width, z.Height); Theme.Float(this, 14 * K);
            lock (gate) { tiles.Clear(); for (int i = 0; i < pcs.Count; i++) tiles[pcs[i]] = new Rectangle(Left + (int)((Pad + i * (TW + 8)) * K), m.Y, (int)(TW * K), Height + Top - m.Y); }
            away = DateTime.MinValue; Show(); Native.SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x13); Invalidate();
        }
        void Fold() { Hide(); dropOn = ""; held = IntPtr.Zero; lock (gate) tiles.Clear(); }

        static bool Has(Peer p, int f) { return p != null && (p.State & f) != 0; }
        void Pick(string pc) { Fold(); if (Has(eng.Net.Find(pc), PcState.Locked)) eng.Unlock(pc, slot); else eng.ShowPc(pc, slot); }
        string Where(string pc)
        {
            Peer q = eng.Net.Find(pc); if (q == null && !Theme.Same(pc, eng.Cfg.Name)) return "Click to wake"; if (Has(q, PcState.Locked)) return Has(q, PcState.CanUnlock) ? "Click to sign in" : "Locked"; if (Has(q, PcState.Dark)) return "Screen off";
            if (eng.IsFar(pc)) { string on = eng.Portals.ScreenOn(slot); if (on != null && Theme.Same(on, pc)) return "Showing here"; Peer p = eng.Net.Find(pc); return p != null && p.Tail ? "Over Tailscale" : "On your network"; }
            string[] o = eng.CurrentLayout.Owners; List<string> l = new List<string>(); if (slot >= 0 && slot < o.Length && Theme.Same(o[slot], pc) && eng.Portals.ScreenOn(slot) == null) return "On this screen";
            for (int i = 0; i < o.Length; i++) if (Theme.Same(o[i], pc)) l.Add(o.Length == 2 ? (i == 0 ? "left" : "right") : (i + 1).ToString());
            return l.Count == 0 ? "Ready" : o.Length == 2 ? l.Count == 2 ? "On both screens" : "On the " + (eng.Stacked ? l[0] == "left" ? "top" : "bottom" : l[0]) + " screen" : "On screen " + string.Join(", ", l.ToArray());
        }

        protected override void Paint_()
        {
            float x = Pad;
            foreach (string n in pcs)
            {
                string pc = n; Color c = Theme.Pc(pc); RectangleF r = R(x, Pad, TW, TH); int st = Click_("pc" + pc, r, delegate { Pick(pc); }, 10); string far = eng.Portals.ScreenOn(slot); string[] own = eng.CurrentLayout.Owners; bool here = far != null ? Theme.Same(far, pc) : slot >= 0 && slot < own.Length && Theme.Same(own[slot], pc), drop = Theme.Same(dropOn, pc);
                Peer q = eng.Net.Find(pc); bool nap = q == null && !Theme.Same(pc, eng.Cfg.Name), locked = Has(q, PcState.Locked); if (nap) c = Theme.Faint; float h = To("h" + pc, st > 0 || drop ? 1 : 0);
                Box(r, here || drop ? Theme.Mix(Theme.Panel, c, (drop ? .42 : .20) + .05 * h) : Theme.Mix(Theme.Side, Theme.Raised, h), 11, here || drop ? (Color?)Theme.Mix(Theme.Panel, c, .6) : null);
                Box(R(r.X + 11, r.Y + 11, 36, 36), Theme.Mix(Theme.Side, c, here || drop ? .42 : .22), 10); Glyph(locked ? "lock" : nap ? "moon" : "pc", r.X + 20, r.Y + 20, 18, here || drop ? Theme.Text : c);
                Text_(pc, R(r.X + 58, r.Y + 8, TW - 64, 22), 14.5f, Theme.Text, true); Text_(drop ? "Send it here" : Where(pc), R(r.X + 58, r.Y + 29, TW - 62, 20), 12.5f, Theme.Muted); x += TW + 8;
            }
            Button("Desk view", R(x, Pad, 110, TH), delegate { Fold(); tray.OpenDesk(); }, true); x += 118; Button("Settings", R(x, Pad, 96, TH), delegate { Fold(); tray.OpenMain(); }); x += 104;
            if (tray.Updates.Ready) Button("Update", R(x, Pad, 88, TH), delegate { Fold(); tray.Updates.InstallEverywhere(); });
        }

        void Send(IntPtr h, string pc)
        {
            Layout l = eng.CurrentLayout; int s = -1; for (int i = 0; i < l.Owners.Length; i++) if (Theme.Same(l.Owners[i], pc)) { s = i; break; }
            Portal p = eng.Portals.Of(h);
            if (p != null) { if (Theme.Same(p.From.Name, pc)) p.GoHome(false, 0, 0, new Put()); return; }
            Put put = new Put(); put.Slot = s; if (eng.IsFar(pc)) put.Slot = 0; else if (s < 0) { tray.Say(pc + " isn't on a screen", "Give it one first, then drop the window on it."); return; }
            System.Threading.ThreadPool.QueueUserWorkItem(delegate { eng.Windows.Lend(h, pc, put, false, 0, 0); });
        }
    }
}
