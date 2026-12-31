// Click a browser window, then a link: the link opens in that window, whichever PC each of them is on. Nothing to set up.
// Windows' accessibility interface says what's under the pointer, as it does for a screen reader. It's asked only right after a browser
// window was clicked, and only about the spot being clicked. Without that click before it, a link does what it always did.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace DeskFlip
{
    class Links
    {
        class Place { public string Pc; public long Win; public int At; }
        const int Keep = 60000;      // a minute after you last used that window, a link is just a link again
        readonly Engine eng; readonly object gate = new object(); Place now, before; IntPtr via; bool said;
        public Links(Engine e) { eng = e; }

        static readonly HashSet<string> browsers = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "arc", "zen", "chromium", "librewolf", "waterfox", "floorp" };
        public static bool Browser(IntPtr h) { try { return h != IntPtr.Zero && browsers.Contains(Path.GetFileNameWithoutExtension(Apps.ExeOf(h) ?? "")); } catch { return false; } }
        static bool Fresh(Place p) { return p != null && unchecked((uint)(Environment.TickCount - p.At)) < Keep; }

        // ---- which browser window was clicked last, on any PC

        void Used(string pc, long win)
        {
            lock (gate) { if (now != null && now.Pc == pc && now.Win == win) now.At = Environment.TickCount; else { before = Fresh(now) ? now : null; now = new Place(); now.Pc = pc; now.Win = win; now.At = Environment.TickCount; } via = IntPtr.Zero; }
            Wake();
        }
        // A click here that wasn't on a link. Other PCs' windows are left to those PCs.
        public void Pressed(IntPtr root)
        {
            uint pid; if (root == IntPtr.Zero) return; Native.GetWindowThreadProcessId(root, out pid); if (pid == (uint)System.Diagnostics.Process.GetCurrentProcess().Id) return;
            bool b = Browser(root), tell; if (b) Used(eng.Cfg.Name, (long)root);
            // Into the window with the link, perhaps to scroll. A second window, and you've moved on.
            lock (gate) { if (!b) { if (via == IntPtr.Zero) via = root; else if (via != root) now = before = null; } tell = b || said; said = b; }
            if (tell) foreach (Peer p in eng.Net.All()) if (eng.Trust.Can(p, May.Control)) { Packet k = new Packet(Msg.WebUsed); k.W.Write(b ? (long)root : 0L); p.Send(k); }
        }
        public void Heard(Peer p, long win) { if (win != 0) Used(p.Name, win); else lock (gate) now = before = null; }
        Place Target(IntPtr root)
        {
            lock (gate)
            {
                Place t = now != null && now.Win == (long)root && Theme.Same(now.Pc, eng.Cfg.Name) ? before : now;
                return !Fresh(t) || via != IntPtr.Zero && via != root ? null : t;
            }
        }

        // Asking costs the program something, so only where the answer can change anything: your usual browser already opens links in the
        // window you used last. A window from another PC is that PC's to ask about.
        bool Worth(IntPtr root)
        {
            if (!eng.Cfg.Links || root == IntPtr.Zero) return false; Place t = Target(root); if (t == null) return false; uint pid; Native.GetWindowThreadProcessId(root, out pid); if (pid == me) return false;
            if (!Theme.Same(t.Pc, eng.Cfg.Name)) return true; string d = Usual(); return d == "" || !Theme.Same(d, Path.GetFileNameWithoutExtension(Apps.ExeOf(new IntPtr(t.Win)) ?? ""));
        }
        static readonly uint me = (uint)System.Diagnostics.Process.GetCurrentProcess().Id; static string usual; static int usualAt;
        static string Usual()
        {
            if (usual != null && unchecked(Environment.TickCount - usualAt) < 60000) return usual; usualAt = Environment.TickCount; string s = "";
            try
            {
                string id = Microsoft.Win32.Registry.GetValue("HKEY_CURRENT_USER\\Software\\Microsoft\\Windows\\Shell\\Associations\\UrlAssociations\\https\\UserChoice", "ProgId", null) as string, c = id == null ? null : Microsoft.Win32.Registry.GetValue("HKEY_CLASSES_ROOT\\" + id + "\\shell\\open\\command", "", null) as string;
                if (c != null) { c = c.Trim(); c = c.StartsWith("\"") ? c.Substring(1, Math.Max(0, c.IndexOf('"', 1) - 1)) : c.Split(' ')[0]; s = Path.GetFileNameWithoutExtension(c); }
            }
            catch { } return usual = s;
        }

        // Chats, reactions and buttons show the same hand as links do. What's under the hand is looked up while it's hovering, so that a click
        // on anything that isn't a link goes straight through.
        class Spot { public IntPtr Root; public double L, T, R, B; public bool Link, Sure; public int At; }
        volatile Spot last; int awake;
        Spot Seen(IntPtr root, int x, int y) { Spot s = last; return s != null && s.Root == root && unchecked(Environment.TickCount - s.At) < (s.Sure ? 1500 : 500) && x >= s.L && x < s.R && y >= s.T && y < s.B ? s : null; }
        void Wake()
        {
            if (!eng.Cfg.Links || Interlocked.Exchange(ref awake, 1) == 1) return;
            Thread t = new Thread(delegate()
            {
                try
                {
                    while (true)
                    {
                        lock (gate) if (!Fresh(now)) return; Thread.Sleep(50); if (WindowStream.CursorId() != Hand_) continue;
                        Native.POINT n; Native.GetCursorPos(out n); IntPtr root = Native.GetAncestor(Native.WindowFromPoint(n), 2); if (Seen(root, n.X, n.Y) != null || !Worth(root)) continue;
                        Point_ p; p.X = n.X; p.Y = n.Y; Spot s = new Spot(); s.Root = root; string u; s.Sure = Read(p, s, out u); s.Link = u != null; s.At = Environment.TickCount; last = s;
                    }
                }
                catch (Exception e) { Log.Write("Link: " + e.Message); } finally { awake = 0; }
            }); t.IsBackground = true; t.Name = "links"; t.Start();
        }

        // ---- a click, before Windows gets it. True if it was used up on a link.

        bool ate;
        public bool Press(uint f, IntPtr root, Point_ at, bool hand)
        {
            if (f == 4 && ate) { ate = false; return true; } if (f != 2) return false;
            ate = Holds(root, at) && (!hand || WindowStream.CursorId() == Hand_) && Take(root, at); if (!ate) ThreadPool.QueueUserWorkItem(delegate { Pressed(root); }); return ate;
        }
        const int Hand_ = 32649;
        // Whether a click has to wait at all. Not for what's known not to be a link.
        bool Holds(IntPtr root, Point_ at) { Spot s = Seen(root, at.X, at.Y); return (s == null || s.Link) && Worth(root); }
        bool Take(IntPtr root, Point_ at)
        {
            Place t = Target(root); if (t == null) return false; Peer p = null; bool here = Theme.Same(t.Pc, eng.Cfg.Name); if (!here && (p = eng.Net.Find(t.Pc)) == null) return false;
            Spot s = Seen(root, at.X, at.Y); string u = Look(at, s != null && s.Link ? 400 : 120); if (u == null) return false; lock (gate) t.At = Environment.TickCount; Log.Write("A link goes to the browser on " + t.Pc);
            if (here) ThreadPool.QueueUserWorkItem(delegate { if (!Show(t.Win, u)) eng.OpenHere(u); }); else { Packet k = new Packet(Msg.Link); k.W.Write(u); k.W.Write(t.Win); p.Send(k); } return true;
        }

        // The mouse is plugged in here. Its hook can't wait for an answer, so the click is held back, and given back if it wasn't a link.
        int phase; bool upCame;
        public bool HookDown(int x, int y)
        {
            Point_ at = new Point_(); at.X = x; at.Y = y; Native.POINT n; n.X = x; n.Y = y; IntPtr root = Native.GetAncestor(Native.WindowFromPoint(n), 2);
            lock (gate) if (phase == 1) return true;
            if (WindowStream.CursorId() != Hand_ || !Holds(root, at)) { ThreadPool.QueueUserWorkItem(delegate { Pressed(root); }); return false; }
            lock (gate) { phase = 1; upCame = false; }
            ThreadPool.QueueUserWorkItem(delegate
            {
                bool ok = false; try { ok = Take(root, at); } catch (Exception e) { Log.Write("Link: " + e.Message); }
                if (!ok) Injector.Button(2, 0); bool up; lock (gate) { up = upCame; phase = up ? 0 : ok ? 2 : 3; } if (ok) return; if (up) { Thread.Sleep(20); Injector.Button(4, 0); } Pressed(root);
            });
            return true;
        }
        public bool HookUp() { lock (gate) { if (phase == 0) return false; if (phase == 1) { upCame = true; return true; } if (phase == 3) ThreadPool.QueueUserWorkItem(delegate { Injector.Button(4, 0); }); phase = 0; return true; } }

        // ---- opening it in that window

        // Browsers put a new tab in whichever of their windows was used last, so that one comes forward first.
        public bool Show(long win, string u)
        {
            u = Engine.Web(u); IntPtr h = new IntPtr(win); if (u == null || h == IntPtr.Zero || !Native.IsWindow(h) || !Browser(h)) return false; string exe = Apps.ExeOf(h); WindowShare.Raise(h, true); Thread.Sleep(200);
            return eng.Hands != null && eng.Hands.Browse(exe, u);
        }

        // Web-based programs draw their own X and call it part of the page. It's the button in the very corner, whatever its name in whatever language.
        public static bool IsClose(System.Drawing.Point p, System.Drawing.Rectangle win)
        {
            foreach (System.Drawing.Rectangle m in WindowShare.Screens) if (win.Contains(m) && !m.IsEmpty && win.Width <= m.Width + 2 && win.Height <= m.Height + 2) return false;      // filling the screen, it has none
            bool yes = false; ManualResetEvent done = new ManualResetEvent(false); int start = Environment.TickCount; Point_ at; at.X = p.X; at.Y = p.Y;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    IAutomation a = (IAutomation)new Automation(); IWalker w; if (a.RawViewWalker(out w) < 0) return;
                    while (unchecked(Environment.TickCount - start) < 250)
                    {
                        IElement e; if (a.ElementFromPoint(at, out e) >= 0) for (int i = 0; i < 5 && e != null; i++)
                        {
                            object t, r; int kind = e.Get(30003, out t) >= 0 && t is int ? (int)t : 0; double[] b;
                            if (kind == 50000) { if (e.Get(30001, out r) >= 0 && (b = r as double[]) != null && b.Length == 4) yes = b[0] + b[2] >= win.Right - 14 && b[1] <= win.Top + 14 && b[2] <= 90 && b[3] <= 70; return; }
                            IElement up; if (w.Parent(e, out up) < 0) break; e = up;
                        }
                        Thread.Sleep(50);
                    }
                }
                catch (Exception x) { Log.Write("Close button: " + x.Message); } finally { done.Set(); }
            });
            return done.WaitOne(350) && yes;
        }

        // ---- the address of the link at a spot, or null

        [StructLayout(LayoutKind.Sequential)] public struct Point_ { public int X, Y; }
        [ComImport, Guid("FF48DBA4-60EF-4201-AA87-54103EEF594E")] class Automation { }
        [ComImport, Guid("30CBE57D-D9D0-452A-AB13-7AC5AC4825EE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAutomation { void a(); void b(); void c(); [PreserveSig] int ElementFromHandle(IntPtr h, out IElement e); [PreserveSig] int ElementFromPoint(Point_ p, out IElement e); void d(); void e(); void f(); void g(); void h(); void i(); void j(); void k(); [PreserveSig] int RawViewWalker(out IWalker w); }
        [ComImport, Guid("D22108AA-8AC5-49A5-837B-37BBB3D7591E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IElement { void a(); void b(); void c(); void d(); void e(); void f(); void g(); [PreserveSig] int Get(int id, [MarshalAs(UnmanagedType.Struct)] out object v); }
        [ComImport, Guid("4042C624-389C-4AFC-A630-9DF854A541FC"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IWalker { [PreserveSig] int Parent(IElement e, out IElement p); }

        static string Text(IElement e, int id) { object v; return e.Get(id, out v) >= 0 ? v as string ?? "" : ""; }
        static string Site(string u) { Uri x; if (!Uri.TryCreate(u, UriKind.Absolute, out x)) return ""; string h = x.Host.ToLowerInvariant(); if (x.HostNameType != UriHostNameType.Dns) return h; string[] p = h.Split('.'); return p.Length < 3 ? h : p[p.Length - 2] + "." + p[p.Length - 1]; }
        // A link to the same site is for finding your way round it, and stays where it is.
        public static bool Leaves(string link, string page) { return page == "" || Site(link) != Site(page); }
        // False if the answer is too thin to go by: being asked at all is what makes some programs start answering.
        static bool Read(Point_ at, Spot s, out string link)
        {
            link = null; s.L = at.X - 3; s.R = at.X + 4; s.T = at.Y - 3; s.B = at.Y + 4; IAutomation a = (IAutomation)new Automation(); IWalker w; IElement e; if (a.RawViewWalker(out w) < 0 || a.ElementFromPoint(at, out e) < 0 || e == null) return false;
            string u = null, page = ""; int leaf = 0;
            for (int i = 0; i < 60 && e != null; i++)
            {
                object t; int kind = e.Get(30003, out t) >= 0 && t is int ? (int)t : 0; if (kind == 50005 && u == null) u = Engine.Web(Text(e, 30045)); if (kind == 50030) { string d = Text(e, 30045); if (d != "") page = d; }
                if (i == 0) { leaf = kind; double[] b; if (kind != 50030 && kind != 50033 && kind != 50032 && e.Get(30001, out t) >= 0 && (b = t as double[]) != null && b.Length == 4 && b[2] > 0 && b[3] > 0) { s.L = b[0]; s.T = b[1]; s.R = b[0] + b[2]; s.B = b[1] + b[3]; } }
                IElement up; if (w.Parent(e, out up) < 0) break; e = up;
            }
            if (u != null) { if (Leaves(u, page)) link = u; return true; } return leaf != 0 && leaf != 50030 && leaf != 50033 && leaf != 50032;
        }
        static string Look(Point_ at, int wait)
        {
            string found = null; ManualResetEvent done = new ManualResetEvent(false); int start = Environment.TickCount;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { string u; Spot s = new Spot(); while (!Read(at, s, out u) && unchecked(Environment.TickCount - start) < wait) Thread.Sleep(20); found = u; }
                catch (Exception x) { Log.Write("Link: " + x.Message); }
                finally { done.Set(); }
            });
            return done.WaitOne(wait) ? found : null;
        }
    }
}
