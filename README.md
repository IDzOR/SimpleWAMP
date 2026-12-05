# SimpleWAMP (dříve USBWebserver modern)

Sestavovací skript, který vezme původní **USBWebserver 8.6** a nahradí jeho
zastaralé komponenty (rok 2013) aktuálními oficiálními x64 buildy. Do balíku
jde jen to, co komponenty opravdu potřebují (spočítané závislosti DLL).
Původní `usbwebserver.exe` zůstává beze změny. Binárky se přejmenují na
`httpd_usbwv8.exe` / `mysqld_usbwv8.exe`, které exe spouští.

| Komponenta | Zdroj | Ověření |
|---|---|---|
| Apache 2.4 Win64 | apachelounge.com | SHA-256 z `.zip.txt` |
| PHP 8.x TS x64 | windows.php.net `releases.json` | SHA-256 |
| MariaDB LTS winx64 + Linux bintar (stejná verze) | downloads.mariadb.org REST | SHA-256 |
| phpMyAdmin 5.2 | phpmyadmin.net | SHA-256 |
| cacert.pem | curl.se | SHA-256 |
| VC++ runtime 14.x (app-local DLL) | aka.ms/vc14/vc_redist.x64.exe | hash Microsoft nezveřejňuje, zapisuje se do BUILD-INFO |

## Použití (Linux, Python 3.10+, jen stdlib)

```bash
python3 build.py --usbw-zip "USBWebserver v8.6.zip"     # -> dist/<název>/ + dist/<název>.zip
python3 tests/test_linux.py dist/<název>                 # smoke test na build hostu
```

Nastavení (verze, rozšíření PHP, moduly Apache, jazyky phpMyAdmin, heslo root)
jsou na začátku `build.py`. Šablony konfigurací jsou v `templates/`.

## Co build kontroluje
- SHA-256 stažených balíků
- že každá DLL importovaná libovolným exe/dll/so v balíku je přibalená, nebo je systémová DLL Windows
- že přibalený VC++ runtime je ≥ nejnovější verzi linkeru v balíku
- datový adresář MariaDB: inicializace Linux buildem stejné verze, login root/usbw přes TCP
- syntaxe šablony php.ini a config.inc.php (host PHP)

`tests/test_linux.py` navíc spustí MariaDB nad zabaleným datovým adresářem,
přihlásí se do phpMyAdmin (cookie auth), vykreslí `root/index.php` a projede
`settings/httpd.conf` přes `apache2 -t` (s namapováním řádků, které existují jen na Windows).

**Na Windows se netestuje.** Viz kontrolní seznam v BUILD-INFO.txt / v chatu.

## Soubory
- `build.py`: sestavení
- `peimports.py`: tranzitivní závislosti PE importů (import + delay-import tabulky)
- `cab.py`: minimální rozbalovač MS-CAB (MSZIP), slouží k vytažení VC++ DLL z vc_redist
- `templates/`: šablony `settings/httpd.conf`, `my.ini`, phpMyAdmin `config.inc.php` a README do balíku
