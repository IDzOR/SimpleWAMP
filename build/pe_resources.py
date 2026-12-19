"""Read resource trees linked into a Windows PE binary."""
import struct


def parse_pe_resources(data: bytes):
    if len(data) < 0x40 or data[:2] != b'MZ':
        raise ValueError('Not a valid MZ/PE executable')
    pe = struct.unpack_from('<I', data, 0x3c)[0]
    if data[pe:pe + 4] != b'PE\0\0':
        raise ValueError('Missing PE signature')
    nsec = struct.unpack_from('<H', data, pe + 6)[0]
    optsz = struct.unpack_from('<H', data, pe + 20)[0]
    opt = pe + 24
    magic = struct.unpack_from('<H', data, opt)[0]
    if magic not in (0x10b, 0x20b):
        raise ValueError(f'Unsupported PE optional header magic: 0x{magic:x}')
    ddoff = opt + (96 if magic == 0x10b else 112)
    rsrc_rva, rsrc_size = struct.unpack_from('<II', data, ddoff + 8 * 2)
    if not rsrc_rva or not rsrc_size:
        raise ValueError('PE has no resource directory (.rsrc)')

    secs = []
    so = opt + optsz
    for i in range(nsec):
        _, vs, va, rs, ra = struct.unpack_from('<8sIIII', data, so + 40 * i)
        secs.append((va, max(vs, rs), ra))

    def rva_to_off(rva):
        for va, sz, ra in secs:
            if va <= rva < va + sz:
                return rva - va + ra
        return None

    rsrc_base = rva_to_off(rsrc_rva)
    if rsrc_base is None:
        raise ValueError('Could not map resource directory RVA to file offset')

    resources = {}  # (type_id, name_or_id, lang_id) -> bytes

    def walk(dir_off, depth, path):
        if depth > 2:
            raise ValueError('Unexpected PE resource directory depth')
        _, _, _, _, n_named, n_id = struct.unpack_from('<IIHHHH', data, dir_off)
        entry_off = dir_off + 16
        for i in range(n_named + n_id):
            name_or_id, offset_to_data = struct.unpack_from('<II', data, entry_off + i * 8)
            if name_or_id & 0x80000000:
                str_off = rsrc_base + (name_or_id & 0x7FFFFFFF)
                slen = struct.unpack_from('<H', data, str_off)[0]
                key = data[str_off + 2:str_off + 2 + slen * 2].decode('utf-16le', errors='replace')
            else:
                key = name_or_id
            if offset_to_data & 0x80000000:
                sub_off = rsrc_base + (offset_to_data & 0x7FFFFFFF)
                walk(sub_off, depth + 1, path + (key,))
            else:
                leaf_off = rsrc_base + offset_to_data
                data_rva, size, _, _ = struct.unpack_from('<IIII', data, leaf_off)
                file_off = rva_to_off(data_rva)
                if file_off is None or file_off + size > len(data):
                    raise ValueError(f'Invalid resource leaf RVA 0x{data_rva:x} size {size}')
                resources[path + (key,)] = data[file_off:file_off + size]

    walk(rsrc_base, 0, ())
    return resources
