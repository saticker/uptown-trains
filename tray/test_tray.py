"""Checks the feed decoder, train selection and drawing with a hand-built feed (no network)."""
import json
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import gtfs    # noqa: E402
import render  # noqa: E402


def varint(n):
    out = []
    while True:
        b = n & 0x7F
        n >>= 7
        out.append(b | (0x80 if n else 0))
        if not n:
            return out


def key(f, wt): return varint(f * 8 + wt)
def vfield(f, n): return key(f, 0) + varint(n)
def lfield(f, b): return key(f, 2) + varint(len(b)) + list(b)
def sfield(f, s): return lfield(f, s.encode())


def stu(stop, t): return lfield(2, sfield(4, stop) + lfield(2, vfield(2, t)) + lfield(3, vfield(2, t + 30)))


def trip(tid, route, stops):
    desc = lfield(1, sfield(1, tid) + sfield(5, route))
    return lfield(2, sfield(1, tid) + lfield(3, desc + sum((stu(s, t) for s, t in stops), [])))


now = 1_765_000_000  # > 2**31: exercises 64-bit times
feed = bytes(
    lfield(1, sfield(1, "1.0") + vfield(3, now))
    + trip("F1", "M", [("B10N", now + 600), ("B08N", now + 780), ("G08N", now + 2400)])
    + trip("F2", "M", [("B10N", now + 120), ("B08N", now + 300), ("G08N", now + 2000)])
    + trip("F0", "M", [("B10N", now - 300)])
    + trip("Fs", "M", [("B10S", now + 60)])
    + trip("N1", "N", [("R14N", now + 60), ("R13N", now + 200)])
    + trip("Q1", "Q", [("R14N", now + 240), ("B08N", now + 400), ("Q05N", now + 900)])
    + trip("N2", "N", [("R14N", now + 500), ("B08N", now + 660), ("Q05N", now + 1200)])
)

f = gtfs.decode_feed(feed)
assert f["timestamp"] == now, f["timestamp"]
assert len(f["trips"]) == 7

sixth = gtfs.next_trains(f, gtfs.SIXTH_57, now=now)
assert [t["trip_id"] for t in sixth] == ["F2", "F1"], sixth
assert sixth[0]["dest_stop_id"] == "G08N"

seventh = gtfs.next_trains(f, gtfs.SEVENTH_57, via_stop_id=gtfs.LEX_63, now=now)
assert [t["trip_id"] for t in seventh] == ["Q1", "N2"], seventh
assert gtfs.station("Q05N") == "Q05"

names = json.load(open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "stations.json"), encoding="utf-8"))
assert names["G08"] == "Forest Hills-71 Av"

data = {"sixth": sixth, "seventh": seventh, "fetched_at": now}
for style in ("screen", "led"):
    img, hits = render.board(data, style, "Updated just now", now=now, scale=1.5, names=names)
    assert img.width == int(render.WIDTH * 1.5) and img.height > 150, img.size
    assert "open" in hits
for v in (0, 7, 14, "–"):
    assert render.tray_icon(render.ORANGE, "#fff", v).size == (64, 64)
assert render.minutes(now + 59, now) == 0 and render.minutes(now + 60, now) == 1

print("tray: all checks passed")
