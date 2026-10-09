# Arenduse logid

Logimine töötab automaatselt nii Visual Studios kui ka valmis EXE-s. Käivitamisel ja töötlemisel kirjutatakse EXE kõrval olevasse kausta `Logi`. Logimise jaoks ei ole vaja Visual Studiot ega eraldi mootorit.

- `cad-YYYYMMDD-HHMMSS-millisekund-protsess-tunnus.log`: selle käivituse sündmused, analüüsid, hoiatused, teisendamise tulemused ja vead. Iga käivitus saab eraldi faili.
- `error.log`: eri käivituste vead koos täieliku tehnilise veajäljega.
- `viimane-logi.txt`: viide viimati kirjutatud käivituse logifailile.

Peaakna nupp **Ava logid** avab tegeliku logikausta. Logis on programmi versioon, EXE asukoht, töökaust, Windowsi ja .NET-i versioon, arhitektuur, kasutatav keel ning lisamootorite kontrollitud asukohad. Töötlemisel lisatakse sisend- ja väljundfailide teed, valitud puhastus-/parandusseaded, eesliide ja koguse valik, PDF-i mõõtkava, STEP-i tulemused ning lahtivoltimise seaded.

Tööetapid saavad tunnuse, alguse ja lõpu koos kestusega millisekundites. **VALMIS** tähendab, et toiming kinnitas õnnestumise; **LÕPP EDUKUSE KINNITUSETA** tähendab katkestust või viga. Mootorite käsurea argumendid, väljumiskood ja mõlemad väljundvood (`STDOUT`, `STDERR`) salvestatakse ka eduka teisenduse korral. Puhastaja salvestab iga vigase faili täieliku veajälje ja jätkab teiste failidega. Tavapärane sulgemine lisab väljumiskoodi; sunnitud protsessi lõpetamisel ei saa sulgemiskirjet garanteerida.

**EXE koostamise logi:** `Build-Exe.cmd` / `Build-Exe.ps1` tekitab lähtekoodi kausta `Logi/build-...log`. Seal on seadistamise, ehitamise ja pakkimise konsooliväljund, vead ning valmis EXE ja ZIP-i asukohad. See fail asub lähtekoodi juures; valmis EXE töölogid tekivad avaldatud programmi enda `Logi` kausta. Tavaline Visual Studio Build ei käivita pakkimisskripti ega loo seda eraldi ehituslogi.

Arenduseks saada viimase probleemse käivituse `cad-...log` ning vajaduse korral `error.log`. Võid pakkida kogu `Logi` kausta ZIP-iks. Algjoonist logi ei asenda; geomeetria vea taasesitamiseks võib olla vaja ka joonist ennast.

DXF-i analüüs sisaldab objektitüüpide arve ja tuvastatud probleemide loendit. Objektide juures näidatakse tüüpi, kihti ja tunnust ning kaare/polüjoone või tasandi infot. See ei ole kõigi võimalike CAD-vigade täielik geomeetriline audit. Puhastaja ja parandaja lisavad oma tulemused ja hoiatused.

Kui programmi kausta kirjutamine on keelatud, kasutatakse `%LocalAppData%/DxfSorter/Logi`. Veateade ja **Ava logid** kasutavad tegelikku asukohta. Logi märgib varukausta kasutamise põhjuse. Logid sisaldavad failiteid, tuvastatud detailinimesid ja tehnilisi tulemusi; algjoonise binaarset sisu ega kõiki infotekste neisse ei kopeerita. Kogu süsteemi keskkonnamuutujaid ei salvestata. Logide kirjutamise viga ei tohi programmi tööd peatada.

Logisid ei kustutata automaatselt. Arhiveeri või eemalda vanad logid vajaduse järgi; järgmine käivitus loob uue faili.
