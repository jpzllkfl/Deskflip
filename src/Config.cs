// Settings, stored in %APPDATA%\DeskFlip\deskflip.ini, plus a small log.
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace DeskFlip
{
#if NETCOREAPP
    enum DataProtectionScope { CurrentUser, LocalMachine }
#endif
    // Work for another thread. If it fails, that piece of work is lost and noted, not the whole program.
    static class Later { public static void Do(Action a) { System.Threading.ThreadPool.QueueUserWorkItem(delegate { try { a(); } catch (Exception e) { Log.Write("Problem: " + e); } }); } }

    static class Log
    {
        static readonly object gate = new object();
        public static string FilePath { get { return Path.Combine(Config.Dir, "deskflip.log"); } }
        // Never pass keystrokes or clipboard text to this.
        public static void Write(string s)
        {
            lock (gate)
            {
                try
                {
                    Directory.CreateDirectory(Config.Dir);
                    FileInfo f = new FileInfo(FilePath);
                    if (f.Exists && f.Length > 512 * 1024) { File.Copy(FilePath, FilePath + ".old", true); File.Delete(FilePath); }
                    File.AppendAllText(FilePath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff ") + s + "\r\n");
                }
                catch { }
            }
        }
    }

    // One monitor as seen by one PC: which monitor, and which of its inputs that PC is plugged into.
    class Wire
    {
        public string Serial = "";
        public int Code;

        public static string Join(List<Wire> w)
        {
            List<string> s = new List<string>();
            foreach (Wire x in w) s.Add(x.Serial + ":" + x.Code);
            return string.Join(" | ", s.ToArray());
        }
        public static List<Wire> Parse(string s)
        {
            List<Wire> r = new List<Wire>();
            foreach (string part in (s ?? "").Split('|'))
            {
                string t = part.Trim();
                int c = t.LastIndexOf(':');
                int code;
                if (c < 0 || !int.TryParse(t.Substring(c + 1).Trim(), out code) || code < 0 || code > 255) continue;
                Wire w = new Wire(); w.Serial = t.Substring(0, c).Trim(); w.Code = code;
                r.Add(w);
            }
            return r;
        }
    }

    class Config
    {
        static string OldDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DeskFlip"); } }
        static readonly string[] kept = { "deskflip.ini", "signing.key", "connections.txt" };
        public static string Dir = Home();      // after the list above, which it needs
        static string Home()
        {
            string d = Environment.GetEnvironmentVariable("DESKFLIP_DIR"); if (d != null) return d;
#if !LINUX
            // Installed and running as administrator: beside the program, where nothing less can change who's allowed in.
            try { d = Secure.SettingsDir(); if (d != null) { Take(OldDir, d); return d; } } catch (Exception e) { try { File.AppendAllText(Path.Combine(OldDir, "deskflip.log"), "Settings stay where they were: " + e.Message + "\r\n"); } catch { } }
#endif
            return OldDir;
        }
        // Copied first, removed after. A PC is never left with neither.
        public static void Take(string from, string to) { foreach (string f in kept) { string a = Path.Combine(from, f), b = Path.Combine(to, f); if (!File.Exists(a) || File.Exists(b)) continue; File.Copy(a, b); if (new FileInfo(b).Length == new FileInfo(a).Length) File.Delete(a); } }
        public static void GiveBack() { if (Dir != OldDir && Environment.GetEnvironmentVariable("DESKFLIP_DIR") == null) { Directory.CreateDirectory(OldDir); Take(Dir, OldDir); } }
        public static string FilePath { get { return Path.Combine(Dir, "deskflip.ini"); } }

        public string Name = "";
        public string PairingCode = "";
        public bool KeyboardHere;
        public bool ShareInput = true, ShareClipboard = true, CrossEdges = true;
        public bool ShareFiles = true, ShareWindows = true, BringWindows = true;
        public bool UseTailscale = true, AutoUpdate = true, Dock = true, Tips = true, KeepAwake = true;
        public readonly Dictionary<string, string> Macs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public int MaxFileMB = 2048;
        // This PC's own key, the PCs allowed to connect, and the ones turned away. By key, not name.
        public string IdentityKey = ""; public long TrustUntil; public bool ReadOnly; public static Action<Config> Saved;
        public readonly Dictionary<string, Friend> Friends = new Dictionary<string, Friend>(); public readonly Dictionary<string, string> Blocked = new Dictionary<string, string>();
        public string Hotkey = "ctrl+alt";
        public int Port = 47800;
        public List<string> Peers = new List<string>();
        public List<Wire> Wires = new List<Wire>();
        public List<Rule> Rules = new List<Rule>(); public List<Spot> Spots = new List<Spot>();      // copied and swapped, never changed in place
        public readonly Dictionary<string, string> Phones = new Dictionary<string, string>(); public bool PhoneOn, PhoneSees, PhoneTypes, PhoneGives = true, Throw = true, History = true, NewPCs = true, Glow = true, Links = true, TestVersions, CtrlIsCmd = true, ShareNotes; public string SkipVersion = "", Microphone = "", Speakers = "", Camera = "";
        public System.Drawing.Rectangle[] Place = new System.Drawing.Rectangle[0];      // where each shared monitor sits on the desk, as Windows last saw them all
        // Settings an administrator has fixed, from the registry. They win over the file and can't be changed in the app.
        public readonly HashSet<string> Fixed = new HashSet<string>();
        public SortedDictionary<int, string> Scenes = new SortedDictionary<int, string>(), Kept = new SortedDictionary<int, string>();      // Kept: layouts that bring their windows along, with brightness and contrast
        public Dictionary<string, List<Wire>> KnownPeers = new Dictionary<string, List<Wire>>(StringComparer.OrdinalIgnoreCase);

        public static bool Exists { get { return File.Exists(FilePath); } }

        public static string NewPairingCode()
        {
            const string abc = "ABCDEFGHJKMNPQRSTVWXYZ23456789ab"; // 32 symbols, last two mapped below
            byte[] b = new byte[20];
            using (RandomNumberGenerator g = RandomNumberGenerator.Create()) g.GetBytes(b);
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < b.Length; i++)
            {
                if (i > 0 && i % 5 == 0) sb.Append('-');
                char c = abc[b[i] & 31];
                sb.Append(c == 'a' ? 'U' : c == 'b' ? '0' : c);
            }
            return sb.ToString();
        }

        public static string Grouped(string c) { return c.Length != 20 ? c : c.Substring(0, 5) + "-" + c.Substring(5, 5) + "-" + c.Substring(10, 5) + "-" + c.Substring(15); }

        public static string NormalizeCode(string s)
        {
            StringBuilder sb = new StringBuilder();
            foreach (char c in (s ?? "").ToUpperInvariant()) if (char.IsLetterOrDigit(c)) sb.Append(c == 'O' ? '0' : c);
            return sb.ToString();
        }

        public static string CleanName(string s)
        {
            StringBuilder sb = new StringBuilder();
            foreach (char c in s ?? "") if (char.IsLetterOrDigit(c) || c == ' ' || c == '-' || c == '_') sb.Append(c);
            string r = sb.ToString().Trim();
            return r.Length > 24 ? r.Substring(0, 24).Trim() : r;
        }

        static bool Yes(string v) { v = v.ToLowerInvariant(); return v == "yes" || v == "true" || v == "1" || v == "on"; }
        static string YN(bool b) { return b ? "yes" : "no"; }

        public static Config Load() { return Load(FilePath, DataProtectionScope.CurrentUser); }
        public static Config Load(string file, DataProtectionScope scope)
        {
            Config c = Parse(file, scope);
            if (c.IdentityKey == "") { c.IdentityKey = Identity.Create(2048); if (!c.ReadOnly && c.PairingCode != "") c.TrustUntil = DateTime.UtcNow.AddMinutes(30).Ticks; if (scope == DataProtectionScope.CurrentUser) c.Save(); }
            return c;
        }
        static Config Parse(string file, DataProtectionScope scope)
        {
            Config c = new Config(); foreach (string raw in File.ReadAllLines(file)) c.Line(raw, scope); c.Policy(); return c;
        }
        static readonly string[] fixable = { "share_input", "share_clipboard", "share_files", "share_windows", "use_tailscale", "auto_update", "test_versions", "phone", "phone_sees", "phone_types", "phone_files", "notifications", "glow", "history", "new_pcs", "max_file_mb", "keep_awake", "cross_edges", "dock" };
        const string PolicyKey = "SOFTWARE\\Policies\\DeskFlip";
        public void Policy()
        {
#if !LINUX
            try { using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64).OpenSubKey(PolicyKey)) { Fixed.Clear(); if (k == null) return; foreach (string n in fixable) { object v = k.GetValue(n); if (v == null) continue; Line(n + " = " + v, DataProtectionScope.CurrentUser); Fixed.Add(n); } } } catch (Exception e) { Log.Write("Policy: " + e.Message); }
#endif
        }
        void Line(string raw, DataProtectionScope scope)
        {
                Config c = this; string line = raw.Trim(); int eq = line.IndexOf('=');
                if (line == "" || line[0] == ';' || line[0] == '#' || eq < 1) return;
                string k = line.Substring(0, eq).Trim(), v = line.Substring(eq + 1).Trim();
                string kl = k.ToLowerInvariant();
                int n;
                if (kl == "name") c.Name = CleanName(v);
                else if (kl == "pairing") c.PairingCode = Unprotect(v, scope);
                else if (kl == "identity") c.IdentityKey = Unprotect(v, scope);
                else if (kl == "trust_until") long.TryParse(v, out c.TrustUntil);
                else if (kl.StartsWith("allow.")) { string[] x = v.Split('|'); Friend f = new Friend(); f.Name = CleanName(x[0]); if (x.Length > 1) f.Deny = x[1].Trim(); f.Hear = x.Length > 2 && x[2].Trim() == "hear"; if (x.Length > 3 && x[3].Trim() != "") f.When = x[3].Trim()[0]; if (x.Length > 4) long.TryParse(x[4], out f.Until); if (x.Length > 5 && int.TryParse(x[5], out n)) f.Vol = Math.Max(0, Math.Min(100, n)); f.Mute = x.Length > 6 && x[6].Trim() == "mute"; f.Calls = x.Length > 7 && x[7].Trim() == "calls"; if (kl.Length == 70) c.Friends[kl.Substring(6)] = f; }
                else if (kl.StartsWith("block.")) { if (kl.Length == 70) c.Blocked[kl.Substring(6)] = CleanName(v); }
                else if (kl == "phone") c.PhoneOn = Yes(v);
                else if (kl == "phone_sees") c.PhoneSees = Yes(v);
                else if (kl == "phone_types") c.PhoneTypes = Yes(v);
                else if (kl == "phone_files") c.PhoneGives = Yes(v);
                else if (kl == "throw") c.Throw = Yes(v);
                else if (kl == "mac_ctrl_is_cmd") c.CtrlIsCmd = Yes(v);
                else if (kl == "notifications") c.ShareNotes = Yes(v);
                else if (kl == "microphone") c.Microphone = v; else if (kl == "speakers") c.Speakers = v; else if (kl == "camera") c.Camera = v;
                else if (kl == "glow") c.Glow = Yes(v); else if (kl == "links") c.Links = Yes(v);
                else if (kl == "history") c.History = Yes(v);
                else if (kl == "new_pcs") c.NewPCs = Yes(v);
                else if (kl.StartsWith("phone.")) { if (kl.Length == 70) c.Phones[kl.Substring(6)] = v; }
                else if (kl.StartsWith("auto.")) { Rule q = Rule.Parse(v); if (q != null) c.Rules.Add(q); }
                else if (kl.StartsWith("open.")) { Spot q = Spot.Parse(v); if (q != null) c.Spots.Add(q); }
                else if (kl == "desk") { List<System.Drawing.Rectangle> d = new List<System.Drawing.Rectangle>(); foreach (string q in v.Split('|')) { string[] m = q.Trim().Split(' '); int m0, m1, m2, m3; if (m.Length == 4 && int.TryParse(m[0], out m0) && int.TryParse(m[1], out m1) && int.TryParse(m[2], out m2) && int.TryParse(m[3], out m3)) d.Add(new System.Drawing.Rectangle(m0, m1, m2, m3)); } c.Place = d.ToArray(); }
                else if (kl == "keyboard_here") c.KeyboardHere = Yes(v);
                else if (kl == "share_input") c.ShareInput = Yes(v);
                else if (kl == "share_clipboard") c.ShareClipboard = Yes(v);
                else if (kl == "cross_edges") c.CrossEdges = Yes(v);
                else if (kl == "share_files") c.ShareFiles = Yes(v);
                else if (kl == "share_windows") c.ShareWindows = Yes(v);
                else if (kl == "bring_windows") c.BringWindows = Yes(v);
                else if (kl == "use_tailscale") c.UseTailscale = Yes(v);
                else if (kl == "auto_update") c.AutoUpdate = Yes(v); else if (kl == "test_versions") c.TestVersions = Yes(v); else if (kl == "skip_version") c.SkipVersion = v;
                else if (kl == "dock") c.Dock = Yes(v);
                else if (kl == "keep_awake") c.KeepAwake = Yes(v);
                else if (kl.StartsWith("mac.")) { if (v != "") c.Macs[k.Substring(4)] = v; }
                else if (kl == "tips") c.Tips = Yes(v);
                else if (kl == "max_file_mb") { if (int.TryParse(v, out n) && n > 0) c.MaxFileMB = n; }
                else if (kl == "hotkey") c.Hotkey = v;
                else if (kl == "port") { if (int.TryParse(v, out n) && n > 0 && n < 65536) c.Port = n; }
                else if (kl == "peers") { foreach (string p in v.Split(',')) if (p.Trim() != "") c.Peers.Add(p.Trim()); }
                else if (kl == "inputs") c.Wires = Wire.Parse(v);
                else if (kl.StartsWith("scene.")) { if (int.TryParse(kl.Substring(6), out n) && n >= 1 && n <= 9 && v != "") c.Scenes[n] = v; }
                else if (kl.StartsWith("windows.")) { if (int.TryParse(kl.Substring(8), out n) && n >= 1 && n <= 9) c.Kept[n] = v; }
                else if (kl.StartsWith("peer.")) c.KnownPeers[k.Substring(5)] = Wire.Parse(v);
        }

        readonly object saveLock = new object();
        public void Save() { if (ReadOnly) return; if (Fixed.Count > 0) Policy(); lock (saveLock) { string s = Write(DataProtectionScope.CurrentUser); Directory.CreateDirectory(Dir); Store(s); } Action<Config> a = Saved; if (a != null) a(this); }
        public string Write(DataProtectionScope scope)
        {
            if (IdentityKey == "") IdentityKey = Identity.Create(2048);
            StringBuilder b = new StringBuilder();
            b.AppendLine("; DeskFlip settings. Edit, save, then choose Restart from the tray menu.");
            b.AppendLine("name = " + Name);
            b.AppendLine("; The PC your keyboard and mouse are plugged into. Exactly one PC should say yes.");
            b.AppendLine("keyboard_here = " + YN(KeyboardHere));
            b.AppendLine("; Set to no if you use Mouse Without Borders or Deskflow for keyboard and mouse.");
            b.AppendLine("share_input = " + YN(ShareInput));
            b.AppendLine("; Copies text and pictures to the PC you switch to. Password manager entries are skipped.");
            b.AppendLine("share_clipboard = " + YN(ShareClipboard));
            b.AppendLine("; Copied files come along too, up to this many MB in total.");
            b.AppendLine("share_files = " + YN(ShareFiles));
            b.AppendLine("max_file_mb = " + MaxFileMB);
            b.AppendLine("; Let windows be dragged to, or sent to, another PC's screen.");
            b.AppendLine("share_windows = " + YN(ShareWindows));
            b.AppendLine("; When this PC gives up one of its screens, move the windows there to the one it keeps.");
            b.AppendLine("bring_windows = " + YN(BringWindows));
            b.AppendLine("; Connect to PCs signed in to the same Tailscale account, wherever they are. No pairing code needed.");
            b.AppendLine("use_tailscale = " + YN(UseTailscale));
            b.AppendLine("; Install new versions by itself while nobody is using the PC.");
            b.AppendLine("auto_update = " + YN(AutoUpdate)); b.AppendLine("; Also get versions that are still being tried out."); b.AppendLine("test_versions = " + YN(TestVersions)); if (SkipVersion != "") b.AppendLine("skip_version = " + SkipVersion);
            b.AppendLine("; The bar with your PCs that drops down from the top of the screen.");
            b.AppendLine("dock = " + YN(Dock));
            b.AppendLine("; While you're using one PC on this desk, keep the others awake too.");
            b.AppendLine("keep_awake = " + YN(KeepAwake));
            b.AppendLine("tips = " + YN(Tips));
            b.AppendLine("; Move the mouse between PCs at the screen edge in split scenes.");
            b.AppendLine("cross_edges = " + YN(CrossEdges));
            b.AppendLine("; Hold these with 1-9. Any mix of ctrl, alt, shift, win.");
            b.AppendLine("hotkey = " + Hotkey);
            b.AppendLine();
            b.AppendLine("; Scenes, used on the keyboard PC. One name puts that PC on its monitors.");
            b.AppendLine("; Two names split them, left | right.");
            lock (Scenes) foreach (KeyValuePair<int, string> s in Scenes) b.AppendLine("scene." + s.Key + " = " + s.Value);
            lock (Kept) foreach (KeyValuePair<int, string> s in Kept) b.AppendLine("windows." + s.Key + " = " + s.Value);
            b.AppendLine();
            b.AppendLine("; This PC's cables, left to right, as monitor:input.");
            b.AppendLine("; 15 = DisplayPort 1, 16 = DisplayPort 2, 17 = HDMI 1, 18 = HDMI 2, 27 = USB-C on many Dells.");
            b.AppendLine("inputs = " + Wire.Join(Wires));
            b.AppendLine();
            b.AppendLine("; PCs normally find each other. If they can't, list IP addresses here, comma separated.");
            b.AppendLine("peers = " + string.Join(", ", Peers.ToArray()));
            b.AppendLine("port = " + Port);
            b.AppendLine();
            b.AppendLine("; Things that happen by themselves: a time or a program, then a command. See docs/commands.md.");
            for (int i = 0; i < Rules.Count; i++) b.AppendLine("auto." + (i + 1) + " = " + Rules[i]);
            b.AppendLine("; Programs whose windows always open on one PC and screen.");
            for (int i = 0; i < Spots.Count; i++) b.AppendLine("open." + (i + 1) + " = " + Spots[i]);
            b.AppendLine("; The page for your phone, and what you've copied lately (kept in memory only).");
            b.AppendLine("phone = " + YN(PhoneOn)); b.AppendLine("history = " + YN(History));
            b.AppendLine("; Let a connected phone or tablet look at this PC's screen."); b.AppendLine("phone_sees = " + YN(PhoneSees));
            b.AppendLine("; Let it move the mouse and type, over Tailscale only, where nobody can listen in."); b.AppendLine("phone_types = " + YN(PhoneTypes));
            b.AppendLine("; Let it send photos, files and links."); b.AppendLine("phone_files = " + YN(PhoneGives));
            b.AppendLine("; Let go of a window mid-flick and it flies to the next screen that way."); b.AppendLine("throw = " + YN(Throw));
            b.AppendLine("; Send this PC's notifications to your other PCs."); b.AppendLine("notifications = " + YN(ShareNotes));
            b.AppendLine("; What this PC uses for sound and calls, by the names Windows shows. Empty is Windows' own choice."); b.AppendLine("microphone = " + Microphone); b.AppendLine("speakers = " + Speakers); b.AppendLine("camera = " + Camera);
            b.AppendLine("; A line of light round the screen the mouse has just arrived on."); b.AppendLine("glow = " + YN(Glow)); b.AppendLine("; Click a browser window, then a link in another window: it opens in that browser, also on another PC."); b.AppendLine("links = " + YN(Links)); if (!CtrlIsCmd) b.AppendLine("mac_ctrl_is_cmd = no");
            if (!NewPCs) b.AppendLine("new_pcs = no");
            lock (Phones) foreach (KeyValuePair<string, string> f in Phones) b.AppendLine("phone." + f.Key + " = " + f.Value);
            if (Place.Length > 0) b.AppendLine("desk = " + string.Join(" | ", Array.ConvertAll<System.Drawing.Rectangle, string>(Place, delegate(System.Drawing.Rectangle q) { return q.X + " " + q.Y + " " + q.Width + " " + q.Height; })));
            b.AppendLine();
            b.AppendLine("; Written by DeskFlip. The pairing code is encrypted for this Windows user.");
            b.AppendLine("pairing = " + Protect(PairingCode, scope));
            b.AppendLine("identity = " + Protect(IdentityKey, scope));
            if (TrustUntil > DateTime.UtcNow.Ticks) b.AppendLine("trust_until = " + TrustUntil);
            b.AppendLine("; PCs that may connect, by the key each one proves it has. Change these in the app.");
            foreach (KeyValuePair<string, Friend> f in new Dictionary<string, Friend>(Friends)) b.AppendLine("allow." + f.Key + " = " + f.Value.Name + " | " + f.Value.Deny + " | " + (f.Value.Hear ? "hear" : "") + " | " + f.Value.When + " | " + f.Value.Until + " | " + f.Value.Vol + " | " + (f.Value.Mute ? "mute" : "") + (f.Value.Calls ? " | calls" : ""));
            foreach (KeyValuePair<string, string> f in new Dictionary<string, string>(Blocked)) b.AppendLine("block." + f.Key + " = " + f.Value);
            foreach (KeyValuePair<string, List<Wire>> p in KnownPeers) b.AppendLine("peer." + p.Key + " = " + Wire.Join(p.Value));
            lock (Macs) foreach (KeyValuePair<string, string> m in Macs) b.AppendLine("mac." + m.Key + " = " + m.Value);
            return b.ToString();
        }
        void Store(string s)
        {
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, s);
            if (File.Exists(FilePath)) File.Delete(FilePath);
            File.Move(tmp, FilePath);
        }

        static string Protect(string s, DataProtectionScope scope)
        {
#if NETCOREAPP
            return "plain:" + Convert.ToBase64String(Encoding.UTF8.GetBytes(s));      // the file itself is for you alone
#else
            return Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(s), null, scope));
#endif
        }
        static string Unprotect(string s, DataProtectionScope scope)
        {
            try
            {
#if NETCOREAPP
                return s.StartsWith("plain:") ? Encoding.UTF8.GetString(Convert.FromBase64String(s.Substring(6))) : "";
#else
                return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(s), null, scope));
#endif
            }
            catch { return ""; }
        }
    }
}
