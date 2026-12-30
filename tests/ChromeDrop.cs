// What does a web page get when a file is dropped on it that came from another PC? Real Chrome, a real drag by the helper.
//   ChromeDrop <DeskFlipHand.exe> <chrome.exe> [late]
// "late" drops first and lets the file arrive afterwards, to show why DeskFlip waits.
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace DeskFlip
{
    static class ChromeDrop
    {
        [DllImport("user32.dll")] static extern void mouse_event(uint f, int x, int y, uint d, UIntPtr e);
        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
        delegate bool Each(IntPtr h, IntPtr l); [DllImport("user32.dll")] static extern bool EnumWindows(Each f, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
        static BinaryWriter to; static readonly ManualResetEvent up = new ManualResetEvent(false), done = new ManualResetEvent(false); static bool landed;
        static void Say(Hand h, Action<BinaryWriter> more) { MemoryStream m = new MemoryStream(); BinaryWriter w = new BinaryWriter(m, Encoding.UTF8); w.Write((byte)h); w.Write(7); more(w); w.Flush(); to.Write(m.ToArray()); to.Flush(); }
        static void Move(int x, int y) { SetCursorPos(x, y); mouse_event(1, 1, 0, 0, UIntPtr.Zero); mouse_event(1, -1, 0, 0, UIntPtr.Zero); Thread.Sleep(60); }
        static IntPtr win; static string Title() { string t = ""; EnumWindows(delegate(IntPtr h, IntPtr l) { StringBuilder s = new StringBuilder(300); GetWindowText(h, s, 300); if (s.ToString().StartsWith("page ")) { t = s.ToString(); win = h; return false; } return true; }, IntPtr.Zero); return t; }

        static int Main(string[] a)
        {
            bool late = a.Length > 2; string dir = Path.Combine(Path.GetTempPath(), "deskflip-" + Guid.NewGuid().ToString("N")), page = Path.Combine(dir, "page.html"), file = Path.Combine(dir, "from work.txt"); Directory.CreateDirectory(dir);
            File.WriteAllText(page, "<title>page ready</title><body style='margin:0;height:100vh'><script>ondragover=e=>e.preventDefault();ondrop=async e=>{e.preventDefault();const f=e.dataTransfer.files;document.title='page dropped '+f.length;try{document.title='page got '+f[0].name+' = '+await f[0].text()}catch(x){document.title='page failed '+x.name}}</script>");
            string pipeName = "DeskFlipTest-" + Guid.NewGuid().ToString("N"); NamedPipeServerStream pipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            Process hand = Process.Start(new ProcessStartInfo(Path.GetFullPath(a[0]), "/hand " + pipeName) { UseShellExecute = false }); pipe.WaitForConnection(); to = new BinaryWriter(pipe, Encoding.UTF8);
            Thread hear = new Thread(delegate() { try { BinaryReader r = new BinaryReader(pipe, Encoding.UTF8); while (true) { Hand h = (Hand)r.ReadByte(); r.ReadInt32(); if (h == Hand.Up) up.Set(); else if (h == Hand.Done) { landed = r.ReadBoolean(); done.Set(); } } } catch { } }); hear.IsBackground = true; hear.Start();
            Process web = Process.Start(new ProcessStartInfo(a[1], "--app=\"file:///" + page.Replace('\\', '/') + "\" --user-data-dir=\"" + dir + "\\profile\" --no-first-run --no-default-browser-check --window-position=300,100 --window-size=600,500") { UseShellExecute = false });
            try
            {
                for (int i = 0; i < 120 && Title() == ""; i++) Thread.Sleep(250); Thread.Sleep(2500); if (Title() == "") { Console.WriteLine("FAIL Chrome didn't open"); return 1; }
                Native.SetWindowPos(win, new IntPtr(-1), 300, 100, 600, 500, 0x40); Thread.Sleep(500);
                if (late) File.WriteAllText(file, ""); else File.WriteAllText(file, "all of it"); Move(150, 300);
                Say(Hand.Throw, delegate(BinaryWriter w) { w.Write(150); w.Write(300); w.Write(1); w.Write(file); }); if (!late) Say(Hand.Ready, delegate(BinaryWriter w) { w.Write(true); });
                up.WaitOne(3000); Thread.Sleep(80); mouse_event(2, 0, 0, 0, UIntPtr.Zero); Thread.Sleep(150); Move(200, 310); Move(400, 340); Move(600, 360); Move(605, 362); Thread.Sleep(500); mouse_event(4, 0, 0, 0, UIntPtr.Zero); Thread.Sleep(1500);
                Console.WriteLine("     after letting go: " + Title()); if (late) { File.WriteAllText(file, "all of it"); Say(Hand.Ready, delegate(BinaryWriter w) { w.Write(true); }); } done.WaitOne(4000); Thread.Sleep(1000);
                string t = Title(); bool good = t.StartsWith("page got from work.txt = all of it"); Console.WriteLine((late ? "     dropped before it arrived: " : good ? "ok   " : "FAIL ") + t + ", landed " + landed); return late || good ? 0 : 1;
            }
            finally { try { hand.Kill(); } catch { } try { web.Kill(); } catch { } }
        }
    }
}
