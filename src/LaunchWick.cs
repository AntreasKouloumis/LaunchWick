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

            if (args.Contains("--uninstall")) { Installer.Uninstall(); return; }

            // Run from anywhere but its install folder, the exe installs or updates itself
            if (!Installer.IsInstalledCopy && !args.Contains("--portable"))
            {
                State s = State.Load();
                Look.Load(s.Theme);
                UI.Tips = new ToolTip();
                string exeDir = Path.GetDirectoryName(Application.ExecutablePath);
                string suggested = s.Root ?? (Path.GetFileName(exeDir) == Name ? Path.GetDirectoryName(exeDir) : exeDir);
                InstallDialog d = new InstallDialog(suggested, Installer.IsInstalled);
                if (d.ShowDialog() != DialogResult.OK) return;
                try { Installer.Install(d.Root, d.StartWithWindows); }
                catch (Exception e) { MessageBox.Show("LaunchWick was not installed: " + e.Message, Name); return; }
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
            string iconFamily = "Segoe MDL2 Assets";
            using (InstalledFontCollection fonts = new InstalledFontCollection())
                if (fonts.Families.Any(f => f.Name == "Segoe Fluent Icons")) iconFamily = "Segoe Fluent Icons";

            Body = new Font("Segoe UI", 9f);
            Bold = new Font("Segoe UI Semibold", 9f);
            Small = new Font("Segoe UI Semibold", 8f);
            Icon = new Font(iconFamily, 9f);
            IconSmall = new Font(iconFamily, 7f);
            IconMark = new Font(iconFamily, 11f);
            Dot = new Font("Segoe UI", 8f);
        }

        public static int S(int px) { return (int)Math.Round(px * Scale); }

        // The height of a one-line text box, which dropdowns and text buttons match
        static int inputHeight;
        public static int InputHeight
        {
            get
            {
                if (inputHeight == 0)
                    using (TextBox t = new TextBox { Font = Body, BorderStyle = BorderStyle.FixedSingle }) inputHeight = Math.Max(t.PreferredHeight, new ComboBox { Font = Body }.PreferredHeight);
                return inputHeight;
            }
        }
        public static Padding P(int l, int t, int r, int b) { return new Padding(S(l), S(t), S(r), S(b)); }
    }

    static class Glyph
    {
        public const string Reload = "\uE72C", Settings = "\uE713", Down = "\uE70D", Up = "\uE70E", Close = "\uE8BB",
            Remove = "\uE711", Caret = "\uE96E", Mark = "\uEC4A", Script = "\uE756";

        static readonly Dictionary<string, string> verbs = new Dictionary<string, string>
        {
            { "Open", "\uE7FC" },         // game controller
            { "Open app", "\uE8EA" },     // phone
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
            { "Build", "\uE90F" },        // wrench
        };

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
            Button b = new Button();
            b.Text = text;
            b.Font = Look.Body;
            b.ForeColor = primary ? Look.Paper : Look.Ink;
            b.BackColor = primary ? Look.Accent : Look.Paper2;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderColor = primary ? Look.Accent : Look.Line;
            b.FlatAppearance.MouseOverBackColor = primary ? ControlPaint.Light(Look.Accent, 0.2f) : Look.Line;
            b.AutoSize = true;
            b.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            // As tall as the text boxes and dropdowns next to it
            b.MinimumSize = new Size(0, Look.InputHeight);
            b.MaximumSize = new Size(0, Look.InputHeight);
            b.Padding = Look.P(12, 0, 12, 0);
            b.Margin = Look.P(0, 0, 6, 0);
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

        public static void Style(ComboBox c, int width)
        {
            c.DropDownStyle = ComboBoxStyle.DropDownList;
            c.FlatStyle = FlatStyle.Flat;
            c.BackColor = Look.Paper2;
            c.ForeColor = Look.Ink;
            c.Width = Look.S(width);
            c.IntegralHeight = false;
        }

        public static void Say(IWin32Window owner, string text)
        {
            MessageBox.Show(owner, text, Program.Name);
        }
    }

    // ---------- brand ----------

    static class Brand
    {
        public const string Version = "0.3.6";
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
            if (MessageBox.Show("Remove LaunchWick from this PC? Your bats and projects stay where they are.", Program.Name, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            bool settings = MessageBox.Show("Also delete LaunchWick's settings (sections, theme, position)?", Program.Name, MessageBoxButtons.YesNo) == DialogResult.Yes;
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
            FlowLayoutPanel top = UI.Strip(FlowDirection.LeftToRight);
            Emblem flame = new Emblem(true, 40);
            flame.Margin = Look.P(0, 0, 12, 0);
            FlowLayoutPanel words = UI.Strip(FlowDirection.TopDown);
            Label name = UI.Text("LaunchWick " + Brand.Version, new Font("Segoe UI Semibold", 13f), Look.Ink);
            Label line = UI.Text("One panel that ships every project", Look.Body, Look.Muted);
            words.Controls.AddRange(new Control[] { name, line });
            top.Controls.AddRange(new Control[] { flame, words });
            Body.Controls.Add(top);

            Body.Controls.Add(Heading("Projects folder", false));
            FlowLayoutPanel row = UI.Strip(FlowDirection.LeftToRight);
            folder = new TextBox { Text = suggestedRoot, Width = Look.S(300), BorderStyle = BorderStyle.FixedSingle, BackColor = Look.Paper2, ForeColor = Look.Ink, Margin = Look.P(0, 2, 6, 0) };
            Button browse = UI.TextButton("Change", false);
            browse.Click += (s, e) =>
            {
                using (FolderBrowserDialog f = new FolderBrowserDialog { SelectedPath = folder.Text, Description = "The folder that holds your project folders" })
                    if (f.ShowDialog(this) == DialogResult.OK) folder.Text = f.SelectedPath;
            };
            row.Controls.AddRange(new Control[] { folder, browse });
            Body.Controls.Add(row);

            startup = new CheckBox { Text = "Start with Windows", AutoSize = true, ForeColor = Look.Ink, Checked = true, Margin = Look.P(0, 12, 0, 0) };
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
        public int? Left, Bottom;
        public bool Collapsed;
        public List<string> Projects;
        public string Root;
        // The phone remote: off until you turn it on, with your Cloudflare Access team and app
        public bool Remote;
        public string RemoteTeam = "", RemoteAud = "", RemoteUrl = "";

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
                if (d.TryGetValue("left", out v) && v != null) s.Left = Convert.ToInt32(v);
                if (d.TryGetValue("bottom", out v) && v != null) s.Bottom = Convert.ToInt32(v);
                if (d.TryGetValue("collapsed", out v) && v is bool) s.Collapsed = (bool)v;
                if (d.TryGetValue("root", out v) && v is string) s.Root = (string)v;
                if (d.TryGetValue("remote", out v) && v is bool) s.Remote = (bool)v;
                if (d.TryGetValue("remoteTeam", out v) && v is string) s.RemoteTeam = (string)v;
                if (d.TryGetValue("remoteAud", out v) && v is string) s.RemoteAud = (string)v;
                if (d.TryGetValue("remoteUrl", out v) && v is string) s.RemoteUrl = (string)v;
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
                d["left"] = Left;
                d["bottom"] = Bottom;
                d["collapsed"] = Collapsed;
                d["projects"] = Projects;
                if (Root != null) d["root"] = Root;
                d["remote"] = Remote;
                d["remoteTeam"] = RemoteTeam;
                d["remoteAud"] = RemoteAud;
                d["remoteUrl"] = RemoteUrl;
                File.WriteAllText(file, new JavaScriptSerializer().Serialize(d));
            }
            catch { }
        }
    }

    // ---------- projects ----------

    class ActionItem
    {
        public string Verb, Label, Path, Builtin, Repo;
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
            { "Suites", "A folder of several repos: open, commit and discard each one, or all at once." },
            { "Websites", "A site with a worker: open its link, run, commit, discard, publish, set access and unveil." },
            { "Games", "A Unity or Unreal project: open it in its engine, commit and discard." },
            { "Apps", "An Android, iOS, Flutter or React Native app: open it in Android Studio, run, commit and discard." },
            { "Web apps", "A Cloudflare worker: open its link, run, deploy and take offline." },
            { "Other", "Any git repo: commit and discard, and run if it has a dev script." },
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
        static readonly string[] verbOrder = { "Open link", "Open", "Run", "Build", "Commit", "Discard", "Publish", "Deploy", "Access", "Set", "Take", "Unveil" };

        public static IEnumerable<string> Folders()
        {
            return Directory.GetDirectories(Root).Select(p => System.IO.Path.GetFileName(p))
                .Where(n => !n.StartsWith(".") && !n.StartsWith("_")).OrderBy(n => n, StringComparer.OrdinalIgnoreCase);
        }

        public static bool IsRepo(string folder) { return Directory.Exists(System.IO.Path.Combine(folder, ".git")) || File.Exists(System.IO.Path.Combine(folder, ".git")); }

        public static int VerbRank(string verb)
        {
            for (int i = 0; i < verbOrder.Length; i++) if (verb.StartsWith(verbOrder[i])) return i;
            return 100;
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
                Match m = Regex.Match(name, "^(Set Password|Take Offline|Run|Build|Commit|Discard|Publish|Unveil|Deploy|Open)(?: (.+))?$");
                if (name.StartsWith("Commit All ")) bats.Add(new ActionItem { Verb = "Commit", Label = "All repos, one after another", Path = f });
                else if (m.Success) bats.Add(new ActionItem { Verb = m.Groups[1].Value, Label = m.Groups[2].Success ? m.Groups[2].Value : project, Path = f });
                else bats.Add(new ActionItem { Verb = name, Label = name, Path = f });
            }

            // The actions every project of this kind gets, where the folder supports them
            List<ActionItem> list = new List<ActionItem>();
            kind = kind ?? Kinds.Detect(folder) ?? "Other";
            bool repo = IsRepo(folder);
            List<string> repos = Repos(folder);
            string worker = WorkerName(folder);

            foreach (string g in Games(folder))
                list.Add(new ActionItem { Verb = "Open", Label = System.IO.Path.GetFileName(g) + " (" + Engine(g) + ")", Builtin = "open", Repo = g });
            if (HasDevScript(folder)) list.Add(new ActionItem { Verb = "Run", Label = project, Builtin = "run", Repo = folder });
            foreach (string r in repos)
            {
                string label = repo ? project : System.IO.Path.GetFileName(r);
                list.Add(new ActionItem { Verb = "Commit", Label = label, Builtin = "commit", Repo = r });
                list.Add(new ActionItem { Verb = "Discard", Label = label, Builtin = "discard", Repo = r });
            }
            if (repos.Count > 1)
            {
                list.Add(new ActionItem { Verb = "Commit", Label = "All repos with changes", Builtin = "commit-all", Repo = folder });
                list.Add(new ActionItem { Verb = "Discard", Label = "All repos with changes", Builtin = "discard-all", Repo = folder });
            }
            if (kind == "Websites" && repo)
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
                string android = AndroidProject(folder);
                if (android != null) list.Add(new ActionItem { Verb = "Open app", Label = project + " (Android Studio)", Builtin = "studio", Repo = android });
                if (type == "Flutter") list.Add(new ActionItem { Verb = "Run", Label = project, Builtin = "flutter", Repo = folder });
                else if (type == "React Native" && HasScript(folder, "start") && !HasDevScript(folder)) list.Add(new ActionItem { Verb = "Run", Label = project, Builtin = "npm-start", Repo = folder });
            }
            if (kind == "Web apps" && worker != null)
            {
                list.Add(new ActionItem { Verb = "Deploy", Label = project, Builtin = "deploy", Repo = folder });
                list.Add(new ActionItem { Verb = "Take Offline", Label = project, Builtin = "offline", Repo = folder });
            }

            // Your bats add to these; where one does the same job as a built-in action, the built-in one shows
            HashSet<string> builtIn = new HashSet<string>(list.Select(a => a.Verb));
            if (builtIn.Contains("Access")) builtIn.Add("Set Password");
            list.AddRange(bats.Where(b => !builtIn.Contains(b.Verb)));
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
            if (has("build.gradle") || has("build.gradle.kts") || has("settings.gradle") || has("settings.gradle.kts")) return "Android";
            try
            {
                if (Directory.GetDirectories(folder, "*.xcodeproj").Length > 0 || Directory.GetDirectories(folder, "*.xcworkspace").Length > 0) return "iOS";
            }
            catch { }
            return null;
        }

        // The folder Android Studio should open: the app itself, or its android folder in Flutter and React Native
        public static string AndroidProject(string folder)
        {
            string type = AppType(folder);
            if (type == "Android") return folder;
            if (type == "Flutter" || type == "React Native")
            {
                string android = System.IO.Path.Combine(folder, "android");
                return Directory.Exists(android) ? android : null;
            }
            return null;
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
            foreach (string r in Repos(System.IO.Path.Combine(Root, project)))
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
            string ahead = Git(repo, "rev-list --count @{u}..HEAD");
            int n;
            if (ahead != null && int.TryParse(ahead.Trim(), out n)) c.Ahead = n;
            return c;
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

        public static string TempFile(string text)
        {
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "message-" + DateTime.Now.Ticks + ".txt");
            File.WriteAllText(path, text, new UTF8Encoding(false));
            return path;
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
        public static string Find(string version)
        {
            if (version == null) return null;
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
            foreach (string r in roots)
            {
                string exe = Path.Combine(r, version, "Editor", "Unity.exe");
                if (File.Exists(exe)) return exe;
            }
            return null;
        }

        public static string Hub()
        {
            string exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Unity Hub", "Unity Hub.exe");
            return File.Exists(exe) ? exe : null;
        }
    }

    // ---------- small dialogs ----------

    class Dialog : Form
    {
        public FlowLayoutPanel Body;

        public Dialog(string title)
        {
            Text = title;
            FormBorderStyle = FormBorderStyle.FixedToolWindow;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            ShowInTaskbar = false;
            BackColor = Look.Paper;
            ForeColor = Look.Ink;
            Font = Look.Body;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = Look.P(0, 0, 20, 20);
            // A dialog gets its own tooltips. Sharing the panel's ties them to this window,
            // and every tooltip on the panel stopped working once the dialog closed.
            ToolTip outer = UI.Tips;
            UI.Tips = new ToolTip { ShowAlways = true, InitialDelay = 300, ReshowDelay = 100 };
            FormClosed += (s, e) => { ToolTip mine = UI.Tips; UI.Tips = outer; if (mine != outer) mine.Dispose(); };
            Body = UI.Strip(FlowDirection.TopDown);
            Body.Location = new Point(Look.S(20), Look.S(16));
            Controls.Add(Body);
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
            row.Margin = Look.P(0, 18, 0, 0);
            row.Controls.AddRange(buttons);
            return row;
        }
    }

    // Suggests a commit message from the changed files, naming the things that changed:
    // "Update docs and toolkit page, add drift report". The same rules as Commit Message.bat.
    static class CommitSuggestion
    {
        static readonly string[] known = { "OpusGrade", "LudoGrade", "MasonMark", "DailyCarry", "LaunchWick", "RibbonFeed", "HitchHunt", "JuicePack",
            "WaterCrack", "SteadyHead", "Rogueliter", "Incrementalist", "Vivarist", "Cupball", "Kulusulu", "Forebough", "Innerkin", "Antreas", "Kouloumis",
            "Echo", "Unity", "Astro", "README", "UPM", "XR", "VR", "AR", "UI", "UX", "API", "SDK", "JSON", "CSS", "HTML", "URL", "WIP", "JUnit", "CI",
            "GitHub", "UniTask", "TextMeshPro", "EditMode", "PlayMode", "OpenXR", "iOS" };

        static readonly Dictionary<string, string> nouns = new Dictionary<string, string>
        {
            { "pages", "page" }, { "projects", "project" }, { "posts", "post" }, { "scenes", "scene" }, { "prefabs", "prefab" },
            { "materials", "material" }, { "layouts", "layout" }, { "components", "component" }, { "shaders", "shader" }, { "tests", "test" },
        };

        class Change { public string Repo, Path, Kind; }

        // The suggestion for the uncommitted files of these repos, or "" when nothing changed
        public static string For(IEnumerable<string> repos)
        {
            List<Change> files = new List<Change>();
            foreach (string r in repos)
            {
                string status = Projects.Git(r, "status --porcelain=v1 -uall") ?? "";
                foreach (string raw in status.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string line = raw.TrimEnd(new[] { '\r' });
                    if (line.Length < 4) continue;
                    string code = line.Substring(0, 2), path = line.Substring(3).Trim(new[] { '"' });
                    int arrow = path.IndexOf(" -> ", StringComparison.Ordinal);
                    if (arrow >= 0) path = path.Substring(arrow + 4);
                    string kind = code.Contains("?") || code.Contains("A") ? "added" : code.Contains("D") ? "removed" : code.Contains("R") ? "renamed" : "changed";
                    files.Add(new Change { Repo = r, Path = path, Kind = kind });
                }
            }
            if (files.Count == 0) return "";

            // Unity .meta files follow their assets; leave them out unless they are all that changed
            List<Change> named = files.Where(f => !f.Path.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)).ToList();
            if (named.Count == 0) named = files;

            List<string> clauses = new List<string>();
            foreach (KeyValuePair<string, string> verb in new[] {
                new KeyValuePair<string, string>("changed", "update"), new KeyValuePair<string, string>("added", "add"),
                new KeyValuePair<string, string>("renamed", "rename"), new KeyValuePair<string, string>("removed", "remove") })
            {
                List<Change> group = named.Where(f => f.Kind == verb.Key).ToList();
                if (group.Count > 0) clauses.Add(verb.Value + " " + JoinNames(group));
            }
            string text = string.Join(", ", clauses);
            text = char.ToUpper(text[0]) + text.Substring(1);
            return text.Length > 100 ? text.Substring(0, 97) + "..." : text;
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
            string parent = Parent(path), noun;
            if (parent.Length > 0 && nouns.TryGetValue(Leaf(parent).ToLowerInvariant(), out noun) && !Regex.IsMatch(label, "\\b" + noun + "$")) label += " " + noun;
            return label;
        }

        static readonly string[] notNames = { "if", "for", "foreach", "while", "switch", "catch", "return", "new", "function", "using", "lock", "typeof", "sizeof", "nameof", "else" };

        // The functions, methods and classes an edit touched: the ones git names at the top of each changed block,
        // and any defined in added or removed lines. Null when the file type gives git nothing to name.
        static string Members(Change f)
        {
            string diff = Projects.Git(f.Repo, "diff -U0 HEAD -- \"" + f.Path + "\"");
            if (string.IsNullOrEmpty(diff)) return null;
            List<string> found = new List<string>();
            Action<string> add = n => { if (!string.IsNullOrEmpty(n) && !notNames.Contains(n) && !found.Contains(n)) found.Add(n); };
            Regex definition = new Regex("(?:function\\s+|class\\s+|interface\\s+|struct\\s+|enum\\s+|def\\s+)([A-Za-z_$][\\w$]*)|(?:public|private|protected|internal|static)[\\w\\s<>\\[\\],.?]*?\\s([A-Za-z_]\\w*)\\s*\\(|(?:const|let|var)\\s+([A-Za-z_$][\\w$]*)\\s*=\\s*(?:async\\s*)?(?:function|\\()");
            // Per changed block: the names defined in its lines; when it defines none, the function git names in its header
            string header = null;
            bool defined = false;
            Action closeBlock = () => { if (!defined && header != null) add(header); header = null; defined = false; };
            foreach (string raw in diff.Split(new[] { '\n' }))
            {
                string line = raw.TrimEnd(new[] { '\r' });
                if (line.StartsWith("@@"))
                {
                    closeBlock();
                    int end = line.IndexOf("@@", 2, StringComparison.Ordinal);
                    string text = end > 0 ? line.Substring(end + 2) : "";
                    Match m = definition.Match(text);
                    if (m.Success) header = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value;
                    else
                    {
                        // A header like "renderTree(data) {": the last name before a bracket
                        MatchCollection calls = Regex.Matches(text, "([A-Za-z_$][\\w$]*)\\s*\\(");
                        if (calls.Count > 0) header = calls[calls.Count - 1].Groups[1].Value;
                    }
                    continue;
                }
                if ((line.StartsWith("+") || line.StartsWith("-")) && !line.StartsWith("+++") && !line.StartsWith("---"))
                {
                    Match m = definition.Match(line.Substring(1));
                    if (m.Success) { add(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value); defined = true; }
                }
            }
            closeBlock();
            if (found.Count == 0) return null;
            return found.Count > 3 ? string.Join(", ", found.Take(3)) + " and " + (found.Count - 3) + " more" : string.Join(", ", found);
        }

        static string JoinList(List<string> names, int max)
        {
            if (names.Count > max) names = names.Take(max).Concat(new[] { (names.Count - max) + " more" }).ToList();
            if (names.Count == 1) return names[0];
            return string.Join(", ", names.Take(names.Count - 1)) + " and " + names[names.Count - 1];
        }

        static string JoinNames(List<Change> items)
        {
            // One or two changed files: name the functions and classes the edit touched, from git's own diff
            if (items.Count <= 2 && items.All(f => f.Kind == "changed"))
                return JoinList(items.Select(f => { string m = Members(f); return m == null ? Label(f.Path) : Leaf(f.Path) + " (" + m + ")"; }).Distinct().ToList(), 2);
            List<string> names = items.Select(f => Label(f.Path)).Distinct().ToList();
            if (names.Count <= 3) return JoinList(names, 3);
            // Many files: name the folders they sit in instead ("drift, rules, window and tests")
            names = items.Select(f =>
            {
                string label = Label(f.Path);
                if (label == "docs" || label == "package version") return label;
                string folder = Folder(f.Path);
                return folder.Length > 0 ? folder : label;
            }).Distinct().ToList();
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
            TextBox box = new TextBox { Text = text, Width = Look.S(420), Multiline = true, WordWrap = true, BorderStyle = BorderStyle.FixedSingle, BackColor = Look.Paper2, ForeColor = Look.Ink };
            box.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; enter(); } };
            EventHandler grow = (s, e) => box.Height = Fit(box.Text, box.Font, box.Width - Look.S(8));
            box.TextChanged += grow;
            grow(null, null);
            MessageField f = new MessageField { Control = box };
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
            box.FontFamily = new System.Windows.Media.FontFamily("Segoe UI");
            box.FontSize = 12;
            box.Background = Brush(Look.Paper2);
            box.Foreground = Brush(Look.Ink);
            box.CaretBrush = Brush(Look.Ink);
            box.SelectionBrush = Brush(Look.Accent);
            box.BorderBrush = Brush(Look.Line);
            box.BorderThickness = new System.Windows.Thickness(1);
            box.Padding = new System.Windows.Thickness(2, 2, 2, 2);
            box.TextWrapping = System.Windows.TextWrapping.Wrap;
            box.VerticalContentAlignment = System.Windows.VerticalAlignment.Top;
            box.KeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Enter) { e.Handled = true; enter(); } };

            System.Windows.Forms.Integration.ElementHost host = new System.Windows.Forms.Integration.ElementHost();
            host.Size = new Size(Look.S(420), Math.Max(Look.InputHeight, Look.S(26)));
            host.BackColor = Look.Paper2;
            host.Child = box;
            // The box grows a line at a time, so a long suggestion is visible at once
            Font measure = new Font("Segoe UI", 9f);
            Action grow = () => host.Height = Math.Max(Look.InputHeight, Fit(box.Text, measure, host.Width - Look.S(12)));
            box.TextChanged += (s, e) => grow();
            host.Disposed += (s, e) => measure.Dispose();
            grow();

            MessageField f = new MessageField { Control = host };
            f.Get = () => box.Text;
            f.Set = t => box.Text = t;
            f.Focus = () => { host.Focus(); box.Focus(); box.SelectAll(); };
            return f;
#endif
        }

        // The height that shows the whole text wrapped at this width, up to six lines
        static int Fit(string text, Font font, int width)
        {
            int line = TextRenderer.MeasureText("Ag", font).Height;
            Size size = TextRenderer.MeasureText(string.IsNullOrEmpty(text) ? "Ag" : text, font, new Size(Math.Max(10, width), int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl);
            int lines = Math.Max(1, Math.Min(6, (size.Height + line - 1) / line));
            return lines * line + Look.S(8);
        }

#if !NO_WPF
        static System.Windows.Media.SolidColorBrush Brush(Color c)
        {
            return new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(c.R, c.G, c.B));
        }
#endif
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
                    Label h = UI.Text(Path.GetFileName(r) + (c.Ahead > 0 ? "   " + c.Ahead + " to push" : ""), Look.Body, Look.Ink);
                    h.Margin = Look.P(0, sections.Controls.Count == 0 ? 0 : 18, 0, 6);
                    sections.Controls.Add(h);
                }
                if (lines.Length > 0)
                {
                    TextBox list = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, WordWrap = false, BorderStyle = BorderStyle.FixedSingle, BackColor = Look.Paper2, ForeColor = Look.Ink, Width = Look.S(420), Height = Look.S(Math.Min(suite ? 110 : 200, 24 + lines.Length * 15)) };
                    list.Text = string.Join("\r\n", lines.Select(l => Kind(l) + l.Substring(Math.Min(3, l.Length))));
                    list.TabStop = false;
                    list.Margin = Look.P(0, 0, 0, 8);
                    sections.Controls.Add(list);
                    list.Select(0, 0);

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

        static string Kind(string porcelain)
        {
            if (porcelain.StartsWith("??")) return "new       ";
            string xy = porcelain.Length >= 2 ? porcelain.Substring(0, 2) : porcelain;
            if (xy.Contains("D")) return "deleted   ";
            if (xy.Contains("R")) return "renamed   ";
            return "changed   ";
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

            TextBox files = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.FixedSingle, BackColor = Look.Paper2, ForeColor = Look.Ink, Width = Look.S(420), Height = Look.S(150) };
            List<string> lines = new List<string>();
            foreach (KeyValuePair<string, string[]> kv in dirty)
            {
                if (dirty.Count > 1) lines.Add(Path.GetFileName(kv.Key));
                foreach (string l in kv.Value) lines.Add((dirty.Count > 1 ? "  " : "") + (l.StartsWith("??") ? "new      " : "changed  ") + l.Substring(Math.Min(3, l.Length)));
            }
            files.Text = string.Join("\r\n", lines);
            files.TabStop = false;
            files.Select(0, 0);
            Body.Controls.Add(files);

            if (added > 0)
            {
                includeNew = new CheckBox { Text = "Also delete the " + added + (added == 1 ? " new file" : " new files") + " git does not track yet", AutoSize = true, ForeColor = Look.Ink, Margin = Look.P(0, 10, 0, 0) };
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
            codeBox.Width = Look.S(110);
            codeBox.BorderStyle = BorderStyle.FixedSingle;
            codeBox.BackColor = Look.Paper2;
            codeBox.ForeColor = Look.Ink;
            codeBox.Margin = Look.P(6, 1, 0, 0);
            codeBox.TextChanged += (s, e) => { if (codeBox.Text.Length > 0) code.Checked = true; };
            codeRow.Controls.AddRange(new Control[] { code, codeBox });
            Body.Controls.Add(codeRow);

            open = Radio("Everyone, and the code page goes away");
            closed = Radio("No one, not even with a code");
            Body.Controls.Add(open);
            Body.Controls.Add(closed);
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
            RadioButton r = new RadioButton();
            r.Text = text;
            r.AutoSize = true;
            r.ForeColor = Look.Ink;
            r.Margin = Look.P(0, 3, 0, 3);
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
        FileSystemWatcher watcher, repoWatcher;
        DateTime lastDots = DateTime.MinValue;
        int headings;

        static readonly Dictionary<string, string> verbTip = new Dictionary<string, string>
        {
            { "Open", "Open {0} in its engine" },
            { "Open app", "Open {0} in Android Studio" },
            { "Discard", "Discard uncommitted changes in {0}" },
            { "Run", "Run {0} locally" },
            { "Build", "Build {0}" },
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
        // Folded size shared by the OpusGrade desktop apps: mark, name, unfold and close come to about 190, rounded up to 200
        const int FoldedWidth = 200, FoldedHeight = 32;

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

            // Edits in the working tree are picked up every 30 seconds and whenever the panel gets focus
            dotTimer = new System.Windows.Forms.Timer { Interval = 30000 };
            dotTimer.Tick += (s, e) => RefreshDots();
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

                // A folder that becomes a git repo, or stops being one, gets or loses Commit and Discard on its own
                repoWatcher = new FileSystemWatcher(Projects.Root, ".git") { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.DirectoryName | NotifyFilters.FileName, EnableRaisingEvents = true };
                repoWatcher.Created += changed;
                repoWatcher.Deleted += changed;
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
                if (Location != before) state.Corner = "Free";
                SaveState();
            };
            foreach (Control c in new Control[] { header, left, right, mark, title }) c.MouseDown += drag;

            ContextMenuStrip menu = UI.Menu();
            menu.Items.Add("Open projects folder", null, (s, e) => Process.Start("explorer.exe", "\"" + Projects.Root + "\""));
            menu.Items.Add("Settings", null, (s, e) => ShowSettings());
            foreach (Control c in new Control[] { header, left, mark, title }) c.ContextMenuStrip = menu;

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
            header.MinimumSize = new Size(state.Collapsed ? Look.S(FoldedWidth - pad[0] - pad[2]) : 0, 0);
            grid.Visible = !state.Collapsed;
            stack.PerformLayout();
            Size size = stack.PreferredSize;
            int width = size.Width + Look.S(pad[0] + pad[2]);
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

        // In a corner the panel snaps back after every change; dragged anywhere else it keeps its bottom edge
        void SnapCorner()
        {
            if (state.Corner == "Free") return;
            Rectangle area = Screen.FromRectangle(Bounds).WorkingArea;
            int m = Look.S(16);
            Left = state.Corner.EndsWith("Left") ? area.Left + m : area.Right - Width - m;
            Top = state.Corner.StartsWith("Top") ? area.Top + m : area.Bottom - Height - m;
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
            int left = area.Left + Look.S(16), bottom = area.Bottom - Look.S(16);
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
        }

        void SaveState()
        {
            state.Left = Left;
            state.Bottom = Bottom;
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
                    b = UI.IconButton(Glyph.For(verb), verb == "Open link" ? "Open " + items[0].Repo
                        : verb == "Open" ? "Open " + project + " in " + Projects.Engine(items[0].Repo)
                        : verbTip.TryGetValue(verb, out tip) ? string.Format(tip, project) : verb + " " + project);
                    ActionItem only = items[0];
                    b.Click += (s, e) => Run(project, only);
                }
                else
                {
                    // Several actions with one verb: the icon opens a list, single repos first and "all" last
                    b = UI.IconButton(Glyph.For(verb) + Glyph.Caret, verb == "Commit" ? "Commit and push one " + project + " repo, or all of them"
                        : verb == "Discard" ? "Discard changes in one " + project + " repo, or all of them"
                        : verb == "Open" ? "Open one of the " + project + " projects in its engine" : verb + ", choose one");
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
                Dictionary<string, List<string>> repos = names.ToDictionary(n => n, n => Projects.Repos(Path.Combine(Projects.Root, n)));
                List<string> all = repos.Values.SelectMany(r => r).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                System.Collections.Concurrent.ConcurrentDictionary<string, Changes> perRepo = new System.Collections.Concurrent.ConcurrentDictionary<string, Changes>(StringComparer.OrdinalIgnoreCase);
                Parallel.ForEach(all, new ParallelOptions { MaxDegreeOfParallelism = 4 }, r => perRepo[r] = Projects.RepoChanges(r));
                return Tuple.Create(repos, new Dictionary<string, Changes>(perRepo, StringComparer.OrdinalIgnoreCase));
            }).ContinueWith(t =>
            {
                if (IsDisposed || t.IsFaulted || generation != dotsGeneration) return;
                projectRepos.Clear();
                foreach (KeyValuePair<string, List<string>> kv in t.Result.Item1) projectRepos[kv.Key] = kv.Value;
                repoChanges = t.Result.Item2;
                foreach (string n in projectRepos.Keys) PaintDot(n);
                WatchRepos();
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        // A project's dot from its repos' latest results
        void PaintDot(string project)
        {
            Label dot;
            List<string> repos;
            if (!dots.TryGetValue(project, out dot) || dot.IsDisposed || !projectRepos.TryGetValue(project, out repos)) return;
            if (repos.Count == 0) { dot.ForeColor = Look.Paper; UI.Tips.SetToolTip(dot, "Not a git repo"); return; }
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
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        // ---------- actions ----------

        void Run(string project, ActionItem a)
        {
            try
            {
                if (a.Builtin == null)
                {
                    Process.Start(new ProcessStartInfo(a.Path) { WorkingDirectory = Path.GetDirectoryName(a.Path), UseShellExecute = true });
                    return;
                }
                switch (a.Builtin)
                {
                    case "commit":
                    {
                        CommitDialog d = new CommitDialog(Path.GetFileName(a.Repo), new List<string> { a.Repo });
                        if (d.ShowDialog(this) != DialogResult.OK) return;
                        Scripts.Open("Commit " + Path.GetFileName(a.Repo), Scripts.CommitBlock(a.Repo, d.MessageFor(a.Repo)));
                        break;
                    }
                    case "commit-all":
                    {
                        List<string> repos = Projects.Repos(a.Repo);
                        CommitDialog d = new CommitDialog(project + ", all repos", repos);
                        if (d.ShowDialog(this) != DialogResult.OK) return;
                        StringBuilder body = new StringBuilder();
                        foreach (string r in repos)
                        {
                            string status = Projects.Git(r, "status --porcelain");
                            bool dirty = !string.IsNullOrEmpty(status);
                            string ahead = Projects.Git(r, "rev-list --count @{u}..HEAD");
                            bool unpushed = ahead != null && ahead.Trim() != "0";
                            if (dirty || unpushed) body.Append(Scripts.CommitBlock(r, dirty ? d.MessageFor(r) : null));
                        }
                        if (body.Length == 0) { UI.Say(this, "Every " + project + " repo is committed and pushed."); return; }
                        Scripts.Open("Commit " + project, body.ToString());
                        break;
                    }
                    case "run":
                        Scripts.Open(project, "cd /d \"" + a.Repo + "\"\r\necho Checking packages...\r\ncall npm install --no-fund --no-audit\r\ncall npm run dev -- --open");
                        break;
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
                        Discard(project + ", all repos", Projects.Repos(a.Repo));
                        break;
                    case "publish":
                        Scripts.Open("Publish " + project, Scripts.Publish(a.Repo));
                        break;
                    case "unveil":
                        if (MessageBox.Show(this, "Unveil " + project + "? Everything on develop goes live on main, and the full site becomes public for everyone, search engines included.", Program.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
                        Scripts.Open("Unveil " + project, Scripts.Unveil(a.Repo));
                        break;
                    case "offline":
                        if (MessageBox.Show(this, "Take " + project + " offline? This deletes its Cloudflare worker and its address. Deploy brings it back.", Program.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
                        Scripts.Open("Take " + project + " offline", "cd /d \"" + a.Repo + "\"\r\ncall npx wrangler@latest delete " + Projects.WorkerName(a.Repo));
                        break;
                }
            }
            catch (Exception e)
            {
                UI.Say(this, a.Verb + " " + project + " did not start: " + e.Message);
            }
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
            string editor = UnityEditors.Find(version);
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
                if (!t.Result && MessageBox.Show(this, project + " does not answer at " + url + ".\n\nIts worker is probably offline or not deployed yet: Deploy puts it online.\n\nOpen the address anyway?", Program.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }, TaskScheduler.FromCurrentSynchronizationContext());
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
            Dialog dlg = new Dialog(Program.Name + " settings");
            FlowLayoutPanel body = dlg.Body;
            TableLayoutPanel columns = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Margin = Padding.Empty };
            FlowLayoutPanel leftCol = UI.Strip(FlowDirection.TopDown);
            FlowLayoutPanel rightCol = UI.Strip(FlowDirection.TopDown);
            leftCol.Margin = Look.P(0, 0, 28, 0);
            columns.Controls.Add(leftCol, 0, 0);
            columns.Controls.Add(rightCol, 1, 0);
            body.Controls.Add(columns);

            Func<string, bool, Label> heading = (text, first) =>
            {
                Label h = UI.Text(text, Look.Small, Look.Muted);
                h.Margin = Look.P(0, first ? 0 : 16, 0, 6);
                return h;
            };

            // Left: theme, position, sections, Windows
            leftCol.Controls.Add(heading("Theme", true));
            ComboBox themeBox = new ComboBox();
            UI.Style(themeBox, 240);
            foreach (string[] t in Look.Themes) themeBox.Items.Add(t[0]);
            themeBox.SelectedItem = Look.Themes.Any(t => t[0] == state.Theme) ? state.Theme : Look.Themes[0][0];
            leftCol.Controls.Add(themeBox);

            leftCol.Controls.Add(heading("Position", false));
            string[] cornerKeys = { "BottomLeft", "BottomRight", "TopLeft", "TopRight", "Free" };
            string[] cornerNames = { "Bottom left corner", "Bottom right corner", "Top left corner", "Top right corner", "Free" };
            ComboBox cornerBox = new ComboBox();
            UI.Style(cornerBox, 240);
            cornerBox.Items.AddRange(cornerNames);
            cornerBox.SelectedIndex = Math.Max(0, Array.IndexOf(cornerKeys, state.Corner));
            leftCol.Controls.Add(cornerBox);

            leftCol.Controls.Add(heading("Sections, top to bottom", false));
            // The sections are the project kinds LaunchWick knows; only their order is yours
            List<Section> secs = state.Categories.Select(c => new Section { Old = c, Name = c }).ToList();
            FlowLayoutPanel secRow = UI.Strip(FlowDirection.LeftToRight);
            ListBox secList = new ListBox { Width = Look.S(196), Height = Look.S(96), BorderStyle = BorderStyle.None, BackColor = Look.Paper2, ForeColor = Look.Ink, Margin = Look.P(0, 0, 8, 0) };
            FlowLayoutPanel secTools = UI.Strip(FlowDirection.TopDown);
            Button secUp = UI.IconButton(Glyph.Up, "Move the section up");
            Button secDown = UI.IconButton(Glyph.Down, "Move the section down");
            foreach (Button b in new[] { secUp, secDown }) { b.Margin = Look.P(0, 0, 0, 4); b.BackColor = Look.Paper2; }
            secTools.Controls.AddRange(new Control[] { secUp, secDown });
            secRow.Controls.AddRange(new Control[] { secList, secTools });
            leftCol.Controls.Add(secRow);

            Label kindInfo = UI.Text("", Look.Body, Look.Muted);
            kindInfo.AutoSize = false;
            kindInfo.Size = new Size(Look.S(240), Look.S(36));
            kindInfo.Margin = Look.P(0, 6, 0, 0);
            leftCol.Controls.Add(kindInfo);

            leftCol.Controls.Add(heading("Projects folder", false));
            FlowLayoutPanel rootRow = UI.Strip(FlowDirection.LeftToRight);
            string newRoot = Projects.Root;
            Label rootLabel = UI.Text(Projects.Root, Look.Body, Look.Ink);
            rootLabel.AutoSize = false;
            rootLabel.AutoEllipsis = true;
            rootLabel.Size = new Size(Look.S(170), Look.S(22));
            rootLabel.TextAlign = ContentAlignment.MiddleLeft;
            UI.Tips.SetToolTip(rootLabel, Projects.Root);
            Button rootChange = UI.TextButton("Change", false);
            rootChange.Click += (s, e) =>
            {
                using (FolderBrowserDialog f = new FolderBrowserDialog { SelectedPath = newRoot, Description = "The folder that holds your project folders" })
                    if (f.ShowDialog(dlg) == DialogResult.OK) { newRoot = f.SelectedPath; rootLabel.Text = newRoot; UI.Tips.SetToolTip(rootLabel, newRoot); }
            };
            rootRow.Controls.AddRange(new Control[] { rootLabel, rootChange });
            leftCol.Controls.Add(rootRow);

            leftCol.Controls.Add(heading("Windows", false));
            CheckBox startup = new CheckBox { Text = "Start with Windows", AutoSize = true, ForeColor = Look.Ink, Checked = Startup.IsOn() };
            leftCol.Controls.Add(startup);

            // The phone remote answers only through Cloudflare Access; both values come from its Zero Trust dashboard
            leftCol.Controls.Add(heading("Phone remote", false));
            CheckBox remote = new CheckBox { Text = "Serve the phone remote on localhost:" + Remote.Port, AutoSize = true, ForeColor = Look.Ink, Checked = state.Remote };
            leftCol.Controls.Add(remote);
            Label remoteStatus = UI.Text(Remote.Status, Look.Small, Remote.Status.StartsWith("Listening") ? Look.Accent : Look.Muted);
            remoteStatus.MaximumSize = new Size(Look.S(240), 0);
            remoteStatus.Margin = Look.P(0, 4, 0, 0);
            leftCol.Controls.Add(remoteStatus);
            Label teamLabel = UI.Text("Team domain, like name.cloudflareaccess.com", Look.Small, Look.Muted);
            teamLabel.Margin = Look.P(0, 8, 0, 4);
            TextBox teamBox = new TextBox { Text = state.RemoteTeam, Width = Look.S(240), BorderStyle = BorderStyle.FixedSingle, BackColor = Look.Paper2, ForeColor = Look.Ink };
            Label audLabel = UI.Text("Application Audience (AUD) tag", Look.Small, Look.Muted);
            audLabel.Margin = Look.P(0, 8, 0, 4);
            TextBox audBox = new TextBox { Text = state.RemoteAud, Width = Look.S(240), BorderStyle = BorderStyle.FixedSingle, BackColor = Look.Paper2, ForeColor = Look.Ink };
            leftCol.Controls.AddRange(new Control[] { teamLabel, teamBox, audLabel, audBox });

            // The address the phone opens, and a code to scan it with the camera
            Label urlLabel = UI.Text("Phone address, like launchwick.yoursite.com", Look.Small, Look.Muted);
            urlLabel.Margin = Look.P(0, 8, 0, 4);
            TextBox urlBox = new TextBox { Text = state.RemoteUrl, Width = Look.S(240), BorderStyle = BorderStyle.FixedSingle, BackColor = Look.Paper2, ForeColor = Look.Ink };
            PictureBox code = new PictureBox { SizeMode = PictureBoxSizeMode.CenterImage, Size = new Size(Look.S(132), Look.S(132)), Margin = Look.P(0, 10, 0, 0), BackColor = Color.White };
            Action showCode = () =>
            {
                string url = PhoneUrl(urlBox.Text);
                Image old = code.Image;
                code.Image = url.Length == 0 ? null : Qr.Picture(url, Look.S(132), Color.Black, Color.White);
                code.Visible = code.Image != null;
                UI.Tips.SetToolTip(code, url);
                if (old != null) old.Dispose();
            };
            urlBox.TextChanged += (s, e) => showCode();
            showCode();
            leftCol.Controls.AddRange(new Control[] { urlLabel, urlBox, code });

            // Right: every folder with a section dropdown
            rightCol.Controls.Add(heading("Projects and their kind", true));
            System.Windows.Forms.Panel scroll = new System.Windows.Forms.Panel { AutoScroll = true, Margin = Padding.Empty };
            TableLayoutPanel table = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Margin = Padding.Empty, Location = Point.Empty };
            Dictionary<string, ComboBox> choices = new Dictionary<string, ComboBox>();
            List<string> folders = Projects.Folders().ToList();
            for (int r = 0; r < folders.Count; r++)
            {
                string f = folders[r];
                Label label = UI.Text(f, Look.Body, Look.Ink);
                label.Margin = Look.P(0, 6, 16, 0);
                ComboBox pick = new ComboBox();
                UI.Style(pick, 120);
                pick.Margin = Look.P(0, 2, 0, 2);
                string now = CategoryOf(f);
                pick.Tag = now == null ? null : secs.FirstOrDefault(x => x.Old == now);
                string guess = Kinds.Detect(Path.Combine(Projects.Root, f));
                UI.Tips.SetToolTip(label, guess == null ? "LaunchWick has no actions for this folder yet" : "Looks like: " + guess);
                ComboBox self = pick;
                pick.SelectionChangeCommitted += (s, e) => { self.Tag = self.SelectedIndex <= 0 ? null : secs[self.SelectedIndex - 1]; };
                choices[f] = pick;
                table.Controls.Add(label, 0, r);
                table.Controls.Add(pick, 1, r);
            }
            scroll.Controls.Add(table);
            table.PerformLayout();
            scroll.Size = new Size(table.PreferredSize.Width + SystemInformation.VerticalScrollBarWidth, Math.Min(table.PreferredSize.Height, Look.S(380)));
            rightCol.Controls.Add(scroll);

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

            Button save = UI.TextButton("Save", true);
            save.DialogResult = DialogResult.OK;
            Button cancel = UI.TextButton("Cancel", false);
            cancel.DialogResult = DialogResult.Cancel;
            // Footer: who made it on the left, the buttons on the right
            TableLayoutPanel footer = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill, Margin = Look.P(0, 22, 0, 0) };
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

            state.Corner = cornerKeys[Math.Max(0, cornerBox.SelectedIndex)];
            bool rootChanged = !string.Equals(newRoot, Projects.Root, StringComparison.OrdinalIgnoreCase);
            if (rootChanged) state.Root = newRoot;
            if (startup.Checked != Startup.IsOn()) Startup.Set(startup.Checked);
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

        // The actions a phone can run; opening editors and running dev servers need the PC
        static readonly string[] builtins = { "commit", "commit-all", "discard", "discard-all", "publish", "unveil", "deploy", "link" };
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
                    Route(stream, method, path, body);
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

        static void Send(NetworkStream s, int code, string type, string text) { Send(s, code, type, Encoding.UTF8.GetBytes(text)); }

        static void Send(NetworkStream s, int code, string type, byte[] data)
        {
            string status = code == 200 ? "OK" : code == 403 ? "Forbidden" : code == 404 ? "Not Found" : "Bad Request";
            string head = "HTTP/1.1 " + code + " " + status + "\r\nContent-Type: " + type + "\r\nContent-Length: " + data.Length +
                "\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nConnection: close\r\n\r\n";
            byte[] h = Encoding.ASCII.GetBytes(head);
            s.Write(h, 0, h.Length);
            s.Write(data, 0, data.Length);
        }

        static void Json(NetworkStream s, object o) { Send(s, 200, "application/json; charset=utf-8", new JavaScriptSerializer().Serialize(o)); }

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

        static void Route(NetworkStream s, string method, string path, string body)
        {
            string bare = path.Split('?')[0];
            Dictionary<string, string> q = Query(path);
            if (method == "GET" && (bare == "/" || bare == "/index.html")) { Send(s, 200, "text/html; charset=utf-8", Page.Html); return; }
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
                Json(s, new Dictionary<string, object> { { "job", Start(a.Verb + " " + project, script) } });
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
                    if (Allowed(actions[j])) acts.Add(new Dictionary<string, object> { { "id", j.ToString() }, { "verb", actions[j].Verb }, { "label", actions[j].Label }, { "kind", actions[j].Builtin ?? "bat" }, { "rank", Projects.VerbRank(actions[j].Verb) }, { "changes", ChangesOf(actions[j]) }, { "url", actions[j].Builtin == "link" ? actions[j].Repo : null } });
                bool dirty = Projects.Repos(Path.Combine(Projects.Root, p)).Any(r => { Changes c = ChangesFor(r); return c.Files > 0 || c.Ahead > 0; });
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
            List<string> repos = a.Builtin.EndsWith("-all") ? Projects.Repos(a.Repo) : new List<string> { a.Repo };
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
            List<string> repos = a.Builtin == "commit-all" ? Projects.Repos(a.Repo) : new List<string> { a.Repo };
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
            foreach (string r in a.Builtin == "discard-all" ? Projects.Repos(a.Repo) : new List<string> { a.Repo })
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
            foreach (string r in a.Builtin == "discard-all" ? Projects.Repos(a.Repo) : new List<string> { a.Repo })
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
                    foreach (string r in Projects.Repos(a.Repo))
                    {
                        Changes c = Projects.RepoChanges(r);
                        if (c.Files > 0 || c.Ahead > 0) b.Append(Scripts.CommitBlock(r, c.Files > 0 ? message(r) : null));
                    }
                    return b.Length == 0 ? "echo Every repo is committed and pushed." : b.ToString();
                }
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
                lock (job) { job.Ok = p.ExitCode == 0; job.Done = true; }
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

        public const string Html = @"<!DOCTYPE html><html lang=""en""><head><meta charset=""utf-8"">
<meta name=""viewport"" content=""width=device-width,initial-scale=1,viewport-fit=cover"">
<meta name=""theme-color"" content=""#0e1319""><meta name=""apple-mobile-web-app-capable"" content=""yes"">
<link rel=""manifest"" href=""/manifest.json""><link rel=""apple-touch-icon"" href=""/icon.png?v=0.3.5""><link rel=""icon"" type=""image/png"" href=""/mark.png?v=0.3.5""><title>LaunchWick</title>
<style>
:root{--paper:#0e1319;--paper2:#161d25;--line:#26303b;--ink:#e4eaf0;--muted:#8592a0;--accent:#53d2c7;--amber:#f0b44c;--danger:#e8735e}
*{box-sizing:border-box}body{margin:0;background:var(--paper);color:var(--ink);font:16px/1.4 'Segoe UI',system-ui,sans-serif;padding:env(safe-area-inset-top) 0 calc(env(safe-area-inset-bottom) + 24px)}
header{display:flex;align-items:center;gap:10px;padding:18px 18px 6px}header h1{font-size:20px;margin:0;flex:1}
header svg{width:22px;height:22px}
header .mark{width:24px;height:24px}button{font:inherit;color:inherit;cursor:pointer}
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
.row .primary{background:var(--accent);border-color:var(--accent);color:#08201d;font-weight:600}
pre.log{background:var(--paper2);border:1px solid var(--line);border-radius:10px;padding:10px;font:12.5px/1.5 Consolas,monospace;white-space:pre-wrap;word-break:break-word;max-height:55vh;overflow:auto}
.state{color:var(--muted);margin:0 0 10px}.state.ok{color:var(--accent)}.state.bad{color:var(--danger)}
.empty{color:var(--muted);margin:30px 18px}
</style></head><body>
<header style=""padding:12px 18px 6px""><img class=""mark"" src=""/mark.png?v=0.3.5"" alt=""""><h1>LaunchWick</h1><button class=""ghost"" id=""reload"" aria-label=""Refresh"" style=""border:0;padding:6px""><svg viewBox=""0 0 24 24"" fill=""none"" stroke=""#8592a0"" stroke-width=""2"" stroke-linecap=""round""><path d=""M20 12a8 8 0 1 1-2.3-5.7M20 4v5h-5""/></svg></button></header>
<main id=""list""><p class=""empty"">Loading your projects...</p></main>
<div class=""sheet"" id=""sheet""><div class=""box"" id=""box""></div></div>
<script>
const $=s=>document.querySelector(s);
const esc=s=>String(s==null?'':s).replace(/[&<>""']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','""':'&quot;',""'"":'&#39;'}[c]));
const warn=['Unveil','Discard','Take Offline'],go=['Publish','Deploy'];
const P={ Discard:'<path d=""M9 7L4 12l5 5M4 12h11a5 5 0 0 1 0 10h-3""/>', 'Open link':'<path d=""M14 4h6v6M20 4l-9 9M18 14v5a1 1 0 0 1-1 1H5a1 1 0 0 1-1-1V7a1 1 0 0 1 1-1h5""/>',
 Commit:'<path d=""M12 17V5M7 10l5-5 5 5M5 20h14""/>', Publish:'<circle cx=""12"" cy=""12"" r=""9""/><path d=""M3 12h18M12 3c3 3 3 15 0 18M12 3c-3 3-3 15 0 18""/>',
 Deploy:'<circle cx=""12"" cy=""12"" r=""9""/><path d=""M3 12h18M12 3c3 3 3 15 0 18M12 3c-3 3-3 15 0 18""/>', Unveil:'<rect x=""5"" y=""11"" width=""14"" height=""9"" rx=""2""/><path d=""M8 11V7a4 4 0 0 1 7.5-2""/>',
 Build:'<path d=""M14.7 6.3a4 4 0 0 0-5.4 5.4L4 17l3 3 5.3-5.3a4 4 0 0 0 5.4-5.4l-2.4 2.4-2.6-.6-.6-2.6z""/>' };
const ICON=v=>'<svg viewBox=""0 0 24 24"" fill=""none"" stroke=""currentColor"" stroke-width=""1.8"" stroke-linecap=""round"" stroke-linejoin=""round"">'+(P[v]||'<path d=""M5 4h14v16H5zM8 8h8M8 12h8M8 16h5""/>')+'</svg>';
const CARET='<svg class=""c"" viewBox=""0 0 10 10"" fill=""none"" stroke=""currentColor"" stroke-width=""1.6""><path d=""M2 3.5l3 3 3-3""/></svg>';
let DATA=null;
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
      for(const a of p.actions)(verbs[a.verb]=verbs[a.verb]||[]).push(a);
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
function busy(a){return a.changes&&(a.changes.files>0||a.changes.ahead>0)}
function note(a){if(!a.changes)return'';const c=a.changes,t=[];if(c.files)t.push(c.files+(c.files==1?' file changed':' files changed'));if(c.ahead)t.push(c.ahead+' to push');return t.length?t.join(', '):'Nothing to commit'}
function actionsOf(p,v){for(const g of DATA.groups)for(const x of g.projects)if(x.name===p)return x.actions.filter(a=>a.verb===v);return[]}
// Every sheet folds away with the panel's fold button
function sheet(html){$('#box').innerHTML='<button class=""fold"" aria-label=""Close"" onclick=""hide();if(DATA)load()""><svg viewBox=""0 0 24 24"" fill=""none"" stroke=""currentColor"" stroke-width=""2.2"" stroke-linecap=""round"" stroke-linejoin=""round""><path d=""M5 15l7-7 7 7""/></svg></button>'+html;$('#sheet').classList.add('on')}
function hide(){$('#sheet').classList.remove('on')}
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
  if(!confirm(v+' '+p+'?'+(v==='Unveil'?'\n\nThe full site becomes public, search engines included.':'')))return;
  run(p,a,v+' '+p,{});
}
async function run(p,a,title,extra){
  sheet('<h3>'+esc(title)+'</h3><p class=""state"" id=""st"">Running on your PC...</p><pre class=""log"" id=""log""></pre><div class=""row""><button id=""cl"">Close</button></div>');
  $('#cl').onclick=()=>{hide();load()};
  const r=await fetch('/api/run',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(Object.assign({p,a},extra))});
  if(!r.ok){$('#st').className='state bad';$('#st').textContent=await r.text();return}
  const id=(await r.json()).job;
  const poll=async()=>{
    const j=await (await fetch('/api/job?id='+id,{cache:'no-store'})).json();
    const l=$('#log');if(!l)return;l.textContent=j.log;l.scrollTop=l.scrollHeight;
    if(j.done){$('#st').className='state '+(j.ok?'ok':'bad');$('#st').textContent=j.ok?'Done.':'Finished with errors, see the log.';return}
    setTimeout(poll,1000);
  };
  poll();
}
$('#reload').onclick=load;load();
document.addEventListener('visibilitychange',()=>{if(!document.hidden)load()});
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
