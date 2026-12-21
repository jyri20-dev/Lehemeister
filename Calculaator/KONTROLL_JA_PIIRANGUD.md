# Praegune kontrolliseis — 2.7.29

**2.7.29 sõltumatu lõppkontroll (haru `kontroll/2729-rel` = `rel/2.7.29` + kontrolli parandused, 15.10, ainult sünteetilised detailid ja arvud):**

- **Liitmine:** `rel/2.7.29` sisaldab `kontroll/2729-twinline` ja `kontroll/2729-dwg` kogu sisu (`git merge-tree` kahe haru tippudest annab puu, mis erineb `rel/2.7.29`-st ainult versiooni, muudatuste logi, README, KONTROLL_JA_PIIRANGUD, mootori ümbertöö ja selle testi poolest); ükski kontrollija parandus ei läinud kaduma. Versioon 2.7.29 on mõlemas projektis, veebi versioonivastuses ja seadete `config_version`-is; MUUDATUSTE_LOGI.md mõlemad koopiad on sama git blob, LF, ilma BOM-ita.
- **Leitud ja parandatud:** (1) `tests\run-all.cmd` oli TwinLine harus LF-reavahetustega (main: CRLF); täisjooksu lõpus tuli kõrvaline `'"FAILED= %T"' is not recognized`, mis on for-ploki jupi käivitamine, ning kokkuvõtte usaldusväärsus sõltub sellest ploki lõpust: tagasi CRLF. (2) Ümbertöö jooksutas lahendajat uuesti sama sisendiga, kui ükski serv ei võtnud lisatippu (muudatuste logi lubas „ümbertööd ei tehta”). (3) Ümbertöö tõhusus oli kuni 5 korda väiksem kui väidetud: kettamaatriksis (Ø25–70, 24 ja 40 koopiat, pööramine 90° ja 45°) kukkus lahendaja 24 tööl 28-st kokku ja kaks tipu-katset päästsid neist 4 (väide oli 14 16-st); lahendaja kukkus kokku just siis, kui lubatud on kaks pooleringi võrra erinevat nurka, seega kolmas katse (lubatud nurgad 0–179°) päästab kõik 24 (ja teised komplektid 4/4 ning 7/7). Katse jätkub ka siis, kui katses lõpeb lahendaja muu koodiga (0xC0000005). (4) Lahendaja käivitatakse veateate aknata (`SEM_NOGPFAULTERRORBOX`): kokkukukkumine nähtav 0,2–0,8 s pärast, mitte 5–20 s (Windowsi veateate aruandlus). Testid: `DiscCrashRetry` 42 → 75 kontrolli (võltslahendajaga kiired ja deterministlikud, päris lahendajaga kettatööd Ø45, Ø30, Ø40 × 40, Ø55 pööramine 45°).
- **Ehitus:** `dotnet build Calculaator.sln -c Release --no-incremental` **0 viga, 0 hoiatust**. **Täis `tests\run-all.cmd Release`** peidetud käivitajaga (22 komplekti, ~4560 kontrolli, algse liitja puul 4528): kõik läbivad (esimene täisjooks muutmata `rel/2.7.29` puul 1591 s, ALL SUITES PASSED, ilma korduseta; lõppjooks vt allpool).
- **DWG puhastaja:** `DwgSurvey` harness `rel/2.7.29` vs `kontroll/2729-dwg`, 417 faili (360 juhuvalim + 57 faili, mis 2.7.28 peal töötasid): tulemus iga faili ja iga veeru kohta identne. 1090 faili (manifesti algus) vs 14.10 täiskorpus: ainus erinevus on kontrollija parandus (roheline → kollane arvamus, 2 faili); kõik 62 faili, mis 2.7.28 peal töötasid, identsed (kõik 62 olid 417 faili valimis). Juhuvalimi 360 faili: kasutatav 95,3 %, viga 3,1 % (11 faili, kõik samad, mis 14.10 täiskorpuse 86 veast), ajapiiri / mälupiiri / krahhi ei olnud. Numbrid parandatud: 14.10 täiskorpus + kontrollija neli rohelist → kollane: roheline 1288 (mitte 1292), arvamus 893 = kollane 602 + sinine 291 (mitte 899 ega 889), „Märgi kõik kasutatavad” tikib 1279 (mitte 1283); viga 86 (1,8 %), kasutatav 4509 (95,2 %) jäävad.
- **Mõõtmata / kontrollimata:** täiskorpuse kordus lõppehitusel (katkestatud 1090 faili juures, 33 faili/min); veateate akna kadumine päris töölaual; päris TwinLine'iga lõikamine; veebiklient brauseris.

**2.7.29 (liitja, haru `rel/2.7.29` = 2.7.28 + TwinLine detaili kaupa + DWG puhastaja + mootori ümbertöö, üks commit kummagi kohta):**

- **Ehitus:** `dotnet build Calculaator.sln -c Release --no-incremental` **0 viga, 0 hoiatust** (80 s).
- **Täis `tests\run-all.cmd Release`** peidetud töölaual (22 komplekti, ~4530 kontrolli): esimesel jooksul 20 komplekti rohelist, kaks ajatundlikku kontrolli kukkus koormatud arvutil (teised sessioonid): Nesting.Regression „deadline preserves the best validated layout when a solver stays alive after writing it” (piir 4 s) ja Nesting.Quality „L-paneelid ja ribad 20 tüüpi × 7, 45°: 20 lehte ≤ 19” (kukub koormatud arvutil ka muutmata 2.7.28 peal). Mõlemad komplektid korduskäigul eraldi peidetud töölaual rohelised (Nesting.Regression 481, Nesting.Quality 94).
  Komplektid (liitja): Nesting.Regression 481, Input.Regression 185, Dxf.Import.Regression 355, CutTime.Calibration 252, Monitor.Export 238, CuttingParameters 238, Machines.Config 227, Web.TwinLine 29, HumanFactor 136, FinalCheck 379, Settings.Package 76, Config.Upgrade 140, Quote.History 29, Licensing 24, Runtime.Policy 10, LicenseServer 26, Update2718 21, Update2719 17, Step.Import 91, Ui.Smoke 1428, Nesting.Quality 94, Nesting.Responsiveness 52.
- **Mootori ümbertöö** (`RunSolverAsync`, ühesugused kettad, mille juures lahendaja kukub kokku 0xC00000FD / 0xC0000005 / 1): test `Nesting.Regression` `DiscCrashRetry.cs` (75 kontrolli, `--disc-retry`; viimane osa Nesting.Regression'is): muudetud kontuur sisaldab päris kontuuri ega puuduta iseennast; lubatud nurgad 0–179°; võltslahendaja katsete arv ja logi; 24 / 20 / 100 ketast, pööramine 45°, augud sees, Ø20, Ø45, Ø30, Ø40 × 40, Ø55 pööramine 45°: enne 0 detaili, pärast kõik paigutatud, vahe ≥ 10 mm päris kontuuride vahel, valideerija ei eemalda midagi; tavatöös ümbertööd ei ole (logis ei ole „solver retry”). Mõõdetud: vt sõltumatu lõppkontrolli plokk ülal (tipu-katsed päästavad ~17 %, kolmas katse kõik mõõdetud kettad); kokkukukkumise kontuurisõltuvus on kaootiline, garantiid ei ole.
- **Programmi käivituskontroll:** `Calculaator.exe` peidetud töölaual 25 s, `CALCULAATOR_LOG_DIR` ajutisse kausta (app.log tekkis seal; kasutaja enda logikaust `%LOCALAPPDATA%\FinestSteelCalculator\Logs` ei muutunud), versioon 2.7.29, ilma veata, tipp 171 MB.
- **DWG puhastaja:** 4736 kohalikku DWG-d (ainult arvud): punane (viga) 98,3 % → 1,8 %, kasutatav 1,3 % → 95,2 %; Ui.Smoke `DwgRepairs2729Smoke`; 62 faili, mis 2.7.28 peal töötasid, samad. Käsitsi vaatamata: valitud põhivaade 893 arvamusfailil (tõde puudub); soovitus 30 faili ülevaatus Jüri poolt.
- **Piirid:** päris TwinLine'iga lõikamine masinal ja veebikliendi märkeruut päris brauseris proovimata (`tests\web-client.test.cjs`, `tests\Server-Integration.ps1` vajavad Node'i); TwinLine-detailid ja muud detailid on segatöös eri lehtedel (v.a. ühendatud viimased lehed); Ui.Smoke T11 „cancelling stops the converter child” võib kukkuda, kui samal arvutil töötab teine DWG-teisendaja; Nesting.Regression ja Nesting.Quality on ajatundlikud: run-all vajab rahulikku masinat.

Haru `fix/2729-twinline` ja `kontroll/2729-twinline` kirjeldused (liidetud):

**2.7.29 TwinLine (haru `fix/2729-twinline`, tulemused `analyys\calc_2729\twinline.md`):** TwinLine on masina väli (`twinline`: Laser 1, Star 12), detaili kaupa (ristkülik vaikimisi sees) ja paaripõhine
(kaks TwinLine-detaili kiirega, kõik muud paarid tavavahega); 0 mm ei ole enam vahe. Segarühm nestitakse jaotusena (TwinLine-detailid oma lehtedele, viimased lehed ühendatud tavavahega): mõõdetud
kokkuhoid −2 … −8 % lehti, väikseim vahe paaritüüpide kaupa TT 0,125 / TX ≥ 5 / XX ≥ 5. Piirid: kiire reegel segarühmas toimib TwinLine-lehtedel (mitte samal lehel muude detailidega); päris masinal
testimata; Ui.Smoke T11 võib kukkuda, kui samal arvutil töötab teine DWG-teisendaja.

Sõltumatu kontroll 14.10 (haru `kontroll/2729-twinline`): parandatud ristküliku tuvastuse ruutsõltuvus (perforeeritud plaat), SVGnest akna vahe 0 mm, segatöö vahetulemuste puudumine ja TwinLine sees rohkem lehti kui väljas (tavavahe teise kandidaadina); uued testid `TwinLineVastasjuhud.cs` ja `Web.TwinLine`. Teine kontrollikäik 14.10 (õhtu): TwinLine'iga arvutatud paigutus jäi lehele ka siis, kui masin vahetati TwinLine'i mitte lubavaks (Disc, Fiiber, Gaas; ka projekti avamisel ja Masinad-lehel märkeruudu mahavõtmisel), ja selle paigutuse reeglid (kiir 0,125 mm) lubasid seal käsitsi muutmist, valitud lehtede uuesti arvutamist TwinLine'iga ja eksporti (PDF, DXF, XML, XLSX); nüüd peatab Nestingu leht need selge teatega (`NestPage.TwinLineLayoutBlocked`), kuni paigutus on uuesti arvutatud või masin lubab TwinLine'i; test `TwinLineKontrollMasinSmoke.cs`. Täis run-all peidetud käivitajaga (22 komplekti, 0 hoiatust): parandustega viimasel jooksul kõik läbivad (1214 s); esimesel jooksul kukkus keskkonnast sõltuv üks kontroll kummaski komplektis (Nesting.Regression: lahendaja prioriteedi/protsessorite proov koormatud arvutil; Ui.Smoke: kasutaja app.log kasvas, sest samal ajal töötas teine programmi koopia) ja teisel jooksul läbisid mõlemad.

Teise kontrollikäigu täis run-all (peidetud töölaud, 22 komplekti, koormatud arvutil – teised programmid samal ajal, 2054 s): 0 hoiatust, Ui.Smoke 1348, Config.Upgrade 140, Machines.Config 227, Settings.Package 76, Monitor.Export 238, Web.TwinLine 29, Nesting.Responsiveness 52 läbivad. Nesting.Regression kukkus oma ajatundlikul vahetulemuste kontrollil (TwinLine väljas, esimene paranemine 12,6 s 18,2 s jooksust; piir 60 % -> 90 %, parandatud) ja katkestas ülejäänud osad; terve komplekt uuesti: kõik läbivad (112 + 24 + 87 + 126 jt). Nesting.Quality „L-paneelid ja ribad 20 tüüpi × 7, 45°: 20 lehte ≤ 19” kukub koormatud arvutil täpselt samamoodi baasil main = 3d73681 (eraldi koopias ehitatud), seega ei ole TwinLine'i viga; vaikse arvutiga eelmisel kontrollikäigul see läbis. Mõõdetud, mitte parandatud (ei ole TwinLine'i muudatus, samuti main = 2.7.28): lahendaja (packingsolver) kukub kokku (kood 0xC00000FD, 0 paigutatud) ühesuguste ketastega, nt 24 × Ø50 (90 tippu) lehel 1000 × 600, vahe 10, pööramine 90° – 60 või 180 tippu, vahe 5, leht 3000 × 1500 töötavad; `Nesting.Regression --disc-crash`.

---

# Praegune kontrolliseis — 2.7.28

Windowsis käivitatud 13.–14.10.2026 (haru `rel/2.7.28` koos TwinLine'iga, peidetud töölaud, tööobjekti mälupiir 4096 MB, logi ajutises kaustas): `dotnet build Calculaator.sln -c Release --no-incremental` **0 viga, 0 hoiatust**; `tests\run-all.cmd Release` – **21 komplekti, kõik läbivad** (4165 kontrolli: Nesting.Regression 294, Input.Regression 185, Dxf.Import.Regression 355, CutTime.Calibration 252, Monitor.Export 236, CuttingParameters 238, Machines.Config 216, HumanFactor 136, FinalCheck 379, Settings.Package 72, Config.Upgrade 127, Quote.History 29, Licensing 24, Runtime.Policy 10, LicenseServer 26, Update2718 21, Update2719 17, Step.Import 91, Ui.Smoke 1311, Nesting.Quality 94, Nesting.Responsiveness 52; 1025 s, tööobjekti tipp 2154 MB). Programmi käivituskontroll: `Calculaator.exe` peidetud töölaual 25 s, app.log ilma veata, versioon 2.7.28, tipp 172 MB.

Jüri 13.10.2026 nõue TwinLine (ühislõige: väljas = tavaline detaili vahe reegel, sees = kahe detaili vahe on kiire laius 0,125 mm) tehti ühes rühmas ja seda kontrollis sõltumatu kontrollija vastasjuhtumitega (sünteetilised detailid, kliendi andmeid ei kasutatud); TwinLine'i muudatus on liidetud ühe commit'iga ja kontrolli parandused sees:

- **TwinLine:** `Nesting.Regression` `TwinLine.cs` (54) ja `TwinLineKontroll.cs` (24): sees (kokkupuude ja 0,1 mm rikkumine, 0,125 mm korras, kitsas ruum 200,2 mm, 200,1 mm annab kaks lehte, täpne mahtumine 8 × 125 + 7 × 0,125), väljas 0 mm nagu 2.7.27, 5 mm sama tulemus kiire seadega 0 / 0,125 / 1, geomeetria muutumatu, detail augus, mitu lehesuurust, kordusleht, `TwinLineAllowed`; `Ui.Smoke` `TwinLineSmoke` ja `TwinLineKontrollSmoke` (märkeruut, lukus väli, reeglid mootorile, projekti salvestus ja vana projekt, PDF eesti / inglise vaates, inglise vaade, lukus välja värskendus Seade muutudes, käsitsi nihutamine päris nestingu lehel); `Config.Upgrade` (+24: võti, vanad failid, vigased väärtused), `Settings.Package` (+10: pakett, vahemik 0–2, hoiatused).
- **Kontrolli leitud ja parandatud:** kahe detaili vahe tolerants oli TwinLine sees sama 0,01 mm mis tavareeglil (8 % kiirest): nüüd 0,001 mm (`NestRules.GapToleranceMm`); lukus vahe väli ei näidanud Seadetes muudetud kiire laiust; logiread ümardasid 0,125 väärtuseks 0,13.
- **TwinLine väljas = 2.7.27:** sama stsenaariumikomplekt (kaarjad, kolmnurgad ja ristkülikud, vahe 0 / 5 / 7,5 / 10 / 25, täpne mahtumine, mitu lehesuurust) jooksutati 2.7.27 (`bb7107b`) ja TwinLine'i ehitusega samal lahendajal: väljund (asukohad, nurgad, lehtede arv, eemaldatud, jäägi tekst) baitideni identne; `NestingService.cs` on 2.7.27-ga identne.
- **Mõõdetud kaugus:** TwinLine sees, 32 kaarjat / ellipsi- / rõnga- / banaani- / kolmnurkset detaili pööratud 5–45° sammuga, lõik-lõigult tegelike kontuuride vahel: lähim vahe 0,1249999 mm.
- Run-all'i esimesel katsel kukkus ajatundlik `Nesting.Responsiveness` kontroll „stop from another thread ends the check of a large layout at once” (peatamine 152 ms, täis kontroll 263 ms; masin oli samal ajal koormatud); uuel jooksul samal puul on see roheline – ajatundlik, mitte TwinLine'i viga (valideerija muutus on üks lahutamine).

Jüri 09.10.2026 nõuded (T paksus, L DWG tekstid ingliskeelses vaates) tehti kahes rühmas ja kumbagi kontrollis sõltumatu kontrollija vastasjuhtumitega (sünteetilised failid, kliendi andmeid ei kasutatud):

- **Paksus (T):** `Ui.Smoke` `ThicknessSmoke` (40) ja `ThicknessAdversarialSmoke` (37 kontrolli: margi vahetus pärast valikut, STEP-rida koos DXF-iga, projekti avamine seansis, kus on teine paksus valitud, vana projekt ilma paksuseta, nesti eksport `SkipFinalCheckPrompt` korral, taastatud nesti detail paksusega 0 või NaN), `FinalCheck` +13. Kontrolli leitud kaks väikest viga on parandatud: paksuse valiku ääris jääb teemaressursiks (tume / hele teema), lõppkontrolli akna päis ei trüki tühja paksust.
- **DWG tekstid (L):** kuldne eestikeelne snapshot, tehtud 2.7.27 programmiga enne refaktorit (hulgipuhastaja 25 faili, 17 mõõtkava otsust, 29 DXF-i diagnostikat, üksikpuhastaja 22 rida): eesti väljund baidi täpselt sama; sõltumatu kontrollija korpus ~100 sünteetilist faili (1853 rida võrdluses 2.7.27 koodiga) samuti identne. Inglise vaates ei ole ühtki eesti tähte ega märksõna; täielikkus (igal tekstil tõlge, sama kohatäidete arv); DWG teisenduse alamprotsess päris `Calculaator.exe`-ga (uus ja vana käsurea kuju). Kontrolli leiud: puuduva DXF-faili erindil puudus ingliskeelne vaste (parandatud); Pythoni impordimootor (`worker.py`) andis ingliskeelses vaates eestikeelseid hoiatusi ja vigu (parandatud: päringu võti `language`; test `tests\drawing_import\test_worker_language.py`, mida `Ui.Smoke` jaotis `WorkerLanguageSmoke` käivitab).
- Rühmade ja liitja jooksud: Nesting.Regression ja Nesting.Quality on ajatundlikud – koormatud arvutil (teised sessioonid, 20+ dotnet protsessi) kukkusid need mõnel rühma jooksul (Nesting.Quality „L-paneelid … 20 sheets <= 19”, ka puhtal 2.7.27 puul); eraldi ja liitja jooksul rahulikul masinal on need rohelised. Run-all vajab rahulikku masinat.

Käsitsi kontrollida Jüri arvutis:

1. Paksus: Kalkulatsioon → CAD fail (DXF) ilma paksust valimata → rida näitab paksuse veerus „—”, paksuse valik on punane ja vihjega „Vali paksus”, hind 0; vali paksus → read täituvad. Vaheta marki → paksus nullub. Ava varem salvestatud projekt → paksus taastub. Nesting enne paksuse valikut → teade „Mõnel real on paksus valimata”.
2. Ingliskeelne vaade: Seaded → English → Joonise puhastaja → Puhasta mitu DWG/DXF-i → oma DWG-d → read, olekurida, mõõtkava ja vaate valiku laused on inglise keeles (logid, väljundkaust ja failinimed jäävad eesti keelde). Vaata sõnastus üle.
3. Eestikeelne vaade peab olema endine.
4. TwinLine: Nestingu leht → märgi „TwinLine (ühislõige)” → detailide vahe väli muutub halliks ja ütleb „0,125 mm (TwinLine)” → tee nesting → kahe detaili vahe on 0,125 mm (mõõda joonisel või PDF-is „Detailide vahe 0,125 mm (TwinLine)”). Võta märkeruut maha → endine vahe tekst tagasi, tavaline reegel (tühi = automaatne, 0 mm küsib kinnitust). Seaded → „TwinLine kiire laius (mm)” muudab kiirt. Salvesta projekt, ava uuesti → lüliti jääb. **Proovi esimene TwinLine töö masinal enne hulgitööd.**

Piirangud: päris TwinLine'iga lõikamine masinal ja veebikliendi TwinLine märkeruut päris brauseris on proovimata (`tests\web-client.test.cjs` ja `tests\Server-Integration.ps1` vajavad Node'i, ei ole run-all osa); TwinLine väljas ja vahe 0 mm (või TwinLine sees seadega 0) paneb detailid kokku ja kontroll eemaldab kokkupuutuvad (nagu 2.7.27-s); `Part.TwinLineAllowed` ei ole kuskil seatav, seepärast on lüliti töö kohta; päris aken (punane ääris, „—” veerus) ja päris DWG-d ingliskeelses vaates on käsitsi vaatamata (kliendi faile ei kasutatud; sünteetilised ekraanipildid tekkisid ainult testide valikulise `CALCULAATOR_DWG_SCREENSHOT` kaudu); nesti PDF ja DXF eksport ei kontrolli paksust (XLSX ja XML kontrollivad); kalkulatsiooni veerg „Import”, detaili märked ja impordi kokkuvõtte aken on suures osas eesti keeles ka ingliskeelses vaates (nõude järgi ja vanad tekstid); juba arvutatud puhastaja read ei tõlgi ümber keele vahetusel; ingliskeelne sõnastus ootab Jüri ülevaatust.

---

# Praegune kontrolliseis — 2.7.27

Windowsis käivitatud 08.10.2026 (haru `rel/2.7.27`, peidetud töölaud, tööobjekti mälupiir, logi ajutises kaustas): `dotnet build Calculaator.sln -c Release --no-incremental` **0 viga, 0 hoiatust**; `tests\run-all.cmd Release` – **21 komplekti, kõik läbivad** (3696 kontrolli: Nesting.Regression 216, Input.Regression 185, Dxf.Import.Regression 342, CutTime.Calibration 252, Monitor.Export 236, CuttingParameters 238, Machines.Config 216, HumanFactor 136, FinalCheck 366, Settings.Package 62, Config.Upgrade 103, Quote.History 29, Licensing 24, Runtime.Policy 10, LicenseServer 26, Update2718 21, Update2719 17, Step.Import 94, Ui.Smoke 977, Nesting.Quality 94, Nesting.Responsiveness 52; 751 s, tööobjekti tipp 1968 MB). `Step.Import` jooksis päris STEP-töötajaga ja Pythoni unittestiga (`CALCULAATOR_STEP_PYTHON` = arenduse impordikeskkond, Python 3.12, OCP 8.0.1). Varem punased Ui.Smoke (17), CutTime.Calibration (20), CuttingParameters (4) ja Nesting.Quality (1) on rohelised: vananenud ootused Jüri kasutajaliidese ja gaasireegli L7 järgi, neli päris puudust parandatud (hover, ingliskeelsed tekstid, PAR-vihje, CA1416).

Mõõdetud arendaja arvutis (kliendi failid kohalikult, gitis ainult sünteetilised; aruanded `analyys\jyri_2026-10-07\aruanded\2727_*.md`, `nesting\impl_2727.md`, `analyys\step_sheet_2026-10-05\aruanded\port_2727.md`):

- **DWG puhastaja, Jüri 8 „Puhastamata” joonist:** enne 4/8 punast („Fail on tühi” ×3 R14, „Suletud kontuurid lõikuvad” ×1), nüüd 8/8 jõuavad kontuurideni; 7 selge põhivaatega ja õige suurusega (1:6 joonis saab ×6), 1 vajab vaate valikut (kolm sarnast vaadet) ja on sinine. 8 faili hulgipuhastajas alamprotsessiga 16 s, programmi mälu 121 MB. Rikutud DWG-d (kärped, pööratud bitid): hallatud teade < 1 s, programm ei kasva; varem 4 GB ja 28 s ühel 12 KB failil.
- **Nesting, TB Works 20 detaili × 5, 3000×1500, automaatne aeg:** 14 lehte 8/8 jooksus (90° 30–35 s, 45° 36–42 s); 2.7.26 15 lehte 41–50 s. × 3/4/6/8/9/10, 5 detaili, 10 mm × 10 (üks ja neli lehesuurust): lehtede arv sama või väiksem (× 6 17 vs 18), viimane leht 2.7.26 tasemel, aeg sama või lühem. Arvuti oli koormatud (CPU 62–95 %), ajad ±20–30 %.
- **L9:** 10 mm × 10, neli lehesuurust: vaikimisi suurim ees 58 lehte / 588 m²; „Peamine esimesena” (3000×1500 ees) 60 lehte / 588 m².
- **STEP:** 131 STEP + DXF paari: geomeetria ühtib (paksus 130, pindala 129, kuju 130 / 131), rea lõikepikkus ja torked 65 / 131 (DXF-i märgistusjooned); koost 28 rida / 58 tk; segavalik STEP + DXF + DWG annab samad read kui eraldi import.

Käsitsi kontrollida Jüri arvutis:

1. Joonise puhastaja → Puhasta mitu DWG/DXF-i → kõik „Puhastamata joonised” → Puhasta kõik: programm ei sulgu, igal real on olek ja mõõtkava; sinine rida → Vali vaade…; punased / kollased read kontrolli ja märgi ise. Kui midagi läheb valesti, saada `%LOCALAPPDATA%\FinestSteelCalculator\Logs\app.log` (read `[Puhastaja]`).
2. TB Works 20 DXF × 5, 3000×1500, automaatne aeg → 14 lehte; märgi aeg (Sinu arvutis võib mootor olla kiirem või aeglasem).
3. Mitu lehesuurust: „Prioriteet” on vaikimisi „Suurim esimesena”; vana 2.7.17 projekti avamisel samuti (kui seal ei olnud „Väikseim esimesena”).
4. STEP: programmi kaustas `Setup-Import.cmd step` (Python 3.11–3.13, internet) → „Impordimootor ja STEP-tugi on valmis”; siis Kalkulatsioon → CAD fail → STEP-fail või koost.

Piirangud: Jüri arvutit (GPU, DPI, teema, viirusetõrje) ei ole kontrollitud; DWG alamprotsessi võib viirusetõrje blokeerida (siis teisendatakse samas protsessis, logis rida); STEP-i esimene paigaldus Jüri arvutis on proovimata (Python 3.13, puhas arvuti); lehe säästmise otsing võib väga aeglases arvutis jääda 15 lehe juurde (midagi ei kao); radius-, diameeter- ja nurkmõõdud ei ole mõõtkava tõend.

---

# Praegune kontrolliseis — 2.7.26

2.7.26 lisab täpse 30-päeva piiri/kellatagastuse/krüpteeritud salvestuse teste ning optimeerimisvariandi nurga-, koguse- ja lehekoopiate regressioonijuhtumeid. Need .NET testid on siin käivitamata. Pildi 5-detaililist paigutust ei ole päris DXF-iga kontrollitud.

Läbitud: JavaScripti süntaks ja frontend-loogika DOM-testasendajaga; C# süntaksipuud, XAML/csproj XML ning sündmuse viited. Need pole kompileerimine ega päris brauseri/WPF/serveri käivituskontroll. Windows/.NET SDK/PowerShell pole siinses keskkonnas saadaval. Litsentsi/prooviperioodi kontroll on nüüd sisse lülitatud. 30-päevane proov, Windowsi DPAPI salvestus, aegumisaken ja serveripiirangud vajavad päriskatset. Avalik kontrollvõti tuleb enne levitamist omaniku generaatoriga ühendada.

Uued mälupoliitika, hõredate lehtede/koguste, varasema tulemuse ja generaatori litsentsifaili .NET testid on lisatud, kuid siin käivitamata. Generaatori eraldi paketis on oma ehitus/kontrollskriptid.

Windowsis: EHITA_WINDOWS.cmd, KONTROLLI_WINDOWS.cmd, vajadusel tests/run-all.cmd ning server/WEB_JA_LITSENTS.md päriskatsete juhis. Allpool on algse 2.7.17 paketi varasem kontrolliajalugu, mitte uue versiooni katsed.

---

# Calculaatori uuenduse kontroll

## STEP import lehtmaterjalile (2.7.27)

Selle jaotise arvud on mõõdetud **meie 2.7.17 peal** (haru `feat/2718-step-sheet`, `9913bac`) ja on Jüri 2.7.26 peal **iganenud**: seal on teised
komplektid ja neli neist on juba Jüri enda 2.7.26-s punased (Ui.Smoke, CutTime.Calibration, CuttingParameters, Nesting.Quality; `analyys\jyri_2026-10-07\A_import.md`).
STEP-i töö tulemused Jüri 2.7.26 peal on aruandes `analyys\step_sheet_2026-10-05\aruanded\port_2727.md` ja allpool punktis „Tõstmine Jüri 2.7.26 peale”.

Windowsis on käivitatud (07.10.2026, haru `feat/2718-step-sheet`, `9913bac` peal; seis pärast ülevaatuse (voor 1) ja vastuvõtu (voor 2) parandusi): `dotnet build Calculaator.sln -c Release --no-incremental` 0 viga,
0 hoiatust; `tests\run-all.cmd Release` – 16 komplekti, 3239 kontrolli, kõik läbivad (Nesting.Regression 186, Input.Regression 185, Dxf.Import.Regression 306, CutTime.Calibration 236, Monitor.Export 236, CuttingParameters 233, Machines.Config 217, HumanFactor 136, FinalCheck 366, Settings.Package 62, Config.Upgrade 103, Quote.History 29, Step.Import 87, Ui.Smoke 715, Nesting.Quality 90, Nesting.Responsiveness 52).
Komplektid jooksid peidetud töölaual Windowsi tööobjektis (mälupiir 4 GB, tipp 1,9 GB); ükski aken ei jõudnud ekraanile. Lisaks (komplekti
`Step.Import` sees, kui impordikeskkond on olemas, ja eraldi): Pythoni unittest `tests\step_import` – 48 testi läbib dev-keskkonnas
(Python 3.12.4, OCP 8.0.1.0.0), OCP-ta jäetakse kõik vahele ja komplekt jääb roheliseks (`Step.Import` teatab „SKIP”).
`Step.Import` mõlemas režiimis: ilma keskkonnata 84 kontrolli, päris töötajaga 87 (päris töötaja 24 sünteetilist faili 11 s koormatud arvutil, 0
taaskäivitust, kuldfailid värsked punkti koordinaatideni, Pythoni unittest läbib).

Mõõdetud päris andmetel toote kooditeel (töötaja + `StepPartMapper` + Calculaatori DXF-lugeja; `analyys\step_sheet_2026-10-05\aruanded\impl.md`):

- **STEP-rida vs sama nimega DXF-rida** (131 lamedat paari, mõlemad kalkulatsiooni lehe koodiga; DXF Calculaatori enda lugejaga):
  **geomeetria ühtib** – paksus 130 / 131, pindala (≤ 0,5 %) 129, ümbrismõõt 128, kuju kattub rasteriga (ilma peegeldamata) 130 / 131
  (erinevad: teise versiooni joonised ja üks külgvaade, t = 30 mm). **Rea lõikepikkus ja torked ühtivad aga ainult 65 / 131 paaril
  (49,6 %)**: 63 paaril on DXF-is avatud märgistus- ja abijooned (612 joont, mediaan 8 detaili kohta), mida DXF-i import loeb lõikeks ja mida
  STEP ei kanna; neil paaridel on DXF-i lõikepikkus 11,0 % (mediaan, suurim 18,5 %) suurem, torkeid rohkem ja STEP-rea lõikeaeg 15,9 %
  (mediaan, suurim 36,5 %) väiksem; pärast DXF-i avatud joonte mahavõtmist ühtivad kõik mõõdikud 127 / 131 (96,9 %). Varasem „128 / 132
  (97,0 %) ühtib kõigis mõõdikutes” oli suurima suletud kontuuri ja selle aukude mõõdik, mitte rea lõikepikkus ja torked.
- **Vares’i koost** (lehe kaudu, 07.10.2026): **28 lamedat rida = 58 tk** (enne ülevaatuse parandusi 31 rida / 60 tk), 38 toru / profiili (41 tk),
  7 painutatud (18 tk), 3 kompaktset (10 tk), 1 „ei ole lehtdetail – plaadi serv läheb plaadist veidi üles (madal äärerant, madalam kui plaadi paksus, ei ole painutus)” (2 tk; vastuvõtul 2
  oli see „terav painutus”, nüüd täpsem põhjus) = 129 tk; **44 s tugevalt koormatud arvutil**
  (31 s vähem koormatud arvutil 06.10; ainult töötaja ekstraktor: 954139e 29–43 s CPU, praegune 29–47 s, ülevaatuse 1. vooru koodi põhjustatud
  aeglustus 70–104 s on parandatud, vt „Kiirus” allpool). Ükski Vares’i profiil ega „plekk” test (kõik painutatud) ei saa lamedat rida.
- **Kogu korpus** 3673 faili: 0 viga / krahhi / ajapiiri / taaskäivitust. **1175 faili ühe partiina** (nagu toode töötajat käivitab) 918 s
  (0,78 s faili kohta, mediaan 0,57 s) tugevalt koormatud arvutil; samas koormuses ja samal päeval 954139e 980 s (mediaan 0,55 s). **Absoluutaega
  06.10 hommikune 195 s (0,17 s faili kohta, vaba arvuti, mediaan 0,13 s) ei saa selle arvutiga praegu korrata**: teised protsessid
  koormavad seda ~4×; kehtib ainult sama koormuse võrdlus. Mälu tipp (harness + 3 töötajat) 551 MB.

Ülevaatuse parandused (voor 1, kontrollitud kliendi andmetel toote kooditeel, aruandes ainult arvud ja anonüümsed id-d):

- **Vaatepool**: profiil on vaade detaili enda koordinaadistikus ülespoole vaatavalt küljelt (z, y, x järjekorras), mitte „esimesest suurimast
  tahust”. 132 STEP + DXF paaril (rasterkontroll, 4 pööret, peegeldusega ja ilma): 87 sümmeetrilist, **43 asümmeetrilist sobivad nüüd kõik ilma
  peegeldamata** (enne 9 sobis, 34 ainult peegeldatult), 2 ei sobi kumbagi moodi (teine versioon / DXF-ist puuduvad augud; DXF külgvaade);
  suurima kontuuri ja selle aukude mõõdikud (välis- ja netopindala, ümbrismõõt, aukude arv, mõõtkast) ühtivad endiselt 128 / 132 paaril (**iganenud
  sõnastus „kõik mõõdikud 128 / 132”**: see ei ole rea lõikepikkus ja torked, need ühtivad 65 / 131 paaril, vt ülal). Kogu korpus (3673 faili, 5294 detaili) vanalt ja uuelt ekstraktorilt: 0 viga, **0 muutust klassis, paksuses,
  pindalas, lõikepikkuses, aukude arvus, tunnustes**; 1719 lamedast (306 tahkdetaili + 1413 2D pinda) jäi 1466 profiili samaks, 246 peegeldus,
  7 2D pinna raam erineb (minimaalse pindalaga ristküliku peaaegu viigid). Peegelpaari märgitud detaile oli 81, nüüd 36 (52 kaotas märke, 7 sai).
- **Hind ja paksus**: STEP-i rida arvutatakse valitud materjali (grupp + mark) kirjega selle enda paksusel (2.7.17 peal: täpne, muidu lähim koos hoiatusega
  veerus „Import”; **Jüri 2.7.26 peal ainult täpne paksus**, puudumisel jääb rida hinnata ja veerus „Import” on hoiatus); paksuse valik STEP-i rida ei kirjuta üle. Testitud `Ui.Smoke`: 10 mm plaat 5 mm valikuga → hind 6,58 (10 mm kirje), mitte
  segu 4,54.
- Servajuhud: kokkuvolditud ääreriba / äärerant ja kõrgendik, mis „suurendas paksust”, ei ole enam lame (korpuses 0 muutust); suur süvend
  ≠ astmeline ava; BOM-iga STEP loetakse; loetamatu fail annab selge teate. **Õhuke sein tasku all (< 8 % paksusest) jääb läbilõigatuks** (nüüd
  hoiatusega): ainus selline kliendi paar näitab DXF-is augud.
- Co-Authored-By: ülevaataja soovitas ajaloo ümber kirjutada; jäetud (Sonnet 5.5, sessiooni attribuutimärkus), uued commitid sama reaga.

Vastuvõtu parandused (voor 2, 07.10.2026; lõppvastuvõtt päris lehe koodiga, `aruanded\vastuvott.md`; aruandes ainult arvud ja anonüümsed id-d):

- **Rea nimi.** Kliendi failidel sai rea nimeks STEP-i sisemine tootenimi (130 / 153 reast „product-<hex>” või GUID-laadne), mis läks nesti
  DXF-i siltidele, PDF-i, Monitori xlsx-i ja XML-i. Nüüd on ühe detailiga faili rea nimi **faili nimi** (nagu DXF-il: 131 / 131 paaril sama
  mis DXF-rea nimi, enne 0 / 131), koostul „fail – detail” või „fail – #n”; detaili number (nt „XQ123456”) jääb nimeks. Kontrollitud
  koostu ja üksikdetailiga (nest + eksport): nimed on nesti DXF-is, XML-is, Monitori xlsx-is (Table p. 1 veerud A ja I), kalkulatsiooni
  Excelis ja PDF-i detailide tabelis; „product-” nime ühtki ei ole.
- **Märgistus ja põhjused.** Igal STEP-real veerus „Import” ja akna „STEP-i detailid” sissejuhatuses: „Märgistusjooni STEP-ist ei tule –
  märgistus lisa vajadusel käsitsi”. „Ei ole lehtdetail” ja „Terav painutus” näitavad põhjust (nt „10 % mahust jääb väljapoole plaati”,
  „terav painutus – impordi lahtilõigatud DXF”; „terav painutus” ainult äärikuga, madal äärerant saab täpsema põhjuse).
- **Servajuhud.** Läbiv auk, mis läheb läbi väikese kõrgendiku JA plaadi, ei tee plaati paksemaks ega kõrgendikku äärerandiks (täiskõrguse
  sein loeb ainult siis, kui tema servad on tahu välimisel kontuuril); tavaline süvistusega ava väikesel detailil jääb „astmeline ava”
  (`large_recess` nõuab ≥ 20 % tahust JA ≥ 1000 mm²). Korpuses 0 muutust (3673 faili, 5294 detaili: klass, paksus, tunnused, pindala,
  lõikepikkus, augud, kontuurid identsed).
- **Märked ei iganene.** Hoiatused „valitud materjalil selle paksuse kirjet ei ole” ja „valitud paksus erineb” arvutatakse igal rea
  arvutamisel ja projekti avamisel valitud materjali järgi (enne olid need importimise hetke hetktõmmis).
- **Kiirus.** Ülevaatuse 1. vooru seinagruppide reegel oli koostul 2,5–4× aeglasem; põhjus oli ühe serva kohta tehtud „kõik tahud, mis
  seda serva sisaldavad” päring (`_wall_spans` 37,9 s 61 sekundist); nüüd uuritakse ainult seinatahkude servi, tulemused identsed
  (kuldfailid, 132 paari, koost, 1175 faili töötaja JSON enne ja pärast: 0 erinevust, kogu korpus 3673 faili: 0 erinevust).
  Mõõdetud 07.10.2026 samas protsessis vaheldumisi (arvuti tugevalt koormatud, ajad CPU s, vahemik 2–3 vooru): **Vares’i koost** ainult ekstraktor
  954139e 29–43 s, 786039a (enne parandust) 70–104 s, **praegune 29–47 s**; **205 korpuse faili** 954139e 88–89 s, 786039a 100–165 s,
  **praegune 54–91 s**; **1175 faili ühe partiina** (seinaaeg; 786039a mõõdetud 06.10 õhtul teises koormuses) 954139e 980 s, 786039a 1389 s,
  **praegune 918 s**. Ekstraktor on tagasi 954139e tasemel (võrdlus on ± mõõtemüra piires, arvuti koormus kõigub).
- **Ui.Smoke südamelöök.** Dispetšeri vahe ei võrdle enam kindla 500 ms-ga (ühel korral 557 ms), vaid baasjoonega samal arvutil, ja
  kontroll on tõestatud suutelisena tuvastama päris külmumist (dispetšeri blokeerimine 1,5 s annab vahe ≥ 1400 ms).

Vastuvõtt (ülesande punktid) – mis on tehtud ja kus:

- **Ekstraktor ja töötaja** (`tools\step_import`): kriteeriumid, protokoll, `--check`, README litsentside ja atribuudiga; Pythoni testid
  sünteetilistel STEP-idel (plaat kaarte ja aukudega, süvistus, faas, graveering, tasku, ellips, 2D pind, painutatud, toru, koost,
  peegelpaar).
- **`Setup-Import.cmd step`**: kontrollitud offline-ratastekaustaga (spike’i `wheelhouse`, samasse dev-venv’i), kaustanimega
  „programm (x86) & õ”; tundmatu argument annab kasutusjuhise (väljumiskood 2), puuduv ratastekaust väljumiskoodi 1 (testid
  `Step.Import`); tee ~230 märki annab `--check` vea (OCP DLL ei lae) – tavapärane tee on lühike. Võrgust paigaldamist ega Python 3.13
  ei ole proovitud.
- **Kalkulatsiooni leht**: CAD faili valik võtab `*.step;*.stp`; dialoog „STEP-i detailid”; read, STEP-i paksus, H4, märked – testitud
  `Ui.Smoke` jaotises „STEP import” ja `Step.Import` (võltstöötaja).
- **Versioon, dokumendid**: versioon 2.7.27 (integraator); MUUDATUSTE_LOGI (2.7.27 kirje ja selle all STEP-i üksikasjad), see osa, README.
- **2.7.27 integraator**: `Setup-Import.cmd` jälle LF-reavahetusega (Jüri failide kombel); kõik kaheksa `goto` hüpet kontrolliti LF-failis samade baidinihetega
  variantidega (iga hüpe jõuab oma märgendini). Töötaja „OCP puudub” paigaldatud paketi korral → teade näitab töötaja põhjust (nt liiga pikk kaustatee),
  mitte paigaldusvihjet (`Step.Import`, `Ui.Smoke`). Ui.Smoke südamelöögi piir on baasjoon + 2000 ms ja töötaja / tõestuse blokeering 4 s.

Tõstmine Jüri 2.7.26 peale (07.10.2026, haru `fix/2727-step`; mõõdetud tulemused `aruanded\port_2727.md`):

- **Kokkupõrked** (README, csproj, AboutWindow.xaml, CalcPage.xaml.cs) lahendatud nii, et jäävad mõlemad pooled; Jüri versioon ja kirjed puutumata.
- **CAD faili valik**: dialoog pakub DWG, DXF, BOX ja STEP; segavalik tehakse DWG / DXF / BOX, siis STEP (`ImportCadFilesAsync`). Testitud `Ui.Smoke` jaotises
  „STEP import” õmblustega `StepImportHooks.CleanDwg` / `ConfirmUnits` (puhastaja saab ainult DWG, ühikute samm ainult DXF-i, katkestus jätab STEP-i tegemata).
- **Jüri lõppkontroll ja materjalireegel**: masin on lõppkontrollis kohustuslik (STEP-i rida ei muuda seda); Jüri `SelectedMaterial` ei asenda teist paksust – STEP-i rida
  ilma oma paksuse kirjeta jääb hinnata ja saab hoiatuse (testitud).
- **Mõõdetud tulemused Jüri 2.7.26 peal** (aruanne `aruanded\port_2727.md`): ehitus 0 viga, 27 CA1416 hoiatust (täpselt Jüri omad, 0 uut); `tests\run-all.cmd Release`: Step.Import 90 / 0,
  Ui.Smoke STEP-jaotis rohelised, ebaõnnestunud kontrollide loend on **sõna-sõnalt Jüri 2.7.26 loend** (Ui.Smoke 17, CutTime.Calibration, CuttingParameters, Nesting.Quality katkevad
  samal esimesel kontrollil ja samade läbitud arvudega 77 / 106 / 60), uusi ebaõnnestumisi ei ole (ühes `run-all` jooksus kukkus lisaks Ui.Smoke kontroll „komplekt ei kirjutanud kasutaja app.log-i”,
  sest teine protsess kirjutas samal ajal sinna DWG-puhastaja ridu; Ui.Smoke eraldi uuesti: 744 läbitud / 17 sama loendiga, kontroll läbib); ülejäänud 11 Jüri komplekti rohelised samade arvudega ja uus Step.Import 90 / 0. 131 STEP + DXF paari lehe koodiga:
  geomeetria ja nimed samad mis enne (paksus 130 / 131, pindala 129, kuju 130, **lõikepikkus 67, torked 68, kõik neli 65 / 131**, nimed 131 / 131); Vares’i koost 28 rida / 58 tk;
  segavalik STEP + DXF + DWG (DWG tehtud korpuse DXF-ist): read samad mis kolmes eraldi impordis, järjekord DXF, DWG, STEP.
- **Seadete navigeerimine**: STEP-komponendi paigaldusjuhis on veateates (`Setup-Import.cmd step`), „Programmi info” aknas ja README-s; Jüri uues Seadete vahekaartide
  struktuuris STEP-ile oma kohta ei ole ega vaja (paigaldus ei ole seade).

Käsitsi kontrollida (Jüri arvutis):

1. Kalkulatsioon → CAD fail → vali sünteetiline STEP (`tests\step_import\fixtures`) ilma STEP-toeta paigalduseta → teade „STEP-tugi ei
   ole paigaldatud. Käivita programmi kaustas Setup-Import.cmd step …”; DXF import töötab edasi.
2. Käivita `Setup-Import.cmd step` programmi kaustas (Python 3.11–3.13, internet) → lõpus „Impordimootor ja STEP-tugi on valmis” (kui
   `--check` ebaõnnestub, saada teade).
3. Impordi kliendi STEP-detail ja sama detaili DXF: välis- ja netopindala, paksus ja aukude arv ühtivad; **lõikepikkus ja torked ühtivad
   ainult siis, kui DXF-is ei ole märgistus- ega abijooni** (muidu on DXF-rida pikema lõike ja rohkemate torgetega; STEP-rea veerus „Import”
   on selle kohta märge). Rea nimi on faili nimi, nagu DXF-il.
4. Impordi STEP-koost (nt ~100 detaili): aken „STEP-i detailid” loetleb kõik, vaikimisi märgitud lamedad; painutatud on halliks
   „vajab lahtikäänamist”, torud „toetus tulemas”; „Koostude arv” korrutab kogused; rida ilmub paksusega STEP-ist; lõppkontroll annab
   H1 / H4, kui valitud paksus erineb.
5. Katkesta pikk analüüs (edenemisaken → Katkesta): töötaja protsess (python.exe) ei jää Task Manageri alla.

Piirangud ja teadaolevad asjad:

- **Ainult lamedad detailid.** Painutatud detail vajab lahtilõigatud DXF-i, toru / profiil on „toetus tulemas”. 2D pind ilma paksuseta
  kasutab valitud paksust.
- **Plaat või latt?** Paksud plaadid (t ≥ 25 mm: 101 detaili korpuses) ja kitsad ristlõiked (laius / paksus < 3: 7 detaili) saavad
  hoiatuse; üks neist ühtis DXF-iga külgvaatena („S3562”-laadne) – kasutaja otsustab.
- **Peegelpildid** (vasak / parem) jäävad eraldi ridadeks; sama kujuga detailid liituvad (silmuste pindalad ≤ 0,2 % ja asukohad
  ≤ 0,25 mm samad, pöörde täpsusega). Mitme välispiiriga detail (saared, eraldi piirid) saab hoiatuse „N eraldi välispiiri”.
- **Osalise sügavusega tunnused** (20 / 306 lamedal detailil korpuses) on ainult märge; lisatööd ega hinda ei lisata automaatselt.
- **STEP ja DXF võivad erineda** (teine versioon, DXF-ist puuduvad augud): STEP-i ridade kõrval ristkontroll DXF-iga on soovitus.
- **Märgistusjooni STEP-ist ei tule.** STEP annab kontuurid ja augud; DXF-i märgistus- ja abijooned (avatud jooned, abikihid), mida
  DXF-i import loeb lõikeks, puuduvad. Kliendi 131 STEP + DXF paarist 63-l on DXF-is selliseid jooni, neil on DXF-i lõikepikkus 11 %
  (mediaan) suurem ja STEP-rea lõikeaeg 15,9 % (mediaan) väiksem kui DXF-real; lõikepikkus ja torked ühtivad terves paarikogus 65 / 131 (49,6 %).
  Märgistuse lisab kasutaja vajadusel käsitsi (märge igal STEP-real veerus „Import” ja akna „STEP-i detailid” sissejuhatuses).
  **Omaniku küsimus: kas DXF-i märgistus- ja abijooned peaksid üldse lõikeks lugema?** DXF-i importi ei muudetud.
- **Rea nimi** on faili nimi, koostul „fail – detail” või „fail – #n”; STEP-i sisemine tootenimi („product-<hex>”, GUID) ei kasutata.
- **Paigaldus**: kontrollimata Python 3.13, puhas arvuti, AppLocker / viirusetõrje (VC++ `msvcp140.dll` pole alates 03.12.2026 vaja: PyMuPDF asendati PDFiumi ja pdfminer.six'iga), tegelik võrgukiirus; OCP 8.0.1 (OCCT 8)
  on uus – versioon on fikseeritud, uuenda ainult pärast sünteetilisi teste ja DXF-ristkontrolli. OCP ratas ei sisalda litsentsifaile;
  ratastekausta jagamisel vaata litsentsid üle.
- **Mälu ja krahh**: töötaja on eraldi protsess (4 GB piir, `OPENBLAS_NUM_THREADS=1`); natiivne krahh või tardumine maksab ühe faili
  („jäeti vahele”), mitte kogu partiid.
- Kliendi faile ei ole repos (`git ls-files`): ainult sünteetilised STEP-id (24, ~900 KB) ja töötaja vastused neile.

## Versioon 2.7.17: nesting mitme lehesuuruse ja paljude detailidega, krahhi jäljed logis, Seaded → Jõudlus

Windowsis on käivitatud (05.10.2026, haru `rel/2.7.17`): `dotnet build Calculaator.sln -c Release` 0 viga, 0 hoiatust;
`tests\run-all.cmd Release` – 15 komplekti, 3093 kontrolli, kõik läbivad (Nesting.Regression 186, Input.Regression 185,
Dxf.Import.Regression 306, CutTime.Calibration 236, Monitor.Export 236, CuttingParameters 233, Machines.Config 217, HumanFactor 136,
FinalCheck 366, Settings.Package 62, Config.Upgrade 103, Quote.History 29, Ui.Smoke 656, Nesting.Quality 90, Nesting.Responsiveness 52).
Komplektid jooksid peidetud töölaual (ükski aken ei jõudnud ekraanile); `run-all.cmd` käivitati Windowsi tööobjektis mälupiiriga
3 GB, kuid `dotnet run` käivitab testiprogrammi väljaspool seda (mõõdetud) – lahendaja oli igal juhul teenuse enda tööobjektis
mälulaega. Mälukatsed käivita exe otse.

Vastuvõtt (parandusplaani A1–A7) – mis on tehtud ja kus:
- **A1–A3 teenuse tasemel päris failidega** (rühm solver, `analyys\nest_crash_2026-10-01\aruanded\solver.md` ptk 4, 10): üks
  tellimus × 10 neljal lehesuurusel 1500/1500, 60 lehte, esimene paigutus 3,1–9,4 s, 0 rikkumist; iga tellimus × 10 kõik
  paigutatud; kõik 7 tellimust × 10 = 11 750/11 750, 470–482 lehte, mootori mälu 217–221 MB. Lehe tasemel (päris aken, akna
  reageerimine ≤ 5 s kogu töö ajal) on import ja ümberjoonistus mõõdetud rühmas ui (pikim blokk 0,50 s / 1,04 s); täis-lõppkontroll päris aknaga on lõppkontrollija
  töö (`analyys\nest_crash_2026-10-01\paths\harness` lehe režiim).
- **A4 mälupuudus**: teenuse tasemel 4/4 (rakendus elus, põhjus mälupiir/ajalimiit, tõendikaust); lehe tasemel 8/8 kordust on
  lõppkontrollija töö. Lehe tekst ja logiplokk mälupiiri korral on testitud võltsmootoriga (Ui.Smoke `NestRunWiringSmoke`).
- **A5 krahhiproovid**: `Ui.Smoke.exe --crash-probe real-pool | real-failfast | real-stackoverflow` – kõik PROBE PASS (järgmine
  käivitus logib „previous session ended abnormally” koos Windowsi sündmusega); päris `Calculaator.exe` tapmise proov (rühm ui).
- **A6** run-all roheline; Nesting.Quality lehtede arv muutmata; Monitori kuldfailid identsed (Monitor.Export).
- **A7** `git ls-files` ja 2.7.17 diff: ühtegi kliendi faili, failinime ega proprietaarset tabelit (`ltt_lst.json`, `bysoft_par.json`)
  ei ole; aruannetes ainult arvud.
- **Lõppvastuvõtt ja viimistlus**: lõppvastuvõtt päris lehe koodi ja päris mootoriga (`analyys\nest_crash_2026-10-01\aruanded\vastuvott_r1.md`)
  täitis A1–A7; selle kuus väikest leidu (mälupiiri järel päästetud tulemuse märge olekureal, „bad allocation” kui mälupuudus,
  ingliskeelne järjekorra silt, lahendaja lõpurea „exit=killed”, RUN START lehemõõdud ja invariantne RUN END aeg, tõendikaustade
  „0 = ei kustutata”) ja Seadete vahekaardi hover on parandatud (`MUUDATUSTE_LOGI.md` p 10), testitud võltsmootoriga ja
  võltslahendajaga (päris detailide jooksu pärast viimistlust ei korratud).

Käsitsi kontrollida (Jüri arvutis):

1. Jüri töö: 10 mm, lehed 1500x3000 + 2000x6000 + 1500x6000 + 1500x4000, „Komplektid” 10, aeg automaatne → „Valmis – N leht(e),
   1500 detaili paigutatud · 4 lehesuurust …” umbes minutiga; aken reageerib kogu aeg (vahetulemused joonistuvad, Stopp töötab).
2. Sama töö, Stopp kohe alguses → olekureal „Arvutus peatati (Stopp) enne esimest paigutust.” või „Peatatud – näitan parimat
   kontrollitud varianti: …”; ilma Stoppita ei ole kunagi „peatati” ega logis „Cancelled by user.”.
3. Logid (`%LOCALAPPDATA%\FinestSteelCalculator\Logs\app.log`): iga nestingu kohta „RUN START #n Start: …” (enne arvutust),
   mootori read „#n +t s …” (elumärk iga 10 s) ja „RUN END #n (…)”. Kui programm peaks veel sulguma: järgmine käivitus näitab all
   paremal teadet „Eelmine kord sulgus programm ootamatult – vt Logid” ja app.log-is on kirje „previous session ended abnormally”
   koos pooleli jäänud nestingu ja Windowsi sündmustega – **saada see kirje ja kaust `Logs\nest_failed_<aeg>` meile.**
4. Kalkulatsioon → impordi 150 ja 1175 DXF-i korraga: aken ei külmu (read ilmuvad jooksvalt, leht on lisamise ajaks keelatud),
   duplikaadid tuvastatakse nagu enne.
5. Seaded → „Jõudlus”: read „Praegu lubatud: …” ja „Mootor kasutab kuni N loogilist tuuma …” vastavad arvutile; „Tarkvaraline”
   joonistamine → taaskäivitus → plokis „Arvuti” näitab praegune renderdusrežiim tarkvaralist joonistamist; „Taasta
   vaikeväärtused”. Seadete pakett viib `perf_*`
   võtmed teise arvutisse.
6. Masinad: olemasoleva paigalduse laud jääb vanaks (3000 × 1500) – sisesta Star 12 6250 × 2600, Laser 1 6000 × 2000, Fiiber
   3106 × 1582, kui need on õiged (uus paigaldus saab need ise).
7. Kui mootor jookseb mälupiiri otsa, kuid töö saab valmis ühe komplekti kordamisega: olekureal „Valmis – … · mälu sai otsa –
   kasutati lihtsamat varupaigutust, tulemus võib olla halvem” (kollane) ja app.log-i RUN END real „rescued after MemoryLimit …”;
   tulemus on kehtiv, kuid võib kasutada rohkem lehti kui täisotsing.

Piirangud ja teadaolevad asjad:

- **Automaatne mälupiir** on vähemalt 2 GB (8 GB või suurema mäluga arvutis), ka siis, kui vaba mälu on vähem – Windows vabastab
  siis mälu teistelt programmidelt. Arvuti kaitse jääb: mootor peatatakse piiril ja ka siis, kui arvuti vaba mälu langeb alla
  384 MB. Väga paljude väikeste detailidega töö (sünteetiline 150 tüüpi × 10) vajab puuotsingus 1,1–1,3 GB; mälupiiril nestitakse
  üks komplekt ja korratakse – töö, mille kogustel ühist jagajat pole, jääks siis tühjaks (põhjus „mälupiir”, tekst ütleb, kuidas
  piiri suurendada).
- **11 750 detaili**: kas võidab „47 paigutust × 10” (470 lehte) või „kõik koopiad” (482 lehte, 1,6 % vähem lehepinda), sõltub
  arvuti kiirusest – mõlemad on täielikud ja kehtivad; eelistus on Jüri otsus.
- Puuotsing täidab lehesuurused kasutaja valitud järjekorras; „suurim leht enne” andis sünteetilisel tööl 14 % vähem lehepinda
  (ei muudetud – järjekord on kasutaja valik).
- Mitme lehesuurusega võib töö ületada valitud aega mootori tulemuse ootamise võrra (tavaliselt < 1 s, kuni 15–120 s).
- `%TEMP%\FinestSteelNest` jääkkaustad kustutatakse alles üle päeva vanadena (enne loetletakse need logis krahhi jäljena).
- Mootoril lõimede arvu võtit ei ole: „kindel arv tuumi” on loogilised tuumad afiinsusmaskiga (hüperlõimega protsessoril 4
  loogilist = 2 füüsilist); üle 64 loogilise tuumaga arvutis kehtib ainult prioriteet. „Riistvaraline” ja „automaatne” joonistamine
  on WPF-is sama (riistvaralist ei saa peale sundida).
- BySofti PAR: O2 → ByFiber_N2 tõlgendus on välja lülitatud kuni O2 konstantide ümbersobituseni; FIBER1 N2 1,5 mm komplekti
  kokkulangevus on madal (küsimus Jürile). Gaasi laud jäi 3000 × 1500 (tõendid vastuolus).
- Ajast sõltuvad komplektid (Nesting.Quality, Nesting.Responsiveness, Ui.Smoke ajapiirid) võivad väga koormatud arvutis kukkuda;
  eraldi uuesti käivitatuna peavad need läbima.

## Versioon 2.7.16: lõikeaeg masina andmete järgi, inimfaktor, lõppkontroll, seadete pakett

Windowsis on käivitatud (30.09.2026): `dotnet build Calculaator.sln -c Release` 0 viga, 0 hoiatust; `tests\run-all.cmd Release` –
15 komplekti, 2682 kontrolli, kõik läbivad (Nesting.Regression 90, Input.Regression 184, Dxf.Import.Regression 306,
CutTime.Calibration 213, Monitor.Export 236, CuttingParameters 221, Machines.Config 141, HumanFactor 136, FinalCheck 366,
Settings.Package 57, Config.Upgrade 65, Quote.History 29, Ui.Smoke 503, Nesting.Quality 89, Nesting.Responsiveness 46).
Integratsioonikontrollid I1–I9 (spetsifikatsiooni ptk 9.2) on tehtud: profiil 2.7.15 = c5c875e päris programmidel bitt-täpselt
(983 + 17 031 programmi × 5 masinat, 0 erinevust); Monitori kuldfailid identsed; uuendus päris 2.7.15 paigalduse `ConfigData`
koopial (23 437 lehtväärtusest muutus 3, ainult kavandatud `ltt_corner_cycle_s`); rühmade harnessid ühendatud koodiga samad arvud
(Δ 0,0 pp); Jüri näited 9,3 ja 53,0 min; `git ls-files` ilma proprietaarsete failideta; run-all kohalike `ltt_lst.json` +
`bysoft_par.json` failidega ja ilma. Uued vaated on renderdatud heledas ja tumedas teemas 1400×900 ja 1366×768
(`analyys\db_analyys_2026-09-29\harness_w2\w2-settings`, `w2-check-ui`, `w2-total-ui`; lõppülevaatus
`analyys\tarne_2.7.16\ui_pildid`, 204 PNG). Käsitsi kontrollida (spetsifikatsiooni M1–M8):

1. Seaded → „Lõikeaeg ja inimfaktor” → masin disc → plokk TRUMPF LTT → boost → „Nurga kiirendus m/s² (corner_accel)” 33,3 → 20 → „Salvesta masin”:
   kalkulatsiooni read arvutatakse ümber, aeg muutub, `machines.json.backup_<aeg>` tekib; peidetud masin jääb `machines.json`-i
   alles.
2. Plokk 1: masin fiiber → raadionupp „2.7.15 (TruTops Calculate ühilduv)” → näidik „Praegu: profiil 2.7.15”, `settings.json`
   `cut_time_source_by_machine.fiiber` = `["ltt","rules"]`, `machines.json` calculate + rules_area + rpt; ajad = 2.7.15 build.
   Tagasi „2.7.16” → tarnitud järjekord `["calibration","bysoft_par","rules"]`. Sama disc-il (boost, size, ltt → calibration →
   rules).
3. „📦 Ekspordi seadete pakett…” → impordi teise paigalduskausta: eelvaade näitab muutusi faili ja võtme kaupa (failinimed koos
   alakriipsudega, nt `cut_time_calibration.json`), saladusi (Monitori API parool) paketis pole, pärast importi on ajad identsed;
   „Taasta varukoopiast…” toob eelmise seisu tagasi.
4. Kalkulatsioon → „✔ Arvuta”: aken näitab materjali, paksust suure kirjaga (punane, kui rida erineb), koguaja jaotust Jüri
   järjekorras ja rida „2.7.15 aeg / uus aeg”; Esc → tagasi; Enter → kinnitatud; teine vajutus ilma muutuseta ei ava; paksuse
   muutus avab uuesti (H1). Menüü „Töö → Lõppkontroll…” avab alati. 1366×768 aknas jääb kontrollide loend nähtavaks (vähemalt
   120 px) ka siis, kui H9 ülekirjutuse paneel on lahti – tabelid 1–2 kerivad.
5. Nesting → XLSX: Monitori fail avaneb Excelis, vorm nagu 2.7.15 (veerud, vormingud, ühendatud alad); Seaded → „Inimfaktor
   Monitori aegadesse” sees ja ajad kinnitamata → hoiatus „Inimfaktor kinnitamata, Monitori ei lisatud”, fail muutumatu; „Kinnita
   inimfaktori ajad” → D = puhas aeg + inimfaktor/tk, C = D × kogus, muud rakud samad.
6. Seaded → plokk 9 „Jüri näide 2” (10 × 1000×1000×10 mm must teras, leht 3000×1500): inimfaktor 53,0 min, 4 lehte, tõstuk
   3,0 min; kalkulatsioonis sama töö → lõppkontroll näitab info H17 „vajab 2 inimest või tõstukit (klass ≥ P3)”; „Jüri näide 1” →
   9,3 min.
7. Uus kaust, esimene käivitus → „Kas importida seaded vanast paigaldusest?” → vali 2.7.15 `programm\ConfigData` → eelvaade →
   rakenda → uuendusdialoog masina kaupa 2.7.16 / 2.7.15 (mõjutabel mõõdetud arvudega: Star 12 0,56, Fiiber 0,94, Disc 0,79,
   Laser 1 1,04 / 0,82, Gaas 1,01) → Jüri väärtused (tunnihinnad, `handling_*`, kalibreering) on alles; `handling_*` > 0 masin on
   inimfaktoris legacy-režiimis sama arvuga; teine käivitus ei muuda midagi.
8. Kalkulatsioon → „Ekspordi Excel” (Table p. 1): lõppkontroll avaneb muutuse korral; „Table p. 1” vorm nagu 2.7.15; lehed
   „Kokkuvõte” ja „Hinnajaotus” näitavad masinaaega, inimfaktorit ja koguaega.
9. Laser 1 ilma kohaliku `ltt_lst.json`-ita: allikatekst ütleb „LTT kontrollimata: LST-tabel puudub, kasutatud rpt” ja
   lõppkontroll hoiatab (H18); pärast Seaded → „Impordi LTT LST-failidest…” (või `tools\LttFromLst`) kaob märkus, Seaded näitab
   LST-tabeli ridade arvu ja kuupäevi; ajad muutuvad (Jüri valimil mediaan 0,82 → 1,04 võrreldes 2.7.15-ga).
10. Vana projekt (.fsp, salvestatud 2.7.15-ga) avamisel arvutatakse read ümber; kui aeg erineb üle 5 %, ütleb lõppkontroll
    „lõikeaeg arvutati uue mudeliga ümber: vana X → uus Y min”.

Jürilt vaja: vastused spetsifikatsiooni ptk 10 küsimustele tähtsuse järjekorras (K1 Monitori hinnad ja masinate kaupa
kasutuselevõtt; K2 masinate tegelik jooksuaeg; K7 Laser 1 LST-tabelid; K8 Gaas; K13 lauad; K11 paletivahetaja / laadur; K14 lehe
konstandid; K4 inimfaktori ajauuring; K9, K10, K5, K6, K3, K19, K20; K15, K17, K18, K21–K24, K12) – vt LOE_MIND ja
MUUDATUSTE_LOGI.

## Versioon 2.7.15: Windowsi kontroll tehtud, uued funktsioonid

Windowsis on käivitatud (25.09.2026): `tests\run-all.cmd Release` – 10 komplekti, kõik läbivad; rakendus käivitub ja
püsib; lehed on renderdatud heledas ja tumedas teemas 1400×900 ja 1366×768 (`analyys\harness\UiRender`, pildid
`analyys\ui_render_*`). Käsitsi kontrollida:

1. Kalkulatsioon: tabeli kõik veerupäised on täielikult loetavad (ka pärast akna kitsendamist), parameetririda murdub
   kahele reale, külgpaneeli all on „ANDMEBAAS ● Ühendatud”. Tume teema: kõik rippmenüüd (Pakkumised filter, Materjalid
   rühm/paksus, nestingu Prioriteet/Aeg) on tumeda tausta ja heleda tekstiga.
2. Seaded → Nesting ja eksport → „Lõikeaja allikas”: vali „Calculaatori andmebaas (TruTops LTT)” ja veendu, et
   kalkulatsiooni rida, mille materjalil LTT rida puudub, saab oleku „kalibreerimata” ja allikateksti „LTT rida puudub”;
   vali „Genereeritud LTT lõikefailidest” ja veendu, et olek on „kalibreeritud” (BySofti kalibreering); „Automaatne”
   annab senise järjekorra.
3. Seaded → Lõikeparameetrid (menüü): impordi `loikeparameetrid.rpt`, kontrolli tabelit ja eksporti; Masinad lehel on
   LTT plokk ja veerg taas nähtavad.
4. Masinad: „Aktiivsusfaktor %” (Star12 ja Fiiber 50, teised 100) EI muuda lõikeaega; „LTT aja korrektsioon %” 110 →
   aeg ×1,1, allikas „LTT × 1,10”, XLSX/Excel eksport hoiatab; Seaded → operaatori tunnihind > 0 → hinnajaotuses rida
   „Operaator”. Lisa masin / Eemalda masin / Impordi (machines.json ja Masinagruppid.xlsx) / Ekspordi töötavad; uus masin
   ilmub kalkulatsiooni valikusse kohe.
5. Inimfaktor: Masinad lehel käsitsemisajad (lehe pealepanek, mahavõtt, laua puhastus, paletivahetus, s/tk); nestingu
   statistikas rida „Inimfaktor”; PDF-is eraldi rida; Seaded → „Inimfaktor lisatakse Monitori aegadesse” vaikimisi väljas
   – XLSX ajad ei muutu, sisse lülitades muutuvad ja olekurida hoiatab.
6. Joonise puhastaja: ühikuta DXF (ilma $INSUNITS) jõuab kontuurideni ja küsib laiuse kinnitust; „Otspunktide ühendus”
   1 mm sulgeb 0,5 mm pilud; DXF-il on originaali eelvaade; PDF, mille tiitelnurgas on tellimuse number ja aasta, ei
   blokeeru; katkestatud vaate kahtlus näitab hoiatust ja märkeruutu, mis tuleb enne salvestamist märkida.
7. DXF-import kalkulatsiooni: tollides fail (12″×6″) näitab ühikudialoogis „tollid ($INSUNITS=1)”, märkeruut „Tollid
   (×25,4)” ei ole eelmärgitud (12 mm on usutav); märkides muutub mõõt 304,8 × 152,4 mm ja nesting kasutab seda.
8. Nesting: detailisalu tühjale alale klõps + lohistus ei sulge rakendust; „Salvesta projekt” salvestab ka siis, kui
   vahe väli on punane, ja hoiatab; segapaksusega töös (read 3 ja 8 mm) ütleb vihje „Ridade suurim paksus 8 mm”.
9. Monitor: disc masina operatsioonikood on nüüd DISCL1 (TruTopsi töökoht) – kinnita Monitori pistiku vastu; veerg E on
   materjali nimi (TB Works näidisel „2,0 AW5754 H22” muutumatu).
10. Server: vigane server.json (nt http-aadress) → rakendus käivitub kohalikus režiimis ja Seaded näitab hoiatust; serveri
    puudumisel jätkub konfiguratsiooni laadimine kohaliku LTT tabeliga.

Jürilt vaja: TruTopsis üks detail STAR12-l aktiivsusfaktoriga 50 ja 100 (aeg ei tohiks muutuda); teine TruTops Calculate'i
näidis (1.0038 8–10 mm O2 ja 1 mm N2) nurgamudeli valikuks; BySoft7 `Parameter` ja `System\CuttingMachines` kaustade
koopia Programeerimine jaosse STAR12/FIBER1 ajamudeli jaoks.

## Versioon 2.7.14: lõikeajad nestingu PDF-is

Arvuta paigutus, milles üks detail on lehel mitu korda ja sama leht lõigatakse mitu korda (näiteks 2 tk lehel, leht 3×, ühe tüki aeg 1,5 min). PDF-i paigutuse detailitabelis peab olema „Lõikeaeg/tk” 1,5 min ja „Lõikeaeg kokku” 9 min; lehe ja töö ajas peavad samad kuus detaili õigesti arvesse minema. Ava eksport uuesti, märgi „Peida lõikeaeg” ning veendu, et detailide mõlemad ajaveerud, lehe aeg ja tööaeg puuduvad. Puuduva lõikeaja puhul peab vastavas lahtris olema „—”, mitte väljamõeldud null.

## Versioon 2.7.13: funktsioonide ülevaatus

Kontrollitud selles lähtekoodiga töökeskkonnas 25.09.2026:

| Funktsioon | Tulemus | Kontrolli ulatus |
| --- | --- | --- |
| DXF/PDF jooniste impordimootor | 31/31 testi läbitud | `python3 -m unittest discover -s tests/drawing_import -q`; Python-koodi süntaks korras. |
| Kasutajaliidese vaated ja menüüd | 30 XAML-faili parsitud; 227 sündmuse seost leitud | Kontroll hõlmab ka uut Abi → Programmi info akent ja muudes osafailides paiknevaid sündmusekäsitlejaid. |
| Abi ja muudatuste logi | Lähtekoodis seotud | Rakenduse tegelik versioon loetakse assembly metaandmetest; logi kopeeritakse ehitamisel/väljastamisel rakenduse kõrvale. |
| Kalkulatsioon, kliendid, masinad ja tehnoloogiad | Põhiteed ning failide import/eksport lähtekoodis üle vaadatud | Interaktiivset käivitust ja andmebaasi kirjutamist siin ei testitud. |
| Nesting, paigutuse taastamine, DXF/PDF/XLSX/XML | Eksportide käivitused ja hinnangulise mudeli tootmise tõkked lähtekoodis üle vaadatud | Jooniste CAD-is avamine, PDF-i visuaalne kontroll ja korduste arvud tuleb Windowsis proovida. |
| Heledad ja tumedad värvid; Eesti/English | Uue akna mõlema keele tekst ning mõlema teema ressursivõtmed kontrollitud | Ekraanil visuaalne kontroll vajab Windowsi WPF-i. Varasemate versioonide logi jääb eesti keelde. |

**Lõplikku kinnitust, et kogu programm töötab, siin anda ei saa:** selles keskkonnas puudub .NET SDK ja Windowsi WPF, seega `dotnet build` ning C# automaattestid ja rakenduse interaktiivne proovimine jäid käivitamata. Windowsis käivita lahenduse juurkaustast `tests\run-all.cmd Release`, seejärel proovi järgnevad töövood. Kui build või eksport ebaõnnestub, säilita täpne veateade ning näidisfail, et põhjus üles leida.

1. Ava Abi → Programmi info ja muudatused eesti ja inglise keeles ning kontrolli versiooni, autori nime, otstarvet ja kogu muudatuste loendit. Korda tumedas vaates ja avaldatud programmi kaustast.
2. Impordi vähemalt üks lõikekontuuriga DXF ja üks täielik PDF; kinnita tegelik mõõt, muuda koguseid, salvesta klient, vali materjal/paksus/masin ning arvuta hind.
3. Nestingus kasuta kahte lehemõõtu, eemalda detail ja aseta see tagasi, kontrolli korduvaid paigutusi ja lehtede arvu.
4. Ekspordi nestingust DXF ning ava CAD-is, PDF ning ava PDF-lugejas, XLSX ning ava tabeliprogrammis; võrdle kõigi lehtede ja detailide arve. Kontrolli PDF-i konfidentsiaalsusvalikuid.
5. Salvesta ja ava projekt uuesti. Kontrolli masinate, klientide ja tehnoloogiate importi/eksporti ning heleda ja tumeda teema vahetust.

## Windowsis kontrollimine

Versioon 2.7.12: ava Calculaator tumedas režiimis, vaata vasakul KLIENT välja, selle sisestatud teksti ja rippnimekirja; ükski ei tohi jääda valgeks või loetamatu helehalli tekstiga. Kirjuta uus klient, vajuta Enter, vali olemasolev rippmenüüst ja kasuta „Salvesta klient” nuppu. Lülita hele/tume mitu korda ning veendu, et kliendi valik ja tekst säilivad, avatud nimekiri on loetav ning põhiakna tiitliriba järgib teemat.

Versioon 2.7.11: ava PDF `FMWP04417.r4.pdf` joonise puhastajas. Vali leht 1 ja nupp „Loo mõõdumudel kalkulatsiooniks”: eelvaade peab näitama oranži katkendjoonega 3793 × 243 mm ristkülikut ja teksti „MITTE LÕIKEJOONIS”. Kinnita hinnangulisus ja lisa kalkulatsiooni; kontrolli rea nimes „HINNANG”, paksust 4 mm, materjali soovitust HARDOX 450, impordi hoiatust ning materjali hinna arvutamist pärast õige materjali ja masina valimist. Korda lehel 2. Salvestusnupp „Salvesta puhas DXF” peab olema välja lülitatud. Kui hinnangulised detailid lähevad nestingusse, peavad DXF/XML/Monitor XLSX/tootmis-PDF väljundid keelduma; ka kalkulatsiooni tootmis-XLSX ei tohi lubada. Asenda mudel päris laotus-DXF-iga enne tootmist. Windowsi SDK-ga käivita ka `dotnet run -c Release --project tests/Nesting.Regression`.

Versioon 2.7.10: impordi `FMWP04417.r4.pdf` mõlema lehe kaupa joonise puhastajasse nii vektor- kui rasterrežiimis. Programm peab enne eelvaate kontuuride loomist andma teate 3793 mm katkestatud või osalise vaate kohta ega tohi lubada lõike-DXF-i salvestada. Ka kärbe ei tohi hoiatust eemaldada. Ava seejärel eraldi katkestuseta ühe vaatega PDF ja määra ainult detaili hõlmav kärbe; mõõtkava ja iga kontuur tuleb enne salvestamist kinnitada. Kui saad täispika originaal-DXF-i, impordi see tavapäraselt ja kontrolli joonist CAD-is.

Versioon 2.7.9: vali tumedas vaates Nesting. Kontrolli vasaku paneeli kõigi lehemõõtude, vahe ja ääre sisestatud numbrite nähtavust ning vaheta teemat avatud lehel. Seejärel arvuta samast materjalist ja paksusest kaks eri detaili mõõdus 720 × 1400 mm, kumbagi 5 tk, lehele 1500 × 1500 mm (vahe 5 mm, äär 10 mm). Ülemises kokkuvõttes peab olema 10 detaili, alumises ribas üks segapaigutus kordusega 5× ning PDF-is, DXF-is ja XLSX-is täpselt viis lõigatavat lehte. Käivita Windowsi SDK-ga `dotnet run -c Release --project tests/Nesting.Quality`.

Versioon 2.7.8: ava Joonise puhastaja ja vali DXF lõikekontuuridega. Vajuta „Puhasta / tuvasta kontuurid” ilma Pythoni paigaldamata: kontuurid peavad ilmuma vasakusse loendisse ja joonisele. Kinnita valik ja mõõt, salvesta DXF ning ava see CAD-is; kontrolli CUT-kihi jooni. Proovi puhastajat skannitud PDF-iga: kui mootor puudub, vajuta „Paigalda impordimootor”, vaata aknas paigalduse tulemust ning proovi siis PDF-i uuesti. Pildilt taastatud piirjooned on hinnangulised ja vajavad mõõdu ning iga lõikekontuuri ülevaatust. Nestingus vali 2 mm materjal: tühja vahevälja näit peab olema 5 mm, ning peegelduse tekst peab mahtuma vasakusse paneeli.

Versioon 2.7.7: ava kalkulatsioon, nesting, seaded ning klientide ja masinate tabel nii heledas kui tumedas režiimis. Võrdle kaardipealkirju, sisestatud väärtusi, tabeliridu, märkeruutude teksti, rippmenüü valikuid ja nestingu alumist olekuteadet. Vaheta teemat ka siis, kui olekuteade on juba kuvatud: see peab muutuma heledal tekstil loetavaks tumeda tausta peal.

Versioon 2.7.6: vali kalkulatsioonis Ctrl-klõpsuga mitu detaili (ka paksuse ja koguse lahtrites), liiguta kursor valitud rea kohale ning kontrolli, et valik püsib nähtav nii heledas kui tumedas vaates. Tee sama masinate, materjalide, klientide ja pakkumiste tabelis. Nestingus vali ülevalt detail ning alt mitu lehte järjest; kontrolli, et aktiivse kaardi sinakasroheline piirjoon ja taust vahetuvad koos valikuga. Kontrolli, et kaartide ja tabeli ümber ei teki kitsal aknal lõikeid.

Versioon 2.7.4: lülita paremas ülanurgas tumedale ja tagasi heledale vaatele nii kalkulatsioonis kui nestingus; veendu, et sisestatud kogused, valikud ja lehemõõdud säilivad. Kontrolli eriti tabeli valitud rida, tekstivälja, menüüsid, lisatööde akent, DXF-failide kinnitust, seadete lehte ja PDF-i valikuakent. Sulge programm tumedas vaates ning ava uuesti: valik peab taastuma. Muuda seejärel Seadetes mõnda muud väärtust, salvesta ja kontrolli, et tume režiim ei lähtestuks.

Versioon 2.7.3: ava DXF/BOX failid ja muuda kinnituse aknas eri detailide koguseid (proovi ka tühja kogust); vali Ctrl-klõpsuga mitu rida ja muuda nende ülemist kogust ning lisatöid. Eemalda ainult üks lisatöö ja veendu, et detail jääb tabelisse. Nestingus lisa neli erinevat lehemõõtu, salvesta projekt, ava uuesti ja võrdle kõiki mõõte. Proovi joonise puhastajas PDF-i; kui impordimootor puudub, paigalda see seal pakutud nupuga ja proovi seejärel uuesti. Kontrolli päise C ikooni ja ingliskeelseid silte.

1. Ava `Calculaator.sln` ja vali Visual Studios **Build → Rebuild Solution**.
2. Käivita `tests/Ui.Smoke` Windowsi .NET 8 SDK-ga: `dotnet run -c Release --project tests/Ui.Smoke`.
3. Kliendid: kirjuta vasakul kliendi nimi, vajuta **Salvesta klient**, ava Kliendid, muuda valitud nime ja proovi CSV eksporti/importi.
4. Masinad: lisa üks testmasin, salvesta, ekspordi JSON, impordi varukoopiaga ning kontrolli, et algsed masinad ja hinnad loetaks õigesti. Tehnoloogiates ekspordi ning impordi reeglid.
5. Kalkulatsioon: kontrolli, et masina valik oleks algul tühi ning et materjal, mark ja paksus oleks kohustuslikud. Kui varem salvestatud projektis on masin valitud, taastatakse valik.
6. Nesting: arvuta vähemalt kaks lehte, eemalda detail, võta see ülemisest ribast tagasi ning lohista vabasse kohta. Ekspordi DXF ja ava CAD-is: **Model**-vaates peavad kõik lehed olema järjest; vahekaartidel **LEHT_001**, **LEHT_002** peab igal olema ainult vastav leht koos päris detailikontuuridega. Kontrolli kihtidel `LEHED`, `DETAILID`, `NIMED_KOGUSED`, `ANDMED` kontuure ja tekste. Kasuta Zoom Extents. Kui programm teatab, et DXF-i tagasilugemisel puuduvad kontuurid, lisa täpne veateade logidest; pooleli jäänud faili ei tohiks üle anda.
7. XLSX: proovi eksporti ilma LTT tabelita; võimaliku kalibreerimata lõikeaja hoiatus peab olema selgelt nähtav.
8. PDF: arvuta vähemalt kaks paigutust (üks kordusega > 1), ekspordi **PDF lehtedega** ning ava fail PDF-lugejas. Kontrolli kokkuvõtet ja iga lehe joonist, materjali/paksust, kliendi nime ja korduste koguseid. Ekspordi uuesti avanevas valikuaknas peidetud lõikeajaga ning kontrolli, et lõikeaega ei näidata ka kokkuvõttes. Proovi pikka detaililoendit, mille jaoks on vaja jätkulehte.
9. Uus PDF-i valikuaken: märgi kõigi kuue konfidentsiaalse välja peitmine ja kontrolli PDF-is nii kokkuvõtte kui viimase lehe juures, et peidetud väärtusi ei näidata. Vajuta „Näita kõiki andmeid”, salvesta uus PDF ning kontrolli viimase paigutuse mahalõike joont ja kasuliku jäägi mõõtu.
10. Seaded: lisa firma nimi, kontaktandmed ja PNG/JPG logo, sulge programm ja ava uuesti. Kontrolli päise firma nime, logo ja kliendi PDF-i päist. Muuda keeleks `en` ning kontrolli põhivaateid ja ingliskeelset PDF-i; osa sõnumeid on veel eesti keeles.
11. Detailide vahe: jäta Nestingu vahe väli tühjaks; paksusel 2 ja 15 mm oota automaatselt 10 mm, paksusel 16 ja 20 mm 14 mm, paksusel üle 20 mm 25 mm. Käsitsi 5 / 7,5 / 10 / 15 mm minimaalsed vahed kehtivad vastavalt paksustele kuni 5 / 10 / 20 / 60 mm (üle 60 mm jääb 15 mm piir). 20–60 mm puhul on soovitus 20 mm. Alla miinimumi positiivne vahe peab arvutuse peatama. 0 mm korral kinnita eraldi risk; keeldumisel paigutust ei muudeta. Ekspordi PDF ka kõigi privaatsusvalikutega ning kontrolli punast hoiatust kokkuvõttes ja lehe juures. Salvesta ja ava projekt uuesti ning korda 0 mm kinnitust.

## Täpsustused

- DXF sisaldab kõigi lehtede koondjoonist **Model**-ruumis ning eraldi paberiruumi **LEHT_001**, **LEHT_002** jne vahekaarte. Paberiruumi geomeetria on samuti millimeetrites. Tegelik AutoCAD-i avamine vajab endiselt Windowsis kontrolli.
- LTT funktsiooni andmeid ei kustutatud; pooleli olevad juhtelemendid on peidetud. Ilma LTT tabelita arvutatakse aeg olemasolevate kalibreeringute või tehnoloogiareeglite alusel ja need võivad olla hinnangulised.
- Masinate ja tehnoloogiate import asendab kogu vastava kohaliku faili pärast kinnitust; eelmine fail salvestatakse ajatempliga `.backup_...` koopiana.
- Seda keskkonda ei ole võimalik kasutada Windowsi WPF-i ehitamiseks ega AutoCAD-i käivitamiseks. DXF-i struktuuri näidis avanes ezdxf-parseris ilma auditivigadeta; päris ekspordifaili tuleb kasutaja Windowsi töövoos kontrollida.
- PDF kasutab lehtedel kahesaja protsendi eraldusvõimega rasterpildi põhist kujutist. Pilt ja eestikeelsed nimed on prinditavad, kuid tekst ei ole PDF-is otsitav ega kopeeritav. Kui mõne detaili lõikeaeg puudub, ei liideta teadaolevaid aegu eksitavaks kogusummaks.
- DXF-kinnituse lihtsustatud aken kinnitab kõik päise järgi tundmatud failid millimeetritena. Kui saadetakse päriselt tollides joonistatud DXF, tuleb see enne importi CAD-programmis millimeetriteks teisendada.
- Keelevalik **Seaded → Eesti / English** tõlgib põhivaadete staatilised sildid, paljud teated ja dialoogide pealkirjad ning PDF-i. Kõik pikad dünaamilised veateated, CAD-ist loetud nimetused ja väliste teenuste vastused ei ole veel inglise keeles; täieliku ingliskeelse kasutusvoo kontrolli ei ole Windowsis tehtud.
- **Lõikeaja sihid on simulatsioonid (2.7.16).** Star 12 ja Fiiberi siht on BySofti `Cuttingtime`, Disc ja Laser 1 siht TruTops
  Boosti LST-aeg, Gaasi siht TruTops V09 aeg – kõik programmeerimissüsteemi arvutused, mitte masinast mõõdetud ajad. Masina
  tegelik logi puudub (K2). Mõõdetud täpsus on nende simulatsioonide suhtes (Disc 8,6 %, Laser 1 5,5 %, Star 12 7,0–8,4 %, Fiiber
  4,2–5,6 %, Gaas 16,0 %).
- **Laser 1 vajab kohalikku `ConfigData\ltt_lst.json`-i.** Ilma selleta kasutab Laser 1 rpt TC44 24 kW ridu, mis on FinEsti
  kohatäited (O2-nimega read N2 gaasile): viga TruTopsi suhtes 25,7 % (±20 % ainult 45 %), Monitori ajad −18 % 2.7.15-st, iga rida
  „LTT kontrollimata” (lõppkontrolli H18). Failiga: 5,5 % ja 77 %. Fail tehakse kohapeal (`tools\LttFromLst` või Seaded → „Impordi
  LTT LST-failidest…”), paketis ega repos seda ei ole (K7).
- **Gaas on madala kindlusega (K8).** Tänaseid Gaasi programme andmetes ei ole; mudel on sobitatud ajaloolisel korpusel 2002–13
  (6 kW tabelid) ja rakenduses kasutab rpt TC16 5 kW ridu, mille ettenihked on aeglasemad (viga 16,0 %, eesmärk ≤ 15 % täitmata;
  programmi enda LTT-ga 4,9 %). Gaasi lehe tsükkel on andmete järgi 0 s (V09-s ja LST-des paletivahetust pole); TruTops
  Calculate'i mall 30 s on Seadetes vihjena. Monitori muutus Gaasil (+1 %) on ainult viide.
- **Inimfaktori ajad on hinnangud.** `human_factor.json` vaikeajad (lehe otsimine 5,0 min, klassid S0–S3 ja P0–P4 jne) on
  kirjanduse ja ISO 11228-1 / HSE piiride järgi tuletatud oletused; TruTops Calculate'is on FinEstil kõik käsitsemisajad 0. Fail on
  „kinnitamata” (`updated_by` tühi), kuni Seadetes vajutatakse „Kinnita inimfaktori ajad”; seni näitavad PDF ja kaardid märget
  „hinnang, kinnitamata” ja Monitori aegadesse inimfaktorit ei lisata ka lüliti sees. Ajauuring on vajalik (K4). Nestimata hinnang
  kasutab vaikelehte ja kasutusprotsenti (67 / 58 / 30 %), mitte tegelikku paigutust; suurel detailil (nt 1000×1000 lehel
  6000×2000) annab pindala reegel 2 lehte, kus mahtuvuse järgi oleks 1 (46,0 vs 32,5 min) – lahtine otsus.
- **Masinapoolsed ajad ja detailidevaheline aeg** (Disc 28 / Laser 1 38 / Fiiber 52 s lehe kohta; 0,36 / 0,44 / 0,38 s tüki
  kohta) on LST-failide ja BySofti andmete mediaanid, mitte mõõdetud. Paletivahetaja on kõigil masinatel eeldatud
  (`pallet_changer = true`), automaatne laadur mitte (`auto_loader = false`) – kui Discil või Laser 1-l on automaatne laadur, on
  inimese lehe laadimine koguajas üle hinnatud (K11). Star 12 laua vahetus 56 s ja Fiiberi 52 s vajavad kinnitust (K14).
- **Proprietaarseid faile ei ole paketis ega repos kunagi.** `cutting_parameters.json` (LTT rpt), `trutops_rules.json`,
  `ltt_lst.json`, `bysoft_par.json`, LST/PAR/.box/.ncp/.stp failid, harnessi väljundid ja kliendi failinimed on `.gitignore`-is ja
  `ConfigDefaults`-ist väljas; seadete pakett võtab tehnoloogiatabelid kaasa ainult linnukesega (vaikimisi väljas, hoiatusega).
  Need failid tehakse igas arvutis kohapeal (tööriistad või Seadete nupud; rpt-import nagu 2.7.15). Repos on ainult FinEsti
  andmetest sobitatud koefitsiendid (`cut_time_calibration.json`), mudeli parameetrid, LTT tabelinimede mustrid (ilma kiirusteta)
  ja agregeeritud veanäitajad. Arendaja masinas kopeerib build `ConfigData\ltt_lst.json` ja `bysoft_par.json` exe kõrvale –
  pakendamisel (`publish`) tuleb need välja jätta.
- **Profiil 2.7.15** on masina kohta 4 võtit (`ltt_model`, `ltt_class_mode`, `ltt_table_source`, `cut_time_source_by_machine[id]`)
  ja annab 2.7.15 aja bitt-täpselt tarnitud 2.7.16 failidega (I2). Kaks piirangut: (1) masin, millel `cut_time_source_by_machine`
  võti puudub, ei ole fiiberi puhul 2.7.15 (tarnitud kalibreerimistabelis on FIBER1 kihid; tavakasutuses kirjutab uuendus võtme
  alati, võtmeta seis võib tekkida serverirežiimis või ebaõnnestunud uuenduse järel); (2) üldine `cut_time_source` „ltt” /
  „calibration” kehtib mõlemal profiilil nagu 2.7.15-s – kui see on 2.7.15 seadetest alles, 2.7.16 mudelid ei rakendu enne, kui
  Seadetes või uuendusdialoogis valitakse „Automaatne (masina järjekord)”. `ltt_boost` ja `ltt_variant_rules` jäävad profiilis
  2.7.15 faili, aga neid ei kasutata.
- **Monitori hinnad muutuvad vaikimisi** (K1): Star 12 −44 %, Disc −21 %, Fiiber −6 %, Laser 1 +4 % (failiga), Star 12 paks must
  teras O2 +24 %. Vorm ei muutu. Kui Monitori tunnihinnad on häälestatud TruTops Calculate'i aegadele, tuleb masin jätta profiilile
  2.7.15 või hinnad üle vaadata.
- **Boost-parameetrid on efektiivsed sobitusväärtused.** Disc `corner_accel` 33,3 m/s² (1,85 × telje 18 m/s²) ja Laser 1
  16,6 m/s² (0,66 × 25 m/s²) ning `contour_s` 0,61 / 0,40 s ei ole masina füüsikalised kiirendused; sobitus kasutas kriteeriumi
  ½ Jüri valim + ½ LST-korpus (puhas Jüri valim andis ebastabiilse a 9…158 m/s²). Disc õhuke (≤ 1,5 mm, viga 19,4 %) ja 6–10 mm
  (16,7 %) on nõrgemad. Variandi reeglid järgivad 2025–26 praktikat; kui TruTopsi tabelivalik muutub, tuleb reeglid üle vaadata
  (Seaded, DataGrid).
- **Star 12 ja Fiiber nõrgad kihid** on märgitud madala täpsusega (lävi 25 %): Star 12 roostevaba N2 1–3 mm, alumiinium N2
  3–6 mm, alumiinium N2 2 mm (korpuses 67,8 %, Jüri valimis 4,4 %; K19 – kiht jääb sisse); Fiiber alumiinium N2 6 mm (28–46 %),
  tsingitud 3 mm. STAR12 „ainult kalibreering” vastuvõtupiir 7,9 ± 0,3 % on täidetud ainult märkimisjoontega (S2)
  kontuurikonventsioonis (C# 8,1 %, tööriist 7,94 %); ilma S2-ta, nagu kalkulaator DXF-i loeb, 8,6 % (K17). Kalibreeringu lähim
  kiht (≤ 1 mm) võidab spetsifikatsiooni järgi PAR-i, kuigi FIBER1 28 programmil oli PAR täpsem (6,7 vs 14,5 %). Rühma harnessi
  PAR-vahemälu (STAR12 85 faili) katab vähem paksusi kui NAS-i täiskausta koopiast tehtud kohalik `bysoft_par.json` (129 faili,
  1480 rida).
- **Masinate lauad** `machines.json`-is (3000×1500) on osal masinatel valed (K13): lõppkontrolli H16 annab vea ainult siis, kui
  detail ei mahu ei lauale ega suurimale teadaolevale lehele; lehtede hinnang ja H23 sõltuvad endiselt vaikelehtedest; tarnitud
  failiga logitakse igal käivitusel hoiatus „vaikeleht suurem kui laud” laser1 ja star12 kohta.
- **Uuendusdialoogi vaikevalik kasutaja lisatud (tarnimata) masinal** on tema praegune profiil (tavaliselt 2.7.15), mitte 2.7.16
  – üldreegel annaks talle häälestamata boost-mudeli. Ühe reaga muudetav (`ConfigUpgradeDialog.xaml.cs`, `useLegacy`).
- **Masin ilma plokita `human_factor.json`-is** (käsitsi lisatud id) kuvatakse kaartidel, statistikas, PDF-is ja Excelis 2.7.15
  kujul (KOGUAEG = MASINA AEG), kuigi `JobTime` ja Monitor (kinnitatud failiga) kasutavad üldisi väärtusi. Tarnitud ja malliga
  lisatud masinatel on plokk alati olemas.
- **Lõppkontroll**: väljundpäästikutel (XLSX, PDF, DXF, XML, Excel, pakkumine) avaneb aken ainult muutuse, vea või nesti muutuse
  korral ka režiimis `always`; H9 (blokeeriv impordiviga) ülekirjutus põhjendusega kehtib ühe kinnituse. Aknata testihostis on
  värav passiivne. Kinnitatud sõrmejälg jätab vanad hüpikud (LTT katvus, blokeeritud read, osaline nest) ära.
- **Serverirežiim**: `human_factor.json`, `cut_time_calibration.json`, `bysoft_par.json` ja `ltt_lst.json` on kohalikud (K24);
  uuendus ei puuduta serverist tulevaid faile; LST/PAR import on serverirežiimis keelatud. Seadete pakett ei sisalda
  `server.json`-i ega saladusi; impordil jäävad selle arvuti Monitori API kasutaja ja parool alles.
- **Inglise keel**: uute vaadete sildid, nupud ja teated on tõlgitud; olekuread, `ConfigDiff` kokkuvõtted ja Core'i märkused (nt
  „28 s lehe kohta”) on eesti keeles ka inglise režiimis, UI tõlgib ainult kindlad kujud. Pakkumiste tabelis on 12 veergu; 1366 px
  laiusel jääb „Kuupäev” kerimise taha nagu 2.7.15-s.
- **Kalkulatsiooni Excel „Table p. 1”** on rakkude kaupa muutmata (test); ainus muudatus on inimfaktori uus overload (lüliti
  väljas → identne). Pakkumiste SQLite skeem sai 5 uut veergu (`ALTER` ainult puuduva veeru korral); vanad read on loetavad („—”).
