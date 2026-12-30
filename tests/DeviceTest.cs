// The parts that need real Windows and a little help from it: a notification, a pretend camera and a pretend controller.
//   DeviceTest note | camera <DeskFlipCam.dll> | pad
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace DeskFlip
{
    static unsafe class DeviceTest
    {
        static int bad; static void Is(bool ok, string s) { Console.WriteLine((ok ? "ok   " : "FAIL ") + s); if (!ok) bad++; }
        static int Main(string[] a)
        {
            if (a[0] == "hold") { using (PadBus b = new PadBus()) { b.Set(0, new byte[12]); Thread.Sleep(600000); } return 0; }
            try { if (a[0] == "note") Note(); else if (a[0] == "camera") Camera(Path.GetFullPath(a[1])); else Pad(); } catch (Exception e) { Console.WriteLine("FAIL " + e); return 1; }
            Console.WriteLine(bad == 0 ? a[0] + " works" : "FAIL"); return bad;
        }
        static void Note()
        {
            long last = -1; Toasts.Since(ref last); Console.WriteLine("     newest was " + last); if (last < 0) last = 0;
            string ps = Path.GetTempFileName() + ".ps1"; File.WriteAllText(ps, "[void][Windows.UI.Notifications.ToastNotificationManager,Windows.UI.Notifications,ContentType=WindowsRuntime]\n[void][Windows.Data.Xml.Dom.XmlDocument,Windows.Data.Xml.Dom,ContentType=WindowsRuntime]\n$x = New-Object Windows.Data.Xml.Dom.XmlDocument\n$x.LoadXml('<toast><visual><binding template=\"ToastGeneric\"><text>Lunch?</text><text>Tacos &amp; salsa at noon</text><text placement=\"attribution\">via test</text></binding></visual></toast>')\n[Windows.UI.Notifications.ToastNotificationManager]::CreateToastNotifier('{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\\WindowsPowerShell\\v1.0\\powershell.exe').Show((New-Object Windows.UI.Notifications.ToastNotification $x))\nStart-Sleep 2\n");
            ProcessStartInfo i = new ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -File \"" + ps + "\""); i.UseShellExecute = false; using (Process p = Process.Start(i)) p.WaitForExit(30000);
            List<Notice> l = new List<Notice>(); for (int k = 0; k < 20 && l.Count == 0; k++) { Thread.Sleep(500); l = Toasts.Since(ref last); }
            foreach (Notice n in l) Console.WriteLine("     " + n.App + " | " + n.Title + " | " + n.Body); Notice q = l.Find(delegate(Notice n) { return n.Title == "Lunch?"; });
            Is(q != null, "a notification is read"); Is(q != null && q.Body == "Tacos & salsa at noon", "with its words, and not where it came from"); Is(q != null && q.App.IndexOf("powershell", StringComparison.OrdinalIgnoreCase) >= 0, "and the program's name"); Is(Toasts.Since(ref last).Count == 0, "only once");
        }
        static void Camera(string dll)
        {
            Is(Stage.Supported, "this Windows can add a camera"); using (Stage s = new Stage(dll))
            {
                Is(!s.Watched, "nobody is watching yet"); uint[] px = new uint[Stage.W * Stage.H]; for (int y = 0; y < Stage.H; y++) for (int x = 0; x < Stage.W; x++) px[y * Stage.W + x] = y < Stage.H / 2 ? (x < Stage.W / 2 ? 0xC82828u : 0x28C828u) : (x < Stage.W / 2 ? 0x2828C8u : 0xDCDCDCu);
                bool go = true; Thread t = new Thread(delegate() { fixed (uint* q = px) while (go) { s.Show(q, Stage.W); Thread.Sleep(33); } }); t.IsBackground = true; t.Start();
                Lens l = null; for (int k = 0; l == null; k++) try { l = new Lens(null, Stage.Name); } catch (IOException e) { if (k > 10) throw; Console.WriteLine("     " + e.Message + ", seen: " + Lens.Seen); Thread.Sleep(1000); } catch (Exception e) { if (k > 10) throw; Console.WriteLine("     " + e.Message); Thread.Sleep(1000); }
                Console.WriteLine("     " + l.Name + " " + l.W + "x" + l.H); uint[] got = new uint[l.W * l.H]; int n = 0; Stopwatch w = Stopwatch.StartNew(); fixed (uint* q = got) while (w.ElapsedMilliseconds < 4000) if (l.Next(q)) n++;
                double fps = n / w.Elapsed.TotalSeconds; Is(fps > 24 && fps < 33, "it runs at " + fps.ToString("0.0") + " pictures a second"); Is(s.Watched, "being watched is noticed");
                Is(Near(got[l.W * (l.H / 4) + l.W / 4], 0xC82828) && Near(got[l.W * (l.H / 4) + l.W * 3 / 4], 0x28C828) && Near(got[l.W * (l.H * 3 / 4) + l.W / 4], 0x2828C8) && Near(got[l.W * (l.H * 3 / 4) + l.W * 3 / 4], 0xDCDCDC), "the picture is right, and the right way up: " + (got[l.W * (l.H / 4) + l.W / 4] & 0xFFFFFF).ToString("X6"));
                l.End(); Thread.Sleep(3500); Is(!s.Watched, "and so is nobody watching"); go = false; t.Join();
            }
            Thread.Sleep(1500); try { Lens l = new Lens(null, Stage.Name); l.End(); Is(false, "it goes away again"); } catch (IOException) { Is(true, "it goes away again"); } Stage.Unregister();
        }
        static bool Near(uint a, uint b) { for (int s = 0; s < 24; s += 8) if (Math.Abs((int)(a >> s & 255) - (int)(b >> s & 255)) > 14) return false; return true; }
        [StructLayout(LayoutKind.Sequential)] struct STATE { public uint Seq; public ushort B; public byte LT, RT; public short LX, LY, RX, RY; } [DllImport("xinput1_4.dll")] static extern int XInputGetState(int i, out STATE s);
        static void Pad()
        {
            Is(PadBus.Installed, "the driver is there"); using (PadBus b = new PadBus())
            {
                bool set = false; STATE s = new STATE(); int slot = -1; for (int k = 0; k < 40 && slot < 0; k++) { set = b.Set(0, Pads.Bytes(0x1003, 255, 128, 12345, -12345, 77, -32768)); Thread.Sleep(250); for (int i = 0; i < 4; i++) if (XInputGetState(i, out s) == 0) { slot = i; break; } }
                if (slot >= 0) { Thread.Sleep(300); b.Set(0, Pads.Bytes(0x1003, 255, 128, 12345, -12345, 77, -32768)); Thread.Sleep(200); XInputGetState(slot, out s); }
                if (slot < 0)
                {
                    // Windows Server lacks the Xbox controller driver that Windows 10 and 11 come with, so there it gets this far and no further.
                    ProcessStartInfo q = new ProcessStartInfo("pnputil.exe", "/enum-devices /ids"); q.UseShellExecute = false; q.RedirectStandardOutput = true; string all; using (Process x = Process.Start(q)) all = x.StandardOutput.ReadToEnd().Replace("\r", "");
                    foreach (string one in all.Split(new string[] { "\n\n" }, StringSplitOptions.None)) if (one.Contains("USB\\VID_045E&PID_028E") && one.Contains("28 (0x1C)")) { Is(true, "Windows sees an Xbox 360 controller plugged in"); Console.WriteLine("     but this edition has no driver for one, so buttons and sticks are untested"); return; }
                }
                Is(set, "it takes a controller's state"); Is(slot >= 0 && s.B == 0x1003 && s.LT == 255 && s.RT == 128 && s.LX == 12345 && s.LY == -12345 && s.RX == 77 && s.RY == -32768, "and games see exactly that");
                b.Out(0); Thread.Sleep(1500); if (slot >= 0) Is(XInputGetState(slot, out s) != 0, "and it can be unplugged");
            }
        }
    }
}
