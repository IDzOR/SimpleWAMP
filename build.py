#!/usr/bin/env python3
"""Build a modernized USBWebserver package.

Keeps the original usbwebserver.exe (VB6 launcher, 32-bit) and replaces the
bundled servers with current official x64 builds, trimmed to the files that
are actually needed (static DLL dependency closure):

  * Apache 2.4 (Apache Lounge, Win64)      -> apache2/bin/httpd_usbwv8.exe
  * PHP 8.x Thread Safe x64 (windows.php.net)
  * MariaDB LTS (mariadb.org)               -> mysql/bin/mysqld_usbwv8.exe
  * phpMyAdmin 5.2 (cs locale only)
  * Visual C++ 2015-2026 runtime DLLs, app-local (from Microsoft vc_redist)

The MariaDB data directory is initialized at build time with the Linux build of
the *same* MariaDB version (InnoDB/Aria files are platform independent).

Runs on Linux, Python 3.10+, stdlib only.
Usage:  python3 build.py --usbw-zip "USBWebserver v8.6.zip" [--out dist]
"""
import argparse
import hashlib
import json
import os
import re
import secrets
import shutil
import socket
import subprocess
import sys
import tarfile
import time
import urllib.request
import zipfile

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from cab import extract_cab  # noqa: E402
from peimports import closure, imports  # noqa: E402

# ----------------------------------------------------------------- config
PHP_BRANCH = '8.4'
MARIADB_BRANCH = '11.4'
APACHE_VS = 'VS18'
ROOT_PASSWORD = 'usbw'          # USBWebserver default, documented in its manual
TIMEZONE = 'Europe/Prague'

# Same set USBWebserver 8.6 enabled, translated to PHP 8 names
# (php_mysql and php_imap no longer exist), plus sodium.
PHP_EXTENSIONS = ['curl', 'gd', 'mbstring', 'exif', 'mysqli', 'openssl', 'pdo_mysql',
                  'pdo_pgsql', 'pdo_sqlite', 'pgsql', 'soap', 'sockets', 'sqlite3',
                  'tidy', 'fileinfo', 'zip', 'sodium']

# USBWebserver 8.6 module set + headers/expires/deflate for common .htaccess
APACHE_MODULES = ['access_compat', 'actions', 'alias', 'allowmethods', 'asis', 'auth_basic',
                  'authn_core', 'authn_file', 'authz_core', 'authz_groupfile', 'authz_host',
                  'authz_user', 'autoindex', 'cgi', 'dir', 'env', 'include', 'isapi',
                  'log_config', 'mime', 'negotiation', 'rewrite', 'setenvif', 'vhost_alias',
                  'headers', 'expires', 'filter', 'deflate']

PMA_LOCALES = ['cs']
PMA_THEMES = ['pmahomme']

# Must match templates/my.ini
DB_INIT_OPTS = ['--lower-case-table-names=1', '--innodb-log-file-size=16M',
                '--innodb-undo-tablespaces=0', '--innodb-buffer-pool-size=64M',
                '--character-set-server=utf8mb4', '--performance-schema=OFF']

VC_DLLS = ['vcruntime140.dll', 'vcruntime140_1.dll', 'msvcp140.dll']

# DLLs that come with Windows 10/11 (System32) or are provided by Apache to PHP
SYSTEM_DLLS = set('''kernel32 advapi32 user32 gdi32 ws2_32 wsock32 mswsock shell32 shlwapi ole32
oleaut32 rpcrt4 crypt32 bcrypt ncrypt secur32 iphlpapi dnsapi wldap32 normaliz dbghelp
icuuc icuin userenv psapi version winmm ntdll comdlg32 netapi32 imm32 setupapi cfgmgr32
powrprof comctl32 winhttp wininet mpr dwmapi uxtheme
libapr-1 libaprutil-1 libhttpd'''.split())

UA = 'Mozilla/5.0 (USBWebserver-modern build script)'
HERE = os.path.dirname(os.path.abspath(__file__))


def log(msg):
    print(f'[build] {msg}', flush=True)


# ----------------------------------------------------------- downloading
def fetch(url, binary=True):
    req = urllib.request.Request(url, headers={'User-Agent': UA, 'Referer': url.rsplit('/', 1)[0] + '/'})
    with urllib.request.urlopen(req, timeout=120) as r:
        data = r.read()
    return data if binary else data.decode('utf-8', 'replace')


def download(url, cache, name, sha256=None):
    dest = os.path.join(cache, name)
    if not os.path.exists(dest):
        log(f'download {url}')
        data = fetch(url)
        with open(dest + '.part', 'wb') as f:
            f.write(data)
        os.replace(dest + '.part', dest)
    digest = hashlib.sha256(open(dest, 'rb').read()).hexdigest()
    if sha256 and digest.lower() != sha256.lower():
        os.remove(dest)
        raise SystemExit(f'SHA-256 mismatch for {name}: {digest} != {sha256}')
    log(f'ok {name}  sha256={digest[:16]}…' + (' (verified)' if sha256 else ' (no published hash)'))
    return dest, digest


def resolve_sources():
    src = {}
    # PHP
    rel = json.loads(fetch('https://windows.php.net/downloads/releases/releases.json', False))[PHP_BRANCH]
    key = next(k for k in rel if k.startswith('ts-') and k.endswith('-x64'))
    z = rel[key]['zip']
    src['php'] = dict(version=rel['version'], name=z['path'], sha256=z['sha256'],
                      url='https://windows.php.net/downloads/releases/' + z['path'])
    # MariaDB (Windows zip + Linux bintar of the same version for datadir init)
    j = json.loads(fetch(f'https://downloads.mariadb.org/rest-api/mariadb/{MARIADB_BRANCH}/latest/', False))
    files = [f for r in j['releases'].values() for f in r['files']]
    ver = next(re.search(r'mariadb-([\d.]+)-winx64\.zip$', f['file_name']).group(1)
               for f in files if re.search(r'mariadb-([\d.]+)-winx64\.zip$', f['file_name']))
    for f in files:
        n = f['file_name']
        if n.endswith('-winx64.zip'):
            src['mariadb'] = dict(version=ver, name=n, sha256=f['checksum']['sha256sum'],
                                  url=f['file_download_url'].replace('http://', 'https://'))
        if n.endswith('-linux-systemd-x86_64.tar.gz'):
            src['mariadb_linux'] = dict(version=ver, name=n, sha256=f['checksum']['sha256sum'],
                                        url=f['file_download_url'].replace('http://', 'https://'))
    # Apache Lounge
    page = fetch('https://www.apachelounge.com/download/', False)
    path = re.search(rf'href="(/download/{APACHE_VS}/binaries/httpd-(2\.4\.\d+)-\d+-[Ww]in64-{APACHE_VS}\.zip)"', page)
    url = 'https://www.apachelounge.com' + path.group(1)
    txt = fetch(url + '.txt', False)
    sha = re.search(r'SHA256-Checksum for: [^\n]*\n\s*([0-9A-Fa-f]{64})', txt).group(1)
    src['apache'] = dict(version=path.group(2), name=url.rsplit('/', 1)[1], sha256=sha, url=url)
    # phpMyAdmin
    v = fetch('https://www.phpmyadmin.net/home_page/version.txt', False).split()[0]
    n = f'phpMyAdmin-{v}-all-languages.zip'
    base = f'https://files.phpmyadmin.net/phpMyAdmin/{v}/{n}'
    src['pma'] = dict(version=v, name=n, url=base, sha256=fetch(base + '.sha256', False).split()[0])
    # CA bundle for curl/openssl in PHP
    src['cacert'] = dict(version='curl.se', name='cacert.pem', url='https://curl.se/ca/cacert.pem',
                         sha256=fetch('https://curl.se/ca/cacert.pem.sha256', False).split()[0])
    # VC++ runtime (Microsoft does not publish a hash; recorded in BUILD-INFO)
    src['vcredist'] = dict(version='latest', name='vc_redist.x64.exe', sha256=None,
                           url='https://aka.ms/vc14/vc_redist.x64.exe')
    return src


def unpack(archive, cache, key):
    dest = os.path.join(cache, 'x', key)
    if not os.path.isdir(dest):
        log(f'extract {os.path.basename(archive)}')
        tmp = dest + '.tmp'
        shutil.rmtree(tmp, ignore_errors=True)
        if archive.endswith('.zip'):
            with zipfile.ZipFile(archive) as zf:
                zf.extractall(tmp)
        else:
            with tarfile.open(archive) as tf:
                tf.extractall(tmp, filter='tar')
        os.replace(tmp, dest)
    entries = os.listdir(dest)
    return os.path.join(dest, entries[0]) if len(entries) == 1 and os.path.isdir(os.path.join(dest, entries[0])) else dest


# ------------------------------------------------------------ helpers
def pe_version(path):
    import struct
    d = open(path, 'rb').read()
    i = d.find(b'\xbd\x04\xef\xfe')
    ms, ls = struct.unpack_from('<II', d, i + 8)
    return (ms >> 16, ms & 0xFFFF, ls >> 16, ls & 0xFFFF)


def linker_version(path):
    import struct
    d = open(path, 'rb').read(4096)
    pe = struct.unpack_from('<I', d, 0x3c)[0]
    return d[pe + 26], d[pe + 27]


def copy(src, dst):
    os.makedirs(os.path.dirname(dst), exist_ok=True)
    shutil.copy2(src, dst)


def topo_order(names, files):
    """Order DLLs so that dependencies come first."""
    deps = {n: {i for i in imports(files[n]) if i in names} for n in names}
    out, seen = [], set()

    def visit(n):
        if n in seen:
            return
        seen.add(n)
        for d in sorted(deps[n]):
            visit(d)
        out.append(n)
    for n in sorted(names):
        visit(n)
    return out


def extract_vc_runtime(vc_exe, outdir):
    """Pull the x64 VC++ runtime DLLs out of vc_redist.x64.exe (Burn bundle of MSZIP cabs)."""
    data = open(vc_exe, 'rb').read()
    found = {}
    for m in re.finditer(b'MSCF\0\0\0\0', data):
        try:
            outer = extract_cab(data, m.start())
        except Exception:
            continue
        for blob in outer.values():
            if not blob.startswith(b'MSCF'):
                continue
            try:
                inner = extract_cab(blob)
            except Exception:
                continue
            for name, b in inner.items():
                low = name.lower()
                for dll in VC_DLLS:
                    if low == dll + '_amd64':
                        found[dll] = b
    missing = set(VC_DLLS) - set(found)
    if missing:
        raise SystemExit(f'VC runtime DLLs not found in vc_redist: {missing}')
    os.makedirs(outdir, exist_ok=True)
    for dll, b in found.items():
        with open(os.path.join(outdir, dll), 'wb') as f:
            f.write(b)
    v = pe_version(os.path.join(outdir, 'vcruntime140.dll'))
    log(f'VC++ runtime {".".join(map(str, v))}')
    return v


# ------------------------------------------------------------ components
def build_apache(src_dir, out, vc_dir):
    bindir = os.path.join(src_dir, 'bin')
    moddir = os.path.join(src_dir, 'modules')
    local, _, files = closure(['httpd.exe'] + [f'mod_{m}.so' for m in APACHE_MODULES], [bindir, moddir])
    for n in local:
        if os.path.dirname(files[n]) == moddir:
            continue  # modules are copied below
        copy(files[n], os.path.join(out, 'apache2/bin', 'httpd_usbwv8.exe' if n == 'httpd.exe' else n))
    for dll in VC_DLLS:
        copy(os.path.join(vc_dir, dll), os.path.join(out, 'apache2/bin', dll))
    lines = []
    for m in APACHE_MODULES:
        f = f'mod_{m}.so'
        if not os.path.exists(os.path.join(src_dir, 'modules', f)):
            raise SystemExit(f'Apache module missing: {f}')
        copy(os.path.join(src_dir, 'modules', f), os.path.join(out, 'apache2/modules', f))
        lines.append(f'LoadModule {m}_module modules/{f}')
    copy(os.path.join(src_dir, 'conf/mime.types'), os.path.join(out, 'apache2/conf/mime.types'))
    os.makedirs(os.path.join(out, 'apache2/logs'), exist_ok=True)
    return '\n'.join(lines)


def build_php(src_dir, out, vc_dir):
    start = ['php8apache2_4.dll', 'php.exe'] + [f'php_{e}.dll' for e in PHP_EXTENSIONS]
    for s in start:
        if not os.path.exists(os.path.join(src_dir, 'ext' if s.startswith('php_') else '', s)):
            raise SystemExit(f'PHP file missing: {s}')
    local, _, files = closure(start, [src_dir, os.path.join(src_dir, 'ext')])
    libs = []
    for n in local:
        in_ext = os.path.dirname(files[n]).endswith(os.sep + 'ext')
        copy(files[n], os.path.join(out, 'php', 'ext' if in_ext else '', n))
        if not in_ext and n not in ('php.exe', 'php8apache2_4.dll', 'php8ts.dll'):
            libs.append(n)
    for dll in VC_DLLS:
        copy(os.path.join(vc_dir, dll), os.path.join(out, 'php', dll))
    for f in ('license.txt', 'php.ini-development', 'php.ini-production'):
        copy(os.path.join(src_dir, f), os.path.join(out, 'php', f))
    order = topo_order(set(libs), files)
    return '\n'.join(f'LoadFile "{{path}}/php/{n}"' for n in order)


def php_ini_template(src_dir):
    t = open(os.path.join(src_dir, 'php.ini-development'), encoding='utf-8').read()

    def setv(key, value):
        nonlocal t
        pat = re.compile(rf'^;?\s*{re.escape(key)}\s*=.*$', re.M)
        if pat.search(t):
            t = pat.sub(lambda _: f'{key} = {value}', t, count=1)
        else:
            t += f'\n{key} = {value}\n'

    setv('extension_dir', '"{path}/php/ext"')
    setv('memory_limit', '256M')
    setv('post_max_size', '64M')
    setv('upload_max_filesize', '64M')
    setv('date.timezone', TIMEZONE)
    setv('session.save_path', '"{path}/tmp"')
    setv('upload_tmp_dir', '"{path}/tmp"')
    setv('sys_temp_dir', '"{path}/tmp"')
    setv('error_log', '"{path}/apache2/logs/php_error.log"')
    setv('mysqli.default_port', '{mysqlport}')
    setv('curl.cainfo', '"{path}/php/cacert.pem"')
    setv('openssl.cafile', '"{path}/php/cacert.pem"')
    for e in PHP_EXTENSIONS:
        pat = re.compile(rf'^;extension={re.escape(e)}\s*$', re.M)
        if pat.search(t):
            t = pat.sub(f'extension={e}', t, count=1)
        else:
            t = re.sub(r'^(;extension=xsl\s*)$', rf'\1\nextension={e}', t, count=1, flags=re.M)
    header = ('; USBWebserver (modern build) - PHP template.\n'
              '; Placeholders filled by usbwebserver.exe at every start: {path}, {mysqlport}\n'
              '; Edit THIS file (settings/php.ini); php/php.ini is regenerated.\n\n')
    return header + t.replace('\r\n', '\n')


def build_mariadb(src_dir, out, vc_dir):
    bindir = os.path.join(src_dir, 'bin')
    local, _, files = closure(['mariadbd.exe', 'mariadb-admin.exe', 'mariadb.exe', 'mariadb-dump.exe'], [bindir])
    for n in local:
        if n in VC_DLLS:
            continue
        copy(files[n], os.path.join(out, 'mysql/bin', 'mysqld_usbwv8.exe' if n == 'mariadbd.exe' else n))
    for dll in VC_DLLS:
        copy(os.path.join(vc_dir, dll), os.path.join(out, 'mysql/bin', dll))
    for d in ('english', 'charsets'):
        shutil.copytree(os.path.join(src_dir, 'share', d), os.path.join(out, 'mysql/share', d))
    for f in ('COPYING', 'README.md'):
        if os.path.exists(os.path.join(src_dir, f)):
            copy(os.path.join(src_dir, f), os.path.join(out, 'mysql', f))


def build_pma(src_dir, out):
    def ign(d, names):
        rel = os.path.relpath(d, src_dir)
        if rel == '.':
            return [n for n in names if n in ('doc', 'setup', 'examples', 'config.sample.inc.php')]
        if rel == 'locale':
            return [n for n in names if n not in PMA_LOCALES]
        if rel == 'themes':
            return [n for n in names if os.path.isdir(os.path.join(d, n)) and n not in PMA_THEMES]
        return []
    dst = os.path.join(out, 'phpmyadmin')
    shutil.copytree(src_dir, dst, ignore=ign)
    os.makedirs(os.path.join(dst, 'tmp'), exist_ok=True)
    cfg = open(os.path.join(HERE, 'templates/config.inc.php'), encoding='utf-8').read()
    cfg = cfg.replace('@@BLOWFISH@@', secrets.token_hex(16))  # 32 chars
    with open(os.path.join(dst, 'config.inc.php'), 'w', encoding='utf-8', newline='\r\n') as f:
        f.write(cfg)


def free_port():
    s = socket.socket()
    s.bind(('127.0.0.1', 0))
    p = s.getsockname()[1]
    s.close()
    return p


def init_datadir(linux_dir, datadir, work):
    """Create the MariaDB system tables with the Linux build of the same version."""
    shutil.rmtree(datadir, ignore_errors=True)
    os.makedirs(work, exist_ok=True)
    sock = os.path.join(work, 'mysqld.sock')
    errlog = os.path.join(work, 'init.err')
    log('initialize MariaDB data directory (Linux build, same version)')
    subprocess.run([os.path.join(linux_dir, 'scripts/mariadb-install-db'), '--no-defaults',
                    f'--basedir={linux_dir}', f'--datadir={datadir}',
                    '--auth-root-authentication-method=normal', '--skip-test-db', *DB_INIT_OPTS],
                   check=True, stdout=subprocess.DEVNULL, cwd=linux_dir)
    port = free_port()
    srv = subprocess.Popen([os.path.join(linux_dir, 'bin/mariadbd'), '--no-defaults',
                            f'--basedir={linux_dir}', f'--datadir={datadir}', f'--socket={sock}',
                            f'--port={port}', '--bind-address=127.0.0.1', '--skip-name-resolve',
                            f'--pid-file={work}/mysqld.pid', f'--log-error={errlog}', *DB_INIT_OPTS])
    cli = os.path.join(linux_dir, 'bin/mariadb')
    try:
        for _ in range(60):
            if os.path.exists(sock):
                break
            time.sleep(0.5)
        else:
            raise SystemExit('mariadbd did not start:\n' + open(errlog).read())
        users = subprocess.run([cli, '--no-defaults', f'--socket={sock}', '-uroot', '-N', '-B', '-e',
                                "SELECT CONCAT(QUOTE(User),'@',QUOTE(Host)) FROM mysql.user"],
                               check=True, capture_output=True, text=True).stdout.split()
        pw = ROOT_PASSWORD.replace("'", "''")
        keep = {"'mariadb.sys'@'localhost'", "'root'@'localhost'"}
        sql = [f'DROP USER {u};' for u in users if u not in keep]
        sql += [f"ALTER USER 'root'@'localhost' IDENTIFIED VIA mysql_native_password USING PASSWORD('{pw}');"]
        for h in ('127.0.0.1', '::1'):
            sql += [f"CREATE USER 'root'@'{h}' IDENTIFIED BY '{pw}';",
                    f"GRANT ALL PRIVILEGES ON *.* TO 'root'@'{h}' WITH GRANT OPTION;"]
        sql += ['FLUSH PRIVILEGES;']
        subprocess.run([cli, '--no-defaults', f'--socket={sock}', '-uroot', '-e', '\n'.join(sql)], check=True)
        # verify TCP login exactly like PHP/phpMyAdmin will do it
        r = subprocess.run([cli, '--no-defaults', '-h127.0.0.1', f'-P{port}', '-uroot', f'-p{ROOT_PASSWORD}',
                            '-N', '-B', '-e', 'SELECT VERSION(), CURRENT_USER()'],
                           check=True, capture_output=True, text=True).stdout.strip()
        log(f'DB check over TCP: {r}')
        subprocess.run([os.path.join(linux_dir, 'bin/mariadb-admin'), '--no-defaults', '-h127.0.0.1',
                        f'-P{port}', '-uroot', f'-p{ROOT_PASSWORD}', 'shutdown'], check=True)
        srv.wait(60)
    finally:
        if srv.poll() is None:
            srv.terminate()
            srv.wait(30)
    for f in os.listdir(datadir):
        if f.endswith(('.pid', '.err')) or f in ('ib_buffer_pool', 'private_key.pem', 'public_key.pem'):
            os.remove(os.path.join(datadir, f))
    return r


def check_dependencies(out):
    """Every non-system DLL imported by any shipped PE file must be present next to it."""
    problems = []
    groups = {
        'apache2/bin': ['apache2/bin', 'apache2/modules'],
        'php': ['php', 'php/ext'],
        'mysql/bin': ['mysql/bin'],
    }
    for g, dirs in groups.items():
        present = {f.lower() for d in dirs for f in os.listdir(os.path.join(out, d))}
        # PHP module runs inside httpd: Apache's DLLs are available to it
        if g == 'php':
            present |= {f.lower() for f in os.listdir(os.path.join(out, 'apache2/bin'))}
        for d in dirs:
            for f in os.listdir(os.path.join(out, d)):
                if not f.lower().endswith(('.exe', '.dll', '.so')):
                    continue
                for imp in imports(os.path.join(out, d, f)):
                    base = imp[:-4] if imp.endswith('.dll') else imp
                    if imp in present or base in SYSTEM_DLLS or imp.startswith(('api-ms-', 'ext-ms-')):
                        continue
                    problems.append(f'{d}/{f} -> {imp}')
    if problems:
        raise SystemExit('Unresolved DLL imports:\n  ' + '\n  '.join(problems))
    log('DLL dependency check: OK (only Windows system DLLs are external)')


def check_vc_runtime(out, vc_ver):
    need = max(linker_version(os.path.join(r, f)) for r, _, fs in os.walk(out) for f in fs
               if f.lower().endswith(('.exe', '.dll', '.so'))
               and not f.lower().startswith(('vcruntime', 'msvcp', 'usbwebserver')))
    if vc_ver[:2] < need:
        raise SystemExit(f'VC runtime {vc_ver} older than newest linker {need}')
    log(f'VC runtime {vc_ver[0]}.{vc_ver[1]} >= newest linker {need[0]}.{need[1]}: OK')


def check_templates(out):
    php = shutil.which('php')
    if not php:
        log('php not found on build host, skipping template syntax checks')
        return
    r = subprocess.run([php, '-l', os.path.join(out, 'phpmyadmin/config.inc.php')], capture_output=True, text=True)
    if r.returncode:
        raise SystemExit(r.stdout + r.stderr)
    code = ("$a=parse_ini_file($argv[1],false,INI_SCANNER_RAW); if($a===false) exit(1); "
            "echo count($a);")
    r = subprocess.run([php, '-n', '-r', code, os.path.join(out, 'settings/php.ini')], capture_output=True, text=True)
    if r.returncode:
        raise SystemExit('settings/php.ini does not parse: ' + r.stdout + r.stderr)
    log(f'php.ini template parses ({r.stdout} keys), config.inc.php syntax OK')


# ------------------------------------------------------------------ main
def main():
    ap = argparse.ArgumentParser(description=__doc__.split('\n')[0])
    ap.add_argument('--usbw-zip', required=True, help='original "USBWebserver v8.6.zip"')
    ap.add_argument('--out', default=os.path.join(HERE, 'dist'))
    ap.add_argument('--cache', default=os.path.join(HERE, '.cache'))
    ap.add_argument('--name', default=None, help='output folder name')
    ap.add_argument('--no-zip', action='store_true')
    a = ap.parse_args()

    os.makedirs(a.cache, exist_ok=True)
    src = resolve_sources()
    for k, s in src.items():
        log(f'{k:14s} {s["version"]:10s} {s["name"]}')

    paths, digests = {}, {}
    for k, s in src.items():
        paths[k], digests[k] = download(s['url'], a.cache, s['name'], s['sha256'])

    name = a.name or f'USBWebserver-modern-php{src["php"]["version"]}-mariadb{src["mariadb"]["version"]}'
    out = os.path.join(a.out, name)
    shutil.rmtree(out, ignore_errors=True)
    os.makedirs(out)

    # original launcher, languages, start page, launcher settings
    usbw = unpack(a.usbw_zip, a.cache, 'usbw')
    for item in ('usbwebserver.exe', 'lang', 'root', 'settings/usbwebserver.ini'):
        s = os.path.join(usbw, item)
        (shutil.copytree if os.path.isdir(s) else copy)(s, os.path.join(out, item))

    vc_dir = os.path.join(a.cache, 'vcruntime')
    vc_ver = extract_vc_runtime(paths['vcredist'], vc_dir)

    log('assemble Apache')
    ap_src = unpack(paths['apache'], a.cache, 'apache')
    if os.path.isdir(os.path.join(ap_src, 'Apache24')):
        ap_src = os.path.join(ap_src, 'Apache24')
    modules = build_apache(ap_src, out, vc_dir)
    log('assemble PHP')
    php_src = unpack(paths['php'], a.cache, 'php')
    loadfiles = build_php(php_src, out, vc_dir)
    copy(paths['cacert'], os.path.join(out, 'php/cacert.pem'))
    log('assemble MariaDB')
    build_mariadb(unpack(paths['mariadb'], a.cache, 'mariadb'), out, vc_dir)
    log('assemble phpMyAdmin')
    build_pma(unpack(paths['pma'], a.cache, 'pma'), out)

    # settings templates (read by usbwebserver.exe at every start)
    httpd = open(os.path.join(HERE, 'templates/httpd.conf'), encoding='utf-8').read()
    httpd = httpd.replace('@@MODULES@@', modules).replace('@@LOADFILES@@', loadfiles)
    tpl = {'settings/httpd.conf': httpd,
           'settings/my.ini': open(os.path.join(HERE, 'templates/my.ini'), encoding='utf-8').read(),
           'settings/php.ini': php_ini_template(php_src)}
    for rel, text in tpl.items():
        with open(os.path.join(out, rel), 'w', encoding='utf-8', newline='\r\n') as f:
            f.write(text)
    # placeholders for generated files, temp dir
    for rel in ('apache2/conf/httpd.conf', 'mysql/my.ini', 'php/php.ini'):
        with open(os.path.join(out, rel), 'w', newline='\r\n') as f:
            f.write('# generated by usbwebserver.exe at start\n')
    os.makedirs(os.path.join(out, 'tmp'), exist_ok=True)
    open(os.path.join(out, 'tmp/.keep'), 'w').close()

    # start page: update the version list
    idx = os.path.join(out, 'root/index.php')
    t = open(idx, encoding='latin-1').read()
    t = re.sub(r'<li>Php [^<]*</li>', f'<li>PHP {src["php"]["version"]} x64</li>', t)
    t = re.sub(r'<li>Httpd [^<]*</li>', f'<li>Apache {src["apache"]["version"]} x64</li>', t)
    t = re.sub(r'<li>PhpMyAdmin [^<]*</li>', f'<li>phpMyAdmin {src["pma"]["version"]}</li>', t)
    t = re.sub(r'<li>MySQL [^<]*</li>', f'<li>MariaDB {src["mariadb"]["version"]} x64</li>', t)
    t = re.sub(r'<h1>PHP [\d.]+ info</h1>', '<h1>PHP <?php echo PHP_VERSION; ?> info</h1>', t)
    open(idx, 'w', encoding='latin-1', newline='').write(t)

    # MariaDB data directory
    linux = unpack(paths['mariadb_linux'], a.cache, 'mariadb_linux')
    dbcheck = init_datadir(linux, os.path.join(out, 'mysql/data'), os.path.join(a.cache, 'dbinit'))

    # checks
    check_dependencies(out)
    check_vc_runtime(out, vc_ver)
    check_templates(out)

    # build info
    info = [f'USBWebserver modern build - {time.strftime("%Y-%m-%d %H:%M")}', '',
            'Launcher: original usbwebserver.exe 8.6 (VB6, 32-bit), unchanged', '']
    for k, s in src.items():
        info.append(f'{k:14s} {s["version"]:10s} {s["name"]}\n{"":14s} sha256 {digests[k]}'
                    + ('' if s['sha256'] else '  (no published hash)'))
    info += ['', f'VC++ runtime (app-local): {".".join(map(str, vc_ver))}',
             f'PHP extensions: {", ".join(PHP_EXTENSIONS)}',
             f'DB check at build time: {dbcheck}', '',
             open(os.path.join(HERE, 'templates/README-package.txt'), encoding='utf-8').read()]
    with open(os.path.join(out, 'BUILD-INFO.txt'), 'w', encoding='utf-8', newline='\r\n') as f:
        f.write('\n'.join(info))

    size = sum(os.path.getsize(os.path.join(r, f)) for r, _, fs in os.walk(out) for f in fs)
    log(f'output {out}  ({size / 1e6:.1f} MB)')
    if not a.no_zip:
        z = out + '.zip'
        with zipfile.ZipFile(z, 'w', zipfile.ZIP_DEFLATED, compresslevel=9) as zf:
            for r, ds, fs in os.walk(out):
                ds.sort()
                # explicit directory entries, otherwise empty folders (apache2/logs,
                # phpmyadmin/tmp) are lost and Apache refuses to start
                zf.writestr(zipfile.ZipInfo(os.path.join(name, os.path.relpath(r, out), '').replace('/./', '/')), b'')
                for f in sorted(fs):
                    p = os.path.join(r, f)
                    zf.write(p, os.path.join(name, os.path.relpath(p, out)))
        log(f'zip {z}  ({os.path.getsize(z) / 1e6:.1f} MB)')


if __name__ == '__main__':
    main()
