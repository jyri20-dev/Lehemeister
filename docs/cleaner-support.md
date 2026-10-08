# Jooniste puhastaja

Puhastaja töötleb üht või mitut ASCII DXF-faili. Detaili nime, koguse või paksuse silti pole vaja. Iga faili analüüs ja veateade on eraldi; vigane fail ei katkesta teiste analüüsi. Väljund on uus DXF ning ühine `puhastuse-aruanne.json`.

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

Puhastaja säilitab koordinaadid, ühikud, olemasoleva DXF-versiooni, plokid ja paberiruumi paigutused. Teksti, mõõtude ja kihtide eemaldamine puudutab mudeliruumi iseseisvaid objekte. INSERT-ploki sisemist teksti ei eemaldata automaatselt. Kontuure ei asendata ristkülikutega, auke ei täideta ning mõõtkava ei muudeta. Raame ega suurimat vaadet ei valita automaatselt: nende jaoks kasuta eemaldatavate kihtide valikut.

netDxf ei toeta kõiki DXF-objekte. Enne muutmist kontrollitakse lähtefaili objektide tunnuseid ja arvu, et lugemisel vahele jäänud objekt ei kaoks vaikides. MULTILEADER eemaldatakse enne CAD-lugemist ainult kasutaja valitud mõõtude või kihi eemaldamise korral. Toetamata alles jäetava objekti korral saab fail veateate ja seda ei ekspordita. Binaarne DXF, DWG ja PDF vajavad enne CAD-programmis ASCII DXF-iks eksportimist.

## Salvestamine ja aruanne

Analüüs koostab muutumatu tulemuse, mis avatakse kontrolliks uuesti. Valikute muutmisel keelatakse salvestamine kuni uue analüüsini. Kõigi mudeliruumi objektide eemaldamisel on salvestamine keelatud.

Algfaili ega olemasolevat väljundit ei kirjutata üle. Sama nimega sisendite jaoks kasutatakse lisandit `_2`, `_3` jne. Salvestamise ebaõnnestumisel eemaldatakse ainult selle salvestuskatse uued failid. Aruanne sisaldab algfaili teed ja SHA-256 kontrollsummat, kasutatud valikuid, objektide arve, eemaldamise põhjusi, hoiatusi ning vigaseid või tühjaks jäävaid faile. Algjoonise hilisem muutmine ei muuda juba analüüsitud tulemust: uue versiooni kasutamiseks analüüsi uuesti.

## Kontrollid ja allikad

`CleaningRegression.vb` kontrollib täpseid ja peaaegu kattuvaid jooni, kihte ja kuvamisomadusi, seotud metaandmeid, valikute mõju, plokkide säilimist, tühja tulemuse keeldu, toetamata objekti tuvastamist ja ülekirjutamise kaitset. `verify_cleaning.py` avab väljundi sõltumatult ezdxf-iga ning võrdleb kontuuride geomeetriat, SPLINE-i lippe ja sõlmi, plokke ning ühikuid. Kaasas olevad kaks kasutaja DXF-näidist läbivad mõlemad kontrollid.

Windowsi töövoog kontrollib päris vormi: mitme faili lisamine, vigase faili järel jätkamine, eelvaate kuvamine, eksport ja JSON-aruanne ning valikute muutmise järel uus analüüs. Linuxis saab kontrollida CAD-mootorit ja koostada Windowsi EXE, kuid Windowsi akent ega AutoCAD LT-d siin ei käivitata.

Kujunduse ja töövoo lähteinfona kasutati kasutaja antud Calculaator ZIP-i puhastuse juhendeid, seisudokumenti ja kujundusnäidist. ZIP-is puudus põhirakenduse `src` kataloog, seetõttu loodi puhastaja siin Visual Basicus netDxf-i abil. Eraldi litsentsigeneraatori koodi ei kasutatud.
