"""Draws the app's icon: a ship over a planet's edge, with an arrow that leads out.

Run: python -I tools\\make_icon.py  (needs Pillow 13). Writes src/ShipExport.App/Assets/sf-ship-export.ico and
packaging/linux/icons/hicolor/<size>/apps/sf-ship-export.png. Both are in the repository, so a build doesn't need this.
The tile and its colors are those of BejView's and SF Content Explorer's icons.
"""
import os

from PIL import Image, ImageDraw

ROOT = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
NAME = "sf-ship-export"
ICO = os.path.join(ROOT, "src", "ShipExport.App", "Assets", NAME + ".ico")
LINUX = os.path.join(ROOT, "packaging", "linux", "icons", "hicolor")
ICO_SIZES = (16, 20, 24, 32, 40, 48, 64, 128, 256)
LINUX_SIZES = (16, 22, 24, 32, 48, 64, 128, 256, 512)
TILE, PLANET, HULL, WING, FOUND, ORBIT = (30, 33, 48, 255), (52, 60, 88, 255), (230, 233, 240, 255), (150, 158, 180, 255), (255, 196, 61, 255), (126, 168, 232, 255)

# half of the ship seen from above, bow up, in a box from 0 to 1; the other half is its mirror image
HALF = [(0.50, 0.04), (0.58, 0.16), (0.60, 0.40), (0.64, 0.46), (0.64, 0.84), (0.50, 0.84)]
HALF_WING = [(0.62, 0.42), (0.92, 0.62), (0.92, 0.80), (0.62, 0.72)]


def draw(size: int) -> Image.Image:
    s = size * 8
    img = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    d.rounded_rectangle([0, 0, s - 1, s - 1], radius=s * 0.22, fill=TILE)
    ship = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    sd = ImageDraw.Draw(ship)
    box = 0.86 if size <= 24 else 0.76
    at = lambda x, y: (s * (0.5 + (x - 0.5) * box), s * (0.5 + (y - 0.47) * box))
    for shape, color in ((HALF_WING, WING), (HALF, HULL)):
        for side in (1, -1):
            sd.polygon([at(0.5 + side * (x - 0.5), y) for x, y in shape], fill=color)
    sd.polygon([at(0.46, 0.18), at(0.54, 0.18), at(0.55, 0.30), at(0.45, 0.30)], fill=ORBIT)
    for x in (0.40, 0.60):
        sd.polygon([at(x - 0.05, 0.86), at(x + 0.05, 0.86), at(x, 1.0)], fill=FOUND)
    if size > 24:
        d.ellipse([s * 0.42, s * 0.60, s * 1.5, s * 1.68], fill=PLANET)
        mask = Image.new("L", (s, s), 0)
        ImageDraw.Draw(mask).rounded_rectangle([0, 0, s - 1, s - 1], radius=s * 0.22, fill=255)
        img.putalpha(mask)
    img.alpha_composite(ship.rotate(-38, Image.BICUBIC))
    return img.resize((size, size), Image.LANCZOS)


def main() -> int:
    os.makedirs(os.path.dirname(ICO), exist_ok=True)
    images = [draw(n) for n in ICO_SIZES]
    images[-1].save(ICO, sizes=[(n, n) for n in ICO_SIZES], append_images=images[:-1])
    for n in LINUX_SIZES:
        folder = os.path.join(LINUX, f"{n}x{n}", "apps")
        os.makedirs(folder, exist_ok=True)
        draw(n).save(os.path.join(folder, NAME + ".png"))
    print("wrote", ICO, "and", LINUX)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
