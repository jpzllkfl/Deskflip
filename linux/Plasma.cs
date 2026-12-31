// KDE Plasma on Wayland. KWin, its window manager, runs small scripts for its windows, and hands pictures of single windows to programs whose
// menu entry says they may ask. The pictures are right even when another window lies on top.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace DeskFlip
{
    // Everything KWin tells us, kept up to date by one script that stays running.
    static class Plasma
    {
        public class W { public string Id = "", Title = "", Kind = "", Parent = ""; public int Pid; public bool Min; public Rectangle Frame, Client; public long N; }
        static readonly Dictionary<string, W> all = new Dictionary<string, W>(); static readonly Dictionary<string, long> number = new Dictionary<string, long>(); static readonly List<string> front = new List<string>(); static readonly object gate = new object(); static bool began; static volatile string active = ""; static long next; static readonly ManualResetEvent heard = new ManualResetEvent(false); static int done;
        public static bool Here { get { return (Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") ?? "").Contains("KDE") && Kernel.Wayland; } }
        public static string Active { get { return active; } }
        const string Script = @"
var D='org.deskflip.Plasma';function say(m,a){callDBus(D,'/',D,m,String(a));}
var lx=-9999,ly=-9999;function at(){var p=workspace.cursorPos,x=Math.round(p.x),y=Math.round(p.y),near=false,s=workspace.screens;for(var i=0;i<s.length;i++){var g=s[i].geometry;if(x<g.x||y<g.y||x>=g.x+g.width||y>=g.y+g.height)continue;near=x-g.x<4||y-g.y<4||g.x+g.width-x<5||g.y+g.height-y<5;}if(!near&&Math.abs(x-lx)+Math.abs(y-ly)<16)return;if(x==lx&&y==ly)return;lx=x;ly=y;say('At',x+','+y);}
function kind(w){if(!w||w.deleted)return '';if(w.popupWindow||w.popupMenu||w.dropdownMenu||w.comboBox)return 'p';if(w.tooltip||w.notification||w.dock||w.desktopWindow||w.splash||w.onScreenDisplay||w.inputMethod)return '';if(w.transient&&w.transientFor)return 'd';if(w.skipTaskbar)return '';return w.normalWindow||w.dialog?'n':'';}
function r(g){return [Math.round(g.x),Math.round(g.y),Math.round(g.width),Math.round(g.height)];}
function tell(w){var k=kind(w);if(!k)return;say('Win',JSON.stringify([String(w.internalId),k,w.transientFor?String(w.transientFor.internalId):'',w.pid,w.minimized?1:0].concat(r(w.frameGeometry),r(w.clientGeometry),[String(w.caption)])));}
function meet(w){if(!w)return;tell(w);var f=function(){tell(w);};w.frameGeometryChanged.connect(f);w.captionChanged.connect(f);w.minimizedChanged.connect(f);if(w.clientGeometryChanged)w.clientGeometryChanged.connect(f);}
workspace.windowAdded.connect(meet);workspace.windowRemoved.connect(function(w){if(w)say('Gone',w.internalId);});workspace.windowActivated.connect(function(w){say('Now',w?w.internalId:'');});
workspace.cursorPosChanged.connect(at);var l=workspace.windowList();for(var i=0;i<l.length;i++)meet(l[i]);say('Now',workspace.activeWindow?workspace.activeWindow.internalId:'');say('All','');at();";

        public static void Begin() { lock (gate) { if (began) return; began = true; } Thread t = new Thread(Listen); t.IsBackground = true; t.Name = "plasma"; t.Start(); }
        public static bool Ready(int ms) { Begin(); return heard.WaitOne(ms); }
        static void Listen()
        {
            for (int tries = 0; ; tries++)
            {
                try
                {
                    using (Bus b = new Bus())
                    {
                        if (!b.Own("org.deskflip.Plasma")) throw new IOException("another copy is listening already"); lock (gate) all.Clear();
                        ThreadPool.QueueUserWorkItem(delegate { try { Run("deskflip-listen", Script, true); } catch (Exception e) { Log.Write("Plasma: " + e.Message); } });
                        while (true)
                        {
                            string what, s = b.Next(out what); try
                            {
                                if (what == "At") { string[] p = s.Split(','); int x, y; if (p.Length == 2 && int.TryParse(p[0], out x) && int.TryParse(p[1], out y)) Pointer.Told(new Point(x, y)); }
                                else if (what == "Win") Learn(s); else if (what == "Gone") lock (gate) { all.Remove(s); front.Remove(s); }
                                else if (what == "Now") { active = s; lock (gate) { front.Remove(s); if (s != "") front.Insert(0, s); } } else if (what == "All") { heard.Set(); Log.Write("Plasma tells what's open"); } else if (what == "Done") { int n; if (int.TryParse(s, out n)) lock (gate) { done = Math.Max(done, n); Monitor.PulseAll(gate); } }
                            }
                            catch (FormatException) { }
                        }
                    }
                }
                catch (Exception e) { heard.Reset(); Pointer.Lost(); if (tries < 3) Log.Write("Plasma: " + e.Message); Thread.Sleep(tries < 5 ? 3000 : 30000); }
            }
        }
        static void Learn(string s)
        {
            List<object> o = new List<object>(); foreach (object x in (System.Collections.IEnumerable)Json.Parse(s)) o.Add(x); if (o.Count < 14) return; Func<int, int> n = delegate(int i) { return (int)Convert.ToDouble(o[i], System.Globalization.CultureInfo.InvariantCulture); };
            W w = new W(); w.Id = (string)o[0]; w.Kind = (string)o[1]; w.Parent = (string)o[2]; w.Pid = n(3); w.Min = n(4) != 0; w.Frame = new Rectangle(n(5), n(6), n(7), n(8)); w.Client = new Rectangle(n(9), n(10), n(11), n(12)); w.Title = (string)o[13];
            lock (gate) { long k; if (!number.TryGetValue(w.Id, out k)) number[w.Id] = k = ++next; w.N = k; all[w.Id] = w; }
        }
        public static W Of(long n) { lock (gate) foreach (W w in all.Values) if (w.N == n) return w; return null; }
        public static List<W> List() { lock (gate) { List<W> l = new List<W>(all.Values); l.Sort(delegate(W a, W b) { int x = front.IndexOf(a.Id), y = front.IndexOf(b.Id); return (x < 0 ? 9999 : x).CompareTo(y < 0 ? 9999 : y); }); return l; } }
        // Menus of menus too.
        public static List<long> Children(W w)
        {
            List<long> l = new List<long>(); lock (gate) { HashSet<string> up = new HashSet<string> { w.Id }; bool more = true; while (more) { more = false; foreach (W c in all.Values) if (c.Kind != "n" && !c.Min && up.Contains(c.Parent) && up.Add(c.Id)) { l.Add(c.N); more = true; } } if (w.Id == active || up.Contains(active)) foreach (W c in all.Values) if (c.Kind == "p" && c.Parent == "" && c.Pid == w.Pid && !l.Contains(c.N)) l.Add(c.N); } return l;
        }

        // ---- telling KWin to do something: a script that runs once

        static Bus caller; static readonly object calling = new object(); static int job;
        static byte[] Call(string path, string face, string what, string sig, byte[] body, int fd) { lock (calling) { for (int go = 0; ; go++) try { if (caller == null) caller = new Bus(); return caller.Ask("org.kde.KWin", path, face, what, sig, body, fd); } catch (IOException) { if (caller != null) caller.Dispose(); caller = null; if (go > 0 || fd >= 0) throw; } } }
        static void Run(string name, string code, bool stays)
        {
            string f = Path.Combine(Config.Dir, name + ".js"); lock (calling)
            {
                File.WriteAllText(f, code); Call("/Scripting", "org.kde.kwin.Scripting", "unloadScript", "s", Bus.Words(name), -1); byte[] r = Call("/Scripting", "org.kde.kwin.Scripting", "loadScript", "ss", Bus.Words(f, name), -1); int n = r.Length >= 4 ? BitConverter.ToInt32(r, 0) : -1; if (n < 0) throw new IOException("KWin didn't take a script");
                Call("/Scripting/Script" + n, "org.kde.kwin.Script", "run", "", new byte[0], -1); if (!stays) Call("/Scripting", "org.kde.kwin.Scripting", "unloadScript", "s", Bus.Words(name), -1);
            }
        }
        // Does something to one window and waits until it's done, or a quarter of a second at most.
        public static void Do(W w, string code)
        {
            if (w == null) return; int n = Interlocked.Increment(ref job); try { Run("deskflip-do", "var l=workspace.windowList();for(var i=0;i<l.length;i++){var w=l[i];if(String(w.internalId)=='" + w.Id.Replace("'", "") + "'){" + code + "}}callDBus('org.deskflip.Plasma','/','org.deskflip.Plasma','Done','" + n + "');", false); } catch (Exception e) { Log.Write("Plasma: " + e.Message); return; }
            lock (gate) { int until = Environment.TickCount + 250; while (done < n && until - Environment.TickCount > 0) Monitor.Wait(gate, Math.Max(1, until - Environment.TickCount)); }
        }

        // ---- pictures

        [DllImport("libc", SetLastError = true)] static extern int pipe2(int[] f, int flags); [DllImport("libc")] static extern int fcntl(int f, int c, int v); static string refused = "";
        public static string Refused { get { return refused; } }
        // Without the frame a program has no title bar in its picture: the PC it's shown on puts its own round it.
        public static uint[] Shoot(string what, string sig, Action<Bus.Out> which, bool bare, out int w, out int h) { double z; return Shoot(what, sig, which, bare, out w, out h, out z); }
        public static uint[] Shoot(string what, string sig, Action<Bus.Out> which, bool bare, out int w, out int h, out double zoom)
        {
            zoom = 1; w = h = 0; int[] p = new int[2]; if (pipe2(p, 0x80000) != 0) return null; fcntl(p[1], 1031, 1 << 20); byte[] all = null; Exception bad = null; int rd = p[0];
            Thread t = new Thread(delegate() { try { MemoryStream m = new MemoryStream(1 << 20); byte[] b = new byte[1 << 20]; int n; while ((n = (int)Kernel.read(rd, b, (IntPtr)b.Length)) > 0) m.Write(b, 0, n); all = m.ToArray(); } catch (Exception e) { bad = e; } finally { Kernel.close(rd); } }); t.IsBackground = true; t.Start();
            Dictionary<string, object> r; try
            {
                Bus.Out o = new Bus.Out(); which(o); o.Options(new KeyValuePair<string, bool>("include-decoration", !bare), new KeyValuePair<string, bool>("include-shadow", false), new KeyValuePair<string, bool>("include-cursor", false), new KeyValuePair<string, bool>("native-resolution", true)); o.U(0);
                r = Bus.Map(Call("/org/kde/KWin/ScreenShot2", "org.kde.KWin.ScreenShot2", what, sig + "a{sv}h", o.M.ToArray(), p[1])); refused = "";
            }
            catch (IOException e) { t.Join(500); if (refused != e.Message) { refused = e.Message; Log.Write("KWin gives no picture: " + e.Message); } return null; }
            if (!t.Join(3000) || all == null || bad != null) return null; w = Convert.ToInt32(Bus.Get(r, "width")); h = Convert.ToInt32(Bus.Get(r, "height")); int row = Convert.ToInt32(Bus.Get(r, "stride")), fmt = Convert.ToInt32(Bus.Get(r, "format")); if (w < 1 || h < 1 || row < w * 4 || (long)row * h > all.Length) return null;
            object sc = Bus.Get(r, "scale"); if (sc != null) zoom = Convert.ToDouble(sc); if (!(zoom >= .5 && zoom <= 8)) zoom = 1; uint[] pic = new uint[w * h]; for (int y = 0; y < h; y++) Buffer.BlockCopy(all, y * row, pic, y * w * 4, w * 4); if (fmt >= 16 && fmt <= 18) for (int i = 0; i < pic.Length; i++) { uint v = pic[i]; pic[i] = v & 0xFF00FF00 | (v & 0xFF) << 16 | v >> 16 & 0xFF; } for (int i = 0; i < pic.Length; i++) pic[i] |= 0xFF000000; return pic;
        }

        // ---- being allowed to ask
        // KWin goes by the program file, and looks for a menu entry that starts it. Mono runs many programs, so DeskFlip runs from a copy of its own.
        [DllImport("libc", SetLastError = true)] static extern int execv(string p, string[] a); [DllImport("libc")] static extern int chmod(string p, int m); [DllImport("libc")] static extern int readlink(string p, byte[] b, IntPtr n);
        static string Real(string p) { byte[] b = new byte[4096]; int n = readlink(p, b, (IntPtr)b.Length); return n > 0 ? Encoding.UTF8.GetString(b, 0, n) : p; }
        public static void Introduce(string[] args)
        {
            if (!Here) return; try
            {
                string me = Real("/proc/self/exe"), app = System.Reflection.Assembly.GetExecutingAssembly().Location, home = Environment.GetEnvironmentVariable("HOME"), dir = Path.Combine(home, ".local/share/deskflip"), mine = Path.Combine(dir, "deskflip-mono"); if (me.EndsWith(" (deleted)")) me = me.Substring(0, me.Length - 10);
                string menu = Path.Combine(Environment.GetEnvironmentVariable("XDG_DATA_HOME") ?? Path.Combine(home, ".local/share"), "applications/deskflip.desktop"), entry = "[Desktop Entry]\nType=Application\nName=DeskFlip\nComment=Show a window from another PC here\nExec=" + mine + " " + app + " windows\nIcon=preferences-desktop-display\nCategories=Utility;\nTerminal=false\nX-KDE-DBUS-Restricted-Interfaces=org.kde.KWin.ScreenShot2\nActions=settings;\n\n[Desktop Action settings]\nName=Settings\nExec=" + mine + " " + app + " settings\n";
                bool fresh = !File.Exists(menu) || File.ReadAllText(menu) != entry; if (fresh) { Directory.CreateDirectory(Path.GetDirectoryName(menu)); File.WriteAllText(menu, entry); }
                if (me == mine) { if (fresh) Sh.Try("kbuildsycoca6", "--noincremental"); return; }
                Directory.CreateDirectory(dir); if (File.Exists(me) && (!File.Exists(mine) || new FileInfo(mine).Length != new FileInfo(me).Length || File.GetLastWriteTimeUtc(mine) < File.GetLastWriteTimeUtc(me))) { File.Copy(me, mine + ".new", true); chmod(mine + ".new", 493); File.Delete(mine); File.Move(mine + ".new", mine); fresh = true; }
                if (fresh) Sh.Try("kbuildsycoca6", "--noincremental"); if (!File.Exists(mine) || Environment.GetEnvironmentVariable("DESKFLIP_AGAIN") == "1") return; Environment.SetEnvironmentVariable("DESKFLIP_AGAIN", "1");
                List<string> a = new List<string> { mine, app }; a.AddRange(args); a.Add(null); setenv("DESKFLIP_AGAIN", "1", 1); execv(mine, a.ToArray()); Log.Write("Couldn't start as DeskFlip itself: " + Marshal.GetLastWin32Error());
            }
            catch (Exception e) { Log.Write("Menu entry: " + e.Message); }
        }
        [DllImport("libc")] static extern int setenv(string k, string v, int over);
    }

    class PlasmaShots : IScreens, IScreensPlus
    {
        readonly LinuxMonitors mons = new LinuxMonitors(); public PlasmaShots() { Plasma.Ready(5000); }
        public string Cant { get { if (!Plasma.Ready(3000)) return "KDE isn't answering. Restart DeskFlip there."; int w, h; if (Plasma.Refused != "" && Shoot(-1, out w, out h) == null) return "KDE won't let it take pictures: " + Plasma.Refused; return ""; } }
        public List<Win> Windows() { List<Win> l = new List<Win>(); foreach (Plasma.W w in Plasma.List()) { if (w.Kind != "n" || w.Title == "" || w.Frame.Width < 40 || w.Frame.Height < 30) continue; Win q = new Win(); q.Id = w.N; q.Title = w.Title; q.At = w.Frame; q.Min = w.Min; l.Add(q); if (l.Count >= 150) break; } return l; }
        public Rectangle Where(long id) { return Where(id, false); }
        public Rectangle Where(long id, bool bare) { if (id < 0) { List<Mon> m = mons.List(); return -id <= m.Count ? m[(int)-id - 1].Bounds : Rectangle.Empty; } Plasma.W w = Plasma.Of(id); return w == null ? Rectangle.Empty : bare ? w.Client : w.Frame; }
        public uint[] Shoot(long id, out int w, out int h) { return Shoot(id, false, out w, out h); }
        public uint[] Shoot(long id, bool bare, out int w, out int h)
        {
            w = h = 0; if (id > 0) { Plasma.W q = Plasma.Of(id); if (q == null || q.Min) return null; double z; uint[] pic = Plasma.Shoot("CaptureWindow", "s", delegate(Bus.Out o) { o.S(q.Id); }, bare, out w, out h, out z); if (pic != null) lock (zoom) zoom[id] = z; return pic; }
            Rectangle r = Where(id); if (r.IsEmpty) return null; double k; uint[] all = Plasma.Shoot("CaptureArea", "iiuu", delegate(Bus.Out o) { o.U((uint)r.X); o.U((uint)r.Y); o.U((uint)r.Width); o.U((uint)r.Height); }, false, out w, out h, out k); if (all != null) lock (zoom) zoom[id] = w / (double)r.Width; return all;
        }
        public void Raise(long id) { Plasma.W w = Plasma.Of(id); if (w == null || w.Id == Plasma.Active && !w.Min) return; Plasma.Do(w, "w.minimized=false;workspace.activeWindow=w;"); }
        public void Size(long id, int w, int h) { Size(id, w, h, false); }
        public void Size(long id, int w, int h, bool bare) { Plasma.Do(Plasma.Of(id), "try{w.setMaximize(false,false);}catch(e){}var f=w.frameGeometry,c=w.clientGeometry;w.frameGeometry={x:f.x,y:f.y,width:" + w + (bare ? "+f.width-c.width" : "") + ",height:" + h + (bare ? "+f.height-c.height" : "") + "};"); }
        public void Close(long id) { Plasma.Do(Plasma.Of(id), "w.closeWindow();"); }
        public bool Bar(long id, int x, int y) { Plasma.W w = Plasma.Of(id); return w != null && y < w.Client.Y - w.Frame.Y && x < w.Frame.Width - 130; }
        readonly Dictionary<long, double> zoom = new Dictionary<long, double>(); public double Zoom(long id) { double z; lock (zoom) return zoom.TryGetValue(id, out z) ? z : 1; }
        public List<long> Children(long id) { Plasma.W w = Plasma.Of(id); return w == null ? new List<long>() : Plasma.Children(w); }
    }
}
