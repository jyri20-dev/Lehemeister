# CAD import, puhas PDF ja painutusväljund (1.2.0)

Külgmenüü **CAD import ja PDF** avab ühise teisendamisakna. Samad sisendvormingud saab valida detailide eraldaja, puhastaja ja kontuuride parandaja failivalikust. Töödeldakse teisendatud 2D-DXF-i; algfail säilib. Puhastaja ei kustuta 3D-mudeli auke ega muid konstruktsioonielemente.

| Sisend | Töövoog | Vajalik mootor |
| --- | --- | --- |
| DXF | Puhastamine, eelvaade, duplikaadid, kihid, kontuuride parandus, puhas PDF | DXF paketis; PDF vajab täielikku paketti |
| DWG | Mudeliruumi teisendus DXF-iks ja samad 2D-tööriistad | Sisseehitatud ACadSharp; varuteeks eraldi paigaldatud [ODA File Converter](https://www.opendesign.com/guestfiles/oda_file_converter) |
| Vektor-PDF | Lehe ja ala valik, mõõtkava, joonestatud kontuurid DXF-iks, puhastamine ja puhas PDF | Täielikus paketis pdfplumber, ezdxf, ReportLab |
| STEP / STP | Valitud tasapinnalise pinna väliskontuur ja augud DXF-iks | Täielikus paketis Open CASCADE |
| IGES / IGS | Valitud tasapinnalise pinna kontuur DXF-iks | Täielikus paketis Open CASCADE |
| Painutatud lehtmetalli STEP / IGES | Üks detail, lähtepinna ja ANSI K-teguri valik, lahtivoltimine DXF-iks | Eraldi [FreeCAD](https://www.freecad.org/) ja [SheetMetal](https://github.com/shaise/FreeCAD_SheetMetal) koos NetworkX-iga |

Muud CAD-vormingud ning skannitud PDF-i automaatne kontuuride tuletamine pole selles versioonis toetatud. PDF-i tekstide automaatset detailiinfo/OCR-tuvastust pole lisatud. Detailide eraldaja vajab endiselt joonisel äratuntavaid nimetusi, koguseid ja paksusi; 3D-pinna kontuur ei tekita seda infot automaatselt.

## PDF → lõikefail

1. Vali PDF ja tulemuste kaust, sisesta lehe number.
2. Mõõtkava kordaja **1** tähendab PDF-i füüsilist suurust. 1:10 joonisele sisesta **10**. Kontrolli mõõtu algjooniselt ja märgi mõõtkava kinnitamise linnuke.
3. Vajaduse korral sisesta ala `x1,y1,x2,y2` PDF-punktides (72 punkti = 25,4 mm); algus on lehe vasakus ülanurgas. Väljapoole ala jäävad jooned kärbitakse. Kärpimine võib kontuure avada.
4. Vajuta **Teisenda DXF-iks**. PDF-i tekste, pilte ja üksnes täidetud kujundeid ei lisata; joonestatud vektorkontuurid lisatakse. Katkendlikud jooned on kihil `DASHED`.
5. Ava **Eelvaade ja puhastamine**: vali vajalikud kihid, eemalda mõõdujooned/raamid, kontrolli duplikaate. PDF-i mõõdujooned pole semantilised CAD-mõõdud ja vajavad ala või geomeetria järgi eemaldamist.
6. Soovi korral märgi puhastajas **Salvesta ka puhas PDF (1:1)**. DXF ja PDF salvestatakse samadest puhastatud kontuuridest. Kui DXF-i ühikud puuduvad, peatatakse PDF-i salvestamine, et vältida vale mõõtkava.
7. Kasuta **Kontuuride kontrolli** lahtiste otste tuvastamiseks. Lõikefail vajab enne tootmist eelvaate ja mõõtude kontrolli.

Puhas PDF sisaldab musti vektorkontuure, kohandatud lehesuurust ja 10 mm äärist mõõtkavas 1:1. Printimisel vali **Tegelik suurus / Actual size**. Kuup-Bezier' kõverad lähendatakse sisestatud tolerantsiga (vaikimisi 0,01 mm); PDF-ist ei ole võimalik taastada algseid CAD-kaarobjekte ega disaini tolerantsi. DXF-i PDF-eksport lähendab kaared ainult PDF-is; lähtestatud DXF jääb muutmata.

## DWG

Sisseehitatud ACadSharp 3.8.0 proovib esmalt DWG-d lugeda, säilitades objektid ja plokid. Hoiatused, tundmatud objektid, 3D-kehad, välisviited ja dünaamilised plokid peatavad selle tee. Vajadusel paigalda ODA File Converter ja vali aknas selle `ODAFileConverter.exe`. Programm kopeerib ainult valitud DWG ajutisse kausta ja käivitab teisendaja ACAD2000 DXF-väljundiga. Teisi samas lähtekaustas olevaid faile ei töödelda. Tee säilib `%LocalAppData%/DxfSorter/cad-tools.json` seadistuses. DWG-d ise üle ei kirjutata, väljund on DXF. See pole ODA tarkvara levitus ega DWG toe tagatis kõigile versioonidele ja objektidele.

## STEP / IGES ja lahtivoltimine

Tasapinnalise pinna eksport ei ole kogu koostu siluett ega lehtmetalli lahtivoltimine. Vajuta **Leia tasapinnalised pinnad**, vali pinna number ja pindala järgi sobiv lähtepind; seejärel kontrolli saadud DXF-i eelvaates. Sirged ja ringkaared säilivad; muud servakõverad lähendatakse tolerantsiga sirglõikudeks. STEP/IGES-lugeja annab koordinaadid millimeetrites.

Lahtivoltimiseks paigalda FreeCAD ja SheetMetal tööpink FreeCADi lisade halduris. Vajalik on `SheetMetalNewUnfolder.py`, NetworkX ja FreeCADi Draft/DXF-eksport. Vali aknas `FreeCAD.exe` ning SheetMetal tööpingi kaust. Adapteri API võrdlusalus on SheetMetal commit `a1cf212d8b86b3849e5cc12070226d5d4bded2a3`; teise versiooni API muutumine võib vajada adapteri uuendust. Välist lähtekoodi ei kopeerita rakendusse.

Märgi lahtivoltimise valik **enne** pindade otsimist: FreeCADi pinnanumbrid võivad Open CASCADE'i lugeja omadest erineda. Vali üks konstantse paksusega lehtmetalli detail ja tasapinnaline lähtepind. Kooste eralda kõigepealt STEP-koostude tööriistaga. Sisesta materjalile ja painutusele sobiv **ANSI K-tegur** (0 < K ≤ 0,5) ning kinnita selle kontroll. Vaikimisi 0,4 on sisestamise lähteväärtus, mitte materjali soovitus. Koostud, muutuva paksusega detailid, venitatud pinnad ja kõik painutusvormid ei ole automaatselt lahtivolditavad.

Lõikefail sisaldab väliskontuuri ja auke; painutusjooni ja nende silte ei lisata lõikefaili. Märkimata lisavalik **Salvesta ka eraldi painutusjoonis ja painutuste andmed** loob soovi korral `_painutus.dxf` (`CUT` ja `BEND` kihid) ja `_painutus.json` (jooneasukoht, paksus, K-tegur, SheetMetali märgiga sisenurk ning valitud pinnaraadius). Pinnaraadius ei pruugi olla siseraadius. Painutusandmeid ei kasutata automaatselt pingiprogrammiks ega painutusjärjekorra määramiseks. Aruanne sisaldab mootoriga tuvastatud paksust, painutuste arvu ja K-tegurit. Puhastamine ja kontuuride parandus toimuvad saadud DXF-il. FreeCAD käivitatakse eraldi protsessina; töö katkestatakse, kui see kestab üle 10 minuti.

## Kontrollitud ja kontrollimata

Linuxi backend-testid: vektor-PDF-i mõõtkava, teksti väljajätmine, kõverad ja ala geomeetriline kärpimine; puhas vektor-PDF; STEP/IGES tasapinna eksport; olemasoleva väljundi säilitamine ja puuduvate DXF-ühikute keeld. FreeCAD 1.0 / SheetMetal võrdlusversiooniga kontrolliti ühe 90° painutuse ja ringavaga 2 mm detaili lahtivoltimist: K=0,4 annab 65,969026 mm pikkuse ning ringava säilib.

Windowsi rakendus koostati, kuid selle uut akent, DWG teisendaja käivitamist ja FreeCADi GUI-makro käivitamist ei ole Linuxi keskkonnas lõpuni kontrollitud. Windowsi CI käivitab PDF/STEP/IGES backend-testid täieliku paketi Pythoniga. Vajalik on kasutaja tüüpiliste DWG-, PDF- ja painutatud STEP-failide proovimine.

## DXF-i veateade „toetamata objektid”

Detailide eraldaja ja parandaja tunnevad nüüd failivalikul ära `INSERT`, `SPLINE`, `ELLIPSE`, vanad `POLYLINE`-objektid ja kaarega `LWPOLYLINE`-objektid ning avavad DXF-i ettevalmistusakna. Vali tulemuste kaust ja **Teisenda DXF-iks**: plokid avatakse, kõverad lähendatakse lühikesteks sirglõikudeks, detaili infotekstid säilivad. Täited ja pildiobjektid jäetakse välja ning sellest kirjutatakse aruanne. Vajuta **Kasuta DXF-i**. Algne fail jääb alles.

DXF-i ettevalmistamise tolerants on lähtestatud joonise ühikutes (erinevalt PDF/3D tolerantsist, mis on mm). 3D-geomeetriat ei tasandata automaatselt. Muud tundmatud objektid peatavad ettevalmistamise, et ükski lõikekontuur märkamatult ei kaoks. Puhastaja saab mitmeid neid objekte juba otse töödelda; detailide eraldamiseks on vajalik 2D-ettevalmistus.


## Üks detail või koost

Peaakna **Ava CAD-fail…** suunab STEP-i analüüsi enne kontuuride tegemist. XCAF-esinemiste järgi eristatakse üksikdetaili, päris koostu ning mitut keha. Ühe tahkisega ekspordi koostuümbris ei sunni kasutajat seda esmalt koostuna eraldama. STEP-detaili või koostu tööriista saab avada ka CAD-importimise aknast. Üksikdetailil või eraldatud komponendil on **Lõikekontuur / painutus** nupp. Valitud salvestuskaust ja failinime valikud säilivad; CAD-aknas saab väljundi nime veel muuta.

Tasapindade paaridest saadud paksusevihje ja silindriliste pindade arv ei tõesta painutusi: silindrid võivad olla augud. STEP-lahtivoltimine kasutab SheetMetali tegelikku tulemust, mitte 2D-joonise järgi oletatud nurki. DWG/DXF olemasolevaid painutuskihte võib puhastamisel säilitada, kuid nendest ei taastata automaatselt täpset 3D-mudelit.
