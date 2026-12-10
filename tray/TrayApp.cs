// The tray app: two NotifyIcons, a right-click menu and a pop-up board.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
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
        public int Cutoff = 5; // show the train after when the next is within this many minutes; -1 always, 0 never
        public HashSet<string> Pinned = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // tray entries already pinned once

        static string PathName => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Variant.Id, "settings.txt");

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
                    else if (k == "cutoff" && int.TryParse(v, out int c) && c >= -1 && c <= 60) s.Cutoff = c;
                    else if (k == "pinned") s.Pinned.UnionWith(v.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries));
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
                    "cutoff=" + Cutoff,
                    "pinned=" + string.Join(",", Pinned),
                });
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>"Start with Windows": a per-user Run entry pointing at this exe.</summary>
    static class Autostart
    {
        public const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = Variant.Id;
        // Where Task Manager's Startup apps tab records "Disabled".
        public const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

        public static string Command => "\"" + Application.ExecutablePath + "\"";

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool DeleteFile(string path);

        static string Current()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k?.GetValue(Name) as string;
        }

        /// <summary>True if Task Manager's Startup apps tab has this entry turned off.</summary>
        static bool DisabledInTaskManager()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(ApprovedKey))
                return k?.GetValue(Name) is byte[] b && b.Length > 0 && (b[0] & 1) == 1; // 02 = on, 03 = off
        }

        /// <summary>On only if the entry exists, points at this copy of the exe, and isn't turned off in Task Manager.</summary>
        public static bool Enabled
        {
            get
            {
                try { return string.Equals(Current(), Command, StringComparison.OrdinalIgnoreCase) && !DisabledInTaskManager(); }
                catch (Exception) { return false; }
            }
            set
            {
                try
                {
                    using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                    {
                        if (value) k.SetValue(Name, Command);
                        else k.DeleteValue(Name, false);
                    }
                    using (var k = Registry.CurrentUser.OpenSubKey(ApprovedKey, true)) k?.DeleteValue(Name, false); // clears "Disabled"
                    if (value) Unblock();
                }
                catch (Exception) { }
            }
        }

        /// <summary>
        /// At start-up: if "Start with Windows" was turned on for a copy of the exe that has since moved or been
        /// renamed, point it at this one (an entry turned off in Task Manager is left off).
        /// </summary>
        public static void Repair()
        {
            try
            {
                string cur = Current();
                if (cur == null) return;
                if (!string.Equals(cur, Command, StringComparison.OrdinalIgnoreCase))
                    using (var k = Registry.CurrentUser.CreateSubKey(RunKey)) k.SetValue(Name, Command);
                Unblock();
            }
            catch (Exception) { }
        }

        /// <summary>Drops the "downloaded from the internet" mark, which can stop Windows launching the exe silently at sign-in.</summary>
        static void Unblock() => DeleteFile(Application.ExecutablePath + ":Zone.Identifier");
    }

    /// <summary>
    /// Keeps this app's icons on the taskbar rather than in the overflow (^) menu (Windows 11).
    /// Windows keeps one entry per icon under HKCU\Control Panel\NotifyIconSettings; each entry of ours
    /// is pinned once, the first time it appears, so hiding one later in Settings sticks.
    /// </summary>
    static class TrayPin
    {
        const string Key = @"Control Panel\NotifyIconSettings";

        /// <summary>Pins entries for this exe not pinned before; returns true if any changed.</summary>
        public static bool PinNew(HashSet<string> done)
        {
            bool changed = false;
            try
            {
                string file = "\\" + Path.GetFileName(Application.ExecutablePath);
                using (var root = Registry.CurrentUser.OpenSubKey(Key))
                {
                    if (root == null) return false; // Windows 10: no per-icon setting here
                    foreach (var name in root.GetSubKeyNames())
                    {
                        if (done.Contains(name)) continue;
                        using (var k = root.OpenSubKey(name, true))
                        {
                            // Paths may start with a known-folder GUID instead of a drive, so match on the file name.
                            if (!(k?.GetValue("ExecutablePath") is string exe) ||
                                !exe.EndsWith(file, StringComparison.OrdinalIgnoreCase)) continue;
                            if (!(k.GetValue("IsPromoted") is int p) || p != 1) k.SetValue("IsPromoted", 1, RegistryValueKind.DWord);
                            done.Add(name);
                            changed = true;
                        }
                    }
                }
            }
            catch (Exception) { }
            return changed;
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

    public sealed class TrayApp : ApplicationContext
    {
        public const string BoardUrl = Variant.BoardUrl;
        public static float Scale = 1f;

        readonly Settings settings = Settings.Load();
        readonly NotifyIcon[] icons; // 6 Av next, 6 Av after, 7 Av next, 7 Av after
        bool[] shown = new bool[4];
        readonly ContextMenuStrip menu = new ContextMenuStrip();
        readonly Control ui = new Control();           // marshals background results to the UI thread
        readonly Timer tick = new Timer { Interval = 5000 };
        readonly Timer refresh = new Timer { Interval = 30000 };
        readonly Dictionary<NotifyIcon, string> iconSig = new Dictionary<NotifyIcon, string>();
        ToolStripMenuItem styleScreen, styleLed, show6, show7, autostart, cutoffItems;
        Board data;
        string error;
        bool fetching;
        Popup popup;
        DateTime popupClosedAt = DateTime.MinValue;

        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr handle);

        public TrayApp()
        {
            ui.CreateControl();
            Autostart.Repair();
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) Scale = Math.Max(1f, g.DpiX / 96f);
            BuildMenu();
            icons = new[] { MakeIcon(), MakeIcon(), MakeIcon(), MakeIcon() };
            UpdateViews();
            tick.Tick += (s, e) => UpdateViews();
            refresh.Tick += (s, e) => Fetch();
            tick.Start();
            refresh.Start();
            Fetch();
            PinIcons();
        }

        /// <summary>Pins any of our tray entries Windows has added since last time, then re-adds the icons so it takes effect.</summary>
        void PinIcons()
        {
            if (!TrayPin.PinNew(settings.Pinned)) return;
            settings.Save();
            shown = new bool[4]; // forces UpdateViews to re-add the visible icons
            UpdateViews();
        }

        NotifyIcon MakeIcon()
        {
            var n = new NotifyIcon { ContextMenuStrip = menu, Text = Variant.AppName };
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
            show6 = new ToolStripMenuItem("Show " + Variant.First.Short + " icons", null, (s, e) => { settings.ShowSixth = !settings.ShowSixth; settings.Save(); UpdateViews(); });
            show7 = new ToolStripMenuItem("Show " + Variant.Second.Short + " icons", null, (s, e) => { settings.ShowSeventh = !settings.ShowSeventh; settings.Save(); UpdateViews(); });
            autostart = new ToolStripMenuItem("Start with Windows", null, (s, e) => Autostart.Enabled = !Autostart.Enabled);
            var after = new ToolStripMenuItem("Show the train after");
            foreach (var (label, value) in new[] { ("When the next is within 3 min", 3), ("When the next is within 5 min", 5),
                                                    ("When the next is within 7 min", 7), ("When the next is within 10 min", 10),
                                                    ("Always", -1), ("Never", 0) })
            {
                var item = new ToolStripMenuItem(label, null, (s, e) => { settings.Cutoff = value; settings.Save(); UpdateViews(); }) { Tag = value };
                after.DropDownItems.Add(item);
            }
            cutoffItems = after;
            menu.Items.AddRange(new ToolStripItem[] { after, show6, show7, autostart, new ToolStripSeparator() });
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
                foreach (ToolStripMenuItem i in cutoffItems.DropDownItems) i.Checked = (int)i.Tag == settings.Cutoff;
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
                    PinIcons(); // Windows registers an icon the first time it shows, so check every refresh
                }));
            });
        }

        string Status()
        {
            if (error != null) return "Couldn't update";
            if (data == null) return "Loading…";
            int age = (int)(Gtfs.Now() - data.FetchedAt);
            return (age < 5 ? "Updated just now" : "Updated " + age + " s ago") + (data.Missing > 0 ? " · some lines missing" : "");
        }

        string Tooltip()
        {
            if (data == null) return Variant.AppName + (error != null ? ": couldn't update" : ": loading…");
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
            string tip = Line(Variant.First.Short, data.Sixth) + "\n" + Line(Variant.Second.Short, data.Seventh);
            return tip.Length > 63 ? tip.Substring(0, 63) : tip; // NotifyIcon limit on .NET Framework
        }

        void SetIcon(NotifyIcon n, Train t, bool sixth, string tip)
        {
            Color bg, fg;
            string text;
            if (t != null)
            {
                (bg, fg) = Render.RouteColours(t.RouteId);
                text = Render.Minutes(t.Time, Gtfs.Now()).ToString();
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
        }

        /// <summary>
        /// Which of the four icons to show and the train each one shows (6 Av next, 6 Av after, 7 Av next, 7 Av after).
        /// The "after" icon appears when the next train is within the cutoff (-1 always, 0 never).
        /// </summary>
        public static (bool[] show, Train[] trains) Plan(Board data, bool showSixth, bool showSeventh, int cutoff, double now)
        {
            var show = new bool[4];
            var trains = new Train[4];
            for (int st = 0; st < 2; st++)
            {
                var up = Render.Upcoming(st == 0 ? data?.Sixth : data?.Seventh, now, 2);
                bool on = st == 0 ? showSixth : showSeventh;
                trains[st * 2] = up.Count > 0 ? up[0] : null;
                trains[st * 2 + 1] = up.Count > 1 ? up[1] : null;
                bool near = cutoff < 0 || (cutoff > 0 && up.Count > 0 && Render.Minutes(up[0].Time, now) <= cutoff);
                show[st * 2] = on;
                show[st * 2 + 1] = on && up.Count > 1 && near;
            }
            return (show, trains);
        }

        void UpdateViews()
        {
            string tip = Tooltip();
            var (want, trains) = Plan(data, settings.ShowSixth, settings.ShowSeventh, settings.Cutoff, Gtfs.Now());
            for (int i = 0; i < 4; i++)
                if (want[i] || i % 2 == 0) SetIcon(icons[i], trains[i], i < 2, tip);
            if (!want.SequenceEqual(shown))
            {
                // Re-add the visible icons in a fixed order so each "train after" icon sits by its station's icon.
                foreach (var n in icons) n.Visible = false;
                for (int i = 0; i < icons.Length; i++) icons[i].Visible = want[i];
                shown = want;
            }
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
            foreach (var n in icons)
            {
                n.Visible = false;
                n.Dispose();
            }
            ExitThread();
        }
    }
}
