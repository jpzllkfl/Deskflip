// What's particular to the Mac: Quartz events for keys and mouse, m1ddc for monitors, pbcopy for the clipboard.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace DeskFlip
{
    static class Cg
    {
        const string AS = "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices", CF = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
        [StructLayout(LayoutKind.Sequential)] public struct P { public double X, Y; } [StructLayout(LayoutKind.Sequential)] public struct R { public double X, Y, W, H; }
        [DllImport(AS)] public static extern int CGGetActiveDisplayList(uint max, uint[] ids, out uint n); [DllImport(AS)] public static extern R CGDisplayBounds(uint d); [DllImport(AS)] public static extern uint CGDisplaySerialNumber(uint d); [DllImport(AS)] public static extern IntPtr CGDisplayCreateUUIDFromDisplayID(uint d);
        [DllImport(AS)] public static extern IntPtr CGEventCreate(IntPtr s); [DllImport(AS)] public static extern P CGEventGetLocation(IntPtr e); [DllImport(AS)] public static extern void CGEventPost(int tap, IntPtr e); [DllImport(AS)] public static extern void CGEventSetFlags(IntPtr e, ulong f); [DllImport(AS)] public static extern void CGEventSetIntegerValueField(IntPtr e, int f, long v);
        [DllImport(AS)] public static extern IntPtr CGEventCreateKeyboardEvent(IntPtr s, ushort k, [MarshalAs(UnmanagedType.I1)] bool down); [DllImport(AS)] public static extern IntPtr CGEventCreateMouseEvent(IntPtr s, int type, P at, int button); [DllImport(AS)] public static extern IntPtr CGEventCreateScrollWheelEvent2(IntPtr s, int unit, uint n, int a, int b, int c);
        [DllImport(AS)] [return: MarshalAs(UnmanagedType.I1)] public static extern bool AXIsProcessTrusted();
        [DllImport(CF)] public static extern void CFRelease(IntPtr o); [DllImport(CF)] static extern IntPtr CFUUIDCreateString(IntPtr a, IntPtr u); [DllImport(CF)] [return: MarshalAs(UnmanagedType.I1)] static extern bool CFStringGetCString(IntPtr s, byte[] b, long n, uint enc);
        public static string Uuid(uint d) { IntPtr u = CGDisplayCreateUUIDFromDisplayID(d); if (u == IntPtr.Zero) return ""; IntPtr s = CFUUIDCreateString(IntPtr.Zero, u); byte[] b = new byte[80]; CFStringGetCString(s, b, 80, 0x08000100); CFRelease(s); CFRelease(u); return Encoding.ASCII.GetString(b).TrimEnd('\0'); }
    }

    class MacMonitors : IMonitorControl
    {
        readonly Dictionary<string, string> uuid = new Dictionary<string, string>(); readonly object gate = new object();
        static string Tool() { foreach (string p in new string[] { "/opt/homebrew/bin/m1ddc", "/usr/local/bin/m1ddc" }) if (File.Exists(p)) return p; return null; }
        // Windows knows a monitor by the serial number printed on it. macOS gives the short one, and the registry pairs the two.
        public static Dictionary<uint, string> Serials(string ioreg) { Dictionary<uint, string> d = new Dictionary<uint, string>(); foreach (Match m in Regex.Matches(ioreg, "\"ProductAttributes\"=\\{[^}]*\\}")) { Match a = Regex.Match(m.Value, "\"AlphanumericSerialNumber\"=\"([^\"]*)\""), n = Regex.Match(m.Value, "\"SerialNumber\"=(\\d+)"); uint k; if (a.Success && n.Success && uint.TryParse(n.Groups[1].Value, out k)) { StringBuilder b = new StringBuilder(); foreach (char c in a.Groups[1].Value) if (char.IsLetterOrDigit(c)) b.Append(c); if (b.Length > 0) d[k] = b.ToString(); } } return d; }
        public List<Mon> List()
        {
            List<Mon> l = new List<Mon>(); string fix = Environment.GetEnvironmentVariable("DESKFLIP_MONITORS"); if (!string.IsNullOrEmpty(fix)) { foreach (string s in fix.Split(';')) { string[] p = s.Split(':'), r = p[1].Split(','); Mon m = new Mon(); m.Serial = p[0]; m.Bounds = new Rectangle(int.Parse(r[0]), int.Parse(r[1]), int.Parse(r[2]), int.Parse(r[3])); l.Add(m); } return l; }
            uint[] ids = new uint[16]; uint n; Cg.CGGetActiveDisplayList(16, ids, out n); Dictionary<uint, string> long_ = Serials(Sh.Try("/usr/sbin/ioreg", "-lw0") ?? "");
            for (int i = 0; i < n; i++) { Mon m = new Mon(); Cg.R b = Cg.CGDisplayBounds(ids[i]); m.Bounds = new Rectangle((int)b.X, (int)b.Y, (int)b.W, (int)b.H); uint s = Cg.CGDisplaySerialNumber(ids[i]); string a; m.Serial = long_.TryGetValue(s, out a) ? a : s != 0 && s != 0x01010101 ? "N" + s.ToString("X8") : ""; lock (gate) if (m.Serial != "") uuid[m.Serial] = Cg.Uuid(ids[i]); l.Add(m); }
            l.Sort(delegate(Mon x, Mon y) { int c = x.Bounds.Left.CompareTo(y.Bounds.Left); return c != 0 ? c : x.Bounds.Top.CompareTo(y.Bounds.Top); }); return l;
        }
        // m1ddc numbers the monitors its own way, so find ours in its list.
        static string Name(byte w) { return w == 0x60 ? "input" : w == 0x10 ? "luminance" : "contrast"; }
        string Which(Mon m) { string u, t = Tool(); if (t == null) return null; lock (gate) if (!uuid.TryGetValue(m.Serial, out u)) return null; foreach (string s in (Sh.Try(t, "display list") ?? "").Split('\n')) if (u != "" && s.IndexOf(u, StringComparison.OrdinalIgnoreCase) >= 0) { Match x = Regex.Match(s, "\\[(\\d+)\\]"); if (x.Success) return x.Groups[1].Value; } return null; }
        public bool Get(Mon m, byte what, out int now, out int max) { now = 0; max = 100; string n = Which(m), o; if (n == null) return false; lock (this) { o = Sh.Try(Tool(), "display " + n + " get " + Name(what)); if (o == null || !int.TryParse(o.Trim(), out now)) return false; if (what != 0x60) { string x = Sh.Try(Tool(), "display " + n + " max " + Name(what)); int v; if (x != null && int.TryParse(x.Trim(), out v) && v > 0) max = v; } } return true; }
        public bool Set(Mon m, byte what, int to) { string n = Which(m); if (n == null) return false; lock (this) return Sh.Try(Tool(), "display " + n + " set " + Name(what) + " " + to) != null; }
        public int GetInput(Mon m) { int n, x; return Get(m, 0x60, out n, out x) && n > 0 ? n & 0xFF : -1; }
        public bool SetInput(Mon m, int code) { return Set(m, 0x60, code); }
        public string Capabilities(Mon m) { return ""; }
    }

    class Quartz : IDesktop
    {
        readonly MacMonitors mons = new MacMonitors(); readonly HashSet<ushort> down = new HashSet<ushort>(); readonly HashSet<int> buttons = new HashSet<int>(); ulong flags; int wheel, side, clicks; DateTime clicked; Point where; long seen = -1;
        // A Windows keyboard's Ctrl does what Command does here, so Ctrl+C still copies. The settings line mac_ctrl_is_cmd = no turns that off.
        public static bool Swap = true;
        static readonly Dictionary<int, ushort> keys = new Dictionary<int, ushort>
        {
            { 0x01, 53 }, { 0x02, 18 }, { 0x03, 19 }, { 0x04, 20 }, { 0x05, 21 }, { 0x06, 23 }, { 0x07, 22 }, { 0x08, 26 }, { 0x09, 28 }, { 0x0A, 25 }, { 0x0B, 29 }, { 0x0C, 27 }, { 0x0D, 24 }, { 0x0E, 51 }, { 0x0F, 48 },
            { 0x10, 12 }, { 0x11, 13 }, { 0x12, 14 }, { 0x13, 15 }, { 0x14, 17 }, { 0x15, 16 }, { 0x16, 32 }, { 0x17, 34 }, { 0x18, 31 }, { 0x19, 35 }, { 0x1A, 33 }, { 0x1B, 30 }, { 0x1C, 36 }, { 0x1D, 59 },
            { 0x1E, 0 }, { 0x1F, 1 }, { 0x20, 2 }, { 0x21, 3 }, { 0x22, 5 }, { 0x23, 4 }, { 0x24, 38 }, { 0x25, 40 }, { 0x26, 37 }, { 0x27, 41 }, { 0x28, 39 }, { 0x29, 50 }, { 0x2A, 56 }, { 0x2B, 42 },
            { 0x2C, 6 }, { 0x2D, 7 }, { 0x2E, 8 }, { 0x2F, 9 }, { 0x30, 11 }, { 0x31, 45 }, { 0x32, 46 }, { 0x33, 43 }, { 0x34, 47 }, { 0x35, 44 }, { 0x36, 60 }, { 0x37, 67 }, { 0x38, 58 }, { 0x39, 49 }, { 0x3A, 57 },
            { 0x3B, 122 }, { 0x3C, 120 }, { 0x3D, 99 }, { 0x3E, 118 }, { 0x3F, 96 }, { 0x40, 97 }, { 0x41, 98 }, { 0x42, 100 }, { 0x43, 101 }, { 0x44, 109 }, { 0x57, 103 }, { 0x58, 111 }, { 0x45, 71 },
            { 0x47, 89 }, { 0x48, 91 }, { 0x49, 92 }, { 0x4A, 78 }, { 0x4B, 86 }, { 0x4C, 87 }, { 0x4D, 88 }, { 0x4E, 69 }, { 0x4F, 83 }, { 0x50, 84 }, { 0x51, 85 }, { 0x52, 82 }, { 0x53, 65 }, { 0x56, 10 }
        }, ext = new Dictionary<int, ushort> { { 0x1C, 76 }, { 0x1D, 62 }, { 0x35, 75 }, { 0x38, 61 }, { 0x47, 115 }, { 0x48, 126 }, { 0x49, 116 }, { 0x4B, 123 }, { 0x4D, 124 }, { 0x4F, 119 }, { 0x50, 125 }, { 0x51, 121 }, { 0x52, 114 }, { 0x53, 117 }, { 0x5B, 55 }, { 0x5C, 54 }, { 0x5D, 110 } };
        public static int Code(ushort scan, bool e) { ushort k; if (!(e ? ext : keys).TryGetValue(scan & 0x7F, out k)) return -1; if (Swap) { if (k == 59) k = 55; else if (k == 62) k = 54; else if (k == 55) k = 59; else if (k == 54) k = 62; } return k; }
        static ulong Flag(int k) { return k == 56 || k == 60 ? 0x20000UL : k == 59 || k == 62 ? 0x40000UL : k == 58 || k == 61 ? 0x80000UL : k == 55 || k == 54 ? 0x100000UL : 0; }
        static void Post(IntPtr e) { Cg.CGEventPost(0, e); Cg.CFRelease(e); }

        public Quartz() { try { where = At(); } catch { } }
        public IMonitorControl Monitors { get { return mons; } } public bool Input { get { return true; } }
        public string Trouble { get { return Cg.AXIsProcessTrusted() ? "" : "macOS won't let DeskFlip use the keyboard and mouse yet. Turn DeskFlip on in System Settings, Privacy & Security, Accessibility, then start it again."; } }
        public string NoMonitors { get { return "Install the tool that talks to them: brew install m1ddc. The built-in HDMI port on some Macs doesn't pass these commands on."; } }
        public void Key(ushort vk, ushort scan, bool e, bool up) { int k = Code(scan, e); if (k < 0) return; lock (down) { if (up && !down.Remove((ushort)k)) return; if (!up) down.Add((ushort)k); ulong f = Flag(k); if (f != 0) { flags = 0; foreach (ushort d in down) flags |= Flag(d); } IntPtr v = Cg.CGEventCreateKeyboardEvent(IntPtr.Zero, (ushort)k, !up); Cg.CGEventSetFlags(v, flags | (k >= 123 && k <= 126 ? 0xA00000UL : 0)); Post(v); } }
        public void Locks(byte want) { }      // macOS keeps Caps Lock to itself
        public Point At() { IntPtr e = Cg.CGEventCreate(IntPtr.Zero); Cg.P p = Cg.CGEventGetLocation(e); Cg.CFRelease(e); return new Point((int)p.X, (int)p.Y); }
        public void MoveTo(int x, int y)
        {
            Rectangle on = Rectangle.Empty; double best = double.MaxValue; int bx = x, by = y; foreach (Mon m in Screens()) { int cx = Math.Max(m.Bounds.Left, Math.Min(m.Bounds.Right - 1, x)), cy = Math.Max(m.Bounds.Top, Math.Min(m.Bounds.Bottom - 1, y)); double d = Math.Pow(cx - x, 2) + Math.Pow(cy - y, 2); if (d < best) { best = d; bx = cx; by = cy; } }
            lock (down) { where = new Point(bx, by); int b = buttons.Contains(0) ? 6 : buttons.Contains(1) ? 7 : buttons.Count > 0 ? 27 : 5; IntPtr e = Cg.CGEventCreateMouseEvent(IntPtr.Zero, b, new Cg.P { X = bx, Y = by }, b == 7 ? 1 : b == 27 ? 2 : 0); Cg.CGEventSetFlags(e, flags); Post(e); }
        }
        List<Mon> screens = new List<Mon>(); DateTime screensAt; List<Mon> Screens() { if ((DateTime.UtcNow - screensAt).TotalSeconds > 5) { uint[] ids = new uint[16]; uint n; Cg.CGGetActiveDisplayList(16, ids, out n); List<Mon> l = new List<Mon>(); for (int i = 0; i < n; i++) { Cg.R b = Cg.CGDisplayBounds(ids[i]); Mon m = new Mon(); m.Bounds = new Rectangle((int)b.X, (int)b.Y, (int)b.W, (int)b.H); l.Add(m); } screens = l; screensAt = DateTime.UtcNow; } return screens; }
        public bool AnyButton { get { lock (down) return buttons.Count > 0; } }
        public void Button(uint flag, uint data)
        {
            int b = flag <= 4 ? 0 : flag <= 16 ? 1 : flag <= 64 ? 2 : data == 2 ? 4 : 3; bool press = flag == 2 || flag == 8 || flag == 32 || flag == 128;
            lock (down) { if (press ? !buttons.Add(b) : !buttons.Remove(b)) return; Point p = At(); if (press && b == 0) { clicks = (DateTime.UtcNow - clicked).TotalMilliseconds < 450 && Math.Abs(p.X - where.X) + Math.Abs(p.Y - where.Y) < 6 ? clicks + 1 : 1; clicked = DateTime.UtcNow; } IntPtr e = Cg.CGEventCreateMouseEvent(IntPtr.Zero, b == 0 ? press ? 1 : 2 : b == 1 ? press ? 3 : 4 : press ? 25 : 26, new Cg.P { X = p.X, Y = p.Y }, b); Cg.CGEventSetIntegerValueField(e, 1, b == 0 ? clicks : 1); Cg.CGEventSetFlags(e, flags); Post(e); }
        }
        public void Wheel(int by, bool across) { lock (down) { if (across) side += by; else wheel += by; int n = across ? side / 40 : wheel / 40; if (n == 0) return; if (across) side -= n * 40; else wheel -= n * 40; IntPtr e = Cg.CGEventCreateScrollWheelEvent2(IntPtr.Zero, 1, 2, across ? 0 : n, across ? -n : 0, 0); Cg.CGEventSetFlags(e, flags); Post(e); } }
        public void LetGo() { lock (down) { flags = 0; foreach (ushort k in down) { IntPtr e = Cg.CGEventCreateKeyboardEvent(IntPtr.Zero, k, false); Cg.CGEventSetFlags(e, 0); Post(e); } down.Clear(); foreach (int b in new List<int>(buttons)) { Point p = At(); Post(Cg.CGEventCreateMouseEvent(IntPtr.Zero, b == 0 ? 2 : b == 1 ? 4 : 26, new Cg.P { X = p.X, Y = p.Y }, b)); } buttons.Clear(); } }

        // ---- clipboard. Text for now, plus pictures arriving here.

        [DllImport("/usr/lib/libobjc.A.dylib")] static extern IntPtr objc_getClass(string n); [DllImport("/usr/lib/libobjc.A.dylib")] static extern IntPtr sel_registerName(string n); [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] static extern IntPtr Msg0(IntPtr o, IntPtr s); [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] static extern IntPtr Msg1(IntPtr o, IntPtr s, IntPtr a); [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] static extern IntPtr MsgS(IntPtr o, IntPtr s, [MarshalAs(UnmanagedType.LPUTF8Str)] string a);
        [DllImport("/usr/lib/libSystem.dylib")] static extern IntPtr dlopen(string p, int f); static readonly IntPtr kit = dlopen("/System/Library/Frameworks/AppKit.framework/AppKit", 2);
        static IntPtr Board() { return Msg0(objc_getClass("NSPasteboard"), sel_registerName("generalPasteboard")); }
        static bool Has(string type) { IntPtr t = MsgS(objc_getClass("NSString"), sel_registerName("stringWithUTF8String:"), type), types = Msg0(Board(), sel_registerName("types")); return types != IntPtr.Zero && ((long)Msg1(types, sel_registerName("containsObject:"), t) & 0xFF) != 0; }
        public bool ClipChanged() { long n = (long)Msg0(Board(), sel_registerName("changeCount")); if (n == seen) return false; seen = n; return !Has("org.nspasteboard.ConcealedType") && !Has("org.nspasteboard.TransientType"); }
        static readonly Encoding utf = new UTF8Encoding(false);
        static ProcessStartInfo Pb(string exe) { ProcessStartInfo i = new ProcessStartInfo(exe); i.UseShellExecute = false; i.Environment["LANG"] = "en_US.UTF-8"; i.Environment["LC_ALL"] = "en_US.UTF-8"; return i; }
        public string GetText() { ProcessStartInfo i = Pb("/usr/bin/pbpaste"); i.RedirectStandardOutput = true; i.StandardOutputEncoding = utf; using (Process p = Process.Start(i)) { string s = p.StandardOutput.ReadToEnd(); p.WaitForExit(3000); return s; } }
        public bool PutText(string s) { ProcessStartInfo i = Pb("/usr/bin/pbcopy"); i.RedirectStandardInput = true; using (Process p = Process.Start(i)) { byte[] b = utf.GetBytes(s); p.StandardInput.BaseStream.Write(b, 0, b.Length); p.StandardInput.Close(); p.WaitForExit(3000); return p.ExitCode == 0; } }
        public byte[] GetPng() { return null; } public string[] GetFiles() { return null; }
        public bool PutPng(byte[] b) { string f = Path.Combine(Path.GetTempPath(), "deskflip-clip.png"); File.WriteAllBytes(f, b); Program.Private(f); return Script("set the clipboard to (read (POSIX file \"" + f + "\") as «class PNGf»)"); }
        public bool PutFiles(string[] f) { return f.Length > 0 && Script("set the clipboard to (POSIX file \"" + f[0].Replace("\\", "\\\\").Replace("\"", "\\\"") + "\")"); }
        static bool Script(string s) { return Sh.Try("/usr/bin/osascript", "-", s) != null; }

        public void Say(string t, string d) { Script("display notification \"" + Q(d) + "\" with title \"" + Q(t) + "\""); } static string Q(string s) { return s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", " "); }
        public bool Locked { get { return false; } }
        public void Awake() { Sh.Try("/usr/bin/caffeinate", "-u -t 1"); }
        public void Power(string w) { if (w == "lock") Sh.Try("/usr/bin/pmset", "displaysleepnow"); else if (w == "sleep") Sh.Try("/usr/bin/pmset", "sleepnow"); else if (w == "restart" || w == "off") Script("tell application \"System Events\" to " + (w == "off" ? "shut down" : "restart")); }
        public void Open(string u) { Sh.Try("/usr/bin/open", "\"" + u + "\""); }
        public string Macs() { List<string> l = new List<string>(); foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces()) if (n.Name.StartsWith("en") && n.OperationalStatus == OperationalStatus.Up) { string m = n.GetPhysicalAddress().ToString(); if (m.Length == 12) l.Add(m); } return string.Join(",", l.ToArray()); }
    }

    static partial class Program
    {
        const string OsName = "Mac", StartIt = "launchctl load -w ~/Library/LaunchAgents/deskflip.plist"; static IDesktop one; public static IDesktop Desktop() { return one ?? (one = new Quartz()); } public static void Ready(Config c) { Quartz.Swap = c.CtrlIsCmd; }
        static int SelfTest()
        {
            int bad = 0; Action<string, bool> t = delegate(string n, bool ok) { Console.WriteLine((ok ? "ok   " : "FAIL ") + n); if (!ok) bad++; }; Quartz q = (Quartz)Desktop();
            t("every key has its own place", Quartz.Code(0x1E, false) == 0 && Quartz.Code(0x2E, false) == 8 && Quartz.Code(0x1D, false) == 55 && Quartz.Code(0x4B, true) == 123 && Quartz.Code(0x7E, false) == -1);
            t("long serial numbers", MacMonitors.Serials("x \"ProductAttributes\"={\"ManufacturerID\"=\"DEL\",\"SerialNumber\"=809713484,\"AlphanumericSerialNumber\"=\"7B-X1 Y3\",\"ProductName\"=\"DELL U3223QE\"} y")[809713484] == "7BX1Y3");
            q.PutText("héllo from the Mac"); t("clipboard changes are noticed", q.ClipChanged()); t("and not twice", !q.ClipChanged()); t("clipboard text", q.GetText() == "héllo from the Mac");
            List<Mon> l = q.Monitors.List(); foreach (Mon m in l) Console.WriteLine("     monitor " + m.Serial + " " + m.Bounds); t("screens are found", l.Count > 0);
            Console.WriteLine("     may use the keyboard and mouse: " + (q.Trouble == "")); q.MoveTo(200, 150); Thread.Sleep(300); Point p = q.At(); Console.WriteLine("     pointer " + p); if (q.Trouble == "") { t("the pointer moves", p == new Point(200, 150)); q.MoveTo(-500, 99999); Thread.Sleep(300); p = q.At(); t("and stays on the screen", p.X >= 0 && l.Exists(delegate(Mon m) { return m.Bounds.Contains(p); })); }
            return bad;
        }
    }
}
