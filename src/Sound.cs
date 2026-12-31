// Plays another PC's sound here. That PC records what it's playing (Windows calls it loopback) and sends it along.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace DeskFlip
{
    partial class Sound
    {
        public const int Rate = 48000, Step = 480;     // 10 ms, two channels
        readonly Engine eng; readonly object gate = new object();
        readonly Dictionary<string, Player> players = new Dictionary<string, Player>(); readonly Dictionary<string, Peer> listeners = new Dictionary<string, Peer>(); bool recording; volatile bool stop;
        public Sound(Engine e) { eng = e; if (e == null) return; Thread t = new Thread(Watch); t.IsBackground = true; t.Name = "calls"; t.Start(); }
        public void Stop() { stop = true; if (Muted) try { Mics(false, false); } catch { } if (silenced) try { Speakers(false); } catch { } lock (gate) { foreach (Player p in players.Values) p.Stop(); players.Clear(); listeners.Clear(); } }

        // ---- choosing whose sound plays here

        public void Joined(Peer p) { Friend f = eng.Trust.Of(p.Id); if (f != null && f.Hear) Tell(p, true, f.Mute); if (call != "") Say(p); if (Muted && eng.Cfg.KeyboardHere) { Packet k = new Packet(Msg.Mute); k.W.Write((byte)1); p.Send(k); } }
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
            Later.Do(delegate { try { if (want) { if (Speakers(true) == true) lock (gate) silenced = false; } else Speakers(false); } catch (Exception e) { Log.Write("Speakers: " + e.Message); } });      // muted already? then leave it that way later
        }
        public void Gone(Peer p) { try { GoneFrom(p); } finally { Quieten(); } }
        void GoneFrom(Peer p) { LeftCall(p); lock (gate) { listeners.Remove(p.Id); Player x; if (players.TryGetValue(p.Id, out x)) { x.Stop(); players.Remove(p.Id); } if (players.TryGetValue("mic " + p.Id, out x)) { x.Stop(); players.Remove("mic " + p.Id); } } }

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
        interface IEnumerator_ { [PreserveSig] int EnumAudioEndpoints(int f, int m, out IList_ d); [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IDevice d); [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IDevice d); }
        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IList_ { [PreserveSig] int GetCount(out int n); [PreserveSig] int Item(int i, out IDevice d); }
        [StructLayout(LayoutKind.Sequential, Pack = 4)] struct KEY { public Guid g; public int id; } [StructLayout(LayoutKind.Sequential)] struct VARIANT { public ushort vt, a, b, c; public IntPtr p, q; }
        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IProps { [PreserveSig] int GetCount(out int n); [PreserveSig] int GetAt(int i, out KEY k); [PreserveSig] int GetValue(ref KEY k, out VARIANT v); }
        [DllImport("ole32.dll")] static extern int PropVariantClear(ref VARIANT v);
        // Not in the documentation, but how every sound switcher has done it since Windows 7.
        [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")] class Policy { }
        [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPolicy { void a(); void b(); void c(); void d(); void e(); void f(); void g(); void h(); void i(); void j(); [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role); }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDevice { [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o); [PreserveSig] int OpenPropertyStore(int a, out IProps s); [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id); }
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

        // ---- the microphones and speakers plugged in here, by the names Windows shows

        public class Item { public string Name = "", Id = ""; }
        public static List<Item> Devices(bool mic)
        {
            List<Item> l = new List<Item>(); IList_ all; int n; if (((IEnumerator_)new Enumerator()).EnumAudioEndpoints(mic ? 1 : 0, 1, out all) < 0 || all.GetCount(out n) < 0) return l;
            for (int i = 0; i < n; i++)
            {
                IDevice d; IProps s; Item x = new Item(); if (all.Item(i, out d) < 0 || d.GetId(out x.Id) < 0 || d.OpenPropertyStore(0, out s) < 0) continue;
                KEY k = new KEY(); k.g = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"); k.id = 14; VARIANT v; if (s.GetValue(ref k, out v) < 0) continue; if (v.vt == 31) x.Name = Marshal.PtrToStringUni(v.p); PropVariantClear(ref v); if (x.Name == "") continue;
                string name = x.Name; for (int j = 2; l.Exists(delegate(Item o) { return o.Name == x.Name; }); j++) x.Name = name + " (" + j + ")"; l.Add(x);      // two of the same kind
            }
            return l;
        }
        // The one asked for if it's plugged in, or else the one Windows uses.
        static string Chosen(IEnumerator_ e, bool mic, string want) { if (!string.IsNullOrEmpty(want)) { Item x = Devices(mic).Find(delegate(Item o) { return o.Name == want; }); if (x != null) return x.Id; } return Default(e, mic); }
        public static void Speakers_(string id) { IPolicy p = (IPolicy)new Policy(); for (int i = 0; i < 3; i++) Ok(p.SetDefaultEndpoint(id, i), "choosing speakers"); }
        // VB-CABLE's installer often makes itself this PC's speakers. Programs would then play into the pretend microphone, and the others on
        // a call would hear themselves. Hands the sound back to real speakers. "" when nothing was wrong, null when there are none.
        public static string FreeSpeakers(string skip = "VB-Audio")
        {
            IEnumerator_ e = (IEnumerator_)new Enumerator(); string now = Default(e, false); List<Item> l = Devices(false); Item at = l.Find(delegate(Item o) { return o.Id == now; }); if (at == null || !at.Name.StartsWith(Cable, StringComparison.OrdinalIgnoreCase)) return "";
            Item to = l.Find(delegate(Item o) { return !o.Name.StartsWith("CABLE", StringComparison.OrdinalIgnoreCase) && o.Name.IndexOf(skip, StringComparison.OrdinalIgnoreCase) < 0; }); if (to == null) return null; Speakers_(to.Id); return to.Name;
        }

        void Record()
        {
            bool told = false;
            while (!stop)
            {
                lock (gate) if (listeners.Count == 0) { recording = false; return; }
                try { Loopback(delegate(short[] s) { Send(s); }, delegate { if (stop) return false; lock (gate) return listeners.Count > 0; }); told = false; }
                catch (Exception e) { if (!told) { told = true; Log.Write("Sound: " + e.Message); List<Peer> all; lock (gate) all = new List<Peer>(listeners.Values); foreach (Peer p in all) eng.Tell1(p, "No sound from " + eng.Cfg.Name, e.Message.StartsWith("no speakers") ? "Windows needs speakers there before it plays anything. A monitor with sound will do." : e.Message); } Thread.Sleep(3000); }     // no speakers plugged in, or they were just changed
            }
        }
        // Hands over 10 ms at a time until told to stop, or the speakers change.
        public static void Loopback(Action<short[]> got, Func<bool> on) { Capture(false, null, got, on); }
        public static void Capture(bool mic, Func<string> want, Action<short[]> got, Func<bool> on)
        {
            IEnumerator_ e = (IEnumerator_)new Enumerator(); IDevice d; string id = Chosen(e, mic, want == null ? "" : want()); if (id == "") throw new IOException(mic ? "no microphone" : "no speakers"); Ok(e.GetDevice(id, out d), mic ? "no microphone" : "no speakers"); object o; Guid g = typeof(IClient).GUID; Ok(d.Activate(ref g, 23, IntPtr.Zero, out o), "speakers"); IClient c = (IClient)o; WAVEFORMATEX f = Format();
            Ok(c.Initialize(0, (mic ? 0u : 0x00020000u) | 0x80000000u | 0x08000000u, 2000000, 0, ref f, IntPtr.Zero), "recording"); g = typeof(ICapture).GUID; Ok(c.GetService(ref g, out o), "recorder"); ICapture r = (ICapture)o; Ok(c.Start(), "starting");
            try
            {
                short[] block = new short[Step * 2]; int have = 0, tick = 0;
                while (on())
                {
                    uint n; Ok(r.GetNextPacketSize(out n), "reading");
                    if (n == 0) { Thread.Sleep(3); if (++tick % 300 == 0 && Chosen(e, mic, want == null ? "" : want()) != id) return; continue; }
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
            // It says what it can do, and it can't do this yet.
            if (p != null && (p.State & PcState.Tells) != 0 && (p.State & PcState.Cable) == 0) { Packet k = new Packet(Msg.Link); k.W.Write("https://vb-audio.com/Cable/"); p.Send(k); eng.Hud(p.Name + " needs VB-CABLE first", "It's free. Its page is open on " + p.Name + ". Install it, restart, and try again.", true); return; }
            int j = Interlocked.Increment(ref micJob); micTo = p; if (eng.DropPill != null) eng.DropPill("mic"); if (p == null) return; Journal.Write("This PC's microphone was sent to " + p.Name);
            if (eng.ShowPill != null) { Pill x = new Pill(); x.Key = "mic"; x.Pc = p.Name; x.Title = p.Name + " can hear you"; x.Detail = "This PC's microphone is on"; x.Button = "Stop"; x.Do = delegate { MicTo(null); }; eng.ShowPill(x); }
            Thread t = new Thread(delegate()
            {
                Func<bool> on = delegate { return !stop && j == micJob && !p.Closed; };
                int heard = 0, tries = 0;
                // Unplugged in the middle of a call: carry on with another one, or with this one when it's back.
                while (on()) try { Capture(true, delegate { return eng.Cfg.Microphone; }, delegate(short[] s) { heard = Environment.TickCount | 1; tries = 0; Level = Loud(s, Level); eng.Net.SendBulk(p, 2, Frame(Msg.Mic, s, p.Tail, 0)); }, on); } catch (Exception e) { if (heard != 0 && on() && ++tries < 20) { Level = 0; Thread.Sleep(500); continue; } Log.Write("Microphone: " + e.Message); if (!p.Closed) eng.Hud("The microphone isn't working", e.Message.StartsWith("no microphone") ? "There's none plugged in here." : e.Message.Contains("80070005") ? "Windows is keeping it from desktop apps. Allow them in Settings, Privacy, Microphone." : e.Message, true); break; }
                Level = 0; if (j == micJob) MicTo(null);
            }); t.IsBackground = true; t.Name = "mic"; t.Priority = ThreadPriority.AboveNormal; t.Start();
        }
        // How loud you are, 0 to 100, for the meter. Rises at once and falls slowly.
        public volatile int Level; static int Loud(short[] s, int was) { int top = 0; foreach (short x in s) top = Math.Max(top, Math.Abs((int)x)); int v = top < 30 ? 0 : (int)Math.Min(100, Math.Max(0, 100 + 20 * Math.Log10(top / 32768.0) * 1.7)); return Math.Max(v, was - 3); }
        Packet Frame(Msg m, short[] s, bool small, int n) { Packet k = new Packet(m); k.W.Write(n); k.W.Write(small); byte[] b; if (small) b = Squeeze(s); else { b = new byte[s.Length * 2]; Buffer.BlockCopy(s, 0, b, 0, b.Length); } k.W.Write(b.Length); k.W.Write(b); return k; }
        // Here it goes into a virtual cable, whose other end programs see as a microphone.
        int told; public static bool HasCable { get { return Player.Find(Cable) >= 0; } }
        public void HeardMic(Peer p, BinaryReader r)
        {
            if (!eng.Trust.Can(p, May.Control)) return; short[] s = Unpack(r); if (s == null) return; string key = "mic " + p.Id; Player x;
            lock (gate) if (!players.TryGetValue(key, out x)) { if (!HasCable) { if (unchecked(Environment.TickCount - told) > 20000 || told == 0) { told = Environment.TickCount; eng.Tell1(p, eng.Cfg.Name + " needs a virtual audio cable", "Install VB-CABLE on it, then pick CABLE Output as the microphone in Teams."); } return; } players[key] = x = new Player(p.Name, Cable);
                Later.Do(delegate
                {
                    try
                    {
                        string to = FreeSpeakers(); if (to == "") return; Log.Write(to == null ? "The only speakers are the pretend microphone" : "Sound goes to " + to + " again, not into the pretend microphone");
                        if (to != null) { eng.Tell1(p, eng.Cfg.Name + "'s sound plays on " + to, "VB-CABLE had taken over, and callers would have heard themselves."); }
                        else eng.Tell1(p, "Callers may hear themselves", eng.Cfg.Name + " has no speakers but VB-CABLE. Plug any in, or use a monitor with sound.");
                    }
                    catch (Exception e) { Log.Write("Speakers: " + e.Message); }
                });
            }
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
            Friend f = eng.Trust.Of(p.Id); if (f == null || !f.Hear) return; Player x; lock (gate) if (!players.TryGetValue(p.Id, out x)) players[p.Id] = x = new Player(p.Name, delegate { return eng.Cfg.Speakers; }); if (f.Vol < 100) for (int i = 0; i < s.Length; i++) s[i] = (short)(s[i] * f.Vol * f.Vol / 10000); x.Add(s);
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
            // Windows numbers these its own way, but tells which is which.
            [DllImport("winmm.dll")] static extern int waveOutMessage(IntPtr dev, int m, out IntPtr n, IntPtr z); [DllImport("winmm.dll")] static extern int waveOutMessage(IntPtr dev, int m, IntPtr s, IntPtr n);
            static int Named(string want)
            {
                if (string.IsNullOrEmpty(want)) return -1; Item x = Devices(false).Find(delegate(Item o) { return o.Name == want; }); if (x == null) return -1;
                for (int i = 0; i < waveOutGetNumDevs(); i++) { IntPtr n; if (waveOutMessage(new IntPtr(i), 0x812, out n, IntPtr.Zero) != 0 || (int)n < 2 || (int)n > 4096) continue; IntPtr m = Marshal.AllocHGlobal((int)n); try { if (waveOutMessage(new IntPtr(i), 0x811, m, n) == 0 && string.Equals(Marshal.PtrToStringUni(m), x.Id, StringComparison.OrdinalIgnoreCase)) return i; } finally { Marshal.FreeHGlobal(m); } }
                return -1;
            }
            readonly string device; readonly Func<string> want;
            public Player(string n) : this(n, null, null) { }
            public Player(string n, string dev) : this(n, dev, null) { }
            public Player(string n, Func<string> w) : this(n, null, w) { }
            Player(string n, string dev, Func<string> w) { name = n; device = dev; want = w; Thread t = new Thread(Play); t.IsBackground = true; t.Name = "speaker"; t.Priority = ThreadPriority.AboveNormal; t.Start(); }
            // Clocks drift and networks bunch things up. More than a fifth of a second behind, skip ahead.
            public void Add(short[] s) { if (s.Length == 0) return; lock (queue) { queue.Enqueue(s); if (queue.Count > 20) while (queue.Count > 8) queue.Dequeue(); Monitor.Pulse(queue); } }
            public void Stop() { stop = true; lock (queue) Monitor.PulseAll(queue); }
            void Play()
            {
                int size = Marshal.SizeOf(typeof(WAVEHDR)); bool told = false;
                while (!stop)
                {
                    IntPtr h; WAVEFORMATEX f = Format(); string on_ = want == null ? "" : want(); int e = waveOutOpen(out h, device != null ? Find(device) : Named(on_), ref f, IntPtr.Zero, IntPtr.Zero, 0); if (e != 0) { if (!told) Log.Write("Sound from " + name + ": no speakers here"); told = true; lock (queue) queue.Clear(); Thread.Sleep(3000); continue; }
                    told = false; const int N = 8; IntPtr[] hdr = new IntPtr[N], mem = new IntPtr[N]; bool[] busy = new bool[N]; for (int i = 0; i < N; i++) { hdr[i] = Marshal.AllocHGlobal(size); mem[i] = Marshal.AllocHGlobal(20000 * 4); }
                    try
                    {
                        bool flowing = false, held = false; int idle = 0, lead = 0;
                        while (!stop && (want == null || want() == on_))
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
