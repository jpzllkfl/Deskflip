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

        [STAThread]
        static int Main(string[] a)
        {
            int? s = Secure.Run(a); if (s != null) return s.Value;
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
