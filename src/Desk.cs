// Desk view: every window on every PC, on a picture of your monitors. Drag to arrange, drop to snap, type to open anything.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace DeskFlip
{
    class DeskWin
    {
        public string Pc = "", Title = "", On = "";     // On = the PC whose screen it's on, or "" if it's not on screen
        public long Id; public int Z, Slot = -1; public float X, Y, W, H, Aspect = 1.5f; public bool Min;
        public string Key { get { return Pc.ToLowerInvariant() + "/" + Id; } }
        public void Place(Layout l, int rect, Rectangle b)
        {
            Rectangle r = l.Rects[rect]; Slot = l.SlotOf[rect];
            X = (b.X - r.X) / (float)r.Width; Y = (b.Y - r.Y) / (float)r.Height; W = b.Width / (float)r.Width; H = b.Height / (float)r.Height;
        }
        public void Write(BinaryWriter w) { w.Write(Pc); w.Write(Title); w.Write(On); w.Write(Id); w.Write(Z); w.Write(Slot); w.Write(X); w.Write(Y); w.Write(W); w.Write(H); w.Write(Aspect); w.Write(Min); }
        public static DeskWin Read(BinaryReader r)
        {
            DeskWin d = new DeskWin(); d.Pc = Config.CleanName(r.ReadString()); d.Title = r.ReadString(); d.On = r.ReadString(); d.Id = r.ReadInt64(); d.Z = r.ReadInt32(); d.Slot = r.ReadInt32();
            d.X = r.ReadSingle(); d.Y = r.ReadSingle(); d.W = r.ReadSingle(); d.H = r.ReadSingle(); d.Aspect = Math.Max(.2f, Math.Min(5, r.ReadSingle())); d.Min = r.ReadBoolean(); return d;
        }
    }

    // Collects the picture from every PC.
    class Desk
    {
        readonly Engine eng; readonly object gate = new object();
        readonly Dictionary<string, List<DeskWin>> own = new Dictionary<string, List<DeskWin>>(StringComparer.OrdinalIgnoreCase), guests = new Dictionary<string, List<DeskWin>>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, List<App>> apps = new Dictionary<string, List<App>>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, byte[]> thumbs = new Dictionary<string, byte[]>(), icons = new Dictionary<string, byte[]>();
        public event Action Changed;
        public Desk(Engine e) { eng = e; }
        void Fire() { Action c = Changed; if (c != null) c(); }

        public void Refresh(bool pictures)
        {
            foreach (Peer p in eng.Net.All()) { Packet k = new Packet(Msg.DeskAsk); k.W.Write(pictures); p.Send(k); }
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    List<DeskWin> l = eng.Windows.List(), g = Guests(eng);
                    lock (gate) { own[eng.Cfg.Name] = l; guests[eng.Cfg.Name] = g; }
                    Fire();
                    foreach (DeskWin w in l) { byte[] i = Need(w.Key) ? Apps.IconOf(new IntPtr(w.Id), 32) : null, t = pictures ? Apps.Thumb(new IntPtr(w.Id), 960, 620) : null; Store(w.Key, i, t); }
                    Fire();
                }
                catch (Exception e) { Log.Write("Desk view: " + e.Message); }
            });
        }
        bool Need(string key) { lock (gate) return !icons.ContainsKey(key); }
        void Store(string key, byte[] icon, byte[] thumb) { lock (gate) { if (icon != null && icon.Length > 0) icons[key] = icon; if (thumb != null && thumb.Length > 0) thumbs[key] = thumb; } }

        public void LoadApps()
        {
            foreach (Peer p in eng.Net.All()) { bool have; lock (gate) have = apps.ContainsKey(p.Name); if (!have) p.Send(new Packet(Msg.AppsAsk)); }
            ThreadPool.QueueUserWorkItem(delegate { try { List<App> l = Apps.All(); foreach (App a in l) a.Pc = eng.Cfg.Name; lock (gate) apps[eng.Cfg.Name] = l; Fire(); } catch (Exception e) { Log.Write("Apps: " + e.Message); } });
        }

        // Windows from other PCs that are open on this one.
        static List<DeskWin> Guests(Engine eng)
        {
            List<DeskWin> l = new List<DeskWin>(); Layout lay = eng.CurrentLayout;
            foreach (Portal p in eng.Portals.Windows())
            {
                Native.RECT r; if (!Native.GetWindowRect(p.Hwnd, out r)) continue; Rectangle b = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
                DeskWin d = new DeskWin(); d.Pc = p.From.Name; d.Id = p.Id; d.On = eng.Cfg.Name; d.Min = Native.IsIconic(p.Hwnd); if (b.Height > 0) d.Aspect = b.Width / (float)b.Height;
                int i = lay.IndexAt(b.X + b.Width / 2, b.Y + b.Height / 2); if (!d.Min && i >= 0 && lay.SlotOf[i] >= 0) d.Place(lay, i, b);
                for (IntPtr h = Native.GetWindow(p.Hwnd, 3); h != IntPtr.Zero && d.Z < 500; h = Native.GetWindow(h, 3)) d.Z++;
                l.Add(d);
            }
            return l;
        }

        // ---- answering another PC

        public static void SendTo(Engine eng, Peer p, bool pictures)
        {
            List<DeskWin> l = eng.Windows.List(), g = Guests(eng);
            Packet k = new Packet(Msg.DeskList); k.W.Write(l.Count); foreach (DeskWin w in l) w.Write(k.W); k.W.Write(g.Count); foreach (DeskWin w in g) w.Write(k.W);
            eng.Net.SendBulk(p, 0, k);
            foreach (DeskWin w in l)
            {
                byte[] i = Apps.IconOf(new IntPtr(w.Id), 32), t = pictures ? Apps.Thumb(new IntPtr(w.Id), 960, 620) : new byte[0];
                k = new Packet(Msg.DeskThumb); k.W.Write(w.Id); k.W.Write(i.Length); k.W.Write(i); k.W.Write(t.Length); k.W.Write(t); eng.Net.SendBulk(p, 0, k);
            }
        }
        public static void SendApps(Engine eng, Peer p)
        {
            List<App> l = Apps.All(); int at = 0;
            do
            {
                int n = Math.Min(60, l.Count - at); Packet k = new Packet(Msg.AppList); k.W.Write(at == 0); k.W.Write(n);
                for (int i = 0; i < n; i++) { App a = l[at + i]; k.W.Write(a.Name); k.W.Write(a.Id); k.W.Write(a.Icon.Length); k.W.Write(a.Icon); }
                eng.Net.SendBulk(p, 0, k); at += n;
            } while (at < l.Count);
        }

        public void OnBulk(Peer p, Msg t, BinaryReader r)
        {
            if (t == Msg.DeskList)
            {
                List<DeskWin> a = new List<DeskWin>(), b = new List<DeskWin>();
                for (int n = Math.Min(200, r.ReadInt32()); n > 0; n--) { DeskWin w = DeskWin.Read(r); w.Pc = p.Name; a.Add(w); }
                for (int n = Math.Min(200, r.ReadInt32()); n > 0; n--) b.Add(DeskWin.Read(r));
                lock (gate) { own[p.Name] = a; guests[p.Name] = b; }
            }
            else if (t == Msg.DeskThumb) { long id = r.ReadInt64(); byte[] i = r.ReadBytes(Math.Min(400000, r.ReadInt32())), th = r.ReadBytes(Math.Min(3000000, r.ReadInt32())); Store(PortalHost.Key(p.Name, id), i, th); }
            else if (t == Msg.AppList)
            {
                bool first = r.ReadBoolean(); List<App> l = new List<App>();
                for (int n = Math.Min(60, r.ReadInt32()); n > 0; n--) { App a = new App(); a.Pc = p.Name; a.Name = r.ReadString(); a.Id = r.ReadString(); a.Icon = r.ReadBytes(Math.Min(400000, r.ReadInt32())); l.Add(a); }
                lock (gate) { List<App> had; if (!first && apps.TryGetValue(p.Name, out had)) { had = new List<App>(had); had.AddRange(l); l = had; } apps[p.Name] = l; }
            }
            Fire();
        }
        public void PeerGone(Peer p) { lock (gate) { own.Remove(p.Name); guests.Remove(p.Name); apps.Remove(p.Name); } Fire(); }

        // ---- the merged picture

        public List<DeskWin> Windows()
        {
            List<DeskWin> l = new List<DeskWin>();
            lock (gate)
                foreach (List<DeskWin> o in own.Values)
                    foreach (DeskWin w in o)
                    {
                        DeskWin d = w; List<DeskWin> g;
                        if (w.On != "" && !Theme.Same(w.On, w.Pc))
                        {
                            // Shown on another PC, which knows where.
                            DeskWin at = guests.TryGetValue(w.On, out g) ? g.Find(delegate(DeskWin x) { return x.Key == w.Key; }) : null;
                            d = new DeskWin(); d.Pc = w.Pc; d.Id = w.Id; d.Title = w.Title; d.Aspect = w.Aspect;
                            if (at != null) { d.On = at.Slot >= 0 ? w.On : ""; d.Slot = at.Slot; d.X = at.X; d.Y = at.Y; d.W = at.W; d.H = at.H; d.Z = at.Z; d.Min = at.Min; d.Aspect = at.Aspect; }
                        }
                        l.Add(d);
                    }
            return l;
        }
        public List<App> AllApps() { List<App> l = new List<App>(); lock (gate) foreach (List<App> a in apps.Values) l.AddRange(a); l.Sort(delegate(App a, App b) { int c = StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name); return c != 0 ? c : string.CompareOrdinal(a.Pc, b.Pc); }); return l; }
        public byte[] Thumb(string key) { lock (gate) { byte[] b; return thumbs.TryGetValue(key, out b) ? b : null; } }
        public byte[] Icon(string key) { lock (gate) { byte[] b; return icons.TryGetValue(key, out b) ? b : null; } }
    }

    class DeskView : Canvas
    {
        readonly Engine eng; readonly Tray tray; readonly Desk desk;
        string query = ""; bool showApps; string only = ""; int scroll, pick; float shelfH, shelfTop; int rows, cols;
        readonly System.Windows.Forms.Timer poll = new System.Windows.Forms.Timer();
        int slotHere = -1;

        class Item { public DeskWin Win; public App App; public RectangleF R; public bool Stage; public string Key { get { return Win != null ? "w" + Win.Key : "a" + App.Pc + App.Id; } } public string Pc { get { return Win != null ? Win.Pc : App.Pc; } } }
        List<Item> items = new List<Item>(), shelf = new List<Item>();
        RectangleF[] mons = new RectangleF[0];

        public DeskView(Engine e, Tray t) : base(1200, 760)
        {
            eng = e; tray = t; desk = e.Desk; Text = "Desk view"; Icon = t.AppIcon; ShowInTaskbar = false; FormBorderStyle = FormBorderStyle.None; KeyPreview = true;
            desk.Changed += delegate { try { if (Visible) BeginInvoke((Action)delegate { if (!Dragging) Invalidate(); }); } catch { } };
            IntPtr h = Handle; int tick = 0;
            poll.Interval = 700; poll.Tick += delegate { if (Dragging) return; tick++; desk.Refresh(tick % 4 == 0); };
        }

        public void Toggle() { if (Visible) { Hide(); return; } Open(); }
        public void Open()
        {
            Layout l = eng.CurrentLayout; Native.POINT c; Native.GetCursorPos(out c);
            Rectangle[] mine = l.MyRects(); if (mine.Length == 0) return;
            Rectangle a = mine[0]; foreach (Rectangle m in mine) if (m.Contains(c.X, c.Y)) a = m;
            slotHere = l.SlotAt(a.X + a.Width / 2, a.Y + a.Height / 2);
            query = ""; scroll = 0; pick = 0; only = ""; showApps = false; ResetFocus();
            Bounds = a; W = a.Width / K; H = a.Height / K;
            desk.Refresh(true); desk.LoadApps();
            eng.Placed = IntPtr.Zero; before = Native.GetForegroundWindow(); left = false;
            eng.Arranging = true; Show(); TopMost = true; Activate(); poll.Start(); Invalidate();
        }
        protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); eng.Arranging = Visible; if (!Visible) { poll.Stop(); CancelDrag(); ClearPics(); if (!left) GiveBack(); } }
        // The keyboard goes to what was just placed, or else back to where it was.
        IntPtr before; bool left;
        void GiveBack()
        {
            IntPtr h = eng.Placed != IntPtr.Zero ? eng.Placed : before; eng.Placed = before = IntPtr.Zero;
            if (h != IntPtr.Zero && h != Handle && Native.IsWindow(h) && Native.IsWindowVisible(h) && !Native.IsIconic(h)) WindowShare.Raise(h, true);
        }
        protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); if (Visible && !Dragging) ThreadPool.QueueUserWorkItem(delegate { Thread.Sleep(250); try { BeginInvoke((Action)delegate { IntPtr f = Native.GetForegroundWindow(); if (!Visible || Dragging || f == Handle) return; if (eng.Portals.Of(f) != null || f == IntPtr.Zero) Activate(); else { left = true; Hide(); } }); } catch { } }); }

        // ---- pictures, kept at the size they're drawn

        readonly Dictionary<string, KeyValuePair<byte[], Bitmap>> pics = new Dictionary<string, KeyValuePair<byte[], Bitmap>>();
        void ClearPics() { foreach (KeyValuePair<byte[], Bitmap> b in pics.Values) if (b.Value != null) b.Value.Dispose(); pics.Clear(); }
        Bitmap Pic(string key, byte[] data, int w, int h)
        {
            if (data == null || data.Length == 0 || w < 1 || h < 1) return null;
            string k = key + "@" + w + "x" + h; KeyValuePair<byte[], Bitmap> v;
            if (pics.TryGetValue(k, out v)) { if (v.Key == data) return v.Value; if (v.Value != null) v.Value.Dispose(); }
            if (pics.Count > 900) ClearPics();
            Bitmap b = null;
            try
            {
                using (Bitmap s = new Bitmap(new MemoryStream(data)))
                { b = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb); using (Graphics g = Graphics.FromImage(b)) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.Half; g.DrawImage(s, new Rectangle(0, 0, w, h), 0, 0, s.Width, s.Height, GraphicsUnit.Pixel); } }
            }
            catch { }
            pics[k] = new KeyValuePair<byte[], Bitmap>(data, b); return b;
        }
        void Icon_(string key, byte[] data, float x, float y, float size) { int p = (int)(size * K); Bitmap b = Pic("i" + key, data, p, p); if (b != null) G.DrawImage(b, x * K, y * K, p, p); }

        // A window's picture in rounded corners, or a plain card with its icon until the picture arrives.
        void Window(DeskWin w, RectangleF r, float rad, bool hot)
        {
            RectangleF s = S(r); Bitmap b = Pic("t" + w.Key, desk.Thumb(w.Key), (int)s.Width, (int)s.Height); Color c = Theme.Pc(w.Pc);
            using (GraphicsPath p = Theme.Round(s, rad * K))
            {
                if (b != null) using (TextureBrush t = new TextureBrush(b, WrapMode.Clamp)) { t.TranslateTransform((int)s.X, (int)s.Y); G.FillPath(t, p); }
                else { using (SolidBrush f = new SolidBrush(Theme.Raised)) G.FillPath(f, p); float z = Math.Min(40, Math.Min(r.Width, r.Height) * .5f); if (z > 10) Icon_(w.Key, desk.Icon(w.Key), r.X + (r.Width - z) / 2, r.Y + (r.Height - z) / 2, z); }
                using (Pen n = new Pen(hot ? c : Theme.Mix(c, Theme.Back, .35), (hot ? 2.5f : 1.5f) * K)) G.DrawPath(n, p);
            }
        }

        // ---- drawing

        protected override void Paint_()
        {
            Theme.Know(Everyone()); items.Clear();
            const float M = 44; float y = 34;
            // Search
            RectangleF q = R(M, y, Math.Min(460, W * .36f), 46); Box(q, Theme.Panel, 12, query != "" ? (Color?)Theme.Muted : Theme.Line);
            float tx = q.X + 18, qw = query == "" ? 0 : Measure(query, 17);
            Text_(query == "" ? "Type to find a window or open an app" : query, R(tx, q.Y, q.Width - 30, 46), 17, query == "" ? Theme.Muted : Theme.Text);
            if (query != "") Box(R(Math.Min(q.Right - 14, tx + qw - 1), q.Y + 13, 2, 20), Theme.Text, 1);
            // Layouts, settings, close
            float x = W - M; Icon2("\u00D7", ref x, y, "close", Hide); Word("Settings", ref x, y, "settings", delegate { Hide(); tray.OpenMain(); }); x -= 8;
            List<KeyValuePair<int, string>> sc = eng.SceneList(); int slots = eng.CurrentLayout.Owners.Length;
            for (int i = sc.Count - 1; i >= 0 && x > q.Right + 100; i--)
            {
                int n = sc[i].Key; string[] who = sc[i].Value.Split('|'); string[] o = new string[Math.Max(1, slots)]; for (int j = 0; j < o.Length; j++) o[j] = who[Math.Min(who.Length - 1, j)].Trim();
                RectangleF r = R(x - 78, y, 78, 46); int st = Click_("sc" + n, r, delegate { Hide(); eng.Do(n); }, 12);
                Box(r, st > 0 ? Theme.Raised : Theme.Panel, 12); Text_(n.ToString(), R(r.X + 12, r.Y, 16, 46), 14, Theme.Muted, true); Desk(R(r.X + 28, r.Y + 15, 38, 16), o); x -= 86;
            }
            y += 46 + 28;

            // Monitors
            Layout l = eng.CurrentLayout; int count = l.Owners.Length; float avail = W - 2 * M;
            float shelfMin = Math.Max(230, H * .3f), stageH = H - y - shelfMin - 60, gap = 26, asp = Aspect(l);
            float mw = count == 0 ? 0 : Math.Min((avail - gap * (count - 1)) / count, (stageH - 46) * asp), mh = mw / asp;
            float x0 = (W - (mw * count + gap * (count - 1))) / 2; mons = new RectangleF[count];
            List<DeskWin> all = desk.Windows(); List<string> pcs = eng.PCs(), far = new List<string>(); foreach (Peer p in eng.Far()) far.Add(p.Name); pcs.AddRange(far);
            for (int i = 0; i < count; i++)
            {
                RectangleF m = R(x0 + i * (mw + gap), y + 46, mw, mh); mons[i] = m; float cx = m.X; int slot = i;
                foreach (string pc in pcs)
                {
                    string name = pc, on = eng.Portals.ScreenOn(i) ?? l.Owners[i]; bool sel = Theme.Same(pc, on); float cw = Measure(pc, 14, true) + 30; RectangleF c = R(cx, y, cw, 34);
                    int st = Click_("own" + i + pc, c, delegate { if (sel) return; if (eng.IsFar(name) || slot == slotHere || eng.Portals.ScreenOn(slot) != null) Hide(); eng.ShowPc(name, slot); }, 10);
                    Box(c, sel ? Theme.Mix(Theme.Panel, Theme.Pc(pc), .32) : st > 0 ? Theme.Raised : Theme.Panel, 10, sel ? (Color?)Theme.Pc(pc) : null, 1.5f); Text_(pc, c, 14, sel ? Theme.Text : Theme.Muted, true, Mid); cx += cw + 8; if (cx > m.Right - 40) break;
                }
                Color own = Theme.Pc(l.Owners[i]);
                Box(m, Theme.Mix(Theme.Panel, own, .10), 14, Theme.Mix(own, Theme.Back, .45), 1.5f);
                List<DeskWin> here = all.FindAll(delegate(DeskWin w) { return w.On != "" && !w.Min && w.Slot == slot && Theme.Same(w.On, l.Owners[slot]); });
                here.Sort(delegate(DeskWin a, DeskWin b) { return b.Z.CompareTo(a.Z); });
                if (here.Count == 0) Text_("Drop a window here", m, 15, Theme.Mix(Theme.Muted, Theme.Back, .3), false, Mid);
                Region old = G.Clip; using (GraphicsPath p = Theme.Round(S(RectangleF.Inflate(m, 1, 1)), 14 * K)) G.SetClip(p, CombineMode.Intersect);
                foreach (DeskWin w in here)
                {
                    DeskWin ww = w; RectangleF r = R(m.X + w.X * mw, m.Y + w.Y * mh, w.W * mw, w.H * mh); r.Intersect(RectangleF.Inflate(m, -2, -2)); if (r.Width < 6 || r.Height < 6) continue;
                    Item it = new Item(); it.Win = w; it.R = r; it.Stage = true; items.Add(it);
                    bool hot = Click_(it.Key, r, delegate { Go(ww); }) > 0; Window(w, r, 7, hot);
                    float lw = Math.Min(r.Width - 16, Measure(w.Title, 13, true) + 46);
                    if (r.Height > 60 && lw > 60) { RectangleF b = R(r.X + 8, r.Bottom - 36, lw, 28); Box(b, Theme.Mix(Theme.Back, Theme.Pc(w.Pc), .12), 8); Icon_(w.Key, desk.Icon(w.Key), b.X + 7, b.Y + 6, 16); Text_(w.Title, R(b.X + 28, b.Y, b.Width - 34, 28), 13, Theme.Text, true); }
                    if (hot || IsHover("x" + it.Key)) Cross(it, r);
                }
                G.Clip = old;
            }
            if (count == 0) Text_("DeskFlip doesn't know your monitors yet. Open Settings, then Monitors.", R(M, y, avail, 60), 16, Theme.Muted, false, Mid);
            y += 46 + mh + 26;
            Shelf(M, y, all, pcs);
            if (eng.Cfg.Tips) Tips();
        }

        // First time only: the three things worth knowing.
        void Tips()
        {
            float w = Math.Min(W - 88, 1080), x = (W - w) / 2, h = 108, y = H - h - 20, cw = (w - 40 - 130) / 3; RectangleF r = R(x, y, w, h); Click_("tips", r, delegate { }, 16); Box(r, Theme.Raised, 16, Theme.Muted, 1);
            string[] a = { "Your monitors are up top", "Everything else is below", "Come back any time" };
            string[] b = { "Drag windows between them. Click a PC's name to put that PC on a monitor.", "Windows and apps from every PC. Drag one up to open it there, or start typing its name.", "Rest the mouse on the top edge of any screen for your PCs, or press Ctrl+Alt+0." };
            for (int i = 0; i < 3; i++) { float cx = x + 22 + i * cw; Text_(a[i], R(cx, y + 18, cw - 20, 24), 15, Theme.Text, true); Wrap(b[i], R(cx, y + 46, cw - 24, h - 54), 13, Theme.Muted); }
            Button("Got it", R(r.Right - 126, y + h / 2 - 20, 104, 40), delegate { eng.Cfg.Tips = false; eng.Cfg.Save(); }, true);
        }

        IEnumerable<string> Everyone() { List<string> l = eng.PCs(); l.AddRange(eng.Cfg.KnownPeers.Keys); foreach (Peer p in eng.Net.All()) l.Add(p.Name); return l; }
        static float Aspect(Layout l) { return l.Rects.Length > 0 ? l.Rects[0].Width / (float)l.Rects[0].Height : 16f / 9; }
        void Word(string s, ref float x, float y, string key, Action a) { float w = Measure(s, 14, true) + 30; RectangleF r = R(x - w, y, w, 46); int st = Click_(key, r, a, 12); if (st > 0) Box(r, Theme.Panel, 12); Text_(s, r, 14, st > 0 ? Theme.Text : Theme.Muted, true, Mid); x -= w + 6; }
        void Icon2(string s, ref float x, float y, string key, Action a) { RectangleF r = R(x - 46, y, 46, 46); int st = Click_(key, r, a, 12); if (st > 0) Box(r, Theme.Panel, 12); Text_(s, r, 26, st > 0 ? Theme.Text : Theme.Muted, false, Mid); x -= 52; }
        void Cross(Item it, RectangleF r)
        {
            if (r.Width < 60 || r.Height < 50) return;
            DeskWin w = it.Win; RectangleF c = R(r.Right - 34, r.Y + 8, 26, 26); int st = Click_("x" + it.Key, c, delegate { eng.Command(w.Pc, Msg.CloseWin, delegate(BinaryWriter b) { b.Write(w.Id); }); Soon(); });
            Box(c, st > 0 ? Color.FromArgb(214, 74, 74) : Theme.Back, 8); Text_("\u00D7", c, 18, Theme.Text, false, Mid);
        }
        void Soon() { for (int i = 1; i <= 3; i++) { int ms = i * 350; ThreadPool.QueueUserWorkItem(delegate { Thread.Sleep(ms); if (Visible) desk.Refresh(ms > 900); }); } }

        static bool Has(string s, string[] words) { foreach (string w in words) if (s.IndexOf(w, StringComparison.OrdinalIgnoreCase) < 0) return false; return true; }

        void Shelf(float M, float y, List<DeskWin> all, List<string> pcs)
        {
            bool find = query.Trim() != ""; string[] words = query.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            // Heading
            float x = M;
            if (find) { Text_("Results", R(x, y, 200, 34), 16, Theme.Text, true); x += Measure("Results", 16, true) + 24; }
            else for (int i = 0; i < 2; i++) { bool a = i == 1, sel = showApps == a; string s = a ? "Apps" : "Not on screen"; float w = Measure(s, 15, true) + 28; RectangleF r = R(x, y, w, 34); int st = Click_("tab" + i, r, delegate { showApps = a; scroll = 0; pick = 0; }, 10); if (sel || st > 0) Box(r, sel ? Theme.Raised : Theme.Panel, 10); Text_(s, r, 15, sel ? Theme.Text : Theme.Muted, true, Mid); x += w + 6; }
            x += 18;
            foreach (string pc in pcs)
            {
                string name = pc; bool sel = only == pc; float w = Measure(pc, 13, true) + 40; RectangleF r = R(x, y + 2, w, 30); int st = Click_("only" + pc, r, delegate { only = only == name ? "" : name; scroll = 0; pick = 0; }, 10);
                if (sel || st > 0) Box(r, sel ? Theme.Raised : Theme.Panel, 10); Box(R(r.X + 12, r.Y + 11, 8, 8), Theme.Pc(pc), 4); Text_(pc, R(r.X + 26, r.Y, w - 26, 30), 13, sel ? Theme.Text : Theme.Muted, true); x += w + 4;
            }
            Text_(Dragging ? "" : "Drag onto a monitor. Edges snap to half, corners to a quarter, the top fills. Hold Shift for thirds.", R(x + 10, y, W - M - x - 10, 34), 13, Theme.Muted, false, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            y += 46;

            shelf = new List<Item>();
            foreach (DeskWin w in all) if ((only == "" || Theme.Same(only, w.Pc)) && (find ? Has(w.Title + " " + w.Pc, words) : !showApps && (w.On == "" || w.Min || w.Slot < 0 || eng.IsFar(w.On)))) { Item i = new Item(); i.Win = w; shelf.Add(i); }
            int wins = shelf.Count;
            if (find || showApps) foreach (App a in desk.AllApps()) if ((only == "" || Theme.Same(only, a.Pc)) && (!find || Has(a.Name + " " + a.Pc, words))) { Item i = new Item(); i.App = a; shelf.Add(i); }
            if (find && wins < shelf.Count)
                // Names that start with what was typed come first.
                shelf.Sort(wins, shelf.Count - wins, Comparer<Item>.Create(delegate(Item a, Item b) { int p = Rank(a.App.Name, words[0]).CompareTo(Rank(b.App.Name, words[0])); return p != 0 ? p : StringComparer.OrdinalIgnoreCase.Compare(a.App.Name + a.Pc, b.App.Name + b.Pc); }));
            shelfTop = y; shelfH = H - y - 26;
            if (shelf.Count == 0)
            {
                string s = find ? "Nothing matches \"" + query + "\"" : showApps ? "Reading the Start menus..." : "Every open window is on screen";
                Text_(s, R(M, y, W - 2 * M, Math.Min(120, shelfH)), 16, Theme.Muted, false, Mid); return;
            }
            bool cards = !find && !showApps; float cw = cards ? 230 : 250, ch = cards ? 168 : 58, g = 14;
            cols = Math.Max(1, (int)((W - 2 * M + g) / (cw + g))); cw = (W - 2 * M - g * (cols - 1)) / cols; rows = (shelf.Count + cols - 1) / cols;
            int vis = Math.Max(1, (int)((shelfH + g) / (ch + g))); scroll = Math.Max(0, Math.Min(scroll, rows - vis)); pick = Math.Max(0, Math.Min(pick, shelf.Count - 1));
            for (int n = scroll * cols; n < shelf.Count && n < (scroll + vis) * cols; n++)
            {
                Item it = shelf[n]; it.R = R(M + n % cols * (cw + g), y + (n / cols - scroll) * (ch + g), cw, ch); items.Add(it);
                int st = Click_(it.Key, it.R, delegate { Open(it); }, 12); bool sel = find && n == pick, hot = st > 0 || IsHover("x" + it.Key);
                Box(it.R, hot || sel ? Theme.Raised : Theme.Panel, 12, sel ? (Color?)Theme.Muted : null, 1.5f); RectangleF r = it.R;
                if (cards)
                {
                    RectangleF t = R(r.X + 8, r.Y + 8, r.Width - 16, ch - 50); float a = it.Win.Aspect, w = Math.Min(t.Width, t.Height * a), h = w / a;
                    Window(it.Win, R(t.X + (t.Width - w) / 2, t.Y + (t.Height - h) / 2, w, h), 6, false);
                    Icon_(it.Win.Key, desk.Icon(it.Win.Key), r.X + 12, r.Bottom - 31, 18); Text_(it.Win.Title, R(r.X + 38, r.Bottom - 40, r.Width - 62, 36), 14, Theme.Text, true); Box(R(r.Right - 20, r.Bottom - 26, 8, 8), Theme.Pc(it.Pc), 4);
                    if (hot) Cross(it, r);
                }
                else
                {
                    Icon_(it.Key, it.Win != null ? desk.Icon(it.Win.Key) : it.App.Icon, r.X + 14, r.Y + 15, 28);
                    Text_(it.Win != null ? it.Win.Title : it.App.Name, R(r.X + 54, r.Y + 8, r.Width - 66, 22), 14, Theme.Text, true);
                    Box(R(r.X + 56, r.Y + 37, 7, 7), Theme.Pc(it.Pc), 3.5f); Text_(it.Pc + (it.Win != null ? ", open now" : ""), R(r.X + 68, r.Y + 30, r.Width - 80, 20), 12.5f, Theme.Muted);
                }
            }
            if (rows > vis) { float bh = Math.Max(24, shelfH * vis / rows), by = y + (shelfH - bh) * scroll / Math.Max(1, rows - vis); Box(R(W - M + 14, by, 5, bh), Theme.Line, 2.5f); }
        }
        static int Rank(string n, string q) { return n.StartsWith(q, StringComparison.OrdinalIgnoreCase) ? 0 : n.IndexOf(" " + q, StringComparison.OrdinalIgnoreCase) >= 0 ? 1 : 2; }

        // ---- doing things

        void Go(DeskWin w)
        {
            Hide(); Portal p = eng.Portals.Get(w.Key);
            if (p != null) { if (Native.IsIconic(p.Hwnd)) p.WindowState = FormWindowState.Normal; WindowShare.Raise(p.Hwnd, true); p.Activate(); return; }
            eng.Command(w.Pc, Msg.RaiseWin, delegate(BinaryWriter b) { b.Write(w.Id); });
            if (w.On != "" && !Theme.Same(w.On, eng.Cfg.Name) && w.Slot >= 0) eng.GoTo(w.On, w.Slot, Math.Max(.02, Math.Min(.98, w.X + w.W / 2)), Math.Max(.02, Math.Min(.98, w.Y + w.H / 2)));
        }
        void Open(Item it)
        {
            if (it.Win != null && it.Win.On != "" && !it.Win.Min && !eng.IsFar(it.Win.On)) { Go(it.Win); return; }
            Put p = new Put(); p.Slot = slotHere; Hide(); Drop(it, eng.Cfg.Name, p);
        }
        void Drop(Item it, string to, Put p)
        {
            if (it.App != null) { eng.Command(it.App.Pc, Msg.Launch, delegate(BinaryWriter b) { b.Write(it.App.Id); b.Write(to); p.Write(b); }); if (Visible) Soon(); return; }
            eng.Command(it.Win.Pc, Msg.PutWin, delegate(BinaryWriter b) { b.Write(it.Win.Id); b.Write(to); p.Write(b); });
        }

        protected override bool ProcessCmdKey(ref Message m, Keys k)
        {
            bool find = query.Trim() != "";
            if (k == Keys.Escape) { if (Dragging) CancelDrag(); else if (query != "") query = ""; else { Hide(); return true; } Invalidate(); return true; }
            if (k == Keys.Back) { if (query != "") query = query.Substring(0, query.Length - 1); pick = scroll = 0; Invalidate(); return true; }
            if (find && k == Keys.Enter && pick < shelf.Count) { Open(shelf[pick]); return true; }
            if (find && (k == Keys.Left || k == Keys.Right || k == Keys.Up || k == Keys.Down))
            {
                pick = Math.Max(0, Math.Min(shelf.Count - 1, pick + (k == Keys.Left ? -1 : k == Keys.Right ? 1 : k == Keys.Up ? -cols : cols)));
                while (pick / cols < scroll) scroll--; while (items.Count > 0 && !items.Exists(delegate(Item i) { return !i.Stage && i == shelf[pick]; }) && pick / cols > scroll + 1) scroll++;
                Invalidate(); return true;
            }
            return base.ProcessCmdKey(ref m, k);
        }
        protected override void OnKeyPress(KeyPressEventArgs e) { base.OnKeyPress(e); if (e.KeyChar < 32 || query.Length > 60 || (e.KeyChar == ' ' && query == "")) return; query += e.KeyChar; pick = scroll = 0; e.Handled = true; Invalidate(); }
        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); scroll = Math.Max(0, scroll - Math.Sign(e.Delta)); Invalidate(); }

        // ---- dragging

        Item held; Point downAt; PointF grip; Bitmap still; Rectangle lastDirty; int overMon = -1; Put drop; string dropText = "";
        bool Dragging { get { return still != null; } }
        void CancelDrag() { held = null; overMon = -1; drop = null; if (still != null) { still.Dispose(); still = null; Cursor = Cursors.Default; Capture = false; } }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e); held = null; if (e.Button != MouseButtons.Left) return;
            string k = KeyAt(e.Location);
            for (int i = items.Count - 1; i >= 0; i--) if (items[i].Key == k) { held = items[i]; downAt = e.Location; RectangleF r = S(items[i].R); grip = new PointF((e.X - r.X) / r.Width, (e.Y - r.Y) / r.Height); break; }
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (held != null && !Dragging && (Math.Abs(e.X - downAt.X) > 6 || Math.Abs(e.Y - downAt.Y) > 6))
            {
                still = new Bitmap(ClientSize.Width, ClientSize.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                using (Graphics g = Graphics.FromImage(still)) Render(g);
                Cursor = Cursors.SizeAll; Capture = true; lastDirty = ClientRectangle;
            }
            if (!Dragging) { base.OnMouseMove(e); return; }
            Target(e.Location);
            Rectangle d = DirtyArea(e.Location); Invalidate(Rectangle.Union(d, lastDirty)); lastDirty = d;
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (!Dragging) { held = null; base.OnMouseUp(e); return; }
            Item it = held; Target(e.Location); int m = overMon; Put p = drop; CancelDrag(); ClearPress(); Invalidate();
            Layout l = eng.CurrentLayout; if (m < 0 || p == null || m >= l.Owners.Length) return;
            Drop(it, l.Owners[m], p); Soon();
            // Show the result straight away; the next refresh confirms it.
            if (it.Win != null) { it.Win.On = l.Owners[m]; it.Win.Min = false; it.Win.Slot = m; if (p.Snap) { it.Win.X = p.X; it.Win.Y = p.Y; it.Win.W = p.W; it.Win.H = p.H; } else { float w = it.Win.W > 0 ? it.Win.W : .4f, h = it.Win.H > 0 ? it.Win.H : .5f; it.Win.X = Math.Max(0, Math.Min(1 - w, p.X - w / 2)); it.Win.Y = Math.Max(0, Math.Min(1 - h, p.Y - h / 2)); it.Win.W = w; it.Win.H = h; } it.Win.Z = -1; }
        }

        static Put Zone(int slot, float x, float y, float w, float h) { Put p = new Put(); p.Slot = slot; p.X = x; p.Y = y; p.W = w; p.H = h; return p; }
        void Target(Point at)
        {
            overMon = -1; drop = null; dropText = "";
            for (int i = 0; i < mons.Length; i++)
            {
                RectangleF m = S(mons[i]); if (!RectangleF.Inflate(m, 8 * K, 8 * K).Contains(at)) continue;
                float x = Math.Max(0, Math.Min(1, (at.X - m.X) / m.Width)), y = Math.Max(0, Math.Min(1, (at.Y - m.Y) / m.Height)); overMon = i;
                if ((ModifierKeys & Keys.Shift) != 0) { int c = Math.Min(2, (int)(x * 3)); drop = Zone(i, c / 3f, 0, 1 / 3f, 1); dropText = c == 0 ? "Left third" : c == 1 ? "Middle third" : "Right third"; return; }
                bool l = x < .16f, r = x > .84f, t = y < .2f, b = y > .8f;
                if (l || r) { drop = Zone(i, l ? 0 : .5f, b ? .5f : 0, .5f, t || b ? .5f : 1); dropText = (t ? "Top " : b ? "Bottom " : "") + (l ? "left" : "right") + (t || b ? " quarter" : " half"); if (!t && !b) dropText = l ? "Left half" : "Right half"; }
                else if (y < .12f) { drop = Zone(i, 0, 0, 1, 1); dropText = "Fill the screen"; }
                else if (y > .88f) { drop = Zone(i, 0, .5f, 1, .5f); dropText = "Bottom half"; }
                else { drop = new Put(); drop.Slot = i; drop.X = x; drop.Y = y; dropText = "Place here"; }
                return;
            }
        }

        RectangleF Ghost(Point at)
        {
            float a = held.Win != null ? held.Win.Aspect : 3.2f, w = held.Win != null ? 240 : 200, h = held.Win != null ? w / a : 54; if (h > 200) { h = 200; w = h * a; }
            return R(at.X / K - w * Math.Max(.1f, Math.Min(.9f, grip.X)), at.Y / K - h * Math.Max(.1f, Math.Min(.9f, grip.Y)), w, h);
        }
        Rectangle DirtyArea(Point at)
        {
            RectangleF r = RectangleF.Inflate(S(Ghost(at)), 12 * K, 12 * K); if (overMon >= 0) r = RectangleF.Union(r, RectangleF.Inflate(S(mons[overMon]), 12 * K, 12 * K)); return Rectangle.Ceiling(r);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            if (!Dragging) { base.OnPaint(e); return; }
            G = e.Graphics; G.CompositingMode = CompositingMode.SourceCopy; G.DrawImage(still, e.ClipRectangle, e.ClipRectangle, GraphicsUnit.Pixel); G.CompositingMode = CompositingMode.SourceOver; G.SmoothingMode = SmoothingMode.AntiAlias;
            Point at = PointToClient(MousePosition); Color c = Theme.Pc(held.Pc);
            if (overMon >= 0 && drop != null)
            {
                RectangleF m = RectangleF.Inflate(mons[overMon], -6, -6);
                if (drop.Snap)
                {
                    RectangleF z = RectangleF.Inflate(R(m.X + drop.X * m.Width, m.Y + drop.Y * m.Height, drop.W * m.Width, drop.H * m.Height), -3, -3);
                    using (GraphicsPath p = Theme.Round(S(z), 10 * K)) { using (SolidBrush b = new SolidBrush(Color.FromArgb(110, c))) G.FillPath(b, p); using (Pen n = new Pen(c, 2.5f * K)) G.DrawPath(n, p); }
                }
                float w = Measure(dropText, 15, true) + 32; RectangleF t = R(m.X + (m.Width - w) / 2, m.Bottom - 50, w, 36); Box(t, Theme.Text, 10); Text_(dropText, t, 15, Theme.Back, true, Mid);
            }
            RectangleF g = Ghost(at);
            if (held.Win != null) Window(held.Win, g, 9, true);
            else { Box(g, Theme.Raised, 12, c, 2); Icon_(held.Key, held.App.Icon, g.X + 12, g.Y + 13, 28); Text_(held.App.Name, R(g.X + 50, g.Y, g.Width - 58, g.Height), 14, Theme.Text, true); }
        }
        protected override void Dispose(bool d) { if (d) { poll.Dispose(); ClearPics(); } base.Dispose(d); }
    }
}
