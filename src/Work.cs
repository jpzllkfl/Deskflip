// A saved layout can also bring back which programs were open, where their windows were and how bright the screens were. Each PC keeps its own part,
// only ever opens things from its own Start menu, and writes down no window titles.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace DeskFlip
{
    partial class WindowShare
    {
        class Place { public int N, Show; public string Desk = "", App = "", Exe = "", Title = ""; public Native.RECT R, Normal; public Native.POINT Max; }
        static string WorkFile { get { return Path.Combine(Config.Dir, "workspaces.txt"); } }
        readonly object work = new object(); int workJob;

        static string Mark(string title) { using (SHA256 h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(title)), 0, 6).Replace("-", ""); }
        static string N_(int n) { return n.ToString(CultureInfo.InvariantCulture); }
        static string Four(Native.RECT r) { return N_(r.Left) + "," + N_(r.Top) + "," + N_(r.Right) + "," + N_(r.Bottom); }
        static Native.RECT Four(string s) { string[] a = s.Split(','); Native.RECT r = new Native.RECT(); r.Left = int.Parse(a[0]); r.Top = int.Parse(a[1]); r.Right = int.Parse(a[2]); r.Bottom = int.Parse(a[3]); return r; }
        List<Place> Places()
        {
            List<Place> l = new List<Place>(); if (!File.Exists(WorkFile)) return l;
            foreach (string s in File.ReadAllLines(WorkFile)) { string[] a = s.Split('\t'); if (a.Length != 8) continue; try { Place p = new Place(); p.N = int.Parse(a[0]); p.Desk = a[1]; p.App = a[2]; p.Exe = a[3]; p.Title = a[4]; p.Show = int.Parse(a[5]); p.R = Four(a[6]); p.Normal = Four(a[7]); l.Add(p); } catch (FormatException) { } catch (OverflowException) { } catch (IndexOutOfRangeException) { } }
            return l;
        }
        void Write(List<Place> l)
        {
            List<string> o = new List<string>(); foreach (Place p in l) o.Add(string.Join("\t", new string[] { N_(p.N), p.Desk, p.App, p.Exe, p.Title, N_(p.Show), Four(p.R), Four(p.Normal) }));
            string t = WorkFile + ".new"; File.WriteAllLines(t, o.ToArray()); if (File.Exists(WorkFile)) File.Replace(t, WorkFile, null); else File.Move(t, WorkFile);
        }

        // Front to back, every program window of this PC that isn't lent out.
        List<KeyValuePair<IntPtr, Place>> Standing()
        {
            List<KeyValuePair<IntPtr, Place>> l = new List<KeyValuePair<IntPtr, Place>>(); List<App> all = Apps.All();
            Native.EnumWindows(delegate(IntPtr h, IntPtr z)
            {
                lock (gate) if (pins.ContainsKey(h)) return true; if (!IsApp(h) || Native.IsHungAppWindow(h)) return true;
                Place p = new Place(); string exe = Apps.ExeOf(h) ?? ""; p.App = Apps.IdOf(h, exe, all).Replace("\t", ""); p.Exe = Path.GetFileName(exe).ToLowerInvariant(); if (p.App == "" && p.Exe == "") return true;
                Native.WINDOWPLACEMENT w = Placement(h); p.Show = w.showCmd; p.Normal = w.normal; Native.GetWindowRect(h, out p.R); p.Title = Mark(Title(h)); l.Add(new KeyValuePair<IntPtr, Place>(h, p)); return true;
            }, IntPtr.Zero);
            return l;
        }

        public void WorkForget(int n) { lock (work) try { List<Place> l = Places(); if (l.RemoveAll(delegate(Place p) { return p.N == n; }) > 0) Write(l); } catch (Exception e) { Log.Write("Workspace: " + e.Message); } }
        // What's here now goes with this layout. Nothing, if none of the screens shows this PC.
        public void WorkSave(int n)
        {
            lock (work) try
            {
                string d = Desk(eng.CurrentLayout); List<Place> l = Places(); l.RemoveAll(delegate(Place p) { return p.N == n; }); int c = 0;
                if (d != "") foreach (KeyValuePair<IntPtr, Place> k in Standing()) { k.Value.N = n; k.Value.Desk = d; l.Add(k.Value); c++; }
                Write(l); Log.Write("Layout " + n + " remembers " + c + (c == 1 ? " window" : " windows"));
            }
            catch (Exception e) { Log.Write("Workspace: " + e.Message); }
        }

        static bool Fits(Place want, Place have) { return want.App != "" && have.App != "" ? want.App == have.App : want.Exe != "" && want.Exe == have.Exe; }
        // The same title first, then any other window of that program.
        static List<KeyValuePair<IntPtr, Place>> Match(List<Place> want, List<KeyValuePair<IntPtr, Place>> have, HashSet<IntPtr> used)
        {
            List<KeyValuePair<IntPtr, Place>> l = new List<KeyValuePair<IntPtr, Place>>();
            foreach (bool exact in new bool[] { true, false }) for (int i = 0; i < want.Count; i++) foreach (KeyValuePair<IntPtr, Place> k in have)
            {
                if (used.Contains(k.Key) || !Fits(want[i], k.Value) || exact && k.Value.Title != want[i].Title) continue;
                l.Add(new KeyValuePair<IntPtr, Place>(k.Key, want[i])); used.Add(k.Key); want.RemoveAt(i--); break;
            }
            return l;
        }
        void Settle(List<KeyValuePair<IntPtr, Place>> l, List<Place> order)
        {
            if (l.Count == 0) return; l.Sort(delegate(KeyValuePair<IntPtr, Place> a, KeyValuePair<IntPtr, Place> b) { return order.IndexOf(a.Value).CompareTo(order.IndexOf(b.Value)); }); List<Kept> k = new List<Kept>();
            foreach (KeyValuePair<IntPtr, Place> x in l) { Kept q = new Kept(); q.H = x.Key; q.P = Placement(x.Key); q.P.showCmd = x.Value.Show; q.P.flags = 0; q.P.normal = x.Value.Normal; q.R = x.Value.R; k.Add(q); }
            // This is where they belong on this set of screens from now on, or the arrangement from before would come back over it.
            lock (desks) { List<Kept> was; if (desk != "" && desks.TryGetValue(desk, out was)) foreach (Kept q in k) { int i = was.FindIndex(delegate(Kept o) { return o.H == q.H; }); if (i >= 0) was[i] = q; else was.Add(q); } AtOnce(delegate { PutAllBack(k, false); }); }
        }
        public void WorkOpen(int n)
        {
            int job = Interlocked.Increment(ref workJob); List<Place> all; lock (work) all = Places().FindAll(delegate(Place p) { return p.N == n; }); if (all.Count == 0) return;
            // The monitors have to be back first, and Windows done moving things around.
            for (int i = 0; ; i++) { if (job != workJob) return; if (i > 40) { Log.Write("Layout " + n + ": the screens aren't what they were, so its windows stay put"); return; } string now; int p; lock (desks) { now = desk; p = passes; } if (now == all[0].Desk && Desk(eng.CurrentLayout) == now && p > 0 && !Injector.AnyButton && MovingWindow() == IntPtr.Zero) break; Thread.Sleep(200); }
            List<Place> want = new List<Place>(all); HashSet<IntPtr> used = new HashSet<IntPtr>(); List<KeyValuePair<IntPtr, Place>> have = Standing(), found = Match(want, have, used); Settle(found, all);
            // Programs that aren't open at all. One start each: a program that had three windows opens as many as it wants to.
            List<string> start = new List<string>(); foreach (Place p in want) if (p.App != "" && !start.Contains(p.App) && !have.Exists(delegate(KeyValuePair<IntPtr, Place> k) { return k.Value.App == p.App; })) start.Add(p.App);
            want.RemoveAll(delegate(Place p) { return !start.Contains(p.App); });
            foreach (string id in start) { if (!Apps.Known(id)) continue; try { Apps.Start(id); } catch (Exception e) { Log.Write("Couldn't start " + id + ": " + e.Message); } Thread.Sleep(150); }
            Log.Write("Layout " + n + ": " + found.Count + " windows in place, " + start.Count + " programs started"); List<KeyValuePair<IntPtr, Place>> late = new List<KeyValuePair<IntPtr, Place>>();
            for (int i = 0; i < 60 && (want.Count > 0 || i < 4 && start.Count > 0); i++)
            {
                Thread.Sleep(500); if (job != workJob || Desk(eng.CurrentLayout) != all[0].Desk) return; if (want.Count == 0) continue;
                // Not a splash screen: it has to be big enough, and still be there half a second later.
                List<KeyValuePair<IntPtr, Place>> now = Standing().FindAll(delegate(KeyValuePair<IntPtr, Place> k) { return k.Value.R.Right - k.Value.R.Left >= 120 && k.Value.R.Bottom - k.Value.R.Top >= 80 || k.Value.Show == 2; }); Thread.Sleep(400); now.RemoveAll(delegate(KeyValuePair<IntPtr, Place> k) { return !Native.IsWindow(k.Key); });
                List<KeyValuePair<IntPtr, Place>> m = Match(want, now, used); Settle(m, all); late.AddRange(m);
            }
            // Some programs move themselves once they've finished loading.
            if (late.Count == 0) return; Thread.Sleep(1500); if (job != workJob || Desk(eng.CurrentLayout) != all[0].Desk || Injector.AnyButton) return; Settle(late, all);
            // The one that started last is in front now. They go back to overlapping the way they did.
            late.AddRange(found); late.Sort(delegate(KeyValuePair<IntPtr, Place> a, KeyValuePair<IntPtr, Place> b) { return all.IndexOf(b.Value).CompareTo(all.IndexOf(a.Value)); }); IntPtr front = IntPtr.Zero;
            foreach (KeyValuePair<IntPtr, Place> k in late) if (k.Value.Show != 2 && Native.IsWindow(k.Key)) { Native.SetWindowPos(k.Key, IntPtr.Zero, 0, 0, 0, 0, 0x4013); front = k.Key; } if (front != IntPtr.Zero && Layout.Same(eng.Focus, eng.Cfg.Name)) Raise(front, true);
        }
    }

    partial class Engine
    {
        // Which layouts bring their windows along, and how bright the screens were. The keyboard PC knows.
        Dictionary<int, string> hostKept = new Dictionary<int, string>();
        public bool KeepsWindows(int n) { if (Host() != null) return hostKept.ContainsKey(n); lock (Cfg.Kept) return Cfg.Kept.ContainsKey(n); }
        void SendWork(byte what, int n) { Packet k = new Packet(Msg.Work); k.W.Write(what); k.W.Write(n); foreach (Peer p in Near()) p.Send(k); WorkHere(what, n); }
        void WorkHere(byte what, int n) { if (Windows == null || !Cfg.ShareWindows || n < 1 || n > 9) return; Later.Do(delegate { if (what == 0) Windows.WorkForget(n); else if (what == 1) Windows.WorkSave(n); else if (what == 2) Windows.WorkOpen(n); }); }
        public void KeepWindows(int n, bool on)
        {
            Post(delegate
            {
                Peer h = Host(); if (h != null) { Packet k = new Packet(Msg.Work); k.W.Write((byte)(on ? 11 : 10)); k.W.Write(n); h.Send(k); return; }
                if (!Cfg.KeyboardHere || on && !HasScene(n)) return; lock (Cfg.Kept) if (on) Cfg.Kept[n] = Bright + "," + Contrast; else Cfg.Kept.Remove(n); Cfg.Save(); SendWork((byte)(on ? 1 : 0), n); SendScenes(); if (on) Hud("Saved with layout " + n, "Its programs and windows come back with it.", true);
            });
        }
        void OpenWork(int n)
        {
            string s; lock (Cfg.Kept) if (!Cfg.Kept.TryGetValue(n, out s)) return; string[] a = s.Split(','); int b, c;
            if (a.Length == 2 && int.TryParse(a[0], out b) && int.TryParse(a[1], out c)) { if (b != Bright) Level(0x10, b); if (c != Contrast) Level(0x12, c); } SendWork(2, n);
        }
        void OnWork(Peer p, byte what, int n)
        {
            if (what >= 10) { if (Cfg.KeyboardHere) KeepWindows(n, what == 11); return; }
            if (p.KeyboardHere) WorkHere(what, n);
        }
    }
}
