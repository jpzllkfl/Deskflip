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
        readonly Engine eng; readonly Board ui; readonly Config cfg;
        readonly Dictionary<string, object> laneLocks = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);      // one transfer at a time to each PC
        object Lane(string pc) { lock (laneLocks) { object o; if (!laneLocks.TryGetValue(pc, out o)) laneLocks[pc] = o = new object(); return o; } }
        int job;
        public static string Incoming { get { return Path.Combine(Environment.GetEnvironmentVariable("DESKFLIP_DIR") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeskFlip"), "Incoming"); } }

        // Files on their way to a drag or a PC in the dock, rather than the clipboard.
        public void SendFiles(Peer p, string[] files, string token)
        {
            Data d = new Data(); d.Files = files; d.Token = token;
            Later.Do(delegate { lock (Lane(p.Name)) try { Send(p, d, Interlocked.Increment(ref carry)); } catch (Exception e) { Log.Write("Files to " + p.Name + ": " + e.Message); eng.Hud("Those files didn't make it", e.Message, true); } });
        }
        int carry = 1 << 30;

        class Data { public string Token = "", Id = ""; public string Text, Html, Rtf; public byte[] Png; public string[] Files; }

        // The clipboard belongs to whichever program copied last, and asking for a big picture or a busy spreadsheet can take a while. On a thread
        // of its own, only the clipboard waits for that, and never the windows on screen.
        class Board : Control { public Action Copied; public Board() { CreateHandle(); } protected override void WndProc(ref Message m) { if (m.Msg == 0x31D && Copied != null) try { Copied(); } catch (Exception e) { Log.Write("Clipboard: " + e.Message); } base.WndProc(ref m); } }
        static Board Own()
        {
            Board b = null; System.Threading.ManualResetEvent up = new System.Threading.ManualResetEvent(false); Thread t = new Thread(delegate() { b = new Board(); up.Set(); Application.Run(); }); t.SetApartmentState(ApartmentState.STA); t.IsBackground = true; t.Name = "clipboard"; t.Start(); up.WaitOne(); return b;
        }

        public ClipShare(Engine e) { eng = e; ui = Own(); cfg = e.Cfg; Later.Do(delegate { Clean(); }); }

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

        public void Listen() { ui.Copied = OnCopied; try { ui.BeginInvoke((Action)delegate { AddClipboardFormatListener(ui.Handle); }); } catch { } }
        // Something was copied. Send it along now, so it's there before anyone thinks of pasting.
        int copies;
        public void OnCopied()
        {
            if (!Look()) return; int n = Interlocked.Increment(ref copies); if (cfg.History) Later.Do(delegate { Thread.Sleep(90); if (n == copies) try { ui.BeginInvoke((Action)NoteOwn); } catch { } }); if (!cfg.ShareClipboard) return;
            // Programs often put a copy together in several goes.
            Later.Do(delegate { Thread.Sleep(80); if (n != copies) return; foreach (Peer p in eng.Net.All()) if (eng.InUse(p)) Give(p.Name, true); });
        }
        // ---- what's been copied lately, for the history window

        readonly List<Copied> lately = new List<Copied>();
        public List<Copied> Lately() { lock (lately) return new List<Copied>(lately); }
        public void ForgetAll() { lock (lately) lately.Clear(); }
        void NoteOwn()
        {
            Data d; lock (gate) d = cached; if (d == null) { try { d = Read(); } catch { return; } if (d == null) return; lock (gate) { d.Id = id; cached = d; } } Note(d.Text, d.Png, cfg.Name);
        }
        void Note(string text, byte[] png, string from)
        {
            if (!cfg.History || string.IsNullOrEmpty(text) && png == null || text != null && text.Length > 1 << 20 || png != null && png.Length > 12 << 20) return; Copied c = new Copied(); c.Text = text; c.Png = text == null ? png : null; c.From = from;
            if (c.Png != null) try { using (Image i = Image.FromStream(new MemoryStream(c.Png))) { double k = Math.Min(1, Math.Min(156.0 / i.Width, 108.0 / i.Height)); Bitmap b = new Bitmap(Math.Max(1, (int)(i.Width * k)), Math.Max(1, (int)(i.Height * k))); using (Graphics g = Graphics.FromImage(b)) { g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic; g.DrawImage(i, 0, 0, b.Width, b.Height); } c.Small = b; } } catch { return; }
            lock (lately)
            {
                lately.RemoveAll(delegate(Copied x) { return x.Text != null ? x.Text == c.Text : c.Png != null && x.Png.Length == c.Png.Length && SecureChannel.SameBytes(x.Png, c.Png); }); lately.Insert(0, c); long total = 0; for (int i = 0; i < lately.Count; i++) { total += lately[i].Png != null ? lately[i].Png.Length : lately[i].Text.Length * 2; if (i >= 100 || total > 80 << 20) { lately.RemoveRange(i, lately.Count - i); break; } }
            }
        }
        public void PutBack(Copied c) { if (c.Text != null) Clipboard.SetDataObject(new DataObject(DataFormats.UnicodeText, c.Text), true, 20, 50); else Clipboard.SetImage(new Bitmap(new MemoryStream(c.Png))); }
        public void Text(Action<string> with) { ui.BeginInvoke((Action)delegate { string t = ""; try { t = Clipboard.GetText(); } catch { } with(t); }); }
        // Text from a phone, or a screenshot. From here on it's like anything else that was copied.
        public void Take(string text, string from) { ui.BeginInvoke((Action)delegate { try { Clipboard.SetDataObject(new DataObject(DataFormats.UnicodeText, text), true, 20, 50); eng.Hud("Ready to paste", "Sent from " + from + ".", false); } catch (Exception e) { Log.Write("Clipboard: " + e.Message); } }); }
        public void Take(Bitmap b) { ui.BeginInvoke((Action)delegate { try { Clipboard.SetImage(b); } catch (Exception e) { Log.Write("Clipboard: " + e.Message); } }); }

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
            Peer who = eng.Net.Find(to); if (who == null || !eng.Trust.Can(who, May.ReadClip)) return;
            uint s = Native.GetClipboardSequenceNumber(); string had; lock (gate) { has.TryGetValue(to, out had); if (s == seen && had == id && id != "") return; if (!early) waiting[to] = new KeyValuePair<string, int>("", Environment.TickCount); }
            try
            {
                ui.BeginInvoke((Action)delegate
                {
                    Look(); Data d; string now; lock (gate) { now = id; d = cached; string h; if (now == "" || has.TryGetValue(to, out h) && h == now) { Done(to); return; } }
                    if (d == null) { try { d = Read(); } catch (Exception e) { Log.Write("Clipboard: " + e.Message); if (go < 3) { Again(to, early, go); return; } } if (d != null) { d.Id = now; lock (gate) if (id == now) cached = d; } }
                    if (d == null || early && d.Files != null || d.Files != null && !eng.Trust.Can(who, May.Files)) { Done(to); return; }
                    if (early && (d.Png != null ? d.Png.Length : 0) + ((d.Text ?? "").Length + (d.Html ?? "").Length + (d.Rtf ?? "").Length) * 2L > 6 << 20) return;
                    lock (gate) { has[to] = now; waiting[to] = new KeyValuePair<string, int>(now, Environment.TickCount); }
                    Later.Do(delegate { lock (Lane(to)) { if (d.Id != id) { Done(to); return; } try { Send(eng.Net.Find(to), d, Interlocked.Increment(ref job)); } catch (Exception e) { Log.Write("Clipboard to " + to + ": " + e.Message); lock (gate) has.Remove(to); if (go < 2) Again(to, false, go); else Done(to); } } });
                });
            }
            catch { }
        }
        void Again(string to, bool early, int go) { Later.Do(delegate { Thread.Sleep(150); Give(to, early, go + 1); }); }
        void Done(string to) { lock (gate) waiting.Remove(to); }
        // The other PC says whether it has it.
        public void Got(Peer p, string what, bool ok) { lock (gate) { KeyValuePair<string, int> w; if (waiting.TryGetValue(p.Name, out w) && (w.Key == what || w.Key == "")) waiting.Remove(p.Name); if (ok) return; string h; if (has.TryGetValue(p.Name, out h) && h == what) has.Remove(p.Name); } }
readonly Dictionary<string, In> parked = new Dictionary<string, In>();
        // The connection dropped. Files half way here are kept for a while, in case it comes back.
        public void Dropped(Peer p)
        {
            In i; lock (incoming) { if (!incoming.TryGetValue(p, out i)) return; incoming.Remove(p); } if (i == null) return;
            if (!i.Files || i.Total < 4 << 20 || i.Begun < 0) { Drop(i); return; } if (i.Open != null) i.Open.Flush(); if (i.Progress != null) i.Progress.Waiting(); string k = p.Id + "/" + i.Id; lock (parked) parked[k] = i; Log.Write("Files from " + p.Name + " are waiting for it to come back");
            System.Threading.Timer t = null; t = new System.Threading.Timer(delegate { t.Dispose(); In z; lock (parked) { if (!parked.TryGetValue(k, out z) || z != i) return; parked.Remove(k); } Drop(i); try { Directory.Delete(i.Dir, true); } catch { } eng.Hud("Files from " + i.From + " didn't finish", "It didn't come back in time.", true); }, null, 200000, Timeout.Infinite);
        }
        void Drop(In i) { if (i.Open != null) i.Open.Dispose(); if (i.Progress != null) i.Progress.End(); if (i.Token != "" && eng.Hands != null) eng.Hands.Arrived(i.Token, false); }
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
            if (p == null || d.Files != null && !eng.Trust.Can(p, May.Files)) return;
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
            byte[] buf = new byte[Part]; Move mv = new Move(this, p, j, total, false, d.Files); int at = 0; long from = 0; bool begun = false;
            try
            {
                while (true)
                    try
                    {
                        for (; at < list.Count; at++, from = 0, begun = false)
                        {
                            KeyValuePair<string, string> f = list[at]; bool dir = f.Key == null; if (!begun) { k = new Packet(Msg.FileBegin); k.W.Write(j); k.W.Write(f.Value); k.W.Write(dir); Road(p, k); begun = true; } if (dir) continue;
                            using (FileStream fs = new FileStream(f.Key, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                            {
                                int n; fs.Seek(from, SeekOrigin.Begin);
                                while ((n = fs.Read(buf, 0, buf.Length)) > 0)
                                {
                                    if (d.Token == "" && d.Id != id || mv.Stopped) { k = new Packet(Msg.ClipEnd); k.W.Write(j); k.W.Write(d.Token); k.W.Write(false); Road(p, k); lock (gate) has.Remove(p.Name); return; }       // something newer was copied
                                    k = new Packet(Msg.FilePart); k.W.Write(j); k.W.Write(n); k.W.Write(buf, 0, n); Road(p, k); from += n; mv.Step(n);
                                }
                            }
                        }
                        k = new Packet(Msg.ClipEnd); k.W.Write(j); k.W.Write(d.Token); k.W.Write(true); Road(p, k); break;
                    }
                    catch (RoadLost e)
                    {
                        // The connection dropped. Wait for that PC to come back, then carry on from the last byte it has.
                        if (!files || total < 4 << 20) throw; Peer back; long[] where = Rejoin(p, j, mv, out back); if (where == null) throw new IOException(e.Message + ", and it didn't come back"); p = back; if (where[0] == -2) break;
                        Log.Write("Carrying on with files to " + p.Name); if (where[0] < 0) { at = 0; from = 0; begun = false; } else { at = (int)Math.Min(list.Count, where[0]); from = where[1]; begun = true; } mv.At(p, where[2]);
                    }
            }
            finally { mv.End(); }
            if (skipped > 0) eng.Hud("Some files were left out", skipped + " couldn't be read. The log has the reasons.", true);
        }

        // ---- progress, for anything big enough to wait for

        readonly HashSet<int> stopped = new HashSet<int>();
        public void Stop(int j) { lock (stopped) stopped.Add(j); }
        class Move
        {
            readonly ClipShare c; Peer p; long first; readonly int j; readonly long total; readonly bool here; readonly string what, key; long done, last; int t0 = Environment.TickCount; int shown; bool up;
            public Move(ClipShare s, Peer q, int id, long all, bool incoming, string[] names) { c = s; p = q; j = id; total = all; here = incoming; key = (incoming ? "in" : "out") + q.Id + id; what = names == null || names.Length == 0 ? "Files" : names.Length == 1 ? Path.GetFileName(names[0].TrimEnd('\\')) : names.Length + " items"; }
            public void At(Peer q, long n) { p = q; done = last = n; t0 = Environment.TickCount; first = n; }
            public void Waiting() { if (c.eng.ShowPill == null || total < 8 << 20) return; up = true; Pill x = new Pill(); x.Key = key; x.Pc = p.Name; x.Title = "Waiting for " + p.Name; x.Detail = "Files carry on when it's back"; x.Done = total == 0 ? 0 : done / (float)total; if (!here) { x.Button = "Stop"; x.Do = delegate { c.Stop(j); }; } c.eng.ShowPill(x); }
            public bool Stopped { get { lock (c.stopped) return c.stopped.Contains(j) && !here; } }
            public void Step(int n)
            {
                done += n; int now = Environment.TickCount, ms = unchecked(now - t0); if (total < 8 << 20 || ms < 600 || up && unchecked(now - shown) < 200 || c.eng.ShowPill == null) return;
                double rate = (done - first) * 1000.0 / Math.Max(1, ms); shown = now; up = true; last = done; double left = (total - done) / Math.Max(1, rate); Pill x = new Pill(); x.Key = key; x.Pc = p.Name; x.Title = what + (here ? " from " : " to ") + p.Name; x.Done = total == 0 ? 0 : done / (float)total;
                x.Detail = (done >> 20) + " of " + (total >> 20) + " MB, " + (rate / (1 << 20)).ToString("0") + " MB/s" + (left > 3 ? ", " + (left < 90 ? (int)left + " s" : (int)(left / 60) + " min") + " left" : ""); x.Button = "Stop"; x.Do = delegate { if (here) { Packet k = new Packet(Msg.StopFiles); k.W.Write(j); p.Send(k); } else c.Stop(j); }; c.eng.ShowPill(x);
            }
            public void End() { if (up && c.eng.DropPill != null) c.eng.DropPill(key); lock (c.stopped) c.stopped.Remove(j); }
        }

        class RoadLost : IOException { public RoadLost(string m) : base(m) { } }
        void Road(Peer p, Packet k) { try { eng.Net.SendBulk(p, 1, k); } catch (Exception e) { throw new RoadLost(e.Message); } }
        readonly Dictionary<int, long[]> answers = new Dictionary<int, long[]>();
        public void At(int j, long file, long pos, long got) { lock (answers) { answers[j] = new long[] { file, pos, got }; Monitor.PulseAll(answers); } }
        long[] Rejoin(Peer was, int j, Move mv, out Peer back)
        {
            back = null; mv.Waiting(); DateTime end = DateTime.UtcNow.AddMinutes(3);
            while (DateTime.UtcNow < end && !mv.Stopped)
            {
                Thread.Sleep(500); Peer q = eng.Net.Find(was.Name); if (q == null || q == was || q.Closed || q.Id != was.Id) continue; Thread.Sleep(300); lock (answers) answers.Remove(j);
                try { Packet k = new Packet(Msg.FilesResume); k.W.Write(j); eng.Net.SendBulk(q, 1, k); } catch { continue; }
                lock (answers) { if (!answers.ContainsKey(j)) Monitor.Wait(answers, 8000); long[] w; if (answers.TryGetValue(j, out w)) { answers.Remove(j); back = q; return w; } }
            }
            return null;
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
        class In { public int Id; public MemoryStream Data = new MemoryStream(); public long Want, Total, Got; public bool Files, Bad; public string Dir, Token = "", Clip = "", From = ""; public FileStream Open; public Move Progress; public int Begun = -1; public long Pos; public List<string> Top = new List<string>(); }
        readonly Dictionary<Peer, In> incoming = new Dictionary<Peer, In>();

        // A virus scanner may be looking at the empty file that was there. That's no reason to give up, or to lose the connection.
        static FileStream Fresh(string f)
        {
            for (int n = 0; ; n++) try { return new FileStream(f, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete); } catch (IOException) { if (n >= 20) throw; Thread.Sleep(50); }
        }

        public void OnBulk(Peer p, Msg t, BinaryReader r)
        {
            int id = r.ReadInt32(); In i;
            lock (incoming) incoming.TryGetValue(p, out i);
            if (t == Msg.FilesResume)
            {
                In back; string key = p.Id + "/" + id; lock (parked) { if (parked.TryGetValue(key, out back)) parked.Remove(key); } if (back != null) { lock (incoming) incoming[p] = back; if (back.Progress != null) back.Progress.At(p, back.Got); }
                Packet a = new Packet(Msg.FilesAt); a.W.Write(id); a.W.Write(back == null ? -2L : back.Begun); a.W.Write(back == null ? 0L : back.Pos); a.W.Write(back == null ? 0L : back.Got); p.Send(a); return;
            }
            if (t == Msg.ClipEnd && (i == null || i.Id != id)) { string k = r.ReadString(); if (k != "" && eng.Hands != null) eng.Hands.Arrived(k, false); return; }
            if (t == Msg.ClipBegin)
            {
                if (i != null && i.Open != null) i.Open.Dispose();
                i = new In(); i.Id = id; i.From = p.Name; i.Want = r.ReadInt64(); i.Files = r.ReadBoolean(); i.Total = r.ReadInt64(); i.Token = r.ReadString(); if (r.BaseStream.Position < r.BaseStream.Length) i.Clip = r.ReadString(); if (i.Token != "" && (SafeRelative(i.Token) == null || i.Token.IndexOf('\\') >= 0)) return;
                // The files can overtake the message that says what they're for, which comes over the other connection.
                if (i.Token != "" && eng.Hands != null) eng.Hands.Expect(i.Token);
                if (!eng.Trust.Can(p, i.Token == "" ? May.WriteClip : May.Files) || i.Files && !eng.Trust.Can(p, May.Files) || !cfg.ShareClipboard && i.Token == "" || i.Files && !cfg.ShareFiles || i.Want > 100 << 20 || i.Total > (long)cfg.MaxFileMB << 20) i = null;
                else if (i.Files)
                {
                    i.Dir = Path.Combine(Incoming, i.Token != "" ? i.Token : DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + id); Directory.CreateDirectory(i.Dir);
                    i.Progress = new Move(this, p, id, i.Total, true, null);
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
                i.Begun++; i.Pos = 0; if (rel == null || !i.Files) return;
                string full = Path.Combine(i.Dir, rel);
                if (rel.IndexOf('\\') < 0) i.Top.Add(full);
                if (dir) Directory.CreateDirectory(full); else try { i.Open = Fresh(full); } catch (Exception e) { i.Bad = true; Log.Write("Files from " + p.Name + ": " + e.Message); }
            }
            else if (t == Msg.FilePart)
            {
                int n = r.ReadInt32(); i.Got += n; if (i.Progress != null) i.Progress.Step(n);
                if (i.Open != null && i.Got <= i.Total + (64 << 20)) try { i.Open.Write(r.ReadBytes(n), 0, n); } catch (IOException e) { i.Bad = true; Log.Write("Files from " + p.Name + ": " + e.Message); try { i.Open.Dispose(); } catch { } i.Open = null; } i.Pos += n;
            }
            else if (t == Msg.ClipEnd)
            {
                if (i.Open != null) { i.Open.Dispose(); i.Open = null; }
                lock (incoming) incoming.Remove(p); if (i.Progress != null) i.Progress.End(); r.ReadString();
                if (!r.ReadBoolean() || i.Bad) { if (i.Token != "" && eng.Hands != null) eng.Hands.Arrived(i.Token, false); if (i.Files) { try { Directory.Delete(i.Dir, true); } catch { } eng.Hud("Stopped copying from " + p.Name, "Nothing was kept.", false); } return; }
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
                byte[] png = r.ReadBoolean() ? r.ReadBytes(r.ReadInt32()) : null; if (png != null) o.SetImage(new Bitmap(new MemoryStream(png))); Note(text, png, i.From);
            }
            string mark = i.Clip != "" ? i.Clip : p.Name + "/" + DateTime.UtcNow.Ticks; o.SetData(Mark, mark);
            Clipboard.SetDataObject(o, true, 20, 50);
            lock (gate) { seen = Native.GetClipboardSequenceNumber(); id = mark; cached = null; has[p.Name] = mark; }      // it needn't go straight back
            if (i.Files) eng.Hud("Ready to paste", i.Top.Count + (i.Top.Count == 1 ? " item from " : " items from ") + p.Name, false);
        }
    }
}
