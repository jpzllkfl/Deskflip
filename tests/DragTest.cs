// Drives the drag helper on a real desktop: picks files out of a drag, then drops files that arrive late.
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace DeskFlip
{
    static class DragTest
    {
        [DllImport("user32.dll")] static extern void mouse_event(uint f, int x, int y, uint d, UIntPtr e);
        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
        static readonly ManualResetEvent caught = new ManualResetEvent(false), up = new ManualResetEvent(false), done = new ManualResetEvent(false);
        static string got = "", dropped = ""; static volatile bool landed, started, ended;
        static BinaryWriter to; static Form form; static int bad;
        static void T(string n, bool ok) { Console.WriteLine((ok ? "ok   " : "FAIL ") + n); if (!ok) bad++; }
        static void Move(int x, int y) { SetCursorPos(x, y); mouse_event(1, 1, 0, 0, UIntPtr.Zero); mouse_event(1, -1, 0, 0, UIntPtr.Zero); Thread.Sleep(40); }
        static void Say(Hand h, int id, Action<BinaryWriter> more) { MemoryStream m = new MemoryStream(); BinaryWriter w = new BinaryWriter(m, Encoding.UTF8); w.Write((byte)h); w.Write(id); more(w); w.Flush(); to.Write(m.ToArray()); to.Flush(); }

        [STAThread]
        static int Main(string[] a)
        {
            string file = Path.Combine(Path.GetTempPath(), "deskflip drag.txt"); File.WriteAllText(file, "hello");
            string name = "DeskFlipTest-" + Guid.NewGuid().ToString("N");
            NamedPipeServerStream pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            Process p = Process.Start(new ProcessStartInfo(Path.GetFullPath(a[0]), "/hand " + name) { UseShellExecute = false });
            pipe.WaitForConnection(); to = new BinaryWriter(pipe, Encoding.UTF8);
            Thread hear = new Thread(delegate()
            {
                try
                {
                    BinaryReader r = new BinaryReader(pipe, Encoding.UTF8);
                    while (true)
                    {
                        Hand h = (Hand)r.ReadByte(); r.ReadInt32();
                        if (h == Hand.Caught) { int n = r.ReadInt32(); for (int i = 0; i < n; i++) got += r.ReadString(); caught.Set(); }
                        else if (h == Hand.Nothing) caught.Set(); else if (h == Hand.Up) up.Set(); else if (h == Hand.Done) { landed = r.ReadBoolean(); done.Set(); }
                    }
                }
                catch { }
            }); hear.IsBackground = true; hear.Start();

            form = new Form(); form.FormBorderStyle = FormBorderStyle.None; form.StartPosition = FormStartPosition.Manual; form.Bounds = new Rectangle(100, 100, 700, 300); form.TopMost = true;
            Panel src = new Panel(), dst = new Panel(); src.Bounds = new Rectangle(0, 0, 200, 300); src.BackColor = Color.Khaki; dst.Bounds = new Rectangle(500, 0, 200, 300); dst.BackColor = Color.PaleGreen; dst.AllowDrop = true; form.Controls.Add(src); form.Controls.Add(dst);
            src.MouseDown += delegate { started = true; src.DoDragDrop(new DataObject(DataFormats.FileDrop, new string[] { file }), DragDropEffects.Copy); ended = true; };
            dst.DragEnter += delegate(object s, DragEventArgs e) { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            dst.DragDrop += delegate(object s, DragEventArgs e) { string[] f = e.Data.GetData(DataFormats.FileDrop) as string[]; dropped = f == null ? "" : string.Join(";", f); };
            form.Shown += delegate { Thread t = new Thread(delegate() { try { Run(file); } catch (Exception e) { T("no errors: " + e, false); } form.BeginInvoke((Action)form.Close); }); t.IsBackground = true; t.Start(); };
            Application.Run(form); try { p.Kill(); } catch { }
            File.Delete(file); Console.WriteLine(bad == 0 ? "Dragging works" : bad + " failed"); return bad;
        }

        static void Run(string file)
        {
            Thread.Sleep(800);
            Move(200, 250); mouse_event(2, 0, 0, 0, UIntPtr.Zero); for (int i = 0; i < 100 && !started; i++) Thread.Sleep(30); Thread.Sleep(200); Move(230, 250); Move(380, 250); T("a drag started", started);
            Say(Hand.Catch, 1, delegate(BinaryWriter w) { w.Write(381); w.Write(250); });
            for (int i = 0; i < 12 && !caught.WaitOne(30); i++) Injector.Nudge();
            caught.WaitOne(1500); T("the helper took its files", got == file);
            Injector.Escape(); Thread.Sleep(30); Injector.ForceLeftUp(); for (int i = 0; i < 100 && !ended; i++) Thread.Sleep(30); T("the drag here ended", ended);

            Move(400, 250); Say(Hand.Throw, 2, delegate(BinaryWriter w) { w.Write(400); w.Write(250); w.Write(1); w.Write(file); });
            T("the helper is ready to drop", up.WaitOne(2000)); Move(440, 260); Thread.Sleep(60); mouse_event(2, 0, 0, 0, UIntPtr.Zero); Thread.Sleep(100); Injector.Nudge();
            Move(480, 260); Move(650, 250); Move(700, 250); Thread.Sleep(200); mouse_event(4, 0, 0, 0, UIntPtr.Zero); Thread.Sleep(600);
            T("the drop waits for the files", dropped == "" && !done.WaitOne(0));
            Say(Hand.Ready, 2, delegate(BinaryWriter w) { w.Write(true); });
            T("then lands", done.WaitOne(4000) && landed && dropped == file);
        }
    }
}
