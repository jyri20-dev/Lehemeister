# Calculaator 2.7.29

## Avaldamine

**Muudatused laaditakse ainult GitHubi** ([jyri20-dev/Calculaator](https://github.com/jyri20-dev/Calculaator)); Forgejosse ei laadita. Vt [AGENTS.md](AGENTS.md).

Arendusharus: algjooniselt lõikuse ja graveeringu valimine ning ajutised puhastuspaki reeglid. Kasutus ja piirangud: [JOONISTE_HULGIPUHASTUS.md](JOONISTE_HULGIPUHASTUS.md#algjooniselt-valimine-ja-graveering-arendusharu-19102026). Muudatus sõltub PR #1 jagatud puhastajateegist; versiooni ega paigalduspaketti siin ei avaldata.

Uuenduse kokkuvõte: **LOE_MIND_MUUDATUSED.md**. Jõudlus ja muudetav mälupiir: **JOUDLUS_JA_MALUPIIR.md**. Eraldi omaniku generaator on `Calculaator_Litsentsigeneraator.zip` paketis. Brauser, kasutajad ja litsentsi aktiveerimine: **server/WEB_JA_LITSENTS.md**. Windowsi ehitus ja päris käivituskontroll on veel vajalikud. Nüüd töötab 30-päevane prooviperiood; pärast seda nõutakse kehtivat litsentsi. Enne klientidele jagamist ühenda selle paketi avalik kontrollvõti omaniku generaatoriga.

---

# Calculaator

Lähtekood: `\\192.168.0.5\Toru(Dxf-geo)\Calculator_pooleli.zip` (2026-09-18), ilma build-väljundita.
Seotud uurimisprojekt: `..\FinEst_Steel_nest` (nestingu arhitektuur, mootorite võrdlus, benchmark'i protokoll).

## Ehitamine ja testid

```bash
dotnet build Calculaator.sln -c Release      # ehitab ka kõik testiprojektid ja tööriistad (lahenduse kaustad tests, tools)
tests\run-all.cmd Release                              # 21 komplekti; väljumiskood ≠ 0, kui build või mõni komplekt kukkus
dotnet run -c Release --project tests/Nesting.Regression    # + 2.7.17 lahendaja töökindlus võltslahendajaga (-- --robustness [lõigud]; -- --big-certificate [MB])
dotnet run -c Release --project tests/Input.Regression      # + 2.7.17 duplikaadiotsingu võrdsus ja ajapiir (300 sünteetilist detaili)
dotnet run -c Release --project tests/DrawingPrep.Regression    # 355 DXF-impordi kontrolli; -- --cleaner-checks: puhastaja teenustaseme kontrollid ilma WPF-ita (2.7.30)
dotnet run -c Release --project tests/CutTime.Calibration   # 4725 kuldvektorit 2.7.15-st, allikate järjekord, PAR-mudel, FIBER1, profiil, hinna teine käik; 2.7.17 PAR augureeglid
dotnet run -c Release --project tests/Monitor.Export        # Monitori xlsx kuldfailid (Golden\*.json), inimfaktori overload, IMonitorExporter
dotnet run -c Release --project tests/CuttingParameters     # LTT parser, boost-mudel, LST-import, profiil 2.7.15 kuldväärtus; 2.7.17 LST veerg id järgi
dotnet run -c Release --project tests/Machines.Config       # machines.json / settings.json, boost-võtmed, Seadete vahekaardi edasi-tagasi; 2.7.17 jõudluse seaded, masina laud
dotnet run -c Release --project tests/HumanFactor           # uus 2.7.16: human_factor.json, JobTime T1–T10, migratsioon, validaator
dotnet run -c Release --project tests/FinalCheck            # uus 2.7.16: lõppkontrolli reeglid REQ ja H1–H24, sõrmejälg, poliitika
dotnet run -c Release --project tests/Settings.Package      # uus 2.7.16: seadete pakett (eksport, import, diff, saladused, varukoopiad); 2.7.17 perf_* võtmed
dotnet run -c Release --project tests/Config.Upgrade        # uus 2.7.16: konfiguratsiooni uuendus, ConfigDefaults, profiilid JSON = tüübitud; 2.7.17 uuendus 2.7.16 → 2.7.17
dotnet run -c Release --project tests/Quote.History         # uus 2.7.16: pakkumiste andmebaasi uued veerud ja skeemi uuendus
dotnet run -c Release --project tests/Licensing             # Jüri 2.7.24–2.7.26 prooviaeg ja litsents ajutises kaustas (DPAPI masina ulatus); kasutaja HKCU võti jääb puutumata
dotnet run -c Release --project tests/Runtime.Policy        # Jüri: mälupoliitika, alamprotsess 1 GB tööobjektis (väljund jääb logisse, aknata)
dotnet run -c Release --project tests/LicenseServer         # Jüri: serveri litsents ajutises kaustas
dotnet run -c Release --project tests/Update2718            # Jüri 2.7.18 Core-loogika
dotnet run -c Release --project tests/Update2719            # Jüri 2.7.19 Core-loogika
dotnet run -c Release --project tests/Step.Import           # uus (STEP-import): võltstöötaja (Pythonit ei vaja), protokoll, krahh / tardumine / tühistamine, kaardistus, tekstid, Setup-Import.cmd;
                                                       # kui impordikeskkond koos OpenCascade'iga on (CALCULAATOR_STEP_PYTHON), jookseb ka päris töötaja ja Pythoni unittest (muidu SKIP)
python -m unittest discover -s tests\step_import        # uus (STEP-import): STEP-ekstraktori testid sünteetilistel STEP-idel (impordikeskkonna Pythoniga; OCP puudumisel jäetakse vahele)
dotnet run -c Release --project tests/Ui.Smoke         # iga leht/aken/kontroll laeb; jaotised ka failides tests/Ui.Smoke/*Smoke.cs (ISmokeSection); -- --only <tekst>
                                                       # 2.7.17: krahhilogimine ja seansi märgid, import, ümberjoonistus, olekutekst, „Jõudlus”, nestingu jooksu plokk (võltsmootor)
dotnet run -c Release --project tests/Nesting.Quality  # planeerija töö, jääk, kordulehed, automaatne aeg (≈ 2 min)
dotnet run -c Release --project tests/Nesting.Responsiveness  # anytime-vahetulemused, tulemusfaili lugemine pollimisel
dotnet run -c Release --project tests/Nesting.Benchmark -- 240
```

Reeglid (2.7.16, 2.7.17):

- `run-all.cmd` kasutab `--no-build`, seega peab iga uus testiprojekt olema `Calculaator.sln`-is **ja** `run-all.cmd` loendis
  (praegu 22: Nesting.Regression, Input.Regression, DrawingPrep.Regression, CutTime.Calibration, Monitor.Export, CuttingParameters,
  Machines.Config, Web.TwinLine, HumanFactor, FinalCheck, Settings.Package, Config.Upgrade, Quote.History, Licensing, Runtime.Policy, LicenseServer,
  Update2718, Update2719, Step.Import, Ui.Smoke, Nesting.Quality, Nesting.Responsiveness).
  **2.7.29 (15.10.2026): `dotnet build Calculaator.sln -c Release --no-incremental` 0 viga, 0 hoiatust; 22 komplekti, ~4530 kontrolli** (Ui.Smoke 1428, Nesting.Regression 481, Dxf.Import.Regression 355, FinalCheck 379;
  KONTROLL_JA_PIIRANGUD.md, „Praegune kontrolliseis — 2.7.29”). Esimesel täis run-all'il kukkusid koormatud arvutil kaks ajatundlikku kontrolli (Nesting.Regression robustness-kontroll piiriga 4 s, Nesting.Quality „L-paneelid ja ribad 20 tüüpi × 7, 45°: 20 lehte ≤ 19”); mõlemad komplektid rohelised korduskäigul.
  2.7.28 (13.10.2026): `dotnet build Calculaator.sln -c Release --no-incremental` 0 viga, 0 hoiatust; kõik 21 komplekti läbivad** (4165 kontrolli, Ui.Smoke 1311;
  KONTROLL_JA_PIIRANGUD.md, „Praegune kontrolliseis — 2.7.28”). Nesting.Regression ja Nesting.Quality on ajatundlikud: run-all vajab rahulikku masinat.
  2.7.27 (08.10.2026): `dotnet build Calculaator.sln -c Release --no-incremental` 0 viga, 0 hoiatust; kõik 21 komplekti läbivad (KONTROLL_JA_PIIRANGUD.md, „Praegune
  kontrolliseis — 2.7.27”). Jüri 2.7.26 peal olid punased Ui.Smoke 17, CutTime.Calibration 20, CuttingParameters 4 ja Nesting.Quality 1 kontrolli (`analyys\jyri_2026-10-07\A_import.md`).
  (08.10.2026, 2.7.27: 3696 kontrolli, 21 komplekti)
  STEP-importiga 2.7.17 peal (07.10.2026): 3239 kontrolli, kõik läbivad (iganenud arv: Jüri 2.7.26 peal on teised komplektid)
  (05.10.2026, 2.7.17: 3093 kontrolli, 15 komplekti)
  (30.09.2026, 2.7.16: 2682).
- Testid ei tohi avada aknaid kasutaja ekraanile (2.7.17): komplekt, mis loob `App`-i ja pumpab dispetšerit, nullib `Startup`-is
  `_startupUri` (Ui.Smoke loob peaakna ekraanilt väljas, Nesting.Quality ei loo seda üldse); iga testi ja toote `ProcessStartInfo`
  konsooliprogrammile on `UseShellExecute = false`, `CreateNoWindow = true`. Nestingu lehte käivitavad testid suunavad logi ajutisse
  kausta (`AppLogger.SetLogDirectory` või `CALCULAATOR_LOG_DIR`), muidu kirjutaksid need kasutaja `app.log`-i ja tõendikaustu.
- `dotnet run` käivitab testiprogrammi väljaspool välist Windowsi tööobjekti (mõõdetud 02.10.2026): kui komplekt peab jooksma
  mälupiiriga, käivita selle exe otse (`tests\<komplekt>\bin\Release\net8.0*\<komplekt>.exe`).
- Komplektid peavad olema rohelised **nii kohalike proprietaarsete failidega kui ilma**: `CutTime.Calibration`, `CuttingParameters`,
  `Machines.Config` (ja build) kopeerivad `src\Calculaator.App\ConfigData\*.json` väljundisse, sh gitignore'itud `ltt_lst.json`,
  `bysoft_par.json`, `trutops_rules.json`, `cutting_parameters.json`, kui need tööpuus on. Testid eemaldavad laetud kohalikud tabelid või
  kasutavad sünteetilist sisu (CutTime.Calibration teatab „kohalik bysoft_par.json leitud (n rida) – testides eemaldatud”). Enne
  kontrolli „ilma” kustuta koopiad ka testide `bin\…\ConfigData` kaustadest.
- `tests\Monitor.Export\Golden\*.json` uuenevad ainult keskkonnamuutujaga `MONITOR_GOLDEN_UPDATE=1` (kirjutab lähtekausta). Kuldfailid ei
  sõltu lõikeaja mudelist (ajad on sisendis).
- TB Works 20 detaili kuldtest (`JYRI_LTT_GOLDEN_DIR`) jookseb profiiliga 2.7.15 ja peab jääma muutmata (|viga| mediaan 0,94 %).
- Ui.Smoke ja Nesting.Quality: ükski dialoog ega aken ei tohi testihostis avaneda – lõppkontrolli värav on aknata lehel passiivne
  (`FinalCheckGate.TestDecision` puudub → `true`), esimese käivituse impordiküsimus ja uuendusdialoog ei tohi ilmuda. Iga uus
  `Window`/`UserControl`/`Page` peab olema loodav parameetriteta konstruktoriga ilma failide ja võrguta; DataGridi arvuveergude
  redigeerimisvorming on täpne väärtus; veeru `MinWidth` katab päise teksti (Ui.Smoke kontrollib).
- Tööriistadel `tools\LttFromLst` ja `tools\BySoftParCache` on `--out` kohustuslik: vaikimisi repo `ConfigData`-sse ei kirjutata.

Arvude sisestus (`Core/Common/NumberInput`, sõltumata Windowsi keelest): `,` ja `.` on mõlemad komakoht
(`0,18` = `0.18`), tuhandeid võib eraldada ainult tühikuga (`1 500`), mitu eraldajat (`1.500,5`) lükatakse tagasi,
täisarvus (kogus) koma/punkti ei lubata. Vigane väli muutub punaseks ja väärtust ei kasutata.
Kalkulatsiooni tabelis muudavad `+`/`-` kogust ainult aktiivses Kogus lahtris, mitte lahtrisse kirjutades.

Pythoni joonise-import: pärast buildi ava vasakult **Joonise puhastaja → Paigalda impordimootor** või käivita väljundkaustas `Setup-Import.cmd` (Python 3.11–3.13). PDF-i ja pildifailide kontuuride tuvastamine vajab neid sõltuvusi; CAD-failide tavapärane DXF/BOX import töötab eraldi. **STEP-tugi lehtmaterjalile** on selle impordimootori valikuline komponent: programmi kaustas **`Setup-Import.cmd step`** (nupp „Paigalda impordimootor” STEP-komponenti ei paigalda; vt „STEP import lehtmaterjalile”). `Setup-Import.cmd` on LF-reavahetusega (nagu Jüri teised `.cmd` failid); kõik selle `goto` hüpped on LF-failis kontrollitud.

## Nestingu jõudlus

Benchmark: leht 3000×1500, vahe 5, serv 5, 3 detailitüüpi (6 auguga plaat, L-detail, auguga ketas).

| Versioon | 15 det. 45° augud | 30 det. 45° augud | 60 det. 45° augud | 30 det. 90° augud | 30 det. 45° ilma aukudeta |
|---|---|---|---|---|---|
| Algne heuristika (2026-09-18) | 10,5 s | >240 s | >240 s | >240 s | 170,7 s |

Peamised põhjused: kandidaatpositsioonide plahvatus (`NestingService.Candidates`), sorteerimata kandidaadid,
O(Va·Vb) kokkupõrkekontroll allokatsioonidega (`NestGeometry.Conflicts`), 5° kaaretükeldus + augud kontrollis,
täis lehtede korduv proovimine, 5 järjestikust läbimist.

PackingSolver (4 detailitüüpi: lisaks kolmnurk; kõik tulemused läbisid `NestGeometry` kontrolli):

| Leht | Detaile | Samm | Aeg | Lehti | Kasutus |
|---|---|---|---|---|---|
| 3000×1500 | 40 | 45° | 0,8 s | 1 | 12,8 % |
| 3000×1500 | 160 | 1° | 1,9 s | 1 | 51,3 % |
| 1500×1000 | 80 | 45° | 8,7 s | 2 | 38,5 % |
| 1500×1000 | 160 | 1° | 2,7 s | 2 | 77,0 % |
| 1500×1000 | 400 | 1° | 27,1 s | 5 | 77,0 % |

Pärast jäägiga eesmärki (2026-09-19, `-- ps 120`, 3000×1500): 40 det. 45° 3,1 s, 160 det. 1° 4,0 s, 400 det. 1° 7,3 s
(2 lehte). Ühe lehe tööd kestavad nüüd paar sekundit kauem, sest viimane leht lükatakse kokku (vt „Nestingu kvaliteet”).

## Nestingu reeglid (1. etapp, 2026-09-18)

- **Üks jäik teisendus** (`Core/Geometry/PartPlacement`): kohalik kontuur → peegeldus → pööre vastupäeva → nihe.
  Seda kasutavad mootor, kontroll, lõuend, lehtede eelvaated, käsitsi muutmine ja XML-eksport. Geomeetriat ei skaleerita.
- **Sõltumatu kontroll** (`Core/Geometry/NestValidator`): leht ja servavaru, tegelik eukleidiline vahe (täpselt 5 mm on lubatud),
  lubatud nurgad. Rikkumisel eemaldatakse võimalikult vähe detaile; kogu tulemust ei visata ära.
- **Lubatud nurgavahemikud**: detailil veerg „Nurgad” (nt `0±25; 180±25`), nestingu lehel vaikimisi väli „Nurgad”.
  Tühi = kõik nurgad. Kandidaatnurgad (`NestAngles`) jäävad vahemike sisse ja sisaldavad otspunkte.
- **Ava keeld detailil**: veerg „Avadesse”; kehtib koos üldise seadega „use_hole_nesting”.
- **Anytime**: iga lahendaja parem tulemus kontrollitakse ja näidatakse kohe. „Kasuta parimat (x/y tk)” (Esc) lõpetab ja
  jätab parima alles; enne esimest paigutust on nupp „Katkesta”. F5 arvutab uuesti, Ctrl+F5 / Shift+F5 = „Täpsem nesting”. Koguaeg kuni 5 min (valik: automaatne, 30 s, 1, 2, 5 min).
- **Peegeldus sisse/välja**: kalkulatsiooni tabeli veerg „Peegeldus” (detaili kaupa) ja nestingu reegel
  „Peegeldus – luba kõigil detailidel”. Lubatud, kui üks neist on sees; vaikimisi väljas. Kehtib mootorile,
  kontrollile ja käsitsi peegeldamisele; XML-eksport märgib `mirror_x`.
- **Käsitsi muutmine**: lohistamine, pööramine, peegeldamine, dubleerimine ja lisamine järgivad sama vahet,
  nurki ja peegelduse luba. Need on paigutuse enda reeglid (vt „Nestingu kvaliteet”, E), mitte välja hilisem väärtus.

Anytime-ajajoon (900 detaili, 1° samm, 3000×1500, 60 s): esimene täielik kontrollitud paigutus 4,9 s, lõpp 59,6 s.

## Nesting-mootor

- `PackingSolverNestingService` kutsub [PackingSolver](https://github.com/fontanf/packingsolver) irregular-lahendajat
  eraldi protsessina (`engines/packingsolver`, MIT; päritolu ja räsid `SOURCE.md`-s). Rakenduses `Engines\`.
- Pöörded: `NestAngles` — kuni 8 nurka proovitakse kõik; peenem samm (nt 1°) annab 0/90/180/270 + kumera
  ümbrise pikimate servade joondusnurgad, ümardatud sammule.
- Automaatne ajalimiit materjaligrupi kohta sõltub koopiatest, pööretest, tippudest ja lehtede arvust (vt allpool, C);
  `TimeLimitSeconds` annab soovi korral fikseeritud limiidi koopiate arvu järgi. Kogu töö kuni 5 min.
- Iga tulemus kontrollitakse `NestGeometry`-ga (leht, servavaru, vahe; tolerants 0,01 mm). Solveri skoor ei ole tõend.
- Kui exe puudub, kasutatakse vana `NestingService`-i (2.7.17: ajalimiidi lõpus tagastab seni paigutatu ja põhjuse).
- 2.7.17 (paljud detailid, mitu lehesuurust; `analyys\nest_crash_2026-10-01\aruanded\solver.md`): augud, kuhu ükski sama töö detail
  pindala, kumera katte läbimõõdu ja vähima laiuse järgi mahtuda ei saa, lahendajale ei lähe (`DropUselessHoles`; kontroll käib
  endiselt päris kontuuridega); mitme lehesuurusega puuotsing + järjestikune seljakotiotsing (`SeveralSizes`), suur komplektitöö
  (≥ 3000 koopiat) kõigepealt ühe komplektina; lahendaja võib lõpetada pärast tähtaega (ootus 15–120 s); tulemusfail loetakse
  voona; `NestOutcome.EndReason` / `EndReasonText` ütleb, miks tulemus on tühi või poolik. Lahendaja käib Windowsi tööobjektis
  (`KILL_ON_JOB_CLOSE`, protsessi mälulagi), mälu jälgitakse 250 ms järel (piir `NestRequest.SolverMemoryLimitMb`, automaatne =
  `PerformanceSettings.AutoMemoryLimitBytes`: väiksem kahest – 50 % RAM-ist või vaba − 1 GB –, vähemalt 2 GB 8 GB+ arvutis),
  `--memory-limit` (80 % piirist) ≥ 200 koopiaga töödel. `NestRequest.Diagnostics` (read), `FailedRunDir` (tõendid),
  `SolverPriority`, `SolverAffinityMask` (lahendajal lõimede arvu võtit ei ole), `HeartbeatSeconds`. Mootori „bad allocation”
  (std::bad_alloc, väljumiskood 1) ja 0xC0000017 on `MemoryLimit`; `NestOutcome.RescuedFrom` ütleb, et terviklik paigutus on
  ühe komplekti kordus pärast põhiotsingu mälupiiri / mootori vea / loetamatu tulemuse; lahendaja lõpureal on teenuse enda
  lõpetatud jooksul `exit=killed` (päris väljumiskood kuueteistkümnendas).
- 2.7.29 **mootori kokkukukkumise ümbertöö** (`RunSolverAsync` → `RunSolverOnceAsync`): sõltumatu kontroll leidis (ka 2.7.28-s), et lahendaja kukub kokku (väljumiskood
  0xC00000FD = pinu ületäitumine, ka 0xC0000005 = juurdepääsurikkumine ja 1: „face area is not positive”) ühesuguste ketastega (Ø20–70, 90 tippu, ≥ 20 koopiat, vahe 10, pööramine 90° / 45°) ja ühtegi detaili ei paigutata
  (`NestEndReason.EngineExit`). Kui jooks lõpeb nende kooditega ilma ühegi paigutatud detailita, käivitatakse sama rühm uuesti kuni `EngineRetries` = 3 korda lahendajale antud
  muudetud sisendiga: (1) ja (2) `WithExtraVertices`: iga välisjoone pikimasse serva (mille uued servad ei puuduta ühtki teist serva) lisatakse üks tipp, mis lükatakse serva VÄLJAPOOLE
  `RetryBumpMm` = 0,05 mm (teine katse 0,1 mm, kuni 15 % servast); (3) `WithoutHalfTurnAngles`: päris kontuurid, lubatud nurkadest ainult 0–179° (kaks pooleringi võrra erinevat nurka, 0° ja 180°, annavad lahendajale ketta ja ristküliku
  puhul sama orientatsiooni kaks korda ja lahendaja kukub nendega kokku; ainult 0°, 0° + 90° või 0°, 45°, 90°, 135° puhul ei kukkunud ükski mõõdetud ketas). Muudetud kontuur sisaldab alati päris kontuuri (kunagi väiksem ei ole), nurgad on lubatud
  nurkade hulgast; augud jäävad endiseks. Lahendaja tulemus loetakse ja kontrollitakse edasi PÄRIS kontuuride ja vahe reegli vastu (`CertificateReader` ja `NestValidator` saavad algsed `ItemType`-id), seega ümbertöö ei nõrgenda kontrolli;
  tipu-katsetel võib vahe ühes kohas olla kuni 0,1 mm suurem. Katset, mis lahendajale midagi ei muudaks (ükski serv ei sobi; ei ole nurka ≥ 180°), ei tehta. Järgmist katset proovitakse ka siis, kui lahendaja lõppes katses mõne teise koodiga
  ja ühtegi detaili ei paigutatud. Ümbertööd ei tehta, kui kokkukukkumine nähti alles pärast max(30 s, 25 % jooksu ajapiirist) või kui katsetatud on peatatud / tühistatud; kui ükski katse ei aita, jääb esimese
  jooksu tulemus ja senine teade. Diagnostika: „solver retry 1/3: kind=… (90 -> 91 vertices, one vertex 0.05 mm outside the edge)“, „… (4 -> 2 angles)“ ja „… did not crash this time, N/M parts placed“. Tavatöös
  ümbertööd ei ole (kood käivitub ainult pärast sellist kokkukukkumist). Lahendaja käivitatakse veateate aknata (`StartWithoutCrashDialog`: `SetErrorMode(SEM_NOGPFAULTERRORBOX | SEM_FAILCRITICALERRORS)` ainult `Process.Start` ajaks,
  laps pärib; väljumiskood on sama): Windowsi veateate aruandlus hoidis kokkukukkunud lahendajat 5–20 s elus, nüüd on väljumiskood nähtav 0,2–0,8 s pärast (mõõdetud peidetud töölaual). Kaootiline sõltuvus kontuurist:
  ketaste maatriksis (Ø25–70 × 24 / 40 koopiat × 90° / 45°) kukkus 24 tööd 28-st kokku, tipu-katsed päästsid neist 4, koos nurkade-katsega kõik 24. Test: `Nesting.Regression`
  `DiscCrashRetry.cs` (`--disc-retry`; kontuuri geomeetria, võltslahendaja katsed, probe'i juhtumid enne 0 detaili / pärast kõik paigutatud ja valideeritud, tavatöös ümbertööd ei ole), mõõtja `DiscCrashProbe.cs` (`--disc-crash`).
- 2.7.27 **lehe säästmise otsing** (`SolveGroupAsync`, `SaveSheetWorthTrying` / `SaveSheetArguments`): ühe lehesuurusega grupp, kõik detailid
  paigas, ≥ 2 lehte, vähim kasutatud leht ≤ 50 % pikkusest ja detailide oma pindala mahub n−1 lehele → kohe pärast põhiotsingut üks
  mootorijooks kõigi detailidega (`--optimization-mode not-anytime`, üks peen SVC läbikäik, sihtpindala n−1 lehte); pikad detailid saavad
  ainult lubatud nurgad, mille all nad seisavad üle lehe (`AcrossVariant`; keelatud nurki ei lisata). Vastu võetakse ainult rangelt parem
  (`Better`, 2 % viik). Esimest paigutust oodatakse max(10 s, 30 % venituse jäägist), lehte säästmata paigutusest ei loobuta enne 10 s.
  Jüri 40 % reserv on eemaldatud; tema hõredate lehtede järelotsing jääb tagavaraks (pärast säästetud lehte või kui säästetavat lehte pole –
  ainult viimase lehe lühendamine ≤ 10 s; pärast kannatuse lõppu ja tulutut säästmist vahele; muidu terve). Diagnostika „save sheet: …”,
  „sparse sheets: …”. `SaveSheetSearch = false` lülitab otsingu välja (testid). TB Works 20 detaili × 5, 3000×1500: 15 → 14 lehte.
- 2.7.27 **L9**: mitu lehesuurust lähevad mootorile vaikimisi suurimast väiksemani (`NestRequest.KeepSheetOrder = false`; diagnostika
  `engine_order=[…] (largest first)`), ka brauserivaates ja varuväärtustes. Nestingu lehe „Prioriteet” vaikevalik on „Suurim esimesena”
  (ka XAML-is); „Peamine esimesena” ja „Väikseim esimesena” saadavad `KeepSheetOrder = true`. Projekti avamine (`NestPage.ApplyProjectSheetPriority`):
  2.7.17 ja vanema faili (ülemisel tasemel puudub `SelectedMaterialFilm`) „PrimaryFirst” on tolle aja vaikeväärtus → „LargestFirst”;
  2.7.18+ faili „PrimaryFirst” ning kõigi failide „SmallestFirst” / „LargestFirst” on kasutaja valik ja jäävad; tühi / tundmatu → „LargestFirst”.
- Nestingu leht (2.7.17): app.log-i „RUN START #n Start: …” enne arvutust, teenuse read „#n +t s …”, „RUN END #n (tulemus, aeg)”;
  tõendikaust `Logs\nest_failed_<aeg>` (alles `perf_failed_runs_keep`, 0 = uusi ei salvestata ja olemasolevaid ei kustutata);
  päästetud tulemuse märge olekureal ja RUN END real (`NestRunReport.RescueNote`); Seaded → „Jõudlus” piirid lähevad igale jooksule
  (`PerformanceApplier.NestMemory`/`NestLimits`, `Services\NestRunReport.cs` tekstid).

## Nestingu kvaliteet (planeerija tagasiside, 2026-09-19)

Tagasiside päris tööst (leht ≈ 3000×1500, pikad sälkude/keeltega paneelid laiusega ≈ 640 ja 520 mm): esimesed lehed
ideaalsed, viimased laiali; püsti pöörates mahuks 5; kahe laiusega teeks korduvad lehed (520 × 3 + 640 × 2 lehel).
Omaniku eesmärk, leksikograafiline: 1) kõik detailid paigas; 2) vähim lehtede pind (ühe formaadiga = vähim lehtede arv);
3) sama lehtede arvu juures vähim materjal viimasel lehel: detailid lehe ühte otsa, ülejäänu üks kasutatav jääk
(täiskõrge riba). Planeerijad eelistavad korduvaid lehti (sama paigutus N korda), kui need lehti juurde ei maksa.

**A. Viimane leht kompaktseks, jääk üheks ribaks**

- Ühe lehesuurusega grupp lahendatakse PackingSolveri eesmärgiga `bin-packing-with-leftovers` (enne `bin-packing`).
  Lahendaja võrdlus (`src/irregular/solution.cpp`, commit 9bfb943): esmalt lehtede arv, siis viimase lehe jäägi väärtus,
  nii et lehtede arv ei kasva. `leftover_mode` (JSON `parameters.leftover_mode`, ka `--leftover-mode`) on jäägi kuju:
  `left` = lehe pind − `x_max`·H (detailid X = 0 poole, jääk täiskõrge riba X lõpus), `bottom` = täislaiune riba üleval,
  vaikimisi `bottom-left` = pind − `x_max`·`y_max` (detailid nurgas, jääk L-kujuline). Katse, 20 ruutu 100×100 lehel
  3000×1500: vaikimisi plokk 530×425 mm, `left` x_max 215 mm (täiskõrged tulbad), `bottom` y_max 110 mm.
- Valitud `left` (lehe pikk külg X-is; püstisel lehel `bottom`): jääk on täiskõrge riba pika külje lõpus. Andmed toetavad
  seda: ajaloolistes plaanides on jääk parempoolne riba, tihedad lehed eespool ja jääk viimasel lehel
  (`..\FinEst_Steel_nest\research\learning-analysis-2026-09-18\design.md` A5–A7: viimaste plaanide mediaantäituvus 0,44 vs teistel 0,70; jäägilõige ≈ 350 mm ribast alates).
- Mõõdetud sama ajaga (8–15 s): kõigil katsetöödel sama lehtede arv kui `bin-packing`-uga ja viimane leht lühem,
  vähim kasutatud leht (kasutatud pikkus): 14×520 + 9×640 paneeli 5 lehte, 1585 mm (bin-packing 2590 mm);
  160 segadetaili 1 leht, 1969 mm (3000 mm); 400 segadetaili lehel 1500×1000 5 lehte, 1385 mm (1500 mm). Esimene
  lahendus tuleb sama kiiresti (0,1–3,8 s; masina koormusest tulenev hajuvus on sama suur).
- `bin-packing` lõpetab ise, kui lehtede arv on tõestatult vähim; jääki parandav lahendaja ei lõpeta. Teenus lõpetab,
  kui lehtede pind on pinnapiiril ja viimane leht on oma alampiiril (osade pind, mis teistele lehtedele ei mahu, ja kitsaim
  lubatud jälg) või pole 1,5 s (ja veerand ajast) lühenenud.
- `open-dimension-x` (ühe lehe pikkuse minimeerimine) töötab samuti, lehe laius jääb ülempiiriks. Mitme lehesuurusega
  töö jääb `variable-sized-bin-packing`-uks (see hindab lehtede hinda, mitte viimast lehte); seal pakitakse vähim
  kasutatud leht lõpuks eraldi uuesti (üks leht, `left`), kui see lühemaks jääb.
- Lehed on järjestatud kasutatud materjali järgi, vähim kasutatud (jäägiga) leht viimane.
- Automaatrežiimis otsitakse kauem (kannatlikkus ×2, kuni 2× automaatne aeg), kui viimane leht on peaaegu tühi
  (≤ 25 % lehest) ja kõigi detailide pind mahuks lehe võrra väiksemale arvule ≤ 85 % täituvusega: 80 segadetaili 45°
  lehel 1500×1000 annab 1 lehe (enne 2 lehte, teisel lehel 9 detaili).

**B. Korduvad lehed (homogeenne variant)**

- Pärast segapaigutust (see on kohe näha) proovitakse detailitüüpe, mis üksi täidaksid vähemalt poole lehest (≥ 2 tk):
  knapsack ainult selle tüübiga annab, mitu lehele mahub (c); floor(kogus / c) lehte on üks paigutus `RepeatCount`-iga,
  ülejäänud detailid nestitakse segamini (samuti jäägiga). Mitme lehesuurusega valitakse tüübile parima täituvusega leht.
- Valik: rohkem paigutatud → vähem lehtede pinda → vähem materjali viimasel lehel → vähem erinevaid paigutusi. Viimase
  lehe erinevus alla 2 % lehe pinnast (3000 mm lehel 60 mm, `TailTieShare`) loetakse viigiks: siis otsustab paigutuste
  arv, sama arvu korral lühem viimane leht (pikemat viimast lehte võetakse ainult vähemate programmide eest) ja täieliku
  viigi korral võidab korduvate lehtedega variant. Nii ei kaotata jäägist märgatavat materjali ühe programmi pärast:
  14×520 + 9×640 juures annaks tüübipõhine variant viimasele lehele ≈ 2755 mm, segapaigutus 1585 mm – see jääb.
  Planeerija mustrit (3×520 + 2×640 lehel) lahendaja ei korda; ta leiab oma korduva segamustri, 3×640 + 2×520 lehel,
  lõigatud 3 korda: 3× [3×640 + 2×520], 1× [5×520], 1× [3×520]. Viimane leht on siis 1585 mm (planeerija mustriga
  4 lehte + viimasel 2×520 + 1×640 = 1705 mm).
- Kordulehtede kandidaadi korral lõpetab segapaigutus tavaliselt 60 % grupi ajast (`MixedShare`), variant saab ülejäänu.
  See on pehme piir: kui esimest paigutust selleks ajaks pole, otsib segapaigutus edasi kuni grupi aja lõpuni, nii et
  grupp ei jää aja olemasolul paigutuseta (1200 segadetaili, täisaeg 4–5 s: enne osal käivitustel 0/1200 paigutatud,
  nüüd igal käivitusel 1200/1200).
  Kui variandile jääks alla 2 s (grupi aeg alla 5 s), aega ei jagata ja segapaigutus kasutab kogu aja. Variant
  jäetakse vahele, kui ta ei saa võita (`VariantMayWin`: rohkem lehtede pinda; sama pinnaga viimase lehe alampiir üle
  viigi pikem; viigi piires mitte vähem paigutusi). Näidatakse ainult vähemalt sama head paigutust; „Peata” ja
  katkestus kehtivad igas sammus.

**C. Automaatne aeg materjaligrupi kohta**

T = max(3 + 0,05·n; 4 + 0,04·n + 0,1·O + 0,4·V/1000 + 1·L + 2,5·min(K; 4) + 0,2·P/1000), kuni 60 s (kogu töö endiselt kuni 300 s;
kannatlikkus ja pinnapiiril lõpetamine samad). n = koopiad, O = orientatsioonid (tüübid × lubatud kandidaatnurgad,
peegeldusega ×2), V = tippe tüüpide peale, L = lehti detailide ümbritsevate ristkülikute järgi (detaili ja lehe suhe ×
koopiad), K = kordulehtede kandidaadid, P = paigutatavad tipud (Jüri 02.11: koopiad × tipud, mootorile lihtsustatud kontuuriga;
143 hammasratast à 182 tippu → 14,5 s asemel 19,7 s). Esimese lahenduseni kuluv aeg sõltub eelkõige orientatsioonidest ja tippudest,
mitte koopiatest: 30 tähekujulist tüüpi (592 orientatsiooni, 150 tk) andis vana ajaga (10,5 s) mitte ühtegi paigutust.
Kalibreerimine (`tests/Nesting.Quality -- calibrate 60`, täisaeg 60 s, ilma kordulehtedeta):

| Töö | n | O | V | L | K | vana auto s | uus auto s | esimene paigutus s | lõplik lehtede arv s | viimane paranemine s | lehti |
|---|---|---|---|---|---|---|---|---|---|---|---|
| paneelid 14×520 + 9×640, 90° | 23 | 8 | 56 | 4,1 | 2 | 4,2 | 14,9 | 0,5 | 0,5 | 0,5 | 5 |
| paneelid 12×520 + 12×500, 90° | 24 | 8 | 56 | 3,9 | 2 | 4,2 | 14,7 | 0,4 | 0,4 | 0,4 | 5 |
| ristkülik 100×50 ×5 | 5 | 4 | 4 | 0,0 | 0 | 3,2 | 4,6 | 0,4 | 0,4 | 0,4 | 1 |
| paneelid 40×520 + 30×640, 1° | 70 | 8 | 56 | 12,7 | 2 | 6,5 | 25,3 | 1,2 | 1,2 | 1,2 | 14 |
| kammid 1400×300 40 sälku ×24 | 24 | 4 | 324 | 2,3 | 1 | 4,2 | 10,3 | 0,4 | 0,4 | 0,4 | 3 |
| kammid 3 tüüpi ×10, 90° | 30 | 12 | 532 | 2,4 | 2 | 4,5 | 14,0 | 0,5 | 0,5 | 0,5 | 3 |
| hammasrattad R600 ×6 | 6 | 4 | 512 | 2,0 | 1 | 3,3 | 9,3 | 0,5 | 0,5 | 11,1 | 3 |
| hammasrattad 5 tüüpi ×6 | 30 | 20 | 1960 | 2,2 | 1 | 4,5 | 12,6 | 1,0 | 1,0 | 49,3 | 3 |
| segu 4×40, 1°, 3000×1500 | 160 | 24 | 589 | 0,8 | 0 | 11,0 | 13,9 | 1,4 | 1,4 | 2,3 | 1 |
| segu 4×100, 1°, 1500×1000 | 400 | 24 | 589 | 6,3 | 4 | 23,0 | 38,9 | 1,4 | 1,4 | 9,5 | 5 |
| segu 4×20, 45°, 1500×1000 | 80 | 32 | 589 | 1,3 | 0 | 7,0 | 11,9 | 0,5 | 11,6 | 11,6 | 1 |
| äärikud 12 tüüpi × 4, 1° | 48 | 48 | 8640 | 1,4 | 0 | 5,4 | 15,5 | 1,1 | 1,1 | 37,5 | 2 |
| tähed 30 tüüpi × 5, 1° | 150 | 592 | 615 | 1,8 | 0 | 10,5 | 60,0 | 23,3 | 23,3 | 29,4 | 2 |
| äärikud 60 tüüpi × 4, 1° | 240 | 240 | 43200 | 4,4 | 0 | 15,0 | 59,3 | 10,1 | 22,5 | 22,5 | 5 |
| L ×400, 90° | 400 | 4 | 6 | 2,0 | 1 | 23,0 | 24,9 | 0,5 | 0,5 | 15,1 | 2 |
| segu 4×300, 1°, 3000×1500 | 900 | 24 | 589 | 5,1 | 3 | 48,0 | 55,2 | 2,7 | 2,7 | 18,6 | 4 |

O = orientatsioonid, V = tipud, L = lehti ristkülikute järgi, K = kordulehtede kandidaadid. Uus eelarve katab esimese
paigutuse ja lõpliku lehtede arvu kõigil töödel; vana ei andnud tähtedele ühtegi paigutust ja 60 äärikutüübile 6 lehte
5 asemel, 45° segul 2 lehte 1 asemel. Viimase lehe lühendamine võib jätkuda kauem (hammasrattad, äärikud) – selleks on
valikud „1 min” … „5 min”. Automaatrežiimis lõpetab grupp ka varem (kannatlikkus, vaikimisi 10 s; pinnapiir).

Jüri 02.11 (143 hammasratast, 18 kaarega detail: grupi 14,5 s lõppes ilma paigutuseta, 285 s eelarvest jäi kasutamata):
- Mootor saab lihtsustatud kontuurid (`SolverOutline`: ainult osa detaili enda tippudest, kõrvalekalle 2,5 % vahest,
  0,1…0,25 mm; hammasratas 513 → 154 tippu) ning vahe + 2 × kõrvalekalle ja servavaru + kõrvalekalle, nii et päris kontuuride
  vahe ja servavaru ei lähe alla nõutu; paigutus loetakse ja kontrollitakse päris kontuuridega. Alla 1 mm vahega (TwinLine'i
  kiir), alla 20 % tippude võiduga või kui detail mahub lehele ainult täpselt servavaru piires, kontuure ei lihtsustata.
- Automaatse aja korral ootab grupp, millel pole oma aja lõpuks paigutust, esimest paigutust kuni kogu töö eelarve lõpuni
  (järgmiste gruppide automaatne aeg ja 1,5 s jäävad alles; väike töö ≤ 50 tk kuni oma 48 s piirini); kaardil „otsin esimest
  paigutust… N s”. Esimese paigutuse järel kehtivad tavalised piirid. Stopp töötab kohe.
- Kui ka siis paigutust pole (ja Stoppi ei vajutatud), paigutatakse grupi detailid ümbritsevate ristkülikutena ridadesse
  (`RowFallback`, alati kehtiv) ja olekurida märgib, et kasutati lihtsat paigutust.

**Kiire nesting ja „Täpsem nesting” (Jüri 02.11)**

Esimene nesting (nupp, automaatne nesting, partiid) on vaikimisi kiire (`NestRequest.Quick`): esimene kehtiv paigutus
umbes 10 s jooksul (kõva lõpp 10 s, mootori otsing 8 s, kannatlikkus 2 s – `QuickCapSeconds`, `QuickSearchSeconds`, …).
Mootor saab ainult nurgad 0° ja 180° (90°/270° ainult, kui detail nii ei mahu; kasutaja piiranguid ei laiendata), peegelduseta
ja jämedama kontuuriga (5 % vahest, kuni 0,5 mm, sama kompensatsioon). Kui lehe täitvad tüübid katavad suurema osa
eksemplaridest, tuleb üks leht mustrina ilma mootorita – ruudustik, 0°/180° paarid või nihutatud read (päris kontuuridega
kokku lükatud), kasutaja lubatud täisnurkadega – või lühikese knapsack-otsinguga (kumb mahutab rohkem), see korratakse ja
ülejäänu nestitakse segamini; 143 hammasratast: 84 + 59 = 2 lehte 6000×2500 (ristkülikute ruudustik 3 lehte), ≈ 1–4 s.
Aja lõpus paigutamata detailid lähevad ridadesse. „Täpsem nesting” (parempoolne paneel, „Nestingu loogika” all) on senine
täis otsing kasutaja pööramise, reeglite ja „Arvutusajaga”; kiire paigutus jääb jooksu ajaks ekraanile ja asendub ainult
vähemalt sama hea tulemusega. Reeglid → Täpsem → „Esimene nesting: Täpne” teeb alati täis otsingu (`nest_first_mode`).

**D. Jäägi näitamine**

- `SheetRemnant.Of(sheet, gap)` (Core): kasutatud pikkus = kaugeim detaili jälg lehe pikal küljel + vahe (lõikejoon),
  jääk = ülejäänud täiskõrge riba. `NestOutcome.Remnants` (iga lehe kohta), `NestOutcome.Stage` („S355 3 mm: 5 lehte,
  3 paigutust, viimane leht 1585 mm, jääk 1415×1500 mm”), `NestProgress.Stage` („S355 3 mm · jääk 1415×1500 mm”).
- Nestingu leht: olekurida („leht #5: kasutatud 1585 mm, jääk 1415×1500 mm”), lehtede nimekiri („Kasutatud 1585 mm ·
  Jääk 1415×1500 mm”), lõuendil viirutus lõikejoonest ja jäägi mõõdud.

**E. Käsitsi muutmine paigutuse reeglitega**

- `NestOutcome.Rules` on reeglid, millega paigutus tehti ja kontrolliti. Leht hoiab neid paigutuse juures: lohistamine,
  nooleklahvid, pööramine, peegeldamine, dubleerimine, salvest lisamine ja kompaktimine kasutavad paigutuse vahet, aari,
  nurki, auke ja peegelduse luba, mitte välja hilisemat väärtust. Välja muudatus kehtib järgmisel „Arvuta” korral.
- Projekti fail salvestab `LayoutRules`; vanas failis kasutatakse salvestatud välju. „Tühjenda” unustab reeglid (siis
  kehtivad väljad, nagu enne esimest nestingut).

**Enne / pärast** (automaatne aeg, sama masin, teised agendid jooksid samal ajal; enne = fa18db3):

| Töö | Lehti | Detaile | Vähim kasutatud leht (kasutatud pikkus) | Jääk pärast | Erinevaid paigutusi (detaile × kordusi) | Esimene kontrollitud | Kokku |
|---|---|---|---|---|---|---|---|
| paneelid 14×520 + 9×640, 90° | 5 → 5 | 23/23 → 23/23 | 2590 → 1585 mm | 1415×1500 mm | 3 (4×2, 5×1, 5×2) → 3 (5×3, 5×1, 3×1) | 0,2 → 0,6 s | 0,3 → 4,3 s |
| paneelid 14×520 + 9×640, 1° | 5 → 5 | 23/23 → 23/23 | 2590 → 1585 mm | 1415×1500 mm | 3 (4×2, 5×1, 5×2) → 3 (5×3, 5×1, 3×1) | 0,2 → 0,4 s | 0,2 → 4,1 s |
| paneelid 7×520 + 5×640, 90° | 3 → 3 | 12/12 → 12/12 | 1585 → 1060 mm | 1940×1500 mm | 3 (4×1, 5×1, 3×1) → 3 (5×1, 5×1, 2×1) | 0,2 → 0,4 s | 0,2 → 2,5 s |
| paneelid 23×520, 90° | 5 → 5 | 23/23 → 23/23 | 1585 → 1585 mm | 1415×1500 mm | 2 (5×4, 3×1) → 2 (5×4, 3×1) kordulehed | 0,8 → 0,8 s | 4,3 → 10,3 s |
| paneelid 23×520, 1° | 5 → 5 | 23/23 → 23/23 | 1585 → 1585 mm | 1415×1500 mm | 2 (5×4, 3×1) → 2 (5×4, 3×1) kordulehed | 0,8 → 0,8 s | 4,2 → 10,3 s |
| paneelid 12×520 + 12×500, 90° | 5 → 5 | 24/24 → 24/24 | 2030 → 2070 mm | 930×1500 mm | 4 (5×2, 5×1, 5×1, 4×1) → 3 (5×2, 5×2, 4×1) kordulehed | 0,4 → 0,4 s | 3,9 → 13,5 s |
| paneelid 14×520 + 9×640, ainult 0/180° | 6 → 6 | 23/23 → 23/23 | 2820 → 2820 mm | 180×1500 mm | 4 (4×2, 4×1, 4×2, 3×1) → 3 (4×3, 4×2, 3×1) kordulehed | 0,4 → 0,4 s | 3,9 → 10,8 s |
| segu 4×40, 1°, 3000×1500 | 1 → 1 | 160/160 → 160/160 | 3000 → 1969 mm | 1031×1500 mm | 1 → 1 (160×1) | 0,9 → 1,4 s | 0,9 → 4,4 s |
| segu 4×100, 1°, 1500×1000 | 5 → 5 | 400/400 → 400/400 | 1428 → 1253 mm | 247×1000 mm | 5 → 5 (72×1, 71×1, 73×1, 104×1, 80×1) | 1,6 → 1,0 s | 12,0 → 21,6 s |
| segu 4×20, 45°, 1500×1000 | 2 → 1 | 80/80 → 80/80 | 284 → 1495 mm | 5×1000 mm | 2 (71×1, 9×1) → 1 (80×1) | 0,9 → 0,9 s | 7,1 → 11,2 s |
| äärikud 12 tüüpi × 4, 1° | 2 → 2 | 48/48 → 48/48 | 2131 → 1397 mm | 1603×1500 mm | 2 (22×1, 26×1) → 2 (32×1, 16×1) | 1,7 → 1,1 s | 1,7 → 14,3 s |
| tähed 30 tüüpi × 5, 1° | 0 → 2 | 0/150 → 150/150 | – → 2150 mm | 850×1500 mm | – → 2 (94×1, 56×1) | puudub → 20,8 s | 10,3 → 37,2 s |

Vähim kasutatud leht = see, millelt jääk lõigatakse (kasutatud pikkus = kaugeim detail + vahe). 45° segutöö säästab
terve lehe (viimane leht on siis täis). 12×520 + 12×500 juures valiti kordulehtedega variant: 3 programmi 4 asemel,
viimane leht 40 mm pikem (viigipiir 60 mm). Aeg pikenes seal, kus pinnapiir ei tõesta lehtede arvu (paneelid: 5 lehte,
pinna järgi 4) – grupp ootab kannatlikkuse või eelarve lõpuni, parim paigutus on näha juba esimese sekundiga.
23×520 juures proovitakse kordulehtede varianti lõpuni (≈ 2 s kauem kui esimeses versioonis, 8,3 → 10,3 s): viimase
lehe pinnapõhine alampiir (3 paneeli ≈ 1480 mm) ei välista üle 60 mm lühemat viimast lehte. Tulemus on sama paigutus
(1585 mm, 2 programmi); täieliku viigi korral jääb korduvate lehtedega variant. Mõõdetud uuesti pärast ülevaatuse
parandusi (tests/Nesting.Quality, masina koormus 23–28 %); ülejäänud read ei muutunud mõõtmise hajuvusest rohkem.

Testid: `dotnet run -c Release --project tests/Nesting.Quality` (planeerija töö koopia, segatöö, jääk, automaatne aeg,
kordulehed, valiku ja vahelejätmise reeglid, segapaigutuse aeg enne esimest paigutust, viimase lehe uuesti pakkimine,
peatamine, nestingu lehe käsitsi muutmine); mõõtmine `-- measure [filter] [auto|sekundid]`. Käib ka `tests\run-all.cmd`-s.

## DXF import (2026-09-19)

- Tulemus on detaili tegelik geomeetria või selge diagnostika. Vaikimisi 100×100 detaili enam ei ole: geomeetriata
  fail annab vea, mis nimetab leitud objektid.
- Lugemine: AutoCAD 2000+ netDxf; R12/R13/R14 ja päiseta failid sisseehitatud ASCII-lugeja (LINE, ARC, CIRCLE, ELLIPSE,
  LWPOLYLINE/POLYLINE koos bulge'iga, SPLINE, INSERT/MINSERT koos pesastatud plokkide, pöörde, skaala ja peegeldusega).
  AutoCAD 2000+ ASCII-fail, milles on MINSERT-massiiv või silutud POLYLINE (PEDIT Spline/Fit), loetakse samuti
  sisseehitatud lugejaga, sest netDxf jätaks massiivist alles ühe koopia ja polüjoonest ainult raami. Sobituspunktideta
  silutud polüjoon arvutatakse raamipunktide järgi B-splainina. Toetamata geomeetria (REGION, 3DSOLID jne) raporteeritakse.
- Kõverad: kõõluviga ≤ 0,02 mm. Ülempiir 1024 lõiku kaare, ringi või ellipsi kohta (täisringil kehtib 0,02 mm kuni
  R ≈ 4,25 m, R 10 m juures ≈ 0,05 mm), splain kuni 16 384 punkti, fail kuni 1 000 000 tippu.
- Kontuurid: graaf ruumilise räsiga (sõlmed 0,01 mm). Topelt- ja kattuvad jooned ühendatakse, ristumised ja T-ühendused
  jagatakse, ≤ 0,25 mm otsad eemaldatakse ja ≤ 0,25 mm pilud suletakse. `Outlines` sisaldab ainult suletud kontuure.
  Avatud jooned lähevad lõikepikkusesse ja diagnostikasse; kui avatud joon ulatub suletud kontuurist välja, on detail
  blokeeritud ja nestingus kasutatakse ümbritsevat ristkülikut. Sama kehtib üksteist lõikavate suletud kontuuride kohta
  (kattuvad detailid, enda peale keerduv kontuur); sama kontuur teise tükeldusega kaks korda joonestatult on üks kontuur.
- Jõudlus: naabriotsing käib adaptiivse ruudustiku (tihedad kohad jagatakse veeranditeks) ja ümbritsevate ristkülikute
  indeksi kaudu, nii et töö kasvab kohaliku tiheduse, mitte faili ruudu järgi. Rangelt lineaarne see ei ole: sügavalt
  pesastuvad tahud vajavad graafi läbimist taseme kohta. Töö on piiratud; üle piiri annab import selge vea, mitte ei jää
  rippuma. Samas masinas üksi jooksutatuna: 3000×1500 leht 10 010 auguga 3,1 s (enne 11,3 s), kliendi joonis
  (87 381 LINE, tihe tekst) 3,4 s ja 0,35 GB (enne 266 s ja 10,2 GB), teine kliendi joonis
  1,9 s (enne 13,7 s).
- Kihid: välja jäetakse mõõt-, tekst-, painutus-, märgistus-, viirutus-, telje- ja raamikihid (nt DIM*, Z-DIMENSIONS,
  TEXT/TEKST, BEND*, *MARK*, ENGRAV*, RAAM, PIIR2, DrawingSheet, OtherObjectType, Defpoints) ning välja lülitatud või
  külmutatud kihid. Tundmatud kihid jäävad lõikeks, aga raporteeritakse. Kihi nimi on vihje, mitte tõend:
  - kui lõikekihtidel geomeetriat pole, loetakse lõikeks suletud kontuuriga kiht (raamikiht ainult siis, kui teist pole);
  - kui üksik suletud objekt mõõt- või tekstikihil (nt detaili välispiir kihil MÕÕDUD, augud kihil 0) ümbritseb kogu
    lõikegeomeetriat ja see näeb välja nagu augud ilma välispiirita (mitu kontuuri, ükski teise sees), loetakse
    objekt välispiiriks;
  - mõlemal juhul tuleb hoiatus. Muidu (üks kontuur või oma aukudega detailid, nt lehe paigutus Defpoints-raamis) jääb
    ümbritsev objekt välja, samuti hoiatusega. Mõõtjoontest kokku jooksev ring (Tekla „Dimension”) ei ole kunagi välispiir.
- Ühikud: kunagi ei skaleerita vaikselt. Kui $INSUNITS ei ole mm või puudub, näitab kalkulatsiooni ja nestingu leht ühe
  dialoogi, kus iga faili mõõt on millimeetritena ja päise järgi (ühikuta failil tollides). Vaikimisi mm; päise ühik
  on eelvalitud ainult siis, kui mm-mõõt on ebausutav (< 5 mm või > 12 m) ja päise järgi usutav. Millimeetritena
  kinnitatud faili uuesti ei loeta; teise ühiku korral loetakse, sest tolerantsid on millimeetrites.
- Import näitab edenemisakent (fail n / N) nupuga „Katkesta”, kui lugemine kestab üle poole sekundi.
- Leiud on kalkulatsiooni tabeli veerus „Import” (✓ / ⚠ Kontrolli / ⛔ Viga, vihjes kõik leiud) ja impordi järel ühes
  kokkuvõttes. Blokeeritud detailide nestingusse saatmine küsib kinnitust.
- Testid: `dotnet run -c Release --project tests/DrawingPrep.Regression` (2.7.30-ni `Dxf.Import.Regression`; sünteetilised netDxf-, R12- ja R14-failid,
  tulemus võrreldakse teadaoleva pindala, perimeetri ja mõõtudega).

## Paksust ei vali programm kunagi vaikimisi (2.7.28, Jüri 09.10.2026)

- **Põhimõte:** „paksus teadmata” = 0 (`Part.ThicknessMm` vaikimisi 0, varem 3) ja `SharedState.SelectedThicknessMm = null`, kuni operaator valib. Paksuse combo
  (`CbMaterialVariant`) jääb „— paksus —”, punase äärise ja vihjega „Vali paksus”; read näitavad paksuse veerus „—”, hind on 0 kuni valikuni.
- **Mis nullib valiku:** margi, rühma või seisundi vahetus (ainult kui uus väärtus erineb `SharedState`-ist, et konfi uuesti laadimine ja seadete muutus
  salvestatud paksust ei kustutaks). Salvestatud projekti ja pakkumise paksus taastub – see on andmed, mitte vaikevalik; vana projekt ilma paksuseta jääb valimata.
- **Kus 3 mm enam ei teki:** DXF, DWG puhastaja (PREPARED), nesti CAD-import ja käsitsi detaili dialoog, mitme detaili tuvastaja, PDF-hinnang ilma paksuseta,
  „Lisa rida”, STEP 2D pind (BOX ja STEP-i oma paksus jäävad). Toru seina paksus (`TubeDefinition`) ja `HomeViewModel` demoandmed ei kuulu siia.
- **Kaitsed:** lõppkontroll REQ annab paksuseta reale vea (rida nimetatud) ka siis, kui paksus on valitud; nestimine ja nesti XLSX/XML eksport peatuvad teatega
  „Mõnel real on paksus valimata” ka siis, kui lõppkontrolli küsimus on seadetes välja lülitatud (PDF ja DXF eksport väravat ei kasuta). H4 ei hoiata enam DXF-il valesti
  („detail 3”) ja failinime paksusemuster (`final_check.filename_patterns`) hakkab tööle.
- Testid: `Ui.Smoke` jaotised `ThicknessSmoke` ja `ThicknessAdversarialSmoke`, `FinalCheck` (+13).

## Joonise puhastaja ingliskeelses vaates (2.7.28, Jüri 09.10.2026)

- Hulgi- ja üksikpuhastaja dünaamilised tekstid (rea tulemus ja põhjus, hoiatused, olekurida, mõõtkava ja vaate valiku laused, vead) järgivad liidese keelt:
  `Services\DwgTexts.cs` (eestikeelsed mallid on võtmed, ingliskeelne tõlge `UiLanguage.Dwg2727.cs` sõnastikus `English2727DwgRows`, `DwgTexts.Fmt`).
  Eestikeelne vaade on baidi täpselt sama mis 2.7.27 (kuldne snapshot `tests\Ui.Smoke\Golden\dwg_texts_et.txt`, `dwg_texts_single_et.txt`).
- Jäävad eesti keelde: logiread (`[Puhastaja]`), väljundkaust ja failinimed, kalkulatsiooni veerg „Import” ja `SourceMeta` (`ImportDiagnostic.Message` / `ToString`),
  PDF-hinnangu `import_diagnostics`. Valmis read ei tõlgi ümber keele vahetusel (uus „Puhasta kõik” teeb); `preparation_stats` salvestub analüüsi hetke keeles.
- Infrastruktuur: `ImportDiagnostic.MessageEn` / `Text(keel)`, `DxfDimensionScale.MessageEn`, `Core\Common\BilingualText` (erindi ingliskeelne vaste). DWG teisenduse
  alamprotsess saab valikulise 6. argumendi (keel); vana 5-argumendi kuju töötab eesti keeles.
- Pythoni impordimootor (`tools\drawing_import\worker.py`, kui paigaldatud): päringu võti `"language": "en"` (`DwgTexts.WorkerRequest`) annab ingliskeelsed hoiatused ja
  vead; eestikeelne päring on endine. Test: `tests\drawing_import\test_worker_language.py` (Ui.Smoke jaotis `WorkerLanguageSmoke` käivitab selle Pythoniga, mis masinal on).
- Testid: `Ui.Smoke` `DwgTextsSmoke`, `DwgTextsSingleSmoke`, `DwgTextsAdvSmoke`, `DwgTextsAdvBranchSmoke`, `WorkerLanguageSmoke`.

## TwinLine (ühislõige): kahe detaili vahe = kiire laius (2.7.28, Jüri 13.10.2026; 2.7.29-s detaili kaupa, vt allpool)

Jüri sõnad: „Kui TwinLine on välja lülitatud, siis kehtib tavaline detaili vahe reegel. Ja kui TwinLine on sisse lülitatud, tuleb kahe detaili vahele arvestada 0,125 ehk kiire laius.”
(TwinLine = masina ühislõike režiim: kahe detaili vahel on üks ühine lõige.)

- **Lüliti, mitte vahe tuletis:** Nestingu lehel detailide vahe välja juures märkeruut „TwinLine (ühislõige)” / „TwinLine (common cut)” (`ChkTwinLine`; olek `SharedState.NestTwinLine`).
  Salvestub projekti: `ProjectNestingState.TwinLine` ja `ProjectNestRules.TwinLine` + `TwinLineBeamMm` (kiire laius, millega paigutus tehti); vana projekt = välja lülitatud.
- **Sees:** `NestRules.TwinLine` + `NestRules.TwinLineBeamMm`; **`NestRules.EffectiveGap`** = kiire laius (`PartSpacingPolicy.EffectiveMm`), muidu `Gap`. Seade `twinline_beam_mm`
  (`AppSettings.TwinLineBeamMm`, vaikimisi 0,125, validaator 0–2, `PartSpacingPolicy.NormalizeBeamMm` piirab vigase väärtuse; Seaded-lehel väli „TwinLine kiire laius (mm)”, kuulub
  seadete paketti / ekspordi / impordi hulka, `ConfigUpgrade` lisab võtme vanale settings.json-ile). Detailide vahe väli on hall ja näitab „0,125 mm (TwinLine)”; ordinaarne tekst jääb
  alles ja taastub väljalülitamisel. `PartSpacingPolicy` paksuse miinimumi ei rakendata, 0 mm kinnitust ei küsita. **Lehe servavaru (`Margin`) ei muutu.**
- **Väljas:** tavaline detaili vahe reegel täpselt nagu 2.7.27 (`PartSpacingPolicy.MinimumMm` / `AutomaticMm`, tühi väli = automaatne, 0 mm nõuab kinnitust); automaatset kiire lisa ei ole.
  `NestingService.cs` on 2.7.27-ga identne; vahe > 0 ja TwinLine'ita tulemused on 2.7.27-ga baitideni samad (sõltumatu kontrolli võrdlus).
- **Kasutajad (kõik loevad `EffectiveGap`-i, mitte `Gap`-i):** `PackingSolverNestingService` (peamine), vana `NestingService`, SvgNest aken, `LayoutRebuild`, `NestValidator` (lõplik kontroll),
  NestPage käsitsi liigutamine / pööramine / dubleerimine, korduslehed, lehe säästmise otsing, detailid aukudes, mitu lehesuurust, jäägi arvutus, PDF, veebitöö (`twinLine` JSON-väli).
  Kahe detaili vahe tolerants on TwinLine sees `NestRules.GapToleranceMm` ≤ 0,001 mm (tavavahel 0,01 mm, servavaru ikka 0,01 mm), et vahe ei jääks kiirest väiksemaks.
- **Geomeetria ei muutu:** detaili kontuur, pindala, hind, kaal ja lõikeaeg on samad; DXF / PDF / XLSX / XML ekspordis on detailid oma geomeetriaga, ainult paigutus arvestab vahet.
  Nesti PDF: „Detailide vahe 0,125 mm (TwinLine)” / „Part spacing 0.125 mm (TwinLine)”.
- **`Part.TwinLineAllowed`:** 2.7.28-s ei olnud see kuskil seatav ja lüliti kehtis kogu töö kohta. **2.7.29-s on see detaili omadus (`TwinLineSetting` / kehtiv `TwinLineAllowed`), vt allpool.**
- **Teada piirid (2.7.28 seis; 2.7.29-s muutunud: 0 mm ilma TwinLine'ita ei ole enam lubatud, vt allpool):** TwinLine sees seadega 0 annab kokkupuutuvad detailid, mille kontroll eemaldab. Päris TwinLine'iga lõikamine masinal
  ja veebikliendi märkeruut päris brauseris on proovimata (`tests\web-client.test.cjs`, `tests\Server-Integration.ps1` vajavad Node'i ja ei ole run-all osa).
- Testid: `Nesting.Regression` `TwinLine.cs` + `TwinLineKontroll.cs` (`--twinline`, `--twinline-kontroll`), `Ui.Smoke` `TwinLineSmoke` + `TwinLineKontrollSmoke` (valikuline ekraanipilt `TWINLINE_SHOT_DIR`),
  `Config.Upgrade` `Upgrade2728Tests` + `Upgrade2728KontrollTests`, `Settings.Package` `TwinLinePackageTests` + `TwinLinePackageKontrollTests`.

## TwinLine detaili kaupa, ainult Laser 1 ja Star 12, 0 mm ei ole enam vahe (2.7.29, Jüri 14.10.2026)

Jüri vastused: (1) „Seda funktsiooni saavad kasutada ainult Laser 1 ja Star 12.” (2) „Jah, võiks olla võimalik rakendada mõnedele detailidele. TwinLine'i saab suuremalt kasutada neljakandiliste tükkidega.”
(3) „Kui TwinLine on väljas, siis las kasutab juba vaikimisi määratud, vastavalt paksustele, detailide vahesid.” (4) „Kui on arvestatud kahe detaili vahele 0,125, siis võib olla 0.”

- **Masin (1):** `machines.json` uus tõeväärtusväli `twinline` (`MachineConfig.TwinLine`; tarnitud Laser 1 ja Star 12 `true`, Disc, Fiiber, Gaas `false`; puuduv võti = need kaks masinat id või Monitori koodi järgi
  `MachineConfig.TwinLineDefaultFor`). Masinad-lehel veerg „TwinLine” ja märkeruut „Masin tohib TwinLine'i (ühislõiget)”; `ConfigValidator` nõuab tõeväärtust; seadete pakett kannab võtme kaasa
  (machines.json tervikuna); `ConfigUpgrade.TargetVersion` ja tarnitud `config_version` on 2.7.29 – uuendus lisab 2.7.28 ja varasemale paigaldusele igale tarnitud masinale võtme tarnitud väärtusega (kasutaja enda väärtus jääb, tundmatu masin ei muutu).
  Nestingu lehe märkeruut `ChkTwinLine` on lubatud ainult masinaga, mille `twinline` on sees (`SharedState.SelectedMachineAllowsTwinLine`, sündmus `SelectedMachineChanged`); teise masina valimisel (ka projekti avamisel,
  masinate loendi muutusel) lülitub see välja ja olekurida ütleb „TwinLine lülitati välja: masin … ei luba TwinLine'i (lubatud ainult Laser 1 ja Star 12)”; märkeruudu vihje ütleb, miks see on keelatud.
- **Detaili kaupa (2):** `Part.TwinLineSetting` (`bool?`, null = automaatne) ja `Part.TwinLineAllowed` (kehtiv väärtus: kasutaja valik või kuju järgi). Automaatne: neljakandiline detail (välisserv on ristkülik –
  neli sirget serva täisnurgaga, augud lubatud, pööratud ristkülik ka; `TwinLineRule.IsRectangular`) on sees, muu väljas. Kalkulatsiooni tabelis veerg „TwinLine” (`CalcRowItem.TwinLine`), valik salvestub projekti
  (`ProjectRow.TwinLine`, `bool?`; vana fail = automaatne) ja paigutatud detaili juures (`ProjectPlacedPart.TwinLine`). 2.7.28 projekti paigutus (TwinLine kogu tööle, `ProjectNestRules.TwinLinePerPart` puudub) loetakse nii,
  et kõik selle paigutatud detailid on TwinLine-detailid – salvestatud paigutus jääb kehtivaks.
- **Paaripõhine vahe (2):** `NestRules.PairGap(a, b)` = kiire laius (`twinline_beam_mm`, vaikimisi 0,125) ainult siis, kui lüliti on sees ja MÕLEMAL detailil on TwinLine; kõigil teistel paaridel tavaline vahe `Gap`
  (paksuse järgi) – kunagi väiksem kui nõutud. `PairToleranceMm` 0,001 mm TwinLine-paaril, 0,01 mm muul. `NestRules.EffectiveGap` on nüüd alati tavaline vahe. `NestValidator`, `LayoutRebuild.CanReplace`,
  käsitsi liigutamine / pööramine / lisamine (`NestRules.PairTestGap`) ja lõplik kontroll kasutavad paaripõhist reeglit.
- **Lahendaja:** `item_item_minimum_spacing` on pakkimismootori (`engines/packingsolver`, `irregular/instance.hpp`, `instance_builder.cpp`) ainus detailide vahe; detaili- või paaripõhist vahet JSON-sisend ei toeta.
  Seepärast (`PackingSolverNestingService.SolveTwinLineGroupAsync`, materjali ja paksuse rühma kohta): rühm, kus pole TwinLine-detaili või lüliti on väljas = tavavahe kõigile; rühm, kus KÕIK detailid on TwinLine =
  kiire laius globaalse vahena (nagu 2.7.28); **segarühm = jaotus**: TwinLine-detailid oma lehtedele (kiir kõigil nende paaridel), muud detailid oma lehtedele (tavavahe), seejärel pakitakse mõlema rühma viimase
  (poolik) lehe detailid tavavahega uuesti kokku ja asendus tehakse, kui see vajab vähem lehti või lõpeb lühemalt. Kahe erineva klassi detaile ei ole kunagi sama lehe ühel lõigul kiirega – paaripõhine reegel täidetud
  konstruktsiooni poolest. Alternatiiv (mõõdetud, vaikimisi väljas): **plokid** (`TwinLineBlocks`, `TwinLinePlan.Expand`) – TwinLine-detaili koopiad ruudustikuks kiire vahega, ruudustik on lahendajale üks mitme
  kujuga üksus; laiendus tegelikeks detailideks täpne (nurk, peegeldus, kuju või kast), valideerija kontrollib paaripõhiselt. Vana heuristika (lahendajata) hoiab kõigil paaridel tavavahet.
- **Mõõtmine** (`Nesting.Regression --twinline-measure`, sünteetilised ristkülikud + kettad + L-nurgad + banaanid, leht 3000 × 1500, vahe 5 mm, kiir 0,125, 60 s; „kulu” = kasutatud lehti, viimane leht pikkuse järgi,
  väiksem on parem; `analyys\calc_2729\twinline.md`): segatud töö (1488 tk) tavavahe 6,921 → **jaotus 6,710 (−3,0 %)**, plokid 2×2 6,746, plokid 1×1 8,565, 2×1 7,329, alampiir „kõik paarid kiirega” 6,542;
  ristkülikuterohke töö (1640 tk) 3,876 → **jaotus 3,587 (−7,5 %)**, plokid 3,83–4,41 (üks 2×2 jooks ei leidnud 60 s jooksul paigutust), alampiir 3,564; väike segatud töö (372 tk) 1,739 → **1,703**;
  ainult ristkülikud (kõik TwinLine, globaalne kiir) 6,949 → 6,426–6,520. Väikseim vahe paaritüüpide kaupa (sõltumatu lõik-lõigu mõõtmine): TwinLine–TwinLine 0,125, TwinLine–muu ≥ 5, muu–muu ≥ 5.
- **0 mm TwinLine'ita (3):** `PartSpacingPolicy.IsAllowed(0, …)` on `false`; 0 mm kinnitus (`ConfirmZeroGap`, `_zeroGapAcknowledged`) on eemaldatud; vahe väli läheb punaseks teatega, et väikseim käsitsi vahe on
  paksuse miinimum ja 0 mm ei ole lubatud (väiksem vahe on ainult TwinLine'iga kahe TwinLine-detaili vahel, Laser 1 / Star 12). Tühi väli = automaatne nagu enne. Vahe väli ei ole TwinLine'i sees enam lukus (see on
  kõigi teiste paaride vahe). Vana projekt, kus vahe oli 0: avaneb automaatse vahega, olekurida ja logi ütlevad seda; paigutuse käsitsi muutmine kasutab automaatset vahet. Veeb (`WebWork`): vahe peab olema ≥ paksuse miinimum;
  `twinLine` kehtib ainult masinal, mille `twinline` on sees.
- **PDF:** „Detailide vahe 5 mm; TwinLine 0,125 mm” / „Part spacing 5 mm; TwinLine 0.125 mm”. SvgNest aken: kiire laius ainult siis, kui lüliti on sees ja KÕIK read on TwinLine.
- **Teada piirid:** segarühmas on TwinLine-detailid ja muud detailid eri lehtedel (v.a. ühendatud viimased lehed, kus kõigil paaridel on tavavahe), seega kiire kasu tuleb TwinLine-lehtedelt;
  kaarjas TwinLine-detail (täitetegur < 0,8) on rühmas, kus kõik detailid on TwinLine, samuti kiirega (nagu 2.7.28). Vana heuristika (lahendajata) ei kasuta TwinLine'i. Päris TwinLine'iga lõikamine masinal
  (Jüri punkt 5) on proovimata.
- **Sõltumatu kontrolli parandused (14.10.2026):** (a) ristküliku vaiketuvastus on lineaarne rõngaste arvu suhtes (perforeeritud plaat 4800 augu ja viimase välisservaga: 1,7 s -> 11 ms); (b) SVGnest aken ei kasuta vahet 0 mm (Seadete „väikseim vahe” 0 -> paksuse väikseim vahe, `PartSpacingPolicy.OrdinaryFloorMm`); (c) segarühma jaotus edastab mõlema otsingu vahetulemused, nii et Nestingu leht näitab paigutust kogu otsingu ajal; (d) segarühma kandidaadid on jaotus JA tavavahe kõigile (jaotus esimesena, parem võidab): TwinLine sees ei vaja enam rohkem lehti kui väljas (suured muud detailid + palju väikseid ristkülikuid: 5 -> 4 lehte); (e) lehel olev TwinLine'iga arvutatud paigutus ei ole masinal, mis TwinLine'i ei luba (masin vahetati pärast arvutust, projekt avati sellise masinaga, Masinad-lehel võeti märkeruut maha), käsitsi muudetav, valitud lehtedena uuesti arvutatav ega eksporditav (`NestPage.TwinLineLayoutBlocked`, teade olekureal; uus arvutus või TwinLine'i lubav masin vabastab). Testid: `Nesting.Regression` `TwinLineVastasjuhud.cs` (`--twinline-vastasjuhud`; mõõtmised `--twinline-sweep`, `--twinline-designed`, `--twinline-bisect`), `Web.TwinLine`.
- Testid: `Nesting.Regression` `TwinLine.cs` + `TwinLineKontroll.cs` (`--twinline`, `--twinline-kontroll`), mõõtmine `TwinLineMeasure.cs` (`--twinline-measure [sekundit] [tööd] [viisid]`); `Machines.Config` `TwinLineMachineTests`;
  `Config.Upgrade` `Upgrade2729Tests`; `Settings.Package` `TwinLinePackage2729Tests`; `Ui.Smoke` `TwinLineSmoke` + `TwinLineKontrollSmoke` + `TwinLineKontrollMasinSmoke`; `Monitor.Export` (xlsx sama TwinLine'iga ja ilma).

## Joonise puhastaja: DWG teisendus, mõõtkava, vaated (2.7.27)

Jüri hulgipuhastaja (`Views\DrawingBatchPreparationWindow.cs`) ja üksikpuhastaja (`Views\DrawingPreparationWindow.cs`); juhend `JOONISTE_HULGIPUHASTUS.md`.

- **DWG → DXF** (`Services\DwgConversionService.cs`): R13/R14 failis saab ainult mudeliruumi plokk standardnime (`*Model_Space`), paberiruumi
  vaated ei lähe ENTITIES-sse; ENTITIES kirjete arv kontrollitakse (lühike või teise ruumi olemid → olemite koopia varuvariandina, mõõdud
  loetakse originaalist); tühi mudeliruum annab „DWG mudeliruum on tühi (versioon …)”; 50 MB piir. Teisendus käib **eraldi alamprotsessis**
  `Calculaator.exe --dwg-convert` (`Services\DwgConversionChild.cs`, ilma aknata): vanem vaatab mälu (60 % vabast, 768–3072 MB), aega (3 min),
  „Peata” nuppu ja oma surma; kui alamprotsessi ei saa käivitada, teisendatakse samas protsessis (logis rida). Laps saab vanema logikausta
  (`CALCULAATOR_LOG_DIR`).
- **Kontuurid** (`Services\DrawingContourSelection.cs`, `DrawingPreparationService.cs`): kirjanurk (≥ 4 teksti, ≤ 1 mõõt) ei ole detail;
  põhivaade = mõõtudega kontuuridest päris suuruselt suurim; `CONTOURS_CROSS` / `INCOMPLETE_GEOMETRY` ei blokeeri, kui suletud kandidaadid on
  olemas; ilma lehe raamita valib puhastaja põhivaate ise (2.7.29) ja märgib valiku arvamuseks (kollane rida, „Märgi kõik kasutatavad” seda ei märgi),
  vt `JOONISTE_HULGIPUHASTUS.md`. Puutuvad kontuurid (punktis) ei ole viga; lõikuv kontuur, ka läbi tipu lõikuv, on endiselt keelatud.
- **Mõõtkava** (`Services\DwgDimensionScale.cs`, `DwgScaleDecision.cs`, `Infrastructure\Services\DxfDimensionScaleService.cs`): tõend = lineaarse,
  joondatud või ordinaatmõõdu kuvatud arv ÷ mõõdetud pikkus, ainult valitud kontuuri mõõdud (mõlemad ankrupunktid kontuuri kastis); suhted
  rühmitatakse ±2 %, kattuv DIMLFAC annab täpse väärtuse; ülekirjutused („1500 max.”, tolerantsid) ei ole tõend. Olekud: *Ok* (≥ 3 ühtivat
  mõõtu) roheline, *Check* (1–2 mõõtu, hälbiv mõõt, DIMLFAC ei klapi, massikontroll) kollane, *Assumed* (mõõte pole, fail mm) kollane
  „×1 EELDATUD”, *Conflict* / *Unknown* punane ja tegelik laius tühi. Ühikuta fail + `$MEASUREMENT` metriline + tõend → „ühik eeldatud mm”.
  Massimärge („Mass: x kg” → tähendatud paksus 0,5–30 mm) ja lehe tegur (raam ÷ 420) on ainult vihjed.
- **Hulgipuhastaja veerud**: Kontrollitud · **Olek** (✔ ⚠ ✖ ⇄) · Fail · Allika laius · **Mõõtkava ×** (muudetav) · **Tegelik laius mm** (muudetav) ·
  **Suurus mm** · Tulemus (värviline, vihjes kõik hoiatused). Arvud loetakse igal Windowsi keelel samamoodi („12,5” = 12.5).
  „Märgi kõik kasutatavad” ei märgi teadmata / vastuolulise / eeldatud mõõtkavaga ega kollaseid ridu (Jüri otsus); olekurida ütleb mitu ja miks.
- **Mitu sarnast mõõdetud vaadet** (peale suurima veel vähemalt üks mõõdetud, mitte pesastatud vaade, päris pindala ≥ 50 % suurimast): sinine rida
  „VAJAB VAATE VALIKUT”, eraldi loend tabeli kohal, valikuaken (`Views\DrawingViewChoiceWindow.cs`: kaardid pisipildi, joonistatud ja päris suurusega,
  terve leht numbritega); kinnitus on operaatori tegu, „Märgi kõik” ja lisamine keelduvad valimata reast. Üksikpuhastajas loend „Vaated”; vasak veerg
  hoiab vaadete reale vähemalt pealkirja, märkuse ja ühe kaardi ning kontuuridele kaks rida – kui akna keskosa on madalam (väikseim aken 1000 × 700),
  kerib vasak veerg tervikuna.
- **Logi**: iga faili otsus, vaate valik ja tõrge (täispinuga) on app.log-is kategoorias `[Puhastaja]`; kõik `async void` käitlejad on `try/catch`-is.
- Testid: `Ui.Smoke` jaotised „DWG cleaner 2727…” ja vaate valik (T1–T14, V1–V11, sünteetilised ACadSharp-iga ehitatud DWG-d; `--only cleaner`),
  `DrawingPrep.Regression` (`DimensionEvidenceChecks.cs`, `-- --cleaner-checks`). Päris failide kaust: `CALCULAATOR_DWG_FIXTURES=<kaust>` (+ `CALCULAATOR_DWG_EXPECTED_REFUSALS`,
  `CALCULAATOR_DWG_EXPECTED_VIEWCHOICE` failinimede loendid); pildid `CALCULAATOR_DWG_SCREENSHOT=<kaust>`. Kliendi jooniseid repos ei ole.

## Joonise puhastaja ühine teek `DrawingPrep.Core` (2.7.30, E4)

Joonise lugemine ja puhastamine (DXF/DWG import, DWG teisendus, mõõtkava, vaate- ja kontuurivalik, puhastatud DXF) on teegis `src/DrawingPrep.Core`: `net8.0`, ilma WPF/WinFormsita,
`LangVersion 12`, ACadSharp **3.8.0** ja netDxf 2023.11.10 (kogu lahenduses üks ACadSharp-i versioon). Põhikoht on Calculaator; Jüri DXF korrastaja
(`jyri20-dev/DXF_korrastaja`) võtab teegi failid muutmata kujul üle. Nimeruumid on samad mis varem (`FinestSteelCalculator.Core.*`, `…Infrastructure.Services`, `…App.Wpf.Services`),
kaustad `Core/`, `Infra/` (+`Dxf/`), `App/`. Teegis ei ole testikoodi ega Calculaatori kasutajaliidese tüüpe (`BatchDrawingRow` jt jäävad aknafailidesse).

Konksud (Calculaatori poolel seab need `DrawingPrepHost.Configure`, mis jookseb mooduli laadimisel; hostil, mis konksu ei sea, funktsioon puudub):

| Konks | Mis | Calculaator | `null` |
|---|---|---|---|
| `DrawingPreparationService.PreviewRenderer` | kontuurid + PNG tee -> viga või null | WPF `DrawingPreview.Render` | eelvaadet ei tehta, `Preview` on tühi, hoiatust ei lisata |
| `DrawingPreparationService.PythonFallback` (`Find`, `Analyze`) | Pythoni impordimootor | `PythonImportEngine` | PDF, pilt ja käsitsi valitud kiht keelduvad selge teatega; avatud välisjoont ei saadeta Pythonile ja teade ei soovita impordimootorit (lõpeb `OpenOutlineAdvice`-iga) |
| `DrawingPrepLog` (`Sink`, `DirectoryResolver`, `OutOfMemorySink`, `SetLogDirectory`, `LogFilePath`) | teegi enda logi | `AppLogger` | logi läheb ainult `Sink`-ile; fail kirjutatakse ainult `SetLogDirectory` järel; logimine ei katkesta analüüsi |
| `DwgTexts.LanguageProvider`, `DwgTexts.Translator` | liidese keel ja ingliskeelne tabel | `SharedState.Settings.Language`, `UiLanguage.Translate` | eesti tekstid |
| `DwgConversionService.ChildExecutable` | DWG teisendusprotsess | `Calculaator.exe` (ainult kui käivitav programm on Calculaator) | teisendus selles protsessis |

DWG alamprotsess: `DwgConversionChild.RunChild(source, workspace, parentProcess, language)` on avalik; `[ModuleInitializer]` on Calculaator.App-is (`DrawingPrepHost.Initialize`) ja kutsub seda
programmi käivitamisel lipuga `--dwg-convert`. Testid: `tests/DrawingPrep.Regression` (355 DXF-impordi kontrolli + `-- --cleaner-checks`, 149 puhastaja teenustaseme kontrolli) ei kasuta WPF-i ja jookseb ka korrastaja repos.

## STEP import lehtmaterjalile (2.7.27)

Kalkulatsioon → **CAD fail** võtab lisaks DWG- (Jüri hulgipuhastaja), DXF- ja BOX-failidele ka `*.step` ja `*.stp` (ka koostud). Segavalikus (DWG + DXF + BOX + STEP)
tehakse kõigepealt DWG / DXF / BOX, seejärel STEP (katkestus esimeses osas jätab STEP-i tegemata). STEP-failid analüüsib Pythoni
töötaja (`tools\step_import`, OpenCascade) eraldi peidetud protsessis, Calculaatori aken ei seisa ja katkestada saab alati; seejärel
avaneb aken **„STEP-i detailid”**: iga detail (koostust igaüks, sama kujuga detailid on üks rida, peegelpilt vasak / parem jääb
eraldi) koos koguse, paksuse, mõõdu, aukude arvu, lõikepikkuse, tunnuste ja olekuga. Märgitud lamedad detailid lähevad ridadena
kalkulatsiooni samal viisil kui DXF (duplikaadi kogus liidetakse, märkused jäävad veergu „Import”).

- **Lame lehtdetail** (kaks suurt paralleelset tasapinda, paksus 0,2–40 mm) → rida: välis- ja siseringid (kaared kõõluveaga ≤ 0,02 mm,
  täpne lõikepikkus ja netopindala), torked, **paksus STEP-ist** (nagu BOX-il; **hind, kaal ja lõikeaeg tulevad valitud materjali kirjest
  selle paksusega**, paksuse valik STEP-i rida ei kirjuta üle; kui kirjet ei ole, jääb rida hinnata (Jüri reegel: teist paksust asendajaks ei kasutata) ja veerg „Import” hoiatab;
  lõppkontroll H4 võrdleb paksust rea paksusega, H1 valitud paksusega), kogus = esinemiste arv koostus × „koostude arv”.
  **Vaatepool**: kontuur on vaade detaili sellelt küljelt, mis vaatab detaili enda koordinaadistikus ülespoole (z, y, x järjekorras), mitte
  „suuremalt tahult” – asümmeetrilise detaili joonis ja vasak / parem paar ei sõltu tahkude suurusest. Osalise sügavusega tunnused
  (süvistus, astmeline ava, tasku, graveering, faas, keere …) on **ainult märge** veerus „Import” – läbi ei lõigata ja hinda ei lisata;
  lisatöö on kasutaja otsus. Erand: tasku, mille põhja alla jääb alla 8 % paksusest sein, loetakse läbilõigatuks (hoiatusega).
  **Rea nimi** on faili nimi (ühe detailiga fail, nagu DXF-i importimisel), koostul „fail – detail” või „fail – #n”: STEP-i sisemine tootenimi
  („product-<uuid>-body 1.0.0.0”) ei saa rea nimeks, see läheks nesti DXF-i siltidele, PDF-i, Monitori xlsx-i ja XML-i.
  **Märgistusjooni STEP-ist ei tule**: STEP annab ainult kontuurid ja augud, DXF-i märgistus- ja abijooned (mida DXF-i import loeb lõikeks)
  puuduvad, seetõttu on STEP-rea lõikepikkus, torked ja lõikeaeg sama detaili DXF-i omast väiksemad, kui DXF-is on märgistus- või abijooni;
  märgistus lisa vajadusel käsitsi (märge on aknas „STEP-i detailid” ja veerus „Import”). Veerus „Import” olevad märked, mis sõltuvad lehe
  praegusest valikust („valitud materjalil selle paksuse kirjet ei ole”, „valitud paksus erineb”), arvutatakse rida arvutades uuesti: need
  ei ole importimise hetke hetktõmmis.
- **Painutatud detail** → ainult nimekirjas (painete arv, raadius, paksus, plekipindala hinnang): „vajab lahtikäänamist, impordi
  lahtilõigatud DXF”; **terav painutus** (püsiv paksus, painderaadiust ei ole, ulatuv osa vähemalt sama kõrge kui paksus) → „impordi lahtilõigatud DXF”; madal äärerant → täpsem põhjus. **Toru / profiil / latt / klots** →
  hall rida („toetus tulemas” / „ei ole lehtdetail – <põhjus>”, nt „10 % mahust jääb väljapoole plaati”). Neid ridadesse ei lisata.
- **2D pind** (STEP ilma ruumalata): kontuur on olemas, paksust ei ole – rida kasutab valitud paksust ja hoiatab; vaikimisi ei märgita.
  2.7.28: kui paksust ei ole valitud, on rea paksus 0 ja tekst palub paksuse valida (programm ei vali paksust ise).
- Komponent paigaldamata: selge teade „Käivita Setup-Import.cmd step”; DXF / BOX import töötab nagu varem. Kui töötaja ütleb „OCP puudub”, kuid
  pakett on paigaldatud (`Lib\site-packages\OCP` on olemas), on see `StepRuntimeProblem.ComponentBroken`: teade näitab töötaja enda põhjust
  (nt „DLL load failed …”) ja liiga pika kaustatee korral, mida teha – mitte paigaldusvihjet.
- Täpsed jooned ja kaared on reale salvestatud (`SourceMeta step_segments`) tulevase kaartega DXF-ekspordi jaoks; nesting, lõikeaeg
  ja hind kasutavad lõigustatud kontuure nagu DXF-i puhul.

Paigaldus (programmi kaustas): `Setup-Import.cmd step` (Python 3.11–3.13; OCP ratas 45,5 MiB allalaadimist, ~167 MiB kettale) või ilma
võrguta `Setup-Import.cmd step <ratastekaust>` (`pip download -r ImportTools\requirements.txt -r ImportTools\step\requirements.txt
-d <ratastekaust>`; kaust `ImportTools\step\wheels` võetakse automaatselt). Versioon on fikseeritud (`cadquery-ocp-novtk==8.0.1.0.0`).
Litsentsid: OCCT LGPL-2.1 + Open CASCADE erand, OCP Apache-2.0 (`tools\step_import\README.md`, „Programmi info”).

Töötaja protokoll, kriteeriumid, piirid: `tools\step_import\README.md`. Teenus (`StepImportService`) käivitab töötaja `UseShellExecute=false`,
`CreateNoWindow=true`, ühe protsessi partii kohta, jälgib `progress.json` ja `results.jsonl`, lõpetab tardunud (liikumispõhine piir,
kasvab faili suurusega) või kukkunud (natiivne krahh) töötaja kogu protsessipuuga ja käivitab selle uuesti pärast süüdlast; töötaja
elab Windowsi tööobjektis (surnud rakenduse järel ei jää protsessi) ja mälupiiriga 4 GB.

Piirid: ainult lamedad detailid; kontrollimata Python 3.13, puhas arvuti, AppLocker / viirusetõrje (esimene proov Jüri arvutis);
paksud plaadid (t ≥ 25 mm) ja kitsad ristlõiked saavad hoiatuse „plaat või latt?”; STEP ja DXF võivad erineda (teine versioon).
**STEP-rea ja sama nimega DXF-rea võrdlus** (131 lamedat paari päris kliendi failidega, kalkulatsiooni lehe kood): **geomeetria ühtib**
(paksus 130 / 131, pindala 129, ümbrismõõt 128, kuju kattub 130 / 131), aga rea **lõikepikkus ja torked ühtivad ainult 65 / 131 paaril**
(49,6 %): 63 paaril on DXF-is avatud märgistus- ja abijooned, mida DXF-i import loeb lõikeks ja mida STEP-is ei ole – STEP-rea lõikeaeg
on neil mediaanis 15,9 % väiksem (suurim 36,5 %); märgistus lisa vajadusel käsitsi (`analyys\step_sheet_2026-10-05\aruanded\impl.md`,
„Vastuvõtu parandused”). Lahtine omaniku küsimus: kas DXF-i märgistusjooned peaksid üldse lõikeks lugema?

## TruTops LTT lõikeparameetrid (2026-09-21)

Eesmärk: kalkulaatori lõikeaeg (Monitori xlsx, veerud C/D) peab kõigil laseritel kordama TruTops Calculate'i aega.
Selleks kasutab programm TruTopsi laseri tehnoloogiatabelit (LTT), mille Jüri eksportis (`loikeparameetrid.rpt`).
Failis on TRUMPFi/FinEsti andmed – seda ega selle väljavõtteid repositooriumi ei panda (`ConfigData/cutting_parameters.json`
on `.gitignore`'is); testid kasutavad sünteetilist ≤ 30 rea faili samas formaadis (`tests/CuttingParameters/Fixtures.cs`).

### Fail
- `.rpt` = SQL Serveri „results to text” eksport: UTF-8 BOM, CRLF; 1. rida 86 veerunime laiusesse polsterdatuna, 2. rida
  kriipsujooksud (jooksu pikkus = veeru laius), siis 22 217 andmerida (viimase veeru polsterdus on ära lõigatud), lõpus tühi
  rida, `(N rows affected)` ja `Completion time: …`. Komakoht on koma; `-1` (parameetrid), `-1000` (ajad) ja `NULL` = määramata.
  Parser (`Infrastructure/Services/CuttingParameterFile`) tunneb veerud nime järgi (järjekord võib muutuda), talub LF-realõppe
  ja puuduvat lõpurida; kõik 86 väärtust jäävad reale toortekstina, seega import → eksport annab sama faili (kontrollitud
  45 MB originaaliga baidihaaval).
- Import/eksport lehelt **Lõikeparameetrid** (menüü Seaded): `.rpt`, `xlsx` (leht „LTT”, kõik lahtrid tekstina, leht „Info”
  päritoluga) ja `csv` (`;`, koma). Import asendab kogu tabeli (kinnitusega), salvestab `ConfigData/cutting_parameters.json`
  (kompaktne JSON: veerunimed, laiused, read; ~11 MB, laadimine ≈ 1 s) ja arvutab kalkulatsiooni read ümber. Tabel on
  filtreeritav (grupp, võimsus, materjal, gaas, paksus, ainult leht / meetriline) ja ainult loetav; parandada saab xlsx kaudu.

### Ühikud ja tähendused (kontrollitud faili ja sobituse järgi)
`m_gruppe` TruTopsi masinagrupp (31 gruppi TC3…TC260), `m_laserLeistung` W, `m_werkstoffName` 1.0038 / 1.4301 / AlMg3 / Cu /
CuZn / Ti, `m_blechdicke` mm, `m_linsenBrennweite` objektiiv tollides (7,9 = 200 mm), `m_duesenDurchmesser` düüsi kood (tekst),
`m_schneidgas_id` 1 = O2, 2 = N2, 3 = argoon, 4 = suruõhk; `m_schnVorschub_GK/MK/KK` ettenihe m/min Groß-/Mittel-/Kleinkontur'ile
(MK puudub 2 885 real → KK), `m_schnittspalt_*` kerf mm, `m_schnLeistung_*` W, `m_schnBeschleu/-Red` kiirendus m/s²,
torkeajad ms: `m_einstTNorm/TRed` (ilma sensorita), `m_einstTPCS/TPCSRed` (PierceLine sensor; Red = väike kontuur),
`*_Tops` TruTopsi eeldatav PCS aeg (≈ TPCS/3). Tolli­tabelid (`m_materialStandard` = 1, nimevariant IA/AC/NC/OC või
tollipaksus nagu 1,016 / 2,54 / 12,7 mm; `m_istInch` on alati 0) ja torutabelid (`m_isTubeLtt` = 1) jäetakse aja arvutusest välja.

### Aja valem (`Infrastructure/Services/LttCutTimeModel`)
Rida: masina LTT grupp × võimsus (Masinad leht) × materjal (must teras → 1.0038, roostevaba → 1.4301, alumiinium → AlMg3,
vask → Cu, messing → CuZn, titaan → Ti, tsingitud → 1.0038 märkusega) × gaas (valitud; masina vaikegaas; praktika gaas
BySofti kalibreeringust, s.o millega seda perekonda sellel masinal sellel paksusel enim lõigatakse – kui LTT-s selle gaasiga
rida puudub, jääb allikasse märkus „praktikas N2 (BySoft) … gaas O2”; automaatne = N2, kui selle paksuse jaoks on N2 rida,
muidu O2, titaanil argoon) × paksus (täpne või kahe lähima rea vahel interpoleeritud 1/v ja torge; kuni 1 mm väljaspool
vahemikku näidatakse lähimat rida, aega see ei anna). Duplikaadid (sama grupp/võimsus/materjal/
paksus/gaas, erinev objektiiv/protsess/variant) valitakse alati samamoodi: variant 1, materialStandard 0 < 3 < muu, masina
eelistatud objektiiv, grupi sagedasim objektiiv, protsess S0, väikseim id; valitud rida on vihjes ja auditis.

Detaili aeg (s) = Σ kontuurid [ L / v_klass + torge + nurgad × t_nurk + t_algus + lisaaeg ], kus välispiir on GK ja auk
klassifitseeritakse TruTopsi reeglistiku pindalapiiride järgi (vt „TruTopsi reeglistik” allpool); reeglistiku või pindala
puudumisel varureegel: KK kui suurim küljemõõt ≤ 5 × paksus, MK kui ≤ 15 × paksus (Seaded), muidu GK; torge = PCS (GK/MK) või
PCS-red (KK), puudumisel TNorm/TRed, siis _Tops (reeglistiku `optionPCS = 0`, nt TC16 GAAS „Standaard”: TNorm/TRed enne PCS-i). Torkeaeg ≤ 1 ms on kohatäide, mitte väärtus (tabelis esinevad ainult 0 ja 1 ms; TC44 24 kW ridadel on
TPCSRed = 1 ms 73 real 78-st ja päris väärtus TPCSRed_Tops veerus) ja jäetakse vahele; kui klassil ei ole ühtegi torkeaega
(GK torge puudub TC44 24 kW ridadest 56/78, TC41 6 kW 21/345 ja 8 kW 33/360 real, enamasti paks roostevaba), on torge 0 s, allikas ütleb „torkeaeg LTT
reas puudub (GK), torge arvestatud 0 s” ja rea olek on „LTT, torge puudub” (kollane, ekspordi hoiatus loeb kaasa) – see ei
ole puhas LTT aeg. Interpoleeritud paksusel peab torge olema mõlemal real. Nurk = suunamuutus ≥ 20° (kaarte tükeldustippe ei
loeta); t_nurk ja t_algus nurgamudeli järgi (`machines.json` `ltt_corner_model`, vt allpool; vaikimisi „stop”: v/a masina
„nurga kiirendusega”). Kiirkäiku detaili sees ei arvestata. Kontuurid (pikkus, kast, pindala, nurgad,
välis/auk) tulevad DXF-impordist (`Part.Contours`,
salvestatakse projekti); vanal projektil või BOX-il tuletatakse `Outlines`-ist (pindala shoelace'iga); ilma geomeetriata real
(käsitsi rida) hinnatakse ristküliku + aukudega ja allikas ütleb „kontuurideta hinnang”.

Sobitus TruTops Calculate'i 20 detaili (2,0 AW5754, STAR12, 5 tk) järgi: AlMg3 2 mm N2 rea GK/KK ettenihked ja PCS torked
(TC30 või TC41, 6 või 8 kW – read on identsed; väärtused on TRUMPFi tabelis, mitte siin) + nurga kiirendus **1,8 m/s²**,
lisaaeg 0: mediaanviga 1,0 %, keskmine −0,1 %, max 12 % (pilu­dega ja Ø6 aukudega detailid); LTT enda kiirendus 6–10 m/s²
annab 3–6× liiga väikese nurgakulu. Eelisjärjekord `PricingService.Calculate`'is: LTT (ainult LTT grupiga seotud masinal,
kui rida on) > BySofti kalibreering > tehnoloogiareeglid; olek tabelis „LTT” (roheline), „LTT, torge puudub” (kollane),
„kalibreeritud”, „kalibreerimata”; allikas vihjes, hinnajaotuses (ka „interpoleeritud” ja „torkeaeg puudub”), auditis ja
Exceli „Lõikeaja allikas” veerus. Seotud masinal hoiatavad Exceli ja Monitori (Nesting XLSX) eksport enne faili valimist,
kui mõne detaili aeg ei tule LTT-st (ka „LTT, torge puudub”); kui tabel on üldse importimata, küsitakse seansis ühe korra.

### TruTopsi reeglistik: kontuuriklass pindala järgi, nurgamudelid, pealesõit (2026-09-25)
TruTops Calculate määrab kontuuri klassi **pindala** järgi (analüüs `analyys/trutops_analyys_A2_mudel.md`,
`trutops_spetsifikatsioon.md` ptk 2): iga LTT rea (TcLaserTechnoTab `m_id`) küljes on 1…6 reeglistikku (TcRegelwerk, seos
TcLaserTechnoTabRegelwerk), mille `m_flaeche_min_GK/MK/KK` on cm². Programm loeb need failist
`ConfigData/trutops_rules.json` (`SettingsRepository.LoadTruTopsRulesAsync`, `SharedState.TruTopsRules`; valikuline – puudumisel
logitakse „reeglistikud puuduvad” ja kehtib varureegel 5×t / 15×t; laadimine logitakse ridade arvuga). Fail on TRUMPFi andmed →
`.gitignore`'is nagu `cutting_parameters.json`; testides sünteetiline ≤ 20 reegliga fikstuur (`tests/CuttingParameters/Fixtures.RulesJson`).

- **Genereerimine:** `python tools/trutops_rules_export.py --csv-dir "<kaust SYSTEM_*.psv failidega>"` (stdlib; sisend on TruTopsi
  SYSTEM-andmebaasi PSV-eksport: `SYSTEM_TcRegelwerk.psv`, `SYSTEM_TcLaserTechnoTabRegelwerk.psv`, `SYSTEM_TcLaserTechnoTab.psv`,
  `SYSTEM_TcLaserbereich.psv`, `SYSTEM_TcNCZyklus.psv`, `SYSTEM_TcMaschinenGruppe.psv` + `*.columns.txt`; LocalDB
  `(localdb)\MSSQLLocalDB` TCALCSYSTEM_SQL1). Vaikimisi eksporditakse ainult `machines.json` masinate `ltt_group × ltt_power_w` read
  (TC16 5 kW, TC30 8 kW, TC41 6/8 kW, TC44 24 kW: ≈ 2 500 LTT rida, 3 900 seost, 1 600 reeglit, ~1 MB); `--groups TC16,TC30`
  grupi kõik võimsused, `--all` kogu tabel (33 336 seost). Vormingus `{"schema":1,"source":{…},"rules":{"<id>":{name, variant,
  areaMinGk/Mk/KkCm2, anfahrWegGk/Mk/Kk, anfahrRedGk/Mk/Kk, optionPcs, einstechen*, einstechart*, sprintLasCut, vorschnitt*,
  abdampfArt}},"lttRules":{"<ltt_id>":[id,…]},"lttNames":{"<ltt_id>":"<LTT rea nimi>"},"machines":{"<trutops_id>":{vmaxMs,
  accelMs2, jerkMs3, ncCycle01ClassS, ncCyclesS}}}`. Uue `loikeparameetrid.rpt` ekspordi järel genereeri fail uuesti:
  `lttNames` kaitseb id-nihke vastu (rea nimi peab võrduma laaditud tabeli omaga, muidu varureegel + hoiatus allikas).
- **Klass:** välispiir → GK; auk: A ≥ GK_min → GK, A ≥ MK_min → MK, muidu KK (A < KK_min → KK + märkus „alla KK piiri”; TruTopsi
  käitumine teadmata). Pindala on `ContourInfo.AreaMm2` (DXF-import, shoelace, kaared segmenteeritult; vana projektifail ilma
  pindalata → 0 → varureegel 5×t/15×t + märkus). 20 TB Works detailil (AlMg3 2 mm: GK ≥ 7,06 cm² = Ø30, MK ≥ 1,76 cm² = Ø15) on
  pindalaklassid varureegliga identsed (0 erinevust); teistel paksustel erinevad (nt 1.0038 O2 6 mm: Ø24/45/70 vs 30/90 mm).
- **Reeglistiku valik**, kui LTT real on mitu: masina `ltt_option_pcs` (PierceLine; kõigil FinEsti laseritel 1) järgi sama
  `optionPCS`-iga variandid, nende seast „1P”/„1” („PierceLine: standaard”), siis „5P”/„5”, muidu väikseima id-ga;
  `TcMaterialTechnoSettings` materjalierandeid (23) ei rakendata (Jüri küsimus 4.4). Interpoleeritud paksusel alumise rea
  reeglistik (ülemise erinevad piirid → märkus). Valik on allikatekstis, hinnajaotuses ja auditi räsivõtmes: „reeglistik 3994 1P,
  klass pindala järgi” (`CalcResult.LttRuleId`, `LttRuleNote`; `LttKey` = `<sõrmejälg>:<rida>+r<reeglistik>`).
- **Torge:** reeglistiku `optionPCS = 1` → PCS / PCS-red (nagu seni); `0` (TC16 GAAS variandid „4”/„5” ilma P-ta) → TNorm/TRed
  enne PCS-i; `_Tops` alles varuna. Kohatäide ≤ 1 ms ja puuduv torge nagu seni.
- **Nurgamudel** (`machines.json` `ltt_corner_model`): **`stop`** (vaikimisi, senine) – iga nurk ja kontuuri algus maksab v/a,
  a = `ltt_corner_accel` (1,8 m/s², sobitatud); **`cycle`** – nurk maksab v/a_rida + c, kus a_rida on LTT rea `m_schnBeschleu`
  (GK) / `m_schnBeschleuRed` (MK/KK), jerk arvestamata, c = `ltt_corner_cycle_s` (vaikimisi 0,09 s = TcNCZyklus 10053 „0,1 s
  klass”), kontuuri algus v/a_rida ilma tsüklikuluta. 20 TB Works detailil: A |viga| mediaan 0,94 %, max 11,9 %; B 1,15 %,
  max 12,1 % (13 m/min juures eristamatud; erinevad 30 m/min ja 2,5 m/min juures – valiku teeb Jüri teine näidis paksul
  materjalil). Rea kiirenduseta (NULL) käitub `cycle` nagu `stop`. Allikas ütleb „nurgamudel cycle”.
- **Pealesõit** (`ltt_lead_in`, vaikimisi **false**): reeglistiku `m_anfahrWeg_klass` mm lisatakse lõikepikkusele klassi ettenihkel
  (või `m_schnVorschubRed_*`, kui `m_anfahrRed`); sobitus ei toeta (|viga| 0,94 → 1,47 %), sellepärast väljas. Allikas näitab
  „pealesõit 0,06 s”.
- Välja jäetud (sobitus välistab): NC-tsüklid 25 (0,818 s) / 37 (0,492 s) kontuuri kohta, kiirkäik kontuuride vahel, gaasi
  loputus, GAAS-i `TcKorrekturFaktoren`, lõigupõhine trapetskinemaatika, kaare kiiruse piirang.
- **Kuldtest** (lokaalne, mitte CI): `tests/CuttingParameters` jaotis 10 käivitub, kui keskkonnamuutuja `JYRI_LTT_GOLDEN_DIR`
  osutab kausta, kus on `dxf\*.DXF` (20 TB Works detaili) ja TruTopsi xlsx („Table p. 1”, STAR12 read); `loikeparameetrid.rpt`
  samast kaustast, ülemkaustast või `JYRI_LTT_RPT`; reeglistik samast kaustast või ConfigData-st. Kontrollid: mudel A Σ mudel /
  Σ TruTops 0,99…1,01, |viga| mediaan ≤ 1,2 %, max ≤ 13 %; mudel B mediaan ≤ 1,2 %; pindalaklassid = varureegel (0 erinevust).
  Muutujata: „PASS: … jäetakse vahele”.

### Masinate seos (`machines.json`, Masinad leht)
`ltt_group`, `ltt_power_w`, `ltt_gas` ("" = automaatne), `ltt_lens` (eelistatud objektiiv, null = automaatne),
`ltt_corner_accel` (1,8), `ltt_contour_overhead_s` (0), `ltt_enabled`; reeglistiku ja nurgamudeli võtmed (praegu ainult failis,
Masinad lehel vormi ei ole): `ltt_corner_model` ("stop" / "cycle"), `ltt_corner_cycle_s` (0,09), `ltt_lead_in` (false),
`ltt_option_pcs` (true); puuduvad võtmed = senine käitumine, tundmatu mudel → "stop" + `ConfigValidator` hoiatus. Seos on Jüri tabeli `Masinagruppid.xlsx` järgi
(vt „Masinad: Masinagruppid.xlsx, import/eksport” allpool): laser1 → TC44 / 24 000 W, disc → TC41 / 8000, fiiber → TC41 / 6000,
star12 → TC30 / 8000, gaas → TC16 / 5000. STAR12 seos on TruTops Calculate'i aegadega kontrollitud (TC30 8 kW AlMg3 2 mm N2 rida
annab samad 20 detaili ajad, mediaanviga 1,0 %); teiste masinate seos tuleb tabelist ja on aegadega kontrollimata.

### Mida Jüri peab kinnitama
1. Millise TruTopsi masina / LTT grupi ja võimsusega on TruTops Calculate'is operatsioon STAR12 (ja disc, fiiber) defineeritud.
2. Teine TruTops Calculate'i näidis (1.0038 6–8 mm O2 ja 1.4301 3 mm N2, palju 90° nurki, augud Ø4…Ø30): eristab TC30/TC41,
   6/8 kW, nurga mudeli (v/a vs fikseeritud 0,12 s) ja väikese kontuuri reegli (Ø6–Ø10 augud võtavad TruTopsis ≈ 0,7 s).
3. ~~TruTops Calculate'i masinaparameetrid STAR12-le~~ – andmebaasist loetud (TcLaserbereich 10053: vmax 1,667 m/s, a 10 m/s²,
   jerk 600; TcNCZyklus „0,1 s klass”); nurgakulu kaks kandidaati (`ltt_corner_model` stop / cycle), otsustab teine näidis.
4. ~~GK/MK/KK klassi reegel TruTopsis~~ – pindala järgi TcRegelwerk `m_flaeche_min_*` cm² (`trutops_rules.json`); lahtine on
   ainult, mida TruTops teeb kontuuriga alla KK piiri, ja kumba reeglistikku (1P/4P/5P) TruTops mitme korral vaikimisi valib.
5. `m_materialStandard` 3 („MG”, 1 726 rida) ja 2 tähendus; `m_beschlSonder`; nimetokenid 0-3999 / 4000-99999; kumba PCS
   aega (TPCS või `_Tops`) TruTops Calculate tegelikult arvestab.
6. Iga masina objektiiv / protsessikood (S0 vs H0/HF) duplikaatridade valikuks; laser1 (TC44) gaasi jaotus
   (1.0038 N2 ≤ 25 mm, O2 ≥ 30 mm; AlMg3 O2 ≤ 8 mm, N2 ≥ 10 mm).
7. Kas Monitori sihtväärtus on TruTopsi detailiaeg (peegeldatud -01/-02 detailid erinevad 1–2 %) või lehe aeg jagatuna.
8. TC44 (laser1) ridadel puudub GK torkeaeg (TPCS, TNorm ja TPCS_Tops määramata 56 real 78-st) ja TPCSRed on kohatäide 1 ms
   (päris väärtus TPCSRed_Tops, 20…5550 ms); TC41 6/8 kW paksul roostevabal (N2/AIR B0 read) puudub GK torge samuti. Millist
   torkeaega TruTops Calculate neil ridadel arvestab (TPCSRed_Tops ka suurele kontuurile? masina vaikeväärtus?). Kuni
   vastuseni on nende ridade olek „LTT, torge puudub” (torge 0 s) ja eksport hoiatab.
9. Automaatne gaas järgib BySofti praktikat (nt STAR12 must teras 12–15 mm N2), aga TC41 6 kW-l pole N2 ridu üle 10 mm –
   allikasse jääb märkus „praktikas N2 (BySoft) … gaas O2”; kas STAR12 tuleks siduda grupiga, kus N2 read ulatuvad 15 mm-ni.

Testid: `dotnet run -c Release --project tests/CuttingParameters` (parser, edasi-tagasi, hoidla, valik, praktika gaas, aja
kuldväärtused, kohatäide- ja puuduvad torked, kontuurid, eelisjärjekord, reeglistik: laadimine, valik, klass pindala järgi,
torge optionPCS, nurgamudel cycle, pealesõit, kuldtest 20 detailiga `JYRI_LTT_GOLDEN_DIR` korral), `tests/DrawingPrep.Regression` (2.7.30-ni `Dxf.Import.Regression`)
(kontuuri pindala: ristkülik 100×50 → 5000 mm², välispiirid − augud = detaili pindala) ja `tests/Ui.Smoke` (Lõikeparameetrite leht,
Masinate lehe LTT väljad).

### TruTops Calculate andmebaasi analüüs (25.09)
TruTops Calculate 16.0 andmebaasid (TCALCUSER_SQL1, TCALCSYSTEM_SQL1) on taastatud ja analüüsitud (`analyys/trutops_spetsifikatsioon.md`
ja A1–A3). Rakendatud järeldused:
- **Activity factor (Tätigkeitsfaktor) ei skaleeri lõikeaega.** Tööplaanides on STAR12 ja FIBER1 sammu tegur 50, DISCL1/GAAS/LASER1 100;
  20 TB Works detaili järgi on TruTopsi aeg = LTT rea füüsikaline aeg × 1,0 (H1 „aeg / 0,5” välistatud: ainuüksi L/v on suurem).
  Faktor on operaatori seotuse osakaal ja mõjutab ainult operaatori kulu: `machines.json` `activity_factor` (%, Masinad leht
  „Aktiivsusfaktor %”, tabelis „Akt. %”), Seaded → „Operaatori tunnihind €/h” (vaikimisi 0 = TruTopsi TcStdSatz), hinnajaotuses ja
  Exceli hinnajaotuse lehel rida „Operaator” = masinaaeg × tunnihind × faktor/100. Aja muutmiseks on eraldi `ltt_time_correction_pct`
  („LTT aja korrektsioon %”, 100 = TruTopsi aeg; allikas ja audit ütlevad „LTT × 1,10”) ning Seadetes lüliti „Aktiivsusfaktor
  skaleerib lõikeaega” (vaikimisi väljas, ainult kui TruTops seda tõesti teeb). Kui kumbki muudab aega, hoiatab Monitori eksport
  (Nesting XLSX olek, Kalkulatsiooni Exceli „Valmis” teade): „Lõikeaeg on korrigeeritud (LTT × N %), ei võrdu TruTopsiga”.
- **Aja kordaja (Jüri 28.10):** `machines.json` `time_multiplier` (Masinad leht „Aja kordaja”, vaikimisi 1,00, lubatud 0,2…5,0) korrutab
  masina IGA lõikeaja (LTT, BySofti PAR, kalibreering, tehnoloogiareeglid) viimasena: aeg = alus × `ltt_time_correction_pct`/100 (ainult LTT)
  × `time_multiplier`. Kordaja = õige (TruTopsi) aeg / Calculaatori aeg; see on mõeldud aja TruTopsiga võrdseks tegemiseks, seega Monitori
  eksport selle eest ei hoiata.
- **Monitori kood disc = DISCL1** (oli DISC1): TcArbeitsplatz id 21 on kõigis USER tabelites (StdSatz, 11 sammu, 10 tööplaani)
  DISCL1, „DISC1” on ainult Masinagruppid.xlsx lühinimi. Xlsx „20 / Operation: …” tekst on töökoha nimi; read 10/20/30 = tööplaan
  „0. <masin>” (JOONEST/KOMPL fixwert 0). Masinagruppid.xlsx rida „DISC1” sobitub ikka masinaga `disc` (id `disc` → DISC).
- **Veerg E ja „Part group” = materjali nimi** (`TcMaterial.m_name` = materials.json `name`), mitte koostatud „{paksus} {mark}”:
  467 materjalil ≥ 10 mm kirjutab TruTops „10 S355 J2”, mitte „10,0 S355 J2”. Nimeta materjalil jääb koostatud tekst.
- **materials.json parandused** (TcMaterial 1:1, 1152/1152 id-d ühtivad; paksustes 0 erinevust): id 105 „2,0 AW5754 rihvel” ja
  id 151 „2,0 AW5005AQ kiletatud, pole anodeeritud” on alumiinium 2,7 (olid must teras 7,85 – kaal 2,9× vale), koodid LA30000163 /
  LA30000213; id 514 kood LM10000463; id 1103 „5,0 vask” nagu TruTopsis; id 1149 „4,0 CuOf” jääb märkusega „TruTopsis puudub”.
  Tihedusi üldiselt ei muudetud (Jüri otsus; TruTops kasutab 1.0038/1.4301 = 8,0, Cu 8,95, CuZn 8,45 + rihvli tegur).
- **Kontuuriklass GK/MK/KK on TruTopsis pindala järgi** (TcRegelwerk `m_flaeche_min_*` cm², nt AlMg3 2 mm: GK ≥ 7,06 cm² = Ø 30,
  MK ≥ 1,76 cm² = Ø 15), mitte 5×t/15×t – rakendab L2 (`trutops_rules.json`); 2 mm alumiiniumil erinevus 0.

Jüri kontrollpalved (spetsifikatsiooni ptk 4, lühidalt): (1) STAR12 aeg TruTopsis, kui sammu tegur muuta 50 → 100 (peab jääma
samaks); (2) teine näidis paksul terasel / roostevabal (nurgamudel A vs B, klassipiirid); (3) kas Monitori pistik otsib materjali
veeru E teksti järgi („10 S355 J2” vs „10,0 …”); (4) reeglistiku variant (1P/5P) ja PCS torge; (5) id 1149 ja „(CW008A)” päritolu;
(6) kas Monitori kaal (veerg F) peab olema TruTopsi tihedusega (8,0 + rihvli tegur) või füüsiline.

### Inimfaktor (25.09)
Jüri: „juurde tuleb genereerida eraldi inimfaktor, ehk kaua lauda puhastab, lehte vahetab jne”. TruTops Calculate'is on samad
ajad töökoha küljes (Beladen / Entladen / Restgitter-Entnahme / Palettenwechsel), FinEstil kõik 0. Masinad leht → plokk
„Inimfaktor (käsitsemisajad)”, `machines.json` (kõik vaikimisi 0): `handling_sheet_load_min`, `handling_sheet_unload_min`
(mahavõtt + restvõre), `handling_table_clean_min`, `handling_pallet_change_min` (min lehe kohta) ja `handling_per_part_s`
(s tüki kohta). Valideerimine: negatiivne = viga, > 120 min (> 7200 s) = hoiatus. Arvutus `Core/Services/HumanFactor`:
töö inimfaktor = Σ füüsilised lehed (RepeatCount) × (pealepanek + mahavõtt + puhastus + palett) + Σ toodetud detailid × s/tk / 60.
- Nestingu STATISTIKA: rida „Inimfaktor” (min, vihjes jaotus). Lõikeaega see ei muuda.
- Nestingu PDF: „Inimfaktor (käsitsemine): N min” ja „Lõikeaeg + inimfaktor”, kui Seaded → Nesting ja eksport → „Inimfaktor
  näidatakse PDF-is eraldi reana” (`human_factor_in_pdf`, vaikimisi sees); kliendi-PDF (lõikeaeg peidetud) peidab need.
- Kalkulatsiooni hinnajaotus: rida „Inimfaktor” (tüki käsitsemine, min); operaatori kulu = (masinaaeg + inimfaktor) × operaatori
  tunnihind × aktiivsusfaktor/100 – tunnihind vaikimisi 0, seega hind ei muutu.
- Monitori xlsx: vaikimisi muutumatu (ajad = TruTops). Lüliti „Inimfaktor lisatakse Monitori xlsx aegadesse”
  (`human_factor_in_monitor`, vaikimisi väljas) lisab iga detaili tüki ajale D tema osa lehtede käsitsemisajast (lehe minutid /
  lehel olevate tükkide arv, RepeatCount arvestatud) + s/tk / 60; C = D × kogus; olekureal hoiatus „Inimfaktor lisatud Monitori
  aegadesse (N min); ajad ei võrdu TruTopsiga”.
## Masinad: Masinagruppid.xlsx, import/eksport, lisamine ja eemaldamine (2026-09-21)

Jüri tabel `\192.168.1.31\Programeerimine\Masinagruppid.xlsx` (Nimi | Nimetus1 | Nimetus2 | Id | Gruppi id) ütleb, millise
TruTopsi masina ja LTT grupiga iga Monitori masin on TruTops Calculate'is defineeritud (vastab LTT küsimusele 1):

| Nimi (Monitori kood) | Nimetus1 (TruTopsi masin) | Nimetus2 (laser) | Id | Gruppi id | `machines.json` |
|---|---|---|---|---|---|
| Gaas | TruLaser 5030 classic (L15) | TruFlow 5000 | 2000 | TC16 | `gaas` TC16 / 5000 W – **uus masin** |
| Star12 | TruLaser 3060 (L66) -1 (Sin 840D) | TruDisk 8000 | 10053 | TC30 | `star12` TC30 / 8000 W (oli TC41 / 6000) |
| DISC1 | TruLaser 5030 (L68) - (SIN 840D) | TruDisk 8000 | 10001 | TC41 | `disc` TC41 / 8000 W, Monitori kood DISCL1 (TruTopsi töökoht; oli DISC1, enne seda DISC) |
| Fiber1 | TruLaser 5030 (L68) - (SIN 840D) | TruDisk 6000 | 10001 | TC41 | `fiiber` TC41 / 6000 W |
| LASER1 | TruLaser 5060 (L76) | TruDisk 24000 | 99001 | TC44 | `laser1` TC44 / 24 000 W |

`machines.json` uued võtmed: `trutops_machine` (Nimetus1), `trutops_laser` (Nimetus2), `trutops_machine_id` (Id, null = teadmata),
`notes` (vaba märkus); Masinad lehel on need vormis ja tabelis (veerg „TruTops”). Masin `gaas` (CO2 TruLaser 5030 classic, 5 kW,
laud 3000 × 1500) on uus: tunnimäär, torkeaeg ja seadistusaeg on kopeeritud Fiiber 6kW-lt ja `notes` ütleb „kontrollida”; Jüri
sõnul määrab gaasipingi ajad TruTopsi andmebaas, mis on Bystronicu gaasipingi järgi muudetud (TC16 grupis on 5000 ja 6000 W
read, 239 lehe rida: 1.0038 0,5–80 mm, 1.4301 0,5–25 mm, AlMg3 0,5–15 mm; TruFlow 5000 → 5000 W).

Kontroll (ajutine harness, ei ole repositooriumis; 20 TB Works DXF, 2,0 AW5754 H22, päris LTT fail, TruTops Calculate'i
20 detaili ajad xlsx-ist):
- star12 TC30 / 8000 W (rida 4860, N2, GK 13 / KK 2,5 m/min, PCS 40/70 ms): mediaanviga 0,94 %, keskmine −0,08 %, max 11,9 %,
  kokku 466,4 s vs 466,6 s – täpselt sama mis senise TC41 / 6000 seosega (rida 4874 on identne). Seos on TruTopsi aegadega kooskõlas.
- disc TC41 / 8000 W (rida 4875) ja fiiber TC41 / 6000 W (rida 4874) annavad kõigil 20 detailil sama aja (erinevus 0,00 %), sest
  AlMg3 2 mm N2 rida on 6 ja 8 kW-l identne. Kogu TC41 grupis on 6 ja 8 kW-l 177 ühist materjali/paksuse/gaasi kombinatsiooni,
  millest 45-l on GK/MK/KK ettenihked ja PCS torkeajad identsed (õhuke AlMg3 N2 0,5–5 mm, 1.0038 O2 ≤ 3 mm, Ti, CuZn) ja 9 on
  ainult 8 kW-l; ülejäänud (nt AlMg3 AIR/O2, paksem teras ja roostevaba) erinevad. Jüri „Disc ja fiiber on ühe lõikekiirusega”
  kehtib seega õhukesel alumiiniumil N2-ga, mitte üldiselt – xlsx seos 6000 / 8000 W on alles ja küsimus jääb Jürile.
- gaas TC16 / 5000 W (rida 4808, N2, objektiiv 7,5″) annab samadel detailidel +54,9 % (CO2 5 kW on aeglasem; gaasi
  masina enda TruTopsi aegu võrdluseks ei ole); laser1 TC44 / 24 kW (O2 rida 23073) −14,8 %.

Masinad leht: **Lisa masin** (dialoog: nimi ja mall; id tuletatakse nimest ja on kordumatu – `MachineCatalog.UniqueId`,
Monitori kood nimest, seaded ja tundmatud võtmed mallilt, märkus „kontrollida”), **Eemalda masin** (kinnitus masina nime, id,
Monitori koodi ja LTT seosega; viimast masinat ei eemaldata; kalkulatsioonis jääb masina valik tühjaks („Vali masin”), kui valitud masin eemaldati),
**Impordi…** – `machines.json`: range kontroll (`ConfigValidator.ValidateMachinesJson`: massiiv objektidest, igal id ja nimi,
id-d kordumatud, vähemalt üks masin korraga aktiivne ja nähtav, tuntud arvuväljad JSON-arvud ja tõeväärtused `true`/`false` –
tekst `"100,5"` või `"true"` on viga võtme ja masina id-ga, sest laadija loeks vaikeväärtuse –, vahemikud võtmetel `pierce_time`,
`setup_time`, `rapid_mm_min`); viga = praegune fail jääb alles ja teade ütleb, mis on valesti; asendus atomaarselt (ajutine fail +
`File.Replace`), vana fail `machines.json.backup_<aeg>`; `Masinagruppid.xlsx`: uuendab olemasolevate masinate LTT seose ja TruTopsi
andmed – rida sobitatakse Monitori koodi, id või nime järgi (tõstutundetult; Fiber1 → fiiber FIBER1 kaudu, DISC1 → disc ka vana
koodiga DISC), võimsus laseriallika tekstist laseri nimele järgnevast arvust („TruDisk 8000” → 8000 W, „TruDisk 6000 (L68)” → 6000,
„TruDisk 8000 v2” → 8000; ilma nimeta üks arv 750–30 000 W või „6 kW”; mitu erinevat sobivat arvu = vigane rida teatega, mitte
arvamine); sobitamata ridu ei looda, need on kinnituses loetletud – ja
**Ekspordi…** (mälus olev loend kõigi võtmetega, kena JSON UTF-8, arvud punktiga). Salvestus (`SettingsRepository.SaveMachinesAsync`)
hoiab võtmed, mida leht ei tunne (`Raw` on nüüd JsonElement-kloonid, tüüp säilib). Pärast iga muudatust täidab kalkulatsiooni
leht masinavaliku uuesti (`SharedState.MachinesChanged`).

Reeglid (ülevaatuse parandused F1–F4, F6): nimi **ja Monitori kood** (antud või nimest tuletatud: „Disc 1” ja „DISC-1” annavad
mõlemad DISC1) peavad olema masinate vahel kordumatud (tõstutundetult) – „Lisa masin” ja salvestus keelduvad teatega, mis nimetab
masina, kellel kood juba on (`MachineCatalog.ValidateNewName` / `MonitorCodeError`). Id ja nimi trimmitakse laadimisel,
salvestusel ja ekspordil; äärmiste tühikutega id on kontrollis hoiatus, tühi id viga. Kalkulatsiooni masinavalik ei jää kunagi
tühjaks ei sunnita: kalkulatsioonis on tühi valik („Vali masin”) kohustuslik; kui ükski masin pole aktiivne ja nähtav, hoiatab käivitus
(`MachineCatalog.ActiveMachines`, ka käivitusel). Käivitusel laetakse `machines.json` endiselt leebelt
(`SettingsRepository.LoadMachinesAsync`: tekst-arv, mida ei saa lugeda, → vaikeväärtus), et vana fail ei peataks rakendust, aga
sama range kontroll (`ConfigValidator.ValidateMachinesFileAsync`) käib kohe pärast laadimist: kõik märkused logisse (Logid leht),
arv olekuribale ja Error-tasemel vead ühe teatega – vale tüüp ei jää vaikseks.

Seaded leht: **Impordi settings.json** / **Ekspordi settings.json** sama mustriga (JSON-objekt, vahemikud, varukoopia
`settings.json.backup_<aeg>`, tundmatud võtmed säilivad; kalkulatsioon loeb seaded kohe – `SharedState.SettingsChanged`). Jüri „sama on
ka seadmete all” on siin tõlgendatud kui settings.json import/eksport Seaded lehel.

Testid: `dotnet run -c Release --project tests/Machines.Config` (tarnitav machines.json ja ConfigValidator, edasi-tagasi tundmatute
võtmetega, range kontroll sh tüübid, aktiivne masin ja trimmitud id, `ReplaceFile`, Masinagruppid.xlsx sobitamine ja võimsus sh
sufiks ja mitmeti mõistetav tekst, lisa/eemalda reeglid, Monitori koodi kordumatus, settings.json); `tests/Ui.Smoke` (uued nupud,
TruTopsi väljad, „Lisa masin” dialoogi nime- ja koodikontroll); `tests/Monitor.Export` (tarnitavad Monitori koodid).

## Lõikeaeg masina kaupa (2.7.16)

Siht (D1): puhas lõikeaeg (Monitori veerud C/D) järgib masina **oma programmeerimissüsteemi** aega – Star 12 ja Fiiber BySofti
`Cuttingtime`, Disc ja Laser 1 TruTops Boosti LST-aeg, Gaas TruTops V09. Kõik sihid on simulatsioonid, mitte masinast mõõdetud ajad.
Täielik kirjeldus: `analyys\db_analyys_2026-09-29\SPETSIFIKATSIOON_2.7.16_LOPLIK.md` ptk 1; mõõdetud täpsus ja Monitori muutus
`MUUDATUSTE_LOGI.md` 2.7.16 p 1–2.

- **Allikate järjekord masina kaupa**: `settings.json` `cut_time_source_by_machine` (`AppSettings.CutTimeSourceByMachine`; lubatud `ltt`,
  `calibration`, `bysoft_par`, `rules`; `rules` alati viimane). Tarnitud: star12, fiiber `["calibration","bysoft_par","rules"]`; disc,
  laser1, gaas `["ltt","calibration","rules"]`; võtmeta masin = 2.7.15 „auto” (`ltt → calibration → rules`). Üldine `cut_time_source`
  `ltt` / `calibration` kirjutab masinate järjekorra üle nagu 2.7.15-s. `CutTimeSources.Order(settings, machine)` annab normaliseeritud
  loendi; `PricingService.Calculate` võtab esimese kasutatava allika; `CalcResult.CutTimeSourceKind` ütleb, mis võitis (`ltt`,
  `calibration`, `nearest_layer`, `bysoft_par`, `rules`).
- **TRUMPF „boost”** (`machines.json`, `MachineConfig`, konstandid `Core\Models\LttBoostParams.cs`): `ltt_model` calculate / **boost**
  (koodi vaikeväärtus calculate = 2.7.15 bitt-täpselt), `ltt_class_mode` rules_area / **size** (auk on KK, kui suurim külg ≤
  `kk_size_factor` × paksus, vaikimisi 1,0; muidu GK; MK väljas, `mk_size_factor` 0), `ltt_table_source` rpt / **lst** (Laser 1),
  `ltt_variant_rules[]` (regex LTT rea nimel + gaas + paksusvahemik + skoor; duplikaatide järjekord Σ skoor → LST `PracticeCount` → 2.7.15
  järjekord), `ltt_boost{}` (`corner_accel`, `start_accel`, `corner_s`, `contour_s`, `feed_factor`, `pierce_factor`, `lead_in_factor`,
  `rapid_m_min`, `kk_size_factor`, `mk_size_factor`, `kk_size_table[]`, `pierce_fallback[]`, `corner_cool_factor`,
  `row_accel_materials[]`; vahemikud `LttBoostParams.NumberRanges`, väljaspool = validaatori viga). Valem `LttCutTimeModel.PartTimeBoost`:
  kontuuri aeg = L/v + torge (puudumisel `pierce_fallback`) + nurgad × v/a + kontuuri algus v/a + `contour_s` (+ pealesõit, jahutus,
  kiirkäik – vaikimisi väljas). Tarnitud: disc a 33,3 m/s², c 0,61 s, `row_accel_materials` ["AlMg3"], 10 variandi reeglit; laser1 a 16,6,
  c 0,40, `pierce_fallback` (O2 18–22 mm 1,9; 22–37 5,0; 37–50 7,2; ≥ 50 17 s; N2 18–22 1,5; ≥ 22 3,5 s), 4 reeglit; gaas a 2,8, c 0,63.
  Need on efektiivsed sobitusparameetrid (mitte telje kiirendused). `ltt_corner_cycle_s` andmeparandus: disc/fiiber 0,138, gaas 0,147,
  laser1/star12 0,09 (ainult „cycle” nurgamudel). `LttPartTime` uued väljad `RapidS`, `CoolS`, `FallbackPierceCount`; `ClassSummary`
  algab „boost; ”.
- **LTT read LST-failidest** (`ltt_table_source = lst`): `ConfigData\ltt_lst.json` (sama vorm kui `cutting_parameters.json`, read
  `Id ≥ 9 000 000`, lisaveerud `fs_source`, `fs_practice_count`, `fs_leadin_gk_mm`, `fs_leadin_kk_mm`, `fs_corner_cool_s`,
  `fs_last_date`; JSON-i eksportides rpt/xlsx/csv fs_* veerge ei kirjutata). Laeb `SettingsRepository.LoadCuttingParametersAsync` →
  `CuttingParameterTable.Lst`. Kui failis pole masina grupi ja võimsusega ridu, kasutatakse rpt ridu ja `LttLookup.Note` saab
  „LTT kontrollimata: LST-tabel puudub, kasutatud rpt” (→ `CalcResult.LttUnverified`, lõppkontroll H18). rpt TC44 „-O2” rida N2 gaasile
  saab boost- või lst-masinal märkuse „LTT kontrollimata: rea nimi O2, gaas N2 (TC44 rpt kohatäide)”; calculate + rpt (profiil 2.7.15)
  märkust ei lisa. LTT lehe rpt-import säilitab `Lst`-i (`LttPage.WithLst`).
- **Bystronic**: FIBER1 kalibreering (`cut_time_calibration.json`, `machine_id = "fiiber"`, 28 kihti, `sheet_time_s.fiiber = 52`,
  `provenance_by_machine.fiiber`); kihi väli `disabled` (tõene → allikas vahele). BySofti PAR-mudel (`Core\Services\BySoftParModel.cs`,
  parameetrid `par_model.<masin>` `{k_v, a_corner, a_start, c_pierce, c_contour, c_part}`; komplekt S0/S1/S3 reeglistikust
  `ByFiber_N2/O2.box`; PAR-read vahemälust `ConfigData\bysoft_par.json`, tee `bysoft_par_cache_path`; variandid alus → `_Quality` →
  `_Speed`; kuni 1 mm väljaspool lähim paksus „ekstrapoleeritud”). PAR-aeg annab `CutTimeCalibrated = true`, `CutTimeBySoftPar = true`,
  allikatekst „BySoft PAR: <fail>, komplektid S0 × n, S3 × m”. Kalibreeringu praktika gaas arvutatakse ainult masinal, kelle järjekorras on
  `calibration` (või võtmeta); valitud gaasi kehtivuse alus on masina enda kihid + star12 kihid (`CutTimeModel.GasPracticeMachines`), et
  FIBER1 kihid ei muudaks teiste masinate 2.7.15 tulemust. Madal täpsus: `settings.json` `low_accuracy_mdape_pct` (25 = 2.7.15) →
  `CalcResult.LowAccuracy`, PAR-kihtidel `par_accuracy[]` tabelist. `MakeInputHash` sisaldab masina järjekorda ja PAR-tabeli sõrmejälge
  (`parFingerprint`, `CalcPage.RecalcRow` annab `SharedState.CutTimeCalibration?.Par?.Fingerprint`).
- **Lõikeaja profiil 2.7.15 / 2.7.16** = 4 võtit masina kohta (`ltt_model`, `ltt_class_mode`, `ltt_table_source`,
  `cut_time_source_by_machine[id]`; profiil 2.7.15: calculate, rules_area, rpt, fiiber `["ltt","rules"]`, teised
  `["ltt","calibration","rules"]`). Tüübitud: `Core\Services\CutTimeProfile.cs` (`IsLegacy`, `ProfileOf`, `ApplyLegacy`, `Apply2716(m, s,
  shipped, shippedOrder)`, `CloneAsLegacy`); JSON-tasemel `Infrastructure\Persistence\CutTimeProfiles.cs` (uuendus, pakett). Mõlemad
  annavad sama tulemuse (`tests\Config.Upgrade\ProfileEquivalenceTests`). Tarnimata masinal: `Vendor` sisaldab „Bystronic” → calculate +
  `["calibration","bysoft_par","rules"]`, muidu boost koodi vaikeväärtustega. NB: võtmeta fiiber ei ole profiil 2.7.15, sest tarnitud
  tabelis on FIBER1 kihid. `PricingService.TimeCorrectionWarning` lisab profiiliga 2.7.16 „ajad: TruTops Boost (2.7.16) …” / „ajad:
  BySoft (2.7.16) …”.
- Tarnitud `machines.json`-i muudetakse **tekstina** (mitte `SerializeMachines`-iga uuesti genereerides): Machines.Config kontrollib, et
  igal masinal on viis `handling_*` võtit väärtusega `0.0`.

## Seaded → vahekaart „Lõikeaeg ja inimfaktor” (2.7.16)

`SettingsPage` teine `TabItem`, sisu `App\Views\Settings\CutTimeHumanFactorTab.xaml(.cs)` + osafailid `.Machine.cs`, `.BySoft.cs`,
`.HumanFactor.cs`, `.Sample.cs`, abiklassid `CutTimeImports.cs` (LST/PAR import taustalõimes), `HumanFactorEditing.cs` (masina erandi
diff, legacy → kaalupõhine, tabelite kontroll), `App\Common\MachineTimeFields.cs` (masina ajaväljade lugemine ja piirid ühes kohas;
`MachinesPage` `TryReadLttFields` / `TryReadTruTopsCalculateFields` / `TryReadHumanFactorFields` delegeerivad sellele). Väljade täisnimekiri
ja `x:Name`-id: spetsifikatsioon ptk 4.2 ja aruanne `ryhmad_2.7.16\aruanded\w2-settings.md` ptk 3.

Plokid (Expander-id, v.a plokk 2, mis on alati nähtav): 1 lõikeaja allikas ja profiil (`RbCutTimeAuto/Ltt/Calibration` liikusid siia;
masina järjekord `LstSourceOrder` üles/alla/lisa/eemalda; `RbProfile2716/2715`, `BtnRestoreShippedProfile`, näidik `TxtProfileState`;
`low_accuracy_mdape_pct`) · 2 masina valik (kõik `machines.json` masinad, peidetud ja välja lülitatud märkega) · 3 TRUMPF LTT (kõik
masina LTT võtmed, sh seni failis peidus `ltt_corner_model`, `ltt_corner_cycle_s`, `ltt_lead_in`, `ltt_option_pcs`, `gas_hourly_rate`,
`consumables_hourly_rate`; `ltt_kk_factor`, `ltt_mk_factor` settings-ist; boost 11 arvu + DataGrid'id `GridVariantRules`,
`GridKkSizeTable`, `GridPierceFallback`; LST kaust `lst_import_folders.<id>` ja „Impordi LTT LST-failidest…”) · 4 BySoft
(`bysoft_par_folders.<id>`, `bysoft_rule_folder`, `bysoft_par_cache_path`, „Loe PAR-id”, PAR-tabel + „Salvesta PAR-tabel”, PAR-mudel,
kalibreeringu kihid masina filtriga (v, torge, detaili aeg, `disabled` muudetavad) + „Salvesta kalibreering” / „Taasta tarnitud” /
„Impordi kalibreering…”, `sheet_time_s` ja `par_accuracy` ainult lugemiseks, hoiatus kui `sheet_cycle_s` ≠ `sheet_time_s`) · 5
masinapoolne aeg (`sheet_cycle_s`, `between_parts_s`, `pallet_changer` jah/ei/teadmata, `auto_loader`, `sheet_cycle_with_manual_load`)
· 6 inimfaktori tegevused, tingimused, legacy-bänner + „Vaheta kaalupõhisele”, „Kinnita inimfaktori ajad”, „Ekspordi/Impordi
inimfaktor…”, linnuke „Muudan valitud masina erandit” · 7 kaaluklassid `sheet_classes[]`, `part_classes[]` · 8 lehtede hinnang · 9
näidisarvutus (`JobTime.Compute` elavalt salvestamata väärtustega; „Jüri näide 1” 9,3 min, „Jüri näide 2” 53,0 min) · 10 väljundid,
hind ja lõppkontroll (`ChkHumanFactorMonitor`, `ChkHumanFactorPdf`, `ChkTotalTimeInPrice`, `pricing.*`, `final_check.*`) · 11 seadete
paketi nupud. „Nesting ja eksport” sai välja `TxtNestPatience` (`nest_patience_s`, 0–600 s, vaikimisi 10).

Salvestamine:

- `settings.json` väljad salvestuvad automaatselt (1,5 s) nagu senised; masinapõhised võtmed (`cut_time_source_by_machine`,
  `lst_import_folders`, `bysoft_par_folders`) valitud masina alla; järjekorra võti kirjutatakse ainult kasutaja muudetud loendist
  (`_orderDirty`), et võtmeta masin ei saaks võtit vaikselt.
- `machines.json`: „Salvesta masin” → `MachineTimeFields` kontroll → `LoadMachinesAsync()` (kõik masinad) → muudetud masin asendatakse id
  järgi (`MachineTimeValues.ApplyTo`, ka `Raw`) → `SaveMachinesAsync(kõik, backup: true)` → `SharedState.Machines =
  MachineCatalog.ActiveMachines(kõik)` → `RaiseMachinesChanged`. **Mitte kunagi `SaveMachinesAsync(SharedState.Machines)`** – see
  kustutaks peidetud ja välja lülitatud masinad.
- Profiil: `SaveProfileAsync` → `CutTimeProfile.ApplyLegacy` / `Apply2716` (tarnitud masin ja järjekord `ConfigDefaults`-ist:
  `new SettingsRepository(ConfigUpgrade.DefaultsDir)`) → loend täidetakse enne salvestust → **enne** `settings.json` (lehe kontroll),
  **siis** `machines.json`; kui settings ei salvestu (vigane väli lehel), taastatakse eelmine järjekord ja machines.json-i ei puudutata.
- `human_factor.json`, `cut_time_calibration.json`, `bysoft_par.json`: oma nupuga (kontroll → varukoopia → atomaarne asendus).
  Legacy-väärtuste muutus kirjutatakse ka `machines.json` `handling_*`-i (`HumanFactorRepository.SyncLegacyToMachines`, täisloend).
- Masinad leht: inimfaktori plokk on ainult lugemiseks (link `MainWindow.OpenCutTimeSettings(id)` avab vahekaardi masinaga);
  malli järgi lisatud masin saab `cut_time_source_by_machine[mall]` ja `human_factor.json` malli ploki; eemaldamine kustutab mõlemad.

Testid: `tests\Machines.Config\SettingsTabTests.cs` (edasi-tagasi, profiil, täisloend), `tests\Ui.Smoke\CutTimeTabSmoke.cs` (152 ptk 4.2
nimega elementi, piirid, näited, profiil, peidetud masin, lehel hoitud vahekaart). Renderid (mitte repos):
`analyys\db_analyys_2026-09-29\ryhmad_2.7.16\aruanded\w2-settings\renders_voor1\` (122 PNG).

## Seaded → vahekaart „Jõudlus” (2.7.17)

`Views\Settings\PerformanceTab.xaml(.cs)`, Core `Services\PerformanceSettings.cs` (puhtad arvutused), App `Services\SystemInfoProvider.cs`
(RAM, vaba mälu, loogilised tuumad, graafikakaardid WMI kaudu 1 s piiriga, WPF renderdusaste), `Services\PerformanceApplier.cs`
(`ApplyRenderModeFromConfig` käivitusel enne esimest akent; `NestMemory`/`NestLimits` iga nestingu alguses). 11 võtit `settings.json`-is:
`perf_nest_memory_mode` auto | percent | mb (auto = väiksem kahest – 50 % RAM-ist või vaba − 1 GB –, vähemalt veerand RAM-ist
512 MB … 2 GB), `perf_nest_memory_pct` 10–90, `perf_nest_memory_mb` 512–262144, `perf_nest_cpu_mode` auto | count,
`perf_nest_cpu_count` 1–256, `perf_nest_cpu_reserve` 0–8, `perf_nest_priority` normal | below_normal | idle, `perf_render_mode`
auto | hardware | software (järgmisel käivitusel; `hardware` = `auto`, WPF-is riistvaralist ei saa peale sundida),
`perf_redraw_min_interval_ms` 100–5000, `perf_log_heartbeat_s` 0 | 5–600, `perf_failed_runs_keep` 0–50 (0 = uusi tõendikaustu ei salvestata, olemasolevaid ei kustutata). Nesting-mootor on
protsessoriprogramm (GPU-koodi ei ole) – graafikakaart joonistab ainult akent. Tuumade piirang on afiinsusmask (lahendajal lõimede
arvu võtit ei ole). Testid: Machines.Config `PerformanceSettingsTests.cs`, Config.Upgrade `Upgrade2717Tests.cs`, Settings.Package
`Perf2717PackageTests.cs`, Ui.Smoke `PerformanceTabSmoke.cs` ja `NestRunWiringSmoke.cs`; tõlked `UiLanguage.Perf2717.cs`
(`English27*`, `Prefixes27*`). Aruanne `analyys\nest_crash_2026-10-01\aruanded\perf.md`.

## Seadete pakett, varukoopiad ja konfiguratsiooni uuendus (2.7.16)

- **Pakett** `Calculaator_seaded_<arvuti>_<yyyyMMdd_HHmm>.zip` (`Infrastructure\Persistence\SettingsPackage.cs`, `System.IO.Compression`):
  `manifest.json` (`format` calculaator-settings-package, `schema` 1, `app_version`, `files[] {path, kind, sha256, bytes}`, `excluded[]`),
  `config\*.json`, `assets\logo.<ext>`. Alati: settings, machines, human_factor, technologies, cut_time_calibration, nesting_profiles,
  part_operations, sheet_formats, features; linnukesega: materials („Materjalid ja hinnad”, vaikimisi sees), cutting_parameters +
  trutops_rules + ltt_lst + bysoft_par („Tehnoloogiatabelid”, vaikimisi väljas, hoiatus), clients (vaikimisi väljas). Alati väljas:
  `server.json`, `monitor_api_password`, `monitor_api_username`, iga võti `/password|secret|token|api_key/i` (loetletakse `excluded`-is);
  vigane JSON jäetakse välja hoiatusega. Import (`Open` → `SettingsPackageDialog` → `Apply`): manifest, `format`, `schema ≥ 2` → keeldumine,
  sha256, tee `..`/absoluutne → keeldumine; iga fail oma validaatoriga (`SettingsPackage.RegisterValidator(fileName, Func<string,
  IReadOnlyList<ValidationIssue>>)`; settings `ConfigValidator.ValidateSettingsJson`, machines `ValidateMachinesJson`, human_factor
  `HumanFactorRepository.ValidateJson` – registreerib `MainWindow` staatiline konstruktor); eelvaade `ConfigDiff.Compare` (settings
  võtmete kaupa, machines masina ja välja kaupa + `MonitorCodeChanged`, human_factor sektsioonide kaupa, LTT ridade arv ja sõrmejälg,
  materials arvudena); varukoopia `pre-import`; rakendamine `ConfigFileExchange.ReplaceFiles` järjekorras materials → machines →
  human_factor → technologies → cut_time_calibration → settings → muud, kõik või mitte midagi; selle arvuti saladused jäävad impordil alles;
  kaustaimport (vana paigalduse juur, `programm` või `programm\ConfigData`; `SettingsPackage.IsConfigFolder`) pakub kõiki `*.json` faile
  ja käivitab pärast uuendust; lõpus `MainWindow.ReloadConfigAsync()`. Dialoogi failide linnukeste sisu on `TextBlock` (failinime
  alakriips ei ole kiirklahvi märk).
- **Varukoopiad** (`ConfigBackups`): `%LOCALAPPDATA%\FinestSteelCalculator\backups\ConfigData_<yyyyMMdd_HHmmss>_<põhjus>.zip`, alles 20
  viimast; „Taasta varukoopiast…” (`BackupRestoreDialog`) taastab kõik-või-mitte-midagi, hiljem tehtud faile (nt `ltt_lst.json`) ei
  kustuta (`KeptFiles`). Iga asendatud fail saab lisaks `.backup_<aeg>` koopia.
- **ConfigDefaults**: `Calculaator.csproj` kopeerib `ConfigData\*.json` ka kausta `ConfigDefaults\` (build ja publish), **välja arvatud**
  cutting_parameters, trutops_rules, ltt_lst, bysoft_par, clients, human_factor. Rakendus sinna ei kirjuta; see on uuenduse ja „Taasta
  tarnitud” allikas. `settings.json` `config_version` = „2.7.17” (2.7.17: `ConfigUpgrade.TargetVersion` 2.7.17 lisab 2.7.16
  paigaldusele 11 võtit `perf_*`, varukoopia `pre-<sihtversioon>`; „Taasta vana” jääb kehtima ka järgmise versiooni vaiksel uuendusel).
- **Uuendus** (`ConfigUpgrade`, `App.OnStartup` → `RunSilent`, ilma UI-ta): tuvastus `System.Version.TryParse` (`config_version` puudub /
  tühi / parsimatu / < 2.7.16); varukoopia `pre-2.7.16`; `JsonNode`-tasemel lisatakse ainult **puuduvad** võtmed (settings 8 tipptaseme
  võtit + `cut_time_source_by_machine` puuduvad masinad; machines tarnitud masinatel `ltt_model`, `ltt_class_mode`, `ltt_table_source`,
  `ltt_variant_rules`, `ltt_boost`; cut_time_calibration `par_model`, `sheet_time_s`, `par_accuracy`, `provenance_by_machine` + masinate
  kirjed, kellel kirjeid pole); erireegel `ltt_corner_cycle_s`: täpselt 0,09 ja nurgamudel ≠ cycle → tarnitud, muidu jääb + märkus;
  tundmatu masin jääb muutmata (calculate, 2.7.15 järjekord) + märkus; vigane fail → seda ei uuendata, `config_version` jääb kirjutamata;
  idempotentne; serverist tulevaid faile ei muudeta. Olek `%LOCALAPPDATA%\FinestSteelCalculator\upgrade_state.json`
  (`profile_choice_pending` ainult päris 2.7.15 → 2.7.16 üleminekul, `declined_version`, `fresh_import_answer`). Pärast peaakent
  `ShowPendingConfigUpgradeAsync`: `ConfigUpgradeDialog` (muudatused, Monitori mõjutabel mõõdetud arvudega – MUUDATUSTE_LOGI 2.7.16
  p 2 –, masina kaupa 2.7.16 / 2.7.15 → `ApplyProfileChoice`; teade + linnuke, kui `cut_time_source ≠ auto`; „Rakenda” / „Jäta praegu
  vahele” / „Taasta vana”) või värskes kaustas (`IsFreshInstall`: ConfigData baitidena = ConfigDefaults ja olekufaili pole) küsimus „Kas
  importida seaded vanast paigaldusest?”. Nupud SettingsPage-il („Server ja failid” plokk `ConfigLifecyclePanel` ja vahekaardi plokk 11):
  eksport, import, „Impordi vanast paigaldusest…”, „Taasta varukoopiast…”, „Käivita konfiguratsiooni uuendus uuesti” (`RunForced`,
  tühistab „Taasta vana” märke). `human_factor.json` loob ja migreerib `HumanFactorRepository`, mitte `ConfigUpgrade`.
- Testid: `tests\Settings.Package` (57), `tests\Config.Upgrade` (65; fikstuur `Fixtures\c5c875e\*.json` = `git show c5c875e:…`),
  Ui.Smoke `ConfigLifecycleSmoke.cs`. Uus Ui.Smoke jaotis = uus fail `tests\Ui.Smoke\<Nimi>Smoke.cs` klassiga `ISmokeSection`
  (`SmokeRegistry`), `Program.cs`-i ei muudeta. Tõlked uutesse partial-failidesse `App\Services\UiLanguage.<Rühm>2716.cs`
  (`English2716*`, `Prefixes2716*`).

## Kohalikud proprietaarsed andmefailid: `tools\LttFromLst` ja `tools\BySoftParCache` (2.7.16)

Mõlemad on C# konsoolid (`Calculaator.sln` kaust „tools”, viitavad Infrastructure'ile), loevad allikaid **ainult lugemiseks** ja
kirjutavad ainult `--out` faili. Väljundid on `.gitignore`-is (`src/Calculaator.App/ConfigData/ltt_lst.json`, `bysoft_par.json`,
`*.tmp`) ja ei lähe kunagi repo ega paketti; seadete paketti ainult linnukesega „Tehnoloogiatabelid” (vaikimisi väljas). Rakenduse
Seadete nupud „Impordi LTT LST-failidest…” (`LstLttImporter.Import` + `Save`) ja „Loe PAR-id” (`BySoftParImporter.Import` +
`ReplaceMachine` + `SaveBySoftParAsync`) teevad sama taustalõimes ja on Jüri arvutis (ilma .NET SDK-ta) mugavam tee. NAS-i kaustade
asemel eelista kohalikke koopiaid `analyys\db_analyys_2026-09-29\korpus\`.

**`tools\LttFromLst` → `ConfigData\ltt_lst.json`** (Laser 1 kasutab `ltt_table_source = lst`; Disc read tulevad kaasa, aga tarnitud
Disc kasutab rpt):

```bat
dotnet run -c Release --project tools\LttFromLst -- --src "\\192.168.0.5\Data\Laser1" --src "\\192.168.0.5\Data\TruTopsFiiber" --out "src\Calculaator.App\ConfigData\ltt_lst.json"
rem kohalikud koopiad:
dotnet run -c Release --project tools\LttFromLst -- --src "analyys\db_analyys_2026-09-29\korpus\Laser1" --src "analyys\db_analyys_2026-09-29\korpus\TruTopsFiiber" --src "analyys\db_analyys_2026-09-29\jyri_andmebaasid\Lõikefailid\Trutops" --out "src\Calculaator.App\ConfigData\ltt_lst.json"
```

- Argumendid: `--src <kaust>` (üks või mitu; kohustuslik), `--out <tee\ltt_lst.json>` (kohustuslik), `[--since yyyy-MM-dd]` (ei ole
  soovitatav: vanemate tabelite `PracticeCount` kaob), `[--machine laser1|disc|fiiber|all|TC44/24000]` (vaikimisi kõik), `-h`.
- Loeb `*.lst` failid alamkaustadest (cp1252; ühes failis võib olla mitu programmi BD…ED; loetamatu alamkaust läheb aruandesse ja import
  jätkub); masin tuvastatakse `LTT_STAMM.Maschinentyp` + `Lasernennleistung` järgi (TC44/24000 → laser1, TC41/8000 → disc), mitte kausta
  nime järgi. Iga (grupp, võimsus, tabeli nimi) kohta üks rida, väärtused uusimast programmist, `Id = 9 000 000 + n`, lisaveerud
  `fs_source` „LST”, `fs_practice_count`, `fs_leadin_gk_mm`, `fs_leadin_kk_mm`, `fs_corner_cool_s`, `fs_last_date`. Olemasolevas
  väljundfailis asendatakse ainult sama grupi ja võimsuse read; rpt-ridu ei puututa. Konsooli aruanne: tabeleid grupi kaupa, programme,
  kuupäevavahemik, vahele jäetud failid.
- Tulemus selles arvutis (30.09.2026, kolm allikat): 14 875 faili, 25 242 programmi (vahele: masin 4, `LTT_STAMM` puudub 306) → **205
  rida** (TC41 8000 W 117 tabelit / 21 066 programmi, 2018-07-17 … 2026-09-29; TC44 24000 W 83 tabelit / 3861 programmi, 2025-03-11 …
  2026-09-29; TC16 5 kW 4; TC33 6 kW 1), 23,7 s. Ilma failita arvutab Laser 1 rpt TC44 ridadega ja allikas ütleb „LTT kontrollimata”
  (viga TruTopsi suhtes 25,7 % vs 5,5 % failiga).

**`tools\BySoftParCache` → `ConfigData\bysoft_par.json`** (Star 12 ja Fiiber allikas `bysoft_par`, kasutusel kalibreerimata kihtides):

```bat
dotnet run -c Release --project tools\BySoftParCache -- --machine star12 --par "\\192.168.0.5\Data\Bystronic\BystronicData\BySoft7\Parameter\ByLaser_12000_Fiber\L605\SSC_V2\ByStarFiber6225_L605_12000_SSC2_20190913" --rules "\\192.168.0.5\Data\Bystronic\BystronicData\BySoft7\System\CuttingRuleSets" --out "src\Calculaator.App\ConfigData\bysoft_par.json"
dotnet run -c Release --project tools\BySoftParCache -- --machine fiiber --par "\\192.168.0.5\Data\Bystronic\BystronicData\BySoft7\Parameter\ByLaser_6000_Fiber\L300\BIMO2\ByStar_Fiber_3015" --rules "\\192.168.0.5\Data\Bystronic\BystronicData\BySoft7\System\CuttingRuleSets" --out "src\Calculaator.App\ConfigData\bysoft_par.json"
```

- Argumendid: `--machine star12|fiiber`, `--par <PAR-kaust>`, `--out <bysoft_par.json>` (kolm kohustuslikku), `--rules <CuttingRuleSets
  kaust>` (ilma selleta hoiatus: kõik augud komplektiga S0), `[--dry-run]` (ainult aruanne), `[--verbose]` (vahelejäetud failid põhjustega),
  `-h`. Kohalikud koopiad: `analyys\db_analyys_2026-09-29\korpus\BySoft7_Parameter\…` ja `korpus\BySoft7_CuttingRuleSets`.
- PAR = UTF-8 XML (`ParameterValues/Parameter Name Idx Val`), failinimi `<Masin>_<Pea>_<Võimsus>_<materjal>_<paksus>[_<fookus>]_<gaas>[_variant].PAR`;
  kaustast võetakse enim esinev masin × pea × võimsus; variandid alus → `_Quality` → `_Speed`, `_Plastic Foil`, `_BEAMSH`, `_Strenx700`
  ja tundmatud jäetakse vahele; `.box` = gzip + XML (OpMode1 → S0, OpMode2 → S1, OpMode4 → S3). Väljundis asendatakse ainult selle masina
  read, teiste masinate read jäävad; vana fail jääb `<fail>.backup_<aeg>` koopiaks. Käivita mõlema masina jaoks järjest samasse faili.
- Tulemus selles arvutis: star12 129 PAR-faili, kasutatud 102 → 816 rida + 149 reeglit; fiiber 121 faili, kasutatud 83 → 664 rida; kokku
  **1480 rida**. Ilma failita: `bysoft_par` allikas ei kehti, star12/fiiber lähevad kalibreering → reeglid (Jüri valimis kasutab PAR-i
  2 / 7 programmi 201-st).

Tähelepanu arendaja masinas: build kopeerib `ConfigData\ltt_lst.json` ja `bysoft_par.json` exe kõrvale (`bin\…\ConfigData`) ja testide
väljundkaustadesse – rakendus laeb need automaatselt; pakendamisel (`publish`) tuleb need välja jätta ja enne testi „ilma” koopiad
kustutada.

Muud tööriistad: `tools\trutops_rules_export.py` (nagu 2.7.15; „0,1 s klass” valitakse nüüd masina enda `TcNCZyklus`-ist, mitte
fikseeritud vahemikust 0,09…0,125 s) ja `tools\cut_time_calibration\` (`extract_ncp.py`: S2 = märkimine, S7 = kile aurustamine, mõlemad
perimeetrist ja torgetest väljas; `fit_cut_time.py --machine fiiber --sheet-time-s 52 --merge-into src\Calculaator.App\ConfigData\cut_time_calibration.json`,
lisaks `--exclude-files`, `--holdout-json`; STAR12 kirjed muutmata, sest S2/S7 parandusega ümbersobitus andis 8,72 % > 7,9 %).

## Inimfaktor ja töö koguaeg (2.7.16)

- `ConfigData\human_factor.json` (skeem `finest.human_factor` v1; **ei tarnita**, `HumanFactorRepository.LoadAsync(configDir, kõik masinad)`
  loob selle esimesel käivitusel `HumanFactorConfig.Defaults()`-ist ja migreerib): `activities` (10 tegevust), `sheet_classes` S0–S3,
  `part_classes` P0–P4, `conditions[]`, `machine_side` (`sheet_cycle_s`, `between_parts_s`, `pallet_changer`, `auto_loader`,
  `sheet_cycle_with_manual_load`), `pricing`, `estimate`, `final_check`, `machines.<id>` (sügav ülekirjutus `EffectiveFor(id)`; `mode`
  weighted / legacy + `legacy{}`), `migrated_from`, `updated_by` (tühi = kinnitamata). Täisnäidis spetsifikatsiooni ptk 2.2. Vaikeväärtused
  masina kaupa: `sheet_cycle_s` 28 / 38 / 0 / 0 / 52 (disc / laser1 / gaas / star12 / fiiber), `between_parts_s` 0,36 / 0,44 / 0,38 / 0 / 0.
  Validaator (`ValidateJson`): viga → fail jääb kasutamata, `Defaults()` + hoiatus, faili üle ei kirjutata. Migratsioon: masin, kellel
  `machines.json`-is `handling_*` > 0 ja plokki pole → `mode: legacy` täpselt nende arvudega (2.7.15 valem, bitt-täpselt `HumanFactor.Job`);
  migreerimata masin (lisatud pärast laadimist) arvutab samuti 2.7.15 valemiga. Salvestus atomaarne, `.backup_<aeg>`, 10 viimast.
- Arvutus: `Core\Services\HumanFactorModel.cs` (klassid, τ ja τ·persons, blokeerimine, tingimused), `Core\Services\JobTime.cs`
  (`JobTime.Compute(JobInput, MachineConfig, HumanFactorConfig?) → JobTimeBreakdown`: `MachineLines` cut / sheet_cycle / between_parts /
  setup, `HumanActivities` Jüri järjekorras, lehtede hinnang `ceil(max(N_pind, N_bbox))`, `MachineMin`, `HumanMin`, `PersonMin`,
  `BlockingMin`, `TotalMin`, `ThroughputMin`, `PerPartShare(id)`, `HeavyPartsCount`, `PartsNotFittingSheet`, `Warnings`). `cfg == null` →
  2.7.15 fassaad. Rakenduses `App\Services\JobTimeService.Current()` / `For(sheets, rows, machine)`; `SharedState.HumanFactor`;
  `CalcRowItem.LastResult`. Testvektorid T1–T10 (`tests\HumanFactor`): T1 9,3 min, T2 53,0 min.
- Kuvamine (`App\Services\JobTimeText.cs` ühine): kaardid „MASINA AEG” / „KOGUAEG” (`CalcPage.TotalTime.cs`), plokk „AEG TÜKI KOHTA”,
  nestingu statistika (`NestPage.TotalTime.cs`), PDF leht „TÖÖ KOGUAEG” (`NestingPdfExportService`, `PageCount(sheets, true)`), Excel
  „Kokkuvõte” ja „Hinnajaotus” (`ExcelExportService.Build`), pakkumised (`QuoteRepository`, `SqliteBootstrap` veerud `machine_min`,
  `human_min`, `job_min`, `time_breakdown_json`, `cut_time_model`). Hind: `total_time_in_price` (vaikimisi väljas) → `RefreshSummary`
  teine käik `PricingService.ApplyQuantityCosts(..., extraMachineMinPerPart, extraPersonMinPerPart, operatorFactorPct, extraBlockingMinPerPart)`;
  seadistust ei liideta topelt.
- Monitor: `MonitorSheetWriter.ApplyHumanFactor(job, machine, cfg)` (uus overload; vana muutmata) ainult lülitiga `human_factor_in_monitor`
  ja kinnitatud failiga (D += `HumanMinPerPiece`, C = D × kogus); `Infrastructure\Services\Monitor\IMonitorExporter` +
  `MonitorXlsxFileExporter` (ainus teostus; API-teostust ei ole). Kuldfailid `tests\Monitor.Export\Golden\`.

## Lõppkontroll (2.7.16)

- Core (WPF-ita): `Core\Models\FinalCheckModels.cs` (`FinalCheckInput`, `FinalCheckRow`, `FinalCheckNest`, `FinalCheckHumanFactor`,
  `FinalCheckIssue`, `FinalCheckState`, `FinalCheckTrigger`, `FinalCheckMode`), `Core\Services\FinalCheck.cs` (`Evaluate` → REQ + H1–H24,
  `Fingerprint` SHA-256 16 heksamärki, `SuppressKey` masin|materjal|paksus), `FinalCheckPolicy.cs` (`ShouldOpen`, `CanConfirm`, `Confirm`),
  `FinalCheckHooks.cs` (`Gate`, `ManualOpen`, `Ensure(trigger)`, `ShowManual()`; vaikimisi `true`). Reeglite tabel spetsifikatsiooni ptk 5.3.
- Rakendus: `App\Services\FinalCheckInputBuilder.cs` (DTO täitmine `CalcRowItem.LastResult`, nestist, `JobTimeService`-ist; 2.7.15 aeg
  `PricingService.Calculate` + `CutTimeProfile.CloneAsLegacy`), `FinalCheckGate.cs` (`Ensure(owner, trigger)`; aknata ja `TestDecision`-ita →
  `true` kohe), `Views\FinalCheckWindow.xaml` (`MinWidth` 1060; tabelid 1–2 kerivad eraldi, kontrollide loend `IssuesScroll` saab leidude
  korral vähemalt 120 px ja kuni poole sisualast, H9 ülekirjutuse avamine kerib H9 rea nähtavale), `CalcPage.FinalCheck.cs`,
  `MainWindow.FinalCheck.cs`; nupp `BtnCalculate` „✔ Arvuta”; konksud `BtnSendToNesting_Click`, `NestPage.BtnBuildNest_Click`,
  `NestPage.Export.cs` (XLSX/PDF/DXF/XML), `BtnExportExcel_Click`, `QuoteHistoryPage.BtnNewQuote_Click`, menüü „Töö → Lõppkontroll…”.
  `CalcPage.IsLttFirst(machine, settings)` filtreerib LTT katvuse küsimuse; `SharedState.FinalCheck`, `NestOrigin` (H11), `PendingProject`,
  `ProjectCutTimeChange`; `ProjectFile.FinalCheck`, `CutTimeModel`. Impordil salvestatakse `SourceMeta["source_thickness_mm"]`,
  `["source_material"]` (H4, H20; `final_check.filename_patterns`).
- Testid: `tests\FinalCheck` (366), Ui.Smoke `FinalCheckSmoke.cs`.

## Lõikeaja lisandid materjali ja paksuse järgi (arenduses)

Seaded → Lõikeaeg ja inimfaktor → Lõikeaja lisandid materjali ja paksuse järgi.
Vali materjalirühm ning täida vastava paksuse „Ajalisand %” ja „Lisa min/detail”. Tabel on kõigile masinatele ühine;
paksused tulevad materjalide andmetest ja salvestatud puuduva materjali read säilivad. Koma ja punkt sobivad mõlemad.

Töö lõikeaeg = baaslõikeaeg × (1 + ajalisand / 100) + kogus × lisa min/detail.
Näide: nelja detaili baaslõikeaeg kokku 10 min, ajalisand 20% ja lisa 0,5 min/detail → 14 min.
Vaikimisi mõlemad 0; käsitsemist ja seadistust protsendiga ei muudeta. Paksust ei interpoleerita.

Seaded salvestuvad automaatselt settings.json võtmesse cut_time_adjustments ning liiguvad ka seadete paketi ja ühisseadete kaudu.
Negatiivset, mittenumbrilist või sama materjali/paksuse korduvat reeglit ei impordita. Arvutuse selgitus näitab ajalisandit eraldi.