// Linux on Wayland. There, no program may move the pointer, type or watch the keyboard through the desktop, and each desktop has its own way
// round that. The kernel underneath is the same for all of them: DeskFlip adds a keyboard and a mouse of its own (uinput), and reads the
// real ones (evdev). install.sh asks once for the permission that takes.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace DeskFlip
{
    static class Kernel
    {
        [DllImport("libc", SetLastError = true)] public static extern int open(string p, int f); [DllImport("libc")] public static extern int close(int f); [DllImport("libc", SetLastError = true)] public static extern IntPtr write(int f, byte[] b, IntPtr n); [DllImport("libc", SetLastError = true)] public static extern IntPtr read(int f, byte[] b, IntPtr n);
        [DllImport("libc", SetLastError = true)] public static extern int ioctl(int f, UIntPtr r, IntPtr v); [DllImport("libc", SetLastError = true)] public static extern int ioctl(int f, UIntPtr r, byte[] v);
        [DllImport("libc")] static extern int socket(int d, int t, int p); [DllImport("libc")] static extern int connect(int f, byte[] a, int n); [DllImport("libc")] public static extern uint getuid();
        public static bool Wayland { get { return Environment.GetEnvironmentVariable("XDG_SESSION_TYPE") == "wayland" || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")); } }
        // A local socket. An @ in front is Linux' way of one without a file.
        public static int Local(string path) { int f = socket(1, 1 | 0x80000, 0); if (f < 0) return -1; byte[] p = Encoding.UTF8.GetBytes(path), a = new byte[2 + p.Length + (path[0] == '@' ? 0 : 1)]; a[0] = 1; Buffer.BlockCopy(p, 0, a, 2, p.Length); if (path[0] == '@') a[2] = 0; if (p.Length > 107 || connect(f, a, a.Length) != 0) { close(f); return -1; } return f; }
        public static bool Send(int f, byte[] b) { return (long)write(f, b, (IntPtr)b.Length) == b.Length; }
    }

    // A keyboard or mouse that isn't there.
    class Pretend
    {
        readonly int f; readonly object gate = new object(); public bool Works { get { return f >= 0; } } public static string Why = "";
        public Pretend(string name, int[] keys, int[] rels, bool spot, short product)
        {
            f = Kernel.open("/dev/uinput", 0x801 | 0x80000); if (f < 0) { int e = Marshal.GetLastWin32Error(); Why = e == 13 ? "you aren't allowed to use /dev/uinput" : e == 2 ? "there's no /dev/uinput" : "error " + e + " opening /dev/uinput"; return; }
            Set(0x40045564, 0); Set(0x40045564, 1); foreach (int k in keys) Set(0x40045565, k); if (rels.Length > 0) { Set(0x40045564, 2); foreach (int r in rels) Set(0x40045566, r); }
            if (spot) { Set(0x40045564, 3); Set(0x4004556E, 0); foreach (short a in new short[] { 0, 1 }) { Set(0x40045567, a); byte[] b = new byte[28]; BitConverter.GetBytes(a).CopyTo(b, 0); BitConverter.GetBytes(65535).CopyTo(b, 12); Kernel.ioctl(f, (UIntPtr)0x401C5504, b); } }
            byte[] s = new byte[92]; s[0] = 6; BitConverter.GetBytes((short)0x4446).CopyTo(s, 2); BitConverter.GetBytes(product).CopyTo(s, 4); s[6] = 1; Encoding.ASCII.GetBytes(name).CopyTo(s, 8); if (Kernel.ioctl(f, (UIntPtr)0x405C5503, s) < 0 || Kernel.ioctl(f, (UIntPtr)0x5501, IntPtr.Zero) < 0) { Why = "the kernel didn't accept a new device"; Kernel.close(f); f = -1; }
        }
        void Set(uint r, int v) { Kernel.ioctl(f, (UIntPtr)r, (IntPtr)v); }
        // Threes: kind, code, value. Sent as one.
        public void Put(params int[] e) { byte[] b = new byte[(e.Length / 3 + 1) * 24]; for (int i = 0; i < e.Length / 3; i++) { BitConverter.GetBytes((short)e[i * 3]).CopyTo(b, i * 24 + 16); BitConverter.GetBytes((short)e[i * 3 + 1]).CopyTo(b, i * 24 + 18); BitConverter.GetBytes(e[i * 3 + 2]).CopyTo(b, i * 24 + 20); } lock (gate) if (f >= 0) Kernel.Send(f, b); }
        public void End() { lock (gate) if (f >= 0) { Kernel.ioctl(f, (UIntPtr)0x5502, IntPtr.Zero); Kernel.close(f); } }
    }

    class WaylandDesktop : IDesktop
    {
        readonly X11 rest = new X11(); readonly LinuxMonitors mons = new LinuxMonitors(); readonly Pretend keyboard, mouse; readonly HashSet<int> keys = new HashSet<int>(), buttons = new HashSet<int>(); Point at; int wheel, side; bool placed;
        public WaylandDesktop()
        {
            List<int> k = new List<int>(); for (int i = 1; i < 248; i++) k.Add(i); keyboard = new Pretend("DeskFlip keyboard", k.ToArray(), new int[0], false, 1);
            mouse = new Pretend("DeskFlip mouse", new int[] { 0x110, 0x111, 0x112, 0x113, 0x114 }, new int[] { 6, 8, 11, 12 }, true, 2); Home(); Thread.Sleep(300);      // the desktop needs a moment to notice them
        }
        void Home() { Rectangle a = All(); if (a.Width > 0) at = new Point(a.X + a.Width / 2, a.Y + a.Height / 2); }
        Rectangle All() { Rectangle a = Rectangle.Empty; foreach (Mon m in mons.List()) a = a.IsEmpty ? m.Bounds : Rectangle.Union(a, m.Bounds); return a; }
        public bool Input { get { return keyboard.Works && mouse.Works; } } public IMonitorControl Monitors { get { return mons; } } public string NoMonitors { get { return rest.NoMonitors; } }
        public string Trouble { get { string s = Input ? "" : "The keyboard and mouse won't work yet: " + Pretend.Why + ". Run install.sh again, then sign out and back in."; if (!Sh.Has("wl-copy")) s += (s == "" ? "" : " ") + "Install wl-clipboard to share the clipboard."; return s; } }
        public void Say(string t, string s) { rest.Say(t, s); } public void Open(string u) { rest.Open(u); } public void Power(string w) { rest.Power(w); } public bool Locked { get { return rest.Locked; } } public string Macs() { return rest.Macs(); }
        public void Awake() { if (Sh.Try("gdbus", "call --session --dest org.freedesktop.ScreenSaver --object-path /org/freedesktop/ScreenSaver --method org.freedesktop.ScreenSaver.SimulateUserActivity") == null) lock (keys) { mouse.Put(3, 0, X(at.X) ^ 1); mouse.Put(3, 0, X(at.X)); } }

        // ---- keys and mouse

        public void Key(ushort vk, ushort scan, bool e, bool up) { int k = X11.Code(vk, scan, e) - 8; if (k <= 0) return; lock (keys) { if (up) { if (!keys.Remove(k)) return; } else if (!keys.Add(k)) return; keyboard.Put(1, k, up ? 0 : 1); } }      // the desktop does its own repeating
        static bool Lit(string what) { try { foreach (string d in Directory.GetDirectories("/sys/class/leds")) if (d.EndsWith("::" + what) && File.ReadAllText(d + "/brightness").Trim() != "0") return true; } catch { } return false; }
        public void Locks(byte want) { lock (keys) { if (Lit("capslock") != ((want & 1) != 0)) Tap(58); if (Lit("numlock") != ((want & 2) != 0)) Tap(69); } }
        int tapAt; void Tap(int k) { if (unchecked(Environment.TickCount - tapAt) < 400) return; tapAt = Environment.TickCount; keyboard.Put(1, k, 1); keyboard.Put(1, k, 0); }
        int X(int x) { Rectangle a = all; return a.Width < 2 ? 0 : (int)Math.Round((Math.Max(a.Left, Math.Min(a.Right - 1, x)) - a.Left) * 65535.0 / a.Width); } int Y(int y) { Rectangle a = all; return a.Height < 2 ? 0 : (int)Math.Round((Math.Max(a.Top, Math.Min(a.Bottom - 1, y)) - a.Top) * 65535.0 / a.Height); }
        Rectangle all; int allAt;
        void Know() { if (all.IsEmpty || unchecked(Environment.TickCount - allAt) > 5000) { all = All(); allAt = Environment.TickCount; } }
        public Point At() { Point? p = Pointer.Where(); lock (keys) { if (p != null) at = p.Value; return at; } }
        public void MoveTo(int x, int y) { lock (keys) { Know(); at = new Point(all.IsEmpty ? x : Math.Max(all.Left, Math.Min(all.Right - 1, x)), all.IsEmpty ? y : Math.Max(all.Top, Math.Min(all.Bottom - 1, y))); if (!placed) { placed = true; mouse.Put(3, 0, X(at.X) ^ 1, 3, 1, Y(at.Y) ^ 1); } mouse.Put(3, 0, X(at.X), 3, 1, Y(at.Y)); Pointer.Moved(at); } }
        public bool AnyButton { get { lock (keys) return buttons.Count > 0; } }
        public void Button(uint flag, uint data) { int b = flag <= 4 ? 0x110 : flag <= 16 ? 0x111 : flag <= 64 ? 0x112 : data == 2 ? 0x114 : 0x113; bool down = flag == 2 || flag == 8 || flag == 32 || flag == 128; lock (keys) { if (down ? !buttons.Add(b) : !buttons.Remove(b)) return; mouse.Put(1, b, down ? 1 : 0); } }
        public void Wheel(int by, bool across) { lock (keys) { if (across) side += by; else wheel += by; int n = across ? side : wheel, t = n / 120; if (across) side -= t * 120; else wheel -= t * 120; if (t != 0) mouse.Put(2, across ? 12 : 11, by, 2, across ? 6 : 8, t); else mouse.Put(2, across ? 12 : 11, by); } }
        public void LetGo() { lock (keys) { foreach (int k in keys) keyboard.Put(1, k, 0); foreach (int b in buttons) mouse.Put(1, b, 0); keys.Clear(); buttons.Clear(); } }

        // ---- clipboard, through wl-clipboard

        string kinds = "";
        public bool ClipChanged() { if (!Sh.Has("wl-paste")) return false; kinds = Sh.Try("wl-paste", "-l") ?? ""; return kinds != "" && !kinds.Contains("x-kde-passwordManagerHint"); }
        public string GetText() { return kinds.Contains("text/plain") || kinds.Contains("UTF8_STRING") ? Sh.Try("wl-paste", "-n -t " + (kinds.Contains("text/plain;charset=utf-8") ? "text/plain;charset=utf-8" : kinds.Contains("UTF8_STRING") ? "UTF8_STRING" : "text/plain")) : null; }
        public byte[] GetPng() { if (!kinds.Contains("image/png")) return null; string f = Path.GetTempFileName(); try { return Sh.Try("sh", "-c \"wl-paste -t image/png > '" + f + "'\"") != null ? File.ReadAllBytes(f) : null; } finally { File.Delete(f); } }
        public string[] GetFiles() { return kinds.Contains("text/uri-list") ? X11.Paths(Sh.Try("wl-paste", "-n -t text/uri-list")) : null; }
        // It leaves a copy of itself behind to answer pastes, so what it prints mustn't be waited for.
        static bool Put(byte[] b, string kind) { string f = Path.GetTempFileName(); try { File.WriteAllBytes(f, b); return Sh.Try("sh", "-c \"wl-copy" + kind + " < '" + f + "' >/dev/null 2>&1\"") != null; } finally { File.Delete(f); } }
        public bool PutText(string s) { return Put(new UTF8Encoding(false).GetBytes(s), ""); } public bool PutPng(byte[] b) { return Put(b, " -t image/png"); } public bool PutFiles(string[] f) { return Put(Encoding.UTF8.GetBytes(X11.Uris(f)), " -t text/uri-list"); }
    }

    // Where the pointer is. Only the desktop knows, and only some of them tell.
    static class Pointer
    {
        static Point last; static volatile bool told; static string hypr; static bool began; static readonly object gate = new object();
        public static bool Known { get { return told || hypr != null; } }
        public static void Moved(Point p) { lock (gate) { last = p; } }
        public static Point? Where()
        {
            if (hypr != null) { string s = Hypr("cursorpos"); if (s != null) { string[] p = s.Split(','); int x, y; if (p.Length == 2 && int.TryParse(p[0].Trim(), out x) && int.TryParse(p[1].Trim(), out y)) return new Point(x, y); } }
            lock (gate) return told ? (Point?)last : null;
        }
        static string Hypr(string ask) { int f = Kernel.Local(hypr); if (f < 0) return null; try { if (!Kernel.Send(f, Encoding.ASCII.GetBytes(ask))) return null; byte[] b = new byte[4096]; int n = (int)Kernel.read(f, b, (IntPtr)b.Length); return n > 0 ? Encoding.UTF8.GetString(b, 0, n) : null; } finally { Kernel.close(f); } }
        public static void Begin()
        {
            lock (gate) { if (began) return; began = true; } string sig = Environment.GetEnvironmentVariable("HYPRLAND_INSTANCE_SIGNATURE"), run = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") ?? "/run/user/" + Kernel.getuid();
            if (!string.IsNullOrEmpty(sig)) foreach (string p in new string[] { run + "/hypr/" + sig + "/.socket.sock", "/tmp/hypr/" + sig + "/.socket.sock" }) if (File.Exists(p)) { hypr = p; return; }
            if (Plasma.Here) Plasma.Begin();
        }
        public static void Told(Point p) { if (!told) Log.Write("Plasma tells where the pointer is"); Moved(p); told = true; } public static void Lost() { told = false; }
    }

    // Just enough of D-Bus to be called with a word, and to call KWin.
    class Bus : IDisposable
    {
        readonly int f; uint serial = 1; readonly bool files;
        public Bus()
        {
            string a = Environment.GetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS") ?? "unix:path=/run/user/" + Kernel.getuid() + "/bus", path = null; foreach (string s in a.Split(';')[0].Replace("unix:", "").Split(',')) if (s.StartsWith("path=")) path = Uri.UnescapeDataString(s.Substring(5)); else if (s.StartsWith("abstract=")) path = "@" + Uri.UnescapeDataString(s.Substring(9));
            f = path == null ? -1 : Kernel.Local(path); if (f < 0) throw new IOException("no session bus"); StringBuilder hex = new StringBuilder(); foreach (char c in Kernel.getuid().ToString()) hex.Append(((int)c).ToString("x2")); Kernel.Send(f, Encoding.ASCII.GetBytes("\0AUTH EXTERNAL " + hex + "\r\n"));
            string r = ""; byte[] b = new byte[1]; while (!r.EndsWith("\n")) { if ((int)Kernel.read(f, b, (IntPtr)1) != 1) throw new IOException("the session bus hung up"); r += (char)b[0]; } if (!r.StartsWith("OK")) throw new IOException("the session bus said " + r.Trim()); Kernel.Send(f, Encoding.ASCII.GetBytes("NEGOTIATE_UNIX_FD\r\n")); r = ""; while (!r.EndsWith("\n")) { if ((int)Kernel.read(f, b, (IntPtr)1) != 1) throw new IOException("the session bus hung up"); r += (char)b[0]; } files = r.StartsWith("AGREE"); Kernel.Send(f, Encoding.ASCII.GetBytes("BEGIN\r\n"));
            Call("Hello", "", new byte[0]); Reply();
        }
        public class Out { public void Options(params KeyValuePair<string, bool>[] o) { Pad(4); long at = M.Position; U(0); Pad(8); long from = M.Position; foreach (KeyValuePair<string, bool> k in o) { Pad(8); S(k.Key); G("b"); U(k.Value ? 1u : 0); } long end = M.Position; M.Position = at; M.Write(BitConverter.GetBytes((uint)(end - from)), 0, 4); M.Position = end; } public readonly MemoryStream M = new MemoryStream(); public void Pad(int n) { while (M.Length % n != 0) M.WriteByte(0); } public void U(uint v) { Pad(4); M.Write(BitConverter.GetBytes(v), 0, 4); } public void S(string s) { byte[] b = Encoding.UTF8.GetBytes(s); U((uint)b.Length); M.Write(b, 0, b.Length); M.WriteByte(0); } public void G(string s) { M.WriteByte((byte)s.Length); foreach (char c in s) M.WriteByte((byte)c); M.WriteByte(0); } }
        void Message(byte type, byte[] body, Action<Out> fields, int give = -1)
        {
            Out h = new Out(); h.M.Write(new byte[] { (byte)'l', type, 0, 1 }, 0, 4); h.U((uint)body.Length); h.U(serial++); h.U(0); fields(h); byte[] x = h.M.ToArray(); BitConverter.GetBytes((uint)(x.Length - 16)).CopyTo(x, 12); int pad = (8 - x.Length % 8) % 8; byte[] all = new byte[x.Length + pad + body.Length]; x.CopyTo(all, 0); body.CopyTo(all, x.Length + pad); if (!(give >= 0 ? Give(all, give) : Kernel.Send(f, all))) throw new IOException("the session bus hung up");
        }
        static void Field(Out o, byte code, string sig, string v) { o.Pad(8); o.M.WriteByte(code); o.G(sig); if (sig == "g") o.G(v); else o.S(v); }
        void Call(string what, string sig, byte[] body) { Message(1, body, delegate(Out o) { Field(o, 1, "o", "/org/freedesktop/DBus"); Field(o, 2, "s", "org.freedesktop.DBus"); Field(o, 3, "s", what); Field(o, 6, "s", "org.freedesktop.DBus"); if (sig != "") Field(o, 8, "g", sig); }); }
        byte[] Take(int n) { byte[] b = new byte[n], c = new byte[n]; for (int i = 0; i < n;) { int k = (int)Kernel.read(f, c, (IntPtr)(n - i)); if (k <= 0) throw new IOException("the session bus hung up"); Buffer.BlockCopy(c, 0, b, i, k); i += k; } return b; }
        byte kind, flags; uint their, reply; string from, member = "", error = ""; byte[] said;
        void Read()
        {
            byte[] h = Take(16); kind = h[1]; flags = h[2]; int body = (int)BitConverter.ToUInt32(h, 4), n = (int)BitConverter.ToUInt32(h, 12); their = BitConverter.ToUInt32(h, 8); from = ""; if (h[0] != 'l' || body < 0 || n < 0 || body > 1 << 20 || n > 1 << 20) throw new IOException("the session bus made no sense");
            byte[] x = Take((n + 7) & ~7); for (int i = 0; i < n;) { i = (i + 7) & ~7; if (i + 4 > n) break; byte code = x[i]; int sl = x[i + 1]; string sig = Encoding.ASCII.GetString(x, i + 2, sl); i += 3 + sl; if (sig == "g") { i += x[i] + 2; continue; } i = (i + 3) & ~3; uint v = BitConverter.ToUInt32(x, i); i += 4; if (sig == "u") { if (code == 5) reply = v; continue; } if (code == 7) from = Encoding.UTF8.GetString(x, i, (int)v); else if (code == 3) member = Encoding.UTF8.GetString(x, i, (int)v); else if (code == 4) error = Encoding.UTF8.GetString(x, i, (int)v); i += (int)v + 1; } said = Take(body);
        }
        void Reply() { do Read(); while (kind != 2 && kind != 3); if (kind == 3) throw new IOException("the session bus refused"); }
        public bool Own(string name) { Out o = new Out(); o.S(name); o.U(4); Call("RequestName", "su", o.M.ToArray()); Reply(); return said.Length >= 4 && (BitConverter.ToUInt32(said, 0) == 1 || BitConverter.ToUInt32(said, 0) == 4); }
        // Waits to be called, and gives the word it was called with.
        public string Next(out string what)
        {
            while (true)
            {
                Read(); if (kind != 1) continue; uint n = their; string to = from; if ((flags & 1) == 0) Message(2, new byte[0], delegate(Out o) { Field(o, 6, "s", to); o.Pad(8); o.M.WriteByte(5); o.G("u"); o.U(n); });
                if (said.Length >= 5) { int k = (int)BitConverter.ToUInt32(said, 0); what = member; if (k >= 0 && k <= said.Length - 5) return Encoding.UTF8.GetString(said, 4, k); }
            }
        }
        // A file handed over with a message. It's closed here afterwards: the other side has its own.
        [DllImport("libc", SetLastError = true)] static extern IntPtr sendmsg(int f, IntPtr m, int flags);
        bool Give(byte[] b, int fd)
        {
            IntPtr d = Marshal.AllocHGlobal(b.Length), v = Marshal.AllocHGlobal(16), c = Marshal.AllocHGlobal(24), m = Marshal.AllocHGlobal(56); try
            {
                Marshal.Copy(b, 0, d, b.Length); Marshal.WriteIntPtr(v, 0, d); Marshal.WriteInt64(v, 8, b.Length); Marshal.WriteInt64(c, 0, 20); Marshal.WriteInt32(c, 8, 1); Marshal.WriteInt32(c, 12, 1); Marshal.WriteInt64(c, 16, 0); Marshal.WriteInt32(c, 16, fd);
                for (int i = 0; i < 56; i += 8) Marshal.WriteInt64(m, i, 0); Marshal.WriteIntPtr(m, 16, v); Marshal.WriteInt64(m, 24, 1); Marshal.WriteIntPtr(m, 32, c); Marshal.WriteInt64(m, 40, 24); return (long)sendmsg(f, m, 0) == b.Length;
            }
            finally { Kernel.close(fd); Marshal.FreeHGlobal(d); Marshal.FreeHGlobal(v); Marshal.FreeHGlobal(c); Marshal.FreeHGlobal(m); }
        }
        public static byte[] Words(params string[] s) { Out o = new Out(); foreach (string x in s) o.S(x); return o.M.ToArray(); }
        // Calls another program and waits for its answer.
        public byte[] Ask(string who, string path, string face, string what, string sig, byte[] body, int fd)
        {
            if (fd >= 0 && !files) { Kernel.close(fd); throw new IOException("this session bus can't pass files"); } uint n = serial; Message(1, body, delegate(Out o) { Field(o, 1, "o", path); Field(o, 2, "s", face); Field(o, 3, "s", what); Field(o, 6, "s", who); if (sig != "") Field(o, 8, "g", sig); if (fd >= 0) { o.Pad(8); o.M.WriteByte(9); o.G("u"); o.U(1); } }, fd);
            while (true) { Read(); if ((kind == 2 || kind == 3) && reply == n) break; } if (kind == 3) throw new InvalidOperationException_(error + (said.Length > 5 ? ": " + Encoding.UTF8.GetString(said, 4, Math.Min((int)BitConverter.ToUInt32(said, 0), said.Length - 5)) : "")); return said;
        }
        class InvalidOperationException_ : IOException { public InvalidOperationException_(string s) : base(s) { } }
        // Names with a value each, as KWin describes a picture.
        public static Dictionary<string, object> Map(byte[] b)
        {
            Dictionary<string, object> d = new Dictionary<string, object>(); if (b.Length < 4) return d; int end = Math.Min(b.Length, 8 + (int)BitConverter.ToUInt32(b, 0)), i = 8;
            while (i + 8 <= end) { i = (i + 7) & ~7; int n = (int)BitConverter.ToUInt32(b, i); string k = Encoding.UTF8.GetString(b, i + 4, n); i += 5 + n; int sl = b[i]; string g = Encoding.ASCII.GetString(b, i + 1, sl); i += 2 + sl; if (g == "s") { i = (i + 3) & ~3; n = (int)BitConverter.ToUInt32(b, i); d[k] = Encoding.UTF8.GetString(b, i + 4, n); i += 5 + n; } else if (g == "d") { i = (i + 7) & ~7; d[k] = BitConverter.ToDouble(b, i); i += 8; } else if (g == "u" || g == "i" || g == "b") { i = (i + 3) & ~3; d[k] = BitConverter.ToInt32(b, i); i += 4; } else break; } return d;
        }
        public static object Get(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) ? v : 0; }
        public void Dispose() { Kernel.close(f); }
    }

    // The real keyboards, mice and touchpads. Only listened to while they're used here; taken over while they're used on another PC.
    class WaylandWatch : IWatch
    {
        class Device { public int F; public string Path, Name; public bool Pad, Dead, Held; public int Wide = 1, Px, Py, Lx = -1, Ly = -1, Fingers, DownAt, Went, Roll; public bool Touch; public HashSet<int> Down = new HashSet<int>(); }
        IHands to; volatile bool want; readonly List<Device> all = new List<Device>(); readonly HashSet<int> mods = new HashSet<int>(); readonly object gate = new object(); Point last; bool known;
        static UIntPtr Rd(int nr, int len) { return (UIntPtr)(0x80004500u | (uint)len << 16 | (uint)nr); }
        static bool Has(byte[] b, int i) { return (b[i >> 3] >> (i & 7) & 1) != 0; }
        public bool Start(IHands h)
        {
            to = h; Pointer.Begin(); Find(); if (all.Count == 0) return false;
            Thread t = new Thread(delegate() { while (true) { Thread.Sleep(2500); try { Find(); } catch (Exception e) { Log.Write("Keyboards: " + e.Message); } } }); t.IsBackground = true; t.Start();
            Thread w = new Thread(Edge); w.IsBackground = true; w.Name = "hands"; w.Start(); return true;
        }
        void Find()
        {
            foreach (string p in Directory.GetFiles("/dev/input", "event*"))
            {
                lock (gate) { all.RemoveAll(delegate(Device q) { return q.Dead; }); if (all.Exists(delegate(Device q) { return q.Path == p; })) continue; }
                int f = Kernel.open(p, 0x80000); if (f < 0) continue; byte[] n = new byte[256], ev = new byte[8], key = new byte[96], rel = new byte[8], abs = new byte[8]; Kernel.ioctl(f, Rd(6, 256), n); Kernel.ioctl(f, Rd(0x20, 8), ev); Kernel.ioctl(f, Rd(0x21, 96), key); Kernel.ioctl(f, Rd(0x22, 8), rel); Kernel.ioctl(f, Rd(0x23, 8), abs);
                Device d = new Device(); d.F = f; d.Path = p; d.Name = Encoding.UTF8.GetString(n).Split('\0')[0]; d.Pad = Has(abs, 0) && Has(key, 0x145); bool keyboard = Has(key, 30) && Has(key, 28), mouse = Has(rel, 0) && Has(key, 0x110);
                if (d.Name.StartsWith("DeskFlip ") || !keyboard && !mouse && !d.Pad) { Kernel.close(f); continue; } if (d.Pad) { byte[] i = new byte[24]; Kernel.ioctl(f, Rd(0x40, 24), i); d.Wide = Math.Max(1, BitConverter.ToInt32(i, 8) - BitConverter.ToInt32(i, 4)); }
                lock (gate) { all.Add(d); if (want) Hold(d, true); } Thread t = new Thread(delegate() { Listen(d); }); t.IsBackground = true; t.Name = "evdev"; t.Priority = ThreadPriority.AboveNormal; t.Start();
            }
        }
        static void Hold(Device d, bool on) { if (d.Held == on) return; if (Kernel.ioctl(d.F, (UIntPtr)0x40044590, (IntPtr)(on ? 1 : 0)) == 0 || !on) d.Held = on; else Log.Write("Another program is holding " + d.Name); }
        // Taken only once nothing on it is pressed, or the desktop here would think that key was still down.
        public void Grab(bool on) { lock (gate) { want = on; foreach (Device d in all) if (!on || d.Down.Count == 0) Hold(d, on); } }
        void Listen(Device d)
        {
            byte[] b = new byte[24 * 64]; int dx = 0, dy = 0; try
            {
                while (true)
                {
                    int n = (int)Kernel.read(d.F, b, (IntPtr)b.Length); if (n < 24) break;
                    for (int i = 0; i + 24 <= n; i += 24)
                    {
                        int type = BitConverter.ToUInt16(b, i + 16), code = BitConverter.ToUInt16(b, i + 18), v = BitConverter.ToInt32(b, i + 20);
                        if (type == 2) { if (code == 0) dx += v; else if (code == 1) dy += v; else if (code == 8 && d.Held) to.Wheel(v * 120, false); else if (code == 6 && d.Held) to.Wheel(v * 120, true); }
                        else if (type == 3 && d.Pad) { if (code == 0) d.Px = v; else if (code == 1) d.Py = v; }
                        else if (type == 1) { if (dx != 0 || dy != 0) { Go(d, dx, dy); dx = dy = 0; } if (d.Pad && code >= 0x140 && code < 0x150) Finger(d, code, v); else Press(d, code, v); }
                        else if (type == 0) { if (d.Pad) Slide(d, ref dx, ref dy); if (dx != 0 || dy != 0) { Go(d, dx, dy); dx = dy = 0; } }
                    }
                }
            }
            catch (Exception e) { Log.Write("Keyboards: " + e.Message); }
            d.Dead = true; Kernel.close(d.F);
        }
        // The kernel gives plain counts. A quick movement goes further than a slow one, as it does on any desktop.
        void Go(Device d, int dx, int dy) { if (!d.Held) return; double s = Math.Sqrt((double)dx * dx + dy * dy), k = d.Pad ? 1 : 1 + Math.Min(1.2, Math.Max(0, s - 4) / 14); to.Away((int)Math.Round(dx * k), (int)Math.Round(dy * k)); }
        void Press(Device d, int code, int v)
        {
            bool was; lock (gate) { if (v == 0) d.Down.Remove(code); else d.Down.Add(code); if (code == 29 || code == 97 || code == 56 || code == 42 || code == 54 || code == 125 || code == 126) { if (v == 0) mods.Remove(code); else mods.Add(code); } was = d.Held; if (want && !d.Held && d.Down.Count == 0) Hold(d, true); }
            if (code >= 0x110 && code <= 0x114) { if (!was) return; uint f = code == 0x110 ? 2u : code == 0x111 ? 8u : code == 0x112 ? 32u : 128u; to.Button(v != 0 ? f : f * 2, code == 0x114 ? 2u : code == 0x113 ? 1u : 0); return; }
            int scan; bool ext; if (code > 247 || !X11Watch.Scan(code + 8, out scan, out ext)) return; bool hotMods; lock (gate) hotMods = (mods.Contains(29) || mods.Contains(97)) && mods.Contains(56) && !mods.Contains(42) && !mods.Contains(54) && !mods.Contains(125) && !mods.Contains(126);
            int hot = hotMods ? LiteEngine.HotOf(scan, ext) : -1; if (hot >= 0) { if (v == 1) to.Hot(hot); return; } if (was) to.Key(Keys_.Vk(scan, ext), (ushort)scan, ext, v == 0);
        }
        // A touchpad: one finger moves, two scroll, and a tap clicks.
        void Finger(Device d, int code, int v)
        {
            if (code == 0x14A) { int now = Environment.TickCount; if (v != 0) { d.Touch = true; d.DownAt = now; d.Went = 0; d.Roll = 0; d.Lx = -1; } else { d.Touch = false; if (d.Held && unchecked(now - d.DownAt) < 180 && d.Went < 12) { uint f = d.Fingers == 2 ? 8u : 2u; to.Button(f, 0); to.Button(f * 2, 0); } d.Lx = -1; } }
            else if (code == 0x145 && v != 0) { d.Fingers = 1; d.Lx = -1; } else if (code == 0x14D) { if (v != 0) d.Fingers = 2; d.Lx = -1; } else if (code == 0x14E && v != 0) { d.Fingers = 3; d.Lx = -1; }
        }
        void Slide(Device d, ref int dx, ref int dy)
        {
            if (!d.Touch) return; if (d.Lx < 0) { d.Lx = d.Px; d.Ly = d.Py; return; } double k = 1500.0 / d.Wide; int x = (int)((d.Px - d.Lx) * k), y = (int)((d.Py - d.Ly) * k); if (x == 0 && y == 0) return; d.Lx += (int)(x / k); d.Ly += (int)(y / k); d.Went += Math.Abs(x) + Math.Abs(y);
            if (d.Fingers == 1) { dx += x; dy += y; } else if (d.Fingers == 2 && d.Held) { d.Roll += y * 5; int t = d.Roll / 30 * 30; if (t != 0) { d.Roll -= t; to.Wheel(t, false); } }
        }
        // Pushing across the gap, on the desktops that say where the pointer is. On the others it's the shortcuts.
        void Edge()
        {
            bool said = false; int began = Environment.TickCount;
            while (true)
            {
                Thread.Sleep(8); if (!said && unchecked(Environment.TickCount - began) > 15000) { said = true; if (!Pointer.Known) Log.Write("This desktop doesn't say where the pointer is, so use Ctrl+Alt with a number, or Page Up and Page Down, to change PC"); }
                try { bool held = false, any; lock (gate) { any = want; foreach (Device d in all) if (d.Down.Contains(0x110) || d.Down.Contains(0x111)) held = true; } Point? p = any ? null : Pointer.Where(); if (p == null) { known = false; continue; } if (known) to.Moved(last, p.Value, held); last = p.Value; known = true; } catch (Exception e) { Log.Write("Pointer: " + e.Message); Thread.Sleep(1000); }
            }
        }
    }

    // "deskflip selftest" on Wayland. Says what works here, and with a script beside it, does things that the script can check.
    static class WaylandCheck
    {
        class Ears : IHands { public readonly List<string> Got = new List<string>(); void G(string s) { lock (Got) Got.Add(s); } public bool Moved(Point a, Point b, bool h) { G("at " + b.X + "," + b.Y); return false; } public void Away(int x, int y) { G("move " + x + "," + y); } public void Key(ushort v, ushort s, bool e, bool up) { G((up ? "up " : "down ") + v.ToString("x2")); } public void Button(uint f, uint d) { G("button " + f); } public void Wheel(int b, bool a) { G("wheel " + b); } public void Hot(int c) { G("hot " + c); } }
        static bool Heard(Ears e, string s) { for (int i = 0; i < 60; i++) { lock (e.Got) if (e.Got.Contains(s)) return true; Thread.Sleep(25); } return false; }
        static int bad; static void Is(bool ok, string s) { Console.WriteLine((ok ? "ok   " : "FAIL ") + s); if (!ok) bad++; }
        public static int Run()
        {
            string pic = Environment.GetEnvironmentVariable("DESKFLIP_SHOOT"); if (!string.IsNullOrEmpty(pic)) { string[] q = pic.Split(' '); int w, h; uint[] m = Plasma.Shoot("CaptureArea", "iiuu", delegate(Bus.Out o) { o.U(0); o.U(0); o.U(uint.Parse(q[1])); o.U(uint.Parse(q[2])); }, false, out w, out h); if (m == null) { Console.WriteLine("no picture: " + Plasma.Refused); return 1; } using (Bitmap b = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppRgb)) { System.Drawing.Imaging.BitmapData d = b.LockBits(new Rectangle(0, 0, w, h), System.Drawing.Imaging.ImageLockMode.WriteOnly, b.PixelFormat); int[] v = new int[m.Length]; Buffer.BlockCopy(m, 0, v, 0, m.Length * 4); System.Runtime.InteropServices.Marshal.Copy(v, 0, d.Scan0, v.Length); b.UnlockBits(d); b.Save(q[0]); } return 0; }
            IDesktop x = Program.Desktop(); Is(x.Input, "a keyboard and mouse of its own" + (x.Input ? "" : ": " + x.Trouble)); List<Mon> l = x.Monitors.List(); foreach (Mon m in l) Console.WriteLine("     monitor " + m.Bounds + " " + m.Serial); Is(l.Count > 0, "the monitors are listed"); if (bad > 0) return 1;
            string act = Environment.GetEnvironmentVariable("DESKFLIP_ACT"); if (string.IsNullOrEmpty(act)) { WaylandWatch q = new WaylandWatch(); Is(q.Start(new Ears()), "the real keyboards can be read"); Console.WriteLine(bad == 0 ? "Wayland works" : "FAIL"); return bad; }
            foreach (string s in act.Split(';'))
            {
                string[] p = s.Trim().Split(' '); if (p[0] == "to") x.MoveTo(int.Parse(p[1]), int.Parse(p[2])); else if (p[0] == "click") { x.Button(2, 0); Thread.Sleep(40); x.Button(4, 0); } else if (p[0] == "wheel") x.Wheel(int.Parse(p[1]), false); else if (p[0] == "wait") Thread.Sleep(int.Parse(p[1]));
                else if (p[0] == "scan") foreach (string k in p[1].Split(',')) { bool sh = k[0] == '^'; ushort c = Convert.ToUInt16(k.TrimStart('^'), 16); if (sh) x.Key(0xA0, 0x2A, false, false); x.Key(0, c, false, false); Thread.Sleep(12); x.Key(0, c, false, true); if (sh) x.Key(0xA0, 0x2A, false, true); Thread.Sleep(12); }
                else if (p[0] == "clip") { Is(x.PutText("héllo from DeskFlip"), "text is put on the clipboard"); Thread.Sleep(500); Is(x.ClipChanged() && x.GetText() == "héllo from DeskFlip", "and read back"); }
                else if (p[0] == "watch")
                {
                    // Stand-ins for the real ones, held and let go the way they would be.
                    List<int> all = new List<int>(); for (int i = 1; i < 120; i++) all.Add(i); Pretend k = new Pretend("Test keyboard", all.ToArray(), new int[0], false, 11), m = new Pretend("Test mouse", new int[] { 0x110, 0x111, 0x112 }, new int[] { 0, 1, 8 }, false, 12); Thread.Sleep(900);
                    Ears e = new Ears(); WaylandWatch w = new WaylandWatch(); Is(w.Start(e), "the real keyboards can be read"); Thread.Sleep(300); k.Put(1, 30, 1); k.Put(1, 30, 0); Thread.Sleep(200); lock (e.Got) Is(!e.Got.Contains("down 41"), "what's typed here stays here");
                    k.Put(1, 29, 1); k.Put(1, 56, 1); k.Put(1, 3, 1); k.Put(1, 3, 0); Is(Heard(e, "hot 2"), "Ctrl+Alt+2 is heard"); w.Grab(true); k.Put(1, 56, 0); k.Put(1, 29, 0); Thread.Sleep(200);
                    Console.WriteLine("HOLD"); k.Put(1, 30, 1); k.Put(1, 30, 0); m.Put(2, 0, 3, 2, 1, -2); m.Put(1, 0x110, 1); m.Put(1, 0x110, 0); m.Put(2, 8, 1); Is(Heard(e, "down 41") && Heard(e, "up 41"), "while away, typing goes to the other PC"); Is(Heard(e, "move 3,-2"), "and the mouse"); Is(Heard(e, "button 2") && Heard(e, "button 4"), "and its buttons"); Is(Heard(e, "wheel 120"), "and the wheel");
                    w.Grab(false); Thread.Sleep(200); lock (e.Got) e.Got.Clear(); k.Put(1, 48, 1); k.Put(1, 48, 0); Thread.Sleep(300); lock (e.Got) Is(!e.Got.Contains("down 42"), "and back home it stops"); k.End(); m.End();
                }
                else if (p[0] == "edge") { List<int> some = new List<int>(); for (int i = 1; i < 120; i++) some.Add(i); Pretend k = new Pretend("Test keyboard", some.ToArray(), new int[0], false, 11); Thread.Sleep(1200); Ears e = new Ears(); WaylandWatch w = new WaylandWatch(); Is(w.Start(e), "a keyboard can be read"); Thread.Sleep(9000); Is(Heard(e, "at 0,200"), "the desktop says where the pointer is"); lock (e.Got) Console.WriteLine("     it said: " + string.Join(" | ", e.Got.GetRange(0, Math.Min(12, e.Got.Count)).ToArray())); }
            }
            Console.WriteLine(bad == 0 ? "Wayland works" : "FAIL"); return bad;
        }
    }
}
