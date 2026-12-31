// Dragging files from one PC to another as if they were one.
//
// DeskFlip itself runs as administrator, and Windows won't let Explorer drop onto an administrator's window.
// So a small helper, running as the ordinary user, stands under the pointer for the moments that need it:
//   catch  - take hold of files the user is dragging out of some program here
//   throw  - start a real drag here with files that are on their way from another PC
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace DeskFlip
{
    enum Hand : byte { Catch = 1, Throw, Ready, Caught, Nothing, Up, Done, Browse }

    // In the main program: talks to the helper, and to the other PCs.
    class Hands
    {
        readonly Engine eng; NamedPipeServerStream pipe; BinaryWriter to; Process helper; int helperPid; volatile bool stop;
        readonly object gate = new object(); int next = 1;
        Action<string[]> waiting; int waitingId;
        public Hands(Engine e) { eng = e; }

        public void Start() { Thread t = new Thread(Loop); t.IsBackground = true; t.Name = "hands"; t.Start(); Thread w = new Thread(Watch); w.IsBackground = true; w.Name = "drags"; w.Start(); }
        public void Stop() { stop = true; try { pipe.Dispose(); } catch { } try { if (helper != null && !helper.HasExited) helper.Kill(); } catch { } }
        public bool Working { get { return to != null; } }

        void Loop()
        {
            int fails = 0;
            // Right after signing in there may be no desktop yet to borrow an identity from, so it keeps asking.
            while (!stop)
            {
                try
                {
                    string name = "DeskFlip-" + Guid.NewGuid().ToString("N");
                    PipeSecurity ps = new PipeSecurity(); ps.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User, PipeAccessRights.FullControl, AccessControlType.Allow));
#if SIM
                    pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
#else
                    pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 65536, 65536, ps);
#endif
                    helperPid = Launch(name); IAsyncResult a = pipe.BeginWaitForConnection(null, null);
                    if (!a.AsyncWaitHandle.WaitOne(15000)) throw new IOException("the helper didn't start");
                    pipe.EndWaitForConnection(a);
                    uint pid; if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle.DangerousGetHandle(), out pid) || pid != helperPid) throw new IOException("something else answered");
                    to = new BinaryWriter(pipe, Encoding.UTF8); BinaryReader r = new BinaryReader(pipe, Encoding.UTF8); fails = 0;
                    while (!stop) Heard(r);
                }
                catch (Exception e) { if (!stop) { if (fails < 3 || fails % 40 == 0) Log.Write("Drag helper: " + e.Message); fails++; } }
                to = null; try { pipe.Dispose(); } catch { }
                if (!stop) Thread.Sleep(Math.Min(10000, 1500 * Math.Max(1, fails)));
            }
        }

        void Say(Hand h, Action<BinaryWriter> more)
        {
            BinaryWriter w = to; if (w == null) return;
            lock (gate) try { MemoryStream m = new MemoryStream(); BinaryWriter b = new BinaryWriter(m, Encoding.UTF8); b.Write((byte)h); more(b); b.Flush(); w.Write(m.ToArray()); w.Flush(); } catch { }
        }
        // Starts your browser as you, not as administrator.
        public bool Browse(string exe, string u) { if (to == null) return false; Say(Hand.Browse, delegate(BinaryWriter w) { w.Write(0); w.Write(exe); w.Write(u); }); return true; }
        void Heard(BinaryReader r)
        {
            Hand h = (Hand)r.ReadByte(); int id = r.ReadInt32();
            if (h == Hand.Caught || h == Hand.Nothing)
            {
                string[] f = h == Hand.Caught ? new string[Math.Min(5000, r.ReadInt32())] : null; if (f != null) for (int i = 0; i < f.Length; i++) f[i] = r.ReadString();
                Action<string[]> w = null; lock (gate) if (id == waitingId) { w = waiting; waiting = null; }
                if (w != null) Later.Do(delegate { try { w(f); } catch (Exception e) { Log.Write("Drag: " + e.Message); } });
            }
            else if (h == Hand.Up) { ManualResetEvent u = up; if (u != null) u.Set(); }
            else if (h == Hand.Done)
            {
                bool landed = r.ReadBoolean(); Log.Write("Dropped files " + (landed ? "landed" : "were let go")); Load l = live; Peer f = liveFrom; live = null;
                if (!landed && l != null && f != null && !f.Closed) eng.Tell1(f, "That window didn't take it", What(l.Paths) + " can't be dropped at that spot.");
            }
        }

        // ---- catching

        public bool Catching { get { lock (gate) return waiting != null; } }
        // Finds out whether files are being dragged right now, and which. Calls back once, with null if not.
        void Catch(Action<string[]> then)
        {
            if (to == null || !eng.Cfg.ShareFiles) { then(null); return; }
            int id; lock (gate) { if (waiting != null) return; id = waitingId = next++; waiting = then; }
            Native.POINT c; Native.GetCursorPos(out c); Say(Hand.Catch, delegate(BinaryWriter w) { w.Write(id); w.Write(c.X); w.Write(c.Y); });
            Later.Do(delegate
            {
                // A drag only looks around when the pointer moves.
                for (int i = 0; i < 12 && Catching; i++) { Thread.Sleep(30); if (Catching) Injector.Nudge(); }
                Thread.Sleep(150); Action<string[]> w = null; lock (gate) if (id == waitingId) { w = waiting; waiting = null; }
                if (w != null) w(null);
            });
        }
        // Lets go of the drag here without dropping anything.
        static void Release(bool raw) { Injector.Escape(); Thread.Sleep(30); if (raw) Injector.ForceLeftUp(); else Injector.ReleaseAll(); }

        int triedEdge = -1, triedPortal = -1, triedOut = -1;
        volatile Load live; volatile Peer liveFrom;             // files from another PC, being held over a window here
        volatile string[] lent; volatile Portal lentTo; int lentPress;         // files from here, being held over another PC's window
        static string What(IList<string> f) { return f.Count == 1 ? Path.GetFileName(f[0].TrimEnd('\\')) : f.Count + " items"; }
        // A busy program can miss the first look, so one press gets a few.
        int looks, looksPress = -1, looked;
        void Missed(ref int tried) { int press = Injector.PressCount; if (looksPress != press) { looksPress = press; looks = 0; } looked = Environment.TickCount; if (++looks < 5) tried = -1; }

        // At the gap between two PCs' screens, with something held that isn't a window.
        public void AtEdge(string pc, Action cross)
        {
            int press = Injector.PressCount; if (press == triedEdge || press == looksPress && unchecked(Environment.TickCount - looked) < 300) return; triedEdge = press;
            Catch(delegate(string[] files)
            {
                if (files == null || files.Length == 0) { Missed(ref triedEdge); return; }
                bool raw = eng.Direct; Release(raw); cross(); Give(eng.Net.Find(pc), files, Msg.Carry, null);
            });
        }

        // Files dragged from here over a window that belongs to another PC, or over a PC in the dock.
        public Func<Point, string> DockPc; string overPc; int overSince;
        void Watch()
        {
            while (!stop)
            {
                Thread.Sleep(40);
                try
                {
                    if (to == null || !Held() || Injector.PressCount == triedPortal || Injector.PressCount == looksPress && unchecked(Environment.TickCount - looked) < 300) continue;
                    Native.POINT c; Native.GetCursorPos(out c);
                    string pc = DockPc == null ? null : DockPc(new Point(c.X, c.Y));
                    if (pc != null)
                    {
                        if (WindowShare.MovingWindow() != IntPtr.Zero) continue;
                        if (pc != overPc) { overPc = pc; overSince = Environment.TickCount; continue; }
                        if (unchecked(Environment.TickCount - overSince) < 250) continue;
                        triedPortal = Injector.PressCount; string to_ = pc;
                        Catch(delegate(string[] f)
                        {
                            Peer q = eng.Net.Find(to_); if (f == null || f.Length == 0) { Missed(ref triedPortal); return; } if (q == null) return; Release(eng.Direct); string what = f.Length == 1 ? Path.GetFileName(f[0]) : f.Length + " items";
                            // Nothing leaves until the button comes up over the tile; moving off it first calls it off.
                            if (eng.InputHook != null && eng.InputHook.LeftHeld)
                            {
                                eng.Hud("Let go to send to " + to_, what, false); Point at = Point.Empty;
                                while (eng.InputHook.LeftHeld && !stop) { Native.POINT n; Native.GetCursorPos(out n); at = new Point(n.X, n.Y); Thread.Sleep(15); }
                                if (DockPc(at) != to_) { eng.Hud("Not sent", what, false); return; }
                            }
                            Give(q, f, Msg.CarryDone, null); eng.Hud("Sending to " + to_, what, false);
                        });
                        continue;
                    }
                    overPc = null; Portal p = eng.Portals.Of(Native.GetAncestor(Native.WindowFromPoint(c), 2));
                    if (p == null || p.Pressed || WindowShare.MovingWindow() != IntPtr.Zero) continue;
                    triedPortal = Injector.PressCount;
                    Catch(delegate(string[] f)
                    {
                        if (f == null || f.Length == 0) { Missed(ref triedPortal); return; }
                        lent = f; lentTo = p; lentPress = Injector.PressCount; Injector.LeftLost = false; Release(eng.Direct); Point at = p.TakeOver(eng.InputHook != null || !eng.Direct); eng.Hud("Let go to drop it on " + p.From.Name, What(f), false); Give(p.From, f, Msg.CarryIn, delegate(BinaryWriter w) { w.Write(p.Id); w.Write(at.X); w.Write(at.Y); });
                        Hook k = eng.InputHook;
                        // With the mouse plugged into another PC, its button comes up as a message, for a press that's already over here.
                        if (k != null || !eng.Direct) Follow(p, k);
                    });
                }
                catch (Exception e) { Log.Write("Drags: " + e.Message); }
            }
        }
        bool Held() { return eng.InputHook != null ? eng.InputHook.LeftHeld && eng.RemoteTarget == null : Injector.LeftDown || eng.Direct && Native.LeftIsDown; }

        // Until they're let go, or leave the window. As far as Windows here knows the button is already up, so the window itself
        // hears nothing once the pointer is outside it.
        void Follow(Portal p, Hook k)
        {
            while (!stop && lentTo == p && !p.From.Closed && (k != null ? k.LeftHeld : !Injector.LeftLost))
            {
                Native.POINT c; Native.GetCursorPos(out c);
                if (!Rectangle.Inflate(p.Bounds, 3, 3).Contains(c.X, c.Y)) { LeftPortal(p); return; }
                Thread.Sleep(10);
            }
            lock (loads) { if (lentTo != p) return; lent = null; lentTo = null; }
            Thread.Sleep(40); p.Released();
        }

        // Something dragged out of another PC's window: ask that PC whether it was files.
        public void LeftPortal(Portal p)
        {
            int press = p.PressId; string[] f;
            // Files of ours that were only passing over it: that PC lets go, and the drag goes on here with the same files.
            lock (loads) { f = lentTo == p && lentPress == Injector.PressCount ? lent : null; lent = null; lentTo = null; }
            if (f == null && press == triedOut) return;
            triedOut = press; Packet k = new Packet(Msg.CarryOut); k.W.Write(p.Id); p.From.Send(k); if (f == null) return;
            Load l = new Load(); l.Paths.AddRange(f); l.From = eng.Cfg.Name; l.Id = Interlocked.Increment(ref next);
            Later.Do(delegate { try { Throw(l, null, p.From); Say(Hand.Ready, delegate(BinaryWriter w) { w.Write(l.Id); w.Write(true); }); triedPortal = triedOut = -1; } catch (Exception e) { Log.Write("Carry on: " + e.Message); } });
        }

        // ---- handing over

        public void Give(Peer q, string[] files, Msg how, Action<BinaryWriter> more)
        {
            if (q == null) return;
            string token = DateTime.Now.ToString("HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            Packet k = new Packet(how); k.W.Write(token); k.W.Write(files.Length);
            foreach (string f in files) { k.W.Write(Path.GetFileName(f.TrimEnd('\\'))); k.W.Write(Directory.Exists(f)); }
            if (more != null) more(k.W); q.Send(k); eng.Clip.SendFiles(q, files, token);
        }

        class Load { public string Dir; public List<string> Paths = new List<string>(); public int Id; public bool Inbox; public volatile bool Done; public string From; }
        readonly Dictionary<string, Load> loads = new Dictionary<string, Load>();

        public void OnMessage(Peer p, Msg t, BinaryReader r)
        {
            if (!eng.Cfg.ShareFiles) return;
            if (t == Msg.CarryOut)
            {
                long id = r.ReadInt64(); if (!eng.Windows.Serves(p)) return;
                // It's theirs, and it has only left the window again. They carry on with it.
                if (live != null && liveFrom == p) { live = null; Release(false); return; }
                Catch(delegate(string[] f) { if (f == null || f.Length == 0) return; Release(false); Give(p, f, Msg.Carry, null); });
                return;
            }
            Load l = new Load(); string token = r.ReadString(); int n = Math.Min(5000, r.ReadInt32());
            if (ClipShare.SafeRelative(token) == null || token.IndexOf('\\') >= 0) return;
            l.Dir = Path.Combine(ClipShare.Incoming, token); l.From = p.Name; l.Inbox = t == Msg.CarryDone; Directory.CreateDirectory(l.Dir);
            for (int i = 0; i < n; i++)
            {
                string name = ClipShare.SafeRelative(r.ReadString()); bool dir = r.ReadBoolean(); if (name == null || name.IndexOf('\\') >= 0) continue;
                string full = Path.Combine(l.Dir, name); l.Paths.Add(full); if (dir) Directory.CreateDirectory(full); else File.Create(full).Dispose();
            }
            if (l.Paths.Count == 0) return;
            lock (loads) loads[token] = l;
            if (l.Inbox) return;
            l.Id = Interlocked.Increment(ref next); Point? at = null;
            if (t == Msg.CarryIn) { long id = r.ReadInt64(); at = eng.Windows.SpotFor(p, id, r.ReadInt32(), r.ReadInt32()); if (at == null) return; }
            Later.Do(delegate { try { Throw(l, at, p); } catch (Exception e) { Log.Write("Carry: " + e.Message); } });
        }

        ManualResetEvent up;
        void Throw(Load l, Point? at, Peer from)
        {
            if (at != null) { live = l; liveFrom = from; Injector.LeftLost = false; Injector.MoveTo(at.Value.X, at.Value.Y); }
            else
            {
                for (int i = 0; i < 150 && eng.IsNear(from) && !Theme.Same(eng.Focus, eng.Cfg.Name); i++) Thread.Sleep(10);
                Portal o = eng.Portals.HoldingFrom(from); if (o != null) { o.LetGo(); Injector.ForceLeftUp(); }
                Thread.Sleep(15);
            }
            if (at == null && !eng.StillHeld() && l.Done) { Unpack(l); return; }
            if (at == null && !eng.StillHeld()) { eng.Hud("Files from " + l.From, "They're ready to paste when they've arrived.", false); l.Id = 0; return; }
            up = new ManualResetEvent(false); Native.POINT c; Native.GetCursorPos(out c);
            Say(Hand.Throw, delegate(BinaryWriter w) { w.Write(l.Id); w.Write(c.X); w.Write(c.Y); w.Write(l.Paths.Count); foreach (string s in l.Paths) w.Write(s); });
            if (l.Done) Say(Hand.Ready, delegate(BinaryWriter w) { w.Write(l.Id); w.Write(true); });      // arrived before the helper knew of it
            if (!up.WaitOne(1500)) { Log.Write("Carry: the helper didn't answer"); return; }
            for (int i = 0; i < 30; i++) { Native.GetCursorPos(out c); uint pid; Native.GetWindowThreadProcessId(Native.WindowFromPoint(c), out pid); if (pid == helperPid) break; if (i == 29) { Log.Write("Carry: something is in the way"); return; } Thread.Sleep(15); }
            if (at != null) { Injector.Button(2, 0); if (Injector.LeftLost) { Thread.Sleep(120); Injector.Nudge(); Injector.Button(4, 0); } } else eng.PressForGrab();
            Thread.Sleep(60); Injector.Nudge();
        }

        public void Expect(string token) { for (int i = 0; i < 150 && !stop; i++) { lock (loads) if (loads.ContainsKey(token)) return; Thread.Sleep(20); } }

        // Everything has arrived: the drop, if it's waiting, can finish.
        public bool Arrived(string token, bool ok)
        {
            Load l; lock (loads) { if (!loads.TryGetValue(token, out l)) return false; loads.Remove(token); }
            if (l.Inbox) { if (ok) Unpack(l); return true; }
            if (l.Id == 0) return !ok;      // let go too early to be a drop; leave them on the clipboard instead
            l.Done = ok; Say(Hand.Ready, delegate(BinaryWriter w) { w.Write(l.Id); w.Write(ok); }); return true;
        }

        [DllImport("shell32.dll")] static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);
        public static string Downloads()
        {
            string home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"); Guid g = new Guid("374DE290-123F-4565-9164-39C4925E467B"); IntPtr p;
            try { if (SHGetKnownFolderPath(ref g, 0, IntPtr.Zero, out p) == 0) { home = Marshal.PtrToStringUni(p); Marshal.FreeCoTaskMem(p); } } catch { } return home;
        }
        void Unpack(Load l)
        {
            string home = Path.Combine(Downloads(), "From " + l.From); Directory.CreateDirectory(home);
            foreach (string f in l.Paths)
            {
                string name = Path.GetFileNameWithoutExtension(f), ext = Path.GetExtension(f), d = Path.Combine(home, Path.GetFileName(f));
                for (int i = 2; File.Exists(d) || Directory.Exists(d); i++) d = Path.Combine(home, name + " (" + i + ")" + ext);
                if (Directory.Exists(f)) Directory.Move(f, d); else File.Move(f, d);
            }
            eng.Hud("Files from " + l.From, l.Paths.Count + (l.Paths.Count == 1 ? " item" : " items") + " in Downloads, From " + l.From, false);
        }

        // ---- starting the helper as the ordinary user, borrowing the desktop's own identity

        [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetNamedPipeClientProcessId(IntPtr pipe, out uint pid);
        [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr p, uint access, out IntPtr token);
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool DuplicateTokenEx(IntPtr t, uint access, IntPtr attr, int level, int type, out IntPtr copy);
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct STARTUPINFO { public int cb; public string r, desktop, title; public int x, y, xs, ys, xc, yc, fill, flags; public short show, cb2; public IntPtr r2, i, o, e; }
        [StructLayout(LayoutKind.Sequential)] struct PROCESS_INFORMATION { public IntPtr process, thread; public int pid, tid; }
        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool CreateProcessWithTokenW(IntPtr token, uint logon, string app, StringBuilder cmd, uint flags, IntPtr env, string dir, ref STARTUPINFO si, out PROCESS_INFORMATION pi);

        static string HelperExe { get { string h = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "DeskFlipHand.exe"); return File.Exists(h) ? h : Application.ExecutablePath; } }
        int Launch(string name)
        {
            string exe = HelperExe; bool admin = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
#if SIM
            admin = false;
#endif
            if (admin)
            {
                uint pid; Native.GetWindowThreadProcessId(GetShellWindow(), out pid); IntPtr p = Native.OpenProcess(0x400, false, pid), t, d;
                if (p == IntPtr.Zero || !OpenProcessToken(p, 0x2 | 0x8 | 0x1, out t)) throw new IOException("no desktop to borrow from yet");
                bool ok = DuplicateTokenEx(t, 0x1 | 0x2 | 0x8 | 0x80 | 0x100, IntPtr.Zero, 2, 1, out d); Native.CloseHandle(t); Native.CloseHandle(p); if (!ok) throw new IOException("couldn't copy the desktop's identity");
                STARTUPINFO si = new STARTUPINFO(); si.cb = Marshal.SizeOf(typeof(STARTUPINFO)); PROCESS_INFORMATION pi;
                ok = CreateProcessWithTokenW(d, 0, exe, new StringBuilder("\"" + exe + "\" /hand " + name), 0, IntPtr.Zero, Path.GetDirectoryName(exe), ref si, out pi); int err = Marshal.GetLastWin32Error(); Native.CloseHandle(d);
                if (!ok) throw new IOException("error " + err + " starting it");
                Native.CloseHandle(pi.process); Native.CloseHandle(pi.thread); try { helper = Process.GetProcessById(pi.pid); } catch { } return pi.pid;
            }
            ProcessStartInfo i = new ProcessStartInfo(exe, "/hand " + name); i.UseShellExecute = false; helper = Process.Start(i); return helper.Id;
        }
    }

    // The helper itself.
    class HandForm : Form
    {
        readonly BinaryWriter to; readonly object gate = new object();
        int id, since; bool catching; string[] load; readonly ManualResetEvent ready = new ManualResetEvent(false); volatile bool good;
        readonly System.Windows.Forms.Timer giveUp = new System.Windows.Forms.Timer();

        public static int Main_(string name)
        {
            NamedPipeClientStream p = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous); p.Connect(8000);
            HandForm f = new HandForm(p); IntPtr h = f.Handle; Application.Run(); GC.KeepAlive(f); return 0;
        }
        HandForm(Stream p)
        {
            to = new BinaryWriter(p, Encoding.UTF8); FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; Size = new Size(120, 120); Opacity = 0.01; BackColor = Color.White; AllowDrop = true; AutoScaleMode = AutoScaleMode.None; MinimumSize = new Size(1, 1);
            // Stays under the pointer, which doesn't wait, and never outstays its use.
            giveUp.Interval = 12; giveUp.Tick += delegate
            {
                bool late = unchecked(Environment.TickCount - since) > (catching ? 450 : 1500);
                if (!catching && load == null) giveUp.Stop();
                else if (late) { giveUp.Stop(); load = null; Hide(); if (catching) { catching = false; Say(Hand.Nothing, null); } }
                else { Native.POINT c; Native.GetCursorPos(out c); if (Math.Abs(c.X - Left - 60) > 15 || Math.Abs(c.Y - Top - 60) > 15) Location = new Point(c.X - 60, c.Y - 60); }
            };
            Thread t = new Thread(delegate() { try { BinaryReader r = new BinaryReader(p, Encoding.UTF8); while (true) Hear(r); } catch { } Environment.Exit(0); }); t.IsBackground = true; t.Start();
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams { get { CreateParams c = base.CreateParams; c.ExStyle |= 0x08000000 | 0x80 | 0x8; return c; } }
        void Say(Hand h, Action<BinaryWriter> more) { lock (gate) { MemoryStream m = new MemoryStream(); BinaryWriter w = new BinaryWriter(m, Encoding.UTF8); w.Write((byte)h); w.Write(id); if (more != null) more(w); w.Flush(); to.Write(m.ToArray()); to.Flush(); } }

        void Hear(BinaryReader r)
        {
            Hand h = (Hand)r.ReadByte(); int n = r.ReadInt32();
            if (h == Hand.Ready) { bool ok = r.ReadBoolean(); if (n == id) { good = ok; ready.Set(); } return; }
            if (h == Hand.Browse) { string exe = r.ReadString(), u = r.ReadString(); try { ProcessStartInfo s = new ProcessStartInfo(exe, "\"" + u + "\""); s.UseShellExecute = false; Process.Start(s); } catch (Exception) { } return; }
            int x = r.ReadInt32(), y = r.ReadInt32(); string[] f = null;
            if (h == Hand.Throw) { f = new string[r.ReadInt32()]; for (int i = 0; i < f.Length; i++) f[i] = r.ReadString(); ready.Reset(); good = false; id = n; }
            BeginInvoke((Action)delegate
            {
                id = n; load = f; catching = h == Hand.Catch; Bounds = new Rectangle(x - 60, y - 60, 120, 120); Show(); Native.SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x13);
                since = Environment.TickCount; giveUp.Stop(); giveUp.Start(); if (!catching) Say(Hand.Up, null);
            });
        }

        protected override void OnDragEnter(DragEventArgs e)
        {
            e.Effect = DragDropEffects.None; if (!catching) return;
            string[] f = e.Data.GetDataPresent(DataFormats.FileDrop) ? e.Data.GetData(DataFormats.FileDrop) as string[] : null;
            catching = false; giveUp.Stop(); Hide();
            if (f == null || f.Length == 0) Say(Hand.Nothing, null); else Say(Hand.Caught, delegate(BinaryWriter w) { w.Write(f.Length); foreach (string s in f) w.Write(s); });
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e); if (load == null || e.Button != MouseButtons.Left) return;
            string[] f = load; load = null; Capture = false; Location = new Point(-32000, -32000); Native.SetForegroundWindow(Handle); DragDropEffects got = DragDropEffects.None;
            try { got = DoDragDrop(new Coming(f, delegate { ready.WaitOne(30 * 60000); return good; }), DragDropEffects.Copy); } catch { }
            if (load == null && !catching) Hide(); Say(Hand.Done, delegate(BinaryWriter w) { w.Write(got != DragDropEffects.None); });
        }

        // Goes by the button itself: a window that isn't in front may never be told it came up.
        protected override void OnQueryContinueDrag(QueryContinueDragEventArgs e)
        {
            base.OnQueryContinueDrag(e); if (e.Action == DragAction.Continue && !e.EscapePressed && !Native.LeftIsDown) e.Action = DragAction.Drop;
        }

        // Files that may still be travelling. Programs can look at the names straight away; the drop itself waits for the contents.
        class Coming : DataObject
        {
            readonly string[] files; readonly Func<bool> wait;
            public Coming(string[] f, Func<bool> w) { files = f; wait = w; StringCollection c = new StringCollection(); c.AddRange(f); SetFileDropList(c); }
            public override object GetData(string format, bool auto)
            {
                if (format == DataFormats.FileDrop && !Native.LeftIsDown && !wait()) return new string[0];
                return base.GetData(format, auto);
            }
        }
    }
}
