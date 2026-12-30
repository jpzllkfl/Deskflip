// A stand-in for Teams: a window with no frame, whose title bar is drawn by a web page.
using System; using System.Drawing; using System.IO; using System.Windows.Forms; using Microsoft.Web.WebView2.WinForms;
class WebApp : Form
{
    [STAThread] static void Main(string[] a)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        var f = new WebApp { Text = "WebApp", StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(150, 120, 700, 450) }; var w = new WebView2 { Dock = DockStyle.Fill }; f.Controls.Add(w);
        f.Shown += async (s, e) =>
        {
            await w.EnsureCoreWebView2Async(null); w.CoreWebView2.Settings.IsNonClientRegionSupportEnabled = true;
            w.NavigationCompleted += async (x, y) => { await System.Threading.Tasks.Task.Delay(2500); File.WriteAllText(a[0], f.Handle.ToInt64().ToString()); };
            w.NavigateToString("<body style='margin:0;background:#eee'><div style='app-region:drag;height:48px;background:#446'><button style='app-region:no-drag;margin:8px 300px'>Search</button><button style='app-region:no-drag;position:absolute;right:0;top:0;width:46px;height:34px'>&#10005;</button></div><textarea style='width:90%;height:200px'></textarea></body>");
        };
        Application.Run(f);
    }
    protected override void WndProc(ref Message m) { if (m.Msg == 0x83 && m.WParam != IntPtr.Zero) { m.Result = IntPtr.Zero; return; } base.WndProc(ref m); }
}
