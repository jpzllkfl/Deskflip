// What's particular to Linux: X11 for keys and mouse, xrandr and ddcutil for monitors, xclip for the clipboard.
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
    // Monitors from xrandr, their inputs through ddcutil.
    class LinuxMonitors : IMonitorControl
    {
        readonly Dictionary<string, string> edid = new Dictionary<string, string>(); readonly object gate = new object(); List<Mon> last = new List<Mon>(); DateTime at;
        public List<Mon> List()
        {
            lock (gate)
            {
                if ((DateTime.UtcNow - at).TotalSeconds < 2) return new List<Mon>(last); List<Mon> l = new List<Mon>(); string fix = Environment.GetEnvironmentVariable("DESKFLIP_MONITORS");      // "SERIAL:0,0,1920,1080;..." where xrandr can't say
                if (!string.IsNullOrEmpty(fix)) { foreach (string s in fix.Split(';')) { string[] p = s.Split(':'), r = p[1].Split(','); Mon m = new Mon(); m.Serial = p[0]; m.Bounds = new Rectangle(int.Parse(r[0]), int.Parse(r[1]), int.Parse(r[2]), int.Parse(r[3])); l.Add(m); } }
                else l = (Kernel.Wayland ? Wayland(edid) : null) ?? Parse(Sh.Try("xrandr", "--verbose") ?? "", edid);
                l.Sort(delegate(Mon a, Mon b) { int c = a.Bounds.Left.CompareTo(b.Bounds.Left); return c != 0 ? c : a.Bounds.Top.CompareTo(b.Bounds.Top); }); last = l; at = DateTime.UtcNow; return new List<Mon>(l);
            }
        }
        // Each Wayland desktop lists its monitors its own way. The serial number is the kernel's to tell, for all of them.
        static string S(object o, params object[] path) { foreach (object p in path) { Dictionary<string, object> d = o as Dictionary<string, object>; if (d == null || !d.TryGetValue((string)p, out o)) return ""; } return o == null ? "" : Convert.ToString(o, System.Globalization.CultureInfo.InvariantCulture); }
        static double N(object o, params object[] path) { double v; return double.TryParse(S(o, path), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) ? v : 0; }
        static List<object> L(string json, string key) { try { object o = json == null ? null : Json.Parse(json); if (key != null) { Dictionary<string, object> d = o as Dictionary<string, object>; if (d == null || !d.TryGetValue(key, out o)) return null; } System.Collections.IEnumerable e = o as System.Collections.IEnumerable; if (e == null || o is string) return null; List<object> l = new List<object>(); foreach (object x in e) l.Add(x); return l; } catch { return null; } }
        public static List<Mon> Wayland(Dictionary<string, string> edid)
        {
            List<Mon> l = new List<Mon>(); List<object> a; int q;
            if ((a = L(Sh.Has("kscreen-doctor") ? Sh.Try("kscreen-doctor", "-j") : null, "outputs")) != null) foreach (object o in a) { if (S(o, "enabled") != "True" || S(o, "connected") != "True") continue; double k = Math.Max(.1, N(o, "scale")); int w = (int)Math.Round(N(o, "size", "width") / k), h = (int)Math.Round(N(o, "size", "height") / k); q = (int)N(o, "rotation"); if ((q == 2 || q == 8) && w > h) { int t = w; w = h; h = t; } Add(l, S(o, "name"), (int)N(o, "pos", "x"), (int)N(o, "pos", "y"), w, h, edid); }
            if (l.Count == 0 && (a = L(Sh.Has("hyprctl") ? Sh.Try("hyprctl", "monitors -j") : null, null)) != null) foreach (object o in a) { double k = Math.Max(.1, N(o, "scale")); int w = (int)Math.Round(N(o, "width") / k), h = (int)Math.Round(N(o, "height") / k); q = (int)N(o, "transform"); if (q % 2 == 1) { int t = w; w = h; h = t; } Add(l, S(o, "name"), (int)N(o, "x"), (int)N(o, "y"), w, h, edid); }
            if (l.Count == 0 && (a = L(Sh.Has("swaymsg") && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SWAYSOCK")) ? Sh.Try("swaymsg", "-r -t get_outputs") : null, null)) != null) foreach (object o in a) if (S(o, "active") == "True") Add(l, S(o, "name"), (int)N(o, "rect", "x"), (int)N(o, "rect", "y"), (int)N(o, "rect", "width"), (int)N(o, "rect", "height"), edid);
            // GNOME and the rest: what they tell older programs, which goes by the same names.
            if (l.Count == 0) foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(Sh.Try("xrandr", "--query") ?? "", @"(?m)^(\S+) connected (?:primary )?(\d+)x(\d+)\+(\d+)\+(\d+)")) Add(l, m.Groups[1].Value, int.Parse(m.Groups[4].Value), int.Parse(m.Groups[5].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value), edid);
            return l.Count == 0 ? null : l;
        }
        static void Add(List<Mon> l, string name, int x, int y, int w, int h, Dictionary<string, string> edid)
        {
            if (w < 1 || h < 1) return; Mon m = new Mon(); m.Bounds = new Rectangle(x, y, w, h);
            try { foreach (string d in Directory.GetDirectories("/sys/class/drm", "card*-" + name)) { byte[] b = File.ReadAllBytes(d + "/edid"); if (b.Length < 128) continue; Edid.ParseEdid(b, m); StringBuilder t = new StringBuilder(); for (int i = 0; i < 128; i++) t.Append(b[i].ToString("x2")); edid[m.Serial] = t.ToString(); break; } } catch (IOException) { } l.Add(m);
        }
        public static List<Mon> Parse(string text, Dictionary<string, string> edid)
        {
            List<Mon> l = new List<Mon>(); Mon m = null; StringBuilder hex = null;
            Action done = delegate { if (m == null || hex == null || hex.Length < 256) return; string h = hex.ToString(); byte[] b = new byte[h.Length / 2]; for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(h.Substring(i * 2, 2), 16); Edid.ParseEdid(b, m); edid[m.Serial] = h.Substring(0, 256); hex = null; };
            foreach (string line in text.Split('\n'))
            {
                if (line.Length > 0 && !char.IsWhiteSpace(line[0]))
                {
                    done(); m = null; hex = null; System.Text.RegularExpressions.Match x = System.Text.RegularExpressions.Regex.Match(line, @" connected (?:primary )?(\d+)x(\d+)\+(\d+)\+(\d+)"); if (!x.Success) continue;
                    m = new Mon(); m.Bounds = new Rectangle(int.Parse(x.Groups[3].Value), int.Parse(x.Groups[4].Value), int.Parse(x.Groups[1].Value), int.Parse(x.Groups[2].Value)); l.Add(m);
                }
                else if (m != null) { string t = line.Trim(); if (t == "EDID:") hex = new StringBuilder(); else if (hex != null) { if (System.Text.RegularExpressions.Regex.IsMatch(t, "^[0-9a-f]{32}$")) hex.Append(t); else done(); } }
            }
            done(); return l;
        }
        readonly Dictionary<string, object> lines = new Dictionary<string, object>(); object Line(Mon m) { lock (lines) { object o; if (!lines.TryGetValue(m.Serial, out o)) lines[m.Serial] = o = new object(); return o; } }      // one conversation at a time with each monitor
        string Which(Mon m) { string e; lock (gate) return edid.TryGetValue(m.Serial, out e) ? "--edid " + e : "--sn " + m.Serial; }
        public bool Get(Mon m, byte what, out int now, out int max)
        {
            now = max = 0; string o; lock (Line(m)) o = Sh.Try("ddcutil", Which(m) + " getvcp " + what.ToString("x2") + " --terse"); if (o == null) return false;
            foreach (string s in o.Split('\n')) { string[] p = s.Trim().Split(' '); if (p.Length < 4 || p[0] != "VCP") continue; if (p[2] == "SNC") { now = Convert.ToInt32(p[3].TrimStart('x'), 16); return true; } if (p[2] == "C" && p.Length > 4) return int.TryParse(p[3], out now) && int.TryParse(p[4], out max); if (p[2] == "CNC" && p.Length > 6) { now = Convert.ToInt32(p[6].TrimStart('x'), 16); return true; } } return false;
        }
        public bool Set(Mon m, byte what, int to) { lock (Line(m)) return Sh.Try("ddcutil", Which(m) + " setvcp " + what.ToString("x2") + " " + to + " --noverify") != null; }
        public int GetInput(Mon m) { int n, x; return Get(m, 0x60, out n, out x) ? n & 0xFF : -1; }
        public bool SetInput(Mon m, int code) { return Set(m, 0x60, code); }
        public string Capabilities(Mon m) { return ""; }
    }

    // Keys and mouse, through X's own test extension.
    class X11 : IDesktop
    {
        [DllImport("libX11.so.6")] static extern int XInitThreads(); [DllImport("libX11.so.6")] static extern IntPtr XOpenDisplay(string n); [DllImport("libX11.so.6")] static extern IntPtr XDefaultRootWindow(IntPtr d); [DllImport("libX11.so.6")] static extern int XFlush(IntPtr d); [DllImport("libX11.so.6")] static extern int XKeysymToKeycode(IntPtr d, UIntPtr s); [DllImport("libX11.so.6")] static extern int XkbGetIndicatorState(IntPtr d, uint dev, out uint s);
        [DllImport("libX11.so.6")] static extern int XQueryPointer(IntPtr d, IntPtr w, out IntPtr r, out IntPtr c, out int rx, out int ry, out int wx, out int wy, out uint mask);
        [DllImport("libXtst.so.6")] static extern int XTestFakeKeyEvent(IntPtr d, uint k, bool down, UIntPtr t); [DllImport("libXtst.so.6")] static extern int XTestFakeButtonEvent(IntPtr d, uint b, bool down, UIntPtr t); [DllImport("libXtst.so.6")] static extern int XTestFakeMotionEvent(IntPtr d, int s, int x, int y, UIntPtr t);
        readonly IntPtr d, root; readonly HashSet<int> keys = new HashSet<int>(), buttons = new HashSet<int>(); int wheel, side;
        readonly LinuxMonitors mons = new LinuxMonitors(); string trouble = "";
        public X11()
        {
            try { XInitThreads(); d = XOpenDisplay(null); } catch (DllNotFoundException e) { trouble = "Something is missing: " + e.Message + " "; } if (d != IntPtr.Zero) root = XDefaultRootWindow(d); else trouble += "There's no X11 display to work with. Only monitor switching will work.";
            if (!Sh.Has("xclip")) trouble += " Install xclip to share the clipboard.";
        }
        public IMonitorControl Monitors { get { return mons; } } public bool Input { get { return d != IntPtr.Zero; } } public string Trouble { get { return trouble; } } public string NoMonitors { get { return "Is ddcutil installed, and may you use /dev/i2c-*? Try: ddcutil detect"; } }
        static string Esc(string s) { return s.Replace("\\", "\\\\").Replace("\"", "\\\""); }
        public void Say(string t, string s) { if (Sh.Has("notify-send")) Sh.Try("notify-send", "-a DeskFlip \"" + Esc(t) + "\" \"" + Esc(s) + "\""); }
        public void Awake() { Sh.Try("xset", "s reset"); } public void Open(string u) { Sh.Try("xdg-open", "\"" + u + "\""); }
        public void Power(string w) { if (w == "lock") Sh.Try("loginctl", "lock-session"); else if (w == "sleep") Sh.Try("systemctl", "suspend"); else if (w == "restart") Sh.Try("systemctl", "reboot"); else if (w == "off") Sh.Try("systemctl", "poweroff"); }
        readonly string session = Environment.GetEnvironmentVariable("XDG_SESSION_ID"); public bool Locked { get { if (string.IsNullOrEmpty(session)) return false; string s = Sh.Try("loginctl", "show-session " + session + " -p LockedHint"); return s != null && s.Contains("=yes"); } }
        public string Macs() { List<string> l = new List<string>(); try { foreach (string n in Directory.GetDirectories("/sys/class/net")) if (Directory.Exists(n + "/device")) { string m = File.ReadAllText(n + "/address").Trim().Replace(":", "").ToUpperInvariant(); if (m.Length == 12) l.Add(m); } } catch { } return string.Join(",", l.ToArray()); }

        // Clipboard, through xclip. What's on offer is asked first, so a password manager's mark is seen before its text.
        string kinds = "";
        public bool ClipChanged() { if (d == IntPtr.Zero || !Sh.Has("xclip")) return false; kinds = Sh.Try("xclip", "-selection clipboard -o -t TARGETS") ?? ""; return kinds != "" && !kinds.Contains("x-kde-passwordManagerHint"); }
        public string GetText() { return kinds.Contains("UTF8_STRING") || kinds.Contains("text/plain") ? Sh.Try("xclip", "-selection clipboard -o -t UTF8_STRING") : null; }
        public byte[] GetPng() { if (!kinds.Contains("image/png")) return null; string f = Path.GetTempFileName(); try { return Sh.Try("sh", "-c \"xclip -selection clipboard -o -t image/png > '" + f + "'\"") != null ? File.ReadAllBytes(f) : null; } finally { File.Delete(f); } }
        public string[] GetFiles() { return kinds.Contains("text/uri-list") ? Paths(Sh.Try("xclip", "-selection clipboard -o -t text/uri-list")) : null; }
        public static string[] Paths(string t) { List<string> l = new List<string>(); foreach (string s in (t ?? "").Split('\n')) { Uri u; if (Uri.TryCreate(s.Trim(), UriKind.Absolute, out u) && u.IsFile) { string p = Uri.UnescapeDataString(u.AbsolutePath); if (File.Exists(p) || Directory.Exists(p)) l.Add(p); } } return l.ToArray(); }
        // xclip stays behind to answer pastes, so it can't be waited for.
        static bool Put(byte[] b, string kind) { try { ProcessStartInfo i = new ProcessStartInfo("xclip", "-selection clipboard -i" + kind); i.UseShellExecute = false; i.RedirectStandardInput = true; Process p = Process.Start(i); p.StandardInput.BaseStream.Write(b, 0, b.Length); p.StandardInput.Close(); return true; } catch (Exception e) { Log.Write("Clipboard: " + e.Message); return false; } }
        public bool PutText(string s) { return Put(new UTF8Encoding(false).GetBytes(s), ""); } public bool PutPng(byte[] b) { return Put(b, " -t image/png"); }
        public bool PutFiles(string[] f) { return Put(Encoding.UTF8.GetBytes(Uris(f)), " -t text/uri-list"); }
        public static string Uris(string[] f) { StringBuilder b = new StringBuilder(); foreach (string p in f) b.Append(new Uri("file://" + Uri.EscapeUriString(p).Replace("#", "%23").Replace("?", "%3F")).AbsoluteUri).Append("\r\n"); return b.ToString(); }
        // Windows' extended keys, by their second byte, and where Linux keeps them.
        static readonly Dictionary<int, int> ext = new Dictionary<int, int> { { 0x1C, 96 }, { 0x1D, 97 }, { 0x35, 98 }, { 0x37, 99 }, { 0x38, 100 }, { 0x47, 102 }, { 0x48, 103 }, { 0x49, 104 }, { 0x4B, 105 }, { 0x4D, 106 }, { 0x4F, 107 }, { 0x50, 108 }, { 0x51, 109 }, { 0x52, 110 }, { 0x53, 111 }, { 0x5B, 125 }, { 0x5C, 126 }, { 0x5D, 127 }, { 0x20, 113 }, { 0x2E, 114 }, { 0x30, 115 }, { 0x22, 164 }, { 0x19, 163 }, { 0x10, 165 }, { 0x24, 166 }, { 0x45, 69 } };
        public static Dictionary<int, int> Back() { Dictionary<int, int> b = new Dictionary<int, int>(); foreach (KeyValuePair<int, int> k in ext) b[k.Value] = k.Key; return b; }
        public static int Code(ushort vk, ushort scan, bool e) { if (vk == 0x13) return 119 + 8; int k; if (e) return ext.TryGetValue(scan & 0x7F, out k) ? k + 8 : 0; return scan > 0 && scan <= 0x58 ? scan + 8 : 0; }
        public void Key(ushort vk, ushort scan, bool e, bool up) { int k = Code(vk, scan, e); if (k == 0) return; lock (keys) { if (up ? !keys.Remove(k) : !keys.Add(k)) return; XTestFakeKeyEvent(d, (uint)k, !up, UIntPtr.Zero); XFlush(d); } }
        public void Locks(byte want) { uint s; if (XkbGetIndicatorState(d, 0x100, out s) != 0) return; lock (keys) { if (((s & 1) != 0) != ((want & 1) != 0)) Tap(58 + 8); if (((s & 2) != 0) != ((want & 2) != 0)) Tap(69 + 8); XFlush(d); } }
        void Tap(uint k) { XTestFakeKeyEvent(d, k, true, UIntPtr.Zero); XTestFakeKeyEvent(d, k, false, UIntPtr.Zero); }
        public Point At() { IntPtr r, c; int x, y, a, b; uint m; lock (keys) XQueryPointer(d, root, out r, out c, out x, out y, out a, out b, out m); return new Point(x, y); }
        public void MoveTo(int x, int y) { lock (keys) { XTestFakeMotionEvent(d, -1, x, y, UIntPtr.Zero); XFlush(d); } }
        public bool AnyButton { get { lock (keys) return buttons.Count > 0; } }
        public void Button(uint flag, uint data) { int b = flag <= 4 ? 1 : flag <= 16 ? 3 : flag <= 64 ? 2 : data == 2 ? 9 : 8; bool down = flag == 2 || flag == 8 || flag == 32 || flag == 128; lock (keys) { if (down ? !buttons.Add(b) : !buttons.Remove(b)) return; XTestFakeButtonEvent(d, (uint)b, down, UIntPtr.Zero); XFlush(d); } }
        public void Wheel(int by, bool across) { lock (keys) { if (across) side += by; else wheel += by; int n = across ? side : wheel, t = n / 120; if (across) side -= t * 120; else wheel -= t * 120; uint b = across ? t > 0 ? 7u : 6u : t > 0 ? 4u : 5u; for (int i = 0; i < Math.Min(20, Math.Abs(t)); i++) { XTestFakeButtonEvent(d, b, true, UIntPtr.Zero); XTestFakeButtonEvent(d, b, false, UIntPtr.Zero); } XFlush(d); } }
        public void LetGo() { if (d == IntPtr.Zero) return; lock (keys) { foreach (int k in keys) XTestFakeKeyEvent(d, (uint)k, false, UIntPtr.Zero); foreach (int b in buttons) XTestFakeButtonEvent(d, (uint)b, false, UIntPtr.Zero); keys.Clear(); buttons.Clear(); XFlush(d); } }
    }

    // This PC's own keyboard and mouse. Left alone until the pointer goes to another PC; then X gives everything to us.
    class X11Watch : IWatch
    {
        const string X = "libX11.so.6"; [DllImport(X)] static extern IntPtr XOpenDisplay(string n); [DllImport(X)] static extern IntPtr XDefaultRootWindow(IntPtr d); [DllImport(X)] static extern int XFlush(IntPtr d); [DllImport(X)] static extern int XSync(IntPtr d, bool drop); [DllImport(X)] static extern int XPending(IntPtr d); [DllImport(X)] static extern int XNextEvent(IntPtr d, IntPtr e); [DllImport(X)] static extern int XConnectionNumber(IntPtr d);
        [DllImport(X)] static extern int XQueryPointer(IntPtr d, IntPtr w, out IntPtr r, out IntPtr c, out int rx, out int ry, out int wx, out int wy, out uint mask); [DllImport(X)] static extern int XWarpPointer(IntPtr d, IntPtr s, IntPtr t, int sx, int sy, uint sw, uint sh, int x, int y);
        [DllImport(X)] static extern int XGrabPointer(IntPtr d, IntPtr w, bool own, uint mask, int pm, int km, IntPtr into, IntPtr cursor, UIntPtr t); [DllImport(X)] static extern int XUngrabPointer(IntPtr d, UIntPtr t); [DllImport(X)] static extern int XGrabKeyboard(IntPtr d, IntPtr w, bool own, int pm, int km, UIntPtr t); [DllImport(X)] static extern int XUngrabKeyboard(IntPtr d, UIntPtr t); [DllImport(X)] static extern int XGrabKey(IntPtr d, int k, uint mods, IntPtr w, bool own, int pm, int km);
        [DllImport(X)] static extern IntPtr XCreateBitmapFromData(IntPtr d, IntPtr w, byte[] b, uint x, uint y); [DllImport(X)] static extern IntPtr XCreatePixmapCursor(IntPtr d, IntPtr s, IntPtr m, byte[] f, byte[] b, uint x, uint y); [DllImport(X)] static extern int XkbSetDetectableAutoRepeat(IntPtr d, bool on, out bool ok); [DllImport(X)] static extern int XDefaultScreen(IntPtr d); [DllImport(X)] static extern int XDisplayWidth(IntPtr d, int s); [DllImport(X)] static extern int XDisplayHeight(IntPtr d, int s);
        delegate int OnErr(IntPtr d, IntPtr e); static OnErr keep; [DllImport(X)] static extern IntPtr XSetErrorHandler(OnErr h);
        IntPtr d, root, none; IHands to; volatile bool want; bool have; int cx, cy, mx, my, tries;
        public bool Start(IHands h)
        {
            to = h; keep = delegate { return 0; }; XSetErrorHandler(keep); d = XOpenDisplay(null); if (d == IntPtr.Zero) return false; root = XDefaultRootWindow(d); IntPtr b = XCreateBitmapFromData(d, root, new byte[8], 8, 8); none = XCreatePixmapCursor(d, b, b, new byte[16], new byte[16], 0, 0); bool ok; XkbSetDetectableAutoRepeat(d, true, out ok);
            // Ctrl+Alt and a key, whatever Caps Lock and Num Lock are doing.
            for (int k = 9; k < 128; k++) { int scan; bool ext; if (Scan(k, out scan, out ext) && LiteEngine.HotOf(scan, ext) >= 0) foreach (uint more in new uint[] { 0, 2, 16, 18 }) XGrabKey(d, k, 12 | more, root, false, 1, 1); } XSync(d, false);
            Thread t = new Thread(Loop); t.IsBackground = true; t.Name = "hands"; t.Start(); return true;
        }
        public void Grab(bool on) { want = on; }
        static readonly Dictionary<int, int> back = X11.Back();
        // X's number for a key is the kernel's plus eight, and the kernel follows the old PC keyboard up to F12.
        public static bool Scan(int k, out int scan, out bool ext) { scan = k - 8; ext = false; if (scan >= 1 && scan <= 0x58) return true; ext = true; return back.TryGetValue(k - 8, out scan); }
        void Loop()
        {
            IntPtr e = Marshal.AllocHGlobal(400); Point last = Point.Empty; bool first = true;
            while (true)
            {
                try
                {
                    if (want != have) Take(want);
                    while (XPending(d) > 0) { XNextEvent(d, e); On(e); }
                    if (!have) { IntPtr r, c; int x, y, a, b; uint m; XQueryPointer(d, root, out r, out c, out x, out y, out a, out b, out m); Point p = new Point(x, y); if (!first) to.Moved(last, p, (m & 0x700) != 0); last = p; first = false; } else if (mx != 0 || my != 0) { to.Away(mx, my); mx = my = 0; }
                    Thread.Sleep(have ? 2 : 8);
                }
                catch (Exception x) { Log.Write("Keyboard: " + x.Message); Thread.Sleep(500); }
            }
        }
        void Take(bool on)
        {
            if (!on) { XUngrabKeyboard(d, UIntPtr.Zero); XUngrabPointer(d, UIntPtr.Zero); XSync(d, false); have = false; tries = 0; return; }
            int s = XDefaultScreen(d); cx = XDisplayWidth(d, s) / 2; cy = XDisplayHeight(d, s) / 2; int a = XGrabPointer(d, root, false, 0x4C, 1, 1, IntPtr.Zero, none, UIntPtr.Zero), b = XGrabKeyboard(d, root, false, 1, 1, UIntPtr.Zero);
            if (a != 0 || b != 0) { XUngrabKeyboard(d, UIntPtr.Zero); XUngrabPointer(d, UIntPtr.Zero); if (tries++ % 100 == 0) Log.Write("Another program is holding the keyboard or mouse"); Thread.Sleep(20); return; }
            XWarpPointer(d, IntPtr.Zero, root, 0, 0, 0, 0, cx, cy); XSync(d, false); have = true; mx = my = 0; skip = true;
        }
        bool skip;
        void On(IntPtr e)
        {
            int type = Marshal.ReadInt32(e); if (type < 2 || type > 6) return; int x = Marshal.ReadInt32(e, 72), y = Marshal.ReadInt32(e, 76), state = Marshal.ReadInt32(e, 80), code = Marshal.ReadInt32(e, 84);
            if (type == 6) { if (!have) return; if (x == cx && y == cy) { skip = false; return; } if (!skip) { mx += x - cx; my += y - cy; } XWarpPointer(d, IntPtr.Zero, root, 0, 0, 0, 0, cx, cy); XFlush(d); return; }
            if (type == 2 || type == 3)
            {
                int scan; bool ext; if (!Scan(code, out scan, out ext)) return; bool up = type == 3; int hot = (state & 12) == 12 && (state & 65) == 0 ? LiteEngine.HotOf(scan, ext) : -1; if (hot >= 0) { if (!up) to.Hot(hot); return; }
                if (have) { if (mx != 0 || my != 0) { to.Away(mx, my); mx = my = 0; } to.Key(Keys_.Vk(scan, ext), (ushort)scan, ext, up); } return;
            }
            if (!have) return; if (mx != 0 || my != 0) { to.Away(mx, my); mx = my = 0; } bool down = type == 4;
            if (code >= 4 && code <= 7) { if (down) to.Wheel(code == 4 || code == 7 ? 120 : -120, code > 5); return; } uint f = code == 1 ? 2u : code == 3 ? 8u : code == 2 ? 32u : 128u; to.Button(down ? f : f * 2, code == 9 ? 2u : code == 8 ? 1u : 0);
        }
    }

    // Pictures of windows and screens, on a connection of their own.
    class X11Shots : IScreens
    {
        const string X = "libX11.so.6", C = "libXcomposite.so.1"; [DllImport(X)] static extern IntPtr XOpenDisplay(string n); [DllImport(X)] static extern IntPtr XDefaultRootWindow(IntPtr d); [DllImport(X)] static extern int XSync(IntPtr d, bool drop); [DllImport(X)] static extern IntPtr XInternAtom(IntPtr d, string n, bool only); [DllImport(X)] static extern int XFree(IntPtr p);
        [DllImport(X)] static extern int XGetWindowProperty(IntPtr d, IntPtr w, IntPtr p, IntPtr off, IntPtr len, bool del, IntPtr type, out IntPtr t, out int fmt, out UIntPtr n, out UIntPtr left, out IntPtr data); [DllImport(X)] static extern int XGetGeometry(IntPtr d, IntPtr w, out IntPtr root, out int x, out int y, out uint cw, out uint ch, out uint b, out uint depth); [DllImport(X)] static extern bool XTranslateCoordinates(IntPtr d, IntPtr a, IntPtr b, int x, int y, out int ox, out int oy, out IntPtr c);
        [DllImport(X)] static extern IntPtr XGetImage(IntPtr d, IntPtr w, int x, int y, uint cw, uint ch, UIntPtr planes, int fmt); [DllImport(X)] static extern int XDestroyImage(IntPtr i); [DllImport(X)] static extern int XSendEvent(IntPtr d, IntPtr w, bool prop, IntPtr mask, IntPtr e); [DllImport(X)] static extern int XRaiseWindow(IntPtr d, IntPtr w); [DllImport(X)] static extern int XSetInputFocus(IntPtr d, IntPtr w, int revert, UIntPtr t); [DllImport(X)] static extern int XResizeWindow(IntPtr d, IntPtr w, uint cw, uint ch); [DllImport(X)] static extern int XQueryTree(IntPtr d, IntPtr w, out IntPtr r, out IntPtr p, out IntPtr l, out uint n); [DllImport(X)] static extern int XFetchName(IntPtr d, IntPtr w, out IntPtr s); [DllImport(X)] static extern int XKillClient(IntPtr d, IntPtr w); [DllImport(X)] static extern int XGetWindowAttributes(IntPtr d, IntPtr w, IntPtr a);
        [DllImport(C)] static extern bool XCompositeQueryExtension(IntPtr d, out int e, out int r); [DllImport(C)] static extern void XCompositeRedirectWindow(IntPtr d, IntPtr w, int how); delegate int OnErr(IntPtr d, IntPtr e); static OnErr keep; [DllImport(X)] static extern IntPtr XSetErrorHandler(OnErr h);
        readonly IntPtr d, root; readonly bool composite; readonly HashSet<long> redirected = new HashSet<long>(); readonly LinuxMonitors mons = new LinuxMonitors();
        public X11Shots() { keep = delegate { return 0; }; XSetErrorHandler(keep); d = XOpenDisplay(null); if (d == IntPtr.Zero) return; root = XDefaultRootWindow(d); try { int a, b; composite = XCompositeQueryExtension(d, out a, out b); } catch (DllNotFoundException) { } }
        public string Cant { get { return d == IntPtr.Zero || Kernel.Wayland ? "On Wayland its windows can only be shown from KDE Plasma for now." : ""; } }
        byte[] Prop(IntPtr w, string name, out int items) { items = 0; IntPtr t, data; int f; UIntPtr n, left; if (XGetWindowProperty(d, w, XInternAtom(d, name, false), IntPtr.Zero, (IntPtr)65536, false, IntPtr.Zero, out t, out f, out n, out left, out data) != 0 || data == IntPtr.Zero) return null; items = (int)n; byte[] b = new byte[items * (f == 32 ? 8 : f / 8)]; Marshal.Copy(data, b, 0, b.Length); XFree(data); return b; }
        string Title(IntPtr w) { int n; byte[] b = Prop(w, "_NET_WM_NAME", out n); if (b != null && n > 0) return Encoding.UTF8.GetString(b); IntPtr s; if (XFetchName(d, w, out s) != 0 && s != IntPtr.Zero) { string t = Marshal.PtrToStringAnsi(s); XFree(s); return t; } return ""; }
        // The window manager's list, bottom to top. Without a manager, whatever is on the desktop and has a name.
        List<IntPtr> Ids() { List<IntPtr> l = new List<IntPtr>(); int n; byte[] b = Prop(root, "_NET_CLIENT_LIST_STACKING", out n) ?? Prop(root, "_NET_CLIENT_LIST", out n); if (b != null) for (int i = 0; i < n; i++) l.Add((IntPtr)BitConverter.ToInt64(b, i * 8)); else { IntPtr r, p, c; uint k; if (XQueryTree(d, root, out r, out p, out c, out k) != 0 && c != IntPtr.Zero) { for (int i = 0; i < k; i++) l.Add(Marshal.ReadIntPtr(c, i * 8)); XFree(c); } } l.Reverse(); return l; }
        bool Shown(IntPtr w) { IntPtr a = Marshal.AllocHGlobal(200); try { return XGetWindowAttributes(d, w, a) != 0 && Marshal.ReadInt32(a, 92) == 2; } finally { Marshal.FreeHGlobal(a); } }
        public List<Win> Windows() { lock (this) { List<Win> l = new List<Win>(); if (d == IntPtr.Zero) return l; foreach (IntPtr w in Ids()) { Win q = new Win(); q.Id = (long)w; q.Title = Title(w); q.At = Where_((long)w); if (q.Title == "" || q.At.Width < 40 || q.At.Height < 30) continue; q.Min = !Shown(w); l.Add(q); if (l.Count >= 150) break; } return l; } }
        // The window manager puts a title bar round a window by placing it inside one of its own. That outer one is what people see.
        IntPtr Frame(IntPtr w) { for (int i = 0; i < 10; i++) { IntPtr r, p, l; uint n; if (XQueryTree(d, w, out r, out p, out l, out n) == 0) return w; if (l != IntPtr.Zero) XFree(l); if (p == IntPtr.Zero || p == r) return w; w = p; } return w; }
        Rectangle Where_(long id) { return Spot(Frame((IntPtr)id)); }
        public bool Bar(long id, int x, int y) { lock (this) { IntPtr f = Frame((IntPtr)id); if (f == (IntPtr)id) return false; Rectangle a = Spot(f), b = Spot((IntPtr)id); return y < b.Y - a.Y && x < a.Width - 120; } }
        Rectangle Spot(IntPtr id) { IntPtr r, c; int x, y; uint cw, ch, b, dep; if (XGetGeometry(d, id, out r, out x, out y, out cw, out ch, out b, out dep) == 0) return Rectangle.Empty; XTranslateCoordinates(d, id, root, 0, 0, out x, out y, out c); return new Rectangle(x, y, (int)cw, (int)ch); }
        public Rectangle Where(long id) { lock (this) { if (id > 0) return Where_(id); List<Mon> m = mons.List(); return -id <= m.Count ? m[(int)-id - 1].Bounds : Rectangle.Empty; } }
        public uint[] Shoot(long id, out int w, out int h)
        {
            w = h = 0; Rectangle at = Where(id); if (at.Width < 1 || at.Height < 1) return null; lock (this)
            {
                IntPtr from = root; int sx = at.X, sy = at.Y; if (id > 0) { if (!Shown((IntPtr)id)) return null; from = Frame((IntPtr)id); sx = sy = 0; if (composite && redirected.Add((long)from)) { XCompositeRedirectWindow(d, from, 0); XSync(d, false); } }      // so what lies over it doesn't end up in the picture
                IntPtr i = XGetImage(d, from, sx, sy, (uint)at.Width, (uint)at.Height, new UIntPtr(0xFFFFFFFF), 2); if (i == IntPtr.Zero) return null;
                try { int iw = Marshal.ReadInt32(i, 0), ih = Marshal.ReadInt32(i, 4), line = Marshal.ReadInt32(i, 44), bpp = Marshal.ReadInt32(i, 48); IntPtr data = Marshal.ReadIntPtr(i, 16); if (bpp != 32) return null; int[] row = new int[iw * ih]; for (int y = 0; y < ih; y++) Marshal.Copy((IntPtr)((long)data + (long)y * line), row, y * iw, iw); uint[] o = new uint[row.Length]; Buffer.BlockCopy(row, 0, o, 0, row.Length * 4); for (int k = 0; k < o.Length; k++) o[k] |= 0xFF000000; w = iw; h = ih; return o; } finally { XDestroyImage(i); }
            }
        }
        void Ask(IntPtr w, string what, long a, long b) { IntPtr e = Marshal.AllocHGlobal(192); for (int i = 0; i < 192; i += 8) Marshal.WriteInt64(e, i, 0); Marshal.WriteInt32(e, 0, 33); Marshal.WriteIntPtr(e, 32, w); Marshal.WriteIntPtr(e, 40, XInternAtom(d, what, false)); Marshal.WriteInt32(e, 48, 32); Marshal.WriteInt64(e, 56, a); Marshal.WriteInt64(e, 64, b); XSendEvent(d, root, false, (IntPtr)0x180000, e); XSync(d, false); Marshal.FreeHGlobal(e); }
        public void Raise(long id) { lock (this) { IntPtr w = (IntPtr)id; int n; if (Prop(root, "_NET_SUPPORTING_WM_CHECK", out n) != null) Ask(w, "_NET_ACTIVE_WINDOW", 2, 0); else { XRaiseWindow(d, w); XSetInputFocus(d, w, 1, UIntPtr.Zero); XSync(d, false); } } }
        public void Size(long id, int w, int h) { lock (this) { IntPtr f = Frame((IntPtr)id); if (f != (IntPtr)id) { Rectangle a = Spot(f), b = Spot((IntPtr)id); w -= a.Width - b.Width; h -= a.Height - b.Height; if (w < 1 || h < 1) return; } XResizeWindow(d, (IntPtr)id, (uint)w, (uint)h); XSync(d, false); } }
        public void Close(long id) { lock (this) { int n; if (Prop(root, "_NET_SUPPORTING_WM_CHECK", out n) != null) Ask((IntPtr)id, "_NET_CLOSE_WINDOW", 0, 2); else { XKillClient(d, (IntPtr)id); XSync(d, false); } } }
    }

    static partial class Program
    {
        const string OsName = "Linux", StartIt = "systemctl --user enable --now deskflip"; static IDesktop one; public const string Asset = "DeskFlip-linux.zip"; public const bool SwapsQuietly = true;
        public static string Swap(string dir) { string n = Path.Combine(dir, "DeskFlip-linux", "deskflip.exe"), me = System.Reflection.Assembly.GetExecutingAssembly().Location; if (!File.Exists(n)) return "That download isn't what it should be."; File.Copy(n, me + ".new", true); File.Copy(me, me + ".old", true); if (rename(me + ".new", me) != 0) return "Couldn't write to " + me; Directory.Delete(dir, true); return ""; } [DllImport("libc")] static extern int rename(string a, string b);
        public static string Restart() { return Sh.Try("systemctl", "--user restart deskflip") != null ? "Restarted." : "Restart DeskFlip to use it."; }
        public static IScreens Shots() { return Plasma.Here ? (IScreens)new PlasmaShots() : new X11Shots(); } public static IWatch Watch() { return Kernel.Wayland ? (IWatch)new WaylandWatch() : new X11Watch(); } public static IDesktop Desktop() { return one ?? (one = Kernel.Wayland ? (IDesktop)new WaylandDesktop() : new X11()); } public static void Ready(Config c) { if (Plasma.Here) Plasma.Begin(); LiteEngine.MakeViews = delegate(LiteEngine e) { return Views.Make(e); }; }
        // A Wayland desktop offers a display for older programs even when the part that draws it isn't installed, and then never answers.
        [DllImport("libc")] static extern int unsetenv(string n); static Program() { if (!Kernel.Wayland || Installed("Xwayland")) return; unsetenv("DISPLAY"); Environment.SetEnvironmentVariable("DISPLAY", null); }
        static bool Installed(string p) { foreach (string d in (Environment.GetEnvironmentVariable("PATH") ?? "/usr/bin").Split(':')) if (d != "" && File.Exists(Path.Combine(d, p))) return true; return false; }
        static void Introduce(string[] a) { Plasma.Introduce(a); }
        static int SelfTest() { if (!KeyCheck.Ok()) { Console.WriteLine("The key table is wrong"); return 1; } if (Kernel.Wayland) return WaylandCheck.Run(); X11 x = (X11)Desktop(); if (!x.Input) { Console.WriteLine(x.Trouble); return 1; } x.MoveTo(123, 77); Thread.Sleep(100); Console.WriteLine("pointer " + x.At()); return x.At() == new Point(123, 77) ? 0 : 1; }
    }
}
