"""Render Markdown notes for one final release."""

import argparse
from pathlib import Path
import re
from zipfile import BadZipFile, ZipFile

from package_layout import DOCS, PACKAGE_PREFIX, changelog_sections, valid_version


RELEASE_COMPONENTS = (
    ('apache', 'Apache HTTP Server'),
    ('php', 'PHP'),
    ('mariadb', 'MariaDB'),
    ('pma', 'phpMyAdmin'),
)


def extract_release_notes(version, contents):
    if '-' in version or not valid_version(version):
        raise ValueError('release notes require a final version X.Y.Z')
    matches = [(body, has_content) for heading, body, has_content in changelog_sections(contents)
               if heading == version]
    if not matches:
        raise ValueError(f'CHANGELOG.md is missing release [{version}]')
    if len(matches) != 1:
        raise ValueError(f'CHANGELOG.md contains duplicate release [{version}]')
    body, has_content = matches[0]
    if not has_content:
        raise ValueError(f'CHANGELOG.md release [{version}] must have a non-empty body')
    return body.strip()


def render_component_table(version, archive_path):
    info_path = f'{PACKAGE_PREFIX}{version}/{DOCS}/BUILD-INFO.txt'
    with ZipFile(archive_path) as archive:
        try:
            contents = archive.read(info_path).decode('utf-8')
        except KeyError:
            raise ValueError(f'package ZIP is missing {info_path}') from None

    rows = ['### Included components', '', '| Component | Version |', '|---|---|']
    # BUILD-INFO component rows contain a source key, version and upstream filename.
    fields = [line.split(maxsplit=2) for line in contents.splitlines() if line.strip()]
    for key, label in RELEASE_COMPONENTS:
        matches = [row for row in fields if row[0] == key]
        if not matches:
            raise ValueError(f'BUILD-INFO.txt is missing {label}')
        if len(matches) != 1:
            raise ValueError(f'BUILD-INFO.txt lists {label} more than once')
        row = matches[0]
        if len(row) != 3 or not re.fullmatch(r'[0-9][0-9A-Za-z.+-]*', row[1]):
            raise ValueError(f'BUILD-INFO.txt has no valid version for {label}')
        rows.append(f'| {label} | {row[1]} |')
    return '\n'.join(rows)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--version', required=True)
    parser.add_argument('--changelog', required=True, type=Path)
    parser.add_argument('--out', required=True, type=Path)
    parser.add_argument('--package-zip', type=Path, help='include component versions from the built ZIP')
    args = parser.parse_args()
    try:
        contents = args.changelog.read_text(encoding='utf-8')
        notes = extract_release_notes(args.version, contents)
        if args.package_zip is not None:
            notes += '\n\n' + render_component_table(args.version, args.package_zip)
        args.out.write_text(notes + '\n', encoding='utf-8', newline='\n')
    except (OSError, ValueError, BadZipFile) as exc:
        parser.exit(2, f'release_notes.py: error: {exc}\n')


if __name__ == '__main__':
    main()
