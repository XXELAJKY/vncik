# Návrh riešenia

## Cieľ
Lokálny program pre Windows a macOS bez vlastného servera a bez platených licencií: zoznam počítačov, lokálna databáza, import a export. Pripojenie na existujúce TightVNC servery.

## Ako to funguje
- Technik vyberie počítač a Via.VNC zobrazí jeho plochu vo vlastnom okne (vstavaný klient protokolu VNC).
- Na klientskych počítačoch beží TightVNC server; na strane technika sa nič ďalšie neinštaluje.
- Voliteľne sa dá spojenie otvoriť vo vlastnom TightVNC Vieweri (na Macu TigerVNC).
- Vstavaný prehliadač je zatiaľ bez prenosu súborov a schránky.
- Ovládaný Mac potrebuje zapnuté Zdieľanie obrazovky.

## Funkcie
| Funkcia | Riešenie | Etapa |
| --- | --- | --- |
| Zoznam počítačov a oddelenia | názov, adresa, port, systém, miestnosť, poznámka | 1 |
| Vyhľadávanie, obľúbené, nedávne | v programe | 1 |
| Databáza | SQLite v profile používateľa | 1 |
| Import a export | export z RealVNC (`.vnc`), CSV, JSON; bez hesiel | 1 |
| Heslá | nepovinne v úložisku systému, nie v databáze | 1 |
| História pripojení | čas, počítač, dôvod | 1 |
| SSH tunel | voliteľné šifrovanie | 2 |

## Obmedzenia
- Bez servera sa zoznam medzi technikmi nesynchronizuje, práva sa neriadia centrálne a miestna história nie je auditom.
- Klasické VNC pripojenie TightVNC 2 nie je okrem prihlásenia šifrované.

## Architektúra
C#, .NET 10 a Avalonia (jeden kód pre Windows aj macOS), SQLite, priame pripojenie na port 5900 alebo nastavený port.

## Etapy
0. Overiť pripojenie z Windows a macOS na existujúci TightVNC server.
1. Zoznam, databáza, import a export.
2. SSH tunel a ďalšie zabezpečenie.

## Otvorené otázky
- Verzia TightVNC na počítačoch.
- Štruktúra exportu z RealVNC.
- Treba ovládať aj Mac počítače a prenášať súbory z Macu?
