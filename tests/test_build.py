import contextlib
import hashlib
import io
import json
from importlib import import_module
import os
import pathlib
import re
import shutil
import struct
import subprocess
import sys
import tempfile
import textwrap
import unittest
from unittest.mock import patch
import warnings
import xml.etree.ElementTree as ET
import zipfile

ROOT = pathlib.Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'build'))
build = import_module('build')
DEFAULT_VERSION = (ROOT / 'VERSION').read_text(encoding='ascii').strip()


def template_paths_not_in_archives(package, archives):
    """Find explicit package paths that aren't supplied by a component ZIP."""
    upstream = {}
    for component, archive in archives.items():
        with zipfile.ZipFile(archive) as zipped:
            entries = (pathlib.PurePosixPath(name.partition('/')[2]) for name in zipped.namelist())
            upstream[component] = {str(part) for entry in entries for part in (entry, *entry.parents)}
    paths = set()
    for filename in ('php.ini', 'httpd.conf', 'my.ini'):
        template = (package / 'app/settings' / filename).read_text(encoding='utf-8')
        for line in template.splitlines():
            if line.lstrip().startswith(('#', ';')):
                continue
            paths.update(re.findall(r'"\{path\}/([^"\r\n]+)"', line))
            apache_relative = re.match(r'^\s*(?:LoadModule\s+\w+|TypesConfig)\s+((?:modules|conf)/\S+)$', line)
            if apache_relative:
                paths.add('components/apache2/' + apache_relative[1])
    extra = set()
    for path in paths:
        path = path.rstrip('/')
        scope, _, component_path = path.partition('/')
        component, _, relative = component_path.partition('/')
        if scope != 'components' or (relative or '.') not in upstream.get(component, ()):
            extra.add(path)
    return extra


class PackageLayoutTests(unittest.TestCase):
    def test_layout_cli_checks_extracted_launcher_version(self):
        import package_layout

        with tempfile.TemporaryDirectory() as work:
            (pathlib.Path(work) / 'SimpleWAMP.exe').write_bytes(b'extracted fixture')
            with patch.object(sys, 'argv', ['package_layout.py', work]), \
                 patch.object(package_layout, 'validate_package_layout'), \
                 patch.object(package_layout, 'validate_package_identity', return_value=('2.7.13', '012ab34')), \
                 patch.object(package_layout, 'assert_launcher_version', side_effect=ValueError('sentinel')) as check:
                with self.assertRaisesRegex(SystemExit, 'Invalid launcher version: sentinel'):
                    package_layout.main()
            check.assert_called_once_with(b'extracted fixture', '2.7.13')

    def test_version_only_name_and_zip_extension_are_required(self):
        from package_layout import validate_package_identity

        info = 'app/docs/BUILD-INFO.txt'
        metadata = 'Build commit: 012ab34\nVersion: 0.4.0\n'
        with tempfile.TemporaryDirectory() as work:
            folder = pathlib.Path(work) / 'SimpleWAMP-0.4.0'
            (folder / info).parent.mkdir(parents=True)
            (folder / info).write_text(metadata, encoding='ascii')
            archive = folder.parent / f'{folder.name}.zip'
            with zipfile.ZipFile(archive, 'w') as zipped:
                zipped.writestr(f'{folder.name}/{info}', metadata)
            self.assertEqual(validate_package_identity(folder, archive), ('0.4.0', '012ab34'))
            old = folder.rename(folder.with_name(folder.name + '-012ab34'))
            with self.assertRaisesRegex(SystemExit, 'package folder .* must be'):
                validate_package_identity(old)
            folder = old.rename(folder)
            impostor = archive.rename(archive.with_suffix('.tar'))
            with self.assertRaisesRegex(SystemExit, r'archive must end with \.zip'):
                validate_package_identity(folder, impostor)

    def test_zip_identity_requires_one_root_and_matching_metadata(self):
        from package_layout import validate_package_identity

        with tempfile.TemporaryDirectory() as work:
            folder = pathlib.Path(work) / 'SimpleWAMP-0.4.0'
            archive = folder.parent / (folder.name + '.zip')
            info = 'app/docs/BUILD-INFO.txt'
            (folder / info).parent.mkdir(parents=True)
            valid = 'Build commit: 012ab34\nVersion: 0.4.0\n'
            (folder / info).write_text(valid, encoding='utf-8')
            archive_info = f'{folder.name}/{info}'
            for entries, error in (
                ({archive_info: valid}, None),
                ({archive_info: valid, 'stray/': b''}, 'ZIP must contain only'),
                ({f'{folder.name}/README.txt': b''}, 'ZIP is missing'),
                ({archive_info: valid.replace('0.4.0', '0.4.1')}, 'metadata does not match'),
                ({archive_info: valid.replace('012ab34', '012ab35')}, 'metadata does not match'),
            ):
                with self.subTest(entries=entries):
                    with zipfile.ZipFile(archive, 'w') as zipped:
                        for entry, content in entries.items():
                            zipped.writestr(entry, content)
                    if error:
                        with self.assertRaisesRegex(SystemExit, error):
                            validate_package_identity(folder, archive)
                    else:
                        self.assertEqual(('0.4.0', '012ab34'), validate_package_identity(folder, archive))

    def test_package_identity_matches_archive_and_metadata(self):
        from package_layout import build_identity, identity_errors

        with self.assertRaisesRegex(ValueError, 'invalid commit'):
            build_identity(['Build commit: 012ab345', 'Version: 2.7.13'])

        commit_name = 'SimpleWAMP-2.7.13-012ab34'
        release_name = 'SimpleWAMP-2.7.13'
        lines = ['Build commit: 012ab34', 'Version: 2.7.13']
        self.assertFalse(identity_errors(release_name, release_name, lines))
        self.assertFalse(identity_errors(release_name, None, lines))
        for folder, stem, metadata in (
            (commit_name, release_name, lines),
            (commit_name, commit_name, lines),
            (release_name, commit_name, lines),
            ('SimpleWAMP-012ab34', 'SimpleWAMP-012ab34', lines),
            ('SimpleWAMP-2.7.13-012ab35', commit_name, lines),
            ('SimpleWAMP-2.7.14', 'SimpleWAMP-2.7.14', lines),
            (release_name, release_name, lines[:1]),
            (release_name, release_name, lines[::-1]),
            (release_name, release_name, ['Build commit: 012AB34', lines[1]]),
            (release_name, release_name, ['Build commit: 012ab3', lines[1]]),
            (release_name, release_name, [lines[0], 'Version: 2.7.13 ']),
            (release_name, release_name, [lines[0], 'Version: 2.7']),
            (release_name, release_name, [lines[0], 'Version: 02.7.13']),
            (release_name, release_name, [lines[0], 'Version: 2.65535.13']),
        ):
            with self.subTest(folder=folder, stem=stem, metadata=metadata):
                self.assertTrue(identity_errors(folder, stem, metadata))

    def test_exact_package_top_level_and_required_nested_entries(self):
        from package_layout import layout_errors

        expected = {
            'SimpleWAMP.exe', 'LICENSE', 'README.txt', 'root/', 'data/', 'components/', 'app/',
            'data/mysql/', 'data/mysql/mysql/', 'app/settings/', 'app/logs/', 'app/docs/', 'app/tmp/', 'app/tmp/.keep',
            'app/settings/httpd.conf', 'app/settings/my.ini', 'app/settings/php.ini', 'app/settings/phpmyadmin.php', 'app/settings/cacert.pem',
            'app/settings/lang/', 'app/settings/lang/cs.ini', 'app/settings/lang/en.ini',
            'app/docs/GUIDE.md', 'app/docs/GUIDE.cs.md', 'app/docs/THIRD-PARTY.md', 'app/docs/BUILD-INFO.txt', 'app/docs/CHANGELOG.md',
            'components/apache2/', 'components/php-8.4/', 'components/mysql/', 'components/phpmyadmin/',
        }
        self.assertFalse(layout_errors(expected))
        self.assertFalse(layout_errors(expected | {'app/logs/.keep'}))
        self.assertFalse(layout_errors(expected | {'root/project/', 'components/mysql/bin/', 'data/mysql/project/'}))
        for entry in expected:
            with self.subTest(missing=entry):
                self.assertTrue(layout_errors(expected - {entry}))
            with self.subTest(wrong_type=entry):
                wrong_type = entry.removesuffix('/') if entry.endswith('/') else entry + '/'
                self.assertTrue(layout_errors(expected - {entry} | {wrong_type}))
        for entry in (
            'extra.txt', 'SimpleWAMP.exe.config', 'php/', 'settings/', 'logs/', 'docs/',
            'components/extra/', 'components/lang/', 'components/tmp/', 'components/mysql/data/',
            'components/mysql/DATA', 'components/SimpleWAMP.exe.config', 'app/docs/NOTES.md',
            'app/logs/error.log', 'app/logs/access.log.1', 'app/logs/stale/', 'app/logs/.keep/',
            'app/tmp/sess_abc', 'app/tmp/phpmyadmin/', 'data/mysql/MySQL_Error.LOG',
            'data/mysql/host.pid', 'components/apache2/bin/HTTPD.PID', 'root/nested/custom.pid',
            'components/php/SimpleWAMP.exe.config', 'root/SIMPLEWAMP.EXE.CONFIG',
            'app/config/', 'app/data/', 'app/settings/simplewamp.ini', 'app/settings/phpmyadmin.secret', 'app/settings/lang/fr.ini', 'data/backup/',
        ):
            with self.subTest(extra=entry):
                self.assertTrue(layout_errors(expected | {entry}))


class BuildTests(unittest.TestCase):
    def test_prebuilt_launcher_is_version_checked_before_resolving_upstream(self):
        with tempfile.TemporaryDirectory() as work:
            exe = pathlib.Path(work) / 'prebuilt.exe'
            exe.write_bytes(b'prebuilt fixture')
            args = ['build.py', '--launcher-exe', str(exe), '--build-commit', '012ab34']
            with patch.object(sys, 'argv', args), contextlib.redirect_stderr(io.StringIO()), \
                 patch.object(build, 'assert_launcher_version', side_effect=ValueError('version sentinel')) as check, \
                 patch.object(build, 'resolve_sources', side_effect=AssertionError('unexpected upstream resolution')):
                with self.assertRaises(SystemExit) as result:
                    build.main()
                self.assertEqual(result.exception.code, 2)
            check.assert_called_once_with(b'prebuilt fixture', DEFAULT_VERSION)

    def test_php_component_carries_its_own_apache_libraries(self):
        # The library names must come from the PHP build (OpenSSL 3 in 8.5, OpenSSL 4 in 8.6), not from a template.
        with tempfile.TemporaryDirectory() as work:
            root = pathlib.Path(work)
            names = ['php.exe', 'php8apache2_4.dll', 'php8ts.dll', 'libssl-4-x64.dll', 'libcrypto-4-x64.dll',
                     'license.txt', 'php.ini-development', 'php.ini-production',
                     *(f'ext/php_{e}.dll' for e in build.PHP_EXTENSIONS)]
            for name in names:
                (root / 'src' / name).parent.mkdir(parents=True, exist_ok=True)
                (root / 'src' / name).touch()
            for name in (*build.VC_DLLS, 'cacert.pem'):
                (root / name).touch()
            links = {'php.exe': {'php8ts.dll'}, 'php_openssl.dll': {'libssl-4-x64.dll'}, 'libssl-4-x64.dll': {'libcrypto-4-x64.dll'}}
            files = {pathlib.Path(name).name: str(root / 'src' / name) for name in names}
            local = [n for n in files if n.endswith(('.dll', '.exe'))]
            with patch.object(build, 'closure', return_value=(local, set(), files)), \
                 patch.object(build, 'imports', side_effect=lambda p: links.get(pathlib.Path(p).name, set())):
                build.build_php(str(root / 'src'), str(root / 'out'), str(root), str(root / 'cacert.pem'))
            conf = (root / 'out/php-8.4/httpd-php.conf').read_text(encoding='ascii').splitlines()
            self.assertEqual([line for line in conf if not line.startswith('#')],
                             ['LoadFile "${PHP_DIR}/libcrypto-4-x64.dll"', 'LoadFile "${PHP_DIR}/libssl-4-x64.dll"',
                              'LoadModule php_module "${PHP_DIR}/php8apache2_4.dll"'])
            self.assertTrue((root / 'out/php-8.4/cacert.pem').is_file())

    def test_component_index_lists_every_tested_php_set(self):
        import build_components as bc
        packages = [dict(component=c, branch=b, version=v, revision=r)
                    for c, b, v, r in (('php', '7.1', '7.1.33', 1), ('php', '7.2', '7.2.34', 1), ('php', '8.6', '8.6.1', 2),
                                       ('apache', '2.4', '2.4.72', 1), ('phpmyadmin', '5.2', '5.2.3', 1), ('phpmyadmin', '4.9', '4.9.11', 1))]
        self.assertEqual(bc.tested_sets(packages), [{'php': '7.1.33-1', 'apache': '2.4.72-1', 'phpmyadmin': '4.9.11-1'},
                                                    {'php': '7.2.34-1', 'apache': '2.4.72-1', 'phpmyadmin': '5.2.3-1'},
                                                    {'php': '8.6.1-2', 'apache': '2.4.72-1', 'phpmyadmin': '5.2.3-1'}])
        self.assertTrue(bc.in_branch('8.4.29', '8.4'))
        self.assertFalse(bc.in_branch('8.40.1', '8.4'))

    def test_php_ini_template_drops_directives_removed_in_later_branches(self):
        with tempfile.TemporaryDirectory() as work:
            pathlib.Path(work, 'php.ini-development').write_text(
                '; disable_classes stays documented\ndisable_classes =\nreport_memleaks = On\n;extension=xsl\n', encoding='utf-8')
            template = build.php_ini_template(work)
        self.assertNotRegex(template, r'(?m)^(disable_classes|report_memleaks)')
        self.assertIn('\n;disable_classes =\n;report_memleaks = On\n', template)

    def test_default_db_password_is_documented_and_pma_asks_for_it(self):
        self.assertEqual('simplew', build.ROOT_PASSWORD)
        templates = ROOT / 'build/templates'
        self.assertIn('root / simplew', (templates / 'phpmyadmin.php').read_text(encoding='utf-8'))
        self.assertIn("['auth_type'] = 'cookie'", (templates / 'phpmyadmin.php').read_text(encoding='utf-8'))
        for name in ('GUIDE.md', 'GUIDE.cs.md'):
            self.assertIn('`simplew`', (ROOT / 'docs' / name).read_text(encoding='utf-8'))

    @unittest.skipUnless(shutil.which('php'), 'requires PHP CLI')
    def test_pma_picks_up_saved_db_port_without_restarting_php(self):
        with tempfile.TemporaryDirectory() as work:
            root = pathlib.Path(work)
            src = root / 'source'
            src.mkdir()
            out = root / 'Package with spaces'
            (out / 'app/settings').mkdir(parents=True)
            (out / 'components').mkdir()
            build.build_pma(src, out / 'components')
            shutil.copy(ROOT / 'build/templates/phpmyadmin.php', out / 'app/settings')
            ini = out / 'app/settings/simplewamp.ini'
            pma_config = out / 'components/phpmyadmin/config.inc.php'
            temp_dir = subprocess.check_output(
                ['php', '-r', 'require $argv[1]; echo $cfg["TempDir"];', str(pma_config)], text=True)
            self.assertEqual(out / 'app/tmp/phpmyadmin', pathlib.Path(temp_dir))
            secret = 'require $argv[1]; echo $cfg["blowfish_secret"];'
            self.assertEqual('', subprocess.check_output(['php', '-r', secret, str(pma_config)], text=True))
            (out / 'app/settings/phpmyadmin.secret').write_text('0123456789abcdef' * 2, encoding='ascii')
            self.assertEqual('0123456789abcdef' * 2,
                             subprocess.check_output(['php', '-r', secret, str(pma_config)], text=True))
            code = 'require $argv[1]; echo $cfg["Servers"][1]["port"];'
            for port in (None, '3307', '4321', '65536'):
                with self.subTest(port=port):
                    if port is not None:
                        ini.write_text(f'[servers]\nmariadb_port={port}\n', encoding='utf-8')
                    actual = subprocess.check_output(['php', '-r', code, str(pma_config)], text=True)
                    self.assertEqual(port if port not in (None, '65536') else '', actual)

    def assert_rejected_before_upstream(self, exe, message, *args):
        stderr = io.StringIO()
        argv = ['build.py', '--launcher-exe', str(exe), *args]
        with patch.object(sys, 'argv', argv), contextlib.redirect_stderr(stderr), \
             patch.object(build, 'resolve_sources', side_effect=AssertionError('Contacted upstream')) as resolve:
            with self.assertRaises(SystemExit) as exit_info:
                build.main()
            resolve.assert_not_called()
        self.assertEqual(exit_info.exception.code, 2)
        self.assertIn(message, stderr.getvalue())

    def test_checks_launcher_before_contacting_upstream(self):
        with tempfile.TemporaryDirectory(dir=ROOT / 'tests') as temp:
            exe = pathlib.Path(temp) / 'SimpleWAMP.exe'
            self.assert_rejected_before_upstream(exe, 'Launcher executable is required', '--cache', temp)

    def test_package_name_must_be_one_portable_folder_name(self):
        with tempfile.TemporaryDirectory(dir=ROOT / 'tests') as temp:
            exe = pathlib.Path(temp) / 'SimpleWAMP.exe'
            exe.touch()
            for name in ('', '.', '..', 'two/folders', r'two\folders', 'two:folders'):
                with self.subTest(name=name):
                    self.assert_rejected_before_upstream(exe, '--name must be a single folder name',
                                                         '--cache', temp, '--name', name)

    def test_rejects_malformed_build_commits_before_contacting_upstream(self):
        with tempfile.TemporaryDirectory() as temp:
            exe = pathlib.Path(temp) / 'SimpleWAMP.exe'
            exe.touch()
            for commit in ('ABCDEF1', '012ab3', '012ab345', '../x'):
                with self.subTest(commit=commit):
                    self.assert_rejected_before_upstream(exe, '--build-commit must be seven lowercase hex characters',
                                                         '--build-commit', commit)
            for flag in ('--release', '--r', '--releas', '--version', '--ver', '--build-c', '--n'):
                with self.subTest(flag=flag):
                    self.assert_rejected_before_upstream(exe, f'unrecognized arguments: {flag}', flag)
            self.assert_rejected_before_upstream(exe, f'--name must match SimpleWAMP-{DEFAULT_VERSION}',
                                                 '--build-commit', '012ab34', '--name', f'SimpleWAMP-{DEFAULT_VERSION}-012ab34')

    def test_version_and_changelog_are_consistent(self):
        from package_layout import changelog_errors, valid_version

        self.assertTrue(valid_version(DEFAULT_VERSION))
        contents = (ROOT / 'CHANGELOG.md').read_text(encoding='utf-8')
        self.assertEqual([], changelog_errors(DEFAULT_VERSION, contents))
        self.assertTrue(changelog_errors('9.9.9', contents), 'missing current version was accepted')
        valid = '## [Unreleased]\n\n## [2.10.0] - 2026-12-14\n\n### Added\n\n- A feature.\n## [2.9.0]\n'
        self.assertEqual([], changelog_errors('2.10.0', valid))
        for malformed, error in (
            ('## [2.9.0]\n- Prior\n## [2.10.0]\n- Feature', 'strictly descending'),
            ('## [2.10.0]\n- Feature\n## [2.10.0]', 'strictly descending'),
            ('## [2.10.0]\n- Feature\n## [02.1.0]', 'invalid release version'),
            ('## [2.11.0] - 2026-12-15\n- Future\n## [2.10.0]\n- Feature', 'newest'),
            ('## [2.10.0]\n### Added\n\n## [2.9.0]\n- Prior', 'non-empty body'),
            ('```markdown\n## [2.10.0]\n- Fenced example\n```\n## [2.9.0]\n- Prior', 'newest'),
            ('## [2.10.0] - someday\n- Feature', 'invalid release heading'),
        ):
            with self.subTest(malformed=malformed):
                self.assertIn(error, ' '.join(changelog_errors('2.10.0', malformed)))
        for malformed in ('0.4', '01.4.0', '1.2.65535', '1.2.3-beta'):
            self.assertFalse(valid_version(malformed))

    def test_milestone_version_grammar_and_package_identity(self):
        from package_layout import valid_version, identity_errors

        for version in ('0.0.0', '65534.65534.65534', '0.6.0-beta.1', '0.10.0-beta.12', '65534.65534.65534-beta.65534'):
            with self.subTest(valid=version):
                self.assertTrue(valid_version(version))
                name = f'SimpleWAMP-{version}'
                self.assertEqual([], identity_errors(name, name, ['Build commit: 012ab34', f'Version: {version}']))
        for version in ('0.6.0-beta.0', '0.6.0-beta.01', '0.6.0-beta.65535', '0.6.65535-beta.1', '00.6.0-beta.1',
                        '0.6.0-rc.1', '0.6.0-BETA.1', '0.6.0-beta', '0.6.0-beta.1+sha', '0.6.0-beta.1\n', '0.6.0-beta.١'):
            with self.subTest(invalid=version):
                self.assertFalse(valid_version(version))

    def test_beta_changelog_uses_the_future_final_release_heading(self):
        from package_layout import changelog_errors

        final = '## [0.6.0]\n\n- A planned public feature.\n## [0.5.1]\n- First public release.\n'
        self.assertEqual([], changelog_errors('0.6.0-beta.1', final))
        self.assertEqual([], changelog_errors('0.6.0', final))
        for version in ('0.6.0-beta.1', '0.6.0'):
            with self.subTest(version=version):
                self.assertIn('newest release must be ## [0.6.0]', ' '.join(changelog_errors(version, final.split('## [0.5.1]')[1])))
                self.assertIn('invalid release version', ' '.join(changelog_errors(version, final.replace('[0.6.0]', '[0.6.0-beta.1]'))))
                self.assertIn('non-empty body', ' '.join(changelog_errors(version, final.replace('- A planned public feature.', ''))))

    def test_build_rejects_missing_or_invalid_changelog_before_contacting_upstream(self):
        with tempfile.TemporaryDirectory() as work:
            folder = pathlib.Path(work)
            (folder / 'VERSION').write_text('0.5.0\n', encoding='ascii')
            changelog = folder / 'CHANGELOG.md'
            exe = folder / 'SimpleWAMP.exe'
            exe.touch()
            with patch.object(build, 'REPO', work):
                stderr = io.StringIO()
                with patch.object(sys, 'argv', ['build.py', '--launcher-exe', str(exe), '--build-commit', '012ab34']), \
                     contextlib.redirect_stderr(stderr), self.assertRaises(SystemExit) as missing:
                    build.main()
                self.assertEqual(missing.exception.code, 2)
                self.assertEqual(len(stderr.getvalue().splitlines()), 1)
                self.assertIn('CHANGELOG.md', stderr.getvalue())
                changelog.write_text('## [0.5.0]\n\n### Added\n', encoding='utf-8')
                self.assert_rejected_before_upstream(exe, 'non-empty body', '--build-commit', '012ab34')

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


class DownloadTests(unittest.TestCase):
    def test_stale_ca_is_fetched_and_verified_once(self):
        expected = b'fresh root CA fixture'
        digest = hashlib.sha256(expected).hexdigest()
        with tempfile.TemporaryDirectory() as cache:
            ca = pathlib.Path(cache) / 'cacert.pem'
            ca.write_bytes(b'old root CA')
            with patch.object(build, 'fetch', return_value=expected) as fetch:
                path, sha = build.download('https://unused.invalid/cacert.pem', cache, ca.name, digest,
                                           refresh_mismatch=True)
                self.assertEqual((path, sha), (str(ca), digest))
                self.assertEqual(ca.read_bytes(), expected)
                fetch.assert_called_once()
                build.download('https://unused.invalid/cacert.pem', cache, ca.name, digest, refresh_mismatch=True)
                fetch.assert_called_once()

    def test_mismatch_in_cached_non_ca_component_stops_without_refetching(self):
        digest = hashlib.sha256(b'expected').hexdigest()
        with tempfile.TemporaryDirectory() as cache, patch.object(build, 'fetch', return_value=b'expected') as fetch:
            archive = pathlib.Path(cache) / 'php.zip'
            archive.write_bytes(b'wrong cached contents')
            with self.assertRaisesRegex(SystemExit, 'SHA-256 mismatch for php\\.zip'):
                build.download('https://unused.invalid/php.zip', cache, archive.name, digest)
            fetch.assert_not_called()

    def test_mismatch_on_fresh_download_is_not_accepted(self):
        digest = hashlib.sha256(b'expected').hexdigest()
        with tempfile.TemporaryDirectory() as cache, patch.object(build, 'fetch', return_value=b'unexpected') as fetch:
            with self.assertRaisesRegex(SystemExit, 'SHA-256 mismatch'):
                build.download('https://unused.invalid/cacert.pem', cache, 'cacert.pem', digest, refresh_mismatch=True)
            self.assertFalse((pathlib.Path(cache) / 'cacert.pem').exists())
            fetch.assert_called_once()


def workflow_step_source(workflow, name):
    match = re.search(r'^      - name: ' + re.escape(name)
                      + r'\n((?:^ {8}[^\n]*\n)+)', workflow, re.M)
    if not match:
        raise AssertionError(f'Workflow step not found: {name}')
    return match[1]


def workflow_step_command(workflow, name):
    return textwrap.dedent(workflow_step_source(workflow, name).split('        run: |\n', 1)[1])


RELEASE_BUILD_INFO = ('Build commit: 012ab34\r\nVersion: 2.3.0\r\n\r\n'
                      'php            8.9.17     php-windows.zip\r\n'
                      'mariadb        11.8.15    mariadb-windows.zip\r\n'
                      'apache         2.4.99     httpd-windows.zip\r\n'
                      'pma            5.2.12     phpMyAdmin.zip\r\n'
                      'cacert         curl.se    cacert.pem\r\n'
                      'vcredist       latest     vc_redist.x64.exe\r\n'
                      'VC++ runtime (app-local): 14.55.1.0\r\n')
RELEASE_COMPONENT_TABLE = ('### Included components\n\n'
                           '| Component | Version |\n'
                           '|---|---|\n'
                           '| Apache HTTP Server | 2.4.99 |\n'
                           '| PHP | 8.9.17 |\n'
                           '| MariaDB | 11.8.15 |\n'
                           '| phpMyAdmin | 5.2.12 |\n')


def write_release_fixture(archive, build_info):
    with zipfile.ZipFile(archive, 'w') as package:
        if build_info is not None:
            package.writestr(f'{archive.stem}/app/docs/BUILD-INFO.txt', build_info)


class ReleaseNotesTests(unittest.TestCase):
    CHANGELOG = ('# Changelog\n\n## [Unreleased]\n- Future\n\n'
                 '## [2.4.0]\n\nFirst\n\n'
                 '## [2.3.0] - 2026-03-20\n\n### Fixed\n\n- Middle\n\n'
                 '## Other changes\n- Not for a release\n\n'
                 '## [2.2.0]\n\nLast\n\n')

    def test_extracts_the_requested_section_without_its_heading_or_neighbors(self):
        from release_notes import extract_release_notes

        for version, expected in (('2.4.0', 'First'), ('2.3.0', '### Fixed\n\n- Middle'), ('2.2.0', 'Last')):
            with self.subTest(version=version):
                self.assertEqual(extract_release_notes(version, self.CHANGELOG), expected)

    def test_markdown_comments_and_fenced_headings_do_not_end_a_section(self):
        from release_notes import extract_release_notes

        body = 'Example <!-- inline comment --> with a fenced heading:\n\n```markdown\n## [2.0.0]\n```'
        contents = (f'## [2.4.0]\n\n{body}\n\n<!--\n## [2.3.0]\n-->\n'
                    '## [2.2.0]\n- Older\n')
        self.assertEqual(extract_release_notes('2.4.0', contents), body + '\n\n<!--\n## [2.3.0]\n-->')
        with self.assertRaisesRegex(ValueError, 'missing'):
            extract_release_notes('2.3.0', contents)

    def test_cli_rejects_missing_empty_and_beta_with_one_line_error(self):
        with tempfile.TemporaryDirectory() as work:
            changelog = pathlib.Path(work) / 'changelog.md'
            out = pathlib.Path(work) / 'notes.md'
            changelog.write_text(self.CHANGELOG + '## [2.1.0]\n\n### Added\n<!-- no notes -->\n', encoding='utf-8')
            for version, error in (('2.0.0', 'missing'), ('2.1.0', 'non-empty body'), ('2.3.0-beta.1', 'final version')):
                with self.subTest(version=version):
                    result = subprocess.run([sys.executable, str(ROOT / 'build/release_notes.py'),
                                             '--version', version, '--changelog', str(changelog), '--out', str(out)],
                                            capture_output=True, text=True, timeout=30)
                    self.assertNotEqual(result.returncode, 0)
                    self.assertEqual(result.stdout, '')
                    self.assertEqual(len(result.stderr.splitlines()), 1, result.stderr)
                    self.assertIn(error, result.stderr)
                    self.assertFalse(out.exists())

    def test_cli_renders_exact_component_table_only_when_given_the_package(self):
        with tempfile.TemporaryDirectory() as work:
            folder = pathlib.Path(work)
            archive = folder / 'SimpleWAMP-2.3.0.zip'
            write_release_fixture(archive, RELEASE_BUILD_INFO)
            changelog, out = folder / 'changelog.md', folder / 'notes.md'
            changelog.write_text(self.CHANGELOG, encoding='utf-8')
            command = [sys.executable, str(ROOT / 'build/release_notes.py'), '--version', '2.3.0',
                       '--changelog', str(changelog), '--out', str(out)]
            original = b'### Fixed\n\n- Middle\n'
            for args, expected in (([], original),
                                   (['--package-zip', str(archive)], original + b'\n' + RELEASE_COMPONENT_TABLE.encode())):
                with self.subTest(args=args):
                    result = subprocess.run(command + args, capture_output=True, text=True, timeout=30)
                    self.assertEqual(result.returncode, 0, result.stderr)
                    self.assertEqual(out.read_bytes(), expected)

    def test_cli_rejects_missing_component_metadata_with_one_line_error(self):
        with tempfile.TemporaryDirectory() as work:
            folder = pathlib.Path(work)
            archive = folder / 'SimpleWAMP-2.3.0.zip'
            changelog, out = folder / 'changelog.md', folder / 'notes.md'
            changelog.write_text(self.CHANGELOG, encoding='utf-8')
            command = [sys.executable, str(ROOT / 'build/release_notes.py'), '--version', '2.3.0',
                       '--changelog', str(changelog), '--out', str(out), '--package-zip', str(archive)]
            for contents, error in ((None, 'BUILD-INFO.txt'),
                                    (RELEASE_BUILD_INFO.replace('pma            5.2.12     phpMyAdmin.zip\r\n', ''), 'phpMyAdmin'),
                                    (RELEASE_BUILD_INFO.replace('8.9.17', '      '), 'PHP'),
                                    (RELEASE_BUILD_INFO + 'apache         2.4.98     duplicate.zip\r\n', 'Apache HTTP Server')):
                with self.subTest(error=error):
                    write_release_fixture(archive, contents)
                    result = subprocess.run(command, capture_output=True, text=True, timeout=30)
                    self.assertNotEqual(result.returncode, 0)
                    self.assertEqual(result.stdout, '')
                    self.assertEqual(len(result.stderr.splitlines()), 1, result.stderr)
                    self.assertIn(error, result.stderr)
                    self.assertFalse(out.exists())


class ReleaseWorkflowTests(unittest.TestCase):
    def test_release_checksum_is_ascii_with_one_lf(self):
        pwsh = shutil.which('pwsh')
        if pwsh is None:
            self.skipTest('pwsh not available')
        source = (ROOT / '.github/workflows/release.yml').read_text(encoding='ascii')
        command = "$ErrorActionPreference = 'Stop'\n" + workflow_step_command(source, 'Write ZIP checksum')
        with tempfile.TemporaryDirectory() as work:
            folder = pathlib.Path(work)
            dist = folder / 'dist'
            dist.mkdir()
            payload = b'checksum fixture'
            name = 'SimpleWAMP-1.2.3.zip'
            checksum = name + '.sha256'
            output = folder / 'output'
            (dist / name).write_bytes(payload)
            subprocess.run([pwsh, '-NoProfile', '-NonInteractive', '-Command', command], cwd=work,
                           capture_output=True, text=True, timeout=30, check=True,
                           env={**os.environ, 'ZIP_NAME': name, 'CHECKSUM_NAME': checksum, 'GITHUB_OUTPUT': str(output)})
            digest = hashlib.sha256(payload).hexdigest()
            self.assertEqual((dist / checksum).read_bytes(), f'{digest}  {name}\n'.encode('ascii'))
            self.assertEqual(output.read_text(encoding='ascii').splitlines(), [f'hash={digest}'])

    def test_release_and_windows_workflow_wiring(self):
        def source(relative):
            return (ROOT / '.github' / relative).read_text(encoding='ascii')

        release = source('workflows/release.yml')
        windows = source('workflows/windows.yml')
        action = source('actions/windows-package/action.yml')
        events = release.split('\non:\n', 1)[1].split('\n\n', 1)[0]
        self.assertEqual(events.splitlines(), ['  push:', "    tags: ['v[0-9]+.[0-9]+.[0-9]+']", '  workflow_dispatch:'])
        draft = re.search(r'^  draft-release:\n((?:^ {4}[^\n]*\n)+)', release, re.M)
        assert draft is not None, 'Missing draft-release job'
        self.assertRegex(draft[1], r"(?m)^    if: github\.event_name == 'push' && github\.ref_type == 'tag'$")
        self.assertRegex(draft[1], r'(?m)^    permissions:\n      contents: write$')
        self.assertIn('      - uses: actions/checkout@v4\n        with:\n          persist-credentials: false\n', draft[1])
        self.assertIn('          VERSION: ${{ needs.package.outputs.version }}\n', draft[1])
        self.assertIn('          ZIP_NAME: ${{ needs.package.outputs.zip }}\n', draft[1])
        upload = workflow_step_source(release, 'Upload validated release assets')
        self.assertIn('            dist/${{ steps.identity.outputs.zip }}\n', upload)
        artifact = re.search(r'(?m)^          name: (\S+)$', upload)
        assert artifact is not None, 'Release asset upload must name the artifact'
        self.assertIn(f'      - uses: actions/download-artifact@v4\n        with:\n          name: {artifact[1]}\n', draft[1])
        for workflow, expected in ((release, ['read', 'write']), (windows, ['read'])):
            self.assertRegex(workflow, r'(?m)^permissions:\n  contents: read$')
            self.assertEqual(re.findall(r"(?m)^ +contents: *['\"]?(\w+)", workflow), expected)
            self.assertNotRegex(workflow, r'(?m)^ +permissions: *write-all\b')
        create = workflow_step_command(draft[1], 'Create draft pre-release').split('gh release create ', 1)[1]
        for flag in ('--verify-tag', '--draft', '--prerelease'):
            self.assertIn(flag, create.split())
        identity_name = 'Validate release tag and choose asset names'
        self.assertLess(release.index(f'- name: {identity_name}'), release.index('- name: Build release package'))
        identity = workflow_step_command(release, identity_name)
        self.assertIn("if ($env:GITHUB_EVENT_NAME -ceq 'push') { $identityArgs.Tag = $env:GITHUB_REF_NAME }", identity)
        self.assertIn('Get-ReleasePackageFiles @identityArgs', identity)
        release_build = workflow_step_source(release, 'Build release package')
        dev_build = workflow_step_source(windows, 'Build launcher and package')
        for step in (release_build, dev_build):
            self.assertRegex(step, r'(?m)^        uses: \./\.github/actions/windows-package$')
        self.assertEqual(release_build, dev_build)
        self.assertNotRegex(action, r'(?m)^inputs:')
        self.assertIn('name: ${{ steps.package.outputs.name }}-Windows', windows)
        self.assertIn('dist/${{ steps.package.outputs.name }}.zip', windows)
        self.assertRegex(action, r'(?m)^  using: composite$')
        self.assertNotIn('RELEASE_BUILD', action)

    def test_draft_release_passes_changelog_notes_and_verified_checksum(self):
        bash = shutil.which('bash')
        if bash is None or shutil.which('sha256sum') is None:
            self.skipTest('bash and sha256sum are required')
        source = (ROOT / '.github/workflows/release.yml').read_text(encoding='ascii')
        command = workflow_step_command(source, 'Create draft pre-release')
        stub = r"""
python3() {
    [[ "$1" == build/release_notes.py ]] || exit 98
    printf 'release notes helper\n'
    "$TEST_PYTHON" "$@"
}
gh() {
    case "$1 $2" in
        'release view')
            [[ "$3" == v2.3.0 && "$4" == --repo && "$5" == example/project ]] || exit 99
            return "$VIEW_STATUS" ;;
        'release create')
            printf 'create %s\n' "$3"
            shift 2
            while [[ $# -ge 2 ]]; do
                if [[ "$1" == --notes-file ]]; then
                    cat -- "$2"
                    return
                fi
                shift
            done
            printf 'Missing --notes-file\n' >&2
            exit 99 ;;
        *) exit 99 ;;
    esac
}
"""
        with tempfile.TemporaryDirectory() as work:
            folder = pathlib.Path(work)
            scripts = folder / 'build'
            scripts.mkdir()
            for script in (ROOT / 'build').glob('*.py'):
                shutil.copyfile(script, scripts / script.name)
            (folder / 'CHANGELOG.md').write_text(ReleaseNotesTests.CHANGELOG, encoding='utf-8')
            zip_name = 'SimpleWAMP-2.3.0.zip'
            check_name = zip_name + '.sha256'
            archive = folder / zip_name
            for status, valid, contents in (('0', True, RELEASE_BUILD_INFO), ('1', False, RELEASE_BUILD_INFO),
                                            ('1', True, None), ('1', True, RELEASE_BUILD_INFO)):
                with self.subTest(view_status=status, checksum_valid=valid, has_metadata=contents is not None):
                    write_release_fixture(archive, contents)
                    digest = hashlib.sha256(archive.read_bytes()).hexdigest()
                    (folder / check_name).write_bytes(f'{digest}  {zip_name}\n'.encode('ascii'))
                    if not valid:
                        archive.write_bytes(b'corrupt')
                    env = {**os.environ, 'GITHUB_REF_NAME': 'v2.3.0', 'GITHUB_REPOSITORY': 'example/project',
                           'CHECKSUM_NAME': check_name, 'ZIP_NAME': zip_name, 'VERSION': '2.3.0', 'ZIP_HASH': digest,
                           'TEST_PYTHON': sys.executable, 'LC_ALL': 'C'}
                    result = subprocess.run([bash, '-e', '-c', stub + command], cwd=work, capture_output=True,
                                            text=True, timeout=30, env={**env, 'VIEW_STATUS': status})
                    if status == '0':
                        self.assertEqual(result.returncode, 1, result.stderr)
                        self.assertIn('A release for tag v2.3.0 already exists', result.stdout)
                        self.assertNotIn('create ', result.stdout)
                    elif not valid:
                        self.assertNotEqual(result.returncode, 0)
                        self.assertNotIn('release notes helper', result.stdout)
                        self.assertNotIn('create ', result.stdout)
                    elif contents is None:
                        self.assertNotEqual(result.returncode, 0)
                        self.assertIn('BUILD-INFO.txt', result.stderr)
                        self.assertNotIn('create ', result.stdout)
                    else:
                        self.assertEqual(result.returncode, 0, result.stderr)
                        self.assertEqual(result.stdout, f'{zip_name}: OK\nrelease notes helper\ncreate v2.3.0\n'
                                                        f'### Fixed\n\n- Middle\n\n{RELEASE_COMPONENT_TABLE}'
                                                        f'\nSHA-256 ({zip_name}): {digest}\n')


class WindowsScriptTests(unittest.TestCase):
    def test_release_identity_requires_the_exact_version_tag_and_archive_name(self):
        pwsh = shutil.which('pwsh')
        if pwsh is None:
            self.skipTest('pwsh not available')
        script = """
$ErrorActionPreference = 'Stop'
. ./build/release_identity.ps1
$argsForCheck = @{ Version = $env:RELEASE_VERSION }
if ($env:RELEASE_ZIP) { $argsForCheck.ZipName = $env:RELEASE_ZIP }
if ($env:RELEASE_TAG) { $argsForCheck.Tag = $env:RELEASE_TAG }
Get-ReleasePackageFiles @argsForCheck | ConvertTo-Json -Compress
"""
        zip_name = 'SimpleWAMP-1.2.3.zip'
        for version, tag, archive, error in (
            ('1.2.3', 'v1.2.3', zip_name, None),
            ('1.2.3-beta.1', 'v1.2.3-beta.1', '', 'final VERSION'),
            ('1.2.3-beta.1', '', '', 'final VERSION'),
            ('1.2.65535', '', '', 'final VERSION'),
            ('1.2.3', 'v1.2.3-beta.1', '', 'expected v1.2.3'),
            ('1.2.3', 'v1.2.3', '', None),  # pre-build tag check has no ZIP yet
            ('1.2.3', '', '', None),  # manual dry run
            ('1.2.3', 'v1.2.4', zip_name, 'expected v1.2.3'),
            ('1.2.3', '1.2.3', zip_name, 'expected v1.2.3'),
            ('1.2.3', 'v1.2.3', 'SimpleWAMP-012ab34.zip', 'expected SimpleWAMP-1.2.3.zip'),
            ('1.2.3', 'v1.2.3', 'SimpleWAMP-1.2.3-012ab34.zip', 'expected SimpleWAMP-1.2.3.zip'),
        ):
            with self.subTest(version=version, tag=tag, archive=archive):
                result = subprocess.run([pwsh, '-NoProfile', '-NonInteractive', '-Command', script],
                                        cwd=ROOT, timeout=30, capture_output=True, text=True,
                                        env={**os.environ, 'RELEASE_VERSION': version, 'RELEASE_TAG': tag, 'RELEASE_ZIP': archive})
                if error:
                    self.assertNotEqual(result.returncode, 0)
                    self.assertIn(error, result.stderr)
                else:
                    result.check_returncode()
                    self.assertEqual(json.loads(result.stdout), {'Zip': zip_name, 'Checksum': zip_name + '.sha256'})

    def test_path_compatibility_result_replaces_current_guide_marker(self):
        pwsh = shutil.which('pwsh')
        if pwsh is None:
            self.skipTest('pwsh not available')
        guide = ROOT / 'docs/GUIDE.md'
        self.assertNotRegex(guide.read_text(encoding='utf-8'), r'actions/runs/|\bCI run [0-9]+|\bcommit [a-f0-9]{7}\b')
        script = (ROOT / 'tests/test_windows.ps1').read_text(encoding='ascii')
        writer = re.search(r'^function Write-PathCompatibilityResult\(.*?^}', script, re.M | re.S)
        self.assertIsNotNone(writer)
        with tempfile.TemporaryDirectory() as work:
            command = ("$ErrorActionPreference = 'Stop'; $Readme = $env:GUIDE; $WorkDirectory = $env:OUTPUT;\n"
                       + writer[0] + "\nWrite-PathCompatibilityResult 'fixture result'")
            subprocess.run([pwsh, '-NoProfile', '-NonInteractive', '-Command', command],
                           env={**os.environ, 'GUIDE': str(guide), 'OUTPUT': work}, cwd=ROOT, timeout=30, check=True,
                           capture_output=True, text=True)
            output = pathlib.Path(work)
            result = (output / 'path-compatibility.txt').read_text(encoding='utf-8').strip()
            self.assertEqual('Path compatibility (Windows): fixture result', result)
            rendered = (output / 'GUIDE.md').read_text(encoding='utf-8')
            self.assertIn(result, rendered)
            self.assertNotIn('<!-- PATH_COMPATIBILITY_RESULT -->', rendered)

    def test_windows_package_step_passes_the_expected_commit_to_the_builder(self):
        pwsh = shutil.which('pwsh')
        if pwsh is None:
            self.skipTest('pwsh not available')
        action = (ROOT / '.github/actions/windows-package/action.yml').read_text(encoding='utf-8')
        build_step = re.search(r'^    - name: Build launcher and package\n.*?^      run: \|\n((?:^ {8}[^\n]*\n)+)',
                               action, re.M | re.S)
        self.assertIsNotNone(build_step, 'missing Windows packaging step')
        with tempfile.TemporaryDirectory() as work:
            env = {**os.environ, 'GITHUB_SHA': '012ab34' + '1' * 33,
                   'GITHUB_OUTPUT': str(pathlib.Path(work) / 'output')}
            stub = ("$ErrorActionPreference = 'Stop'; "
                    "function python { ConvertTo-Json -Compress -InputObject $args; $global:LASTEXITCODE = 0 }\n")
            script = stub + textwrap.dedent(build_step.group(1))
            shutil.copyfile(ROOT / 'VERSION', pathlib.Path(work) / 'VERSION')
            subprocess.run([pwsh, '-NoProfile', '-NonInteractive', '-Command', script],
                           cwd=work, env=env, capture_output=True, text=True, timeout=30, check=True)
            output = pathlib.Path(env['GITHUB_OUTPUT']).read_text().splitlines()
            name = f'SimpleWAMP-{DEFAULT_VERSION}'
            self.assertEqual(output, [f'name={name}'])
            call = json.loads((pathlib.Path(work) / 'ci-output/build.log').read_text())
            self.assertEqual(call, ['build/build.py', '--build-commit', '012ab34', '--name', name])

    def test_windows_first_start_assertion_requires_a_complete_default_ini(self):
        pwsh = shutil.which('pwsh')
        if pwsh is None:
            self.skipTest('pwsh not available')
        fixture = ('[servers]\r\napache_port=8080\r\nmariadb_port=3307\r\nphp=8.4\r\nphp_errors=1\r\nstrict_sql=1\r\n\r\n[launcher]\r\n'
                   'root_directory={path}/root\r\nlanguage=en\r\nauto_start=1\r\nopen_browser=0\r\n'
                   'start_minimized=0\r\nminimize_to_tray=0\r\nclose_to_tray=1\r\ntheme=system\r\n')
        smoke = ROOT / 'tests/test_windows_smoke.ps1'
        source = smoke.read_text(encoding='ascii')
        match = re.search(r'^function Assert-DefaultLauncherIni\(.*?^}', source, re.M | re.S)
        self.assertIsNotNone(match, 'missing default INI oracle in Windows smoke test')
        variants = [fixture, fixture.replace('language=en', 'language=cs')]
        mutants = ['', fixture.replace('apache_port=8080', 'apache_port=8181'),
                   fixture.replace('minimize_to_tray=0\r\n', ''), fixture.replace('close_to_tray=1', 'close_to_tray=0'),
                   fixture.replace('mariadb_port=3307', 'mariadb_port=3306'), fixture.replace('language=en', 'language=sk')]
        def encoded(text):
            return '"' + text.replace('\r', '`r').replace('\n', '`n') + '"'
        driver = "$ErrorActionPreference = 'Stop'; " + match.group() + "\n"
        for variant in variants:
            driver += f'Assert-DefaultLauncherIni {encoded(variant)}; '
        for mutant in mutants:
            driver += (f'try {{ Assert-DefaultLauncherIni {encoded(mutant)} }} '
                       "catch { if ($_.Exception.Message -like 'Unexpected first-start defaults*') { $rejected++; } else { throw } }; ")
        driver = '$rejected = 0; ' + driver + f'if ($rejected -ne {len(mutants)}) {{ throw "Accepted default INI mutant" }}'
        replay = subprocess.run([pwsh, '-NoProfile', '-NonInteractive', '-Command', driver],
                                cwd=ROOT, capture_output=True, text=True, timeout=30)
        self.assertEqual(replay.returncode, 0, replay.stdout + replay.stderr)

    script = ROOT / 'tests/test_windows.ps1'

    def test_windows_script_ends_with_explicit_success(self):
        last_line = self.script.read_text(encoding='utf-8').rstrip().splitlines()[-1]
        self.assertEqual(last_line, 'exit 0')

    def test_windows_script_parses_offline(self):
        pwsh = shutil.which('pwsh')
        if pwsh is None:
            self.skipTest('pwsh not available')
        for script in ('test_windows.ps1', 'test_windows_ui.ps1', 'test_windows_smoke.ps1'):
            with self.subTest(script=script):
                result = subprocess.run(
                    [pwsh, '-NoProfile', '-NonInteractive', '-Command',
                     '$tokens = $errors = $null; '
                     '[void][System.Management.Automation.Language.Parser]::ParseFile('
                     f"'./tests/{script}', [ref]$tokens, [ref]$errors); "
                     'if ($errors) { $errors | Out-String; exit 1 }'],
                    cwd=ROOT, capture_output=True, text=True, timeout=30,
                )
                self.assertEqual(result.returncode, 0, result.stdout + result.stderr)


    def test_screenshot_matrix_requires_all_czech_and_english_names(self):
        pwsh = shutil.which('pwsh')
        if pwsh is None:
            self.skipTest('pwsh not available')
        with tempfile.TemporaryDirectory() as temp:
            directory = pathlib.Path(temp)
            for lang in ('en', 'cs'):
                for theme in ('light', 'dark'):
                    for dpi in (100, 150, 200):
                        for page in ('general', 'settings', 'php', 'about'):
                            (directory / f'{page}-{theme}-{dpi}-{lang}.png').touch()
            args = [pwsh, '-NoProfile', '-NonInteractive', '-File', str(self.script), '-ScreenshotDirectory', temp]
            result = subprocess.run(args, capture_output=True, text=True, timeout=30)
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
            (directory / 'settings-dark-200-cs.png').rename(directory / 'unexpected.png')
            result = subprocess.run(args, capture_output=True, text=True, timeout=30)
            self.assertNotEqual(result.returncode, 0)
            self.assertIn('settings-dark-200-cs.png', result.stderr)

    def test_dark_combo_popup_check_ignores_only_outside_rounded_corners(self):
        pwsh = shutil.which('pwsh')
        if pwsh is None:
            self.skipTest('pwsh not available')
        ps_driver = (
            r"$ErrorActionPreference = 'Stop'; "
            r"$tokens = $errors = $null; "
            r"$ast = [System.Management.Automation.Language.Parser]::ParseFile('./tests/test_windows_ui.ps1', [ref]$tokens, [ref]$errors); "
            r"if ($errors) { throw ($errors | Out-String) }; "
            r"foreach ($name in @('Test-ComboPopupOutsideRoundedCorner', 'Assert-ComboPopupPixels')) { "
            r"  $fn = $ast.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq $name }, $true); "
            r"  if ($null -eq $fn) { throw ('Missing function ' + $name) }; "
            r"  . ([scriptblock]::Create($fn.Extent.Text)); "
            r"}; "
            r"function New-DarkPopup([int]$w, [int]$h, [int]$dpi) { "
            r"  $buf = [int[]]::new($w * $h); "
            r"  $r = [int][Math]::Round(6.0 * ($dpi / 100.0)); "
            r"  for ($y = 0; $y -lt $h; $y++) { "
            r"    for ($x = 0; $x -lt $w; $x++) { "
            r"      $isEdge = ($x -eq 0 -or $x -eq ($w - 1) -or $y -eq 0 -or $y -eq ($h - 1)); "
            r"      $buf[$y * $w + $x] = if ($isEdge) { 0x8490A1 } else { 0x252932 }; "
            r"    } "
            r"  }; "
            r"  foreach ($pt in @(@(0,0), @(1,0), @(0,1), @(($r - 1),0), @(0,($r - 1)))) { "
            r"    $cx, $cy = $pt; "
            r"    $buf[$cy * $w + $cx] = 0xFFFFFF; "
            r"    $buf[$cy * $w + ($w - 1 - $cx)] = 0xFFFFFF; "
            r"    $buf[($h - 1 - $cy) * $w + $cx] = 0xFFFFFF; "
            r"    $buf[($h - 1 - $cy) * $w + ($w - 1 - $cx)] = 0xFFFFFF; "
            r"  }; "
            r"  return ,$buf; "
            r"}; "
            r"function Assert-Throws([scriptblock]$Body, [string]$Pattern) { "
            r"  $threw = $false; "
            r"  try { & $Body } catch { $threw = $true; if ($_.Exception.Message -notmatch $Pattern) { throw ('Unexpected error: ' + $_.Exception.Message) } }; "
            r"  if (!$threw) { throw ('Expected failure matching: ' + $Pattern) }; "
            r"}; "
            r"foreach ($case in @(@(101,76,100), @(101,54,100), @(152,115,150), @(152,82,150), @(201,152,200))) { "
            r"  $w, $h, $dpi = $case; "
            r"  $midX = [int][Math]::Floor($w / 2); $midY = [int][Math]::Floor($h / 2); "
            r"  $buf = New-DarkPopup $w $h $dpi; "
            r"  Assert-ComboPopupPixels $w $h $buf $true $dpi ('dark-' + $dpi + '.png'); "
            r"  $interior = [int[]]$buf.Clone(); $interior[$midY * $w + $midX] = 0xFFFFFF; "
            r"  Assert-Throws { Assert-ComboPopupPixels $w $h $interior $true $dpi 'interior.png' } 'Near-white pixel \(255,255,255\)'; "
            r"  $topMid = [int[]]$buf.Clone(); $topMid[$midX] = 0xFFFFFF; "
            r"  Assert-Throws { Assert-ComboPopupPixels $w $h $topMid $true $dpi 'top-edge.png' } ('at \(' + $midX + ',0\)'); "
            r"  $botMid = [int[]]$buf.Clone(); $botMid[($h - 1) * $w + $midX] = 0xFFFFFF; "
            r"  Assert-Throws { Assert-ComboPopupPixels $w $h $botMid $true $dpi 'bot-edge.png' } ('at \(' + $midX + ',' + ($h - 1) + '\)'); "
            r"  $belowLast = [int[]]$buf.Clone(); $belowLast[($h - 4) * $w + $midX] = 0xFFFFFF; "
            r"  Assert-Throws { Assert-ComboPopupPixels $w $h $belowLast $true $dpi 'below-last.png' } 'Near-white pixel'; "
            r"}; "
            r"$b100 = New-DarkPopup 101 76 100; "
            r"$b100[2 * 101 + 2] = 0xFFFFFF; "
            r"Assert-Throws { Assert-ComboPopupPixels 101 76 $b100 $true 100 'inner-corner.png' } 'at \(2,2\)'; "
            r"$bEdgeStart = New-DarkPopup 101 76 100; "
            r"$bEdgeStart[6] = 0xFFFFFF; "
            r"Assert-Throws { Assert-ComboPopupPixels 101 76 $bEdgeStart $true 100 'edge-start.png' } 'at \(6,0\)'; "
            r"Write-Host 'PASS: dark combo popup rounded-corner pixel check'"
        )
        result = subprocess.run(
            [pwsh, '-NoProfile', '-NonInteractive', '-Command', ps_driver],
            cwd=ROOT, capture_output=True, text=True, timeout=60,
        )
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertIn('PASS: dark combo popup rounded-corner pixel check', result.stdout)

    def test_overview_capture_label_matches_both_launcher_locales(self):
        pwsh = shutil.which('pwsh')
        if pwsh is None:
            self.skipTest('pwsh not available')
        source = (ROOT / 'tests/test_windows_ui.ps1').read_text(encoding='ascii')
        label = re.search(r'^function Get-UiLabel\(.*?^}', source, re.M | re.S)
        if label is None:
            self.fail('Missing Get-UiLabel definition')
        command = "$ErrorActionPreference = 'Stop'\n" + label[0] + """
foreach ($language in @('en', 'cs')) {
    $entry = Get-Content -LiteralPath "launcher/lang/$language.ini" -Encoding UTF8 |
        Where-Object { $_.StartsWith('OpenLocalhost=') }
    if (@($entry).Count -ne 1 -or (Get-UiLabel $language 'OpenLocalhost') -cne $entry.Substring('OpenLocalhost='.Length)) {
        throw "OpenLocalhost label differs from $language.ini"
    }
    "PASS: $language OpenLocalhost"
}
try { Get-UiLabel 'en' 'UnknownCaptureKey' }
catch {
    if ($_.Exception.Message -cne 'Unknown UI label key: UnknownCaptureKey') { throw }
    'PASS: unknown key rejected'
    return
}
throw 'Unknown key was accepted'
"""
        result = subprocess.run([pwsh, '-NoProfile', '-NonInteractive', '-Command', command],
                                cwd=ROOT, capture_output=True, text=True, timeout=30)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertEqual(result.stdout.splitlines(), ['PASS: en OpenLocalhost', 'PASS: cs OpenLocalhost',
                                                      'PASS: unknown key rejected'])

    def test_expected_port_message_canonicalizes_only_the_executable(self):
        pwsh = shutil.which('pwsh')
        if pwsh is None:
            self.skipTest('pwsh not available')
        source = (ROOT / 'tests/test_windows_ui.ps1').read_text(encoding='ascii')
        formatter = re.search(r'^function Format-ExpectedPortConflict\(.*?^}', source, re.M | re.S)
        if formatter is None:
            self.fail('Missing expected port conflict formatter')
        command = "$ErrorActionPreference = 'Stop'\n" + formatter[0] + """
[Threading.Thread]::CurrentThread.CurrentCulture = [Globalization.CultureInfo]::GetCultureInfo('tr-TR')
$template = 'Port {0} is used by {1} (PID {2})'
$actual = Format-ExpectedPortConflict $template 50232 'POWERshell.EXE' 5784
if ($actual -cne 'Port 50232 is used by powershell.exe (PID 5784)') { throw $actual }
$actual = Format-ExpectedPortConflict $template 8081 'I.EXE' 42
if ($actual -cne 'Port 8081 is used by i.exe (PID 42)') { throw $actual }
"""
        result = subprocess.run([pwsh, '-NoProfile', '-NonInteractive', '-Command', command],
                                capture_output=True, text=True, timeout=30)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)

    def assert_windows_accessibility_reflection_contract_matches_source(self, script):
        # App.csproj compiles Core/*.cs into SimpleWAMP.exe alongside the App sources.
        declarations = {}
        for path in [*(ROOT / 'launcher/App').rglob('*.cs'), *(ROOT / 'launcher/Core').glob('*.cs')]:
            if {'obj', 'bin'}.intersection(path.parts):
                continue
            source = path.read_text(encoding='utf-8-sig')
            namespace = re.search(r'^namespace ([\w.]+)', source, re.M)
            if namespace:
                types = list(re.finditer(r'^ {4}(?:internal|public) (?:\w+ )*(?:class|struct|interface|enum) (\w+)', source, re.M))
                for index, declaration in enumerate(types):
                    end = types[index + 1].start() if index + 1 < len(types) else len(source)
                    name = declaration[1]
                    declarations[f'{namespace[1]}.{name}'] = (name, source[declaration.start():end])

        reflected_types = {}
        aliases = {'[string]': 'string', '[bool]': 'bool', '[object]': 'object', '[int]': 'int',
                   '[EventArgs]': 'EventArgs', '[Func[TimeSpan]]': 'Func<TimeSpan>', '[Action[string]]': 'Action<string>',
                   '[double]': 'double'}
        type_calls = re.findall(r"(?m)^\$(\w+) = \$assembly\.GetType\('([\w.]+)', \$true\)$", script)
        self.assertEqual(len(type_calls), len(re.findall(r'\$assembly\.GetType\s*\(', script)))
        self.assertTrue(type_calls)
        for variable, full_name in type_calls:
            self.assertIn(full_name, declarations.keys(), f'Reflected type {full_name} is not declared in the launcher sources')
            reflected_types[variable] = declarations[full_name]
            aliases[f'${variable}'] = declarations[full_name][0]

        def signature_types(args):
            return tuple(aliases[arg.strip()] for arg in args.split(',') if arg.strip())

        generics = re.findall(r'(?m)^\$(\w+) = \[([\w.`]+)\]\.MakeGenericType\(\[type\[\]\] @\(([^\n]*?)\)\)$', script)
        self.assertEqual(len(generics), len(re.findall(r'\.MakeGenericType\s*\(', script)))
        for variable, generic, args in generics:
            closed = signature_types(args)
            if generic == 'System.Nullable`1':
                self.assertEqual(len(closed), 1)
                aliases[f'${variable}'] = f'{closed[0]}?'
            else:
                self.assertEqual(generic, 'Func`3')
                self.assertEqual(len(closed), 3)
                aliases[f'${variable}'] = f'Func<{",".join(closed)}>'

        def check_member(owner, name, signature, static=False):
            type_name, source = reflected_types[owner]
            expected = signature_types(signature)
            csharp_name = type_name if name == '.ctor' else name
            if name == '.ctor':
                prefix = r'(?:internal|public|private) '
            elif static:
                prefix = r'public static \w+ '
            else:
                prefix = r'(?:internal|private) \w+ '
            overloads = re.findall(r'(?m)^ {8}' + prefix + re.escape(csharp_name) + r'\(([^)]*)\)', source)
            matches = []
            for overload in overloads:
                # A closed generic's internal commas do not delimit parameters.
                parts = re.split(r',\s*(?![^<>,]*(?:,[^<>,]*)*>)', overload) if overload else []
                parameters = [arg.split('=', 1)[0].strip().rsplit(None, 1) for arg in parts]
                if tuple(arg[0].replace(' ', '') for arg in parameters) == expected:
                    matches.append({arg[1] for arg in parameters})
            self.assertEqual(len(matches), 1, f'{type_name}.{name}{expected} does not match exactly one C# declaration')
            return matches[0]

        bindings = re.findall(r"(?m)^\$(\w+) = Get-RequiredStripMember \$(\w+) '([.\w]+)' \(\[type\[\]\] @\(([^\n]*?)\)\)$", script)
        self.assertEqual(len(bindings), len(re.findall(r'= Get-RequiredStripMember\b', script)))
        self.assertTrue(bindings, 'Lifecycle must declare explicit typed reflection bindings')
        members = {variable: check_member(owner, name, signature) for variable, owner, name, signature in bindings}
        direct = re.findall(r"(?m)^\$(\w+) = \$(\w+)\.GetMethod\('([\w]+)', \[type\[\]\] @\(([^\n]*?)\)\)$", script)
        self.assertEqual(len(direct) + 1, len(re.findall(r'\.GetMethod\s*\(', script)))  # One dynamic resolver.
        for variable, owner, name, signature in direct:
            members[variable] = check_member(owner, name, signature, static=True)
        invoke_helper = re.search(r'^function Invoke-StripMember\(.*?^}', script, re.M | re.S)
        self.assertIsNotNone(invoke_helper)
        self.assertNotRegex(script.replace(invoke_helper[0], ''), r'\.Invoke\s*\(')
        # Activator selects the default constructor; a C# type without an explicit
        # constructor gets that constructor implicitly.
        activators = re.findall(r'\[Activator\]::CreateInstance\(\$(\w+)\)', script)
        self.assertEqual(len(activators), script.count('[Activator]::CreateInstance('))
        for owner in activators:
            name, source = reflected_types[owner]
            if re.search(r'^ {8}(?:public|internal|private) ' + re.escape(name) + r'\(', source, re.M):
                check_member(owner, '.ctor', '')

        calls = re.findall(r'Invoke-StripMember \$(\w+) \$\w+ @\{([^}]*)\}', script)
        self.assertEqual({name for name, _ in calls}, set(members), 'Uninvoked or undeclared lifecycle member')
        for name, arguments in calls:
            keys = re.findall(r'(?:^|;|\n)\s*(\w+)\s*=', arguments)
            self.assertEqual(len(keys), len(members[name]), f'Wrong arity for ${name}')
            self.assertEqual(set(keys), members[name], f'Wrong parameter names for ${name}')

    def test_windows_accessibility_reflection_contract_matches_source(self):
        script = (ROOT / 'tests/test_windows_status_accessibility.ps1').read_text(encoding='ascii')
        self.assert_windows_accessibility_reflection_contract_matches_source(script)

    def test_windows_accessibility_reflection_guard_rejects_bad_names_and_arity(self):
        script = (ROOT / 'tests/test_windows_status_accessibility.ps1').read_text(encoding='ascii')
        mutations = (
            ('SimpleWamp.App.Ui.IFolderPicker', 'SimpleWamp.Core.IFolderPicker', 'Reflected type'),
            ("$localizerType.GetMethod('Load'", "$localizerType.GetMethod('Loadd'", 'Localizer.Loadd'),
            ("'SyncFromSettings' ([type[]] @($settingsType, $localizerType))",
             "'SyncFromSettings' ([type[]] @($settingsType))", 'SettingsPage.SyncFromSettings'),
        )
        for old, new, diagnostic in mutations:
            with self.subTest(mutant=new):
                self.assertIn(old, script)
                with self.assertRaisesRegex(AssertionError, re.escape(diagnostic)):
                    self.assert_windows_accessibility_reflection_contract_matches_source(script.replace(old, new, 1))

    def test_windows_accessibility_signature_resolver_replays_in_pwsh(self):
        pwsh = shutil.which('pwsh')
        if pwsh is None:
            self.skipTest('pwsh not available')
        script = (ROOT / 'tests/test_windows_status_accessibility.ps1').read_text(encoding='ascii')
        helpers = []
        for name in ('Get-RequiredStripMember', 'Invoke-StripMember'):
            match = re.search(r'^function ' + name + r'\(.*?^}', script, re.M | re.S)
            if match is None:
                self.fail(f'Missing function: {name}')
            helpers.append(match[0])
        command = "$ErrorActionPreference = 'Stop'\n" + "\n".join(helpers) + """
Add-Type -TypeDefinition @'
public enum TestService { Apache }
public class LifecycleFixture {
    private LifecycleFixture(string prefix) { Prefix = prefix; }
    public string Prefix { get; }
    private string SetMessage(int kind, string message) { return "wrong overload"; }
    private string SetMessage(int kind, string message, TestService? draftService = null) {
        return Prefix + kind + ":" + message + ":" + (draftService.HasValue ? draftService.ToString() : "null");
    }
}
'@
$ctor = Get-RequiredStripMember ([LifecycleFixture]) '.ctor' ([type[]] @([string]))
$fixture = Invoke-StripMember $ctor $null @{ prefix = 'test-' }
$nullable = [System.Nullable`1].MakeGenericType([type[]] @([TestService]))
$show = Get-RequiredStripMember ([LifecycleFixture]) 'SetMessage' ([type[]] @([int], [string], $nullable))
$actual = Invoke-StripMember $show $fixture @{ draftService = $null; message = 'ready'; kind = 2 }
if ($actual -cne 'test-2:ready:null') { throw "Wrong overload or arguments: $actual" }
$missing = $false
try { Get-RequiredStripMember ([LifecycleFixture]) 'SetMessage' ([type[]] @([int], [string], [TestService])) }
catch {
    if ($_.Exception.Message -cne 'Expected lifecycle member not found: LifecycleFixture.SetMessage(System.Int32, System.String, TestService)') { throw }
    $missing = $true
}
if (!$missing) { throw 'Incorrect parameter type was accepted' }
$short = $false
try { Invoke-StripMember $show $fixture @{ kind = 2; message = 'ready' } }
catch {
    if ($_.Exception.Message -notlike 'Wrong argument count for lifecycle member*') { throw }
    $short = $true
}
if (!$short) { throw 'Omitting the optional parameter was accepted' }
"""
        result = subprocess.run([pwsh, '-NoProfile', '-NonInteractive', '-Command', command],
                                capture_output=True, text=True, timeout=30)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)

    def test_windows_accessibility_invoke_unwraps_powershell_arguments(self):
        pwsh = shutil.which('pwsh')
        if pwsh is None:
            self.skipTest('pwsh not available')
        script = (ROOT / 'tests/test_windows_status_accessibility.ps1').read_text(encoding='ascii')
        helpers = []
        for name in ('Get-RequiredStripMember', 'Invoke-StripMember'):
            match = re.search(r'^function ' + name + r'\(.*?^}', script, re.M | re.S)
            self.assertIsNotNone(match, f'Missing function: {name}')
            helpers.append(match[0])
        command = "Set-StrictMode -Version Latest\n$ErrorActionPreference = 'Stop'\n" + '\n'.join(helpers) + """
Add-Type -TypeDefinition @'
using System.Collections;
using System.Management.Automation;
public enum StatusKind { Applied }
public enum ServerKind { Apache }
public sealed class AccessibilityFixture {
    private AccessibilityFixture(string folder) { Folder = folder; }
    public string Folder { get; }
    public static string Load(string folder, string code) => folder + ":" + code;
    private string SetMessage(StatusKind kind, string message, ServerKind? draftService) =>
        Folder + ":" + kind + ":" + message + ":" + (draftService?.ToString() ?? "null");
    private bool PageChanged(bool leavingEditor) => leavingEditor;
    private int EchoInt(int port) => port;
    public static Hashtable Wrapped(string name, object value) => new Hashtable { [name] = new PSObject(value) };
    public static bool IsWrapped(Hashtable args, string name) => args[name] is PSObject;
}
'@
# Manufacture an actual wrapper at the CLR boundary so the test cannot pass just
# because pwsh 7 happened to normalize a PowerShell-created pipeline value early.
$wrappedFolder = [AccessibilityFixture]::Wrapped('folder', '/fixture')
if (![AccessibilityFixture]::IsWrapped($wrappedFolder, 'folder')) { throw 'Fixture did not preserve the PSObject' }
$load = ([AccessibilityFixture]).GetMethod('Load', [type[]] @([string], [string]))
$loadArgs = $wrappedFolder.Clone()
$loadArgs['code'] = ('{0}{1}' -f 'c', 's') | Write-Output
if ((Invoke-StripMember $load $null $loadArgs) -cne '/fixture:cs') { throw 'Static Load reflection failed' }
$ctor = Get-RequiredStripMember ([AccessibilityFixture]) '.ctor' ([type[]] @([string]))
$fixture = Invoke-StripMember $ctor $null $wrappedFolder
$nullable = [System.Nullable`1].MakeGenericType([type[]] @([ServerKind]))
$show = Get-RequiredStripMember ([AccessibilityFixture]) 'SetMessage' ([type[]] @([StatusKind], [string], $nullable))
$showArgs = [AccessibilityFixture]::Wrapped('message', 'Ready')
$showArgs['kind'] = [StatusKind]::Applied
$showArgs['draftService'] = $null
if ((Invoke-StripMember $show $fixture $showArgs) -cne '/fixture:Applied:Ready:null') { throw 'Null or wrapped message was lost' }
$showArgs['draftService'] = [ServerKind]::Apache
if ((Invoke-StripMember $show $fixture $showArgs) -cne '/fixture:Applied:Ready:Apache') { throw 'Non-null nullable enum was lost' }
$clear = Get-RequiredStripMember ([AccessibilityFixture]) 'PageChanged' ([type[]] @([bool]))
if (!(Invoke-StripMember $clear $fixture ([AccessibilityFixture]::Wrapped('leavingEditor', $true)))) { throw 'Wrapped bool was lost' }
$echo = Get-RequiredStripMember ([AccessibilityFixture]) 'EchoInt' ([type[]] @([int]))
if ((Invoke-StripMember $echo $fixture ([AccessibilityFixture]::Wrapped('port', [int]3307))) -ne 3307) { throw 'Wrapped int was lost' }
"""
        result = subprocess.run([pwsh, '-NoProfile', '-NonInteractive', '-Command', command],
                                capture_output=True, text=True, timeout=30)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)

    def test_real_window_port_feedback_reads_the_strip_name_exactly(self):
        workflow = (ROOT / '.github/workflows/windows.yml').read_text(encoding='ascii')
        lifecycle = workflow_step_source(workflow, 'Test the WinForms status-strip accessibility lifecycle')
        self.assertIn('shell: powershell', lifecycle)
        self.assertIn('test_windows_status_accessibility.ps1', lifecycle)
        strip = (ROOT / 'launcher/App/Ui/TransientMessage.cs').read_text(encoding='ascii')
        refresh = strip.split('private void RefreshMessage()', 1)[1].split('protected override', 1)[0]
        notification = refresh.index('AccessibilityNotifyClients(AccessibleEvents.NameChange, -1)')
        for assignment in ('AccessibleName = message;', 'Text = message;'):
            self.assertLess(refresh.index(assignment), notification)
        pwsh = shutil.which('pwsh')
        if pwsh is None:
            self.skipTest('pwsh not available')
        source = (ROOT / 'tests/test_windows_ui.ps1').read_text(encoding='ascii')
        match = re.search(r'^function Test-StatusStripName\(.*?^}', source, re.M | re.S)
        if match is None:
            self.fail('Missing exact status strip name predicate')
        command = "$ErrorActionPreference = 'Stop'\n" + match[0] + """
$expected = 'Port 50698 is used by powershell.exe (PID 7436)'
if (!(Test-StatusStripName $expected $expected)) { throw 'Exact name did not match' }
foreach ($bad in @('', "Status: $expected", "$expected ", $expected.Replace('.exe', '.EXE'),
                  $expected.Replace('7436', '7437'), $expected.Replace('50698', '50699'))) {
    if (Test-StatusStripName $bad $expected) { throw "Accepted '$bad'" }
}
if (!(Test-StatusStripName '' '')) { throw 'An empty strip must expose an empty name' }
"""
        result = subprocess.run([pwsh, '-NoProfile', '-NonInteractive', '-Command', command],
                                capture_output=True, text=True, timeout=30)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)

    def test_applied_status_pixel_sampling_replays_czech_at_150_percent(self):
        pwsh = shutil.which('pwsh')
        if pwsh is None:
            self.skipTest('pwsh not available')
        source = (ROOT / 'tests/test_windows_ui.ps1').read_text(encoding='ascii')
        functions = []
        for name in ('Get-TransientMessageBand', 'Test-AmberStatusPixel', 'Measure-StatusStripPixels', 'Test-StatusStripPixelCount'):
            match = re.search(r'^function ' + name + r'\(.*?^}', source, re.M | re.S)
            self.assertIsNotNone(match, f'Missing function: {name}')
            functions.append(match[0])
        command = "Set-StrictMode -Version Latest\n$ErrorActionPreference = 'Stop'\n" + '\n'.join(functions) + """
$label = 'Pou' + [char]0x017E + 'ito'
$client = @{ Right = 760; Bottom = 434 }
foreach ($dark in $false, $true) {
    $page = if ($dark) { 0x262A32 } else { 0xF1F4F8 }
    $green = if ($dark) { 0x79E5A0 } else { 0x15803D }
    # Model the label as one marked pixel per character on each of two scanlines.
    $read = { param($x, $y)
        if ($y -in 400, 401 -and $x -ge 730 -and $x -lt (730 + $label.Length)) { return $green }
        return $page
    }
    $hits = Measure-StatusStripPixels $read 0 0 $client.Right $client.Bottom 150 0 'green' $dark $page
    if ($hits -ne (2 * $label.Length) -or !(Test-StatusStripPixelCount 'green' $hits)) { throw 'Localized Applied was missed' }
    $green = if ($dark) { 0xFF9B9E } else { 0xC62828 }
    $hits = Measure-StatusStripPixels $read 0 0 $client.Right $client.Bottom 150 0 'green' $dark $page
    if ($hits -ne 0 -or (Test-StatusStripPixelCount 'green' $hits)) { throw 'Red passed as Applied' }
}
"""
        result = subprocess.run([pwsh, '-NoProfile', '-NonInteractive', '-Command', command],
                                capture_output=True, text=True, timeout=30)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)

    def test_about_footer_uses_assembly_copyright_in_drawing_and_overflow_check(self):
        source = (ROOT / 'launcher/App/Ui/AboutPage.cs').read_text(encoding='utf-8')
        self.assertIn('GetCustomAttribute<AssemblyCopyrightAttribute>()', source)
        self.assertIn('text.Get("License") + " · " + copyright', source)
        self.assertIn('TextRenderer.DrawText(g, FooterText', source)
        self.assertIn('"About.License", FooterText', source)
        self.assertNotIn('© 2026 IDžOR', source)

    def test_about_owns_its_typographic_and_tagline_formats(self):
        source = (ROOT / 'launcher/App/Ui/AboutPage.cs').read_text(encoding='utf-8')
        generic_usages = [line.strip() for line in source.splitlines() if 'StringFormat.GenericTypographic' in line]
        self.assertEqual(generic_usages, ['var format = new StringFormat(StringFormat.GenericTypographic)'])
        self.assertIn('LineAlignment = StringAlignment.Near', source)
        self.assertIn('using (var taglineFormat = new StringFormat(format))', source)
        self.assertIn('taglineFormat.LineAlignment = StringAlignment.Center;', source)
        self.assertNotIn('\n                format.LineAlignment = StringAlignment.Center;', source)

    def test_about_title_ink_alignment_replay_at_each_dpi(self):
        pwsh = shutil.which('pwsh')
        if pwsh is None:
            self.skipTest('pwsh not available')
        script = (ROOT / 'tests/test_windows_ui.ps1').read_text(encoding='ascii')
        helpers = []
        for name in ('Measure-AboutTitleRuns', 'Test-AboutTitleRuns'):
            function = re.search(r'^function ' + name + r'\(.*?^}', script, re.M | re.S)
            self.assertIsNotNone(function, name)
            helpers.append(function[0])
        command = "Set-StrictMode -Version Latest\n$ErrorActionPreference = 'Stop'\n" + '\n'.join(helpers) + """
foreach ($dpi in 100,150,200) {
    $s = $dpi / 100.0
    $titleX = 136 + [int][Math]::Round(4 * $s)
    $titleH = [int][Math]::Round(22 * $s)
    $tagH = [int][Math]::Round(16 * $s)
    $tagX = $titleX
    $baseline = $titleH - 5
    $versionY = $baseline
    $titleRgb = 0x1B2230; $mutedRgb = 0x5B6577
    $read = { param($x,$y)
        if ($y -eq $baseline -and $x -ge $titleX -and $x -lt ($titleX + 30)) { return $titleRgb }
        if ($y -eq ($baseline + 3) -and $x -eq ($titleX + 10)) { return $titleRgb } # Descender.
        if ($y -eq $versionY -and $x -ge ($titleX + 35) -and $x -lt ($titleX + 55)) { return $mutedRgb }
        if ($y -eq ($titleH + 3) -and $x -ge $tagX -and $x -lt ($tagX + 20)) { return $mutedRgb }
        return 0xFFFFFF
    }
    function Test-Fixture {
        $runs = Measure-AboutTitleRuns $read 136 0 280 $titleH $tagH $titleRgb $mutedRgb
        Test-AboutTitleRuns $runs
    }
    if (!(Test-Fixture)) { throw "Aligned fixture failed at $dpi%" }
    $tagX += [int][Math]::Round(4 * $s)
    if (Test-Fixture) { throw "Misaligned title/tagline accepted at $dpi%" }
    $tagX = $titleX + 1; $versionY = $baseline - 1
    if (!(Test-Fixture)) { throw "One-pixel differences failed at $dpi%" }
    $tagX = $titleX; $versionY = $baseline - 2
    if (Test-Fixture) { throw "Incorrect version baseline accepted at $dpi%" }
}
"""
        result = subprocess.run([pwsh, '-NoProfile', '-NonInteractive', '-Command', command],
                                capture_output=True, text=True, timeout=30)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)

    def test_drag_settle_oracle_rejects_late_moves_and_size_changes(self):
        pwsh = shutil.which('pwsh')
        if pwsh is None:
            self.skipTest('pwsh not available')
        script = (ROOT / 'tests/test_windows_ui.ps1').read_text(encoding='ascii')
        helpers = []
        for name in ('Test-DragPosition', 'Test-StableDragPosition'):
            function = re.search(r'^function ' + name + r'\(.*?^}', script, re.M | re.S)
            self.assertIsNotNone(function, name)
            helpers.append(function[0])
        command = "Set-StrictMode -Version Latest\n$ErrorActionPreference = 'Stop'\n" + '\n'.join(helpers) + """
$initial = @{Left=12;Top=10;Right=530;Bottom=330}
$moved = @{Left=40;Top=25;Right=558;Bottom=345}
if (!(Test-StableDragPosition $initial $initial $initial 0 0) -or
    !(Test-StableDragPosition $initial $moved $moved 28 15)) { throw 'Stable bounds rejected' }
if ((Test-StableDragPosition $initial $initial $moved 0 0) -or
    (Test-StableDragPosition $initial $moved $initial 0 0)) { throw 'Late or transient negative drag accepted' }
foreach ($edge in 'Left','Top','Right','Bottom') {
    $bad = $moved.Clone(); $bad[$edge]++
    if ((Test-StableDragPosition $initial $moved $bad 28 15) -or
        (Test-StableDragPosition $initial $bad $moved 28 15)) { throw "Moved edge accepted: $edge" }
}
"""
        result = subprocess.run([pwsh, '-NoProfile', '-NonInteractive', '-Command', command],
                                capture_output=True, text=True, timeout=30)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)

    def test_new_window_expectations_replay_without_win32(self):
        pwsh = shutil.which('pwsh')
        if pwsh is None:
            self.skipTest('pwsh not available')
        source = (ROOT / 'tests/test_windows_ui.ps1').read_text(encoding='ascii')
        cases = {
            'Test-DragPosition': (
                '@{Left=10;Top=10;Right=530;Bottom=330} @{Left=38;Top=25;Right=558;Bottom=345} 28 15',
                '@{Left=10;Top=10;Right=530;Bottom=330} @{Left=38;Top=25;Right=559;Bottom=345} 28 15'),
            'Test-PortConfirmGeometry': (
                '@{Right=200;Top=20;Bottom=62} @{Left=206;Top=20;Right=248;Bottom=62} 42 6',
                '@{Right=200;Top=20;Bottom=62} @{Left=205;Top=20;Right=247;Bottom=62} 42 6'),
            'Test-MariaDbRestartAndApacheReload': ('1 1 0 1 2 1', '1 1 0 1 2 0'),
        }
        scripts = ["$ErrorActionPreference = 'Stop'"]
        for name, (positive, mutant) in cases.items():
            match = re.search(r'^function ' + name + r'\(.*?^}', source, re.M | re.S)
            self.assertIsNotNone(match, f'Missing function: {name}')
            scripts += [match[0], f"if (!({name} {positive}) -or ({name} {mutant})) {{ throw '{name} oracle' }}"]
        result = subprocess.run([pwsh, '-NoProfile', '-NonInteractive', '-Command', '\n'.join(scripts)],
                                capture_output=True, text=True, timeout=30)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)

    def test_revert_sequence_warms_uia_before_timing_the_confirmation(self):
        source = (ROOT / 'tests/test_windows_ui.ps1').read_text(encoding='ascii')
        scenario = source.split('$checkRevertSequence =', 1)[1].split('# Navigation also restores', 1)[0]
        steps = (
            'Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes',
            '$expectedReverted =',
            '$warmReading = Get-StatusStripReading',
            '::TabFromEdit($portEdit)',
            '$reading = Get-StatusStripReading',
            'Test-StatusStripName $reading.Name $expectedReverted',
            'Save-WindowPng $hwnd $fReverted',
            "Wait-PortFeedback $hwnd 'ApachePort' '' $true",
        )
        offsets = [scenario.index(step) for step in steps]
        self.assertEqual(offsets, sorted(offsets), 'Keep cold UIA setup outside the four-second confirmation window')

    def test_occupied_draft_poll_rejects_valid_change_on_either_text_channel(self):
        pwsh = shutil.which('pwsh')
        if pwsh is None:
            self.skipTest('pwsh not available')
        source = (ROOT / 'tests/test_windows_ui.ps1').read_text(encoding='ascii')
        functions = []
        for name in ('Test-StatusStripName', 'Test-ForbiddenPortFeedback'):
            match = re.search(r'^function ' + name + r'\(.*?^}', source, re.M | re.S)
            if match is None:
                self.fail(f'Missing function: {name}')
            functions.append(match[0])
        script = "$ErrorActionPreference = 'Stop'\n" + "\n".join(functions) + """
if (!(Test-ForbiddenPortFeedback @{Name='Valid change'; NativeText=''} 'Valid change') -or
    !(Test-ForbiddenPortFeedback @{Name=''; NativeText='Valid change'} 'Valid change') -or
    (Test-ForbiddenPortFeedback @{Name='Port busy'; NativeText=''} 'Valid change')) {
    throw 'Wrong occupied draft confirmation check'
}
"""
        result = subprocess.run([pwsh, '-NoProfile', '-NonInteractive', '-Command', script],
                                capture_output=True, text=True, timeout=30)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)

    def test_strip_mismatch_diagnostic_preserves_raw_accessibility_and_hwnd_text(self):
        pwsh = shutil.which('pwsh')
        if pwsh is None:
            self.skipTest('pwsh not available')
        source = (ROOT / 'tests/test_windows_ui.ps1').read_text(encoding='ascii')
        helper = re.search(r'^function Write-StatusStripDiagnostic\(.*?^}', source, re.M | re.S)
        if helper is None:
            self.fail('Missing status strip diagnostic writer')
        script = "$ErrorActionPreference = 'Stop'\n" + helper[0] + """
Write-StatusStripDiagnostic '.' 'mismatch' @{ Hwnd = 12; Name = 'UIA: text '; NativeText = 'native: TEXT'; Error = $null } 'text' 'mismatch'
Write-StatusStripDiagnostic '.' 'unavailable' @{ Hwnd = 12; Name = $null; NativeText = 'text'; Error = 'provider failed' } 'text' 'unavailable'
"""
        with tempfile.TemporaryDirectory() as work:
            result = subprocess.run([pwsh, '-NoProfile', '-NonInteractive', '-Command', script], cwd=work,
                                    capture_output=True, text=True, timeout=30)
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
            for tag, name, native, error in (('mismatch', 'UIA: text ', 'native: TEXT', None),
                                              ('unavailable', None, 'text', 'provider failed')):
                path = pathlib.Path(work) / f'diag-{tag}' / 'status-strip.json'
                self.assertEqual(json.loads(path.read_text(encoding='utf-8-sig')),
                                 {'Reading': {'Hwnd': 12, 'Name': name, 'NativeText': native, 'Error': error},
                                  'Expected': 'text', 'Failure': tag})

    def test_port_feedback_capture_distinguishes_saved_conflict_and_empty_strip(self):
        pwsh = shutil.which('pwsh')
        if pwsh is None:
            self.skipTest('pwsh not available')
        source = (ROOT / 'tests/test_windows_ui.ps1').read_text(encoding='ascii')
        names = ('Test-StatusStripPixelCount', 'Get-PortFeedbackStatusPng', 'Get-ShortPortConflictTemplate')
        functions = []
        for name in names:
            function = re.search(r'^function ' + name + r'\(.*?^}', source, re.M | re.S)
            if function is None:
                self.fail(f'Missing function: {name}')
            functions.append(function[0])
        command = "$ErrorActionPreference = 'Stop'\n" + "\n".join(functions) + """
if (!(Test-StatusStripPixelCount 'clear' 0) -or (Test-StatusStripPixelCount 'clear' 1) -or
    (Test-StatusStripPixelCount 'clear' 1413)) { throw 'Clear strip must contain only background pixels' }
if (!(Test-StatusStripPixelCount 'amber' 8) -or (Test-StatusStripPixelCount 'amber' 7) -or
    (Test-StatusStripPixelCount 'amber' 0)) { throw 'Missing or weak amber strip must fail' }
if ((Get-PortFeedbackStatusPng 'dark-100-en' $true) -cne 'state-status-saved-conflict-dark-100-en.png' -or
    (Get-PortFeedbackStatusPng 'dark-100-en' $false) -cne 'state-status-cleared-dark-100-en.png') {
    throw 'Saved-conflict and clear snapshots must have distinct names'
}
$dir = New-Item app/settings/lang -ItemType Directory -Force
$file = Join-Path $dir.FullName 'en.ini'
$template = 'Port {0} is used by {1} (PID {2})'
Set-Content -LiteralPath $file -Value @('PortConflict=wrong', "PortConflictShort=$template")
if ((Get-ShortPortConflictTemplate '.' 'en') -cne $template) { throw 'Did not read the short template' }
foreach ($bad in @('PortConflict=wrong', "PortConflictShort=$template`nPortConflictShort=duplicate")) {
    Set-Content -LiteralPath $file -Value $bad
    $failed = $false
    try { Get-ShortPortConflictTemplate '.' 'en' } catch {
        if ($_ -notlike '*Expected one packaged short conflict template*') { throw }; $failed = $true
    }
    if (!$failed) { throw 'Accepted missing or duplicate template' }
}
"""
        with tempfile.TemporaryDirectory() as work:
            result = subprocess.run([pwsh, '-NoProfile', '-NonInteractive', '-Command', command], cwd=work,
                                    capture_output=True, text=True, timeout=30)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)

    def test_windows_upload_keeps_ui_diagnostics_after_capture_failure(self):
        workflow = (ROOT / '.github/workflows/windows.yml').read_text(encoding='ascii')
        upload = workflow_step_source(workflow, 'Upload real launcher screenshots')
        self.assertIn('if: always()', upload)
        self.assertIn('name: ui-real', upload)
        self.assertIn('ci-output/ui-real/*.png', upload)
        self.assertIn('ci-output/ui-real/diag-*/**', upload)

    def test_settings_port_border_oracle_replays_both_palettes(self):
        pwsh = shutil.which('pwsh')
        if pwsh is None:
            self.skipTest('pwsh not available')
        source = (ROOT / 'tests/test_windows_ui.ps1').read_text(encoding='ascii')
        oracle = re.search(r'^function Test-AmberPortBorder\(.*?^}', source, re.M | re.S)
        if oracle is None:
            self.fail('Missing amber border predicate')
        strip = re.search(r'^function Test-AmberStatusPixel\(.*?^}', source, re.M | re.S)
        if strip is None:
            self.fail('Missing amber strip predicate')
        command = "$ErrorActionPreference = 'Stop'\n" + oracle[0] + "\n" + strip[0] + """
if (!(Test-AmberStatusPixel 154 90 0 $false) -or !(Test-AmberStatusPixel 255 211 123 $true) -or
    (Test-AmberStatusPixel 198 40 40 $false) -or (Test-AmberStatusPixel 169 178 192 $true)) {
    throw 'Wrong status strip colours'
}
foreach ($dark in $false, $true) {
    $amber = if ($dark) { 0x9D793D } else { 0xE3A93A }
    $wrong = if ($dark) { 0x8490A1 } else { 0xB8C3D2 }
    $pixels = [int[]]::new(768)
    [array]::Fill($pixels, $wrong)
    $read = { param($x, $y) $pixels[$y * 48 + $x] }
    if (Test-AmberPortBorder $read 4 2 40 12 $dark) { throw 'Accepted grey border' }
    # Replay the 75% coverage measured on the real 100%-DPI, 1.5px field stroke.
    $blend = if ($dark) { 0x7E653A } else { 0xEABF6B }
    foreach ($x in 12..35) { $pixels[3 * 48 + $x] = $blend; $pixels[12 * 48 + $x] = $blend }
    if (!(Test-AmberPortBorder $read 4 2 40 12 $dark)) { throw 'Rejected antialiased amber border' }
    $wrongHue = if ($dark) { 0x786558 } else { 0xEABF9A }
    foreach ($x in 12..35) { $pixels[3 * 48 + $x] = $wrongHue; $pixels[12 * 48 + $x] = $wrongHue }
    if (Test-AmberPortBorder $read 4 2 40 12 $dark) { throw 'Accepted colour off the amber blend' }
    foreach ($x in 12..35) { $pixels[3 * 48 + $x] = $amber; $pixels[12 * 48 + $x] = $amber }
    if (!(Test-AmberPortBorder $read 4 2 40 12 $dark)) { throw 'Rejected solid amber border' }
    foreach ($x in 12..35) { $pixels[12 * 48 + $x] = $wrong; $pixels[7 * 48 + $x] = $amber }
    if (Test-AmberPortBorder $read 4 2 40 12 $dark) { throw 'Accepted amber fill instead of bottom border' }
}
"""
        command += "\n" + (ROOT / 'tests/settings_port_pixel_cases.ps1').read_text(encoding='ascii')
        result = subprocess.run([pwsh, '-NoProfile', '-NonInteractive', '-Command', command],
                                capture_output=True, text=True, timeout=30)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)

    def test_overview_label_pixels_reject_overlap_and_missing_text(self):
        pwsh = shutil.which('pwsh')
        if pwsh is None:
            self.skipTest('pwsh not available')
        source = (ROOT / 'tests/test_windows_ui.ps1').read_text(encoding='ascii')
        oracle = re.search(r'^function Assert-OverviewLabelPixels\(.*?^}', source, re.M | re.S)
        self.assertIsNotNone(oracle)
        command = "$ErrorActionPreference = 'Stop'\n" + oracle[0] + """
foreach ($palette in @(@(0x262A32, 0xA9B2C0, 0x30353F), @(0xF1F4F8, 0x5B6577, 0xFFFFFF))) {
    $page, $text, $tile = $palette
    $pixels = [int[]]::new(240)
    [array]::Fill($pixels, $page)
    $read = { param($x, $y) $pixels[$y * 20 + $x] }
    foreach ($x in 3..9) { $pixels[4 * 20 + $x] = $text }
    foreach ($x in 0..19) { $pixels[9 * 20 + $x] = $tile } # Below the label.
    Assert-OverviewLabelPixels $read 0 2 20 7 $text @($tile)

    foreach ($x in 2..17) { $pixels[8 * 20 + $x] = $tile } # One row intrudes; text remains.
    $threw = $false
    try { Assert-OverviewLabelPixels $read 0 2 20 7 $text @($tile) }
    catch { if ($_ -notlike '*overlaps the Quick actions label*') { throw }; $threw = $true }
    if (!$threw) { throw 'Accepted tile overlapping a legible label' }

    foreach ($x in 0..19) { $pixels[8 * 20 + $x] = $page; $pixels[4 * 20 + $x] = $page }
    $threw = $false
    try { Assert-OverviewLabelPixels $read 0 2 20 7 $text @($tile) }
    catch { if ($_ -notlike '*label missing*') { throw }; $threw = $true }
    if (!$threw) { throw 'Accepted missing label' }
}
"""
        result = subprocess.run([pwsh, '-NoProfile', '-NonInteractive', '-Command', command],
                                capture_output=True, text=True, timeout=30)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)

    def test_real_window_inventory_includes_language_dropdowns_and_rail_tone_check(self):
        pwsh = shutil.which('pwsh')
        if pwsh is None:
            self.skipTest('pwsh not available')
        with tempfile.TemporaryDirectory() as temp:
            ps_driver = (
                r"$ErrorActionPreference = 'Stop'; "
                r"$tokens = $errors = $null; "
                r"$ast = [System.Management.Automation.Language.Parser]::ParseFile('./tests/test_windows_ui.ps1', [ref]$tokens, [ref]$errors); "
                r"if ($errors) { throw ($errors | Out-String) }; "
                r"$text = [IO.File]::ReadAllText('./tests/test_windows_ui.ps1'); "
                r"$m = [regex]::Match($text, '(?ms)^# Shared scenario matrix;.*?^function Assert-RealWindowPngInventory.*?^\}'); "
                r"if (!$m.Success) { throw 'Inventory block not found' }; "
                r". ([scriptblock]::Create($m.Value)); "
                r"foreach ($fnName in @('Test-RailIconTonePixel', 'Get-RailStatusIconRects', 'Test-RailSampleStable')) { "
                r"  $fn = $ast.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq $fnName }, $true); "
                r"  if ($null -eq $fn) { throw ('Missing ' + $fnName) }; "
                r"  . ([scriptblock]::Create($fn.Extent.Text)); "
                r"}; "
                r"$expected = @(Get-ExpectedRealWindowPngs); "
                r"$langDrops = @($expected | Where-Object { $_ -like 'dropdown-lang-*' }); "
                r"if ($langDrops.Count -ne 8) { throw ('Expected 8 language dropdown PNGs, got ' + $langDrops.Count) }; "
                r"$restartOvers = @($expected | Where-Object { $_ -like 'overview-restart-*' }); "
                r"if ($restartOvers.Count -ne 8) { throw ('Expected 8 overview-restart PNGs, got ' + $restartOvers.Count) }; "
                r"$cleared = @($expected | Where-Object { $_ -like 'overview-after-conflict-cleared-*' }); "
                r"$shouldBe = @($themes | ForEach-Object { 'overview-after-conflict-cleared-' + $_ + '-' + $dualConflictDpi + '.png' }); "
                r"if (Compare-Object $shouldBe $cleared) { throw 'Unexpected cleared Overview PNG names' }; "
                r"$busy = @($expected | Where-Object { $_ -like 'settings-port-busy-*' }); "
                r"$shouldBe = @($themes | ForEach-Object { 'settings-port-busy-' + $_ + '-' + $livePortDpi + '.png' }); "
                r"if (Compare-Object $shouldBe $busy) { throw 'Unexpected live port PNG names' }; "
                r"$confirm = @($expected | Where-Object { $_ -like 'settings-port-confirm-*' }); "
                r"$shouldBe = @($themes | ForEach-Object { 'settings-port-confirm-' + $_ + '-' + $livePortDpi + '.png' }); "
                r"if (Compare-Object $shouldBe $confirm) { throw 'Unexpected port confirm PNG names' }; "
                r"$feedback = @($expected | Where-Object { $_ -match '^state-status-(saved-conflict|cleared)-' }); "
                r"$shouldBe = @(foreach ($theme in $themes) { foreach ($kind in 'saved-conflict','cleared') { "
                r"  'state-status-' + $kind + '-' + $theme + '-' + $livePortDpi + '-' + $livePortLanguage + '.png' } }); "
                r"if (Compare-Object $shouldBe $feedback) { throw 'Unexpected saved-conflict or clear PNG names' }; "
                f"$dir = '{temp}'; "
                r"foreach ($name in $expected) { [IO.File]::WriteAllBytes((Join-Path $dir $name), [byte[]]@(1)) }; "
                r"Assert-RealWindowPngInventory $dir; "
                r"Remove-Item (Join-Path $dir 'dropdown-lang-dark-150-cs.png') -Force; "
                r"$threw = $false; try { Assert-RealWindowPngInventory $dir } catch { $threw = $true }; "
                r"if (!$threw) { throw 'Inventory should fail when a language dropdown PNG is missing' }; "
                r"[IO.File]::WriteAllBytes((Join-Path $dir 'dropdown-lang-dark-150-cs.png'), [byte[]]@(1)); "
                r"Remove-Item (Join-Path $dir 'overview-restart-dark-150-cs.png') -Force; "
                r"$threw = $false; try { Assert-RealWindowPngInventory $dir } catch { $threw = $true }; "
                r"if (!$threw) { throw 'Inventory should fail when an overview-restart PNG is missing' }; "
                r"foreach ($rgb in @(@(56,183,98), @(60,203,106), @(86,210,126), @(81,209,122))) { "
                r"  if (!(Test-RailIconTonePixel $rgb[0] $rgb[1] $rgb[2] 'green')) { throw ('Expected green for ' + ($rgb -join ',')) }; "
                r"  if (Test-RailIconTonePixel $rgb[0] $rgb[1] $rgb[2] 'red') { throw ('Unexpected red for ' + ($rgb -join ',')) }; "
                r"}; "
                r"foreach ($rgb in @(@(214,64,65), @(239,68,68), @(241,93,93))) { "
                r"  if (!(Test-RailIconTonePixel $rgb[0] $rgb[1] $rgb[2] 'red')) { throw ('Expected red for ' + ($rgb -join ',')) }; "
                r"  if (Test-RailIconTonePixel $rgb[0] $rgb[1] $rgb[2] 'green') { throw ('Unexpected green for ' + ($rgb -join ',')) }; "
                r"}; "
                r"foreach ($rgb in @(@(245,168,0), @(249,203,102), @(160,116,18))) { "
                r"  if (!(Test-RailIconTonePixel $rgb[0] $rgb[1] $rgb[2] 'amber')) { throw ('Expected amber for ' + ($rgb -join ',')) }; "
                r"  if ((Test-RailIconTonePixel $rgb[0] $rgb[1] $rgb[2] 'red') -or (Test-RailIconTonePixel $rgb[0] $rgb[1] $rgb[2] 'green')) { throw ('Unexpected red/green for amber ' + ($rgb -join ',')) }; "
                r"}; "
                r"foreach ($rgb in @(@(33,37,44), @(255,255,255), @(169,178,192), @(107,114,128), @(245,168,0), @(56,189,248))) { "
                r"  if ((Test-RailIconTonePixel $rgb[0] $rgb[1] $rgb[2] 'green') -or (Test-RailIconTonePixel $rgb[0] $rgb[1] $rgb[2] 'red')) { throw ('Unexpected tone match for ' + ($rgb -join ',')) }; "
                r"}; "
                r"foreach ($rgb in @(@(33,37,44), @(255,255,255), @(169,178,192), @(107,114,128), @(239,68,68), @(60,203,106), @(56,189,248))) { "
                r"  if (Test-RailIconTonePixel $rgb[0] $rgb[1] $rgb[2] 'amber') { throw ('Unexpected amber match for ' + ($rgb -join ',')) }; "
                r"}; "
                r"foreach ($scale in @(1.0, 1.25, 1.5, 2.0)) { "
                r"  foreach ($extraH in @(0, 28)) { "
                r"    $ch = [int][Math]::Round((289 + $extraH) * $scale); "
                r"    $r = Get-RailStatusIconRects 8 31 $ch $scale; "
                r"    $railW = [int][Math]::Round(48 * $scale); "
                r"    $iconSz = [int][Math]::Round(16 * $scale); "
                r"    $iconGap = [int][Math]::Round(7 * $scale); "
                r"    $bottomPad = [int][Math]::Round(9 * $scale); "
                r"    $dbY = $ch - $bottomPad - $iconSz; $apY = $dbY - $iconGap - $iconSz; "
                r"    $ix = [int][Math]::Floor(($railW - 1 - $iconSz) / 2); "
                r"    if ($r.Apache.Left -gt (8 + $ix) -or $r.Apache.Right -lt (8 + $ix + $iconSz)) { throw ('Apache X rect miss at scale ' + $scale) }; "
                r"    if ($r.Apache.Top -gt (31 + $apY) -or $r.Apache.Bottom -lt (31 + $apY + $iconSz)) { throw ('Apache Y rect miss at scale ' + $scale + ' extra ' + $extraH) }; "
                r"    if ($r.Db.Top -gt (31 + $dbY) -or $r.Db.Bottom -lt (31 + $dbY + $iconSz)) { throw ('Db Y rect miss at scale ' + $scale + ' extra ' + $extraH) }; "
                r"    if ($r.Apache.Bottom -ge $r.Db.Top) { throw ('Apache and Db rects overlap at scale ' + $scale) }; "
                r"  } "
                r"}; "
                r"if (Test-RailSampleStable $null @{ Apache = 47; Db = 86 } 8) { throw 'Null previous must not be stable' }; "
                r"if (Test-RailSampleStable @{ Apache = 0; Db = 86 } @{ Apache = 0; Db = 86 } 8) { throw 'Zero apache must not be stable' }; "
                r"if (Test-RailSampleStable @{ Apache = 0; Db = 86 } @{ Apache = 47; Db = 86 } 8) { throw 'Changing sample must not be stable' }; "
                r"if (!(Test-RailSampleStable @{ Apache = 47; Db = 86 } @{ Apache = 47; Db = 86 } 8)) { throw 'Two identical valid samples must be stable' }; "
                r"Write-Host 'PASS: inventory and rail icon tone checks'"
            )
            result = subprocess.run(
                [pwsh, '-NoProfile', '-NonInteractive', '-Command', ps_driver],
                cwd=ROOT, capture_output=True, text=True, timeout=60,
            )
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
            self.assertIn('PASS: inventory and rail icon tone checks', result.stdout)

    def test_about_logo_face_check_accepts_midtone_light_and_rejects_dark_and_overly_light(self):
        pwsh = shutil.which('pwsh')
        if pwsh is None:
            self.skipTest('pwsh not available')
        ps_driver = (
            r"$ErrorActionPreference = 'Stop'; "
            r"$tokens = $errors = $null; "
            r"$ast = [System.Management.Automation.Language.Parser]::ParseFile('./tests/test_windows_ui.ps1', [ref]$tokens, [ref]$errors); "
            r"if ($errors) { throw ($errors | Out-String) }; "
            r"foreach ($name in @('Get-RelativeLuminance', 'Assert-AboutLogoFace')) { "
            r"  $fn = $ast.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq $name }, $true); "
            r"  if ($null -eq $fn) { throw ('Missing function ' + $name) }; "
            r"  . ([scriptblock]::Create($fn.Extent.Text)); "
            r"}; "
            r"Assert-AboutLogoFace 23 34 60 $true 'dark-mid.png'; "
            r"Assert-AboutLogoFace 32 34 66 $true 'dark-62.png'; "
            r"Assert-AboutLogoFace 74 88 120 $false 'light-mid.png'; "
            r"Assert-AboutLogoFace 72 86 118 $false 'light-near-mid.png'; "
            r"foreach ($bad in @(@(67,80,112,$false,'old-435070'), @(72,88,133,$false,'different-blue'), @(23,34,60,$false,'dark-mid-in-light'), @(32,34,66,$false,'dark-62-in-light'), @(99,105,148,$false,'too-light-desaturated'), @(165,177,230,$false,'too-light-pastel'), @(52,67,101,$true,'light-mid-in-dark'), @(52,57,94,$true,'light-62-in-dark'))) { "
            r"  $threw = $false; "
            r"  try { Assert-AboutLogoFace $bad[0] $bad[1] $bad[2] $bad[3] $bad[4] } catch { $threw = $true }; "
            r"  if (!$threw) { throw ('Expected rejection for ' + $bad[4]) }; "
            r"}; "
            r"Write-Host 'PASS: about logo face luminance check'"
        )
        result = subprocess.run(
            [pwsh, '-NoProfile', '-NonInteractive', '-Command', ps_driver],
            cwd=ROOT, capture_output=True, text=True, timeout=30,
        )
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertIn('PASS: about logo face luminance check', result.stdout)

    def test_minimize_states_distinguish_taskbar_tray_and_restore(self):
        pwsh = shutil.which('pwsh')
        if pwsh is None:
            self.skipTest('pwsh not available')
        script = r"""
$ErrorActionPreference = 'Stop'
$tokens = $errors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile('./tests/test_windows_ui.ps1', [ref]$tokens, [ref]$errors)
if ($errors) { throw ($errors | Out-String) }
$fn = $ast.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Test-MinimizeWindowState' }, $true)
. ([scriptblock]::Create($fn.Extent.Text))
foreach ($state in @(@('tray',$false,$false,$false), @('taskbar',$true,$true,$false), @('restored',$true,$false,$false))) {
    if (!(Test-MinimizeWindowState @state)) { throw "Expected valid state: $state" }
}
foreach ($state in @(@('tray',$true,$true,$false), @('taskbar',$false,$true,$false), @('taskbar',$true,$true,$true), @('restored',$true,$true,$false))) {
    if (Test-MinimizeWindowState @state) { throw "Mutant accepted: $state" }
}
Write-Host 'PASS: minimize window-state oracle'
"""
        result = subprocess.run([pwsh, '-NoProfile', '-NonInteractive', '-Command', script],
                                cwd=ROOT, capture_output=True, text=True, timeout=30)
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertIn('PASS: minimize window-state oracle', result.stdout)

    def test_transient_message_band_anchors_bottom_with_10px_margin_and_clamps_tight(self):
        pwsh = shutil.which('pwsh')
        if pwsh is None:
            self.skipTest('pwsh not available')
        ps_driver = (
            r"$ErrorActionPreference = 'Stop'; "
            r"$tokens = $errors = $null; "
            r"$ast = [System.Management.Automation.Language.Parser]::ParseFile('./tests/test_windows_ui.ps1', [ref]$tokens, [ref]$errors); "
            r"if ($errors) { throw ($errors | Out-String) }; "
            r"$fn = $ast.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Get-TransientMessageBand' }, $true); "
            r"if ($null -eq $fn) { throw 'Missing Get-TransientMessageBand' }; "
            r". ([scriptblock]::Create($fn.Extent.Text)); "
            r"$cases = @(@(289,1.0,0,262,279,289,10), @(317,1.0,28,262,279,289,10), "
            r"  @(434,1.5,0,393,419,434,15), @(476,1.5,28,393,419,434,15), "
            r"  @(578,2.0,0,524,558,578,20), @(634,2.0,28,524,558,578,20)); "
            r"foreach ($c in $cases) { "
            r"  $b = Get-TransientMessageBand $c[0] $c[1] $c[2]; "
            r"  if ($b.Top -ne $c[3] -or $b.Bottom -ne $c[4] -or $b.StripBottom -ne $c[5] -or $b.BottomMarginPx -ne $c[6]) { "
            r"    throw ('Unexpected bottom band at scale ' + $c[1] + ': ' + $b.Top + '..' + $b.Bottom + ' (margin ' + $b.BottomMarginPx + ')') }; "
            r"}; "
            r"$tight = Get-TransientMessageBand 20 1.0 0; "
            r"if ($tight.Top -ne 0 -or $tight.Bottom -ne 10 -or $tight.BottomMarginPx -ne 10) { "
            r"  throw ('Expected tight clamp 0..10 (margin 10), got ' + $tight.Top + '..' + $tight.Bottom) }; "
            r"Write-Host 'PASS: transient message bottom-anchored band check'"
        )
        result = subprocess.run(
            [pwsh, '-NoProfile', '-NonInteractive', '-Command', ps_driver],
            cwd=ROOT, capture_output=True, text=True, timeout=30,
        )
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertIn('PASS: transient message bottom-anchored band check', result.stdout)

    def test_mariadb_restart_log_check_and_altroot_probe(self):
        ui_script = (ROOT / 'tests/test_windows_ui.ps1').read_text(encoding='utf-8')
        self.assertTrue(ui_script.isascii(), 'tests/test_windows_ui.ps1 must stay pure ASCII')
        self.assertIn("Join-Path $folder 'root/probe-db-default.php'", ui_script)
        self.assertIn("Join-Path $altRoot 'probe-db-default.php'", ui_script)
        pwsh = shutil.which('pwsh')
        if pwsh is None:
            self.skipTest('pwsh not available')
        ps_driver = (
            r"$ErrorActionPreference = 'Stop'; "
            r"$tokens = $errors = $null; "
            r"$ast = [System.Management.Automation.Language.Parser]::ParseFile('./tests/test_windows_ui.ps1', [ref]$tokens, [ref]$errors); "
            r"if ($errors) { throw ($errors | Out-String) }; "
            r"$fn = $ast.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Assert-MariaDbRestartLog' }, $true); "
            r"if ($null -eq $fn) { throw 'Missing Assert-MariaDbRestartLog' }; "
            r". ([scriptblock]::Create($fn.Extent.Text)); "
            r"function Assert-Throws([scriptblock]$Body, [string]$Pattern) { "
            r"  $threw = $false; "
            r"  try { & $Body } catch { $threw = $true; if ($_.Exception.Message -notmatch $Pattern) { throw ('Unexpected error: ' + $_.Exception.Message) } }; "
            r"  if (!$threw) { throw ('Expected failure matching: ' + $Pattern) }; "
            r"}; "
            r"$before = @("
            r"  '2026-12-07 11:58:35 +00:00 Apache: started PID 3316, port 64323',"
            r"  '2026-12-07 11:58:35 +00:00 MariaDB: started PID 1248, port 64324',"
            r"  '2026-12-07 11:58:37 +00:00 MariaDB: stopped gracefully',"
            r"  '2026-12-07 11:58:37 +00:00 MariaDB: started PID 4500, port 64326',"
            r"  '2026-12-07 11:58:37 +00:00 MariaDB: ready on 127.0.0.1:64326',"
            r"  '2026-12-07 11:58:48 +00:00 Apache: started PID 7596, port 64325',"
            r"  '2026-12-07 11:58:48 +00:00 Apache: ready on 127.0.0.1:64325'"
            r"); "
            r"$goodDelta = @("
            r"  '2026-12-07 11:58:48 +00:00 MariaDB: restarting',"
            r"  '2026-12-07 11:58:48 +00:00 MariaDB: stopped gracefully',"
            r"  '2026-12-07 11:58:49 +00:00 MariaDB: started PID 2556, port 64326',"
            r"  '2026-12-07 11:58:49 +00:00 MariaDB: ready on 127.0.0.1:64326'"
            r"); "
            r"$info = Assert-MariaDbRestartLog $before ($before + $goodDelta) 64326; "
            r"if ($info.ApachePid -ne '7596' -or $info.OldMariaDbPid -ne '4500' -or $info.NewMariaDbPid -ne '2556') { throw 'Unexpected PID summary' }; "
            r"Assert-Throws { Assert-MariaDbRestartLog $before $before 64326 } 'did not record any new lines'; "
            r"Assert-Throws { Assert-MariaDbRestartLog $before ($before + $goodDelta + @('2026-12-07 11:58:49 +00:00 Apache: signaled ap7596_restart')) 64326 } 'unexpectedly touched Apache'; "
            r"Assert-Throws { Assert-MariaDbRestartLog $before ($before + $goodDelta + @('2026-12-07 11:58:49 +00:00 Apache: started PID 9999, port 64325')) 64326 } 'changed Apache PID'; "
            r"$samePid = @($goodDelta[0], $goodDelta[1], '2026-12-07 11:58:49 +00:00 MariaDB: started PID 4500, port 64326', $goodDelta[3]); "
            r"Assert-Throws { Assert-MariaDbRestartLog $before ($before + $samePid) 64326 } 'PID did not change'; "
            r"$noGraceful = @($goodDelta[0], $goodDelta[2], $goodDelta[3]); "
            r"Assert-Throws { Assert-MariaDbRestartLog $before ($before + $noGraceful) 64326 } 'graceful stop'; "
            r"$noReady = @($goodDelta[0], $goodDelta[1], $goodDelta[2]); "
            r"Assert-Throws { Assert-MariaDbRestartLog $before ($before + $noReady) 64326 } 'did not log ready'; "
            r"$wrongPort = @($goodDelta[0], $goodDelta[1], '2026-12-07 11:58:49 +00:00 MariaDB: started PID 2556, port 64324', $goodDelta[3]); "
            r"Assert-Throws { Assert-MariaDbRestartLog $before ($before + $wrongPort) 64326 } 'instead of 64326'; "
            r"Write-Host 'PASS: MariaDB restart log check'"
        )
        result = subprocess.run(
            [pwsh, '-NoProfile', '-NonInteractive', '-Command', ps_driver],
            cwd=ROOT, capture_output=True, text=True, timeout=30,
        )
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertIn('PASS: MariaDB restart log check', result.stdout)

    def test_fixed_client_width_clamps_only_above_os_tracking_limit(self):
        ui_script = (ROOT / 'tests/test_windows_ui.ps1').read_text(encoding='utf-8')
        self.assertTrue(ui_script.isascii(), 'tests/test_windows_ui.ps1 must stay pure ASCII')
        self.assertIn('Assert-FixedClientSize $client.Right $client.Bottom $frameWidth $expectedW $expectedH $TestDpi $trackWidth $workWidth', ui_script)
        self.assertNotIn('$expectedW + $frameWidth -gt $workWidth', ui_script)
        pwsh = shutil.which('pwsh')
        if pwsh is None:
            self.skipTest('pwsh not available')
        ps_driver = (
            r"$ErrorActionPreference = 'Stop'; "
            r"$tokens = $errors = $null; "
            r"$ast = [System.Management.Automation.Language.Parser]::ParseFile('./tests/test_windows_ui.ps1', [ref]$tokens, [ref]$errors); "
            r"if ($errors) { throw ($errors | Out-String) }; "
            r"foreach ($name in @('Get-ExpectedFixedClientWidth', 'Assert-FixedClientSize')) { "
            r"  $fn = $ast.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq $name }, $true); "
            r"  if ($null -eq $fn) { throw ('Missing function ' + $name) }; "
            r"  . ([scriptblock]::Create($fn.Extent.Text)); "
            r"}; "
            r"function Assert-Throws([scriptblock]$Body, [string]$Pattern) { "
            r"  $threw = $false; "
            r"  try { & $Body 6>$null } catch { $threw = $true; if ($_.Exception.Message -notmatch $Pattern) { throw ('Unexpected error: ' + $_.Exception.Message) } }; "
            r"  if (!$threw) { throw ('Expected failure matching: ' + $Pattern) }; "
            r"}; "
            # Case 1: 200% model 1014, frame 16 -> model outer 1030 <= tracking 1044 (even though > work area 1024) -> exact 1014, no clamp log.
            r"$fit = Get-ExpectedFixedClientWidth 1014 16 1044; "
            r"if ($fit.Width -ne 1014 -or $fit.Clamped -or $fit.ModelOuter -ne 1030) { throw ('Unexpected fit result: ' + ($fit | ConvertTo-Json -Compress)) }; "
            r"$fitLog = @(Assert-FixedClientSize 1014 578 16 1014 578 200 1044 1024 6>&1 | ForEach-Object { $_.ToString() }); "
            r"if ($fitLog.Count -ne 0) { throw ('Unexpected clamp log when model fits: ' + ($fitLog -join '; ')) }; "
            r"$fitNoticeLog = @(Assert-FixedClientSize 1014 634 16 1014 634 200 1044 1024 6>&1 | ForEach-Object { $_.ToString() }); "
            r"if ($fitNoticeLog.Count -ne 0) { throw ('Unexpected clamp log for NoticeBar when model fits: ' + ($fitNoticeLog -join '; ')) }; "
            # Boundary: model 1028 + frame 16 = 1044 == tracking 1044 -> exact 1028, not clamped.
            r"$edge = Get-ExpectedFixedClientWidth 1028 16 1044; "
            r"if ($edge.Width -ne 1028 -or $edge.Clamped -or $edge.ModelOuter -ne 1044) { throw ('Unexpected boundary result: ' + ($edge | ConvertTo-Json -Compress)) }; "
            r"$edgeLog = @(Assert-FixedClientSize 1028 578 16 1028 578 200 1044 1024 6>&1 | ForEach-Object { $_.ToString() }); "
            r"if ($edgeLog.Count -ne 0) { throw ('Unexpected clamp log at exact tracking boundary: ' + ($edgeLog -join '; ')) }; "
            # Case 2: model 1040, frame 16 -> model outer 1056 > tracking 1044 -> expect 1028, logs clamp.
            r"$clamped = Get-ExpectedFixedClientWidth 1040 16 1044; "
            r"if ($clamped.Width -ne 1028 -or !$clamped.Clamped -or $clamped.ModelOuter -ne 1056) { throw ('Unexpected clamped result: ' + ($clamped | ConvertTo-Json -Compress)) }; "
            r"$clampLog = @(Assert-FixedClientSize 1028 578 16 1040 578 200 1044 1024 6>&1 | ForEach-Object { $_.ToString() }); "
            r"if (($clampLog -join ' ') -notmatch 'clamped by runner screen: 1040 -> 1028 px') { throw ('Missing clamp log: ' + ($clampLog -join '; ')) }; "
            # Mutants when model fits (1014): any width or height deviation MUST fail.
            r"Assert-Throws { Assert-FixedClientSize 1008 578 16 1014 578 200 1044 1024 } 'Expected fixed client 1014x578, got 1008x578'; "
            r"Assert-Throws { Assert-FixedClientSize 1013 578 16 1014 578 200 1044 1024 } 'Expected fixed client 1014x578, got 1013x578'; "
            r"Assert-Throws { Assert-FixedClientSize 1015 578 16 1014 578 200 1044 1024 } 'Expected fixed client 1014x578, got 1015x578'; "
            r"Assert-Throws { Assert-FixedClientSize 1014 577 16 1014 578 200 1044 1024 } 'Expected fixed client 1014x578, got 1014x577'; "
            r"Assert-Throws { Assert-FixedClientSize 1014 633 16 1014 634 200 1044 1024 } 'Expected fixed client 1014x634, got 1014x633'; "
            # Mutants when model is clamped (1040 -> 1028): wrong width or wrong height MUST fail.
            r"Assert-Throws { Assert-FixedClientSize 1008 578 16 1040 578 200 1044 1024 } 'Expected fixed client 1028x578, got 1008x578'; "
            r"Assert-Throws { Assert-FixedClientSize 1027 578 16 1040 578 200 1044 1024 } 'Expected fixed client 1028x578, got 1027x578'; "
            r"Assert-Throws { Assert-FixedClientSize 1029 578 16 1040 578 200 1044 1024 } 'Expected fixed client 1028x578, got 1029x578'; "
            r"Assert-Throws { Assert-FixedClientSize 1040 578 16 1040 578 200 1044 1024 } 'Expected fixed client 1028x578, got 1040x578'; "
            r"Assert-Throws { Assert-FixedClientSize 1028 577 16 1040 578 200 1044 1024 } 'Expected fixed client 1028x578, got 1028x577'; "
            r"Assert-Throws { Get-ExpectedFixedClientWidth 1014 -1 1044 } 'Invalid negative non-client frame width'; "
            r"Write-Host 'PASS: fixed client width tracking-limit clamp check'"
        )
        result = subprocess.run(
            [pwsh, '-NoProfile', '-NonInteractive', '-Command', ps_driver],
            cwd=ROOT, capture_output=True, text=True, timeout=30,
        )
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertIn('PASS: fixed client width tracking-limit clamp check', result.stdout)

    def test_windows_scripts_read_ini_with_shared_readwrite_delete(self):
        for name in ('test_windows_ui.ps1', 'test_windows.ps1', 'test_windows_smoke.ps1'):
            text = (ROOT / 'tests' / name).read_text(encoding='utf-8')
            self.assertTrue(text.isascii(), f'tests/{name} must stay pure ASCII')
            for line in text.splitlines():
                if re.search(r'(Select-String|Get-Content|ReadAllText|ReadAllLines|ReadLines).*\$(ini|currentIni|matrixIni|stateIni)\b', line):
                    self.fail(f'Direct non-shared INI read in tests/{name}: {line.strip()}')
                if re.search(r'(Select-String|Get-Content|ReadAllText|ReadAllLines|ReadLines).*simplewamp\.ini', line):
                    self.fail(f'Direct non-shared simplewamp.ini read in tests/{name}: {line.strip()}')
        pwsh = shutil.which('pwsh')
        if pwsh is None:
            self.skipTest('pwsh not available')
        ps_driver = (
            r"$ErrorActionPreference = 'Stop'; "
            r"foreach ($script in @('./tests/test_windows_ui.ps1', './tests/test_windows.ps1')) { "
            r"  $tokens = $errors = $null; "
            r"  $ast = [System.Management.Automation.Language.Parser]::ParseFile($script, [ref]$tokens, [ref]$errors); "
            r"  if ($errors) { throw ($errors | Out-String) }; "
            r"  $fn = $ast.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Read-IniShared' }, $true); "
            r"  if ($null -eq $fn) { throw ('Missing Read-IniShared in ' + $script) }; "
            r"  if ($fn.Extent.Text -notmatch 'FileShare]::ReadWrite.*FileShare]::Delete') { throw ('Read-IniShared missing ReadWrite|Delete in ' + $script) }; "
            r"  . ([scriptblock]::Create($fn.Extent.Text)); "
            r"  if ($script -like '*test_windows_ui.ps1') { "
            r"    $tfn = $ast.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Test-IniPatternShared' }, $true); "
            r"    if ($null -eq $tfn) { throw 'Missing Test-IniPatternShared' }; "
            r"    . ([scriptblock]::Create($tfn.Extent.Text)); "
            r"  }; "
            r"}; "
            r"$tmp = [IO.Path]::GetTempFileName(); "
            r"try { "
            r"  [IO.File]::WriteAllText($tmp, ('[servers]' + [char]13 + [char]10 + 'apache_port=8080' + [char]13 + [char]10 + '[launcher]' + [char]10 + 'language=cs' + [char]10)); "
            r"  $rw = [IO.File]::Open($tmp, [IO.FileMode]::Open, [IO.FileAccess]::ReadWrite, ([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete)); "
            r"  try { "
            r"    $txt = Read-IniShared $tmp; "
            r"    if ($txt -notmatch 'language=cs') { throw 'Read-IniShared missed content' }; "
            r"    if (!(Test-IniPatternShared $tmp '^apache_port=8080$')) { throw 'Test-IniPatternShared missed CRLF match' }; "
            r"    if (!(Test-IniPatternShared $tmp '^language=cs$')) { throw 'Test-IniPatternShared missed LF match' }; "
            r"    if (Test-IniPatternShared $tmp '^language=en$') { throw 'Test-IniPatternShared false positive' }; "
            r"  } finally { $rw.Dispose() }; "
            r"  if (Test-IniPatternShared ($tmp + '.missing') '^language=cs$') { throw 'Missing file must return false' }; "
            r"} finally { if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Force } }; "
            r"Write-Host 'PASS: shared INI readers verified'"
        )
        result = subprocess.run(
            [pwsh, '-NoProfile', '-NonInteractive', '-Command', ps_driver],
            cwd=ROOT, capture_output=True, text=True, timeout=30,
        )
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertIn('PASS: shared INI readers verified', result.stdout)


class WindowsRootHardeningTests(unittest.TestCase):
    def run_hardening(self, invalid_label=None, invalid_result=None):
        def client(args, **kwargs):
            sql = kwargs.get('input') or ''
            if 'FROM mysql.user' in sql and 'CONCAT' in sql:
                output = "'mariadb.sys'@'localhost'\n'root'@'localhost'\n''@'local host'\n"
            elif 'SELECT VERSION()' in sql:
                output = '11.4.14-MariaDB\troot@127.0.0.1\n'
            else:
                output = ''
            if '--skip-password' in args:
                label = 'empty password'
            elif '--password=' + build.ROOT_PASSWORD not in args:
                label = 'wrong password'
            else:
                return subprocess.CompletedProcess(args, 0, output, '')
            code, error = invalid_result if label == invalid_label and invalid_result is not None else (1, 'ERROR 1045 (28000): denied')
            return subprocess.CompletedProcess(args, code, output, error)

        with patch.object(build.subprocess, 'run', side_effect=client) as run, \
             contextlib.redirect_stdout(io.StringIO()) as log:
            if invalid_label is None:
                build.harden_windows_root('mariadb bin', 33407, 'CREATE DATABASE phpmyadmin;')
            else:
                with self.assertRaisesRegex(SystemExit, f'{invalid_label}.*expected access denied'):
                    build.harden_windows_root('mariadb bin', 33407, 'CREATE DATABASE phpmyadmin;')
        return run.call_args_list, log.getvalue()

    def test_build_verifies_both_rejections_after_replacing_root_accounts(self):
        calls, log = self.run_hardening()
        sql_index, sql = next((i, c.kwargs['input']) for i, c in enumerate(calls)
                              if 'FLUSH PRIVILEGES;' in c.kwargs.get('input', ''))
        self.assertIn("DROP USER ''@'local host';", sql)
        self.assertIn("DROP USER 'root'@'localhost';", sql)
        self.assertNotIn("DROP USER 'mariadb.sys'@'localhost';", sql)
        for host in ('localhost', '127.0.0.1', '::1'):
            self.assertIn(f"CREATE USER 'root'@'{host}' IDENTIFIED VIA mysql_native_password", sql)
            self.assertIn(f"GRANT ALL PRIVILEGES ON *.* TO 'root'@'{host}' WITH GRANT OPTION;", sql)
        self.assertIn("DELETE FROM mysql.db WHERE Host='' AND User='PUBLIC';", sql)
        self.assertIn("DELETE FROM mysql.global_priv WHERE Host='' AND User='PUBLIC';", sql)
        self.assertIn('DROP DATABASE IF EXISTS test;', sql)
        self.assertTrue(any('CREATE DATABASE phpmyadmin;' in (c.kwargs.get('input') or '') for c in calls[sql_index + 1:]))
        self.assertIn('diagnostic', log)
        self.assertNotIn(build.ROOT_PASSWORD, log)
        for credential in ('--skip-password', '--password=incorrect-ci-test-password'):
            self.assertEqual(len([c for c in calls[:sql_index] if credential in c.args[0]]), 1)
            self.assertEqual(len([c for c in calls[sql_index:] if credential in c.args[0]]), 1)
        admin = calls[-1].args[0]
        self.assertEqual(os.path.basename(admin[0]), 'mariadb-admin.exe')
        self.assertEqual(admin[-1], 'shutdown')
        self.assertIn('--protocol=TCP', admin)
        self.assertIn('--port=33407', admin)

    def test_build_does_not_accept_success_or_transport_error_as_authentication_rejection(self):
        for label in ('wrong password', 'empty password'):
            for result in ((0, ''), (1, "ERROR 2003 (HY000): Can't connect")):
                with self.subTest(label=label, result=result):
                    calls, _ = self.run_hardening(label, result)
                    self.assertFalse(any('shutdown' in call.args[0] for call in calls))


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
                        'share/english/errmsg.sys': 'messages', 'share/czech/errmsg.sys': 'messages', 'share/charsets/Index.xml': '<charsets/>'},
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

    def run_offline_packaging(self, temp, *args, validate_exe=False):
        cache = temp / '.cache'
        cache.mkdir()
        sources = self.fake_sources(cache)
        argv = ['build.py', '--build-commit', '012ab34', *map(str, args),
                '--cache', str(cache), '--out', str(temp)]

        def fake_vc_runtime(_installer, dest):
            pathlib.Path(dest).mkdir()
            for dll in build.VC_DLLS:
                (pathlib.Path(dest) / dll).write_bytes((cache / 'vcredist.exe').read_bytes())
            return (14, 52, 0, 0)

        def fake_linux_db(_linux, _components, datadir, _work):
            pathlib.Path(datadir, 'mysql').mkdir(parents=True)
            return 'fixture DB'

        def fake_windows_db(components, datadir, _cache):
            self.assertTrue(pathlib.Path(components, 'mysql/bin/mariadbd.exe').is_file())
            return fake_linux_db(None, components, datadir, None)

        # Only upstream resolution, VC extraction and DB bootstrap are replaced;
        # downloading from cache, extraction, staging and ZIP creation are real.
        # Several pre-existing bare reads in the build script emit CPython ResourceWarnings.
        validation = contextlib.nullcontext() if validate_exe else patch.multiple(
            build, assert_launcher_version=unittest.mock.DEFAULT, assert_launcher_details=unittest.mock.DEFAULT)
        with validation, warnings.catch_warnings(action='ignore', category=ResourceWarning), \
             patch.object(sys, 'argv', argv), contextlib.redirect_stdout(io.StringIO()), \
             patch.object(build, 'resolve_sources', return_value=sources), \
             patch.object(build, 'fetch', side_effect=AssertionError('Network is forbidden')), \
             patch.object(build, 'extract_vc_runtime', side_effect=fake_vc_runtime), \
             patch.object(build, 'init_datadir', side_effect=fake_linux_db) as init_linux, \
             patch.object(build, 'init_datadir_windows', side_effect=fake_windows_db) as init_windows, \
             patch.object(build, 'validate_package_layout', wraps=build.validate_package_layout) as layout, \
             patch.object(build, 'validate_package_identity', wraps=build.validate_package_identity) as identity:
            build.main()
        archives = list(temp.glob('SimpleWAMP-*.zip'))
        self.assertEqual(len(archives), 1)
        folder = str(archives[0].with_suffix(''))
        layout.assert_called_once_with(folder)
        self.assertEqual(identity.call_args_list, [unittest.mock.call(folder), unittest.mock.call(folder, str(archives[0]))])
        if os.name == 'nt':
            init_windows.assert_called_once()
            init_linux.assert_not_called()
        else:
            init_linux.assert_called_once()
            init_windows.assert_not_called()

    def test_version_names_zip_and_commit_stays_in_build_info(self):
        with tempfile.TemporaryDirectory() as work:
            temp = pathlib.Path(work)
            exe = temp / 'Launcher fixture.exe'
            exe.touch()
            expected = f'SimpleWAMP-{DEFAULT_VERSION}'
            self.run_offline_packaging(temp, '--launcher-exe', exe)
            self.assertTrue((temp / expected / 'SimpleWAMP.exe').is_file())
            with zipfile.ZipFile(temp / (expected + '.zip')) as archive:
                self.assertIsNone(archive.testzip())
                self.assertEqual(archive.read(f'{expected}/app/docs/BUILD-INFO.txt').splitlines()[:2],
                                 [b'Build commit: 012ab34', f'Version: {DEFAULT_VERSION}'.encode()])
                self.assertEqual({name.split('/')[0] for name in archive.namelist()}, {expected})

    def test_generated_log_paths_match_launcher_and_troubleshooting_guides(self):
        pwsh = shutil.which('pwsh')
        core = ROOT / 'launcher/Core/bin/Release/netstandard2.0/Core.dll'
        if pwsh is None or not core.is_file():
            self.skipTest('requires pwsh and Release Core assembly')
        with tempfile.TemporaryDirectory() as work:
            temp = pathlib.Path(work)
            exe = temp / 'Launcher fixture.exe'
            exe.touch()
            self.run_offline_packaging(temp, '--launcher-exe', exe)
            package = temp / f'SimpleWAMP-{DEFAULT_VERSION}'
            driver = ("$ErrorActionPreference = 'Stop'; Add-Type -Path $env:CORE_DLL; "
                      "[SimpleWamp.Core.Configuration]::Generate($env:PACKAGE_DIR, "
                      "[SimpleWamp.Core.LauncherSettings]::new(), $null, $null, [NullString]::Value, $null, $null); "
                      "[SimpleWamp.Core.LogFiles].GetFields() | Where-Object IsLiteral | "
                      "ForEach-Object { @{ Name = $_.Name; Path = $_.GetRawConstantValue() } } | ConvertTo-Json -Compress")
            output = subprocess.check_output([pwsh, '-NoProfile', '-NonInteractive', '-Command', driver], text=True,
                                             env={**os.environ, 'CORE_DLL': str(core), 'PACKAGE_DIR': str(package)},
                                             timeout=30)
            logs = {field['Name']: field['Path'] for field in json.loads(output)}

            def directive(path, pattern):
                values = re.findall(pattern, (package / path).read_text(encoding='utf-8'), re.M)
                self.assertEqual(len(values), 1, (path, pattern, values))
                return pathlib.Path(values[0])

            apache = 'components/apache2/conf/httpd.conf'
            server_root = directive(apache, r'^\s*ServerRoot\s+"([^"\r\n]+)"')
            targets = {
                'ApacheError': server_root / directive(apache, r'^\s*ErrorLog\s+"([^"\r\n]+)"'),
                'ApacheAccess': server_root / directive(apache, r'^\s*CustomLog\s+"([^"\r\n]+)"'),
                'PhpError': directive('components/php/php.ini', r'^\s*error_log\s*=\s*"([^"\r\n]+)"'),
                'MariaDbError': directive('components/mysql/my.ini', r'^\s*log-error\s*=\s*"([^"\r\n]+)"'),
            }
            for log, target in targets.items():
                with self.subTest(log=log):
                    self.assertEqual(logs[log], target.relative_to(package).as_posix())
            for name, heading in (('GUIDE.md', 'Troubleshooting'), ('GUIDE.cs.md', 'Když něco selže')):
                with self.subTest(guide=name):
                    lines = (package / 'app/docs' / name).read_text(encoding='utf-8').splitlines()
                    troubleshooting = next(line for line in lines if line.startswith(f'- **{heading}:**'))
                    documented = set(re.findall(r'`([^`]+\.log)`', troubleshooting))
                    self.assertEqual(set(logs.values()), documented)

    def test_component_swap_guides_list_template_paths_not_supplied_by_upstream_archives(self):
        with tempfile.TemporaryDirectory() as work:
            temporary = pathlib.Path(work)
            launcher = temporary / 'fixture.exe'
            launcher.touch()
            self.run_offline_packaging(temporary, '--launcher-exe', launcher)
            package = temporary / f'SimpleWAMP-{DEFAULT_VERSION}'
            archives = {component: temporary / '.cache' / f'{source}.zip' for component, source in
                        (('apache2', 'apache'), ('php', 'php'), ('mysql', 'mariadb'), ('phpmyadmin', 'pma'))}
            extra = template_paths_not_in_archives(package, archives)
            for guide in ('GUIDE.md', 'GUIDE.cs.md'):
                with self.subTest(guide=guide):
                    lines = (package / 'app/docs' / guide).read_text(encoding='utf-8').splitlines()
                    marker = '<!-- TEMPLATE_PATHS --> '
                    references = [line.strip().removeprefix(marker) for line in lines if line.strip().startswith(marker)]
                    self.assertTrue(references, 'missing component-swap template paths')
                    self.assertEqual(extra, set(re.findall(r'`([^`]+)`', ' '.join(references))))

    def test_package_layout_without_network(self):
        from launcher_version import read_launcher_versions

        with tempfile.TemporaryDirectory() as temp:
            temp = pathlib.Path(temp)
            exe = ROOT / 'launcher/App/bin/Release/net48/SimpleWAMP.exe'
            real_exe = exe.is_file()
            version = DEFAULT_VERSION
            if not real_exe:
                exe = temp / 'Launcher fixture.exe'
                exe.write_bytes(b'launcher fixture')
            commit = '012ab34'
            self.run_offline_packaging(temp, '--launcher-exe', exe, '--build-commit', commit, validate_exe=real_exe)

            name = f'SimpleWAMP-{version}'
            package_zip = temp / f'{name}.zip'
            with zipfile.ZipFile(package_zip) as archive:
                extracted = temp / 'extracted'
                archive.extractall(extracted)
                build.validate_package_layout(extracted / name)
                for runtime_file in ('root/nested/leftover.pid', 'components/php-8.4/SimpleWAMP.exe.config',
                                     'app/logs/old.log', 'app/tmp/session', 'data/mysql/mysql_error.log'):
                    with self.subTest(runtime_file=runtime_file):
                        mutant = extracted / name / runtime_file
                        mutant.parent.mkdir(parents=True, exist_ok=True)
                        mutant.touch()
                        with self.assertRaisesRegex(SystemExit, 'unexpected runtime state'):
                            build.validate_package_layout(extracted / name)
                        mutant.unlink()
                build.validate_package_identity(extracted / name, package_zip)
                if real_exe:
                    subprocess.run([sys.executable, str(ROOT / 'build/package_layout.py'), str(extracted / name),
                                    '--archive', str(package_zip)], capture_output=True, text=True, check=True)
                files = {item.filename.removeprefix(f'{name}/'): archive.read(item)
                         for item in archive.infolist() if not item.is_dir()}
                for directory in ('app/logs/', 'app/tmp/', 'data/mysql/mysql/'):
                    self.assertIn(f'{name}/{directory}', archive.namelist())
            for name in ('components/apache2/bin/httpd.exe', 'components/mysql/bin/mariadbd.exe', 'LICENSE', 'README.txt',
                         'app/docs/THIRD-PARTY.md', 'app/docs/GUIDE.md', 'app/docs/GUIDE.cs.md', 'app/docs/BUILD-INFO.txt', 'app/docs/CHANGELOG.md',
                         'root/index.php', 'app/settings/httpd.conf', 'app/settings/my.ini', 'app/settings/php.ini',
                         'components/php-8.4/httpd-php.conf', 'components/php-8.4/cacert.pem', 'app/settings/cacert.pem', 'components/phpmyadmin/config.inc.php'):
                self.assertIn(name, files)
            self.assertEqual((ROOT / 'CHANGELOG.md').read_bytes(), files['app/docs/CHANGELOG.md'])
            guide_en = files['app/docs/GUIDE.md'].decode('utf-8')
            guide_cs = files['app/docs/GUIDE.cs.md'].decode('utf-8')
            self.assertIn('Manual component swap', guide_en)
            self.assertIn('Ruční výměna komponent', guide_cs)
            self.assertNotRegex(guide_en, r'(?i)<img\b|!\[')
            self.assertNotRegex(guide_cs, r'(?i)<img\b|!\[')
            self.assertEqual({name for name in files if name.startswith('app/settings/lang/')},
                             {'app/settings/lang/cs.ini', 'app/settings/lang/en.ini'})
            self.assertEqual({name for name in files if name.startswith('app/settings/')},
                             {'app/settings/httpd.conf', 'app/settings/my.ini', 'app/settings/php.ini', 'app/settings/phpmyadmin.php', 'app/settings/cacert.pem',
                               'app/settings/lang/cs.ini', 'app/settings/lang/en.ini'})
            self.assertEqual(files['SimpleWAMP.exe'], exe.read_bytes())
            self.assertEqual(files['app/tmp/.keep'], b'')
            raw_readme = files['README.txt']
            self.assertTrue(raw_readme.endswith(b'\r\n'))
            self.assertNotRegex(raw_readme.replace(b'\r\n', b''), rb'[\r\n]')
            readme = raw_readme.decode('utf-8')
            self.assertFalse(raw_readme.startswith(b'\xef\xbb\xbf'))
            lines = readme.splitlines()
            self.assertLessEqual(len(lines), 25)
            en, cs = re.split(r'\r\n\r\n(?=SimpleWAMP -)', readme)
            for block, phrases in ((en, ('run SimpleWAMP.exe', 'local development only', 'change the password')),
                                   (cs, ('spusťte SimpleWAMP.exe', 'jen pro lokální vývoj', 'změňte heslo'))):
                for phrase in (*phrases, 'http://localhost:8080/', 'http://localhost:8080/phpmyadmin/',
                               '127.0.0.1:3307', 'root / simplew', 'app\\docs'):
                    self.assertIn(phrase, block)
            self.assertIn('app\\docs\\GUIDE.md', en)
            self.assertIn('app\\docs\\GUIDE.cs.md', cs)
            self.assertIn('GPL-3.0', readme)
            self.assertIn('https://github.com/IDzOR/SimpleWAMP', readme)
            self.assertEqual(files['app/docs/BUILD-INFO.txt'].splitlines()[:2],
                             [f'Build commit: {commit}'.encode(), f'Version: {version}'.encode()])
            self.assertNotIn('SimpleWAMP.exe.config', files)
            self.assertFalse((temp / name / 'SimpleWAMP.exe.config').exists())
            for directory in ('components/apache2/bin', 'components/php-8.4', 'components/mysql/bin'):
                for dll in build.VC_DLLS:
                    self.assertIn(f'{directory}/{dll}', files)
            for name, lines in {
                'httpd.conf': ('ServerRoot "{path}/components/apache2"', 'DocumentRoot "{rootdir}"',
                               'Define PHP_DIR "{php}"', 'Include "{phpconf}"',
                               'PHPIniDir "{phpini}"', 'DefaultRuntimeDir "{path}/app/tmp"',
                               'PidFile "{path}/app/tmp/httpd.pid"', 'ErrorLog "{path}/app/logs/error.log"',
                               'Alias /phpmyadmin "{phpmyadmin}/"'),
                'my.ini': ('basedir = "{path}/components/mysql"', 'datadir = "{path}/data/mysql"',
                           'lc-messages-dir = "{path}/components/mysql/share"',
                           'tmpdir = "{path}/app/tmp"'),
                'php.ini': ('error_log = "{path}/app/logs/php_error.log"',
                            'extension_dir = "{php}/ext"', 'display_errors = {phperrors}', 'curl.cainfo = "{cacert}"',
                            'session.save_path = "{path}/app/tmp"',
                            'upload_tmp_dir = "{path}/app/tmp"',
                            'sys_temp_dir = "{path}/app/tmp"'),
            }.items():
                template = files[f'app/settings/{name}'].decode('utf-8')
                self.assertNotIn('@@', template)
                for line in lines:
                    self.assertIn(line, template.splitlines())


class LauncherVersionTests(unittest.TestCase):
    def test_every_pe_translation_table_is_read_and_checked(self):
        import launcher_version

        def block(key, value=b'', *, string=False, children=b''):
            label = (key + '\0').encode('utf-16le')
            head_size = 6 + len(label)
            body = label + bytes(-head_size % 4) + value + bytes(-len(value) % 4) + children
            return struct.pack('<3H', 6 + len(body), len(value) // (2 if string else 1), string) + body

        def table(key, file_version):
            file_text = (file_version + '\0').encode('utf-16le')
            product_text = '1.2.3\0'.encode('utf-16le')
            return block(key, children=block('FileVersion', file_text, string=True)
                         + block('ProductVersion', product_text, string=True))

        fixed = struct.pack('<13I', 0xFEEF04BD, 0x10000, 0x10002, 0x30000,
                            0x10002, 0x30000, *([0] * 7))
        for second in ('1.2.3', '1.2.3.0'):
            with self.subTest(second=second):
                strings = block('StringFileInfo', children=table('040904b0', '1.2.3') + table('040504b0', second))
                resource = block('VS_VERSION_INFO', fixed, children=strings)
                with patch.object(launcher_version, 'parse_pe_resources', return_value={(16, 1, 0): resource}):
                    self.assertEqual(launcher_version.read_launcher_versions(b'fixture'),
                                     [('1.2.3.0', '1.2.3.0', '1.2.3', '1.2.3'),
                                      ('1.2.3.0', '1.2.3.0', second, '1.2.3')])
                    if second == '1.2.3':
                        launcher_version.assert_launcher_version(b'fixture', '1.2.3')
                    else:
                        with self.assertRaisesRegex(ValueError, 'launcher must have FileVersion'):
                            launcher_version.assert_launcher_version(b'fixture', '1.2.3')

    def test_linux_build_embeds_beta_identity_without_touching_version_file(self):
        dotnet = shutil.which('dotnet')
        if dotnet is None:
            self.skipTest('dotnet not available')
        from launcher_version import assert_launcher_details, assert_launcher_version, read_launcher_versions

        version = '0.10.0-beta.12'
        with tempfile.TemporaryDirectory() as work:
            temp = pathlib.Path(work)
            shutil.copytree(ROOT / 'launcher', temp / 'launcher', ignore=shutil.ignore_patterns('bin', 'obj', 'Tests'))
            (temp / 'VERSION').write_text(version + '\n', encoding='ascii')
            for version_text in (version, '0.10.0-beta.65535'):
                (temp / 'VERSION').write_text(version_text + '\n', encoding='ascii')
                result = subprocess.run([dotnet, 'build', 'launcher/App', '-c', 'Release', '-p:NuGetAudit=false'],
                                        cwd=temp, capture_output=True, text=True, timeout=120)
                if version_text != version:
                    self.assertNotEqual(result.returncode, 0)
                    self.assertIn('SimpleWampVersion must be', result.stdout + result.stderr)
                else:
                    self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
                    binary = (temp / 'launcher/App/bin/Release/net48/SimpleWAMP.exe').read_bytes()
                    self.assertEqual([('0.10.0.0', '0.10.0.0', version, version)], read_launcher_versions(binary))
                    assert_launcher_version(binary, version)
                    assert_launcher_details(binary)
                    self.assertNotIn((version + '+').encode('utf-8'), binary)

    def test_built_exe_copyright_and_company_are_exact_unicode(self):
        import launcher_version

        path = ROOT / 'launcher/App/bin/Release/net48/SimpleWAMP.exe'
        if not path.is_file():
            self.skipTest('requires Release launcher')
        binary = path.read_bytes()
        for field, expected, mutant in (('LegalCopyright', '© 2026 IDžOR', '© 2026 IDzOR'),
                                         ('CompanyName', 'IDžOR', 'IDzOR')):
            with self.subTest(field=field):
                self.assertTrue(all(fields.get(field) == expected for fields in launcher_version.read_launcher_details(binary)))
                # Restrict the replacement to the named UTF-16 resource string, not the managed attribute.
                key = (field + '\0').encode('utf-16le')
                value = (expected + '\0').encode('utf-16le')
                offset = binary.index(key) + len(key)
                offset = (offset + 3) & ~3
                self.assertEqual(value, binary[offset:offset + len(value)])
                altered = binary[:offset] + (mutant + '\0').encode('utf-16le') + binary[offset + len(value):]
                with self.assertRaisesRegex(ValueError, field):
                    launcher_version.assert_launcher_details(altered)

    def test_smoke_script_invokes_version_check_on_extracted_exe(self):
        pwsh = shutil.which('pwsh')
        if pwsh is None:
            self.skipTest('pwsh not available')
        source = (ROOT / 'tests/test_windows_smoke.ps1').read_text(encoding='ascii')
        prefix = source.split('function Assert-DefaultLauncherIni(', 1)[0]
        prefix, count = re.subn(r'^function Assert-LauncherVersionInfo\(.*?^}', r"""function Assert-LauncherVersionInfo($version, $info) {
    if ($version -cne '2.7.13' -or $info.FileName -cne $exe) { throw 'Unexpected version check arguments' }
    'checked extracted version'
}""", prefix, flags=re.M | re.S)
        self.assertEqual(count, 1)
        with tempfile.TemporaryDirectory() as work:
            temp = pathlib.Path(work)
            archive = temp / 'SimpleWAMP-2.7.13.zip'
            with zipfile.ZipFile(archive, 'w') as zipped:
                zipped.writestr('SimpleWAMP-2.7.13/app/docs/BUILD-INFO.txt', 'Build commit: 012ab34\nVersion: 2.7.13\n')
                zipped.writestr('SimpleWAMP-2.7.13/SimpleWAMP.exe', b'fixture')
            script = temp / 'smoke.ps1'
            script.write_text(prefix.replace('Set-StrictMode',
                                              'function python { $global:LASTEXITCODE = 0 }\nSet-StrictMode', 1),
                              encoding='ascii')
            result = subprocess.run([pwsh, '-NoProfile', '-NonInteractive', '-File', str(script),
                                     '-PackageZip', str(archive), '-WorkDirectory', str(temp / 'extracted')],
                                    capture_output=True, text=True, timeout=30, check=True)
            self.assertEqual(result.stdout.strip(), 'checked extracted version')

    def test_windows_version_check_accepts_only_three_part_strings_and_four_part_fixed_fields(self):
        pwsh = shutil.which('pwsh')
        if pwsh is None:
            self.skipTest('pwsh not available')
        source = (ROOT / 'tests/test_windows_smoke.ps1').read_text(encoding='ascii')
        check = re.search(r'^function Assert-LauncherVersionInfo\(.*?^}', source, re.M | re.S)
        self.assertIsNotNone(check)
        command = "$ErrorActionPreference = 'Stop'\n" + check[0] + """
$info = [pscustomobject]@{
    FileVersion = '1.2.3'; ProductVersion = '1.2.3';
    FileMajorPart = 1; FileMinorPart = 2; FileBuildPart = 3; FilePrivatePart = 0;
    ProductMajorPart = 1; ProductMinorPart = 2; ProductBuildPart = 3; ProductPrivatePart = 0
    CompanyName = 'ID' + [char]0x017E + 'OR'; LegalCopyright = [string][char]0x00A9 + ' 2026 ID' + [char]0x017E + 'OR'
}
Assert-LauncherVersionInfo '1.2.3' $info
foreach ($mutant in @(@('FileVersion', '1.2.3.0'), @('ProductVersion', '1.2.3+abc1234'),
                       @('FileBuildPart', 4), @('ProductPrivatePart', 1),
                       @('CompanyName', 'IDzOR'), @('LegalCopyright', ([string][char]0x00A9 + ' 2026 IDzOR')))) {
    $original = $info.($mutant[0])
    $info.($mutant[0]) = $mutant[1]
    $rejected = $false
    try { Assert-LauncherVersionInfo '1.2.3' $info }
    catch { if ($_ -notlike '*Expected EXE version strings*' -and $_ -notlike '*Expected exact EXE CompanyName*') { throw }; $rejected = $true }
    if (!$rejected) { throw "Accepted mutant $($mutant[0])" }
    $info.($mutant[0]) = $original
}
"""
        subprocess.run([pwsh, '-NoProfile', '-NonInteractive', '-Command', command],
                       capture_output=True, text=True, timeout=30, check=True)

    def test_built_exe_exposes_the_default_file_and_product_version(self):
        from launcher_version import assert_launcher_version, read_launcher_versions

        pwsh = shutil.which('pwsh')
        exe = ROOT / 'launcher/App/bin/Release/net48/SimpleWAMP.exe'
        core = ROOT / 'launcher/Core/bin/Release/netstandard2.0/Core.dll'
        if pwsh is None or not exe.is_file() or not core.is_file():
            self.skipTest('requires pwsh and Release launcher and Core')
        script = ("$ErrorActionPreference = 'Stop'; Add-Type -Path $env:CORE_DLL; "
                  "$assembly = [Reflection.Assembly]::LoadFile($env:LAUNCHER_EXE); "
                  "$native = [Diagnostics.FileVersionInfo]::GetVersionInfo($env:LAUNCHER_EXE); "
                  "$attrs = $assembly.GetCustomAttributesData(); "
                  "@{ Informational = ($attrs | Where-Object { $_.AttributeType.Name -eq 'AssemblyInformationalVersionAttribute' }).ConstructorArguments[0].Value; "
                  "ManagedFileVersion = ($attrs | Where-Object { $_.AttributeType.Name -eq 'AssemblyFileVersionAttribute' }).ConstructorArguments[0].Value; "
                  "FileVersion = $native.FileVersion; ProductVersion = $native.ProductVersion; "
                  "AssemblyVersion = $assembly.GetName().Version.ToString(); "
                  "DisplayName = [SimpleWamp.Core.LauncherVersion]::Display($assembly) } | ConvertTo-Json -Compress")
        raw = subprocess.check_output([pwsh, '-NoProfile', '-NonInteractive', '-Command', script], text=True,
                                      env={**os.environ, 'LAUNCHER_EXE': str(exe), 'CORE_DLL': str(core)}, timeout=30)
        version = (ROOT / 'VERSION').read_text(encoding='ascii').strip()
        info = json.loads(raw)
        self.assertEqual(info['FileVersion'], version)
        fixed = version.partition('-')[0] + '.0'
        self.assertEqual(info['AssemblyVersion'], fixed)
        self.assertEqual(info['ProductVersion'], version)
        self.assertEqual(info['Informational'], version)
        self.assertEqual(info['ManagedFileVersion'], version)
        self.assertEqual(info['DisplayName'], f'SimpleWAMP {version}')
        binary = exe.read_bytes()
        assert_launcher_version(binary, version)
        self.assertEqual(read_launcher_versions(binary), [(fixed, fixed, version, version)])
        from pe_resources import parse_pe_resources
        manifests = [blob for key, blob in parse_pe_resources(binary).items() if key[:2] == (24, 1)]
        self.assertTrue(manifests)
        for manifest in manifests:
            identity = ET.fromstring(manifest).find('{urn:schemas-microsoft-com:asm.v1}assemblyIdentity')
            self.assertEqual(identity.get('version'), fixed)

        # Change one fixed version at a time; leave both strings valid.
        fixed_header = struct.pack('<II', 0xFEEF04BD, 0x00010000)
        self.assertEqual(binary.count(fixed_header), 1)
        offset = binary.index(fixed_header) + len(fixed_header)
        for word_offset in (offset, offset + 8):
            mutant = binary[:word_offset] + struct.pack('<II', 0x00010000, 0) + binary[word_offset + 8:]
            with self.assertRaisesRegex(ValueError, 'launcher must have FileVersion'):
                assert_launcher_version(mutant, version)

        for file_text, product_text in ((fixed, version), (version, f'{version}+abc1234')):
            with self.subTest(file_text=file_text, product_text=product_text), patch(
                'launcher_version.read_launcher_versions',
                return_value=[(fixed, fixed, file_text, product_text)],
            ):
                with self.assertRaisesRegex(ValueError, 'launcher must have FileVersion'):
                    assert_launcher_version(binary, version)


class BrandArtworkGeneratorTests(unittest.TestCase):
    def test_app_ico_matches_big_logo_and_tray_svgs(self):
        artwork_dir = ROOT / 'launcher/App/Artwork'
        sys.path.insert(0, str(artwork_dir))
        try:
            gen = import_module('generate')
        finally:
            sys.path.remove(str(artwork_dir))
        expected_ico, expected_png = gen.render_ico_bytes(
            artwork_dir / 'logo-big.svg', include_256=True, small_tray_dir=artwork_dir / 'tray')
        self.assertEqual((artwork_dir / 'app.ico').read_bytes(), expected_ico)
        self.assertEqual((artwork_dir / 'app.png').read_bytes(), expected_png)
        # Verify ICO frame directory: 16/20/24/32 (tray) + 40/48/64/256 (logo-big).
        import struct
        count = struct.unpack_from('<HHH', expected_ico, 0)[2]
        dims = [256 if expected_ico[6 + i * 16] == 0 else expected_ico[6 + i * 16] for i in range(count)]
        self.assertEqual(dims, [16, 20, 24, 32, 40, 48, 64, 256])
        import zlib
        for i, size in enumerate(dims):
            width, height, _, _, planes, bits, length, offset = struct.unpack_from('<BBBBHHII', expected_ico, 6 + 16 * i)
            self.assertEqual((width, height, planes, bits), (size % 256, size % 256, 1, 32))
            frame = expected_ico[offset:offset + length]
            if size == 256:
                self.assertEqual(frame[:8], b'\x89PNG\r\n\x1a\n')
                index, idat = 8, bytearray()
                while index < len(frame):
                    length, chunk = struct.unpack_from('>I4s', frame, index)
                    payload = frame[index + 8:index + 8 + length]
                    if chunk == b'IHDR':
                        self.assertEqual(struct.unpack('>IIBBBBB', payload), (size, size, 8, 6, 0, 0, 0))
                    if chunk == b'IDAT':
                        idat.extend(payload)
                    index += 12 + length
                stride = 1 + size * 4
                png_rows = zlib.decompress(idat)
                self.assertEqual(len(png_rows), size * stride)
                self.assertEqual(png_rows[::stride], bytes(size))  # unfiltered RGBA rows
                alpha = [png_rows[y * stride + 1 + x * 4 + 3] for y in range(size) for x in range(size)]
            else:
                self.assertEqual(struct.unpack_from('<IiiHHI', frame), (40, size, 2 * size, 1, 32, 0))
                mask_stride = ((size + 31) // 32) * 4
                self.assertEqual(len(frame), 40 + size * (size * 4 + mask_stride))
                self.assertEqual(frame[40 + size * size * 4:], bytes(size * mask_stride))
                alpha = [frame[40 + ((size - 1 - y) * size + x) * 4 + 3] for y in range(size) for x in range(size)]
            self.assertEqual([alpha[0], alpha[size - 1], alpha[-size], alpha[-1]], [0] * 4)
            if size <= 32:
                for y in (size // 5, size * 9 // 20, size * 7 // 10):
                    self.assertEqual(alpha[size * y + size // 2], 255)
                    self.assertEqual(alpha[size * y], 0)
            else:
                self.assertEqual(alpha[(size * 60 // 256) * size + size // 2], 255)
        # Verify gradient sampling on logo-big.svg at 64px (left=cyan, mid=blue, right=purple).
        big64 = gen.raster(artwork_dir / 'logo-big.svg', 64)
        self.assertEqual(len(big64), 64 * 64 * 4)
        self.assertEqual(big64[3], 0)
        tray_svgs = sorted((artwork_dir / 'tray').glob('tray3_*.svg'))
        self.assertEqual(len(tray_svgs), 8)
        for svg in tray_svgs:
            px = gen.raster(svg, 16)
            self.assertEqual(len(px), 16 * 16 * 4)
        with tempfile.TemporaryDirectory() as temp:
            custom = pathlib.Path(temp) / 'custom.svg'
            custom.write_text(
                '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 64 64">'
                '<defs><linearGradient id="g" x1="0%" y1="0%" x2="100%" y2="0%">'
                '<stop offset="0%" stop-color="#48DBFA"/><stop offset="50%" stop-color="#627FF3"/>'
                '<stop offset="100%" stop-color="#AF6AF3"/></linearGradient></defs>'
                '<path d="M8 8 H56 V56 H8 Z" fill="url(#g)"/>'
                '</svg>', encoding='utf-8')
            pixels = gen.raster(custom, 64)
            self.assertEqual(len(pixels), 64 * 64 * 4)
            mid = (32 * 64 + 32) * 4
            self.assertEqual(pixels[mid + 3], 255)
            self.assertTrue(abs(pixels[mid] - 0x62) <= 4 and abs(pixels[mid + 1] - 0x7F) <= 4 and abs(pixels[mid + 2] - 0xF3) <= 4)

    def test_built_exe_manifest_declares_per_monitor_v2(self):
        exe = self.built_launcher()
        manifests = [data for (resource_type, resource_id, _lang), data
                     in self.pe_icons()._parse_pe_resources(exe.read_bytes()).items()
                     if (resource_type, resource_id) == (24, 1)]  # RT_MANIFEST, CREATEPROCESS_MANIFEST_RESOURCE_ID
        self.assertTrue(manifests, 'The launcher has no embedded process manifest (RT_MANIFEST/1)')
        for manifest in manifests:
            self.assert_per_monitor_v2_manifest(manifest)
            with self.subTest(mutant='missing dpiAwareness'), self.assertRaisesRegex(AssertionError, 'PerMonitorV2'):
                self.assert_per_monitor_v2_manifest(manifest.replace(b'dpiAwareness', b'removedAwareness'))
            with self.subTest(mutant='legacy dpiAware=false'), self.assertRaisesRegex(AssertionError, 'dpiAware'):
                xml = ET.fromstring(manifest)
                settings = xml.find('.//{urn:schemas-microsoft-com:asm.v3}windowsSettings')
                ET.SubElement(settings, '{http://schemas.microsoft.com/SMI/2005/WindowsSettings}dpiAware').text = 'false'
                self.assert_per_monitor_v2_manifest(ET.tostring(xml))

    def assert_per_monitor_v2_manifest(self, manifest):
        xml = ET.fromstring(manifest)
        settings_path = './{urn:schemas-microsoft-com:asm.v3}application/{urn:schemas-microsoft-com:asm.v3}windowsSettings/'
        modern = xml.findtext(settings_path + '{http://schemas.microsoft.com/SMI/2016/WindowsSettings}dpiAwareness', '')
        self.assertEqual('PerMonitorV2', modern.split(',')[0].strip(), 'PerMonitorV2 must be the preferred manifest DPI mode')
        for legacy in xml.findall(settings_path + '{http://schemas.microsoft.com/SMI/2005/WindowsSettings}dpiAware'):
            self.assertNotIn((legacy.text or '').strip().lower(), ('false', '0'), 'Conflicting legacy dpiAware=false')

    def built_launcher(self):
        exe = ROOT / 'launcher/App/bin/Release/net48/SimpleWAMP.exe'
        if not exe.is_file():
            dotnet = shutil.which('dotnet') or str(pathlib.Path.home() / '.dotnet/dotnet')
            if not pathlib.Path(dotnet).is_file():
                self.skipTest('SimpleWAMP.exe not built and dotnet not available')
            subprocess.check_call([dotnet, 'build', str(ROOT / 'launcher/App/App.csproj'), '-c', 'Release'])
        return exe

    @staticmethod
    def pe_icons():
        sys.path.insert(0, str(ROOT / 'tests'))
        try:
            return import_module('pe_icons')
        finally:
            sys.path.remove(str(ROOT / 'tests'))

    def test_built_exe_icon_resource_has_transparent_32bpp_frames(self):
        groups = self.pe_icons().extract_exe_icons(self.built_launcher())
        self.assertGreaterEqual(len(groups), 1, 'No RT_GROUP_ICON found in SimpleWAMP.exe')
        _, frames = groups[0]
        dims = [f.width for f in frames]
        self.assertEqual(dims, [16, 20, 24, 32, 40, 48, 64, 256])
        for frame in frames:
            with self.subTest(size=frame.width):
                w, h = frame.width, frame.height
                self.assertEqual(w, h)
                self.assertEqual(frame.planes, 1)
                self.assertEqual(frame.bit_count, 32)
                self.assertEqual(frame.dib_bit_count, 32)
                self.assertEqual(len(frame.rgba), w * h * 4)
                if not frame.is_png:
                    mask_stride = ((w + 31) // 32) * 4
                    self.assertEqual(len(frame.and_mask), mask_stride * h)
                    self.assertEqual(frame.and_mask, bytes(mask_stride * h), 'Non-zero AND mask on 32bpp BGRA frame')
                # Corners must be fully transparent.
                corners = [frame.rgba[(y * w + x) * 4 + 3] for x, y in ((0, 0), (w - 1, 0), (0, h - 1), (w - 1, h - 1))]
                self.assertEqual(corners, [0, 0, 0, 0])
                # No opaque dark tile covering the frame perimeter.
                perimeter_opaque = sum(
                    1 for y in range(h) for x in range(w)
                    if (x in (0, w - 1) or y in (0, h - 1)) and frame.rgba[(y * w + x) * 4 + 3] > 0
                )
                self.assertEqual(perimeter_opaque, 0)
                # Bars/logo must contain opaque pixels and transparent exterior.
                if w <= 32:
                    for y in (w // 5, w * 9 // 20, w * 7 // 10):
                        self.assertEqual(frame.rgba[(y * w + w // 2) * 4 + 3], 255)
                        self.assertEqual(frame.rgba[(y * w) * 4 + 3], 0)
                else:
                    self.assertEqual(frame.rgba[((w * 60 // 256) * w + w // 2) * 4 + 3], 255)

    def test_window_and_tray_icons_use_dpi_aware_wm_seticon_and_alpha_dib(self):
        main_window = (ROOT / 'launcher/App/MainWindow.cs').read_text(encoding='utf-8')
        brand_icons = (ROOT / 'launcher/App/BrandIcons.cs').read_text(encoding='utf-8')
        self.assertIn('GetSystemMetricsForDpi', main_window)
        self.assertIn('WmSetIcon = 0x0080', main_window)
        self.assertIn('CreateAppIconHandle', main_window)
        self.assertIn('CreateIconIndirect', brand_icons)
        self.assertNotIn('GetHicon', brand_icons)


if __name__ == '__main__':
    unittest.main()
