# PDF-ist ja pildist DXF-detailid — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Operaator saab PDF-ist või pildist eraldi nimetatud ja paksuse järgi jaotatud 1:1 DXF-detailid, kinnitades automaatselt seotud mõõdu või kalibreerides vajadusel käsitsi.

**Architecture:** Uus dokumendi/detaili töövoog lisandub olemasoleva puhastaja kõrvale. Python säilitab lähtekoordinaadid ja leiab valitud piirkonna kontuurikandidaadid; kohalik OCR tagastab teksti koos asukohaga; jagatud C#-teek hindab mõõdutõendeid, kinnituse kehtivust ja eksporti. WPF näitab algpilti, parandatavat kontuuri, mõõduviidet ja metaandmeid koos.

**Tech Stack:** .NET 8 / C# 12 jagatud teegis, WPF, olemasolev netDxf 2023.11.10; olemasoleva impordimootori lukustatud Python-teegid; Tesseract 5.5.3 x64 CLI ja lukustatud `eng`/`est` mudelid.

**Spec:** [2026-10-20-image-to-dxf-design.md](../specs/2026-10-20-image-to-dxf-design.md), kasutaja kinnitatud 20.10.2026 koos automaatse mõõtkava ettepaneku ja operaatori kinnitusega.

Staatus: kasutaja kinnitas teostusplaani ja agentidega teostuse 20.10.2026. Teostus käib funktsiooniharus; maini liitmine ja release ei kuulu selle kinnituse hulka. Aktiivne töökoopia on `C:\FinEst Steel arendus\Jyri_calc\wt\batch-cleaner-guidance`, haru `feat/image-to-dxf`, lähte-main `70f2c2a`; kavandi commit `2228f1b`.

## Global Constraints

- Väljund on DXF; töö hõlmab lehtmaterjali täielikku lõikevaadet, mitte DWG-lehe taastamist, 3D lahtipainutamist või puuduva geomeetria oletamist.
- Teadaolev perspektiiv, X/Y moonutus või katkestatud vaade blokeerib lõpliku ekspordi; üks käsitsi pikkus ei kõrvalda seda blokeeringut.
- Native CAD-i olemasolev mõõtkavaloogika, laiusevälja tähendus, CUT/ENGRAVE, salvestuskaust ja tavalised impordid säilivad. Eraldi `DXF_korrastaja` hoidlat ei muudeta.
- Kliendifailid jäävad kohalikuks ja muutmata; hoidlasse lähevad ainult sünteetilised näidised. OCR ei kasuta välisteenust ega PATH-ist juhuslikult leitud mootorit.
- Puuduv kogus on `null`, mitte tuvastatud kogus 1. Nimel pole 12 märgi piirangut; Unicode säilib. Puuduv/ebaselge tekst ei katkesta kontuuri käsitsi töötlust.
- OCR on eraldi adapter; selle puudumisel töötavad pilt, kontuuri joonistamine, kalibreerimine ja käsitsi metaandmed. Paketi vastuvõtt nõuab siiski lukustatud OCR-i eduka testi.
- Geomeetria ja tõendite muutus tühistab mõjutatud detaili kinnituse. Ühe detaili muutmine ei tühista teiste kinnitatud detailide tööd.
- Iga eksport saab uue seansikausta; ühe seansi nimede kokkulangevused lahendatakse enne kirjutamist. Algallikat ega varasemaid faile ei kirjutata üle.
- Koordinaate ja tolerantside kontrolle tehakse ümardamata `double` väärtustega. Pildikontuur jääb lähenduseks; allpool olevad numbrilised väravad ei ole tootmistäpsuse lubadus.
- Kõik Git-toimingud jäävad koordinaatorile ja sellesse töökoopiasse. Avaldatud haru/tag peab ühtima GitHubis ja Forgejos; force-push'i ei kasutata. Lõpptulemus on kontrollitud arendusharu ja PR; uus maini liitmine või release vajab eraldi juhist.

## Review Focus

1. Sama lehe eri mõõtkavaga vaated ja kogus/paksus mõõduteksti kõrval: Task 5 testid ei tohi valida lähedast valet arvu ega teise detaili mõõtu.
2. Segasisuga pööratud PDF, nihutatud CropBox ja peegeldatud pilt: Task 2 test peab panema pildi, teksti, kontuuri ja ekraaniklõpsu samasse lähteruumi.
3. Tähed `B8`, nõrk piirjoon ja päris ava koos: Task 3/7 testid peavad hoidma kõik kandidaadid ülevaadatavana ega tohi inventeerida sulgemisjoont või kustutada auku.
4. Hilinenud töötlus/OCR pärast geomeetria muutmist ning samaaegne teine detail: Task 7/9 testid peavad vana tulemuse kõrvale jätma ja säilitama teise detaili kinnituse.
5. Unicode, puuduva koguse vaikimisi 1, reserveeritud failinimi, nimekokkupõrge ja osaline kettaviga: Task 6/8 testid peavad säilitama õiged andmed ning vältima ülekirjutust ja eksitavat „kõik valmis” tulemust.

## Ühised lepingud ja arvulised otsused

Uued jagatud tüübid on `FinestSteelCalculator.Core.Models` nimeruumis; teenused järgivad olemasolevat `FinestSteelCalculator.App.Wpf.Services` nimeruumi, kuid `DrawingPrep.Core` ei lisa WPF-sõltuvust. Kasuta olemasolevat `Point2D` tüüpi. Kõik DTO-d on muutumatud kirjed; redaktori seis teeb neist uue revisjoni.

| Fail `src/DrawingPrep.Core/` all | Vastutus ja avalik leping |
|---|---|
| `Core/DocumentCoordinates.cs` | `Affine2D(A,B,C,D,E,F)`; `Map(Point2D)`, `Then(Affine2D next)` = `next ∘ this`, `Inverse()`. `DocumentRect(X0,Y0,X1,Y1)` ja `DocumentSourceUnit { PdfPoint, ImagePixel }`. |
| `Core/DocumentPage.cs` | `DocumentPage`: ID, allika SHA-256, lehe number/arv, lähteruumi piirid/ühik, eelvaate viide/teisendus, `DocumentRasterPlacement[]`, `DocumentTextSpan[]`, `DocumentReferencePrimitive[]`, `DocumentViewProposal[]`, probleemid. Paigutus sisaldab pildi algmõõte, native→source maatriksit ja lõikepolügooni; tekst sisaldab ID-d, algteksti, lähteruumi nelinurka, päritolu, valikulist OCR-usaldust ja `DocumentTextVerification` kontrolllugemist. Viimane sisaldab kontrollteksti/usaldust ning koordinaadiseost. ReferencePrimitive sisaldab ID-d, liiki `Stroke/ArrowTip/Extension`, lähtepunkte ja päritolu. ViewProposal on ID, tööala lähteruumis ja põhjused; see ei sisalda kinnitatud lõikegeomeetriat. |
| `Core/DocumentPartDraft.cs` | `DocumentPartDraft`: ID/page/view ID, tööala, `DocumentRing` välispiir ja augukandidaadid, revisjon, piirangud, `Proposals/SelectedProposalId`, mõõdutõendite operaatori valikud, valikuline `DocumentCalibration`, metaandmed ja `DocumentConfirmation`. Ring sisaldab ID-d, punkte, `Closed` lippu, rolli `Outer/Hole/Unresolved/Exclude`, päritolu ja põhjuseid. `DocumentPartMetadata(string Name,double? ThicknessMm,int? Quantity,string? Material)`. Calibration sisaldab otsust, operaatori kinnitust ja tõendi sõrmejälge; lõppkinnitus on eraldi. `DocumentMetadataSuggestions` sisaldab metaandmete väärtusi ja väljade kaupa `DocumentFieldEvidence` allika ID-sid/põhjuseid. Mõõdutõendi kõrvalejätmine säilitab tõendi ID ja operaatori põhjenduse. |
| `Core/DocumentScaleEvidence.cs` | `DocumentDimensionEvidence`: ID, part/view ID, algtekst ja kast, mm väärtus/ümardus, mõõdu liik, mõõdu/abi/noole geomeetria ID-d, ankrud, mõõduteljendus, otspunktide ebakindlus ja tagasilükkamise põhjused. `DocumentScaleDecision` olek `NeedsManual/Suggested/Blocked`, valikuline `MmPerSourceUnit`, min/max skaala, tõendite ID-d, põhjused ja alusseisu sõrmejälg. `DocumentScalePolicy` sisaldab allpool fikseeritud konstante; `DocumentViewConstraint` on `Perspective/NonUniformScale/BrokenView/MissingGeometry`. |
| `Core/DocumentAnalysis.cs` | `DocumentAnalysisRequest`: request/source/detail ID, sisend, leht, hash, tööala/algpunkt, režiim, `ThresholdMode` Auto/Manual, lävi ja lihtsustus. `DocumentAnalysisTile`: tööfaili viide, algmõõdud, tile↔source kaardistused ning allika/detaili/revisjoni korrelatsioon. `DocumentContourProposal`: ID, kasutatud lävi, oma ringide loend ja põhjused. `DocumentAnalysisResult`: sama korrelatsioon, `ContourProposals`, teksti/viiteobjektid, tile, probleemid ja lähenduse päritolu; eri lävede ringe ei ühendata üheks detailiks. `DocumentOcrResult`: Available, TextSpans, põhjused; osaline OCR ei muuda trace tulemust automaatselt kinnitatuks. |

**Koordinaadid.** JSON maatriks `[a,b,c,d,e,f]` tähendab `x'=a*x+c*y+e`, `y'=b*x+d*y+f`. Lähteruumi Y kasvab alla. PDF-i ruum on nähtav CropBox pärast lehe pööret, ühik punkt; pilt ja PDF-i teksti/vektori API-koordinaadid teisendatakse sinna ühe korra. Pildifaili ruum on algpikslites pärast EXIF-pööret. Kärbe, töötluspilt ja ekraan on eraldi pööratavad teisendused; ekraanipikslid ei ole kalibreerimise alus.

**Kalibreerimise poliitika v1.** `MinRasterSpanPx=100` (ka käsikalibreerimisel), automaatse tõendi `MaxEndpointUncertaintyPx=1.0` kummagi otsa kohta; teadmata ebakindlus ei sobi automaatikaks. Algpikslite kaugus leitakse pildi paigutuse pöördteisendusega, mitte eelvaatest. Puhta PDF-vektori puhul pole fiktiivset pikslipiiri. Trükitud mõõdu poolümardus on `r=resolutionMm/2`; kadunud kümnendosa kahtlus vajab uut lugemist/käsimõõtu. Kui mõõdetud alus on `L`, otspunktide summeeritud viga `e` ja mõõt `v`, on skaala vahemik `[(v-r)/(L+e),(v+r)/(L-e)]`; nõua `v>r`, `L>e` ning suhtelist poollaiust kuni `0.01`. Kõigi sobivate tõendite vahemikel peab olema ühisosa ja nominaalide `(max-min)/max ≤ 0.01`. Tegur on ühisossa piiratud mediaan, mitte vastuolude peitmine. Usaldusväärsed X/Y tõendid lahus vahemikega ja erinevusega üle `0.01` loovad `NonUniformScale` blokeeringu. Ülejäänud vastuolu annab `NeedsManual`, kuni vale tõend on nähtavalt lahendatud. Maatriks on vigane, kui `abs(det)/max(abs(lineaarosa))² ≤ 1e-12`; peegeldus on lubatud.

**Ressursipoliitika v1.** Sisend kuni 256 MiB; dekodeeritud allikas 67,108,864 px; töötlus- ja OCR-ala 16,777,216 px ning külg 16,384 px; eelvaate pikk külg 2,048 px. Ühel valitud lehel kuni 256 pildiviidet, 10,000 tekstijuppi, 150,000 vektorsegmenti/piiriserva ja 2,000 kontuuri. JSON kuni 16 MiB; OCR stdout kuni 8 MiB ja stderr 64 KiB. Üks dokument ja üks OCR-laps korraga hosti kohta; iga laps kuni 1 GiB. Inspect 20 s, analyze 75 s, iga OCR-kutse 20 s; kogu kasutaja analüüsitaotlus 90 s. Monotoonne tähtaeg, tühistamine ja Job Object kill-on-close peatavad kogu vastava protsessipuu. Piiri ületamisel palutakse väiksemat ala; geomeetriat ei vähendata vaikselt.

**DXF kontroll v1.** Koordinaadi abs `1e-7 mm`, rel `1e-12`; senine kirjutaja rangem absoluutkontroll jääb kohustuslikuks. Kasti mõõdu abs `1e-6 mm`, rel `1e-10`; netopindala abs `1e-5 mm²`, rel `1e-10`. Uutes kontrollides `abs(a-b) ≤ absTol + relTol*max(abs(a),abs(b))`; kontuuride/avade arv, sulgemine ja kihid peavad ühtima täpselt. Need on failikirjutuse täpsused, mitte pildi täpsus.

## OCR-i lukustatud sisendid

| Artefakt | Versioon/allikas | Baiti | SHA-256 |
|---|---|---:|---|
| Windows x64 mootor | [Tesseract 5.5.3 installer](https://github.com/tesseract-ocr/tesseract/releases/download/5.5.3/tesseract-ocr-w64-setup-5.5.3.20260724.exe) | 26573224 | `bee9e3434bd94fd65387d9be28cd467a41f61b1275383b55b0f59a1331270ae4` |
| `eng.traineddata` | [tessdata_fast commit 87416418657359cb625c412a48b6e1d6d41c29bd](https://raw.githubusercontent.com/tesseract-ocr/tessdata_fast/87416418657359cb625c412a48b6e1d6d41c29bd/eng.traineddata) | 4113088 | `7d4322bd2a7749724879683fc3912cb542f19906c83bcc1a52132556427170b2` |
| `est.traineddata` | [sama lukustatud commit](https://raw.githubusercontent.com/tesseract-ocr/tessdata_fast/87416418657359cb625c412a48b6e1d6d41c29bd/est.traineddata) | 4458101 | `515d4a773682b286369511e83fe412bcff16a92a886f99c761c1d760a7e30456` |

Mootori digest on [upstream release'is](https://github.com/tesseract-ocr/tesseract/releases/tag/5.5.3) avaldatud; plaani uuringus võrreldi kõigi kolme SHA-d allalaaditud baitidega mälus. Midagi ei paigaldatud ega käivitatud. Mootori ja valitud mudelite põhikood on Apache-2.0; tegelike Windowsi DLL-ide sõltuvus- ja litsentsiloend tehakse Task 4-s enne levitamist, kogu paketti ei nimetata Apache-2.0-ks. [Mootori litsents](https://github.com/tesseract-ocr/tesseract/blob/5.5.3/LICENSE), [mudelite litsents](https://github.com/tesseract-ocr/tessdata_fast/blob/87416418657359cb625c412a48b6e1d6d41c29bd/LICENSE).

## Ülesannete sõltuvused ja kontrollikäsud

Task 1 on alus. Task 2 → Task 3; Task 4 võib pärast Task 1 töötada nendega paralleelselt. Task 5 vajab 1–4. Task 6 vajab 1/4; Task 7 vajab 1/5/6. Task 8 vajab 6/7. Task 9 seob 2–8; Task 10 kontrollib tervikut. Koordinaator integreerib ühiseid faile; paralleelsed töötajad ei muuda teineteise omandis olevaid faile.

Allpool `dotnet` tähendab kinnitatud täisteed `C:\Program Files\dotnet\dotnet.exe`; kõik käsud käivad aktiivse töökoopia juures. Pythoni testide jaoks luuakse rakenduse kasutajaprofiilist eraldi virtuaalkeskkond ignored `release/document-validation/runtime` alla ja paigaldatakse sinna olemasolev `tools/drawing_import/requirements.txt`. `PY` tähistab selle täpset `Scripts/python.exe` teed, mitte süsteemi juhuslikku Pythonit. Plaani koostamisel neid käske ei käivitatud.

### Task 1: Lähteruum, mustand ja kinnituse andmeleping

**Files:** Create ülal loetletud viis `Core/Document*.cs` faili; Create `tests/DrawingPrep.Regression/Document/DocumentChecks.cs`, `DocumentCoordinateChecks.cs`, `DocumentDraftChecks.cs`; Modify `tests/DrawingPrep.Regression/Program.cs` (`--document-checks` enne tundmatute lippude haru).

**Interfaces:** Produces ülal fikseeritud DTO-d ning `DocumentChecks.Run(): int`. `DocumentConfirmation` sisaldab revisjoni ja deterministlikku kogu olulise seisu sõrmejälge; `Part` ei ole muutmise/provenantsi mudel.

- [x] **RED:** Lisa kontrollid maatriksi järjekorra, peegelduse ja singulaarsuse piiri jaoks; `A.Then(B).Map(p) == B.Map(A.Map(p))` tolerantsiga `1e-9`. Null-kogus peab JSON-ringil säilima nullina; eraldi detailide ID/revisjon ei tohi ühineda.
- [x] **Run RED:** `dotnet run -c Release --project tests/DrawingPrep.Regression -- --document-checks`; oodatav puuduv uus tüüp/dispatch, mitte keskkonnaviga.
- [x] **Implement:** Lisa DTO-d, maatriksid ja serialiseerimise kokkulepped C# 12-ga; kõik koordinaadid `double`, ühikud ja orientatsioon nähtavad.
- [x] **GREEN:** Sama käsk lõpeb 0; kontrolli singulaarsuspiiri vahetult all/peal/üle ning NaN/Infinity eraldi.
- [x] **Commit:** `feat: add document coordinate and review contracts`.

### Task 2: Dokumendi inspekteerimine, algresolutsioon ja protokoll v2

**Files:** Create `tools/drawing_import/document_contracts.py`, `document_coordinates.py`, `document_source.py`, `document_analysis.py`; Modify `tools/drawing_import/worker.py`; Create `tests/drawing_import/test_document_contracts.py`, `test_document_coordinates.py`, `test_document_source.py`, `test_document_resources.py`.

**Interfaces:** Produces `dispatch(req: dict, output: Path) -> dict`, `inspect_document(req,output) -> dict`, `build_analysis_tile(req,output,policy,deadline) -> dict`. Request v2: `operation=document.inspect`, request ID, local input, 1-based page. Analyze request lisab `source_sha256`, detail ID, lähteruumi tööala/algpunkti, režiimi ja läve. Response v2 kordab taotluse/allika/detaili ID-d, lähteruumi ja kaardistused; tööfailide teed on tööruumi suhtes. V1 `process(req,output)` jääb muutmata ning puuduv `operation` suundub sinna.

- [x] **RED:** Sünteetiline MediaBox 600×400, CropBox `[50,30,550,330]`, pööre 90 annab lähteruumi 300×500. Native 1000×600 pildi maatriks `[0,.5,-.5,0,300,0]` viib `(100,200)` punkti `(200,50)`; sama PDF-teksti/vektori kohalik punkt `(50,100)` peab sinna kattuma. Lisa 0/180/270, EXIF, peegeldus, mask/lõikeala ja mitu pildiviidet.
- [x] **Run RED:** `PY -I -m unittest discover -s tests/drawing_import -p "test_document_*.py" -v`.
- [x] **Implement:** Lisa range v2 dispatch ja atomaarne vastus. PDF API juba lehekohalistele punktidele ei lahutata CropBoxi teist korda. Raster/pilt kärbitakse enne vähendamist; PDF segasisu renderdatakse valitud alalt vähemalt `max(300/72,1/σmin(nativeToSource))` px/punkt tihedusega. Piiri ületamine annab `ROI_PIXEL_LIMIT`, mitte madalama analüüsiresolutsiooni. Raami eelvaade on eraldi koopia.
- [x] **GREEN:** Eelvaate 2048→512 muutus ei muuda töötluspilti/koordinaate. Täpselt 16,777,216 px läbib eelkondi, üks üle peatub enne renderdust. Kõigi ressursside piirid ja allika SHA muutus annavad stabiilse veakoodi; väljunud tööfailitee lükatakse tagasi. Käivita ka `PY -I -m unittest discover -s tests/drawing_import -p "test_worker*.py" -v` (v1 võrdsus).
- [x] **Commit:** `feat: inspect document sources without losing coordinate fidelity`.

### Task 3: Valitud materjalipiirkonna kontuurid ja mõõdujoonte kandidaadid

**Files:** Create `tools/drawing_import/document_contours.py`, `document_measurements.py`; Modify `document_analysis.py`; Create `tests/drawing_import/test_document_contours.py`, `test_document_measurements.py`.

**Interfaces:** Produces `propose_detail_regions(preview,transform,policy,deadline) -> list[dict]`, `extract_seeded_contours(tile,seed,options,policy,deadline) -> dict` ning `extract_reference_primitives(tile,transform,policy,deadline) -> list[dict]`. Inspekteerimise eelvaatest võib pakkuda kuni 64 lähteruumi tööala, kuid mitte lõplikku geomeetriat ega mõõtkava. `document.analyze` tagastab eksplitsiitselt suletud ringid rollisoovituste, päritolu ja lahendamata olekuga; PDF teksti, sirged/noole/abijoone kandidaadid ja ebakindluse. Manual `threshold` 1…254; Auto proovib ainult 160/192/208/224 ning säilitab kõik erinevad usutavad lahendamata ettepanekud koos lävega. Lihtsustuse hälve on 0…0.5 algpikslit (vaikimisi 0.25), hinnangusse kaasatakse rasterdus, lihtsustus ja joonepaksus.

- [x] **RED:** Leheraam + kaks detaili: tekivad valitavad tööalaettepanekud ning eri algpunktid valivad eri detailid, suurim piirkond ei võida. Halli piiriga detail, mis lävel 160 lekib, peab Auto režiimis pakkuma kõrgema läve lahendamata kandidaati. `B8` ja päris ava jäävad eraldi ülevaadatavateks sisekontuurideks. Ühe pikslise piluga välispiir annab `SEED_REGION_OPEN`, mitte automaatse sulgemise. Native 3454×2480 sünteetiline pilt säilitab väikese ava.
- [x] **Run RED:** Task 2 uute Pythoni testide käsk; erista puuduva funktsiooni viga olemasolevate teekide veast.
- [x] **Implement:** Sea taotlusest materjali algpunkt, mitte `argmax`. Eelvaate komponentide ettepanekutest jäta välja leheraami moodi üle 80% lehe laiust JA kõrgust hõlmav kast ning alla 3 eelvaatepikslise lühema küljega jooned; need on ainult ülevaate prioriseerimise reeglid, mitte detaili geomeetria piirang. Operaator saab alati valida muu tööala. Native analüüs nõuab valitud ühe detaili tööala; terve lehega ebaselge raam vajab täpsustamist. Ära vali erinevate lävede tulemuste seast vaikimisi suurimat: esita kandidaadid koos põhjusega. Välispiir/avad on kõik lahendamata, ka väikesed; kirja kahtlus ei kustuta midagi. Välja lekkinud piir, algpunkt joonel või tööala serva puudutav materjal nõuab parandust. Mõõdujoonte tuvastus annab ainult tõendikandidaadid; see ei muuda lõikekontuuri ega paranda selle pilusid.
- [x] **GREEN:** Kontuuride/servade ülempiir peatub selgelt enne ülemäärast eraldamist. Tühistamine/tähtaeg ei väljasta kasutatavat poolikut tulemust. Lisa mõõdunool, abijoon ja tavaline lõikejoon eristatavate kandidaatidena; puuduva otsamärgi puhul pole kindlat seost. Kõik `test_document_*.py` ja v1 testid läbivad.
- [x] **Commit:** `feat: trace seeded detail regions with reviewable holes`.

### Task 4: Lukustatud OCR, piiratud protsessid ja kalkulaatori host

**Files:** Create `tools/ocr/ocr-runtime.lock.json`, `tools/ocr/Build-OcrRuntime.ps1`, `tools/ocr/Test-OcrRuntime.ps1`, `tools/ocr/README.md`; Create `src/Calculaator.App/Services/Documents/DocumentProcessRunner.cs`, `DocumentImportEngine.cs`, `DocumentOcrEngine.cs`; Modify `.gitignore`, `src/Calculaator.App/Calculaator.csproj`; Create `tests/Ui.Smoke/DocumentRuntimeSmoke.cs`, register `document runtime` in `Program.cs`.

**Interfaces:** `DocumentImportEngine.InspectAsync(string input,int page,string workspace,CancellationToken ct): Task<DocumentPage>`; `AnalyzeAsync(DocumentAnalysisRequest request,string workspace,DocumentDeadline deadline,CancellationToken ct): Task<DocumentAnalysisResult>`. `DocumentOcrEngine.ReadAsync(DocumentAnalysisTile tile,DocumentDeadline deadline,CancellationToken ct): Task<DocumentOcrResult>` ja `VerifyNumberAsync(tile,DocumentTextSpan token,deadline,ct): Task<DocumentTextVerification>`. Tulemusel on Available/tekst/põhjused, mitte kasutajale läbiv erind. Mõlemad kasutavad `DocumentProcessRunner.RunAsync(ProcessStartInfo start,DocumentProcessLimits limits,DocumentDeadline deadline,CancellationToken ct): Task<DocumentProcessResult>`; tulemus sisaldab exit/timeout/cancel ja piiratud stdout/stderr. Samas runner'i failis on `DocumentDeadline(TimeProvider clock,TimeSpan timeout)` monotoonse `Remaining` omadusega ning limits: Timeout, MemoryBytes, MaxStdoutBytes, MaxStderrBytes. Testides saab runner'i ja TimeProvider'i süstida.

- [x] **RED:** Lisa võltsitud protsessipiiri/TSV testid: puuduv mootor/mudel, mitte-null exit, vigane UTF-8/TSV, liiga pikk väljund, tühistamine, aegumine, lapse mälu piir ja hiline tulemus. Päris OCR-i katse tööfaili ja mudelite teed sisaldavad ka tühikuid, täpitähti, sulge ning `&`; argumendid peavad jääma eraldi. Käsitsi mustand peab kõigis OCR-i puudumise juhtudes jääma muudetavaks. Tegeliku protsessi piiride test kasutab kontrollitud Windows PowerShelli lapse käske ja ainult testi ajutist kausta, mitte rakenduse tavakäivitust.
- [x] **Run RED:** Registreeri testisektsioon enne käivitust: `dotnet run -c Release --project tests/Ui.Smoke -- --only "document runtime"`; oota uut puuduvat adapterit või manifesti kontrolli viga, mitte tühja filtrit ega native GUI dialoogi.
- [x] **Implement provisioning:** Salvesta ülal olevad URL-id, suurused ja SHA-d lock-faili. Lae ignored `release/ocr-cache` alla, kontrolli suurust/hash'i ning eralda installer värskesse staging-kausta seda käivitamata. Vajalik on NSIS-toega täielik 7-Zip; kasuta kinnitatud build-tööriista ja salvesta selle versioon. Siinses standardasukohas 7-Zipi pole. App-local bootstrap'i lukustatud sisend on [7-Zip 26.04 x64 MSI](https://github.com/ip7z/7zip/releases/download/26.04/7z2604-x64.msi), 2009088 baiti, SHA `0b01334a418654293513449f61d6bfc99e5196ca371e3c3dc961eda57cd535c6`. Ava MSI andmebaas ainult lugemiseks, loe cabinet `_Streams` tabelist Windows Installeri API-ga ja eralda OS-i `expand.exe` abil build-cache'i; paigaldust ega MSI custom action'e ei käivitata. Kontrolli saadud 7z.exe/7z.dll-i NSIS-võimekust ja salvesta payload manifest. [MSI stream API](https://learn.microsoft.com/en-us/windows/win32/api/msiquery/nf-msiquery-msirecordreadstream), [expand](https://learn.microsoft.com/en-us/windows-server/administration/windows-commands/expand). Toote lõppkasutaja 7-Zipi ei vaja. Ära asenda seda pooliku `7zr`/`7za`-ga.
- [x] **Implement runtime:** Stagi ainult `tesseract.exe`, vajalikud DLL-id/configs ja lukustatud mudelid ignored `release/ocr-runtime/tesseract-5.5.3/win-x64` alla; salvesta iga faili hash ja tegelik DLL/litsentside loend. Kopeeri rakendusse `ImportTools/Ocr/...` ning kõik `document_*.py` moodulid `ImportTools` alla. Release desktop publish peab kontrollima manifesti ja märkusi; tavaline build võib töötada OCR-ita. Absoluutne exe + `ArgumentList`, `CreateNoWindow`, `UseShellExecute=false`; käsk `<tile> stdout --tessdata-dir <locked> -l eng+est --oem 1 --psm 11 tsv`. Üldteksti jaoks pole OSD-d; 0/90/180/270 tekstipöörete kastid teisendatakse tagasi ja deduplikeeritakse sama 90 s tähtaja sees. Arvu kontrolllugemine kasutab piiritletud piirkonda `--psm 7` sama tähtaja sees.
- [x] **GREEN:** `Test-OcrRuntime.ps1` kontrollib failihash'e, x64 DLL-sõltuvuste sulgust ja notices; `--version` peab olema 5.5.3, `--list-langs` peab sisaldama eng/est. Suure kontrastse sünteetilise teksti „Paksus 3 mm / Kogus 2 tk” OCR peab leidma väljad 3/2 ja tekstikastid; täpitähtede vigadeta UTF-8 TSV parsingu kontroll kasutab eraldi fikseeritud TSV-d. Ebakindel tegelik OCR jääb ettepanekuks. Adapteri testid läbivad koos `--only "document runtime"`; ükski test ei kirjuta kasutaja litsentsi/seadeid.
- [x] **Commit:** `feat: add pinned offline OCR and bounded document workers`.

### Task 5: Mõõdu sidumine detailiga ja automaatne kalibreering

**Files:** Create `src/DrawingPrep.Core/App/DocumentDimensionAssociation.cs`, `DocumentScaleService.cs`; Create `tests/DrawingPrep.Regression/Document/DocumentScaleChecks.cs`; update `DocumentChecks.cs`.

**Interfaces:** `DocumentDimensionAssociation.Associate(DocumentPartDraft draft,DocumentPage page,IReadOnlyList<DocumentTextSpan> text,IReadOnlyList<DocumentReferencePrimitive> geometry): IReadOnlyList<DocumentDimensionEvidence>`; `DocumentScaleService.Evaluate(DocumentPartDraft draft,IReadOnlyList<DocumentDimensionEvidence> evidence,DocumentScalePolicy policy)` ja `CalibrateTwoPoints(DocumentPartDraft draft,Point2D a,Point2D b,double lengthMm,DocumentScalePolicy policy)` tagastavad `DocumentScaleDecision`. `Confirm(DocumentPartDraft draft,DocumentScaleDecision decision): DocumentPartDraft` kinnitab kalibreeringu, kui revisjon/sõrmejälg klapivad; see ei ole detaili lõppkinnitus.

- [x] **RED:** `100.0 mm / 500 px` üheselt seotud mõõt annab `Suggested`; sama seostamata number annab `NeedsManual`. `(0,0)→(300,400),100 mm`: aligned faktor `0.2`, X-linear `1/3`. Kolm kooskõlalist ja üks sobiv vastuoluline mõõt ei anna automaatset kinnitust. Lisa eri detailid faktoritega 0.2/0.5, mõõduahel, nurk/radius/Ø, kogus/paksus/kuupäev ja kõrvalvaate väärtus.
- [x] **Run RED:** `dotnet run -c Release --project tests/DrawingPrep.Regression -- --document-checks`.
- [x] **Implement:** Seo loetav positiivne mõõt ühe kindla mõõdujoone, otspunktide ja valitud kontuuri mõõdetava vahemikuga. Mitme võimaliku seose korral ära vali lähimat. OCR peab läbima piiritletud kontrolllugemise, ühiku/arvu/kümnendosa ja usalduse (`≥90` mõlemas lugemises) kontrolli; native tekst ei vaja OCR-protsenti. Üldjoonisel lubatakse ühikuteta mõõdu kandidaati ainult operaatori kinnitatud lehe mm-kokkuleppega. Sobivate vastuoluliste tõendite kõrvalejätmine vajab nähtavat valikut/põhjendust; käsimõõdu sisestamine üksi ei kustuta vastuolu. `DwgScaleDecision` vana CAD-poliitikat ei muudeta.
- [x] **GREEN:** Testi iga ülal fikseeritud numbrilist läve kohe all/peal/üle, teadmata otspunktiviga, null/NaN/Infinity. Perspektiiv/NonUniformScale/BrokenView/MissingGeometry jäävad `Blocked` ka käsitsi kalibreerimisel. Sobiv automaatne ettepanek saab kinnituda ilma väärtuse kordussisestuseta; kinnitus näitab tõendi ID-d ja tulemi mõõte.
- [x] **Commit:** `feat: propose document scale only from associated dimensions`.

### Task 6: Metaandmed ja kinnitatud lõikedetaili koostamine

**Files:** Create `src/DrawingPrep.Core/App/DocumentMetadataService.cs`, `DocumentPartGeometry.cs`; Create `tests/DrawingPrep.Regression/Document/DocumentMetadataChecks.cs`, `DocumentGeometryChecks.cs`; update `DocumentChecks.cs`.

**Interfaces:** `DocumentMetadataService.Suggest(DocumentPage page,DocumentPartDraft draft,IReadOnlyList<DocumentTextSpan> text): DocumentMetadataSuggestions`; `Validate(DocumentPartMetadata metadata): IReadOnlyList<string>`; `DocumentPartGeometry.Validate(DocumentPartDraft draft): IReadOnlyList<string>` ja `MakeConfirmedPart(DocumentPartDraft draft): Part`. Metaandmete väärtus ja selle operaatori kinnitus jäävad mustandis eraldi ettepanekust.

- [x] **RED:** ÕÄÖÜ/kirillitsa/pikk joonisenimi säilib NFC-kujul. Eraldi „Kogus:” ja „2tk” kastid võivad seostuda ühte välja; „2fk” ei muutu ise kindlaks „2tk”-ks. Osa A/B saavad eri nimed; üldkogus ei kinnitu mõlemale ilma seoseta. Puuduv kogus jääb nulliks ja tundmatu paksus vajab sisestust. Lisa avatud ring, bow-tie, nullpindala, lahtine ava ja ringi vaikne kadumine.
- [x] **Run RED:** `dotnet run -c Release --project tests/DrawingPrep.Regression -- --document-checks`.
- [x] **Implement:** Parseeri levinud ET/EN nime, tähise, paksuse ja koguse väljad koos ruumilise seosega; arv `3` ei ole üksinda paksus. Koma/punkt on lubatud. Koosta ainult üks outer + kinnitatud hole'id; unresolved roll blokeerib. Eelvalideeri eksplitsiitne sulgemine ja kuuluvus, kasuta `DrawingContours.Check`. Teisenda Y üks kord CAD-ruumi ja anna vanale `MakeParts` API-le `widthMm=canonicalXSpan*confirmedScale`; nõua täpselt üht tagastatud detaili, määra lõplik Name/Thickness ning SourceMeta provenants. `Part.Quantity=1` võib olla kalkulatsiooni tehniline vaikeväärtus, kuid `quantity_was_provided=false` ja mustandi null jäävad alles ning ekspordinimi ei võta kogust Part-ist.
- [x] **GREEN:** Välispiir ja avad saavad sama teguri; tegelik X-span ei segune sisestatud kaldkülje pikkusega. Materjali puudumine ei takista DXF-i; tundmatu materjalikood jääb ettepanekuks, mitte suvaliseks masinamaterjaliks. Kinnituseta/vananenud või mitut välisdetaili sisaldavat mustandit ei ekspordita.
- [x] **Commit:** `feat: preserve document metadata and build confirmed sheet parts`.

### Task 7: Kontuuri parandamine ja ühe detaili revisjoniseis

**Files:** Create `src/Calculaator.App/Services/Documents/DocumentReviewSession.cs`, `DocumentEditHistory.cs`; Create `src/Calculaator.App/Views/DocumentDetailCanvas.cs`; Create `tests/Ui.Smoke/DocumentEditSmoke.cs`, register `document edit` in `Program.cs`.

**Interfaces:** `DocumentReviewSession` exposes `Page`, `Drafts`, `ActiveDraftId`, `Revision`; `ApplyAnalysis(string partId,long expectedRevision,DocumentAnalysisResult result): bool`. Ülejäänud käsud tagastavad void: `ApplyEdit(string partId,DocumentEdit edit)`, `SetMetadata(string partId,DocumentPartMetadata metadata)`, `SetCalibration(string partId,DocumentCalibration calibration)`, `Confirm(string partId)`, `Undo(string partId)`, `Redo(string partId)`. `DocumentEdit` on samas failis kirjeldatud käsud: SetWorkArea/SetSeed/SelectProposal/AddRing/CloseRing/SetRole/AddVertex/MoveVertex/DeleteVertex/DeleteRing/ExcludeEvidence, igaühel lähtekoordinate või ringi/punkti/tõendi ID; tõendi kõrvalejätmisel ka põhjendus. History mutatsioonid annavad alati uue revisjoni. `DocumentDetailCanvas` võtab page/active draft/viewport ning väljastab lähteruumi sündmused `WorkAreaSelected`, `MaterialSeedPicked`, `RingEdited`, `CalibrationPointsPicked`; see ei kirjuta DXF-i ega otsusta OCR-i üle.

- [x] **RED:** Suum+pan+crop+peegeldus säilitab klõpsupunkti. Lisa/liiguta/kustuta punkt, sule käsikontuur, lisa ava ja eemalda tekstiava; undo/redo taastab geomeetria, kuid ei taasta vananenud lõppkinnitust. A muutmine säilitab B kinnituse; pärast A redigeerimist saabuv A vana OCR/trace tulemus jäetakse kõrvale.
- [x] **Run RED:** `dotnet run -c Release --project tests/Ui.Smoke -- --only "document edit"`.
- [x] **Implement:** Redaktor joonistab native-koordinaatides pildi+vektorülekatte ühe viewportiga. Selged režiimid valik, tööala/algpunkt, väliskontuuri joonistamine, ava joonistamine, punktide parandamine ja mõõdu viide. Escape tühistab poolelioleva toimingu; Delete muudab ainult valitud mustandi geomeetriat. History hoiab sügavaid hetkeseise; analüüsi/vaate/kärpe/tõendi muutus tühistab mõjutatud kinnituse.
- [x] **GREEN:** Automaattuvastuseta saab joonistada suletud detaili ja avad ning kalibreerida; viga ei kustuta mustandit. Geomeetriat ei saa kogemata muuta mõõdu kinnitamise klõpsuga. Testid lähevad offscreen ega ava kasutaja joonist või tavalist rakendust.
- [x] **Commit:** `feat: add image contour editing with revision-safe review`.

### Task 8: Eraldi DXF-id, paksusekaustad ja väljastuse kontroll

**Files:** Create `src/DrawingPrep.Core/App/DocumentExportService.cs`, `DocumentDxfVerification.cs`; Create `tests/DrawingPrep.Regression/Document/DocumentExportChecks.cs`; update `DocumentChecks.cs`.

**Interfaces:** `DocumentExportService.Plan(string destination,IReadOnlyList<DocumentPartDraft> drafts): DocumentExportPlan`; `ExportAsync(DocumentExportPlan plan,CancellationToken ct): Task<DocumentExportReport>`. Samas failis: plan sisaldab valmis detailide sügavaid koopiaid, nimesihtide loendit ja vigade loendit; reserveerimine toimub pärast kogu kaardistuse valideerimist. Report sisaldab iga detaili tulemust ning kinnituse/tõendi päritolu. `DocumentDxfVerification.Verify(Part expected,Part reopened,DocumentDxfTolerancePolicy policy)` kontrollib ülal fikseeritud bbox/pindala/sulgemise/avade lepingut lisaks olemasolevale kirjutajakontrollile; policy elab samas verifitseerimisfailis.

- [x] **RED:** Paksus 3/2,5 eraldub `3mm`/`2.5mm`; nimega Osa_A ja kogusega 2 tuleb `Osa_A_2TK.dxf`, null-kogusega `Osa_A.dxf`. Lisa NFC-nimed, keelatud märgid, CON, lõputühik/punkt, case-insensitive kokkulangevus ja muutumatu lähtefail. Väljastuse plaan ei tohi kasutada Part.Quantity vaikeväärtust sufiksina.
- [x] **Run RED:** `dotnet run -c Release --project tests/DrawingPrep.Regression -- --document-checks`.
- [x] **Implement:** Hoia nähtav detailinimi ja failinimi eraldi. Windowsi keelatud märgid asendatakse `_`-ga; reserveeritud/tühja nime, kokkulangevuse või lõpliku tee üle 240 UTF-16 ühiku puhul näita parandamist vajavat kaardistust, ära kärbi tähist vaikselt. Paksusekaust on invariantse kümnendpunktiga. Kontrolli kogu nimeplaan enne faile; iga fail läbib `PreparedDxfExportService.Export` ja eraldi taasavamise. Ära muuda vana kirjutaja overwrite-käitumist teistele voogudele; uus seanss tagab sihtide uudsuse.
- [x] **GREEN:** Võrdle sõltumatult mõõte, netopindala ja ringe kõigi tolerantsipiiride all/peal/üle. Tahtlikult muudetud uuesti loetud geomeetria peab läbi kukkuma. Osaline I/O-viga jätab juba kontrollitud failid alles, märgib ebaõnnestunud detailid ja ei väida kogu seanssi valminuks; korduse uus seanss ei kirjuta eelmist üle. Aruanne/ajutised failid jäävad oma seansi sisse.
- [x] **Commit:** `feat: export reviewed document parts by thickness and quantity`.

### Task 9: Ühtne ülevaatusaken ja puhastaja ühendus

**Files:** Create `src/Calculaator.App/Views/DocumentPreparationWindow.cs`, `DocumentPreparationWindow.Analysis.cs`, `DocumentPreparationWindow.Review.cs`, `DocumentPreparationWindow.Export.cs`; Create `src/Calculaator.App/Services/UiLanguage.Documents.cs`; Modify `DrawingPreparationWindow.cs`; Create `tests/Ui.Smoke/DocumentWorkflowSmoke.cs`, register `document workflow` in `Program.cs`.

**Interfaces:** `DocumentPreparationWindow(string? initialFile=null)`; `OutputDirectory` pärib sama seansi kausta; `ResultParts` sisaldab ainult kinnitatud detaile, kui kasutaja valib Lisa kalkulatsiooni. Eraldi Salvesta DXF-id ei lisa kalkulatsiooni. Olemasoleva puhastaja nupp `Pildist / PDF-ist detailid…` avab selle akna; käsitleda saab PDF/PNG/JPG/JPEG/BMP/TIF/TIFF/WebP faile. Native DWG/DXF jääb senisesse rollipuhastajasse.

- [x] **RED:** Sünteetilisel kahe detaili lehel näita pilt+ülekate, vali A/B, paranda vale ava, kinnita automaatne 100 mm ettepanek ilma kordussisestuseta ning kasuta teisel detailil käsimõõtu. Muuda nime/paksust/valikulist kogust ja ekspordi kahte õigesse kohta. Puuduva OCR-i ja trace-vea korral jõua sama tulemuseni käsijoonistuse/andmetega.
- [x] **Run RED:** `dotnet run -c Release --project tests/Ui.Smoke -- --only "document workflow"`.
- [x] **Implement:** Vasakul detailide loend, keskel ühine pilt/ülekate, kõrval aktiivse detaili mõõdutõend ja väljad; töörežiimide tööriistariba ning üks lõplik kinnitus detaili kohta. Analysis partial omab üht 90 s DocumentDeadline'i: trace → OCR-tekst → seosekandidaadid → kandidaatide piiritletud arvu kontrolllugemine → ühine tulemus; ainult üks expectedRevision/hash-iga kontrollitud tulemus kantakse mustandile. Ajaliselt ära jäänud OCR ei takista trace ja käsitöö tulemuse ülevaatust. Seejärel arvutatakse uue revisjoni mõõdu/metaandmete ettepanekud; vana revisjoni tulemus ei saa uusi valikuid asendada. Mõõdu allikas/lõik tõstetakse esile; ebaselged väljad ja piirangud on parandatavate tegevustega. ET/EN, olemasolev teema, klaviatuur ja ligipääsetavad nimed. Vaikeaken 1280×860, miinimum 1000×650; väiksemal alal kerivad väljad, lõuend säilitab vähemalt 320×240 tööala. Kausta tühistamine/akna sulgemine ei kirjuta faile ega lisa kalkulatsiooni.
- [x] **GREEN:** Testi ET/EN kõiki nähtavaid tekste, miinimumakent, 125/150% skaleeringut ja tab-järjekorda. Hilinenud analüüs, source-hash muutus ja akna sulgemine ei rakenda vana tulemust. Ühe detaili ebaõnnestumine säilitab teiste kinnitused. Vana `drawing output folder`, CAD-rolli ja mõõtkava sektsioonid läbivad.
- [x] **Commit:** `feat: connect document detail review to the calculator cleaner`.

### Task 10: Täielik kontroll, pakend ja ülevaadatav arendusharu

**Files:** Modify `tests/run-all.cmd`, `JOONISTE_HULGIPUHASTUS.md`, `MUUDATUSTE_LOGI.md`; Create `PILDIST_DXF.md`, `docs/superpowers/plans/2026-10-20-image-to-dxf-validation.md`. Task 4 publish-kontroll ja manifest peavad sisalduma tootepaketis.

**Interfaces:** `tests/run-all.cmd Release` hõlmab `--document-checks` ja uued UI-sektsioonid; eraldi allolevad Pythoni ja OCR-paketi kontrollid on kohustuslikud ning neid ei esitata läbituna, kui need olid skipitud. Valideerimisaruanne seob tulemused täpse Git-puu ja paketi hash'iga.

- [x] **RED:** Lisa komplekti registreerimise kontroll, mis jääb punaseks, kui v2 moodul või lukustatud OCR-payload publish-kaustast puudub. Dokumenteeritud töövoo ja sihtnimede testid peavad kasutama päris toodetud DXF-i, mitte üksnes DTO eeldusi.
- [x] **Run/fix:** `dotnet build Calculaator.sln -c Release`; `tests\run-all.cmd Release`; `PY -I -m unittest discover -s tests/drawing_import -p "test_document_*.py" -v`; sama `test_worker*.py` jaoks. Kõik väljumiskoodid 0, skip pole OCR/Python-i vastuvõtt. Ära käivita samasse väljundisse uut build'i jooksva WPF-testiga paralleelselt.
- [x] **Package verification:** Koosta ajutine Release `win-x64` desktop publish väljapoole lähtefaile, kontrolli OCR manifesti/keeli/DLL-märkusi ning käivita paketi moodulite vastu samad töötlustestid ja sünteetiline UI-voog. Olemasolev hinnangulise PDF-i eksportkeeld, CAD CUT/ENGRAVE ja litsentsirežiimi muutmatus peavad säilima. Kasutaja näidise kohalik katse peab võimaldama eraldi Osa A/B vaate, õige mõõdu kinnituse või käsiviite ja korrektse nime; ebatäpne OCR ei või anda vaikset vale nime/paksust/kogust.
- [x] **Review:** Salvesta analüüsi/paketi logid ja täpse puu kontrollid; sõltumatu lõppülevaatus peab kontrollima eriti koordinaate, kalibreeringu tõendeid, revideerimise vananemist ja ülekirjutuste puudumist. Paranda leiud ning korda ainult puudutatud kontrolle. Ülejäänud muutmata komplekte pole vaja pärast juba rohelist tulemust põhjenduseta korrata.
- [x] **Commit/publish:** Salvesta kontrollitud muudatused, avalda sama haru SHA GitHubis ja Forgejos, kontrolli serveritest kõigi harude/tag'ide võrdsust, loo draft PR maini ja lisa selle artefakt vestlusele. Maini liitmist ega GitHub/Forgejo release'i ei tehta selle sammu raames automaatselt. Valideerimisaruandesse ei lisata kliendi joonise sisu ega täielikke failiteid.

## Enesekontroll ja üleandmine

Plaani koostaja kontrollib iga kavandi nõude seose ülesande/testiga, tüüpide ja meetodite kirjapildi, kõik numbrilised piirjuhud, kohaliku OCR-i tõelise pakendamise ning algallika muutumatuse. Kontuuritöö ei sõltu OCR-i edust; OCR ei saa kinnitada geomeetriat. Kalibreeringu kinnitus ei saa kõrvaldada teadaolevat moonutust.

Kaetuse kontroll: lähteruum/native lahutus ja allika muutmatus → 1/2; vaate ja materjalipiirkonna valik ning augud/tekst → 3/7; kohalik OCR ja käsitsi fallback → 4/6/9; automaatne seostatud mõõt ja käsiviide → 5/9; nime/paksuse/koguse seosed → 6/8; redigeerimine ja vananenud vastused → 7/9; eraldi DXF-id, taasavamine ja ülekirjutuste puudumine → 8; kasutaja juhend, päris näidis ja levipakett → 10. Ühtegi kinnitatud kavandi nõuet ei jäeta hilisemaks nimetamata etapiks.

Enesekontroll 20.10.2026: võrreldud kõigi kavandi osadega; maatriksi/DTO/teenuse lepingud on ülesannetes nimetatud, numbrilised väravad ja artefaktide SHA-d fikseeritud. Eri lävede kontuurikomplektid on eraldi ettepanekud, mitte kokku liidetud detail; osaline OCR ei saa jätta vana kinnitust kehtima. Viis Review Focus juhtu on vastavate ülesannete testides. Kontrollkäsud on plaanis, mitte selle koostamise ajal läbitud testid.

Soovitatud teostusviis: **agentidega ülesannete kaupa**, koordinaatorile jääva integratsiooni ja Gitiga. Lähteruumi, mõõdu, redaktori revisjoni ja ekspordi vaheline eksimus võib anda näiliselt korrektse, kuid vale suurusega DXF-i; eraldi värske ülevaatus iga lõpetatud üksuse järel on siin põhjendatud. Task 2/3 ja Task 4 saab pärast ühiste lepingute fikseerimist lahus töödelda. Teine võimalus on koordinaatori teostus samas vestluses koos ühe värske lõppülevaatusega. Enne koodi vajab see plaan kasutaja ülevaatust ja valitud teostusviisi.
