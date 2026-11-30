# Juhised arendajatele ja AI-abilistele

## Ülesehitus (alates 1.6.0)
- Kõik töötab .NET-is: välist mootorit (Python, ODA, FreeCAD) ei ole. `CadTools`, `StepTools`, `DrawingPrep`, `DxfSorter.Prep`, STEP/IGES, kontuuride parandaja ja puhastaja lõikedetaili režiim eemaldati 1.6.0-s (kasutaja otsus 27.11.2026). Ära lisa neid tagasi ega lisa uut välist mootorit ilma kasutaja otsuseta.
- `DxfSorter.Core`: eraldaja (PART_NAME, positsioonitabel, sildita režiim), DXF-i ettevalmistus `DxfNormalization` (netDxf), puhastaja, eksport ja andmefail (`.dxf.json`).
- `DxfSorter.Import`: pilt ja PDF → DXF (raster: `RasterVectorizer`, PDF: PdfPig 0.1.16). Väljund avaneb eraldajas sildita režiimis.
- Painde kontroll (1.7.0): arvutus `DxfSorter.Core/Bending` (BystronicData, BendCalculator, VerifiedBends, FlatPatternExport), aken `DxfSorter.App/BendCheckForm.vb`, kontroll `BendRegression`. Bystronicu eksport on `DxfSorter.Core/Bending/Bystronic` all manustatud ressursina (ettevõtte masinaandmed, mitte kliendijoonised). Operaatorite käsitsi märkmeid (kliendi detailid ja mõõdud) repo'sse ei panda; testides on ainult mahaarvamised sünteetiliste mõõtudega. 1.8.0: `BendGeometry` (ristlõige, võrk, projektsioon), aken `Bend3DCanvas.vb`; `Bystronic/Tables/By Steel.bendingmaterialx` on koostatud ettevõtte .bpx programmide mahaarvamistest (ilma detailide nimede ja mõõtudeta) — .bpx ja STEP faile endid repo'sse ei panda. VB-s ei tohi stringides kasutada „ “ jutumärke (kompilaator loeb neid stringi lõpuks).
- 1.9.0 (kasutaja otsus 30.11.2026): STEP tuli tagasi AINULT Painde kontrolli sisendina ja puhtas .NET-is — `DxfSorter.Core/Step` (`StepFile` lugeja, `SheetMetalModel`, `Unfolder`, `StepBending` = lahtilaotus töökoja mahaarvamistega + pingi kontroll, `StepFlatExport`), kontroll `StepRegression`. Välist STEP-mootorit, koostude eraldamist ega IGES-t ei lisata. Painutuse simulatsioon: `Bending/BendTools.vb` (Bystronicu tööriistakontuurid), `Bending/BendSimulation.vb` (kokkupõrge, järjekorra otsing; eeldused faili päises), aken `BendSimCanvas.vb`, kontroll `BendSimulationRegression`. Pingi piirid (320 t, 4100 mm, tööriista MaxLoad ja MinBendAngle) on `BendCalculator.CheckMachine`-is ja on keelud (punane märk). `PressBrakeMachine.RamWidth/TableWidth` on oletus, kuni kasutaja annab mõõdud. Kasutaja STEP-faile ja `.bpx` programme repo'sse ei panda. 1.9.1: valtsitud osa sammudena (`Unfolder.TryProfile(…, rolledSteps)`, `StepBending.DefaultRolledSteps`), visand `Bending/BendSketch.vb` + aken `BendSketchCanvas.vb`, kokkuvõte vaadete all.
- Andmefaili (`.dxf.json`) skeemi muutmisel tõsta `PartSidecar.SchemaVersion`-it ja uuenda `DxfSorter.Checks/verify_sidecars.py`.

## Üldine
- Kliendijooniseid, nende nimesid ega mõõte repo'sse ei panda. Testid kasutavad sünteetilisi faile.
- `main` peab jääma roheliseks (GitHub Actions „Windows build and DXF checks“).
- Uut DWG-lugejat ega teist ACadSharp-i versiooni (praegu 3.8.0) ei lisata. Olemasolevad DWG-lugejad on `DxfSorter.Core/NativeDwgConversion.vb` (peaaken ja detailide eraldaja `TryConvertForExtraction`) ja `DxfSorter.Core/DwgCleaningInput.vb` (jooniste puhastaja). Geomeetriat mitte mõjutavad ACadSharp-i teated lisatakse `DwgNotices.vb`-sse koos kontrolliga.
- Sisendfaili netDxf-laadimine käib `DxfSorter.DxfStructureCheck.Load`-i kaudu ja DXF-i tekstilugejad kontrollivad struktuuri `DxfStructureCheck.UsableLineCount`-iga: poolik fail ei tohi ühtegi lugejat hanguma panna.

## GitHubi ja Forgejo samaaegne uuendamine

- Seda projekti tuleb uuendada nii GitHubis kui ka Forgejos. Iga avaldatud haru ja tag peab mõlemas teenuses osutama samale Git-objekti SHA-le.
- Järgi [sünkroonimise juhendit](SYNKRONISEERIMINE.md): loe enne tööd mõlema serveri seis, avalda sama commit mõlemasse ning kontrolli lõpus kõigi harude ja tag'ide nimesid ja SHA-sid serveritest uuesti.
- Ühe sihtkoha push'i tõrke korral on avaldamine lõpetamata; säilita commit ja taasta sünkroon enne järgmisi avaldamisi. Ära kasuta lahknemise lahendamiseks force- ega mirror-push'i.
