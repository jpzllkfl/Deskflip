// Copies what a monitor shows, straight from the graphics card, and only when something on it changed. Asking Windows for the same picture
// the old way takes several times as long on a 4K screen. That way is still there for when this one can't: a monitor turned on its side,
// or the lock screen.
using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace DeskFlip
{
    unsafe class Grabber
    {
        [DllImport("dxgi.dll")] static extern int CreateDXGIFactory1(ref Guid g, out IntPtr f);
        [DllImport("d3d11.dll")] static extern int D3D11CreateDevice(IntPtr adapter, int kind, IntPtr sw, uint flags, IntPtr levels, uint n, uint sdk, out IntPtr dev, out int level, out IntPtr ctx);
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct OUTDESC { [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string name; public Native.RECT at; public int attached, turned; public IntPtr monitor; }
        [StructLayout(LayoutKind.Sequential)] struct TEX { public uint w, h, mips, layers; public int format; public uint count, quality; public int usage; public uint bind, cpu, misc; }
        [StructLayout(LayoutKind.Sequential)] struct MAPPED { public IntPtr p; public uint row, depth; }
        [StructLayout(LayoutKind.Sequential)] struct INFO { public long shown, mouse; public uint frames; public int a, b, x, y, seen; public uint meta, shape; }
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Pick(IntPtr t, uint i, out IntPtr o); [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Desc(IntPtr t, out OUTDESC d);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Dup(IntPtr t, IntPtr dev, out IntPtr d); [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Next(IntPtr t, uint ms, out INFO i, out IntPtr r); [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Plain(IntPtr t);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Make(IntPtr t, ref TEX d, IntPtr init, out IntPtr x); [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void Copy(IntPtr t, IntPtr to, IntPtr from);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int MapIt(IntPtr t, IntPtr x, uint sub, int how, uint flags, out MAPPED m); [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void Unmap(IntPtr t, IntPtr x, uint sub);
        static T F<T>(IntPtr o, int slot) { return (T)(object)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(Marshal.ReadIntPtr(o), slot * IntPtr.Size), typeof(T)); }
        static void Drop(ref IntPtr p) { if (p != IntPtr.Zero) Marshal.Release(p); p = IntPtr.Zero; }

        IntPtr dev, ctx, dup, stage; Rectangle at; int retry; bool failed; Next next; Plain done; Copy copy; MapIt map; Unmap unmap; bool have;
        public bool Still;       // nothing has changed since the last one
        bool Open(Rectangle want)
        {
            Close(); IntPtr fac = IntPtr.Zero; Guid g = new Guid("770AAE78-F26F-4DBA-A829-253C83D1B387"); if (CreateDXGIFactory1(ref g, out fac) < 0) return false;
            try
            {
                IntPtr ad; for (uint i = 0; F<Pick>(fac, 7)(fac, i, out ad) >= 0; i++)
                    try
                    {
                        IntPtr o; for (uint j = 0; F<Pick>(ad, 7)(ad, j, out o) >= 0; j++)
                            try
                            {
                                OUTDESC d; if (F<Desc>(o, 7)(o, out d) < 0 || d.at.Left != want.Left || d.at.Top != want.Top || d.at.Right != want.Right || d.at.Bottom != want.Bottom || d.turned > 1) continue;
                                int level; if (D3D11CreateDevice(ad, 0, IntPtr.Zero, 0, IntPtr.Zero, 0, 7, out dev, out level, out ctx) < 0) return false;
                                IntPtr o1; Guid g1 = new Guid("00CDDEA8-939B-4B83-A340-A685226666CC"); if (Marshal.QueryInterface(o, ref g1, out o1) < 0) return false; int hr; try { hr = F<Dup>(o1, 22)(o1, dev, out dup); } finally { Marshal.Release(o1); } if (hr < 0) { dup = IntPtr.Zero; return false; }
                                TEX t = new TEX(); t.w = (uint)want.Width; t.h = (uint)want.Height; t.mips = t.layers = t.count = 1; t.format = 87; t.usage = 3; t.cpu = 0x20000; if (F<Make>(dev, 5)(dev, ref t, IntPtr.Zero, out stage) < 0) return false;
                                next = F<Next>(dup, 8); done = F<Plain>(dup, 14); copy = F<Copy>(ctx, 47); map = F<MapIt>(ctx, 14); unmap = F<Unmap>(ctx, 15); at = want; have = false; return true;
                            }
                            finally { Marshal.Release(o); }
                    }
                    finally { Marshal.Release(ad); }
            }
            finally { Marshal.Release(fac); }
            return false;
        }
        public void Close() { Drop(ref stage); Drop(ref dup); Drop(ref ctx); Drop(ref dev); }
        // Fills a picture that keeps what was there before. False if it can't, so ask Windows the old way.
        public bool Take(Rectangle r, uint* to, int stride)
        {
#if SIM
            return false;
#else
            Still = false; if (failed && unchecked(Environment.TickCount - retry) < 5000) return false;
            try
            {
                if (dup == IntPtr.Zero || at != r) if (!Open(r)) { Close(); failed = true; retry = Environment.TickCount; return false; } failed = false;
                INFO i; IntPtr res; int hr = next(dup, have ? 4u : 200u, out i, out res);
                if (hr == unchecked((int)0x887A0027)) { Still = have; return have; } if (hr < 0) { Close(); return false; }      // the desktop changed hands: start again next time
                try
                {
                    if (have && i.shown == 0) { Still = true; return true; }       // only the pointer moved
                    IntPtr tex; Guid g = new Guid("6F15AAF2-D208-4E89-9AB4-489535D34F9C"); if (Marshal.QueryInterface(res, ref g, out tex) < 0) return false; try { copy(ctx, stage, tex); } finally { Marshal.Release(tex); }
                    MAPPED m; if (map(ctx, stage, 0, 1, 0, out m) < 0) { Close(); return false; }
                    try { int w = r.Width, h = r.Height; long src = (long)m.p, dst = (long)to; uint row = m.row; const int Band = 64; Parallel.For(0, (h + Band - 1) / Band, delegate(int b) { for (int y = b * Band; y < Math.Min(h, (b + 1) * Band); y++) Pixels.Move((byte*)src + (long)y * row, (byte*)dst + (long)y * stride * 4, w * 4); }); }
                    finally { unmap(ctx, stage, 0); }
                    have = true; return true;
                }
                finally { Marshal.Release(res); done(dup); }
            }
            catch (Exception e) { Log.Write("Fast screen copy: " + e.Message); Close(); failed = true; retry = Environment.TickCount + 600000; return false; }
#endif
        }
    }

    // How much a connection carries, and how far away the other end is. One for each PC, shared by all its windows.
    // Being far away isn't being slow: a reply that takes long because of the distance says nothing about how much fits down the road.
    class Road
    {
        public struct Load { public int N; public double At; public long Before; public bool Full; }
        readonly object gate = new object(); double speed, trip = .3, tripAt; long inside, arrived; bool full;
        static double Now { get { return System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency; } }
        public Road(double guess) { speed = guess; }
        public double Speed { get { return speed; } }        // bytes a second
        public double Trip { get { return trip; } }
        double Room { get { return Math.Max(48000, speed * (trip + .02)); } }
        public Load Leave(int n) { lock (gate) { Load l; l.N = n; l.At = Now; l.Before = arrived; l.Full = full; full = false; inside += n; return l; } }
        public void Arrive(Load l)
        {
            lock (gate)
            {
                double now = Now, took = Math.Max(.0005, now - l.At); inside -= l.N; arrived += l.N; if (took < trip || now - tripAt > 10) { trip = took; tripAt = now; }
                double s = Math.Max(5e4, Math.Min(2e8, (arrived - l.Before) / took)); if (l.Full) speed = speed * .7 + s * .3; else if (s > speed) speed = (speed + s) / 2; Monitor.PulseAll(gate);
            }
        }
        public void Lost(int n) { lock (gate) { inside -= n; Monitor.PulseAll(gate); } }
        // Waits until a new picture would go straight through, rather than queue behind older ones.
        public void Wait(Func<bool> stop) { lock (gate) for (int i = 0; i < 100 && inside > Room && !stop(); i++) { full = true; Monitor.Wait(gate, 20); } }
    }
}
