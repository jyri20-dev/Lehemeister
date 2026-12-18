# CADSoftTools (cadsofttools.com) ja jooniste puhastaja – analüüs 18.12.2026

Ülesanne: vaadata cadsofttools.com üle, kas sealt tasub mõni programm alla laadida, ja mida sealse info põhjal puhastajas parandada.
Midagi alla ei laaditud ega paigaldatud; repo koodi ei muudetud.

## 1. Mida CADSoftTools pakub

Ettevõte (Soft Gold) teeb suletud lähtekoodiga DWG/DXF-tarkvara ja arendajateeke. Olulised tooted:

| Toode | Mis see on | Platvorm | Hind / litsents | Proovi |
|---|---|---|---|---|
| [CAD .NET](https://cadsofttools.com/products/cad-net/) 16.2 (06.2026) | .NET teek: DWG/DXF/HPGL/CGM/STL lugemine, DXF/DWG/PDF/SVG eksport, programmiline muutmine, vaade (GDI+/OpenGL), visuaalne redaktor (Enterprise) | NuGet `CAD.NET`, `net8.0-windows` + .NET Framework 2.0/4.0, ainult Windows; ASP.NET serveris lubatud | [alates 765 USD](https://cadsofttools.com/products/cad-net/buy/), hind sõltub väljaandest (Export / Import / Enterprise), arendajate ja lõppkasutajate arvust; täpne hinnakiri ainult päringuga | NuGeti pakett on proovi versioon (9,6 MB), [cadnet.zip](https://cadsofttools.com/downloads/) 40,4 MB |
| [ABViewer](https://cadsofttools.com/products/abviewer/) 16.3 (10.2026) | Windowsi programm: vaatamine, 2D muutmine, kihid/plokid, PDF → DWG, G-kood, failide võrdlus, pakkteisendus | Windows | [Professional / Enterprise](https://cadsofttools.com/products/abviewer/buy/), tellimus (3 kuud / 1 aasta) või eluaegne; Enterprise 1 a ~154 USD, Professional eluaegne ~189 USD (kolmanda osapoole andmed, kontrolli) | 30 päeva tasuta |
| [Web CAD SDK](https://cadsofttools.com/products/web-cad-sdk/) | ASP.NET juhtelement DWG vaatamiseks brauseris, serveripoolne (Windows/Linux) | ASP.NET server | alates 2250 USD | 45 päeva |
| [CAD VCL](https://cadsofttools.com/products/cad-vcl-enterprise/), [CAD DLL](https://cadsofttools.com/products/cad-dll/), [libcad.so](https://cadsofttools.com/products/libcadso/), [CADEditorX/CADViewX](https://cadsofttools.com/products/cadeditorx/) | Delphi, C-DLL, Linuxi teek, ActiveX | – | SDK-d [alates 590 USD](https://cadsofttools.com/products/how-to-choose-dwg-sdk/) | jah |
| [PDF to DWG online](https://cadsofttools.com/pdf-to-dwg-online/), [ShareCAD](https://sharecad.org) | veebiteenused | fail saadetakse nende serverisse | tasuta | – |

Tehnilised märkused:
- DWG versioonid: CAD .NET loeb DWG-d R9 … 2018 (AC1032, CAD .NET 12-st alates). Täpset objektide loetelu (MULTILEADER, ACAD_TABLE, PROXY, ACIS 3D, XREF) avalikul lehel ei ole; ACAD_TABLE tugi on olnud versioonist 6, MULTILEADER-i kohta infot ei leitud. Enne ostu tuleks seda proovida oma joonistel.
- Käsurida: ABViewer Enterprise'is on [käsurida](https://cadsofttools.com/help/en/command_line.htm) (`ABViewer.exe /c dxf dir=… failid`) ja [pakkteisendus](https://cadsofttools.com/help/en/batch_conversion.htm) – see on ainult vormingu teisendus. „Purge“, „explode“, kihi filtrit ega detaili eraldamist käsureal ei ole. Professional-väljaandes käsurida ja pakkteisendust ei ole.
- Eraldi teisendusprogramme (DWG → DXF) enam ei ole, on ainult kolmandate programmide pluginad (CS_DWG.DLL jt, v14).

## 2. Kas see sobib meie ülesehitusega

- **Blazor WebAssembly (veeb/NAS):** ei sobi. CAD .NET on `net8.0-windows` ja joonistab GDI+/OpenGL-iga, brauseris see ei tööta. Web CAD SDK vajab ASP.NET serverit, aga NAS-is on ainult PHP ja arvutus käib meil brauseris; joonised ei tohi serverisse minna. Veebis peab puhastaja jääma ACadSharp-i ja netDxf-i peale.
- **Windowsi EXE:** tehniliselt saaks kasutada, kuid see oleks teine DWG-lugeja ja suletud lähtekoodiga väline mootor. AGENTS.md järgi on see keelatud ilma kasutaja otsuseta (1.6.0 eemaldas ODA/FreeCAD/Pythoni; „Uut DWG-lugejat … ei lisata“). Pealegi annaks see Windowsis ja veebis eri tulemuse, aga reegel on, et veebi tulemus peab olema sama mis Windowsis.
- **Litsents:** iga Lehemeistri paigaldus vajaks litsentsi või royalty-free arendajalitsentsi. Hinda avalikult ei ole (alates 765 USD, tegelikult sõltub kasutajate arvust).
- **Kasutaja kaebus** (SolidWorksi DWG, kõik kihil 0, vaated + raam + lahti võetud mõõdud): ükski CADSoftToolsi toode seda **ei lahenda**. Nende puhastus tähendab kihtide või objektitüüpide eemaldamist, sama mida meie puhastaja juba teeb. „Jäta alles ainult detail“ on sisuline otsus: mis on lõikekontuur, mis on vaade, raam või mõõt. See loogika on meil juba olemas `LaserPrep`-is, kommertsteegis seda ei ole.

## 3. Soovitus

**CAD .NET-i ega teisi arendajateeke mitte alla laadida.** Kaebust need ei lahenda, brauseris ei tööta, rikuksid „üks DWG-lugeja, väline mootor ainult kasutaja otsusega“ reeglit ja maksavad. ACadSharp 3.8.0 loeb AC1032 DWG-d juba praegu (99 + 150 päris joonist avanevad).

**Valikuline:** [ABViewer 16 prooviversioon](https://cadsofttools.com/download/abviewer.zip) (`abviewer.zip`, 64-bit, inglise keeles, 49,9 MB, 30 päeva). Sellest on kasu ainult **võrdluseks**: millise joonise ACadSharp tagasi lükkab või valesti loeb, kas see avaneb teises programmis ja milline see seal välja näeb. Koodi see ei lähe ja vajalik see ei ole. Laadi see alla ainult siis, kui sul on probleemseid DWG-sid, mida tahad teise programmiga võrrelda (nt kas ACAD_PROXY_ENTITY sees oli geomeetria).

## 4. Kuidas puhastaja töötab praegu (lühidalt)

- `DrawingCleaner.Analyze`: valikud tüübi ja kihi järgi (tekst, mõõdud/LEADER, viirutus, duplikaadid, nullpikkus, kihid). Puhastaja eemaldab ainult **objektitüüpe**, geomeetriat ta ei mõista. Vana DXF läheb `LegacyDxfCleaner`-isse, DWG `DwgCleaningInput.Read`-i (ACadSharp, puhastuskoopia, kadude kontroll `DescribeStructure`-iga).
- SolidWorksi DWG-l: TEXT/MTEXT kaovad, aga **lahti võetud mõõdud** (LINE + SOLID-nooled), **raam ja tiitel** (LINE) ning **teised vaated** jäävad alles, sest kõik on kihil 0 ja pidevjoonega. Kihi valik ei aita.
- `LaserPrep.Analyze` (Laserile) teeb juba seda, mida kasutaja ootab. `LaserReader` jätab telje- ja peidetud joonetüübid, SOLID, HATCH ja LEADER kõrvale. `LaserLoops.Build/Nest` ahelda kontuurid, raam ja tiitel saavad `IsContainer`-iks, `LaserTextDimensions.Find` tunneb lahti võetud mõõdud ära (arv paralleelse joone keskel), mõõtkava tuleb mõõtudest, vaated märgitakse eraldi (`vaade (…)`) ja välja kirjutatakse ainult detail (`LaserPrep.Write` → `StepFlatExport`, kirjutatud fail loetakse kontrolliks uuesti).
- NB: 1.6.0-s eemaldati „puhastaja lõikedetaili režiim“ kasutaja otsusega. Allolev punkt 1 toob sama võimaluse tagasi `LaserPrep`-i kaudu, nii et see vajab kasutaja otsust (või jääb ainult suunamiseks Laserile vahelehele).

## 5. Parandused ilma välise teegita (tähtsuse järjekorras)

1. **„Ainult detail“ puhastajas `LaserPrep`-i abil** (lahendab kaebuse otse). Kui `LaserPrep.Analyze` leiab joonisel raami, mitu vaadet või `IsContainer`-kontuuri ja vähemalt ühe detaili, pakub puhastaja: „Joonisel on raam ja N vaadet. Salvesta ainult detail (lõikekontuur + avad)“. Väljund tuleb `LaserPrep.Write`-ist (sama kontrollitud tee, mis Laserile), ka mõõtkava ja olek OK/Kontrolli. Lihtsaim variant (ilma uue režiimita) on hoiatus ja nupp „Ava Laserile vahelehel“. Sama `CleanWork`-is veebis. Vajab kasutaja otsust (1.6.0).
2. **Joonetüübi järgi eemaldamine.** Valik „Eemalda telje-, peidetud ja kriipsjooned“: sama `SkippedLineTypes`/`NonCutLayer` loogika mis `LaserReader.IsCutLineType`-is, ka ByLayer/ByBlock joonetüübi lahendusega. SolidWorks paneb kõik kihile 0, nii et kihi valik ei toimi, aga joonetüüp (`SW_CENTER`, `HIDDEN` jne) eristab need jooned.
3. **Lahti võetud mõõtude äratundmine** (valiku „Mõõdud“ alla). Väikesed SOLID-kolmnurgad / 2D SOLID-id ja suletud väikesed kolmnurga-polüjooned = nooled. Nendega puutuvad lühikesed jooned ja mõõdujoon, mille keskel on arvuline tekst (`LaserTextDimensions.Find`), ning abijooned (vahe detaili servast, risti mõõdujoonega) on mõõdu osa. Tuvastus peab käima **enne** teksti eemaldamist, sest tekst on tunnus. Eemaldatud mõõtude arv läheb aruandesse.
4. **Raami ja tiitli eemaldamine.** Valik „Eemalda joonise raam ja kirjanurk“: suurim ristkülik, mis sisaldab teisi kontuure ja tekste (`LaserLoops` `IsContainer`, `FlatBlank.SheetName` A4…A0 + mõõtkavad), ja selle sees olevad tiitli jooned (tekstide ruudustik raami nurgas).
5. **Kasutamata tabelikirjete puhastus (purge).** Pärast eemaldamist kustutada kasutamata tekstistiilid (SolidWorksi `SLDTEXTSTYLE*`), mõõdustiilid, plokid ja kihid. Need ei muuda geomeetriat, aga CAM-tarkvara näitab neid ja kasutaja peab faili „puhastamata“. netDxf/ACadSharp lubavad kasutamata tabelikirjeid eemaldada; `DescribeStructure` kontroll jääb alles.
6. **Hoiatus, kui tulemus pole detail.** Pärast puhastamist tuleb väljundile teha `LaserLoops.Build` ja hoiatada, kui jäi mitu eraldi välist kontuuri (vaated), raamikujuline ristkülik või lahtised otsad („Puhastatud failis on veel 3 vaadet ja raam – kasuta „Ainult detail“ või Laserile“). Praegu teatab puhastaja edu ka siis, kui tulemus ei sobi lõikamiseks.
7. **Allika viide `LaserCurve`-il.** Kui puhastaja peab algse objekti alles jätma (kiht, värv, ploki struktuur) ja mitte `LaserPrep`-i uuesti joonistatud geomeetriat kasutama, lisa `LaserCurve`-ile algobjekti handle. Siis saab puhastaja jätta alles täpselt need objektid, mis kuuluvad detaili kontuuri või avadesse, ja kõik muu eemaldada.
8. **Regressioonikontroll.** `CleaningRegression`-isse sünteetiline SolidWorksi-laadne leht: kõik kihil 0, raam + tiitel, eest-/pealt-/külgvaade, lahti võetud mõõdud SOLID-nooltega, `SLDTEXTSTYLE`. Oodatav tulemus: ainult detaili kontuur ja avad. Kliendijooniseid repo'sse ei panda.

Punktid 2, 5 ja 6 on väikesed ja ohutud. 1 ja 3 lahendavad kaebuse sisuliselt. 4 on vajalik, kui punkti 1 ei tehta.

## 7. ABVieweri funktsioonid ja Lehemeister (18.12.2026, kasutaja: "ABVieweri funktsioonid kõiki soovin")

Allikas: ABViewer 16 abiinfo sisukord ja tooteleht (programmi ennast ei ole alla laaditud).

| ABVieweri funktsioon | Lehemeistris | Märkus |
|---|---|---|
| STEP-i 3D-vaade (pööra, suumi) | olemas alates 1.13.10 (`StepMesh`) | ka koost, toru ja mitte-leht; ainult vaatamiseks |
| DWG/DXF/PDF avamine ja eelvaade | olemas (eraldaja, puhastaja, Laserile, Painutus) | |
| PDF → DXF | olemas (`DxfSorter.Import`) | |
| Hulgitöötlus (mitu faili korraga) | olemas (puhastaja, Laserile) | |
| Kasutamata kirjete eemaldus (Purge) | olemas (1.13.11, puhastaja valik) | tehtud |
| Kihid: näita/peida, eemalda kihi või joonetüübi järgi | olemas (1.13.11) | tehtud |
| Mõõtmine 2D: kaugus, pindala, kontuuri pikkus | olemas (1.13.11, vaataja + lõikepikkuse veerg) | tehtud |
| Tekstiotsing joonisel | olemas (1.13.11, joonisel ja üle avatud jooniste) | tehtud |
| Failide võrdlus (DWG/DXF) | olemas (1.13.12) | tehtud |
| Mõõtmine 3D: kaugus, serv, pindala | osaliselt (1.13.12: kahe punkti kaugus ja ΔX/ΔY/ΔZ, ristlõike pindala; serva pikkust ja pinna pindala eraldi ei mõõdeta) | tehtud |
| 3D lõige (section) | olemas (1.13.12, tasapind X/Y/Z) | tehtud |
| Salvestus PDF-iks / pildiks, printimine, hulgiprint | olemas (1.13.12; veebis PDF, pilt ja otseprint ainult Windowsis) | tehtud |
| G-kood DXF-ist | puudub | vajab otsust: laser ja pingid saavad programmi oma tarkvarast (BySoft, .bpx) |
| 2D redaktor (joonista, nihuta, trimmi, plokid, mõõdud, viirutus) | puudub | vajab otsust: väga suur töö, AutoCAD-i asendaja |
| IGES, DWF, HPGL, koostude eraldamine | puudub | vajab otsust: 1.6.0 ja 1.9.0 otsused keelavad (IGES-t ega koostude eraldamist ei lisata) |
| LISP, XML API, georeferents, punased märkused | puudub | ei ole lehtmetalli töökoja vajadus |
