# Juhised arendajatele ja AI-abilistele

## DrawingPrep (C# teek)
- `DrawingPrep/` on Calculaatori joonisepuhastaja kood (praegu Calculaatori 2.7.27, lähte-commit `bb7107b`). **Põhikoht on Calculaator** (kasutaja otsus 14.10.2026): teeki arendatakse Calculaatori repos ja korrastaja võtab failid sealt muutmata kujul üle. `DrawingPrep/SOURCE.md` näitab lähte-commit'i ja failide räsid. Ära kirjuta teeki ümber Visual Basicusse ega kopeeri seda teise kohta.
- Korrastajas teegi faile ei muudeta. Vajadused ja vead saadetakse Calculaatori arendajale; parandus tehakse Calculaatoris ja jõuab korrastajasse sünkroonimisega.
- Erand on sünkroonimise commit: see kopeerib uue Calculaatori versiooni failid muutmata kujul ja uuendab `SOURCE.md`-d (lähte-commit ja räsid). Kontroll: `./DrawingPrep/Test-DrawingPrepSource.ps1 -CalculaatorRepo <Calculaatori repo>` (PowerShell 5.1 või 7) võrdleb „ei“-ridade faile Calculaatori lähte-commit'iga; `-Update` keeldub (exit 1) räsi uuendamast, kui „ei“-rea fail on muutunud. CI kontrollib räsid igal push'il.
- Kuni Calculaatoris on konksud (eelvaade, Pythoni varutee, logi; etapp E4), kehtivad `SOURCE.md` muudatused M1–M3. Pärast E4 sünkroonimist asendavad need Calculaatori konksud.
- `LangVersion 12` hoiab teegi ühilduvana C# 12-ga (Visual Studio 2022, .NET 8 SDK). Ära tõsta `LangVersion`-it. `global.json` puudub ja CI ei kinnita SDK versiooni, seega ära väida, et CI ehitab .NET 8 SDK-ga.
- Visual Basicu programmikood kutsub teeki ainult projektist `DxfSorter.Prep` (sillafailid `DxfSorter.Prep/DrawingPrepAnalysis.vb` ja `DxfSorter.Prep/DrawingPrepViews.vb`). `DxfSorter.Core` ei viita teegile: Calculaator kasutab hiljem `DxfSorter.Core` detailide eraldajat ilma teise `DrawingPrep.Core` koopiata (kontroll `--prep-checks`). Kontrollid (`DxfSorter.Checks`) võivad kasutada teeki otse (nt `AppLogger`).
- Lõikedetail (puhastaja režiim B): rea reeglid on `DxfSorter.Prep/CutPartRow.vb`-s, tagasikaardistus ja eksport `DxfSorter.Core`-is (`ExactContours.vb`, `CutPartExport.vb`) ilma teegita; juhend `docs/cut-part.md`. Kui lõikedetail vajab teegist rohkem (nt kontuuri ja algobjekti seost), saada soov Calculaatori arendajale (kavand §11.4); teeki korrastajas ei muudeta.
- Andmefaili (`.dxf.json`) skeemi muutmisel tõsta `PartSidecar.SchemaVersion`-it ning uuenda `docs/cut-part.md` §4 ja `DxfSorter.Checks/verify_sidecars.py`.
- Kavand ja järgmised etapid: `docs/drawingprep-kavand.md`.

## Üldine
- Kliendijooniseid, nende nimesid ega mõõte repo'sse ei panda. Testid kasutavad sünteetilisi faile.
- `main` peab jääma roheliseks (GitHub Actions „Windows build and DXF checks“).
- Uut DWG-lugejat ega teist ACadSharp-i versiooni (praegu 3.8.0) ei lisata. Olemasolevad DWG-lugejad on `DxfSorter.Core/NativeDwgConversion.vb` (peaaken ja detailide eraldaja `TryConvertForExtraction`, CAD-import `TryConvert`), `DxfSorter.Core/DwgCleaningInput.vb` (jooniste puhastaja) ja DrawingPrep-i `DwgConversionService` (mõõtkava analüüs; Calculaatori kood, vt eespool). Lõikedetaili algfail (`DxfSorter.Core/CutPartSource.vb`) kasutab neidsamu: `NativeDwgConversion.TryConvertForExtraction` ja varuks `DwgCleaningInput` (oma DWG-lugejat sellel ei ole). Geomeetriat mitte mõjutavad ACadSharp-i teated lisatakse `DwgNotices.vb`-sse koos kontrolliga.
- Sisendfaili netDxf-laadimine käib `DxfSorter.DxfStructureCheck.Load`-i kaudu ja DXF-i tekstilugejad kontrollivad struktuuri `DxfStructureCheck.UsableLineCount`-iga: poolik fail ei tohi ühtegi lugejat hanguma panna. DrawingPrep analüüsi ajapiiri kell käivitub alles pärast eelkontrolli.

## GitHubi ja Forgejo samaaegne uuendamine

- Seda projekti tuleb uuendada nii GitHubis kui ka Forgejos. Iga avaldatud haru ja tag peab mõlemas teenuses osutama samale Git-objekti SHA-le.
- Järgi [sünkroonimise juhendit](SYNKRONISEERIMINE.md): loe enne tööd mõlema serveri seis, avalda sama commit mõlemasse ning kontrolli lõpus kõigi harude ja tag'ide nimesid ja SHA-sid serveritest uuesti.
- Ühe sihtkoha push'i tõrke korral on avaldamine lõpetamata; säilita commit ja taasta sünkroon enne järgmisi avaldamisi. Ära kasuta lahknemise lahendamiseks force- ega mirror-push'i.
