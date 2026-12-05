"""Minimal MS-CAB (MSZIP / uncompressed) extractor, stdlib only.

extract_cab(data_bytes, offset=0) -> dict{name: bytes}
"""
import struct, zlib


def extract_cab(d, off=0):
    (sig, _, cb_cabinet, _, coff_files, _, vmin, vmaj, c_folders, c_files, flags,
     set_id, i_cab) = struct.unpack_from('<4sIIIIIBBHHHHH', d, off)
    assert sig == b'MSCF', 'not a cabinet'
    p = off + 36
    cb_cf_folder = cb_cf_data = 0
    if flags & 4:
        cb_res, cb_cf_folder, cb_cf_data = struct.unpack_from('<HBB', d, p)
        p += 4 + cb_res
    if flags & 1:  # prev cabinet
        for _ in range(2):
            p = d.index(b'\0', p) + 1
    if flags & 2:  # next cabinet
        for _ in range(2):
            p = d.index(b'\0', p) + 1
    folders = []
    for _ in range(c_folders):
        coff_start, c_data, type_comp = struct.unpack_from('<IHH', d, p)
        folders.append((coff_start, c_data, type_comp & 0x0F))
        p += 8 + cb_cf_folder
    # decompress folders
    fdata = []
    for coff_start, c_data, comp in folders:
        q = off + coff_start
        out = bytearray()
        for _ in range(c_data):
            csum, cb_data, cb_uncomp = struct.unpack_from('<IHH', d, q)
            q += 8 + cb_cf_data
            blk = d[q:q + cb_data]
            q += cb_data
            if comp == 0:
                out += blk
            elif comp == 1:
                assert blk[:2] == b'CK', 'bad MSZIP block'
                window = bytes(out[-32768:])
                dec = zlib.decompressobj(-15, zdict=window) if window else zlib.decompressobj(-15)
                out += dec.decompress(blk[2:]) + dec.flush()
            else:
                raise NotImplementedError(f'compression {comp} (LZX/Quantum) unsupported')
        fdata.append(bytes(out))
    files = {}
    p = off + coff_files
    for _ in range(c_files):
        cb_file, uoff, ifolder, date, time, attribs = struct.unpack_from('<IIHHHH', d, p)
        p += 16
        e = d.index(b'\0', p)
        name = d[p:e].decode('utf-8' if attribs & 0x80 else 'latin-1')
        p = e + 1
        files[name] = fdata[ifolder][uoff:uoff + cb_file]
    return files
