// Minimal GTFS-Realtime reader and "next uptown trains" logic (mirrors ../gtfs.js).
// No dependencies: reads only the protobuf fields this app needs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;

namespace UptownTrains
{
    public sealed class StopUpdate
    {
        public string StopId;
        public long? Arrival, Departure;
        public long? When => Arrival ?? Departure;
    }

    public sealed class Trip
    {
        public string TripId, RouteId;
        public readonly List<StopUpdate> Stops = new List<StopUpdate>();
    }

    public sealed class Feed
    {
        public long? Timestamp;
        public readonly List<Trip> Trips = new List<Trip>();
    }

    public sealed class Train
    {
        public string RouteId, TripId, DestStopId;
        public long Time; // Unix seconds, predicted arrival at the station asked for
    }

    public sealed class Board
    {
        // Sixth = the first (orange, 6 Av line) station, Seventh = the second (yellow, Broadway line) one.
        public List<Train> Sixth = new List<Train>(), Seventh = new List<Train>();
        public int Missing; // feeds that couldn't be downloaded this time
        public double FetchedAt;
    }

    public static class Gtfs
    {
        // Every station reads all three: a rerouted train (e.g. an E on the 6 Av line) appears only in its own line's feed.
        public static readonly string[] FeedUrls = {
            "https://api-endpoint.mta.info/Dataservice/mtagtfsfeeds/nyct%2Fgtfs-ace",
            "https://api-endpoint.mta.info/Dataservice/mtagtfsfeeds/nyct%2Fgtfs-bdfm",
            "https://api-endpoint.mta.info/Dataservice/mtagtfsfeeds/nyct%2Fgtfs-nqrw",
        };
        public const string BdfmUrl = "https://api-endpoint.mta.info/Dataservice/mtagtfsfeeds/nyct%2Fgtfs-bdfm";
        public const string NqrwUrl = "https://api-endpoint.mta.info/Dataservice/mtagtfsfeeds/nyct%2Fgtfs-nqrw";

        // GTFS stop IDs (N suffix = northbound / uptown platform).
        public const string Sixth57 = "B10N";   // 57 St (6 Av) - M
        public const string Seventh57 = "R14N"; // 57 St-7 Av - N Q R W
        public const string Lex63 = "B08N";     // Lexington Av/63 St - M Q

        public static double Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;

        /// <summary>Parent station ID: drops the N/S platform suffix.</summary>
        public static string Station(string stopId)
        {
            if (string.IsNullOrEmpty(stopId)) return stopId;
            char c = stopId[stopId.Length - 1];
            return c == 'N' || c == 'S' ? stopId.Substring(0, stopId.Length - 1) : stopId;
        }

        sealed class Reader
        {
            readonly byte[] buf;
            public int Pos;
            readonly int end;
            public Reader(byte[] buf, int start, int end) { this.buf = buf; Pos = start; this.end = end; }
            public bool More => Pos < end;

            public ulong Varint()
            {
                ulong result = 0;
                int shift = 0;
                while (true)
                {
                    if (Pos >= end) throw new InvalidDataException("Truncated varint");
                    byte b = buf[Pos++];
                    result |= (ulong)(b & 0x7F) << shift;
                    if ((b & 0x80) == 0) return result;
                    shift += 7;
                    if (shift > 63) throw new InvalidDataException("Varint too long");
                }
            }

            public Reader Sub()
            {
                int len = checked((int)Varint());
                int start = Pos;
                Pos += len;
                if (Pos > end || len < 0) throw new InvalidDataException("Truncated field");
                return new Reader(buf, start, Pos);
            }

            public string Str()
            {
                var r = Sub();
                return Encoding.UTF8.GetString(buf, r.Pos, r.end - r.Pos);
            }

            public void Skip(int wt)
            {
                switch (wt)
                {
                    case 0: Varint(); break;
                    case 1: Pos += 8; break;
                    case 2: Sub(); break;
                    case 5: Pos += 4; break;
                    default: throw new InvalidDataException("Unsupported wire type " + wt);
                }
            }

            public bool Next(out int field, out int wt)
            {
                if (!More) { field = wt = 0; return false; }
                ulong key = Varint();
                field = (int)(key >> 3);
                wt = (int)(key & 7);
                return true;
            }
        }

        static long? EventTime(Reader r)
        {
            long? t = null;
            while (r.Next(out int f, out int wt))
            {
                if (f == 2 && wt == 0) t = (long)r.Varint();
                else r.Skip(wt);
            }
            return t;
        }

        static StopUpdate ReadStop(Reader r)
        {
            var u = new StopUpdate();
            while (r.Next(out int f, out int wt))
            {
                if (f == 4 && wt == 2) u.StopId = r.Str();
                else if (f == 2 && wt == 2) u.Arrival = EventTime(r.Sub());
                else if (f == 3 && wt == 2) u.Departure = EventTime(r.Sub());
                else r.Skip(wt);
            }
            return u;
        }

        static Trip ReadTrip(Reader r)
        {
            var trip = new Trip();
            while (r.Next(out int f, out int wt))
            {
                if (f == 1 && wt == 2) // TripDescriptor
                {
                    var d = r.Sub();
                    while (d.Next(out int df, out int dwt))
                    {
                        if (df == 1 && dwt == 2) trip.TripId = d.Str();
                        else if (df == 5 && dwt == 2) trip.RouteId = d.Str();
                        else d.Skip(dwt);
                    }
                }
                else if (f == 2 && wt == 2) trip.Stops.Add(ReadStop(r.Sub()));
                else r.Skip(wt);
            }
            return trip;
        }

        public static Feed Decode(byte[] buf)
        {
            var feed = new Feed();
            var r = new Reader(buf, 0, buf.Length);
            while (r.Next(out int f, out int wt))
            {
                if (f == 1 && wt == 2) // header
                {
                    var h = r.Sub();
                    while (h.Next(out int hf, out int hwt))
                    {
                        if (hf == 3 && hwt == 0) feed.Timestamp = (long)h.Varint();
                        else h.Skip(hwt);
                    }
                }
                else if (f == 2 && wt == 2) // entity
                {
                    var e = r.Sub();
                    while (e.Next(out int ef, out int ewt))
                    {
                        if (ef == 3 && ewt == 2) feed.Trips.Add(ReadTrip(e.Sub()));
                        else e.Skip(ewt);
                    }
                }
                else r.Skip(wt);
            }
            return feed;
        }

        /// <summary>Next trains calling at stopId, optionally only those that later call at viaStopId.</summary>
        public static List<Train> NextTrains(Feed feed, string stopId, string viaStopId, double now, int count)
        {
            var results = new List<Train>();
            foreach (var trip in feed.Trips)
            {
                int i = trip.Stops.FindIndex(s => s.StopId == stopId);
                if (i < 0) continue;
                long? t = trip.Stops[i].When;
                if (t == null || t < now - 30) continue; // allow a train that is just pulling in
                if (viaStopId != null && !trip.Stops.Skip(i + 1).Any(s => s.StopId == viaStopId)) continue;
                results.Add(new Train
                {
                    RouteId = trip.RouteId, TripId = trip.TripId, Time = t.Value,
                    DestStopId = trip.Stops[trip.Stops.Count - 1].StopId,
                });
            }
            return results.OrderBy(x => x.Time).Take(count).ToList();
        }

        static byte[] Download(string url)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Timeout = req.ReadWriteTimeout = 15000;
            req.UserAgent = "uptown-trains-tray";
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            using (var res = req.GetResponse())
            using (var s = res.GetResponseStream())
            using (var ms = new MemoryStream())
            {
                s.CopyTo(ms);
                return ms.ToArray();
            }
        }

        /// <summary>Downloads both feeds and picks the trains for each station.</summary>
        public static Board Load()
        {
            // Download the feeds in parallel; one failing doesn't stop the others.
            var tasks = FeedUrls.Select(u => System.Threading.Tasks.Task.Run(() => Decode(Download(u)))).ToArray();
            try { System.Threading.Tasks.Task.WaitAll(tasks); } catch (AggregateException) { }
            var feeds = tasks.Where(t => t.Status == System.Threading.Tasks.TaskStatus.RanToCompletion).Select(t => t.Result).ToList();
            if (feeds.Count == 0) throw tasks[0].Exception?.InnerException ?? new Exception("no feeds");
            double now = Now();
            List<Train> At(StationInfo s) =>
                feeds.SelectMany(f => NextTrains(f, s.Stop, s.Via, now, 8)).OrderBy(t => t.Time).Take(8).ToList();
            return new Board
            {
                Sixth = At(Variant.First),
                Seventh = At(Variant.Second),
                Missing = FeedUrls.Length - feeds.Count,
                FetchedAt = now,
            };
        }
    }
}
