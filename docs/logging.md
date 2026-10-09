# Arenduse logid

Logimine töötab automaatselt nii Visual Studios kui ka valmis EXE-s. Käivitamisel ja töötlemisel kirjutatakse EXE kõrval olevasse kausta `Logi`. Logimise jaoks ei ole vaja Visual Studiot ega eraldi mootorit.

- `cad-YYYYMMDD-HHMMSS-millisekund-protsess-tunnus.log`: selle käivituse sündmused, analüüsid, hoiatused, teisendamise tulemused ja vead. Iga käivitus saab eraldi faili.
- `error.log`: eri käivituste vead koos täieliku tehnilise veajäljega.
- `cad-...jsonl`: samade sündmuste masinloetav loend. Kirjed sisaldavad aega UTC-s, käivituse ja toimingu tunnust, järjekorranumbrit, versiooni, raskusastet, failiteed, kestust ja vea tehnilisi andmeid.
- `viimane-logi.txt`: viide viimati kirjutatud käivituse logifailile.

Peaakna nupp **Ava logid** avab tegeliku logikausta. Logis on programmi versioon, EXE asukoht, töökaust, Windowsi ja .NET-i versioon, arhitektuur, kasutatav keel ning lisamootorite kontrollitud asukohad. Töötlemisel lisatakse sisend- ja väljundfailide teed, valitud puhastus-/parandusseaded, eesliide ja koguse valik, PDF-i mõõtkava, STEP-i tulemused ning lahtivoltimise seaded.

Akende tegevuslogi sisaldab avamist, aktiveerimist, sulgemiskatseid, sulgemist, suuruse muutmist, nupuvajutusi, valikute ja arvuliste seadete muutmist, kinnitatud tekstisisestusi, failiteede ja tulemuste teadete muutumist ning juhtnuppude lubamist/keelamist. Akna avamisel salvestatakse seadistuste hetkeseis. Failidest märgitakse tee, suurus ja muutmise aeg; puhastaja/parandaja lisab analüüsis arvutatud SHA256-tunnuse. Logisse lähevad ka programmi töötluse oleku muutused ja mootorite pakettide versioonid.

**Kohe nähtavad probleemid:** igas aknas on väike teateriba. Taustal leitud failiviga ilmub sinna kohe koos failinime ja põhjusega; teate klõps avab logikausta. Puhastaja jätkab teiste failide töötlemist. Hilisemad hoiatused ei peida viimast veateadet. Eraldamisel märgitakse probleemiks ka salvestamiskõlbmatud detailid; kontuuride kontroll teatab alles jäävatest lahtistest/harunevatest otstest ja toetamata objektidest. Parandatavad vahed ning mootorite hoiatused märgitakse hoiatustena. Teateriba näitab selle käivituse viimast registreeritud viga, mitte automaatset kinnitust, et probleem on endiselt lahendamata.

**Arendusraport (7 päeva):** vajuta akna allosas nuppu ja vali uus ZIP-faili nimi. Raport kogub EXE kõrval olevad logid ning kasutaja varukausta logid. ZIP sisaldab algseid diagnostikaloge, loetavat `LoeMind.txt` kokkuvõtet ning `arendusraport.json` koondandmeid: versioonid, käivitused, vead, hoiatused, vigadega failid, korduvate vigade tunnused ja tööetappide keskmised/suurimad kestused. Nii saab järgmise iganädalase paranduse juures võrrelda eri versioone ja leida sagedamad probleemid. Kogumisel vigased või loetamatud logid märgitakse raportis eraldi; teised logid säilivad. Algjooniseid ZIP-i automaatselt ei lisata. Raporti annad ise arenduseks edasi.

Koondarvud kasutavad viimase seitsme ööpäeva JSONL-sündmuste ajatempleid. Algsete tekstilogide terviklikud koopiad võivad sisaldada ka varasemat konteksti, eriti eri käivitusi koondav `error.log`. Vanade versioonide tekstilogid lisatakse ZIP-i, kuid nende sündmused ei sisaldu JSONL-koondarvudes. Pooleli kirjutatud JSONL-rida säilib algses logis ja märgitakse kogumisprobleemina.

Soovi korral saab sama raporti luua ilma aknata käsuga `DxfSorter.App.exe --diagnostics-report "C:\Raportid\uus-raport.zip"`. Väljund peab olema uus fail; eduka töö väljumiskood on 0. See võimaldab hiljem ühendada raporti näiteks Windowsi Task Scheduleriga; programm ei seadista ajastatud ülesannet ise.

Tööetapid saavad tunnuse, alguse ja lõpu koos kestusega millisekundites. **VALMIS** tähendab, et toiming kinnitas õnnestumise; **LÕPP EDUKUSE KINNITUSETA** tähendab katkestust või viga. Mootorite käsurea argumendid, väljumiskood ja mõlemad väljundvood (`STDOUT`, `STDERR`) salvestatakse ka eduka teisenduse korral. Puhastaja salvestab iga vigase faili täieliku veajälje ja jätkab teiste failidega. Tavapärane sulgemine lisab väljumiskoodi; sunnitud protsessi lõpetamisel ei saa sulgemiskirjet garanteerida.

**EXE koostamise logi:** `Build-Exe.cmd` / `Build-Exe.ps1` tekitab lähtekoodi kausta `Logi/build-...log`. Seal on seadistamise, ehitamise ja pakkimise konsooliväljund, vead ning valmis EXE ja ZIP-i asukohad. See fail asub lähtekoodi juures; valmis EXE töölogid tekivad avaldatud programmi enda `Logi` kausta. Tavaline Visual Studio Build ei käivita pakkimisskripti ega loo seda eraldi ehituslogi.

Arenduseks saada viimase probleemse käivituse `cad-...log` ning vajaduse korral `error.log`. Võid pakkida kogu `Logi` kausta ZIP-iks. Algjoonist logi ei asenda; geomeetria vea taasesitamiseks võib olla vaja ka joonist ennast.

DXF-i analüüs sisaldab objektitüüpide arve ja tuvastatud probleemide loendit. Objektide juures näidatakse tüüpi, kihti ja tunnust ning kaare/polüjoone või tasandi infot. See ei ole kõigi võimalike CAD-vigade täielik geomeetriline audit. Puhastaja ja parandaja lisavad oma tulemused ja hoiatused.

Logimine jälgib rakenduse olulisi tegevusi ja tulemusi; see ei ole ekraanisalvestus ega iga protsessori käsu jälg. Sunnitud lõpetamisel või voolukatkestusel võivad viimased kirjed jääda pooleli. Logi aitab vea põhjuse leida, kuid ei asenda algfaili, CAD-geomeetria kontrolli ega paranduse tegelikku testimist.

Kui programmi kausta kirjutamine on keelatud, kasutatakse `%LocalAppData%/DxfSorter/Logi`. Veateade ja **Ava logid** kasutavad tegelikku asukohta. Logi märgib varukausta kasutamise põhjuse. Logid sisaldavad failiteid, tuvastatud detailinimesid ja tehnilisi tulemusi; algjoonise binaarset sisu ega kõiki infotekste neisse ei kopeerita. Kogu süsteemi keskkonnamuutujaid ei salvestata. Logide kirjutamise viga ei tohi programmi tööd peatada.

Logisid ei kustutata automaatselt. Arhiveeri või eemalda vanad logid vajaduse järgi; järgmine käivitus loob uue faili.
