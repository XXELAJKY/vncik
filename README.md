# Via.VNC

Lokálny správca vzdialených pripojení pre Windows a macOS. Pripája sa na existujúce TightVNC servery (a na Zdieľanie obrazovky v macOS).

**Stav:** verzia 0.1 na testovanie. Skutočné pripojenie a import z RealVNC ešte neboli overené.

## Ako vyskúšať
1. Stiahnite zostavenie z karty **Actions** (posledný úspešný beh *build*, časť *Artifacts*).
2. Na počítači technika nainštalujte VNC prehliadač: TightVNC Viewer (Windows) alebo TigerVNC Viewer (macOS).
3. Windows: rozbaľte a spustite `Via.VNC.exe`. macOS: rozbaľte vnútorný ZIP a `Via.VNC.app` presuňte do Aplikácií.
4. Program nie je podpísaný certifikátom, preto ho systém pri prvom spustení zablokuje. Windows: *Viac informácií → Aj tak spustiť*. macOS: *Nastavenia → Súkromie a bezpečnosť → Aj tak otvoriť*.

Heslo si vyžiada VNC prehliadač, Via.VNC ho neukladá.

## Vývoj
`dotnet test tests/ViaVnc.Tests` a `dotnet run --project src/ViaVnc.App` (.NET 10).

- [Návrh riešenia](docs/navrh.md)
- Návrh obrazoviek: [konzola](docs/dizajn/konzola.png), [relácia](docs/dizajn/relacia.png), [súhlas](docs/dizajn/suhlas.png)

## Pravidlá repozitára
Repozitár je verejný. Nepatria sem názvy organizácií, mená osôb, skutočné názvy počítačov, IP adresy, heslá ani exporty zoznamov. V príkladoch a testoch sa používajú iba vymyslené údaje (`PC-DEMO-01`, `192.0.2.0/24`).
