// Updates, from this project's releases on GitHub. One click updates every connected PC.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("DeskFlip")]
[assembly: AssemblyProduct("DeskFlip")]
[assembly: AssemblyDescription("DeskFlip: one keyboard, mouse and set of monitors for all your PCs")]
[assembly: AssemblyCompany("DeskFlip, github.com/jpzllkfl/Deskflip")]
[assembly: AssemblyCopyright("MIT licence")]
[assembly: AssemblyVersion(DeskFlip.Updater.Version)]

namespace DeskFlip
{
    class Updater
    {
        public const string Version = "5.7.0", Repo = "jpzllkfl/Deskflip";
        // The public half of the key that releases are signed with. While it's empty, signatures aren't asked for. See docs/releasing.md.
        public const string SignKey = "";
#if UPDATETEST
        const string Api = "http://127.0.0.1:47899/releases";      // tests/smoke.ps1 stands in for GitHub
#else
        const string Api = "https://api.github.com/repos/" + Repo + "/releases?per_page=30";
#endif
        static readonly string[] files = { "DeskFlip.exe", "DeskFlipHand.exe" };
        readonly Engine eng; readonly Tray tray; string url, digest; int busy; volatile bool stop;
        public volatile bool Ready; public volatile string Newest = "", Note = "";
        public event Action Changed;
        public Updater(Engine e, Tray t) { eng = e; tray = t; }
        void Say(string s) { Note = s; Action c = Changed; if (c != null) c(); }

        static string Dir { get { return Path.GetDirectoryName(Application.ExecutablePath); } }

        public void Start(bool now)
        {
            foreach (string f in files) try { File.Delete(Path.Combine(Dir, f + ".old")); } catch { }
            Thread t = new Thread(delegate()
            {
                Thread.Sleep(now ? 3000 : 20000); if (now) Install(false);
                for (int m = 0; !stop; m++)
                {
                    if (m % 360 == 0 && eng.Cfg.AutoUpdate) Check(false);
                    // By itself only while nobody is around.
                    if (Ready && eng.Cfg.AutoUpdate && Newest != eng.Cfg.SkipVersion && Idle() > 600) Install(false);
                    Thread.Sleep(60000);
                }
            }); t.IsBackground = true; t.Name = "updates"; t.Start();
        }
        public void Stop() { stop = true; }
        static int Idle() { Native.LASTINPUT l = new Native.LASTINPUT(); l.cb = Marshal.SizeOf(typeof(Native.LASTINPUT)); return Native.GetLastInputInfo(ref l) ? unchecked(Environment.TickCount - l.time) / 1000 : 0; }

        static HttpWebRequest Ask(string u)
        {
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;     // TLS 1.2
#if !UPDATETEST
            if (!u.StartsWith("https://")) throw new IOException("not a secure address");
#endif
            HttpWebRequest r = (HttpWebRequest)WebRequest.Create(u); r.UserAgent = "DeskFlip/" + Version; r.Timeout = 20000; r.Accept = u.Contains("api.github.com") ? "application/vnd.github+json" : "*/*"; return r;
        }
        static byte[] Bytes(string u, int max)
        {
            using (WebResponse w = Ask(u).GetResponse()) using (Stream s = w.GetResponseStream()) { MemoryStream m = new MemoryStream(); byte[] b = new byte[65536]; int n; while ((n = s.Read(b, 0, b.Length)) > 0) { m.Write(b, 0, n); if (m.Length > max) throw new IOException("bigger than expected"); } return m.ToArray(); }
        }

        // Version numbers from a release name like v4.1.0. Null if it isn't one.
        public static Version Number(string tag) { System.Version v; string t = (tag ?? "").Trim().TrimStart('v', 'V'); return System.Version.TryParse(t.IndexOf('.') < 0 ? t + ".0" : t, out v) ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : null; }

        public class Release { public System.Version Version; public string Tag = "", Url = "", Digest = "", Signature = "", When = ""; public bool Test; }
        public static byte[] Fetch(string u, int max) { return Bytes(u, max); }
        public static List<Release> Releases()
        {
            List<object> all = Json.Parse(Encoding.UTF8.GetString(Bytes(Api, 8000000))) as List<object>; if (all == null) throw new IOException("GitHub's answer made no sense"); List<Release> l = new List<Release>();
            foreach (object x in all)
            {
                Release r = new Release(); r.Tag = Json.Text(x, "tag_name"); r.Version = Number(r.Tag); if (r.Version == null || Json.Yes(x, "draft")) continue; r.Test = Json.Yes(x, "prerelease"); r.When = Json.Text(x, "published_at").Replace("T", " ").Replace("Z", " UTC");
                foreach (object a in Json.List(x, "assets")) { string n = Json.Text(a, "name"), u = Json.Text(a, "browser_download_url"); if (n == "DeskFlip.zip" && Json.Text(a, "digest").StartsWith("sha256:")) { r.Url = u; r.Digest = Json.Text(a, "digest"); } if (n == "DeskFlip.zip.sig") r.Signature = u; }
                l.Add(r);
            }
            return l;
        }

        // With a number: that version, because one of your other PCs is moving to it. They all have to match.
        public bool Check(bool asked, System.Version only = null)
        {
            if (asked) Say("Checking...");
            try
            {
                // The highest version number wins, whatever else has been published.
                Release o = null; foreach (Release r in Releases()) if (only != null ? r.Version == only : (!r.Test || eng.Cfg.TestVersions) && (o == null || r.Version > o.Version)) o = r;
                if (o == null) { Ready = false; Say("Nothing has been released yet."); return false; }
                if (o.Version <= Number(Version)) { Ready = false; Say("You have the newest version."); return false; }
                url = o.Url; digest = o.Digest; sig = o.Signature; Newest = o.Version.ToString();
                if (url == "") { Ready = false; Say("Version " + Newest + " is still being put together. Try again in a few minutes."); Log.Write("Version " + Newest + " has no program attached yet"); return false; }
                if (SignKey != "" && sig == "") { Ready = false; Say("Version " + Newest + " is waiting to be signed."); Log.Write("Version " + Newest + " isn't signed yet"); if (Signing.HasKey && told != Newest) { told = Newest; eng.Hud("DeskFlip " + Newest + " needs your signature", "No PC will install it until you sign it. Run DeskFlip.exe /signing.", true); } return false; }
                Ready = true; Say((o.Test ? "Test version " : "Version ") + Newest + " is ready."); return true;
            }
            catch (WebException e) { HttpWebResponse r = e.Response as HttpWebResponse; Say(r != null && r.StatusCode == HttpStatusCode.NotFound ? "Nothing has been released yet." : "Couldn't reach GitHub."); Log.Write("Update check: " + e.Message); }
            catch (Exception e) { Say("The update check didn't work."); Log.Write("Update check: " + e.Message); }
            return false;
        }
        string sig = "", told = "";

        public void CheckAsync() { Later.Do(delegate { Check(true); }); }
        // Every PC fetches it from GitHub for itself, so one PC can't pass another something odd.
        static Packet Go(string v) { Packet k = new Packet(Msg.Update); k.W.Write(v); return k; }
        public static Packet To(string v) { return Go(v); }
        public void InstallEverywhere() { string v = Newest; foreach (Peer p in eng.Net.All()) p.Send(Go(v)); Later.Do(delegate { Thread.Sleep(400); Install(true); }); }
        public void Asked(string v)
        {
            System.Version to = Number(v); Later.Do(delegate { if (to != null && to < Number(Version)) { if (to.ToString() == Before) GoBack(); return; } if (Check(false, to)) Install(false); });
        }

        // ---- going back to the version that was here before

        static string Kept { get { return Path.Combine(Dir, "previous"); } }
        static string before;
        // The version kept from before this one, or nothing.
        public static string Before { get { if (before == null) { before = ""; try { System.Version v = Number(System.Diagnostics.FileVersionInfo.GetVersionInfo(Path.Combine(Kept, files[0])).FileVersion); if (v != null && v < Number(Version)) before = v.ToString(); } catch { } } return before; } }
        static void Keep() { Directory.CreateDirectory(Kept); foreach (string f in files) { string p = Path.Combine(Dir, f); if (File.Exists(p)) File.Copy(p, Path.Combine(Kept, f), true); } }
        public void GoBackEverywhere() { string v = Before; if (v == "") return; foreach (Peer p in eng.Net.All()) p.Send(Go(v)); Later.Do(delegate { Thread.Sleep(400); GoBack(); }); }
        void GoBack()
        {
            if (Before == "" || Interlocked.Exchange(ref busy, 1) == 1) return;
            try
            {
                Dictionary<string, byte[]> got = new Dictionary<string, byte[]>(); foreach (string f in files) { string p = Path.Combine(Kept, f); if (File.Exists(p)) got[f] = File.ReadAllBytes(p); }
                Swap(Dir, got); eng.Cfg.SkipVersion = Version; eng.Cfg.Save(); Log.Write("Went back from " + Version + " to " + Before); tray.RestartSoon();
            }
            catch (Exception e) { Log.Write("Going back: " + e.Message); eng.Hud("Couldn't go back", e.Message, true); } finally { busy = 0; }
        }

        void Install(bool asked)
        {
            if (Interlocked.Exchange(ref busy, 1) == 1) return;
            try
            {
                if (!Ready && !Check(asked)) return;
                Say("Downloading version " + Newest + "..."); byte[] zip = Bytes(url, 60000000);
                using (SHA256 h = SHA256.Create()) if ("sha256:" + BitConverter.ToString(h.ComputeHash(zip)).Replace("-", "").ToLowerInvariant() != digest.ToLowerInvariant()) throw new IOException("the download doesn't match what GitHub published");
                // GitHub vouches for the download. Only the signature vouches for who made it.
                if (SignKey != "") { bool ok = false; if (sig != "") { string b = Encoding.ASCII.GetString(Bytes(sig, 10000)).Trim(); try { ok = Identity.Check(SignKey, Signing.Statement(Newest, digest.Substring(7)), Convert.FromBase64String(b)); } catch (FormatException) { } } if (!ok) throw new IOException("it isn't signed by DeskFlip's developer"); }
                Dictionary<string, byte[]> got = Unzip(zip); if (!got.ContainsKey(files[0])) throw new IOException("the download has no DeskFlip.exe");
                Say("Installing..."); try { Keep(); } catch (Exception e) { Log.Write("Keeping this version: " + e.Message); } Swap(Dir, got); Log.Write("Updated from " + Version + " to " + Newest); tray.RestartSoon();
            }
            catch (Exception e) { Log.Write("Update: " + e.Message); Say("The update didn't install: " + e.Message); if (asked) eng.Hud("The update didn't install", e.Message, true); }
            finally { busy = 0; }
        }
        public static Dictionary<string, byte[]> Unzip(byte[] zip)
        {
            Dictionary<string, byte[]> got = new Dictionary<string, byte[]>();
            using (ZipArchive z = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read))
                foreach (ZipArchiveEntry e in z.Entries) foreach (string f in files) if (e.Name == f && e.Length < 50000000) using (Stream s = e.Open()) { MemoryStream m = new MemoryStream(); s.CopyTo(m); got[f] = m.ToArray(); }
            return got;
        }
        // Windows lets a running program be renamed, just not overwritten. If anything fails, put it all back.
        public static void Swap(string dir, Dictionary<string, byte[]> got)
        {
            foreach (KeyValuePair<string, byte[]> f in got) File.WriteAllBytes(Path.Combine(dir, f.Key + ".new"), f.Value);
            List<string> done = new List<string>();
            try
            {
                foreach (string f in got.Keys)
                {
                    string p = Path.Combine(dir, f), old = p + ".old"; if (File.Exists(old)) File.Delete(old);
                    if (File.Exists(p)) File.Move(p, old); done.Add(p); File.Move(p + ".new", p);
                }
            }
            catch { foreach (string p in done) try { if (File.Exists(p)) File.Delete(p); File.Move(p + ".old", p); } catch { } throw; }
        }
    }
}
