<?php
/**
 * phpMyAdmin settings for SimpleWAMP. Edit THIS file; it survives a phpMyAdmin replacement.
 * Login: root / simplew  (change it in phpMyAdmin > User accounts)
 * Keep the syntax of PHP 5.6: the same file serves every selectable PHP.
 */

// Created by SimpleWAMP.exe for this copy only. Encrypts the login cookie.
$secretFile = __DIR__ . '/phpmyadmin.secret';
$cfg['blowfish_secret'] = is_file($secretFile) ? trim((string) file_get_contents($secretFile)) : '';

$i = 0;
$i++;
$cfg['Servers'][$i]['auth_type'] = 'cookie';
$cfg['Servers'][$i]['host'] = '127.0.0.1';
// An empty port uses mysqli.default_port from php.ini.
$cfg['Servers'][$i]['port'] = '';
// Read the current port from the launcher's settings.
$launcherIni = __DIR__ . '/simplewamp.ini';
if (is_file($launcherIni)) {
    $settings = parse_ini_file($launcherIni, true, INI_SCANNER_RAW);
    $port = filter_var(isset($settings['servers']['mariadb_port']) ? $settings['servers']['mariadb_port'] : null, FILTER_VALIDATE_INT,
        ['options' => ['min_range' => 1, 'max_range' => 65535]]);
    if ($port !== false) {
        $cfg['Servers'][$i]['port'] = (string) $port;
    }
}
$cfg['Servers'][$i]['compress'] = false;
$cfg['Servers'][$i]['AllowNoPassword'] = false;
$cfg['Servers'][$i]['hide_db'] = '^(performance_schema|information_schema|mysql|sys)$';

$cfg['UploadDir'] = '';
$cfg['SaveDir'] = '';
$cfg['TempDir'] = dirname(__DIR__) . '/tmp/phpmyadmin';
$cfg['VersionCheck'] = false;
$cfg['SendErrorReports'] = 'never';
$cfg['DefaultLang'] = 'cs';
