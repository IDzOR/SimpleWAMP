#!/usr/bin/env python3
"""Build separate component ZIPs. Each one is extracted into the SimpleWAMP folder."""
import argparse
import hashlib
import json
import os
import shutil
import sys

import build

FOLDERS = {'apache': 'apache2', 'php': 'php', 'mariadb': 'mysql', 'phpmyadmin': 'phpmyadmin'}
SOURCE_KEYS = {'apache': 'apache', 'mariadb': 'mariadb', 'phpmyadmin': 'pma'}
MANIFEST = 'simplewamp-component.json'  # Records the package revision, which the binaries cannot tell.
SOURCES = {'apache': 'https://archive.apache.org/dist/httpd/',
           'php': 'https://www.php.net/releases/',
           'mariadb': 'https://archive.mariadb.org/',
           'phpmyadmin': 'https://www.phpmyadmin.net/downloads/'}


def package_id(component, version, revision):
    return f'{component}-{version}-{revision}'


def in_branch(version, branch):
    return version.startswith(branch + '.')


def needs_old_pma(branch):
    return tuple(map(int, branch.split('.'))) < (7, 2)


def is_old_pma(item):
    return item['component'] == 'phpmyadmin' and build.OLD_PMA[0].startswith(item['branch'] + '.')


def target_folder(item):
    """Old branches need SimpleWAMP 0.6, where versions live side by side; the others also replace the folder of 0.5.2."""
    if item['component'] == 'php' and item['branch'] in build.OLD_PHP:
        return f'php-{item["branch"]}'
    if is_old_pma(item):
        return f'phpmyadmin-{item["branch"]}'
    return FOLDERS[item['component']]


def notes(entry, title, source_url):
    folder = f'components/{target_folder(entry)}'
    requires = ', '.join(f'{name} {value}' for name, value in entry['requires'].items())
    return (f'{title} {entry["version"]} for SimpleWAMP (x64).\n\n'
            f'Requires: {requires}\n\n'
            + (f'1. Stop both servers in SimpleWAMP.\n2. Delete the `{folder}` folder.\n'
               f'3. Extract the ZIP into the folder with `SimpleWAMP.exe` and start the servers.\n\n'
               if folder == f'components/{FOLDERS[entry["component"]]}' else
               ('For PHP 5.6 to 7.1, which newer phpMyAdmin does not support.\n\n' if entry['component'] == 'phpmyadmin' else
                'No longer supported upstream and without security fixes; use it only to test old sites.\n\n') +
               'SimpleWAMP downloads it from its PHP page. To install it by hand, extract the ZIP into the folder '
               'with `SimpleWAMP.exe`.\n\n') +
            'Sites, databases and settings are kept.'
            + (' Back up `data/mysql` first: databases cannot return to an older MariaDB series.'
               if entry['component'] == 'mariadb' else '')
            + f'\n\nBuilt from {source_url}\nSources and licenses: {SOURCES[entry["component"]]}\n\n'
            f'SHA-256: `{entry["sha256"]}`\n')


def tested_sets(packages):
    """The Windows test runs every PHP with all other components and the phpMyAdmin series SimpleWAMP selects for it."""
    def others(branch):
        return {p['component']: f'{p["version"]}-{p["revision"]}' for p in packages if p['component'] != 'php'
                and (p['component'] != 'phpmyadmin' or is_old_pma(p) == needs_old_pma(branch))}
    return [{'php': f'{p["version"]}-{p["revision"]}', **others(p['branch'])} for p in packages if p['component'] == 'php']


def build_all(config, published, out, cache):
    os.makedirs(cache, exist_ok=True)
    os.makedirs(out, exist_ok=True)
    src = build.resolve_sources()

    def fetch(source):
        path, digest = build.download(source['url'], cache, source['name'], source['sha256'],
                                      refresh_mismatch=source['name'] == 'cacert.pem')
        return path, digest

    def unpacked(source, key):
        path, digest = fetch(source)
        return build.unpack(path, cache, f'{key}-{digest[:16]}')

    vc_dir = os.path.join(cache, 'vcruntime')
    vc_ver = build.extract_vc_runtime(fetch(src['vcredist'])[0], vc_dir)
    cacert = fetch(src['cacert'])[0]

    # PHP is linked against Apache, so the dependency check always needs a complete tree.
    stage = os.path.join(out, 'stage')
    shutil.rmtree(stage, ignore_errors=True)
    apache = unpacked(src['apache'], 'apache')
    if os.path.isdir(os.path.join(apache, 'Apache24')):
        apache = os.path.join(apache, 'Apache24')
    build.build_apache(apache, stage, vc_dir)
    build.build_mariadb(unpacked(src['mariadb'], 'mariadb'), stage, vc_dir)

    packages = []
    for item in config['packages']:
        component, branch = item['component'], item['branch']
        source = (build.php_source(branch) if component == 'php' else build.pma_source(*build.OLD_PMA) if is_old_pma(item)
                  else src[SOURCE_KEYS[component]])
        version = source['version']
        if not in_branch(version, branch):
            raise SystemExit(f'{component} {version} is not in branch {branch}; update the configuration')
        revision = config.get('revisions', {}).get(f'{component}-{version}', 1)
        name = package_id(component, version, revision)
        target = os.path.join(out, name + '.zip')
        inside = target_folder(item)
        folder = os.path.join(stage, inside)
        if component == 'php':
            shutil.rmtree(folder, ignore_errors=True)
            runtime = build.old_runtime(cache) if branch.startswith('5.') else None
            build.build_php(unpacked(source, 'php'), stage, vc_dir, cacert, inside, runtime)
            build.check_dependencies(stage, inside)
            build.check_vc_runtime(stage, vc_ver)
        elif component == 'phpmyadmin':
            build.build_pma(unpacked(source, 'pma'), stage, inside)
        requires = dict(item['requires'])
        if component != 'phpmyadmin':
            requires['vcruntime'] = '>=' + '.'.join(map(str, build.newest_linker(folder)))
        entry = dict(id=name, component=component, branch=branch, version=version, revision=revision,
                     eol=item.get('eol'), requires=requires)
        old = published.get(name)
        if old:  # A published ZIP never changes; test exactly the file users download.
            path, _ = build.download(old['url'], out, name + '.zip', old['sha256'])
            assert path == target
        else:
            with open(os.path.join(folder, MANIFEST), 'w', encoding='ascii', newline='\n') as f:
                json.dump(dict(component=component, branch=branch, version=version, revision=revision), f, indent=2)
                f.write('\n')
            os.replace(build.archive_package(folder, f'components/{inside}'), target)
        with open(target, 'rb') as f:
            entry['sha256'] = hashlib.file_digest(f, 'sha256').hexdigest()
        entry['size'] = os.path.getsize(target)
        entry['url'] = f'{config["download_url"]}/{name}/{name}.zip'
        packages.append(entry)
        with open(os.path.join(out, name + '.md'), 'w', encoding='utf-8', newline='\n') as f:
            f.write(notes(entry, item['title'], source['url']))
        build.log(f'{name}.zip  {entry["size"] / 1e6:.1f} MB' + ('  (already published)' if old else ''))
    shutil.rmtree(stage)
    return {'schema': 1, 'packages': packages, 'tested': tested_sets(packages)}


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument('--out', required=True)
    ap.add_argument('--cache', default=os.path.join(build.REPO, '.cache'))
    ap.add_argument('--config', help='packages.json of the component repository')
    ap.add_argument('--index', help='published components.json; its ZIPs are reused')
    ap.add_argument('--php', nargs='+', default=[], help='without --config: only these PHP branches')
    a = ap.parse_args()
    if bool(a.config) == bool(a.php):
        ap.error('use either --config or --php')
    if a.config:
        with open(a.config, encoding='utf-8') as f:
            config = json.load(f)
    else:
        config = {'download_url': 'https://unpublished.invalid',
                  'packages': [dict(component='php', branch=b, title='PHP', requires={}) for b in a.php]}
        if any(map(needs_old_pma, a.php)):
            config['packages'].append(dict(component='phpmyadmin', branch='4.9', title='phpMyAdmin', requires={}))
    published = {}
    if a.index:
        with open(a.index, encoding='utf-8') as f:
            published = {p['id']: p for p in json.load(f)['packages']}
    index = build_all(config, published, os.path.abspath(a.out), os.path.abspath(a.cache))
    with open(os.path.join(a.out, 'components.json'), 'w', encoding='utf-8', newline='\n') as f:
        json.dump(index, f, indent=2)
        f.write('\n')


if __name__ == '__main__':
    sys.exit(main())
