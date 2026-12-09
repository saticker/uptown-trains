// Colours, formatting and small building blocks shared by the app and the widgets.
import SwiftUI

enum Palette {
    static let orange = Color(red: 1, green: 0x63 / 255, blue: 0x19 / 255)
    static let yellow = Color(red: 0xFC / 255, green: 0xCC / 255, blue: 0x0A / 255)
    static let blue = Color(red: 0, green: 0x39 / 255, blue: 0xA6 / 255)
    static let grey = Color(red: 0x80 / 255, green: 0x81 / 255, blue: 0x83 / 255)
    static let amber = Color(red: 1, green: 154 / 255, blue: 31 / 255)
    static let amberDim = Color(red: 122 / 255, green: 74 / 255, blue: 16 / 255)
    static let arriving = Color(red: 1, green: 0xD3 / 255, blue: 0x5C / 255)
    static let screenBg = Color(red: 0x0D / 255, green: 0x0D / 255, blue: 0x0D / 255)
    static let panel = Color(red: 0x1E / 255, green: 0x1F / 255, blue: 0x21 / 255)
    static let ledBg = Color(red: 0x1A / 255, green: 0x1A / 255, blue: 0x1A / 255)
    static let muted = Color(white: 0.66)

    static func route(_ r: String) -> (bg: Color, fg: Color) {
        switch r {
        case "B", "D", "F", "M": return (orange, .white)
        case "N", "Q", "R", "W": return (yellow, .black)
        case "A", "C", "E": return (blue, .white)
        default: return (grey, .white)
        }
    }
}

enum Fmt {
    static let newYork = TimeZone(identifier: "America/New_York")!

    private static let clockFormatter: DateFormatter = {
        let f = DateFormatter()
        f.locale = Locale(identifier: "en_US_POSIX")
        f.timeZone = newYork
        f.dateFormat = "h:mm a"
        return f
    }()

    static func clock(_ d: Date) -> String { clockFormatter.string(from: d) }

    /// Whole minutes until the train, rounded down; 0 means "Now".
    static func minutes(_ t: Date, _ now: Date) -> Int { max(0, Int(floor(t.timeIntervalSince(now) / 60))) }

    /// Trains still to come (a train stays for 30 s after its predicted time while it pulls in).
    static func upcoming(_ trains: [Train]?, _ now: Date, _ n: Int = 2) -> [Train] {
        Array((trains ?? []).filter { $0.time >= now.addingTimeInterval(-30) }.prefix(n))
    }

    static func dest(_ t: Train) -> String { Stations.names[Gtfs.station(t.destStopId)] ?? "Uptown" }
}

struct Station: Identifiable {
    let id: String   // "sixth" / "seventh"
    let title: String
    let short: String
    let routes: [String]
    let trains: [Train]

    /// Route bullets for the station's sign: its usual lines plus any other line now shown.
    var signRoutes: [String] { Array(Set(routes + trains.map(\.routeId)).filter { !$0.isEmpty }).sorted() }
}

func stations(_ board: Board?, _ now: Date, count: Int = 2) -> [Station] {
    [Station(id: "sixth", title: "57 St–6 Av", short: "6 Av", routes: ["M"], trains: Fmt.upcoming(board?.sixth, now, count)),
     Station(id: "seventh", title: "57 St–7 Av", short: "7 Av", routes: ["N", "Q"], trains: Fmt.upcoming(board?.seventh, now, count))]
}

extension Font {
    /// The LED board lettering (DotGothic16, bundled by the build). Falls back to the system font if missing.
    static func led(_ size: CGFloat) -> Font { .custom("DotGothic16-Regular", size: size) }
}

struct Bullet: View {
    let route: String
    var size: CGFloat = 30

    var body: some View {
        let c = Palette.route(route)
        Text(route.isEmpty ? "?" : route)
            .font(.system(size: size * 0.6, weight: .heavy))
            .foregroundStyle(c.fg)
            .frame(width: size, height: size)
            .background(Circle().fill(c.bg))
    }
}

/// An outlined LED-style route circle.
struct LedBullet: View {
    let route: String
    var size: CGFloat = 20

    var body: some View {
        Text(route.isEmpty ? "?" : route)
            .font(.led(size * 0.6))
            .foregroundStyle(Palette.amber)
            .frame(width: size, height: size)
            .overlay(Circle().stroke(Palette.amber, lineWidth: max(1, size / 13)))
            .shadow(color: Palette.amber.opacity(0.6), radius: 2)
    }
}

extension View {
    /// Soft amber glow for LED text.
    func ledGlow() -> some View {
        foregroundStyle(Palette.amber).shadow(color: Palette.amber.opacity(0.65), radius: 3)
    }
}
