// The part of DeskFlip that Linux and the Mac share: a PC on the desk that the keyboard and mouse of a Windows PC can reach.
// Each system fills in IDesktop. Built together with the shared files in src.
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
    static class PcState { public const int Asleep = 1, Dark = 2, Locked = 4, CanUnlock = 8, Guarded = 16, SigningIn = 32, Video = 64, Tells = 512, Frames = 2048; }      // Frames: it puts its own title bar round another PC's window

    // What each system has to provide.
    interface IDesktop
    {
        IMonitorControl Monitors { get; } bool Input { get; } string Trouble { get; } string NoMonitors { get; } bool AnyButton { get; } bool Locked { get; }
        void Key(ushort vk, ushort scan, bool ext, bool up); void Locks(byte want); Point At(); void MoveTo(int x, int y); void Button(uint flag, uint data); void Wheel(int by, bool across); void LetGo();
        bool ClipChanged(); string GetText(); byte[] GetPng(); string[] GetFiles(); bool PutText(string s); bool PutPng(byte[] b); bool PutFiles(string[] f);
        void Say(string title, string detail); void Awake(); void Power(string what); void Open(string url); string Macs();
    }

    // Other PCs' windows, shown here. Not every system can.
    interface IViews { void OnBulk(Peer p, Msg t, BinaryReader r); void On(Peer p, Msg t, BinaryReader r); void Pick(); void Gone(Peer p); }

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

    partial class LiteEngine
    {
        public readonly Config Cfg; public readonly Network Net; readonly IDesktop x; readonly IMonitorControl mons; readonly object gate = new object();
        long version; string focus = ""; volatile Layout layout = new Layout(); int crossAt = Environment.TickCount - 10000; int state;
        public Action<Peer> Ask; public Trust Trust { get { return Net.Trust; } } static bool Same(string a, string b) { return Layout.Same(a, b); }

        public LiteEngine(Config c)
        {
            Cfg = c; x = Program.Desktop(); Program.Ready(c); mons = x.Monitors; if (x.Trouble != "") Log.Write(x.Trouble);
            Net = new Network(c); Net.MakeHello = Hello; Net.Joined = Joined; Net.Left = delegate(Peer p) { Journal.Write(p.Name + " left"); x.LetGo(); if (views != null) views.Gone(p); lock (streams) foreach (Stream_ s in streams) if (s.To == p) s.Stop = true; }; Net.Received = delegate(Peer p, Msg t, BinaryReader r) { try { On(p, t, r); } catch (EndOfStreamException) { } }; Net.BulkReceived = OnBulk; Net.Problem = delegate(string s) { Say("DeskFlip", s); };
            Trust.Ask = delegate(Peer p) { Say(p.Name + " wants to connect", "Run: deskflip allow \"" + p.Name + "\"   Both PCs should show " + Trust.CompareWith(p)); if (Ask != null) Ask(p); }; Trust.Notice = Say;
        }
        void Say(string t, string d) { Log.Write(t + ": " + d); x.Say(t, d); }
        Packet Hello() { Packet p = new Packet(Msg.Hello); p.W.Write(Cfg.Name); p.W.Write(Cfg.KeyboardHere); p.W.Write(Wire.Join(Cfg.Wires)); p.W.Write(Interlocked.Read(ref version)); p.W.Write(Cfg.Port); p.W.Write(Program.Version); p.W.Write(x.Macs()); return p; }
        public string Learn() { List<Wire> w = new List<Wire>(); foreach (Mon m in mons.List()) { int c = mons.GetInput(m); if (c <= 0 || m.Serial == "") continue; Wire q = new Wire(); q.Serial = m.Serial; q.Code = c; w.Add(q); } if (w.Count > 0) { Cfg.Wires = w; Cfg.Save(); foreach (Peer p in Net.All()) p.Send(Hello()); } List<string> s = w.ConvertAll<string>(delegate(Wire q) { return Inputs.Name(q.Code); }); return w.Count == 0 ? "No monitor answered. " + x.NoMonitors : "This PC is on " + string.Join(" and ", s.ToArray()) + "."; }

        public static Func<LiteEngine, IViews> MakeViews; IViews views;
        // Asks another PC to do something with a window: show it here, for one.
        public void Ask_(Peer p, Msg m, Action<BinaryWriter> more) { Packet k = new Packet(m); if (more != null) more(k.W); p.Send(k); }
        public void ClipTo(string pc) { SendClip(pc); }
        public void Start() { if (MakeViews != null && Cfg.ShareWindows) try { views = MakeViews(this); if (views != null) state = PcState.Frames; } catch (Exception e) { Log.Write("Showing windows here: " + e.Message); } HostStart(); Net.Start(); Thread t = new Thread(Tick); t.IsBackground = true; t.Start(); Thread c = new Thread(ClipLoop); c.IsBackground = true; c.Start(); }
        void Tick()
        {
            int n = 0;
            while (true)
            {
                Thread.Sleep(2000); n++;
                try { Trust.Hours(DateTime.Now); Requests(); HostTick(); if (n % 10800 == 150) ThreadPool.QueueUserWorkItem(delegate { Freshen(); }); if (n % 2 == 0) { int st = (x.Locked ? PcState.Locked : 0) | (views != null ? PcState.Frames : 0); if (st != state) { state = st; foreach (Peer p in Net.All()) SendState(p); } } } catch (Exception e) { Log.Write("Tick: " + e.Message); }
            }
        }
        // Six-hourly. Only where swapping the program doesn't cost it its permissions.
        void Freshen() { try { if (Program.SwapsQuietly && Cfg.AutoUpdate) { if (away == null && Fresh.Now(delegate(string s) { Log.Write("Update: " + s); })) { Program.Restart(); } } else if (Fresh.Look() != null) Say("A new DeskFlip is out", "Run: deskflip update"); } catch (Exception e) { Log.Write("Update check: " + e.Message); } }
        void SendState(Peer p) { Packet k = new Packet(Msg.State); k.W.Write(state); p.Send(k); }
        void Joined(Peer p) { Journal.Write(p.Name + " connected" + (p.Tail ? " over Tailscale" : " on this network") + " from " + p.Host); SendState(p); if (Cfg.KeyboardHere) Remember(p); }

        // "deskflip allow" and friends leave a note here for the running copy.
        public static string Notes { get { return Path.Combine(Config.Dir, "requests"); } }
        void Requests()
        {
            StringBuilder b = new StringBuilder(); foreach (Peer p in Net.All()) b.AppendLine("connected  " + p.Name + (p.KeyboardHere ? "  (keyboard)" : "")); foreach (Peer p in Trust.Waiting()) b.AppendLine("waiting    " + p.Name + "  " + (p.Id == "" ? "needs an update" : Trust.CompareWith(p))); foreach (Friend f in Cfg.Friends.Values) if (Net.Find(f.Name) == null) b.AppendLine("offline    " + f.Name); File.WriteAllText(Path.Combine(Config.Dir, "status.txt"), b.ToString());
            if (!File.Exists(Notes)) return; string[] l = File.ReadAllLines(Notes); File.Delete(Notes);
            foreach (string s in l) { int i = s.IndexOf(' '); if (i > 0) Asked(s.Substring(0, i), s.Substring(i + 1).Trim()); }
        }
        void Asked(string c, string a)
        {
            if (c == "settings") { if (page == null) page = new Page(this); x.Open(page.Url()); return; }
            if (c == "allow") foreach (Peer p in Trust.Waiting()) if (Same(p.Name, a)) Trust.Allow(p); if (c == "windows" && views != null) views.Pick(); if (c == "layout") Hot(a == "home" ? 0 : a.Length == 1 && a[0] >= '1' && a[0] <= '9' ? a[0] - '0' : -1); if (c == "remove") foreach (KeyValuePair<string, Friend> f in new Dictionary<string, Friend>(Cfg.Friends)) if (Same(f.Value.Name, a)) { Trust.Remove(f.Key, a); foreach (Peer p in Net.All()) if (p.Id == f.Key) p.Close(); }
        }
        Page page; public void Run(string c, string a) { Asked(c, a); }

        bool Near(Peer p) { foreach (Wire a in p.Wires) foreach (Wire b in Cfg.Wires) if (a.Serial == b.Serial && a.Serial != "") return true; return false; }
        void On(Peer p, Msg t, BinaryReader r)
        {
            if (views != null && (t == Msg.WinHit || t == Msg.WinCursor)) { views.On(p, t, r); return; } if (t == Msg.Act && !Cfg.KeyboardHere && p.KeyboardHere) { if (r.ReadInt32() == 10 && views != null) views.Pick(); return; }
            bool may = Trust.Can(p, May.Control) && Near(p); if (may && HostOn(p, t, r)) return; if (LendOn(p, t, r)) return;
            switch (t)
            {
                case Msg.Key: if (!may || !x.Input || !p.KeyboardHere || !Cfg.ShareInput) return; { ushort vk = r.ReadUInt16(), sc = r.ReadUInt16(); bool e = r.ReadBoolean(), up = r.ReadBoolean(); if (r.BaseStream.Position < r.BaseStream.Length) x.Locks(r.ReadByte()); x.Key(vk, sc, e, up); } return;
                case Msg.Move: if (!may || !x.Input || !p.KeyboardHere || !Cfg.ShareInput) return; { int dx = r.ReadInt32(); Move(p, dx, r.ReadInt32()); } return;
                case Msg.Button: if (!may || !x.Input || !p.KeyboardHere || !Cfg.ShareInput) return; { uint f = r.ReadUInt32(); x.Button(f, r.ReadUInt32()); } return;
                case Msg.Wheel: if (!may || !x.Input || !p.KeyboardHere || !Cfg.ShareInput) return; { int by = r.ReadInt32(); x.Wheel(by, r.ReadBoolean()); } return;
                case Msg.Release: x.LetGo(); return;
                case Msg.State: p.State = r.ReadInt32(); return;
                case Msg.Awake: if (Cfg.KeepAwake) x.Awake(); return;
                case Msg.Scene: if (may) Scene(r); return;
                case Msg.Focus: if (may && p.KeyboardHere) { string f = r.ReadString(); int s = r.ReadInt32(); double a = r.ReadDouble(); Focus(f, s, a, r.ReadDouble()); } return;
                case Msg.Note: { string a = r.ReadString(); Say(a, r.ReadString()); } return;
                case Msg.Level: if (!may) return; { byte w = r.ReadByte(); int v = r.ReadInt32(); if (w != 0x10 && w != 0x12 || v < 0 || v > 100) return; ThreadPool.QueueUserWorkItem(delegate { foreach (Mon m in mons.List()) { int now, max; if (mons.Get(m, w, out now, out max) && max > 0) mons.Set(m, w, v * max / 100); } }); } return;
                case Msg.Power: if (!Trust.Can(p, May.Control)) return; { string w = r.ReadString(); Journal.Write(p.Name + " asked for: " + w); x.Power(w); } return;
                case Msg.Link: if (may || Trust.Can(p, May.Control)) { Uri u; string w = r.ReadString(); if (w.Length < 4000 && Uri.TryCreate(w, UriKind.Absolute, out u) && (u.Scheme == "http" || u.Scheme == "https")) { Journal.Write(p.Name + " opened a link here"); x.Open(u.AbsoluteUri); } } return;
                case Msg.Carry: case Msg.CarryDone: if (Trust.Can(p, May.Files) && Cfg.ShareFiles) { string token = r.ReadString(); if (Safe(token) != null && token.IndexOf('/') < 0) lock (inbox) inbox.Add(token); } return;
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
            string was = focus; focus = f; crossAt = Environment.TickCount - 10000; if (!x.Input) return;
            if (!Same(f, Cfg.Name)) { if (Same(was, Cfg.Name)) { x.LetGo(); SendClip(f); } return; }
            Point p; if (slot >= 0 && layout.HomePoint(slot, rx, ry, out p)) x.MoveTo(p.X, p.Y); else { Point c = x.At(); Rectangle[] mine = layout.MyRects(); if (!layout.IsVisible(c.X, c.Y) && mine.Length > 0) x.MoveTo(mine[0].X + mine[0].Width / 2, mine[0].Y + mine[0].Height / 2); }
        }
        void Scene(BinaryReader r)
        {
            long v = r.ReadInt64(); string label = r.ReadString(), f = r.ReadString(); int n = r.ReadInt32(); if (n < 0 || n > 16) return; List<Slot> next = new List<Slot>(); for (int i = 0; i < n; i++) { Slot s = new Slot(); s.Serial = r.ReadString(); s.Code = r.ReadInt32(); s.Owner = r.ReadString(); if (s.Code < 0 || s.Code > 255) return; next.Add(s); }
            Rectangle[] at = Cfg.Place; if (r.BaseStream.Position < r.BaseStream.Length) { int m = r.ReadInt32(); if (m == n) { at = new Rectangle[n]; for (int i = 0; i < n; i++) at[i] = new Rectangle(r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32()); } }
            lock (gate) { if (v <= version) return; version = v; Cfg.Place = at; } Log.Write("Scene: " + label + ", keyboard on " + f);
            string[] had = layout == null ? new string[0] : layout.Owners; List<Mon> ms = mons.List(); Layout l = new Layout(); l.Me = Cfg.Name; l.Rects = ms.ConvertAll<Rectangle>(delegate(Mon m) { return m.Bounds; }).ToArray(); l.SlotOf = Layout.MatchSlots(ms, next); l.Owners = next.ConvertAll<string>(delegate(Slot s) { return s.Owner; }).ToArray(); if (at.Length == n) l.Place = at; layout = l;
            Switch(next, had); Focus(f, -1, 0, 0);
        }
        // A thread for each monitor, so they change together. The ones that change hands go at once; after that, a look at whether it worked and stayed.
        void Switch(List<Slot> next, string[] had)
        {
            long v = Interlocked.Read(ref version); List<Mon> ms = mons.List(); int[] map = Layout.MatchSlots(ms, next); bool[] go = new bool[next.Count]; bool some = false;
            for (int i = 0; i < go.Length; i++) { go[i] = had.Length != go.Length || !Same(had[i], next[i].Owner); some |= go[i]; } if (!some) for (int i = 0; i < go.Length; i++) go[i] = true;
            for (int i = 0; i < ms.Count; i++)
            {
                if (map[i] < 0 || next[map[i]].Code == 0) continue; Mon m = ms[i]; int slot = map[i], want = next[slot].Code; bool now = go[slot];
                Thread t = new Thread(delegate()
                {
                    try
                    {
                        if (now) Log.Write("Monitor " + (slot + 1) + " -> " + Inputs.Name(want) + (mons.SetInput(m, want) ? "" : ", no reply"));
                        foreach (int wait in new int[] { now ? 1500 : 0, 2500 }) { Thread.Sleep(wait); if (v != Interlocked.Read(ref version)) return; int is_ = mons.GetInput(m); if (is_ <= 0 || is_ == want || v != Interlocked.Read(ref version)) continue; Log.Write("Monitor " + (slot + 1) + " says " + Inputs.Name(is_) + ", so again: " + Inputs.Name(want)); mons.SetInput(m, want); }
                    }
                    catch (Exception e) { Log.Write("Monitor " + (slot + 1) + ": " + e.Message); }
                }); t.IsBackground = true; t.Start();
            }
        }

        // ---- clipboard: text, pictures and files

        class Data { public string Text; public byte[] Png; public string[] Files; public string Mark { get { return Text ?? (Files != null ? string.Join("\n", Files) : Png == null ? "" : Png.Length + "/" + BitConverter.ToString(System.Security.Cryptography.MD5.Create().ComputeHash(Png))); } } }
        Data clip = new Data(); string id = ""; int job; readonly HashSet<string> has = new HashSet<string>(StringComparer.OrdinalIgnoreCase); readonly HashSet<string> inbox = new HashSet<string>();
        void ClipLoop() { while (true) { Thread.Sleep(700); if (!Cfg.ShareClipboard) continue; try { Look(); } catch (Exception e) { Log.Write("Clipboard: " + e.Message); Thread.Sleep(5000); } } }
        void Look()
        {
            if (!x.ClipChanged()) return; Data d = new Data(); if (Cfg.ShareFiles) d.Files = x.GetFiles(); if (d.Files == null || d.Files.Length == 0) { d.Files = null; d.Text = x.GetText(); if (string.IsNullOrEmpty(d.Text)) { d.Text = null; d.Png = x.GetPng(); } } if (d.Mark == "" || d.Text != null && d.Text.Length > 5000000) return;
            lock (has) { if (d.Mark == clip.Mark) return; clip = d; id = Cfg.Name + "/" + DateTime.UtcNow.Ticks; has.Clear(); } if (d.Files == null) foreach (Peer p in Net.All()) if (Same(p.Name, focus) || p.KeyboardHere) SendClip(p.Name);
        }
        void SendClip(string to)
        {
            Peer p = Net.Find(to); if (p == null || !Cfg.ShareClipboard || !Trust.Can(p, May.ReadClip)) return; Data d; string i; lock (has) { if (clip.Mark == "" || clip.Files != null && !Trust.Can(p, May.Files) || !has.Add(to)) return; d = clip; i = id; }
            ThreadPool.QueueUserWorkItem(delegate { try { lock (this) Send(p, d, i); } catch (Exception e) { Log.Write("Clipboard to " + to + ": " + e.Message); lock (has) has.Remove(to); } });
        }
        void Bulk(Peer p, Msg t, int j, Action<BinaryWriter> more) { Packet k = new Packet(t); k.W.Write(j); more(k.W); Net.SendBulk(p, 1, k); }
        void Send(Peer p, Data d, string i)
        {
            MemoryStream m = new MemoryStream(); BinaryWriter w = new BinaryWriter(m); w.Write(d.Text != null); if (d.Text != null) { byte[] b = Encoding.UTF8.GetBytes(d.Text.Replace("\r\n", "\n").Replace("\n", "\r\n")); w.Write(b.Length); w.Write(b); } w.Write(false); w.Write(false); w.Write(d.Png != null); if (d.Png != null) { w.Write(d.Png.Length); w.Write(d.Png); } w.Flush(); byte[] all = m.ToArray(); int j = Interlocked.Increment(ref job);
            List<KeyValuePair<string, string>> l = new List<KeyValuePair<string, string>>(); long total = 0; if (d.Files != null) foreach (string f in d.Files) Walk(f, Path.GetFileName(f.TrimEnd('/')), l, ref total); if (total > (long)Cfg.MaxFileMB << 20) { Say("Too big to copy across", (total >> 20) + " MB"); return; }
            Bulk(p, Msg.ClipBegin, j, delegate(BinaryWriter o) { o.Write((long)all.Length); o.Write(d.Files != null); o.Write(total); o.Write(""); o.Write(i); });
            for (int a = 0; a < all.Length; a += 1 << 19) { int at = a, n = Math.Min(1 << 19, all.Length - a); Bulk(p, Msg.ClipPart, j, delegate(BinaryWriter o) { o.Write(n); o.Write(all, at, n); }); }
            byte[] buf = new byte[1 << 19]; foreach (KeyValuePair<string, string> f in l) { Bulk(p, Msg.FileBegin, j, delegate(BinaryWriter o) { o.Write(f.Value); o.Write(f.Key == null); }); if (f.Key == null) continue; using (FileStream s = File.OpenRead(f.Key)) { int n; while ((n = s.Read(buf, 0, buf.Length)) > 0) { if (i != id) { Bulk(p, Msg.ClipEnd, j, delegate(BinaryWriter o) { o.Write(""); o.Write(false); }); return; } int c = n; Bulk(p, Msg.FilePart, j, delegate(BinaryWriter o) { o.Write(c); o.Write(buf, 0, c); }); } } }
            Bulk(p, Msg.ClipEnd, j, delegate(BinaryWriter o) { o.Write(""); o.Write(true); });
        }
        static void Walk(string path, string rel, List<KeyValuePair<string, string>> l, ref long total) { if (l.Count > 20000 || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return; if (Directory.Exists(path)) { l.Add(new KeyValuePair<string, string>(null, rel)); foreach (string d in Directory.GetFileSystemEntries(path)) Walk(d, rel + "\\" + Path.GetFileName(d), l, ref total); } else { total += new FileInfo(path).Length; l.Add(new KeyValuePair<string, string>(path, rel)); } }
        // Plain names below our own folder, or null.
        public static string Safe(string rel) { string[] p = (rel ?? "").Split('\\', '/'); foreach (string s in p) { if (s.Trim(' ', '.') == "") return null; foreach (char c in s) if (c < 32) return null; } return string.Join("/", p); }

        class In { public int Id; public MemoryStream Data = new MemoryStream(); public long Want, Total, Got; public bool Files; public string Dir, Token, Mark; public FileStream Open; public List<string> Top = new List<string>(); }
        readonly Dictionary<Peer, In> coming = new Dictionary<Peer, In>();
        void OnBulk(Peer p, Msg t, BinaryReader r)
        {
            if (views != null && (t >= Msg.WinOpen && t <= Msg.WinClose || t == Msg.DeskList || t == Msg.DeskThumb)) { if (Trust.Can(p, May.Windows)) views.OnBulk(p, t, r); return; }
            if (t < Msg.ClipBegin || t > Msg.ClipEnd) return; int j = r.ReadInt32(); In i; lock (coming) coming.TryGetValue(p, out i);
            if (t == Msg.ClipBegin)
            {
                if (i != null && i.Open != null) i.Open.Dispose(); i = new In(); i.Id = j; i.Want = r.ReadInt64(); i.Files = r.ReadBoolean(); i.Total = r.ReadInt64(); i.Token = r.ReadString(); i.Mark = r.ReadString(); bool wanted = i.Token == ""; for (int n = 0; n < 150 && !wanted; n++) { lock (inbox) wanted = inbox.Contains(i.Token); if (!wanted) Thread.Sleep(20); }      // the files can overtake the message about them
                if (!wanted || !Trust.Can(p, i.Files || i.Token != "" ? May.Files : May.WriteClip) || i.Token == "" && !Cfg.ShareClipboard || i.Files && !Cfg.ShareFiles || i.Want > 100 << 20 || i.Total > (long)Cfg.MaxFileMB << 20) i = null; else if (i.Files) { i.Dir = Path.Combine(Path.GetTempPath(), "deskflip-" + Environment.UserName, DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + j); Directory.CreateDirectory(i.Dir); Program.Private(Path.GetDirectoryName(i.Dir)); }
                lock (coming) coming[p] = i; return;
            }
            if (i == null || i.Id != j) return;
            if (t == Msg.ClipPart) { int n = r.ReadInt32(); if (i.Data.Length + n <= i.Want) i.Data.Write(r.ReadBytes(n), 0, n); }
            else if (t == Msg.FileBegin) { if (i.Open != null) { i.Open.Dispose(); i.Open = null; } string rel = Safe(r.ReadString()); bool dir = r.ReadBoolean(); if (rel == null || !i.Files) return; string full = Path.Combine(i.Dir, rel); if (rel.IndexOf('/') < 0) i.Top.Add(full); if (dir) Directory.CreateDirectory(full); else i.Open = new FileStream(full, FileMode.Create, FileAccess.Write); }
            else if (t == Msg.FilePart) { int n = r.ReadInt32(); i.Got += n; if (i.Open != null && i.Got <= i.Total + (64 << 20)) i.Open.Write(r.ReadBytes(n), 0, n); }
            else
            {
                if (i.Open != null) i.Open.Dispose(); lock (coming) coming.Remove(p); r.ReadString(); if (!r.ReadBoolean()) return;
                if (i.Token != "") { lock (inbox) inbox.Remove(i.Token); string home = Path.Combine(Environment.GetEnvironmentVariable("HOME") ?? "/tmp", "Downloads", "From " + p.Name); Directory.CreateDirectory(home); foreach (string f in i.Top) { string to = Path.Combine(home, Path.GetFileName(f)); for (int n = 2; File.Exists(to) || Directory.Exists(to); n++) to = Path.Combine(home, Path.GetFileNameWithoutExtension(f) + " (" + n + ")" + Path.GetExtension(f)); if (Directory.Exists(f)) Directory.Move(f, to); else File.Move(f, to); } Say("Files from " + p.Name, i.Top.Count + " in Downloads"); return; }
                Data d = new Data(); if (i.Files) d.Files = i.Top.ToArray(); else { i.Data.Position = 0; BinaryReader c = new BinaryReader(i.Data); if (c.ReadBoolean()) d.Text = Encoding.UTF8.GetString(c.ReadBytes(c.ReadInt32())).Replace("\r\n", "\n"); for (int n = 0; n < 2; n++) if (c.ReadBoolean()) c.ReadBytes(c.ReadInt32()); if (c.ReadBoolean()) d.Png = c.ReadBytes(c.ReadInt32()); }
                if (d.Mark == "") return; lock (has) { clip = d; id = i.Mark; has.Clear(); has.Add(p.Name); } bool ok = d.Files != null ? x.PutFiles(d.Files) : d.Text != null ? x.PutText(d.Text) : x.PutPng(d.Png); Packet a = new Packet(Msg.ClipGot); a.W.Write(i.Mark); a.W.Write(ok); p.Send(a);
            }
        }
    }

    static partial class Program
    {
        public const string Version = "VERSION";
        [DllImport("libc")] static extern int chmod(string p, int m);
        static string Prompt(string q, string or) { Console.Write(q + (or == "" ? ": " : " [" + or + "]: ")); string a = (Console.ReadLine() ?? "").Trim(); return a == "" ? or : a; }
        public static void Private(string p) { try { chmod(p, 448); } catch { } }
        static int Main(string[] a)
        {
            string c = a.Length > 0 ? a[0] : "help"; Directory.CreateDirectory(Config.Dir); chmod(Config.Dir, 448); string rest = a.Length > 1 ? string.Join(" ", a, 1, a.Length - 1) : "";
            if (c == "setup") return Setup(rest); if (c == "status") { string f = Path.Combine(Config.Dir, "status.txt"); Console.Write(File.Exists(f) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(f)).TotalSeconds < 10 ? File.ReadAllText(f) : "DeskFlip isn't running. Start it with: " + StartIt + "\n"); return 0; }
            if (c == "windows" || c == "settings" && rest != "file") rest = "now"; if (c == "allow" || c == "remove" || c == "layout" || c == "windows" || c == "settings" && rest == "now") { File.AppendAllText(LiteEngine.Notes, c + " " + rest + "\n"); Console.WriteLine("Asked."); return 0; }
            if (c == "run") Program.Introduce(a); if (c == "learn" || c == "run") { if (!Config.Exists) { Console.WriteLine("Run this first: deskflip setup"); return 1; } Config g = Config.Load(); chmod(Config.FilePath, 384); LiteEngine e = new LiteEngine(g); if (c == "learn") { Console.WriteLine(e.Learn()); return 0; } if (g.Wires.Count == 0) Log.Write(e.Learn()); e.Start(); Log.Write("Started " + Version + " as " + g.Name + " on " + OsName + ", inputs " + Wire.Join(g.Wires)); Thread.Sleep(Timeout.Infinite); }
            if (c == "update") { try { if (Fresh.Now(Console.WriteLine)) { Console.WriteLine(Program.Restart()); } return 0; } catch (Exception e) { Console.WriteLine(e.Message); return 1; } }
            if (c == "settings") { Console.WriteLine(Config.FilePath + "\nChange it, then restart DeskFlip."); Desktop().Open(Config.FilePath); return 0; }
            if (c == "selftest") return SelfTest();
            Console.WriteLine("DeskFlip " + Version + " for " + OsName + "\n\n  deskflip setup         name this PC and pair it\n  deskflip run           run it (the service does this for you)\n  deskflip status        who's connected, and who's waiting\n  deskflip allow <pc>    let a waiting PC in\n  deskflip remove <pc>   cut one off\n  deskflip settings      open the settings in your browser\n  deskflip windows       pick a window from another PC to show here\n  deskflip layout 1      switch to a saved layout, 1 to 9, or home (on the PC with the keyboard)\n  deskflip update        get the newest version\n  deskflip settings      open the settings file\n  deskflip learn         read which inputs this PC is on again"); return c == "help" ? 0 : 1;
        }
        static int Setup(string code)
        {
            if (Desktop().Trouble != "") Console.WriteLine(Desktop().Trouble + "\n");
            Config c = Config.Exists ? Config.Load() : new Config(); c.Name = Config.CleanName(Prompt("Name for this PC", c.Name != "" ? c.Name : Environment.MachineName)); c.PairingCode = Config.NormalizeCode(code != "" ? code : Prompt("Pairing code, from DeskFlip's PCs page on Windows", c.PairingCode)); if (c.Name == "" || c.PairingCode.Length != 20) { Console.WriteLine("That code should have 20 letters and digits."); return 1; }
            c.IdentityKey = c.IdentityKey == "" ? Identity.Create(2048) : c.IdentityKey; c.KeyboardHere = Prompt("Is the keyboard you want to share plugged into this PC? (y/n)", c.KeyboardHere ? "y" : "n").ToLowerInvariant().StartsWith("y"); c.Save(); chmod(Config.FilePath, 384); LiteEngine e = new LiteEngine(c); Console.WriteLine(e.Learn()); e.Net.Joined += delegate(Peer p) { Console.WriteLine("Connected to " + p.Name + "."); };
            e.Ask = delegate(Peer p) { new Thread(delegate() { string y = Prompt("\n" + p.Name + " wants to connect. Do both PCs show " + e.Trust.CompareWith(p) + "? Allow it (y/n)", "n"); if (y.ToLowerInvariant().StartsWith("y")) { e.Trust.Allow(p); Console.WriteLine("Allowed. Now allow this PC on " + p.Name + " too, if it asks."); } }) { IsBackground = true }.Start(); };
            e.Start(); Console.WriteLine("Looking for your other PCs. Press Ctrl+C when they're connected, then: " + StartIt + ""); Thread.Sleep(Timeout.Infinite); return 0;
        }
    }
}
