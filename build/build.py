#!/usr/bin/env python3
"""Build a portable WAMP package from official x64 components.

The launcher is built with .NET SDK 10 unless a matching executable is supplied.
The package ships without launcher settings so they can be created on first start. On Windows the
MariaDB datadir is initialized natively; on Linux it is initialized with the
Linux binary of the exact same version. Python 3.12+, standard library only.
"""
import argparse
import hashlib
import json
import os
import re
import shutil
import socket
import struct
import subprocess
import sys
import tarfile
import tempfile
import time
import urllib.request
import zipfile

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from cab import extract_cab  # noqa: E402
from peimports import closure, imports  # noqa: E402
from launcher_version import assert_launcher_details, assert_launcher_version  # noqa: E402
from package_layout import (  # noqa: E402
    COMMIT_ID, COMPONENTS, DOCS, LANG, LOGS, MARIA_DATA, SETTINGS, TMP,
    changelog_errors, package_name, valid_version, validate_package_identity, validate_package_layout,
)

# ----------------------------------------------------------------- config
PHP_BRANCH = '8.4'
PHP_FOLDER = f'php-{PHP_BRANCH}'
MARIADB_BRANCH = '11.4'
APACHE_VS = 'VS18'
ROOT_PASSWORD = 'simplew'       # Published default for freshly initialized local development data
TIMEZONE = 'Europe/Prague'

# Extensions bundled for local PHP development.
PHP_EXTENSIONS = ['curl', 'gd', 'mbstring', 'exif', 'mysqli', 'openssl', 'pdo_mysql',
                  'pdo_pgsql', 'pdo_sqlite', 'pgsql', 'soap', 'sockets', 'sqlite3',
                  'tidy', 'fileinfo', 'zip', 'sodium']

# Modules bundled for local Apache hosting, including common .htaccess directives.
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
odbc32 imagehlp powrprof comctl32 winhttp wininet mpr dwmapi uxtheme
libapr-1 libaprutil-1 libhttpd'''.split())

# Branches without further releases: name and SHA-256 of the last archive.
OLD_PHP = {
    '5.6': ('php-5.6.40-Win32-VC11-x64.zip',
            'b312df0b16ec645adfd7ad39ce6f9dd294a4dfeb8130ee8041f8af0f89f62904'),
    '7.0': ('php-7.0.33-Win32-VC14-x64.zip',
            '8a22c93732b576507888e011b147df80beee7b7e24f527cb6e1282b5228350c2'),
    '7.1': ('php-7.1.33-Win32-VC14-x64.zip',
            '2f6b0c6b62de88cf5cc16e68ac6d5e3b73fc01bcb03b51fe8c8534965b8e808c'),
    '7.2': ('php-7.2.34-Win32-VC15-x64.zip',
            '3a3d026aacf8da57ff01ace2f78f8f57494744bfb669f8545cc8f9c4ff0450a5'),
    '7.3': ('php-7.3.33-Win32-VC15-x64.zip',
            'eabf265d817ea534eeeeb51995693a8fd215bc6cfc42d5fcd5e5cd56a1d5da53'),
    '7.4': ('php-7.4.33-Win32-vc15-x64.zip',
            'cdbb85b45f38f282f05764ca08648b5f92db99c75b2fb3848eb4a559f6553b48'),
    '8.0': ('php-8.0.30-Win32-vs16-x64.zip',
            '8697972b5f704885e3444422ede2b5c25d025f614ea96dc67de74dc582471562'),
    '8.1': ('php-8.1.34-Win32-vs16-x64.zip',
            '8e17e0804fe48d3a032c9bef16f0f922996e0b1b237061b7ce94485394db5d1b'),
}
OLD_PMA = ('4.9.11', 'd17c762d312b85ae3a8a2c452633372f686502c7c2682f9ef0e8a844fa0ff1b0')
# PHP 5 was built with Visual C++ 2012.
OLD_RUNTIME = ('msvcr110.dll', 'https://download.microsoft.com/download/1/6/B/16B06F60-3B20-4FF2-B699-5E9B7962F9AE/VSU_4/vcredist_x64.exe',
               '681be3e5ba9fd3da02c09d7e565adfa078640ed66a0d58583efad2c1e3cc4064')

UA = 'Mozilla/5.0 (SimpleWAMP build script)'
HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(HERE)
TEMPLATES = os.path.join(HERE, 'templates')
DEFAULT_EXE = os.path.join(REPO, 'launcher/App/bin/Release/net48/SimpleWAMP.exe')


def log(msg):
    print(f'[build] {msg}', flush=True)


# ----------------------------------------------------------- downloading
def fetch(url, binary=True):
    req = urllib.request.Request(url, headers={'User-Agent': UA, 'Referer': url.rsplit('/', 1)[0] + '/'})
    with urllib.request.urlopen(req, timeout=120) as r:
        data = r.read()
    return data if binary else data.decode('utf-8', 'replace')


def download(url, cache, name, sha256=None, *, refresh_mismatch=False):
    dest = os.path.join(cache, name)

    def mismatches(digest):
        return sha256 and digest.lower() != sha256.lower()

    digest = None
    if os.path.exists(dest):
        with open(dest, 'rb') as cached:
            digest = hashlib.file_digest(cached, 'sha256').hexdigest()
        if mismatches(digest):
            os.remove(dest)
            if not refresh_mismatch:
                raise SystemExit(f'SHA-256 mismatch for {name}: {digest} != {sha256}')
            log(f'refresh cached {name}: published SHA-256 has changed')
            digest = None
    if digest is None:
        log(f'download {url}')
        data = fetch(url)
        digest = hashlib.sha256(data).hexdigest()
        if mismatches(digest):
            raise SystemExit(f'SHA-256 mismatch for {name}: {digest} != {sha256}')
        with open(dest + '.part', 'wb') as f:
            f.write(data)
        os.replace(dest + '.part', dest)
    log(f'ok {name}  sha256={digest[:16]}…' + (' (verified)' if sha256 else ' (no published hash)'))
    return dest, digest


def php_source(branch):
    if branch in OLD_PHP:
        name, sha256 = OLD_PHP[branch]
        return dict(version=name.split('-')[1], name=name, sha256=sha256,
                    url='https://windows.php.net/downloads/releases/archives/' + name)
    rel = json.loads(fetch('https://windows.php.net/downloads/releases/releases.json', False))[branch]
    key = next(k for k in rel if k.startswith('ts-') and k.endswith('-x64'))
    z = rel[key]['zip']
    return dict(version=rel['version'], name=z['path'], sha256=z['sha256'],
                url='https://windows.php.net/downloads/releases/' + z['path'])


def pma_source(version, sha256=None):
    n = f'phpMyAdmin-{version}-all-languages.zip'
    base = f'https://files.phpmyadmin.net/phpMyAdmin/{version}/{n}'
    return dict(version=version, name=n, url=base, sha256=sha256 or fetch(base + '.sha256', False).split()[0])


def resolve_sources():
    src = {'php': php_source(PHP_BRANCH)}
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
    src['pma'] = pma_source(v)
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


def old_runtime(cache):
    """Return the path of the Visual C++ 2012 runtime needed by PHP 5."""
    dll, url, sha256 = OLD_RUNTIME
    target = os.path.join(cache, 'vcruntime-2012', dll)
    if not os.path.exists(target):
        with open(download(url, cache, 'vcredist-2012-x64.exe', sha256)[0], 'rb') as f:
            data = f.read()
        for m in re.finditer(b'MSCF\0\0\0\0', data):
            try:
                blobs = [b for b in extract_cab(data, m.start()).values() if b.startswith(b'MSCF')]
                inner = {k.lower(): v for b in blobs for k, v in extract_cab(b).items()}
            except Exception:
                continue
            found = [v for k, v in inner.items() if dll.partition('.')[0] in k]
            if found:
                os.makedirs(os.path.dirname(target), exist_ok=True)
                with open(target, 'wb') as f:
                    f.write(found[0])
                break
        else:
            raise SystemExit(f'{dll} not found in the Visual C++ 2012 package')
    return target


# ------------------------------------------------------------ components
def build_apache(src_dir, out, vc_dir):
    bindir = os.path.join(src_dir, 'bin')
    moddir = os.path.join(src_dir, 'modules')
    local, _, files = closure(['httpd.exe'] + [f'mod_{m}.so' for m in APACHE_MODULES], [bindir, moddir])
    for n in local:
        if os.path.dirname(files[n]) == moddir:
            continue  # modules are copied below
        copy(files[n], os.path.join(out, 'apache2/bin', n))
    for name in ('LICENSE.txt', 'NOTICE.txt'):
        copy(os.path.join(src_dir, name), os.path.join(out, 'apache2', name))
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
    return '\n'.join(lines)


def build_php(src_dir, out, vc_dir, cacert, folder=PHP_FOLDER, runtime=None):
    """Works for every offered branch; names of the module and extensions come from the archive."""
    names = {f.lower() for f in os.listdir(src_dir)}
    shipped = {f.lower() for f in os.listdir(os.path.join(src_dir, 'ext'))}
    module = next((n for n in sorted(names) if re.fullmatch(r'php\dapache2_4\.dll', n)), None)
    if not module or 'php.exe' not in names:
        raise SystemExit(f'PHP file missing in {src_dir}: php.exe or the Apache module')
    major = int(module[3])
    core = f'php{major}ts.dll'
    # gd was named gd2 before PHP 8, zip and sodium are not separate files in every old branch.
    wanted = PHP_EXTENSIONS + (['gd2'] if major < 8 else []) + (['mysql'] if major == 5 else [])
    extensions = [f'php_{e}.dll' for e in wanted if f'php_{e}.dll' in shipped]
    if folder == PHP_FOLDER and len(extensions) != len(PHP_EXTENSIONS):
        raise SystemExit(f'PHP file missing: {sorted(set(f"php_{e}.dll" for e in PHP_EXTENSIONS) - set(extensions))}')
    dst = os.path.join(out, folder)
    local, _, files = closure([module, 'php.exe'] + extensions, [src_dir, os.path.join(src_dir, 'ext')])
    libs = []
    for n in local:
        in_ext = os.path.dirname(files[n]).endswith(os.sep + 'ext')
        copy(files[n], os.path.join(dst, 'ext' if in_ext else '', n))
        if not in_ext and n not in ('php.exe', module, core):
            libs.append(n)
    first = []
    if major == 5:
        copy(runtime, os.path.join(dst, os.path.basename(runtime)))
        first = [os.path.basename(runtime)]
    else:
        for dll in VC_DLLS:
            copy(os.path.join(vc_dir, dll), os.path.join(dst, dll))
    for f in ('license.txt', 'php.ini-development', 'php.ini-production'):
        copy(os.path.join(src_dir, f), os.path.join(dst, f))
    copy(cacert, os.path.join(dst, 'cacert.pem'))
    # Library names differ between PHP branches, so they belong to the component. The folder name
    # does not: httpd.conf defines PHP_DIR, so the same files work from any folder.
    lines = ['# Included by app/settings/httpd.conf, which defines PHP_DIR as this folder.',
             '# This folder is not on the DLL search path of httpd: preload the libraries, dependencies first.',
             *(f'LoadFile "${{PHP_DIR}}/{n}"' for n in first + topo_order(set(libs), files)),
             f'LoadModule {"php" if major >= 8 else f"php{major}"}_module "${{PHP_DIR}}/{module}"', '']
    with open(os.path.join(dst, 'httpd-php.conf'), 'w', encoding='ascii', newline='\r\n') as f:
        f.write('\n'.join(lines))


def php_ini_template(src_dir):
    t = open(os.path.join(src_dir, 'php.ini-development'), encoding='utf-8').read()

    def setv(key, value):
        nonlocal t
        pat = re.compile(rf'^;?\s*{re.escape(key)}\s*=.*$', re.M)
        if pat.search(t):
            t = pat.sub(lambda _: f'{key} = {value}', t, count=1)
        else:
            t += f'\n{key} = {value}\n'

    def package_path(relative):
        return f'"{{path}}/{relative}"'

    setv('extension_dir', '"{php}/ext"')
    setv('memory_limit', '256M')
    setv('post_max_size', '64M')
    setv('upload_max_filesize', '64M')
    setv('date.timezone', TIMEZONE)
    setv('session.save_path', package_path(TMP))
    setv('upload_tmp_dir', package_path(TMP))
    setv('sys_temp_dir', package_path(TMP))
    setv('error_log', package_path(f'{LOGS}/php_error.log'))
    setv('mysqli.default_port', '{mysqlport}')
    setv('display_errors', '{phperrors}')
    setv('curl.cainfo', '"{cacert}"')
    setv('openssl.cafile', '"{cacert}"')
    # Removed or deprecated in PHP 8.5; both lines only repeat the default. One template serves every branch.
    for key in ('disable_classes', 'report_memleaks'):
        t = re.sub(rf'^(?={key}\s*=)', ';', t, flags=re.M)
    for e in PHP_EXTENSIONS:
        pat = re.compile(rf'^;extension={re.escape(e)}\s*$', re.M)
        if pat.search(t):
            t = pat.sub(f'extension={e}', t, count=1)
        else:
            t = re.sub(r'^(;extension=xsl\s*)$', rf'\1\nextension={e}', t, count=1, flags=re.M)
    header = ('; SimpleWAMP - PHP template.\n'
              '; Placeholders filled by SimpleWAMP.exe at every start: {path}, {mysqlport}\n'
              '; {php} = folder of the selected PHP, {cacert} = certificates for HTTPS\n'
              '; {phperrors} = "Show PHP errors" on the PHP versions page\n'
              f'; Edit THIS file ({SETTINGS}/php.ini). It serves every PHP version: extensions that\n'
              '; a version does not have are skipped, and its own php.ini is regenerated.\n\n')
    return header + t.replace('\r\n', '\n')


def build_mariadb(src_dir, out, vc_dir, native_init=False):
    bindir = os.path.join(src_dir, 'bin')
    tools = ['mariadbd.exe', 'mariadb-admin.exe', 'mariadb.exe', 'mariadb-dump.exe']
    if native_init:
        tools.append('mariadb-install-db.exe')
    local, _, files = closure(tools, [bindir])
    for n in local:
        if n in VC_DLLS:
            continue
        copy(files[n], os.path.join(out, 'mysql/bin', n))
    for dll in VC_DLLS:
        copy(os.path.join(vc_dir, dll), os.path.join(out, 'mysql/bin', dll))
    # phpMyAdmin 4.9 asks the server for messages in its own language and fails to log in without them.
    for d in ('english', 'czech', 'charsets'):
        shutil.copytree(os.path.join(src_dir, 'share', d), os.path.join(out, 'mysql/share', d))
    for f in ('COPYING', 'README.md', 'THIRDPARTY', 'CREDITS'):
        if os.path.exists(os.path.join(src_dir, f)):
            copy(os.path.join(src_dir, f), os.path.join(out, 'mysql', f))


def build_pma(src_dir, out, folder='phpmyadmin'):
    def ign(d, names):
        rel = os.path.relpath(d, src_dir)
        if rel == '.':
            return [n for n in names if n in ('doc', 'setup', 'examples', 'config.sample.inc.php')]
        if rel == 'locale':
            return [n for n in names if n not in PMA_LOCALES]
        if rel == 'themes':
            return [n for n in names if os.path.isdir(os.path.join(d, n)) and n not in PMA_THEMES]
        return []
    dst = os.path.join(out, folder)
    shutil.copytree(src_dir, dst, ignore=ign)
    with open(os.path.join(TEMPLATES, 'config.inc.php'), encoding='utf-8') as template:
        cfg = template.read()
    with open(os.path.join(dst, 'config.inc.php'), 'w', encoding='utf-8', newline='\r\n') as f:
        f.write(cfg)


def free_port():
    s = socket.socket()
    s.bind(('127.0.0.1', 0))
    p = s.getsockname()[1]
    s.close()
    return p


def pma_storage_sql(components):
    """The database phpMyAdmin uses for bookmarks, saved queries and other optional features."""
    with open(os.path.join(components, 'phpmyadmin/sql/create_tables.sql'), encoding='utf-8') as f:
        return f.read()


def init_datadir(linux_dir, components, datadir, work):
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
        # Runs before the accounts change: root has no password yet.
        subprocess.run([cli, '--no-defaults', f'--socket={sock}', '-uroot'], input=pma_storage_sql(components),
                       check=True, encoding='utf-8')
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


def harden_windows_root(bindir, port, storage_sql):
    """Diagnose the installer accounts, then enforce password-only loopback root."""
    tcp = ['--no-defaults', '--protocol=TCP', '--host=127.0.0.1', f'--port={port}',
           '--user=root', '--connect-timeout=5']
    password = '--password=' + ROOT_PASSWORD
    wrong = '--password=incorrect-ci-test-password'
    empty = '--skip-password'

    def run(tool, credential, stage, args, sql=None):
        try:
            return subprocess.run([os.path.join(bindir, tool + '.exe'), *tcp, credential, *args],
                                  input=sql, cwd=bindir, capture_output=True, encoding='utf-8', timeout=30)
        except subprocess.TimeoutExpired:
            raise SystemExit(f'MariaDB {stage} timed out') from None

    def query(sql, credential=password, stage='query'):
        return run('mariadb', credential, stage,
                   ['--default-character-set=utf8mb4', '--batch', '--raw', '--skip-column-names', '--binary-mode'],
                   sql + '\n')

    def require_success(result, stage):
        if result.returncode:
            # Some client errors contain the SQL or command line; log only the code and line.
            error = re.search(r'^ERROR \d+ \([A-Z0-9]+\)(?: at line \d+)?', result.stderr, re.M)
            detail = f', {error[0]}' if error else ''
            raise SystemExit(f'MariaDB {stage} failed (exit {result.returncode}{detail})')
        return result.stdout.strip()

    def probe(label, credential):
        result = query('SELECT CURRENT_USER();', credential, label)
        denied = result.returncode != 0 and bool(re.search(r'^ERROR 1045\b', result.stderr, re.M))
        status = (f'accepted as {result.stdout.strip()}' if result.returncode == 0 else
                  'access denied (1045)' if denied else f'failed (exit {result.returncode})')
        log(f'{label}: {status}')
        return denied

    log('diagnostic: MariaDB Windows installer accounts and TCP authentication (before hardening)')
    diagnostic = query("SELECT QUOTE(User),QUOTE(Host),plugin,(authentication_string<>'') FROM mysql.user;\n"
                       "SHOW DATABASES;\n"
                       "SELECT QUOTE(User),QUOTE(Host),JSON_EXTRACT(Priv,'$.auth_or[*].plugin') "
                       "FROM mysql.global_priv WHERE User='root';", stage='diagnostic inventory')
    log('diagnostic: user / host / plugin / has authentication string; databases; root alternate plugins')
    if diagnostic.returncode == 0:
        log(diagnostic.stdout.rstrip())
    probe('diagnostic: root without password', empty)
    probe('diagnostic: root with wrong password', wrong)
    require_success(diagnostic, 'diagnostic inventory')

    users = require_success(query("SELECT CONCAT(QUOTE(User),'@',QUOTE(Host)) FROM mysql.user "
                                  "WHERE NOT (User='PUBLIC' AND Host='' AND is_role='Y');"), 'account list')
    sql = [f'DROP USER {user};' for user in users.splitlines() if user != "'mariadb.sys'@'localhost'"]
    # Recreate even pre-existing loopback rows to remove alternative authentication plugins.
    pw = ROOT_PASSWORD.replace('\\', '\\\\').replace("'", "''")
    for host in ('localhost', '127.0.0.1', '::1'):
        root = f"'root'@'{host}'"
        sql += [f"CREATE USER {root} IDENTIFIED VIA mysql_native_password USING PASSWORD('{pw}');",
                f'GRANT ALL PRIVILEGES ON *.* TO {root} WITH GRANT OPTION;']
    # Upstream test bootstrap seeds PUBLIC and its grants; it is a role, not a login.
    sql += ["DELETE FROM mysql.db WHERE Host='' AND User='PUBLIC';",
            "DELETE FROM mysql.global_priv WHERE Host='' AND User='PUBLIC';",
            'DROP DATABASE IF EXISTS test;', 'FLUSH PRIVILEGES;']
    require_success(query('\n'.join(sql), stage='account hardening'), 'account hardening')

    require_success(query(storage_sql, stage='phpMyAdmin storage'), 'phpMyAdmin storage')
    check = require_success(query('SELECT VERSION(), CURRENT_USER();'), 'root TCP login')
    log(f'DB check over TCP: {check}')
    for label, credential in (('wrong password', wrong), ('empty password', empty)):
        if not probe(f'DB check over TCP: {label}', credential):
            raise SystemExit(f'MariaDB root TCP login with {label}: expected access denied')
    require_success(run('mariadb-admin', password, 'shutdown', ['shutdown']), 'shutdown')
    return check


def init_datadir_windows(components, datadir, cache):
    """Bootstrap and harden the staged Windows datadir without creating a service."""
    mysql = os.path.abspath(os.path.join(components, 'mysql'))
    bindir = os.path.join(mysql, 'bin')
    datadir = os.path.abspath(datadir)
    os.makedirs(os.path.dirname(datadir), exist_ok=True)
    installer = os.path.join(bindir, 'mariadb-install-db.exe')
    # The 11.4 installer looks for mysqld.exe next to itself. Do not ship the alias.
    alias = os.path.join(bindir, 'mysqld.exe')
    shutil.copyfile(os.path.join(bindir, 'mariadbd.exe'), alias)
    try:
        log('initialize MariaDB data directory (native Windows build)')
        with tempfile.TemporaryDirectory(prefix='dbinit-', dir=cache) as work:
            config = os.path.abspath(os.path.join(work, 'bootstrap.ini'))
            with open(config, 'w', encoding='ascii', newline='\r\n') as ini:
                ini.write('[mysqld]\nbind-address=127.0.0.1\nskip-name-resolve\n')
                ini.writelines(opt[2:] + '\n' for opt in DB_INIT_OPTS)
            try:
                result = subprocess.run([installer, f'--datadir={datadir}', f'--password={ROOT_PASSWORD}',
                                         '--port=3307', f'--config={config}', '--verbose-bootstrap'],
                                        cwd=bindir, timeout=180)
            except subprocess.TimeoutExpired:
                raise SystemExit('Windows MariaDB installer timed out') from None
            if result.returncode:
                raise SystemExit(f'Windows MariaDB installer failed (exit {result.returncode})')
            os.remove(os.path.join(datadir, 'my.ini'))  # The launcher uses its own portable config.

            port = free_port()
            pidfile = os.path.abspath(os.path.join(work, 'mariadbd.pid'))
            errlog = os.path.abspath(os.path.join(work, 'mariadbd.err'))
            srv = subprocess.Popen([os.path.join(bindir, 'mariadbd.exe'), '--no-defaults',
                                    f'--basedir={mysql}', f'--datadir={datadir}', f'--tmpdir={os.path.dirname(config)}',
                                    f'--port={port}', '--bind-address=127.0.0.1', '--skip-name-resolve',
                                    f'--pid-file={pidfile}', f'--log-error={errlog}', *DB_INIT_OPTS], cwd=bindir)
            try:
                # Wait for our own server, not just for someone to listen on the free port.
                for _ in range(120):
                    if srv.poll() is not None:
                        raise SystemExit(f'Windows MariaDB exited during bootstrap startup (exit {srv.returncode})')
                    if os.path.isfile(pidfile) and os.path.isfile(errlog):
                        with open(pidfile, encoding='ascii') as f, open(errlog, 'rb') as errors:
                            if f.read().strip() == str(srv.pid) and b'ready for connections' in errors.read():
                                break
                    time.sleep(0.25)
                else:
                    raise SystemExit('Windows MariaDB did not become ready during bootstrap')

                check = harden_windows_root(bindir, port, pma_storage_sql(components))
                if srv.wait(timeout=60) != 0:
                    raise SystemExit('Windows MariaDB bootstrap exited with an error after shutdown')
                with open(errlog, 'rb') as f:
                    if b'Shutdown complete' not in f.read():
                        raise SystemExit('Windows MariaDB bootstrap did not log a clean shutdown')
            except BaseException:
                # The startup/shutdown log does not contain SQL commands or credentials.
                if os.path.isfile(errlog):
                    with open(errlog, encoding='utf-8', errors='replace') as f:
                        log(f.read().rstrip())
                raise
            finally:
                # A failed bootstrap is never packaged. Reap only the process we started.
                if srv.poll() is None:
                    srv.kill()
                    srv.wait(timeout=30)

        for name in os.listdir(datadir):
            if name.endswith(('.pid', '.err')) or name in ('ib_buffer_pool', 'private_key.pem', 'public_key.pem'):
                os.remove(os.path.join(datadir, name))
    finally:
        os.remove(alias)
        os.remove(installer)
    return check


def check_dependencies(out, php=PHP_FOLDER):
    """Every non-system DLL imported by any shipped PE file must be present next to it."""
    problems = []
    groups = {
        'apache2/bin': ['apache2/bin', 'apache2/modules'],
        php: [php, f'{php}/ext'],
        'mysql/bin': ['mysql/bin'],
    }
    for g, dirs in groups.items():
        present = {f.lower() for d in dirs for f in os.listdir(os.path.join(out, d))}
        # PHP module runs inside httpd: Apache's DLLs are available to it
        if g == php:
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


def newest_linker(out):
    return max(linker_version(os.path.join(r, f)) for r, _, fs in os.walk(out) for f in fs
               if f.lower().endswith(('.exe', '.dll', '.so'))
               and not f.lower().startswith(('vcruntime', 'msvcp')))


def check_vc_runtime(out, vc_ver):
    need = newest_linker(out)
    if vc_ver[:2] < need:
        raise SystemExit(f'VC runtime {vc_ver} older than newest linker {need}')
    log(f'VC runtime {vc_ver[0]}.{vc_ver[1]} >= newest linker {need[0]}.{need[1]}: OK')


def check_templates(out, components):
    php = shutil.which('php')
    if not php:
        log('php not found on build host, skipping template syntax checks')
        return
    for path in (os.path.join(components, 'phpmyadmin/config.inc.php'), os.path.join(out, SETTINGS, 'phpmyadmin.php'),
                 os.path.join(out, 'root/index.php')):
        r = subprocess.run([php, '-l', path], capture_output=True, text=True)
        if r.returncode:
            raise SystemExit(r.stdout + r.stderr)
    code = ("$a=parse_ini_file($argv[1],false,INI_SCANNER_RAW); if($a===false) exit(1); "
            "echo count($a);")
    r = subprocess.run([php, '-n', '-r', code, os.path.join(out, SETTINGS, 'php.ini')], capture_output=True, text=True)
    if r.returncode:
        raise SystemExit(f'{SETTINGS}/php.ini does not parse: ' + r.stdout + r.stderr)
    log(f'php.ini template parses ({r.stdout} keys), phpMyAdmin settings and start page syntax OK')


# ------------------------------------------------------------------ main
def archive_package(out, name):
    archive = out + '.zip'
    with zipfile.ZipFile(archive, 'w', zipfile.ZIP_DEFLATED, compresslevel=9) as zf:
        for root, dirs, files in os.walk(out):
            dirs.sort()
            relative = os.path.relpath(root, out)
            prefix = name if relative == '.' else f'{name}/{relative.replace(os.sep, "/")}'
            # ZIP directory entries always use '/', including on a Windows build host.
            zf.writestr(zipfile.ZipInfo(prefix + '/'), b'')
            for filename in sorted(files):
                zf.write(os.path.join(root, filename), f'{prefix}/{filename}')
    return archive


def stage_launcher(exe, out):
    copy(exe, os.path.join(out, 'SimpleWAMP.exe'))
    shutil.copytree(os.path.join(REPO, 'launcher/lang'), os.path.join(out, LANG))
    copy(os.path.join(REPO, 'LICENSE'), os.path.join(out, 'LICENSE'))
    for filename in ('THIRD-PARTY.md', 'CHANGELOG.md'):
        copy(os.path.join(REPO, filename), os.path.join(out, DOCS, filename))
    for name in ('GUIDE.md', 'GUIDE.cs.md'):
        copy(os.path.join(REPO, 'docs', name), os.path.join(out, DOCS, name))
    with open(os.path.join(TEMPLATES, 'README-package.txt'), encoding='utf-8') as readme:
        with open(os.path.join(out, 'README.txt'), 'w', encoding='utf-8', newline='\r\n') as target:
            target.write(readme.read())
    root = os.path.join(out, 'root')
    os.makedirs(root)
    with open(os.path.join(TEMPLATES, 'root/index.php'), encoding='utf-8') as f:
        page = f.read()
    with open(os.path.join(REPO, 'assets/logo.svg'), encoding='utf-8') as f:
        page = page.replace('@@LOGO@@', f.read().strip())
    with open(os.path.join(root, 'index.php'), 'w', encoding='utf-8') as f:
        f.write(page)


def main():
    ap = argparse.ArgumentParser(description=__doc__.split('\n')[0], allow_abbrev=False)
    ap.add_argument('--launcher-exe', help='reuse a prebuilt net48 x64 SimpleWAMP.exe with matching version')
    ap.add_argument('--out', default=os.path.join(REPO, 'dist'))
    ap.add_argument('--cache', default=os.path.join(REPO, '.cache'))
    ap.add_argument('--name', default=os.environ.get('SIMPLEWAMP_PACKAGE_NAME'),
                    help='expected canonical folder name (overrides SIMPLEWAMP_PACKAGE_NAME)')
    ap.add_argument('--build-commit', help='seven lowercase hex characters (default: first seven characters of Git HEAD)')
    ap.add_argument('--no-zip', action='store_true')
    a = ap.parse_args()
    native_init = os.name == 'nt'
    if a.launcher_exe is not None and not os.path.isfile(a.launcher_exe):
        ap.error('Launcher executable is required at --launcher-exe')
    if a.name is not None and (a.name in ('', '.', '..') or any(c in a.name for c in '/\\:')):
        ap.error('--name must be a single folder name')
    with open(os.path.join(REPO, 'VERSION'), encoding='ascii') as f:
        version = f.read().strip()
    if not valid_version(version):
        ap.error('VERSION must be X.Y.Z or X.Y.Z-beta.N (components 0..65534; N 1..65534)')
    try:
        with open(os.path.join(REPO, 'CHANGELOG.md'), encoding='utf-8') as f:
            errors = changelog_errors(version, f.read())
    except (OSError, UnicodeError):
        ap.exit(2, 'build.py: error: cannot read CHANGELOG.md as UTF-8\n')
    if errors:
        ap.error('; '.join(errors))
    if a.build_commit is None:
        try:
            head = subprocess.check_output(['git', 'rev-parse', 'HEAD'], cwd=REPO, text=True, stderr=subprocess.DEVNULL).strip()
        except (OSError, subprocess.CalledProcessError):
            ap.error('--build-commit is required outside a Git checkout')
        a.build_commit = head[:7]
    if not re.fullmatch(COMMIT_ID, a.build_commit):
        ap.error('--build-commit must be seven lowercase hex characters')
    name = package_name(version)
    if a.name is not None and a.name != name:
        ap.error(f'--name must match {name}')

    if a.launcher_exe is None:
        try:
            subprocess.run(['dotnet', 'build', os.path.join(REPO, 'launcher/App/App.csproj'), '-c', 'Release'], check=True, cwd=REPO)
        except (OSError, subprocess.CalledProcessError) as exc:
            ap.error(f'launcher build failed: {exc}')
        a.launcher_exe = DEFAULT_EXE
    try:
        with open(a.launcher_exe, 'rb') as exe:
            binary = exe.read()
            assert_launcher_version(binary, version)
            assert_launcher_details(binary)
    except (OSError, ValueError, struct.error) as exc:
        ap.error(f'invalid launcher executable: {exc}')

    a.cache = os.path.abspath(a.cache)
    a.out = os.path.abspath(a.out)

    os.makedirs(a.cache, exist_ok=True)
    src = resolve_sources()
    if native_init:
        src.pop('mariadb_linux', None)
    for k, s in src.items():
        log(f'{k:14s} {s["version"]:10s} {s["name"]}')

    paths, digests = {}, {}
    for k, s in src.items():
        paths[k], digests[k] = download(s['url'], a.cache, s['name'], s['sha256'], refresh_mismatch=(k == 'cacert'))

    out = os.path.join(a.out, name)
    shutil.rmtree(out, ignore_errors=True)
    os.makedirs(out)

    components = os.path.join(out, COMPONENTS)
    stage_launcher(a.launcher_exe, out)

    def component(key):
        return unpack(paths[key], a.cache, f'{key}-{digests[key][:16]}')

    vc_dir = os.path.join(a.cache, 'vcruntime')
    vc_ver = extract_vc_runtime(paths['vcredist'], vc_dir)

    log('assemble Apache')
    ap_src = component('apache')
    if os.path.isdir(os.path.join(ap_src, 'Apache24')):
        ap_src = os.path.join(ap_src, 'Apache24')
    modules = build_apache(ap_src, components, vc_dir)
    log('assemble PHP')
    php_src = component('php')
    build_php(php_src, components, vc_dir, paths['cacert'])
    log('assemble MariaDB')
    build_mariadb(component('mariadb'), components, vc_dir, native_init)
    log('assemble phpMyAdmin')
    build_pma(component('pma'), components)

    # The launcher regenerates the runtime configs from these templates.
    httpd = open(os.path.join(TEMPLATES, 'httpd.conf'), encoding='utf-8').read()
    httpd = httpd.replace('@@MODULES@@', modules)
    my_ini = open(os.path.join(TEMPLATES, 'my.ini'), encoding='utf-8').read()
    for token, value in {'COMPONENTS': COMPONENTS, 'SETTINGS': SETTINGS, 'LOGS': LOGS,
                         'TMP': TMP, 'MARIA_DATA': MARIA_DATA}.items():
        httpd = httpd.replace(f'@@{token}@@', value)
        my_ini = my_ini.replace(f'@@{token}@@', value)
    with open(os.path.join(TEMPLATES, 'phpmyadmin.php'), encoding='utf-8') as f:
        pma_settings = f.read()
    tpl = {f'{SETTINGS}/phpmyadmin.php': pma_settings, f'{SETTINGS}/httpd.conf': httpd, f'{SETTINGS}/my.ini': my_ini,
           f'{SETTINGS}/php.ini': php_ini_template(php_src)}
    for rel, text in tpl.items():
        with open(os.path.join(out, rel), 'w', encoding='utf-8', newline='\r\n') as f:
            f.write(text)
    # placeholders for generated files, temp dir
    for rel in ('apache2/conf/httpd.conf', 'mysql/my.ini', f'{PHP_FOLDER}/php.ini'):
        with open(os.path.join(components, rel), 'w', newline='\r\n') as f:
            f.write('# generated by SimpleWAMP.exe at start\n')
    for rel in (TMP, LOGS):
        os.makedirs(os.path.join(out, rel), exist_ok=True)
    open(os.path.join(out, TMP, '.keep'), 'wb').close()
    copy(paths['cacert'], os.path.join(out, SETTINGS, 'cacert.pem'))
    datadir = os.path.join(out, MARIA_DATA)
    os.makedirs(os.path.dirname(datadir), exist_ok=True)

    if native_init:
        dbcheck = init_datadir_windows(components, datadir, a.cache)
    else:
        linux = component('mariadb_linux')
        dbcheck = init_datadir(linux, components, datadir, os.path.join(a.cache, 'dbinit'))

    # checks
    check_dependencies(components)
    check_vc_runtime(components, vc_ver)
    check_templates(out, components)

    # build info
    info = [f'Build commit: {a.build_commit}', f'Version: {version}', f'SimpleWAMP package - {time.strftime("%Y-%m-%d %H:%M")}', '',
            'Launcher: SimpleWAMP.exe (WinForms, .NET Framework 4.8, x64, GPL-3.0)', '']
    for k, s in src.items():
        info.append(f'{k:14s} {s["version"]:10s} {s["name"]}\n{"":14s} sha256 {digests[k]}'
                    + ('' if s['sha256'] else '  (no published hash)'))
    info += ['', f'VC++ runtime (app-local): {".".join(map(str, vc_ver))}',
             f'PHP extensions: {", ".join(PHP_EXTENSIONS)}',
             f'DB check at build time: {dbcheck}', '']
    with open(os.path.join(out, DOCS, 'BUILD-INFO.txt'),
              'w', encoding='utf-8', newline='\r\n') as f:
        f.write('\n'.join(info))
    validate_package_layout(out)
    validate_package_identity(out)
    log('Package layout and identity: OK')

    size = sum(os.path.getsize(os.path.join(r, f)) for r, _, fs in os.walk(out) for f in fs)
    log(f'output {out}  ({size / 1e6:.1f} MB)')
    if not a.no_zip:
        z = archive_package(out, name)
        validate_package_identity(out, z)
        log(f'zip {z}  ({os.path.getsize(z) / 1e6:.1f} MB)')


if __name__ == '__main__':
    main()
