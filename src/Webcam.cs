// This PC's webcam, as a camera on another PC. There, Windows 11 loads a small part of DeskFlip (cam/Cam.cpp) as a camera that any
// program can pick. It takes no driver. The webcam here is off until a program over there opens that camera, and goes off again after.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;

namespace DeskFlip
{
    // Pictures from a camera plugged in here.
    unsafe class Lens
    {
        [ComImport, Guid("2CD2D921-C447-44A7-A13C-4ADABFC247E3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAttr { void a0(); void a1(); void a2(); void a3(); void a4(); void a5(); void a6(); void a7(); void a8(); void a9(); [PreserveSig] int GetAllocatedString(ref Guid k, out IntPtr s, out int n); void b1(); void b2(); void b3(); void b4(); void b5(); void b6(); void b7(); [PreserveSig] int SetUINT32(ref Guid k, int v); void b9(); void c0(); [PreserveSig] int SetGUID(ref Guid k, ref Guid v); }
        [ComImport, Guid("7FEE9E9A-4A89-47A6-899C-B6A53A70FB67"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IActivate { void a0(); void a1(); void a2(); void a3(); void a4(); void a5(); void a6(); void a7(); void a8(); void a9(); void b0(); void b1(); void b2(); void b3(); void b4(); void b5(); void b6(); void b7(); void b8(); void b9(); void c0(); void c1(); void c2(); void c3(); void c4(); void c5(); void c6(); void c7(); void c8(); void c9(); [PreserveSig] int ActivateObject(ref Guid iid, out IntPtr o); [PreserveSig] int ShutdownObject(); }
        [ComImport, Guid("70AE66F2-C809-4E4F-8915-BDCB406B7993"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IReader { void a0(); void a1(); [PreserveSig] int GetNativeMediaType(int s, int i, out MF.IType t); [PreserveSig] int GetCurrentMediaType(int s, out MF.IType t); [PreserveSig] int SetCurrentMediaType(int s, IntPtr r, MF.IType t); void a5(); [PreserveSig] int ReadSample(int s, int f, out int actual, out int flags, out long at, out MF.ISample x); }
        [DllImport("mfplat.dll")] static extern int MFCreateAttributes(out IAttr a, int n); [DllImport("mf.dll")] static extern int MFEnumDeviceSources(IAttr a, out IntPtr list, out int n); [DllImport("mfreadwrite.dll")] static extern int MFCreateSourceReaderFromMediaSource(IntPtr s, IAttr a, out IReader r);
        static Guid kind = new Guid("C60AC5FE-252A-478F-A0EF-BC8FA5F7CAD3"), camera = new Guid("8AC3587A-4AE7-42D8-99E0-0A6013EEF90F"), called = new Guid("60D0E559-52F8-4FA2-BBCE-ACDB34A8EC01"), better = new Guid("0F81DA2C-B537-4672-A8B2-A681B17307A3"), source = new Guid("279A808D-AEC7-40C8-9C6B-A6B492C78A66"), rgb = new Guid("00000016-0000-0010-8000-00AA00389B71"), stride = new Guid("644B4E48-1E02-4516-B0EB-C01CA9D49AC6");
        const int Video = unchecked((int)0xFFFFFFFC); IActivate act; IntPtr src; IReader reader; public string Name = ""; public int W, H; public static string Seen = "";

        // skip: a name to pass over, which is DeskFlip's own camera. only: the one name wanted, for the tests.
        public Lens(string skip, string only) : this(skip, only, "") { }
        // prefer: the one picked in DeskFlip, if it's plugged in. Or else the first.
        public static List<string> Names()
        {
            List<string> l = new List<string>(); MF.Start(); IAttr a; if (MFCreateAttributes(out a, 1) < 0) return l; a.SetGUID(ref kind, ref camera); IntPtr list; int n; if (MFEnumDeviceSources(a, out list, out n) < 0) return l;
            for (int i = 0; i < n; i++) { IntPtr p = Marshal.ReadIntPtr(list, i * IntPtr.Size); IActivate x = (IActivate)Marshal.GetObjectForIUnknown(p); Marshal.Release(p); IntPtr s; int len; if (((IAttr)x).GetAllocatedString(ref called, out s, out len) >= 0) { l.Add(Again(l, Marshal.PtrToStringUni(s))); Marshal.FreeCoTaskMem(s); } Marshal.ReleaseComObject(x); }
            if (list != IntPtr.Zero) Marshal.FreeCoTaskMem(list); l.RemoveAll(delegate(string s) { return s.StartsWith(Stage.Name); }); return l;
        }
        static string Again(List<string> l, string s) { string t = s; for (int j = 2; l.Contains(t); j++) t = s + " (" + j + ")"; return t; }
        public Lens(string skip, string only, string prefer)
        {
            List<string> met = new List<string>(); bool exact = false;
            MF.Start(); IAttr a; MF.Ok(MFCreateAttributes(out a, 2), "cameras"); a.SetGUID(ref kind, ref camera); IntPtr list; int n; MF.Ok(MFEnumDeviceSources(a, out list, out n), "cameras"); if (n == 0) Seen = "";
            for (int i = 0; i < n; i++)
            {
                IntPtr p = Marshal.ReadIntPtr(list, i * IntPtr.Size); IActivate x = (IActivate)Marshal.GetObjectForIUnknown(p); Marshal.Release(p); IntPtr s; int len; string name = ""; if (((IAttr)x).GetAllocatedString(ref called, out s, out len) >= 0) { name = Marshal.PtrToStringUni(s); Marshal.FreeCoTaskMem(s); } Seen = i == 0 ? name : Seen + ", " + name;
                string mine = Again(met, name); met.Add(mine); bool hit = !exact && prefer != "" && mine == prefer;
                if ((act == null || hit) && (skip == null || !name.StartsWith(skip)) && (only == null || name.StartsWith(only))) { if (act != null) Marshal.ReleaseComObject(act); act = x; Name = mine; exact = hit; } else Marshal.ReleaseComObject(x);
            }
            Marshal.FreeCoTaskMem(list); if (act == null) throw new IOException("no camera");
            try
            {
                MF.Ok(act.ActivateObject(ref source, out src), "opening the camera"); IAttr o; MF.Ok(MFCreateAttributes(out o, 1), "camera"); o.SetUINT32(ref better, 1); MF.Ok(MFCreateSourceReaderFromMediaSource(src, o, out reader), "camera"); MF.IType best = null; double score = double.MaxValue; int bw = 0, bh = 0;
                // 1280 by 720 if there is one, or the nearest, at 24 pictures a second or more.
                for (int i = 0; i < 300; i++) { MF.IType t; if (reader.GetNativeMediaType(Video, i, out t) < 0) break; long z, f; if (t.GetUINT64(ref MF.Size, out z) < 0) continue; int w = (int)(z >> 32), h = (int)z; double fps = t.GetUINT64(ref MF.Rate, out f) >= 0 && (int)f > 0 ? (double)(f >> 32) / (int)f : 30, k = Math.Abs(w - 1280) + Math.Abs(h - 720) + (fps < 24 ? 5000 : 0); if (k < score) { score = k; best = t; bw = w; bh = h; } }
                if (best == null) throw new IOException("the camera offers nothing I know"); MF.Ok(reader.SetCurrentMediaType(Video, IntPtr.Zero, best), "camera size"); double by = Math.Min(1, Math.Min(1280.0 / bw, 720.0 / bh)); W = (int)(bw * by) & ~1; H = (int)(bh * by) & ~1;
                MF.IType want = MF.Format(rgb, W, H, 0); want.SetUINT32(ref stride, W * 4); MF.Ok(reader.SetCurrentMediaType(Video, IntPtr.Zero, want), "camera format"); MF.IType got; int st; if (reader.GetCurrentMediaType(Video, out got) >= 0 && got.GetUINT32(ref stride, out st) >= 0) flipped = st < 0;
            }
            catch { End(); throw; }
        }
        bool flipped;
        // The next picture, as many bytes as W * H * 4. False when it had none this time.
        public bool Next(uint* to)
        {
            int a, f; long at; MF.ISample s; MF.Ok(reader.ReadSample(Video, 0, out a, out f, out at, out s), "camera picture"); if ((f & 2) != 0) throw new IOException("the camera was unplugged"); if (s == null) return false;
            try { MF.IBuffer b; MF.Ok(s.ConvertToContiguousBuffer(out b), "camera picture"); IntPtr p; int m, c; MF.Ok(b.Lock(out p, out m, out c), "camera picture"); int row = W * 4; if (c >= row * H) for (int y = 0; y < H; y++) { uint* d = to + (long)y * W, g = (uint*)((byte*)p + (long)(flipped ? H - 1 - y : y) * row); for (int x = 0; x < W; x++) d[x] = g[x]; } b.Unlock(); Marshal.ReleaseComObject(b); return c >= row * H; } finally { Marshal.ReleaseComObject(s); }
        }
        public void End() { if (reader != null) Marshal.ReleaseComObject(reader); reader = null; if (src != IntPtr.Zero) Marshal.Release(src); src = IntPtr.Zero; if (act != null) { act.ShutdownObject(); Marshal.ReleaseComObject(act); } act = null; }
    }

    // The pretend camera on this PC, and the memory it takes its pictures from.
    unsafe class Stage : IDisposable
    {
        public const string Name = "DeskFlip Camera", Class = "{8F2C1D64-3B7E-4E0A-9C55-2D1F0A6B7E31}"; public const int W = 1280, H = 720; const int Frame = W * H * 3 / 2, Head = 64;
        [ComImport, Guid("1C08A864-EF6C-4C75-AF59-5F2D68DA9563"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ICamera { void a0(); void a1(); void a2(); void a3(); void a4(); void a5(); void a6(); void a7(); void a8(); void a9(); void b0(); void b1(); void b2(); void b3(); void b4(); void b5(); void b6(); void b7(); void b8(); void b9(); void c0(); void c1(); void c2(); void c3(); void c4(); void c5(); void c6(); void c7(); void c8(); void c9(); void d0(); void d1(); void d2(); [PreserveSig] int Start(IntPtr cb); [PreserveSig] int Stop(); [PreserveSig] int Remove(); }
        [DllImport("mfsensorgroup.dll", CharSet = CharSet.Unicode)] static extern int MFCreateVirtualCamera(int type, int life, int who, string name, string id, IntPtr cats, int n, out ICamera c);
        [StructLayout(LayoutKind.Sequential)] struct SA { public int n; public IntPtr sd; public int inherit; }
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(string s, int v, out IntPtr sd, IntPtr n);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateFileMapping(IntPtr f, ref SA a, int prot, int hi, int lo, string name); [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr MapViewOfFile(IntPtr m, int access, int hi, int lo, UIntPtr n); [DllImport("kernel32.dll")] static extern bool UnmapViewOfFile(IntPtr p); [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h); [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);
        IntPtr map; int* head; ICamera cam; readonly byte[] nv = new byte[Frame];
        public static bool Supported { get { try { using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey("SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion")) return int.Parse((string)k.GetValue("CurrentBuildNumber")) >= 22000; } catch { return false; } } }
        public static bool Built { get { return Assembly.GetExecutingAssembly().GetManifestResourceInfo("DeskFlipCam.dll") != null; } }
        // Windows loads the camera from a file every account can read but only administrators can change.
        static void Register(string dll, string name, string cls)
        {
            if (dll == null)
            {
                byte[] b; using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("DeskFlipCam.dll")) { b = new byte[s.Length]; int n = 0, k; while (n < b.Length && (k = s.Read(b, n, b.Length - n)) > 0) n += k; }
                dll = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "DeskFlipCam.dll"); bool same = false; try { same = File.Exists(dll) && SecureChannel.SameBytes(File.ReadAllBytes(dll), b); } catch (IOException) { }
                if (!same) { string old = dll + ".old"; try { File.Delete(old); } catch { } if (File.Exists(dll)) try { File.Move(dll, old); } catch (IOException) { } File.WriteAllBytes(dll, b); }
            }
            using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64).CreateSubKey("SOFTWARE\\Classes\\CLSID\\" + cls)) { k.SetValue("", name); using (Microsoft.Win32.RegistryKey i = k.CreateSubKey("InProcServer32")) { i.SetValue("", dll); i.SetValue("ThreadingModel", "Both"); } }
        }
        public static void Unregister() { try { Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64).DeleteSubKeyTree("SOFTWARE\\Classes\\CLSID\\" + Class, false); } catch { } }
        public Stage(string dll) : this(dll, Name, Class, "DeskFlipCamera") { }
        public Stage(string dll, string name, string cls, string memory)
        {
            SA a = new SA(); a.n = Marshal.SizeOf(a); ConvertStringSecurityDescriptorToSecurityDescriptor("D:P(A;;GA;;;SY)(A;;GA;;;BA)(A;;GRGW;;;LS)", 1, out a.sd, IntPtr.Zero);      // the camera service runs as Local Service
            map = CreateFileMapping(new IntPtr(-1), ref a, 4, 0, Head + 2 * Frame, "Global\\" + memory); int e = Marshal.GetLastWin32Error(); LocalFree(a.sd); if (map == IntPtr.Zero) throw new IOException("camera memory, " + e); head = (int*)MapViewOfFile(map, 6, 0, 0, (UIntPtr)(uint)(Head + 2 * Frame)); if (head == null) throw new IOException("camera memory");
            head[3] = 0; head[4] = Environment.TickCount - 100000; head[1] = W; head[2] = H; Thread.MemoryBarrier(); head[0] = 0x314D4344;
            try { MF.Start(); Register(dll, name, cls); MF.Ok(MFCreateVirtualCamera(0, 0, 0, name, cls, IntPtr.Zero, 0, out cam), "adding the camera"); MF.Ok(cam.Start(IntPtr.Zero), "starting the camera"); } catch { Dispose(); throw; }
        }
        // Somebody has it open.
        public bool Watched { get { return head != null && unchecked((uint)(Environment.TickCount - head[4])) < 2000; } }
        public void Show(uint* p, int stride) { Nv12.From(p, stride, W, H, 1, W, H, nv, true); int n = head[3] + 1; if (n < 1) n = 1; Marshal.Copy(nv, 0, (IntPtr)((byte*)head + Head + (n % 2 != 0 ? Frame : 0)), Frame); Thread.MemoryBarrier(); head[3] = n; }
        public void Blank() { if (head != null) head[3] = 0; }
        public void Dispose() { if (cam != null) { cam.Stop(); cam.Remove(); Marshal.ReleaseComObject(cam); cam = null; } if (head != null) { head[0] = 0; UnmapViewOfFile((IntPtr)head); head = null; } if (map != IntPtr.Zero) CloseHandle(map); map = IntPtr.Zero; }
    }

    unsafe class Webcam
    {
        readonly Engine eng; volatile Peer to; int job, wanted; public string To { get { Peer p = to; return p == null ? "" : p.Id; } }
        readonly object gate = new object(); Peer from; Stage stage; bool opening; int offered, told, asked; Timer tick; Projector film; uint[] px, fit; int fw, fh;
        public Webcam(Engine e) { eng = e; }

        // ---- the PC with the webcam

        void Say(Peer p, bool on) { Pill x = new Pill(); x.Key = "cam"; x.Pc = p.Name; x.Title = on ? p.Name + " is using your camera" : p.Name + " can use your camera"; x.Detail = on ? "It's on now" : "Off until a program opens it"; x.Button = "Stop"; x.Do = delegate { Lend(null); }; eng.ShowPill(x); }
        public void Lend(Peer p)
        {
            if (p != null && (p.State & PcState.Tells) != 0 && (p.State & PcState.Cam) == 0) { eng.Hud(p.Name + " can't add a camera", "That needs Windows 11 on it.", true); return; }
            int j = Interlocked.Increment(ref job); to = p; eng.DropPill("cam"); if (p == null) return; wanted = Environment.TickCount - 100000; Say(p, false); Journal.Write("This PC's camera was lent to " + p.Name);
            Thread t = new Thread(delegate()
            {
                try { while (j == job && !p.Closed) { Put(p, 0, null, 0, 0); if (unchecked((uint)(Environment.TickCount - wanted)) < 3500) { Say(p, true); try { Shoot(p, j); } finally { if (j == job) Say(p, false); } } for (int i = 0; i < 10 && j == job && unchecked((uint)(Environment.TickCount - wanted)) >= 3500; i++) Thread.Sleep(100); } }
                catch (Exception e) { Log.Write("Camera: " + e.Message); if (!p.Closed) eng.Hud("The camera isn't working", e.Message == "no camera" ? "There's none plugged in here." : e.Message.Contains("80070005") ? "Windows is keeping it from desktop apps. Allow them in Settings, Privacy, Camera." : e.Message.Contains("C00D3704") || e.Message.Contains("C00D3EA2") ? "Another program here is using it." : e.Message, true); }
                try { if (!p.Closed) Put(p, 2, null, 0, 0); } catch { } if (j == job) Lend(null);
            }); t.IsBackground = true; t.Name = "camera"; t.Start();
        }
        void Put(Peer p, byte what, byte[] f, int w, int h) { Packet k = new Packet(Msg.Cam); k.W.Write(what); if (what == 1) { k.W.Write((short)w); k.W.Write((short)h); k.W.Write(f.Length); k.W.Write(f); } eng.Net.SendBulk(p, 3, k); }
        void Shoot(Peer p, int j)
        {
#if SIM
            int w = 640, h = 480, n = 0;
#else
            string pick = eng.Cfg.Camera; Lens l = new Lens(Stage.Name, null, pick); int w = l.W, h = l.H; Log.Write("Camera on: " + l.Name + ", " + w + "x" + h);
#endif
            Filmer f = null; int offer = Environment.TickCount;
            try
            {
                f = new Filmer(new Rectangle(0, 0, w, h), p.Tail ? 1500000 : 4000000); uint[] a = new uint[w * h];
                fixed (uint* q = a) while (j == job && !p.Closed && unchecked((uint)(Environment.TickCount - wanted)) < 3500)
                {
#if SIM
                    n++; for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) q[y * w + x] = y < 20 ? 0xFF0000u : (uint)(x * 255 / w << 8 | (n * 4 & 255)); Thread.Sleep(33);
#else
                    if (eng.Cfg.Camera != pick) return; if (!l.Next(q)) continue;      // another one was picked: start again with that
#endif
                    byte[] b = f.Frame(q, w); if (b != null) Put(p, 1, b, w, h); if (unchecked(Environment.TickCount - offer) > 1000) { offer = Environment.TickCount; Put(p, 0, null, 0, 0); }
                }
            }
            finally
            {
                if (f != null) f.End();
#if !SIM
                l.End(); Log.Write("Camera off");
#endif
            }
        }
        public void Wanted(Peer p) { if (p == to) wanted = Environment.TickCount; }

        // ---- the PC that uses it

        void Cant(Peer p, string t, string d) { if (told == 0 || unchecked(Environment.TickCount - told) > 60000) { told = Environment.TickCount; eng.Tell1(p, t, d); } }
        public void Heard(Peer p, BinaryReader r)
        {
            if (!eng.Trust.Can(p, May.Control)) return; byte what = r.ReadByte();
            lock (gate)
            {
                if (from != null && from != p) return; if (what == 2) { Close(); return; } offered = Environment.TickCount;
                if (what == 0)
                {
                    if (from != null || opening) return;
#if !SIM
                    if (!Stage.Supported) { Cant(p, eng.Cfg.Name + " can't add a camera", "That needs Windows 11 on it."); return; } if (!Stage.Built) { Cant(p, eng.Cfg.Name + " can't add a camera", "This copy was built without that part. Use the one from GitHub."); return; }
#endif
                    opening = true;
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        Stage s = null; string bad = null;
#if !SIM
                        try { s = new Stage(null); } catch (Exception e) { bad = e.Message; Log.Write("Camera: " + e); }
#endif
                        lock (gate) { opening = false; if (bad != null) { Cant(p, eng.Cfg.Name + " couldn't add a camera", bad); return; } stage = s; from = p; tick = new Timer(delegate { Beat(); }, null, 300, 300); } Journal.Write(p.Name + "'s camera was plugged in here");
                    });
                    return;
                }
                if (from == null) return; int w = r.ReadInt16(), h = r.ReadInt16(), n = r.ReadInt32(); if (w < 16 || h < 16 || w > 1280 || h > 720 || n < 7 || n > 2000000) return; byte[] b = r.ReadBytes(n); if (b.Length != n) return;
                if (px == null || fw != w || fh != h) { px = new uint[w * h]; fw = w; fh = h; } if (b[0] == 1 && film != null) { film.End(); film = null; } if (film == null) { if (b[0] != 1) return; film = new Projector(); }      // it starts afresh with another camera
                fixed (uint* q = px) { try { if (!film.Show(b, q, w, new Rectangle(0, 0, w, h))) return; } catch (Exception e) { Log.Write("Camera picture: " + e.Message); film.End(); film = null; return; } Fit(q, w, h); }
            }
        }
        // Into the middle of the camera's own shape.
        void Fit(uint* q, int w, int h)
        {
            const int W = Stage.W, H = Stage.H; if (w == W && h == H) { Out(q); return; } if (fit == null) fit = new uint[W * H]; double k = Math.Min((double)W / w, (double)H / h); int ow = (int)(w * k), oh = (int)(h * k);
            fixed (uint* o = fit) { using (Bitmap a = new Bitmap(w, h, w * 4, PixelFormat.Format32bppRgb, (IntPtr)q)) using (Bitmap b = new Bitmap(W, H, W * 4, PixelFormat.Format32bppRgb, (IntPtr)o)) using (Graphics g = Graphics.FromImage(b)) { g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Bilinear; g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half; g.DrawImage(a, new Rectangle((W - ow) / 2, (H - oh) / 2, ow, oh), 0, 0, w, h, GraphicsUnit.Pixel); } Out(o); }
        }
        void Out(uint* p)
        {
#if SIM
            if (Environment.TickCount % 5 == 0) using (Bitmap b = new Bitmap(Stage.W, Stage.H, Stage.W * 4, PixelFormat.Format32bppRgb, (IntPtr)p)) try { b.Save(Path.Combine(Config.Dir, "camera.png")); } catch { }
#else
            stage.Show(p, Stage.W);
#endif
        }
        void Beat()
        {
            lock (gate)
            {
                if (from == null) return; if (from.Closed || unchecked((uint)(Environment.TickCount - offered)) > 6000) { Close(); return; }
#if SIM
                bool on = File.Exists(Path.Combine(Config.Dir, "camera.open"));
#else
                bool on = stage.Watched;
#endif
                if (on) { if (unchecked((uint)(Environment.TickCount - asked)) < 900) return; asked = Environment.TickCount; Peer p = from; ThreadPool.QueueUserWorkItem(delegate { try { eng.Net.SendBulk(p, 3, new Packet(Msg.CamWant)); } catch (IOException) { } }); }
                else if (film != null) { film.End(); film = null; if (stage != null) stage.Blank(); }
            }
        }
        void Close() { if (tick != null) tick.Dispose(); tick = null; if (film != null) film.End(); film = null; if (stage != null) stage.Dispose(); stage = null; from = null; }
        public void Stop() { Interlocked.Increment(ref job); lock (gate) Close(); }
    }
}
