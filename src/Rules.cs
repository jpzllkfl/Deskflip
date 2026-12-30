// What automation is made of, and the record of who connected.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace DeskFlip
{
    // "time 22:00 weekdays" or "app teams.exe", and a command from Command.cs.
    class Rule
    {
        public string When = "", Do = ""; public string Fired = "";
        public static Rule Parse(string s) { int i = s.IndexOf('|'); if (i < 1) return null; Rule r = new Rule(); r.When = s.Substring(0, i).Trim(); r.Do = s.Substring(i + 1).Trim(); return r.When == "" || r.Do == "" ? null : r; }
        public override string ToString() { return When + " | " + Do; }
        public string App { get { return When.StartsWith("app ", StringComparison.OrdinalIgnoreCase) ? When.Substring(4).Trim() : null; } }
        public static bool OnDay(string days, DayOfWeek d) { bool end = d == DayOfWeek.Saturday || d == DayOfWeek.Sunday; return days == "weekdays" ? !end : days == "weekends" ? end : true; }
        // Once, in the minute it's due or the four after it, in case the PC was busy.
        public bool Due(DateTime now)
        {
            string[] p = When.Split(' '); TimeSpan t; if (p.Length < 2 || p[0].ToLowerInvariant() != "time" || !TimeSpan.TryParseExact(p[1], "hh\\:mm", CultureInfo.InvariantCulture, out t)) return false;
            if (!OnDay(p.Length > 2 ? p[2].ToLowerInvariant() : "", now.DayOfWeek)) return false; double late = (now.TimeOfDay - t).TotalMinutes; string key = now.ToString("yyyyMMdd"); if (late < 0 || late >= 5 || Fired == key) return false; Fired = key; return true;
        }
        static readonly string[] dayNames = { "every day", "on weekdays", "at weekends" };
        public string Said()
        {
            string w = When, d = Do; if (App != null) w = "When " + App + " comes to the front"; else { string[] p = When.Split(' '); w = "At " + (p.Length > 1 ? p[1] : "?") + " " + dayNames[p.Length > 2 && p[2] == "weekdays" ? 1 : p.Length > 2 && p[2] == "weekends" ? 2 : 0]; }
            return w;
        }
    }
    // "teams.exe | Work | 1": its windows always open there.
    class Spot
    {
        public string Exe = "", Pc = ""; public int Slot;
        public static Spot Parse(string s) { string[] p = s.Split('|'); int n; if (p.Length < 3 || !int.TryParse(p[2].Trim(), out n) || n < 1 || n > 16) return null; Spot r = new Spot(); r.Exe = p[0].Trim(); r.Pc = Config.CleanName(p[1]); r.Slot = n - 1; return r.Exe == "" || r.Pc == "" ? null : r; }
        public override string ToString() { return Exe + " | " + Pc + " | " + (Slot + 1); }
    }

    // Who connected and when. Kept on this PC only, and never what they did.
    static class Journal
    {
        static readonly object gate = new object(); public static string FilePath { get { return Path.Combine(Config.Dir, "connections.txt"); } }
        public static void Write(string s) { lock (gate) try { FileInfo f = new FileInfo(FilePath); if (f.Exists && f.Length > 1 << 20) { File.Copy(FilePath, FilePath + ".old", true); File.Delete(FilePath); } File.AppendAllText(FilePath, DateTime.Now.ToString("yyyy-MM-dd HH:mm  ") + s + "\r\n"); } catch { } }
    }
}
