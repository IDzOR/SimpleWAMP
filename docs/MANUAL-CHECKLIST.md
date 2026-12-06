# Ruční ověření SimpleWAMP na Windows (V2 „Lišta“)

Testujte v čisté kopii balíku, ne ve složce se svými weby nebo databází. Na konci dokumentu je tabulka výsledků: ke každému kroku napište **PASS** (funguje), **FAIL** (nefunguje) nebo **N/A** (např. nemáte druhý monitor). U každé chyby popište, co se stalo, a přiložte snímek nebo log `logs\simplewamp.log`. Hotovou tabulku zkopírujte do odpovědi.

## Kde co v okně najdete

Okno SimpleWAMP má dole společnou stavovou lištu s přehledem („Vše běží“ / „X z 2 běží“) a vlevo úzkou svislou lištu se třemi ikonami stránek:
- **Přehled** (horní ikona mřížky) — karty **Apache** a **MariaDB** (stav, port, Spustit / Zastavit, u Apache i restart) a čtyři rychlé dlaždice (**Otevřít localhost**, **phpMyAdmin**, **Složka root**, **Logy**).
- **Nastavení** (prostřední ikona ozubeného kola) — porty Apache a MariaDB, **Vzhled** (Motiv, Jazyk), **Chování** (čtyři přepínače) a **Kořen webu** (pole cesty + **Procházet…**). Nastavení **nemá potvrzovací tlačítko**: přepínače a rozbalovací seznamy se použijí okamžitě; porty a kořen webu se při psaní kontrolují („Platná změna“ zeleně, chyba červeně) a použijí se po stisku **Enter** nebo po opuštění pole. Průběh ukazuje pravý spodní stavový řádek (**Restartuji …** → **Použito**).
- **O programu** (spodní ikona „i“) — logo, verze spouštěče, skutečné verze komponent ze souborů balíku, licence a tlačítko **GitHub**.

---

## 0. Příprava balíku a snímků

1. Použijte předaný ZIP balík SimpleWAMP (uložte jej například do složky **Stažené soubory** jako `SimpleWAMP.zip`; máte-li jiný název souboru, upravte první řádek příkazu níže). Zapište název balíku / označení verze od koordinátora.
2. V nabídce Start otevřete **PowerShell** (bez oprávnění správce). Vložte blok níže a stiskněte Enter. Vytvoří dvě čisté testovací kopie: hlavní kopii v cestě s mezerami a druhou kopii v cestě s českou diakritikou.

   ```powershell
   $zip = Join-Path $HOME 'Downloads\SimpleWAMP.zip'
   $work = Join-Path $env:PUBLIC 'Documents\SimpleWAMP R3 test'
   if (!(Test-Path -LiteralPath $zip -PathType Leaf)) { throw "ZIP nenalezen: $zip" }
   if (Test-Path -LiteralPath $work) { throw "Zvolte novou testovací složku: $work" }
   Expand-Archive -LiteralPath $zip -DestinationPath $work
   $main = (Get-ChildItem -LiteralPath $work -Directory | Select-Object -First 1).FullName
   $accentedBase = Join-Path $work 'Složka Čeština'
   Expand-Archive -LiteralPath $zip -DestinationPath $accentedBase
   $accented = Join-Path $accentedBase (Split-Path -Leaf $main)
   Invoke-Item -LiteralPath $main
   ```

   Toto okno PowerShellu nechte otevřené. Pokud jej zavřete (např. při odhlášení), v novém okně znovu nastavte `$zip` a `$work` podle prvních dvou řádků a do `$main` a `$accented` zadejte celé cesty k již rozbaleným složkám s `SimpleWAMP.exe`. Balík znovu nerozbalujte.
3. Verzi Windows zjistíte přes **Win+R**, napište `winver` a stiskněte Enter.
4. Snímky obrazovky pořizujte pomocí **Win+Shift+S** (obdélníkový výřez — označte celé okno včetně titulku, u traye oblast u hodin). Klikněte na oznámení Výstřižků a snímek uložte přes **Ctrl+S** jako PNG. Nesnímejte hesla ani osobní údaje.
5. Před spuštěním zavřete případné jiné kopie SimpleWAMP pravým tlačítkem na ikoně v oznamovací oblasti (u hodin, případně pod šipkou `^` skrytých ikon) a volbou **Ukončit**. Křížek okna aplikaci ve výchozím nastavení jen skryje do oznamovací oblasti.

---

## 1. První spuštění, cesty s mezerami a PHP alias u diakritiky (AC-9)

1. **Český start:** V hlavní složce (`$main`) spusťte `SimpleWAMP.exe` dvojklikem. Na Windows s českým jazykem zobrazení (**Nastavení Windows → Čas a jazyk → Jazyk a oblast**) musí okno naběhnout česky na stránce **Přehled** bez prázdných řádků nebo uříznutých popisků. Na nečeských Windows označte krok 1.1 jako N/A.
2. **Cesta s mezerami:** Počkejte, až karty **Apache** a **MariaDB** ukážou zelený štítek **Běží** a spodní stavová lišta ukáže **Vše běží**. Klikněte na dlaždici **Otevřít localhost** (stránka zobrazí `PHP Version` s verzí) a na **phpMyAdmin** (přihlášení `root` / výchozí heslo `simplew`). Potom balík ukončete přes ikonu v oznamovací oblasti → **Ukončit**.
3. **Cesta s diakritikou a PHP alias:** Otevřete druhou kopii příkazem `Invoke-Item -LiteralPath $accented` a spusťte `SimpleWAMP.exe`. Spouštěč pro PHP automaticky použije ASCII alias (krátkou 8.3 cestu nebo NTFS junction v `AppData\Local`), takže **Apache, PHP (včetně mysqli), MariaDB i phpMyAdmin mají fungovat**. Zkontrolujte v `logs\simplewamp.log` řádek `PHP: using ASCII ...`. Pokud by na disku nebyl dostupný ani 8.3 název ani junction, nahoře v okně se zobrazí nemodální **pruh upozornění** (okno zůstává ovladatelné, neblokuje ukončení). Po kontrole druhou kopii ukončete a pokračujte v hlavní kopii (`$main`).

---

## 2. Obsazený port — inline karta konfliktu a červená ikona traye (AC-6)

1. V hlavní kopii znovu spusťte `SimpleWAMP.exe`, na stránce **Přehled** zastavte **Apache** i **MariaDB**. V **Nastavení** si poznamenejte původní port Apache (výchozí `8080`; pokud je jiný, upravte číslo v příkazu níže). V PowerShellu spusťte:

   ```powershell
   $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 8080)
   $listener.Start()
   Get-Process -Id $PID | Select-Object ProcessName, Id
   ```

2. Na stránce **Přehled** klikněte u Apache na **Spustit**. Zkontrolujte vše následující a pořiďte snímek `ac6-conflict-card.png`:
   - **Žádný blokující dialog nevyskočí.**
   - Karta **Apache** dostane **jantarový rámeček**, štítek **Port obsazený** a pod názvem ukáže krátkou hlášku tvaru `Port 8080 používá powershell.exe (PID <stejný PID>)` (nebo `pwsh.exe`).
   - Na levé liště se u ikony **Nastavení** (ozubené kolo) rozsvítí **jantarová tečka**.
   - Protože neběží žádný server a start Apache selhal, ikona v oznamovací oblasti se přepne do **červeného chybového stavu** (3 plné červené pruhy na průhledném pozadí; po najetí myší tooltip „Chyba: …“ s celým PID).
3. Klikněte na tlačítko **Změnit port** přímo v kartě Apache. Okno se musí přepnout na stránku **Nastavení** a **kurzor musí být přímo v poli Port Apache** s označeným číslem portu.
4. Vyzkoušejte i automatické použití změny na obsazený port. V PowerShellu spusťte `$listener.Stop()`, v Přehledu spusťte Apache a počkejte na zelené **Běží**. Pak v PowerShellu obsaďte port `8085`:

   ```powershell
   $listener8085 = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 8085)
   $listener8085.Start()
   ```

   Pokud Apache už běží na `8085` nebo příkaz vypíše, že je port obsazený, vyberte jiný volný port (např. `8086`) a používejte stejné číslo v příkazu i v Nastavení. Zadejte `8085` do pole **Port Apache** a stiskněte **Enter**. Stavový řádek musí ukázat **červenou chybu konfliktu** (nikdy zelené „Použito“!) a na Přehledu se ukáže jantarová karta.
5. V PowerShellu uvolněte zkušební port příkazem `$listener8085.Stop()`. Do pole **Port Apache** zadejte původní číslo (obvykle `8080`) a stiskněte Enter. Na Přehledu spusťte servery, které ještě neběží. Jantarová karta i tečka na ikoně Nastavení musí zmizet a **Otevřít localhost** musí fungovat.

---

## 3. Motivy, skutečné měřítko Windows a přesun mezi monitory (AC-10)

1. Kde měnit měřítko ve Windows: klikněte pravým tlačítkem na plochu → **Nastavení zobrazení** → vyberte testovaný monitor → **Měřítko a rozložení → Měřítko** (Windows 10: **Změnit velikost textu, aplikací a dalších položek**). Použijte standardní hodnoty **100 %**, **125 %**, **150 %**, **200 %**. Na konci obnovte své původní měřítko.
2. V SimpleWAMP otevřete **Nastavení → Vzhled → Motiv → Světlý** (použije se ihned, sledujte zelené **Použito**) a aplikaci ukončete.
3. Na každém z měřítek **100 %, 125 %, 150 %, 200 %** (měřítko měňte vždy při ukončeném SimpleWAMP):
   1. **Čerstvý start (světlý motiv):** spusťte `SimpleWAMP.exe`, počkejte na oba servery a vyfoťte **Přehled**, **Nastavení** a **O programu** (např. `prehled-light-150.png`, `nastaveni-light-150.png`, `o-programu-light-150.png`).
   2. **Přepnutí na Tmavý bez restartu:** v Nastavení zvolte **Motiv → Tmavý** (okamžitá změna včetně barvy titulku okna) a zkontrolujte všechny tři stránky.
   3. **Čerstvý start (tmavý motiv):** ukončete a znovu spusťte `SimpleWAMP.exe`; vyfoťte **Přehled** a **Nastavení** (např. `nastaveni-dark-150.png`). Poté přepněte zpět na **Světlý** a ukončete.
4. Na každém snímku zkontrolujte: žádné čtvercové podložky jiné barvy v rozích polí, seznamů a tlačítka **Procházet…** v Nastavení, žádný prázdný řádek, žádný uříznutý text (zvlášť „Jazyk“ / „Language“, „Motiv“ / „Theme“, všechny 4 přepínače, „Procházet…“, stavový řádek **Použito**), čitelnost v tmavém motivu a ostrost malé ikony v oznamovací oblasti při 150 % a 200 % (přiložte např. `tray-150.png`, `tray-200.png`).
5. **Jazyk a systémový motiv:** Po kroku 3.3 znovu spusťte SimpleWAMP. V **Nastavení → Vzhled** přepněte **Jazyk** na **English** (okamžitě se přeloží celé okno včetně lišty i menu traye; ověřte, že „Language“ a „Theme“ jsou celé), pak zpět na **Čeština**. Nastavte **Motiv → Podle systému** a bez ukončení SimpleWAMP přepněte režim aplikací ve Windows (**Nastavení Windows → Přizpůsobení → Barvy**). Okno i titulek musí změnit barvu. Pak vraťte svůj původní režim Windows.
6. **Přesun mezi monitory (máte-li dva monitory s různým měřítkem, jinak N/A):** Přetáhněte běžící okno SimpleWAMP z monitoru se 100 % na monitor se 150 % nebo 200 % a zpět. Okno se musí samo přepočítat, nic nesmí být uříznuté (ověřte dolní řádek **Nastavení** i dlaždice na **Přehledu**) a v `logs\simplewamp.log` se objeví záznam `DPI changed: ... client=WxH`.

---

## 4. Oznamovací oblast (5 stavů ikony), zavírání a ukončení

1. **Příkazy a všech 5 stavů ikony traye:** Klikněte pravým tlačítkem na ikonu a ověřte položky **Otevřít localhost, phpMyAdmin, Složka root, Spustit vše, Zastavit vše, Zobrazit, Ukončit**. Všech 5 stavů používá stejný tvar (3 plné pruhy na průhledném pozadí) a liší se barvou pruhů a tooltipem po najetí myší:
   - **Vše běží (zelená):** oba servery běží; tooltip „SimpleWAMP – Vše běží“.
   - **Částečně (jantarová):** zastavte jen MariaDB; tooltip „SimpleWAMP – Běží jen část serverů“.
   - **Zastaveno (tyrkysový, modrý a fialový pruh – jako ikona aplikace):** zastavte oba servery; tooltip „SimpleWAMP – Vše zastaveno“.
   - **Přechod (modrá):** krátce během spouštění nebo zastavování; tooltip „SimpleWAMP – Spouští / zastavuje se…“.
   - **Chyba (červená):** ověřeno v kroku 2.2 (oba zastaveny + neúspěšný start na obsazený port); tooltip „Chyba: …“ s celým PID nebo „SimpleWAMP – Chyba – nic neběží“.
2. **Skrytí do traye a jedno spuštění:** Pokud servery po kroku 4.1 neběží, zvolte **Spustit vše**. Se zapnutým **Zavírat do traye** a běžícími servery klikněte na křížek okna. Okno zmizí, localhost dál funguje. Vyzkoušejte postupně **Zobrazit** z menu traye, dvojklik na ikonu a druhé spuštění `SimpleWAMP.exe`. Vždy se otevře původní okno a PID procesů se nezmění:

   ```powershell
   Get-CimInstance Win32_Process -Filter "Name='SimpleWAMP.exe' OR Name='httpd.exe' OR Name='mariadbd.exe'" |
     Where-Object { $_.ExecutablePath -and $_.ExecutablePath.StartsWith($main + '\', [StringComparison]::OrdinalIgnoreCase) } |
     Select-Object Name, ProcessId
   ```

3. **Minimalizovaný start a čisté ukončení:** V Nastavení zapněte **Spouštět minimalizovaně** (auto-apply), ukončete a znovu spusťte `SimpleWAMP.exe`. Okno zůstane skryté, ikona se objeví a dvojklik okno otevře. Potom volbu vypněte. Po kliknutí na **Ukončit** musí zmizet procesy (příkaz výše nevypíše nic) i ikona (i pod šipkou skrytých ikon — zbylá „ghost“ ikona je FAIL) a v `mysql\data\mysql_error.log` přibude `Shutdown complete`. Vypněte **Zavírat do traye** a ověřte, že křížek aplikaci zcela ukončí.
4. **Odhlášení / vypnutí Windows (nechte až na konec):** Při běžících serverech testovací kopie se normálně odhlaste nebo vypněte Windows (nejprve zavřete vlastní rozdělanou práci). Windows nemají zůstat viset. Po novém přihlášení zkontrolujte konec logu MariaDB a poznamenejte, zda proběhl `Shutdown complete` bez `Starting crash recovery`:

   ```powershell
   Get-Content -LiteralPath "$main\mysql\data\mysql_error.log" -Tail 30
   ```

---

## 5. Auto-apply nastavení, validace kořene webu a logy

1. **Validace portů:** Znovu spusťte SimpleWAMP. V **Nastavení** napište do Port Apache stejné číslo jako MariaDB (např. `3307`) a pak neplatné číslo (`65536`). Pole dostane červený rámeček, dole se zobrazí srozumitelná červená hláška a soubor `settings\simplewamp.ini` se nezmění. Přejděte klávesou Tab na jiné pole: původní uložený port se sám obnoví, červený rámeček zmizí a hláška „Neplatná hodnota – vráceno …“ po cca 4 sekundách zhasne.
2. **Validace kořene webu:** Smažte obsah pole **Kořen webu** a stiskněte Enter — po dobu fokusu zůstane červená chyba („Kořen webu nesmí být prázdný“) a nic se neaplikuje. Klikněte na **Přehled**: upozornění o vrácení se zobrazí i tam; po návratu zkontrolujte původní kořen. Stejně musí být odmítnuta samotná složka balíku `{path}` i složky komponent (`{path}/mysql`, `{path}/settings`).
3. **Změna kořene webu a portů (včetně D-R3-12):** Vytvořte zkušební složku webu:

   ```powershell
   New-Item -ItemType Directory -Force -Path "$main\test-web", "$work\mimo-balik" | Out-Null
   Set-Content -LiteralPath "$main\test-web\index.html" -Value 'SimpleWAMP: test noveho korene'
   ```

   Vyberte přes **Procházet…** nejprve `mimo-balik` (v `settings\simplewamp.ini` se objeví celá cesta), pak `test-web` (`root_directory={path}/test-web`). Apache se ladně znovunačte, zobrazí nový obsah a MariaDB se nerestartuje.
   S běžícím Apache i MariaDB změňte **Port MariaDB** na jiný volný (např. `3308`) + Enter: MariaDB se restartuje na novém portu a **Apache provede ladný reload**, takže PHP i phpMyAdmin hned fungují proti novému portu DB. Poté vyzkoušejte změnu **Port Apache** (např. `8081` + Enter): restartuje se jen Apache, **Otevřít localhost** otevře nový port. Nakonec vraťte výchozí porty (`8080`, `3307`) a kořen `{path}/root`.
4. **Logy:** Na stránce **Přehled** klikněte na dlaždici **Logy** a vyzkoušejte jednotlivé položky (chybový/přístupový log Apache, PHP error, MariaDB error, konzolové logy, Log SimpleWAMP). Otevře se výchozí editor nebo informativní hláška, pokud log ještě nevznikl.

---

## 6. Ruční výměna komponent a verze ze souborů (D-R3-13)

1. Otevřete stránku **O programu** a porovnejte zobrazené verze Apache, PHP, MariaDB a phpMyAdmin (verze se čtou přímo ze souborů balíku, bez koncového `.0` u čtyřdílných verzí typu `11.4.14`).
2. Ověřte, že v kořeni balíku leží soubory `README.md`, `THIRD-PARTY.md` a `LICENSE` a že `README.md` obsahuje kapitolu **Ruční výměna komponent**.
3. *(Volitelný test ruční výměny)*: Na oficiální stránce [phpMyAdmin Downloads](https://www.phpmyadmin.net/downloads/) stáhněte ZIP s jinou verzí z řady **5.2.x**. Ukončete SimpleWAMP, přejmenujte původní složku `phpmyadmin` na `phpmyadmin-zaloha` a vytvořte novou složku `phpmyadmin`. Obsah stažené verze rozbalte přímo do `phpmyadmin\`, tak aby `index.php` ležel v `phpmyadmin\index.php`, ne v další podsložce. Do nové složky zkopírujte ze zálohy svůj `config.inc.php` a znovu spusťte SimpleWAMP. Stránka **O programu** musí ukázat verzi právě rozbaleného phpMyAdmin. Nakonec SimpleWAMP ukončete, odstraňte zkušební `phpmyadmin` a přejmenujte zálohu zpět na `phpmyadmin`.

---

## 7. Nezapisovatelná kopie

1. Ukončete SimpleWAMP. Vytvořte samostatnou kopii na disku NTFS bez práva zápisu:

   ```powershell
   $lockedBase = Join-Path $work 'Bez zapisu'
   if (Test-Path -LiteralPath $lockedBase) { throw "Testovaci slozka uz existuje: $lockedBase" }
   Expand-Archive -LiteralPath $zip -DestinationPath $lockedBase
   $locked = (Get-ChildItem -LiteralPath $lockedBase -Directory | Select-Object -First 1).FullName
   $sid = [System.Security.Principal.WindowsIdentity]::GetCurrent().User.Value
   icacls.exe $locked /deny "*${sid}:(OI)(CI)W" /T
   if ($LASTEXITCODE -ne 0) { throw 'Nepodarilo se nastavit zakaz zapisu.' }
   ```

2. Ověřte zákaz příkazem `New-Item -ItemType File -Path "$locked\zapis-test.txt"` (musí skončit odepřeným přístupem; jinak označte krok 7 jako N/A). Spusťte `Start-Process -FilePath "$locked\SimpleWAMP.exe"`. Místo pádu má přijít srozumitelná hláška s cestou a radou k oprávněním. Pořiďte snímek `bez-zapisu.png`.
3. Úklid: nejprve odeberte zákaz `icacls.exe $locked /remove:d "*$sid" /T`, pak složku `Bez zapisu` smažte.

---

## Výsledky k vložení do odpovědi

- Předaný balík / revize:
- Verze Windows / jazyk zobrazení:
- Monitor(y) / měřítko / přílohy:

| Krok | PASS / FAIL / N/A | Poznámka nebo název snímku/logu |
|---|---|---|
| 1.1 První start na českých Windows (Přehled, bez ořezu) | | |
| 1.2 Cesta s mezerami: localhost, PHP a phpMyAdmin | | |
| 1.3 Cesta s diakritikou: PHP alias nebo nemodální pruh upozornění | | |
| 2.2 Obsazený port: jantarová karta, PID, tečka na Nastavení, červená ikona traye | | |
| 2.3 Tlačítko Změnit port přepne na Nastavení a zaostří pole portu | | |
| 2.4 Auto-apply na obsazený port: červená chyba (ne Použito) | | |
| 2.5 Uvolnění portu a úspěšný start obou serverů | | |
| 3.3 100 % – čerstvý start + přepnutí motivu (světlý i tmavý) | | |
| 3.3 125 % – čerstvý start + přepnutí motivu (světlý i tmavý) | | |
| 3.3 150 % – čerstvý start + přepnutí motivu (světlý i tmavý) | | |
| 3.3 200 % – čerstvý start + přepnutí motivu (světlý i tmavý) | | |
| 3.4 Ostrost ikony traye při 150 % a 200 % | | |
| 3.5 Přepnutí jazyka cs ↔ en (celé popisky) a systémový motiv | | |
| 3.6 Přesun okna mezi monitory s různým měřítkem (`DPI changed` v logu) | | |
| 4.1 Příkazy tray menu a všech 5 stavů ikony včetně tooltipů | | |
| 4.2 Křížek do traye, Zobrazit, dvojklik a druhé spuštění (stejné PID) | | |
| 4.3 Minimalizovaný start, čisté Ukončit bez „ghost“ ikony, vypnutí křížkem | | |
| 4.4 Odhlášení / vypnutí Windows s běžícími servery | | |
| 5.1 Zamítnutí neplatných a duplicitních portů | | |
| 5.2 Zamítnutí prázdného kořene webu, `{path}` a složek komponent | | |
| 5.3 Auto-apply kořene a portů (vč. reloadu Apache při změně portu MariaDB) | | |
| 5.4 Otevření logů přes dlaždici Logy | | |
| 6.1–6.3 O programu: verze ze souborů, přibalený README.md, ruční výměna | | |
| 7 Nezapisovatelná kopie: srozumitelná hláška | | |
