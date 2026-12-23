#!/usr/bin/env python3
"""Smoke test of a built package on the Linux build host.

What it proves (without Windows):
  * the bundled MariaDB data directory starts (Linux build of the same version)
    and accepts root/simplew over TCP 127.0.0.1
  * phpMyAdmin with the shipped config.inc.php logs in via cookie auth and
    lists databases (host PHP 8.x, port read from the package-style settings path)
  * root/index.php renders without PHP errors
  * app/settings/httpd.conf passes `apache2 -t` after mapping Windows-only lines
    to their Linux equivalents (syntax / directive check only)

Usage: python3 tests/test_linux.py dist/<package-folder> [--cache <build-cache>]
"""
import argparse
import glob
import html
import http.cookiejar
import os
import re
import shutil
import socket
import subprocess
import sys
import tempfile
import time
import urllib.parse
import urllib.request

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(HERE, 'build'))
import build  # noqa: E402
from package_layout import layout_errors, validate_package_identity, validate_package_layout  # noqa: E402
from launcher_version import assert_launcher_version  # noqa: E402

parser = argparse.ArgumentParser(description='Smoke test of a built package on the Linux build host.')
parser.add_argument('package')
parser.add_argument('--cache', default=os.path.join(HERE, '.cache'), help='cache used by build.py')
args = parser.parse_args()
PKG = os.path.abspath(args.package)
COMPONENTS = os.path.join(PKG, 'components')
results = []


def check(name, ok, detail=''):
    results.append((name, ok))
    print(f'[{"PASS" if ok else "FAIL"}] {name}' + (f' - {detail}' if detail else ''), flush=True)


def free_port():
    s = socket.socket()
    s.bind(('127.0.0.1', 0))
    p = s.getsockname()[1]
    s.close()
    return p


def wait_port(port, t=30):
    end = time.time() + t
    while time.time() < end:
        try:
            socket.create_connection(('127.0.0.1', port), 1).close()
            return True
        except OSError:
            time.sleep(0.3)
    return False


# ------------------------------------------------------------- package layout
validate_package_layout(PKG)
check('staged package layout', True)
check('settings directory ships only templates and languages',
      set(os.listdir(os.path.join(PKG, 'app/settings'))) == {'httpd.conf', 'my.ini', 'php.ini', 'phpmyadmin.php', 'cacert.pem', 'lang'})
zpath = PKG.rstrip('/') + '.zip'
version, _ = validate_package_identity(PKG, zpath if os.path.isfile(zpath) else None)
with open(os.path.join(PKG, 'SimpleWAMP.exe'), 'rb') as exe:
    assert_launcher_version(exe.read(), version)
check('package identity and EXE version match build metadata', True)
if os.path.exists(zpath):
    import zipfile
    name = os.path.basename(PKG.rstrip('/'))
    with zipfile.ZipFile(zpath) as zf:
        entries = set(zf.namelist())
    want_dirs = {os.path.join(name, os.path.relpath(r, PKG), '').replace('/./', '/') for r, _, _ in os.walk(PKG)}
    want_files = {os.path.join(name, os.path.relpath(os.path.join(r, f), PKG)) for r, _, fs in os.walk(PKG) for f in fs}
    want = want_dirs | want_files
    differences = sorted(want ^ entries)
    check('zip exactly matches staged folders and files (including empty directories)',
          not differences, f'differences: {differences[:5]}' if differences else f'{len(entries)} entries')
    errors = layout_errors(item[len(name) + 1:] for item in entries if item.startswith(f'{name}/') and item != f'{name}/')
    check('zip package layout', not errors, '; '.join(errors))
    check('zip contains an empty launcher log directory', f'{name}/app/logs/' in entries)

def find_linux_mariadb(cache, package):
    # Prefer the digest-specific cache directory over an older unversioned extraction.
    with open(os.path.join(package, 'app/docs/BUILD-INFO.txt'), encoding='utf-8') as f:
        info = f.read()
    linux_info = re.search(r'^mariadb_linux\s+(\S+)[^\n]*\n[ \t]+sha256 ([a-fA-F0-9]{64})', info, re.M)
    if not linux_info:
        raise SystemExit('BUILD-INFO.txt has no Linux MariaDB version and SHA-256; build the package on Linux first.')
    version, digest = linux_info.groups()
    cache_root = os.path.join(cache, 'x')
    candidates = sorted(glob.glob(os.path.join(cache_root, 'mariadb_linux*', '*', 'bin', 'mariadbd')))
    for key in ('mariadb_linux-' + digest[:16].lower(), 'mariadb_linux'):
        for server in candidates:
            if os.path.relpath(server, cache_root).split(os.sep)[0] != key or not os.access(server, os.X_OK):
                continue
            if key == 'mariadb_linux':
                probe = subprocess.run([server, '--no-defaults', '--version'], capture_output=True, text=True, timeout=10)
                if probe.returncode != 0 or not re.search(r'\b' + re.escape(version) + r'(?=-MariaDB\b)', probe.stdout):
                    continue
            return os.path.dirname(os.path.dirname(server))
    raise SystemExit(f'MariaDB {version} Linux bintar not found for {package} in {cache_root}; use the cache from build.py.')


linux = find_linux_mariadb(args.cache, PKG)
print(f'Using Linux MariaDB: {linux}', flush=True)
tmp = tempfile.mkdtemp(prefix='simplewamp-test-')
procs = []
try:
    # ---------------------------------------------------------- MariaDB
    data = os.path.join(tmp, 'data')
    shutil.copytree(os.path.join(PKG, 'data/mysql'), data)
    dbport = free_port()
    procs.append(subprocess.Popen(
        [os.path.join(linux, 'bin/mariadbd'), '--no-defaults', f'--basedir={linux}', f'--datadir={data}',
         f'--socket={tmp}/s.sock', f'--port={dbport}', '--bind-address=127.0.0.1', '--skip-name-resolve',
         f'--pid-file={tmp}/m.pid', f'--log-error={tmp}/m.err', f'--tmpdir={tmp}', *build.DB_INIT_OPTS]))
    check('MariaDB starts on packaged datadir', wait_port(dbport), f'port {dbport}')
    r = subprocess.run([os.path.join(linux, 'bin/mariadb'), '--no-defaults', '-h127.0.0.1', f'-P{dbport}',
                        '-uroot', '-psimplew', '-N', '-B', '-e', 'SELECT CURRENT_USER(), @@version'],
                       capture_output=True, text=True)
    check('root/simplew login over TCP', r.returncode == 0, (r.stdout or r.stderr).strip())
    r = subprocess.run([os.path.join(linux, 'bin/mariadb'), '--no-defaults', '-h127.0.0.1', f'-P{dbport}',
                        '-uroot', '-pwrong', '-e', 'SELECT 1'], capture_output=True, text=True)
    check('wrong password rejected (access denied)', r.returncode != 0 and 'ERROR 1045' in r.stderr)
    r = subprocess.run([os.path.join(linux, 'bin/mariadb'), '--no-defaults', '-h127.0.0.1', f'-P{dbport}',
                        '-uroot', '--skip-password', '-e', 'SELECT 1'], capture_output=True, text=True)
    check('empty password rejected (access denied)', r.returncode != 0 and 'ERROR 1045' in r.stderr)

    # ------------------------------------------------------- phpMyAdmin
    pma = os.path.join(tmp, 'components/phpmyadmin')
    shutil.copytree(os.path.join(COMPONENTS, 'phpmyadmin'), pma)
    os.makedirs(os.path.join(tmp, 'app/settings'))
    with open(os.path.join(tmp, 'app/settings/simplewamp.ini'), 'w', encoding='utf-8') as ini:
        ini.write(f'[servers]\nmariadb_port={dbport}\n')
    shutil.copy(os.path.join(PKG, 'app/settings/phpmyadmin.php'), os.path.join(tmp, 'app/settings'))
    with open(os.path.join(tmp, 'app/settings/phpmyadmin.secret'), 'w', encoding='ascii') as secret:
        secret.write(os.urandom(16).hex())  # The launcher creates it on Windows.
    os.makedirs(os.path.join(tmp, 'app/tmp/phpmyadmin'))
    webport = free_port()
    procs.append(subprocess.Popen(
        ['php', '-d', 'mysqli.default_port=1', '-d', f'session.save_path={tmp}',
         '-S', f'127.0.0.1:{webport}', '-t', pma], stdout=subprocess.DEVNULL, stderr=open(f'{tmp}/php.log', 'w')))
    wait_port(webport)
    jar = http.cookiejar.CookieJar()
    op = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(jar))
    base = f'http://127.0.0.1:{webport}/'
    page = op.open(base + 'index.php').read().decode()
    m = re.search(r'name="token" value="([^"]+)"', page)
    check('phpMyAdmin login page', bool(m) and 'pma_username' in page)
    body = urllib.parse.urlencode({'pma_username': 'root', 'pma_password': 'simplew', 'server': '1',
                                   'token': html.unescape(m.group(1)) if m else '', 'route': '/'}).encode()
    page = op.open(base + 'index.php?route=/', body).read().decode()
    logged = 'logout' in page.lower() and 'pma_username' not in page
    check('phpMyAdmin cookie login root/simplew', logged)
    check('phpMyAdmin configuration storage is ready', logged and '/check-relations' not in page)
    page = op.open(base + 'index.php?route=/server/databases').read().decode()
    check('phpMyAdmin server info', '11.4' in page or 'MariaDB' in page or 'information_schema' in page)

    # ---------------------------------------------------------- root/
    rootport = free_port()
    procs.append(subprocess.Popen(['php', '-S', f'127.0.0.1:{rootport}', '-t', os.path.join(PKG, 'root')],
                                  stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL))
    wait_port(rootport)
    start = f'http://127.0.0.1:{rootport}/'
    page = urllib.request.urlopen(start + 'index.php').read().decode()
    errs = re.findall(r'(Fatal error|Parse error|Warning|Deprecated)</b>', page)
    check('root/index.php renders', 'PHP <strong>' in page and not errs, f'php errors: {errs or "none"}')
    pma_version = glob.glob(os.path.join(COMPONENTS, 'phpmyadmin/RELEASE-DATE-*'))[0].rsplit('-', 1)[1]
    check('start page reads versions from the installed components',
          'MariaDB <strong>11.4.' in page and 'Apache <strong>2.4.' in page and f'phpMyAdmin <strong>{pma_version}<' in page)
    check('start page offers phpinfo', 'PHP Version' in urllib.request.urlopen(start + '?phpinfo').read().decode())

    # ------------------------------------------------- httpd.conf syntax
    conf = open(os.path.join(PKG, 'app/settings/httpd.conf'), encoding='utf-8').read()
    conf = conf.replace('{rootdir}', '{path}/root').replace('{phpmyadmin}', '{path}/components/phpmyadmin').replace('{php}', '{path}/components/php-8.4')\
        .replace('{path}', PKG).replace('{port}', str(free_port()))
    out = []
    for line in conf.splitlines():
        if line.startswith(('Include ', 'PHPIniDir', 'ThreadsPerChild')):
            continue
        mm = re.match(r'LoadModule (\w+) modules/(mod_\w+\.so)', line)
        if mm:
            so = f'/usr/lib/apache2/modules/{mm.group(2)}'
            if not os.path.exists(so):
                continue  # Windows-only (mod_isapi) or built-in on Debian
            line = f'LoadModule {mm.group(1)} {so}'
        out.append(line)
    conf = ('LoadModule mpm_event_module /usr/lib/apache2/modules/mod_mpm_event.so\n'
            + '\n'.join(out).replace(f'"{COMPONENTS}/apache2"', f'"{tmp}"')
            .replace(f'{PKG}/app/tmp', f'{tmp}/app/tmp')
            .replace(f'{PKG}/app/logs', f'{tmp}/app/logs'))
    os.makedirs(f'{tmp}/app/logs', exist_ok=True)
    shutil.copy(os.path.join(COMPONENTS, 'apache2/conf/mime.types'), f'{tmp}/mime.types')
    conf = conf.replace('TypesConfig conf/mime.types', f'TypesConfig {tmp}/mime.types')
    open(f'{tmp}/httpd.conf', 'w').write(conf)
    r = subprocess.run(['/usr/sbin/apache2', '-t', '-f', f'{tmp}/httpd.conf'], capture_output=True, text=True)
    check('httpd.conf syntax (apache2 -t)', r.returncode == 0, (r.stderr or r.stdout).strip().splitlines()[-1])
finally:
    for p in procs:
        p.terminate()
    for p in procs:
        try:
            p.wait(20)
        except Exception:
            p.kill()
    shutil.rmtree(tmp, ignore_errors=True)

failed = [n for n, ok in results if not ok]
print(f'\n{len(results) - len(failed)}/{len(results)} passed')
sys.exit(1 if failed else 0)
