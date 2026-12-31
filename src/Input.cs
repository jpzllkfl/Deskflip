// Keyboard and mouse: capture on the keyboard PC, replay on the PC you're using.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;

namespace DeskFlip
{
    static class Injector
    {
        static readonly object gate = new object();
        static readonly Dictionary<int, uint> down = new Dictionary<int, uint>();  // id -> scan | ext<<16 | vk<<17
        static readonly HashSet<uint> buttons = new HashSet<uint>();               // button-up flags | data<<16
        static int curX, curY, lastTick;
        const uint KEYUP = 2, EXT = 1;
        const uint MOVE = 1, ABSOLUTE = 0x8000, VDESK = 0x4000;

        // The left button came up before a window handed over mid-drag could be picked up here.
        public static volatile bool LeftLost;
        public static volatile bool LockOnly;      // before anyone has signed in: the sign-in screen or nothing
        public static volatile int PressCount;     // goes up with every press of the left button, real or forwarded
        public static bool LeftDown { get { lock (gate) return buttons.Contains(4u); } }
        public static void Escape() { lock (gate) { RawKey(0x1B, 1, false, false); RawKey(0x1B, 1, false, true); } }
        public static void RawLeft(bool down) { Native.INPUT i = new Native.INPUT(); i.u.mi.dwFlags = down ? 2u : 4u; i.u.mi.dwExtraInfo = Native.Magic; Send(i); }
        public static bool AnyButton { get { lock (gate) return buttons.Count > 0; } }

        static void Send(Native.INPUT i)
        {
            if (Secure.On && Secure.Send(i)) return;
            if (LockOnly) return;
            Native.SendInput(1, new Native.INPUT[] { i }, Marshal.SizeOf(typeof(Native.INPUT)));
        }

        static void RawKey(ushort vk, ushort scan, bool ext, bool up)
        {
            Native.INPUT i = new Native.INPUT();
            i.type = 1;
            // By virtual key, so the number pad follows the keyboard PC's Num Lock, with the scan code for apps that read it.
            i.u.ki.wVk = vk; i.u.ki.wScan = scan;
            i.u.ki.dwFlags = (ext ? EXT : 0) | (up ? KEYUP : 0);
            i.u.ki.dwExtraInfo = Native.Magic;
            Send(i);
        }

        public static void Key(ushort vk, ushort scan, bool ext, bool up)
        {
            if (vk == 0 || vk > 254) return;
            // By physical key where possible: Num Lock can change a number pad key's meaning while it's held.
            int id = scan != 0 && vk != 0x13 ? scan | (ext ? 0x10000 : 0) : 0x20000 | vk;
            lock (gate)
            {
                if (up)
                {
                    uint was;
                    if (!down.TryGetValue(id, out was)) return;     // never went down here, e.g. held during a switch
                    down.Remove(id); vk = (ushort)(was >> 17);
                }
                else down[id] = (uint)scan | (ext ? 0x10000u : 0) | ((uint)vk << 17);
                RawKey(vk, scan, ext, up);
            }
        }

        // Text with no key of its own: emoji, dictation, password managers.
        public static void Char(ushort c)
        {
            Native.INPUT i = new Native.INPUT(); i.type = 1; i.u.ki.wScan = c; i.u.ki.dwExtraInfo = Native.Magic;
            lock (gate) { i.u.ki.dwFlags = 4; Send(i); i.u.ki.dwFlags = 4 | KEYUP; Send(i); }
        }

        // For the thread of the active window, which always knows.
        public static byte MyLocks() { return (byte)((Native.GetKeyState(0x14) & 1) | (Native.GetKeyState(0x90) & 1) << 1); }
        // Caps Lock (1) and Num Lock (2). Windows keeps a copy for each thread, and only the active window's is sure to be right.
        // Looking makes that window forget which keys are held, so only do it before any are.
        public static byte Locks()
        {
            byte l = 0;
            Thread t = new Thread(delegate()
            {
                uint pid, me = Native.GetCurrentThreadId(), f = Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out pid); bool on = f != 0 && Native.AttachThreadInput(me, f, true);
                if ((Native.GetKeyState(0x14) & 1) != 0) l |= 1; if ((Native.GetKeyState(0x90) & 1) != 0) l |= 2;
                if (on) Native.AttachThreadInput(me, f, false);
            });
            t.Start(); t.Join(); return l;
        }
        public static bool IsLock(uint vk) { return vk == 0x14 || vk == 0x90; }
        public static void MatchLocks(byte want)
        {
            if (Secure.On) return;      // can't be read there; the password box shows a warning of its own
            int d = Locks() ^ want;
            lock (gate) { if ((d & 1) != 0) { RawKey(0x14, 0x3A, false, false); RawKey(0x14, 0x3A, false, true); } if ((d & 2) != 0) { RawKey(0x90, 0x45, true, false); RawKey(0x90, 0x45, true, true); } }
        }

        // Letting go of Alt or Win on its own opens a menu, unless something else was pressed in between.
        static void Quiet(ICollection<uint> keys)
        {
            foreach (uint k in keys) { Mods m = Hotkeys.ModOf(k >> 17); if (m == Mods.Alt || m == Mods.Win) { RawKey(0xE8, 0, false, false); RawKey(0xE8, 0, false, true); return; } }
        }
        // Counts as input from this program, which is what Windows wants to see before letting it change the window in front.
        public static void Tickle() { Send(new Native.INPUT()); }

        public static void Button(uint flags, uint data)
        {
            Native.INPUT i = new Native.INPUT();
            i.u.mi.dwFlags = flags; i.u.mi.mouseData = data; i.u.mi.dwExtraInfo = Native.Magic;
            // Button flags come in down/up pairs: 2/4, 8/16, 32/64, 128/256.
            bool isDown = flags == 2 || flags == 8 || flags == 32 || flags == 128;
            lock (gate)
            {
                if (flags == 2) PressCount++;
                if (isDown) buttons.Add((flags << 1) | (data << 16));
                else if (!buttons.Remove(flags | (data << 16))) { if (flags == 4) LeftLost = true; return; }
                Send(i);
            }
        }

        public static void Wheel(int delta, bool horizontal)
        {
            Native.INPUT i = new Native.INPUT();
            i.u.mi.dwFlags = horizontal ? 0x1000u : 0x800u; i.u.mi.mouseData = unchecked((uint)delta); i.u.mi.dwExtraInfo = Native.Magic;
            Send(i);
        }

        // Where the pointer would land. Tracks its own position while moving, since Windows can lag behind.
        public static Point Target(int dx, int dy)
        {
            lock (gate)
            {
                // Windows won't say where the pointer is on a lock screen.
                if (unchecked(Environment.TickCount - lastTick) > 100 && !Secure.On)
                {
                    Native.POINT p; if (Native.GetCursorPos(out p)) { curX = p.X; curY = p.Y; }
                }
                return new Point(curX + dx, curY + dy);
            }
        }

        public static void MoveTo(int x, int y)
        {
            lock (gate)
            {
                int vx = Native.GetSystemMetrics(76), vy = Native.GetSystemMetrics(77);
                int vw = Math.Max(2, Native.GetSystemMetrics(78)), vh = Math.Max(2, Native.GetSystemMetrics(79));
                x = Math.Max(vx, Math.Min(vx + vw - 1, x)); y = Math.Max(vy, Math.Min(vy + vh - 1, y));
                Native.INPUT i = new Native.INPUT();
                i.u.mi.dwFlags = MOVE | ABSOLUTE | VDESK; i.u.mi.dwExtraInfo = Native.Magic;
                i.u.mi.dx = (int)(((long)(x - vx) * 65536 + 32768) / vw);
                i.u.mi.dy = (int)(((long)(y - vy) * 65536 + 32768) / vh);
                Send(i);
                curX = x; curY = y; lastTick = Environment.TickCount;
            }
        }

        public static void Nudge()
        {
            Native.INPUT i = new Native.INPUT();
            i.u.mi.dwFlags = MOVE; i.u.mi.dx = 1; i.u.mi.dwExtraInfo = Native.Magic; Send(i);
            i.u.mi.dx = -1; Send(i);
        }

        public static void ReleaseAll()
        {
            lock (gate)
            {
                Quiet(down.Values);
                foreach (uint k in down.Values) RawKey((ushort)(k >> 17), (ushort)(k & 0xFFFF), (k & 0x10000) != 0, true);
                down.Clear();
                foreach (uint b in buttons)
                {
                    Native.INPUT i = new Native.INPUT();
                    i.u.mi.dwFlags = b & 0xFFFF; i.u.mi.mouseData = b >> 16; i.u.mi.dwExtraInfo = Native.Magic;
                    Send(i);
                }
                buttons.Clear();
            }
        }

        // The physical button is still down, but this PC's part in the drag is over.
        public static void ForceLeftUp()
        {
            Native.INPUT i = new Native.INPUT(); i.u.mi.dwFlags = 4; i.u.mi.dwExtraInfo = Native.Magic; Send(i);
        }

        // Lets go of keys Windows here still thinks are held, after control moved to another PC.
        public static void ReleaseLocal(List<uint> keys)
        {
            Quiet(keys);
            foreach (uint k in keys) RawKey((ushort)(k >> 17), (ushort)(k & 0xFFFF), (k & 0x10000) != 0, true);
        }
    }

    [Flags]
    enum Mods { None = 0, Alt = 1, Ctrl = 2, Shift = 4, Win = 8 }

    static class Hotkeys
    {
        public static Mods Parse(string s)
        {
            Mods m = Mods.None;
            foreach (string p in (s ?? "").ToLowerInvariant().Split('+'))
            {
                string t = p.Trim();
                if (t == "ctrl") m |= Mods.Ctrl; else if (t == "alt") m |= Mods.Alt;
                else if (t == "shift") m |= Mods.Shift; else if (t == "win") m |= Mods.Win;
            }
            // A bare digit or Shift+digit would eat normal typing.
            return (m & (Mods.Ctrl | Mods.Alt | Mods.Win)) == 0 ? Mods.Ctrl | Mods.Alt : m;
        }
        // Codes for Engine.Do, or -1. 1-9 are scenes, 0 (Home) brings everything back.
        public static readonly uint[] Extra = { 0x30, 0x21, 0x22, 0x0D, 0x23, 0x56, 0x46, 0x53, 0x4F, 0x20, 0x4E, 0xC0, 0x4D };      // 0, Page Up, Page Down, Enter, End, V, F, S, O, Space, N, the key above Tab, M
        public static int Slot(uint vk)
        {
            if (vk >= 0x31 && vk <= 0x39) return (int)vk - 0x30;
            if (vk >= 0x61 && vk <= 0x69) return (int)vk - 0x60;
            int e = Array.IndexOf(Extra, vk);
            return vk == 0x24 ? 0 : e >= 0 ? Engine.Picker + e : -1;
        }
        public static Mods ModOf(uint vk)
        {
            switch (vk)
            {
                case 0xA0: case 0xA1: case 0x10: return Mods.Shift;
                case 0xA2: case 0xA3: case 0x11: return Mods.Ctrl;
                case 0xA4: case 0xA5: case 0x12: return Mods.Alt;
                case 0x5B: case 0x5C: return Mods.Win;
            }
            return Mods.None;
        }
    }

    // Runs only on the keyboard PC. Callbacks must return fast, so they only queue work.
    class Hook
    {
        readonly Engine eng;
        readonly Mods want;
        readonly Dictionary<uint, uint> localDown = new Dictionary<uint, uint>();  // keys this PC saw go down
        readonly HashSet<uint> held = new HashSet<uint>();       // physically held modifiers
        readonly HashSet<uint> swallow = new HashSet<uint>();
        readonly HashSet<uint> localButtons = new HashSet<uint>();
        Native.HookProc kp, mp;
        IntPtr kh, mh;
        Peer lockedTo;
        public volatile int LastTick = Environment.TickCount;      // of the last real key or movement
        public volatile bool LeftHeld;    // the real button, whatever Windows here has been told

        public Hook(Engine e, Mods m) { eng = e; want = m; }

        public void Start()
        {
            Thread t = new Thread(Loop);
            t.IsBackground = true; t.Priority = ThreadPriority.Highest; t.Name = "hook";
            t.Start();
        }

        int keyCall, mouseCall, keySet, mouseSet; bool anyButton;      // this thread's only

        void Install(bool keys)
        {
            IntPtr mod = Native.GetModuleHandle(null), h;
            if (keys) { if (kh != IntPtr.Zero) Native.UnhookWindowsHookEx(kh); h = kh = Native.SetWindowsHookEx(13, kp, mod, 0); keySet = Environment.TickCount; }
            else { if (mh != IntPtr.Zero) Native.UnhookWindowsHookEx(mh); h = mh = Native.SetWindowsHookEx(14, mp, mod, 0); mouseSet = Environment.TickCount; }
            if (h == IntPtr.Zero) Log.Write("Couldn't install input hooks, error " + Marshal.GetLastWin32Error());
        }

        // Anything that comes in while a hook is being replaced is missed, and a missed release is a button or key that stays down. So
        // not while it's in use, which also shows that it works, and only after much longer while something is held.
        static bool Due(int set, int call, bool down)
        {
            int now = Environment.TickCount; return unchecked(now - call) > 2000 && unchecked(now - set) > (down ? 120000 : 30000);
        }

        void Loop()
        {
            kp = KeyProc; mp = MouseProc;
            Install(true); Install(false);
            // Windows drops a hook that was ever too slow and doesn't say so. Refresh it now and then.
            Native.SetTimer(IntPtr.Zero, UIntPtr.Zero, 5000, IntPtr.Zero);
            Native.MSG m;
            while (Native.GetMessage(out m, IntPtr.Zero, 0, 0) > 0)
            {
                if (m.message == 0x113) { bool down = anyButton || held.Count > 0; if (Due(keySet, keyCall, down)) Install(true); if (Due(mouseSet, mouseCall, down)) Install(false); }
                else { Native.TranslateMessage(ref m); Native.DispatchMessage(ref m); }
            }
        }

        public List<uint> TakeLocalDown()
        {
            lock (localDown)
            {
                // Alt before Ctrl, so letting go of Alt doesn't open a window menu.
                List<uint> l = new List<uint>(localDown.Values);
                l.Sort(delegate(uint a, uint b) { return Rank(a).CompareTo(Rank(b)); });
                localDown.Clear();
                return l;
            }
        }
        static int Rank(uint k) { return Hotkeys.ModOf(k >> 17) == Mods.Alt ? 0 : 1; }

        IntPtr KeyProc(int code, IntPtr w, IntPtr l)
        {
            keyCall = Environment.TickCount;
            if (code >= 0)
            {
                try
                {
                    Native.KBDLLHOOKSTRUCT k = (Native.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(l, typeof(Native.KBDLLHOOKSTRUCT));
                    if ((k.flags & 0x10) == 0 && OnKey(k)) return new IntPtr(1);
                }
                catch (Exception e) { Log.Write("Key hook: " + e.Message); }
            }
            return Native.CallNextHookEx(kh, code, w, l);
        }

        bool OnKey(Native.KBDLLHOOKSTRUCT k)
        {
            LastTick = Environment.TickCount;
            bool up = (k.flags & 0x80) != 0, ext = (k.flags & 1) != 0;
            uint vk = k.vkCode;
            if (Hotkeys.ModOf(vk) != Mods.None) { if (up) held.Remove(vk); else held.Add(vk); }

            if (up && swallow.Remove(vk)) { if (Hotkeys.Slot(vk) == Engine.Peek_) eng.PeekEnd(); return true; }
            if (!up)
            {
                if (swallow.Contains(vk)) return true;      // auto-repeat of a hotkey
                int slot = Hotkeys.Slot(vk);
                if (slot >= 0)
                {
                    Mods now = Mods.None;
                    foreach (uint h in held) now |= Hotkeys.ModOf(h);
                    if (now == want && (slot == 0 || slot >= Engine.Picker || eng.HasScene(slot)))
                    {
                        swallow.Add(vk);
                        eng.Do(slot);
                        return true;
                    }
                }
            }

            Peer t = eng.RemoteTarget;
            if (t == null)
            {
                lockedTo = null;
                lock (localDown)
                {
                    if (up) localDown.Remove(vk);
                    else localDown[vk] = (k.scanCode & 0xFFFF) | (ext ? 0x10000u : 0) | (vk << 17);
                }
                return false;
            }
            Packet p = new Packet(Msg.Key);
            p.W.Write((ushort)vk); p.W.Write((ushort)k.scanCode); p.W.Write(ext); p.W.Write(up);
            // The first key on another PC brings Caps Lock and Num Lock into step.
            if (t != lockedTo && !up && !Injector.IsLock(vk)) { lockedTo = t; p.W.Write(Injector.Locks()); }
            t.Send(p);
            // A key pressed here before the switch still has to be let go here.
            if (up) lock (localDown) if (localDown.Remove(vk)) return false;
            return true;
        }

        IntPtr MouseProc(int code, IntPtr w, IntPtr l)
        {
            mouseCall = Environment.TickCount;
            if (code >= 0)
            {
                try
                {
                    Native.MSLLHOOKSTRUCT m = (Native.MSLLHOOKSTRUCT)Marshal.PtrToStructure(l, typeof(Native.MSLLHOOKSTRUCT));
                    if ((m.flags & 1) == 0 && OnMouse((int)w, m)) return new IntPtr(1);
                }
                catch (Exception e) { Log.Write("Mouse hook: " + e.Message); }
            }
            return Native.CallNextHookEx(mh, code, w, l);
        }

        bool OnMouse(int msg, Native.MSLLHOOKSTRUCT m)
        {
            LastTick = Environment.TickCount;
            Peer t = eng.RemoteTarget;
            uint hi = m.mouseData >> 16;
            uint flag = 0, data = 0;
            switch (msg)
            {
                case 0x201: flag = 2; break;
                case 0x202: flag = 4; break;
                case 0x204: flag = 8; break;
                case 0x205: flag = 16; break;
                case 0x207: flag = 32; break;
                case 0x208: flag = 64; break;
                case 0x20B: flag = 128; data = hi; break;
                case 0x20C: flag = 256; data = hi; break;
            }
            if (msg == 0x200)
            {
                if (t == null)
                {
                    if (localButtons.Count == 0) return eng.CrossFromHere(m.pt.X, m.pt.Y);
                    if (!eng.DragFromHere(m.pt.X, m.pt.Y)) return false;
                    return true;
                }
                Native.POINT c; Native.GetCursorPos(out c);
                int dx = m.pt.X - c.X, dy = m.pt.Y - c.Y;
                if (dx != 0 || dy != 0) t.SendMove(dx, dy);
                return true;
            }
            if (flag != 0) anyButton = flag == 2 || flag == 8 || flag == 32 || flag == 128;
            if (flag == 2) { LeftHeld = true; Injector.PressCount++; } else if (flag == 4) LeftHeld = false;
            if (flag != 0)
            {
                bool isDown = flag == 2 || flag == 8 || flag == 32 || flag == 128;
                uint id = (isDown ? flag << 1 : flag) | (data << 16);
                if (t == null)
                {
                    if (flag == 2 && eng.Links != null && eng.Links.HookDown(m.pt.X, m.pt.Y)) return true; if (flag == 4 && eng.Links != null && eng.Links.HookUp()) return true;
                    if (isDown) localButtons.Add(id); else localButtons.Remove(id);
                    return false;
                }
                if (!isDown && localButtons.Remove(id) && flag != 4) return false;   // pressed here, so let go here; the left button was let go when we left
                Packet p = new Packet(Msg.Button); p.W.Write(flag); p.W.Write(data); t.Send(p);
                return true;
            }
            if (t != null && (msg == 0x20A || msg == 0x20E))
            {
                Packet p = new Packet(Msg.Wheel); p.W.Write((int)(short)hi); p.W.Write(msg == 0x20E); t.Send(p);
                return true;
            }
            return t != null;
        }
    }
}
