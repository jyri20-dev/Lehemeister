# Juhised arendajatele ja AI-abilistele

## DrawingPrep (C# teek)
- `DrawingPrep/` on Calculaatori 2.7.27 joonisepuhastaja kood (lähte-commit `bb7107b`), mida jagavad korrastaja ja Calculaator. Ära kirjuta seda ümber Visual Basicusse ega kopeeri teise kohta.
- Teegi faili muutmisel: (1) lisa või muuda kontroll `DrawingPrep.Regression`-is või `DxfSorter.Checks --prep-checks`-is, (2) kirjelda muudatus `DrawingPrep/SOURCE.md` jaotises „Muudatused Calculaatori koodis“, (3) uuenda räsid: `./DrawingPrep/Test-DrawingPrepSource.ps1 -Update` (PowerShell 5.1 või 7). CI kontrollib räsid igal push'il.
- Teek ehitub .NET 8 SDK-ga (`LangVersion 12`), sest Visual Studio 2022 ja GitHub Actions kasutavad seda. Ära tõsta `LangVersion`-it.
- VB-kood kutsub teeki ainult failist `DxfSorter.Core/DrawingPrepAnalysis.vb`.
- Kavand ja järgmised etapid: `docs/drawingprep-kavand.md`.

## Üldine
- Kliendijooniseid, nende nimesid ega mõõte repo'sse ei panda. Testid kasutavad sünteetilisi faile.
- `main` peab jääma roheliseks (GitHub Actions „Windows build and DXF checks“).
