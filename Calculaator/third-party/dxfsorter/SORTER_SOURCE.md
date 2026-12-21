# DxfSorter.Core – pin'itud koopia (sorteerija S1)

Jüri DXF korrastaja reeglimootor (sildid PART_NAME / positsioonitabel, nimed, kogused, paksused, kontuurid, DWG lugemine), mida Calculaator kasutab
„Lisa CAD” sorteerija dialoogis. **Faile ei muudeta** – reeglid jäävad ühte kohta (Jüri repo). Calculaatori vajadused lähevad Jüri repole soovidena.

- Allikas: `jyri20-dev/DXF_korrastaja`, haru `main` (materjali tuvastus: haru `feat/materjal-kaustad`, kuni see on main'i liidetud)
- Commit: `5a22a0173100c29c3abd33b210976a0f908c8183` haru `feat/materjal-kaustad` (27.10.2026; põhi `09d72be`, lisatud materjali tuvastus: `PartMaterial.vb`, `DrawingMaterial.vb`, muudetud `Sorter.vb` ja `SorterSidecar.vb`)
- Kopeeritud: `git show <commit>:DxfSorter.Core/<fail>` (võrku ei kasutatud), 36 `.vb` faili + `DxfSorter.Core.vbproj` (ainult viiteks)
- Kompileerib: `src/Calculaator.SorterHost/Calculaator.SorterHost.vbproj` (kõik `.vb` failid, netDxf 2023.11.10, ACadSharp 3.8.0 – samad versioonid mis
  Calculaatoris ja Core'i enda projektis). Calculaator loeb `Friend Part.Bounds` `InternalsVisibleTo` kaudu, lähtefaile muutmata.
- Jookseb ainult lapsprotsessis `Calculaator.exe --sorter-host` (`src/Calculaator.App/Services/Sorter/SorterHostChild.cs`, ainus fail, mis näeb DxfSorter.* tüüpe).
- Välja jäetud: midagi ei jäetud välja (DrawingPrepAnalysis-t selles commit'is pole).
- Kontroll: `tools/sorter/Test-SorterSource.ps1` ja Ui.Smoke „sorter S1”. Uuendus: `tools/sorter/Update-SorterSource.ps1 -Commit <sha>`, siis ehitus 0 hoiatust,
  Ui.Smoke, `SorterSource.Commit` ja MUUDATUSTE_LOGI.

Räsi = SHA-256 failist ilma CR-baitideta (LF/CRLF ei mõjuta).

| Fail | SHA-256 (ilma CR-ita) |
|---|---|
| `BinaryDxf.vb` | `c6416afb84d7c60821f69ceb58fb88a8249c85fd5d4c77d0b4ef2de6709493af` |
| `CadEngineLocator.vb` | `b70748308415909dcf60f86f0b13e5e9d381f4d0180d75c93779c0ea2f5ed11e` |
| `CadSource.vb` | `4370f19cb6c046df222313cf20a427249fe2b8ffdb9dc5d27e831b59d8826c86` |
| `ContourChoice.vb` | `470817ec6c61237092a899f121db1be548bc405387384bcb25b096ac7092e8fb` |
| `ContourRepair.vb` | `0daae2651fca1328c9963dcdf4480294d1d41716afdc32500412ffc9797f93bb` |
| `Contours.vb` | `7668e928d4dc01609d7f995594236283568c10eb96e19b78190cc95a48f3dd55` |
| `CutPartExport.vb` | `aa1be654e582e1ea2247f7b7297c75c03af750bde45fe3e2171118d4af8850ff` |
| `CutPartLayers.vb` | `46f63c0d073200c48e8f1010d0d853c43917c7389c83a617c8136058a2ca43e4` |
| `CutPartSource.vb` | `a0131a887ef32f60b2c2f6ebcbff47dc333ef5b62c54e4404349ab59929455bf` |
| `DiagnosticReport.vb` | `4e7ab47f366d8ac9beed332af3ca959733572d90f8261322040cf3d40b7f91a8` |
| `DiagnosticSessionLog.vb` | `d303ddcd4458ba32ae9238230330103018d20a2b41900c8300b51f9a3f7321da` |
| `DrawingCleaner.vb` | `f71d4142193959feafa5b903e72508f58f1f3c39e6328b16727f24a228226b9e` |
| `DrawingMaterial.vb` | `da08c6d69f85d6deb86380bc1630894db0e8d42a84c9ef377c7e31477eed9507` |
| `DuplicateIndex.vb` | `b6af08667475ece3568fef3b266b2874e3632a4e4bf066ecfef190912bd199f2` |
| `DwgCleaningInput.vb` | `7a97eb9e52488790060e1dabded6285425ab04b66bb3edc2eb5bade391905c0c` |
| `DwgNotices.vb` | `d94ccf4d47d26928ba3f40c00ac38a4cb2cb4e7a22ad03a874988a31eb198f86` |
| `DxfInput.vb` | `4974f502c33c6907e0428c2a31df71de4c9fe08d1508e43bd05a8610c1942dd0` |
| `DxfPreparation.vb` | `7ead77caade8c77ceefa42d616bbab8e9ca0bd06849fa3f7fba27cd1a47f2142` |
| `DxfStructureCheck.vb` | `54e86a49c85d550c841d1783cb9f739b4554a17510ccbb6c8a89aa81e2639a77` |
| `ExactContours.vb` | `537e23be5ee1aa6542b8db360be7bd15cbe62a989d8687bcc78155a49c8396ba` |
| `ExportFallback.vb` | `0502dff6e989aaf57580b305e7b8b6f88cb54c1a14b74789c9078c4374620b48` |
| `FileNames.vb` | `51d5adcd4b5dec9a7328c91f759dc297f7e950fa73befbaa6f92a51be22a7f88` |
| `Layers.vb` | `9b5a4131bc60979c0438a42f8e608a9f0fb26e34ac891905d708dc53321f2479` |
| `NativeDwgConversion.vb` | `67b2c6cbe8af846d898bb5aceaa51e259f9963bb51931b20d064656be65d63f2` |
| `NativeDxfPreparation.vb` | `5d0115ec96adf554b44cc49e4d276d3b5d2513fc1453be97d9eba386c334a3f5` |
| `PartMaterial.vb` | `ee36bb98161586e28b83ef50326e7f69ef62f14b39471c8e916ed4ab7443a9ce` |
| `PartSidecar.vb` | `da8f64094edb5887dd306e1ee977d3c96b0b0f65b2cd3cba18579b685f1327d1` |
| `PointGrid.vb` | `2fe579f9b484775286f4c9f4a828a309ed72ea6e8217f94b80187d2ea6608562` |
| `PositionDrawing.vb` | `07f1e78db516917835bfde77b3091c23b3b533ba72770b91184f208367cec380` |
| `PositionIndex.vb` | `7d06c2e32ad085a420b9f7227d7685798441cc14e41b6cd05f47471a86ffc25f` |
| `PreparedFolders.vb` | `c4d0030bf42d5b6af0cec713b094c7f5c2f602c1f7ae333242bad89f99fac5dc` |
| `SkippedByPart.vb` | `2d6512eb54da354553be63308d6c47ad23655068b2992b52b896369cab876e8c` |
| `Sorter.vb` | `8a7655f30a5fdba0510658136605742d71b13d029ae7f4df9042fc774bc89dbd` |
| `SorterSidecar.vb` | `42e726fecf1134a36221138331e37d448341ab1196b3a6a16c630aadd21cc597` |
| `SourceGeometry.vb` | `cf756d3703499347333860ae25015388d8f33dd12c7ea6540c5df1c873b70f9b` |
| `TouchingParts.vb` | `f4474985afda6eefe119a16468e8936baa379a25c1932a9f6c607afdd6fa7173` |
