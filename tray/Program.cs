// Entry point. Normal start: the tray app (one copy at a time).
// "UptownTrains.exe --selftest <folder> [--live] [--check-led-font] [--check-tray-pin]": checks the decoder and drawing, writes PNGs, exit code 0 = pass.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace UptownTrains
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            if (args.Length > 0 && args[0] == "--selftest")
                return SelfTest.Run(args.Length > 1 ? args[1] : ".", args.Contains("--live"), args.Contains("--check-led-font"), args.Contains("--check-tray-pin"));

            using (var mutex = new Mutex(true, @"Local\" + Variant.Id + "Tray", out bool first))
            {
                if (!first) return 0;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new TrayApp());
            }
            return 0;
        }
    }

    static class SelfTest
    {
        static List<byte> Varint(ulong n)
        {
            var o = new List<byte>();
            do { byte b = (byte)(n & 0x7F); n >>= 7; if (n != 0) b |= 0x80; o.Add(b); } while (n != 0);
            return o;
        }
        static List<byte> Key(int f, int wt) => Varint((ulong)(f * 8 + wt));
        static List<byte> V(int f, long n) => Key(f, 0).Concat(Varint((ulong)n)).ToList();
        static List<byte> L(int f, IEnumerable<byte> b) { var a = b.ToList(); return Key(f, 2).Concat(Varint((ulong)a.Count)).Concat(a).ToList(); }
        static List<byte> S(int f, string s) => L(f, Encoding.UTF8.GetBytes(s));
        static List<byte> Stu(string stop, long t) => L(2, S(4, stop).Concat(L(2, V(2, t))).Concat(L(3, V(2, t + 30))));
        static List<byte> TripMsg(string id, string route, params (string, long)[] stops) =>
            L(2, S(1, id).Concat(L(3, L(1, S(1, id).Concat(S(5, route))).Concat(stops.SelectMany(x => Stu(x.Item1, x.Item2))))));

        static void Check(bool ok, string what) { if (!ok) throw new Exception("Check failed: " + what); }

        public static int Run(string dir, bool live, bool checkLedFont, bool checkTrayPin)
        {
            try
            {
                Directory.CreateDirectory(dir);
                long now = 1_765_000_000; // > 2^31: exercises 64-bit times
                var bytes = L(1, S(1, "1.0").Concat(V(3, now)))
                    .Concat(TripMsg("F1", "M", ("B10N", now + 600), ("B08N", now + 780), ("G08N", now + 2400)))
                    .Concat(TripMsg("F2", "M", ("B10N", now + 120), ("B08N", now + 300), ("G08N", now + 2000)))
                    .Concat(TripMsg("F0", "M", ("B10N", now - 300)))
                    .Concat(TripMsg("Fs", "M", ("B10S", now + 60)))
                    .Concat(TripMsg("N1", "N", ("R14N", now + 60), ("R13N", now + 200)))
                    .Concat(TripMsg("Q1", "Q", ("R14N", now + 20), ("B08N", now + 400), ("Q05N", now + 900)))
                    .Concat(TripMsg("N2", "N", ("R14N", now + 500), ("B08N", now + 660), ("Q05N", now + 1200)))
                    .ToArray();
                var feed = Gtfs.Decode(bytes);
                Check(feed.Timestamp == now, "timestamp");
                Check(feed.Trips.Count == 7, "trip count");
                var sixth = Gtfs.NextTrains(feed, Gtfs.Sixth57, null, now, 2);
                Check(string.Join(",", sixth.Select(t => t.TripId)) == "F2,F1", "6 Av trains");
                Check(sixth[0].DestStopId == "G08N", "destination");
                var seventh = Gtfs.NextTrains(feed, Gtfs.Seventh57, Gtfs.Lex63, now, 2);
                Check(string.Join(",", seventh.Select(t => t.TripId)) == "Q1,N2", "7 Av trains via Lex/63");
                Check(Gtfs.Station("Q05N") == "Q05" && Stations.Names["G08"] == "Forest Hills-71 Av", "station names");
                Check(Render.Minutes(now + 59, now) == 0 && Render.Minutes(now + 60, now) == 1, "minutes");
                if (checkLedFont) Check(Render.LedFontRenders(), "LED font draws letters");

                // "Train after" icons: shown only when the next train is within the cutoff.
                var near = new Board
                {
                    Sixth = new List<Train> { new Train { RouteId = "M", Time = now + 180 }, new Train { RouteId = "M", Time = now + 840 } },
                    Seventh = new List<Train> { new Train { RouteId = "Q", Time = now + 540 }, new Train { RouteId = "N", Time = now + 900 } },
                };
                string Shown(bool[] b) => string.Concat(b.Select(x => x ? "1" : "0"));
                var plan = TrayApp.Plan(near, true, true, 5, now);
                Check(Shown(plan.show) == "1110" && plan.trains[1].Time == now + 840, "cutoff 5: 6 Av gets a second icon, 7 Av doesn't");
                Check(Shown(TrayApp.Plan(near, true, true, 10, now).show) == "1111", "cutoff 10: both stations get a second icon");
                Check(Shown(TrayApp.Plan(near, true, true, 0, now).show) == "1010", "never");
                Check(Shown(TrayApp.Plan(near, true, true, -1, now).show) == "1111", "always");
                Check(Shown(TrayApp.Plan(near, false, true, 5, now).show) == "0010", "6 Av icons hidden");
                Check(Shown(TrayApp.Plan(near, true, true, 5, now + 200).show) == "1111", "an arriving M (within 30 s) still counts as next; the Q shows 5 min, so it counts too");
                Check(Shown(TrayApp.Plan(near, true, true, 5, now + 240).show) == "1011", "once the M has left: 6 Av back to one icon, Q now within 5 min");
                Check(Shown(TrayApp.Plan(null, true, true, -1, now).show) == "1010", "no data: one icon per station");

                var board = new Board { Sixth = sixth, Seventh = seventh, FetchedAt = now };
                foreach (var led in new[] { false, true })
                    using (var bmp = Render.DrawBoard(board, led, "Updated just now", now, 2f, out var link))
                    {
                        Check(bmp.Width == 660 && bmp.Height > 300 && link.Width > 0, "board size");
                        bmp.Save(Path.Combine(dir, led ? "board-led.png" : "board-screen.png"), ImageFormat.Png);
                    }
                // The pop-up with four trains a station (a bunched pair, then two more).
                Train T(string r, long secs, string dest) => new Train { RouteId = r, TripId = r + secs, DestStopId = dest, Time = now + secs };
                var four = new Board
                {
                    Sixth = new List<Train> { T("M", 60, "G08N"), T("M", 150, "G08N"), T("M", 720, "G08N"), T("M", 1300, "G08N"), T("M", 1900, "G08N") },
                    Seventh = new List<Train> { T("Q", 10, "Q05N"), T("N", 480, "Q05N"), T("Q", 900, "Q05N"), T("Q", 1500, "Q05N") },
                    FetchedAt = now,
                };
                foreach (var led in new[] { false, true })
                    using (var bmp = Render.DrawBoard(four, led, "Updated just now", now, 1f, out _))
                    {
                        Check(bmp.Height < 700, "four-train pop-up fits on a laptop screen at 100%");
                        bmp.Save(Path.Combine(dir, led ? "board4-led.png" : "board4-screen.png"), ImageFormat.Png);
                    }

                if (checkTrayPin)
                {
                    // A fake Windows 11 tray entry for this exe (with a known-folder path, as Windows writes them).
                    const string key = @"Control Panel\NotifyIconSettings\UptownTrainsSelfTest";
                    try
                    {
                        using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(key))
                        {
                            k.SetValue("ExecutablePath", @"{F1B32785-6FBA-4FCF-9D55-7B8E7F157091}\Programs\UptownTrains\" + Path.GetFileName(Application.ExecutablePath));
                            k.SetValue("IsPromoted", 0, Microsoft.Win32.RegistryValueKind.DWord);
                        }
                        var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        Check(TrayPin.PinNew(done) && done.Contains("UptownTrainsSelfTest"), "tray entry found");
                        using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(key))
                            Check((int)k.GetValue("IsPromoted") == 1, "tray entry pinned");
                        using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(key, true))
                            k.SetValue("IsPromoted", 0, Microsoft.Win32.RegistryValueKind.DWord); // as if hidden later in Settings
                        Check(!TrayPin.PinNew(done), "an entry is only pinned once");
                        using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(key))
                            Check((int)k.GetValue("IsPromoted") == 0, "a later hide is respected");
                    }
                    finally { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(key, false); }
                }

                if (checkTrayPin)
                {
                    // "Start with Windows" left pointing at a copy that has since moved (e.g. still in Downloads).
                    var cu = Microsoft.Win32.Registry.CurrentUser;
                    using (var k = cu.OpenSubKey(Autostart.RunKey))
                        Check(k?.GetValue(Autostart.Name) == null, "no existing autostart entry on the test machine");
                    try
                    {
                        using (var k = cu.CreateSubKey(Autostart.RunKey)) k.SetValue(Autostart.Name, @"""C:\Users\x\Downloads\UptownTrains.exe""");
                        Check(!Autostart.Enabled, "a stale entry doesn't count as on");
                        Autostart.Repair();
                        Check(Autostart.Enabled, "a stale entry is repointed at this exe");
                        using (var k = cu.CreateSubKey(Autostart.ApprovedKey))
                            k.SetValue(Autostart.Name, new byte[] { 3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, Microsoft.Win32.RegistryValueKind.Binary);
                        Autostart.Repair();
                        Check(!Autostart.Enabled, "turned off in Task Manager counts as off, and repair leaves it off");
                        Autostart.Enabled = true;
                        Check(Autostart.Enabled, "ticking the menu turns it back on");
                        Autostart.Enabled = false;
                        Check(!Autostart.Enabled, "unticking turns it off");
                    }
                    finally
                    {
                        using (var k = cu.CreateSubKey(Autostart.RunKey)) k.DeleteValue(Autostart.Name, false);
                        using (var k = cu.CreateSubKey(Autostart.ApprovedKey)) k.DeleteValue(Autostart.Name, false);
                    }
                }

                using (var strip = new Bitmap(5 * 40, 64))
                {
                    using (var g = Graphics.FromImage(strip))
                    {
                        g.Clear(Color.FromArgb(32, 32, 32));
                        var icons = new[] { (Render.Orange, Color.White, "2"), (Render.Yellow, Color.Black, "0"), (Render.Orange, Color.White, "14"), (Render.Yellow, Color.Black, "–"), (Render.Grey, Color.White, "–") };
                        for (int i = 0; i < icons.Length; i++)
                        {
                            using (var big = Render.TrayIcon(icons[i].Item1, icons[i].Item2, icons[i].Item3, 32))
                                g.DrawImageUnscaled(big, 4 + i * 40, 4);
                            using (var small = Render.TrayIcon(icons[i].Item1, icons[i].Item2, icons[i].Item3, 16))
                                g.DrawImageUnscaled(small, 12 + i * 40, 44);
                        }
                    }
                    strip.Save(Path.Combine(dir, "icons.png"), ImageFormat.Png);
                }
                using (var ic = Render.TrayIcon(Render.Orange, Color.White, "14", 16))
                using (var icon = Icon.FromHandle(ic.GetHicon()))
                    Check(icon.Width == 16, "icon handle");

                if (live)
                {
                    var b = Gtfs.Load();
                    Check(b.Sixth.Count + b.Seventh.Count > 0, "live trains");
                    using (var bmp = Render.DrawBoard(b, false, "Updated just now", Gtfs.Now(), 2f, out _))
                        bmp.Save(Path.Combine(dir, "board-live.png"), ImageFormat.Png);
                }
                File.WriteAllText(Path.Combine(dir, "selftest.txt"), "pass");
                return 0;
            }
            catch (Exception e)
            {
                try { File.WriteAllText(Path.Combine(dir, "selftest.txt"), "FAIL: " + e); } catch (Exception) { }
                Console.Error.WriteLine(e);
                return 1;
            }
        }
    }
}
