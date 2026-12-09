import SwiftUI
import WidgetKit

struct BoardEntry: TimelineEntry {
    let date: Date
    let board: Board?
}

struct Provider: TimelineProvider {
    func placeholder(in context: Context) -> BoardEntry { BoardEntry(date: .now, board: .sample(.now)) }

    func getSnapshot(in context: Context, completion: @escaping (BoardEntry) -> Void) {
        if context.isPreview { completion(placeholder(in: context)); return }
        Task { completion(BoardEntry(date: .now, board: try? await Gtfs.load())) }
    }

    /// One fetch, then an entry per minute so the countdown keeps moving between fetches.
    /// iOS decides when to ask again (usually every 5–15 minutes); the app also nudges widgets when opened.
    func getTimeline(in context: Context, completion: @escaping (Timeline<BoardEntry>) -> Void) {
        Task {
            let now = Date()
            guard let board = try? await Gtfs.load() else {
                completion(Timeline(entries: [BoardEntry(date: now, board: nil)],
                                    policy: .after(now.addingTimeInterval(5 * 60))))
                return
            }
            // An entry every 30 s for 20 minutes: each countdown is at most 30 s behind.
            let entries = (0..<40).map { i in BoardEntry(date: now.addingTimeInterval(Double(i) * 30), board: board) }
            completion(Timeline(entries: entries, policy: .after(now.addingTimeInterval(10 * 60))))
        }
    }
}

struct WidgetRoot: View {
    @Environment(\.widgetFamily) private var family
    let entry: BoardEntry
    let led: Bool

    var body: some View {
        WidgetBoardView(family: family, board: entry.board, now: entry.date, led: led)
            .containerBackground(for: .widget) {
                if family == .accessoryRectangular || family == .accessoryInline {
                    Color.clear
                } else {
                    led ? Color.black : Palette.screenBg
                }
            }
    }
}

struct BoardWidget: Widget {
    var body: some WidgetConfiguration {
        StaticConfiguration(kind: "UptownBoard", provider: Provider()) { WidgetRoot(entry: $0, led: false) }
            .configurationDisplayName("Uptown trains")
            .description("Next uptown trains at 57 St–6 Av and 57 St–7 Av.")
            .supportedFamilies([.systemSmall, .systemMedium, .accessoryRectangular, .accessoryInline])
    }
}

struct LedWidget: Widget {
    var body: some WidgetConfiguration {
        StaticConfiguration(kind: "UptownLED", provider: Provider()) { WidgetRoot(entry: $0, led: true) }
            .configurationDisplayName("Uptown trains (LED)")
            .description("The countdown-clock look.")
            .supportedFamilies([.systemSmall, .systemMedium])
    }
}

@main
struct UptownWidgets: WidgetBundle {
    var body: some Widget {
        BoardWidget()
        LedWidget()
    }
}
