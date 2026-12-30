// Other PCs' windows on this one, and the list to pick them from. They're plain X11 windows, which every Wayland desktop shows too, so your
// own desktop puts its title bar round them, snaps them and lists them like any other.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace DeskFlip
{
    unsafe class Views : IViews
    {
        const string X = "libX11.so.6";
        [DllImport(X)] static extern int XInitThreads(); [DllImport(X)] static extern IntPtr XOpenDisplay(string n); [DllImport(X)] static extern IntPtr XDefaultRootWindow(IntPtr d); [DllImport(X)] static extern int XDefaultScreen(IntPtr d); [DllImport(X)] static extern int XDefaultDepth(IntPtr d, int s); [DllImport(X)] static extern IntPtr XDefaultVisual(IntPtr d, int s); [DllImport(X)] static extern int XConnectionNumber(IntPtr d); [DllImport(X)] static extern int XDisplayWidth(IntPtr d, int s); [DllImport(X)] static extern int XDisplayHeight(IntPtr d, int s);
        [DllImport(X)] static extern IntPtr XCreateSimpleWindow(IntPtr d, IntPtr p, int x, int y, uint w, uint h, uint b, UIntPtr border, UIntPtr back); [DllImport(X)] static extern int XSelectInput(IntPtr d, IntPtr w, IntPtr mask); [DllImport(X)] static extern int XMapRaised(IntPtr d, IntPtr w); [DllImport(X)] static extern int XUnmapWindow(IntPtr d, IntPtr w); [DllImport(X)] static extern int XDestroyWindow(IntPtr d, IntPtr w); [DllImport(X)] static extern int XFlush(IntPtr d); [DllImport(X)] static extern int XPending(IntPtr d); [DllImport(X)] static extern int XNextEvent(IntPtr d, IntPtr e); [DllImport(X)] static extern int XPeekEvent(IntPtr d, IntPtr e);
        [DllImport(X)] static extern IntPtr XInternAtom(IntPtr d, string n, bool only); [DllImport(X)] static extern int XChangeProperty(IntPtr d, IntPtr w, IntPtr p, IntPtr type, int fmt, int mode, byte[] data, int n); [DllImport(X)] static extern int XSetWMProtocols(IntPtr d, IntPtr w, IntPtr[] p, int n); [DllImport(X)] static extern int XStoreName(IntPtr d, IntPtr w, string s); [DllImport(X)] static extern int XSetTransientForHint(IntPtr d, IntPtr w, IntPtr of);
        [DllImport(X)] static extern int XMoveResizeWindow(IntPtr d, IntPtr w, int x, int y, uint cw, uint ch); [DllImport(X)] static extern int XResizeWindow(IntPtr d, IntPtr w, uint cw, uint ch); [DllImport(X)] static extern bool XTranslateCoordinates(IntPtr d, IntPtr a, IntPtr b, int x, int y, out int ox, out int oy, out IntPtr c); [DllImport(X)] static extern int XRaiseWindow(IntPtr d, IntPtr w); [DllImport(X)] static extern int XIconifyWindow(IntPtr d, IntPtr w, int s); [DllImport(X)] static extern int XSetInputFocus(IntPtr d, IntPtr w, int r, UIntPtr t);
        [DllImport(X)] static extern IntPtr XCreateGC(IntPtr d, IntPtr w, UIntPtr m, IntPtr v); [DllImport(X)] static extern int XFreeGC(IntPtr d, IntPtr g); [DllImport(X)] static extern int XSetForeground(IntPtr d, IntPtr g, UIntPtr c); [DllImport(X)] static extern int XFillRectangle(IntPtr d, IntPtr w, IntPtr g, int x, int y, uint cw, uint ch); [DllImport(X)] static extern IntPtr XCreateImage(IntPtr d, IntPtr v, uint depth, int fmt, int off, IntPtr data, uint w, uint h, int pad, int line); [DllImport(X)] static extern int XPutImage(IntPtr d, IntPtr w, IntPtr g, IntPtr i, int sx, int sy, int x, int y, uint cw, uint ch); [DllImport(X)] static extern int XFree(IntPtr p);
        [DllImport(X)] static extern int XkbSetDetectableAutoRepeat(IntPtr d, bool on, out bool ok); [DllImport(X)] static extern int XkbGetIndicatorState(IntPtr d, uint dev, out uint s); [DllImport(X)] static extern int XLookupString(IntPtr e, byte[] b, int n, out UIntPtr sym, IntPtr st); [DllImport(X)] static extern int XSendEvent(IntPtr d, IntPtr w, bool prop, IntPtr mask, IntPtr e); [DllImport(X)] static extern int XUngrabPointer(IntPtr d, UIntPtr t); [DllImport(X)] static extern IntPtr XCreateFontCursor(IntPtr d, uint s); [DllImport(X)] static extern int XDefineCursor(IntPtr d, IntPtr w, IntPtr c); [DllImport(X)] static extern int XChangeWindowAttributes(IntPtr d, IntPtr w, UIntPtr mask, IntPtr a);
        [DllImport(X)] static extern IntPtr XResourceManagerString(IntPtr d);
        [StructLayout(LayoutKind.Sequential)] struct POLL { public int fd; public short ask, got; } [DllImport("libc")] static extern int poll([In, Out] POLL[] p, UIntPtr n, int ms); [DllImport("libc")] static extern int pipe(int[] f); delegate int OnErr(IntPtr d, IntPtr e); static OnErr keep; [DllImport(X)] static extern IntPtr XSetErrorHandler(OnErr h);

        readonly LiteEngine eng; readonly IntPtr d, root; readonly int[] wake = new int[2]; readonly Queue<Action> todo = new Queue<Action>(); readonly Dictionary<string, View> all = new Dictionary<string, View>(); readonly Dictionary<IntPtr, View> by = new Dictionary<IntPtr, View>(); readonly IntPtr closing, protocols; Picker picker;
        public static Views Make(LiteEngine e) { XInitThreads(); IntPtr d = XOpenDisplay(null); if (d == IntPtr.Zero) { Log.Write("Other PCs' windows can't be shown here: there's no X display" + (Kernel.Wayland ? ". Install Xwayland (xorg-xwayland on Arch, xwayland on Debian and Ubuntu), then sign out and back in." : "")); return null; } return new Views(e, d); }
        Views(LiteEngine e, IntPtr x)
        {
            eng = e; d = x; root = XDefaultRootWindow(d); keep = delegate { return 0; }; XSetErrorHandler(keep); bool ok; XkbSetDetectableAutoRepeat(d, true, out ok); closing = Atom("WM_DELETE_WINDOW"); protocols = Atom("WM_PROTOCOLS"); pipe(wake); Thread t = new Thread(Loop); t.IsBackground = true; t.Name = "views"; t.Start();
        }
        IntPtr Atom(string n) { return XInternAtom(d, n, false); }
        void On(Action a) { lock (todo) todo.Enqueue(a); Kernel.write(wake[1], new byte[1], (IntPtr)1); }
        void Loop()
        {
            IntPtr e = Marshal.AllocHGlobal(256); byte[] b = new byte[256]; POLL[] p = new POLL[2]; p[0].fd = XConnectionNumber(d); p[1].fd = wake[0]; p[0].ask = p[1].ask = 1;
            while (true)
            {
                try
                {
                    while (true) { Action a = null; lock (todo) if (todo.Count > 0) a = todo.Dequeue(); if (a == null) break; a(); }
                    while (XPending(d) > 0) { XNextEvent(d, e); Event(e); }
                    int soon = 1000; foreach (View v in new List<View>(by.Values)) soon = Math.Min(soon, v.Tick()); XFlush(d); p[0].got = p[1].got = 0; lock (todo) if (todo.Count > 0) soon = 0; poll(p, (UIntPtr)2, soon); if (p[1].got != 0) Kernel.read(wake[0], b, (IntPtr)b.Length);
                }
                catch (Exception x) { Log.Write("Windows here: " + x); Thread.Sleep(50); }
            }
        }
        void Event(IntPtr e)
        {
            int type = Marshal.ReadInt32(e); IntPtr w = Marshal.ReadIntPtr(e, 32); if (picker != null && picker.Win == w) { picker.Event(type, e); return; } View v; if (by.TryGetValue(w, out v)) v.Event(type, e);
        }
        static string Key(Peer p, long id) { return p.Name.ToLowerInvariant() + "/" + id; }
        View Get(string k) { lock (all) { View v; return all.TryGetValue(k, out v) ? v : null; } }

        public void OnBulk(Peer p, Msg t, BinaryReader r)
        {
            if (t == Msg.DeskList || t == Msg.DeskThumb) { Known(p, t, r); return; } long id = r.ReadInt64(); string key = Key(p, id);
            if (t == Msg.WinOpen)
            {
                View n = new View(this, p, id, key); n.Title = r.ReadString(); n.Popup = r.ReadBoolean(); long up = r.ReadInt64(); n.Up = n.Popup ? Get(Key(p, up)) : null; n.W = r.ReadInt32(); n.H = r.ReadInt32(); if (n.W < 1 || n.H < 1 || n.W > 8192 || n.H > 8192) return;
                View old; lock (all) { all.TryGetValue(key, out old); all[key] = n; } On(delegate { if (old != null) old.End(); n.Begin(); }); return;
            }
            View v = Get(key); if (v == null) return;
            if (t == Msg.WinTiles) v.Tiles(r); else if (t == Msg.WinTitle) { string s = r.ReadString(); On(delegate { v.Name(s); }); } else if (t == Msg.WinPlace) { int x = r.ReadInt32(), y = r.ReadInt32(), w = r.ReadInt32(), h = r.ReadInt32(); bool min = r.ReadBoolean(); On(delegate { v.Place(x, y, w, h, min); }); }
            else if (t == Msg.WinPut) On(delegate { XMapRaised(d, v.Win); }); else if (t == Msg.WinClose) { lock (all) if (all.ContainsKey(key) && all[key] == v) all.Remove(key); On(v.End); }
        }
        public void On(Peer p, Msg t, BinaryReader r)
        {
            if (t == Msg.WinCursor) { int c = r.ReadInt32(); On(delegate { View f = focus; if (f != null && f.From == p) f.Point(c); }); return; }
            View v = Get(Key(p, r.ReadInt64())); int x = r.ReadInt32(), y = r.ReadInt32(), code = r.ReadInt32(); if (v != null && !v.Whole) On(delegate { v.Hit(x, y, code); });
        }
        public void Gone(Peer p) { List<View> l = new List<View>(); lock (all) foreach (string k in new List<string>(all.Keys)) if (all[k].From == p) { l.Add(all[k]); all.Remove(k); } On(delegate { foreach (View v in l) v.End(); if (picker != null) picker.Drop(p.Name); }); }
        View focus;

        // A picture in memory that X can copy from.
        class Pic
        {
            public IntPtr Mem, Img; public int W, H; readonly Views o; public Pic(Views v, int w, int h) { o = v; W = w; H = h; Mem = Marshal.AllocHGlobal(new IntPtr((long)w * h * 4)); int s = XDefaultScreen(o.d); Img = XCreateImage(o.d, XDefaultVisual(o.d, s), (uint)XDefaultDepth(o.d, s), 2, 0, Mem, (uint)w, (uint)h, 32, w * 4); uint* p = (uint*)Mem; for (long i = 0; i < (long)w * h; i++) p[i] = 0xFF1E1F24; }
            public void Free() { if (Img != IntPtr.Zero) XFree(Img); Img = IntPtr.Zero; if (Mem != IntPtr.Zero) Marshal.FreeHGlobal(Mem); Mem = IntPtr.Zero; }
            public void Show(IntPtr win, IntPtr gc, int sx, int sy, int x, int y, int w, int h) { if (w > 0 && h > 0 && Img != IntPtr.Zero) XPutImage(o.d, win, gc, Img, sx, sy, x, y, (uint)w, (uint)h); }
        }
        void Style(IntPtr w, bool frame, string type) { byte[] m = new byte[40]; m[0] = 2; if (frame) m[16] = 1; XChangeProperty(d, w, Atom("_MOTIF_WM_HINTS"), Atom("_MOTIF_WM_HINTS"), 32, 0, m, 5); XChangeProperty(d, w, Atom("_NET_WM_WINDOW_TYPE"), (IntPtr)4, 32, 0, BitConverter.GetBytes((long)Atom("_NET_WM_WINDOW_TYPE_" + type)), 1); byte[] c = Encoding.ASCII.GetBytes("deskflip\0DeskFlip\0"); XChangeProperty(d, w, (IntPtr)67, (IntPtr)31, 8, 0, c, c.Length); XSetWMProtocols(d, w, new IntPtr[] { closing }, 1); }
        void Named(IntPtr w, string s) { byte[] b = Encoding.UTF8.GetBytes(s); XChangeProperty(d, w, Atom("_NET_WM_NAME"), Atom("UTF8_STRING"), 8, 0, b, b.Length); XStoreName(d, w, s); }
        void Tell(IntPtr w, string what, long a, long b, long c, long g, long h) { IntPtr e = Marshal.AllocHGlobal(192); for (int i = 0; i < 192; i += 8) Marshal.WriteInt64(e, i, 0); Marshal.WriteInt32(e, 0, 33); Marshal.WriteIntPtr(e, 32, w); Marshal.WriteIntPtr(e, 40, Atom(what)); Marshal.WriteInt32(e, 48, 32); Marshal.WriteInt64(e, 56, a); Marshal.WriteInt64(e, 64, b); Marshal.WriteInt64(e, 72, c); Marshal.WriteInt64(e, 80, g); Marshal.WriteInt64(e, 88, h); XSendEvent(d, root, false, (IntPtr)0x180000, e); XFlush(d); Marshal.FreeHGlobal(e); }

        class View
        {
            readonly Views o; public readonly Peer From; public readonly long Id; readonly string key; public string Title = ""; public bool Popup, Whole; public View Up; public int W, H; public IntPtr Win; IntPtr gc; Pic pic, fit; int cw, ch, askAt; bool ask, asked, mapped, ended, framed; readonly object gate = new object();
            Rectangle dirty; bool queued; int mx, my, movedAt; bool moved; readonly HashSet<int> keys = new HashSet<int>(); int buttons; bool locks = true; int hit = 1, hx, hy, leftAt;
            public View(Views v, Peer p, long id, string k) { o = v; From = p; Id = id; key = k; Whole = id < 0; }
            void Send(Msg m, Action<BinaryWriter> more) { Packet p = new Packet(m); p.W.Write(Id); if (more != null) more(p.W); From.Send(p); }
            public void Begin()
            {
                if (ended) return; cw = W; ch = H; int s = XDefaultScreen(o.d); if (Whole) { double k = Math.Min(1, Math.Min(XDisplayWidth(o.d, s) * .8 / W, XDisplayHeight(o.d, s) * .8 / H)); cw = (int)(W * k); ch = (int)(H * k); }
                Win = XCreateSimpleWindow(o.d, o.root, 0, 0, (uint)cw, (uint)ch, 0, UIntPtr.Zero, (UIntPtr)0x1E1F24); gc = XCreateGC(o.d, Win, UIntPtr.Zero, IntPtr.Zero); o.by[Win] = this; XSelectInput(o.d, Win, (IntPtr)(1 | 2 | 4 | 8 | 0x20 | 0x40 | 0x8000 | 0x20000 | 0x200000));
                if (Popup) { IntPtr a = Marshal.AllocHGlobal(112); for (int i = 0; i < 112; i += 8) Marshal.WriteInt64(a, i, 0); Marshal.WriteInt32(a, 88, 1); XChangeWindowAttributes(o.d, Win, (UIntPtr)0x200, a); Marshal.FreeHGlobal(a); if (Up != null) XSetTransientForHint(o.d, Win, Up.Win); o.Style(Win, false, "POPUP_MENU"); o.Named(Win, Title); return; }      // shown when its place is known
                // A Windows PC draws its windows' title bars itself, so there it's the one in the picture that counts.
                framed = Whole || (From.State & PcState.Tells) == 0; o.Style(Win, framed, "NORMAL"); Name(Title); XMapRaised(o.d, Win); mapped = true; o.Tell(Win, "_NET_ACTIVE_WINDOW", 2, 0, 0, 0, 0);
            }
            public void Name(string s) { Title = s; if (Win != IntPtr.Zero) o.Named(Win, s + "  (" + From.Name + ")"); }
            public void Place(int x, int y, int w, int h, bool min)
            {
                if (ended || w < 1 || h < 1) return; if (!Popup) return; if (Up == null || Up.Win == IntPtr.Zero) return; int ox, oy; IntPtr c; XTranslateCoordinates(o.d, Up.Win, o.root, 0, 0, out ox, out oy, out c); cw = w; ch = h; XMoveResizeWindow(o.d, Win, ox + x, oy + y, (uint)w, (uint)h); if (!mapped) { mapped = true; XMapRaised(o.d, Win); }
            }
            public void End() { if (ended) return; ended = true; if (o.focus == this) o.focus = null; if (Win == IntPtr.Zero) return; o.by.Remove(Win); XFreeGC(o.d, gc); XDestroyWindow(o.d, Win); lock (gate) { if (pic != null) pic.Free(); if (fit != null) fit.Free(); pic = fit = null; } }

            // ---- the picture

            public void Tiles(BinaryReader r)
            {
                int w = r.ReadInt32(), h = r.ReadInt32(); if (w < 1 || h < 1 || w > 8192 || h > 8192) throw new InvalidDataException("bad window size"); Rectangle u = Rectangle.Empty; bool sized = false;
                lock (gate)
                {
                    if (ended) return; if (pic == null || pic.W != w || pic.H != h) { Pic n = new Pic(o, w, h); if (pic != null) { for (int y = 0; y < Math.Min(h, pic.H); y++) Pixels.Move((byte*)pic.Mem + (long)y * pic.W * 4, (byte*)n.Mem + (long)y * w * 4, Math.Min(w, pic.W) * 4); pic.Free(); } pic = n; sized = true; W = w; H = h; }
                    byte kind; uint* m = (uint*)pic.Mem; while ((kind = r.ReadByte()) != 0)
                    {
                        int x = r.ReadInt32(), y = r.ReadInt32(), tw = r.ReadInt32(), th = r.ReadInt32(), n = r.ReadInt32(); if (x < 0 || y < 0 || tw < 1 || th < 1 || tw > w - x || th > h - y) throw new InvalidDataException("bad tile");
                        if (kind == 3) { if (Math.Abs((long)n) >= th) throw new InvalidDataException("bad scroll"); Pixels.Shift(m, w, x, y, tw, th, n); }
                        else
                        {
                            if (n < 0 || n > 4100000) throw new InvalidDataException("bad tile"); byte[] b = r.ReadBytes(n); if (b.Length != n) throw new InvalidDataException("short tile");
                            if (kind == 4) Photo(b, m, w, x, y, tw, th); else { if (kind == 2) { int max = Pixels.Bound(tw, th), got = 0, k; byte[] f = new byte[max]; using (DeflateStream z = new DeflateStream(new MemoryStream(b), CompressionMode.Decompress)) while (got < max && (k = z.Read(f, got, max - got)) > 0) got += k; b = f; n = got; } else if (kind != 1) throw new InvalidDataException("unknown tile"); Pixels.Decode(b, 0, n, m, w, x, y, tw, th); }
                        }
                        Rectangle t = new Rectangle(x, y, tw, th); u = u.IsEmpty ? t : Rectangle.Union(u, t);
                    }
                    dirty = dirty.IsEmpty ? u : Rectangle.Union(dirty, u); if (queued && !sized) u = Rectangle.Empty; queued = true;
                }
                Send(Msg.WinAck, null); if (!u.IsEmpty || sized) o.On(delegate { Fresh(sized); });
            }
            static void Photo(byte[] b, uint* m, int w, int x, int y, int tw, int th)
            {
                using (Bitmap q = new Bitmap(new MemoryStream(b))) { if (q.Width != tw || q.Height != th) throw new InvalidDataException("bad photo"); BitmapData e = q.LockBits(new Rectangle(0, 0, tw, th), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb); try { for (int j = 0; j < th; j++) Pixels.Move((byte*)e.Scan0 + (long)j * e.Stride, (byte*)(m + (long)(y + j) * w + x), tw * 4); } finally { q.UnlockBits(e); } }
            }
            void Fresh(bool sized)
            {
                Rectangle u; lock (gate) { u = dirty; dirty = Rectangle.Empty; queued = false; } if (ended) return;
                // The program settled on another size than was asked for, or changed by itself.
                if (sized && !Whole && !Popup && (cw != W || ch != H) && !ask && (asked || unchecked(Environment.TickCount - askAt) > 700)) { asked = false; cw = W; ch = H; XResizeWindow(o.d, Win, (uint)W, (uint)H); }
                Draw(sized ? new Rectangle(0, 0, W, H) : u);
            }
            Rectangle Fit { get { if (!Whole || W < 1 || H < 1) return new Rectangle(0, 0, W, H); double k = Math.Min(cw / (double)W, ch / (double)H); int w = Math.Max(1, (int)(W * k)), h = Math.Max(1, (int)(H * k)); return new Rectangle((cw - w) / 2, (ch - h) / 2, w, h); } }
            void Draw(Rectangle u)
            {
                lock (gate)
                {
                    if (pic == null || ended || !mapped) return; Rectangle f = Fit; if (f.Width == W && f.Height == H) { u = Rectangle.Intersect(u, new Rectangle(0, 0, W, H)); pic.Show(Win, gc, u.X, u.Y, f.X + u.X, f.Y + u.Y, u.Width, u.Height); return; }
                    if (fit == null || fit.W != f.Width || fit.H != f.Height) { if (fit != null) fit.Free(); fit = new Pic(o, f.Width, f.Height); u = new Rectangle(0, 0, W, H); XSetForeground(o.d, gc, UIntPtr.Zero); XFillRectangle(o.d, Win, gc, 0, 0, (uint)cw, (uint)ch); }
                    double kx = f.Width / (double)W, ky = f.Height / (double)H; int x0 = Math.Max(0, (int)(u.X * kx) - 2), y0 = Math.Max(0, (int)(u.Y * ky) - 2), x1 = Math.Min(f.Width, (int)(u.Right * kx) + 3), y1 = Math.Min(f.Height, (int)(u.Bottom * ky) + 3); Pixels.Fit((uint*)pic.Mem, W, H, (uint*)fit.Mem, f.Width, f.Height, x0, y0, x1, y1); fit.Show(Win, gc, x0, y0, f.X + x0, f.Y + y0, x1 - x0, y1 - y0);
                }
            }

            // ---- keys and mouse

            System.Drawing.Point There(int x, int y) { Rectangle f = Fit; if (!Whole) return new System.Drawing.Point(x, y); return new System.Drawing.Point(Math.Max(0, Math.Min(W - 1, (int)((x - f.X) * (double)W / f.Width))), Math.Max(0, Math.Min(H - 1, (int)((y - f.Y) * (double)H / f.Height)))); }
            void Go() { if (!moved) return; moved = false; movedAt = Environment.TickCount; System.Drawing.Point p = There(mx, my); Send(Msg.WinMouse, delegate(BinaryWriter w) { w.Write(p.X); w.Write(p.Y); }); }
            void Button(uint flag, uint data, int x, int y) { moved = false; System.Drawing.Point p = There(x, y); Send(Msg.WinButton, delegate(BinaryWriter w) { w.Write(p.X); w.Write(p.Y); w.Write(flag); w.Write(data); }); }
            public void Leave() { LetGo(); Send(Msg.WinHome, delegate(BinaryWriter w) { w.Write(false); w.Write(0); w.Write(0); w.Write(-1); w.Write(-1f); w.Write(-1f); w.Write(0f); w.Write(0f); }); leftAt = Environment.TickCount | 1; XUnmapWindow(o.d, Win); }
            void LetGo() { foreach (int k in new List<int>(keys)) Key(k, true); }
            void Key(int code, bool up) { int scan; bool ext; if (!X11Watch.Scan(code, out scan, out ext)) return; if (up) keys.Remove(code); else keys.Add(code); bool first = locks && !up; locks &= !first; uint s = 0; if (first) XkbGetIndicatorState(o.d, 0x100, out s); Send(Msg.WinKey, delegate(BinaryWriter w) { w.Write(Keys_.Vk(scan, ext)); w.Write((ushort)scan); w.Write(ext); w.Write(up); if (first) w.Write((byte)(s & 7)); }); }
            public void Hit(int x, int y, int code) { hit = code; hx = x; hy = y; }
            public void Point(int id) { uint s = id == 32513 ? 152u : id == 32649 ? 60u : id == 32644 ? 108u : id == 32645 ? 116u : id == 32514 ? 150u : id == 32646 ? 52u : id == 32515 ? 34u : 68u; XDefineCursor(o.d, Win, XCreateFontCursor(o.d, s)); }
            // What's due: a move that waited its turn, a new size once the edge is let go. Returns when to look again.
            public int Tick()
            {
                int now = Environment.TickCount; if (leftAt != 0 && unchecked(now - leftAt) > 3000) { lock (o.all) if (o.all.ContainsKey(key) && o.all[key] == this) o.all.Remove(key); End(); return 1000; }
                int t = 1000; if (moved) { int d = 8 - unchecked(now - movedAt); if (d <= 0) Go(); else t = d; } if (ask) { int d = 160 - unchecked(now - askAt); if (d <= 0) { ask = false; asked = true; int w = cw, h = ch; Send(Msg.WinSize, delegate(BinaryWriter b) { b.Write(w); b.Write(h); }); } else t = Math.Min(t, d); } return t;
            }
            public void Event(int type, IntPtr e)
            {
                if (type == 12) { int x = Marshal.ReadInt32(e, 40), y = Marshal.ReadInt32(e, 44), w = Marshal.ReadInt32(e, 48), h = Marshal.ReadInt32(e, 52); if (Whole) { if (Marshal.ReadInt32(e, 56) == 0) Draw(new Rectangle(0, 0, W, H)); } else Draw(new Rectangle(x, y, w, h)); return; }
                if (type == 22) { int w = Marshal.ReadInt32(e, 56), h = Marshal.ReadInt32(e, 60); if (w == cw && h == ch) return; cw = w; ch = h; if (Whole) { Draw(new Rectangle(0, 0, W, H)); return; } if (!Popup && (w != W || h != H)) { ask = true; askAt = Environment.TickCount; } return; }
                if (type == 33) { if (Marshal.ReadIntPtr(e, 40) == o.protocols && Marshal.ReadIntPtr(e, 56) == o.closing) Leave(); return; }
                if (type == 9 || type == 10) { int mode = Marshal.ReadInt32(e, 40), detail = Marshal.ReadInt32(e, 44); if (mode == 1 || mode == 2 || detail > 4 || Popup) return; if (type == 9) { o.focus = this; locks = true; o.eng.ClipTo(From.Name); Send(Msg.WinFocus, delegate(BinaryWriter w) { w.Write(true); }); } else { LetGo(); if (o.focus == this) o.focus = null; Send(Msg.WinFocus, delegate(BinaryWriter w) { w.Write(false); }); } return; }
                if (type < 2 || type > 6) return; int px = Marshal.ReadInt32(e, 64), py = Marshal.ReadInt32(e, 68), state = Marshal.ReadInt32(e, 80), code = Marshal.ReadInt32(e, 84);
                if (type == 6) { mx = px; my = py; moved = true; if (unchecked(Environment.TickCount - movedAt) >= 8 && XPending(o.d) == 0) Go(); return; }
                if (type == 2 || type == 3) { View f = Popup && Up != null ? Up : this; int scan; bool ext; if (type == 2 && (state & 12) == 12 && X11Watch.Scan(code, out scan, out ext) && LiteEngine.HotOf(scan, ext) >= 0) { f.LetGo(); return; } f.Key(code, type == 3); return; }
                bool down = type == 4; if (code >= 4 && code <= 7) { if (down) { Go(); int by = code == 4 || code == 7 ? 120 : -120; Send(Msg.WinWheel, delegate(BinaryWriter w) { w.Write(by); w.Write(code > 5); }); } return; }
                if (down && code == 1 && !framed && !Popup && Math.Abs(px - hx) < 6 && Math.Abs(py - hy) < 6 && Framed(px, py)) return;
                buttons += down ? 1 : -1; uint fl = code == 1 ? 2u : code == 3 ? 8u : code == 2 ? 32u : 128u; Button(down ? fl : fl * 2, code == 9 ? 2u : code == 8 ? 1u : 0, px, py);
            }
            // A Windows PC says what the spot is; moving, sizing and the three buttons are this desktop's to do.
            bool Framed(int x, int y)
            {
                int ox, oy; IntPtr c; XTranslateCoordinates(o.d, Win, o.root, x, y, out ox, out oy, out c); int dir = hit == 2 ? 8 : hit >= 10 && hit <= 17 ? new int[] { 7, 3, 1, 0, 2, 5, 6, 4 }[hit - 10] : -1;
                if (dir >= 0) { XUngrabPointer(o.d, UIntPtr.Zero); o.Tell(Win, "_NET_WM_MOVERESIZE", ox, oy, dir, 1, 1); return true; } if (hit == 8) { XIconifyWindow(o.d, Win, XDefaultScreen(o.d)); return true; } if (hit == 9) { o.Tell(Win, "_NET_WM_STATE", 2, (long)o.Atom("_NET_WM_STATE_MAXIMIZED_VERT"), (long)o.Atom("_NET_WM_STATE_MAXIMIZED_HORZ"), 1, 0); return true; } if (hit == 20) { Leave(); return true; } return false;
            }
        }

        // ---- picking one

        class Card { public string Pc = "", Title = ""; public long Id; public bool Min; public Bitmap Pic; }
        readonly Dictionary<string, List<Card>> known = new Dictionary<string, List<Card>>(StringComparer.OrdinalIgnoreCase);
        void Known(Peer p, Msg t, BinaryReader r)
        {
            if (t == Msg.DeskList)
            {
                int n = r.ReadInt32(); if (n < 0 || n > 500) return; List<Card> l = new List<Card>(); for (int i = 0; i < n; i++) { Card c = new Card(); r.ReadString(); c.Title = r.ReadString(); r.ReadString(); c.Id = r.ReadInt64(); r.ReadInt32(); r.ReadInt32(); for (int k = 0; k < 5; k++) r.ReadSingle(); c.Min = r.ReadBoolean(); c.Pc = p.Name; l.Add(c); }
                Card s = new Card(); s.Pc = p.Name; s.Id = -1; s.Title = p.Name + "'s whole screen"; l.Add(s); lock (known) { List<Card> old; if (known.TryGetValue(p.Name, out old)) foreach (Card c in l) { Card q = old.Find(delegate(Card z) { return z.Id == c.Id; }); if (q != null) c.Pic = q.Pic; } known[p.Name] = l; }
            }
            else { long id = r.ReadInt64(); r.ReadBytes(Math.Max(0, Math.Min(400000, r.ReadInt32()))); byte[] b = r.ReadBytes(Math.Max(0, Math.Min(3000000, r.ReadInt32()))); if (b.Length < 20) return; Bitmap m; try { using (Bitmap q = new Bitmap(new MemoryStream(b))) { double k = Math.Min(1, Math.Min(420.0 / q.Width, 260.0 / q.Height)); m = new Bitmap(Math.Max(1, (int)(q.Width * k)), Math.Max(1, (int)(q.Height * k)), PixelFormat.Format32bppRgb); using (Graphics g = Graphics.FromImage(m)) { g.InterpolationMode = InterpolationMode.HighQualityBilinear; g.DrawImage(q, 0, 0, m.Width, m.Height); } } } catch (ArgumentException) { return; } lock (known) { List<Card> l; if (known.TryGetValue(p.Name, out l)) { Card c = l.Find(delegate(Card z) { return z.Id == id; }); if (c != null) c.Pic = m; } } }
            On(delegate { if (picker != null) picker.Draw(); });
        }
        public void Pick() { foreach (Peer p in eng.Net.All()) eng.Ask_(p, Msg.DeskAsk, delegate(BinaryWriter w) { w.Write(true); }); On(delegate { if (picker != null) { picker.End(); return; } picker = new Picker(this); }); }
        void Bring(Card c)
        {
            Peer p = eng.Net.Find(c.Pc); if (p == null) return; View v = Get(Key(p, c.Id)); if (v != null) { XMapRaised(d, v.Win); Tell(v.Win, "_NET_ACTIVE_WINDOW", 2, 0, 0, 0, 0); return; }
            eng.Ask_(p, Msg.PutWin, delegate(BinaryWriter w) { w.Write(c.Id); w.Write(eng.Cfg.Name); w.Write(-1); w.Write(-1f); w.Write(-1f); w.Write(0f); w.Write(0f); });
        }

        // How large this desktop draws things: 1.5 at 150%.
        double Large() { string s = Marshal.PtrToStringAnsi(XResourceManagerString(d)) ?? ""; int i = s.IndexOf("Xft.dpi:"); double v; if (i < 0) return 1; string t = s.Substring(i + 8).Split('\n')[0].Trim(); return double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) ? Math.Max(1, Math.Min(3, v / 96)) : 1; }
        class Picker
        {
            const int CW = 228, CH = 176, Gap = 16, Top = 78, Cols = 4; readonly Views o; public readonly IntPtr Win; readonly IntPtr gc; Pic pic; int w = Cols * (CW + Gap) + Gap + 8, h = 640, scroll, at, began = Environment.TickCount; string typed = ""; bool had; double k = 1; int D(int v) { return (int)Math.Round(v * k); } int U(int v) { return (int)Math.Round(v / k); }
            static readonly Color[] tint = { Color.FromArgb(98, 164, 255), Color.FromArgb(178, 148, 255), Color.FromArgb(255, 170, 92), Color.FromArgb(110, 214, 160), Color.FromArgb(255, 132, 160) };
            public Picker(Views v)
            {
                o = v; int s = XDefaultScreen(o.d), sw = XDisplayWidth(o.d, s), sh = XDisplayHeight(o.d, s); k = Math.Min(o.Large(), (sw - 40) / (double)w); h = Math.Min(h, U(sh) - 80); Win = XCreateSimpleWindow(o.d, o.root, (sw - D(w)) / 2, (sh - D(h)) / 3, (uint)D(w), (uint)D(h), 0, UIntPtr.Zero, (UIntPtr)0x131417); gc = XCreateGC(o.d, Win, UIntPtr.Zero, IntPtr.Zero); XSelectInput(o.d, Win, (IntPtr)(1 | 4 | 0x40 | 0x8000 | 0x20000 | 0x200000)); o.Style(Win, false, "NORMAL"); o.Named(Win, "DeskFlip"); XMapRaised(o.d, Win); o.Tell(Win, "_NET_ACTIVE_WINDOW", 2, 0, 0, 0, 0); Draw();
            }
            public void Drop(string pc) { lock (o.known) o.known.Remove(pc); Draw(); }
            public void End() { if (pic != null) pic.Free(); XFreeGC(o.d, gc); XDestroyWindow(o.d, Win); o.picker = null; }
            List<Card> Shown() { List<Card> l = new List<Card>(); lock (o.known) foreach (string pc in o.known.Keys) if (o.eng.Net.Find(pc) != null) foreach (Card c in o.known[pc]) if (typed == "" || (c.Title + " " + c.Pc).IndexOf(typed, StringComparison.OrdinalIgnoreCase) >= 0) l.Add(c); return l; }
            Rectangle Spot(int i) { return new Rectangle(Gap + i % Cols * (CW + Gap), Top + i / Cols * (CH + Gap) - scroll, CW, CH); }
            static GraphicsPath Round(Rectangle r, int q) { GraphicsPath p = new GraphicsPath(); p.AddArc(r.X, r.Y, q, q, 180, 90); p.AddArc(r.Right - q, r.Y, q, q, 270, 90); p.AddArc(r.Right - q, r.Bottom - q, q, q, 0, 90); p.AddArc(r.X, r.Bottom - q, q, q, 90, 90); p.CloseFigure(); return p; }
            public void Draw()
            {
                if (pic == null || pic.W != D(w) || pic.H != D(h)) { if (pic != null) pic.Free(); pic = new Pic(o, D(w), D(h)); } List<Card> l = Shown(); at = Math.Max(0, Math.Min(at, l.Count - 1)); List<string> pcs = new List<string>(); foreach (Peer p in o.eng.Net.All()) pcs.Add(p.Name); pcs.Sort(StringComparer.OrdinalIgnoreCase);
                using (Bitmap b = new Bitmap(pic.W, pic.H, pic.W * 4, PixelFormat.Format32bppRgb, pic.Mem)) using (Graphics g = Graphics.FromImage(b)) using (Font big = new Font("Sans", 14, GraphicsUnit.Pixel), bold = new Font("Sans", 13, FontStyle.Bold, GraphicsUnit.Pixel), small = new Font("Sans", 12, GraphicsUnit.Pixel)) using (StringFormat one = new StringFormat(StringFormatFlags.NoWrap)) using (SolidBrush ink = new SolidBrush(Color.FromArgb(244, 245, 247)), dim = new SolidBrush(Color.FromArgb(152, 157, 168)), card = new SolidBrush(Color.FromArgb(27, 28, 33)), lit = new SolidBrush(Color.FromArgb(46, 48, 56)), hole = new SolidBrush(Color.FromArgb(16, 17, 20)))
                {
                    one.Trimming = StringTrimming.EllipsisCharacter; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Color.FromArgb(19, 20, 23)); g.ScaleTransform((float)k, (float)k);
                    for (int i = 0; i < l.Count; i++)
                    {
                        Rectangle r = Spot(i); if (r.Bottom < Top - 10 || r.Y > h) continue; Card c = l[i]; using (GraphicsPath p = Round(r, 18)) g.FillPath(i == at ? lit : card, p); Rectangle q = new Rectangle(r.X + 10, r.Y + 10, r.Width - 20, r.Height - 56); g.FillRectangle(hole, q);
                        if (c.Pic != null) { double f = Math.Min(q.Width / (double)c.Pic.Width, q.Height / (double)c.Pic.Height); int pw = (int)(c.Pic.Width * f), ph = (int)(c.Pic.Height * f); g.DrawImage(c.Pic, q.X + (q.Width - pw) / 2, q.Y + (q.Height - ph) / 2, pw, ph); } else { string s = c.Id < 0 ? "The whole screen" : c.Min ? "Minimized" : ""; SizeF z = g.MeasureString(s, small); g.DrawString(s, small, dim, q.X + (q.Width - z.Width) / 2, q.Y + (q.Height - z.Height) / 2); }
                        g.DrawString(c.Title, bold, ink, new RectangleF(r.X + 9, r.Bottom - 40, r.Width - 16, 18), one); using (SolidBrush t = new SolidBrush(tint[Math.Max(0, pcs.IndexOf(c.Pc)) % tint.Length])) g.FillEllipse(t, r.X + 12, r.Bottom - 17, 8, 8); View v = null; Peer peer = o.eng.Net.Find(c.Pc); if (peer != null) v = o.Get(Key(peer, c.Id)); g.DrawString(c.Pc + (v != null ? ", shown here" : ""), small, dim, r.X + 24, r.Bottom - 21);
                    }
                    g.FillRectangle(hole, 0, 0, w, Top - 14); g.DrawString(typed == "" ? "Type to find a window on another PC" : typed + "|", big, typed == "" ? dim : ink, 22, 14); g.DrawString("Click one to show it here. Esc closes this.", small, dim, 22, 38);
                    if (l.Count == 0) { string s = pcs.Count == 0 ? "No other PC is connected" : typed != "" ? "Nothing matches" : unchecked(Environment.TickCount - began) < 3000 ? "Looking..." : "They have no windows open"; SizeF z = g.MeasureString(s, big); g.DrawString(s, big, dim, (w - z.Width) / 2, h / 2 - 20); }
                }
                Show();
            }
            void Show() { pic.Show(Win, gc, 0, 0, 0, 0, pic.W, pic.H); XFlush(o.d); }
            int Under(int x, int y) { if (y < Top - 14) return -1; int n = Shown().Count; for (int i = 0; i < n; i++) if (Spot(i).Contains(x, y)) return i; return -1; }
            void Choose(int i) { List<Card> l = Shown(); if (i < 0 || i >= l.Count) return; Card c = l[i]; End(); o.Bring(c); }
            void Move(int i) { int n = Shown().Count; at = Math.Max(0, Math.Min(n - 1, i)); Rectangle r = Spot(at); if (r.Bottom > h - 10) scroll += r.Bottom - h + 10; if (r.Y < Top) scroll -= Top - r.Y; scroll = Math.Max(0, scroll); Draw(); }
            public void Event(int type, IntPtr e)
            {
                if (type == 12) { if (Marshal.ReadInt32(e, 56) == 0) Show(); return; } if (type == 22) { int nw = U(Marshal.ReadInt32(e, 56)), nh = U(Marshal.ReadInt32(e, 60)); if (nw == w && nh == h) return; w = nw; h = nh; Draw(); return; } if (type == 33) { End(); return; }
                if (type == 9) { had = true; return; } if (type == 10) { int mode = Marshal.ReadInt32(e, 40); if (had && mode == 0) End(); return; }
                if (type == 6) { int i = Under(U(Marshal.ReadInt32(e, 64)), U(Marshal.ReadInt32(e, 68))); if (i >= 0 && i != at) { at = i; Draw(); } return; }
                if (type == 4) { int b = Marshal.ReadInt32(e, 84); if (b == 1) Choose(Under(U(Marshal.ReadInt32(e, 64)), U(Marshal.ReadInt32(e, 68)))); else if (b == 4 || b == 5) { int rows = (Shown().Count + Cols - 1) / Cols, max = Math.Max(0, Top + rows * (CH + Gap) - h); scroll = Math.Max(0, Math.Min(max, scroll + (b == 5 ? 90 : -90))); Draw(); } return; }
                if (type != 2) return; byte[] t = new byte[32]; UIntPtr sym; int n = XLookupString(e, t, 32, out sym, IntPtr.Zero); ulong s = (ulong)sym;
                if (s == 0xFF1B) { End(); return; } if (s == 0xFF0D || s == 0xFF8D) { Choose(at); return; } if (s == 0xFF51) { Move(at - 1); return; } if (s == 0xFF53) { Move(at + 1); return; } if (s == 0xFF52) { Move(at - Cols); return; } if (s == 0xFF54) { Move(at + Cols); return; }
                if (s == 0xFF08) { if (typed != "") typed = typed.Substring(0, typed.Length - 1); at = scroll = 0; Draw(); return; } if (n > 0 && t[0] >= 32 && (Marshal.ReadInt32(e, 80) & 12) == 0) { typed += Encoding.UTF8.GetString(t, 0, n); at = scroll = 0; Draw(); }
            }
        }
    }
}
