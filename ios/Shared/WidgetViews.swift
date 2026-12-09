// What each widget size shows. Kept outside the widget extension so tests can draw previews of them.
import SwiftUI
import WidgetKit

struct WidgetBoardView: View {
    let family: WidgetFamily
    let board: Board?
    let now: Date
    let led: Bool

    var body: some View {
        switch family {
        case .accessoryInline: inline
        case .accessoryRectangular: lockRect
        case .systemMedium: medium
        default: small
        }
    }

    private var sts: [Station] { stations(board, now) }

    private func minutesText(_ t: Train) -> String {
        let m = Fmt.minutes(t.time, now)
        return m == 0 ? "now" : "\(m)"
    }

    /// "M 2 · 14" when both trains are the same line, "Q 3 · N 9" otherwise.
    private func compact(_ st: Station) -> String {
        guard let first = st.trains.first else { return board == nil ? "–" : "no trains" }
        var s = "\(first.routeId) \(minutesText(first))"
        if st.trains.count > 1 {
            let second = st.trains[1]
            s += second.routeId == first.routeId ? " · \(minutesText(second))" : " · \(second.routeId) \(minutesText(second))"
        }
        return s
    }

    // MARK: Lock Screen

    private var inline: some View {
        let parts = sts.compactMap { st -> String? in
            guard let t = st.trains.first else { return nil }
            return "\(t.routeId) \(minutesText(t))"
        }
        return Text(parts.isEmpty ? "Uptown trains" : parts.joined(separator: " · ") + " min")
    }

    private var lockRect: some View {
        VStack(alignment: .leading, spacing: 1) {
            Text("Uptown to Lex/63").font(.system(size: 12, weight: .semibold)).widgetAccentable()
            ForEach(sts) { st in
                HStack(alignment: .firstTextBaseline, spacing: 6) {
                    Text(st.short).font(.system(size: 12, weight: .medium)).frame(width: 30, alignment: .leading)
                    Text(compact(st)).font(.system(size: 17, weight: .bold)).monospacedDigit().lineLimit(1).minimumScaleFactor(0.7)
                    if !st.trains.isEmpty { Text("min").font(.system(size: 11)) }
                }
            }
        }
        .frame(maxWidth: .infinity, alignment: .leading)
    }

    // MARK: Home Screen

    private var header: some View {
        HStack(alignment: .firstTextBaseline, spacing: 4) {
            if led {
                Text("Uptown").font(.led(15)).ledGlow()
                Spacer(minLength: 2)
                Text(Fmt.clock(now)).font(.led(12)).ledGlow()
            } else {
                Text("Uptown").font(.system(size: 14, weight: .heavy))
                Spacer(minLength: 2)
                Text(Fmt.clock(now)).font(.system(size: 11, weight: .semibold)).foregroundStyle(Color(white: 0.8))
            }
        }
    }

    /// Small: both stations, next two trains each, as bullets with minutes.
    private var small: some View {
        VStack(alignment: .leading, spacing: 8) {
            header
            ForEach(sts) { st in
                VStack(alignment: .leading, spacing: 3) {
                    Text(st.title).font(.system(size: 11, weight: .bold)).foregroundStyle(led ? Color(white: 0.7) : Palette.muted)
                    HStack(spacing: 6) {
                        if st.trains.isEmpty {
                            Text(board == nil ? "–" : "None").font(led ? .led(16) : .system(size: 16, weight: .bold))
                                .foregroundStyle(led ? Palette.amber : .white)
                        }
                        ForEach(Array(st.trains.enumerated()), id: \.offset) { i, t in
                            let m = Fmt.minutes(t.time, now)
                            if led { LedBullet(route: t.routeId, size: 18) } else { Bullet(route: t.routeId, size: 20) }
                            Text(m == 0 ? "Now" : "\(m)")
                                .font(led ? .led(i == 0 ? 22 : 18) : .system(size: i == 0 ? 22 : 17, weight: .heavy))
                                .monospacedDigit()
                                .foregroundStyle(led ? Palette.amber : (m == 0 ? Palette.arriving : .white))
                                .shadow(color: led ? Palette.amber.opacity(0.6) : .clear, radius: 2)
                        }
                    }
                }
            }
            Spacer(minLength: 0)
        }
        .foregroundStyle(.white)
        .frame(maxWidth: .infinity, alignment: .leading)
    }

    /// Medium: two columns, one per station, with destinations.
    private var medium: some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack(alignment: .firstTextBaseline, spacing: 6) {
                if led {
                    Text("Uptown").font(.led(16)).ledGlow()
                    Text("to Lex/63 St").font(.led(11)).ledGlow().opacity(0.85)
                } else {
                    Text("Uptown").font(.system(size: 15, weight: .heavy))
                    Text("to Lex/63 St").font(.system(size: 11, weight: .semibold)).foregroundStyle(Color(white: 0.8))
                }
                Spacer()
                Text(Fmt.clock(now)).font(led ? .led(12) : .system(size: 11, weight: .semibold))
                    .foregroundStyle(led ? Palette.amber : Color(white: 0.8))
            }
            Rectangle().fill(led ? Palette.amber : .white).frame(height: 2)
            HStack(alignment: .top, spacing: 10) {
                ForEach(sts) { st in column(st) }
            }
            Spacer(minLength: 0)
        }
        .foregroundStyle(.white)
    }

    private func column(_ st: Station) -> some View {
        VStack(alignment: .leading, spacing: 5) {
            HStack(spacing: 4) {
                if !led { ForEach(st.signRoutes, id: \.self) { Bullet(route: $0, size: 13) } }
                Text(st.title).font(.system(size: 12, weight: .heavy)).foregroundStyle(led ? Color(white: 0.75) : .white)
            }
            if st.trains.isEmpty {
                Text(board == nil ? "Loading…" : "No trains").font(led ? .led(14) : .system(size: 13))
                    .foregroundStyle(led ? Palette.amber : Palette.muted)
            }
            ForEach(Array(st.trains.enumerated()), id: \.offset) { _, t in
                let m = Fmt.minutes(t.time, now)
                HStack(spacing: 6) {
                    if led { LedBullet(route: t.routeId, size: 18) } else { Bullet(route: t.routeId, size: 22) }
                    Text(Fmt.dest(t)).font(led ? .led(12) : .system(size: 12, weight: .bold))
                        .foregroundStyle(led ? Palette.amber : .white).lineLimit(1).minimumScaleFactor(0.75)
                    Spacer(minLength: 2)
                    Text(m == 0 ? "Now" : "\(m)").font(led ? .led(19) : .system(size: 20, weight: .heavy)).monospacedDigit()
                        .foregroundStyle(led ? Palette.amber : (m == 0 ? Palette.arriving : .white))
                }
            }
        }
        .frame(maxWidth: .infinity, alignment: .leading)
    }
}
