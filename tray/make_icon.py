"""Writes the app's .ico (used for the .exe): an orange and a yellow route circle, optionally labelled (e.g. "42")."""
import sys

from PIL import Image, ImageDraw, ImageFont

out = sys.argv[1] if len(sys.argv) > 1 else "app.ico"
label = sys.argv[2] if len(sys.argv) > 2 else ""
S = 256
img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
d = ImageDraw.Draw(img)
d.ellipse((8, 8, 168, 168), fill="#ff6319")
d.ellipse((88, 88, 248, 248), fill="#fccc0a", outline=(0, 0, 0, 0))
if label:
    for name in ("arialbd.ttf", "C:/Windows/Fonts/arialbd.ttf", "/usr/share/fonts/opentype/inter/Inter-ExtraBold.otf", "DejaVuSans-Bold.ttf"):
        try:
            font = ImageFont.truetype(name, 118)
            break
        except OSError:
            continue
    else:
        font = ImageFont.load_default()
    d.text((128, 132), label, font=font, fill="white", anchor="mm", stroke_width=13, stroke_fill=(13, 13, 13))
img.save(out, sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)])
print("wrote", out)
