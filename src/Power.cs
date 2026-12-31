// Sleep, wake and locking: keeping PCs awake together, handing a monitor back when its PC goes dark, and waking it again.
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;

namespace DeskFlip
{
    static class PcState { public const int Asleep = 1, Dark = 2, Locked = 4, CanUnlock = 8, Guarded = 16, SigningIn = 32, Video = 64, Cable = 128, Cam = 256, Tells = 512, Parts = 1024, Frames = 2048; }

    partial class Engine
    {
        volatile int mine;
        public int MyState { get { return mine; } }
        public void Set(int flag, bool on)
        {
            int now = on ? mine | flag : mine & ~flag; if (now == mine) return; mine = now;
            foreach (Peer p in Net.All()) SendMine(p);
        }
        void SendMine(Peer p) { Packet k = new Packet(Msg.State); k.W.Write(mine); p.Send(k); }

        // This PC is about to sleep: say so while there's still time.
        public void GoingToSleep() { Set(PcState.Asleep, true); Thread.Sleep(200); }
        public void WokeUp() { mine &= ~PcState.Asleep; foreach (Peer p in Net.All()) p.Close(); }        // every connection from before is stale

        void OnState(Peer p, int s)
        {
            int was = p.State; p.State = s;
            if ((s & PcState.Asleep) != 0) { p.Close(); return; }
            if ((s & PcState.SigningIn) != 0) signing[p.Name] = DateTime.UtcNow;
            if ((s & PcState.Locked) == 0) p.Hinted = false; else if ((was & PcState.Locked) == 0) { if (Same(focus, p.Name)) Arrive(p); else if (layout.Shows(p.Name)) Hint(p); }
            if (Cfg.KeyboardHere && (was & PcState.Dark) != 0 && (s & PcState.Dark) == 0) Post(delegate { BringBack(p.Name); });
            if (PeersChanged != null) PeersChanged();
        }
        // The keyboard has just moved to a locked PC: have its password box up by the time anyone types.
        void Arrive(Peer p)
        {
            if (p == null || !Cfg.KeyboardHere || (p.State & PcState.Locked) == 0) return;
            if ((p.State & PcState.CanUnlock) == 0) { Hint(p); return; }
            // A PC that's lighting its screens needs a moment before it listens.
            Later.Do(delegate { Thread.Sleep((p.State & PcState.Dark) != 0 ? 1500 : 500); if (Same(focus, p.Name) && (p.State & PcState.Locked) != 0) p.Send(new Packet(Msg.Sas)); });
        }
        // On the locked PC itself. Windows puts the password box away after half a minute; a click brings it back.
        int knocked = Environment.TickCount - 60000;
        void Knock(bool click)
        {
            if ((mine & PcState.Locked) == 0) return; int now = Environment.TickCount; bool quiet = unchecked(now - knocked) > 25000; knocked = now;
            if (click && quiet && Secure.On) Secure.CtrlAltDel();
        }
        void Hint(Peer p)
        {
            if (!Cfg.KeyboardHere || p.Hinted) return; p.Hinted = true;
            Hud(p.Name + " is locked", (p.State & PcState.CanUnlock) != 0 ? "Go to its screen and type your password. Ctrl+Alt+End is its Ctrl+Alt+Del." : "To unlock it from here, turn on \"Unlock from other PCs\" in its settings.", false);
        }

        // ---- the desk as a whole

        class Back { public string Spec; public long Version; public DateTime Until; public bool Asked; }
        readonly Dictionary<string, Back> back = new Dictionary<string, Back>(StringComparer.OrdinalIgnoreCase);     // engine thread
        readonly Dictionary<string, DateTime> gone = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase); // power thread
        readonly Dictionary<string, int> trusted = new Dictionary<string, int>(), odd = new Dictionary<string, int>();   // ddc thread
        long trustedAt;

        public static int IdleSeconds(Hook h)
        {
            Native.LASTINPUT l = new Native.LASTINPUT(); l.cb = Marshal.SizeOf(typeof(Native.LASTINPUT)); int now = Environment.TickCount;
            int i = Native.GetLastInputInfo(ref l) ? unchecked(now - l.time) : int.MaxValue; if (h != null) i = Math.Min(i, unchecked(now - h.LastTick)); return Math.Max(0, i) / 1000;
        }

        void PowerLoop()
        {
            bool here = false; int tick = 0, said = 0;
            while (true)
            {
                Thread.Sleep(1000); tick++;
#if SIM
                try { int f = int.Parse(File.ReadAllText(Path.Combine(Config.Dir, "state.txt"))); foreach (int b in new int[] { 2, 4, 8 }) Set(b, (f & b) != 0); } catch { }
#endif
                try
                {
                    Watched();
                    if (!Cfg.KeyboardHere) continue;
                    bool was = here; here = IdleSeconds(InputHook) < 60 && (mine & PcState.Locked) == 0;
                    // One desk, one idle timer: while someone's working on any of these PCs, none of them nods off.
                    if (here && Cfg.KeepAwake && (!was || tick - said >= 20))
                    {
                        said = tick; Native.SetThreadExecutionState(3);
                        foreach (Peer p in Net.All()) if (IsNear(p) || Portals != null && Portals.Uses(p.Name)) p.Send(new Packet(Msg.Awake));
                    }
                    Vacant(here, !was);
                    if (here && (tick % 10 == 0 || oddOne)) ddc.Add(Follow);
                }
                catch (Exception e) { Log.Write("Power: " + e.Message); }
            }
        }

        // A PC that owns a monitor but isn't there any more: give the monitor to one that is, or the pointer has nowhere to go.
        void Vacant(bool here, bool justBack)
        {
            Layout l = layout; HashSet<string> owners = new HashSet<string>(l.Owners, StringComparer.OrdinalIgnoreCase);
            foreach (string pc in owners)
            {
                if (pc == "" || Same(pc, Cfg.Name)) continue;
                Peer p = Net.Find(pc); bool dark = p != null && (p.State & PcState.Dark) != 0; DateTime t, t2;
                if (p != null && !dark) { gone.Remove(pc); continue; }
                if (!gone.TryGetValue(pc, out t)) { gone[pc] = t = DateTime.UtcNow; }
                // Nobody's here to notice. Let the monitors rest, and sort it out when someone comes back.
                if (!here) continue;
                // It may only be restarting, or lighting its screens after a switch.
                double wait = p == null ? signing.TryGetValue(pc, out t2) && (DateTime.UtcNow - t2).TotalSeconds < 90 ? 75 : 8 : 6; if (asleep.ContainsKey(pc)) wait = 0;
                if ((DateTime.UtcNow - t).TotalSeconds < wait || sceneTick != 0 && unchecked(Environment.TickCount - sceneTick) < 8000 && !asleep.ContainsKey(pc)) continue;
                gone.Remove(pc); string name = pc; bool away = p == null; Post(delegate { GiveUp(name, away, justBack); });
            }
        }
        readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTime> signing = new System.Collections.Concurrent.ConcurrentDictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> asleep = new System.Collections.Concurrent.ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        bool WiredTo(string pc, int slot)
        {
            List<Wire> w = WiresOf(pc); if (slots[slot].Serial != "") foreach (Wire x in w) if (x.Serial == slots[slot].Serial) return true;
            return w.Count == slots.Count;
        }
        void GiveUp(string pc, bool away, bool wake)
        {
            if (!layout.Shows(pc)) return;
            if (Net.Find(pc) != null && (Net.Find(pc).State & PcState.Dark) == 0) return;
            string[] o = (string[])layout.Owners.Clone(); Back b = new Back(); b.Spec = string.Join(" | ", o); b.Until = DateTime.UtcNow.AddSeconds(90);
            for (int i = 0; i < o.Length; i++)
            {
                if (!Same(o[i], pc)) continue; string to = null;
                foreach (string c in PCs()) if (!Same(c, pc) && WiredTo(c, i) && (to == null || Same(c, Cfg.Name))) to = c;
                if (to == null) return; o[i] = to;
            }
            Log.Write(pc + (away ? " is gone" : "'s screens are off") + ", so its monitor goes to " + string.Join(" | ", o));
            Apply(string.Join(" | ", o)); b.Version = version; back[pc] = b;
            sceneLabel = pc + (away ? " isn't answering" : "'s screen went off"); bool can = Cfg.Macs.ContainsKey(pc);
            Hud(pc + (away ? " went to sleep or lost its connection" : "'s screen went off"), "Its monitor is yours again." + (wake && can ? " Waking it now." : " Click it in the dock to bring it back."), false);
            if (wake && can) Wake(pc);
        }

        // It's back, and nothing has been switched since: put its screens back too.
        bool BringBack(string pc)
        {
            Back b; if (!back.TryGetValue(pc, out b)) return false;
            if (b.Version != version || DateTime.UtcNow > b.Until) { back.Remove(pc); return false; }
            Peer p = Net.Find(pc); if (p == null) return false;
            p.Send(new Packet(Msg.Awake));
            if ((p.State & PcState.Dark) != 0) return true;     // when its screens light up, we're called again
            back.Remove(pc); Log.Write(pc + " is back"); Apply(b.Spec); return true;
        }

        // ---- what the monitors themselves say

        // Monitors have buttons, and minds of their own. If one has plainly gone to another PC, go along with it.
        volatile bool oddOne;       // one looked different: look again a second later rather than ten
        void Follow()
        {
            oddOne = false; if (Urgent > 0) return;
            if (sceneTick != 0 && unchecked(Environment.TickCount - sceneTick) < 8000) return;
            if (trustedAt != version) { trusted.Clear(); odd.Clear(); trustedAt = version; }
            List<Mon> mons = Monitors.List(); int[] at = Layout.MatchSlots(mons, slots);
            for (int i = 0; i < mons.Count; i++)
            {
                if (at[i] < 0 || mons[i].Serial == "") continue; string serial = mons[i].Serial, owner = slots[at[i]].Owner;
                int now = Asked(mons[i]); if (now <= 0) { odd.Remove(serial); continue; }
                string who = null; int hits = 0; foreach (string pc in PCs()) foreach (Wire w in WiresOf(pc)) if (w.Serial == serial && w.Code == now) { who = pc; hits++; }
                if (Same(who, owner)) { trusted[serial] = 1; odd.Remove(serial); continue; }
                // Some monitors always name the input of whoever is asking. Only believe one that has been right since the last switch.
                if (hits != 1 || !trusted.ContainsKey(serial)) continue;
                int n; odd.TryGetValue(serial, out n); odd[serial] = ++n; if (n < 2) { oddOne = true; continue; }
                odd.Remove(serial); int slot = at[i]; string to = who; long v = version; Post(delegate { if (v == version) Adopt(slot, to); });
            }
        }
        void Adopt(int slot, string pc)
        {
            if (slot >= slots.Count || Same(slots[slot].Owner, pc)) return;
            List<Slot> next = new List<Slot>(); foreach (Slot s in slots) { Slot c = new Slot(); c.Serial = s.Serial; c.Code = s.Code; c.Owner = s.Owner; next.Add(c); }
            next[slot].Owner = pc; next[slot].Code = 0; slots = next; RefreshLayout(); version = Math.Max(version + 1, DateTime.UtcNow.Ticks);
            foreach (Peer p in Near()) SendState(p);
            Log.Write("Monitor " + (slot + 1) + " switched to " + pc + " by itself");
            if (!layout.Shows(focus)) FocusEverywhere(layout.Shows(Cfg.Name) ? Cfg.Name : pc, -1, 0, 0);
            Hud("Monitor " + (slot + 1) + " is on " + pc, "It changed by itself, so DeskFlip followed.", false);
            if (PeersChanged != null) PeersChanged();
        }

        // ---- waking

        public List<string> Sleepers() { List<string> l = new List<string>(); lock (Cfg.Macs) foreach (string n in Cfg.Macs.Keys) if (Net.Find(n) == null && Cfg.KnownPeers.ContainsKey(n)) l.Add(n); return l; }

        // This PC's network cards, for others to wake it by.
        public static string MyMacs()
        {
            List<string> l = new List<string>();
            try
            {
                foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType == NetworkInterfaceType.Loopback || n.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    string m = n.GetPhysicalAddress().ToString(); if (m.Length == 12 && m != "000000000000" && n.GetIPProperties().GatewayAddresses.Count > 0 && !l.Contains(m)) l.Add(m);
                }
            }
            catch { }
            return string.Join(",", l.ToArray());
        }
        public static byte[] MagicPacket(string mac)
        {
            byte[] m = new byte[6]; if (mac.Length != 12) return null; for (int i = 0; i < 6; i++) if (!byte.TryParse(mac.Substring(i * 2, 2), System.Globalization.NumberStyles.HexNumber, null, out m[i])) return null;
            byte[] b = new byte[102]; for (int i = 0; i < 6; i++) b[i] = 0xFF; for (int i = 0; i < 16; i++) Buffer.BlockCopy(m, 0, b, 6 + i * 6, 6); return b;
        }
        public static void Magic(string macs)
        {
            foreach (string mac in macs.Split(','))
            {
                byte[] b = MagicPacket(mac.Trim()); if (b == null) continue;
                foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (UnicastIPAddressInformation a in n.GetIPProperties().UnicastAddresses)
                        if (a.Address.AddressFamily == AddressFamily.InterNetwork)
                            try { using (UdpClient u = new UdpClient(new IPEndPoint(a.Address, 0))) 
                            {
                                u.EnableBroadcast = true; u.Send(b, b.Length, new IPEndPoint(IPAddress.Broadcast, 9));
                                byte[] ip = a.Address.GetAddressBytes(), mask = a.IPv4Mask.GetAddressBytes(); if (mask[0] != 0) { for (int k = 0; k < 4; k++) ip[k] |= (byte)~mask[k]; u.Send(b, b.Length, new IPEndPoint(new IPAddress(ip), 9)); }
                            } } catch { }
                }
            }
        }
        void Wake(string pc)
        {
            string m; lock (Cfg.Macs) if (!Cfg.Macs.TryGetValue(pc, out m)) return;
            Log.Write("Waking " + pc);
            Later.Do(delegate
            {
                for (int i = 0; i < 15 && Net.Find(pc) == null; i++) { try { Magic(m); } catch { } Thread.Sleep(3000); }
                if (Net.Find(pc) == null) Post(delegate { Back b; if (back.TryGetValue(pc, out b) && b.Asked) { back.Remove(pc); Hud(pc + " didn't wake up", "It may be off, or not set to wake over the network. Press its power button.", true); } });
            });
        }
        public void WakeOnly(string pc) { Hud("Waking " + pc, "This can take a few seconds.", false); Wake(pc); }
        // Someone asked for a PC that isn't answering. True if there's a way to call it.
        bool WakeFor(string pc, string spec)
        {
            lock (Cfg.Macs) if (!Cfg.Macs.ContainsKey(pc)) return false;
            Back b = new Back(); b.Spec = spec; b.Version = version; b.Asked = true; b.Until = DateTime.UtcNow.AddSeconds(120); back[pc] = b;
            Hud("Waking " + pc, "Its screen comes up as soon as it answers.", false); Wake(pc); return true;
        }

        // ---- unlocking

        // Ctrl+Alt+Del for whichever PC is in use. The real keys always go to the PC the keyboard is plugged into.
        void CtrlAltDelHere()
        {
            string on = Portals == null ? null : Portals.InFront(); Peer p = on == null ? null : Net.Find(on);
            if (p != null) { p.Send(new Packet(Msg.Sas)); if ((p.State & PcState.CanUnlock) == 0) NoUnlock(p.Name); return; }
            if (!Secure.CtrlAltDel()) NoUnlock(Cfg.Name);
        }
        void NoUnlock(string pc) { Tell(pc + " can't take Ctrl+Alt+Del yet", "In DeskFlip's settings on " + pc + ", turn on \"Unlock from other PCs\"."); }

        // From the dock: go to a locked PC's screen and bring up its password box.
        public void Unlock(string pc, int slot)
        {
            Peer p = Net.Find(pc); if (p == null) return; bool near = IsNear(p); int at = -1; string[] o = layout.Owners;
            for (int i = 0; i < o.Length; i++) if (Same(o[i], pc)) at = i;
            if (!near || at < 0) { ShowPc(pc, slot); at = slot; }
            Later.Do(delegate
            {
                Thread.Sleep(o.Length > 0 && near ? 600 : 300); if (near) GoTo(pc, at, .5, .6);
                Thread.Sleep(300); if (near && at >= 0 && Same(focus, pc) && (p.State & PcState.CanUnlock) != 0) return;      // sent on arrival
                if ((p.State & PcState.CanUnlock) != 0) p.Send(new Packet(Msg.Sas)); else Hint(p);
            });
        }
    }
}
