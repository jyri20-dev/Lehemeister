# DrawingPrep — päritolu

Calculaatori 2.7.27 joonisepuhastaja kood (Calculaatori repo, commit `bb7107b`). Põhjus ja ülesehitus: [../docs/drawingprep-kavand.md](../docs/drawingprep-kavand.md).

Reeglid:
- Faili muudetakse ainult koos kontrolliga (`DrawingPrep.Regression` või `DxfSorter.Checks --prep-checks`) ja muudatuse kirjeldusega allpool.
- Pärast muudatust: `./DrawingPrep/Test-DrawingPrepSource.ps1 -Update` (PowerShell 5.1 või 7). CI kontrollib räsid igal push'il.
- Räsi = SHA256 faili sisust, millest on eemaldatud CR (reavahetuse kujust sõltumatu).

## Failid

| Teegi fail | Calculaatori fail | SHA256 | Muudetud |
|---|---|---|---|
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

## Muudatused Calculaatori koodis

- **M1** `DrawingPreparationService.RenderPreview`: WPF-i pildieelvaadet ei looda (teek on ilma WPF-ita; korrastajal on oma eelvaade).
- **M2** `DrawingPreparationService`: Calculaatori Pythoni impordimootorit ei otsita ega kasutata (`FindPython` = null, `AnalyzeWithWorkerAsync` annab selge teate); veateade ei soovita impordimootorit paigaldada. Calculaatori haru `catch (OutlineNotClosedException ex) when (FindPython() != null)` ja selle hoiatus jäävad muutmata, kuid ei täitu kunagi, sest `FindPython()` on alati null.
- **M3** `AppLogger.cs`: Calculaatori staatilise logija asendus (vt faili kommentaari). Failikirjutus loeb logikausta üks kord kohalikku muutujasse (`SetLogDirectory(null)` teisest lõimest ei tee kontrolli ja kirjutamise vahel kausta tühjaks) ja neelab kõik erindid (halb tee, lukus fail, õigused), nagu Calculaatori originaal: logimine ei tohi analüüsi katkestada.

## Kontrollid, mida Calculaatorist üle ei toodud

(täidetakse ülesannetes 4–5: iga eemaldatud kontroll + põhjus, nt „vajab WPF akent“, „vajab Calculaator.exe alamprotsessi — tuleb E3-s tagasi“)
