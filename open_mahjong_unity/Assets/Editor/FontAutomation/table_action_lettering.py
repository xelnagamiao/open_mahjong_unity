"""Bake tintable, whole-caption action lettering into compact two-layer atlases.

Input is exported by Unity using the very same registered/localized captions as the
player. The original three hand-made call glyphs live in the separate Announcements atlas.
"""
import json
import sys
from pathlib import Path
from functools import lru_cache
from io import BytesIO
import unicodedata

from fontTools.ttLib import TTFont
from PIL import Image, ImageDraw, ImageFilter, ImageFont

ASSETS = Path("Assets")
TARGET = ASSETS / "Resources/TableActionEffects/Lettering"
FONT_FILES = {
    "Ma Shan Zheng": ASSETS / "font/Ma_Shan_Zheng/MaShanZheng-Regular.ttf",
    "LXGW WenKai TC": ASSETS / "Resources/ActionButtons/TableCaptionKai-Regular.ttf",
    "Libertinus Serif": ASSETS / "Resources/ActionButtons/LibertinusSerif-SemiBoldItalic.ttf",
    "Source Han Sans JP": ASSETS / "Resources/Localization/FontSources/SourceHanSansJP-Regular.otf",
    "Source Han Sans SC": ASSETS / "font/思源黑体/SourceHanSansSC-Regular.otf",
}
SCALE = 2
GUTTER = 4


@lru_cache(None)
def cmap(name):
    with TTFont(FONT_FILES[name], lazy=True) as font:
        return font.getBestCmap()


@lru_cache(None)
def raster_font(name, size):
    return ImageFont.truetype(str(FONT_FILES[name]), size)


def covers(name, text):
    return all(c.isspace() or unicodedata.category(c) in ("Cf", "Cc")
               or ord(c) in cmap(name) for c in text)


def face_for(text, language):
    if language in (0, 1):
        candidates = ["Ma Shan Zheng", "LXGW WenKai TC"]
    elif language == 6:
        candidates = ["Source Han Sans JP", "Source Han Sans SC"]
    else:
        candidates = ["Libertinus Serif", "Source Han Sans SC", "Source Han Sans JP"]
    for name in candidates:
        if covers(name, text):
            return name
    raise ValueError(f"Missing whole-caption font: {language} / {text}")


def lettering(text, language):
    name = face_for(text, language)
    chinese = language in (0, 1)
    cjk = chinese or (language == 6 and any(ord(c) >= 0x3000 for c in text))
    factor = .88 if cjk and len(text) == 2 else .93 if cjk and len(text) == 3 else 1
    size = round((90 if chinese else 64) * SCALE)
    # Match the existing action view: 239x97 optical-centred caption and
    # two/three-character scaling, with tightly spaced English lines.
    lines = text.splitlines()
    canvas = Image.new("L", (920, 345))
    pen = ImageDraw.Draw(canvas)
    while size > 18:
        font = raster_font(name, size)
        boxes = [pen.textbbox((0, 0), line, font=font, anchor="ls") for line in lines]
        pitch = size - 18
        top = min(box[1] + i * pitch for i, box in enumerate(boxes))
        bottom = max(box[3] + i * pitch for i, box in enumerate(boxes))
        if max(b[2] - b[0] for b in boxes) <= 239 * SCALE and bottom - top <= 97 * SCALE:
            break
        size -= 1
    baseline = canvas.height / 2 + SCALE - (top + bottom) / 2
    for i, (line, box) in enumerate(zip(lines, boxes)):
        pen.text((canvas.width / 2 - (box[0] + box[2]) / 2, baseline + i * pitch),
                 line, font=font, fill=255, anchor="ls")
    if not canvas.getbbox():
        raise ValueError(f"Empty glyph image: {text}")
    if factor != 1:
        reduced = canvas.resize((round(canvas.width * factor), round(canvas.height * factor)), Image.Resampling.LANCZOS)
        canvas = Image.new("L", canvas.size)
        canvas.paste(reduced, ((canvas.width - reduced.width) // 2, (canvas.height - reduced.height) // 2))
    # The Chinese draft has a dark, close outline and a small downward shadow.
    # Store the outer silhouette separately so its colour cannot follow the selected ink.
    outline = canvas.filter(ImageFilter.MaxFilter(7 if chinese else 3))
    shadow = Image.new("L", canvas.size)
    shadow.paste(outline, (0, 5 if chinese else 2))
    from PIL import ImageChops
    silhouette = ImageChops.lighter(outline, shadow.point(lambda a: round(a * .86)))
    crop = silhouette.getbbox()
    crop = (max(0, crop[0] - 2), max(0, crop[1] - 2), min(canvas.width, crop[2] + 2), min(canvas.height, crop[3] + 2))
    face = Image.new("RGBA", canvas.size, "white")
    face.putalpha(canvas)
    edge = Image.new("RGBA", canvas.size, (38, 35, 43, 255))
    edge.putalpha(silhouette)
    center_x = ((crop[0] + crop[2]) / 2 - canvas.width / 2) / SCALE
    center_y = (canvas.height / 2 - (crop[1] + crop[3]) / 2) / SCALE
    return name, face.crop(crop), edge.crop(crop), center_x, center_y


def bake(page):
    # Place taller word pairs first and reuse the space at the ends of rows.
    # Crop every rectangle to its real ink coverage to keep active-locale memory small.
    words = [(text, *lettering(text, page["language"])) for text in page["texts"]]
    words.sort(key=lambda item: (-item[2].height, -item[2].width, item[0]))
    def pack(width):
        frames, items, rows = [], [], []
        height = GUTTER
        for text, name, face, edge, cx, cy in words:
            w, h = face.size
            pair_width = w * 2 + GUTTER
            row = next((r for r in rows if r[2] + pair_width + GUTTER <= width and r[1] >= h), None)
            if row is None:
                row = [height, h, GUTTER]
                rows.append(row)
                height += h + GUTTER
            y, _, x = row
            frames.append(dict(text=text, font=name, x=x, y=y, w=w, h=h, centerX=cx, centerY=cy))
            items.append((face, edge, x, y))
            row[2] += pair_width + GUTTER
        used_width = max((r[2] for r in rows), default=GUTTER)
        return used_width, height, frames, items
    options = [pack(width) for width in (2048, 3072, 4096)]
    available = [p for p in options if p[1] <= 4096]
    if not available:
        raise ValueError(f"Atlas too high: {page['locale']}")
    width, height, frames, items = min(available, key=lambda p: p[0] * p[1])
    atlas = Image.new("RGBA", (width, height))
    for face, edge, x, y in items:
        atlas.paste(face, (x, y))
        atlas.paste(edge, (x + face.width + GUTTER, y))
    frames.sort(key=lambda item: item["text"])
    content = BytesIO()
    atlas.save(content, format="PNG", optimize=True)
    index = dict(language=page["language"], width=atlas.width, height=atlas.height, entries=frames)
    return index, content.getvalue()


def write_if_changed(path, data):
    if not path.exists() or path.read_bytes() != data:
        path.write_bytes(data)


def main():
    pages = json.loads(Path(sys.argv[1]).read_text(encoding="utf-8-sig"))["pages"]
    from table_button_art import bake_buttons
    buttons = bake_buttons(pages)
    # Complete every page before updating any shipped file.
    outputs = [(page["locale"], *bake(page)) for page in pages]
    button_dir = ASSETS / "Resources/ActionButtons/B01b/Lettering"
    button_dir.mkdir(parents=True, exist_ok=True)
    for name, data in buttons.items():
        write_if_changed(button_dir / name, data)
    TARGET.mkdir(parents=True, exist_ok=True)
    for locale, index, image in outputs:
        write_if_changed(TARGET / (locale + ".json"), (json.dumps(index, ensure_ascii=False, indent=2) + "\n").encode())
        write_if_changed(TARGET / (locale + "-atlas.bytes"), image)
        print(locale, len(index["entries"]), index["width"], index["height"], len(image))


if __name__ == "__main__":
    main()
