// Tailscale: finds this account's other PCs on the tailnet. Tailscale has already proved who they are,
// so they connect without a pairing code.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;

namespace DeskFlip
{
    // Just enough JSON: objects are dictionaries, arrays are lists.
    static class Json
    {
        public static object Parse(string s) { int i = 0; object o = Value(s, ref i, 0); return o; }
        static void Skip(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }
        static object Value(string s, ref int i, int depth)
        {
            Skip(s, ref i); if (i >= s.Length || depth > 60) throw new FormatException("bad JSON");
            char c = s[i];
            if (c == '{')
            {
                Dictionary<string, object> d = new Dictionary<string, object>(); i++; Skip(s, ref i); if (s[i] == '}') { i++; return d; }
                while (true) { Skip(s, ref i); string k = Str(s, ref i); Skip(s, ref i); if (s[i++] != ':') throw new FormatException("bad JSON"); d[k] = Value(s, ref i, depth + 1); Skip(s, ref i); char e = s[i++]; if (e == '}') return d; if (e != ',') throw new FormatException("bad JSON"); }
            }
            if (c == '[')
            {
                List<object> l = new List<object>(); i++; Skip(s, ref i); if (s[i] == ']') { i++; return l; }
                while (true) { l.Add(Value(s, ref i, depth + 1)); Skip(s, ref i); char e = s[i++]; if (e == ']') return l; if (e != ',') throw new FormatException("bad JSON"); }
            }
            if (c == '"') return Str(s, ref i);
            int b = i; while (i < s.Length && ",}] \r\n\t".IndexOf(s[i]) < 0) i++;
            string t = s.Substring(b, i - b); if (t == "true") return true; if (t == "false") return false; if (t == "null") return null;
            return t;       // numbers stay text: Tailscale's ids are too big for a double
        }
        static string Str(string s, ref int i)
        {
            if (s[i] != '"') throw new FormatException("bad JSON"); i++; StringBuilder b = new StringBuilder();
            while (s[i] != '"')
            {
                char c = s[i++]; if (c != '\\') { b.Append(c); continue; }
                c = s[i++]; int at = "nrtbf".IndexOf(c);
                if (c == 'u') { b.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber)); i += 4; } else b.Append(at >= 0 ? "\n\r\t\b\f"[at] : c);
            }
            i++; return b.ToString();
        }
        public static object Get(object o, params string[] path)
        {
            foreach (string p in path) { Dictionary<string, object> d = o as Dictionary<string, object>; if (d == null || !d.TryGetValue(p, out o)) return null; }
            return o;
        }
        public static string Text(object o, params string[] path) { return Get(o, path) as string ?? ""; }
        public static bool Yes(object o, params string[] path) { object v = Get(o, path); return v is bool && (bool)v; }
        public static List<object> List(object o, params string[] path) { return Get(o, path) as List<object> ?? new List<object>(); }
    }

    class TailPc { public string Host = "", Ip = ""; public int Port; public bool Online, Relayed; }

    static class Tail
    {
        public static volatile string MyIp = "", Account = ""; public static volatile string State = "Not installed";
        static volatile Dictionary<string, TailPc> mine = new Dictionary<string, TailPc>();
        static int failures;

        static string Exe()
        {
            string e = Environment.GetEnvironmentVariable("DESKFLIP_TAILSCALE"); if (!string.IsNullOrEmpty(e)) return e;
            if (File.Exists("/Applications/Tailscale.app/Contents/MacOS/Tailscale")) return "/Applications/Tailscale.app/Contents/MacOS/Tailscale";
            if (File.Exists("/usr/bin/tailscale")) return "/usr/bin/tailscale";
            foreach (string d in new string[] { Environment.GetEnvironmentVariable("ProgramFiles"), Environment.GetEnvironmentVariable("ProgramFiles(x86)") })
                if (!string.IsNullOrEmpty(d) && File.Exists(Path.Combine(d, "Tailscale\\tailscale.exe"))) return Path.Combine(d, "Tailscale\\tailscale.exe");
            return null;
        }
        public static List<TailPc> Mine() { return new List<TailPc>(mine.Values); }
        public static bool Up { get { return MyIp != ""; } }

        // 100.64.0.0/10, the range Tailscale hands out.
        public static bool InRange(IPAddress a) { byte[] b = a.GetAddressBytes(); return b.Length == 4 && b[0] == 100 && (b[1] & 0xC0) == 64; }

        // True only for another PC signed in to this same account. Shared, tagged and other people's devices don't count.
        // Phones and tablets count here: anything signed in to your own account.
        static volatile HashSet<string> devices = new HashSet<string>(); public static bool IsOwn(string ip) { return MyIp != "" && (ip == MyIp || devices.Contains(ip)); }
        // Tailscale goes PC to PC when it can. When it can't, everything passes through a server of theirs, which is slower.
        public static bool Relayed(string ip) { TailPc p; return ip != null && mine.TryGetValue(ip, out p) && p.Relayed; }
        public static bool IsMine(string ip) { return MyIp != "" && mine.ContainsKey(ip); }

        public static void Refresh()
        {
            string exe = Exe(); if (exe == null) { Clear("Not installed"); return; }
            try
            {
                string text;
#if SIM
                text = File.ReadAllText(exe);
#else
                ProcessStartInfo i = new ProcessStartInfo(exe, "status --json"); i.UseShellExecute = false; i.CreateNoWindow = true; i.RedirectStandardOutput = true; i.StandardOutputEncoding = Encoding.UTF8;
                using (Process p = Process.Start(i)) { text = p.StandardOutput.ReadToEnd(); if (!p.WaitForExit(5000)) { try { p.Kill(); } catch { } } }
#endif
                Read(text); failures = 0;
            }
            catch (Exception e) { if (++failures >= 3) Clear("Not answering"); if (failures == 1) Log.Write("Tailscale: " + e.Message); }
        }
        static void Clear(string why) { mine = new Dictionary<string, TailPc>(); devices = new HashSet<string>(); MyIp = Account = ""; State = why; }

        static string V4(object node) { foreach (object o in Json.List(node, "TailscaleIPs")) { string s = o as string; if (s != null && s.IndexOf(':') < 0) return s; } return ""; }

        public static void Read(string json)
        {
            object o = Json.Parse(json); if (Json.Text(o, "BackendState") != "Running") { Clear("Signed out or stopped"); return; }
            object self = Json.Get(o, "Self"); string user = Json.Text(self, "UserID");
            if (user == "" || user == "0" || Json.List(self, "Tags").Count > 0) { Clear("This PC isn't signed in as a person"); return; }
            HashSet<string> all = new HashSet<string>(); Dictionary<string, TailPc> l = new Dictionary<string, TailPc>(); Dictionary<string, object> peers = Json.Get(o, "Peer") as Dictionary<string, object>;
            if (peers != null)
                foreach (object n in peers.Values)
                {
                    if (Json.Text(n, "UserID") != user || Json.List(n, "Tags").Count > 0 || Json.Yes(n, "ShareeNode") ) continue; string own = V4(n), os = Json.Text(n, "OS").ToLowerInvariant(); if (own != "") all.Add(own); if (os != "windows" && os != "linux" && os != "macos") continue;
                    TailPc p = new TailPc(); p.Host = Json.Text(n, "HostName"); p.Ip = V4(n); p.Online = Json.Yes(n, "Online"); p.Relayed = Json.Yes(n, "Active") && Json.Text(n, "CurAddr") == "" && Json.Text(n, "Relay") != ""; int port; if (int.TryParse(Json.Text(n, "SimPort"), out port)) p.Port = port;
                    if (p.Ip != "") l[p.Ip] = p;
                }
            mine = l; devices = all; Account = Json.Text(o, "User", user, "LoginName"); MyIp = V4(self); State = "On";
        }
    }
}
