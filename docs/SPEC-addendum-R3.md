# SPEC dodatek R3 (SimpleWAMP)

Stav: **koncept koordinátora, 5. 12. 2026**, vychází z rozhodnutí uživatele po ručním testu (`runs/R3/USER-REPORT.md`). Původní `docs/SPEC-launcher-v1.md` (SHA-256 `ff51f07868aba81ad8bb824c021b3802aaac957c139d32bf918efeb93361c39b`) zůstává beze změny. Dodatek doplňuje a v uvedených bodech **nahrazuje** SPEC; při rozporu platí dodatek.

## A. Odchylky už provedené v R3a (rozhodnutí uživatele)
- **D-R3-1 (mění F-6 „Uložení přegeneruje konfigurace a restartuje servery, které běží“):** změna restartuje jen to, co se opravdu změnilo: port nebo kořen Apache → Apache; port MariaDB → MariaDB; jazyk, motiv, tray a automatický start → žádný restart. Důvod: zbytečné restarty a překreslování.
- **D-R3-2 (mění F-9):** PHP-viditelné cesty v cestě s diakritikou: nejdřív ASCII alias 8.3, pak ASCII junction (`%LOCALAPPDATA%\SimpleWAMP-links-…`, vlastník + chráněná ACL, odkaz se při ukončení odstraní, cíl se nikdy nemaže), jinak varování. Důvod: PHP `extension_dir` s diakritikou nenačte rozšíření (mysqli).
- **D-R3-3 (upřesňuje F-2):** stav MariaDB se sleduje bez zbytečné TCP sondy (bez „aborted connection“ v logu); běžící proces s neodpovídajícím portem je žlutý, ne červený; červená = proces neběží. Přechody: 3 po sobě jdoucí neúspěšné sondy ven ze zelené, 2 úspěšné zpět.
- **D-R3-4 (upřesňuje F-6):** motiv „systém“ sleduje `AppsUseLightTheme` i za běhu.

## B. Nový vzhled (R3b) – mění D-2 a F-6
- **D-R3-5 (mění D-2 „rozložení jako originál“):** levé menu Obecné / Nastavení / O programu zůstává, ale okno je kompaktní (cíl cca 500 × 306 px při 100 %), ploché prvky, zaoblení 6–8 px, písmo Segoe UI Variable (náhradně Segoe UI), světlý i tmavý motiv, vlastní kreslení ve WinForms. Závazný návrh: `runs/R3/preview/` (index.html, DESIGN-NOTES.md, tokeny barev a velikostí) po schválení verze v3 uživatelem.
- **D-R3-6:** bez nadpisů sekcí a stránek. Výjimky: O programu má hlavičku „SimpleWAMP + verze“ a jediný nadpis „Komponenty“.
- **D-R3-7 (mění F-6 „Uložení …“):** žádné tlačítko Uložit. Přepínače a výběry se použijí ihned; port a kořen webu po Enter nebo ztrátě fokusu, jen platná hodnota (port 1–65535, rozdílné porty; kořen existující složka). Neplatná hodnota: červený rámeček a jednořádková hláška, nic se neaplikuje. Po použití se vpravo zobrazí zeleně „Použito“; při restartu „Restartuji Apache…“ (jen dotčená služba). Hlášení je zarovnáno doprava.
- **D-R3-8:** ikony: Nastavení = ozubené kolo (cog), Otevřít localhost = globus; vlastní monoline SVG → `GraphicsPath` (D-4: nic z originálu).
- **D-R3-9 (požadavek na kvalitu):** první vykreslení okna musí být správné bez „refreshe“ (uživatel viděl prázdné řádky a uříznuté comboboxy po prvním startu při jeho DPI). Layout se nesmí opírat o AutoScale dohady; kreslení musí být deterministické při 100/125/150/175/200 % a PerMonitorV2; CI pořídí snímky skutečného okna při prvním startu.

## C. Známé neukončené body
- AC-6 (hláška obsazeného portu v GUI) a AC-10 (skutečné DPI) ověřuje ručně uživatel.
- Port DB se mění bez restartu Apache: `mysqli.default_port` v načteném `php.ini` zůstane starý (phpMyAdmin si port čte sám, README to uvádí). Rozhodnutí o restartu Apache při změně DB portu: čeká na uživatele (otázka R-2 z review R3a).
- Odložené z review R3a (do R3b): neočekávané výjimky při vytváření aliasu nesmí shodit start; modální varování nesmí blokovat Ukončit; oprava prázdné složky/zbloudilého junctionu po pádu; CI test skutečné změny portu/kořene; převzít testerovy doplňkové testy do repozitáře.
