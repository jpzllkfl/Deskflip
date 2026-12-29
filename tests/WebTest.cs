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
            T("the far end too", at(600, 24) == 2); T("a button in it doesn't", at(325, 20) == 1); T("the page doesn't", at(200, 300) == 1); Console.WriteLine(bad == 0 ? "Web title bars work" : bad + " failed"); return bad;
        }
    }
}
