// Settings for Linux and the Mac: a page this PC serves to itself, and to nobody else. Each time it's opened it gets a new address that works once,
// for a minute; after that only the tab that used it may ask for anything.
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace DeskFlip
{
    class Page
    {
        readonly LiteEngine eng; readonly Config cfg; readonly TcpListener door; readonly int port; readonly object gate = new object(); string once = "", key = ""; int onceAt, busy;
        public Page(LiteEngine e) { eng = e; cfg = e.Cfg; door = new TcpListener(IPAddress.Loopback, 0); door.Start(); port = ((IPEndPoint)door.LocalEndpoint).Port; Thread t = new Thread(Loop); t.IsBackground = true; t.Name = "settings"; t.Start(); }
        static string Secret() { byte[] b = new byte[24]; using (RandomNumberGenerator g = RandomNumberGenerator.Create()) g.GetBytes(b); return BitConverter.ToString(b).Replace("-", "").ToLowerInvariant(); }
        static bool Equal(string a, string b) { if (a.Length != b.Length || a == "") return false; int d = 0; for (int i = 0; i < a.Length; i++) d |= a[i] ^ b[i]; return d == 0; }
        public string Url() { lock (gate) { once = Secret(); onceAt = Environment.TickCount; return "http://127.0.0.1:" + port + "/?" + once; } }
        void Loop()
        {
            while (true) { TcpClient c; try { c = door.AcceptTcpClient(); } catch { Thread.Sleep(500); continue; } if (Interlocked.Increment(ref busy) > 12) { Interlocked.Decrement(ref busy); c.Close(); continue; } ThreadPool.QueueUserWorkItem(delegate { try { using (c) Serve(c); } catch { } finally { Interlocked.Decrement(ref busy); } }); }
        }

        static void Reply(Stream s, int code, string type, string body, string extra)
        {
            byte[] b = Encoding.UTF8.GetBytes(body), h = Encoding.ASCII.GetBytes("HTTP/1.1 " + code + (code == 200 ? " OK" : " No") + "\r\nContent-Type: " + type + "; charset=utf-8\r\nContent-Length: " + b.Length + "\r\nConnection: close\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\nContent-Security-Policy: default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; connect-src 'self'; form-action 'none'; base-uri 'none'; frame-ancestors 'none'\r\n" + extra + "\r\n");
            s.Write(h, 0, h.Length); s.Write(b, 0, b.Length); s.Flush();
        }
        void Serve(TcpClient c)
        {
            c.ReceiveTimeout = c.SendTimeout = 5000; Stream s = c.GetStream(); MemoryStream m = new MemoryStream(); int x, last = 0; while (true) { x = s.ReadByte(); if (x < 0 || m.Length > 16384) return; m.WriteByte((byte)x); if (x == '\n') { if (last == 1) break; last = 1; } else if (x != '\r') last = 0; }
            string[] l = Encoding.ASCII.GetString(m.ToArray()).Replace("\r", "").Split('\n'), f = l[0].Split(' '); if (f.Length != 3) return; string host = "", origin = "", sent = ""; int n = 0;
            for (int i = 1; i < l.Length; i++) { int e = l[i].IndexOf(':'); if (e < 1) continue; string k = l[i].Substring(0, e).ToLowerInvariant(), v = l[i].Substring(e + 1).Trim(); if (k == "host") host = v; else if (k == "origin") origin = v; else if (k == "content-length") { if (!int.TryParse(v, out n) || n < 0 || n > 4096) return; } else if (k == "x-key") sent = v; }
            // Another site can point a name of its own at this PC. This address and no other.
            string me = "127.0.0.1:" + port; if (host != me || origin != "" && origin != "http://" + me) { Reply(s, 403, "text/plain", "No.", ""); return; }
            if (f[0] == "GET" && f[1].StartsWith("/?")) { string now = null; lock (gate) if (Equal(f[1].Substring(2), once) && unchecked(Environment.TickCount - onceAt) < 60000) { once = ""; now = key = Secret(); } if (now == null) { Reply(s, 403, "text/plain", "This address has been used. Run: deskflip settings", ""); return; } Reply(s, 200, "text/html", Html.Replace("KEY", now), ""); return; }
            // The key lives in that one tab. A cookie would also go to anything else on this PC that serves pages. The bare page is open, and holds nothing.
            if (f[0] == "GET" && f[1] == "/") { Reply(s, 200, "text/html", Html.Replace("KEY", ""), ""); return; }
            bool ok; lock (gate) ok = Equal(sent, key); if (!ok) { Reply(s, 401, "text/plain", "Run: deskflip settings", ""); return; }
            if (f[0] == "GET" && f[1] == "/state") { Reply(s, 200, "application/json", State(), ""); return; }
            if (f[0] != "POST" || f[1] != "/do" || origin == "") { Reply(s, 404, "text/plain", "", ""); return; }
            byte[] b = new byte[n]; int o = 0; while (o < n) { int g = s.Read(b, o, n - o); if (g <= 0) return; o += g; } Do(Encoding.UTF8.GetString(b)); Reply(s, 200, "text/plain", "ok", "");
        }

        static string Q(string s) { StringBuilder b = new StringBuilder("\""); foreach (char c in s ?? "") if (c == '"' || c == '\\') b.Append('\\').Append(c); else if (c < 32 || c == '<') b.Append("\\u" + ((int)c).ToString("x4")); else b.Append(c); return b.Append('"').ToString(); }
        static string B(bool v) { return v ? "true" : "false"; }
        string State()
        {
            Config c = cfg; StringBuilder b = new StringBuilder("{\"name\":" + Q(c.Name) + ",\"version\":" + Q(Program.Version) + ",\"keyboard\":" + B(c.KeyboardHere) + ",\"set\":{");
            b.Append("\"share_input\":" + B(c.ShareInput) + ",\"share_clipboard\":" + B(c.ShareClipboard) + ",\"share_files\":" + B(c.ShareFiles) + ",\"share_windows\":" + B(c.ShareWindows) + ",\"cross_edges\":" + B(c.CrossEdges) + ",\"keep_awake\":" + B(c.KeepAwake) + ",\"use_tailscale\":" + B(c.UseTailscale) + ",\"auto_update\":" + B(c.AutoUpdate) + ",\"test_versions\":" + B(c.TestVersions) + "},\"waiting\":[");
            bool first = true; foreach (Peer p in eng.Trust.Waiting()) { if (!first) b.Append(','); first = false; b.Append("{\"id\":" + Q(p.Id) + ",\"name\":" + Q(p.Name) + ",\"digits\":" + Q(p.Id == "" ? "" : eng.Trust.CompareWith(p)) + "}"); }
            b.Append("],\"pcs\":["); first = true; foreach (KeyValuePair<string, Friend> f in new Dictionary<string, Friend>(c.Friends)) { Peer p = eng.Net.Find(f.Value.Name); if (p != null && p.Id != f.Key) p = null; if (!first) b.Append(','); first = false; b.Append("{\"id\":" + Q(f.Key) + ",\"name\":" + Q(f.Value.Name) + ",\"on\":" + B(p != null) + ",\"tail\":" + B(p != null && p.Tail) + ",\"app\":" + Q(p == null ? "" : p.App) + ",\"deny\":" + Q(f.Value.Deny) + "}"); }
            b.Append("],\"layouts\":["); first = true; if (c.KeyboardHere) lock (c.Scenes) foreach (KeyValuePair<int, string> s in c.Scenes) { if (!first) b.Append(','); first = false; b.Append("{\"n\":" + s.Key + ",\"what\":" + Q(s.Value.Replace(" | ", " + ")) + "}"); } return b.Append("]}").ToString();
        }
        void Do(string line)
        {
            string[] a = line.Split(' '); bool on = a[a.Length - 1] == "yes"; Config c = cfg;
            if (a[0] == "set" && a.Length == 3)
            {
                if (a[1] == "share_input") c.ShareInput = on; else if (a[1] == "share_clipboard") c.ShareClipboard = on; else if (a[1] == "share_files") c.ShareFiles = on; else if (a[1] == "share_windows") c.ShareWindows = on; else if (a[1] == "cross_edges") c.CrossEdges = on; else if (a[1] == "keep_awake") c.KeepAwake = on; else if (a[1] == "use_tailscale") c.UseTailscale = on; else if (a[1] == "auto_update") c.AutoUpdate = on; else if (a[1] == "test_versions") c.TestVersions = on; else return; c.Save();
            }
            else if (a[0] == "allow" && a.Length == 2) { foreach (Peer p in eng.Trust.Waiting()) if (p.Id != "" && p.Id == a[1]) eng.Trust.Allow(p); }
            else if (a[0] == "remove" && a.Length == 2) { Friend f = eng.Trust.Of(a[1]); string name = f == null ? "" : f.Name; if (f == null) foreach (Peer p in eng.Trust.Waiting()) if (p.Id == a[1]) name = p.Name; if (name != "") eng.Trust.Remove(a[1], name); }
            else if (a[0] == "may" && a.Length == 4 && a[2].Length == 1 && "cwfoi".IndexOf(a[2][0]) >= 0) eng.Trust.Set(a[1], a[2][0], on);
            else if (a[0] == "layout" && a.Length == 2) eng.Run("layout", a[1]);
        }

        const string Html = @"<!doctype html><html lang=en><meta charset=utf-8><meta name=viewport content='width=device-width,initial-scale=1'><title>DeskFlip</title><style>
:root{color-scheme:dark;--b:#0f1013;--p:#191a1f;--l:#2a2c33;--t:#f2f3f5;--m:#9a9da6}*{box-sizing:border-box}body{margin:0;background:var(--b);color:var(--t);font:15px/1.4 system-ui,sans-serif}main{max-width:680px;margin:0 auto;padding:36px 20px 60px}h1{font-size:26px;margin:0}h2{font-size:14px;color:var(--m);margin:30px 0 10px}
.c{background:var(--p);border:1px solid var(--l);border-radius:14px;overflow:hidden}.r{display:flex;align-items:center;gap:14px;padding:12px 18px;border-top:1px solid var(--l)}.r:first-child{border-top:0}.r>div{flex:1;min-width:0}.r b{display:block;font-weight:600;overflow-wrap:anywhere}.r span,p{color:var(--m);font-size:13.5px}p{margin:4px 0 0}
button{font:inherit;font-weight:600;color:var(--t);background:#26282f;border:1px solid var(--l);border-radius:10px;padding:8px 14px;cursor:pointer}button.y{background:var(--t);color:var(--b)}input{appearance:none;flex:none;width:44px;height:26px;border-radius:13px;background:#26282f;border:1px solid #44474f;position:relative;margin:0;cursor:pointer}input:before{content:'';position:absolute;left:3px;top:3px;width:18px;height:18px;border-radius:9px;background:var(--m)}input:checked{background:var(--t);border-color:var(--t)}input:checked:before{left:21px;background:var(--b)}:focus-visible{outline:2px solid #6aa3ff;outline-offset:2px}
details summary{list-style:none;cursor:pointer}details summary::-webkit-details-marker{display:none}details .r{padding-left:36px}details summary .r{padding-left:18px}details>.r:first-of-type{border-top:1px solid var(--l)}.g{display:flex;flex-wrap:wrap;gap:10px}</style><main><h1 id=n>DeskFlip</h1><p id=v></p><div id=o></div></main><script>
const $=i=>document.getElementById(i),E=(t,c,x)=>{const e=document.createElement(t);if(c)e.className=c;if(x!=null)e.textContent=x;return e};let k0='KEY';try{if(k0){sessionStorage.k=k0;history.replaceState(0,'','/')}else k0=sessionStorage.k||''}catch{}const H={'X-Key':k0};let open=new Set(),sure='',was='';
const go=async c=>{await fetch('/do',{method:'POST',body:c,headers:H});await load(true)};
const row=(b,s,...end)=>{const r=E('div','r'),d=E('div');d.append(E('b','',b));if(s)d.append(E('span','',s));r.append(d,...end);return r};
const sw=(on,l,f)=>{const i=E('input');i.type='checkbox';i.checked=on;i.setAttribute('aria-label',l);i.onchange=()=>f(i.checked?'yes':'no');return i};
const bt=(t,f,y)=>{const b=E('button',y?'y':'',t);b.onclick=e=>{e.preventDefault();f()};return b};
const may=[['c','Use the keyboard and mouse here'],['w','See windows and screens here'],['f','Exchange files'],['o','Read this clipboard'],['i','Put things on this clipboard']];
const sets=[['share_input','Move the mouse between PCs','Other PCs may use this one, and the other way round'],['cross_edges','Cross at the edge','Push the pointer across the gap'],['share_windows','Windows and apps','Use one PC\'s programs on another. Restart DeskFlip after switching it on'],['share_clipboard','Clipboard','Copy on one, paste on another'],['share_files','Files','Copy them across'],['keep_awake','Keep PCs awake together','While you\'re using any of them'],['use_tailscale','Tailscale','Reach PCs that aren\'t on this network'],['auto_update','Update by itself',''],['test_versions','Try versions early','New things first, rough edges too']];
async function load(now){let r;try{r=await fetch('/state',{headers:H})}catch{$('v').textContent='DeskFlip isn\'t running. Start it, then run: deskflip settings';return}if(!r.ok){$('v').textContent='To open this, run: deskflip settings';$('o').textContent='';return}const t=await r.text();if(t===was&&!now)return;was=t;const s=JSON.parse(t),o=E('div');
$('n').textContent=s.name;$('v').textContent='DeskFlip '+s.version+(s.keyboard?'. The keyboard and mouse are here.':'');
const sec=(h,l)=>{o.append(E('h2','',h));const c=E('div','c');c.append(...l);o.append(c)};
if(s.waiting.length)sec('Waiting to connect',s.waiting.map(p=>p.digits?row(p.name,'Both PCs should show '+p.digits,bt('Block',()=>go('remove '+p.id)),bt('Allow',()=>go('allow '+p.id),1)):row(p.name,'It needs an update first')));
if(s.layouts.length){o.append(E('h2','','Layouts'));const g=E('div','g');g.append(...s.layouts.map(l=>bt(l.n+'  '+l.what,()=>go('layout '+l.n))));o.append(g)}
sec('Your PCs',s.pcs.length?s.pcs.map(p=>{const d=E('details'),m=E('summary');d.open=open.has(p.id);d.ontoggle=()=>d.open?open.add(p.id):open.delete(p.id);const top=row(p.name,(p.on?'Connected'+(p.tail?' over Tailscale':'')+(p.app?', version '+p.app:''):'Not connected')+'. Click for what it may do.');m.append(top);d.append(m,...may.map(([k,l])=>row(l,'',sw(!p.deny.includes(k),l,v=>go('may '+p.id+' '+k+' '+v)))),row('Remove this PC','It has to ask again to come back',bt(sure==p.id?'Press again':'Remove',()=>{if(sure!=p.id){sure=p.id;load(true)}else{sure='';go('remove '+p.id)}})));return d}):[row('None yet','Allow this PC on the other one, and it shows up here')]);
sec('Settings',sets.map(([k,b,d])=>row(b,d,sw(s.set[k],b,v=>go('set '+k+' '+v)))));$('o').replaceChildren(o)}
load();setInterval(()=>{if(!document.hidden)load()},2000);
</script></html>";
    }
}
