// "It went wrong earlier": one text file with what DeskFlip did lately, on this PC and on every PC that's connected.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace DeskFlip
{
    partial class Engine
    {
        readonly Dictionary<string, string> told = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); int reporting;

        // Nothing that would let anyone in, and no addresses or account names.
        static string Clean(string s) { s = Regex.Replace(s, @"\b\d{1,3}(\.\d{1,3}){3}\b", "[address]"); string u = Environment.UserName; return u.Length < 3 ? s : Regex.Replace(s, @"(?i)\\Users\\" + Regex.Escape(u), "\\Users\\[you]"); }
        static string Tail_(string f, int lines) { try { using (StreamReader r = new StreamReader(new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))) { Queue<string> q = new Queue<string>(); string s; while ((s = r.ReadLine()) != null) { q.Enqueue(s); if (q.Count > lines) q.Dequeue(); } return string.Join("\r\n", q.ToArray()); } } catch { return ""; } }
        string AboutHere()
        {
            StringBuilder s = new StringBuilder(); Layout l = layout; s.AppendLine("==== " + Cfg.Name + ": DeskFlip " + System.Windows.Forms.Application.ProductVersion + ", Windows " + Environment.OSVersion.Version + (Cfg.KeyboardHere ? ", keyboard and mouse here" : ""));
            s.AppendLine("Inputs " + Wire.Join(Cfg.Wires) + "; showing " + string.Join(" | ", l.Owners) + "; keyboard on " + focus + "; state " + mine); for (int i = 0; i < l.Rects.Length; i++) s.AppendLine("Monitor at " + l.Rects[i].X + "," + l.Rects[i].Y + ", " + l.Rects[i].Width + "x" + l.Rects[i].Height + (l.SlotOf[i] < 0 ? ", not one of the shared ones" : ", number " + (l.SlotOf[i] + 1)));
            foreach (Peer p in Net.All()) s.AppendLine("Connected to " + p.Name + ", version " + p.App + ", " + (p.Tail ? "Tailscale" : "same network") + (p.Way != "" ? ", " + p.Way : "") + (IsNear(p) ? "" : ", not on these monitors"));
            string old = Log.FilePath + ".old", now = Tail_(Log.FilePath, 700); s.AppendLine().AppendLine(Clean(now.Length < 20000 && File.Exists(old) ? Tail_(old, 300) + "\r\n" + now : now)); return s.ToString();
        }
        void OnReport(Peer p, BinaryReader r)
        {
            if (r.ReadBoolean()) { Friend f = Trust.Of(p.Id); if (f == null || !f.Whole) return; Later.Do(delegate { try { Packet k = new Packet(Msg.Report); k.W.Write(false); k.W.Write(AboutHere()); Net.SendBulk(p, 1, k); } catch { } }); return; }
            string s = r.ReadString(); lock (told) if (reporting != 0 && s.Length < 2000000) told[p.Name] = s;
        }
        // Puts the file on the desktop and shows it there.
        public void Report()
        {
            if (Interlocked.Exchange(ref reporting, 1) == 1) return; Hud("Gathering what happened", "From this PC and the ones it's connected to.", false);
            Later.Do(delegate
            {
                try
                {
                    lock (told) told.Clear(); List<Peer> all = Net.All(); foreach (Peer p in all) try { Packet k = new Packet(Msg.Report); k.W.Write(true); Net.SendBulk(p, 1, k); } catch { }
                    for (int i = 0; i < 50; i++) { lock (told) if (told.Count >= all.Count) break; Thread.Sleep(100); }
                    StringBuilder s = new StringBuilder("DeskFlip report, " + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + "\r\n\r\n" + AboutHere()); lock (told) foreach (Peer p in all) s.AppendLine().Append(told.ContainsKey(p.Name) ? told[p.Name] : "==== " + p.Name + " didn't answer");
                    string f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "DeskFlip report.txt"); File.WriteAllText(f, s.ToString(), Encoding.UTF8); Hud("It's on your desktop", "DeskFlip report.txt. Nothing in it lets anyone in.", false);
                    try { Process.Start("explorer.exe", "/select,\"" + f + "\""); } catch { }
                }
                catch (Exception e) { Log.Write("Report: " + e.Message); Hud("The report didn't work", e.Message, true); } finally { reporting = 0; }
            });
        }
    }
}
