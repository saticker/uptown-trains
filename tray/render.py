"""Draws the tray icons and the pop-up board (Screen and LED styles) with Pillow.

Everything is drawn here so the same code renders on Windows and in tests; the app
only shows the resulting images.
"""
import os
import sys
import time
from datetime import datetime
from zoneinfo import ZoneInfo

from PIL import Image, ImageDraw, ImageFilter, ImageFont

NY = ZoneInfo("America/New_York")
ORANGE, YELLOW, BLUE, GREY = "#ff6319", "#fccc0a", "#0039a6", "#808183"
AMBER, AMBER_DIM = (255, 154, 31), (122, 74, 16)

BASE_DIR = getattr(sys, "_MEIPASS", os.path.dirname(os.path.abspath(__file__)))
WIN_FONTS = os.path.join(os.environ.get("WINDIR", r"C:\Windows"), "Fonts")

# Font search order: bundled fonts, Windows fonts, then UPTOWN_FONT_DIR (used for tests).
_FONT_FILES = {
    "regular": ["segoeui.ttf", "arial.ttf", "Inter-400.ttf", "DejaVuSans.ttf"],
    "semibold": ["seguisb.ttf", "segoeuib.ttf", "arialbd.ttf", "Inter-600.ttf", "DejaVuSans-Bold.ttf"],
    "bold": ["segoeuib.ttf", "arialbd.ttf", "Inter-800.ttf", "DejaVuSans-Bold.ttf"],
    "led": ["DotGothic16-Regular.ttf", "DotGothic16.ttf", "consola.ttf", "DejaVuSansMono.ttf"],
}
_cache = {}


def font(kind, size):
    key = (kind, round(size))
    if key in _cache:
        return _cache[key]
    dirs = [os.path.join(BASE_DIR, "fonts"), WIN_FONTS, os.environ.get("UPTOWN_FONT_DIR", ""),
            "/usr/share/fonts/truetype/dejavu"]
    for name in _FONT_FILES[kind]:
        for d in dirs:
            path = os.path.join(d, name)
            if d and os.path.exists(path):
                _cache[key] = ImageFont.truetype(path, key[1])
                return _cache[key]
    _cache[key] = ImageFont.load_default(key[1])
    return _cache[key]


def route_colours(route):
    r = route or ""
    if r and r in "BDFM":
        return ORANGE, "#ffffff"
    if r and r in "NQRW":
        return YELLOW, "#000000"
    if r and r in "ACE":
        return BLUE, "#ffffff"
    return GREY, "#ffffff"


def clock(t):
    return datetime.fromtimestamp(t, NY).strftime("%I:%M %p").lstrip("0")


def minutes(t, now):
    return max(0, int((t - now) // 60))


def upcoming(trains, now, n=2):
    return [t for t in (trains or []) if t["time"] >= now - 30][:n]


# ---------------------------------------------------------------- tray icons

def tray_icon(route_colour, text_colour, value, size=64):
    """A round icon with the minutes to the next train ('0' when arriving, '–' when unknown)."""
    img = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    d.ellipse((1, 1, size - 2, size - 2), fill=route_colour)
    text = str(value)
    fs = size * (0.66 if len(text) == 1 else 0.52 if len(text) == 2 else 0.4)
    f = font("bold", fs)
    d.text((size / 2, size / 2 + size * 0.02), text, font=f, fill=text_colour, anchor="mm")
    return img


# ---------------------------------------------------------------- pop-up board

def _fit(d, text, f, width):
    if d.textlength(text, font=f) <= width:
        return text
    while text and d.textlength(text + "…", font=f) > width:
        text = text[:-1]
    return text.rstrip() + "…"


def _bullet(d, cx, cy, r, route, f):
    bg, fg = route_colours(route)
    d.ellipse((cx - r, cy - r, cx + r, cy + r), fill=bg)
    d.text((cx, cy + r * 0.04), route or "?", font=f, fill=fg, anchor="mm")


SECTIONS = (("57 St–6 Av", "sixth", ["M"]), ("57 St–7 Av", "seventh", ["N", "Q"]))
WIDTH = 330


def board(data, style="screen", status="", now=None, scale=1.0, names=None):
    """Returns (image, hit_boxes). hit_boxes maps names to (x0, y0, x1, y1) in image pixels."""
    now = time.time() if now is None else now
    names = names or {}
    draw = _board_led if style == "led" else _board_screen
    return draw(data, status, now, scale, names)


def _dest(names, t):
    from gtfs import station
    return names.get(station(t.get("dest_stop_id")), "Uptown")


def _board_screen(data, status, now, s, names):
    W = int(WIDTH * s)
    H = int(380 * s)
    img = Image.new("RGB", (W, H), "#0d0d0d")
    d = ImageDraw.Draw(img)
    S = lambda v: v * s  # noqa: E731
    pad = S(14)
    # header
    f_h, f_via, f_t = font("bold", S(17)), font("semibold", S(13)), font("semibold", S(13))
    d.text((pad, S(24)), "Uptown", font=f_h, fill="#ffffff", anchor="ls")
    x = pad + d.textlength("Uptown ", font=f_h)
    d.text((x, S(24)), "to Lex/63 St", font=f_via, fill="#cfcfcf", anchor="ls")
    d.text((W - pad, S(24)), clock(now), font=f_t, fill="#cccccc", anchor="rs")
    d.rectangle((0, S(33), W, S(36)), fill="#ffffff")
    y = S(44)
    hits = {}
    for title, key, routes in SECTIONS:
        trains = upcoming(data and data.get(key), now)
        x0, x1 = S(8), W - S(8)
        rows_h = S(52) * max(1, len(trains))
        d.rounded_rectangle((x0, y, x1, y + S(30) + rows_h), radius=S(8), fill="#1e1f21")
        d.rounded_rectangle((x0, y, x1, y + S(30)), radius=S(8), fill="#000000", corners=(True, True, False, False))
        bx = x0 + S(18)
        shown = sorted(set(routes) | {t["route_id"] for t in trains if t["route_id"]})
        for r in shown:
            _bullet(d, bx, y + S(15), S(8), r, font("bold", S(10)))
            bx += S(20)
        d.text((bx - S(4), y + S(15)), title, font=font("bold", S(14)), fill="#ffffff", anchor="lm")
        ry = y + S(30)
        if not trains:
            msg = "No trains scheduled right now" if data else ("Loading…" if not status else "No data")
            d.text((x0 + S(12), ry + S(26)), msg, font=font("regular", S(13)), fill="#a9a9a9", anchor="lm")
        for i, t in enumerate(trains):
            if i:
                d.line((x0, ry, x1, ry), fill="#2e2f31", width=max(1, int(S(1))))
            cy = ry + S(26)
            _bullet(d, x0 + S(25), cy, S(15), t["route_id"], font("bold", S(17)))
            m = minutes(t["time"], now)
            right = x1 - S(10)
            if m == 0:
                d.text((right, cy + S(2)), "Now", font=font("bold", S(24)), fill="#ffd35c", anchor="rs")
                d.text((right, cy + S(16)), "Arriving", font=font("semibold", S(10)), fill="#a9a9a9", anchor="rs")
                mw = d.textlength("Now", font=font("bold", S(24)))
            else:
                d.text((right, cy + S(4)), str(m), font=font("bold", S(26)), fill="#ffffff", anchor="rs")
                d.text((right, cy + S(16)), "min", font=font("semibold", S(10)), fill="#a9a9a9", anchor="rs")
                mw = d.textlength(str(m), font=font("bold", S(26)))
            tx = x0 + S(50)
            dest = _fit(d, _dest(names, t), font("bold", S(15)), right - mw - S(10) - tx)
            d.text((tx, cy - S(2)), dest, font=font("bold", S(15)), fill="#ffffff", anchor="ls")
            d.text((tx, cy + S(14)), clock(t["time"]), font=font("regular", S(11)), fill="#a9a9a9", anchor="ls")
            ry += S(52)
        y = ry + S(8)
    # footer
    fy = y + S(10)
    f_f = font("regular", S(11))
    d.text((pad, fy), status, font=f_f, fill="#e5534b" if status.startswith("Couldn") else "#777777", anchor="lm")
    link = "Open full board ›"
    lw = d.textlength(link, font=f_f)
    d.text((W - pad, fy), link, font=f_f, fill="#9a9a9a", anchor="rm")
    hits["open"] = (W - pad - lw - S(6), fy - S(10), W, fy + S(10))
    H = int(fy + S(16))
    img = img.crop((0, 0, W, H))
    ImageDraw.Draw(img).rectangle((0, 0, W - 1, H - 1), outline="#333333")
    return img, hits


def _glow_text(img, xy, text, f, anchor, fill=AMBER, radius=3):
    """Amber text with a soft LED glow."""
    layer = Image.new("RGBA", img.size, (0, 0, 0, 0))
    ImageDraw.Draw(layer).text(xy, text, font=f, fill=fill + (200,), anchor=anchor)
    img.alpha_composite(layer.filter(ImageFilter.GaussianBlur(radius)))
    ImageDraw.Draw(img).text(xy, text, font=f, fill=fill + (255,), anchor=anchor)


def _board_led(data, status, now, s, names):
    W = int(WIDTH * s)
    H = int(420 * s)
    img = Image.new("RGBA", (W, H), (26, 26, 26, 255))
    d = ImageDraw.Draw(img)
    S = lambda v: v * s  # noqa: E731
    pad = S(12)
    # header
    f_h, f_via, f_t = font("led", S(22)), font("led", S(14)), font("led", S(17))
    _glow_text(img, (pad, S(28)), "Uptown", f_h, "ls")
    x = pad + d.textlength("Uptown ", font=f_h)
    _glow_text(img, (x, S(28)), "to Lex/63 St", f_via, "ls", fill=(230, 140, 30))
    _glow_text(img, (W - pad, S(28)), clock(now), f_t, "rs")
    d.rectangle((pad, S(35), W - pad, S(37)), fill=AMBER + (255,))
    y = S(46)
    hits = {}
    f_row, f_lbl = font("led", S(16)), font("bold", S(12))
    for title, key, _routes in SECTIONS:
        trains = upcoming(data and data.get(key), now)
        d.text((pad + S(2), y + S(8)), title, font=f_lbl, fill="#bbbbbb", anchor="lm")
        y += S(18)
        x0, x1 = pad, W - pad
        rows = max(1, len(trains))
        bh = S(14) + S(26) * rows
        d.rounded_rectangle((x0, y, x1, y + bh), radius=S(4), fill=(43, 43, 43, 255))
        ix0, iy0, ix1, iy1 = x0 + S(4), y + S(4), x1 - S(4), y + bh - S(4)
        d.rectangle((ix0, iy0, ix1, iy1), fill=(5, 5, 5, 255))
        step = max(3, int(S(3)))  # faint LED dot grid
        for gx in range(int(ix0) + 2, int(ix1), step):
            for gy in range(int(iy0) + 2, int(iy1), step):
                d.point((gx, gy), fill=(22, 22, 22, 255))
        ry = iy0 + S(16)
        if not trains:
            msg = "No trains scheduled" if data else ("Loading…" if not status else "No data")
            _glow_text(img, (ix0 + S(8), ry), msg, f_row, "lm")
        for i, t in enumerate(trains):
            m = minutes(t["time"], now)
            right_text = "Now" if m == 0 else f"{m} min"
            lx = ix0 + S(8)
            _glow_text(img, (lx, ry), f"{i + 1}.", f_row, "lm")
            cx = lx + S(30)
            r = S(9)
            d.ellipse((cx - r, ry - r, cx + r, ry + r), outline=AMBER + (255,), width=max(1, int(S(1.5))))
            _glow_text(img, (cx, ry + S(1)), t["route_id"] or "?", font("led", S(11)), "mm", radius=2)
            rw = d.textlength(right_text, font=f_row)
            tx = cx + r + S(6)
            room = ix1 - S(8) - rw - S(8) - tx
            dest = _fit(d, _dest(names, t), f_row, room)
            _glow_text(img, (tx, ry), dest, f_row, "lm")
            # dotted leader
            dx = tx + d.textlength(dest + " ", font=f_row)
            while dx < ix1 - S(8) - rw - S(6):
                d.ellipse((dx, ry + S(5), dx + S(1.6), ry + S(6.6)), fill=AMBER_DIM + (255,))
                dx += S(5)
            _glow_text(img, (ix1 - S(8), ry), right_text, f_row, "rm")
            ry += S(26)
        y += bh + S(6)
    fy = y + S(12)
    f_f = font("regular", S(11))
    d.text((pad, fy), status, font=f_f, fill="#e5534b" if status.startswith("Couldn") else "#777777", anchor="lm")
    link = "Open full board ›"
    lw = d.textlength(link, font=f_f)
    d.text((W - pad, fy), link, font=f_f, fill="#9a9a9a", anchor="rm")
    hits["open"] = (W - pad - lw - S(6), fy - S(10), W, fy + S(10))
    H = int(fy + S(16))
    img = img.crop((0, 0, W, H)).convert("RGB")
    ImageDraw.Draw(img).rectangle((0, 0, W - 1, H - 1), outline="#333333")
    return img, hits
