"""Generates Namesake's placeholder icons: sky-blue selection corners on warm
charcoal with a namesake line underneath — the capture and its name."""
from PIL import Image, ImageDraw
import os

OUT = os.path.expanduser("~/projects/namesake/Namesake.App/Assets")
os.makedirs(OUT, exist_ok=True)

CHARCOAL = (26, 25, 24, 255)      # PfBg #1A1918
INK = (214, 211, 200, 255)        # PfText #D6D3C8
ACCENT = (141, 184, 232, 255)     # PfAccent #8DB8E8


def rounded(draw, box, radius, fill):
    draw.rounded_rectangle(box, radius=radius, fill=fill)


def glyph(size):
    """The mark at a given pixel size, transparent background."""
    img = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    s = size / 256.0  # designed at 256

    # selection corners — four L brackets around an implied rectangle
    x0, y0, x1, y1 = 48 * s, 56 * s, 208 * s, 176 * s
    arm = 34 * s
    w = max(2, round(14 * s))  # stroke width
    for cx, cy, dx, dy in [
        (x0, y0, 1, 1), (x1, y0, -1, 1), (x0, y1, 1, -1), (x1, y1, -1, -1)
    ]:
        # horizontal arm
        hx0 = cx if dx > 0 else cx - arm
        d.rectangle([hx0, cy - w / 2, hx0 + arm, cy + w / 2], fill=ACCENT)
        # vertical arm
        vy0 = cy if dy > 0 else cy - arm
        d.rectangle([cx - w / 2, vy0, cx + w / 2, vy0 + arm], fill=ACCENT)

    # namesake line — the name, in warm ink, centered beneath
    lw = 96 * s
    lx0 = (size - lw) / 2
    ly = 200 * s
    lh = max(2, round(10 * s))
    rounded(d, [lx0, ly, lx0 + lw, ly + lh], lh / 2, INK)
    return img


def tile(size, bg=True):
    img = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    if bg:
        d = ImageDraw.Draw(img)
        rounded(d, [0, 0, size - 1, size - 1], int(size * 0.14), CHARCOAL)
    img.alpha_composite(glyph(size))
    return img


def save(img, name):
    img.save(os.path.join(OUT, name), "PNG")
    print(name)


# square tiles
for px, name in [
    (300, "Square150x150Logo.scale-200.png"),
    (88, "Square44x44Logo.scale-200.png"),
    (50, "StoreLogo.png"),
]:
    save(tile(px), name)

# small unplated (transparent, glyph only)
save(glyph(24), "Square44x44Logo.targetsize-24_altform-unplated.png")
save(glyph(48), "Square44x44Logo.targetsize-48_altform-lightunplated.png")
save(glyph(48), "LockScreenLogo.scale-200.png")

# wide + splash: glyph centered on transparent/charcoal
for name in ["Wide310x150Logo.scale-200.png", "SplashScreen.scale-200.png"]:
    img = Image.new("RGBA", (620, 300), (0, 0, 0, 0))
    g = glyph(200)
    img.alpha_composite(g, (210, 50))
    save(img, name)

# ico with several sizes
big = tile(256)
sizes = [(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)]
big.save(os.path.join(OUT, "AppIcon.ico"), "ICO", sizes=sizes)
print("AppIcon.ico")

# tray icon needs to read at 16px: plain glyph, no tile
glyph(32).save(os.path.join(OUT, "TrayIcon.ico"), "ICO", sizes=[(16, 16), (20, 20), (24, 24), (32, 32)])
print("TrayIcon.ico")
