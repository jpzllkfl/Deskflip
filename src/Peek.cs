// Hold Ctrl+Alt and the key above Tab: the other PC's screen lies over this one until you let go. No monitor switches and no window moves.
using System;
using System.Collections.Generic;
using System.Drawing;

namespace DeskFlip
{
    partial class Engine
    {
        volatile string lastPc = "", peekOn = "", peekAt = ""; volatile bool peeking;      // the PC doing the showing, and the one being shown
        const int Begin = 0, End_ = 1, Lend = 2, Back_ = 3, Blind = 4;
        static Packet PeekTo(int what, string pc, int slot) { Packet k = new Packet(Msg.Peek); k.W.Write(what); k.W.Write(pc); k.W.Write(slot); return k; }

        // On the PC with the keyboard. The one in use knows where its pointer is.
        void PeekStart() { Post(delegate { peekOn = focus; if (Same(focus, Cfg.Name)) PeekHere(lastPc); else { Peer p = Net.Find(focus); if (p != null) p.Send(PeekTo(Begin, lastPc, 0)); } }); }
        public void PeekEnd() { Post(delegate { if (Same(peekOn, Cfg.Name)) PeekOver(); else { Peer p = Net.Find(peekOn); if (p != null) p.Send(PeekTo(End_, "", 0)); } peekOn = ""; }); }

        void PeekHere(string want)
        {
            if (Portals == null || !Cfg.ShareWindows) return; Layout l = layout; Native.POINT c; Native.GetCursorPos(out c); int slot = l.SlotAt(c.X, c.Y); if (slot < 0) slot = 0;
            // The PC you used last, or else one that's on the other screen, or any that's on.
            List<string> can = new List<string>(); if (want != "") can.Add(want); foreach (string o in l.Owners) can.Add(o); foreach (Peer q in Near()) can.Add(q.Name); foreach (Peer q in Far()) can.Add(q.Name);
            Peer p = null; foreach (string n in can) if (n != "" && !Same(n, Cfg.Name) && (p = Net.Find(n)) != null) break; if (p == null) { Hud("Nothing to peek at", "No other PC is connected.", false); return; }
            peeking = true; peekAt = p.Name; Portals.Peeking = p.Name; p.Send(PeekTo(Lend, Cfg.Name, slot));
        }
        void PeekOver()
        {
            if (!peeking) return; peeking = false; string pc = peekAt; Portals.EndPeek(pc); Peer p = Net.Find(pc); if (p != null) p.Send(PeekTo(Back_, Cfg.Name, 0));
        }
        IntPtr peeked;
        void OnPeek(Peer p, int what, string pc, int slot)
        {
            if (what == Begin && p.KeyboardHere) { Post(delegate { PeekHere(pc); }); return; } if (what == End_ && p.KeyboardHere) { Post(PeekOver); return; }
            if (what == Blind) { if (peeking) Post(delegate { PeekOver(); Hud(p.Name + " has no picture to show", "Its monitors are switched to another PC and it turned them off. A dummy plug in one of its video outputs keeps its screen alive.", false); }); return; }
            if (Windows == null || !Cfg.ShareWindows || !Trust.Can(p, May.Windows)) return;
            Post(delegate
            {
                if (what == Back_) { if (peeked != IntPtr.Zero) Windows.Unlend(peeked, p.Name); peeked = IntPtr.Zero; return; } if (what != Lend) return;
                // The monitor in the same place, or whichever this PC still has. One that Windows made up doesn't count.
                Layout l = layout; int i = l.RectOfSlot(slot); if (i < 0) for (int k = 0; k < l.Rects.Length && i < 0; k++) if (l.SlotOf[k] >= 0 || l.Owners.Length == 0 || !IsNear(p)) i = k; if (i < 0) { p.Send(PeekTo(Blind, "", 0)); return; }
                Put put = new Put(); put.Slot = slot; put.X = put.Y = 0; put.W = put.H = 1; IntPtr h = new IntPtr(-1 - i); if (Windows.Lent(h)) return; peeked = h; Windows.Lend(h, p.Name, put, false, 0, 0);
            });
        }
    }
}
