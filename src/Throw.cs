// Let go of a window while it's still moving fast, and it flies to the next screen that way, whichever PC that screen is showing.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;

namespace DeskFlip
{
    partial class WindowShare
    {
        struct Seen { public double At; public int X, Y; }
        // Screens a second. An ordinary move slows down before you let go, so this has to be a flick. Screens are wider than they're tall, so up and down asks for more.
        const double Fast = 1.5, FastUp = 2;
        void Throws()
        {
            Stopwatch w = Stopwatch.StartNew(); while (true)
            {
                Thread.Sleep(40); if (!eng.Cfg.Throw || !eng.Cfg.ShareWindows) { Thread.Sleep(500); continue; } IntPtr h = MovingWindow(); if (h == IntPtr.Zero) continue;
                try
                {
                    Native.WINDOWPLACEMENT was = Placement(h); Native.RECT from; Native.GetWindowRect(h, out from); Size size = Bounds(h).Size; bool resized = false; List<Seen> path = new List<Seen>(); double up = -1;
                    while (up < 0)
                    {
                        Native.POINT c; Native.GetCursorPos(out c); Seen s; s.At = w.Elapsed.TotalSeconds; s.X = c.X; s.Y = c.Y; path.Add(s); while (path.Count > 2 && s.At - path[0].At > .1) path.RemoveAt(0);
                        if (MovingWindow() != h) up = s.At; else { Thread.Sleep(6); Size now = Bounds(h).Size; if (Math.Abs(now.Width - size.Width) > 2 && Math.Abs(now.Height - size.Height) > 2) size = now; else if (now != size) resized = true; }
                    }
                    // Esc puts it back, and at the gap it has already gone across in your hand.
                    if (resized || eng.Crossing || (eng.Direct ? eng.StillHeld() : Injector.AnyButton) || Native.GetAsyncKeyState(0x1B) < 0) continue; if (path.Count < 3) continue;
                    Seen a = path[0], b = path[path.Count - 1]; double t = b.At - a.At; if (t < .02) continue; Throw(h, b.X, b.Y, (b.X - a.X) / t, (b.Y - a.Y) / t, was, from);
                }
                catch (Exception e) { Log.Write("Throwing: " + e.Message); }
            }
        }
        void Throw(IntPtr h, int x, int y, double vx, double vy, Native.WINDOWPLACEMENT was, Native.RECT from)
        {
            Layout l = eng.CurrentLayout; int i = l.IndexAt(x, y); if (i < 0 || l.SlotOf[i] < 0) return; Rectangle m = l.Rects[i]; bool across = Math.Abs(vx) > Math.Abs(vy); if ((across ? Math.Abs(vx) / m.Width : Math.Abs(vy) / m.Height * Fast / FastUp) < Fast) return;
            int to = l.Toward(l.SlotOf[i], vx, vy); if (to < 0) return; string pc = l.Owners[to]; Portal p = eng.Portals == null ? null : eng.Portals.Of(h); if (p != null ? p.Popup || p.Screen_ : !IsApp(h)) return; if (!l.Mine(to) && eng.Net.Find(pc) == null) return;
            Rectangle b = Bounds(h); Put put = new Put(); put.Slot = to; Point c = Center(b); put.X = Part((c.X - m.Left) / (float)m.Width); put.Y = Part((c.Y - m.Top) / (float)m.Height); Log.Write("Threw a window to " + eng.ScreenName(to));
            if (l.Mine(to))
            {
                Rectangle on = put.On(l, b.Size); if (on.IsEmpty) return; Native.RECT f; Native.GetWindowRect(h, out f); int dx = on.Left - b.Left, dy = on.Top - b.Top; Glide(h, f, dx, dy, 170, true); return;
            }
            // It keeps going until it's off the edge, and arrives on the other PC.
            Native.RECT r; Native.GetWindowRect(h, out r); double k = across ? (vx > 0 ? m.Right - b.Left : b.Right - m.Left) / Math.Abs(vx) : (vy > 0 ? m.Bottom - b.Top : b.Bottom - m.Top) / Math.Abs(vy); k = Math.Min(k, .5); Glide(h, r, (int)(vx * k), (int)(vy * k), 110, false);
            if (p != null) { eng.Command(p.From.Name, Msg.PutWin, delegate(BinaryWriter o) { o.Write(p.Id); o.Write(pc); put.Write(o); }); return; }
            Lend(h, pc, put, false, 0, 0); lock (gate) { Pin pin; if (pins.TryGetValue(h, out pin)) { pin.Was = was; pin.At = from; } }      // back home later means where it stood before you picked it up
        }
        static float Part(float v) { return Math.Max(.05f, Math.Min(.95f, v)); }
        // Quick at first, then settling. Moves and nothing else, so the window never redraws at another size.
        static void Glide(IntPtr h, Native.RECT from, int dx, int dy, int ms, bool settle)
        {
            Stopwatch w = Stopwatch.StartNew(); double t; do { t = Math.Min(1, w.ElapsedMilliseconds / (double)ms); double e = settle ? 1 - Math.Pow(1 - t, 3) : t; Native.SetWindowPos(h, IntPtr.Zero, from.Left + (int)Math.Round(dx * e), from.Top + (int)Math.Round(dy * e), 0, 0, 0x4000 | 0x10 | 4 | 1); if (t < 1) Thread.Sleep(8); } while (t < 1);
        }
    }
}
