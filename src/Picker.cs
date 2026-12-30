// A box you type in with a list below it. Clipboard history and file search are both one of these.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace DeskFlip
{
    abstract class PickerForm : Canvas
    {
        protected class Row { public string Title = "", Detail = "", Pc = ""; public Image Pic; public object Tag; }
        const float RH = 54; const int Fit = 8; protected readonly Engine eng; protected readonly TextBox box = new TextBox(); readonly string hint, none; List<Row> rows = new List<Row>(); int at, top; protected IntPtr Before;
        protected PickerForm(Engine e, string title, string hintText, string empty) : base(640, 540)
        {
            eng = e; hint = hintText; none = empty; Text = title; FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; BackColor = Theme.Side;
            box.BorderStyle = BorderStyle.None; box.BackColor = Theme.Side; box.ForeColor = Theme.Text; box.Font = F(18); box.Location = new Point((int)(54 * K), (int)(24 * K)); box.Width = (int)(560 * K); Controls.Add(box); box.TextChanged += delegate { at = top = 0; Typed(); Refill(); };
            Deactivate += delegate { Hide(); };
        }
        protected override CreateParams CreateParams { get { CreateParams c = base.CreateParams; c.ExStyle |= 0x80; return c; } }
        protected abstract List<Row> Find(string q); protected abstract void Pick(Row r); protected virtual void Typed() { } protected virtual void Opened() { } protected virtual string Foot { get { return "Enter to choose, Esc to close"; } }
        public void Open()
        {
            if (Visible) { Hide(); return; } Before = Native.GetForegroundWindow(); Native.POINT c; Native.GetCursorPos(out c); Rectangle m = Screen.FromPoint(new Point(c.X, c.Y)).WorkingArea; foreach (Rectangle r in eng.CurrentLayout.MyRects()) if (r.Contains(c.X, c.Y)) m = r;
            Location = new Point(m.X + (m.Width - Width) / 2, m.Y + (m.Height - Height) / 3); box.Text = ""; at = top = 0; Settle = true; Opened(); Refill(); Show(); Theme.Float(this, 16 * K); Native.SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 3); WindowShare.Raise(Handle, true); Activate(); box.Focus();
        }
        protected void Refill() { rows = Find(box.Text.Trim()); at = Math.Max(0, Math.Min(at, rows.Count - 1)); Invalidate(); }
        void Go(int d) { if (rows.Count == 0) return; at = Math.Max(0, Math.Min(rows.Count - 1, at + d)); if (at < top) top = at; if (at >= top + Fit) top = at - Fit + 1; Invalidate(); }
        void Choose(int i) { if (i < 0 || i >= rows.Count) return; Row r = rows[i]; Hide(); try { Pick(r); } catch (Exception e) { Log.Write(Text + ": " + e.Message); } }
        protected override bool ProcessCmdKey(ref Message m, Keys k)
        {
            if (k == Keys.Escape) { Hide(); return true; } if (k == Keys.Down) { Go(1); return true; } if (k == Keys.Up) { Go(-1); return true; } if (k == Keys.PageDown) { Go(Fit); return true; } if (k == Keys.PageUp) { Go(-Fit); return true; } if (k == Keys.Enter) { Choose(at); return true; }
            return base.ProcessCmdKey(ref m, k);
        }
        protected override void OnMouseWheel(MouseEventArgs e) { top = Math.Max(0, Math.Min(Math.Max(0, rows.Count - Fit), top - Math.Sign(e.Delta) * 2)); Invalidate(); }
        protected override void Paint_()
        {
            Glyph("search", 24, 26, 18, Theme.Muted); if (box.Text == "") Text_(hint, R(54, 52, 560, 18), 12.5f, Theme.Faint); Rule(0, 76, W); float y = 84;
            if (rows.Count == 0) Text_(box.Text == "" ? none : "Nothing matches", R(0, 84, W, 180), 14, Theme.Muted, false, Mid);
            for (int i = top; i < rows.Count && i < top + Fit; i++, y += RH)
            {
                Row r = rows[i]; int n = i; int st = Click_("r" + i, R(10, y, W - 20, RH - 4), delegate { Choose(n); }, 10); if (i == at || st > 0) Box(R(10, y, W - 20, RH - 4), i == at ? Theme.Raised : Theme.Panel, 10); Color c = Theme.Pc(r.Pc);
                if (r.Pic != null) { RectangleF b = S(R(22, y + 7, 52, 36)); float k = Math.Min(b.Width / r.Pic.Width, b.Height / r.Pic.Height); G.DrawImage(r.Pic, b.X + (b.Width - r.Pic.Width * k) / 2, b.Y + (b.Height - r.Pic.Height * k) / 2, r.Pic.Width * k, r.Pic.Height * k); } else Box(R(28, y + 21, 9, 9), c, 4.5f);
                float x = r.Pic != null ? 88 : 54; Text_(r.Title, R(x, y + 5, W - x - 30, 22), 14, Theme.Text, true); Text_(r.Detail, R(x, y + 26, W - x - 30, 18), 12.5f, Theme.Muted);
            }
            Text_(Foot, R(24, H - 32, W - 48, 22), 12.5f, Theme.Faint);
        }
    }

    // ---- everything copied lately, on any PC this one shares its clipboard with. In memory only.

    class Copied { public string Text; public byte[] Png; public Image Small; public string From = ""; public DateTime At = DateTime.Now; }
    class HistoryForm : PickerForm
    {
        public HistoryForm(Engine e) : base(e, "Clipboard history", "Search what you've copied", "Nothing copied yet. Passwords from password managers are never kept.") { }
        static string One(string s) { StringBuilder b = new StringBuilder(); foreach (char c in s.Trim()) { if (b.Length > 160) break; if (c == '\r' || c == '\n' || c == '\t' || c == ' ') { if (b.Length > 0 && b[b.Length - 1] != ' ') b.Append(' '); } else b.Append(c); } return b.ToString(); }
        static string Ago(DateTime t) { double m = (DateTime.Now - t).TotalMinutes; return m < 1 ? "just now" : m < 60 ? (int)m + " min ago" : m < 1440 ? "at " + t.ToString("HH:mm") : t.ToString("d MMM HH:mm"); }
        protected override string Foot { get { return "Enter to paste, Esc to close. Kept until DeskFlip restarts."; } }
        protected override List<Row> Find(string q)
        {
            List<Row> l = new List<Row>(); foreach (Copied c in eng.Clip.Lately()) { if (q != "" && (c.Text == null || c.Text.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0)) continue; Row r = new Row(); r.Tag = c; r.Pc = c.From; r.Pic = c.Small; r.Title = c.Text != null ? One(c.Text) : "Picture"; r.Detail = c.From + ", " + Ago(c.At); l.Add(r); } return l;
        }
        protected override void Pick(Row r)
        {
            Copied c = (Copied)r.Tag; eng.Clip.PutBack(c); IntPtr b = Before; if (b == IntPtr.Zero) return; WindowShare.Raise(b, true);
            ThreadPool.QueueUserWorkItem(delegate { Thread.Sleep(180); Injector.Key(0xA2, 0x1D, false, false); Injector.Key(0x56, 0x2F, false, false); Thread.Sleep(30); Injector.Key(0x56, 0x2F, false, true); Injector.Key(0xA2, 0x1D, false, true); });
        }
    }

    // ---- files by name, on every PC

    class Hit { public string Pc = "", Path = ""; public long Size; public DateTime At; }
    static class FileIndex
    {
        static readonly object gate = new object(); static List<Hit> all = new List<Hit>(); static HashSet<string> paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase); static DateTime made; static bool making;
        static readonly HashSet<string> skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "node_modules", ".git", "__pycache__", "$RECYCLE.BIN" };
        public static List<string> Roots()
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); List<string> l = new List<string>();
            foreach (string s in new string[] { Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), Path.Combine(home, "Downloads"), Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), Environment.GetFolderPath(Environment.SpecialFolder.MyMusic) })
                if (s != "" && Directory.Exists(s) && !l.Exists(delegate(string x) { return string.Equals(x, s, StringComparison.OrdinalIgnoreCase) || s.StartsWith(x + "\\", StringComparison.OrdinalIgnoreCase); })) l.Add(s);
            return l;
        }
        static void Walk(string d, List<Hit> l, int deep)
        {
            if (deep > 12 || l.Count >= 150000) return;
            try { foreach (FileInfo f in new DirectoryInfo(d).GetFiles()) { if ((f.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue; Hit h = new Hit(); h.Path = f.FullName; h.Size = f.Length; h.At = f.LastWriteTime; l.Add(h); } } catch { }
            try { foreach (DirectoryInfo s in new DirectoryInfo(d).GetDirectories()) if ((s.Attributes & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint)) == 0 && !skip.Contains(s.Name)) Walk(s.FullName, l, deep + 1); } catch { }
        }
        public static void Refresh(bool wait)
        {
            lock (gate) { if (making || (DateTime.UtcNow - made).TotalMinutes < 2) return; making = true; }
            WaitCallback go = delegate { List<Hit> l = new List<Hit>(); try { foreach (string r in Roots()) Walk(r, l, 0); } catch { } l.Sort(delegate(Hit a, Hit b) { return b.At.CompareTo(a.At); }); HashSet<string> p = new HashSet<string>(StringComparer.OrdinalIgnoreCase); foreach (Hit h in l) p.Add(h.Path); lock (gate) { all = l; paths = p; made = DateTime.UtcNow; making = false; } };
            if (wait) go(null); else ThreadPool.QueueUserWorkItem(go);
        }
        public static bool Match(string name, string[] words) { foreach (string w in words) if (name.IndexOf(w, StringComparison.OrdinalIgnoreCase) < 0) return false; return true; }
        public static List<Hit> Search(string q, int max) { List<Hit> l = new List<Hit>(), a; lock (gate) a = all; string[] w = q.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); if (w.Length == 0) return l; foreach (Hit h in a) if (Match(Path.GetFileName(h.Path), w)) { l.Add(h); if (l.Count >= max) break; } return l; }
        // Another PC can only fetch what a search could have shown it.
        public static bool Knows(string p) { lock (gate) return paths.Contains(p); }
    }
    class FindForm : PickerForm
    {
        readonly Dictionary<string, List<Hit>> there = new Dictionary<string, List<Hit>>(); string asked = ""; readonly System.Windows.Forms.Timer wait = new System.Windows.Forms.Timer();
        public FindForm(Engine e) : base(e, "Find a file", "Desktop, Documents, Downloads, Pictures, Videos and Music, on every PC", "Type part of a file's name")
        {
            wait.Interval = 220; wait.Tick += delegate { wait.Stop(); asked = box.Text.Trim(); lock (there) there.Clear(); if (asked == "") return; Packet k = new Packet(Msg.Find); k.W.Write(asked); foreach (Peer p in eng.Net.All()) p.Send(k); };
            e.Found = delegate(string pc, string q, List<Hit> l) { try { BeginInvoke((Action)delegate { if (q != asked) return; lock (there) there[pc] = l; Refill(); }); } catch { } };
        }
        protected override string Foot { get { return "Enter to open. A file on another PC is copied to Downloads here first."; } }
        protected override void Opened() { lock (there) there.Clear(); FileIndex.Refresh(false); Packet k = new Packet(Msg.Find); k.W.Write(""); foreach (Peer p in eng.Net.All()) p.Send(k); }      // so it's ready by the time you've typed
        protected override void Typed() { wait.Stop(); wait.Start(); }
        static string Size_(long n) { return n >= 1 << 30 ? (n / (double)(1 << 30)).ToString("0.0") + " GB" : n >= 1 << 20 ? (n >> 20) + " MB" : Math.Max(1, n >> 10) + " KB"; }
        protected override List<Row> Find(string q)
        {
            List<Hit> l = new List<Hit>(); foreach (Hit h in FileIndex.Search(q, 60)) { Hit c = new Hit(); c.Pc = eng.Cfg.Name; c.Path = h.Path; c.Size = h.Size; c.At = h.At; l.Add(c); } string[] w = q.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); lock (there) foreach (List<Hit> t in there.Values) foreach (Hit h in t) if (w.Length > 0 && FileIndex.Match(Path.GetFileName(h.Path), w)) l.Add(h);
            l.Sort(delegate(Hit a, Hit b) { return b.At.CompareTo(a.At); }); List<Row> o = new List<Row>(); foreach (Hit h in l) { Row r = new Row(); r.Tag = h; r.Pc = h.Pc; r.Title = Path.GetFileName(h.Path); r.Detail = h.Pc + ", " + Path.GetFileName(Path.GetDirectoryName(h.Path)) + ", " + Size_(h.Size) + ", " + h.At.ToString("d MMM yyyy"); o.Add(r); } return o;
        }
        protected override void Pick(Row r)
        {
            Hit h = (Hit)r.Tag; if (Theme.Same(h.Pc, eng.Cfg.Name)) { Process.Start("explorer.exe", "\"" + h.Path + "\""); return; }      // Explorer opens it as you, not as administrator
            Peer p = eng.Net.Find(h.Pc); if (p == null) return; Packet k = new Packet(Msg.Fetch); k.W.Write(h.Path); p.Send(k); eng.Hud("Fetching " + r.Title, "From " + h.Pc + " to your Downloads.", false);
        }
    }

    partial class Engine
    {
        public Action<string, string, List<Hit>> Found;
        void OnFind(Peer p, string q)
        {
            if (!Cfg.ShareFiles) return; ThreadPool.QueueUserWorkItem(delegate
            {
                FileIndex.Refresh(true); if (q == "" || q.Length > 200) return; List<Hit> l = FileIndex.Search(q, 60); Packet k = new Packet(Msg.FoundFiles); k.W.Write(q); k.W.Write(l.Count); foreach (Hit h in l) { k.W.Write(h.Path); k.W.Write(h.Size); k.W.Write(h.At.Ticks); } try { Net.SendBulk(p, 1, k); } catch { }
            });
        }
        void OnFound(Peer p, BinaryReader r)
        {
            string q = r.ReadString(); int n = Math.Min(60, r.ReadInt32()); List<Hit> l = new List<Hit>(); for (int i = 0; i < n; i++) { Hit h = new Hit(); h.Pc = p.Name; h.Path = r.ReadString(); h.Size = r.ReadInt64(); long t = r.ReadInt64(); if (t > 0 && t < DateTime.MaxValue.Ticks) h.At = new DateTime(t); if (h.Path.IndexOfAny(Path.GetInvalidPathChars()) < 0) l.Add(h); } if (Found != null) Found(p.Name, q, l);
        }
        void OnFetch(Peer p, string path) { if (Cfg.ShareFiles && Hands != null && FileIndex.Knows(path) && File.Exists(path)) { Journal.Write(p.Name + " fetched " + Path.GetFileName(path)); Hands.Give(p, new string[] { path }, Msg.CarryDone, null); } }
    }
}
