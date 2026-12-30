// Moving pictures. When part of a window keeps changing, like a film or a call, it's sent as H.264 video through
// the codec that comes with Windows, and sharpened to the exact picture once it stops.
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace DeskFlip
{
    static class MF
    {
        [DllImport("mfplat.dll")] static extern int MFStartup(int v, int f);
        [DllImport("mfplat.dll")] static extern int MFCreateMediaType(out IType t);
        [DllImport("mfplat.dll")] static extern int MFCreateSample(out ISample s);
        [DllImport("mfplat.dll")] static extern int MFCreateMemoryBuffer(int n, out IBuffer b);

        [ComImport, Guid("44AE0FA8-EA31-4109-8D2E-4CAE4997C555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IType
        {
            void a0(); void a1(); void a2(); void a3(); [PreserveSig] int GetUINT32(ref Guid k, out int v); [PreserveSig] int GetUINT64(ref Guid k, out long v); void a6(); [PreserveSig] int GetGUID(ref Guid k, out Guid v); void a8(); void a9(); void b0(); void b1(); void b2(); void b3(); void b4(); void b5(); void b6(); void b7();
            [PreserveSig] int SetUINT32(ref Guid k, int v); [PreserveSig] int SetUINT64(ref Guid k, long v); void c0(); [PreserveSig] int SetGUID(ref Guid k, ref Guid v);
        }
        // The same list of settings, on a codec rather than a format.
        [ComImport, Guid("2CD2D921-C447-44A7-A13C-4ADABFC247E3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface ISettings { void a0(); void a1(); void a2(); void a3(); void a4(); void a5(); void a6(); void a7(); void a8(); void a9(); void b0(); void b1(); void b2(); void b3(); void b4(); void b5(); void b6(); void b7(); [PreserveSig] int SetUINT32(ref Guid k, int v); }
        [ComImport, Guid("C40A00F2-B93A-4D80-AE8C-5A1C634F58E4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface ISample
        {
            void a0(); void a1(); void a2(); void a3(); void a4(); void a5(); void a6(); void a7(); void a8(); void a9(); void b0(); void b1(); void b2(); void b3(); void b4(); void b5(); void b6(); void b7(); void b8(); void b9(); void c0(); void c1(); void c2(); void c3(); void c4(); void c5(); void c6(); void c7(); void c8(); void c9();
            void d0(); void d1(); void d2(); [PreserveSig] int SetSampleTime(long t); void d4(); [PreserveSig] int SetSampleDuration(long t); void d6(); void d7(); [PreserveSig] int ConvertToContiguousBuffer(out IBuffer b); [PreserveSig] int AddBuffer(IBuffer b);
        }
        [ComImport, Guid("045FA593-8799-42B8-BC8D-8968C6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IBuffer { [PreserveSig] int Lock(out IntPtr p, out int max, out int cur); [PreserveSig] int Unlock(); [PreserveSig] int GetCurrentLength(out int n); [PreserveSig] int SetCurrentLength(int n); [PreserveSig] int GetMaxLength(out int n); }
        [StructLayout(LayoutKind.Sequential)] public struct OUTINFO { public int flags, size, align; }
        [StructLayout(LayoutKind.Sequential)] public struct OUTDATA { public int stream; public IntPtr sample; public int status; public IntPtr events; }
        [ComImport, Guid("BF94C121-5B05-4E6F-8000-BA598961414D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface ITransform
        {
            void a0(); void a1(); void a2(); void a3(); [PreserveSig] int GetOutputStreamInfo(int s, out OUTINFO i); [PreserveSig] int GetAttributes(out ISettings a); void a6(); void a7(); void a8(); void a9(); void b0(); [PreserveSig] int GetOutputAvailableType(int s, int i, out IType t); [PreserveSig] int SetInputType(int s, IType t, int f); [PreserveSig] int SetOutputType(int s, IType t, int f); void b4(); [PreserveSig] int GetOutputCurrentType(int s, out IType t);
            void b6(); void b7(); void b8(); void b9(); [PreserveSig] int ProcessMessage(int m, IntPtr p); [PreserveSig] int ProcessInput(int s, ISample x, int f); [PreserveSig] int ProcessOutput(int f, int n, ref OUTDATA d, out int st);
        }
        [ComImport, Guid("901DB4C7-31CE-41A2-85DC-8FA0BF41B8DA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface ICodec { void a0(); void a1(); void a2(); void a3(); void a4(); void a5(); [PreserveSig] int SetValue(ref Guid k, [In, MarshalAs(UnmanagedType.Struct)] ref object v); }

        public static Guid Rate = new Guid("C459A2E8-3D2C-4E44-B132-FEE5156C7BB0"); static Guid major = new Guid("48EBA18E-F8C9-4687-BF11-0A74C9F96A8F"), sub = new Guid("F7E34C9A-42E8-4714-B74B-CB29D72C35E5"), video = new Guid("73646976-0000-0010-8000-00AA00389B71"), bitrate = new Guid("20332624-FB0D-4D9E-BD0D-CBF6786C102E"), rate = new Guid("C459A2E8-3D2C-4E44-B132-FEE5156C7BB0"), aspect = new Guid("C6376A1E-8D0A-4027-BE45-6D9A0AD39BB6"), inter = new Guid("E2724BB8-E676-4806-B4B2-A8D6EFB44CCD"), profile = new Guid("AD76A80B-2D5C-4E0B-B375-64E520137036");
        public static Guid Size = new Guid("1652C33D-D6B2-4012-B834-72030849A37D"), H264 = new Guid("34363248-0000-0010-8000-00AA00389B71"), NV12 = new Guid("3231564E-0000-0010-8000-00AA00389B71"), Quick = new Guid("9C27891A-ED7A-40E1-88E8-B22727A024EE");
        public const int More = unchecked((int)0xC00D6D72), Changed = unchecked((int)0xC00D6D61), Alone = unchecked((int)0x8000FFFF);
        static bool up;
        public static void Ok(int hr, string what) { if (hr < 0) throw new IOException("video: " + what + ", 0x" + hr.ToString("X8")); }
        public static void Start() { lock (typeof(MF)) if (!up) { Ok(MFStartup(0x20070, 0), "starting"); up = true; } }
        public static ITransform Make(string clsid) { Start(); return (ITransform)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid(clsid), true)); }
        public static IType Format(Guid what, int w, int h, int bits)
        {
            IType t; Ok(MFCreateMediaType(out t), "format"); t.SetGUID(ref major, ref video); t.SetGUID(ref sub, ref what); t.SetUINT64(ref Size, (long)w << 32 | (uint)h); t.SetUINT64(ref rate, 30L << 32 | 1); t.SetUINT64(ref aspect, 1L << 32 | 1); t.SetUINT32(ref inter, 2); if (bits > 0) { t.SetUINT32(ref bitrate, bits); t.SetUINT32(ref profile, 77); } return t;
        }
        public static bool Is(IType t, Guid what) { Guid g; return t.GetGUID(ref sub, out g) >= 0 && g == what; }
        public static ISample Sample(byte[] data, int n, long at) { ISample s = Empty(n); IBuffer b; s.ConvertToContiguousBuffer(out b); IntPtr p; int m, c; Ok(b.Lock(out p, out m, out c), "buffer"); Marshal.Copy(data, 0, p, n); b.Unlock(); b.SetCurrentLength(n); s.SetSampleTime(at); s.SetSampleDuration(333333); Marshal.ReleaseComObject(b); return s; }
        public static ISample Empty(int n) { ISample s; IBuffer b; Ok(MFCreateSample(out s), "sample"); Ok(MFCreateMemoryBuffer(n, out b), "buffer"); s.AddBuffer(b); Marshal.ReleaseComObject(b); return s; }
        // One result, or null when it wants more first.
        public static byte[] Take(ITransform t, ref byte[] reuse, out int len, out bool changed)
        {
            len = 0; changed = false; OUTINFO i; Ok(t.GetOutputStreamInfo(0, out i), "size"); bool own = (i.flags & 0x300) != 0; ISample s = own ? null : Empty(Math.Max(i.size, 1 << 16)); OUTDATA d = new OUTDATA(); if (s != null) d.sample = Marshal.GetIUnknownForObject(s); int st, hr = t.ProcessOutput(0, 1, ref d, out st);
            try
            {
                if (d.events != IntPtr.Zero) Marshal.Release(d.events); if (hr == More) return null; if (hr == Changed) { changed = true; return null; } Ok(hr, "output"); if (s == null) s = (ISample)Marshal.GetObjectForIUnknown(d.sample);
                IBuffer b; Ok(s.ConvertToContiguousBuffer(out b), "result"); IntPtr p; int m, c; Ok(b.Lock(out p, out m, out c), "result"); if (reuse == null || reuse.Length < c) reuse = new byte[c]; Marshal.Copy(p, reuse, 0, c); b.Unlock(); Marshal.ReleaseComObject(b); len = c; return reuse;
            }
            finally { if (d.sample != IntPtr.Zero) Marshal.Release(d.sample); if (s != null) Marshal.ReleaseComObject(s); }
        }
    }

    // Film is stored as brightness for every pixel and colour for every four. Both ends use these same sums.
    static unsafe class Nv12
    {
        // HD cameras weigh the colours differently from what windows are sent with.
        public static void From(uint* p, int stride, int w, int h, int by, int ow, int oh, byte[] o, bool hd = false)
        {
            int yr = hd ? 47 : 66, yg = hd ? 157 : 129, yb = hd ? 16 : 25, ur = hd ? -26 : -38, ug = hd ? -86 : -74, vg = hd ? -102 : -94, vb = hd ? -10 : -18;
            fixed (byte* o0 = o)
            {
                byte* q = o0; Parallel.For(0, oh / 2, delegate(int j)
                {
                    byte* y0 = q + (long)j * 2 * ow, y1 = y0 + ow, c = q + (long)ow * oh + (long)j * ow; uint* a = p + (long)Math.Min(h - 1, j * 2 * by) * stride, b = p + (long)Math.Min(h - 1, (j * 2 + 1) * by) * stride;
                    for (int i = 0; i < ow; i += 2)
                    {
                        int x0 = Math.Min(w - 1, i * by), x1 = Math.Min(w - 1, (i + 1) * by); uint A = a[x0], B = a[x1], C = b[x0], D = b[x1]; y0[i] = Y(A, yr, yg, yb); y0[i + 1] = Y(B, yr, yg, yb); y1[i] = Y(C, yr, yg, yb); y1[i + 1] = Y(D, yr, yg, yb);
                        int r = (int)((A >> 16 & 255) + (B >> 16 & 255) + (C >> 16 & 255) + (D >> 16 & 255) + 2) >> 2, g = (int)((A >> 8 & 255) + (B >> 8 & 255) + (C >> 8 & 255) + (D >> 8 & 255) + 2) >> 2, l = (int)((A & 255) + (B & 255) + (C & 255) + (D & 255) + 2) >> 2; c[i] = (byte)((ur * r + ug * g + 112 * l + 128 >> 8) + 128); c[i + 1] = (byte)((112 * r + vg * g + vb * l + 128 >> 8) + 128);
                    }
                });
            }
        }
        static byte Y(uint v, int r, int g, int b) { return (byte)((r * (int)(v >> 16 & 255) + g * (int)(v >> 8 & 255) + b * (int)(v & 255) + 128 >> 8) + 16); }
        static uint C(int v) { return (uint)(v < 0 ? 0 : v > 255 ? 255 : v); }
        // marks: one bit for each 64 by 32 tile that's to be drawn, or null for all of it.
        public static void To(byte[] s, int sw, int sh, uint* p, int stride, int w, int h, int by, byte[] marks = null)
        {
            fixed (byte* s0 = s)
            {
                byte* q = s0; Parallel.For(0, h, delegate(int j)
                {
                    int k = j / by; byte* y = q + (long)k * sw, c = q + (long)sw * sh + (long)(k / 2) * sw; uint* o = p + (long)j * stride;
                    int gw = (w + 63) / 64, tile = marks == null ? 0 : j / 32 * gw;
                    for (int i = 0; i < w; i++) { if (marks != null && (i & 63) == 0 && (marks[tile + i / 64 >> 3] >> (tile + i / 64 & 7) & 1) == 0) { i += 63; continue; } int z = i / by, e = z & ~1, l = 298 * (y[z] - 16) + 128, u = c[e] - 128, v = c[e + 1] - 128; o[i] = 0xFF000000 | C(l + 409 * v >> 8) << 16 | C(l - 100 * u - 208 * v >> 8) << 8 | C(l + 516 * u >> 8); }
                });
            }
        }
    }

    interface IFilm { byte[] Frame(byte[] nv12); void End(); }
    unsafe class Filmer
    {
        public readonly Rectangle Box; public readonly int By, W, H, Bits; readonly byte[] nv; bool first = true; readonly MF.ITransform t; long at; byte[] outp; public int Started = Environment.TickCount;
        public Filmer(Rectangle box, int bits)
        {
            Box = box; Bits = bits; By = (long)box.Width * box.Height > 2600000 ? 2 : 1; W = (box.Width / By + 15) & ~15; H = (box.Height / By + 15) & ~15; nv = new byte[W * H * 3 / 2];
#if !SIM
            t = MF.Make("6CA50344-051A-4DED-9779-A43305165E35"); try { object yes = true; Guid q = MF.Quick; ((MF.ICodec)t).SetValue(ref q, ref yes); } catch (InvalidCastException) { }
            MF.Ok(t.SetOutputType(0, MF.Format(MF.H264, W, H, bits), 0), "encoder output"); MF.Ok(t.SetInputType(0, MF.Format(MF.NV12, W, H, 0), 0), "encoder input"); t.ProcessMessage(0x10000000, IntPtr.Zero); t.ProcessMessage(0x10000003, IntPtr.Zero);
#endif
        }
        // The film so far, starting with what the other side needs to know. Empty while the encoder is still thinking.
        public byte[] Frame(uint* p, int stride)
        {
            Nv12.From(p + (long)Box.Y * stride + Box.X, stride, Box.Width, Box.Height, By, W, H, nv); MemoryStream m = new MemoryStream(); m.WriteByte((byte)(first ? 1 : 0)); m.WriteByte((byte)By); m.Write(BitConverter.GetBytes((short)W), 0, 2); m.Write(BitConverter.GetBytes((short)H), 0, 2);
#if SIM
            using (System.IO.Compression.DeflateStream z = new System.IO.Compression.DeflateStream(m, System.IO.Compression.CompressionLevel.Fastest, true)) z.Write(nv, 0, nv.Length); first = false; return m.ToArray();
#else
            MF.ISample s = MF.Sample(nv, nv.Length, at); at += 333333; MF.Ok(t.ProcessInput(0, s, 0), "encoder"); Marshal.ReleaseComObject(s); int n; bool ch; while (MF.Take(t, ref outp, out n, out ch) != null) { m.Write(outp, 0, n); }
            if (m.Length == 6) return null; first = false; return m.ToArray();
#endif
        }
        public void End() { if (t != null) Marshal.ReleaseComObject(t); }
    }
    unsafe class Projector
    {
        MF.ITransform t; int w, h; long at; byte[] frame; int fw, fh;
        public static string Why = ""; public static bool Works() { try { int came = 0; using (Bitmap b = new Bitmap(320, 192, PixelFormat.Format32bppRgb)) { BitmapData d = b.LockBits(new Rectangle(0, 0, 320, 192), ImageLockMode.ReadWrite, PixelFormat.Format32bppRgb); Filmer f = new Filmer(new Rectangle(0, 0, 320, 192), 1000000); Projector p = new Projector(); bool ok = false; for (int i = 0; i < 12 && !ok; i++) { byte[] x = f.Frame((uint*)d.Scan0, 320); if (x != null) came += x.Length; if (x != null) ok = p.Show(x, (uint*)d.Scan0, 320, new Rectangle(0, 0, 320, 192)); } f.End(); p.End(); b.UnlockBits(d); if (!ok) Why = came == 0 ? "the encoder gave nothing" : "the decoder gave nothing for " + came + " bytes"; return ok; } } catch (Exception e) { Why = e.ToString(); Log.Write("Video isn't available, so moving pictures go as stills: " + e.Message); return false; } }
        void Pick() { for (int i = 0; ; i++) { MF.IType o; MF.Ok(t.GetOutputAvailableType(0, i, out o), "decoder output"); if (!MF.Is(o, MF.NV12)) continue; MF.Ok(t.SetOutputType(0, o, 0), "decoder output"); long z; o.GetUINT64(ref MF.Size, out z); fw = (int)(z >> 32); fh = (int)z; return; } }
        public bool Show(byte[] b, uint* p, int stride, Rectangle box, byte[] marks = null)
        {
            if (b.Length < 7) throw new InvalidDataException("short film"); int by = b[1], nw = BitConverter.ToInt16(b, 2), nh = BitConverter.ToInt16(b, 4); if (by < 1 || by > 2 || nw < 16 || nh < 16 || nw > 8208 || nh > 8208 || nw * by < box.Width || nh * by < box.Height || nw % 16 + nh % 16 != 0) throw new InvalidDataException("bad film");
            byte[] data = new byte[b.Length - 6]; Buffer.BlockCopy(b, 6, data, 0, data.Length); bool shown = false;
#if SIM
            using (System.IO.Compression.DeflateStream z = new System.IO.Compression.DeflateStream(new MemoryStream(data), System.IO.Compression.CompressionMode.Decompress)) { frame = new byte[nw * nh * 3 / 2]; int got = 0, k; while (got < frame.Length && (k = z.Read(frame, got, frame.Length - got)) > 0) got += k; } Nv12.To(frame, nw, nh, p, stride, box.Width, box.Height, by, marks); return true;
#else
            if (b[0] == 1 || t == null) { End(); w = nw; h = nh; t = MF.Make("62CE7E72-4C71-4D20-B15D-452831A87D9D"); MF.ISettings a; if (t.GetAttributes(out a) >= 0) { Guid q = MF.Quick; a.SetUINT32(ref q, 1); } MF.Ok(t.SetInputType(0, MF.Format(MF.H264, w, h, 0), 0), "decoder input"); Pick(); t.ProcessMessage(0x10000000, IntPtr.Zero); t.ProcessMessage(0x10000003, IntPtr.Zero); }
            MF.ISample s = MF.Sample(data, data.Length, at); at += 333333; MF.Ok(t.ProcessInput(0, s, 0), "decoder"); Marshal.ReleaseComObject(s);
            while (true) { int n; bool ch; byte[] o = MF.Take(t, ref frame, out n, out ch); if (ch) { Pick(); continue; } if (o == null) break; if (n < fw * fh * 3 / 2 || fw < nw || fh < nh) throw new InvalidDataException("bad film size"); Nv12.To(o, fw, fh, p, stride, box.Width, box.Height, by, marks); shown = true; }
            return shown;
#endif
        }
        public void End() { if (t != null) Marshal.ReleaseComObject(t); t = null; }
    }
}
