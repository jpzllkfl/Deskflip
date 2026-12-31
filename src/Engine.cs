// Decides who owns which monitor and who has the keyboard, and keeps the PCs in step.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;

namespace DeskFlip
{
    partial class Engine
    {
        public readonly Config Cfg;
        public readonly IMonitorControl Monitors;
        public readonly Network Net; public Trust Trust { get { return Net.Trust; } }
        public bool Gate;           // running before anyone has signed in: only the lock screen counts
        readonly BlockingCollection<Action> work = new BlockingCollection<Action>();
        readonly BlockingCollection<Action> ddc = new BlockingCollection<Action>();

        // Shared state. Written on the engine thread only.
        long version;
        string focus;
        List<Slot> slots = new List<Slot>();
        volatile Layout layout = new Layout();
        public volatile Peer RemoteTarget;
        volatile Peer controller;            // the keyboard PC driving us right now
        volatile bool crossing; int crossTick;
        string offlineTry = ""; DateTime offlineAt;
        string lostPeer = ""; DateTime lostAt;

        public Hook InputHook;
        public Action<string, string, bool> ShowHud;      // title, detail, warning
        public Action PeersChanged;
        public ClipShare Clip;
        public WindowShare Windows;
        public PortalHost Portals;
        public Desk Desk;
        public Hands Hands; public Sound Sound; public Links Links;
        public Action<Pill> ShowPill; public Action<string> DropPill;
        public Action<string> UpdateAsked;
        public IntPtr Placed;               // the last window put somewhere while it was open: it gets the keyboard afterwards
        public volatile bool Arranging;      // Desk view is open here, so don't take the focus from it
        public Action ShowPicker, Claimed, TwoKeyboards;
        int sceneTick; string sceneLabel = "";

        public Engine(Config c, IMonitorControl m)
        {
            Cfg = c; Monitors = m; focus = c.Name;
            Net = new Network(c);
            Net.MakeHello = Hello;
            Net.Joined = delegate(Peer p) { Post(delegate { OnJoined(p); }); };
            Net.Left = delegate(Peer p) { Post(delegate { OnLeft(p); }); };
            Net.Received = OnReceived;
            Net.BulkReceived = OnBulk;
            Net.Problem = delegate(string s) { Hud("DeskFlip", s, true); };
        }

        public string Focus { get { return focus; } }
        public Layout CurrentLayout { get { return layout; } }
        void Post(Action a) { work.Add(a); }
        public void Hud(string t, string d, bool warn) { if (ShowHud != null) ShowHud(t, d, warn); }
        static bool Same(string a, string b) { return Layout.Same(a, b); }

        public void Start()
        {
            slots = SlotsFor(Cfg.Name, Cfg.Wires, null);
            foreach (Slot s in slots) s.Code = 0;
            RefreshLayout();
            Spin(work, "engine"); Spin(ddc, "ddc");
            Net.Start();
            if (Windows != null) Windows.Start();
            if (Hands != null) Hands.Start();
            if (!Gate) { StartAuto(); if (Clip != null) StartCommands(); }
            Thread pw = new Thread(PowerLoop); pw.IsBackground = true; pw.Name = "power"; pw.Start();
        }

        static void Spin(BlockingCollection<Action> q, string name)
        {
            Thread t = new Thread(delegate()
            {
                foreach (Action a in q.GetConsumingEnumerable())
                    try { a(); } catch (Exception e) { Log.Write(name + ": " + e); }
            });
            t.IsBackground = true; t.Name = name; t.Start();
        }

        // PCs wired to these same monitors. Only they take part in switching inputs and sharing the keyboard.
        // Any other PC, next door or across the country, is reached through its windows and screens.
        public bool IsNear(Peer p)
        {
            foreach (Wire a in p.Wires) foreach (Wire b in Cfg.Wires) if (a.Serial == b.Serial && (a.Serial != "" || !p.Tail)) return true;
            return false;
        }
        public List<Peer> Near() { return Net.All().FindAll(IsNear); }
        public List<Peer> Far() { return Net.All().FindAll(delegate(Peer p) { return !IsNear(p); }); }
        public bool IsFar(string pc) { Peer p = Net.Find(pc); return p != null && !IsNear(p); }

        Packet Hello()
        {
            Packet p = new Packet(Msg.Hello);
            p.W.Write(Cfg.Name); p.W.Write(Cfg.KeyboardHere); p.W.Write(Wire.Join(Cfg.Wires));
            p.W.Write(Interlocked.Read(ref version)); p.W.Write(Cfg.Port); p.W.Write(System.Windows.Forms.Application.ProductVersion); p.W.Write(MyMacs());
            return p;
        }

        Layout ReadLayout()
        {
            List<Mon> mons = Monitors.List();
            Layout l = new Layout();
            l.Me = Cfg.Name;
            l.Rects = new Rectangle[mons.Count];
            for (int i = 0; i < mons.Count; i++) l.Rects[i] = mons[i].Bounds;
            l.SlotOf = Layout.MatchSlots(mons, slots);
            l.Owners = new string[slots.Count];
            for (int i = 0; i < slots.Count; i++) l.Owners[i] = slots[i].Owner;
            // Remember how the monitors stand on the desk, for when Windows hides the ones showing another PC.
            if (slots.Count > 1)
            {
                Rectangle[] at = new Rectangle[slots.Count]; bool all = true; for (int i = 0; i < at.Length; i++) { int q = l.RectOfSlot(i); if (q < 0) all = false; else at[i] = l.Rects[q]; }
                if (all) { bool same = Cfg.Place.Length == at.Length; for (int i = 0; same && i < at.Length; i++) same = at[i] == Cfg.Place[i]; if (!same) { Cfg.Place = at; Cfg.Save(); } }
            }
            l.Place = Cfg.Place; return l;
        }
        public void RefreshLayout() { layout = ReadLayout(); }

        // Monitors can vanish or come back when they switch input, a second or two after we asked.
        public void CheckDisplays()
        {
            Layout now = ReadLayout();
            if (now.SameAs(layout)) return;
            Post(delegate
            {
                RefreshLayout();
                Log.Write("Windows now sees " + layout.Rects.Length + " monitor(s)");
                if (Same(focus, Cfg.Name)) PlaceCursor(-1, 0, 0);
                // Once more for a screen that was still dark the first time, when the last of them is back.
                if (hudDue && sceneTick != 0 && unchecked(Environment.TickCount - sceneTick) < 6000 && layout.MyRects().Length > 0)
                {
                    long v = version; hudDue = false; Timer t = null; t = new Timer(delegate { t.Dispose(); if (v == version && layout.OwnAny) Hud(sceneLabel, Same(focus, Cfg.Name) ? "Keyboard is here" : "Keyboard is on " + focus, false); }, null, 500, Timeout.Infinite);
                }
            });
        }
        public void DisplaysChanged() { CheckDisplays(); }

        // ---- learning which input this PC is on

        // Works only while this PC is the one on screen. Returns a description for the user.
        string ReadWires(List<Wire> w)
        {
            int bad = 0;
            foreach (Mon m in Monitors.List())
            {
                int c = Monitors.GetInput(m);
                if (c <= 0) { bad++; continue; }
                Wire x = new Wire(); x.Serial = m.Serial; x.Code = c; w.Add(x);
            }
            if (w.Count == 0)
                return "None of the monitors answered. Turn on DDC/CI in each monitor's own menu (on many Dells: Menu > Others > DDC/CI), then try again.";
            List<string> d = new List<string>();
            foreach (Wire x in w) d.Add(Inputs.Name(x.Code));
            return "This PC is on " + string.Join(" and ", d.ToArray()) + "." + (bad > 0 ? " " + bad + " monitor(s) didn't answer." : "");
        }

        // First run, before the engine starts.
        public string LearnInputsNow()
        {
            List<Wire> w = new List<Wire>();
            string s = ReadWires(w);
            if (w.Count > 0) { Cfg.Wires = w; Cfg.Save(); }
            return s;
        }

        public string LearnInputs()
        {
            List<Wire> w = new List<Wire>();
            string s = ReadWires(w);
            if (w.Count > 0) Post(delegate
            {
                Cfg.Wires = w; Cfg.Save();
                foreach (Peer p in Net.All()) p.Send(Hello());
                if (slots.Count == 0) { slots = SlotsFor(Cfg.Name, w, null); foreach (Slot x in slots) x.Code = 0; }
                RefreshLayout();
            });
            return s;
        }

        public List<Wire> WiresOf(string name)
        {
            if (Same(name, Cfg.Name)) return Cfg.Wires;
            Peer p = Net.Find(name);
            if (p != null && p.Wires.Count > 0) return p.Wires;
            List<Wire> w;
            return Cfg.KnownPeers.TryGetValue(name, out w) ? w : new List<Wire>();
        }

        // ---- scenes

        public bool HasScene(int n) { lock (Cfg.Scenes) return Cfg.Scenes.ContainsKey(n); }
        // The keyboard PC's list is the real one; the others keep a copy for display.
        SortedDictionary<int, string> hostScenes = new SortedDictionary<int, string>();
        public List<KeyValuePair<int, string>> SceneList()
        {
            if (Host() != null) return new List<KeyValuePair<int, string>>(hostScenes);
            lock (Cfg.Scenes) return new List<KeyValuePair<int, string>>(Cfg.Scenes);
        }
        void SendScenes()
        {
            if (!Cfg.KeyboardHere) return;
            Packet k = new Packet(Msg.Scenes);
            lock (Cfg.Scenes) { k.W.Write(Cfg.Scenes.Count); foreach (KeyValuePair<int, string> s in Cfg.Scenes) { k.W.Write(s.Key); k.W.Write(s.Value); } } lock (Cfg.Kept) { k.W.Write(Cfg.Kept.Count); foreach (int n in Cfg.Kept.Keys) k.W.Write(n); }
            foreach (Peer p in Near()) p.Send(k);
            if (PeersChanged != null) PeersChanged();
        }
        public string OtherKeyboard() { if (Cfg.KeyboardHere) foreach (Peer p in Near()) if (p.KeyboardHere) return p.Name; return null; }
        public string HostName() { Peer h = Host(); return h != null ? h.Name : Cfg.KeyboardHere ? Cfg.Name : ""; }
        // Shared monitors Windows has stopped listing because they're on another input.
        public int HiddenDropped() { Layout l = layout; int n = 0; for (int i = 0; i < l.Owners.Length; i++) if (!l.Mine(i) && l.RectOfSlot(i) < 0) n++; return n; }

        public void RunSceneAsync(int n)
        {
            Post(delegate
            {
                if (!Cfg.KeyboardHere)
                {
                    // The keyboard PC owns the scene list.
                    bool sent = false;
                    foreach (Peer p in Near())
                        if (p.KeyboardHere) { Packet k = new Packet(Msg.Run); k.W.Write(n); p.Send(k); sent = true; }
                    if (sent) return;
                    if (n == 0) { Apply(Cfg.Name); return; }
                }
                if (n == 0) { Apply(Cfg.Name); return; }
                string spec;
                lock (Cfg.Scenes) if (!Cfg.Scenes.TryGetValue(n, out spec)) return;
                Apply(spec); OpenWork(n);
            });
        }

        // Everything a hotkey can do. 0 = home, 1-9 = scenes, the rest below.
        public const int Picker = 10, FlipLeft = 11, FlipRight = 12, SendWindow = 13, CtrlAltDel = 14, History_ = 15, FindFiles = 16, Shot = 17, OpenLink = 18, Listen_ = 19, Notices_ = 20, Peek_ = 21, Mute_ = 22; public Pads Pads; public Webcam Webcam; public Action Glow; public Action ShowHistory, ShowFind;
        public void Do(int code)
        {
            if (code < Picker) { RunSceneAsync(code); return; } if (code == Peek_) { PeekStart(); return; } if (code == Mute_) { MuteAll(!Sound.Muted); return; } if (code > Notices_) return;
            Post(delegate
            {
                if (!Cfg.KeyboardHere) { foreach (Peer p in Near()) if (p.KeyboardHere) { Packet k = new Packet(Msg.Act); k.W.Write(code); p.Send(k); return; } }
                if (code == FlipLeft || code == FlipRight) { FlipOne(code == FlipLeft ? 0 : slots.Count - 1); return; }
                // These belong to whichever PC is in use.
                Peer t = Same(focus, Cfg.Name) ? null : Net.Find(focus);
                if (t != null) { Packet k = new Packet(Msg.Act); k.W.Write(code); t.Send(k); }
                else DoHere(code);
            });
        }
        void DoHere(int code)
        {
            if (code == Picker && ShowPicker != null) ShowPicker();
            if (code == CtrlAltDel) CtrlAltDelHere(); if (code == History_ && ShowHistory != null) ShowHistory(); if (code == FindFiles && ShowFind != null) ShowFind(); if (code == Shot) ShotHere(); if (code == OpenLink) LinkFromHere(); if (code == Listen_) Voice.Listen(this); if (code == Notices_ && ShowNotices != null) ShowNotices();
            if (code == SendWindow && SendWindowHere != null) SendWindowHere();
        }
        public Action SendWindowHere;

        void FlipOne(int slot)
        {
            if (slot < 0 || slot >= slots.Count) return;
            List<string> who = PCs();
            int at = who.FindIndex(delegate(string x) { return Same(x, slots[slot].Owner); });
            for (int i = 1; i <= who.Count; i++)
            {
                string next = who[(at + i + who.Count) % who.Count];
                if (Same(next, slots[slot].Owner)) continue;
                string[] o = new string[slots.Count];
                for (int j = 0; j < o.Length; j++) o[j] = j == slot ? next : slots[j].Owner;
                double rx, ry; bool on = PointerOn(slot, out rx, out ry); Apply(string.Join(" | ", o), on ? slot : -1); if (on) GoAlong(slot, rx, ry); return;
            }
            Tell("Nothing to switch to", "No other PC is connected.");
        }

        // Brings a PC to one monitor: by its own cable if it has one, otherwise by showing its screen there.
        public void ShowPc(string pc, int slot, bool come = false)
        {
            Portal there = Portals.ScreenAt(slot);
            if (IsFar(pc))
            {
                if (there != null && Same(there.From.Name, pc)) return;
                if (there != null) there.GoHome(false, 0, 0, new Put());
                Put p = new Put(); p.Slot = slot; p.X = p.Y = 0; p.W = p.H = 1;
                Command(pc, Msg.PutWin, delegate(BinaryWriter w) { w.Write(-1L); w.Write(Cfg.Name); p.Write(w); }); return;
            }
            if (there != null) there.GoHome(false, 0, 0, new Put());
            string[] o = (string[])layout.Owners.Clone(); if (slot < 0 || slot >= o.Length || Same(o[slot], pc)) return;
            o[slot] = pc; double rx = .5, ry = .5; bool on = come && PointerOn(slot, out rx, out ry); ApplyLayout(string.Join(" | ", o), on ? slot : -1, rx, ry);
        }

        public List<string> PCs()
        {
            List<string> l = new List<string>(); l.Add(Cfg.Name);
            foreach (Peer p in Near()) if (p.Wires.Count > 0) l.Add(p.Name);
            l.Sort(StringComparer.OrdinalIgnoreCase);
            return l;
        }
        Peer Host() { if (!Cfg.KeyboardHere) foreach (Peer p in Near()) if (p.KeyboardHere) return p; return null; }
        public void ApplyLayout(string spec)
        {
            ApplyLayout(spec, -1, 0, 0);
        }
        void ApplyLayout(string spec, int slot, double rx, double ry)
        {
            Post(delegate { Peer h = Host(); if (h != null) { Packet k = new Packet(Msg.Spec); k.W.Write(spec); if (slot >= 0) { k.W.Write(slot); k.W.Write(rx); k.W.Write(ry); } h.Send(k); } else { Apply(spec, slot); GoAlong(slot, rx, ry); } });
        }
        bool PointerOn(int slot, out double rx, out double ry)
        {
            rx = ry = .5; Layout l = layout; int i = l.RectOfSlot(slot); Native.POINT c; if (i < 0 || !Same(focus, Cfg.Name) || !Native.GetCursorPos(out c) || !l.Rects[i].Contains(c.X, c.Y)) return false;
            rx = (c.X - l.Rects[i].X) / (double)l.Rects[i].Width; ry = (c.Y - l.Rects[i].Y) / (double)l.Rects[i].Height; return true;
        }
        // The screen under the pointer has just been given to another PC: the keyboard and mouse go with it, to the same spot.
        void GoAlong(int slot, double rx, double ry)
        {
            if (slot < 0 || slot >= layout.Owners.Length) return; string to = layout.Owners[slot]; if (!Same(to, focus)) return; FocusEverywhere(to, slot, rx, ry);
        }
        public void SaveScene(int n, string spec)
        {
            Post(delegate
            {
                Peer h = Host();
                if (h != null) { Packet k = new Packet(Msg.SaveScene); k.W.Write(n); k.W.Write(spec); h.Send(k); return; }
                if (n < 1 || n > 9) return;
                bool kept; lock (Cfg.Kept) kept = Cfg.Kept.Remove(n); if (kept) SendWork(0, n); if (spec.Trim() == "") { lock (Cfg.Scenes) Cfg.Scenes.Remove(n); Cfg.Save(); SendScenes(); return; }
                string[] w = spec.Split('|'); for (int i = 0; i < w.Length; i++) w[i] = Config.CleanName(w[i]);
                lock (Cfg.Scenes) Cfg.Scenes[n] = Array.TrueForAll(w, delegate(string x) { return Same(x, w[0]); }) ? w[0] : string.Join(" | ", w);
                Cfg.Save(); SendScenes(); Tell("Saved", "That layout is on number " + n + " now.");
            });
        }

        // Exactly one PC has the keyboard. Settling it on one PC settles it on all of them.
        public void ClaimKeyboard()
        {
            foreach (Peer p in Near()) p.Send(new Packet(Msg.Claim));
            Thread.Sleep(150);
        }

        // Puts this PC on its monitors, whichever PC the keyboard is on.
        public void BringHere()
        {
            Post(delegate
            {
                if (!Cfg.KeyboardHere)
                    foreach (Peer p in Near())
                        if (p.KeyboardHere) { Packet k = new Packet(Msg.Bring); k.W.Write(Cfg.Name); p.Send(k); return; }
                Apply(Cfg.Name);
            });
        }

        static int FindSerial(List<Slot> l, string serial)
        {
            if (serial == "") return -1;
            int at = -1;
            for (int i = 0; i < l.Count; i++) if (l[i].Serial == serial) { if (at >= 0) return -1; at = i; }
            return at;
        }

        // Slot list for one PC taking over every monitor it's plugged into.
        static List<Slot> SlotsFor(string owner, List<Wire> wires, List<Slot> old)
        {
            List<Slot> r = new List<Slot>();
            if (old != null) foreach (Slot o in old) { Slot c = new Slot(); c.Serial = o.Serial; c.Owner = o.Owner; r.Add(c); }
            int known = r.Count;
            for (int i = 0; i < wires.Count; i++)
            {
                int at = FindSerial(r, wires[i].Serial);
                if (at < 0 && wires.Count == known) at = i;
                if (at < 0) { r.Add(new Slot()); at = r.Count - 1; r[at].Serial = wires[i].Serial; }
                r[at].Code = wires[i].Code; r[at].Owner = owner;
            }
            return r;
        }

        void Apply(string spec, int with = -1)
        {
            string[] who = spec.Split('|');
            for (int i = 0; i < who.Length; i++) who[i] = Config.CleanName(who[i]);
            // "A | A" is just A, which also covers a PC wired to only some of the monitors.
            if (who.Length > 1 && who.Length >= slots.Count && Array.TrueForAll(who, delegate(string x) { return Same(x, who[0]); })) who = new string[] { who[0] };
            foreach (string w in who)
            {
                if (!Same(w, Cfg.Name) && Net.Find(w) == null)
                {
                    if (!Cfg.KnownPeers.ContainsKey(w)) { Tell(w + " isn't set up", "Install DeskFlip on it, or fix the name in Settings."); return; }
                    // Pressing it twice flips anyway, e.g. to watch a PC boot.
                    if (offlineTry != spec || (DateTime.UtcNow - offlineAt).TotalSeconds > 4)
                    {
                        offlineTry = spec; offlineAt = DateTime.UtcNow;
                        if (WakeFor(w, spec)) return;
                        Tell(w + " isn't answering", "Press again to switch the screens anyway."); return;
                    }
                }
                if (WiresOf(w).Count == 0) { Tell(w + "'s inputs aren't known yet", "With " + w + " on screen, choose Learn inputs in its tray menu."); return; }
            }
            offlineTry = ""; lostPeer = "";

            List<Slot> next;
            if (who.Length == 1) next = SlotsFor(who[0], WiresOf(who[0]), slots);
            else
            {
                next = SlotsFor("", new List<Wire>(), slots);
                for (int i = 0; i < who.Length && i < next.Count; i++)
                {
                    List<Wire> w = WiresOf(who[i]);
                    int at = -1;
                    for (int j = 0; j < w.Count; j++) if (w[j].Serial != "" && w[j].Serial == next[i].Serial) at = j;
                    if (at < 0 && w.Count == next.Count) at = i;
                    if (at < 0) { Tell(who[i] + " isn't wired to that monitor", "Check the inputs line in its settings."); return; }
                    next[i].Code = w[at].Code; next[i].Owner = who[i];
                }
            }

            // Keep the keyboard where it is if that PC is still on screen.
            string f = who.Length > 1 && Array.Exists(who, delegate(string x) { return Same(x, focus); }) ? focus : who[0]; if (with >= 0 && with < who.Length && who.Length > 1) f = who[with];
            if (!Same(f, Cfg.Name) && Net.Find(f) == null) f = Cfg.Name;

            long v = Math.Max(version + 1, DateTime.UtcNow.Ticks);
            string label = string.Join("  |  ", who);
            Packet p = new Packet(Msg.Scene);
            p.W.Write(v); p.W.Write(label); p.W.Write(f); p.W.Write(next.Count);
            foreach (Slot s in next) { p.W.Write(s.Serial); p.W.Write(s.Code); p.W.Write(s.Owner); }
            WritePlace(p.W);
            byte[] copy = p.Bytes();
            foreach (Peer q in Near()) q.Send(p);
            BinaryReader r = new BinaryReader(new MemoryStream(copy)); r.ReadByte();
            OnScene(r);
        }

        public void Tell1(Peer p, string t, string d) { Packet k = new Packet(Msg.Note); k.W.Write(t); k.W.Write(d); p.Send(k); }
        public void Tell(string t, string d)
        {
            Hud(t, d, true);
            Packet p = new Packet(Msg.Note); p.W.Write(t); p.W.Write(d);
            foreach (Peer q in Near()) q.Send(p);     // whoever is on screen shows it
        }

        void WritePlace(BinaryWriter w) { Rectangle[] p = Cfg.Place.Length == slots.Count ? Cfg.Place : new Rectangle[0]; w.Write(p.Length); foreach (Rectangle q in p) { w.Write(q.X); w.Write(q.Y); w.Write(q.Width); w.Write(q.Height); } }
        bool hudDue;
        void OnScene(BinaryReader r)
        {
            long v = r.ReadInt64();
            if (v <= version) return;
            string label = r.ReadString(), f = r.ReadString();
            int n = r.ReadInt32();
            if (n < 0 || n > 16) return;
            List<Slot> next = new List<Slot>();
            for (int i = 0; i < n; i++)
            {
                Slot s = new Slot(); s.Serial = r.ReadString(); s.Code = r.ReadInt32(); s.Owner = r.ReadString();
                if (s.Code < 0 || s.Code > 255) return;
                next.Add(s);
            }
            // How the monitors stand, for a PC that has never seen them all at once.
            if (r.BaseStream.Position < r.BaseStream.Length) { int m = r.ReadInt32(); if (m == n) { Rectangle[] at = new Rectangle[n]; for (int i = 0; i < n; i++) at[i] = new Rectangle(r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32()); if (Cfg.Place.Length != n) { Cfg.Place = at; Cfg.Save(); } } }
            // The monitors first: everything else can wait a few milliseconds. Pressing the same thing again means it didn't work, so then they all go.
            bool[] turn = new bool[n]; bool some = false; for (int i = 0; i < n; i++) { Slot o = slots.Count == n ? slots[i] : null; turn[i] = o == null || !Same(o.Owner, next[i].Owner) || o.Serial != next[i].Serial; some |= turn[i]; }
            if (!some) for (int i = 0; i < n; i++) turn[i] = true;
            bool blind = !layout.OwnAny || layout.Rects.Length == 0; version = v; slots = next; sceneTick = Environment.TickCount; if (sceneTick == 0) sceneTick = 1;
            SetScreens(v, next, turn); RefreshLayout(); hudDue = blind || layout.MyRects().Length == 0;
            if (PeersChanged != null) PeersChanged();
            sceneLabel = label;
            Log.Write("Scene: " + label + ", keyboard on " + f);
            if (layout.OwnAny)
            {
                // A sleeping screen makes some monitors jump straight back to the old input.
                try { Native.SetThreadExecutionState(3); Injector.Nudge(); } catch { }
                Hud(label, Same(f, Cfg.Name) ? "Keyboard is here" : "Keyboard is on " + f, false);
            }
            ChangeFocus(f, -1, 0, 0);
        }

        // Every PC sends the same command: only one it's showing is sure to be heard by the monitor. Each monitor gets a thread of its own, so
        // they all change at once, and nothing else that's asking a monitor something can hold a switch up.
        void SetScreens(long v, List<Slot> target, bool[] turn)
        {
            List<Mon> mons = Monitors.List(); int[] at = Layout.MatchSlots(mons, target);
            for (int i = 0; i < mons.Count; i++)
            {
                if (at[i] < 0 || target[at[i]].Code == 0) continue; Mon m = mons[i]; int slot = at[i], want = target[slot].Code; bool now = turn[slot];
                Thread t = new Thread(delegate() { try { Turn(v, m, slot, want, now, sceneTick); } catch (Exception e) { Log.Write("Monitor " + (slot + 1) + ": " + e.Message); } }); t.IsBackground = true; t.Name = "monitor " + (slot + 1); t.Priority = ThreadPriority.AboveNormal; t.Start();
            }
        }
        // Monitors that have named an input other than the one they were asked from. The rest always name the asker's, so there's no telling.
        readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> honest = new System.Collections.Concurrent.ConcurrentDictionary<string, bool>();
        int Asked(Mon m)
        {
            int c = Monitors.GetInput(m); if (c <= 0 || m.Serial == "") return c;
            foreach (Wire w in Cfg.Wires) if (w.Serial == m.Serial && w.Code != c) honest[m.Serial] = true; return c;
        }
        void Turn(long v, Mon m, int slot, int want, bool now, int began)
        {
            string name = "Monitor " + (slot + 1); int seen = -1;
            if (!now) { seen = Asked(m); now = seen > 0 && seen != want; }
            if (now && v == version)
            {
                // The newest press wins, also when several are waiting for the same monitor.
                bool ok; Interlocked.Increment(ref Urgent); try { lock (turns[slot & 15]) { if (v != version) return; ok = Monitors.SetInput(m, want); } } finally { Interlocked.Decrement(ref Urgent); }
                Log.Write(name + " -> " + Inputs.Name(want) + (ok ? " after " + unchecked(Environment.TickCount - began) + " ms" : ", no reply"));
            }
            // Did it go, and did it stay? Some jump straight back when the new input takes a moment to light up.
            bool right = false; int again = 0;
            foreach (int when in new int[] { 1000, 2500, 5000 })
            {
                while (unchecked(Environment.TickCount - began) < when) { Thread.Sleep(50); if (v != version) return; }
                foreach (Mon x in Monitors.List()) if (x.Serial == m.Serial && (x.Serial != "" || x.Bounds == m.Bounds)) m = x;
                seen = Asked(m); if (v != version) return; if (seen <= 0) continue; right = seen == want; if (right) continue; bool sure = honest.ContainsKey(m.Serial);
                if (!sure && when != 2500) continue; again++; Monitors.SetInput(m, want); Log.Write(name + " still says " + Inputs.Name(seen) + ", so again: " + Inputs.Name(want));
            }
            if (again < 2 || right || !honest.ContainsKey(m.Serial)) return;
            Thread.Sleep(1200); seen = Asked(m); if (v != version || seen <= 0 || seen == want) return;
            Log.Write(name + " won't change"); Tell(name + " won't switch", "It's staying on " + Inputs.Name(seen) + ". Turn off automatic input switching in its own menu.");
        }
        readonly object[] turns = Array.ConvertAll(new int[16], delegate(int x) { return new object(); });
        public static int Urgent;       // while a switch is on its way, anything else asking the monitors gives up its turn

        // ---- who has the keyboard

        void ChangeFocus(string f, int slot, double rx, double ry)
        {
            string old = focus; if (old != "" && !Same(old, f)) lastPc = old;
            focus = f; if (Same(f, Cfg.Name) && !Same(old, f) && old != "" && Glow != null) Later.Do(delegate { Thread.Sleep(30); Glow(); });
            crossing = false;
            if (Same(f, Cfg.Name))
            {
                RemoteTarget = null;
                if (Cfg.KeyboardHere && !Same(old, f)) { Peer o = Net.Find(old); if (o != null) o.Send(new Packet(Msg.Release)); }
                PlaceCursor(slot, rx, ry);
            }
            else
            {
                if (!Same(old, f)) Arrive(Net.Find(f));
                if (Cfg.KeyboardHere && Cfg.ShareInput)
                {
                    if (!Same(old, f)) { Peer o = Net.Find(old); if (o != null) o.Send(new Packet(Msg.Release)); }
                    RemoteTarget = Net.Find(f);
                    if (InputHook != null) { Injector.ReleaseLocal(InputHook.TakeLocalDown()); if (Same(old, Cfg.Name) && InputHook.LeftHeld) Injector.ForceLeftUp(); }
                    // Nothing of ours is visible: park the pointer mid-screen, clear of the edges.
                    Layout l = layout;
                    if (!l.OwnAny && l.Rects.Length > 0) Injector.MoveTo(l.Rects[0].Left + l.Rects[0].Width / 2, l.Rects[0].Top + l.Rects[0].Height / 2);
                }
                if (Same(old, Cfg.Name)) SendClipboardTo(f);
            }
            if (PeersChanged != null) PeersChanged();
        }

        void PlaceCursor(int slot, double rx, double ry)
        {
            if (!Cfg.ShareInput) return;
            Point p;
            Layout l = layout;
            if (slot >= 0 && l.HomePoint(slot, rx, ry, out p)) { Injector.MoveTo(p.X, p.Y); return; }
            Native.POINT c;
            if (!l.OwnAny || !Native.GetCursorPos(out c) || l.IsVisible(c.X, c.Y)) return;
            Rectangle[] mine = l.MyRects();
            if (mine.Length > 0) Injector.MoveTo(mine[0].Left + mine[0].Width / 2, mine[0].Top + mine[0].Height / 2);
        }

        void FocusEverywhere(string f, int slot, double rx, double ry)
        {
            if (!Same(f, focus)) Log.Write("Keyboard and mouse to " + f);
            Packet p = new Packet(Msg.Focus);
            p.W.Write(f); p.W.Write(slot); p.W.Write(rx); p.W.Write(ry);
            foreach (Peer q in Near()) q.Send(p);
            ChangeFocus(f, slot, rx, ry);
        }

        // A window is being dragged over the gap: hand it to the PC on the other side, still held.
        // Anything else held (a text selection, a slider) stops at the edge. True means "swallow this movement".
        bool DragCross(Peer driver, int fx, int fy, int x, int y)
        {
            if (crossing && unchecked(Environment.TickCount - crossTick) < 500) return true;
            Layout l = layout; int slot; double rx, ry;
            if (!Cfg.CrossEdges || !l.AnyForeign || !l.Crosses(fx, fy, x, y, out slot, out rx, out ry)) return false;
            string to = l.Owners[slot]; Peer q = Net.Find(to);
            IntPtr h = q == null || !Cfg.ShareWindows ? IntPtr.Zero : WindowShare.MovingWindow();
            if (h == IntPtr.Zero)
            {
                // Perhaps it's files. The helper finds out while the pointer waits at the edge.
                if (q != null && Hands != null) Hands.AtEdge(to, delegate
                {
                    crossTick = Environment.TickCount; crossing = true;
                    Post(delegate { if (driver == null) FocusEverywhere(to, slot, rx, ry); else { Packet p = new Packet(Msg.Cross); p.W.Write(to); p.W.Write(slot); p.W.Write(rx); p.W.Write(ry); driver.Send(p); } });
                });
                return true;
            }
            Rectangle b = WindowShare.Bounds(h); int gx = fx - b.Left, gy = Math.Max(4, fy - b.Top);
            Portal portal = Portals.Of(h);
            if (portal != null ? !Same(portal.From.Name, to) : !Windows.IsApp(h)) return true;
            crossTick = Environment.TickCount; crossing = true;
            if (driver != null) Injector.ReleaseAll();
            Post(delegate
            {
                if (driver == null) { Injector.ForceLeftUp(); FocusEverywhere(to, slot, rx, ry); }
                else { Packet p = new Packet(Msg.Cross); p.W.Write(to); p.W.Write(slot); p.W.Write(rx); p.W.Write(ry); driver.Send(p); }
                if (portal != null) portal.GoHome(true, gx, gy, new Put());
                else { Put put = new Put(); put.Slot = slot; Later.Do(delegate { Windows.Lend(h, to, put, true, gx, gy); }); }
            });
            return true;
        }
        public bool DragFromHere(int x, int y) { Native.POINT c; Native.GetCursorPos(out c); return DragCross(null, c.X, c.Y, x, y); }

        // Picks up a window that has just arrived mid-drag. If the button was let go meanwhile, it simply lands.
        public void Grab(IntPtr window, Action place)
        {
            Later.Do(delegate
            {
                for (int i = 0; i < 150 && !Same(focus, Cfg.Name); i++) Thread.Sleep(10);
                Thread.Sleep(15);
                place();
                // Pressing before it's really on top would grab whatever is underneath.
                for (int i = 0; i < 30; i++)
                {
                    Native.POINT c; Native.GetCursorPos(out c);
                    if (Native.GetAncestor(Native.WindowFromPoint(c), 2) == window) break;
                    if (i == 29) return;
                    if (i % 6 == 5) WindowShare.Raise(window, true);
                    Thread.Sleep(15);
                }
                if (!StillHeld()) return;
                PressForGrab();
            });
        }
        // True when this PC's own mouse is the one in use, rather than one passed on from the keyboard PC.
        public bool Direct { get { return Cfg.KeyboardHere || Host() == null; } }
        public bool Crossing { get { return crossing && unchecked(Environment.TickCount - crossTick) < 1200 || unchecked(Environment.TickCount - crossTick) < 700; } }
        public bool StillHeld() { return !Direct ? !Injector.LeftLost : InputHook != null ? InputHook.LeftHeld : Native.LeftIsDown; }
        public void PressForGrab()
        {
                if (Direct) Injector.RawLeft(true); else Injector.Button(2, 0);
                // Let go in the split second between checking and pressing?
                if (InputHook != null && !InputHook.LeftHeld) Injector.RawLeft(false);
                if (!Direct && Injector.LeftLost) Injector.Button(4, 0);
        }

        // Called from the mouse hook on the keyboard PC. True means "swallow this movement".
        public bool CrossFromHere(int x, int y)
        {
            if (crossing && unchecked(Environment.TickCount - crossTick) < 500) return true;
            Layout l = layout;
            if (!Cfg.CrossEdges || !l.AnyForeign) return false;
            Native.POINT c; Native.GetCursorPos(out c);
            int slot; double rx, ry;
            if (!l.Crosses(c.X, c.Y, x, y, out slot, out rx, out ry)) return false;
            string to = l.Owners[slot];
            if (Net.Find(to) == null) return false;
            crossTick = Environment.TickCount; crossing = true;
            Post(delegate { FocusEverywhere(to, slot, rx, ry); });
            return true;
        }

        void MoveFromPeer(Peer from, int dx, int dy)
        {
            if (crossing && unchecked(Environment.TickCount - crossTick) < 500) return;
            Point t = Injector.Target(dx, dy);
            Layout l = layout;
            if (l.AnyForeign && Injector.AnyButton) { Point a = Injector.Target(0, 0); if (DragCross(from, a.X, a.Y, t.X, t.Y)) return; }
            if (l.AnyForeign && !Injector.AnyButton)
            {
                Point c = Injector.Target(0, 0);
                int slot; double rx, ry;
                if (l.Crosses(c.X, c.Y, t.X, t.Y, out slot, out rx, out ry))
                {
                    crossTick = Environment.TickCount; crossing = true;
                    Packet p = new Packet(Msg.Cross); p.W.Write(l.Owners[slot]); p.W.Write(slot); p.W.Write(rx); p.W.Write(ry);
                    from.Send(p);
                    return;
                }
            }
            Injector.MoveTo(t.X, t.Y);
        }

        // ---- peers

        void OnJoined(Peer p)
        {
            Journal.Write(p.Name + " connected" + (p.Tail ? " over Tailscale" : " on this network") + " from " + p.Host); SendMine(p); if (Sound != null) Sound.Joined(p); { bool z; asleep.TryRemove(p.Name, out z); }
            if (p.Macs != "" && IsNear(p)) { bool same; lock (Cfg.Macs) { string m; same = Cfg.Macs.TryGetValue(p.Name, out m) && m == p.Macs; Cfg.Macs[p.Name] = p.Macs; } if (!same) Cfg.Save(); }
            if (!IsNear(p)) { Hud(p.Name + " is connected", "Its windows and apps are in Desk view.", false); if (PeersChanged != null) PeersChanged(); return; }
            p.WasNear = true;
            Remember(p);
            if (!Cfg.KeyboardHere || sceneTick == 0) ddc.Add(ReadInputs);
            if (Cfg.KeyboardHere)
            {
                AddScenes(p.Name);
                if (p.KeyboardHere && TwoKeyboards != null) TwoKeyboards();
                bool restored = BringBack(p.Name); SendState(p); SendScenes(); if (restored && back.ContainsKey(p.Name)) back[p.Name].Version = version;
                // It dropped while in use and nothing changed since: hand the keyboard back.
                if (Same(lostPeer, p.Name) && (DateTime.UtcNow - lostAt).TotalSeconds < 60 && Same(focus, Cfg.Name)) FocusEverywhere(p.Name, -1, 0, 0);
                lostPeer = "";
            }
            if (PeersChanged != null) PeersChanged();
        }

        // After a start or restart the screens may already be showing another PC. Some monitors only
        // answer the PC they're showing, so every PC reads them and tells the keyboard PC.
        void ReadInputs()
        {
            List<Wire> seen = new List<Wire>();
            foreach (Mon m in Monitors.List())
            {
                int c = Monitors.GetInput(m);
                if (c > 0 && m.Serial != "") { Wire w = new Wire(); w.Serial = m.Serial; w.Code = c; seen.Add(w); }
            }
            if (seen.Count == 0) return;
            if (Cfg.KeyboardHere) { Post(delegate { Seen(seen); }); return; }
            foreach (Peer p in Near()) if (p.KeyboardHere) { Packet k = new Packet(Msg.Seen); k.W.Write(Wire.Join(seen)); p.Send(k); }
        }
        void Seen(List<Wire> seen)
        {
            if (sceneTick != 0) return;         // we've switched since, so we know better
            bool changed = false;
            foreach (Wire r in seen)
            {
                int at = FindSerial(slots, r.Serial);
                if (at < 0) continue;
                foreach (string pc in PCs())
                    foreach (Wire w in WiresOf(pc))
                        if (w.Code == r.Code && w.Serial == r.Serial && !Same(slots[at].Owner, pc)) { slots[at].Owner = pc; changed = true; }
            }
            if (!changed) return;
            RefreshLayout();
            foreach (Peer p in Near()) SendState(p);
            Log.Write("Screens already show " + string.Join(" | ", layout.Owners));
            if (!layout.Shows(focus) && Net.Find(layout.Owners[0]) != null) FocusEverywhere(layout.Owners[0], -1, 0, 0);
            if (PeersChanged != null) PeersChanged();
        }

        // Brings a PC up to date without touching the monitors.
        void SendState(Peer p)
        {
            Packet k = new Packet(Msg.Scene);
            version = Math.Max(Math.Max(version, p.Version) + 1, DateTime.UtcNow.Ticks);
            k.W.Write(version); k.W.Write("Connected to " + Cfg.Name); k.W.Write(focus); k.W.Write(slots.Count);
            foreach (Slot s in slots) { k.W.Write(s.Serial); k.W.Write(0); k.W.Write(s.Owner); }
            WritePlace(k.W);
            p.Send(k);
        }

        void Remember(Peer p)
        {
            if (p.Wires.Count == 0) return;
            List<Wire> had;
            if (Cfg.KnownPeers.TryGetValue(p.Name, out had) && Wire.Join(had) == Wire.Join(p.Wires)) return;
            Cfg.KnownPeers[p.Name] = p.Wires; Cfg.Save();
        }

        void AddScenes(string name)
        {
            lock (Cfg.Scenes)
            {
                foreach (string s in Cfg.Scenes.Values) foreach (string w in s.Split('|')) if (Same(w.Trim(), name)) return;
                for (int i = 1; i <= 7; i++) if (!Cfg.Scenes.ContainsKey(i)) { Cfg.Scenes[i] = name; break; }
                if (!Cfg.Scenes.ContainsKey(8) && !Cfg.Scenes.ContainsKey(9))
                {
                    Cfg.Scenes[8] = Cfg.Name + " | " + name;
                    Cfg.Scenes[9] = name + " | " + Cfg.Name;
                }
            }
            Cfg.Save();
        }

        void OnLeft(Peer p)
        {
            Journal.Write(p.Name + " left"); if (Portals != null) Portals.PeerGone(p);
            if (Desk != null) Desk.PeerGone(p);
            if (Clip != null) { Clip.Forget(p.Name); Clip.Dropped(p); } if (Sound != null) Sound.Gone(p);
            if ((p.State & PcState.Asleep) != 0) asleep[p.Name] = true;
            if (controller == p) { controller = null; Injector.ReleaseAll(); }
            if (RemoteTarget == p)
            {
                FocusEverywhere(Cfg.Name, -1, 0, 0);
                lostPeer = p.Name; lostAt = DateTime.UtcNow;
                Hud("Lost " + p.Name, "The keyboard is back on " + Cfg.Name + ".", true);
            }
            if (PeersChanged != null) PeersChanged();
        }

        // Runs on the peer's own network thread. Input is handled right here to keep latency down.
        void OnReceived(Peer p, Msg t, BinaryReader r)
        {
            if (!Permits(p, t, r)) return;
            if (!IsNear(p) && (t == Msg.Key || t == Msg.Move || t == Msg.Button || t == Msg.Wheel || t == Msg.Release || t == Msg.Scene || t == Msg.Focus || t == Msg.Cross || t == Msg.Run || t == Msg.Bring || t == Msg.Act || t == Msg.Claim || t == Msg.Scenes || t == Msg.Seen || t == Msg.Spec || t == Msg.SaveScene)) return;
            switch (t)
            {
                case Msg.Vouch: { string k = r.ReadString(), n = Config.CleanName(r.ReadString()); Trust.Vouched(p, k, n); return; }
                case Msg.Revoke: { string k = r.ReadString(), n = Config.CleanName(r.ReadString()); if (k != p.Id && k != Trust.Id && Trust.Of(k) != null) { Trust.Remove(k, n); foreach (Peer q in Net.All()) if (q.Id == k) q.Close(); } return; }
                case Msg.NewCode: { string c = Config.NormalizeCode(r.ReadString()); if (c.Length == 20) { Cfg.PairingCode = c; Cfg.Save(); Net.Rekey(); Log.Write(p.Name + " passed on a new pairing code"); } return; }
                case Msg.StopFiles: if (Clip != null) Clip.Stop(r.ReadInt32()); return;
                case Msg.Hear: { bool on = r.ReadBoolean(), hush = r.BaseStream.Position < r.BaseStream.Length && r.ReadBoolean(); if (Sound != null) Sound.Asked(p, on, hush); return; }
                case Msg.Power: { string w = r.ReadString(); Journal.Write(p.Name + " asked for: " + w); PowerHere(w, p.Name); return; }
                case Msg.Level: { byte w = r.ReadByte(); int v = r.ReadInt32(); if ((w == 0x10 || w == 0x12) && v >= 0 && v <= 100) LevelHere(w, v); return; }
                case Msg.FilesAt: { int j = r.ReadInt32(); long a = r.ReadInt64(), b = r.ReadInt64(); if (Clip != null) Clip.At(j, a, b, r.ReadInt64()); return; }
                case Msg.Peek: { int w = r.ReadInt32(); string to = Config.CleanName(r.ReadString()); int at = r.ReadInt32(); OnPeek(p, w, to, at); return; }
                case Msg.Call: Sound.Called(p, r.ReadBoolean()); return;
                case Msg.Mute: OnMute(r.ReadByte()); return;
                case Msg.Work: { byte w = r.ReadByte(); OnWork(p, w, r.ReadInt32()); return; }
                case Msg.WebUsed: if (Links != null) Links.Heard(p, r.ReadInt64()); return;
                case Msg.Link: { string u = r.ReadString(); long win = r.BaseStream.Length - r.BaseStream.Position >= 8 ? r.ReadInt64() : 0; if (win != 0 && Links != null) { Journal.Write(p.Name + " opened a link here"); Later.Do(delegate { if (!Links.Show(win, u)) OpenHere(u); }); return; } Journal.Write(p.Name + " opened a link here"); if (!OpenHere(u)) Log.Write("Not a link: from " + p.Name); return; }
                case Msg.Find: OnFind(p, r.ReadString()); return;
                case Msg.Fetch: OnFetch(p, r.ReadString()); return;
                case Msg.Key: case Msg.Move: case Msg.Button: case Msg.Wheel:
                    if (!p.KeyboardHere || !Cfg.ShareInput || Cfg.KeyboardHere) return;
                    controller = p; if (t == Msg.Button || t == Msg.Key) Knock(t == Msg.Button);
                    if (t == Msg.Move) { int dx = r.ReadInt32(), dy = r.ReadInt32(); MoveFromPeer(p, dx, dy); }
                    else if (t == Msg.Key) { ushort vk = r.ReadUInt16(), sc = r.ReadUInt16(); bool ext = r.ReadBoolean(), up = r.ReadBoolean(); if (r.BaseStream.Position < r.BaseStream.Length) Injector.MatchLocks(r.ReadByte()); Injector.Key(vk, sc, ext, up); }
                    else if (t == Msg.Button) { uint f = r.ReadUInt32(), d = r.ReadUInt32(); if (Links != null && (f == 2 || f == 4)) { Native.POINT c; Native.GetCursorPos(out c); Links.Point_ at; at.X = c.X; at.Y = c.Y; if (Links.Press(f, f == 2 ? Native.GetAncestor(Native.WindowFromPoint(c), 2) : IntPtr.Zero, at, true)) return; } Injector.Button(f, d); }
                    else { int d = r.ReadInt32(); Injector.Wheel(d, r.ReadBoolean()); }
                    return;
                case Msg.Release: Injector.ReleaseAll(); return;
                case Msg.State: { int s = r.ReadInt32(); OnState(p, s); return; }
                case Msg.Awake:
                    // Counts as someone using this PC, for as long as the desk is in use. It never unlocks anything.
                    if (!Cfg.KeepAwake) return;
                    Native.SetThreadExecutionState(3); if ((mine & PcState.Dark) != 0) Injector.Nudge(); return;
                case Msg.ClipGot: { string c = r.ReadString(); bool ok = r.ReadBoolean(); if (Clip != null) Clip.Got(p, c, ok); return; }
                case Msg.Sas: if (Cfg.ShareInput && (IsNear(p) || Cfg.ShareWindows)) { knocked = Environment.TickCount; Secure.CtrlAltDel(); } return;
                case Msg.Scene: Post(delegate { OnScene(r); }); return;
                case Msg.Focus:
                    Injector.LeftLost = false;
                    if (p.KeyboardHere) Post(delegate { string f = r.ReadString(); int s = r.ReadInt32(); double x = r.ReadDouble(); ChangeFocus(f, s, x, r.ReadDouble()); });
                    return;
                case Msg.Cross:
                    if (Cfg.KeyboardHere) Post(delegate
                    {
                        string f = r.ReadString(); int s = r.ReadInt32(); double x = r.ReadDouble(), y = r.ReadDouble();
                        if (Same(focus, p.Name) && (Same(f, Cfg.Name) || Net.Find(f) != null)) FocusEverywhere(f, s, x, y);
                    });
                    return;
                case Msg.Run: if (Cfg.KeyboardHere) RunSceneAsync(r.ReadInt32()); return;
                case Msg.Bring: { string n = Config.CleanName(r.ReadString()); if (Cfg.KeyboardHere) Post(delegate { Apply(n); }); return; }
                case Msg.Note: { string a = r.ReadString(); Hud(a, r.ReadString(), true); return; }
                case Msg.Hello:
                    Post(delegate
                    {
                        // It may just have learned its inputs, and turn out to share our monitors.
                        if (IsNear(p) && !p.WasNear) OnJoined(p); else if (IsNear(p)) Remember(p);
                        if (PeersChanged != null) PeersChanged();
                    });
                    return;
                case Msg.Act: { int c = r.ReadInt32(); if (Cfg.KeyboardHere) Do(c); else if (p.KeyboardHere) DoHere(c); return; }
                case Msg.Seen: { List<Wire> w = Wire.Parse(r.ReadString()); if (Cfg.KeyboardHere) Post(delegate { Seen(w); }); return; }
                case Msg.Claim: if (Claimed != null) Claimed(); return;
                case Msg.Spec: { string x = r.ReadString(); int at = -1; double rx = 0, ry = 0; if (r.BaseStream.Length - r.BaseStream.Position >= 20) { at = r.ReadInt32(); rx = r.ReadDouble(); ry = r.ReadDouble(); } if (Cfg.KeyboardHere) Post(delegate { Apply(x, at); GoAlong(at, rx, ry); }); return; }
                case Msg.SaveScene: { int n = r.ReadInt32(); string x = r.ReadString(); if (Cfg.KeyboardHere) SaveScene(n, x); return; }
                case Msg.Scenes:
                {
                    SortedDictionary<int, string> d = new SortedDictionary<int, string>();
                    for (int n = r.ReadInt32(); n > 0 && d.Count < 9; n--) { int i = r.ReadInt32(); d[i] = r.ReadString(); }
                    Dictionary<int, string> w = new Dictionary<int, string>(); if (r.BaseStream.Length - r.BaseStream.Position >= 4) for (int n = r.ReadInt32(); n > 0 && w.Count < 9; n--) w[r.ReadInt32()] = ""; hostKept = w;
                    hostScenes = d; if (PeersChanged != null) PeersChanged(); return;
                }
                case Msg.WinCursor: PortalHost.CursorId = r.ReadInt32(); return;
                case Msg.WinAck: if (Windows != null) Windows.OnAck(p, r); return;
                case Msg.Update: { string v = r.BaseStream.Position < r.BaseStream.Length ? r.ReadString() : ""; Friend f = Trust.Of(p.Id); if (UpdateAsked != null && (v == "" || f != null && f.Whole)) UpdateAsked(v); return; }
                case Msg.Carry: case Msg.CarryIn: case Msg.CarryOut: case Msg.CarryDone: if (Hands != null) Hands.OnMessage(p, t, r); return;
                case Msg.WinHit: if (Portals != null) Portals.OnHit(p, r); return;
                case Msg.PutWin: case Msg.CloseWin: case Msg.RaiseWin: case Msg.Launch: if (Windows != null && Cfg.ShareWindows) Windows.Command(t, r); return;
                case Msg.DeskAsk: { bool th = r.ReadBoolean(); if (Cfg.ShareWindows) Later.Do(delegate { try { Desk.SendTo(this, p, th); } catch (Exception x) { Log.Write("Desk view: " + x.Message); } }); return; }
                case Msg.AppsAsk: if (Cfg.ShareWindows) Later.Do(delegate { try { Desk.SendApps(this, p); } catch (Exception x) { Log.Write("Apps: " + x.Message); } }); return;
                case Msg.WinSize: case Msg.WinAsk: case Msg.WinMouse: case Msg.WinButton: case Msg.WinWheel: case Msg.WinKey: case Msg.WinFocus: case Msg.WinHome: case Msg.WinRestore:
                    if (Windows != null && Cfg.ShareWindows && Windows.Serves(p)) Windows.OnMessage(p, t, r);
                    return;
            }
        }

        // ---- what each PC may do here

        static char Needs(Msg t)
        {
            switch (t)
            {
                case Msg.Key: case Msg.Move: case Msg.Button: case Msg.Wheel: case Msg.Sas: case Msg.Vouch: case Msg.Revoke: case Msg.NewCode: case Msg.Claim: case Msg.Scene: case Msg.Spec: case Msg.SaveScene: case Msg.Run: case Msg.Act: case Msg.Bring: case Msg.Cross: case Msg.Power: case Msg.Level: case Msg.Link: case Msg.Work: case Msg.Mute: return May.Control;
                case Msg.PutWin: case Msg.CloseWin: case Msg.RaiseWin: case Msg.Launch: case Msg.DeskAsk: case Msg.AppsAsk: case Msg.WinMouse: case Msg.WinButton: case Msg.WinWheel: case Msg.WinKey: case Msg.WinFocus: case Msg.WinHome: case Msg.WinRestore: case Msg.WinSize: case Msg.WinAsk: return May.Windows;
                case Msg.Carry: case Msg.CarryIn: case Msg.CarryOut: case Msg.CarryDone: case Msg.Find: case Msg.Fetch: return May.Files;
                case Msg.Hear: return May.Hear;
            }
            return '\0';
        }
        bool Permits(Peer p, Msg t, BinaryReader r)
        {
            char need = Needs(t); if (need != '\0' && t != Msg.Hear && !Trust.Can(p, need)) return false;
            // Who's in, who's out and the code: only for PCs with nothing held back, or a limited one could invite an unlimited friend.
            if (t == Msg.Vouch || t == Msg.Revoke || t == Msg.NewCode) { Friend f = Trust.Of(p.Id); if (f == null || !f.Whole) return false; }
            // Without control it can look, not touch.
            if ((t == Msg.WinKey || t == Msg.WinButton || t == Msg.WinWheel || t == Msg.WinMouse || t == Msg.CloseWin || t == Msg.Launch) && !Trust.Can(p, May.Control)) return false;
            if (!IsNear(p) && (need == May.Control || t == Msg.WinButton || t == Msg.WinKey || t == Msg.WinMouse)) lock (touched) touched[p.Id] = Environment.TickCount;
            if (!Gate) return true;
            // Nobody has signed in. Type, click and look, but nothing that could start a program as the system account.
            if (t == Msg.PutWin) { long at = r.BaseStream.Position, h = r.ReadInt64(); r.BaseStream.Position = at; return h < 0 && h >= -16; }
            return !(t == Msg.CloseWin || t == Msg.RaiseWin || t == Msg.Launch || t == Msg.DeskAsk || t == Msg.AppsAsk || t == Msg.Vouch || t == Msg.Revoke || t == Msg.NewCode || t == Msg.Update || t == Msg.Power || t == Msg.Level || t == Msg.Link || t == Msg.Work || t == Msg.Peek || t == Msg.Mute || need == May.Files || need == May.Hear);
        }
        readonly Dictionary<string, int> touched = new Dictionary<string, int>(); readonly HashSet<string> shown = new HashSet<string>();

        public void Allow(Peer p) { Trust.Allow(p); Friend f0 = Trust.Of(p.Id); if (f0 == null || !f0.Whole) return; foreach (Peer q in Net.All()) { Packet k = new Packet(Msg.Vouch); k.W.Write(p.Id); k.W.Write(p.Name); q.Send(k); } }
        // Out here, and on every PC that's connected.
        public void RemovePc(string key, string name) { foreach (Peer q in Net.All()) { if (q.Id == key) continue; Packet k = new Packet(Msg.Revoke); k.W.Write(key); k.W.Write(name); q.Send(k); } Trust.Remove(key, name); foreach (Peer q in Net.All()) if (q.Id == key) q.Close(); Cfg.KnownPeers.Remove(name); lock (Cfg.Macs) Cfg.Macs.Remove(name); Cfg.Save(); }
        public void ChangeCode() { string c = Config.NormalizeCode(Config.NewPairingCode()); foreach (Peer q in Net.All()) { Packet k = new Packet(Msg.NewCode); k.W.Write(c); q.Send(k); } Cfg.PairingCode = c; Cfg.Save(); Net.Rekey(); Log.Write("New pairing code"); }

        // Anyone at this PC can see that another one is using it, and stop it.
        void Watched()
        {
            if (ShowPill == null) return; HashSet<string> now = new HashSet<string>();
            foreach (Peer p in Net.All())
            {
                if (IsNear(p)) continue; int t; bool busy; lock (touched) busy = touched.TryGetValue(p.Id, out t) && unchecked(Environment.TickCount - t) < 8000; bool sees = Windows != null && Windows.Lends(p.Name); if (!busy && !sees) continue;
                now.Add("use" + p.Id); Peer q = p; Pill x = new Pill(); x.Key = "use" + p.Id; x.Pc = p.Name; x.Title = "In use by " + p.Name; x.Detail = busy ? "Typing or clicking" : "Watching a window or screen"; x.Button = "Disconnect"; x.Do = delegate { Trust.Pause(q); }; ShowPill(x);
            }
            foreach (string k in new List<string>(shown)) if (!now.Contains(k)) { shown.Remove(k); DropPill(k); }
            foreach (string k in now) shown.Add(k);
        }

        // Runs a window command on whichever PC the window lives on.
        public void Command(string pc, Msg m, Action<BinaryWriter> body)
        {
            Packet k = new Packet(m); body(k.W);
            if (Same(pc, Cfg.Name)) { BinaryReader r = new BinaryReader(new MemoryStream(k.Bytes()), System.Text.Encoding.UTF8); r.ReadByte(); Windows.Command(m, r); return; }
            Peer p = Net.Find(pc); if (p != null) p.Send(k);
        }
        // Moves the keyboard and mouse to a PC that's on screen.
        public void GoTo(string pc, int slot, double rx, double ry)
        {
            Post(delegate
            {
                Peer h = Host();
                if (h == null) { if (Net.Find(pc) != null || Same(pc, Cfg.Name)) FocusEverywhere(pc, slot, rx, ry); return; }
                Packet p = new Packet(Msg.Cross); p.W.Write(pc); p.W.Write(slot); p.W.Write(rx); p.W.Write(ry); h.Send(p);
            });
        }
        // Sharing a desk or a window with this PC at the moment.
        public bool InUse(Peer p) { return IsNear(p) && layout.Shows(p.Name) || Portals != null && Portals.Uses(p.Name) || Windows != null && Windows.Lends(p.Name); }
        public void SendClipboardTo(string pc) { if (Clip != null) Clip.SendTo(pc); }

        void OnBulk(Peer p, Msg t, BinaryReader r)
        {
            if (t == Msg.FoundFiles) { OnFound(p, r); return; }
            if (Gate) return; if (t == Msg.Report) { OnReport(p, r); return; }
            if (t == Msg.FilesResume) { if (Clip != null) Clip.OnBulk(p, t, r); return; }
            if (t == Msg.Notice) { OnNotice(p, r); return; }
            if (t == Msg.Cam) { if (Webcam != null) Webcam.Heard(p, r); return; } if (t == Msg.CamWant) { if (Webcam != null) Webcam.Wanted(p); return; }
            if (t == Msg.Pad) { if (Pads != null) Pads.Heard(p, r); return; }
            if (t == Msg.Mic) { if (Sound != null) Sound.HeardMic(p, r); return; }
            if (t == Msg.Sound) { if (Sound != null) Sound.Heard(p, r); return; }
            if (t >= Msg.WinOpen && t <= Msg.WinClose) { if (Portals != null && Cfg.ShareWindows) Portals.OnBulk(p, t, r); }
            else if (t >= Msg.DeskList) { if (Desk != null) Desk.OnBulk(p, t, r); }
            else if (Clip != null) Clip.OnBulk(p, t, r);
        }
    }
}
