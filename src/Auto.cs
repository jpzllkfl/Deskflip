// Things that happen by themselves: at a time of day, when a program comes to the front, or when a window opens.
// Also keeps to the hours set for each PC, and writes down who connected.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;

namespace DeskFlip
{
    partial class Engine
    {
        readonly HashSet<long> met = new HashSet<long>(); string front = "";
        static string ExeName(IntPtr h) { try { return Path.GetFileName(Apps.ExeOf(h) ?? ""); } catch { return ""; } }
        public List<string> OpenPrograms() { List<string> l = new List<string>(); foreach (DeskWin w in Windows.List()) { string e = ExeName(new IntPtr(w.Id)); if (e != "" && !l.Exists(delegate(string x) { return Same(x, e); })) l.Add(e); } l.Sort(StringComparer.OrdinalIgnoreCase); return l; }

        void AutoLoop()
        {
            bool first = true; int tick = 0;
            while (true)
            {
                Thread.Sleep(400); tick++;
                try
                {
                    if (tick % 10 == 0) { Trust.Hours(DateTime.Now); if (Cfg.KeyboardHere) foreach (Rule r in Cfg.Rules.ToArray()) if (r.Due(DateTime.Now)) Fire(r); }
                    if (Windows == null || Cfg.Rules.Count == 0 && Cfg.Spots.Count == 0) { first = true; continue; }
                    string f = ExeName(Native.GetForegroundWindow()); if (f != "" && !Same(f, front)) { front = f; if (!first) foreach (Rule r in Cfg.Rules.ToArray()) if (r.App != null && Same(r.App, f)) Fire(r); }
                    if (Cfg.Spots.Count == 0) { met.Clear(); first = true; continue; }
                    foreach (DeskWin w in Windows.List())
                    {
                        if (!met.Add(w.Id) || first) continue; IntPtr h = new IntPtr(w.Id); string e = ExeName(h); Spot s = Cfg.Spots.Find(delegate(Spot x) { return Same(x.Exe, e); }); if (s == null || w.On != "" && w.On != null && !Same(w.On, Cfg.Name)) continue;
                        Peer p = Net.Find(s.Pc); bool here = Same(s.Pc, Cfg.Name); if (!here && (p == null || !IsFar(s.Pc) && !Same(s.Slot < layout.Owners.Length ? layout.Owners[s.Slot] : "", s.Pc))) continue;      // not on a screen right now
                        Put put = new Put(); put.Slot = here ? s.Slot : IsFar(s.Pc) ? 0 : s.Slot; Log.Write("Opened where you like it: " + e + " on " + s.Pc); if (here && !layout.Mine(s.Slot)) continue; Thread.Sleep(500);      // let it finish drawing itself
                        Command(Cfg.Name, Msg.PutWin, delegate(BinaryWriter b) { b.Write(w.Id); b.Write(s.Pc); put.Write(b); });
                    }
                    first = false;
                }
                catch (Exception e) { Log.Write("Automation: " + e.Message); }
            }
        }
        void Fire(Rule r) { string a = Run(r.Do); Log.Write("By itself: " + r + (a.StartsWith("ok") ? "" : ", " + a)); }
        void StartAuto() { Thread t = new Thread(AutoLoop); t.IsBackground = true; t.Name = "auto"; t.Start(); }
    }
}
