// A game controller plugged into one PC, used on another. It's read with XInput here. There it needs ViGEmBus, a free signed driver
// that can pretend to be an Xbox controller, because Windows accepts new devices from nothing less than a driver.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace DeskFlip
{
    // The driver's side: one handle, up to four controllers. They unplug themselves when the handle closes.
    class PadBus : IDisposable
    {
        [DllImport("setupapi.dll", SetLastError = true)] static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr h, int f);
        [StructLayout(LayoutKind.Sequential)] struct IFACE { public int cb; public Guid g; public int f; public IntPtr r; }
        [DllImport("setupapi.dll", SetLastError = true)] static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, int i, ref IFACE o); [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);
        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr s, ref IFACE i, IntPtr b, int n, out int need, IntPtr d);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern SafeFileHandle CreateFile(string n, uint a, int s, IntPtr sa, int c, int f, IntPtr t);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool DeviceIoControl(SafeFileHandle h, uint c, byte[] i, int ni, byte[] o, int no, out int r, IntPtr ov);
        static Guid bus = new Guid("96E42B22-F5E9-42F8-B043-ED0F932F014F"); SafeFileHandle h; readonly HashSet<int> on = new HashSet<int>();
        static string Find()
        {
            IntPtr s = SetupDiGetClassDevs(ref bus, IntPtr.Zero, IntPtr.Zero, 0x12); if (s == new IntPtr(-1)) return null;
            try { IFACE i = new IFACE(); i.cb = Marshal.SizeOf(i); if (!SetupDiEnumDeviceInterfaces(s, IntPtr.Zero, ref bus, 0, ref i)) return null; int n; SetupDiGetDeviceInterfaceDetail(s, ref i, IntPtr.Zero, 0, out n, IntPtr.Zero); if (n < 6) return null; IntPtr b = Marshal.AllocHGlobal(n); try { Marshal.WriteInt32(b, 8); return SetupDiGetDeviceInterfaceDetail(s, ref i, b, n, out n, IntPtr.Zero) ? Marshal.PtrToStringUni(new IntPtr(b.ToInt64() + 4)) : null; } finally { Marshal.FreeHGlobal(b); } }
            finally { SetupDiDestroyDeviceInfoList(s); }
        }
        public static bool Installed { get { try { return Find() != null; } catch { return false; } } }
        static uint Code(int n) { return (uint)(0x2A << 16 | 2 << 14 | (0x801 + n) << 2); }
        bool Tell(int n, byte[] b) { int r; BitConverter.GetBytes(b.Length).CopyTo(b, 0); return DeviceIoControl(h, Code(n), b, b.Length, b, b.Length, out r, IntPtr.Zero); }
        static byte[] For(int size, int serial) { byte[] b = new byte[size]; BitConverter.GetBytes(serial).CopyTo(b, 4); return b; }
        public PadBus() { string p = Find(); if (p == null) throw new IOException("no driver"); h = CreateFile(p, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero); if (h.IsInvalid) throw new IOException("the driver doesn't answer, " + Marshal.GetLastWin32Error()); if (!Tell(2, For(8, 1))) throw new IOException("this version of the driver isn't one I know"); }
        // state is the 12 bytes XInput gives: buttons, triggers, sticks.
        public bool Set(int i, byte[] state)
        {
            if (on.Add(i)) { byte[] p = For(16, i + 1); p[12] = 0x5E; p[13] = 0x04; p[14] = 0x8E; p[15] = 0x02; if (!Tell(0, p)) { on.Remove(i); return false; } }
            byte[] b = For(20, i + 1); Buffer.BlockCopy(state, 0, b, 8, 12); return Tell(0x201, b);
        }
        public void Out(int i) { if (on.Remove(i)) Tell(1, For(8, i + 1)); }
        public void Dispose() { h.Dispose(); }
    }

    class Pads
    {
        [StructLayout(LayoutKind.Sequential)] struct STATE { public uint Seq; public ushort B; public byte LT, RT; public short LX, LY, RX, RY; }
        [DllImport("xinput1_4.dll")] static extern int XInputGetState(int i, out STATE s); [DllImport("winmm.dll")] static extern int timeBeginPeriod(int ms); [DllImport("winmm.dll")] static extern int timeEndPeriod(int ms);
        readonly Engine eng; volatile Peer to; int job, told; public string To { get { Peer p = to; return p == null ? "" : p.Id; } }
        readonly object gate = new object(); PadBus bus; Peer from; int heard; Timer idle;
        public Pads(Engine e) { eng = e; }
        public static byte[] Bytes(ushort b, byte lt, byte rt, short lx, short ly, short rx, short ry) { MemoryStream m = new MemoryStream(12); BinaryWriter w = new BinaryWriter(m); w.Write(b); w.Write(lt); w.Write(rt); w.Write(lx); w.Write(ly); w.Write(rx); w.Write(ry); return m.ToArray(); }
        // A pretend controller here shows up in XInput too, so a PC that's being sent one never sends it on.
        public void Send(Peer p)
        {
            int j = Interlocked.Increment(ref job); to = p; eng.DropPill("pad"); if (p == null) return; if (from != null) { to = null; eng.Hud("Not both ways", from.Name + "'s controller is in use here.", true); return; }
            Pill x = new Pill(); x.Key = "pad"; x.Pc = p.Name; x.Title = "Controller goes to " + p.Name; x.Detail = "Programs on this PC see it too"; x.Button = "Stop"; x.Do = delegate { Send(null); }; eng.ShowPill(x);
            Thread t = new Thread(delegate()
            {
                timeBeginPeriod(1); uint[] seq = new uint[4]; bool[] there = new bool[4]; int[] sent = new int[4]; int look = Environment.TickCount - 2000; bool any = false;
                try
                {
                    while (j == job && !p.Closed)
                    {
                        int now = Environment.TickCount; bool all = unchecked(now - look) > 1500; if (all) look = now;      // asking after one that isn't there is slow
                        for (int i = 0; i < 4; i++)
                        {
                            if (!there[i] && !all) continue; STATE s; bool on = XInputGetState(i, out s) == 0; if (on == there[i] && (!on || s.Seq == seq[i] && unchecked(now - sent[i]) < 500)) continue;
                            there[i] = on; seq[i] = s.Seq; sent[i] = now; any |= on; Packet k = new Packet(Msg.Pad); k.W.Write((byte)i); k.W.Write(on); k.W.Write(Bytes(s.B, s.LT, s.RT, s.LX, s.LY, s.RX, s.RY)); eng.Net.SendBulk(p, 2, k);
                        }
                        if (all && !any) { any = true; eng.Hud("No controller found", "Plug one in or pair it. It starts by itself.", false); } Thread.Sleep(4);
                    }
                }
                catch (Exception e) { Log.Write("Controller: " + e.Message); } finally { timeEndPeriod(1); }
                if (j == job) Send(null);
            }); t.IsBackground = true; t.Name = "pad"; t.Priority = ThreadPriority.AboveNormal; t.Start();
        }
        public void Heard(Peer p, BinaryReader r)
        {
            if (!eng.Trust.Can(p, May.Control)) return; int i = r.ReadByte(); bool on = r.ReadBoolean(); byte[] s = r.ReadBytes(12); if (i > 3 || s.Length != 12) return;
            lock (gate)
            {
                heard = Environment.TickCount;
                if (bus == null)
                {
                    if (!on) return; try { bus = new PadBus(); } catch (Exception e) { if (told == 0 || unchecked(heard - told) > 20000) { told = heard; Log.Write("Controller: " + e.Message); eng.Tell1(p, eng.Cfg.Name + " needs the ViGEmBus driver", "It's free: github.com/nefarius/ViGEmBus. Install it there and try again."); } return; }
                    from = p; Journal.Write(p.Name + "'s controller was plugged in here"); idle = new Timer(delegate { lock (gate) if (bus != null && (from.Closed || unchecked(Environment.TickCount - heard) > 2500)) Close(); }, null, 1000, 1000);
                }
                if (from != p) return; if (on) bus.Set(i, s); else bus.Out(i);
            }
        }
        void Close() { if (idle != null) idle.Dispose(); idle = null; if (bus != null) bus.Dispose(); bus = null; from = null; }
        public void Stop() { Interlocked.Increment(ref job); lock (gate) Close(); }
    }
}
