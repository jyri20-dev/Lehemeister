# Jooniste puhastaja

Puhastaja töötleb üht või mitut ASCII DXF- või toetatud 2D-DWG-faili. Detaili nime, koguse või paksuse silti pole vaja. Iga faili analüüs ja veateade on eraldi; vigane fail ei katkesta teiste analüüsi. Väljund on uus DXF ning ühine `puhastuse-aruanne.json`.

## Valikud

| Valik | Toiming | Vaikimisi |
| --- | --- | --- |
| Tekstid | Eemaldab mudeliruumi TEXT- ja MTEXT-objektid. | Sees |
| Mõõdud ja viitejooned | Eemaldab DIMENSION-, LEADER- ja MULTILEADER/MLEADER-objektid. | Sees |
| Täpsed duplikaadid | Eemaldab täpselt korduvad LINE-, ARC-, CIRCLE- ja sirgendamata LWPOLYLINE-objektid. | Sees |
| Täited | Eemaldab HATCH-objektid. | Väljas |
| Nullpikkusega jooned | Eemaldab samade algus- ja lõppkoordinaatidega paksuseta LINE-objektid. | Väljas |
| Märgitud kihid | Eemaldab mudeliruumi iseseisvad objektid kasutaja märgitud kihtidelt. | Ühtegi pole märgitud |

Duplikaatide kontroll arvestab kihti, koordinaate, värvi, joone tüüpi ja paksust, läbipaistvust, normaalvektorit ning polüjoone kaari ja laiusi. LINE-i vastupidine suund loetakse samaks geomeetriaks. Erineval kihil või erinevate kuvamisomadustega objektid jäävad alles. Lähedasi punkte ei ühendata tolerantsi abil. Laiendatud andmete või reaktoriseostega geomeetriat duplikaadina ega nullpikkuse tõttu ei eemaldata.

## Eelvaade ja säilimine

Eelvaade näitab analüüsitud tulemuse kontuure. Kaared ja kõverad joonistatakse ekraanile lõikudena; DXF-väljundis säilivad algsed kõverad. Tekste, mõõte ja täiteid eelvaates ei näidata. Eelvaates kujutamata objektide arv kuvatakse teates.

DXF-i puhastamisel säilivad koordinaadid, ühikud, olemasolev DXF-versioon, plokid ja paberiruumi paigutused. Teksti, mõõtude ja kihtide eemaldamine puudutab mudeliruumi iseseisvaid objekte. DXF-is INSERT-ploki sisemist teksti ei eemaldata automaatselt. DWG puhul kehtib allpool kirjeldatud mudeliruumi ja viidatud plokkide puhastus. Kontuure ei asendata ristkülikutega, auke ei täideta ning mõõtkava ei muudeta. Raame ega suurimat vaadet ei valita automaatselt: nende jaoks kasuta eemaldatavate kihtide valikut.

netDxf ei toeta kõiki DXF-objekte. Enne muutmist kontrollitakse lähtefaili objektide tunnuseid ja arvu, et lugemisel vahele jäänud objekt ei kaoks vaikides. MULTILEADER eemaldatakse enne CAD-lugemist ainult kasutaja valitud mõõtude või kihi eemaldamise korral. Toetamata alles jäetava objekti korral saab fail veateate ja seda ei ekspordita. PDF ja teised CAD-vormingud suunatakse olemasoleva CAD-importimise tööriista kaudu ettevalmistusse.

## DWG lugemine ja painutatud detailid

DWG puhastamiseks kasutatakse sisseehitatud ACadSharp 3.8.0 lugejat. Koostatakse **DXF 2013 mudeliruumi koopia**: viidatud plokkides säilivad geomeetria, alguspunktid ja INSERT-i teisendused; valitud teksti, mõõtude, täidete ja kihtide eemaldamine kehtib ka nende sees. Plokisiseste eemaldamiste arv on eraldi hoiatuses; tabeli objektide arv tähendab mudeliruumi iseseisvaid objekte. Paberiruumi paigutused ja mittekasutatud plokid ei kuulu väljundisse. Algne DWG jääb alles. Seda puhastuskoopiat ei kasutata täieliku DWG-dokumendi kadudeta teisendamise asemel.

Vanemate DWG-de DIMSTYLE-i nullkõrguse vea korral taastatakse lugemine ainult siis, kui kasutaja on valinud mõõtude eemaldamise. Märkimata valiku korral keeldutakse, sest mõõdustiili ei saa säilitada. Teadaolevad renderdus- ja vaatesätete hoiatused võivad jääda raportisse; tundmatut alles jäetavat geomeetriat, dünaamilisi plokke, välisviiteid ega 3D-kehi ei jäeta vaikides välja. Täidete piirjooned, sealhulgas avade ja välispiiride lipud, säilitatakse DXF-kirjutamisel.

Painutatud detaili **2D-vaated puhastatakse sama moodi** nagu muud 2D-joonised, muutmata neid oletatavaks pinnalaotuseks. Täpseks 3D-lahtivoltimiseks on vaja STEP-tahkist ning FreeCAD/SheetMetal tööriista. DWG ühikud säilitatakse; Unitless ja Inches annavad mõõtkava kontrollimise teate. Kõik vaated ja raamid võivad olla samal kihil, seetõttu ei võrdu tekstide ja mõõtude eemaldamine automaatselt ühe valmis lõikekontuuri eraldamisega.

## Salvestamine ja aruanne

Analüüs koostab muutumatu tulemuse, mis avatakse kontrolliks uuesti. Valikute muutmisel keelatakse salvestamine kuni uue analüüsini. Kõigi mudeliruumi objektide eemaldamisel on salvestamine keelatud.

Algfaili ega olemasolevat väljundit ei kirjutata üle. Sama nimega sisendite jaoks kasutatakse lisandit `_2`, `_3` jne. Salvestamise ebaõnnestumisel eemaldatakse ainult selle salvestuskatse uued failid. Aruanne sisaldab algfaili teed ja SHA-256 kontrollsummat, kasutatud valikuid, objektide arve, eemaldamise põhjusi, hoiatusi ning vigaseid või tühjaks jäävaid faile. Algjoonise hilisem muutmine ei muuda juba analüüsitud tulemust: uue versiooni kasutamiseks analüüsi uuesti.

## Kontrollid ja allikad

`CleaningRegression.vb` kontrollib täpseid ja peaaegu kattuvaid jooni, kihte ja kuvamisomadusi, seotud metaandmeid, valikute mõju, plokkide säilimist, tühja tulemuse keeldu, toetamata objekti tuvastamist ja ülekirjutamise kaitset. `verify_cleaning.py` avab väljundi sõltumatult ezdxf-iga ning võrdleb kontuuride geomeetriat, SPLINE-i lippe ja sõlmi, plokke ning ühikuid. Kaasas olevad kaks kasutaja DXF-näidist läbivad mõlemad kontrollid.

`DwgCleaningRegression.vb` kontrollib binaarse DWG teksti ja plokisisu eemaldamist, peegeldust, pööramist, koordinaate, ühikuid ja algfaili säilimist, nullkõrgusega mõõdustiili taastamist ning 3D-objektist keeldumist. `CleaningRegression.vb` sisaldab täite välispiiri ja ava lipu säilimise kontrolli. Kasutaja kümme DWG-üleslaadimist (üheksa eri faili) läbisid tootmispuhastaja analüüsi ja ekspordi. `verify_dwg_cleaning.py` avas kõik väljundid ezdxf-iga parandusteta ja võrdles mudelit ning rekursiivselt viidatud plokkide geomeetriat DWG-lugeja loodud algse DXF-esitusega. See kinnitab geomeetria säilimist pärast DWG lugemist; see ei ole sõltumatu DWG-dekodeerija ega AutoCAD LT käivitamise kontroll.

Windowsi töövoog kontrollib päris vormi: mitme faili lisamine, vigase faili järel jätkamine, eelvaate kuvamine, eksport ja JSON-aruanne ning valikute muutmise järel uus analüüs. Linuxis saab kontrollida CAD-mootorit ja koostada Windowsi EXE, kuid Windowsi akent ega AutoCAD LT-d siin ei käivitata.

Kujunduse ja töövoo lähteinfona kasutati kasutaja antud Calculaator ZIP-i puhastuse juhendeid, seisudokumenti ja kujundusnäidist. ZIP-is puudus põhirakenduse `src` kataloog, seetõttu loodi puhastaja siin Visual Basicus netDxf-i abil. Eraldi litsentsigeneraatori koodi ei kasutatud.
