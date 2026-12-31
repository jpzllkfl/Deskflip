// When a monitor switches to another PC, Windows may think it was unplugged. It then squeezes every window onto what's left, or into a small
// made-up screen, and doesn't always put them back. So DeskFlip remembers where each window was for every set of screens this PC has had,
// and puts them back when that set returns. Two screens and one screen each keep their own arrangement: tidying one never changes the other.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.Threading;

namespace DeskFlip
{
    partial class WindowShare
    {
        // Without Windows' own slide and grow for each of them, a dozen windows change places at once rather than one after another.
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SystemParametersInfo(int what, int n, int[] a, int f);
        static void AtOnce(Action a)
        {
            int[] was = { 8, 0 }, off = { 8, 0 }; bool on = SystemParametersInfo(0x48, 8, was, 0) && was[1] != 0; if (on) SystemParametersInfo(0x49, 8, off, 0);
            try { a(); } finally { if (on) { Thread.Sleep(30); SystemParametersInfo(0x49, 8, was, 0); } }
        }
        readonly Dictionary<string, List<Kept>> desks = new Dictionary<string, List<Kept>>(); string desk = ""; int deskAt = Environment.TickCount, passes = 2; Rectangle[] stood = new Rectangle[0]; bool plain;      // plain: the monitors never left, only whose they are

        // The screens that are showing this PC. Empty if none is.
        static string Desk(Layout l) { StringBuilder s = new StringBuilder(); if (l.OwnAny || l.Owners.Length == 0) for (int i = 0; i < l.Rects.Length; i++) if (l.Mine(l.SlotOf[i])) { Rectangle r = l.Rects[i]; s.Append(r.X + "," + r.Y + "," + r.Width + "," + r.Height + ";"); } return s.ToString(); }
        static bool Moved(Kept k) { Native.WINDOWPLACEMENT p = Placement(k.H); if (p.showCmd != k.P.showCmd) return true; if (p.showCmd == 2) return p.normal.Left != k.P.normal.Left || p.normal.Top != k.P.normal.Top || p.normal.Right != k.P.normal.Right || p.normal.Bottom != k.P.normal.Bottom; Native.RECT r; Native.GetWindowRect(k.H, out r); return r.Left != k.R.Left || r.Top != k.R.Top || r.Right != k.R.Right || r.Bottom != k.R.Bottom; }
        bool Unchanged(Layout l)
        {
            if (eng.Monitors is DdcMonitors) { List<Rectangle> r = DdcMonitors.Places(); if (r.Count != l.Rects.Length) return false; foreach (Rectangle x in l.Rects) if (!r.Contains(x)) return false; return true; }
            List<Mon> m = eng.Monitors.List(); if (m.Count != l.Rects.Length) return false; for (int i = 0; i < m.Count; i++) if (m[i].Bounds != l.Rects[i]) return false; return true; }

        // Windows lent to a PC that has left the monitors come home, and go out again when this set of screens is back.
        readonly Dictionary<string, Dictionary<IntPtr, string>> out_ = new Dictionary<string, Dictionary<IntPtr, string>>();
        void Lent(Layout l, string now)
        {
            List<IntPtr> back = new List<IntPtr>(); lock (gate) foreach (KeyValuePair<IntPtr, Pin> k in pins) if (!l.Shows(k.Value.To) && !eng.IsFar(k.Value.To)) back.Add(k.Key);
            foreach (IntPtr h in back) { Pin p; lock (gate) if (!pins.TryGetValue(h, out p)) continue; Forget(h); if (IsScreen(h) || !Native.IsWindow(h)) continue; Kept k = new Kept(); k.H = h; k.P = p.Was; k.R = p.At; PutAllBack(new List<Kept> { k }, false); }
            Dictionary<IntPtr, string> go; if (out_.TryGetValue(now, out go)) foreach (KeyValuePair<IntPtr, string> k in go) if (l.Shows(k.Value) && Ours(k.Key) && eng.Net.Find(k.Value) != null) { bool lent; lock (gate) lent = pins.ContainsKey(k.Key); if (!lent) { IntPtr h = k.Key; string to = k.Value; Later.Do(delegate { Lend(h, to, new Put(), false, 0, 0); }); } }
        }

        void Remember(Layout l, bool note) { lock (desks) Remember_(l, note); }
        void Remember_(Layout l, bool note)
        {
            string now = Desk(l); int t = Environment.TickCount; if (now != desk) { bool same = l.Rects.Length == stood.Length; for (int i = 0; same && i < stood.Length; i++) same = stood[i] == l.Rects[i]; plain = same; stood = l.Rects; desk = now; deskAt = t; passes = 0; return; } stood = l.Rects; if (now == "") return;
            int calm = unchecked(t - deskAt); List<Kept> was; desks.TryGetValue(now, out was);
            // The monitors come back one by one and Windows moves things itself for a moment, so once soon and once after that.
            if (passes < 2) { if (calm < (passes == 0 ? plain ? 250 : 900 : 3000) || Injector.AnyButton || MovingWindow() != IntPtr.Zero || !Unchanged(l)) return; passes++; if (passes == 1) Lent(l, now); if (was != null && before == null) AtOnce(delegate { PutAllBack(was, passes == 2); }); return; }
            if (!note || calm < 4500 || before != null || !Unchanged(l)) return;

            List<Kept> list = new List<Kept>(); Dictionary<IntPtr, Kept> old = new Dictionary<IntPtr, Kept>(); if (was != null) foreach (Kept k in was) old[k.H] = k;
            Native.EnumWindows(delegate(IntPtr h, IntPtr z)
            {
                Pin p; bool lent; lock (gate) lent = pins.TryGetValue(h, out p); Kept k; if (lent) { if (old.TryGetValue(h, out k)) list.Add(k); return true; } if (!Ours(h)) return true;
                k = new Kept(); k.H = h; k.P = Placement(h); Native.GetWindowRect(h, out k.R); list.Add(k); return true;
            }, IntPtr.Zero);
            if (!Unchanged(l) || Desk(eng.CurrentLayout) != now) return;      // the screens went while looking, so these may be the squeezed places
            if (was == null && desks.Count > 12) desks.Clear(); desks[now] = list;
            Dictionary<IntPtr, string> gone = new Dictionary<IntPtr, string>(); lock (gate) foreach (KeyValuePair<IntPtr, Pin> k in pins) if (l.Shows(k.Value.To) && !IsScreen(k.Key)) gone[k.Key] = k.Value.To; out_[now] = gone;
        }
    }
}
