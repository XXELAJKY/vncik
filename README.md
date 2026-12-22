# Via.VNC

Lokálny správca vzdialených pripojení pre Windows a macOS. Pripája sa na existujúce TightVNC servery (a na Zdieľanie obrazovky v macOS).

**Stav:** verzia 0.3 na testovanie. Pripojenie je overené proti TightVNC a TigerVNC serveru na Linuxe; TightVNC server na Windows, macOS a import skutočného exportu z RealVNC ešte overené neboli.

## Ako vyskúšať
1. Stiahnite zostavenie z karty **Actions** (posledný úspešný beh *build*, časť *Artifacts*).
2. Windows: rozbaľte a spustite `Via.VNC.exe`. macOS: rozbaľte vnútorný ZIP a `Via.VNC.app` presuňte do Aplikácií.
3. Program nie je podpísaný certifikátom, preto ho systém pri prvom spustení zablokuje. Windows: *Viac informácií → Aj tak spustiť*. macOS: *Nastavenia → Súkromie a bezpečnosť → Aj tak otvoriť*.

Prehliadač vzdialenej plochy je súčasťou programu, nič ďalšie netreba inštalovať. Na klientskych počítačoch beží TightVNC server. Na Macu treba v Zdieľaní obrazovky povoliť prístup s VNC heslom.

**Rýchle pripojenie:** hore zadajte IP alebo názov počítača a stlačte *Pripojiť*. Adresu potom uložíte tlačidlom *Pridať do zoznamu* v okne relácie alebo neskôr z *Histórie*.

**Windows na ARM:** stiahnite zostavenie `Via.VNC-win-arm64`, pre bežné počítače `win-x64`.

Neočakávané chyby sa zapisujú do súboru `chyby.log` (Windows: `%LOCALAPPDATA%\ViaVnc`).

Kto chce, môže popri vstavanom použiť vlastný nainštalovaný TightVNC Viewer (na Macu TigerVNC Viewer): nájde sa sám alebo sa vyberie tlačidlom *Nastaviť TightVNC…*, a potom pribudne tlačidlo *Otvoriť cez TightVNC Viewer*.

Heslo sa neukladá na disk (voliteľne sa pamätá do zatvorenia programu). Spojenie nie je šifrované. Schránka a prenos súborov zatiaľ nie sú.

## Vývoj
`dotnet test tests/ViaVnc.Tests` a `dotnet run --project src/ViaVnc.App` (.NET 10).

- [Návrh riešenia](docs/navrh.md)
- Návrh obrazoviek: [konzola](docs/dizajn/konzola.png), [relácia](docs/dizajn/relacia.png), [súhlas](docs/dizajn/suhlas.png)

## Pravidlá repozitára
Repozitár je verejný. Nepatria sem názvy organizácií, mená osôb, skutočné názvy počítačov, IP adresy, heslá ani exporty zoznamov. V príkladoch a testoch sa používajú iba vymyslené údaje (`PC-DEMO-01`, `192.0.2.0/24`).
