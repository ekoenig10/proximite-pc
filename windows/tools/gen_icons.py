"""Génère le glyphe Proximité PC (cadenas + onde) et les tailles demandées."""
from __future__ import annotations

import math
import os
from PIL import Image, ImageDraw

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
WIN = os.path.join(ROOT, "windows", "ProximitePC", "Assets")
DOCS = os.path.join(ROOT, "docs", "assets")
CAP = r"C:\Users\e.koenig\Desktop\Outils\ble-proximite\captures-design"
AND = os.path.join(ROOT, "android", "app", "src", "main", "res")

BG = (0x1E, 0x3A, 0x5F, 255)
WHITE = (255, 255, 255, 255)


def ensure_dirs() -> None:
    for p in (
        WIN,
        DOCS,
        CAP,
        os.path.join(AND, "mipmap-anydpi-v26"),
        os.path.join(AND, "drawable"),
        os.path.join(AND, "color"),
        os.path.join(AND, "mipmap-xxxhdpi"),
    ):
        os.makedirs(p, exist_ok=True)


def draw_glyph(
    draw: ImageDraw.ImageDraw,
    size: int,
    *,
    simplified: bool = False,
    color=WHITE,
    cx: float | None = None,
    cy: float | None = None,
    scale: float = 1.0,
) -> None:
    """Dessine cadenas + onde, centrés ensemble (bbox commune)."""
    if cy is None:
        cy = size / 2
    s = size * scale
    sw = max(1.5, s * (2.0 / 24.0))

    # Géométrie relative au centre du cadenas, puis recentrage du motif complet.
    arch_w = s * 0.34
    arch_h = s * 0.28
    bw, bh = s * 0.52, s * 0.42
    wave_len = s * 0.22
    wave_gap = s * 0.06
    if cx is None:
        # Centre optique du glyphe (cadenas + onde), pas seulement du cadenas.
        cx = size / 2 - (wave_gap + wave_len) / 2

    arch_top = cy - s * 0.38
    body_top = cy - s * 0.08
    x0, x1 = cx - arch_w / 2, cx + arch_w / 2
    draw.line([(x0, body_top), (x0, arch_top + arch_h * 0.35)], fill=color, width=int(round(sw)))
    draw.line([(x1, body_top), (x1, arch_top + arch_h * 0.35)], fill=color, width=int(round(sw)))
    bbox = [x0 - sw / 2, arch_top, x1 + sw / 2, arch_top + arch_h]
    draw.arc(bbox, 200, 340, fill=color, width=int(round(sw)))

    body = [cx - bw / 2, body_top, cx + bw / 2, body_top + bh]
    radius = max(1, int(s * 0.06))
    draw.rounded_rectangle(body, radius=radius, outline=color, width=int(round(sw)))
    if not simplified:
        r = max(1.2, s * 0.045)
        draw.ellipse(
            [cx - r, body_top + bh * 0.32 - r, cx + r, body_top + bh * 0.32 + r],
            outline=color,
            width=max(1, int(sw * 0.7)),
        )
        stem_h = bh * 0.18
        draw.line(
            [
                (cx, body_top + bh * 0.32 + r * 0.6),
                (cx, body_top + bh * 0.32 + r * 0.6 + stem_h),
            ],
            fill=color,
            width=max(1, int(sw * 0.7)),
        )

    wx = cx + bw / 2 + wave_gap
    wy = cy + s * 0.02
    pts = []
    for i in range(12):
        t = i / 11
        x = wx + t * wave_len
        y = wy + math.sin(t * math.pi) * (-s * 0.10)
        pts.append((x, y))
    if len(pts) >= 2:
        draw.line(pts, fill=color, width=int(round(sw)), joint="curve")


def draw_glyph_16(draw: ImageDraw.ImageDraw, color=WHITE) -> None:
    """Icône 16×16 pixel-perfect (coordonnées entières, pas un downscale 256)."""
    # Fond déjà peint. Glyphe blanc centré : cadenas 7×8 + onde 4 px.
    # Cadenas corps (x=3..9, y=6..13), anse (x=4,8 y=3..6), onde (x=11..14, y=8..10).
    # Anse
    draw.point((4, 4), fill=color)
    draw.point((4, 5), fill=color)
    draw.point((5, 3), fill=color)
    draw.point((6, 3), fill=color)
    draw.point((7, 3), fill=color)
    draw.point((8, 4), fill=color)
    draw.point((8, 5), fill=color)
    # Corps
    for x in range(3, 10):
        draw.point((x, 6), fill=color)
        draw.point((x, 13), fill=color)
    for y in range(7, 13):
        draw.point((3, y), fill=color)
        draw.point((9, y), fill=color)
    # Serrure
    draw.point((6, 9), fill=color)
    draw.point((6, 10), fill=color)
    # Onde (à droite, motif centré globalement ~x 3..14)
    draw.point((11, 9), fill=color)
    draw.point((12, 8), fill=color)
    draw.point((13, 9), fill=color)
    draw.point((14, 10), fill=color)


def make_app_icon(size: int, simplified: bool | None = None) -> Image.Image:
    if simplified is None:
        simplified = size <= 20
    img = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    draw = ImageDraw.Draw(img)
    rr = max(2, int(size * 0.18))
    draw.rounded_rectangle([0, 0, size - 1, size - 1], radius=rr, fill=BG)
    if size == 16:
        draw_glyph_16(draw, color=WHITE)
    else:
        draw_glyph(draw, size, simplified=simplified, color=WHITE, scale=0.78)
    return img


def make_adaptive_fg(size: int = 432) -> Image.Image:
    img = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    draw = ImageDraw.Draw(img)
    draw_glyph(draw, size, simplified=False, color=WHITE, scale=0.42)
    return img


def save_ico(path: str, sizes=(16, 20, 32, 48, 256)) -> None:
    images = [make_app_icon(s) for s in sizes]
    images[0].save(
        path,
        format="ICO",
        sizes=[(im.width, im.height) for im in images],
        append_images=images[1:],
    )


def planche(bg, name: str) -> None:
    pad = 24
    gap = 28
    sizes = [16, 20, 32, 48, 256]
    row_h = 256
    w = pad * 2 + sum(sizes) + gap * (len(sizes) - 1)
    h = pad * 2 + row_h + 40
    canvas = Image.new("RGBA", (w, h), bg)
    d = ImageDraw.Draw(canvas)
    x = pad
    for s in sizes:
        im = make_app_icon(s)
        yy = pad + (row_h - s) // 2
        canvas.alpha_composite(im, (x, yy))
        label_c = (90, 90, 90, 255) if bg[0] > 128 else (200, 200, 200, 255)
        d.text((x, pad + row_h + 8), str(s), fill=label_c)
        x += s + gap
    canvas.save(os.path.join(CAP, name))


def write_text(path: str, content: str) -> None:
    with open(path, "w", encoding="utf-8") as f:
        f.write(content)


def main() -> None:
    ensure_dirs()
    for s in (16, 20, 32, 48, 256):
        im = make_app_icon(s)
        im.save(os.path.join(WIN, f"proximitepc-mark-{s}.png"))
        im.save(os.path.join(DOCS, f"proximitepc-{s}.png"))
    make_app_icon(256).save(os.path.join(WIN, "proximitepc-mark-256.png"))
    save_ico(os.path.join(WIN, "ProximitePC.ico"))

    write_text(
        os.path.join(WIN, "proximitepc-mark.svg"),
        """<?xml version="1.0" encoding="UTF-8"?>
<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 256 256">
  <rect width="256" height="256" rx="46" fill="#1E3A5F"/>
  <path d="M88 118 V92 A40 40 0 0 1 168 92 V118" fill="none" stroke="#FFFFFF" stroke-width="16" stroke-linecap="round"/>
  <rect x="72" y="110" width="112" height="92" rx="14" fill="none" stroke="#FFFFFF" stroke-width="16"/>
  <circle cx="128" cy="148" r="10" fill="none" stroke="#FFFFFF" stroke-width="10"/>
  <line x1="128" y1="158" x2="128" y2="178" stroke="#FFFFFF" stroke-width="10" stroke-linecap="round"/>
  <path d="M190 140 C204 120, 220 120, 234 140" fill="none" stroke="#FFFFFF" stroke-width="14" stroke-linecap="round"/>
</svg>
""",
    )

    planche((0xF3, 0xF3, 0xF3, 255), "planche-icones-clair.png")
    planche((0x1C, 0x1C, 0x1C, 255), "planche-icones-sombre.png")

    make_adaptive_fg(432).save(os.path.join(AND, "mipmap-xxxhdpi", "ic_launcher_foreground.png"))
    make_app_icon(192).save(os.path.join(AND, "mipmap-xxxhdpi", "ic_launcher.png"))

    write_text(
        os.path.join(AND, "drawable", "ic_proxkey.xml"),
        """<?xml version="1.0" encoding="utf-8"?>
<vector xmlns:android="http://schemas.android.com/apk/res/android"
    android:width="24dp" android:height="24dp"
    android:viewportWidth="24" android:viewportHeight="24">
    <path
        android:pathData="M8,11 L8,8.2 A4,4 0 0 1 16,8.2 L16,11"
        android:strokeWidth="2"
        android:strokeColor="#FFFFFFFF"
        android:fillColor="#00000000"
        android:strokeLineCap="round"/>
    <path
        android:pathData="M6.5,10.5 h11 a1.5,1.5 0 0 1 1.5,1.5 v7 a1.5,1.5 0 0 1 -1.5,1.5 h-11 a1.5,1.5 0 0 1 -1.5,-1.5 v-7 a1.5,1.5 0 0 1 1.5,-1.5 z"
        android:strokeWidth="2"
        android:strokeColor="#FFFFFFFF"
        android:fillColor="#00000000"/>
    <path
        android:pathData="M18.5,13.5 C20,11.5 21.5,11.5 23,13.5"
        android:strokeWidth="2"
        android:strokeColor="#FFFFFFFF"
        android:fillColor="#00000000"
        android:strokeLineCap="round"/>
</vector>
""",
    )
    write_text(
        os.path.join(AND, "drawable", "ic_launcher_foreground.xml"),
        """<?xml version="1.0" encoding="utf-8"?>
<vector xmlns:android="http://schemas.android.com/apk/res/android"
    android:width="108dp" android:height="108dp"
    android:viewportWidth="108" android:viewportHeight="108">
    <path android:pathData="M40,54 L40,44 A14,14 0 0 1 68,44 L68,54"
        android:strokeWidth="5" android:strokeColor="#FFFFFFFF" android:fillColor="#00000000" android:strokeLineCap="round"/>
    <path android:pathData="M36,52 h36 a4,4 0 0 1 4,4 v26 a4,4 0 0 1 -4,4 h-36 a4,4 0 0 1 -4,-4 v-26 a4,4 0 0 1 4,-4 z"
        android:strokeWidth="5" android:strokeColor="#FFFFFFFF" android:fillColor="#00000000"/>
    <path android:pathData="M72,60 C78,52 84,52 90,60"
        android:strokeWidth="5" android:strokeColor="#FFFFFFFF" android:fillColor="#00000000" android:strokeLineCap="round"/>
</vector>
""",
    )
    write_text(
        os.path.join(AND, "drawable", "ic_launcher_monochrome.xml"),
        """<?xml version="1.0" encoding="utf-8"?>
<vector xmlns:android="http://schemas.android.com/apk/res/android"
    android:width="108dp" android:height="108dp"
    android:viewportWidth="108" android:viewportHeight="108">
    <path android:pathData="M40,54 L40,44 A14,14 0 0 1 68,44 L68,54"
        android:strokeWidth="5" android:strokeColor="#FF000000" android:fillColor="#00000000" android:strokeLineCap="round"/>
    <path android:pathData="M36,52 h36 a4,4 0 0 1 4,4 v26 a4,4 0 0 1 -4,4 h-36 a4,4 0 0 1 -4,-4 v-26 a4,4 0 0 1 4,-4 z"
        android:strokeWidth="5" android:strokeColor="#FF000000" android:fillColor="#00000000"/>
    <path android:pathData="M72,60 C78,52 84,52 90,60"
        android:strokeWidth="5" android:strokeColor="#FF000000" android:fillColor="#00000000" android:strokeLineCap="round"/>
</vector>
""",
    )
    write_text(
        os.path.join(AND, "drawable", "ic_launcher_background.xml"),
        """<?xml version="1.0" encoding="utf-8"?>
<vector xmlns:android="http://schemas.android.com/apk/res/android"
    android:width="108dp" android:height="108dp"
    android:viewportWidth="108" android:viewportHeight="108">
    <path android:fillColor="#1E3A5F" android:pathData="M0,0h108v108h-108z"/>
</vector>
""",
    )
    write_text(
        os.path.join(AND, "color", "ic_launcher_background.xml"),
        """<?xml version="1.0" encoding="utf-8"?>
<resources>
    <color name="ic_launcher_background">#1E3A5F</color>
</resources>
""",
    )
    write_text(
        os.path.join(AND, "mipmap-anydpi-v26", "ic_launcher.xml"),
        """<?xml version="1.0" encoding="utf-8"?>
<adaptive-icon xmlns:android="http://schemas.android.com/apk/res/android">
    <background android:drawable="@drawable/ic_launcher_background"/>
    <foreground android:drawable="@drawable/ic_launcher_foreground"/>
    <monochrome android:drawable="@drawable/ic_launcher_monochrome"/>
</adaptive-icon>
""",
    )
    print("OK", WIN)


if __name__ == "__main__":
    main()
