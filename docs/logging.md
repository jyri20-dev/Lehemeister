# Arenduse logid

Programm kirjutab käivitamisel ja töötlemisel programmi kõrval olevasse kausta `Logi`.

- `cad-YYYYMMDD-HHMMSS-protsess.log`: selle käivituse sündmused, analüüsid, hoiatused, teisendamise tulemused ja vead.
- `error.log`: eri käivituste vead koos täieliku tehnilise veajäljega.

Arenduseks saada viimase probleemse käivituse `cad-...log` ning vajaduse korral `error.log`. Võid pakkida kogu `Logi` kausta ZIP-iks. Algjoonist logi ei asenda; geomeetria vea taasesitamiseks võib olla vaja ka joonist ennast.

DXF-i analüüs sisaldab objektitüüpide arve ja tuvastatud probleemide loendit. Objektide juures näidatakse tüüpi, kihti ja tunnust ning kaare/polüjoone või tasandi infot. See ei ole kõigi võimalike CAD-vigade täielik geomeetriline audit. Puhastaja ja parandaja lisavad oma tulemused ja hoiatused.

Kui programmi kausta kirjutamine on keelatud, kasutatakse `%LocalAppData%/DxfSorter/Logi`. Veateade näitab tegelikku logifaili asukohta. Logid sisaldavad failiteid ja tehnilisi tulemusi, kuid DXF-i infotekstide täielikku sisu automaatselt ei kopeerita. Logide kirjutamise viga ei tohi programmi tööd peatada.
