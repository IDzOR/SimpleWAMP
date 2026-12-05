import contextlib
import hashlib
import io
from importlib import import_module
import os
import pathlib
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch
import warnings
import zipfile

ROOT = pathlib.Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'build'))
build = import_module('build')


class BuildModeTests(unittest.TestCase):
    def assert_rejected_before_upstream(self, exe, message, *args):
        stderr = io.StringIO()
        argv = ['build.py', '--launcher', 'new', '--launcher-exe', str(exe), *args]
        with patch.object(sys, 'argv', argv), contextlib.redirect_stderr(stderr), \
             patch.object(build, 'resolve_sources', side_effect=AssertionError('Contacted upstream')) as resolve:
            with self.assertRaises(SystemExit) as exit_info:
                build.main()
            resolve.assert_not_called()
        self.assertEqual(exit_info.exception.code, 2)
        self.assertIn(message, stderr.getvalue())

    def test_new_mode_checks_launcher_before_contacting_upstream(self):
        with tempfile.TemporaryDirectory(dir=ROOT / 'tests') as temp:
            exe = pathlib.Path(temp) / 'SimpleWAMP.exe'
            for has_exe in (False, True):
                with self.subTest(has_exe=has_exe):
                    if has_exe:
                        exe.touch()
                    self.assert_rejected_before_upstream(exe, 'Launcher executable and .config are required',
                                                         '--cache', temp)

    def test_package_name_must_be_one_portable_folder_name(self):
        with tempfile.TemporaryDirectory(dir=ROOT / 'tests') as temp:
            exe = pathlib.Path(temp) / 'SimpleWAMP.exe'
            exe.touch()
            exe.with_suffix('.exe.config').touch()
            for name in ('', '.', '..', 'two/folders', r'two\folders', 'two:folders'):
                with self.subTest(name=name):
                    self.assert_rejected_before_upstream(exe, '--name must be a single folder name',
                                                         '--cache', temp, '--name', name)

    def test_new_mode_does_not_accept_legacy_zip(self):
        p = subprocess.run([sys.executable, str(ROOT / 'build/build.py'), '--launcher', 'new',
                            '--usbw-zip', 'unused.zip'], capture_output=True, text=True, timeout=5)
        self.assertEqual(p.returncode, 2)
        self.assertIn('--usbw-zip is only for the legacy launcher', p.stderr)

    def test_archive_has_portable_names_and_explicit_empty_directories(self):
        with tempfile.TemporaryDirectory(dir=ROOT / 'tests') as temp:
            package = pathlib.Path(temp) / 'Package With Spaces'
            (package / 'apache2/logs').mkdir(parents=True)
            (package / 'php').mkdir()
            (package / 'php/php.ini').write_text('data', encoding='utf-8')
            archive = build.archive_package(str(package), package.name)
            with zipfile.ZipFile(archive) as z:
                self.assertEqual(set(z.namelist()), {'Package With Spaces/', 'Package With Spaces/apache2/',
                                 'Package With Spaces/apache2/logs/', 'Package With Spaces/php/',
                                 'Package With Spaces/php/php.ini'})


class OfflinePackageTests(unittest.TestCase):
    @staticmethod
    def fake_sources(cache):
        # A PE-shaped stub with no imports and linker version 0.0, enough for the real staging checks.
        pe = bytearray(320)
        pe[0x3c] = 0x40
        pe[0x58:0x5a] = b'\x0b\x01'
        packages = {
            'apache': {'bin/httpd.exe': pe, 'conf/mime.types': 'text/plain txt',
                       'LICENSE.txt': 'Apache license', 'NOTICE.txt': 'Apache notice',
                       **{f'modules/mod_{m}.so': pe for m in build.APACHE_MODULES}},
            'php': {'php.exe': pe, 'php8apache2_4.dll': pe, 'license.txt': 'PHP license',
                    'php.ini-development': ';error_log = error.log\n', 'php.ini-production': '; PHP\n',
                    **{f'ext/php_{e}.dll': pe for e in build.PHP_EXTENSIONS}},
            'mariadb': {**{f'bin/{tool}.exe': pe for tool in
                           ('mariadbd', 'mariadb-admin', 'mariadb', 'mariadb-dump', 'mariadb-install-db')},
                        'share/english/errmsg.sys': 'messages', 'share/charsets/Index.xml': '<charsets/>'},
            'mariadb_linux': {'scripts/mariadb-install-db': 'not executable'},
            'pma': {'index.php': '<?php echo "phpMyAdmin";'},
        }
        for key, files in packages.items():
            with zipfile.ZipFile(cache / f'{key}.zip', 'w') as archive:
                for name, data in files.items():
                    archive.writestr(f'{key}/{name}', data)
        (cache / 'cacert.pem').write_bytes(b'CA bundle fixture')
        (cache / 'vcredist.exe').write_bytes(pe)
        names = {**{key: f'{key}.zip' for key in packages}, 'cacert': 'cacert.pem', 'vcredist': 'vcredist.exe'}
        return {key: {'version': '1.2.3', 'name': name, 'url': 'https://unused.invalid/' + name,
                      'sha256': hashlib.sha256((cache / name).read_bytes()).hexdigest()}
                for key, name in names.items()}

    def test_new_package_layout_without_network(self):
        with tempfile.TemporaryDirectory(dir=ROOT / 'tests') as temp:
            temp = pathlib.Path(temp)
            cache = temp / '.cache'
            cache.mkdir()
            sources = self.fake_sources(cache)
            exe = temp / 'Launcher fixture.exe'
            exe.write_bytes(b'launcher fixture')
            exe.with_suffix('.exe.config').write_bytes(b'config fixture')
            argv = ['build.py', '--launcher', 'new', '--launcher-exe', str(exe),
                    '--cache', str(cache), '--out', str(temp), '--name', 'Offline package']

            def fake_vc_runtime(_installer, dest):
                pathlib.Path(dest).mkdir()
                for dll in build.VC_DLLS:
                    (pathlib.Path(dest) / dll).write_bytes((cache / 'vcredist.exe').read_bytes())
                return (14, 52, 0, 0)

            # Only upstream resolution, VC extraction and DB bootstrap are replaced;
            # downloading from cache, extraction, staging and ZIP creation are real.
            # Several pre-existing bare reads in the build script emit CPython ResourceWarnings.
            with warnings.catch_warnings(action='ignore', category=ResourceWarning), \
                 patch.object(sys, 'argv', argv), contextlib.redirect_stdout(io.StringIO()), \
                 patch.object(build, 'resolve_sources', return_value=sources), \
                 patch.object(build, 'fetch', side_effect=AssertionError('Network is forbidden')), \
                 patch.object(build, 'extract_vc_runtime', side_effect=fake_vc_runtime), \
                 patch.object(build, 'init_datadir', return_value='fixture DB') as init_linux, \
                 patch.object(build, 'init_datadir_windows', return_value='fixture DB') as init_windows:
                build.main()
            if os.name == 'nt':
                init_windows.assert_called_once()
                init_linux.assert_not_called()
            else:
                init_linux.assert_called_once()
                init_windows.assert_not_called()

            with zipfile.ZipFile(temp / 'Offline package.zip') as archive:
                files = {item.filename.removeprefix('Offline package/'): archive.read(item)
                         for item in archive.infolist() if not item.is_dir()}
                self.assertIn('Offline package/logs/', archive.namelist())
            for name in ('apache2/bin/httpd.exe', 'mysql/bin/mariadbd.exe', 'LICENSE', 'THIRD-PARTY.md',
                         'root/index.php', 'settings/httpd.conf', 'settings/my.ini', 'settings/php.ini'):
                self.assertIn(name, files)
            self.assertEqual({name for name in files if name.startswith('lang/')}, {'lang/cs.ini', 'lang/en.ini'})
            self.assertNotIn('settings/simplewamp.ini', files)
            self.assertEqual(files['SimpleWAMP.exe'], b'launcher fixture')
            self.assertEqual(files['SimpleWAMP.exe.config'], b'config fixture')
            self.assertIn('error_log = "{path}/apache2/logs/php_error.log"',
                          files['settings/php.ini'].decode('utf-8').splitlines())
            for name, data in files.items():
                with self.subTest(file=name):
                    basename = pathlib.PurePosixPath(name).name.lower()
                    self.assertFalse(basename.startswith('usbwebserver'))
                    self.assertFalse(basename.endswith('_usbwv8.exe'))
                    if name == 'THIRD-PARTY.md':
                        data = data.replace(b'Legacy packaging is a separate compatibility mode and uses the '
                                            b'original user-supplied USBWebserver distribution under its own terms.', b'')
                    self.assertNotRegex(data.lower(), rb'eltima|border-it')


if __name__ == '__main__':
    unittest.main()
