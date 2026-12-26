# Changelog

Notable changes are recorded here. Versions use `MAJOR.MINOR.PATCH`: PATCH for
fixes or small changes, MINOR for new features, and MAJOR for incompatible
changes. Versions before 1.0.0 are part of the development series.

## [0.6.0]

### Added

- **PHP versions** page: download PHP 5.6 to 8.6, switch all sites between them and delete the ones you no longer need. SimpleWAMP connects to the internet only after you click **Download**.
- Versions without security support are listed separately and meant only for testing old sites. A version moves there by itself when its support ends. PHP 5.6 to 7.1 come with phpMyAdmin 4.9.
- PHP is recognized by its files in any folder of `components`. An unmodified x64 Thread Safe archive from php.net works without manual changes.
- Two switches for old sites: **Show PHP errors** keeps errors only in the log when off, and **MariaDB strict mode** accepts inexact values when off.

### Changed

- The packaged PHP is in `components/php-8.4`, next to the versions you download. One `php.ini` template serves all of them.
- **Overview** shows the PHP version in use and its architecture (x64).
- If Apache does not start with the selected PHP, the previous version is restored.
- Errors appear inside the window instead of a dialog that blocked the whole launcher until it was confirmed.

### Fixed

- Stopping Apache no longer waits up to 15 seconds for a connection that a browser keeps open, and no longer reports it as an error.

## [0.5.2]

### Changed

- PHP can be replaced with another branch from 8.3 to 8.6 without editing the Apache configuration. The PHP folder now names its own libraries in `httpd-php.conf`.
- phpMyAdmin settings moved to `app/settings/phpmyadmin.php`, so replacing phpMyAdmin no longer loses them.
- The start page lists the sites and files in the web root and shows `phpinfo()` in a collapsible section. Its versions come from the installed components.

### Fixed

- Every extracted package creates its own phpMyAdmin cookie key on first start. The key used to be the same in all downloads of a version.
- The package contains the `phpmyadmin` database, so phpMyAdmin no longer reports missing configuration storage. With databases copied from an older version, create it once from the link in that message.
- A component can be replaced while SimpleWAMP is open and its servers are stopped. Starting a server now recreates its configuration, and **About** shows the new version.

## [0.5.1]

First public release.

### Added

- A portable local WAMP environment with Apache, PHP, MariaDB and phpMyAdmin. Extract the package and run the launcher; nothing is installed.
- Start, stop and restart each service. The tray icon uses colours to show service state, and the Logs menu opens component and launcher logs.
- Light and dark themes, Czech and English, and automatically applied settings. Ports are confirmed explicitly and checked live for conflicts; the web root can be selected in Settings.
- Drag the window from non-interactive areas. The About page shows the launcher version and copyright.
