#!/usr/bin/env python3
"""Build trimmed PHP components of other branches to test replacing components/php."""
import argparse
import os
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), 'build'))
import build  # noqa: E402

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('--out', required=True, help='receives <branch>/php')
parser.add_argument('--cache', default=os.path.join(build.REPO, '.cache'), help='cache used by build.py')
parser.add_argument('branches', nargs='+')
args = parser.parse_args()
for branch in args.branches:
    source = build.php_source(branch)
    archive, digest = build.download(source['url'], args.cache, source['name'], source['sha256'])
    folder = build.unpack(archive, args.cache, f'php-{digest[:16]}')
    build.build_php(folder, os.path.join(args.out, branch), os.path.join(args.cache, 'vcruntime'),
                    os.path.join(args.cache, 'cacert.pem'))
    build.log(f'PHP {source["version"]} component ready')
