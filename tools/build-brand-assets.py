"""Genera los derivados de marca a partir de design/brand.

- Studio: logo (marca 3x3, sin la tarjeta del favicon) y wordmark con fondo
  transparente.
- Android: capa foreground del ícono adaptativo (marca centrada en la zona
  segura, con el resto transparente).
"""

import os

from PIL import Image, ImageChops

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BRAND = os.path.join(ROOT, "design", "brand")
STUDIO = os.path.join(ROOT, "studio-web", "public", "brand")
ANDROID = os.path.join(ROOT, "android", "app", "src", "main", "res", "drawable-nodpi")


def _brightness_threshold(channel: Image.Image, low: int, high: int = 256) -> Image.Image:
    return channel.point(lambda value: 255 if low < value < high else 0)


def logo() -> Image.Image:
    """La marca 3x3 sola: grilla de fichas sin la tarjeta del favicon."""
    source = Image.open(os.path.join(BRAND, "favicon-source.png")).convert("RGBA")
    red, green, _ = source.convert("RGB").split()

    # Las fichas naranjas ubican la grilla: rojo alto y verde medio.
    orange = ImageChops.multiply(
        _brightness_threshold(red, 190),
        _brightness_threshold(green, 60, 175),
    )
    box = orange.getbbox()
    if box is None:
        return source

    inner = source.crop(box)
    rgb = inner.convert("RGB")
    pixels = rgb.load()
    background = pixels[0, 0]

    mask = Image.new("L", inner.size, 0)
    mask_pixels = mask.load()
    for y in range(inner.size[1]):
        for x in range(inner.size[0]):
            r, g, b = pixels[x, y]
            delta = max(abs(r - background[0]), abs(g - background[1]), abs(b - background[2]))
            mask_pixels[x, y] = 255 if delta > 18 else 0

    art = inner.copy()
    art.putalpha(mask)
    content = art.getbbox()
    return art.crop(content) if content else art


def wordmark() -> Image.Image:
    """Recorta el wordmark y vuelve transparente el fondo negro de la foto."""
    source = Image.open(os.path.join(BRAND, "wordmark-source.jpg")).convert("RGB")
    pixels = source.load()
    width, height = source.size
    background = pixels[4, 4]

    mask = Image.new("L", (width, height), 0)
    mask_pixels = mask.load()
    for y in range(height):
        for x in range(width):
            r, g, b = pixels[x, y]
            delta = max(abs(r - background[0]), abs(g - background[1]), abs(b - background[2]))
            mask_pixels[x, y] = 255 if delta > 18 else 0

    art = source.convert("RGBA")
    art.putalpha(mask)
    box = art.getbbox()
    return art.crop(box) if box else art


def adaptive_foreground(mark: Image.Image, size: int = 432) -> Image.Image:
    canvas = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    inner = round(size * 2 / 3)  # 66% = zona segura del ícono adaptativo
    art = mark.resize((inner, inner), Image.LANCZOS)
    canvas.alpha_composite(art, ((size - inner) // 2, (size - inner) // 2))
    return canvas


def main() -> int:
    os.makedirs(STUDIO, exist_ok=True)
    os.makedirs(ANDROID, exist_ok=True)

    mark = logo()
    print("mark", mark.size)

    square = Image.new("RGBA", (mark.width, mark.width), (0, 0, 0, 0))
    square.alpha_composite(mark, (0, (mark.width - mark.height) // 2))
    square.resize((512, 512), Image.LANCZOS).save(os.path.join(STUDIO, "logo.png"), optimize=True)

    text = wordmark()
    text.save(os.path.join(STUDIO, "wordmark.png"), optimize=True)
    print("wordmark", text.size)

    adaptive_foreground(mark).save(
        os.path.join(ANDROID, "ic_launcher_foreground.png"), optimize=True
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
