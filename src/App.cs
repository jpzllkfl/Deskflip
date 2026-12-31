// Tray icon, first-run setup, on-screen label, monitor check, install and uninstall.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;


namespace DeskFlip
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            Native.MakeDpiAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string a = args.Length > 0 ? args[0].ToLowerInvariant() : "";
            if (a == "/hand" && args.Length > 1) { try { return HandForm.Main_(args[1]); } catch { return 1; } }
            int? sec = Secure.Run(args); if (sec != null) return sec.Value;
            if (a == "/do") return Engine.Ask(string.Join(" ", args, 1, args.Length - 1));
            if (a == "/signing") { Application.Run(new SigningForm()); return 0; }
            if (a == "/install") return Setup.Install();
            if (a == "/uninstall") return Setup.Uninstall();
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e) 
            {
                // Whoever is typing on another PC would be left without a keyboard. Let go of everything and come straight back, unless it keeps happening.
                Log.Write("Crash: " + e.ExceptionObject); Thread let = new Thread(delegate() { try { Injector.ReleaseAll(); if (Tray.LetGo != null) Tray.LetGo(); } catch { } }); let.IsBackground = true; let.Start(); let.Join(1500);
                if ((DateTime.Now - Process.GetCurrentProcess().StartTime).TotalSeconds > 45) try { Process.Start(Application.ExecutablePath, "/restart"); Log.Write("Starting again"); } catch (Exception x) { Log.Write("Starting again: " + x.Message); }
                Process.GetCurrentProcess().Kill();
            };
            Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e) { Log.Write("UI: " + e.Exception); };

            bool first;
            Mutex m = new Mutex(true, "Local\\DeskFlip", out first);
            // A restart overlaps the old copy for a moment.
            if (!first) { try { first = m.WaitOne(a == "/restart" ? 5000 : 0); } catch (AbandonedMutexException) { first = true; } }
            if (!first) { MessageBox.Show("DeskFlip is already running. Look for it near the clock.", "DeskFlip"); return 0; }

            IMonitorControl mons = MakeMonitors();
            Config cfg = Config.Exists ? Config.Load() : null;
            if (cfg == null || cfg.PairingCode == "" || cfg.Name == "")
            {
                using (SetupForm f = new SetupForm(cfg))
                {
                    if (f.ShowDialog() != DialogResult.OK) return 0;
                    cfg = f.Result;
                }
            }
            Tray t;
            try { t = new Tray(cfg, mons); }
            catch (System.Net.Sockets.SocketException e)
            {
                Log.Write("Start: " + e.Message);
                MessageBox.Show("Port " + cfg.Port + " is in use by another program. Change \"port\" in\n" + Config.FilePath + "\non every PC.", "DeskFlip");
                return 1;
            }
            Application.Run(t);
            GC.KeepAlive(m);
            return 0;
        }

        public static IMonitorControl MakeMonitors()
        {
#if SIM
            return new SimMonitors();
#else
            return new DdcMonitors();
#endif
        }
    }

    static class Setup
    {
        const string Task = "DeskFlip";

        static int Run(string exe, string args)
        {
            ProcessStartInfo i = new ProcessStartInfo(exe, args);
            i.UseShellExecute = false; i.CreateNoWindow = true;
            using (Process p = Process.Start(i)) { p.WaitForExit(20000); return p.HasExited ? p.ExitCode : -1; }
        }

        public static int Install()
        {
            string exe = Application.ExecutablePath;
            Run("netsh", "advfirewall firewall delete rule name=\"DeskFlip\"");
            int fw = Run("netsh", "advfirewall firewall add rule name=\"DeskFlip\" dir=in action=allow program=\"" + exe + "\" remoteip=localsubnet,100.64.0.0/10 enable=yes");
            // Task Scheduler rather than a Run key, so it can control admin windows without a UAC prompt at sign-in.
            string xml = "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n" +
                "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">" +
                "<Triggers><LogonTrigger><Enabled>true</Enabled></LogonTrigger></Triggers>" +
                "<Principals><Principal id=\"A\"><GroupId>S-1-5-32-545</GroupId><RunLevel>HighestAvailable</RunLevel></Principal></Principals>" +
                "<Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>" +
                "<StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><AllowStartOnDemand>true</AllowStartOnDemand><ExecutionTimeLimit>PT0S</ExecutionTimeLimit><Priority>4</Priority></Settings>" +
                "<Actions Context=\"A\"><Exec><Command>" + System.Security.SecurityElement.Escape(exe) + "</Command></Exec></Actions></Task>";
            string tmp = Path.GetTempFileName();
            File.WriteAllText(tmp, xml, Encoding.Unicode);
            int ts = Run("schtasks", "/Create /TN " + Task + " /XML \"" + tmp + "\" /F");
            File.Delete(tmp);
            return fw != 0 ? 2 : ts != 0 ? 3 : 0;
        }

        public static int Uninstall()
        {
            Stage.Unregister();
            if (Secure.Installed) Secure.Disable(); Config.GiveBack();
            Run("netsh", "advfirewall firewall delete rule name=\"DeskFlip\"");
            return Run("schtasks", "/Delete /TN " + Task + " /F");
        }
    }

    class Tray : ApplicationContext
    {
        readonly Config cfg; readonly Engine eng;
        readonly NotifyIcon icon = new NotifyIcon();
        readonly ContextMenuStrip menu = new ContextMenuStrip();
        readonly HotWindow win;
        readonly List<HudForm> huds = new List<HudForm>();
        readonly Icon on, off; Dock dock; bool first;
        public Updater Updates; public static Icon Mark; Pills pills; public Phone Phone; System.Threading.Timer gear; HistoryForm history; NoticesForm notes; FindForm find;
        MainWindow main; DeskView deskView;
        public static Action LetGo;      // hang up, in a crash
        public Icon AppIcon { get { return on; } }

        class HotWindow : Form
        {
            public Action<int> Pressed; public Action<bool> Sleep, Dark;
            [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr RegisterPowerSettingNotification(IntPtr h, ref Guid g, int flags);
            static Guid display = new Guid("6fe69556-704a-47a0-8f24-c28d936fda47");
            public void WatchPower() { try { RegisterPowerSettingNotification(Handle, ref display, 0); } catch { } }
            protected override void WndProc(ref Message m) { if (m.Msg == 0x312 && Pressed != null) Pressed((int)m.WParam);
                if (m.Msg == 0x218)
                {
                    int w = (int)m.WParam; if (w == 4 && Sleep != null) Sleep(true); else if (w == 0x12 && Sleep != null) Sleep(false);
                    else if (w == 0x8013 && Dark != null && (Guid)System.Runtime.InteropServices.Marshal.PtrToStructure(m.LParam, typeof(Guid)) == display) Dark(System.Runtime.InteropServices.Marshal.ReadByte(m.LParam, 20) == 0);
                }
                base.WndProc(ref m); }
        }

        public Tray(Config c, IMonitorControl mons)
        {
            cfg = c;
            win = new HotWindow(); IntPtr h = win.Handle;   // hidden window for hotkeys and thread hops
            on = Draw(true); off = Draw(false); Mark = on; first = cfg.Tips;
            eng = new Engine(cfg, mons); LetGo = eng.Net.Stop;
            eng.ShowHud = delegate(string t, string d, bool w) { UI(delegate { try { ShowHud(t, d, w); } catch (Exception e) { Log.Write("Label: " + e.Message); } }); };
            eng.PeersChanged = delegate { UI(Status); };
            eng.Clip = new ClipShare(eng);
            eng.Windows = new WindowShare(eng);
            eng.Portals = new PortalHost(eng, UI);
            eng.Desk = new Desk(eng);
            eng.Hands = new Hands(eng); eng.Links = new Links(eng); Updates = new Updater(eng, this); eng.UpdateAsked = Updates.Asked; Updates.Changed += delegate { UI(delegate { if (main != null) main.Changed(); }); };
            eng.ShowPicker = delegate { UI(OpenDesk); };
            eng.TwoKeyboards = delegate { UI(delegate { Open(0); }); };
            eng.Claimed = delegate { UI(delegate { if (!cfg.KeyboardHere) return; cfg.KeyboardHere = false; cfg.Save(); Restart(); }); };
            eng.SendWindowHere = delegate { UI(delegate { if (eng.Portals.SendHome()) return; string r = eng.Windows.SendActive(); if (r != "") ShowHud("Windows", r, false); }); };

            if (cfg.Wires.Count == 0) Log.Write("Learn: " + eng.LearnInputsNow());
            pills = new Pills(eng); eng.Sound = new Sound(eng); eng.ShowPill = delegate(Pill p) { UI(delegate { pills.Put(p); }); }; eng.DropPill = delegate(string k) { UI(delegate { pills.Drop(k); }); };
            eng.Trust.Ask = delegate(Peer p) { UI(delegate { new AskForm(eng, p).Show(); }); }; eng.Trust.Notice = delegate(string t, string d) { eng.Hud(t, d, false); }; eng.Trust.Changed = delegate { UI(delegate { if (main != null) main.Changed(); }); };
            Secure.Current = cfg; Config.Saved = Secure.Keep; Later.Do(delegate { Secure.Keep(cfg); });
            Phone = new Phone(eng); Phone.Changed = delegate { UI(delegate { if (main != null) main.Changed(); }); }; Phone.Set(cfg.PhoneOn);
            eng.Glow = delegate { if (cfg.Glow) UI(delegate { Native.POINT q; Native.GetCursorPos(out q); Layout l = eng.CurrentLayout; int i = l.IndexAt(q.X, q.Y); if (i >= 0) new GlowForm(l.Rects[i], Theme.Pc(cfg.Name)).Show(); }); };
            // What the others may as well not try. The cable can be installed at any time, so look now and then.
            eng.Set(PcState.Parts, true);
            gear = new System.Threading.Timer(delegate { try { eng.Set(PcState.Cable, Sound.HasCable); } catch { } eng.Set(PcState.Cam, Stage.Supported && Stage.Built); eng.Set(PcState.Tells, true); }, null, 0, 20000);
            eng.Pads = new Pads(eng); eng.Webcam = new Webcam(eng); eng.WatchToasts(); eng.ShowNotices = delegate { UI(delegate { if (notes == null) notes = new NoticesForm(eng); notes.Open(); }); };
            eng.ShowHistory = delegate { UI(delegate { if (!cfg.History) { ShowHud("Clipboard history is off", "Turn it on in Settings.", false); return; } if (history == null) history = new HistoryForm(eng); history.Open(); }); };
            eng.ShowFind = delegate { UI(delegate { if (find == null) find = new FindForm(eng); find.Open(); }); };
            Later.Do(delegate { if (Projector.Works()) eng.Set(PcState.Video, true); });
            eng.Start();
            eng.Clip.Listen();
            win.Sleep = delegate(bool s) { if (s) eng.GoingToSleep(); else Later.Do(delegate { eng.WokeUp(); }); };
            win.Dark = delegate(bool d) { eng.Set(PcState.Dark, d); }; win.WatchPower();
            SystemEvents.SessionSwitch += delegate(object s, SessionSwitchEventArgs e) { if (e.Reason == SessionSwitchReason.SessionLock) eng.Set(PcState.Locked, true); else if (e.Reason == SessionSwitchReason.SessionUnlock) eng.Set(PcState.Locked, false); };
            Secure.Changed += delegate { eng.Set(PcState.CanUnlock, Secure.Ready); eng.Set(PcState.Guarded, Secure.On); UI(delegate { if (main != null) main.Changed(); }); }; Secure.Start();

            Mods m = Hotkeys.Parse(cfg.Hotkey);
            if (cfg.KeyboardHere && cfg.ShareInput) { eng.InputHook = new Hook(eng, m); eng.InputHook.Start(); }
            else
            {
                int failed = 0;
                for (int i = 0; i < 10 + Hotkeys.Extra.Length; i++)
                    if (!Native.RegisterHotKey(h, i, (uint)m | 0x4000, i == 0 ? 0x24u : i < 10 ? (uint)(0x30 + i) : Hotkeys.Extra[i - 10])) failed++;
                if (failed > 0) Log.Write(failed + " hotkeys are taken by another program");
                win.Pressed = eng.Do;
            }
            main = new MainWindow(eng, this); deskView = new DeskView(eng, this); dock = new Dock(eng, this); Updates.Start(Environment.CommandLine.EndsWith("/update"));
            icon.Icon = off; icon.Text = "DeskFlip"; icon.ContextMenuStrip = menu; icon.Visible = true;
            icon.MouseClick += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) OpenDesk(); };
            menu.Renderer = new DarkMenu(); menu.ShowImageMargin = false; menu.BackColor = Theme.Panel;
            menu.Opening += delegate { Build(); }; Build();
            SystemEvents.DisplaySettingsChanged += delegate { Later.Do(delegate { eng.DisplaysChanged(); }); };
            Status();
            if (cfg.Wires.Count == 0) ShowHud("Your monitors didn't answer", "Turn on DDC/CI in their menus, then open DeskFlip near the clock.", true);
            else if (!first) ShowHud("DeskFlip is on", "Your PCs are at the top edge of the screen", false);
            if (first && cfg.ShareWindows) { System.Windows.Forms.Timer w = new System.Windows.Forms.Timer(); w.Interval = 2500; w.Tick += delegate { w.Dispose(); if (eng.CurrentLayout.OwnAny || eng.CurrentLayout.Owners.Length == 0) deskView.Open(); }; w.Start(); }
            Log.Write("Started " + Application.ProductVersion + " as " + cfg.Name + (cfg.KeyboardHere ? " (keyboard PC)" : "") + ", inputs " + Wire.Join(cfg.Wires));
        }

        public void Say(string t, string d) { ShowHud(t, d, true); }
        public void RestartSoon() { UI(delegate { ShowHud("DeskFlip is updating", "Back in a moment", false); System.Windows.Forms.Timer w = new System.Windows.Forms.Timer(); w.Interval = 900; w.Tick += delegate { w.Dispose(); Restart(); }; w.Start(); }); }
        void UI(Action a) { try { win.BeginInvoke(a); } catch { } }
        void Open(int page) { main.Open(page); }
        public void OpenMain() { Open(0); }
        public void OpenDesk() { if (cfg.ShareWindows) deskView.Toggle(); else Open(0); }

        void Status()
        {
            int n = eng.Net.All().Count;
            icon.Icon = n > 0 ? on : off;
            string s = "DeskFlip: " + (n == 0 ? "no other PCs" : n + " PC" + (n == 1 ? "" : "s") + " connected") + ", keyboard on " + eng.Focus;
            icon.Text = s.Length > 63 ? s.Substring(0, 63) : s;
            if (main != null) main.Changed();
        }

        void ShowHud(string t, string d, bool w)
        {
            foreach (HudForm f in huds.ToArray()) f.Close();
            huds.Clear();
            List<string> all = eng.PCs(); all.AddRange(cfg.KnownPeers.Keys); foreach (Peer p in eng.Net.All()) all.Add(p.Name); Theme.Know(all);
            foreach (Rectangle r in eng.CurrentLayout.MyRects())
            {
                HudForm f = new HudForm(r, t, d, w, eng.CurrentLayout.Owners);
                f.FormClosed += delegate { huds.Remove(f); f.Dispose(); };
                huds.Add(f); f.Show();
            }
        }

        void Add(string s, Action a)
        {
            ToolStripMenuItem i = new ToolStripMenuItem(s); i.Padding = new Padding(4, 5, 4, 5);
            i.Click += delegate { a(); }; menu.Items.Add(i);
        }

        void Build()
        {
            menu.Items.Clear();
            foreach (KeyValuePair<int, string> s in eng.SceneList()) { int n = s.Key; Add(n + "   " + s.Value.Replace(" | ", " + "), delegate { eng.Do(n); }); }
            menu.Items.Add(new ToolStripSeparator());
            Add("Desk view", OpenDesk);
            Add("Find anything", delegate { eng.ShowFind(); });
            Add("Clipboard history", delegate { eng.ShowHistory(); });
            Add("Notifications", delegate { eng.ShowNotices(); });
            Add("Settings", delegate { Open(0); });
            Add("Bring all screens to " + cfg.Name, eng.BringHere);
            Add("Report a problem", eng.Report);
            Add("Quit", Quit);
        }

        // Settles which PC has the keyboard. Every PC involved restarts DeskFlip by itself.
        public void KeyboardIsHere(bool here)
        {
            if (here)
            {
                foreach (KeyValuePair<int, string> s in eng.SceneList()) lock (cfg.Scenes) if (!cfg.Scenes.ContainsKey(s.Key)) cfg.Scenes[s.Key] = s.Value;
                eng.ClaimKeyboard();
            }
            cfg.KeyboardHere = here; cfg.Save(); Restart();
        }
        public void OpenSettings() { cfg.Save(); Process.Start("notepad.exe", "\"" + Config.FilePath + "\""); }
        public void OpenJournal() { if (!File.Exists(Journal.FilePath)) Journal.Write("Nothing yet"); Process.Start("notepad.exe", "\"" + Journal.FilePath + "\""); }
        public void OpenLog() { Process.Start("notepad.exe", "\"" + Log.FilePath + "\""); }
        public void Restart() { Process.Start(Application.ExecutablePath, "/restart"); Quit(); }
        public void Quit() { icon.Visible = false; Updates.Stop(); Secure.Stop(); eng.Sound.Stop(); eng.Pads.Stop(); eng.Webcam.Stop(); eng.Hands.Stop(); eng.Windows.Stop(); Thread.Sleep(60); eng.Net.Stop(); Injector.ReleaseAll(); ExitThread(); }

        static Icon Draw(bool live)
        {
            using (Bitmap b = new Bitmap(32, 32))
            {
                using (Graphics g = Graphics.FromImage(b))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    Color x = live ? Color.FromArgb(98, 160, 245) : Color.FromArgb(150, 156, 168), y = live ? Color.FromArgb(236, 158, 84) : x;
                    using (SolidBrush s = new SolidBrush(x)) using (GraphicsPath p = Theme.Round(new RectangleF(1, 7, 14, 18), 3)) g.FillPath(s, p);
                    using (SolidBrush s = new SolidBrush(y)) using (GraphicsPath p = Theme.Round(new RectangleF(17, 7, 14, 18), 3)) g.FillPath(s, p);
                }
                return Icon.FromHandle(b.GetHicon());
            }
        }
    }
}
