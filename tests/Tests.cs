// Checks that need no second PC: encryption, layouts, the picture codec, updates. build.cmd test
using System; using System.Collections.Generic; using System.Drawing; using System.IO; using System.Net; using System.Net.Sockets; using System.Threading; using System.Text;
namespace DeskFlip { static class U {
 static int bad=0; static void T(string n,bool ok){ Console.WriteLine((ok?"ok   ":"FAIL ")+n); if(!ok)bad++; }
 static SecureChannel[] Pair(string a,string b){ var l=new TcpListener(IPAddress.Loopback,0); l.Start(); var c=new TcpClient(); c.Connect((IPEndPoint)l.LocalEndpoint); var s=l.AcceptTcpClient(); l.Stop(); s.ReceiveTimeout=c.ReceiveTimeout=2000; SecureChannel y=null; var t=new Thread(()=>y=new SecureChannel(s.GetStream(),SecureChannel.MasterKey(b),false)); t.Start(); var x=new SecureChannel(c.GetStream(),SecureChannel.MasterKey(a),true); t.Join(); return new[]{x,y}; }
 static int Main(){
  string code=Config.NewPairingCode(); T("pairing code", Config.NormalizeCode(code).Length==20);
  var p=Pair(code,code.ToLower().Replace("-"," ")); p[0].Send(Encoding.ASCII.GetBytes("hi")); T("channel ->", Encoding.ASCII.GetString(p[1].Receive())=="hi"); p[1].Send(new byte[0]); T("channel <- empty", p[0].Receive().Length==0);
  var big=new byte[2000000]; new Random(1).NextBytes(big); ThreadPool.QueueUserWorkItem(_=>p[0].Send(big)); T("big frame", SecureChannel.SameBytes(p[1].Receive(),big));
  p=Pair(code,Config.NewPairingCode()); p[0].Send(new byte[]{1}); bool rej=false; try{p[1].Receive();}catch(System.Security.Cryptography.CryptographicException){rej=true;} T("wrong code rejected",rej);
  var sw=System.Diagnostics.Stopwatch.StartNew(); p=Pair(code,code); sw.Restart(); for(int i=0;i<2000;i++){p[0].Send(new byte[9]);p[1].Receive();} T("per message "+(sw.ElapsedMilliseconds/2000.0)+"ms", sw.ElapsedMilliseconds<2000);
  Func<string,string,Layout> L=(a,b)=>{var l=new Layout();l.Me="P";l.Rects=new[]{new Rectangle(0,0,3840,2160),new Rectangle(3840,0,3840,2160)};l.SlotOf=new[]{0,1};l.Owners=new[]{a,b};return l;};
  int s; double x,y; var W=L("W","P");
  T("cross left",W.Crosses(3841,1000,3835,1080,out s,out x,out y)&&s==0&&x>.99&&Math.Abs(y-.5)<.01);
  T("no cross inside",!W.Crosses(4000,1000,3990,1080,out s,out x,out y)); T("no cross right edge",!W.Crosses(7679,1000,7700,1080,out s,out x,out y));
  T("no cross when all mine",!L("P","P").Crosses(3841,1,3830,1,out s,out x,out y));
  var one=new Layout();one.Me="P";one.Rects=new[]{new Rectangle(0,0,3840,2160)};one.SlotOf=new[]{1};one.Owners=new[]{"W","P"};
  T("cross w/ dropped monitor",one.Crosses(1,100,-4,100,out s,out x,out y)&&s==0&&x>.9); T("dropped, other side",!one.Crosses(3839,100,3850,100,out s,out x,out y));
  Point pt; T("entry point",W.HomePoint(1,0.0,0.5,out pt)&&pt.X==3842&&pt.Y==1080);
  var c=Inputs.FromCapabilities("(prot(monitor)type(LCD)model(U3223QE)cmds(01 02 03)vcp(02 04 05 10 12 14(05 08 0B) 16 18 52 60( 1B 0F 11) AA(01 02)))"); T("caps parse",c.Count==3&&c[0]==27);
  T("caps none",Inputs.FromCapabilities("junk 60(").Count==0);
  var e=new byte[128]; e[57]=0xFF; Encoding.ASCII.GetBytes("7ABC123\n").CopyTo(e,59); e[75]=0xFC; Encoding.ASCII.GetBytes("DELL U3223QE\n").CopyTo(e,77); var m=new Mon(); Edid.ParseEdid(e,m); T("edid",m.Serial=="7ABC123"&&m.Model=="DELL U3223QE");
  T("bare hotkey refused",Hotkeys.Parse("shift")==(Mods.Ctrl|Mods.Alt));
  T("wires",Wire.Join(Wire.Parse("A:15 | :17 | x"))=="A:15 | :17");
  var ml=new List<Mon>{new Mon{Serial=""},new Mon{Serial=""}}; var r=Layout.MatchSlots(ml,new List<Slot>{new Slot{Serial="A"},new Slot{Serial="B"}}); T("order fallback",r[0]==0&&r[1]==1);
  T("safe paths", ClipShare.SafeRelative("..\\x")==null && ClipShare.SafeRelative("a\\..\\b")==null && ClipShare.SafeRelative("C:\\x")==null && ClipShare.SafeRelative("\\x")==null && ClipShare.SafeRelative("a/b.txt")=="a\\b.txt" && ClipShare.SafeRelative("x:stream")==null);
  Codec(); TailT(); Upd(); Wake(); TrustT(); Signs(); New58(); New57(); SoundT(); More(); Console.WriteLine(bad==0?"All passed":bad+" failed"); return bad; }
  static unsafe void Codec(){ var rnd=new Random(3); bool ok=true; for(int t=0;t<4000&&ok;t++){ int st=rnd.Next(1,300),h=rnd.Next(1,40),w=rnd.Next(1,st+1),x=rnd.Next(0,st-w+1); var a=new uint[st*h]; int mode=rnd.Next(4); for(int i=0;i<a.Length;i++) a[i]=0xFF000000u|(uint)(mode==0?rnd.Next(1<<24):mode==1?7:mode==2?(rnd.Next(9)==0?rnd.Next(1<<24):(i>0?(int)(a[i-1]&0xFFFFFF):0)):(i>=st&&rnd.Next(9)!=0?(int)(a[i-st]&0xFFFFFF):rnd.Next(5)));
     var b=new uint[st*h]; var buf=new byte[Pixels.Bound(w,h)]; fixed(uint* p=a) fixed(uint* q=b){ int n=Pixels.Encode(p,st,x,0,w,h,buf); Pixels.Decode(buf,0,n,q,st,x,0,w,h); for(int r=0;r<h;r++) for(int c=0;c<w;c++) if(p[r*st+x+c]!=q[r*st+x+c]) ok=false; } }
   T("codec round trip x4000",ok);
   int crash=0; for(int t=0;t<20000;t++){ var j=new byte[rnd.Next(0,60)]; rnd.NextBytes(j); var o=new uint[64*8]; fixed(uint* q=o) try{ Pixels.Decode(j,0,j.Length,q,64,0,0,64,8);}catch(InvalidDataException){}catch{crash++;} } T("junk tiles rejected cleanly",crash==0);
   int W=3840,H=2160; var f=new uint[W*H]; for(int i=0;i<f.Length;i++) f[i]=0xFFFFFFFF; for(int y=20;y<H;y+=24) for(int k=0;k<14;k++) for(int xx=80;xx<2600;xx++) if(rnd.Next(4)==0&&y+k<H) f[(y+k)*W+xx]=0xFF202020; var bb=new byte[Pixels.Bound(W,32)]; long tot=0; var sw=System.Diagnostics.Stopwatch.StartNew(); fixed(uint* p=f) for(int y=0;y+32<=H;y+=32) tot+=Pixels.Encode(p,W,0,y,W,32,bb); Console.WriteLine("     full 4K text screen: "+tot/1024+" KB, "+sw.ElapsedMilliseconds+" ms");
   var cp=(uint[])f.Clone(); sw.Restart(); fixed(uint* p=f) fixed(uint* q=cp) Pixels.SameTile(p,q,W,0,0,W,H); Console.WriteLine("     4K compare: "+sw.ElapsedMilliseconds+" ms"); } 
  static void TailT(){
   Func<string,object> P=Json.Parse; object o=P("{\"a\":[1,2.5,-3e2,true,false,null,\"x\\u0041\\n\\\"\"],\"b\":{\"c\":\"d\"}}"); T("json",Json.List(o,"a").Count==7&&(string)Json.List(o,"a")[6]=="xA\n\"");
   int odd=0; var rn=new Random(5); string g="{\"a\":[1,{\"b\":\"c\"}],\"d\":true}"; for(int i=0;i<20000;i++){ var z=new StringBuilder(g); z[rn.Next(z.Length)]=(char)rn.Next(32,126); string q=z.ToString().Substring(0,rn.Next(1,z.Length)); try{P(q);}catch(StackOverflowException){odd++;}catch(Exception){} } T("json junk",odd==0);
  }
  static void More(){
   var r=Rule.Parse("time 22:00 weekdays | brightness 30"); var fri=new DateTime(2027,1,1,22,1,0); T("time rule",r!=null&&!r.Due(fri.AddMinutes(-2))&&r.Due(fri)&&!r.Due(fri.AddMinutes(1))&&!r.Due(fri.AddDays(1))&&r.Due(fri.AddDays(3))&&Rule.Parse(r.ToString()).ToString()==r.ToString());
   T("rule without days",Rule.Parse("time 00:05 | lock").Due(new DateTime(2027,1,2,0,5,30))&&Rule.Parse("time 0:5 | x").Due(fri)==false&&Rule.Parse("junk")==null&&Rule.Parse("app a.exe | lock").App=="a.exe");
   var sp=Spot.Parse("teams.exe | Work | 2"); T("spot",sp!=null&&sp.Slot==1&&sp.ToString()=="teams.exe | Work | 2"&&Spot.Parse("a|b")==null&&Spot.Parse("a|b|99")==null);
   var f=new Friend(); var mon9=new DateTime(2027,1,4,9,0,0); var sat=new DateTime(2027,1,2,9,0,0); bool a=f.Open(mon9,true)&&f.Whole; f.When='w'; a&=f.Open(mon9,false)&&!f.Open(sat,false)&&!f.Open(mon9.AddHours(9),false)&&!f.Whole; f.When='e'; a&=!f.Open(mon9,false)&&f.Open(sat,false); f.When='n'; a&=f.Open(sat,false)&&!f.Open(sat,true); f.When='a'; f.Until=mon9.ToUniversalTime().Ticks; a&=f.Open(mon9.AddMinutes(-1),true)&&!f.Open(mon9,true); T("access hours",a);
   T("phone: only home addresses",Phone.Near(IPAddress.Parse("192.168.1.9"))&&Phone.Near(IPAddress.Parse("100.101.1.1"))&&!Phone.Near(IPAddress.Parse("8.8.8.8"))&&!Phone.Near(IPAddress.Parse("172.32.0.1"))&&Phone.HostOk("192.168.1.5:47880")&&!Phone.HostOk("evil.com:47880"));
   T("phone: only safe commands",Engine.PhoneMay("layout 2")&&Engine.PhoneMay("LOCK all")&&!Engine.PhoneMay("off")&&!Engine.PhoneMay("restart")&&!Engine.PhoneMay("find")&&!Engine.PhoneMay(null));
   // Stacked monitors, with the upper one hidden because it's showing another PC.
   var l=new Layout(); l.Me="A"; l.Owners=new[]{"B","A"}; l.Rects=new[]{new Rectangle(0,0,1000,600)}; l.SlotOf=new[]{1}; l.Place=new[]{new Rectangle(100,-600,1000,600),new Rectangle(0,0,1000,600)}; int s; double x,y; bool up=l.Crosses(500,2,500,-3,out s,out x,out y); T("up to a hidden monitor",up&&s==0&&Math.Abs(x-.4)<.01&&y>.99&&!l.Crosses(2,300,-4,300,out s,out x,out y)&&!l.Crosses(50,2,50,-3,out s,out x,out y));
   T("file words",FileIndex.Match("Quarterly budget 2027.txt",new[]{"BUDGET","27"})&&!FileIndex.Match("a.txt",new[]{"b"}));
  }
  static void TrustT(){
   string a=Identity.Create(2048),b=Identity.Create(2048),pa=Identity.Public(a),pb=Identity.Public(b); byte[] m={1,2,3}; byte[] g=Identity.Sign(a,m);
   T("identity",Identity.Check(pa,m,g)&&!Identity.Check(pb,m,g)&&!Identity.Check(pa,new byte[]{1,2,4},g)&&!Identity.Check(a,m,g)&&pa.IndexOf("<D>")<0);
   T("short keys refused",!Identity.Check(Identity.Public(Identity.Create(1024)),m,Identity.Sign(Identity.Create(1024),m)));
   T("same six digits both ways",Identity.Compare(Identity.Id(pa),Identity.Id(pb))==Identity.Compare(Identity.Id(pb),Identity.Id(pa))&&Identity.Compare("x","y").Length==7);
   var p=Pair("AAAAABBBBBCCCCCDDDDD","AAAAABBBBBCCCCCDDDDD"); var q=Pair("AAAAABBBBBCCCCCDDDDD","AAAAABBBBBCCCCCDDDDD"); byte[] d=Trust.Claim(p[0].Binding,true),l=Trust.Claim(p[1].Binding,true);
   T("proof tied to one connection and one direction",SecureChannel.SameBytes(d,l)&&!SecureChannel.SameBytes(d,Trust.Claim(q[0].Binding,true))&&!SecureChannel.SameBytes(d,Trust.Claim(p[0].Binding,false)));
  }
  static void Signs(){
   string k=Identity.Create(3072),o=Identity.Create(3072),sha=new string('a',64); byte[] g=Identity.Sign(k,Signing.Statement("9.0.0",sha)); string pub=Identity.Public(k);
   T("release signature",Identity.Check(pub,Signing.Statement("9.0.0",sha),g)&&!Identity.Check(pub,Signing.Statement("9.0.1",sha),g)&&!Identity.Check(pub,Signing.Statement("9.0.0",new string('b',64)),g)&&!Identity.Check(Identity.Public(o),Signing.Statement("9.0.0",sha),g));
   string c=Config.NewPairingCode(),f=Signing.Backup(k,c); bool wrong=false,bent=false; try{Signing.Restore(f,Config.NewPairingCode());}catch(IOException){wrong=true;} try{Signing.Restore("hello",c);}catch(IOException){bent=true;}
   T("key backup",Signing.Restore(f,c.ToLower())==k&&wrong&&bent&&f.IndexOf("Modulus")<0);
  }
  static void New58(){
   T("names from a phone",Phone.Clean("../../evil.exe")=="_.._evil.exe"&&Phone.Clean("a<b>|c?.jpg")=="a_b__c_.jpg"&&Phone.Clean("con.txt")=="_con.txt"&&Phone.Clean("LPT1")=="_LPT1"&&Phone.Clean("  ")=="File"&&Phone.Clean("COMPANY.pdf")=="COMPANY.pdf"&&Phone.Clean(new string('x',400)+".jpeg").Length<=120&&Phone.Clean(new string('x',400)+".jpeg").EndsWith(".jpeg"));
   var l=new Layout(); l.Me="A"; l.Owners=new[]{"A","B"}; l.SlotOf=new[]{0,1}; l.Rects=new[]{new System.Drawing.Rectangle(0,0,1920,1080),new System.Drawing.Rectangle(1920,0,1920,1080)}; bool a=l.Toward(0,9,1)==1&&l.Toward(0,-9,0)==-1&&l.Toward(1,-9,2)==0&&l.Toward(0,1,9)==-1&&l.Toward(0,0,0)==-1&&l.Toward(5,1,0)==-1;
   l.Place=new[]{new System.Drawing.Rectangle(0,0,3840,2160),new System.Drawing.Rectangle(0,2160,3840,2160)}; a&=l.Toward(0,1,9)==1&&l.Toward(1,0,-9)==0&&l.Toward(0,9,1)==-1; T("which screen a throw lands on",a);
   l.Place=new System.Drawing.Rectangle[0]; l.Rects=new[]{new System.Drawing.Rectangle(0,0,1920,1080)}; l.SlotOf=new[]{0}; T("a throw to a screen Windows has dropped",l.Toward(0,9,0)==1&&l.Toward(0,-9,0)==-1);
  }
  static void New57(){
   var a=new Config(); a.Name="A"; string id=new string('a',64); var f=new Friend(); f.Name="Work"; f.Calls=true; a.Friends[id]=f; a.Scenes[2]="Work"; a.Kept[2]="40,55"; a.TestVersions=true; a.SkipVersion="9.1.0"; string dir=Config.Dir; Config.Dir=Path.Combine(Path.GetTempPath(),"c57"+Guid.NewGuid().ToString("N")); try { a.Save(); var b=Config.Load(); Friend g; T("5.7 settings survive",b.Friends.TryGetValue(id,out g)&&g.Calls&&!g.Mute&&b.Kept.Count==1&&b.Kept[2]=="40,55"&&b.TestVersions&&b.SkipVersion=="9.1.0"); } finally { try{Directory.Delete(Config.Dir,true);}catch{} Config.Dir=dir; }
   T("a phone can mute, not unmute",Engine.PhoneMay("mute")&&!Engine.PhoneMay("unmute")&&!Engine.PhoneMay("undo")&&!Engine.PhoneMay("keep 1"));
  }
  static void SoundT(){
   var x=new Sound(null); double err=0,pow=0; int n=0; for(int t=0;t<100;t++){ var s=new short[Sound.Step*2]; for(int i=0;i<Sound.Step;i++){ double w=(t*Sound.Step+i)/(double)Sound.Rate; s[i*2]=(short)(9000*Math.Sin(w*2*Math.PI*440)); s[i*2+1]=(short)(6000*Math.Sin(w*2*Math.PI*3000)); } byte[] b=x.Squeeze(s); short[] r=Sound.Expand(b); n=b.Length; if(r.Length!=s.Length){err=1e9;break;} if(t>2) for(int i=0;i<s.Length;i++){ double e=s[i]-r[i]; err+=e*e; pow+=(double)s[i]*s[i]; } }
   double db=10*Math.Log10(pow/err); T("sound squeezed to "+n+" of "+Sound.Step*4+" bytes, "+db.ToString("0")+" dB clean",db>20&&n<Sound.Step*4/3);
   int crash=0; var rn=new Random(9); for(int i=0;i<5000;i++){ var j=new byte[rn.Next(0,200)]; rn.NextBytes(j); try{Sound.Expand(j);}catch{crash++;} } T("junk sound",crash==0);
  }
  static void Wake(){
   var m=Engine.MagicPacket("001122AABBCC"); T("wake packet",m.Length==102&&m[0]==255&&m[5]==255&&m[6]==0&&m[8]==0x22&&m[101]==0xCC&&Engine.MagicPacket("zz")==null&&Engine.MagicPacket("00112233445G")==null);
   Console.WriteLine("     this PC's cards: "+Engine.MyMacs().Split(',').Length+", "+(Engine.MyMacs()!=""));
   using(var u=new UdpClient(new IPEndPoint(IPAddress.Any,9))){ u.Client.ReceiveTimeout=3000; Engine.Magic("001122AABBCC"); bool got=false; try{ var from=new IPEndPoint(IPAddress.Any,0); got=SecureChannel.SameBytes(u.Receive(ref from),m); }catch(SocketException){} T("wake packet goes out on the network",got||Environment.OSVersion.Platform==PlatformID.Unix); }
  }
  static void Upd(){
   T("versions",Updater.Number("v4.1.0")>Updater.Number("4.0.9")&&Updater.Number("v5")==new Version(5,0,0)&&Updater.Number("nightly")==null&&Updater.Number("v4.10")>Updater.Number("4.9.9"));
   string d=Path.Combine(Path.GetTempPath(),"upd"+Guid.NewGuid().ToString("N")); Directory.CreateDirectory(d); File.WriteAllText(d+"/DeskFlip.exe","old"); File.WriteAllText(d+"/DeskFlipHand.exe","oldh");
   var g=new Dictionary<string,byte[]>{{"DeskFlip.exe",new byte[]{1}},{"DeskFlipHand.exe",new byte[]{2}}}; Updater.Swap(d,g); T("swap",File.ReadAllBytes(d+"/DeskFlip.exe")[0]==1&&File.ReadAllText(d+"/DeskFlip.exe.old")=="old"&&!File.Exists(d+"/DeskFlip.exe.new"));
   Updater.Swap(d,g); T("swap again",File.ReadAllBytes(d+"/DeskFlipHand.exe")[0]==2);
   Directory.CreateDirectory(d+"/DeskFlipHand.exe.old2"); File.Delete(d+"/DeskFlipHand.exe.old"); Directory.CreateDirectory(d+"/DeskFlipHand.exe.old"); File.WriteAllText(d+"/DeskFlipHand.exe.old/x","x"); File.WriteAllText(d+"/DeskFlip.exe","keep"); bool threw=false; try{Updater.Swap(d,g);}catch{threw=true;} T("failed swap puts it back",threw&&File.ReadAllText(d+"/DeskFlip.exe")=="keep"&&File.Exists(d+"/DeskFlipHand.exe"));
   Directory.Delete(d,true);
  }
} }