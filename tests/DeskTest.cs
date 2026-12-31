// The screen changes, as when a monitor switches to another PC, and every window is squeezed. When the screen is back, so are the windows.
//   DeskTest            checks
//   DeskTest windows    is a program with some windows
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace DeskFlip
{
    static class DeskTest
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct MODE { [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string N; public short A, B, Size, E; public int Fields, X, Y, O, P; public short C, D, G, H, I; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Q; public short L; public int Bits, W, T, Z, R; }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettings(ref MODE m, int f); [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettings(string d, int n, ref MODE m); [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string c, string t);
        static void Size(int w, int h) { MODE m = new MODE(); m.Size = (short)Marshal.SizeOf(typeof(MODE)); EnumDisplaySettings(null, -1, ref m); m.W = w; m.T = h; m.Fields = 0x180000; int r = ChangeDisplaySettings(ref m, 0); Console.WriteLine("     screen to " + w + "x" + h + ": " + r); }
        static readonly string[] names = { "desk one", "desk two", "desk three", "desk four", "desk five" };
        static string Where() { StringBuilder s = new StringBuilder(); foreach (string n in names) { IntPtr h = FindWindow(null, n); Native.RECT r; Native.GetWindowRect(h, out r); s.Append(n.Substring(5) + (Native.IsIconic(h) ? " minimized" : Native.IsZoomed(h) ? " maximized" : " " + r.Left + "," + r.Top + " " + (r.Right - r.Left) + "x" + (r.Bottom - r.Top)) + "; "); } return s.ToString(); }
        static string Order() { List<string> l = new List<string>(); Native.EnumWindows(delegate(IntPtr h, IntPtr z) { string t = WindowShare.Title(h); if (Array.IndexOf(names, t) >= 0 && !Native.IsIconic(h)) l.Add(t.Substring(5)); return true; }, IntPtr.Zero); return string.Join(" ", l.ToArray()); }

        [STAThread] static int Main(string[] a)
        {
            if (a.Length > 0) { List<Form> f = new List<Form>(); Rectangle[] at = { new Rectangle(1200, 60, 640, 700), new Rectangle(80, 500, 900, 480), new Rectangle(300, 120, 700, 500), new Rectangle(200, 200, 500, 400), new Rectangle(1400, 640, 420, 330) }; for (int i = 0; i < 5; i++) { Form w = new Form(); w.Text = names[i]; w.StartPosition = FormStartPosition.Manual; w.Bounds = at[i]; if (i == 2) w.WindowState = FormWindowState.Maximized; if (i == 3) w.WindowState = FormWindowState.Minimized; f.Add(w); w.Show(); } Application.Run(); return 0; }
            Size(1920, 1080); Thread.Sleep(2000); { IMonitorControl m = Program.MakeMonitors(); Stopwatch t = Stopwatch.StartNew(); for (int i = 0; i < 100; i++) m.List(); double full = t.Elapsed.TotalMilliseconds / 100; t.Restart(); for (int i = 0; i < 100; i++) DdcMonitors.Places(); Console.WriteLine("     asking about the monitors: " + full.ToString("0.000") + " ms in full, " + (t.Elapsed.TotalMilliseconds / 100).ToString("0.000") + " ms for just their places"); }
            Process c = Process.Start(Application.ExecutablePath, "windows"); int bad = 0;
            try
            {
                Config.Dir = Path.Combine(Path.GetTempPath(), "DeskFlipDesks"); Directory.CreateDirectory(Config.Dir); Config x = new Config(); x.Name = "Here"; x.Port = 47990; x.ReadOnly = true; Engine e = new Engine(x, Program.MakeMonitors()); e.RefreshLayout(); e.Windows = new WindowShare(e); e.Start(); Thread.Sleep(9000);
                for (int go = 0; go < 2; go++)
                {
                    string was = Where(), order = Order(); Console.WriteLine("     " + was + "\n     front to back: " + order); Size(1024, 768); Thread.Sleep(1500); int n = 0; if (go == 1) foreach (string s in names) { IntPtr h = FindWindow(null, s); Native.ShowWindowAsync(h, 4); Thread.Sleep(80); Native.SetWindowPos(h, IntPtr.Zero, 20 * ++n, 15 * n, 400, 300, 0x14); }
                    Thread.Sleep(8000); Console.WriteLine("     squeezed: " + Where()); Size(1920, 1080); Thread.Sleep(9000); string now = Where(), order2 = Order(); bool ok = now == was; if (!ok) bad++; Console.WriteLine((ok ? "ok   every window is back" : "FAIL " + now)); if (order2 != order) { bad++; Console.WriteLine("FAIL front to back: " + order2); } else Console.WriteLine("ok   and they overlap as they did");
                }
                // Moved by the person since: that's where it belongs now.
                IntPtr one = FindWindow(null, names[0]); Native.SetWindowPos(one, IntPtr.Zero, 700, 90, 640, 700, 0x14); Thread.Sleep(3000); Size(1024, 768); Thread.Sleep(2500); Native.SetWindowPos(one, IntPtr.Zero, 5, 5, 300, 300, 0x14); Thread.Sleep(2000); Size(1920, 1080); Thread.Sleep(8000); bool kept = Where().Contains("one 700,90 640x700"); if (!kept) bad++; Console.WriteLine((kept ? "ok   " : "FAIL ") + "a window you moved comes back to its newest place"); e.Windows.Stop();
            }
            finally { try { c.Kill(); } catch { } }
            Console.WriteLine(bad == 0 ? "Desks work" : "FAIL"); Environment.Exit(bad); return bad;
        }
    }
}
