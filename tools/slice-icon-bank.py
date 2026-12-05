"""Corta las planchas de iconos de design/buttons en PNG sueltos.

Cada plancha es una grilla de 5x4 iconos blancos sobre negro. El script
convierte la luminancia en alfa (blanco + transparencia), recorta cada icono a
su contenido, lo centra en un lienzo cuadrado de 256x256 con margen uniforme y
lo escribe en las tres carpetas que lo consumen:

- design/buttons/icons/            (fuente de verdad)
- studio-web/public/icons/buttons/ (Studio: /studio/icons/buttons/…)
- android/app/src/main/assets/icons/buttons/  (APK)
"""

import json
import os
import sys

from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SOURCE = os.path.join(ROOT, "design", "buttons")
TARGETS = [
    os.path.join(ROOT, "design", "buttons", "icons"),
    os.path.join(ROOT, "studio-web", "public", "icons", "buttons"),
    os.path.join(ROOT, "android", "app", "src", "main", "assets", "icons", "buttons"),
]

COLS = 5
ROWS = 4
SIZE = 256
MARGIN = 16  # px libres dentro de cada icono de 256
THRESHOLD = 40

SHEETS = [
    ("3e543d83-516c-47e7-a346-80869c648945.png", "power restart sleep lock unlock desktop laptop display-off fullscreen record settings sliders wrench shield-check fingerprint wifi wifi-off bluetooth usb battery"),
    ("4d552977-8bd3-43f3-82a2-480265965bd4.png", "browser tab-new tab-close external-link window-minimize split-view windows arrow-left arrow-right arrow-up arrow-down home search refresh globe link share bookmark star apps"),
    ("554f80f3-86bb-4f64-977e-5e540298a81b.png", "terminal code git-commit tune git-branch git-merge bug hammer video-play package database server cloud cloud-upload braces command keyboard cpu plug flask"),
    ("6026f5a2-1128-40a1-bba0-052fbcb7a34c.png", "mic mic-off volume-high volume-off volume-low volume-medium headphones headset play pause stop next prev shuffle repeat repeat-one music playlist heart audio-devices"),
    ("a533f193-9247-46c8-9091-6c6c0b4da488.png", "camera video broadcast record-dot layers clapper image brush palette crop film-cut magic text-frame waveform chat chats users phone mail bell"),
    ("bf703fb6-180a-4f26-b597-5e172b05e43b.png", "files clipboard-paste scissors clipboard undo redo save folder folder-open file-plus file-text trash download upload select text pencil marker archive contacts"),
    ("d6ed2c4f-c182-43c0-804a-7358c3e53537.png", "gamepad joystick trophy target sword dice rocket bolt flame gauge thermometer gpu ram hdd fan signal download-speed upload-speed activity chart"),
    ("ba090dfe-5c9d-488b-89e2-1d5eb9ce61db.png", "clock stopwatch alarm calendar checklist note notebook sun moon eye eye-off briefcase pin flag bulb calculator translate device-landscape link-devices phone-ring"),
]


def to_alpha(image: Image.Image) -> Image.Image:
    """Negro -> transparente, blanco -> blanco opaco (luminancia como alfa)."""
    grey = image.convert("L")
    white = Image.new("RGBA", image.size, (255, 255, 255, 0))
    white.putalpha(grey.point(lambda value: value if value >= THRESHOLD else 0))
    return white


def trim(image: Image.Image) -> Image.Image:
    bbox = image.getbbox()
    return image.crop(bbox) if bbox else image


def main() -> int:
    for target in TARGETS:
        os.makedirs(target, exist_ok=True)

    written = []
    for filename, names in SHEETS:
        path = os.path.join(SOURCE, filename)
        if not os.path.exists(path):
            print(f"falta {filename}", file=sys.stderr)
            return 1
        sheet = Image.open(path).convert("RGB")
        width, height = sheet.size
        cell_w = width / COLS
        cell_h = height / ROWS
        labels = names.split()
        if len(labels) != COLS * ROWS:
            print(f"{filename}: {len(labels)} nombres para {COLS * ROWS} celdas", file=sys.stderr)
            return 1

        for index, name in enumerate(labels):
            row, col = divmod(index, COLS)
            cell = sheet.crop(
                (
                    round(col * cell_w),
                    round(row * cell_h),
                    round((col + 1) * cell_w),
                    round((row + 1) * cell_h),
                )
            )
            icon = trim(to_alpha(cell))
            scale = min((SIZE - 2 * MARGIN) / icon.width, (SIZE - 2 * MARGIN) / icon.height)
            size = (max(1, round(icon.width * scale)), max(1, round(icon.height * scale)))
            icon = icon.resize(size, Image.LANCZOS)

            canvas = Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0))
            canvas.paste(icon, ((SIZE - icon.width) // 2, (SIZE - icon.height) // 2), icon)

            # Todos los trazos son blancos: gris + alfa pesa una fracción del RGBA
            # y se tiñe igual desde la app.
            shaded = Image.new("LA", (SIZE, SIZE), (255, 0))
            shaded.putalpha(canvas.getchannel("A"))

            for target in TARGETS:
                shaded.save(os.path.join(target, f"{name}.png"), optimize=True)
            written.append(name)

    index_file = os.path.join(ROOT, "studio-web", "src", "data", "iconBank.ts")
    with open(index_file, "w", encoding="utf-8", newline="\n") as handle:
        handle.write("// Generado por tools/slice-icon-bank.py. No editar a mano.\n")
        handle.write("export const ICON_BANK: string[] = [\n")
        for name in written:
            handle.write(f"  '{name}',\n")
        handle.write("];\n")

    print(json.dumps({"icons": len(written), "first": written[0], "last": written[-1]}, ensure_ascii=False))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
