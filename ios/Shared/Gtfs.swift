// Minimal GTFS-Realtime reader and "next uptown trains" logic (mirrors ../../gtfs.js).
// No dependencies: reads only the protobuf fields this app needs.
import Foundation

struct Train: Hashable, Codable {
    let routeId: String
    let tripId: String
    let destStopId: String
    let time: Date // predicted arrival at the station asked for
}

struct Board: Codable {
    var sixth: [Train]
    var seventh: [Train]
    var fetchedAt: Date
}

enum Gtfs {
    static let bdfmURL = URL(string: "https://api-endpoint.mta.info/Dataservice/mtagtfsfeeds/nyct%2Fgtfs-bdfm")!
    static let nqrwURL = URL(string: "https://api-endpoint.mta.info/Dataservice/mtagtfsfeeds/nyct%2Fgtfs-nqrw")!

    // GTFS stop IDs (N suffix = northbound / uptown platform).
    static let sixth57 = "B10N"   // 57 St (6 Av) - M
    static let seventh57 = "R14N" // 57 St-7 Av - N Q R W
    static let lex63 = "B08N"     // Lexington Av/63 St - M Q

    /// Parent station ID: drops the N/S platform suffix.
    static func station(_ stopId: String) -> String {
        if let last = stopId.last, last == "N" || last == "S" { return String(stopId.dropLast()) }
        return stopId
    }

    struct StopUpdate {
        var stopId = ""
        var arrival: Int64?
        var departure: Int64?
        var when: Int64? { arrival ?? departure }
    }

    struct Trip {
        var tripId = ""
        var routeId = ""
        var stops: [StopUpdate] = []
    }

    struct Feed {
        var timestamp: Int64?
        var trips: [Trip] = []
    }

    enum DecodeError: Error { case truncated, unsupportedWireType(Int) }

    struct Reader {
        let buf: [UInt8]
        var pos: Int
        let end: Int

        mutating func varint() throws -> UInt64 {
            var result: UInt64 = 0
            var shift: UInt64 = 0
            while true {
                guard pos < end else { throw DecodeError.truncated }
                let b = buf[pos]
                pos += 1
                result |= UInt64(b & 0x7F) << shift
                if b & 0x80 == 0 { return result }
                shift += 7
                if shift > 63 { throw DecodeError.truncated }
            }
        }

        mutating func sub() throws -> Reader {
            let len = Int(try varint())
            let start = pos
            pos += len
            guard len >= 0, pos <= end else { throw DecodeError.truncated }
            return Reader(buf: buf, pos: start, end: pos)
        }

        mutating func string() throws -> String {
            let r = try sub()
            return String(decoding: buf[r.pos..<r.end], as: UTF8.self)
        }

        mutating func skip(_ wireType: Int) throws {
            switch wireType {
            case 0: _ = try varint()
            case 1: pos += 8
            case 2: _ = try sub()
            case 5: pos += 4
            default: throw DecodeError.unsupportedWireType(wireType)
            }
        }

        /// The next (field number, wire type), or nil at the end of this message.
        mutating func next() throws -> (Int, Int)? {
            guard pos < end else { return nil }
            let key = try varint()
            return (Int(key >> 3), Int(key & 7))
        }
    }

    private static func eventTime(_ r: inout Reader) throws -> Int64? {
        var t: Int64?
        while let (f, wt) = try r.next() {
            if f == 2 && wt == 0 { t = Int64(bitPattern: try r.varint()) } else { try r.skip(wt) }
        }
        return t
    }

    private static func stopUpdate(_ r: inout Reader) throws -> StopUpdate {
        var u = StopUpdate()
        while let (f, wt) = try r.next() {
            switch (f, wt) {
            case (4, 2): u.stopId = try r.string()
            case (2, 2): var s = try r.sub(); u.arrival = try eventTime(&s)
            case (3, 2): var s = try r.sub(); u.departure = try eventTime(&s)
            default: try r.skip(wt)
            }
        }
        return u
    }

    private static func trip(_ r: inout Reader) throws -> Trip {
        var t = Trip()
        while let (f, wt) = try r.next() {
            switch (f, wt) {
            case (1, 2): // TripDescriptor
                var d = try r.sub()
                while let (df, dwt) = try d.next() {
                    switch (df, dwt) {
                    case (1, 2): t.tripId = try d.string()
                    case (5, 2): t.routeId = try d.string()
                    default: try d.skip(dwt)
                    }
                }
            case (2, 2):
                var s = try r.sub()
                t.stops.append(try stopUpdate(&s))
            default: try r.skip(wt)
            }
        }
        return t
    }

    static func decode(_ data: [UInt8]) throws -> Feed {
        var feed = Feed()
        var r = Reader(buf: data, pos: 0, end: data.count)
        while let (f, wt) = try r.next() {
            switch (f, wt) {
            case (1, 2): // header
                var h = try r.sub()
                while let (hf, hwt) = try h.next() {
                    if hf == 3 && hwt == 0 { feed.timestamp = Int64(bitPattern: try h.varint()) } else { try h.skip(hwt) }
                }
            case (2, 2): // entity
                var e = try r.sub()
                while let (ef, ewt) = try e.next() {
                    if ef == 3 && ewt == 2 { var t = try e.sub(); feed.trips.append(try trip(&t)) } else { try e.skip(ewt) }
                }
            default: try r.skip(wt)
            }
        }
        return feed
    }

    /// Next trains calling at stopId, optionally only those that later call at viaStopId.
    static func nextTrains(_ feed: Feed, stop stopId: String, via viaStopId: String? = nil,
                           now: Date, count: Int = 2) -> [Train] {
        let nowS = now.timeIntervalSince1970
        var results: [Train] = []
        for trip in feed.trips {
            guard let i = trip.stops.firstIndex(where: { $0.stopId == stopId }),
                  let t = trip.stops[i].when, Double(t) >= nowS - 30 else { continue } // allow a train pulling in
            if let via = viaStopId, !trip.stops[(i + 1)...].contains(where: { $0.stopId == via }) { continue }
            results.append(Train(routeId: trip.routeId, tripId: trip.tripId,
                                 destStopId: trip.stops.last?.stopId ?? "",
                                 time: Date(timeIntervalSince1970: TimeInterval(t))))
        }
        return Array(results.sorted { $0.time < $1.time }.prefix(count))
    }

    private static func download(_ url: URL) async throws -> [UInt8] {
        var req = URLRequest(url: url, cachePolicy: .reloadIgnoringLocalCacheData, timeoutInterval: 15)
        req.setValue("uptown-trains-ios", forHTTPHeaderField: "User-Agent")
        let (data, response) = try await URLSession.shared.data(for: req)
        if let http = response as? HTTPURLResponse, http.statusCode != 200 { throw URLError(.badServerResponse) }
        return [UInt8](data)
    }

    /// Downloads both feeds and picks the trains for each station.
    static func load() async throws -> Board {
        async let bdfm = download(bdfmURL)
        async let nqrw = download(nqrwURL)
        let (b, n) = try await (decode(bdfm), decode(nqrw))
        let now = Date()
        return Board(sixth: nextTrains(b, stop: sixth57, now: now, count: 5),
                     seventh: nextTrains(n, stop: seventh57, via: lex63, now: now, count: 5),
                     fetchedAt: now)
    }
}

extension Board {
    /// Believable sample data for widget placeholders and previews.
    static func sample(_ now: Date) -> Board {
        func t(_ r: String, _ s: Double, _ dest: String) -> Train {
            Train(routeId: r, tripId: "\(r)\(s)", destStopId: dest, time: now.addingTimeInterval(s))
        }
        return Board(sixth: [t("M", 150, "G08N"), t("M", 870, "G08N")],
                     seventh: [t("Q", 200, "Q05N"), t("N", 560, "Q05N")],
                     fetchedAt: now)
    }
}
