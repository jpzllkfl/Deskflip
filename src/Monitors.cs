// Finds monitors and changes their input over DDC/CI (VCP code 0x60).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
#if !LINUX
using Microsoft.Win32;
#endif

namespace DeskFlip
{
    class Mon
    {
        public IntPtr Handle;
        public Rectangle Bounds;
        public string Serial = "";
        public string Model = "";
    }

    interface IMonitorControl
    {
        List<Mon> List();                 // sorted left to right
        int GetInput(Mon m);              // -1 when the monitor doesn't answer
        bool SetInput(Mon m, int code);
        string Capabilities(Mon m);
        bool Get(Mon m, byte what, out int now, out int max);      // brightness is 0x10, contrast 0x12
        bool Set(Mon m, byte what, int to);
    }

#if !LINUX
    class DdcMonitors : IMonitorControl
    {
        const byte InputSelect = 0x60;
        // One conversation at a time with each monitor, but different monitors at once.
        static readonly Dictionary<IntPtr, object> lines = new Dictionary<IntPtr, object>();
        static object Line(IntPtr h) { lock (lines) { object o; if (!lines.TryGetValue(h, out o)) { if (lines.Count > 64) lines.Clear(); lines[h] = o = new object(); } return o; } }

        public List<Mon> List()
        {
            List<Mon> found = new List<Mon>();
            Native.MonitorEnumProc cb = delegate(IntPtr h, IntPtr dc, ref Native.RECT r, IntPtr d)
            {
                Native.MONITORINFOEX mi = new Native.MONITORINFOEX();
                mi.cbSize = Marshal.SizeOf(typeof(Native.MONITORINFOEX));
                if (Native.GetMonitorInfo(h, ref mi))
                {
                    Mon m = new Mon();
                    m.Handle = h;
                    m.Bounds = Rectangle.FromLTRB(mi.rcMonitor.Left, mi.rcMonitor.Top, mi.rcMonitor.Right, mi.rcMonitor.Bottom);
                    try { ReadEdid(mi.szDevice, m); } catch { }
                    found.Add(m);
                }
                return true;
            };
            Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, cb, IntPtr.Zero);
            GC.KeepAlive(cb);
            found.Sort(delegate(Mon a, Mon b)
            {
                int c = a.Bounds.Left.CompareTo(b.Bounds.Left);
                return c != 0 ? c : a.Bounds.Top.CompareTo(b.Bounds.Top);
            });
            return found;
        }

        // Just where they are, without asking about each one, which can hold up the whole desktop for a moment.
        public static List<Rectangle> Places()
        {
            List<Rectangle> l = new List<Rectangle>(); Native.MonitorEnumProc cb = delegate(IntPtr h, IntPtr dc, ref Native.RECT r, IntPtr d) { l.Add(Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom)); return true; };
            Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, cb, IntPtr.Zero); GC.KeepAlive(cb); return l;
        }

        static void ReadEdid(string device, Mon m)
        {
            for (uint i = 0; i < 8; i++)
            {
                Native.DISPLAY_DEVICE dd = new Native.DISPLAY_DEVICE();
                dd.cb = Marshal.SizeOf(typeof(Native.DISPLAY_DEVICE));
                if (!Native.EnumDisplayDevices(device, i, ref dd, 1)) return;
                if ((dd.StateFlags & 1) == 0) continue;
                // \\?\DISPLAY#DELxxxx#instance#{guid}
                string[] p = dd.DeviceID.Split('#');
                if (p.Length < 3) continue;
                string path = "SYSTEM\\CurrentControlSet\\Enum\\DISPLAY\\" + p[1] + "\\" + p[2] + "\\Device Parameters";
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(path))
                {
                    byte[] edid = k == null ? null : k.GetValue("EDID") as byte[];
                    if (edid != null) { Edid.ParseEdid(edid, m); return; }
                }
            }
        }

        delegate bool PhysicalFn(IntPtr h);
        static bool WithPhysical(Mon m, PhysicalFn fn, bool switching = false)
        {
            lock (Line(m.Handle))
            {
                uint n;
                if (!Native.GetNumberOfPhysicalMonitorsFromHMONITOR(m.Handle, out n) || n == 0) return false;
                Native.PHYSICAL_MONITOR[] arr = new Native.PHYSICAL_MONITOR[n];
                if (!Native.GetPhysicalMonitorsFromHMONITOR(m.Handle, n, arr)) return false;
                bool ok = false;
                foreach (Native.PHYSICAL_MONITOR p in arr)
                {
                    for (int t = 0; t < 3 && !ok; t++)
                    {
                        if (t > 0) { if (!switching && Engine.Urgent > 0) break; Thread.Sleep(50); }
                        ok = fn(p.hPhysicalMonitor);
                    }
                    Native.DestroyPhysicalMonitor(p.hPhysicalMonitor);
                }
                return ok;
            }
        }

        public int GetInput(Mon m)
        {
            int val = -1;
            WithPhysical(m, delegate(IntPtr h)
            {
                uint t, c, x;
                if (!Native.GetVCPFeatureAndVCPFeatureReply(h, InputSelect, out t, out c, out x)) return false;
                val = (int)(c & 0xFF);   // some monitors put junk in the high byte
                return true;
            });
            return val;
        }

        public bool SetInput(Mon m, int code)
        {
            return WithPhysical(m, delegate(IntPtr h) { return Native.SetVCPFeature(h, InputSelect, (uint)code); }, true);
        }

        public bool Get(Mon m, byte what, out int now, out int max)
        {
            uint a = 0, b = 0; bool ok = WithPhysical(m, delegate(IntPtr h) { uint t; return Native.GetVCPFeatureAndVCPFeatureReply(h, what, out t, out a, out b); }); now = (int)(a & 0xFFFF); max = (int)(b & 0xFFFF); return ok;
        }
        public bool Set(Mon m, byte what, int to) { return WithPhysical(m, delegate(IntPtr h) { return Native.SetVCPFeature(h, what, (uint)to); }); }

        public string Capabilities(Mon m)
        {
            string s = "";
            WithPhysical(m, delegate(IntPtr h)
            {
                uint len;
                if (!Native.GetCapabilitiesStringLength(h, out len) || len == 0 || len > 65536) return false;
                byte[] b = new byte[len];
                if (!Native.CapabilitiesRequestAndCapabilitiesReply(h, b, len)) return false;
                s = Encoding.ASCII.GetString(b).TrimEnd('\0');
                return true;
            });
            return s;
        }
    }

#endif

    // Who made a monitor and which one it is, from the block of data every monitor carries.
    static class Edid
    {
        public static void ParseEdid(byte[] e, Mon m)
        {
            if (e.Length < 128) return;
            for (int o = 54; o <= 108; o += 18)
            {
                if (e[o] != 0 || e[o + 1] != 0 || e[o + 2] != 0) continue;
                StringBuilder sb = new StringBuilder();
                for (int j = o + 5; j < o + 18 && e[j] != 0x0A && e[j] != 0; j++)
                    if (e[j] >= 32 && e[j] < 127) sb.Append((char)e[j]);
                if (e[o + 3] == 0xFF) m.Serial = Clean(sb.ToString());
                if (e[o + 3] == 0xFC) m.Model = sb.ToString().Trim();
            }
            if (m.Serial == "")
            {
                uint n = BitConverter.ToUInt32(e, 12);
                if (n != 0 && n != 0x01010101) m.Serial = "N" + n.ToString("X8");
            }
        }

        static string Clean(string s)
        {
            StringBuilder sb = new StringBuilder();
            foreach (char c in s) if (char.IsLetterOrDigit(c)) sb.Append(c);
            return sb.ToString();
        }
    }

    static class Inputs
    {
        public static string Name(int c)
        {
            switch (c)
            {
                case 1: return "VGA 1"; case 3: return "DVI 1"; case 4: return "DVI 2";
                case 15: return "DisplayPort 1"; case 16: return "DisplayPort 2";
                case 17: return "HDMI 1"; case 18: return "HDMI 2";
                case 25: case 27: return "USB-C";
            }
            return "input " + c;
        }

        // Pulls the input list, "60(0F 11 12)", out of a capabilities string.
        public static List<int> FromCapabilities(string caps)
        {
            List<int> r = new List<int>();
            int v = caps.IndexOf("vcp", StringComparison.OrdinalIgnoreCase);
            if (v < 0) return r;
            int i = v;
            while ((i = caps.IndexOf("60", i, StringComparison.Ordinal)) >= 0)
            {
                int j = i + 2;
                while (j < caps.Length && caps[j] == ' ') j++;
                char before = i > 0 ? caps[i - 1] : ' ';
                if (j < caps.Length && caps[j] == '(' && !Uri.IsHexDigit(before))
                {
                    int e = caps.IndexOf(')', j);
                    if (e < 0) return r;
                    foreach (string t in caps.Substring(j + 1, e - j - 1).Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        int n;
                        if (int.TryParse(t, System.Globalization.NumberStyles.HexNumber, null, out n)) r.Add(n);
                    }
                    return r;
                }
                i += 2;
            }
            return r;
        }
    }
}
