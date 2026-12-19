"""Extract the Markdown notes for one final release."""

import argparse
from pathlib import Path

from package_layout import changelog_sections, valid_version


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


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--version', required=True)
    parser.add_argument('--changelog', required=True, type=Path)
    parser.add_argument('--out', required=True, type=Path)
    args = parser.parse_args()
    try:
        contents = args.changelog.read_text(encoding='utf-8')
        notes = extract_release_notes(args.version, contents)
        args.out.write_text(notes + '\n', encoding='utf-8', newline='\n')
    except (OSError, ValueError) as exc:
        parser.exit(2, f'release_notes.py: error: {exc}\n')


if __name__ == '__main__':
    main()
