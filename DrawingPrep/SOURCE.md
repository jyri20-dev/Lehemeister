# DrawingPrep — päritolu

Calculaatori 2.7.27 joonisepuhastaja kood (Calculaatori repo, commit `bb7107b`). Põhjus ja ülesehitus: [../docs/drawingprep-kavand.md](../docs/drawingprep-kavand.md).

Reeglid:
- Faili muudetakse ainult koos kontrolliga (`DrawingPrep.Regression` või `DxfSorter.Checks --prep-checks`) ja muudatuse kirjeldusega allpool.
- Muudetud faili veerg „Muudetud“ muuda enne `ei` → `jah (Mx)` (või `(Tx)`) ja kirjelda muudatus allpool jaotises „Muudatused Calculaatori koodis“. Alles siis: `./DrawingPrep/Test-DrawingPrepSource.ps1 -Update` (PowerShell 5.1 või 7). Skript keeldub (exit 1, tabelit ei kirjutata), kui „ei“-rea fail on muutunud, või kui tabeli fail puudub või failil pole tabelis rida. CI kontrollib räsid igal push'il.
- Uue faili korral lisa tabelisse rida räsiga `-` ja jooksuta siis `-Update`. Tabelis peavad olema kõik teegi ja testide `.cs`- ja `.csproj`-failid ning kõik `examples/` failid.
- Räsi = SHA256 faili sisust, millest on eemaldatud CR (reavahetuse kujust sõltumatu).

## Failid

| Teegi fail | Calculaatori fail | SHA256 | Muudetud |
|---|---|---|---|
| `DrawingPrep.Core/DrawingPrep.Core.csproj` | — | `af7e709b75de2f5b32af1dcf9deb748dd31c87721eba9b80548588c5584b2033` | uus (E1; E2 kommentaar) |
| `DrawingPrep.Core/AppLogger.cs` | — | `92e679c4bd234ba783bb140e3ace6235b700db0e2ded256f7cea067837470d10` | uus (M3) |
| `DrawingPrep.Core/Core/ContourGeometry.cs` | `src/Calculaator.Core/Geometry/ContourGeometry.cs` | `099b476c699eb68845af841291a30fb9c7831ba85e4bdaa3b24d1fe31889c495` | ei |
| `DrawingPrep.Core/Core/ContourInfo.cs` | `src/Calculaator.Core/Models/ContourInfo.cs` | `02029479e7c37082d392a2d02fe1ca7e2d7efa311860e18b490be15b59e4870b` | ei |
| `DrawingPrep.Core/Core/DrawingContours.cs` | `src/Calculaator.Core/Geometry/DrawingContours.cs` | `29eacb6d76c51e5de41b659c50b660902327f43d407a13c5a80cd4d91e70c24f` | ei |
| `DrawingPrep.Core/Core/DxfParseResult.cs` | `src/Calculaator.Core/Models/DxfParseResult.cs` | `c4e7224daf3568d431db3bb5bdeb1857de596bc619e7f5dee33573c26c887cf6` | ei |
| `DrawingPrep.Core/Core/IDxfImportService.cs` | `src/Calculaator.Core/Services/IDxfImportService.cs` | `162b79636be1c07d3204128190a4d6c87e5e22185a667a52c8bb1aaa0692f778` | ei |
| `DrawingPrep.Core/Core/ImportDiagnostic.cs` | `src/Calculaator.Core/Models/ImportDiagnostic.cs` | `f84826c0e4ac7dbdef6b4b7680fff14ad0adf2b10fdca1cf8fb712ae5dc3ad4b` | ei |
| `DrawingPrep.Core/Core/NestGeometry.cs` | `src/Calculaator.Core/Geometry/NestGeometry.cs` | `7edb532f0e422b3c423de201771cc73e4ff0991d4f3f0401f96aa416be1397ee` | ei |
| `DrawingPrep.Core/Core/Part.cs` | `src/Calculaator.Core/Models/Part.cs` | `43adfa092fbdd0a3e60e0e8dcdeee4246fa29da9a6d489182979a2df2b2dafdd` | ei |
| `DrawingPrep.Core/Core/PartOperation.cs` | `src/Calculaator.Core/Models/PartOperation.cs` | `a7e3a88977254ad8251db6e742439ceb67e122ff16c2f5f642a860433f7974ae` | ei |
| `DrawingPrep.Core/Core/Point2D.cs` | `src/Calculaator.Core/Models/Point2D.cs` | `cbb93663d0c001c510a0c22cc71cd2e443e841314e54689b572c2892158f6151` | ei |
| `DrawingPrep.Core/Infra/BoxImportService.cs` | `src/Calculaator.Infrastructure/Services/BoxImportService.cs` | `e295452dbbc186fb9b2b3e352c9c07234b79fbbf649a511af15e4b4232484063` | ei |
| `DrawingPrep.Core/Infra/DrawingFileAccess.cs` | `src/Calculaator.Infrastructure/Services/DrawingFileAccess.cs` | `43922b15aadd29ed14cf67753d44dc813fa33597fa163ca3c7c5b576e6a3478f` | ei |
| `DrawingPrep.Core/Infra/DxfDimensionScaleService.cs` | `src/Calculaator.Infrastructure/Services/DxfDimensionScaleService.cs` | `5c502ad518e984fc9c29070413d39de5aa4dd8564cae587be8bfaa0b9b13d938` | ei |
| `DrawingPrep.Core/Infra/DxfImportService.cs` | `src/Calculaator.Infrastructure/Services/DxfImportService.cs` | `cfc8fcacc8814c6f22f4d2b9f04a5f7c58556f8174e121c9b70de638586b80b1` | ei |
| `DrawingPrep.Core/Infra/Dxf/CurveTessellation.cs` | `src/Calculaator.Infrastructure/Services/Dxf/CurveTessellation.cs` | `7a1c870000e502937645051a05bfd9dbcc3cad3cfd1ac0a0142bd5320f9db67b` | ei |
| `DrawingPrep.Core/Infra/Dxf/DxfAsciiReader.cs` | `src/Calculaator.Infrastructure/Services/Dxf/DxfAsciiReader.cs` | `9e506dc1771529e852b1768482bad3ad2137d8f2289a8a24e52ed31b9887e6bb` | ei |
| `DrawingPrep.Core/Infra/Dxf/DxfContourBuilder.cs` | `src/Calculaator.Infrastructure/Services/Dxf/DxfContourBuilder.cs` | `4b9552008b5ef1eb88e1124f32f9dd85ce056345e67ff0781669b97b32312e26` | ei |
| `DrawingPrep.Core/Infra/Dxf/DxfGeometryCollector.cs` | `src/Calculaator.Infrastructure/Services/Dxf/DxfGeometryCollector.cs` | `0c18e34c75c380cef68d71a21d77c5e19972b95c823967433cd9e1cf58e5bca1` | ei |
| `DrawingPrep.Core/Infra/Dxf/DxfLayerPolicy.cs` | `src/Calculaator.Infrastructure/Services/Dxf/DxfLayerPolicy.cs` | `0b0da554eac532b2d445172c1dd206499193d20d599925cddd17cac928c4e27c` | ei |
| `DrawingPrep.Core/App/DrawingContourSelection.cs` | `src/Calculaator.App/Services/DrawingContourSelection.cs` | `88be9f50ff02c10192c291d716c7a53887e504ccef0ad4e6f03cf385053476c1` | ei |
| `DrawingPrep.Core/App/DrawingPreparationService.cs` | `src/Calculaator.App/Services/DrawingPreparationService.cs` | `b6e0eb6fd0ea9b4c569ea1ff4f511a64ec95f1f758e5778de08d961c983469cb` | jah (M1, M2) |
| `DrawingPrep.Core/App/DrawingViewCandidate.cs` | `src/Calculaator.App/Services/DrawingViewCandidate.cs` | `9c009dbe91220a234b22b849a0d3851d5287ef2ca291cc44c84a62381ecebcf7` | ei |
| `DrawingPrep.Core/App/DwgConversionChild.cs` | `src/Calculaator.App/Services/DwgConversionChild.cs` | `4a4b87cc8d87a7a424e6a312c4e31b4de63eb4ce40380c4c62201a4ecfafbfe2` | ei |
| `DrawingPrep.Core/App/DwgConversionService.cs` | `src/Calculaator.App/Services/DwgConversionService.cs` | `bdec8a8aed8018fbe3ce74dc34d3fc28e4ebb35d947f6892fd5822c8313cb7ec` | ei |
| `DrawingPrep.Core/App/DwgDimensionScale.cs` | `src/Calculaator.App/Services/DwgDimensionScale.cs` | `62fd64c7a117cc10f62d9449f29473618f9efb4d62de11bed74e17a60dc7ae13` | ei |
| `DrawingPrep.Core/App/DwgScaleDecision.cs` | `src/Calculaator.App/Services/DwgScaleDecision.cs` | `fd2c040f1f8b0bba9592b5cb868e72269afc8a074f536dcfcf5f828b7a8bc37c` | ei |
| `DrawingPrep.Core/App/PreparedDxfExportService.cs` | `src/Calculaator.App/Services/PreparedDxfExportService.cs` | `6420ba2ccd6b48f26fa1042451a86c013f86b45d37c54c653cdccfd629649d89` | ei |
| `DrawingPrep.Regression/Cleaner/CleanerChecks.cs` | — | `15fae14457b1aad3c71aeb854e6e0ab6b6c1ab6a8e0513ad8c4d94881a96e9ef` | uus (T2) |
| `DrawingPrep.Regression/Cleaner/DwgScaleChecks.cs` | `tests/Ui.Smoke/DwgScaleSmoke.cs` | `f429d5b1142587f31e08bdecebf16fc3ddb763e8fdfb7f3bebd7692893b76a67` | jah (T5, kärbitud: vt „Kontrollid, mida Calculaatorist üle ei toodud“) |
| `DrawingPrep.Regression/Cleaner/DwgScaleFixtures.cs` | `tests/Ui.Smoke/DwgScaleFixtures.cs` | `70830b770ac53bd7c92aa6e68a05c66dea14ebeeebd583f9ec8da7c5297993ef` | ei |
| `DrawingPrep.Regression/Cleaner/DwgViewChoiceChecks.cs` | `tests/Ui.Smoke/DwgViewChoiceSmoke.cs` | `f6411cd660882713a5bcff89d9ca07942840ed6ea0f8937d6d68323671635f2c` | jah (T5, kärbitud: vt „Kontrollid, mida Calculaatorist üle ei toodud“) |
| `DrawingPrep.Regression/Cleaner/PrepFixtures.cs` | — | `40295541d1de51cd3cc8e2b5a618d20646f4affc932d1dcf11bf157ec74892a1` | uus (T2) |
| `DrawingPrep.Regression/DimensionEvidenceChecks.cs` | `tests/Dxf.Import.Regression/DimensionEvidenceChecks.cs` | `850f65fe104eb2df870a345fafd7a6ab11ce668633b44c53f256154476629cf5` | ei |
| `DrawingPrep.Regression/Fixtures.cs` | `tests/Dxf.Import.Regression/Fixtures.cs` | `9c0138b66b18cd5d560cd791d5ee90a4e1b0eaa885f5f403584e9cc55572447f` | jah (T3) |
| `DrawingPrep.Regression/LockedFileChecks.cs` | `tests/Dxf.Import.Regression/LockedFileChecks.cs` | `c11a4fab6df280b1b975f53f869ba9949153d54b58d38bb8cfb65fba2ef280e6` | ei |
| `DrawingPrep.Regression/Program.cs` | `tests/Dxf.Import.Regression/Program.cs` | `235bd4816367db1ec18e87a0af88aff6b93b1f694d4d6786d1cd8fdd756bc6d0` | jah (T1, T2, T3) |
| `DrawingPrep.Regression/DrawingPrep.Regression.csproj` | `tests/Dxf.Import.Regression/Dxf.Import.Regression.csproj` | `6a85fc7bd9e89262ee63fe6307188596f6050e496d43f1c7cac977ef84d32ee6` | jah (P1) |
| `examples/drawing_preparation/sample_with_dimensions.dxf` | `examples/drawing_preparation/sample_with_dimensions.dxf` | `f4b99d3209b7a6d3e1d189d68323d2ec1018b35cd394942dce49a97d09be897f` | ei |

Tabelis on lisaks `.cs`-failidele mõlemad projektifailid ja näidisjoonis. `DrawingPrep.Core.csproj` (`uus (E1)`) on teegi projektifail: Calculaatori kolme projekti (Core, Infrastructure, App) asemel üks net8.0 teek ilma WPF-ita, paketid ACadSharp 3.8.0 ja netDxf 2023.11.10, `LangVersion 12` hoiab C# 12 ühilduvuse ja `NoWarn CA2255` vaigistab `[ModuleInitializer]` hoiatuse (`DwgConversionChild`, E3-s Worker). `examples/drawing_preparation/sample_with_dimensions.dxf` on Calculaatori sama nimega fail, muutmata (`ei`): sünteetiline ezdxf-iga loodud 100×100 joonis, kliendiandmeid selles ei ole. `DrawingPrep.Regression` kopeerib selle jooksu ajal fikstuuride kausta.

## Muudatused Calculaatori koodis

- **M1** `DrawingPreparationService.RenderPreview`: WPF-i pildieelvaadet ei looda (teek on ilma WPF-ita; korrastajal on oma eelvaade).
- **M2** `DrawingPreparationService`: Calculaatori Pythoni impordimootorit ei otsita ega kasutata (`FindPython` = null, `AnalyzeWithWorkerAsync` annab selge teate); veateade ei soovita impordimootorit paigaldada. Calculaatori haru `catch (OutlineNotClosedException ex) when (FindPython() != null)` ja selle hoiatus jäävad muutmata, kuid ei täitu kunagi, sest `FindPython()` on alati null.
- **M3** `AppLogger.cs`: Calculaatori staatilise logija asendus (vt faili kommentaari). Failikirjutus loeb logikausta üks kord kohalikku muutujasse (`SetLogDirectory(null)` teisest lõimest ei tee kontrolli ja kirjutamise vahel kausta tühjaks) ja neelab kõik erindid (halb tee, lukus fail, õigused), nagu Calculaatori originaal: logimine ei tohi analüüsi katkestada.
- **T1** `DrawingPrep.Regression/Program.cs`: juurkaust `"../../../../.."` → `"../../../.."`. Calculaatori testprojekt on `tests/Dxf.Import.Regression/` (väljund `bin/<konf>/net8.0/`, juur 5 taset üles), DrawingPrep-i oma on `DrawingPrep/DrawingPrep.Regression/` (juur 4 taset üles = `DrawingPrep/`, kus asub `examples/`). `root` kasutust on ainult üks: fikstuuride kaust `Path.Combine(root, "examples", "drawing_preparation")`.
- **T2** `DrawingPrep.Regression/Program.cs`: faili alguses (pärast `using`-e, enne esimest lauset) lippude jaotus: `--cleaner-checks` → `CleanerChecks.Run()`, `--write-prep-fixtures <kaust>` → `PrepFixtures.Write(<kaust>)`. Ilma liputa jookseb DXF-impordi komplekt (355 kontrolli) nagu enne. Iga muu `--`-ga algav argument (kirjaviga `--cleaner-check`, liigne argument, `--write-prep-fixtures` ilma kaustata) annab `Tundmatu lipp või puudulikud argumendid: …` stderr-i ja väljumiskoodi 2, et vigane lipp ei langeks vaikselt 355-kontrolli komplekti ja ei lõpeks exit 0-ga. Top-level `return <int>` nõuab, et kõik teed tagastaksid `int`-i, seega on faili lõpus `return 0;`. Uued failid: `Cleaner/CleanerChecks.cs` (`ICleanerSection` ja `SmokeContext` asendavad Calculaatori `ISmokeSection`/`SmokeContext`-i, mis vajavad WPF-i; käivitaja suunab `AppLogger`-i ajutisse kausta, sest T1b kontrollid loevad `AppLogger.LogFilePath`-i) ja `Cleaner/PrepFixtures.cs` (kuus sünteetilist joonist `DxfSorter.Checks --prep-checks` jaoks: `scale6.dwg`, `scale6.dxf`, `three-views.dwg`, `unitless.dxf`, `assumed.dxf`, `conflict.dxf`; ehitus nagu Calculaatori T3/T4/T5/V1-s). `PrepFixtures` kutsub `DwgScaleFixtures.Write` nimega, sest oma `Write(string)` varjaks `using static` kaudu tuleva `Write(CadDocument, string)`.
- **T3** `DrawingPrep.Regression/Fixtures.cs` (3 kommentaari) ja `Program.cs` (1 kommentaar): kommentaaridest on eemaldatud tegelike klientide nimed (`Client case (<nimi>)` → `Customer case`), väide kliendifailide kihtide kohta ja ühe päris joonise mõõtmistulemus (segmentide arv, aeg, mälu). Põhjus: globaalne piirang „kliendiandmeid repo'sse ei tohi panna“. Fikstuuride kihinimed (`MÕÕDUD`, `dim`, `Defpoints`) ja geomeetria jäävad: fikstuurid on sünteetilised ja kontrollid sõltuvad neist. Muutub ainult kommentaaritekst; kood, fikstuurid ja kontrollid on Calculaatori omad.
- **T5** `Cleaner/DwgScaleChecks.cs` ja `Cleaner/DwgViewChoiceChecks.cs` on Calculaatori `DwgScaleSmoke.cs` ja `DwgViewChoiceSmoke.cs` teenustaseme osa (kavand 6: T1–T10, V1–V6, ilma akendeta). Peale allpool loetletud kontrollide eemaldamise on muudetud ainult (ja lisatud punktis 7 kirjeldatud uus teenusetaseme meetod):
  1. Klass: `DwgScaleSmoke : ISmokeSection` → `DwgScaleChecks : ICleanerSection`, `DwgViewChoiceSmoke` → `DwgViewChoiceChecks : ICleanerSection`. `Title` ei nimeta eemaldatud osi (`, batch table` on ära; `chosen in the picker and in the single cleaner` → `chosen at the service level`). Klassikommentaari on lisatud kärbke märge.
  2. `using System.Windows*`, `using FinestSteelCalculator.App.Wpf.Views` ja `WpfPath` on eemaldatud, samuti `using`-id, mida järele jäänud kood ei kasuta (`DwgViewChoiceChecks`: `System.Globalization`, `System.Reflection`, `System.Text.Json`, `FinestSteelCalculator.App.Wpf`, `FinestSteelCalculator.Core.Models`; `DwgScaleChecks`: `System.Globalization`).
  3. Abimeetodid, mida kasutasid ainult eemaldatud jaotised, on eemaldatud: `DwgScaleChecks`: `Pump`; `DwgViewChoiceChecks`: konstant `Flags` ning `Pump`, `RunOnWindowThread`, `Field`, `Logical`, `ReadLog`, `Layout`, `Click`, `Fails`, `ConfirmedParts`. `DwgViewChoiceChecks.Run` ei loe enam `Application.Current.Windows`-i.
  4. `DwgViewChoiceChecks.View` ja `DwgViewChoiceChecks.StackDoc` on `internal` (kasutab `PrepFixtures`).
  5. Kolm kontrolli (T4 ×3), üks (T5 konflikt), üks (V2b) ja üks (V6) segasid teenuse tingimusi ridamudeli (`BatchDrawingRow`) tingimustega: ridamudeli tingimused ja nende ridade loomine on eemaldatud, teenuse tingimused jäid ja kontrolli tekst on vastavalt lühendatud (vt allpool).
  6. T11 ja T11b: `DwgConversionService.ChildExecutable` seatakse kontrollis `null`-iks (T11b, protsessisisene läbimine) või puuduvaks teeks (T11); `ChildMemoryLimitMb`-i ei puudutata. Jäänud kontrollide ootused ja sõnumid on Calculaatori omad; T11b sõnumites on `(converter process)` / `(in this process)` asemel ainult `(in this process)`.
  7. `DwgScaleChecks.LockedDxfFiles` on **uus meetod** (`Run`-is pärast `DamagedReasons`-i) ja selle 2 kontrolli on Calculaatori T12d teenusetaseme vasted, kirjutatud uuesti: Calculaatori T12d käis rea ja `DrawingBatchPreparationWindow` kaudu, siin lähevad samad kaks erifaili (CAD-i poolt kirjutamiseks avatud DXF ja `FileShare.None` lukus DXF) otse `DrawingPreparationService.AnalyzeAsync`-i. Põhjus: ilma nendeta ei kataks miski puhastaja analüüsi teed lukus DXF-iga (`LockedFileChecks.cs` kutsub `DxfImportService`-i, `DxfDimensionScaleService`-i ja BOX-i, mitte `AnalyzeAsync`-i). Esimene kontroll: CAD-i poolt avatud DXF annab sama tulemuse kui tavaline (100 × 50 mm, sama olek ja mõõtkava, sama valitud kontuuride arv). Teine: lukus DXF annab `DrawingFileLockedException`-i (`IOException`; DWG puhul on sama teade `InvalidDataException`-is, vt T11b) teatega `DrawingFileLockedException.MessageEt`, ilma .NET ingliskeelse tekstita, algne `IOException` jääb `InnerException`-iks. Kontrollitud: tahtlik rike (`DrawingFileAccess.OpenRead` jagamisrežiim `Read` või `DrawingFileLockedException`-i teade võetud `IOException`-ilt) annab kummagi kontrolli puhul FAIL.
  8. `DwgViewChoiceChecks.Candidates`: V2b teenuse pool on jäetud (vt „Kontrollid, mida Calculaatorist üle ei toodud“, V2b). Uus `Analyze(gap, "w-gap-choice")` asendab rea `Apply`-d ja `DrawingContourSelection.ChooseView(…, 1)` rea `ChooseView(1)`-d. Kontrollitav lause on `ScaleAssumed` haru oma („mõõtkava ×1 on eeldatud“): ainult sõna „eeldatud“ ei kõlbaks, sest `SizeText` algab samuti sellega ja haru kadumine jääks märkamata (kontrollitud: haru välja lülitamine annab FAIL).
- **P1** `DrawingPrep.Regression.csproj`: Calculaatori `tests/Dxf.Import.Regression/Dxf.Import.Regression.csproj` viitas projektile `Calculaator.Infrastructure`; siin viitab see teegile (`../DrawingPrep.Core/DrawingPrep.Core.csproj`). Lisatud `LangVersion 12` ja päritolukommentaar; `OutputType` Exe, `net8.0`, `ImplicitUsings` ja `Nullable` on samad.

## Kontrollid, mida Calculaatorist üle ei toodud

Põhjused: **WPF aken** (kontroll vajab Calculaatori WPF-akent või sellega seotud WPF-tüüpi; teegis neid ei ole ega tule) ja **Calculaator.exe alamprotsess — tuleb E3-s Workeriga tagasi**. Allpool on `check(…)` kutsete arv staatiliselt Calculaatori failis (`DwgScaleSmoke.cs` 107 → 52: 50 kopeeritud + 2 uut T12d teenusetaseme kontrolli, `DwgViewChoiceSmoke.cs` 91 → 27 kutset).

### `DwgScaleSmoke.cs` → `DwgScaleChecks.cs`

**WPF aken**, terve jaotis eemaldatud (koos `Run`-i kutsega):
- **T12** `BatchTable` (20 kutset): hulgipuhastaja tabel `DrawingBatchPreparationWindow` (veerud, rea värv, „Puhasta kõik“, „Märgi kõik kasutatavad“, käsitsi mõõtkava ja laius, kinnitatud detail, logi).
- **T12c** `BatchStop` (4): „Peata“ nupp samas aknas.
- **T12b** `SingleCleaner` (8): ühe faili puhastaja `DrawingPreparationWindow`.
- **T13** `FolderOfDrawings` (4) ja **T14** `FolderCheckIsStrict` (5): kausta läbijooks käib `DwgFixtureCheck.Run`-iga, mis juhib `DrawingBatchPreparationWindow`-t, ja T14 kontrollib seda Ui.Smoke WPF-abiklassi ennast (`DwgFixtureCheck.cs` ei kuulu kavandi järgi teenustaseme osasse). Mõlemad loovad `DrawingBatchPreparationWindow`-i ega kompileeru ilma WPF-ita.
- Abimeetod `Pump` (Dispatcher).

**WPF aken**, ridamudel: `BatchDrawingRow` ja `BatchRowLevel` on Calculaatori aknafailis `Views/DrawingBatchPreparationWindow.cs`, teegis neid ei ole. Eemaldatud ainult ridamudeli osa, teenuse tingimused jäid:
- **T3**: kontroll „rida näitab ×6 ja tegelikku laiust 100, ootab kinnitust, olek Ok“ ja kontroll „suuruse veerg näitab tegelikku suurust“ (2 kutset), koos `row3` loomisega.
- **T4**: kolme kontrolli reatingimused (`RealWidth`, `Status` „ühik eeldatud mm“ / „EELDATUD“ / „TEADMATA“, `Level`, `ScaleBlocked`). Jäid `units_known`, `units_assumed_mm`, `ScaleOf == 1`, `State == "assumed"`, `State == "unknown"`. Kontrolli tekst ei nimeta enam rida.
- **T5** konflikt: reatingimused (`RealWidth == 0`, `ScaleBlocked`, `Status` „VASTUOLU“). Jäid `State == "conflict"`, `dimension_scale_conflict`, `ScaleOf == null`.

**WPF aken**, aknaosa eemaldatud, teenusetaseme osa kirjutatud uuesti (T5 punkt 7):
- **T12d** `LockedDxfFiles` (6 → 2): Calculaatori kontroll käis nelja DXF-iga hulgipuhastaja aknas. Eemaldatud 4: (1) „jooks lõpeb iga faili tulemusega“ (akna olek „Analüüsitud 4/4“); (2) „tavalised DXF-id enne ja pärast puhastatakse nagu ikka“ (rea `Level`, `RealWidth`; tavalise faili tulemus on uues esimeses kontrollis võrdlusena); (3) lukus faili logikirje `app.log`-is ja rea vihje (`rLocked.Detail`): logi ja vihje on akna töö, teegi DXF-tee lukustuse erindit ei logi; (4) teate ingliskeelne vaste `UiLanguage.Translate`-iga: `UiLanguage` (Calculaatori aknateksti register) ei ole teegis, `MessageEt`/`MessageEn` paari kontrollib `LockedFileChecks.cs`. Asemele on kaks kontrolli `DrawingPreparationService.AnalyzeAsync`-iga: CAD-i poolt avatud DXF puhastatakse nagu tavaline ja lukus DXF antakse üle `DrawingFileLockedException`-iga selge teatega. `LockedFileChecks.cs` ei asenda neid: see kutsub `DxfImportService`-i, `DxfDimensionScaleService`-i ja BOX-i, mitte `AnalyzeAsync`-i (lukus DWG-d katab T11b).

**Calculaator.exe alamprotsess — tuleb E3-s Workeriga tagasi**:
- **T11** `DamagedFiles` (8 → 1 kutset), eemaldatud on 7: (1) „Calculaator.exe on testi kõrval“; (2) 10 rikutud DWG-d (lõigatud 25/50/75/95 %, 40 pööratud bitti ×6) läbi alamprotsessi mälupiiriga 300 MB, kõik keeldutud arusaadava teatega või loetavad, ükski ei kesta üle 10 s; (3) programm ise ei kasvanud nende lugemisel (`PeakWorkingSet64`); (4) alamprotsess annab sama vastuse mis protsessisisene teisendus; (5) alamprotsessi logiread jõuavad vanema logikausta (`childLog`); (6) mälupiir 1 MB peatab alamprotsessi teatega, mis nimetab piiri; (7) „Peata“ katkestab alamprotsessi 5 sekundiga. Põhjus, miks (2) ei jookse protsessisiseselt: rikutud DWG võib lugejal paluda gigabaite (Calculaatori märge: 12 KB fail, 4 GB, 28 s), ja seda piirab ainult alamprotsess. Jäi: „kui teisendusprotsessi ei saa käivitada, jookseb teisendus selles protsessis“ (puuduv `Calculaator.exe` tee, ühtegi protsessi ei käivitata).
- **T11b** `DamagedReasons` (6 → 5 kutset): eemaldatud on kogu läbimine „converter process“, kokku 7 jooksvat kontrolli (5 rikutud faili liiki, nende erindi tekst `app.log`-is `t11b-cut.dwg` / `EndOfStreamException`, ja lukus DWG alamprotsessis). Jäi protsessisisene läbimine: 5 liiki × 2 kontrolli (eesti põhjus ilma .NET tekstita; erind jääb `InnerException`-iks), lukus DWG ja 2 klassifikatsioonikontrolli.

### `DwgViewChoiceSmoke.cs` → `DwgViewChoiceChecks.cs`

**WPF aken**, terve jaotis eemaldatud (koos `Run`-i kutsetega):
- **V7** `Batch` (23 kutset): vaate valiku paneel hulgipuhastaja aknas.
- `UnknownScaleChoice` (5): vaate valik ilma mõõtkavata hulgipuhastaja aknas.
- **V8** `Picker` (10): vaate valiku aken.
- **V9** `SingleCleaner` (17): ühe faili puhastaja vaadete loend.
- **V10** `Translations` (4): ingliskeelsed tekstid (`UiLanguage`) aknas ja kaartidel.
- **V11** (1): „ükski aken ei jõudnud ekraanile“ (`Application.Current.Windows`).
- Abimeetodid, mida kasutasid ainult need jaotised (vt T5 punkt 3).

**WPF aken**, ridamudel (`BatchDrawingRow`, vt eespool). Jäid kõik `DrawingContourSelection.ChooseView`, `PreparedDrawing`, `ViewCandidate` kontrollid:
- **V2b** (3 kutset, esimene „mõõtmata vaatel pole mõõdetud mõõtkava“ jäi muutmata): teine, rea selgitus „eeldatud ×1“ (tööriistavihje ja failide loend), on eemaldatud. Kolmandast (`gapRow.ChooseView(1)` annab kollase, kinnitamata rea) on eemaldatud rea tingimused (`Level == Warn`, `Reviewed`, `SizeText`) ja jäid teenuse tingimused: `ChooseView(…, 1)` sulgeb valiku, valitud geomeetria on 150 × 45 ja `Stats["main_view_choice"]` nimetab eeldatud mõõtkava (`DrawingContourSelection.ChooseView`, haru `ScaleAssumed`) ning „vaade 2/3“ (T5 punkt 8).
- **V4**: 1 kutse (ordinaarse joonise rida on roheline, suurus 150 × 50).
- **V5**: 2 kutset (mitme vaatega joonise rida on sinine „vali vaade“; `row.ChooseView(1)` annab rea suurusega 150 × 45).
- **V6**: kontrollist on eemaldatud rea tingimused (`SizeText`, `RealWidth`); jäid mõõtkava ×1 ja ×2 pärast vaate valikut.

Jäänud (kõik jooksevad `--cleaner-checks`-iga): T1, T1b, T2, T3 (DWG ja DXF), T4, T5, T6, T7, T8, T9, T10, T11 (1 kontroll), T11b, T12d (2 teenusetaseme kontrolli, uus), V1, V2, V2b (2 kontrolli), V3, V4, V5, V6.
