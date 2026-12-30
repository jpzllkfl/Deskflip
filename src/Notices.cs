// What Windows notified you of on one PC, shown on the one you're using. Off until it's turned on, on the PC the notifications
// come from. Windows keeps them in a small database in your own profile, and this reads it; nothing is changed or written there.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Xml;

namespace DeskFlip
{
    class Notice { public string Pc = "", App = "", Title = "", Body = ""; public DateTime At = DateTime.Now; }

    static class Toasts
    {
        const string L = "winsqlite3.dll";
        [DllImport(L)] static extern int sqlite3_open_v2(byte[] f, out IntPtr d, int flags, IntPtr v); [DllImport(L)] static extern int sqlite3_close(IntPtr d); [DllImport(L)] static extern int sqlite3_busy_timeout(IntPtr d, int ms);
        [DllImport(L)] static extern int sqlite3_prepare_v2(IntPtr d, byte[] s, int n, out IntPtr st, IntPtr t); [DllImport(L)] static extern int sqlite3_step(IntPtr s); [DllImport(L)] static extern int sqlite3_finalize(IntPtr s); [DllImport(L)] static extern int sqlite3_bind_int64(IntPtr s, int i, long v);
        [DllImport(L)] static extern IntPtr sqlite3_column_blob(IntPtr s, int c); [DllImport(L)] static extern int sqlite3_column_bytes(IntPtr s, int c); [DllImport(L)] static extern long sqlite3_column_int64(IntPtr s, int c);
        static byte[] Z(string s) { return Encoding.UTF8.GetBytes(s + "\0"); }
        static string S(IntPtr s, int c) { int n = sqlite3_column_bytes(s, c); if (n <= 0 || n > 200000) return ""; byte[] b = new byte[n]; Marshal.Copy(sqlite3_column_blob(s, c), b, 0, n); return Encoding.UTF8.GetString(b).TrimEnd('\0'); }
        // Everything newer than this one. With -1, only finds out which is the newest.
        public static List<Notice> Since(ref long last)
        {
            List<Notice> l = new List<Notice>();
#if SIM
            string sim = Path.Combine(Config.Dir, "toasts.txt"); string[] all = File.Exists(sim) ? File.ReadAllLines(sim) : new string[0]; for (long i = Math.Max(0, last); last >= 0 && i < all.Length; i++) { string[] x = all[i].Split('|'); Notice n = new Notice(); n.App = x[0]; n.Title = x[1]; n.Body = x[2]; l.Add(n); } last = all.Length; return l;
#else
            string f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft\\Windows\\Notifications\\wpndatabase.db"); if (!File.Exists(f)) return l; IntPtr d, s;
            if (sqlite3_open_v2(Z(f), out d, 1, IntPtr.Zero) != 0) { sqlite3_close(d); return l; }
            try
            {
                sqlite3_busy_timeout(d, 500);
                if (last < 0) { if (sqlite3_prepare_v2(d, Z("select max(Id) from Notification"), -1, out s, IntPtr.Zero) != 0) return l; if (sqlite3_step(s) == 100) last = sqlite3_column_int64(s, 0); sqlite3_finalize(s); return l; }
                if (sqlite3_prepare_v2(d, Z("select n.Id, h.PrimaryId, n.Payload from Notification n join NotificationHandler h on h.RecordId = n.HandlerId where n.Type = 'toast' and n.Id > ? order by n.Id limit 20"), -1, out s, IntPtr.Zero) != 0) return l;
                sqlite3_bind_int64(s, 1, last); while (sqlite3_step(s) == 100) { last = Math.Max(last, sqlite3_column_int64(s, 0)); string id = S(s, 1); Notice n = Read(S(s, 2)); if (n != null) { n.App = Called(id); l.Add(n); } } sqlite3_finalize(s); return l;
            }
            finally { sqlite3_close(d); }
#endif
        }
        // The words in it, or null if there are none.
        public static Notice Read(string xml)
        {
            try
            {
                XmlReaderSettings o = new XmlReaderSettings(); o.DtdProcessing = DtdProcessing.Prohibit; o.XmlResolver = null; XmlDocument x = new XmlDocument(); x.XmlResolver = null; using (XmlReader r = XmlReader.Create(new StringReader(xml), o)) x.Load(r);
                XmlNode b = x.SelectSingleNode("/*[local-name()='toast']/*[local-name()='visual']/*[local-name()='binding']"); if (b == null) return null; List<string> t = new List<string>();
                foreach (XmlNode n in b.SelectNodes(".//*[local-name()='text']")) { XmlAttribute p = n.Attributes["placement"]; string s = n.InnerText.Trim(); if (s != "" && (p == null || p.Value != "attribution")) t.Add(s); }
                if (t.Count == 0) return null; Notice q = new Notice(); q.Title = Cut(t[0], 200); t.RemoveAt(0); q.Body = Cut(string.Join("  ", t.ToArray()), 1000); return q;
            }
            catch (XmlException) { return null; }
        }
        public static string Cut(string s, int n) { StringBuilder b = new StringBuilder(); foreach (char c in s) { if (b.Length >= n) break; b.Append(c < ' ' ? ' ' : c); } return b.ToString().Trim(); }

        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IItem { void a(); void b(); [PreserveSig] int GetDisplayName(uint how, out IntPtr name); }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)] static extern int SHCreateItemFromParsingName(string path, IntPtr ctx, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IItem item);
        static readonly Dictionary<string, string> names = new Dictionary<string, string>();
        // The name in the Start menu, or the readable part of the program's id.
        public static string Called(string id)
        {
            string n; if (names.TryGetValue(id, out n)) return n;
            try { Guid g = new Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"); IItem i; if (SHCreateItemFromParsingName("shell:AppsFolder\\" + id, IntPtr.Zero, ref g, out i) >= 0) { IntPtr p; if (i.GetDisplayName(0, out p) >= 0) { n = Marshal.PtrToStringUni(p); Marshal.FreeCoTaskMem(p); } Marshal.ReleaseComObject(i); } } catch { }
            if (string.IsNullOrEmpty(n)) n = Plain(id); names[id] = n = Cut(n, 60); return n;
        }
        public static string Plain(string id)
        {
            int k = id.IndexOf('!'); if (k > 0) id = id.Substring(0, k); k = id.LastIndexOf('\\'); if (k >= 0) id = id.Substring(k + 1); if (id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) id = id.Substring(0, id.Length - 4); k = id.IndexOf('_'); if (k > 0) id = id.Substring(0, k);
            string[] p = id.Split('.'); for (int i = p.Length - 1; i >= 0; i--) if (p[i].Length > 1 && p[i][0] != '{') return p[i]; return "Windows";
        }
    }

    partial class Engine
    {
        readonly List<Notice> notices = new List<Notice>(); long lastToast = -1; Timer toastTimer, toastGone; int toasting; public Action ShowNotices;
        public Notice[] Notices() { lock (notices) return notices.ToArray(); }
        void Keep(Notice n) { lock (notices) { notices.Insert(0, n); if (notices.Count > 200) notices.RemoveAt(200); } }
        // Looks every second and a half, and only while it's turned on.
        public void WatchToasts()
        {
            toastTimer = new Timer(delegate
            {
                if (Interlocked.Exchange(ref toasting, 1) == 1) return;
                try
                {
                    if (!Cfg.ShareNotes || Gate) { lastToast = -1; return; } 
                    foreach (Notice n in Toasts.Since(ref lastToast))
                    {
                        n.Pc = Cfg.Name; Keep(n);
                        foreach (Peer p in Net.All()) if (Trust.Can(p, May.Notes)) { Packet k = new Packet(Msg.Notice); k.W.Write(n.App); k.W.Write(n.Title); k.W.Write(n.Body); try { Net.SendBulk(p, 2, k); } catch (IOException) { } }
                    }
                }
                catch (Exception e) { Log.Write("Notifications: " + e.Message); } finally { toasting = 0; }
            }, null, 3000, 1500);
        }
        void OnNotice(Peer p, BinaryReader r)
        {
            Notice n = new Notice(); n.Pc = p.Name; n.App = Toasts.Cut(r.ReadString(), 60); n.Title = Toasts.Cut(r.ReadString(), 200); n.Body = Toasts.Cut(r.ReadString(), 1000); Keep(n);
            // If that PC is on a screen, Windows has shown it there already. And only the PC in use says so.
            if (IsNear(p) && layout.Shows(p.Name) || !Same(focus, Cfg.Name) || ShowPill == null) return;
            Pill x = new Pill(); x.Key = "notice"; x.Pc = p.Name; x.Title = n.Title; x.Detail = p.Name + ", " + n.App + (n.Body == "" ? "" : ": " + n.Body); x.Button = "All"; x.Do = delegate { DropPill("notice"); if (ShowNotices != null) ShowNotices(); }; ShowPill(x);
            lock (notices) { if (toastGone != null) toastGone.Dispose(); toastGone = new Timer(delegate { DropPill("notice"); }, null, 8000, Timeout.Infinite); }
        }
    }

    class NoticesForm : PickerForm
    {
        public NoticesForm(Engine e) : base(e, "Notifications", "Search notifications from your PCs", "Nothing yet. On each PC whose notifications you want here, turn on Notifications in Settings.") { }
        protected override string Foot { get { return "Enter to go to that PC, Esc to close. Kept until DeskFlip restarts."; } }
        protected override List<Row> Find(string q)
        {
            List<Row> l = new List<Row>(); foreach (Notice n in eng.Notices()) { if (q != "" && (n.Pc + " " + n.App + " " + n.Title + " " + n.Body).IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue; Row r = new Row(); r.Tag = n; r.Pc = n.Pc; r.Title = n.Title; r.Detail = n.Pc + ", " + n.App + ", " + n.At.ToString("HH:mm") + (n.Body == "" ? "" : ". " + n.Body); l.Add(r); } return l;
        }
        protected override void Pick(Row r) { Notice n = (Notice)r.Tag; if (!Theme.Same(n.Pc, eng.Cfg.Name)) eng.Run("show " + n.Pc + " 1"); }
    }
}
