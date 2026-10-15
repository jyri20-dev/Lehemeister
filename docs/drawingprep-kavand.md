# DrawingPrep: Calculaatori joonisepuhastaja korrastajas — kavand

Kuupäev: 09.10.2026, täiendatud 12.10.2026. Staatus: E0 ja E1 tehtud (versioon 1.3.0, CI roheline 09.10 ja 12.10); E2 tehtud (versioon 1.4.0, §11.3); E3a valmis (versioon 1.5.0, §11.4), CI kinnitus pärast push'i; E3b (Worker) ootab Calculaatori E4 sünkroonimist; E4 ootel.

## 1. Eesmärk

DXF korrastaja puhastab kliendijooniseid enne Calculaatorit. Calculaatori 2.7.27 puhastaja oskab joonisel rohkem: leiab mõõtkava joonise enda mõõtudest, eemaldab leheraami ja kirjanurga, valib põhivaate ning märkab, kui joonisel on mitu sarnast vaadet. Korrastaja seda ei tee. Kui korrastaja kustutab mõõdud enne Calculaatorit, kaob Calculaatori jaoks ka mõõtkava tõend: 1:6 joonis jõuab Calculaatorisse 6× liiga väikesena ja mitme vaatega joonisel võib valituks saada vale vaade.

Eesmärk on tuua Calculaatori puhastaja loogika korrastajasse nii, et:

1. korrastaja näeb joonise mõõtkava, raami, kirjanurga ja vaated **enne**, kui ta midagi kustutab;
2. hiljem saab korrastajast teha ka otse lõigatava detaili (režiim „lõikedetail“);
3. sama loogika on ühes kohas ning Calculaator ja korrastaja ei lahkne.

Edu mõõdud:

- iga etapp jõuab `main`-i rohelise GitHub Actionsi kontrolliga;
- E1 järel annab korrastaja sama joonise kohta samad mõõtkava- ja vaateotsused kui Calculaator 2.7.27;
- E1 ei muuda ühtegi korrastaja väljundfaili (DXF, PDF, detailifailid).

## 2. Otsused

| Otsus | Valik |
|---|---|
| Ülekandeviis | Calculaatori loogika tuleb **C# klassiteegina** `DrawingPrep` korrastaja lahendusse. VB-projektid viitavad sellele. Kasutajaliides jääb VB-sse. |
| Riskantne lugemine | DWG ja riskantsed DXF-id loetakse etapis E3b eraldi protsessis (`DrawingPrep.Worker`), millel on mälu- ja ajapiir. |
| Eksport | Calculaatori eksporti 1:1 üle ei tooda: see tükeldab kaared ja ringid polüjoonteks. Korrastaja täpsed kaared jäävad. |
| Teegi põhiallikas | **Calculaator** (kasutaja otsus 14.10.2026). Teek eraldatakse Calculaatoris konksudega teegiprojektiks `DrawingPrep.Core` (E4); korrastaja sünkroonib failid sealt muutmata kujul (`DrawingPrep/SOURCE.md`) ega muuda neid ise. |
| Tarne | Commit'id lähevad otse `main`-i, iga commit ehitub ja läbib kontrollid. Force-push'i ei tehta. |
| ACadSharp | 3.8.0 nagu korrastaja Core-is. Ühes protsessis saab olla ainult üks versioon. |

## 3. Ülesehitus

```
DxfSorter.sln
├─ DxfSorter.App          (VB, WinForms)   ── kasutab ──┐
├─ DxfSorter.Core         (VB, ilma teegita)            │
├─ DxfSorter.Prep         (VB, sild)       ── kasutab ──┤
├─ DxfSorter.Checks       (VB, konsool)    ── kasutab ──┤
├─ DrawingPrep/DrawingPrep.Core        (C#, net8.0) ◄───┘   Calculaatori 2.7.27 loogika
├─ DrawingPrep/DrawingPrep.Regression  (C#, konsool)        Calculaatori kontrollid teegi vastu
└─ DrawingPrep/DrawingPrep.Worker      (C#, exe, E3b)       DWG/DXF lugemine eraldi protsessis
```

### 3.1 `DrawingPrep.Core`

- `net8.0`, ilma WPF-ita; paketid ACadSharp 3.8.0 ja netDxf 2023.11.10.
- Failid tulevad Calculaatori commit'ist `bb7107b` (versioon 2.7.27) samade suhteliste nimedega:
  - `Core/` ← `src/Calculaator.Core/…` (mudelid: `Part`, `ContourInfo`, `DrawingContours`, `DxfParseResult`, `NestGeometry`, `Point2D` jt);
  - `Infra/` ← `src/Calculaator.Infrastructure/Services/…` (`DxfImportService`, `Dxf/DxfAsciiReader`, `Dxf/DxfContourBuilder`, `Dxf/DxfGeometryCollector`, `Dxf/DxfLayerPolicy`, `Dxf/CurveTessellation`, `DxfDimensionScaleService`, `DrawingFileAccess`, `BoxImportService`);
  - `App/` ← `src/Calculaator.App/Services/…` (`DrawingPreparationService`, `DrawingContourSelection`, `DrawingViewCandidate`, `DwgConversionService`, `DwgConversionChild`, `DwgDimensionScale`, `DwgScaleDecision`, `PreparedDxfExportService`).
- Nimeruumid jäävad Calculaatori omadeks (`FinestSteelCalculator.*`), et faile saaks sünkroonida muutmata kujul.
- Muudatused Calculaatori koodis on lubatud ainult siis, kui need on kirjas failis `DrawingPrep/SOURCE.md`. E1-s on neid kolm; need kehtivad, kuni Calculaator asendab need E4-s konksudega (§7), ja uusi korrastaja poolseid muudatusi ei tehta:
  1. `DrawingPreparationService.RenderPreview` (WPF-i eelvaade) on asendatud meetodiga, mis eelvaadet ei tee ega lisa hoiatust. Korrastajal on oma eelvaade.
  2. Calculaatori Pythoni varutee (`FindPython`, `AnalyzeWithWorkerAsync`) on välja lülitatud. Teek ei tohi otsida Calculaatori impordimootorit ega anda teadet „Setup-Import.cmd“.
  3. Calculaatori staatilise `AppLogger`-i asemel on teegis väike `AppLogger` (sama nimeruum ja need liikmed, mida teegi failid kasutavad). See kirjutab Calculaatoriga sama vorminguga logifaili, kui `LogFilePath` on määratud, ja annab iga rea edasi `Sink`-ile; korrastaja suunab `Sink`-i oma logisse (`Diagnostics`).
- `SOURCE.md` sisaldab lähte-commit'i, failide vastavust (Calculaatori tee → teegi tee), iga faili SHA256 ja muudatuste loetelu. Kontrollskript `DrawingPrep/Test-DrawingPrepSource.ps1` võrdleb räsisid (kõik `.cs`- ja `.csproj`-failid ning näidisjoonis); `-Update` keeldub, kui „ei“-rea fail on muutunud. CI jookseb skripti läbi, nii et märkamatut muudatust teegis ei jää.

### 3.2 Avalik kasutus (VB-st)

E1 kasutab ainult analüüsi:

```
DrawingPreparationService.AnalyzeAsync(path, …) → tulemus:
  Scale        (DwgScaleDecision: State = Ok | Check | Assumed | Conflict | Unknown, Factor, tõendid)
  Sheet        (leheraam leitud / eemaldatud, kirjanurgad)
  Views        (mitu sarnast mõõdetud vaadet → vaate valik vajalik)
  Contours     (puhastatud suletud kontuurid, valitud kontuurid)
  Diagnostics  (hoiatused, toetamata objektid)
```

Täpsed tüübinimed tulevad Calculaatori koodist (`PreparedDrawing`, `DwgScaleDecision`, `DwgScaleState`, `ViewCandidate`). Programmikood ei sõltu teegi sisemusest: `DxfSorter.App` kutsub teeki ainult projektist `DxfSorter.Prep` (VB-fail `DrawingPrepAnalysis.vb`, mis tagastab lihtsa tulemuse `DrawingPrepResult`). Kontrollid (`DxfSorter.Checks`) võivad teeki kasutada ka otse (nt `AppLogger`). Sild on eraldi projektis (E3a, Jüri soov 14.10), et `DxfSorter.Core` ei viitaks teegile ja Calculaator saaks hiljem kasutada eraldajat ilma teise `DrawingPrep.Core` koopiata; nii kasutajaliides kui ka `DxfSorter.Checks` saavad silda kasutada ja seda saab kontrollida ilma aknata.

### 3.3 `DrawingPrep.Worker` (E3b)

Väike C# exe, mis teeb DWG → DXF teisenduse ja vajadusel kogu analüüsi eraldi protsessis. Tal on mälupiir, failisuuruse piir ja ajapiir ning ta suhtleb JSON-iga. Calculaatoris käivitatakse sama alamprotsess `[ModuleInitializer]`-iga Calculaatori exe-st. Teegis see ei sobi, seega saab `DwgConversionChild` avaliku sisendmeetodi ja Worker kutsub seda. Sisendmeetod tuleb Calculaatori E4-st (Calculaator kutsub sama meetodit oma exe-st), mitte korrastaja muudatusena teegis. `DwgConversionService.ChildExecutable` osutab Workerile. Kuni E3b-ni loeb teek DWG-d korrastaja protsessis, nagu korrastaja juba praegu teeb.

## 4. Andmevoog

1. Kasutaja lisab puhastajasse DXF-/DWG-failid.
2. **Analüüs tehakse alati algfailil**, enne mis tahes ettevalmistust, normaliseerimist või kustutamist. Algfaili ei muudeta.
3. Analüüsi tulemus läheb puhastaja tabelisse ja `puhastuse-aruanne.json`-i.
4. Väljundirežiimid:
   - **A „Puhas joonis“** (tänane puhastaja): eemaldab märkused, ei skaleeri ja säilitab kaared. E1-s ei muutu selle väljund üldse. Kui „Eemalda mõõdud“ kaotaks mõõtkava või vaate tõendi, kuvatakse real hoiatus.
   - **B „Lõikedetail“** (E3a): ühe detaili suletud kontuurid, kiht `CUT`, millimeetrid, mõõtkava rakendatud. Operaator kinnitab mõõtkava ja vajadusel valib vaate. Kinnitamata rida ei ekspordita.

### 4.1 Tabeli veerud (E1)

| Veerg | Sisu |
|---|---|
| Mõõtkava | `✔ ×6` (Ok), `⚠ ×1 eeldatud` (Assumed), `⚠ kontrolli` (Check), `✖ vastuolu` / `✖ teadmata` (Conflict / Unknown) |
| Leht/vaated | nt `raam, 1 kirjanurk, 1 vaade` või `3 sarnast vaadet – vali vaade` |

Rea hoiatus tekib, kui rida on salvestatav, „Eemalda mõõdud“ on sees, puhastus eemaldab sellelt joonistelt tegelikult mõõte ja mõõtude eemaldamine kaotaks tõendi: joonisel on mõõtkava tõendeid (≥ 1) ning mõõtkava ≠ 1 või olek ei ole Ok, või joonisel on rohkem kui üks sarnane vaade. Mõõtudeta joonisel (nt PDF-ist imporditud) hoiatust ei ole, sest kaotada pole midagi. Hoiatus ei blokeeri salvestamist.

Analüüs tehakse ainult DXF- ja DWG-algfailile. PDF-ist, STEP-ist või IGES-ist imporditud joonise real on „—“ (mõõtkava kinnitati impordil).

### 4.2 Aruanne (E1)

`puhastuse-aruanne.json` saab iga faili kohta ploki `analysis`:

```json
"analysis": {
  "library": "DrawingPrep",
  "library_source_commit": "bb7107b",
  "scale_state": "Ok",
  "scale": 6.0,
  "scale_evidence_count": 4,
  "sheet_frame": true,
  "title_blocks": 1,
  "view_candidates": 1,
  "warnings": ["…"]
}
```

Eeldatud mõõtkava (`Assumed`) kirjutatakse väärtusega `"scale": 1`, nagu tabelis (`⚠ ×1 eeldatud`); mõõtkava otsuse põhjused lähevad `warnings`-i. Olemasolevad väljad jäävad samaks. Analüüsi viga ei peata puhastust: kui analüüs ebaõnnestub, tuleb plokki `"error"` ja tabelisse `analüüs ebaõnnestus`.

## 5. Vigade käsitlus

- Analüüs jookseb taustalõimes faili kaupa, iga fail eraldi `Try/Catch`-iga. Ühe faili viga ei peata teisi (sama põhimõte nagu puhastajas praegu).
- Faili ajapiir on 3 minutit (Calculaatori väärtus). Ajapiiri ületamisel saab rida `analüüs katkestati (ajapiir)` ja korrastaja lõpetab ootamise (sild ootab `WaitAsync`-iga). Lugejad (netDxf `DxfDocument.Load`, ACadSharp) tühistust ei kontrolli, seega jätkub lugemine mahajäetud ülesandena taustal, kuni see ise lõpeb: selle viga jälgitakse, ajutine kaust koristatakse alles pärast lõppu ja hanguv lugemine hoiab taustalõime kinni kuni programmi sulgemiseni. Peatada saab seda alles E3b-s: ajapiir tapab Workeri protsessi.
- Teegi logi (`[Puhastaja]` read) läheb korrastaja sessioonilogisse. Joonise teksti logisse ei kirjutata.
- Toetamata objektid ja lugemisvead kuvatakse hoiatustena. Osalist geomeetriat ei kasutata vaikides.

## 6. Testid ja CI

| Kontroll | Sisu | Kus |
|---|---|---|
| `DrawingPrep.Regression` | Calculaatori `tests/Dxf.Import.Regression` SOURCE.md-s kirjeldatud minimaalsete muudatustega (T1–T3; 355 kontrolli) + sünteetiline `sample_with_dimensions.dxf` | E1 |
| `DrawingPrep.Regression` lisajaotis | Calculaatori `Ui.Smoke` puhastaja teenustaseme kontrollid (DwgScaleSmoke T1–T10, DwgViewChoiceSmoke V1–V6) ilma akendeta. DWG-testfailid luuakse jooksu ajal ACadSharp 3.8.0-ga. | E1 |
| `DxfSorter.Checks --prep-checks` | VB kutsub teeki jooksu ajal loodud joonistega (`--write-prep-fixtures <kaust>`): 1:6 raami ja kirjanurgaga → Ok ×6, raam eemaldatud; kolm sarnast vaadet → vaate valik; ühikuta ja mõõtudeta → Unknown; millimeetrid ilma mõõtudeta → Assumed ×1; kaks mõõtkava samal vaatel → Conflict koos põhjusega aruandes. Lisaks otsustustabelid, ajapiir, katkestus ja suur sünteetiline DXF mahajäetud töö kontrolliks | E1 |
| `Test-DrawingPrepSource.ps1` | teegi ja testide `.cs`- ja `.csproj`-failide ning näidisjoonise räsid vastavad `SOURCE.md`-le | E1 |
| GitHub Actions | `DrawingPrep.Regression`, `--prep-checks` ja räsikontroll jooksevad enne Pythoni samme; testisammud jooksevad ka siis, kui mõni varasem testisamm kukkus (`if: ${{ !cancelled() }}`), nii et üks viga ei peida teisi | E0 + E1 |

Kliendijooniseid repos ega testides ei kasutata. Võrdlust päris joonistega tehakse kohalikult ja tulemustest kirjutatakse repo'sse ainult kokkuvõte ilma failinimede ja mõõtudeta.

## 7. Etapid

| Etapp | Sisu | Väljund muutub? |
|---|---|---|
| **E0** | CI roheliseks: `step_splitter.py` ja `cad_worker.py` seadistavad stdout-i ise UTF-8-ks (`sys.stdout.reconfigure`), nii et testi alamprotsess ei sõltu helistaja `-X utf8`-st; testisammud ei peida üksteist (`if: ${{ !cancelled() }}`) | ei |
| **E1** | `DrawingPrep.Core` + `DrawingPrep.Regression` + `--prep-checks` + räsikontroll; puhastaja tabeli veerud, hoiatus ja JSON-i `analysis` plokk; `AGENTS.md` | ei |
| E2 | Jüri otsustega 1.0.5 parandused GitHubi peale (silt augus, kodeering, paberiruum, kihid/duplikaadid, nimed ≤ 12, „Paksuseta“, DWG/binaarne DXF, valikuaken; edenemisriba ei tule); mõõtjooned ei tohi CAD-ettevalmistuse kaudu lõikesse jõuda; katkise DXF-i eelkontroll; `Prepared` kausta koristus | jah, vigade parandused |
| E3a | `DxfSorter.Prep` eraldus; režiim B „Lõikedetail“ (vaate valik, käsitsi mõõtkava, „Märgi kõik kasutatavad“ reeglid, eksport `CUT`/mm **täpsete kaartega**); kihid `BEND` ja `ANNOTATION` samas failis; andmefail (JSON) lõikedetailile ja eraldaja väljundile (§11.4) | uus režiim; eraldaja väljundi kõrvale andmefail |
| E3b | `DrawingPrep.Worker` pärast E4 sünkroonimist (`DwgConversionChild` avalik sisend tuleb Calculaatorist) | ei |
| E4 | Calculaator eraldab teegi `DrawingPrep.Core` (konksud eelvaatele, Pythoni varuteele ja logile; ACadSharp 3.8.0; `LangVersion 12`) ja korrastaja sünkroonib selle muutmata kujul. Korrastaja VB sild on E3a-st eraldi projektis `DxfSorter.Prep`, nii et Calculaator saab kasutada `DxfSorter.Core` eraldajat ilma teise `DrawingPrep.Core` koopiata (Jüri soov 14.10: sorteerija Calculaatoris). Väljundi täiskontroll Nesti reeglitega (suletud välisääris, augud sees, raam ei ole detail) | |

E0 ja E1 olid esimene teostuskava. E2 ja E3 on kirjeldatud §11-s ja saavad oma teostuskava (E3 kahes osas: E3a ja E3b, §11.4); E4 teegi osa tehakse Calculaatori repos ja korrastaja sünkroonib selle; väljundi täiskontroll on korrastaja töö (`DxfSorter.Prep` eraldus tehti E3a-s).

## 8. Hooldusreeglid

- `DrawingPrep/` muutub korrastajas ainult sünkroonimise commit'iga, mis kopeerib Calculaatori failid muutmata kujul ja uuendab `SOURCE.md`-d (räsikontroll `Test-DrawingPrepSource.ps1 -CalculaatorRepo …`). Need reeglid on kirjas `AGENTS.md`-s ka AI-abilistele.
- Teegi parandused tehakse Calculaatoris ja korrastaja võtab need üle sünkroonimisega, mitte vastupidi. Korrastaja vajadused ja vead saadetakse Calculaatori arendajale.
- Teegi ACadSharp-i versiooni uuendamisel tuleb läbi joosta R14-teisenduse test, sest `DwgConversionService` muudab ACadSharp-i privaatset välja peegelduse kaudu.

## 9. Riskid

| Risk | Leevendus |
|---|---|
| `main`-i pushivad samal ajal mitu osapoolt | iga push'i eel `pull --rebase`; väikesed commit'id; uus kood uues kaustas |
| Teegi R14-parandus sõltub ACadSharp-i sisemusest | test + räsikontroll; versiooni uuendus ainult testiga |
| DWG loetakse E1-s UI-protsessis kaks korda (teek + puhastaja) | analüüs taustalõimes; E3b-s Worker |
| Katkine DXF võib netDxf-i hanguma panna | ajapiir lõpetab ootamise, kuid hanguv lugemine jääb taustale kuni programmi sulgemiseni; E2 eelkontroll; E3b Worker tapab protsessi |
| Heuristikad (raam, vaated) on proovitud väikesel valimil | E1 ainult aruandev; otsus jääb operaatorile |

## 10. Lahtised küsimused

1. Kas töövoog jääb „korrastaja enne Calculaatorit“? Kui jah, siis kas Calculaator peaks lugema režiimi B väljundit kui juba puhastatut (E3a–E4)?
2. Kas BySoft/TruTops vajavad lõikefailis päris kaari? Otsus 12.10: E3 kirjutab täpsed kaared (tehtud E3a-s; Jüri kinnitus ootel).
3. Kus hoida painutus- ja märgistusjooni? Otsus 12.10: samas failis kihtidel `BEND` ja `ANNOTATION` (Jüri kinnitus ootel).
4. Kas ühikuta R14 joonised on alati millimeetrites?

## 11. E2 ja E3 (otsused 12.10.2026)

Kasutaja otsused 12.–13.10: E2 = 1.0.5 sisu GitHubi peale ja käitumismuutused tehakse kohe; E3 lõikedetail kirjutab kohe täpsed kaared; painutus- ja märgistusjooned samas failis kihtidel `BEND`/`ANNOTATION`; E2 ja E3 järjest, iga etapp pushitakse rohelise CI-ga.

### 11.1 E2 — parandused (Jüri otsused 09.–12.10)

Allikas: korrastaja 1.0.5 töö (kohalik katserepo, haru `rel-1.0.5`), mis tehti Jüri vastuste põhjal 08.10 küsimustele, kuid vana 1.0.4 aluse peale. E2 toob selle sisu GitHubi `main`-i peale (kasutaja otsus 13.10); eraldi 1.0.5 paketti ei tarnita.

| Osa | Sisu |
|---|---|
| Eraldaja parandused | Silt augus ei anna detaili, millel on ainult auk; silt kontuuri joonel; ebaselge seos → „seos on ebaselge“. Paberiruum ka AutoCADi kujul `67 = "     1"`. Tekstilugemine: BOM, ainult-CR, tühjad read, vigane UTF-8, kõik koodilehed. Kattuvatest joontest jääb materjali säilitav (väliskontuuril välimine, avadel sisemine). Peidetud kihid (külmutatud, välja lülitatud, `Defpoints`) jäävad välja; nimepõhised abikihid (CENTER, DIM jms) jäävad alles. Mõõdud ja viited jäetakse vahele. Kiirus: ruutaeg → lineaarne. Toetamata objekt väljaspool detaile jäetakse vahele hoiatusega; detaili kastis saab vea ainult see detail. **Edenemisriba ja Katkesta nuppu ei lisata** (Jüri otsus J8). |
| Nimed ja paksus | Detaili nimi kuni 12 märki; „/“ → „-“, muud keelatud märgid → „_“; üle 12 märgi või Windowsi reserveeritud nimi → ainult see detail ei ekspordi (teised eksporditakse). Paksuseta detail läheb kausta „Paksuseta“; vaikimisi paksust ei panda kunagi. |
| Sisendid | DXF ja DWG alates AutoCAD 2004, binaarne DXF. Sobitada GitHubi olemasoleva DWG-teega (`NativeDwgConversion`, ACadSharp 3.8.0), mitte teha teist. |
| Valikuaken | Kui detaili tuvastus on segane, avaneb joonis ja operaator klikib kontuuri, mis on detail (1.0.5 „JC“). |
| Mõõtjooned | CAD-ettevalmistus (`cad_worker.py normalize`) ei võta DIMENSION-, LEADER- ega MULTILEADER-objekte ega `*D` plokke lahti: need jäetakse välja ja loendatakse aruandesse. `NeedsNormalization` ei käivitu ainult märkuste pärast. |
| Katkise DXF-i eelkontroll | `DxfStructureCheck`: iga `SECTION` saab `ENDSEC`-i ja `ENTITIES` on olemas; jookseb enne iga netDxf `DxfDocument.Load`-i korrastajas ja enne DrawingPrep analüüsi (analüüsi ajapiir hakkab jooksma alles pärast eelkontrolli). Asendab paaritu reaarvu keelu. Teade: „fail on poolik (tõenäoliselt katkenud kopeerimine)“. |
| Ajutised kaustad | `%LOCALAPPDATA%\DxfSorter\Prepared\<guid>`: oma sessiooni kaust kustutatakse programmi sulgemisel, käivitusel kõik üle 7 päeva vanad. |
| E1 järelkorrad | Puhastaja vorm ei kuku, kui `DrawingPrep.Core.dll` ei laadi (analüüsi veerg ütleb põhjuse); analüüsi vahemälu aegub, kui algfaili suurus või muutmisaeg muutub; akna smoke-test kontrollib ka hoiatuse haru; `DrawingPrep.Core.csproj` kommentaar CI SDK kohta; README näidiskaust ajutisse kausta. |
| Muutuvad väljundid | Positsioonitabeli näidise ootefail muutub Jüri kattuvate joonte reegli järgi (1.0.5 ootefail); osadel juhtudel kogu joonise tagasilükkamise asemel detaili viga; failinimed ≤ 12 märki; paksuseta detailid kaustas „Paksuseta“. README loetleb muutused (versioon 1.4.0). |

### 11.2 E3 — „Lõikedetail“

E3 jagati 14.10 kaheks (§11.4): rida „Worker“ on E3b, kõik teised read E3a.

| Osa | Sisu |
|---|---|
| Worker | `DrawingPrep/DrawingPrep.Worker` (net8.0 exe). `DwgConversionChild` avalik sisendmeetod tuleb Calculaatori E4-st (korrastaja teeki ei muuda); Worker teeb DWG → DXF teisenduse ja DXF-analüüsi eraldi protsessis, mälupiir (60 % vabast mälust, 768–3072 MB), ajapiir 3 min, **Katkesta** tapab protsessi. Kui Workerit ei leita, töötab sild protsessisiseselt nagu E1-s ja rida ütleb seda. Worker on `Build-Exe` paketis EXE kõrval. |
| Režiim | Puhastajas valik „Puhas joonis“ (A, tänane) / „Lõikedetail“ (B). |
| Tabel (B) | Olekud ja värvid: roheline (Ok), kollane (Check, Assumed), punane (Conflict, Unknown), sinine (vaate valik). Käsitsi mõõtkava või tegelik laius mm (rida „Mõõtkava käsitsi“). Vaate valiku aken: pisipilt, joonistatud ja päris suurus, mõõtude ja aukude arv. „Märgi kõik kasutatavad“ märgib ainult rohelised read. Kinnituse linnuke: kinnitamata rida ei ekspordita; mõõtkava või vaate muutmine tühistab kinnituse. |
| Eksport (B) | Üks detail faili kohta, `$INSUNITS = 4` (mm), kiht `CUT`. **Täpsed kaared:** valitud kontuurid kaardistatakse tagasi algsetele LINE-, ARC-, CIRCLE- ja LWPOLYLINE-objektidele (ka kaarelõigud) tolerantsiga 0,02 joonisühikut; mõõtkava rakendatakse geomeetriale (skaleerimine, siis nihe nullpunkti lähedale); SPLINE ja ELLIPSE lähendatakse ja märgitakse. Kui tagasikaardistus ebaõnnestub, kirjutatakse polüjoon, andmefaili `geometry.approximation` ja rea hoiatus. Korrastaja ekspordimuster jääb: uus fail (`CreateNew`), taasavamise kontroll. |
| Kihid (B) | Valitud vaate sees olevad lahtised jooned ja mitte-lõikekihtide geomeetria: painutus (`bend*`, `painut*`, `biege*`, `bendline`) → `BEND`; märgistus (`*mark*`, `engrav*`, `graveer*`, `märg*`) → `ANNOTATION`; raam, mõõdud ja tekst jäävad välja. Reegel tuleb Calculaatori `DxfLayerPolicy`-st, lisaks `painut.*`. |
| Andmefail | Jälgitavuseks (Jüri: Calculaator ja korrastaja jäävad eraldi, seega Calculaator seda ei loe; hiljem kasutab Nest). `<nimi>.dxf.json` iga lõikedetaili ja iga eraldaja väljundi kõrval: `schema_version`, `tool{name, version, commit, mode}`, `source{sha256, file_name, format}`, `output{sha256, file_name, insunits}`, `part{name, quantity{value, origin}, thickness_mm{value, origin}, material}`, `scale{state, factor, evidence_count, operator_override}`, `geometry{outer, holes, bbox_mm, area_mm2, bend_lines, annotation_entities, approximation}`, `removed{…}`, `operator{confirmed}`. Teadmata väärtus on `null`, igal väärtusel on päritolu. |
| Ei kuulu E3-sse | Väljundi täiskontroll Nesti reeglitega (E4). Calculaatori andmefaili lugejat ei tehta (kasutaja otsus 13.10). |

### 11.3 E2 teostuse täpsustused (14.10)

- Allikas: korrastaja 1.0.5 haru `rel-1.0.5` lõppseis `6823e38`. Haru `r105-g4` commit `5631068` ei ole `rel-1.0.5`-s; E2-s on sellest ainult vigase `S=` veerupäise reegel.
- Sildid: 1.2.x mitmekeelsed reeglid jäävad ülimaks (`THICKNESS 5` on paksus, vastuolulised väärtused on viga); J6 rakendub neile: puuduv ja tühi paksus → kaust „Paksuseta“. Märksõna on tühi ainult siis, kui talle ei järgne (ka järgmisel real, MTEXT `\P`) arv: `THICKNESS=` ja uuel real `5` on paksus 5 nagu 1.3.0-s.
- DWG: eraldaja ise DWG-d ei loe; peaaken teisendab `NativeDwgConversion.TryConvertForExtraction`-iga. Objektid jagunevad kolme klassi. (1) Mittelõikavad (MULTILEADER, MLEADER, TOLERANCE, ARC_DIMENSION, LARGE_RADIAL_DIMENSION, IMAGE, WIPEOUT, tabelid, aluskaardid, RAY, XLINE; `ExtractionNonCutting`) jäetakse välja ka detaili kastist ja nende arv kirjutatakse logisse (DWG teisenduse hoiatus; teateribal kirjutab selle üle detailide laadimine); detaili viga ei tule ja kasutajalt ei küsita. (2) Geomeetriat kandvad 3DFACE ja MLINE (`ExtractionKept`) jäävad DXF-i ja eraldaja otsustab: detaili kastis annavad nad sellele detailile vea nagu ASCII DXF-is, nii et sama joonis annab DWG-na ja DXF-ina sama tulemuse. (3) Muud geomeetriat kandvad (REGION, 3DSOLID, BODY, MESH jt), mida DXF-i ei saa kirjutada või netDxf ei loe, jäetakse välja ja loendatakse eraldi (`skippedGeometry`); peaaken küsib enne laadimist Jah/Ei küsimuse „Kas jätkata?“ (vaikimisi Ei, `DxfSorter.App/Program.vb`). Nende kohta detaili viga ei tule, sest eraldaja ei tea, et objekt oli detaili kastis: detail võib jääda „Valmis“ ka siis, kui objekt oli selle kontuur või ava (sama piirang oli 1.0.5 `DwgInput`-is) — E3a-s tegemata, ootab Jüri vastust (§11.4 „Teadlikult tegemata“). Geomeetriat mitte mõjutavad ACadSharp-i teated on `DwgNotices`-is. 1.0.5 alamprotsess, mälupiir ja versioonipiir jäävad E3b Workerile; R14/2000 DWG-sid ei keelata. Kaug-Ida koodilehtedega AutoCAD 2004–2006 DWG ei läbi teisenduse netDxf-i kontrolli (E3b).
- Binaarne DXF ja AutoCADi koodilehed on eraldajas (tundmatu koodilehe nimi loetakse Windows-1252 kodeeringus hoiatusega). Peaaken suunab need eraldajasse: siltide otsing (`HasDetailLabels`) annab netDxf-ile sama päise nagu eraldaja eksport (`NetDxfInput`) ja netDxf-ile loetamatu DXF-i (ainult `ENTITIES`, R12, tundmatu koodilehe nimi) kontrollib eraldaja. Peaakna diagnostika (`DxfPreparation.Describe`) ja ettevalmistuse kontroll (`NeedsNormalization`) loevad binaarset DXF-i ASCII-ks teisendatuna nagu eraldaja. Puhastaja ja parandaja vajavad endiselt ASCII DXF-i ja loevad koodilehte nagu 1.3.0.
- Mõõtude perekond (ettevalmistus, `NeedsNormalization`, parandaja): DIMENSION, ARC_DIMENSION, LARGE_RADIAL_DIMENSION, LEADER, MULTILEADER, MLEADER, TOLERANCE ja `*D` viited. Positsioonitabeli lõikekihil on toetamata kõik peale LINE/ARC/CIRCLE/LWPOLYLINE, tekstide, mõõtude ja viidete (eraldaja `IsAnnotation`, ka POINT) ning SEQEND-i.
- Peaaken avab enne eraldamist CAD-ettevalmistuse (`NeedsPreparationForExtraction`) ainult siis, kui see võib detaili olekut muuta: toetamata objekt detaili kastis, lahtris või kontuurina, asukohata toetamata objekt, kaldtasandi kontuur lahtris või puuduv kontuur, positsioonitabeli lahtri raam või lõikekiht (need võivad olla SPLINE-na või plokis). Nime, koguse, paksuse, mitme sildi, ebaselge seose ja kattuva kontuuri olekud ettevalmistust ei ava.
- `DxfStructureCheck` asendab lugejate paaritu reaarvu keelu; sisendfaili netDxf-laadimine käib `DxfStructureCheck.Load`-i kaudu; DrawingPrep analüüsi ajapiiri kell käivitub pärast eelkontrolli. Kontuuride parandaja nõuab endiselt `0/EOF`-i.
- `Prepared`: sulgemisel selle protsessi kaustad, käivitusel üle 7 päeva vanad; CAD-impordi vaikekaust ainult 7 päeva reegliga.
- Kontrollide jõudluspiir on CI jaoks 8 s; CI töö ajapiir jääb 25 minutiks.
- Kohalik võrdlus 14.10 (1.4.0 vs 1.0.5 `6823e38`): Jüri näidised (2 joonist, 125 väljundfaili) on samad; 507 sünteetilist joonist, 21 erinevat tulemust, kõik põhjendatud (mitmekeelne sildilugeja 9, vigane veerupäis 2, lõikekihi täide 1, eelkontrolli teated 4, `.dxf` nimega DWG 1, kauged pildi- ja abijoone objektid IMAGE, WIPEOUT, XLINE, RAY 4: 1.0.5 luges nende suhtelisi vektoreid punktideks, 1.4.0 loeb ainult sisestuspunkti); 4 kohalikku päris joonist (2 DXF, 2 DWG): samad detailid ja 193 väljundfaili, erinevad ainult olekutekstid ja hoiatused.

### 11.4 E3a teostuse täpsustused (14.10)

E3 jagati kaheks (kasutaja otsus 14.10): **E3a** on kõik §11.2 read peale Workeri; **E3b** (Worker) tehakse pärast Calculaatori E4 sünkroonimist, sest `DwgConversionChild` avalik sisendmeetod tuleb Calculaatorist. Juhend ja algoritm: [cut-part.md](cut-part.md).

- **Sild eraldi projektis:** `DxfSorter.Prep` (VB, net8.0) viitab `DxfSorter.Core`-ile ja teegile; `DxfSorter.Core` teegile ei viita (`--prep-checks` kontrollib). `DxfStructureCheck.VerifyFile` asendab sillas Core'i sisemise `Drawing.ReadInputBytes` kutse.
- **Režiim** on puhastaja failivaliku kõrval (raadionupud); „Lõikedetail“ asendab puhastusvalikud, tabeli ja nupud oma tabeliga, failid ja tulemuste kaust on ühised. Režiimi vahetus ei analüüsi muutmata faile uuesti; režiimis „Lõikedetail“ valitud failid analüüsib „Puhas joonis“ režiimi vahetusel (eelmise valiku eelkontroll tühistatakse) ning lõikedetaili analüüsi ja salvestuse ajal on failivalik ja režiimi vahetus keelatud.
- **Rea reeglid** (Calculaatori `BatchDrawingRow`, `DxfSorter.Prep/CutPartRow.vb`): Ok → roheline, Check/Assumed → kollane, Conflict/Unknown, analüüsi või valiku viga ja puuduv laius → punane, avatud vaate valik → sinine; vihjeteta joonisel faili ühik (neutraalne). „Märgi kõik kasutatavad“ märgib ainult rohelised eksporditavad read. Käsitsi mõõtkava või laius tühistab kinnituse; vaate valik tühistab kinnituse ja valiku aken kinnitab rea uuesti ainult siis, kui see on pärast valikut roheline (Calculaatori „valik kinnitab rea“; §11.2 tabelis „vaate muutmine tühistab kinnituse“ — Jüri kinnitus ootel). Mitme välisäärega valik on kollane ja iga detail salvestatakse eraldi faili (`_detail_1` …), sest „üks detail faili kohta“. PDF/STEP/IGES rida on punane (mõõtkava kinnitati impordil). Calculaatori eraldi loendit „Vajab vaate valikut“ ei tehtud: sinine rida, nupp „Vali vaade…“ ja topeltklõps.
- **Täpsed kaared** (`DxfSorter.Core/ExactContours.vb`, cut-part.md §2): tagasikaardistus tehakse korrastajas, teeki muutmata; tolerants 0,02 joonisühikut, kaarel lisaks teegi kõõluviga. Väljund: iga kontuur on üks suletud LWPOLYLINE (kaared kumerusena, keskpunkt ja raadius algobjektist) või CIRCLE — kavandi LINE/ARC/CIRCLE/LWPOLYLINE on kaardistuse sihtobjektid; ühe suletud objektina on kontuur alati suletud ja kaared täpsed. Ühenduspunkt on kahe algobjekti lõikepunkt (≤ 0,25 tipust), muidu tipp kaarele või sirgele projitseeritult. INSERT võetakse lahti (`Insert.Explode`), võrdsete telgedega ELLIPSE (peegeldatud ploki ring) on kaar; SPLINE, muu ELLIPSE ja silutud polüjoon lähendatakse teegi tippudest ja märgitakse (`geometry.approximation`, rida kollane).
- **Algfail** tagasikaardistuseks ja kihtideks: DXF netDxf-iga; DWG `NativeDwgConversion.TryConvertForExtraction`-iga, varuks puhastaja `DwgCleaningInput` vaikevalikutega (loeb R14/2000 DWG-d ja mõõdustiili TextHeight-vea). Uut DWG-lugejat ei ole.
- **Kihid:** BEND ja ANNOTATION kihi nime järgi valitud vaate välisääre sees; lõikekihil või tundmatul kihil olev lahtine joon või valimata kontuur jäetakse välja ja loendatakse (`removed.unclassified_entities`), sest nimi ei ütle, kas see on painutus- või märgistusjoon (vale ANNOTATION võiks masinas märgistuseks minna). Tekst jääb välja.
- **Andmefail** (cut-part.md §4) ka eraldaja väljundile: kogus ja paksus päritoluga, `scale.factor_origin = not_scaled`; algfail on kasutaja valitud fail (peaaken annab teisendatud või ettevalmistatud joonise puhul `Drawing.OriginalFile`). Programmi commit tuleb käivitava programmi InformationalVersion-ist (.NET SDK lisab git commit'i). Olemasolev andmefail annab ainult sellele detailile salvestusvea.
- **Teadlikult tegemata:** Worker (E3b); lõikedetaili eelvaade (kontuurid on vaate valiku aknas); koguse ja paksuse lugemine lõikedetaili jaoks (`null`); Nesti reeglitega väljundi täiskontroll (E4); eraldaja `PointList` POLYLINE/MLINE valepositiiv ja DWG eraldusrežiimis kastis välja jäetud objektid (E2 leiud: eraldaja, mitte E3a kood; ootavad Jüri vastust).
- **Soovid Calculaatorile** (E4 järel; teeki korrastajas ei muudeta): (1) `PreparedContour` lõikude seos algobjektiga (käepide, liik, ploki tee), et tagasikaardistus ei vajaks geomeetrilist sobitust; (2) avalik kihi rolli API (`DxfLayerPolicy` on `internal`; korrastajas on mustrite koopia `CutPartLayers`) koos `painut.*`, `biege.*`, `märg.*`-ga; (3) avalikud lahtised ahelad (`DxfContourSet.OpenChains`) kihi ja liigiga BEND/ANNOTATION jaoks; (4) avalik vaate valiku tagasivõtt või mittemuutev hindamine (`DrawingContourSelection.SelectCandidate` on `internal`); (5) `DwgConversionChild` avalik sisendmeetod (E3b, juba E4 nõudes).
- **Kohalik võrdlus 15.10** (8 kliendijoonist, Calculaatori 2.7.27 valitud kontuurid A6-st; ainult arvud): 8/8 joonist eksporditi lõikedetailina (ühel joonisel oli mitu sarnast vaadet: võrdlus kinnitas Calculaatori valitud vaate `ChooseView`-ga, nagu operaator vaate valiku aknas); iga Calculaatori valitud kontuur on väljundis (suurim kaugus ≤ 0,02 × mõõtkava); väljundi 88 kaarest ja ringist on 88 algobjektiga sama keskpunkti ja raadiusega ning Calculaatori 1454 kaaretipust ei ole ükski väljundis sirgel; kahel joonisel on kontuuris SPLINE (kummalgi 16 lõiku polüjoonena, kõrvalekalle ≤ 0,005 mm); sirgete kõrvalekalle on 0, välja arvatud kahel joonisel üks sirge, mille mõlemas otsas algjoonise ümardus ei puutu sirget (sirge nihkub 0,0019 mm = algjoonise enda vahe). Välja jäid kõik valitud vaate sees lõike- või tundmatul kihil olevad objektid, mis lõikekontuuri ei kuulu (lahtised jooned ja valimata kontuurid, sh kaared ja ringid; kood loendab need `removed.unclassified_entities`-s): 27–74 joonise kohta. Nende kihte ja liike võrdlus ei uurinud (eeldatavalt peamiselt teljed ja varjatud jooned kihil 0).
