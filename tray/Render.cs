// Draws the tray icons and the pop-up board (Screen and LED styles) with GDI+.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace UptownTrains
{
    public static class Render
    {
        public static readonly Color Orange = Hex("#ff6319"), Yellow = Hex("#fccc0a"), Blue = Hex("#0039a6"), Grey = Hex("#808183");
        static readonly Color Amber = Color.FromArgb(255, 154, 31), AmberDim = Color.FromArgb(122, 74, 16);
        public const int Width = 330;

        public static Color Hex(string h) => ColorTranslator.FromHtml(h);

        public static (Color bg, Color fg) RouteColours(string route)
        {
            string r = route ?? "";
            if (r.Length == 1 && "BDFM".Contains(r)) return (Orange, Color.White);
            if (r.Length == 1 && "NQRW".Contains(r)) return (Yellow, Color.Black);
            if (r.Length == 1 && "ACE".Contains(r)) return (Blue, Color.White);
            return (Grey, Color.White);
        }

        // ------------------------------------------------------------ time

        static readonly TimeZoneInfo NewYork = FindNewYork();

        static TimeZoneInfo FindNewYork()
        {
            foreach (var id in new[] { "Eastern Standard Time", "America/New_York" })
            {
                try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
                catch (Exception) { }
            }
            return TimeZoneInfo.Local;
        }

        public static string Clock(double unix)
        {
            var utc = DateTimeOffset.FromUnixTimeMilliseconds((long)(unix * 1000)).UtcDateTime;
            return TimeZoneInfo.ConvertTimeFromUtc(utc, NewYork).ToString("h:mm tt", CultureInfo.InvariantCulture);
        }

        public static int Minutes(long time, double now) => Math.Max(0, (int)Math.Floor((time - now) / 60));

        public static List<Train> Upcoming(List<Train> trains, double now, int n = 2) =>
            (trains ?? new List<Train>()).Where(t => t.Time >= now - 30).Take(n).ToList();

        // ------------------------------------------------------------ fonts

        enum Kind { Regular, Semibold, Bold, Led }
        static readonly Dictionary<(Kind, int), Font> fonts = new Dictionary<(Kind, int), Font>();
        static PrivateFontCollection ledFonts;
        static IntPtr ledFontMemory = IntPtr.Zero; // must stay allocated while the font is in use

        static FontFamily Family(params string[] names)
        {
            var installed = new InstalledFontCollection().Families;
            foreach (var n in names)
            {
                var f = installed.FirstOrDefault(x => string.Equals(x.Name, n, StringComparison.OrdinalIgnoreCase));
                if (f != null) return f;
            }
            return FontFamily.GenericSansSerif;
        }

        static FontFamily LedFamily()
        {
            // For previews on systems whose private-font support is broken (e.g. Mono): use an installed copy.
            string installed = Environment.GetEnvironmentVariable("UPTOWN_LED_FONT_FAMILY");
            if (!string.IsNullOrEmpty(installed)) return Family(installed);
            if (ledFonts == null)
            {
                ledFonts = new PrivateFontCollection();
                byte[] bytes = null;
                using (var s = typeof(Render).Assembly.GetManifestResourceStream("led.ttf"))
                    if (s != null)
                    {
                        bytes = new byte[s.Length];
                        s.Read(bytes, 0, bytes.Length);
                    }
                if (bytes != null)
                {
                    // Loading from a file is the most reliable way to use a private font; fall back to memory.
                    try
                    {
                        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Variant.Id);
                        string file = Path.Combine(dir, "led-" + bytes.Length + ".ttf");
                        Directory.CreateDirectory(dir);
                        if (!File.Exists(file) || new FileInfo(file).Length != bytes.Length) File.WriteAllBytes(file, bytes);
                        ledFonts.AddFontFile(file);
                    }
                    catch (Exception)
                    {
                        ledFontMemory = Marshal.AllocCoTaskMem(bytes.Length);
                        Marshal.Copy(bytes, 0, ledFontMemory, bytes.Length);
                        ledFonts.AddMemoryFont(ledFontMemory, bytes.Length);
                    }
                }
            }
            return ledFonts.Families.Length > 0 ? ledFonts.Families[0] : Family("Consolas", "DejaVu Sans Mono");
        }

        static FontFamily sans, sansSemi;

        static Font F(Kind kind, float px)
        {
            var key = (kind, (int)Math.Round(px * 4));
            if (fonts.TryGetValue(key, out var f)) return f;
            sans = sans ?? Family("Segoe UI", "Inter", "Arial", "DejaVu Sans");
            sansSemi = sansSemi ?? Family("Segoe UI Semibold", "Inter SemiBold", "Segoe UI", "Inter", "Arial", "DejaVu Sans");
            switch (kind)
            {
                case Kind.Led: f = new Font(LedFamily(), px, FontStyle.Regular, GraphicsUnit.Pixel); break;
                case Kind.Bold: f = new Font(sans, px, FontStyle.Bold, GraphicsUnit.Pixel); break;
                case Kind.Semibold:
                    f = sansSemi.Name.ToLowerInvariant().Contains("semibold")
                        ? new Font(sansSemi, px, FontStyle.Regular, GraphicsUnit.Pixel)
                        : new Font(sans, px, FontStyle.Bold, GraphicsUnit.Pixel);
                    break;
                default: f = new Font(sans, px, FontStyle.Regular, GraphicsUnit.Pixel); break;
            }
            fonts[key] = f;
            return f;
        }

        /// <summary>True if the LED font really draws letters (not "missing glyph" boxes).</summary>
        public static bool LedFontRenders()
        {
            byte[] Draw(string text)
            {
                using (var bmp = new Bitmap(40, 40, PixelFormat.Format32bppArgb))
                {
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.Clear(Color.Black);
                        g.DrawString(text, F(Kind.Led, 28), Brushes.White, 4, 2, Fmt);
                    }
                    var px = new byte[40 * 40];
                    for (int y = 0; y < 40; y++)
                        for (int x = 0; x < 40; x++)
                            px[y * 40 + x] = bmp.GetPixel(x, y).R;
                    return px;
                }
            }
            if (LedFamily().Name != "DotGothic16") return false;
            byte[] a = Draw("A"), missing = Draw("\uE000"), b = Draw("B");
            return a.Any(v => v > 128) && !a.SequenceEqual(missing) && !a.SequenceEqual(b);
        }

        // ------------------------------------------------------------ text helpers

        enum H { Left, Center, Right }
        enum V { Baseline, Middle }

        static readonly StringFormat Fmt = MakeFormat();

        static StringFormat MakeFormat()
        {
            var f = (StringFormat)StringFormat.GenericTypographic.Clone();
            f.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap;
            return f;
        }

        static float Measure(Graphics g, string s, Font f) => g.MeasureString(s, f, PointF.Empty, Fmt).Width;

        static float Ascent(Font f)
        {
            try
            {
                var ff = f.FontFamily;
                return f.Size * ff.GetCellAscent(f.Style) / ff.GetEmHeight(f.Style);
            }
            catch (ArgumentException) // some runtimes can't read metrics of a font loaded from memory
            {
                return f.Size * 0.88f;
            }
        }

        /// <summary>Draws text anchored at x (left/centre/right) and y (baseline, or middle of the capitals).</summary>
        static void Text(Graphics g, string s, Font f, Color c, float x, float y, H h, V v, int glow = 0)
        {
            float w = Measure(g, s, f);
            float left = h == H.Left ? x : h == H.Center ? x - w / 2 : x - w;
            float baseline = v == V.Baseline ? y : y + 0.36f * f.Size;
            float top = baseline - Ascent(f);
            if (glow > 0) // soft LED glow: faint copies around the text
            {
                using (var gb = new SolidBrush(Color.FromArgb(22, c)))
                    for (int dx = -glow; dx <= glow; dx++)
                        for (int dy = -glow; dy <= glow; dy++)
                            if (dx != 0 || dy != 0) g.DrawString(s, f, gb, left + dx, top + dy, Fmt);
            }
            using (var b = new SolidBrush(c)) g.DrawString(s, f, b, left, top, Fmt);
        }

        static string Fit(Graphics g, string s, Font f, float width)
        {
            if (Measure(g, s, f) <= width) return s;
            while (s.Length > 0 && Measure(g, s + "…", f) > width) s = s.Substring(0, s.Length - 1);
            return s.TrimEnd() + "…";
        }

        static GraphicsPath Rounded(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = rad * 2;
            p.AddArc(r.Left, r.Top, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        static void Bullet(Graphics g, float cx, float cy, float r, string route, Font f)
        {
            var (bg, fg) = RouteColours(route);
            using (var b = new SolidBrush(bg)) g.FillEllipse(b, cx - r, cy - r, 2 * r, 2 * r);
            Text(g, route ?? "?", f, fg, cx, cy, H.Center, V.Middle);
        }

        static Graphics Prepare(Bitmap bmp)
        {
            var g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            return g;
        }

        // ------------------------------------------------------------ tray icon

        /// <summary>A round icon with the minutes to the next train ("0" when arriving, "–" when unknown).</summary>
        public static Bitmap TrayIcon(Color bg, Color fg, string text, int size)
        {
            int big = size * 4;
            using (var src = new Bitmap(big, big, PixelFormat.Format32bppArgb))
            {
                using (var g = Prepare(src))
                {
                    g.TextRenderingHint = TextRenderingHint.AntiAlias;
                    using (var b = new SolidBrush(bg)) g.FillEllipse(b, 1, 1, big - 2, big - 2);
                    float fs = big * (text.Length == 1 ? 0.66f : text.Length == 2 ? 0.52f : 0.4f);
                    using (var f = new Font(sans ?? (sans = Family("Segoe UI", "Inter", "Arial", "DejaVu Sans")), fs, FontStyle.Bold, GraphicsUnit.Pixel))
                        Text(g, text, f, fg, big / 2f, big / 2f, H.Center, V.Middle);
                }
                var dst = new Bitmap(size, size, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(dst))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.DrawImage(src, 0, 0, size, size);
                }
                return dst;
            }
        }

        // ------------------------------------------------------------ pop-up board

        sealed class Section
        {
            public string Title;
            public string[] Routes;
            public List<Train> Trains;
        }

        static Section[] Sections(Board data, double now) => new[]
        {
            new Section { Title = Variant.First.Title, Routes = Variant.First.Routes, Trains = Upcoming(data?.Sixth, now, 4) },
            new Section { Title = Variant.Second.Title, Routes = Variant.Second.Routes, Trains = Upcoming(data?.Seventh, now, 4) },
        };

        // Platform-sign short forms for destinations too long for a row.
        static readonly Dictionary<string, string> Short = new Dictionary<string, string>
            { ["D43"] = "Coney Island", ["M01"] = "Middle Village", ["G05"] = "Jamaica Center" };

        static string Dest(Train t)
        {
            string id = Gtfs.Station(t.DestStopId) ?? "";
            return Short.TryGetValue(id, out var s) ? s : Stations.Names.TryGetValue(id, out var n) ? n : "Uptown";
        }

        static string EmptyText(Board data, string status, bool led) =>
            data != null ? (led ? "No trains scheduled" : "No trains scheduled right now")
                         : (string.IsNullOrEmpty(status) || status == "Loading…" ? "Loading…" : "No data");

        /// <summary>Draws the board. openLink gets the "Open full board" area, in image pixels.</summary>
        public static Bitmap DrawBoard(Board data, bool led, string status, double now, float scale, out RectangleF openLink) =>
            led ? DrawLed(data, status, now, scale, out openLink) : DrawScreen(data, status, now, scale, out openLink);

        static void Footer(Graphics g, string status, float W, float fy, float pad, float s, out RectangleF openLink)
        {
            var f = F(Kind.Regular, 11 * s);
            bool err = status.StartsWith("Couldn", StringComparison.Ordinal);
            Text(g, status, f, err ? Hex("#e5534b") : Hex("#777777"), pad, fy, H.Left, V.Middle);
            const string link = "Open full board ›";
            float lw = Measure(g, link, f);
            Text(g, link, f, Hex("#9a9a9a"), W - pad, fy, H.Right, V.Middle);
            openLink = new RectangleF(W - pad - lw - 6 * s, fy - 10 * s, lw + pad + 6 * s, 20 * s);
        }

        static Bitmap DrawScreen(Board data, string status, double now, float s, out RectangleF openLink)
        {
            var secs = Sections(data, now);
            float W = (float)Math.Round(Width * s), pad = 14 * s;
            float height = 44 * s + secs.Sum(x => (30 + 52 * Math.Max(1, x.Trains.Count) + 8) * s) + 26 * s;
            var bmp = new Bitmap((int)W, (int)Math.Ceiling(height), PixelFormat.Format32bppArgb);
            using (var g = Prepare(bmp))
            {
                g.Clear(Hex("#0d0d0d"));
                // header
                var fh = F(Kind.Bold, 17 * s);
                Text(g, "Uptown", fh, Color.White, pad, 24 * s, H.Left, V.Baseline);
                Text(g, "to Lex/63 St", F(Kind.Semibold, 13 * s), Hex("#cfcfcf"), pad + Measure(g, "Uptown ", fh), 24 * s, H.Left, V.Baseline);
                Text(g, Clock(now), F(Kind.Semibold, 13 * s), Hex("#cccccc"), W - pad, 24 * s, H.Right, V.Baseline);
                using (var b = new SolidBrush(Color.White)) g.FillRectangle(b, 0, 33 * s, W, 3 * s);

                float y = 44 * s;
                foreach (var sec in secs)
                {
                    float x0 = 8 * s, x1 = W - 8 * s;
                    int rows = Math.Max(1, sec.Trains.Count);
                    var panel = new RectangleF(x0, y, x1 - x0, (30 + 52 * rows) * s);
                    using (var path = Rounded(panel, 8 * s))
                    {
                        using (var b = new SolidBrush(Hex("#1e1f21"))) g.FillPath(b, path);
                        var clip = g.Clip;
                        g.SetClip(path);
                        using (var b = new SolidBrush(Color.Black)) g.FillRectangle(b, x0, y, x1 - x0, 30 * s);
                        g.Clip = clip;
                    }
                    // sign: route bullets + station name
                    float bx = x0 + 18 * s;
                    var shown = sec.Routes.Concat(sec.Trains.Select(t => t.RouteId)).Where(r => !string.IsNullOrEmpty(r)).Distinct().OrderBy(r => r);
                    foreach (var r in shown)
                    {
                        Bullet(g, bx, y + 15 * s, 8 * s, r, F(Kind.Bold, 10 * s));
                        bx += 20 * s;
                    }
                    Text(g, sec.Title, F(Kind.Bold, 14 * s), Color.White, bx - 4 * s, y + 15 * s, H.Left, V.Middle);

                    float ry = y + 30 * s;
                    if (sec.Trains.Count == 0)
                        Text(g, EmptyText(data, status, false), F(Kind.Regular, 13 * s), Hex("#a9a9a9"), x0 + 12 * s, ry + 26 * s, H.Left, V.Middle);
                    for (int i = 0; i < sec.Trains.Count; i++)
                    {
                        var t = sec.Trains[i];
                        if (i > 0)
                            using (var p = new Pen(Hex("#2e2f31"), Math.Max(1, s))) g.DrawLine(p, x0, ry, x1, ry);
                        float cy = ry + 26 * s, right = x1 - 10 * s, mw;
                        Bullet(g, x0 + 25 * s, cy, 15 * s, t.RouteId, F(Kind.Bold, 17 * s));
                        int m = Minutes(t.Time, now);
                        if (m == 0)
                        {
                            Text(g, "Now", F(Kind.Bold, 24 * s), Hex("#ffd35c"), right, cy + 2 * s, H.Right, V.Baseline);
                            Text(g, "Arriving", F(Kind.Semibold, 10 * s), Hex("#a9a9a9"), right, cy + 16 * s, H.Right, V.Baseline);
                            mw = Measure(g, "Now", F(Kind.Bold, 24 * s));
                        }
                        else
                        {
                            Text(g, m.ToString(CultureInfo.InvariantCulture), F(Kind.Bold, 26 * s), Color.White, right, cy + 4 * s, H.Right, V.Baseline);
                            Text(g, "min", F(Kind.Semibold, 10 * s), Hex("#a9a9a9"), right, cy + 16 * s, H.Right, V.Baseline);
                            mw = Measure(g, m.ToString(CultureInfo.InvariantCulture), F(Kind.Bold, 26 * s));
                        }
                        float tx = x0 + 50 * s;
                        var fd = F(Kind.Bold, 15 * s);
                        Text(g, Fit(g, Dest(t), fd, right - mw - 10 * s - tx), fd, Color.White, tx, cy - 2 * s, H.Left, V.Baseline);
                        Text(g, Clock(t.Time), F(Kind.Regular, 11 * s), Hex("#a9a9a9"), tx, cy + 14 * s, H.Left, V.Baseline);
                        ry += 52 * s;
                    }
                    y = ry + 8 * s;
                }
                Footer(g, status, W, y + 10 * s, pad, s, out openLink);
                using (var p = new Pen(Hex("#333333"))) g.DrawRectangle(p, 0, 0, bmp.Width - 1, bmp.Height - 1);
            }
            return bmp;
        }

        static Bitmap DrawLed(Board data, string status, double now, float s, out RectangleF openLink)
        {
            var secs = Sections(data, now);
            float W = (float)Math.Round(Width * s), pad = 12 * s;
            int glow = Math.Max(1, (int)Math.Round(s));
            float height = 46 * s + secs.Sum(x => (18 + 14 + 26 * Math.Max(1, x.Trains.Count) + 6) * s) + 28 * s;
            var bmp = new Bitmap((int)W, (int)Math.Ceiling(height), PixelFormat.Format32bppArgb);
            using (var g = Prepare(bmp))
            {
                g.Clear(Color.FromArgb(26, 26, 26));
                var fh = F(Kind.Led, 22 * s);
                Text(g, "Uptown", fh, Amber, pad, 28 * s, H.Left, V.Baseline, glow);
                Text(g, "to Lex/63 St", F(Kind.Led, 14 * s), Color.FromArgb(230, 140, 30), pad + Measure(g, "Uptown ", fh), 28 * s, H.Left, V.Baseline, glow);
                Text(g, Clock(now), F(Kind.Led, 17 * s), Amber, W - pad, 28 * s, H.Right, V.Baseline, glow);
                using (var b = new SolidBrush(Amber)) g.FillRectangle(b, pad, 35 * s, W - 2 * pad, 2 * s);

                float y = 46 * s;
                var frow = F(Kind.Led, 16 * s);
                foreach (var sec in secs)
                {
                    Text(g, sec.Title, F(Kind.Bold, 12 * s), Hex("#bbbbbb"), pad + 2 * s, y + 8 * s, H.Left, V.Middle);
                    y += 18 * s;
                    int rows = Math.Max(1, sec.Trains.Count);
                    float bh = (14 + 26 * rows) * s, x0 = pad, x1 = W - pad;
                    using (var path = Rounded(new RectangleF(x0, y, x1 - x0, bh), 4 * s))
                    using (var b = new SolidBrush(Color.FromArgb(43, 43, 43))) g.FillPath(b, path);
                    float ix0 = x0 + 4 * s, iy0 = y + 4 * s, ix1 = x1 - 4 * s, iy1 = y + bh - 4 * s;
                    using (var b = new SolidBrush(Color.FromArgb(5, 5, 5))) g.FillRectangle(b, ix0, iy0, ix1 - ix0, iy1 - iy0);
                    int step = Math.Max(3, (int)(3 * s)); // faint LED dot grid
                    using (var b = new SolidBrush(Color.FromArgb(22, 22, 22)))
                        for (int gx = (int)ix0 + 2; gx < ix1; gx += step)
                            for (int gy = (int)iy0 + 2; gy < iy1; gy += step)
                                g.FillRectangle(b, gx, gy, 1, 1);

                    float ry = iy0 + 16 * s;
                    if (sec.Trains.Count == 0)
                        Text(g, EmptyText(data, status, true), frow, Amber, ix0 + 8 * s, ry, H.Left, V.Middle, glow);
                    for (int i = 0; i < sec.Trains.Count; i++)
                    {
                        var t = sec.Trains[i];
                        int m = Minutes(t.Time, now);
                        string rt = m == 0 ? "Now" : m + " min";
                        float lx = ix0 + 8 * s;
                        Text(g, (i + 1) + ".", frow, Amber, lx, ry, H.Left, V.Middle, glow);
                        float cx = lx + 30 * s, r = 9 * s;
                        using (var p = new Pen(Amber, Math.Max(1, 1.5f * s))) g.DrawEllipse(p, cx - r, ry - r, 2 * r, 2 * r);
                        Text(g, t.RouteId ?? "?", F(Kind.Led, 11 * s), Amber, cx, ry, H.Center, V.Middle, glow);
                        float rw = Measure(g, rt, frow), tx = cx + r + 6 * s;
                        string dest = Fit(g, Dest(t), frow, ix1 - 8 * s - rw - 8 * s - tx);
                        Text(g, dest, frow, Amber, tx, ry, H.Left, V.Middle, glow);
                        using (var b = new SolidBrush(AmberDim)) // dotted leader
                            for (float dx = tx + Measure(g, dest + " ", frow); dx < ix1 - 8 * s - rw - 6 * s; dx += 5 * s)
                                g.FillEllipse(b, dx, ry + 4 * s, 1.6f * s, 1.6f * s);
                        Text(g, rt, frow, Amber, ix1 - 8 * s, ry, H.Right, V.Middle, glow);
                        ry += 26 * s;
                    }
                    y += bh + 6 * s;
                }
                Footer(g, status, W, y + 12 * s, pad, s, out openLink);
                using (var p = new Pen(Hex("#333333"))) g.DrawRectangle(p, 0, 0, bmp.Width - 1, bmp.Height - 1);
            }
            return bmp;
        }
    }
}
