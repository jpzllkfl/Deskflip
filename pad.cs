using System;using System.IO;using System.Runtime.InteropServices;using System.Threading;using Microsoft.Win32.SafeHandles;
class Pad{
[DllImport("setupapi.dll",SetLastError=true)]static extern IntPtr SetupDiGetClassDevs(ref Guid g,IntPtr e,IntPtr h,int f);
[StructLayout(LayoutKind.Sequential)]struct IF{public int cb;public Guid g;public int f;public IntPtr r;}
[DllImport("setupapi.dll",SetLastError=true)]static extern bool SetupDiEnumDeviceInterfaces(IntPtr s,IntPtr d,ref Guid g,int i,ref IF o);
[DllImport("setupapi.dll",SetLastError=true,CharSet=CharSet.Unicode)]static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr s,ref IF i,IntPtr b,int n,out int need,IntPtr d);
[DllImport("kernel32.dll",SetLastError=true,CharSet=CharSet.Unicode)]static extern SafeFileHandle CreateFile(string n,uint a,int s,IntPtr sa,int c,int f,IntPtr t);
[DllImport("kernel32.dll",SetLastError=true)]static extern bool DeviceIoControl(SafeFileHandle h,uint c,byte[] i,int ni,byte[] o,int no,out int r,IntPtr ov);
[StructLayout(LayoutKind.Sequential)]struct XS{public uint p;public ushort b;public byte lt,rt;public short lx,ly,rx,ry;}
[DllImport("xinput1_4.dll")]static extern int XInputGetState(int i,out XS s);
static uint C(int n,int a){return (uint)(0x2a<<16|a<<14|(0x801+n)<<2);}
static byte[] P(params object[] a){MemoryStream m=new MemoryStream();BinaryWriter w=new BinaryWriter(m);foreach(object o in a){if(o is int)w.Write((int)o);else if(o is short)w.Write((short)o);else w.Write((ushort)o);}byte[] b=m.ToArray();BitConverter.GetBytes(b.Length).CopyTo(b,0);return b;}
static bool Io(SafeFileHandle h,uint c,byte[] b,string n){int r;bool ok=DeviceIoControl(h,c,b,b.Length,b,b.Length,out r,IntPtr.Zero);Console.WriteLine(n+" "+ok+" "+(ok?0:Marshal.GetLastWin32Error()));return ok;}
static void Main(){Guid g=new Guid("96E42B22-F5E9-42F8-B043-ED0F932F014F");IntPtr s=SetupDiGetClassDevs(ref g,IntPtr.Zero,IntPtr.Zero,0x12);IF i=new IF();i.cb=Marshal.SizeOf(i);if(!SetupDiEnumDeviceInterfaces(s,IntPtr.Zero,ref g,0,ref i)){Console.WriteLine("no bus "+Marshal.GetLastWin32Error());return;}
int n;SetupDiGetDeviceInterfaceDetail(s,ref i,IntPtr.Zero,0,out n,IntPtr.Zero);IntPtr b=Marshal.AllocHGlobal(n);Marshal.WriteInt32(b,8);SetupDiGetDeviceInterfaceDetail(s,ref i,b,n,out n,IntPtr.Zero);string path=Marshal.PtrToStringUni((IntPtr)((long)b+4));Console.WriteLine(path);
SafeFileHandle h=CreateFile(path,0xC0000000,3,IntPtr.Zero,3,0,IntPtr.Zero);Io(h,C(2,2),P(0,1),"version");Io(h,C(0,2),P(0,1,0,(ushort)0x45E,(ushort)0x28E),"plug");Io(h,C(4,2),P(0,1),"ready");Thread.Sleep(3000);
for(int k=0;k<5;k++){Io(h,C(0x201,2),P(0,1,(ushort)0x1000,(ushort)0x80FF,(short)12345,(short)-12345,(short)77,(short)-32768),"report");Thread.Sleep(300);}
for(int k=0;k<4;k++){XS x;int e=XInputGetState(k,out x);Console.WriteLine("xinput "+k+" "+e+" buttons "+x.b.ToString("X")+" lt "+x.lt+" rt "+x.rt+" "+x.lx+" "+x.ly+" "+x.rx+" "+x.ry);}
Io(h,C(1,2),P(0,1),"unplug");}}
