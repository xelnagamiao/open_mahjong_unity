"""Bake registered button captions with the studio B01b pigment and outline layers."""
from functools import lru_cache
from io import BytesIO
from itertools import combinations
import json
import math
from pathlib import Path

import numpy as np
from fontTools.pens.boundsPen import BoundsPen
from fontTools.pens.svgPathPen import SVGPathPen
from fontTools.pens.transformPen import TransformPen
from fontTools.svgLib.path import parse_path
from fontTools.ttLib import TTFont
from PIL import Image
from resvg_py import svg_to_bytes

assets = Path('Assets')
main_art = assets / 'Resources/ActionButtons/B01b'
FONTS = assets / 'font'
BRUSH = TTFont(FONTS / 'Ma_Shan_Zheng/MaShanZheng-Regular.ttf')
SANS = TTFont(FONTS / '思源黑体/SourceHanSansSC-Regular.otf')
latin = TTFont(assets / 'Resources/ActionButtons/LibertinusSerif-SemiBoldItalic.ttf')
japanese = TTFont(assets / 'Resources/Localization/FontSources/SourceHanSansJP-Regular.otf')
wenkai = TTFont(assets / 'Resources/ActionButtons/TableCaptionKai-Regular.ttf')
NS = 'xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink"'
MASK = ('#000000', '#ff0000', '#00ff00', '#0000ff')


def uses_sans(style):
    return style == 'cross'


def caption(style,label,p,identifier):
    if label=='@blank': return ''
    base,ink,light,paper=p
    dark=style in ('paper','frost')
    stroke=2.7 if style in ('street','cross','facet') else 3.5
    if dark: stroke=1.8
    use=f'<use xlink:href="#{identifier}"'
    outline, face = (paper, ink) if dark else (ink, paper)
    drop = '' if dark else f'{use} transform="translate(.8 1.4)" fill="{ink}" stroke="{ink}" stroke-width="{stroke}"/>'
    return (f'<g transform="translate(0 0)" stroke-linejoin="round">'+
            drop+f'{use} fill="{outline}" stroke="{outline}" stroke-width="{stroke}"/>{use} fill="{face}"/></g>')

@lru_cache(None)
def line(text, jp):
    fonts=(japanese,latin,SANS) if jp else (latin,SANS,japanese)
    em=fonts[0]["head"].unitsPerEm
    parts=[]; x=0
    for c in text:
        for font in fonts:
            name=font.getBestCmap().get(ord(c))
            if not name or name==".notdef":continue
            glyphs=font.getGlyphSet()
            glyph=glyphs[name]
            pen=SVGPathPen(glyphs); scale=em/font["head"].unitsPerEm
            glyph.draw(TransformPen(pen,(scale,0,0,-scale,x,0)))
            part=pen.getCommands()
            if not part and not c.isspace():continue
            parts.append(part);x+=glyph.width*scale
            break
        else:raise ValueError(f"No drawable glyph for {c!r} U+{ord(c):04X} in {text!r}")
    path="".join(parts);return path,bounds(path)

@lru_cache(None)
def bounds(path):
    pen=BoundsPen(None);parse_path(path,pen)
    return pen.bounds
def move(path,sx,sy,x,y):
    p=SVGPathPen(None);parse_path(path,TransformPen(p,(sx,0,0,sy,x,y)))
    return p.getCommands()
@lru_cache(None)
def glyph_path(c, font):
    glyphs = font.getGlyphSet()
    glyph = glyphs[font.getBestCmap()[ord(c)]]
    pen = SVGPathPen(glyphs)
    unit = 1 / font["head"].unitsPerEm
    glyph.draw(TransformPen(pen, (unit,0,0,-unit,0,0)))
    return pen.getCommands(), glyph.width * unit

@lru_cache(None)
def chinese_face(text, sans):
    brush_ok = all(ord(c) in BRUSH.getBestCmap() for c in text)
    preferred = SANS if sans and brush_ok else BRUSH if brush_ok else wenkai
    for font in (preferred, wenkai, SANS, japanese):
        if all(ord(c) in font.getBestCmap() and (c.isspace() or glyph_path(c,font)[0]) for c in text):
            return font
    raise ValueError(f"No single Chinese face covers {text!r}")

def chinese_path(text, sans):
    # Original 120 x 66 artboard, rasterized at 2x. Use the font's own advances.
    size = {1: 43 if sans else 46, 2: 34 if sans else 37, 3: 33, 4: 26}.get(len(text), 22)
    baseline = 43 if len(text) <= 2 else 36 + size * .36
    font = chinese_face(text, sans)
    glyphs = [glyph_path(c, font) for c in text]
    x = (120 - sum(advance for _, advance in glyphs) * size) / 2
    paths = []
    for path, advance in glyphs:
        paths.append(move(path, size, size, x, baseline))
        x += advance * size
    return ''.join(paths)


@lru_cache(None)
def lettering(lang, text, style):
    if lang in ('zh', 'tw'):
        return chinese_path(text, uses_sans(style))
    jp = lang=="ja" or any('\u3400'<=c<='\u9fff' for c in text)
    join=" " if not jp or " " in text else ""
    words=text.split() if join else list(text)
    split=len(words)>1 and (not jp or len(text)>5)
    edge=1.8 if style=="paper" else 2.7 if uses_sans(style) else 3.5
    available=112*.80-edge-.8
    sets=[]
    line_counts=[2,3] if split and len(words)>=4 else [2] if split else [1]
    for count in line_counts:
        for breaks in combinations(range(1,len(words)),count-1):
            indexes=(0,*breaks,len(words))
            lines=[join.join(words[a:b]) for a,b in zip(indexes,indexes[1:])]
            if any(not s.strip() for s in lines):continue
            shapes=[line(s,jp) for s in lines]
            widths=[r-l for _,(l,t,r,b) in shapes];heights=[b-t for _,(l,t,r,b) in shapes]
            gap=2*(count-1);sx=available/max(widths)
            sy=min(sx/.76,(43-gap)/sum(heights))
            score=sy*(1-.05*(count-1))*(.95+.05*min(widths)/max(widths))
            sets.append((score,shapes,heights,gap,sx,sy))
    _,shapes,heights,gap,sx,sy=max(sets,key=lambda item:item[0])
    if lang!="en":sx=min(sx,sy*1.4)
    top=31-(sum(heights)*sy+gap)/2;paths=[]
    for path,(l,t,r,b) in shapes:
        paths.append(move(path,sx,sy,59.6-sx*(r+l)/2,top-sy*t))
        top+=(b-t)*sy+2
    return "".join(paths)

def painted_face(label,lang,style,plate):
    path=lettering(lang,label,style)
    markup=caption(style,label,MASK,"ink")
    svg=f'<svg {NS} width="120" height="66"><defs><path id="ink" d="{path}"/></defs>{markup}</svg>'
    fg=np.array(Image.open(BytesIO(svg_to_bytes(svg_string=svg,zoom=2,skip_system_fonts=True))).convert("RGBA"),dtype=np.uint16)
    alpha=fg[:,:,3:]
    if not np.any(alpha): raise ValueError("Empty button lettering: "+label)
    fg[:,:,:3]=(fg[:,:,:3]*alpha+127)//255
    return Image.fromarray((fg+(plate*(255-alpha)+127)//255).astype("uint8"))


def bake_buttons(pages):
    base = json.loads((main_art / 'index.json').read_text('utf-8-sig'))['frames']
    keys = {f['key'] for f in base}
    blank = next(f for f in base if f['key'] == '@blank')
    x, y = blank['x'], blank['y']
    locales = {'zh-CN': 'zh', 'zh-TW': 'tw'}
    index = [{'locale': locales.get(p['locale'], p['locale']), 'captions': sorted(set(p['buttons']) - keys)} for p in pages]
    outputs = {}
    for style, source in [('wave', 'wave-20'), ('cross', 'cross'), ('seigai', 'seigai')]:
        with Image.open(main_art / (source + '-raw.bytes')) as original:
            plate = np.array(original.convert('RGBA').crop((x,y,x+240,y+132)), dtype=np.uint16)
        for page in index:
            labels = page['captions']
            if not labels:
                continue
            cols = min(8, len(labels))
            sheet = Image.new('RGBA', (cols*240, math.ceil(len(labels)/cols)*132))
            for i, label in enumerate(labels):
                face = painted_face(label, page['locale'], style, plate)
                sheet.paste(face, (i%cols*240, i//cols*132))
            buffer = BytesIO()
            sheet.save(buffer, format='PNG', compress_level=3)
            outputs[page['locale'] + '-' + style + '.bytes'] = buffer.getvalue()
    outputs['index.json'] = (json.dumps({'pages': index},ensure_ascii=False,indent=2)+'\n').encode()
    return outputs
