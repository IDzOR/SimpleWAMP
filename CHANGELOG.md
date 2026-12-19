# Changelog

Notable changes are recorded here. Versions use `MAJOR.MINOR.PATCH`: PATCH for
fixes or small changes, MINOR for new features, and MAJOR for incompatible
changes. Versions before 1.0.0 are part of the development series.

## [0.5.1]

First public release.

### Added

- A portable local WAMP environment with Apache, PHP, MariaDB and phpMyAdmin. Extract the package and run the launcher; nothing is installed.
- Start, stop and restart each service. The tray icon uses colours to show service state, and the Logs menu opens component and launcher logs.
- Light and dark themes, Czech and English, and automatically applied settings. Ports are confirmed explicitly and checked live for conflicts; the web root can be selected in Settings.
- Drag the window from non-interactive areas. The About page shows the launcher version and copyright.
