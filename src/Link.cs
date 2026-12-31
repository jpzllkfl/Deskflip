// Encrypted LAN link between PCs. AES-256-CBC + HMAC-SHA256 with fresh keys per connection,
// derived from the pairing code. Nothing leaves the local network.
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace DeskFlip
{
    enum Msg : byte { Hello = 1, Ping, Scene, Key, Move, Button, Wheel, Focus, Release, Clip, Run, Cross, Note, Bring,
        Act, Claim, Scenes, Seen, Spec, SaveScene, WinMouse, WinButton, WinWheel, WinKey, WinFocus, WinHome, WinRestore, WinCursor, WinSize, WinAsk, WinHit, WinAck, Update,
        Carry, CarryIn, CarryOut, CarryDone,
        PutWin, CloseWin, RaiseWin, Launch, DeskAsk, AppsAsk,
        State, Awake, Sas, ClipGot, Ready, Vouch, Revoke, NewCode, Hear, StopFiles, Power, Level, Find, Fetch, FilesAt, Link, WebUsed, Peek, Work, Call, Mute,      // older versions ignore these
        BulkHello = 60, WinOpen, WinTitle, WinPlace, WinTiles, WinState, WinPut, WinClose, ClipBegin, ClipPart, FileBegin, FilePart, ClipEnd, DeskList, DeskThumb, AppList, Sound, FoundFiles, FilesResume, Mic, Notice, Pad, Cam, CamWant, Report }

    class VersionException : IOException { public VersionException() : base("different DeskFlip version") { } }

    class SecureChannel
    {
        const int MaxFrame = 4 * 1024 * 1024;
        readonly Stream s;
        byte[] encOut, macOut, encIn, macIn;
        long seqOut, seqIn;
        readonly RandomNumberGenerator rng = RandomNumberGenerator.Create();

        public static byte[] MasterKey(string code)
        {
            using (Rfc2898DeriveBytes k = new Rfc2898DeriveBytes(Config.NormalizeCode(code), Encoding.ASCII.GetBytes("DeskFlip.v1.link"), 50000))
                return k.GetBytes(32);
        }

        public SecureChannel(Stream stream, byte[] master, bool dialer)
        {
            s = stream;
            byte[] mine = new byte[36];
            rng.GetBytes(mine);
            Buffer.BlockCopy(Encoding.ASCII.GetBytes("DFL4"), 0, mine, 0, 4);
            s.Write(mine, 0, mine.Length);
            byte[] theirs = ReadExact(36);
            if (Encoding.ASCII.GetString(theirs, 0, 4) != "DFL4") throw new VersionException();
            byte[] d = dialer ? mine : theirs, l = dialer ? theirs : mine;
            byte[] e1 = Derive(master, "enc>", d, l), m1 = Derive(master, "mac>", d, l);
            byte[] e2 = Derive(master, "enc<", d, l), m2 = Derive(master, "mac<", d, l);
            Binding = Derive(master, "who?", d, l);
            if (dialer) { encOut = e1; macOut = m1; encIn = e2; macIn = m2; }
            else { encOut = e2; macOut = m2; encIn = e1; macIn = m1; }
        }

        // Names this one conversation. Signing it proves who's on the other end of it, not of some other.
        public readonly byte[] Binding;
        static byte[] Derive(byte[] master, string label, byte[] a, byte[] b)
        {
            using (HMACSHA256 h = new HMACSHA256(master))
            {
                MemoryStream ms = new MemoryStream();
                byte[] lb = Encoding.ASCII.GetBytes(label);
                ms.Write(lb, 0, lb.Length); ms.Write(a, 0, a.Length); ms.Write(b, 0, b.Length);
                return h.ComputeHash(ms.ToArray());
            }
        }

        static byte[] Tag(byte[] key, long seq, byte[] body)
        {
            using (HMACSHA256 h = new HMACSHA256(key))
            {
                byte[] sb = BitConverter.GetBytes(seq);
                h.TransformBlock(sb, 0, 8, sb, 0);
                h.TransformFinalBlock(body, 0, body.Length);
                return h.Hash;
            }
        }

        public static bool SameBytes(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            int x = 0;
            for (int i = 0; i < a.Length; i++) x |= a[i] ^ b[i];
            return x == 0;
        }

        static Aes NewAes(byte[] key)
        {
            Aes a = Aes.Create();
            a.KeySize = 256; a.Mode = CipherMode.CBC; a.Padding = PaddingMode.PKCS7; a.Key = key;
            return a;
        }

        public void Send(byte[] plain)
        {
            byte[] body;
            using (Aes a = NewAes(encOut))
            {
                byte[] iv = new byte[16];
                rng.GetBytes(iv);
                a.IV = iv;
                using (ICryptoTransform t = a.CreateEncryptor())
                {
                    byte[] ct = t.TransformFinalBlock(plain, 0, plain.Length);
                    body = new byte[16 + ct.Length];
                    Buffer.BlockCopy(iv, 0, body, 0, 16);
                    Buffer.BlockCopy(ct, 0, body, 16, ct.Length);
                }
            }
            byte[] tag = Tag(macOut, seqOut++, body);
            byte[] frame = new byte[4 + body.Length + 32];
            Buffer.BlockCopy(BitConverter.GetBytes(body.Length), 0, frame, 0, 4);
            Buffer.BlockCopy(body, 0, frame, 4, body.Length);
            Buffer.BlockCopy(tag, 0, frame, 4 + body.Length, 32);
            s.Write(frame, 0, frame.Length);
        }

        public byte[] Receive()
        {
            int len = BitConverter.ToInt32(ReadExact(4), 0);
            int max = seqIn == 0 ? 8192 : MaxFrame;   // small limit until the peer has proved itself
            if (len < 32 || len > max || len % 16 != 0) throw new IOException("bad frame");
            byte[] body = ReadExact(len);
            byte[] tag = ReadExact(32);
            if (!SameBytes(tag, Tag(macIn, seqIn, body))) throw new CryptographicException("pairing code doesn't match");
            seqIn++;
            using (Aes a = NewAes(encIn))
            {
                byte[] iv = new byte[16];
                Buffer.BlockCopy(body, 0, iv, 0, 16);
                a.IV = iv;
                using (ICryptoTransform t = a.CreateDecryptor()) return t.TransformFinalBlock(body, 16, body.Length - 16);
            }
        }

        byte[] ReadExact(int n)
        {
            byte[] b = new byte[n];
            int o = 0;
            while (o < n)
            {
                int r = s.Read(b, o, n - o);
                if (r <= 0) throw new EndOfStreamException("connection closed");
                o += r;
            }
            return b;
        }
    }

    class Packet
    {
        readonly MemoryStream ms = new MemoryStream();
        public readonly BinaryWriter W;
        public Packet(Msg m) { W = new BinaryWriter(ms, Encoding.UTF8); W.Write((byte)m); }
        public byte[] Bytes() { W.Flush(); return ms.ToArray(); }
    }

    class Peer
    {
        public string Name;
        public bool KeyboardHere;
        public List<Wire> Wires = new List<Wire>();
        public string Address;
        public long Version;
        public int Port;
        public string Host;
        public bool WasNear;
        public bool Tail;           // reached over Tailscale
        public double Trip = -1;    // milliseconds there and back, for the same line the keys and the mouse go down
        public string Way { get { return Trip < 0 ? "" : (Trip < 1 ? "under 1" : Math.Round(Trip).ToString()) + " ms" + (Tail ? DeskFlip.Tail.Relayed(Host) ? ", through a Tailscale relay" : ", direct" : ""); } }
        internal string LastWay = ""; internal int LastTold;
        public bool Distant;        // for the tests: as if it were
        public string Id = "";      // proved by its key; empty for versions that had none
        public volatile bool Allowed;
        public string App = "", Macs = "";
        public volatile int State; public bool Hinted;
        public volatile bool Closed;
        readonly TcpClient tcp;
        readonly SecureChannel ch;
        readonly Queue<byte[]> queue = new Queue<byte[]>();
        int mx, my; bool moving;

        public Peer(TcpClient t, SecureChannel c) { tcp = t; ch = c; Address = t.Client.RemoteEndPoint.ToString(); Host = ((IPEndPoint)t.Client.RemoteEndPoint).Address.ToString(); }

        public void Send(Packet p)
        {
            lock (queue) { FlushMove(); queue.Enqueue(p.Bytes()); Monitor.Pulse(queue); }
        }
        // Fast mice report 1000+ times a second, so movement is merged while the link is busy.
        public void SendMove(int dx, int dy)
        {
            lock (queue) { mx += dx; my += dy; moving = true; Monitor.Pulse(queue); }
        }
        void FlushMove()
        {
            if (!moving) return;
            Packet p = new Packet(Msg.Move); p.W.Write(mx); p.W.Write(my);
            queue.Enqueue(p.Bytes()); mx = my = 0; moving = false;
        }

        public void WriterLoop()
        {
            byte[] ping = new Packet(Msg.Ping).Bytes();
            try
            {
                while (!Closed)
                {
                    byte[] b = null;
                    lock (queue)
                    {
                        if (queue.Count == 0 && !moving) Monitor.Wait(queue, 1000);
                        if (queue.Count == 0) FlushMove();
                        if (queue.Count > 0) b = queue.Dequeue();
                    }
                    if (Closed) return;
                    ch.Send(b ?? ping);
                }
            }
            catch { Close(); }
        }
        public byte[] Receive() { return ch.Receive(); }
        public void SendNow(Packet p) { ch.Send(p.Bytes()); }
        public event Action OnClose;
        public void Close()
        {
            bool was = Closed; Closed = true;
            if (!was && OnClose != null) OnClose();
            try { tcp.Close(); } catch { }
            lock (queue) Monitor.PulseAll(queue);
        }
    }

    // A second connection for window pictures and files, so they never hold up the keyboard and mouse.
    class Bulk
    {
        readonly TcpClient tcp; readonly SecureChannel ch;
        public Bulk(Network net, Peer to, byte[] master, string me)
        {
            bool tail = to.Tail; tcp = Network.NewClient(tail);
            // A small buffer over the internet, or old pictures queue up ahead of new ones.
            tcp.NoDelay = true; tcp.SendBufferSize = tail ? 1 << 18 : 1 << 20;
            tcp.ReceiveTimeout = 5000; tcp.SendTimeout = 15000;
            IAsyncResult r = tcp.BeginConnect(to.Host, to.Port, null, null);
            if (!r.AsyncWaitHandle.WaitOne(3000)) { tcp.Close(); throw new IOException("timed out"); }
            tcp.EndConnect(r);
            try
            {
                if (tail) master = Network.TailKey(tcp, true);
                ch = new SecureChannel(tcp.GetStream(), master, true);
                Packet p = new Packet(Msg.BulkHello); p.W.Write(me); net.Trust.Prove(p, ch, true);
                ch.Send(p.Bytes());
                Peer who = new Peer(tcp, ch); BinaryReader hi = new BinaryReader(new MemoryStream(ch.Receive()), Encoding.UTF8); hi.ReadByte(); Network.ReadHello(who, hi, ch, true); if (who.Id != to.Id) throw new IOException("that isn't " + to.Name);
            }
            catch { tcp.Close(); throw; }
        }
        public void Send(Packet p)
        {
            byte[] b = p.Bytes();
#if SIM
            int kbps; if (int.TryParse(Environment.GetEnvironmentVariable("SIM_KBPS"), out kbps) && kbps > 0) lock (ch) { Thread.Sleep(25 + b.Length * 8 / kbps); }
#endif
            lock (ch) ch.Send(b);
        }
        public void Close() { try { tcp.Close(); } catch { } }
    }

    class Network
    {
        readonly Config cfg;
        volatile byte[] master; public Trust Trust;
        readonly Dictionary<string, Peer> peers = new Dictionary<string, Peer>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, DateTime> dialing = new Dictionary<string, DateTime>();
        TcpListener listener;
        UdpClient udp;
        volatile bool stop;

        public Func<Packet> MakeHello;
        public Action<Peer> Joined, Left;
        public Action<Peer, Msg, BinaryReader> Received;
        public Action<Peer, Msg, BinaryReader> BulkReceived;
        public Action<string> Problem;

        public Network(Config c) { cfg = c; master = SecureChannel.MasterKey(c.PairingCode); Trust = new Trust(c); }
        public void Rekey() { master = SecureChannel.MasterKey(cfg.PairingCode); }

        // lane 0 = windows, 1 = files. Throws if the PC can't be reached.
        readonly Dictionary<string, Bulk> lanes = new Dictionary<string, Bulk>();
        public void SendBulk(Peer p, int lane, Packet k)
        {
            string key = lane + p.Name.ToLowerInvariant();
            Bulk b;
            lock (lanes)
                if (!lanes.TryGetValue(key, out b)) { if (p.Closed) throw new IOException("gone"); b = new Bulk(this, p, master, cfg.Name); lanes[key] = b; }
            try { b.Send(k); }
            catch { b.Close(); lock (lanes) { Bulk c; if (lanes.TryGetValue(key, out c) && c == b) lanes.Remove(key); } throw; }
        }
        void DropBulk(string name)
        {
            lock (lanes) for (int i = 0; i < 4; i++) { Bulk b; string k = i + name.ToLowerInvariant(); if (lanes.TryGetValue(k, out b)) { b.Close(); lanes.Remove(k); } }
        }

        public Peer Find(string name) { lock (peers) { Peer p; return peers.TryGetValue(name, out p) ? p : null; } }
        public List<Peer> All() { lock (peers) return new List<Peer>(peers.Values); }

        // Over Tailscale the network itself has checked both PCs, and encrypts everything between them.
        // Each side confirms the other is on this account, then they agree on a key for this one connection.
        public static byte[] TailKey(TcpClient c, bool dialer)
        {
            IPEndPoint far = (IPEndPoint)c.Client.RemoteEndPoint, near = (IPEndPoint)c.Client.LocalEndPoint;
            if (!DeskFlip.Tail.InRange(far.Address) || near.Address.ToString() != DeskFlip.Tail.MyIp || !DeskFlip.Tail.IsMine(far.Address.ToString())) throw new IOException("not one of this account's PCs");
            Stream s = c.GetStream(); byte[] mine = new byte[32], theirs = new byte[32];
            using (RandomNumberGenerator g = RandomNumberGenerator.Create()) g.GetBytes(mine);
            if (dialer) { s.Write(Encoding.ASCII.GetBytes("DFT1"), 0, 4); s.Write(mine, 0, 32); }
            for (int o = 0; o < 32;) { int n = s.Read(theirs, o, 32 - o); if (n <= 0) throw new EndOfStreamException("connection closed"); o += n; }
            if (!dialer) s.Write(mine, 0, 32);
            using (SHA256 h = SHA256.Create()) { byte[] all = new byte[64]; Buffer.BlockCopy(dialer ? mine : theirs, 0, all, 0, 32); Buffer.BlockCopy(dialer ? theirs : mine, 0, all, 32, 32); return h.ComputeHash(all); }
        }
        public static TcpClient NewClient(bool tail)
        {
            TcpClient c = new TcpClient(AddressFamily.InterNetwork);
            if (tail) try { c.Client.Bind(new IPEndPoint(IPAddress.Parse(DeskFlip.Tail.MyIp), 0)); } catch { }
            return c;
        }

        // Notes in the log when a PC gets much further away or closer, or its route changes, so slowness can be explained afterwards.
        void Measure(Peer p)
        {
            Packet a = new Packet(Msg.Ping); a.W.Write(false); a.W.Write(System.Diagnostics.Stopwatch.GetTimestamp()); p.Send(a); if (p.Trip < 0) return;
            string kind = (p.Tail && DeskFlip.Tail.Relayed(p.Host) ? "relay" : "") + (p.Trip < 15 ? 0 : p.Trip < 50 ? 1 : p.Trip < 120 ? 2 : 3); int now = Environment.TickCount;
            if (kind == p.LastWay || p.LastWay != "" && unchecked(now - p.LastTold) < 60000) return; p.LastWay = kind; p.LastTold = now; Log.Write(p.Name + " is " + p.Way.Replace(" ms", " ms away"));
        }
        void TailLoop()
        {
            int tick = 0;
            while (!stop)
            {
                try
                {
                    foreach (Peer p in All()) Measure(p);
                    if (cfg.UseTailscale)
                    {
                        if (tick % 4 == 0) DeskFlip.Tail.Refresh();
                        // The local network gets first go: it's the shorter road.
                        if (tick >= 1)
                            foreach (TailPc t in DeskFlip.Tail.Mine())
                            {
                                if (!t.Online) continue;
                                int port = t.Port > 0 ? t.Port : cfg.Port; bool have; string known;
                                lock (manual) have = manual.TryGetValue(t.Ip + ":" + port, out known) && Find(known) != null;
                                // The lower address calls first. The other steps in if nothing happens, in case it's blocked one way.
                                bool first = Number(DeskFlip.Tail.MyIp) < Number(t.Ip);
                                if (!have && (first || tick % 4 == 3) && !Hosts(t.Ip)) Dial(t.Ip, port, true);
                            }
                    }
                }
                catch (Exception e) { Log.Write("Tailscale: " + e.Message); }
                tick++; Thread.Sleep(5000);
            }
        }
        static uint Number(string ip) { IPAddress a; if (!IPAddress.TryParse(ip, out a)) return 0; byte[] b = a.GetAddressBytes(); return (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]); }
        bool Hosts(string ip) { foreach (Peer p in All()) if (p.Host == ip) return true; return false; }

        static void Run(ThreadStart f) { Thread t = new Thread(f); t.IsBackground = true; t.Start(); }

        public void Start()
        {
            listener = new TcpListener(IPAddress.Any, cfg.Port);
            // Before anyone signs in, the service holds the port. It lets go as soon as someone does.
            for (int i = 0; ; i++) try { listener.Start(); break; } catch (SocketException) { if (i >= 20) throw; Thread.Sleep(500); }
            Run(AcceptLoop);
            try
            {
                udp = new UdpClient(AddressFamily.InterNetwork);
                udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                udp.Client.Bind(new IPEndPoint(IPAddress.Any, cfg.Port));
                Run(DiscoveryListen);
            }
            catch (Exception e) { Log.Write("Discovery unavailable: " + e.Message); }
            Run(DialLoop);
            Run(TailLoop);
        }

        public void Stop()
        {
            stop = true;
            try { listener.Stop(); } catch { }
            try { if (udp != null) udp.Close(); } catch { }
            foreach (Peer p in All()) p.Close();
        }

        void AcceptLoop()
        {
            while (!stop)
            {
                try { TcpClient c = listener.AcceptTcpClient(); Run(delegate { Session(c, false); }); }
                catch { if (stop) return; Thread.Sleep(200); }
            }
        }

        // ---- discovery: a signed "I'm here" broadcast every 3 seconds
        byte[] Beacon()
        {
            byte[] body = Encoding.UTF8.GetBytes("DFB1|" + cfg.Name + "|" + cfg.Port);
            using (HMACSHA256 h = new HMACSHA256(master))
            {
                byte[] t = h.ComputeHash(body), r = new byte[32 + body.Length];
                Buffer.BlockCopy(t, 0, r, 0, 32); Buffer.BlockCopy(body, 0, r, 32, body.Length);
                return r;
            }
        }

        void SendBeacons()
        {
            byte[] b = Beacon();
            foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (UnicastIPAddressInformation a in n.GetIPProperties().UnicastAddresses)
                {
                    if (a.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    try
                    {
                        using (UdpClient u = new UdpClient(new IPEndPoint(a.Address, 0)))
                        { u.EnableBroadcast = true; u.Send(b, b.Length, new IPEndPoint(IPAddress.Broadcast, cfg.Port)); }
                    }
                    catch { }
                }
            }
        }

        void DiscoveryListen()
        {
            while (!stop)
            {
                try
                {
                    IPEndPoint from = new IPEndPoint(IPAddress.Any, 0);
                    byte[] d = udp.Receive(ref from);
                    if (d.Length < 40 || d.Length > 300) continue;
                    byte[] body = new byte[d.Length - 32], tag = new byte[32];
                    Buffer.BlockCopy(d, 0, tag, 0, 32); Buffer.BlockCopy(d, 32, body, 0, body.Length);
                    using (HMACSHA256 h = new HMACSHA256(master)) if (!SecureChannel.SameBytes(tag, h.ComputeHash(body))) continue;
                    string[] p = Encoding.UTF8.GetString(body).Split('|');
                    int port;
                    if (p.Length != 3 || p[0] != "DFB1" || !int.TryParse(p[2], out port)) continue;
                    // One side dials, so two PCs never race to connect to each other.
                    if (Find(p[1]) == null && string.Compare(cfg.Name, p[1], StringComparison.OrdinalIgnoreCase) < 0)
                        Dial(from.Address.ToString(), port);
                }
                catch { if (stop) return; Thread.Sleep(200); }
            }
        }

        void DialLoop()
        {
            int tick = 0;
            while (!stop)
            {
                try
                {
                    if (udp != null) SendBeacons();
                    // Manual addresses are a fallback, so give discovery a head start.
                    if (tick++ >= 1)
                        foreach (string a in cfg.Peers)
                        {
                            string host = a; int port = cfg.Port;
                            int c = a.LastIndexOf(':');
                            if (c > 0) { host = a.Substring(0, c); int.TryParse(a.Substring(c + 1), out port); }
                            bool have = false;
                            lock (manual) { string known; have = manual.TryGetValue(host + ":" + port, out known) && Find(known) != null; }
                            if (!have) Dial(host, port);
                        }
                }
                catch (Exception e) { Log.Write("Dial: " + e.Message); }
                Thread.Sleep(3000);
            }
        }
        readonly Dictionary<string, string> manual = new Dictionary<string, string>();

        void Dial(string host, int port, bool tail = false)
        {
            string key = host + ":" + port;
            lock (dialing)
            {
                DateTime t;
                if (dialing.TryGetValue(key, out t) && (DateTime.UtcNow - t).TotalSeconds < 5) return;
                dialing[key] = DateTime.UtcNow;
            }
            Run(delegate
            {
                TcpClient c = NewClient(tail);
                try
                {
                    IAsyncResult r = c.BeginConnect(host, port, null, null);
                    if (!r.AsyncWaitHandle.WaitOne(3000)) { c.Close(); return; }
                    c.EndConnect(r);
                }
                catch { c.Close(); return; }
                Session(c, true, key, tail);
            });
        }

        DateTime lastBadCode = DateTime.MinValue;

        void Session(TcpClient c, bool dialer, string dialKey = null, bool tail = false)
        {
            Peer p = null; bool joined = false;
            try
            {
                c.NoDelay = true;
                c.ReceiveTimeout = 4000; c.SendTimeout = 4000;
                if (!dialer)
                {
                    byte[] four = new byte[4];
                    for (int n = 0; n < 4;) { n = c.Client.Receive(four, 4, SocketFlags.Peek); if (n == 0) return; if (n < 4) Thread.Sleep(5); }
                    if (Encoding.ASCII.GetString(four) == "DFT1")
                    {
                        if (!cfg.UseTailscale) { c.Close(); return; }
                        c.Client.Receive(four); tail = true;
                        // A PC that has just joined the tailnet may not be in our list yet.
                        if (!DeskFlip.Tail.IsMine(((IPEndPoint)c.Client.RemoteEndPoint).Address.ToString())) DeskFlip.Tail.Refresh();
                    }
                }
                byte[] key = tail ? TailKey(c, dialer) : master;
                SecureChannel ch = new SecureChannel(c.GetStream(), key, dialer);
                p = new Peer(c, ch); p.Tail = tail;
                { Packet hi = MakeHello(); Trust.Prove(hi, ch, dialer); p.SendNow(hi); }
                BinaryReader r = new BinaryReader(new MemoryStream(p.Receive()), Encoding.UTF8);
                Msg kind = (Msg)r.ReadByte();
                if (kind == Msg.BulkHello && !dialer)
                {
                    Peer owner = Find(r.ReadString());
                    Prove(p, r, ch, false);
                    if (owner == null || owner.Host != p.Host || p.Id == "" || owner.Id != p.Id) { c.Close(); return; }
                    c.ReceiveTimeout = 0; c.ReceiveBufferSize = 1 << 20;
                    owner.OnClose += delegate { try { c.Close(); } catch { } };
                    while (!owner.Closed)
                    {
                        BinaryReader m = new BinaryReader(new MemoryStream(p.Receive()), Encoding.UTF8);
                        BulkReceived(owner, (Msg)m.ReadByte(), m);
                    }
                    return;
                }
                if (kind != Msg.Hello) throw new IOException("no hello");
                ReadHello(p, r, ch, dialer);
                if (dialKey != null) lock (manual) manual[dialKey] = p.Name;
                if (string.Equals(p.Name, cfg.Name, StringComparison.OrdinalIgnoreCase))
                {
                    if (!IsSelf(c)) Problem("Two PCs are both called \"" + cfg.Name + "\". Rename one in its settings.");
                    c.Close(); return;
                }
                Run(p.WriterLoop);
                if (!Trust.Arrive(p)) { c.Close(); return; }
                try
                {
                    // Both sides have to be willing. Nothing it sends counts until then.
                    bool said = false, willing = false;
                    while (!(p.Allowed && willing))
                    {
                        if (p.Allowed && !said) { p.Send(new Packet(Msg.Ready)); said = true; }
                        if (p.Closed) return;
                        BinaryReader w = new BinaryReader(new MemoryStream(p.Receive()), Encoding.UTF8); if ((Msg)w.ReadByte() == Msg.Ready) willing = true;
                    }
                    if (!said) p.Send(new Packet(Msg.Ready));
                }
                finally { Trust.Leave(p); }
                lock (peers)
                {
                    if (peers.ContainsKey(p.Name)) { c.Close(); return; }
                    peers[p.Name] = p;
                }
                joined = true;
                Log.Write("Connected to " + p.Name + " at " + p.Address + (p.Tail ? " over Tailscale" : ""));
                Joined(p);
                while (!p.Closed)
                {
                    BinaryReader m = new BinaryReader(new MemoryStream(p.Receive()), Encoding.UTF8);
                    Msg t = (Msg)m.ReadByte();
                    if (t == Msg.Ping)
                    {
                        if (m.BaseStream.Length - m.BaseStream.Position < 9) continue; bool back = m.ReadBoolean(); long at = m.ReadInt64();
                        if (!back) { Packet e = new Packet(Msg.Ping); e.W.Write(true); e.W.Write(at); p.Send(e); continue; }
                        double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - at) * 1000.0 / System.Diagnostics.Stopwatch.Frequency; if (ms >= 0 && ms < 60000) p.Trip = p.Trip < 0 ? ms : p.Trip * .6 + ms * .4; continue;
                    }
                    if (t == Msg.Hello) ReadHello(p, m, null, false);
                    Received(p, t, m);
                }
            }
            catch (VersionException)
            {
                if ((DateTime.UtcNow - lastBadCode).TotalMinutes > 5) { lastBadCode = DateTime.UtcNow; Log.Write("A PC has a different DeskFlip version"); Problem("Another PC has a different version. Install the same one everywhere."); }
            }
            catch (CryptographicException)
            {
                Log.Write("Rejected a connection: pairing code doesn't match");
                if ((DateTime.UtcNow - lastBadCode).TotalMinutes > 5) { lastBadCode = DateTime.UtcNow; Problem("A PC tried to connect with a different pairing code."); }
            }
            catch (Exception e) { if (joined) Log.Write("Lost " + p.Name + ": " + e.Message); }
            finally
            {
                if (p != null) p.Close(); else c.Close();
                if (joined)
                {
                    lock (peers) { Peer cur; if (peers.TryGetValue(p.Name, out cur) && cur == p) peers.Remove(p.Name); }
                    DropBulk(p.Name);
                    Left(p);
                }
            }
        }

        static bool IsSelf(TcpClient c)
        {
            try { return ((IPEndPoint)c.Client.RemoteEndPoint).Address.Equals(((IPEndPoint)c.Client.LocalEndPoint).Address); }
            catch { return false; }
        }

        static void Prove(Peer p, BinaryReader r, SecureChannel ch, bool dialer)
        {
            if (ch == null || r.BaseStream.Position >= r.BaseStream.Length) return; string pub = r.ReadString(); int n = r.ReadInt32(); if (n < 1 || n > 1024) throw new IOException("bad proof");
            // It signed its own side of this conversation: the opposite of ours.
            if (!Identity.Check(pub, Trust.Claim(ch.Binding, !dialer), r.ReadBytes(n))) throw new IOException("it couldn't prove who it is"); p.Id = Identity.Id(pub);
        }
        public static void ReadHello(Peer p, BinaryReader r, SecureChannel ch, bool dialer)
        {
            string n = Config.CleanName(r.ReadString());
            if (n == "") throw new IOException("peer has no name");
            if (p.Name == null) p.Name = n;
            p.KeyboardHere = r.ReadBoolean();
            p.Wires = Wire.Parse(r.ReadString());
            p.Version = r.ReadInt64();
            p.Port = r.ReadInt32();
            p.App = r.ReadString();
            if (r.BaseStream.Position < r.BaseStream.Length) p.Macs = r.ReadString();
            Prove(p, r, ch, dialer);
        }
    }
}
