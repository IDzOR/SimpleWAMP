#!/usr/bin/env python3
"""Rasterize the simple 64×64 SVG artwork (solid circles and rounded rectangles).

Run from any directory with Python 3; no image dependencies. PNG and ICO output
is committed so building the launcher only needs the .NET SDK.
"""
from pathlib import Path
import struct
import xml.etree.ElementTree as ET
import zlib


def raster(source, size):
    root = ET.parse(source).getroot()
    if root.attrib['viewBox'] != '0 0 64 64':
        raise ValueError(f'Unsupported viewBox: {source}')
    shapes = []
    for element in root:
        attrs = element.attrib
        rgb = tuple(bytes.fromhex(attrs['fill'].removeprefix('#')))
        if element.tag.endswith('}circle'):
            x, y, radius = (float(attrs[key]) for key in ('cx', 'cy', 'r'))
            shapes.append((x, y, radius, radius, radius, rgb))
        elif element.tag.endswith('}rect'):
            x, y, width, height, radius = (float(attrs[key]) for key in ('x', 'y', 'width', 'height', 'rx'))
            shapes.append((x + width / 2, y + height / 2, width / 2, height / 2, radius, rgb))
        else:
            raise ValueError(f'Unsupported shape: {element.tag}')
    samples = 3
    coords = [(v + 0.5) * 64 / (size * samples) for v in range(size * samples)]
    pixels = bytearray()
    for y in range(size):
        for x in range(size):
            sums = [0, 0, 0]
            coverage = 0
            for sy in coords[y * samples:(y + 1) * samples]:
                for sx in coords[x * samples:(x + 1) * samples]:
                    for cx, cy, w, h, r, color in reversed(shapes):
                        dx, dy = max(0, abs(sx - cx) - w + r), max(0, abs(sy - cy) - h + r)
                        if dx * dx + dy * dy <= r * r:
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


def generate(source):
    sizes = [16, 20, 24, 32, 40, 48, 64]
    if source.stem == 'app':
        sizes.append(256)
    entries, images = bytearray(), bytearray()
    for size in sizes:
        pixels = raster(source, size)
        if size == 64:
            source.with_suffix('.png').write_bytes(png(size, pixels))
        image = png(size, pixels) if size == 256 else dib(size, pixels)
        entries += struct.pack('<BBBBHHII', size % 256, size % 256, 0, 0, 1, 32,
                               len(image), 6 + len(sizes) * 16 + len(images))
        images += image
    source.with_suffix('.ico').write_bytes(struct.pack('<HHH', 0, 1, len(sizes)) + entries + images)


if __name__ == '__main__':
    for source in sorted(Path(__file__).parent.glob('*.svg')):
        generate(source)
