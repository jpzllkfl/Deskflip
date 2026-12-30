// Small cards in the corner for things that are going on: who's using this PC, and files on the move.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DeskFlip
{
    class Pill { public string Key, Title, Detail, Button; public float Done = -1; public Action Do; public string Pc; public int Tick; }

    // A line of light round the screen you've just arrived on, in that PC's colour.
    class GlowForm : Form
    {
        readonly System.Windows.Forms.Timer t = new System.Windows.Forms.Timer(); readonly int born = Environment.TickCount;
        public GlowForm(Rectangle r, Color c)
        {
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; AutoScaleMode = AutoScaleMode.None; Bounds = r; BackColor = c; Opacity = .9; int w = Math.Max(4, r.Height / 220); Region g = new Region(new Rectangle(0, 0, r.Width, r.Height)); g.Exclude(new Rectangle(w, w, r.Width - 2 * w, r.Height - 2 * w)); Region = g;
            t.Interval = 25; t.Tick += delegate { int a = unchecked(Environment.TickCount - born); if (a > 750) { t.Dispose(); Close(); Dispose(); } else if (a > 300) Opacity = .9 * (750 - a) / 450.0; }; t.Start();
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams { get { CreateParams c = base.CreateParams; c.ExStyle |= 0x08000000 | 0x80 | 0x20 | 0x8; return c; } }
    }

    class Pills : Canvas
    {
        const float PW = 336, PH = 74; readonly Engine eng; readonly List<Pill> list = new List<Pill>();
        [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr h, uint a);
        public Pills(Engine e) : base(336, 74)
        {
            eng = e; Text = "DeskFlip status"; FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; BackColor = Theme.Side;
            // For the person at this PC, not in the picture another PC gets.
            try { SetWindowDisplayAffinity(Handle, 0x11); } catch { }
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams { get { CreateParams c = base.CreateParams; c.ExStyle |= 0x08000000 | 0x80 | 0x8; return c; } }
        public void Put(Pill p) { int i = list.FindIndex(delegate(Pill x) { return x.Key == p.Key; }); p.Tick = Environment.TickCount; if (i < 0) list.Add(p); else list[i] = p; Fit(); }
        public void Drop(string key) { if (list.RemoveAll(delegate(Pill x) { return x.Key == key; }) > 0) Fit(); }
        void Fit()
        {
            if (list.Count == 0) { Hide(); return; }
            Rectangle[] mine = eng.CurrentLayout.MyRects(); Rectangle s = mine.Length > 0 ? mine[0] : Screen.PrimaryScreen.Bounds; s = Screen.FromRectangle(s).WorkingArea; W = PW; H = PH * list.Count; Size z = new Size((int)(W * K), (int)(H * K));
            Rectangle b = new Rectangle(s.Right - z.Width - (int)(16 * K), s.Bottom - z.Height - (int)(16 * K), z.Width, z.Height); if (Bounds != b) { Bounds = b; Region = null; Theme.Float(this, 14 * K); }
            if (!Visible) { Show(); Native.SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x13); } Invalidate();
        }
        protected override void Paint_()
        {
            for (int i = 0; i < list.Count; i++)
            {
                Pill p = list[i]; float y = i * PH; if (i > 0) Rule(18, y, W - 18); Color c = Theme.Pc(p.Pc); Box(R(16, y + 18, 38, 38), Theme.Mix(Theme.Side, c, .22), 11); Glyph(p.Done >= 0 ? "files" : "pc", 26, y + 28, 18, c);
                float bw = p.Button == null ? 0 : Measure(p.Button, 13.5f, true) + 26; Text_(p.Title, R(68, y + 13, W - 84 - bw, 22), 14, Theme.Text, true); Text_(p.Detail, R(68, y + 33, W - 84 - bw, 20), 12.5f, Theme.Muted);
                if (p.Done >= 0) { Box(R(68, y + 57, W - 84 - bw, 4), Theme.Raised, 2); float w = (W - 84 - bw) * To("p" + p.Key, Math.Max(.01f, Math.Min(1, p.Done))); Box(R(68, y + 57, Math.Max(4, w), 4), c, 2); }
                if (p.Button != null) { Action a = p.Do; Button(p.Button, R(W - 14 - bw, y + 20, bw, 34), a, false, true, "b" + p.Key); }
            }
        }
    }
}
