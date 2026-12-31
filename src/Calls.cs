// Calls that follow you. When a program on another PC starts using a microphone, this PC lends it yours and plays its sound, and takes both back when
// the call ends. Off until you switch it on for that PC, here, where the microphone is. And one key that mutes every microphone on every PC.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace DeskFlip
{
    partial class Sound
    {
        // Windows keeps this list for its own "Teams is using your microphone".
        const string Store = "Software\\Microsoft\\Windows\\CurrentVersion\\CapabilityAccessManager\\ConsentStore\\microphone";
        public static string CallIn(RegistryKey root = null)
        {
            using (RegistryKey k = (root ?? Registry.CurrentUser).OpenSubKey(Store)) if (k != null)
            {
                foreach (string n in k.GetSubKeyNames()) if (n != "NonPackaged" && Using(k, n)) return n.Split('_')[0];
                using (RegistryKey d = k.OpenSubKey("NonPackaged")) if (d != null) foreach (string n in d.GetSubKeyNames()) { string exe = n.Substring(n.LastIndexOf('#') + 1); if (!exe.StartsWith("DeskFlip", StringComparison.OrdinalIgnoreCase) && Using(d, n)) return Path.GetFileNameWithoutExtension(exe); }
            }
            return "";
        }
        static bool Using(RegistryKey k, string n) { using (RegistryKey a = k.OpenSubKey(n)) { if (a == null) return false; object from = a.GetValue("LastUsedTimeStart"), to = a.GetValue("LastUsedTimeStop"); return from is long && to is long && (long)from != 0 && (long)to == 0; } }

        volatile string call = "";      // the program that's on a call here
        void Watch()
        {
            int gone = 0; while (!stop)
            {
                string now = ""; try { now = CallIn(); } catch { }
                try { if (now != "" && call == "" || now == "" && call != "" && ++gone >= 3) { call = now; gone = 0; Log.Write(now == "" ? "The call is over" : "A call in " + now); foreach (Peer p in eng.Net.All()) Say(p); } if (now != "") gone = 0; } catch (Exception e) { Log.Write("Calls: " + e.Message); } Thread.Sleep(1000);
            }
        }
        void Say(Peer p) { if (!eng.Trust.Can(p, May.Hear)) return; Packet k = new Packet(Msg.Call); k.W.Write(call != ""); p.Send(k); }

        // On the PC with the microphone. Only what this switched on gets switched off again.
        readonly HashSet<string> heard = new HashSet<string>(), spoke = new HashSet<string>(), calling = new HashSet<string>();
        public void Called(Peer p, bool on)
        {
            Friend f = eng.Trust.Of(p.Id); if (f == null) return; bool was; lock (calling) was = on ? !calling.Add(p.Id) : !calling.Remove(p.Id); if (was) return; if (on && f.Calls) Join(p, f); else if (!on) Leave(p.Id);
        }
        public void Follow(string key, bool on) { Friend f = eng.Trust.Of(key); if (f == null) return; f.Calls = on; eng.Cfg.Save(); bool now; lock (calling) now = calling.Contains(key); foreach (Peer p in eng.Net.All()) if (p.Id == key && now && on) Join(p, f); if (!on) Leave(key); }
        // The PCs with a call going on, this one included.
        public List<string> Calls() { List<string> l = new List<string>(); if (call != "") l.Add(eng.Cfg.Name); foreach (Peer p in eng.Net.All()) lock (calling) if (calling.Contains(p.Id)) l.Add(p.Name); return l; }
        void Join(Peer p, Friend f)
        {
            bool cable = (p.State & PcState.Cable) != 0, mic = false; if (!f.Hear) { lock (calling) heard.Add(p.Id); Hear(p.Id, true); } if (cable && MicOn == "") { lock (calling) spoke.Add(p.Id); MicTo(p); mic = true; }
            eng.Hud("Call on " + p.Name, mic ? "Your microphone and speakers are connected to it." : MicId == p.Id ? "You hear it here." : cable ? "You hear it here. Your microphone is still with " + MicOn + "." : "You hear it here. For your microphone, " + p.Name + " needs VB-CABLE.", true);
        }
        void Leave(string key)
        {
            bool h, m; lock (calling) { h = heard.Remove(key); m = spoke.Remove(key); } if (m && MicId == key) MicTo(null); if (h) Hear(key, false);
        }
        void LeftCall(Peer p) { lock (calling) calling.Remove(p.Id); Leave(p.Id); }

        // ---- one key for every microphone

        public volatile bool Muted; readonly HashSet<string> shut = new HashSet<string>(); readonly object quietly = new object();
        public void Mute(bool on)
        {
            Muted = on; Later.Do(delegate { try { Mics(on, true); } catch (Exception e) { Log.Write("Muting: " + e.Message); } });
            if (eng.DropPill != null) eng.DropPill("muted"); if (!on || eng.ShowPill == null) return; Pill x = new Pill(); x.Key = "muted"; x.Pc = eng.Cfg.Name; x.Title = "Muted on every PC"; x.Detail = "Ctrl+Alt+M turns it off"; x.Button = "Unmute"; x.Do = delegate { eng.MuteAll(false); }; eng.ShowPill(x);
        }
        // Windows' own switch on each microphone, so it holds for any program. The key turns them all back on; closing DeskFlip only the ones it muted.
        void Mics(bool on, bool all)
        {
            lock (quietly)
            {
                IEnumerator_ e = (IEnumerator_)new Enumerator(); Guid g = typeof(IVolume).GUID, none = Guid.Empty;
                foreach (Item x in Devices(true))
                {
                    if (x.Name.StartsWith("CABLE", StringComparison.OrdinalIgnoreCase)) continue; IDevice d; object o; bool was; if (e.GetDevice(x.Id, out d) < 0 || d.Activate(ref g, 23, IntPtr.Zero, out o) < 0) continue; IVolume v = (IVolume)o; if (v.GetMute(out was) < 0) continue;
                    if (on && !was) { v.SetMute(true, ref none); shut.Add(x.Id); } else if (!on && was && (all || shut.Contains(x.Id))) v.SetMute(false, ref none);
                }
                if (!on) shut.Clear();
            }
        }
    }

    partial class Engine
    {
        public void MuteAll(bool on)
        {
            Post(delegate
            {
                if (!Cfg.KeyboardHere) foreach (Peer p in Near()) if (p.KeyboardHere) { Packet k = new Packet(Msg.Mute); k.W.Write((byte)(on ? 3 : 2)); p.Send(k); return; }
                foreach (Peer p in Near()) { Packet k = new Packet(Msg.Mute); k.W.Write((byte)(on ? 1 : 0)); p.Send(k); } Sound.Mute(on); if (!on) Hud("You're not muted", "Microphones are on again.", true);
            });
        }
        void OnMute(byte what) { if (what >= 2) { if (Cfg.KeyboardHere) MuteAll(what == 3); return; } Sound.Mute(what == 1); }
    }
}
