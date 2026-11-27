"""Build reproducible, labelled contact sheets from actual Unity review renders.

Uses the bundled Python/Pillow runtime. No image generation or altered model
appearance: each cell is an aspect-preserving copy of a Unity camera image.

Examples:
    python review_collection.py
    python review_collection.py --numbers 51-86 --prefix workshop
    python review_collection.py --numbers 51-86 --views front back under
"""
from __future__ import annotations

import argparse
import json
import math
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[2]
EVIDENCE = ROOT / 'tmp/decor-validation-20260923/projects/configurator/validation/decor-collection'
CATALOGUE = ROOT / 'Assets/Resources/Decor/decor-catalogue.json'
CELL_W, CELL_H, HEADER_H, MARGIN = 480, 428, 76, 20
INK, SECONDARY, PAPER = '#e8ecef', '#a2adb7', '#151a20'


def font(size: int, bold: bool = False):
    candidates = [
        Path('C:/Windows/Fonts') / ('segoeuib.ttf' if bold else 'segoeui.ttf'),
        Path('C:/Windows/Fonts') / ('arialbd.ttf' if bold else 'arial.ttf'),
    ]
    for candidate in candidates:
        if candidate.exists():
            return ImageFont.truetype(str(candidate), size)
    return ImageFont.load_default(size=size)


def parse_numbers(value: str | None, available: list[int]) -> list[int]:
    if not value:
        return available
    result = []
    for section in value.split(','):
        section = section.strip()
        if '-' in section:
            low, high = map(int, section.split('-', 1))
            result.extend(range(low, high + 1))
        else:
            result.append(int(section))
    return sorted(set(result))


def wrap_title(draw, text, face, width):
    words = text.split()
    lines, line = [], ''
    for word in words:
        candidate = (line + ' ' + word).strip()
        if line and draw.textlength(candidate, font=face) > width:
            lines.append(line)
            line = word
        else:
            line = candidate
    if line:
        lines.append(line)
    return lines


def render_page(entries, view, page, total_pages, input_dir, output, prefix, report):
    columns, rows = 4, 4
    canvas = Image.new('RGB', (CELL_W * columns + MARGIN * 2,
                               CELL_H * rows + HEADER_H + MARGIN), PAPER)
    draw = ImageDraw.Draw(canvas)
    title_font, name_font, detail_font = font(27, True), font(20, True), font(15)
    draw.text((MARGIN, 13), f'NEOSPACE decor — Unity {view} review', fill=INK, font=title_font)
    draw.text((MARGIN, 48), f'{prefix} · page {page + 1}/{total_pages} · source camera images; no appearance retouching',
              fill=SECONDARY, font=detail_font)
    for index, entry in enumerate(entries):
        col, row = index % columns, index // columns
        x, y = MARGIN + col * CELL_W, HEADER_H + row * CELL_H
        draw.rounded_rectangle((x + 4, y + 4, x + CELL_W - 5, y + CELL_H - 6),
                               radius=8, fill='#212831', outline='#36414d', width=1)
        number = int(entry['ChecklistNumber'])
        name = str(entry['Name'])
        image_path = input_dir / f'{number:02d}_{view}.png'
        text = f'{number:02d}  {name}'
        for i, line in enumerate(wrap_title(draw, text, name_font, CELL_W - 32)[:2]):
            draw.text((x + 16, y + 12 + 24 * i), line, fill=INK, font=name_font)
        top, image_height = y + 64, 332
        if image_path.exists():
            with Image.open(image_path) as image:
                image = image.convert('RGBA')
                image.thumbnail((CELL_W - 28, image_height), Image.Resampling.LANCZOS)
                pos = (x + (CELL_W - image.width) // 2, top + (image_height - image.height) // 2)
                canvas.paste(image, pos, image)
            status = 'rendered'
            report['rendered'].append(str(image_path.relative_to(ROOT)))
        else:
            draw.text((x + 96, top + 143), 'RENDER PENDING', fill='#e5b36c', font=font(22, True))
            status = 'pending'
            report['pending'].append(str(image_path.relative_to(ROOT)))
        draw.text((x + 16, y + CELL_H - 29), f'{image_path.name}  ·  {status}', fill=SECONDARY, font=detail_font)
    output.mkdir(parents=True, exist_ok=True)
    target = output / f'{prefix}_{view}_{page + 1:02d}.png'
    canvas.save(target, optimize=True)
    report['contact_sheets'].append(str(target.relative_to(ROOT)))
    print(target)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--input', type=Path, default=EVIDENCE / 'views')
    parser.add_argument('--output', type=Path, default=EVIDENCE / 'contact-sheets')
    parser.add_argument('--numbers', help='Inventory range/list, e.g. 51-86 or 1,7,17')
    parser.add_argument('--views', nargs='+', default=['front', 'back', 'under'])
    parser.add_argument('--prefix', default='collection')
    args = parser.parse_args()
    catalogue = json.loads(CATALOGUE.read_text(encoding='utf-8-sig'))['Entries']
    selected = parse_numbers(args.numbers, [int(e['ChecklistNumber']) for e in catalogue])
    by_number = {int(e['ChecklistNumber']): e for e in catalogue}
    missing = [n for n in selected if n not in by_number]
    if missing:
        parser.error('Unknown inventory numbers: ' + ', '.join(map(str, missing)))
    entries = [by_number[n] for n in selected]
    pages = math.ceil(len(entries) / 16)
    report = {'inventory_numbers': selected, 'views': args.views, 'rendered': [], 'pending': [], 'contact_sheets': []}
    for view in args.views:
        for page in range(pages):
            render_page(entries[page * 16:(page + 1) * 16], view, page, pages,
                        args.input.resolve(), args.output.resolve(), args.prefix, report)
    manifest = args.output / (args.prefix + '_contact-sheet-manifest.json')
    manifest.write_text(json.dumps(report, indent=2), encoding='utf-8')
    print(json.dumps({'sheets': len(report['contact_sheets']), 'rendered': len(report['rendered']),
                      'pending': len(report['pending']), 'manifest': str(manifest)}))


if __name__ == '__main__':
    main()
