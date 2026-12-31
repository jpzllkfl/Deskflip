// The programs installed on this PC, straight from its Start menu.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace DeskFlip
{
    class App { public string Pc, Name, Id, Exe = ""; public byte[] Icon = new byte[0]; }

    static class Apps
    {
        static List<App> cache; static readonly object gate = new object(); static DateTime at;

        public static List<App> All()
        {
            lock (gate)
            {
                if (cache != null && (DateTime.UtcNow - at).TotalMinutes < 30) return cache;
                List<App> l = new List<App>();
                // The shell wants its own kind of thread.
                Thread t = new Thread(delegate()
                {
                    try { FromShell(l); } catch (Exception e) { Log.Write("Start menu: " + e.Message); }
                    if (l.Count == 0) try { FromFolders(l); } catch (Exception e) { Log.Write("Start menu folders: " + e.Message); }
                    foreach (App a in l) try { a.Icon = Icon_(a.Id); } catch { }
                });
                t.SetApartmentState(ApartmentState.STA); t.IsBackground = true; t.Start(); t.Join(30000);
                l = new List<App>(l);
#if SIM
                foreach (string x in new string[] { "notepad", "winemine" }) { App a = new App(); a.Name = x; a.Id = a.Exe = "C:\\windows\\system32\\" + x + ".exe"; l.Add(a); }
#endif
                l.Sort(delegate(App a, App b) { return StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name); });
                cache = l; at = DateTime.UtcNow; return l;
            }
        }
        public static bool Known(string id) { foreach (App a in All()) if (a.Id == id) return true; return false; }

        // Which of them a window belongs to. Nothing if it isn't in the Start menu.
        public static string IdOf(IntPtr h, string exe, List<App> all)
        {
            foreach (string id in new string[] { Shell.AppId(h), Packaged(h) }) if (id != "") foreach (App a in all) if (string.Equals(a.Id, "shell:AppsFolder\\" + id, StringComparison.OrdinalIgnoreCase)) return a.Id;
            if (exe != "") foreach (App a in all) if (string.Equals(a.Exe != "" ? a.Exe : a.Id, exe, StringComparison.OrdinalIgnoreCase)) return a.Id; return "";
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetApplicationUserModelId(IntPtr p, ref int n, StringBuilder s);
        static string Packaged(IntPtr h)
        {
            uint pid; Native.GetWindowThreadProcessId(h, out pid); IntPtr p = Native.OpenProcess(0x1000, false, pid); if (p == IntPtr.Zero) return "";
            try { StringBuilder s = new StringBuilder(512); int n = 512; return GetApplicationUserModelId(p, ref n, s) == 0 ? s.ToString() : ""; } catch { return ""; } finally { Native.CloseHandle(p); }
        }

        static object Get(object o, string name) { return o.GetType().InvokeMember(name, BindingFlags.GetProperty, null, o, null); }
        static object Call(object o, string name, params object[] a) { return o.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, o, a); }

        static bool Junk(string n) { n = n.ToLowerInvariant(); return n.Contains("uninstall") || n.StartsWith("readme") || n.Contains("release notes") || n.EndsWith("website") || n.EndsWith("documentation"); }

        static void FromShell(List<App> l)
        {
            object shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application", true));
            object folder = Call(shell, "NameSpace", "shell:AppsFolder"); if (folder == null) return;
            object items = Call(folder, "Items"); int n = Convert.ToInt32(Get(items, "Count"));
            for (int i = 0; i < n && l.Count < 600; i++)
            {
                object it = Call(items, "Item", i); string name = Get(it, "Name") as string, path = Get(it, "Path") as string;
                if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(path) || Junk(name) || path.StartsWith("http")) continue;
                App a = new App(); a.Name = name; a.Id = "shell:AppsFolder\\" + path; try { a.Exe = Call(it, "ExtendedProperty", "System.Link.TargetParsingPath") as string ?? ""; } catch { } l.Add(a);
            }
        }
        static void FromFolders(List<App> l)
        {
            foreach (Environment.SpecialFolder f in new Environment.SpecialFolder[] { Environment.SpecialFolder.CommonPrograms, Environment.SpecialFolder.Programs })
            {
                string d = Environment.GetFolderPath(f); if (d == "" || !Directory.Exists(d)) continue;
                foreach (string p in Directory.GetFiles(d, "*.*", SearchOption.AllDirectories))
                {
                    string x = Path.GetExtension(p).ToLowerInvariant(), name = Path.GetFileNameWithoutExtension(p);
                    if (x != ".lnk" && x != ".exe" || Junk(name)) continue;
                    App a = new App(); a.Name = name; a.Id = p; l.Add(a);
                }
            }
        }

        // Through Explorer, so programs start with ordinary rights rather than DeskFlip's.
        public static void Start(string id)
        {
            if (id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !id.StartsWith("shell:")) Process.Start(id);
            else Process.Start("explorer.exe", id.StartsWith("shell:") ? id : "\"" + id + "\"");
        }

        // ---- icons

        [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItemImageFactory { [PreserveSig] int GetImage(SIZE s, int flags, out IntPtr bmp); }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string path, IntPtr ctx, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory f);

        static byte[] Icon_(string id)
        {
            if (!id.StartsWith("shell:")) { using (Icon i = System.Drawing.Icon.ExtractAssociatedIcon(id)) using (Bitmap b = i.ToBitmap()) return Png(b, 40); }
            Guid g = typeof(IShellItemImageFactory).GUID; IShellItemImageFactory f; IntPtr h;
            SHCreateItemFromParsingName(id, IntPtr.Zero, ref g, out f);
            SIZE s; s.cx = s.cy = 48;
            if (f.GetImage(s, 4, out h) != 0) return new byte[0];
            try { using (Bitmap b = WithAlpha(h)) return Png(b, 48); } finally { Native.DeleteObject(h); Marshal.ReleaseComObject(f); }
        }
        // .NET drops the transparency of a shell bitmap; keep it.
        static Bitmap WithAlpha(IntPtr h)
        {
            using (Bitmap b = Image.FromHbitmap(h))
            {
                if (Image.GetPixelFormatSize(b.PixelFormat) != 32) return new Bitmap(b);
                BitmapData d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, b.PixelFormat);
                try { using (Bitmap v = new Bitmap(b.Width, b.Height, d.Stride, PixelFormat.Format32bppPArgb, d.Scan0)) { Bitmap c = new Bitmap(b.Width, b.Height, PixelFormat.Format32bppPArgb); using (Graphics g = Graphics.FromImage(c)) { g.CompositingMode = CompositingMode.SourceCopy; g.DrawImage(v, 0, 0, c.Width, c.Height); } return c; } }
                finally { b.UnlockBits(d); }
            }
        }
        static byte[] Png(Image i, int size)
        {
            using (Bitmap b = new Bitmap(size, size, PixelFormat.Format32bppPArgb))
            {
                using (Graphics g = Graphics.FromImage(b)) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(i, 0, 0, size, size); }
                MemoryStream m = new MemoryStream(); b.Save(m, ImageFormat.Png); return m.ToArray();
            }
        }

        public static string ExeOf(IntPtr h)
        {
            uint pid; Native.GetWindowThreadProcessId(h, out pid); IntPtr p = Native.OpenProcess(0x1000, false, pid); if (p == IntPtr.Zero) return "";
            try { StringBuilder s = new StringBuilder(1024); uint n = 1024; return Native.QueryFullProcessImageName(p, 0, s, ref n) ? s.ToString() : ""; } catch { return ""; } finally { Native.CloseHandle(p); }
        }
        public static byte[] IconOf(IntPtr h, int size)
        {
            try
            {
                IntPtr i;
                Native.SendMessageTimeout(h, 0x7F, new IntPtr(1), IntPtr.Zero, 2, 60, out i);
                if (i == IntPtr.Zero) Native.SendMessageTimeout(h, 0x7F, new IntPtr(2), IntPtr.Zero, 2, 60, out i);
                if (i == IntPtr.Zero) i = Native.GetClassLongPtr(h, -14);
                if (i != IntPtr.Zero) using (Icon c = System.Drawing.Icon.FromHandle(i)) using (Bitmap b = c.ToBitmap()) return Png(b, size);
                string exe = ExeOf(h);
                if (exe != "") using (Icon c = System.Drawing.Icon.ExtractAssociatedIcon(exe)) using (Bitmap b = c.ToBitmap()) return Png(b, size);
            }
            catch { }
            return new byte[0];
        }

        // A small picture of a window for Desk view.
        public static byte[] Thumb(IntPtr h, int maxW, int maxH)
        {
            if (Native.IsIconic(h)) return new byte[0];
            Native.RECT f; Native.GetWindowRect(h, out f); Rectangle b = WindowShare.Bounds(h); int w = f.Right - f.Left, hh = f.Bottom - f.Top;
            if (w < 8 || hh < 8 || w > 8300 || hh > 8300 || b.Width < 8 || b.Height < 8) return new byte[0];
            using (Bitmap full = new Bitmap(w, hh, PixelFormat.Format32bppRgb))
            {
                using (Graphics g = Graphics.FromImage(full))
                {
                    IntPtr dc = g.GetHdc(); bool ok = Native.PrintWindow(h, dc, 2); g.ReleaseHdc(dc);
                    if (!ok || Black(full))
                    {
                        // Only trust the desktop's copy if the window is on top there.
                        if (Native.GetForegroundWindow() != h && Native.GetWindow(h, 3) != IntPtr.Zero && !OnTop(h)) return new byte[0];
                        IntPtr s = Native.GetDC(IntPtr.Zero); dc = g.GetHdc(); Native.BitBlt(dc, 0, 0, w, hh, s, f.Left, f.Top, 0x40CC0020); g.ReleaseHdc(dc); Native.ReleaseDC(IntPtr.Zero, s);
                    }
                }
                double k = Math.Min(1, Math.Min(maxW / (double)b.Width, maxH / (double)b.Height)); int tw = Math.Max(1, (int)(b.Width * k)), th = Math.Max(1, (int)(b.Height * k));
                using (Bitmap t = new Bitmap(tw, th, PixelFormat.Format24bppRgb))
                {
                    using (Graphics g = Graphics.FromImage(t)) { g.InterpolationMode = InterpolationMode.HighQualityBilinear; g.PixelOffsetMode = PixelOffsetMode.Half; g.DrawImage(full, new Rectangle(0, 0, tw, th), new Rectangle(b.Left - f.Left, b.Top - f.Top, b.Width, b.Height), GraphicsUnit.Pixel); }
                    MemoryStream m = new MemoryStream();
                    using (EncoderParameters q = new EncoderParameters(1))
                    {
                        q.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 88L);
                        foreach (ImageCodecInfo c in ImageCodecInfo.GetImageEncoders()) if (c.FormatID == ImageFormat.Jpeg.Guid) { t.Save(m, c, q); return m.ToArray(); }
                    }
                    t.Save(m, ImageFormat.Png); return m.ToArray();
                }
            }
        }
        public static bool OnTop(IntPtr h)
        {
            Rectangle b = WindowShare.Bounds(h); int n = 0;      // the order can change under us, so don't walk for ever
            for (IntPtr x = Native.GetWindow(h, 3); x != IntPtr.Zero && n++ < 500; x = Native.GetWindow(x, 3)) if (Native.IsWindowVisible(x) && !Native.IsIconic(x) && WindowShare.Bounds(x).IntersectsWith(b) && WindowShare.Title(x) != "") return false;
            return true;
        }
        static bool Black(Bitmap b) { for (int y = 1; y < 12; y++) for (int x = 1; x < 12; x++) if ((b.GetPixel(b.Width * x / 12, b.Height * y / 12).ToArgb() & 0xFFFFFF) != 0) return false; return true; }
    }
}
