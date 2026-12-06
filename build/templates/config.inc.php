<?php
/**
 * phpMyAdmin configuration for USBWebserver (modern build).
 * Login: root / simplew  (change it in phpMyAdmin > User accounts)
 */
declare(strict_types=1);

$cfg['blowfish_secret'] = '@@BLOWFISH@@';

$i = 0;
$i++;
$cfg['Servers'][$i]['auth_type'] = 'cookie';
$cfg['Servers'][$i]['host'] = '127.0.0.1';
// @@DBPORT@@
$cfg['Servers'][$i]['compress'] = false;
$cfg['Servers'][$i]['AllowNoPassword'] = false;
$cfg['Servers'][$i]['hide_db'] = '^(performance_schema|information_schema|mysql|sys)$';

$cfg['UploadDir'] = '';
$cfg['SaveDir'] = '';
$cfg['TempDir'] = __DIR__ . '/tmp';
$cfg['VersionCheck'] = false;
$cfg['SendErrorReports'] = 'never';
$cfg['DefaultLang'] = 'cs';
