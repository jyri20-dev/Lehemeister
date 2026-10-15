# Lõikedetail (puhastaja režiim B) ja andmefail

Jooniste puhastajas on kaks režiimi. **Puhas joonis** on senine puhastaja: eemaldab märkused, ei skaleeri ega muuda kujusid. **Lõikedetail** teeb joonisest lõigatava detaili: valib Calculaatori 2.7.27 loogikaga (C# teek `DrawingPrep`) põhivaate ja mõõtkava, operaator kinnitab ning programm kirjutab detaili millimeetrites algjoonise täpsete kaartega. Kavand: [drawingprep-kavand.md](drawingprep-kavand.md) §11.2 ja §11.4.

## 1. Töövoog

1. Ava **Jooniste puhastaja**, vali DXF- või DWG-failid ja tulemuste kaust ning vali **Režiim: Lõikedetail**. Faile võib valida ka selles režiimis: režiimi „Puhas joonis“ naastes analüüsib puhastaja need uuesti. Analüüsi ja salvestuse ajal ei saa faile ega režiimi vahetada.
2. Iga algfail analüüsitakse (leheraam, kirjanurk, põhivaade, mõõtkava joonise mõõtudest). PDF-, STEP- ja IGES-impordi rida on punane: nende mõõtkava kinnitati impordil, kasuta režiimi „Puhas joonis“.
3. Tabeli **Olek**: roheline ✔ = mõõtkava ja kontuurid sobivad, kinnita; kollane ⚠ = kontrolli (nõrk mõõtkava tõend, ×1 ainult eeldatud, mitu detaili, kontuur polüjoonena); punane ✖ = sisesta mõõtkava või paranda; sinine ⇄ = joonisel on mitu sarnast vaadet, vali vaade.
4. **Mõõtkava ×** ja **Tegelik laius mm** on muudetavad (`12,5` = `12.5`, lõpus võib olla `mm`). Muutmine tühistab kinnituse ja rea tekst algab „Mõõtkava käsitsi: …“. Tühjendatud lahtri korral on rida punane ja tekst algab „Mõõtkava ja tegelik laius on käsitsi tühjendatud“: sisesta mõõtkava või tegelik laius.
5. **Vali vaade…** (või topeltklõps real, mille joonisel on mitu sarnast vaadet: sinisel real, aga ka siis, kui vaade on juba valitud) avab vaate valiku akna: iga vaate pisipilt, joonistatud ja päris suurus, mõõtude ja aukude arv ning terve leht nummerdatud vaadetega. **Kinnita see vaade** valib vaate kontuurid ja mõõtkava selle vaate enda mõõtudest; rida kinnitub, kui see on pärast valikut roheline.
6. **Märgi kõik kasutatavad** märgib ainult rohelised read. Kollase rea märgib operaator ise; sinist ja tegeliku laiuseta rida märkida ei saa.
7. **Salvesta lõikedetailid** salvestab ainult kinnitatud read: `<algfail>_detail.dxf` (valikus mitu detaili: `<algfail>_detail_1.dxf`, `_2` … suurem enne) ja iga faili kõrvale `<fail>.dxf.json`. Kui kahel algfailil on sama nimi ilma laiendita (nt `a.dxf` ja `a.dwg`), saab teine tüve `<algfail>_joonis2` (`a_joonis2_detail.dxf`, kolmas `_joonis3` …). Olemasolevat faili üle ei kirjutata: kui mõni sihtfail on olemas, salvestamine ei alga. Ühe rea viga ei peata teisi. Kui algfail muutus pärast analüüsi (nt parandasid joonise CAD-is), seda rida ei salvestata: salvestus loeb algfaili uuesti ja vana analüüsi kontuurid ei vasta enam failile. Rida on punane („Algfail muutus pärast analüüsi — analüüsi uuesti ja kinnita uuesti“) ja kinnitus kaob; teised read salvestatakse. Vali failid uuesti või vaheta režiim „Puhas joonis“ ja tagasi „Lõikedetail“: muutunud fail analüüsitakse uuesti, siis kontrolli rida ja kinnita see.

## 2. Täpsed kaared: tagasikaardistus algobjektidele

Teek annab valitud kontuurid rõngastena: tipud joonisühikutes, kaared ja ringid tükeldatud kõõluveaga kuni 0,02 joonisühikut (kuni 1024 lõiku kõvera kohta). Teek ei hoia rõnga ja algobjekti seost, seega seob korrastaja (`DxfSorter.Core/ExactContours.vb`) rõnga geomeetriliselt algjoonise objektidega:

1. **Algobjektid** loetakse algfailist (`CutPartSource`): DXF netDxf-iga, DWG olemasoleva `NativeDwgConversion`-i või puhastaja `DwgCleaningInput`-iga. Mudeliruumi nähtavad objektid; INSERT võetakse lahti (netDxf `Insert.Explode`, kuni 16 taset). LINE, ARC, CIRCLE, LWPOLYLINE sirge ja kaarelõik ning võrdsete telgedega ELLIPSE (peegeldatud ploki ring) on **algobjektid**; normaal −Z tähendab peegeldatud x-telge. SPLINE, muu ELLIPSE, 3D või silutud polüjoon ei ole algobjektid.
2. **Tipp algobjektil:** kaugus ≤ 0,02 (sirgel lõigu ulatuses), kaarel lisaks teegi lubatud kõõluviga (0,02 või 1024 lõigu piirist tulenev), sest teegi sõlm võib olla kõõlul.
3. **Lõik algobjektil:** mõlemad otsad on samal algobjektil; kaarel peab lõik olema selle kaare kõõl: nurk ≤ 45°, keskkoht kaare ulatuses ja kõõlu keskpunkti kaugus ringist lubatud piires. See hoiab ära, et ringi peal olevate tippudega sirge (kuusnurk abiringis) seotaks ringiga.
4. **Jooksud:** rõngas jagatakse järjestikusteks lõikudeks, millel on ühine algobjekt (ahne pikim jooks; alustatakse kohast, kus naaberlõikudel ühist algobjekti pole). Mitme sobiva algobjekti korral eelistatakse lõikekihil olevat, seejärel faili järjekorras varasemat.
5. **Ühenduspunkt** kahe jooksu vahel: kui tipp on juba mõlemal algobjektil, jääb tipp; muidu sirge pikenduse ja ringi (või kahe sirge, kahe ringi) lõikepunkt kuni 0,25 kaugusel tipust; muidu tipp projitseeritult kaarele või sirgele. Nii jäävad kaare keskpunkt ja raadius ning sirge suund algobjekti omaks.
6. **Kirjutamine:** iga kontuur on üks suletud LWPOLYLINE, mille tipud on ühenduspunktid ja kaarelõigu kumerus `tan(nurk / 4)`; terve ring on CIRCLE. Mõõtkava rakendatakse geomeetriale: punkt = (algpunkt − nullpunkt) × mõõtkava, raadius × mõõtkava; nullpunkt on detaili kontuuride vasak alumine nurk joonisühikutes (andmefailis `geometry.source_origin`).
7. **Lähendus:** rõnga osa, millele algobjekti ei leitud, kirjutatakse teegi tippudest sirglõikudena. Põhjus andmefailis `geometry.approximation.kinds`: `SPLINE`, `ELLIPSE`, `POLYLINE`, `LWPOLYLINE` (silutud), `GAP` (teek sulges kahe algobjekti vahe), `UNKNOWN` (lähedal pole ühtegi objekti) või `SOURCE` (algfaili ei saanud lugeda). Rida muutub pärast salvestust kollaseks.
   `SOURCE` tuleb ka DXF-il, mida teek loeb, aga netDxf mitte (R12-joonis, ainult `ENTITIES`-jaotisega fail või tundmatu koodilehe nimi päises; kavand §11.3): analüüs on korras ja rida võib enne salvestust olla roheline, kuid kogu lõikedetail kirjutatakse teegi tippudest polüjoonena (kaared lõikudena). Operaator näeb seda alles pärast salvestust rea hoiatusest („… lõiku polüjoonena (SOURCE)“, rida kollane) ja andmefailist.

Kui algjoonises sirge ja kaar ei puutu (nt ümardus on 0,002 võrra sirgest eemal), nihkub sirge ots kaarele: sirge kõrvalekalle on kuni algjoonise enda vahe. Kaared jäävad täpseks.

## 3. Väljund ja kihid

- AutoCAD 2000 DXF, `$INSUNITS = 4` (mm), üks detail faili kohta, detail algab nullpunktist.
- Kiht **CUT**: välisäär ja augud (paarisarvulisel sügavusel välisäär, paaritul auk; saar augus on eraldi detail nagu Calculaatoris).
- Valitud vaate välisääre sees (või sellel) olevad objektid, mis ei kuulu lõikesse, kihi nime järgi (`CutPartLayers`, mustrid Calculaatori `DxfLayerPolicy`-st):
  - painutus `bend*`, `painut*`, `biege*` → kiht **BEND**;
  - märgistus `*mark*`, `engrav*`, `graveer*`, `märg*` → kiht **ANNOTATION**;
  - raam, kirjanurk, mõõdud, tekst, teljed, abijooned (`defpoints`, `*dim*`, `mõõt*`, `*text*`, `raam*`, `center*`, `telg*` jt) → välja;
  - lõikekihil või tundmatul kihil olev lahtine joon või valimata kontuur → välja ja loendatakse (`removed.unclassified_entities`), sest kihi nimi ei ütle, kas see on painutus- või märgistusjoon.
- Tekst (TEXT, MTEXT), mõõdud, viirutus ja punktid lõikedetaili ei lähe.
- Fail luuakse uuena (`CreateNew`), avatakse uuesti ja kontrollitakse (ühik, CUT-, BEND- ja ANNOTATION-objektide arv); vea korral kustutatakse selle rea failid.

## 4. Andmefail `<fail>.dxf.json`

Iga lõikedetaili ja iga detailide eraldaja väljundi kõrval. Ainult jälgitavuseks: Calculaator seda ei loe, hiljem kasutab Nest. UTF-8, skeem 1. Teadmata väärtus on `null`; kogusel, paksusel ja mõõtkaval on päritolu.

| Väli | Lõikedetail (`part`) | Eraldaja (`sorter`) |
|---|---|---|
| `schema_version` | 1 | 1 |
| `tool{name, version, commit, mode}` | „DXF korrastaja“, programmi versioon, git commit (null, kui programm koostati ilma git-ita), `part` | sama, `sorter` |
| `source{file_name, format, sha256}` | algfail (`dxf`, `dxf-binary`, `dwg`), SHA256 väiketähtedes (salvestamise hetkel; algfail on sama, mis analüüsiti, sest muutunud algfailiga rida ei salvestata, §1 p 7) | kasutaja valitud fail (ka peaakna teisendatud DWG/PDF/STEP), SHA256 salvestamise hetkel |
| `output{file_name, sha256, insunits}` | väljundfail, 4 | väljundfail, algfaili ühik |
| `part{name, quantity{value, origin}, thickness_mm{value, origin}, material}` | algfaili nimi laiendita, mitme detaili korral `<tüvi>_<k>` (k = 1, 2 … nagu failinimes); kogus ja paksus `null` | detaili nimi; kogus (`label` või `position_label`), paksus (`label`, `position_label`, `table_header` või `null` = kaust „Paksuseta“); materjal `null` |
| `scale{state, factor, factor_origin, evidence_count, operator_override}` | Ok/Check/Assumed/Conflict/Unknown, rakendatud tegur, `dimensions`/`assumed_mm`/`file_units`/`operator`, mõõtude arv, käsitsi sisestatud | `factor_origin = not_scaled`, muu `null` |
| `geometry{outer, holes, bbox_mm, area_mm2, entities, segments{lines, arcs, circles, approximated}, bend_lines, annotation_entities, approximation, source_origin}` | kõik täidetud; `approximation` = `null` või `{edges, kinds, chord_tolerance_mm}` | `bbox_mm` (kui ühik mm), `entities`; muu `null` |
| `removed{sheet_frame, title_blocks, other_views, unclassified_entities, label_text}` | leheraam, kirjanurgad, välja jäänud vaated, välja jäetud lahtised jooned | `label_text` (silt eemaldatud) |
| `operator{confirmed, view_chosen, scale_entered, contour_chosen_manually}` | `confirmed = true` (salvestatakse ainult kinnitatud read) | `contour_chosen_manually` (valikuaken), muu `null` |

Skeemi muutmisel tõsta `PartSidecar.SchemaVersion`-it, uuenda see tabel ja `DxfSorter.Checks/verify_sidecars.py`.

## 5. Kontrollid

- `dotnet run --project DxfSorter.Checks -c Release -- --cutpart-checks <prep-fixtures> <uus-kaust>`: teegi andmed ja vaate valik, rea olekud ja reeglid, tagasikaardistus (ring, kaarega ava, kumerus, peegel, plokk, kuusnurk abiringis, SPLINE, puuduv vaste, vahe, ülejooksuga lõikepunkt, teegi rõngad, 1:6 DXF ja DWG), eksport ja andmefailid (ka eraldaja). Testjoonised kirjutab `DrawingPrep.Regression --write-prep-fixtures`.
- `python DxfSorter.Checks/verify_sidecars.py <kaust> …`: sõltumatu kontroll ezdxf-iga (andmefail vastab DXF-ile, CUT ainult suletud polüjooned ja ringid, ühik mm).
- Puhastaja akna test (GitHub Actions) kontrollib režiimi valikut, failivalikut režiimis „Lõikedetail“ (puhastaja eelmine eelkontroll tühistatakse ja tehakse tagasi vahetades uute failidega), värve, vaate valiku akent ja salvestust; pilt `loikedetail.png` on CI artefakt.
