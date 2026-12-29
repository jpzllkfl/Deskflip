// Clipboard that follows you: text, formatted text, pictures and files.
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace DeskFlip
{
    class ClipShare
    {
        const int Part = 1 << 19;
        readonly Engine eng; readonly Control ui; readonly Config cfg;
        readonly object sending = new object();
        int job;
        public static string Incoming { get { return Path.Combine(Environment.GetEnvironmentVariable("DESKFLIP_DIR") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeskFlip"), "Incoming"); } }

        // Files on their way to a drag or a PC in the dock, rather than the clipboard.
        public void SendFiles(Peer p, string[] files, string token)
        {
            Data d = new Data(); d.Files = files; d.Token = token;
            ThreadPool.QueueUserWorkItem(delegate { lock (sending) try { Send(p, d, Interlocked.Increment(ref carry)); } catch (Exception e) { Log.Write("Files to " + p.Name + ": " + e.Message); eng.Hud("Those files didn't make it", e.Message, true); } });
        }
        int carry = 1 << 30;

        class Data { public string Token = "", Id = ""; public string Text, Html, Rtf; public byte[] Png; public string[] Files; }

        public ClipShare(Engine e, Control c) { eng = e; ui = c; cfg = e.Cfg; ThreadPool.QueueUserWorkItem(delegate { Clean(); }); }

        static void Clean()
        {
            try { foreach (string d in Directory.GetDirectories(Incoming)) if (Directory.GetLastWriteTimeUtc(d) < DateTime.UtcNow.AddDays(-2)) Directory.Delete(d, true); } catch { }
        }

        // Password managers mark what they copy; that never leaves this PC.
        Data Read()
        {
            IDataObject o = Clipboard.GetDataObject();
            if (o == null || o.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing") || o.GetDataPresent("Clipboard Viewer Ignore")) return null;
            if (o.GetDataPresent("CanIncludeInClipboardHistory"))
            {
                MemoryStream f = o.GetData("CanIncludeInClipboardHistory") as MemoryStream;
                if (f != null && f.ReadByte() == 0) return null;
            }
            Data d = new Data();
            if (o.GetDataPresent(DataFormats.FileDrop)) { if (cfg.ShareFiles) d.Files = o.GetData(DataFormats.FileDrop) as string[]; return d; }
            if (o.GetDataPresent(DataFormats.UnicodeText)) d.Text = o.GetData(DataFormats.UnicodeText) as string;
            if (d.Text != null)
            {
                if (o.GetDataPresent(DataFormats.Html)) d.Html = o.GetData(DataFormats.Html) as string;
                if (o.GetDataPresent(DataFormats.Rtf)) d.Rtf = o.GetData(DataFormats.Rtf) as string;
            }
            else if (Clipboard.ContainsImage())
                using (Image i = Clipboard.GetImage()) if (i != null) { MemoryStream ms = new MemoryStream(); i.Save(ms, ImageFormat.Png); d.Png = ms.ToArray(); }
            return d;
        }

        // ---- what's on the clipboard, and which PCs already have it

        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool AddClipboardFormatListener(IntPtr h);
        const string Mark = "DeskFlip.Id";      // on everything we put there ourselves
        readonly object gate = new object(); string id = ""; uint seen; Data cached;
        readonly Dictionary<string, string> has = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, KeyValuePair<string, int>> waiting = new Dictionary<string, KeyValuePair<string, int>>(StringComparer.OrdinalIgnoreCase);

        public void Listen() { try { AddClipboardFormatListener(ui.Handle); } catch { } }
        // Something was copied. Send it along now, so it's there before anyone thinks of pasting.
        int copies;
        public void OnCopied()
        {
            if (!cfg.ShareClipboard || !Look()) return; int n = Interlocked.Increment(ref copies);
            // Programs often put a copy together in several goes.
            ThreadPool.QueueUserWorkItem(delegate { Thread.Sleep(80); if (n != copies) return; foreach (Peer p in eng.Net.All()) if (eng.InUse(p)) Give(p.Name, true); });
        }
        // Notices a change made here. True if there is one that others haven't been offered.
        bool Look()
        {
            uint s = Native.GetClipboardSequenceNumber();
            lock (gate)
            {
                if (s == seen && s != 0) return false; seen = s; bool ours = false; try { ours = Clipboard.ContainsData(Mark); } catch { }
                if (ours) return false; id = cfg.Name + "/" + DateTime.UtcNow.Ticks; cached = null; return true;
            }
        }
        public void SendTo(string to) { if (cfg.ShareClipboard) Give(to, false); }

        // Early: just been copied, so leave the big things until they're wanted.
        void Give(string to, bool early, int go = 0)
        {
            uint s = Native.GetClipboardSequenceNumber(); string had; lock (gate) { has.TryGetValue(to, out had); if (s == seen && had == id && id != "") return; if (!early) waiting[to] = new KeyValuePair<string, int>("", Environment.TickCount); }
            try
            {
                ui.BeginInvoke((Action)delegate
                {
                    Look(); Data d; string now; lock (gate) { now = id; d = cached; string h; if (now == "" || has.TryGetValue(to, out h) && h == now) { Done(to); return; } }
                    if (d == null) { try { d = Read(); } catch (Exception e) { Log.Write("Clipboard: " + e.Message); if (go < 3) { Again(to, early, go); return; } } if (d != null) { d.Id = now; lock (gate) if (id == now) cached = d; } }
                    if (d == null || early && d.Files != null) { Done(to); return; }
                    if (early && (d.Png != null ? d.Png.Length : 0) + ((d.Text ?? "").Length + (d.Html ?? "").Length + (d.Rtf ?? "").Length) * 2L > 6 << 20) return;
                    lock (gate) { has[to] = now; waiting[to] = new KeyValuePair<string, int>(now, Environment.TickCount); }
                    ThreadPool.QueueUserWorkItem(delegate { lock (sending) { if (d.Id != id) { Done(to); return; } try { Send(eng.Net.Find(to), d, Interlocked.Increment(ref job)); } catch (Exception e) { Log.Write("Clipboard to " + to + ": " + e.Message); lock (gate) has.Remove(to); if (go < 2) Again(to, false, go); else Done(to); } } });
                });
            }
            catch { }
        }
        void Again(string to, bool early, int go) { ThreadPool.QueueUserWorkItem(delegate { Thread.Sleep(150); Give(to, early, go + 1); }); }
        void Done(string to) { lock (gate) waiting.Remove(to); }
        // The other PC says whether it has it.
        public void Got(Peer p, string what, bool ok) { lock (gate) { KeyValuePair<string, int> w; if (waiting.TryGetValue(p.Name, out w) && (w.Key == what || w.Key == "")) waiting.Remove(p.Name); if (ok) return; string h; if (has.TryGetValue(p.Name, out h) && h == what) has.Remove(p.Name); } }
        public void Forget(string pc) { lock (gate) { has.Remove(pc); waiting.Remove(pc); } }
        // Something is on its way there right now, and pasting should wait for it.
        public bool Busy(Peer p)
        {
            Version v = Updater.Number(p.App); if (v == null || v < new Version(4, 1, 1)) return false;
            lock (gate) { KeyValuePair<string, int> w; return waiting.TryGetValue(p.Name, out w) && unchecked(Environment.TickCount - w.Value) < 8000; }
        }

        static void WriteStr(BinaryWriter w, string s) { w.Write(s != null); if (s != null) { byte[] b = Encoding.UTF8.GetBytes(s); w.Write(b.Length); w.Write(b); } }
        static string ReadStr(BinaryReader r) { return r.ReadBoolean() ? Encoding.UTF8.GetString(r.ReadBytes(r.ReadInt32())) : null; }

        void Send(Peer p, Data d, int j)
        {
            if (p == null) return;
            MemoryStream ms = new MemoryStream(); BinaryWriter w = new BinaryWriter(ms);
            WriteStr(w, d.Text); WriteStr(w, d.Html); WriteStr(w, d.Rtf);
            w.Write(d.Png != null); if (d.Png != null) { w.Write(d.Png.Length); w.Write(d.Png); }
            w.Flush();
            bool files = d.Files != null && d.Files.Length > 0;
            if (!files && d.Text == null && d.Png == null) return;
            if (ms.Length > 100 << 20) { eng.Hud("Too big to copy across", "That's over 100 MB.", true); return; }

            List<KeyValuePair<string, string>> list = new List<KeyValuePair<string, string>>(); long total = 0;
            skipped = 0;
            if (files)
            {
                foreach (string f in d.Files) Walk(f, Path.GetFileName(f.TrimEnd('\\')), list, ref total);
                if (total > (long)cfg.MaxFileMB << 20) { eng.Hud("Too big to copy across", (total >> 20) + " MB is over the " + cfg.MaxFileMB + " MB limit in Settings.", true); if (d.Token != "") { Packet no = new Packet(Msg.ClipEnd); no.W.Write(j); no.W.Write(d.Token); no.W.Write(false); eng.Net.SendBulk(p, 1, no); } return; }
            }
            Packet k = new Packet(Msg.ClipBegin); k.W.Write(j); k.W.Write(ms.Length); k.W.Write(files); k.W.Write(total); k.W.Write(d.Token); k.W.Write(d.Id); eng.Net.SendBulk(p, 1, k);
            byte[] all = ms.ToArray();
            for (int o = 0; o < all.Length; o += Part) { k = new Packet(Msg.ClipPart); k.W.Write(j); int n = Math.Min(Part, all.Length - o); k.W.Write(n); k.W.Write(all, o, n); eng.Net.SendBulk(p, 1, k); }
            byte[] buf = new byte[Part];
            foreach (KeyValuePair<string, string> f in list)
            {
                bool dir = f.Key == null;
                k = new Packet(Msg.FileBegin); k.W.Write(j); k.W.Write(f.Value); k.W.Write(dir); eng.Net.SendBulk(p, 1, k);
                if (dir) continue;
                using (FileStream fs = new FileStream(f.Key, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    int n;
                    while ((n = fs.Read(buf, 0, buf.Length)) > 0)
                    {
                        if (d.Token == "" && d.Id != id) return;       // something newer was copied
                        k = new Packet(Msg.FilePart); k.W.Write(j); k.W.Write(n); k.W.Write(buf, 0, n); eng.Net.SendBulk(p, 1, k);
                    }
                }
            }
            k = new Packet(Msg.ClipEnd); k.W.Write(j); k.W.Write(d.Token); k.W.Write(true); eng.Net.SendBulk(p, 1, k);
            if (skipped > 0) eng.Hud("Some files were left out", skipped + " couldn't be read. The log has the reasons.", true);
        }

        int skipped;
        void Walk(string path, string rel, List<KeyValuePair<string, string>> l, ref long total)
        {
            if (l.Count > 20000) throw new IOException("more than 20,000 files");
            if (Directory.Exists(path))
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return;
                l.Add(new KeyValuePair<string, string>(null, rel));
                foreach (string d in Directory.GetFileSystemEntries(path))
                    try { Walk(d, rel + "\\" + Path.GetFileName(d), l, ref total); }
                    catch (Exception e) { if (l.Count > 20000) throw; skipped++; Log.Write("Skipped a file: " + e.Message); }
            }
            else { using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) { } total += new FileInfo(path).Length; l.Add(new KeyValuePair<string, string>(path, rel)); }
        }

        // Only plain names below our own folder. Null if the path tries anything else.
        public static string SafeRelative(string rel)
        {
            string[] p = (rel ?? "").Split('\\', '/');
            foreach (string s in p)
            {
                if (s == "" || s.Trim(' ', '.') == "" || s.EndsWith(".") || s.EndsWith(" ") || s.IndexOfAny("<>:\"|?*".ToCharArray()) >= 0) return null;
                foreach (char c in s) if (c < 32) return null;
            }
            return string.Join("\\", p);
        }

        // ---- receiving, one transfer at a time per PC
        class In { public int Id; public MemoryStream Data = new MemoryStream(); public long Want, Total, Got; public bool Files; public string Dir, Token = "", Clip = ""; public FileStream Open; public List<string> Top = new List<string>(); }
        readonly Dictionary<Peer, In> incoming = new Dictionary<Peer, In>();

        public void OnBulk(Peer p, Msg t, BinaryReader r)
        {
            int id = r.ReadInt32(); In i;
            lock (incoming) incoming.TryGetValue(p, out i);
            if (t == Msg.ClipEnd && (i == null || i.Id != id)) { string k = r.ReadString(); if (k != "" && eng.Hands != null) eng.Hands.Arrived(k, false); return; }
            if (t == Msg.ClipBegin)
            {
                if (i != null && i.Open != null) i.Open.Dispose();
                i = new In(); i.Id = id; i.Want = r.ReadInt64(); i.Files = r.ReadBoolean(); i.Total = r.ReadInt64(); i.Token = r.ReadString(); if (r.BaseStream.Position < r.BaseStream.Length) i.Clip = r.ReadString(); if (i.Token != "" && (SafeRelative(i.Token) == null || i.Token.IndexOf('\\') >= 0)) return;
                if (!cfg.ShareClipboard && i.Token == "" || i.Files && !cfg.ShareFiles || i.Want > 100 << 20 || i.Total > (long)cfg.MaxFileMB << 20) i = null;
                else if (i.Files)
                {
                    i.Dir = Path.Combine(Incoming, i.Token != "" ? i.Token : DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + id); Directory.CreateDirectory(i.Dir);
                    if (i.Total > 20 << 20) eng.Hud("Copying files from " + p.Name, (i.Total >> 20) + " MB", false);
                }
                lock (incoming) incoming[p] = i;
                return;
            }
            if (i == null || i.Id != id) return;
            if (t == Msg.ClipPart) { int n = r.ReadInt32(); if (i.Data.Length + n > i.Want) return; i.Data.Write(r.ReadBytes(n), 0, n); }
            else if (t == Msg.FileBegin)
            {
                if (i.Open != null) { i.Open.Dispose(); i.Open = null; }
                string rel = SafeRelative(r.ReadString()); bool dir = r.ReadBoolean();
                if (rel == null || !i.Files) return;
                string full = Path.Combine(i.Dir, rel);
                if (rel.IndexOf('\\') < 0) i.Top.Add(full);
                if (dir) Directory.CreateDirectory(full); else i.Open = new FileStream(full, FileMode.Create, FileAccess.Write);
            }
            else if (t == Msg.FilePart)
            {
                int n = r.ReadInt32(); i.Got += n;
                if (i.Open != null && i.Got <= i.Total + (64 << 20)) i.Open.Write(r.ReadBytes(n), 0, n);
            }
            else if (t == Msg.ClipEnd)
            {
                if (i.Open != null) { i.Open.Dispose(); i.Open = null; }
                lock (incoming) incoming.Remove(p);
                if (i.Token != "" && eng.Hands != null && eng.Hands.Arrived(i.Token, true)) return;
                In done = i;
                ui.BeginInvoke((Action)delegate { bool ok = false; try { Put(done, p); ok = true; } catch (Exception e) { Log.Write("Clipboard: " + e.Message); } if (done.Clip != "") { Packet a = new Packet(Msg.ClipGot); a.W.Write(done.Clip); a.W.Write(ok); p.Send(a); } });
            }
        }

        void Put(In i, Peer p)
        {
            DataObject o = new DataObject();
            if (i.Files)
            {
                StringCollection c = new StringCollection(); c.AddRange(i.Top.ToArray());
                if (c.Count == 0) return;
                o.SetFileDropList(c);
            }
            else
            {
                i.Data.Position = 0; BinaryReader r = new BinaryReader(i.Data);
                string text = ReadStr(r), html = ReadStr(r), rtf = ReadStr(r);
                if (text != null) o.SetData(DataFormats.UnicodeText, text);
                if (html != null) o.SetData(DataFormats.Html, html);
                if (rtf != null) o.SetData(DataFormats.Rtf, rtf);
                if (r.ReadBoolean()) o.SetImage(new Bitmap(new MemoryStream(r.ReadBytes(r.ReadInt32()))));
            }
            string mark = i.Clip != "" ? i.Clip : p.Name + "/" + DateTime.UtcNow.Ticks; o.SetData(Mark, mark);
            Clipboard.SetDataObject(o, true, 20, 50);
            lock (gate) { seen = Native.GetClipboardSequenceNumber(); id = mark; cached = null; has[p.Name] = mark; }      // it needn't go straight back
            if (i.Files) eng.Hud("Ready to paste", i.Top.Count + (i.Top.Count == 1 ? " item from " : " items from ") + p.Name, false);
        }
    }
}
