// Lock screens, sign-in and administrator prompts. Windows keeps ordinary programs out of these, administrators
// included. Only the system account gets in, so this needs a small service, which is off until someone turns it on:
//   service  - runs as the system account, starts the helper, and presses Ctrl+Alt+Del when asked
//   helper   - runs as the system account on the visible desktop; types, clicks and takes pictures there
//   the app  - uses the helper only while one of those screens is up
// The helper answers to one program: this same file, in Program Files, running as administrator.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DeskFlip
{
    static class Secure
    {
        public const string Name = "DeskFlipUnlock"; const string Pipe = "DeskFlipUnlock", SasEvent = "Global\\DeskFlipUnlockSas";
        const byte OpInput = 1, OpSas = 2, OpFrame = 3;

        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
        [DllImport("user32.dll", SetLastError = true)] static extern bool SetThreadDesktop(IntPtr d);
        [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr d);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetUserObjectInformation(IntPtr h, int i, StringBuilder s, int n, out int need);
        [DllImport("sas.dll")] static extern void SendSAS(bool asUser);
        [DllImport("kernel32.dll")] static extern uint WTSGetActiveConsoleSessionId();
        [DllImport("kernel32.dll")] static extern bool GetNamedPipeClientProcessId(IntPtr p, out uint pid);
        [DllImport("kernel32.dll")] static extern bool GetNamedPipeServerProcessId(IntPtr p, out uint pid);
        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr p, uint a, out IntPtr t);
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool DuplicateTokenEx(IntPtr t, uint a, IntPtr s, int level, int type, out IntPtr n);
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool SetTokenInformation(IntPtr t, int cls, ref uint v, int len);
        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool CreateProcessAsUserW(IntPtr t, string app, StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string dir, ref STARTUPINFO si, out PROCESS_INFORMATION pi);
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct STARTUPINFO { public int cb; public string r, desktop, title; public int x, y, xs, ys, xc, yc, fill, flags; public short show, cb2; public IntPtr r2, i, o, e; }
        [StructLayout(LayoutKind.Sequential)] struct PROCESS_INFORMATION { public IntPtr process, thread; public int pid, tid; }

        static string Exe { get { return Application.ExecutablePath; } }
        static string ImageOf(uint pid)
        {
            IntPtr h = Native.OpenProcess(0x1000, false, pid); if (h == IntPtr.Zero) return "";
            StringBuilder s = new StringBuilder(1024); uint n = 1024; bool ok = Native.QueryFullProcessImageName(h, 0, s, ref n); Native.CloseHandle(h); return ok ? s.ToString() : "";
        }
        static bool IsUs(uint pid) { return string.Equals(ImageOf(pid), Exe, StringComparison.OrdinalIgnoreCase); }

        // For Program.Main. Null if the arguments aren't for us.
        public static int? Run(string[] a)
        {
            if (a.Length == 0) return null;
            if (a[0] == "/service") { ServiceBase.Run(new Service()); return 0; }
            if (a[0] == "/door") { Native.MakeDpiAware(); try { return Door(); } catch (Exception e) { Log.Write("Door: " + e); return 1; } }
            if (a[0] == "/desk") { Native.MakeDpiAware(); try { Helper(); } catch { } return 0; }
            return null;
        }

        // ---- the service

        class Service : ServiceBase
        {
            volatile bool stop; Process helper, door; int session = -1;
            public Service() { ServiceName = Name; CanStop = true; CanShutdown = true; }
            protected override void OnStart(string[] a) { Thread t = new Thread(Loop); t.IsBackground = true; t.Start(); }
            protected override void OnStop() { stop = true; Kill(); }
            protected override void OnShutdown() { OnStop(); }
            void Kill() { try { if (helper != null && !helper.HasExited) helper.Kill(); } catch { } helper = null; Shut(); }
            void Shut() { try { if (door != null && !door.HasExited) door.Kill(); } catch { } door = null; }
            void Loop()
            {
                bool made; EventWaitHandleSecurity es = new EventWaitHandleSecurity();
                es.AddAccessRule(new EventWaitHandleAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), EventWaitHandleRights.FullControl, AccessControlType.Allow));
                using (EventWaitHandle sas = new EventWaitHandle(false, EventResetMode.AutoReset, SasEvent, out made, es))
                    while (!stop)
                    {
                        try
                        {
                            int now = unchecked((int)WTSGetActiveConsoleSessionId());
                            if (now != -1 && (now != session || helper == null || helper.HasExited)) { Kill(); helper = Launch(now, "/desk"); session = now; }
                            // Nobody signed in, as after a restart: answer the other PCs, so someone can.
                            bool empty = now != -1 && NobodyIn(now) && File.Exists(StoreFile);
                            if (empty && (door == null || door.HasExited)) door = Launch(now, "/door"); else if (!empty && door != null && door.HasExited) door = null;
                        }
                        catch (Exception e) { try { EventLog.WriteEntry(Name, e.Message, EventLogEntryType.Warning); } catch { } Thread.Sleep(5000); }
                        if (sas.WaitOne(1000) && !stop) try { SendSAS(false); } catch { }
                    }
            }
            static Process Launch(int s, string what)
            {
                IntPtr t, d; if (!OpenProcessToken(GetCurrentProcess(), 0xF01FF, out t)) throw new IOException("token");
                bool ok = DuplicateTokenEx(t, 0x2000000, IntPtr.Zero, 2, 1, out d); Native.CloseHandle(t); if (!ok) throw new IOException("token copy");
                try
                {
                    uint id = (uint)s; if (!SetTokenInformation(d, 12, ref id, 4)) throw new IOException("session, error " + Marshal.GetLastWin32Error());
                    STARTUPINFO si = new STARTUPINFO(); si.cb = Marshal.SizeOf(typeof(STARTUPINFO)); si.desktop = "winsta0\\default"; PROCESS_INFORMATION pi;
                    if (!CreateProcessAsUserW(d, Exe, new StringBuilder("\"" + Exe + "\" " + what), IntPtr.Zero, IntPtr.Zero, false, 0x08000000, IntPtr.Zero, Path.GetDirectoryName(Exe), ref si, out pi)) throw new IOException("helper, error " + Marshal.GetLastWin32Error());
                    Native.CloseHandle(pi.process); Native.CloseHandle(pi.thread); return Process.GetProcessById(pi.pid);
                }
                finally { Native.CloseHandle(d); }
            }
        }

        // ---- before anyone has signed in

        [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode)] static extern bool WTSQuerySessionInformationW(IntPtr server, int session, int what, out IntPtr buf, out int n);
        [DllImport("wtsapi32.dll")] static extern void WTSFreeMemory(IntPtr p);
        public static bool Empty(int s) { IntPtr b; int n; if (!WTSQuerySessionInformationW(IntPtr.Zero, s, 5, out b, out n)) return false; string u = Marshal.PtrToStringUni(b); WTSFreeMemory(b); return string.IsNullOrEmpty(u); }
#if UNLOCKTEST
        static bool NobodyIn(int s) { return true; }      // a build machine can't be signed out, so tests/UnlockTest.cs pretends
#else
        static bool NobodyIn(int s) { return Empty(s); }
#endif
        // The settings the service needs, readable only by the system and administrators.
        public static string StoreFile { get { return Path.Combine(Path.GetDirectoryName(Exe), "service.dat"); } }
        public static void Keep(Config c)
        {
            if (!Installed || !IsAdmin || !Protected) return;
            try
            {
                FileSecurity fs = new FileSecurity(); fs.SetAccessRuleProtection(true, false); foreach (WellKnownSidType w in new WellKnownSidType[] { WellKnownSidType.LocalSystemSid, WellKnownSidType.BuiltinAdministratorsSid }) fs.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(w, null), FileSystemRights.FullControl, AccessControlType.Allow));
                byte[] b = Encoding.UTF8.GetBytes(c.Write(System.Security.Cryptography.DataProtectionScope.LocalMachine)); string t = StoreFile + ".new"; if (File.Exists(t)) File.Delete(t);
                using (FileStream f = new FileStream(t, FileMode.CreateNew, FileSystemRights.Write, FileShare.None, 4096, FileOptions.None, fs)) f.Write(b, 0, b.Length);
                if (File.Exists(StoreFile)) File.Delete(StoreFile); File.Move(t, StoreFile);
            }
            catch (Exception e) { Log.Write("Settings for the service: " + e.Message); }
        }
        // A bare DeskFlip: it takes the keyboard and mouse, and shows the sign-in screen. Nothing else is served, and nobody new gets in.
        static int Door()
        {
            if (!WindowsIdentity.GetCurrent().IsSystem) return 1;
            Config.Dir = Path.Combine(Path.GetDirectoryName(Exe), "Service"); Directory.CreateDirectory(Config.Dir);
            Config c = Config.Load(StoreFile, System.Security.Cryptography.DataProtectionScope.LocalMachine); c.ReadOnly = true; c.KeyboardHere = false; c.ShareClipboard = c.ShareFiles = false; c.ShareWindows = c.ShareInput = true; c.TrustUntil = 0; if (c.Name == "" || c.PairingCode == "") return 1;
            Engine e = new Engine(c, Program.MakeMonitors()); e.Gate = Injector.LockOnly = true; e.Windows = new WindowShare(e); e.Portals = new PortalHost(e, delegate { });
            Changed += delegate { e.Set(PcState.CanUnlock, Ready); e.Set(PcState.Guarded, On); e.Set(PcState.Locked, On); }; Start(); e.Start(); Log.Write("Waiting for someone to sign in, as " + c.Name);
            int me = Process.GetCurrentProcess().SessionId;
            while (NobodyIn(me)) Thread.Sleep(250);
            // The app takes over in a few seconds. Say so, so nobody takes the monitor away meanwhile.
            Log.Write("Someone signed in"); e.Set(PcState.SigningIn, true); Thread.Sleep(250); e.Net.Stop(); return 0;
        }

        // ---- the helper

        class Job { public byte Op; public byte[] Input; public int X, Y, W, H; }
        static void Helper()
        {
            if (!WindowsIdentity.GetCurrent().IsSystem) return;
            PipeSecurity ps = new PipeSecurity();
            // Administrators here means running as administrator. The same person's ordinary programs are refused.
            foreach (WellKnownSidType w in new WellKnownSidType[] { WellKnownSidType.LocalSystemSid, WellKnownSidType.BuiltinAdministratorsSid })
                ps.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(w, null), PipeAccessRights.FullControl, AccessControlType.Allow));
            while (true)
            {
                try
                {
                    using (NamedPipeServerStream p = new NamedPipeServerStream(Pipe, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 1 << 16, 1 << 20, ps))
                    {
                        p.WaitForConnection(); uint pid;
                        if (!GetNamedPipeClientProcessId(p.SafePipeHandle.DangerousGetHandle(), out pid) || !IsUs(pid)) continue;
                        BlockingCollection<Job> jobs = new BlockingCollection<Job>(); Thread t = new Thread(delegate() { try { OnDesk(p, jobs); } catch { } try { p.Dispose(); } catch { } }); t.IsBackground = true; t.Start();
                        try
                        {
                            BinaryReader r = new BinaryReader(p);
                            while (true)
                            {
                                Job j = new Job(); j.Op = r.ReadByte();
                                if (j.Op == OpInput) { j.Input = r.ReadBytes(Marshal.SizeOf(typeof(Native.INPUT))); if (j.Input.Length != Marshal.SizeOf(typeof(Native.INPUT))) break; }
                                else if (j.Op == OpFrame) { j.X = r.ReadInt32(); j.Y = r.ReadInt32(); j.W = r.ReadInt32(); j.H = r.ReadInt32(); if (j.W < 1 || j.H < 1 || j.W > 8192 || j.H > 8192) break; }
                                else if (j.Op != OpSas) break;
                                jobs.Add(j);
                            }
                        }
                        catch { }
                        jobs.CompleteAdding(); t.Join(2000);
                    }
                }
                catch { Thread.Sleep(1000); }
            }
        }

        // One thread does everything that depends on which desktop is showing.
        static void OnDesk(Stream p, BlockingCollection<Job> jobs)
        {
            BinaryWriter w = new BinaryWriter(p); IntPtr cur = IntPtr.Zero; string at = null; IntPtr dc = IntPtr.Zero, bmp = IntPtr.Zero, bits = IntPtr.Zero; int bw = 0, bh = 0; byte[] buf = new byte[1 << 20];
            while (!jobs.IsCompleted)
            {
                Job j; bool have = jobs.TryTake(out j, 100);
                IntPtr d = OpenInputDesktop(0, false, 0x2000000);
                if (d != IntPtr.Zero)
                {
                    StringBuilder s = new StringBuilder(256); int n; string name = GetUserObjectInformation(d, 2, s, 512, out n) ? s.ToString() : "";
                    if (name != at && SetThreadDesktop(d))
                    {
                        if (cur != IntPtr.Zero) CloseDesktop(cur); cur = d; at = name;
                        w.Write((byte)1); w.Write(!name.Equals("Default", StringComparison.OrdinalIgnoreCase)); w.Flush();
                    }
                    else CloseDesktop(d);
                }
                if (!have) continue;
                bool guarded = at != null && !at.Equals("Default", StringComparison.OrdinalIgnoreCase);
                if (j.Op == OpSas) { try { using (EventWaitHandle e = EventWaitHandle.OpenExisting(SasEvent, EventWaitHandleRights.Modify)) e.Set(); } catch { } }
                // The end of a password must never land in whatever is on the desktop once it has worked.
                else if (j.Op == OpInput) { if (guarded) { GCHandle g = GCHandle.Alloc(j.Input, GCHandleType.Pinned); try { Native.SendInput(1, new Native.INPUT[] { (Native.INPUT)Marshal.PtrToStructure(g.AddrOfPinnedObject(), typeof(Native.INPUT)) }, Marshal.SizeOf(typeof(Native.INPUT))); } finally { g.Free(); } } }
                else if (j.Op == OpFrame)
                {
                    bool ok = false; IntPtr scr = guarded ? Native.GetDC(IntPtr.Zero) : IntPtr.Zero;
                    if (scr != IntPtr.Zero)
                    {
                        if (bw != j.W || bh != j.H)
                        {
                            if (dc != IntPtr.Zero) { Native.DeleteDC(dc); Native.DeleteObject(bmp); }
                            dc = Native.CreateCompatibleDC(scr); Native.BITMAPINFO bi = new Native.BITMAPINFO(); bi.biSize = 40; bi.biWidth = j.W; bi.biHeight = -j.H; bi.biPlanes = 1; bi.biBitCount = 32;
                            bmp = Native.CreateDIBSection(dc, ref bi, 0, out bits, IntPtr.Zero, 0); Native.SelectObject(dc, bmp); bw = j.W; bh = j.H;
                        }
                        ok = bits != IntPtr.Zero && Native.BitBlt(dc, 0, 0, bw, bh, scr, j.X, j.Y, 0x00CC0020 | 0x40000000); Native.ReleaseDC(IntPtr.Zero, scr); Native.GdiFlush();
                    }
                    int len = ok ? bw * bh * 4 : 0; w.Write((byte)2); w.Write(len);
                    for (int o = 0; o < len; o += buf.Length) { int n = Math.Min(buf.Length, len - o); Marshal.Copy(new IntPtr(bits.ToInt64() + o), buf, 0, n); w.Write(buf, 0, n); }
                    w.Flush();
                }
            }
        }

        // ---- the app's side

        static volatile Stream link; static readonly object writing = new object(), framing = new object();
        static byte[] frame = new byte[0]; static int frameLen; static readonly AutoResetEvent framed = new AutoResetEvent(false);
        static volatile bool on, stopping;
        public static event Action Changed;
        // A lock screen, sign-in screen or administrator prompt is up, and we can reach it.
        public static bool On { get { return on && link != null; } }
        public static bool Ready { get { return link != null; } }

        public static void Start() { Thread t = new Thread(Loop); t.IsBackground = true; t.Name = "unlock"; t.Start(); }
        public static void Stop() { stopping = true; Stream s = link; link = null; try { if (s != null) s.Dispose(); } catch { } }
        static void Tell() { Action c = Changed; if (c != null) c(); }

        static void Loop()
        {
            int fails = 0;
            while (!stopping)
            {
                if (!Installed || !IsAdmin) { Thread.Sleep(2000); fails = 0; continue; }
                try
                {
                    using (NamedPipeClientStream p = new NamedPipeClientStream(".", Pipe, PipeDirection.InOut, PipeOptions.Asynchronous))
                    {
                        p.Connect(1500); uint pid;
                        // A password may go down this pipe, so be sure who's holding the other end.
                        if (!GetNamedPipeServerProcessId(p.SafePipeHandle.DangerousGetHandle(), out pid) || !IsUs(pid)) throw new IOException("the helper is from another version");
                        BinaryReader r = new BinaryReader(p); link = p; fails = 0; Log.Write("Lock screen control is ready"); Tell();
                        while (!stopping)
                        {
                            byte k = r.ReadByte();
                            if (k == 1) { on = r.ReadBoolean(); Tell(); }
                            else
                            {
                                int len = r.ReadInt32(); if (len < 0 || len > 8192 * 8192 * 4) break; if (frame.Length < len) frame = new byte[len];
                                for (int o = 0; o < len;) { int n = p.Read(frame, o, len - o); if (n <= 0) throw new EndOfStreamException(); o += n; }
                                frameLen = len; framed.Set();
                            }
                        }
                    }
                }
                catch (Exception e) { if (!stopping && fails % 20 == 3) Log.Write("Lock screen control: " + e.Message); }
                bool was = link != null; link = null; on = false; if (was) Tell();
                if (stopping) return;
                // After an update the old helper is still running, and it's right to refuse it.
                if (++fails == 3 || fails % 40 == 0) try { Sc("stop " + Name); Thread.Sleep(1500); Sc("start " + Name); } catch { }
                Thread.Sleep(1500);
            }
        }

        static bool Write(Action<BinaryWriter> f)
        {
            Stream s = link; if (s == null) return false;
            try { MemoryStream m = new MemoryStream(); BinaryWriter w = new BinaryWriter(m); f(w); w.Flush(); byte[] b = m.ToArray(); lock (writing) { s.Write(b, 0, b.Length); s.Flush(); } return true; } catch { return false; }
        }
        public static bool Send(Native.INPUT i)
        {
            int n = Marshal.SizeOf(typeof(Native.INPUT)); byte[] b = new byte[n]; GCHandle g = GCHandle.Alloc(b, GCHandleType.Pinned); try { Marshal.StructureToPtr(i, g.AddrOfPinnedObject(), false); } finally { g.Free(); }
            return Write(delegate(BinaryWriter w) { w.Write(OpInput); w.Write(b); });
        }
#if SIM
        public static bool CtrlAltDel() { Log.Write("CTRL+ALT+DEL"); return true; }
#else
        public static bool CtrlAltDel() { return Write(delegate(BinaryWriter w) { w.Write(OpSas); }); }
#endif
        public static bool Frame(int x, int y, int cw, int ch, IntPtr to)
        {
            lock (framing)
            {
                framed.Reset(); if (!Write(delegate(BinaryWriter w) { w.Write(OpFrame); w.Write(x); w.Write(y); w.Write(cw); w.Write(ch); })) return false;
                if (!framed.WaitOne(1500) || frameLen != cw * ch * 4) return false;
                Marshal.Copy(frame, 0, to, frameLen); return true;
            }
        }

        // ---- turning it on and off

        // Null unless this is the installed copy with full rights.
        public static string SettingsDir()
        {
            if (!Protected || !IsAdmin) return null; string root = Path.Combine(Path.GetDirectoryName(Exe), "Settings"), d = Path.Combine(root, WindowsIdentity.GetCurrent().User.Value); if (Directory.Exists(d)) return d;
            DirectorySecurity s = new DirectorySecurity(); s.SetAccessRuleProtection(true, false); foreach (WellKnownSidType w in new WellKnownSidType[] { WellKnownSidType.LocalSystemSid, WellKnownSidType.BuiltinAdministratorsSid }) s.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(w, null), FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow)); Directory.CreateDirectory(root, s); Directory.CreateDirectory(d, s); return d;
        }
        static bool Protected { get { return Exe.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) + "\\", StringComparison.OrdinalIgnoreCase); } }
        const string PolicyKey = "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Policies\\System", Policy = "SoftwareSASGeneration", Own = "SOFTWARE\\DeskFlip";
        static bool IsAdmin { get { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); } }
        static int seen; static bool have;
        public static bool Installed
        {
            get
            {
                if (unchecked(Environment.TickCount - seen) > 1500 || seen == 0) { seen = Environment.TickCount | 1; try { using (RegistryKey k = Registry.LocalMachine.OpenSubKey("SYSTEM\\CurrentControlSet\\Services\\" + Name)) have = k != null; } catch { have = false; } }
                return have;
            }
        }
        static int Sc(string args) { ProcessStartInfo i = new ProcessStartInfo("sc.exe", args); i.UseShellExecute = false; i.CreateNoWindow = true; using (Process p = Process.Start(i)) { p.WaitForExit(15000); return p.HasExited ? p.ExitCode : -1; } }

        public static Config Current;
        // Returns what went wrong, or "".
        public static string Enable()
        {
            if (!IsAdmin) return "This needs an administrator account.";
            // A system service must never run a file that ordinary programs could replace.
            if (!Protected) return "Install DeskFlip with Install.cmd first.";
            int c = Sc("create " + Name + " binPath= \"\\\"" + Exe + "\\\" /service\" start= auto DisplayName= \"DeskFlip Unlock\""); if (c != 0 && c != 1073) return "Windows wouldn't add the service, error " + c + ".";
            Sc("description " + Name + " \"Lets your other DeskFlip PCs type on this PC's lock screen, sign-in screen and administrator prompts.\"");
            // Windows ignores Ctrl+Alt+Del from software unless this allows services to send it. A setting someone made on purpose is left alone.
            using (RegistryKey k = Registry.LocalMachine.CreateSubKey(PolicyKey)) if (k.GetValue(Policy) == null) { k.SetValue(Policy, 1, RegistryValueKind.DWord); using (RegistryKey o = Registry.LocalMachine.CreateSubKey(Own)) o.SetValue("SetSas", 1); }
            seen = 0; if (Config.Saved != null && Current != null) Keep(Current); c = Sc("start " + Name); Log.Write("Unlocking from other PCs is on"); return c == 0 || c == 1056 ? "" : "The service didn't start, error " + c + ".";
        }
        public static void Disable()
        {
            Sc("stop " + Name); Thread.Sleep(800); Sc("delete " + Name); seen = 0; try { File.Delete(StoreFile); string sd = Path.Combine(Path.GetDirectoryName(Exe), "Service"); if (Directory.Exists(sd)) Directory.Delete(sd, true); } catch { }
            try { using (RegistryKey o = Registry.LocalMachine.OpenSubKey(Own, true)) if (o != null && o.GetValue("SetSas") != null) { using (RegistryKey k = Registry.LocalMachine.OpenSubKey(PolicyKey, true)) if (k != null) k.DeleteValue(Policy, false); o.DeleteValue("SetSas", false); } } catch { }
            Log.Write("Unlocking from other PCs is off");
        }
    }
}
