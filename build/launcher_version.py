"""Read and validate the Win32 version resource without running the launcher."""
import struct

from pe_resources import parse_pe_resources


def _version_block(data, start, limit):
    length, value_length, kind = struct.unpack_from('<HHH', data, start)
    end = start + length
    if length < 8 or end > limit:
        raise ValueError('Invalid VersionInfo block size')
    key_start = start + 6
    key_end = key_start
    while key_end + 2 <= end and data[key_end:key_end + 2] != b'\0\0':
        key_end += 2
    if key_end + 2 > end:
        raise ValueError('Unterminated VersionInfo key')
    key = data[key_start:key_end].decode('utf-16le')
    value_start = (key_end + 5) & ~3
    value_end = value_start + value_length * (2 if kind == 1 else 1)
    if value_length and value_end > end:
        raise ValueError('Truncated VersionInfo value')
    return key, data[value_start:value_end], (value_end + 3) & ~3, end


def _children(data, cursor, end):
    while cursor + 6 <= end:
        key, value, child, following = _version_block(data, cursor, end)
        yield key, value, child, following
        cursor = (following + 3) & ~3


def _version_text(ms, ls):
    return '.'.join(map(str, (ms >> 16, ms & 0xFFFF, ls >> 16, ls & 0xFFFF)))


def _read_launcher_version_tables(exe):
    tables_found = []
    for key, data in parse_pe_resources(exe).items():
        if key[:2] != (16, 1):  # RT_VERSION, conventional VS_VERSION_INFO resource ID
            continue
        label, fixed, children, end = _version_block(data, 0, len(data))
        if label != 'VS_VERSION_INFO' or len(fixed) != 52:
            raise ValueError('Missing VS_FIXEDFILEINFO')
        signature, _, file_ms, file_ls, product_ms, product_ls = struct.unpack_from('<6I', fixed)
        if signature != 0xFEEF04BD:
            raise ValueError('Invalid VS_FIXEDFILEINFO signature')
        for name, _, tables, tables_end in _children(data, children, end):
            if name != 'StringFileInfo':
                continue
            for _, _, strings, strings_end in _children(data, tables, tables_end):
                fields = {field: value.decode('utf-16le').rstrip('\0')
                          for field, value, _, _ in _children(data, strings, strings_end)}
                tables_found.append((_version_text(file_ms, file_ls), _version_text(product_ms, product_ls), fields))
    if not tables_found:
        raise ValueError('Launcher has no VersionInfo strings')
    return tables_found


def read_launcher_versions(exe):
    """Return (fixed file, fixed product, FileVersion string, ProductVersion string) per translation."""
    return [(file, product, fields.get('FileVersion'), fields.get('ProductVersion'))
            for file, product, fields in _read_launcher_version_tables(exe)]


def read_launcher_details(exe):
    """Return decoded UTF-16LE resource strings for each translation."""
    return [fields for _, _, fields in _read_launcher_version_tables(exe)]


def assert_launcher_details(exe):
    for fields in read_launcher_details(exe):
        for field, expected in {'LegalCopyright': '© 2026 IDžOR', 'CompanyName': 'IDžOR',
                                'ProductName': 'SimpleWAMP', 'FileDescription': 'SimpleWAMP'}.items():
            if fields.get(field) != expected:
                raise ValueError(f'launcher {field} must be {expected!r}; found {fields.get(field)!r}')


def assert_launcher_version(exe, version):
    fixed_version = f'{version.partition("-")[0]}.0'
    expected = (fixed_version, fixed_version, version, version)
    for actual in read_launcher_versions(exe):
        if actual != expected:
            raise ValueError(f'launcher must have FileVersion and ProductVersion strings {version} '
                             f'and fixed file/product versions {fixed_version}; '
                             f'found fixed file/product={actual[:2]!r}, strings={actual[2:]!r}')
