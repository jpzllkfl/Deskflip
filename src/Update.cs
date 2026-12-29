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
[assembly: AssemblyVersion(DeskFlip.Updater.Version)]

namespace DeskFlip
{
    class Updater
    {
        public const string Version = "4.1.0", Repo = "jpzllkfl/Deskflip";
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
                    if (m % 360 == 0) Check(false);
                    // By itself only while nobody is around.
                    if (Ready && eng.Cfg.AutoUpdate && Idle() > 600) Install(false);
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

        public bool Check(bool asked)
        {
            if (asked) Say("Checking...");
            try
            {
                // The highest version number wins, whatever else has been published.
                object o = null; System.Version v = null; bool any = false; List<object> all = Json.Parse(Encoding.UTF8.GetString(Bytes(Api, 8000000))) as List<object>; if (all == null) throw new IOException("GitHub's answer made no sense");
                foreach (object x in all) { System.Version n = Number(Json.Text(x, "tag_name")); if (n == null || Json.Yes(x, "draft") || Json.Yes(x, "prerelease")) continue; any = true; if (v == null || n > v) { v = n; o = x; } }
                if (!any) { Ready = false; Say("Nothing has been released yet."); return false; }
                if (v <= Number(Version)) { Ready = false; Say("You have the newest version."); return false; }
                url = digest = null;
                foreach (object a in Json.List(o, "assets")) if (Json.Text(a, "name") == "DeskFlip.zip") { url = Json.Text(a, "browser_download_url"); digest = Json.Text(a, "digest"); }
                if (string.IsNullOrEmpty(url) || digest == null || !digest.StartsWith("sha256:")) { Say("Version " + v + " is still being put together. Try again in a few minutes."); return false; }
                Newest = v.ToString(); Ready = true; Say("Version " + v + " is ready."); return true;
            }
            catch (WebException e) { HttpWebResponse r = e.Response as HttpWebResponse; Say(r != null && r.StatusCode == HttpStatusCode.NotFound ? "Nothing has been released yet." : "Couldn't reach GitHub."); if (r == null || r.StatusCode != HttpStatusCode.NotFound) Log.Write("Update check: " + e.Message); }
            catch (Exception e) { Say("The update check didn't work."); Log.Write("Update check: " + e.Message); }
            return false;
        }

        public void CheckAsync() { ThreadPool.QueueUserWorkItem(delegate { Check(true); }); }
        // Every PC fetches it from GitHub for itself, so one PC can't pass another something odd.
        public void InstallEverywhere() { foreach (Peer p in eng.Net.All()) p.Send(new Packet(Msg.Update)); ThreadPool.QueueUserWorkItem(delegate { Thread.Sleep(400); Install(true); }); }
        public void Asked() { ThreadPool.QueueUserWorkItem(delegate { if (Check(false)) Install(false); }); }

        void Install(bool asked)
        {
            if (Interlocked.Exchange(ref busy, 1) == 1) return;
            try
            {
                if (!Ready && !Check(asked)) return;
                Say("Downloading version " + Newest + "..."); byte[] zip = Bytes(url, 60000000);
                using (SHA256 h = SHA256.Create()) if ("sha256:" + BitConverter.ToString(h.ComputeHash(zip)).Replace("-", "").ToLowerInvariant() != digest.ToLowerInvariant()) throw new IOException("the download doesn't match what GitHub published");
                Dictionary<string, byte[]> got = Unzip(zip); if (!got.ContainsKey(files[0])) throw new IOException("the download has no DeskFlip.exe");
                Say("Installing..."); Swap(Dir, got); Log.Write("Updated from " + Version + " to " + Newest); tray.RestartSoon();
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
