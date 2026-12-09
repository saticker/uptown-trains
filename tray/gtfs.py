"""Minimal GTFS-Realtime reader and "next uptown trains" logic (mirrors ../gtfs.js).

No dependencies: reads only the protobuf fields this app needs.
"""
import time
import urllib.request

FEEDS = {
    "bdfm": "https://api-endpoint.mta.info/Dataservice/mtagtfsfeeds/nyct%2Fgtfs-bdfm",
    "nqrw": "https://api-endpoint.mta.info/Dataservice/mtagtfsfeeds/nyct%2Fgtfs-nqrw",
}

# GTFS stop IDs (N suffix = northbound / uptown platform).
SIXTH_57 = "B10N"   # 57 St (6 Av) - M
SEVENTH_57 = "R14N"  # 57 St-7 Av - N Q R W
LEX_63 = "B08N"     # Lexington Av/63 St - M Q


def station(stop_id):
    """Parent station ID: drop the N/S platform suffix."""
    return stop_id[:-1] if stop_id and stop_id[-1] in "NS" else stop_id


class _Reader:
    def __init__(self, buf, start=0, end=None):
        self.buf, self.pos, self.end = buf, start, len(buf) if end is None else end

    def varint(self):
        result, shift = 0, 0
        while True:
            if self.pos >= self.end:
                raise ValueError("Truncated varint")
            b = self.buf[self.pos]
            self.pos += 1
            result |= (b & 0x7F) << shift
            shift += 7
            if not b & 0x80:
                return result

    def span(self):
        n = self.varint()
        start = self.pos
        self.pos += n
        if self.pos > self.end:
            raise ValueError("Truncated field")
        return start, self.pos

    def skip(self, wt):
        if wt == 0:
            self.varint()
        elif wt == 1:
            self.pos += 8
        elif wt == 2:
            self.span()
        elif wt == 5:
            self.pos += 4
        else:
            raise ValueError(f"Unsupported wire type {wt}")

    def fields(self):
        """Yields (field_number, wire_type); the caller must read or skip each value."""
        while self.pos < self.end:
            key = self.varint()
            yield key >> 3, key & 7


def _sub(buf, span):
    return _Reader(buf, *span)


def _str(buf, span):
    return bytes(buf[span[0]:span[1]]).decode("utf-8", "replace")


def _event_time(buf, span):
    r, t = _sub(buf, span), None
    for f, wt in r.fields():
        if f == 2 and wt == 0:
            t = r.varint()
        else:
            r.skip(wt)
    return t


def _stop_update(buf, span):
    r, u = _sub(buf, span), {"stop_id": None, "arrival": None, "departure": None}
    for f, wt in r.fields():
        if f == 4 and wt == 2:
            u["stop_id"] = _str(buf, r.span())
        elif f == 2 and wt == 2:
            u["arrival"] = _event_time(buf, r.span())
        elif f == 3 and wt == 2:
            u["departure"] = _event_time(buf, r.span())
        else:
            r.skip(wt)
    return u


def _trip_update(buf, span):
    r, trip = _sub(buf, span), {"trip_id": None, "route_id": None, "stops": []}
    for f, wt in r.fields():
        if f == 1 and wt == 2:  # TripDescriptor
            d = _sub(buf, r.span())
            for df, dwt in d.fields():
                if df == 1 and dwt == 2:
                    trip["trip_id"] = _str(buf, d.span())
                elif df == 5 and dwt == 2:
                    trip["route_id"] = _str(buf, d.span())
                else:
                    d.skip(dwt)
        elif f == 2 and wt == 2:
            trip["stops"].append(_stop_update(buf, r.span()))
        else:
            r.skip(wt)
    return trip


def decode_feed(data):
    """Returns {"timestamp": int|None, "trips": [{"trip_id", "route_id", "stops": [...]}]}."""
    buf = memoryview(data)
    out = {"timestamp": None, "trips": []}
    r = _Reader(buf)
    for f, wt in r.fields():
        if f == 1 and wt == 2:  # header
            h = _sub(buf, r.span())
            for hf, hwt in h.fields():
                if hf == 3 and hwt == 0:
                    out["timestamp"] = h.varint()
                else:
                    h.skip(hwt)
        elif f == 2 and wt == 2:  # entity
            e = _sub(buf, r.span())
            for ef, ewt in e.fields():
                if ef == 3 and ewt == 2:
                    out["trips"].append(_trip_update(buf, e.span()))
                else:
                    e.skip(ewt)
        else:
            r.skip(wt)
    return out


def _when(s):
    return s["arrival"] if s["arrival"] is not None else s["departure"]


def next_trains(feed, stop_id, via_stop_id=None, now=None, count=2):
    """Next trains calling at stop_id, optionally only those that later call at via_stop_id."""
    now = time.time() if now is None else now
    results = []
    for trip in feed["trips"]:
        stops = trip["stops"]
        i = next((k for k, s in enumerate(stops) if s["stop_id"] == stop_id), None)
        if i is None:
            continue
        t = _when(stops[i])
        if t is None or t < now - 30:  # allow a train that is just pulling in
            continue
        if via_stop_id and not any(s["stop_id"] == via_stop_id for s in stops[i + 1:]):
            continue
        results.append({
            "route_id": trip["route_id"], "trip_id": trip["trip_id"], "time": t,
            "dest_stop_id": stops[-1]["stop_id"],
        })
    results.sort(key=lambda r: r["time"])
    return results[:count]


def fetch(feed_name, timeout=15):
    req = urllib.request.Request(FEEDS[feed_name], headers={"User-Agent": "uptown-trains-tray"})
    with urllib.request.urlopen(req, timeout=timeout) as res:
        return decode_feed(res.read())


def load_all(now=None):
    """Downloads both feeds; returns {"sixth": [...], "seventh": [...], "fetched_at": t}."""
    bdfm, nqrw = fetch("bdfm"), fetch("nqrw")
    now = time.time() if now is None else now
    return {
        "sixth": next_trains(bdfm, SIXTH_57, now=now, count=5),
        "seventh": next_trains(nqrw, SEVENTH_57, via_stop_id=LEX_63, now=now, count=5),
        "fetched_at": now,
    }
