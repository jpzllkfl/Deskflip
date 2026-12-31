// Who's on which monitor, and what lies past a screen's edge. Shared by every version of DeskFlip.
using System;
using System.Collections.Generic;
using System.Drawing;

namespace DeskFlip
{
    class Slot
    {
        public string Serial = "";
        public int Code;            // 0 = leave this monitor alone
        public string Owner = "";
    }

    // Immutable snapshot, so the input hook can read it without locks.
    class Layout
    {
        public Rectangle[] Rects = new Rectangle[0];
        public int[] SlotOf = new int[0];           // -1 = not one of the shared monitors
        public string[] Owners = new string[0];
        public string Me = ""; public Rectangle[] Place = new Rectangle[0];

        public bool Mine(int slot) { return slot < 0 || slot >= Owners.Length || Same(Owners[slot], Me); }
        public static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
        public bool AnyForeign { get { foreach (string o in Owners) if (!Same(o, Me)) return true; return false; } }
        public bool OwnAny { get { foreach (string o in Owners) if (Same(o, Me)) return true; return false; } }

        // Shared monitor under a point, or -1.
        public int SlotAt(int x, int y) { int i = IndexAt(x, y); return i < 0 ? -1 : SlotOf[i]; }
        public int FirstForeign() { for (int s = 0; s < Owners.Length; s++) if (!Same(Owners[s], Me)) return s; return -1; }
        public bool Shows(string pc) { foreach (string o in Owners) if (Same(o, pc)) return true; return false; }
        public bool SameAs(Layout o)
        {
            if (o.Rects.Length != Rects.Length) return false;
            for (int i = 0; i < Rects.Length; i++) if (Rects[i] != o.Rects[i] || SlotOf[i] != o.SlotOf[i]) return false;
            return true;
        }
        public int IndexAt(int x, int y) { for (int i = 0; i < Rects.Length; i++) if (Rects[i].Contains(x, y)) return i; return -1; }
        public int RectOfSlot(int s) { for (int i = 0; i < SlotOf.Length; i++) if (SlotOf[i] == s) return i; return -1; }

        // The pointer is going from (fx,fy) to (x,y). True if that lands on a monitor showing another PC.
        public bool Crosses(int fx, int fy, int x, int y, out int slot, out double rx, out double ry)
        {
            slot = -1; rx = ry = 0;
            int from = IndexAt(fx, fy);
            if (from < 0 || !Mine(SlotOf[from])) return false;   // already lost; only an owned screen can be left
            int to = IndexAt(x, y);
            if (to >= 0)
            {
                if (Mine(SlotOf[to])) return false;
                Rectangle r = Rects[to];
                slot = SlotOf[to]; rx = (x - r.Left) / (double)r.Width; ry = (y - r.Top) / (double)r.Height;
                return true;
            }
            // Windows may have dropped the hidden monitor, so its neighbour's edge counts too.
            if (SlotOf[from] < 0) return false;
            Rectangle f = Rects[from];
            if (Place.Length == Owners.Length && !Place[SlotOf[from]].IsEmpty)
            {
                Rectangle was = Place[SlotOf[from]];
                for (int i = 0; i < Place.Length; i++)
                {
                    if (Mine(i) || RectOfSlot(i) >= 0) continue; Rectangle e = Place[i]; e.Offset(f.X - was.X, f.Y - was.Y); if (!e.Contains(x, y)) continue;
                    slot = i; rx = Math.Max(.002, Math.Min(.998, (x - e.Left) / (double)e.Width)); ry = Math.Max(.002, Math.Min(.998, (y - e.Top) / (double)e.Height)); return true;
                }
                return false;
            }
            int s = x < f.Left ? SlotOf[from] - 1 : x >= f.Right ? SlotOf[from] + 1 : -1;
            if (s < 0 || s >= Owners.Length || Mine(s) || RectOfSlot(s) >= 0) return false;
            slot = s; rx = x < f.Left ? 0.998 : 0.002;
            ry = Math.Max(0.0, Math.Min(0.999, (y - f.Top) / (double)f.Height));
            return true;
        }

        // The nearest screen that way, or -1. Within about 40 degrees, so a throw to the side never lands above.
        public int Toward(int from, double dx, double dy)
        {
            if (from < 0 || from >= Owners.Length) return -1; Rectangle[] at = new Rectangle[Owners.Length]; bool placed = Place.Length == Owners.Length; if (placed) foreach (Rectangle r in Place) placed &= !r.IsEmpty;
            for (int s = 0; s < at.Length; s++) if (placed) at[s] = Place[s]; else { int i = RectOfSlot(s), f = RectOfSlot(from); if (i >= 0) at[s] = Rects[i]; else if (f >= 0) { at[s] = Rects[f]; at[s].Offset((s - from) * Rects[f].Width, 0); } }
            int best = -1; double near = 0, v = Math.Sqrt(dx * dx + dy * dy); if (v == 0) return -1;
            for (int s = 0; s < at.Length; s++)
            {
                if (s == from || at[s].IsEmpty) continue; double cx = at[s].X + at[s].Width / 2.0 - at[from].X - at[from].Width / 2.0, cy = at[s].Y + at[s].Height / 2.0 - at[from].Y - at[from].Height / 2.0, d = Math.Sqrt(cx * cx + cy * cy);
                if (d == 0 || (cx * dx + cy * dy) / d / v < .766) continue; if (best < 0 || d < near) { best = s; near = d; }
            }
            return best;
        }

        public bool HomePoint(int slot, double rx, double ry, out Point p)
        {
            p = Point.Empty;
            int i = RectOfSlot(slot);
            if (i < 0) return false;
            Rectangle r = Rects[i];
            p = new Point(r.Left + Math.Max(2, Math.Min(r.Width - 3, (int)(rx * r.Width))), r.Top + Math.Max(2, Math.Min(r.Height - 3, (int)(ry * r.Height))));
            return true;
        }

        public bool IsVisible(int x, int y) { int i = IndexAt(x, y); return i >= 0 && Mine(SlotOf[i]); }
        public Rectangle[] MyRects()
        {
            List<Rectangle> l = new List<Rectangle>();
            for (int i = 0; i < Rects.Length; i++) if (Mine(SlotOf[i])) l.Add(Rects[i]);
            return l.ToArray();
        }

        public static int[] MatchSlots(List<Mon> mons, List<Slot> slots)
        {
            int[] r = new int[mons.Count];
            bool any = false;
            for (int i = 0; i < r.Length; i++)
            {
                r[i] = -1;
                if (mons[i].Serial == "") continue;
                int hits = 0, at = -1;
                for (int s = 0; s < slots.Count; s++) if (slots[s].Serial == mons[i].Serial) { hits++; at = s; }
                if (hits == 1) { r[i] = at; any = true; }
            }
            // Serials unusable on this cable: trust left-to-right order if the count agrees.
            if (!any && mons.Count == slots.Count) for (int i = 0; i < r.Length; i++) r[i] = i;
            return r;
        }
    }
}
