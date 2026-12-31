// The PC a window runs on: streams windows to whichever PC is showing them, and carries out what's done to them there.
// Also moves windows off a screen this PC has just given away, and puts them back later.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace DeskFlip
{
    // Where a window should go: a monitor, and either part of it (W > 0) or just a centre point.
    class Put
    {
        public int Slot = -1; public float X = -1, Y = -1, W, H;
        public bool Snap { get { return W > 0; } }
        public bool Full { get { return W > .99f && H > .99f; } }
        public void Write(BinaryWriter w) { w.Write(Slot); w.Write(X); w.Write(Y); w.Write(W); w.Write(H); }
        public static Put Read(BinaryReader r) { Put p = new Put(); p.Slot = r.ReadInt32(); p.X = r.ReadSingle(); p.Y = r.ReadSingle(); p.W = r.ReadSingle(); p.H = r.ReadSingle(); return p; }

        // Pixels on this PC, given a window's current size. Empty if that monitor isn't here.
        public Rectangle On(Layout l, Size size)
        {
            int i = l.RectOfSlot(Slot);
            if (i < 0) return Rectangle.Empty;
            Rectangle a = Work(l.Rects[i]);
            if (Snap) return Rectangle.FromLTRB(a.Left + (int)Math.Round(X * a.Width), a.Top + (int)Math.Round(Y * a.Height), a.Left + (int)Math.Round((X + W) * a.Width), a.Top + (int)Math.Round((Y + H) * a.Height));
            int w = Math.Min(size.Width, a.Width), h = Math.Min(size.Height, a.Height);
            int cx = X < 0 ? a.Left + a.Width / 2 : a.Left + (int)(X * a.Width), cy = Y < 0 ? a.Top + a.Height / 2 : a.Top + (int)(Y * a.Height);
            return new Rectangle(Math.Max(a.Left, Math.Min(a.Right - w, cx - w / 2)), Math.Max(a.Top, Math.Min(a.Bottom - h, cy - h / 2)), w, h);
        }
        // The monitor without its taskbar.
        public static Rectangle Work(Rectangle mon)
        {
            Rectangle w = System.Windows.Forms.Screen.FromRectangle(mon).WorkingArea;
            return mon.Contains(w) ? w : mon;
        }
    }

    partial class WindowShare
    {
        class Pin { public string To; public Native.WINDOWPLACEMENT Was; public Put Put = new Put(); public bool Grab, Max; public int Gx, Gy; public Native.RECT At; }

        readonly Engine eng;
        readonly object gate = new object();
        readonly Dictionary<IntPtr, Pin> pins = new Dictionary<IntPtr, Pin>();
        readonly Dictionary<IntPtr, WindowStream> streams = new Dictionary<IntPtr, WindowStream>();
        readonly uint myPid = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
        volatile bool stop; IntPtr hovered;
        public volatile int Hot;    // tick of the last input from a shared window

        public bool Lends(string pc) { lock (gate) foreach (Pin p in pins.Values) if (Layout.Same(p.To, pc)) return true; return false; }
        public WindowShare(Engine e) { eng = e; }
        public void Start() { Thread t = new Thread(Loop); t.IsBackground = true; t.Name = "windows"; t.Start(); t = new Thread(Throws); t.IsBackground = true; t.Name = "throws"; t.Start(); }
        public void Stop() { stop = true; lock (gate) foreach (WindowStream s in streams.Values) s.Stop(); }

        static string Class(IntPtr h) { StringBuilder s = new StringBuilder(64); Native.GetClassName(h, s, 64); return s.ToString(); }
        public static string Title(IntPtr h) { StringBuilder s = new StringBuilder(300); Native.GetWindowText(h, s, 300); return s.ToString(); }
        static bool Cloaked(IntPtr h) { try { int c; return Native.DwmGetWindowAttribute(h, 14, out c, 4) == 0 && c != 0; } catch { return false; } }

        // What's actually drawn, without the invisible resize border Windows adds.
        // Handles -1 to -16 stand for this PC's monitors, so a whole screen can be shown elsewhere like a window.
        public static volatile Rectangle[] Screens = new Rectangle[0];
        public static bool IsScreen(IntPtr h) { long n = h.ToInt64(); return n < 0 && n >= -16; }
        public static Rectangle Bounds(IntPtr h)
        {
            if (IsScreen(h)) { Rectangle[] s = Screens; int i = (int)(-1 - h.ToInt64()); return i < s.Length ? s[i] : Rectangle.Empty; }
            Native.RECT r = new Native.RECT();
            bool ok = false;
            try { ok = Native.DwmGetWindowAttribute(h, 9, out r, 16) == 0 && r.Right > r.Left; } catch { }
            if (!ok) Native.GetWindowRect(h, out r);
            return Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
        }

        // An ordinary application window the user would think of as "a window".
        public bool IsApp(IntPtr h)
        {
            if (!Native.IsWindowVisible(h) || Native.GetWindow(h, 4) != IntPtr.Zero) return false;
            uint pid; Native.GetWindowThreadProcessId(h, out pid);
            if (pid == myPid) return false;
            if ((Native.GetWindowLong(h, -20) & 0x80) != 0 || Title(h) == "" || Cloaked(h)) return false;
            string c = Class(h);
            return c != "Progman" && c != "WorkerW" && c != "Shell_TrayWnd" && c != "Shell_SecondaryTrayWnd" && c != "Windows.UI.Core.CoreWindow" && c != "#32769";
        }

        public static IntPtr MovingWindow()
        {
            Native.GUITHREADINFO g = new Native.GUITHREADINFO();
            g.cbSize = Marshal.SizeOf(typeof(Native.GUITHREADINFO));
            return Native.GetGUIThreadInfo(0, ref g) && (g.flags & 2) != 0 ? Native.GetAncestor(g.moveSize, 2) : IntPtr.Zero;
        }
        static Point Center(Rectangle r) { return new Point(r.Left + r.Width / 2, r.Top + r.Height / 2); }
        static bool Zoomed(IntPtr h) { return Placement(h).showCmd == 3; }

        void Loop()
        {
            int tick = 0;
            while (!stop)
            {
                try
                {
                    if (tick % 33 == 0) eng.CheckDisplays();
                    Layout l = eng.CurrentLayout; Screens = l.Rects;
                    bool any; lock (gate) any = pins.Count > 0 || streams.Count > 0;
                    if (any && tick % 2 == 0) Reconcile(l);
                    if (launches.Count > 0 && tick % 4 == 0) CatchLaunched();
                    if (eng.Cfg.BringWindows && tick % 9 == 0) Rescue(l);
                    if (before != null && tick % 16 == 0) MindTheDesk();
                    if (tick % 4 == 2) Remember(l, tick % 32 == 10);
                }
                catch (Exception e) { Log.Write("windows: " + e.Message); }
                tick++;
                Thread.Sleep(30);
            }
        }

        // ---- used from far away, this PC is left as it was found
        // Every window's place is noted before the first one is touched, and put back when the distant PC has gone or somebody sits down here.

        class Kept { public IntPtr H; public Native.WINDOWPLACEMENT P; public Native.RECT R; }
        List<Kept> before; int farAt; string beforeOn = "";
        void NoteTheDesk()
        {
            farAt = Environment.TickCount; if (before != null) return; List<Kept> l = new List<Kept>();
            Native.EnumWindows(delegate(IntPtr h, IntPtr z) { Pin p; bool lent; lock (gate) lent = pins.TryGetValue(h, out p); if (IsApp(h) && !lent) { Kept k = new Kept(); k.H = h; k.P = Placement(h); Native.GetWindowRect(h, out k.R); l.Add(k); } return true; }, IntPtr.Zero);
            before = l; beforeOn = Desk(eng.CurrentLayout);
        }
        void MindTheDesk()
        {
            bool used = false; List<string> to = new List<string>(); lock (gate) foreach (WindowStream w in streams.Values) to.Add(w.To); foreach (string t in to) if (eng.IsFar(t)) used = true;
            int now = Environment.TickCount; if (used) { farAt = now; return; } int gone = unchecked(now - farAt); if (gone > 45000 || gone > 4000 && Engine.IdleSeconds(eng.InputHook) < 2) RestoreTheDesk();
        }
        public void RestoreTheDesk()
        {
            List<Kept> l = before; before = null; if (l == null) return;
            // Otherwise they'd set off again as soon as that PC is back.
            lock (gate) foreach (IntPtr h in new List<IntPtr>(pins.Keys)) { Peer p = eng.Net.Find(pins[h].To); if (p == null && !eng.CurrentLayout.Shows(pins[h].To) || p != null && !eng.IsNear(p)) { WindowStream w; if (streams.TryGetValue(h, out w)) { w.Stop(); streams.Remove(h); } pins.Remove(h); } }
            // Its screens have changed since: these places are for when they're back.
            if (Desk(eng.CurrentLayout) != beforeOn) { if (beforeOn != "") lock (desks) desks[beforeOn] = l; return; }
            AtOnce(delegate { PutAllBack(l, false); });
        }
        int PutAllBack(List<Kept> l, bool carefully)
        {
            int moved = 0; HashSet<IntPtr> wrong = new HashSet<IntPtr>(); foreach (Kept k in l) if (Native.IsWindow(k.H) && Native.IsWindowVisible(k.H) && Moved(k)) wrong.Add(k.H); if (wrong.Count == 0) return 0; IntPtr top = Native.GetForegroundWindow(); bool busy = carefully && Engine.IdleSeconds(eng.InputHook) < 2;
            for (int i = l.Count - 1; i >= 0; i--)
            {
                Kept k = l[i]; if (!Native.IsWindow(k.H) || !Native.IsWindowVisible(k.H)) continue; Pin pin; lock (gate) if (pins.TryGetValue(k.H, out pin)) continue;
                if (Native.IsHungAppWindow(k.H) || busy && k.H == top) continue;      // the one being used right now is left alone
                if (wrong.Contains(k.H))
                {
                    moved++; Native.WINDOWPLACEMENT p = k.P; p.flags = 4 | (k.P.flags & 2); p.showCmd = k.P.showCmd == 2 ? 7 : 4; Native.SetWindowPlacement(k.H, ref p);
                    if (k.P.showCmd != 2 && Native.IsIconic(k.H)) { Native.ShowWindowAsync(k.H, 4); for (int n = 0; n < 20 && Native.IsIconic(k.H); n++) Thread.Sleep(10); if (Native.IsIconic(k.H)) Native.ShowWindowAsync(k.H, 9); }
                    if (k.P.showCmd == 3)
                    {
                        // A maximized window can belong to another screen than the size it goes back to.
                        Layout on = eng.CurrentLayout; Point c = new Point((k.R.Left + k.R.Right) / 2, (k.R.Top + k.R.Bottom) / 2), n = Center(Bounds(k.H)); int at = on.IndexAt(c.X, c.Y); if (at >= 0 && at != on.IndexAt(n.X, n.Y)) Native.SetWindowPos(k.H, IntPtr.Zero, on.Rects[at].Left + 40, on.Rects[at].Top + 40, 0, 0, 0x4015); Native.ShowWindowAsync(k.H, 3);
                    }
                    else if (k.P.showCmd == 2) { if (!Native.IsIconic(k.H)) Native.ShowWindowAsync(k.H, 7); }
                    else if (k.P.showCmd == 1) Native.SetWindowPos(k.H, IntPtr.Zero, k.R.Left, k.R.Top, k.R.Right - k.R.Left, k.R.Bottom - k.R.Top, 0x4014);      // also when it was snapped to half the screen
                }
                if (k.P.showCmd != 2) Native.SetWindowPos(k.H, IntPtr.Zero, 0, 0, 0, 0, 0x4013);      // from the back to the front, so they overlap as they did
            }
            if (moved > 0) Log.Write("Put " + moved + (moved == 1 ? " window" : " windows") + " back where you left them"); return moved;
        }

        // ---- lending windows out and getting them back

        // Shows a window on another PC. With grab, the pointer keeps hold of it there, at gx,gy inside the window.
        public void Lend(IntPtr h, string to, Put put, bool grab, int gx, int gy)
        {
            bool screen = IsScreen(h);
            if (!eng.Cfg.ShareWindows || !screen && !IsApp(h) || screen && Bounds(h).IsEmpty || eng.Net.Find(to) == null) return;
            if (eng.IsFar(to)) NoteTheDesk(); WindowStream live = null;
            lock (gate)
            {
                Pin p;
                if (pins.TryGetValue(h, out p) && Layout.Same(p.To, to)) { p.Put = put; p.Grab = grab; streams.TryGetValue(h, out live); }
                else
                {
                    p = new Pin(); p.To = to; if (!screen) { p.Was = Placement(h); Native.GetWindowRect(h, out p.At); } p.Put = put; p.Grab = grab; p.Gx = gx; p.Gy = gy;
                    p.Max = p.Was.showCmd == 3 && !put.Snap && !grab;
                    pins[h] = p;
                    Log.Write("Showing a window on " + to);
                }
            }
            if (live != null) { live.Send(Msg.WinPut, delegate(BinaryWriter w) { put.Write(w); }); return; }
            if (screen) { Reconcile(eng.CurrentLayout); return; }
            for (int i = 0; i < 24 && MovingWindow() == h; i++) Thread.Sleep(10);      // let its own drag finish
            if (Placement(h).showCmd != 1) Native.ShowWindowAsync(h, 4);
            House(h, Size.Empty);
            Reconcile(eng.CurrentLayout);
        }

        // A lent window lives in the corner of a screen nobody is looking at. All of it must be on the desktop to be clickable.
        void House(IntPtr h, Size want)
        {
            Layout l = eng.CurrentLayout; int at = -1, own = -1;
            for (int i = 0; i < l.Rects.Length; i++) { if (l.Mine(l.SlotOf[i]) && l.OwnAny) { if (own < 0) own = i; } else if (at < 0) at = i; }
            bool visible = at < 0; if (visible) at = Math.Max(0, own);
            if (l.Rects.Length == 0) return;
            Rectangle b = Bounds(h), r = l.Rects[at]; Native.RECT f; Native.GetWindowRect(h, out f);
            int bl = b.Left - f.Left, bt = b.Top - f.Top, bw = f.Right - f.Left - b.Width, bh = f.Bottom - f.Top - b.Height;
            if (want.IsEmpty) want = b.Size;
            Native.SetWindowPos(h, visible ? new IntPtr(1) : IntPtr.Zero, r.Left - bl, r.Top - bt, want.Width + bw, want.Height + bh, 0x4000u | 0x400 | 0x10 | (visible ? 0u : 4u));
        }

        public bool Lent(IntPtr h) { lock (gate) return pins.ContainsKey(h); }
        public void Unlend(IntPtr h, string from) { Pin p; lock (gate) if (!pins.TryGetValue(h, out p) || !Layout.Same(p.To, from)) return; Forget(h); }
        void Forget(IntPtr h) { lock (gate) { pins.Remove(h); WindowStream s; if (streams.TryGetValue(h, out s)) { s.Stop(); streams.Remove(h); } } }

        // Puts one of this PC's own windows somewhere on this PC's screens.
        void PutHere(IntPtr h, Put put, bool raise)
        {
            Pin p; lock (gate) pins.TryGetValue(h, out p);
            bool lent = p != null; Forget(h);
            Layout l = eng.CurrentLayout;
            if (Native.IsIconic(h) || Zoomed(h)) { Native.ShowWindowAsync(h, 9); for (int i = 0; i < 20 && (Native.IsIconic(h) || Zoomed(h)); i++) Thread.Sleep(10); if (Zoomed(h)) { Native.ShowWindowAsync(h, 4); Thread.Sleep(40); } }
            Rectangle b = Bounds(h), to = put.On(l, b.Size);
            if (to.IsEmpty)
            {
                if (lent) { Native.WINDOWPLACEMENT w = p.Was; w.flags = 4; bool max = w.showCmd == 3; w.showCmd = 4; Native.SetWindowPlacement(h, ref w); if (max) Native.ShowWindowAsync(h, 3); else if (p.Was.showCmd == 1) Native.SetWindowPos(h, IntPtr.Zero, p.At.Left, p.At.Top, p.At.Right - p.At.Left, p.At.Bottom - p.At.Top, 0x4014); }
            }
            else Fit(h, to, put.Full);
            if (raise) { if (eng.Arranging) eng.Placed = h; Raise(h, !eng.Arranging); }
        }

        static void Fit(IntPtr h, Rectangle to, bool max)
        {
            Rectangle b = Bounds(h); Native.RECT f; Native.GetWindowRect(h, out f);
            if (max) to.Inflate(-to.Width / 8, -to.Height / 8);
            Native.SetWindowPos(h, IntPtr.Zero, to.Left - (b.Left - f.Left), to.Top - (b.Top - f.Top), to.Width + (f.Right - f.Left - b.Width), to.Height + (f.Bottom - f.Top - b.Height), 0x4000 | 0x10 | 4);
            if (max) Native.ShowWindowAsync(h, 3);
        }

        // Hotkey: send the active window to the other PC's screen.
        public string SendActive()
        {
            if (!eng.Cfg.ShareWindows) return "Sharing windows is turned off";
            IntPtr h = Native.GetAncestor(Native.GetForegroundWindow(), 3);
            if (h == IntPtr.Zero || !IsApp(h)) return "No window to send";
            Layout l = eng.CurrentLayout; int s = l.FirstForeign();
            if (s < 0) return "Every screen is showing this PC. Split them first, or use Desk view.";
            Rectangle b = Bounds(h); int at = l.IndexAt(Center(b).X, Center(b).Y); Put put = new Put(); put.Slot = s;
            if (at >= 0) { put.X = (Center(b).X - l.Rects[at].Left) / (float)l.Rects[at].Width; put.Y = (Center(b).Y - l.Rects[at].Top) / (float)l.Rects[at].Height; }
            string to = l.Owners[s];
            Later.Do(delegate { Lend(h, to, put, false, 0, 0); });
            return "";
        }

        static Native.WINDOWPLACEMENT Placement(IntPtr h)
        {
            Native.WINDOWPLACEMENT p = new Native.WINDOWPLACEMENT(); p.length = Marshal.SizeOf(typeof(Native.WINDOWPLACEMENT));
            Native.GetWindowPlacement(h, ref p); return p;
        }

        // Same relative spot on another monitor, keeping a maximized window maximized.
        static void MoveTo(IntPtr h, Layout l, int rect)
        {
            Native.WINDOWPLACEMENT p = Placement(h);
            Rectangle b = Bounds(h), to = l.Rects[rect];
            int from = l.IndexAt(Center(b).X, Center(b).Y);
            Rectangle src = from >= 0 ? l.Rects[from] : to;
            bool max = p.showCmd == 3, min = Native.IsIconic(h); if (min) { Rectangle q = Rectangle.FromLTRB(p.normal.Left, p.normal.Top, p.normal.Right, p.normal.Bottom); from = l.IndexAt(Center(q).X, Center(q).Y); src = from >= 0 ? l.Rects[from] : to; }
            Rectangle n = Rectangle.FromLTRB(p.normal.Left, p.normal.Top, p.normal.Right, p.normal.Bottom);
            if (!max && !min) { Native.RECT r; Native.GetWindowRect(h, out r); n = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom); }
            int w = Math.Min(n.Width, to.Width), hh = Math.Min(n.Height, to.Height);
            int x = Math.Max(to.Left - 8, Math.Min(to.Right - w + 8, to.Left + n.Left - src.Left)), y = Math.Max(to.Top, Math.Min(to.Bottom - hh, to.Top + n.Top - src.Top));
            p.normal.Left = x; p.normal.Top = y; p.normal.Right = x + w; p.normal.Bottom = y + hh;
            if (min) { p.flags = 4 | (p.flags & 2); p.showCmd = 7; Native.SetWindowPlacement(h, ref p); return; }      // it stays minimized, and opens where you can see it
            p.flags = 4; p.showCmd = 4;
            Native.SetWindowPlacement(h, ref p);
            // Placement can be off by a taskbar at the top or left; position in screen terms to settle it.
            Native.SetWindowPos(h, IntPtr.Zero, x, y, w, hh, 0x4000 | 0x10 | 0x4);
            if (max) Native.ShowWindowAsync(h, 3);
        }

        // ---- keeping the right set of windows streaming

        void Reconcile(Layout l)
        {
            Dictionary<IntPtr, WindowStream> want = new Dictionary<IntPtr, WindowStream>();
            lock (gate)
            {
                List<IntPtr> gone = new List<IntPtr>();
                HashSet<uint> pids = new HashSet<uint>();
                foreach (KeyValuePair<IntPtr, Pin> k in pins)
                {
                    IntPtr h = k.Key; Pin pin = k.Value;
                    bool screen = IsScreen(h);
                    if (screen ? Bounds(h).IsEmpty : !Native.IsWindow(h) || !Native.IsWindowVisible(h)) { gone.Add(h); continue; }
                    if (!l.Shows(pin.To) && !eng.IsFar(pin.To) || eng.Net.Find(pin.To) == null) continue;      // that PC isn't on any screen right now
                    WindowStream st;
                    if (!streams.TryGetValue(h, out st) || st.Dead || !Layout.Same(st.To, pin.To))
                    {
                        if (st != null) st.Stop();
                        st = new WindowStream(eng, this, h, pin.To, false);
                        st.Put = pin.Put; st.Grab = pin.Grab; st.Gx = pin.Gx; st.Gy = pin.Gy; st.Max = pin.Max;
                        pin.Put = new Put(); pin.Grab = pin.Max = false;
                        streams[h] = st; st.Start();
                    }
                    want[h] = st;
                    if (screen) continue;
                    uint pid; Native.GetWindowThreadProcessId(h, out pid); pids.Add(pid);
                }
                foreach (IntPtr h in gone) pins.Remove(h);

                // Menus, dropdowns and dialogs are separate windows. Bring those along with their app.
                if (want.Count > 0)
                    Native.EnumWindows(delegate(IntPtr h, IntPtr z)
                    {
                        if (want.ContainsKey(h) || !Native.IsWindowVisible(h) || Native.IsIconic(h)) return true;
                        uint pid; Native.GetWindowThreadProcessId(h, out pid);
                        if (!pids.Contains(pid)) return true;
                        IntPtr root = Native.GetAncestor(h, 3);
                        int st = Native.GetWindowLong(h, -16), ex = Native.GetWindowLong(h, -20);
                        WindowStream parent;
                        bool owned = want.TryGetValue(root, out parent) && root != h;
                        bool popup = (st & unchecked((int)0x80000000)) != 0 && (st & 0xC00000) != 0xC00000;
                        if (!owned && !popup) return true;
                        if ((ex & 0x20) != 0 || Cloaked(h)) return true;       // shadows and click-through layers
                        Rectangle b = Bounds(h);
                        if (b.Width < 4 || b.Height < 4) return true;
                        if (parent == null)
                        {
                            // Lent windows are stacked in one corner, so go by the one in use.
                            WindowStream hov; if (want.TryGetValue(hovered, out hov) && hov.Pid == pid) parent = hov;
                            else foreach (WindowStream s in want.Values) if (!s.Popup && !s.Screen && s.Pid == pid && Rectangle.Inflate(s.Last, 40, 40).IntersectsWith(b)) { parent = s; break; }
                        }
                        if (parent == null || parent.Screen || !Rectangle.Inflate(parent.Last, 200, 200).IntersectsWith(b)) return true;
                        WindowStream w;
                        if (!streams.TryGetValue(h, out w) || w.Dead) { w = new WindowStream(eng, this, h, parent.To, true); w.Parent = parent.Hwnd; streams[h] = w; w.Start(); }
                        want[h] = w;
                        return true;
                    }, IntPtr.Zero);

                foreach (IntPtr h in new List<IntPtr>(streams.Keys))
                {
                    WindowStream w;
                    if (!want.TryGetValue(h, out w) || w != streams[h] || w.Dead) { streams[h].Stop(); streams.Remove(h); }
                }
            }
        }

        public bool Serves(Peer p) { lock (gate) foreach (WindowStream s in streams.Values) if (Layout.Same(s.To, p.Name)) return true; return false; }
        public int Count { get { lock (gate) return streams.Count; } }

        // ---- requests from the PC showing the window

        readonly Dictionary<Peer, Road> roads = new Dictionary<Peer, Road>();
        public Road RoadTo(Peer p) { lock (roads) { Road x; if (!roads.TryGetValue(p, out x)) { foreach (Peer q in new List<Peer>(roads.Keys)) if (q.Closed) roads.Remove(q); roads[p] = x = new Road(p.Tail || p.Distant ? 1.2e6 : 4e7); } return x; } }
        public void OnAck(Peer p, BinaryReader r) { WindowStream s = Find(p, new IntPtr(r.ReadInt64())); if (s != null) s.Ack(); }
        WindowStream Find(Peer p, IntPtr h) { lock (gate) { WindowStream s; return streams.TryGetValue(h, out s) && Layout.Same(s.To, p.Name) ? s : null; } }

        public void OnMessage(Peer p, Msg t, BinaryReader r)
        {
            IntPtr h = new IntPtr(r.ReadInt64());
            WindowStream s = Find(p, h);
            if (t == Msg.WinFocus && !r.ReadBoolean()) { Injector.ReleaseAll(); eng.SendClipboardTo(p.Name); return; }
            if (s == null) return;
            Hot = Environment.TickCount;
            // Typing meant for a program must not land in a password box that has come up over it.
            if (Secure.On && !s.Screen && t != Msg.WinHome) return;
            switch (t)
            {
                case Msg.WinFocus: hovered = h; Raise(h, true); break;
                case Msg.WinHome:
                {
                    if (s.Screen) { Forget(h); break; }
                    bool grab = r.ReadBoolean(); int gx = r.ReadInt32(), gy = r.ReadInt32(); Put put = Put.Read(r);
                    if (!grab) { Later.Do(delegate { PutHere(h, put, true); }); break; }
                    Forget(h);
                    eng.Grab(h, delegate
                    {
                        Native.POINT c; Native.GetCursorPos(out c); Rectangle b = Bounds(h);
                        Fit(h, new Rectangle(c.X - Math.Min(gx, b.Width - 10), c.Y - gy, b.Width, b.Height), false);
                        Raise(h, true); Thread.Sleep(20);
                    });
                    break;
                }
                case Msg.WinRestore: Native.ShowWindowAsync(h, 4); break;
                case Msg.WinSize:
                {
                    if (s.Screen) break;
                    int w = r.ReadInt32(), hh = r.ReadInt32();
                    if (w < 40 || hh < 20 || w > 8192 || hh > 8192 || s.Full) break;
                    if (Zoomed(h)) Native.ShowWindowAsync(h, 4);
                    House(h, new Size(w, hh)); break;
                }
                case Msg.WinMouse:
                {
                    int x = r.ReadInt32(), y = r.ReadInt32(); Point at = Spot(s, x, y);
                    if (hovered != h && !s.Popup) { hovered = h; Raise(h, false); }
                    Injector.MoveTo(at.X, at.Y);
                    if (!s.Popup && (!s.Screen || (p.State & PcState.Parts) != 0) && !Injector.AnyButton) HitSoon(p, h, x, y, at, false);
                    break;
                }
                case Msg.WinAsk: { int x = r.ReadInt32(), y = r.ReadInt32(); HitSoon(p, h, x, y, Spot(s, x, y), true); break; }
                case Msg.WinButton:
                {
                    int x = r.ReadInt32(), y = r.ReadInt32(); uint f = r.ReadUInt32(), d = r.ReadUInt32();
                    bool down = f == 2 || f == 8 || f == 32 || f == 128;
                    if (down && !s.Popup) { hovered = h; Raise(h, false); }
                    Point at = Spot(s, x, y); Injector.MoveTo(at.X, at.Y);
                    if (!s.Popup && !s.Screen && eng.Links != null) { Links.Point_ to; to.X = at.X; to.Y = at.Y; if (eng.Links.Press(f, h, to, false)) break; }
                    s.PressedAt = f == 2 && !s.Popup && !s.Screen ? Bounds(h) : Rectangle.Empty; Injector.Button(f, d); if (!s.PressedAt.IsEmpty) s.WatchPress(); break;
                }
                case Msg.WinWheel: { int d = r.ReadInt32(); Injector.Wheel(d, r.ReadBoolean()); break; }
                case Msg.WinKey: { ushort vk = r.ReadUInt16(), sc = r.ReadUInt16(); bool ext = r.ReadBoolean(), up = r.ReadBoolean(); if (!up && !s.Screen) KeepFront(h);
                    if (r.BaseStream.Position < r.BaseStream.Length) Injector.MatchLocks(r.ReadByte());
                    if (vk == 0xE7) Injector.Char(sc); else Injector.Key(vk, sc, ext, up); break; }
            }
        }

        // Pixels inside the window; for a menu or dialog, inside the window it belongs to, which holds still while it's dragged.
        static Point Spot(WindowStream s, int x, int y) { Rectangle b = Bounds(s.Popup ? s.Parent : s.Hwnd); return new Point(b.Left + x, b.Top + y); }

        // A busy program can take a while to answer, so asking mustn't hold up the pointer. Only the newest move matters; a click always gets its answer.
        readonly Queue<Action> asks = new Queue<Action>(); Action newest; bool asking;
        void HitSoon(Peer p, IntPtr h, int x, int y, Point at, bool must)
        {
            Action a = delegate { Hit(p, h, x, y, at); };
            lock (asks) { if (must) { asks.Enqueue(a); newest = null; } else newest = a; if (asking) return; asking = true; }
            Later.Do(delegate
            {
                while (true)
                {
                    Action n; lock (asks) { if (asks.Count > 0) n = asks.Dequeue(); else { n = newest; newest = null; } if (n == null) { asking = false; return; } }
                    try { n(); } catch (Exception e) { Log.Write("Hit test: " + e.Message); }
                }
            });
        }

        // Keys go to whichever window is in front there, so make sure it's the one being typed into, or a dialog of its own.
        int frontTick;
        void KeepFront(IntPtr h)
        {
            if (IsFront(h) || unchecked(Environment.TickCount - frontTick) < 300) return;
            Raise(h, true); frontTick = Environment.TickCount;
        }
        static bool IsFront(IntPtr h)
        {
            IntPtr f = Native.GetForegroundWindow(); if (f == h) return true; if (f == IntPtr.Zero) return false; uint a, b;
            return Native.GetAncestor(f, 3) == Native.GetAncestor(h, 3) || Native.GetWindowThreadProcessId(f, out a) == Native.GetWindowThreadProcessId(h, out b);
        }

        static int Ask(IntPtr h, Point at) { IntPtr r; return Native.SendMessageTimeout(h, 0x84, IntPtr.Zero, new IntPtr(((at.Y & 0xFFFF) << 16) | (at.X & 0xFFFF)), 2, 50, out r) != IntPtr.Zero ? (int)r.ToInt64() : 1; }

        // Teams, Terminal and others draw their own title bar in a window inside the window, and the outer one calls it plain content.
        // Web-based ones lay see-through strips over the parts that drag. So look twice: at what's on top, see-through or not, then underneath.
        public static int Code(IntPtr h, Point at) { return Code(h, at, true); }
        // Looking for a drawn close button asks the program for a description of itself, which slows browsers down. Only where the answer is used.
        static int Code(IntPtr h, Point at, bool close)
        {
            int code = Ask(h, at); if (code != 1) return code; Rectangle b = Bounds(h); if (close && at.X >= b.Right - 70 && at.Y < b.Top + 60 && Links.IsClose(at, b)) return 20;
            foreach (uint skip in new uint[] { 3, 7 })
                for (IntPtr c = h; ; )
                {
                    Native.POINT q = new Native.POINT(); q.X = at.X; q.Y = at.Y; Native.ScreenToClient(c, ref q);
                    IntPtr n = Native.ChildWindowFromPointEx(c, q, skip); if (n == IntPtr.Zero || n == c) break;
                    c = n; if (Ask(c, at) == 2) return 2;
                }
            return 1;
        }

        // Tells the other side whether this spot is a title bar, a button or ordinary content.
        static void Hit(Peer p, IntPtr h, int x, int y, Point at)
        {
            if (IsScreen(h))
            {
                // Where a title bar is, and whose, so the other PC can move that window under the mouse without waiting to see it happen.
                Native.POINT n; n.X = at.X; n.Y = at.Y; IntPtr w = Native.GetAncestor(Native.WindowFromPoint(n), 2); int c = w == IntPtr.Zero || Zoomed(w) || Native.IsIconic(w) || (Native.GetWindowLong(w, -16) & 0xC00000) == 0 ? 1 : Code(w, at, false); Rectangle b = c == 2 ? Bounds(w) : Rectangle.Empty, o = Bounds(h);
                Packet q = new Packet(Msg.WinHit); q.W.Write(h.ToInt64()); q.W.Write(x); q.W.Write(y); q.W.Write(c); q.W.Write(b.X - o.X); q.W.Write(b.Y - o.Y); q.W.Write(b.Width); q.W.Write(b.Height); p.Send(q); return;
            }
            int code = Code(h, at);
            Packet k = new Packet(Msg.WinHit); k.W.Write(h.ToInt64()); k.W.Write(x); k.W.Write(y); k.W.Write(code); p.Send(k);
        }

        public Point? SpotFor(Peer p, long id, int x, int y) { WindowStream s = Find(p, new IntPtr(id)); if (s == null) return null; Raise(s.Hwnd, false); return Spot(s, x, y); }

        public static void Raise(IntPtr h, bool focus)
        {
            if (IsScreen(h)) return;
            if ((Native.GetWindowLong(h, -20) & 8) == 0)
            {
                Native.SetWindowPos(h, new IntPtr(-1), 0, 0, 0, 0, 0x4000 | 0x13);
                Native.SetWindowPos(h, new IntPtr(-2), 0, 0, 0, 0, 0x4000 | 0x13);
            }
            if (!focus) return;
            // With a dialog open, that's what takes the keyboard.
            IntPtr top = Native.GetWindow(h, 6); if (top == IntPtr.Zero || !Native.IsWindowVisible(top)) top = h;
            uint pid, fg = Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out pid), me = Native.GetCurrentThreadId();
            bool a = fg != 0 && fg != me && Native.AttachThreadInput(me, fg, true);
            Native.SetForegroundWindow(top);
            if (a) Native.AttachThreadInput(me, fg, false);
            for (int i = 0; i < 3 && !IsFront(h); i++) { Injector.Tickle(); Native.SetForegroundWindow(top); Thread.Sleep(10); }
        }

        // ---- Desk view: what's open here, and commands for it

        public List<DeskWin> List()
        {
            List<DeskWin> l = new List<DeskWin>(); Layout lay = eng.CurrentLayout; int z = 0;
            Native.EnumWindows(delegate(IntPtr h, IntPtr p)
            {
                if (!IsApp(h) || l.Count >= 80) return true;
                DeskWin w = new DeskWin(); w.Pc = eng.Cfg.Name; w.Id = h.ToInt64(); w.Title = Title(h); w.Z = z++; w.Min = Native.IsIconic(h);
                Rectangle b = Bounds(h); w.Aspect = b.Height > 0 ? b.Width / (float)b.Height : 1.5f;
                Pin pin; lock (gate) pins.TryGetValue(h, out pin);
                if (pin != null) { if (lay.Shows(pin.To) || eng.IsFar(pin.To)) w.On = pin.To; }
                else if (!w.Min) { int i = lay.IndexAt(Center(b).X, Center(b).Y); if (i >= 0 && lay.SlotOf[i] >= 0 && lay.Mine(lay.SlotOf[i])) { w.On = w.Pc; w.Place(lay, i, b); } }
                l.Add(w); return true;
            }, IntPtr.Zero);
            return l;
        }

        public void Command(Msg t, BinaryReader r)
        {
            if (t == Msg.Launch) { string id = r.ReadString(), to = r.ReadString(); Launch(id, to, Put.Read(r)); return; }
            IntPtr h = new IntPtr(r.ReadInt64());
            if (IsScreen(h) ? t != Msg.PutWin : !IsApp(h)) return;
            if (t == Msg.CloseWin) Native.PostMessage(h, 0x10, IntPtr.Zero, IntPtr.Zero);
            else if (t == Msg.RaiseWin) { Native.ShowWindowAsync(h, Native.IsIconic(h) ? 9 : 5); Raise(h, true); }
            else if (t == Msg.PutWin)
            {
                string to = r.ReadString(); Put put = Put.Read(r);
                Later.Do(delegate
                {
                    try { if (Layout.Same(to, eng.Cfg.Name)) PutHere(h, put, true); else Lend(h, to, put, false, 0, 0); }
                    catch (Exception e) { Log.Write("Move window: " + e.Message); }
                });
            }
        }

        // ---- starting programs for another PC

        class Waiting { public string To; public Put Put; public DateTime At; public HashSet<IntPtr> Before; }
        readonly List<Waiting> launches = new List<Waiting>();
        HashSet<IntPtr> Open() { HashSet<IntPtr> s = new HashSet<IntPtr>(); Native.EnumWindows(delegate(IntPtr h, IntPtr z) { if (IsApp(h)) s.Add(h); return true; }, IntPtr.Zero); return s; }

        void Launch(string id, string to, Put put)
        {
            if (!Apps.Known(id)) return;            // only things from this PC's own Start menu
            Waiting w = new Waiting(); w.To = to; w.Put = put; w.At = DateTime.UtcNow; w.Before = Open();
            lock (launches) launches.Add(w);
            try { Apps.Start(id); } catch (Exception e) { Log.Write("Couldn't start " + id + ": " + e.Message); eng.Tell("That didn't start", e.Message); }
        }

        void CatchLaunched()
        {
            HashSet<IntPtr> now = Open();
            lock (launches)
            {
                for (int i = launches.Count - 1; i >= 0; i--)
                {
                    Waiting w = launches[i];
                    if ((DateTime.UtcNow - w.At).TotalSeconds > 20) { launches.RemoveAt(i); continue; }
                    foreach (IntPtr h in now)
                    {
                        if (w.Before.Contains(h)) continue;
                        Rectangle b = Bounds(h); if (b.Width < 120 || b.Height < 80) continue;      // splash screens and the like
                        launches.RemoveAt(i); foreach (Waiting o in launches) o.Before.Add(h);
                        IntPtr win = h; Waiting ww = w;
                        Later.Do(delegate { Thread.Sleep(150); if (Layout.Same(ww.To, eng.Cfg.Name)) PutHere(win, ww.Put, true); else Lend(win, ww.To, ww.Put, false, 0, 0); });
                        break;
                    }
                }
            }
        }

        // ---- windows left behind on a screen that now shows another PC

        // Every window goes to a screen you can see, minimized ones too, so nothing opens where another PC is showing. Their old places are kept in Desks.cs.
        HashSet<IntPtr> astray = new HashSet<IntPtr>();
        void Rescue(Layout l)
        {
            if (!l.AnyForeign || !l.OwnAny || Injector.AnyButton || MovingWindow() != IntPtr.Zero) return;
            int home = -1;
            for (int i = 0; i < l.Rects.Length; i++) if (l.SlotOf[i] >= 0 && l.Mine(l.SlotOf[i])) { home = i; break; }
            if (home < 0) return;
            HashSet<IntPtr> lent; lock (gate) lent = new HashSet<IntPtr>(pins.Keys); HashSet<IntPtr> now = new HashSet<IntPtr>(); List<IntPtr> lost = new List<IntPtr>();
            Native.EnumWindows(delegate(IntPtr h, IntPtr z)
            {
                if (lent.Contains(h) || !Native.IsWindowVisible(h) || !Ours(h) && !IsDialog(h, lent) || Native.IsHungAppWindow(h)) return true;
                Rectangle b = Bounds(h); if (Native.IsIconic(h)) { Native.RECT n = Placement(h).normal; b = Rectangle.FromLTRB(n.Left, n.Top, n.Right, n.Bottom); }
                Point c = Center(b); int s = l.SlotAt(c.X, c.Y);
                if (s < 0 || l.Mine(s)) return true;
                now.Add(h); if (astray.Contains(h)) lost.Add(h);      // seen there twice, so it isn't just on its way to the other PC
                return true;
            }, IntPtr.Zero);
            astray = now; lock (gate) lost.RemoveAll(delegate(IntPtr h) { return pins.ContainsKey(h); });
            if (lost.Count > 0) AtOnce(delegate { for (int i = lost.Count - 1; i >= 0; i--) MoveTo(lost[i], l, home); });      // from the back to the front, so they overlap as they did
            if (lost.Count > 0) Log.Write("Brought " + lost.Count + (lost.Count == 1 ? " window" : " windows") + " over from a screen given away");
        }
        // A program's window, or one from another PC that's shown here.
        bool Ours(IntPtr h) { return IsApp(h) || eng.Portals != null && eng.Portals.Holds(h); }
        bool IsDialog(IntPtr h, HashSet<IntPtr> lent) { IntPtr o = Native.GetWindow(h, 4); if (o == IntPtr.Zero || (Native.GetWindowLong(h, -16) & 0xC00000) != 0xC00000 || Cloaked(h)) return false; uint pid; Native.GetWindowThreadProcessId(h, out pid); return pid != myPid && !lent.Contains(Native.GetAncestor(h, 3)) && !lent.Contains(o); }
    }

    unsafe class WindowStream
    {
        const int TW = 64, TH = 32;
        public readonly IntPtr Hwnd; public readonly string To; public readonly bool Popup, Screen; public readonly uint Pid;
        public volatile bool Dead, Full;
        public IntPtr Parent;
        public Rectangle Last;
        public Rectangle PressedAt;      // where the window was when the button went down in it
        public Put Put = new Put(); public bool Grab, Max; public int Gx, Gy;
        readonly Engine eng; readonly WindowShare owner;
        volatile bool stop; Peer peer;
        int w, h; IntPtr dc, bmp, oldBmp, bits, prev;
        static readonly int[] cursorIds = { 32512, 32513, 32649, 32644, 32645, 32642, 32643, 32646, 32514, 32515, 32648, 32650 };
        static IntPtr[] cursors;

        public WindowStream(Engine e, WindowShare o, IntPtr hwnd, string to, bool popup)
        {
            eng = e; owner = o; Hwnd = hwnd; To = to; Popup = popup;
            Screen = WindowShare.IsScreen(hwnd); if (!Screen) Native.GetWindowThreadProcessId(hwnd, out Pid);
            Last = WindowShare.Bounds(hwnd);
        }
        public void Start() { Thread t = new Thread(Loop); t.IsBackground = true; t.Name = "stream"; t.Start(); }
        public void Stop() { stop = true; }

        Packet New(Msg m) { Packet p = new Packet(m); p.W.Write(Hwnd.ToInt64()); return p; }
        public void Send(Msg m, Action<BinaryWriter> more)
        {
            Peer q = peer ?? eng.Net.Find(To); if (q == null) return;
            Packet p = New(m); if (more != null) more(p.W);
            eng.Net.SendBulk(q, 0, p);
        }

        // Whatever we were told about that spot, the program may begin to move itself. Take over at once, so it moves where it's being looked at.
        int watching;
        public void WatchPress()
        {
            if (Interlocked.Exchange(ref watching, 1) == 1) return;
            Later.Do(delegate
            {
                try
                {
                    Rectangle pa;
                    while (!stop && !(pa = PressedAt).IsEmpty && Injector.LeftDown)
                    {
                        Rectangle b = WindowShare.Bounds(Hwnd); bool loop = WindowShare.MovingWindow() == Hwnd;
                        if (b.Size != pa.Size || !loop && b.Location == pa.Location) { Thread.Sleep(4); continue; }
                        PressedAt = Rectangle.Empty; Injector.Button(4, 0); for (int i = 0; i < 40 && WindowShare.MovingWindow() == Hwnd; i++) Thread.Sleep(3);
                        Packet mv = new Packet(Msg.WinHit); mv.W.Write(Hwnd.ToInt64()); mv.W.Write(-1); mv.W.Write(-1); mv.W.Write(PortalHost.MovesItself); peer.Send(mv);
                        Native.RECT f; if (Native.GetWindowRect(Hwnd, out f)) { Rectangle n = WindowShare.Bounds(Hwnd); Native.SetWindowPos(Hwnd, IntPtr.Zero, f.Left + pa.X - n.X, f.Top + pa.Y - n.Y, 0, 0, 0x4015); }
                    }
                }
                catch (Exception e) { Log.Write("Moving: " + e.Message); }
                finally { watching = 0; }
            });
        }

        void Loop()
        {
            string title = null; Rectangle placed = Rectangle.Empty; bool placedMin = false; int quiet = 0, cursor = -1;
            try
            {
                peer = eng.Net.Find(To);
                if (peer == null) return;
                road = owner.RoadTo(peer);
                while (!stop && !peer.Closed && (Screen || Native.IsWindow(Hwnd)))
                {
                    bool min = !Popup && !Screen && Native.IsIconic(Hwnd);
                    Rectangle b = min ? Last : WindowShare.Bounds(Hwnd);
                    Last = b;
                    if (b.Width < 1 || b.Height < 1 || b.Width > 8192 || b.Height > 8192) { Thread.Sleep(60); continue; }
                    string t = Screen ? eng.Cfg.Name + (WindowShare.Screens.Length > 1 ? ", screen " + -Hwnd.ToInt64() : "") : WindowShare.Title(Hwnd);
                    if (title == null)
                    {
                        byte[] icon = Popup || Screen ? new byte[0] : Apps.IconOf(Hwnd, 32); string app = Popup || Screen ? "" : Apps.ExeOf(Hwnd);
                        Send(Msg.WinOpen, delegate(BinaryWriter k)
                        {
                            k.Write(t); k.Write(Popup); k.Write(Parent.ToInt64()); k.Write(b.Width); k.Write(b.Height);
                            Put.Write(k); k.Write(Grab); k.Write(Gx); k.Write(Gy); k.Write(Max); k.Write(app); k.Write(icon.Length); k.Write(icon);
                        });
                        title = t;
                    }
                    else if (t != title) { Send(Msg.WinTitle, delegate(BinaryWriter k) { k.Write(t); }); title = t; }

                    if (!Popup && !Screen && !min)
                    {
                        // Full-screen video drops its title bar and covers the monitor. Maximize is the other PC's business.
                        bool bare = (Native.GetWindowLong(Hwnd, -16) & 0xC00000) != 0xC00000, covers = false;
                        if (bare) foreach (Rectangle m in eng.CurrentLayout.Rects) if (b.Contains(m)) covers = true;
                        if (covers != Full) { Full = covers; Send(Msg.WinState, delegate(BinaryWriter k) { k.Write((byte)(covers ? 2 : 3)); }); }
                        Native.WINDOWPLACEMENT pl = new Native.WINDOWPLACEMENT(); pl.length = Marshal.SizeOf(typeof(Native.WINDOWPLACEMENT));
                        if (!covers && Native.GetWindowPlacement(Hwnd, ref pl) && pl.showCmd == 3)
                        {
                            Native.ShowWindowAsync(Hwnd, 4); Send(Msg.WinState, delegate(BinaryWriter k) { k.Write((byte)1); }); Thread.Sleep(60); continue;
                        }
                    }

                    if (!min) Pace();
                    if (!min && Grab_(b)) quiet = 0; else quiet++;
                    Rectangle rel = new Rectangle(0, 0, b.Width, b.Height);
                    if (Popup) { Rectangle pr = WindowShare.Bounds(Parent); rel.X = b.X - pr.X; rel.Y = b.Y - pr.Y; }
                    if (rel != placed || min != placedMin)
                    {
                        Send(Msg.WinPlace, delegate(BinaryWriter k) { k.Write(rel.X); k.Write(rel.Y); k.Write(rel.Width); k.Write(rel.Height); k.Write(min); });
                        placed = rel; placedMin = min; quiet = 0;
                    }
                    bool hot = unchecked(Environment.TickCount - owner.Hot) < 1000;
                    if (hot && !Popup)
                    {
                        int c = CursorId();
                        if (c != cursor) { cursor = c; Packet p = new Packet(Msg.WinCursor); p.W.Write(c); peer.Send(p); }
                    }
                    Thread.Sleep(min ? 120 : hot || quiet < 15 ? 8 : quiet < 60 ? 30 : 80);
                }
            }
            catch (Exception e) { Log.Write("Window stream: " + e.Message); }
            finally
            {
                Dead = true; if (road != null) Forget();
                try { if (peer != null && !peer.Closed) Send(Msg.WinClose, null); } catch { }
                Free();
            }
        }

        public static int CursorId()
        {
            if (cursors == null) { IntPtr[] c = new IntPtr[cursorIds.Length]; for (int i = 0; i < c.Length; i++) c[i] = Native.LoadCursor(IntPtr.Zero, new IntPtr(cursorIds[i])); cursors = c; }
            Native.CURSORINFO ci = new Native.CURSORINFO(); ci.cbSize = Marshal.SizeOf(typeof(Native.CURSORINFO));
            if (!Native.GetCursorInfo(ref ci)) return 32512;
            int at = Array.IndexOf(cursors, ci.hCursor);
            return at >= 0 ? cursorIds[at] : 32512;
        }

        void Free()
        {
            if (filmer != null) { filmer.End(); filmer = null; } if (reels != null) { reels.End(); reels = null; } if (stop || peer == null || peer.Closed) if (grabber != null) { grabber.Close(); grabber = null; }
            if (dc != IntPtr.Zero) { Native.SelectObject(dc, oldBmp); Native.DeleteDC(dc); dc = IntPtr.Zero; }
            if (bmp != IntPtr.Zero) { Native.DeleteObject(bmp); bmp = IntPtr.Zero; }
            if (prev != IntPtr.Zero) { Marshal.FreeHGlobal(prev); prev = IntPtr.Zero; }
        }

        bool needAll = true, fromScreen, lifted; int tries;
        bool Blank(int cw, int ch)
        {
            uint* p = (uint*)bits;
            for (int y = 1; y < 24; y++) for (int x = 1; x < 24; x++) if ((p[(long)(ch * y / 24) * cw + cw * x / 24] & 0xFFFFFF) != 0) return false;
            return true;
        }

        int fw, fh; byte[] buf = new byte[0];

        Grabber grabber; bool still; int slow = -1;
        bool FromDesktop(Native.RECT at, int cw, int chh)
        {
            still = false; if (Secure.On) return Secure.Frame(at.Left, at.Top, cw, chh, bits);
            if (grabber == null) grabber = new Grabber(); if (grabber.Take(Rectangle.FromLTRB(at.Left, at.Top, at.Right, at.Bottom), (uint*)bits, cw)) { still = grabber.Still; if (slow == 40 || slow == -1) Log.Write("Copying the screen the fast way"); slow = 0; return true; }
            if (slow < 40 && ++slow == 40) Log.Write("Copying the screen the slow way: the graphics card won't hand it over");
            IntPtr screen = Native.GetDC(IntPtr.Zero);
            bool ok = Native.BitBlt(dc, 0, 0, cw, chh, screen, at.Left, at.Top, 0x00CC0020 | 0x40000000);
            Native.ReleaseDC(IntPtr.Zero, screen); Native.GdiFlush(); return ok;
        }
        bool Picture(Native.RECT full, int cw, int chh)
        {
            // Normally Windows hands over the window's own picture, even if something covers it. A few apps
            // come out blank that way, so for those copy what's on the desktop instead.
            if (!fromScreen) Native.BitBlt(dc, 0, 0, cw, chh, IntPtr.Zero, 0, 0, 0x42);     // so an app that draws nothing reads as blank
            bool ok = !fromScreen && Native.PrintWindow(Hwnd, dc, 2);
            Native.GdiFlush();
            if (fromScreen || !ok || Blank(cw, chh))
            {
                // The desktop's copy is only right while nothing lies over the window. Otherwise keep the last good picture.
                if (!Popup && !Apps.OnTop(Hwnd)) { if (!lifted) { lifted = true; WindowShare.Raise(Hwnd, false); } return false; }
                IntPtr screen = Native.GetDC(IntPtr.Zero);
                bool copied = Native.BitBlt(dc, 0, 0, cw, chh, screen, full.Left, full.Top, 0x00CC0020 | 0x40000000);
                Native.ReleaseDC(IntPtr.Zero, screen); Native.GdiFlush();
                if (!copied || Blank(cw, chh)) return false;       // caught it mid-repaint
                // Look again at the better method now and then.
                if (!fromScreen && !Blank(cw, chh)) fromScreen = true; else if (++tries % 200 == 0) fromScreen = false;
            }
            return true;
        }

        // Captures the window and sends the parts that changed. True if anything did.
        bool Grab_(Rectangle b)
        {
            Native.RECT full; if (Screen) { full.Left = b.Left; full.Top = b.Top; full.Right = b.Right; full.Bottom = b.Bottom; } else Native.GetWindowRect(Hwnd, out full);
            int cw = full.Right - full.Left, chh = full.Bottom - full.Top;
            if (cw < 1 || chh < 1 || cw > 8300 || chh > 8300) return false;
            if (dc == IntPtr.Zero || cw != fw || chh != fh)
            {
                Free();
                IntPtr screen = Native.GetDC(IntPtr.Zero);
                dc = Native.CreateCompatibleDC(screen); Native.ReleaseDC(IntPtr.Zero, screen);
                Native.BITMAPINFO bi = new Native.BITMAPINFO();
                bi.biSize = 40; bi.biWidth = cw; bi.biHeight = -chh; bi.biPlanes = 1; bi.biBitCount = 32;
                bmp = Native.CreateDIBSection(dc, ref bi, 0, out bits, IntPtr.Zero, 0);
                if (bmp == IntPtr.Zero) throw new IOException("couldn't allocate a picture of " + cw + "x" + chh);
                oldBmp = Native.SelectObject(dc, bmp);
                prev = Marshal.AllocHGlobal(new IntPtr((long)cw * chh * 4));
                fw = cw; fh = chh; needAll = true;
            }
            if (!(Screen ? FromDesktop(full, cw, chh) : Picture(full, cw, chh))) return false;
            if (Screen && still && !needAll && Array.IndexOf(soft, true) < 0) return false;
            int ox = Math.Max(0, b.Left - full.Left), oy = Math.Max(0, b.Top - full.Top);
            int nw = Math.Min(b.Width, cw - ox), nh = Math.Min(b.Height, chh - oy);
            if (nw != w || nh != h) { w = nw; h = nh; needAll = true; }
            uint* cur = (uint*)bits + (long)oy * fw + ox, old = (uint*)prev + (long)oy * fw + ox;

            int gw = (w + TW - 1) / TW, gh = (h + TH - 1) / TH;
            if (soft == null || soft.Length != gw * gh) { soft = new bool[gw * gh]; since = new int[gw * gh]; needAll = true; }

            // What's different
            List<Rectangle> parts = new List<Rectangle>();
            bool changed = Changes(cur, old, gw, gh, false, parts);
            if (changed && !needAll && unchecked(Environment.TickCount - noScroll) > 400)
            {
                Rectangle box = Rectangle.Empty; long area = 0; foreach (Rectangle r in parts) { box = box.IsEmpty ? r : Rectangle.Union(box, r); area += (long)r.Width * r.Height; }
                int d;
                if (box.Height > 120 && box.Width > 120 && area * 3 > (long)box.Width * box.Height && (d = Pixels.FindScroll(cur, old, fw, box.X, box.Y, box.Width, box.Height)) != 0)
                {
                    Pixels.Shift(old, fw, box.X, box.Y, box.Width, box.Height, d); bool blur = false;
                    for (int y = box.Y / TH; y <= (box.Bottom - 1) / TH; y++) for (int x = box.X / TW; x <= (box.Right - 1) / TW; x++) blur |= soft[y * gw + x];
                    if (blur) for (int y = box.Y / TH; y <= (box.Bottom - 1) / TH; y++) for (int x = box.X / TW; x <= (box.Right - 1) / TW; x++) soft[y * gw + x] = true;
                    Packet m = Tiles(); m.W.Write((byte)3); Box(m, box); m.W.Write(d); m.W.Write((byte)0); Ship(m);
                    parts.Clear(); Changes(cur, old, gw, gh, false, parts);
                }
                else if (box.Height > 500) noScroll = Environment.TickCount;      // on a big screen even looking costs time
            }
            bool reeled = false; if (changed && (peer.State & PcState.Parts) != 0 && (peer.State & PcState.Video) != 0 && !noFilm) { if (Reel(old, cur, gw, gh, parts)) { reeled = true; needAll = false; parts.Clear(); } }
            else if (reels != null && unchecked(Environment.TickCount - filmed) > 20000) { reels.End(); reels = null; }
            Packet reel = changed && !needAll && (peer.State & PcState.Parts) == 0 ? Film(cur, old, gw, gh, parts) : null; if (reel != null) { parts.Clear(); Changes(cur, old, gw, gh, false, parts); Ship(reel); if (parts.Count == 0) return true; }
            else if (filmer != null && unchecked(Environment.TickCount - filmed) > 500) { filmer.End(); filmer = null; }
            // Made sharp again a quarter of a second after it last changed, even while something else goes on moving: a clock, a film, a caret.
            int hard = parts.Count, tick = Environment.TickCount; if (Array.IndexOf(soft, true) >= 0) Changes(cur, old, gw, gh, true, parts); if (parts.Count == 0) return reeled;

            // Lossless whenever the link can take it. On a slow one, busy areas go out as a quick photo first and are sharpened once things settle.
            double rate = road.Speed; bool slow = rate < 15e6; double budget = reeled ? Math.Max(12000, rate * .012) : Math.Max(48000, rate * .07); long size = 0; Packet pk = null; bool any = reeled;
            for (int pi = 0; pi < parts.Count; pi++)
            {
                Rectangle r = parts[pi]; bool sharpen = pi >= hard;
                for (; sharpen && r.Width * (long)r.Height > 40000 && r.Height > TH; ) { Rectangle rest = r; int keep = Math.Max(TH, r.Height / 2 / TH * TH); r.Height = keep; rest.Y += keep; rest.Height -= keep; parts.Insert(pi + 1, rest); }
                int need = Pixels.Bound(r.Width, r.Height); if (buf.Length < need) buf = new byte[need];
                Pixels.CopyTile(cur, old, fw, r.X, r.Y, r.Width, r.Height);
                // Encode the copy, so a repaint half way through can't leave the two PCs disagreeing.
                int n = Pixels.Encode(old, fw, r.X, r.Y, r.Width, r.Height, buf); byte kind = 1; byte[] data = buf;
                if (slow && n > 200)
                {
                    MemoryStream z = new MemoryStream(); using (DeflateStream c = new DeflateStream(z, CompressionLevel.Fastest, true)) c.Write(buf, 0, n);
                    if (z.Length < n) { data = z.GetBuffer(); n = (int)z.Length; kind = 2; }
                    if (!sharpen && size + n > budget && n > 3000) { byte[] q = Photo(old, r); if (q != null && q.Length < n * .8) { data = q; n = q.Length; kind = 4; } }
                }
                for (int y = r.Y / TH; y <= (r.Bottom - 1) / TH; y++) for (int x = r.X / TW; x <= (r.Right - 1) / TW; x++) { int i = y * gw + x; soft[i] = kind == 4; if (!sharpen) since[i] = tick; }
                if (pk == null) pk = Tiles();
                pk.W.Write(kind); Box(pk, r); pk.W.Write(n); pk.W.Write(data, 0, n); size += n; packed += n; any = true;
                if (packed > (slow ? 60000 : 1000000)) { pk.W.Write((byte)0); Ship(pk); pk = null; if (stop) return true; }
                if (sharpen && size > budget) break;        // the rest next time round, in case something moves
            }
            if (pk != null) { pk.W.Write((byte)0); Ship(pk); }
            needAll = false;
            return any;
        }

        // ---- big changes go as video, at once: a window being dragged, a page flicking by, anything playing
        // The film covers the whole window or screen, where standing still costs next to nothing, but only the parts that changed are drawn from
        // it. The rest stays as sharp as it was, and what did change is made sharp again as soon as it stops.

        int noScroll; Filmer reels; byte[] marks;
        bool Reel(uint* old, uint* cur, int gw, int gh, List<Rectangle> parts)
        {
            long area = 0; foreach (Rectangle r in parts) area += (long)r.Width * r.Height; double speed = road.Speed;
            // Left alone if it would go through in about a hundredth of a second anyway, as typing does.
            if (area < 100000 || w < 192 || h < 96 || area * .35 < speed * .012) return false;
            int want = (int)Math.Max(800000, Math.Min(40000000, Math.Min(speed * 8 * .55, w * (double)h * 30 * .1))), age = reels == null ? 0 : unchecked(Environment.TickCount - reels.Started);
            if (reels != null && (reels.Box.Width != w || reels.Box.Height != h || age > 3000 && (want < reels.Bits * .55 || want > reels.Bits * 2.5))) { reels.End(); reels = null; }
            if (reels == null) try { reels = new Filmer(new Rectangle(0, 0, w, h), want); marks = new byte[(gw * gh + 7) / 8]; Log.Write("Video for " + w + "x" + h + ", " + want / 1000 + " kbps, " + (int)(road.Trip * 1000) + " ms away"); } catch (Exception e) { noFilm = true; Log.Write("Sending stills instead of video: " + e.Message); return false; }
            Parallel.ForEach(parts, delegate(Rectangle r) { Pixels.CopyTile(cur, old, fw, r.X, r.Y, r.Width, r.Height); });
            filmed = Environment.TickCount; foreach (Rectangle r in parts) for (int y = r.Y / TH; y <= (r.Bottom - 1) / TH; y++) for (int x = r.X / TW; x <= (r.Right - 1) / TW; x++) { int i = y * gw + x; soft[i] = true; since[i] = filmed; marks[i >> 3] |= (byte)(1 << (i & 7)); }
            byte[] f; try { f = reels.Frame(old, fw); } catch (Exception e) { noFilm = true; reels.End(); reels = null; needAll = true; Log.Write("Video stopped: " + e.Message); return true; }
            filmed = Environment.TickCount; if (f == null) return true;      // it wants one more first; the marks wait for it
            Packet p = Tiles(); p.W.Write((byte)6); Box(p, new Rectangle(0, 0, w, h)); p.W.Write(marks.Length + f.Length); p.W.Write(marks); p.W.Write(f); p.W.Write((byte)0); Array.Clear(marks, 0, marks.Length); Ship(p); return true;
        }

        // ---- for PCs with an older DeskFlip: parts that never sit still go as video

        byte[] heat; Filmer filmer; int filmed; bool noFilm;
        Packet Film(uint* cur, uint* old, int gw, int gh, List<Rectangle> parts)
        {
            double rate = road.Speed; if (noFilm || (peer.State & PcState.Video) == 0) return null; if (heat == null || heat.Length != gw * gh) { heat = new byte[gw * gh]; if (filmer != null) { filmer.End(); filmer = null; } }
            for (int i = 0; i < heat.Length; i++) if (heat[i] > 0) heat[i]--;
            foreach (Rectangle r in parts) for (int y = r.Y / TH; y <= (r.Bottom - 1) / TH; y++) for (int x = r.X / TW; x <= (r.Right - 1) / TW; x++) heat[y * gw + x] = (byte)Math.Min(30, heat[y * gw + x] + 3);
            int x0 = gw, y0 = gh, x1 = -1, y1 = -1, n = 0; for (int y = 0; y < gh; y++) for (int x = 0; x < gw; x++) if (heat[y * gw + x] >= 14) { n++; if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y; }
            Rectangle hot = n == 0 ? Rectangle.Empty : Rectangle.FromLTRB(x0 * TW, y0 * TH, Math.Min(w, (x1 + 1) * TW), Math.Min(h, (y1 + 1) * TH)); bool good = hot.Width >= 192 && hot.Height >= 96 && n * 2 >= (x1 - x0 + 1) * (y1 - y0 + 1);
            int bits = (int)Math.Max(800000, Math.Min(24000000, Math.Min(rate * 8 * .6, hot.Width * (double)hot.Height * 30 * .12))), age = filmer == null ? 0 : unchecked(Environment.TickCount - filmer.Started);
            if (filmer != null && age > 1500 && (!good || !filmer.Box.Contains(hot) || (long)hot.Width * hot.Height * 2 < (long)filmer.Box.Width * filmer.Box.Height || rate * 8 * .6 < filmer.Bits * .5)) { filmer.End(); filmer = null; }
            if (filmer == null) { if (!good) return null; try { filmer = new Filmer(hot, bits); Log.Write("Sending " + hot.Width + "x" + hot.Height + " as video, " + bits / 1000 + " kbps"); } catch (Exception e) { noFilm = true; Log.Write("Sending stills instead of video: " + e.Message); return null; } }
            Rectangle b = filmer.Box; bool any = false; foreach (Rectangle r in parts) if (r.IntersectsWith(b)) { any = true; break; } if (!any) return null; filmed = Environment.TickCount;
            Pixels.CopyTile(cur, old, fw, b.X, b.Y, b.Width, b.Height); for (int y = b.Y / TH; y <= (b.Bottom - 1) / TH; y++) for (int x = b.X / TW; x <= (b.Right - 1) / TW; x++) soft[y * gw + x] = true;
            byte[] f; try { f = filmer.Frame(old, fw); } catch (Exception e) { noFilm = true; filmer.End(); filmer = null; Log.Write("Video stopped: " + e.Message); return null; }
            Packet p = Tiles(); if (f != null) { p.W.Write((byte)5); Box(p, b); p.W.Write(f.Length); p.W.Write(f); } p.W.Write((byte)0); return p;
        }

        // Changed tiles, joined into the largest boxes that come easily.
        bool Changes(uint* cur, uint* old, int gw, int gh, bool softOnes, List<Rectangle> parts)
        {
            for (int ty = 0; ty < gh; ty++)
            {
                int y = ty * TH, th = Math.Min(TH, h - y), start = -1, first = parts.Count;
                for (int tx = 0; tx <= gw; tx++)
                {
                    int x = tx * TW; bool diff = tx < gw && (softOnes ? soft[ty * gw + tx] && unchecked(Environment.TickCount - since[ty * gw + tx]) > 250 : needAll || !Pixels.SameTile(cur, old, fw, x, y, Math.Min(TW, w - x), th));
                    if (diff && start < 0) start = x; if (diff || start < 0) continue;
                    Rectangle r = new Rectangle(start, y, Math.Min(x, w) - start, th); start = -1; bool grown = false;
                    for (int i = Math.Max(0, first - 40); i < first && !grown; i++) { Rectangle o = parts[i]; if (o.Bottom == y && o.X == r.X && o.Width == r.Width && o.Height < 512) { o.Height += th; parts[i] = o; grown = true; } }
                    if (!grown) parts.Add(r);
                }
            }
            return parts.Count > 0;
        }

        static readonly ImageCodecInfo jpeg = Array.Find(ImageCodecInfo.GetImageEncoders(), delegate(ImageCodecInfo c) { return c.FormatID == ImageFormat.Jpeg.Guid; });
        byte[] Photo(uint* p, Rectangle r)
        {
            if (jpeg == null || r.Width < 16 || r.Height < 16) return null;
            using (Bitmap b = new Bitmap(r.Width, r.Height, fw * 4, PixelFormat.Format32bppRgb, (IntPtr)(p + (long)r.Y * fw + r.X)))
            using (EncoderParameters q = new EncoderParameters(1))
            { q.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, road.Speed < 1.5e6 ? 45L : 65L); MemoryStream m = new MemoryStream(); b.Save(m, jpeg, q); return m.ToArray(); }
        }

        long packed;
        Packet Tiles() { packed = 0; Packet p = New(Msg.WinTiles); p.W.Write(w); p.W.Write(h); return p; }
        static void Box(Packet p, Rectangle r) { p.W.Write(r.X); p.W.Write(r.Y); p.W.Write(r.Width); p.W.Write(r.Height); }

        // ---- pacing: never let more pile up on the road than the link clears in a blink

        bool[] soft; int[] since; Road road; readonly Queue<Road.Load> sent = new Queue<Road.Load>();
        void Ship(Packet p) { Road.Load l = road.Leave(p.Bytes().Length); lock (sent) sent.Enqueue(l); eng.Net.SendBulk(peer, 0, p); }
        public void Ack() { Road.Load l; lock (sent) { if (sent.Count == 0) return; l = sent.Dequeue(); } road.Arrive(l); }
        void Pace() { road.Wait(delegate { return stop || peer.Closed; }); }
        void Forget() { lock (sent) while (sent.Count > 0) road.Lost(sent.Dequeue().N); }
    }
}
