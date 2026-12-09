"""Writes the app's .ico (used for the .exe): an orange and a yellow route circle."""
import sys

from PIL import Image, ImageDraw

out = sys.argv[1] if len(sys.argv) > 1 else "app.ico"
S = 256
img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
d = ImageDraw.Draw(img)
d.ellipse((8, 8, 168, 168), fill="#ff6319")
d.ellipse((88, 88, 248, 248), fill="#fccc0a", outline=(0, 0, 0, 0))
img.save(out, sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)])
print("wrote", out)
