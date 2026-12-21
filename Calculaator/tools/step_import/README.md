# STEP-import lehtmaterjalile (Calculaator, tulemas 2.7.27)

Valikuline Pythoni komponent: loeb STEP-faile (`.step`, `.stp`, ka koostud) ja annab Calculaatorile **lamedad lehtdetailid**
(laserlõike välispiir ja augud kaarte ja sirgetega, paksus, mõõdud, lõikepikkus, torked) ning loetleb **painutatud** ja
**mitte-lehtdetailid** (toru, profiil, latt, klots) ainult infoks. Toru-tugi ei kuulu esimesse versiooni.

| Fail | Sisu |
|---|---|
| `worker.py` | partiitöötaja: üks protsess, palju faile; request / response / progress / results.jsonl; tühistuslipp |
| `sheet_step.py` | ekstraktor (OCP): koost, klassifikaator, lõikeprofiil, osalise sügavusega tunnused |
| `requirements.txt` | täpsed versioonid (`cadquery-ocp-novtk==8.0.1.0.0`, `cadquery-ocp-proxy==8.0.1.0.0`, `numpy==2.3.5`) |
| `README.md` | see fail |

Testid: `tests\step_import\` (Python `unittest`, sünteetilised STEP-id, analüütiline tõde; jäetakse puhtalt vahele, kui OCP puudub)
ja `tests\Step.Import\` (C#, võltstöötaja, Pythonit ei vaja).

## Paigaldus

Programmi kaustas (kus on `Setup-Import.cmd`):

```
Setup-Import.cmd step                 impordimootor + STEP-tugi (võrgust: OCP ratas 45,5 MiB, kettale ~167 MiB)
Setup-Import.cmd step <ratastekaust>  sama ilma võrguta: pip --no-index --find-links <ratastekaust>
```

Vajalik on Python 3.11, 3.12 või 3.13 (sama virtuaalkeskkond `%LOCALAPPDATA%\Calculaator\import-runtime`, mida joonise-importija
kasutab). Kui kaustas `ImportTools\step\wheels` on `*.whl` failid, kasutatakse neid automaatselt (offline). Ratastekausta saab teha:

```
pip download -r ImportTools\requirements.txt -r ImportTools\step\requirements.txt -d <ratastekaust>
```

Paigalduse lõpus käivitab skript `worker.py --check`, mis laeb OCP ja prindib versioonid; nii tuleb puuduv VC++ käitus või
blokeeritud DLL välja paigalduse ajal, mitte esimesel impordil. Kui STEP-tuge ei ole, näitab Calculaator selge teate
(„Käivita Setup-Import.cmd step”) ja DXF / BOX import töötab nagu varem.

## Töötaja protokoll (skeem 1)

`python worker.py <request.json> <response.json>` (UTF-8, stdout-i ei kasutata, `NaN` / `Infinity` asemel `null`).

`request.json`:

```json
{"version": 1,
 "inputs":  [{"id": "f0", "path": "C:\\kaust\\detail.step"}],
 "options": {"flatten_tol": 0.02, "poly_defl": 0.01, "max_thickness": 40, "min_width_over_t": 1.5,
             "max_protrusion_frac": 0.05, "geometry": true},
 "results":  "<results.jsonl tee>", "progress": "<progress.json tee>", "cancel": "<lipufaili tee>"}
```

* `results.jsonl` – üks rida valmis faili kohta, kirjutatakse ja `flush`-itakse kohe (krahh ei kaota valmis faile).
  Rida: `{"id", "ok": true, "read_s", "total_s", "occurrences", "prototypes", "assembly": {"nodes","max_depth"}, "header": {...}, "parts": [...]}`
  või `{"id", "ok": false, "error": "..."}` (üks vigane fail ei peata partiid).
* `progress.json` – `{"done", "total", "current", "started"}`, asendatakse aatomiliselt enne iga faili. Calculaator tapab töötaja
  protsessipuu ja jätkab pärast faili, mis ei liigu piiri jooksul edasi (piir kasvab faili suurusega) või kukub (natiivne krahh).
* `cancel` – kui lipufail tekib, peatub töötaja enne järgmist faili (`response.json`: `"cancelled": true`).
* `response.json` – kokkuvõte: `{"schema": 1, "engine": {"name","version","ocp","python","numpy"}, "elapsed_s", "done", "total", "cancelled", "files": [...]}`.
  Kogu töötaja viga: `{"error": "...", "code": "ocp_missing | bad_request | import_failed"}` ja väljumiskood 1.
* `worker.py --check` – laeb ekstraktori, prindib versioonid, väljumiskood 0 / 1.

Keskkond (seab töötaja ise ja ka C# teenus): `PYTHONUTF8=1`, `OPENBLAS_NUM_THREADS=OMP_NUM_THREADS=MKL_NUM_THREADS=1`
(muidu reserveerib numpy igale loogilisele tuumale lõimepuhvrid: 0,75–1,4 GB mälu protsessi kohta ja natiivsed krahhid, kui
mälupiir täis saab; mõõdetud 05.10.2026).

### Detail (`parts[]`)

`index`, `name`, `name_source` (`file_name` | `file_and_product` | `file_and_index` | `product`, vt „Detaili nimi”), `instances` (koostu esinemiste arv, pesastatud koostud korrutatakse), `class`
(`flat` | `bent` | `not_sheet` | `error`), `subtype`, `reason`, `thickness_mm`, `bbox_mm`, `flags[]`, `warnings[]`, `shape_key`,
`mirror_of_key`, `same_geometry_as`.

* **flat**: `stats` (`area_outer_mm2`, `area_net_mm2`, `outer_perimeter_mm`, `hole_count`, `pierce_count`, `cut_length_mm`, `holes[]`, …),
  `features[]` (osalise sügavusega tunnused), `contours[]` (`id`, `parent`, `area`, `outer`, `selected`, `points[{x,y}]`; kõõluviga ≤ 0,02 mm,
  sama kuju mis `PreparedDrawing`) ja `segments[]` (täpsed jooned `L`, kaared `A`, ringid `C`, polüjooned `P` silmuse kohta).
  Identne geomeetria saadetakse üks kord (`same_geometry_as` viitab detaili indeksile). Peegelpilt (vasak / parem) saab oma
  `shape_key`-i (`…m`) ja `mirror_of_key`; neid ei liideta kunagi. `subtype = "surface_face"`: STEP-is on ainult 2D pind, paksust ei ole.
* **bent**: `bend_count`, `bends[{r_in, r_out, angle_deg}]`, `blank_area_est_mm2` (maht / paksus), `elongated`; geomeetriat ei anta (lahtikäänamist ei tehta).
* **not_sheet**: `extents_mm`, `sharp_bend_candidate`; `subtype` (`tube_closed_section`, `elongated(profile_or_tube_or_bar)`, `bar`, `compact_solid`, `thin_but_not_sheet`, `no_solid`);
  põhjus, miks see ei ole plaat: `flat_reject` (lameduse kontrolli tõrjumise põhjused, inglise tehniline tekst, `; `-ga eraldatud, nt
  `volume outside slab 0.083` = 8,3 % mahust jääb väljapoole plaati; `wall continues from the plate into the protrusion (folded lip or rim)`;
  `bend zone next to the plate (n)`; `volume/profile fill 0.45`; `narrow bar: …`), `paired_area_frac` (kui suur osa pinnast on püsiva paksuse
  kaugusel tasapinnapaarides), `sheet_thickness_mm` (see püsiv paksus) ja `protrusion_mm` (kui kõrgele ulatub keha ülejäänud osa lähima plaadikandidaadi
  tasapinnast välja: äärerant või äärik; ainult siis, kui midagi ulatub). Calculaator näitab neist olekus ja vihjes põhjuse („10 % mahust jääb
  väljapoole plaati”, „plaadi serv läheb plaadist 2 mm üles (äärerant …)”). **„Terav painutus – impordi lahtilõigatud DXF”** ütleb Calculaator ainult siis,
  kui `sharp_bend_candidate` on tõene JA tõend on äärik: ulatuv osa on vähemalt sama kõrge kui paksus. Madalam serv (10 mm plaat 2 mm äärerandiga on samuti
  püsiva paksusega ja ilma painderaadiuseta) ei ole painutus: olek nimetab lameduse kontrolli põhjuse. Kui töötaja kõrgust ei saatnud, jääb lipp nagu oli.

### Detaili nimi

Rea nimi on **faili nimi**, mitte STEP-i sisemine tootenimi: klientide CAD annab igale detailile üldnime (`product-<uuid>-body 1.0.0.0`, GUID,
`Body 3`), mis ei ütle detaili kohta midagi (kliendi korpuses 130 / 153 reast). `is_meaningful` loeb sellised nimed sisutuks (GUID, `product-…`
koos hex-tunnuse ja versiooninumbriga, ainult üldsõnad ja loendurid, pikk räsi); detaili number (`XQ123456`, `12345678`, `PZ1234.56.78.90`)
jääb nimeks. Reegel (`row_name`): **ühe detailiga fail** saab alati faili nime (nagu DXF-i import); **koostu** detail saab
„`<fail> – <detaili nimi>`” (`name_source = file_and_product`) või, kui tootenimi on sisutu, „`<fail> – #<n>`” (`file_and_index`, n on detaili
järjekorranumber failis); tootenimi, mis juba algab faili nimega, jääb sellisena (`product`). Mitme kehaga detail saab lõppu „` [body k]`”. Sama
kujuga detailid, millel on erinevad tootetunnused, jäävad töötajal eri ridadeks (`shape_key` on sama): aken „STEP-i detailid” liidab need
vaikimisi (nimed jäävad vihjesse).

### Lame detail: kriteeriumid ja lõikeprofiil

Lame = kaks suurt vastasmõttelist tasapinnalist külge püsiva kaugusega *t* (0,2–40 mm), muu on külgsein või tunnus; väljaspool
plaadi paksust ulatuv maht ≤ 5 % kehast, paindepaari (silindriline tsoon) ei ole, ruumala täitumus 0,5–1,02, väikseim sisetasapinna
mõõde ≥ 1,5·*t* (muidu latt / klots). Paksud plaadid ja lattide-laadsed ristlõiked saavad hoiatuse – kasutaja otsustab.

Lõikeprofiil = **kihtide ühendi** (ülemine, keskmine ja alumine ristlõige) välis- ja siseringid: tasku või graveering on materjal
(läbi ei lõigata), süvistus jätab kitsaima läbiva ava, välisserva faas jätab täisserva. **Erand: õhuke sein.** Kui tasku (või astmelise
ava) põhja ja vastaskülje vahele jääb õhem kui 8 % paksusest sein (nt 0,29 mm 20 mm plaadil), loetakse see läbilõigatuks (auk profiilis),
sest laser lõikaks sellegi läbi ja klientide enda DXF-id näitavad neid auke (132 paari hulgas üks 20 mm plaat kahe 19,7 mm sügavuse
taskuga: DXF-is on mõlemad augud); detail saab hoiatuse „thin web … treated as cut through”. Paksem sein on materjal.
Osalise sügavusega tunnused (süvistus, astmeline ava, tasku, graveering, faas, koonusjas süvend, serva ümardus, keere, suur süvend =
astmeline pind, kõrgendik) tulevad `features[]` ja `flags[]` kaudu ning on Calculaatoris ainult soovitused – lisatööna ei hinnata
neid automaatselt. `features[].side` (`top` / `bottom` / `both` / `inner`) on **nähtud joonisel**: `top` on vaatepoolne tahk.

Kaks juhtu ei loe plaati lamedaks (jääb klassi `not_sheet` / `bent`, kasutaja impordib DXF-i): **kokkuvolditud ääreriba või äärerant** (sein
jookseb plaadist üles välja ulatuvasse ossa: terav murre ilma painderaadiuseta; plaadi näol seisev kõrgendik, mille seinad algavad
plaadi pinnalt, jääb tunnuseks `raised_pad_or_boss`) ja **kõrgendik, mis „suurendaks paksust”** (paksust laiendatakse üle põhinäo ainult
siis, kui mõni sein jookseb kogu laiendatud kõrguse; muidu 5 mm plaat 15 % kõrgendikuga ei muutuks 8 mm plaadiks). Suur süvend (põhi ≥ 20 %
tahu pindalast **ja** vähemalt 1000 mm², sein jookseb kogu kõrguse) on astmeline plaat, mille paksus on kõrgeima taseme järgi, tunnus
`large_recess`; tavaline süvistusega ava väikesel detailil (30 × 20 plaadil on 137 mm² põhi kolmandik tahust) jääb `counterbore`.
„Sein, mis jookseb kogu kõrguse” tähendab **välisserva seina**: seinarühma alumine ja ülemine serv on tahu välimisel kontuuril
(plaadi põhi, aste, kõrgendiku ülemine tahk). Ava sein, mis läheb läbi kõrgendiku JA plaadi, on üks tahk plaadi põhjast kõrgendiku tipuni, aga
tema servad on sisekontuuridel: ta ei tee plaati paksemaks ega kõrgendikku äärerandiks.

### Vaatepool (kuhu poole profiil vaatab)

Profiil on **vaade detaili sellelt küljelt, mille väljapoole normaal vaatab detaili enda koordinaadistikus ÜLES**: normaali esimene
nullist erinev komponent järjekorras z, y, x (tolerants 1e-6) on positiivne (`view_direction` failis `sheet_step.py`). Reegel sõltub
ainult geomeetriast – mitte sellest, kumb tahk on suurem või tuleb failis esimesena –, seega:

* sama asümmeetrilise plaadi joonis on alati sama (enne valiti „esimene suurim tasapinnaline tahk”, mis oli 132 failist 116-l altvaade
  ja seega joonise peegelpilt);
* vasak / parem paar jääb vasakuks / paremaks ka siis, kui ühel plaadil on ühel küljel graveering (siis muutus väiksem tahk ja paar
  kaotas käelisuse või kaks peegelpilti liideti ühele reale);
* 132 STEP + sama nimega DXF paaril on DXF CAD-i „+z vaade”: kõik 43 asümmeetrilist plaati sobivad joonisega ilma peegeldamata
  (rasterkontroll 600 × 600, 4 pööret; enne parandust sobis 34 ainult peegeldatult). Kaks paari ei sobi kumbagi moodi: teine versioon /
  DXF-ist puuduvad augud, ja plaat-või-latt 30 mm, mille DXF on külgvaade.

Ümberpööratud (x-telje ümber 180°) plaadi vaade ülalt on esialgse peegelpilt – see on õige: detail on füüsiliselt sama, aga tema
„ülemine” külg on teine. Peegelpaari (`…m`, `mirror_of_key`) ei liideta endiselt kunagi. 2D pinnal (`surface_face`) kehtib sama reegel.
Tunnuse küljed (`features[].side`) järgivad vaadet: graveering plaadi alumisel küljel on „bottom”, ümberpööratud plaadil „top”.

## Piirid

* Ainult lamedad detailid lähevad kalkulatsiooni; painutatud detaili jaoks impordi lahtilõigatud DXF; toru / profiil: toetus tulemas.
* 2D pindmudelil (näopind ilma ruumalata) on kontuur, kuid paksust ei ole: kasutatakse valitud paksust ja hoiatatakse.
* Plaat või latt: paksud (t ≥ 25 mm) ja kitsad ristlõiked (laius / paksus < 3) saavad hoiatuse.
* STEP-fail, mis algab UTF-8 baidijärje märgiga (BOM; OpenCascade seda ei võta), loetakse ajutisest koopiast ilma märgita (koopia
  kustutatakse). Katkenud, tühi või mitte-STEP fail annab faili veateate „not a readable STEP file (damaged, truncated or not STEP …)”,
  mille Calculaator näitab eesti / inglise keeles („fail on vigane, katkenud või ei ole STEP-fail”); partii jätkub.
* **STEP-rea ja sama nimega DXF-rea võrdlus** (131 lamedat paari kalkulatsiooni lehe koodiga, kliendi andmed, 07.10.2026): **geomeetria
  ühtib** (paksus 130 / 131, pindala 129, ümbrismõõt 128, kuju kattub rasteriga 130 / 131). **Rea lõikepikkus ja torked** ühtivad DXF-i reaga
  ainult **65 / 131** paaril (49,6 %): 63 paaril on DXF-is avatud märgistus- ja abijooned (kokku 612, mediaan 8 detaili kohta), mida DXF-i
  import loeb lõikeks ja mida STEP-is ei ole. Neil paaridel on DXF-i lõikepikkus 11,0 % (mediaan, suurim 18,5 %) suurem, torkeid
  rohkem ja STEP-rea lõikeaeg 15,9 % (mediaan, suurim 36,5 %) väiksem; pärast DXF-i avatud joonte mahavõtmist ühtivad kõik mõõdikud 127 / 131
  (96,9 %). Seega ei ole „97 % ühtib kõigis mõõdikutes” rea tase: see mõõdik oli suurim suletud kontuur aukudega. Märgistusjooni STEP-ist ei
  tule; märge on aknas „STEP-i detailid” ja veerus „Import” („märgistus lisa vajadusel käsitsi”). Lahtine omaniku küsimus: kas DXF-i
  märgistus- ja abijooned peaksid üldse lõikeks lugema (praegu loevad, DXF-i import ei muutu)? STEP ja DXF võivad erineda ka seetõttu, et
  DXF on teise versiooni joonis või külgvaade.
* OCCT 8.0.1 on uus: versioon on fikseeritud; uuenda ainult siis, kui sünteetilised testid ja DXF-ristkontroll läbivad.

## Litsentsid ja atribuut

* **Open CASCADE Technology (OCCT)** – LGPL-2.1 koos „Open CASCADE exception” erandiga (https://dev.opencascade.org/resources/licensing).
* **OCP** (`cadquery-ocp-novtk`, `cadquery-ocp-proxy`) – Apache-2.0 (PyPI metaandmed). OCP ratas ei sisalda litsentsifaile ja
  pakib kaasa OCCT DLL-id ning kolmanda osapoole teeke (FreeImage, LibRaw, freetype, libtiff, libpng, libjpeg, lcms2, OpenEXR,
  libwebp, zstd, zlib jt). **Calculaator ei levita OCP-d**: `Setup-Import.cmd step` laseb selle paigaldada `pip`-il kasutaja arvutisse;
  ratastekausta (offline) jagamisel tuleb nende teekide litsentsid enne üle vaadata.
* `numpy` – BSD-3-Clause (litsentsid ratta sees).
* `sheet_step.py` kasutab XCAF-i lugemise, nimede ja päise töötlemise ning paksuse leidmise (vastasnäopaari) ideid, mis on
  võetud Vares_TubeCalc `web_port\step_spike\tubestep.py`-st (kirjutatud ümber, väikesed funktsioonid; viide ka faili päises).
* „Programmi info” aknas on kolmanda osapoole märkus OCCT / OCP kohta.

## Teadaolevad paigaldusriskid

* **Tee pikkus**: OCP DLL-ide laadimine ebaõnnestub („The filename or extension is too long”), kui virtuaalkeskkonna tee on väga pikk
  (mõõdetud 06.10.2026 ~230 märgi pikkuse teega). Tavapärane tee `%LOCALAPPDATA%\Calculaator\import-runtime` on lühike; `Setup-Import.cmd step`
  tuvastab sellise vea `worker.py --check` käsuga ja teatab ebaõnnestumisest.
* Kontrollimata: Python 3.13 (cp313 ratas), puhas arvuti, AppLocker / viirusetõrje; esimene proov Jüri arvutis on vajalik.
