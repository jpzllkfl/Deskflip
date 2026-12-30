// Windows and whole screens of a Linux PC or a Mac, shown on a Windows PC. It's the same conversation the Windows version has,
// without video or movement: tiles that changed, packed without loss, and never more on the road than the other side confirms.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Threading;

namespace DeskFlip
{
    class Win { public long Id; public string Title = ""; public Rectangle At; public bool Min; }
    // Pictures are 32 bits a pixel, blue first, top row first. A negative id is a screen: -1 is the first.
    interface IScreens { string Cant { get; } List<Win> Windows(); Rectangle Where(long id); uint[] Shoot(long id, out int w, out int h); void Raise(long id); void Size(long id, int w, int h); void Close(long id); bool Bar(long id, int x, int y); }

    // More than that, where the system allows it: menus and dialogs that belong to a window, and pictures without its title bar.
    interface IScreensPlus { List<long> Children(long id); Rectangle Where(long id, bool bare); uint[] Shoot(long id, bool bare, out int w, out int h); void Size(long id, int w, int h, bool bare); double Zoom(long id); }

    static class Png
    {
        static uint[] table; static uint Crc(byte[] b, int n) { if (table == null) { uint[] t = new uint[256]; for (uint i = 0; i < 256; i++) { uint c = i; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ c >> 1 : c >> 1; t[i] = c; } table = t; } uint r = 0xFFFFFFFF; for (int i = 0; i < n; i++) r = table[(r ^ b[i]) & 255] ^ r >> 8; return ~r; }
        static void Be(Stream s, uint v) { s.WriteByte((byte)(v >> 24)); s.WriteByte((byte)(v >> 16)); s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)v); }
        static void Chunk(Stream s, string name, byte[] d) { byte[] b = new byte[d.Length + 4]; for (int i = 0; i < 4; i++) b[i] = (byte)name[i]; Buffer.BlockCopy(d, 0, b, 4, d.Length); Be(s, (uint)d.Length); s.Write(b, 0, b.Length); Be(s, Crc(b, b.Length)); }
        // A smaller copy, no larger than this.
        public static byte[] Small(uint[] p, int w, int h, int mw, int mh)
        {
            double k = Math.Max(1, Math.Max(w / (double)mw, h / (double)mh)); int ow = Math.Max(1, (int)(w / k)), oh = Math.Max(1, (int)(h / k)); byte[] raw = new byte[(ow * 3 + 1) * oh]; int at = 0; int n = (int)Math.Max(1, Math.Min(4, k));
            for (int y = 0; y < oh; y++) { at++; for (int x = 0; x < ow; x++) { int r = 0, g = 0, b = 0, c = 0; for (int j = 0; j < n; j++) for (int i = 0; i < n; i++) { int sx = Math.Min(w - 1, (int)(x * k) + i), sy = Math.Min(h - 1, (int)(y * k) + j); uint v = p[sy * w + sx]; r += (int)(v >> 16 & 255); g += (int)(v >> 8 & 255); b += (int)(v & 255); c++; } raw[at++] = (byte)(r / c); raw[at++] = (byte)(g / c); raw[at++] = (byte)(b / c); } }
            uint s1 = 1, s2 = 0; foreach (byte q in raw) { s1 = (s1 + q) % 65521; s2 = (s2 + s1) % 65521; } MemoryStream z = new MemoryStream(); z.WriteByte(0x78); z.WriteByte(1); using (DeflateStream d = new DeflateStream(z, CompressionLevel.Fastest, true)) d.Write(raw, 0, raw.Length); Be(z, s2 << 16 | s1);
            MemoryStream o = new MemoryStream(); o.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 13, 10, 26, 10 }, 0, 8); MemoryStream e = new MemoryStream(); Be(e, (uint)ow); Be(e, (uint)oh); e.Write(new byte[] { 8, 2, 0, 0, 0 }, 0, 5); Chunk(o, "IHDR", e.ToArray()); Chunk(o, "IDAT", z.ToArray()); Chunk(o, "IEND", new byte[0]); return o.ToArray();
        }
    }

    unsafe class Stream_
    {
        const int TW = 64, TH = 32; public readonly long Id; public readonly Peer To; readonly LiteEngine eng; readonly IScreens s; public volatile bool Stop; readonly byte[] put; uint[] old = new uint[0]; int w, h; byte[] buf = new byte[0]; readonly Queue<int> sent = new Queue<int>(); int waiting; public volatile int Hot; public int Under; public bool Bare; public Stream_ Of;
        IScreensPlus Plus { get { return s as IScreensPlus; } }
        // Dots in the picture for each step on that desktop: 1.5 on a screen scaled to 150%.
        public double Zoom { get { return Plus != null ? Plus.Zoom(Id) : 1; } }
        public Rectangle Where() { return Plus != null && Id > 0 ? Plus.Where(Id, Bare && Of == null) : s.Where(Id); }
        public Stream_(LiteEngine e, IScreens x, Peer p, long id, byte[] where) { eng = e; s = x; To = p; Id = id; put = where; }
        public void Start() { Thread t = new Thread(Loop); t.IsBackground = true; t.Name = "stream"; t.Start(); }
        void Send(Msg m, Action<BinaryWriter> more) { Packet p = new Packet(m); p.W.Write(Id); if (more != null) more(p.W); eng.Net.SendBulk(To, 0, p); }
        public void Ack() { lock (sent) { if (sent.Count > 0) waiting -= sent.Dequeue(); Monitor.Pulse(sent); } }
        string Title() { if (Id < 0) return eng.Cfg.Name + (eng.Screens > 1 ? ", screen " + -Id : ""); foreach (Win q in s.Windows()) if (q.Id == Id) return q.Title; return ""; }
        void Loop()
        {
            string title = null; Rectangle placed = Rectangle.Empty; int quiet = 0, named = 0, missed = 0;
            try
            {
                while (!Stop && !To.Closed)
                {
                    int nw, nh; uint[] cur = Plus != null && Id > 0 ? Plus.Shoot(Id, Bare && Of == null, out nw, out nh) : s.Shoot(Id, out nw, out nh); if (cur == null) { if (Id > 0 && s.Where(Id).IsEmpty) break; if (++missed > (Of != null ? 8 : 100) && title == null) break; Thread.Sleep(100); continue; } missed = 0;
                    if (title == null) { title = Title(); Send(Msg.WinOpen, delegate(BinaryWriter k) { k.Write(title); k.Write(Of != null); k.Write(Of != null ? Of.Id : 0L); k.Write(nw); k.Write(nh); k.Write(put); k.Write(false); k.Write(0); k.Write(0); k.Write(false); k.Write(""); k.Write(0); }); }
                    else if (++named % 60 == 0) { string t = Title(); if (t != title && t != "") { title = t; Send(Msg.WinTitle, delegate(BinaryWriter k) { k.Write(t); }); } }
                    if (Of == null && Id > 0 && Plus != null) eng.Follow(this, Plus.Children(Id)); Rectangle now = new Rectangle(0, 0, nw, nh); if (Of != null) { Rectangle a = Where(), b = Of.Where(); double z = Of.Zoom; now.X = (int)Math.Round((a.X - b.X) * z); now.Y = (int)Math.Round((a.Y - b.Y) * z); } if (now != placed) { placed = now; Send(Msg.WinPlace, delegate(BinaryWriter k) { k.Write(now.X); k.Write(now.Y); k.Write(nw); k.Write(nh); k.Write(false); }); }
                    if (Changes(cur, nw, nh)) quiet = 0; else quiet++;
                    lock (sent) for (int i = 0; i < 100 && !Stop && waiting > (To.Tail ? 200000 : 4000000); i++) Monitor.Wait(sent, 20);
                    Thread.Sleep(unchecked(Environment.TickCount - Hot) < 1000 || quiet < 15 ? 15 : quiet < 60 ? 40 : 120);
                }
            }
            catch (Exception e) { Log.Write("Window stream: " + e.Message); }
            finally { try { if (!To.Closed) Send(Msg.WinClose, null); } catch { } eng.Ended(this); }
        }
        Packet Tiles() { Packet p = new Packet(Msg.WinTiles); p.W.Write(Id); p.W.Write(w); p.W.Write(h); return p; }
        void Ship(Packet p) { p.W.Write((byte)0); int n = p.Bytes().Length; lock (sent) { sent.Enqueue(n); waiting += n; } eng.Net.SendBulk(To, 0, p); }
        bool Changes(uint[] cur, int nw, int nh)
        {
            bool all = nw != w || nh != h; if (all) { w = nw; h = nh; old = new uint[w * h]; } bool any = false; Packet pk = null; int size = 0;
            fixed (uint* c = cur, o = old) for (int y = 0; y < h; y += TH)
            {
                int th = Math.Min(TH, h - y), start = -1;
                for (int x = 0; x <= w + TW - 1; x += TW)
                {
                    bool diff = x < w && (all || !Pixels.SameTile(c, o, w, x, y, Math.Min(TW, w - x), th)); if (diff && start < 0) start = x; if (diff || start < 0) continue;
                    int rw = Math.Min(x, w) - start, need = Pixels.Bound(rw, th); if (buf.Length < need) buf = new byte[need]; Pixels.CopyTile(c, o, w, start, y, rw, th); int n = Pixels.Encode(o, w, start, y, rw, th, buf); byte kind = 1; byte[] data = buf;
                    if (n > 200) { MemoryStream z = new MemoryStream(); using (DeflateStream d = new DeflateStream(z, CompressionLevel.Fastest, true)) d.Write(buf, 0, n); if (z.Length < n * .9) { data = z.ToArray(); n = data.Length; kind = 2; } }
                    if (pk == null) { pk = Tiles(); size = 0; } pk.W.Write(kind); pk.W.Write(start); pk.W.Write(y); pk.W.Write(rw); pk.W.Write(th); pk.W.Write(n); pk.W.Write(data, 0, n); size += n; any = true; start = -1; if (size > 1000000) { Ship(pk); pk = null; if (Stop) return true; }
                }
            }
            if (pk != null) Ship(pk); return any;
        }
    }

    partial class LiteEngine
    {
        readonly List<Stream_> streams = new List<Stream_>(); IScreens shots; public int Screens { get { return mons.List().Count; } }
        public void Ended(Stream_ s) { lock (streams) { streams.Remove(s); foreach (Stream_ c in streams) if (c.Of == s) c.Stop = true; } }
        // A window's menus and dialogs go where it goes.
        public void Follow(Stream_ s, List<long> now)
        {
            lock (streams)
            {
                foreach (Stream_ c in streams) if (c.Of == s && !now.Contains(c.Id)) c.Stop = true;
                foreach (long id in now) { if (streams.Exists(delegate(Stream_ c) { return c.Id == id && c.To == s.To && !c.Stop; })) continue; Stream_ n = new Stream_(this, shots, s.To, id, new byte[20]); n.Of = s; n.Hot = Environment.TickCount; streams.Add(n); n.Start(); }
            }
        }
        Stream_ Of(Peer p, long id) { lock (streams) return streams.Find(delegate(Stream_ s) { return s.To == p && s.Id == id; }); }
        void DeskTo(Peer p, bool pictures)
        {
            List<Win> l = shots.Windows(); Layout lay = layout; Packet k = new Packet(Msg.DeskList); k.W.Write(l.Count); int z = 0;
            foreach (Win w in l)
            {
                int i = lay.IndexAt(w.At.X + w.At.Width / 2, w.At.Y + w.At.Height / 2), slot = i >= 0 && i < lay.SlotOf.Length ? lay.SlotOf[i] : -1; bool seen = !w.Min && slot >= 0 && lay.Mine(slot); Rectangle r = i >= 0 ? lay.Rects[i] : new Rectangle(0, 0, 1, 1);
                k.W.Write(Cfg.Name); k.W.Write(w.Title); k.W.Write(seen ? Cfg.Name : ""); k.W.Write(w.Id); k.W.Write(z++); k.W.Write(slot); k.W.Write((w.At.X - r.X) / (float)r.Width); k.W.Write((w.At.Y - r.Y) / (float)r.Height); k.W.Write(w.At.Width / (float)r.Width); k.W.Write(w.At.Height / (float)r.Height); k.W.Write(w.At.Height > 0 ? w.At.Width / (float)w.At.Height : 1.5f); k.W.Write(w.Min);
            }
            k.W.Write(0); Net.SendBulk(p, 0, k); if (!pictures) return;
            foreach (Win w in l) { if (w.Min) continue; int a, b; uint[] q = shots.Shoot(w.Id, out a, out b); if (q == null) continue; byte[] png = Png.Small(q, a, b, 960, 620); k = new Packet(Msg.DeskThumb); k.W.Write(w.Id); k.W.Write(0); k.W.Write(png.Length); k.W.Write(png); Net.SendBulk(p, 0, k); }
        }
        // True if it was about windows.
        bool LendOn(Peer p, Msg t, BinaryReader r)
        {
            bool mine = t == Msg.DeskAsk || t == Msg.PutWin || t == Msg.CloseWin || t == Msg.RaiseWin || t == Msg.WinAck || t >= Msg.WinMouse && t <= Msg.WinHit; if (!mine) return false; if (!Cfg.ShareWindows || !Trust.Can(p, May.Windows)) return true;
            if (shots == null) shots = Program.Shots(); if (shots == null) return true; bool touch = Trust.Can(p, May.Control) && Cfg.ShareInput && x.Input;
            if (t == Msg.DeskAsk) { bool pics = r.ReadBoolean(); ThreadPool.QueueUserWorkItem(delegate { try { DeskTo(p, pics); } catch (Exception e) { Log.Write("Desk view: " + e.Message); } }); return true; }
            long id = r.ReadInt64();
            if (t == Msg.PutWin)
            {
                string to = r.ReadString(); byte[] put = r.ReadBytes(20); Stream_ had = Of(p, id); if (Same(to, Cfg.Name)) { if (had != null) had.Stop = true; if (id > 0) shots.Raise(id); return true; } Peer q = Net.Find(to); if (q == null || !Trust.Can(q, May.Windows) || id < -Screens || id == 0) return true;
                if (shots.Cant != "") { Packet n = new Packet(Msg.Note); n.W.Write(Cfg.Name + " can't show its screen"); n.W.Write(shots.Cant); p.Send(n); return true; }
                Stream_ s = Of(q, id); if (s != null) { Packet m = new Packet(Msg.WinPut); m.W.Write(id); m.W.Write(put); Net.SendBulk(q, 0, m); return true; } Journal.Write(q.Name + " opened " + (id < 0 ? "the screen" : "a window")); s = new Stream_(this, shots, q, id, put); s.Bare = (q.State & PcState.Frames) != 0; lock (streams) streams.Add(s); s.Start(); return true;
            }
            if (t == Msg.CloseWin) { if (touch && id > 0) shots.Close(id); return true; } if (t == Msg.RaiseWin) { if (id > 0) shots.Raise(id); return true; }
            Stream_ v = Of(p, id); if (v == null) return true; if (t == Msg.WinAck) { v.Ack(); return true; } v.Hot = Environment.TickCount; if (t == Msg.WinHome) { v.Stop = true; return true; } if (v.Of != null && (t == Msg.WinFocus || t == Msg.WinSize)) return true;
            if (t == Msg.WinFocus) { if (r.ReadBoolean()) { if (id > 0) shots.Raise(id); } else { x.LetGo(); SendClip(p.Name); } return true; } if (!touch) return true;
            if (t == Msg.WinSize) { int w = r.ReadInt32(), h = r.ReadInt32(); if (id > 0 && w >= 40 && h >= 20 && w <= 8192 && h <= 8192) { IScreensPlus plus = shots as IScreensPlus; if (plus != null) plus.Size(id, (int)Math.Round(w / v.Zoom), (int)Math.Round(h / v.Zoom), v.Bare); else shots.Size(id, w, h); } return true; }
            if (t == Msg.WinWheel) { int d = r.ReadInt32(); x.Wheel(d, r.ReadBoolean()); return true; }
            if (t == Msg.WinKey) { ushort vk = r.ReadUInt16(), sc = r.ReadUInt16(); bool e = r.ReadBoolean(), up = r.ReadBoolean(); if (r.BaseStream.Position < r.BaseStream.Length) x.Locks(r.ReadByte()); x.Key(vk, sc, e, up); return true; }
            if (t == Msg.WinMouse && !x.AnyButton) { long at0 = r.BaseStream.Position; int a = r.ReadInt32(), b = r.ReadInt32(); r.BaseStream.Position = at0; int c = id > 0 && shots.Bar(id, (int)(a / v.Zoom), (int)(b / v.Zoom)) ? 2 : 1; if (c != v.Under) { v.Under = c; Packet n = new Packet(Msg.WinHit); n.W.Write(id); n.W.Write(a); n.W.Write(b); n.W.Write(c); p.Send(n); } }
            if (t == Msg.WinMouse || t == Msg.WinButton || t == Msg.WinAsk) { int a = r.ReadInt32(), b = r.ReadInt32(); if (t == Msg.WinAsk) { Packet n = new Packet(Msg.WinHit); n.W.Write(id); n.W.Write(a); n.W.Write(b); n.W.Write(id > 0 && shots.Bar(id, (int)(a / v.Zoom), (int)(b / v.Zoom)) ? 2 : 1); p.Send(n); return true; } Rectangle at = v.Where(); if (at.IsEmpty) return true; x.MoveTo(at.X + (int)(a / v.Zoom), at.Y + (int)(b / v.Zoom)); if (t == Msg.WinButton) { uint f = r.ReadUInt32(); if (id > 0 && f == 2 && v.Of == null) shots.Raise(id); x.Button(f, r.ReadUInt32()); } return true; }
            return true;
        }
    }
}
