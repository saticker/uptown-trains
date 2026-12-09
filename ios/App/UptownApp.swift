import SwiftUI
import WidgetKit

@main
struct UptownApp: App {
    var body: some Scene {
        WindowGroup { ContentView() }
    }
}

@MainActor
final class BoardModel: ObservableObject {
    @Published var board: Board?
    @Published var error: String?
    private var loading = false

    func refresh() async {
        guard !loading else { return }
        loading = true
        defer { loading = false }
        do {
            board = try await Gtfs.load()
            error = nil
            WidgetCenter.shared.reloadAllTimelines()
        } catch {
            self.error = "Couldn't reach the MTA feed"
        }
    }
}

struct ContentView: View {
    @StateObject private var model = BoardModel()
    @AppStorage("style") private var styleRaw = BoardStyle.screen.rawValue
    @Environment(\.scenePhase) private var phase

    private var style: BoardStyle { BoardStyle(rawValue: styleRaw) ?? .screen }

    var body: some View {
        TimelineView(.periodic(from: .now, by: 5)) { ctx in
            ScrollView {
                BoardContent(board: model.board, now: ctx.date, style: style,
                             loadingText: model.error ?? "Loading…")
                footer
            }
            .refreshable { await model.refresh() }
        }
        .background(style == .led ? Palette.ledBg : Palette.screenBg)
        .preferredColorScheme(.dark)
        .task {
            // Refresh every 30 s while the app is open.
            while !Task.isCancelled {
                await model.refresh()
                try? await Task.sleep(for: .seconds(30))
            }
        }
        .onChange(of: phase) { _, p in
            if p == .active { Task { await model.refresh() } }
        }
    }

    private var footer: some View {
        VStack(spacing: 10) {
            if let e = model.error, model.board != nil {
                Text(e).font(.footnote).foregroundStyle(.orange)
            }
            Picker("Style", selection: $styleRaw) {
                Text("LED").tag(BoardStyle.led.rawValue)
                Text("Screen").tag(BoardStyle.screen.rawValue)
            }
            .pickerStyle(.segmented)
            .frame(width: 180)
            Text("Live MTA data · pull to refresh").font(.caption2).foregroundStyle(Palette.muted)
        }
        .padding(.top, 24).padding(.bottom, 30)
    }
}
