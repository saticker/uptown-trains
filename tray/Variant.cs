// What differs between the two builds of the tray app. UptownTrains.csproj builds the original
// (57 St); ../tray42/UptownTrains42.csproj builds "Uptown Trains-42" (42 St) from the same code,
// with STATION42 defined. Each has its own settings, startup entry and tray icons, so both can run at once.
namespace UptownTrains
{
    sealed class StationInfo
    {
        public string Title, Short, Feed, Stop, Via; // Via: only trains that later stop there
        public string[] Routes;                       // usual lines, for the sign
    }

    static class Variant
    {
#if STATION42
        public const string AppName = "Uptown trains-42";
        public const string Id = "UptownTrains42"; // settings folder, startup entry, single-instance lock
        public const string BoardUrl = "https://saticker.github.io/uptown-trains/42/";
        // "First" is the orange (6 Av line) station, "Second" the yellow (Broadway line) one.
        public static readonly StationInfo First = new StationInfo
            { Title = "42 St–Bryant Pk", Short = "Bryant Pk", Routes = new[] { "M" }, Feed = "bdfm", Stop = "D16N", Via = Gtfs.Lex63 };
        public static readonly StationInfo Second = new StationInfo
            { Title = "Times Sq–42 St", Short = "Times Sq", Routes = new[] { "Q" }, Feed = "nqrw", Stop = "R16N", Via = Gtfs.Lex63 };
#else
        public const string AppName = "Uptown trains";
        public const string Id = "UptownTrains";
        public const string BoardUrl = "https://saticker.github.io/uptown-trains/";
        public static readonly StationInfo First = new StationInfo
            { Title = "57 St–6 Av", Short = "6 Av", Routes = new[] { "M" }, Feed = "bdfm", Stop = Gtfs.Sixth57 };
        public static readonly StationInfo Second = new StationInfo
            { Title = "57 St–7 Av", Short = "7 Av", Routes = new[] { "N", "Q" }, Feed = "nqrw", Stop = Gtfs.Seventh57, Via = Gtfs.Lex63 };
#endif
    }
}
