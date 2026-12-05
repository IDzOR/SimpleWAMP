#!/usr/bin/env python3
"""Rasterize the single pluggable 64x64 brand SVG (app.svg) into ICO/PNG artwork.

Supports <rect>, <circle>, and <path d="..."> (M/L/H/V/C/Q/Z) with no third-party
image dependencies. Running this script updates app.ico/app.png and derives the
three tray preview variants (running, stopped, transition) from the same app.svg
that BrandIcons.cs embeds at runtime.
"""
from pathlib import Path
import re
import struct
import xml.etree.ElementTree as ET
import zlib

BADGES = {
    'running': '#38ce88',
    'stopped': '#f56b75',
    'transition': '#f2bf57',
}
BADGE_RING = '#1c3155'


def _parse_color(raw):
    if not raw or raw.strip().lower() == 'none':
        return None
    h = raw.strip().removeprefix('#')
    if len(h) == 3:
        h = ''.join(ch * 2 for ch in h)
    return tuple(bytes.fromhex(h))


def _flatten_path(d):
    tokens = re.findall(r'[A-Za-z]|[+-]?(?:\d+\.\d*|\.\d+|\d+)', d)
    polys, current = [], []
    i, cmd, cx, cy, sx, sy = 0, '', 0.0, 0.0, 0.0, 0.0
    while i < len(tokens):
        if tokens[i].isalpha():
            cmd = tokens[i]
            i += 1
        rel = cmd.islower()
        u = cmd.upper()
        if u == 'M':
            if len(current) >= 3:
                polys.append(current)
            x, y = float(tokens[i]), float(tokens[i + 1])
            i += 2
            if rel:
                x, y = cx + x, cy + y
            cx, cy, sx, sy = x, y, x, y
            current = [(x, y)]
            cmd = 'l' if rel else 'L'
        elif u == 'L':
            x, y = float(tokens[i]), float(tokens[i + 1])
            i += 2
            if rel:
                x, y = cx + x, cy + y
            cx, cy = x, y
            current.append((x, y))
        elif u == 'H':
            x = float(tokens[i])
            i += 1
            cx = cx + x if rel else x
            current.append((cx, cy))
        elif u == 'V':
            y = float(tokens[i])
            i += 1
            cy = cy + y if rel else y
            current.append((cx, cy))
        elif u == 'C':
            x1, y1, x2, y2, x, y = (float(tokens[i + k]) for k in range(6))
            i += 6
            if rel:
                x1, y1, x2, y2, x, y = cx + x1, cy + y1, cx + x2, cy + y2, cx + x, cy + y
            p0x, p0y = cx, cy
            for step in range(1, 17):
                t = step / 16.0
                mt = 1.0 - t
                px = mt**3 * p0x + 3 * mt**2 * t * x1 + 3 * mt * t**2 * x2 + t**3 * x
                py = mt**3 * p0y + 3 * mt**2 * t * y1 + 3 * mt * t**2 * y2 + t**3 * y
                current.append((px, py))
            cx, cy = x, y
        elif u == 'Q':
            x1, y1, x, y = (float(tokens[i + k]) for k in range(4))
            i += 4
            if rel:
                x1, y1, x, y = cx + x1, cy + y1, cx + x, cy + y
            p0x, p0y = cx, cy
            for step in range(1, 13):
                t = step / 12.0
                mt = 1.0 - t
                px = mt**2 * p0x + 2 * mt * t * x1 + t**2 * x
                py = mt**2 * p0y + 2 * mt * t * y1 + t**2 * y
                current.append((px, py))
            cx, cy = x, y
        elif u == 'Z':
            cx, cy = sx, sy
            if len(current) >= 3:
                polys.append(current)
            current = []
            cmd = ''
        else:
            raise ValueError(f'Unsupported path command: {cmd}')
    if len(current) >= 3:
        polys.append(current)
    return polys


def _point_in_poly(px, py, poly):
    inside = False
    j = len(poly) - 1
    for i, (xi, yi) in enumerate(poly):
        xj, yj = poly[j]
        if ((yi > py) != (yj > py)) and (px < (xj - xi) * (py - yi) / (yj - yi) + xi):
            inside = not inside
        j = i
    return inside


def _parse_shapes(source):
    root = ET.parse(source).getroot()
    if root.attrib.get('viewBox') != '0 0 64 64':
        raise ValueError(f'Unsupported viewBox: {source}')
    shapes = []
    for element in root:
        attrs = element.attrib
        rgb = _parse_color(attrs.get('fill'))
        if rgb is None:
            continue
        if element.tag.endswith('}circle'):
            x, y, radius = (float(attrs[key]) for key in ('cx', 'cy', 'r'))
            shapes.append(('box', x, y, radius, radius, radius, rgb))
        elif element.tag.endswith('}rect'):
            x, y, width, height = (float(attrs[key]) for key in ('x', 'y', 'width', 'height'))
            radius = float(attrs.get('rx', '0'))
            shapes.append(('box', x + width / 2, y + height / 2, width / 2, height / 2, radius, rgb))
        elif element.tag.endswith('}path'):
            shapes.append(('path', _flatten_path(attrs.get('d', '')), rgb))
        else:
            raise ValueError(f'Unsupported shape: {element.tag}')
    return shapes


def raster(source, size):
    shapes = _parse_shapes(source)
    samples = 3
    coords = [(v + 0.5) * 64 / (size * samples) for v in range(size * samples)]
    pixels = bytearray()
    for y in range(size):
        for x in range(size):
            sums = [0, 0, 0]
            coverage = 0
            for sy in coords[y * samples:(y + 1) * samples]:
                for sx in coords[x * samples:(x + 1) * samples]:
                    for shape in reversed(shapes):
                        if shape[0] == 'box':
                            _, cx, cy, w, h, r, color = shape
                            dx, dy = max(0, abs(sx - cx) - w + r), max(0, abs(sy - cy) - h + r)
                            hit = dx * dx + dy * dy <= r * r
                        else:
                            _, polys, color = shape
                            hit = any(_point_in_poly(sx, sy, poly) for poly in polys)
                        if hit:
                            for i, channel in enumerate(color):
                                sums[i] += channel
                            coverage += 1
                            break
            pixels.extend([v // coverage if coverage else 0 for v in sums] + [round(255 * coverage / samples**2)])
    return pixels


def png(size, pixels):
    def chunk(tag, data):
        return struct.pack('>I', len(data)) + tag + data + struct.pack('>I', zlib.crc32(tag + data))
    rows = (b'\0' + pixels[i:i + size * 4] for i in range(0, len(pixels), size * 4))
    return (b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', struct.pack('>IIBBBBB', size, size, 8, 6, 0, 0, 0))
            + chunk(b'IDAT', zlib.compress(b''.join(rows), 9)) + chunk(b'IEND', b''))


def dib(size, pixels):
    # Windows ICONIMAGE: bottom-up BGRA followed by 1-bit AND mask, each row DWORD-aligned.
    bgra, masks = bytearray(), bytearray()
    for y in range(size - 1, -1, -1):
        mask = bytearray(((size + 31) // 32) * 4)
        for x in range(size):
            i = (y * size + x) * 4
            r, g, b, a = pixels[i:i + 4]
            bgra.extend((b, g, r, a))
            if not a:
                mask[x // 8] |= 0x80 >> (x % 8)
        masks.extend(mask)
    return struct.pack('<IiiHHIIIIII', 40, size, size * 2, 1, 32, 0, 0, 0, 0, 0, 0) + bgra + masks


def render_ico_bytes(source, include_256=False):
    sizes = [16, 20, 24, 32, 40, 48, 64] + ([256] if include_256 else [])
    entries, images = bytearray(), bytearray()
    png64 = None
    for size in sizes:
        pixels = raster(source, size)
        if size == 64:
            png64 = png(size, pixels)
        image = png(size, pixels) if size == 256 else dib(size, pixels)
        entries += struct.pack('<BBBBHHII', size % 256, size % 256, 0, 0, 1, 32,
                               len(image), 6 + len(sizes) * 16 + len(images))
        images += image
    return struct.pack('<HHH', 0, 1, len(sizes)) + entries + images, png64


def derive_tray_svgs(artwork_dir):
    base = (artwork_dir / 'app.svg').read_text(encoding='utf-8').rstrip()
    if not base.endswith('</svg>'):
        raise ValueError('app.svg must end with </svg>')
    prefix = base[:-len('</svg>')].rstrip()
    for name, color in BADGES.items():
        svg = (f'{prefix}\n'
               f'  <circle cx="49" cy="49" r="14" fill="{BADGE_RING}"/>\n'
               f'  <circle cx="49" cy="49" r="10" fill="{color}"/>\n'
               f'</svg>')
        (artwork_dir / f'{name}.svg').write_text(svg, encoding='utf-8')


def generate(source):
    ico_bytes, png64 = render_ico_bytes(source, include_256=(source.stem == 'app'))
    if png64 is not None:
        source.with_suffix('.png').write_bytes(png64)
    source.with_suffix('.ico').write_bytes(ico_bytes)


if __name__ == '__main__':
    artwork = Path(__file__).parent
    derive_tray_svgs(artwork)
    for source in sorted(artwork.glob('*.svg')):
        generate(source)
