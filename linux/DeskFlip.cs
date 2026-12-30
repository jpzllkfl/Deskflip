// DeskFlip for Linux: a PC on the desk that the keyboard and mouse of a Windows PC can reach.
// It switches monitors, takes input, shares text on the clipboard and answers to brightness, lock and sleep.
// Built together with the shared files in src. Needs X11; see linux/README.md.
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
    static class PcState { public const int Asleep = 1, Dark = 2, Locked = 4, CanUnlock = 8, Guarded = 16, SigningIn = 32; }

    static class Sh
    {
        public static string Run(string exe, string args, string input = null, int ms = 8000)
        {
            ProcessStartInfo i = new ProcessStartInfo(exe, args); i.UseShellExecute = false; i.RedirectStandardOutput = true; i.RedirectStandardError = true; i.RedirectStandardInput = input != null; i.StandardOutputEncoding = Encoding.UTF8;
            using (Process p = Process.Start(i))
            {
                p.ErrorDataReceived += delegate { }; p.BeginErrorReadLine(); if (input != null) { byte[] b = new UTF8Encoding(false).GetBytes(input); p.StandardInput.BaseStream.Write(b, 0, b.Length); p.StandardInput.Close(); }
                string o = null; Thread t = new Thread(delegate() { try { o = p.StandardOutput.ReadToEnd(); } catch { } }); t.IsBackground = true; t.Start(); if (!t.Join(ms) || !p.WaitForExit(2000)) { try { p.Kill(); } catch { } return null; } return p.ExitCode == 0 ? o ?? "" : null;
            }
        }
        public static string Try(string exe, string args, string input = null) { try { return Run(exe, args, input); } catch { return null; } }
        public static bool Has(string exe) { foreach (string d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':')) if (d != "" && File.Exists(Path.Combine(d, exe))) return true; return false; }
    }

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
    class X
    {
        [DllImport("libX11.so.6")] static extern int XInitThreads(); [DllImport("libX11.so.6")] static extern IntPtr XOpenDisplay(string n); [DllImport("libX11.so.6")] static extern IntPtr XDefaultRootWindow(IntPtr d); [DllImport("libX11.so.6")] static extern int XFlush(IntPtr d); [DllImport("libX11.so.6")] static extern int XKeysymToKeycode(IntPtr d, UIntPtr s); [DllImport("libX11.so.6")] static extern int XkbGetIndicatorState(IntPtr d, uint dev, out uint s);
        [DllImport("libX11.so.6")] static extern int XQueryPointer(IntPtr d, IntPtr w, out IntPtr r, out IntPtr c, out int rx, out int ry, out int wx, out int wy, out uint mask);
        [DllImport("libXtst.so.6")] static extern int XTestFakeKeyEvent(IntPtr d, uint k, bool down, UIntPtr t); [DllImport("libXtst.so.6")] static extern int XTestFakeButtonEvent(IntPtr d, uint b, bool down, UIntPtr t); [DllImport("libXtst.so.6")] static extern int XTestFakeMotionEvent(IntPtr d, int s, int x, int y, UIntPtr t);
        readonly IntPtr d, root; readonly HashSet<int> keys = new HashSet<int>(), buttons = new HashSet<int>(); int wheel, side;
        public X() { XInitThreads(); d = XOpenDisplay(null); if (d == IntPtr.Zero) throw new IOException("There's no X11 display to work with."); root = XDefaultRootWindow(d); }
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
        public void LetGo() { lock (keys) { foreach (int k in keys) XTestFakeKeyEvent(d, (uint)k, false, UIntPtr.Zero); foreach (int b in buttons) XTestFakeButtonEvent(d, (uint)b, false, UIntPtr.Zero); keys.Clear(); buttons.Clear(); XFlush(d); } }
    }

    class LinuxEngine
    {
        public readonly Config Cfg; public readonly Network Net; readonly LinuxMonitors mons = new LinuxMonitors(); readonly X x; readonly object gate = new object();
        long version; string focus = ""; volatile Layout layout = new Layout(); int crossAt = Environment.TickCount - 10000; int state;
        public Action<Peer> Ask; public Trust Trust { get { return Net.Trust; } } static bool Same(string a, string b) { return Layout.Same(a, b); }

        public LinuxEngine(Config c)
        {
            Cfg = c; c.KeyboardHere = false; try { x = new X(); } catch (Exception e) { Log.Write(e.Message + " Only monitor switching will work."); }
            Net = new Network(c); Net.MakeHello = Hello; Net.Joined = Joined; Net.Left = delegate(Peer p) { Journal.Write(p.Name + " left"); if (x != null) x.LetGo(); }; Net.Received = delegate(Peer p, Msg t, BinaryReader r) { try { On(p, t, r); } catch (EndOfStreamException) { } }; Net.BulkReceived = OnBulk; Net.Problem = delegate(string s) { Say("DeskFlip", s); };
            Trust.Ask = delegate(Peer p) { Say(p.Name + " wants to connect", "Run: deskflip allow \"" + p.Name + "\"   Both PCs should show " + Trust.CompareWith(p)); if (Ask != null) Ask(p); }; Trust.Notice = Say;
        }
        static void Say(string t, string d) { Log.Write(t + ": " + d); if (Sh.Has("notify-send")) Sh.Try("notify-send", "-a DeskFlip \"" + Esc(t) + "\" \"" + Esc(d) + "\""); }
        static string Esc(string s) { return s.Replace("\\", "\\\\").Replace("\"", "\\\""); }
        Packet Hello() { Packet p = new Packet(Msg.Hello); p.W.Write(Cfg.Name); p.W.Write(false); p.W.Write(Wire.Join(Cfg.Wires)); p.W.Write(Interlocked.Read(ref version)); p.W.Write(Cfg.Port); p.W.Write(Program.Version); p.W.Write(Macs()); return p; }
        static string Macs() { List<string> l = new List<string>(); try { foreach (string n in Directory.GetDirectories("/sys/class/net")) if (Directory.Exists(n + "/device")) { string m = File.ReadAllText(n + "/address").Trim().Replace(":", "").ToUpperInvariant(); if (m.Length == 12) l.Add(m); } } catch { } return string.Join(",", l.ToArray()); }
        public string Learn() { List<Wire> w = new List<Wire>(); foreach (Mon m in mons.List()) { int c = mons.GetInput(m); if (c <= 0 || m.Serial == "") continue; Wire q = new Wire(); q.Serial = m.Serial; q.Code = c; w.Add(q); } if (w.Count > 0) { Cfg.Wires = w; Cfg.Save(); foreach (Peer p in Net.All()) p.Send(Hello()); } List<string> s = w.ConvertAll<string>(delegate(Wire q) { return Inputs.Name(q.Code); }); return w.Count == 0 ? "No monitor answered. Is ddcutil installed, and may you use /dev/i2c-*? Try: ddcutil detect" : "This PC is on " + string.Join(" and ", s.ToArray()) + "."; }

        public void Start() { Net.Start(); Thread t = new Thread(Tick); t.IsBackground = true; t.Start(); Thread c = new Thread(ClipLoop); c.IsBackground = true; c.Start(); }
        void Tick()
        {
            int n = 0; string id = Environment.GetEnvironmentVariable("XDG_SESSION_ID");
            while (true)
            {
                Thread.Sleep(2000); n++;
                try { Trust.Hours(DateTime.Now); Requests(); if (n % 2 == 0 && !string.IsNullOrEmpty(id)) { string s = Sh.Try("loginctl", "show-session " + id + " -p LockedHint"); int st = s != null && s.Contains("=yes") ? PcState.Locked : 0; if (st != state) { state = st; foreach (Peer p in Net.All()) SendState(p); } } } catch (Exception e) { Log.Write("Tick: " + e.Message); }
            }
        }
        void SendState(Peer p) { Packet k = new Packet(Msg.State); k.W.Write(state); p.Send(k); }
        void Joined(Peer p) { Journal.Write(p.Name + " connected" + (p.Tail ? " over Tailscale" : " on this network") + " from " + p.Host); SendState(p); }

        // "deskflip allow" and friends leave a note here for the running copy.
        public static string Notes { get { return Path.Combine(Config.Dir, "requests"); } }
        void Requests()
        {
            StringBuilder b = new StringBuilder(); foreach (Peer p in Net.All()) b.AppendLine("connected  " + p.Name + (p.KeyboardHere ? "  (keyboard)" : "")); foreach (Peer p in Trust.Waiting()) b.AppendLine("waiting    " + p.Name + "  " + (p.Id == "" ? "needs an update" : Trust.CompareWith(p))); foreach (Friend f in Cfg.Friends.Values) if (Net.Find(f.Name) == null) b.AppendLine("offline    " + f.Name); File.WriteAllText(Path.Combine(Config.Dir, "status.txt"), b.ToString());
            if (!File.Exists(Notes)) return; string[] l = File.ReadAllLines(Notes); File.Delete(Notes);
            foreach (string s in l) { int i = s.IndexOf(' '); if (i < 1) continue; string c = s.Substring(0, i), a = s.Substring(i + 1).Trim(); if (c == "allow") foreach (Peer p in Trust.Waiting()) if (Same(p.Name, a)) Trust.Allow(p); if (c == "remove") foreach (KeyValuePair<string, Friend> f in new Dictionary<string, Friend>(Cfg.Friends)) if (Same(f.Value.Name, a)) { Trust.Remove(f.Key, a); foreach (Peer p in Net.All()) if (p.Id == f.Key) p.Close(); } }
        }

        bool Near(Peer p) { foreach (Wire a in p.Wires) foreach (Wire b in Cfg.Wires) if (a.Serial == b.Serial && a.Serial != "") return true; return false; }
        void On(Peer p, Msg t, BinaryReader r)
        {
            bool may = Trust.Can(p, May.Control) && Near(p);
            switch (t)
            {
                case Msg.Key: if (!may || x == null || !p.KeyboardHere || !Cfg.ShareInput) return; { ushort vk = r.ReadUInt16(), sc = r.ReadUInt16(); bool e = r.ReadBoolean(), up = r.ReadBoolean(); if (r.BaseStream.Position < r.BaseStream.Length) x.Locks(r.ReadByte()); x.Key(vk, sc, e, up); } return;
                case Msg.Move: if (!may || x == null || !p.KeyboardHere || !Cfg.ShareInput) return; { int dx = r.ReadInt32(); Move(p, dx, r.ReadInt32()); } return;
                case Msg.Button: if (!may || x == null || !p.KeyboardHere || !Cfg.ShareInput) return; { uint f = r.ReadUInt32(); x.Button(f, r.ReadUInt32()); } return;
                case Msg.Wheel: if (!may || x == null || !p.KeyboardHere || !Cfg.ShareInput) return; { int by = r.ReadInt32(); x.Wheel(by, r.ReadBoolean()); } return;
                case Msg.Release: if (x != null) x.LetGo(); return;
                case Msg.State: p.State = r.ReadInt32(); return;
                case Msg.Awake: if (Cfg.KeepAwake) Sh.Try("xset", "s reset"); return;
                case Msg.Scene: if (may) Scene(r); return;
                case Msg.Focus: if (may && p.KeyboardHere) { string f = r.ReadString(); int s = r.ReadInt32(); double a = r.ReadDouble(); Focus(f, s, a, r.ReadDouble()); } return;
                case Msg.Note: { string a = r.ReadString(); Say(a, r.ReadString()); } return;
                case Msg.Level: if (!may) return; { byte w = r.ReadByte(); int v = r.ReadInt32(); if (w != 0x10 && w != 0x12 || v < 0 || v > 100) return; ThreadPool.QueueUserWorkItem(delegate { foreach (Mon m in mons.List()) { int now, max; if (mons.Get(m, w, out now, out max) && max > 0) mons.Set(m, w, v * max / 100); } }); } return;
                case Msg.Power: if (!Trust.Can(p, May.Control)) return; { string w = r.ReadString(); Journal.Write(p.Name + " asked for: " + w); if (w == "lock") Sh.Try("loginctl", "lock-session"); else if (w == "sleep") Sh.Try("systemctl", "suspend"); else if (w == "restart") Sh.Try("systemctl", "reboot"); else if (w == "off") Sh.Try("systemctl", "poweroff"); } return;
                case Msg.ClipGot: return;
            }
        }
        void Move(Peer from, int dx, int dy)
        {
            if (unchecked(Environment.TickCount - crossAt) < 500) return; Point c = x.At(); int tx = c.X + dx, ty = c.Y + dy; Layout l = layout; int s; double rx, ry;
            if (Cfg.CrossEdges && l.AnyForeign && !x.AnyButton && l.Crosses(c.X, c.Y, tx, ty, out s, out rx, out ry)) { crossAt = Environment.TickCount; Packet k = new Packet(Msg.Cross); k.W.Write(l.Owners[s]); k.W.Write(s); k.W.Write(rx); k.W.Write(ry); from.Send(k); return; }
            x.MoveTo(tx, ty);
        }
        void Focus(string f, int slot, double rx, double ry)
        {
            string was = focus; focus = f; crossAt = Environment.TickCount - 10000; if (x == null) return;
            if (!Same(f, Cfg.Name)) { if (Same(was, Cfg.Name)) { x.LetGo(); SendClip(f); } return; }
            Point p; if (slot >= 0 && layout.HomePoint(slot, rx, ry, out p)) x.MoveTo(p.X, p.Y); else { Point c = x.At(); Rectangle[] mine = layout.MyRects(); if (!layout.IsVisible(c.X, c.Y) && mine.Length > 0) x.MoveTo(mine[0].X + mine[0].Width / 2, mine[0].Y + mine[0].Height / 2); }
        }
        void Scene(BinaryReader r)
        {
            long v = r.ReadInt64(); string label = r.ReadString(), f = r.ReadString(); int n = r.ReadInt32(); if (n < 0 || n > 16) return; List<Slot> next = new List<Slot>(); for (int i = 0; i < n; i++) { Slot s = new Slot(); s.Serial = r.ReadString(); s.Code = r.ReadInt32(); s.Owner = r.ReadString(); if (s.Code < 0 || s.Code > 255) return; next.Add(s); }
            Rectangle[] at = Cfg.Place; if (r.BaseStream.Position < r.BaseStream.Length) { int m = r.ReadInt32(); if (m == n) { at = new Rectangle[n]; for (int i = 0; i < n; i++) at[i] = new Rectangle(r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32()); } }
            lock (gate) { if (v <= version) return; version = v; Cfg.Place = at; } Log.Write("Scene: " + label + ", keyboard on " + f);
            List<Mon> ms = mons.List(); Layout l = new Layout(); l.Me = Cfg.Name; l.Rects = ms.ConvertAll<Rectangle>(delegate(Mon m) { return m.Bounds; }).ToArray(); l.SlotOf = Layout.MatchSlots(ms, next); l.Owners = next.ConvertAll<string>(delegate(Slot s) { return s.Owner; }).ToArray(); if (at.Length == n) l.Place = at; layout = l;
            ThreadPool.QueueUserWorkItem(delegate { for (int go = 0; go < 2; go++) { if (v != version) return; int[] map = Layout.MatchSlots(ms, next); for (int i = 0; i < ms.Count; i++) { if (map[i] < 0 || next[map[i]].Code == 0) continue; int want = next[map[i]].Code, now = mons.GetInput(ms[i]); if (now == want || go > 0 && now < 0) continue; bool ok = mons.SetInput(ms[i], want); Log.Write("Monitor " + (map[i] + 1) + ": " + (now < 0 ? "no reading" : Inputs.Name(now)) + " -> " + Inputs.Name(want) + (ok ? "" : ", no reply")); } Thread.Sleep(2500); } });
            Focus(f, -1, 0, 0);
        }

        // ---- text on the clipboard

        string clip = "", id = ""; int job; readonly HashSet<string> has = new HashSet<string>(StringComparer.OrdinalIgnoreCase); MemoryStream coming; int comingId; long want; string mark = "";
        void ClipLoop() { if (!Sh.Has("xclip")) { Log.Write("Install xclip to share the clipboard"); return; } while (true) { Thread.Sleep(700); if (!Cfg.ShareClipboard) continue; try { Look(); } catch { } } }
        bool Look() { string kinds = Sh.Try("xclip", "-selection clipboard -o -t TARGETS"); if (kinds == null || kinds.Contains("x-kde-passwordManagerHint")) return false; string s = Sh.Try("xclip", "-selection clipboard -o -t UTF8_STRING"); if (string.IsNullOrEmpty(s) || s.Length > 5000000) return false; lock (has) { if (s == clip) return false; clip = s; id = Cfg.Name + "/" + DateTime.UtcNow.Ticks; has.Clear(); } foreach (Peer p in Net.All()) if (Same(p.Name, focus) || p.KeyboardHere) SendClip(p.Name); return true; }
        void SendClip(string to)
        {
            Peer p = Net.Find(to); if (p == null || !Cfg.ShareClipboard || !Trust.Can(p, May.ReadClip)) return; string s, i; lock (has) { if (clip == "" || !has.Add(to)) return; s = clip; i = id; }
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    MemoryStream m = new MemoryStream(); BinaryWriter w = new BinaryWriter(m); byte[] b = Encoding.UTF8.GetBytes(s.Replace("\r\n", "\n").Replace("\n", "\r\n")); w.Write(true); w.Write(b.Length); w.Write(b); w.Write(false); w.Write(false); w.Write(false); w.Flush(); byte[] all = m.ToArray(); int j = Interlocked.Increment(ref job);
                    Packet k = new Packet(Msg.ClipBegin); k.W.Write(j); k.W.Write((long)all.Length); k.W.Write(false); k.W.Write(0L); k.W.Write(""); k.W.Write(i); Net.SendBulk(p, 1, k);
                    for (int o = 0; o < all.Length; o += 1 << 19) { int n = Math.Min(1 << 19, all.Length - o); k = new Packet(Msg.ClipPart); k.W.Write(j); k.W.Write(n); k.W.Write(all, o, n); Net.SendBulk(p, 1, k); } k = new Packet(Msg.ClipEnd); k.W.Write(j); k.W.Write(""); k.W.Write(true); Net.SendBulk(p, 1, k);
                }
                catch (Exception e) { Log.Write("Clipboard to " + to + ": " + e.Message); lock (has) has.Remove(to); }
            });
        }
        void OnBulk(Peer p, Msg t, BinaryReader r)
        {
            if (t != Msg.ClipBegin && t != Msg.ClipPart && t != Msg.ClipEnd) return; int j = r.ReadInt32();
            if (t == Msg.ClipBegin) { want = r.ReadInt64(); bool files = r.ReadBoolean(); r.ReadInt64(); string token = r.ReadString(); mark = r.ReadString(); comingId = j; coming = files || token != "" || !Cfg.ShareClipboard || want > 20 << 20 || !Trust.Can(p, May.WriteClip) ? null : new MemoryStream(); return; }
            if (coming == null || j != comingId) return; if (t == Msg.ClipPart) { int n = r.ReadInt32(); if (coming.Length + n <= want) coming.Write(r.ReadBytes(n), 0, n); return; }
            coming.Position = 0; BinaryReader c = new BinaryReader(coming); string s = c.ReadBoolean() ? Encoding.UTF8.GetString(c.ReadBytes(c.ReadInt32())).Replace("\r\n", "\n") : null; coming = null; if (s == null) return;
            lock (has) { clip = s; id = mark; has.Clear(); has.Add(p.Name); } bool ok = Put(s); Packet a = new Packet(Msg.ClipGot); a.W.Write(mark); a.W.Write(ok); p.Send(a);
        }
        // xclip stays behind to answer pastes, so it can't be waited for.
        static bool Put(string s) { try { ProcessStartInfo i = new ProcessStartInfo("xclip", "-selection clipboard -i"); i.UseShellExecute = false; i.RedirectStandardInput = true; Process p = Process.Start(i); byte[] b = new UTF8Encoding(false).GetBytes(s); p.StandardInput.BaseStream.Write(b, 0, b.Length); p.StandardInput.Close(); return true; } catch (Exception e) { Log.Write("Clipboard: " + e.Message); return false; } }
    }

    static class Program
    {
        public const string Version = "VERSION";
        [DllImport("libc")] static extern int chmod(string p, int m);
        static string Prompt(string q, string or) { Console.Write(q + (or == "" ? ": " : " [" + or + "]: ")); string a = (Console.ReadLine() ?? "").Trim(); return a == "" ? or : a; }
        static int Main(string[] a)
        {
            string c = a.Length > 0 ? a[0] : "help"; Directory.CreateDirectory(Config.Dir); chmod(Config.Dir, 448); string rest = a.Length > 1 ? string.Join(" ", a, 1, a.Length - 1) : "";
            if (c == "setup") return Setup(rest); if (c == "status") { string f = Path.Combine(Config.Dir, "status.txt"); Console.Write(File.Exists(f) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(f)).TotalSeconds < 10 ? File.ReadAllText(f) : "DeskFlip isn't running. Start it with: systemctl --user start deskflip\n"); return 0; }
            if (c == "allow" || c == "remove") { File.AppendAllText(LinuxEngine.Notes, c + " " + rest + "\n"); Console.WriteLine("Asked."); return 0; }
            if (c == "learn" || c == "run") { if (!Config.Exists) { Console.WriteLine("Run this first: deskflip setup"); return 1; } Config g = Config.Load(); chmod(Config.FilePath, 384); LinuxEngine e = new LinuxEngine(g); if (c == "learn") { Console.WriteLine(e.Learn()); return 0; } if (g.Wires.Count == 0) Log.Write(e.Learn()); e.Start(); Log.Write("Started " + Version + " as " + g.Name + " on Linux, inputs " + Wire.Join(g.Wires)); Thread.Sleep(Timeout.Infinite); }
            Console.WriteLine("DeskFlip " + Version + " for Linux\n\n  deskflip setup         name this PC and pair it\n  deskflip run           run it (the service does this for you)\n  deskflip status        who's connected, and who's waiting\n  deskflip allow <pc>    let a waiting PC in\n  deskflip remove <pc>   cut one off\n  deskflip learn         read which inputs this PC is on again"); return c == "help" ? 0 : 1;
        }
        static int Setup(string code)
        {
            if (Environment.GetEnvironmentVariable("XDG_SESSION_TYPE") == "wayland") Console.WriteLine("This is a Wayland session. Monitors will switch, but the keyboard and mouse need an X11 session for now.\n");
            Config c = Config.Exists ? Config.Load() : new Config(); c.Name = Config.CleanName(Prompt("Name for this PC", c.Name != "" ? c.Name : Environment.MachineName)); c.PairingCode = Config.NormalizeCode(code != "" ? code : Prompt("Pairing code, from DeskFlip's PCs page on Windows", c.PairingCode)); if (c.Name == "" || c.PairingCode.Length != 20) { Console.WriteLine("That code should have 20 letters and digits."); return 1; }
            c.IdentityKey = c.IdentityKey == "" ? Identity.Create(2048) : c.IdentityKey; c.KeyboardHere = false; c.Save(); chmod(Config.FilePath, 384); LinuxEngine e = new LinuxEngine(c); Console.WriteLine(e.Learn()); e.Net.Joined += delegate(Peer p) { Console.WriteLine("Connected to " + p.Name + "."); };
            e.Ask = delegate(Peer p) { new Thread(delegate() { string y = Prompt("\n" + p.Name + " wants to connect. Do both PCs show " + e.Trust.CompareWith(p) + "? Allow it (y/n)", "n"); if (y.ToLowerInvariant().StartsWith("y")) { e.Trust.Allow(p); Console.WriteLine("Allowed. Now allow this PC on " + p.Name + " too, if it asks."); } }) { IsBackground = true }.Start(); };
            e.Start(); Console.WriteLine("Looking for your other PCs. Press Ctrl+C when they're connected, then: systemctl --user enable --now deskflip"); Thread.Sleep(Timeout.Infinite); return 0;
        }
    }
}
