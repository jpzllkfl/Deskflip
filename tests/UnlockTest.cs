// Real lock screen, real password. Only for a throwaway Windows machine: it installs the service, locks the PC,
// presses Ctrl+Alt+Del and types the password given in TEST_PASSWORD. Used by tests/unlock.ps1.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace DeskFlip
{
    static class UnlockTest
    {
        [DllImport("user32.dll")] static extern bool LockWorkStation();
        [DllImport("user32.dll")] static extern short VkKeyScan(char c);
        [DllImport("user32.dll")] static extern uint MapVirtualKey(uint c, uint how);
        static int bad; static StreamWriter log;
        static void Say(string s) { log.WriteLine(s); log.Flush(); }
        static void T(string n, bool ok) { Say((ok ? "ok   " : "FAIL ") + n); if (!ok) bad++; }
        static bool Until(int ms, Func<bool> f) { for (int i = 0; i < ms / 50; i++) { if (f()) return true; Thread.Sleep(50); } return f(); }
        static void Tap(ushort vk, ushort sc) { Injector.Key(vk, sc, false, false); Thread.Sleep(30); Injector.Key(vk, sc, false, true); Thread.Sleep(50); }
        static int Colours()
        {
            int w = Native.GetSystemMetrics(0), h = Native.GetSystemMetrics(1); IntPtr m = Marshal.AllocHGlobal(w * h * 4);
            try { if (!Secure.Frame(0, 0, w, h, m)) return -1; HashSet<int> c = new HashSet<int>(); for (int i = 0; i < w * h; i += 7) c.Add(Marshal.ReadInt32(m, i * 4) & 0xFFFFFF); return c.Count; } finally { Marshal.FreeHGlobal(m); }
        }

        static Config Pc(string name, int port, string code) { Config c = new Config(); c.Name = name; c.Port = port; c.PairingCode = code; c.IdentityKey = Identity.Create(2048); Wire w = new Wire(); w.Serial = "TESTDESK"; w.Code = 15; c.Wires.Add(w); c.UseTailscale = c.ShareClipboard = c.ShareFiles = false; return c; }
        static void Know(Config a, Config b) { Friend f = new Friend(); f.Name = b.Name; a.Friends[Identity.Id(Identity.Public(b.IdentityKey))] = f; }
        static void Press(Peer p, ushort vk, bool up) { Packet k = new Packet(Msg.Key); k.W.Write(vk); k.W.Write((ushort)MapVirtualKey(vk, 0)); k.W.Write(false); k.W.Write(up); p.Send(k); Thread.Sleep(40); }
        static void Type(Peer p, string s) { foreach (char c in s) { short v = VkKeyScan(c); bool sh = (v & 0x100) != 0; if (sh) Press(p, 0xA0, false); Press(p, (ushort)(v & 0xFF), false); Press(p, (ushort)(v & 0xFF), true); if (sh) Press(p, 0xA0, true); } Press(p, 0x0D, false); Press(p, 0x0D, true); }

        // What happens after a restart: no app is running, only the service. Another PC connects, sees the screen and types the password.
        static void Door(string file)
        {
            log = new StreamWriter(file); string pw = Environment.GetEnvironmentVariable("TEST_PASSWORD"), code = Config.NormalizeCode(Config.NewPairingCode()); Config.Dir = Path.Combine(Path.GetTempPath(), "DeskFlipDoor"); Directory.CreateDirectory(Config.Dir);
            Config locked = Pc("Locked", 47800, code), boss = Pc("Boss", 47801, code), thief = Pc("Boss", 47802, code); locked.Peers.Add("127.0.0.1:47801"); boss.KeyboardHere = thief.KeyboardHere = true; boss.Peers.Add("127.0.0.1:47800"); thief.Peers.Add("127.0.0.1:47800"); Know(locked, boss); Know(boss, locked); Know(thief, locked);
            Engine e = null, t = null;
            try
            {
                T("Windows knows whether someone is signed in", !Secure.Empty(System.Diagnostics.Process.GetCurrentProcess().SessionId) && Secure.Empty(0));
                Secure.Current = locked; Config.Saved = delegate(Config c) { if (c == locked) Secure.Keep(c); }; string er = Secure.Enable(); T("the service installs" + (er == "" ? "" : ": " + er), er == "");
                System.Security.AccessControl.AuthorizationRuleCollection rules = File.GetAccessControl(Secure.StoreFile).GetAccessRules(true, true, typeof(System.Security.Principal.SecurityIdentifier)); bool tight = rules.Count == 2; foreach (System.Security.AccessControl.FileSystemAccessRule r in rules) if (r.IdentityReference.Value != "S-1-5-18" && r.IdentityReference.Value != "S-1-5-32-544") tight = false;
                string kept = File.ReadAllText(Secure.StoreFile); T("its settings are only for the system and administrators, and encrypted", tight && kept.IndexOf(code) < 0 && kept.IndexOf("<D>") < 0);
                e = new Engine(boss, Program.MakeMonitors()); int opened = 0; long bytes = 0; Action<Peer, Msg, BinaryReader> was = e.Net.BulkReceived; e.Net.BulkReceived = delegate(Peer p, Msg m, BinaryReader r) { if (m == Msg.WinOpen) opened++; bytes += r.BaseStream.Length; }; e.Start();
                Peer q = null; T("another PC reaches it with no app running", Until(90000, delegate { q = e.Net.Find("Locked"); return q != null && (q.State & PcState.CanUnlock) != 0; })); if (q == null) return;
                t = new Engine(thief, Program.MakeMonitors()); t.Start(); Thread.Sleep(9000); T("a PC it doesn't know is turned away, even with the right code and name", t.Net.All().Count == 0); t.Net.Stop();
                T("the PC locks", LockWorkStation()); T("the other PC is told", Until(15000, delegate { return (q.State & PcState.Locked) != 0; })); Thread.Sleep(3000);
                Packet k = new Packet(Msg.PutWin); k.W.Write(-1L); k.W.Write("Boss"); new Put().Write(k.W); q.Send(k); T("it can see the screen", Until(15000, delegate { return opened > 0 && bytes > 20000; })); Say("     " + bytes / 1024 + " KB of picture");
                q.Send(new Packet(Msg.Sas)); Thread.Sleep(4000); Type(q, "wrong"); Thread.Sleep(5000); T("a wrong password doesn't open it", (q.State & PcState.Locked) != 0); Press(q, 0x0D, false); Press(q, 0x0D, true); Thread.Sleep(2500);
                Type(q, pw); T("the right one does, typed on the other PC", Until(25000, delegate { return (q.State & PcState.Locked) == 0; })); T("and it's still connected", !q.Closed);
            }
            catch (Exception x) { T("no errors: " + x, false); }
            finally
            {
                try { using (StreamReader r = new StreamReader(new FileStream(Path.Combine(Path.GetDirectoryName(Secure.StoreFile), "Service", "deskflip.log"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))) Say("--- the service's log\r\n" + r.ReadToEnd()); } catch (Exception x) { Say("no service log: " + x.Message); }
                if (t != null) t.Net.Stop(); if (e != null) e.Net.Stop(); Secure.Disable(); T("it all uninstalls", !Secure.Installed && !File.Exists(Secure.StoreFile)); Say(bad == 0 ? "Signing in after a restart works" : bad + " failed"); log.Close();
            }
        }

        [STAThread]
        static int Main(string[] a)
        {
            int? s = Secure.Run(a); if (s != null) return s.Value;
            if (a.Length == 2 && a[1] == "door") { Door(a[0]); return bad; }
            if (a.Length == 1)
            {
                // What an update does: the service is left running a file that has since been renamed, and the app starts again.
                string e0 = Secure.Enable(); Thread.Sleep(4000); string exe = System.Windows.Forms.Application.ExecutablePath; File.Move(exe, exe + ".old"); File.Copy(exe + ".old", exe);
                System.Diagnostics.ProcessStartInfo i = new System.Diagnostics.ProcessStartInfo(exe, "\"" + a[0] + "\" again"); i.UseShellExecute = false; System.Diagnostics.Process p = System.Diagnostics.Process.Start(i); p.WaitForExit(); return p.ExitCode;
            }
            log = new StreamWriter(a[0]); string pw = Environment.GetEnvironmentVariable("TEST_PASSWORD");
            try
            {
                string e = Secure.Enable(); T("the service installs" + (e == "" ? "" : ": " + e), e == "");
                Secure.Start(); T("the helper answers, after an update too", Until(45000, delegate { return Secure.Ready; })); T("nothing is locked yet", !Secure.On);
                T("the PC locks", LockWorkStation()); T("the helper sees the lock screen", Until(15000, delegate { return Secure.On; })); Thread.Sleep(3000);
                Say("     picture of the lock screen: " + Colours() + " colours"); T("its picture can be taken", Colours() > 1);
                T("Ctrl+Alt+Del is sent", Secure.CtrlAltDel()); Thread.Sleep(4000); Say("     after it: " + Colours() + " colours");
                T("still locked", Secure.On);
                foreach (char c in "wrong") { short v = VkKeyScan(c); Tap((ushort)(v & 0xFF), 0); } Tap(0x0D, 0x1C); Thread.Sleep(5000); T("a wrong password doesn't open it", Secure.On); Tap(0x0D, 0x1C); Thread.Sleep(2500);
                foreach (char c in pw) { short v = VkKeyScan(c); bool sh = (v & 0x100) != 0; if (sh) Injector.Key(0xA0, 0x2A, false, false); Tap((ushort)(v & 0xFF), 0); if (sh) Injector.Key(0xA0, 0x2A, false, true); }
                Tap(0x0D, 0x1C); T("the right one does", Until(25000, delegate { return !Secure.On; }));
            }
            catch (Exception x) { T("no errors: " + x, false); }
            finally { Secure.Stop(); Secure.Disable(); T("and it all uninstalls", !Secure.Installed); }
            Say(bad == 0 ? "Unlocking works" : bad + " failed"); log.Close(); return bad;
        }
    }
}
