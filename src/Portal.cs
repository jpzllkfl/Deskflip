// The PC you're looking at: a real window here, showing a program that runs on another PC.
// Windows treats it like any other, so moving, resizing, snapping and the taskbar all just work.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DeskFlip
{
    class PortalHost
    {
        readonly Engine eng; readonly Action<Action> ui;
        readonly Dictionary<string, Portal> all = new Dictionary<string, Portal>();
        readonly Dictionary<string, Rectangle> spots = new Dictionary<string, Rectangle>();     // where each window was last time
        readonly Dictionary<string, int> fills = new Dictionary<string, int>();
        public void Filling(string key, int slot) { lock (all) if (slot < 0) fills.Remove(key); else fills[key] = slot; }
        public const int MovesItself = 102;
        public static int CursorId = 32512;

        public PortalHost(Engine e, Action<Action> onUi) { eng = e; ui = onUi; }
        public static string Key(string pc, long id) { return pc.ToLowerInvariant() + "/" + id; }
        public bool Holds(IntPtr h) { lock (all) foreach (Portal p in all.Values) if (p.Hwnd == h) return !p.Popup && !p.Screen_; return false; }
        public void Remember(string key, Rectangle r) { lock (all) spots[key] = r; }
        public Rectangle LastSpot(string key) { lock (all) { Rectangle r; return spots.TryGetValue(key, out r) ? r : Rectangle.Empty; } }

        // On the network thread.
        public void OnBulk(Peer p, Msg t, BinaryReader r)
        {
            long id = r.ReadInt64(); string key = Key(p.Name, id);
            lock (all)
            {
                if (t == Msg.WinOpen) { dropped.Remove(key); if (id < 0 && Peeking == "" && Layout.Same(peeked, p.Name) && unchecked(Environment.TickCount - peekedAt) < 2500 && !all.ContainsKey(key)) dropped.Add(key); }
                if (dropped.Contains(key)) { if (t == Msg.WinClose) dropped.Remove(key); return; }
            }
            if (t == Msg.WinOpen)
            {
                Portal.Spec s = new Portal.Spec();
                s.Title = r.ReadString(); s.Popup = r.ReadBoolean(); long parent = r.ReadInt64(); s.Parent = parent == 0 ? null : Key(p.Name, parent);
                s.W = r.ReadInt32(); s.H = r.ReadInt32(); s.Put = Put.Read(r); s.Grab = r.ReadBoolean(); s.Gx = r.ReadInt32(); s.Gy = r.ReadInt32(); s.Max = r.ReadBoolean();
                s.App = r.ReadString(); s.Icon = r.ReadBytes(Math.Min(r.ReadInt32(), 200000));
                // A screen that was filling a monitor when the connection dropped goes back to filling it.
                int filled; lock (all) if (id < 0 && s.Put.Slot < 0 && fills.TryGetValue(key, out filled)) { s.Put.Slot = filled; s.Put.X = s.Put.Y = 0; s.Put.W = s.Put.H = 1; }
                Portal old; lock (all) if (all.TryGetValue(key, out old)) all.Remove(key);
                bool peek = id < 0 && Peeking != "" && Layout.Same(Peeking, p.Name); ui(delegate { if (old != null) old.Finish(); if (peek && Peeking == "") return; s.Peek = peek; Portal n = new Portal(eng, p, id, key, s, this); lock (all) all[key] = n; n.Begin(); });
                return;
            }
            Portal w = null;
            for (int i = 0; i < 100 && w == null; i++) { w = Get(key); if (w == null) System.Threading.Thread.Sleep(10); }  // still being created
            if (w == null) return;
            if (t == Msg.WinTiles) w.Tiles(r);
            else if (t == Msg.WinTitle) { string s = r.ReadString(); ui(delegate { w.SetTitle(s); }); }
            else if (t == Msg.WinPut) { Put put = Put.Read(r); ui(delegate { w.Put_(put); }); }
            else if (t == Msg.WinState) { int st = r.ReadByte(); ui(delegate { w.State(st); }); }
            else if (t == Msg.WinPlace)
            {
                int x = r.ReadInt32(), y = r.ReadInt32(), cw = r.ReadInt32(), ch = r.ReadInt32(); bool min = r.ReadBoolean();
                ui(delegate { w.Place(x, y, cw, ch, min); });
            }
            else if (t == Msg.WinClose) { lock (all) all.Remove(key); ui(w.Finish); }
        }
        public void OnHit(Peer p, BinaryReader r)
        {
            Portal w = Get(Key(p.Name, r.ReadInt64())); int x = r.ReadInt32(), y = r.ReadInt32(), c = r.ReadInt32();
            if (w != null && w.Screen_) { if (r.BaseStream.Length - r.BaseStream.Position >= 16) { Rectangle b = new Rectangle(r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32()); w.Bar(x, y, c == 2 ? b : Rectangle.Empty); } return; }
            if (w != null) ui(delegate { w.Hit(x, y, c); });
        }
        // A screen that's only there while a key is held: on top of everything, and it never takes the keyboard.
        public volatile string Peeking = ""; string peeked = ""; int peekedAt; readonly HashSet<string> dropped = new HashSet<string>();      // still arriving, no longer wanted
        public void EndPeek(string pc)
        {
            lock (all) { Peeking = ""; peeked = pc; peekedAt = Environment.TickCount; foreach (string k in all.Keys) if (all[k].Peek) dropped.Add(k); } ui(delegate { List<Portal> l = new List<Portal>(); lock (all) foreach (string k in new List<string>(all.Keys)) if (all[k].Peek) { l.Add(all[k]); all.Remove(k); } foreach (Portal p in l) p.Finish(); });
        }
        public Portal Get(string key) { lock (all) { Portal p; return key != null && all.TryGetValue(key, out p) ? p : null; } }
        public Portal Of(IntPtr h) { lock (all) foreach (Portal p in all.Values) if (p.Hwnd == h) return p; return null; }
        // The PC whose window or screen is being used here, or null.
        public string InFront() { Portal p = Of(Native.GetForegroundWindow()); return p == null ? null : p.From.Name; }
        public bool Uses(string pc) { lock (all) foreach (Portal p in all.Values) if (Layout.Same(p.From.Name, pc)) return true; return false; }
        // The PC whose whole screen is filling one of ours, or null.
        public string ScreenOn(int slot) { Portal p = ScreenAt(slot); return p == null ? null : p.From.Name; }
        public Portal ScreenAt(int slot)
        {
            Layout l = eng.CurrentLayout; lock (all) foreach (Portal p in all.Values) { if (!p.Screen_ || !p.Fills) continue; Native.RECT r; if (Native.GetWindowRect(p.Hwnd, out r) && l.SlotAt((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2) == slot) return p; }
            return null;
        }
        public Portal HoldingFrom(Peer p) { lock (all) foreach (Portal w in all.Values) if (w.From == p && w.Pressed) return w; return null; }
        public List<Portal> Windows() { lock (all) { List<Portal> l = new List<Portal>(); foreach (Portal p in all.Values) if (!p.Popup) l.Add(p); return l; } }

        public void PeerGone(Peer p)
        {
            List<Portal> l = new List<Portal>();
            lock (all) foreach (string k in new List<string>(all.Keys)) if (all[k].From == p) { l.Add(all[k]); all.Remove(k); }
            ui(delegate { foreach (Portal f in l) f.Finish(); });
        }
        // Sends the active window back to its own PC. False if the active window isn't from another PC.
        public bool SendHome()
        {
            Portal f = Form.ActiveForm as Portal;
            if (f == null) return false;
            f.GoHome(false, 0, 0, new Put()); return true;
        }
        public int Count { get { lock (all) return all.Count; } }
    }

    unsafe class Portal : Form
    {
        public class Spec { public string Title, Parent, App; public bool Popup, Grab, Max, Peek; public int W, H, Gx, Gy; public Put Put; public byte[] Icon; }

        public readonly Peer From; public readonly long Id; public readonly bool Popup; public readonly IntPtr Hwnd;
        public readonly bool Screen_;       // a whole monitor of the other PC rather than one window
        public bool Peek { get { return spec.Peek; } }
        readonly string key; readonly Engine eng; readonly PortalHost host; readonly Spec spec;
        readonly object gate = new object();
        IntPtr mem; Bitmap bmp; int bw, bh;
        bool finishing, shown, sizing, minBySource, full; int buttons; Rectangle beforeFull; bool maxBeforeFull;
        Size remote, asked; int askedTick;
        readonly System.Windows.Forms.Timer settle = new System.Windows.Forms.Timer();

        public Portal(Engine e, Peer from, long i, string k, Spec s, PortalHost h)
        {
            eng = e; From = from; Id = i; key = k; host = h; spec = s; Popup = s.Popup; Screen_ = WindowShare.IsScreen(new IntPtr(i)); remote = new Size(s.W, s.H);
            StartPosition = FormStartPosition.Manual; AutoScaleMode = AutoScaleMode.None;
            SetStyle(ControlStyles.Opaque | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
            FormBorderStyle = Popup ? FormBorderStyle.None : FormBorderStyle.Sizable;
            ShowInTaskbar = !Popup && !s.Peek;      // popups are on top by style: setting TopMost would also take the keyboard
            SetTitle(s.Title);
            if (s.Icon.Length > 0) try { using (Bitmap b = new Bitmap(new MemoryStream(s.Icon))) Icon = System.Drawing.Icon.FromHandle(b.GetHicon()); } catch { }
            Hwnd = Handle;
            if (!Popup)
            {
                Shell.SetAppId(Hwnd, "DeskFlip." + from.Name + "." + (s.App == "" ? i.ToString() : Path.GetFileNameWithoutExtension(s.App)));
                // A thin border in the PC's colour is the only sign it isn't local.
                try { Color c = Theme.Pc(from.Name); int v = c.R | c.G << 8 | c.B << 16, round = 2; Native.DwmSetWindowAttribute(Hwnd, 34, ref v, 4); Native.DwmSetWindowAttribute(Hwnd, 33, ref round, 4); } catch { }
                if (Screen_) { Theme.DarkFrame(Hwnd); Icon = Tray.Mark; }
                Native.SetWindowPos(Hwnd, IntPtr.Zero, 0, 0, 0, 0, 0x20 | 0x17);     // drop the standard frame
            }
            settle.Interval = 45; settle.Tick += delegate { settle.Stop(); AskSize(); };
        }
        public void SetTitle(string t) { Text = t; }
        protected override bool ShowWithoutActivation { get { return Popup || spec.Peek || eng.Arranging; } }
        protected override CreateParams CreateParams
        { get { CreateParams c = base.CreateParams; if (Popup || spec != null && spec.Peek) c.ExStyle |= 0x08000000 | 0x80 | 0x8; return c; } }

        public void Finish()
        {
            if (!Popup && shown && !finishing && WindowState != FormWindowState.Minimized) host.Remember(key, Native.IsZoomed(Hwnd) ? RestoreBounds : full ? beforeFull : Bounds);
            finishing = true; settle.Stop(); Close(); Dispose();
        }
        protected override void Dispose(bool d)
        {
            base.Dispose(d); if (d) settle.Dispose();
            DropSprite(); lock (work) lock (gate) { if (view != IntPtr.Zero) Marshal.FreeHGlobal(view); view = IntPtr.Zero; vw = vh = 0; if (projector != null) projector.End(); projector = null; if (bmp != null) bmp.Dispose(); bmp = null; if (mem != IntPtr.Zero) Marshal.FreeHGlobal(mem); mem = IntPtr.Zero; bw = bh = 0; finishing = true; }
        }

        // ---- appearing

        public void Begin()
        {
            if (Popup) return;      // shown when its position arrives
            Layout l = eng.CurrentLayout; Size size = remote;
            if (spec.Grab)
            {
                eng.Grab(Hwnd, delegate { try { Invoke((Action)delegate { Native.POINT c; Native.GetCursorPos(out c); Go(new Rectangle(c.X - Math.Min(spec.Gx, size.Width - 10), c.Y - spec.Gy, size.Width, size.Height)); hit = 2; hitAt = new Point(c.X - Bounds.X, c.Y - Bounds.Y); }); WindowShare.Raise(Hwnd, true); } catch { } System.Threading.Thread.Sleep(20); });
                return;
            }
            Rectangle r = spec.Put.On(l, size), last = host.LastSpot(key);
            if (r.IsEmpty && last.Width > 0 && l.IsVisible(last.X + last.Width / 2, last.Y + 10)) r = last;
            if (r.IsEmpty)
            {
                Put mid = new Put(); Native.POINT c; Native.GetCursorPos(out c); mid.Slot = l.SlotAt(c.X, c.Y);
                if (mid.Slot < 0 || !l.Mine(mid.Slot)) for (int i = 0; i < l.Owners.Length; i++) if (l.Mine(i)) { mid.Slot = i; break; }
                r = mid.On(l, size); if (r.IsEmpty) r = new Rectangle(80, 80, size.Width, size.Height);
            }
            if (Screen_) { ShowScreen(r, spec.Put.Full); return; }
            bool max = spec.Max || spec.Put.Full;
            if (max) { r.Inflate(-r.Width / 8, -r.Height / 8); }
            Go(r); if (max) WindowState = FormWindowState.Maximized;
            if (!eng.Arranging) Front(); else eng.Placed = Hwnd;
        }
        // Windows doesn't let a background program step forward just by asking.
        void Front() { WindowShare.Raise(Hwnd, true); Activate(); }
        // Fills a monitor edge to edge, or sits in an ordinary window in the same shape.
        void ShowScreen(Rectangle r, bool fill)
        {
            Rectangle mon = Screen.FromRectangle(r).Bounds; int at = eng.CurrentLayout.IndexAt(r.X + r.Width / 2, r.Y + r.Height / 2);
            if (at >= 0) mon = eng.CurrentLayout.Rects[at];
            if (WindowState != FormWindowState.Normal) WindowState = FormWindowState.Normal;
            if (!fill && !spec.Put.Snap)
            {
                double k = Math.Min(1, Math.Min(mon.Width * .7 / remote.Width, mon.Height * .7 / remote.Height)); int w = (int)(remote.Width * k), h = (int)(remote.Height * k);
                r = new Rectangle(mon.X + (mon.Width - w) / 2, mon.Y + (mon.Height - h) / 2, w, h);
            }
            if (!spec.Peek) host.Filling(key, fill && at >= 0 ? eng.CurrentLayout.SlotOf[at] : -1);
            full = fill; FormBorderStyle = fill ? FormBorderStyle.None : FormBorderStyle.Sizable; MaximizeBox = true;
            Go(fill ? mon : r); if (spec.Peek) Native.SetWindowPos(Hwnd, new IntPtr(-1), 0, 0, 0, 0, 0x13); else if (!eng.Arranging) Front(); Invalidate();
        }
        // Where the picture sits in the window: whole, centred, never stretched out of shape.
        Rectangle Fit()
        {
            Size c = ClientSize; if (!Screen_ || bw < 1 || bh < 1 || bw == c.Width && bh == c.Height) return new Rectangle(0, 0, bw, bh);
            double k = Math.Min(c.Width / (double)bw, c.Height / (double)bh); int w = Math.Max(1, (int)(bw * k)), h = Math.Max(1, (int)(bh * k)); return new Rectangle((c.Width - w) / 2, (c.Height - h) / 2, w, h);
        }
        void Go(Rectangle r) { Native.SetWindowPos(Hwnd, IntPtr.Zero, r.X, r.Y, r.Width, r.Height, 0x14); if (!shown) { shown = true; Show(); Top_(); } }
        void Top_() { Native.SetWindowPos(Hwnd, IntPtr.Zero, 0, 0, 0, 0, 0x13); }

        public void Put_(Put p)
        {
            if (Native.IsIconic(Hwnd)) { minBySource = false; Send(Msg.WinRestore, null); }
            if (Native.IsZoomed(Hwnd) || Native.IsIconic(Hwnd)) WindowState = FormWindowState.Normal;
            Rectangle r = p.On(eng.CurrentLayout, Size);
            if (Screen_ && !r.IsEmpty) { spec.Put = p; ShowScreen(r, p.Full); return; }
            if (r.IsEmpty) { if (!eng.Arranging) Activate(); return; }
            if (p.Full) { r.Inflate(-r.Width / 8, -r.Height / 8); Go(r); WindowState = FormWindowState.Maximized; } else Go(r);
            if (eng.Arranging) { eng.Placed = Hwnd; Top_(); } else Front();
        }

        // Its own maximize button or keyboard shortcut was used over there: do it here instead.
        public void State(int s)
        {
            if (s == 1) WindowState = Native.IsZoomed(Hwnd) ? FormWindowState.Normal : FormWindowState.Maximized;
            else if (s == 2 && !full)
            {
                maxBeforeFull = Native.IsZoomed(Hwnd); if (maxBeforeFull) WindowState = FormWindowState.Normal;
                beforeFull = Bounds; full = true; TopMost = true; Bounds = Screen.FromControl(this).Bounds;
            }
            else if (s == 3 && full) { full = false; TopMost = false; Bounds = beforeFull; if (maxBeforeFull) WindowState = FormWindowState.Maximized; }
        }

        public void Place(int x, int y, int w, int h, bool min)
        {
            if (finishing) return;
            if (Popup)
            {
                Portal par = host.Get(spec.Parent); if (par == null || par.IsDisposed) return;
                Point o = par.PointToScreen(new Point(x, y)); Bounds = new Rectangle(o.X, o.Y, w, h);
                if (!shown) { shown = true; Show(); Native.SetWindowPos(Hwnd, new IntPtr(-1), 0, 0, 0, 0, 0x13); }
                return;
            }
            if (min != minBySource) { minBySource = min; if (min) WindowState = FormWindowState.Minimized; else if (Native.IsIconic(Hwnd)) Native.ShowWindowAsync(Hwnd, 9); }
            if (min) return;
            remote = new Size(w, h);
            if (Screen_) { Invalidate(); return; }
            // The program picked a size of its own, such as a minimum. Follow it, unless it's snapped or being dragged.
            if (shown && !sizing && !full && remote != ClientSize && !Native.IsZoomed(Hwnd) && !Native.IsIconic(Hwnd) && unchecked(Environment.TickCount - askedTick) > 400 && !Snapped()) Go(new Rectangle(Bounds.X, Bounds.Y, w, h));
            Invalidate();
        }
        bool Snapped() { Rectangle a = Screen.FromControl(this).WorkingArea, b = Bounds; return (b.Top == a.Top && b.Bottom == a.Bottom) || (b.Left == a.Left && (b.Top == a.Top || b.Bottom == a.Bottom)) || (b.Right == a.Right && (b.Top == a.Top || b.Bottom == a.Bottom)); }

        void AskSize()
        {
            if (Popup || Screen_ || !shown || finishing || full || Native.IsIconic(Hwnd)) return;
            Size c = ClientSize; if (c == asked && c == remote || c.Width < 40 || c.Height < 20) return;
            asked = c; askedTick = Environment.TickCount; Send(Msg.WinSize, delegate(BinaryWriter w) { w.Write(c.Width); w.Write(c.Height); });
        }

        // ---- picture

        public void Tiles(BinaryReader r)
        {
            int w = r.ReadInt32(), h = r.ReadInt32();
            if (w < 1 || h < 1 || w > 8192 || h > 8192) throw new InvalidDataException("bad window size");
            Rectangle dirty = Rectangle.Empty; bool resized = false;
            // Unpacking a big picture takes a while. Painting, and with it the mouse, doesn't wait for that.
            lock (work)
            {
                if (finishing) return;
                if (w != bw || h != bh)
                {
                    IntPtr n = Marshal.AllocHGlobal(new IntPtr((long)w * h * 4)); uint* m = (uint*)n, o = (uint*)mem;
                    // Start from the old picture so a resize doesn't flash.
                    for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) m[(long)y * w + x] = y < bh && x < bw ? o[(long)y * bw + x] : 0xFF1E1F24;
                    lock (gate) { if (bmp != null) bmp.Dispose(); if (mem != IntPtr.Zero) Marshal.FreeHGlobal(mem); mem = n; bmp = new Bitmap(w, h, w * 4, PixelFormat.Format32bppRgb, mem); bw = w; bh = h; } resized = true;
                }
                byte kind;
                while ((kind = r.ReadByte()) != 0)
                {
                    int x = r.ReadInt32(), y = r.ReadInt32(), tw = r.ReadInt32(), th = r.ReadInt32(), n = r.ReadInt32();
                    if (x < 0 || y < 0 || tw < 1 || th < 1 || tw > w - x || th > h - y) throw new InvalidDataException("bad tile");
                    if (kind == 3) { if (Math.Abs((long)n) >= th) throw new InvalidDataException("bad scroll"); Pixels.Shift((uint*)mem, w, x, y, tw, th, n); }
                    else
                    {
                        if (n < 0 || n > 4100000 + (kind == 6 ? 8192 : 0)) throw new InvalidDataException("bad tile");
                        byte[] b = r.ReadBytes(n);
                        if (b.Length != n) throw new InvalidDataException("short tile");
                        if (kind == 6)
                        {
                            // Film of the whole thing, and which tiles of it to draw. The film can run a picture behind, so what's owed is kept.
                            int ml = ((tw + 63) / 64 * ((th + 31) / 32) + 7) / 8; if (n < ml + 7) throw new InvalidDataException("short film"); if (owed == null || owed.Length != ml) owed = new byte[ml]; for (int i = 0; i < ml; i++) owed[i] |= b[i];
                            byte[] film = new byte[n - ml]; Buffer.BlockCopy(b, ml, film, 0, film.Length); if (projector == null) projector = new Projector();
                            if (!projector.Show(film, (uint*)mem + (long)y * w + x, w, new Rectangle(0, 0, tw, th), owed)) continue; int gw = (tw + 63) / 64, x0 = gw, x1 = -1, y0 = 9999, y1 = -1; for (int i = 0; i < gw * ((th + 31) / 32); i++) if ((owed[i >> 3] >> (i & 7) & 1) != 0) { x0 = Math.Min(x0, i % gw); x1 = Math.Max(x1, i % gw); y0 = Math.Min(y0, i / gw); y1 = Math.Max(y1, i / gw); }
                            Array.Clear(owed, 0, ml); if (x1 < 0) continue; Rectangle u = Rectangle.FromLTRB(x + x0 * 64, y + y0 * 32, x + Math.Min(tw, (x1 + 1) * 64), y + Math.Min(th, (y1 + 1) * 32)); dirty = dirty.IsEmpty ? u : Rectangle.Union(dirty, u); continue;
                        }
                        if (kind == 5) { if (projector == null) projector = new Projector(); projector.Show(b, (uint*)mem + (long)y * w + x, w, new Rectangle(0, 0, tw, th)); }
                        else if (kind == 4) Photo(b, w, x, y, tw, th);
                        else
                        {
                            if (kind == 2)
                            {
                                int max = Pixels.Bound(tw, th), got = 0, k; byte[] full = new byte[max];
                                using (DeflateStream z = new DeflateStream(new MemoryStream(b), CompressionMode.Decompress)) while (got < max && (k = z.Read(full, got, max - got)) > 0) got += k;
                                b = full; n = got;
                            }
                            Pixels.Decode(b, 0, n, (uint*)mem, w, x, y, tw, th);
                        }
                    }
                    Rectangle t = new Rectangle(x, y, tw, th);
                    dirty = dirty.IsEmpty ? t : Rectangle.Union(dirty, t);
                }
            }
            tilesAt = Environment.TickCount; Send(Msg.WinAck, null); Rectangle spot = resized ? Rectangle.Empty : Screen_ ? Scale(dirty) : dirty;
            try { BeginInvoke((Action)delegate { if (spot.IsEmpty) Invalidate(); else Invalidate(spot); }); } catch { }
        }

        public uint At(int x, int y) { lock (gate) return mem == IntPtr.Zero || x >= bw || y >= bh ? 0 : ((uint*)mem)[(long)y * bw + x]; }      // for the tests
        readonly object work = new object(); byte[] owed;
        // A screen of another size: a copy that's already the right size for this one, brought up to date where something changed.
        IntPtr view; int vw, vh;
        Rectangle Scale(Rectangle d)
        {
            lock (work)
            {
                Rectangle f = lastFit; if (finishing || mem == IntPtr.Zero || f.Width < 1 || f.Height < 1 || f.Width == bw && f.Height == bh) return Rectangle.Empty;
                if (vw != f.Width || vh != f.Height) { IntPtr n = Marshal.AllocHGlobal(new IntPtr((long)f.Width * f.Height * 4)); lock (gate) { if (view != IntPtr.Zero) Marshal.FreeHGlobal(view); view = n; vw = f.Width; vh = f.Height; } d = Rectangle.Empty; }
                bool all = d.IsEmpty; double kx = vw / (double)bw, ky = vh / (double)bh; int x0 = all ? 0 : Math.Max(0, (int)(d.X * kx) - 2), y0 = all ? 0 : Math.Max(0, (int)(d.Y * ky) - 2), x1 = all ? vw : Math.Min(vw, (int)(d.Right * kx) + 3), y1 = all ? vh : Math.Min(vh, (int)(d.Bottom * ky) + 3);
                Pixels.Fit((uint*)mem, bw, bh, (uint*)view, vw, vh, x0, y0, x1, y1); return all ? Rectangle.Empty : new Rectangle(f.X + x0, f.Y + y0, x1 - x0, y1 - y0);
            }
        }
        Rectangle lastFit;

        // ---- on another PC's whole screen, a window being dragged follows the mouse at once
        // What's under the title bar is lifted off the picture and carried along here, while the real one makes its way over there and back.
        // It's put down as soon as the picture has caught up.

        Rectangle barOf; Point barAt; int barTick; IntPtr sprite; int sw, sh; Point grabbed, carriedTo; bool armed, putDown; int putAt; volatile int tilesAt; readonly System.Windows.Forms.Timer settleDown = new System.Windows.Forms.Timer();
        public void Bar(int x, int y, Rectangle b) { lock (work) { barAt = new Point(x, y); barOf = b; barTick = Environment.TickCount; } }
        void CarryStart(Point p) { DropSprite(); lock (work) armed = !barOf.IsEmpty && barOf.Contains(p) && Math.Abs(p.Y - barAt.Y) <= 5 && Math.Abs(p.X - barAt.X) <= 40 && unchecked(Environment.TickCount - barTick) < 60000; grabbed = p; }
        double Kx { get { return lastFit.Width / (double)Math.Max(1, bw); } } double Ky { get { return lastFit.Height / (double)Math.Max(1, bh); } }
        Rectangle SpriteAt { get { return new Rectangle(lastFit.X + (int)Math.Round((barOf.X + carriedTo.X - grabbed.X) * Kx), lastFit.Y + (int)Math.Round((barOf.Y + carriedTo.Y - grabbed.Y) * Ky), sw, sh); } }
        void Carry(Point p)
        {
            if (!armed) return; if (sprite == IntPtr.Zero)
            {
                if (Math.Abs(p.X - grabbed.X) + Math.Abs(p.Y - grabbed.Y) < 6) return;
                lock (gate)
                {
                    bool same = lastFit.Width == bw && lastFit.Height == bh; IntPtr from = same ? mem : view; int fw = same ? bw : vw, fh = same ? bh : vh; if (from == IntPtr.Zero || fw != lastFit.Width) { armed = false; return; }
                    Rectangle r = Rectangle.Intersect(Rectangle.FromLTRB((int)Math.Round(barOf.X * Kx), (int)Math.Round(barOf.Y * Ky), (int)Math.Round(barOf.Right * Kx), (int)Math.Round(barOf.Bottom * Ky)), new Rectangle(0, 0, fw, fh)); if (r.Width < 20 || r.Height < 10) { armed = false; return; }
                    // Part of it may be off the edge of the screen. Only what can be seen is carried.
                    barOf = new Rectangle((int)Math.Round(r.X / Kx), (int)Math.Round(r.Y / Ky), (int)Math.Round(r.Width / Kx), (int)Math.Round(r.Height / Ky)); sw = r.Width; sh = r.Height; sprite = Marshal.AllocHGlobal(new IntPtr((long)sw * sh * 4));
                    for (int y = 0; y < sh; y++) Pixels.Move((byte*)from + ((long)(r.Y + y) * fw + r.X) * 4, (byte*)sprite + (long)y * sw * 4, sw * 4);
                }
                carriedTo = grabbed;
            }
            Rectangle was = SpriteAt; carriedTo = p; Rectangle now = SpriteAt; Invalidate(was); Invalidate(now); Update();
        }
        void CarryEnd()
        {
            armed = false; if (sprite == IntPtr.Zero || putDown) return; putDown = true; putAt = Environment.TickCount;
            if (settleDown.Interval != 25) { settleDown.Interval = 25; settleDown.Tick += delegate { int n = Environment.TickCount; if (unchecked(n - putAt) > 900 || unchecked(n - putAt) > 160 && unchecked(n - tilesAt) > 110) DropSprite(); }; } settleDown.Start();
        }
        void DropSprite() { settleDown.Stop(); putDown = armed = false; if (sprite == IntPtr.Zero) return; Rectangle r = SpriteAt; Marshal.FreeHGlobal(sprite); sprite = IntPtr.Zero; Invalidate(r); }
        // Nothing is drawn under the carried window first, which would flicker.
        void PaintRound(Graphics g, IntPtr pic, int stride, Rectangle f, Rectangle v)
        {
            Rectangle s = sprite == IntPtr.Zero ? Rectangle.Empty : Rectangle.Intersect(SpriteAt, v); if (s.IsEmpty) { Blit(g, pic, stride, v.X - f.X, v.Y - f.Y, v.X, v.Y, v.Width, v.Height); return; }
            foreach (Rectangle r in new Rectangle[] { Rectangle.FromLTRB(v.X, v.Y, v.Right, s.Y), Rectangle.FromLTRB(v.X, s.Bottom, v.Right, v.Bottom), Rectangle.FromLTRB(v.X, s.Y, s.X, s.Bottom), Rectangle.FromLTRB(s.Right, s.Y, v.Right, s.Bottom) }) Blit(g, pic, stride, r.X - f.X, r.Y - f.Y, r.X, r.Y, r.Width, r.Height);
        }
        void PaintSprite(Graphics g, Rectangle c) { if (sprite == IntPtr.Zero) return; Rectangle s = SpriteAt, r = Rectangle.Intersect(Rectangle.Intersect(s, c), lastFit); Blit(g, sprite, sw, r.X - s.X, r.Y - s.Y, r.X, r.Y, r.Width, r.Height); }
        [DllImport("gdi32.dll")] static extern int SetDIBitsToDevice(IntPtr dc, int x, int y, uint w, uint h, int sx, int sy, uint start, uint lines, IntPtr bits, ref Native.BITMAPINFO i, uint use);
        static void Blit(Graphics g, IntPtr pic, int stride, int sx, int sy, int x, int y, int w, int h)
        {
            if (w < 1 || h < 1) return; Native.BITMAPINFO i = new Native.BITMAPINFO(); i.biSize = 40; i.biWidth = stride; i.biHeight = -h; i.biPlanes = 1; i.biBitCount = 32; IntPtr dc = g.GetHdc();
            try { SetDIBitsToDevice(dc, x, y, (uint)w, (uint)h, sx, 0, 0, (uint)h, new IntPtr((long)pic + (long)sy * stride * 4), ref i, 0); } finally { g.ReleaseHdc(dc); }
        }
        Projector projector;
        void Photo(byte[] b, int w, int x, int y, int tw, int th)
        {
            using (Bitmap q = new Bitmap(new MemoryStream(b)))
            {
                if (q.Width != tw || q.Height != th) throw new InvalidDataException("bad photo");
                BitmapData d = q.LockBits(new Rectangle(0, 0, tw, th), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
                try { for (int yy = 0; yy < th; yy++) { uint* f = (uint*)((byte*)d.Scan0 + (long)yy * d.Stride), o = (uint*)mem + (long)(y + yy) * w + x; for (int xx = 0; xx < tw; xx++) o[xx] = f[xx]; } }
                finally { q.UnlockBits(d); }
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            lock (gate)
            {
                Graphics g = e.Graphics; Rectangle c = e.ClipRectangle;
                if (Screen_)
                {
                    Rectangle f = Fit();
                    using (Region rest = new Region(ClientRectangle)) { if (bmp != null) rest.Exclude(f); using (SolidBrush b = new SolidBrush(Color.Black)) g.FillRegion(b, rest); }
                    if (mem == IntPtr.Zero) return; bool changed = f != lastFit; lastFit = f; Rectangle v = Rectangle.Intersect(c, f);
                    if (f.Width == bw && f.Height == bh) { PaintRound(g, mem, bw, f, v); PaintSprite(g, c); return; }
                    if (vw == f.Width && vh == f.Height && view != IntPtr.Zero) { PaintRound(g, view, vw, f, v); PaintSprite(g, c); }
                    else if (changed) Later.Do(delegate { Scale(Rectangle.Empty); try { BeginInvoke((Action)Invalidate); } catch { } }); return;
                }
                Rectangle pic = Rectangle.Intersect(c, new Rectangle(0, 0, bw, bh));
                if (pic != c) using (SolidBrush b = new SolidBrush(Color.FromArgb(30, 31, 36))) { if (bw < ClientSize.Width) g.FillRectangle(b, bw, 0, ClientSize.Width - bw, ClientSize.Height); if (bh < ClientSize.Height) g.FillRectangle(b, 0, bh, ClientSize.Width, ClientSize.Height - bh); }
                if (bmp == null || pic.Width < 1 || pic.Height < 1) return;
                Blit(g, mem, bw, pic.X, pic.Y, pic.X, pic.Y, pic.Width, pic.Height);
            }
        }

        // ---- input

        // A fast mouse reports a thousand times a second, which only fills the road. The newest place is what counts, and a click never overtakes it.
        Packet moved; int movedAt; System.Threading.Timer mover;
        void SendMove(int x, int y)
        {
            Packet p = new Packet(Msg.WinMouse); p.W.Write(Id); p.W.Write(x); p.W.Write(y);
            lock (held) { if (holding) { held.Enqueue(p); return; } long now = System.Diagnostics.Stopwatch.GetTimestamp() * 1000 / System.Diagnostics.Stopwatch.Frequency; int d = unchecked((int)now - movedAt); if (d >= 7 || d < 0) { movedAt = (int)now; moved = null; From.Send(p); return; } moved = p; if (mover == null) mover = new System.Threading.Timer(delegate { lock (held) Moved(); }); mover.Change(8 - d, -1); }
        }
        void Moved() { if (moved == null) return; Packet p = moved; moved = null; movedAt = (int)(System.Diagnostics.Stopwatch.GetTimestamp() * 1000 / System.Diagnostics.Stopwatch.Frequency); From.Send(p); }
        void Send(Msg m, Action<BinaryWriter> more) { Packet p = new Packet(m); p.W.Write(Id); if (more != null) more(p.W); if (m == Msg.WinAck) { From.Send(p); return; } lock (held) { Moved(); if (holding) { held.Enqueue(p); return; } From.Send(p); } }

        // Pasting something that's still on its way: the keys wait for it, in order, for a few seconds at most.
        readonly Queue<Packet> held = new Queue<Packet>(); bool holding;
        void Hold()
        {
            lock (held) { if (holding || eng.Clip == null || !eng.Clip.Busy(From)) return; holding = true; }
            Later.Do(delegate
            {
                for (int i = 0; i < 400 && !finishing && eng.Clip.Busy(From); i++) System.Threading.Thread.Sleep(12);
                lock (held) { while (held.Count > 0) From.Send(held.Dequeue()); holding = false; }
            });
        }
        public void GoHome(bool grab, int gx, int gy, Put put) { Send(Msg.WinHome, delegate(BinaryWriter w) { w.Write(grab); w.Write(gx); w.Write(gy); put.Write(w); }); }

        // Menus and dialogs count from the window they belong to, which holds still while they're dragged.
        Point Spot()
        {
            Native.POINT c; Native.GetCursorPos(out c); Portal par = Popup ? host.Get(spec.Parent) : null;
            Point q = (par ?? this).PointToClient(new Point(c.X, c.Y));
            if (!Screen_) return q;
            Rectangle f = Fit(); if (f.Width < 1 || f.Height < 1) return q;
            return new Point(Math.Max(0, Math.Min(bw - 1, (int)((q.X - f.X) * (double)bw / f.Width))), Math.Max(0, Math.Min(bh - 1, (int)((q.Y - f.Y) * (double)bh / f.Height))));
        }

        int hit = 1; Point hitAt = new Point(-99, -99);         // what's under the pointer, as told by the program itself
        bool waiting, waitingUp, waitingDouble; int framePress;
        static bool Near(Point a, Point b) { return Math.Abs(a.X - b.X) <= 3 && Math.Abs(a.Y - b.Y) <= 3; }

        public void Hit(int x, int y, int code)
        {
            if (code == PortalHost.MovesItself)
            {
                if (buttons == 0 || !Native.LeftIsDown && !Injector.LeftDown) return;
                buttons = 0; waitingUp = false;
                // It took a moment to find out. Catch up with the pointer first, so it's still holding the same spot.
                Native.POINT n; Native.GetCursorPos(out n); if (!Native.IsZoomed(Hwnd)) Native.SetWindowPos(Hwnd, IntPtr.Zero, Left + n.X - pressedAt.X, Top + n.Y - pressedAt.Y, 0, 0, 0x15);
                Press(2, false); return;
            }
            hit = code; hitAt = new Point(x, y);
            if (!waiting) return;
            waiting = false; Press(code, waitingDouble);
            if (waitingUp) { waitingUp = false; Release(); }
        }

        Point pressedAt;
        void LeftDown(bool dbl)
        {
            Activate(); waitingUp = false; { Native.POINT n; Native.GetCursorPos(out n); pressedAt = new Point(n.X, n.Y); }
            Point p = Spot();
            if (Screen_ && !dbl) CarryStart(p); if (Popup || Screen_) { Btn(2, 0, true); return; }
            // Ctrl+Alt and drag moves any window, from anywhere in it.
            if (Native.GetAsyncKeyState(0x11) < 0 && Native.GetAsyncKeyState(0x12) < 0) { Press(2, false); return; }
            if (Near(p, hitAt)) { Press(hit, dbl); return; }
            waiting = true; waitingDouble = dbl; Capture = true;
            Send(Msg.WinAsk, delegate(BinaryWriter w) { w.Write(p.X); w.Write(p.Y); });
        }
        void Press(int code, bool dbl)
        {
            framePress = 0;
            if (code == 2 && !full)
            {
                if (dbl) { WindowState = Native.IsZoomed(Hwnd) ? FormWindowState.Normal : FormWindowState.Maximized; return; }
                if (waitingUp) return;
                // From here Windows moves it: snapping, shaking and restoring from maximized included.
                Capture = false; Native.ReleaseCapture(); Native.POINT c; Native.GetCursorPos(out c);
                hitAt = new Point(-99, -99);
                Native.SendMessage(Hwnd, 0xA1, new IntPtr(2), new IntPtr((c.Y & 0xFFFF) << 16 | (c.X & 0xFFFF)));
                return;
            }
            if (code == 8 || code == 9 || code == 20) { framePress = code; Capture = true; return; }
            Btn(2, 0, true);
        }
        // Closing it here is only putting it away here: the program stays open on its own PC.
        void Leave() { foreach (int k in new List<int>(modsThere)) Mod(k, true); GoHome(false, 0, 0, new Put()); }
        void Release()
        {
            if (Screen_) CarryEnd();
            if (framePress != 0)
            {
                int f = framePress; framePress = 0; Capture = false;
                Native.POINT n; Native.GetCursorPos(out n); if (hit != f || Math.Abs(n.X - pressedAt.X) > 40 || Math.Abs(n.Y - pressedAt.Y) > 30) return; if (f == 20) { Leave(); return; }
                WindowState = f == 8 ? FormWindowState.Minimized : Native.IsZoomed(Hwnd) ? FormWindowState.Normal : FormWindowState.Maximized;
                return;
            }
            Btn(4, 0, false);
        }

        // ---- files dragged in from here, or out from there

        public bool Fills { get { return full; } }
        public bool Pressed { get { return buttons > 0 || waiting || framePress != 0; } }
        public int PressId { get { return Injector.PressCount; } }
        // The files are over there now, held at this same spot; from here on, this window passes on the moves and the drop.
        // Files from here are held over this window. Ending the drag they were in sends a button-up of its own, which may turn up here
        // late and isn't the person's. told: somebody will call Released when the real one comes.
        public Point TakeOver(bool told) { Point p = Point.Empty; Invoke((Action)delegate { WindowShare.Raise(Hwnd, false); p = Spot(); buttons = 1; Capture = true; carrying = told ? 2 : 1; carriedAt = Environment.TickCount; }); return p; }
        int carrying, carriedAt;
        // The button as far as Windows here knows is already up, so its real release may never reach this window.
        public void Released() { try { BeginInvoke((Action)delegate { carrying = 0; if (buttons > 0) Btn(4, 0, false); }); } catch { } }
        public void LetGo() { try { Invoke((Action)delegate { carrying = 0; buttons = 0; Capture = false; }); } catch { } }

        void Btn(uint flag, uint data, bool down)
        {
            if (down && !Popup) Mods_(true);
            if (down) { if (buttons++ == 0) Capture = true; } else { if (buttons == 0) return; if (--buttons == 0) Capture = false; }
            Point p = Spot();
            Send(Msg.WinButton, delegate(BinaryWriter w) { w.Write(p.X); w.Write(p.Y); w.Write(flag); w.Write(data); });
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            if (Popup || finishing) return;
            eng.SendClipboardTo(From.Name);
            Send(Msg.WinFocus, delegate(BinaryWriter w) { w.Write(true); });
        }
        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (Popup) return;
            buttons = 0; winKey = false; modsThere.Clear(); matchLocks = true;
            if (!From.Closed) Send(Msg.WinFocus, delegate(BinaryWriter w) { w.Write(false); });
        }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!finishing && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Leave(); return; }
            base.OnFormClosing(e);
        }

        // ---- keyboard

        // Every key belongs to the other PC, including Tab, Enter and the arrows.
        public override bool PreProcessMessage(ref Message m) { return false; }

        static readonly int[] modKeys = { 0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5 };
        readonly HashSet<int> modsThere = new HashSet<int>(); bool matchLocks = true;
        void Key(uint vk, uint sc, bool ext, bool up)
        {
            if (Array.IndexOf(modKeys, (int)vk) >= 0) { if (up) modsThere.Remove((int)vk); else modsThere.Add((int)vk); }
            if (!up && (vk == 0x56 && (Native.GetKeyState(0x11) & 0x8000) != 0 || vk == 0x2D && (Native.GetKeyState(0x10) & 0x8000) != 0)) Hold();
            bool locks = matchLocks && !up && !Injector.IsLock(vk); if (locks) matchLocks = false;
            Send(Msg.WinKey, delegate(BinaryWriter w) { w.Write((ushort)vk); w.Write((ushort)sc); w.Write(ext); w.Write(up); if (locks) w.Write(Injector.MyLocks()); });
        }
        // Ctrl, Shift or Alt may have gone down before this window was in front. Clicks, scrolls and keys should still have them.
        // With the mouse, go by the keys themselves: this window hasn't been hearing about them. While typing, go by the order things were typed in.
        void Mods_(bool mouse)
        {
            foreach (int k in modKeys) { bool on = ((mouse ? Native.GetAsyncKeyState(k) : Native.GetKeyState(k)) & 0x8000) != 0; if (on != modsThere.Contains(k)) Mod(k, !on); }
        }
        void Mod(int k, bool up) { Key((uint)k, k == 0xA0 ? 0x2Au : k == 0xA1 ? 0x36u : k < 0xA4 ? 0x1Du : 0x38u, k == 0xA3 || k == 0xA5, up); }

        bool winKey, typed;
        protected override void WndProc(ref Message m)
        {
            int msg = m.Msg; long wp = m.WParam.ToInt64(), lp = m.LParam.ToInt64();
            uint hi = (uint)(wp >> 16) & 0xFFFF;
            if (!Popup && !Screen_)
                switch (msg)
                {
                    case 0x83:      // the program draws its own frame, so ours takes no room
                        if (wp == 0) break;
                        if (Native.IsZoomed(m.HWnd))
                        {
                            Native.RECT r = (Native.RECT)Marshal.PtrToStructure(m.LParam, typeof(Native.RECT));
                            Rectangle a = Screen.FromRectangle(Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom)).WorkingArea;
                            r.Left = a.Left; r.Top = a.Top; r.Right = a.Right; r.Bottom = a.Bottom; Marshal.StructureToPtr(r, m.LParam, false);
                        }
                        m.Result = IntPtr.Zero; return;
                    case 0x84:
                    {
                        int x = (short)(lp & 0xFFFF), y = (short)(lp >> 16 & 0xFFFF), e = full || Native.IsZoomed(m.HWnd) ? 0 : 6; Rectangle b = Bounds;
                        bool l = x < b.Left + e, r = x >= b.Right - e, t = y < b.Top + e, o = y >= b.Bottom - e;
                        m.Result = new IntPtr(t ? (l ? 13 : r ? 14 : 12) : o ? (l ? 16 : r ? 17 : 15) : l ? 10 : r ? 11 : 1); return;
                    }
                    case 0x86: m.LParam = new IntPtr(-1); DefWndProc(ref m); return;     // no frame to repaint
                    case 0x231: sizing = true; break;
                    case 0x232: sizing = false; base.WndProc(ref m); AskSize(); return;
                    case 0x05: base.WndProc(ref m); if (wp != 1) { if (!settle.Enabled) settle.Start(); Invalidate(); } return;
                    case 0x112: if ((wp & 0xFFF0) == 0xF120 && minBySource) { Send(Msg.WinRestore, null); return; } break;
                }
            switch (msg)
            {
                case 0x21: if (Popup) { m.Result = new IntPtr(3); return; } break;
                case 0x200: { if (waiting || framePress != 0 && buttons == 0 && Capture) { if (framePress == 0) return; } Point p = Spot(); if (buttons > 0 && !Popup && eng.Hands != null) { Native.POINT o; Native.GetCursorPos(out o); if (!Rectangle.Inflate(Bounds, 3, 3).Contains(o.X, o.Y)) eng.Hands.LeftPortal(this); } SendMove(p.X, p.Y); if (Screen_ && (armed || sprite != IntPtr.Zero && !putDown)) Carry(p); return; }
                case 0x201: LeftDown(false); return;
                case 0x203: LeftDown(true); return;
                case 0x202: if (carrying == 2 || carrying == 1 && unchecked(Environment.TickCount - carriedAt) < 300) return; carrying = 0; if (waiting) waitingUp = true; else Release(); return;
                case 0x204: case 0x206: if (!Popup) Activate(); Btn(8, 0, true); return;
                case 0x205: Btn(16, 0, false); return;
                case 0x207: case 0x209: Btn(32, 0, true); return;
                case 0x208: Btn(64, 0, false); return;
                case 0x20B: case 0x20D: Btn(128, hi, true); m.Result = new IntPtr(1); return;
                case 0x20C: Btn(256, hi, false); m.Result = new IntPtr(1); return;
                case 0x20A: case 0x20E:
                    if (!Popup) Mods_(true);
                    Send(Msg.WinWheel, delegate(BinaryWriter w) { w.Write((int)(short)hi); w.Write(msg == 0x20E); });
                    // Scrolled while something else is in front: this window won't hear Ctrl come up.
                    if (!Popup && Native.GetForegroundWindow() != Hwnd) foreach (int k in new List<int>(modsThere)) Mod(k, true);
                    return;
                case 0x100: case 0x101: case 0x104: case 0x105:
                {
                    uint sc = (uint)(lp >> 16) & 0xFF; bool ext = (lp >> 24 & 1) != 0, up = (msg & 1) != 0; uint vk = (uint)wp;
                    if (vk == 0x5B || vk == 0x5C) { winKey = !up; base.WndProc(ref m); return; }        // Win shortcuts belong to the PC in front of you
                    if (winKey && !up) { base.WndProc(ref m); return; }
                    if (vk == 0x10) vk = sc == 0x36 ? 0xA1u : 0xA0u; else if (vk == 0x11) vk = ext ? 0xA3u : 0xA2u; else if (vk == 0x12) vk = ext ? 0xA5u : 0xA4u;
                    if (vk == 0xE7) { typed = !up; return; }
                    if (vk == 0x73 && msg == 0x104 && !Popup && !Screen_) { Leave(); return; }       // Alt+F4
                    if (Array.IndexOf(modKeys, (int)vk) < 0 && !up) Mods_(false);
                    typed = false; Key(vk, sc, ext, up);
                    return;
                }
                case 0x102: if (typed) Key(0xE7, (uint)wp & 0xFFFF, false, false); return;
                case 0x106: return;
                case 0x14: m.Result = new IntPtr(1); return;
                case 0x20: if ((lp & 0xFFFF) == 1) { Native.SetCursor(Native.LoadCursor(IntPtr.Zero, new IntPtr(PortalHost.CursorId))); m.Result = new IntPtr(1); return; } break;
            }
            base.WndProc(ref m);
        }
    }

    // Gives each window its own taskbar button instead of piling them all under DeskFlip.
    static class Shell
    {
        [StructLayout(LayoutKind.Sequential, Pack = 4)] struct PKEY { public Guid Id; public int Pid; }
        [StructLayout(LayoutKind.Explicit, Size = 24)] struct PROPVARIANT { [FieldOffset(0)] public short vt; [FieldOffset(8)] public IntPtr p; }
        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPropertyStore { void GetCount(out uint n); void GetAt(uint i, out PKEY k); void GetValue(ref PKEY k, out PROPVARIANT v); void SetValue(ref PKEY k, ref PROPVARIANT v); void Commit(); }
        [DllImport("shell32.dll")] static extern int SHGetPropertyStoreForWindow(IntPtr h, ref Guid iid, out IPropertyStore s);

        public static string AppId(IntPtr h)
        {
            IPropertyStore s = null; PROPVARIANT v = new PROPVARIANT();
            try { Guid g = typeof(IPropertyStore).GUID; if (SHGetPropertyStoreForWindow(h, ref g, out s) != 0) return ""; PKEY k = new PKEY(); k.Id = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"); k.Pid = 5; s.GetValue(ref k, out v); return v.vt == 31 && v.p != IntPtr.Zero ? Marshal.PtrToStringUni(v.p) : ""; }
            catch { return ""; } finally { if (v.vt == 31 && v.p != IntPtr.Zero) Marshal.FreeCoTaskMem(v.p); if (s != null) try { Marshal.ReleaseComObject(s); } catch { } }
        }
        public static void SetAppId(IntPtr h, string id)
        {
            try
            {
                Guid g = typeof(IPropertyStore).GUID; IPropertyStore s;
                if (SHGetPropertyStoreForWindow(h, ref g, out s) != 0) return;
                PKEY k = new PKEY(); k.Id = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"); k.Pid = 5;
                PROPVARIANT v = new PROPVARIANT(); v.vt = 31; v.p = Marshal.StringToCoTaskMemUni(id.Replace(' ', '_'));
                s.SetValue(ref k, ref v); s.Commit(); Marshal.FreeCoTaskMem(v.p);
            }
            catch { }
        }
    }
}
