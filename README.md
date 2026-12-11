# Lehemeister · jooniste eraldamine, puhastamine ja painutus

## Avaldamine

Selle projekti muudatused avaldatakse ainult [GitHubi hoidlasse](https://github.com/jyri20-dev/DXF_korrastaja).

## Valmis programmi kasutamine

1. Paki `Lehemeister-Windows.zip` lahti ja käivita `Lehemeister.exe` Windows 10/11 64-bit arvutis. Kaasas on .NET käituskeskkond.
2. Vajuta **Ava joonis…** ja vali joonis (DXF, DWG, PDF või pilt). PDF ja pilt avanevad importaknas (eelvaade, lävi, mõõtkava); siltideta joonisel kontrolli tabelis nime, kogust ja paksust ning vajuta **Kinnita detailid**.
3. Vajuta **Vali kaust…** ja vali salvestamise põhikaust.
4. Nime eesliite väli on alguses tühi. Soovi korral sisesta enda eesliide, näiteks `EM2746_`. Linnuke **Lisa failinimesse kogus (_2TK)** määrab, kas kogus lisatakse nime lõppu. Ainult detailinime saamiseks jäta eesliide tühjaks ja eemalda koguse linnuke.
5. Vaata leitud detailide tabelit ning teateid. Vajuta **Salvesta detailid**.

Näide: joonise `PART_NAME=5131+B`, `QUANTITY=2`, `THICKNESS=5` annab faili:

```text
Valitud kaust/
  5mm/
    EM2746_5131+B_2TK.dxf
  8mm/
    ...
  15mm/
    ...
```

Koguse linnuke määrab koguse lisamise failinimesse sõltumata eesliitest; geomeetriat ei paljundata koguse jagu. Paksused võetakse jooniselt, need ei ole ette määratud. Ka kümnendpaksus (nt `2.5mm`) on toetatud. Infotekstid eemaldatakse väljundist vaikimisi; soovi korral märgi nende lisamise valik. Koordinaadid, ühikud, kihid ja geomeetria säilitatakse, detaile ei nihutata nullpunkti.

Olemasolevaid faile ei kirjutata üle. Korduv sama nimi salvestatakse eraldi lisandiga `_joonis2`, `_joonis3` jne, näiteks `EM2746_0059_8TK_joonis2.dxf`. Koguseid automaatselt ei liideta, sest joonisel võib sama detail korduda erineva geomeetria või kogusega. Uue ekspordi jaoks vali tühi sihtkaust.

## Visual Studios avamine

Paigalda Visual Studio 2022 (17.8 või uuem) koos **.NET desktop development** töökoormuse ja .NET 8 SDK-ga. Ava `DxfSorter.sln`, määra `DxfSorter.App` käivitusprojektiks ja vajuta **F5**. Lisamootorit (Python, ODA, FreeCAD) ei ole vaja: NuGet taastab netDxf, ACadSharp ja PdfPig teegid automaatselt.

## EXE loomine ühe klõpsuga

Windowsis käivita projekti juurkaustas **Build-Exe.cmd**. Valmis `Lehemeister.exe` ja versiooniga ZIP tekivad `artifacts` kausta. EXE sisaldab .NET-i; programmi kasutaja ei pea midagi eraldi paigaldama. Koostamiseks on vaja .NET 8 SDK-d ning esimesel koostamisel internetiühendust (NuGet).

Praeguse versiooni EXE asub vaikimisi `artifacts/Windows-1.12.14/Lehemeister.exe`. Korduskoostamisel on kausta lõpus ajatempel. Koostamise aken näitab EXE asukohta ja seejärel ZIP-paketi asukohta.

PowerShelli valikud:

```powershell
.\Build-Exe.ps1                              # pakett vaikekausta
.\Build-Exe.ps1 -OutputDirectory C:\MinuEXE   # vali uus väljundkaust
```

Olemasolevat väljundkausta ei kirjutata üle; vaikekausta korduskoostamisel luuakse ajatempliga kaust. Visual Studio **Publish** menüü `Windows-x64` profiil annab sama EXE; ZIP-paketi jaoks kasuta `Build-Exe.cmd`.

## Jooniste puhastaja

1. Vajuta peaakna vasakul **Jooniste puhastaja…** ja lisa üks või mitu DXF- või DWG-faili. Toetatud 2D-DWG-d puhastatakse sisseehitatud lugejaga, eraldi mootorit vajamata.
2. Vali puhastustoimingud. Vaikimisi eemaldatakse tekstid, mõõdud koos viitejoontega ning täpsed duplikaadid. Täidete ja nullpikkusega joonte eemaldamise saab eraldi sisse lülitada.
3. Vajuta **Analüüsi valikuid**. Tabel näitab iga faili algset, eemaldatavat ja alles jäävat objektide arvu. Ühe vigase faili korral saab teisi faile edasi töödelda.
4. Soovi korral märgi eemaldatavad kihid, analüüsi uuesti ja vajuta valitud faili jaoks **Vaata kontuure**. Valikute muutmisel tuleb tulemus enne salvestamist uuesti analüüsida.
5. Vali salvestuskaust ja vajuta **Salvesta puhtad DXF-id**. Väljundisse tekivad `_puhas.dxf` failid ja `puhastuse-aruanne.json`. Algfailid säilivad ning olemasolevaid väljundeid ei kirjutata üle.

Puhastaja ei nõua PART_NAME-, S=- ega positsioonitekste. DXF-is puhastatakse mudeliruumi iseseisvaid objekte; plokkide sisu ja paberiruumi paigutused säilitatakse. DWG-st koostatakse mudeliruumi koopia, kus teksti, mõõtude ja kihtide valikud kehtivad ka viidatud plokkides; paberiruum ei kuulu väljundisse. Painutatud detaili 2D-vaade jääb samaks vaateks. Kontuure ei skaleerita ega asendata ristkülikutega. Täpne duplikaat tähendab samu koordinaate samal kihil samade kuvamisomadustega; lähedal asuvaid jooni ei liideta. Kõigi objektide eemaldamise korral on salvestamine keelatud. Toetuse üksikasjad ja kontrollid: [puhastaja juhend](docs/cleaner-support.md).

Projektid:

- `DxfSorter.App`: eestikeelne Windows Forms kasutajaliides, Visual Basic.
- `DxfSorter.Core`: DXF/DWG lugemine, detailide leidmine (PART_NAME, positsioonitabel, sildita), DXF-i ettevalmistus (`DxfNormalization`), puhastaja ja eksport, Visual Basic; teegid netDxf 2023.11.10 (MIT) ja ACadSharp 3.8.0 (MIT).
- `DxfSorter.Import`: pilt (PNG/JPG/BMP) ja PDF → DXF puhtas .NET-is; PDF-i lugemiseks PdfPig 0.1.16 (Apache-2.0).
- [PDF-i ja DXF-i arenduskontroll ning teekide litsentsid](docs/pdf-dxf-teegid.md)
- `DxfSorter.Checks`: käsurea kontrollid sünteetiliste joonistega ja tegeliku DXF-näidisega.

```powershell
dotnet build DxfSorter.sln
dotnet run --project DxfSorter.Checks -- "C:\joonised\sisend.dxf" "C:\kontroll\uus-kaust"
dotnet publish DxfSorter.App -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish
```

## Esimese versiooni piirid

PART_NAME-vormingu detaili metaandmed peavad olema ühes TEXT/MTEXT objektis kujul `PART_NAME=...`, `QUANTITY=...`, `THICKNESS=...`. AutoCADi MTEXT fondi- ja lõiguvormindust puhastatakse. Infoteksti sisestuspunkt peab asuma detaili väliskontuuri piirava ristküliku sees. Programm ühendab LINE/ARC otsad 0,01 jooniseühiku tolerantsiga ning seob sisemised augud ja kontuurid sama ristküliku järgi.

See lahendus sobib kaasas olnud joonise laadile, kus detailid on üksteisest eraldi. See ei ole universaalne pesastatud kontuuride või tihedalt kokku paigutatud detailide tuvastaja: kattuvate piiravate ristkülikute, kontuurist väljas oleva teksti või mitme sildi puhul võib detail jääda eraldamata. Ebaselged seosed kuvatakse tabelis ja neid ei ekspordita. Lahtise või haruneva kontuuri puhul kuvatakse hoiatus, kuid algne geomeetria säilitatakse. Vaata eksporditud joonised CAD-programmis üle enne tootmises kasutamist.

Toetatud: AutoCAD 2000 või uuem DXF (ka binaarne) ja DWG alates AutoCAD 2004 (vt versioon 1.4.0), tasapinnalised LINE, ARC, CIRCLE ja sirgetest lõikudest LWPOLYLINE. INSERT-plokid, SPLINE, kõverad LWPOLYLINE lõigud ning kaldtasandid annavad eraldajas vea ainult detailile, mille kastis nad on; peaaknas tehakse enne eraldamist DXF-i ettevalmistus (netDxf, `DxfNormalization`), mis võtab plokid lahti ja lähendab kõverad. DWG imporditakse sisseehitatud ACadSharp-lugejaga. Uute erikujuliste jooniste puhul võib eraldusalgoritm vajada täiendamist.

## Kontrollitud näidis

Failist `EM2746_5150+B_4TK.dxf` leiti 90 infoteksti ja eksporditi 90 DXF-i: `5mm` 37, `8mm` 43, `15mm` 10. Kõik 1373 LINE, 610 ARC, 177 CIRCLE ning üks LWPOLYLINE säilisid üks kord. Failinimi `5mm/EM2746_5131+B_2TK.dxf` vastab soovitud näitele. Näidisel on korduvad detailinimed; programm annab nende kohta teate. `5066+B` kontuuri ühendustele antakse kontrollihoiatus.

Koostamine ja eraldamine on kontrollitud Linuxi pilvekeskkonnas; Windowsi graafilist akent siin käivitada ei saa. Windowsi EXE on ristkompileeritud, selle kasutajaliidese käivitamist Windowsis pole siin kontrollitud.

## Versioon 1.0.1 — laadimise veakäsitlus

DXF-i laadimine kasutab taustal ainult failitee koopiat; failivalimise dialoog ja tabeli uuendamine jäävad kasutajaliidese lõime. Tabel täidetakse konkreetsete väärtustega. Vigase faili järel puhastatakse tabel, salvestamine keelatakse ning uut faili saab valida. Töötlemise ajal akna sulgemine ootab töö lõppu.

Veateate korral näidatakse põhjust ning tegeliku logi asukohta. Praegune versioon kasutab EXE kõrval olevat `Logi` kausta või varukausta `%LOCALAPPDATA%\DxfSorter\Logi`. Logi sisaldab versiooni ja erindi üksikasju.

Windowsi EXE pakib kaasa ka vajalikud kohalikud DLL-id. Uus `.github/workflows/windows-checks.yml` koostab programmi Windowsis ning kontrollib avaldatud EXE-ga päris Windows Forms akent: 90 detaili kuvamine, vigase faili käsitlemine, uus laadimine ja 90 faili eksport. Windowsi testi tulemust vaata GitHubi **Actions** lehelt.

Windowsis saab sama kontrolli käsitsi käivitada PowerShelliga (väljundkaust peab olema uus):

```powershell
$p = Start-Process .\Lehemeister.exe -ArgumentList '--smoke-test "C:\joonised\EM2746_5150+B_4TK.dxf" "C:\kontroll\uus-kaust"' -PassThru -Wait
$p.ExitCode # 0 = edukas; muidu vaata error.log
```

## Versioon 1.0.2 — CAD-programmis avatud DXF

Kuvatõmmisel ilmnenud `IOException` tähendas, et teine programm hoidis DXF-faili avatuna. Varasem `File.ReadAllBytes` jagas ainult lugemisõigust ja võis seetõttu konfliktida CAD-programmi olemasoleva kirjutusõigusega failikäepidemega.

Uus lugeja kasutab `FileStream`-i jagamisrežiimiga `FileShare.ReadWrite Or FileShare.Delete`. Kui teine programm lubab lugemist, saab DXF-i avada seda programmi sulgemata. Kui teine programm keelab kogu ligipääsu, näidatakse teadet **Sulge joonis seda kasutavas programmis ja proovi uuesti**. Lukku ei saa tarkvaraga eirata. Kui faili suurus või muutmisaeg lugemise käigus muutub, katkestatakse laadimine ja palutakse oodata salvestamise lõppu.

Windowsi kontrollid sisaldavad nüüd ka lugemist CAD-laadse avatud kirjutuskäepideme kõrval, täielikult lukustatud faili veateadet ja akna taastumist pärast faili vabastamist. Visual Studio võib silumisseadistuse tõttu erindi hetkel peatuda; **F5** jätkab käivitamist ja laseb programmi veakäsitlusel teadet kuvada. Tavakasutuseks käivita avaldatud EXE või kasuta **Ctrl+F5**.

## Versioon 1.0.2 — AutoCAD LT väljund ja tühi eesliide

Vana eksport kopeeris lähtefaili HEADER/TABLES/BLOCKS sektsioonid, kuid jättis OBJECTS sektsiooni välja. Nii võisid väljundisse jääda puudulikud CAD-seosed. Viga korrati eraldi CAD-lugejaga: vana väljund ei avanenud netDxf-is.

Uus eksport loob iga detaili jaoks tervikliku **AutoCAD 2000 ASCII DXF-i (AC1015)**: uued objektitunnused, tabelid, mudeliruumi ja paigutuse seosed ning OBJECTS sektsioon. Geomeetria kloonitakse algjoonisest, lähtefaili paberiruumi ja abisõnastikke ei kopeerita käsitsi. Vaade keskendatakse detailile. netDxf-i rasterseadistuse omaniku viide korrigeeritakse faili enda sõnastiku järgi. Iga fail taasavatakse enne edukaks märkimist. Sõltumatu `ezdxf`-kontroll kinnitas kõigi 90 faili taasavamise ilma parandusteta ja kõigi 2161 geomeetriaobjekti säilimise. AutoCAD LT ennast pilvemasinas ei ole; kontroll ei tähenda selles rakenduses tehtud avamist.

Nime eesliide **EM2746_** → **EM2746_5131+B_2TK.dxf**. Tühi eesliide → **5131+B.dxf**. Korduvate nimede korral säilivad `_joonis2` jne lisandid. Kasuta vana ekspordi asemel uut tühja väljundkausta.

Sõltumatu kontroll:

```powershell
python -m pip install ezdxf==1.4.4
python DxfSorter.Checks/verify_dxf.py Samples/EM2746_5150+B_4TK.dxf "C:\kontroll\uus-kaust"
```

Kolmanda osapoole litsents: `ThirdParty/netDxf-LICENSE.txt`.

## Versioon 1.0.3 — venekeelsed positsioonid ja S=paksus

Programm tuvastab nüüd ka tabelijoonise, kus detailimärked on näiteks **Поз.02/21 - 2шт.**, **Позиция 2**, **Pos 2** või **Position 2**, ja paksus on märgitud **S=10 (AISI316)**. Kogus peab olema joonisel kirjas (`шт.`, `TK`, `pcs` või koguse võtmesõna); puuduvat kogust ei asendata oletusega.

Uus töövoog aktiveerub, kui joonisel pole PART_NAME-märkeid. Positsiooniteksti ümber leitakse ristkülikukujuline tabelilahter, S=paksus päis seotakse selle veeruga tabeli piirjoonte abil. Täislahtri eraldusjoonte puhul valitakse positsioonitekstiga vaateosa. Kontuurikiht tuvastatakse suletud polüjoonte ja ringide järgi; tuvastatud kiht kuvatakse teadetes. Raamid, mõõdud, revisjonimärgid, abijooned ja teise vaate objektid jäetakse ekspordist välja. Ebaselge paksus, kiht või vaadete seos märgitakse tabelis veaks.

See režiim toetab ka kõveraid LWPOLYLINE lõike, nende kaari ega bulge-väärtusi ei sirgestata. PART_NAME-vormingu olemasolev eraldustöövoog jääb samaks. Kõiki erinevaid tabelipaigutusi, raamideta jooniseid ega mitmel kihil olevaid lõikekontuure see automaatne tabelirežiim ei kata.

Kaldkriips positsioonis asendatakse Windowsi failinime jaoks sidekriipsuga:

- `Поз.02/21 - 2шт.` + `S=10` + eesliide `TEST_` → `10mm/TEST_02-21_2TK.dxf`.
- Sama detail tühja eesliitega → `10mm/02-21.dxf`.

Kontrollitud fail: `Samples/010519-1_cutting stainless steel_Rev.0_02.05.2019.dxf`.
Kõik **35 positsiooni** eraldati; väljundites oli **85 lõikekontuuri objekti** (alates 1.4.0 on **83**, vt versioon 1.4.0). Kahe sõltumatu lugejaga kontrolliti taasavamist, auditit, iga positsiooni geomeetriat, kogust ning paksusekausta. Kontrollandmed on `Samples/position-table.expected.json`. Vana näidise 90 detaili kontroll läbib samuti. AutoCAD LT ega Windowsi akent Linuxis ei käivitata; Windowsi kontrollid on GitHub Actionsi töövoos.

```powershell
dotnet run --project DxfSorter.Checks -- "Samples/010519-1_cutting stainless steel_Rev.0_02.05.2019.dxf" "C:\kontroll\positsioonid" et-EE
python DxfSorter.Checks/verify_dxf.py "Samples/010519-1_cutting stainless steel_Rev.0_02.05.2019.dxf" "C:\kontroll\positsioonid" Samples/position-table.expected.json
```

## Versioon 1.0.4 — kogus failinimes valikuliselt

Nime eesliite väli on vaikimisi tühi; kasutaja saab selle ise sisestada. Uus linnuke **Lisa failinimesse kogus (_2TK)** on vaikimisi sisse lülitatud. See toimib eesliitest sõltumatult:

| Eesliide | Koguse linnuke | Failinimi |
| --- | --- | --- |
| `EM2746_` | Sees | `EM2746_5131+B_2TK.dxf` |
| `EM2746_` | Väljas | `EM2746_5131+B.dxf` |
| Tühi | Sees | `5131+B_2TK.dxf` |
| Tühi | Väljas | `5131+B.dxf` |

Koguse lugemine jooniselt ja tabelis näitamine jätkub mõlema valikuga. Paksusekaustad ja DXF-geomeetria ei sõltu sellest valikust. Korduvate failinimede eristamiseks säilib `_joonis2` jne lisand.

## Versioon 1.0.5 — EXE koostamine ja STEP-koostud

Lisatud ühe klõpsuga EXE koostamine, Visual Studio avaldamisprofiil ning STEP-detailide ja alamkoostude eraldamine nimede, koguste ja koostupuuga. Windowsi täielikus paketis on STEP-mootor kaasas. GitHub Actions kasutab sama koostamisskripti ning kontrollib avaldatud DXF- ja STEP-aknaid Windowsis.

Kolme agendi ülevaatuse käigus parandati ka DXF-tabelirežiimi juhtumid: mitu võimalikku lõikekihti, lahtri piiri ületav kontuur ning vastuolulised kogused/paksused takistavad nüüd puuduliku detaili eksporti. Vanema DXF-i `ANSI_1251` päist arvestatakse, et vene detailinimed säiliksid.

STEP-kontroll loob päris hierarhilise näidiskoostu ja kontrollib nimede, korduste koguste, paigutuste ning eksporditud geomeetria säilimist. Linuxi kontrollid ei tõesta Windowsi akna käivitamist; päris Windowsi kontrollide tulemused on GitHub Actionsis.

## Versioon 1.0.6 — Windowsi vaade ja jooniste puhastaja

Lisatud hele Windowsi stiilis kasutajaliides: Segoe UI, valged sisupaneelid, sinised tegevusnupud ning külgmenüü DXF-, STEP- ja puhastustööriistade jaoks. Kõigi vaadete all on **Autor: Jüri**. EXE ja aknad kasutavad uut jooniseikooni.

Puhastaja pakub mitme faili analüüsi, eemaldatavate kihtide valikut, kontuuride eelvaadet ja failipõhist aruannet. Kaasas olnud PART_NAME-jooniselt eemaldati 90 infoteksti; venekeelsest positsioonijoonisest 77 teksti, 130 mõõtu/viitejoont ning kolm täpset topeltjoont. Sõltumatu CAD-lugeja kinnitas väljundite taasavamise ilma parandusteta ning säilinud kontuuride, aukude, kõverate ja plokkide geomeetria. Kontroll hõlmab ka SPLINE-i lippe, et avatud kõver ei muutuks salvestamisel kinniseks.

```powershell
dotnet run --project DxfSorter.Checks -c Release -- --clean-checks Samples/EM2746_5150+B_4TK.dxf "C:\kontroll\puhastatud.dxf"
python DxfSorter.Checks/verify_cleaning.py Samples/EM2746_5150+B_4TK.dxf "C:\kontroll\puhastatud.dxf"
```

GitHub Actionsis on puhastaja Windowsi akna, eelvaate, vigase faili järel jätkamise ja aruande kontroll. Linuxi pilvekeskkonnas Windowsi kasutajaliidest ega AutoCAD LT-d käivitada ei saa.

## Versioon 1.0.7 — kompaktsem DXF-vaade

Peaakna alumine mitmerealine teatekast on eemaldatud ning detailide tabel kasutab vabanenud ruumi. Joonise lisateated on kättesaadavad tabeli **Kontroll** veerupäise kohal hiirt hoides. Laadimise ja salvestamise vead kuvatakse endiselt veateatena.

## Versioon 1.0.8 — eri keelte märked ja kontuuride parandaja

Positsioonimärked töötavad nüüd eesti, vene, inglise, saksa, soome, rootsi, läti, leedu, poola ja ukraina levinud kirjapiltidega. Näiteks `Positsioon nr. 2`, `Позиция №2`, `Поз.2`, `Position 2`, `Positio 2` ja `Pozycja 2`. Tuvastatakse ka nende keelte koguse- ja paksusemärksõnad, nt `Kogus=2`, `Количество=2`, `Menge=2`, `Paksus=5`, `Толщина=5` ja `Dicke=5`. `PART_NAME` vormingu kogus ja paksus kasutavad sama lugejat. Vaata [keelemärkide juhendit](docs/multilingual-labels.md).

Agentide kontrollis leitud juhtumid parandati: poolikut positsiooninime ega murdarvulist/vigast kogust ei võeta õigeks; vale kohalik paksus ei asendu märkamatult päise paksusega; kümnendpaksuse täpsus säilib. Mitmel kihil olev LINE/ARC-väliskontuur ja auk ei tohi põhjustada ainult augu eksporti. PART_NAME- ja positsioonimärkidega segajoonis annab osalise ekspordi asemel selge veateate.

**Kontuuride parandaja** kasutamine:

1. Vajuta vasakul **Kontuuride parandaja** ja vali ASCII DXF.
2. Vaata leitud ühenduste tabelit ja eelvaadet. Roheline tähistab lisatavat ühendust; oranž tähistab alles jäävat lahtist otsa. Reale vajutades suurendatakse seda vahet.
3. Soovi korral vali geomeetriakiht ning muuda suurimat parandatavat vahet ja ühendustäpsust. Väärtused on jooniseühikutes. Vajuta **Analüüsi kontuure**.
4. Vali salvestuskaust ning vajuta **Salvesta parandatud DXF**. Tulemuseks on `_parandatud.dxf` ja `.parandus.json` aruanne. Algfaili ega olemasolevaid väljundeid ei kirjutata üle.

Parandaja säilitab algsed LINE-, ARC- ja CIRCLE-objektid ning lisab ainult lühikesi LINE-ühendusi. Esimene versioon toetab XY-tasandi nullpaksusega kontuure, sealhulgas R12 DXF-i. Uusi ühendusi ei lisata eri kihtide vahele, liiga suurtele või ebaselgetele vahedele ega läbi olemasoleva geomeetria. Toetamata kontuuriobjektid valitud kihtidel takistavad automaatset parandamist. Alles jäävate lahtiste või harunevate otste puhul kuvatakse osaline tulemus. Kontrolli väljundit oma lõikeprogrammis; **null lahtist otsa tähendab sulgumist valitud ühendustäpsuse piires**, mitte kõigi võimalike CAM-kontrollide läbimist.

Sinu failil `3AFP9464428.dxf` säilisid kõik **454 algobjekti** (276 ARC, 129 LINE, 49 CIRCLE). Vaikeseadetega lisati **7 ühendusjoont**; lahtisi otsi oli **14 → 0** täpsusega `0.00001`. Suurim parandatud vahe oli `0.00465555` jooniseühikut. Lähtefaili ühik on määramata. Sõltumatu ezdxf-kontroll avas väljundi parandusteta ning kinnitas algsete kõverate, aukude ja koordinaatide säilimise.

```powershell
dotnet run --project DxfSorter.Checks -c Release -- --repair-checks Samples/3AFP9464428.dxf "C:\kontroll\parandatud.dxf"
python DxfSorter.Checks/verify_repair.py Samples/3AFP9464428.dxf "C:\kontroll\parandatud.dxf"
```

Täiendusvõimalused ja uuritud avatud lähtekoodiga projektid: [agentide ülevaatus](docs/improvements-review.md).

## Versioon 1.0.9 — paigutus ja DPI

Windowsi DPI ja kirjatüüp seadistatakse enne juhtnuppude paigutamist. Peaakna külgmenüü on laiem, vormi väljade veerud ja read arvestavad sisu mõõtu ning nuppude vertikaalset polstrit on vähendatud. Pealkirja rida kohandub teksti kõrgusega, et suurema Windowsi skaleerimise korral teksti ei lõigataks.

Versioonis 1.0.10 on põhitekst suurem (11 pt) ning abitekst ja tabelipäised tumedamad. Koguse lisamine failinimesse on vaikimisi välja lülitatud; kasutaja saab selle linnukesega sisse lülitada.

## Versioon 1.1.0: CAD import ja PDF

Uus **CAD import ja PDF** tööriist ning laiendatud failivalik puhastajas ja parandajas: DWG (paigaldatud ODA teisendajaga), vektor-PDF, STEP/STP ja IGES/IGS. 3D-failist valitakse tasapinnaline pind või kasutatakse paigaldatud FreeCAD/SheetMetal mootoriga ühe detaili lahtivoltimist ja kontrollitud ANSI K-tegurit. Teisendatud DXF-i saab puhastada ja parandada olemasolevate tööriistadega.

Puhastaja valik **Salvesta ka puhas PDF (1:1)** loob puhastatud kontuuridest PDF-i. PDF-i impordil valitakse leht, ala ja kinnitatakse mõõtkava; skannitud pilti automaatselt ei vektoriseerita. STEP-koostude koguse linnuke on nüüd samuti vaikimisi tühi.

Täielik Windowsi pakett sisaldab PDF/STEP/IGES mootorit; ODA, FreeCAD ja SheetMetal paigaldatakse eraldi. [Vormingud, kasutusjuhend ja kontrollimise piirangud](docs/cad-import.md).

DXF-i keerukate objektide korral avaneb ettevalmistus: `INSERT`-plokid, `SPLINE` ja kaarega polüjooned teisendatakse kontrollitud tolerantsiga, infotekste säilitades. See lahendab senise „toetamata objektid” piirangu toetatud 2D-objektide puhul.

Versioon 1.1.1 laiendab DXF-i ettevalmistuse kontrolli toetamata objektidele ja tasandi suundadele. Faili avamisel kasutatakse uut automaatset töökausta; eraldi CAD-aknas küsitakse puuduv sisend ja salvestuskaust dialoogiga.

**Logi:** programmi kõrval on kaust `Logi`. Iga käivitus loob eraldi `cad-kuupäev-kellaaeg-protsess.log`; vead lähevad lisaks `error.log` faili. Logi sisaldab versiooni, objektide arve, probleemseid tüüpe/tasandeid, detailide hoiatusi ja teisendamise tulemust. Kui programmi kausta ei saa kirjutada, kasutatakse `%LocalAppData%/DxfSorter/Logi`. Logid sisaldavad failiteid, kuid joonise täisteksti ei kopeerita.

## Versioon 1.1.2

Parandatud mootori leidmine ja seadistamine Visual Studios ning CAD-importimise akna paigutus. DXF-i aknas kuvatakse ainult DXF-i valikud ja nupp **Valmista DXF ette**; teated jäävad seadistuste kerimisest eraldi nähtavale.

Vastupidise tasandisuunaga `(0,0,-1)` tasapinnalised ringid ja kaared parandatakse nüüd täpselt programmi sees: asukoht, raadius ja kaare geomeetria säilivad ning Python-mootorit ei vajata. Algfail, tekstid, tabelid ja paberiruum säilivad eraldi töökoopias. See toimib juhul, kui ülejäänud mudeliruumi objektid on eraldaja toetatud kujul; keerukad plokid ja splainid vajavad üldist CAD-ettevalmistust.

Lähtekoodist käivitamiseks kasuta vajaduse korral **Setup-CadEngine.cmd** ja koosta projekt uuesti. Täieliku Windowsi ZIP-i mootor on juba kaasas. Mootori leidja kontrollib EXE kausta, selle lähtekoodi hoidlat või selgelt määratud `DXFSORTER_ENGINE_HOME` kausta, mitte suvalist süsteemi Pythonit.


## Versioon 1.2.0: ühine CAD-töövoog ja painutusväljund

**Ava CAD-fail…** valib DXF-i, DWG, STEP-i või PDF-i samast dialoogist. Infosiltidega 2D-joonis avaneb detailide eraldajas; ilma detailiinfota kontuur avaneb puhastajas. STEP suunatakse detailide/koostude tööriista, kus loetakse tegelik XCAF-struktuur ja nimed. Üks detail saab otse **Lõikekontuur / painutus** tööriista; koost eraldatakse esmalt detailideks. Salvestuskaust, valikuline eesliide ja koguse valik antakse edasi. CAD-importimise aknas saab muuta väljundi nime.

Sisseehitatud **ACadSharp 3.8.0** DWG-lugeja kasutab .NET-i ega vaja eraldi Pythonit või ODA-t toetatud 2D-objektidele. Hoiatused, tundmatud objektid, dünaamilised plokid, välisviited ja 3D-kehad suunavad välise teisendaja juurde. DWG lugemine ei tähenda 3D-lahtivoltimist. Kontrollitud on binaarse DWG2000 ja DWG2013 näidiste geomeetria, ühikud, kihid, tekst, atribuudid ning pööratud/peegeldatud plokid.

FreeCAD + SheetMetal lahtivoltimise juures on vaikimisi märkimata valik **Salvesta ka eraldi painutusjoonis ja painutuste andmed**. Lõike-DXF sisaldab endiselt ainult kontuure ja auke. Lisaväljund `_painutus.dxf` sisaldab `CUT`- ja `BEND`-kihte; `_painutus.json` sisaldab jooneasukohti, paksust, ANSI K-tegurit ning SheetMetali märgiga sisenurka ja valitud pinnaraadiust. Need ei ole painutuspingi juhtprogramm ega automaatselt siseraadiuse/painutusjärjekorra määrang.

STEP-i lehtmetallivihje on geomeetriline abi, mitte lubadus et iga detail on lahtivolditav. Üksik tahkis, konstantne paksus, sobiv lähtepind, paigaldatud FreeCAD/SheetMetal ja kontrollitud K-tegur on jätkuvalt vajalikud. Kui 3D-fail muutub pärast pindade analüüsi, tuleb pinnad uuesti leida.

[GitHubi teegid, uurimistulemused ja järgmised võimalikud täiendused](docs/dwg-dxf-research-20261009.md).

## Versioon 1.2.1: EXE töölogi ja koostamise logi

Valmis EXE salvestab automaatselt oma `Logi` kausta käivitamise info, tööetappide alguse/lõpu ja kestuse, valitud seaded, analüüsi tulemused, väljundfailide asukohad ning mootorite täieliku `STDOUT`/`STDERR` väljundi. Ka puhastaja üksikute failide vead säilivad koos tehnilise veajäljega. Peaaknas on **Ava logid**; kirjutuskeelu korral kasutatakse kasutaja kohalikku varukausta.

`Build-Exe.cmd` tekitab lisaks lähtekoodi juurde `Logi/build-...log`, mis salvestab EXE koostamise ja pakkimise konsooliväljundi. Töölogi tekib ka siis, kui kasutad ainult valmis EXE-t. [Logide sisu ja asukohad](docs/logging.md).

## Versioon 1.2.2: tegevuslogi, kohe nähtavad failivead ja nädala arendusraport

Puhastaja loeb nüüd ka kasutaja saadetud vanemaid DWG-jooniseid otse: nullkõrgusega mõõdustiilid taastatakse ainult mõõtude eemaldamise valikuga, R14-joonised väljastatakse loetava DXF 2013 kujul ning puhastus eemaldab teksti ja mõõte ka viidatud plokkidest. Täidete sisemiste ja välimiste piiride märgistus säilitatakse. Kontrollitud on kõik kümme üleslaadimist ehk üheksa eri DWG-faili; mudeli ja plokkide geomeetria ning ühikud võrreldi sõltumatu DXF-lugejaga. Raamid ja muud vaated säilivad; 2D-painutusvaadet ei lahtivoldita oletuste põhjal.

Logi jälgib ka akende, nuppude, valikute, sisestuste ja töötluse oleku muutumist. Tekstilogi kõrval on JSONL-sündmuslogi, mis seob failitee, versiooni, toimingu tunnuse, kestuse ja vea jälje. Vigane fail ilmub kohe akna allosas teateribale, ka puhastaja taustatöö ajal. Teate klõps avab logikausta; teiste failide töötlemine jätkub.

**Arendusraport (7 päeva)** loob ZIP-i algsete töölogide ning inim- ja masinloetava koondraportiga: korduvad vead, vigadega failid, kasutatud versioonid ja tööajad. Raport sobib järgmise iganädalase uuenduse kavandamiseks. Sama raporti saab luua käsuga `Lehemeister.exe --diagnostics-report uus-raport.zip`. [Tegevuslogi, kohe nähtavad probleemid ja raporti piirangud](docs/logging.md).

## Versioon 1.3.0: mõõtkava ja vaated puhastajas (Calculaatori puhastaja)

Puhastaja analüüsib iga DXF-/DWG-algfaili Calculaatori 2.7.27 puhastajaga (C# teek `DrawingPrep`) enne, kui midagi eemaldatakse. Tabelis on uued veerud **Mõõtkava** (nt `✔ ×6`, `⚠ ×1 eeldatud`, `✖ teadmata`) ja **Leht/vaated** (raam, kirjanurk, sarnaste vaadete arv). Kui „Eemalda mõõdud“ kaotaks Calculaatori jaoks mõõtkava või vaate tõendi, on real **Valmis · ⚠ mõõdud** koos selgitusega; salvestamist see ei takista. `puhastuse-aruanne.json` saab iga faili juurde ploki `analysis`. Puhastatud DXF-id ei muutu.

Calculaatorisse mineva joonise jaoks kasuta algfaili või jäta mõõdud alles. Kontrollid (kõik ilma akendeta):

```powershell
./DrawingPrep/Test-DrawingPrepSource.ps1                                                    # teegi failide räsid vs DrawingPrep/SOURCE.md
dotnet run --project DrawingPrep/DrawingPrep.Regression -c Release                         # Calculaatori DXF-impordi kontrollid
dotnet run --project DrawingPrep/DrawingPrep.Regression -c Release -- --cleaner-checks     # puhastaja otsustuskontrollid
dotnet run --project DrawingPrep/DrawingPrep.Regression -c Release -- --write-prep-fixtures $env:TEMP\prep-fixtures
dotnet run --project DxfSorter.Checks -c Release -- --prep-checks $env:TEMP\prep-fixtures            # Visual Basicu sild (vajab eelmise käsu kausta)
```

[Kavand ja järgmised etapid](docs/drawingprep-kavand.md).

## Versioon 1.4.0: Jüri 1.0.5 otsused, DWG detailide eraldamisel, mõõtjooned ja katkised DXF-id

**Detailide eraldaja** (Jüri otsused 09.–12.10.2026):

- **Kattuvad jooned ja kaared** samal kihil (tolerants 0,01 mm, joonise ühikutesse teisendatult): alles jääb see, mis jätab detaili materjali rohkem — väliskontuuril välimine, avadel sisemine. Positsioonitabeli näidises eemaldatakse seetõttu kaks topeltkaart (`position-table.expected.json`: 85 → 83 objekti).
- **Peidetud kihid:** külmutatud, välja lülitatud ja `Defpoints` kihi objektid jäävad lõikest välja (hoiatus detaili kaupa). Nimepõhiseid abikihte (CENTER, DIM jne) välja ei jäeta.
- **Detaili nimi** on kuni 12 märki. `/` ja `\` → `-` (`02/21` → `02-21`), muud Windowsi failinimes keelatud märgid → `_` (hoiatus „Nimi muudetud“). Kui nimi on üle 12 märgi, Windowsi reserveeritud (CON, PRN, COM1 …) või lõpeb punktiga, jääb ainult see detail salvestamata; teised salvestatakse. Ühe faili kirjutamise viga (nt kaust on kirjutuskaitsega või tee on liiga pikk) ei peata teisi; real on eestikeelne põhjus. Olemasolevaid faile üle ei kirjutata: kui sihtkaustas on sama nimega fail, peatub salvestus enne kirjutamist (vali uus kaust).
- **Paksus:** kui sildil paksust pole (ka tühi `THICKNESS=`), salvestatakse detail kausta `Paksuseta` ja tabelis on „puudub“. Paksust ei valita kunagi vaikimisi. Vigane või vastuoluline paksus (`THICKNESS=abc`, `THICKNESS=0`, kaks eri väärtust, positsioonitabelis vigane `S=` veerupäis) annab vea. `THICKNESS 5` ja `THICKNESS:5` loetakse nagu varem ([märksõnad](docs/multilingual-labels.md)).
- **Mõõdud ja viited** (DIMENSION, LEADER, MULTILEADER, TOLERANCE) jäetakse vahele ka detaili kastis. Paberiruum tuvastatakse ka AutoCADi kujul `67 = "     1"`.
- **Toetamata objekt** (SPLINE, INSERT, ELLIPSE, HATCH, kõver või 3D polüjoon) ei lükka enam kogu joonist tagasi: detailidest väljas jäetakse vahele hoiatusega, detaili kastis annab vea ainult sellele detailile. Positsioonitabelis ei jää lõikekihi HATCH, SOLID ega MLINE enam vaikselt lõikest välja: lahtri sees olev objekt annab vea sellele lahtrile, lahtritest väljas olev hoiatuse ja objekt, mille asukohta ei saa tuvastada (nt asukohapunktita HATCH), vea kõigile positsioonidele.
- **Silt augus:** kui silt on ümmarguses augus, mille sees pole midagi, saab detailiks ümbritsev väliskontuur (hoiatusega); muu augu (nt nelinurkse augu) korral on seos ebaselge (vt järgmine punkt). Silt kontuuri joonel seotakse sama kontuuriga.
- **Segane tuvastus → vali joonisel:** kui detaili ja kontuuri seos on ebaselge (silt nelinurkses augus, raam ühe detaili ümber, mitu silti ühes kontuuris jms), saab rida veaoleku ja veerus **Kontuur** lingi „Vali kontuur…“. Pärast laadimist küsib programm, kas avada joonis. Aknas klõpsa detaili materjalile ja vajuta **Kinnita**; **Jäta vahele** jätab detaili salvestamata, **Eelmine/Järgmine** liigub segaste detailide vahel, **Sobita** ja **Silt** muudavad vaadet, hiireratas suumib ja lohistamine nihutab. Valitud detaili olek on „Valmis (käsitsi valitud)“; rea topeltklõps avab akna uuesti. Positsioonitabelis klõpsuvalikut ei ole.
- **Kiirus:** 3000 detaili, 30 000 lõiku ja 1500 positsiooni loetakse arendaja arvutis alla sekundi (1.3.0-s kuni minuteid). Edenemisriba ja Katkesta nuppu ei lisatud (Jüri otsus).

**Sisendid:** DXF (ka binaarne) ja DWG alates AutoCAD 2004. AutoCADi `$DWGCODEPAGE` koodilehed (ANSI_n, DOSn, 8859_n, BIG5, GB2312, KSC5601, JOHAB, MACINTOSH jt; tundmatu nimi loetakse Windows-1252 kodeeringus hoiatusega), BOM, ainult-CR reavahetused ja vigane UTF-8 (hoiatusega) loetakse detailide eraldamisel; peaaken suunab sellise joonise eraldajasse, samuti ainult `ENTITIES`-sektsiooniga DXF-i. Jooniste puhastaja loeb teksti nagu 1.3.0: vanemas kui AutoCAD 2007 DXF-is ainult koodilehed ANSI_n ja 8859_n, BOM-i ja ainult-CR reavahetusega faile mitte. Teises programmis lukus DXF annab teate „Sulge joonis …“. DWG teisendatakse sisseehitatud lugejaga (ACadSharp 3.8.0); fail tuvastatakse sisu järgi, nii et ka `.dxf` nimega DWG avaneb. Detailide eraldamisel jäetakse DWG-st välja kaks klassi objekte, ka detaili kastist, ja nende arv kirjutatakse logisse. Mittelõikavad objektid (mõõdud ja viited, pildid, tabelid, abijooned, nt MULTILEADER) lõiget ei mõjuta. Geomeetriat kandvad objektid, mida DXF-i teisendus ei säilita (REGION, 3DSOLID, MESH jt), võivad olla detaili kontuur või ava: enne laadimist küsib programm „Kas jätkata?“ (vaikimisi Ei), ja kui jätkad, võib detail jääda „Valmis“ ka siis, kui väljajäetud objekt oli selle kontuur või ava, seepärast kontrolli joonist CAD-is. 3DFACE ja MLINE jäävad alles ja annavad detaili kastis vea nagu DXF-is. AutoCADi tavalised kahjutud lugemisteated (puuduv reaktor, tundmatu vaatestiil) ei lükka joonist enam tagasi.

**CAD-ettevalmistus** ei lõhu enam mõõte ega viiteid (DIMENSION, LEADER, MULTILEADER, mõõtude `*D` plokid) joonteks, mis jõudsid lõikefaili: need jäetakse välja ja loendatakse impordi aruandes. Ainult mõõtude pärast ettevalmistust ei avata, nii et puhastaja „Eemalda mõõdud“ töötab algfailil; kontuuride parandaja jätab mõõdud vahele.

**Katkine DXF** (nt pooleli jäänud kopeerimine) antakse eraldajas, puhastajas, parandajas ja mõõtkava analüüsis kohe tagasi teatega „Fail on poolik (tõenäoliselt katkenud kopeerimine)“, enne kui CAD-lugeja jõuab hanguda. Korrektseid faile, mille reaarv on paaritu (nt rida pärast `EOF`-i), enam ei keelata.

Ettevalmistuse ajutised koopiad (`%LOCALAPPDATA%\DxfSorter\Prepared`) kustutatakse programmi sulgemisel; käivitusel kustutatakse kõik üle 7 päeva vanad (CAD-impordi vaikekaust ainult 7 päeva järel). Puhastaja ei kuku, kui mõõtkava teek ei laadi (veerus on põhjus), ja analüüsib uuesti, kui algfail on kettal muutunud.

Kontrollid: `DxfSorter.Checks` vaikimisi jooks (sisendid ja DWG, kihid, nimed, paksus, kontuuri valik, jõudlus ajapiiriga 8 s, katkised failid), `--log-checks` (sessioonilogi, 7 päeva arendusraport, ajutised kaustad) ja `--prep-checks` (teegita laps, vahemälu). Peaakna valikuakent kontrollib GitHub Actionsi akna test.

## Versioon 1.5.0: lõikedetail täpsete kaartega ja andmefailid

**Jooniste puhastajas on režiim „Lõikedetail“** ([juhend](docs/cut-part.md)). Valik **Režiim: Puhas joonis / Lõikedetail** on failivaliku kõrval; „Puhas joonis“ töötab nagu varem.

- Iga DXF-/DWG-algfail analüüsitakse Calculaatori 2.7.27 loogikaga: leheraam, kirjanurk, põhivaade ja mõõtkava joonise mõõtudest. Tabelis on olek värviga: **roheline** = kinnita, **kollane** = kontrolli (nõrk tõend, ×1 ainult eeldatud, mitu detaili), **punane** = sisesta mõõtkava või paranda, **sinine** = joonisel on mitu sarnast vaadet.
- **Mõõtkava ×** ja **Tegelik laius mm** saab tabelis muuta (`12,5` või `12.5`); muutus tühistab kinnituse ja rea tekst algab „Mõõtkava käsitsi“ (tühjendatud lahtri korral on rida punane ja tekst algab „Mõõtkava ja tegelik laius on käsitsi tühjendatud“).
- **Vali vaade…** (või topeltklõps real, mille joonisel on mitu sarnast vaadet, ka juba valitud vaatega) avab vaate valiku akna: pisipildid, joonistatud ja päris suurus, mõõtude ja aukude arv ning terve leht nummerdatud vaadetega. **Kinnita see vaade** valib detaili kontuurid ja mõõtkava selle vaate mõõtudest.
- **Märgi kõik kasutatavad** märgib ainult rohelised read; teised märgib operaator ise. Kinnitamata rida ei salvestata.
- **Salvesta lõikedetailid:** `<algfail>_detail.dxf` millimeetrites (`$INSUNITS = 4`), üks detail faili kohta (mitu detaili → `_detail_1`, `_detail_2` …; sama nimega teine algfail, nt `a.dxf` ja `a.dwg` → `a_joonis2_detail.dxf`), detail algab nullpunktist. Kui algfail muutus pärast analüüsi, seda rida ei salvestata (rida punane: analüüsi uuesti ja kinnita uuesti). Kontuurid on kihil `CUT` **algjoonise täpsete kaartega** (keskpunkt ja raadius algobjektist, mõõtkavaga korrutatud), mitte lõikudeks tükeldatult. Painutusjooned (`bend*`, `painut*`, `biege*`) on kihil `BEND`, märgistus (`*mark*`, `engrav*`, `graveer*`, `märg*`) kihil `ANNOTATION`; raam, mõõdud ja tekst jäävad välja. Kui kontuuri osa on algjoonises SPLINE või algobjekti ei leitud, kirjutatakse see osa polüjoonena ja rida muutub kollaseks.

**Andmefail `<fail>.dxf.json`** iga lõikedetaili ja iga detailide eraldaja väljundi kõrval (jälgitavuseks; Calculaator seda ei loe): programmi versioon ja commit, algfail ja väljund koos SHA256-ga, detaili nimi, kogus ja paksus koos päritoluga (silt, positsioonisilt, veerupäis; puuduv = `null`), mõõtkava ja selle päritolu, kontuuride arv, mõõdud ja pindala ning operaatori kinnitus. Detailide eraldaja väljundkaustas on nüüd iga `.dxf`-i kõrval `.dxf.json`; DXF-failid ise ei muutunud. Kui sihtkaustas on sama nimega andmefail juba olemas, jääb see detail salvestamata (teised salvestatakse).

**Arendajale:** puhastaja sild C# teegini on eraldi projektis `DxfSorter.Prep`; `DxfSorter.Core` ei sõltu enam teegist. Kontrollid: `dotnet run --project DxfSorter.Checks -c Release -- --cutpart-checks $env:TEMP\prep-fixtures $env:TEMP\cutpart-output` (vajab `--write-prep-fixtures` kausta, vt versioon 1.3.0; väljundkaust peab olema uus või tühi, kordusjooksul kustuta see enne) ja `python DxfSorter.Checks/verify_sidecars.py $env:TEMP\cutpart-output` (vajab Pythoni paketti `ezdxf`, CI-s `pip install ezdxf==1.4.4`).

## Versioon 1.5.1: AutoCAD 2026 DWG ja mitme kihiga positsioonitabel

Päris AutoCAD 2026 (AC1032) laserlõikejoonis 22 positsiooniga ei eraldunud: peaaken avas vaikselt puhastaja. Kaks põhjust ja parandused:

- **DWG teisendus lükati tagasi netDxf-i pärast.** ACadSharp luges ja kirjutas joonise korrektselt (kõik teated kahjutud), kuid tiitelploki logo 31 SPLINE-i plokis `Stamp` ajasid netDxf-i lugeja kokku (`ReadSpline`) ja „sõltumatu netDxf mudeliruumi kontroll“ lükkas kogu DWG tagasi. Eraldaja ei vaja netDxf-i (oma tekstilugeja), seega on see kontroll nüüd **logiteade**, mitte otsustaja (`NativeDwgConversion`). ACadSharp-i taaslugemise struktuurikontroll jääb. Kahjutute teadete loend (`DwgNotices`) katab nüüd ka AutoCAD 2018+ mittegraafilised objektid (`ACDBASSOC*`, `ACDB_*`, ploki parameetrid, hindamisgraaf jm) ja kõik `ACadSharp.Objects.*` „not implemented“ teated; graafiline tundmatu objekt jääb endiselt ohtlikuks. Kontroll: `NativeDwgRegression` (SPLINE plokis).
- **Tabelirežiim nõudis kogu joonisel üht lõikekihti.** Joonisel olid 19 positsiooni kontuurid kihil `03`, kolm kihil `КОНТУР` ja mõõdunoolte täidetud polüjooned kihil `30_Dim` hääletasid kaasa, seega „Lõikekontuuride kihti ei saanud üheselt tuvastada“. Nüüd leitakse lõikekiht **iga lahtri kohta eraldi**: lahtri suurima suletud kontuuri (väliskontuuri) kiht. Väliskontuuri *sees* olev teise kihi suletud kujund on endiselt viga („Lahtris on suletud kontuurid mitmel kihil …“: augud eraldi kihil ei tohi kaduda), väliskontuurist *väljas* olevad teise kihi kujundid (mõõdunooled, teise vaate geomeetria) ei sega. Hoiatus loetleb kasutatud kihid.
- **Peaaken ütleb põhjuse.** Kui DWG-d ei saa teisendada või joonisel pole silte, näidatakse enne puhastaja avamist teatekast põhjusega (varem ainult logi).

Tulemus: 22 positsiooni kaustadesse `4mm/`, `6mm/`, `10mm/` koos koguste ja veerupäise paksustega. Kliendijoonist repo'sse ei lisatud.

## Versioon 1.6.0: sildita joonis, pilt ja PDF, Pythonita

**Eemaldatud (lihtsustus):** Python-mootor (`CadTools`, `StepTools`, `Setup-CadEngine`), STEP-/IGES-koostud, vana „CAD import ja PDF“ aken (ODA, FreeCAD/SheetMetal lahtivoltimine), puhastaja režiim „Lõikedetail“ ja Calculaatori `DrawingPrep` teek koos mõõtkava/vaadete veergudega puhastajas ning puhastaja PDF-väljund. Neid kirjeldavad vanemad versiooniosad eespool on ajalugu. Joonise ettevalmistus (plokid lahti, SPLINE/ELLIPSE lõikudeks, kaarega polüjoon LINE/ARC-ideks, mõõdud ja täited välja) tehakse nüüd netDxf-iga (`DxfSorter.Core/DxfNormalization.vb`, kontroll `NormalizationRegression`). Jooniste puhastaja jäi; selle failivalik on DXF/DWG. Kontuuride parandaja eemaldati samuti (kasutaja otsus 27.11.2026).

### Sildita joonis, failinime andmed ja iga joonis eraldajasse

**Iga DXF/DWG läheb nüüd detailide eraldajasse.** Varem suunati joonis ilma `PART_NAME`- või positsioonimärgeteta vaikselt puhastajasse. Nüüd on kolm režiimi (`Drawing.Mode`): `PartName`, `PositionTable` ja uus **`Unlabelled`** (sildita).

- **Sildita režiim:** iga suletud väliskontuur koos oma aukudega on detail. Raam või kirjanurk (ristkülik, mille sees on tekste ja teisi kontuure, või vähemalt kaks detaili, millest ühel on augud) jäetakse välja; alla 2 mm kujundid (mõõdunooled) ja lahtised jooned ei ole detailid; kaarega polüjoon on lubatud. Detailid ootavad **kinnitust**: tabelis on Detail, Kogus ja Paksus muudetavad, nupp **Kinnita detailid** kinnitab täidetud read (tühi paksus → kaust `Paksuseta`). Kinnitamata detaili ei salvestata. Topeltklõps real näitab kontuuri; kontuuri saab ka käsitsi valida.
- **Failinimest** loetakse nimi, positsioon, paksus ja kogus: `090926-1_pos1_s4_1tk.dwg` → nimi `090926-1`, paksus 4, kogus 1 (`s4`/`t4`/`4mm`, `3tk`/`3pcs`, `pos7`). Siltidega joonisel on see ainult teabeks.
- **Tabelirežiim leiab lahtri raami ka neljast joonest** (lahti võetud plokid, Explode) — varem „Positsiooni ümber ei leitud tabelilahtri raami“.
- Puhastaja: MULTILEADER, MLEADER, TOLERANCE ja ARC_DIMENSION eemaldatakse valikuga „Eemalda mõõdud ja viitejooned“ (varem keeldus faili).
- DWG, mida sisseehitatud lugeja ei teisenda, annab teatekasti põhjusega (ei ava enam puhastajat).

**Pilt ja PDF → DXF (uus projekt `DxfSorter.Import`, puhas .NET, ilma Pythonita).** „Ava fail…“ võtab vastu ka `*.png;*.jpg;*.bmp;*.gif;*.tif` ja `*.pdf`. Avaneb importaken eelvaatega:

- **Pilt** (nt tehisaru loodud joonis): lävi (Otsu automaatne või liugur), „Joonis: jooned on kontuurid“ (joonekomponentide sisalduvus: paarisarvuline sügavus = detail, paaritu = auk; lahtised kriipsud ja tekst jäetakse ära) või „Täidetud kujund: tume ala on materjal“ (heledad alad sees on augud), silumine (sulgeb katkendid), lihtsustus (Douglas–Peucker), väikseim auk, mõõtkava kontuuride kogulaiuse järgi (eeltäidetud pildi DPI-st). Ring tuntakse ära ja kirjutatakse CIRCLE-ks. Kontuur jookseb piki joone välisserva.
- **Vektor-PDF** (CAD-ist trükitud): teed → LWPOLYLINE/LINE mm-des (Bezier lamendatakse), nelja kaarega suletud tee → CIRCLE, katkendjoon → kiht `Peitjooned`, täidetud õhuke riba → LINE, sõnad → TEXT; leht ja joonise mõõtkava (1:2 → 2) on valitavad.
- **Skaneeritud PDF**: suurim pilt lehel → sama rastritee; mm/piksel tuleb pildi suurusest lehel.
- „Ava eraldajas“ kirjutab DXF-i ettevalmistuskausta ja peaaken avab selle sildita režiimis (nimi/paksus/kogus failinimest, nt `kronstein_s4_2tk.png`).

Kontrollid: `GeometrySourceRegression` (joonis joontena: plaat, ringauk, nelinurkauk, kriips ja tekst välja; täidetud ketas auguga ja mõõtkava; PNG lugeja ja DPI; vektor-PDF: ristkülik, ring, katkendjoon, riba, tekst, mõõtkava 1:2; skaneeritud PDF; DXF eraldajas sildita režiimis), `UnlabelledRegression` (failinimi, üks detail aukudega, raam tekstiga ja leheraam, mitu detaili, nool ja lahtised jooned, kaarega polüjoon, kinnitus ja eksport), `DrawingRouteRegression` ja `CadInputRegression` ootavad sildita režiimi, `PositionRegression` joontest raami.


## Versioon 1.7.0: Painde kontroll

Uus tööriist **Painde kontroll** (peaakna vasakul). Vali **materjal**, **paksus**, **matriits** ja **tempel**, sisesta **äärte mõõdud** (90° painded, nt `50 100 50` = U-profiil) välis- või sisemõõtudena ja detaili laius. Programm annab **pinnalaotuse**, mahaarvamise painde kohta, allika, profiili visandi ja lahtilõike painde joontega. **Salvesta DXF…** kirjutab ristküliku (kiht `0`) ja painde jooned (kiht `BEND`, kollane) millimeetrites; olemasolevat faili üle ei kirjutata.

- **Andmed:** programmi sisse on ehitatud ettevõtte Bystronicu eksport (BySoft 7: 13 materjali tabelitega, 30 matriitsi, 17 templit; `DxfSorter.Core/Bending/Bystronic`). Pinnalaotus = välismõõtude summa − Σ `DeltaX` (Bystronicu mahaarvamine välismõõtudest). Tabeli väärtused on samad, mida operaatorid käsitsi joonistele kirjutasid (nt DC01 3 mm V16 4,85; S355MC 6 mm V32 r3 10,21; 1.4401 5 mm V32 r1 9,28).
- **Eelistus:** operaatori kinnitatud sama detail → kinnitatud tulemuste mediaan (sama materjal, paksus, V, templi raadius) → tabel täpselt → tabel lähima templi raadiusega → paksuse järgi interpoleeritud → valem (DIN 6935, ri ≈ V/6, k = 0,44). Väljaspool tabelit ei ekstrapoleerita; iga mitte-täpse väärtusega on hoiatus. Kontrollitakse ka liiga lühikest äärt (< 0,7·V) ja ebatavalist V-ava.
- **Kinnitused:** **Lisa kinnitatud tulemus…** salvestab pingis sobinud pinnalaotuse faili `%LOCALAPPDATA%\DxfSorter\Painutus\kinnitatud.csv` (semikoolon, avaneb Excelis; **Ava andmekaust**). Edaspidi eelistatakse seda tabelile ja näidatakse erinevust.
- **Uus eksport masinast:** kopeeri `*.bendingmaterialx` (ja soovi korral `*.lowertoolx`, `*.uppertoolx`) kausta `%LOCALAPPDATA%\DxfSorter\Painutus\Bystronic` — programm kasutab neid sisse ehitatud tabelite asemel ilma uue koostamiseta.
- **Teada:** ekspordis on mõlemad masinaprofiilid sama Xpert 320×4100; väikese pingi andmeid veel ei ole. BySoftis on S235JR seotud S355MC tabeliga ning DC01/DX51D/1.4301/AW5754 Bystronicu üldkõveratega; S355MC alla 90° väärtused on vigased ja 1.4301 ≥ 5 mm on kopeeritud S235-st. Praegu ainult 90° painded; nurgad, valtsid, joonistamine ja DXF-profiili lugemine on järgmine etapp (andmed nurkadele 45–160° on tabelites olemas).

Kontroll: `BendRegression` (sisse ehitatud eksport, operaatorite mahaarvamised, välis-/sisemõõdud, lähim tööriist, interpoleerimine, valem, kinnitused, CSV, DXF).

## Versioon 1.8.0: Painde kontroll — ääred ridadena, nurgad, 3D-vaade, By Steel

- **Sisestus ridadena:** iga rida on üks äär (mm) ja sellele järgnev paine: **nurk sirgest** (90 = täisnurk, nagu joonisel „UP 90°“; 1…179°) ja **suund** (Üles/Alla). „Lisa järgmine äär“ lisab rea; mallid L, U, Z ja Kübar. Iga rea juures on kasutatud mahaarvamine ja allikas.
- **3D-vaade** (lohista = pööra, ratas = suum, topeltklõps = algvaade; nupud 3D-vaade/Külgvaade) ja lahtilõige painde joontega (punane = üles, sinine katkend = alla). Valitud rea paine on esile tõstetud. Lisateeke ei ole (GDI+; geomeetria `BendGeometry`).
- **Nurgad:** tabeli rida täpselt selle nurga jaoks; ridade vahel interpoleeritakse k-tegurit (täpsem kui mahaarvamise interpoleerimine: tüüpiline viga 0,02–0,1 mm). Ettevõtte S355MC tabelite teravnurga read on mõõdetud puutujani — need arvutatakse ümber ja antakse hoiatus. Sisemõõdud: iga painde juures + t·tan(β/2).
- **By Steel:** uus materjal = BySofti üldkõver, millega on tehtud enamik ettevõtte painutusprogramme. Tabel on koostatud 3044 painde `LengthReduction` väärtustest ettevõtte `.bpx` programmides (65 tabelit; ainult t, V, raadiused, nurk ja mahaarvamine — detailide nimesid ega mõõte ei ole), seega tulemus = BySoft.
- **Templi raadius:** kui valitud templi raadius on tabeli omast erinev ja loomulikust raadiusest (c·V) suurem, arvutatakse mahaarvamine tabeli k-ga ümber (hoiatusega). Valem (kui tabelit pole) kasutab materjalipere tegureid ja ri = max(c·V, templi raadius).
- **Kontrollid:** lühim äär nurga järgi V/(2·cos(β/2)), tööriista väikseim lubatud nurk (Bystronicu `MinBendAngle`), hinnanguline jõud 1,42·Rm·t²/V võrrelduna tööriista lubatud koormusega.
- **Kinnitused:** `kinnitatud.csv` sai veeru `nurgad` (nt `90|-45`; vanad read = kõik 90°). 90° kinnitused täpsustavad ka teiste nurkade arvutust.
- Järgmine etapp (pole veel tehtud): painutusjärjekorra ja kokkupõrke simulatsioon tööriistade kontuuridega, STEP-faili sisselugemine.

## Versioon 1.9.0: Painde kontroll — STEP, simulatsioon ja pingi kontroll

- **Ava STEP…:** SolidWorksi vm STEP-fail (üks lehtmetallkeha) loetakse puhtas .NET-is. Profiildetail (kõik painded paralleelsed) täidab äärte tabeli ja arvutus käib nagu käsitsi sisestusel; muu detail (painded eri suundades, valtsitud osa) saab üldise lahtilaotuse. Mõlemal juhul kasutatakse samu Bystronicu tabeli mahaarvamisi. **Salvesta STEP-i lahtilaotus DXF…** kirjutab tegeliku kontuuri ja avad kihile `0` ning painde jooned kihile `BEND`.
- **Simulatsioon:** ristlõige Bystronicu templi ja matriitsi tegeliku kontuuriga, tala, laud ja tagapiire; sammude esitus; programm otsib kokkupõrgeteta painutusjärjekorra vähima pööramiste arvuga. Kui järjekorda ei ole, on põhjus kirjas ja pilt näitab kokkupõrget.
- **Pingi kontroll (punane märk):** 320 t, 4100 mm, tööriista lubatud koormus (t/m) ja väikseim nurk Bystronicu andmetest. Puuduvate tonnide arv ja vajalik V-ava on tekstis.
- **Piirid:** simulatsioon on 2D (sarvi, väljalõikeid, tööriista segmente ei arvesta), kuni 10 painet; tala ja laua laius 100 mm on oletus. STEP: vahetult kõrvuti painded ilma sirge osata ja koonus-/splain-pinnaga kestad annavad vea; üles/alla võib olla BySoftiga peegelpildis; valtsitud osa laotatakse k-teguriga 0,45 ja vajab proovitükki; lahtilaotuse isekattuvust ei kontrollita.

Kontroll: `StepRegression`, `BendSimulationRegression`, `BendRegression`.

## Versioon 1.9.1: Painde kontroll — kokkuvõte pildi all, valtsitud osa sammudena, pliiats

- **Kokkuvõte vaadete all** (alati nähtav): tööriistad ja materjal, suurelt **PL = … mm**, pingi otsus (roheline/punane) ja painded. STEP-i üldise lahtilaotuse korral peidetakse käsitsi sisestuse tabel.
- **Valtsitud osa (suur raadius) STEP-ist:** jagatakse väikesteks painutussammudeks ja ääred lähevad tabelisse automaatselt, ka siis, kui kaar ulatub detaili servani. **Valtsimise sammud** on muudetav (vaikimisi nii, et hulknurk ei eemaldu kaarest üle 0,3 mm); pinnalaotus arvutatakse tabeli mahaarvamisega iga sammu kohta. Simulatsiooni sammudeks jagatud detailile ei tehta.
- **✎ Joonista:** profiili külgvaate visandamine hiirega (klõps = nurk, suund haardub 15° ja pikkus 5 mm külge, Shift = vaba, paremklõps = samm tagasi). **Valmis → tabelisse** teeb visandist ääred (nurk 5° täpsusega, suund üles/alla); täpsed mõõdud kirjutatakse tabelis.

Kontroll: `StepRegression` (sammud, vaba servaga kaar kasutaja failidel käsitsi võrreldud), `BendRegression` (visand).

## Versioon 1.10.0: Painde kontroll — uus paigutus, kontrolli olek ja üks eksport (ülesanne #5, 1. etapp)

- **Vasak paneel kolmes plokis:** *1. Detail* (sisend: Ava STEP / Sisesta mõõdud / Joonista; nähtavad on ainult valitud sisendi väljad, mallid on mõõtude sisestuse juures), *2. Seadistus* (materjal, paksus, matriits, tempel, painde pikkus), *3. Painded* (tabel, ridade lisamine, arvutuse üksikasjad ja hoiatused).
- **Eelvaade on suurim osa aknast:** vaated 3D, Külgvaade, Lahtilaotus ja Simulatsioon; „Mahuta vaatesse“; 3D ja lahtilaotus kõrvuti (kitsas aknas üks vaade korraga).
- **Alumine riba on alati nähtav:** olek ikooni, teksti ja värviga — *Sisend puudub*, *Arvutan*, *Kontroll läbitud* (või *Kontroll läbitud, simulatsioonita* koos põhjusega), *Painutus blokeeritud* koos esimese põhjusega —, suurelt PL, tööriistad ja ekspordinupp.
- **Üks nupp „Salvesta DXF…“:** kui on nii STEP-i tegelik kontuur kui ka mõõtudest tuletatud ristkülik, küsitakse eelvaatega, kumb salvestada. Pärast salvestamist on näha sihtkoht ja nupp „Ava kaust“.
- **Menüü Abi:** andmekaust ja logid.

Kontroll: `BendRegression` (oleku otsus `BendStatus`). Ülesande #5 ülejäänud punktid (klaviatuur ja Excelist kleepimine, valiku sidumine vaadete vahel, tööriistapaaride soovitus, paindeprotokoll, avaleht, skaleeringu suitsutest) on tegemata.

## Versioon 1.10.1: Painde kontroll — tabel kohe detaili all, parandatud paigutus ja vale kokkupõrke teade

- **Järjekord vasakul:** 1. Detail → 2. Painded (tabel kohe sisendi all) → 3. Seadistus → Arvutuse üksikasjad. Tabel on täpselt ridade kõrgune (3–10 rida), päised on ühel real, sisendinupud mahuvad ära.
- **Simulatsioon:** ülepainutust ei simuleerita teravamaks, kui templi nurk lubab. Enne andis 85° tempel (nt P02R-175) väikese V-ga iga 90° painde kohta vale teate „põrkab templiga 93° juures“.
- Simulatsiooni põhjust ei korrata alumisel ribal kaks korda.
- **Üksikasjad ja hoiatused on vaikimisi peidus** (plokk 4): nupp „Näita üksikasju ▾“ avab need; nupul on keeldude (✖) ja hoiatuste (⚠) arv.
- **Matriits ja tempel valitakse mõistlikult:** paksuse muutumisel (ka STEP-i avamisel) jääb eelmine matriits ainult siis, kui see uue paksusega sobib; muidu valitakse tabelis olev või V ≈ 8 × paksus. Valtsimistööriist R900 ei ole enam vaikimisi tempel.

## Versioon 1.11.0: Painde kontroll — joonise (DXF/DWG) profiil, ülesande #5 ülejäänud punktid

- **Ava joonis…** (DXF/DWG): programm otsib jooniselt külgvaate, kus leht on joonistatud kahe paralleelse joonena ja painded sise- ja väliskaarena, ning paneb ääred (välismõõdud), nurgad, suunad ja paksuse tabelisse. Pinnalaotus tuleb samast Bystronicu tabelist. Peegelvaade loetakse samaks profiiliks; teiste vaadete ümardatud nurgad jäetakse kõrvale. Painde pikkust jooniselt ei loeta. Piirid: terava (raadiuseta) nurgaga profiil ja plokkide sees olev joonis jäävad tuvastamata.
- **Tabel:** vigane lahter saab punaka tausta ja veaikooni koos juhisega; Enter viimasel real lisab ääre; Ctrl+V kleebib Excelist terve tabeli (äär, nurk, suund; koma või punkt).
- **Valiku sidumine:** klõps 3D-mudelil või lahtilaotuse paindejoonel valib sama rea tabelis; simulatsioonis takistatud paine on märgitud ka 3D-vaates ja lahtilaotusel.
- **Soovita tööriistad…:** matriitsi ja templi paarid, mida pink (320 t, 4100 mm) ja Bystronicu tööriistaandmed lubavad, koos jõu ja piirväärtusega.
- **Protokoll:** vaade painde kaupa (nurk, mahaarvamine, tabeli väärtus, allikas, jõud, lubatud); „Kopeeri protokoll“ kleepub Excelisse.
- **Muudatuste kaitse ja mälu:** enne käsitsi sisestatud tabeli asendamist või akna sulgemist küsitakse; akna asukoht, suurus, vaate valikud ja viimane töökaust jäävad meelde (`%LOCALAPPDATA%\DxfSorter\painde-aken.txt`).
- **Avaleht:** kolm tööülesannet (Eralda detailid, Puhasta joonis, Kontrolli painet), igaühe all avatav fail ja tulemus. Nuppudel on fookuse raam klaviatuuriga liikumiseks.
- **Kontrollid:** `BendRegression` (lahtri kontroll, kleepimine, protokoll, soovitus, akna seaded, joonise profiil, klõpsu rida), `StepRegression` (vaade = DXF avaga ja valtsitud näitel), Windowsi töövoos uus samm `--bend-smoke-test` (100/125/150 % tekstisuurus).

Tegemata ülesandest #5: kaldservaga sünteetiline STEP-näide; simulatsiooni tagapiirde vahemiku ja pingi tegelike mõõtude võrdlus (vajab mõõte pingilt).

## Versioon 1.12.0: Painde kontroll — tundmatu äär x kogupikkusest

- **Tundmatu äär:** tabelis võib ühe ääre pikkuseks kirjutada `x`; ilmub väli **Kogupikkus (mm)** = painutatud detaili välisgabariit mõõdetuna piki seda äärt. Programm arvutab x-i (sama ristlõige, mida näitab 3D-vaade) ja näitab seda PL kõrval. Kui kogupikkus on väiksem kui ülejäänud detail või x-äär ei ulatu detaili servani, öeldakse see välja.
- **Kontrollid (ülesanne #5):** kaldservaga sünteetiline STEP-plaat (`StepRegression.SlantedEdge`, vaade = DXF); akna suitsutest katab nüüd ka üldise STEP-lahtilaotuse ja tundmatu ääre.
- Parandus 1.11.0-le: koostamisviga BC30455 protokolli täitmisel.

## Versioon 1.12.1: Painde kontroll — kaldääre mõõt sirgelt

- Tabelis on veerg **Sirgelt**: linnuke tähendab, et selle rea mõõt on joonisel antud sirgelt (projektsioon järgmise ääre suunas; viimasel real eelmise ääre suunas), mitte piki kaldäärt. Programm arvutab tegeliku pikkuse = mõõt / cos(nurk) ja näitab seda tulemuse real, üksikasjades ja linnukese kohtspikris. Näide: 20 sirgelt 45° all → 28,28 mm; aste 130 + 20 sirgelt = 150.
- Kehtib kuni 85° nurgani; arvestus käib samal teravate nurkadeni murdjoonel nagu välismõõdud.

## Versioon 1.12.2: Painde kontroll — arvutatud pikkus lahtris sulgudes

- Sirgelt mõõdetud ja x-ga rea lahtris on arvutatud pikkus sulgudes sisestatud väärtuse järel, nt `20 (23,09)` või `x (134,18)`. Muutmise ajal on lahtris ainult sisestatud väärtus.
- Tabeli päised on lühemad (Sirge, Nurk, Maha), et need 7 veeruga ära mahuksid; täisnimi on päise kohtspikris.

## Kontroll: Painde kontroll vs BySofti päris painded; templid P05SR-155 ja P07SR-155

- Templid **P05SR-155** (r1, 100 t/m) ja **P07SR-155** (r3, 160 t/m) on lisatud programmi tööriistade hulka (`Bending/Bystronic/Punches`). Andmed on BySofti 2019. aasta varukoopiast (`BySoft7\System\UpperTools`), sest praeguses BySofti tööriistade kaustas neid nimesid ei ole. BySoftis on P05SR-155 sama tööriist (sama Guid) mis praegune P05SR-175, mis 2025 nimetati ümber ja mille kõrgus muudeti 175 peale. P07SR-155 painded on detailides kuni 2025. Kontrolli Jüriga, kas need templid on töökojas veel olemas; kui ei, võib failid eemaldada.

- `DxfSorter.Checks/BySoftDeductionRegression.vb` võrdleb programmi mahaarvamist BySoft 7 detailide (`Parts\*.box`) tööriistaga painetega: 5 774 painet, 1 228 erinevat rida failis `DxfSorter.Checks/Data/bysoft_mahaarvamised.csv` (materjal, pere, t, matriits, tempel, BySofti sisenurk, BySofti mahaarvamine, arv). Detailide, klientide ega jooniste nimesid failis ei ole. Teravnurga painde (sisenurk < 90°) mahaarvamise salvestab BySoft välismõõdust puutujani, programm arvutab virtuaalse teravnurgani. Seepärast teisendab kontroll BySofti väärtuse enne võrdlust: + 2(ri + t)(tan(β/2) − 1). Aruande (`--bysoft-report`) veerg `vordlus` on see teisendatud väärtus.
- Iga rea jaoks arvutab `BendCalculator.Calculate` sama materjali, paksuse, matriitsi, templi ja nurgaga (kinnitusteta) ühe painde. Paindenurk = 180 − BySofti sisenurk. Tööriist leitakse nime järgi, BySofti kataloogikoodiga variant (`V16-85 - BY20132`) nime järgi enne ` - `. Materjal või tööriist, mida programmis ei ole, jääb võrdlusest välja (207 painet; enne kahe templi lisamist 579).
- Mõõdetud keskmine |viga| mm painde kohta (02.12.2026): tabel 0,27 (2 016 painet), tabel lähima tööriistaga 0,38 (583; siia kuulub ka sama templi raadiusega, kuid teise matriitsi õlaraadiusega tabel), interpoleeritud 0,04 (128), 90° reast mudel teistele nurkadele 0,23 (1 975), valem 0,27 (865). Kontroll kukub, kui mõne allika viga kasvab üle selle taseme või võrreldavaid painded jääb vähemaks. Kui tabel või valem paraneb, langeta tase failis `BySoftDeductionRegression.vb`.
- Ka „tabel“ ei ole 0: ainult 69 painet 1 956-st 90° tabelipaindest langeb BySofti detailiga täpselt kokku. Detailis salvestatud mahaarvamine on detaili tegemise aja tabel või käsitsi muudetud väärtus (nt DD11 8 mm V50: detailides 14,00, tabelis 14,77).
- Käivitamine: kontroll jookseb `DxfSorter.Checks` vaikimisi jooksus; eraldi `dotnet run --project DxfSorter.Checks -c Release -- --bysoft-checks`. Rea kaupa tulemus analüüsiks: `-- --bysoft-report C:\kontroll\bysoft_vs_programm.csv`.

## Versioon 1.12.14: Painde kontroll loeb lahtilaotuse joonise ja annab lõike-DXF-i

- **Ava joonis… (DXF/DWG) loeb ka paindejoonteta lahtilaotust.** Seni ootas programm kas Bystronicu pinnalaotust (rohelised paindejooned) või külgvaadet. CAD-i lehtmetalli laotuse eksport (nt SolidWorksi „flat pattern“) on ainult lõikekontuur ja avad — nüüd loeb programm sellest kontuuri, väikseima ümbritseva ristküliku mõõdu (laotuse pikkus × paindepikkus), avade läbimõõdud ja asukohad ning sisemised väljalõiked.
- **Splainid saavad kaarteks.** Laotuse nurgad eksporditakse sageli splainina. Programm sobitab splainile ringi (`FlatBlank.TryFitArc`) ja kirjutab selle kaarena; kui ring ei sobi, jääb murdjoon. Mõõt loetakse kaare pealt, mitte murdjoone nurkadest, seepärast langeb tulemus joonise mõõduga kokku ka siis, kui nurgad on ümarad.
- **Joonise tekstist loetakse andmed.** Sama nimega PDF-i kõrvalt ja joonise enda tekstidest (TEXT, MTEXT, mõõdud, juhtjooned) loeb `DrawingFacts` paksuse (`t=5`, tükiloendi rida `PL, 5 x 500 x 120`), laotuse mõõdu, materjali tähise, raadiused (`R8`), nurgad (`92°`), avade läbimõõdud (`⌀11`, `11 THRU`) ja mõõtkava (`1:2`). Need täidavad materjali, paksuse ja tööriistad: **väikseim joonisel olev siseraadius valib matriitsi ja templi**, mitu raadiust on eraldi välja öeldud.
- **Kontroll joonise vastu.** Kui joonisel on laotuse mõõt kirjas, võrdleb programm seda kontuurist mõõdetud mõõduga ja ütleb vahe välja. Nii on kohe näha, kas DXF on sama detaili laotus.
- **Joonisleht ei lähe laotuseks.** Kui väliskontuur on paberi raam (A4…A0), ütleb programm selle välja ja proovib faili külgvaatena. Tüüpiline DWG-joonis (A3 leht nurgatempliga) käitub nii.
- **Lõike-DXF**: nupp **Salvesta DXF…** küsib jooniselt loetud laotuse juures, kas salvestada joonise enda lõikekontuur (kaared kaarena, avad ringidena, mm, AutoCAD 2000) või mõõtudest arvutatud ristkülik. Olemasolevat faili üle ei kirjutata.
- **Paindeid failis ei ole**: paindejoonteta laotusest ei saa teada, kus painded on. Ääremõõdud ja nurgad sisestab kasutaja tabelisse nagu seni; mahaarvamised ja pingi kontroll käivad edasi sama arvutusega.
- **Vale külgvaade ei lähe läbi.** Kui jooniselt leitud külgvaate paksus ei klapi joonisel kirjas oleva paksusega (ei 1:1 ega mõõtkava järgi), ütleb programm selle välja ja ei pane neid numbreid tabelisse. Enne juhtus, et A3 joonislehelt „leiti“ 0,8 mm leht, kui tegelik detail on 8 mm.
- Kontroll: `FlatBlankRegression` (sünteetiline laotus 300 × 100 mm, kus üks nurk on splain ja kaks ava; lõike-DXF-i kirjutamine ja uuesti lugemine; A3 raami äratundmine; joonise teksti lugemine).
## Versioon 1.12.13 · Lehemeistri uus vaade

- Lehemeistri töörežiimid ja Lehemeistri märk on tumedas päises. Eraldaja kuvab detailide arvu ja juhise, kui ühtegi joonist pole avatud.
- **Help** avab kasutusabi, näitab programmi autorit Jüri Vahterit ja võimaldab meiliprogrammis koostada muudatusettepaneku. Sama akna avab klahv **F1**.
- Painutuse tööriistariba ja alumine kokkuvõte jätavad rohkem ruumi 3D-vaatele ning laotusele. PL, kontrolli olek ja selle põhjus on eri ridadel. **Kontrolli** ja **Salvesta DXF** on kõrvuti.
- **Kontroll osaline** tähendab, et mõni pingi piir või kokkupõrge vajab veel kontrollimist. See kehtib ka siis, kui simulatsioon leiab järjekorra templi kontuuriga, mille raadius erineb valitud templi andmetest. **Rakenda soovitatud paar** vahetab matriitsi ja templi ning arvutab tulemuse uuesti.
- **Karp → Simulatsioon** näitab mõlema suuna painutusjärjekorda ja takistuse korral kaadrit templi, matriitsi ning talaga. Karbimallis võib juba painutatud ristuv külg teiste painete tegemise blokeerida, kui see jõuab ülemise tala teljele. Imporditud karbi nurgavabastused ja tööriistasegmendid vajavad pingi kontrolli.
- **Salvesta DXF…** ja **DXF + Pink…** lasevad määrata faili nime ja asukoha. Pingi programm saab sama nime laiendiga `.bpx`. **Puhasta** vabastab vaate uue detaili jaoks ja jätab valitud materjali, pingi ning tööriistad alles. Järgmised salvestused pakuvad viimast edukalt kasutatud salvestuskausta ka pärast programmi taaskäivitamist. Joonise avamise kaust ei muuda salvestuskausta.

## Versioon 1.12.12: Tööülesanded akna päises

- Kolm tööülesannet (**Eralda detailid**, **Jooniste puhastaja**, **Painutus**) ei ole enam vasakus veerus, vaid akna **päises** kõrvuti, koos nimega „CAD töölaud“ ja nupuga **Ava logid**. Töövaade saab kogu ülejäänud akna laiuse.
- Aktiivne vaade on päises sinine, nii et alati on näha, kus ollakse. Nuppude „Ava: … Saad: …“ selgitused on nüüd kohtspikris ja aktiivse vaate oma on vaate päises.
- Painde kontroll põhiakna sees ei kuva enam oma olekuriba: akna all on üks riba (autor, probleemide teated, arendusraport, logid), mitte kaks.
- Kontroll: `--bend-smoke-test` kontrollib, et päise nupud mahuvad ka 125/150/200 % kirjaga ja et painde kontrolli olekuriba on põhiakna sees peidus.

## Versioon 1.12.11: Painutus avaneb programmi oma aknas

- **Painutus** ei ava enam eraldi akent: painde kontroll avaneb põhiakna sees, CAD-töölaua kõrval oleval alal. Kahe akna vahel ei pea enam hüppama.
- **← Tagasi** on painde kontrolli menüüribal kogu aeg nähtaval (ka all nupuna „← Tagasi“ endise „Sulge“ asemel ja kitsas aknas menüü all). Sama teeb **Esc**. Vasakult saab tagasi ka nupuga **Eralda detailid**.
- Tagasi minnes jäävad sisestatud mõõdud, tööriistad ja vaade alles: **Painutus** toob sama töö tagasi. Salvestamata mõõtude korral küsitakse enne tagasiminekut ja programmi sulgemist üle.
- Akna pealkiri näitab, kus ollakse („CAD töölaud 1.12.11 — Painde kontroll“), ja vaate avamisel suurendatakse väike aken ekraani piires nii, et painde kontroll ära mahub.
- Kontroll: `--bend-smoke-test` kontrollib ka seda, et painde kontroll on põhiakna sees (`TopLevel = False`) ja „← Tagasi“ annab põhiaknale teada.

## Versioon 1.12.10: Painde kontroll — käsitsi lisatud read on näha ja eemaldatavad

- **Hoiatus**: kui mahaarvamine tuleb pingi tabeli käsitsi lisatud või käsitsi muudetud reast, ütleb tulemus selle välja ja näitab, mida tabel ilma selle reata annaks („Mahaarvamine 19,5 mm tuleb käsitsi lisatud pingi tabeli reast …; tabel annaks 10,5 mm"). Selline rida käib arvutuses kõigest muust üle, ka kinnitatud mõõtudest, seepärast ei tohi ta jääda märkamatuks.
- **Painutuse seaded → Pingi paindetabel**: uus veerg **Allikas** näitab iga rea kohta `käsitsi`, `mõõdetud` või `BySofti lähterida`; uus nupp **Taasta algsed read** asendab valitud pingi tabeli sisse ehitatud ridadega (käsitsi lisatud, käsitsi muudetud ja BySoftist kopeeritud read kaovad). Muudatus läheb kettale alles salvestamisel ja eelmisest seisust jääb varukoopia.
- Arvutus ise ei muutu: mahaarvamiste allikate järjekord ja väärtused on samad mis 1.12.9-s (BySofti 5774 päris painde kontroll annab sama tulemuse).
- Kontrollid: `BendRegression.Xpert320Measured` — käsitsi lisatud rida hoiatab ja näitab tabeli väärtust, sisse ehitatud rida ei hoiata, „Taasta algsed read" eemaldab käsitsi lisatud ja BySoftist kopeeritud read.

## Versioon 1.12.9: Painde kontroll — Xpert 150 pingi tabel ka muudel nurkadel

- Pingivalikul **Xpert 150** tuleb ka muu kui 90° painde mahaarvamine pingi enda tabelist (BOS `database_bey`), kui seal on sama materjali, paksuse, V, matriitsi õlaraadiuse, templi raadiuse **ja nurgaga** rida. Allikas on „Pingi paindetabel“, detailis pink, võti ja nurk.
- Uus manustatud fail `DxfSorter.Core/Bending/Press/xpert150_nurgad.csv`: **934 rida** (107 erinevad BySofti reast, 827 BySoft ei anna; 190 teravnurka). Veerg `nurk` on programmi paindenurk β (90 = täisnurk); BOS-i ja BySofti sisenurk = 180 − β. 90° read jäävad faili `xpert150_90.csv` (77 rida, muutmata).
- **Teravnurk** (β > 90°): BOS ja kõik BySofti tabelid peale S355MC annavad mahaarvamise virtuaalse teravnurgani, nagu programm. BySofti S355MC fail annab puutujani; võrdluseks on see teisendatud teravnurgani (+ 2(ri + t)(tan(β/2) − 1)), nagu programm Xpert 320-l juba teeb.
- Mida ei võetud: BOS-i read, mis on BySoftiga samad (6 187), ja BOS-i read, mida ei saa usaldada (360): võtmed, kus teravnurga read ei kasva teravama nurga poole (nt S355MC 5 mm V32), nürinurga read ei kahane, või rida erineb võtme enda 90°/120° mudelist (DeltaX = 2(ri + t)·tan(β/2) − β(ri + k·t)) üle 1,0 mm (teravnurk) / 0,5 mm (nürinurk). BySofti nurgata võtme rida lisati ainult siis, kui BOS erineb sellest, mida programm BySofti ridade vahelt täna arvutab, vähemalt 0,05 mm.
- Kontroll mõõtmiste vastu: Xpert 320 pingiproovid (`kinnitatud_xpert320.csv`, 15 rida) on kõik 90°. Kuuel võtmel on BOS-i rida olemas; neljal on BOS = mõõdetud, sh kolm võtit, kus BySoft erineb (4,97 / 6,80 / 14,77). 5 mm V32 võtmetel on mõlemad tabelid mõõdetust 0,7–1,1 mm suuremad. Muu nurga mõõtmisi ei ole, seega nurgaread on kontrollitud ainult järjekindluse ja BySofti vastu. Üks S355MC teravnurga proovipainutus kinnitaks need.
- **Kui arvutis on juba salvestatud `painutus_pingid.json`** (seal on Xpert 150 tabelis ainult 90° read), lisatakse sisse ehitatud nurgaread lugemisel juurde. Olemasolevaid ega käsitsi muudetud ridu ei muudeta. Kustutatud nurgarida ilmub uuesti; selle ülekirjutamiseks muuda rida, ära kustuta.
- Kinnitused on endiselt eespool: muu nurga juures kantakse 90° kinnitus k-teguri kaudu üle ja pingi tabel jääb võrdlusväärtuseks.
- Kontrollid: `BendRegression.Xpert150Angles` (iga nurgarida Xpert 150-l pingi tabelist, Xpert 320-l mitte; vana seadistuse täiendamine; mõõdetud 90° proovid), BySofti regressiooni Xpert 150 osas tuleb pingi tabelist 178 painet (4 rida). Generaator: analüüsikausta `xpert150_nurgad_pr.py`.

## Versioon 1.12.8: Painde kontroll — Xpert 150 tööpikkus 3100 mm

- Xpert 150 vaikeprofiil on nüüd **150 t × 3100 mm**. Allikas on pingi arvuti `Misc/Tables/MachineDataSet.xml` (Tonnage 150, MachineWidth 3100). Varem oli tööpikkus seadistamata ja pingi kontroll jäi alati osaliseks („tööpikkus teadmata“).
- Nüüd kontrollitakse ka Xpert 150-l painde pikkust. Üle 3100 mm on keeld nagu Xpert 320-l üle 4100 mm. Protokolli veerg „pingi kontroll“ on „jah“, kui jõud ja pikkus on kontrollitud.
- Painde kontrolli üldolek jääb Xpert 150-l endiselt „Kontroll osaline“, sest selle pingi simulatsioonimudelit (tala, laud, Y-käik, kurgu sügavus) ei ole.
- **Kui arvutis on juba salvestatud `painutus_pingid.json`**, jääb sealne Xpert 150 tööpikkus tühjaks. Sisesta „Pingi seadistused“ aknas tööpikkuseks 3100 või kustuta fail, et vaikeväärtused taastuksid.
- `pink_max` reegel saab pingi tööpikkust ainult vähendada, mitte suurendada. Seda reeglit pole muudetud, kontrolli test kasutab nüüd 3000 mm.
- Pingi arvutist on teada ka tagapiirde ulatus: X 3…600, R −85…195, Z1 440…2410, Z2 570…2540 mm. See on kirjas `PressBrakeMachine` kommentaaris, kuid seda ei kasutata, sest Xpert 150 simulatsiooni ei ole.

## Versioon 1.12.7: Painde kontroll — Xpert 150 pingi enda 90° tabel

- Pingivalikul **Xpert 150** kasutab Painde kontroll 90° painde mahaarvamiseks pingi enda tabelit (Xpert 150 BOS-i painutusandmebaas `database_bey`), kui seal on täpselt sama materjali, paksuse, V, matriitsi õlaraadiuse ja templi raadiusega rida. Allikas on tabelis ja protokollis **„Xpert 150 pingi tabel“**; detailis on näha ka BySofti väärtus.
- Fail `DxfSorter.Core/Bending/Press/xpert150_90.csv` (manustatud, `Bending/PressTable.vb`) sisaldab ainult 77 rida: 25 rida, mis erinevad BySofti tabelist (S355MC 12, AW5754 12, DD11 1), ja 52 rida, mida BySoftis ei ole (AW5754 44, S355MC 6, DC01 2). Ülejäänud 600 ühist 90° rida on pingis ja BySoftis samad (vahe alla 0,005 mm), nii et need jäävad BySofti tabelisse ja allikas „Bystronicu tabel“ on nende puhul õige.
- S355MC: pingi tabel langeb kokku Xpert 320 pingiproovidega seal, kus BySoft erineb: 3 mm V16 r2/r1 **4,97** (BySoft 5,33), 4 mm V24 r3/r3 **6,80** (7,11), 8 mm V50 r5/r3 **14,77** (13,81).
- Kinnitused on endiselt eespool: sama detaili kinnitus ja kinnituste mediaan (`kinnitatud.csv`) ning töökoja U-profiili reegel (`PL_U90_kinnitus`). Pingi tabelit näidatakse siis võrdlusväärtusena.
- Pingi tabelis on ainult 90° read. Muu nurga jaoks jääb BySofti nurgatabel; 90° alus (k-tegur) tuleb pingi reast. Xpert 320 ja pingita valik töötavad nagu enne.
- Välja jäävad pingi materjalid, mida programmis ei ole (St verzinkt, ALU35/50, S400–S500MC) ja S460MC, sest Domex 460 on BySoftis ainult üldkõver ilma tabelita.
- Kontroll: `BendRegression.Xpert150PressTable` (150 → 4,97, 320 → 5,33, kõik 25 erinevat ja 52 puuduvat rida, kinnitus pingi tabelist eespool).

## Versioon 1.12.6: Painde kontroll — töökoja tööriistavalik ja painutajate reeglid failis

- **Tööriistapaaride soovitus** (ja siseraadiuse järgi valik) järjestab nüüd kõigepealt töökoja tegeliku valiku järgi: programmi sees on tabel (materjalipere, paksus) → matriits, tempel, osakaal, mis on koostatud BySofti detailide tööriistaga painetest (5 969 painet, ainult koondarvud). Soovituse märkuses on näha näiteks „töökojas 65 % (paar 57 %)“. Näide: 3 mm terasel pakub programm esimesena V16-85 (varem V24, reegel 8 × t).
- Paksusel, mille kohta statistikat pole, jääb reegel alles: V lähim 8 × t, alates 3 mm aga 6 × t (töökojas on paksematel lehtedel V ≈ 5–6,5 × t).
- **Painutajate reeglid** (Painutus INFO) on failis `painutus_reeglid.csv`, mitte koodis: min / optimaalne / max V paksuse järgi, lühima ääre min välismõõt, keelatud ja kahtlased tööriistapaarid, PL-parandused (P04-250) ja Xpert 320 piirid (poolitamine 3700 / 400 mm, max pikkus 4100, piirajate ulatus 1000 mm).
  - Programmi sees on vaikimisi fail (`DxfSorter.Core/Bending/Rules/painutus_reeglid.csv`, failis endas on lahtrite selgitus).
  - Painutajate oma fail: `%LOCALAPPDATA%\DxfSorter\Painutus\painutus_reeglid.csv` või ühine fail võrgukaustas — selle tee (fail või kaust) kirjutatakse samasse kausta faili `reeglite_asukoht.txt`. Failis olev reegli tüüp asendab programmi sama tüübi read; tüübid, mida failis pole, tulevad programmist.
  - Vigased read jäetakse vahele ja neist tuleb hoiatus diagnostikalogisse; puuduv ühine fail → programmi reeglid + hoiatus.
  - Keelatud paar on keeld (punane märk, soovitus seda ei paku). Ülejäänud on märkused (⚠): V väljaspool vahemikku, liiga lühike äär, kahtlane paar, pingi piirid. PL-parandus näidatakse märkusena, arvutust see ei muuda.
  - Pingi reeglid kehtivad valitud pingil ja siis, kui pinki pole valitud; Xpert 150 valimisel Xpert 320 reegleid ei kontrollita.
  - Tõlgendus, mida tuleb painutajatega kinnitada: poolitamise „sisemõõt“ = suurim kahe painde vaheline sisemõõt (välismõõt − 2t); piirajate „sisesügavus“ = paindejoonest lähema servani.

## Versioon 1.12.5: Painde kontroll — pingi valik ja pingi kinnitused

- Plokis „3. Seadistus“ on valik **Pink** (Xpert 320 / Xpert 150, viimane valik jäetakse meelde). Sama tabeli ja tööriista juures võib tegelik pinnalaotus pingiti erineda. Pingi piirid (jõud, pikkus) on endiselt Xpert 320 omad.
- `kinnitatud.csv`-l on uus viimane veerg `pink`. Uus kinnitus salvestatakse koos valitud pingiga ja kehtib ainult sellele pingile. Vanad read (ilma pingita) kehtivad kõigile pinkidele nagu enne. Vana fail jääb loetavaks.
- Hoiatus: kui valitud templi raadius on tabeli omast suurem ja leht on vähemalt 4 mm, võib mahaarvamine pingis olla mitu mm painde kohta suurem. Xpert 320 proovis andis P12R05 6–8 mm S355-l 2,1–3,4 mm painde kohta rohkem kui P07 R3, lähima templi tabel seda ei näe.
- S235/S235JR valemi tegurid on sobitatud ettevõtte S235 tabelite 90° ridadele: c = 0,11, k = 0,33 (oli 0,17 ja 0,41). Keskmine viga väheneb 0,54 mm-lt 0,35 mm-le painde kohta. Tabeli väärtused 90° juures ei muutu. Muutuvad valemi juhud, teiste nurkade k ja suurema templi ümberarvutus (nt S235 3 mm V32 r8: 7,81 → 8,63).

## Versioon 1.12.4: Painde kontroll — siseraadiuse muutmine valib tööriista

- Plokis „3. Seadistus“ on lahter **Siseraadius**: see näitab arvutatud raadiust; uue väärtuse sisestamisel (Enter või lahtrist lahkumine) pannakse matriits ja tempel kohe ja ilma vaheaknata. Lahtri all on kirjas, mis pandi ja mis raadius tuleb.
- Painde sildil klõpsates saab nurga kõrval eraldi muuta ka **siseraadiust**. Raadiust ei määrata vabalt: selle annavad matriitsi V ja templi raadius. Programm valib soovitud raadiusele lähima matriitsi ja templi (`BendAdvisor.ForRadius`) ning ütleb, mis vahetus ja mis raadius tegelikult tuleb.
- Eelistus: praegune paar jääb, kui raadius juba klapib (±0,05 mm); muidu sama matriits teise templiga, siis tabelis olev paar, siis V lähim 8 × paksusele. V on 5…14 × paksus või tabelis olev; valtsimistööriistu (R900) ei pakuta.
- Raadiustempel peab matriitsi mahtuma: V ≥ 2 × (templi raadius + paksus). See on rusikareegel, mitte Bystronicu andmetest.
- Kõik painded tehakse sama tööriistaga, seega on raadius kõigil painetel sama. Kui täpset raadiust ei saa, näidatakse lähim võimalik.

## Versioon 1.12.3: Painde kontroll — mõõdusildid 3D- ja külgvaates

- Klõps äärel näitab selle välismõõtu, klõps paindel siseraadiust, nurka ja mahaarvamist (nt `R 3 · 90° · −5,30`); teine klõps peidab sildi. Linnuke **Mõõdud peal** näitab kõiki silte korraga. Klõps valib endiselt ka sama rea tabelis.
- Siseraadius on arvutuslik (matriitsi ja templi järgi), sama kõigil painetel.
- **Oletuslik takistus ei ole enam punane keeld:** kui simulatsioon peatub ainult tagapiirde ulatuse (600 mm) või tala/laua laiuse (100 mm) taga, mis on pingilt mõõtmata oletused, on olek „Kontroll läbitud, simulatsioonita“ koos selgitusega. Päris kokkupõrge templi või matriitsiga ja liiga lühike äär jäävad keeluks. (Logidest: selliseid valekeelde oli 30.11 mitu.)
- **Mõõdu muutmine ja lukustamine vaates:** klõps mõõdusildil avab väikese akna. Linnuke „Lukus“ tähendab, et selle mõõdu muutmine kirjutab uue väärtuse tabelisse ja kontuur arvutatakse ümber; lukus mõõt jääb vaates alati nähtavale märkega „(lukus)“. Lukustamata mõõt on ainult vaatamiseks.

### Windowsi rakenduse uuendamine serverist

Esimesel korral kopeeri uuendajat sisaldav Lehemeistri Windowsi pakett igasse arvutisse kohalikku kausta, kuhu kasutaja saab kirjutada. Edaspidi kontrollib programm käivitamisel serverit taustal. Käsitsi kontrollimiseks vali **Help → Kontrolli uuendusi**. Kui serveris on värskem versioon, laaditakse alla ainult puuduvad või muutunud pakifailid. Alles pärast allalaaditud failide räsikontrolli käivitub paigaldus ja programm avatakse uuesti. Võrguühenduse puudumisel saab kohalikku versiooni edasi kasutada. `Logi` kaust, kohalikud seaded ja pakivälised failid jäävad alles.

Avaldamiseks suurenda `DxfSorter.App/DxfSorter.App.vbproj` versiooni ja käivita `Build-Exe.cmd`. Anna saadud Windowsi paketi kaust avaldamisskriptile.

```powershell
.\Publish-SharedUpdate.ps1 -BuildDirectory '.\artifacts\Windows-1.12.15'
```

Skript avaldab paketi vaikimisi `\\192.168.0.6\MONITOR Client Setup\Programmid\Lehemeister\`. Vanemad pakid on serveri `versioonid`-kaustas. Määra serveris kirjutusõigus ainult uuenduste avaldajatele ja teistele töötajatele lugemisõigus. Programm kasutab paketi allikana seda jagatud kausta.

### 3D-simulatsioon ja tööriistade tegelik pikkus

Vali **Painutus → Simulatsioon** ja vaheta **3D tööala**, **3D pink** või **Ristlõige**. Vaated kasutavad sama paindekaadrit. Kollane teade palub operaatoril üle kontrollida serva töövaru, ebaselge tööriistavaru või mudeli oletuse. Punane teade näitab tuvastatud kokkupõrget või konkreetset ületatud piiri, näiteks kui tööriista kogupikkus või pingi jõud ei ole painde jaoks piisav. 3D pingi väliskuju ja paigutus on illustratiivsed. Tööriistajaama otsi, karbi ruumilisi nurgavabastusi ja tööriista sisestamise liikumist tuleb kontrollida pingil.

Xpert 320 pikkuste algandmed on töökoja 11.12.2026 skanni lehekülgedelt 1–5. Andmefail eristab tervete tükkide mõõte ja lõigatud komplekti kogupikkust. Näiteks V32-30 H55 kogupikkus on 1030 mm. Eri kõrgusega V32-30 H60 ning eri raadiusega V16 matriitse ei liidetud. Vastuolulistel ridadel kuvatakse kinnituse vajadus. Teiste pinkide ja kõrgendusega tööriistade andmed saab lisada menüüst **Seaded → Tööriistade pikkused → Ava pikkuste tabel**. Seejärel vali **Laadi pikkused uuesti**.

CSV-s tähendab `515*2+1030` kahte 515 mm ja ühte 1030 mm tervet segmenti. `loigatud_kokku_mm` on lõigatud komplekti kogupikkus, kui üksiktükke pole mõõdetud. `piir=J` lubab teadaolevast kogupikkusest pikema painde blokeerida. `piir=E` annab kontrollihoiatuse. `serva_viide_90_mm` on valikuline töökoja viide 90° painde serva kohta. Teiste nurkade servavaru hinnatakse matriitsi ava, õlaraadiuse ja paindenurga järgi.
