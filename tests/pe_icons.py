"""Pure-Python PE .rsrc icon extractor (RT_GROUP_ICON / RT_ICON) for build verification."""
from dataclasses import dataclass
import struct
import zlib

from pe_resources import parse_pe_resources as _parse_pe_resources

RT_ICON = 3
RT_GROUP_ICON = 14
PNG_SIG = b'\x89PNG\r\n\x1a\n'


@dataclass
class IconFrame:
    icon_id: int
    width: int
    height: int
    bit_count: int
    planes: int
    is_png: bool
    raw: bytes
    rgba: bytes          # top-down W*H*4 RGBA
    and_mask: bytes      # empty for PNG frames
    dib_bit_count: int   # 32 for RGBA PNG or BITMAPINFOHEADER biBitCount
    dib_compression: int


def _paeth(a, b, c):
    p = a + b - c
    pa, pb, pc = abs(p - a), abs(p - b), abs(p - c)
    if pa <= pb and pa <= pc:
        return a
    return b if pb <= pc else c


def _decode_png_rgba(raw: bytes):
    if not raw.startswith(PNG_SIG):
        raise ValueError('Not a PNG')
    idx = 8
    width = height = bit_depth = color_type = 0
    idat = bytearray()
    while idx < len(raw):
        length, tag = struct.unpack_from('>I4s', raw, idx)
        payload = raw[idx + 8:idx + 8 + length]
        if tag == b'IHDR':
            width, height, bit_depth, color_type, comp, flt, interlace = struct.unpack('>IIBBBBB', payload)
            if (bit_depth, color_type, comp, flt, interlace) != (8, 6, 0, 0, 0):
                raise ValueError(f'Unsupported PNG format: bit_depth={bit_depth}, color_type={color_type}, interlace={interlace}')
        elif tag == b'IDAT':
            idat.extend(payload)
        elif tag == b'IEND':
            break
        idx += 12 + length
    scanlines = zlib.decompress(bytes(idat))
    bpp = 4
    stride = width * bpp
    if len(scanlines) != height * (1 + stride):
        raise ValueError('Unexpected PNG scanline buffer size')
    out = bytearray(height * stride)
    prev = bytes(stride)
    for y in range(height):
        pos = y * (1 + stride)
        ftype = scanlines[pos]
        row = bytearray(scanlines[pos + 1:pos + 1 + stride])
        if ftype == 0:
            pass
        elif ftype == 1:
            for i in range(bpp, stride):
                row[i] = (row[i] + row[i - bpp]) & 0xFF
        elif ftype == 2:
            for i in range(stride):
                row[i] = (row[i] + prev[i]) & 0xFF
        elif ftype == 3:
            for i in range(stride):
                left = row[i - bpp] if i >= bpp else 0
                row[i] = (row[i] + ((left + prev[i]) >> 1)) & 0xFF
        elif ftype == 4:
            for i in range(stride):
                left = row[i - bpp] if i >= bpp else 0
                up = prev[i]
                up_left = prev[i - bpp] if i >= bpp else 0
                row[i] = (row[i] + _paeth(left, up, up_left)) & 0xFF
        else:
            raise ValueError(f'Unsupported PNG filter type {ftype}')
        out[y * stride:(y + 1) * stride] = row
        prev = bytes(row)
    return width, height, bytes(out)


def _decode_dib_rgba(raw: bytes):
    if len(raw) < 40:
        raise ValueError('DIB header shorter than 40 bytes')
    bi_size, bi_w, bi_h, bi_planes, bi_bpp, bi_comp = struct.unpack_from('<IiiHHI', raw, 0)
    if bi_size < 40 or bi_planes != 1:
        raise ValueError(f'Unsupported DIB header: size={bi_size}, planes={bi_planes}')
    width = bi_w
    height = abs(bi_h) // 2
    top_down = bi_h < 0
    if bi_bpp != 32 or bi_comp != 0:
        return width, height, bi_bpp, bi_comp, b'', b''
    xor_size = width * height * 4
    mask_stride = ((width + 31) // 32) * 4
    mask_size = mask_stride * height
    xor_data = raw[bi_size:bi_size + xor_size]
    and_mask = raw[bi_size + xor_size:bi_size + xor_size + mask_size]
    if len(xor_data) != xor_size:
        raise ValueError(f'Truncated 32bpp DIB XOR data: {len(xor_data)} != {xor_size}')
    out = bytearray(width * height * 4)
    for y in range(height):
        src_y = y if top_down else (height - 1 - y)
        for x in range(width):
            s = (src_y * width + x) * 4
            d = (y * width + x) * 4
            b, g, r, a = xor_data[s:s + 4]
            out[d] = r
            out[d + 1] = g
            out[d + 2] = b
            out[d + 3] = a
    return width, height, bi_bpp, bi_comp, bytes(out), and_mask


def extract_exe_icons(exe_path):
    """Return list of (group_key, [IconFrame, ...]) from a PE executable's .rsrc section."""
    with open(exe_path, 'rb') as fh:
        data = fh.read()
    resources = _parse_pe_resources(data)
    icon_map = {}
    for (rtype, rid, lang), blob in resources.items():
        if rtype == RT_ICON:
            icon_map.setdefault(rid, blob)
    groups = []
    for (rtype, gid, lang), blob in sorted(resources.items(), key=lambda item: str(item[0])):
        if rtype != RT_GROUP_ICON:
            continue
        if len(blob) < 6:
            raise ValueError('Truncated RT_GROUP_ICON header')
        reserved, res_type, count = struct.unpack_from('<HHH', blob, 0)
        if reserved != 0 or res_type != 1:
            raise ValueError(f'Unexpected GRPICONDIR header: reserved={reserved}, type={res_type}')
        frames = []
        for i in range(count):
            w, h, color_count, res, planes, bpp, byte_len, icon_id = struct.unpack_from('<BBBBHHIH', blob, 6 + i * 14)
            width = 256 if w == 0 else w
            height = 256 if h == 0 else h
            raw = icon_map.get(icon_id)
            if raw is None:
                raise ValueError(f'Missing RT_ICON id={icon_id} referenced by group {gid}')
            if raw.startswith(PNG_SIG):
                pw, ph, rgba = _decode_png_rgba(raw)
                frames.append(IconFrame(icon_id, pw, ph, bpp, planes, True, raw, rgba, b'', 32, 0))
            else:
                dw, dh, dbpp, dcomp, rgba, and_mask = _decode_dib_rgba(raw)
                frames.append(IconFrame(icon_id, dw or width, dh or height, bpp, planes, False, raw, rgba, and_mask, dbpp, dcomp))
        groups.append((gid, frames))
    return groups


if __name__ == '__main__':
    import sys
    for gid, frames in extract_exe_icons(sys.argv[1]):
        print(f'Group {gid}: {len(frames)} frames')
        for f in frames:
            if f.rgba:
                w, h = f.width, f.height
                corners = [f.rgba[(y * w + x) * 4 + 3] for x, y in ((0, 0), (w - 1, 0), (0, h - 1), (w - 1, h - 1))]
                nonzero_mask = sum(1 for b in f.and_mask if b != 0)
                opaque_px = sum(1 for i in range(3, len(f.rgba), 4) if f.rgba[i] == 255)
                trans_px = sum(1 for i in range(3, len(f.rgba), 4) if f.rgba[i] == 0)
                print(f'  id={f.icon_id} {w}x{h} dir_bpp={f.bit_count} dib_bpp={f.dib_bit_count} png={f.is_png} corners_a={corners} and_nonzero={nonzero_mask} opaque={opaque_px} trans={trans_px} raw_len={len(f.raw)}')
            else:
                print(f'  id={f.icon_id} {f.width}x{f.height} dir_bpp={f.bit_count} dib_bpp={f.dib_bit_count} png={f.is_png} UNDECODED raw_len={len(f.raw)}')
