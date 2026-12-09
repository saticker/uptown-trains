// The tray app: two NotifyIcons, a right-click menu and a pop-up board.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace UptownTrains
{
    /// <summary>Settings kept as key=value lines in %APPDATA%\UptownTrains\settings.txt.</summary>
    sealed class Settings
    {
        public string Style = "screen";
        public bool ShowSixth = true, ShowSeventh = true;

        static string PathName => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "UptownTrains", "settings.txt");

        public static Settings Load()
        {
            var s = new Settings();
            try
            {
                foreach (var line in File.ReadAllLines(PathName))
                {
                    int eq = line.IndexOf('=');
                    if (eq < 0) continue;
                    string k = line.Substring(0, eq).Trim(), v = line.Substring(eq + 1).Trim();
                    if (k == "style") s.Style = v == "led" ? "led" : "screen";
                    else if (k == "show_sixth") s.ShowSixth = v != "false";
                    else if (k == "show_seventh") s.ShowSeventh = v != "false";
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            if (!s.ShowSixth && !s.ShowSeventh) s.ShowSixth = s.ShowSeventh = true;
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(PathName));
                File.WriteAllLines(PathName, new[]
                {
                    "style=" + Style,
                    "show_sixth=" + (ShowSixth ? "true" : "false"),
                    "show_seventh=" + (ShowSeventh ? "true" : "false"),
                });
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    static class Autostart
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "UptownTrains";

        public static bool Enabled
        {
            get
            {
                try
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                        return k?.GetValue(Name) != null;
                }
                catch (Exception) { return false; }
            }
            set
            {
                try
                {
                    using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                    {
                        if (value) k.SetValue(Name, "\"" + Application.ExecutablePath + "\"");
                        else k.DeleteValue(Name, false);
                    }
                }
                catch (Exception) { }
            }
        }
    }

    /// <summary>Borderless pop-up that shows the board image; closes when it loses focus.</summary>
    sealed class Popup : Form
    {
        Bitmap image;
        RectangleF openLink;
        public event Action OpenBoard;

        public Popup()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            KeyPreview = true;
            BackColor = Color.Black;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Deactivate += (s, e) => Close();
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };
            MouseMove += (s, e) => Cursor = openLink.Contains(e.Location) ? Cursors.Hand : Cursors.Default;
            MouseClick += (s, e) => { if (openLink.Contains(e.Location)) { OpenBoard?.Invoke(); Close(); } };
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x80;     // WS_EX_TOOLWINDOW: keep out of Alt+Tab
                cp.ClassStyle |= 0x20000; // CS_DROPSHADOW
                return cp;
            }
        }

        public void SetImage(Bitmap bmp, RectangleF link)
        {
            var old = image;
            image = bmp;
            openLink = link;
            var wa = Screen.PrimaryScreen.WorkingArea;
            int margin = (int)Math.Round(12 * TrayApp.Scale);
            Bounds = new Rectangle(wa.Right - bmp.Width - margin, wa.Bottom - bmp.Height - margin, bmp.Width, bmp.Height);
            Invalidate();
            old?.Dispose();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (image != null) e.Graphics.DrawImageUnscaled(image, 0, 0);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) image?.Dispose();
            base.Dispose(disposing);
        }
    }

    sealed class TrayApp : ApplicationContext
    {
        public const string BoardUrl = "https://saticker.github.io/uptown-trains/";
        public static float Scale = 1f;

        readonly Settings settings = Settings.Load();
        readonly NotifyIcon icon6, icon7;
        readonly ContextMenuStrip menu = new ContextMenuStrip();
        readonly Control ui = new Control();           // marshals background results to the UI thread
        readonly Timer tick = new Timer { Interval = 5000 };
        readonly Timer refresh = new Timer { Interval = 30000 };
        readonly Dictionary<NotifyIcon, string> iconSig = new Dictionary<NotifyIcon, string>();
        ToolStripMenuItem styleScreen, styleLed, show6, show7, autostart;
        Board data;
        string error;
        bool fetching;
        Popup popup;
        DateTime popupClosedAt = DateTime.MinValue;

        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr handle);

        public TrayApp()
        {
            ui.CreateControl();
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) Scale = Math.Max(1f, g.DpiX / 96f);
            BuildMenu();
            icon6 = MakeIcon();
            icon7 = MakeIcon();
            UpdateViews();
            tick.Tick += (s, e) => UpdateViews();
            refresh.Tick += (s, e) => Fetch();
            tick.Start();
            refresh.Start();
            Fetch();
        }

        NotifyIcon MakeIcon()
        {
            var n = new NotifyIcon { ContextMenuStrip = menu, Text = "Uptown trains" };
            n.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) TogglePopup(); };
            return n;
        }

        void BuildMenu()
        {
            menu.Items.Add("Open full board", null, (s, e) => OpenBoard());
            menu.Items.Add("Refresh now", null, (s, e) => Fetch());
            menu.Items.Add(new ToolStripSeparator());
            var style = new ToolStripMenuItem("Pop-up style");
            styleScreen = new ToolStripMenuItem("Screen", null, (s, e) => SetStyle("screen"));
            styleLed = new ToolStripMenuItem("LED", null, (s, e) => SetStyle("led"));
            style.DropDownItems.AddRange(new ToolStripItem[] { styleScreen, styleLed });
            menu.Items.Add(style);
            show6 = new ToolStripMenuItem("Show 6 Av icon", null, (s, e) => { settings.ShowSixth = !settings.ShowSixth; settings.Save(); UpdateViews(); });
            show7 = new ToolStripMenuItem("Show 7 Av icon", null, (s, e) => { settings.ShowSeventh = !settings.ShowSeventh; settings.Save(); UpdateViews(); });
            autostart = new ToolStripMenuItem("Start with Windows", null, (s, e) => Autostart.Enabled = !Autostart.Enabled);
            menu.Items.AddRange(new ToolStripItem[] { show6, show7, autostart, new ToolStripSeparator() });
            menu.Items.Add("Quit", null, (s, e) => Quit());
            menu.Opening += (s, e) =>
            {
                styleScreen.Checked = settings.Style != "led";
                styleLed.Checked = settings.Style == "led";
                show6.Checked = settings.ShowSixth;
                show7.Checked = settings.ShowSeventh;
                show6.Enabled = !settings.ShowSixth || settings.ShowSeventh; // never hide both icons
                show7.Enabled = !settings.ShowSeventh || settings.ShowSixth;
                autostart.Checked = Autostart.Enabled;
            };
        }

        void SetStyle(string style)
        {
            settings.Style = style;
            settings.Save();
            UpdateViews();
        }

        static void OpenBoard()
        {
            try { Process.Start(new ProcessStartInfo(BoardUrl) { UseShellExecute = true }); }
            catch (Exception) { }
        }

        // ------------------------------------------------------------ data

        void Fetch()
        {
            if (fetching) return;
            fetching = true;
            Task.Run(() =>
            {
                Board b = null;
                string err = null;
                try { b = Gtfs.Load(); }
                catch (Exception e) { err = e.Message; }
                ui.BeginInvoke((Action)(() =>
                {
                    fetching = false;
                    if (b != null) { data = b; error = null; }
                    else error = err ?? "error";
                    UpdateViews();
                }));
            });
        }

        string Status()
        {
            if (error != null) return "Couldn't update";
            if (data == null) return "Loading…";
            int age = (int)(Gtfs.Now() - data.FetchedAt);
            return age < 5 ? "Updated just now" : "Updated " + age + " s ago";
        }

        string Tooltip()
        {
            if (data == null) return error != null ? "Uptown trains: couldn't update" : "Uptown trains: loading…";
            double now = Gtfs.Now();
            string Line(string name, List<Train> trains)
            {
                var up = Render.Upcoming(trains, now);
                if (up.Count == 0) return name + ": no trains";
                var parts = new List<string>();
                foreach (var t in up)
                {
                    int m = Render.Minutes(t.Time, now);
                    parts.Add(t.RouteId + " " + (m == 0 ? "now" : m.ToString()));
                }
                return name + ": " + string.Join(", ", parts) + " min";
            }
            string tip = Line("6 Av", data.Sixth) + "\n" + Line("7 Av", data.Seventh);
            return tip.Length > 63 ? tip.Substring(0, 63) : tip; // NotifyIcon limit on .NET Framework
        }

        void SetIcon(NotifyIcon n, List<Train> trains, bool sixth, bool visible, string tip)
        {
            var up = Render.Upcoming(trains, Gtfs.Now(), 1);
            Color bg, fg;
            string text;
            if (up.Count > 0)
            {
                (bg, fg) = Render.RouteColours(up[0].RouteId);
                text = Render.Minutes(up[0].Time, Gtfs.Now()).ToString();
            }
            else
            {
                (bg, fg) = data == null ? (Render.Grey, Color.White) : sixth ? (Render.Orange, Color.White) : (Render.Yellow, Color.Black);
                text = "–";
            }
            string sig = bg.ToArgb() + "|" + text;
            if (!iconSig.TryGetValue(n, out var old) || old != sig) // redraw only when it changes
            {
                iconSig[n] = sig;
                int size = SystemInformation.SmallIconSize.Width;
                using (var bmp = Render.TrayIcon(bg, fg, text, size))
                {
                    var previous = n.Icon;
                    n.Icon = Icon.FromHandle(bmp.GetHicon());
                    if (previous != null) { DestroyIcon(previous.Handle); previous.Dispose(); }
                }
            }
            if (n.Text != tip) n.Text = tip;
            if (n.Visible != visible) n.Visible = visible;
        }

        void UpdateViews()
        {
            string tip = Tooltip();
            SetIcon(icon6, data?.Sixth, true, settings.ShowSixth, tip);
            SetIcon(icon7, data?.Seventh, false, settings.ShowSeventh, tip);
            if (popup != null && !popup.IsDisposed) DrawPopup();
        }

        // ------------------------------------------------------------ pop-up

        void TogglePopup()
        {
            if (popup != null && !popup.IsDisposed) { popup.Close(); return; }
            // Clicking the icon also takes focus from an open pop-up, which closes it; don't reopen straight away.
            if ((DateTime.UtcNow - popupClosedAt).TotalMilliseconds < 400) return;
            popup = new Popup();
            popup.OpenBoard += OpenBoard;
            popup.FormClosed += (s, e) => { popupClosedAt = DateTime.UtcNow; popup.Dispose(); popup = null; };
            DrawPopup();
            popup.Show();
            popup.Activate();
        }

        void DrawPopup()
        {
            var bmp = Render.DrawBoard(data, settings.Style == "led", Status(), Gtfs.Now(), Scale, out var link);
            popup.SetImage(bmp, link);
        }

        void Quit()
        {
            tick.Stop();
            refresh.Stop();
            popup?.Close();
            foreach (var n in new[] { icon6, icon7 })
            {
                n.Visible = false;
                n.Dispose();
            }
            ExitThread();
        }
    }
}
