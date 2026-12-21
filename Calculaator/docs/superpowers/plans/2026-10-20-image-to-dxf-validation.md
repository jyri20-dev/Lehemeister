# Pildist/PDF-ist DXF-i integratsiooni vastuvõtt

## Parandatud pakett (commit a7101c9) — 21.10.2026

Seis 21.10.2026: **PARANDATUD KOHALIK PAKETT ON VALMIS, KUID SELLE VASTUVÕTT ON OSALINE**. Pakett on seotud commit'iga `a7101c99813928121fcb23e316c32cebc794d8f7` (puu `1c494785ed03bb7e03e484bc1e5d46c11603d499`), mis parandab ülevaatuses leitud kuus olulist viga I1–I6. Paketi väravad, paketi Python-komplektid, sünteetiline UI-voog, kliendinäidis ning vastuvõtujuhtumid P1, P2, P4, P5 ja P6 läbisid. **P3 (päris OCR → seos → automaatne rastermõõt) ei läbinud**: päris tootja tulemus ei täitnud toote enda mõõdugeomeetria väravat (põhjus allpool). Tavapärase rakenduse käivitamist või kasutaja profiili lugemist nõudvad kontrollid jäid tegemata. Esialgne pakett `41d2071` **ei sisalda I1–I6 parandusi**; selle tulemused jäävad ajaloolise tõendina allpool.

### Sidumine lähtekoodi ja paketiga

- Commit `a7101c99813928121fcb23e316c32cebc794d8f7`, puu `1c494785ed03bb7e03e484bc1e5d46c11603d499`. Töökoopia oli enne ja pärast kogu kontrolli puhas; kõik 613 külmutatud `src/`, `tests/` ja `tools/` lähtefaili (loendi SHA-256 `43eef568add72ed498761e40bc5493b8ccdf20cadf439ee339afb6e520976c46`) vastasid pärast kontrolli samale räsile. Töötaja ja kuus `document_*` moodulit, `requirements.txt`, kolm juhendfaili ja kolm paketi verifier-faili vastavad baitide kaupa lähtele. Pythoni tootmismooduleid ei muudetud võrreldes `41d2071`-ga.
- Publish: Release win-x64 self-contained, `<publish>` = `release/document-validation/publish-a7101c9-win-x64`.
- Kohalik ZIP `release/document-validation/Calculaator-image-to-dxf-a7101c9-win-x64-local.zip`: **625 642 309 baiti**, **4105 unikaalset kirjet** (4104 inventeeritud payload-faili + manifest), SHA-256 **`a4ac74f5a83da807fcb88c21310268129592c4d7bbb427c66be2d508e63b2577`**. ZIP CRC läbis; absoluutseid, ülakausta või kaldkriipsu-vigaseid kirjeid pole; kirjete nimekomplekt on sama mis `41d2071` ZIP-is. `BUILD-VALIDATION.json` SHA-256 `4596634b761faf8ceeb43fcb852bdaed0a7cb1f50c349fe3a1fc432d5ddbddaa`; manifest ei räsi iseennast. 545 genereeritud cache-faili jäeti välja; kliendifaile, harness'i, probe'e, logisid, dump'e ega parandusfaile arhiivis pole.
- ZIP-is olevad `PILDIST_DXF.md`, `JOONISTE_HULGIPUHASTUS.md` ja `MUUDATUSTE_LOGI.md` on commit'itud `a7101c9` tekstid. Hilisemad lühikesed sõnastuslisandid töökoopias ei ole ZIP-is.
- Pakett on kohalik avaldamata arenduspakett. Microsoft Visual C++ v14 x64 eeltingimus, puhta Windowsi VM-i kontrolli puudumine ning native-taasehituse, litsentsi ja avaldamise piirangud kehtivad nagu ajaloolise paketi juures.

### Tulemused

| Värav | Tulemus |
|---|---|
| Repo värav `tests\run-all.cmd Release` commit'il `a7101c9` (koordinaatori käivitus, logid ignoreeritud kaustas) | Ehitus 0 viga. Kõik komplektid läbisid: Ui.Smoke **1967/0** (kordus lühikese `TEMP`-iga, vt allpool), Nesting.Responsiveness läbis kordusel pärast ajapiiri möödalaskmist, role-checks 60/0, document-checks 386/0 (neist 73 eksporti), cleaner 151. |
| Paketi värav: publish, kokkupanek, `Verification/tests/Verify-DocumentPackage.ps1 -CheckNegativeCases` | Publish väljumine 0 (automaatne range OCR-gate läbis). Kokkupanek 0 (baidiseos läbi). Värav 0: eemaldatud `document_analysis.py` ja `est.traineddata` lükati tagasi; seejärel 51 räsi, 34 x64 PE, eng+est, märkused ja päris OCR. |
| Tegeliku paketi CPython `-I` probe | Väljumine 0 (CPython 3.13.16, kaheksa täpset sõltuvust, isoleeritud teed, päris inspect/analyze). |
| Paketi Python `test_document_*.py` / `test_worker*.py` paketi moodulite vastu | **51 testi** ja **39 testi**, mõlemad väljumine 0, **0 vahelejätmist**; seitse imporditud moodulit ning 2 + 4 töötajaprotsessi olid paketi omad. |
| Vastuvõtt P1 (lahendamata päris ettepanek) | **Läbis** (11/11 kontrolli). |
| Vastuvõtt P2 (inspekteeritud vaate omandus) | **Läbis** (23/23). |
| Vastuvõtt P3 (päris OCR → seos → mõõt) | **Ei läbinud** (28/30 kontrolli); vt allpool. |
| Vastuvõtt P4 (ainult vektor-PDF käsimõõt) | **Läbis** (14/14). |
| Vastuvõtt P5 (jälje sulgemine ja redigeerimine) | **Läbis** (22/22). |
| Vastuvõtt P6 (nähtav vastendus, vead, osaline tõrge) | **Läbis** (28/28). |
| Sünteetiline pakett-UI voog | **Läbis**, sh püsiv `ExportPreview` ja `ExportResults`. |
| Kliendinäidis (privaatne, 2 detaili) | **Läbis**: kaks DXF-i, writer- ja sõltumatu readback-kontroll, ezdxf millimeetrid / CUT / suletud kontuurid; allika SHA muutumatu. |
| Arhiiv | **Läbis** (ZIP, CRC, liikmelisuse kontroll). |

Kogu GUI-objekte loov kood (WPF harness) ja kõik muud käsud töötasid eraldi, kasutajale nähtamatul töölaual job-objektis; ühtegi akent kasutaja ekraanile ei avatud.

### Vastuvõtujuhtumid P1–P6

Kõik juhtumid kasutasid paketi päris Pythoni töötajat ja päris Tesseracti läbi protsessisalvesti, mis käivitab alati päris protsessi ning tagastab tulemuse muutmata. Ühtegi DTO-d, OCR-usaldust ega kontrolli-ID-d ei valmistatud. Sünteetilised allikad (vektor-PDF-id, PNG, manustatud rastriga PDF) loodi paketi Pythoniga.

| Juhtum | Päris tootja tulemus ja kontroll |
|---|---|
| P1 | Päris töötaja analüüs andis kolm ettepanekut, kõik rõngad lahendamata. Ettepaneku valik päris liideses toob nähtavale rõngad ja identiteedi, ei lisa selgesõnalist välispiiri, säilitab alternatiivid ega kinnita midagi. Tootja soovitatud rõngas muutub välispiiriks ainult päris rollinupuga; päritolu jääb RasterTrace. |
| P2 | Inspekteerimine säilitas eelvaate-komponentide soovitused (`PREVIEW_COMPONENT_ONLY`), natiivseid rastreid ei olnud; operaatori tööala loob täpselt ühe oma vaate. Jälitatud kontuuriga ei teki omandi tõttu ühtegi tagasilükkamist. Käsitsi täpse välispiiriga seostub natiivne mõõt omandi ebaselguseta (automaatne mõõt 0,2 mm/pt) ja paksus 3 mm tuleb allikaga tekstist ettepanekuna. Päris teine, kattuv operaatori vaade tühistab esimese kinnituse, päris seos annab `TEXT_VIEW_AMBIGUOUS` ning tagasivõtmine ei taasta kinnitust. |
| P3 | Päris Tesseract (psm 11 neljal pöörel ja psm 7 kordus): lugemine 95,7 ja sõltumatu kordus 96,5, mõlemad ≥ 90, ning kõik OCR-i ja omandi väravad läbitud. Seos ei jõua siiski rastergeomeetria väravast üle: tulemus `COMPLETE_UNIQUE_DIMENSION_GEOMETRY_REQUIRED`, automaatne mõõt jääb `NeedsManual`. Oodatud oli Suggested ≈ 0,1 mm/px. Manustatud rastriga PDF jääb õigesti automaatse mõõdu jaoks sobimatuks. Lisakontroll (selgelt märgitud deklareeritud kontrollgeomeetriaga): päris OCR tulemus ja päris lehe omanik → seos tõestab omaniku ise (`raster-0`), Suggested ilma käsimõõduta; puuduv, kattuv, tundmatu lõikega ja ebaselge omanik ning rikutud koopiad (võõras omanik, vale revisjon, usaldus 89, teine number) lükatakse tagasi. See lisakontroll ei asenda toote enda geomeetria tulemust. |
| P4 | Päris vektor-PDF, 0 natiivset rastrit: analüüs, rolli määramine, käsitsi kaks punkti ja pikkus 100 mm annavad Suggested (omanikku pole vaja), kinnitus, eksport ja readback. Välispiiri päritolu jääb RasterTrace. |
| P5 | Päris töötaja rõngas kordab esimest punkti; redaktor eemaldab ainult selle lõppdubleerimise. Kursori valik ja nihe, lisamine, kustutamine ning Tagasi/Uuesti muudavad igal sammul täpselt ühte loogilist tippu (lisasegmenti ei teki); redigeeritud jälg kalibreeriti, kinnitati, eksporditi ja avati sõltumatult. |
| P6 | Kahe vaate PDF: püsiv `ExportPreview` näitab `Map:A → 3mm\Map_A.dxf`; teine `Map?A` annab nimekokkupõrke mõlema detaili ja põhjusega; kehtetu plaan ei kirjuta ühtegi faili, raportit ega seansikausta. Nimi parandati päris väljaga (eelvaade uueneb juba trükkimisel). Päris `DocumentExportService`'i sünkroonne progress lõi oma takistuse alles pärast esimese faili kinnitamist: esimene fail kinnitati ja säilis, teine ebaõnnestus tegelikult, `ExportResults` näitab detaili, tee, täpse I/O põhjuse ja parandussoovituse; valet „kõik valmis” ei teata. Pikim planeeritud tee 184 märki (< 240). |

Allikate muudatused pärast esimest täiskäiku: ettevalmistatud generaatoriga esimene käik andis P2 puhul vea, sest üks mõõdu laienduse joon lõppes 300 dpi komposiidis vaid ~17% kaetud piksliga ja toote täpne nähtavuskontroll (iga proov < 192) jättis selle kinnitamata; joone vaba ots nihutati 0,4 pt võrra. P3 puhul luges Tesseract tühikuta teksti „100.0mm” usaldusega 86,6 / 89,97 (< 90) ja tagasilükkamine oli õige; allika tekst muudeti kujule „100.0 mm” (lugemine 95,7 / 96,5), mille number on eraldi sõna ilma ühikuta, mistõttu operaator kinnitas ühiku päris märkeruuduga „Arvud on millimeetrites”. Mõlema esimese käigu tulemused säilivad privaatses diagnostikas. P2 lõppjuhtumis joonistab operaator täpse välispiiri, sest jälitatud kontuur ei asu kunagi täpselt natiivsel laienduskirjel.

### Piirangud ja leitud toote käitumine

- **P3 ebaõnnestumise põhjus (toote disain, ei kuulu I1–I6 alla).** Rastermõõdu automaatseks seoseks peab mõõdu laienduse joon lõikuma jälitatud rõngaga täpselt ühes punktis ning selle laienduse otsa ebakindlus peab olema ≤ 1 piksel. Rõngas asub piksli lahtri piiril ja laienduse joon ristub kontuuri sama servaga, mis liidab need ühtseks jooneks; diagnostilistes proovides oli mõõdetud ebakindlus 851–1001 px. Tavalise joonisega seetõttu rasterpildist automaatset mõõtkava ei saavutata ning operaator peab andma käsimõõdu (sama mis kliendinäidisel). Natiivse PDF-i automaatse mõõdu jaoks peab operaator joonistama täpse välispiiri. Otsus, kas see on soovitud käitumine, jääb koordinaatorile.
- Toote nähtavuskontroll on piksli tasemel range: vaba joone ots võib 300 dpi komposiidis jääda kinnitamata, kui lõpp-piksel on vähem kui ~25% kaetud.
- Sünteetilised allikad kinnitavad ahelat ja väravaid, mitte kliendi rastri tootmistäpsust.
- **Tegemata.** Paketi `Calculaator.exe --session-selftest` ja AppBase'i vaikimisi Pythoni avastamise kontroll jäid tegemata, sest need käivitaksid tavapärase rakenduse binaari või loeksid kasutaja profiili teed; erinevalt `41d2071` käigust neid siin ei tehtud. Ui.Smoke'i, role-checks'i ega document-checks'i ei korratud selle paketi jaoks eraldi; need on koordinaatori repo värav. Paketi OCR-gate kasutas PowerShell 7.6.5 binaari, mis oli sellel masinal olemas ainult teise tööriista kaasatud runtime'is.
- **Ui.Smoke ja `TEMP`.** Ui.Smoke'i ekspordikontrollid vajavad piisavalt lühikest `TEMP`-i: DXF-eksportija keeldub üle 240 märgi seansiteest (sihtkaust + 63-märgine seansikaust + paksuskaust + failinimi). Esimene käik pika repo-sisese `TEMP`-iga ebaõnnestus kahe ekspordikontrolli pärast ainult selle tõttu; kasutaja tavalise lühikese `TEMP`-iga tuli 1967/0. Kõik käesoleva kontrolli eksporditeed hoiti lühikesed.

### Tõendid

Kõik tõendid (logid, JSON-id, harness'i allikad ja räsid, protsessisalvestused) on ignoreeritud kaustas `release/document-validation/pk-a7101c9/`: `logs/` (publish, kokkupanek, värav, probe, Python, arhiiv, liikmelisuse kontroll, `a7101c9-source-before.json` ja `-after.json`), `o6/cases.json` (P1–P6 kontrollid ning päris protsesside kirjed), `su1/` (sünteetiline voog), `cu1/` (kliendinäidis, privaatne). Varasemad ebaõnnestumised ja diagnostika (`o1`–`o5`, `dbg/`) on samas kaustas.

### Lõppülevaatus ja hilisem parandus (21.10.2026)

- Ühekordne piiratud lõppülevaatus (`14743ff..a7101c9`) tehti neljal sõltumatul ülevaatajal (Opus, ainult lugemisõigusega tööriistad). Hinnangud: I1, I2, I3, I5 ja I6 on lahendatud. I4 on lahendatud ilma rasterpildita PDF-i puhul. Kui vektor-PDF-is on kasvõi üks rasterpilt (nt logo), jääb jälitatud kontuuri käsikalibreerimine lehepõhise rastrireegli alla; see vajab otsust. Critical-leidu ei olnud.
- P3 põhjus on kõigi nelja hinnangul sama: `DocumentDimensionAssociation.Extensions` nõuab, et abijoon lõikuks valitud välispiiriga täpselt ühes punktis (1e-7); 1 px ebakindlus piirab ainult hilisemat otspunkti viga. See on varasem disainipiirang, mitte I3 paranduse viga. Tulemus on ohutu (valet mõõtkava ei teki), kuid rasterist automaatne mõõtkava praktiliselt ei käivitu.
- Ülevaatus leidis ühe uue olulise vea: ühe detaili muutmine, tagasivõtmine või ennistamine asendas teise, muutumata detaili ootel (kinnitamata) käsimõõdu automaatse otsusega. Parandatud commit'is `16f3d77`: aken jätab otsuse alles ainult sama, muutumata detailikirje jaoks; iga uus kirje hinnatakse uuesti. Ui.Smoke „document workflow” RED 312/4 → GREEN 316/0, täis-Ui.Smoke **1973/0**, Release ehitus 0 hoiatust. See parandus **ei ole** kohalikus paketis `a7101c9`; pakett ei ole tarnitud ega avaldatud.
- Ülejäänud leiud on väiksemad (eelvaade ei näita rakendamata paksust/kogust, eelvaade arvestab kinnitamata detaile, vanad ekspordi tulemused jäävad ekraanile, failikokkupõrke korral eksitav nõuanne, kinnitatud terve lehe detaili vaikne tühistumine, kasutajaliidese lõime koormus, testide lüngad). Need on draft PR-is järgmiseks korduseks loetletud.

# Ajalooline: pakett 41d2071 (20.10.2026) — ei sisalda I1–I6 parandusi

Alljärgnev kirjeldab 20.10.2026 pakette, sh commit'i `41d2071` ZIP-i. See on ajalooline tõend ega kehti parandatud paketi kohta: I1–I6 parandused (commit `a7101c9`) ei ole selles paketis. Parandatud paketi tulemused on eespool.

Seis 20.10.2026: **RAKENDAJA KOHALIKUD FUNKTSIONAALSED JA PAKETIVÄRAVAD LÄBITUD**. Lõplik vaikimisi UI-komplekt läbis 1904 kontrolli ning tegeliku paketi OCR/Python, sünteetiline UI ja kliendinäidise kahe parandatud DXF-i eksport/taasavamine läbisid. Algse täiskäsu tegelik väljumiskood 1 ja hilisemad sihitud 0-tulemused säilivad eraldi tõendina. Sõltumatu Task10/terve haru lõppülevaatus ja avaldamine kuuluvad koordinaatorile.

## Sidumine lähtekoodi ja paketiga

Tegelik `run-all` ehitus kasutas commit'i `06bc4c81920144f204e0dc948b84daccd2317eb6`, puu `b03cf326208da4e39be8760a705d47385a0696e1`; täislahenduse ehituses oli 0 hoiatust ja 0 viga. Varasem eraldi täisehitus/restore kasutas commit'i `07393fa4f23375769cc33b70202e840410e80c5a`, puu `fcf2575570b18a085a7c280af51c975709bbe78b`. Hilisem ainult tõendusproosa commit ei muuda kompileeritud koodi päritolu.

Lõplik tegelik self-contained win-x64 pakett kompileeriti commit'ilt `41d2071e3855ac2672dde70cd7febea2dc6d1ab5`, puu `b4d9f8b61eb9c1ac283cb4600de9cb47a4a61946`. Võrdlus algse täiskäigu puuga näitab täpselt kaht UI-testifaili ning üht tootmis-UI nupupaigutuse muudatust; backend/Python jäid samaks. Kõik 611 külmutatud lähte-/testifaili vastasid enne ja pärast paketi/kliendikatseid samale SHA-256 loendile.

Kohalik ZIP `release/document-validation/Calculaator-image-to-dxf-41d2071-win-x64-local.zip`: **625 635 417 baiti**, **4105 unikaalset kirjet** (4104 inventeeritud payload-faili + manifest), SHA-256 **`541b93fa4ca8fa3b7a0f46d19715112c0d449064e73ca3990f8b852d4377a6b2`**. ZIP CRC läbis, absoluutseid/ülakausta liikvaid kirjeid polnud. `BUILD-VALIDATION.json` SHA-256 on `2735ab48a03d88509780416e810f1c8c587e3f3ffca7eb906d01a8570d0df889`; manifest ei räsi iseennast, kogu ZIP-i räsi seob selle ülejäänud sisuga. 545 genereeritud cache-faili jäeti välja; kliendifaile, privaatset harness'i/probe'i, parandusi, dump'e ega logisid arhiivis pole.

Pakett on kohalik avaldamata arenduspakett. GitHubi/Forgejo haru, mustand-PR, sõltumatu lõppülevaatus ja serverite viidete võrdsuse kontroll kuuluvad koordinaatori lõppraporti juurde. Maini liitmist ega release'i see töö ei tee.

## Tegelikud kontrollid

Kõik käsud käivitati töökoopias, täpse `C:\Program Files\dotnet\dotnet.exe` abil ja ignoreeritud töökausta `TEMP`/`TMP`-ga. Logid ning failipõhised lähtekoodi räside loendid säilivad `release/document-validation/` all.

| Käivitus | Tegelik tulemus |
|---|---|
| `dotnet restore Calculaator.sln --force-evaluate --disable-parallel -nr:false` | Väljumine 0, kõik 30 projekti, tavaline võrgu-audit taastatud, hoiatusi ega NU1900 polnud. Auditi tulemus ei ole üldine turvasertifikaat. |
| `dotnet build Calculaator.sln -c Release --no-restore -m:1 -nr:false -p:UseSharedCompilation=false -v:minimal` | Varasema ülal nimetatud puu täisehitus: väljumine 0, 0 hoiatust / 0 viga. |
| `cmd /d /c tests\run-all.cmd Release` | Puu `b03cf326…` täisehitus 0 hoiatust / 0 viga; makrokäsu väljumine **1**, täpselt Licensing ja Ui.Smoke ebaõnnestusid. Ülejäänud käivitatud komplektid lõpetasid edukalt. |
| `dotnet run --no-build -c Release --project tests/Licensing` piiratud registriligipääsuga järelkatsena | Väljumine 0, 24 kontrolli; kasutaja HKCU proovivõtme tunnistaja enne/pärast oli sama. Kõik selle testi kirjutused olid oma ajutises kaustas ja machine scope'is. |
| `dotnet run --no-build -c Release --project tests/DrawingPrep.Regression -- --role-checks` | Väljumine 0, 60 kontrolli / 0 ebaõnnestunud stsenaariumi. Käivitatud eraldi, sest makro vealipp jätab selle hilise rühma vahele. |
| Lukustatud arenduse Python `-I -m unittest discover -s tests/drawing_import -p 'test_document_*.py' -v`, seejärel `test_worker*.py` | 51 ja 39 testi, mõlemad väljumine 0, 0 vahelejätmist. See Conda-põhise venv'i tulemus on eraldi baasjoon, mitte paketiruntime'i tõend. |
| Puhas ametlik CPython 3.13.16 `-I portable-suite-launch.py <staged-package> <copied-tests> <pattern> <evidence>` mõlemale mustrile | Samad muutmata testid: 51 testi / 12,619 s ja 39 testi / 5,296 s, väljumised 0, 0 vahelejätmist. Kõik seitse imporditud moodulit ja 2+4 töötajaprotsessi olid tegelikus ettevalmistatud paketis; baidid vastavad külmutatud lähtele. Lõpliku publish'i tegelike baitide ja teedega värske kordus on allpool eraldi kirjeldatud. |

Täiskäigu lõpule jõudnud rühmade täpsed loendused on ignoreeritud `task10-run-all-summary.json`-is; `PASS`-ridade arv ja komplekti enda kokkuvõte eristatakse seal. Edukad rühmad olid Nesting.Regression (514 PASS-rida), Input.Regression (185 põhikontrolli ja 3 lisakontrolli), DrawingPrep.Regression (355), CutTime.Calibration (347 PASS-rida), Monitor.Export (238), CuttingParameters (239 PASS-rida), Machines.Config (227), Web.TwinLine (29), HumanFactor (136), FinalCheck (379), Settings.Package (78), Config.Upgrade (140), Quote.History (29), Runtime.Policy (10 PASS-rida), LicenseServer (26), Update2718 (21), Update2719 (17 PASS-rida), Step.Import (91), Nesting.Quality (94), Nesting.Responsiveness (52), cleaner-checks (151) ja document-checks (386, sisaldab 73 ekspordikontrolli).

Algne Licensing peatus piiratud hosti HKCU lugemisõiguse SecurityException'iga; ülaltoodud sihitud järelkatse läbis sama tegeliku muutumatuse võrdluse. Dokumendi UI-rühmade 304 varast PASS-rida ei ole terve Ui.Smoke'i läbimine.

## Kaks UI-harness'i tõrget ja kõrvalmõju piir

Esimeses täiskäigus jättis dokumenditesti paigaldatud DispatcherSynchronizationContext varasema konteksti taastamata. Hilisem seadistuskatse ootas STA-l sünkroonselt asünkroonset failikirjutust ja jäi seisma. Ainult värskelt kontrollitud töökoopia UI-lapsprotsess peatati; täiskäik jätkas ülejäänud rühmi.

Järgmises sihitud UI-katses tuvastas koordinaator privaatse native-/managed-dump'iga teise tõrke: senine testihost päris `App.OnStartup` käivitas tavapärase rakenduse alguse ning järjekorda pandud `MainWindow.ShowPendingConfigUpgradeAsync` avas seadistuse impordiküsimuse modaalakna legacy rollitesti dispetšeripumba ajal. See ei olnud dokumendi ekspordi ega tootmisrolli algoritmi tõrge. Koordinaator peatas ainult valvatud katse- ja diagnostikaprotsessi. Testihosti teine sihitud katse läbis 291 kontrolli ning vaikimisi käik jõudis mõlemast varasemast hangumiskohast edasi. Seejärel leidis päris legacy V9 kontroll ühe paigutusregressiooni: olemasolevasse WrapPanel-isse lisatud dokumendinupp jättis 1220×860 vaikeaknas loendid 88/87px kõrguseks, alla säilinud 100px nõude. Parandus puudutab sama nupu paigutust ühes tootmis-UI failis, lisaks kahele testihosti failile. Parandus läbis seejärel muutunud viitegraafi ehituse 0 hoiatuse/veaga, töövoo 291/0, V9 jaotise 227/0 ja täieliku vaikimisi UI-komplekti **1904/0, väljumine 0**. Vaikeakna loendid olid 109/101px ja miinimumaknas 102/60px; algseid nõudeid ei nõrgendatud. Lõplik kolme faili sõltumatu ülevaatus oli PASS/APPROVED.

Oluline parandus varasemale testihosti kirjeldusele: päriliku tavakäivituse tee jõudis `SqliteBootstrap.EnsureCreated(App.DbPath)` kutseni. Seetõttu ei saa tagantjärele väita, et selle vana UI-hosti käik ei avanud kasutaja andmebaasi või et andmebaas jäi muutmata. Seda tõendit ei olnud enne käivitust kogutud. Andmebaasi ei muudeta ega taastata selle aruande koostamiseks. Kasutaja eraldi avatud kalkulaatoriprotsessi ei peatatud. Litsentsi järelkatse registrivõtme muutumatuse tõend kehtib oma kitsas, ülal kirjeldatud ulatuses.

## Tegelikud paketi- ja töövooväravad

| Värav / tegelik käivitus | Tulemus |
|---|---|
| `run-all` registreerimine ja varased puuduvate failide RED-katsed | Puuduv registreering ning puuduv v2 moodul / OCR-mudel väljusid tegelikult 1; registreering lisati üks kord. Päris paketi negatiivsed juhud läbisid allpool. |
| Lõplik Task9 viitegraaf / vaikimisi Ui.Smoke | Ehitus 0 hoiatust/0 viga; täielik vaikimisi UI **1904/0, väljumine 0**. Varasema makro 1-tulemust ei kirjutata ümber. |
| `dotnet publish src/Calculaator.App/Calculaator.csproj -c Release -r win-x64 --self-contained true -m:1 -nr:false -p:UseSharedCompilation=false -p:OcrPowerShellExecutable=$PWSH -o $PUBLISH` | Väljumine 0, tegelik RID restore/audit ja publish, hoiatusi/vigu ei nähtud. Automaatne range OCR-gate läbis päris tuvastuse. |
| Puhta runtime'i, allikate/märkuste ja juhendite lisamine tegelikule publish'ile | Väljumine 0; värskeid avaldatud ImportTools-mooduleid ei asendatud ettevalmistuskoopiaga. Kõik kopeeritud runtime'i mitte-cache-baidid ning seitse moodulit vastasid testitud ettevalmistusele ja külmutatud lähtele. |
| Paketi kohalik `Verification/tests/Verify-DocumentPackage.ps1 -PackageRoot $PUBLISH -CheckNegativeCases -ScratchRoot $EXTERNAL_OWNED_SCRATCH` käivitatuna paketist | Väljumine 0: tegeliku paketi eraldi koopiast eemaldatud `document_analysis.py` ja `est.traineddata` lükati tagasi. Seejärel 51 räsi, 34 x64 PE, eng+est, märkused/allikad ja päris sünteetiline OCR läbisid. Paketi enda verifier+lock+abifailid; repo tagasiteed ega SkipRecognition/LocalValidationOnly lippu polnud. |
| Tegeliku paketi CPython `-I` import/native/inspect/analyze probe | Väljumine 0; CPython3.13.16, kaheksa täpset sõltuvust, isoleeritud/no-user-site teed, tegelikud paketimoodulid ja worker. Host MSVCP140 eeltingimus allpool. |
| Tegeliku paketi interpreteriga muutmata testide värske `test_document_*.py` / `test_worker*.py` kordus | **51 testi / 15,737 s ja 39 testi / 7,356 s**, mõlemad väljumine 0, **0 vahelejätmist**. Guard kontrollis seitset päris paketimoodulit ning 2+4 päris paketi töötajalast. Testikoopiate räsid vastasid külmutatud lähtele. Varasemat 90 ettevalmistustesti ei esitata ainsa lõpp-paketi tõendina. |
| Tegeliku paketi AppBase vaikimisi Python-avastamine | Väljumine 0; sellel masinal leiti paketi `import-runtime/Scripts/python.exe`, kasutaja runtime'i ei valitud ega käivitatud. Kolm ajutist probe-faili eemaldati paketist. Kasutaja runtime'i eelistus tootekoodis säilib. |
| Privaatne avaldatud assembly'de UI-harness: ehitus / sünteetiline UI | Lõplik harness'i ehitus 0 hoiatust/0 viga, käivitus 0. Päris App.xaml ressursid, täpselt ühe constructor-startup-operatsiooni abort ja privaatsed teenused kontrollitud; tavapärast App.OnStartup/OnExit ei käivitatud. Automaatne mõõt ilma ümbertrükkimiseta, käsimõõt, vale ava välistamine, koguse null/2 ning kaks päris õige kausta/failinimega DXF-i ja sõltumatu taasavamine läbisid. |
| Lubatud kliendiallika tegelik paketi UI / analüüs / käsiparandus / eksport | Väljumine 0, kaks eraldi kinnitatud parandatud detaili ja kaks tegelikku DXF-i. Säilisid nähtavad leevendused, käsitsi rekonstrueeritud päris avad, nähtavate ankrute käsimõõt ja tundmatu PDF-clip'i ülevaatuse põhjus koos kinnitusega. Kogus/materjal jäid määramata, üle vaadatud nimi/paksus sisestati käsitsi. Mõlemad failid läbisid writer- ning sõltumatu readback-kontrolli; allika SHA jäi samaks. |
| Täiendav tegeliku paketi ezdxf-lugeja kliendi DXF-idele | Väljumine 0; millimeetrid, CUT, suletud kontuuride/avade arv ja käsitsi rekonstrueeritud avad vastasid. Arvestati salvestatud native X/Y teisendust, mitte ei omistatud rasterile analüütilist täpsust. |
| Päris self-contained `Calculaator.exe --session-selftest`, ainult privaatne CALCULAATOR_LOG_DIR | Väljumine 0, täpselt kaks session start/end rida, ei Config/Startup ridu ega jääkmarkerit. See olemasolev lüliti lõpetab enne tavapärast DB/seadistuste/litsentsi käivitust; täielikku tavalist litsentsitud starti sellega ei sertifitseerita. |
| Arhiiv/inventar/CRC ning lõppallika võrdlus | Väljumised 0; 4105 unikaalset kirjet, 4104 inventeeritud payload'i, kõik 611 külmutatud lähtefaili muutumatud. Tegelik suurus/räsi ülal. |

`$PUBLISH` oli töökoopia `release/document-validation/publish-41d2071-win-x64`; `$DOTNET` täpne ülal nimetatud SDK ja `$PWSH` käimasolev PowerShell7 binaar. Kõik TEMP/TMP, negatiivsete juhtude koopiad ning UI/worker-väljundid olid eraldi ignoreeritud töökaustades. Käskude, väljumiste, päritolude ja räsiloendite täpsed tõendid on arendaja ignoreeritud kaustas; nende sisu ei pakendata ega avaldata kliendiandmetega.

Privaatse harness'i esimene sünteetiline käivitus peatus, sest harness polnud valitud sihtkausta loonud ning toode küsis õigesti kausta. Parandati ainult privaatne harness ja korrati seda katset. Täiendava ezdxf-kontrolli esimene ad hoc eeldus käsitles native X/Y ujukomakoefitsiente identsetena; tegelik umbes 4,2×10⁻⁸ mm telgede vahe tulenes salvestatud teisendusest. Kontroll arvestab nüüd seda täpset maatriksit; toodet ega operaatori parandusi ei muudetud. Need esimesed ebaõnnestumised säilivad privaatses diagnostikas.

## Puhas Python, litsentsid ja süsteemi eeltingimus

Ametlik CPython 3.13.16 x64 arhiiv on 11 439 094 baiti, SHA256 `97dae5274cc54867065e8d5a3226e48c35017ed332a0fdb0e27d5b5821961297`; kõik kaheksa lukustatud Windowsi ratast vastavad täpse PyPI versiooni räsile. Päris inspect/analyze-kutsed ja native-import läbisid algses ning ümbertõstetud Unicode-kaustas, ilma Conda või kasutaja Pythonita. Ettevalmistuse relokatsioonitõendile lisandusid lõpliku publish'i värsked impordi-, töötaja- ja 90 testiga päritolukontrollid; värske Windowsi VM-i katset ei tehtud. PSF-i ja sõltuvuste märkused ning täpsed PyMuPDF/MuPDF-i allikad on indekseeritud allika-/märkuste ZIP-is. Native-baithaaval taasehitust ega üldise repo/töötaja litsentsiotsust ei väideta; välist binaarset avaldamist pole lubatud.

PyMuPDF vajab paigaldatud **Microsoft Visual C++ v14 Redistributable x64** käituskeskkonda. Tegelik protsess kasutas System32 `MSVCP140.dll` versiooni 14.51.36247.0; see on vaadeldud hostiversioon, mitte tuletatud miinimum. Seda täpse nimega DLL-i Pythoni paketis pole. [Microsofti toetatud paigaldusjuhis](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist?view=msvc-170). Suvalisi süsteemi DLL-e ei kopeerita ning süsteemi käituskeskkonda ei muudeta.

Toote vaikimisi avastamine eelistab olemasolevat kasutaja impordimootorit programmi kohalikule runtime'ile. Paketikatse otsene adapter osutas päris paketi interpreterile. Eraldi tegeliku paketi AppBase-katse leidis sellel masinal paketi enda runtime'i; avastamise mõõtmiseks leitud interpreterit ei käivitatud.

## Kohalik näidis ja privaatsus

Lubatud allika SHA-256 on `9d0348c9af895806e11f0b84d9f0113d088a6e6e66f25cf820f593c5a0bc9fd7`. Operaatori kontrollitud nähtava joone keskme kontuurid, päris avad ja väikesed leevendused on privaatselt ette valmistatud ning ülekatetel üle vaadatud. Tegelik paketi akna/ekspordi ja sõltumatu taasavamise katse läbis nüüd mõlemad parandatud detailid; allika räsi oli enne ja pärast sama. Trassi rollide määramine üksi ei tõenda korrigeeritud lõiget. Mõõduankrud tuleb siduda päriselt nähtavate lähtepunktidega; käsitsi parandatud väljad peavad olema sellisena märgitud ning ebakindlad kogus/materjal võivad jääda määramata.

Kliendi joonis, pildid, OCR-sisu, koordinaadid, täielik allikatee, dump'id ja väljundid jäävad ignoreeritud diagnostikasse. Avalik aruanne esitab kliendiallika ainult räsi ning tulemuse ja piirangutena. Faili taasavamise täpsuskontroll ei anna rasterkontuurile tootmistäpsust. Teadaolev moonutus ja puuduv geomeetria jäävad ekspordiväravaks. Native CAD-i mõõtkava/laiuse tähendus, CUT/ENGRAVE rollid, hinnangulise PDF-i DXF-keeld ning salvestuskausta poliitika jäävad regressioonikontrollide hulka.

## Teostusotsused ja nende piirid

Need otsused lahendas koordinaator kinnitatud kavandi piires. Iga otsuse hind või eksimuse võimalik tagajärg on nimetatud.

| Otsus | Põhjus | Hind või piirang |
|---|---|---|
| Sõltumatud Pythoni analüüsi- ja OCR-tööd tegid eraldi agendid; Git ja ühine .NET väljund olid ühe omaniku käes. | Väldib ühiste failide/väljundite võistlust ja lubab sõltumatut tööd paralleelselt. | Vale sõltuvuse hinnangu korral on vaja sihitud integratsiooniparandust. |
| PDF-i teadmata täpset lõikeala ei asendata piirdekastiga; tundmatu nähtavus jääb automaatse mõõdu jaoks sobimatuks. | Piirdekast ei tõenda mõõduankru tegelikku nähtavust. | Osa sisendeid vajab operaatori käsimõõtu. |
| OCR-i täielikud komponendimärkused säilivad ZIP-is koos tee/räsi indeksiga ja lühikeste loetavate põhitingimustega. | Tegelik Windowsi kopeerimiskatse ületas 260 märgi teepiiri; algbaidid ja hierarhia peavad säilima. | Kõigi märkuste lugemiseks tuleb ZIP avada või lahti pakkida. |
| Ülevaatusaken kasutab kinnitatud kavandi töövoogu ning olemasolevat WPF-i visuaalsüsteemi. | Kasutaja oli toote ja töövoo juba kinnitanud; uut disainiintervjuud ega identiteeti polnud vaja. | Paigutuse puudused vajavad piiratud UI-parandust, mitte uut tootekavandit. |
| Core'i eksport valmis redaktoriga paralleelselt pärast kinnitatud mustandi lepingu külmutamist. | Eksport tarbib muutumatut mustandit ega sõltu WPF-i seansi teostusest. | Lepinguvea ilmnemisel on vaja sihitud ümbertegemist ja kontrolli. |
| Ainult käsimõõdu puhul lubatakse teadmata PDF-lõikealaga pildi ühest pööratavast native-piiride vastendusest lähtuda pärast nähtavate ankrute operaatori ülevaatust. | Päris näidise kinnitatud käsitöötee oli muidu võimatu; automaatsele mõõdule see erand ei laiene. | Operaator vastutab ankrute nähtava kuuluvuse eest; kattuvad või ebaselged vastendused jäävad blokeerituks. 100 algpiksli piir ja teadaolevad vastuolud säilivad. |

Täiendav ülevaatuse otsus: puuduva nõutud metaandmetõendi esitluse paranduse järel lubatakse üks sihitud ET/EN kuvakontroll. Varem lõpetatud 20 oleku visuaalset viimistlustsüklit ei avata uuesti. Põhjus on ülevaatuses leitud funktsionaalne nõudelünk; hind on kaks lisakuvamist, mitte uus native-DPI või abitehnoloogia sertifitseerimise väide.

Kaheksas otsus: kohalik avaldamata katsepakett nõuab paigaldatud Microsoft Visual C++ v14 Redistributable x64 käituskeskkonda. Päris PyMuPDF-i protsess kasutas katseseadme System32 MSVCP140.dll-i; see ei tõenda Windowsi baaspaigaldise sõltumatust. Põhjus on kolme PyMuPDF-i native-mooduli täpse nimega sõltuvus, mida paketi Pythoni kaustas pole. Hind: ilma selle eeltingimuseta Windowsil tuleb Microsofti toetatud käituskeskkond enne PDF-analüüsi paigaldada. Suvalisi System32 DLL-e ei kopeerita, süsteemipaigaldust ega üldisi litsentse ei muudeta ja värske Windowsi VM-i läbimist ei väideta.

Üheksas otsus: tervikliku `run-all` käivituse järel kasutatakse muutmata tagateenuste edukate komplektide tõendit ning korratakse kogu mõjutatud vaikimisi UI-komplekti. Piiratud keskkonna tõttu ebaõnnestunud litsentsitest ja makro vealipu järel vahele jäänud rollikontroll läbivad eraldi tegeliku järelkontrolli. Põhjus on kahe testifaili konteksti/startup-isolatsiooni parandus ning hiljem päris legacy V9 RED-kontrolliga leitud dokumendinupu paigutusregressioon olemasolevas DrawingPreparationWindow.cs failis. Sama nupp paigutatakse ümber uut vertikaalset rida lisamata; loendi 100px läve ega akna miinimumsuurust ei nõrgendata. Muutmata backend/Pythoni rühmade tõendid säilivad, kuid üks tootmis-UI paigutusfail muutub ja vajab täielikku lõplikku UI-käiku. Hind: algse makrokäsu väljumiskood 1 säilib ning teist ülemaailmset makrokäsu 0-tulemust ei väideta; lõpliku parandatud UI-komplekti 0-tulemus ja uue kompileeritud puu baidiseos peavad olema tegelikult tõendatud.

| Täiendav otsus | Põhjus | Hind või piirang |
|---|---|---|
| 10. Ainult Ui.Smoke host eraldatakse päritud tavapärasest App.OnStartup/OnExit teest; päris App.xaml/resources ja selgesõnalised ajutised testiteenused säilivad. | Täpne native-/managed-dump näitas värske paigalduse modaalakent; tavakäivitus kirjutas üle testi ServiceLocator-i ja jõudis kasutaja andmebaasi algatamiseni. Test ei tohi käivitada kasutaja tavastarti. | Vaikimisi UI-fixture ei kata enam tavapärast startup'i. Toote käivituse, krahhi- ja litsentsikontrollid jäävad eraldi olemasolevatesse rühmadesse. Legacy tootmiskoodi ega dispetšeripumpa ei nõrgendata; lõplik vaikimisi UI läbis 1904/0 ja väljumise 0. |
