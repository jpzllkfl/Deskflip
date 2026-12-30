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
        const int W = 1600, H = 1000, Q = 16;
        static uint Now { get { return (uint)(Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency); } }

        class Content : Form
        {
            readonly Bitmap back = new Bitmap(W, H, PixelFormat.Format32bppRgb), win = new Bitmap(760, 520, PixelFormat.Format32bppRgb), frame = new Bitmap(W, H, PixelFormat.Format32bppRgb); public bool Moving; int began;
            public Content()
            {
                Text = "far content"; FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.Manual; Bounds = new Rectangle(0, 0, W, H); SetStyle(ControlStyles.Opaque | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
                Page(back, Color.FromArgb(24, 26, 32), Color.Gainsboro, 1); Page(win, Color.White, Color.FromArgb(40, 40, 60), 2);
                System.Windows.Forms.Timer t = new System.Windows.Forms.Timer(); t.Interval = 15; t.Tick += delegate { string f = Path.Combine(Path.GetTempPath(), "far.moving"); bool m = File.Exists(f); if (m && !Moving) began = Environment.TickCount; if (m || m != Moving) { Moving = m; Invalidate(); } }; t.Start();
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
        static uint Read(Portal p) { uint n = 0; for (int i = 0; i < 32; i++) if ((p.At(i * Q + Q / 2, Q / 2) >> 8 & 255) > 127) n |= 1u << i; return n; }
        static int Run(Action<Action> on, string flag, Process c, bool strict)
        {
            for (int i = 0; i < 100 && c.MainWindowHandle == IntPtr.Zero; i++) { Thread.Sleep(100); c.Refresh(); } IntPtr h = c.MainWindowHandle; Native.SetWindowPos(h, IntPtr.Zero, 0, 0, W, H, 0x40); bool video = Projector.Works(); Console.WriteLine("     video " + (video ? "works here" : "isn't available: " + Projector.Why));
            Config.Dir = Path.Combine(Path.GetTempPath(), "DeskFlipFar"); Directory.CreateDirectory(Config.Dir); int bad = 0, port = 47900;
            foreach (int[] net in new int[][] { new int[] { 30, 50, 100, 140 }, new int[] { 60, 20, 140, 190 }, new int[] { 90, 6, 230, 330 } })
            {
                up = new Road(net[1] * 1e6, net[0] / 2); down = new Road(net[1] * 1e6, net[0] / 2); Config x = Pc("Far", port), y = Pc("Here", port + 1); Proxy(port + 2, port); Proxy(port + 3, port + 1); Know(x, y); Know(y, x); y.Peers.Add("127.0.0.1:" + (port + 2));
                Engine ex = new Engine(x, Program.MakeMonitors()), ey = new Engine(y, Program.MakeMonitors()); ex.Windows = new WindowShare(ex); ey.Portals = new PortalHost(ey, on); ex.Set(PcState.Video, video); ey.Set(PcState.Video, video); ey.Set(1024, true);
                ex.Start(); ey.Start(); Peer p = null; for (int i = 0; i < 300 && p == null; i++) { Thread.Sleep(50); p = ex.Net.Find("Here"); } if (p == null) { Console.WriteLine("FAIL they didn't meet"); return 1; } p.Port = port + 3; p.Distant = true; Thread.Sleep(700);
                uint t0 = Now; ex.Windows.Lend(h, "Here", new Put(), false, 0, 0); Portal w = null; for (int i = 0; i < 400 && w == null; i++) { Thread.Sleep(10); w = ey.Portals.Get(PortalHost.Key("Far", h.ToInt64())); } if (w == null) { Console.WriteLine("FAIL no window"); return 1; }
                while ((w.At(W - 40, 20) & 0xFFFFFF) != 0x4682B4 && Now - t0 < 15000) Thread.Sleep(5); uint opened = Now - t0; Thread.Sleep(3500);
                carried = 0; List<int> start = new List<int>(), lag = new List<int>(); int frames = 0; uint seen = Read(w), began = Now; File.WriteAllText(flag, ""); uint firstAt = 0;
                while (Now - began < 9000) { uint r = Read(w), n = Now; if (r != seen && n - r < 20000) { seen = r; if (r >= began) { if (firstAt == 0) firstAt = n - began; frames++; } } if (firstAt != 0) (n - began < 1500 ? start : lag).Add((int)(n - seen)); Thread.Sleep(4); }
                File.Delete(flag); double used = carried * 8 / 9e6; uint stop = Now; Thread.Sleep(6000); start.Sort(); lag.Sort(); int m0 = start.Count == 0 ? 9999 : start[start.Count / 2], m = lag.Count == 0 ? 9999 : lag[lag.Count / 2], m95 = lag.Count == 0 ? 9999 : lag[lag.Count * 95 / 100];
                bool ok = m <= net[2] && m95 <= net[3]; if (!ok) bad++; Console.WriteLine((ok ? "ok   " : strict ? "FAIL " : "slow ") + net[0] + " ms away at " + net[1] + " Mbit/s: opens in " + opened + " ms; dragging starts showing after " + firstAt + " ms, is " + m0 + " ms behind at first, then " + m + " (worst " + m95 + "), " + (frames / 9.0).ToString("0") + " pictures a second, using " + used.ToString("0.0") + " Mbit/s");
                ex.Windows.Stop(); ex.Net.Stop(); ey.Net.Stop(); Thread.Sleep(800); port += 10;
            }
            Console.WriteLine(bad == 0 ? "Distance works" : strict ? "FAIL" : "slow"); return strict ? bad : 0;
        }
    }
}
