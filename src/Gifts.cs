// Photos, files, links and text from your phone, to any of your PCs. From the page, or from the phone's own share menu with a key that can do nothing else.
using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace DeskFlip
{
    partial class Phone
    {
        public const string ShareOnly = "share menu, ";
        // "/give/<batch>/<number>/<of how many>/<pc>/<name>" from the page, "/share" or "/share/<pc>" from the share menu.
        static bool IsGift(string path) { return path.StartsWith("/give/") || path == "/share" || path.StartsWith("/share/"); }
        string NewShareKey() { byte[] b = new byte[24]; using (RandomNumberGenerator g = RandomNumberGenerator.Create()) g.GetBytes(b); string t = BitConverter.ToString(b).Replace("-", "").ToLowerInvariant(); lock (cfg.Phones) cfg.Phones[Hash(t)] = ShareOnly + DateTime.Now.ToString("d MMM yyyy HH:mm"); cfg.Save(); Journal.Write("A phone made a key for its share menu"); return t; }

        class Batch { public string Dir; public SortedDictionary<int, string> Files = new SortedDictionary<int, string>(); public int At = Environment.TickCount; }
        readonly Dictionary<string, Batch> batches = new Dictionary<string, Batch>();
        static readonly Dictionary<string, string> kinds = new Dictionary<string, string> { { "image/jpeg", "Photo .jpg" }, { "image/png", "Picture .png" }, { "image/heic", "Photo .heic" }, { "image/heif", "Photo .heic" }, { "image/gif", "Picture .gif" }, { "image/webp", "Picture .webp" }, { "video/quicktime", "Video .mov" }, { "video/mp4", "Video .mp4" }, { "application/pdf", "Document .pdf" }, { "audio/mp4", "Sound .m4a" }, { "audio/x-m4a", "Sound .m4a" }, { "audio/mpeg", "Sound .mp3" }, { "application/zip", "Files .zip" } };

        void Gift(TcpClient c, Stream s, Req r, bool safe)
        {
            if (!cfg.PhoneGives || !cfg.ShareFiles) { Reply(s, 403, "text/plain", "Sending files is turned off on the PC.", ""); return; }
            string[] p = r.Path.Split('?')[0].Substring(1).Split('/'); for (int i = 0; i < p.Length; i++) p[i] = Uri.UnescapeDataString(p[i]); bool page = p[0] == "give"; int no = 1, of = 1; if (page && (p.Length != 6 || !int.TryParse(p[2], out no) || !int.TryParse(p[3], out of) || of < 1 || of > 500 || no < 1 || no > of || p[1].Length < 8 || p[1].Length > 40)) { Reply(s, 400, "text/plain", "That didn't make sense.", ""); return; }
            string pc = page ? p[4] : p.Length > 1 ? p[1] : cfg.Name; Peer to = null; if (!Layout.Same(pc, cfg.Name) && (to = eng.Net.Find(pc)) == null) { Reply(s, 404, "text/plain", pc + " isn't connected.", ""); return; }
            long max = (long)cfg.MaxFileMB << 20; if (r.Length > max) { Reply(s, 413, "text/plain", "That's over the limit of " + cfg.MaxFileMB + " MB.", ""); return; } c.ReceiveTimeout = 30000; if (r.Waits) { byte[] go = Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n"); s.Write(go, 0, go.Length); }
            // The share menu hands over a web address or some words as text.
            if (!page && (r.Type == "text/plain" || r.Type == "text/uri-list" || r.Type == "text/url")) { MemoryStream m = new MemoryStream(); if (!Pour(s, r, m, 1 << 20)) return; Words(Encoding.UTF8.GetString(m.ToArray()).Trim('\uFEFF', ' ', '\r', '\n', '\0'), to, safe); Reply(s, 200, "text/plain", "ok", ""); return; }
            string name; if (page) name = Clean(p[5]); else { string k; if (!kinds.TryGetValue(r.Type, out k)) k = "File ." + Ending(r.Type); name = k.Replace(" .", " " + DateTime.Now.ToString("yyyy-MM-dd HHmmss") + "."); }
            Batch b; lock (batches) { string id = page ? Hash(r.Token).Substring(0, 8) + p[1] : Guid.NewGuid().ToString("N"); foreach (string old in new List<string>(batches.Keys)) if (unchecked(Environment.TickCount - batches[old].At) > 600000) batches.Remove(old); if (!batches.TryGetValue(id, out b)) { if (batches.Count > 20) { Reply(s, 429, "text/plain", "Too much at once.", ""); return; } b = new Batch(); b.Dir = Path.Combine(ClipShare.Incoming, "phone-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(b.Dir); batches[id] = b; } b.At = Environment.TickCount; }
            string f = Free(Path.Combine(b.Dir, name)); bool ok = false; try { using (FileStream o = new FileStream(f, FileMode.CreateNew, FileAccess.Write)) ok = Pour(s, r, o, max); } finally { if (!ok) try { File.Delete(f); } catch { } } if (!ok) { Reply(s, 400, "text/plain", "It didn't all arrive.", ""); return; }
            // Some share menus send an address as a small unnamed file.
            if (!page && !kinds.ContainsKey(r.Type) && new FileInfo(f).Length < 4000) { string t = File.ReadAllText(f).Trim('\uFEFF', ' ', '\r', '\n', '\0'); if (t.StartsWith("http://") || t.StartsWith("https://")) { File.Delete(f); lock (batches) foreach (string id in new List<string>(batches.Keys)) if (batches[id] == b) batches.Remove(id); Words(t, to, safe); Reply(s, 200, "text/plain", "ok", ""); return; } }
            // Windows then treats it like anything else from outside, and asks before it runs a program.
            try { File.WriteAllText(f + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n"); } catch { }
            string[] all = null; lock (batches) { b.Files[no] = f; if (b.Files.Count == of) { all = new List<string>(b.Files.Values).ToArray(); foreach (string id in new List<string>(batches.Keys)) if (batches[id] == b) batches.Remove(id); } }
            if (all != null) Land(all, to); Reply(s, 200, "text/plain", "ok", "");
        }
        void Land(string[] f, Peer to)
        {
            string what = f.Length == 1 ? Path.GetFileName(f[0]) : f.Length + " files"; Journal.Write("A phone sent " + what + (to != null ? " to " + to.Name : "")); if (to != null) { eng.Hands.Give(to, f, Msg.CarryDone, null); return; }
            // One picture can be pasted straight away too.
            if (f.Length == 1 && eng.Clip != null && cfg.ShareClipboard) { string e = Path.GetExtension(f[0]).ToLowerInvariant(); if ((e == ".jpg" || e == ".jpeg" || e == ".png") && new FileInfo(f[0]).Length < 40 << 20) try { using (System.Drawing.Image i = System.Drawing.Image.FromFile(f[0])) { Upright(i); eng.Clip.Take(new System.Drawing.Bitmap(i)); what += ", ready to paste"; } } catch { } }
            string home = Path.Combine(Hands.Downloads(), "From your phone"); Directory.CreateDirectory(home); string last = ""; foreach (string x in f) { last = Free(Path.Combine(home, Path.GetFileName(x))); File.Move(x, last); } try { Directory.Delete(Path.GetDirectoryName(f[0])); } catch { }
            if (eng.ShowPill == null) return; Pill p = new Pill(); p.Key = "gift"; p.Pc = cfg.Name; p.Title = "From your phone"; p.Detail = what; p.Button = "Show"; string at = last; p.Do = delegate { eng.DropPill("gift"); System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + at + "\""); }; eng.ShowPill(p); Fade("gift", 12000);
        }
        int fades; void Fade(string key, int ms) { int n = Interlocked.Increment(ref fades); Later.Do(delegate { Thread.Sleep(ms); if (n == fades) eng.DropPill(key); }); }
        // Phones write which way up a photo is next to it, and Paint and Teams ignore that when it's pasted.
        static void Upright(System.Drawing.Image i) { if (Array.IndexOf(i.PropertyIdList, 0x112) < 0) return; int o = i.GetPropertyItem(0x112).Value[0]; System.Drawing.RotateFlipType t = o == 3 ? System.Drawing.RotateFlipType.Rotate180FlipNone : o == 6 ? System.Drawing.RotateFlipType.Rotate90FlipNone : o == 8 ? System.Drawing.RotateFlipType.Rotate270FlipNone : System.Drawing.RotateFlipType.RotateNoneFlipNone; if (o != 1) i.RotateFlip(t); }

        // A web address opens there by itself only over Tailscale. On plain Wi-Fi somebody could be pretending to be your phone, so the PC asks.
        void Words(string t, Peer to, bool safe)
        {
            if (t == "") return; Uri u; bool link = t.Length < 4000 && t.IndexOfAny(new char[] { ' ', '\n' }) < 0 && Uri.TryCreate(t, UriKind.Absolute, out u) && (u.Scheme == "http" || u.Scheme == "https"); if (!link) { if (eng.Clip != null) eng.Clip.Take(t, "your phone"); return; }
            string line = "open " + new Uri(t).AbsoluteUri + (to == null ? "" : " on " + to.Name); if (safe) { eng.Run(line); eng.Hud("Link from your phone", new Uri(t).Host + (to == null ? "" : ", open on " + to.Name), true); return; }
            if (eng.ShowPill == null) return; Pill p = new Pill(); p.Key = "link"; p.Pc = to == null ? cfg.Name : to.Name; p.Title = "Link from your phone"; p.Detail = new Uri(t).Host; p.Button = "Open"; p.Do = delegate { eng.DropPill("link"); eng.Run(line); }; eng.ShowPill(p); Fade("link", 30000);
        }

        static string Ending(string type) { string e = type.Substring(type.IndexOf('/') + 1); return e.Length > 0 && e.Length <= 5 && Array.TrueForAll(e.ToCharArray(), char.IsLetterOrDigit) ? e : "bin"; }
        public static string Clean(string n) { StringBuilder b = new StringBuilder(); foreach (char c in n ?? "") b.Append(c < 32 || c == '\\' || c == '/' || Array.IndexOf(Path.GetInvalidFileNameChars(), c) >= 0 || "<>:\"|?*".IndexOf(c) >= 0 ? '_' : c); string s = b.ToString().Trim(' ', '.'); if (s.Length > 120) s = s.Substring(0, 90).TrimEnd(' ', '.') + s.Substring(s.Length - 20); if (s == "") s = "File"; string stem = s.Split('.')[0].TrimEnd().ToUpperInvariant(); if (Array.IndexOf(new string[] { "CON", "PRN", "AUX", "NUL" }, stem) >= 0 || stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT"))) s = "_" + s; return s; }
        static string Free(string f) { string d = Path.GetDirectoryName(f), n = Path.GetFileNameWithoutExtension(f), e = Path.GetExtension(f), o = f; for (int i = 2; File.Exists(o) || Directory.Exists(o); i++) o = Path.Combine(d, n + " (" + i + ")" + e); return o; }
        // The body into a file, however it's sent. False if it stopped short or went over.
        static bool Pour(Stream s, Req r, Stream o, long max)
        {
            byte[] b = new byte[1 << 16]; if (!r.Chunked) { long left = r.Length; if (left > max) return false; while (left > 0) { int g = s.Read(b, 0, (int)Math.Min(b.Length, left)); if (g <= 0) return false; o.Write(b, 0, g); left -= g; } return true; }
            long all = 0; while (true)
            {
                StringBuilder l = new StringBuilder(); int c; while ((c = s.ReadByte()) != '\n') { if (c < 0 || l.Length > 64) return false; if (c != '\r') l.Append((char)c); } long n; if (!long.TryParse(l.ToString().Split(';')[0].Trim(), System.Globalization.NumberStyles.HexNumber, null, out n) || n < 0) return false;
                if (n == 0) return true; if ((all += n) > max) return false; while (n > 0) { int g = s.Read(b, 0, (int)Math.Min(b.Length, n)); if (g <= 0) return false; o.Write(b, 0, g); n -= g; } if (s.ReadByte() != '\r' || s.ReadByte() != '\n') return false;
            }
        }
    }
}
