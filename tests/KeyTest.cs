// On a real desktop: a program in the background brings a window forward, types into it, and reads Caps Lock.
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace DeskFlip
{
    static class KeyTest
    {
        static int bad; static void T(string n, bool ok) { Console.WriteLine((ok ? "ok   " : "FAIL ") + n); if (!ok) bad++; }
        static string Read(string f) { for (int i = 0; i < 50; i++) try { return File.ReadAllText(f); } catch { Thread.Sleep(20); } return ""; }
        static bool Until(Func<bool> f) { for (int i = 0; i < 150; i++) { if (f()) return true; Thread.Sleep(20); } return false; }

        [STAThread]
        static int Main(string[] a)
        {
            if (a.Length == 2) { Box(a[0], a[1]); return 0; }
            string d = Path.Combine(Path.GetTempPath(), "deskflip-keys"); Directory.CreateDirectory(d); string me = Application.ExecutablePath, f1 = d + "\\one", f2 = d + "\\two";
            foreach (string f in Directory.GetFiles(d)) File.Delete(f);
            Process one = Process.Start(me, "one \"" + f1 + "\""); Until(delegate { return File.Exists(f1 + ".h"); }); Thread.Sleep(500);
            Process two = Process.Start(me, "two \"" + f2 + "\""); Until(delegate { return File.Exists(f2 + ".h"); }); Thread.Sleep(800);
            try
            {
                IntPtr h1 = new IntPtr(long.Parse(Read(f1 + ".h"))), h2 = new IntPtr(long.Parse(Read(f2 + ".h")));
                for (int i = 0; i < 4; i++) { IntPtr h = i % 2 == 0 ? h1 : h2; WindowShare.Raise(h, true); T("window " + (i % 2 + 1) + " comes to the front", Until(delegate { return Native.GetForegroundWindow() == h; })); }
                WindowShare.Raise(h1, true); Until(delegate { return Native.GetForegroundWindow() == h1; });
                // Straight after another window comes forward, Windows can still be handing over the state of the locks.
                Thread.Sleep(300); Injector.MatchLocks(3); Thread.Sleep(150); Injector.MatchLocks(2); Thread.Sleep(150); T("locks read back", Injector.Locks() == 2);
                Tap(0x41, 0x1E); Injector.MatchLocks(3); Thread.Sleep(100); T("Caps Lock turns on", Injector.Locks() == 3); Tap(0x41, 0x1E); Injector.MatchLocks(2); Thread.Sleep(100); Tap(0x41, 0x1E);
                foreach (char c in "\u00E9\uD83D\uDE00") Injector.Char(c);
                bool all = Until(delegate { return Read(f1) == "aAa\u00E9\uD83D\uDE00"; }); T("text arrives, emoji too" + (all ? "" : ": " + Read(f1)), all); T("and nowhere else", Read(f2) == "");
                WindowShare.Raise(h1, true); Thread.Sleep(200); HudCheck(h1);
            }
            finally { foreach (Process p in new Process[] { one, two }) try { p.Kill(); } catch { } }
            Console.WriteLine(bad == 0 ? "Typing works" : bad + " failed"); return bad;
        }
        static void Tap(ushort vk, ushort sc) { Injector.Key(vk, sc, false, false); Injector.Key(vk, sc, false, true); Thread.Sleep(60); }

        // Labels and menus appear over a window without taking the keyboard from it.
        class Quiet : Form { public Quiet() { FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; } protected override bool ShowWithoutActivation { get { return true; } } protected override CreateParams CreateParams { get { CreateParams c = base.CreateParams; c.ExStyle |= 0x08000000 | 0x80 | 0x8; return c; } } }
        static void HudCheck(IntPtr h) { using (Quiet q = new Quiet()) { q.Show(); for (int i = 0; i < 20; i++) { Application.DoEvents(); Thread.Sleep(20); } T("a label leaves the keyboard alone", Native.GetForegroundWindow() == h); T("and stays on top", (Native.GetWindowLong(q.Handle, -20) & 8) != 0); } }

        static void Box(string name, string file)
        {
            Form f = new Form(); f.Text = name; f.StartPosition = FormStartPosition.Manual; f.Bounds = new Rectangle(name == "one" ? 80 : 500, 300, 380, 200); TextBox t = new TextBox(); t.Dock = DockStyle.Fill; t.Multiline = true; f.Controls.Add(t);
            File.WriteAllText(file, ""); t.TextChanged += delegate { for (int i = 0; i < 50; i++) try { File.WriteAllText(file, t.Text, new System.Text.UTF8Encoding(false, false)); break; } catch (IOException) { Thread.Sleep(5); } }; f.Shown += delegate { File.WriteAllText(file + ".h", f.Handle.ToInt64().ToString()); }; Application.Run(f);
        }
    }
}
