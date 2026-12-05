# SPEC dodatek R3 (SimpleWAMP)

Stav: **koncept koordinátora, 5. 12. 2026**, vychází z rozhodnutí uživatele po ručním testu (`runs/R3/USER-REPORT.md`). Původní `docs/SPEC-launcher-v1.md` (SHA-256 `ff51f07868aba81ad8bb824c021b3802aaac957c139d32bf918efeb93361c39b`) zůstává beze změny. Dodatek doplňuje a v uvedených bodech **nahrazuje** SPEC; při rozporu platí dodatek.

## A. Odchylky už provedené v R3a (rozhodnutí uživatele)
- **D-R3-1 (mění F-6 „Uložení přegeneruje konfigurace a restartuje servery, které běží“):** změna restartuje jen to, co se opravdu změnilo: port nebo kořen Apache → Apache; port MariaDB → MariaDB; jazyk, motiv, tray a automatický start → žádný restart. Důvod: zbytečné restarty a překreslování.
- **D-R3-2 (mění F-9):** PHP-viditelné cesty v cestě s diakritikou: nejdřív ASCII alias 8.3, pak ASCII junction (`%LOCALAPPDATA%\SimpleWAMP-links-…`, vlastník + chráněná ACL, odkaz se při ukončení odstraní, cíl se nikdy nemaže), jinak varování. Důvod: PHP `extension_dir` s diakritikou nenačte rozšíření (mysqli).
- **D-R3-3 (upřesňuje F-2):** stav MariaDB se sleduje bez zbytečné TCP sondy (bez „aborted connection“ v logu); běžící proces s neodpovídajícím portem je žlutý, ne červený; červená = proces neběží. Přechody: 3 po sobě jdoucí neúspěšné sondy ven ze zelené, 2 úspěšné zpět.
- **D-R3-4 (upřesňuje F-6):** motiv „systém“ sleduje `AppsUseLightTheme` i za běhu.

## B. Nový vzhled (R3b) – mění D-2 a F-6 (rozhodnutí uživatele 5. 12. 2026, po výběru z předvedených návrhů)

Závazný návrh: `runs/R3/preview/` – **varianta V2 „Lišta“** (`index.html` = v8, poznámky a tokeny v `DESIGN-NOTES.md`, sekce v7 a v8). Při rozporu mezi textem tohoto dodatku a návrhem platí tento text.

- **D-R3-5 (mění D-2 „rozložení jako originál“):** okno má úzkou svislou ikonovou lištu vlevo (cca 52 px: Přehled, Nastavení, O programu, tooltip s názvem, vybraná položka jako indigová pilulka) místo textového menu; obsah tvoří zaoblené karty, ploché prvky, písmo Segoe UI Variable (náhradně Segoe UI), vlastní kreslení ve WinForms. Cílová velikost cca 520 × 330 px při 100 % (přesně podle návrhu V2). Světlý motiv: klidné plné pozadí (stránka `#F1F4F8`, karty `#FFFFFF`), bez přechodů, skla a rozostření.
- **D-R3-6:** bez velkých titulků stránek a bez nadpisu „Lokální server“; malé popisky sekcí. V titulní liště je malý souhrnný čip („Vše běží“, „1 z 2 běží“). O programu: karta s logem, názvem, verzí a popisem, seznam komponent, licence a odkaz na GitHub.
- **D-R3-7 (mění F-6 „Uložení …“):** žádné tlačítko Uložit. Přepínače a výběry se použijí ihned; port a kořen webu po Enter nebo ztrátě fokusu, jen platná hodnota (port 1–65535, rozdílné porty; kořen existující složka). Neplatná hodnota: červený rámeček a jednořádková hláška, nic se neaplikuje. Po použití se vpravo zobrazí zeleně „Použito“ / „Platná změna“; při restartu „Restartuji Apache…“ (jen dotčená služba). Hlášení je zarovnáno doprava.
- **D-R3-8:** ikony: Nastavení = ozubené kolo (cog), Otevřít localhost = globus; vlastní monoline SVG → `GraphicsPath` (D-4: nic z originálu a žádné ochranné známky; Apache = neutrální ikona serveru, ne pírko).
- **D-R3-9 (požadavek na kvalitu):** první vykreslení okna musí být správné bez „refreshe“ (uživatel viděl prázdné řádky a uříznuté comboboxy po prvním startu při svém DPI). Layout nesmí záviset na AutoScale dohadech; kreslení deterministické při 100/125/150/175/200 % a PerMonitorV2; CI pořizuje snímky skutečného okna při prvním startu.
- **D-R3-10 (konflikt portu):** ukazuje se přímo v kartě dotčené služby (jantarový okraj a jedna řádka „Port 8080 používá proces.exe (PID n)“ + tlačítko Změnit port, které přejde do Nastavení na pole portu) a jantarová tečka u ikony Nastavení. Žádný pruh přes celou stránku.
- **D-R3-11 (tmavý motiv):** výchozí odstín „Střední“ z `DESIGN-NOTES.md` v8 (stránka ≈ `#262A32`, karta ≈ `#30353F`, lišta ≈ `#21252C`, okraj ≈ `#444B58`), kontrast text ≥ 4,5:1, hranice ovládacích prvků ≥ 3:1. Přepínač odstínů v aplikaci není nutný (jen případně jako skrytá volba v `simplewamp.ini`).
- **D-R3-12 (port DB):** změna portu MariaDB restartuje také Apache (ladně), aby PHP (`mysqli.default_port`) nedrželo starý port (rozhodnutí uživatele R-2).
- **D-R3-13 (verze komponent):** verze komponent v O programu se zjišťují **ze skutečných souborů** (Apache, PHP, MariaDB z verze exe, phpMyAdmin z `RELEASE-DATE-*`, VC++ runtime z DLL); `BUILD-INFO.txt` je jen záložní zdroj. Po ruční výměně komponenty se tedy zobrazí nová verze (rozhodnutí uživatele: ruční výměna komponent musí fungovat).
- **D-R3-14 (logo):** logo „W“ z konceptu se pro tray nehodí; logo a ikony tray (tři stavy) se volí podle studie `runs/R3/logo/` (původní tvorba, SVG → PNG/ICO při buildu); uživatel logo schvaluje samostatně.

## B2. Plánované funkce mimo R3b (rozhodnutí uživatele)
- **Kontrola verzí (etapa A, kolo R4, chce určitě):** volitelná (výchozí vypnutá, uživatel zapíná) kontrola `components.json` z GitHub Releases (verze, URL, SHA-256) pro komponenty i aplikaci; v O programu „dostupná verze X“ + odkaz; bez stahování a instalace. Release workflow vyrobí manifest a balíčky ošetřených komponent.
- **Updater (etapy B a C, později, ne priorita):** stažení balíčku komponenty s ověřením SHA-256, výměna jen programových složek (nikdy `data/`, `root/`, `settings/`), rollback; jen patch verze v rámci větve (PHP 8.4.x, MariaDB 11.4.x, Apache 2.4.x). Aktualizace samotného exe později.
- **Ruční výměna komponent (priorita teď):** README popisuje postup; spouštěč při startu kontroluje přítomnost a použitelnost komponent (`httpd.exe`, `php.exe`, `mariadbd.exe`, …) a hlásí srozumitelně; verze se čtou ze souborů (D-R3-13).

## C. Známé neukončené body
- AC-6 (hláška obsazeného portu v GUI) a AC-10 (skutečné DPI) ověřuje ručně uživatel.
- Port DB se mění bez restartu Apache: `mysqli.default_port` v načteném `php.ini` zůstane starý (phpMyAdmin si port čte sám, README to uvádí). Rozhodnutí o restartu Apache při změně DB portu: čeká na uživatele (otázka R-2 z review R3a).
- Odložené z review R3a (do R3b): neočekávané výjimky při vytváření aliasu nesmí shodit start; modální varování nesmí blokovat Ukončit; oprava prázdné složky/zbloudilého junctionu po pádu; CI test skutečné změny portu/kořene; převzít testerovy doplňkové testy do repozitáře.
