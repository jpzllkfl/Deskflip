// Does DeskFlip know a web page's title bar when it sees one? Used by tests/webapp.ps1.
using System;
using System.Diagnostics;
using System.Drawing;

namespace DeskFlip
{
    static class WebTest
    {
        static int bad; static void T(string n, bool ok) { Console.WriteLine((ok ? "ok   " : "FAIL ") + n); if (!ok) bad++; }
        [STAThread]
        static int Main(string[] a)
        {
            Native.MakeDpiAware(); IntPtr h = new IntPtr(long.Parse(a[0])); Rectangle b = WindowShare.Bounds(h); Func<int, int, int> at = delegate(int x, int y) { return WindowShare.Code(h, new Point(b.X + x, b.Y + y)); };
            Stopwatch w = Stopwatch.StartNew(); T("its title bar drags: " + at(60, 24), at(60, 24) == 2); Console.WriteLine("     answered in " + w.ElapsedMilliseconds / 2 + " ms");
            T("the far end too", at(600, 24) == 2); T("a button in it doesn't", at(325, 20) == 1); T("the page doesn't", at(200, 300) == 1); T("its own X is known: " + at(b.Width - 20, 16), at(b.Width - 20, 16) == 20); T("beside it isn't the X", at(b.Width - 64, 16) != 20);
            foreach (string s in new string[] { "notepad.exe", Environment.GetEnvironmentVariable("ProgramFiles") + "\\Google\\Chrome\\Application\\chrome.exe" })
            {
                bool web = s.EndsWith("chrome.exe"); string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "x" + Process.GetCurrentProcess().Id); Process p = Process.Start(new ProcessStartInfo(s, web ? "--no-first-run --no-default-browser-check --user-data-dir=\"" + dir + "\" about:blank" : "") { UseShellExecute = false }); for (int i = 0; i < 80 && p.MainWindowHandle == IntPtr.Zero; i++) { System.Threading.Thread.Sleep(250); p.Refresh(); }
                IntPtr q = p.MainWindowHandle; Native.SetWindowPos(q, new IntPtr(-1), 200, 150, 800, 500, 0x40); System.Threading.Thread.Sleep(1500); Rectangle c = WindowShare.Bounds(q); int x = WindowShare.Code(q, new Point(c.Right - 18, c.Top + 14)); T((web ? "Chrome" : "Notepad") + "'s X is known: " + x, x == 20); try { p.Kill(); } catch { }
            } Console.WriteLine(bad == 0 ? "Web title bars work" : bad + " failed"); return bad;
        }
    }
}
