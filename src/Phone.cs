// A small web page for your phone, served by this PC on your own network. Off until you turn it on.
// It can switch screens, change brightness, lock, sleep and wake PCs, and send text here. It can't type, click or read anything.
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
    class Phone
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
            while (on) { TcpClient c; try { c = l.AcceptTcpClient(); } catch { if (!on) return; Thread.Sleep(500); continue; } if (Interlocked.Increment(ref busy) > 16) { Interlocked.Decrement(ref busy); c.Close(); continue; } ThreadPool.QueueUserWorkItem(delegate { try { using (c) Serve(c); } catch { } finally { Interlocked.Decrement(ref busy); } }); }
        }

        // Home, or your own tailnet. Never the open internet, even if a router lets it through.
        public static bool Near(IPAddress a)
        {
            if (IPAddress.IsLoopback(a)) return true; byte[] b = a.GetAddressBytes(); return b.Length == 4 && (b[0] == 10 || b[0] == 192 && b[1] == 168 || b[0] == 172 && b[1] >= 16 && b[1] < 32 || b[0] == 169 && b[1] == 254 || b[0] == 100 && b[1] >= 64 && b[1] < 128);
        }
        // A web page elsewhere can aim a name of its own at this PC. Asking for a bare address stops that.
        public static bool HostOk(string h) { int c = h.LastIndexOf(':'); string n = c > 0 ? h.Substring(0, c) : h; IPAddress a; return IPAddress.TryParse(n, out a) || string.Equals(n, "localhost", StringComparison.OrdinalIgnoreCase) || string.Equals(n, Environment.MachineName, StringComparison.OrdinalIgnoreCase); }

        class Req { public string Method = "", Path = "", Host = "", Origin = "", Token = "", Body = ""; }
        static Req Read(Stream s)
        {
            MemoryStream m = new MemoryStream(); int c, tail = 0; while (tail < 4) { c = s.ReadByte(); if (c < 0 || m.Length > 8192) return null; m.WriteByte((byte)c); tail = c == (tail % 2 == 0 ? '\r' : '\n') ? tail + 1 : c == '\r' ? 1 : 0; }
            string[] l = Encoding.ASCII.GetString(m.ToArray()).Split(new string[] { "\r\n" }, StringSplitOptions.None); string[] f = l[0].Split(' '); if (f.Length != 3) return null; Req r = new Req(); r.Method = f[0]; r.Path = f[1]; int n = 0;
            for (int i = 1; i < l.Length; i++) { int e = l[i].IndexOf(':'); if (e < 1) continue; string k = l[i].Substring(0, e).ToLowerInvariant(), v = l[i].Substring(e + 1).Trim(); if (k == "host") r.Host = v; else if (k == "origin") r.Origin = v; else if (k == "content-length") { if (!int.TryParse(v, out n) || n < 0 || n > 65536) return null; } else if (k == "authorization" && v.StartsWith("Bearer ")) r.Token = v.Substring(7).Trim(); else if (k == "cookie" && r.Token == "") foreach (string p in v.Split(';')) if (p.Trim().StartsWith("df=")) r.Token = p.Trim().Substring(3); }
            byte[] b = new byte[n]; int o = 0; while (o < n) { int g = s.Read(b, o, n - o); if (g <= 0) return null; o += g; } r.Body = Encoding.UTF8.GetString(b); return r;
        }
        static void Reply(Stream s, int code, string type, string body, string extra) { Send(s, code, type + "; charset=utf-8", Encoding.UTF8.GetBytes(body), extra); }
        static void Send(Stream s, int code, string type, byte[] b, string extra)
        {
            string h = "HTTP/1.1 " + code + (code == 200 ? " OK" : " No") + "\r\nContent-Type: " + type + "\r\nContent-Length: " + b.Length + "\r\nConnection: close\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nX-Frame-Options: DENY\r\nReferrer-Policy: no-referrer\r\nContent-Security-Policy: default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; connect-src 'self'; img-src blob:; form-action 'none'; base-uri 'none'; frame-ancestors 'none'\r\n" + extra + "\r\n"; byte[] x = Encoding.ASCII.GetBytes(h); s.Write(x, 0, x.Length); s.Write(b, 0, b.Length); s.Flush();
        }
        void Serve(TcpClient c)
        {
            IPAddress who = ((IPEndPoint)c.Client.RemoteEndPoint).Address; if (!Near(who)) return; c.ReceiveTimeout = c.SendTimeout = 5000; Stream s = c.GetStream(); Req r = Read(s); if (r == null) return;
            if (!HostOk(r.Host) || r.Origin != "" && r.Origin != "http://" + r.Host) { Reply(s, 403, "text/plain", "Open this by its address.", ""); return; }
            if (r.Method == "GET" && r.Path == "/") { Reply(s, 200, "text/html", Page, ""); return; }
            if (r.Method != "POST") { Reply(s, 404, "text/plain", "", ""); return; }
            if (r.Path == "/pair")
            {
                lock (this)
                {
                    if (DateTime.UtcNow < shut) { Reply(s, 429, "text/plain", "Too many tries. Wait a minute, then use the new code.", ""); return; }
                    if (!SecureChannel.SameBytes(Encoding.UTF8.GetBytes(r.Body.Trim()), Encoding.UTF8.GetBytes(Code))) { if (++wrong >= 5) { wrong = 0; shut = DateTime.UtcNow.AddMinutes(1); Code = NewCode(); if (Changed != null) Changed(); } Reply(s, 403, "text/plain", "That isn't the code.", ""); return; }
                    byte[] b = new byte[24]; using (RandomNumberGenerator g = RandomNumberGenerator.Create()) g.GetBytes(b); string t = BitConverter.ToString(b).Replace("-", "").ToLowerInvariant(); wrong = 0; Code = NewCode(); lock (cfg.Phones) cfg.Phones[Hash(t)] = DateTime.Now.ToString("d MMM yyyy HH:mm"); cfg.Save(); Journal.Write("A phone was connected from " + who); eng.Hud("Phone connected", "It can switch screens, lock, sleep and wake your PCs.", false); if (Changed != null) Changed();
                    Reply(s, 200, "text/plain", "ok " + t, "Set-Cookie: df=" + t + "; Path=/; HttpOnly; SameSite=Strict; Max-Age=31536000\r\n"); return;
                }
            }
            bool known; lock (cfg.Phones) known = r.Token.Length == 48 && cfg.Phones.ContainsKey(Hash(r.Token)); if (!known) { Reply(s, 401, "text/plain", "", ""); return; }
            if (r.Path == "/do") { Reply(s, 200, "text/plain", Engine.PhoneMay(r.Body) ? eng.Run(r.Body) : "Not from a phone.", ""); return; }
            if (r.Path == "/screen" && cfg.PhoneSees) { byte[] j = See(); if (j == null) Reply(s, 423, "text/plain", "The screen is locked.", ""); else Send(s, 200, "image/jpeg", j, ""); return; }
            Reply(s, 404, "text/plain", "", "");
        }
        int seen; System.Threading.Timer unseen;
        // What's on this PC's screen, shrunk to suit. The person here gets a card saying so.
        byte[] See()
        {
            if (Secure.On || (eng.MyState & PcState.Locked) != 0) return null; seen = Environment.TickCount;
            lock (this) if (unseen == null && eng.ShowPill != null) { Pill x = new Pill(); x.Key = "sees"; x.Pc = cfg.Name; x.Title = "A phone is watching"; x.Detail = "It can see this screen"; x.Button = "Stop"; x.Do = delegate { cfg.PhoneSees = false; cfg.Save(); }; eng.ShowPill(x); unseen = new System.Threading.Timer(delegate { if (unchecked(Environment.TickCount - seen) < 4000) return; lock (this) { if (unseen != null) unseen.Dispose(); unseen = null; } eng.DropPill("sees"); }, null, 2000, 2000); }
            System.Drawing.Rectangle[] m = eng.CurrentLayout.MyRects(); Native.POINT c; Native.GetCursorPos(out c); System.Drawing.Rectangle b = m.Length > 0 ? m[0] : System.Windows.Forms.Screen.PrimaryScreen.Bounds; foreach (System.Drawing.Rectangle q in m) if (q.Contains(c.X, c.Y)) b = q; double k = Math.Min(1, 1920.0 / b.Width);
            using (System.Drawing.Bitmap a = new System.Drawing.Bitmap(b.Width, b.Height, System.Drawing.Imaging.PixelFormat.Format24bppRgb)) using (System.Drawing.Bitmap o = new System.Drawing.Bitmap((int)(b.Width * k), (int)(b.Height * k), System.Drawing.Imaging.PixelFormat.Format24bppRgb))
            {
                using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(a)) { g.CopyFromScreen(b.Location, System.Drawing.Point.Empty, b.Size); g.FillEllipse(System.Drawing.Brushes.White, c.X - b.X - 6, c.Y - b.Y - 6, 12, 12); }
                using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(o)) { g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Bilinear; g.DrawImage(a, 0, 0, o.Width, o.Height); } MemoryStream z = new MemoryStream(); o.Save(z, System.Drawing.Imaging.ImageFormat.Jpeg); return z.ToArray();
            }
        }

        const string Page = @"<!DOCTYPE html><html lang=en><head><meta charset=utf-8><meta name=viewport content='width=device-width,initial-scale=1,viewport-fit=cover'><meta name=theme-color content='#0b0c0e'><title>DeskFlip</title><style>
*{box-sizing:border-box;-webkit-tap-highlight-color:transparent}body{margin:0;background:#0b0c0e;color:#f3f4f6;font:16px/1.45 system-ui,sans-serif;padding:max(18px,env(safe-area-inset-top)) 16px 40px;max-width:560px;margin:auto}
h1{font-size:26px;margin:4px 0 18px}h2{font-size:14px;color:#9aa0ab;margin:26px 0 10px;font-weight:600}button{font:600 15px system-ui,sans-serif;color:#f3f4f6;background:#1b1d22;border:1px solid #2a2d34;border-radius:14px;min-height:50px;padding:10px 14px}button:active{background:#2b2f38}
.mons{display:flex;gap:10px}.mons.up{flex-direction:column}.mon{flex:1;border-radius:14px;padding:14px;background:#15171b;border:1px solid #2a2d34;min-width:0}.mon b{display:block;font-size:19px;margin:2px 0 10px;overflow:hidden;text-overflow:ellipsis}.mon small{color:#9aa0ab}.mon div{display:flex;flex-wrap:wrap;gap:6px}.mon button{min-height:44px;padding:6px 12px}.now{background:#f3f4f6;color:#0b0c0e;border-color:#f3f4f6}
.g{display:grid;grid-template-columns:1fr 1fr;gap:10px}.pc{display:flex;align-items:center;gap:8px;padding:10px 0;border-top:1px solid #1f2228}.pc:first-child{border:0}.pc span{flex:1;min-width:0}.pc small{display:block;color:#9aa0ab}.pc button{min-height:44px}
input,textarea{width:100%;font:17px system-ui,sans-serif;color:inherit;background:#15171b;border:1px solid #2a2d34;border-radius:14px;padding:13px}input[type=range]{padding:0;height:44px;accent-color:#f3f4f6;border:0;background:none}#m{position:fixed;left:16px;right:16px;bottom:18px;background:#f3f4f6;color:#0b0c0e;border-radius:12px;padding:12px 16px;opacity:0;transition:opacity .2s;pointer-events:none}#code{font-size:30px;letter-spacing:.3em;text-align:center;margin:8px 0 12px}#full{position:fixed;inset:0;background:#000;z-index:5}#full img{width:100%;height:100%;object-fit:contain}#full button{position:absolute;right:12px;top:max(12px,env(safe-area-inset-top));opacity:.8}[hidden]{display:none!important}:focus-visible{outline:2px solid #fff;outline-offset:2px}</style></head><body>
<h1>DeskFlip</h1><div id=pair hidden><p>Type the six digits from DeskFlip's Controls page on your PC.</p><input id=code inputmode=numeric maxlength=6 autocomplete=off aria-label='Six digits'><button id=go style='width:100%'>Connect this phone</button></div>
<div id=app hidden><div id=mons class=mons></div><h2>Saved layouts</h2><div id=lay class=g></div><h2>Brightness</h2><input id=br type=range min=0 max=100 aria-label=Brightness><h2>Your PCs</h2><div id=pcs></div><div class=g style='margin-top:10px'><button data-c=lock>Lock them all</button><button data-c=sleep data-ask='Sleep them all?'>Sleep them all</button></div>
<div id=see hidden><h2>This PC's screen</h2><button id=look style='width:100%'>Watch it here</button></div><h2>Send text to your clipboard</h2><textarea id=t rows=3 aria-label='Text to send'></textarea><button id=send style='width:100%;margin-top:8px'>Send</button></div><div id=full hidden><img id=pic alt='The PC screen'><button id=shut>Close</button></div><div id=m role=status></div><script>
const $=i=>document.getElementById(i),say=s=>{$('m').textContent=s;$('m').style.opacity=1;clearTimeout(say.t);say.t=setTimeout(()=>$('m').style.opacity=0,2200)};
async function run(c){const r=await fetch('/do',{method:'POST',body:c});if(r.status==401){$('pair').hidden=false;$('app').hidden=true;return null}const t=await r.text();if(!t.startsWith('ok')){say(t);return null}return t.slice(3)||'ok'}
const el=(t,x,c)=>{const e=document.createElement(t);if(x!=null)e.textContent=x;if(c)e.className=c;return e};const btn=(x,c,k)=>{const b=el('button',x,k);b.onclick=async()=>{if(await run(c)){setTimeout(load,900)}};return b};
let hold=0;async function load(){let s;try{s=await run('status')}catch{say('Your PC is not answering');return}if(!s)return;s=JSON.parse(s);$('pair').hidden=true;$('app').hidden=false;$('see').hidden=!s.sees;
$('mons').className='mons'+(s.screens.length!=2||s.screens[0].name.startsWith('Top')?' up':'');$('mons').replaceChildren(...s.screens.map((m,i)=>{const d=el('div',null,'mon'),b=el('div');d.append(el('small',m.name),el('b',m.shows),b);s.pcs.filter(p=>p.state!='asleep').forEach(p=>b.append(btn(p.name,'show '+p.name+' '+(i+1),p.name==m.shows?'now':'')));return d}));
$('lay').replaceChildren(...s.layouts.map(l=>btn(l.name,'layout '+l.n)));$('pcs').replaceChildren(...s.pcs.map(p=>{const d=el('div',null,'pc'),n=el('span',p.name);n.append(el('small',p.state));d.append(n);d.append(p.state=='asleep'?btn('Wake','wake '+p.name):btn('Lock','lock '+p.name));return d}));if(Date.now()>hold)$('br').value=s.brightness}
$('br').oninput=()=>{hold=Date.now()+4000;clearTimeout($('br').q);$('br').q=setTimeout(()=>run('brightness '+$('br').value),150)};document.querySelectorAll('[data-c]').forEach(b=>b.onclick=async()=>{const a=b.dataset.ask,w=b.textContent;if(a&&w!=a){b.textContent=a;setTimeout(()=>b.textContent=w,3000);return}if(await run(b.dataset.c))say('Done')});
let on=false;$('look').onclick=async()=>{on=true;$('full').hidden=false;try{$('full').requestFullscreen&&await $('full').requestFullscreen()}catch{}let old;while(on){const r=await fetch('/screen',{method:'POST'}).catch(()=>null);if(!r||!r.ok){say(r?await r.text()||'It was turned off on the PC':'Lost the PC');break}const u=URL.createObjectURL(await r.blob());$('pic').src=u;await $('pic').decode().catch(()=>0);if(old)URL.revokeObjectURL(old);old=u;await new Promise(f=>setTimeout(f,60))}on=false;$('full').hidden=true;if(document.fullscreenElement)document.exitFullscreen()};$('shut').onclick=()=>{on=false};$('send').onclick=async()=>{if($('t').value.trim()&&await run('copy '+$('t').value)){say('Sent. Paste it on your PC.');$('t').value=''}};$('go').onclick=async()=>{const r=await fetch('/pair',{method:'POST',body:$('code').value});if(r.ok){load()}else say(await r.text())};load();setInterval(()=>{if(!document.hidden&&!$('app').hidden)load()},4000)</script></body></html>";
    }
}
