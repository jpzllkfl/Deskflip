// A small web page for your phone, served by this PC on your own network. Off until you turn it on.
// It can switch screens, change brightness, lock, sleep and wake PCs, mute microphones, and send photos, files and links. More only if you turn it on.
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
    partial class Phone
    {
        public const int Port = 47880; readonly Engine eng; readonly Config cfg; TcpListener listener; volatile bool on; int wrong; DateTime shut; int busy;
        public string Code = NewCode(); public Action Changed;
        public Phone(Engine e) { eng = e; cfg = e.Cfg; }
        static string NewCode() { byte[] b = new byte[4]; using (RandomNumberGenerator g = RandomNumberGenerator.Create()) g.GetBytes(b); return (BitConverter.ToUInt32(b, 0) % 1000000).ToString("000000"); }
        static string Hash(string s) { using (SHA256 h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes("phone " + s))).Replace("-", "").ToLowerInvariant(); }
        public bool On { get { return on; } }
        public void Set(bool want)
        {
            if (want == on) return; if (!want) { on = false; try { listener.Stop(); } catch { } return; }
            try { listener = new TcpListener(IPAddress.Any, Port); listener.Start(); on = true; Thread t = new Thread(Loop); t.IsBackground = true; t.Name = "phone"; t.Start();
#if SIM
                File.WriteAllText(Path.Combine(Config.Dir, "phonecode.txt"), Code); File.WriteAllText(Path.Combine(Config.Dir, "paircode.txt"), cfg.PairingCode);
#endif
            } catch (Exception e) { Log.Write("Phone page: " + e.Message); }
        }
        public string Address()
        {
            try { foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces()) { if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue; IPInterfaceProperties p = n.GetIPProperties(); if (p.GatewayAddresses.Count == 0) continue; foreach (UnicastIPAddressInformation a in p.UnicastAddresses) if (a.Address.AddressFamily == AddressFamily.InterNetwork) return "http://" + a.Address + ":" + Port; } } catch { }
            return "http://" + Environment.MachineName.ToLowerInvariant() + ":" + Port;
        }
        void Loop()
        {
            TcpListener l = listener;
            while (on) { TcpClient c; try { c = l.AcceptTcpClient(); } catch { if (!on) return; Thread.Sleep(500); continue; } if (Interlocked.Increment(ref busy) > 16) { Interlocked.Decrement(ref busy); c.Close(); continue; } Later.Do(delegate { try { using (c) Serve(c); } catch { } finally { Interlocked.Decrement(ref busy); } }); }
        }

        // Home, or your own tailnet. Never the open internet, even if a router lets it through.
        public static bool Near(IPAddress a)
        {
            if (IPAddress.IsLoopback(a)) return true; byte[] b = a.GetAddressBytes(); return b.Length == 4 && (b[0] == 10 || b[0] == 192 && b[1] == 168 || b[0] == 172 && b[1] >= 16 && b[1] < 32 || b[0] == 169 && b[1] == 254 || b[0] == 100 && b[1] >= 64 && b[1] < 128);
        }
        // A web page elsewhere can aim a name of its own at this PC. Asking for a bare address stops that.
        public static bool HostOk(string h) { int c = h.LastIndexOf(':'); string n = c > 0 ? h.Substring(0, c) : h; IPAddress a; return IPAddress.TryParse(n, out a) || string.Equals(n, "localhost", StringComparison.OrdinalIgnoreCase) || string.Equals(n, Environment.MachineName, StringComparison.OrdinalIgnoreCase); }

        class Req { public string Method = "", Path = "", Host = "", Origin = "", Token = "", Body = "", Type = ""; public long Length; public bool Chunked, Waits; }
        static Req Read(Stream s)
        {
            MemoryStream m = new MemoryStream(); int c, tail = 0; while (tail < 4) { c = s.ReadByte(); if (c < 0 || m.Length > 8192) return null; m.WriteByte((byte)c); tail = c == (tail % 2 == 0 ? '\r' : '\n') ? tail + 1 : c == '\r' ? 1 : 0; }
            string[] l = Encoding.ASCII.GetString(m.ToArray()).Split(new string[] { "\r\n" }, StringSplitOptions.None); string[] f = l[0].Split(' '); if (f.Length != 3) return null; Req r = new Req(); r.Method = f[0]; r.Path = f[1]; int n = 0;
            for (int i = 1; i < l.Length; i++) { int e = l[i].IndexOf(':'); if (e < 1) continue; string k = l[i].Substring(0, e).ToLowerInvariant(), v = l[i].Substring(e + 1).Trim(); if (k == "host") r.Host = v; else if (k == "origin") r.Origin = v; else if (k == "content-length") { if (!long.TryParse(v, out r.Length) || r.Length < 0) return null; } else if (k == "content-type") r.Type = v.Split(';')[0].Trim().ToLowerInvariant(); else if (k == "transfer-encoding") r.Chunked = v.ToLowerInvariant().Contains("chunked"); else if (k == "expect") r.Waits = true; else if (k == "authorization" && v.StartsWith("Bearer ")) r.Token = v.Substring(7).Trim(); else if (k == "cookie" && r.Token == "") foreach (string p in v.Split(';')) if (p.Trim().StartsWith("df=")) r.Token = p.Trim().Substring(3); }
            if (IsGift(r.Path)) return r;      // read as it comes, once we know who it's from
            if (r.Length > 65536 || r.Chunked) return null; n = (int)r.Length; byte[] b = new byte[n]; int o = 0; while (o < n) { int g = s.Read(b, o, n - o); if (g <= 0) return null; o += g; } r.Body = Encoding.UTF8.GetString(b); return r;
        }
        static void Reply(Stream s, int code, string type, string body, string extra) { Send(s, code, type + "; charset=utf-8", Encoding.UTF8.GetBytes(body), extra); }
        static void Send(Stream s, int code, string type, byte[] b, string extra)
        {
            string h = "HTTP/1.1 " + code + (code == 200 ? " OK" : " No") + "\r\nContent-Type: " + type + "\r\nContent-Length: " + b.Length + "\r\nConnection: close\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nX-Frame-Options: DENY\r\nReferrer-Policy: no-referrer\r\nContent-Security-Policy: default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; connect-src 'self'; img-src 'self' blob:; manifest-src 'self'; form-action 'none'; base-uri 'none'; frame-ancestors 'none'\r\n" + extra + "\r\n"; byte[] x = Encoding.ASCII.GetBytes(h); s.Write(x, 0, x.Length); s.Write(b, 0, b.Length); s.Flush();
        }
        void Serve(TcpClient c)
        {
            IPAddress who = ((IPEndPoint)c.Client.RemoteEndPoint).Address; if (!Near(who)) return; c.ReceiveTimeout = c.SendTimeout = 5000; Stream s = c.GetStream(); Req r = Read(s); if (r == null) return;
            if (!HostOk(r.Host) || r.Origin != "" && r.Origin != "http://" + r.Host) { Reply(s, 403, "text/plain", "Open this by its address.", ""); return; }
            if (r.Method == "GET" && r.Path == "/") { Reply(s, 200, "text/html", Page, ""); return; }
            if (r.Method == "GET" && r.Path == "/icon.png") { Send(s, 200, "image/png", Icon(), ""); return; }
            if (r.Method == "GET" && r.Path == "/app.json") { Reply(s, 200, "application/manifest+json", "{\"name\":\"DeskFlip\",\"short_name\":\"DeskFlip\",\"start_url\":\"/\",\"display\":\"standalone\",\"background_color\":\"#0b0c0e\",\"theme_color\":\"#0b0c0e\",\"icons\":[{\"src\":\"/icon.png\",\"sizes\":\"180x180\",\"type\":\"image/png\"}]}", ""); return; }
            if (r.Method != "POST") { Reply(s, 404, "text/plain", "", ""); return; }
            if (r.Path == "/pair")
            {
                lock (this)
                {
                    if (DateTime.UtcNow < shut) { Reply(s, 429, "text/plain", "Too many tries. Wait a minute, then use the new code.", ""); return; }
                    if (!SecureChannel.SameBytes(Encoding.UTF8.GetBytes(r.Body.Trim()), Encoding.UTF8.GetBytes(Code))) { if (++wrong >= 5) { wrong = 0; shut = DateTime.UtcNow.AddMinutes(1); Code = NewCode(); if (Changed != null) Changed(); } Reply(s, 403, "text/plain", "That isn't the code.", ""); return; }
                    byte[] b = new byte[24]; using (RandomNumberGenerator g = RandomNumberGenerator.Create()) g.GetBytes(b); string t = BitConverter.ToString(b).Replace("-", "").ToLowerInvariant(); wrong = 0; Code = NewCode(); lock (cfg.Phones) cfg.Phones[Hash(t)] = DateTime.Now.ToString("d MMM yyyy HH:mm"); cfg.Save(); Journal.Write("A phone was connected from " + who); eng.Hud("Phone connected", "It can switch screens, lock, sleep and wake your PCs, and send things to them.", false); if (Changed != null) Changed();
                    Reply(s, 200, "text/plain", "ok " + t, "Set-Cookie: df=" + t + "; Path=/; HttpOnly; SameSite=Strict; Max-Age=31536000\r\n"); return;
                }
            }
            bool known; lock (cfg.Phones) known = r.Token.Length == 48 && cfg.Phones.ContainsKey(Hash(r.Token)); bool only = false; if (known) lock (cfg.Phones) only = cfg.Phones[Hash(r.Token)].StartsWith(ShareOnly); if (!known || only && !IsGift(r.Path)) { Reply(s, 401, "text/plain", "", ""); return; }
            bool safe = IPAddress.IsLoopback(who) || Tail.IsOwn(who.ToString());
            if (IsGift(r.Path)) { Gift(c, s, r, safe); return; }
            if (r.Path == "/sharekey") { Reply(s, 200, "text/plain", !cfg.PhoneGives ? "" : NewShareKey(), ""); return; }
            if (r.Path == "/do")
            {
                string a = Engine.PhoneMay(r.Body) ? eng.Run(r.Body) : "Not from a phone."; if (r.Body.Trim() == "status" && a.EndsWith("}")) a = a.Substring(0, a.Length - 1) + ",\"screensHere\":" + System.Windows.Forms.Screen.AllScreens.Length + ",\"gives\":" + (cfg.PhoneGives && cfg.ShareFiles ? "true" : "false") + ",\"open\":" + (safe ? "true" : "false") + ",\"max\":" + cfg.MaxFileMB + ",\"types\":\"" + (!cfg.PhoneTypes ? "no" : safe ? "yes" : Tail.Up ? "http://" + Tail.MyIp + ":" + Port : "tailscale") + "\"}";
                Reply(s, 200, "text/plain", a, ""); return;
            }
            // Over plain Wi-Fi somebody could listen in or copy the token, so moving the mouse and typing need Tailscale.
            if (r.Path == "/hand" && cfg.PhoneTypes) { if (!safe) Reply(s, 403, "text/plain", "Open this over Tailscale to type.", ""); else if (Shut) Reply(s, 423, "text/plain", "The screen is locked.", ""); else { Told("A phone is using this PC", "It can move the mouse and type", delegate { cfg.PhoneTypes = false; cfg.Save(); }); lock (hand) foreach (string l in r.Body.Split('\n')) Hand(l); Reply(s, 200, "text/plain", "ok", ""); } return; }
            if (r.Path == "/screen" && cfg.PhoneSees) { byte[] j = See(r.Body); if (j == null) Reply(s, 423, "text/plain", "The screen is locked.", ""); else Send(s, 200, "image/jpeg", j, ""); return; }
            Reply(s, 404, "text/plain", "", "");
        }
        int seen; System.Threading.Timer unseen; string says = ""; readonly object hand = new object();
        bool Shut { get { return Secure.On || (eng.MyState & PcState.Locked) != 0; } }
        // The person here gets a card saying what the phone is doing, for as long as it does it.
        void Told(string title, string detail, Action stop)
        {
            seen = Environment.TickCount; lock (this)
            {
                if (eng.ShowPill == null || unseen != null && says == title) return; if (unseen != null && says.Contains("using")) return; says = title; Pill x = new Pill(); x.Key = "sees"; x.Pc = cfg.Name; x.Title = title; x.Detail = detail; x.Button = "Stop"; x.Do = delegate { stop(); }; eng.ShowPill(x);
                if (unseen == null) unseen = new System.Threading.Timer(delegate { if (unchecked(Environment.TickCount - seen) < 4000) return; lock (this) { if (unseen != null) unseen.Dispose(); unseen = null; } eng.DropPill("sees"); lock (hand) Injector.ReleaseAll(); }, null, 2000, 2000);
            }
        }
        static System.Drawing.Rectangle Which(string n) { System.Windows.Forms.Screen[] a = System.Windows.Forms.Screen.AllScreens; int i; return int.TryParse(n, out i) && i >= 1 && i <= a.Length ? a[i - 1].Bounds : System.Drawing.Rectangle.Empty; }
        static readonly Dictionary<string, ushort> keys = new Dictionary<string, ushort> { { "back", 8 }, { "tab", 9 }, { "enter", 13 }, { "esc", 27 }, { "space", 32 }, { "pgup", 33 }, { "pgdn", 34 }, { "end", 35 }, { "home", 36 }, { "left", 37 }, { "up", 38 }, { "right", 39 }, { "down", 40 }, { "del", 46 }, { "ctrl", 0xA2 }, { "alt", 0xA4 }, { "shift", 0xA0 }, { "win", 0x5B }, { "f4", 0x73 }, { "f5", 0x74 }, { "f11", 0x7A } };
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint MapVirtualKey(uint c, uint t);
        static void Press(ushort vk, bool up) { bool ext = vk >= 33 && vk <= 46 || vk == 0x5B; Injector.Key(vk, (ushort)MapVirtualKey(vk, 0), ext, up); }
        // One line, one thing: "m 3 -2", "t 0.5 0.25 1", "b left down", "w -120", "h 120", "k ctrl c", "s some text".
        void Hand(string line)
        {
            if (line.Length < 3 || line.Length > 5000) return; string[] a = line.Substring(2).Split(' '); double x, y; int n; System.Globalization.CultureInfo c = System.Globalization.CultureInfo.InvariantCulture; System.Globalization.NumberStyles f = System.Globalization.NumberStyles.Float;
            if (line[0] == 'm' && a.Length == 2 && double.TryParse(a[0], f, c, out x) && double.TryParse(a[1], f, c, out y)) { Native.POINT p; Native.GetCursorPos(out p); System.Drawing.Rectangle v = System.Windows.Forms.SystemInformation.VirtualScreen; Injector.MoveTo((int)Math.Max(v.Left, Math.Min(v.Right - 1, p.X + x)), (int)Math.Max(v.Top, Math.Min(v.Bottom - 1, p.Y + y))); }
            else if (line[0] == 't' && a.Length == 3 && double.TryParse(a[0], f, c, out x) && double.TryParse(a[1], f, c, out y)) { System.Drawing.Rectangle r = Which(a[2]); if (!r.IsEmpty) Injector.MoveTo(r.X + (int)(Math.Max(0, Math.Min(1, x)) * (r.Width - 1)), r.Y + (int)(Math.Max(0, Math.Min(1, y)) * (r.Height - 1))); }
            else if (line[0] == 'b' && a.Length == 2) { bool right = a[0] == "right"; if (a[1] != "up") Injector.Button(right ? 8u : 2u, 0); if (a[1] != "down") Injector.Button(right ? 16u : 4u, 0); }
            else if ((line[0] == 'w' || line[0] == 'h') && int.TryParse(a[0], out n)) Injector.Wheel(Math.Max(-2400, Math.Min(2400, n)), line[0] == 'h');
            else if (line[0] == 'k') { List<ushort> k = new List<ushort>(); foreach (string q in a) { ushort v; if (keys.TryGetValue(q, out v)) k.Add(v); else if (q.Length == 1 && (q[0] >= 'a' && q[0] <= 'z' || q[0] >= '0' && q[0] <= '9')) k.Add((ushort)char.ToUpperInvariant(q[0])); else return; } if (k.Count > 4) return; foreach (ushort v in k) Press(v, false); k.Reverse(); foreach (ushort v in k) Press(v, true); }
            else if (line[0] == 's') foreach (char q in line.Substring(2)) if (q >= ' ') Injector.Char(q);
        }
        static byte[] icon;
        static byte[] Icon()
        {
            if (icon != null) return icon; using (System.Drawing.Bitmap b = new System.Drawing.Bitmap(180, 180)) using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(b))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; g.Clear(System.Drawing.Color.FromArgb(17, 19, 23)); System.Drawing.Color[] c = { System.Drawing.Color.FromArgb(98, 160, 245), System.Drawing.Color.FromArgb(171, 141, 248) };
                for (int i = 0; i < 2; i++) using (System.Drawing.Drawing2D.GraphicsPath p = Theme.Round(new System.Drawing.RectangleF(26 + i * 68, 58, 60, 52), 10)) using (System.Drawing.SolidBrush q = new System.Drawing.SolidBrush(c[i])) { g.FillPath(q, p); g.FillRectangle(q, 26 + i * 68 + 22, 116, 16, 8); }
                MemoryStream m = new MemoryStream(); b.Save(m, System.Drawing.Imaging.ImageFormat.Png); return icon = m.ToArray();
            }
        }
        // What's on this PC's screen, shrunk to suit. With no number, the screen the mouse is on.
        byte[] See(string which)
        {
            if (Shut) return null; Told("A phone is watching", "It can see this screen", delegate { cfg.PhoneSees = false; cfg.Save(); });
            System.Drawing.Rectangle[] m = eng.CurrentLayout.MyRects(); Native.POINT c; Native.GetCursorPos(out c); System.Drawing.Rectangle b = Which(which.Trim()); if (b.IsEmpty) { b = m.Length > 0 ? m[0] : System.Windows.Forms.Screen.PrimaryScreen.Bounds; foreach (System.Drawing.Rectangle q in m) if (q.Contains(c.X, c.Y)) b = q; } double k = Math.Min(1, 1920.0 / b.Width);
            using (System.Drawing.Bitmap a = new System.Drawing.Bitmap(b.Width, b.Height, System.Drawing.Imaging.PixelFormat.Format24bppRgb)) using (System.Drawing.Bitmap o = new System.Drawing.Bitmap((int)(b.Width * k), (int)(b.Height * k), System.Drawing.Imaging.PixelFormat.Format24bppRgb))
            {
                using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(a)) { g.CopyFromScreen(b.Location, System.Drawing.Point.Empty, b.Size); g.FillEllipse(System.Drawing.Brushes.White, c.X - b.X - 6, c.Y - b.Y - 6, 12, 12); }
                using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(o)) { g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Bilinear; g.DrawImage(a, 0, 0, o.Width, o.Height); } MemoryStream z = new MemoryStream(); o.Save(z, System.Drawing.Imaging.ImageFormat.Jpeg); return z.ToArray();
            }
        }

        const string Page = @"<!DOCTYPE html><html lang=en><head><meta charset=utf-8><meta name=viewport content='width=device-width,initial-scale=1,viewport-fit=cover'><meta name=theme-color content='#0b0c0e'><title>DeskFlip</title><link rel=manifest href=/app.json><link rel=apple-touch-icon href=/icon.png><link rel=icon href=/icon.png><meta name=apple-mobile-web-app-capable content=yes><meta name=mobile-web-app-capable content=yes><meta name=apple-mobile-web-app-title content=DeskFlip><meta name=apple-mobile-web-app-status-bar-style content=black><style>
*{box-sizing:border-box;-webkit-tap-highlight-color:transparent}body{margin:0;background:#0b0c0e;color:#f3f4f6;font:16px/1.45 system-ui,sans-serif;padding:max(18px,env(safe-area-inset-top)) 16px 40px;max-width:560px;margin:auto}
h1{font-size:26px;margin:4px 0 18px}h2{font-size:14px;color:#9aa0ab;margin:26px 0 10px;font-weight:600}button{font:600 15px system-ui,sans-serif;color:#f3f4f6;background:#1b1d22;border:1px solid #2a2d34;border-radius:14px;min-height:50px;padding:10px 14px}button:active{background:#2b2f38}
.mons{display:flex;gap:10px}.mons.up{flex-direction:column}.mon{flex:1;border-radius:14px;padding:14px;background:#15171b;border:1px solid #2a2d34;min-width:0}.mon b{display:block;font-size:19px;margin:2px 0 10px;overflow:hidden;text-overflow:ellipsis}.mon small{color:#9aa0ab}.mon div{display:flex;flex-wrap:wrap;gap:6px}.mon button{min-height:44px;padding:6px 12px}.now{background:#f3f4f6;color:#0b0c0e;border-color:#f3f4f6}
.g{display:grid;grid-template-columns:1fr 1fr;gap:10px}.pc{display:flex;align-items:center;gap:8px;padding:10px 0;border-top:1px solid #1f2228}.pc:first-child{border:0}.pc span{flex:1;min-width:0}.pc small{display:block;color:#9aa0ab}.pc button{min-height:44px}
input,textarea{width:100%;font:17px system-ui,sans-serif;color:inherit;background:#15171b;border:1px solid #2a2d34;border-radius:14px;padding:13px}input[type=range]{padding:0;height:44px;accent-color:#f3f4f6;border:0;background:none}#m{position:fixed;left:16px;right:16px;bottom:18px;background:#f3f4f6;color:#0b0c0e;border-radius:12px;padding:12px 16px;opacity:0;transition:opacity .2s;pointer-events:none}#code{font-size:30px;letter-spacing:.3em;text-align:center;margin:8px 0 12px}#full{position:fixed;inset:0;background:#000;z-index:5}#full img{width:100%;height:100%;object-fit:contain}#full{touch-action:none}#bar{position:absolute;right:12px;top:max(12px,env(safe-area-inset-top));display:flex;gap:8px;opacity:.85}#call{display:flex;align-items:center;gap:12px;background:#15171b;border:1px solid #2a2d34;border-radius:14px;padding:12px 14px;margin-bottom:12px}#call div{flex:1;min-width:0}#call b,#call small{display:block}#call small,details,p{color:#9aa0ab}progress{width:100%;height:8px;margin-top:10px;accent-color:#f3f4f6}summary{padding:14px 0;cursor:pointer}ol{padding-left:20px;margin:0}li{margin-bottom:12px}li input{margin-top:8px;font-size:14px}li b{color:#f3f4f6}#pad{height:46vh;border-radius:18px;background:#15171b;border:1px solid #2a2d34;touch-action:none;display:grid;place-items:center;color:#9aa0ab;text-align:center;padding:20px;user-select:none;-webkit-user-select:none}.keys{display:flex;flex-wrap:wrap;gap:8px;margin-top:10px}.keys button{flex:1 0 auto;min-width:56px;min-height:46px;padding:6px 10px}[hidden]{display:none!important}:focus-visible{outline:2px solid #fff;outline-offset:2px}</style></head><body>
<h1>DeskFlip</h1><div id=pair hidden><p>Type the six digits from DeskFlip's Controls page on your PC.</p><input id=code inputmode=numeric maxlength=6 autocomplete=off aria-label='Six digits'><button id=go style='width:100%'>Connect this phone</button></div>
<div id=app hidden><div id=call hidden><div><b id=who></b><small id=how></small></div><button data-c=mute id=hush>Mute</button></div><div id=mons class=mons></div><div id=gift hidden><h2>Send to</h2><div id=to class=keys style='margin-top:0'></div><input type=file id=files multiple hidden><button id=pick style='width:100%;margin-top:10px'>Photos or files</button><progress id=prog max=1 value=0 hidden></progress><textarea id=t rows=2 style='margin-top:10px' placeholder='Or a link, or some text' aria-label='Link or text to send'></textarea><button id=send style='width:100%;margin-top:8px'>Send it</button><details><summary>Put this in your iPhone's share menu</summary><ol><li>In the Shortcuts app, tap +, then the info button, and turn on <b>Show in Share Sheet</b>.<li>Add the action <b>Get Contents of URL</b> and paste this address:<input id=su readonly aria-label=Address><li>Open the action's options. Set Method to <b>POST</b>. Under Headers, add <b>Authorization</b> with this value:<input id=sk readonly aria-label=Key placeholder='Tap Make a key'><li>Set Request Body to <b>File</b>, and File to <b>Shortcut Input</b>.<li>Name it Send to PC. It takes one thing at a time.</ol><p>The key can send things to your PCs and do nothing else.</p><button id=mk style='width:100%'>Make a key</button></details></div><h2>Saved layouts</h2><div id=lay class=g></div><h2>Brightness</h2><input id=br type=range min=0 max=100 aria-label=Brightness><h2>Your PCs</h2><div id=pcs></div><div class=g style='margin-top:10px'><button data-c=lock>Lock them all</button><button data-c=sleep data-ask='Sleep them all?'>Sleep them all</button></div>
<div id=see hidden><h2>This PC's screen</h2><button id=look style='width:100%'>Watch it here</button></div><div id=hand hidden><h2>Touchpad and keyboard</h2><div id=pad>Slide to move, tap to click, two fingers to scroll. Tap with two fingers for a right click. Hold, then slide, to drag.</div><input id=type style='margin-top:10px' autocomplete=off autocapitalize=off autocorrect=off spellcheck=false placeholder='Type here, and it appears on the PC' aria-label='Type on the PC'><div class=keys id=kk></div></div><p id=far hidden></p></div><div id=full hidden><img id=pic alt='The PC screen' draggable=false><div id=bar><button id=flip hidden>Next screen</button><button id=shut>Close</button></div></div><div id=m role=status></div><script>
const $=i=>document.getElementById(i),say=s=>{$('m').textContent=s;$('m').style.opacity=1;clearTimeout(say.t);say.t=setTimeout(()=>$('m').style.opacity=0,2200)};
async function run(c){const r=await fetch('/do',{method:'POST',body:c});if(r.status==401){$('pair').hidden=false;$('app').hidden=true;return null}const t=await r.text();if(!t.startsWith('ok')){say(t);return null}return t.slice(3)||'ok'}
const el=(t,x,c)=>{const e=document.createElement(t);if(x!=null)e.textContent=x;if(c)e.className=c;return e};const btn=(x,c,k)=>{const b=el('button',x,k);b.onclick=async()=>{if(await run(c)){setTimeout(load,900)}};return b};
let dest='',max=0,hold=0,types=false,many=1,shown=0;async function load(){let s;try{s=await run('status')}catch{say('Your PC is not answering');return}if(!s)return;s=JSON.parse(s);$('pair').hidden=true;$('app').hidden=false;$('see').hidden=!s.sees;types=s.types=='yes';many=s.screensHere;$('call').hidden=!s.calls.length&&!s.muted;$('who').textContent=s.calls.length?'On a call on '+s.calls.join(' and '):'Muted';$('how').textContent=s.muted?'Every microphone is off. Unmute on the PC.':'Mutes every microphone, on every PC';$('hush').hidden=s.muted;$('gift').hidden=!s.gives;max=s.max;const up=s.pcs.filter(p=>p.state!='asleep').map(p=>p.name);if(!up.includes(dest))dest=s.name;if($('to').textContent!=up.join('')||$('to').d!=dest){$('to').d=dest;$('to').replaceChildren(...up.map(n=>{const b=el('button',n,n==dest?'now':'');b.setAttribute('aria-pressed',n==dest);b.onclick=()=>{dest=n;load()};return b}))}$('su').value=location.origin+'/share'+(dest==s.name?'':'/'+encodeURIComponent(dest));$('hand').hidden=!types;$('far').hidden=types||s.types=='no';if(!$('far').hidden)$('far').textContent=s.types=='tailscale'?'To type and use a touchpad here, turn on Tailscale on this phone and the PC.':'To type and use a touchpad here, turn on Tailscale on this phone and open '+s.types;
$('mons').className='mons'+(s.screens.length!=2||s.screens[0].name.startsWith('Top')?' up':'');$('mons').replaceChildren(...s.screens.map((m,i)=>{const d=el('div',null,'mon'),b=el('div');d.append(el('small',m.name),el('b',m.shows),b);s.pcs.filter(p=>p.state!='asleep').forEach(p=>b.append(btn(p.name,'show '+p.name+' '+(i+1),p.name==m.shows?'now':'')));return d}));
$('lay').replaceChildren(...s.layouts.map(l=>btn(l.name,'layout '+l.n)));$('pcs').replaceChildren(...s.pcs.map(p=>{const d=el('div',null,'pc'),n=el('span',p.name);n.append(el('small',p.state));d.append(n);d.append(p.state=='asleep'?btn('Wake','wake '+p.name):btn('Lock','lock '+p.name));return d}));if(Date.now()>hold)$('br').value=s.brightness}
$('br').oninput=()=>{hold=Date.now()+4000;clearTimeout($('br').q);$('br').q=setTimeout(()=>run('brightness '+$('br').value),150)};document.querySelectorAll('[data-c]').forEach(b=>b.onclick=async()=>{const a=b.dataset.ask,w=b.textContent;if(a&&w!=a){b.textContent=a;setTimeout(()=>b.textContent=w,3000);return}if(await run(b.dataset.c))say('Done')});
let on=false;$('look').onclick=async()=>{on=true;shown=types&&!shown?1:shown;$('flip').hidden=many<2;$('full').hidden=false;try{$('full').requestFullscreen&&await $('full').requestFullscreen()}catch{}let old;while(on){const r=await fetch('/screen',{method:'POST',body:''+(shown||'')}).catch(()=>null);if(!r||!r.ok){say(r?await r.text()||'It was turned off on the PC':'Lost the PC');break}const u=URL.createObjectURL(await r.blob());$('pic').src=u;await $('pic').decode().catch(()=>0);if(old)URL.revokeObjectURL(old);old=u;await new Promise(f=>setTimeout(f,60))}on=false;$('full').hidden=true;if(document.fullscreenElement)document.exitFullscreen()};$('shut').onclick=()=>{on=false};$('flip').onclick=()=>{shown=shown%many+1};
let q=[],going=false;async function go(){if(going)return;going=true;while(q.length){const b=[];let m=null;for(const l of q){if(l[0]=='m'&&m){m[0]+=l[1];m[1]+=l[2]}else if(l[0]=='m'){m=[l[1],l[2]];b.push(m)}else{m=null;b.push(l)}}q=[];const r=await fetch('/hand',{method:'POST',body:b.map(l=>typeof l=='string'?l:'m '+l[0].toFixed(1)+' '+l[1].toFixed(1)).join('\n')}).catch(()=>null);if(!r||!r.ok){say(r?await r.text()||'It was turned off on the PC':'Lost the PC');q=[];break}}going=false}
const put=(...l)=>{q.push(...l);go()};
function touch(e,at){let p=new Map(),moved=0,t0=0,most=0,drag=false,wait=0,sy=0,sx=0;e.oncontextmenu=v=>v.preventDefault();const end=v=>{if(!p.delete(v.pointerId)||p.size)return;clearTimeout(wait);if(drag)put('b left up');else if(v.type=='pointerup'&&moved<9&&Date.now()-t0<450)put('b '+(most>1?'right':'left')+' click');drag=false};
e.onpointerdown=v=>{if(v.target.closest('button'))return;v.preventDefault();e.setPointerCapture(v.pointerId);p.set(v.pointerId,[v.clientX,v.clientY]);if(p.size==1){moved=0;most=1;t0=Date.now();if(at)at(v);wait=setTimeout(()=>{if(moved<9&&p.size==1){drag=true;put('b left down');navigator.vibrate&&navigator.vibrate(15)}},450)}else{most=2;clearTimeout(wait)}};
e.onpointermove=v=>{const o=p.get(v.pointerId);if(!o)return;const dx=v.clientX-o[0],dy=v.clientY-o[1];p.set(v.pointerId,[v.clientX,v.clientY]);moved+=Math.abs(dx)+Math.abs(dy);if(p.size>1){sy+=dy*3;sx+=dx*3;const w=Math.trunc(sy/30)*30,h=Math.trunc(sx/30)*30;if(w){sy-=w;put('w '+w)}if(h){sx-=h;put('h '+-h)}}else if(at)at(v);else{const f=1.2+Math.min(3,Math.hypot(dx,dy)/7);put(['m',dx*f,dy*f])}};e.onpointerup=end;e.onpointercancel=end}
touch($('pad'));touch($('full'),v=>{if(!types)return;const i=$('pic'),b=i.getBoundingClientRect(),k=Math.min(b.width/i.naturalWidth,b.height/i.naturalHeight),w=i.naturalWidth*k,h=i.naturalHeight*k;put('t '+((v.clientX-b.left-(b.width-w)/2)/w).toFixed(4)+' '+((v.clientY-b.top-(b.height-h)/2)/h).toFixed(4)+' '+(shown||1))});
const ty=$('type');ty.addEventListener('beforeinput',v=>{const k={deleteContentBackward:'back',insertLineBreak:'enter',deleteContentForward:'del'}[v.inputType];if(k&&(k!='back'||!ty.value)){v.preventDefault();put('k '+k)}});let was='';ty.addEventListener('input',()=>{const n=ty.value;let i=0;while(i<was.length&&i<n.length&&was[i]==n[i])i++;const l=Array(was.length-i).fill('k back');if(n.length>i)l.push('s '+n.slice(i));was=n;if(l.length)put(...l);if(n.length>300){ty.value=was=''}});ty.addEventListener('keydown',v=>{if(v.key=='Enter'){v.preventDefault();put('k enter');ty.value=was=''}});
$('kk').append(...[['Esc','esc'],['Tab','tab'],['Enter','enter'],['←','left'],['↑','up'],['↓','down'],['→','right'],['Copy','ctrl c'],['Paste','ctrl v'],['Undo','ctrl z'],['Start','win'],['Switch','alt tab'],['Close','alt f4']].map(([n,k])=>{const b=el('button',n);b.onclick=()=>{put('k '+k);ty.value=was=''};return b}));$('send').onclick=async()=>{const t=$('t').value.trim();if(!t)return;const r=await fetch('/share/'+encodeURIComponent(dest),{method:'POST',headers:{'Content-Type':'text/plain'},body:t}).catch(()=>null);if(r&&r.ok){say(/^https?:\/\/\S+$/.test(t)?'Sent to '+dest:'Sent. Paste it on your PC.');$('t').value=''}else say(r?await r.text():'Lost the PC')};
$('pick').onclick=()=>$('files').click();$('files').onchange=async()=>{const f=[...$('files').files],b=[...crypto.getRandomValues(new Uint8Array(8))].map(x=>x.toString(16).padStart(2,'0')).join(''),all=f.reduce((n,x)=>n+x.size,0)||1,to=dest;$('files').value='';if(!f.length)return;const big=f.find(x=>x.size>max*1048576);if(big){say(big.name+' is over the limit of '+max+' MB');return}let done=0;$('prog').hidden=false;$('pick').disabled=true;try{for(let i=0;i<f.length;i++){await new Promise((ok,no)=>{const x=new XMLHttpRequest;x.open('POST','/give/'+b+'/'+(i+1)+'/'+f.length+'/'+encodeURIComponent(to)+'/'+encodeURIComponent(f[i].name));x.upload.onprogress=e=>{$('prog').value=(done+e.loaded)/all;$('pick').textContent='Sending '+(i+1)+' of '+f.length};x.onload=()=>x.status==200?ok():no(x.responseText);x.onerror=()=>no('Lost the PC');x.send(f[i])});done+=f[i].size}say(f.length+(f.length>1?' files':' file')+' sent to '+to)}catch(e){say(e||'It did not arrive')}$('prog').hidden=true;$('pick').disabled=false;$('pick').textContent='Photos or files'};
$('mk').onclick=async()=>{const r=await fetch('/sharekey',{method:'POST'});const k=r.ok&&await r.text();if(k){$('sk').value='Bearer '+k;$('mk').hidden=true}};for(const i of ['su','sk'])$(i).onclick=()=>{$(i).select();if($(i).value)try{document.execCommand('copy')&&say('Copied')}catch{}};$('go').onclick=async()=>{const r=await fetch('/pair',{method:'POST',body:$('code').value});if(r.ok){load()}else say(await r.text())};load();setInterval(()=>{if(!document.hidden&&!$('app').hidden)load()},4000)</script></body></html>";
    }
}
