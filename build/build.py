#!/usr/bin/env python3
"""Build a portable WAMP package from official x64 components.

Use --launcher new for SimpleWAMP (build it with dotnet first). Legacy mode
is the default for compatibility and requires --usbw-zip. On Windows the
MariaDB datadir is initialized natively; on Linux it is initialized with the
Linux binary of the exact same version. Python 3.12+, standard library only.
"""
import argparse
import hashlib
import html
import json
import os
import re
import secrets
import shutil
import socket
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

# ----------------------------------------------------------------- config
PHP_BRANCH = '8.4'
MARIADB_BRANCH = '11.4'
APACHE_VS = 'VS18'
ROOT_PASSWORD = 'simplew'       # Published default for freshly initialized local development data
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
REPO = os.path.dirname(HERE)
NEW_TEMPLATES = os.path.join(HERE, 'templates', 'new')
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
def build_apache(src_dir, out, vc_dir, new_launcher=False):
    bindir = os.path.join(src_dir, 'bin')
    moddir = os.path.join(src_dir, 'modules')
    local, _, files = closure(['httpd.exe'] + [f'mod_{m}.so' for m in APACHE_MODULES], [bindir, moddir])
    for n in local:
        if os.path.dirname(files[n]) == moddir:
            continue  # modules are copied below
        name = 'httpd_usbwv8.exe' if n == 'httpd.exe' and not new_launcher else n
        copy(files[n], os.path.join(out, 'apache2/bin', name))
    if new_launcher:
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


def php_ini_template(src_dir, new_launcher=False):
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
    project, launcher = ('SimpleWAMP', 'SimpleWAMP.exe') if new_launcher else ('USBWebserver (modern build)', 'usbwebserver.exe')
    header = (f'; {project} - PHP template.\n'
              f'; Placeholders filled by {launcher} at every start: {{path}}, {{mysqlport}}\n'
              '; Edit THIS file (settings/php.ini); php/php.ini is regenerated.\n\n')
    return header + t.replace('\r\n', '\n')


def build_mariadb(src_dir, out, vc_dir, new_launcher=False, native_init=False):
    bindir = os.path.join(src_dir, 'bin')
    tools = ['mariadbd.exe', 'mariadb-admin.exe', 'mariadb.exe', 'mariadb-dump.exe']
    if native_init:
        tools.append('mariadb-install-db.exe')
    local, _, files = closure(tools, [bindir])
    for n in local:
        if n in VC_DLLS:
            continue
        name = 'mysqld_usbwv8.exe' if n == 'mariadbd.exe' and not new_launcher else n
        copy(files[n], os.path.join(out, 'mysql/bin', name))
    for dll in VC_DLLS:
        copy(os.path.join(vc_dir, dll), os.path.join(out, 'mysql/bin', dll))
    for d in ('english', 'charsets'):
        shutil.copytree(os.path.join(src_dir, 'share', d), os.path.join(out, 'mysql/share', d))
    notices = ['COPYING', 'README.md']
    if new_launcher:
        notices += ['THIRDPARTY', 'CREDITS']
    for f in notices:
        if os.path.exists(os.path.join(src_dir, f)):
            copy(os.path.join(src_dir, f), os.path.join(out, 'mysql', f))


def build_pma(src_dir, out, new_launcher=False):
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
    with open(os.path.join(HERE, 'templates/config.inc.php'), encoding='utf-8') as template:
        cfg = template.read()
    cfg = cfg.replace('@@BLOWFISH@@', secrets.token_hex(16))  # 32 chars
    port_config = "// An empty port uses mysqli.default_port from php.ini.\n$cfg['Servers'][$i]['port'] = '';"
    if new_launcher:
        cfg = cfg.replace('USBWebserver (modern build)', 'SimpleWAMP')
        port_config += """
// Read the current port at request time: saving a DB port does not restart Apache.
$launcherIni = dirname(__DIR__) . '/settings/simplewamp.ini';
if (is_file($launcherIni)) {
    $settings = parse_ini_file($launcherIni, true, INI_SCANNER_RAW);
    $port = filter_var($settings['servers']['mariadb_port'] ?? null, FILTER_VALIDATE_INT,
        ['options' => ['min_range' => 1, 'max_range' => 65535]]);
    if ($port !== false) {
        $cfg['Servers'][$i]['port'] = (string) $port;
    }
}
""".rstrip()
    cfg = cfg.replace('// @@DBPORT@@', port_config)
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


def harden_windows_root(bindir, port):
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

    check = require_success(query('SELECT VERSION(), CURRENT_USER();'), 'root TCP login')
    log(f'DB check over TCP: {check}')
    for label, credential in (('wrong password', wrong), ('empty password', empty)):
        if not probe(f'DB check over TCP: {label}', credential):
            raise SystemExit(f'MariaDB root TCP login with {label}: expected access denied')
    require_success(run('mariadb-admin', password, 'shutdown', ['shutdown']), 'shutdown')
    return check


def init_datadir_windows(out, cache):
    """Bootstrap and harden the staged Windows datadir without creating a service."""
    mysql = os.path.abspath(os.path.join(out, 'mysql'))
    bindir = os.path.join(mysql, 'bin')
    datadir = os.path.join(mysql, 'data')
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

                check = harden_windows_root(bindir, port)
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
               and not f.lower().startswith(('vcruntime', 'msvcp', 'usbwebserver', 'simplewamp.exe')))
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


def stage_new_launcher(exe, out, sources):
    copy(exe, os.path.join(out, 'SimpleWAMP.exe'))
    copy(exe + '.config', os.path.join(out, 'SimpleWAMP.exe.config'))
    shutil.copytree(os.path.join(REPO, 'launcher/lang'), os.path.join(out, 'lang'))
    os.makedirs(os.path.join(out, 'settings'))
    for name in ('LICENSE', 'THIRD-PARTY.md'):
        copy(os.path.join(REPO, name), os.path.join(out, name))
    for name in ('GUIDE.md', 'GUIDE.cs.md'):
        copy(os.path.join(REPO, 'docs', name), os.path.join(out, name))
    root = os.path.join(out, 'root')
    os.makedirs(root)
    with open(os.path.join(NEW_TEMPLATES, 'root/index.php'), encoding='utf-8') as f:
        page = f.read()
    for key in ('apache', 'mariadb', 'pma'):
        page = page.replace(f'@@{key.upper()}@@', html.escape(sources[key]['version']))
    with open(os.path.join(root, 'index.php'), 'w', encoding='utf-8') as f:
        f.write(page)


def main():
    ap = argparse.ArgumentParser(description=__doc__.split('\n')[0])
    ap.add_argument('--launcher', choices=('legacy', 'new'), default='legacy')
    ap.add_argument('--usbw-zip', help='original "USBWebserver v8.6.zip" (legacy mode only)')
    ap.add_argument('--launcher-exe', default=DEFAULT_EXE, help='Release net48 x64 SimpleWAMP.exe (new mode)')
    ap.add_argument('--out', default=os.path.join(REPO, 'dist'))
    ap.add_argument('--cache', default=os.path.join(REPO, '.cache'))
    ap.add_argument('--name', default=None, help='output folder name')
    ap.add_argument('--no-zip', action='store_true')
    a = ap.parse_args()
    new_launcher = a.launcher == 'new'
    native_init = new_launcher and os.name == 'nt'
    if new_launcher:
        if a.usbw_zip:
            ap.error('--usbw-zip is only for the legacy launcher')
        if not (os.path.isfile(a.launcher_exe) and os.path.isfile(a.launcher_exe + '.config')):
            ap.error('Launcher executable and .config are required (run dotnet build -c Release)')
    elif not a.usbw_zip:
        ap.error('--usbw-zip is required for the legacy launcher')
    if a.name is not None and (a.name in ('', '.', '..') or any(c in a.name for c in '/\\:')):
        ap.error('--name must be a single folder name')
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

    project = 'SimpleWAMP' if new_launcher else 'USBWebserver-modern'
    launcher = 'SimpleWAMP.exe' if new_launcher else 'usbwebserver.exe'
    name = a.name or f'{project}-php{src["php"]["version"]}-mariadb{src["mariadb"]["version"]}'
    out = os.path.join(a.out, name)
    shutil.rmtree(out, ignore_errors=True)
    os.makedirs(out)

    if new_launcher:
        stage_new_launcher(a.launcher_exe, out, src)
    else:
        usbw = unpack(a.usbw_zip, a.cache, 'usbw')
        for item in ('usbwebserver.exe', 'lang', 'root', 'settings/usbwebserver.ini'):
            s = os.path.join(usbw, item)
            (shutil.copytree if os.path.isdir(s) else copy)(s, os.path.join(out, item))

    def component(key):
        extract_key = f'{key}-{digests[key][:16]}' if new_launcher else key
        return unpack(paths[key], a.cache, extract_key)

    vc_dir = os.path.join(a.cache, 'vcruntime')
    vc_ver = extract_vc_runtime(paths['vcredist'], vc_dir)

    log('assemble Apache')
    ap_src = component('apache')
    if os.path.isdir(os.path.join(ap_src, 'Apache24')):
        ap_src = os.path.join(ap_src, 'Apache24')
    modules = build_apache(ap_src, out, vc_dir, new_launcher)
    log('assemble PHP')
    php_src = component('php')
    loadfiles = build_php(php_src, out, vc_dir)
    copy(paths['cacert'], os.path.join(out, 'php/cacert.pem'))
    log('assemble MariaDB')
    build_mariadb(component('mariadb'), out, vc_dir, new_launcher, native_init)
    log('assemble phpMyAdmin')
    build_pma(component('pma'), out, new_launcher)

    # The launcher regenerates the runtime configs from these templates.
    httpd = open(os.path.join(HERE, 'templates/httpd.conf'), encoding='utf-8').read()
    httpd = httpd.replace('@@MODULES@@', modules).replace('@@LOADFILES@@', loadfiles)
    my_ini = open(os.path.join(HERE, 'templates/my.ini'), encoding='utf-8').read()
    if new_launcher:
        def brand(template):
            return (template.replace('USBWebserver (modern build)', 'SimpleWAMP')
                    .replace('usbwebserver.exe', launcher).replace('USBWebserver folder', 'SimpleWAMP folder')
                    .replace('settings/usbwebserver.ini', 'settings/simplewamp.ini'))
        httpd, my_ini = brand(httpd), brand(my_ini)
    tpl = {'settings/httpd.conf': httpd, 'settings/my.ini': my_ini,
           'settings/php.ini': php_ini_template(php_src, new_launcher)}
    for rel, text in tpl.items():
        with open(os.path.join(out, rel), 'w', encoding='utf-8', newline='\r\n') as f:
            f.write(text)
    # placeholders for generated files, temp dir
    for rel in ('apache2/conf/httpd.conf', 'mysql/my.ini', 'php/php.ini'):
        with open(os.path.join(out, rel), 'w', newline='\r\n') as f:
            f.write(f'# generated by {launcher} at start\n')
    os.makedirs(os.path.join(out, 'tmp'), exist_ok=True)
    open(os.path.join(out, 'tmp/.keep'), 'w').close()
    if new_launcher:
        os.makedirs(os.path.join(out, 'logs'), exist_ok=True)
    else:
        # Update the version list on the original launcher package start page only.
        idx = os.path.join(out, 'root/index.php')
        t = open(idx, encoding='latin-1').read()
        t = re.sub(r'<li>Php [^<]*</li>', f'<li>PHP {src["php"]["version"]} x64</li>', t)
        t = re.sub(r'<li>Httpd [^<]*</li>', f'<li>Apache {src["apache"]["version"]} x64</li>', t)
        t = re.sub(r'<li>PhpMyAdmin [^<]*</li>', f'<li>phpMyAdmin {src["pma"]["version"]}</li>', t)
        t = re.sub(r'<li>MySQL [^<]*</li>', f'<li>MariaDB {src["mariadb"]["version"]} x64</li>', t)
        t = re.sub(r'<h1>PHP [\d.]+ info</h1>', '<h1>PHP <?php echo PHP_VERSION; ?> info</h1>', t)
        open(idx, 'w', encoding='latin-1', newline='').write(t)

    if native_init:
        dbcheck = init_datadir_windows(out, a.cache)
    else:
        linux = component('mariadb_linux')
        dbcheck = init_datadir(linux, os.path.join(out, 'mysql/data'), os.path.join(a.cache, 'dbinit'))

    # checks
    check_dependencies(out)
    check_vc_runtime(out, vc_ver)
    check_templates(out)

    # build info
    label = ('SimpleWAMP package', 'SimpleWAMP.exe (WinForms, .NET Framework 4.8, x64, GPL-3.0)') if new_launcher else (
        'USBWebserver modern build', 'original usbwebserver.exe 8.6 (VB6, 32-bit), unchanged')
    info = [f'{label[0]} - {time.strftime("%Y-%m-%d %H:%M")}', '', f'Launcher: {label[1]}', '']
    for k, s in src.items():
        info.append(f'{k:14s} {s["version"]:10s} {s["name"]}\n{"":14s} sha256 {digests[k]}'
                    + ('' if s['sha256'] else '  (no published hash)'))
    info += ['', f'VC++ runtime (app-local): {".".join(map(str, vc_ver))}',
             f'PHP extensions: {", ".join(PHP_EXTENSIONS)}',
             f'DB check at build time: {dbcheck}', '',
             open(os.path.join(NEW_TEMPLATES if new_launcher else os.path.join(HERE, 'templates'),
                               'README-package.txt'), encoding='utf-8').read()]
    with open(os.path.join(out, 'BUILD-INFO.txt'), 'w', encoding='utf-8', newline='\r\n') as f:
        f.write('\n'.join(info))

    size = sum(os.path.getsize(os.path.join(r, f)) for r, _, fs in os.walk(out) for f in fs)
    log(f'output {out}  ({size / 1e6:.1f} MB)')
    if not a.no_zip:
        z = archive_package(out, name)
        log(f'zip {z}  ({os.path.getsize(z) / 1e6:.1f} MB)')


if __name__ == '__main__':
    main()
