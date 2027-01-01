// LaunchWick: a small always-on-top panel that ships every project in one folder.
// Each row is a project folder. Its buttons come from what the folder is (a git repo, a web
// project, a Cloudflare worker) and from any bats next to it or inside it.
// Builds with the C# compiler that ships with Windows: run build.bat.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace LaunchWick
{
    static class Native
    {
        [DllImport("user32.dll")] public static extern bool ReleaseCapture();
        [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr hWnd, int attribute, ref int value, int size);

        public static void RoundCorners(IntPtr handle)
        {
            try { int corner = 2; DwmSetWindowAttribute(handle, 33, ref corner, 4); } catch { }
        }

        public static void Drag(Form form)
        {
            try { ReleaseCapture(); SendMessage(form.Handle, 0xA1, 2, 0); } catch { }
        }

        public static void DpiAware()
        {
            try { SetProcessDPIAware(); } catch { }
        }
    }

    static class Program
    {
        public const string Name = "LaunchWick";
        static Mutex mutex;

        [STAThread]
        static void Main()
        {
            string[] args = Environment.GetCommandLineArgs();
            Native.DpiAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (args.Contains("--uninstall")) { Look.Load(State.Load().Theme); UI.Tips = new ToolTip(); Installer.Uninstall(); return; }

            // Run from anywhere but its install folder, the exe installs or updates itself
            if (!Installer.IsInstalledCopy && !args.Contains("--portable"))
            {
                State s = State.Load();
                Look.Load(s.Theme);
                UI.Tips = new ToolTip();
                // Nothing new: open the installed copy, or say so when it is already open
                if (Installer.UpToDate)
                {
                    if (Process.GetProcessesByName(Name).Length > 1) UI.Say(null, Name + " " + Brand.Version + " is already up to date.");
                    else Process.Start(Installer.Exe);
                    return;
                }
                string exeDir = Path.GetDirectoryName(Application.ExecutablePath);
                string suggested = s.Root ?? (Path.GetFileName(exeDir) == Name ? Path.GetDirectoryName(exeDir) : exeDir);
                InstallDialog d = new InstallDialog(suggested, Installer.IsInstalled);
                if (d.ShowDialog() != DialogResult.OK) return;
                try { Installer.Install(d.Root, d.StartWithWindows); }
                catch (Exception e) { UI.Say(null, "LaunchWick was not installed: " + e.Message); return; }
                Process.Start(Installer.Exe);
                return;
            }

            bool created;
            mutex = new Mutex(true, "Local\\LaunchWick", out created);
            // A restart after a theme change waits for the old window to close
            if (!created && !mutex.WaitOne(5000)) return;

            Scripts.CleanOld();
            try
            {
                Application.Run(new MainPanel());
            }
            catch (Exception e)
            {
                MessageBox.Show("LaunchWick stopped: " + e.Message, Name);
            }
            finally
            {
                mutex.ReleaseMutex();
            }
        }
    }

    // ---------- look ----------

    static class Look
    {
        // Base, raised, line, text, muted text, accent, warning, changes
        public static readonly string[][] Themes =
        {
            new[] { "Default", "#0B0E14", "#141924", "#2C3340", "#E8E8F0", "#9AA1AD", "#53D2C7", "#FF8A80", "#E8B04B" },
            new[] { "Darcula (JetBrains)", "#2B2B2B", "#3C3F41", "#515658", "#A9B7C6", "#808080", "#CC7832", "#FF6B68", "#FFC66D" },
            new[] { "Dark Modern (VS Code)", "#181818", "#1F1F1F", "#3C3C3C", "#CCCCCC", "#9D9D9D", "#0078D4", "#F85149", "#CCA700" },
            new[] { "Dracula", "#282A36", "#44475A", "#6272A4", "#F8F8F2", "#A4ABCB", "#BD93F9", "#FF5555", "#FFB86C" },
            new[] { "Nord", "#2E3440", "#3B4252", "#4C566A", "#ECEFF4", "#A5ADBB", "#88C0D0", "#BF616A", "#EBCB8B" },
            new[] { "Catppuccin Mocha", "#1E1E2E", "#313244", "#45475A", "#CDD6F4", "#A6ADC8", "#94E2D5", "#F38BA8", "#F9E2AF" },
            new[] { "Solarized Light", "#FDF6E3", "#EEE8D5", "#93A1A1", "#586E75", "#839496", "#268BD2", "#DC322F", "#B58900" },
        };

        public static Color Paper, Paper2, Line, Ink, Muted, Accent, Danger, Amber;
        public static readonly Color CloseHover = Color.FromArgb(196, 43, 28);
        public static Font Body, Bold, Small, Icon, IconSmall, IconMark, Dot;
        public static float Scale = 1f;

        public static void Load(string theme)
        {
            string[] t = Themes.FirstOrDefault(x => x[0] == theme) ?? Themes[0];
            Color[] c = t.Skip(1).Select(h => ColorTranslator.FromHtml(h)).ToArray();
            Paper = c[0]; Paper2 = c[1]; Line = c[2]; Ink = c[3]; Muted = c[4]; Accent = c[5]; Danger = c[6]; Amber = c[7];

            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) Scale = g.DpiX / 96f;

            // Windows 11 icon font, with the Windows 10 one as fallback
            string iconFamily = "Segoe MDL2 Assets", textFamily = "Segoe UI", boldFamily = "Segoe UI Semibold";
            using (InstalledFontCollection fonts = new InstalledFontCollection())
            {
                if (fonts.Families.Any(f => f.Name == "Segoe Fluent Icons")) iconFamily = "Segoe Fluent Icons";
                // Windows 11 text face, the one its own dialogs and Settings use, with Segoe UI as fallback
                if (fonts.Families.Any(f => f.Name == "Segoe UI Variable Text"))
                {
                    textFamily = "Segoe UI Variable Text";
                    boldFamily = "Segoe UI Variable Text Semibold";
                    if (!fonts.Families.Any(f => f.Name == boldFamily)) boldFamily = "Segoe UI Variable Text";
                }
            }

            Body = new Font(textFamily, 9.5f);
            Bold = new Font(boldFamily, 9.5f);
            Small = new Font(boldFamily, 8.5f);
            Icon = new Font(iconFamily, 9f);
            IconSmall = new Font(iconFamily, 7f);
            IconMark = new Font(iconFamily, 11f);
            Dot = new Font(textFamily, 8f);
        }

        public static int S(int px) { return (int)Math.Round(px * Scale); }

        // One height for text boxes, dropdowns and text buttons, the same as Windows 11's
        public static int InputHeight { get { return S(32); } }
        public static Padding P(int l, int t, int r, int b) { return new Padding(S(l), S(t), S(r), S(b)); }
    }

    static class Glyph
    {
        public const string Reload = "\uE72C", Settings = "\uE713", Down = "\uE70D", Up = "\uE70E", Close = "\uE8BB",
            Remove = "\uE711", Caret = "\uE96E", Mark = "\uEC4A", Script = "\uE756";

        static readonly Dictionary<string, string> verbs = new Dictionary<string, string>
        {
            { "Open link", "\uE8A7" },    // open in a new window
            { "Discard", "\uE7A7" },      // undo
            { "Run", "\uE768" },          // play
            { "Commit", "\uE898" },       // upload
            { "Publish", "\uE774" },      // globe
            { "Deploy", "\uE774" },
            { "Unveil", "\uE785" },       // unlock
            { "Access", "\uE72E" },       // lock
            { "Set Password", "\uE8D7" },
            { "Take Offline", "\uE7E8" }, // power
            { "Install", "\uE896" },      // download
            { "Build", "\uE90F" },        // wrench
        };

        // What Open shows: a game controller for games, a phone for Android apps, else code
        public static string ForOpen(List<ActionItem> items)
        {
            return items.All(a => a.Builtin == "open") ? "\uE7FC" : items.All(a => a.Builtin == "studio") ? "\uE8EA" : "\uE943";
        }

        public static string For(string verb) { string g; return verbs.TryGetValue(verb, out g) ? g : Script; }
    }

    // Menus in the theme colours
    class ThemedRenderer : ToolStripProfessionalRenderer
    {
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) { e.Graphics.Clear(Look.Paper2); }
        // The strip for check marks and icons, in the menu colour instead of Windows white
        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
        {
            using (SolidBrush b = new SolidBrush(Look.Paper2)) e.Graphics.FillRectangle(b, e.AffectedBounds);
        }
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using (Pen p = new Pen(Look.Line)) e.Graphics.DrawRectangle(p, 0, 0, e.AffectedBounds.Width - 1, e.AffectedBounds.Height - 1);
        }
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled) return;
            using (SolidBrush b = new SolidBrush(Look.Line)) e.Graphics.FillRectangle(b, 2, 0, e.Item.Width - 4, e.Item.Height);
        }
        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            using (Pen p = new Pen(Look.Line)) e.Graphics.DrawLine(p, 4, y, e.Item.Width - 4, y);
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Look.Ink : Look.Muted;
            base.OnRenderItemText(e);
        }
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            TextRenderer.DrawText(e.Graphics, "\uE73E", Look.IconSmall, e.ImageRectangle, Look.Accent, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Look.Muted;
            base.OnRenderArrow(e);
        }
    }

    static class UI
    {
        public static ToolTip Tips;

        public static Button IconButton(string glyph, string tip)
        {
            Button b = new Button();
            b.Text = glyph;
            b.Font = Look.Icon;
            b.ForeColor = Look.Muted;
            b.BackColor = Look.Paper;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 1;
            b.FlatAppearance.BorderColor = Look.Paper;
            b.FlatAppearance.MouseOverBackColor = Look.Line;
            b.Size = new Size(Look.S(30), Look.S(26));
            b.Margin = Look.P(1, 0, 1, 0);
            b.Padding = Padding.Empty;
            b.Cursor = Cursors.Hand;
            b.TabStop = false;
            b.UseCompatibleTextRendering = false;
            if (tip != null) Tips.SetToolTip(b, tip);
            return b;
        }

        public static Button TextButton(string text, bool primary)
        {
            SoftButton b = new SoftButton { Primary = primary };
            b.Text = text;
            b.Font = Look.Body;
            b.ForeColor = primary ? Draw.On(Look.Accent) : Look.Ink;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderColor = Look.Line;
            b.AutoSize = true;
            b.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            // As tall as the text boxes and dropdowns next to it
            b.MinimumSize = new Size(Look.S(84), Look.InputHeight);
            b.MaximumSize = new Size(0, Look.InputHeight);
            b.Padding = Look.P(12, 0, 12, 0);
            b.Margin = Look.P(8, 0, 0, 0);
            b.Cursor = Cursors.Hand;
            return b;
        }

        public static Label Text(string text, Font font, Color color)
        {
            Label l = new Label();
            l.Text = text;
            l.Font = font;
            l.ForeColor = color;
            l.AutoSize = true;
            return l;
        }

        public static FlowLayoutPanel Strip(FlowDirection direction)
        {
            FlowLayoutPanel f = new FlowLayoutPanel();
            f.FlowDirection = direction;
            f.WrapContents = false;
            f.AutoSize = true;
            f.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            f.Margin = Padding.Empty;
            f.Padding = Padding.Empty;
            return f;
        }

        public static ContextMenuStrip Menu()
        {
            ContextMenuStrip m = new ContextMenuStrip();
            m.Renderer = new ThemedRenderer();
            m.ShowImageMargin = false;
            m.Font = Look.Body;
            m.ForeColor = Look.Ink;
            m.BackColor = Look.Paper2;
            return m;
        }

        public static Picker Pick(int width)
        {
            return new Picker { Width = Look.S(width) };
        }

        public static void Say(IWin32Window owner, string text)
        {
            using (MessageDialog d = new MessageDialog(text, null, false)) d.ShowDialog(owner);
        }

        // Asks before something happens; the button says what it does
        public static bool Ask(IWin32Window owner, string text, string yes, bool danger, string no = "Cancel")
        {
            using (MessageDialog d = new MessageDialog(text, yes, danger, no)) return d.ShowDialog(owner) == DialogResult.OK;
        }
    }

    // ---------- modern controls ----------
    // The dialogs' controls, painted like Windows 11's own in the theme colours. WinForms draws its own ones square.

    static class Draw
    {
        public static Color Mix(Color a, Color b, float t)
        {
            return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        // Black or white, whichever reads on this colour
        public static Color On(Color c) { return c.R * 0.299 + c.G * 0.587 + c.B * 0.114 > 140 ? Color.FromArgb(16, 18, 22) : Color.White; }

        public static bool DarkTheme { get { return Look.Paper.GetBrightness() < 0.5f; } }

        // Fields stand out from what they lie on: raised on the window, sunken in a card
        public static Color FieldOn(Control parent) { return parent != null && parent.BackColor == Look.Paper2 ? Look.Paper : Look.Paper2; }

        public static System.Drawing.Drawing2D.GraphicsPath Round(RectangleF r, float radius)
        {
            float d = Math.Max(1f, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
            System.Drawing.Drawing2D.GraphicsPath p = new System.Drawing.Drawing2D.GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void Box(Graphics g, Rectangle r, int radius, Color fill, Color line)
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (System.Drawing.Drawing2D.GraphicsPath p = Round(new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1), Look.S(radius)))
            {
                using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, p);
                using (Pen pen = new Pen(line)) g.DrawPath(pen, p);
            }
        }

        public static void Label(Graphics g, string text, Font font, Rectangle r, Color color, TextFormatFlags extra)
        {
            TextRenderer.DrawText(g, text, font, r, color, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | extra);
        }

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr hWnd, string app, string ids);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hWnd, int attribute, ref int value, int size);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

        // Slim scroll bars in the theme's shade
        public static void Scrollbars(Control c)
        {
            c.HandleCreated += delegate { ScrollbarsOf(c.Handle); };
            if (c.IsHandleCreated) ScrollbarsOf(c.Handle);
        }

        public static void ScrollbarsOf(IntPtr handle)
        {
            try { SetWindowTheme(handle, DarkTheme ? "DarkMode_Explorer" : "Explorer", null); } catch { }
        }

        static void Attribute(IntPtr handle, int attribute, int value)
        {
            try { DwmSetWindowAttribute(handle, attribute, ref value, 4); } catch { }
        }

        static int Ref(Color c) { return c.R | c.G << 8 | c.B << 16; }

        // Round corners and a border in the theme colour, on Windows 11; a dropdown's list gets smaller corners
        public static void Frame(IntPtr handle, bool window)
        {
            Attribute(handle, 33, window ? 2 : 3);
            Attribute(handle, 34, Ref(Look.Line));
        }

        public static void Placeholder(TextBox box, string text)
        {
            box.HandleCreated += delegate { SendMessage(box.Handle, 0x1501, (IntPtr)1, text); };
        }
    }

    class SoftButton : Button
    {
        bool hover, down;
        public bool Primary;

        public SoftButton() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true); }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Color under = Parent != null ? Parent.BackColor : Look.Paper;
            e.Graphics.Clear(under);
            Color fill = Primary ? Look.Accent : Draw.Mix(under, Look.Ink, 0.08f);
            if (!Enabled) fill = Draw.Mix(under, Look.Ink, 0.04f);
            else if (down) fill = Draw.Mix(fill, under, 0.25f);
            else if (hover) fill = Draw.Mix(fill, Look.Ink, Primary ? 0.18f : 0.07f);
            Color line = !Enabled ? fill : Primary ? fill : FlatAppearance.BorderColor;
            Draw.Box(e.Graphics, ClientRectangle, 5, fill, line);
            if (Focused && ShowFocusCues) Draw.Box(e.Graphics, Rectangle.Inflate(ClientRectangle, -2, -2), 4, fill, Primary ? Draw.On(fill) : Look.Ink);
            Draw.Label(e.Graphics, Text, Font, ClientRectangle, Enabled ? ForeColor : Draw.Mix(under, Look.Ink, 0.4f), TextFormatFlags.HorizontalCenter);
        }
    }

    // A check box, or with Switch the on and off slider of Windows Settings
    class Tick : CheckBox
    {
        bool hover;
        public bool Switch;

        public Tick()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            AutoSize = true;
            Font = Look.Body;
            ForeColor = Look.Ink;
            Cursor = Cursors.Hand;
        }

        int MarkWidth { get { return Look.S(Switch ? 40 : 18); } }
        int MarkHeight { get { return Look.S(Switch ? 20 : 18); } }

        public override Size GetPreferredSize(Size proposed)
        {
            Size t = string.IsNullOrEmpty(Text) ? Size.Empty : TextRenderer.MeasureText(Text, Font);
            return new Size(MarkWidth + 2 + (t.Width > 0 ? t.Width + Look.S(8) : 0), Math.Max(MarkHeight + 2, t.Height + Look.S(4)));
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Color under = Parent != null ? Parent.BackColor : Look.Paper;
            e.Graphics.Clear(under);
            Rectangle r = new Rectangle(1, (Height - MarkHeight) / 2, MarkWidth, MarkHeight);
            Mark(e.Graphics, r, Checked, Switch, hover, under);
            if (Focused && ShowFocusCues) using (Pen p = new Pen(Look.Ink)) e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            Draw.Label(e.Graphics, Text, Font, new Rectangle(r.Right + Look.S(8), 0, Width - r.Right - Look.S(8), Height), ForeColor, TextFormatFlags.NoPadding);
        }

        public static void Mark(Graphics g, Rectangle r, bool on, bool slider, bool hover, Color under)
        {
            Color fill = on ? Look.Accent : Draw.Mix(under, Look.Ink, hover ? 0.12f : 0.05f);
            Color line = on ? Look.Accent : Draw.Mix(under, Look.Ink, 0.5f);
            Draw.Box(g, r, slider ? 10 : 4, fill, line);
            if (slider)
            {
                int d = Look.S(hover ? 14 : 12), inset = (r.Height - d) / 2;
                using (SolidBrush b = new SolidBrush(on ? Draw.On(Look.Accent) : Draw.Mix(under, Look.Ink, 0.7f)))
                    g.FillEllipse(b, on ? r.Right - d - inset : r.X + inset, r.Y + inset, d, d);
            }
            else if (on) Draw.Label(g, "\uE73E", Look.Icon, r, Draw.On(Look.Accent), TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
        }
    }

    // A dropdown with a rounded face and a rounded list
    class Picker : ComboBox
    {
        bool hover;

        public Picker()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            DropDownStyle = ComboBoxStyle.DropDownList;
            DrawMode = DrawMode.OwnerDrawFixed;
            Font = Look.Body;
            ItemHeight = Look.S(26);
            MaxDropDownItems = 12;
            ForeColor = Look.Ink;
            BackColor = Look.Paper2;
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        // While the list is open, Windows reports the row under the pointer as the selected one; the choice is what it was before
        bool open;
        int chosen = -1;
        int Current { get { return open ? chosen : SelectedIndex; } }

        protected override void OnDropDown(EventArgs e) { chosen = SelectedIndex; open = true; base.OnDropDown(e); }
        protected override void OnDropDownClosed(EventArgs e) { open = false; Invalidate(); base.OnDropDownClosed(e); }
        protected override void OnSelectedIndexChanged(EventArgs e) { Invalidate(); base.OnSelectedIndexChanged(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        // The wheel scrolls the page; it used to change whatever dropdown was under the pointer
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (DroppedDown) { base.OnMouseWheel(e); return; }
            HandledMouseEventArgs h = e as HandledMouseEventArgs;
            if (h != null) h.Handled = true;
            for (Control c = Parent; c != null; c = c.Parent)
            {
                ScrollableControl s = c as ScrollableControl;
                if (s == null || !s.AutoScroll) continue;
                s.AutoScrollPosition = new Point(0, -s.AutoScrollPosition.Y - e.Delta / 2);
                return;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Color under = Parent != null ? Parent.BackColor : Look.Paper;
            e.Graphics.Clear(under);
            Color fill = Draw.Mix(Draw.FieldOn(Parent), Look.Ink, hover ? 0.06f : 0f);
            Draw.Box(e.Graphics, ClientRectangle, 5, fill, Focused && ShowFocusCues ? Look.Accent : Look.Line);
            int at = Current;
            string text = at >= 0 && at < Items.Count ? GetItemText(Items[at]) : "";
            Draw.Label(e.Graphics, text, Font, new Rectangle(Look.S(8), 0, Width - Look.S(32), Height), Look.Ink, TextFormatFlags.EndEllipsis);
            Draw.Label(e.Graphics, "\uE70D", Look.IconSmall, new Rectangle(Width - Look.S(26), 0, Look.S(20), Height), Look.Muted, TextFormatFlags.HorizontalCenter);
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            SoftList.Row(e, GetItemText(Items[e.Index]), Font, Look.Paper2, e.Index == Current);
        }

        protected override void WndProc(ref Message m)
        {
            // The list is a window of its own, which says hello each time it is painted
            if (m.Msg == 0x134 && m.LParam != list) { list = m.LParam; Draw.Frame(list, false); Draw.ScrollbarsOf(list); }
            base.WndProc(ref m);
        }
        IntPtr list;
    }

    // A list with rounded highlights
    class SoftList : ListBox
    {
        public SoftList()
        {
            DrawMode = DrawMode.OwnerDrawFixed;
            BorderStyle = BorderStyle.None;
            IntegralHeight = false;
            Font = Look.Body;
            ForeColor = Look.Ink;
            ItemHeight = Look.S(28);
            Draw.Scrollbars(this);
        }

        public static void Row(DrawItemEventArgs e, string text, Font font, Color back, bool current)
        {
            Rectangle r = Under(e, back, (e.State & DrawItemState.Selected) != 0, current);
            Draw.Label(e.Graphics, text, font, new Rectangle(r.X + Look.S(10), r.Y, r.Width - Look.S(14), r.Height), Look.Ink, TextFormatFlags.EndEllipsis);
        }

        // The highlight behind a row, with the accent pill on the current one
        public static Rectangle Under(DrawItemEventArgs e, Color back, bool lit, bool current)
        {
            using (SolidBrush b = new SolidBrush(back)) e.Graphics.FillRectangle(b, e.Bounds);
            Rectangle r = Rectangle.Inflate(e.Bounds, -Look.S(3), -Look.S(1));
            Color fill = Draw.Mix(back, Look.Ink, 0.10f);
            if (lit) Draw.Box(e.Graphics, r, 4, fill, fill);
            if (current) Draw.Box(e.Graphics, new Rectangle(r.X, r.Y + r.Height / 4, Look.S(3), r.Height - r.Height / 4 * 2), 2, Look.Accent, Look.Accent);
            return r;
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= Items.Count) return;
            bool on = (e.State & DrawItemState.Selected) != 0;
            Row(e, GetItemText(Items[e.Index]), Font, BackColor, on);
        }
    }

    // The rounded frame around a text box or list, with an accent line under it while you type
    class Frame : Panel
    {
        readonly Control inner;
        readonly bool line;
        bool focus;

        // One line: the text box sits centred. Otherwise the content fills the frame.
        public Frame(Control inner, int width, int height, bool line)
        {
            this.inner = inner;
            this.line = line;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Margin = Padding.Empty;
            TextBox t = inner as TextBox;
            if (t != null) { t.BorderStyle = BorderStyle.None; t.Font = Look.Body; t.ForeColor = Look.Ink; }
            Size = new Size(width, height);
            Controls.Add(inner);
            inner.Enter += delegate { focus = true; Invalidate(); };
            inner.Leave += delegate { focus = false; Invalidate(); };
            Cursor = line ? Cursors.IBeam : Cursors.Default;
            Arrange();
        }

        // Follows content that grows, such as the commit message
        public void Grow()
        {
            inner.SizeChanged += delegate { Height = inner.Height + Look.S(10); };
            Height = inner.Height + Look.S(10);
        }

        protected virtual int Reserved { get { return 0; } }

        protected override void OnMouseDown(MouseEventArgs e) { inner.Focus(); base.OnMouseDown(e); }
        protected override void OnResize(EventArgs e) { base.OnResize(e); Arrange(); }
        protected override void OnParentChanged(EventArgs e)
        {
            base.OnParentChanged(e);
            inner.BackColor = Draw.FieldOn(Parent);
        }

        void Arrange()
        {
            if (inner == null) return;
            if (inner is TextBox && !((TextBox)inner).Multiline)
                inner.SetBounds(Look.S(9), (Height - inner.PreferredSize.Height) / 2, Width - Look.S(16) - Reserved, inner.PreferredSize.Height);
            else if (line) inner.SetBounds(Look.S(7), Look.S(5), Width - Look.S(14), inner.Height);
            else inner.SetBounds(Look.S(3), Look.S(5), Width - Look.S(6), Height - Look.S(10));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent != null ? Parent.BackColor : Look.Paper);
            Draw.Box(e.Graphics, ClientRectangle, 5, Draw.FieldOn(Parent), Look.Line);
            if (!line) return;
            using (SolidBrush b = new SolidBrush(focus ? Look.Accent : Draw.Mix(Look.Line, Look.Ink, 0.25f)))
                e.Graphics.FillRectangle(b, Look.S(3), Height - (focus ? Look.S(2) : 1), Width - Look.S(6), focus ? Look.S(2) : 1);
        }
    }

    // A number with small arrows, which the arrow keys move too
    class Stepper : Frame
    {
        readonly TextBox box;
        readonly int min, max;

        public Stepper(int min, int max, int value) : this(new TextBox(), min, max, value) { }
        Stepper(TextBox t, int min, int max, int value) : base(t, Look.S(84), Look.InputHeight, true)
        {
            box = t;
            this.min = min;
            this.max = max;
            Value = value;
            box.KeyPress += (s, e) => { if (!char.IsDigit(e.KeyChar) && !char.IsControl(e.KeyChar)) e.Handled = true; };
            box.KeyDown += (s, e) =>
            {
                if (e.KeyCode != Keys.Up && e.KeyCode != Keys.Down) return;
                Value += e.KeyCode == Keys.Up ? 1 : -1;
                e.Handled = true;
            };
            box.Leave += delegate { Value = Value; };
        }

        public int Value
        {
            get { int v; return int.TryParse(box.Text, out v) ? Math.Max(min, Math.Min(max, v)) : min; }
            set { box.Text = Math.Max(min, Math.Min(max, value)).ToString(); }
        }

        protected override int Reserved { get { return Look.S(22); } }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            Cursor = e.X > Width - Look.S(26) ? Cursors.Hand : Cursors.IBeam;
            base.OnMouseMove(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.X > Width - Look.S(26)) Value += e.Y < Height / 2 ? 1 : -1;
            base.OnMouseDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Draw.Label(e.Graphics, "\uE70E", Look.IconSmall, new Rectangle(Width - Look.S(26), Look.S(3), Look.S(20), Height / 2 - Look.S(3)), Look.Muted, TextFormatFlags.HorizontalCenter);
            Draw.Label(e.Graphics, "\uE70D", Look.IconSmall, new Rectangle(Width - Look.S(26), Height / 2, Look.S(20), Height / 2 - Look.S(3)), Look.Muted, TextFormatFlags.HorizontalCenter);
        }
    }

    // A rounded card of settings: a label on the left of each row, its control on the right
    class Card : Panel
    {
        class Line { public Control Left, Right; public bool Shown = true, Rule; public int Y; }
        readonly List<Line> lines = new List<Line>();

        public Card(int width)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Look.Paper2;
            Margin = Look.P(0, 0, 0, 14);
            Width = Look.S(width);
        }

        public int Inside { get { return Width - Look.S(32); } }

        public void Row(string label, Control control)
        {
            Label l = UI.Text(label, Look.Body, Look.Ink);
            control.AccessibleName = label;
            Add(l, control, true);
        }

        // A control across the whole card; without a rule it belongs to the row above it
        public void Wide(Control control, bool rule) { Add(control, null, rule); }

        void Add(Control left, Control right, bool rule)
        {
            lines.Add(new Line { Left = left, Right = right, Rule = rule && lines.Count > 0 });
            Controls.Add(left);
            if (right != null) Controls.Add(right);
            Arrange();
        }

        public void Show(Control control, bool shown)
        {
            foreach (Line l in lines) if (l.Left == control || l.Right == control) l.Shown = shown;
            control.Visible = shown;
            Arrange();
        }

        void Arrange()
        {
            int y = Look.S(4), edge = Look.S(16);
            foreach (Line l in lines)
            {
                if (!l.Shown) continue;
                Size a = Fit(l.Left), b = l.Right == null ? Size.Empty : Fit(l.Right);
                int gap = Look.S(8), h = l.Right == null ? a.Height : Math.Max(Look.S(32), Math.Max(a.Height, b.Height));
                l.Y = y;
                if (l.Rule || l == lines[0]) y += gap;
                l.Left.Location = new Point(edge, y + (l.Right == null ? 0 : (h - a.Height) / 2));
                if (l.Right != null) l.Right.Location = new Point(Width - edge - b.Width, y + (h - b.Height) / 2);
                y += h + gap;
            }
            Height = y + Look.S(4);
        }

        static Size Fit(Control c) { return c.AutoSize ? c.GetPreferredSize(Size.Empty) : c.Size; }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent != null ? Parent.BackColor : Look.Paper);
            Draw.Box(e.Graphics, ClientRectangle, 8, Look.Paper2, Look.Line);
            using (Pen p = new Pen(Look.Line))
                foreach (Line l in lines) if (l.Rule && l.Shown) e.Graphics.DrawLine(p, Look.S(16), l.Y, Width - Look.S(16), l.Y);
        }
    }

    // One page name on the left of a settings window; as radio buttons, the arrow keys move between them
    class NavItem : RadioButton
    {
        readonly string glyph;
        bool hover;

        public NavItem(string glyph, string text)
        {
            this.glyph = glyph;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Text = text;
            Font = Look.Body;
            Size = new Size(Look.S(152), Look.S(36));
            Margin = Look.P(0, 0, 0, 4);
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Look.Paper);
            Color fill = Draw.Mix(Look.Paper, Look.Ink, Checked ? 0.10f : 0.05f);
            if (Checked || hover) Draw.Box(e.Graphics, ClientRectangle, 5, fill, Focused && ShowFocusCues ? Look.Ink : fill);
            if (Checked) Draw.Box(e.Graphics, new Rectangle(0, Height / 2 - Look.S(8), Look.S(3), Look.S(16)), 2, Look.Accent, Look.Accent);
            Draw.Label(e.Graphics, glyph, Look.IconMark, new Rectangle(Look.S(10), 0, Look.S(24), Height), Checked ? Look.Accent : Look.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
            Draw.Label(e.Graphics, Text, Font, new Rectangle(Look.S(42), 0, Width - Look.S(44), Height), Look.Ink, TextFormatFlags.NoPadding);
        }
    }

    // Settings pages with their names on the left, like Windows Settings. The window fits the largest page.
    class Pages : TableLayoutPanel
    {
        readonly FlowLayoutPanel nav = UI.Strip(FlowDirection.TopDown);
        readonly Panel host = new Panel { Margin = Padding.Empty };
        readonly List<FlowLayoutPanel> pages = new List<FlowLayoutPanel>();

        public Pages()
        {
            ColumnCount = 2;
            AutoSize = true;
            Margin = Padding.Empty;
            nav.Margin = Look.P(0, 0, 20, 0);
            Controls.Add(nav, 0, 0);
            Controls.Add(host, 1, 0);
        }

        public FlowLayoutPanel Page(string glyph, string name)
        {
            FlowLayoutPanel page = UI.Strip(FlowDirection.TopDown);
            NavItem item = new NavItem(glyph, name);
            item.CheckedChanged += delegate { page.Visible = item.Checked; };
            nav.Controls.Add(item);
            pages.Add(page);
            return page;
        }

        public void Ready()
        {
            foreach (FlowLayoutPanel p in pages)
            {
                Size s = p.GetPreferredSize(Size.Empty);
                host.Size = new Size(Math.Max(host.Width == 200 && host.Controls.Count == 0 ? 0 : host.Width, s.Width), Math.Max(host.Controls.Count == 0 ? 0 : host.Height, s.Height));
                p.Visible = false;
                host.Controls.Add(p);
            }
            ((NavItem)nav.Controls[0]).Checked = true;
        }
    }

    // What Windows' message box says, in the look of the other dialogs
    class MessageDialog : Dialog
    {
        public MessageDialog(string text, string yes, bool danger, string no = "Cancel") : base(Program.Name)
        {
            Label l = UI.Text(text, Look.Body, Look.Ink);
            l.MaximumSize = new Size(Look.S(380), 0);
            l.MinimumSize = new Size(Look.S(260), 0);
            Body.Controls.Add(l);
            Button ok = UI.TextButton(yes ?? "OK", !danger);
            if (danger) { ok.ForeColor = Look.Danger; ok.FlatAppearance.BorderColor = Look.Danger; }
            ok.DialogResult = DialogResult.OK;
            if (yes == null) { Body.Controls.Add(Buttons(ok)); AcceptButton = ok; CancelButton = ok; return; }
            Button cancel = UI.TextButton(no, false);
            cancel.DialogResult = DialogResult.Cancel;
            Body.Controls.Add(Buttons(ok, cancel));
            CancelButton = cancel;
            // Enter must not confirm something that cannot be taken back
            if (danger) ActiveControl = cancel; else AcceptButton = ok;
        }
    }

    // ---------- brand ----------

    static class Brand
    {
        public const string Version = "0.3.22";
        public const string Author = "Antreas Kouloumis";
        public const string Site = "https://www.antreaskouloumis.com";

        // The AK logo, the same paths as the portfolio site
        public static readonly RectangleF MarkBox = new RectangleF(43.75f, 33.16f, 112.5f, 133.68f);
        public static readonly string[] MarkPaths =
        {
            "M58.75,162.82l-15,4.02s15-4.02,15.01-107.55l7.54,12.85c14.7,25.06,32.58,79.93-7.54,90.68Z",
            "M83.62,101.66s14.18,24.28,5.13,42.76l24.87-50.8-14.21-24.21-15.79,32.25Z",
            "M141.25,37.18c-52.5,14.07-35.18,43.04-27.63,56.44,27.63-56.44,42.63-60.46,42.63-60.46l-15,4.02Z",
            "M141.25 140.71 88.75 51.25 58.75 59.29 111.25 148.75 141.25 140.71Z",
        };

        // A small SVG path reader: M, L, H, V, C, S and Z, absolute and relative
        public static GraphicsPathEx Path(string d)
        {
            GraphicsPathEx path = new GraphicsPathEx();
            List<string> t = Regex.Matches(d, "[A-Za-z]|-?(?:\\d+\\.?\\d*|\\.\\d+)(?:[eE][-+]?\\d+)?").Cast<Match>().Select(m => m.Value).ToList();
            int i = 0;
            char cmd = 'M', last = ' ';
            PointF cur = PointF.Empty, start = PointF.Empty, ctrl = PointF.Empty;
            Func<float> num = () => float.Parse(t[i++], System.Globalization.CultureInfo.InvariantCulture);
            while (i < t.Count)
            {
                if (char.IsLetter(t[i][0]))
                {
                    cmd = t[i][0];
                    i++;
                    if (cmd == 'Z' || cmd == 'z') { path.Inner.CloseFigure(); cur = start; last = 'Z'; continue; }
                }
                bool rel = char.IsLower(cmd);
                Func<PointF> point = () => { float x = num(), y = num(); return rel ? new PointF(cur.X + x, cur.Y + y) : new PointF(x, y); };
                switch (char.ToUpper(cmd))
                {
                    case 'M':
                        cur = start = point();
                        path.Inner.StartFigure();
                        cmd = rel ? 'l' : 'L';
                        break;
                    case 'L': { PointF p = point(); path.Inner.AddLine(cur, p); cur = p; break; }
                    case 'H': { float x = num(); PointF p = new PointF(rel ? cur.X + x : x, cur.Y); path.Inner.AddLine(cur, p); cur = p; break; }
                    case 'V': { float y = num(); PointF p = new PointF(cur.X, rel ? cur.Y + y : y); path.Inner.AddLine(cur, p); cur = p; break; }
                    case 'C':
                    {
                        PointF c1 = point(), c2 = point(), p = point();
                        path.Inner.AddBezier(cur, c1, c2, p);
                        ctrl = c2; cur = p;
                        break;
                    }
                    case 'S':
                    {
                        PointF c1 = (last == 'C' || last == 'S') ? new PointF(2 * cur.X - ctrl.X, 2 * cur.Y - ctrl.Y) : cur;
                        PointF c2 = point(), p = point();
                        path.Inner.AddBezier(cur, c1, c2, p);
                        ctrl = c2; cur = p;
                        break;
                    }
                    default: i++; break;
                }
                last = char.ToUpper(cmd);
            }
            return path;
        }

        // Draws the AK logo filling the given rectangle, keeping its proportions
        public static void DrawMark(Graphics g, Rectangle r, Color color)
        {
            float scale = Math.Min(r.Width / MarkBox.Width, r.Height / MarkBox.Height);
            float ox = r.X + (r.Width - MarkBox.Width * scale) / 2, oy = r.Y + (r.Height - MarkBox.Height * scale) / 2;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (SolidBrush b = new SolidBrush(color))
            using (System.Drawing.Drawing2D.Matrix m = new System.Drawing.Drawing2D.Matrix())
            {
                m.Translate(ox, oy);
                m.Scale(scale, scale);
                m.Translate(-MarkBox.X, -MarkBox.Y);
                foreach (string d in MarkPaths)
                    using (GraphicsPathEx p = Path(d)) { p.Inner.Transform(m); g.FillPath(b, p.Inner); }
            }
        }

        // The app icon, built into the exe from assets/icon.png
        static Image appIcon;
        static bool appIconTried;
        public static Image AppIcon
        {
            get
            {
                if (!appIconTried)
                {
                    appIconTried = true;
                    try
                    {
                        using (Stream s = typeof(Brand).Assembly.GetManifestResourceStream("icon.png"))
                            if (s != null) using (Image i = Image.FromStream(s)) appIcon = new Bitmap(i);
                    }
                    catch { appIcon = null; }
                }
                return appIcon;
            }
        }

        static bool DrawAppIcon(Graphics g, float x0, float y0, float S)
        {
            Image i = AppIcon;
            if (i == null) return false;
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
            g.DrawImage(i, x0, y0, S, S);
            return true;
        }

        // The LaunchWick icon, or the drawn flame when the icon is missing
        public static void DrawFlame(Graphics g, Rectangle r, Color flame, Color core, Color wick)
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            float S = Math.Min(r.Width, r.Height), x0 = r.X + (r.Width - S) / 2, y0 = r.Y + (r.Height - S) / 2;
            if (DrawAppIcon(g, x0, y0, S)) return;
            // One shape in one colour, the same flame as the app icon
            using (System.Drawing.Drawing2D.GraphicsPath outer = FlameShape(x0, y0, S, 0.47f, 0.88f, 0.48f, 0.78f, 0.13f))
            using (SolidBrush fb = new SolidBrush(flame))
                g.FillPath(fb, outer);
        }

        static System.Drawing.Drawing2D.GraphicsPath FlameShape(float x0, float y0, float S, float cx, float by, float w, float h, float lean)
        {
            Func<float, float, PointF> P = (x, y) => new PointF(x0 + x * S, y0 + y * S);
            PointF bottom = P(cx, by), tip = P(cx + lean, by - h), L = P(cx - w / 2, by - h * 0.32f), R = P(cx + w / 2, by - h * 0.32f);
            System.Drawing.Drawing2D.GraphicsPath p = new System.Drawing.Drawing2D.GraphicsPath();
            p.AddBezier(bottom, P(cx + w * 0.30f, by), P(cx + w / 2, by - h * 0.12f), R);
            p.AddBezier(R, P(cx + w / 2, by - h * 0.58f), P(cx + lean + w * 0.05f, by - h * 0.80f), tip);
            p.AddBezier(tip, P(cx + lean - w * 0.12f, by - h * 0.72f), P(cx - w / 2, by - h * 0.62f), L);
            p.AddBezier(L, P(cx - w / 2, by - h * 0.12f), P(cx - w * 0.30f, by), bottom);
            p.CloseFigure();
            return p;
        }
    }

    // Keeps the GraphicsPath name free for the System.Drawing type
    class GraphicsPathEx : IDisposable
    {
        public readonly System.Drawing.Drawing2D.GraphicsPath Inner = new System.Drawing.Drawing2D.GraphicsPath(System.Drawing.Drawing2D.FillMode.Winding);
        public void Dispose() { Inner.Dispose(); }
    }

    // A control that paints the flame or the AK logo in the theme colours
    class Emblem : Control
    {
        readonly bool flame;
        public Emblem(bool flame, int size)
        {
            this.flame = flame;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Size = new Size(Look.S(size), Look.S(size));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Rectangle r = ClientRectangle;
            if (flame) Brand.DrawFlame(e.Graphics, r, Look.Accent, Parent != null ? Parent.BackColor : Look.Paper, Look.Ink);
            else Brand.DrawMark(e.Graphics, r, Look.Ink);
        }
    }

    // ---------- installing ----------

    static class Installer
    {
        public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "LaunchWick");
        public static string Exe { get { return Path.Combine(Dir, "LaunchWick.exe"); } }
        const string uninstallKey = "Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\LaunchWick";
        static string Shortcut { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "LaunchWick.lnk"); } }

        public static bool IsInstalledCopy
        {
            get { return string.Equals(Path.GetFullPath(Application.ExecutablePath), Path.GetFullPath(Exe), StringComparison.OrdinalIgnoreCase); }
        }

        public static bool IsInstalled { get { return File.Exists(Exe); } }

        // True when this exe is the very one that is installed, so there is nothing to update
        public static bool UpToDate
        {
            get
            {
                try { return IsInstalled && new FileInfo(Exe).Length == new FileInfo(Application.ExecutablePath).Length && File.ReadAllBytes(Exe).SequenceEqual(File.ReadAllBytes(Application.ExecutablePath)); }
                catch { return false; }
            }
        }

        // Copies this exe into the user's programs folder and registers it like any installed app
        public static void Install(string root, bool startup)
        {
            CloseRunning();
            Directory.CreateDirectory(Dir);
            File.Copy(Application.ExecutablePath, Exe, true);

            MakeShortcut(Shortcut, Exe);
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(uninstallKey))
            {
                k.SetValue("DisplayName", "LaunchWick");
                k.SetValue("DisplayVersion", Brand.Version);
                k.SetValue("Publisher", Brand.Author);
                k.SetValue("DisplayIcon", Exe);
                k.SetValue("InstallLocation", Dir);
                k.SetValue("URLInfoAbout", Brand.Site);
                k.SetValue("UninstallString", "\"" + Exe + "\" --uninstall");
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                k.SetValue("EstimatedSize", (int)(new FileInfo(Exe).Length / 1024), RegistryValueKind.DWord);
            }
            Startup.Set(startup, Exe);

            State s = State.Load();
            s.Root = root;
            s.Save();
        }

        public static void Uninstall()
        {
            if (!UI.Ask(null, "Remove LaunchWick from this PC? Your bats and projects stay where they are.", "Remove", true)) return;
            bool settings = UI.Ask(null, "Also delete LaunchWick's settings (sections, theme, position)?", "Delete settings", true, "Keep settings");
            Startup.Set(false, Exe);
            try { File.Delete(Shortcut); } catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(uninstallKey, false); } catch { }
            if (settings) try { Directory.Delete(State.Dir, true); } catch { }
            // The exe cannot delete its own folder while it runs, so a short-lived console does it after
            Process.Start(new ProcessStartInfo("cmd.exe", "/c timeout /t 2 /nobreak >nul & rmdir /s /q \"" + Dir + "\"") { CreateNoWindow = true, UseShellExecute = false });
        }

        static void CloseRunning()
        {
            foreach (Process p in Process.GetProcessesByName("LaunchWick"))
            {
                if (p.Id == Process.GetCurrentProcess().Id) continue;
                try { p.CloseMainWindow(); if (!p.WaitForExit(2000)) p.Kill(); p.WaitForExit(2000); } catch { }
            }
        }

        static void MakeShortcut(string path, string target)
        {
            try
            {
                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                object shell = Activator.CreateInstance(shellType);
                object link = shellType.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { path });
                Type t = link.GetType();
                t.InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, link, new object[] { target });
                t.InvokeMember("WorkingDirectory", System.Reflection.BindingFlags.SetProperty, null, link, new object[] { Path.GetDirectoryName(target) });
                t.InvokeMember("Description", System.Reflection.BindingFlags.SetProperty, null, link, new object[] { "One panel that ships every project" });
                t.InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, link, null);
            }
            catch { }
        }
    }

    class InstallDialog : Dialog
    {
        TextBox folder;
        CheckBox startup;
        public string Root { get { return folder.Text.Trim(); } }
        public bool StartWithWindows { get { return startup.Checked; } }

        public InstallDialog(string suggestedRoot, bool update) : base(update ? "Update LaunchWick" : "Install LaunchWick")
        {
            FlowLayoutPanel words = UI.Strip(FlowDirection.TopDown);
            Label name = UI.Text("LaunchWick " + Brand.Version, new Font(Look.Bold.FontFamily, 13f), Look.Ink);
            Label line = UI.Text("One panel that ships every project", Look.Body, Look.Muted);
            words.Controls.AddRange(new Control[] { name, line });
            Body.Controls.Add(words);

            Body.Controls.Add(Heading("Projects folder", false));
            FlowLayoutPanel row = UI.Strip(FlowDirection.LeftToRight);
            folder = new TextBox { Text = suggestedRoot };
            Button browse = UI.TextButton("Change", false);
            browse.Click += (s, e) =>
            {
                using (FolderBrowserDialog f = new FolderBrowserDialog { SelectedPath = folder.Text, Description = "The folder that holds your project folders" })
                    if (f.ShowDialog(this) == DialogResult.OK) folder.Text = f.SelectedPath;
            };
            row.Controls.AddRange(new Control[] { new Frame(folder, Look.S(320), Look.InputHeight, true), browse });
            Body.Controls.Add(row);

            startup = new Tick { Text = "Start with Windows", Checked = true, Margin = Look.P(0, 12, 0, 0) };
            Body.Controls.Add(startup);
            Label where = UI.Text("Installs for you only, into " + Installer.Dir + ". No admin rights needed.", Look.Body, Look.Muted);
            where.Margin = Look.P(0, 12, 0, 0);
            Body.Controls.Add(where);

            Button install = UI.TextButton(update ? "Update" : "Install", true);
            install.Click += (s, e) =>
            {
                if (!Directory.Exists(Root)) { UI.Say(this, "Pick a folder that exists."); return; }
                DialogResult = DialogResult.OK;
            };
            Button cancel = UI.TextButton("Cancel", false);
            cancel.DialogResult = DialogResult.Cancel;
            Body.Controls.Add(Buttons(install, cancel));
            AcceptButton = install;
            CancelButton = cancel;
        }
    }

    // ---------- state ----------

    class State
    {
        public string Theme = "Default";
        public List<string> Categories = Kinds.Order(null);
        public string Corner = "BottomLeft";
        // Gap in pixels from the nearest screen edge, across and up or down
        public int PadX = 16, PadY = 16;
        public int? Left, Bottom;
        public bool Collapsed;
        public List<string> Projects;
        public string Root;
        // The phone remote: off until you turn it on, with your Cloudflare Access team and app
        public bool Remote;
        public string RemoteTeam = "", RemoteAud = "", RemoteUrl = "";
        // The phones paired with the LaunchWick app, and the relay new ones will use
        public List<Phone> Phones = new List<Phone>();
        public string RelayHost = "";
        // Notifications on this PC, and the projects they already told about
        public bool Notices = true;
        public List<string> Told = new List<string>();

        public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LaunchWick");
        static readonly string file = Path.Combine(Dir, "state.json");

        public static State Load()
        {
            State s = new State();
            // Settings from when this was called Cockpit or Control Panel
            if (!File.Exists(file))
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                foreach (string old in new[] { "Cockpit", "ProjectsControlPanel" })
                {
                    string oldFile = Path.Combine(local, old, "state.json");
                    if (File.Exists(oldFile)) { Directory.CreateDirectory(Dir); File.Copy(oldFile, file); break; }
                }
            }
            if (!File.Exists(file)) return s;
            try
            {
                Dictionary<string, object> d = new JavaScriptSerializer().DeserializeObject(File.ReadAllText(file)) as Dictionary<string, object>;
                if (d == null) return s;
                object v;
                if (d.TryGetValue("theme", out v) && v is string) s.Theme = ((string)v == "Cockpit" || string.Equals((string)v, "LaunchWick", StringComparison.OrdinalIgnoreCase)) ? "Default" : (string)v;
                if (d.TryGetValue("corner", out v) && v is string) s.Corner = (string)v;
                if (d.TryGetValue("padX", out v) && v != null) s.PadX = Math.Max(0, Convert.ToInt32(v));
                if (d.TryGetValue("padY", out v) && v != null) s.PadY = Math.Max(0, Convert.ToInt32(v));
                if (d.TryGetValue("left", out v) && v != null) s.Left = Convert.ToInt32(v);
                if (d.TryGetValue("bottom", out v) && v != null) s.Bottom = Convert.ToInt32(v);
                if (d.TryGetValue("collapsed", out v) && v is bool) s.Collapsed = (bool)v;
                if (d.TryGetValue("root", out v) && v is string) s.Root = (string)v;
                if (d.TryGetValue("remote", out v) && v is bool) s.Remote = (bool)v;
                if (d.TryGetValue("remoteTeam", out v) && v is string) s.RemoteTeam = (string)v;
                if (d.TryGetValue("remoteAud", out v) && v is string) s.RemoteAud = (string)v;
                if (d.TryGetValue("remoteUrl", out v) && v is string) s.RemoteUrl = (string)v;
                if (d.TryGetValue("relayHost", out v) && v is string) s.RelayHost = (string)v;
                if (d.TryGetValue("phones", out v) && v is object[])
                    foreach (Dictionary<string, object> p in ((object[])v).OfType<Dictionary<string, object>>())
                        s.Phones.Add(new Phone { Name = Convert.ToString(p["name"]), Key = Convert.ToString(p["key"]), Host = Convert.ToString(p["host"]) });
                if (d.TryGetValue("notices", out v) && v is bool) s.Notices = (bool)v;
                s.Told = Strings(d, "told") ?? s.Told;
                List<string> cats = Strings(d, "categories");
                s.Categories = Kinds.Order(cats);
                object version;
                if (d.TryGetValue("version", out version) && Convert.ToInt32(version) == 3) s.Projects = Strings(d, "projects");
            }
            catch { }
            return s;
        }

        static List<string> Strings(Dictionary<string, object> d, string key)
        {
            object v;
            if (!d.TryGetValue(key, out v) || v == null) return null;
            if (v is string) return new List<string> { (string)v };
            object[] a = v as object[];
            return a == null ? null : a.Select(x => Convert.ToString(x)).ToList();
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                Dictionary<string, object> d = new Dictionary<string, object>();
                d["version"] = 3;
                d["theme"] = Theme;
                d["categories"] = Categories;
                d["corner"] = Corner;
                d["padX"] = PadX;
                d["padY"] = PadY;
                d["left"] = Left;
                d["bottom"] = Bottom;
                d["collapsed"] = Collapsed;
                d["projects"] = Projects;
                if (Root != null) d["root"] = Root;
                d["remote"] = Remote;
                d["remoteTeam"] = RemoteTeam;
                d["remoteAud"] = RemoteAud;
                d["remoteUrl"] = RemoteUrl;
                d["relayHost"] = RelayHost;
                d["notices"] = Notices;
                d["told"] = Told;
                d["phones"] = Phones.Select(p => new Dictionary<string, object> { { "name", p.Name }, { "key", p.Key }, { "host", p.Host } }).ToList();
                File.WriteAllText(file, new JavaScriptSerializer().Serialize(d));
            }
            catch { }
        }
    }

    // ---------- projects ----------

    class ActionItem
    {
        public string Verb, Label, Path, Builtin, Repo;
        public string Tool; // the program that Open uses
        public List<ActionItem> Builds; // what "All builds" runs, in order
    }

    class Changes
    {
        public bool IsRepo;
        public int Files, Ahead;
    }

    // The project kinds LaunchWick knows. Each kind decides which actions a project gets.
    static class Kinds
    {
        public static readonly string[] All = { "Suites", "Websites", "Games", "Apps", "Web apps", "Other" };

        static readonly Dictionary<string, string> about = new Dictionary<string, string>
        {
            { "Suites", "A folder of several repos: open each one in its editor, commit and discard them, or all at once." },
            { "Websites", "A site with a worker: open its code or its link, run, commit, discard, publish, set access and unveil." },
            { "Games", "A Unity or Unreal project: open it in its engine, commit and discard. A Unity game builds its APK too." },
            { "Apps", "An Android, .NET, iOS, Flutter or React Native app: open it in Android Studio or a code editor, run, build, commit and discard." },
            { "Web apps", "A Cloudflare worker: open its code or its link, run and deploy." },
            { "Other", "Any git repo: commit and discard once it is linked to GitHub, and run if it has a dev script." },
        };

        public static string Describe(string kind) { string t; return about.TryGetValue(kind, out t) ? t : ""; }

        // What a folder looks like, or null when LaunchWick has nothing to offer it
        public static string Detect(string folder)
        {
            if (!Directory.Exists(folder)) return null;
            bool repo = Projects.IsRepo(folder);
            if (!repo && Projects.Repos(folder).Count >= 2) return "Suites";
            if (Projects.IsGame(folder)) return "Games";
            if (Projects.AppType(folder) != null) return "Apps";
            string worker = Projects.WorkerName(folder);
            // A website is a site project (a dev script or an Astro config) with a worker; a bare worker is a web app, repo or not
            bool siteProject = Projects.HasDevScriptIn(folder) || Directory.GetFiles(folder, "astro.config.*").Length > 0;
            if (repo && worker != null && siteProject) return "Websites";
            if (worker != null) return "Web apps";
            if (Projects.AndroidProject(folder) != null || Projects.DotNetProject(folder) != null) return "Apps";
            if (!repo && Projects.Games(folder).Count > 0) return "Games";
            if (repo || Projects.HasDevScriptIn(folder)) return "Other";
            return null;
        }

        // Section names from earlier versions
        public static string FromOld(string name)
        {
            if (All.Contains(name)) return name;
            if (name == "Sites") return "Websites";
            return null;
        }

        // Keeps the saved order of the known kinds and adds any that are missing
        public static List<string> Order(IEnumerable<string> saved)
        {
            List<string> order = new List<string>();
            if (saved != null) foreach (string c in saved) { string k = FromOld(c); if (k != null && !order.Contains(k)) order.Add(k); }
            foreach (string k in All) if (!order.Contains(k)) order.Add(k);
            return order;
        }
    }

    static class Projects
    {
        public static string Root;
        public const string ControlsFolder = "Controls";

        // Bats that are helpers, not actions
        static readonly string[] skip = { "Commit Message.bat", "Check Metadata.bat", "LaunchWick v1.bat", "Cockpit.bat", "Control Panel.bat" };
        static readonly string[] verbOrder = { "Open link", "Open", "Run", "Build", "Install", "Commit", "Discard", "Publish", "Deploy", "Access", "Set", "Take", "Unveil" };

        public static IEnumerable<string> Folders()
        {
            return Directory.GetDirectories(Root).Select(p => System.IO.Path.GetFileName(p))
                .Where(n => !n.StartsWith(".") && !n.StartsWith("_")).OrderBy(n => n, StringComparer.OrdinalIgnoreCase);
        }

        public static bool IsRepo(string folder) { return Directory.Exists(System.IO.Path.Combine(folder, ".git")) || File.Exists(System.IO.Path.Combine(folder, ".git")); }

        // A repo with an origin to push to. Before that, Commit could not push and Discard could throw away the only copy.
        public static bool IsLinked(string repo)
        {
            string config = System.IO.Path.Combine(repo, ".git", "config");
            try { if (File.Exists(config)) return Regex.IsMatch(File.ReadAllText(config), "(?m)^\\s*\\[remote \"origin\"\\]"); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            // A worktree or submodule keeps its config elsewhere, and git can be writing this one right now
            return Git(repo, "remote get-url origin") != null;
        }

        public static List<string> LinkedRepos(string folder) { return Repos(folder).Where(IsLinked).ToList(); }

        public static int VerbRank(string verb)
        {
            for (int i = 0; i < verbOrder.Length; i++) if (verb.StartsWith(verbOrder[i])) return i;
            return 100;
        }

        // "Deploy" becomes "Deploy Portfolio". A bat that already names its project keeps its own name.
        public static string Named(string verb, string project)
        {
            return verb.IndexOf(project, StringComparison.OrdinalIgnoreCase) >= 0 ? verb : verb + " " + project;
        }

        // One app of a suite is named with its suite: "HabitHell of VitaGrade". The app that has the suite's own name stays as it is.
        public static string OfSuite(string label, string project)
        {
            bool own = label.Equals(project, StringComparison.OrdinalIgnoreCase) || label.StartsWith(project + " ", StringComparison.OrdinalIgnoreCase);
            return IsAll(label) || own || !IsSuite(project) ? label : label + " of " + project;
        }

        // A phone app with a folder of its own, like LaunchWickMobile, is "LaunchWick Mobile" in Build, as an app with an android folder is.
        // Install is only for phones, so there it is "LaunchWick".
        static string PhoneName(string name, string ending)
        {
            return Regex.Replace(name, "(?<=[a-z0-9])[ -]?Mobile$", ending);
        }

        static bool IsAll(string label)
        {
            return label.Equals("All", StringComparison.OrdinalIgnoreCase) || label.StartsWith("All ", StringComparison.OrdinalIgnoreCase);
        }

        static bool IsSuite(string project)
        {
            string folder = System.IO.Path.Combine(Root, project);
            return !IsRepo(folder) && Repos(folder).Count >= 2;
        }

        // What an action is called while it runs: "Build HabitHell of VitaGrade" for one app of a suite, "Build VitaGrade" for all of them
        public static string Title(ActionItem a, string project)
        {
            return a.Verb == "Build" && !IsAll(a.Label) && IsSuite(project) ? "Build " + OfSuite(a.Label, project) : Named(a.Verb, project);
        }

        public static List<ActionItem> Actions(string project, string kind)
        {
            List<ActionItem> bats = new List<ActionItem>();
            string folder = System.IO.Path.Combine(Root, project);

            // "Verb Project.bat" next to the projects, from before the Controls folders
            foreach (string f in Directory.GetFiles(Root, "*.bat"))
            {
                if (skip.Contains(System.IO.Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)) continue;
                Match m = Regex.Match(System.IO.Path.GetFileNameWithoutExtension(f), "^(Set Password|Take Offline|\\S+) (.+)$");
                if (m.Success && m.Groups[2].Value == project) bats.Add(new ActionItem { Verb = m.Groups[1].Value, Label = project, Path = f });
            }
            if (!Directory.Exists(folder)) return bats;

            // Your own bats in the project's Controls folder, and older ones loose in the project folder
            List<string> files = new List<string>(Directory.GetFiles(folder, "*.bat"));
            string controls = System.IO.Path.Combine(folder, ControlsFolder);
            if (Directory.Exists(controls)) files.AddRange(Directory.GetFiles(controls, "*.bat"));
            foreach (string f in files)
            {
                if (skip.Contains(System.IO.Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)) continue;
                string name = System.IO.Path.GetFileNameWithoutExtension(f);
                Match m = Regex.Match(name, "^(Set Password|Take Offline|Run|Build|Install|Commit|Discard|Publish|Unveil|Deploy|Open)(?: (.+))?$");
                if (name.StartsWith("Commit All ")) bats.Add(new ActionItem { Verb = "Commit", Label = "All repos, one after another", Path = f });
                else if (m.Success) bats.Add(new ActionItem { Verb = m.Groups[1].Value, Label = m.Groups[2].Success ? m.Groups[2].Value : project, Path = f });
                else bats.Add(new ActionItem { Verb = name, Label = name, Path = f });
            }

            // The actions every project of this kind gets, where the folder supports them
            List<ActionItem> list = new List<ActionItem>();
            kind = kind ?? Kinds.Detect(folder) ?? "Other";
            bool repo = IsRepo(folder);
            List<string> repos = Repos(folder), linked = repos.Where(IsLinked).ToList();
            string worker = WorkerName(folder);

            list.AddRange(Opens(folder, repos));
            List<string> apks = Android.Newest(folder);
            foreach (string apk in apks)
                list.Add(new ActionItem { Verb = "Install", Label = PhoneName(System.IO.Path.GetFileNameWithoutExtension(apk), ""), Builtin = "install", Repo = apk });
            // An Android app or game has Install before its first build too, and then says that it needs one
            foreach (string app in Games(folder).Where(IsAndroidGame).Concat(new[] { folder }.Concat(repos).Where(a => AndroidBuild(a) != null)).Distinct(StringComparer.OrdinalIgnoreCase))
                if (!apks.Any(apk => apk.StartsWith(app + "\\", StringComparison.OrdinalIgnoreCase)))
                    list.Add(new ActionItem { Verb = "Install", Label = PhoneName(System.IO.Path.GetFileName(app), ""), Builtin = "install", Repo = app });
            if (HasDevScript(folder)) list.Add(new ActionItem { Verb = "Run", Label = project, Builtin = "run", Repo = folder });
            foreach (string r in linked)
            {
                string label = repo ? project : System.IO.Path.GetFileName(r);
                list.Add(new ActionItem { Verb = "Commit", Label = label, Builtin = "commit", Repo = r });
                list.Add(new ActionItem { Verb = "Discard", Label = label, Builtin = "discard", Repo = r });
            }
            if (linked.Count > 1)
            {
                list.Add(new ActionItem { Verb = "Commit", Label = "All repos with changes", Builtin = "commit-all", Repo = folder });
                list.Add(new ActionItem { Verb = "Discard", Label = "All repos with changes", Builtin = "discard-all", Repo = folder });
            }
            if (kind == "Websites" && repo && linked.Count > 0)
            {
                bool branches = Git(folder, "rev-parse --verify --quiet refs/heads/develop") != null && Git(folder, "rev-parse --verify --quiet refs/heads/main") != null;
                if (branches) list.Add(new ActionItem { Verb = "Publish", Label = project, Builtin = "publish", Repo = folder });
            }
            // One button sets who gets in: a password, everyone (the site is unveiled), or no one
            if ((kind == "Websites" || kind == "Web apps") && UsesUnlockCode(folder))
                list.Add(new ActionItem { Verb = "Access", Label = project, Builtin = "access", Repo = folder });
            // The live address of a site or web app
            if (kind == "Websites" || kind == "Web apps")
            {
                string url = SiteUrl(folder);
                if (url != null) list.Add(new ActionItem { Verb = "Open link", Label = url, Builtin = "link", Repo = url });
            }
            if (kind == "Apps")
            {
                string type = AppType(folder);
                if (type == "Flutter") list.Add(new ActionItem { Verb = "Run", Label = project, Builtin = "flutter", Repo = folder });
                else if (type == "React Native" && HasScript(folder, "start") && !HasDevScript(folder)) list.Add(new ActionItem { Verb = "Run", Label = project, Builtin = "npm-start", Repo = folder });
            }
            // Every Unity game builds, with the build method in its own code or with the one LaunchWick brings
            List<string> unity = Games(folder).Where(g => UnityVersion(g) != null && (UnityBuild(g) != null || HasScene(g))).ToList();
            foreach (string g in unity) list.Add(new ActionItem { Verb = "Build", Label = System.IO.Path.GetFileName(g) + " APK", Builtin = "build-unity", Repo = g });
            // Android and .NET apps build without a bat, here or in the repos of a suite
            foreach (string app in new[] { folder }.Concat(repos).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string name = System.IO.Path.GetFileName(app), android = AndroidBuild(app);
                if (DotNetProject(app) != null) list.Add(new ActionItem { Verb = "Build", Label = name, Builtin = "build-dotnet", Repo = app });
                if (android != null) list.Add(new ActionItem { Verb = "Build", Label = android == app ? PhoneName(name, " Mobile") : name + " Mobile", Builtin = "build-android", Repo = app });
            }
            // A finished app runs without a bat too: the exe a build left in its folder, or its page while there is none
            if ((kind == "Apps" || kind == "Suites") && !list.Any(a => a.Verb == "Run"))
                foreach (string app in new[] { folder }.Concat(repos).Distinct(StringComparer.OrdinalIgnoreCase))
                    if (AppToRun(app) != null) list.Add(new ActionItem { Verb = "Run", Label = System.IO.Path.GetFileName(app), Builtin = "run-app", Repo = app });
            if (kind == "Web apps" && worker != null)
            {
                if (!HasDevScript(folder)) list.Add(new ActionItem { Verb = "Run", Label = project, Builtin = "run-worker", Repo = folder });
                list.Add(new ActionItem { Verb = "Deploy", Label = project, Builtin = "deploy", Repo = folder });
            }

            // Your bats add to these; where one does the same job as a built-in action, the built-in one shows
            HashSet<string> builtIn = new HashSet<string>(list.Where(a => a.Verb != "Build").Select(a => a.Verb));
            if (builtIn.Contains("Access")) builtIn.Add("Set Password");
            // A project can have more builds than the built-in ones, so there only the bats for the same app make way
            Func<ActionItem, string> built = a => a.Label.Replace(" ", "").ToLowerInvariant();
            HashSet<string> builtApps = new HashSet<string>(list.Where(a => a.Verb == "Build").Select(built));
            // "Build APK" and "Build <game>" are the same job as the build of that game
            foreach (string g in unity) builtApps.Add(System.IO.Path.GetFileName(g).Replace(" ", "").ToLowerInvariant());
            if (unity.Contains(folder)) builtApps.Add("apk");
            list.AddRange(bats.Where(b => !builtIn.Contains(b.Verb) && !(b.Verb == "Build" && builtApps.Contains(built(b)))));

            // Several builds can run in one go, unless a "Build All" bat of your own does that.
            // LaunchWick's own build goes last: accepting its update closes this copy, and the builds still waiting with it.
            List<ActionItem> builds = list.Where(a => a.Verb == "Build").ToList();
            if (builds.Count > 1 && !builds.Any(a => a.Label.Equals("All", StringComparison.OrdinalIgnoreCase) || a.Label.StartsWith("All ", StringComparison.OrdinalIgnoreCase)))
                list.Add(new ActionItem { Verb = "Build", Label = "All builds", Builtin = "build-all", Repo = folder,
                    Builds = builds.OrderBy(a => a.Label == Program.Name).ThenBy(a => a.Label).ToList() });
            return list;
        }

        public const string FlagsFile = "src\\data\\flags.ts";

        // The address a site lives at: Astro's site setting, a package homepage, or the worker's route or custom domain
        public static string SiteUrl(string folder)
        {
            foreach (string n in new[] { "astro.config.mjs", "astro.config.ts", "astro.config.js" })
            {
                string p = System.IO.Path.Combine(folder, n);
                if (!File.Exists(p)) continue;
                Match m = Regex.Match(File.ReadAllText(p), "\\bsite\\s*:\\s*['\"`](https?://[^'\"`]+)['\"`]");
                if (m.Success) return m.Groups[1].Value;
            }
            string pkg = System.IO.Path.Combine(folder, "package.json");
            if (File.Exists(pkg))
            {
                Match m = Regex.Match(File.ReadAllText(pkg), "\"homepage\"\\s*:\\s*\"(https?://[^\"]+)\"");
                if (m.Success) return m.Groups[1].Value;
            }
            foreach (string n in new[] { "wrangler.jsonc", "wrangler.json", "wrangler.toml" })
            {
                string p = System.IO.Path.Combine(folder, n);
                if (!File.Exists(p)) continue;
                string text = File.ReadAllText(p);
                Match m = Regex.Match(text, "\\b(?:pattern|route)\"?\\s*[:=]\\s*\"([^\"]+)\"");
                if (!m.Success) m = Regex.Match(text, "\"?routes\"?\\s*[:=]\\s*\\[\\s*\"([^\"]+)\"");
                if (!m.Success) continue;
                string host = m.Groups[1].Value.Replace("/*", "").Replace("*.", "").TrimEnd(new[] { '/' });
                return host.StartsWith("http") ? host : "https://" + host;
            }
            return null;
        }

        // What kind of app a folder holds, or null when it is not one
        public static string AppType(string folder)
        {
            Func<string, bool> has = n => File.Exists(System.IO.Path.Combine(folder, n));
            if (has("pubspec.yaml")) return "Flutter";
            string pkg = System.IO.Path.Combine(folder, "package.json");
            if (File.Exists(pkg) && File.ReadAllText(pkg).Contains("\"react-native\"")) return "React Native";
            if (IsGradle(folder)) return "Android";
            try
            {
                if (Directory.GetDirectories(folder, "*.xcodeproj").Length > 0 || Directory.GetDirectories(folder, "*.xcworkspace").Length > 0) return "iOS";
            }
            catch { }
            return null;
        }

        // Every program a project opens in, found from its files: a game in its engine, an Android app in Android Studio,
        // and a .NET app or a site in a code editor. An app made of an Android and a Windows part gets both.
        static List<ActionItem> Opens(string folder, List<string> repos)
        {
            List<ActionItem> list = new List<ActionItem>();
            Action<string, string, string, string> add = (app, tool, builtin, path) =>
                list.Add(new ActionItem { Verb = "Open", Label = System.IO.Path.GetFileName(app) + " (" + tool + ")", Tool = tool, Builtin = builtin, Repo = path });
            foreach (string g in Games(folder)) add(g, Engine(g), "open", g);
            foreach (string app in new[] { folder }.Concat(repos).Distinct(StringComparer.OrdinalIgnoreCase).Where(a => !IsGame(a)))
            {
                string android = AndroidProject(app), net = DotNetProject(app);
                if (android != null) add(app, "Android Studio", "studio", android);
                if (net != null) add(app, CodeEditors.Name(CodeEditors.Find(false)), "code", net);
                else if (HasDevScript(app) || WorkerName(app) != null) add(app, CodeEditors.Name(CodeEditors.Find(true)), "code-folder", app);
            }
            return list;
        }

        static bool IsGradle(string folder)
        {
            return new[] { "build.gradle", "build.gradle.kts", "settings.gradle", "settings.gradle.kts" }.Any(n => File.Exists(System.IO.Path.Combine(folder, n)));
        }

        // The folder Android Studio should open: the app itself, or the android folder inside it
        public static string AndroidProject(string folder)
        {
            string type = AppType(folder);
            if (type == "Android") return folder;
            string android = System.IO.Path.Combine(folder, "android");
            if (type == "Flutter" || type == "React Native") return Directory.Exists(android) ? android : null;
            return IsGradle(android) ? android : null;
        }

        // The Gradle project of an Android app that LaunchWick can build, or null. Flutter and React Native have their own tools.
        public static string AndroidBuild(string folder)
        {
            string type = AppType(folder), android = AndroidProject(folder);
            if (android == null || type == "Flutter" || type == "React Native") return null;
            return File.Exists(System.IO.Path.Combine(android, "gradlew.bat")) && IsGradle(System.IO.Path.Combine(android, "app")) ? android : null;
        }

        // The .csproj of a .NET app, in the folder itself or in its windows folder, or null.
        // Unity writes .csproj files too, and a library has no exe to start.
        public static string DotNetProject(string folder)
        {
            try
            {
                if (IsGame(folder)) return null;
                foreach (string dir in new[] { folder, System.IO.Path.Combine(folder, "windows") })
                {
                    if (!Directory.Exists(dir)) continue;
                    string[] apps = Directory.GetFiles(dir, "*.csproj").Where(f => Regex.IsMatch(File.ReadAllText(f), "<OutputType>\\s*(Win)?Exe\\s*</OutputType>", RegexOptions.IgnoreCase)).ToArray();
                    if (apps.Length == 1) return apps[0];
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return null;
        }

        // What Run starts for an app: the exe a build put in its folder, else the page it is made of, else nothing.
        // LaunchWick itself is running already.
        public static string AppToRun(string folder)
        {
            string project = DotNetProject(folder);
            if (project != null)
            {
                Match named = Regex.Match(File.ReadAllText(project), "<AssemblyName>\\s*([^<$]+?)\\s*</AssemblyName>");
                string name = named.Success ? named.Groups[1].Value : System.IO.Path.GetFileNameWithoutExtension(project);
                string exe = System.IO.Path.Combine(folder, name + ".exe");
                if (name == Program.Name) return null;
                if (File.Exists(exe)) return exe;
            }
            string page = System.IO.Path.Combine(folder, "index.html");
            return File.Exists(page) && !HasDevScript(folder) && WorkerName(folder) == null ? page : null;
        }

        static bool HasScript(string folder, string script)
        {
            string p = System.IO.Path.Combine(folder, "package.json");
            return File.Exists(p) && Regex.IsMatch(File.ReadAllText(p), "\"" + script + "\"\\s*:");
        }

        // Unity and Unreal projects: the folder itself, or the ones one level inside it
        public static List<string> Games(string folder)
        {
            if (IsGame(folder)) return new List<string> { folder };
            try { return Directory.GetDirectories(folder).Where(IsGame).OrderBy(p => p).ToList(); }
            catch { return new List<string>(); }
        }

        public static bool IsGame(string folder) { return UnityVersion(folder) != null || Uproject(folder) != null; }

        // A Unity game with an Android app id of its own. The id of a Unity template means nobody has set it up for Android.
        public static bool IsAndroidGame(string game)
        {
            string p = System.IO.Path.Combine(game, "ProjectSettings", "ProjectSettings.asset");
            if (UnityVersion(game) == null || !File.Exists(p)) return false;
            Match m = Regex.Match(File.ReadAllText(p), "(?m)^  applicationIdentifier:[ \\t]*\\r?\\n(?:    .*\\n)*?    Android: *(\\S+)");
            return m.Success && m.Groups[1].Value.IndexOf("unity.template", StringComparison.OrdinalIgnoreCase) < 0;
        }

        // The static method in a Unity game that builds its APK, as "Namespace.Class.Method", or null.
        // It is found by its name, in a script in an Editor folder that builds a player for Android.
        public static string UnityBuild(string game)
        {
            if (UnityVersion(game) == null) return null;
            try
            {
                foreach (string dir in EditorFolders(System.IO.Path.Combine(game, "Assets"), 4))
                    foreach (string f in Directory.GetFiles(dir, "*.cs").OrderBy(n => n))
                    {
                        string code = File.ReadAllText(f);
                        if (!code.Contains("BuildPipeline.BuildPlayer") || !code.Contains("BuildTarget.Android")) continue;
                        Match method = Regex.Match(code, "\\bstatic\\s+void\\s+(Apk|BuildApk|Android|BuildAndroid|BuildFromControls)\\s*\\(\\s*\\)", RegexOptions.IgnoreCase);
                        if (!method.Success) continue;
                        Match type = Regex.Matches(code.Substring(0, method.Index), "(?m)^\\s*(?:(?:public|internal|static|sealed|partial)\\s+)*class\\s+(\\w+)").Cast<Match>().LastOrDefault();
                        if (type == null) continue;
                        Match space = Regex.Match(code, "(?m)^\\s*namespace\\s+([\\w.]+)");
                        return (space.Success ? space.Groups[1].Value + "." : "") + type.Groups[1].Value + "." + method.Groups[1].Value;
                    }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return null;
        }

        // A Unity project without a single scene is a package or a test project, so there is no game to build
        static bool HasScene(string game)
        {
            try
            {
                string list = System.IO.Path.Combine(game, "ProjectSettings", "EditorBuildSettings.asset"), assets = System.IO.Path.Combine(game, "Assets");
                if (File.Exists(list) && Regex.IsMatch(File.ReadAllText(list), "(?m)^\\s+path: *\\S+\\.unity")) return true;
                return new[] { assets }.Concat(Folders(assets, 4)).Any(d => Directory.Exists(d) && Directory.EnumerateFiles(d, "*.unity").Any());
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return false;
        }

        static IEnumerable<string> EditorFolders(string folder, int levels) { return Folders(folder, levels).Where(d => System.IO.Path.GetFileName(d) == "Editor"); }

        // Only a few levels deep, because the assets of a game can be thousands of folders
        static IEnumerable<string> Folders(string folder, int levels)
        {
            if (!Directory.Exists(folder)) yield break;
            foreach (string d in Directory.GetDirectories(folder).OrderBy(n => n))
            {
                yield return d;
                if (levels > 1) foreach (string deeper in Folders(d, levels - 1)) yield return deeper;
            }
        }

        public static string UnityVersion(string folder)
        {
            string p = System.IO.Path.Combine(folder, "ProjectSettings", "ProjectVersion.txt");
            if (!File.Exists(p)) return null;
            Match m = Regex.Match(File.ReadAllText(p), "m_EditorVersion:\\s*(\\S+)");
            return m.Success ? m.Groups[1].Value : "unknown version";
        }

        public static string Uproject(string folder)
        {
            try { return Directory.GetFiles(folder, "*.uproject").FirstOrDefault(); }
            catch { return null; }
        }

        public static string Engine(string game)
        {
            string unity = UnityVersion(game);
            if (unity != null) return "Unity " + unity;
            Match m = Regex.Match(File.ReadAllText(Uproject(game)), "\"EngineAssociation\"\\s*:\\s*\"([^\"]*)\"");
            return m.Success && m.Groups[1].Value.Length > 0 && !m.Groups[1].Value.StartsWith("{") ? "Unreal " + m.Groups[1].Value : "Unreal";
        }

        public static bool HasDevScriptIn(string folder) { return HasDevScript(folder); }

        public static List<string> Repos(string folder)
        {
            if (IsRepo(folder)) return new List<string> { folder };
            try { return Directory.GetDirectories(folder).Where(IsRepo).OrderBy(p => p).ToList(); }
            catch { return new List<string>(); }
        }

        static bool HasDevScript(string folder)
        {
            string p = System.IO.Path.Combine(folder, "package.json");
            return File.Exists(p) && Regex.IsMatch(File.ReadAllText(p), "\"dev\"\\s*:");
        }

        public static string WorkerName(string folder)
        {
            foreach (string n in new[] { "wrangler.jsonc", "wrangler.json", "wrangler.toml" })
            {
                string p = System.IO.Path.Combine(folder, n);
                if (!File.Exists(p)) continue;
                string text = File.ReadAllText(p);
                Match m = n.EndsWith(".toml") ? Regex.Match(text, "(?m)^\\s*name\\s*=\\s*\"([^\"]+)\"") : Regex.Match(text, "\"name\"\\s*:\\s*\"([^\"]+)\"");
                if (m.Success) return m.Groups[1].Value;
            }
            return null;
        }

        // The same port for a project every time, because browsers keep saved data per port; the next free one when it is taken
        public static int LocalPort(string project)
        {
            int port = 8800 + project.Aggregate(0, (sum, c) => (sum * 31 + c) % 100);
            for (int i = 0; i < 100; i++, port++)
            {
                // Dev servers take one or the other of the two localhost addresses
                try { foreach (IPAddress a in new[] { IPAddress.Loopback, IPAddress.IPv6Loopback }) { TcpListener l = new TcpListener(a, port); l.Start(); l.Stop(); } return port; }
                catch (SocketException) { }
            }
            return port;
        }

        // A site whose worker reads the UNLOCK_CODE secret gets the Access button
        public static bool UsesUnlockCode(string folder)
        {
            if (WorkerName(folder) == null) return false;
            // Astro sites keep the worker in worker/, plain workers in src/
            var files = new List<string>();
            foreach (string dir in new[] { "worker", "src" })
            {
                string path = System.IO.Path.Combine(folder, dir);
                if (Directory.Exists(path)) files.AddRange(Directory.GetFiles(path));
            }
            return files.Any(f => (f.EndsWith(".ts") || f.EndsWith(".js")) && File.ReadAllText(f).Contains("UNLOCK_CODE"));
        }

        // Runs git and returns its output, or null when it fails or takes longer than the timeout.
        // Both streams are read at once: git writes warnings to stderr (line ending notes on every file),
        // and an unread stderr fills up and freezes git and this panel with it.
        public static string Git(string repo, string args, int timeoutMs = 10000)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("git", "-C \"" + repo + "\" -c core.quotepath=false " + args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.EnvironmentVariables["GIT_OPTIONAL_LOCKS"] = "0";
                psi.EnvironmentVariables["GIT_TERMINAL_PROMPT"] = "0";
                using (Process p = Process.Start(psi))
                {
                    Task<string> error = p.StandardError.ReadToEndAsync();
                    Task<string> output = p.StandardOutput.ReadToEndAsync();
                    if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } return null; }
                    p.WaitForExit();
                    error.Wait(2000);
                    return p.ExitCode == 0 ? output.Result : null;
                }
            }
            catch { return null; }
        }

        // Uncommitted files and unpushed commits, summed over every repo in the project folder
        public static Changes ChangesFor(string project)
        {
            Changes c = new Changes();
            foreach (string r in LinkedRepos(System.IO.Path.Combine(Root, project)))
            {
                Changes one = RepoChanges(r);
                c.IsRepo = true;
                c.Files += one.Files;
                c.Ahead += one.Ahead;
            }
            return c;
        }

        // Uncommitted files and unpushed commits in one repo
        public static Changes RepoChanges(string repo)
        {
            Changes c = new Changes { IsRepo = true };
            string status = Git(repo, "status --porcelain");
            if (status != null) c.Files = status.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).Length;
            c.Ahead = Unpushed(repo);
            return c;
        }

        // A branch that was never pushed has no upstream; its commits count when no branch on origin has them
        static int Unpushed(string repo)
        {
            string ahead = Git(repo, "rev-list --count @{u}..HEAD");
            if (ahead == null && Git(repo, "remote get-url origin") != null) ahead = Git(repo, "rev-list --count HEAD --not --remotes=origin");
            int n;
            return ahead != null && int.TryParse(ahead.Trim(), out n) ? n : 0;
        }

        public static string Describe(Changes c)
        {
            List<string> parts = new List<string>();
            if (c.Files > 0) parts.Add(c.Files + (c.Files == 1 ? " file changed" : " files changed"));
            if (c.Ahead > 0) parts.Add(c.Ahead + (c.Ahead == 1 ? " commit not pushed" : " commits not pushed"));
            return parts.Count > 0 ? string.Join(", ", parts) : null;
        }

        public static string Owner(string repo)
        {
            string url = Git(repo, "remote get-url origin");
            if (url == null) return null;
            Match m = Regex.Match(url, "github\\.com[/:]([^/]+)/");
            return m.Success ? m.Groups[1].Value : null;
        }
    }

    // ---------- running actions ----------

    static class Scripts
    {
        static readonly string dir = Path.Combine(Path.GetTempPath(), "LaunchWick");

        public static void CleanOld()
        {
            try
            {
                if (!Directory.Exists(dir)) return;
                foreach (string f in Directory.GetFiles(dir))
                    if (File.GetLastWriteTime(f) < DateTime.Now.AddDays(-1)) File.Delete(f);
            }
            catch { }
        }

        // Runs a script in its own console, so prompts and errors show as they do with a bat
        public static void Open(string title, string body)
        {
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, Regex.Replace(title, "[^A-Za-z0-9]+", "-") + "-" + DateTime.Now.Ticks + ".cmd");
            string text = "@echo off\r\ntitle " + title + "\r\n" + body + "\r\necho.\r\npause\r\n(goto) 2>nul & del \"%~f0\"\r\n";
            File.WriteAllText(path, text, new UTF8Encoding(false));
            Process.Start(new ProcessStartInfo("cmd.exe", "/c \"" + path + "\"") { UseShellExecute = true });
        }

        public static string RunSite(string repo, int port)
        {
            return "cd /d \"" + repo + "\"\r\necho Checking packages...\r\ncall npm install --no-fund --no-audit\r\ncall npm run dev -- --port " + port;
        }

        // Runs a worker on this PC only, over http, so no browser has to accept a certificate. The worker is told that
        // the request came over https, because workers that send http to https would redirect forever.
        // OPEN because the real access code lives at Cloudflare
        public static string RunWorker(string repo, int port)
        {
            return "cd /d \"" + repo + "\"\r\necho Close this window to stop.\r\nset WRANGLER_HIDE_BANNER=true\r\n" +
                "call npx --yes wrangler@latest dev --ip 127.0.0.1 --port " + port + " --local-protocol http --upstream-protocol https" + (Projects.UsesUnlockCode(repo) ? " --var UNLOCK_CODE:OPEN" : "");
        }

        public static string TempFile(string text)
        {
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "message-" + DateTime.Now.Ticks + ".txt");
            File.WriteAllText(path, text, new UTF8Encoding(false));
            return path;
        }

        // The file that runs a build: your own bat, or a script written for this build
        public static string BuildFile(ActionItem a)
        {
            if (a.Builtin == null) return a.Path;
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "Build-" + Regex.Replace(a.Label, "[^A-Za-z0-9]+", "-") + "-" + DateTime.Now.Ticks + ".cmd");
            string body = a.Builtin == "build-android" ? BuildAndroid(a.Repo) : a.Builtin == "build-unity" ? BuildUnity(a.Repo) : BuildDotNet(a.Repo);
            File.WriteAllText(path, "@echo off\r\nchcp 65001 >nul\r\n" + body + "\r\n", new UTF8Encoding(false));
            return path;
        }

        // Tests and builds the release APK with the Java and SDK that come with Android Studio, puts it in the app's folder and shows it
        static string BuildAndroid(string app)
        {
            string apk = Path.Combine(app, Path.GetFileName(app) + ".apk").Replace("%", "%%");
            string made = "app\\build\\outputs\\apk\\release\\app-release.apk";
            return "cd /d \"" + Projects.AndroidBuild(app).Replace("%", "%%") + "\" || exit /b 1\r\n" +
                "if not defined JAVA_HOME if exist \"%ProgramFiles%\\Android\\Android Studio\\jbr\" set \"JAVA_HOME=%ProgramFiles%\\Android\\Android Studio\\jbr\"\r\n" +
                "if not defined ANDROID_HOME if exist \"%LOCALAPPDATA%\\Android\\Sdk\" set \"ANDROID_HOME=%LOCALAPPDATA%\\Android\\Sdk\"\r\n" +
                "if not defined ANDROID_HOME if not exist local.properties (echo The Android SDK was not found. Install Android Studio first.& exit /b 1)\r\n" +
                "call .\\gradlew.bat --no-daemon --console=plain testDebugUnitTest assembleRelease\r\nif errorlevel 1 exit /b 1\r\n" +
                "if not exist " + made + " (echo There is no signed app-release.apk. Android only installs signed apps: add a signing config for the release build.& exit /b 1)\r\n" +
                // Moved, so there is only ever one app file
                "move /y " + made + " \"" + apk + "\" >nul\r\nif errorlevel 1 exit /b 1\r\n" +
                "explorer /select,\"" + apk + "\"\r\nexit /b 0";
        }

        // Builds the APK of a Unity game that has no build method of its own. It uses the settings and the scene list of the game.
        const string UnityScript = @"using System; using System.IO; using System.Linq; using UnityEditor; using UnityEditor.Build.Reporting; using UnityEngine;
public static class LaunchWickBuild
{
    public static void Apk()
    {
        string[] scenes = EditorBuildSettings.scenes.Where(s => s.enabled && File.Exists(s.path)).Select(s => s.path).ToArray();
        if (scenes.Length == 0) { Stop(""No scene is ticked in the scene list. In Unity, open File > Build Profiles > Scene List and tick the scenes of the game.""); return; }
        bool bundle = EditorUserBuildSettings.buildAppBundle, export = EditorUserBuildSettings.exportAsGoogleAndroidProject;
        BuildReport report;
        try
        {
            EditorUserBuildSettings.buildAppBundle = false;
            EditorUserBuildSettings.exportAsGoogleAndroidProject = false;
            Directory.CreateDirectory(""Builds"");
            string apk = ""Builds/"" + Path.GetFileName(Directory.GetCurrentDirectory()) + ""-"" + PlayerSettings.bundleVersion + "".apk"";
            report = BuildPipeline.BuildPlayer(new BuildPlayerOptions { scenes = scenes, locationPathName = apk, target = BuildTarget.Android, targetGroup = BuildTargetGroup.Android });
        }
        finally
        {
            EditorUserBuildSettings.buildAppBundle = bundle;
            EditorUserBuildSettings.exportAsGoogleAndroidProject = export;
        }
        if (report.summary.result == BuildResult.Succeeded) { EditorApplication.Exit(0); return; }
        string first = report.steps.SelectMany(s => s.messages).Where(m => m.type == LogType.Error || m.type == LogType.Exception).Select(m => m.content).FirstOrDefault();
        Stop(first ?? ""Unity gave no reason."");
    }

    static void Stop(string reason)
    {
        Debug.Log(""LaunchWick stopped: "" + reason.Trim().Split('\n')[0].Trim());
        EditorApplication.Exit(1);
    }
}
";

        // Runs the build method of the game, or else LaunchWick's own, in the Unity version the game asks for, without a window, and shows the APK.
        // Unity ends with the same exit code for every problem, so the reason comes from its log and from what it prints.
        // That the project is open already is only printed.
        static string BuildUnity(string game)
        {
            string version = Projects.UnityVersion(game), method = Projects.UnityBuild(game), editor = UnityEditors.For(game);
            if (editor == null) return "echo Unity " + version + " is not installed. Add it in Unity Hub, with Android Build Support.\r\nexit /b 1";
            string used = Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(editor)));
            if (!UnityEditors.HasAndroid(editor)) return "echo Unity " + used + " has no Android Build Support. In Unity Hub, open Installs, click the gear of this version, then Add modules.\r\nexit /b 1";
            string folder = game.Replace("%", "%%"), log = "\"" + folder + "\\Logs\\build.log\"", said = "\"" + folder + "\\Logs\\build-output.txt\"";
            // LaunchWick's own build method is in the game only while Unity runs
            string bring = "", take = "";
            if (method == null)
            {
                method = "LaunchWickBuild.Apk";
                string script = Path.Combine(dir, "LaunchWickBuild-" + DateTime.Now.Ticks + ".cs").Replace("%", "%%");
                File.WriteAllText(script.Replace("%%", "%"), UnityScript, new UTF8Encoding(false));
                bring = "md Assets\\LaunchWickBuild\\Editor 2>nul\r\ncopy /y \"" + script + "\" Assets\\LaunchWickBuild\\Editor\\LaunchWickBuild.cs >nul || exit /b 1\r\n";
                take = "rd /s /q Assets\\LaunchWickBuild 2>nul\r\ndel /q Assets\\LaunchWickBuild.meta 2>nul\r\n";
            }
            const string open = "(echo This project is open in Unity. Close it, then build again.& exit /b 1)\r\n";
            return "cd /d \"" + folder + "\" || exit /b 1\r\n" +
                // Unity keeps this file locked while the project is open, and leaves it behind unlocked after a crash
                "if exist Temp\\UnityLockfile (2>nul (>>Temp\\UnityLockfile (call )) || " + open.Replace("\r\n", "") + ")\r\n" +
                // An old log would give an old reason
                "if not exist Logs md Logs\r\nif exist " + log + " del /q " + log + "\r\n" +
                "echo Building with Unity " + used + ". The first build is the slowest.\r\n" +
                bring + "\"" + editor.Replace("%", "%%") + "\" -batchmode -quit -projectPath \"" + folder + "\" -buildTarget Android -executeMethod " + method + " -logFile " + log + " >" + said + " 2>&1\r\n" +
                // A crash gives a number below zero, which "if errorlevel 1" would take for a success
                "set \"CODE=%errorlevel%\"\r\n" + take + "if %CODE% equ 0 goto built\r\n" +
                "for /f \"usebackq delims=\" %%e in (`findstr /c:\"): error \" " + log + " 2^>nul`) do (echo The code does not compile. The first error:& echo %%e& exit /b 1)\r\n" +
                "findstr /c:\"another Unity instance\" /c:\"Multiple Unity instances\" " + said + " " + log + " >nul 2>nul && " + open +
                "findstr /c:\"No valid Unity Editor license\" " + said + " " + log + " >nul 2>nul && (echo Unity has no license. Sign in to Unity Hub, then build again.& exit /b 1)\r\n" +
                "for /f \"usebackq tokens=2* delims=: \" %%e in (`findstr /b /c:\"LaunchWick stopped: \" " + log + " 2^>nul`) do (echo %%f& exit /b 1)\r\n" +
                "type " + said + " 2>nul\r\necho Unity stopped the build. The reason is in " + log + "\r\nexit /b 1\r\n" +
                ":built\r\nfor /f \"delims=\" %%a in ('dir /b /a-d /o-d Builds\\*.apk 2^>nul') do (explorer /select,\"" + folder + "\\Builds\\%%a\"& exit /b 0)\r\nexit /b 0";
        }

        // Publishes one exe with the .NET SDK, puts it in the app's folder and starts it
        static string BuildDotNet(string app)
        {
            string project = Projects.DotNetProject(app), text = File.ReadAllText(project), folder = Path.GetDirectoryName(project);
            Match named = Regex.Match(text, "<AssemblyName>\\s*([^<$]+?)\\s*</AssemblyName>");
            string name = (named.Success ? named.Groups[1].Value : Path.GetFileNameWithoutExtension(project)).Replace("%", "%%");
            string made = "bin\\out\\" + name + ".exe", exe = Path.Combine(app.Replace("%", "%%"), name + ".exe");
            // A .NET Framework app is always one exe that uses the .NET of Windows, so it takes none of these settings
            bool ready = text.Contains("<PublishSingleFile>") || Regex.IsMatch(text, "<TargetFramework>\\s*net[1-4]\\d");
            // Only an app that knows --quit is asked to: any other would start instead, and the build would wait for it
            bool quits = Directory.GetFiles(folder, "*.cs").Any(f => File.ReadAllText(f).Contains("\"--quit\""));
            return "cd /d \"" + folder.Replace("%", "%%") + "\" || exit /b 1\r\n" +
                "where dotnet >nul 2>nul\r\nif errorlevel 1 (echo The .NET SDK was not found. Install it from https://dotnet.microsoft.com/download& exit /b 1)\r\n" +
                "dotnet publish \"" + Path.GetFileName(project).Replace("%", "%%") + "\" -c Release -o bin\\out -v q -nologo" +
                (ready ? "" : " -r win-x64 --self-contained false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none") +
                "\r\nif errorlevel 1 exit /b 1\r\n" +
                "if not exist \"" + made + "\" (echo The build made no " + name + ".exe.& exit /b 1)\r\n" +
                (quits ? "if exist \"" + exe + "\" \"" + exe + "\" --quit\r\n" : "") +
                // A running app holds on to its file and needs a moment to let go, so the copy tries for ten seconds
                "set tries=0\r\n:copy\r\ncopy /y \"" + made + "\" \"" + exe + "\" >nul 2>nul\r\nif not errorlevel 1 goto copied\r\nset /a tries+=1\r\n" +
                "if %tries% geq 10 (echo " + name + ".exe could not be replaced. Close " + name + ", then build again.& exit /b 1)\r\n" +
                "ping -n 2 127.0.0.1 >nul\r\ngoto copy\r\n" +
                // Through Explorer, because a build from the phone counts as running for as long as an app it started itself is open
                ":copied\r\nexplorer \"" + exe + "\"\r\nexit /b 0";
        }

        // develop goes onto main. main keeps its own flags file, so a locked site stays locked.
        public static string Publish(string repo)
        {
            return "cd /d \"" + repo + "\"\r\n" +
                "git diff --quiet || goto dirty\r\ngit diff --cached --quiet || goto dirty\r\n" +
                "git config merge.ours.driver true\r\n" +
                "git checkout main || goto fail\r\ngit pull --ff-only origin main || goto fail\r\n" +
                "git merge -s ours --no-ff --no-commit develop || goto fail\r\n" +
                "git read-tree -u --reset develop || goto fail\r\n" +
                "if exist \"" + Projects.FlagsFile + "\" (git checkout HEAD -- src/data/flags.ts 2>nul || powershell -NoProfile -Command \"(Get-Content src/data/flags.ts) -replace 'unveiled = true;', 'unveiled = false;' | Set-Content src/data/flags.ts\")\r\n" +
                "git add -A || goto fail\r\ngit commit -m \"Publish develop\" || goto fail\r\n" +
                "git push origin main develop || goto fail\r\n" +
                "git checkout develop\r\nif exist \"" + Projects.FlagsFile + "\" git checkout -- src/data/flags.ts\r\n" +
                "echo.\r\necho Published. Cloudflare deploys main in a minute or two.\r\ngoto done\r\n" +
                ":dirty\r\necho There are uncommitted changes. Commit or discard them first.\r\ngoto done\r\n" +
                ":fail\r\necho Something went wrong, see above. Nothing was pushed unless the push ran.\r\ngit merge --abort 2>nul\r\ngit checkout -f develop\r\n" +
                ":done";
        }

        // develop goes onto main and main's flags file switches to unveiled
        public static string Unveil(string repo)
        {
            return "cd /d \"" + repo + "\"\r\n" +
                "git diff --quiet || goto dirty\r\ngit diff --cached --quiet || goto dirty\r\n" +
                "git config merge.ours.driver true\r\n" +
                "git checkout main || goto fail\r\ngit pull --ff-only origin main || goto fail\r\n" +
                "git merge --no-edit develop || goto fail\r\n" +
                "powershell -NoProfile -Command \"(Get-Content src/data/flags.ts) -replace 'unveiled = false;', 'unveiled = true;' | Set-Content src/data/flags.ts\"\r\n" +
                "findstr /c:\"unveiled = true\" \"" + Projects.FlagsFile + "\" >nul || goto fail\r\n" +
                "git commit -am \"Unveil the site\" || goto fail\r\n" +
                "git push origin main develop || goto fail\r\n" +
                "git checkout develop\r\n" +
                "echo.\r\necho Unveiled. Cloudflare deploys main in a minute or two.\r\ngoto done\r\n" +
                ":dirty\r\necho There are uncommitted changes. Commit or discard them first.\r\ngoto done\r\n" +
                ":fail\r\necho Something went wrong, see above. Nothing was pushed unless the push ran.\r\ngit checkout -f develop\r\n" +
                ":done";
        }

        public static string CommitBlock(string repo, string message)
        {
            string name = Path.GetFileName(repo);
            string owner = Projects.Owner(repo);
            StringBuilder b = new StringBuilder();
            b.Append("echo.\r\necho == " + name + "\r\ncd /d \"" + repo + "\"\r\n");
            if (owner != null) b.Append("git config credential.https://github.com.username " + owner + "\r\necho Pushing with the " + owner + " account\r\n");
            b.Append("git status --short\r\n");
            if (!string.IsNullOrEmpty(message))
            {
                string file = TempFile(message);
                b.Append("git add -A\r\ngit commit -F \"" + file + "\"\r\ndel \"" + file + "\"\r\n");
            }
            b.Append("git push -u origin HEAD\r\n");
            return b.ToString();
        }
    }

    static class UnityEditors
    {
        // Unity Hub keeps editors in its default folder, or in the one set under Preferences > Installs
        static List<string> Roots()
        {
            List<string> roots = new List<string>
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Unity", "Hub", "Editor"),
            };
            try
            {
                string pref = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "UnityHub", "secondaryInstallPath.json");
                if (File.Exists(pref))
                {
                    string p = new JavaScriptSerializer().Deserialize<string>(File.ReadAllText(pref));
                    if (!string.IsNullOrEmpty(p)) roots.Insert(0, p);
                }
            }
            catch { }
            return roots;
        }

        public static string Find(string version)
        {
            if (version == null) return null;
            foreach (string r in Roots())
            {
                string exe = Path.Combine(r, version, "Editor", "Unity.exe");
                if (File.Exists(exe)) return exe;
            }
            return null;
        }

        // The editor for a game: the version it asks for. A project that no editor has opened yet has nothing to convert, so a newer Unity will do.
        public static string For(string game)
        {
            string version = Projects.UnityVersion(game), exe = Find(version);
            return exe != null || File.Exists(Path.Combine(game, "ProjectSettings", "ProjectSettings.asset")) ? exe : Newer(version);
        }

        public static bool HasAndroid(string exe) { return Directory.Exists(Path.Combine(Path.GetDirectoryName(exe), "Data", "PlaybackEngines", "AndroidPlayer")); }

        // The newest installed release that is newer than this version, has the same first number and can build for Android
        public static string Newer(string version)
        {
            int[] wanted = Numbers(version);
            if (wanted == null) return null;
            return Roots().Where(Directory.Exists).SelectMany(r => Directory.GetDirectories(r))
                .Select(d => new { Exe = Path.Combine(d, "Editor", "Unity.exe"), At = Numbers(Path.GetFileName(d)) })
                .Where(e => e.At != null && e.At[0] == wanted[0] && Rank(e.At) > Rank(wanted) && File.Exists(e.Exe) && HasAndroid(e.Exe))
                .OrderByDescending(e => Rank(e.At)).Select(e => e.Exe).FirstOrDefault();
        }

        static long Rank(int[] n) { return n[1] * 100000000L + n[2] * 10000L + n[3]; }

        // 6000.3.9f1 as four numbers, or null for an alpha or beta
        static int[] Numbers(string version)
        {
            Match m = Regex.Match(version ?? "", "^(\\d+)\\.(\\d+)\\.(\\d+)f(\\d+)$");
            return m.Success ? Enumerable.Range(1, 4).Select(i => int.Parse(m.Groups[i].Value)).ToArray() : null;
        }

        public static string Hub()
        {
            string exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Unity Hub", "Unity Hub.exe");
            return File.Exists(exe) ? exe : null;
        }
    }

    static class CodeEditors
    {
        static readonly string programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        // Where each editor is installed, with * for a folder that carries a version
        static readonly string[] rider = { programs + "\\JetBrains\\*\\bin\\rider64.exe", local + "\\Programs\\*\\bin\\rider64.exe", local + "\\JetBrains\\Toolbox\\apps\\Rider\\*\\*\\bin\\rider64.exe" },
            webStorm = { programs + "\\JetBrains\\*\\bin\\webstorm64.exe", local + "\\Programs\\*\\bin\\webstorm64.exe" },
            studio = { programs + "\\Microsoft Visual Studio\\*\\*\\Common7\\IDE\\devenv.exe" },
            code = { local + "\\Programs\\Microsoft VS Code\\Code.exe", programs + "\\Microsoft VS Code\\Code.exe" };

        static readonly Dictionary<bool, string> found = new Dictionary<bool, string>();

        // The first of these that is installed, or null. A site goes to an editor for sites first, a .NET app to one for C#.
        // Kept, because the panel asks for every project, and looked up again once it is gone after an update.
        public static string Find(bool site)
        {
            lock (found)
            {
                string exe;
                if (found.TryGetValue(site, out exe) && File.Exists(exe)) return exe;
                exe = (site ? new[] { code, webStorm, rider, studio } : new[] { rider, studio, code }).Select(Newest).FirstOrDefault(e => e != null);
                if (exe != null) found[site] = exe;
                return exe;
            }
        }

        public static string Name(string exe)
        {
            switch (Path.GetFileName(exe ?? "").ToLowerInvariant())
            {
                case "rider64.exe": return "Rider";
                case "webstorm64.exe": return "WebStorm";
                case "devenv.exe": return "Visual Studio";
                case "code.exe": return "VS Code";
                default: return "code editor";
            }
        }

        static string Newest(string[] places)
        {
            return places.SelectMany(p => Match(p.Split('\\'))).OrderByDescending(Version).FirstOrDefault();
        }

        static Version Version(string exe)
        {
            FileVersionInfo v = FileVersionInfo.GetVersionInfo(exe);
            return new Version(v.FileMajorPart, v.FileMinorPart, v.FileBuildPart, v.FilePrivatePart);
        }

        static IEnumerable<string> Match(string[] parts)
        {
            IEnumerable<string> at = new[] { parts[0] + "\\" };
            for (int i = 1; i < parts.Length - 1; i++)
            {
                string part = parts[i];
                at = at.SelectMany(d => part == "*" ? Folders(d) : new[] { Path.Combine(d, part) }).ToList();
            }
            return at.Select(d => Path.Combine(d, parts[parts.Length - 1])).Where(File.Exists);
        }

        static string[] Folders(string folder)
        {
            try { return Directory.Exists(folder) ? Directory.GetDirectories(folder) : new string[0]; }
            catch (IOException) { return new string[0]; }
            catch (UnauthorizedAccessException) { return new string[0]; }
        }

        // VS Code works with folders. The others open the solution next to a project when there is one, so its other projects come along.
        public static string Target(string exe, string path)
        {
            if (Directory.Exists(path)) return path;
            string folder = Path.GetDirectoryName(path);
            if (Name(exe) == "VS Code") return folder;
            string[] solutions = Directory.GetFiles(folder, "*.sln").Concat(Directory.GetFiles(folder, "*.slnx")).ToArray();
            return solutions.Length == 1 ? solutions[0] : path;
        }
    }

    // ---------- small dialogs ----------

    class Dialog : Form
    {
        public FlowLayoutPanel Body;
        readonly Label heading;
        readonly Button shut;

        public Dialog(string title)
        {
            Text = title;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            ShowInTaskbar = false;
            BackColor = Look.Paper;
            ForeColor = Look.Ink;
            Font = Look.Body;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            // A dialog gets its own tooltips. Sharing the panel's ties them to this window,
            // and every tooltip on the panel stopped working once the dialog closed.
            ToolTip outer = UI.Tips;
            UI.Tips = new ToolTip { ShowAlways = true, InitialDelay = 300, ReshowDelay = 100 };
            FormClosed += (s, e) => { ToolTip mine = UI.Tips; UI.Tips = outer; if (mine != outer) mine.Dispose(); };
            Body = UI.Strip(FlowDirection.TopDown);
            Body.Location = new Point(Look.S(24), Look.S(56));
            Controls.Add(Body);

            // Its own title bar, in line with the content: Windows puts the title 6 pixels from the edge
            heading = UI.Text(title, Look.Bold, Look.Ink);
            heading.UseMnemonic = false;
            heading.Location = new Point(Look.S(21), Look.S(20));
            shut = UI.IconButton(Glyph.Close, "Close");
            shut.FlatAppearance.MouseOverBackColor = Color.FromArgb(196, 43, 28);
            shut.Size = new Size(Look.S(32), Look.S(32));
            shut.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(heading);
            Controls.Add(shut);
            MouseEventHandler drag = (s, e) => { if (e.Button == MouseButtons.Left) Native.Drag(this); };
            MouseDown += drag;
            heading.MouseDown += drag;
            Emblem mark = new Emblem(true, 24);
            mark.Location = new Point(Look.S(24), heading.Top + (heading.PreferredHeight - mark.Height) / 2);
            mark.MouseDown += drag;
            Controls.Add(mark);
            heading.Left = mark.Right + Look.S(5);
        }

        // As large as the content and the title need, with the same space on every side
        public override Size GetPreferredSize(Size proposed)
        {
            if (shut == null) return base.GetPreferredSize(proposed); // still being built
            Size b = Body.GetPreferredSize(Size.Empty);
            int width = Math.Max(b.Width, heading.Left + heading.PreferredWidth + Look.S(24));
            return new Size(width + Look.S(48), Body.Top + b.Height + Look.S(24));
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (shut != null) shut.Location = new Point(ClientSize.Width - shut.Width - Look.S(12), Look.S(12));
        }

        // Windows 11 rounds the window and adds its shadow; Windows 10 keeps square corners
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Draw.Frame(Handle, true);
        }

        protected Label Heading(string text, bool first)
        {
            Label h = UI.Text(text, Look.Small, Look.Muted);
            h.Margin = Look.P(0, first ? 0 : 16, 0, 6);
            return h;
        }

        protected FlowLayoutPanel Buttons(params Button[] buttons)
        {
            FlowLayoutPanel row = UI.Strip(FlowDirection.LeftToRight);
            row.Margin = Look.P(0, 20, 0, 0);
            row.Anchor = AnchorStyles.Right;
            row.Controls.AddRange(buttons);
            return row;
        }
    }

    // Suggests a commit message from the diff: the changelog's own words when it has new ones, else the names,
    // versions, sections or words that changed. "Add MeasureCorner to LaunchWick, update Status in README".
    static class CommitSuggestion
    {
        static readonly string[] known = { "OpusGrade", "LudoGrade", "MasonMark", "DailyCarry", "LaunchWick", "RibbonFeed", "HitchHunt", "JuicePack",
            "WaterCrack", "SteadyHead", "Rogueliter", "Incrementalist", "Vivarist", "Cupball", "Kulusulu", "Forebough", "Innerkin", "Antreas", "Kouloumis",
            "Echo", "Unity", "Astro", "README", "UPM", "XR", "VR", "AR", "UI", "UX", "API", "SDK", "JSON", "CSS", "HTML", "URL", "WIP", "JUnit", "CI",
            "GitHub", "UniTask", "TextMeshPro", "EditMode", "PlayMode", "OpenXR", "iOS" };

        static readonly Dictionary<string, string> nouns = new Dictionary<string, string>
        {
            { "pages", "page" }, { "projects", "project" }, { "posts", "post" }, { "scenes", "scene" }, { "prefabs", "prefab" },
            { "materials", "material" }, { "layouts", "layout" }, { "components", "component" }, { "data", "data" }, { "shaders", "shader" }, { "tests", "test" },
        };

        class Change { public string Repo, Path, Kind; }

        // The suggestion for the uncommitted files of these repos, or "" when nothing changed
        public static string For(IEnumerable<string> repos)
        {
            List<Change> files = new List<Change>();
            foreach (string r in repos) files.AddRange(Parse(r, Projects.Git(r, "status --porcelain=v1 -uall") ?? ""));
            return From(files, "HEAD");
        }

        static List<Change> Parse(string repo, string status)
        {
            List<Change> files = new List<Change>();
            foreach (string raw in status.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string line = raw.TrimEnd(new[] { '\r' });
                if (line.Length < 4) continue;
                string code = line.Substring(0, 2), path = line.Substring(3).Trim(new[] { '"' });
                int arrow = path.IndexOf(" -> ", StringComparison.Ordinal);
                if (arrow >= 0) path = path.Substring(arrow + 4).Trim(new[] { '"' });
                string kind = code.Contains("?") || code.Contains("A") ? "added" : code.Contains("D") ? "removed" : code.Contains("R") ? "renamed" : "changed";
                files.Add(new Change { Repo = repo, Path = path, Kind = kind });
            }
            return files;
        }

        const int Most = 100;
        // Many files get a little more room, so the small edits still fit behind the big ones
        const int MostRanked = 120;

        // The words come from the diff, best source first: what the changelog says is new, then new versions,
        // new names in the code, the section of a document, and last the name of the file
        static string From(List<Change> files, string range)
        {
            if (files.Count == 0) return "";
            // Unity .meta files and lock files follow other files; leave them out unless they are all that changed
            List<Change> named = files.Where(f => !Regex.IsMatch(f.Path, "\\.meta$|(^|/)(package-lock\\.json|packages-lock\\.json|yarn\\.lock|pnpm-lock\\.yaml)$", RegexOptions.IgnoreCase)).ToList();
            if (named.Count == 0) named = files;

            foreach (Change f in named.Where(f => Leaf(f.Path).ToUpperInvariant() == "CHANGELOG.MD" && f.Kind == "changed"))
            {
                string log = FromChangelog(Diff(f, range));
                if (log != null) return log;
            }

            // Few files: say what happened in each, code before documents
            if (named.Count <= 3)
            {
                List<string> each = named.OrderBy(f => IsHousekeeping(f.Path) ? 2 : IsDoc(f.Path) ? 1 : 0).Select(f => Describe(f, range)).Distinct().ToList();
                string all = Sentence(each);
                if (all.Length <= Most) return all;
                // Too long together: the first ones in full, the rest as a count
                for (int n = each.Count - 1; n > 0; n--)
                {
                    string some = Sentence(each.Take(n).Concat(new[] { "and " + Count(each.Count - n, "more file") }).ToList());
                    if (some.Length <= Most) return some;
                }
            }

            return Ranked(named, range);
        }

        class Clause { public string Text; public int Weight; }

        // Many files: the big work first, by changed lines, then the small edits in one clause.
        // "Completely redesign the website, create Portfolio Admin, add three, update site data and docs"
        static string Ranked(List<Change> files, string range)
        {
            Dictionary<Change, int> lines = Sizes(files, range);
            Func<IEnumerable<Change>, int> size = some => some.Sum(f => lines[f]);
            int total = size(files);
            List<Change> rest = files.Where(f => !IsHousekeeping(f.Path)).ToList();
            if (rest.Count == 0) rest = files;
            List<Clause> big = new List<Clause>(), small = new List<Clause>();

            // A new folder full of code is a thing of its own
            foreach (IGrouping<string, Change> g in rest.Where(f => f.Kind == "added").GroupBy(f => NewFolder(f, range)).Where(g => g.Key != null).ToList())
            {
                List<Change> code = g.Where(f => IsCode(f.Path)).ToList();
                if (size(code) < 150) continue;
                big.Add(new Clause { Text = "create " + Title(g.Key, code.OrderByDescending(f => lines[f]).First().Path), Weight = size(g) });
                rest = rest.Except(g).ToList();
            }

            // Styles and pages rewritten together are a redesign, with the components and scripts made for it
            List<Change> sheets = rest.Where(f => f.Kind == "changed" && Regex.IsMatch(f.Path, "\\.(css|scss|sass|less)$", RegexOptions.IgnoreCase)).ToList();
            List<Change> pages = rest.Where(f => f.Kind == "changed" && Regex.IsMatch(f.Path, "\\.(astro|html|vue|svelte|jsx|tsx)$", RegexOptions.IgnoreCase)).ToList();
            if (size(sheets) >= 150 && size(pages) >= 100)
            {
                HashSet<string> roots = new HashSet<string>(sheets.Select(f => Root(f.Path)));
                List<Change> look = sheets.Concat(pages).Concat(rest.Where(f => f.Kind == "added" && IsCode(f.Path) && roots.Contains(Root(f.Path)))).Distinct().ToList();
                bool site = pages.Any(f => Regex.IsMatch(f.Path, "\\.(astro|html)$", RegexOptions.IgnoreCase));
                big.Add(new Clause { Text = (size(look) >= 1000 ? "completely redesign the " : "redesign the ") + (site ? "website" : "interface"), Weight = size(look) });
                rest = rest.Except(look).ToList();
            }

            // New and moved packages, by name; type definitions only follow their package
            foreach (Change f in rest.Where(f => f.Kind == "changed" && Regex.IsMatch(Leaf(f.Path), "^(package|manifest)\\.json$")).ToList())
            {
                string diff = Diff(f, range);
                string found = Versions(Lines(diff, '+').Where(l => !l.Contains("\"@types/")).ToList(), Lines(diff, '-').Where(l => !l.Contains("\"@types/")).ToList());
                if (found == null) continue;
                small.Add(new Clause { Text = found, Weight = lines[f] });
                rest.Remove(f);
            }

            // Everything else, per folder; what is under a twentieth of the work goes in the last clause
            List<Change> minor = new List<Change>();
            foreach (IGrouping<string, Change> g in rest.GroupBy(f => f.Kind + " " + (IsDoc(f.Path) ? "docs" : Parent(f.Path))))
            {
                List<Change> group = g.OrderByDescending(f => lines[f]).ToList();
                if (IsDoc(group[0].Path) || (group[0].Kind == "changed" && size(group) * 20 < total)) { minor.AddRange(group); continue; }
                string text = group.Count == 1 ? Describe(group[0], range) : Verb(group[0].Kind) + " " + JoinNames(group);
                big.Add(new Clause { Text = text, Weight = size(group) });
            }
            foreach (IGrouping<string, Change> g in minor.OrderBy(f => IsDoc(f.Path) ? 1 : 0).ThenByDescending(f => lines[f]).GroupBy(f => Verb(f.Kind)))
                small.Add(new Clause { Text = g.Key + " " + JoinNames(g.ToList()), Weight = size(g) });

            // A redesign is what people see, so it leads whatever its size
            List<string> all = big.OrderByDescending(c => c.Text.Contains("redesign the ") ? int.MaxValue : c.Weight).Concat(small).Select(c => c.Text).Distinct().ToList();
            string whole = Sentence(all);
            // Too long: the small ones at the end give way to a count
            for (int n = all.Count - 1; n > 0 && whole.Length > MostRanked; n--)
                whole = Sentence(all.Take(n).Concat(new[] { "and " + Count(all.Count - n, "smaller change") }).ToList());
            return Clip(whole, MostRanked);
        }

        // Added and removed lines per file; for a file git does not know yet, all of its lines
        static Dictionary<Change, int> Sizes(List<Change> files, string range)
        {
            Dictionary<string, int> known = new Dictionary<string, int>();
            foreach (string repo in files.Select(f => f.Repo).Distinct())
                foreach (Match m in Regex.Matches(Projects.Git(repo, "diff --numstat --no-renames " + range) ?? "", "^(\\d+)\\t(\\d+)\\t(.+?)\\r?$", RegexOptions.Multiline))
                    known[repo + "|" + m.Groups[3].Value.Trim(new[] { '"' })] = int.Parse(m.Groups[1].Value) + int.Parse(m.Groups[2].Value);
            Dictionary<Change, int> sizes = new Dictionary<Change, int>();
            foreach (Change f in files)
            {
                int n;
                if (!known.TryGetValue(f.Repo + "|" + f.Path, out n) && f.Kind == "added" && !Regex.IsMatch(f.Path, "\\.(png|jpe?g|webp|gif|ico|mp4|wav|mp3|ogg|ttf|woff2?|zip|pdf|exe|dll|apk)$", RegexOptions.IgnoreCase))
                {
                    try
                    {
                        FileInfo file = new FileInfo(Path.Combine(f.Repo, f.Path));
                        if (file.Exists && file.Length < 2000000) n = File.ReadLines(file.FullName).Count();
                    }
                    catch { }
                }
                sizes[f] = Math.Max(1, n);
            }
            return sizes;
        }

        // The highest folder of a new file that did not exist before the change, or null
        static string NewFolder(Change f, string range)
        {
            string[] parts = Parent(f.Path).Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            string from = range.Split(new[] { ' ' })[0];
            for (int i = 1; i <= parts.Length; i++)
            {
                string folder = string.Join("/", parts.Take(i));
                string there = Projects.Git(f.Repo, "ls-tree " + from + " -- \"" + folder + "\"");
                if (there == null) return null;
                if (there.Trim().Length > 0) continue;
                // "src" or "tests" names nothing by itself
                return Regex.IsMatch(parts[i - 1], "^(src|source|lib|scripts|tests?|editor|runtime|components|pages|docs|public|assets|\\..*)$", RegexOptions.IgnoreCase) ? null : folder;
            }
            return null;
        }

        // "Admin" with PortfolioAdmin.cs as its largest file is "Portfolio Admin"
        static string Title(string folder, string largest)
        {
            string name = Leaf(folder), stem = Regex.Replace(Leaf(largest), "\\.[^.]+$", "");
            if (stem.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0) name = stem;
            if (known.Contains(name)) return name;
            return Regex.Replace(name, "(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])|[-_]+", " ").Trim();
        }

        static string Root(string path) { return path.Split(new[] { '/' })[0]; }
        static bool IsCode(string path) { return Regex.IsMatch(path, "\\.(cs|js|mjs|cjs|jsx|ts|tsx|astro|vue|svelte|html|py|kt|java|swift|go|rs|cpp|h|css|scss|sass|less|shader|hlsl)$", RegexOptions.IgnoreCase); }
        // .gitignore, .editorconfig, generated folders and the like: never worth a mention next to real work
        static bool IsHousekeeping(string path) { return Regex.IsMatch(path, "(^|/)(graphify-out|dist|out|coverage)/", RegexOptions.IgnoreCase) || Regex.IsMatch(Leaf(path), "^\\.(git\\w+|editorconfig|prettier\\w*|eslint\\w*|npmrc|nvmrc)", RegexOptions.IgnoreCase); }

        static string Verb(string kind) { return kind == "added" ? "add" : kind == "removed" ? "remove" : kind == "renamed" ? "rename" : "update"; }
        static string Count(int n, string thing) { return n + " " + thing + (n == 1 ? "" : "s"); }
        static bool IsDoc(string path) { return path.EndsWith(".md", StringComparison.OrdinalIgnoreCase); }

        static string Sentence(List<string> clauses)
        {
            // "add icon, add social preview" says add once
            List<string> parts = new List<string>();
            string open = null;
            foreach (string c in clauses)
            {
                Match m = Regex.Match(c, "^(add|update|remove|rename) (?!.* (?:in|to|from) )");
                string verb = m.Success ? m.Groups[1].Value : null;
                if (verb != null && verb == open) parts[parts.Count - 1] += " and " + c.Substring(verb.Length + 1);
                else parts.Add(c);
                open = verb;
            }
            string text = string.Join(", ", parts);
            return char.ToUpper(text[0]) + text.Substring(1);
        }

        // Cut between words, never inside one
        static string Clip(string text, int most)
        {
            if (text.Length <= most) return text;
            int space = text.LastIndexOf(' ', most - 3);
            return text.Substring(0, space > 20 ? space : most - 3).TrimEnd(new[] { ',', ';', ' ' }) + "...";
        }

        static string Diff(Change f, string range)
        {
            return Projects.Git(f.Repo, "diff -U0 " + range + " -- \"" + f.Path + "\"") ?? "";
        }

        // The added ('+') or removed ('-') lines of a diff
        static List<string> Lines(string diff, char sign)
        {
            List<string> lines = new List<string>();
            bool inside = false;
            foreach (string raw in diff.Split(new[] { '\n' }))
            {
                if (raw.StartsWith("@@")) { inside = true; continue; }
                if (inside && raw.Length > 0 && raw[0] == sign) lines.Add(raw.Substring(1).TrimEnd(new[] { '\r' }));
            }
            return lines;
        }

        // "0.3.7: Settings look like Windows 11; the wheel scrolls the list"
        static string FromChangelog(string diff)
        {
            string version = null;
            List<string> points = new List<string>();
            foreach (string l in Lines(diff, '+'))
            {
                Match v = Regex.Match(l, "^#+\\s*\\[?v?(\\d+\\.\\d+[\\w.\\-]*)");
                if (v.Success) { if (version == null) version = v.Groups[1].Value; else break; continue; }
                Match p = Regex.Match(l, "^\\s?[-*]\\s+(.+)$");
                if (p.Success) points.Add(Point(p.Groups[1].Value));
            }
            if (points.Count == 0) return null;
            string head = version == null ? "" : version + ": ";
            string text = head + points[0];
            int used = 1;
            while (used < points.Count && text.Length + points[used].Length + 2 <= Most) text += "; " + points[used++];
            string rest = ", and " + (points.Count - used) + " more";
            if (used < points.Count && text.Length + rest.Length <= Most) text += rest;
            return Clip(text, Most);
        }

        // The point of a changelog line: its first statement, without formatting or the explanation after it
        static string Point(string s)
        {
            s = Regex.Replace(s, "\\[([^\\]]+)\\]\\([^)]*\\)", "$1");
            s = Regex.Replace(s, "\\*\\*|__|`", "").Trim();
            Match stop = Regex.Match(s, "(?<=[a-z0-9)])[.;](?:\\s|$)|, (?:so|because|which|since) | \\(");
            while (stop.Success && stop.Index < 25) stop = stop.NextMatch();
            if (stop.Success) s = s.Substring(0, stop.Index);
            int colon = s.IndexOf(": ", StringComparison.Ordinal);
            // "Settings look like Windows 11: pages, cards" ends at the colon; "Padding: drag the panel" needs the rest
            if (colon > 0 && s.Substring(0, colon).Split(new[] { ' ' }).Length >= 4) s = s.Substring(0, colon);
            int comma = s.Length > 60 ? s.IndexOf(", ", 25, StringComparison.Ordinal) : -1;
            if (comma > 0) s = s.Substring(0, comma);
            return s.TrimEnd(new[] { '.', ' ' });
        }

        static string Describe(Change f, string range)
        {
            string leaf = Leaf(f.Path), name = Regex.Replace(leaf, "\\.[^.]+$", "");
            if (name.Length == 0) name = leaf;
            if (f.Kind != "changed") return Verb(f.Kind) + " " + (IsDoc(f.Path) ? name : Label(f.Path));
            string diff = Diff(f, range);
            List<string> plus = Lines(diff, '+'), minus = Lines(diff, '-');
            string found = null;
            if (leaf == "package.json" || leaf == "manifest.json") found = Versions(plus, minus);
            if (found == null && IsDoc(f.Path)) found = Rows(name, plus, minus);
            if (found == null && IsDoc(f.Path)) found = Sections(f, range, name, diff);
            if (found == null) found = Members(name, f.Path, diff);
            if (found == null) found = Wording(name, plus, minus);
            return found ?? "update " + (IsDoc(f.Path) ? name : Label(f.Path));
        }

        // New, removed and moved versions in package.json or Unity's manifest.json
        static string Versions(List<string> plus, List<string> minus)
        {
            Func<List<string>, Dictionary<string, string>> read = lines =>
            {
                Dictionary<string, string> d = new Dictionary<string, string>();
                foreach (string l in lines)
                {
                    Match m = Regex.Match(l, "^\\s*\"([^\"]+)\"\\s*:\\s*\"[\\^~]?(?:[^\"]*#v?)?(\\d+\\.\\d+[^\"]*)\"");
                    if (m.Success) d[m.Groups[1].Value] = m.Groups[2].Value;
                }
                return d;
            };
            Dictionary<string, string> now = read(plus), before = read(minus);
            // "com.unity.render-pipelines.core" reads as "render-pipelines.core"
            Func<string, string> brief = k => Regex.Replace(k, "^com\\.[^.]+\\.", "");
            string own;
            if (now.TryGetValue("version", out own)) return "bump version to " + own;
            List<string> moved = now.Where(k => before.ContainsKey(k.Key) && before[k.Key] != k.Value).Select(k => brief(k.Key) + " to " + k.Value).ToList();
            List<string> added = now.Keys.Where(k => !before.ContainsKey(k)).Select(brief).ToList();
            List<string> gone = before.Keys.Where(k => !now.ContainsKey(k)).Select(brief).ToList();
            List<string> parts = new List<string>();
            if (moved.Count > 0) parts.Add("update " + JoinList(moved, 2));
            if (added.Count > 0) parts.Add("add " + JoinList(added, 2));
            if (gone.Count > 0) parts.Add("remove " + JoinList(gone, 2));
            return parts.Count == 0 ? null : string.Join(", ", parts);
        }

        // Table rows with one new value: "set LaunchWick to 0.3.7 in README"
        static string Rows(string name, List<string> plus, List<string> minus)
        {
            Func<string, string[]> cells = l => l.Trim().Trim(new[] { '|' }).Split(new[] { '|' }).Select(c => Regex.Replace(c, "\\[([^\\]]+)\\]\\([^)]*\\)|[*`]", "$1").Trim()).ToArray();
            if (plus.Count == 0 || plus.Count != minus.Count || plus.Concat(minus).Any(l => !l.TrimStart().StartsWith("|"))) return null;
            List<string> set = new List<string>();
            for (int i = 0; i < plus.Count; i++)
            {
                string[] now = cells(plus[i]), was = cells(minus[i]);
                if (now.Length != was.Length || now[0] != was[0] || now[0].Length > 30) return null;
                List<int> moved = Enumerable.Range(0, now.Length).Where(k => now[k] != was[k]).ToList();
                if (moved.Count != 1 || now[moved[0]].Length == 0 || now[moved[0]].Length > 30) return null;
                set.Add(now[0] + " to " + now[moved[0]]);
            }
            return "set " + JoinList(set, 3) + " in " + name;
        }

        // The headings a document gained, or else the ones its changes sit under
        static string Sections(Change f, string range, string name, string diff)
        {
            Regex heading = new Regex("^#{1,4}\\s+(.+?)\\s*#*$");
            Func<string, string> clean = h => Clip(Regex.Replace(h, "[*`]|\\[|\\]\\([^)]*\\)", ""), 40);
            List<string> old = Lines(diff, '-').Where(l => heading.IsMatch(l)).ToList();
            List<string> added = Lines(diff, '+').Where(l => heading.IsMatch(l)).Select(l => clean(heading.Match(l).Groups[1].Value)).Distinct().ToList();
            if (added.Count > 0 && old.Count == 0) return "add " + JoinList(added, 2) + " to " + name;

            string text = null;
            int to = range.LastIndexOf(' ');
            if (to > 0) text = Projects.Git(f.Repo, "show \"" + range.Substring(to + 1) + ":" + f.Path + "\"");
            else try { text = File.ReadAllText(Path.Combine(f.Repo, f.Path)); } catch { }
            if (text == null) return null;
            string[] lines = text.Split(new[] { '\n' });
            List<string> under = new List<string>();
            foreach (Match m in Regex.Matches(diff, "^@@ -\\S+ \\+(\\d+)", RegexOptions.Multiline))
            {
                bool code = false;
                string last = null;
                for (int i = 0; i < Math.Min(lines.Length, int.Parse(m.Groups[1].Value)); i++)
                {
                    string l = lines[i].TrimEnd(new[] { '\r' });
                    if (l.StartsWith("```")) code = !code;
                    // The title of the document names nothing its file name does not
                    else if (!code && l.StartsWith("##") && heading.IsMatch(l)) last = clean(heading.Match(l).Groups[1].Value);
                }
                if (last != null && !under.Contains(last)) under.Add(last);
            }
            return under.Count == 0 ? null : "update " + JoinList(under, 2) + " in " + name;
        }

        // A small edit to one line, as the words that changed: change "v0.3.6" to "v0.3.7" in desktop-tools
        static string Wording(string name, List<string> plus, List<string> minus)
        {
            if (plus.Count != 1 || minus.Count != 1) return null;
            string a = minus[0].Trim(), b = plus[0].Trim();
            if (a == b) return null;
            string[] x = a.Split(new[] { ' ' }), y = b.Split(new[] { ' ' });
            int start = 0, end = 0;
            while (start < x.Length && start < y.Length && x[start] == y[start]) start++;
            while (end < x.Length - start && end < y.Length - start && x[x.Length - 1 - end] == y[y.Length - 1 - end]) end++;
            char[] edges = { '"', '\'', ',', ';', '.', '(', ')', '<', '>', '{', '}' };
            string was = string.Join(" ", x.Skip(start).Take(x.Length - start - end)).Trim(edges), now = string.Join(" ", y.Skip(start).Take(y.Length - start - end)).Trim(edges);
            if (was == now || was.Length > 32 || now.Length > 32 || Regex.IsMatch(was + now, "[\"'=<>{}()]")) return null;
            if (was.Length == 0) return "add \"" + now + "\" to " + name;
            if (now.Length == 0) return "remove \"" + was + "\" from " + name;
            return "change \"" + was + "\" to \"" + now + "\" in " + name;
        }

        static string Parent(string path)
        {
            int slash = path.Replace('\\', '/').LastIndexOf('/');
            return slash < 0 ? "" : path.Substring(0, slash);
        }

        static string Leaf(string path)
        {
            int slash = path.Replace('\\', '/').LastIndexOf('/');
            return slash < 0 ? path : path.Substring(slash + 1);
        }

        static string Folder(string path)
        {
            string parent = Parent(path);
            if (parent.Length == 0) return "";
            if (Regex.IsMatch(path, "(^|[\\\\/])Tests[\\\\/]")) return "tests";
            string folder = Leaf(parent).ToLowerInvariant();
            string noun;
            return nouns.TryGetValue(folder, out noun) ? noun : folder;
        }

        // "MasonMarkCI" -> "MasonMark CI", "CITests" -> "CI tests", "DriftReport" -> "drift report"
        static string SplitWords(string stem)
        {
            string[] tokens = Regex.Split(Regex.Replace(stem, "(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])", " "), "[\\s\\-_.]+").Where(t => t.Length > 0).ToArray();
            List<string> words = new List<string>();
            int i = 0;
            while (i < tokens.Length)
            {
                string match = null;
                int j;
                for (j = tokens.Length - 1; j > i; j--)
                {
                    string joined = string.Concat(tokens.Skip(i).Take(j - i + 1));
                    if (known.Contains(joined)) { match = joined; break; }
                }
                if (match != null) { words.Add(match); i = j + 1; continue; }
                string token = tokens[i];
                words.Add(known.Contains(token) || Regex.IsMatch(token, "^[A-Z0-9]{2,}$") ? token : token.ToLowerInvariant());
                i++;
            }
            return string.Join(" ", words);
        }

        static string Label(string path)
        {
            string leaf = Leaf(path);
            if (Regex.IsMatch(leaf, "^(README|CHANGELOG|LICENSE|SKILL)\\.", RegexOptions.IgnoreCase) || leaf.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) return "docs";
            if (leaf == "package.json") return "package version";
            string stem = Regex.Replace(leaf, "\\.meta$", "", RegexOptions.IgnoreCase);
            stem = Regex.Replace(stem, "\\.[^.]+$", "");
            stem = Regex.Replace(stem, "^I(?=[A-Z][a-z])", "");
            string label = SplitWords(stem);
            if (label.Length == 0) label = leaf;
            // "desktop-tools/8.webp" is "desktop tools 8"
            if (Regex.IsMatch(label, "^\\d+$") && Parent(path).Length > 0) label = SplitWords(Leaf(Parent(path))) + " " + label;
            string parent = Parent(path), noun;
            if (parent.Length > 0 && nouns.TryGetValue(Leaf(parent).ToLowerInvariant(), out noun) && !Regex.IsMatch(label, "\\b" + noun + "$")) label += " " + noun;
            return label;
        }

        static readonly string[] notNames = { "if", "for", "foreach", "while", "switch", "catch", "return", "new", "function", "using", "lock", "typeof", "sizeof", "nameof", "else", "var", "await", "async", "get", "set", "Main", "constructor" };

        static readonly Regex definition = new Regex("(?:\\b(?:function|class|interface|struct|enum|def|func|fun)\\s+)([A-Za-z_$][\\w$]*)|\\b(?:public|private|protected|internal|static|override)\\b[\\w\\s<>\\[\\],.?]*?\\s([A-Za-z_]\\w*)\\s*\\(|\\b(?:const|let|var)\\s+([A-Za-z_$][\\w$]*)\\s*=\\s*(?:async\\s*)?(?:function|\\([^)]*\\)\\s*=>|\\w+\\s*=>)");

        static string Defined(string line)
        {
            if (Regex.IsMatch(line, "^\\s*(//|\\*|#|/\\*)")) return null;
            Match m = definition.Match(line);
            if (!m.Success) return null;
            string n = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value;
            return notNames.Contains(n) || n.Length < 3 ? null : n;
        }

        // What an edit did to the functions and classes of a file: "add MeasureCorner to LaunchWick", or the ones it touched.
        // The names with the most changed lines come first. Null when the file has no such names.
        static string Members(string name, string path, string diff)
        {
            if (!Regex.IsMatch(path, "\\.(cs|js|mjs|cjs|jsx|ts|tsx|astro|vue|svelte|html|py|kt|java|swift|go|rs|cpp|h|css|scss)$", RegexOptions.IgnoreCase)) return null;
            bool css = Regex.IsMatch(path, "\\.s?css$", RegexOptions.IgnoreCase);
            Dictionary<string, int> weight = new Dictionary<string, int>();
            HashSet<string> added = new HashSet<string>(), removed = new HashSet<string>();
            string current = null;
            bool inside = false;
            foreach (string raw in diff.Split(new[] { '\n' }))
            {
                string line = raw.TrimEnd(new[] { '\r' });
                if (line.StartsWith("@@"))
                {
                    inside = true;
                    int end = line.IndexOf("@@", 2, StringComparison.Ordinal);
                    string head = end > 0 ? line.Substring(end + 2) : "";
                    current = css ? null : Defined(head);
                    continue;
                }
                if (!inside || line.Length < 2 || (line[0] != '+' && line[0] != '-')) continue;
                string text = line.Substring(1), n = css ? Selector(text) : Defined(text);
                if (n != null) { current = n; (line[0] == '+' ? added : removed).Add(n); }
                if (current == null || text.Trim().Length < 2) continue;
                int w;
                weight.TryGetValue(current, out w);
                weight[current] = w + 1;
            }
            Func<IEnumerable<string>, List<string>> ranked = names => names.OrderByDescending(n => weight.ContainsKey(n) ? weight[n] : 0).ToList();
            List<string> fresh = ranked(added.Where(n => !removed.Contains(n))), gone = ranked(removed.Where(n => !added.Contains(n)));
            // One gone and one new is a rename
            if (fresh.Count == 1 && gone.Count == 1) return "replace " + gone[0] + " with " + fresh[0] + " in " + name;
            List<string> old = ranked(weight.Keys.Where(n => !fresh.Contains(n) && !gone.Contains(n)));
            // New names say most, unless the bulk of the edit went into what was already there
            int into = fresh.Sum(n => weight.ContainsKey(n) ? weight[n] : 0), touched = old.Sum(n => weight[n]);
            if (fresh.Count > 0 && into * 2 >= touched) return "add " + JoinList(fresh, 3) + " to " + name;
            if (old.Count > 0) return "update " + JoinList(old, 3) + " in " + name;
            if (gone.Count > 0) return "remove " + JoinList(gone, 3) + " from " + name;
            return fresh.Count > 0 ? "add " + JoinList(fresh, 3) + " to " + name : null;
        }

        static string Selector(string line)
        {
            Match m = Regex.Match(line, "^\\s*([.#][\\w-]+)[^{};]*\\{");
            return m.Success ? m.Groups[1].Value : null;
        }

        static string JoinList(List<string> names, int max)
        {
            if (names.Count > max) names = names.Take(max).Concat(new[] { (names.Count - max) + " more" }).ToList();
            if (names.Count == 1) return names[0];
            return string.Join(", ", names.Take(names.Count - 1)) + " and " + names[names.Count - 1];
        }

        static string JoinNames(List<Change> items)
        {
            // Pictures and sounds count; their names say little
            Regex media = new Regex("\\.(png|jpe?g|webp|gif|svg|ico|mp4|wav|mp3|ogg)$", RegexOptions.IgnoreCase);
            int pictures = items.Count(f => media.IsMatch(f.Path));
            string tail = null;
            if (pictures > 1)
            {
                tail = Count(pictures, items.Any(f => Regex.IsMatch(f.Path, "\\.(mp4|wav|mp3|ogg)$", RegexOptions.IgnoreCase)) ? "media file" : "image");
                items = items.Where(f => !media.IsMatch(f.Path)).ToList();
                if (items.Count == 0) return tail;
            }
            List<string> names = items.Select(f => Label(f.Path)).Distinct().ToList();
            if (names.Count > 3)
            {
                // Many files: name the folders they sit in instead ("drift, rules, window and tests")
                names = items.Select(f =>
                {
                    string label = Label(f.Path);
                    if (label == "docs" || label == "package version") return label;
                    string folder = Folder(f.Path);
                    // "src" says nothing; the file itself does
                    return folder.Length > 0 && !Regex.IsMatch(folder, "^(src|public|assets|scripts|_.*|\\..*)$") ? folder : label;
                }).Distinct().ToList();
            }
            if (tail != null) names.Insert(Math.Min(names.Count, 3), tail);
            return JoinList(names, 4);
        }
    }

    // The commit message box: a WPF text box with Windows' own spell check (red underlines, suggestions on right-click),
    // hosted in the dialog. A plain box takes over if WPF is missing.
    class MessageField
    {
        public Control Control;
        public Func<string> Get;
        public Action<string> Set;
        public Action Focus;

        public static MessageField Create(string text, Action enter)
        {
            try { return Spelled(text, enter); }
            catch { return Plain(text, enter); }
        }

        static MessageField Plain(string text, Action enter)
        {
            TextBox box = new TextBox { Text = text, Width = Look.S(466), Multiline = true, WordWrap = true, BorderStyle = BorderStyle.None, Font = Look.Body, ForeColor = Look.Ink };
            box.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; enter(); } };
            EventHandler grow = (s, e) => box.Height = Fit(box.Text, box.Font, box.Width - Look.S(8));
            box.TextChanged += grow;
            grow(null, null);
            MessageField f = new MessageField { Control = Framed(box) };
            f.Get = () => box.Text;
            f.Set = t => box.Text = t;
            f.Focus = () => { box.Focus(); box.SelectAll(); };
            return f;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static MessageField Spelled(string text, Action enter)
        {
#if NO_WPF
            return Plain(text, enter);
#else
            System.Windows.Controls.TextBox box = new System.Windows.Controls.TextBox();
            box.Text = text;
            box.Language = System.Windows.Markup.XmlLanguage.GetLanguage("en-US");
            System.Windows.Controls.SpellCheck.SetIsEnabled(box, true);
            box.FontFamily = new System.Windows.Media.FontFamily(Look.Body.FontFamily.Name + ", Segoe UI");
            box.FontSize = Look.Body.SizeInPoints * 96 / 72;
            box.Background = Brush(Look.Paper2);
            box.Foreground = Brush(Look.Ink);
            box.CaretBrush = Brush(Look.Ink);
            box.SelectionBrush = Brush(Look.Accent);
            // The rounded frame around it draws the border
            box.BorderThickness = new System.Windows.Thickness(0);
            box.Padding = new System.Windows.Thickness(0, 2, 0, 0);
            box.TextWrapping = System.Windows.TextWrapping.Wrap;
            box.VerticalContentAlignment = System.Windows.VerticalAlignment.Top;
            box.KeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Enter) { e.Handled = true; enter(); } };

            System.Windows.Forms.Integration.ElementHost host = new System.Windows.Forms.Integration.ElementHost();
            host.Size = new Size(Look.S(466), Look.S(22));
            host.BackColor = Look.Paper2;
            host.Child = box;
            // WPF paints its window white until the first frame unless told the colour
            box.Loaded += (s, e) =>
            {
                System.Windows.Interop.HwndSource source = System.Windows.PresentationSource.FromVisual(box) as System.Windows.Interop.HwndSource;
                if (source != null && source.CompositionTarget != null) source.CompositionTarget.BackgroundColor = Brush(Look.Paper2).Color;
            };
            // The box grows a line at a time, so a long suggestion is visible at once
            Action grow = () => host.Height = Fit(box.Text, Look.Body, host.Width - Look.S(12));
            box.TextChanged += (s, e) => grow();
            grow();

            MessageField f = new MessageField { Control = Framed(host) };
            f.Get = () => box.Text;
            f.Set = t => box.Text = t;
            f.Focus = () => { host.Focus(); box.Focus(); box.SelectAll(); };
            return f;
#endif
        }

        static Control Framed(Control c)
        {
            Frame f = new Frame(c, Look.S(480), Look.InputHeight, true);
            f.Grow();
            return f;
        }

        // The height that shows the whole text wrapped at this width, up to six lines
        static int Fit(string text, Font font, int width)
        {
            int line = TextRenderer.MeasureText("Ag", font).Height;
            Size size = TextRenderer.MeasureText(string.IsNullOrEmpty(text) ? "Ag" : text, font, new Size(Math.Max(10, width), int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl);
            int lines = Math.Max(1, Math.Min(6, (size.Height + line - 1) / line));
            return lines * line + Look.S(6);
        }

#if !NO_WPF
        static System.Windows.Media.SolidColorBrush Brush(Color c)
        {
            return new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(c.R, c.G, c.B));
        }
#endif
    }

    // The changed files: name first, its folder behind it, and what happened to it on the right
    class FileList : SoftList
    {
        // Porcelain lines from git; a line starting with # is a repo's name
        public static Frame Of(IEnumerable<string> porcelain, int most)
        {
            FileList list = new FileList { SelectionMode = SelectionMode.None, TabStop = false, ItemHeight = Look.S(26) };
            foreach (string l in porcelain) list.Items.Add(l);
            return new Frame(list, Look.S(480), Math.Min(Look.S(most), list.Items.Count * list.ItemHeight + Look.S(10)), false);
        }

        static string Kind(string l, out Color color)
        {
            color = Look.Accent;
            if (l.StartsWith("??")) return "New";
            string xy = l.Substring(0, Math.Min(2, l.Length));
            if (xy.Contains("A")) return "New";
            color = Look.Danger;
            if (xy.Contains("D")) return "Deleted";
            color = Look.Amber;
            return xy.Contains("R") ? "Renamed" : "Changed";
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= Items.Count) return;
            using (SolidBrush b = new SolidBrush(BackColor)) e.Graphics.FillRectangle(b, e.Bounds);
            string l = (string)Items[e.Index];
            Rectangle r = new Rectangle(e.Bounds.X + Look.S(8), e.Bounds.Y, e.Bounds.Width - Look.S(16), e.Bounds.Height);
            if (l.StartsWith("#")) { Draw.Label(e.Graphics, l.Substring(1), Look.Bold, r, Look.Ink, TextFormatFlags.EndEllipsis); return; }

            Color color;
            string kind = Kind(l, out color);
            int side = Look.S(64);
            Draw.Label(e.Graphics, kind, Look.Small, r, color, TextFormatFlags.Right);
            string path = l.Substring(Math.Min(3, l.Length)).Trim(new[] { '"' }), tail = path.TrimEnd(new[] { '/' });
            int cut = tail.LastIndexOf('/');
            string file = path.Substring(cut + 1), dir = cut > 0 ? path.Substring(0, cut) : "";
            int width = Math.Min(r.Width - side, TextRenderer.MeasureText(file, Look.Body).Width);
            Draw.Label(e.Graphics, file, Look.Body, new Rectangle(r.X, r.Y, width, r.Height), Look.Ink, TextFormatFlags.EndEllipsis);
            if (r.Width - side - width > Look.S(30))
                Draw.Label(e.Graphics, dir, Look.Small, new Rectangle(r.X + width, r.Y, r.Width - side - width, r.Height), Look.Muted, TextFormatFlags.EndEllipsis);
        }
    }

    class CommitDialog : Dialog
    {
        // One message per repo with changes, each suggested from that repo's own files
        readonly Dictionary<string, MessageField> messages = new Dictionary<string, MessageField>(StringComparer.OrdinalIgnoreCase);
        bool pushOnly;

        public string MessageFor(string repo)
        {
            MessageField f;
            return !pushOnly && messages.TryGetValue(repo, out f) ? f.Get().Trim() : "";
        }

        public CommitDialog(string name, List<string> repos) : base("Commit " + name)
        {
            bool suite = repos.Count > 1;
            int files = 0, ahead = 0;
            FlowLayoutPanel sections = UI.Strip(FlowDirection.TopDown);
            MessageField first = null;
            foreach (string r in repos)
            {
                Changes c = Projects.RepoChanges(r);
                string status = Projects.Git(r, "status --porcelain") ?? "";
                string[] lines = status.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd(new[] { '\r' })).ToArray();
                if (lines.Length == 0 && c.Ahead == 0) continue;
                files += lines.Length;
                ahead += c.Ahead;

                // In a suite, each repo gets its own heading, file list and message
                if (suite)
                {
                    Label h = UI.Text(Path.GetFileName(r) + (c.Ahead > 0 ? "   " + c.Ahead + " to push" : ""), Look.Bold, Look.Ink);
                    h.Margin = Look.P(0, sections.Controls.Count == 0 ? 0 : 18, 0, 6);
                    sections.Controls.Add(h);
                }
                if (lines.Length > 0)
                {
                    Frame list = FileList.Of(lines, suite ? 140 : 270);
                    list.Margin = Look.P(0, 0, 0, 10);
                    sections.Controls.Add(list);

                    sections.Controls.Add(Heading("Commit message", false));
                    sections.Controls[sections.Controls.Count - 1].Margin = Look.P(0, 2, 0, 6);
                    MessageField m = MessageField.Create(CommitSuggestion.For(new[] { r }), () => DialogResult = DialogResult.OK);
                    messages[r] = m;
                    sections.Controls.Add(m.Control);
                    if (first == null) first = m;
                }
            }

            List<string> parts = new List<string>();
            if (files > 0) parts.Add(files + (files == 1 ? " file changed" : " files changed"));
            if (ahead > 0) parts.Add(ahead + (ahead == 1 ? " commit not pushed" : " commits not pushed"));
            Body.Controls.Add(Heading(parts.Count > 0 ? string.Join(", ", parts) : "Nothing to commit", true));

            // Many repos scroll inside the dialog, so it never grows past the screen
            sections.PerformLayout();
            int most = Look.S(520);
            if (sections.PreferredSize.Height > most)
            {
                Panel scroll = new Panel { AutoScroll = true, Size = new Size(sections.PreferredSize.Width + SystemInformation.VerticalScrollBarWidth + Look.S(4), most), Margin = Padding.Empty };
                Draw.Scrollbars(scroll);
                sections.Location = Point.Empty;
                scroll.Controls.Add(sections);
                Body.Controls.Add(scroll);
            }
            else Body.Controls.Add(sections);

            Button commit = UI.TextButton("Commit and push", true);
            commit.DialogResult = DialogResult.OK;
            Button push = UI.TextButton("Push only", false);
            push.Click += (s, e) => { pushOnly = true; DialogResult = DialogResult.OK; };
            Button cancel = UI.TextButton("Cancel", false);
            cancel.DialogResult = DialogResult.Cancel;
            Body.Controls.Add(Buttons(commit, push, cancel));
            AcceptButton = commit;
            CancelButton = cancel;
            if (first != null) Shown += delegate { first.Focus(); };
        }

    }

    class DiscardDialog : Dialog
    {
        CheckBox includeNew;
        public bool IncludeNew { get { return includeNew != null && includeNew.Checked; } }

        public DiscardDialog(string title, List<KeyValuePair<string, string[]>> dirty) : base("Discard changes in " + title)
        {
            int changed = dirty.Sum(kv => kv.Value.Count(l => !l.StartsWith("??")));
            int added = dirty.Sum(kv => kv.Value.Count(l => l.StartsWith("??")));
            Body.Controls.Add(Heading("These uncommitted changes go back to the last commit. This cannot be undone.", true));

            List<string> lines = new List<string>();
            foreach (KeyValuePair<string, string[]> kv in dirty)
            {
                if (dirty.Count > 1) lines.Add("#" + Path.GetFileName(kv.Key));
                lines.AddRange(kv.Value);
            }
            Body.Controls.Add(FileList.Of(lines, 270));

            if (added > 0)
            {
                includeNew = new Tick { Text = "Also delete the " + added + (added == 1 ? " new file" : " new files") + " git does not track yet", Margin = Look.P(0, 10, 0, 0) };
                Body.Controls.Add(includeNew);
            }

            Button discard = UI.TextButton(changed > 0 ? "Discard " + changed + (changed == 1 ? " change" : " changes") : "Discard", false);
            // With only new files, the button waits for the box: otherwise it would discard nothing
            if (changed == 0 && includeNew != null)
            {
                discard.Enabled = false;
                includeNew.CheckedChanged += (s, e) => discard.Enabled = includeNew.Checked;
            }
            discard.ForeColor = Look.Danger;
            discard.FlatAppearance.BorderColor = Look.Danger;
            discard.DialogResult = DialogResult.OK;
            Button cancel = UI.TextButton("Cancel", false);
            cancel.DialogResult = DialogResult.Cancel;
            Body.Controls.Add(Buttons(discard, cancel));
            CancelButton = cancel;
        }
    }

    class RoundRadio : RadioButton
    {
        public RoundRadio()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            AutoSize = true;
            Font = Look.Body;
            ForeColor = Look.Ink;
            Cursor = Cursors.Hand;
        }

        public override Size GetPreferredSize(Size proposed)
        {
            Size t = TextRenderer.MeasureText(Text, Font);
            return new Size(t.Width + Look.S(28), Math.Max(Look.S(24), t.Height));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Color under = Parent != null ? Parent.BackColor : Look.Paper;
            e.Graphics.Clear(under);
            Rectangle r = new Rectangle(1, (Height - Look.S(18)) / 2, Look.S(18), Look.S(18));
            Draw.Box(e.Graphics, r, 9, Checked ? Look.Accent : Draw.Mix(under, Look.Ink, 0.05f), Checked ? Look.Accent : Draw.Mix(under, Look.Ink, 0.5f));
            if (Checked) using (SolidBrush b = new SolidBrush(Draw.On(Look.Accent))) e.Graphics.FillEllipse(b, Rectangle.Inflate(r, -Look.S(5), -Look.S(5)));
            if (Focused && ShowFocusCues) using (Pen p = new Pen(Look.Ink)) e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            Draw.Label(e.Graphics, Text, Font, new Rectangle(r.Right + Look.S(8), 0, Width - r.Right - Look.S(8), Height), ForeColor, TextFormatFlags.NoPadding);
        }
    }

    // One setting for who can see a site: a code, everyone, or no one
    class AccessDialog : Dialog
    {
        RadioButton code, open, closed;
        TextBox codeBox;

        public string Value
        {
            get { return open.Checked ? "OPEN" : closed.Checked ? "CLOSED" : codeBox.Text.Trim(); }
        }

        public AccessDialog(string name) : base("Access to " + name)
        {
            Body.Controls.Add(Heading("Who can see " + name + "?", true));

            FlowLayoutPanel codeRow = UI.Strip(FlowDirection.LeftToRight);
            code = Radio("Visitors need this code:");
            codeBox = new TextBox();
            Frame codeFrame = new Frame(codeBox, Look.S(130), Look.InputHeight, true);
            codeFrame.Margin = Look.P(8, 0, 0, 0);
            codeBox.TextChanged += (s, e) => { if (codeBox.Text.Length > 0) code.Checked = true; };
            codeRow.Controls.AddRange(new Control[] { code, codeFrame });
            Body.Controls.Add(codeRow);

            open = Radio("Everyone, and the code page goes away");
            closed = Radio("No one, not even with a code");
            Body.Controls.Add(open);
            Body.Controls.Add(closed);
            // The first choice lives in its own row, so the three are kept to one by hand
            RadioButton[] all = { code, open, closed };
            foreach (RadioButton r in all)
            {
                RadioButton self = r;
                r.CheckedChanged += (s, e) => { if (self.Checked) foreach (RadioButton o in all) if (o != self) o.Checked = false; };
            }
            code.Checked = true;

            Label note = UI.Text("Takes effect right away. Search engines stay out until you unveil.", Look.Body, Look.Muted);
            note.Margin = Look.P(0, 12, 0, 0);
            Body.Controls.Add(note);

            Button save = UI.TextButton("Save", true);
            save.Click += (s, e) =>
            {
                if (code.Checked && codeBox.Text.Trim().Length == 0) { codeBox.Focus(); return; }
                if (code.Checked && Regex.IsMatch(codeBox.Text.Trim(), "^(open|closed)$", RegexOptions.IgnoreCase)) { UI.Say(this, "OPEN and CLOSED are taken; pick another code."); return; }
                DialogResult = DialogResult.OK;
            };
            Button cancel = UI.TextButton("Cancel", false);
            cancel.DialogResult = DialogResult.Cancel;
            Body.Controls.Add(Buttons(save, cancel));
            AcceptButton = save;
            CancelButton = cancel;
        }

        RadioButton Radio(string text)
        {
            RadioButton r = new RoundRadio();
            r.Text = text;
            r.Margin = Look.P(0, 4, 0, 4);
            return r;
        }
    }

    // ---------- the panel ----------

    class MainPanel : Form
    {
        State state;
        TableLayoutPanel stack, header, grid;
        Control mark;
        Label title;
        Button reload, settings, collapse, close;
        readonly Dictionary<string, Label> dots = new Dictionary<string, Label>();
        // Changes per repo, keyed by the repo's folder, for the dots in a suite's dropdowns
        Dictionary<string, Changes> repoChanges = new Dictionary<string, Changes>(StringComparer.OrdinalIgnoreCase);
        System.Windows.Forms.Timer dotTimer, watchTimer;
        FileSystemWatcher watcher, csprojWatcher, repoWatcher, apkWatcher;
        DateTime lastDots = DateTime.MinValue;
        int headings;

        static readonly Dictionary<string, string> verbTip = new Dictionary<string, string>
        {
            { "Discard", "Discard uncommitted changes in {0}" },
            { "Run", "Run {0} locally" },
            { "Install", "Install {0} on the connected Android device" },
            { "Commit", "Commit and push {0}" },
            { "Publish", "Publish {0}: develop goes live, still behind the access code" },
            { "Deploy", "Deploy {0}" },
            { "Unveil", "Unveil {0}: make the full site public" },
            { "Access", "Access to {0}: a code, everyone, or no one" },
            { "Set Password", "Set the password for {0}" },
            { "Take Offline", "Take {0} offline" },
        };
        static readonly string[] filled = { "Publish", "Deploy" };
        static readonly string[] warning = { "Unveil", "Take Offline", "Discard" };
        static readonly int[] pad = { 16, 14, 14, 14 }; // left, top, right, bottom
        // Folded size shared by the OpusGrade desktop apps: mark, name, a number, unfold and close.
        // Folded, the X is as far from the side as from the top.
        const int FoldedWidth = 200, FoldedHeight = 32, FoldedRight = 3;

        public MainPanel()
        {
            state = State.Load();
            Look.Load(state.Theme);
            if (state.Root == null && Installer.IsInstalledCopy)
            {
                using (FolderBrowserDialog f = new FolderBrowserDialog { Description = "Pick the folder that holds your project folders" })
                    if (f.ShowDialog() == DialogResult.OK) { state.Root = f.SelectedPath; state.Save(); }
            }
            Projects.Root = state.Root ?? DefaultRoot();

            Text = Program.Name;
            FormBorderStyle = FormBorderStyle.None;
            TopMost = true;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Look.Paper;
            Font = Look.Body;
            AutoScaleMode = AutoScaleMode.None;

            UI.Tips = new ToolTip { ShowAlways = true, InitialDelay = 300, ReshowDelay = 100 };

            stack = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty };
            Controls.Add(stack);
            BuildHeader();
            grid = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty };
            stack.Controls.Add(header, 0, 0);
            stack.Controls.Add(grid, 0, 1);

            if (state.Projects == null) state.Projects = FirstRunList();
            state.Projects = Tidy(state.Projects);
            BuildGrid();
            Remote.Apply(state.Remote, state.RemoteTeam, state.RemoteAud, () => state.Projects, () => repoChanges);
            Relay.Apply(state.Phones);

            // Edits in the working tree are picked up every 30 seconds while the panel is in use, whenever it gets focus,
            // and every 5 minutes folded or behind other windows, because a round starts two git commands for each project
            dotTimer = new System.Windows.Forms.Timer { Interval = 30000 };
            dotTimer.Tick += (s, e) => { if (!state.Collapsed && Form.ActiveForm != null || (DateTime.Now - lastDots).TotalSeconds > 290) RefreshDots(); };
            dotTimer.Start();
            Activated += (s, e) => { if ((DateTime.Now - lastDots).TotalSeconds > 3) RefreshDots(); };

            // New or removed bats show up on their own
            watchTimer = new System.Windows.Forms.Timer { Interval = 700 };
            watchTimer.Tick += (s, e) => { watchTimer.Stop(); KeepBottom(BuildGrid); RefreshDots(); };
            try
            {
                watcher = new FileSystemWatcher(Projects.Root, "*.bat") { IncludeSubdirectories = true, EnableRaisingEvents = true };
                FileSystemEventHandler changed = (s, e) => { if (IsHandleCreated && !IsDisposed) BeginInvoke(new Action(() => { watchTimer.Stop(); watchTimer.Start(); })); };
                watcher.Created += changed;
                watcher.Deleted += changed;
                watcher.Renamed += (s, e) => changed(s, e);

                // So does a new .NET app. Unity rewrites its own .csproj files all the time, those do not count.
                csprojWatcher = new FileSystemWatcher(Projects.Root, "*.csproj") { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName, EnableRaisingEvents = true };
                FileSystemEventHandler app = (s, e) => { if (!Projects.IsGame(Path.GetDirectoryName(e.FullPath))) changed(s, e); };
                csprojWatcher.Created += app;
                csprojWatcher.Deleted += app;
                csprojWatcher.Renamed += (s, e) => app(s, e);

                // A folder that becomes a git repo, or stops being one, gets or loses Commit and Discard on its own
                repoWatcher = new FileSystemWatcher(Projects.Root, ".git") { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.DirectoryName | NotifyFilters.FileName, EnableRaisingEvents = true };
                repoWatcher.Created += changed;
                repoWatcher.Deleted += changed;

                // An app that was just built gets its Install button
                apkWatcher = new FileSystemWatcher(Projects.Root, "*.apk") { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName, EnableRaisingEvents = true };
                apkWatcher.Created += changed;
                apkWatcher.Deleted += changed;
                apkWatcher.Renamed += (s, e) => changed(s, e);
            }
            catch { }

            MoveOldStartup();
        }

        static string DefaultRoot()
        {
            string exeDir = Path.GetDirectoryName(Application.ExecutablePath);
            return Path.GetFileName(exeDir) == Program.Name ? Path.GetDirectoryName(exeDir) : exeDir;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.RoundCorners(Handle);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            Place();
            RefreshDots();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            // Frees the port before the next LaunchWick, after an update or restart, wants it
            Remote.Stop();
            Relay.Stop();
            Notices.Hide();
            Sites.StopAll();
            SaveState();
            base.OnFormClosed(e);
        }

        // ---------- header ----------

        void BuildHeader()
        {
            header = new TableLayoutPanel { ColumnCount = 3, AutoSize = true, Dock = DockStyle.Fill, Margin = Look.P(0, 0, 0, 10), Cursor = Cursors.SizeAll };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            FlowLayoutPanel left = UI.Strip(FlowDirection.LeftToRight);
            FlowLayoutPanel right = UI.Strip(FlowDirection.LeftToRight);
            mark = new Emblem(true, 20);
            mark.Margin = Look.P(0, 3, 0, 0);
            title = UI.Text(Program.Name, Look.Bold, Look.Ink);
            title.Margin = Look.P(3, 5, 8, 0);
            reload = UI.IconButton(Glyph.Reload, "Reload");
            settings = UI.IconButton(Glyph.Settings, "Settings");
            collapse = UI.IconButton(state.Collapsed ? Glyph.Up : Glyph.Down, state.Collapsed ? "Unfold" : "Fold");
            close = UI.IconButton(Glyph.Close, "Close LaunchWick");
            close.FlatAppearance.MouseOverBackColor = Look.CloseHover;
            left.Controls.AddRange(new Control[] { mark, title, reload });
            right.Controls.AddRange(new Control[] { settings, collapse, close });
            header.Controls.Add(left, 0, 0);
            header.Controls.Add(right, 2, 0);

            MouseEventHandler drag = (s, e) =>
            {
                if (e.Button != MouseButtons.Left) return;
                Point before = Location;
                Native.Drag(this);
                if (Location != before) Dropped(before);
                SaveState();
            };
            foreach (Control c in new Control[] { header, left, right, mark, title }) c.MouseDown += drag;

            ContextMenuStrip menu = UI.Menu();
            menu.ShowCheckMargin = true;
            // The same order as in the right-click menu of every other foldable tab
            ToolStripItem open = menu.Items.Add("Open " + Program.Name, null, (s, e) => SetCollapsed(!state.Collapsed));
            menu.Items.Add("Settings", null, (s, e) => ShowSettings());
            ToolStripMenuItem position = new ToolStripMenuItem("Position");
            for (int i = 0; i < CornerKeys.Length; i++)
            {
                string key = CornerKeys[i];
                position.DropDownItems.Add(CornerNames[i], null, (s, e) => { MoveTo(key); SaveState(); }).Tag = key;
            }
            ToolStripDropDownMenu corners = (ToolStripDropDownMenu)position.DropDown;
            corners.Renderer = new ThemedRenderer();
            corners.ShowImageMargin = false;
            corners.ShowCheckMargin = true;
            menu.Items.Add(position);
            ToolStripMenuItem start = new ToolStripMenuItem("Start with Windows", null, (s, e) => Startup.Set(!Startup.IsOn()));
            menu.Items.Add(start);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Open projects folder", null, (s, e) => Process.Start("explorer.exe", "\"" + Projects.Root + "\""));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Quit", null, (s, e) => Close());
            menu.Opening += (s, e) =>
            {
                open.Text = (state.Collapsed ? "Open " : "Fold ") + Program.Name;
                start.Checked = Startup.IsOn();
                foreach (ToolStripMenuItem item in position.DropDownItems) item.Checked = (string)item.Tag == state.Corner;
            };
            ContextMenuStrip = menu;

            reload.Click += (s, e) => { KeepBottom(BuildGrid); RefreshDots(); };
            settings.Click += (s, e) => ShowSettings();
            collapse.Click += (s, e) => SetCollapsed(!state.Collapsed);
            close.Click += (s, e) => Close();
        }

        // ---------- sizing and placing ----------

        // The window is sized by hand around its content, so the padding holds on every side
        void Fit()
        {
            header.Margin = Look.P(0, 0, 0, state.Collapsed ? 0 : 10);
            // Collapsed, the tab keeps only the name, unfold and close, at the width a folded RibbonFeed has
            reload.Visible = !state.Collapsed;
            settings.Visible = !state.Collapsed;
            // The name keeps 8 pixels from the reload button; folded there is none, and they would push the tab past its width
            title.Margin = Look.P(3, 5, state.Collapsed ? 0 : 8, 0);
            int right = state.Collapsed ? FoldedRight : pad[2];
            header.MinimumSize = new Size(state.Collapsed ? Look.S(FoldedWidth - pad[0] - right) : 0, 0);
            collapse.Width = Look.S(state.Collapsed ? 24 : 30);
            collapse.Margin = close.Margin = state.Collapsed ? Padding.Empty : Look.P(1, 0, 1, 0);
            grid.Visible = !state.Collapsed;
            stack.PerformLayout();
            Size size = stack.PreferredSize;
            int width = size.Width + Look.S(pad[0] + right);
            if (state.Collapsed)
            {
                // Collapsed, the header sits centered in a tab as tall as a folded RibbonFeed
                int height = Math.Max(Look.S(FoldedHeight), size.Height);
                stack.Location = new Point(Look.S(pad[0]), (height - size.Height) / 2);
                ClientSize = new Size(width, height);
                return;
            }
            stack.Location = new Point(Look.S(pad[0]), Look.S(pad[1]));
            ClientSize = new Size(width, size.Height + Look.S(pad[1] + pad[3]));
        }

        static readonly string[] CornerKeys = { "BottomLeft", "BottomRight", "TopLeft", "TopRight", "Free" };
        static readonly string[] CornerNames = { "Bottom left corner", "Bottom right corner", "Top left corner", "Top right corner", "Free" };

        // Dropped somewhere, the panel stays there as Free. The padding keeps its numbers, so picking a corner again brings back the old place.
        void Dropped(Point before)
        {
            // Open and pushed in by the screen edge, a move to the side leaves the height of the tab alone
            bool aside = !state.Collapsed && state.Corner == "Free" && state.Bottom.HasValue && before.Y + Height != state.Bottom.Value && Math.Abs(Top - before.Y) <= Look.S(24);
            state.Corner = "Free";
            state.Left = Left;
            if (!aside) state.Bottom = Bottom;
            SnapCorner();
        }

        void MoveTo(string corner)
        {
            if (corner == "Free" && state.Corner != "Free") { state.Left = Left; state.Bottom = Bottom; }
            state.Corner = corner;
            SnapCorner();
        }

        // At a corner the panel keeps its padding after every change; Free, it keeps its bottom edge and stays whole on the screen
        void SnapCorner()
        {
            if (state.Corner == "Free")
            {
                if (!state.Left.HasValue || !state.Bottom.HasValue) return;
                Rectangle on = Screen.FromPoint(new Point(state.Left.Value, state.Bottom.Value - 4)).WorkingArea;
                Left = Math.Max(on.Left, Math.Min(state.Left.Value, on.Right - Width));
                Top = Math.Max(on.Top, Math.Min(state.Bottom.Value, on.Bottom) - Height);
                return;
            }
            Rectangle area = Screen.FromRectangle(Bounds).WorkingArea;
            int mx = Look.S(state.PadX), my = Look.S(state.PadY);
            Left = state.Corner.EndsWith("Left") ? area.Left + mx : area.Right - Width - mx;
            Top = state.Corner.StartsWith("Top") ? area.Top + my : area.Bottom - Height - my;
        }

        void KeepBottom(Action change)
        {
            int bottom = Bottom;
            change();
            Fit();
            Top = bottom - Height;
            SnapCorner();
        }

        void Place()
        {
            Fit();
            Rectangle area = Screen.PrimaryScreen.WorkingArea;
            int left = area.Left + Look.S(state.PadX), bottom = area.Bottom - Look.S(state.PadY);
            if (state.Left.HasValue && state.Bottom.HasValue)
            {
                Point p = new Point(state.Left.Value, state.Bottom.Value - 4);
                if (Screen.AllScreens.Any(s => s.WorkingArea.Contains(p))) { left = state.Left.Value; bottom = state.Bottom.Value; }
            }
            Left = left;
            Top = bottom - Height;
            SnapCorner();
        }

        void SetCollapsed(bool value)
        {
            KeepBottom(() =>
            {
                state.Collapsed = value;
                collapse.Text = value ? Glyph.Up : Glyph.Down;
                UI.Tips.SetToolTip(collapse, value ? "Unfold" : "Fold");
            });
            SaveState();
            // Folded, it looked for changes only every 5 minutes
            if (!value && (DateTime.Now - lastDots).TotalSeconds > 3) RefreshDots();
        }

        void SaveState()
        {
            // Free, these hold the place it was dropped at, also while the screen edge pushes the open panel away from it
            if (state.Corner != "Free" || !state.Left.HasValue || !state.Bottom.HasValue) { state.Left = Left; state.Bottom = Bottom; }
            state.Save();
        }

        // ---------- the project list ----------
        // Saved as one list: "#Section" starts a section, folder names follow.

        // First run: every folder LaunchWick recognises, in the section for its kind
        List<string> FirstRunList()
        {
            List<string> list = state.Categories.Select(c => "#" + c).ToList();
            foreach (string f in Projects.Folders())
            {
                string kind = Kinds.Detect(Path.Combine(Projects.Root, f));
                if (kind != null) InsertInto(list, f, kind);
            }
            return list;
        }

        // Drops missing folders and doubles, and keeps the sections in the order set in settings.
        List<string> Tidy(List<string> list)
        {
            Dictionary<string, List<string>> sections = state.Categories.ToDictionary(c => c, c => new List<string>());
            // Sections from before the kinds were standard: known names move over, the rest are sorted by what the folder is
            string current = null;
            HashSet<string> seen = new HashSet<string>();
            foreach (string p in list)
            {
                if (string.IsNullOrEmpty(p) || p == "---") continue;
                if (p.StartsWith("#")) { current = Kinds.FromOld(p.Substring(1)); continue; }
                if (seen.Contains(p) || !Directory.Exists(Path.Combine(Projects.Root, p))) continue;
                seen.Add(p);
                string kind = current ?? Kinds.Detect(Path.Combine(Projects.Root, p)) ?? "Other";
                sections[kind].Add(p);
            }
            List<string> sorted = new List<string>();
            foreach (string c in state.Categories) { sorted.Add("#" + c); sorted.AddRange(sections[c]); }
            return sorted;
        }

        static void InsertInto(List<string> list, string project, string category)
        {
            int start = list.IndexOf("#" + category);
            if (start < 0) { list.Add("#" + category); start = list.Count - 1; }
            int end = list.Count;
            for (int k = start + 1; k < list.Count; k++) if (list[k].StartsWith("#")) { end = k; break; }
            list.Insert(end, project);
        }

        string CategoryOf(string project)
        {
            string current = null;
            foreach (string p in state.Projects)
            {
                if (p.StartsWith("#")) current = p.Substring(1);
                else if (p == project) return current;
            }
            return null;
        }

        void Changed()
        {
            state.Projects = Tidy(state.Projects);
            KeepBottom(BuildGrid);
            SaveState();
            RefreshDots();
        }

        void MoveProject(string project, int step)
        {
            int i = state.Projects.IndexOf(project), j = i + step;
            if (i < 0 || j < 1 || j >= state.Projects.Count) return;
            state.Projects.RemoveAt(i);
            state.Projects.Insert(j, project);
            Changed();
        }

        void MoveTo(string project, string category)
        {
            state.Projects.Remove(project);
            InsertInto(state.Projects, project, category);
            Changed();
        }

        void RemoveProject(string project)
        {
            state.Projects.Remove(project);
            Changed();
        }

        void AddProject(string project, string category)
        {
            InsertInto(state.Projects, project, category);
            Changed();
        }

        // ---------- rows ----------

        void BuildGrid()
        {
            grid.SuspendLayout();

            // Throw the old rows away properly. Controls that are only cleared keep their
            // tooltips registered, and when one of them still owned a showing tip the
            // panel's ToolTip stopped working until restart.
            List<Control> old = grid.Controls.Cast<Control>().ToList();
            grid.Controls.Clear();
            foreach (Control c in old) c.Dispose();
            UI.Tips.Active = false;
            UI.Tips.Active = true;
            grid.RowStyles.Clear();
            dots.Clear();
            headings = 0;
            List<string> list = state.Projects;
            grid.RowCount = Math.Max(1, list.Count);

            if (!list.Any(p => !p.StartsWith("#")))
            {
                grid.Controls.Add(UI.Text("No projects yet. Add them in settings.", Look.Body, Look.Muted), 0, 0);
            }

            for (int row = 0; row < list.Count; row++)
            {
                string project = list[row];
                if (project.StartsWith("#"))
                {
                    // A heading only when its section has projects
                    if (row + 1 >= list.Count || list[row + 1].StartsWith("#")) continue;
                    Label heading = UI.Text(project.Substring(1), Look.Small, Look.Muted);
                    heading.Margin = Look.P(0, headings > 0 ? 12 : 0, 0, 2);
                    headings++;
                    grid.Controls.Add(heading, 0, row);
                    grid.SetColumnSpan(heading, 2);
                    continue;
                }
                AddRow(project, row);
            }
            grid.ResumeLayout();
        }

        void AddRow(string project, int row)
        {
            // Name, with a dot that turns amber when there is work to commit or push
            FlowLayoutPanel nameCell = UI.Strip(FlowDirection.LeftToRight);
            nameCell.Margin = Look.P(0, 0, 16, 0);
            Label dot = UI.Text("\u25CF", Look.Dot, Look.Paper);
            dot.Margin = Look.P(0, 8, 2, 0);
            dots[project] = dot;
            Label name = UI.Text(project, Look.Body, Look.Ink);
            name.Margin = Look.P(0, 7, 0, 0);
            nameCell.Controls.AddRange(new Control[] { dot, name });

            ContextMenuStrip menu = UI.Menu();
            menu.ShowCheckMargin = true;
            menu.Items.Add("Move up", null, (s, e) => MoveProject(project, -1));
            menu.Items.Add("Move down", null, (s, e) => MoveProject(project, 1));
            ToolStripMenuItem moveTo = new ToolStripMenuItem("Move to");
            string here = CategoryOf(project);
            foreach (string c in state.Categories)
            {
                string target = c;
                ToolStripMenuItem item = new ToolStripMenuItem(c, null, (s, e) => MoveTo(project, target));
                item.Checked = c == here;
                moveTo.DropDownItems.Add(item);
            }
            moveTo.DropDown.Renderer = new ThemedRenderer();
            menu.Items.Add(moveTo);
            menu.Items.Add("Open folder", null, (s, e) => Process.Start("explorer.exe", "\"" + Path.Combine(Projects.Root, project) + "\""));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Remove from the panel", null, (s, e) => RemoveProject(project));
            name.ContextMenuStrip = menu;
            dot.ContextMenuStrip = menu;
            UI.Tips.SetToolTip(name, "Right-click to move it or open its folder");

            grid.Controls.Add(nameCell, 0, row);

            FlowLayoutPanel buttons = UI.Strip(FlowDirection.LeftToRight);
            List<ActionItem> actions = Projects.Actions(project, CategoryOf(project));
            foreach (IGrouping<string, ActionItem> g in actions.GroupBy(a => a.Verb).OrderBy(g => Projects.VerbRank(g.Key)).ThenBy(g => g.Key))
            {
                string verb = g.Key;
                List<ActionItem> items = g.ToList();
                Button b;
                if (items.Count == 1)
                {
                    string tip;
                    b = UI.IconButton(verb == "Open" && items[0].Tool != null ? Glyph.ForOpen(items) : Glyph.For(verb), verb == "Open link" ? "Open " + items[0].Repo
                        : verb == "Open" && items[0].Tool != null ? "Open " + project + " in " + items[0].Tool
                        : verb == "Build" ? Projects.Title(items[0], project)
                        : verbTip.TryGetValue(verb, out tip) ? string.Format(tip, project)
                        // A bat named after its project, like "Portfolio Admin", is one of its tools
                        : verb.StartsWith(project + " ", StringComparison.OrdinalIgnoreCase) ? "Open " + verb : Projects.Named(verb, project));
                    ActionItem only = items[0];
                    b.Click += (s, e) => Run(project, only);
                }
                else
                {
                    // Several actions with one verb: the icon opens a list, single repos first and "all" last
                    b = UI.IconButton((verb == "Open" ? Glyph.ForOpen(items) : Glyph.For(verb)) + Glyph.Caret, verb == "Commit" ? "Commit and push one " + project + " repo, or all of them"
                        : verb == "Discard" ? "Discard changes in one " + project + " repo, or all of them"
                        : verb == "Build" ? "Build one " + project + " app, or all of them"
                        : verb == "Open" ? "Open one of the " + project + " projects in its editor" : verb + ", choose one");
                    b.Width = Look.S(42);
                    ContextMenuStrip drop = UI.Menu();
                    List<ActionItem> single = items.Where(a => !a.Label.StartsWith("All ")).OrderBy(a => a.Label).ToList();
                    List<ActionItem> all = items.Where(a => a.Label.StartsWith("All ")).ToList();
                    bool withDots = verb == "Commit" || verb == "Discard";
                    drop.ShowImageMargin = withDots;
                    foreach (ActionItem a in single.Concat(all))
                    {
                        if (all.Count > 0 && a == all[0] && single.Count > 0) drop.Items.Add(new ToolStripSeparator());
                        ActionItem chosen = a;
                        ToolStripItem item = drop.Items.Add(a.Label, null, (s, e) => Run(project, chosen));
                        if (withDots && !a.Label.StartsWith("All ")) item.Tag = a.Repo;
                    }
                    // Each repo shows the same dot as the projects: amber with changes, grey when clean. Just the dot, no details.
                    drop.ShowItemToolTips = false;
                    if (withDots) drop.Opening += (s, e) =>
                    {
                        foreach (ToolStripItem item in drop.Items)
                        {
                            string repo = item.Tag as string;
                            if (repo == null) continue;
                            Changes c;
                            string what = repoChanges.TryGetValue(repo, out c) ? Projects.Describe(c) : null;
                            item.Image = DotImage(what != null ? Look.Amber : Look.Line);
                        }
                    };
                    Button self = b;
                    b.Click += (s, e) => drop.Show(self, 0, self.Height);
                }
                b.BackColor = Look.Paper2;
                b.FlatAppearance.BorderColor = Look.Line;
                b.ForeColor = filled.Contains(verb) ? Look.Accent : warning.Contains(verb) ? Look.Danger : Look.Ink;
                b.Margin = Look.P(2, 2, 2, 2);
                buttons.Controls.Add(b);
            }
            if (actions.Count == 0)
            {
                Label none = UI.Text("Nothing to run here yet", Look.Body, Look.Muted);
                none.Margin = Look.P(2, 7, 0, 0);
                buttons.Controls.Add(none);
            }
            grid.Controls.Add(buttons, 1, row);
        }

        // ---------- status dots ----------

        static readonly Dictionary<Color, Bitmap> dotImages = new Dictionary<Color, Bitmap>();

        // A round dot for menu items, drawn once per colour
        static Bitmap DotImage(Color color)
        {
            Bitmap b;
            if (dotImages.TryGetValue(color, out b)) return b;
            int size = Look.S(16), d = Look.S(7);
            b = new Bitmap(size, size);
            using (Graphics g = Graphics.FromImage(b))
            using (SolidBrush brush = new SolidBrush(color))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.FillEllipse(brush, (size - d) / 2f, (size - d) / 2f, d, d);
            }
            dotImages[color] = b;
            return b;
        }

        int dotsGeneration;
        readonly Dictionary<string, List<string>> projectRepos = new Dictionary<string, List<string>>();
        readonly Dictionary<string, FileSystemWatcher> gitWatchers = new Dictionary<string, FileSystemWatcher>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> touchedRepos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        System.Windows.Forms.Timer repoTimer;

        // Every repo of every project, read in parallel. A slower, older refresh never overwrites a newer one.
        void RefreshDots()
        {
            lastDots = DateTime.Now;
            int generation = ++dotsGeneration;
            List<string> names = dots.Keys.ToList();
            Task.Factory.StartNew(() =>
            {
                Dictionary<string, List<string>> repos = names.ToDictionary(n => n, n => Projects.LinkedRepos(Path.Combine(Projects.Root, n)));
                List<string> all = repos.Values.SelectMany(r => r).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                System.Collections.Concurrent.ConcurrentDictionary<string, Changes> perRepo = new System.Collections.Concurrent.ConcurrentDictionary<string, Changes>(StringComparer.OrdinalIgnoreCase);
                Parallel.ForEach(all, new ParallelOptions { MaxDegreeOfParallelism = 4 }, r => perRepo[r] = Projects.RepoChanges(r));
                return Tuple.Create(repos, new Dictionary<string, Changes>(perRepo, StringComparer.OrdinalIgnoreCase));
            }).ContinueWith(t =>
            {
                if (IsDisposed || t.IsFaulted || generation != dotsGeneration) return;
                // A repo that was just linked to GitHub, or no longer is, gets or loses its buttons
                List<string> before;
                bool relinked = t.Result.Item1.Any(kv => projectRepos.TryGetValue(kv.Key, out before) && !before.SequenceEqual(kv.Value));
                projectRepos.Clear();
                foreach (KeyValuePair<string, List<string>> kv in t.Result.Item1) projectRepos[kv.Key] = kv.Value;
                repoChanges = t.Result.Item2;
                if (relinked) KeepBottom(BuildGrid);
                foreach (string n in projectRepos.Keys) PaintDot(n);
                CountDots();
                WatchRepos();
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        // For the phone's bubble and notifications: the projects with an amber dot, and what is open in each
        void CountDots()
        {
            List<KeyValuePair<string, string>> open = new List<KeyValuePair<string, string>>();
            foreach (KeyValuePair<string, List<string>> kv in projectRepos)
            {
                Changes sum = new Changes { IsRepo = true };
                foreach (string r in kv.Value)
                {
                    Changes c;
                    if (!repoChanges.TryGetValue(r, out c)) continue;
                    sum.Files += c.Files;
                    sum.Ahead += c.Ahead;
                }
                string what = Projects.Describe(sum);
                if (what != null) open.Add(new KeyValuePair<string, string>(kv.Key, what));
            }
            Relay.SetDots(open);
            TellChanges(open);
        }

        // Notifies once per project that gets something to push, and again only after it was clean in between,
        // like the phone app. What was told is saved, so a restart does not repeat it.
        void TellChanges(List<KeyValuePair<string, string>> open)
        {
            // Turned off, nothing counts as told, so turning it on later reports what is open then
            List<string> now = state.Notices ? open.Select(p => p.Key).ToList() : new List<string>();
            if (state.Notices && now.Except(state.Told).Any()) Notices.Show(Notices.Title(open), Notices.Lines(open, state.Told), () => { if (!IsDisposed) { SetCollapsed(false); Activate(); } });
            if (now.Count == state.Told.Count && !now.Except(state.Told).Any()) return;
            state.Told = now;
            SaveState();
        }

        // A project's dot from its repos' latest results
        void PaintDot(string project)
        {
            Label dot;
            List<string> repos;
            if (!dots.TryGetValue(project, out dot) || dot.IsDisposed || !projectRepos.TryGetValue(project, out repos)) return;
            if (repos.Count == 0) { dot.ForeColor = Look.Paper; UI.Tips.SetToolTip(dot, Projects.Repos(Path.Combine(Projects.Root, project)).Count > 0 ? "Not linked to GitHub yet" : "Not a git repo"); return; }
            Changes sum = new Changes { IsRepo = true };
            foreach (string r in repos)
            {
                Changes c;
                if (!repoChanges.TryGetValue(r, out c)) continue;
                sum.Files += c.Files;
                sum.Ahead += c.Ahead;
            }
            string what = Projects.Describe(sum);
            dot.ForeColor = what != null ? Look.Amber : Look.Line;
            UI.Tips.SetToolTip(dot, what ?? "Everything committed and pushed");
        }

        // Git writes into a repo's .git folder on every commit, push, pull, stage and discard,
        // so watching it updates that repo's dot within a second, wherever the git command ran
        void WatchRepos()
        {
            HashSet<string> wanted = new HashSet<string>(projectRepos.Values.SelectMany(r => r), StringComparer.OrdinalIgnoreCase);
            foreach (string gone in gitWatchers.Keys.Where(k => !wanted.Contains(k)).ToList())
            {
                gitWatchers[gone].Dispose();
                gitWatchers.Remove(gone);
            }
            foreach (string repo in wanted)
            {
                string git = Path.Combine(repo, ".git");
                if (gitWatchers.ContainsKey(repo) || !Directory.Exists(git)) continue;
                try
                {
                    FileSystemWatcher w = new FileSystemWatcher(git) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.DirectoryName };
                    string r = repo;
                    FileSystemEventHandler touched = (s, e) =>
                    {
                        // Object files come with the ref and index writes that follow them, so they add nothing
                        if (e.FullPath.IndexOf("\\objects\\", StringComparison.OrdinalIgnoreCase) >= 0) return;
                        if (IsHandleCreated && !IsDisposed) BeginInvoke(new Action(() => TouchRepo(r)));
                    };
                    w.Changed += touched;
                    w.Created += touched;
                    w.Deleted += touched;
                    w.Renamed += (s, e) => touched(s, e);
                    w.EnableRaisingEvents = true;
                    gitWatchers[repo] = w;
                }
                catch { }
            }
        }

        // Collects the repos git touched and reads them again once git has gone quiet for a moment
        void TouchRepo(string repo)
        {
            touchedRepos.Add(repo);
            if (repoTimer == null)
            {
                repoTimer = new System.Windows.Forms.Timer { Interval = 800 };
                repoTimer.Tick += (s, e) => { repoTimer.Stop(); RefreshTouched(); };
            }
            repoTimer.Stop();
            repoTimer.Start();
        }

        void RefreshTouched()
        {
            List<string> repos = touchedRepos.ToList();
            touchedRepos.Clear();
            int generation = dotsGeneration;
            Task.Factory.StartNew(() => repos.ToDictionary(r => r, r => Projects.RepoChanges(r), StringComparer.OrdinalIgnoreCase)).ContinueWith(t =>
            {
                if (IsDisposed || t.IsFaulted || generation != dotsGeneration) return;
                Dictionary<string, Changes> updated = new Dictionary<string, Changes>(repoChanges, StringComparer.OrdinalIgnoreCase);
                foreach (KeyValuePair<string, Changes> kv in t.Result) updated[kv.Key] = kv.Value;
                repoChanges = updated;
                foreach (KeyValuePair<string, List<string>> kv in projectRepos)
                    if (kv.Value.Any(r => t.Result.ContainsKey(r))) PaintDot(kv.Key);
                CountDots();
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        // ---------- actions ----------

        void Run(string project, ActionItem a)
        {
            try
            {
                if (a.Builtin == null)
                {
                    if (a.Verb == "Build") { Build(project, new List<ActionItem> { a }); return; }
                    Process.Start(new ProcessStartInfo(a.Path) { WorkingDirectory = Path.GetDirectoryName(a.Path), UseShellExecute = true });
                    return;
                }
                switch (a.Builtin)
                {
                    case "build-all":
                        Build(project, a.Builds);
                        break;
                    case "build-android":
                    case "build-unity":
                    case "build-dotnet":
                        Build(project, new List<ActionItem> { a });
                        break;
                    case "commit":
                    {
                        CommitDialog d = new CommitDialog(Path.GetFileName(a.Repo), new List<string> { a.Repo });
                        if (d.ShowDialog(this) != DialogResult.OK) return;
                        Scripts.Open("Commit " + Path.GetFileName(a.Repo), Scripts.CommitBlock(a.Repo, d.MessageFor(a.Repo)));
                        break;
                    }
                    case "commit-all":
                    {
                        List<string> repos = Projects.LinkedRepos(a.Repo);
                        CommitDialog d = new CommitDialog(project + ", all repos", repos);
                        if (d.ShowDialog(this) != DialogResult.OK) return;
                        StringBuilder body = new StringBuilder();
                        foreach (string r in repos)
                        {
                            Changes c = Projects.RepoChanges(r);
                            bool dirty = c.Files > 0;
                            if (dirty || c.Ahead > 0) body.Append(Scripts.CommitBlock(r, dirty ? d.MessageFor(r) : null));
                        }
                        if (body.Length == 0) { UI.Say(this, "Every " + project + " repo is committed and pushed."); return; }
                        Scripts.Open("Commit " + project, body.ToString());
                        break;
                    }
                    case "run":
                    {
                        int port = Sites.Shown(project);
                        Scripts.Open(project, Scripts.RunSite(a.Repo, port) + " --open");
                        break;
                    }
                    case "run-app":
                    {
                        // Looked up now, because a build may have made the exe since the row was drawn
                        string app = Projects.AppToRun(a.Repo);
                        if (app == null) { UI.Say(this, a.Label + " has nothing to run yet. Build it first."); return; }
                        Process.Start(new ProcessStartInfo(app) { WorkingDirectory = a.Repo, UseShellExecute = true });
                        break;
                    }
                    case "install":
                    {
                        // Looked up now, because a build may have made the app since the row was drawn
                        string apk = Android.Find(a.Repo);
                        if (apk == null) { UI.Say(this, a.Label + " has no Android app yet. Build it first."); return; }
                        InstallApk(apk);
                        break;
                    }
                    case "run-worker":
                    {
                        int port = Sites.Shown(project);
                        Scripts.Open(project, Scripts.RunWorker(a.Repo, port));
                        OpenWhenReady(port);
                        break;
                    }
                    case "deploy":
                        Scripts.Open("Deploy " + project, "cd /d \"" + a.Repo + "\"\r\ncall npx wrangler@latest deploy");
                        break;
                    case "access":
                        SetAccess(project, a.Repo);
                        break;
                    case "link":
                        OpenLink(project, a.Repo);
                        break;
                    case "studio":
                        OpenAndroidStudio(a.Repo);
                        break;
                    case "code":
                    case "code-folder":
                        OpenCode(a.Repo, a.Builtin == "code-folder");
                        break;
                    case "flutter":
                        Scripts.Open(project, "cd /d \"" + a.Repo + "\"\r\ncall flutter run");
                        break;
                    case "npm-start":
                        Scripts.Open(project, "cd /d \"" + a.Repo + "\"\r\ncall npm install --no-fund --no-audit\r\ncall npm start");
                        break;
                    case "open":
                        OpenGame(a.Repo);
                        break;
                    case "discard":
                        Discard(Path.GetFileName(a.Repo), new List<string> { a.Repo });
                        break;
                    case "discard-all":
                        Discard(project + ", all repos", Projects.LinkedRepos(a.Repo));
                        break;
                    case "publish":
                        Scripts.Open("Publish " + project, Scripts.Publish(a.Repo));
                        break;
                    case "unveil":
                        if (!UI.Ask(this, "Unveil " + project + "? Everything on develop goes live on main, and the full site becomes public for everyone, search engines included.", "Unveil", true)) return;
                        Scripts.Open("Unveil " + project, Scripts.Unveil(a.Repo));
                        break;
                }
            }
            catch (Exception e)
            {
                UI.Say(this, Projects.Title(a, project) + " did not start: " + e.Message);
            }
        }

        // Builds run without a console window, one after another; only a failed one shows what it said, and the rest still run
        void Build(string project, List<ActionItem> builds)
        {
            string bat = Scripts.BuildFile(builds[0]), name = "Build " + Projects.OfSuite(builds[0].Label, project);
            string log = Scripts.TempFile("");
            ProcessStartInfo info = new ProcessStartInfo("cmd.exe", "/c \"\"" + bat + "\" <nul >\"" + log + "\" 2>&1\"") { WorkingDirectory = Path.GetDirectoryName(bat), UseShellExecute = false, CreateNoWindow = true };
            Process p = Process.Start(info);
            // The default scheduler by name: a build started by the one before it would otherwise wait on the panel's own thread
            Task.Factory.StartNew(() => { p.WaitForExit(); return p.ExitCode; }, System.Threading.CancellationToken.None, TaskCreationOptions.None, TaskScheduler.Default).ContinueWith(t =>
            {
                p.Dispose();
                if (IsDisposed) return;
                // Before the message, which waits for a click
                if (builds.Count > 1)
                {
                    try { Build(project, builds.Skip(1).ToList()); }
                    catch (Exception e) { UI.Say(this, "Build " + Projects.OfSuite(builds[1].Label, project) + " did not start: " + e.Message); }
                }
                if (t.Result == 0) return;
                string said = "";
                try
                {
                    using (StreamReader r = new StreamReader(new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))) said = r.ReadToEnd().Trim();
                }
                catch { }
                // The bat's own "Press any key" has no window to press it in
                said = Regex.Replace(said, "\\n[^\\n]*\\. \\. \\.\\s*$", "").Trim();
                if (said.Length > 900) said = "..." + said.Substring(said.Length - 900);
                UI.Say(this, name + " failed.\n\n" + said);
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        static string RelativeProject(string repo, string project)
        {
            // A single repo inside a suite folder still reports on its own
            string parent = Path.GetDirectoryName(repo);
            return string.Equals(Path.GetFileName(repo), project, StringComparison.OrdinalIgnoreCase) || parent == null ? project : Path.Combine(project, Path.GetFileName(repo));
        }

        // Unreal opens through Windows' own handler for .uproject files, which picks the right engine.
        // Unity opens in the editor version the project asks for, found where Unity Hub installs editors.
        void OpenGame(string game)
        {
            string uproject = Projects.Uproject(game);
            if (Projects.UnityVersion(game) == null && uproject != null)
            {
                Process.Start(new ProcessStartInfo(uproject) { UseShellExecute = true });
                return;
            }
            string version = Projects.UnityVersion(game);
            string editor = UnityEditors.For(game);
            if (editor != null)
            {
                Process.Start(new ProcessStartInfo(editor, "-projectPath \"" + game + "\"") { UseShellExecute = false });
                return;
            }
            string hub = UnityEditors.Hub();
            if (hub != null)
            {
                UI.Say(this, "Unity " + version + " is not installed. Unity Hub opens so you can add it.");
                Process.Start(new ProcessStartInfo(hub) { UseShellExecute = true });
            }
            else UI.Say(this, "Unity " + version + " is not installed, and Unity Hub was not found.");
        }

        // Opens a site after checking that it answers, so an offline worker does not look like a broken button
        void OpenLink(string project, string url)
        {
            Cursor = Cursors.WaitCursor;
            Task.Factory.StartNew(() => Answers(url)).ContinueWith(t =>
            {
                Cursor = Cursors.Default;
                if (!t.Result && !UI.Ask(this, project + " does not answer at " + url + ".\n\nIts worker is probably offline or not deployed yet: Deploy puts it online.\n\nOpen the address anyway?", "Open", false)) return;
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        // Puts an APK on the phone or headset that is plugged in; with several, a menu asks which one
        void InstallApk(string apk)
        {
            string adb = Android.Adb();
            if (adb == null) { UI.Say(this, "adb was not found. It comes with Android Studio's SDK."); return; }
            Cursor = Cursors.WaitCursor;
            Task.Factory.StartNew(() => Android.Devices(adb)).ContinueWith(t =>
            {
                Cursor = Cursors.Default;
                List<string[]> devices = t.Result;
                if (devices.Count == 0) { UI.Say(this, "No Android device answers. Plug it in, turn on USB debugging in its developer options, and allow this PC when it asks."); return; }
                if (devices.Count == 1) { InstallApk(adb, devices[0], apk); return; }
                ContextMenuStrip menu = UI.Menu();
                foreach (string[] d in devices) { string[] device = d; menu.Items.Add(d[1], null, (s, e) => InstallApk(adb, device, apk)); }
                menu.Show(Cursor.Position);
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        void InstallApk(string adb, string[] device, string apk)
        {
            string name = Path.GetFileNameWithoutExtension(apk);
            if (device[2] != "device") { UI.Say(this, device[1] + " has not allowed this PC yet. Unlock it, accept the USB debugging question and try again."); return; }
            Cursor = Cursors.WaitCursor;
            Task.Factory.StartNew(() => Android.Run(adb, "-s " + device[0] + " install -r \"" + apk + "\"", 300000)).ContinueWith(t =>
            {
                Cursor = Cursors.Default;
                string said = t.Result;
                if (Regex.IsMatch(said, "(?m)^Success")) { UI.Say(this, name + " is installed on " + device[1] + "."); return; }
                if (said.Contains("INSTALL_FAILED_UPDATE_INCOMPATIBLE")) said = "The copy on the device is signed with another key. Uninstall it there first, which also deletes its data.";
                if (said.Contains("INSTALL_FAILED_VERSION_DOWNGRADE")) said = "The device already has a newer version.";
                UI.Say(this, name + " was not installed on " + device[1] + ".\n\n" + (said.Length > 600 ? said.Substring(said.Length - 600) : said));
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        // Opens a local web app once its server listens; gives up after 3 minutes, when it failed or was closed
        static void OpenWhenReady(int port)
        {
            Task.Factory.StartNew(() =>
            {
                DateTime end = DateTime.Now.AddMinutes(3);
                while (DateTime.Now < end)
                {
                    try
                    {
                        using (TcpClient c = new TcpClient()) c.Connect(IPAddress.Loopback, port);
                        Process.Start(new ProcessStartInfo("http://localhost:" + port) { UseShellExecute = true });
                        return;
                    }
                    catch (SocketException) { Thread.Sleep(500); }
                }
            }, TaskCreationOptions.LongRunning);
        }

        // Any HTTP answer counts, a password or access-code page included; no answer at all means offline
        static bool Answers(string url)
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                HttpWebRequest request = (HttpWebRequest)WebRequest.Create(url);
                request.Method = "HEAD";
                request.Timeout = 6000;
                using (request.GetResponse()) return true;
            }
            catch (WebException e) { return e.Response != null; }
            catch { return false; }
        }

        void OpenCode(string path, bool site)
        {
            string editor = CodeEditors.Find(site);
            if (editor == null) { UI.Say(this, "No code editor was found. Install Rider, Visual Studio or VS Code, then try again."); return; }
            Process.Start(new ProcessStartInfo(editor, "\"" + CodeEditors.Target(editor, path) + "\"") { UseShellExecute = false });
        }

        // Android Studio from its usual install places, the JetBrains Toolbox included
        void OpenAndroidStudio(string folder)
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            List<string> candidates = new List<string>
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Android", "Android Studio", "bin", "studio64.exe"),
                Path.Combine(local, "Programs", "Android Studio", "bin", "studio64.exe"),
            };
            string toolbox = Path.Combine(local, "JetBrains", "Toolbox", "apps");
            try { if (Directory.Exists(toolbox)) candidates.AddRange(Directory.GetFiles(toolbox, "studio64.exe", SearchOption.AllDirectories)); } catch { }
            string studio = candidates.FirstOrDefault(File.Exists);
            if (studio == null) { UI.Say(this, "Android Studio was not found. Install it, then try again."); return; }
            Process.Start(new ProcessStartInfo(studio, "\"" + folder + "\"") { UseShellExecute = false });
        }

        // Throws away uncommitted work after showing exactly what goes
        void Discard(string title, List<string> repos)
        {
            List<KeyValuePair<string, string[]>> dirty = new List<KeyValuePair<string, string[]>>();
            foreach (string r in repos)
            {
                string status = Projects.Git(r, "status --porcelain");
                string[] lines = (status ?? "").Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd(new[] { '\r' })).ToArray();
                if (lines.Length > 0) dirty.Add(new KeyValuePair<string, string[]>(r, lines));
            }
            if (dirty.Count == 0) { UI.Say(this, "Nothing to discard in " + title + "."); return; }

            DiscardDialog d = new DiscardDialog(title, dirty);
            if (d.ShowDialog(this) != DialogResult.OK) return;
            List<string> failed = new List<string>();
            Cursor = Cursors.WaitCursor;
            try
            {
                foreach (KeyValuePair<string, string[]> kv in dirty)
                {
                    string name = Path.GetFileName(kv.Key);
                    bool tracked = kv.Value.Any(l => !l.StartsWith("??"));
                    if (tracked)
                    {
                        // A repo with no commits yet has nothing to go back to
                        if (Projects.Git(kv.Key, "rev-parse --verify --quiet HEAD") == null) failed.Add(name + " (no commits yet)");
                        else if (Projects.Git(kv.Key, "reset --hard HEAD", 120000) == null) failed.Add(name);
                    }
                    if (d.IncludeNew && kv.Value.Any(l => l.StartsWith("??")) && Projects.Git(kv.Key, "clean -fd", 120000) == null) failed.Add(name + " (new files)");
                }
            }
            finally { Cursor = Cursors.Default; }
            RefreshDots();
            UI.Say(this, failed.Count == 0 ? "Discarded the changes in " + title + "." : "Could not discard everything in: " + string.Join(", ", failed));
        }

        // Saves the UNLOCK_CODE secret through wrangler: a code, OPEN for everyone, CLOSED for no one
        void SetAccess(string project, string folder)
        {
            string worker = Projects.WorkerName(folder);
            AccessDialog d = new AccessDialog(project);
            if (d.ShowDialog(this) != DialogResult.OK) return;
            string value = d.Value;
            Cursor = Cursors.WaitCursor;
            Task.Factory.StartNew(() =>
            {
                ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", "/c npx wrangler@latest secret put UNLOCK_CODE --name " + worker);
                psi.WorkingDirectory = folder;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardInput = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process p = Process.Start(psi))
                {
                    p.StandardInput.Write(value);
                    p.StandardInput.Close();
                    Task<string> err = p.StandardError.ReadToEndAsync();
                    string output = p.StandardOutput.ReadToEnd();
                    if (!p.WaitForExit(180000)) { try { p.Kill(); } catch { } return "Wrangler took longer than 3 minutes and was stopped."; }
                    if (p.ExitCode == 0) return null;
                    string text = (output + "\n" + err.Result).Trim();
                    string[] lines = text.Split(new[] { '\n' });
                    return string.Join("\n", lines.Skip(Math.Max(0, lines.Length - 8)));
                }
            }).ContinueWith(t =>
            {
                Cursor = Cursors.Default;
                if (t.IsFaulted) { UI.Say(this, "The access setting was not saved: " + t.Exception.InnerException.Message); return; }
                if (t.Result != null) { UI.Say(this, "The access setting was not saved. If you are signed out, run npx wrangler login.\n\n" + t.Result); return; }
                UI.Say(this, value == "OPEN" ? project + " is open to everyone." : value == "CLOSED" ? project + " is closed to everyone." : project + " now asks for the new code.");
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        // ---------- settings ----------

        class Section
        {
            public string Old, Name;
        }

        void ShowSettings()
        {
            Dialog dlg = new Dialog(Program.Name);
            FlowLayoutPanel body = dlg.Body;
            Pages pages = new Pages();
            body.Controls.Add(pages);
            const int wide = 460;

            // General: theme, folder, Windows, and where the panel sits
            FlowLayoutPanel general = pages.Page(Glyph.Settings, "General");
            Card look = new Card(wide);
            Picker themeBox = UI.Pick(210);
            foreach (string[] t in Look.Themes) themeBox.Items.Add(t[0]);
            themeBox.SelectedItem = Look.Themes.Any(t => t[0] == state.Theme) ? state.Theme : Look.Themes[0][0];
            look.Row("Theme", themeBox);
            Tick startup = new Tick { Switch = true, Checked = Startup.IsOn() };
            look.Row("Start with Windows", startup);
            Tick notices = new Tick { Switch = true, Checked = state.Notices };
            look.Row("Notifications for changes to push", notices);

            string newRoot = Projects.Root;
            FlowLayoutPanel rootRow = UI.Strip(FlowDirection.LeftToRight);
            Label rootLabel = UI.Text(Projects.Root, Look.Body, Look.Muted);
            rootLabel.AutoSize = false;
            rootLabel.AutoEllipsis = true;
            // One line high, or a long path wraps and loses its middle
            rootLabel.Size = new Size(Look.S(210), Look.S(20));
            rootLabel.Margin = Look.P(0, 6, 0, 0);
            rootLabel.TextAlign = ContentAlignment.MiddleRight;
            UI.Tips.SetToolTip(rootLabel, Projects.Root);
            Button rootChange = UI.TextButton("Change", false);
            rootChange.Click += (s, e) =>
            {
                using (FolderBrowserDialog f = new FolderBrowserDialog { SelectedPath = newRoot, Description = "The folder that holds your project folders" })
                    if (f.ShowDialog(dlg) == DialogResult.OK) { newRoot = f.SelectedPath; rootLabel.Text = newRoot; UI.Tips.SetToolTip(rootLabel, newRoot); }
            };
            rootRow.Controls.AddRange(new Control[] { rootLabel, rootChange });
            look.Row("Projects folder", rootRow);
            general.Controls.Add(look);

            Card place = new Card(wide);
            Picker cornerBox = UI.Pick(210);
            cornerBox.Items.AddRange(CornerNames);
            cornerBox.SelectedIndex = Math.Max(0, Array.IndexOf(CornerKeys, state.Corner));
            place.Row("Position", cornerBox);
            // The gap from the corner; dragging the panel leaves it alone
            Stepper padX = new Stepper(0, 9999, state.PadX), padY = new Stepper(0, 9999, state.PadY);
            place.Row("Padding X", padX);
            place.Row("Padding Y", padY);
            Action padsMatter = () => padX.Enabled = padY.Enabled = CornerKeys[Math.Max(0, cornerBox.SelectedIndex)] != "Free";
            cornerBox.SelectedIndexChanged += (s, e) => padsMatter();
            padsMatter();
            general.Controls.Add(place);

            // Projects: the order of the sections, and the section of each folder
            FlowLayoutPanel projects = pages.Page("\uE8B7", "Projects");
            List<Section> secs = state.Categories.Select(c => new Section { Old = c, Name = c }).ToList();
            Card order = new Card(wide);
            FlowLayoutPanel secRow = UI.Strip(FlowDirection.LeftToRight);
            SoftList secList = new SoftList();
            FlowLayoutPanel secTools = UI.Strip(FlowDirection.TopDown);
            Button secUp = UI.IconButton(Glyph.Up, "Move the section up");
            Button secDown = UI.IconButton(Glyph.Down, "Move the section down");
            foreach (Button b in new[] { secUp, secDown }) { b.Margin = Look.P(8, 0, 0, 4); b.BackColor = b.FlatAppearance.BorderColor = Look.Paper2; }
            secTools.Controls.AddRange(new Control[] { secUp, secDown });
            secRow.Controls.AddRange(new Control[] { new Frame(secList, order.Inside - Look.S(42), secs.Count * secList.ItemHeight + Look.S(10), false), secTools });
            order.Wide(secRow, false);
            Label kindInfo = UI.Text("", Look.Body, Look.Muted);
            kindInfo.AutoSize = false;
            kindInfo.Size = new Size(order.Inside, Look.S(36));
            order.Wide(kindInfo, false);
            projects.Controls.Add(order);

            Card table = new Card(wide - 20);
            table.Margin = Padding.Empty;
            Dictionary<string, ComboBox> choices = new Dictionary<string, ComboBox>();
            foreach (string f in Projects.Folders())
            {
                Picker pick = UI.Pick(140);
                string now = CategoryOf(f);
                pick.Tag = now == null ? null : secs.FirstOrDefault(x => x.Old == now);
                string guess = Kinds.Detect(Path.Combine(Projects.Root, f));
                UI.Tips.SetToolTip(pick, guess == null ? "LaunchWick has no actions for this folder yet" : "Looks like: " + guess);
                ComboBox self = pick;
                pick.SelectionChangeCommitted += (s, e) => { self.Tag = self.SelectedIndex <= 0 ? null : secs[self.SelectedIndex - 1]; };
                choices[f] = pick;
                table.Row(f, pick);
            }
            Panel scroll = new Panel { AutoScroll = true, Margin = Padding.Empty, Size = new Size(Look.S(wide), Math.Min(table.Height, Look.S(250))) };
            Draw.Scrollbars(scroll);
            scroll.Controls.Add(table);
            projects.Controls.Add(scroll);

            // The LaunchWick app: pairing and unpairing count at once, without Save
            FlowLayoutPanel app = pages.Page("\uE8EA", "Phone app");
            Card phones = new Card(wide);
            TextBox relayBox = new TextBox { Text = state.RelayHost };
            Draw.Placeholder(relayBox, "Set up when you pair");
            Action<Phone> showPhone = p =>
            {
                Button remove = UI.TextButton("Unpair", false);
                phones.Row(p.Name + (Relay.Online(p) ? ", connected" : ""), remove);
                remove.AccessibleName = "Unpair " + p.Name;
                Control name = phones.Controls[phones.Controls.Count - 2];
                remove.Click += (s, e) =>
                {
                    if (!UI.Ask(dlg, "Unpair " + p.Name + "? It loses access to this PC at once.", "Unpair", true)) return;
                    Relay.Remove(p);
                    state.Phones.Remove(p);
                    SaveState();
                    name.Visible = false;
                    phones.Show(remove, false);
                };
            };
            Button pair = UI.TextButton("Pair a phone", true);
            pair.Click += (s, e) =>
            {
                string host = Relay.HostOf(relayBox.Text);
                if (host.Length == 0)
                {
                    using (RelayDialog r = new RelayDialog())
                    {
                        if (r.ShowDialog(dlg) != DialogResult.OK) return;
                        relayBox.Text = state.RelayHost = host = r.Host;
                        SaveState();
                    }
                }
                using (PairDialog d = new PairDialog(host))
                {
                    if (d.ShowDialog(dlg) != DialogResult.OK) return;
                    state.RelayHost = host;
                    state.Phones.Add(d.Paired);
                    SaveState();
                    Relay.Add(d.Paired);
                    showPhone(d.Paired);
                }
            };
            phones.Row("New phone", pair);
            foreach (Phone p in state.Phones) showPhone(p);
            app.Controls.Add(phones);

            // Pairing sets the relay up; the address is there for whoever runs their own
            Card meet = new Card(wide);
            Button own = UI.TextButton("Change", false);
            Frame relayFrame = new Frame(relayBox, Look.S(290), Look.InputHeight, true);
            meet.Row("Relay", own);
            meet.Row("Relay address", relayFrame);
            meet.Show(relayFrame, false);
            own.AccessibleName = "Change the relay address";
            own.Click += (s, e) => { meet.Show(own, false); meet.Show(relayFrame, true); relayBox.Focus(); };
            app.Controls.Add(meet);

            // The phone remote answers only through Cloudflare Access; both values come from its Zero Trust dashboard
            FlowLayoutPanel phone = pages.Page("\uE774", "Phone remote");
            Card link = new Card(wide);
            Tick remote = new Tick { Switch = true, Checked = state.Remote };
            link.Row("Serve on localhost:" + Remote.Port, remote);
            Label remoteStatus = UI.Text(Remote.Status, Look.Small, Remote.Status.StartsWith("Listening") ? Look.Accent : Look.Muted);
            remoteStatus.MaximumSize = new Size(link.Inside, 0);
            link.Wide(remoteStatus, false);
            TextBox teamBox = new TextBox { Text = state.RemoteTeam }, audBox = new TextBox { Text = state.RemoteAud }, urlBox = new TextBox { Text = state.RemoteUrl };
            Draw.Placeholder(teamBox, "name.cloudflareaccess.com");
            Draw.Placeholder(audBox, "Application Audience tag");
            Draw.Placeholder(urlBox, "launchwick.yoursite.com");
            link.Row("Team domain", new Frame(teamBox, Look.S(290), Look.InputHeight, true));
            link.Row("AUD tag", new Frame(audBox, Look.S(290), Look.InputHeight, true));
            link.Row("Phone address", new Frame(urlBox, Look.S(290), Look.InputHeight, true));
            // A code to open the address with the phone's camera
            PictureBox code = new PictureBox { SizeMode = PictureBoxSizeMode.CenterImage, Size = new Size(Look.S(132), Look.S(132)), BackColor = Color.White };
            link.Row("Scan to open", code);
            Control codeLabel = link.Controls[link.Controls.Count - 2];
            Action showCode = () =>
            {
                string url = PhoneUrl(urlBox.Text);
                Image old = code.Image;
                code.Image = url.Length == 0 ? null : Qr.Picture(url, Look.S(132), Color.Black, Color.White);
                codeLabel.Visible = code.Image != null;
                link.Show(code, code.Image != null);
                UI.Tips.SetToolTip(code, url);
                if (old != null) old.Dispose();
            };
            urlBox.TextChanged += (s, e) => showCode();
            phone.Controls.Add(link);

            Action<int> refresh = select =>
            {
                secList.Items.Clear();
                foreach (Section x in secs) secList.Items.Add(x.Name);
                if (select >= 0 && select < secs.Count) secList.SelectedIndex = select;
                foreach (ComboBox pick in choices.Values)
                {
                    Section held = pick.Tag as Section;
                    if (held != null && !secs.Contains(held)) held = secs[0];
                    pick.Items.Clear();
                    pick.Items.Add("Not shown");
                    foreach (Section x in secs) pick.Items.Add(x.Name);
                    pick.Tag = held;
                    pick.SelectedIndex = held == null ? 0 : secs.IndexOf(held) + 1;
                }
            };
            secList.SelectedIndexChanged += (s, e) => { if (secList.SelectedIndex >= 0) kindInfo.Text = Kinds.Describe(secs[secList.SelectedIndex].Name); };
            secUp.Click += (s, e) =>
            {
                int i = secList.SelectedIndex;
                if (i > 0) { Section x = secs[i]; secs.RemoveAt(i); secs.Insert(i - 1, x); refresh(i - 1); }
            };
            secDown.Click += (s, e) =>
            {
                int i = secList.SelectedIndex;
                if (i >= 0 && i < secs.Count - 1) { Section x = secs[i]; secs.RemoveAt(i); secs.Insert(i + 1, x); refresh(i + 1); }
            };
            refresh(0);
            pages.Ready();
            // Only now, so the window keeps room for the code when an address is typed later
            showCode();

            Button save = UI.TextButton("Save", true);
            save.DialogResult = DialogResult.OK;
            Button cancel = UI.TextButton("Cancel", false);
            cancel.DialogResult = DialogResult.Cancel;
            // Footer: who made it on the left, the buttons on the right
            TableLayoutPanel footer = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill, Margin = Look.P(0, 16, 0, 0) };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            FlowLayoutPanel brand = UI.Strip(FlowDirection.LeftToRight);
            Emblem logo = new Emblem(false, 26);
            logo.Margin = Look.P(0, 0, 8, 0);
            FlowLayoutPanel credit = UI.Strip(FlowDirection.TopDown);
            Label made = UI.Text("LaunchWick " + Brand.Version + " by " + Brand.Author, Look.Body, Look.Ink);
            LinkLabel site = new LinkLabel { Text = "antreaskouloumis.com", AutoSize = true, LinkColor = Look.Accent, ActiveLinkColor = Look.Accent, LinkBehavior = LinkBehavior.HoverUnderline, Margin = Padding.Empty };
            site.LinkClicked += (s, e) => Process.Start(Brand.Site);
            credit.Controls.AddRange(new Control[] { made, site });
            brand.Controls.AddRange(new Control[] { logo, credit });
            FlowLayoutPanel actions = UI.Strip(FlowDirection.LeftToRight);
            actions.Anchor = AnchorStyles.Right | AnchorStyles.Bottom;
            actions.Controls.AddRange(new Control[] { save, cancel });
            footer.Controls.Add(brand, 0, 0);
            footer.Controls.Add(actions, 1, 0);
            body.Controls.Add(footer);
            dlg.CancelButton = cancel;

            if (dlg.ShowDialog(this) != DialogResult.OK) return;

            // Sections: new order and names, each keeping its projects
            List<string> list = new List<string>();
            foreach (Section x in secs)
            {
                list.Add("#" + x.Name);
                if (x.Old == null) continue;
                bool inside = false;
                foreach (string p in state.Projects)
                {
                    if (p.StartsWith("#")) inside = p == "#" + x.Old;
                    else if (inside) list.Add(p);
                }
            }
            state.Categories = secs.Select(x => x.Name).ToList();
            state.Projects = Tidy(list);

            // Projects: each folder's dropdown decides its section
            foreach (KeyValuePair<string, ComboBox> kv in choices)
            {
                Section want = kv.Value.Tag as Section;
                string now = CategoryOf(kv.Key);
                if (want == null) { if (now != null) state.Projects.Remove(kv.Key); }
                else if (now == null) InsertInto(state.Projects, kv.Key, want.Name);
                else if (now != want.Name) { state.Projects.Remove(kv.Key); InsertInto(state.Projects, kv.Key, want.Name); }
            }

            state.PadX = padX.Value;
            state.PadY = padY.Value;
            MoveTo(CornerKeys[Math.Max(0, cornerBox.SelectedIndex)]);
            bool rootChanged = !string.Equals(newRoot, Projects.Root, StringComparison.OrdinalIgnoreCase);
            if (rootChanged) state.Root = newRoot;
            if (startup.Checked != Startup.IsOn()) Startup.Set(startup.Checked);
            state.Notices = notices.Checked;
            state.RelayHost = Relay.HostOf(relayBox.Text);
            state.Remote = remote.Checked;
            state.RemoteTeam = Remote.TeamHost(teamBox.Text);
            state.RemoteAud = audBox.Text.Trim();
            state.RemoteUrl = PhoneUrl(urlBox.Text);
            Remote.Apply(state.Remote, state.RemoteTeam, state.RemoteAud, () => state.Projects, () => repoChanges);

            string theme = (string)themeBox.SelectedItem;
            if (theme != state.Theme || rootChanged)
            {
                // A new theme takes a restart, which is quick
                state.Theme = theme;
                state.Projects = Tidy(state.Projects);
                SaveState();
                Application.Restart();
                return;
            }
            Changed();
        }

        // "launchwick.example.com" becomes "https://launchwick.example.com"
        static string PhoneUrl(string text)
        {
            string t = (text ?? "").Trim();
            if (t.Length == 0) return "";
            t = Regex.Replace(t, "^https?://", "", RegexOptions.IgnoreCase).TrimEnd(new[] { '/' });
            // "www." in front of a subdomain names an address that does not exist
            if (t.StartsWith("www.", StringComparison.OrdinalIgnoreCase) && t.Split('/')[0].Count(ch => ch == '.') >= 3) t = t.Substring(4);
            return "https://" + t;
        }

        // The prototype started from a shortcut in the Startup folder; the exe uses the Run key
        static void MoveOldStartup()
        {
            string folder = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
            bool had = false;
            foreach (string n in new[] { "LaunchWick.lnk", "Cockpit.lnk", "Control Panel.lnk" })
            {
                string p = Path.Combine(folder, n);
                if (File.Exists(p)) { try { File.Delete(p); had = true; } catch { } }
            }
            if (had) Startup.Set(true);
        }
    }

    // ---------- phone remote ----------

    // Serves a phone page and the panel's actions on localhost only. A Cloudflare Tunnel on this PC
    // brings it to your phone, and Cloudflare Access signs you in first. Every request must carry
    // Access's signed token for your team and app, so the page refuses anything that skipped the sign-in.
    static class Remote
    {
        public const int Port = 47231;
        static List<TcpListener> listeners = new List<TcpListener>();
        // What the remote is doing, shown in Settings: listening, off, or why it could not start
        public static string Status = "Off";
        static string team, aud;
        static Func<List<string>> layout;
        // The panel keeps every repo's changes up to date for its dots; the phone reads the same numbers
        static Func<Dictionary<string, Changes>> panelChanges;

        static Changes ChangesFor(string repo)
        {
            Changes c;
            try { Dictionary<string, Changes> d = panelChanges(); if (d != null && d.TryGetValue(repo, out c) && c != null) return c; } catch { }
            return Projects.RepoChanges(repo);
        }
        static readonly Dictionary<string, Job> jobs = new Dictionary<string, Job>();
        static Dictionary<string, RSAParameters> keys = new Dictionary<string, RSAParameters>();
        static DateTime keysAt = DateTime.MinValue;
        static readonly object gate = new object();

        class Job { public readonly StringBuilder Log = new StringBuilder(); public bool Done, Ok; }

        // Small enough that a slow upload sends each part well within the link's 20 seconds
        const int ApkPart = 524288;

        // The actions a phone can run; opening editors and running dev servers need the PC
        static readonly string[] builtins = { "commit", "commit-all", "discard", "discard-all", "build-all", "build-android", "build-unity", "build-dotnet", "publish", "unveil", "deploy", "link", "run", "run-worker", "install" };
        static readonly string[] batVerbs = { "Publish", "Deploy", "Commit", "Build", "Unveil" };


        public static void Apply(bool on, string teamName, string audTag, Func<List<string>> projects, Func<Dictionary<string, Changes>> known)
        {
            Stop();
            layout = projects;
            panelChanges = known;
            team = TeamHost(teamName);
            aud = (audTag ?? "").Trim();
            if (!on) { Status = "Off"; return; }
            // A LaunchWick that is closing or updating can hold the port for a moment, so it keeps trying for 20 seconds
            Status = "Starting";
            int generation = ++starts;
            Thread t = new Thread(() => Listen(generation)) { IsBackground = true, Name = "LaunchWick remote start" };
            t.Start();
        }

        static int starts;

        static void Listen(int generation)
        {
            List<string> errors = new List<string>();
            DateTime until = DateTime.UtcNow.AddSeconds(20);
            while (true)
            {
                errors.Clear();
                List<TcpListener> started = new List<TcpListener>();
                bool busy = false;
                // Windows can send localhost to either address, so the remote listens on both
                foreach (IPAddress address in new[] { IPAddress.Loopback, IPAddress.IPv6Loopback })
                {
                    try
                    {
                        TcpListener l = new TcpListener(address, Port);
                        l.Start();
                        started.Add(l);
                    }
                    catch (SocketException e) { errors.Add(address + ": " + e.Message); if (e.SocketErrorCode == SocketError.AddressAlreadyInUse) busy = true; }
                    catch (Exception e) { errors.Add(address + ": " + e.Message); }
                }
                lock (gate)
                {
                    if (generation != starts) { foreach (TcpListener l in started) l.Stop(); return; }
                    if (started.Count > 0 && !busy || DateTime.UtcNow > until)
                    {
                        listeners.AddRange(started);
                        foreach (TcpListener l in started) new Thread(Accept) { IsBackground = true, Name = "LaunchWick remote" }.Start(l);
                        Status = started.Count > 0 ? "Listening on localhost:" + Port : "Could not start: " + (busy ? "port " + Port + " is in use by another program" : string.Join("; ", errors));
                        if (team.Length == 0 || aud.Length == 0) Status += ". Fill in both values below, or every request is refused.";
                        Log(Status + (errors.Count > 0 ? " (" + string.Join("; ", errors) + ")" : ""));
                        return;
                    }
                }
                foreach (TcpListener l in started) l.Stop();
                Thread.Sleep(500);
            }
        }

        public static void Stop()
        {
            starts++;
            foreach (TcpListener l in listeners) try { l.Stop(); } catch { }
            listeners.Clear();
        }

        // A short log next to the settings, for when the phone cannot reach the panel
        static void Log(string line)
        {
            try
            {
                string file = Path.Combine(State.Dir, "remote.log");
                if (File.Exists(file) && new FileInfo(file).Length > 65536) File.Delete(file);
                File.AppendAllText(file, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + line + Environment.NewLine);
            }
            catch { }
        }

        // "antreas", "antreas.cloudflareaccess.com" or the full address all name the same team
        public static string TeamHost(string name)
        {
            string t = (name ?? "").Trim().ToLowerInvariant();
            t = Regex.Replace(t, "^https?://", "").TrimEnd(new[] { '/' });
            if (t.Length == 0) return "";
            return t.Contains(".") ? t : t + ".cloudflareaccess.com";
        }

        static void Accept(object o)
        {
            TcpListener l = (TcpListener)o;
            while (true)
            {
                TcpClient c;
                try { c = l.AcceptTcpClient(); } catch { return; }
                ThreadPool.QueueUserWorkItem(x => Serve((TcpClient)x), c);
            }
        }

        static void Serve(TcpClient client)
        {
            using (client)
            {
                try
                {
                    client.ReceiveTimeout = 15000;
                    NetworkStream stream = client.GetStream();
                    string method, path; Dictionary<string, string> headers; string body;
                    if (!Read(stream, out method, out path, out headers, out body)) return;
                    string jwt;
                    headers.TryGetValue("cf-access-jwt-assertion", out jwt);
                    if (!Verify(jwt))
                    {
                        Log("Refused " + method + " " + path.Split('?')[0] + (string.IsNullOrEmpty(jwt) ? ": no Access token" : ": the Access token did not match the team domain and AUD tag"));
                        Send(stream, 403, "text/plain; charset=utf-8", "LaunchWick only answers through your Cloudflare Access sign-in. Check the team name and audience tag in LaunchWick's settings.");
                        return;
                    }
                    Handle(stream, method, path, body);
                }
                catch (Exception e) { Log("Request failed: " + e.Message); }
            }
        }

        static bool Read(NetworkStream s, out string method, out string path, out Dictionary<string, string> headers, out string body)
        {
            method = path = body = null;
            headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            List<byte> head = new List<byte>();
            while (head.Count < 65536)
            {
                int b = s.ReadByte();
                if (b < 0) return false;
                head.Add((byte)b);
                int n = head.Count;
                if (n >= 4 && head[n - 4] == 13 && head[n - 3] == 10 && head[n - 2] == 13 && head[n - 1] == 10) break;
            }
            string[] lines = Encoding.ASCII.GetString(head.ToArray()).Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length == 0) return false;
            string[] first = lines[0].Split(' ');
            if (first.Length < 2) return false;
            method = first[0];
            path = first[1];
            foreach (string l in lines.Skip(1))
            {
                int i = l.IndexOf(':');
                if (i > 0) headers[l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim();
            }
            string len;
            int length = headers.TryGetValue("content-length", out len) ? Math.Min(262144, int.Parse(len)) : 0;
            byte[] buf = new byte[length];
            int got = 0;
            while (got < length) { int r = s.Read(buf, got, length - got); if (r <= 0) break; got += r; }
            body = Encoding.UTF8.GetString(buf, 0, got);
            return true;
        }

        static void Send(Stream s, int code, string type, string text) { Send(s, code, type, Encoding.UTF8.GetBytes(text)); }

        static void Send(Stream s, int code, string type, byte[] data)
        {
            Answer kept = s as Answer;
            if (kept != null) { kept.Code = code; kept.Type = type; kept.Write(data, 0, data.Length); return; }
            string status = code == 200 ? "OK" : code == 403 ? "Forbidden" : code == 404 ? "Not Found" : "Bad Request";
            string head = "HTTP/1.1 " + code + " " + status + "\r\nContent-Type: " + type + "\r\nContent-Length: " + data.Length +
                "\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nConnection: close\r\n\r\n";
            byte[] h = Encoding.ASCII.GetBytes(head);
            s.Write(h, 0, h.Length);
            s.Write(data, 0, data.Length);
        }

        static void Json(Stream s, object o) { Send(s, 200, "application/json; charset=utf-8", new JavaScriptSerializer().Serialize(o)); }

        static Dictionary<string, string> Query(string path)
        {
            Dictionary<string, string> q = new Dictionary<string, string>();
            int i = path.IndexOf('?');
            if (i < 0) return q;
            foreach (string part in path.Substring(i + 1).Split('&'))
            {
                string[] kv = part.Split(new[] { '=' }, 2);
                q[Uri.UnescapeDataString(kv[0].Replace('+', ' '))] = kv.Length > 1 ? Uri.UnescapeDataString(kv[1].Replace('+', ' ')) : "";
            }
            return q;
        }

        public static void Handle(Stream s, string method, string path, string body)
        {
            string bare = path.Split('?')[0];
            Dictionary<string, string> q = Query(path);
            if (method == "GET" && (bare == "/" || bare == "/index.html")) { Send(s, 200, "text/html; charset=utf-8", Page.Themed); return; }
            if (method == "GET" && bare == "/icon.png") { Send(s, 200, "image/png", Page.Icon()); return; }
            if (method == "GET" && bare == "/mark.png") { Send(s, 200, "image/png", Page.Mark()); return; }
            if (method == "GET" && bare == "/manifest.json") { Send(s, 200, "application/manifest+json", Page.Manifest); return; }
            if (method == "GET" && bare == "/api/state") { Json(s, StateJson()); return; }
            if (method == "GET" && bare == "/api/commit")
            {
                ActionItem a = Find(Get(q, "p"), Get(q, "a"));
                if (a == null) { Send(s, 404, "text/plain", "That action is gone. Refresh."); return; }
                Json(s, CommitJson(a));
                return;
            }
            if (method == "GET" && bare == "/api/discard")
            {
                ActionItem a = Find(Get(q, "p"), Get(q, "a"));
                if (a == null) { Send(s, 404, "text/plain", "That action is gone. Refresh."); return; }
                Json(s, DiscardJson(a));
                return;
            }
            if (method == "GET" && bare == "/api/job")
            {
                Job j;
                lock (gate) jobs.TryGetValue(Get(q, "id"), out j);
                if (j == null) { Send(s, 404, "text/plain", "No such job."); return; }
                lock (j) Json(s, new Dictionary<string, object> { { "done", j.Done }, { "ok", j.Ok }, { "log", j.Log.ToString() } });
                return;
            }
            // An app for the phone itself: first its size and hash, then its bytes in parts from "at"
            if (method == "GET" && bare == "/api/apk")
            {
                ActionItem a = Find(Get(q, "p"), Get(q, "a"));
                if (a == null || a.Builtin != "install") { Send(s, 404, "text/plain", "That app is gone. Refresh."); return; }
                string found = Android.Find(a.Repo);
                if (found == null) { Send(s, 404, "text/plain", a.Label + " has no Android app yet. Build it first."); return; }
                long at;
                bool part = long.TryParse(Get(q, "at"), out at);
                // A build may replace the file meanwhile; the phone sees that by the hash
                using (FileStream apk = new FileStream(found, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (!part)
                    {
                        using (SHA256 sha = SHA256.Create())
                            Json(s, new Dictionary<string, object> { { "size", apk.Length }, { "sha256", BitConverter.ToString(sha.ComputeHash(apk)).Replace("-", "").ToLowerInvariant() } });
                        return;
                    }
                    if (at < 0 || at >= apk.Length) { Send(s, 400, "text/plain", "The app changed on the PC. Try again."); return; }
                    byte[] data = new byte[(int)Math.Min(ApkPart, apk.Length - at)];
                    apk.Position = at;
                    int got = 0;
                    while (got < data.Length) { int n = apk.Read(data, got, data.Length - got); if (n <= 0) break; got += n; }
                    if (got < data.Length) { Send(s, 400, "text/plain", "The app changed on the PC. Try again."); return; }
                    Send(s, 200, "application/octet-stream", data);
                }
                return;
            }
            if (method == "POST" && bare == "/api/site")
            {
                Dictionary<string, object> d = new JavaScriptSerializer().DeserializeObject(body) as Dictionary<string, object>;
                string project = d == null || !d.ContainsKey("p") ? null : Convert.ToString(d["p"]);
                ActionItem a = d == null ? null : Find(project, Convert.ToString(d.ContainsKey("a") ? d["a"] : null));
                if (a == null || a.Builtin != "run" && a.Builtin != "run-worker") { Send(s, 404, "text/plain", "That action is gone. Refresh."); return; }
                Json(s, Sites.Open(project, a));
                return;
            }
            if (method == "POST" && bare == "/api/run")
            {
                Dictionary<string, object> d = new JavaScriptSerializer().DeserializeObject(body) as Dictionary<string, object>;
                if (d == null) { Send(s, 400, "text/plain", "Bad request."); return; }
                string project = Convert.ToString(d.ContainsKey("p") ? d["p"] : null);
                ActionItem a = Find(project, Convert.ToString(d.ContainsKey("a") ? d["a"] : null));
                if (a == null) { Send(s, 404, "text/plain", "That action is gone. Refresh."); return; }
                Dictionary<string, object> messages = d.ContainsKey("messages") ? d["messages"] as Dictionary<string, object> : null;
                bool pushOnly = d.ContainsKey("pushOnly") && d["pushOnly"] is bool && (bool)d["pushOnly"];
                bool includeNew = d.ContainsKey("includeNew") && d["includeNew"] is bool && (bool)d["includeNew"];
                string script = a.Builtin == "discard" || a.Builtin == "discard-all" ? DiscardScript(a, includeNew) : Script(project, a, messages, pushOnly);
                if (script == null) { Send(s, 400, "text/plain", "This action only runs on the PC."); return; }
                Json(s, new Dictionary<string, object> { { "job", Start(Projects.Title(a, project), script) } });
                return;
            }
            Send(s, 404, "text/plain", "Not found.");
        }

        static string Get(Dictionary<string, string> q, string k) { string v; return q.TryGetValue(k, out v) ? v : null; }

        // The panel's projects, by section, with the dots and the actions a phone can run
        static object StateJson()
        {
            List<string> list;
            try { list = new List<string>(layout()); } catch { list = new List<string>(); }
            // Each project's row is built at the same time as the others, from the panel's numbers
            List<KeyValuePair<string, string>> rows = new List<KeyValuePair<string, string>>();
            string kind = null;
            foreach (string p in list)
            {
                if (p.StartsWith("#")) { kind = p.Substring(1); continue; }
                if (Directory.Exists(Path.Combine(Projects.Root, p))) rows.Add(new KeyValuePair<string, string>(p, kind));
            }
            object[] built = new object[rows.Count];
            Parallel.For(0, rows.Count, new ParallelOptions { MaxDegreeOfParallelism = 6 }, i =>
            {
                string p = rows[i].Key;
                List<ActionItem> actions = Projects.Actions(p, rows[i].Value);
                List<object> acts = new List<object>();
                for (int j = 0; j < actions.Count; j++)
                    if (Allowed(actions[j])) acts.Add(new Dictionary<string, object> { { "id", j.ToString() }, { "verb", actions[j].Verb }, { "label", actions[j].Label }, { "title", Projects.Title(actions[j], p) }, { "kind", actions[j].Builtin ?? "bat" }, { "rank", Projects.VerbRank(actions[j].Verb) }, { "changes", ChangesOf(actions[j]) }, { "url", actions[j].Builtin == "link" ? actions[j].Repo : null } });
                bool dirty = Projects.LinkedRepos(Path.Combine(Projects.Root, p)).Any(r => { Changes c = ChangesFor(r); return c.Files > 0 || c.Ahead > 0; });
                built[i] = new Dictionary<string, object> { { "name", p }, { "dirty", dirty }, { "actions", acts } };
            });
            List<object> groups = new List<object>();
            Dictionary<string, object> group = null;
            for (int i = 0; i < rows.Count; i++)
            {
                if (group == null || (string)group["kind"] != rows[i].Value) { group = new Dictionary<string, object> { { "kind", rows[i].Value }, { "projects", new List<object>() } }; groups.Add(group); }
                ((List<object>)group["projects"]).Add(built[i]);
            }
            return new Dictionary<string, object> { { "groups", groups }, { "version", Brand.Version } };
        }

        // For a commit, what its repos hold: files changed and commits not pushed
        static object ChangesOf(ActionItem a)
        {
            if (a.Builtin != "commit" && a.Builtin != "commit-all" && a.Builtin != "discard" && a.Builtin != "discard-all") return null;
            List<string> repos = a.Builtin.EndsWith("-all") ? Projects.LinkedRepos(a.Repo) : new List<string> { a.Repo };
            int files = 0, ahead = 0;
            foreach (string r in repos) { Changes c = ChangesFor(r); files += c.Files; ahead += c.Ahead; }
            return new Dictionary<string, object> { { "files", files }, { "ahead", ahead } };
        }

        static bool Allowed(ActionItem a)
        {
            if (a.Builtin != null) return builtins.Contains(a.Builtin);
            return batVerbs.Contains(a.Verb);
        }

        static ActionItem Find(string project, string id)
        {
            int i;
            if (project == null || !int.TryParse(id, out i)) return null;
            List<string> list;
            try { list = new List<string>(layout()); } catch { return null; }
            if (!list.Contains(project)) return null;
            string kind = null;
            foreach (string p in list) { if (p.StartsWith("#")) kind = p.Substring(1); else if (p == project) break; }
            List<ActionItem> actions = Projects.Actions(project, kind);
            return i >= 0 && i < actions.Count && Allowed(actions[i]) ? actions[i] : null;
        }

        static object CommitJson(ActionItem a)
        {
            List<string> repos = a.Builtin == "commit-all" ? Projects.LinkedRepos(a.Repo) : new List<string> { a.Repo };
            List<object> list = new List<object>();
            foreach (string r in repos)
            {
                Changes c = Projects.RepoChanges(r);
                string status = Projects.Git(r, "status --porcelain") ?? "";
                string[] files = status.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd(new[] { '\r' })).ToArray();
                if (files.Length == 0 && c.Ahead == 0) continue;
                list.Add(new Dictionary<string, object>
                {
                    { "repo", Path.GetFileName(r) }, { "ahead", c.Ahead },
                    { "files", files.Select(l => (l.StartsWith("??") ? "new  " : l.Contains("D") && l.IndexOf('D') < 2 ? "deleted  " : "changed  ") + l.Substring(Math.Min(3, l.Length))).ToList() },
                    { "message", files.Length > 0 ? CommitSuggestion.For(new[] { r }) : null },
                });
            }
            return new Dictionary<string, object> { { "repos", list } };
        }

        // The same list the panel's Discard dialog shows: per repo, the changed and the new files
        static object DiscardJson(ActionItem a)
        {
            List<object> list = new List<object>();
            foreach (string r in a.Builtin == "discard-all" ? Projects.LinkedRepos(a.Repo) : new List<string> { a.Repo })
            {
                string[] lines = DirtyLines(r);
                if (lines.Length == 0) continue;
                list.Add(new Dictionary<string, object>
                {
                    { "repo", Path.GetFileName(r) },
                    { "changed", lines.Where(l => !l.StartsWith("??")).Select(l => l.Substring(Math.Min(3, l.Length))).ToList() },
                    { "added", lines.Where(l => l.StartsWith("??")).Select(l => l.Substring(Math.Min(3, l.Length))).ToList() },
                });
            }
            return new Dictionary<string, object> { { "repos", list } };
        }

        static string[] DirtyLines(string repo)
        {
            return (Projects.Git(repo, "status --porcelain") ?? "").Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd(new[] { '\r' })).ToArray();
        }

        // Back to the last commit, as the panel does it; new files go only when the box was ticked
        static string DiscardScript(ActionItem a, bool includeNew)
        {
            StringBuilder b = new StringBuilder();
            foreach (string r in a.Builtin == "discard-all" ? Projects.LinkedRepos(a.Repo) : new List<string> { a.Repo })
            {
                string[] lines = DirtyLines(r);
                if (lines.Length == 0) continue;
                string name = Path.GetFileName(r), git = "git -C \"" + r + "\" ";
                b.AppendLine("echo == " + name);
                if (lines.Any(l => !l.StartsWith("??")))
                    b.AppendLine(git + "rev-parse --verify --quiet HEAD >nul && (" + git + "reset --hard HEAD) || echo " + name + " has no commits yet, nothing to go back to");
                if (includeNew && lines.Any(l => l.StartsWith("??"))) b.AppendLine(git + "clean -fd");
            }
            return b.Length == 0 ? "echo Nothing to discard." : b.ToString();
        }

        static string Script(string project, ActionItem a, Dictionary<string, object> messages, bool pushOnly)
        {
            Func<string, string> message = r =>
            {
                object m;
                return pushOnly || messages == null || !messages.TryGetValue(Path.GetFileName(r), out m) ? null : Convert.ToString(m).Trim();
            };
            if (a.Builtin == null) return "cd /d \"" + Path.GetDirectoryName(a.Path) + "\"\r\ncall \"" + a.Path + "\"";
            switch (a.Builtin)
            {
                case "commit":
                    return Scripts.CommitBlock(a.Repo, Projects.RepoChanges(a.Repo).Files > 0 ? message(a.Repo) : null);
                case "commit-all":
                {
                    StringBuilder b = new StringBuilder();
                    foreach (string r in Projects.LinkedRepos(a.Repo))
                    {
                        Changes c = Projects.RepoChanges(r);
                        if (c.Files > 0 || c.Ahead > 0) b.Append(Scripts.CommitBlock(r, c.Files > 0 ? message(r) : null));
                    }
                    return b.Length == 0 ? "echo Every repo is committed and pushed." : b.ToString();
                }
                case "build-all":
                {
                    // Each build gets its own cmd, so its variables and exit do not reach the next one
                    StringBuilder b = new StringBuilder("set \"FAILED=\"\r\n");
                    foreach (ActionItem build in a.Builds)
                    {
                        string file = Scripts.BuildFile(build).Replace("%", "%%"), name = ("Build " + build.Label).Replace("%", "%%");
                        b.Append("cd /d \"" + Path.GetDirectoryName(file) + "\"\r\necho.\r\necho \"" + name + "\"\r\n");
                        b.Append("cmd /c \"\"" + file + "\"\"\r\nif errorlevel 1 set \"FAILED=%FAILED% [" + name + "]\"\r\n");
                    }
                    b.Append("echo.\r\nif defined FAILED echo Failed:%FAILED%\r\nif defined FAILED exit /b 1\r\necho All " + a.Builds.Count + " builds are done.");
                    return b.ToString();
                }
                case "build-android":
                case "build-unity":
                case "build-dotnet": return "call \"" + Scripts.BuildFile(a).Replace("%", "%%") + "\"";
                case "publish": return Scripts.Publish(a.Repo);
                case "unveil": return Scripts.Unveil(a.Repo);
                case "deploy": return "cd /d \"" + a.Repo + "\"\r\ncall npx wrangler@latest deploy";
            }
            return null;
        }

        // Runs a script with no window and keeps its output for the phone; input is closed, so a pause just ends
        static string Start(string title, string body)
        {
            string id = Guid.NewGuid().ToString("N");
            Job job = new Job();
            lock (gate)
            {
                foreach (string old in jobs.Where(kv => kv.Value.Done).Select(kv => kv.Key).ToList()) if (jobs.Count > 20) jobs.Remove(old);
                jobs[id] = job;
            }
            string dir = Path.Combine(Path.GetTempPath(), "LaunchWick");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, "remote-" + id + ".cmd");
            File.WriteAllText(file, "@echo off\r\n" + body + "\r\n", new UTF8Encoding(false));
            lock (job) job.Log.AppendLine(title);
            ProcessStartInfo info = new ProcessStartInfo("cmd.exe", "/c \"" + file + "\"")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            };
            info.EnvironmentVariables["GIT_TERMINAL_PROMPT"] = "0";
            Process p = new Process { StartInfo = info, EnableRaisingEvents = true };
            DataReceivedEventHandler add = (s, e) => { if (e.Data != null) lock (job) job.Log.AppendLine(e.Data); };
            p.OutputDataReceived += add;
            p.ErrorDataReceived += add;
            p.Exited += (s, e) =>
            {
                p.WaitForExit();
                string end;
                lock (job)
                {
                    job.Ok = p.ExitCode == 0;
                    job.Done = true;
                    end = job.Log.ToString().Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).LastOrDefault(l => l.Trim().Length > 0) ?? "";
                }
                Relay.Tell(title, job.Ok, end.Length > 200 ? end.Substring(0, 200) : end);
                try { File.Delete(file); } catch { }
                p.Dispose();
            };
            try
            {
                p.Start();
                p.StandardInput.Close();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
            }
            catch (Exception e)
            {
                lock (job) { job.Log.AppendLine(e.Message); job.Done = true; }
            }
            return id;
        }

        // ---- the Cloudflare Access token ----

        static bool Verify(string jwt)
        {
            if (string.IsNullOrEmpty(jwt) || team.Length == 0 || aud.Length == 0) return false;
            try
            {
                string[] parts = jwt.Split('.');
                if (parts.Length != 3) return false;
                JavaScriptSerializer js = new JavaScriptSerializer();
                Dictionary<string, object> header = js.DeserializeObject(Encoding.UTF8.GetString(B64(parts[0]))) as Dictionary<string, object>;
                Dictionary<string, object> claims = js.DeserializeObject(Encoding.UTF8.GetString(B64(parts[1]))) as Dictionary<string, object>;
                if (header == null || claims == null || Convert.ToString(header["alg"]) != "RS256") return false;
                RSAParameters key;
                if (!Key(Convert.ToString(header["kid"]), out key)) return false;
                using (RSACryptoServiceProvider rsa = new RSACryptoServiceProvider())
                using (SHA256 sha = SHA256.Create())
                {
                    rsa.ImportParameters(key);
                    if (!rsa.VerifyData(Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]), sha, B64(parts[2]))) return false;
                }
                double now = (DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds;
                if (!claims.ContainsKey("exp") || Convert.ToDouble(claims["exp"]) < now) return false;
                if (Convert.ToString(claims.ContainsKey("iss") ? claims["iss"] : null).TrimEnd(new[] { '/' }) != "https://" + team) return false;
                object a = claims.ContainsKey("aud") ? claims["aud"] : null;
                IEnumerable<string> auds = a is object[] ? ((object[])a).Select(x => Convert.ToString(x)) : new[] { Convert.ToString(a) };
                return auds.Contains(aud);
            }
            catch { return false; }
        }

        // Access signs with keys it publishes for your team; they are fetched again when a new one appears
        static bool Key(string kid, out RSAParameters key)
        {
            lock (gate)
            {
                if (keys.TryGetValue(kid, out key) && DateTime.UtcNow - keysAt < TimeSpan.FromHours(6)) return true;
                if (DateTime.UtcNow - keysAt < TimeSpan.FromSeconds(30) && !keys.ContainsKey(kid)) return false;
                try
                {
                    ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                    string text;
                    using (WebClient web = new WebClient()) text = web.DownloadString("https://" + team + "/cdn-cgi/access/certs");
                    Dictionary<string, object> d = new JavaScriptSerializer().DeserializeObject(text) as Dictionary<string, object>;
                    Dictionary<string, RSAParameters> fresh = new Dictionary<string, RSAParameters>();
                    foreach (object o in (object[])d["keys"])
                    {
                        Dictionary<string, object> k = (Dictionary<string, object>)o;
                        if (Convert.ToString(k["kty"]) != "RSA") continue;
                        fresh[Convert.ToString(k["kid"])] = new RSAParameters { Modulus = B64(Convert.ToString(k["n"])), Exponent = B64(Convert.ToString(k["e"])) };
                    }
                    keys = fresh;
                }
                catch { }
                keysAt = DateTime.UtcNow;
                return keys.TryGetValue(kid, out key);
            }
        }

        static byte[] B64(string s)
        {
            s = s.Replace('-', '+').Replace('_', '/');
            switch (s.Length % 4) { case 2: s += "=="; break; case 3: s += "="; break; }
            return Convert.FromBase64String(s);
        }
    }

    // ---------- notifications ----------

    // Windows shows these for an icon next to the clock, so LaunchWick has one there while a notification is up
    static class Notices
    {
        static NotifyIcon icon;
        static System.Windows.Forms.Timer end;
        static Action clicked;

        public static string Title(List<KeyValuePair<string, string>> open)
        {
            return open.Count == 1 ? open[0].Key + " has changes to push" : open.Count + " projects have changes to push";
        }

        // One line per project, the new ones first. Windows takes 255 characters at most.
        public static string Lines(List<KeyValuePair<string, string>> open, List<string> told)
        {
            if (open.Count == 1) return open[0].Value;
            List<string> lines = open.OrderBy(p => told.Contains(p.Key)).Select(p => p.Key + ": " + p.Value).ToList();
            int shown = lines.Count > 4 ? 3 : lines.Count; // a notification has room for four lines
            Func<string> text = () => string.Join("\n", lines.Take(shown)) + (shown < lines.Count ? "\nand " + (lines.Count - shown) + " more" : "");
            while (shown > 1 && text().Length > 255) shown--;
            return text();
        }

        public static void Show(string title, string text, Action click)
        {
            if (icon == null)
            {
                icon = new NotifyIcon { Text = Program.Name };
                try { icon.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { icon.Icon = SystemIcons.Application; }
                icon.BalloonTipClicked += (s, e) => { Hide(); clicked(); };
                icon.BalloonTipClosed += (s, e) => Hide();
                icon.MouseClick += (s, e) => { Hide(); clicked(); };
                // Windows does not say when it kept a notification back, for example in Do not disturb
                end = new System.Windows.Forms.Timer { Interval = 60000 };
                end.Tick += (s, e) => Hide();
            }
            clicked = click;
            icon.Visible = true;
            icon.ShowBalloonTip(10000, title.Length > 63 ? title.Substring(0, 60) + "..." : title, text.Length > 255 ? text.Substring(0, 252) + "..." : text, ToolTipIcon.None);
            end.Stop();
            end.Start();
        }

        // Also when LaunchWick closes, or the icon stays behind until the mouse passes over it
        public static void Hide()
        {
            if (icon == null) return;
            end.Stop();
            icon.Visible = false;
        }
    }

    // ---------- Android devices ----------

    static class Android
    {
        // Where Unity, Android Studio, Flutter and React Native leave their APKs, inside a project
        static readonly string[] places = { "", "Builds", "Build", "app/build/outputs/apk/release", "app/build/outputs/apk/debug",
            "android/app/build/outputs/apk/release", "android/app/build/outputs/apk/debug", "build/app/outputs/flutter-apk" };

        // The newest APK of the project itself, and of each project one level inside it. A debug build counts only where there is no other.
        public static List<string> Newest(string folder)
        {
            List<string> found = new List<string>();
            try
            {
                foreach (string dir in new[] { folder }.Concat(Directory.GetDirectories(folder).OrderBy(d => d)))
                {
                    if (dir != folder && places.Contains(Path.GetFileName(dir))) continue;
                    // The Android part of a project that already has its app
                    if (dir != folder && found.Count > 0 && Path.GetFileName(dir).Equals("android", StringComparison.OrdinalIgnoreCase)) continue;
                    FileInfo apk = places.Select(p => Path.Combine(dir, p)).Where(Directory.Exists)
                        .SelectMany(d => new DirectoryInfo(d).GetFiles("*.apk")).OrderBy(f => f.Name.EndsWith("-debug.apk", StringComparison.OrdinalIgnoreCase)).ThenByDescending(f => f.LastWriteTime).FirstOrDefault();
                    if (apk != null) found.Add(apk.FullName);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return found;
        }

        // The APK behind an Install button: the file itself, or the newest one of a project that had none yet
        public static string Find(string place)
        {
            return File.Exists(place) ? place : Directory.Exists(place) ? Newest(place).FirstOrDefault() : null;
        }

        public static string Adb()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            IEnumerable<string> sdks = new[] { Environment.GetEnvironmentVariable("ANDROID_HOME"), Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT"), Path.Combine(local, "Android\\Sdk") }.Where(d => !string.IsNullOrEmpty(d)).Select(d => Path.Combine(d, "platform-tools"));
            IEnumerable<string> path = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string d in sdks.Concat(path))
                try { string f = Path.Combine(d.Trim(new[] { '"', ' ' }), "adb.exe"); if (File.Exists(f)) return f; } catch (ArgumentException) { }
            return null;
        }

        // Serial, name and state of each device that is plugged in
        public static List<string[]> Devices(string adb)
        {
            // The server outlives this call. Started here without a captured output, it cannot hold up the next reads.
            using (Process p = Process.Start(new ProcessStartInfo(adb, "start-server") { UseShellExecute = false, CreateNoWindow = true })) p.WaitForExit(20000);
            List<string[]> list = new List<string[]>();
            foreach (Match m in Regex.Matches(Run(adb, "devices -l", 20000), "(?m)^(\\S+)\\s+(device|unauthorized|offline)\\b(.*)$"))
            {
                Match model = Regex.Match(m.Groups[3].Value, "model:(\\S+)");
                list.Add(new[] { m.Groups[1].Value, model.Success ? model.Groups[1].Value.Replace('_', ' ') : m.Groups[1].Value, m.Groups[2].Value });
            }
            return list;
        }

        public static string Run(string adb, string arguments, int wait)
        {
            StringBuilder said = new StringBuilder();
            using (Process p = new Process { StartInfo = new ProcessStartInfo(adb, arguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true } })
            {
                DataReceivedEventHandler add = (s, e) => { if (e.Data != null) lock (said) said.AppendLine(e.Data); };
                p.OutputDataReceived += add;
                p.ErrorDataReceived += add;
                p.Start();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                if (!p.WaitForExit(wait)) { try { p.Kill(); } catch { } return "adb did not finish in time."; }
                p.WaitForExit();
            }
            lock (said) return said.ToString().Trim();
        }
    }

    // ---------- phone app ----------

    // A paired phone: its name, the secret the two share, and the relay they meet on
    class Phone
    {
        public string Name, Key, Host;
    }

    // Keeps one connection per paired phone to the relay, and answers what the phone asks. Both sides only dial out,
    // so there is no port to open and no domain to own. The relay passes on messages it cannot read.
    static class Relay
    {
        static readonly object gate = new object();
        static readonly List<PhoneLink> links = new List<PhoneLink>();

        public static void Apply(IEnumerable<Phone> phones)
        {
            Stop();
            foreach (Phone p in phones) Add(p);
        }

        public static void Add(Phone p) { lock (gate) links.Add(new PhoneLink(p, null)); }

        // Cuts the phone off at once: its secret is gone from this PC, so nothing it sends is understood
        public static void Remove(Phone p)
        {
            lock (gate) foreach (PhoneLink l in links.Where(x => x.Phone == p).ToList()) { l.Stop(); links.Remove(l); }
        }

        public static bool Online(Phone p) { lock (gate) return links.Any(l => l.Phone == p && l.PhoneThere); }

        // Tells every paired phone that something it can start has ended
        public static void Tell(string title, bool ok, string text) { lock (gate) foreach (PhoneLink l in links) l.Tell(title, ok, text); }

        // The projects with an amber dot and what is open in each; null until the panel has looked
        public static volatile KeyValuePair<string, string>[] Dots;

        public static void SetDots(List<KeyValuePair<string, string>> open)
        {
            if (Dots != null && Dots.SequenceEqual(open)) return;
            Dots = open.ToArray();
            lock (gate) foreach (PhoneLink l in links) l.TellDots();
        }

        public static void Stop()
        {
            lock (gate) { foreach (PhoneLink l in links) l.Stop(); links.Clear(); }
        }

        // "https://relay.name.workers.dev/" becomes "relay.name.workers.dev"
        public static string HostOf(string address)
        {
            return Regex.Replace((address ?? "").Trim().ToLowerInvariant(), "^(https?|wss?)://", "").Split('/')[0];
        }

        public static string Secret()
        {
            byte[] b = new byte[32];
            using (RandomNumberGenerator r = RandomNumberGenerator.Create()) r.GetBytes(b);
            return Url64(b);
        }

        public static string Url64(byte[] b) { return Convert.ToBase64String(b).TrimEnd(new[] { '=' }).Replace('+', '-').Replace('/', '_'); }

        public static byte[] Bytes(string s)
        {
            s = s.Replace('-', '+').Replace('_', '/');
            return Convert.FromBase64String(s.PadRight((s.Length + 3) / 4 * 4, '='));
        }
    }

    // Everything the two sides derive from their shared secret: the room on the relay, and an encryption
    // and a signing key for each direction, so a message can never be sent back to the side it came from
    class LinkKeys
    {
        public readonly string Room;
        readonly byte[] sealKey, sealMac, openKey, openMac;

        public LinkKeys(string secret)
        {
            byte[] k = Relay.Bytes(secret);
            if (k.Length != 32) throw new ArgumentException("The secret must be 32 bytes.");
            Room = Relay.Url64(Mac(k, "room")).Substring(0, 22);
            sealKey = Mac(k, "pc encrypt"); sealMac = Mac(k, "pc sign");
            openKey = Mac(k, "phone encrypt"); openMac = Mac(k, "phone sign");
        }

        static byte[] Mac(byte[] key, string label) { using (HMACSHA256 h = new HMACSHA256(key)) return h.ComputeHash(Encoding.ASCII.GetBytes(label)); }

        // A random start, the encrypted message, then a signature over both
        public byte[] Seal(byte[] plain)
        {
            using (Aes aes = Aes.Create())
            using (HMACSHA256 h = new HMACSHA256(sealMac))
            {
                aes.Key = sealKey;
                aes.GenerateIV();
                byte[] body;
                using (ICryptoTransform t = aes.CreateEncryptor()) body = aes.IV.Concat(t.TransformFinalBlock(plain, 0, plain.Length)).ToArray();
                return body.Concat(h.ComputeHash(body)).ToArray();
            }
        }

        // The message, or null when it was not made with this secret
        public byte[] Open(byte[] data)
        {
            int n = data.Length - 32;
            if (n < 32 || n % 16 != 0) return null;
            using (HMACSHA256 h = new HMACSHA256(openMac))
            {
                byte[] sign = h.ComputeHash(data, 0, n);
                int diff = 0;
                for (int i = 0; i < 32; i++) diff |= sign[i] ^ data[n + i];
                if (diff != 0) return null;
            }
            using (Aes aes = Aes.Create())
            {
                aes.Key = openKey;
                aes.IV = data.Take(16).ToArray();
                using (ICryptoTransform t = aes.CreateDecryptor()) return t.TransformFinalBlock(data, 16, n - 16);
            }
        }
    }

    // One connection to the relay, for a paired phone or for a code on screen that waits to be scanned
    class PhoneLink
    {
        public readonly Phone Phone;
        public volatile bool PhoneThere;
        // Why the relay cannot be reached, or null
        public volatile string Problem;
        readonly LinkKeys keys;
        readonly Action<string, string> paired;
        readonly object sending = new object();
        readonly ManualResetEvent stopped = new ManualResetEvent(false);
        volatile ClientWebSocket socket;
        public bool Connected { get { return socket != null; } }
        DateTime heard;
        volatile string session;
        double last;

        // With paired set, this link only accepts a phone's name and new secret, and nothing else
        public PhoneLink(Phone phone, Action<string, string> paired)
        {
            Phone = phone;
            this.paired = paired;
            keys = new LinkKeys(phone.Key);
            new Thread(Run) { IsBackground = true, Name = "LaunchWick phone link" }.Start();
            new Thread(Beat) { IsBackground = true, Name = "LaunchWick phone link pings" }.Start();
        }

        public void Stop()
        {
            stopped.Set();
            PhoneThere = false;
            ClientWebSocket s = socket;
            if (s == null) return;
            // Off the panel's thread: a goodbye lets the last answer arrive, but may take a moment
            Task.Factory.StartNew(() =>
            {
                try { lock (sending) s.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None).Wait(2000); } catch { }
                Thread.Sleep(500);
                s.Abort();
            });
        }

        void Run()
        {
            int wait = 2;
            while (!stopped.WaitOne(0))
            {
                try
                {
                    ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                    using (ClientWebSocket s = new ClientWebSocket())
                    using (CancellationTokenSource slow = new CancellationTokenSource(20000))
                    {
                        // A relay on this PC, for development, has no certificate
                        string scheme = Phone.Host.StartsWith("127.0.0.1") ? "ws://" : "wss://";
                        s.ConnectAsync(new Uri(scheme + Phone.Host + "/pc/" + keys.Room), slow.Token).Wait();
                        heard = DateTime.UtcNow;
                        socket = s;
                        Problem = null;
                        wait = 2;
                        while (!stopped.WaitOne(0) && Receive(s)) { }
                    }
                }
                catch (Exception e) { Problem = e.GetBaseException().Message; }
                socket = null;
                PhoneThere = false;
                session = null;
                CloseTubes();
                stopped.WaitOne(wait * 1000);
                wait = Math.Min(60, wait * 2);
            }
        }

        // Without a sign of life for 75 seconds, after sleep for example, the connection is dead and starts over
        void Beat()
        {
            int tick = 0;
            while (!stopped.WaitOne(10000))
            {
                ClientWebSocket s = socket;
                if (s == null) continue;
                if ((DateTime.UtcNow - heard).TotalSeconds > 75) { s.Abort(); continue; }
                if (++tick % 3 == 0) try { Send(s, Encoding.ASCII.GetBytes("ping"), WebSocketMessageType.Text); } catch { }
            }
        }

        bool Receive(ClientWebSocket s)
        {
            byte[] buffer = new byte[16384];
            using (MemoryStream m = new MemoryStream())
            {
                WebSocketReceiveResult r;
                do
                {
                    r = s.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None).Result;
                    if (r.MessageType == WebSocketMessageType.Close) return false;
                    m.Write(buffer, 0, r.Count);
                    if (m.Length > 1048576) return false;
                } while (!r.EndOfMessage);
                heard = DateTime.UtcNow;
                if (r.MessageType == WebSocketMessageType.Text)
                {
                    string word = Encoding.ASCII.GetString(m.ToArray());
                    if (word == "off") { PhoneThere = false; session = null; CloseTubes(); }
                    if (word == "on") Greet(s);
                    return true;
                }
                byte[] plain = null;
                try { plain = keys.Open(m.ToArray()); } catch (CryptographicException) { }
                if (plain != null) Handle(s, new JavaScriptSerializer().DeserializeObject(Encoding.UTF8.GetString(plain)) as Dictionary<string, object>);
                return true;
            }
        }

        // Every visit gets its own session name. Requests must repeat it and count up, so the relay cannot replay an old one.
        void Greet(ClientWebSocket s)
        {
            CloseTubes(); // they belong to the last visit
            wantsDots = false;
            session = Relay.Secret();
            last = 0;
            Reply(s, new Dictionary<string, object> { { "hello", session }, { "pc", Environment.MachineName } }, new byte[0]);
            PhoneThere = true;
            if (paired == null) TellNews();
        }

        // News waits here until the phone confirms it, so a dropped connection loses nothing. After 10 minutes it is old.
        class News { public string Id; public DateTime At; public Dictionary<string, object> Header; }
        readonly List<News> news = new List<News>();

        public void Tell(string title, bool ok, string text)
        {
            string id = Guid.NewGuid().ToString("N");
            News n = new News { Id = id, At = DateTime.UtcNow, Header = new Dictionary<string, object> { { "event", id }, { "title", title }, { "ok", ok }, { "text", text } } };
            lock (news) news.Add(n);
            ThreadPool.QueueUserWorkItem(delegate { TellNews(); });
        }

        // Only a phone that asked for the number of dots gets it: older apps do not know the message
        volatile bool wantsDots;
        readonly object telling = new object();

        public void TellDots()
        {
            if (!wantsDots) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                // One at a time, each with the number of that moment, so an old number never arrives last
                lock (telling)
                {
                    ClientWebSocket s = socket;
                    KeyValuePair<string, string>[] open = Relay.Dots;
                    if (s == null || session == null || open == null) return;
                    // Older apps read only the number
                    object[] projects = open.Select(p => (object)new Dictionary<string, object> { { "name", p.Key }, { "what", p.Value } }).ToArray();
                    try { Reply(s, new Dictionary<string, object> { { "dots", open.Length }, { "projects", projects } }, new byte[0]); } catch { }
                }
            });
        }

        void TellNews()
        {
            ClientWebSocket s = socket;
            if (s == null || session == null) return;
            List<News> now;
            lock (news) { news.RemoveAll(n => (DateTime.UtcNow - n.At).TotalMinutes > 10); now = news.ToList(); }
            try { foreach (News n in now) Reply(s, n.Header, new byte[0]); } catch { }
        }

        void Handle(ClientWebSocket s, Dictionary<string, object> d)
        {
            if (d == null) return;
            string id = Text(d, "id"), visit = session;
            double n;
            if (visit == null || Text(d, "s") != visit || !double.TryParse(Text(d, "n"), out n) || n <= last) return;
            last = n;
            if (paired != null)
            {
                string secret = Text(d, "secret"), name = Regex.Replace(Text(d, "name"), "[^\\w .()'-]", "").Trim();
                if (secret.Length != 43) return;
                try { new LinkKeys(secret); } catch { return; }
                session = null; // one phone per code
                paired(name.Length == 0 ? "Phone" : name.Length > 40 ? name.Substring(0, 40) : name, secret);
                Reply(s, new Dictionary<string, object> { { "paired", true } }, new byte[0]);
                return;
            }
            string tube = Text(d, "tube");
            if (tube.Length > 0) { Tubes(s, tube, d); return; }
            if (d.ContainsKey("dots")) { wantsDots = true; TellDots(); return; }
            string seen = Text(d, "seen");
            if (seen.Length > 0) { lock (news) news.RemoveAll(x => x.Id == seen); return; }
            ThreadPool.QueueUserWorkItem(delegate
            {
                Answer a = new Answer();
                try { Remote.Handle(a, Text(d, "method"), Text(d, "path"), Text(d, "body")); }
                catch (Exception e) { a = new Answer { Code = 500, Type = "text/plain" }; byte[] b = Encoding.UTF8.GetBytes(e.Message); a.Write(b, 0, b.Length); }
                try { Reply(s, new Dictionary<string, object> { { "id", id }, { "code", a.Code }, { "type", a.Type } }, a.ToArray()); } catch { }
            });
        }

        // ---------- local sites: each connection the phone's browser makes becomes one here ----------

        readonly Dictionary<string, Tube> tubes = new Dictionary<string, Tube>();

        void CloseTubes()
        {
            List<Tube> all;
            lock (tubes) { all = tubes.Values.ToList(); tubes.Clear(); }
            foreach (Tube t in all) t.Close();
        }

        // Called in the order the phone sent them, so nothing here may wait
        void Tubes(ClientWebSocket s, string id, Dictionary<string, object> d)
        {
            Tube t;
            lock (tubes) tubes.TryGetValue(id, out t);
            if (d.ContainsKey("port"))
            {
                int port;
                IPAddress at = t == null && int.TryParse(Text(d, "port"), out port) ? Sites.At(port) : null;
                int count;
                lock (tubes) count = tubes.Count;
                // Only sites that LaunchWick runs, never another port of this PC
                if (at == null || count >= 64) { ThreadPool.QueueUserWorkItem(delegate { EndTube(s, id); }); return; }
                port = int.Parse(Text(d, "port"));
                t = new Tube(at, port, (data, n) =>
                {
                    byte[] part = data;
                    if (n < data.Length) { part = new byte[n]; Buffer.BlockCopy(data, 0, part, 0, n); }
                    Reply(s, new Dictionary<string, object> { { "tube", id } }, part);
                }, () => { lock (tubes) tubes.Remove(id); EndTube(s, id); });
                lock (tubes) tubes[id] = t;
                t.Start();
                return;
            }
            if (t == null) return;
            if (d.ContainsKey("data")) t.Write(Convert.FromBase64String(Text(d, "data")));
            if (d.ContainsKey("got")) t.Got(Convert.ToInt32(d["got"]));
            if (d.ContainsKey("end")) t.Write(null);
        }

        void EndTube(ClientWebSocket s, string id)
        {
            try { Reply(s, new Dictionary<string, object> { { "tube", id }, { "end", true } }, new byte[0]); } catch { }
        }

        static string Text(Dictionary<string, object> d, string key) { object v; return d.TryGetValue(key, out v) ? Convert.ToString(v) : ""; }

        // The length of the header in 4 bytes, the header as JSON, then the body as it is
        void Reply(ClientWebSocket s, Dictionary<string, object> header, byte[] body)
        {
            byte[] head = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(header));
            byte[] size = { (byte)(head.Length >> 24), (byte)(head.Length >> 16), (byte)(head.Length >> 8), (byte)head.Length };
            Send(s, keys.Seal(size.Concat(head).Concat(body).ToArray()), WebSocketMessageType.Binary);
        }

        void Send(ClientWebSocket s, byte[] data, WebSocketMessageType type)
        {
            lock (sending)
                if (!s.SendAsync(new ArraySegment<byte>(data), type, true, CancellationToken.None).Wait(20000)) s.Abort();
        }
    }

    // One connection from the phone's browser to a site on this PC
    class Tube
    {
        // How much may be on its way to the phone, so a large file does not pile up at the relay
        const int Window = 524288;
        readonly IPAddress at;
        readonly int port;
        readonly Action<byte[], int> send;
        readonly Action ended;
        readonly TcpClient client;
        readonly System.Collections.Concurrent.BlockingCollection<byte[]> toSite = new System.Collections.Concurrent.BlockingCollection<byte[]>();
        readonly object gate = new object();
        int room = Window;
        bool closed;

        public Tube(IPAddress at, int port, Action<byte[], int> send, Action ended)
        {
            this.at = at; this.port = port; this.send = send; this.ended = ended;
            client = new TcpClient(at.AddressFamily) { NoDelay = true };
        }

        public void Start() { new Thread(Run) { IsBackground = true, Name = "LaunchWick site" }.Start(); }

        // null means the phone closed its side
        public void Write(byte[] data)
        {
            lock (gate) if (closed) return;
            if (toSite.Count > 512) { Close(); return; } // the site stopped reading
            toSite.Add(data);
        }

        public void Got(int n) { lock (gate) { room += n; Monitor.PulseAll(gate); } }

        public void Close()
        {
            lock (gate) { if (closed) return; closed = true; Monitor.PulseAll(gate); }
            toSite.Add(null);
            client.Close();
        }

        void Run()
        {
            Sites.Visit(port, 1);
            try
            {
                client.Connect(at, port);
                NetworkStream site = client.GetStream();
                new Thread(() => Upload(site)) { IsBackground = true, Name = "LaunchWick site upload" }.Start();
                byte[] buffer = new byte[65536];
                while (true)
                {
                    int most;
                    lock (gate) { while (room <= 0 && !closed) Monitor.Wait(gate); if (closed) break; most = Math.Min(room, buffer.Length); }
                    int n = site.Read(buffer, 0, most);
                    if (n == 0) break;
                    lock (gate) room -= n;
                    send(buffer, n);
                }
            }
            catch { } // either side may go at any time
            finally { Close(); Sites.Visit(port, -1); ended(); }
        }

        void Upload(NetworkStream site)
        {
            try { for (byte[] data = toSite.Take(); data != null; data = toSite.Take()) site.Write(data, 0, data.Length); }
            catch { }
            Close();
        }
    }

    // The web projects that run on this PC: from the panel in a window, or for a phone without one
    static class Sites
    {
        class Site
        {
            public int Port;
            public IPAddress At;       // the localhost address it answers on, once it does
            public Process Process;    // null when it runs in its own window
            public IntPtr Group;
            public StringBuilder Log = new StringBuilder();
            public int Visitors;
            public DateTime Used = DateTime.UtcNow;
        }

        static readonly object gate = new object();
        static readonly Dictionary<string, Site> sites = new Dictionary<string, Site>();
        static System.Threading.Timer idle;

        // The panel is about to run this project in a window. A hidden copy makes way for it.
        public static int Shown(string project)
        {
            Site old;
            lock (gate) if (sites.TryGetValue(project, out old)) sites.Remove(project);
            if (old != null) End(old);
            Site s = new Site { Port = Projects.LocalPort(project) };
            lock (gate) sites[project] = s;
            return s.Port;
        }

        // Starts the project if it does not run yet. The phone asks again until it is ready, or has failed.
        public static object Open(string project, ActionItem a)
        {
            Site s;
            lock (gate)
            {
                if (!sites.TryGetValue(project, out s) || s.Process == null && !Look(s) && (s.At != null || (DateTime.UtcNow - s.Used).TotalMinutes > 3))
                {
                    s = new Site { Port = Projects.LocalPort(project) };
                    Start(s, a.Builtin == "run-worker" ? Scripts.RunWorker(a.Repo, s.Port) : Scripts.RunSite(a.Repo, s.Port));
                    sites[project] = s;
                }
            }
            bool ready = Look(s), failed = !ready && s.Process != null && s.Process.HasExited;
            if (failed) { lock (gate) sites.Remove(project); End(s); }
            string log;
            lock (s.Log) log = Regex.Replace(s.Log.ToString(), "\x1b\\[[0-9;]*[A-Za-z]", "");
            // Some dev servers run only once per project and say where. That one is opened, and left running.
            Match other = Regex.Match(log, "already running[\\s\\S]*?http://(?:localhost|127\\.0\\.0\\.1|\\[::1\\]):(\\d{2,5})");
            if (failed && other.Success)
            {
                Site there = new Site { Port = int.Parse(other.Groups[1].Value) };
                if (there.Port < 65536 && Look(there))
                {
                    lock (gate) sites[project] = there;
                    s = there;
                    ready = true;
                    failed = false;
                }
            }
            if (ready) s.Used = DateTime.UtcNow;
            return new Dictionary<string, object> { { "ready", ready }, { "failed", failed }, { "port", s.Port }, { "log", log.Length > 4000 ? log.Substring(log.Length - 4000) : log } };
        }

        // Where a site listens, or null for a port that is not one of these sites
        public static IPAddress At(int port) { lock (gate) return sites.Values.Where(s => s.Port == port).Select(s => s.At).FirstOrDefault(); }

        public static void Visit(int port, int change)
        {
            lock (gate) foreach (Site s in sites.Values) if (s.Port == port) { s.Visitors += change; s.Used = DateTime.UtcNow; }
        }

        public static void StopAll()
        {
            List<Site> all;
            lock (gate) { all = sites.Values.ToList(); sites.Clear(); }
            foreach (Site s in all) End(s);
        }

        static bool Look(Site s)
        {
            foreach (IPAddress at in new[] { IPAddress.IPv6Loopback, IPAddress.Loopback })
                try
                {
                    using (TcpClient c = new TcpClient(at.AddressFamily))
                    {
                        // Windows takes two seconds to say that nothing listens
                        if (!c.ConnectAsync(at, s.Port).Wait(300)) continue;
                        s.At = at;
                        return true;
                    }
                }
                catch (AggregateException) { }
            return false;
        }

        static void Start(Site s, string script)
        {
            string dir = Path.Combine(Path.GetTempPath(), "LaunchWick");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, "site-" + Guid.NewGuid().ToString("N") + ".cmd");
            File.WriteAllText(file, "@echo off\r\n" + script + "\r\n", new UTF8Encoding(false));
            ProcessStartInfo info = new ProcessStartInfo("cmd.exe", "/c \"" + file + "\"")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            };
            info.EnvironmentVariables["NO_COLOR"] = "1";
            info.EnvironmentVariables["WRANGLER_SEND_METRICS"] = "false";
            Process p = new Process { StartInfo = info };
            DataReceivedEventHandler add = (o, e) => { if (e.Data != null) lock (s.Log) { if (s.Log.Length > 100000) s.Log.Remove(0, 50000); s.Log.AppendLine(e.Data); } };
            p.OutputDataReceived += add;
            p.ErrorDataReceived += add;
            p.Start();
            s.Group = ProcessGroup.With(p);
            s.Process = p;
            p.StandardInput.Close();
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            if (idle == null) idle = new System.Threading.Timer(delegate { StopIdle(); }, null, 30000, 30000);
        }

        // A site that no phone has open for 10 minutes stops by itself
        static void StopIdle()
        {
            List<Site> old;
            lock (gate)
            {
                List<string> names = sites.Where(k => k.Value.Process != null && k.Value.Visitors <= 0 && (DateTime.UtcNow - k.Value.Used).TotalMinutes > 10).Select(k => k.Key).ToList();
                old = names.Select(n => sites[n]).ToList();
                foreach (string n in names) sites.Remove(n);
            }
            foreach (Site s in old) End(s);
        }

        static void End(Site s)
        {
            if (s.Process == null) return;
            ProcessGroup.End(s.Group);
            try
            {
                if (s.Process.WaitForExit(3000)) s.Process.WaitForExit(); // the second one waits for its last words
                s.Process.Dispose();
            }
            catch { }
        }
    }

    // A process with everything it starts, which ends as one. Windows also ends it when LaunchWick itself is gone.
    static class ProcessGroup
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Limits
        {
            public long PerProcessTime, PerJobTime;
            public uint Flags;
            public UIntPtr MinWorkingSet, MaxWorkingSet;
            public uint ActiveProcesses;
            public UIntPtr Affinity;
            public uint Priority, Scheduling;
            public ulong Io1, Io2, Io3, Io4, Io5, Io6;
            public UIntPtr ProcessMemory, JobMemory, PeakProcess, PeakJob;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr security, string name);
        [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job, int kind, ref Limits limits, int size);
        [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32.dll")] static extern bool TerminateJobObject(IntPtr job, uint code);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);

        public static IntPtr With(Process p)
        {
            IntPtr job = CreateJobObject(IntPtr.Zero, null);
            Limits l = new Limits { Flags = 0x2000 }; // kill on close
            SetInformationJobObject(job, 9, ref l, Marshal.SizeOf(typeof(Limits)));
            AssignProcessToJobObject(job, p.Handle);
            return job;
        }

        public static void End(IntPtr job) { TerminateJobObject(job, 1); CloseHandle(job); }
    }

    // What the remote answers, kept in memory for the relay instead of written to a browser
    class Answer : MemoryStream
    {
        public int Code = 404;
        public string Type = "text/plain";
    }

    // Puts the relay on the Cloudflare account of whoever uses this PC, with wrangler and without a console.
    // wrangler cannot ask anything without one, so what it would ask comes back as an answer for the window to show.
    class RelaySetup
    {
        public string Host, Problem, Page;                       // the address, or what is in the way and the page that solves it
        public List<KeyValuePair<string, string>> Accounts;      // name and id, when there is more than one to choose from
        IntPtr group;
        bool cancelled;
        readonly object gate = new object();

        public void Run(string account, Action<string> say)
        {
            Host = Problem = Page = null;
            Accounts = null;
            string dir = Path.Combine(Path.GetTempPath(), "LaunchWick", "relay");
            Directory.CreateDirectory(dir);
            using (Stream from = typeof(RelaySetup).Assembly.GetManifestResourceStream("relay.js"))
            using (FileStream to = File.Create(Path.Combine(dir, "relay.js"))) from.CopyTo(to);
            File.WriteAllText(Path.Combine(dir, "wrangler.toml"),
                "name = \"launchwick-relay\"\nmain = \"relay.js\"\ncompatibility_date = \"2025-09-01\"\nworkers_dev = true\n\n" +
                "[[durable_objects.bindings]]\nname = \"ROOMS\"\nclass_name = \"Room\"\n\n[[migrations]]\ntag = \"v1\"\nnew_sqlite_classes = [\"Room\"]\n", new UTF8Encoding(false));

            const string busy = "Putting the relay on your Cloudflare account. This takes about a minute.";
            say(busy);
            string said;
            int code = Wrangler(dir, "deploy", account, null, out said);
            if (code != 0 && Regex.IsMatch(said, "CLOUDFLARE_API_TOKEN|Authentication error|code: 10000"))
            {
                say("Log in to Cloudflare in your browser and click Allow. A free account is enough.");
                bool opened = false;
                code = Wrangler(dir, "login --browser=false", null, line =>
                {
                    Match m = Regex.Match(line, "https://dash\\.cloudflare\\.com/oauth2/\\S+");
                    if (!m.Success || opened) return;
                    opened = true;
                    Process.Start(new ProcessStartInfo(m.Value) { UseShellExecute = true });
                }, out said);
                if (code != 0) { Problem = "The Cloudflare login was not finished."; return; }
                say(busy);
                code = Wrangler(dir, "deploy", account, null, out said);
            }
            if (code == 44) { Problem = "This needs Node.js. Install it, restart LaunchWick and pair again."; Page = "https://nodejs.org/en/download"; return; }

            Match page = Regex.Match(said, "https://dash\\.cloudflare\\.com/\\S*workers/onboarding");
            if (code != 0 && page.Success)
            {
                Problem = "Your Cloudflare account has no workers.dev name yet. Choose one on the page that opens, then try again.";
                Page = page.Value;
                return;
            }
            if (code != 0 && said.Contains("More than one account"))
            {
                Accounts = Regex.Matches(said, "`([^`]+)`: `([0-9a-f]{32})`").Cast<Match>().Select(m => new KeyValuePair<string, string>(m.Groups[1].Value, m.Groups[2].Value)).ToList();
                if (Accounts.Count > 0) { Problem = "Which Cloudflare account should hold the relay?"; return; }
                Accounts = null;
            }
            Match at = Regex.Match(said, "https://(launchwick-relay\\.[a-z0-9-]+\\.workers\\.dev)");
            if (code != 0 || !at.Success)
            {
                Match error = Regex.Match(said, "\\[ERROR\\]\\s*(.+)");
                Problem = "The relay could not be set up: " + (error.Success ? error.Groups[1].Value.Trim() : "Cloudflare gave no address.");
                return;
            }
            // A new address takes a moment to work
            say("Waiting for the relay to answer.");
            for (DateTime end = DateTime.UtcNow.AddMinutes(1); !Answers(at.Groups[1].Value) && DateTime.UtcNow < end && !cancelled; ) Thread.Sleep(2000);
            Host = at.Groups[1].Value;
        }

        public void Cancel()
        {
            lock (gate) { cancelled = true; if (group != IntPtr.Zero) ProcessGroup.End(group); group = IntPtr.Zero; }
        }

        // 44 when npx is missing
        int Wrangler(string dir, string command, string account, Action<string> onLine, out string said)
        {
            string file = Path.Combine(dir, "run.cmd");
            File.WriteAllText(file, "@echo off\r\nwhere npx >nul 2>nul || exit /b 44\r\ncall npx --yes wrangler@latest " + command + "\r\n", new UTF8Encoding(false));
            ProcessStartInfo info = new ProcessStartInfo("cmd.exe", "/c \"" + file + "\"")
            {
                WorkingDirectory = dir, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            };
            info.EnvironmentVariables["NO_COLOR"] = "1";
            info.EnvironmentVariables["WRANGLER_HIDE_BANNER"] = "true";
            info.EnvironmentVariables["WRANGLER_SEND_METRICS"] = "false";
            if (account != null) info.EnvironmentVariables["CLOUDFLARE_ACCOUNT_ID"] = account;
            StringBuilder log = new StringBuilder();
            using (Process p = new Process { StartInfo = info })
            {
                DataReceivedEventHandler add = (s, e) =>
                {
                    if (e.Data == null) return;
                    string line = Regex.Replace(e.Data, "\x1b\\[[0-9;]*[A-Za-z]", "");
                    lock (log) log.AppendLine(line);
                    if (onLine != null) onLine(line);
                };
                p.OutputDataReceived += add;
                p.ErrorDataReceived += add;
                lock (gate)
                {
                    if (cancelled) { said = ""; return 1; }
                    p.Start();
                    group = ProcessGroup.With(p);
                }
                p.StandardInput.Close();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                p.WaitForExit();
                lock (gate) { if (group != IntPtr.Zero) ProcessGroup.End(group); group = IntPtr.Zero; }
                lock (log) said = log.ToString();
                return p.ExitCode;
            }
        }

        // The relay greets every visitor with its name
        static bool Answers(string host)
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                HttpWebRequest request = (HttpWebRequest)WebRequest.Create("https://" + host + "/");
                request.Timeout = 6000;
                using (request.GetResponse()) return false;
            }
            catch (WebException e)
            {
                if (e.Response == null) return false;
                using (StreamReader r = new StreamReader(e.Response.GetResponseStream())) return r.ReadToEnd().Contains("LaunchWick relay");
            }
        }
    }

    // The first pairing on a PC: shows how far the relay is, and asks only what Cloudflare needs to know
    class RelayDialog : Dialog
    {
        public string Host;
        readonly RelaySetup setup = new RelaySetup();
        readonly Label status;
        readonly Picker accounts = UI.Pick(320);
        readonly Button next = UI.TextButton("Try again", true);
        string account;

        public RelayDialog() : base("Pair a phone")
        {
            Label what = UI.Text("Your phone and this PC meet at a small relay on your own Cloudflare account. It passes on messages that it cannot read. This is needed once.", Look.Body, Look.Ink);
            what.MaximumSize = new Size(Look.S(340), 0);
            what.Margin = Look.P(0, 0, 0, 14);
            Body.Controls.Add(what);
            status = UI.Text("", Look.Body, Look.Muted);
            status.MaximumSize = new Size(Look.S(340), 0);
            Body.Controls.Add(status);
            accounts.Margin = Look.P(0, 10, 0, 0);
            accounts.Visible = false;
            Body.Controls.Add(accounts);
            next.Visible = false;
            next.Click += (s, e) =>
            {
                if (setup.Accounts != null) account = setup.Accounts[accounts.SelectedIndex].Value;
                Begin();
            };
            Button cancel = UI.TextButton("Cancel", false);
            cancel.DialogResult = DialogResult.Cancel;
            Body.Controls.Add(Buttons(next, cancel));
            CancelButton = cancel;
            Shown += (s, e) => Begin();
            FormClosed += (s, e) => setup.Cancel();
        }

        void Begin()
        {
            next.Visible = accounts.Visible = false;
            Task.Factory.StartNew(() => setup.Run(account, say => Later(() => status.Text = say)), TaskCreationOptions.LongRunning).ContinueWith(t => Later(() =>
            {
                if (t.Exception != null) setup.Problem = "The relay could not be set up: " + t.Exception.InnerException.Message;
                if (setup.Host != null) { Host = setup.Host; DialogResult = DialogResult.OK; return; }
                status.Text = setup.Problem;
                next.Text = setup.Accounts != null ? "Continue" : "Try again";
                next.Visible = true;
                if (setup.Page != null) Process.Start(new ProcessStartInfo(setup.Page) { UseShellExecute = true });
                if (setup.Accounts == null) return;
                accounts.Items.Clear();
                foreach (KeyValuePair<string, string> a in setup.Accounts) accounts.Items.Add(a.Key);
                accounts.SelectedIndex = 0;
                accounts.Visible = true;
            }));
        }

        // The window may be closed before the work on another thread ends
        void Later(Action action)
        {
            try { BeginInvoke((Action)(() => { if (!IsDisposed && Visible) action(); })); }
            catch (InvalidOperationException) { }
        }
    }

    // Shows the code to scan, and closes when a phone has paired
    class PairDialog : Dialog
    {
        public Phone Paired;
        readonly PhoneLink link;

        public PairDialog(string host) : base("Pair a phone")
        {
            // This secret lasts as long as the window. The phone answers with a new one, so a photo of the code is worthless later.
            string secret = Relay.Secret();
            Label how = UI.Text("Open LaunchWick on your phone, tap Scan code and point it here.", Look.Body, Look.Ink);
            how.MaximumSize = new Size(Look.S(280), 0);
            how.Margin = Look.P(0, 0, 0, 14);
            Body.Controls.Add(how);
            int side = Look.S(280);
            Body.Controls.Add(new PictureBox { SizeMode = PictureBoxSizeMode.CenterImage, Size = new Size(side, side), BackColor = Color.White, Margin = Padding.Empty, Image = Qr.Picture("launchwick://" + host + "/" + secret, side, Color.Black, Color.White) });
            Label status = UI.Text("Connecting to the relay...", Look.Small, Look.Muted);
            status.MaximumSize = new Size(side, 0);
            status.Margin = Look.P(0, 12, 0, 0);
            Body.Controls.Add(status);
            Button cancel = UI.TextButton("Cancel", false);
            cancel.DialogResult = DialogResult.Cancel;
            Body.Controls.Add(Buttons(cancel));
            CancelButton = cancel;

            link = new PhoneLink(new Phone { Host = host, Key = secret }, (name, key) => { Paired = new Phone { Name = name, Key = key, Host = host }; });
            System.Windows.Forms.Timer watch = new System.Windows.Forms.Timer { Interval = 300 };
            watch.Tick += (s, e) =>
            {
                if (Paired != null) { watch.Stop(); DialogResult = DialogResult.OK; return; }
                string say = link.Connected ? "Waiting for your phone." : link.Problem != null ? "The relay does not answer: " + link.Problem : "Connecting to the relay...";
                if (status.Text != say) status.Text = say;
            };
            watch.Start();
            FormClosed += (s, e) => { watch.Dispose(); link.Stop(); };
        }
    }

    // The phone page: the panel's sections and buttons, in one file with no outside requests
    static class Page
    {
        public const string Manifest = "{\"name\":\"LaunchWick\",\"short_name\":\"LaunchWick\",\"start_url\":\"/\",\"display\":\"standalone\",\"background_color\":\"#0e1319\",\"theme_color\":\"#0e1319\",\"icons\":[{\"src\":\"/icon.png?v=0.3.5\",\"sizes\":\"192x192\",\"type\":\"image/png\"}]}";

        // The app icon on a see-through ground, for the page header and the browser tab
        public static byte[] Mark()
        {
            using (Bitmap b = new Bitmap(96, 96))
            using (Graphics g = Graphics.FromImage(b))
            {
                g.Clear(Color.Transparent);
                Brand.DrawFlame(g, new Rectangle(0, 0, 96, 96), Color.FromArgb(83, 210, 199), Color.Empty, Color.Empty);
                using (MemoryStream m = new MemoryStream()) { b.Save(m, System.Drawing.Imaging.ImageFormat.Png); return m.ToArray(); }
            }
        }

        // The app icon for the home screen, drawn the way the panel draws it
        public static byte[] Icon()
        {
            using (Bitmap b = new Bitmap(192, 192))
            using (Graphics g = Graphics.FromImage(b))
            {
                g.Clear(Color.FromArgb(11, 14, 20));
                Brand.DrawFlame(g, new Rectangle(16, 16, 160, 160), Color.FromArgb(83, 210, 199), Color.Empty, Color.Empty);
                using (MemoryStream m = new MemoryStream()) { b.Save(m, System.Drawing.Imaging.ImageFormat.Png); return m.ToArray(); }
            }
        }

        // The page with the panel's other themes; its own colors are the Default
        public static readonly string Themed = Html.Replace("[/*themes*/]", new JavaScriptSerializer().Serialize(Look.Themes.Skip(1).ToArray()));

        const string Html = @"<!DOCTYPE html><html lang=""en""><head><meta charset=""utf-8"">
<meta name=""viewport"" content=""width=device-width,initial-scale=1,viewport-fit=cover"">
<meta name=""theme-color"" content=""#0e1319""><meta name=""apple-mobile-web-app-capable"" content=""yes"">
<link rel=""manifest"" href=""/manifest.json""><link rel=""apple-touch-icon"" href=""/icon.png?v=0.3.5""><link rel=""icon"" type=""image/png"" href=""/mark.png?v=0.3.5""><title>LaunchWick</title>
<style>
:root{--paper:#0e1319;--paper2:#161d25;--line:#26303b;--ink:#e4eaf0;--muted:#8592a0;--accent:#53d2c7;--amber:#f0b44c;--danger:#e8735e;--on:#08201d}
*{box-sizing:border-box}body{margin:0;background:var(--paper);color:var(--ink);font:16px/1.4 'Segoe UI',system-ui,sans-serif;padding:env(safe-area-inset-top) 0 calc(env(safe-area-inset-bottom) + 24px)}
header{display:flex;align-items:center;gap:10px;padding:18px 18px 6px}header h1{font-size:20px;margin:0;flex:1}
header svg{width:22px;height:22px}
header .ghost{border:0;padding:6px;color:var(--muted)}header .mark{width:24px;height:24px}button{font:inherit;color:inherit;cursor:pointer}
.ghost{background:none;border:1px solid var(--line);border-radius:10px;padding:8px 12px}
main{margin:4px 10px 0;background:var(--paper);border:1px solid var(--line);border-radius:14px;padding:6px 10px 10px}
h2{font-size:12px;font-weight:500;color:var(--muted);margin:10px 4px 2px}
.r{display:flex;align-items:center;gap:6px;min-height:38px}
.n{flex:1;min-width:0;display:flex;align-items:center;gap:7px;font-size:15px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.dot{flex:none;width:8px;height:8px;border-radius:50%;background:var(--amber)}.dot.off{background:transparent}
.acts{display:flex;gap:4px;flex:none}
.acts button{width:38px;height:32px;display:flex;align-items:center;justify-content:center;gap:1px;background:var(--paper2);border:1px solid var(--line);border-radius:8px;padding:0;color:var(--ink)}
.acts button.multi{width:46px}.acts button svg{width:17px;height:17px}.acts button .c{width:8px;height:8px}
.acts button.go{color:var(--accent)}.acts button.warn{color:var(--danger)}
.menu button{display:flex;align-items:center;gap:9px;flex-wrap:wrap;width:100%;text-align:left;background:var(--paper2);border:1px solid var(--line);border-radius:10px;padding:13px 14px;margin-bottom:8px;font-size:16px}.menu small{flex-basis:100%;margin-left:17px;color:var(--muted);font-size:13px}
.sheet{position:fixed;inset:0;background:rgba(0,0,0,.55);display:none;align-items:flex-end}.sheet.on{display:flex}
.box{position:relative;background:var(--paper);border-top:1px solid var(--line);border-radius:18px 18px 0 0;width:100%;max-height:88vh;overflow:auto;padding:18px 16px calc(env(safe-area-inset-bottom) + 18px)}
.box h3{margin:0 44px 12px 0;font-size:18px}
.fold{position:absolute;top:12px;right:12px;width:38px;height:32px;display:flex;align-items:center;justify-content:center;background:var(--paper2);border:1px solid var(--line);border-radius:8px;color:var(--muted)}.fold svg{width:16px;height:16px}.repo{margin-bottom:16px}.repo b{display:block;margin-bottom:6px}
.files{background:var(--paper2);border:1px solid var(--line);border-radius:10px;padding:8px 10px;font:13px/1.6 Consolas,monospace;color:var(--muted);max-height:140px;overflow:auto;white-space:pre}
label{display:block;font-size:13px;color:var(--muted);margin:10px 0 6px}
textarea{width:100%;background:var(--paper2);color:var(--ink);border:1px solid var(--accent);border-radius:10px;padding:10px;font:inherit;resize:none;overflow:hidden}
.row{display:flex;gap:10px;margin-top:6px}.row button{flex:1;border-radius:12px;padding:13px;border:1px solid var(--line);background:var(--paper2)}
.row .danger{color:var(--danger);border-color:var(--danger)}.row button:disabled{opacity:.4}
.tick{display:flex;align-items:center;gap:10px;color:var(--ink);font-size:15px;margin:12px 0 4px}.tick input{width:20px;height:20px;accent-color:var(--danger)}
.row .primary{background:var(--accent);border-color:var(--accent);color:var(--on);font-weight:600}
pre.log{background:var(--paper2);border:1px solid var(--line);border-radius:10px;padding:10px;font:12.5px/1.5 Consolas,monospace;white-space:pre-wrap;word-break:break-word;max-height:55vh;overflow:auto}
.state{color:var(--muted);margin:0 0 10px}.state.ok{color:var(--accent)}.state.bad{color:var(--danger)}
.empty{color:var(--muted);margin:30px 18px}
.card{background:var(--paper2);border:1px solid var(--line);border-radius:12px;padding:0 14px;margin-bottom:10px}
.card>*{display:flex;align-items:center;gap:12px;min-height:52px;margin:0;font-size:16px;color:var(--ink)}.card>*+*{border-top:1px solid var(--line)}
.card span{flex:1;min-width:0;overflow:hidden;text-overflow:ellipsis}.card .off{opacity:.45}
.card input{appearance:none;flex:none;width:44px;height:26px;margin:0;border-radius:13px;background:var(--line);position:relative;transition:background .15s}
.card input:before{content:'';position:absolute;left:3px;top:3px;width:20px;height:20px;border-radius:50%;background:var(--ink);transition:transform .15s}
.card input:checked{background:var(--accent)}.card input:checked:before{transform:translateX(18px);background:var(--on)}
.card select,.card button{font:inherit;font-size:15px;color:var(--ink);background:var(--paper);border:1px solid var(--line);border-radius:8px;padding:7px 10px;max-width:60%}.card button{color:var(--danger)}.card :focus-visible{outline:2px solid var(--accent)}
.bar{height:3px;border-radius:2px;background:var(--line);overflow:hidden}.bar i{display:block;height:100%;border-radius:2px;background:var(--accent);transition:width .3s}.bar.bad i{background:var(--danger)}
.bar.some i{width:40%;animation:some 1.2s ease-in-out infinite alternate}@keyframes some{from{transform:translateX(-40%)}to{transform:translateX(190%)}}@media(prefers-reduced-motion:reduce){.bar.some i{animation:none;width:100%;opacity:.5}}
.state+.bar{margin:0 0 14px}
#bubbles{position:fixed;right:14px;bottom:calc(env(safe-area-inset-bottom) + 14px);display:flex;flex-direction:column;align-items:flex-end;gap:10px;pointer-events:none}
.bub{pointer-events:auto;display:flex;align-items:center;gap:8px;max-width:calc(100vw - 28px);background:none;border:0;padding:0}
.bub em{font-style:normal;font-size:13px;min-width:0;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;background:var(--paper2);border:1px solid var(--line);border-radius:8px;padding:5px 9px}
.bub>span{flex:none;width:56px;height:56px;border-radius:50%;display:flex;flex-direction:column;align-items:center;justify-content:center;gap:5px;background:var(--paper2);border:1px solid var(--accent);box-shadow:0 3px 12px rgba(0,0,0,.4)}
.bub b{display:flex;align-items:center;height:20px;font-size:14px;font-weight:600}.bub svg{width:20px;height:20px}.bub .bar{width:32px}
.bub.ok>span{background:var(--accent);color:var(--on)}.bub.bad>span{background:var(--danger);border-color:var(--danger);color:#fff}.bub.ok .bar,.bub.bad .bar,.bub:not(.ok):not(.bad) em{display:none}
.fit .box{max-height:100vh}.fit pre.log{max-height:320px}
</style></head><body>
<header style=""padding:12px 18px 6px""><img class=""mark"" src=""/mark.png?v=0.3.5"" alt=""""><h1>LaunchWick</h1><button class=""ghost"" id=""bubble"" aria-label=""Bubble over other apps"" style=""display:none""><svg viewBox=""0 0 24 24"" fill=""none"" stroke=""currentColor"" stroke-width=""2"" stroke-linecap=""round""><path d=""M11 20a8 8 0 1 1 9-9""/><circle cx=""18"" cy=""18"" r=""3.5""/></svg></button><button class=""ghost"" id=""reload"" aria-label=""Refresh""><svg viewBox=""0 0 24 24"" fill=""none"" stroke=""currentColor"" stroke-width=""2"" stroke-linecap=""round""><path d=""M20 12a8 8 0 1 1-2.3-5.7M20 4v5h-5""/></svg></button><button class=""ghost"" id=""gear"" aria-label=""Settings""><svg viewBox=""0 0 24 24"" fill=""none"" stroke=""currentColor"" stroke-width=""2"" stroke-linecap=""round""><path stroke-linejoin=""round"" d=""M19.13 10.03L21.86 10.31L21.86 13.69L19.13 13.97L18.44 15.65L20.17 17.77L17.77 20.17L15.65 18.44L13.97 19.13L13.69 21.86L10.31 21.86L10.03 19.13L8.35 18.44L6.23 20.17L3.83 17.77L5.56 15.65L4.87 13.97L2.14 13.69L2.14 10.31L4.87 10.03L5.56 8.35L3.83 6.23L6.23 3.83L8.35 5.56L10.03 4.87L10.31 2.14L13.69 2.14L13.97 4.87L15.65 5.56L17.77 3.83L20.17 6.23L18.44 8.35Z""/><circle cx=""12"" cy=""12"" r=""3.2""/></svg></button></header>
<main id=""list""><p class=""empty"">Loading your projects...</p></main>
<div id=""bubbles""></div>
<div class=""sheet"" id=""sheet""><div class=""box"" id=""box""></div></div>
<script>
const $=s=>document.querySelector(s);
const esc=s=>String(s==null?'':s).replace(/[&<>""']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','""':'&quot;',""'"":'&#39;'}[c]));
const warn=['Unveil','Discard','Take Offline'],go=['Publish','Deploy'];
const P={ Discard:'<path d=""M9 7L4 12l5 5M4 12h11a5 5 0 0 1 0 10h-3""/>', 'Open link':'<path d=""M14 4h6v6M20 4l-9 9M18 14v5a1 1 0 0 1-1 1H5a1 1 0 0 1-1-1V7a1 1 0 0 1 1-1h5""/>',
 Commit:'<path d=""M12 17V5M7 10l5-5 5 5M5 20h14""/>', Publish:'<circle cx=""12"" cy=""12"" r=""9""/><path d=""M3 12h18M12 3c3 3 3 15 0 18M12 3c-3 3-3 15 0 18""/>',
 Deploy:'<circle cx=""12"" cy=""12"" r=""9""/><path d=""M3 12h18M12 3c3 3 3 15 0 18M12 3c-3 3-3 15 0 18""/>', Unveil:'<rect x=""5"" y=""11"" width=""14"" height=""9"" rx=""2""/><path d=""M8 11V7a4 4 0 0 1 7.5-2""/>',
 Run:'<path d=""M8 5l11 7-11 7z""/>', Install:'<path d=""M12 4v12M7 11l5 5 5-5M5 20h14""/>',
 Build:'<path d=""M14.7 6.3a4 4 0 0 0-5.4 5.4L4 17l3 3 5.3-5.3a4 4 0 0 0 5.4-5.4l-2.4 2.4-2.6-.6-.6-2.6z""/>' };
const ICON=v=>'<svg viewBox=""0 0 24 24"" fill=""none"" stroke=""currentColor"" stroke-width=""1.8"" stroke-linecap=""round"" stroke-linejoin=""round"">'+(P[v]||'<path d=""M5 4h14v16H5zM8 8h8M8 12h8M8 16h5""/>')+'</svg>';
const CARET='<svg class=""c"" viewBox=""0 0 10 10"" fill=""none"" stroke=""currentColor"" stroke-width=""1.6""><path d=""M2 3.5l3 3 3-3""/></svg>';
let DATA=null;
// ---------- settings: the app keeps its own, a browser only has the theme ----------
const THEMES=[/*themes*/],VARS=['paper','paper2','line','ink','muted','accent','danger','amber'];
const kept=()=>window.LaunchWickApp&&LaunchWickApp.settings?JSON.parse(LaunchWickApp.settings()):null;
const bright=c=>{const n=parseInt(c.slice(1),16);return((n>>16)*299+(n>>8&255)*587+(n&255)*114)/255000};
function themeName(){const k=kept();try{return(k?k.theme:localStorage.getItem('lw-theme'))||'Default'}catch(e){return'Default'}}
function paint(){
  const t=THEMES.find(x=>x[0]===themeName()),css=document.documentElement.style;
  VARS.forEach((v,i)=>t?css.setProperty('--'+v,t[i+1]):css.removeProperty('--'+v));
  if(t)css.setProperty('--on',bright(t[6])>.5?'#0b0e14':'#ffffff');else css.removeProperty('--on');
  css.colorScheme=t&&bright(t[1])>.5?'light':'dark';
  $('meta[name=theme-color]').content=t?t[1]:'#0e1319';
}
function theme(name){
  const t=THEMES.find(x=>x[0]===name);
  if(kept()){const c={};if(t){c.name=name;VARS.forEach((v,i)=>c[v]=t[i+1]);c.light=bright(t[1])>.5}LaunchWickApp.setTheme(t?JSON.stringify(c):'')}
  else try{localStorage.setItem('lw-theme',name)}catch(e){}
  paint();
}
function settings(){
  const k=kept(),row=(id,label,on,able)=>'<label'+(able?'':' class=""off""')+'><span>'+label+'</span><input type=""checkbox"" id=""'+id+'""'+(on?' checked':'')+(able?'':' disabled')+'></label>';
  let h='<h3>Settings</h3>';
  // The phone looks for changes and waits for a job only while the bubble is on, so the number and the notifications need it
  if(k)h+='<div class=""card"">'+row('sBubble','Bubble over other apps',k.bubble,true)+row('sNumber','Number of projects with changes',k.number&&k.bubble,k.bubble)+row('sNotices','Notifications for changes and finished jobs',k.notices&&k.bubble,k.bubble)+'</div>';
  h+='<div class=""card""><label><span>Theme</span><select id=""sTheme"">'+['Default'].concat(THEMES.map(t=>t[0])).map(n=>'<option'+(n===themeName()?' selected':'')+'>'+esc(n)+'</option>').join('')+'</select></label></div>';
  if(k)h+='<div class=""card""><div><span>'+esc(k.pc||'This PC')+'</span><button id=""sUnpair"">Unpair</button></div></div>';
  sheet(h);
  $('#sTheme').onchange=e=>theme(e.target.value);
  if(!k)return;
  $('#sBubble').onchange=()=>LaunchWickApp.bubble();
  $('#sNumber').onchange=e=>LaunchWickApp.setNumber(e.target.checked);
  $('#sNotices').onchange=e=>LaunchWickApp.setNotices(e.target.checked);
  $('#sUnpair').onclick=()=>LaunchWickApp.unpair();
}
// The app calls this when Android's answer changed a switch
function settingsChanged(){if($('#sBubble')&&$('#sheet').classList.contains('on'))settings()}
paint();
async function load(){
  // The last list shows at once while the PC answers
  if(!DATA){try{const c=JSON.parse(localStorage.getItem('lw-state'));if(c){DATA=c;draw(c)}}catch(e){}}
  $('#reload').style.opacity=.4;
  try{const r=await fetch('/api/state',{cache:'no-store'});if(!r.ok)throw new Error(await r.text());DATA=await r.json();draw(DATA);try{localStorage.setItem('lw-state',JSON.stringify(DATA))}catch(e){}}
  catch(e){if(!DATA)$('#list').innerHTML='<p class=""empty"">'+esc(e.message||'LaunchWick did not answer. Is the PC awake?')+'</p>'}
  $('#reload').style.opacity=1;
}
// The same rows as the panel: a dot and the name, then one button per verb, with a menu when a verb has several targets
function draw(d){
  let h='';
  for(const g of d.groups){
    h+='<h2>'+esc(g.kind)+'</h2>';
    for(const p of g.projects){
      const verbs={};
      // Only the app can show a site that runs on the PC, or install an app on this phone
      for(const a of p.actions)if((!runs(a)||window.LaunchWickApp&&LaunchWickApp.site)&&(a.kind!=='install'||window.LaunchWickApp&&LaunchWickApp.install))(verbs[a.verb]=verbs[a.verb]||[]).push(a);
      const order=Object.keys(verbs).sort((x,y)=>verbs[x][0].rank-verbs[y][0].rank||x.localeCompare(y));
      h+='<div class=""r""><div class=""n""><span class=""dot'+(p.dirty?'':' off')+'""></span>'+esc(p.name)+'</div><div class=""acts"">';
      for(const v of order){
        const list=verbs[v],multi=list.length>1;
        h+='<button aria-label=""'+esc(v)+'"" title=""'+esc(v)+'"" class=""'+(multi?'multi ':'')+(go.includes(v)?'go':warn.includes(v)?'warn':'')+'"" data-p=""'+esc(p.name)+'"" data-v=""'+esc(v)+'"">'+ICON(v)+(multi?CARET:'')+'</button>';
      }
      h+='</div></div>';
    }
  }
  $('#list').innerHTML=h||'<p class=""empty"">No projects on the panel yet.</p>';
}
function runs(a){return a.kind==='run'||a.kind==='run-worker'}
function busy(a){return a.changes&&(a.changes.files>0||a.changes.ahead>0)}
function note(a){if(!a.changes)return'';const c=a.changes,t=[];if(c.files)t.push(c.files+(c.files==1?' file changed':' files changed'));if(c.ahead)t.push(c.ahead+' to push');return t.length?t.join(', '):'Nothing to commit'}
function actionsOf(p,v){for(const g of DATA.groups)for(const x of g.projects)if(x.name===p)return x.actions.filter(a=>!v||a.verb===v);return[]}
// Every sheet folds away with the panel's fold button
function sheet(html){leave();$('#box').innerHTML='<button class=""fold"" aria-label=""Close"" onclick=""hide();if(DATA)load()""><svg viewBox=""0 0 24 24"" fill=""none"" stroke=""currentColor"" stroke-width=""2.2"" stroke-linecap=""round"" stroke-linejoin=""round""><path d=""M5 9l7 7 7-7""/></svg></button>'+html;$('#sheet').classList.add('on')}
function hide(){$('#sheet').classList.remove('on');leave()}
// ---------- what is running: it goes on by itself, the sheet and the bubble only show it ----------
const procs=[];let shown=null;
const FACE={ok:'<path d=""M5 12.5l5 5L19 7""/>',bad:'<path d=""M12 5v9M12 18.5v.5""/>'};
const face=k=>'<svg viewBox=""0 0 24 24"" fill=""none"" stroke=""currentColor"" stroke-width=""2.6"" stroke-linecap=""round"" stroke-linejoin=""round"">'+FACE[k]+'</svg>';
// The thin bar for everything with a percentage. Without a number it only shows that something is going on.
function bar(n){return '<div class=""bar'+(n==null?' some':'')+'"" role=""progressbar"" aria-label=""Progress""><i></i></div>'}
function fill(el,p){if(!el||p.pct==null)return;el.classList.toggle('bad',!!p.done&&!p.ok);el.setAttribute('aria-valuenow',p.pct);el.firstChild.style.width=p.pct+'%'}
function begin(p){procs.push(p);maximize(p);return p}
function maximize(p){
  sheet('<h3>'+esc(p.title)+'</h3><p class=""state"" id=""st""></p>'+(p.pct==null?'':bar(p.pct))+(p.log==null?'':'<pre class=""log"" id=""log""></pre>')+'<div class=""row""><button class=""primary"" id=""op"">Open</button><button id=""cl""></button></div>');
  shown=p;
  $('#cl').onclick=()=>{hide();load()};
  $('#op').onclick=()=>{hide();p.open()};
  update(p);
}
function update(p,change){
  const ended=!p.done&&change&&change.done;
  Object.assign(p,change);
  if(shown===p){
    const st=$('#st'),log=$('#log');
    st.textContent=p.text;st.className='state'+(p.done?p.ok?' ok':' bad':'');
    fill($('#box .bar'),p);
    if(log&&log.textContent!==p.log){log.textContent=p.log;log.scrollTop=log.scrollHeight}
    $('#cl').textContent=p.done?'Close':'Minimize';
    $('#op').style.display=p.open?'':'none';
  }
  bubbles();
  // The dots may have changed
  if(ended&&shown!==p)load();
}
// The sheet goes away: what still runs becomes a bubble, and a result that was seen is gone
function leave(){const p=shown;shown=null;if(p&&p.done)drop(p);bubbles()}
function drop(p){
  procs.splice(procs.indexOf(p),1);if(p.el)p.el.remove();
  if(p.job)jobs(jobs().filter(j=>j.job!==p.job));
  if(p.id&&window.LaunchWickApp&&LaunchWickApp.installSeen)LaunchWickApp.installSeen(p.id);
}
function bubbles(){
  let n=0;
  for(const p of procs){
    if(!p.el){p.el=document.createElement('button');p.el.innerHTML='<em></em><span><b></b>'+bar(p.pct)+'</span>';p.el.onclick=()=>maximize(p);$('#bubbles').append(p.el)}
    const look=p.done?face(p.ok?'ok':'bad'):p.pct<100?p.pct+'%':ICON(p.verb);
    if(p.look!==look)p.el.querySelector('b').innerHTML=p.look=look;
    p.el.className='bub'+(p.done?p.ok?' ok':' bad':'');
    p.el.querySelector('em').textContent=p.title;
    p.el.setAttribute('aria-label',p.title+'. '+p.text);
    fill(p.el.querySelector('.bar'),p);
    p.el.style.display=p===shown?'none':'';
    if(p!==shown)n++;
  }
  // Room under the last project, so a bubble never stays on top of its buttons
  $('#list').style.marginBottom=n?n*66+'px':'';
}
// Jobs on the PC are remembered, so closing the page does not lose them
function jobs(list){
  try{if(list)localStorage.setItem('lw-jobs',JSON.stringify(list));return list||JSON.parse(localStorage.getItem('lw-jobs'))||[]}catch(e){return list||[]}
}
async function watch(p){
  while(!p.done){
    try{
      const r=await fetch('/api/job?id='+p.job,{cache:'no-store'});
      if(r.status===404)update(p,{done:true,ok:false,text:'Your PC no longer has the result. LaunchWick was probably restarted.'});
      else if(!r.ok)throw new Error();
      else{const j=await r.json();update(p,{log:j.log,done:j.done,ok:j.ok,text:!j.done?'Running on your PC...':j.ok?'Done.':'Finished with errors, see the log.'})}
    }catch(e){update(p,{text:'Waiting for your PC...'})}
    if(!p.done)await new Promise(f=>setTimeout(f,1000));
  }
}
// What was started before this page opened, or from the app's other window
function restore(){
  const known=jobs();
  for(const p of procs.filter(p=>p.job&&p.done&&p!==shown&&!known.some(j=>j.job===p.job)))drop(p);
  for(const j of known)if(!procs.some(p=>p.job===j.job)){const p={job:j.job,title:j.title,verb:j.verb,text:'Running on your PC...',log:''};procs.push(p);watch(p)}
  for(const i of installs())if(!procs.some(p=>p.id===i.id)){const p={id:i.id,title:'Install '+i.name,verb:'Install',pct:0,text:''};procs.push(p);follow(p)}
  bubbles();
}
// The app keeps its installs while the page is closed; an older app has no list
function installs(){return window.LaunchWickApp&&LaunchWickApp.installs?JSON.parse(LaunchWickApp.installs()):[]}
async function follow(p){
  while(!p.done){
    const i=installs().find(i=>i.id===p.id);
    if(!i){drop(p);bubbles();return}
    update(p,i.done?{done:true,ok:i.ok,text:i.text}:step(i.percent));
    if(!p.done)await new Promise(f=>setTimeout(f,500));
  }
}
$('#sheet').addEventListener('click',e=>{if(e.target.id==='sheet')hide()});
function grow(t){t.style.height='auto';t.style.height=t.scrollHeight+'px'}
$('#list').addEventListener('click',e=>{
  const b=e.target.closest('button[data-v]');if(!b)return;
  const p=b.dataset.p,v=b.dataset.v,list=actionsOf(p,v);
  if(list.length===1){act(p,list[0]);return}
  sheet('<h3>'+esc(v)+' '+esc(p)+'</h3><div class=""menu"">'+list.map((a,i)=>'<button data-i=""'+i+'""><span class=""dot'+(busy(a)?'':' off')+'""></span>'+esc(a.label)+'<small>'+esc(note(a))+'</small></button>').join('')+'</div>');
  document.querySelectorAll('.menu button').forEach(m=>m.onclick=()=>act(p,list[+m.dataset.i]));
});
async function act(p,x){
  const a=x.id,v=x.verb,k=x.kind;
  if(runs(x)){site(p,a);return}
  if(k==='install'){install(p,x);return}
  if(k==='link'){hide();window.open(x.url,'_blank');return}
  if(k==='commit'||k==='commit-all'){
    sheet('<h3>Commit '+esc(p)+'</h3><p class=""state"">Reading the changes...</p>');
    const r=await fetch('/api/commit?p='+encodeURIComponent(p)+'&a='+a,{cache:'no-store'});
    if(!r.ok){sheet('<h3>Commit '+esc(p)+'</h3><p class=""state bad"">'+esc(await r.text())+'</p>');return}
    const d=await r.json();
    if(!d.repos.length){sheet('<h3>Commit '+esc(p)+'</h3><p class=""state"">Everything is committed and pushed.</p><div class=""row""><button onclick=""hide()"">Close</button></div>');return}
    let h='<h3>Commit '+esc(p)+'</h3>';
    for(const r of d.repos){
      h+='<div class=""repo""><b>'+esc(r.repo)+(r.ahead?' <span class=""state"">'+r.ahead+' to push</span>':'')+'</b>';
      if(r.files.length){h+='<div class=""files"">'+esc(r.files.join('\n'))+'</div><label>Commit message</label><textarea rows=""1"" data-repo=""'+esc(r.repo)+'"">'+esc(r.message||'')+'</textarea>'}
      h+='</div>';
    }
    h+='<div class=""row""><button class=""primary"" id=""cp"">Commit and push</button><button id=""po"">Push only</button></div>';
    sheet(h);
    document.querySelectorAll('textarea').forEach(t=>{grow(t);t.addEventListener('input',()=>grow(t))});
    const send=pushOnly=>{const m={};document.querySelectorAll('textarea').forEach(t=>m[t.dataset.repo]=t.value);run(p,a,'Commit '+p,{messages:m,pushOnly})};
    $('#cp').onclick=()=>send(false);$('#po').onclick=()=>send(true);
    return;
  }
  if(k==='discard'||k==='discard-all'){
    sheet('<h3>Discard changes in '+esc(p)+'</h3><p class=""state"">Reading the changes...</p>');
    const r=await fetch('/api/discard?p='+encodeURIComponent(p)+'&a='+a,{cache:'no-store'});
    if(!r.ok){sheet('<h3>Discard changes in '+esc(p)+'</h3><p class=""state bad"">'+esc(await r.text())+'</p>');return}
    const d=await r.json();
    if(!d.repos.length){sheet('<h3>Discard changes in '+esc(p)+'</h3><p class=""state"">Nothing to discard.</p>');return}
    let changed=0,added=0,lines=[];
    for(const x of d.repos){changed+=x.changed.length;added+=x.added.length;if(d.repos.length>1)lines.push(x.repo);
      for(const f of x.changed)lines.push((d.repos.length>1?'  ':'')+'changed  '+f);for(const f of x.added)lines.push((d.repos.length>1?'  ':'')+'new      '+f)}
    let h='<h3>Discard changes in '+esc(p)+'</h3><p class=""state"">These uncommitted changes go back to the last commit. This cannot be undone.</p><div class=""files"">'+esc(lines.join('\n'))+'</div>';
    if(added)h+='<label class=""tick""><input type=""checkbox"" id=""nw""> Also delete the '+added+(added==1?' new file':' new files')+' git does not track yet</label>';
    h+='<div class=""row""><button class=""danger"" id=""dc"">'+(changed?'Discard '+changed+(changed==1?' change':' changes'):'Discard')+'</button><button id=""cn"">Cancel</button></div>';
    sheet(h);
    const dc=$('#dc'),nw=$('#nw');
    if(!changed&&nw){dc.disabled=true;nw.onchange=()=>dc.disabled=!nw.checked}
    $('#cn').onclick=hide;
    dc.onclick=()=>run(p,a,'Discard '+p,{includeNew:!!(nw&&nw.checked)});
    return;
  }
  const t=x.title||v+' '+p;
  if(!confirm(t+'?'+(v==='Unveil'?'\n\nThe full site becomes public, search engines included.':'')))return;
  run(p,a,t,{});
}
// The LaunchWick app sends this itself: a web view does not pass on what a request carries
const waiting={};
function appReply(id,ok,text){const w=waiting[id];delete waiting[id];if(w)w({ok,text:async()=>text,json:async()=>JSON.parse(text)})}
function post(path,body){
  if(!window.LaunchWickApp)return fetch(path,{method:'POST',headers:{'Content-Type':'application/json'},body});
  return new Promise(done=>{const id=String(Date.now())+Math.random();waiting[id]=done;LaunchWickApp.post(id,path,body)});
}
// Starts the site on the PC and opens it here once it answers. Minimized, it waits for a tap instead.
async function site(p,a){
  const s=begin({title:'Run '+p,verb:'Run',text:'Starting on your PC...',log:''});
  while(!s.done){
    try{
      const r=await post('/api/site',JSON.stringify({p,a}));
      if(!r.ok)throw new Error(await r.text());
      const d=await r.json(),open=()=>LaunchWickApp.site(p,d.port,false);
      if(d.ready&&shown===s){s.done=true;hide();open()}
      else if(d.ready)update(s,{done:true,ok:true,log:d.log,text:'The site is ready.',open});
      else if(d.failed)update(s,{done:true,ok:false,log:d.log,text:'It stopped. The last lines say why.'});
      else update(s,{log:d.log});
    }catch(e){update(s,{done:true,ok:false,text:e.message})}
    if(!s.done)await new Promise(f=>setTimeout(f,1000));
  }
}
// Gets the app from the PC and hands it to Android, which asks first when it has to
async function install(p,x){
  const i=begin(Object.assign({id:String(Date.now())+Math.random(),title:'Install '+x.label,verb:'Install'},step(0)));
  const r=await new Promise(done=>{waiting[i.id]=done;LaunchWickApp.install(i.id,'p='+encodeURIComponent(p)+'&a='+x.id,x.label)});
  update(i,{done:true,ok:r.ok,text:await r.text()});
}
function step(n){return{pct:n,text:n<100?'Getting it from your PC, '+n+'%':'Installing...'}}
// The app calls this with how much has arrived, in percent. It gets one app at a time.
function installStep(n){const i=procs.find(p=>p.id&&!p.done&&p.pct<100);if(i)update(i,step(n))}
async function run(p,a,title,extra){
  const j=begin({title,verb:(actionsOf(p).find(x=>x.id===a)||{}).verb,text:'Running on your PC...',log:''});
  const r=await post('/api/run',JSON.stringify(Object.assign({p,a},extra)));
  if(!r.ok){update(j,{done:true,ok:false,text:await r.text()});return}
  j.job=(await r.json()).job;
  jobs(jobs().concat({job:j.job,title,verb:j.verb}));
  watch(j);
}
$('#reload').onclick=load;load();restore();
$('#gear').onclick=settings;
// Apps from before the settings still have the button
if(window.LaunchWickApp&&LaunchWickApp.bubble&&!LaunchWickApp.settings){$('#bubble').style.display='';$('#bubble').onclick=()=>LaunchWickApp.bubble()}
document.addEventListener('visibilitychange',()=>{if(!document.hidden){paint();load();restore()}});
// Over another app the window is only as high as what it shows
if(window.LaunchWickApp&&LaunchWickApp.floating&&LaunchWickApp.floating()){
  document.body.classList.add('fit');
  const fit=()=>LaunchWickApp.fit(Math.ceil(Math.max(document.body.offsetHeight,$('#sheet').classList.contains('on')?$('#box').scrollHeight+1:0)));
  const size=new ResizeObserver(fit);size.observe(document.body);size.observe($('#box'));
  new MutationObserver(fit).observe($('#sheet'),{attributes:true,childList:true,subtree:true,characterData:true});
}
</script></body></html>";
    }

    // A small QR encoder for the phone address: byte mode, error correction level L, versions 1 to 6
    static class Qr
    {
        static readonly int[] dataWords = { 19, 34, 55, 80, 108, 136 };
        static readonly int[] ecWords = { 7, 10, 15, 20, 26, 18 };
        static readonly int[] blocks = { 1, 1, 1, 1, 1, 2 };

        public static bool[,] Encode(string text)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            int v = 0;
            while (v < 6 && 4 + 8 + bytes.Length * 8 > dataWords[v] * 8) v++;
            if (v == 6) return null;
            int capacity = dataWords[v];

            List<bool> bits = new List<bool>();
            Action<int, int> put = (value, n) => { for (int i = n - 1; i >= 0; i--) bits.Add(((value >> i) & 1) == 1); };
            put(4, 4);
            put(bytes.Length, 8);
            foreach (byte b in bytes) put(b, 8);
            put(0, Math.Min(4, capacity * 8 - bits.Count));
            while (bits.Count % 8 != 0) bits.Add(false);
            byte[] data = new byte[capacity];
            for (int i = 0; i < bits.Count / 8; i++) { int x = 0; for (int j = 0; j < 8; j++) x = (x << 1) | (bits[i * 8 + j] ? 1 : 0); data[i] = (byte)x; }
            for (int i = bits.Count / 8, k = 0; i < capacity; i++, k++) data[i] = (byte)(k % 2 == 0 ? 0xEC : 0x11);

            // Split into blocks, add Reed-Solomon codewords, interleave
            int nb = blocks[v], per = capacity / nb, ec = ecWords[v];
            List<byte[]> dBlocks = new List<byte[]>(), eBlocks = new List<byte[]>();
            for (int b = 0; b < nb; b++)
            {
                byte[] d = new byte[per];
                Array.Copy(data, b * per, d, 0, per);
                dBlocks.Add(d);
                eBlocks.Add(ReedSolomon(d, ec));
            }
            List<byte> all = new List<byte>();
            for (int i = 0; i < per; i++) foreach (byte[] d in dBlocks) all.Add(d[i]);
            for (int i = 0; i < ec; i++) foreach (byte[] e in eBlocks) all.Add(e[i]);

            int version = v + 1, size = 17 + 4 * version;
            bool[,] m = new bool[size, size];
            bool[,] fixedCell = new bool[size, size];
            Action<int, int, bool> set = (r, c, on) => { m[r, c] = on; fixedCell[r, c] = true; };

            foreach (int[] o in new[] { new[] { 0, 0 }, new[] { 0, size - 7 }, new[] { size - 7, 0 } })
                for (int r = -1; r <= 7; r++)
                    for (int c = -1; c <= 7; c++)
                    {
                        int rr = o[0] + r, cc = o[1] + c;
                        if (rr < 0 || cc < 0 || rr >= size || cc >= size) continue;
                        bool on = r >= 0 && r <= 6 && c >= 0 && c <= 6 && (r == 0 || r == 6 || c == 0 || c == 6 || (r >= 2 && r <= 4 && c >= 2 && c <= 4));
                        set(rr, cc, on);
                    }
            for (int i = 8; i < size - 8; i++) { set(6, i, i % 2 == 0); set(i, 6, i % 2 == 0); }
            if (version >= 2)
            {
                int p = size - 7;
                for (int r = -2; r <= 2; r++)
                    for (int c = -2; c <= 2; c++)
                        set(p + r, p + c, Math.Max(Math.Abs(r), Math.Abs(c)) != 1);
            }
            set(size - 8, 8, true);
            // Reserve the format areas; they are written last
            for (int i = 0; i < 9; i++) { if (!fixedCell[8, i]) set(8, i, false); if (!fixedCell[i, 8]) set(i, 8, false); }
            for (int i = 0; i < 8; i++) { set(8, size - 1 - i, false); if (!fixedCell[size - 1 - i, 8]) set(size - 1 - i, 8, false); }

            // Data in the zigzag order, with mask 0
            int bit = 0, total = all.Count * 8;
            bool up = true;
            for (int col = size - 1; col > 0; col -= 2)
            {
                if (col == 6) col--;
                for (int k = 0; k < size; k++)
                {
                    int r = up ? size - 1 - k : k;
                    for (int dc = 0; dc < 2; dc++)
                    {
                        int c = col - dc;
                        if (fixedCell[r, c]) continue;
                        bool on = bit < total && ((all[bit / 8] >> (7 - bit % 8)) & 1) == 1;
                        bit++;
                        m[r, c] = on ^ ((r + c) % 2 == 0);
                    }
                }
                up = !up;
            }

            // Format information: level L (01), mask 0
            int fmt = 1 << 3;
            int rem = fmt << 10;
            for (int i = 14; i >= 10; i--) if (((rem >> i) & 1) == 1) rem ^= 0x537 << (i - 10);
            int f = ((fmt << 10) | rem) ^ 0x5412;
            Func<int, bool> fb = i => ((f >> i) & 1) == 1;
            for (int i = 0; i <= 5; i++) m[8, i] = fb(14 - i);
            m[8, 7] = fb(8); m[8, 8] = fb(7); m[7, 8] = fb(6);
            for (int i = 9; i <= 14; i++) m[14 - i, 8] = fb(14 - i);
            for (int i = 0; i <= 7; i++) m[size - 1 - i, 8] = fb(14 - i);
            for (int i = 8; i <= 14; i++) m[8, size - 15 + i] = fb(14 - i);
            return m;
        }

        static byte[] ReedSolomon(byte[] data, int n)
        {
            int[] exp = new int[512], log = new int[256];
            int x = 1;
            for (int i = 0; i < 255; i++) { exp[i] = x; log[x] = i; x <<= 1; if (x >= 256) x ^= 0x11D; }
            for (int i = 255; i < 512; i++) exp[i] = exp[i - 255];
            int[] gen = { 1 };
            for (int i = 0; i < n; i++)
            {
                int[] next = new int[gen.Length + 1];
                for (int j = 0; j < gen.Length; j++)
                {
                    next[j] ^= gen[j];
                    if (gen[j] != 0) next[j + 1] ^= exp[log[gen[j]] + i];
                }
                gen = next;
            }
            int[] r = new int[n];
            foreach (byte d in data)
            {
                int factor = d ^ r[0];
                Array.Copy(r, 1, r, 0, n - 1);
                r[n - 1] = 0;
                if (factor != 0) for (int j = 0; j < n; j++) r[j] ^= exp[log[gen[j + 1]] + log[factor]];
            }
            return r.Select(b => (byte)b).ToArray();
        }

        // The code as a picture, with the quiet zone around it
        // Whole pixels per module, as large as fits the box, so the camera sees sharp squares
        public static Bitmap Picture(string text, int box, Color dark, Color light)
        {
            bool[,] m = Encode(text);
            if (m == null) return null;
            int n = m.GetLength(0), q = 4, scale = Math.Max(1, box / (n + 2 * q));
            Bitmap b = new Bitmap((n + 2 * q) * scale, (n + 2 * q) * scale);
            using (Graphics g = Graphics.FromImage(b))
            using (SolidBrush ink = new SolidBrush(dark))
            {
                g.Clear(light);
                for (int r = 0; r < n; r++) for (int c = 0; c < n; c++) if (m[r, c]) g.FillRectangle(ink, (c + q) * scale, (r + q) * scale, scale, scale);
            }
            return b;
        }
    }

    static class Startup
    {
        const string key = "Software\\Microsoft\\Windows\\CurrentVersion\\Run";

        public static bool IsOn()
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(key)) return k != null && k.GetValue(Program.Name) != null;
        }

        public static void Set(bool on) { Set(on, Application.ExecutablePath); }

        public static void Set(bool on, string exe)
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(key, true))
            {
                if (k == null) return;
                if (on) k.SetValue(Program.Name, "\"" + exe + "\"");
                else k.DeleteValue(Program.Name, false);
            }
        }
    }
}
