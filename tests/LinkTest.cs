// Click a browser window on one PC, then a link on another: does it open in that window? Real Chrome and Edge, two DeskFlips on one machine.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace DeskFlip
{
    static class LinkTest
    {
        delegate bool Each(IntPtr h, IntPtr l); [DllImport("user32.dll")] static extern bool EnumWindows(Each f, IntPtr l); [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
        static int bad; static void Is(bool ok, string s) { Console.WriteLine((ok ? "ok   " : "FAIL ") + s); if (!ok) bad++; }
        static string Title(IntPtr h) { StringBuilder s = new StringBuilder(300); GetWindowText(h, s, 300); return s.ToString(); }
        static IntPtr Find(string t) { IntPtr f = IntPtr.Zero; EnumWindows(delegate(IntPtr h, IntPtr l) { if (IsWindowVisible(h) && Title(h).StartsWith(t)) { f = h; return false; } return true; }, IntPtr.Zero); return f; }
        static IntPtr Open(string exe, string args, string title) { ProcessStartInfo i = new ProcessStartInfo(exe, args); i.UseShellExecute = false; Process.Start(i); IntPtr h = IntPtr.Zero; for (int k = 0; k < 120 && h == IntPtr.Zero; k++) { Thread.Sleep(250); h = Find(title); } if (h == IntPtr.Zero) Console.WriteLine("     no window called " + title); return h; }
        static int served; static bool Came(IntPtr h, int n) { for (int i = 0; i < 40; i++) { if (Title(h).StartsWith("linked " + n)) return true; Thread.Sleep(150); } Console.WriteLine("     it shows " + Title(h) + ", served " + served); return false; }
        static Config Pc(string n, int port, int to) { Config c = new Config(); c.Name = n; c.Port = port; c.PairingCode = "TESTSTESTSTESTSTESTS"; c.IdentityKey = Identity.Create(2048); c.UseTailscale = false; c.Peers.Add("127.0.0.1:" + to); return c; }
        static void Know(Config a, Config b) { Friend f = new Friend(); f.Name = b.Name; a.Friends[Identity.Id(Identity.Public(b.IdentityKey))] = f; }
        static long took; static bool Click(Links l, IntPtr h, int x, int y) { WindowShare.Raise(h, false); Injector.MoveTo(x, y); Thread.Sleep(400); Links.Point_ p; p.X = x; p.Y = y; Stopwatch w = Stopwatch.StartNew(); bool a = l.Press(2, h, p, false); if (a) l.Press(4, h, p, false); took = w.ElapsedMilliseconds; Console.WriteLine("     " + (a ? "used up" : "left alone") + " in " + w.ElapsedMilliseconds + " ms"); return a; }

        static int Main(string[] a)
        {
            const string at = ":47899/"; HttpListener web = new HttpListener(); web.Prefixes.Add("http://+" + at); web.Start();
            Thread t = new Thread(delegate() { while (true) { HttpListenerContext c = web.GetContext(); string p = c.Request.Url.AbsolutePath, s = "<title>" + p.Substring(1) + "</title>";
                if (p == "/linked") s = "<title>linked " + Interlocked.Increment(ref served) + "</title>";
                if (p == "/source") s = "<title>source</title><body style='margin:0;font-size:40px'><a href='http://localhost" + at + "linked' target=_blank style='display:block;height:30vh;background:#cde'><b><span>Build on GitHub</span></b></a><a href='/same' target=_blank style='display:block;height:30vh;background:#dec'>Another chat</a><div onclick=\"document.title='source clicked'\" style='cursor:pointer;height:40vh;background:#edc'>A button</div>";
                byte[] b = Encoding.UTF8.GetBytes("<!doctype html>" + s); c.Response.ContentType = "text/html"; try { c.Response.OutputStream.Write(b, 0, b.Length); c.Response.Close(); } catch { } } }); t.IsBackground = true; t.Start();
            string own = " --no-first-run --no-default-browser-check", dir = Path.Combine(Path.GetTempPath(), "links" + Process.GetCurrentProcess().Id);
            IntPtr one = Open(a[0], "--new-window http://localhost" + at + "one" + own, "one"), two = Open(a[0], "--new-window http://localhost" + at + "two" + own, "two"), edge = Open(a[1], "--new-window http://localhost" + at + "edge" + own, "edge");
            IntPtr src = Open(a[0], "--app=http://127.0.0.1" + at + "source --user-data-dir=\"" + dir + "\"" + own, "source"); if (one == IntPtr.Zero || two == IntPtr.Zero || src == IntPtr.Zero) return 1;
            Native.SetWindowPos(src, new IntPtr(-1), 100, 60, 600, 600, 0x40); Thread.Sleep(1500);
            Config.Dir = Path.Combine(Path.GetTempPath(), "DeskFlipLinks"); Directory.CreateDirectory(Config.Dir); Config x = Pc("Work", 47850, 47851), y = Pc("Personal", 47851, 47850); Know(x, y); Know(y, x); Engine work = new Engine(x, Program.MakeMonitors()), own_ = new Engine(y, Program.MakeMonitors());
            work.Hands = new Hands(work); work.Links = new Links(work); own_.Links = new Links(own_); work.Start(); own_.Start(); for (int i = 0; i < 200 && (own_.Net.Find("Work") == null || work.Net.Find("Personal") == null || !work.Hands.Working); i++) Thread.Sleep(50); Is(own_.Net.Find("Work") != null && work.Hands.Working, "the two PCs meet"); Thread.Sleep(800);
            const int X = 380, Link_ = 180, Same_ = 350, Button_ = 540; Links l = own_.Links;
            Is(!Click(l, src, X, Link_), "without a browser clicked first, the link is left to the program"); 
            work.Links.Pressed(one); Thread.Sleep(300); Is(Click(l, src, X, Link_), "after clicking a Chrome window on Work, the link is taken"); Is(Came(one, 1), "and opens in that window"); Is(!Title(two).StartsWith("linked"), "not the other one"); served = 1;
            Is(Click(l, src, X, Link_) && Came(one, 2), "the next link goes there too");
            work.Links.Pressed(two); Thread.Sleep(300); Is(Click(l, src, X, Link_) && Came(two, 3), "clicking the other window sends the next one there");
            Is(!Click(l, src, X, Same_), "a link within the same site is left alone"); Is(!Click(l, src, X, Button_), "so is a button"); Is(took < 15, "without any wait"); Click(l, src, X, Same_); Is(took < 15, "nor for the chat"); { Injector.MoveTo(X, Link_); Thread.Sleep(300); Injector.MoveTo(X, Button_); Links.Point_ q; q.X = X; q.Y = Button_; Stopwatch w = Stopwatch.StartNew(); bool k = l.Press(2, src, q, false); Is(!k && w.ElapsedMilliseconds < 180, "a click right after moving there waits a moment at most: " + w.ElapsedMilliseconds + " ms"); }
            if (edge != IntPtr.Zero) { work.Links.Pressed(edge); Thread.Sleep(300); int next = served + 1; Is(Click(l, src, X, Link_) && Came(edge, next), "Edge works as well"); } else Console.WriteLine("     no Edge here");
            Process n = Process.Start("notepad.exe"); for (int i = 0; i < 40 && n.MainWindowHandle == IntPtr.Zero; i++) { Thread.Sleep(200); n.Refresh(); } IntPtr pad = n.MainWindowHandle; work.Links.Pressed(two); Thread.Sleep(200); work.Links.Pressed(pad); Thread.Sleep(300); Is(!Click(l, src, X, Link_), "after clicking something else, links are left alone again"); try { n.Kill(); } catch { }
            // The mouse is plugged in here: held back while it finds out, and given back if it's no link.
            work.Links.Pressed(one); Thread.Sleep(300); WindowShare.Raise(src, true); Injector.MoveTo(X, Link_); Injector.Nudge(); Thread.Sleep(500); int had = served; Is(WindowStream.CursorId() == 32649, "the hand shows over a link"); bool d = l.HookDown(X, Link_), u = l.HookUp(); Is(d && u && Came(one, had + 1), "a click by this PC's own mouse goes there too");
            Injector.MoveTo(X, Button_); Injector.Nudge(); Thread.Sleep(500); Stopwatch hw = Stopwatch.StartNew(); d = l.HookDown(X, Button_); Is(!d && hw.ElapsedMilliseconds < 15, "a click that isn't on a link isn't held back: " + hw.ElapsedMilliseconds + " ms"); if (!d) Injector.Button(2, 0); Thread.Sleep(60); u = l.HookUp(); if (!u) Injector.Button(4, 0); for (int i = 0; i < 20 && Title(src) != "source clicked"; i++) Thread.Sleep(150); Is(Title(src) == "source clicked", "and a button still gets its click");
            work.Hands.Stop(); Console.WriteLine(bad == 0 ? "Links work" : "FAIL"); return bad;
        }
    }
}
