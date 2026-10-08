# STEP-koostude eraldamine

STEP-tugi on eraldi 3D-failide töövoog. See loeb STEP/STP koostu, näitab detailide ja alamkoostude puu ning salvestab iga erineva detaili ühe STEP-failina. Valik „Ka alamkoostud” salvestab ka koostu definitsioonid koos nende komponentide struktuuri ja paigutusega. DXF sorteerija töötab edasi ilma STEP-mootorita.

Täispakett sisaldab Python 3.11 mootorit ja pinnatud `cadquery-ocp-novtk==7.8.1.1.post1` teeki. OCP kasutab Open CASCADE Technology 7.8.1 XCAF/STEPCAF lugejat ja kirjutajat. Teine sama API-ga pakett `cadquery-ocp==7.8.1.1.post1` töötab samuti, kuid sisaldab lisaks suuremat VTK sõltuvust. Lähtekoodist saab Windowsi ühise CAD/PDF/STEP käitusmootori ette valmistada juurkausta skriptiga `Setup-CadEngine.cmd`; EXE paketi koostamise juhised on hoidla README-s. Valmispaketi kasutaja pakib lahti kogu ZIP-i ega pea mootorit eraldi paigaldama.

## Väljund ja kogused

- `Detailid/`: üks `.step` fail iga eraldi detaili definitsiooni kohta.
- `Koostud/`: valikuliselt üks `.step` fail iga koostu definitsiooni kohta, sealhulgas peakoost.
- `step-manifest.csv`: nimede, tüüpide, koguste ja failide tabel; UTF-8 BOM võimaldab Excelis ka vene nimesid avada.
- `step-manifest.json`: sama tabel, kogu esinemiste puu ja iga komponendi kohalik ning kogu koostu suhtes arvutatud 4 × 4 teisendusmaatriks.

Kogus tähendab komponendi tegelike esinemiste arvu kogu sisendfailis, kõigi juurkoostude peale kokku. Kui alamkoost esineb kaks korda ja selle sees on sama plaati kaks korda, saab plaat koguseks neli ning alamkoost koguseks kaks. Kõrvalekaldumatult sama nimega, kuid erineva definitsiooniga detaile ei ühendata: nimed võivad korduda ja nime järgi ühendamine kaotaks erinevaid detaile.

Eesliide on vabatahtlik ja kogus failinimes on eraldi valik. Windowsis keelatud nimemärgid (nt `/`) asendatakse sidekriipsuga; algne nimi säilib kogustabelis. Failinimede kokkulangemisel lisatakse `_joonis2`, `_joonis3` jne. Olemasolevaid väljundfaile ei kirjutata üle; korduva ekspordi jaoks vali uus tühi tulemusekaust.

Detailifailid sisaldavad definitsiooni kohalikku geomeetriat. Detaili erinevad asukohad ja pöörded koostus on esinemiste andmed, mitte erinevad detailid. Alamkoostufailis säilib selle enda sisemine koostupuu. Sisendi deklareeritud mõõtühikud teisendatakse millimeetriteks; manifesti teisendused on millimeetrites.

## Piirangud ja kontroll

Sisend peab sisaldama CAD-ist eksporditud loetavat STEP-koostu. Kui CAD on ekspordinud koostu üheks nimetuks kehaks, ei saa algseid detailinimesid või esinemisi kindlalt taastada. Puuduva nime puhul kasutatakse genereeritud nime ja hoiatust. Käesolev versioon eeldab ühes failis sisalduvat koostu; väliseid STEP-viitefaile kopeerida või lahendada eraldi ei proovita.

STEP-koostu eraldamine ei tekita automaatselt lehtmetalli laotus-DXF-e ega oletatavaid paksuskaustu. 3D-geomeetria paksust ja laotust ei saa kõigi detailide puhul usaldusväärselt tuletada. Selleks on vajalik eraldi lehtmetalli töövoog.

Kõik väljundid kirjutatakse esmalt ajutisse kausta ning loetakse uuesti STEPCAF lugejaga. Kontrollitakse kehade ja pindade arvu, ruumala, definitsiooni nimesid, alamkoostude puu ning komponentide paigutusi. Alles seejärel luuakse lõppfailid ilma ülekirjutamiseta. Kirjutamise vea korral eemaldatakse ainult selle töö loodud lõppfailid. Testnäidis `Samples/STEP-naidiskoost.step` sisaldab kahte detaili definitsiooni, peakoostu, kaks korda esinevat alamkoostu ja nelja korda esinevat plaati.

Arendaja kontroll: `python -m unittest discover -s StepTools -p test_step_splitter.py`. Kontrollid loovad päris STEP-faili, eraldavad selle ning loevad kõik tulemused geomeetria, nimede, koguste, paigutuste ja värvi võrdlemiseks uuesti sisse. Lisaks kontrollitakse tollides sisendi teisendamist, failinimede kokkulangemist, ülekirjutamise vältimist, vigast sisendit ja CLI JSON-väljundit. Linuxis kontrollitud mootor ei asenda Windowsi kasutajaliidese ega CAD-programmis avamise kontrolli.

## Uuritud teegid ja allikad

| Teek / programm | Kasulik omadus | Otsus ja litsents |
| --- | --- | --- |
| [Open CASCADE XDE/XCAF](https://github.com/Open-Cascade-SAS/OCCT/blob/master/dox/user_guides/xde/xde.md) | Eristab kuju definitsiooni ja esinemist; koostupuu, nimed, värvid, paigutused. | Kasutatud OCP kaudu. OCCT: LGPL 2.1 koos Open CASCADE erandiga. |
| [OCCT STEPCAF juhend](https://github.com/Open-Cascade-SAS/OCCT/blob/master/dox/user_guides/step/step.md) | `STEPCAFControl_Reader/Writer` loevad ja kirjutavad nimesid, värve, kihte ning koostude struktuuri. Tavalisest kujuimportijast üksi ei piisa. | Kasutatud metadata säilitamiseks. |
| [CadQuery/OCP](https://github.com/CadQuery/OCP) ja [Windowsi wheelid](https://github.com/CadQuery/ocp-build-system) | OCCT API Pythoni kaudu; Windows x64 binaarpaketid ja väiksem `novtk` variant. | Kasutatud; OCP wrapper Apache 2.0, selle OCCT teegid LGPL 2.1 erandiga. |
| [CadQuery assembly importer](https://github.com/CadQuery/cadquery/blob/master/cadquery/occ_impl/importers/assembly.py) | Praegune arendusharu sisaldab `Assembly.load` STEP importi: nimed, värvid, rekursiivne `GetComponents`, `GetReferredShape`, `GetLocation`. | Võimalik tulevane API kiht; ei lisatud sõltuvuseks. CadQuery Apache 2.0. Tavaline `cq.importers.importStep` tagastab Workplane geomeetria, mitte nimetatud koostupuu. |
| [FreeCAD STEP importer](https://github.com/FreeCAD/FreeCAD/blob/main/src/Mod/Import/App/ImportOCAF2.cpp) | XCAF import, komponentide paigutused, lingid ja koostu puu. | Sobiv eraldatud STEP-ide vaatamiseks ja võrdlemiseks; ei kaasata suure rakendusena. FreeCAD LGPL 2.1; lisamoodulitel võivad olla eraldi litsentsid. |
| [pythonOCC](https://github.com/tpaviot/pythonocc-core) ja [nimede/värvide demo](https://github.com/tpaviot/pythonocc-demos/blob/master/examples/core_load_step_with_colors.py) | `read_step_file_with_names_colors` ja otsene OCCT/XCAF ligipääs. | Võimalik alternatiiv; ei lisatud, sest OCP binaarpaketid sobivad väiksema Windowsi mootoriga. pythonocc-core LGPL 3.0. |

Teiste projektide rakenduskoodi ei ole kopeeritud. Mootor kasutab nende dokumenteeritud OCCT API-sid. OCCT teegi litsents ja erand on `ThirdParty/OCCT-LICENSE-LGPL-2.1.txt` ja `ThirdParty/OCCT-LGPL-EXCEPTION.txt`; lisateave binaarpaketi litsentside kohta on `ThirdParty/STEP-NOTICES.md`.
