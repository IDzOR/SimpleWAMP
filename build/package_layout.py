"""Validate the layout of a staged or extracted SimpleWAMP package."""

import argparse
from pathlib import Path
import re
import struct
import zipfile

from launcher_version import assert_launcher_version

APP = 'app'
COMPONENTS = 'components'
DATA = 'data'
MARIA_DATA = f'{DATA}/mysql'
MARIA_COMPONENT = f'{COMPONENTS}/mysql'
DOCS = f'{APP}/docs'
SETTINGS = f'{APP}/settings'
LANG = f'{SETTINGS}/lang'
LOGS = f'{APP}/logs'
TMP = f'{APP}/tmp'
PMA_TMP = f'{TMP}/phpmyadmin'
EXACT_CONTENTS = {
    '': frozenset({'SimpleWAMP.exe', 'LICENSE', 'README.txt', 'root/', f'{DATA}/', f'{COMPONENTS}/', f'{APP}/'}),
    APP: frozenset(f'{name}/' for name in (SETTINGS, LOGS, DOCS, TMP)),
    COMPONENTS: frozenset(f'{COMPONENTS}/{name}/' for name in ('apache2', 'php-8.4', 'mysql', 'phpmyadmin')),
    DATA: frozenset({f'{MARIA_DATA}/'}),
    DOCS: frozenset(f'{DOCS}/{name}' for name in ('GUIDE.md', 'GUIDE.cs.md', 'THIRD-PARTY.md', 'BUILD-INFO.txt', 'CHANGELOG.md')),
    SETTINGS: frozenset({f'{LANG}/', *(f'{SETTINGS}/{name}' for name in ('httpd.conf', 'php.ini', 'my.ini', 'phpmyadmin.php', 'cacert.pem'))}),
    LANG: frozenset(f'{LANG}/{name}.ini' for name in ('cs', 'en')),
    TMP: frozenset({f'{TMP}/.keep'}),
}
REQUIRED = frozenset().union(*EXACT_CONTENTS.values(), {f'{MARIA_DATA}/mysql/'})


def layout_errors(entries):
    """Return errors for relative POSIX names; a trailing slash denotes a directory."""
    entries = set(entries)
    errors = [f'missing {name}' for name in sorted(REQUIRED - entries)]
    for directory, allowed in EXACT_CONTENTS.items():
        children = {name for name in entries if name.rstrip('/').rpartition('/')[0] == directory}
        errors.extend(f'unexpected entry {name}' for name in sorted(children - allowed))
    for name in sorted(entries):
        path = name.rstrip('/').casefold()
        base = path.rpartition('/')[2]
        if path == f'{MARIA_COMPONENT}/data':
            errors.append(f'database data must not be stored in {name}')
        elif ((path.startswith(f'{LOGS}/') and name != f'{LOGS}/.keep')
              or (path.startswith(f'{TMP}/') and name != f'{TMP}/.keep')
              or path == f'{MARIA_DATA}/mysql_error.log' or base.endswith('.pid')
              or base == 'simplewamp.exe.config'):
            errors.append(f'unexpected runtime state {name}')
    return errors


def validate_package_layout(folder):
    folder = Path(folder)
    entries = {path.relative_to(folder).as_posix() + ('/' if path.is_dir() else '')
               for path in folder.rglob('*')}
    errors = layout_errors(entries)
    if errors:
        raise SystemExit('Invalid package layout:\n  ' + '\n  '.join(errors))


PACKAGE_PREFIX = 'SimpleWAMP-'
COMMIT_ID = r'[0-9a-f]{7}'
SEMVER = r'(?:0|[1-9][0-9]{0,4})(?:\.(?:0|[1-9][0-9]{0,4})){2}'


def valid_version(version):
    match = re.fullmatch(rf'({SEMVER})(?:-beta\.([1-9][0-9]{{0,4}}))?', version)
    if not match:
        return False
    parts = match[1].split('.') + ([match[2]] if match[2] else [])
    return all(int(part) <= 65534 for part in parts)


def build_identity(lines):
    if len(lines) < 2 or not lines[0].startswith('Build commit: ') or not lines[1].startswith('Version: '):
        raise ValueError('BUILD-INFO.txt must start with Build commit: and Version: lines')
    commit = lines[0].removeprefix('Build commit: ')
    version = lines[1].removeprefix('Version: ')
    if not re.fullmatch(COMMIT_ID, commit) or not valid_version(version):
        raise ValueError('BUILD-INFO.txt has an invalid commit or version')
    return version, commit


def _changelog_lines(contents):
    """Yield (start, end, text) for logical lines after ignoring HTML comments."""
    start = cursor = 0
    parts = []
    # Match the splitlines() separators, but only outside HTML comments.
    for match in re.finditer(r'<!--.*?(?:-->|\Z)|(\r\n|[\n\r\v\f\x1c-\x1e\x85\u2028\u2029])', contents, re.DOTALL):
        parts.append(contents[cursor:match.start()])
        cursor = match.end()
        if match[1]:
            yield start, cursor, ''.join(parts)
            start = cursor
            parts.clear()
    yield start, len(contents), ''.join(parts) + contents[cursor:]


def changelog_sections(contents):
    """Return (version, original body, has content) for recognized release sections."""
    headings = []
    sections = []
    lines = list(_changelog_lines(contents))
    fence = None
    for index, (_, _, line) in enumerate(lines):
        marker = re.match(r'^ {0,3}(`{3,}|~{3,})(.*)$', line)
        if fence is not None:
            if marker and marker[1][0] == fence[0] and len(marker[1]) >= len(fence) and not marker[2].strip():
                fence = None
            continue
        if marker:
            fence = marker[1]
            continue
        if re.match(r'^ {0,3}##[ \t]+', line):
            sections.append(index)
        if not re.match(r'^ {0,3}##[ \t]+\[', line):
            continue
        match = re.fullmatch(r' {0,3}##[ \t]+\[([^\]]+)\](?: - [0-9]{4}-[0-9]{2}-[0-9]{2})?[ \t]*', line)
        if not match:
            raise ValueError('CHANGELOG.md contains an invalid release heading')
        if match[1] == 'Unreleased':
            continue
        if not re.fullmatch(SEMVER, match[1]) or not valid_version(match[1]):
            raise ValueError('CHANGELOG.md contains an invalid release version')
        headings.append((match[1], index))

    releases = []
    next_section = dict(zip(sections, sections[1:] + [len(lines)]))
    for heading, start in headings:
        end = next_section[start]
        has_content = any(line.strip() and not re.match(r'^ {0,3}(?:#+[ \t]+|`{3,}|~{3,}|[-*+]\s*$)', line)
                          for _, _, line in lines[start + 1:end])
        body_end = lines[end][0] if end < len(lines) else len(contents)
        releases.append((heading, contents[lines[start][1]:body_end], has_content))
    return releases


def changelog_errors(version, contents):
    """Check real release headings in newest-first numerical order."""
    version = version.partition('-')[0]
    try:
        releases = changelog_sections(contents)
    except ValueError as exc:
        return [str(exc)]

    errors = []
    if not releases or releases[0][0] != version:
        errors.append(f'CHANGELOG.md newest release must be ## [{version}]')
    elif not releases[0][2]:
        errors.append(f'CHANGELOG.md release [{version}] must have a non-empty body')
    keys = [tuple(map(int, heading.split('.'))) for heading, _, _ in releases]
    if any(older >= newer for newer, older in zip(keys, keys[1:])):
        errors.append('CHANGELOG.md versions must be strictly descending')
    return errors


def package_name(version):
    return f'{PACKAGE_PREFIX}{version}'


def identity_errors(folder_name, zip_stem, lines):
    """Check that the package directory, optional ZIP and metadata identify the same build."""
    try:
        version, _ = build_identity(lines)
    except ValueError as exc:
        return [str(exc)]
    errors = []
    expected = package_name(version)
    if folder_name != expected:
        errors.append(f'package folder {folder_name!r} must be {expected!r}')
    if zip_stem is not None and zip_stem != folder_name:
        errors.append(f'ZIP name {zip_stem!r} must match package folder {folder_name!r}')
    return errors


def validate_package_identity(folder, archive=None):
    """Require version-only package names and matching build metadata."""
    folder = Path(folder)
    info = f'{DOCS}/BUILD-INFO.txt'
    with (folder / info).open(encoding='utf-8') as stream:
        lines = [stream.readline().rstrip('\r\n') for _ in range(2)]
    archive = Path(archive) if archive is not None else None
    if archive is not None and archive.suffix != '.zip':
        raise SystemExit('Invalid package identity: archive must end with .zip')
    stem = archive.stem if archive is not None else None
    errors = identity_errors(folder.name, stem, lines)
    if archive is not None and not errors:
        with zipfile.ZipFile(archive) as zipped:
            entries = set(zipped.namelist())
            roots = {entry.partition('/')[0] for entry in entries}
            if roots != {folder.name}:
                errors.append(f'ZIP must contain only the {folder.name!r} folder, found {sorted(roots)!r}')
            info_path = f'{folder.name}/{info}'
            if info_path not in entries:
                errors.append(f'ZIP is missing {info_path}')
            else:
                with zipped.open(info_path) as stream:
                    zip_lines = [stream.readline().decode('utf-8').rstrip('\r\n') for _ in range(2)]
                if zip_lines != lines:
                    errors.append('ZIP Build commit/Version metadata does not match the extracted package')
    if errors:
        raise SystemExit('Invalid package identity:\n  ' + '\n  '.join(errors))
    return build_identity(lines)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('folder', help='staged or extracted package folder')
    parser.add_argument('--archive', help='verify the ZIP name, root folder and build identity too')
    args = parser.parse_args()
    validate_package_layout(args.folder)
    version, commit = validate_package_identity(args.folder, args.archive)
    try:
        assert_launcher_version((Path(args.folder) / 'SimpleWAMP.exe').read_bytes(), version)
    except (ValueError, struct.error) as exc:
        raise SystemExit(f'Invalid launcher version: {exc}') from None
    print(f'Package layout, identity and launcher version: OK (version {version}, commit {commit})')


if __name__ == '__main__':
    main()
