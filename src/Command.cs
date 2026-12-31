// One list of things DeskFlip can be told to do. Automation, the phone page and scripts all go through here.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;

namespace DeskFlip
{
    partial class Engine
    {
        public const string Help = "layout 1-9 | keep 1-9 | unkeep 1-9 | mute | unmute | home | show <pc> <screen> | desk | find | history | shot | lock [pc] | sleep [pc] | restart [pc] | off [pc] | wake <pc> | brightness 0-100 | contrast 0-100 | dim | copy <text> | open <web address> [on <pc>] | mic <pc>|off | camera <pc>|off | pad <pc>|off | notifications | listen | status";
        static readonly string[] safe = { "layout", "home", "show", "lock", "sleep", "wake", "brightness", "contrast", "dim", "copy", "status", "mute" };
        // What a phone may ask for: nothing that shuts a PC down, opens a window or reads anything back but the status.
        public static bool PhoneMay(string line) { return Array.IndexOf(safe, (line ?? "").Trim().Split(' ')[0].ToLowerInvariant()) >= 0; }

        // Returns what happened, starting with "ok" if it worked.
        public string Run(string line)
        {
            line = (line ?? "").Trim(); int sp = line.IndexOf(' '); string c = (sp < 0 ? line : line.Substring(0, sp)).ToLowerInvariant(), a = sp < 0 ? "" : line.Substring(sp + 1).Trim(); int n;
            switch (c)
            {
                case "layout": if (!int.TryParse(a, out n)) foreach (KeyValuePair<int, string> k in SceneList()) if (string.Equals(k.Value, a, StringComparison.OrdinalIgnoreCase)) n = k.Key; if (n < 1 || n > 9) return "Say which layout, 1 to 9, or its name."; if (!SceneList().Exists(delegate(KeyValuePair<int, string> k) { return k.Key == n; })) return "There's no layout " + n + "."; Do(n); return "ok";
                case "home": Do(0); return "ok";
                case "report": Report(); return "ok";
                case "keep": case "unkeep": if (!int.TryParse(a, out n) || !(Host() != null || HasScene(n))) return "Say which saved layout, 1 to 9."; KeepWindows(n, c == "keep"); return "ok";
                case "mute": case "unmute": MuteAll(c == "mute"); return "ok";
                case "undo": if (Updater.Before == "" || UpdateAsked == null) return "There's no earlier version on this PC."; UpdateAsked(Updater.Before); return "ok " + Updater.Before;
                case "show":
                {
                    int at = a.LastIndexOf(' '); int s = 0; string pc = a; if (at > 0) { s = ScreenNumber(a.Substring(at + 1)); if (s >= 0) pc = a.Substring(0, at).Trim(); else s = 0; }
                    pc = Named(pc); if (pc == null) return "No PC called " + a + " is connected."; if (s >= layout.Owners.Length) return "There's no such screen."; ShowPc(pc, s); return "ok";
                }
                case "desk": Do(Picker); return "ok";
                case "find": Do(FindFiles); return "ok";
                case "history": Do(History_); return "ok";
                case "notifications": Do(Notices_); return "ok";
                case "camera": { if (a.ToLowerInvariant() == "off") { Webcam.Lend(null); return "ok"; } string pc = Named(a); if (pc == null || Same(pc, Cfg.Name)) return "Say which other PC may use this camera, or off."; Webcam.Lend(Net.Find(pc)); return "ok"; }
                case "pad": { if (a.ToLowerInvariant() == "off") { Pads.Send(null); return "ok"; } string pc = Named(a); if (pc == null || Same(pc, Cfg.Name)) return "Say which other PC should get this controller, or off."; Pads.Send(Net.Find(pc)); return "ok"; }
                case "shot": Do(Shot); return "ok";
                case "lock": case "sleep": case "restart": case "off": return Power(c, a);
                case "wake": { string w = null; lock (Cfg.Macs) foreach (string k in Cfg.Macs.Keys) if (Same(k, a)) w = k; if (w == null) return "I don't know how to wake " + a + "."; WakeOnly(w); return "ok"; }
                case "brightness": case "contrast": if (!int.TryParse(a, out n) || n < 0 || n > 100) return "Give a number from 0 to 100."; Level(c == "contrast" ? (byte)0x12 : (byte)0x10, n); return "ok";
                case "dim": { int now = Bright; Level(0x10, now > 25 ? 15 : 70); return "ok"; }
                case "copy": if (a == "" || a.Length > 50000 || Clip == null) return "Nothing to copy."; Clip.Take(a, "your phone"); return "ok";
                case "open":
                {
                    int on = a.LastIndexOf(" on ", StringComparison.OrdinalIgnoreCase); string to = on > 0 ? Named(a.Substring(on + 4).Trim()) : Cfg.Name, u = on > 0 ? a.Substring(0, on).Trim() : a; if (to == null) return "No PC called " + a.Substring(on + 4) + " is connected."; if (Web(u) == null) return "That isn't a web address.";
                    if (Same(to, Cfg.Name)) { OpenHere(u); return "ok"; } Packet k = new Packet(Msg.Link); k.W.Write(u); Net.Find(to).Send(k); return "ok";
                }
#if SIM || CRASH
                case "crash": { System.Threading.Thread t = new System.Threading.Thread(delegate() { throw new Exception("on purpose"); }); t.Start(); return "ok"; }
                case "oops": Later.Do(delegate { throw new Exception("on purpose, contained"); }); return "ok";
                case "drop": foreach (Peer p in Net.All()) p.Close(); return "ok";
#endif
                case "listen": Do(Listen_); return "ok";
                case "mic": { if (a.ToLowerInvariant() == "off") { Sound.MicTo(null); return "ok"; } string pc = Named(a); if (pc == null || Same(pc, Cfg.Name)) return "Say which other PC should hear this microphone, or off."; Sound.MicTo(Net.Find(pc)); return "ok"; }
                case "status": return "ok " + StatusJson();
            }
            return "Commands: " + Help;
        }
        static int ScreenNumber(string s) { s = s.ToLowerInvariant(); int n; if (s == "left" || s == "top") return 0; if (s == "right" || s == "bottom") return 1; return int.TryParse(s, out n) && n >= 1 && n <= 16 ? n - 1 : -1; }
        string Named(string pc) { if (Same(pc, Cfg.Name)) return Cfg.Name; Peer p = Net.Find(pc); return p == null ? null : p.Name; }

        static string Q(string s) { StringBuilder b = new StringBuilder("\""); foreach (char c in s ?? "") if (c == '"' || c == '\\') b.Append('\\').Append(c); else if (c < 32 || c == '<') b.Append("\\u").Append(((int)c).ToString("x4")); else b.Append(c); return b.Append('"').ToString(); }
        public string StatusJson()
        {
            StringBuilder b = new StringBuilder("{\"name\":" + Q(Cfg.Name) + ",\"focus\":" + Q(focus) + ",\"sees\":" + (Cfg.PhoneSees ? "true" : "false") + ",\"muted\":" + (Sound != null && Sound.Muted ? "true" : "false") + ",\"calls\":[" + (Sound == null ? "" : string.Join(",", Sound.Calls().ConvertAll<string>(Q).ToArray())) + "],\"brightness\":" + Bright + ",\"screens\":["); Layout l = layout;
            for (int i = 0; i < l.Owners.Length; i++) b.Append(i > 0 ? "," : "").Append("{\"name\":" + Q(ScreenName(i)) + ",\"shows\":" + Q(Portals != null && Portals.ScreenOn(i) != null ? Portals.ScreenOn(i) : l.Owners[i]) + "}");
            b.Append("],\"pcs\":["); List<string> all = PCs(); foreach (Peer p in Far()) all.Add(p.Name); bool f = true;
            foreach (string pc in all) { Peer p = Net.Find(pc); int s = p == null ? mine : p.State; b.Append(f ? "" : ",").Append("{\"name\":" + Q(pc) + ",\"state\":" + Q((s & PcState.Locked) != 0 ? "locked" : (s & PcState.Dark) != 0 ? "screen off" : "on") + ",\"far\":" + (IsFar(pc) ? "true" : "false") + "}"); f = false; }
            foreach (string pc in Sleepers()) { b.Append(f ? "" : ",").Append("{\"name\":" + Q(pc) + ",\"state\":\"asleep\",\"far\":false}"); f = false; }
            b.Append("],\"layouts\":["); f = true; foreach (KeyValuePair<int, string> s in SceneList()) { b.Append(f ? "" : ",").Append("{\"n\":" + s.Key + ",\"name\":" + Q(s.Value.Replace(" | ", " + ")) + "}"); f = false; }
            return b.Append("]}").ToString();
        }

        // ---- names for the screens

        public bool Stacked { get { Rectangle[] p = Cfg.Place.Length == layout.Owners.Length ? Cfg.Place : layout.Rects; if (p.Length != 2) return false; int dx = Math.Abs(p[0].X + p[0].Width / 2 - p[1].X - p[1].Width / 2), dy = Math.Abs(p[0].Y + p[0].Height / 2 - p[1].Y - p[1].Height / 2); return dy > dx; } }
        public string ScreenName(int i) { int n = layout.Owners.Length; return n == 1 ? "Screen" : n == 2 ? Stacked ? i == 0 ? "Top screen" : "Bottom screen" : i == 0 ? "Left screen" : "Right screen" : "Screen " + (i + 1); }

        // ---- brightness and contrast, through whichever PC the monitor is listening to

        public volatile int Bright = 50, Contrast = 50;
        int levelJob;
        public void Level(byte what, int percent)
        {
            percent = Math.Max(0, Math.Min(100, percent)); if (what == 0x10) Bright = percent; else Contrast = percent; int j = Interlocked.Increment(ref levelJob);
            // A slider asks far faster than a monitor can answer, so only the latest wish counts.
            new Thread(delegate() { Thread.Sleep(120); if (j != levelJob) return; Packet k = new Packet(Msg.Level); k.W.Write(what); k.W.Write(percent); foreach (Peer p in Near()) p.Send(k); LevelHere(what, percent); }) { IsBackground = true }.Start();
        }
        void LevelHere(byte what, int percent) { if (what == 0x10) Bright = percent; else Contrast = percent; ddc.Add(delegate { foreach (Mon m in Monitors.List()) { int now, max; if (Monitors.Get(m, what, out now, out max) && max > 0) Monitors.Set(m, what, percent * max / 100); } }); }
        public void ReadLevels() { ddc.Add(delegate { foreach (Mon m in Monitors.List()) { int now, max; if (Monitors.Get(m, 0x10, out now, out max) && max > 0) { Bright = now * 100 / max; if (Monitors.Get(m, 0x12, out now, out max) && max > 0) Contrast = now * 100 / max; if (PeersChanged != null) PeersChanged(); return; } } }); }

        // ---- web pages: opened for real on the other PC, in its own browser

        public static string Web(string u) { Uri x; u = (u ?? "").Trim(); return u.Length < 4000 && u.IndexOfAny(new char[] { '"', ' ', '\r', '\n', '\t' }) < 0 && Uri.TryCreate(u, UriKind.Absolute, out x) && (x.Scheme == "http" || x.Scheme == "https") && x.Host != "" ? x.AbsoluteUri : null; }
        public bool OpenHere(string u)
        {
            u = Web(u); if (u == null) return false; Log.Write("Opening a link");
#if !SIM
            Process.Start("explorer.exe", "\"" + u + "\"");      // as you, in your browser, not as administrator
#endif
            return true;
        }
        void LinkFromHere()
        {
            if (Clip == null) return; Clip.Text(delegate(string t) { if (Web(t) == null) { Hud("Copy a link first", "Then Ctrl+Alt+O opens it on the other PC.", false); return; } Peer to = null; foreach (Peer p in Net.All()) if (layout.Shows(p.Name)) to = p; if (to == null) { List<Peer> l = Near(); if (l.Count == 0) l = Far(); if (l.Count > 0) to = l[0]; } if (to == null) { Hud("No other PC is connected", "", false); return; } Packet k = new Packet(Msg.Link); k.W.Write(t.Trim()); to.Send(k); Hud("Opened on " + to.Name, Web(t).Length > 60 ? Web(t).Substring(0, 60) + "..." : Web(t), false); });
        }

        // ---- lock, sleep, restart and shut down, one PC or all of them

        [DllImport("user32.dll")] static extern bool LockWorkStation();
        string Power(string what, string pc)
        {
            bool all = pc == "" || pc.ToLowerInvariant() == "all"; string one = all ? null : Named(pc); if (!all && one == null) return "No PC called " + pc + " is connected.";
            foreach (Peer p in Net.All()) if (all || Same(one, p.Name)) { Packet k = new Packet(Msg.Power); k.W.Write(what); p.Send(k); }
            if (all || Same(one, Cfg.Name)) { string w = what; Later.Do(delegate { Thread.Sleep(400); PowerHere(w, Cfg.Name); }); } return "ok";
        }
        void PowerHere(string what, string who)
        {
            Log.Write((what == "off" ? "Shut down" : what == "lock" ? "Lock" : what == "sleep" ? "Sleep" : "Restart") + ", asked by " + who);
#if !SIM
            if (what == "lock") LockWorkStation();
            else if (what == "sleep") System.Windows.Forms.Application.SetSuspendState(System.Windows.Forms.PowerState.Suspend, false, false);
            else if (what == "restart" || what == "off")
            {
                // Programs with unsaved work get to say so: this never forces them.
                ProcessStartInfo i = new ProcessStartInfo("shutdown.exe", (what == "off" ? "/s" : "/r") + " /t 5"); i.UseShellExecute = false; i.CreateNoWindow = true; Process.Start(i);
            }
#endif
        }

        // ---- a picture of the screen the pointer is on, straight to the clipboard

        void ShotHere()
        {
            if (Clip == null) return; Native.POINT c; Native.GetCursorPos(out c); Rectangle r = System.Windows.Forms.Screen.FromPoint(new Point(c.X, c.Y)).Bounds; Layout l = layout; int i = l.IndexAt(c.X, c.Y); if (i >= 0) r = l.Rects[i];
            try { Bitmap b = new Bitmap(r.Width, r.Height, System.Drawing.Imaging.PixelFormat.Format24bppRgb); using (Graphics g = Graphics.FromImage(b)) g.CopyFromScreen(r.Location, Point.Empty, r.Size); Clip.Take(b); Hud("Screenshot copied", "Paste it on any PC.", false); }
            catch (Exception e) { Log.Write("Screenshot: " + e.Message); Hud("Couldn't take a screenshot", e.Message, true); }
        }

        // ---- "DeskFlipHand.exe /do layout 2", for scripts, Stream Deck and shortcuts

        static string PipeName { get { return "DeskFlipDo" + (Environment.GetEnvironmentVariable("DESKFLIP_DIR") ?? "").Replace("\\", "_").Replace(":", ""); } }
        void Listen()
        {
            while (true)
            {
                try
                {
                    PipeSecurity s = new PipeSecurity(); s.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User, PipeAccessRights.ReadWrite | PipeAccessRights.CreateNewInstance, AccessControlType.Allow));
                    using (NamedPipeServerStream p = new NamedPipeServerStream(PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.None, 0, 0, s))
                    {
                        p.WaitForConnection(); StreamReader r = new StreamReader(p); string line = r.ReadLine(), a; try { a = Run(line); } catch (Exception e) { a = e.Message; }
                        StreamWriter w = new StreamWriter(p); w.WriteLine(a); w.Flush(); try { p.WaitForPipeDrain(); } catch { }
                    }
                }
                catch (Exception e) { Log.Write("Commands: " + e.Message); Thread.Sleep(5000); }
            }
        }
        [DllImport("kernel32.dll")] static extern bool AttachConsole(int pid); [DllImport("kernel32.dll")] static extern IntPtr GetStdHandle(int n); [DllImport("kernel32.dll")] static extern int GetFileType(IntPtr h);
        public static int Ask(string line)
        {
            string a; try { using (NamedPipeClientStream p = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut)) { p.Connect(3000); StreamWriter w = new StreamWriter(p); w.WriteLine(line); w.Flush(); a = new StreamReader(p).ReadLine() ?? ""; } } catch (Exception e) { a = "DeskFlip isn't running: " + e.Message; }
            bool ok = a.StartsWith("ok"); try { if (GetFileType(GetStdHandle(-11)) != 0 || AttachConsole(-1)) { StreamWriter o = new StreamWriter(Console.OpenStandardOutput()); o.WriteLine(ok && a.Length > 3 ? a.Substring(3) : a); o.Flush(); } } catch { } return ok ? 0 : 1;
        }
        void StartCommands() { Thread t = new Thread(Listen); t.IsBackground = true; t.Name = "commands"; t.Start(); }
    }
}
