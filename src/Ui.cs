using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

static class Style
{
    public static readonly Color Back = Color.FromArgb(6, 6, 6), Text = Color.FromArgb(245, 245, 245), Dim = Color.FromArgb(155, 155, 155), Line = Color.FromArgb(70, 70, 70);
    public static readonly float Dpi = GetDpi();
    static float GetDpi() { using (var g = Graphics.FromHwnd(IntPtr.Zero)) return g.DpiX / 96f; }
    public static int Px(float v) { return (int)Math.Round(v * Dpi); }
    public static Font Font(float px, bool bold) { return new Font(bold ? "Bahnschrift SemiBold" : "Bahnschrift", px * Dpi, FontStyle.Regular, GraphicsUnit.Pixel); }
    public static void Smooth(Graphics g) { g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit; }
    public static void Dwm(IntPtr window, int attribute, int value) { DwmSetWindowAttribute(window, attribute, ref value, 4); }
    public static bool Animations { get { bool on; return !SystemParametersInfo(0x1042, 0, out on, 0) || on; } }
    public static void Switch(Graphics g, RectangleF r, bool on, Color back)
    {
        using (var path = new GraphicsPath())
        {
            path.AddArc(r.X, r.Y, r.Height, r.Height, 90, 180);
            path.AddArc(r.Right - r.Height, r.Y, r.Height, r.Height, 270, 180);
            path.CloseFigure();
            using (var b = new SolidBrush(on ? Text : back)) g.FillPath(b, path);
            using (var pen = new Pen(on ? Text : Dim)) g.DrawPath(pen, path);
            float gap = r.Height / 6, d = r.Height - 2 * gap;
            using (var b = new SolidBrush(on ? Back : Dim)) g.FillEllipse(b, on ? r.Right - d - gap : r.X + gap, r.Y + gap, d, d);
        }
    }
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint action, uint param, out bool value, uint flags);
}

class Pill : Button
{
    readonly bool main;
    bool hot;
    public Pill(string text, bool main, Action click)
    {
        this.main = main; Font = Style.Font(15, true); BackColor = Style.Back;
        Cursor = Cursors.Hand;
        Click += delegate { click(); };
        SetText(text);
    }
    public void SetText(string text) { Text = text; Size = new Size(TextRenderer.MeasureText(text, Font).Width + Style.Px(40), Style.Px(44)); Invalidate(); }
    protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hot = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Style.Back);
        Style.Smooth(g);
        float p = Style.Px(3), h = Height - 2 * p - 1;
        using (var path = new GraphicsPath())
        {
            path.AddArc(p, p, h, h, 90, 180);
            path.AddArc(Width - p - h - 1, p, h, h, 270, 180);
            path.CloseFigure();
            Color fill = main ? (hot ? Color.FromArgb(215, 215, 215) : Style.Text) : (hot ? Color.FromArgb(32, 32, 32) : Style.Back);
            using (var b = new SolidBrush(fill)) g.FillPath(b, path);
            using (var pen = new Pen(Focused ? Color.White : main ? fill : Style.Line, Focused ? Style.Px(2) : 1)) g.DrawPath(pen, path);
        }
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, main ? Style.Back : Style.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
}

// One setting: name on the left, value or switch on the right. A click moves to the next value.
class Row : Button
{
    readonly Func<string> value;
    readonly Func<bool> on;
    public Row(string text, Func<string> value, Func<bool> on, Action click)
    {
        Text = text; this.value = value; this.on = on;
        Font = Style.Font(15, false); BackColor = Style.Back; Cursor = Cursors.Hand; Height = Style.Px(44);
        Click += delegate { click(); Sync(); };
        Sync();
    }
    public void Sync() { AccessibleName = Text + ": " + (on != null ? (on() ? "on" : "off") : value()); Invalidate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Style.Back);
        Style.Smooth(g);
        using (var pen = new Pen(Focused ? Style.Text : Color.FromArgb(40, 40, 40))) g.DrawLine(pen, 0, Height - 1, Width, Height - 1);
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, Style.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        if (on != null) Style.Switch(g, new RectangleF(Width - Style.Px(38), (Height - Style.Px(20)) / 2f, Style.Px(36), Style.Px(20)), on(), Style.Back);
        else TextRenderer.DrawText(g, value(), Font, ClientRectangle, Style.Dim, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }
}

class Page : Panel
{
    public Page() { DoubleBuffered = true; ResizeRedraw = true; BackColor = Style.Back; }
}

class MainWindow : Form
{
    readonly Func<bool> isOn;
    readonly Func<Keys, bool> setShortcut;
    readonly Page home = new Page(), settings = new Page();
    readonly LinkLabel source = new LinkLabel();
    readonly Label status = new Label();
    readonly List<Row> rows = new List<Row>();
    readonly Pill quiet, main, back;
    readonly TextBox skip, server, keep, own;
    readonly Label skipLabel, serverLabel, keepLabel, ownLabel;
    readonly Row shortcut;
    readonly Action agree, toggle;
    float light = .35f;
    bool capturing;
    string shortcutNote;

    public string Status { set { status.Text = "Last: " + value; } }

    public MainWindow(Func<bool> isOn, Action agree, Action toggle, Action exit, Func<Keys, bool> setShortcut)
    {
        this.isOn = isOn; this.agree = agree; this.toggle = toggle; this.setShortcut = setShortcut;
        Text = "Typefix";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        BackColor = Style.Back; ForeColor = Style.Text; KeyPreview = true;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(Style.Px(860), Style.Px(610));
        MinimumSize = new Size(Style.Px(700), Style.Px(650));

        source.Text = "Polish is checked by languagetool.org"; source.LinkArea = new LinkArea(21, 16);
        source.LinkColor = Style.Text; source.ActiveLinkColor = Color.White; source.ForeColor = Style.Dim; source.BackColor = Style.Back;
        source.Font = Style.Font(13, false); source.AutoSize = true;
        source.LinkClicked += delegate { System.Diagnostics.Process.Start("https://languagetool.org"); };
        status.Font = source.Font; status.ForeColor = Style.Dim; status.BackColor = Style.Back; status.TextAlign = ContentAlignment.MiddleRight;
        quiet = new Pill("Settings", false, () => { if (Prefs.Consent) Go(true); else Close(); });
        main = new Pill("Turn off", true, () => { if (Prefs.Consent) this.toggle(); else { this.agree(); ShowState(); } });
        home.Controls.AddRange(new Control[] { quiet, main, source, status });
        home.Paint += PaintHome;
        home.MouseMove += (s, e) => { light = (float)e.X / home.Width; home.Invalidate(new Rectangle(0, 0, home.Width, WordBox.Bottom + Style.Px(4))); };

        Choice("Language", "Language", () => Prefs.Language, "Polish + English", "Polish", "English");
        Choice("English spelling", "Variant", () => Prefs.Variant, "US", "UK");
        rows.Add(new Row("Speed", () => Prefs.Delay <= 250 ? "Fastest" : Prefs.Delay <= 500 ? "Fast" : "Calm", null,
            () => Prefs.Set("Delay", Prefs.Delay <= 250 ? 500 : Prefs.Delay <= 500 ? 1000 : 250)));
        shortcut = new Row("On/off shortcut", () => capturing ? "Press keys..." : shortcutNote ?? Prefs.ShortcutText, null, () => { capturing = true; shortcutNote = null; });
        rows.Add(shortcut);
        Flag("Show notifications", "Notify", () => Prefs.Notify);
        rows.Add(new Row("Start with Windows", null, () => Prefs.Autostart, () => Prefs.Autostart = !Prefs.Autostart));
        Flag("Fix spelling", "Spelling", () => Prefs.Spelling);
        Flag("Fix grammar and commas", "Grammar", () => Prefs.Grammar);
        Flag("Capital letters", "Capitals", () => Prefs.Capitals);
        Flag("Full stop at the end", "EndMark", () => Prefs.EndMark);
        Flag("Finish the sentence on Enter", "HoldEnter", () => Prefs.HoldEnter);
        Flag("Online check for Polish", "Online", () => Prefs.Online);
        settings.Controls.AddRange(rows.ToArray());
        keep = Field("Never change these words (comma separated)", out keepLabel);
        own = Field("Your own fixes (typed=fixed, typed=fixed)", out ownLabel);
        skip = Field("Skipped apps (process names)", out skipLabel);
        server = Field("LanguageTool server for Polish", out serverLabel);
        keep.Leave += delegate { Prefs.Set("Keep", keep.Text); };
        own.Leave += delegate { Prefs.Set("Own", own.Text); };
        skip.Leave += delegate { Prefs.Set("Skip", skip.Text); };
        server.Leave += delegate
        {
            string s = server.Text.Trim();
            if (Prefs.ValidServer(s)) Prefs.Set("Server", s);
            LoadFields(); // an address that is not allowed goes back to the old one
        };
        back = new Pill("Back", true, () => Go(false));
        settings.Controls.Add(back);
        LoadFields();

        Controls.Add(home); Controls.Add(settings);
        settings.Visible = false;
        Resize += delegate { Arrange(); };
        FormClosing += (s, e) => { if (e.CloseReason != CloseReason.UserClosing) return; ActiveControl = null; if (Prefs.Consent) { e.Cancel = true; Hide(); } else exit(); };
        ShowState();
        Arrange();
    }

    void Choice(string text, string name, Func<int> get, params string[] options)
    {
        rows.Add(new Row(text, () => options[Math.Max(0, get()) % options.Length], null, () => Prefs.Set(name, (get() + 1) % options.Length)));
    }
    void Flag(string text, string name, Func<bool> get) { rows.Add(new Row(text, null, get, () => Prefs.Set(name, get() ? 0 : 1))); }
    TextBox Field(string text, out Label label)
    {
        label = new Label { Text = text, Font = Style.Font(13, false), ForeColor = Style.Dim, AutoSize = true };
        var box = new TextBox { Font = Style.Font(14, false), BackColor = Color.FromArgb(18, 18, 18), ForeColor = Style.Text, BorderStyle = BorderStyle.FixedSingle, AccessibleName = text };
        settings.Controls.Add(label); settings.Controls.Add(box);
        return box;
    }
    void LoadFields() { if (keep != null) keep.Text = Prefs.Keep; if (own != null) own.Text = Prefs.Own; if (skip != null) skip.Text = Prefs.Skip; if (server != null) server.Text = Prefs.Server; }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Style.Dwm(Handle, 20, 1); }

    // The new shortcut is read here, so any key works, also Tab or an arrow.
    protected override bool ProcessCmdKey(ref Message m, Keys k)
    {
        Keys key = k & Keys.KeyCode;
        if (!capturing) return base.ProcessCmdKey(ref m, k);
        if (key == Keys.ControlKey || key == Keys.ShiftKey || key == Keys.Menu) return true;
        capturing = false;
        if (key != Keys.Escape) shortcutNote = (k & (Keys.Control | Keys.Alt)) == 0 ? "Needs Ctrl or Alt" : setShortcut(k) ? null : "Taken, try another";
        shortcut.Sync();
        home.Invalidate();
        return true;
    }

    public void Go(bool toSettings)
    {
        capturing = false; shortcutNote = null;
        Page page = toSettings ? settings : home, other = toSettings ? home : settings;
        foreach (var r in rows) r.Sync();
        var start = DateTime.Now;
        int step = Style.Animations ? Style.Px(toSettings ? 48 : -48) : 0;
        Arrange();
        page.Left = step; page.Visible = true; page.BringToFront(); other.Visible = false;
        var t = new Timer { Interval = 10 };
        t.Tick += delegate
        {
            double p = Math.Min(1, (DateTime.Now - start).TotalMilliseconds / 140);
            page.Left = (int)(step * Math.Pow(1 - p, 3));
            if (p >= 1) t.Dispose();
        };
        t.Start();
        (toSettings ? (Control)rows[0] : quiet).Focus();
    }

    public void ShowState()
    {
        quiet.SetText(Prefs.Consent ? "Settings" : "No thanks");
        main.SetText(!Prefs.Consent ? "I agree" : isOn() ? "Turn off" : "Turn on");
        status.Visible = Prefs.Consent;
        Arrange();
        home.Invalidate();
    }

    Rectangle WordBox { get { int p = Style.Px(33); return new Rectangle(p, Style.Px(50), home.Width - 2 * p, Math.Max(Style.Px(100), home.Height - Style.Px(300))); } }

    static void Place(Label label, TextBox box, int x, int y, int width)
    {
        label.Location = new Point(x - Style.Px(3), y);
        box.SetBounds(x, y + Style.Px(22), width, 0, BoundsSpecified.Location | BoundsSpecified.Width);
    }

    void Arrange()
    {
        if (back == null) return;
        int w = ClientSize.Width, h = ClientSize.Height, p = Style.Px(33);
        home.Size = settings.Size = new Size(w, h);
        main.Location = new Point(w - p - main.Width, h - Style.Px(150));
        quiet.Location = new Point(main.Left - Style.Px(8) - quiet.Width, main.Top);
        source.Location = new Point(Style.Px(30), h - Style.Px(42));
        status.SetBounds(w / 2, h - Style.Px(45), w / 2 - p, Style.Px(24));
        int gap = Style.Px(40), col = (w - 2 * p - gap) / 2, half = rows.Count / 2;
        for (int i = 0; i < rows.Count; i++) { rows[i].Width = col; rows[i].Location = new Point(p + i / half * (col + gap), Style.Px(26) + i % half * rows[i].Height); }
        int y = Style.Px(26) + half * rows[0].Height + Style.Px(18);
        Place(keepLabel, keep, p, y, col); Place(ownLabel, own, p + col + gap, y, col);
        Place(skipLabel, skip, p, y + Style.Px(62), col); Place(serverLabel, server, p + col + gap, y + Style.Px(62), col);
        back.Location = new Point(w - p - back.Width, h - Style.Px(66));
    }

    void PaintHome(object sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        Style.Smooth(g);
        float w = home.Width;
        using (var pen = new Pen(Color.FromArgb(26, 26, 26)))
            for (int n = 0; n * 20 * Style.Dpi < home.Height + Style.Px(60); n++)
            {
                var pts = new PointF[42];
                for (int i = 0; i < pts.Length; i++)
                {
                    float t = i / 41f;
                    pts[i] = new PointF(t * w, (float)(n * 20 - 20 + 26 * Math.Sin(t * 5 + n * .22) + 14 * Math.Sin(t * 11 - n * .35)) * Style.Dpi);
                }
                g.DrawCurve(pen, pts);
            }
        bool on = Prefs.Consent && isOn();
        using (var path = new GraphicsPath(FillMode.Winding))
        using (var family = new FontFamily("Segoe UI Black"))
        {
            path.AddString("TYPEFIX", family, (int)FontStyle.Regular, 100, PointF.Empty, StringFormat.GenericTypographic);
            var b = path.GetBounds();
            var box = WordBox;
            float sx = box.Width / b.Width, sy = box.Height / b.Height;
            using (var m = new Matrix(sx, 0, 0, sy, box.X - b.X * sx, box.Y - b.Y * sy)) path.Transform(m);
            using (var brush = new LinearGradientBrush(new RectangleF(0, 0, w, box.Bottom + box.Top), Color.Black, Color.White, 24f))
            {
                float c = Math.Max(.12f, Math.Min(.88f, light));
                Color hi = on ? Color.White : Color.FromArgb(95, 95, 95), mid = on ? Color.FromArgb(120, 120, 120) : Color.FromArgb(48, 48, 48), low = on ? Color.FromArgb(52, 52, 52) : Color.FromArgb(30, 30, 30);
                brush.InterpolationColors = new ColorBlend
                {
                    Colors = new[] { mid, low, mid, hi, mid, low, mid },
                    Positions = new[] { 0, c * .45f, c * .8f, c, c + (1 - c) * .2f, c + (1 - c) * .55f, 1 }
                };
                g.FillPath(brush, path);
            }
        }
        string message = !Prefs.Consent
            ? "Typefix reads what you type in every app. English is checked on this computer; other text is sent to LanguageTool servers. It skips password fields it recognises, terminals and code editors. It stores none of your text."
            : on ? "Type however you like. I'll fix it.\n" + Prefs.ShortcutText + " turns it off." : "You're on your own now.\n" + Prefs.ShortcutText + " turns it back on.";
        using (var font = Style.Font(Prefs.Consent ? 18 : 15, false))
            TextRenderer.DrawText(g, message, font, new Rectangle(Style.Px(30), main.Top - Style.Px(2), quiet.Left - Style.Px(50), Style.Px(105)), Style.Text, TextFormatFlags.WordBreak);
    }
}

// Slides in from the right and never takes focus from the field being typed in.
class Toast : Form
{
    readonly Timer timer = new Timer { Interval = 15 };
    readonly string title, detail;
    readonly bool on;
    DateTime start;
    static Toast current;

    Toast(string title, string detail, bool on)
    {
        this.title = title; this.detail = detail; this.on = on;
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
        BackColor = Color.FromArgb(14, 14, 14); DoubleBuffered = true; Opacity = 0; AccessibleName = title;
        Size = new Size(Style.Px(330), Style.Px(82));
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        var place = new Point(area.Right - Width - Style.Px(20), area.Bottom - Height - Style.Px(20));
        Location = place;
        bool move = Style.Animations;
        timer.Tick += delegate
        {
            double t = (DateTime.Now - start).TotalMilliseconds;
            if (t > 1600) { Close(); return; }
            double a = move ? Math.Min(1, Math.Min(t / 140, (1600 - t) / 140)) : 1;
            a = 1 - Math.Pow(1 - a, 3);
            Opacity = a;
            Left = place.X + (int)((1 - a) * Style.Px(60));
        };
        Shown += delegate { start = DateTime.Now; timer.Start(); };
        FormClosed += delegate { timer.Dispose(); if (current == this) current = null; };
    }

    public static void Pop(string title, string detail, bool on)
    {
        if (current != null) current.Close();
        current = new Toast(title, detail, on);
        current.Show();
    }

    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= 0x08000000 | 0x80 | 0x20 | 0x8; return p; } } // no focus, not in Alt+Tab, clicks pass through, on top
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Style.Dwm(Handle, 33, 2); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Style.Smooth(g);
        Style.Switch(g, new RectangleF(Style.Px(20), Style.Px(29), Style.Px(44), Style.Px(24)), on, BackColor);
        using (var f = Style.Font(17, true)) TextRenderer.DrawText(g, title, f, new Point(Style.Px(78), Style.Px(18)), Style.Text);
        using (var f = Style.Font(13, false)) TextRenderer.DrawText(g, detail, f, new Point(Style.Px(78), Style.Px(43)), Style.Dim);
    }
}
