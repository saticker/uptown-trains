// The full board, in the web app's two styles. Pure views: the app wraps them in a scroll view.
import SwiftUI

enum BoardStyle: String { case screen, led }

struct BoardContent: View {
    let board: Board?
    let now: Date
    let style: BoardStyle
    let loadingText: String

    var body: some View {
        switch style {
        case .screen: ScreenBoard(board: board, now: now, loadingText: loadingText)
        case .led: LedBoard(board: board, now: now, loadingText: loadingText)
        }
    }
}

// MARK: - Screen style (platform screen)

struct ScreenBoard: View {
    let board: Board?
    let now: Date
    let loadingText: String

    var body: some View {
        VStack(spacing: 0) {
            HStack(alignment: .firstTextBaseline, spacing: 6) {
                Text("Uptown").font(.system(size: 24, weight: .heavy))
                Text("to Lex/63 St").font(.system(size: 17, weight: .semibold)).foregroundStyle(Color(white: 0.81))
                Spacer(minLength: 8)
                Text(Fmt.clock(now)).font(.system(size: 18, weight: .semibold)).monospacedDigit().foregroundStyle(Color(white: 0.81))
            }
            .padding(.horizontal, 18).padding(.top, 14).padding(.bottom, 12)
            Rectangle().fill(.white).frame(height: 4)
            ForEach(stations(board, now)) { st in panel(st) }
        }
        .foregroundStyle(.white)
    }

    private func panel(_ st: Station) -> some View {
        VStack(spacing: 0) {
            HStack(spacing: 8) {
                ForEach(st.signRoutes, id: \.self) { Bullet(route: $0, size: 22) }
                Text(st.title).font(.system(size: 19, weight: .heavy)).padding(.leading, 2)
                Spacer()
            }
            .padding(.horizontal, 14).padding(.vertical, 10)
            .background(Color.black)
            if st.trains.isEmpty {
                Text(board == nil ? loadingText : "No trains scheduled right now")
                    .font(.system(size: 15)).foregroundStyle(Palette.muted)
                    .frame(maxWidth: .infinity, alignment: .leading).padding(14)
            }
            ForEach(Array(st.trains.enumerated()), id: \.offset) { i, t in
                if i > 0 { Rectangle().fill(Color(white: 0.18)).frame(height: 1) }
                row(t)
            }
        }
        .background(Palette.panel)
        .clipShape(RoundedRectangle(cornerRadius: 12, style: .continuous))
        .padding(.horizontal, 12).padding(.top, 14)
    }

    private func row(_ t: Train) -> some View {
        let m = Fmt.minutes(t.time, now)
        return HStack(spacing: 14) {
            Bullet(route: t.routeId, size: 44)
            VStack(alignment: .leading, spacing: 2) {
                Text(Fmt.dest(t)).font(.system(size: 22, weight: .heavy)).lineLimit(1).minimumScaleFactor(0.7)
                Text(Fmt.clock(t.time)).font(.system(size: 13)).foregroundStyle(Palette.muted)
            }
            Spacer(minLength: 8)
            VStack(alignment: .trailing, spacing: 0) {
                Text(m == 0 ? "Now" : "\(m)").font(.system(size: 40, weight: .heavy)).monospacedDigit()
                    .foregroundStyle(m == 0 ? Palette.arriving : .white)
                Text(m == 0 ? "Arriving" : "min").font(.system(size: 13, weight: .semibold)).foregroundStyle(Palette.muted)
            }
        }
        .padding(14)
    }
}

// MARK: - LED style (countdown clock)

struct LedBoard: View {
    let board: Board?
    let now: Date
    let loadingText: String

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack(alignment: .firstTextBaseline, spacing: 10) {
                Text("Uptown").font(.led(30)).ledGlow()
                Text("to Lex/63 St").font(.led(19)).ledGlow().opacity(0.85)
                Spacer(minLength: 8)
                Text(Fmt.clock(now)).font(.led(23)).ledGlow()
            }
            .padding(.horizontal, 6).padding(.bottom, 10)
            Rectangle().fill(Palette.amber).frame(height: 3).shadow(color: Palette.amber.opacity(0.6), radius: 3)
            ForEach(stations(board, now)) { st in
                Text(st.title).font(.system(size: 15, weight: .bold)).foregroundStyle(Color(white: 0.73))
                    .padding(.top, 16).padding(.bottom, 6).padding(.leading, 4)
                panel(st)
            }
        }
        .padding(.horizontal, 14).padding(.top, 14)
    }

    private func panel(_ st: Station) -> some View {
        VStack(alignment: .leading, spacing: 6) {
            if st.trains.isEmpty {
                Text(board == nil ? loadingText : "No trains scheduled").font(.led(20)).ledGlow()
            }
            ForEach(Array(st.trains.enumerated()), id: \.offset) { i, t in
                let m = Fmt.minutes(t.time, now)
                HStack(spacing: 8) {
                    Text("\(i + 1).").font(.led(21)).ledGlow()
                    LedBullet(route: t.routeId, size: 24)
                    Text(Fmt.dest(t)).font(.led(21)).ledGlow().lineLimit(1).layoutPriority(1)
                    Leader()
                    Text(m == 0 ? "Now" : "\(m) min").font(.led(21)).ledGlow().fixedSize()
                }
            }
        }
        .padding(.horizontal, 12).padding(.vertical, 10)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(Color(white: 0.02))
        .overlay(RoundedRectangle(cornerRadius: 6).stroke(Color(white: 0.17), lineWidth: 6))
        .clipShape(RoundedRectangle(cornerRadius: 6))
    }
}

/// Dotted leader between a destination and its minutes.
struct Leader: View {
    var body: some View {
        GeometryReader { geo in
            Path { p in
                var x: CGFloat = 4
                while x < geo.size.width - 4 {
                    p.addEllipse(in: CGRect(x: x, y: geo.size.height / 2 + 3, width: 2, height: 2))
                    x += 6
                }
            }
            .fill(Palette.amberDim)
        }
        .frame(minWidth: 10, maxHeight: 20)
    }
}
