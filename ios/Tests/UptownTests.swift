import SwiftUI
import WidgetKit
import XCTest
@testable import UptownTrains

// MARK: - A tiny protobuf writer for test feeds

private struct PB {
    var bytes: [UInt8] = []
    mutating func varint(_ v: UInt64) { var v = v; while v >= 0x80 { bytes.append(UInt8(v & 0x7F) | 0x80); v >>= 7 }; bytes.append(UInt8(v)) }
    mutating func key(_ f: Int, _ wt: Int) { varint(UInt64(f << 3 | wt)) }
    mutating func int(_ f: Int, _ v: Int64) { key(f, 0); varint(UInt64(bitPattern: v)) }
    mutating func str(_ f: Int, _ s: String) { msg(f, Array(s.utf8)) }
    mutating func msg(_ f: Int, _ b: [UInt8]) { key(f, 2); varint(UInt64(b.count)); bytes += b }
}

private func feed(_ trips: [(route: String, stops: [(String, Int64)])], ts: Int64) -> [UInt8] {
    var root = PB()
    var header = PB(); header.str(1, "2.0"); header.int(3, ts)
    root.msg(1, header.bytes)
    for (i, trip) in trips.enumerated() {
        var td = PB(); td.str(1, "trip\(i)"); td.str(5, trip.route)
        var tu = PB(); tu.msg(1, td.bytes)
        for (stop, t) in trip.stops {
            var ev = PB(); ev.int(2, t)
            var stu = PB(); stu.msg(2, ev.bytes); stu.str(4, stop)
            tu.msg(2, stu.bytes)
        }
        var ent = PB(); ent.str(1, "e\(i)"); ent.msg(3, tu.bytes)
        root.msg(2, ent.bytes)
    }
    return root.bytes
}

final class GtfsTests: XCTestCase {
    func testNextTrainsFiltersByViaStop() throws {
        let now: Int64 = 1_700_000_000
        let data = feed([
            (route: "Q", stops: [("R14N", now + 300), ("B08N", now + 420), ("Q05N", now + 900)]),
            (route: "N", stops: [("R14N", now + 120), ("R13N", now + 240), ("R01N", now + 1500)]), // Astoria: skips Lex
            (route: "R", stops: [("R14N", now - 60), ("B08N", now + 60)]),                          // already gone
            (route: "Q", stops: [("R14N", now - 20), ("B08N", now + 100), ("Q05N", now + 700)]),    // pulling in
        ], ts: now)
        let f = try Gtfs.decode(data)
        XCTAssertEqual(f.timestamp, now)
        XCTAssertEqual(f.trips.count, 4)
        let got = Gtfs.nextTrains(f, stop: "R14N", via: "B08N", now: Date(timeIntervalSince1970: TimeInterval(now)))
        XCTAssertEqual(got.map(\.tripId), ["trip3", "trip0"])
        XCTAssertEqual(got.first?.destStopId, "Q05N")
        XCTAssertEqual(Fmt.dest(got[1]), "96 St")
    }

    func testMinutesRoundDown() {
        let now = Date(timeIntervalSince1970: 1_000)
        XCTAssertEqual(Fmt.minutes(now.addingTimeInterval(59), now), 0)
        XCTAssertEqual(Fmt.minutes(now.addingTimeInterval(60), now), 1)
        XCTAssertEqual(Fmt.minutes(now.addingTimeInterval(-20), now), 0)
    }

    func testLiveFeedDecodes() async throws {
        // Network can be flaky in CI; only check that a real feed decodes when it can be fetched.
        guard let board = try? await Gtfs.load() else { throw XCTSkip("MTA feed unreachable") }
        print("LIVE 6 Av:", board.sixth.map { "\($0.routeId) \(Fmt.minutes($0.time, .now))" })
        print("LIVE 7 Av:", board.seventh.map { "\($0.routeId) \(Fmt.minutes($0.time, .now))" })
    }
}

// MARK: - Snapshot previews, written to ios/previews for review

@MainActor
final class SnapshotTests: XCTestCase {
    private var outDir: URL {
        URL(fileURLWithPath: #filePath).deletingLastPathComponent().deletingLastPathComponent()
            .appendingPathComponent("previews")
    }

    private func save<V: View>(_ name: String, _ view: V, size: CGSize) throws {
        try FileManager.default.createDirectory(at: outDir, withIntermediateDirectories: true)
        let r = ImageRenderer(content: view.frame(width: size.width, height: size.height).environment(\.colorScheme, .dark))
        r.scale = 3
        guard let img = r.uiImage, let png = img.pngData() else { return XCTFail("render failed: \(name)") }
        try png.write(to: outDir.appendingPathComponent(name + ".png"))
    }

    private func widget(_ family: WidgetFamily, _ board: Board?, _ now: Date, led: Bool) -> some View {
        let lock = family == .accessoryRectangular || family == .accessoryInline
        return WidgetBoardView(family: family, board: board, now: now, led: led)
            .padding(lock ? 4 : 16)
            .background(lock ? Color(white: 0.25) : (led ? Color.black : Palette.screenBg))
            .clipShape(RoundedRectangle(cornerRadius: lock ? 8 : 22, style: .continuous))
    }

    private func renderAll(_ tag: String, _ board: Board?, _ now: Date) throws {
        for style in [BoardStyle.screen, .led] {
            let v = BoardContent(board: board, now: now, style: style, loadingText: "Loading…")
                .frame(maxHeight: .infinity, alignment: .top)
                .background(style == .led ? Palette.ledBg : Palette.screenBg)
            try save("app-\(style.rawValue)-\(tag)", v, size: CGSize(width: 393, height: 720))
        }
        // iPhone 15/16 widget sizes in points
        for led in [false, true] {
            let s = led ? "led" : "screen"
            try save("widget-small-\(s)-\(tag)", widget(.systemSmall, board, now, led: led), size: CGSize(width: 170, height: 170))
            try save("widget-medium-\(s)-\(tag)", widget(.systemMedium, board, now, led: led), size: CGSize(width: 364, height: 170))
        }
        try save("lock-rect-\(tag)", widget(.accessoryRectangular, board, now, led: false), size: CGSize(width: 172, height: 76))
        try save("lock-inline-\(tag)", widget(.accessoryInline, board, now, led: false), size: CGSize(width: 260, height: 26))
    }

    func testSnapshotsSample() throws {
        let now = Date()
        try renderAll("sample", .sample(now), now)
        try renderAll("loading", nil, now)
    }

    func testSnapshotsLive() async throws {
        guard let board = try? await Gtfs.load() else { throw XCTSkip("MTA feed unreachable") }
        try renderAll("live", board, Date())
    }

    func testLedFontIsBundled() {
        XCTAssertNotNil(UIFont(name: "DotGothic16-Regular", size: 12), "DotGothic16 not registered (UIAppFonts / Fonts/led.ttf)")
    }
}
