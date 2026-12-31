// How far behind is a window from a distant PC? Two DeskFlips with a pretend internet between them: a delay each way, and a limited speed.
// A program draws a window being dragged about, with the time in black and white squares in its corner. The other end reads the time back.
//   FarTest            measures
//   FarTest content    is that program
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Windows.Forms;

namespace DeskFlip
{
    static unsafe class FarTest
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr h, uint a);
        const int W = 1600, H = 1000, Q = 16;
        static uint Now { get { return (uint)(Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency); } }

        class Content : Form
        {
            readonly Bitmap back = new Bitmap(W, H, PixelFormat.Format32bppRgb), win = new Bitmap(760, 520, PixelFormat.Format32bppRgb), frame = new Bitmap(W, H, PixelFormat.Format32bppRgb); public bool Moving; int began, paints;
            public Content()
            {
                Text = "far content"; FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.Manual; Bounds = new Rectangle(0, 0, W, H); SetStyle(ControlStyles.Opaque | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
                Page(back, Color.FromArgb(24, 26, 32), Color.Gainsboro, 1); Page(win, Color.White, Color.FromArgb(40, 40, 60), 2);
                System.Windows.Forms.Timer t = new System.Windows.Forms.Timer(); t.Interval = 15; t.Tick += delegate { string f = Path.Combine(Path.GetTempPath(), "far.moving"); bool m = File.Exists(f); if (m && !Moving) began = Environment.TickCount; if (!m && Moving) File.WriteAllText(f + ".n", paints.ToString()); if (m && !Moving) paints = 0; if (m || m != Moving) { Moving = m; Invalidate(); } }; t.Start();
            }
            // Words, buttons and a photo-like patch, as a real window has.
            static void Page(Bitmap b, Color paper, Color ink, int seed)
            {
                Random r = new Random(seed); using (Graphics g = Graphics.FromImage(b)) using (Font f = new Font("Segoe UI", 10)) using (SolidBrush k = new SolidBrush(ink))
                {
                    g.Clear(paper); for (int y = 40; y < b.Height - 20; y += 19) { string s = ""; while (s.Length < b.Width / 9) { int n = r.Next(2, 9); for (int i = 0; i < n; i++) s += (char)('a' + r.Next(26)); s += " "; } g.DrawString(s, f, k, 14, y); }
                    using (System.Drawing.Drawing2D.LinearGradientBrush q = new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0, 0, 260, 180), Color.OrangeRed, Color.MidnightBlue, 40f)) g.FillRectangle(q, b.Width - 300, 60, 260, 180); g.FillRectangle(Brushes.SteelBlue, 0, 0, b.Width, 30);
                    for (int i = 0; i < 6000; i++) b.SetPixel(b.Width - 300 + r.Next(260), 60 + r.Next(180), Color.FromArgb(r.Next(256), r.Next(256), r.Next(256)));
                }
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                paints++;
                double a = Moving ? unchecked(Environment.TickCount - began) / 700.0 : 0; int x = 420 + (int)(380 * Math.Sin(a)), y = 240 + (int)(170 * Math.Sin(a * 1.37));
                using (Graphics g = Graphics.FromImage(frame)) { g.DrawImageUnscaled(back, 0, 0); g.DrawImageUnscaled(win, x, y); uint n = Now; for (int i = 0; i < 32; i++) g.FillRectangle((n >> i & 1) != 0 ? Brushes.White : Brushes.Black, i * Q, 0, Q, Q); }
                e.Graphics.DrawImageUnscaled(frame, 0, 0);
            }
        }

        // Everything one way shares one road. What doesn't fit waits in the router, up to a point.
        class Road { readonly double bps; readonly int delay; double free; readonly object gate = new object(); public Road(double b, int d) { bps = b; delay = d; } public double Leave(int n) { lock (gate) { double now = Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency; free = Math.Max(free, now) + n * 8000.0 / bps; return free + delay; } } public double Waiting { get { lock (gate) return free - Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency; } } }
        static Road up, down; static long carried;
        static void Pump(Socket a, Socket b, bool upward)
        {
            Queue<KeyValuePair<double, byte[]>> q = new Queue<KeyValuePair<double, byte[]>>(); bool over = false;
            Thread w = new Thread(delegate() { try { while (true) { KeyValuePair<double, byte[]> k; lock (q) { while (q.Count == 0) { if (over) return; Monitor.Wait(q); } k = q.Dequeue(); } while (true) { double left = k.Key - Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency; if (left <= 0) break; if (left > 2) Thread.Sleep(1); else Thread.Yield(); } b.Send(k.Value); } } catch { } finally { try { a.Close(); b.Close(); } catch { } } }); w.IsBackground = true; w.Start();
            byte[] buf = new byte[4096]; try { while (true) { Road r = upward ? up : down; while (r.Waiting > 400) Thread.Sleep(2); int n = a.Receive(buf); if (n <= 0) break; if (upward) carried += n; byte[] c = new byte[n]; Buffer.BlockCopy(buf, 0, c, 0, n); lock (q) { q.Enqueue(new KeyValuePair<double, byte[]>(r.Leave(n + 60), c)); Monitor.Pulse(q); } } } catch { } lock (q) { over = true; Monitor.Pulse(q); }
        }
        static void Proxy(int from, int to)
        {
            TcpListener l = new TcpListener(IPAddress.Loopback, from); l.Start();
            Thread t = new Thread(delegate() { while (true) { Socket a = l.AcceptSocket(); Socket b = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp); b.Connect(IPAddress.Loopback, to); a.NoDelay = b.NoDelay = true; a.ReceiveBufferSize = 65536; new Thread(delegate() { Pump(a, b, true); }) { IsBackground = true }.Start(); new Thread(delegate() { Pump(b, a, false); }) { IsBackground = true }.Start(); } }); t.IsBackground = true; t.Start();
        }
        static Config Pc(string n, int port) { Config c = new Config(); c.Name = n; c.Port = port; c.PairingCode = "TESTSTESTSTESTSTESTS"; c.IdentityKey = Identity.Create(2048); c.UseTailscale = false; return c; }
        static void Know(Config a, Config b) { Friend f = new Friend(); f.Name = b.Name; a.Friends[Identity.Id(Identity.Public(b.IdentityKey))] = f; }

        [STAThread]
        static int Main(string[] a)
        {
            Native.MakeDpiAware(); if (a.Length > 0 && a[0] == "content") { Application.Run(new Content()); return 0; }
            string flag = Path.Combine(Path.GetTempPath(), "far.moving"); File.Delete(flag); Process c = Process.Start(new ProcessStartInfo(Application.ExecutablePath, "content") { UseShellExecute = false }); int bad = 0;
            Form ui = new Form(); IntPtr h0 = ui.Handle; Action<Action> on = delegate(Action x) { try { ui.BeginInvoke(x); } catch { } };
            Thread t = new Thread(delegate() { try { bad = Run(on, flag, c, a.Length > 0 && a[0] == "strict"); } catch (Exception e) { Console.WriteLine("FAIL " + e); bad = 1; } try { c.Kill(); } catch { } Environment.Exit(bad); }); t.IsBackground = true; t.Start(); Application.Run(); return bad;
        }
        // Each step on its own, for screens as big as they come, shown on a monitor of another size.
        static void Steps(int w, int h, int tw, int th)
        {
            uint* a = (uint*)System.Runtime.InteropServices.Marshal.AllocHGlobal(w * h * 4), b = (uint*)System.Runtime.InteropServices.Marshal.AllocHGlobal(w * h * 4), v = (uint*)System.Runtime.InteropServices.Marshal.AllocHGlobal(tw * th * 4); Random r = new Random(1); for (int i = 0; i < w * h; i++) a[i] = (uint)((i % w / 40 ^ i / w / 30) * 0x10305 + (i / 97 % 5 == 0 ? r.Next(255) : 0));
            Filmer f = new Filmer(new Rectangle(0, 0, w, h), 20000000); Projector q = new Projector(); byte[] marks = new byte[((w + 63) / 64 * ((h + 31) / 32) + 7) / 8]; for (int i = 0; i < marks.Length; i++) marks[i] = 255; double e = 0, d = 0, s = 0; int n = 0;
            for (int k = 0; k < 30; k++) { for (int y = h / 4; y < h / 2; y++) Pixels.Move((byte*)(a + (long)(y - h / 4) * w), (byte*)(a + (long)y * w + k * 3), (w - 100) * 4); Stopwatch t = Stopwatch.StartNew(); byte[] x = f.Frame(a, w); double t1 = t.Elapsed.TotalMilliseconds; if (x == null || !q.Show(x, b, w, new Rectangle(0, 0, w, h), marks)) continue; double t2 = t.Elapsed.TotalMilliseconds; Pixels.Fit(b, w, h, v, tw, th, 0, 0, tw, th); if (k < 5) continue; e += t1; d += t2 - t1; s += t.Elapsed.TotalMilliseconds - t2; n++; }
            f.End(); q.End(); double old = 0; using (Bitmap x = new Bitmap(w, h, w * 4, PixelFormat.Format32bppRgb, (IntPtr)b)) using (Bitmap y = new Bitmap(tw, th, PixelFormat.Format32bppRgb)) using (Graphics g = Graphics.FromImage(y)) { g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear; Stopwatch t = Stopwatch.StartNew(); for (int k = 0; k < 3; k++) g.DrawImage(x, new Rectangle(0, 0, tw, th), new Rectangle(0, 0, w, h), GraphicsUnit.Pixel); old = t.Elapsed.TotalMilliseconds / 3; }
            Console.WriteLine("     " + w + "x" + h + " on " + tw + "x" + th + ": pack " + (e / n).ToString("0") + " ms, unpack " + (d / n).ToString("0") + " ms, fit " + (s / n).ToString("0") + " ms (it was " + old.ToString("0") + ")"); System.Runtime.InteropServices.Marshal.FreeHGlobal((IntPtr)a); System.Runtime.InteropServices.Marshal.FreeHGlobal((IntPtr)b); System.Runtime.InteropServices.Marshal.FreeHGlobal((IntPtr)v);
        }
        static void Screen_()
        {
            Rectangle r = Screen.PrimaryScreen.Bounds; uint* to = (uint*)System.Runtime.InteropServices.Marshal.AllocHGlobal(r.Width * r.Height * 4); Grabber g = new Grabber(); bool ok = g.Take(r, to, r.Width); double ms = 0; int n = 0; Stopwatch t = new Stopwatch(); for (int i = 0; i < 40 && ok; i++) { t.Restart(); if (!g.Take(r, to, r.Width)) break; if (!g.Still) { ms += t.Elapsed.TotalMilliseconds; n++; } }
            string s = ok ? "the graphics card's copy took " + (n == 0 ? "no time, nothing changed" : (ms / n).ToString("0.0") + " ms, " + n + " times") : "no graphics card copy here"; if (ok) using (Bitmap b = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppRgb)) using (Graphics q = Graphics.FromImage(b)) { t.Restart(); q.CopyFromScreen(r.Location, Point.Empty, r.Size); s += ", the old way " + t.Elapsed.TotalMilliseconds.ToString("0.0") + " ms"; int same = 0, all = 0; for (int y = 40; y < r.Height - 60; y += 37) for (int x = 5; x < r.Width; x += 41) { all++; if (((uint)b.GetPixel(x, y).ToArgb() & 0xFFFFFF) == (to[y * r.Width + x] & 0xFFFFFF)) same++; } s += ", " + same * 100 / all + "% the same picture"; }
            Console.WriteLine("     " + r.Width + "x" + r.Height + ": " + s); g.Close();
        }
        static uint Read(Portal p) { uint n = 0; for (int i = 0; i < 32; i++) if ((p.At(i * Q + Q / 2, Q / 2) >> 8 & 255) > 127) n |= 1u << i; return n; }
        static int Run(Action<Action> on, string flag, Process c, bool strict)
        {
            for (int i = 0; i < 100 && c.MainWindowHandle == IntPtr.Zero; i++) { Thread.Sleep(100); c.Refresh(); } IntPtr h = c.MainWindowHandle; Native.SetWindowPos(h, IntPtr.Zero, 0, 0, W, H, 0x40); Native.SetWindowPos(h, new IntPtr(-1), 0, 0, 0, 0, 0x43); bool video = Projector.Works(); Console.WriteLine("     video " + (video ? "works here" : "isn't available: " + Projector.Why)); Screen_(); if (video) { Steps(3840, 2160, 2560, 1440); Steps(3840, 2160, 1920, 1080); Steps(5120, 1440, 1920, 540); Steps(7680, 2160, 3840, 1080); }
            Config.Dir = Path.Combine(Path.GetTempPath(), "DeskFlipFar"); Directory.CreateDirectory(Config.Dir); int bad = 0, port = 47900;
            foreach (int[] net in new int[][] { new int[] { 4, 40, 60, 90, 1 }, new int[] { 30, 50, 80, 120, 1 }, new int[] { 60, 20, 100, 150, 1 }, new int[] { 90, 6, 170, 260, 1 }, new int[] { 4, 40, 130, 180, 0 } })
            {
                up = new Road(net[1] * 1e6, net[0] / 2); down = new Road(net[1] * 1e6, net[0] / 2); Config x = Pc("Far", port), y = Pc("Here", port + 1); Proxy(port + 2, port); Proxy(port + 3, port + 1); Know(x, y); Know(y, x); y.Peers.Add("127.0.0.1:" + (port + 2));
                Engine ex = new Engine(x, Program.MakeMonitors()), ey = new Engine(y, Program.MakeMonitors()); ex.Windows = new WindowShare(ex); ey.Portals = new PortalHost(ey, on); ex.Set(PcState.Video, video); ey.Set(PcState.Video, video); ex.Set(PcState.Parts, true); ey.Set(PcState.Parts, true);
                ex.Start(); ey.Start(); Peer p = null; for (int i = 0; i < 300 && p == null; i++) { Thread.Sleep(50); p = ex.Net.Find("Here"); } if (p == null) { Console.WriteLine("FAIL they didn't meet"); return 1; } p.Port = port + 3; p.Distant = true; Thread.Sleep(700);
                IntPtr what = net[4] == 1 ? new IntPtr(-1) : h; uint t0 = Now; ex.Windows.Lend(what, "Here", new Put(), false, 0, 0); Portal w = null; for (int i = 0; i < 400 && w == null; i++) { Thread.Sleep(10); w = ey.Portals.Get(PortalHost.Key("Far", what.ToInt64())); } if (w == null) { Console.WriteLine("FAIL no window"); return 1; } Portal seen_ = w; on(delegate { SetWindowDisplayAffinity(seen_.Hwnd, 0x11); });      // the same desktop shows both ends here, and this one mustn't be in the picture
                while ((w.At(W - 40, 20) & 0xFFFFFF) != 0x4682B4 && Now - t0 < 15000) Thread.Sleep(5); uint opened = Now - t0; if (opened > 14000) Console.WriteLine("     never sharp: " + (w.At(W - 40, 20) & 0xFFFFFF).ToString("X6")); Thread.Sleep(3500);
                carried = 0; List<int> start = new List<int>(), lag = new List<int>(); int frames = 0; uint seen = Read(w), began = Now; File.WriteAllText(flag, ""); uint firstAt = 0;
                while (Now - began < 9000) { uint r = Read(w), n = Now; if (r != seen && n - r < 20000) { seen = r; if (r >= began) { if (firstAt == 0) firstAt = n - began; frames++; } } if (firstAt != 0) (n - began < 1500 ? start : lag).Add((int)(n - seen)); Thread.Sleep(4); }
                Peer far = ey.Net.Find("Far"); if (far == null || far.Trip < net[0] * .7) { bad++; Console.WriteLine("FAIL no idea how far away it is"); } else Console.WriteLine("     says it's " + far.Way + " away"); File.Delete(flag); double used = carried * 8 / 9e6; Thread.Sleep(6000); string drew = "?"; try { drew = (int.Parse(File.ReadAllText(flag + ".n")) / 9).ToString(); } catch { } start.Sort(); lag.Sort(); int m0 = start.Count == 0 ? 9999 : start[start.Count / 2], m = lag.Count == 0 ? 9999 : lag[lag.Count / 2], m95 = lag.Count == 0 ? 9999 : lag[lag.Count * 95 / 100];
                bool ok = m <= net[2] && m95 <= net[3]; if (!ok) bad++; Console.WriteLine((ok ? "ok   " : strict ? "FAIL " : "slow ") + (net[4] == 1 ? "screen, " : "window, ") + net[0] + " ms away at " + net[1] + " Mbit/s: opens in " + opened + " ms; dragging starts showing after " + firstAt + " ms, is " + m0 + " ms behind at first, then " + m + " (worst " + m95 + "), " + (frames / 9.0).ToString("0") + " of " + drew + " pictures a second, using " + used.ToString("0.0") + " Mbit/s");
                ex.Windows.Stop(); ex.Net.Stop(); ey.Net.Stop(); Thread.Sleep(800); port += 10;
            }
            Console.WriteLine(bad == 0 ? "Distance works" : strict ? "FAIL" : "slow"); return strict ? bad : 0;
        }
    }
}
