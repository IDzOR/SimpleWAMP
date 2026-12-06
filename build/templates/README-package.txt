JAK TO SPUSTIT
-------------
1. Rozbalte složku kamkoli (disk, USB). Cesta smí obsahovat mezery,
   NE diakritiku (omezení původního usbwebserver.exe - ANSI cesty).
2. Spusťte usbwebserver.exe.
3. Web:         http://localhost:8080/       (soubory do složky root\)
   phpMyAdmin:  http://localhost:8080/phpmyadmin/
   MySQL:       127.0.0.1:3307, uživatel root, heslo simplew

Porty a kořenový adresář se mění v usbwebserver.exe (Settings) nebo
v settings\usbwebserver.ini.

CO JE JINAK NEŽ V PŮVODNÍ 8.6
------------------------------
- Komponenty jsou 64bitové a aktuální (verze viz výše). usbwebserver.exe
  je původní 32bitový - na Windows 10/11 x64 běží bez problémů.
- Místo MySQL 5.6 je MariaDB (kompatibilní, phpMyAdmin i PHP mysqli/PDO
  fungují stejně).
- Apache i MariaDB poslouchají jen na 127.0.0.1 (žádný dotaz firewallu,
  nejsou vidět ze sítě). Přístup ze sítě: settings\httpd.conf (Listen)
  a settings\my.ini (bind-address).
- PHP 8: rozšíření mysql_* (mysql_connect...) už neexistuje, jen mysqli
  a PDO. Stará PHP 5 aplikace může vyžadovat úpravy.
- VC++ runtime je přibalený vedle exe, nic se neinstaluje.

ZNÁMÁ OMEZENÍ PŮVODNÍHO usbwebserver.exe
-----------------------------------------
- Při zavření ukončí MariaDB natvrdo (TerminateProcess). InnoDB se při
  dalším startu sama obnoví, ale před vytažením USB raději nejdřív
  zavřete aplikace, které do DB zapisují.
- Ukončuje procesy podle jména - neběžte dvě kopie současně.
- Při každém startu maže logy Apache (apache2\logs).

PŘECHOD DAT ZE STARÉ VERZE
--------------------------
Data MySQL 5.6 nekopírujte (mysql\data není přenositelný). Ve staré
verzi je exportujte přes phpMyAdmin (Export -> SQL) a v nové importujte.
Pro větší databáze: mysql\bin\mariadb.exe -h127.0.0.1 -P3307 -uroot -psimplew < dump.sql
