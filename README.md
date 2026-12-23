# Via.VNC

Lokálny správca vzdialených pripojení pre Windows a macOS. Pripája sa na existujúce TightVNC servery (a na Zdieľanie obrazovky v macOS).

**Stav:** verzia 0.6 na testovanie. Pripojenie je overené proti TightVNC a TigerVNC serveru na Linuxe; TightVNC server na Windows, macOS a import skutočného exportu z RealVNC ešte overené neboli.

## Ako vyskúšať
1. Stiahnite balík z [Vydaní](https://github.com/XXELAJKY/vncik/releases/latest): `Via.VNC-win-x64.zip`, `Via.VNC-win-arm64.zip` (Windows na ARM), `Via.VNC-osx-arm64.zip` alebo `Via.VNC-osx-x64.zip`.
2. Windows: rozbaľte do vlastného priečinka (napr. Dokumenty) a spustite `Via.VNC.exe`. macOS: rozbaľte a `Via.VNC.app` presuňte do Aplikácií.
3. Program nie je podpísaný certifikátom, preto ho systém pri prvom spustení zablokuje. Windows: *Viac informácií → Aj tak spustiť*. macOS: *Nastavenia → Súkromie a bezpečnosť → Aj tak otvoriť*.

**Aktualizácie:** pri spustení program zistí novú verziu na GitHube a v pätičke ponúkne tlačidlo *Nová verzia*. Na Windows ju sám stiahne, vymení a reštartuje sa; na macOS otvorí stránku na stiahnutie. Dá sa vypnúť v *Nastaveniach*.

**Nastavenia:** vzhľad Via alebo Microsoft 365, vlastný TightVNC Viewer, aktualizácie, úvodná obrazovka.

**Import z RealVNC:** *Importovať ▾ → Priečinok so súbormi .vnc…* načíta naraz všetky súbory .vnc v priečinku aj v podpriečinkoch (podpriečinok = oddelenie). Cez *Súbory…* sa dá vybrať viac súborov naraz (.vnc, .zip, .csv, .json). Počítač s rovnakou adresou a portom sa aktualizuje, nepridá sa druhýkrát. Heslá zo súborov sa nenačítavajú.

**Zoznam počítačov:** kliknutím na hlavičku stĺpca zoradíte A→Z, druhým Z→A, tretím zrušíte zoradenie (po slovensky, čísla podľa hodnoty, takže PC-2 je pred PC-10). Šírku stĺpca zmeníte ťahaním jeho okraja, poradie ťahaním hlavičky. Pravým klikom na hlavičku skryjete alebo zobrazíte stĺpce (aj Poznámku) alebo obnovíte pôvodné. Nastavenie si program pamätá.

**Rýchle pripojenie:** hore zadajte IP alebo názov počítača a stlačte *Pripojiť*. Adresu potom uložíte tlačidlom *Pridať do zoznamu* v okne relácie, v skupine *Nedávne* alebo v *Histórii*.

Neočakávané chyby sa zapisujú do súboru `chyby.log` (Windows: `%LOCALAPPDATA%\ViaVnc`).

Kto chce, môže popri vstavanom použiť vlastný nainštalovaný TightVNC Viewer (na Macu TigerVNC Viewer): nájde sa sám alebo sa vyberie v *Nastaveniach*, a potom pribudne tlačidlo *Otvoriť cez TightVNC Viewer*.

Heslo sa neukladá na disk (voliteľne sa pamätá do zatvorenia programu). Spojenie nie je šifrované. Schránka a prenos súborov zatiaľ nie sú.

## Vývoj
`dotnet test tests/ViaVnc.Tests` a `dotnet run --project src/ViaVnc.App` (.NET 10).

- [Návrh riešenia](docs/navrh.md)
- Návrh obrazoviek: [konzola](docs/dizajn/konzola.png), [relácia](docs/dizajn/relacia.png), [súhlas](docs/dizajn/suhlas.png)

## Pravidlá repozitára
Repozitár je verejný. Nepatria sem názvy organizácií, mená osôb, skutočné názvy počítačov, IP adresy, heslá ani exporty zoznamov. V príkladoch a testoch sa používajú iba vymyslené údaje (`PC-DEMO-01`, `192.0.2.0/24`).
