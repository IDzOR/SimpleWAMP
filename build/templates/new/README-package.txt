SimpleWAMP – local development on Windows 10/11 x64

1. Extract the complete package into a writable folder and run SimpleWAMP.exe.
2. Open http://localhost:8080/ or http://localhost:8080/phpmyadmin/.
3. Connect to MariaDB at 127.0.0.1:3307 as root (initial password: simplew).

Apache and MariaDB listen only on loopback by default. Change the initial
password for any real data. This package is not intended for public hosting.
The launcher creates settings/simplewamp.ini on first start, including in
--selftest mode. To import existing settings, place your usbwebserver.ini in
settings/ before first start. The launcher never overwrites an existing INI.
Edit settings/simplewamp.ini and relaunch to change launcher settings. The
launcher regenerates runtime configuration from settings/httpd.conf, my.ini
and php.ini at startup. See LICENSE and THIRD-PARTY.md for license information.

To smoke-test the package on Windows:
  Start-Process .\SimpleWAMP.exe -ArgumentList '--selftest' -Wait -PassThru
Use a new/compatible MariaDB datadir; migrate old MySQL data via SQL export.
