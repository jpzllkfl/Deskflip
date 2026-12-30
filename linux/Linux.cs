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
                else l = Parse(Sh.Try("xrandr", "--verbose") ?? "", edid);
                l.Sort(delegate(Mon a, Mon b) { int c = a.Bounds.Left.CompareTo(b.Bounds.Left); return c != 0 ? c : a.Bounds.Top.CompareTo(b.Bounds.Top); }); last = l; at = DateTime.UtcNow; return new List<Mon>(l);
            }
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
        string Which(Mon m) { string e; lock (gate) return edid.TryGetValue(m.Serial, out e) ? "--edid " + e : "--sn " + m.Serial; }
        public bool Get(Mon m, byte what, out int now, out int max)
        {
            now = max = 0; string o; lock (this) o = Sh.Try("ddcutil", Which(m) + " getvcp " + what.ToString("x2") + " --terse"); if (o == null) return false;
            foreach (string s in o.Split('\n')) { string[] p = s.Trim().Split(' '); if (p.Length < 4 || p[0] != "VCP") continue; if (p[2] == "SNC") { now = Convert.ToInt32(p[3].TrimStart('x'), 16); return true; } if (p[2] == "C" && p.Length > 4) return int.TryParse(p[3], out now) && int.TryParse(p[4], out max); if (p[2] == "CNC" && p.Length > 6) { now = Convert.ToInt32(p[6].TrimStart('x'), 16); return true; } } return false;
        }
        public bool Set(Mon m, byte what, int to) { lock (this) return Sh.Try("ddcutil", Which(m) + " setvcp " + what.ToString("x2") + " " + to + " --noverify") != null; }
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
            if (Environment.GetEnvironmentVariable("XDG_SESSION_TYPE") == "wayland") trouble = "This is a Wayland session. Monitors will switch, but the keyboard and mouse need an X11 session for now."; if (!Sh.Has("xclip")) trouble += " Install xclip to share the clipboard.";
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
        public string[] GetFiles() { if (!kinds.Contains("text/uri-list")) return null; List<string> l = new List<string>(); foreach (string s in (Sh.Try("xclip", "-selection clipboard -o -t text/uri-list") ?? "").Split('\n')) { Uri u; if (Uri.TryCreate(s.Trim(), UriKind.Absolute, out u) && u.IsFile) { string p = Uri.UnescapeDataString(u.AbsolutePath); if (File.Exists(p) || Directory.Exists(p)) l.Add(p); } } return l.ToArray(); }
        // xclip stays behind to answer pastes, so it can't be waited for.
        static bool Put(byte[] b, string kind) { try { ProcessStartInfo i = new ProcessStartInfo("xclip", "-selection clipboard -i" + kind); i.UseShellExecute = false; i.RedirectStandardInput = true; Process p = Process.Start(i); p.StandardInput.BaseStream.Write(b, 0, b.Length); p.StandardInput.Close(); return true; } catch (Exception e) { Log.Write("Clipboard: " + e.Message); return false; } }
        public bool PutText(string s) { return Put(new UTF8Encoding(false).GetBytes(s), ""); } public bool PutPng(byte[] b) { return Put(b, " -t image/png"); }
        public bool PutFiles(string[] f) { StringBuilder b = new StringBuilder(); foreach (string p in f) b.Append(new Uri("file://" + Uri.EscapeUriString(p).Replace("#", "%23").Replace("?", "%3F")).AbsoluteUri).Append("\r\n"); return Put(Encoding.UTF8.GetBytes(b.ToString()), " -t text/uri-list"); }
        // Windows' extended keys, by their second byte, and where Linux keeps them.
        static readonly Dictionary<int, int> ext = new Dictionary<int, int> { { 0x1C, 96 }, { 0x1D, 97 }, { 0x35, 98 }, { 0x37, 99 }, { 0x38, 100 }, { 0x47, 102 }, { 0x48, 103 }, { 0x49, 104 }, { 0x4B, 105 }, { 0x4D, 106 }, { 0x4F, 107 }, { 0x50, 108 }, { 0x51, 109 }, { 0x52, 110 }, { 0x53, 111 }, { 0x5B, 125 }, { 0x5C, 126 }, { 0x5D, 127 }, { 0x20, 113 }, { 0x2E, 114 }, { 0x30, 115 }, { 0x22, 164 }, { 0x19, 163 }, { 0x10, 165 }, { 0x24, 166 }, { 0x45, 69 } };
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

    static partial class Program
    {
        const string OsName = "Linux", StartIt = "systemctl --user enable --now deskflip"; static IDesktop one; public static IDesktop Desktop() { return one ?? (one = new X11()); } public static void Ready(Config c) { }
        static int SelfTest() { X11 x = (X11)Desktop(); if (!x.Input) { Console.WriteLine(x.Trouble); return 1; } x.MoveTo(123, 77); Thread.Sleep(100); Console.WriteLine("pointer " + x.At()); return x.At() == new Point(123, 77) ? 0 : 1; }
    }
}
