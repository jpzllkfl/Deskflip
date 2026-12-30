// When a monitor switches to another PC, Windows may think it was unplugged. It then squeezes every window onto what's left, or into a small
// made-up screen, and doesn't always put them back. So DeskFlip remembers where each window was for every set of screens this PC has had,
// and puts them back when that set returns.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;

namespace DeskFlip
{
    partial class WindowShare
    {
        readonly Dictionary<string, List<Kept>> desks = new Dictionary<string, List<Kept>>(); string desk = ""; int deskAt = Environment.TickCount, passes = 2;

        // The screens that are showing this PC. Empty if none is.
        static string Desk(Layout l) { StringBuilder s = new StringBuilder(); if (l.OwnAny || l.Owners.Length == 0) for (int i = 0; i < l.Rects.Length; i++) if (l.Mine(l.SlotOf[i])) { Rectangle r = l.Rects[i]; s.Append(r.X + "," + r.Y + "," + r.Width + "," + r.Height + ";"); } return s.ToString(); }
        static bool Moved(Kept k) { Native.WINDOWPLACEMENT p = Placement(k.H); if (p.showCmd != k.P.showCmd) return true; if (p.showCmd == 2) return p.normal.Left != k.P.normal.Left || p.normal.Top != k.P.normal.Top || p.normal.Right != k.P.normal.Right || p.normal.Bottom != k.P.normal.Bottom; Native.RECT r; Native.GetWindowRect(k.H, out r); return r.Left != k.R.Left || r.Top != k.R.Top || r.Right != k.R.Right || r.Bottom != k.R.Bottom; }
        bool Unchanged(Layout l) { List<Mon> m = eng.Monitors.List(); if (m.Count != l.Rects.Length) return false; for (int i = 0; i < m.Count; i++) if (m[i].Bounds != l.Rects[i]) return false; return true; }

        void Remember(Layout l) { lock (desks) Remember_(l); }
        void Remember_(Layout l)
        {
            string now = Desk(l); int t = Environment.TickCount; if (now != desk) { desk = now; deskAt = t; passes = 0; return; } if (now == "") return;
            int calm = unchecked(t - deskAt); List<Kept> was; desks.TryGetValue(now, out was);
            // The monitors come back one by one and Windows moves things itself for a moment, so once soon and once after that.
            if (passes < 2) { if (calm < (passes == 0 ? 1200 : 3500) || Injector.AnyButton || MovingWindow() != IntPtr.Zero || !Unchanged(l)) return; passes++; if (was != null && before == null) PutAllBack(was, passes == 2); return; }
            if (calm < 5000 || before != null || !Unchanged(l)) return;

            List<Kept> list = new List<Kept>(); Dictionary<IntPtr, Kept> old = new Dictionary<IntPtr, Kept>(); if (was != null) foreach (Kept k in was) old[k.H] = k;
            Native.EnumWindows(delegate(IntPtr h, IntPtr z)
            {
                Pin p; bool lent; lock (gate) lent = pins.TryGetValue(h, out p); Kept k; if (lent) { if (old.TryGetValue(h, out k)) list.Add(k); return true; } if (!IsApp(h)) return true;
                k = new Kept(); k.H = h; k.P = Placement(h); Native.GetWindowRect(h, out k.R); list.Add(k); return true;
            }, IntPtr.Zero);
            if (!Unchanged(l) || Desk(eng.CurrentLayout) != now) return;      // the screens went while looking, so these may be the squeezed places
            // What you move yourself stays where you put it, also once the other screens are back.
            if (was != null && Engine.IdleSeconds(eng.InputHook) < 3) { IntPtr top = Native.GetForegroundWindow(); Kept q; if (old.TryGetValue(top, out q)) { Kept n = list.Find(delegate(Kept k) { return k.H == top; }); if (n != null && (n.P.showCmd != q.P.showCmd || n.R.Left != q.R.Left || n.R.Top != q.R.Top || n.R.Right != q.R.Right || n.R.Bottom != q.R.Bottom)) foreach (KeyValuePair<string, List<Kept>> d in desks) if (d.Key != now) d.Value.RemoveAll(delegate(Kept k) { return k.H == top; }); } }
            if (was == null && desks.Count > 12) desks.Clear(); desks[now] = list;
        }
    }
}
