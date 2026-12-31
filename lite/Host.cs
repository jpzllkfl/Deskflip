// A Linux PC or a Mac as the PC with the keyboard: it decides who's on which monitor, and sends what you type and move to the PC you're on.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;

namespace DeskFlip
{
    // What each system reports while it watches its own keyboard and mouse.
    interface IHands
    {
        bool Moved(Point from, Point to, bool held);                 // here: true if the mouse is off to another PC
        void Away(int dx, int dy); void Key(ushort vk, ushort scan, bool ext, bool up); void Button(uint flag, uint data); void Wheel(int by, bool across); void Hot(int code);
    }
    interface IWatch { bool Start(IHands to); void Grab(bool on); }

    // A Windows keyboard's codes: where a key is, and what it's called.
    static class Keys_
    {
        static readonly Dictionary<int, ushort> vk = new Dictionary<int, ushort>
        {
            { 0x01, 0x1B }, { 0x0C, 0xBD }, { 0x0D, 0xBB }, { 0x0E, 0x08 }, { 0x0F, 0x09 }, { 0x1A, 0xDB }, { 0x1B, 0xDD }, { 0x1C, 0x0D }, { 0x1D, 0xA2 }, { 0x27, 0xBA }, { 0x28, 0xDE }, { 0x29, 0xC0 }, { 0x2A, 0xA0 }, { 0x2B, 0xDC }, { 0x33, 0xBC }, { 0x34, 0xBE }, { 0x35, 0xBF }, { 0x36, 0xA1 }, { 0x37, 0x6A }, { 0x38, 0xA4 }, { 0x39, 0x20 }, { 0x3A, 0x14 },
            { 0x45, 0x90 }, { 0x46, 0x91 }, { 0x47, 0x67 }, { 0x48, 0x68 }, { 0x49, 0x69 }, { 0x4A, 0x6D }, { 0x4B, 0x64 }, { 0x4C, 0x65 }, { 0x4D, 0x66 }, { 0x4E, 0x6B }, { 0x4F, 0x61 }, { 0x50, 0x62 }, { 0x51, 0x63 }, { 0x52, 0x60 }, { 0x53, 0x6E }, { 0x56, 0xE2 }, { 0x57, 0x7A }, { 0x58, 0x7B }
        }, far = new Dictionary<int, ushort> { { 0x1C, 0x0D }, { 0x1D, 0xA3 }, { 0x35, 0x6F }, { 0x37, 0x2C }, { 0x38, 0xA5 }, { 0x47, 0x24 }, { 0x48, 0x26 }, { 0x49, 0x21 }, { 0x4B, 0x25 }, { 0x4D, 0x27 }, { 0x4F, 0x23 }, { 0x50, 0x28 }, { 0x51, 0x22 }, { 0x52, 0x2D }, { 0x53, 0x2E }, { 0x5B, 0x5B }, { 0x5C, 0x5C }, { 0x5D, 0x5D }, { 0x20, 0xAD }, { 0x2E, 0xAE }, { 0x30, 0xAF }, { 0x22, 0xB3 }, { 0x19, 0xB0 }, { 0x10, 0xB1 } };
        public static ushort Vk(int scan, bool ext)
        {
            ushort v; if ((ext ? far : vk).TryGetValue(scan, out v)) return v; if (ext) return 0; if (scan >= 2 && scan <= 11) return (ushort)(scan == 11 ? '0' : '0' + scan - 1); if (scan >= 0x3B && scan <= 0x44) return (ushort)(0x70 + scan - 0x3B);
            // Written this way because \x would swallow an A as one more digit.
            const string rows = "\u0010QWERTYUIOP\u001EASDFGHJKL\u002CZXCVBNM"; int at = 0, k = 0; foreach (char c in rows) { if (c < 'A') { at = c; k = 0; continue; } if (at + k == scan) return c; k++; } return 0;
        }
    }

    static class KeyCheck
    {
        // Where the letters and digits sit on every PC keyboard, spelled out.
        public static bool Ok()
        {
            string got = ""; for (int s = 2; s <= 0x32; s++) { ushort v = Keys_.Vk(s, false); if (v >= '0' && v <= '9' || v >= 'A' && v <= 'Z') got += (char)v; }
            return got == "1234567890QWERTYUIOPASDFGHJKLZXCVBNM" && Keys_.Vk(0x3B, false) == 0x70 && Keys_.Vk(0x44, false) == 0x79 && Keys_.Vk(0x58, false) == 0x7B && Keys_.Vk(0x4B, true) == 0x25 && LiteEngine.HotOf(0x02, false) == 1 && LiteEngine.HotOf(0x47, true) == 0 && LiteEngine.HotOf(0x49, true) == 11 && LiteEngine.HotOf(0x51, true) == 12 && LiteEngine.HotOf(0x1E, false) == -1;
        }
    }

    partial class LiteEngine : IHands
    {
        List<Slot> slots = new List<Slot>(); IWatch watch; volatile Peer away; readonly Dictionary<Peer, DateTime> gone = new Dictionary<Peer, DateTime>();

        void HostStart()
        {
            if (!Cfg.KeyboardHere) return; watch = Program.Watch(); if (watch == null || !watch.Start(this)) { Say("DeskFlip can't watch the keyboard here", x.Trouble != "" ? x.Trouble : "This system won't allow it."); return; }
            lock (gate) if (slots.Count == 0) { slots = SlotsFor(Cfg.Name, Cfg.Wires, null); Placed(); layout = Make(slots); focus = Cfg.Name; }
        }
        Layout Make(List<Slot> next) { List<Mon> ms = mons.List(); Layout l = new Layout(); l.Me = Cfg.Name; l.Rects = ms.ConvertAll<Rectangle>(delegate(Mon m) { return m.Bounds; }).ToArray(); l.SlotOf = Layout.MatchSlots(ms, next); l.Owners = next.ConvertAll<string>(delegate(Slot s) { return s.Owner; }).ToArray(); if (Cfg.Place.Length == next.Count) l.Place = Cfg.Place; return l; }
        // How the monitors stand, learned while this PC can see them all.
        void Placed() { List<Mon> ms = mons.List(); int[] at = Layout.MatchSlots(ms, slots); Rectangle[] p = new Rectangle[slots.Count]; int n = 0; for (int i = 0; i < at.Length; i++) if (at[i] >= 0) { p[at[i]] = ms[i].Bounds; n++; } if (n == slots.Count && n > 0) Cfg.Place = p; }
        static List<Slot> SlotsFor(string owner, List<Wire> wires, List<Slot> old)
        {
            List<Slot> r = new List<Slot>(); if (old != null) foreach (Slot o in old) { Slot c = new Slot(); c.Serial = o.Serial; c.Owner = o.Owner; r.Add(c); } int known = r.Count;
            for (int i = 0; i < wires.Count; i++) { int at = r.FindIndex(delegate(Slot s) { return s.Serial == wires[i].Serial && s.Serial != ""; }); if (at < 0 && wires.Count == known) at = i; if (at < 0) { r.Add(new Slot()); at = r.Count - 1; r[at].Serial = wires[i].Serial; } r[at].Code = wires[i].Code; r[at].Owner = owner; }
            return r;
        }
        List<Wire> WiresOf(string pc) { List<Wire> w; if (Same(pc, Cfg.Name)) return Cfg.Wires; Peer p = Net.Find(pc); return p != null && p.Wires.Count > 0 ? p.Wires : Cfg.KnownPeers.TryGetValue(pc, out w) ? w : new List<Wire>(); }
        public List<string> Desk() { List<string> l = new List<string>(); l.Add(Cfg.Name); foreach (Peer p in Net.All()) if (Near(p)) l.Add(p.Name); l.Sort(StringComparer.OrdinalIgnoreCase); return l; }

        // Everyone gets a number, and with two PCs 8 and 9 are the ways to split them. The same numbers the Windows version hands out.
        void Remember(Peer p)
        {
            if (!Near(p)) return; Cfg.KnownPeers[p.Name] = p.Wires; bool has = false; lock (Cfg.Scenes)
            {
                foreach (string s in Cfg.Scenes.Values) has |= Same(s, p.Name); if (!has) for (int i = 1; i <= 7; i++) if (!Cfg.Scenes.ContainsKey(i)) { Cfg.Scenes[i] = p.Name; break; }
                if (Math.Max(slots.Count, Cfg.Wires.Count) == 2) { if (!Cfg.Scenes.ContainsKey(8)) Cfg.Scenes[8] = Cfg.Name + " | " + p.Name; if (!Cfg.Scenes.ContainsKey(9)) Cfg.Scenes[9] = p.Name + " | " + Cfg.Name; }
            }
            Cfg.Save(); SendScenes(); SendScene(p);
        }
        void SendScenes() { Packet k = new Packet(Msg.Scenes); lock (Cfg.Scenes) { k.W.Write(Cfg.Scenes.Count); foreach (KeyValuePair<int, string> s in Cfg.Scenes) { k.W.Write(s.Key); k.W.Write(s.Value); } } foreach (Peer p in Net.All()) if (Near(p)) p.Send(k); }
        Packet Scene_(string label, string f)
        {
            Packet p = new Packet(Msg.Scene); p.W.Write(Interlocked.Read(ref version)); p.W.Write(label); p.W.Write(f); p.W.Write(slots.Count); foreach (Slot s in slots) { p.W.Write(s.Serial); p.W.Write(s.Code); p.W.Write(s.Owner); }
            Rectangle[] at = Cfg.Place.Length == slots.Count ? Cfg.Place : new Rectangle[0]; p.W.Write(at.Length); foreach (Rectangle q in at) { p.W.Write(q.X); p.W.Write(q.Y); p.W.Write(q.Width); p.W.Write(q.Height); } return p;
        }
        void SendScene(Peer p) { lock (gate) { if (slots.Count == 0) return; if (version == 0) version = DateTime.UtcNow.Ticks; p.Send(Scene_("Connected to " + Cfg.Name, focus)); } }

        public string Apply(string spec)
        {
            string[] who = spec.Split('|'); for (int i = 0; i < who.Length; i++) who[i] = Config.CleanName(who[i]); if (who.Length > 1 && Array.TrueForAll(who, delegate(string s) { return Same(s, who[0]); })) who = new string[] { who[0] };
            foreach (string w in who) { if (!Same(w, Cfg.Name) && Net.Find(w) == null) return w + " isn't connected."; if (WiresOf(w).Count == 0) return w + "'s inputs aren't known. On it, choose Learn inputs."; }
            lock (gate)
            {
                Placed(); List<Slot> next = SlotsFor(who.Length == 1 ? who[0] : "", who.Length == 1 ? WiresOf(who[0]) : new List<Wire>(), slots);
                if (who.Length > 1) for (int i = 0; i < who.Length && i < next.Count; i++) { List<Wire> w = WiresOf(who[i]); int at = w.FindIndex(delegate(Wire q) { return q.Serial != "" && q.Serial == next[i].Serial; }); if (at < 0 && w.Count == next.Count) at = i; if (at < 0) return who[i] + " isn't wired to that monitor."; next[i].Code = w[at].Code; next[i].Owner = who[i]; }
                slots = next; version = Math.Max(version + 1, DateTime.UtcNow.Ticks); string f = who.Length > 1 && Array.Exists(who, delegate(string s) { return Same(s, focus); }) ? focus : who[0], label = string.Join("  |  ", who); Packet p = Scene_(label, f); foreach (Peer q in Net.All()) if (Near(q)) q.Send(p);
                Log.Write("Scene: " + label + ", keyboard on " + f); string[] had = layout == null ? new string[0] : layout.Owners; layout = Make(next); Switch(next, had); GoTo(f, -1, 0, 0, false);
            }
            return "ok";
        }
        void GoTo(string f, int slot, double rx, double ry, bool tell)
        {
            string old = focus; if (tell) { Packet p = new Packet(Msg.Focus); p.W.Write(f); p.W.Write(slot); p.W.Write(rx); p.W.Write(ry); foreach (Peer q in Net.All()) if (Near(q)) q.Send(p); }
            if (!Same(old, f)) { Peer o = Net.Find(old); if (o != null) o.Send(new Packet(Msg.Release)); }
            if (Same(f, Cfg.Name)) { away = null; if (watch != null) watch.Grab(false); Focus(f, slot, rx, ry); return; }
            away = Net.Find(f); Focus(f, slot, rx, ry); if (watch != null) watch.Grab(away != null && Cfg.ShareInput);
        }

        // ---- the hands

        public bool Moved(Point a, Point b, bool held)
        {
            Layout l = layout; if (away != null || held || !Cfg.CrossEdges || !l.AnyForeign || unchecked(Environment.TickCount - crossAt) < 500) return false; int i = l.IndexAt(b.X, b.Y); if (i < 0) return false; int s; double rx, ry;
            // A monitor that has switched away may be gone from here, and then the pointer only ever reaches the edge.
            Rectangle r = l.Rects[i]; Point t = b; if (l.Mine(l.SlotOf[i])) { if (b.X >= r.Right - 1 && b.X >= a.X) t.X = r.Right + 1; else if (b.X <= r.Left && b.X <= a.X) t.X = r.Left - 2; else if (b.Y >= r.Bottom - 1 && b.Y >= a.Y) t.Y = r.Bottom + 1; else if (b.Y <= r.Top && b.Y <= a.Y) t.Y = r.Top - 2; if (l.IndexAt(t.X, t.Y) >= 0 && l.Mine(l.SlotOf[l.IndexAt(t.X, t.Y)])) return false; }
            Point from = l.Mine(l.SlotOf[i]) ? b : a; if (!l.Crosses(from.X, from.Y, t.X, t.Y, out s, out rx, out ry)) return false; string to = l.Owners[s]; if (Net.Find(to) == null) return false;
            crossAt = Environment.TickCount; ThreadPool.QueueUserWorkItem(delegate { lock (gate) GoTo(to, s, rx, ry, true); }); return true;
        }
        public void Away(int dx, int dy) { Peer p = away; if (p != null) p.SendMove(dx, dy); }
        public void Key(ushort vk, ushort scan, bool ext, bool up) { Peer p = away; if (p == null || vk == 0) return; Packet k = new Packet(Msg.Key); k.W.Write(vk); k.W.Write(scan); k.W.Write(ext); k.W.Write(up); p.Send(k); }
        public void Button(uint flag, uint data) { Peer p = away; if (p == null) return; Packet k = new Packet(Msg.Button); k.W.Write(flag); k.W.Write(data); p.Send(k); }
        public void Wheel(int by, bool across) { Peer p = away; if (p == null) return; Packet k = new Packet(Msg.Wheel); k.W.Write(by); k.W.Write(across); p.Send(k); }
        // The same numbers as on Windows: 0 home, 1 to 9 layouts, 11 and 12 the next PC on the first or last screen, and the rest belong to the PC in use.
        public void Hot(int code)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    string s = null; if (code == 0) s = Cfg.Name; else if (code < 10) lock (Cfg.Scenes) Cfg.Scenes.TryGetValue(code, out s);
                    if (code == 11 || code == 12) { List<string> who = Desk(); string[] o; int i; lock (gate) { o = slots.ConvertAll<string>(delegate(Slot q) { return q.Owner; }).ToArray(); i = code == 11 ? 0 : o.Length - 1; } if (o.Length == 0 || who.Count < 2) return; o[i] = who[(who.FindIndex(delegate(string q) { return Same(q, o[i]); }) + 1) % who.Count]; s = string.Join(" | ", o); }
                    if (s != null) { string e = Apply(s); if (e != "ok") Say("DeskFlip", e); return; }
                    if (code == 10 && away == null && views != null) { views.Pick(); return; }
                    Peer p = away; if (code >= 10 && p != null) { Packet k = new Packet(Msg.Act); k.W.Write(code); p.Send(k); }
                }
                catch (Exception e) { Log.Write("Shortcut: " + e.Message); }
            });
        }
        public static int HotOf(int scan, bool ext) { ushort v = Keys_.Vk(scan, ext); if (v >= 0x31 && v <= 0x39) return v - 0x30; if (v == 0x24) return 0; int i = Array.IndexOf(new ushort[] { 0x30, 0x21, 0x22, 0x0D, 0x23, 0x56, 0x46, 0x53, 0x4F, 0x20, 0x4E }, v); return i < 0 || !ext && v == 0x21 ? -1 : 10 + i; }

        // What the others ask of the PC with the keyboard.
        bool HostOn(Peer p, Msg t, BinaryReader r)
        {
            if (!Cfg.KeyboardHere) return false;
            switch (t)
            {
                case Msg.Cross: { string f = r.ReadString(); int s = r.ReadInt32(); double a = r.ReadDouble(), b = r.ReadDouble(); lock (gate) if (Same(focus, p.Name) && (Same(f, Cfg.Name) || Net.Find(f) != null)) GoTo(f, s, a, b, true); return true; }
                case Msg.Run: case Msg.Act: Hot(r.ReadInt32()); return true;
                case Msg.Spec: { string e = Apply(r.ReadString()); if (e != "ok") { Packet k = new Packet(Msg.Note); k.W.Write("DeskFlip"); k.W.Write(e); p.Send(k); } return true; }
                case Msg.Bring: Apply(r.ReadString()); return true;
                case Msg.SaveScene: { int n = r.ReadInt32(); string s = r.ReadString(); if (n < 1 || n > 9 || s.Length > 300) return true; lock (Cfg.Scenes) if (s.Trim() == "") Cfg.Scenes.Remove(n); else Cfg.Scenes[n] = s; Cfg.Save(); SendScenes(); return true; }
                case Msg.Claim: Cfg.KeyboardHere = false; Cfg.Save(); away = null; if (watch != null) watch.Grab(false); Log.Write("The keyboard is on " + p.Name + " now"); foreach (Peer q in Net.All()) q.Send(Hello()); return true;
                case Msg.Hello: Remember(p); return true;
                case Msg.Scene: case Msg.Focus: case Msg.Key: case Msg.Move: case Msg.Button: case Msg.Wheel: return true;      // there's only one keyboard PC, and it's this one
            }
            return false;
        }
        // A PC that stays away gives its monitors back.
        void HostTick()
        {
            if (!Cfg.KeyboardHere || watch == null) return; if (away != null && away.Closed) { lock (gate) GoTo(Cfg.Name, -1, 0, 0, true); } bool lost = false; lock (gate) foreach (Slot s in slots) if (s.Owner != "" && !Same(s.Owner, Cfg.Name) && Net.Find(s.Owner) == null) lost = true;
            if (!lost) { missing = 0; return; } if (++missing < 5) return; missing = 0; Log.Write("A PC has gone, so its screens come back"); Apply(Cfg.Name);
        }
        int missing;
    }
}
