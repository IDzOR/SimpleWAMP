import struct, sys, os

def imports(path):
    d = open(path, 'rb').read()
    pe = struct.unpack_from('<I', d, 0x3c)[0]
    nsec = struct.unpack_from('<H', d, pe + 6)[0]
    optsz = struct.unpack_from('<H', d, pe + 20)[0]
    opt = pe + 24
    magic = struct.unpack_from('<H', d, opt)[0]
    ddoff = opt + (96 if magic == 0x10b else 112)
    secs = []
    so = opt + optsz
    for i in range(nsec):
        _, vs, va, rs, ra = struct.unpack_from('<8sIIII', d, so + 40 * i)
        secs.append((va, max(vs, rs), ra))

    def rva(r):
        for va, sz, ra in secs:
            if va <= r < va + sz:
                return r - va + ra
        return None

    names = set()
    for idx, size in ((1, 20), (13, 32)):  # import, delay import
        r, s = struct.unpack_from('<II', d, ddoff + 8 * idx)
        if not r:
            continue
        o = rva(r)
        while o is not None and o + size <= len(d):
            nr = struct.unpack_from('<I', d, o + (12 if idx == 1 else 4))[0]
            if nr == 0:
                break
            no = rva(nr)
            if no is None:
                break
            names.add(d[no:d.index(b'\0', no)].decode().lower())
            o += size
    return names

def closure(start, dirs):
    files = {}
    for dd in dirs:
        for f in os.listdir(dd):
            files.setdefault(f.lower(), os.path.join(dd, f))
    todo = [s.lower() for s in start]
    seen, external = set(), set()
    while todo:
        n = todo.pop()
        if n in seen:
            continue
        seen.add(n)
        p = files.get(n)
        if not p:
            external.add(n)
            continue
        todo += list(imports(p))
    local = sorted(n for n in seen if n in files)
    return local, sorted(external), files

if __name__ == '__main__':
    dirs = sys.argv[1].split(':')
    local, ext, files = closure(sys.argv[2:], dirs)
    tot = 0
    for n in local:
        sz = os.path.getsize(files[n]); tot += sz
        print(f'{sz/1e6:8.2f} MB  {n}')
    print(f'TOTAL {tot/1e6:.1f} MB')
    print('external:', ' '.join(e for e in ext if not e.startswith(('api-ms', 'ext-ms'))))
