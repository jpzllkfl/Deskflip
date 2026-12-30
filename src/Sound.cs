// Plays another PC's sound here. That PC records what it's playing (Windows calls it loopback) and sends it along.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace DeskFlip
{
    class Sound
    {
        public const int Rate = 48000, Step = 480;     // 10 ms, two channels
        readonly Engine eng; readonly object gate = new object();
        readonly Dictionary<string, Player> players = new Dictionary<string, Player>(); readonly Dictionary<string, Peer> listeners = new Dictionary<string, Peer>(); bool recording; volatile bool stop;
        public Sound(Engine e) { eng = e; }
        public void Stop() { stop = true; if (silenced) try { Speakers(false); } catch { } lock (gate) { foreach (Player p in players.Values) p.Stop(); players.Clear(); listeners.Clear(); } }

        // ---- choosing whose sound plays here

        public void Joined(Peer p) { Friend f = eng.Trust.Of(p.Id); if (f != null && f.Hear) Tell(p, true, f.Mute); }
        static void Tell(Peer p, bool on, bool hush) { Packet k = new Packet(Msg.Hear); k.W.Write(on); k.W.Write(hush); p.Send(k); }
        public void Hear(string key, bool on)
        {
            Friend f = eng.Trust.Of(key); if (f == null) return; f.Hear = on; eng.Cfg.Save();
            foreach (Peer p in eng.Net.All()) if (p.Id == key) Tell(p, on, f.Mute);
            if (!on) lock (gate) { Player x; if (players.TryGetValue(key, out x)) { x.Stop(); players.Remove(key); } }
        }
        public void Volume(string key, int v) { Friend f = eng.Trust.Of(key); if (f == null) return; f.Vol = v; eng.Cfg.Save(); }
        public void Hush(string key, bool on) { Friend f = eng.Trust.Of(key); if (f == null) return; f.Mute = on; eng.Cfg.Save(); if (f.Hear) foreach (Peer p in eng.Net.All()) if (p.Id == key) Tell(p, true, on); }

        // Silences this PC's own speakers while another PC plays its sound, and gives them back afterwards.
        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IVolume
        {
            [PreserveSig] int a(IntPtr p); [PreserveSig] int b(IntPtr p); [PreserveSig] int c(out uint n); [PreserveSig] int d(float f, ref Guid g); [PreserveSig] int e(float f, ref Guid g); [PreserveSig] int f(out float f); [PreserveSig] int g(out float f); [PreserveSig] int h(uint n, float f, ref Guid g); [PreserveSig] int i(uint n, float f, ref Guid g); [PreserveSig] int j(uint n, out float f); [PreserveSig] int k(uint n, out float f);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool on, ref Guid g); [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool on);
        }
        public static bool? Speakers(bool? mute) { IDevice d; object o; Guid g = typeof(IVolume).GUID, none = Guid.Empty; if (((IEnumerator_)new Enumerator()).GetDefaultAudioEndpoint(0, 0, out d) < 0 || d.Activate(ref g, 23, IntPtr.Zero, out o) < 0) return null; IVolume v = (IVolume)o; bool was; if (v.GetMute(out was) < 0) return null; if (mute != null && mute != was) v.SetMute(mute.Value, ref none); return was; }
        readonly HashSet<string> hush = new HashSet<string>(); bool silenced;
        void Quieten()
        {
            bool want; lock (gate) { hush.RemoveWhere(delegate(string k) { return !listeners.ContainsKey(k); }); want = hush.Count > 0; if (want == silenced) return; silenced = want; }
            ThreadPool.QueueUserWorkItem(delegate { try { if (want) { if (Speakers(true) == true) lock (gate) silenced = false; } else Speakers(false); } catch (Exception e) { Log.Write("Speakers: " + e.Message); } });      // muted already? then leave it that way later
        }
        public void Gone(Peer p) { try { GoneFrom(p); } finally { Quieten(); } }
        void GoneFrom(Peer p) { lock (gate) { listeners.Remove(p.Id); Player x; if (players.TryGetValue(p.Id, out x)) { x.Stop(); players.Remove(p.Id); } if (players.TryGetValue("mic " + p.Id, out x)) { x.Stop(); players.Remove("mic " + p.Id); } } }

        // Another PC wants to hear this one, or has heard enough.
        public void Asked(Peer p, bool on, bool quiet)
        {
            if (!on) { lock (gate) listeners.Remove(p.Id); Quieten(); return; }
            if (!eng.Trust.Can(p, May.Hear)) { eng.Tell1(p, eng.Cfg.Name + " doesn't share its sound with this PC", "Change that on " + eng.Cfg.Name + "'s PCs page."); return; }
            // Two PCs playing each other would howl. The newest choice wins.
            Friend f = eng.Trust.Of(p.Id); if (f != null && f.Hear) { Hear(p.Id, false); eng.Hud("Sound now plays on " + p.Name, "This PC stopped playing its sound, so they don't echo.", false); }
            lock (gate) { listeners[p.Id] = p; if (quiet) hush.Add(p.Id); else hush.Remove(p.Id); } Quieten(); lock (gate) { if (recording) return; recording = true; } Thread t = new Thread(Record); t.IsBackground = true; t.Name = "sound"; t.Priority = ThreadPriority.AboveNormal; t.Start();
        }

        // ---- recording what this PC plays

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class Enumerator { }
        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IEnumerator_ { [PreserveSig] int EnumAudioEndpoints(int f, int m, out IntPtr d); [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IDevice d); }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDevice { [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o); [PreserveSig] int OpenPropertyStore(int a, out IntPtr s); [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id); }
        [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IClient
        {
            [PreserveSig] int Initialize(int mode, uint flags, long dur, long per, ref WAVEFORMATEX f, IntPtr s); [PreserveSig] int GetBufferSize(out uint n); [PreserveSig] int GetStreamLatency(out long l); [PreserveSig] int GetCurrentPadding(out uint n);
            [PreserveSig] int IsFormatSupported(int m, ref WAVEFORMATEX f, IntPtr c); [PreserveSig] int GetMixFormat(out IntPtr f); [PreserveSig] int GetDevicePeriod(out long a, out long b); [PreserveSig] int Start(); [PreserveSig] int Stop(); [PreserveSig] int Reset(); [PreserveSig] int SetEventHandle(IntPtr h);
            [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        }
        [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ICapture { [PreserveSig] int GetBuffer(out IntPtr d, out uint n, out uint flags, out ulong a, out ulong b); [PreserveSig] int ReleaseBuffer(uint n); [PreserveSig] int GetNextPacketSize(out uint n); }
        [StructLayout(LayoutKind.Sequential, Pack = 2)] public struct WAVEFORMATEX { public ushort tag, channels; public uint rate, bytes; public ushort align, bits, extra; }
        public static WAVEFORMATEX Format() { WAVEFORMATEX f = new WAVEFORMATEX(); f.tag = 1; f.channels = 2; f.rate = Rate; f.bits = 16; f.align = 4; f.bytes = Rate * 4; return f; }

        static void Ok(int hr, string what) { if (hr < 0) throw new IOException(what + ", 0x" + hr.ToString("X8")); }
        static string Default(IEnumerator_ e, bool mic) { IDevice d; string id; return e.GetDefaultAudioEndpoint(mic ? 1 : 0, 0, out d) < 0 || d.GetId(out id) < 0 ? "" : id; }

        void Record()
        {
            bool told = false;
            while (!stop)
            {
                lock (gate) if (listeners.Count == 0) { recording = false; return; }
                try { Loopback(delegate(short[] s) { Send(s); }, delegate { if (stop) return false; lock (gate) return listeners.Count > 0; }); told = false; }
                catch (Exception e) { if (!told) { told = true; Log.Write("Sound: " + e.Message); } Thread.Sleep(3000); }     // no speakers plugged in, or they were just changed
            }
        }
        // Hands over 10 ms at a time until told to stop, or the speakers change.
        public static void Loopback(Action<short[]> got, Func<bool> on) { Capture(false, got, on); }
        public static void Capture(bool mic, Action<short[]> got, Func<bool> on)
        {
            IEnumerator_ e = (IEnumerator_)new Enumerator(); IDevice d; Ok(e.GetDefaultAudioEndpoint(mic ? 1 : 0, 0, out d), mic ? "no microphone" : "no speakers"); string id = Default(e, mic); object o; Guid g = typeof(IClient).GUID; Ok(d.Activate(ref g, 23, IntPtr.Zero, out o), "speakers"); IClient c = (IClient)o; WAVEFORMATEX f = Format();
            Ok(c.Initialize(0, (mic ? 0u : 0x00020000u) | 0x80000000u | 0x08000000u, 2000000, 0, ref f, IntPtr.Zero), "recording"); g = typeof(ICapture).GUID; Ok(c.GetService(ref g, out o), "recorder"); ICapture r = (ICapture)o; Ok(c.Start(), "starting");
            try
            {
                short[] block = new short[Step * 2]; int have = 0, tick = 0;
                while (on())
                {
                    uint n; Ok(r.GetNextPacketSize(out n), "reading");
                    if (n == 0) { Thread.Sleep(3); if (++tick % 300 == 0 && Default(e, mic) != id) return; continue; }
                    IntPtr p; uint fl; ulong a, b; Ok(r.GetBuffer(out p, out n, out fl, out a, out b), "reading"); short[] t = new short[n * 2]; if ((fl & 2) == 0) Marshal.Copy(p, t, 0, t.Length); r.ReleaseBuffer(n);
                    for (int i = 0; i < t.Length; i++) { block[have++] = t[i]; if (have == block.Length) { got(block); block = new short[Step * 2]; have = 0; } }
                }
            }
            finally { c.Stop(); Marshal.ReleaseComObject(r); Marshal.ReleaseComObject(c); }
        }

        // ---- this PC's microphone, on another PC. Only ever started here, by you.

        public const string Cable = "CABLE Input"; volatile Peer micTo; int micJob; public string MicOn { get { Peer p = micTo; return p == null ? "" : p.Name; } } public string MicId { get { Peer p = micTo; return p == null ? "" : p.Id; } }
        public void MicTo(Peer p)
        {
            int j = Interlocked.Increment(ref micJob); micTo = p; if (eng.DropPill != null) eng.DropPill("mic"); if (p == null) return; Journal.Write("This PC's microphone was sent to " + p.Name);
            if (eng.ShowPill != null) { Pill x = new Pill(); x.Key = "mic"; x.Pc = p.Name; x.Title = p.Name + " can hear you"; x.Detail = "This PC's microphone is on"; x.Button = "Stop"; x.Do = delegate { MicTo(null); }; eng.ShowPill(x); }
            Thread t = new Thread(delegate()
            {
                Func<bool> on = delegate { return !stop && j == micJob && !p.Closed; };
                try { while (on()) Capture(true, delegate(short[] s) { eng.Net.SendBulk(p, 2, Frame(Msg.Mic, s, p.Tail, 0)); }, on); } catch (Exception e) { Log.Write("Microphone: " + e.Message); if (!p.Closed) eng.Hud("The microphone isn't working", e.Message.StartsWith("no microphone") ? "There's none plugged in here." : e.Message.Contains("80070005") ? "Windows is keeping it from desktop apps. Allow them in Settings, Privacy, Microphone." : e.Message, true); }
                if (j == micJob) MicTo(null);
            }); t.IsBackground = true; t.Name = "mic"; t.Priority = ThreadPriority.AboveNormal; t.Start();
        }
        Packet Frame(Msg m, short[] s, bool small, int n) { Packet k = new Packet(m); k.W.Write(n); k.W.Write(small); byte[] b; if (small) b = Squeeze(s); else { b = new byte[s.Length * 2]; Buffer.BlockCopy(s, 0, b, 0, b.Length); } k.W.Write(b.Length); k.W.Write(b); return k; }
        // Here it goes into a virtual cable, whose other end programs see as a microphone.
        int told; public static bool HasCable { get { return Player.Find(Cable) >= 0; } }
        public void HeardMic(Peer p, BinaryReader r)
        {
            if (!eng.Trust.Can(p, May.Control)) return; short[] s = Unpack(r); if (s == null) return; string key = "mic " + p.Id; Player x;
            lock (gate) if (!players.TryGetValue(key, out x)) { if (!HasCable) { if (unchecked(Environment.TickCount - told) > 20000 || told == 0) { told = Environment.TickCount; eng.Tell1(p, eng.Cfg.Name + " needs a virtual audio cable", "Install VB-CABLE on it, then pick CABLE Output as the microphone in Teams."); } return; } players[key] = x = new Player(p.Name, Cable); }
            x.Add(s);
        }
        static short[] Unpack(BinaryReader r) { r.ReadInt32(); bool small = r.ReadBoolean(); int n = r.ReadInt32(); if (n < 1 || n > 20000) return null; byte[] b = r.ReadBytes(n); if (small) return Expand(b); short[] s = new short[b.Length / 2]; Buffer.BlockCopy(b, 0, s, 0, s.Length * 2); return s; }

        int seq, quiet;
        void Send(short[] s)
        {
            bool silent = true; foreach (short x in s) if (x > 2 || x < -2) { silent = false; break; }
            quiet = silent ? quiet + 1 : 0; if (quiet > 30) return;      // say nothing while there's nothing to hear
            List<Peer> to; lock (gate) to = new List<Peer>(listeners.Values); seq++;
            foreach (Peer p in to)
            {
                // Plain on the local network. A quarter of the size over the internet.
                Packet k = Frame(Msg.Sound, s, p.Tail, seq);
                try { eng.Net.SendBulk(p, 2, k); } catch { lock (gate) listeners.Remove(p.Id); }
            }
        }

        // ---- a simple 4-to-1 squeeze (IMA ADPCM). Each block stands alone, so a lost one does no lasting harm.

        static readonly int[] shift = { -1, -1, -1, -1, 2, 4, 6, 8 }, steps = Steps();
        static int[] Steps() { int[] t = { 7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97, 107, 118, 130, 143, 157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449, 494, 544, 598, 658, 724, 796, 876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066, 2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428, 4871, 5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899, 15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767 }; return t; }
        static int Clamp(int v, int a, int b) { return v < a ? a : v > b ? b : v; }
        static int Next(int code, ref int pred, ref int at) { int s = steps[at], d = s >> 3; if ((code & 4) != 0) d += s; if ((code & 2) != 0) d += s >> 1; if ((code & 1) != 0) d += s >> 2; pred = Clamp(pred + ((code & 8) != 0 ? -d : d), -32768, 32767); at = Clamp(at + shift[code & 7], 0, 88); return pred; }
        [ThreadStatic] static int[] carried; static int[] carry { get { if (carried == null) carried = new int[2]; return carried; } }
        public byte[] Squeeze(short[] s)
        {
            int n = s.Length / 2; byte[] o = new byte[6 + n]; int w = 6;
            for (int c = 0; c < 2; c++) { int p = s[c], a = carry[c]; o[c * 3] = (byte)p; o[c * 3 + 1] = (byte)(p >> 8); o[c * 3 + 2] = (byte)a; }
            int[] pr = { s[0], s[1] }, ix = { carry[0], carry[1] };
            for (int i = 0; i < n; i++)
            {
                int both = 0;
                for (int c = 0; c < 2; c++) { int d = s[i * 2 + c] - pr[c], k = 0, st = steps[ix[c]]; if (d < 0) { k = 8; d = -d; } if (d >= st) { k |= 4; d -= st; } if (d >= st >> 1) { k |= 2; d -= st >> 1; } if (d >= st >> 2) k |= 1; Next(k, ref pr[c], ref ix[c]); both |= k << (c * 4); }
                o[w++] = (byte)both;
            }
            carry[0] = ix[0]; carry[1] = ix[1]; return o;
        }
        public static short[] Expand(byte[] b)
        {
            if (b.Length < 7 || b.Length > 20000) return new short[0]; int n = b.Length - 6; short[] o = new short[n * 2]; int[] pr = new int[2], ix = new int[2];
            for (int c = 0; c < 2; c++) { pr[c] = (short)(b[c * 3] | b[c * 3 + 1] << 8); ix[c] = Clamp(b[c * 3 + 2], 0, 88); }
            for (int i = 0; i < n; i++) for (int c = 0; c < 2; c++) o[i * 2 + c] = (short)Next(b[6 + i] >> (c * 4) & 15, ref pr[c], ref ix[c]);
            return o;
        }

        // ---- playing it here

        public void Heard(Peer p, BinaryReader r)
        {
            short[] s = Unpack(r); if (s == null) return;
            Friend f = eng.Trust.Of(p.Id); if (f == null || !f.Hear) return; Player x; lock (gate) if (!players.TryGetValue(p.Id, out x)) players[p.Id] = x = new Player(p.Name); if (f.Vol < 100) for (int i = 0; i < s.Length; i++) s[i] = (short)(s[i] * f.Vol * f.Vol / 10000); x.Add(s);
        }

        public class Player
        {
            [DllImport("winmm.dll")] static extern int waveOutOpen(out IntPtr h, int dev, ref WAVEFORMATEX f, IntPtr cb, IntPtr i, int flags);
            [DllImport("winmm.dll")] static extern int waveOutPrepareHeader(IntPtr h, IntPtr hdr, int n); [DllImport("winmm.dll")] static extern int waveOutUnprepareHeader(IntPtr h, IntPtr hdr, int n); [DllImport("winmm.dll")] static extern int waveOutWrite(IntPtr h, IntPtr hdr, int n); [DllImport("winmm.dll")] static extern int waveOutReset(IntPtr h); [DllImport("winmm.dll")] static extern int waveOutPause(IntPtr h); [DllImport("winmm.dll")] static extern int waveOutRestart(IntPtr h); [DllImport("winmm.dll")] static extern int waveOutClose(IntPtr h);
            [StructLayout(LayoutKind.Sequential)] struct WAVEHDR { public IntPtr data; public int len, got; public IntPtr user; public int flags, loops; public IntPtr next, res; }
            readonly Queue<short[]> queue = new Queue<short[]>(); volatile bool stop; readonly string name; public int Played;
            [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct WAVEOUTCAPS { public short mid, pid; public int ver; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string name; public int formats; public short channels, res; public int support; }
            [DllImport("winmm.dll")] static extern int waveOutGetNumDevs(); [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern int waveOutGetDevCapsW(IntPtr i, out WAVEOUTCAPS c, int n);
            public static int Find(string starts) { for (int i = 0; i < waveOutGetNumDevs(); i++) { WAVEOUTCAPS c; if (waveOutGetDevCapsW(new IntPtr(i), out c, Marshal.SizeOf(typeof(WAVEOUTCAPS))) == 0 && c.name.StartsWith(starts, StringComparison.OrdinalIgnoreCase)) return i; } return -1; }
            readonly string device;
            public Player(string n) : this(n, null) { }
            public Player(string n, string dev) { name = n; device = dev; Thread t = new Thread(Play); t.IsBackground = true; t.Name = "speaker"; t.Priority = ThreadPriority.AboveNormal; t.Start(); }
            // Clocks drift and networks bunch things up. More than a fifth of a second behind, skip ahead.
            public void Add(short[] s) { if (s.Length == 0) return; lock (queue) { queue.Enqueue(s); if (queue.Count > 20) while (queue.Count > 8) queue.Dequeue(); Monitor.Pulse(queue); } }
            public void Stop() { stop = true; lock (queue) Monitor.PulseAll(queue); }
            void Play()
            {
                int size = Marshal.SizeOf(typeof(WAVEHDR)); bool told = false;
                while (!stop)
                {
                    IntPtr h; WAVEFORMATEX f = Format(); int e = waveOutOpen(out h, device == null ? -1 : Find(device), ref f, IntPtr.Zero, IntPtr.Zero, 0); if (e != 0) { if (!told) Log.Write("Sound from " + name + ": no speakers here"); told = true; lock (queue) queue.Clear(); Thread.Sleep(3000); continue; }
                    told = false; const int N = 8; IntPtr[] hdr = new IntPtr[N], mem = new IntPtr[N]; bool[] busy = new bool[N]; for (int i = 0; i < N; i++) { hdr[i] = Marshal.AllocHGlobal(size); mem[i] = Marshal.AllocHGlobal(20000 * 4); }
                    try
                    {
                        bool flowing = false, held = false; int idle = 0, lead = 0;
                        while (!stop)
                        {
                            int free = -1, on = 0; for (int i = 0; i < N; i++) { if (busy[i] && (((WAVEHDR)Marshal.PtrToStructure(hdr[i], typeof(WAVEHDR))).flags & 1) != 0) { waveOutUnprepareHeader(h, hdr[i], size); busy[i] = false; } if (busy[i]) on++; else if (free < 0) free = i; }
                            short[] s = null; lock (queue) { if (on == 0 && !held) flowing = false; if (!flowing && queue.Count >= 6) { flowing = held = true; lead = 0; waveOutPause(h); } if (flowing && free >= 0 && queue.Count > 0) s = queue.Dequeue(); else Monitor.Wait(queue, 4); }
                            if (s == null) { if (on == 0 && ++idle > 7500) break; continue; }      // half a minute of nothing: let go, and pick up new speakers next time
                            idle = 0; Marshal.Copy(s, 0, mem[free], s.Length); WAVEHDR w = new WAVEHDR(); w.data = mem[free]; w.len = s.Length * 2; Marshal.StructureToPtr(w, hdr[free], false);
                            if (waveOutPrepareHeader(h, hdr[free], size) != 0 || waveOutWrite(h, hdr[free], size) != 0) break; busy[free] = true; Played++;
                            if (held && ++lead == 6) { held = false; waveOutRestart(h); }      // start with a full cushion, not one block at a time
                        }
                    }
                    finally { waveOutReset(h); for (int i = 0; i < N; i++) { if (busy[i]) waveOutUnprepareHeader(h, hdr[i], size); Marshal.FreeHGlobal(hdr[i]); Marshal.FreeHGlobal(mem[i]); } waveOutClose(h); }
                    lock (queue) while (!stop && queue.Count == 0) Monitor.Wait(queue, 1000);
                }
            }
        }
    }
}
