# Juhised arendajatele ja AI-abilistele

## DrawingPrep (C# teek)
- `DrawingPrep/` on Calculaatori 2.7.27 joonisepuhastaja kood (lähte-commit `bb7107b`). Teek pärineb Calculaatorist ja Calculaator võtab sama teegi üle hilisemas etapis (E4). Ära kirjuta seda ümber Visual Basicusse ega kopeeri teise kohta.
- Teegi faili muutmisel: (1) lisa või muuda kontroll `DrawingPrep.Regression`-is või `DxfSorter.Checks --prep-checks`-is, (2) muuda `DrawingPrep/SOURCE.md` failide tabelis selle faili veerg „Muudetud“ väärtusest `ei` väärtuseks `jah (Mx)` ja kirjelda muudatus Mx jaotises „Muudatused Calculaatori koodis“, (3) alles siis uuenda räsid: `./DrawingPrep/Test-DrawingPrepSource.ps1 -Update` (PowerShell 5.1 või 7). Skript keeldub (exit 1) räsi uuendamast, kui „ei“-rea fail on muutunud. CI kontrollib räsid igal push'il.
- `LangVersion 12` hoiab teegi ühilduvana C# 12-ga (Visual Studio 2022, .NET 8 SDK). Ära tõsta `LangVersion`-it. `global.json` puudub ja CI ei kinnita SDK versiooni, seega ära väida, et CI ehitab .NET 8 SDK-ga.
- Visual Basicu programmikood (`DxfSorter.App`, `DxfSorter.Core`) kutsub teeki ainult failist `DxfSorter.Core/DrawingPrepAnalysis.vb`. Kontrollid (`DxfSorter.Checks`) võivad kasutada teeki otse (nt `AppLogger`).
- Kavand ja järgmised etapid: `docs/drawingprep-kavand.md`.

## Üldine
- Kliendijooniseid, nende nimesid ega mõõte repo'sse ei panda. Testid kasutavad sünteetilisi faile.
- `main` peab jääma roheliseks (GitHub Actions „Windows build and DXF checks“).
- DWG loetakse ainult `DxfSorter.Core/NativeDwgConversion.vb` kaudu (ACadSharp 3.8.0; detailide eraldamiseks `TryConvertForExtraction`). Teist DWG-lugejat ega teist ACadSharp-i versiooni ei lisata; geomeetriat mitte mõjutavad teated lisatakse `DwgNotices.vb`-sse koos kontrolliga.
- Sisendfaili netDxf-laadimine käib `DxfSorter.DxfStructureCheck.Load`-i kaudu ja DXF-i tekstilugejad kontrollivad struktuuri `DxfStructureCheck.UsableLineCount`-iga: poolik fail ei tohi ühtegi lugejat hanguma panna. DrawingPrep analüüsi ajapiiri kell käivitub alles pärast eelkontrolli.
