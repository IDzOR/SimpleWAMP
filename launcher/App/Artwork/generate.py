#!/usr/bin/env python3
"""Rasterize SimpleWAMP brand SVGs into the multi-size app.ico and app.png.

Supports <defs>/<linearGradient> (objectBoundingBox), <rect>, <circle>, and
<path d="..."> (M/L/H/V/C/Q/Z) with no third-party image dependencies.
- 16/20/24/32 px frames come from Artwork/tray/tray3_none_<size>.svg (crisp pixel grid).
- 48/64/256 px frames and app.png come from Artwork/logo-big.svg (final big logo, no glow).
"""
from pathlib import Path
import re
import struct
import xml.etree.ElementTree as ET
import zlib


def _parse_color(raw):
    if not raw or raw.strip().lower() == 'none':
        return None
    h = raw.strip().removeprefix('#')
    if len(h) == 3:
        h = ''.join(ch * 2 for ch in h)
    if len(h) != 6:
        raise ValueError(f'Unsupported color: {raw}')
    return tuple(bytes.fromhex(h))


def _parse_fraction(raw, default):
    if raw is None or not raw.strip():
        return default
    s = raw.strip()
    if s.endswith('%'):
        return float(s[:-1].strip()) / 100.0
    return float(s)


def _sample_gradient(grad, sx, sy, min_x, min_y, width, height):
    x1, y1, x2, y2, stops = grad
    nx = (sx - min_x) / width if width > 1e-6 else 0.0
    ny = (sy - min_y) / height if height > 1e-6 else 0.0
    dx, dy = x2 - x1, y2 - y1
    len_sq = dx * dx + dy * dy
    t = ((nx - x1) * dx + (ny - y1) * dy) / len_sq if len_sq > 1e-6 else 0.0
    if t <= stops[0][0]:
        return stops[0][1]
    if t >= stops[-1][0]:
        return stops[-1][1]
    for idx in range(len(stops) - 1):
        o0, c0 = stops[idx]
        o1, c1 = stops[idx + 1]
        if t <= o1:
            span = o1 - o0
            f = (t - o0) / span if span > 1e-6 else 0.0
            return (
                round(c0[0] + (c1[0] - c0[0]) * f),
                round(c0[1] + (c1[1] - c0[1]) * f),
                round(c0[2] + (c1[2] - c0[2]) * f),
            )
    return stops[-1][1]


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
            for step in range(1, 21):
                t = step / 20.0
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
            for step in range(1, 15):
                t = step / 14.0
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


def _parse_viewbox(root, source):
    raw = root.attrib.get('viewBox', '0 0 64 64').replace(',', ' ').split()
    if len(raw) != 4:
        raise ValueError(f'Unsupported viewBox: {source}')
    x, y, w, h = (float(v) for v in raw)
    if abs(x) > 1e-4 or abs(y) > 1e-4 or w <= 0 or abs(w - h) > 1e-4:
        raise ValueError(f'Unsupported viewBox: {source}')
    return w


def _parse_defs(defs_el, gradients):
    for child in defs_el:
        tag = child.tag.split('}')[-1]
        if tag in ('title', 'desc'):
            continue
        if tag != 'linearGradient':
            raise ValueError(f'Unsupported <defs> element: {child.tag}')
        gid = child.attrib.get('id', '').strip()
        if not gid:
            raise ValueError('<linearGradient> requires an id')
        units = child.attrib.get('gradientUnits', 'objectBoundingBox').strip()
        if units != 'objectBoundingBox':
            raise ValueError(f'Unsupported gradientUnits: {units}')
        x1 = _parse_fraction(child.attrib.get('x1'), 0.0)
        y1 = _parse_fraction(child.attrib.get('y1'), 0.0)
        x2 = _parse_fraction(child.attrib.get('x2'), 1.0)
        y2 = _parse_fraction(child.attrib.get('y2'), 0.0)
        stops = []
        for stop_el in child:
            if stop_el.tag.split('}')[-1] != 'stop':
                raise ValueError(f'Unsupported gradient child: {stop_el.tag}')
            offset = min(1.0, max(0.0, _parse_fraction(stop_el.attrib.get('offset'), 0.0)))
            rgb = _parse_color(stop_el.attrib.get('stop-color'))
            if rgb is None:
                raise ValueError('<stop> requires stop-color')
            stops.append((offset, rgb))
        if not stops:
            raise ValueError(f'Gradient {gid} has no stops')
        stops.sort(key=lambda item: item[0])
        gradients[gid] = (x1, y1, x2, y2, tuple(stops))


def _parse_fill(raw, gradients):
    if not raw:
        return None
    s = raw.strip()
    if s.lower().startswith('url(') and s.endswith(')'):
        inner = s[4:-1].strip().strip("'\"").strip()
        if not inner.startswith('#'):
            raise ValueError(f'Unsupported fill url: {raw}')
        gid = inner[1:]
        if gid not in gradients:
            raise ValueError(f'Unknown gradient id: {gid}')
        return ('grad', gradients[gid])
    rgb = _parse_color(s)
    return ('solid', rgb) if rgb is not None else None


def _parse_shapes(source):
    root = ET.parse(source).getroot()
    vb = _parse_viewbox(root, source)
    gradients = {}
    shapes = []
    for element in root:
        tag = element.tag.split('}')[-1]
        if tag in ('title', 'desc'):
            continue
        if tag == 'defs':
            _parse_defs(element, gradients)
            continue
        attrs = element.attrib
        fill = _parse_fill(attrs.get('fill'), gradients)
        if fill is None:
            continue
        if tag == 'circle':
            x, y, radius = (float(attrs[key]) for key in ('cx', 'cy', 'r'))
            bbox = (x - radius, y - radius, x + radius, y + radius)
            shapes.append(('box', bbox, x, y, radius, radius, radius, fill))
        elif tag == 'rect':
            x, y, width, height = (float(attrs[key]) for key in ('x', 'y', 'width', 'height'))
            radius = float(attrs.get('rx', '0'))
            bbox = (x, y, x + width, y + height)
            shapes.append(('box', bbox, x + width / 2, y + height / 2, width / 2, height / 2, radius, fill))
        elif tag == 'path':
            polys = _flatten_path(attrs.get('d', ''))
            if not polys:
                continue
            xs = [p[0] for poly in polys for p in poly]
            ys = [p[1] for poly in polys for p in poly]
            bbox = (min(xs), min(ys), max(xs), max(ys))
            shapes.append(('path', bbox, polys, fill))
        else:
            raise ValueError(f'Unsupported shape: {element.tag}')
    return vb, shapes


def raster(source, size, samples=3):
    vb, shapes = _parse_shapes(source)
    rev_shapes = list(reversed(shapes))
    coords = [(v + 0.5) * vb / (size * samples) for v in range(size * samples)]
    pixels = bytearray(size * size * 4)
    total_samples = samples * samples
    idx = 0
    for y in range(size):
        ys = coords[y * samples:(y + 1) * samples]
        y_min, y_max = ys[0], ys[-1]
        row_shapes = [sh for sh in rev_shapes if not (y_max < sh[1][1] or y_min > sh[1][3])]
        if not row_shapes:
            idx += size * 4
            continue
        for x in range(size):
            xs = coords[x * samples:(x + 1) * samples]
            x_min, x_max = xs[0], xs[-1]
            cell_shapes = [sh for sh in row_shapes if not (x_max < sh[1][0] or x_min > sh[1][2])]
            if not cell_shapes:
                idx += 4
                continue
            r_sum = g_sum = b_sum = coverage = 0
            for sy in ys:
                for sx in xs:
                    for sh in cell_shapes:
                        min_x, min_y, max_x, max_y = sh[1]
                        if sx < min_x or sx > max_x or sy < min_y or sy > max_y:
                            continue
                        if sh[0] == 'box':
                            _, _, cx, cy, w, h, r, fill = sh
                            dx, dy = max(0.0, abs(sx - cx) - w + r), max(0.0, abs(sy - cy) - h + r)
                            hit = dx * dx + dy * dy <= r * r
                        else:
                            _, _, polys, fill = sh
                            hit = any(_point_in_poly(sx, sy, poly) for poly in polys)
                        if hit:
                            if fill[0] == 'solid':
                                cr, cg, cb = fill[1]
                            else:
                                cr, cg, cb = _sample_gradient(fill[1], sx, sy, min_x, min_y, max_x - min_x, max_y - min_y)
                            r_sum += cr
                            g_sum += cg
                            b_sum += cb
                            coverage += 1
                            break
            if coverage:
                half = coverage // 2
                pixels[idx] = (r_sum + half) // coverage
                pixels[idx + 1] = (g_sum + half) // coverage
                pixels[idx + 2] = (b_sum + half) // coverage
                pixels[idx + 3] = round(255 * coverage / total_samples)
            idx += 4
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


def render_ico_bytes(source, include_256=False, small_tray_dir=None):
    # 16/20/24/32 use the crisp 3-bar no-state tile; 48/64/256 use logo-big.svg (no glow).
    sizes = [16, 20, 24, 32, 48, 64] + ([256] if include_256 else [])
    entries, images = bytearray(), bytearray()
    png_preview = None
    if small_tray_dir is None and source.stem in ('app', 'logo-big'):
        candidate = source.parent / 'tray'
        if candidate.is_dir():
            small_tray_dir = candidate
    for size in sizes:
        frame_source = source
        if small_tray_dir is not None and size in (16, 20, 24, 32):
            small_svg = small_tray_dir / f'tray3_none_{size}.svg'
            if small_svg.is_file():
                frame_source = small_svg
        pixels = raster(frame_source, size)
        if size == 256:
            png_preview = png(size, pixels)
        elif size == 64 and png_preview is None:
            png_preview = png(size, pixels)
        image = png(size, pixels) if size == 256 else dib(size, pixels)
        entries += struct.pack('<BBBBHHII', size % 256, size % 256, 0, 0, 1, 32,
                               len(image), 6 + len(sizes) * 16 + len(images))
        images += image
    return struct.pack('<HHH', 0, 1, len(sizes)) + entries + images, png_preview


def generate(artwork_dir):
    source = artwork_dir / 'logo-big.svg'
    ico_bytes, png_bytes = render_ico_bytes(source, include_256=True, small_tray_dir=artwork_dir / 'tray')
    (artwork_dir / 'app.ico').write_bytes(ico_bytes)
    if png_bytes is not None:
        (artwork_dir / 'app.png').write_bytes(png_bytes)


if __name__ == '__main__':
    generate(Path(__file__).parent)
