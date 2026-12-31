// Who may connect. The pairing code or Tailscale gets a PC as far as the door; someone here has to open it.
// Every PC has a key of its own and proves it on each connection, so a name or a stolen code isn't enough.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
#if !LINUX
using System.Windows.Forms;
#endif

namespace DeskFlip
{
    // What a PC may do to this one. Everything, unless it has been taken away.
    static class May { public const char Control = 'c', Windows = 'w', ReadClip = 'o', WriteClip = 'i', Files = 'f', Hear = 'a', Notes = 'n'; }

    class Friend
    {
        public string Name = "", Deny = ""; public bool Hear, Mute, Calls; public int Vol = 100;
        // When it may connect: a always, w weekdays 8 to 6, e evenings and weekends, n this network only, k ask every time.
        public char When = 'a'; public long Until;      // for a visitor: UTC ticks, 0 for good
        public bool Open(DateTime now, bool tail) { bool end = now.DayOfWeek == DayOfWeek.Saturday || now.DayOfWeek == DayOfWeek.Sunday, work = !end && now.Hour >= 8 && now.Hour < 18; return (Until == 0 || now.ToUniversalTime().Ticks < Until) && (When == 'w' ? work : When == 'e' ? !work : When != 'n' || !tail); }
        public bool Whole { get { return Deny == "" && When == 'a' && Until == 0; } }
    }

    static class Identity
    {
        public static RSACryptoServiceProvider New(int bits) { RSACryptoServiceProvider r = new RSACryptoServiceProvider(bits); r.PersistKeyInCsp = false; return r; }
        public static string Create(int bits) { using (RSACryptoServiceProvider r = New(bits)) return r.ToXmlString(true); }
        static RSACryptoServiceProvider From(string xml) { RSACryptoServiceProvider r = new RSACryptoServiceProvider(); r.PersistKeyInCsp = false; r.FromXmlString(xml); return r; }
        public static string Public(string xml) { using (RSACryptoServiceProvider r = From(xml)) return r.ToXmlString(false); }
        public static byte[] Sign(string xml, byte[] what) { using (RSACryptoServiceProvider r = From(xml)) using (SHA256CryptoServiceProvider h = new SHA256CryptoServiceProvider()) return r.SignData(what, h); }
        public static bool Check(string pub, byte[] what, byte[] sig)
        {
            try { if (pub.Length > 2000 || pub.IndexOf("<D>") >= 0) return false; using (RSACryptoServiceProvider r = From(pub)) using (SHA256CryptoServiceProvider h = new SHA256CryptoServiceProvider()) return r.KeySize >= 2048 && r.VerifyData(what, h, sig); } catch { return false; }
        }
        public static string Id(string pub) { using (SHA256 h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(pub))).Replace("-", "").ToLowerInvariant(); }
        // Six digits that come out the same on both PCs, and different if anyone is in between.
        public static string Compare(string a, string b)
        {
            string x = string.CompareOrdinal(a, b) < 0 ? a + b : b + a; using (SHA256 h = SHA256.Create()) { byte[] d = h.ComputeHash(Encoding.ASCII.GetBytes("DeskFlip pair " + x)); string n = (BitConverter.ToUInt32(d, 0) % 1000000).ToString("000000"); return n.Substring(0, 3) + " " + n.Substring(3); }
        }
    }

    class Trust
    {
        readonly Config cfg; readonly object gate = new object(); string pub, id;
        readonly Dictionary<string, Peer> waiting = new Dictionary<string, Peer>();     // at the door, by key
        readonly HashSet<string> paused = new HashSet<string>(), asked = new HashSet<string>();
        public Action<Peer> Ask;                         // someone new is at the door
        public Action<string, string> Notice; public Action Changed;
        public Trust(Config c) { cfg = c; }
        public string Public { get { if (pub == null) pub = Identity.Public(cfg.IdentityKey); return pub; } }
        public string Id { get { if (id == null) id = Identity.Id(Public); return id; } }
        void Tell() { Action c = Changed; if (c != null) c(); }

        public static byte[] Claim(byte[] binding, bool dialer) { byte[] b = new byte[binding.Length + 1]; Buffer.BlockCopy(binding, 0, b, 0, binding.Length); b[binding.Length] = (byte)(dialer ? 'D' : 'L'); return b; }
        public void Prove(Packet p, SecureChannel ch, bool dialer) { byte[] s = Identity.Sign(cfg.IdentityKey, Claim(ch.Binding, dialer)); p.W.Write(Public); p.W.Write(s.Length); p.W.Write(s); }

        public bool Can(Peer p, char what) { Friend f; lock (gate) return cfg.Friends.TryGetValue(p.Id, out f) && f.Deny.IndexOf(what) < 0; }
        public Friend Of(string key) { Friend f; lock (gate) return cfg.Friends.TryGetValue(key, out f) ? f : null; }
        public void Set(string key, char what, bool may) { lock (gate) { Friend f; if (!cfg.Friends.TryGetValue(key, out f)) return; f.Deny = f.Deny.Replace(what.ToString(), "") + (may ? "" : what.ToString()); } cfg.Save(); Tell(); }

        // Called as a PC arrives. True to let it wait, false to turn it away.
        public bool Arrive(Peer p)
        {
            bool ask = false, note = false;
            lock (gate)
            {
                if (p.Id != "" && cfg.Blocked.ContainsKey(p.Id)) return false;
                string k = p.Id != "" ? p.Id : "old/" + p.Name; Peer was; if (waiting.TryGetValue(k, out was) && !was.Closed) return false; waiting[k] = p;
                if (p.Id == "") { if (asked.Add(k)) Log.Write(p.Name + " has an older DeskFlip, so it waits until it's updated"); }
                else if (paused.Contains(p.Id)) { }
                else
                {
                    Friend f; if (cfg.Friends.TryGetValue(p.Id, out f)) { if (f.Name != p.Name) { f.Name = p.Name; cfg.Save(); } if (!f.Open(DateTime.Now, p.Tail)) Log.Write(p.Name + " is outside its hours"); else if (f.When == 'k') ask = asked.Add(p.Id); else p.Allowed = true; }
                    // Updated from a version that didn't ask: the PCs already in use carry on without a visit to each.
                    else if (DateTime.UtcNow.Ticks < cfg.TrustUntil) { Add(p); note = true; }
                    else if (!cfg.NewPCs) { Log.Write(p.Name + " was turned away: new PCs aren't allowed here"); waiting.Remove(k); return false; }
                    else ask = asked.Add(p.Id);
                }
            }
            if (note) { cfg.Save(); Log.Write(p.Name + " was in use before the update, so it's allowed"); if (Notice != null) Notice(p.Name + " is still allowed", "It was in use before this update. The PCs page lists who can connect."); }
            if (ask) { Log.Write(p.Name + " asks to connect"); if (Ask != null) Ask(p); }
            Tell(); return true;
        }
        public void Leave(Peer p) { lock (gate) { string k = p.Id != "" ? p.Id : "old/" + p.Name; Peer w; if (waiting.TryGetValue(k, out w) && w == p) waiting.Remove(k); if (!p.Allowed) asked.Remove(p.Id); } Tell(); }
        void Add(Peer p) { Friend f = new Friend(); f.Name = p.Name; cfg.Friends[p.Id] = f; p.Allowed = true; }

        public List<Peer> Waiting() { lock (gate) { List<Peer> l = new List<Peer>(); foreach (Peer p in waiting.Values) if (!p.Closed && !p.Allowed) l.Add(p); return l; } }
        public bool Late(Peer p) { Friend f = Of(p.Id); return f != null && !f.Open(DateTime.Now, p.Tail); }
        // Every few seconds: let in those whose time has come, and see out those whose time is up.
        public void Hours(DateTime now)
        {
            List<string> over = new List<string>(); bool change = false;
            lock (gate)
            {
                foreach (KeyValuePair<string, Friend> f in cfg.Friends) if (f.Value.Until != 0 && now.ToUniversalTime().Ticks >= f.Value.Until) over.Add(f.Key);
                foreach (string k in over) { Log.Write("Time's up for " + cfg.Friends[k].Name); cfg.Friends.Remove(k); }
                foreach (Peer p in waiting.Values)
                {
                    if (p.Closed || p.Id == "") continue; Friend f; bool known = cfg.Friends.TryGetValue(p.Id, out f), open = known && f.Open(now, p.Tail);
                    if (p.Allowed && !open) { if (known) Log.Write(p.Name + "'s hours are over"); p.Close(); change = true; } else if (!p.Allowed && open && f.When != 'k' && !paused.Contains(p.Id)) { p.Allowed = true; change = true; }
                }
            }
            if (over.Count > 0) cfg.Save(); if (change || over.Count > 0) Tell();
        }
        public void SetWhen(string key, char w) { lock (gate) { Friend f; if (!cfg.Friends.TryGetValue(key, out f)) return; f.When = w; } cfg.Save(); Hours(DateTime.Now); Tell(); }
        // A visitor: in for a while, and only to look if you say so.
        public void Visit(Peer p, int minutes, bool look) { lock (gate) { if (p.Id == "") return; paused.Remove(p.Id); Friend f = new Friend(); f.Name = p.Name; f.Until = DateTime.UtcNow.AddMinutes(minutes).Ticks; f.Deny = look ? "coifa" : ""; cfg.Friends[p.Id] = f; p.Allowed = true; } cfg.Save(); Log.Write("Allowed " + p.Name + " for " + minutes + " minutes" + (look ? ", to look" : "")); Tell(); }
        public bool Paused(string key) { lock (gate) return paused.Contains(key); }
        public string CompareWith(Peer p) { return Identity.Compare(Id, p.Id); }

        public void Allow(Peer p) { lock (gate) { if (p.Id == "") return; paused.Remove(p.Id); if (!cfg.Friends.ContainsKey(p.Id)) Add(p); else p.Allowed = true; } cfg.Save(); Log.Write("Allowed " + p.Name); Tell(); }
        // Another PC we trust has let someone in: it's one desk, so one visit is enough.
        public void Vouched(Peer by, string key, string name)
        {
            lock (gate)
            {
                if (key.Length != 64 || cfg.Blocked.ContainsKey(key) || cfg.Friends.ContainsKey(key) || key == Id) return;
                Friend f = new Friend(); f.Name = name; cfg.Friends[key] = f; Peer w; if (waiting.TryGetValue(key, out w) && w.Name == name) w.Allowed = true;
            }
            cfg.Save(); Log.Write(by.Name + " allowed " + name + ", so it's allowed here too"); if (Notice != null) Notice(name + " can connect", "It was allowed on " + by.Name + "."); Tell();
        }
        public void Remove(string key, string name) { lock (gate) { cfg.Friends.Remove(key); cfg.Blocked[key] = name; paused.Remove(key); Peer w; if (waiting.TryGetValue(key, out w)) w.Close(); } cfg.Save(); Log.Write("Removed " + name); Tell(); }
        public void Unblock(string key) { lock (gate) { cfg.Blocked.Remove(key); asked.Remove(key); } cfg.Save(); Tell(); }
        public void Pause(Peer p) { lock (gate) paused.Add(p.Id); p.Close(); Tell(); }
        public void Resume(string key) { Peer w = null; lock (gate) { paused.Remove(key); if (waiting.TryGetValue(key, out w) && cfg.Friends.ContainsKey(key)) w.Allowed = true; } Tell(); }
    }

#if !LINUX
    // Someone new is at the door.
    class AskForm : Canvas
    {
        readonly Engine eng; readonly Peer p; readonly bool twin;
        public AskForm(Engine e, Peer who) : base(500, 412)
        {
            eng = e; p = who; Text = "DeskFlip"; TopMost = true; foreach (Friend f in e.Cfg.Friends.Values) if (Theme.Same(f.Name, who.Name)) twin = true;
            System.Windows.Forms.Timer t = new System.Windows.Forms.Timer(); t.Interval = 700; t.Tick += delegate { if (p.Closed || p.Allowed) { t.Dispose(); Close(); } }; t.Start();
        }
        protected override void Paint_()
        {
            Box(R(32, 30, 48, 48), Theme.Raised, 14); Glyph("pc", 45, 43, 22, Theme.Text);
            Text_("Let \"" + p.Name + "\" connect?", R(98, 26, 370, 34), 21, Theme.Text, true); Text_(p.Tail ? "From your Tailscale account, at " + p.Host : "From this network, at " + p.Host, R(98, 58, 370, 22), 13, Theme.Muted);
            Wrap("It would be able to see this PC's windows and screens, use its keyboard and mouse, and share files and the clipboard. You can narrow that down afterwards on the PCs page.", R(32, 100, 436, 62), 13.5f, Theme.Text);
            Surface(R(32, 172, 436, 62)); Text_("Both PCs should show", R(50, 172, 200, 62), 13.5f, Theme.Muted); Text_(eng.Trust.CompareWith(p), R(250, 172, 200, 62), 25, Theme.Text, true, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            Text_(twin ? "You already have a PC called " + p.Name + ". This is a different one." : "Not expecting this? Choose Block.", R(32, 246, 436, 24), 13, twin ? Theme.Warn : Theme.Muted, twin);
            bool known = eng.Trust.Of(p.Id) != null; Button("Allow", R(32, 292, 212, 42), delegate { eng.Allow(p); Close(); }, true); Button("Not now", R(256, 292, 104, 42), Close); Button("Block", R(368, 292, 100, 42), delegate { eng.Trust.Remove(p.Id, p.Name); Close(); });
            if (!known) { Text_("Only visiting?", R(32, 350, 110, 36), 13, Theme.Muted); float x = ButtonAt("Allow for an hour", 140, 350, delegate { eng.Trust.Visit(p, 60, false); Close(); }); ButtonAt("Only let it look", x, 350, delegate { eng.Trust.Visit(p, 60, true); Close(); }); }
        }
    }
#endif
}
