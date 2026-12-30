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
        public static ulong Flag(int k) { return k == 56 || k == 60 ? 0x20000UL : k == 59 || k == 62 ? 0x40000UL : k == 58 || k == 61 ? 0x80000UL : k == 55 || k == 54 ? 0x100000UL : 0; }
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

        // ---- clipboard

        [DllImport("/usr/lib/libobjc.A.dylib")] static extern IntPtr objc_getClass(string n); [DllImport("/usr/lib/libobjc.A.dylib")] static extern IntPtr sel_registerName(string n); [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] static extern IntPtr Msg0(IntPtr o, IntPtr s); [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] static extern IntPtr Msg1(IntPtr o, IntPtr s, IntPtr a); [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] static extern IntPtr MsgS(IntPtr o, IntPtr s, [MarshalAs(UnmanagedType.LPUTF8Str)] string a);
        [DllImport("/usr/lib/libSystem.dylib")] static extern IntPtr dlopen(string p, int f); static readonly IntPtr kit = dlopen("/System/Library/Frameworks/AppKit.framework/AppKit", 2);
        static IntPtr Board() { return Msg0(objc_getClass("NSPasteboard"), sel_registerName("generalPasteboard")); }
        static bool Has(string type) { IntPtr t = MsgS(objc_getClass("NSString"), sel_registerName("stringWithUTF8String:"), type), types = Msg0(Board(), sel_registerName("types")); return types != IntPtr.Zero && ((long)Msg1(types, sel_registerName("containsObject:"), t) & 0xFF) != 0; }
        public bool ClipChanged() { long n = (long)Msg0(Board(), sel_registerName("changeCount")); if (n == seen) return false; seen = n; return !Has("org.nspasteboard.ConcealedType") && !Has("org.nspasteboard.TransientType"); }
        static readonly Encoding utf = new UTF8Encoding(false);
        static ProcessStartInfo Pb(string exe) { ProcessStartInfo i = new ProcessStartInfo(exe); i.UseShellExecute = false; i.Environment["LANG"] = "en_US.UTF-8"; i.Environment["LC_ALL"] = "en_US.UTF-8"; return i; }
        public string GetText() { ProcessStartInfo i = Pb("/usr/bin/pbpaste"); i.RedirectStandardOutput = true; i.StandardOutputEncoding = utf; using (Process p = Process.Start(i)) { string s = p.StandardOutput.ReadToEnd(); p.WaitForExit(3000); return s; } }
        public bool PutText(string s) { ProcessStartInfo i = Pb("/usr/bin/pbcopy"); i.RedirectStandardInput = true; using (Process p = Process.Start(i)) { byte[] b = utf.GetBytes(s); p.StandardInput.BaseStream.Write(b, 0, b.Length); p.StandardInput.Close(); p.WaitForExit(3000); return p.ExitCode == 0; } }
        [DllImport("/usr/lib/libobjc.A.dylib")] static extern IntPtr objc_autoreleasePoolPush(); [DllImport("/usr/lib/libobjc.A.dylib")] static extern void objc_autoreleasePoolPop(IntPtr p);
        static IntPtr Ns(string s) { return MsgS(objc_getClass("NSString"), sel_registerName("stringWithUTF8String:"), s); }
        static byte[] Bytes(string type) { IntPtr d = Msg1(Board(), sel_registerName("dataForType:"), Ns(type)); if (d == IntPtr.Zero) return null; long n = (long)Msg0(d, sel_registerName("length")); if (n <= 0 || n > 200 << 20) return null; byte[] b = new byte[n]; Marshal.Copy(Msg0(d, sel_registerName("bytes")), b, 0, (int)n); return b; }
        // Some programs only offer a picture as TIFF, which sips turns into PNG.
        public byte[] GetPng()
        {
            IntPtr pool = objc_autoreleasePoolPush(); try { byte[] b = Bytes("public.png"); if (b != null) return b; b = Bytes("public.tiff"); if (b == null) return null; string f = Path.Combine(Path.GetTempPath(), "deskflip-" + Guid.NewGuid().ToString("N")); try { File.WriteAllBytes(f + ".tiff", b); Program.Private(f + ".tiff"); return Sh.Try("/usr/bin/sips", "-s format png \"" + f + ".tiff\" --out \"" + f + ".png\"") != null && File.Exists(f + ".png") ? File.ReadAllBytes(f + ".png") : null; } finally { File.Delete(f + ".tiff"); File.Delete(f + ".png"); } }
            finally { objc_autoreleasePoolPop(pool); }
        }
        public string[] GetFiles()
        {
            IntPtr pool = objc_autoreleasePoolPush(); try { IntPtr a = Msg1(Board(), sel_registerName("propertyListForType:"), Ns("NSFilenamesPboardType")); if (a == IntPtr.Zero) return null; long n = (long)Msg0(a, sel_registerName("count")); List<string> l = new List<string>(); for (long i = 0; i < n && i < 5000; i++) { string p = Marshal.PtrToStringUTF8(Msg0(Msg1(a, sel_registerName("objectAtIndex:"), (IntPtr)i), sel_registerName("UTF8String"))); if (File.Exists(p) || Directory.Exists(p)) l.Add(p); } return l.Count == 0 ? null : l.ToArray(); }
            finally { objc_autoreleasePoolPop(pool); }
        }
        public bool PutPng(byte[] b) { string f = Path.Combine(Path.GetTempPath(), "deskflip-clip.png"); File.WriteAllBytes(f, b); Program.Private(f); return Script("set the clipboard to (read (POSIX file \"" + f + "\") as «class PNGf»)"); }
        [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] static extern IntPtr Msg2(IntPtr o, IntPtr s, IntPtr a, IntPtr b);
        public bool PutFiles(string[] f)
        {
            IntPtr pool = objc_autoreleasePoolPush(); try { IntPtr l = Msg0(objc_getClass("NSMutableArray"), sel_registerName("array")), t = Ns("NSFilenamesPboardType"); foreach (string p in f) Msg1(l, sel_registerName("addObject:"), Ns(p)); IntPtr ts = Msg1(objc_getClass("NSArray"), sel_registerName("arrayWithObject:"), t); Msg2(Board(), sel_registerName("declareTypes:owner:"), ts, IntPtr.Zero); return f.Length > 0 && ((long)Msg2(Board(), sel_registerName("setPropertyList:forType:"), l, t) & 0xFF) != 0; }
            finally { objc_autoreleasePoolPop(pool); }
        }
        static bool Script(string s) { return Sh.Try("/usr/bin/osascript", "-", s) != null; }

        public void Say(string t, string d) { Script("display notification \"" + Q(d) + "\" with title \"" + Q(t) + "\""); } static string Q(string s) { return s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", " "); }
        public bool Locked { get { return false; } }
        public void Awake() { Sh.Try("/usr/bin/caffeinate", "-u -t 1"); }
        public void Power(string w) { if (w == "lock") Sh.Try("/usr/bin/pmset", "displaysleepnow"); else if (w == "sleep") Sh.Try("/usr/bin/pmset", "sleepnow"); else if (w == "restart" || w == "off") Script("tell application \"System Events\" to " + (w == "off" ? "shut down" : "restart")); }
        public void Open(string u) { Sh.Try("/usr/bin/open", "\"" + u + "\""); }
        public string Macs() { List<string> l = new List<string>(); foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces()) if (n.Name.StartsWith("en") && n.OperationalStatus == OperationalStatus.Up) { string m = n.GetPhysicalAddress().ToString(); if (m.Length == 12) l.Add(m); } return string.Join(",", l.ToArray()); }
    }

    // Pictures of windows and screens. macOS asks for permission the first time: Privacy & Security, Screen Recording.
    class MacShots : IScreens
    {
        const string AS = "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices", CF = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation", ObjC = "/usr/lib/libobjc.A.dylib";
        [DllImport(AS)] static extern IntPtr CGWindowListCopyWindowInfo(uint option, uint rel); [DllImport(AS)] static extern IntPtr CGWindowListCreateImage(Cg.R r, uint option, uint id, uint how); [DllImport(AS)] static extern nint CGImageGetWidth(IntPtr i); [DllImport(AS)] static extern nint CGImageGetHeight(IntPtr i); [DllImport(AS)] static extern nint CGImageGetBytesPerRow(IntPtr i); [DllImport(AS)] static extern nint CGImageGetBitsPerPixel(IntPtr i); [DllImport(AS)] static extern IntPtr CGImageGetDataProvider(IntPtr i); [DllImport(AS)] static extern IntPtr CGDataProviderCopyData(IntPtr p);
        [DllImport(AS)] [return: MarshalAs(UnmanagedType.I1)] static extern bool CGPreflightScreenCaptureAccess(); [DllImport(AS)] [return: MarshalAs(UnmanagedType.I1)] static extern bool CGRequestScreenCaptureAccess(); [DllImport(CF)] static extern IntPtr CFDataGetBytePtr(IntPtr d); [DllImport(CF)] static extern nint CFDataGetLength(IntPtr d);
        [DllImport(ObjC)] static extern IntPtr sel_registerName(string n); [DllImport(ObjC)] static extern IntPtr objc_getClass(string n); [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern IntPtr M0(IntPtr o, IntPtr s); [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern IntPtr M1(IntPtr o, IntPtr s, IntPtr a); [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern IntPtr MS(IntPtr o, IntPtr s, [MarshalAs(UnmanagedType.LPUTF8Str)] string a); [DllImport(ObjC)] static extern IntPtr objc_autoreleasePoolPush(); [DllImport(ObjC)] static extern void objc_autoreleasePoolPop(IntPtr p);
        static IntPtr Get(IntPtr d, string k) { return M1(d, sel_registerName("objectForKey:"), MS(objc_getClass("NSString"), sel_registerName("stringWithUTF8String:"), k)); } static long Num(IntPtr n) { return n == IntPtr.Zero ? 0 : (long)M0(n, sel_registerName("longLongValue")); } static string Str(IntPtr s) { return s == IntPtr.Zero ? "" : Marshal.PtrToStringUTF8(M0(s, sel_registerName("UTF8String"))) ?? ""; }
        bool asked; public string Cant { get { if (CGPreflightScreenCaptureAccess()) return ""; if (!asked) { asked = true; CGRequestScreenCaptureAccess(); } return "On the Mac, turn DeskFlip on in Privacy & Security, Screen Recording, then start it again."; } }
        class Own { public Win W; public long Pid; public string Name = ""; } List<Own> seen = new List<Own>(); DateTime at;
        List<Own> All()
        {
            lock (this)
            {
                if ((DateTime.UtcNow - at).TotalMilliseconds < 200) return seen; List<Own> l = new List<Own>(); IntPtr pool = objc_autoreleasePoolPush(), a = CGWindowListCopyWindowInfo(17, 0);
                try
                {
                    long n = a == IntPtr.Zero ? 0 : (long)M0(a, sel_registerName("count")); for (long i = 0; i < n && l.Count < 150; i++)
                    {
                        IntPtr d = M1(a, sel_registerName("objectAtIndex:"), (IntPtr)i), b = Get(d, "kCGWindowBounds"); if (Num(Get(d, "kCGWindowLayer")) != 0 || b == IntPtr.Zero) continue; Own o = new Own(); o.W = new Win(); o.W.Id = Num(Get(d, "kCGWindowNumber")); o.Pid = Num(Get(d, "kCGWindowOwnerPID")); o.Name = Str(Get(d, "kCGWindowName")); string app = Str(Get(d, "kCGWindowOwnerName"));
                        o.W.Title = o.Name == "" ? app : o.Name + " - " + app; o.W.At = new Rectangle((int)Num(Get(b, "X")), (int)Num(Get(b, "Y")), (int)Num(Get(b, "Width")), (int)Num(Get(b, "Height"))); if (o.W.At.Width >= 60 && o.W.At.Height >= 40) l.Add(o);
                    }
                }
                finally { if (a != IntPtr.Zero) Cg.CFRelease(a); objc_autoreleasePoolPop(pool); } at = DateTime.UtcNow; return seen = l;
            }
        }
        public List<Win> Windows() { return All().ConvertAll<Win>(delegate(Own o) { return o.W; }); }
        public Rectangle Where(long id) { if (id < 0) { List<Mon> m = Program.Desktop().Monitors.List(); return -id <= m.Count ? m[(int)-id - 1].Bounds : Rectangle.Empty; } Own w = All().Find(delegate(Own o) { return o.W.Id == id; }); return w == null ? Rectangle.Empty : w.W.At; }
        public uint[] Shoot(long id, out int w, out int h)
        {
            w = h = 0; Rectangle r = Where(id); if (r.IsEmpty) return null; IntPtr i = id < 0 ? CGWindowListCreateImage(new Cg.R { X = r.X, Y = r.Y, W = r.Width, H = r.Height }, 1, 0, 16) : CGWindowListCreateImage(new Cg.R { X = double.PositiveInfinity, Y = double.PositiveInfinity, W = 0, H = 0 }, 8, (uint)id, 17); if (i == IntPtr.Zero) return null; IntPtr d = IntPtr.Zero;
            try { int iw = (int)CGImageGetWidth(i), ih = (int)CGImageGetHeight(i), line = (int)CGImageGetBytesPerRow(i); if (iw < 1 || ih < 1 || CGImageGetBitsPerPixel(i) != 32) return null; d = CGDataProviderCopyData(CGImageGetDataProvider(i)); if (d == IntPtr.Zero || CFDataGetLength(d) < (long)line * (ih - 1) + iw * 4) return null; IntPtr p = CFDataGetBytePtr(d); uint[] o = new uint[iw * ih]; int[] row = new int[iw]; for (int y = 0; y < ih; y++) { Marshal.Copy(p + y * line, row, 0, iw); Buffer.BlockCopy(row, 0, o, y * iw * 4, iw * 4); } for (int k = 0; k < o.Length; k++) o[k] |= 0xFF000000; w = iw; h = ih; return o; }
            finally { if (d != IntPtr.Zero) Cg.CFRelease(d); Cg.CFRelease(i); }
        }
        static string Q(string s) { return s.Replace("\\", "\\\\").Replace("\"", "\\\""); }
        void Tell(long id, string what) { Own o = All().Find(delegate(Own q) { return q.W.Id == id; }); if (o == null) return; string name = o.Name == "" ? "window 1" : "(first window whose name is \"" + Q(o.Name) + "\")"; ThreadPool.QueueUserWorkItem(delegate { Sh.Try("/usr/bin/osascript", "-", "tell application \"System Events\" to tell (first process whose unix id is " + o.Pid + ")\n" + what.Replace("WINDOW", name) + "\nend tell"); }); }
        public void Raise(long id) { Tell(id, "perform action \"AXRaise\" of WINDOW\nset frontmost to true"); } public void Size(long id, int w, int h) { Tell(id, "set size of WINDOW to {" + w + ", " + h + "}"); } public void Close(long id) { Tell(id, "click (first button of WINDOW whose subrole is \"AXCloseButton\")"); }
        public bool Bar(long id, int x, int y) { return y < 28 && x > 80; }
    }

    // This Mac's own keyboard and mouse. macOS shows us every event first, and we keep the ones meant for another PC.
    class Tap : IWatch
    {
        const string AS = "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices", CF = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation"; delegate IntPtr Back(IntPtr proxy, uint type, IntPtr e, IntPtr info);
        [DllImport(AS)] static extern IntPtr CGEventTapCreate(uint tap, uint place, uint options, ulong mask, Back f, IntPtr info); [DllImport(AS)] static extern void CGEventTapEnable(IntPtr t, [MarshalAs(UnmanagedType.I1)] bool on); [DllImport(AS)] static extern long CGEventGetIntegerValueField(IntPtr e, int f); [DllImport(AS)] static extern ulong CGEventGetFlags(IntPtr e); [DllImport(AS)] static extern int CGAssociateMouseAndMouseCursorPosition(int on);
        [DllImport(CF)] static extern IntPtr CFMachPortCreateRunLoopSource(IntPtr a, IntPtr p, long o); [DllImport(CF)] static extern IntPtr CFRunLoopGetCurrent(); [DllImport(CF)] static extern void CFRunLoopAddSource(IntPtr l, IntPtr s, IntPtr mode); [DllImport(CF)] static extern void CFRunLoopRun(); [DllImport(CF)] static extern IntPtr CFStringCreateWithCString(IntPtr a, [MarshalAs(UnmanagedType.LPUTF8Str)] string s, uint enc);
        static Back keep; IHands to; IntPtr tap; volatile bool have; Point last; int held; readonly HashSet<int> mods = new HashSet<int>(); static readonly Dictionary<int, int> scans = Scans();
        // Quartz.Code backwards, Ctrl and Command swap included. Extended keys are marked with 256.
        static Dictionary<int, int> Scans() { Dictionary<int, int> d = new Dictionary<int, int>(); for (int e = 0; e < 2; e++) for (int s = 1; s < 0x60; s++) { int k = Quartz.Code((ushort)s, e == 1); if (k >= 0 && !d.ContainsKey(k)) d[k] = s | e << 8; } return d; }
        public bool Start(IHands h)
        {
            to = h; keep = On; ManualResetEvent up = new ManualResetEvent(false); Thread t = new Thread(delegate()
            {
                tap = CGEventTapCreate(0, 0, 0, 0x0E401CFEUL, keep, IntPtr.Zero); up.Set(); if (tap == IntPtr.Zero) return; IntPtr s = CFMachPortCreateRunLoopSource(IntPtr.Zero, tap, 0); CFRunLoopAddSource(CFRunLoopGetCurrent(), s, CFStringCreateWithCString(IntPtr.Zero, "kCFRunLoopDefaultMode", 0x08000100)); CGEventTapEnable(tap, true); CFRunLoopRun();
            }); t.IsBackground = true; t.Name = "hands"; t.Start(); up.WaitOne(5000); return tap != IntPtr.Zero;
        }
        public void Grab(bool on) { if (on == have) return; lock (mods) mods.Clear(); have = on; CGAssociateMouseAndMouseCursorPosition(on ? 0 : 1); }
        IntPtr On(IntPtr proxy, uint type, IntPtr e, IntPtr info)
        {
            try { return Eat(type, e) ? IntPtr.Zero : e; } catch (Exception x) { Log.Write("Keyboard: " + x.Message); return e; }
        }
        bool Eat(uint type, IntPtr e)
        {
            if (type > 40) { CGEventTapEnable(tap, true); return false; }      // macOS switches a slow listener off; carry on
            if (type == 5 || type == 6 || type == 7 || type == 27)
            {
                if (have) { to.Away((int)CGEventGetIntegerValueField(e, 4), (int)CGEventGetIntegerValueField(e, 5)); return true; } Cg.P q = Cg.CGEventGetLocation(e); Point p = new Point((int)q.X, (int)q.Y), was = last; last = p; return to.Moved(was, p, held > 0);
            }
            if (type <= 4 || type == 25 || type == 26)
            {
                bool down = type == 1 || type == 3 || type == 25; if (!have) { held = Math.Max(0, held + (down ? 1 : -1)); return false; } int b = (int)CGEventGetIntegerValueField(e, 3); uint f = type <= 2 ? 2u : type <= 4 ? 8u : b == 2 ? 32u : 128u; to.Button(down ? f : f * 2, b == 4 ? 2u : b == 3 ? 1u : 0); return true;
            }
            if (type == 22) { if (!have) return false; int y = (int)CGEventGetIntegerValueField(e, 96), x = (int)CGEventGetIntegerValueField(e, 97); if (y != 0) to.Wheel(y * 4, false); if (x != 0) to.Wheel(-x * 4, true); return true; }
            int k = (int)CGEventGetIntegerValueField(e, 9), s; if (!scans.TryGetValue(k, out s)) return have; bool ext = s > 255; s &= 255; ulong m = CGEventGetFlags(e);
            if (type == 12)
            {
                if (!have) return false; ulong flag = Quartz.Flag(k); if (k == 57) { to.Key(0x14, (ushort)s, false, false); to.Key(0x14, (ushort)s, false, true); return true; } bool on; lock (mods) { on = (m & flag) != 0 && !mods.Contains(k); if (on) mods.Add(k); else if (!mods.Remove(k)) return true; } to.Key(Keys_.Vk(s, ext), (ushort)s, ext, !on); return true;
            }
            bool up = type == 11; int hot = (m & 0xC0000) == 0xC0000 && (m & 0x120000) == 0 ? LiteEngine.HotOf(s, ext) : -1; if (hot >= 0) { if (!up) to.Hot(hot); return true; }
            if (!have) return false; to.Key(Keys_.Vk(s, ext), (ushort)s, ext, up); return true;
        }
    }

    static partial class Program
    {
        class Ears : IHands
        {
            public readonly List<string> L = new List<string>(); public bool Moved(Point a, Point b, bool h) { return false; } void Add(string s) { lock (L) L.Add(s); } public void Away(int x, int y) { Add("m " + x + " " + y); } public void Key(ushort v, ushort s, bool e, bool up) { Add("k " + v + " " + s + (e ? "e" : "") + (up ? " up" : " down")); } public void Button(uint f, uint d) { Add("b " + f); } public void Wheel(int by, bool a) { Add("w " + by); } public void Hot(int c) { Add("hot " + c); }
            public bool Has(string s) { lock (L) return L.Contains(s); } public override string ToString() { lock (L) return string.Join(", ", L.ToArray()); }
        }
        static void Introduce(string[] a) { }
        const string OsName = "Mac", StartIt = "launchctl load -w ~/Library/LaunchAgents/deskflip.plist"; static IDesktop one; public static IScreens Shots() { return new MacShots(); } public const string Asset = "DeskFlip-mac.zip";
        // macOS ties its permissions to the exact program, so a new one has to be allowed again. That's for a person to start, not a timer.
        public const bool SwapsQuietly = false;
        public static string Swap(string dir) { string app = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..")), n = Path.Combine(dir, "DeskFlip-mac", RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "DeskFlip-arm64.app" : "DeskFlip-x64.app"); if (!app.EndsWith(".app") || !Directory.Exists(n)) return "That download isn't what it should be."; if (Directory.Exists(app + ".old")) Directory.Delete(app + ".old", true); Directory.Move(app, app + ".old"); if (Sh.Try("/bin/cp", "-R \"" + n + "\" \"" + app + "\"") == null) { if (Directory.Exists(app)) Directory.Delete(app, true); Directory.Move(app + ".old", app); return "It couldn't be put in place, so the old one is back."; } Directory.Delete(app + ".old", true); Directory.Delete(dir, true); return ""; }
        public static string Restart() { Sh.Try("/bin/launchctl", "kickstart -k gui/" + getuid() + "/deskflip"); return "Restarted. If the mouse stops working here, turn DeskFlip off and on again under Privacy & Security, Accessibility."; } [DllImport("libc")] static extern uint getuid();
        public static IWatch Watch() { return new Tap(); } public static IDesktop Desktop() { return one ?? (one = new Quartz()); } public static void Ready(Config c) { Quartz.Swap = c.CtrlIsCmd; }
        static int SelfTest()
        {
            int bad = 0; Action<string, bool> t = delegate(string n, bool ok) { Console.WriteLine((ok ? "ok   " : "FAIL ") + n); if (!ok) bad++; }; Quartz q = (Quartz)Desktop();
            t("every key has its own place", Quartz.Code(0x1E, false) == 0 && Quartz.Code(0x2E, false) == 8 && Quartz.Code(0x1D, false) == 55 && Quartz.Code(0x4B, true) == 123 && Quartz.Code(0x7E, false) == -1);
            t("long serial numbers", MacMonitors.Serials("x \"ProductAttributes\"={\"ManufacturerID\"=\"DEL\",\"SerialNumber\"=809713484,\"AlphanumericSerialNumber\"=\"7B-X1 Y3\",\"ProductName\"=\"DELL U3223QE\"} y")[809713484] == "7BX1Y3");
            q.PutText("héllo from the Mac"); t("clipboard changes are noticed", q.ClipChanged()); t("and not twice", !q.ClipChanged()); t("clipboard text", q.GetText() == "héllo from the Mac");
            List<Mon> l = q.Monitors.List(); foreach (Mon m in l) Console.WriteLine("     monitor " + m.Serial + " " + m.Bounds); t("screens are found", l.Count > 0);
            Console.WriteLine("     may use the keyboard and mouse: " + (q.Trouble == "")); q.MoveTo(200, 150); Thread.Sleep(300); Point p = q.At(); Console.WriteLine("     pointer " + p); if (q.Trouble == "") { t("the pointer moves", p == new Point(200, 150)); q.MoveTo(-500, 99999); Thread.Sleep(300); p = q.At(); t("and stays on the screen", p.X >= 0 && l.Exists(delegate(Mon m) { return m.Bounds.Contains(p); })); }
            // What's copied here, as another PC would get it.
            t("where the keys are", KeyCheck.Ok()); string dir = Path.Combine(Path.GetTempPath(), "deskflip-test " + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir); string one = Path.Combine(dir, "héllo one.txt"), two = Path.Combine(dir, "two.bin"); File.WriteAllText(one, "1"); File.WriteAllText(two, "2");
            t("files are put on the clipboard", q.PutFiles(new string[] { one, two })); string[] got = q.GetFiles(); t("and read back, all of them", got != null && got.Length == 2 && got[0].Normalize() == one.Normalize() && got[1] == two); t("and Finder's own way of saying it", (Sh.Try("/usr/bin/osascript", "-", "return (the clipboard as «class furl») as text") ?? "").Contains("one.txt"));
            byte[] png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="); q.PutPng(png); byte[] pic = q.GetPng(); t("pictures too", pic != null && pic.Length > 40 && pic[1] == 'P' && pic[2] == 'N'); Directory.Delete(dir, true);
            string can = Shots().Cant; Console.WriteLine("     may see the screen: " + (can == "")); if (can == "") { int sw, sh; uint[] pic2 = Shots().Shoot(-1, out sw, out sh); t("a picture of the screen, " + sw + "x" + sh, pic2 != null && pic2.Length == sw * sh && l[0].Bounds.Width == sw); List<Win> ws = Shots().Windows(); foreach (Win w0 in ws) Console.WriteLine("     window " + w0.Id + " " + w0.Title + " " + w0.At); if (ws.Count > 0) { pic2 = Shots().Shoot(ws[0].Id, out sw, out sh); t("and of a window, " + sw + "x" + sh, pic2 != null && sw == ws[0].At.Width); } }
            if (q.Trouble == "")
            {
                Ears ears = new Ears(); Tap w = new Tap(); t("this keyboard can be watched", w.Start(ears)); w.Grab(true); Thread.Sleep(300); q.Key(0, 0x23, false, false); q.Key(0, 0x23, false, true); q.Key(0, 0x4B, true, false); q.Key(0, 0x4B, true, true); q.Button(2, 0); q.Button(4, 0); q.Wheel(120, false); q.Key(0, 0x1D, false, false); q.Key(0, 0x2E, false, false); q.Key(0, 0x2E, false, true); q.Key(0, 0x1D, false, true); Thread.Sleep(600); Console.WriteLine("     heard " + ears);
                t("keys go to the other PC", ears.Has("k 72 35 down") && ears.Has("k 72 35 up")); t("arrows too", ears.Has("k 37 75e down")); t("clicks and scrolling", ears.Has("b 2") && ears.Has("b 4") && ears.Has("w 120")); t("Command arrives as Ctrl", ears.Has("k 162 29 down") && ears.Has("k 67 46 down") && ears.Has("k 162 29 up"));
                w.Grab(false); lock (ears.L) ears.L.Clear(); q.Key(0, 0x23, false, false); q.Key(0, 0x23, false, true); q.Key(0, 0x5B, true, false); q.Key(0, 0x38, false, false); q.Key(0, 0x03, false, false); q.Key(0, 0x03, false, true); q.Key(0, 0x38, false, true); q.Key(0, 0x5B, true, true); Thread.Sleep(600); Console.WriteLine("     heard " + ears); t("nothing once it's back here, but the shortcut", ears.L.Count == 1 && ears.Has("hot 2"));
            }
            return bad;
        }
    }
}
