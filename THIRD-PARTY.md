# Third-party software in SimpleWAMP packages

SimpleWAMP's launcher is GPL-3.0-only (see `LICENSE`). The separately distributed third-party components keep their own terms. `BUILD-INFO.txt` records the versions and archive hashes used in each build.

| Component | License and notices | Upstream source or distribution |
|---|---|---|
| Apache HTTP Server and bundled modules (Apache Lounge Win64 distribution) | Apache License 2.0; see `apache2/LICENSE.txt` and `apache2/NOTICE.txt` for Apache and included dependencies. | [Apache sources](https://archive.apache.org/dist/httpd/), [Apache Lounge binaries](https://www.apachelounge.com/download/) |
| PHP, extensions and bundled libraries | PHP License 3.01; Zend Engine and bundled dependencies have their own terms (see `php/license.txt`). | [PHP releases and sources](https://www.php.net/releases/), [Windows binaries](https://windows.php.net/download/) |
| MariaDB Server and client tools | GNU GPL version 2; see `mysql/COPYING`, `mysql/THIRDPARTY` and upstream notices for bundled libraries. | [MariaDB release archives and matching source tarballs](https://archive.mariadb.org/), [source repository](https://github.com/MariaDB/server) |
| phpMyAdmin and its bundled dependencies | GNU GPL version 2, or any later version, for phpMyAdmin; see `phpmyadmin/LICENSE` and the dependency notices in the distribution. | [phpMyAdmin releases and source distributions](https://www.phpmyadmin.net/downloads/), [source repository](https://github.com/phpmyadmin/phpmyadmin) |
| Microsoft Visual C++ runtime DLLs | Microsoft proprietary redistributable software; redistribution is subject to Microsoft's Visual Studio license and applicable redistributable terms. | [Visual C++ Redistributable](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist), [Redistributing Visual C++ files](https://learn.microsoft.com/en-us/cpp/windows/redistributing-visual-cpp-files) |
| Mozilla CA certificate bundle (`php/cacert.pem`) | Mozilla Public License 2.0; see the notice embedded in the bundle. | [curl CA Extract](https://curl.se/docs/caextract.html), [Mozilla source data](https://searchfox.org/mozilla-central/source/security/nss/lib/ckfw/builtins/certdata.txt) |

When distributing a package, provide the corresponding sources required by the applicable component licenses for the exact versions in `BUILD-INFO.txt`. The upstream links identify those sources; this notice does not replace redistribution obligations. Legacy packaging is a separate compatibility mode and uses the original user-supplied USBWebserver distribution under its own terms. SimpleWAMP's `--launcher new` package does not use or include it.
