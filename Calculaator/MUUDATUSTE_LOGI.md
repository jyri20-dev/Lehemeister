## 2.7.37 — 26.12.2026

Monitori xlsx nagu TruTopsi näidis ja Pistik avab xlsx-i (Jüri 26.12.2026, TruTops Calculate'i näidisfail: „siin näidis, kas siin saad andmed”; „annab mulle vajaliku faili”).

- **Monitori xlsx veerg B on praak %, mitte lehe kaal** (`MonitorSheetWriter.Write`). TruTops Calculate kirjutab „Part group” rea veergu B oma „Waste” protsendi ja endine pistik loeb selle protsendina (materjali kogus = netokaal / ((100 − B) / 100)). Tõendid: Jüri näidisfailis on 20 mm terasel 39,70 … 19,60 (lehe kaal oleks sadu kg); TruTops Calculate'i aknas näidisdetailil Waste 92,7 % = 1 − netopind / materjalikulu ja Material weight = netokaal / (1 − Waste). Kuni 2.7.36 kirjutas Calculaator sinna täislehe kaalu (otsus 08.11 / 28.10, mis tugines näidise „86,50” lugemisele kaaluna) – endine pistik oleks sellest arvutanud vale materjali koguse (üle 100 kg lehe korral negatiivse). Arv on üks masina ja materjali kohta, kuluga kaalutud: 100 × (1 − Σ detailide netokaal / Σ lehtede materjalikulu) – sama, mida kasutab Pistiku vaade; nii annab pistiku tsüklitega kaalutud keskmine täpselt selle ja materjaliridade summa on lehtede kulu.
- **Jäägireegel jõuab nüüd eksporti:** `NestingXlsxExportService.Prepare` ja Kalkulatsiooni Exceli Monitori leht annavad tööle Nestingu lehe jäägi äralõike reegli (`job.Trim = NestTrimState.For(sheets)`; partiil oma salvestatud reegel). Enne jäi see määramata, nii et ka 2.7.36 Pistiku vaade arvutas praagi täislehe järgi, kuigi logi lubas jäägireeglit.
- **„Pistik: ava Monitori xlsx…”** (Ekspordi menüü, `PistikExcel`): avab valmis faili (TruTops Calculate'i või Calculaatori kirjutatud, leht „Table p. 1”) Pistiku aknas – eelkontroll ja saatmine ilma paigutuseta. Loeb nagu endine pistik: lehtede read (töökeskus, materjal, praak %, lehtede arv), detailiread (nimi, operatsioon, tükiaeg, materjal, netokaal, kogus, klient veerust H); arvud teksti või arvuna, koma või punktiga; tühi rida lõpetab; vigane rida on viga koos rea numbriga. Kliendi nimi failist läheb otsingusse. Kaal 0 loetakse 0,01 kg-ks koos märkusega (nagu endine pistik); üle 60 % praak ja tühja rea järel välja jäänud read tulevad märkusena. **Calculaatori vanema versiooni fail** (kuni 2.7.36, veerus B lehe kaal): uus kirjutaja märgistab faili (töövihiku omadus `CalculaatorPartGroupB`); märgiseta faili, kus iga leherea C = 1, avamisel küsitakse üle ja aknas on hoiatus (ka TruTopsi fail, kus iga paigutus on üks leht – teadlikult ohutu pool). Tuhandeeraldaja kujuga tekstarv („1.000”) on viga, mitte vaikne 1,0.
- Ekspordi olekurida ja Kalkulatsiooni Exceli hoiatused näitavad ka veeru B praagi märkusi (`MonitorSheetResult.ScrapNotes`: praak üle 60 %, kulu ei saa arvutada). Veebiserveri xlsx seab jäägireegli töö enda valikust.
- Leht „Nesting” (Kalkulatsiooni Excel) ja Nestingu lehe kohtspikrid ütlevad nüüd, et Monitori veerg B on sama praak, mitte lehe kaal.
- Testid: `tests/Monitor.Export` – veeru B kontrollid praagi protsendiks (87,75; jäägireegliga väiksem; 10 mm lehel 99,56, mitte 353,25), ring „Calculaatori xlsx → Pistiku sisend = otse paigutusest” TruTopsi kujuga väljamõeldud fail, vanema versiooni kujuga fail, tuhandeeraldaja ja praagi märkus (12 uut kontrolli); kuldfailides muutus ainult veerg B (6 rida); `tests/Workspace` selgituse tekst. Jüri näidisfailiga proovitud kohapeal (fail ei ole repos): 6 leherida, 9 detailirida, arvutus ilma vigadeta.
- Proovimata: päris Monitor ja päris Windowsi failidialoog.

## 2.7.36 — 26.12.2026

Pistik Calculaatoris (Jüri 26.12.2026: „Vaata E:\ pistik, ja lisa need või selle funksioon ka kohe sinna calculaatorisse, oleks eraldi see pistik”; „kasuta mon testkeskkonda”).

- **Uus vaade „Pistik”** (Ekspordi menüü „Pistik: artiklid ja operatsioonid Monitori…”, `PistikDialog`): teeb ühes aknas selle, mis seni käis kolmes kohas (xlsx → pistiku programm → Monitor). Iga detaili kohta luuakse Monitoris artikkel koos ettevalmistusega: operatsioonid ja ajad, materjalirida, kaal, planeerimisinfo, joonised revisjoni all; kõik lähevad ühele uuele pakkumisele. „Kontrolli” ainult loeb (töökeskused, materjali artikkel kirjelduse järgi, ühik, failitee, joonised kliendi kaustast, kas sama kirjeldusega artikkel on juba olemas); midagi ei looda enne nuppu „Saada Monitori”.
- **Arvutus on täpselt endise pistiku oma** (`PistikCalculator`; endine: Finest-pistik-yhendus 1.2.3): praak % = Σ(praak × lehed) / Σ lehed; masina seadistusaeg = käivitusaeg + (lehti − 1) × lehe vahetuse aeg; materjali kogus = netokaal / ((100 − praak) / 100); jagatava töökeskuse seadistusaeg jagatakse detailide vahel kaalu järgi; artiklinumber = kliendi 4 tähte + yymmdd + tööjaama täht + päeva loendur. Võrdlus endise pistiku arvutusega 300 juhusliku tööga (8952 operatsioonirida): 0 erinevust.
- **Praak % tuleb paigutusest:** masina ja materjali kohta üks arv, 100 × (1 − Σ lehtedel olevate detailide netokaal / Σ lehtede materjalikulu), kordused arvesse võetud (`MonitorSheetWriter.ToPistikInput`). Materjalikulu on sama, mida näitab Nestingu leht: jäägireegliga ainult kuluv osa (lattu tagasi minev jääk ei ole selle töö kulu), reeglita täisleht – nii on detailide materjaliridade summa lehtede kulu ka siis, kui lehed kuluvad eri palju. Üle 60 % praagiga leht tuleb aknasse märkusena (pooltühi leht läheks tervikuna detailide kuluks). Paigutuseta töö: praak 0 % ja märkus. Alla 0,005 kg detail saab kaaluks 0,01 kg ja märkuse.
- **Seaded** (`PistikSettings`, fail `%LOCALAPPDATA%\FinestSteelCalculator\pistik.json`; muudetavad akna jaotises „Pistiku seaded”): töökeskuste tabel endise `config.json` väärtustega (15 töökeskust), ühiku kood, revisjon, jooniste kaust, failitee kirjeldus, partii reegel, tööjaama täht, päeva loendur. **Tööjaama täht on vaikimisi määramata ja tuleb enne esimest saatmist valida** (endine pistik kasutab oma arvutis tähte C; sama täht annaks samal päeval samale kliendile sama artiklinumbri). Eelkontroll vaatab lisaks, et ükski uus artiklinumber ei oleks Monitoris juba olemas. Ühendus (server, ettevõte, kasutaja, parool) on nagu enne Seadete vahekaardil „Monitor ERP”.
- **Testkeskkond:** ettevõtte number võib olla andmebaasi koopia kujul `001_1.1` (enne lubati ainult `001.1`). Aken näitab alati, kuhu saadetakse („TESTKESKKOND …” või „PÄRIS ETTEVÕTE …” koos Monitorist loetud nimega); päris ettevõttes küsitakse enne saatmist üle (vaikimisi Ei).
- **Erinevused endisest pistikust (meelega):** kaaluta detail, kogus 0, praak 100 % või üle ning sama nimi kahe eri materjaliga on viga (endine saatis vaikselt valed arvud); sertifikaati kontrollitakse sõrmejälje järgi (endine ei kontrollinud); kui saatmine katkeb (artikli, operatsiooni, materjalirea või pakkumise rea viga), ütleb logi täpselt, mis on Monitoris juba loodud (kui Monitor loomise käsule ei vastanud, siis et kirje VÕIB olemas olla); see jääb aknas järgmise kontrolli ajal leidude ette ja põhiakna olekureale ka siis, kui hilisem katse õnnestus; kaalu, planeerimisinfo ja jooniste linkimise viga on hoiatus ja saatmine jätkub (nagu endisel); artiklinumbrid loetakse kasutatuks saatmise alguses; testkeskkonda saatmise järel laojääke kasutatuks ei pakuta.
- **Leid Monitori xlsx kohta (EI OLE selles versioonis muudetud – ootab Jüri otsust):** „Part group” rea veerg B on TruTops Calculate'i failides praak % (endine pistik loeb seda nii: `scrap_percentage`; päris failides 8 mm ja 10 mm terasel 14,80 ja 10,40 – lehe kaal see olla ei saa). Calculaatori xlsx kirjutab sinna täislehe kaalu kg. Endine pistik arvutaks sellest vale materjali koguse (üle 100 kg lehe korral negatiivse). Uus Pistiku vaade xlsx-i ei kasuta ja arvutab praagi ise.
- Testid: `tests/Monitor.Api` uus fail `PistikChecks.cs` (53 kontrolli: käsitsi arvutatud näide, vead, joonised kaustast, eelkontroll ja saatmise järjekord ning kehad võltsserveriga, hoiatusega jätkamine, katkemine, seaded); `tests/Monitor.Export` 8 uut kontrolli (praak paigutusest jäägireegliga ja ilma, materjaliridade summa = kulu, väike kaal, paigutuseta töö); `Ui.Smoke` uus jaotis `Pistik2736Smoke` (17 kontrolli, aken võltsserveriga: testkeskkonna silt, read, saatmine, katkenud saatmine ja uued numbrid, määramata tööjaama täht, päris ettevõtte küsimus). Päris Monitoris proovimata – esimene proov testettevõttes `001_1.1`.

## 2.7.35 — 26.12.2026

Viitejooned ja mitme detailiga lõikefail (Jüri 26.12.2026: „vaata et loeks ilusti detaili, vajadusel puhasta; calculaatori puhul on tähtis avade arv ja kontuur milline on, saaks selle alusel hinna teha”).

- **Viitejoon jäetakse lõikest välja** (`DxfLeaderPolicy`), kahel kitsal juhul: (1) **viide detailile** – üks või kaks sirget lõiku, üks ots puutub suletud välispiiri, vaba ots on igast servast selgelt eemal ja vaba otsaga lõigu (riiuli) juures on tekst („2 tk 3 mm”); (2) **tekstialune joon** – üks horisontaalne kuni 150 mm joon teksti all, mis ühtegi detaili ei puuduta. Enne peatas selline joon faili („välispiir ei ole suletud”: DXF otse lugedes blokeeritud, puhastajas oranž). Välja jäetud joonte arv on impordi märkuses („Viitejooned (N tk) … jäeti lõikest välja”); viide ei lähe lõikepikkusesse ega torgete arvu. Välja EI jäeta midagi, mis võib olla detaili osa: joon ilma tekstita; joon, mis läheb detaili sisse; kaar; kolme või enama lõiguga ahel; sakk, mille ots jääb serva lähedale; lahtine detail, mille nimi on kõrvale kirjutatud; kaks paralleelset joont; joon, mille ots on teise lahtise joone otsa lähedal. Suletud kontuurid peavad ilma nende joonteta jääma täpselt samaks, muidu ei muudeta midagi.
- **Mitu detaili koos tekstidega on lõikefail:** 2.7.34 jättis mitme välispiiriga joonise kasutaja vaadata, kui joonisel oli mõõte või tekste. Nüüd ei ole tekstid üksi põhjus; põhjus on mõõdud (joonis, mitte lõikefail) või **projektsioon**: auguta õhuke kuju (keskmine paksus kuni 30 mm, ka painutatud serva L-kujuline külgvaade), mille ulatus ühel teljel jääb teise kontuuri ulatuse sisse (vahe kuni 2 mm või 1 %) – plaadi alla või kõrvale joonistatud külg- või lõikevaade. See püüab kinni ka kaks vaadet ilma ühegi mõõdu ja tekstita, mis 2.7.34-s läks rohelisena sisse. Kõrvalmõju: detaili kõrval samal joonel olev kitsas riba (kuni 30 mm) jääb kasutaja vaadata.
- Proov samade 81 Z:-ketta failiga: DWG-dest ise selgeks 12/34 (2.7.34: 9/34, enne 2/34), DXF 42/47.
- Testid: `DrawingPrep.Regression` uus jaotis `DwgLeaderChecks` (12 kontrolli, väljamõeldud joonised).

## 2.7.34 — 26.12.2026

Laaditud joonised puhastatakse ise (Jüri 26.12.2026: „proovisin laadida calculaatorisse jooniseid see peaks automaatselt need puhastama aga ta ei teinud seda”; „võta Z:-lt suvalisi jooniseid prooviks, et ta puhastaks ja teeks paigutused automaatselt”).

- **Konstruktsiooniprogrammi eksport loetakse plokkide järgi** (`StructuredExportReducer`): joonisel, kus iga objekt on omas nimelises plokis („Part-… - vaade”, „Bolt-…”, „StraightDimension-…”, „Mark-…”) ja ühes failis on mitu vaadet, võetakse detail otse sellest, mida fail ise ütleb – põhivaate (suurima detailiga vaate) väliskontuur ja avad. Mõõdud, märgised, keskristid, peitjooned ja teised vaated jäävad välja; mõõtkava tuleb sama vaate mõõtudest (näidatud arv ÷ mõõtjoone pikkus). Detaili sisse jääv joon (serv või paindejoon) jääb lõikekontuurist välja ja see on tulemuse lahtris kirjas. Enne andis selline fail rea „VAJAB KONTUURIDE VALIKUT” ja avas käsitsi ülevaatuse. Kui plokkide järgi ei ole üheselt selge (mitu detailiplokki vaates, joon läbib ava, detailist väljas kinnine kuju, muu objekt kui joon, kaar või ring), ei arvata midagi: kehtib senine tee ja küsimus kasutajale. Sama ülesehitusega DXF läheb „Lisa CAD” alt samuti puhastajasse, mitte otse tabelisse.
- **Joonise ühik on alati mm ka puhastajas** (sama otsus mis 08.11 DXF-i kohta): päise „toll” ($INSUNITS = 1, vanade AutoCAD-i jooniste vaikeseade) ja ühikuta fail loetakse millimeetritena, kui suurus sobib (5–12000). Enne oli selline rida punane „MÕÕTKAVA TEADMATA, sisesta laius”. Ühiku saab tabeli veerust endiselt muuta (cm, m, in); muu ühikuga fail (cm, m) ja sobimatu suurus jäävad kasutaja sisestada.
- **Puhas detailijoonis on roheline** (`DrawingGeometryConfidence.IsPlainPartDrawing`, `ScaleSettled`): kui joonisel ei ole midagi peale detailide – kõik suletud kontuurid on valitud, lugeja ei jätnud kõrvale lahtisi jooni, ristuvaid kontuure, 3D-objekte ega muid objekte ja midagi ei arvatud –, siis ei peata rida enam ei raami puudumine ega see, et mõõtkava ×1 tuleb faili ühikust (või joonise vähesed mõõdud ütlevad sama ×1). See muudab 21.10 otsust (raamita DWG ja ühikuta joonis = oranž) ainult sellise puhta joonise jaoks; raamita joonis, kust midagi kõrvale jäi, on oranž nagu enne.
- **„Lisa CAD” võtab selged failid kohe:** pärast analüüsi märgitakse kasutatavad read ise; kui ükski fail otsust ei vaja, lähevad detailid kalkulatsiooni ilma käsitsi kinnitamata ja aken sulgub (logis rida „Kõik N faili on selged”). Kui mõni rida vajab otsust, jääb aken lahti ainult nende pärast.
- Mis jääb kasutaja otsustada nagu enne: mitu sarnast vaadet, ristuvad kontuurid, lahtised jooned detaili kõrval (ka viitejooned – programm ei tea, kas see on viide või lahtine kontuur), 3D-objektid, raamiga joonis, kust vaateid kõrvale jäeti, mõõtkava, mis ei ole ×1.
- **Mis EI lähe ise roheliseks (teise kontrollija leiud, parandatud enne väljaandmist):** plokkidest võetud detail, mille seest jäi joon välja (võib olla paine), millel on peitjooni (teise külje serv, faas, allapoole painutatud serv) või mille välismõõtu joonise mõõtude seas ei ole – rida on kollane „KONTROLLI”, ülevaatuse akent ise ei avata, kasutaja loeb ja märgib; mitme välispiiriga joonis, millel on mõõte või tekste (võivad olla ühe detaili vaated); „eeldatud ×1”, kui joonisel on mõõte, millest tõendit ei saadud; paberi küljesuhtega ristkülik, mille sees on kõik muu (võib olla leheraam). Plokkide tee loobub (senine tee), kui piirikäik ei sulgu või väliskontuur ei kata kogu detaili (ava ei tohi kaduda, väljalõige ei tohi saada detailiks); ahelmõõt ei ole mõõtkava tõend; plokkidega ekspordiks loetakse ainult fail, kus plokk on mudeliruumi paigutatud. Plokkidega eksport, millest plokkide järgi detaili ei saadud, ei ole ka üldise puhastaja jaoks „puhas detailijoonis” (`structured_failed`): selle vaated läheksid muidu detailidena kaasa.
- Proov päris joonistega (Z:-ketas, 81 juhuslikku faili 9 kliendi kaustast, ainult lugemine; faile reposse ei pandud): DWG-dest sai ise selgeks 9/34 (enne 2/34), DXF-idest 42/47; kontuurid vaadati pildilt üle. Selgeks saanud failide detailid (2 tk igaüht) paigutati lehtedele 3000 × 1500: 140/140 paigas, paigutuse kontrollis 0 viga.
- Testid: `DrawingPrep.Regression` uus jaotis `DwgBlockExportChecks` (väljamõeldud plokkidega joonised: DWG ja DXF, mõõtkava mõõtudest, mõõtudeta, kaitsed) ja uuendatud T4 (tolli päis); `Ui.Smoke` uus `DwgBlocks2734Smoke` (roheline rida, ülevaatust ei pakuta, „Märgi kõik” võtab kaasa, inglise keel).

## 2.7.33 — 26.12.2026

Calculaator Lehemeistri sees (Jüri 25.–26.12.2026: „vaata ka see calculaator üle et saaks selle ka korda”, „peab kujunusega olema ka sama nagu on Lehemeister ei tohi teistvärvi olla ega midagi”).

- **Sama välimus nagu Lehemeistril:** mõlema teema värvid (`Themes/Theme.Palette.Light.xaml`, `Theme.Palette.Dark.xaml`) on Lehemeistri `AppTheme` värvid: neutraalne taust, üks sinine rõhuvärv, tumedas mustjashall. Nurgad on kandilised, pealkirjad lausekirjas (mitte suurtähtedes), vahekaardid ja lehtede nupud nagu Lehemeistri lindil, dialoogi põhinupp täidetud. Lehemeistri aknas tuleb hele/tume vaade Lehemeistrilt (`App.OpenEmbedded(…, darkTheme)`, `ThemeService.HostTheme`), oma teemanuppu, kella ja „DXF korrastaja” nuppu ei näidata. Eraldi käivitatud Calculaatoris on need alles.
- **Impordiaknas valitud materjal jääb täpselt selleks:** kuvanimi „S355” katab mitut laoartiklit (S355 JR, S355 J2 …) ja programm hoidis alles ainult kuvanime, seega läks valitud „3,0 S355 J2” ridadele ja Monitori artiklina „3,0 S355 JR”. Nüüd hoitakse valitud kirje võtit (`SharedState.SelectedMaterialKey`, projektifailis `SelectedMaterialKey`, partiidel oma) ja sama kuvanimega kirjete seast võetakse see (`MaterialSelection.Ranked`); paksuse vahetusel jääb sama täpne mark. Vanad projektifailid avanevad nagu enne. „Muuda materjali…” ja „Muuda pinki…” võrdlevad samuti täpset kirjet: S355 J2 detail ei lähe enam S355 JR partiisse. Kui kahel partiil on sama kuvanimi, aga eri laokirje, näitab nimekiri täpset marki.
- **Kriipsjoon ei ole lõige:** puhastatud joonistel on paindejooned kollase või rohelise kriipsjoonena kihil, mille nimi paindele ei viita; need läksid lõikepikkusesse ja torgete arvu. Nüüd otsustab joonetüüp (`DxfLinetypePolicy`), kui detaili väliskuju ilma nende joonteta samaks jääb; kriipsjoonega joonistatud väliskontuur loetakse nagu enne. Kriipsjoonega kinnine kontuur detaili sees jääb samuti lõikest välja, aga selle kohta tuleb hoiatus (`DASHED_CONTOUR`): see võib olla vale joonetüübiga ava.
- **Mitme detailiga DXF:** lõikepikkus sisaldab ka avasid (enne ainult välispiiri, aeg tuli liiga väike) ja ka avadeta detailid saavad oma nime.
- **Monitori fail puuduvate andmetega:** kui mõnel real puudub aeg, kaal, kogus, materjal või masina kood, küsitakse seda ENNE faili kirjutamist (`MonitorDataGate`, vaikimisi „Ei”), mitte alles hoiatusena pärast. „Ära küsi lõppkontrolli kinnitust” jätab ära kinnituse, kuid mitte vead.
- **Pooleli töö ei kao:** salvestamata töö kirjutatakse kord minutis taastefaili (`%LOCALAPPDATA%\FinestSteelCalculator\Pooleli`). Kui programm või arvuti lõpetab ootamatult, pakub järgmine avamine „Eelmine töö jäi salvestamata” → Taasta. Taastamata jäetud töö jääb kausta „Pooleli\varem” (viimased 10). Menüü Fail → „Taasta salvestamata töö…”. Windowsi sulgemisel ja programmi taaskäivitusel (vaade, keel, uuendus) jääb taastefail alles. Taastamist pakutakse alles siis, kui masinad ja materjalid on laetud.
- **Pakkumise laadimine taastab materjali:** ühe partiiga pakkumise avamisel jäi valituks varasem materjal ja mark tühjaks, kuigi aken ütles „Masin ja materjal taastatud”. Nüüd tuleb pakkumise täpne laokirje; kui seda materjalide tabelis enam ei ole, öeldakse see välja.
- **Avatud pakkumise hind jääb samaks:** pakkumine hoidis alles ainult mõõdud, seega avanes detail tühja ristkülikuna ühe torkega ja uus pakkumine tuli odavam (100 avaga plaat: 8,28 € asemel 5,55 €). Nüüd on rea juures detail tervikuna (`Services/QuotePart.cs`: torked, kontuurid, graveering, operatsioonid) ning ühe partiiga pakkumisel ka gaas ja töökava; avamisel tuleb pakkumise klient. Varem salvestatud pakkumist avades öeldakse, et avade arv puudub ja hind võib tulla väiksem. Üksiku väga suure detaili kontuurid (pakitult üle 300 000 märgi) jäävad pakkumisest välja ja see öeldakse samuti.
- **Pakkumiste leht:** nupp „Ava kalkulatsioonis” on alati nähtav (madalal ekraanil jäi see akna alt välja) ja kuupäev on kohalikus ajas (enne 2–3 tundi vähem).
- **Vase ja messingu tihedus:** materjalitabelis on vasel ja messingul terase tihedus 7,85 g/cm³ (peaks olema umbes 8,93 ja 8,44), seega on kaal ja kilohinnast arvutatud hind vasel umbes 12 % ja messingul 7 % liiga väikesed. Tabelit programm ise ei muuda: lõppkontroll hoiatab (H25) ja Seaded → Materjalid näitab need read ning nupp „Paranda tihedus…” kirjutab õiged väärtused, jättes vanast tabelist varukoopia.
- **Salvestamine:** Ctrl+S salvestab juba avatud projekti samasse faili (enne küsis iga kord nime), „Salvesta uue nimega…” on eraldi. Fail kirjutatakse tervikuna: katkestus ei riku eelmist seisu. Projekti avamine, uus projekt ja Lehemeistri sulgemine küsivad Salvesta / Jätka / Tühista ainult siis, kui on salvestamata muudatusi (enne kadus ühe partiiga töö projekti avamisel küsimata). Ka pakkumise laadimine ja ühise töö avamine küsivad salvestamata töö korral; laaditud pakkumine ei ole enam eelmise projektifailiga seotud (Ctrl+S küsib nime). Teise partii avamine ei ole muudatus. Väljale kirjutatud arv (kogus, komplektid, klient) kehtib ka ilma Enterita: Ctrl+S, Fail-menüü ja sulgemine võtavad selle kaasa (enne jäi faili vana kogus).
- **Klahvid Lehemeistri sees:** Enter kogusel avas Lehemeistri Abi akna ja Tab viis kalkulaatorist välja; nüüd jäävad klahvid kalkulaatorile ja vaate avamisel on fookus kohe seal.
- **Nestimata partii reeglid:** ilma paigutuseta partii vahe, servavaru, pööramine ja lehed tulevad partiid või projekti avades sellest partiist, mitte eelmiselt avatult.

## 2.7.32 — 27.10.2026

Tehtud 2.7.31 peale, Lehe kiri „Calculaatori muudatused v1” (26.10) tervikuna: üks tööala „Calculaator” (kalkulatsioon + nesting), lohistusala ja impordiaken (töökava, materjal otsinguga, gaas), automaatne nesting, detailide nimekiri operatsioonidega ja Alt+G, lehtede nimekiri (materjal, pikkus, laius, lehti) ja mõõdu hüpikaken, vahekaardid Reeglid | Detaili info | Kasutus, ladumise suund, pikem külg piki lehte, jäägi arvestus (trimoff); lisaks korrastaja kaust paksuste ja materjalide kaupa, materjalide nimed, paksus „Automaatne”, partiid materjali ja paksuse kaupa ning korrastaja materjalikaustade tuvastus. Versiooninumber eristab uue tööala vanast 2.7.31 ehitusest.

- **PDF-i, SVG ja DXF-i eelvaate lugemine ilma PyMuPDF-ita (Laur 03.12.2026):** PyMuPDF on AGPL-litsentsiga, seda enam ei kasutata. PDF: joonistus- ja tekstiandmed loeb pdfminer.six (MIT), lehe pildi joonistab PDFium (pypdfium2, BSD/Apache); SVG loetakse otse svgelements'iga (MIT), mitte PDF-iks teisendades; DXF-i originaali eelvaade tuleb ezdxf-i matplotlib'i taustaga. Koordinaadid (pööramata, CropBox-i suhtes, y alla, /UserUnit) jäävad samaks. Uus moodul `tools/drawing_import/document_pdf.py`. Microsofti `msvcp140.dll` app-local kaasapanek (`vc-runtime.lock.json`, `Add-VcRuntime.ps1`, NOTICE) eemaldati: seda vajas ainult PyMuPDF; `Test-VcRuntime.ps1` kontrollib edasi, et ükski moodul süsteemi `msvcp140.dll`-i ei vaja. Käivituskontrolli teade „Visual C++ käitusteek puudub” on nüüd üldine „impordimootori DLL-fail puudub või on blokeeritud”. Testide PDF-id teeb reportlab + pypdf (`tests/drawing_import/pdf_fixtures.py`, `requirements-test.txt`). Tekstiploki nelinurga kõrgus on nüüd PDF-i fondi em-kast (varem MuPDF-i fondi ülemine serv), seetõttu muutusid kahe testi oodatud arvud.
- **Perforeeritud leht P-RL-005 ei jookse enam kokku, nesting kiirem ja täpsem (Jüri 18.11):** P-RL-005.DXF (1209 × 1637 mm, 21 513 ava Ø6, 624 614 tippu) – nestingu lõuendile läks iga detail kõigi 21 531 kontuuriga (ja iga hiire liigutusega ehitati see uuesti tabamuse kontrolliks), WPF-i joonistus jäi seisma. Nüüd joonistatakse ainult nähtav: alla 0,8 px avad jäävad joonisest välja, väikesed avad vähemate tippudega, lehe kohta kuni 6000 kontuuri / 150 000 tippu (suumides tulevad avad tagasi; märkus lõuendil „Joonis lihtsustatud: N väikest ava peidetud”), geomeetria vahemälus; lehe pisipildil sama. Nesting, kontroll, lõikeaeg ja eksport kasutavad alati kõiki avasid. Aukude sügavuse arvutus (kas kontuur on teise sees) käis kõigi paaride kaupa – P-RL-005-ga 23,7 s, kaks korda ühe nestingu kohta (avadega nesting 51 s); nüüd kastide ruudustikuga 0,27 s (kogu nesting 9 s). Nurga sobivuse kontroll kasutab välisserva (1° sammuga avadega detailil oli 360 × 0,27 s). **Kiire nesting mitme tüübiga:** pärast ühe tüübi lehti üks mootori otsing kõigi eksemplaridega ja kõigi lubatud nurkadega alles jäänud ajast; parem tulemus asendab. Päris mootoriga mõõdetud: paneelid 14×520 + 9×640 6 → 5 lehte (7,6 → 5,2 s), 25+25 suurt paneeli 12 → 10 lehte (7,8 → 2,8 s), 4×100 segu 6 → 5 lehte, 20 tüüpi L-paneele 22 → 21 lehte, 12×520 + 12×500 praak 10,1 → 8,5 %.
- **Seaded → „Paigutused” (Jüri 18.11):** detailide nimekirja vaade on oma vahekaardil „Paigutused” (Seadete navigatsioonis „Paigutus ja arvutus” all). Mõlemad vaated – **Hübriid (vaikimisi)** ja **Nagu TruTops** – on valitavad kaardid koos eelvaatega, mis näitab sama näidisnimekirja (partii päis pink · materjal ja detailid vs. üks nimekiri, igal real pink ja materjal); valitud kaardil on rõhuvärvi raam ja täpp. Valik salvestub automaatselt ja rakendub kohe. „Üldine ja hinnastamine” vahekaardilt eemaldati vana rippmenüü; settings.json `parts_list_view` on sama.
- **Litsentsiteenus 1.4.3 (Jüri 09.11):** DSM-i kontoga sisenemine lubab täpitähtedega kasutajanime (nt „jüri”) – 1.4.2 lükkas selle tagasi („Administraator: ei”, „DSM-i kasutajanimi ei sobi”); keelatud on ainult juht- ja shelli erimärgid. Ühenduse kontroll näitab nime täpitähtedega.
- **Litsentsiteenus 1.4.2 (Jüri 09.11):** DSM-i aknas laaditakse alati uus `admin.js`/`styles.css` (`?v=1.4.2`) – 1.4.1 järel jäi brauserisse vana leht ja DSM-i kontoga sisenemist polnud näha.
- **Litsentsiteenuse NAS-i pakett 1.4.1 – DSM-i kontoga sisenemine, 403 parandus ja ühenduse kontroll (Jüri 09.11):** 1.4.0-s andis „Saada kontrollkood” DSM-i aknas „Päring ebaõnnestus (403)”. Nüüd siseneb kinnitatud DSM-i administraator ilma meilikoodita (api.cgi `/dsm/session` → teenuse `/owner/dsm` juhusliku silla saladusega `var/secrets/dsm_bridge.txt`, tavaline 30-minutiline seanss „DSM: kasutaja”, logi `owner-login-audit.jsonl`); lukus võtmehoidla korral avaneb kohe parooli väli. api.cgi loeb keha enne DSM-i kontrolli, käivitab authenticate.cgi GET-ina, vastab alati HTTP 200 + `X-Calc-Status`; kui DSM blokeerib POST-i, kasutab leht GET-tunnelit (kuni 6 KB). Sisselogimise lehel „Ühenduse kontroll” (`/dsm/diag`, POST-proov `/dsm/ping`); veateade näitab, kas vastas paketi skript või DSM-i veebiserver. Testid: api.cgi 228, LicenseServer 76, paketiskriptid (saladus luuakse, säilib, 600; api.cgi 755).
- **Litsentsiteenuse NAS-i pakett 1.4.0 – haldus DSM-i aknas, töötab QuickConnecti kaudu (Jüri 09.11):** 1.3.0 ikoon andis QuickConnectiga teate „Sorry, this package cannot be accessed when connected via QuickConnect”. Nüüd avab „Calculaator litsents” halduse DSM-i enda aknas (ui/config tüüp `app` + `litsents.js`, iframe /webman/3rdparty/CalculaatorLicense/), päringud käivad DSM-i veebiserveri vahendaja `api.cgi` kaudu: sisse logitud DSM-i administraator (authenticate.cgi + SynoToken, administrators-grupp), ainult halduse marsruudid, keha ≤ 32 KB, edastus NAS-i sees teenusele; halduri meilikood ja võtmehoidla parool jäävad kohustuslikuks. Reverse proxy't halduseks vaja ei ole; „Halduse HTTPS-domeen” on valikuline (Calculaatori arvutitele väljastpoolt kohtvõrku). `admin.js` valib API aadressi ühes kohas (DSM-i sees api.cgi, domeenil otse). Testid: api.cgi 117 kontrolli (dash, sh, bash: autentimata 401, mitte-admin 403, keelatud tee 403, süstimine, POST keha, allalaadimine, oleku edastus).
- **Litsentsiteenuse NAS-i pakett 1.3.0 – ikoon DSM-i peamenüüs, „Ülevaade” ja „Mis on ühendatud” (Jüri 09.11):** uus `Calculaator-License-DS920-1.3.0.spk` (Package Center → Manual Install, uuendab 1.2.0 andmeid ja saladusi säilitades). DSM-i peamenüüsse tekib ikoon „Calculaator litsents” (DSM 7 `dsmuidir`/`ui/config`, tüüp `url`), mis avab halduse paigaldus- või uuendusaknas antud HTTPS-aadressil (uus väli „Halduse HTTPS-aadress”; tühjana avab juhendi; hiljem muudetav uuendusaknas või failis `var/admin_url.txt`). Halduse esimene vaade „Ülevaade”: ühendatud arvutid (nimi, Windowsi kasutaja, versioon, litsents, viimati nähtud, võrgus ≤ 24 h), väljastatud litsentsid olekuga kehtib / aegub ≤ 30 p / aegunud, ootel taotlused, võtmehoidla ja SMTP olek, teenuse versioon ja tööaeg. Calculaator teatab NAS-ile käivitusel ja iga 6 h järel (`POST /licenses/heartbeat`, ainult HTTPS, taustal, vaikib võrguta); server kontrollib litsentsi allkirja ja arvuti seost enne salvestamist (IP- ja arvutipõhine piirang, keha ≤ 8 KB, kuni 2000 kirjet), nimekiri `GET /licenses/devices` ainult haldurile. Teenus ehitatakse NAS-is lähtekoodist (dotnet/sdk:8.0 → aspnet:8.0), kui eelnevalt avaldatud publish-kausta pole. Testid: LicenseServer 50 kontrolli (+24 elusolekuteate kohta), paketiskriptid bashi ja POSIX sh-ga.
- **Jäägiladu – mahalõiked eraldi lehtedeks (Jüri 10.11):** „Mahalõiked võiks saada veel eraldi lehtedele panna” – lehe äralõigatav kasutatav jääk salvestatakse jäägilattu (mõõt, materjal) ja seda saab hiljem nestingus kasutada. **Lattu:** Nestingu „Tulemus” → Aktiivne leht → „Salvesta jääk lattu” ja lehe kaardi paremklõps „Salvesta jääk lattu…” (lubatud ainult siis, kui lehel on kasutatav jääk valitud „Jäägi äralõike” ja jäägi miinimum laiusega, vähemalt 50 mm). Üks lõige = üks riba; kaks lõiget (L-kujuline jääk) ja astmeline = suurim ristkülik ja ülejäänust järgmine suurim, kumbki eraldi laokirje, mõlemad küljed ≥ miinimum laius. Aknas mõõdud (leitud jääk ümardatud alla, ainult vähendada), materjal (fikseeritud), asukoht („riiul 3”) ja kogus = lehe kordus (×N paigutus annab N ühesugust jääki). Kirjel on number J-0001 …, materjali võti, nimi ja paksus, mõõt, kaal (mõõdud × paksus × tihedus), päritolu (töö, partii, lehe nr, aeg, autor), staatus laos / reserveeritud / kasutatud / maha kantud. Sama paigutuse jäägi teine salvestus küsib üle (paigutuse sõrmejälg). **Laost:** Lehe formaadid → „+ Jääk laost…” pakub partii materjali ja paksusega laos olevaid jääke (suurimad ees, number, mõõt, asukoht, päritolu); valitud jääk **reserveeritakse selle töö nimel** (staatus „reserveeritud”, töö nimi + tunnus; teine töö seda ei saa) ja on Lehe formaatides rida „Jääk J-0012 · materjal”, kogus 1 (veerg „Lehti” 0 / 1 või 1 / 1), mõõtu muuta ei saa (ka lehe kaardi „Muuda lehe mõõtu” on laojäägi lehel keelatud ja peamise lehe formaat sellest ei muutu), ✕ eemaldab ja paneb jäägi lattu tagasi. Iga arvutuse algul ja projekti avamisel võrreldakse jääke laoga: kasutatud, maha kantud, kustutatud või teise töö reserveeritud jääk eemaldatakse (üherealine teade). Nesting kasutab jääke **enne täislehti** (jäägikäigud kokku kuni 40 % arvutusajast, iga kuni 20 s, täislehed ülejäänud aja; kiire nesting kokku 10 s; Stopp jäägikäigu ajal lõpetab kohe ja ülejäänud detailid on „peatatud”; jäägikäigu mälupiir või mootori viga on tulemuse hoiatuses): mootoril pole lehtedele koguse piirangut, seega iga jääk (suurim enne) saab oma käigu ühe lehega (mootoris knapsack – üks leht võimalikult täis, `NestRequest.SingleSheet`), sinna mahtunud detailid lahutatakse ja ülejäänud nestitakse tavaliselt täislehtedele (`RemnantFirstNesting`); jäägile lähevad ainult sama materjali võtme ja paksusega detailid (võtmeta jääk ainult võtmeta detailidele), jääk, millele midagi ei mahu, jääb kasutamata. Jäägi leht on lõuendil, kaardil, PDF-is ja XML-is „Jääk J-0012”, kordus alati 1; Monitori failis on lehe mõõt ja kaal jäägi oma (veerg B = jäägi kaal). **Kasutatuks:** Monitori XLSX eksport (ka mitme partiiga) ja „Saada Monitori” küsivad, kas paigutuse laojäägid märkida laos kasutatuks (töö nimega) – vaikimisi **Ei = jäta reserveerituks** (küsitakse järgmisel ekspordil uuesti, kasutatuks märgitud jäägi kohta enam mitte); lisaks nupp/menüü „Märgi jäägid kasutatuks”. Kasutatud jääk kaob kõigi partiide Lehe formaatidest. **Konfliktid:** muudatus saadetakse oodatud versiooniga ja lubatud on ainult õiged üleminekud (kasutatud jääki ei saa uuesti kasutada ega reserveerida, teise töö reserveeringut ei saa kasutada ega vabastada) – muidu 409, mitte „viimane kirjutaja võidab”; võrguta järjekorra muudatus, mis läheb konflikti, jäetakse välja ja sellest öeldakse; vanem server (jäägilao API puudub) jätab järjekorra alles. Selle arvuti laofaili kaitseb lukufail (`remnants.json.lock`) mitme programmi eest. Kasutatud jäägilehe enda jäägi saab kohe uuesti lattu panna (jäägist väiksem jääk). Laojäägid salvestuvad projekti (partii) koos lehe tähisega. **Ladu:** ühise serveri korral NAS-i `shared.sqlite` tabel `remnants` (`GET/POST /api/v1/remnants`, `PUT …/{id}` staatus/asukoht/töö, `DELETE` ainult administraator; sama `/api/web` all) – kõik töökohad näevad sama ladu; võrguta jääb uus jääk ja muudatus järjekorda (`remnants_outbox.json`, saadetakse sama id-ga hiljem) ja ladu näidatakse viimati laetud koopiast. Ilma serverita on ladu selle arvuti failis `remnants.json` (rakenduse andmekaust). Veebis uus vaade **„Jäägiladu”** (nimekiri, filter materjal / paksus / staatus / otsing, asukoha ja staatuse muutmine, kustutamine ainult administraatorile). Testid: tests/Workspace (jäägi ristkülikud iga äralõikega ja miinimum laiusega, sõrmejälg, numbrid, valik, jääkide-ees nesting võltsteenuse ja päris varumootoriga), tests/Nesting.Regression sektsioon remnant-stock (võltslahendaja: knapsack ühe jäägilehega, siis täislehed), tests/Shared.Projects (kohalik ladu, serveri klient, võrguta järjekord), tests/server-remnants.test.cjs (API, õigused, CSRF), tests/web-remnant-views.test.cjs, tests/Ui.Smoke (JaagiladuSmoke). (Jüri 10.11)
- **Partiid detailide nimekirjas, detaili kustutamine ja suum kursori kohale (kiri v2, Jüri 08.11):** päise all olevad partiide (nestide) vahekaardid on vasakusse detailide nimekirja viidud. Seaded → Üldseaded → „Detailide nimekirja vaade”: **Hübriid** (vaikimisi) – iga partii on nimekirjas päis „Star 12 · 8,0 HARDOX450” (alguses nool peidab/näitab partii detailid, täpp = nestingu olek nagu endisel vahekaardil, paremal detailide arv), detailid selle all; detaili valimine nimekirjast avab tema partii ja lehe, kus detail on (detail on lõuendil valitud); päise topeltklõps avab pingi/materjali muutmise akna, parem klõps partii menüü (Muuda pinki / materjali…, Jaga partiideks, Nesti kõik partiid, Uus partii, Eemalda partii). **Nagu TruTops** – üks nimekiri kõigi partiide detailidega, igal real pink ja materjal. Mõlemas vaates Ctrl+Shift+klõps materjalil valib kõik sama materjaliga detailid, pingil kõik sama pingi **ja** sama materjaliga detailid (TruTopsis valib pingi klõps kõik selle pingi detailid materjalist sõltumata – seda viga ei korrata); parem klõps valikul „Muuda materjali… / Muuda pinki…” viib valitud detailid (ka mitmest partiist) sobivasse partiisse – olemasolevasse sama pingi ja materjaliga partiisse või uude; tühjaks jäänud partii kaob, muudetud partiide nesting arvutatakse avamisel uuesti, ükski detail ei kao. Päises on alles „+” (uus partii) ja aktiivse partii nimi koos nestingu olekuga. **Detaili kustutamine:** Delete detaili real või parem klõps → „Kustuta detail” (ka mitu valitud detaili, ka teises partiis); kustutatud detaili eksemplarid võetakse nestingu lehtedelt kohe ära (tühjaks jäänud leht kaob) ja nesting arvutatakse uuesti; kinnitus küsitakse, kui detail on paigutatud või kustutatakse mitu (tagasivõtmist programmis pole – detaili saab uuesti importida). Delete operatsiooni real eemaldab endiselt lisaoperatsiooni. **Suum:** Ctrl + hiireratas suumib nüüd kursori kohale – hiire all olev lehe punkt jääb hiire alla (varem nihkus vaade lehe vasaku ülanurga poole); nupud + / − suumivad vaate keskpunkti ümber. Teise partii detaili operatsioone ja kogust muudetakse pärast selle partii avamist (klõps detailil avab partii). Testid: tests/Workspace (valik, liigutuste plaan, kustutamine hetktõmmisest ja lehtedelt, suumi valem), tests/Ui.Smoke (vaate valik, päised, partii avamine, Ctrl+Shift, pingi muutmine, kustutamine, TruTopsi vaade).
- **Praagi protsent õigeks ja nähtavaks, kitsas jääk on praak (kiri v2, Jüri 08.11):** kirja „scrap 6,08” ja „355,5” olid Monitori „Table p. 1” „Part group” rea veeru B täislehe kaalud kg (3000 × 1500 × 0,5 mm AW1050 × 2,7 = 6,08; 3000 × 1500 × 10 mm × 7,9 = 355,5, ka ilma avata detailil), mitte praak. Omaniku otsus: veerg B jääb täislehe kaaluks (Monitori leht muutmata, 9 veergu); praak % on Kalkulatsiooni Exceli lehel „Nesting” oma veerus „Praak % / Scrap %” (iga paigutus) ja real „Praak kokku %”. Sama praagi arv on igal pool (Tulemus, lehe kaardid, lõuendi märk, kokkuvõtte paan, Kalkulatsiooni Excel): **praak % = (kuluv materjal − detailide netopind) / kuluv materjal × 100**, kuluv materjal valitud „Jäägi äralõike” järgi (üks lõige: riba; kaks lõiget: ristkülik nurgast kaugeima detaili + vaheni; astmeline: trepp; ei eraldata: kogu leht), detailide netopind = välisõõtmise pind miinus augud (augud on praak); alati 0…100 %. Kirja näited: 500 × 500 detail, kaks lõiget (kulu 520 × 520) → seest täis 7,5 %, 400 × 400 avaga 66,7 %; esimene paigutus (kulu 0,187 m², praak 0,075 m²) ≈ 40 % (TruTops 41,6 %). Uus seade Seaded → Nesting ja eksport → „Jäägi miinimum laius (mm)” (`nest_min_remnant_mm`, vaikimisi 300, 0–5000; 0 = iga jääk kasutatav): jäägi osa, mis ei mahu ühtegi ristkülikusse, mille mõlemad küljed on vähemalt nii laiad (nt 50 mm riba lehe serval), ei ole jääk – see läheb kulu ja praagi alla, lõuendil seda jäägina ei joonistata ja PDF ei nimeta seda kasulikuks jäägiks; „Üks sirge lõige” valib suuna pärast seda reeglit (suurem kasutatav jääk). Nestingu „Tulemus”: suur kaart „PRAAK / SCRAP” (kogu töö Σ praak / Σ kulu) kasutuse asemel, „Statistika” → „Paigutus” ridadega Detailide pind, Kulu (m² · kg), Jääk, Praak m² (kasutatud/kasutamata pinna read eemaldatud; kogu töö praak % ainult suurel kaardil, mitte kaks korda), all olnud topelt tekstiplokk (jäägi äralõige, kulu, lehtede mõõdud) eemaldatud (lehtede mõõdud „Materjal m²” vihjes), „Aktiivne leht” samas ridade vormingus (paigutus, lehe mõõt, detaile, kasutatud pikkus, kulu, jääk, praak m², praak %); lehe kaardil ja lõuendi märgil „Praak X %” täituvuse ja „ilma jäägita” asemel; kokkuvõtte paan „Praak” „Täituvuse” asemel. (kiri v2, Jüri 08.11)
- **Import kohe, kogus failinimest linnukesega, „Projekt on salvestamata”, lisaoperatsioonid ainult Monitori töökeskustega (kiri v2, Jüri 08.11):** (1) failide nimekirja aken „Laetavad failid” on eemaldatud – pärast impordiakent imporditakse kohe, iga fail kogusega 1 (joonise ühik millimeeter nagu aknas; ebatavalise mõõdu leid jääb impordi kokkuvõttesse). Impordiaknast on eemaldatud „Tabelist…”; koguste tabel (Excel/CSV) on nüüd kogu töö kohta: detailide nimekirja nupp „Kogused tabelist…”, Fail → Impordi → „Kogused tabelist (kogu töö)…” ja tabeli lohistamine sobitavad kõigi partiide detailid ühe eelvaatega. Impordiaknas on linnuke „Võta kogus failinimest” (jääb selle arvuti seadeks, local.json `quantity_from_file_name`, vaikimisi väljas): kogust otsitakse kogu nimest mustriga `[ _-(]N[ ]*(tk|pcs|pce|pc|шт)` ja tähise järel ei tohi olla tähte – „detail_16TK.dxf” → 16, „plaat-4 pcs v2.dxf” → 4, „osa 3шт.dxf” → 3, „A2TK.dxf” → 1 (`FileNameQuantity`, sama ka Nestingu lehe „Impordi CAD”; korrastaja kausta `_NTK` jääb nagu oli). (2) Fail → Uus projekt: Windowsi Jah/Ei asemel aken „Projekt on salvestamata” – **Salvesta** (salvestusdialoog; õnnestunud salvestuse järel uus projekt, dialoogist loobudes jääb praegune töö), **Jätka** (uus projekt salvestamata), **Tühista** (käsk tühistatakse); kehtib ka mitme partiiga tööle (eraldi partiide kinnitust enam ei tule). (3) Lisaoperatsioonid: WELD (Keevitus) ja PAINT (Värvimine) on vaikekataloogist (ConfigData/part_operations.json) eemaldatud – neid töökeskusi Monitoris pole; vanas paigalduses jäävad need faili (uuendus kirjeid ei kustuta), aga Alt+G valik, töökavade redaktor ja Lisatööd aken peidavad tarnitud kujul kirjed (kood + nimi); kasutaja oma/ümbernimetatud kirjed ja detailidel juba olevad operatsioonid jäävad. Detailide nimekirjas oli mitme detaili operatsioonivalik nähtamatu: Ctrl+klõps teise detaili operatsioonil tühistas sisemises nimekirjas just tehtud valiku (jäi ainult esimene, „|” ees) ja valitud operatsioon oli sama tooniga kui valitud detail. Nüüd jääb iga valitud detaili operatsioon valituks, on rõhuvärvi taustal valge tekstiga (mõlemas teemas), Alt+G lisab iga detaili oma valitud operatsiooni ette ja uus operatsioon jääb kõigis detailides valituks.
- **Nest: täislehtede ülejäägid koos teiste detailidega, hõredad lehed kokku (kiri v2, Jüri 08.11):** „Kui on positsioon mille kogus on piisavalt suur et eelnevalt kasutab ära kogu lehe siis hiljem osalist kogust mis üle jääb ei pane teiste detailidega enam kokku … puudu olevad detailid paneb nesti lõpus iga eraldi lehele (6,7,8) ja jätab suured jäägid.” Põhjus: kiire nestingu ühe tüübi tee (lehe täitvad tüübid mustrina, korratult) pani iga tüübi ülejäägi (kogus − täislehed) **oma mustri osalisele lehele** ja mootor sai ainult teised tüübid – paigutused 6, 7, 8 olid 88, 18 ja 2 detailiga ühe tüübi lehed; hõredate lehtede pass kiirel nestingul ei käinud (ja segaotsing võttis kogu ülejäänud aja). Nüüd: täislehed jäävad ainult kogusele, mis täidab terved lehed (floor(kogus / lehel) korda); **kõigi tüüpide ülejäägid ja teised detailid pakitakse koos ühes mootori otsingus** (vähim lehti, segalehtede jäägid täituvad). Mustri osaline leht jääb ainult siis, kui grupis pole muud kui ühe tüübi ülejääk (143 hammasratast = 90 + 53), ja varuks sellele, mida otsing aja jooksul ei paigutanud (mitte ridadesse). Kiirel nestingul jääb segaotsingule vähemalt 35 % otsinguajast (mustrite knapsack-otsingud ei võta seda). Uus lõpu **kokkupanek** (`ConsolidateAsync`): kõige hõredamad lehed, mille detailide pind täidab ühe lehe vähem kuni 85 % (alates kahest lehest), pakitakse koos uuesti; võetakse ainult terviklik, päris kontuuridega kontrollitud ja vähemate lehtedega tulemus, siis uuesti uuel paigutusel. Kiirel nestingul alles jäänud otsinguajast (10 s piir jääb), Täpsemal grupi eelarvest või venitusest kuni 10 s. Testis (sünteetiline töö 3000×1500: 3 lehe täitvat tüüpi + 3 väikest, võltslahendaja): kiire nesting **8 → 6 lehte**, ühtegi ainult ülejäägi lehte; lahendaja, mis paneb tüübid kokku ainult vähemate lehtede otsingus: 10 → 6 lehte (tests/Nesting.Regression, sektsioon remainder).
- **Kiri v2 ülevaatuse parandused (kiri v2, Jüri 08.11):** Monitori veerg B on jälle täislehe kaal (omaniku otsus) ja praak % on Kalkulatsiooni Exceli lehel „Nesting” (veerg „Praak % / Scrap %”, „Praak kokku %”, mitme partii korral iga partii oma jäägi reegliga; veerg „Partii” on nüüd viimane); Delete detailide nimekirjas eemaldab kõigepealt valitud lisaoperatsiooni (fookusega operatsiooni rea detailil, mitte esimesel valitud detailil) ja alles siis kustutab detaili(d), alati kinnitusega; „Üks sirge lõige” ei vali enam kitsast (praagiks minevat) riba, kui teisel pool on kasutatav jääk (1500 × 3000 leht: 1500 × 500 riba, praak ≈ 21 %, mitte 34,4 %); kogu töö koguste tabeli eelvaates on veerg „Partii” ja hoiatus, kui sama nimi on mitmes partiis (kogus läheb igasse), rakendamise ajal nesting ei arvuta (teiste partiide nesting vananeb); failinimest loetakse kogus kuni 99 999 (suurem arv, nt tellimuse number, ei ole kogus → 1). (kiri v2, Jüri 08.11)
- **Testversioon ilma litsentsita (Jüri 09.11):** tavaline ehitus `EHITA_WINDOWS.cmd` on nüüd testversioon ilma litsentsi- ja prooviaja kontrollita (Litsentsi lehel „Testversioon: litsentsikontroll on välja lülitatud”); litsentsikontroll on ainult `EHITA_LITSENTSIGA_WINDOWS.cmd` ehituses (`-p:RequireLicense=true`). Teistele jagamiseks kasuta litsentsiga ehitust.
- **Tihedam ühe tüübi muster – topeltvõre, hammasratas 90 tk lehel nagu TruTops (Jüri 03.11):** sama detail (hammasratas 421,9 × 413,9 mm, HARDOX450 8 mm), 150 tk, leht 6000×2500, vahe 10, servavaru 10, ladumise suund Y: TruTops 90 tk esimesel lehel, Calculaator 86 (65,0 %, suured tühimikud). 86 tuli kiire nestingu ühe lehe knapsack-käigust (mootor), sest senine muster ilma mootorita andis ainult 84 (nihutatud read 90°/270°, read üksteise peal ilma hammaste haardumiseta, paremal ~300 mm tühja). Uus muster (`DoubleLattice`): detail A nurgaga a ja B nurgaga a + 180° (hammasrattal on see pool hamba sammu – hammas tuleb naabri vahesse) ühe üksusena, B koht A ümber otsitakse suundade kaupa kokkupuuteni, siis rea samm piki lehe telge (read või veerud) ja iga küljenihke kohta lähim reavahe kõigi naabrite suhtes; hinne on detailide arv lehel parima faasiga (viigi korral väiksem pind), siis täpsustus täpsema kontuuriga, võre naabruse kontroll, muster tervikuna alguse nurka ja servaribadesse üksikud detailid. Otsing lihtsustatud kontuuridega (vahe + 2·tolerants), iga leht kontrollitakse päris kontuuridega (validaator). Tulemus: hammasratas **90 tk** 6000×2500 lehel (6 rida × 15, mõõdetud vähim vahe päris kontuuride vahel ≥ 10 mm), 150 tk = **2 lehte** (90 + 60), 3000×1500: 24 (endine); kolmnurk 208 → 216, T-detail 228 → 270 (3000×1500: 63 → 73), ristkülik, L, ketas ja riba endised (valitakse alati kõige rohkem detaile andev muster). Otsing ~0,2–0,4 s, kogu muster alla 1 s, Stopp katkestab kohe. **Täpsem nesting** ühe tüübi grupil: sama muster on algseis (näidatakse kohe), mootori paigutus asendab selle ainult siis, kui see on parem (rohkem detaile, vähem lehepinda, lühem viimane leht). Mustri lehed nihutatakse alguse nurka tervikuna (detailhaaval lükkamine võttis 90 hammasrattaga kogu nurga aja, 2,5 s). Testid: `Nesting.Regression` (quick).
- **Tume ja hele teema loetavaks (Jüri 03.11):** „kuidas sa loed musta teksti mustal või valget valgel”.
  - Stiilid: WPF-i vaikemallid joonistasid osa pindu teemast sõltumata heledaks ja võtsid tekstivärvi süsteemist – tumedas teemas olid koodis loodud nimekirjad (materjali valik, töökava, Monitori klient) valged heleda tekstiga (1,1:1), ListView read (LTT detailid, lehtede mõõdud) ja puu read must tekst tumedal (1,5:1), alammenüü raam helehall, keelatud menüürida 2,9:1, link 2,6:1, koodis loodud dialoogide vaiketekst must tumedal. Nüüd on App.xaml-is teema stiilid kõigile kasutatavatele juhtelementidele: menüü ja alammenüü (oma hüpik, hover, linnuke, kiirklahv, keelatud), kontekstimenüü, eraldusjoon, kohtspikker, märkeruut ja raadionupp, nimekiri, ListView koos päisega, puu, tabeli päis (hover ja vajutus ei too enam heledat gradienti, sordinool), reapäis ja „vali kõik”, vahekaardistik, laiendatav plokk, lülitusnupp, kerimisriba, edenemisriba, paroolikast, link. Paletid asendavad SystemColors'i võtmed (akna/juhtelemendi taust ja tekst, valik, keelatud tekst, kohtspikker, link), nii et ka vaikemallid ja koodis loodud aknad järgivad teemat. Keelatud nupp oli Opacity 0,5 (sinine põhinupp 2,1:1 / 2,8:1), nüüd oma pind ja summutatud tekst (5,2:1 / 5,8:1). Heledas teemas tumedamaks: hoiatuse oranž tekst (3,2 → 5,0:1), sinine tekst (4,1 → 5,2:1), aktsendi helepind (4,3 → 4,5:1). Teema vahetus asendab paleti ühe sammuga ja annab ThemeChanged sündmuse koodis joonistavatele vaadetele; eemaldatud kasutamata Themes/Theme.Dark.xaml ja App.xaml-i vanad teemata pintslid (BgBrush, TextBrush …). Kontroll: uus tests/Theme.Contrast (ka KONTROLLI_WINDOWS.cmd-s) mõõdab mõlemas teemas kõik paleti teksti/tausta paarid ning App.xaml-i stiilide ja triggerite olekud (≥ 4,5:1, keelatud ja ikoonid ≥ 3:1), nõuab teema pintslitele DynamicResource'i; Ui.Smoke lülitab teemat ja mõõdab ComboBoxi rea, tabeli lahtri ja päise, nimekirja, ListView, puu, menüü, kohtspikri ja keelatud nupu tegelikku teksti- ja taustavärvi.
  - Vaated: kasutuse kaardil (alati tume) olid heledas teemas tumedad protsendid tumedal (1,1:1) – nüüd heledad toonid mõlemas teemas; lehe kaartide kasutuse värv tuleb teema võtmest ja vahetub ☀ nupuga (enne jäi vanaks); kalkulatsiooni „Lõikeaeg: …” ja tehnoloogia reegli rida (tumeroheline/-sinine/pruun tumedal kaardil), Seadete „Salvestatud/salvestamata” ja lõikeaja vahekaardi olekutekst, paksuse punane ääris ja „Vali uus paksus” (Crimson) on teema võtmetest; Lisatööde dialoog järgib teemat (enne alati tume – heledas teemas valitud real valge tekst helesinisel); Klientide ja Hinnastamise põhinupp hõljutusel ei muutu enam heledaks valge tekstiga; Kasutajad, Litsents ja litsentsi aken said teema tausta ja teksti; koodis loodud vea- ja hoiatustekstid (sorteerija, STEP, töö ja partii dialoogid, lehe formaat, kontuuri valik) ja puuduva koguse punane lahter (enne hele roosa valge tekstiga) on teema võtmetest; DXF-i lugemise aken, ootamatu sulgumise teate riba ja vaate laadimise vea leht järgivad teemat; sorteerija joonisel joonte värv tausta järgi (hall joon valgel 2,6:1, sinine tumedal 2,9:1); joonise ja vaate valiku paber jääb valgeks, aga oranž (2,3:1) ja helehall (1,5:1) on asendatud loetavate toonidega; dokumendi eelvaate kontuurid valge haloga tumedate toonidega. Uus kontroll tests/Theme.Guard (KONTROLLI_WINDOWS.cmd, run-all.cmd) keelab vaadetes kõvakodeeritud teksti/tausta värvid ja koodis Brushes.Black/White ning kontrollib, et iga viidatud teema võti on mõlemas paletis (teadlikud erandid allowlist.txt-is); Ui.Smoke „view text contrast” mõõdab mõlemas teemas iga lehe, akna ja kasutajaliidese osa nähtava teksti kontrasti taustaga (alla 3:1 on viga).
- **Nestingu töövoog: uus arvutus, leht arvutuse ajal kasutatav, ausad olekud (Jüri 02.11):** logis (read 655–813) sai ebaõnnestunud arvutuse järel uuesti arvutada ainult kogust 143 → 1 → 143 muutes ja lehe mõõdu muutmiseks vajutati Stopp. Nüüd: lõuendi märk „Nesting ei ole ajakohane – põhjus” (nt „viimane arvutus ei andnud paigutust”, „andmed muutusid”, „automaatne arvutus on väljas”) on klõpsatav ja sellel on nupud „Arvuta uuesti” ja „Täpsem nesting”; samad nupud on olekupaneelis, kui viimane arvutus ei andnud paigutust või lõppes veaga. Kiirklahvid: F5 arvutab uuesti (esimese nestingu režiim seadetest), Ctrl+F5 / Shift+F5 = „Täpsem nesting” (töötab ka ilma paigutuseta), Esc peatab arvutuse (mitte tekstiväljal ega avatud menüüs). Ootekaart on ainult lõuendi lahtris ja selle tume taust ei püüa hiirt: arvutuse ajal saab muuta lehe formaate, Reegleid ja detailide nimekirja, suumida ja nihutada (lõuendi käsitsi muutmine on arvutuse ajal endiselt keelatud); muudatus peatab pooleli arvutuse ja alustab uuesti (automaatne nesting väljas: tulemus märgitakse lihtsalt mitteajakohaseks). Jooks töötab hetketõmmisel (detailid, lehed, reeglid, masin, paksus ja lehtede järjekord loetakse alguses). Automaatne uus arvutus ei ole enam „Stopp”: olek „Muudatus – arvutan uuesti…” (Info, parem paan ei hüppa vahekaardile Tulemus), logis „End reason: InputChanged (restart (input changed))”, RUN END „restart (input changed) …”. Peatamisnupp on enne esimest paigutust „Katkesta”, siis „Kasuta parimat (87/143 tk)” elava loenduriga; ootekaardi alapealkiri näitab teenuse tegelikku etappi („Otsin esimest paigutust… 12 s”, „Paranemist pole 5 s…”) vahetuvate üldlausete asemel ja edenemisriba on määratud ajaeelarve järgi (kiire 10 s, valitud „Arvutusaeg”). Ajalimiit ilma paigutuseta: „Mootor ei leidnud paigutust ajaga X s.” + mida teha (kiire järel „Täpsem nesting” (Ctrl+F5), lühema valitud aja järel pikem aeg, automaatse/suurima aja järel ainult kontuuri kontroll – „vali pikem aeg” ei tule enam, kui pikemat valida ei saa). Ingliskeelsed tekstid. Testid: tests/Workspace (põhjus, nupu tekst, etapp, riba, märk, kiirklahvid, ajalimiidi tekst), Ui.Smoke NestUiSmoke ja NestRunWiringSmoke (Esc, „Kasuta parimat (60/60 tk)”, uus arvutus sisendi muudatusel).
- **Sümmeetrilised detailid: mootor saab sama kuju andvad nurgad ainult üks kord (Jüri 02.11):** mootor arvutab iga orientatsioonipaari jaoks NFP, nii et esimese paigutuse aeg kasvab orientatsioonide arvuga – aga nurgad, mis annavad sama kuju, jäid seni kõik alles. Nüüd tuvastatakse detaili kontuuri sümmeetria (pööre 360°/k ümber pinnakeskme, k = 2…36, ja peegeltelg; mootorile minevad avad loevad, tolerants 0,05 mm, väikesel detailil 0,2 % suurusest) ja igast samaväärsete nurkade klassist jäetakse üks (0°-le lähim); peegeldus jäetakse ära, kui peegeldatud detail on mõni alles jäetud nurk. Hammasratas (7 hammast + peegeltelg, pöördesamm 1°): 20 nurka × peegeldus = 40 → 4 orientatsiooni; ristkülik ja ääriku-ketas 0/90/180/270 → 0/90, ruut ja ketas → 0°; peegeldus pole neil vaja. Ainult kitsendab: kasutaja lubatud nurgad ja peegeldusõigus jäävad kehtima, paigutus loetakse ja kontrollitakse päris kontuuriga mootori antud nurgas (kuju on seal sama). Peaaegu sümmeetriline detail (üks tipp 0,5 mm nihkes) jääb muutmata. Logis „orientations=40→4 symmetric: rot7 mirror”; automaatne aeg arvestab vähendatud orientatsioonide arvu; kiire nestingu ühe tüübi muster jätab sama kuju andva nurga vahele. Tuvastus jäetakse meelde kontuuri järgi (`ShapeSymmetry`, `PackingSolverNestingService.SymmetryReduction`, testid `tests/Nesting.Regression` „symmetry”).
- **Kiire esimene nesting ja „Täpsem nesting” (Jüri 02.11):** esimene nesting annab kehtiva paigutuse umbes 10 sekundiga: mootor saab ainult nurgad 0° ja 180° (90°/270° ainult, kui detail nii ei mahu; kasutaja piiranguid ei laiendata), jämedama kontuuri (5 % vahest, kuni 0,5 mm, vahe ja servavaru kompenseeritakse) ja lühikesed ajad; ühe detaili paljud eksemplarid tulevad ühe lehe mustrina (ruudustik, 0°/180° paarid või nihutatud read päris kontuuridega, või lühike knapsack – kumb mahutab rohkem) korratult, ülejäänu segamini (143 hammasratast: 2 lehte 6000×2500, enne 3); aja lõpus paigutamata detailid lähevad ridadesse. Parempoolses paneelis „Nestingu loogika” all on nupp **„Täpsem nesting”** – senine täis otsing sinu pööramise, reeglite ja „Arvutusajaga” (automaatne kuni 5 min); kiire paigutus jääb ekraanile ja asendub ainult vähemalt sama hea tulemusega, „Peata” jätab parima. Reeglid → Täpsem → „Esimene nesting: Kiire (soovitatud) / Täpne” (seadetes `nest_first_mode`); „Arvutusaeg” kehtib täpsemale nestingule. Logis `mode=quick|full`. Ülevaatuse parandused: lahenduse faili suuruse hinnang lihtsustatud kontuuride järgi (mootori aeg ei kahane asjata), väikesed avad ei tühista enam kogu detaili lihtsustust, kaare kõõluviga 0,02 mm on kompensatsioonis, automaatne aeg loeb tippe täpselt nii, nagu mootor need saab. Teine ülevaatus (02.11): Stopp ja 10 s tähtaeg katkestavad ka mustri otsingu (mustri ajapiir 2 s, nihutatud ridade kokkupõrked lihtsustatud kontuuriga), ridadesse täiendatud kiire paigutus (ka segaotsingu osaline tulemus) on märgitud varupaigutuseks ega ole „peatatud”, kaare kõõluviga lisatakse ainult kaartega detailidele ja mitte täpselt mahtuvale detailile (2980 mm riba 3000 mm lehel) ega TwinLine'i kiire vahele, iga muster kontrollitakse, ning automaatse aja hilise esimese paigutuse järel on parandamise aken (vähemalt kannatlikkus, muidu kuni 30 s ehk ¼ järelejäänud eelarvest) – „Täpsem nesting” ei tagasta enam parandamata paigutust.
- **Nesting ei jää enam ilma paigutuseta, kui aega on (Jüri 02.11):** 143 hammasratast (HARDOX450 8 mm, 18 kaarega 422 × 414 mm detail) lõppesid teatega „Ajalimiit sai täis enne esimest paigutust”, kuigi 300 s eelarvest jäi 285 s kasutamata. (A) Nesting-mootor saab lihtsustatud kontuurid: kaared on tükeldatud 0,02 mm täpsusega, mootorile jäetakse alles ainult osa detaili enda tippudest (lubatud kõrvalekalle 2,5 % vahest, 0,1…0,25 mm; selle detaili välisjoon 513 → 154 tippu) ja vahe kompenseeritakse: mootor hoiab lihtsustatud kontuuride vahel vahe + 2 × kõrvalekalle (10,5 mm) ja servast servavaru + kõrvalekalle (10,25 mm), nii et päris detailide vahe ja servavaru ei lähe kunagi alla nõutu. Paigutus loetakse ja kontrollitakse alati päris kontuuridega. Alla 1 mm vahega (TwinLine'i kiir) kontuure ei lihtsustata. (B) Automaatse aja korral ootab materjaligrupp, millel pole oma aja lõpuks ühtki paigutust, esimest paigutust edasi kuni kogu töö eelarve lõpuni (järgmistele gruppidele jääb nende automaatne aeg); ootamise ajal näitab arvutuse kaart „otsin esimest paigutust… N s”. Kui esimene paigutus tuleb, kehtivad jälle tavalised piirid (parandamiseks lisaaega ei anta). Stopp töötab kohe. Väike töö (≤ 50 tk) ootab kuni oma 48 s piirini. (C) Automaatne aeg arvestab nüüd ka paigutatavate tippude koormust (eksemplarid × tipud): selle töö aeg 14,5 → 19,7 s. (D) Kui mootor ei andnud ka siis ühtki paigutust, paigutatakse detailid lihtsalt ridadesse (ümbritsevad ristkülikud, alati kehtiv; 143 hammasratast = 3 lehte 6000×2500) ja olekurida ütleb, et kasutati lihtsat paigutust, mis võib kulutada rohkem materjali. Pärast Stoppi seda ei tehta.
- **Kasutusandmed ja ettepanekud (Jüri 28.10):**
  - Programm: uus Seadete vahekaart „Kasutusandmed” (ka seadete navigatsioonis) – märkeruudud „Kogu kasutusandmeid ja saada serverisse” ja „Saada anonüümselt (ilma kasutajanimeta)”, loetelud „Mida kogutakse” (avatud lehed ja nende aeg, vajutatud nupud ja menüüd, toimingute kestus nt nesting ja import, vigade liik ja koht ilma veateateta, programmi versioon) ja „Mida EI koguta” (joonised, failinimed, kliendid, hinnad, sisestatud tekst), saatmise olek ning nupud „Saada kohe”, „Kustuta ootel andmed”, „Vaata ootel andmeid” (täpselt see JSON, mis serverisse läheb). Enne nõusolekut ei koguta midagi: kui serveriühendus on seadistatud, küsitakse üks kord mitteblokeeriva ribaga peaakna all („Luba”, „Luba anonüümselt”, „Ei luba”); valik on arvuti ja Windowsi kasutaja kohta failis `local.json` (koos juhusliku arvuti tunnusega). Nupu nimeks läheb x:Name või ainult tõlkesõnastikus olev staatiline silt (tekstiväljad, klientide/detailide nimed ja muud andmed ei lähe kunagi); vea kohta läheb ainult erindi tüüp ja koht (nt „nesting”), erindi teadet ei saadeta. Iga sündmus saab tunnuse ja salvestamise hetke anonüümsuse (hiljem muudetud valik ei nimeta kogutut ümber; anonüümsed ja nimega sündmused lähevad eri pakkides). Andmed saadetakse ettevõtte serverisse (POST `api/v1/usage`, kuni 500 sündmust ja 448 KB päringus) iga minuti järel ja sulgemisel (kuni 2 s); server maas → `usage_queue.json` (kuni 5000 sündmust) ja saadetakse hiljem; pakk, mida server püsivalt ei võta (400/413), poolitatakse ja üksik tagasi lükatud sündmus visatakse ära. Serveri seadistuse salvestamine rakendub kasutusandmetele kohe (ka nõusoleku küsimus), ilma taaskäivituseta. Abi-menüü esimene kirje „Ettepanekud ja soovid…” avab ettepanekute akna: kõigi kasutajate ettepanekud (#, pealkiri, kategooria, staatus, hääled, autor, kuupäev, vastus) filtritega (staatus, „Ainult minu”, otsing), hääletus igal real, täistekst ja administraatori vastus, uus ettepanek (pealkiri, kategooria Viga / Uus võimalus / Kasutajaliides / Muu, kirjeldus; leht ja versioon lisatakse ise), oma ettepaneku muutmine ja kustutamine staatuses „Uus”. Ilma serverita või kui server pole kättesaadav, jääb uus ettepanek „saatmata” (`suggestions_outbox.json`) ja saadetakse sama id-ga automaatselt akna avamisel ja kasutusandmete saatmisel (saatmise ajal tehtud muudatus saadetakse järele, saatmise ajal kustutatu kustutatakse ka serverist). Testid: tests/Shared.Projects (paketid, anonüümsus, võrguta järjekord ja kordus, ettepanekute päringud ja vead, privaatsusreeglid), Ui.Smoke (vahekaart, menüü, aken).
  - Server ja veeb: `POST /api/v1/usage` võtab arvutiversioonilt vastu kasutusandmed (lehed ja seal oldud aeg, nupud, ajamõõdud, vead, käivitused; kuni 500 sündmust päringus, vigased jäetakse vahele, „anonüümne” ilma arvuti tunnuseta; sama sündmuse tunnusega korduvat sündmust ei salvestata uuesti – veerg `event_id` UNIQUE, olemasolev tabel uuendatakse käivitusel) tabelisse `usage_events` (`shared.sqlite`); vea teatest eemaldatakse failiteed ja -nimed, kuni 200 märki; üle 365 päeva vanad kustuvad ise (käivitusel ja kord ööpäevas). Veebi **Admin → Kasutusandmed** (ainult administraator, `GET /api/{web,v1}/usage/summary`): periood (vaikimisi 30 päeva), kasutaja ja versiooni filter, paanid sündmusi/kasutajaid/käivitusi/arvuteid, sündmused päevas tulpadena, lehed (kasutuskord, kasutajaid, aeg tundides), enim kasutatud nupud, ajamõõdud (keskm./p90/max sekundites), vead, versioonid, kasutajad, harva/mitte kasutatud nupud ja „Kustuta vanemad kui…” (kuupäev kirjutatakse ise, kinnitus nimetab täpse kuupäeva). Uus veebivaade **Ettepanekud** (kõik kasutajad, `/api/{web,v1}/suggestions`): nimekiri numbriga (#12), filtrid staatus/kategooria/„Ainult minu”/otsing, hääletus (üks hääl kasutaja kohta), detail täistekstiga, „Uus ettepanek” (kuni 20 uut ettepanekut kasutaja kohta tunnis, `FS_SUGGESTIONS_PER_HOUR`; üle selle 429); autor muudab/kustutab oma ettepanekut, kuni see on „Uus”, administraator muudab staatust (Uus, Plaanis, Töös, Tehtud, Ei tee), vastab ja kustutab. Seaded-vaates selgitus, mida kogutakse. Juhend: `deploy/server/PAIGALDUS_NAS.md` → „Kasutusandmed ja ettepanekud”. Testid: `tests/server-feedback.test.cjs` (päris server), `tests/web-feedback-views.test.cjs`.
- **Aja kordajad TruTopsi järgi paigas (Jüri 28.10):** tarnitud `machines.json`-is on masinate aja kordajad juba sees TruTopsi ja Calculaatori sama detaili võrdluse järgi (õige aeg / Calculaatori aeg): 24kW Laser 1 (LASER1) 1,17 = +17 % (0,55 / 0,47 min), Fiiber 6kW (FIBER1) 1,38 = +38 % (0,40 / 0,29), Bystronic Star 12 (STAR12) 1,82 = +82 % (0,31 / 0,17); Disc 8kW ja gaas 1,00 (võrdlust pole). Kordajad on ühe detaili ümardatud aegadest – kontrolli mitme detailiga ja vajadusel paranda Seaded → Masinad. Lõikeaja mudeli testid kontrollivad aega ilma kordajata.
- **Alguse nurk, vaikimisi alt vasakult (Jüri 28.10):** nestingu leht algas sageli ülevalt vasakult (mootor PackingSolver valib ise ladumise suuna ja ühe lehemõõduga + „Automaatne” ei lükatud lehti kuhugi), nüüd lükatakse iga grupi lahenduse lõpus (pärast ribade vööd ja viimase lehe pakkimist; TwinLine'i plokid liiguvad tervikuna, nii et kiire laiusega vahed jäävad täpselt samaks; ka vana heuristikaga) iga lehe detailid valitud nurka – vaikimisi alt vasakule, nagu lõuendil näha (lehe nullpunkt, ka DXF-is). Uus valik „Alguse nurk” (Alt vasak / Üleval vasak / Alt parem / Üleval parem): Reeglites jäägi suuna all ja „Nestingu loogika” aknas esimese rea 4. kaart (lehe joonis + 2×2 nurganupud), nupu kokkuvõttes nt „… · alt vasakult”. „Jääk jääb: Paremale” hoiab detailid vasakul ja „Üles” all – siis valib nurk ainult teise telje (kaart ütleb seda); „Automaatne” korral kehtib nurk täielikult. Ainult nihutamine kokkupõrkekontrolliga (servavaru, vahe, päris kontuur, lõppkoht 0,0005 mm täpsusega; ajapiir 2 s + 0,25 s lehe kohta, mitme grupi korral kogu eelarvest, „Peata” järel 0,3 s – pooleli jäänud lükkamine teise nurka jätab lehe muutmata): lehtede arv ja kasutus ei muutu ning kasutatud pikkus jäägi suunas ei kasva. Jääk, kulu, jäägi joonis, PDF-i mahalõike joon ja „Muuda lehe mõõtu” arvestavad lehe nurka (jääk vastasküljel); nurk salvestub projekti, partiidesse ja paigutuse reeglitesse (vanas failis alt vasak). Testid: tests/Workspace (nurgad, jääk, suuna eelis), tests/Nesting.Regression (päris mootor).
- **Aja kordaja ka protsendina (Jüri 28.10):** Masinad lehel ja Seaded → Lõikeaeg ja inimfaktor saab masina aja paranduse sisestada protsendina või kordajana – kaks seotud välja „Aja muutus %” (+38, −10, 0; „+” ja „%” võib kirjutada, koma või punkt) ja „Kordaja” (1,38 / 0,90 / 1,00), ühe muutmine täidab teise (kordaja = 1 + % / 100). Salvestub ainult `time_multiplier` (uut võtit pole), piirid 0,2…5,0 = −80 % … +400 % selge veateatega. Väljade all selgitus (mis see on, kuidas mõjub – Monitori veerud C ja D, nestingu koguaeg, detaili aeg, hind; LTT korrektsioon enne seda –, kuidas arvutada) ja väike kalkulaator „Õige aeg (min)” / „Calculaatori aeg (min)” → „Arvuta kordaja” (0,40 / 0,29 = 1,38 → +38 %). Tabeli veerg „Aja kordaja / %” näitab „1,38 (+38 %)”, sama protsent on lõikeaja allikas, Hinnajaotuse vihjes ja auditis („masina aja kordaja × 1,38 (+38 %)”). Testid: Machines.Config (protsendi/kordaja lugemine, piirid, tekstid, kalkulaator), Monitor.Export (allikas protsendiga), Ui.Smoke (seotud väljad, kalkulaator).
- **Monitori eksport nagu TruTops ja masina aja kordaja (Jüri 28.10):** Monitori „Table p. 1” leht vastab nüüd TruTops Calculate'i väljundile: kõigepealt kõigi partiide/masinate kõik „Part group” read (iga füüsiline leht), alles siis kõigi detailide marsruudid (10 JOONEST, 20 pink, …, KOMPL) samas järjekorras – varem oli iga partii grupirida kohe oma detailide ees. Veerg B on jälle alati täislehe kaal (nt 6250 × 2600 × 2 mm AW5754 → 86,50 kg); jäägi äralõige seda enam ei muuda. Veergudes A ja I on joonise failinimi ilma laiendita koos koguse tähisega (`EM-2758_7688+B_16TK`), kui rea nimi on failinimest tuletatud (ümbernimetatud või mitme detailiga joonise real jääb rea nimi); Monitori API pakkumise artiklikood on sama, kui see mahub 20 märgi sisse, muidu rea nimi nagu enne. Seaded → Masinad: uus veerg ja väli „Aja kordaja” (`machines.json` `time_multiplier`, vaikimisi 1,00, lubatud 0,2…5,0; ka Seaded → Lõikeaeg ja inimfaktor) korrutab selle masina iga lõikeaja (TruTops LTT, BySofti PAR, kalibreering, tehnoloogiareeglid): aeg = alus × LTT aja korrektsioon (ainult LTT) × aja kordaja. Kordaja = õige aeg / Calculaatori aeg (nt FIBER1 0,40 / 0,29 ≈ 1,38, STAR12 0,31 / 0,17 ≈ 1,82, LASER1 0,55 / 0,47 ≈ 1,17; täpsem on mitme detaili kogu aegade järgi, sest 2 kohaga ümardatud tükiajad on ebatäpsed). See mõjub Monitori veergudele C/D, nestingu koguajale, vahekaardile „Detail” (ja seega ka hinnale); arvutuse selgitus ja „AEG TÜKI KOHTA” vihje näitavad kordajat. Puuduv võti = 1,00 (aeg muutmata), salvestus kirjutab võtme faili. Testid: Monitor.Export (järjekord, täisleht, failinimi, kordaja), Machines.Config.
- **Hinnad peidus (Jüri 27.10):** Calculaatoris hindu ei arvutata – vahekaardil „Detail” on rahasummad (tükihind, kokku, hinnajaotus) ainult siis, kui Seadetes on hinnad sisse lülitatud; muidu „AEG” ja „AJAJAOTUS” ainult aegadega. „Hind kokku” kokkuvõttes oli juba sama seade järgi peidus.
- **Väiksed parandused kirja järgi (kiri p 2.1.3.2, 2.1.8.2, 2.1.2.3, 2.1.6.2.2, 2.1.5.2, veeb):** Kalkulatsiooni Excel (ka mitme partiiga) ei ekspordi enam vana nestingut – sama kontroll ja teade mis XLSX/PDF/DXF ekspordil (p 2.1.3.2); vahekaart „Detail” näitab lisaks kiirusele ja gaasile kerfi, lead-in'i ja läbistusaega ning uut plokki „HINNAJAOTUS” (materjal, jääk, lõikamine, gaas, kulumaterjalid, operaator, inimfaktor, üldkulud, marginaal, ühikuhind, puhas lõikeaeg, masina lisad/tk, inimfaktor/tk, koguaeg/tk – samad väärtused mis vana tabeli Hinnajaotuses, tundmatu „—”) (p 2.1.8.2); klient, salvestusnupp ja kompaktne „Ekspordi ▾” on paremal üleval täpselt parema paani laiused (280 px) (p 2.1.2.3); nestingus suumib ainult Ctrl + rull, Shift + rull kerib külgsuunas (p 2.1.6.2.2); veebis samad nimed mis programmis („Detail”, „Tulemus”, „Jääk jääb”: Automaatne / Paremale (Y) / Üles (X), „Jäägi äralõige”: Üks sirge lõige / Kaks lõiget / Astmeline / Ei eraldata; serverisse saadetavad väärtused samad); muudatuste logis parandatud: Alt+G lisab operatsiooni valitud sammu ette (p 2.1.5.2).
- **Mitu materjali ühes pakkumises (kiri p 1.1):** mitme partiiga töö (eri materjal, paksus, masin) salvestub pakkumisena tervikuna – kõigi partiide read, igal real oma partii masin, materjal, paksus, gaas ja töökava; hind, kaal, lõikeaeg ja töö koguaeg on üle kõigi partiide, märkustes partiide loend (masin ja materjal = esimese partii omad). „Ava kalkulatsioonis” taastab partiid ja nestib kõik (vana või ühe partiiga pakkumine avaneb nagu enne). PDF on mitme partiiga üks dokument kõigi partiide lehtedega (päises „PARTII N”, kokkuvõttes masin, materjal ja paksus), DXF tehakse partii kaupa eraldi failidesse (`<nimi>_P2_15_mm_S355_Gaas.dxf`); mõlemal samad eelkontrollid iga partii kohta nagu XLSX/XML-il. Tulemuse „Hind kokku” näitab mitme partiiga kogu töö hinda (vihjes selle partii osa).
- **Jäägi äralõige materjalikulus (kiri p 3.3):** Tulemuse statistika „Kulu” näitab m² kõrval ka kg-d lehtede kuluvast materjalist valitud „Jäägi äralõikega” (Üks sirge lõige, Kaks lõiget, Astmeline, Ei eraldata; hall ala, kasutatav jääk lahutatud). (Jüri 28.10 parandus: Monitori „Table p. 1” veerg B on jälle alati täislehe kaal nagu TruTopsil – äralõige Monitori faili ei muuda.) Hinda see ei muuda (hindu ettevõte selles programmis ei arvesta); Monitori API pakkumise ridadel ja Exceli Nesting/Hinnajaotuse lehtedel kulunäitajat ei ole, need jäävad samaks. Vormingud ja veerud on samad.
- **Ladumise suund ka mitme lehemõõduga ja astmeline jääk trepina (kiri p 3.1, 3.3); (Jüri 27.10) pikad ribad esimesena:** mitme lehemõõduga lahendab mootor lehe hinna järgi ega tea „Jääk jääb” valikut – nüüd pakitakse viimane leht valitud suunas uuesti (selleks hoitakse põhiotsingust kuni 15 % / 8 s) ja iga lehe detailid lükatakse kontrollitult (päris kontuur, vahe, servavaru) jäägi vastasküljele (`NestCompaction`, `OrientSheets`); lehtede arv ja mõõdud ei muutu, Automaatne ja üks lehemõõt nagu enne. Astmelise jäägi joonis on päris trepp (`SheetConsumption.GradedRemnant`: iga rea/veeru jääk selle kaugeima detaili + vahe taga, pindala = statistika jääk), silt üks kord kogu jäägi pindalaga. Pikad ribad (pikkus ≥ 8 × laius ja ≥ 40 % lehe pikast küljest, ainult lubatud nurkadega) laotakse uue variandina ühe vööna piki lehe pikka külge lehe alguse servast (`StripBand`), vöö kõrvale jäävad alad täidab mootor, ülejäänu nagu tavaliselt; variant valitakse ainult siis, kui senine paigutus pole parem (lehtede pind, viimane leht). Testid: `tests/Workspace` (trepp, kaks lehemõõtu X/Y, vöö), `tests/Nesting.Regression` (päris mootoriga).
- **Nestingu loogika nupp (kiri p 3, Jüri 27.10):** parema paani ülaosas vahekaartide kohal on alati nähtav nupp „Nestingu loogika” ikooni ja praeguse valiku kokkuvõttega (nt „Jääk paremale · Üks lõige · Pikem külg piki lehte”). Klõps avab lõuendi peale akna kolme rühma piltidega kaartidega: detailide ladumise suund / jääk jääb (Automaatne, Paremale – alt üles Y, Üles – vasakult paremale X), pööramine („Pikem külg piki lehte”, Vaba 90°/45°, 0° ja 180°, Ainult 0°) ja jäägi äralõige (Üks sirge lõige, Kaks lõiget, Astmeline, Ei eraldata; hall = kulu, katkendjoon = kasutatav jääk nagu TruTopsi piltidel). Kaart seab samad Reeglite väljad (Jääk jääb, Pööramine, Jäägi äralõige), seega nesting arvutatakse ise uuesti, projektifail ja Reeglid jäävad samaks ning Reeglites tehtud muutus näib kohe nupul ja kaartidel. Reeglites on link „Ava nestingu loogika…”.
- **NAS-server, ühised tööd ja pakkumised (Jüri 27.10):**
  - Server (Docker, port 5090; litsentsiteenus jääb 5088 peale): ühised tööd (`/api/v1/projects`, `/api/web/projects`) – kõigi kasutajate .fsp-failid jagatud kaustas, versioonikontroll (409), lukud (423, 120 s), kustutamine ainult adminile prügikasti `_kustutatud`; pakkumised serveri SQL-andmebaasis (`/quotes`) – otsing, staatusefilter, versioonikontroll ja unikaalne järgmine pakkumisnumber (FSC-yyMMdd-HHmm).
  - Veeb: vaated „Ühised tööd” ja „Pakkumised”; kasutajad ja serveri litsents eraldi „Admin” vaates, mida näeb ainult administraator. Esimene admin ja parooli taastamine käsurealt `--create-admin`.
  - Paigaldus: `deploy/server/` (Dockerfile, compose.yaml, .env.example) ja juhend `deploy/server/PAIGALDUS_NAS.md` – Synology DS920+, QNAP, TrueNAS SCALE, Unraid, Linux; HTTPS oma sertifikaadi või pöördproksiga (`FS_TRUSTED_PROXIES` täpse aadressiga), võtmed soovitavalt Dockeri saladustena. Nestingu arvutus veebis jääb Windowsi serverile.
  - Programm: Fail → „Ühised tööd serveris…” (Ctrl+Shift+O) näitab kõigi kasutajate töid (nimi, klient, autor, muudetud, lukk); avamisel võetakse lukk, teise lukus töö avaneb ainult vaatamiseks. Fail → „Salvesta serverisse” (Ctrl+Shift+S) versiooni kontrolliga: „Salvesta koopiana”, „Kirjuta üle” või „Loobu”. Lukk vabaneb uue töö, teise töö avamise ja sulgemisel.
  - Pakkumised serveris: Pakkumiste leht näitab kõigi kasutajate pakkumisi (Autor, „Ainult minu”); number tuleb serverist ja pakkumine seotakse avatud ühise tööga. Ilma serverita salvestatakse „saatmata” ja saadetakse hiljem (ka ilma serverita tehtud muudatused, number vahetub vajadusel serveri omaks).
- **Monitor ERP otse (Jüri 27.10):** Ekspordi menüüs „Saada Monitori (pakkumine)…” loob Monitoris pakkumise API kaudu (samad read mis Monitori XLSX-is, hind kalkulatsioonist), eelvaates kliendi otsing ja iga rea olek. Seadetes vahekaart „Monitor ERP”: server, port, keel, ettevõtte number, kasutaja ja parool (krüpteeritult selles arvutis), „Usalda sertifikaati”, „Testi ühendust”, tundmatu artikli käitumine (lisarida / uus artikkel / katkesta). Vajab Monitorilt Full Access API litsentse; päris Monitoriga veel proovimata.
- **Ekspordi kaust arvuti kohta (Jüri 27.10):** Seaded → Nesting ja eksport → „Ekspordi kaust (see arvuti)”. Monitori XLSX ja Kalkulatsiooni Excel salvestuvad sinna küsimata (`<Klient>_<yyyy-MM-dd_HHmm>.xlsx`, `…_kalkulatsioon.xlsx`), olemasolevat faili üle ei kirjutata („ (2)”), poolikut faili kaustas ei näe; kausta puudumisel avaneb dialoog hoiatusega.
- **Disain, 2. osa (27.10, neli agenti paralleelselt + sõltumatu ülevaade):**
  - Päis on üks rida: menüü Fail/Seaded/Abi, lehed Calculaator | DXF korrastaja | Pakkumised | Tööülevaade ja teema vahetus ikoonina; versioon ja salvestuse aeg on olekureal. Topelt „Abi → Pealeht” eemaldatud (sama mis Tööülevaade).
  - Partiid on päise all täislaiuses töö ribal: vahekaart iga partii kohta (täpp: roheline = nestitud, kollane = arvutatakse / vajab ümberarvutust, hall = nestimata), „+” lisab partii, parem klõps: Partii seaded…, Jaga partiideks (materjal/paksus), Nesti kõik partiid, Eemalda partii. Klient ja „Ekspordi” on töö riba paremas servas; külgmenüü PARTIID plokk ja nestingu kohal olev partiide riba on eemaldatud.
  - Reeglid: viis põhivälja (Detailide vahe, Servavaru, Pööramine, Jääk jääb, Jäägi äralõige); TwinLine, peegeldus, lehtede järjekord ja arvutusaeg on „Täpsem” all. Üks „Pööramine” valik (Vaba 90°/45°, 0° ja 180°, Ainult 0°, Pikem külg piki lehte, Käsitsi…) asendab pööramissammu, nurgad ja „pikem külg piki lehte”; vanad projektid avanevad samade seadetega. Vaikimisi pööramissamm on nüüd 90° (Jüri 27.10; enne 45°) – olemasolev seade jääb, kuni Reeglites valitakse „Vaba 90°”.
  - „Aktiivne leht” ja „Käsitsi detailid” Reeglitest ära: lehe kaardi paremklõpsuga „Tee leht detailide mõõtu” ja „Muuda lehe mõõtu…”. Vahekaartide kohal alati nähtav kokkuvõte: Täituvus, Lehti, Koguaeg, Hind kokku (hind ainult siis, kui hinnad on sisse lülitatud).
  - „Detailid ja käsitsi paigutamise tööriistad” riba eemaldatud: pööramine ja eemaldamine lõuendi paremas menüüs (R, Del), lisamine vasaku nimekirja paremas menüüs („Lisa aktiivsele lehele”) ja lohistamisega lõuendile. Vasaku nimekirja igal real paigutatud/kokku (nt 8/8), punane, kui kõiki pole paigutatud.
  - Lõuendil hõljuv vihje (nimi, mõõt, paigutatud kogus); nimekirja real hõljumine tõstab detaili lõuendil valge kontuuriga esile. Alumisel ribal pealkirjad „Lehe formaadid” ja „Paigutused”; suumimärgi klõps sobitab lehe vaatesse (nupp „Sobita” eemaldatud).
  - Olekuteksti värv tuleb teemast tähenduse järgi (info, korras, hoiatus, viga) – loetav heledas ja tumedas teemas (nesting, andmebaasi olek, Seaded, Hinnad, Masinad, Kliendid, Kalkulatsiooni Import-veerg). Nestingu olekupaneel otsustab nähtavuse teate tähenduse järgi, mitte värvi järgi; puuduva paksuse tõttu peatatud eksport näitab nüüd teadet ka olekureal.
- **Päis: Calculaator | DXF korrastaja | Pakkumised | Tööülevaade (Jüri 27.10):** „Tabel” ja „Joonise puhastaja” on päisest ära – sama töö on Calculaatori lehel ja DXF korrastajas. Vanad lehed on alles menüüs Fail → Täpsem (kalkulatsiooni tabel kõigi veergude ja hinnajaotusega, vana joonise puhastaja). Nupp „DXF korrastaja” avab korrastaja programmi (CAD töölaud, DxfSorter.App.exe; kui see on juba lahti, tuuakse aken ette). Programm otsitakse: Seadete asukoht → Calculaatori kaust `DxfKorrastaja\` → DXF_korrastaja repo väljund ülemkaustades (`artifacts\Windows-…`, `DxfSorter.App\bin\…`); kui ei leita, küsitakse exe-faili üks kord ja jäetakse meelde (Fail → Täpsem → DXF korrastaja asukoht). Korrastaja ehitamiseks Calculaatori kõrvale: `tools\korrastaja\Publish-Korrastaja.ps1 -Repo <DXF_korrastaja kaust>`. Korrastaja reeglid jäävad korrastaja reposse.
- **Detaili vahekaart:** Tabeli lehe detaili valikud on nüüd vahekaardil „Detail” (endine „Detaili info”): Avadesse, Peegeldus lubatud ja TwinLine (kaarjal detailil välja lülitatud) – muutus käivitab nestingu uuesti. Vahekaardid on lühemad (Reeglid | Detail | Tulemus), et ei murduks kahele reale. Tabelile viitavad teated parandatud.
- **Disain (kolme ülevaate põhjal: värvisüsteem, paigutus, nestingu loetavus):**
  - Üks aktsentvärv – sinine #1570C8 (teal välja): aktiivne nupp, vahekaart, fookus ja valitud rida on sama tooni; aktiivse navigatsiooni tekst #0D5BA3 (5,9:1). Nimekirjade valik teemaga (enne süsteemi tsüaan, mis lisatööde all kuhjus) – valitud rida = valikutoon + sinine riba vasakul.
  - Kontrast: heleda teema hallid tekstid (#94A3B8, #9CA3AF, #6B7280, #64748B) → #586B80 (AA 4,5:1); tumeda teema teksti hierarhia tagasi (pealkiri / tavaline / vaigistatud olid kõik sama tooni); tumedas teemas on lõuend tumedam kui paneelid; ohunupp loetav; logi lehe foori täpid ei ole enam tumedas teemas teal.
  - Nupud: „Ekspordi” on ainus täidetud sinine nupp; „+ Uus partii” tavaline; „Eemalda”, „Jaga materjali ja paksuse kaupa”, „Muuda partii pinki / materjali” kergemad nupud ilma raamita. Kliendi väljal vihje „Klient…”. Olekuribal ei jookse tekstid enam kokku.
  - Nesting: valik = detaili enda kontuur kollasega ja heledam täide (ümbritsev kast ja mõõtjooned ära – info on valikuribal); ühtlane tumedam täide ja hele 1 px serv, et kõrvuti detailid ja augud eristuks; lehe serv neutraalne hall (sinine sulas siniste detailidega kokku), leht taustast selgelt heledam; joonlaud ja ruudustik loetavamad; lehe info joonlaua kohal ära (kattus numbritega).
  - Detailide värvid värvipimeduse kontrolliga (6 tooni, iga paar eristatav ka deuteranoopia/protanoopia korral); 7. ja edasised detailid sama tooniga katkendserval.
  - Jääk hall katkendjoonega, sildil mõõdud enne pindala („Jääk 1415 × 1500 mm · 2,12 m²”, kitsas riba „Jääk 62 mm”); vana punane viirutus eemaldatud. Kasutus nurga märgil (ei kata detaile): „64,3 % · ilma jäägita 78 %”; värv efektiivse kasutuse järgi (≥ 85 % roheline, 70–85 % neutraalne, alla 70 % merevaik), punast ei ole – sama reegel lehe kaardil ja statistikas. Lehe kaart ja lõuend kasutavad sama jäägi arvestust (enne näitas kaart alati „üks lõige”); kaardil ainult see, mis lehti eristab. Automaatse nestingu olek all paremas nurgas (kattus joonlauaga).
- **Kogused tabelist (Jüri 27.10):** Excel (.xlsx) või CSV/TXT jooniste nimede ja kogustega – nupp „Kogused tabelist…” detailide nimekirja kohal, sama fail lohistusalale, impordiaknas „Kogused → Tabelist…” (rakendub imporditud failidele) ja „Joonise detailid” dialoogis. Nimed sobitatakse laaditud detailidega (täpne nimi ilma laiendi ja koguse tähiseta, siis ühene eesliide või sisaldumine); eelvaateaken näitab sobitused, sobitamata read ja detailid enne rakendamist. Tabeli kogus on ühe komplekti kogus (komplektide arv korrutab).
- **Impordiaken:** lehe mõõdud kohe impordiaknas (pingi standardformaadid valikust või käsitsi „3000 × 1500; 6000 × 2000”); materjali filter: arv on paksus ja peab täpselt võrduma („3,0 s355” ei leia enam kõiki S355), sõna sobitub margi algusega.
- **Detailide nimekiri:** operatsioonid tavalise tekstivärviga, lisatud operatsioon tumesinine; lisatööd saab liigutada üles/alla (parema klõpsu menüü „Liiguta üles/alla”, Alt+↑/↓, topeltklõps lisatud operatsioonil avab sama menüü); parem klõps toimib mitme valitud detaili puhul klõpsatud real; vasak klõps operatsioonil valib ka detaili; Delete koguse lahtris kustutab märgi. Detaili värvitäpp nimekirjas = sama värv nestingus.
- **Kausta nimest paksus ja materjal; tabeli paksuse konflikt (Jüri 27.10):** kaust „3mm” annab kõigile oma failidele paksuse 3 mm ka siis, kui failinimes paksust pole; kausta nimest loetakse ka materjal („S355 3mm” → Must S355, „Roostevaba 2 mm”, „AISI304 1.5mm”, „Hardox 450 10mm”, „Corten 8mm”, „Alu 5754 3mm”). Kui hiljem toodud koguste tabeli paksus erineb kausta/sildi omast (kaustas 10 mm, tabelis 5 mm), ei kirjutata üle: detaili nimi nimekirjas ja Tabeli Import-veerg lähevad punaseks („paksus ei klapi: kaust 10 mm, tabel 5 mm”), kuni operaator paksuse lahtris üle kontrollib.
- **Kausta impordi aken (Jüri 27.10):** kausta lohistamisel või valimisel avaneb aken, kus on iga leitud paksus (ja kaustast tulnud materjal) oma real – failide arv, materjali valik (eeltäidetud korrastaja materjali ja paksuse järgi, „— vali hiljem —” jätab paksuse valimata) ja lehe mõõdud (pingi formaadid rea nupust); ühised on töökava ja gaas. Iga rida saab oma partii ja lehed, kõik nestitakse; eraldi lehe mõõtude akent pärast importi enam ei tule.
- **Lohistusala nupud „Failid…” ja „Kaust…” (Jüri 27.10):** kausta valik – paksuse kaustad või korrastaja väljund lähevad partiideks paksuste kaupa, tavaline kaust impordib kõik selle (ja alamkaustade) CAD-failid; mitu kausta korraga lubatud.
- **Kaustad paksuste kaupa lohistusalale (Jüri 27.10):** lohistada võib ka mitu kausta korraga („3mm”, „5 mm”, „S355 8mm”, korrastaja väljund) – kõik failid ühe impordina, iga paksus ja materjal oma partiisse, lehe mõõdud ühes aknas, kõik nestitakse. Koguste tabelis võib olla ka veerg „Paksus”: see pannakse detaili oma paksuseks ja erinevad paksused jagatakse partiideks (küsitakse enne). Nestingu kohal on partiide riba (üks nupp iga partii/paksuse kohta, aktiivne esile tõstetud) – klõps avab selle partii nestingu. Ülemise riba („Detailid ja käsitsi paigutamise tööriistad”) detailikaardi valik avab samuti „Detaili info” koos pööramise valikuga.
- **Pööramine detaili kaupa (Jüri 27.10):** klõps nestingu detailil avab „Detaili info”, kus on valik „Pööramine”: vaba, ainult 0° (nagu joonisel), 0°/180°, horisontaalne (pikem külg piki lehte), vertikaalne, 90°/270° või käsitsi vahemik – püsti detail, mis on ohtlik, saab lukustada 0° peale; nesting arvutab uuesti (sama väli mis Tabeli veerg „Nurgad”).
- **Nesting (värvid ja parandused ülevaatusest):** detailide palett ilma punase/oranži/kollaseta (need jäävad hoiatustele, jäägile ja valikule), värvid töö järjekorras ja püsivad; jääk neutraalse halli katkendjoonega; ladumise suuna või „pikem külg” muutus arvutab paigutuse kindlasti uuesti; 100 % suum mahutab lehe ilma kerimisribadeta; vanad väljad „Leht 2/3” lähevad lehtede nimekirja lisalehtedeks; hoiatus avab Kasutuse vahekaardi; aktiivse lehe kulu/jääk/praak samast arvestusest mis pildil; sama väärtuse uuesti määramine ei tee nestingut vananenuks; „Nesti kõik” kokkuvõte ei loe alles jäetud paigutust nestimata jäänuks.
- **Partiid (ülevaatus):** korrastaja kausta import ja „Jaga materjali ja paksuse kaupa” peatavad automaatse nestingu taimeri kogu operatsiooni ajaks (modaalaknad ei katkesta enam partii vahetust) ja nestivad kõik partiid ka siis, kui lehe mõõdud jäid samaks; jagamisel lähtepartii vana nesting märgitakse vananenuks; paksuse „Automaatne” on partii omadus.
- **Veebivaade (Calculaator WEB, peaarvuti server):** sama tööala mis arvutiversioonis – vasakul lohistusala, kogused, detailide nimekiri värvitäppidega ja partii (materjal otsinguga, masin), keskel nesting (arvutab ise 1,5 s pärast muudatust, Ctrl+rull suum, jääk, valitud detail), paremal Reeglid (vahe, aar, TwinLine, pööramine, ladumise suund, pikem külg, jäägi arvestus) | Detaili info | Kasutus, all lehtede nimekiri (pingi formaadid, „Lehti”) ja eelvaated noolega; päises klient ja „Ekspordi ▾” (Monitori XLSX nõuab klienti, eksport ainult ajakohase täieliku nestinguga). Server võtab vastu ladumise suuna, pikema külje ja jäägi arvestuse ning annab iga lehe kulu/jäägi/praagi.

- **Detailide nimekiri (Jüri 27.10, ekraanipilt):** detaili nimi on jälle näha (värviseos null-iga tegi selle nähtamatuks; paksuseta detail punane), operatsioonid on vaikimisi lahti ja parem klõps detailil või operatsioonil avab menüü, kust saab kataloogi operatsiooni lisada otse valitud operatsiooni ette (sama mis Alt+G), avada valikudialoogi või eemaldada valitud lisatöö.

## Arendusharu — 27.10.2026: korrastaja tuvastab materjali ja paneb detailid materjali kaustadesse

- **Korrastaja (DxfSorter.Core, repo `jyri20-dev/DXF_korrastaja`, haru `feat/materjal-kaustad`):** iga detail saab materjali detaili enda sildilt (`MATERIAL=ms\PGRADE=corten`, `MATERIAL=ss`) või joonise tekstist (pealkiri „stainless steel”, tabeli päis „S=2 (AISI316)”, „S355J2”). Väljund on `<väljund>/<Materjal>/<N>mm/detail.dxf` – kaustad Roostevaba, Corten, Must S355 (S235, S275 …), Must teras, Hardox, Domex, Armox, Alumiinium, Vask, Messing. Midagi ei oleta: segane või vastuoluline materjal jääb tuvastamata ja detail läheb nagu varem paksuse kausta (hoiatusega). Andmefaili `.dxf.json` väli `part.material` = `{value, origin, grade}`.
- **Calculaator:** sama tuvastus on kaasas (`third-party/dxfsorter` uuendatud, `SORTER_SOURCE.md` ja `SorterSource.Commit` uue commit'iga). „Lisa CAD” dialoogis on veerg „Materjal”. Korrastaja kausta import loeb nii materjali kaustu kui ka valitud materjali kausta ja paksuse kausta selle sees.
- **Partiid materjali ja paksuse kaupa:** kausta import teeb iga materjali ja paksuse kohta oma partii (nt Corten 8 mm, Roostevaba 3 mm, Must S355 10 mm); materjal leitakse materjalide tabelist margi järgi (Corten, S355, Hardox …, roostevaba EN-numbri või AISI järgi). Kui marki või paksust tabelis ei ole, jääb partii paksus valimata, rea paksus alles ja olekuribal on märge. Nupp „Jaga materjali ja paksuse kaupa” teeb sama aktiivse partii detailidega.

## Arendusharu — 27.10.2026: materjalide nimed, paksuse „Automaatne” ja sorteerija puhastajas

- **Materjalid:** margid on rühmitatud nimede järgi (Domex, S355, S235, Hardox, Armox …; kliendi ja rihveldatud variandid eraldi nimega), 141 margi asemel 52 nime – ei ole enam kümmet erinevat 355-t. Valik ja arvutus kasutavad endiselt laokirjet (eelistatakse mitte-kliendi kirjet, lühimat margi nime).
- **Paksused:** valikus väikseimast suurimani, lõpus „Automaatne” (iga rida hoiab oma paksust, hind, kaal ja lõikeaeg tulevad rea enda paksusega materjalikirjest). Korrastaja kausta import valib „Automaatne”, kui read toovad oma paksuse ja partii paksus on valimata.
- **Mitu paksust korraga:** partii detailid paksuste kaupa partiideks – nupp „Jaga paksuste kaupa” partiide all või küsimus, kui paksuseks valitakse „Automaatne” ja detailidel on mitu paksust. Iga paksus saab materjalide tabelist oma materjali, lehe mõõdud küsitakse ühes aknas ja kõik partiid nestitakse; Nestingu vasakul nimekirjas on iga paksus oma partiina. Tõrke korral jäävad detailid aktiivsesse partiisse (ükski ei kao).
- **Joonise puhastaja:** uus nupp „Sorteeri joonis detailideks…” avab sama jooniste sorteerija (dialoog „Joonise detailid”) nagu „CAD fail”: valid detailid, kogused ja paksused ning need lähevad kalkulatsiooni.

## Arendusharu — 27.10.2026: korrastaja kaust paksuste kaupa ja kogus failinimest

- **Paksus automaatselt (Korrastaja kaust / kausta lohistamine):** kaust, kus on mitu paksust (`5mm`, `8mm`, …), jagatakse paksuste kaupa partiideks. Impordiaknas valid töökava (pink), materjali margi ja gaasi; iga paksus saab selle margi vastava paksusega materjali ja oma partii (paksus valitakse kausta nime järgi, „— paksus —” valimist ei ole vaja). Sama pingi, margi ja paksusega partii on juba olemas → detailid lähevad sinna. Kaust `Paksuseta` ja paksus, mida materjalide tabelis selle margi juures pole, jäävad paksuse valimata partiisse (read punased, olekurida ütleb mis puudub).
- **Lehe mõõdud paksuste kaupa:** pärast importi avaneb üks aken, kus on iga paksuse partii rida (paksus · materjal · pink, detailide arv) ja kuni kolm lehte (formaadid pingi järgi või käsitsi „3000x1500”; „Kopeeri esimene rida kõigile”). Mõõt peab pingile mahtuma. Seejärel nestitakse kõik partiid.
- **Kogus failinimest:** `_2TK`, `_2 tk`, `2 pce`, `-3pcs`, `_4 PC`, `(5tk)` – kogus läheb reale ja nimi ilma tähiseta; see kehtib korrastaja kausta kõrval ka tavalises CAD-impordis (lohistus, „CAD fail”). Ühikute dialoogis on kogus näha ja muudetav. Eraldaja on kohustuslik, nii et nimi „A2TK” jääb nimeks.
- Testid: Ui.Smoke `SorterS0Smoke` uute kogusevormidega.

## Arendusharu — 27.10.2026: tööala ümberkorraldus – Lehe kiri „Calculaatori muudatused v1”

- **Üks tööala „Calculaator”:** programm avaneb nestingu lehel (päises „Calculaator”, endine Kalkulatsiooni leht on „Tabel”). Päises on klient (eksport nõuab klienti) ja nupp „Ekspordi” (Excel, XLSX, XML, PDF, DXF). Arvutus- ja ekspordinupud on nestingu lehelt peidetud.
- **Automaatne nesting:** iga sisendi muutus (detail, kogus, operatsioon, leht, reegel) arvutab nestingu 1,5 s pärast uuesti; käimasolev arvutus peatatakse. Kuni nesting on vananenud, on eksport keelatud (teade „nesting arvutatakse…”). Automaatne arvutus ei ava lõppkontrolli ega parameetrite hüpikaknaid – vead on olekureal. Projekti, partii ja pakkumise avamine ei käivita arvutust, kui fail sisaldab juba ajakohast nestingut; vananenuna salvestatud nesting (`NestStale`) arvutatakse avamisel uuesti ja mitme partii koondeksport keeldub, kui mõne partii nesting on vananenud. Ebaõnnestunud või katkestatud arvutus ei tee vana paigutust ajakohaseks. „Nesti kõik partiid” lülitab taimeri tsükli ajaks välja ja teeb lõppkontrolli nagu käsitsi arvutus.
- **Külgmenüü detailid:** lohistusala (DXF, DWG, BOX, STEP), kogus ja komplektid kõigile valitud detailidele, detailide nimekiri, mille all on iga detaili operatsioonid (10 JOONEST, 20 pink, lisatööd, KOMPL). **Alt+G** lisab valitud detailidele operatsiooni valitud sammu ette, **Delete** eemaldab lisatöö. Detaili valik nimekirjas ja nestingu pildil on seotud; parempoolne vaheleht „Detail” näitab mõõte, kogust, lõikekiirust, gaasi ja lõikeaega.
- **Impordiaken:** failide lisamisel valitakse töökava, materjal (otsinguga) ja gaas. Kui masin või materjal erineb aktiivsest partiist, tehakse uus partii. Partii materjali saab muuta nupuga „Muuda”.
- **Töökavad (Seaded → Töökavad, `work_plans.json`):** mall = nimi, pink ja lisaoperatsioonid (vaikimisi iga pingi kohta 0., 1.1 + PAINDE1, 1.2 + PAINDE2). Monitori „Table p. 1” lehel on detaili marsruut: 10 JOONEST, 20 pink (ainult sellel real aeg), 30… lisatööd, viimane KOMPL. NB: ka olemasolevate ridade lisatööd ilmuvad nüüd Monitori marsruuti; lisatöödeta detaili leht on endine.
- **Nestingu reeglid:** paigutuse suund (Auto / X / Y – jääk jääb vastavalt paremale või üles), „pikem külg piki lehte”, pöörde samm. **Trimmimine:** üks ühine lõige, kaks ühist lõiget, astmeline või jäägita – pildil on jääk/praak näidatud ja „Kasutus” vaheleht näitab tarbitud pinda, jääki ja praaki. Reeglid salvestuvad projekti faili.
- **Lehed:** all vasakul lehtede nimekiri (materjal, pikkus, laius) nuppudega Uus/Muuda/Kustuta; dialoog pakub masina lauale mahtuvaid standardformaate. Suum ei lähe alla 100 % („Sobita”), detailide sildid on pildilt vaikimisi peidetud.
- Ühilduvus: vana projekti fail avaneb (uued väljad puuduvad = Auto, trim „üks ühine lõige”). PDF ja DXF nestingu eksport käib endiselt aktiivse partii kohta.
- Testid: uus `tests\Workspace` (pikema külje nurgad, jäägi suund, 4 trimmiviisi, töökavad ja Alt+G, salvestus/laadimine; 35 kontrolli; `run-all.cmd`-is), Monitor.Export marsruudi test, Ui.Smoke küljeriba ja nestingu ülariba paigutuse kontrollid uuendatud; smoke-testides on automaatne nesting välja lülitatud (`NestPage.AutoNestSuspended`).

## 2.7.31 — 26.10.2026

Tehtud 2.7.30 peale: partiid – mitu paksust ja masinat ühes töös (Jüri 26.10, Jüri enda muudatus), OCR ilma käsitsi VC++ paigalduseta (Jüri vastus 4), sorteerija S2, pildist/PDF-ist DXF (Jüri vastused 3, 11, 12, 14), DWG puhastaja oranžid read (Jüri vastused 15–19) (arendajapool, Laur + Claude).

## Arendusharu — 26.10.2026: partiid – mitu paksust ja masinat ühes töös (Jüri 26.10)

- **Partiid (külgmenüü „PARTIID”, kliendi all):** üks töö võib koosneda mitmest partiist, igaühel oma masin (pink), materjal, mark, paksus, failid ja nesting – näiteks partii 1 = 10 faili 6 mm Star 12-l, partii 2 = 20 faili 15 mm Gaasil. „+ Uus partii” jätkab sama masina ja materjaliga, paksus jääb valimata („— paksus —”): vali paksus (vajadusel masin/materjal) ja lisa failid. Nimekirjast klõps avab partii; Kalkulatsiooni ja Nestingu leht näitavad aktiivset partiid täpselt nagu varem ühte tööd (hind, lõikeaeg, lõppkontroll, nestingu vahe paksuse järgi). „Eemalda” kustutab aktiivse partii (küsib kinnitust). Partiid ei saa vahetada nestingu arvutamise ajal.
- **„Nesti kõik partiid”:** nestib järjest iga partii oma paksuse, masina ja lehtedega ning avab lõpuks uuesti enne aktiivse partii; nestimata jäänud partiid on kokkuvõttes nimega.
- **Eksport ühte faili:** Kalkulatsiooni „Ekspordi Excel” ning Nestingu XLSX ja XML panevad mitme partiiga töös kõik partiid ühte faili. Monitori „Table p. 1” lehel on partiid järjest, igaüks oma masinakoodiga („Part group : GAAS / 15 S355 J2”, „20 / Operation: GAAS”), vahe- ega päiseridu ei lisata. Kalkulatsiooni Excelis on Kokkuvõttes iga partii rida ja koondsummad, Detailid/Hinnajaotus/Nesting lehtedel veerg „Partii” (hinnajaotus arvutatakse iga partii masina ja gaasiga). XML-is on igal `<sheet>`-il `batch`, `batch_name`, `machine`, `machine_code`, `thickness_mm`, juurel `batch_count`, lehtede numbrid jooksevad partiide üle läbi. Nestimata partii jääb Nestingu ekspordist välja (küsitakse kinnitust).
- **Kontroll enne eksporti (kõigil partiidel):** masin valitud, igal detailil paksus ja materjal, hinnangulist PDF-mudelit pole, lehed mahuvad selle partii masina lauale, TwinLine-paigutus ainult TwinLine-masinal; LTT katvust küsitakse iga partii masina kohta. Ekraanil olev partii läbib lisaks senised kontrollid (lõppkontroll jm).
- **Ühilduvus:** ühe partiiga töö käitub ja ekspordib täpselt nagu enne – Monitori leht, Kalkulatsiooni töövihik ja XML on vanaga lahtri/baidi täpsusega samad (kontrollitud vana koodi vastu). Projekti fail salvestab kõik partiid (`Batches`, aktiivne partii on faili enda väljad); ühe partiiga fail on vana vormiga; vanem programm avab uuest failist aktiivse partii. Vana fail avaneb ühe partiina. „Uus projekt” ja pakkumise laadimine alustavad ühe partiiga.
- **Turvalisus:** eksport arvutab enne iga partii praeguste seadetega uuesti ja katkeb, kui mõnda partiid ei saa avada (ükski partii ei jää vaikselt välja); ebaõnnestunud partii vahetus taastab eelmise partii; projekti avamine, uus projekt ja pakkumise laadimine küsivad mitme partii korral kinnitust ning ootavad, kuni nesting lõpetab; pakkumise salvestus ütleb, et salvestatakse ainult ekraanil olev partii. Nestimata partii saab oma vahe/äärise/nurgad (mitte eelmiselt partiilt), vahetus ei ava hüpikaknaid, nesti masin ja paksus (H11) säilivad partii vahetusel.
- Testid: uus `tests\Batches` (partii nimi, ekspordi kontroll, mitme partiiga XML, projektifail, 29 kontrolli; `run-all.cmd`-is), Monitor.Export „partiid” jaotis (mitu tööd ühel lehel, ühe töö leht muutumatu). PDF ja DXF nestingu eksport käib endiselt aktiivse partii kohta.

### OCR igas tööarvutis ilma seadistuseta – Jüri vastus 4 (23.10)

- **VC++ käitus kaasas (app-local):** PDF-i lugemine (PyMuPDF 1.26.6) vajab `MSVCP140.dll`-i, mida Pythoni pakett ei sisaldanud. OCR-pakett paneb nüüd Microsofti allkirjastatud `msvcp140.dll` 14.44.35211.0 kausta `import-runtime\Scripts` (python.exe kõrvale). Microsoft Visual C++ Redistributable paketti eraldi paigaldada ei ole vaja, admin-õigusi ei nõuta, Windowsi süsteemifaile ei muudeta. Uuring: ainult PyMuPDF impordib `msvcp140`; `vcruntime140*.dll` (14.51) tuleb Pythoniga, numpy-l on oma koopia, Pillow/scipy vajavad ainult `vcruntime140`, Tesseract on MinGW-ehitus (`msvcrt.dll` on Windowsis olemas); `concrt140` jm ei vaja keegi.
- **Lukustatud allikas:** `tools\ocr\vc-runtime.lock.json` (allikas VS 2022 Build Tools 17.14 `VC\Redist\MSVC\14.44.35112\x64\Microsoft.VC143.CRT`, suurus + SHA256, Microsofti allkiri, litsentsi alus: Visual Studio 2022 „Distributable Code” / Redist-nimekiri). `tools\ocr\Add-VcRuntime.ps1` kontrollib allika ja kopeerib faili paketti, märkus `ThirdParty\VcRuntime\NOTICE.txt`.
- **Paketi kontroll:** `tests\Verify-DocumentPackage.ps1` kukub läbi, kui `import-runtime\Scripts\msvcp140.dll` puudub (uus negatiivne juhtum) või räsi ei klapi; `tools\ocr\Test-VcRuntime.ps1` kontrollib kogu import-runtime'i PE-importide sulundit (msvcp/vcruntime/concrt/vccorlib/vcomp peavad lahenduma paketi seest) ja käivitab PyMuPDF-i PDF-i avamise, kontrollides, et protsess laadis `msvcp140.dll`-i paketist, mitte System32-st.
- **Käivituskontroll:** „Pildist / PDF-ist detailid…” kontrollib enne akna avamist (üks kord programmi käivituse kohta, kui kõik töötab), et Python avab päris PDF-i ja Tesseract käivitub eng+est mudelitega. Puuduse korral selge eesti/inglise teade, mis puudub ja mida teha (VC++ käitus, moodulid, impordimootor, OCR); ilma OCR-ita saab jätkata. Testid: Ui.Smoke `DocumentReadinessSmoke`.
- Dokumendid: `PILDIST_DXF.md`, `KONTROLL_JA_PIIRANGUD.md`, `tools\ocr\README.md` — käsitsi VC++ paigaldust enam ei nõuta.

### DWG puhastaja oranžid read – Jüri vastused 15–19 (23.10)

- **Oranž hoiatusvärv (15, 17, 18):** kollane kaob ekraanil ära, seepärast on hulgipuhastaja tabelis uus oranž rida „!” (oma teemapintslid heledas ja tumedas teemas). Oranž = programm jätkas hoiatusega, vaata kontuurid üle ja märgi rida ise; „Märgi kõik kasutatavad” oranže ridu ei märgi ja ütleb olekureal, mitu jäi. Roheline = probleeme ei leitud. Sinine (vaate valik) ja punane jäävad oma värviks.
- **Ühikuta DWG (15):** ühik määramata, mõõte pole ja suurus sobib millimeetriteks (5–12000): programm pakub mm (×1, tegelik laius täidetud), rida on oranž „KONTROLLI ÜHIKUT”. Kasutaja kinnitab linnukesega või valib uues veerus „Ühik” mm/cm/m/in (valik arvutab mõõtkava). Üksikpuhastajas on mõõtkava raam oranž. Liiga väike või suur joonis jääb punaseks „MÕÕTKAVA TEADMATA”.
- **3D-objektid (16):** XY-tasandist väljas olevad objektid ning Region/3D-keha ei lükka faili enam tagasi: need jäetakse välja, 2D-kontuurid võetakse ülejäänud joonisest ja rida on oranž „KONTROLLI: joonisel on 3D-objekte”.
- **Raamita joonis (17):** DWG, millel paberiraami ei leitud (ka mitte köitemarginaaliga raami reegliga), on oranž, mitte roheline. Raamita joonisel jäetakse kirjanurgaks tunduv suletud ristkülik (≥ 4 teksti, ≤ 1 mõõt) valimata. Raamita DXF-detailijoonis ei ole oranž (seal raami ei oodata).
- **Vahele jäetud proxy-objektid ja tabelid (18):** rida on oranž „KONTROLLI: N proxy-objekti või tabelit jäeti vahele”.
- **30 faili ülevaade (19):** `analyys\DWG_30_ulevaade_2026-10-23.html` (10 raamita, 10 lõdvendatud raamiga, 10 sinist; failid numbritega, kliendifaile gitti ega paketti ei lähe). Ülevaade leidis kaks viga, mis on parandatud: köitemarginaaliga raam märgiti „raami ei leitud” ja avatud vaate valikuga rida muutus oranžiks.
- Testid: DrawingPrep.Regression `DwgAttentionChecks` (raamita, kirjanurk, köitemarginaaliga raam, 3D DXF-is), `DwgScaleChecks` T4 ja `DwgRepairsChecks` W2 uuendatud; Ui.Smoke `DwgAttentionSmoke` (värvid, ühiku veerg, „Märgi kõik”, ingliskeelsed tekstid); kuldsed hetktõmmised uuendatud (ainult kavatsetud muudatused).

### Pildist/PDF-ist DXF – Jüri vastused 3, 11, 12, 14 (23.10)

- **Nimi (3):** pildist/PDF-ist DXF kasutab DXF korrastaja nimereeglit (`CleanName`/`NameProblem`, sama mis sorteerijal): detaili nimi ja failinime põhiosa kuni 12 märki, laiend ja `_2TK` ei loe. Liiga pikka nime ei lühendata: väli näitab põhjust punasena, „Rakenda väljad” ja „Kinnita detail” keelduvad, eksporti plaan näitab viga.
- **Paksuseta (11):** detaili saab kinnitada ilma paksuseta; väli ja nimekirja rida on punased („paksuseta”), DXF läheb kausta `Paksuseta`. „Lisa kalkulatsiooni” nõuab endiselt paksust (nimetab paksuseta detailid).
- **Kogus failinimes (12):** linnuke „Lisa kogus failinimesse (_NTK)”, vaikimisi väljas; puuduv kogus ei ole kunagi `_1TK`.
- **Pildid (14):** detail arvestab ainult tööalaga kattuvaid lehe pilte – logo või kirjanurga pilt väljaspool tööala ei sega enam käsimõõtu. Tööala piltide loend „Pildid tööalas” ja nupp „Jäta pilt välja / võta tagasi” (PDF; tühistatav, kinnitused aeguvad). Mõõtkava turvareeglid (unikaalne pildiseos, 100 algpikslit) jäävad samaks; teade „Pildi seos on ebaselge” juhatab pildi välja jätmiseni.
- Testid: DrawingPrep.Regression document-checks (koguse vaikimisi väljas, `Paksuseta`, nimereegel) ja Ui.Smoke „document workflow” jaotis „Jüri 3/11/12/14” päris akna nuppudega.

### Sorteerija S2 – eelvaade ja kontuuri valik klõpsuga (23.10)

- Dialoogis „Joonise detailid” on paremal eelvaade: kogu joonis hall, tabelis valitud detail oranž, punane punkt = silt (valitud detaili oma suurem). Hiireratas suumib, parem nupp nihutab. Ühe joonise korral on failinimi pealkirjas ja veerg „Fail” peidetud.
- Segane detail (korrastaja ei saanud kontuuri ise eraldada, nt silt kontuurist väljas või mitu silti ühes kontuuris) saab nupu „Vali kontuur…”. Aknas näitab hõljutus sinisega kontuuri, mille klõps valiks (korrastaja `ContourShapesAt`), klõps valib (korrastaja `ChooseContourAt`: väikseim punkti sisaldav suletud kontuur koos aukudega). Kui korrastaja keeldub (nt teise detaili kontuur), jääb aken lahti ja näitab põhjust; Esc katkestab. Pärast valikut on rida valmis ja märgitud.
- Eelvaade ja valik käivad püsiva peidetud lapsprotsessi kaudu (`Calculaator.exe --sorter-host --session`, sama mälu- ja ajapiir); joonis on mälus, hõljutus vastab ~30 ms. Eksport loeb joonise uuesti ja kordab dialoogis tehtud valikud samas järjekorras (korrastaja on deterministlik).
- Nime kontroll reaalajas ka valikut ootaval real (korrastaja keelduks muidu); korrastaja nimepõhjused (12 märki, reserveeritud nimi, lõpu punkt/tühik) on ingliskeelses vaates inglise keeles. Valiku ajal kehtib dialoogi nimi, kui see sobib.
- Teadaolevad piirangud: korrastaja olekud (nt „Valmis (käsitsi valitud)”) jäävad eesti keelde; positsioonitabeli joonises kontuuri klõpsuga valida ei saa (korrastaja ei toeta).

## 2.7.30 — 23.10.2026

Tehtud 2.7.29 peale (arendajapool, Laur + Claude): pildist/PDF-ist DXF, sorteerija S0 ja S1, kalkulatsiooni parandused (Jüri vastused 20, 21 ja 22.10), lõikeaja lisad.

### Paksus materjali vahetusel, PDF/DXF paksusekontroll, TwinLine ainult kandilistel (22.10)

- Materjali, margi või seisundi vahetus (Jüri vastus 20): eelmine paksus jääb alles, kui see on ka uues valikus olemas. Kui ei ole, nullitakse paksus ja ridade paksus, paksuse valik läheb punaseks ja selle kõrval on „Vali uus paksus” (vihjes eelmine paksus). Värske valiku puhul ei vali programm paksust ise (2.7.28 reegel jääb).
- Nestingu PDF- ja DXF-eksport kontrollivad paksust nagu XLSX ja XML (Jüri vastus 21): kui mõnel Kalkulatsiooni real või paigutatud detailil paksus puudub, eksport peatub enne failidialoogi, olekureal ja veateates on puuduvate detailide nimed ning Kalkulatsiooni tabelis on need read punased. Sama nimedega teade on nüüd ka XLSX- ja XML-ekspordil.
- TwinLine ainult kandilistel detailidel (Jüri 22.10, vastus 2 lahtine): kaarjat või ümarat detaili ei saa ka käsitsi TwinLine'iks lülitada – Kalkulatsiooni tabeli märkeruut on sellel real lukus selgitusega ja vanas projektis salvestatud valik „sees” sellisel detailil ei kehti. Ristküliku saab endiselt välja ja tagasi sisse lülitada. TwinLine masinad (Laser 1, Star 12) ja kiire laius 0,125 mm on muutmata.

### Sorteerija S1 – „Lisa CAD” sildiga joonis mitmeks reaks (22.10)

- „Lisa CAD” kontrollib valitud DXF- ja DWG-joonised (kuni 20 faili korraga) Jüri DXF korrastaja reeglimootoriga (DxfSorter.Core, muutmata koopia `third-party/dxfsorter`, commit `09d72be`). Sildiga joonis (PART_NAME või positsioonitabel) avab dialoogi „Joonise detailid”: iga märgitud detail lisatakse eraldi kalkulatsiooni reaks. Siltideta joonised lähevad vana teed (DXF-import, DWG puhastaja).
- Dialoog: nimi, kogus ja paksus on muudetavad; valmis detailid on märgitud (ka paksuseta, punane „valimata”), vigased on punased korrastaja põhjusega (nt toetamata kontuur, silt ilma kontuurita) ja märkimata. Puuduv kogus on punane ja tühi (1-ks ei loeta); komplektide arv ei kirjuta käsitsi sisestatud koguseid üle; kui lisada ei saa, ütleb punane rida nuppude kohal põhjuse. „Komplektide arv” korrutab kogused, jalus näitab paksuste kokkuvõtet. Nupud „Lisa kalkulatsiooni”, „Lisa ja ava Nesting”, „Impordi kogu fail ühe detailina” ja „Katkesta”.
- Nimed: kuni 12 märki (korrastaja enda reegel, pikka nime ei lühendata – parandad dialoogis). Kui mitu detaili kannavad sama nime, saavad need automaatselt nimed POS1, POS2 … (arv piiramata, nimed muudetavad); ühe joonise märgitud detailide nimed peavad olema erinevad.
- Sildi paksus on rea oma paksus (päritolu „label”, dialoogis muudetud „manual”); paksuseta detail jääb 0 ja punaseks, kuni operaator valib. „Lisa ja ava Nesting” avab Nestingu ka siis, kui masin, materjal või mark on veel valimata; lõplik kalkulatsioon ja eksport nõuavad neid edasi.
- Korrastaja jookseb eraldi protsessis (`Calculaator.exe --sorter-host`, peidetud): mälupiir 2 GB, ajapiir 120 s joonise kohta, „Katkesta” peatab. Loetamatu joonis või detail annab selge põhjuse; eksporditud detailifailid jäävad kausta `%LOCALAPPDATA%\FinestSteelCalculator\Sorter` (üle 30 päeva vanad kustutatakse).
- Nesting (Jüri vastus 9): iga paksus nestitakse eraldi ja tühja vahe välja korral oma paksuse automaatse vahega (varem kõigile suurima paksuse vahe). Käsitsi sisestatud vahe kehtib kõigile paksustele nagu varem. Projektifail jätab selle meelde (`GapByThickness`).
- Teadaolevad piirangud: korrastaja olekud ja hoiatused on eesti keeles ka ingliskeelses vaates; eelvaadet ja kontuuri valikut klikiga dialoogis veel pole (S2); paksuse kaupa vahe kehtib PackingSolveri teel (varulahendaja kasutab suurimat vahet).

### Sorteerija S0 – rea oma paksus ja korrastaja väljundkaust (22.10)

- Igal kalkulatsiooni real on oma paksus. Korrastaja paksuse kaustast või operaatori poolt rea lahtrisse sisestatud paksus on selle detaili oma: paksuse üldvalik ega materjali, margi või seisundi vahetus seda üle ei kirjuta ja hind, kaal ning lõikeaeg tulevad selle paksuse kirjest (teise paksuse kirjet asendajaks ei kasutata; kirje puudumisel hoiatab Import-veerg). Varem arvutati käsitsi muudetud paksusega rida valitud paksuse kirjega.
- Paksuseta rida jääb 0 ja paksuse lahter on punane, kuni operaator valib paksuse (reale või üldvalikuga). „→ Nesting”, kalkulatsiooni Excel ning nestingu eksport nõuavad paksust igal real; kui igal real on oma paksus, ei ole üldvalikut vaja. Puuduvaid ridu loetakse teates („paksus (2 detailil)”).
- Uus nupp „📂 Korrastaja kaust”: DXF korrastaja väljundkaust (või üks selle paksuse kaust) kalkulatsiooni ridadeks. Paksus tuleb kaustast (`5mm`, `5.5mm`), kaust `Paksuseta` jätab rea paksuseta; nimi ja kogus failinimest (`_2TK`, `_joonis2` eemaldatakse). Koguseta failinimi annab koguse 1 ja märke, 12 märgist pikem nimi jääb lühendamata hoiatusega. Lugemine, ühikud, duplikaadid ja kokkuvõte käivad tavalise DXF-impordi kaudu.
- Korrastaja reegleid (sildid, kontuurid) Calculaatoris ei korrata; „Lisa CAD” sorteerija dialoog tuleb etapis S1.

### Pildist või PDF-ist eraldi DXF-id (20.10)

- Uus detailide ülevaatus seob algpildi, kontuuride ja avade parandamise, mõõdutõendi või käsimõõdu ning nime/paksuse/valikulise koguse ühe detaili kinnitusega. Sama lehe detailid saavad eraldi mõõtkava ja väljundfaili.
- Kohalik lukustatud OCR pakub kontrollitavaid tekste; kontuuri ja metaandmeid saab parandada ka OCR-i puudumisel. Teadaolev moonutus või puuduv geomeetria blokeerib lõpliku ekspordi. Pildi kontuur jääb operaatori kontrollitavaks lähenduseks.
- OCR-iga pakett ehitatakse käsuga `dotnet publish … -c Release -p:RequireOfflineOcr=true` (eeldab varustatud OCR-i käitust, vt tools/ocr/README.md). Tavaline Release-publish ilma varustatud OCR-i käituseta õnnestub, teatab sellest ega paki OCR-i kaasa; pooleli jäänud (manifestita) OCR-i kaust peatab publishi veaga; programm töötab, tekstid sisestatakse siis käsitsi.
- Lahendamata kontuuriettepanek avaneb koos oma ringidega rollide määramiseks ega kinnitu iseenesest; ainult vektorjoontega PDF-i saab kahe punkti ja käsimõõduga kalibreerida.
- Eksport eelvaatab püsivalt nime → failitee vastendust ja detailipõhiseid vigu enne kirjutamist, näitab pärast salvestamist iga faili tulemust ja ebaõnnestumise põhjust, väldib kokkupõrkeid, loob uue seansikausta ja avab tegelikud DXF-id sõltumatuks kontrolliks uuesti. Puuduvat kogust ei märgita tuvastatud koguseks 1.
- Töövoog: [PILDIST_DXF.md](PILDIST_DXF.md). Integratsiooni, paketi ja kohaliku näidise vastuvõtu seis: [valideerimisaruanne](docs/superpowers/plans/2026-10-20-image-to-dxf-validation.md). Selle kirje lisamine ei tähenda veel paketi lõplikku vastuvõttu ega avaldamist.

### Puhastaja salvestuskaust (20.10)

- Üksik- ja pakipuhastajas on kohe nähtav salvestuskaust koos nupuga „Vali kaust…”. Puuduvat kaustavalikut küsitakse enne puhastuse algust; tühistamine säilitab varasemad tulemused.
- Valitud kaust antakse üksikpuhastajast pakipuhastajale kaasa ning seda kasutatakse sama akna järgmistel puhastustel ja salvestustel uuesti.
- Mõlemad puhastajad salvestavad iga ekspordi uude Puhastatud_… alamkausta, et originaalid ja varasemad tulemused jääksid alles. Pakipuhastuse JSON-aruanne säilib; hinnangulise PDF-i kalkulatsioon ei nõua kaustavalikut.

### Algjoonise valik ja graveering (19.10)

- Puhastaja näitab algobjekte nende kihtide ja värvidega kõrvuti puhastatud tulemusega. Joonelt või loendist saab valida lõikuse, graveeringu ja väljajäetavad objektid; ebaselged failid lähevad ülevaatusjärjekorda.
- Ajutised näidisreeglid rakenduvad ainult valitud üleslaaditud pakile. Eelvaade näitab sobivaid faile; muudatus tühistab varasema kinnituse. Vaade, tööala ja mõõt jäävad failipõhiseks. Tagasivõtmine, taastamine ja uue paki lähtestamine.
- Avatud siselõiked ja graveerimisrajad säilivad projektis, kalkulatsioonis, nestimise detailides ja kontrollitud DXF-is (CUT roheline, ENGRAVE kollane). Graveering ei muuda detaili pindala, avasid ega lõikeaega; hinnastamata graveeringu kohta kuvatakse teade.
- Piiridel puutuvate avakandidaatide valik kasutab sama sisalduvust kui detaili koostamine ja nõuab kuju ülevaatust. Programm ei otsusta operaatori eest, kas ava on täis- või poolring.
- Toetamata valitud geomeetria, reeglitevastuolu, tööala piiri ületav objekt ja vahepeal muutunud algfail blokeerivad kinnituse. Algjooniseid ei kirjutata üle. Käesolev muudatus ei lisa sorteerijat ega automaatset graveeringu hinnastamist.

### Lõikeaja ja inimfaktori lisad (19.10)

- Seaded → Lõikeaeg ja inimfaktor: uus materjalirühma ja paksuse ajalisandite tabel. Ajalisand % ja lisa min/detail rakenduvad kõigile masinatele ning LTT, PAR, kalibreeringu ja reeglite ajale.
- Töö lõikeaeg = baaslõikeaeg × (1 + ajalisand / 100) + kogus × lisa min/detail. Vaikimisi 0 ja 0; seadistusaeg ja käsitsemisaeg jäävad seniseks.
- Tabeli paksused tulevad materjalide andmetest; materjalirühma filter, koma/punktiga sisestus ja vigase väärtuse salvestuse keeld. Salvestatud puuduva materjali read säilivad.
- Seade cut_time_adjustments liigub settings.json-i, seadete paketi ja ühise serveri seadete kaudu. Vigased ja korduvad reeglid ei impordi.
- Arvutuse selgitus näitab ajalisandit eraldi. Nesti PDF loeb aja ekspordi hetkel kalkulatsiooni ridadest, nagu Monitori XLSX, et vana paigutus ei näitaks pärast seadete muutmist vana aega.

## 2.7.29 — 15.10.2026

Jüri 14.10: TwinLine vastused 1–5 (masin, detaili kaupa, tavavahe, 0 mm, masinal proov hiljem) ja „paljud DWG-failid viskab errorisse”. Lisaks leidis sõltumatu kontroll nestingu mootori kokkukukkumise (ühesugused kettad), millele on nüüd automaatne ümbertöö. Tehtud 2.7.28 peale (arendajapool, Laur + Claude).

TwinLine (ühislõige) masinapõhiselt ja detaili kaupa (Jüri 14.10):

- (1) Ainult Laser 1 ja Star 12: `machines.json` uus väli `twinline` (tarnitud Laser 1 ja Star 12 sees, Disc, Fiiber ja Gaas väljas; puuduv võti = need kaks masinat). Masinad-lehel veerg ja märkeruut „Masin tohib TwinLine'i (ühislõiget)”. Nestingu lehe märkeruut „TwinLine (ühislõige)” on lubatud ainult sellise masinaga; teise masina valimisel (ka projekti avamisel) lülitub see välja ja olekurida ütleb põhjuse. Kui TwinLine'iga arvutatud paigutus jääb lehele masinaga, mis TwinLine'i ei luba, ei saa seda käsitsi muuta ega eksportida enne uut arvutust (selge teade). Veebitöö `twinLine` kehtib ainult sellise masinaga.
- (2) Detaili kaupa: Kalkulatsiooni tabelis uus veerg „TwinLine”. Neljakandilised detailid (välisserv on ristkülik: neli sirget serva täisnurgaga, augud lubatud, pööratud ristkülik ka) on vaikimisi sees, muud väljas; valiku saab detaili kaupa muuta ja see salvestub projekti. 2.7.28 projekt (TwinLine kogu tööle) avaneb nii, et kõik selle paigutatud detailid on TwinLine-detailid.
- (4) Kiire laius 0,125 mm (Seaded → „TwinLine kiire laius”) on vahe ainult kahe TwinLine-detaili vahel; kõigil teistel paaridel (TwinLine ja muu detail, kaks muud detaili) kehtib tavaline paksusepõhine vahe (3). Kontroll ja käsitsi liigutamine / pööramine / lisamine arvestavad vahet paari kaupa.
- 0 mm ei ole enam lubatud vahe ilma TwinLine'ita: 0 mm kinnitust enam ei küsita, väli läheb punaseks teatega. Vana projekt, kus vahe oli 0, avaneb automaatse vahega (väli tühi) ja olekurida ütleb seda.
- Segatöö: lahendaja (PackingSolver) teab ainult ühte vahet kogu ülesandele, seega nestitakse materjali ja paksuse rühm, kus on nii TwinLine-detaile kui muid, jaotusena: TwinLine-detailid oma lehtedele (kiir kõigil nende paaridel), muud detailid oma lehtedele (tavavahe), seejärel pakitakse mõlema viimased lehed kokku tavavahega. Teine kandidaat on tavavahe kõigile; parem võidab, seega TwinLine sees ei vaja kunagi rohkem lehti kui väljas. Mõõdetud (sünteetilised tööd, leht 3000 × 1500, 60 s): segatöö 1488 tk 6,921 → 6,710, ristkülikuterohke töö 1640 tk 3,876 → 3,587, väike segatöö 372 tk 1,739 → 1,703 lehte (viimane leht pikkuse järgi); TwinLine-detailide vahe 0,125 mm, kõik muud paarid ≥ 5 mm. Nestingu leht näitab segatöös paranevat paigutust jooksvalt.
- Sõltumatu kontroll (14.10): ristküliku tuvastus oli perforeeritud plaadil (4800 auku) ruutsõltuv (1,7 s → 11 ms); SVGnest aken kasutas vahet 0 mm; segatöö ei näidanud vahetulemusi; TwinLine sees võis vaja minna rohkem lehti kui väljas (suured muud detailid + palju väikseid ristkülikuid: 5 → 4 lehte); masina vahetamisel jäi TwinLine'i paigutus muudetavaks. Kõik parandatud ja testitud.
- Konfiguratsiooni uuendus 2.7.29 lisab 2.7.28 ja varasemale paigaldusele igale tarnitud masinale võtme `twinline` (kasutaja enda väärtus jääb, tundmatu masin jääb muutmata); seadete pakett kannab võtme kaasa. Päris TwinLine'iga lõikamine masinal (Jüri punkt 5) on proovimata. Aruanne: `analyys\calc_2729\twinline.md`.

DWG puhastaja: „paljud DWG-failid viskab errorisse” (Jüri 14.10). Mõõdetud kogu korpusel (4736 DWG, `analyys\calc_2729\dwg_ulevaade.md`): 2.7.28 hulgipuhastaja annab 98,3–98,7 % punaseid ridu. Põhjus peamiselt üks: ACadSharp-i DXF-kirjutaja teatab 2007+ DWG-de `VisualStyle`-ist „Object not implemented” ja puhastaja pidas mitte-geomeetria objekti veaks, nii et teisendus katkes. Parandused (aruanne: `analyys\calc_2729\dwg_parandused.md`):

- Toetamata objektid ei ole viga (W1): visuaalstiil, mõõduseos, proxy-objekt jt mitte-geomeetria objektid jäetakse DXF-i kirjutamisel vahele (logis rida), proxy- ja tabeliolemid vahele hoiatusega, Region/3D-keha keeldumine nimetab olemitüübi. Lugemisel ei peata faili dubleeruv tabelikirje ja AutoCAD Mechanical osaloend (R1/R2).
- Puutuvad kontuurid (D2): kontuurid, mis puudutavad üksteist punktis, saavad detailiks (ava puudutab välisjoont ei tee avast eraldi detaili); lõikumine, ühine joonelõik ja iseennast lõikav kontuur, ka läbi tipu lõikuv, on endiselt keelatud.
- Raamita joonised ja plokivaated (D3/D4): kui paberiraami ei leitud ja kõigi kontuuride valik ei sobi kokku, valib puhastaja põhivaate ise, märgib valiku arvamuseks (kollane „valik on arvamus”, „Märgi kõik kasutatavad” seda ei märgi) ja pakub sarnase suurusega välisjooni vaate valikus (sinine). Joonise välimine ristkülik proportsiooniga 1,34–1,5, mis ümbritseb vaadet (nt 277 × 190 vasaku servaga raam), loetakse raamiks.
- Kui valitud kontuure ei saa detailideks teha, ei ole rida enam punane veateatega, vaid kollane „VAJAB KONTUURIDE VALIKUT”: fail avatakse üksikpuhastajas. Hoiatuste kordused (ainult käepide erineb) on üks rida koos arvuga.
- Eesti ja inglise tekstid nagu 2.7.28 (`DwgTexts`); uued tekstid tõlgitud. Mõõtmine uuel ehitusel, sama 4736 DWG-d: punane (viga) 98,3 % → 1,8 %, kasutatav (roheline + kollane + sinine) 1,3 % → 95,2 % (roheline 43 → 1288; 893 faili (kollane 602 + sinine 291) valik on arvamus ja tuleb ise märkida); 62 faili, mis 2.7.28 peal töötasid, annavad identse tulemuse (värv, kontuurid, valik, mõõtkava, suurus); ajapiiri, mälupiiri ja krahhi ei olnud. Kohe punaseks jäävad õiged juhud: tühi mudeliruum (14), 3D-objektid (52), Region/3D-keha (11), ainult mõõdud/UNDERLAY (4), liiga keeruline (4), puuduv plokk (1); mõõtkava teadmata 141.
- Sõltumatu kontroll (14.10), roheline rida valesti: kui paberiraami ei leitud, kontuurid puudutavad (leheraam ja selle märgid) ja põhivaadet ei saanud valida, jäid kõik kontuurid valituks ja rida oli roheline („9 detaili”: raam, märgid ja avad detailidena; 4 faili 1292 rohelisest, 62 muud raamita rohelist ei muutunud). Nüüd on see arvamus (kollane, `SelectionNoteAllTouching`) ja „Märgi kõik kasutatavad” seda ei märgi.
- Sõltumatu kontroll (14.10): puutumise reegel lasi läbi kontuuri, mis lõikab teist läbi tippude (kaks tippu teise kontuuri servas, üks pool väljas): `DrawingContours.Straddles` keelab need nagu enne; tähtis on Pythoni (PDF/pildi) tee, DXF-i importija jagab lõikuvad jooned tahkudeks ega anna selliseid kontuure. README rida „ilma lehe raamita jääb lõikumine blokeerivaks” oli aegunud ja parandati.
- Teadlik käitumise muutus: kaks 2.7.27 testi („kattuvad detailid ilma raamita jäävad blokeerituks”, `c-overlap.dwg` oodatud keeldumine) ja `adv_dwg_texts_et.txt` kuldne snapshot uuendati: kattuvad välisjooned ilma raamita annavad nüüd kollase arvamuse, mitte keeldumise.

Nestingu mootori ümbertöö (sõltumatu kontrolli leid, oli ka 2.7.28-s): lahendaja (packingsolver) kukkus kokku (väljumiskood 0xC00000FD, ka 1) ühesuguste ketastega – nt 24 × Ø50 (90 tippu), leht 1000 × 600, vahe 10, pööramine 90° või 45°, ≥ 20 koopiat – ja ühtegi detaili ei paigutatud („Nesting-mootor lõpetas veaga”). 60 või 180 tippu, vahe 5 või leht 3000 × 1500 töötasid; põhjus on lahendaja geomeetria mõnes erijuhus (ühe ketta tipu arvu muutes kukkumine kaob: 89 ja 91 tippu töötavad), seega parandatav ainult mootori sees, mida me ei muuda. Sõltumatu lõppkontroll (15.10) leidis kukkumise seose lubatud nurkadega: kui lubatud on kaks pooleringi võrra erinevat nurka (0° ja 180°), kukub lahendaja kokku (4 kettal 5-st); ainult 0°, 0° ja 90° või 0°, 45°, 90°, 135° puhul ei kukkunud ükski (15 mõõdet 15-st). Ketas, ristkülik jt näevad pooleringi pööramisel samasugused välja ja annavad lahendajale sama orientatsiooni kaks korda.

- Nüüd, kui mootor lõpeb kooditega 0xC00000FD, 0xC0000005 (juurdepääsurikkumine) või 1 ja ühtegi detaili ei paigutatud, proovib teenus sama rühma automaatselt uuesti (kuni 3 katset): (1) iga välisjoone pikimasse serva lisatakse üks tipp, mis lükatakse serva **väljapoole** 0,05 mm, (2) sama 0,1 mm, (3) päris kontuurid, aga lubatud nurkadest ainult 0–179° (180° ja suuremad jäetakse välja; ketas ja ristkülik ei kaota sellest midagi, muu kuju puhul on see parem kui paigutuseta). Muudetud kontuur sisaldab alati päris kontuuri (kunagi väiksem ei ole) ja nurgad on lubatud nurkade hulgast, seega lahendaja leitud paigutus kehtib päris detailile; paigutus loetakse ja kontrollitakse edasi PÄRIS kontuuride ja vahe reegli vastu (valideerija ei muutu), tipu-katsetel võib vahe selles ühes kohas olla kuni 0,1 mm suurem. Augud jäävad nagu on. Katset, mis lahendajale midagi ei muudaks (ükski serv ei sobi – liiga lühike või uus serv puudutaks teist kontuuri; või nurkade hulgas pole ühtki üle 179°), ei tehta.
- Ümbertöö käivitub ainult kokkukukkumisel ega muuda midagi tavatöödes (tavatöö teekond on sama kood ja logis ei ole „solver retry” ridu). Logis: „solver retry 1/3 …” ja tulemus. Järgmist katset proovitakse ka siis, kui lahendaja lõppes katses mõne teise kokkukukkumiskoodiga ja ühtegi detaili ei paigutatud. Kui ükski katse ei aita, jääb senine teade ja esimese jooksu tulemus. Ümbertööd ei tehta, kui kokkukukkumine nähti alles pärast max(30 s, 25 % jooksu ajapiirist).
- Lahendaja käivitatakse veateate aknata (`SEM_NOGPFAULTERRORBOX | SEM_FAILCRITICALERRORS`, laps pärib; väljumiskood on sama). Muidu hoiab Windowsi veateate aruandlus kokkukukkunud lahendaja protsessi elus (mõõdetud peidetud töölaual: väljumiskood nähtav 4,6–5,2 s pärast, režiimiga 0,2 s); nüüd on kokkukukkumine nähtav 0,2–0,8 s pärast ja ümbertöö algab kohe. Päris töölaual, kus Windows võib kasutajale „on lõpetanud töö” akna näidata, ei ole seda kontrollitud.
- Mõõdetud (sõltumatu lõppkontroll 15.10, päris lahendaja teenuse kaudu, ainult sünteetilised kettad): 28 tööst (Ø25–70, 90 tippu, 24 ja 40 koopiat, pööramine 90° ja 45°) kukkus lahendaja kokku 24 peal; ainult tipu-katsed (0,05 ja 0,1 mm) päästsid neist 4, koos kolmanda katsega (nurgad) kõik 24. Teine komplekt (ellips, rõngas, kaks ketast, ketas + ristkülikud, vahe 3 ja 25 mm, suured lehed): 4 kukkumisest 4; kolmas (tippe 78–120, Ø28 / 44 / 60, 30 koopiat): 7-st 7. Kõik paigutused kehtivad päris kontuuridel (lähim vahe ≥ vahe, valideerija ei eemalda midagi). Varasem hinnang „tipu-katsed aitavad 14-l 16-st” ei kordunud (tipp aitab ühe serva kohta 3–20 %); kukkumise sõltuvus kontuurist on kaootiline, garantiid ei ole.

Testid: täis `tests\run-all.cmd Release` peidetud töölaual (22 komplekti, ~4560 kontrolli; täisehitus `--no-incremental` 0 viga, 0 hoiatust). Liitja esimesel jooksul 20 komplekti rohelist, kaks ajatundlikku kontrolli kukkus koormatud arvutil (teised sessioonid): Nesting.Regression „deadline preserves the best validated layout when a solver stays alive after writing it” (piir 4 s) ja Nesting.Quality „L-paneelid ja ribad 20 tüüpi × 7, 45°: 20 lehte ≤ 19” (kukub koormatud arvutil ka muutmata 2.7.28 peal). Mõlemad komplektid korduskäigul eraldi peidetud töölaual rohelised; sõltumatu lõppkontrolli täisjooksul (15.10) läbisid kõik komplektid ühe korraga. Uus `DiscCrashRetry` jookseb Nesting.Regression'i lõpus. Komplektid: Nesting.Regression 514, Input.Regression 185, Dxf.Import.Regression 355, CutTime.Calibration 252, Monitor.Export 238, CuttingParameters 238, Machines.Config 227, Web.TwinLine 29, HumanFactor 136, FinalCheck 379, Settings.Package 76, Config.Upgrade 140, Quote.History 29, Licensing 24, Runtime.Policy 10, LicenseServer 26, Update2718 21, Update2719 17, Step.Import 91, Ui.Smoke 1428, Nesting.Quality 94, Nesting.Responsiveness 52. Uued: Nesting.Regression `DiscCrashRetry` (75 kontrolli: kontuuri geomeetria – muudetud kontuur sisaldab päris kontuuri ega puuduta ennast; nurgad 0–179°; võltslahendajaga katsete arv ja logi (kokkukukkuv, kood 1, kood 7, töötav, kuju mille servale tippu ei mahu, pööramiseta, kokkukukkumise kood muutub katsetes, lahendaja pärib veateate aknata režiimi); päris lahendajaga kokkukukkuvad kettatööd (24 / 20 / 100 tk, pööramine 45°, augud, Ø20, Ø45, Ø30, Ø40 × 40 tk, Ø55 pööramine 45°) – enne 0 detaili, pärast kõik paigutatud ja valideeritud, vahe ≥ 10 mm päris kontuuride vahel; tavatöös ümbertööd ei ole), TwinLine (112 + 24 + 87 kontrolli), Machines.Config, Config.Upgrade, Settings.Package, Monitor.Export ja Web.TwinLine TwinLine'i masinaväli kohta, Ui.Smoke `TwinLineSmoke`, `TwinLineKontrollSmoke`, `TwinLineKontrollMasinSmoke` ja `DwgRepairs2729Smoke`. Programmi käivituskontroll: `Calculaator.exe` peidetud töölaual 25 s, `CALCULAATOR_LOG_DIR` ajutisse kausta (app.log tekkis seal, kasutaja enda logikausta ei kirjutatud), versioon 2.7.29, ilma veata, tipp 171 MB.

## 2.7.28 — 13.10.2026

Jüri 09.10: „paksust ei tohi vaikimisi valida” (T) ja DWG puhastaja ridade tekstid ingliskeelses vaates inglise keeles – „las jääb inglise keelde” (L). Jüri 13.10: TwinLine (ühislõige) – tavaline detaili vahe reegel, kui see on väljas, ja kiire laius kahe detaili vahel, kui see on sees. Tehtud 2.7.27 peale (arendajapool, Laur + Claude).

- Paksust ei vali programm kunagi: paksuse valik jääb „— paksus —”, kuni operaator valib. Ükski import (DXF, DWG puhastaja, STEP 2D pind, uus rida, nesti CAD-import, käsitsi detail) ei anna enam vaikimisi 3 mm; ridade paksuse veerus on „—” ja hind on 0 kuni valikuni.
- Margi, materjali rühma või seisundi vahetus nullib paksuse ja ridade paksuse (5 mm teras ja 5 mm alumiinium on eri hind): paksus tuleb uuesti valida. Salvestatud projekti või pakkumise paksus taastub (andmed, mitte vaikevalik); vana projekt ilma paksuseta jääb valimata. BOX-faili ja STEP-i oma paksus jääb.
- Kui ridu on ja paksus on valimata, on paksuse valik punase äärise ja vihjega „Vali paksus”; impordi kokkuvõttes on rida „Paksus on valimata”.
- Nestimine ning nesti XLSX ja XML eksport peatuvad teatega „Mõnel real on paksus valimata: vali Kalkulatsioonis paksus.” (ka siis, kui lõppkontrolli küsimus on seadetes välja lülitatud). Nesti PDF ja DXF eksport seda väravat ei kasuta.
- Lõppkontroll: paksuseta rida on viga (rida nimetatud). Nähtav muutus: H4 hoiatus „detail 3” DXF-il kadus (seda andis vaikepaksus) ja failinime paksusemuster (`final_check.filename_patterns`) hakkab tööle.
- DWG puhastaja (hulgi- ja üksikpuhastaja) ridade tekstid – tulemus ja põhjus, hoiatused, olekurida, mõõtkava ja vaate valiku laused, vead – on ingliskeelses vaates inglise keeles. Eestikeelne vaade on endine (baitideni sama). Logiread, väljundkaust ja failinimed jäävad eesti keelde.
- Pythoni impordimootor (kui paigaldatud) annab hoiatused ja vead inglise keeles, kui liides on inglise keeles. Kalkulatsiooni veerg „Import” jääb eesti keelde.
- Juba arvutatud read ei tõlgi ümber, kui keelt vahetada: uus „Puhasta kõik” teeb. Ingliskeelne sõnastus vajab Jüri ülevaatust.
- TwinLine (ühislõige), Jüri 13.10: „Kui TwinLine on välja lülitatud, siis kehtib tavaline detaili vahe reegel. Ja kui TwinLine on sisse lülitatud, tuleb kahe detaili vahele arvestada 0,125 ehk kiire laius.” Nestingu lehel detailide vahe välja juures on uus märkeruut „TwinLine (ühislõige)” (ingliskeelses vaates „TwinLine (common cut)”); see on selge lüliti, mitte 0 mm vahe tähendus.
- TwinLine sees: kahe detaili vaheline vahe on kiire laius – Seaded → nestingu juures „TwinLine kiire laius (mm)” (`twinline_beam_mm`, vaikimisi 0,125, vahemik 0–2; kuulub seadete paketti, eksporti ja importi). Detailide vahe väli on hall ja näitab „0,125 mm (TwinLine)”; paksuse väikseimat vahet ei rakendata ja 0 mm kinnitust ei küsita. Lehe servavaru ei muutu. Kehtib kõigil teedel: peamine lahendaja, vana nesting, SvgNest aken, käsitsi liigutamine / pööramine / dubleerimine, lõplik kontroll, korduslehed, lehe säästmise otsing, detailid aukudes, mitu lehesuurust ja veebitöö (`twinLine`). Kontroll lubab TwinLine'i vahest ainult 0,001 mm alla (tavavahel 0,01 mm), et kahe detaili vahe ei jääks kiirest väiksemaks.
- TwinLine väljas: täpselt nagu 2.7.27 (paksuse väikseim vahe, tühi väli = automaatne, 0 mm nõuab kinnitust); kiire laiust ei lisata automaatselt. Kõik tulemused, kus vahe on > 0 ja TwinLine on väljas, on 2.7.27-ga samad (kontrollitud baitideni võrdluses).
- Detaili mõõt, pind, hind, kaal ja lõikeaeg / lõikepikkus ei muutu; ekspordis (DXF, PDF, XLSX, XML) on detailid oma õige kujuga, ainult paigutus arvestab vahet. Nesti PDF ütleb „Detailide vahe 0,125 mm (TwinLine)” (ingliskeelses vaates „Part spacing 0.125 mm (TwinLine)”). Lüliti salvestub projekti ja nestingu olekusse; vana projekt avaneb TwinLine väljas.
- Detaili omadus `TwinLineAllowed` ei ole kasutajale kuskil muudetav (ei UI-s, impordis, projektis ega veebis), seepärast on TwinLine töö lüliti ja kehtib kõigile töö detailidele; nesting seda omadust ei kasuta. Kui hiljem tehakse detaili kaupa lüliti, peab `TwinLineAllowed = false` detail naabriga hoidma tavalist vahet.
- Teada: TwinLine väljas ja vahe 0 mm (kinnitatud) paneb detailid kokku ja kontroll eemaldab kokkupuutuvad detailid – nagu 2.7.27-s; sama juhtub TwinLine sees, kui seade „TwinLine kiire laius” on 0. Päris TwinLine'iga lõikamist masinal ei ole proovitud.
- Testid: kõik 21 komplekti rohelised (4165 kontrolli); uued Ui.Smoke jaotised (paksus, DWG tekstid eesti kuldse snapshotiga ja inglise vaates ilma eesti tekstita, Pythoni töötaja keel, TwinLine), FinalCheck +13 kontrolli, Nesting.Regression TwinLine (78), Config.Upgrade ja Settings.Package TwinLine'i seade; täisehitus 0 hoiatust.

## 2.7.27 — 08.10.2026

Jüri 07.10: kõik „Puhastamata joonised” korraga → puhastaja jookseb kokku ega pane jooniseid mõõtkavasse; nesting on läinud halvemaks
(TB Works 20 detaili × 5 komplekti: 15 lehte, kuigi 14 mahub); vastused L1–L9. Tehtud Jüri 2.7.26 peale (arendajapool, Laur + Claude).

- DWG puhastaja: 8 joonisest 4 ebaõnnestus – kolm R14 faili „Fail on tühi” (mudeliruumi ploki vana nimi: teisendus kirjutas tühja DXF-i), üks „Suletud kontuurid lõikuvad” (kirjanurga ja raami kontuurid lõikusid omavahel ja import blokeeris kogu joonise). Nüüd 8/8 jõuavad kontuurideni.
- R13/R14: ainult mudeliruumi plokk saab standardnime, paberiruumi vaated ei lähe detaili hulka; tühi mudeliruum annab oma teate.
- Lõikuvad kontuurid ja lahtised jooned ei blokeeri, kui suletud detail on olemas; kirjanurk ei ole enam detail.
- Mõõtkava tuleb joonise enda mõõtudest (kuvatud arv ÷ joonistatud pikkus, DIMLFAC); massimärge ja lehe suurus on vihjed. 1:6 joonis saab ×6 (enne läks 6× liiga väikesena).
- Hulgipuhastajas veerud Olek, Mõõtkava ×, Tegelik laius mm, Suurus mm ning roheline / kollane / punane tulemus koos põhjusega; mõõtkava või laiuse saab ise sisestada.
- „Märgi kõik kasutatavad” ei märgi mõõtudeta, eeldatud, teadmata ega vastuolulise mõõtkavaga ridu (Jüri otsus) – need märgib operaator.
- Mitu sarnast vaadet: fail tuleb eraldi loendisse ja vaate valib operaator (valikuaken; üksikpuhastajas loend „Vaated”, ka väikseimas aknas vähemalt üks kaart).
- DWG teisendus käib eraldi alamprotsessis ilma aknata, mälu- ja ajapiiriga: rikutud 12 KB fail võttis varem 4 GB mälu ja võis programmi logita sulgeda. Iga faili otsus ja viga on app.log-is ([Puhastaja]).
- Nesting: lehe säästmise otsing ühe lehesuurusega – kui viimane leht on hõre ja detailid mahuvad ühe lehe võrra vähemale, üks lisajooks kõigi detailidega (peen kujupakkimine, eesmärk n−1 lehte); vastu võetakse ainult parem tulemus.
- Miks 2.7.26 andis 15: põhiotsingult võeti 40 % ajast reserviks ja järelotsing pakkis ainult hõredaid lehti ümber, terve paigutus ei saanud ühe lehe võrra väiksemaks. Reserv on eemaldatud, Jüri järelotsing jääb tagavaraks (pärast säästetud lehte ainult viimase lehe lühendamine, ≤ 10 s).
- TB Works × 5 (3000×1500, automaatne aeg): 14 lehte igas jooksus; 90° 30–35 s (2.7.26: 15 lehte, 41–42 s), 45° 36–42 s (2.7.26: 15 lehte, 47–50 s). × 8 23 lehte 31–36 s (2.7.26: 48 s); teistel töödel sama lehtede arv.
- L9: mitu lehesuurust lähevad mootorile vaikimisi suurimast väiksemani; nestingu lehe vaikevalik on „Suurim esimesena”, „Peamine esimesena” ja „Väikseim esimesena” jäävad valikuks.
- Vanad projektid: 2.7.17 ja vanema faili „Peamine esimesena” oli tolle aja vaikeväärtus ja avaneb „Suurim esimesena”-na; 2.7.18+ failis (ja „Väikseim/Suurim esimesena”) jääb kasutaja valik.
- STEP-import lehtmaterjalile (Kalkulatsioon → CAD fail, ka koostud): lamedad detailid ridadeks; painutatud, toru / profiil ja muu näidatakse põhjusega, kuid ei lisata.
- STEP-i rea paksus on STEP-ist, hind / kaal / lõikeaeg valitud materjali selle paksuse kirjest; kirje puudumisel jääb rida hinnata. Märgistusjooni STEP-ist ei tule.
- STEP-i paigaldus: programmi kaustas `Setup-Import.cmd step` (Python 3.11–3.13, OpenCascade ~45 MB). Kui tugi on paigaldatud, kuid ei käivitu, näitab teade tegelikku põhjust (nt liiga pikk kaustatee).
- Jüri otsused: „✔ Arvuta” jääb peidetuks; mõõtudeta / eeldatud mõõtkavaga joonist ei märgita ise; mitme vaatega joonisel valib vaate operaator; gaasi ja lõikeparameetrid valib operaator (valitud gaas kehtib, tühi = materjali soovitus) – seal arendust ei tehtud.
- Testid: kõik 21 komplekti rohelised (ka varem punased Ui.Smoke, CutTime.Calibration, CuttingParameters, Nesting.Quality); Licensing, Runtime.Policy, LicenseServer, Update2718 ja Update2719 on lahenduses ja run-all'is; täisehitus 0 hoiatust.
- Väiksemad: heleda teema vahekaardi hover, Lõikeaja vahekaardi ingliskeelsed tekstid ja PAR-mudeli vihje, `Setup-Import.cmd` jälle LF-reavahetusega.
- CAD-is avatud DXF / BOX faili saab nüüd lugeda (jagatud lugemine); kui teine programm hoiab faili lukus, tuleb teade „Fail on teises programmis lukus – sulge see seal ja proovi uuesti” (enne tuli arusaamatu viga). DWG teisenduse vea põhjus on eesti keeles, puhastaja logis „mõõtkava teadmata”, STEP-i kokkuvõttes pole enam „STEP import:” eesliidet.

### 2.7.27 üksikasjad: STEP-import lehtmaterjalile — 07.10.2026

Tehtud FinEst Steeli arendajapoolel (Laur + Claude) omaniku otsuse 05.10.2026 järgi: lamedate laserdetailide (lehtmaterjal) STEP-tugi
Calculaatorisse; **toru toetust praegu ei taheta**. Valmis esmalt 2.7.17 (`9913bac`) peal (haru `feat/2718-step-sheet`) ja on seejärel
**tõstetud Jüri 2.7.26 (`2d59976`) peale** (haru `fix/2727-step`, punkt 10) ning liidetud versiooni 2.7.27 (ülal). Jüri kirjeid ei ole
ümber nummerdatud ega muudetud. Eeluuring ja prototüüp (3673 STEP-faili,
5294 detaili): `analyys\step_sheet_2026-10-05\spike\aruanne.md`; teostus ja mõõtmine toote kooditeel:
`analyys\step_sheet_2026-10-05\aruanded\impl.md`; tõstmine: `analyys\step_sheet_2026-10-05\aruanded\port_2727.md`.
Seis pärast ülevaatuse (voor 1, punkt 8) ja vastuvõtu (voor 2, punkt 9) parandusi; ehitus- ja testitulemused Jüri 2.7.26 peal on punktis 10
(arvud, mis on mõõdetud 2.7.17 peal, on seal märgitud iganenuks).

1. **Mida kasutaja näeb.**
   - Kalkulatsioon → **CAD fail** võtab lisaks DWG- (Jüri hulgipuhastaja), DXF- ja BOX-failidele ka `*.step`, `*.stp` (ka koostud, mitu faili
     korraga). **Segavalik** (DWG + DXF + BOX + STEP) tehakse selles järjekorras: kõigepealt DWG / DXF / BOX (üks puhastaja aken, üks
     ühikute samm, read ühe jutiga, üks kokkuvõte), seejärel STEP (oma töötaja ja aken „STEP-i detailid”); kui kasutaja katkestab esimese
     osa, STEP-i osa ei käivitata.
   - Aken **„STEP-i detailid”**: iga detail eraldi rea (nimi, fail, **kogus**, paksus, mõõt, augud, lõige m, tunnused, olek), märkeruut,
     „Vali kõik lamedad”, „Tühjenda valik”, „Koostude arv” (korrutab kõik kogused), „Liida ühesuguse kujuga detailid” (vaikimisi sees).
   - **Lame lehtdetail** (kaks suurt paralleelset tasapinda, paksus 0,2–40 mm) on vaikimisi märgitud ja läheb ridadena kalkulatsiooni
     sama tsükliga mis DXF (duplikaadi kogus liidetakse). Rea **nimi on faili nimi** (nagu DXF-il), koostul „fail – detail” või „fail – #n”
     (STEP-i sisemine tootenimi „product-<uuid>-body 1.0.0.0” ei ole nimi, vt punkt 9). Rea **paksus on STEP-i enda** (nagu BOX-il):
     **hind, kaal ja lõikeaeg tulevad valitud materjali (grupp + mark) kirjest selle paksusega**, mitte kalkulatsioonilehel valitud
     paksuse kirjest, ja paksuse valiku muutus STEP-i rida ei kirjuta üle (DXF-i read järgivad valikut nagu varem); kui materjalil
     STEP-i paksuse kirjet ei ole, jääb rida hinnata (Jüri 2.7.19+ reegel „puuduv paksus ei kasuta teist kirjet” kehtib ka STEP-i reale: hinda,
     kaalu ega lõikeaega ei arvutata) ja veerg „Import” hoiatab. Lõppkontroll H4 võrdleb STEP-i paksust rea
     paksusega, H1 valitud paksusega; kui valitud paksus erineb, märgib seda ka veerg „Import” (info).
   - **Painutatud detail** ei lähe ridadesse: „Painutatud detail – vajab lahtikäänamist; impordi lahtilõigatud DXF” (tööriistavihjes
     painete arv, sisemine raadius, paksus ja plekipindala hinnang). **Toru / profiil** → „Toru / profiil – toetus tulemas”, **latt,
     klots** → „Ei ole lehtdetail – <põhjus>” (nt „10 % mahust jääb väljapoole plaati”), terav painutus (äärikuga: ulatuv osa vähemalt sama kõrge kui paksus) → „impordi lahtilõigatud DXF”; madal äärerant → täpsem põhjus.
     Neid ridadesse ei lisata. Igal STEP-real veerus „Import” ja akna sissejuhatuses: „Märgistusjooni STEP-ist ei tule – märgistus lisa
     vajadusel käsitsi”.
   - **2D pind** (STEP ilma ruumalata) on lame detail ilma paksuseta: ainult kasutaja märkel, rida kasutab valitud paksust ja hoiatab.
   - **Osalise sügavusega tunnused** (süvistus, astmeline ava, tasku, graveering, faas, koonusjas süvend, serva ümardus, keere) on
     märge veerus „Import” – läbi ei lõigata ja hinda ei lisata.
   - **Peegelpildid** (vasak / parem) jäävad eraldi ridadeks (nende lõikekontuur on erinev); sama kujuga detailid (ka erinevate
     nimedega) liituvad üheks reaks, nimed jäävad vihjesse.
   - Komponent paigaldamata → selge teade „Käivita programmi kaustas Setup-Import.cmd step” (DXF / BOX töötab nagu enne). Aken ei
     seisa analüüsi ajal, edenemisaken katkestab kogu töötaja protsessipuu.
2. **Kuidas töötab.** `tools\step_import` (Python, OpenCascade): `sheet_step.py` loeb STEP-i (koost, pesastatud esinemised
   korrutatakse), klassifitseerib detaili (lame / painutatud / mitte-leht), lamedal leiab läbilõike kihtide ühendina (tasku ja
   graveering on materjal, süvistus jätab kitsaima läbiva ava), kaared säilivad (kõõluviga ≤ 0,02 mm, kaare veerandipunktid on tipud
   nagu DXF-lugejas). `worker.py` on partiitöötaja (üks protsess, palju faile; `request.json`, `results.jsonl`, `progress.json`,
   `response.json`; vigane fail ei peata partiid; `--check`). C# `StepImportService`: peidetud protsess (`UseShellExecute=false`,
   `CreateNoWindow=true`), liikumispõhine ajapiir (60 s + 40 s megabaidi kohta faili kohta, kogu partiil lisaks 10 s faili kohta),
   tardunud või kukkunud (natiivne krahh) faili märkimine ja töötaja taaskäivitus pärast seda faili, Windowsi tööobjekt (töötaja
   sureb rakendusega, mälupiir 4 GB), keskkond `OPENBLAS/OMP/MKL_NUM_THREADS=1` (muidu 0,75–1,4 GB mälu protsessi kohta ja natiivsed
   krahhid). `StepPartMapper`: lame detail → `Part` (välis- ja siseringid, täpne lõikepikkus ja netopindala, torked, STEP-i paksus,
   `SourceMeta` lõppkontrolli jaoks, täpsed jooned / kaared `step_segments` tulevase kaartega ekspordi jaoks).
3. **Paigaldus.** `Setup-Import.cmd step` (võrgust: OCP ratas 45,5 MiB, kettale ~167 MiB; Python 3.11–3.13) või ilma võrguta
   `Setup-Import.cmd step <ratastekaust>` / kaust `ImportTools\step\wheels`; paigaldus kontrollitakse `worker.py --check` käsuga.
   Versioon fikseeritud (`cadquery-ocp-novtk==8.0.1.0.0`). `Setup-Import.cmd` ilma argumendita teeb sedasama mis enne (2.7.27: fail on
   jälle LF-reavahetusega nagu Jüri omad; kõik kaheksa `goto` hüpet on LF-failis kontrollitud). Kui töötaja ütleb „OCP puudub”, kuid
   pakett on paigaldatud (nt Windows ei lae teeke liiga pika kaustatee tõttu), näitab teade töötaja tegelikku põhjust, mitte paigaldusvihjet. Litsentsid: OCCT LGPL-2.1 + Open CASCADE erand, OCP Apache-2.0; märge „Programmi info” aknas ja
   `tools\step_import\README.md`; Vares_TubeCalc `tubestep.py` ideed viidatud `sheet_step.py` päises.
4. **Mõõdetud toote kooditeel** (töötaja + C# kaardistus, kliendi failid kohapeal, aruandes ainult arvud ja anonüümsed id-d;
   `aruanded\impl.md`):
   - **STEP-rida vs sama nimega DXF-rida** (131 lamedat paari, igaühes üks STEP-rida ja üks DXF-rida kalkulatsiooni lehe koodiga; DXF
     loetud Calculaatori enda DXF-lugejaga): **geomeetria ühtib** – paksus 130 / 131, pindala (≤ 0,5 %) 129, ümbrismõõt 128, kuju kattub
     rasteriga (ilma peegeldamata) 130 / 131; erinevad on teise versiooni joonised ja üks külgvaade (t = 30 mm). **Rea lõikepikkus ja
     torked ühtivad aga ainult 65 / 131 paaril (49,6 %)**: 63 paaril on DXF-is avatud märgistus- ja abijooned (kokku 612, mediaan 8 detaili
     kohta), mida DXF-i import loeb lõikeks ja mida STEP ei kanna; neil paaridel on DXF-i lõikepikkus 11,0 % (mediaan, suurim 18,5 %) suurem,
     torkeid rohkem ja STEP-rea lõikeaeg 15,9 % (mediaan, suurim 36,5 %) väiksem. Pärast DXF-i avatud joonte mahavõtmist ühtivad kõik
     mõõdikud 127 / 131 (96,9 %). Varasem „128 / 132 (97,0 %) ühtib kõigis mõõdikutes” oli suurima suletud kontuuri ja selle aukude
     mõõdik, **mitte rea lõikepikkus ja torked**: märgistusega detaili STEP-rida on odavam kui sama detaili DXF-rida (märge igal STEP-real
     veerus „Import”; lahtine omaniku küsimus p 7).
   - **Vares’i koost** (129 esinemist, 17 alamkoostu, sügavus 3; lehe kaudu, 07.10.2026): **28 lamedat rida = 58 tk** (enne ülevaatuse
     parandusi 31 rida / 60 tk), 38 toru / profiili (41 tk), 7 painutatud (18 tk), 3 kompaktset (10 tk) ja 1 „ei ole lehtdetail – plaadi serv
     läheb plaadist veidi üles (madal äärerant, ei ole painutus)” (2 tk; vastuvõtul 2 oli see „terav painutus”) = 129 tk; „koostude arv 2” → 116 tk, kasutaja valik 2 rida → 9 tk. Aeg lehe kaudu **44 s tugevalt koormatud arvutil**
     (31 s vähem koormatud arvutil 06.10; spike’i oma töö 125,7 s); ainult ekstraktor 29–47 s CPU (954139e 29–43 s). Vares’i profiilid
     (UPN, nurk, nelikant, ümartoru) ja neli „plekk” testi (kõik painutatud, veeretatud plaadid) ei lähe ühtegi rida.
   - **Kogu korpus** (3673 faili): 3673 korras, **0 viga, 0 krahhi, 0 ajapiiri, 0 taaskäivitust**; klassid ühtivad spike’iga (lame tahk
     306 detaili / 433 tk 152 failis, 2D pind 1413, painutatud 474 / 481, mitte-leht 3101); **1175 faili ühe partiina 918 s** (0,78 s faili
     kohta, mediaan 0,57 s) tugevalt koormatud arvutil, samas koormuses 954139e 980 s – 06.10 hommikune 195 s (0,17 s faili kohta) oli
     vaba arvutiga ega ole selle arvutiga praegu korratav; mälu tipp (harness + 3 töötajat) 551 MB.
5. **Testimisel leitud ja parandatud.** (a) `progress.json` asendus (`os.replace`) kukkus aeg-ajalt `PermissionError`-iga, kui
   Calculaator luges vana faili – töötaja suri ja teenus käivitas ta iga mõne faili järel uuesti (19 sünteetilist faili: 2–5
   taaskäivitust); nüüd kordab asendust ja progress ei peata partiid (0 taaskäivitust, 60 faili 0,5 s). (b) Mitte-lehtdetaili mõõdud
   võeti tippudest: ümartoru D40×3×300 oli „300 × 3 × 0”; nüüd servade punktidest „300 × 40 × 40” (ümarate detailide alamliigid
   nihkusid: kompaktne 20 → 39, õhuke pöördkeha 23 → 7; mitte-lehti kokku endiselt 3101). (c) OCP DLL-id ei lae, kui virtuaalkeskkonna
   tee on ~230 märki pikk – `Setup-Import.cmd step` tuvastab selle (`--check`).
6. **Testid.** Uus komplekt `tests\Step.Import` (sln-is ja `run-all.cmd`-s): võltstöötaja on testi exe ise (Pythonit ei vaja), päris
   töötaja kuldvastused sünteetilistele STEP-idele (`Golden\*.json`); kontrollib protokolli, vigaseid ja puuduvaid faile, krahhi ja
   tardumist, tühistamist, käivitusvigu, ajapiire, keskkonna otsingut, kaardistust, ingliskeelsete tekstide täielikkust ja
   `Setup-Import.cmd` kasutust; kui impordikeskkond on olemas (`CALCULAATOR_STEP_PYTHON`), jooksevad lisaks päris töötaja (kuldfailide
   värskus) ja Pythoni unittest, muidu SKIP. `Ui.Smoke` sai jaotise „STEP import”: dialoog ja `CalcPage.ImportStepFilesAsync` (rida,
   paksus, H4, painutatud jääb lisamata, duplikaat, krahhinud fail, puuduv komponent, UI-lõim vaba); aknaid ei avata
   (`StepImportHooks`). Sünteetilised STEP-id (24, väikesed, kliendi andmeid ei ole) on `tests\step_import\fixtures`.
7. **Piirangud ja lahtised.** Ainult lamedad detailid; painutatud detaili jaoks DXF (lahtikäänamist ei tehtud); toru / profiil
   „toetus tulemas”. Kontrollimata: Python 3.13 (cp313 ratas), puhas arvuti, AppLocker / viirusetõrje, tegelik võrgukiirus –
   **esimene paigaldusproov Jüri arvutis on vajalik**. Plaat või latt (t ≥ 25 mm, laius / paksus < 3) saab hoiatuse. OCP ratas ei
   sisalda litsentsifaile ja pakib kaasa FreeImage / LibRaw jt; Calculaator ei levita OCP-d (pip paigaldab kasutaja arvutisse),
   ratastekausta jagamisel tuleb litsentsid üle vaadata. Töötaja kasutab Pythonit ainult STEP-i jaoks: DXF / BOX import on endiselt
   täielikult C#-s. **Märgistusjooni STEP-ist ei tule** (STEP annab ainult kontuurid ja augud): STEP-rea lõikepikkus, torked ja
   lõikeaeg on sama detaili DXF-rea omast väiksemad, kui DXF-is on märgistus- või abijooni (kliendi 131 paarist 63 paaril, p 4); märge
   on igal STEP-real veerus „Import” ja akna „STEP-i detailid” sissejuhatuses, märgistus lisatakse vajadusel käsitsi.
   **Omaniku küsimus**: kas DXF-i märgistus- ja abijooned (avatud, abikihtidel) peaksid üldse lõikeks lugema? Praegu DXF-i import loeb
   (hoiatused `OPEN_CONTOUR` / `BRANCHED_CONTOUR`), mistõttu märgistusega detaili DXF-rida on ~11 % pikema lõikega kui sama detaili
   STEP-rida; DXF-i importi ei muudetud ja STEP-i poole märgistust ei lisatud, kuni omanik otsustab.
8. **Ülevaatuse parandused (voor 1, 06.10.2026).** (a) **Vaatepool**: profiil oli vaade „esimesest suurimast tasapinnalisest tahust”, mis
   oli 132 STEP + DXF paarist 116 failis altvaade, seega asümmeetrilise plaadi kontuur oli DXF-i peegelpilt (34 / 43 asümmeetrilist paari) ja
   vasak / parem paar võis käelisuse kaotada (ühel plaadil graveering → teine tahk suurem → sama `shape_key`, liideti üheks reaks). Nüüd
   on profiil vaade detaili enda koordinaadistikus ülespoole vaatavalt küljelt (z, y, x järjekorras; `view_direction`), sõltumata
   tahkude suurusest; tunnuste küljed (`top` / `bottom`) järgivad vaadet. Tulemus: 43 / 43 asümmeetrilist plaati sobivad DXF-iga ilma
   peegeldamata, korpuses 0 muutust klassis, paksuses, pindalas, lõikepikkuses, aukudes. Testid: asümmeetriline L-plaat 9 asendis
   (ümberpööratud, pööratud, püsti, kaldu 1e5 mm kaugusel), vasak / parem paar graveeringuga kummalgi küljel, 2D pind, kuldfailid
   võrdlevad punktide koordinaate. (b) **Hind**: STEP-i rea hind, kaal ja lõikeaeg tulevad valitud materjali kirjest rea enda paksusel
   (`GetMaterialForRow`, `FinalCheckInputBuilder.MaterialFor`), paksuse valik STEP-i rida ei kirjuta üle; kirje puudumisel (Jüri reegel: teist paksust asendajaks ei kasutata) hinda ei arvutata ja
   veerus „Import” on hoiatus. (c) Servajuhud: kokkuvolditud ääreriba / äärerant ega kõrgendik ei tee plaati lamedaks ega paksemaks; suur
   süvend ei ole „astmeline ava”; õhuke sein (< 8 % paksusest) tasku all jääb läbilõigatuks (kliendi andmed ütlevad nii), kuid hoiatusega.
   (d) BOM-iga STEP loetakse; loetamatu fail annab selge teate eesti ja inglise keeles. Mõõdetud: aruanne `aruanded\impl.md`,
   „Ülevaatuse parandused (voor 1)”.
9. **Vastuvõtu parandused (voor 2, 07.10.2026).** Lõppvastuvõtt päris lehe koodiga (`aruanded\vastuvott.md`) leidis kaks olulist ja
   mõned väikesed puudust; aruanne `aruanded\impl.md`, „Vastuvõtu parandused”. (a) **Rea nimi**: kliendi failidel sai rea nimeks STEP-i
   sisemine tootenimi („product-<hex>”, GUID-laadne; 130 / 153 reast), mis läks nesti DXF-i siltidele, PDF-i, Monitori xlsx-i (veerud A, I)
   ja XML-i. Nüüd (`is_meaningful`, `row_name`): üldnimed on sisutud, **ühe detailiga fail saab alati faili nime** (nagu DXF-i import;
   131 / 131 paaril sama mis DXF-rea nimi, enne 0), koostu detail „fail – detail” või „fail – #n”, mitme kehaga detail + „ [body k]”;
   detaili number (nt XQ123456) jääb nimeks. (b) **Ausad dokumendid**: „97 % ühtib kõigis mõõdikutes” oli suurima suletud kontuuri
   mõõdik; rea lõikepikkus ja torked ühtivad DXF-reaga 65 / 131 paaril, sest DXF-i import loeb märgistus- ja abijooned lõikeks, STEP neid
   ei kanna (p 4, p 7; märge igal STEP-real veerus „Import” ja akna „STEP-i detailid” sissejuhatuses; omaniku küsimus p 7). (c) **Kiirus**:
   ülevaatuse 1. vooru seinagruppide reegel (`_wall_spans`) tegi iga serva kohta päringu „millised tahud seda serva sisaldavad” (1,5 ms
   serva kohta, 150–200 tahuga kehal sekund) – Vares’i koost 61 s, millest 38 s selles; nüüd uuritakse ainult seinatahkude servi
   (`_wall_spans` 37,9 s → 0,7 s), tulemused identsed (23 sünteetilist faili, 132 paari, koost, kogu korpus 3673 faili / 5294 detaili:
   0 erinevust; 1175 faili töötaja JSON enne ja pärast samuti). Mõõdetud 07.10.2026 samas protsessis vaheldumisi, tugevalt koormatud
   arvutil (CPU s): Vares’i koost 954139e 29–43, 786039a 70–104, **praegune 29–47**; 205 korpuse faili 88–89 / 100–165 / **54–91**;
   1175 faili ühe partiina 980 / 1389 / **918 s**. (d) **Põhjus olekus**: „Ei ole lehtdetail” ja „Terav painutus” näitavad töötaja põhjust („10 % mahust jääb
   väljapoole plaati”, „terav painutus – impordi lahtilõigatud DXF”). (e) **Servajuhud**: läbiv auk läbi väikese kõrgendiku JA plaadi ei
   tee plaati paksemaks ega kõrgendikku äärerandiks (täiskõrguse sein loeb, kui tema servad on tahu välimisel kontuuril); tavaline
   süvistusega ava väikesel detailil jääb „astmeline ava” (`large_recess` nõuab ≥ 20 % tahust JA ≥ 1000 mm²). (f) **Märked ei iganene**:
   „valitud materjalil selle paksuse kirjet ei ole” ja „valitud paksus erineb” arvutatakse igal rea arvutamisel ja projekti avamisel
   praeguse valiku järgi (`StepPartMapper.LiveNotes`, `CalcRowItem.SetLiveImport`), mitte importimise hetkel. (g) **Ui.Smoke südamelöök**:
   baasjoon samal arvutil + varu kindla 500 ms asemel, kontroll tõestatult näeb päris külmumist (2.7.27: piir baasjoon + 2000 ms, töötaja
   ja tõestuse blokeering 4 s, et koormatud arvutil täis-run-all'i ajal kontroll ei kukuks).
10. **Tõstmine Jüri 2.7.26 peale (07.10.2026, haru `fix/2727-step`).** `git merge --squash feat/2718-step-sheet` Jüri 2.7.26 (`2d59976`) peale;
    neli kokkupõrget lahendatud nii, et jäävad **mõlemad pooled**: `README.md` ja `Calculaator.csproj` (Jüri LF, meie CRLF: kolmepoolne liitmine
    LF-i peal, Jüri versioon 2.7.26 jäi), `AboutWindow.xaml` (Jüri „Kasutusõigus ja programmi kaitse” plokk + meie kolmanda osapoole märge),
    `CalcPage.xaml.cs` (Jüri DWG hulgipuhastaja + meie STEP-i haru). Kohandused Jüri muudatuste järgi: (a) „CAD fail” dialoog pakub DWG, DXF, BOX ja
    STEP (`StepTexts.PickTitle`, `PickFilter`); klõpsu töötleja annab faili valiku edasi `ImportCadFilesAsync`-ile (segavalik, vt punkt 1; testi
    õmblused `StepImportHooks.CleanDwg` ja `ConfirmUnits`); (b) Jüri `SelectedMaterial` ei asenda enam teist paksust: STEP-i rida, mille paksusel
    valitud materjalil kirjet ei ole, jääb hinnata ja veerus „Import” on hoiatus (varem arvutas lähim paksus); (c) Jüri lõppkontroll (masin
    kohustuslik, valitud lehtede sobivus) ei puuduta STEP-i rida: rida kannab sama `SourceMeta` ja `FinalCheckInputBuilder` loeb selle nagu enne;
    (d) see jaotis on Jüri kirjetest eraldi (2.7.27 kirje all), tema kirjeid ei ole muudetud. (e) Vastuvõtu 2 väikesed leiud: „terav painutus” ainult äärikuga (töötaja saadab `protrusion_mm`; plaat madala äärerandiga saab täpsema põhjuse),
    projekti avamise märgete test (`OnProjectLoaded` → `RefreshStepLiveNotes`), iganenud „128 / 132” ja `impl.md` kokkuvõtte arvud märgitud iganenuks. Kliendi detaili numbri näited (kaks) asendatud sünteetilistega.
    **Tulemused Jüri 2.7.26 peal:** ehitus 0 viga, 27 CA1416 hoiatust (Jüri omad, 0 uut); `Step.Import` 90 kontrolli rohelised, Pythoni unittest 49 / 49; `Ui.Smoke` ebaõnnestunud kontrollide loend
    on sama mis Jüri 2.7.26-l (17), CutTime.Calibration, CuttingParameters ja Nesting.Quality katkevad samal esimesel kontrollil nagu Jüri omal; ülejäänud komplektid rohelised. 131 STEP + DXF paari:
    rea lõikepikkus 67, torked 68, kõik neli 65 / 131 (nagu enne); Vares’i koost 28 rida / 58 tk; segavalik STEP + DXF + DWG töötab. Täpsemalt `aruanded\port_2727.md`.

## 2.7.26 — 05.10.2026

- Kalkulatsiooni kompaktne üherealine valikuriba, suuminupud kahel kindlal real.
- Neutraalsed heledad/tumedad Windowsi toonid ja tagasihoidlikum nesting; brauseri toonid ühtlustatud.
- Pööramissamm nähtavale ülemisse ribasse; vasak/parem nool vahetab lehte, Ctrl + nooled nihutavad detaili; fookuse ja kahekordse klahvikutse parandus.
- Viie hõreda lehe ühine optimeerimine, ühe lehe võrra väiksem eesmärk ja lubatud püstiste nurkade katse; piiratud ajavaru ning varasema parema tulemuse kaitse.
- 30-päevane kohalik proov kõikides ehitustes, aegumise lukk ja võtmega taastamine töölaual/serveril; kontakt jyri.vahter@hotmail.com.
- DPAPI ajalugu, teine koopia/registri varukoopia, kellatagastuse kontroll; .NET regressioonijuhtumid lisatud, siin käivitamata.
- Enne levitamist tuleb omaniku generaatoriga ühendada avalik võti ja ehitada Windowsis. Kohalik kontroll ei taga absoluutset kopeerimiskindlust.

## 2.7.25 — 05.10.2026

- Nestingu parempoolne statistika nähtav; formaadid, kordused ja aktiivse lehe jäägiriba kokkuvõte.
- Kuni kolme hõreda füüsilise lehe ühine paigutuse parandamise katse; koguste/geomeetria/eesmärgi kontroll.
- Sama sisendi täieliku varasema paigutuse kaitse halvema uue tulemuse eest; parem jääk säilib.
- Mälueelarve võetakse tegelikust RAM-ist, tööobjekti piir rakendub lõpuks ühe ülempiirina.
- Fikseeritud piirita režiim 0 ja „Kasuta arvuti ressursse” profiil; senine piir säilib kuni kasutaja muudatuseni.
- Generaatori automaatne võtmeväljastus, avaliku võtme ühendamine põhiprogrammi lähtekoodiga ja .callicense import töölaual/veebis.
- Frontend-loogika/süntaks/XML kontrollitud; Windowsi ehitus, .NET testid ja päris paigutuse kvaliteedimõõtmine tuleb teha Windowsis.

## 2.7.24 — 05.10.2026

- Eraldi omaniku Windowsi litsentsigeneraator: meiliaadress, kehtivusaeg, valikuline arvutiga sidumine, allkirjastatud võtmed.
- Parooliga krüpteeritud väljaandjavõtme hoidla, lukustamine, avaliku võtme eksport ning varundamine/taastamine.
- Tulevase litsentsiehituse aktiveerimisaken ja serveri arvutus/ekspordi piirangud; arendusversioonis nõue endiselt väljas.
- Kohe käivitamisel arvutiprogrammi või brauseri valik; brauserivalik jätab töölaua alglaadimise vahele.
- Vaikimisi 10 GB Windowsi koondmälupiir, seadistatav 1–256 GB; serveril eraldi piir.
- Serveri mootorile ühendatud jõudlusseadete piirid; jõudluse ja mälu selgitus eraldi failis.
- Süntaks/XML ja frontend-loogika kontrollitud. Windowsi ehitus ning uued .NET/native katsed tuleb käivitada Windowsis.

## 2.7.23 — 05.10.2026

- Peaarvuti brauserivaade: DXF, ristkülikud, sama C# hinna-/aja-/nestingumootor, eelvaade ja eksport.
- Brauseri seansid, CSRF/Origin, õigused ja sisselogimiskatsete piirang.
- Eraldi kasutajahaldus arvutiversiooni seadetes ning veebis; admin/kasutaja, paroolid, sulgemine ja viimase administraatori kaitse.
- Litsentsivõtme DPAPI salvestus ja allkirja kontrolli alus; jõustamine jääb arenduse ajal välja lülitatuks.
- Ava brauseris ja avaliku HTTPS-sertifikaadi eksport. Täpne ulatus server/WEB_JA_LITSENTS.md failis.
- Frontend-loogika kontroll läbis; lisatud serveri ja litsentsi käivitatavad testid. Windowsi/.NET käivituskontroll on tegemata.

## 2.7.22 — 05.10.2026

- Seaded eraldi vasakus menüüs; tootmine peidetud ja tagasinupp taastab eelmise vaate.
- Masinate kaks pildil märgitud märkeruutu eemaldatud vaatest.
- Tehnoloogiate tabelis masina nimed, loetavamad väljad, valikuloendid ja otsing.
- Lõikeparameetrite juures tegelikud kalkulatsiooni ajaallikad ja masinate allikate järjekord.
- Lõikeaja ja inimfaktori selgitused ning masina valik enne täpsemaid parameetreid.
- Peaarvuti/tööarvuti rollid, nimi/IP, port, kasutaja/parool ja serveri paigaldusnupp.
- Ühine SQLite baas klientide, baasandmete ja ajaandmete jaoks, versioonikonflikti kontroll.
- Projektid/pakkumised jäävad kohalikuks; täpne ulatus ja paigaldusjuhis Loe Mind failis.
- Lisatud serveri integratsiooni kontrollskript; Windowsi ehitus ja päris paigaldus tuleb kontrollida Windowsis.

## 2.7.21 — 05.10.2026

- Kile/anodiseerimise linnukesed asendatud sulami eraldi „anodeeritud” variandiga kasutaja soovil; lähteandmed säilivad.
- Kompaktsem kalkulatsiooni valikurida ja algsuurus.
- Kontrolli üldised linnukesed koos all, hoiatuses detailide nimed ja sobiva lehe soovitus.
- Lehe sobivus kontrollitakse valitud lehtede, mitte inimfaktori vaikelehe järgi.
- Üks vaate juhtnuppude komplekt eelvaadete vasakul; duplikaadid eemaldatud.
- Parempoolse paneeli tavainfo vähendatud; hoiatuste ja vigade tagasiside säilib.
- Windowsi kompileerimine ja tegeliku vaate kontroll on vajalikud.

## 2.7.20 — 05.10.2026

- Parandatud ehitusviga MSB3030: muudatuste logi on nüüd rakenduse projekti sees ning kopeeritakse sealt ehitus- ja avaldamiskausta.
- Valitud lehtede ümberarvutuses käsitletakse puuduvat tulemust tühja loendina ja kontrollitakse valiku olemasolu. Eemaldatud pildil näidatud CS8602/CS8604 hoiatuste põhjused.
- Windowsi kompileerimine selles keskkonnas ei olnud võimalik; vajalik on uuesti ehitamine Windowsis.

## 2.7.19 — 05.10.2026

- Koondatud sulamivalik ja kõik saadaolevad paksused; seisundi filter Seadete all.
- Kile ja anodiseerimine eraldi, projekti valikute taastamine parandatud.
- Masina nime kuvamine parandatud; masin on lõppkontrollis alati kohustuslik.
- Kontrolli sisendi viga peatab jätkamise.
- Nestingu vaate liigutamine hiirega ja selgem lehtede valik koos „Vali kõik” võimalusega.
- Käsitsi paigutamise tööriistad avatavas jaotises; väiksema ekraani paneelilaiused.
- Uued tegeliku materjalikataloogi kontrolljuhtumid ning täiustuste nimekiri.

Windowsi ehitamine ja tegeliku kasutuse kontroll tuleb teha EHITA_WINDOWS.cmd / KONTROLLI_WINDOWS.cmd ning LOE_MIND_MUUDATUSED.md juhiste järgi.

# 2.7.18 – 05.10.2026

Millimeetrites import, materjalimargi ja kile eraldi valik, selgem kalkulatsiooni kontroll, lihtsam edenemisaken, püsivad vaatenupud, valitud lehtede ümberarvutus, menüü korrastus ning LOE_MIND vastuste rakendamine. Täpne ülevaade ja kontrollide piirangud: LOE_MIND_MUUDATUSED.md. Windowsi EXE ehitamine ja testimine on selles paketis veel kontrollimata.

# Muudatuste logi

## 05.10.2026 — versioon 2.7.17: nesting mitme lehesuuruse ja paljude detailidega, jõudluse seaded

Tehtud FinEst Steeli arendajapoolel (Laur + Claude) 2.7.16 (`25a17a4`, 30.09 pakett) peale Jüri 01.10 teate järgi: ~150
detaili nestimine mitme lehesuurusega – programm sulgub ise, korduvalt; töö algab, aga ei lõpe; nestingu aken kaob ekraanilt;
logi ei jää. Töö, mis peab töötama: 10 mm, lehed 1500x3000 + 2000x6000 + 1500x6000 + 1500x4000, „Komplektid” 10. Lisaks
omaniku soov (01.10): Seadetes leht jõudluse jaoks (kui palju mälu, kas kasutada graafikakaarti) ja vastus, kas graafikakaart
teeks arvutuse kiiremaks. Uurimine (kolm aruannet, mõõdetud Jüri testfailide kohaliku koopiaga – 7 tellimust, 1175 DXF-i; failinimesid
ega geomeetriat repos ei ole) ja parandusplaan: `analyys\nest_crash_2026-10-01\PARANDUSPLAAN_2.7.17.md`,
`PLAAN_JOUDLUS_2.7.17.md`; rühmad `solver`, `ui`, `perf`, `nc`, ühendatud harusse `rel/2.7.17` (integraatori aruanne
`analyys\nest_crash_2026-10-01\aruanded\integraator.md`). Windowsis: `dotnet build Calculaator.sln -c Release` 0 viga,
0 hoiatust; `tests\run-all.cmd Release` = **15 komplekti, 3093 kontrolli, kõik läbivad** (arvud p 9).

1. **Mis juhtus (tõestatud põhjus, sama kood 2.7.15-s ja 2.7.16-s).**
   - **Augud.** Seade „Augu nesting” (`use_hole_nesting`, tarnitud seadetes sees) saatis nesting-mootorile iga detaili iga
     augu, kuigi ükski detail ühtegi neist ei mahtunud (testfailides 23 895 auku, suurim 6 440 mm², väikseim detail 129 191 mm²; augud olid 96 %
     punktidest). Mitme lehesuurusega valis mootor siis aeglase otsingu, mis ei anna ühtegi paigutust enne oma ajalimiidi lõppu:
     1500 detaili juures 1,4 GB mälu ja 270 MB tulemusfail, 11 750 detaili juures üle 9 GB ja kasvas ~100 MB/s.
   - **Tähtaeg.** Rakendus lõpetas mootori oma tähtajal ajal, kui see alles kirjutas tulemust; pooleli fail loeti tühjaks ja visati
     vaikselt ära → 0 lehte, iga detail „aeg sai täis”, olekureal „Nesting peatati enne, kui sobiv paigutus valmis.” ja logis
     „Cancelled by user.” – kuigi keegi Stoppi ei vajutanud.
   - **Mälu ja krahh.** Kui mootor kasutas arvuti mälu ära, suri mootor ja simulatsioonis 5 korral 8-st **suri rakendus ise**
     natiivselt (0xC0000005 / 0xC00000FD) – ükski käsitleja ei käivitunud ja app.log-i ei jäänud midagi (2.7.16 kuulas ainult
     UI-lõime erindeid). See on „aken kaob, logi ei ole”.
   - **Külmumine.** 1175 faili import külmutas akna 423 s (duplikaadiotsing arvutas iga rea võtme iga võrdluse jaoks uuesti), iga
     vahetulemuse joonistus ehitas detailisalve uuesti (minuteid „ei vasta”).
2. **Nesting-mootori teenus (rühm solver, S1–S9).** Kasutud augud (kuhu ükski sama töö detail pindala, kumera katte läbimõõdu ega
   vähima laiuse järgi mahtuda ei saa – kahtluse korral jääb auk alles) mootorile ei lähe; kontroll käib endiselt päris
   kontuuride vastu, detail augus töötab, kui see päriselt mahub (testid mõlemale). Mitme lehesuurusega käib mootor puuotsingu +
   järjestikuse seljakotiotsinguga (esimene paigutus sekunditega); väga suur komplektitöö (≥ 3000 koopiat) nestitakse kõigepealt
   ühe komplektina ja korratakse, kõigi koopiate otsing järgneb ainult siis, kui aega on, ja võidab ainult siis, kui on parem.
   Mootor võib lõpetada pärast tähtaega (ootus 15–120 s, kuni tulemusfail on terve; Stopp lõpetab kohe); tulemusfail loetakse
   voona (2,27 GB fail 15,3 s, mälu tipp 64 MB; 2.7.16: `OutOfMemoryException`). Tulemus ütleb põhjuse (`NestOutcome.EndReason`:
   ajalimiit / Stopp / mootori väljumiskood + stderr / loetamatu tulemus / mälupiir). Mootor käib Windowsi tööobjektis
   (`KILL_ON_JOB_CLOSE`): kui rakendus sureb, sureb ka mootor. Mootori mälu jälgitakse 4 korda sekundis; üle piiri või kui arvuti
   vaba mälu langeb alla 384 MB, peatatakse mootor põhjusega „mälupiir”, mitte ei lasta arvutil mälust tühjaks joosta. Vana
   heuristika (mootori exe puudub) annab ajalimiidi lõpus seni paigutatu, mitte tühja tulemust.
3. **Mõõdetud enne → pärast** (päris mootor, päris failid, automaatne aeg; arvuti oli mõõtmise ajal teiste töödega koormatud –
   ajad on ülemised piirid; aruanded `analyys\nest_crash_2026-10-01\aruanded\solver.md` ptk 4 ja 10, `ui.md` ptk 3 ja 9):
   - üks tellimus (150 DXF) × 10, neli lehesuurust: 0/1500 detaili, 0 lehte 123–125 s järel → **1500/1500, 60 lehte**, esimene
     kontrollitud paigutus **3,1–9,4 s**, valmis 28,5–58 s, 0 rikkumist, mootori mälu ≤ 238 MB; 2 loogilise tuumaga 60 lehte,
     valmis 56 s;
   - kõik 7 tellimust (1175 DXF) × 10 = 11 750 detaili: 0 lehte 132 s järel, mootori mälu > 9 GB ja kasvab → **11 750/11 750,
     470–482 lehte**, esimene paigutus 8,8–20,1 s, valmis 47–60 s, mootori mälu **217–221 MB**;
   - iga teine tellimus × 10: kõik paigutatud (1250–1920 detaili), 53–74 lehte, valmis 37–52 s;
   - mootorile minev sisend: üks tellimus × 10 ringe 3279 → 150, punkte 76 391 → 2900, 2,2 MB → 92 kB;
   - mälupuudus (2.7.16 augukäitumine sunnitud, 2,5 GB piir): rakendus suri 5 korral 8-st → 4/4 jooksul jäi rakendus ellu,
     põhjus „mälupiir” / „ajalimiit”, tõendikaust olemas;
   - import 1175 faili: üks 255–423 s blokk → kogu lisamine 2,7–7,8 s, pikim akna blokk **0,17–0,50 s**; 150 faili 8,5 s → 0,3 s;
   - üks vahetulemuse joonistus (11 750 detaili, 787 lehte): 16,5–36,5 s → **0,23–1,04 s**; nestingu lehe avamine 1175 reaga
     12,3 s → 0,92 s; rakenduse mälu lõpus 1523 → 307–480 MB;
   - olekurea tekst mootorivea korral 1175 detailil: 67 021 märki (iga nimi ja põhjus) → 167 märki (põhjus üks kord, arv ja kolm
     esimest nime; kõik nimed nestingu logis);
   - Nesting.Quality: lehtede arv ei muutunud üheski töös (aukudega detailide viimase lehe pikkus kõigub ±3–5 % nagu enne).
4. **Mis jääb krahhi korral logisse (rühm ui U1–U2 + integraator).**
   - app.log: „session start” (versioon, exe, PID, OS, RAM, vaba mälu); iga nestingu kohta **plokk**: „RUN START #n Start: …”
     (detailid, koopiad, lehed, vahe, mälupiir, tuumad, prioriteet) kirjutatakse **enne** arvutust, siis mootori read „#n +t s …”
     (käsurida, PID, töökaust, sisendi suurus ja väljajäetud augud, elumärk iga 10 s: mootori mälu, rakenduse mälu, arvuti vaba
     mälu; lõpp: väljumiskood, kes lõpetas – ise / tähtaeg / Stopp / mälupiir, stderr) ja „RUN END #n (tulemus, aeg)”.
   - Viimase võimaluse käsitlejad: töötlemata erind mistahes lõimel ja jälgimata Task kirjutatakse sünkroonselt koos 50 viimase
     esmaerindiga; mälupuudus UI-lõimes kirjutatakse ette eraldatud mäluga ja kasutajale öeldakse „Salvesta projekt ja käivita
     programm uuesti” (mitte „rakendus jätkab”).
   - Järgmine käivitus: kirje „previous session ended abnormally” – eelmise seansi viimane logirida, **pooleli jäänud nesting
     (RUN START ilma RUN END-ita)**, mootori jääkkaustad `%TEMP%\FinestSteelNest`, Windowsi rakenduslogi sündmused
     `Calculaator.exe` ja `packingsolver_irregular.exe` kohta (.NET Runtime 1026/1025, Application Error 1000, Application Hang
     1002 – ainus jälg pinu ületäitumisest ja natiivsest krahhist) – ja peaaknas mitteblokeeriv teade „Eelmine kord sulgus
     programm ootamatult – vt Logid”. Windowsi väljalogimist krahhiks ei loeta.
   - Ebaõnnestunud jooks (0 lehte, mootori viga, mälupiir, loetamatu tulemus): `Logs\nest_failed_<aeg>\runNN\` – `input.json`,
     `run.txt` (käsurida, lõpp, stderr/stdout lõpp), väike tulemusfail; alles jääb 5 viimast (Seaded → Jõudlus).
5. **Ausad olekutekstid (integraator).** Tühi tulemus ütleb põhjuse: „Ajalimiit sai täis enne esimest paigutust – vali pikem aeg
   või vähem lehesuurusi.”; mälupiir koos sellega, kust piir tuleb ja kuidas suuremat saada; „Nesting-mootor lõpetas veaga (kood
   -1073741571 = 0xC00000FD): … Üksikasjad on logis (Logid).”; „Arvutus peatati (Stopp) enne esimest paigutust.” – eesti ja inglise
   keeles. „Peatatud” ja logirida „Cancelled by user.” ainult siis, kui vajutati Stopp; ajaga lõppenud otsing ütleb „Aeg täis –
   näitan parimat kontrollitud varianti”. Paigutamata detailid: põhjus üks kord koos arvu ja esimeste nimedega.
6. **Seaded → uus vahekaart „Jõudlus” (rühm perf + integraator).** 11 võtit `perf_*` (`settings.json`; liiguvad seadete paketiga;
   konfiguratsiooni uuendus lisab need 2.7.16 paigaldusele, varukoopia `pre-2.7.17`, kasutaja väärtused jäävad, „Taasta vana”
   jääb kehtima):
   - **Arvuti** (ainult lugemiseks): mälu kokku ja vaba, loogilised tuumad, graafikakaart, WPF renderdusaste, praegune režiim;
   - **Nesting-mootori mälu**: automaatne (väiksem kahest – 50 % arvuti mälust või vaba mälu − 1 GB; **vähemalt 2 GB, kui arvutis on
     8 GB või rohkem** – väiksemas veerand mälust, mitte alla 512 MB) / protsent / kindel maht; elav rida „Praegu lubatud: X GB
     (arvutis Y GB, vaba Z GB)”, mis ütleb ka, kui piiri määrab vaba mälu või kehtib alampiir. Alampiiri lisas integraator: selles
     arvutis on vaba mälu sageli 2–7 GB ja „vaba − 1 GB” oleks peatanud tööd, mis varem töötasid (päris detailid pärast aukude
     parandust ~0,2 GB, päriselt pesitatavate aukudega detailid kuni ~1,5 GB);
   - **Protsessor**: automaatne (kõik loogilised tuumad miinus 1) / kindel arv; prioriteet (vaikimisi „alla tavalise”, arvuti jääb
     kasutatavaks). Mootoril endal lõimede arvu võtit ei ole – piirang tehakse Windowsi afiinsusmaskiga;
   - **Graafika**: automaatne / riistvaraline / tarkvaraline, rakendub järgmisel käivitusel. **Aus vastus omaniku küsimusele:
     graafikakaart nestingut ega lõikeaja arvutust kiiremaks ei tee.** Nesting-mootor on puhas protsessoriprogramm (lähtekoodis
     pole ühtegi GPU-teeki, binaar impordib ainult `KERNEL32.dll`), lõikeaeg ja DXF-import on rakenduse C#-kood protsessoril.
     Graafikakaart joonistab ainult akent; tarkvaraline joonistamine aitab graafikadraiveri vigade ja kaugtöölaua korral;
   - **Joonistamine ja logi**: vahetulemuste ümberjoonistuste vähim vahe (500 ms), nestingu logi elumärk (10 s), alles hoitavad
     tõendikaustad (5); „Taasta vaikeväärtused”.
   Integraator ühendas kõik: mälupiir, tuumad, prioriteet ja elumärk lähevad iga nestinguga mootorile, ümberjoonistuste vahe
   nestingu lehele, renderdusrežiim rakendub käivitusel enne esimest akent.
7. **Lõikeaeg ja masinad (rühm nc).** BySofti PAR-mudeli augureeglid (Star 12, Fiiber; ainult kalibreerimata kihid): vahemiku
   ülempiir kaasa arvatud ja augu läbimõõt pindalast – arvutatud tehnoloogiakomplekt langeb 17 024 BySofti programmil tegelikuga
   kokku 94,2 % (varem 90,8 %), aja viga jääb samaks (STAR12 9,7 %, kalibreerimata kihtides 6,2 %; FIBER1 6,9 %); O2 → ByFiber_N2
   tõlgendus on olemas, aga välja lülitatud (praeguste konstantidega halveneb O2 aja viga, FIBER1 O2 +1,1 pp). TRUMPFi `.LST`
   veerg loetakse id järgi (nimi tagavaraks): loetakse ka vanemate ja ingliskeelsete TruTopsi väljaannete faile, kohalikul
   koopial +3 tabelit, Laser 1 ja Disc ajad ei muutunud. Tarnitud `machines.json` laud masinate enda failiväljadest: Star 12
   6250 × 2600, Laser 1 6000 × 2000, Fiiber 3106 × 1582; Disc 3000 × 1500 kinnitatud, Gaas jääb 3000 × 1500 (küsimus Jürile) –
   lõppkontrolli teade „vaikeleht on suurem kui masina laud” kaob Laser 1 ja Star 12 puhul. **Olemasolev paigaldus uut lauda ise
   ei saa** (Masinad-lehel muuta). Seadetes PAR-mudeli salvestamine hoiab masina augureeglite valiku (integraator).
8. **Muud parandused (integraator).** Nestingu logi on app.log-iga samas kaustas (`%LOCALAPPDATA%\FinestSteelCalculator\Logs`);
   konfiguratsiooni uuenduse dialoog, esimese käivituse küsimus ja seadete paketi hoiatus ei nimeta enam versiooni 2.7.16;
   komplekt Nesting.Quality ei ava enam päris peaakent ekraanile ega kirjuta kasutaja app.log-i; Ui.Smoke logib kogu jooksu
   ajutisse kausta (kontroll: kasutaja app.log ei muutu).
9. **Testid.** `tests\run-all.cmd Release`: 15 komplekti, 3093 kontrolli (2.7.16: 2682). Nesting.Regression 90 → **186** (+96
   lahendaja töökindlus), Input.Regression 184 → 185, Dxf.Import.Regression 306, CutTime.Calibration 213 → 236, Monitor.Export 236
   (kuldfailid identsed), CuttingParameters 221 → 233, Machines.Config 141 → 217, HumanFactor 136, FinalCheck 366, Settings.Package
   57 → 62, Config.Upgrade 65 → 103, Quote.History 29, Ui.Smoke 503 → **656**, Nesting.Quality 89 → 90, Nesting.Responsiveness 46 → 52.
   Uued: võltslahendaja (testi exe on ise mootor: hiline tulemus, vaikne, rippuv, väljumiskood, prügi, mälu söömine, suur fail –
   kõik kukkusid 2.7.16 koodil), kasutute aukude reegel (positiivne ja negatiivne), mälupiir, põhjused, diagnostika, tööobjekt,
   voona lugemine 71 MB failist 7 MB mäluga; krahhilogimine ja seansi märgid (päris `Calculaator.exe --session-selftest`, peidetud
   protsess), impordi ja ümberjoonistuse ajapiirid, olekutekst; vahekaart „Jõudlus”, uuendus 2.7.16 → 2.7.17, pakett; PAR
   augureeglid, LST id, masina laud; nestingu lehe jooksu plokk, põhjuste tekstid ja jõudluse seaded võltsmootoriga
   (`NestRunWiringSmoke`, parandamata lehel 4 FAIL). Käsitsi proovid: lapsprotsessis krahh (lõimeerind, FailFast, pinu ületäitumine)
   → järgmine käivitus logib „previous session ended abnormally” koos Windowsi sündmusega (`Ui.Smoke.exe --crash-probe …`, kõik
   kolm PROBE PASS).
10. **Viimistlus enne tarnet (lõppvastuvõtu leiud).** Lõppvastuvõtt päris lehe koodi ja päris mootoriga täitis A1–A7; leitud kuus
    väikest asja on parandatud:
    - Kui põhijooks jäi mälupiiri taha (või mootor lõpetas veaga) ja programm päästis töö ühe komplekti kordamisega, ütleb olekurida
      nüüd kollaselt „… · mälu sai otsa – kasutati lihtsamat varupaigutust (komplekti kordamine või üks detailitüüp lehel), tulemus võib olla halvem” (ka RUN END real: „rescued after
      MemoryLimit …”; inglise keeles samuti). Varem oli roheline „Valmis” ja põhjus ainult logis. „Tõendid: Logid\nest_failed_…”
      on olekureal eraldatud, mitte kleepunud.
    - Mootori „bad allocation” (mälu sai otsa, väljumiskood 1) loetakse mälupuuduseks: olekureal mälunõuanne (kust piir tuleb,
      kuidas suuremat saada), mootori oma tekst jääb logisse; töö proovib ühte komplekti nagu pärast mälupiiri. Muu väljumiskood 1
      jääb mootori veaks.
    - Ingliskeelsel lehel on olekurea lõpp „Use the selected order” (oli eestikeelne „Kasuta valitud järjekorda”).
    - Lahendaja lõpurida app.log-is ütleb programmi enda lõpetatud jooksul (valmis, tähtaeg, Stopp, mälupiir) „exit=killed”, mitte
      „exit=-1/0xFFFFFFFF” – tavalised jooksud ei näe logis krahhina välja; päris väljumiskood jääb kuueteistkümnendas.
    - RUN START loetleb lisalehe mõõduga („2500×1250 mm”), mitte sildiga „Leht 4”; nestingu logi RUN END aeg on punktiga („1.9 s”)
      nagu app.log; mälupiir on igal real ümardatud samamoodi (1280 MB, mitte 1279 / 1280).
    - Seaded → Jõudlus „tõendikaustu hoitakse alles” 0 tähendab nüüd „uusi ei salvestata, olemasolevaid ei kustutata” (varem
      kustusid iga jooksu järel kõik varasemad `nest_failed_*` kaustad).
    - Seadete lehe valimata vahekaardi hover on heledas ja tumedas teemas nähtav (varem sama värv, mis puhkeolekul).

Jürilt vaja: Gaasi tegelik laud / suurim leht (V09 ütleb 6000 × 2500, Calculate 6550 × 2550, programmides kuni 3000 × 1500);
Fiiberi laud 3106 × 1582 või 3000 × 1500; kas 11 750 detaili korral eelistada 47 erinevat programmi × 10 (470 lehte) või
482 lehte väiksema lehepinnaga; FIBER1 N2 1,5 mm komplekt (BySofti programmid S0, reeglistik S3). Vastuvõtukontroll päris failidega
lehe tasemel (A1–A5, sh mälupuuduse 8/8 kordust) – vt `KONTROLL_JA_PIIRANGUD.md`.

## 30.09.2026 — versioon 2.7.16: lõikeaeg masina programmeerimissüsteemi järgi, inimfaktor ja töö koguaeg, Seadete vahekaart ja seadete pakett, lõppkontroll

Tehtud FinEst Steeli arendajapoolel (Laur + Claude) 2.7.15 (`c5c875e`, 25.09 pakett) peale Jüri 29.09 sõnumi järgi (andmebaasid
läbi analüüsida, pinkide lõikeajad parandada, kõik seaded Seadetes käsitsi muudetavad ning eksporditavad ja imporditavad, eraldi
kaalust sõltuv inimfaktor, lõppkontrolli aken, Monitori xlsx muutmata). Alus on Jüri andmebaaside analüüs (23 431 LST-faili /
33 620 TRUMPFi programmi; Jüri valitud 582 TRUMPFi programmi; 10 691 STAR12 BySofti programmi, FIBER1 korpus ja Jüri Star/Fiiber
valim; TruTops Calculate'i ja TruTops V09 andmebaasid) ja spetsifikatsioon
`analyys\db_analyys_2026-09-29\SPETSIFIKATSIOON_2.7.16_LOPLIK.md`. Rakendatud 5 + 3 rühmana kahes laines, ühendatud harusse
`rel/2.7.16`. Windowsis: `dotnet build Calculaator.sln -c Release` 0 viga, 0 hoiatust; `tests\run-all.cmd Release` =
**15 komplekti, 2682 kontrolli, kõik läbivad** (arvud p 14).

1. **Lõikeaeg masina kaupa (D1).** Puhas lõikeaeg (Monitori veerud C/D) sihib nüüd iga masina **oma programmeerimissüsteemi
   aega**: Star 12 ja Fiiber → BySofti `Cuttingtime`, Disc ja Laser 1 → TruTops Boosti LST-aeg, Gaas → TruTops V09 aeg. 2.7.15
   sihtis kõigil TruTops Calculate'i (LTT × 1,0). Uued mudelid on tarnitud `machines.json` ja `settings.json` failides vaikimisi
   sees. Igal masinal on **lõikeaja profiil 2.7.16 / 2.7.15** (Seaded → „Lõikeaeg ja inimfaktor” → plokk 1, ka uuendusdialoogis):
   profiil 2.7.15 on 4 võtit (`ltt_model` calculate, `ltt_class_mode` rules_area, `ltt_table_source` rpt,
   `cut_time_source_by_machine` = 2.7.15 „auto”; fiiberil `["ltt","rules"]`) ja annab 2.7.15 aja **bitt-täpselt**: 4725
   kuldvektorit (c5c875e koodiga tehtud) 0 erinevust; Jüri valimid + BySofti korpus 983 + 17 031 programmi × 5 masinat 0 erinevust
   (aeg, allikatekst, gaas, reegel, hind). Täpsus sihi suhtes enne → pärast (mediaansuhe mudel/siht; MdAPE = mediaanne absoluutne
   viga; ±20 % = programmide osa selles vahemikus, Star 12 ja Fiiberil ±15 %):
   - Disc, Jüri TRUMPFi valim n 250: 1,36; 37,7 %; 34 % → **1,03; 8,6 %; 72 %** (paksuse järgi ≤ 1,5 mm 19,4 / 1,5–3 mm 7,8 /
     3–6 mm 6,4 / 6–10 mm 16,7 %);
   - Laser 1, Jüri valim n 331, kohaliku `ltt_lst.json`-iga: 0,93; 45,2 %; 31 % → **0,98; 5,5 %; 77 %** (ilma failita 0,80;
     25,7 %; 45 %);
   - Disc / Laser 1 / Gaas, LST-korpuse test n 6 297 / 1 066 / 2 551: MdAPE 34,5 / 22,1 / 25,6 % → **9,3 % (71 %) / 5,7 % (84 %)
     / 16,0 % (61 %)**;
   - Star 12, korpus 2025–26 n 4883: 1,795; 79,8 %; 9 % → **0,979; 8,4 %; 70 %** (kontrolltabel; tarnitud tabel 6,9 %);
   - Star 12, Jüri valim n 168: 1,782; 78,2 % → **0,995; 7,0 %; 74 %**;
   - Fiiber, korpus 2025–26 n 3235 (+52 s lehe kohta): 1,077; 18,5 % → **0,989; 5,6 %; 82 %** (tarnitud tabel 5,0 %);
   - Fiiber, Jüri valim n 125: 0,698; 42,6 % → **0,995; 4,2 %; 85 %**.

   Kõik sihid on programmeerimissüsteemide **simulatsioonid**, mitte masinast mõõdetud ajad (K2). Täitmata jäid kaks eesmärki:
   Laser 1 ±20 % 77 % (eesmärk 80 %; 55 programmi 2025. aasta I poolaastast kasutasid varianti, mille kiirus erineb praegusest
   praktikast kuni 4×) ja Gaas rpt-ga 16,0 % (eesmärk ≤ 15 %; rpt TC16 5 kW read on ajaloolise korpuse 6 kW tabelitest aeglasemad;
   dünaamika ise programmi enda LTT-ga 4,9 %). Kohustuslikud vastuvõtupiirid on täidetud, varu on väike (Laser 1 77 % ≥ 75 %;
   Gaas 16,0 % ≤ 16,1 %).
2. **Monitori aegade muutus masina kaupa.** Vorm ei muutu (kuldfailitest, p 12), muutuvad ainult lõikeaja väärtused. Monitor
   arvutab hinna aegadest, seega **muutub Monitori hind samas suhtes** (K1). Mõõdetud: vana = `c5c875e` build oma ConfigData-ga,
   uus = 2.7.16 tarnitud ConfigData profiiliga 2.7.16; programmi puhas lõikeaeg Σ, suhe uus / vana, mediaan; paksusklassid ≤ 3,
   3–6, 6–10, 10–16, > 16 mm (n sulgudes):
   - Star 12 **0,56 (−44 %)**; paksuse järgi 0,58 (89); 0,42 (27); 0,55 (32); 0,70 (15); 1,31 (5); korpus 2025–26 n 4883 0,50 –
     0,64; 0,42; 0,48; 0,83; 0,76; must teras O2 **1,24 (+24 %)**, N2-perekonnad 0,43–0,44. Alus Jüri BySofti valim n 168;
     kindlus tõenäoline.
   - Fiiber **0,94 (−6 %)**; 0,97 (108); 0,83 (16); 1,08 (1); korpus 2025–26 n 3235 0,87 (−13 %) – 0,79; 0,96; 1,11 (9);
     tsingitud N2 0,68, alumiinium N2 1,07; masinaaeg koos 52 s/leht ≈ 1,18 (Monitorisse ei lähe). Alus Jüri valim n 125;
     tõenäoline.
   - Disc **0,79 (−21 %)**; 0,80 (144); 0,76 (71); 0,63 (35); teisene LST-korpus n 20 776 0,90 – 0,81; 0,69; 0,99; 1,02; 0,92.
     Alus Jüri TRUMPFi valim n 250; tõenäoline.
   - Laser 1 kohaliku `ltt_lst.json`-iga **1,04 (+4 %)**; 0,81 (11); 0,72 (53); 1,00 (60); 1,42 (90); 1,08 (117); teisene
     LST-korpus n 3576 1,03 – 0,77; 0,99; 0,99; 1,09; 1,10. Alus Jüri valim n 331; tõenäoline, eeldab kohalikku faili.
   - Laser 1 ilma `ltt_lst.json`-ita **0,82 (−18 %)**; 0,81 (11); 0,67 (53); 0,81 (60); 0,80 (90); 0,97 (117). Sama valim, rpt
     TC44 kohatäide, kõik read „LTT kontrollimata”; kindlus madal (K7).
   - Gaas **1,01 (+1 %)**; 1,03 (4431); 0,95 (2590); 0,98 (1065); 0,98 (518); 1,00 (183). Alus LST-korpus 2002–13 n 8787
     (ainus), rpt TC16 5 kW; kindlus madal (K8).
   - Profiil 2.7.15 1,00 (4915 rida bitt-täpselt); kindel.

   Star 12 ja Fiiberi suhe ei sõltu `bysoft_par.json`-ist (Jüri valimis kasutab PAR-i 2 / 7 programmi 201-st); Laser 1 sõltub
   `ltt_lst.json`-ist oluliselt (1,04 vs 0,82). Monitori ekspordi hoiatus ütleb profiiliga 2.7.16 „ajad: <allikas> (2.7.16), mitte
   TruTops Calculate”; vana projekti (.fsp) avamisel arvutatakse read ümber ja üle 5 % erinevuse korral näitab lõppkontroll
   „lõikeaeg arvutati uue mudeliga ümber: vana X → uus Y min”.
3. **TRUMPF „boost” (Disc, Laser 1, Gaas; D2, D3).** Uued `machines.json` võtmed `ltt_model` (calculate / boost), `ltt_class_mode`
   (rules_area / size), `ltt_table_source` (rpt / lst), `ltt_variant_rules[]`, `ltt_boost{}`. Kontuuriklass ava suuruse järgi: KK,
   kui suurim külg ≤ 1,0 × paksus (kokkulangevus TruTopsi NC-klassiga Disc 98 %, Laser 1 83 %), muidu GK; MK-d ei kasutata. LTT
   duplikaatide eelistus TruTopsi praktika järgi tabelinimede mustritena (Disc 10, Laser 1 4 reeglit; kiirusi repos ei ole): sama
   tabel kui TruTops Disc 32,8 % → **99,6 %**, Laser 1 33,8 % → 83,4 %. Tarnitud parameetrid (sobitatud päris C#-koodiga Jüri
   valimil ja LST-korpusel): `corner_accel` Disc **33,3**, Laser 1 **16,6**, Gaas **2,8** m/s²; `contour_s` **0,61 / 0,40 /
   0,63** s; Laser 1 paksu O2/N2 torke varuväärtus (O2 18–22 mm 1,9; 22–37 5,0; 37–50 7,2; ≥ 50 17 s; N2 18–22 1,5; ≥ 22 3,5 s);
   Disc AlMg3 rea kiirendus. **NB:** need kiirendused on efektiivsed sobitusparameetrid (Disc 1,85 × telje 18 m/s², Laser 1
   0,66 × 25 m/s²), mitte masina füüsikalised kiirendused. Laser 1 kasutab LTT ridu masina enda LST-failidest
   (`ConfigData\ltt_lst.json`, tööriist p 13); faili puudumisel rpt TC44 read + märkus „LTT kontrollimata: LST-tabel puudub,
   kasutatud rpt” (lõppkontrolli H18). Andmeparandus `ltt_corner_cycle_s` 0,09 → Disc/Fiiber 0,138, Gaas 0,147 (TruTops
   Calculate'i masina enda NC-tsükkel; mõjutab ainult „cycle” nurgamudelit). „calculate” mudel ja klass rules_area on täpselt
   2.7.15 (TB Works 20 detaili kuldtest muutmata: |viga| mediaan 0,94 %).
4. **Bystronic (Star 12, Fiiber; D2).** Uus `settings.json` võti `cut_time_source_by_machine`: star12, fiiber
   `["calibration","bysoft_par","rules"]`, disc, laser1, gaas `["ltt","calibration","rules"]` (TRUMPFi LTT asendust Star 12 /
   Fiiber enam ei kasuta; üldine `cut_time_source` ltt/calibration jääb ülekirjutuseks). Fiiber sai oma kalibreeringu (**28
   kihti**, lehe konstant 52 s lahutatud; STAR12 41 kihti muutmata, ümberkalibreerimine S2/S7 parandusega andis 8,72 % > 7,9 % ja
   jäeti ära). Uus BySofti PAR-mudel (kiirus ja torge PAR-failidest, tehnoloogiakomplekt S0/S1/S3 reeglistikust
   ByFiber_N2/O2.box; star12 k_v 1,00, a 4,28/4,28, c_p 0,18, c_c 0,30, c_d 0,57; fiiber k_v 0,861, a 10,23/1,782, c_p 0,244,
   c_c 0, c_d 0,189) katab kalibreerimata kihid, kui kohalik `ConfigData\bysoft_par.json` on olemas (STAR12 PAR kalibreerimata
   kihtides 6,2 %, n 435; FIBER1 ainult PAR 6,9 %). Kalibreeringu kihi saab Seadetes välja lülitada (`disabled` → järgmine
   allikas). Madala täpsuse lävi `low_accuracy_mdape_pct` (25 = 2.7.15) ja PAR-kihtide täpsustabel `par_accuracy`. Uued
   `CalcResult` väljad `CutTimeSourceKind`, `CutTimeBySoftPar`, `LowAccuracy`, `Extrapolated`, `LttUnverified`.
5. **Masinapoolne lehe konstant ja detailidevaheline aeg (D4).** `human_factor.json` → `machines.<id>.machine_side`:
   `sheet_cycle_s` Disc 28, Laser 1 38, Fiiber 52 (25 + 18 + 9), Star 12 0, Gaas 0 (LST-des ja V09-s paletivahetust pole; TruTops
   Calculate'i mall 30 s on Seadetes vihjena, K8); `between_parts_s` LST-korpuse tükiekvivalendist Disc **0,36**, Laser 1
   **0,44**, Gaas **0,38** s (mediaan, n 20 826 / 3 529 / 8 492), Star 12 ja Fiiber 0 (kalibreeringu detailiaeg sisaldab). Need on
   masinaaja read, mitte Monitori aeg. Topeltarvestust inimese lehe laadimisega ei ole: paletivahetajaga masinal loeb lehe tsükkel
   masinaaega ja lehe peale panemine ei blokeeri; `auto_loader = true` (vaikimisi false, K11) nullib inimese lehe laadimise;
   legacy-masinal, kellel `pallet_change_min > 0`, on masinaaja lehe tsükkel 0.
6. **Inimfaktor (D5).** Eraldi fail `ConfigData\human_factor.json` (luuakse esimesel käivitusel, ei tarnita): 10 tegevust (lehe
   otsimine 5,0 min/lehetüüp, ettevalmistus 0,5 min/leht, lehe peale panemine, mahavõtt (vaikimisi `pick_on_pallet` → 0 ja vihje),
   restvõre, laua puhastus paksuse järgi 0,3 / 0,5 / 1,0 / 2,0 min, detailide käsitsemine, mikrosildade murdmine 1,0 s,
   tõsteabivahendi seadistus 3,0 min/töö, sorteerimine (väljas)); lehe klassid S0–S3 (25 / 35 / 500 kg / ∞; 1,0 / 1,5 / 3,0 /
   5,0 min; külg > 2000 mm → S1) ja detaili klassid P0–P4 (1 / 5 / 25 / 35 kg / ∞; 3 / 6 / 15 / 30 / 90 s; külg > 1500 mm → P3;
   P4 = tõsteabivahend); tingimused (materjal, paksus, kaal → tegur ja lisaaeg); lehtede hinnang enne nestingut (masina
   vaikelehed, kasutus 67 / 58 / 30 % paksuse järgi). Jüri näited: 10 × 100×100×2 mm AlMg3 → **9,3 min** (inimminutid 12,3);
   10 × 1000×1000×10 mm must teras → 4 lehte, **53,0 min** (P4 + tõstuk 3,0 min). Kõik vaikeajad on **hinnangud** (TruTops
   Calculate'is FinEstil 0), kuni Seadetes vajutatakse „Kinnita inimfaktori ajad” (K4). 2.7.15 `handling_*` väärtused
   migreeritakse ilma andmekaota: masin, kellel oli `handling_*` > 0, saab legacy-režiimi täpselt samade arvudega (2.7.15 valem,
   test: 2 lehte + 2 detaili = 14,0 min mõlemas); Seadetes on nupp „Vaheta kaalupõhisele”. Tarnitud `machines.json`-is on
   `handling_*` = 0.
7. **Töö koguaeg.** `KOGUAEG = masinaaeg + inimfaktor` (Jüri valem; masinaaeg = Σ puhas lõikeaeg × kogus + lehe tsüklid +
   detailidevaheline + seadistus detailitüübi kohta). Kuvatakse: kalkulatsiooni kaardid „MASINA AEG” (endine „LÕIKEAEG”) ja
   „KOGUAEG” (vihjes Jüri liikmed järjekorras, klõps avab lõppkontrolli); hinnajaotuse plokk „AEG TÜKI KOHTA” (puhas lõikeaeg,
   masina lisad/tk, inimfaktor/tk, koguaeg/tk); nestingu statistika read „Masinaaeg”, „Inimfaktor”, „Koguaeg”; nestingu PDF 3 rida
   + leht „TÖÖ KOGUAEG” (tegevuste tabel, märge „hinnang, kinnitamata”; kliendi-PDF peidab); kalkulatsiooni Exceli „Kokkuvõte” ja
   „Hinnajaotus” (2 uut veergu); pakkumiste andmebaas (veerud `machine_min`, `human_min`, `job_min`, `time_breakdown_json`,
   `cut_time_model`; klient valitud kliendist – 2.7.15-s jäi tühjaks). Hind **ei muutu** vaikimisi: lüliti `total_time_in_price`
   (väljas; 160 kuldvektorit bitt-täpselt); sees läheb masina lisad masina kulusse ja inimminutid operaatori kulusse
   (`pricing.operator_factor_pct`, `blocking_to_machine_rate`).
8. **Seaded → uus vahekaart „Lõikeaeg ja inimfaktor” (D6).** 11 plokki (masina valik alati nähtav, ülejäänud lahtikäivad):
   lõikeaja allikas ja profiil (masina järjekord üles/alla, raadionupud 2.7.16 / 2.7.15, „Taasta tarnitud”, madala täpsuse lävi);
   masina valik (kõik `machines.json` masinad, peidetud märkega); TRUMPF LTT (kõik senised ja uued võtmed, boost 11 arvu +
   3 tabelit, LST kaust ja nupp „Impordi LTT LST-failidest…”); BySoft (PAR-kaustad, „Loe PAR-id”, PAR-tabel, PAR-mudel,
   kalibreeringu kihid masina filtriga, `disabled`, „Impordi kalibreering…”, „Taasta tarnitud”); masinapoolne aeg (lehe tsükkel,
   detailidevaheline, paletivahetaja, automaatne laadur); inimfaktori tegevused, tingimused, legacy-bänner ja „Vaheta
   kaalupõhisele”, „Kinnita inimfaktori ajad”, „Ekspordi/Impordi inimfaktor…”; kaaluklassid; lehtede hinnang; näidisarvutus
   elavalt (nupud „Jüri näide 1” → 9,3 min, „Jüri näide 2” → 53,0 min); väljundid, hind ja lõppkontroll (lülitid
   `human_factor_in_monitor`, `human_factor_in_pdf`, `total_time_in_price`, lõppkontrolli režiim ja kohustuslikud väljad); seadete
   pakett. „Salvesta masin” kirjutab alati masinate täisloendi (peidetud masin jääb faili). 152 ptk 4.2 nimega elementi; 9 seni
   failis peidus olnud võtit (`gas_hourly_rate`, `consumables_hourly_rate`, `ltt_corner_model`, `ltt_corner_cycle_s`,
   `ltt_lead_in`, `ltt_option_pcs`, `ltt_kk_factor`, `ltt_mk_factor`, `nest_patience_s`) on nüüd muudetavad. Masinad lehel on
   inimfaktori plokk ainult lugemiseks + link.
9. **Seadete pakett (.zip) ja varukoopiad (D6).** `Calculaator_seaded_<arvuti>_<yyyyMMdd_HHmm>.zip`: `manifest.json` (sha256 iga
   faili kohta), `config\*.json`, `assets\logo.<ext>`. Alati sees settings, machines, human_factor, technologies,
   cut_time_calibration, nesting_profiles, part_operations, sheet_formats, features; linnukesega „Materjalid ja hinnad” (vaikimisi
   sees), „Tehnoloogiatabelid (proprietaarne)” ja „Kliendid” (vaikimisi väljas); saladused (`monitor_api_password`,
   `/password|secret|token|api_key/i`) ja `server.json` alati väljas. Import (pakett või vana paigalduse `ConfigData` kaust):
   kontroll (manifest, sha256, iga faili validaator) → eelvaade faili kaupa (uus / muutub / sama, muutused võtmete kaupa, masina
   Monitori koodi muutus punasega) → varukoopia `%LOCALAPPDATA%\FinestSteelCalculator\backups\ConfigData_<aeg>_<põhjus>.zip`
   (20 viimast) → kõik-või-mitte-midagi asendus → seadistuse uuesti laadimine. „Taasta varukoopiast…” samamoodi. Nupud on
   vahekaardil „Server ja failid” ja „Lõikeaeg ja inimfaktor” plokis 11.
10. **Konfiguratsiooni uuendus olemasolevale paigaldusele (D8).** Tarnitud vaikefailid on kaustas `ConfigDefaults\` (rakendus sinna
    ei kirjuta). Käivitusel, kui `settings.json` `config_version` puudub või on < 2.7.16: varukoopia (`pre-2.7.16`) → lisatakse
    ainult **puuduvad** võtmed ja kirjed (settings 8 uut võtit; machines 5 võtit × masin; kalibreeringule `par_model`,
    `sheet_time_s`, `par_accuracy`, `provenance_by_machine` ja fiiberi 28 kihti), kasutaja väärtusi ei muudeta (erand:
    `ltt_corner_cycle_s` täpselt 0,09 mitte-cycle masinal → tarnitud väärtus). Kontroll päris 2.7.15 paigalduse `ConfigData`
    koopial: 23 437 lehtväärtusest muutus 3 (ainult `ltt_corner_cycle_s`), kasutaja muudetud variandis 12 muudetud väärtust ja
    peidetud masin alles, teine käivitus ei muuda midagi. Pärast peaakna avanemist tuleb **uuendusdialoog**: muudatuste loend,
    Monitori mõjutabel (mõõdetud arvud, p 2), iga masina kohta raadionupud „Masina programmeerimissüsteemi aeg (2.7.16)”
    (vaikimisi) / „TruTops Calculate ühilduv (2.7.15)”, nupud „Rakenda”, „Jäta praegu vahele”, „Taasta vana”. Kui kasutaja
    `cut_time_source` oli 2.7.15-s „ltt” või „calibration”, ütleb dialoog, et üldine allikas kirjutab masinate järjekorra üle, ja
    pakub linnukest „Sea üldiseks allikaks Automaatne (masina järjekord)” – ilma selleta 2.7.16 mudelid ei rakendu. Uude kausta
    pakkimisel küsib esimene käivitus „Kas importida seaded vanast paigaldusest?”. `human_factor.json` loob ja migreerib rakendus
    ise (p 6).
11. **Lõppkontroll (D7).** Kalkulatsiooni tööriistaribal uus nähtav nupp **„✔ Arvuta”** (arvutab kõik read ümber ja avab
    kontrollakna), lisaks „→ Nesting”, „Arvuta nesting”, kõik väljundid (XLSX, PDF, DXF, XML, kalkulatsiooni Excel, pakkumise
    salvestus – ainult muutuse, vea või nesti muutuse korral), menüü „Töö → Lõppkontroll…” ja kaardi „KOGUAEG” klõps. Aken: päis
    (klient · masin · gaas · profiil · allikate järjekord), materjaligrupid (**paksus suure kirjaga, punane erinevusel**, ridu,
    detaile, kg, lehti, LTT tabel / PAR / kiht, allikate jaotus), koguaja jaotus Jüri järjekorras + rida „2.7.15 aeg / uus aeg”,
    kontrollid REQ + H1–H24 (viga blokeerib; hoiatus nõuab linnukest „Olen kontrollinud”; info; loendil on alati vähemalt 120 px,
    tabelid 1–2 kerivad). Materjal ja paksus on alati kohustuslikud. Režiim `on_change` (vaikimisi; sama sisendiga teist korda ei
    ava), `always`, `warnings_only`. Aken koondab senised hüpikud (LTT katvus – ainult masinal, kellel `ltt` on järjekorras
    esimene; blokeeritud impordiread; osaline nest; ajakorrektsioon). Kinnitus salvestub projekti (.fsp).
12. **Monitor ja `IMonitorExporter` (D9).** Esimene commit oli Monitori xlsx kuldfailid (`tests\Monitor.Export\Golden\*.json`,
    3 sünteetilist tööd, iga raku väärtus, vorming, ühendatud alad, veerulaiused) `c5c875e` koodi peal; kõik 2.7.16 muudatused on
    nende vastu kontrollitud (identsed). Uus liides `IMonitorExporter` (`Infrastructure\Services\Monitor\`), ainus teostus
    `MonitorXlsxFileExporter` = senine xlsx-fail; API-teostust ei ole, midagi ei saadeta, live-Monitori ei puudutatud. Inimfaktor
    Monitori aegadesse ainult lülitiga `human_factor_in_monitor` (vaikimisi väljas) **ja** ainult kinnitatud `human_factor.json`
    korral (kinnitamata → hoiatus „Inimfaktor kinnitamata, Monitori ei lisatud”); masinapoolset lehe tsüklit Monitori ei lisata
    (K6). TC44 rpt kohatäite märkus „LTT kontrollimata” lisatakse nüüd ainult 2.7.16 mudeli masinal (profiil 2.7.15 annab 2.7.15
    allikateksti ja `LttUnverified = false`).
13. **Tööriistad kohalike proprietaarsete andmete jaoks** (väljundid on `.gitignore`-is ja paketist väljas; sisendid ainult
    lugemiseks): `tools\LttFromLst` (C#) teeb `ConfigData\ltt_lst.json` masina LST-failidest (masin `LTT_STAMM.Maschinentyp` +
    `Lasernennleistung` järgi; selles arvutis 14 875 faili → 205 rida: TC41 8000 W 117 tabelit / 21 066 programmi, TC44 24000 W
    83 tabelit / 3861 programmi; 23,7 s); `tools\BySoftParCache` (C#) teeb `ConfigData\bysoft_par.json` BySoft7 PAR-failidest ja
    reeglistikust (star12 816 + fiiber 664 = 1480 rida); `tools\trutops_rules_export.py`: „0,1 s klass” masina enda
    NC-tsüklitest; `tools\cut_time_calibration\fit_cut_time.py` `--machine`, `--sheet-time-s`, `--merge-into`, `extract_ncp.py`
    S2 = märkimine, S7 = aurustamine. Sama teeb rakenduses Seaded → „Impordi LTT LST-failidest…” ja „Loe PAR-id” (taustalõimes,
    kokkuvõttega). Ilma failideta töötab kõik: Laser 1 rpt-ga (p 2, p 3) ja Star 12 / Fiiber kalibreering → reeglid.
14. **Testid.** `tests\run-all.cmd Release`: 15 komplekti, 2682 kontrolli (2.7.15: 10 komplekti, 1533). Nesting.Regression 90,
    Input.Regression 184, Dxf.Import.Regression 306, CutTime.Calibration 213 (oli 95: 4725 kuldvektorit, järjekord, PAR, FIBER1,
    profiil, hinna teine käik), Monitor.Export 236 (oli 180: kuldfailid, inimfaktori overload, eksportija), CuttingParameters 221
    (oli 176: boost, LST-import, profiil), Machines.Config 141 (oli 100: boost-võtmed, Seadete vahekaart), **HumanFactor 136**
    (uus: T1–T10, migratsioon, validaator), **FinalCheck 366** (uus: REQ, H1–H24, sõrmejälg, poliitika), **Settings.Package 57**
    (uus), **Config.Upgrade 65** (uus, sh profiilide ekvivalents), **Quote.History 29** (uus), Ui.Smoke 503 (oli 267: vahekaart,
    lõppkontrolli aken ja konksud, koguaja kaardid, PDF, Excel, lõppülevaatuse UI-parandused), Nesting.Quality 89, Nesting.Responsiveness 46. Kohalike
    `ltt_lst.json` + `bysoft_par.json` failidega ja ilma nendeta on komplektid mõlemal juhul rohelised (laine 1 kontroll I9,
    14 komplekti). Kuldfailid uuenevad ainult `MONITOR_GOLDEN_UPDATE=1`.

Kontroll: Windowsis `dotnet build` (0 viga, 0 hoiatust) ja `tests\run-all.cmd Release` (kõik läbivad); profiil 2.7.15 = c5c875e
päris programmidel (0 erinevust); Monitori kuldfailid identsed; uuendus päris 2.7.15 paigalduse koopial; Jüri näited 9,3 ja
53,0 min rakenduse `JobTimeService` kaudu; `git ls-files` ilma proprietaarsete failideta; lehed ja uued aknad renderdatud heledas ja
tumedas teemas 1400×900 ja 1366×768 (`harness_w2\*\render*`, kokku Seadete vahekaart 122 PNG, lõppkontroll 14 + 14, koguaeg 46 PNG
+ PDF + xlsx; lõppülevaatus 204 PNG).

Jürilt vaja (tähtsuse järjekorras; kuni vastuseni kehtib vaikeväärtus): **K1** Monitori ajad ja hinnad muutuvad (Star 12 ≈ −44 %,
Disc −21 %, Star 12 paks must teras O2 +24 %) – kas Monitori tunnihinnad on häälestatud TruTops Calculate'i aegadele ja kas uus
aeg võetakse kasutusele kõigil masinatel korraga või masina kaupa (vaikimisi 2.7.16 kõigil; masina saab dialoogis või Seadetes
2.7.15-le); **K2** kas masinatelt saab tegeliku jooksuaja 10–20 programmi kohta masina kohta (kõik sihid on simulatsioonid); **K7**
kas Laser 1 LTT tabeleid tohib masina LST-failidest lugeda (ilma `ltt_lst.json`-ita viga 25,7 %, ajad −18 %; vaikimisi jah);
**K8** Gaas täna (5 või 6 kW, tänased programmid, laud, paletivahetus masinaajas? vaikimisi boost rpt TC16 5 kW, lehe tsükkel
0 s); **K13** masinate tegelikud lauad (STAR12 6050×2550, LASER1 6050×2050, GAAS 6000×2500 vs `machines.json` 3000×1500); **K11**
paletivahetaja ja automaatne laadur (vaikimisi paletivahetaja jah, laadur ei); **K14** Fiiber 52 s lehe kohta ja Star 12 laua
vahetus 56 s (vaikimisi 52 / 0); **K4** inimfaktori ajad – üks nädal ajauuringut (vaikeajad on hinnangud, märge „kinnitamata”);
**K9** lehe mahavõtt tervikuna või detailid paletilt (`pick_on_pallet`); **K10** kahe inimese piir 35 või 50 kg, kraana või
vaakumtõstuk (25 / 35 kg); **K5** kas koguaeg mõjutab Calculaatori hinda, operaatori tunnihind (ei); **K6** kas inimfaktor läheb
Monitori aegadesse, rida 30 KOMPL (ei); **K3** „Calculate” = „✔ Arvuta” (mõlemad + väljundid); **K19** Star 12 alumiinium N2 2 mm
kiht välja? (sees); **K20** seadistusaeg detailitüübi või töö kohta (tüübi); **K15** seadete paketi sisu (hinnad sees, kliendid ja
tabelid väljas); **K17** märkimine S2 ja aurustamine S7 (ei arvestata; STAR12 „ainult kalibreering” on ilma S2-ta 8,6 %, S2-ga
8,1 %); **K21** LTT tabelinimede mustrid seadetes (jah); **K22** koguaeg = summa, läbilaskeaeg infona; **K23** failinime mustrid
(pole); **K24** serverirežiimis kohalikud failid (kohalik); **K12** Monitori API testkeskkond (ainult liides). Lisaks aruannetest:
nestimata hinnang 10 × 1000×1000×10 lehel 6000×2000 annab 2 lehte (46,0 min) vs käsitsi 1 leht 32,5 min – kas mahtuvus peaks
suurtel detailidel piirama; kasutaja lisatud (tarnimata) masina uuendusdialoogi vaikevalik on tema praegune profiil, mitte 2.7.16;
kalibreeringu lähim kiht (≤ 1 mm) võidab PAR-i (FIBER1 28 programmil 14,5 % vs PAR 6,7 %).

## 25.09.2026 — versioon 2.7.15: Windowsi kontroll, ülevaatuse parandused, TruTops Calculate'i analüüs

Tehtud FinEst Steeli arendajapoolel (Laur + Claude) Jüri 25.09 hommikuse versiooni (2.7.14) peale; kõik testid on Windowsis
käivitatud: `tests\run-all.cmd Release` = 10 komplekti, kõik läbivad (Nesting.Regression 90, Input.Regression 184,
Dxf.Import.Regression 306, CutTime.Calibration 95, Monitor.Export 180, CuttingParameters 176, Machines.Config 100,
Ui.Smoke 267, Nesting.Quality 89, Nesting.Responsiveness 46).

1. **Ehitus ja testid Windowsis.** Lahendus ei ehitunud (CutTime.Calibration ei kaasanud `SharedServerClient.cs`) – parandatud.
   Ikooni viide `/Assets/Calculaator.ico` kukutas testihostid – nüüd täielik pack-URI. Testide ootused viidud 2.7.x reeglitega
   kooskõlla (lisatöö dialoogis üks numbriveerg; vahe miinimum 5 mm; nesting seab testis vajalikud valikud).
2. **Nesting.** Detailisalu lohistus tühjalt alalt ei sulge enam rakendust; käsitlemata UI-viga näitab teate ja rakendus jätkab.
   Paksusepõhine vahe võetakse nestitavate ridade suurimast paksusest (vihje ütleb allika); nestinguks piisab teadaolevast
   paksusest, masina/materjali valik on ekspordi nõue. „Salvesta projekt” salvestab alati, vigaste nestingu väljade korral
   hoiatusega. Nestingu lehe ülemine rida mahub 1366 px aknasse (VALITUD DETAIL kaart salve kõrval).
3. **Eksport.** PDF: jaluse lehtede arv õige, kasulik jääk samal lehel kui rakenduses, „Peida detailide vahe” ei trüki vahet,
   puuduv logo ei blokeeri; DXF: netDxf Save() tulemus kontrollitakse; XLSX/XML/PDF: mitteblokeeriv hoiatus, kui LTT-grupiga
   masina detailide aeg ei ole LTT tabelist (eraldi torkeaja puudumine).
4. **Joonise puhastaja.** Sisseehitatud DXF-tee loeb ühikuta ja tollides faile (laiuse kinnitus kasutajal), arvestab
   „Otspunktide ühendus” välja (mitte alla 0,25 mm), teeb eelvaatepildi, Setup-Import.cmd käivitub sulgudega kaustast.
   PDF: tiitelnurga arvud (tellimuse nr, aasta) ei blokeeri enam importi; katkestatud vaate kahtlus on hoiatus, mille
   kasutaja kinnitab märkeruuduga enne DXF-i salvestamist.
5. **DXF-import.** Ühikudialoog näitab päise ühikut; „Tollid (×25,4)” märkeruut on eelmärgitud ainult ebausutava mm-mõõdu
   korral; skaala jõuab geomeetriani.
6. **Kalkulatsioon.** „Lisa rida” kasutab väljal näidatavat kogust; lisatööde dialoog näitab vana projekti kogust (> 1)
   ainult-loetava veeruna; hinnajaotus ja masinate võrdlus kasutavad sama LTT tabelit ja kontuure kui tabel.
7. **Lõikeaja allikas** (Seaded → Nesting ja eksport): Automaatne (TruTops LTT → lõikefailidest genereeritud kalibreering
   → tehnoloogiareeglid), ainult TruTops LTT („Calculaatori andmebaas”) või ainult kalibreering. LTT leht on menüüs
   Seaded → Lõikeparameetrid taas nähtav (import/eksport .rpt/xlsx/csv).
8. **Masinad.** Meie v2 masinate osa taas sees: Masinagruppid.xlsx import, masina lisamine (mall, kordumatu nimi/kood) ja
   eemaldamine, machines.json range kontroll käivitusel, atomaarne import varukoopiaga (`.backup_<aeg>`), seadete
   import/eksport; masinate muudatus jõuab kalkulatsiooni kohe. machines.json Jüri Masinagruppid.xlsx ja TruTopsi andmebaasi
   järgi: Star12 = TC30/8000, Disc = TC41/8000 kood **DISCL1** (TruTopsi töökoht), Fiiber = TC41/6000, Laser1 = TC44/24000,
   Gaas = TC16/5000.
9. **TruTops Calculate'i andmebaas** (Jüri varukoopiad, taastatud SQL Serverisse): Activity factor (Tätigkeitsfaktor,
   STAR12/FIBER1 50 %) EI muuda TruTopsi lõikeaega – 20 TB Works detaili annavad TruTops = LTT aeg × 1,0; see on operaatori
   seotuse osakaal. Rakenduses: masina väli „Aktiivsusfaktor %” (mõjutab operaatori kulu; Seadetes operaatori tunnihind,
   vaikimisi 0) ja eraldi „LTT aja korrektsioon %” (100 = TruTopsi aeg; muu väärtus annab Monitori eksportides hoiatuse);
   lüliti „Aktiivsusfaktor skaleerib aega” on olemas, vaikimisi väljas. Kontuuriklassid GK/MK/KK määratakse TruTopsi
   reeglistiku pindalapiiride järgi (`trutops_rules.json`, genereeritakse tools/trutops_rules_export.py-ga; puudumisel
   senine 5×t/15×t). Materjalikirjed id 105, 151 (alumiinium), 514, 1103 parandatud; Monitori veerg E = materjali nimi.
10. **Inimfaktor** (Jüri 25.09): masina kohta käsitsemisajad (lehe pealepanek, mahavõtt/restvõre, laua puhastus,
    paletivahetus, detaili käsitsemine s/tk) Masinad lehel; nestingu statistikas ja PDF-is eraldi reana; Seadetes lüliti,
    kas need lisatakse Monitori aegadesse (vaikimisi ei, et ajad jääksid TruTopsiga võrreldavaks).
11. **Server ja andmed.** Admin-võtme kontroll lõpp-punktis (lõpukaldkriips ei anna möödapääsu); serverist tulev LTT tabel
    valideeritakse, sõrmejälg võrreldakse, kohalik varukoopia; serveri viga ei katkesta konfiguratsiooni laadimist; vigane
    server.json → kohalik režiim hoiatusega; clients.json vigane fail ei kao (salvestus keelatud kuni parandatud, atomaarne
    kirjutus + varukoopia); testid ei sõltu testarvuti server.json-ist (CALCULAATOR_SERVER_JSON).
12. **UI.** Tabelite veerupäised on alati täielikult nähtavad (kõik lehed; kohtspikker täisnimega), külgpaneeli ANDMEBAAS
    olek paneeli all, kalkulatsiooni parameetririda ja tööriistaribad murduvad kitsal aknal, tumeda teema ComboBoxid
    loetavad, tühjad märgised peidus, Hinnastamise otsingul sildid, nupustiilide hover tumedas teemas loetav, pealehe
    versioon assembly-st.

Kontroll: Windowsis `tests\run-all.cmd Release` (kõik läbivad) ning lehtede renderdus heledas ja tumedas teemas 1400×900 ja
1366×768 (analyys\harness\UiRender). Jürilt vaja: TruTopsis ühe detaili arvutus STAR12 faktoriga 50 vs 100 (aeg ei tohiks
muutuda); teine TruTops Calculate'i näidis (1.0038 8–10 mm O2, 1 mm N2) nurgamudeli valikuks; DISCL1 kinnitus Monitori
pistiku vastu; materjalide tihedus (TruTops 8,0 vs 7,85).

## 25.09.2026 — versioon 2.7.14: PDF-i detailide lõikeajad

1. Nestingu PDF-i iga paigutuse detailitabel näitab nüüd eraldi ühe detaili lõikeaega („Lõikeaeg/tk”) ja sama detaili kõigi selle paigutuse ning korduslehtede lõikeaega („Lõikeaeg kokku”). Paigutuse ja terve töö lõikeaja kokkuvõtted jäävad alles.
2. Kui kliendile mõeldud PDF-is on lõikeaja peitmine valitud, ei kuvata kumbagi detaili lõikeaja veergu ega kokkuvõtte lõikeaegu. Puuduva lõikeajaga detaili kohal kuvatakse kriips; eri aegadega sama ID-ga detailide puhul ei esitata eksitavat ühe tüki aega.

Kontroll: PDF-i veerupäiste ja korduslehtede arvutuskäik lähtekoodis; 31 impordimootori testi ja XAML-i parsimine. Tegelik PDF-i visuaalne kontroll ning Windowsi WPF-kompileerimine vajavad Windowsi arvutit.

## 25.09.2026 — versioon 2.7.13: programmiinfo ja funktsioonide kontroll

1. Abi menüüs on nüüd eraldi „Programmi info ja muudatused” aken. Selles on programmi eesmärk, põhiline töövoog, autori nimi Jüri Vahter, rakenduse enda versioon ja kogu muudatuste logi. Varasem passiivne autoririda eemaldati. Infoaken arvestab kasutajaliidese keelt ja värviteemat; ajalooline muudatuste logi on eesti keeles.
2. Muudatuste logi lisatakse ehitatud ja avaldatud rakenduse failide hulka, et infoaken töötaks ka väljaspool lähtekoodi kausta.

Kontroll: 31 impordimootori automaattesti, XAML-i parsimine, menüü sündmuste seosed, rakenduse väljastatavate failide seadistus ja Python-moodulite süntaks. Windowsi .NET/WPF ehitust ning terviklikku hiirega kasutamist selles keskkonnas teha ei saanud; tootmiskasutuse eel käivita Windowsis `tests/run-all.cmd` ja töövoogude käsitsi kontroll.

## 25.09.2026 — versioon 2.7.12: kliendivalik tumedas vaates

1. Vasaku külgpaneeli muudetav kliendivalik kasutab nüüd ka sisemise tekstivälja, noole ja valikuloendi jaoks programmi aktiivset heledat või tumedat värvipaletti. Tumedas vaates ei jää kliendi lahter enam Windowsi vaikimisi valgeks ning teksti kontrast püsib loetav.
2. Põhiakna Windowsi tiitliriba järgib valitud tumedat/heledat režiimi, kui operatsioonisüsteem toetab DWM-i vastavat omadust. Teema vahetamisel muutub ka tiitliriba kohe.

Kontroll: XAML-i vormingu, rippmenüü vajalike osade ja teema ressursivõtmete kontroll; 31 impordimootori testi. Windowsi WPF-kompileerimine ja klikitavuse visuaalne kontroll vajavad kasutaja arvutis käivitamist.

## 25.09.2026 — versioon 2.7.11: katkestatud PDF-i hinnanguline mõõdumudel

1. Joonise puhastajas on PDF-i jaoks eraldi nupp „Loo mõõdumudel kalkulatsiooniks”. See loeb tehnilise joonise tiitelnurgas oleva üheselt mõistetava lehemõõdupaari ja paksuse ning ehitab neist kalkulatsiooni jaoks hinnangulise ristküliku. `FMWP04417.r4.pdf` mõlema lehe puhul tekib 3793 × 243 mm, 4 mm mudel ja materjali soovitus HARDOX 450; lehti saab importida eraldi ja need saavad nime koos leheküljenumbri ning sõnaga HINNANG.
2. Eelvaates on oranž katkendjoon ja suur märge „MITTE LÕIKEJOONIS”. Imporditaval real on hoiatuse ikoon ja selgitus: ristküliku pindala annab lehematerjali hinnangu, kuid avad, sälgud, tegelik mass ja lõikeaeg ei ole teada. Kasutaja peab enne kalkulatsiooni lisamist kinnitama, et mõistab hinnangulisust.
3. Hinnangulise mudeli DXF-i salvestamine on keelatud nii puhastajas kui ka nestingust. Samuti ei lubata seda väljastada tootmis-XML-ina, Monitori XLSX-ina (ka kalkulatsiooni vaates) ega kinnitatud paigutuse PDF-aruandena. Lõikeaja staatus jääb alati kalibreerimata hinnanguks. Hinnangulisuse märge säilib projektiandmete JSON-ist taastades.

Kontroll: 31 Python imporditesti, mõlema lisatud PDF-lehe hinnangulise 3793 × 243 mm kontuuri automaatne kontroll, tavalise impordi tõkestus ning XAML-i struktuur. Windowsi .NET/WPF ehitamine ja kasutajaliidese katsetamine on veel vajalik.

## 25.09.2026 — versioon 2.7.10: osalise tehnilise PDF-i kontroll

1. Tehnilise PDF-i kontrollib puhastaja enne kontuuride pildilt või vektorjoontest tuvastamist. Kui joonisel märgitud tegelik mõõt ei mahu pealkirjavälja mõõtkavas isegi paberile, on kujutis katkestatud või osaline. Puhastaja selgitab seda ja peatab lõikamiseks mõeldud DXF-i loomise ka siis, kui kasutaja valib rasterrežiimi või kärpib vaadet. Väljamõeldud ühendusjooni ei lisata.
2. Mitme vaate, mõõdustruktuuri ja tiitelnurgaga tehniline PDF nõuab ühe täieliku lõikevaate kärbet. Tavalise, katkestuseta üheselt mõistetava vektor- või skannitud detaili senine import toimib edasi ning vajab kasutaja mõõdu ja kontuuri kinnitamist.
3. Kontrollfail `FMWP04417.r4.pdf`: kaks lehte, mõlemal detail 3793 × 243 mm katkestatud pikkuses, tiitelnurgas 1:5; PDF ütleb, et puuduv mõõt tuleb saada DXF-ist. Seetõttu selle konkreetse PDF-i põhjal ohutut CNC lõikefaili koostada ei saa. AI võtme lisamine ei taastaks puuduvaid jooni ega mõõte; vaja on esialgset laotus-DXF-i, täispikka STEP/laotusjoonist või katkestuseta mõõdistatud joonist. Kasutaja PDF-i ZIP-i ei lisata.

Kontroll: 29 joonise impordi testi ning lisatud PDF-i mõlema lehe vektor- ja rasterrežiimi tõkestamine. Windowsi WPF rakenduse ehitamine ja CAD-i avamiskontroll tuleb teha kasutaja arvutis.

## 25.09.2026 — versioon 2.7.9: korduvad segapaigutused ja tume nestingu paneel

1. Kui sama materjali mitme detaili tellitud kogustel on ühine kordaja, proovib nesting lisaks tavalisele ja ühe detaili korduspaigutusele ühe segapaigutuse arvutamist ning selle kordamist. Näiteks kaks eri detaili kogusega 5 võivad asuda ühel paigutusel, mida lõigatakse 5 korda. Paigutus valitakse ainult siis, kui detailide kogused jäävad täpseks ja see ei kasuta rohkem lehepinda kui parem senine lahendus.
2. Nestingu vasaku paneeli lehemõõtude, vahe, ääre ja valikukastide tekst kasutab nüüd aktiivse teema tekstivärvi. Tumeda teema tume tekst tumedal taustal on eemaldatud.

Kontrolliks lisatud mitme detailiga viiekordse paigutuse täpsete koguste ja geomeetria proov juhtprojekti `tests/Nesting.Quality`. Selles keskkonnas pole Windowsi .NET SDK-d ega WPF-i käivitamise võimalust; lõpukontroll on Windowsis.

## 25.09.2026 — versioon 2.7.8: joonise puhastaja ja nestingu reeglid

1. Joonise puhastaja tavalise DXF-i kontuurid loetakse programmi olemasoleva DXF-lugejaga ka ilma Pythonita. See jätab välja abikihid, ühendab lõikekontuurid ning annab tõkestava vea korral diagnostika. Käsitsi määratud DXF-kihifilter kasutab endiselt täiendavat impordimootorit.
2. Skannitud PDF-i korral proovib impordimootor automaatselt pildilt kontuuri leida, kui vektorjooni või neist suletud kontuure ei leitud. Hoiatus rõhutab, et rastertulemust ja tegelikku mõõtu tuleb eelvaates kontrollida.
3. Puhastatud DXF-i kirjutab CAD-teek millimeetrites. Fail avatakse pärast salvestamist uuesti ning lõikekontuuride arv kontrollitakse enne, kui see algsest erineva nimega välja antakse.
4. Impordimootori paigaldus leiab arvutist sobiva Pythoni 3.11–3.13 ka siis, kui uuem versioon on vaikimisi valitud. Sõltuvused paigaldatakse kasutaja andmekausta; paigalduse õnnestumine või vealogi kuvatakse puhastajas. PDF-ide töötlemine vajab neid sõltuvusi endiselt.
5. Paksusel kuni 5 mm on automaatne detailivahe nüüd 5 mm. Tühjas vaheväljas kuvatakse tegelik automaatne väärtus ning peegelduse linnukese tekst asub omaette täislaiusega real. Vasakus menüüs on puhastaja ees ikoon.

Kontroll: 27 impordimootori testi (sealhulgas skannitud PDF ja DXF-i tõrkediagnostika), Pythoni süntaks ning XAML-i XML-struktuur. Windowsi .NET/WPF-kompileerimist ega kasutaja päris PDF-i ja DXF-i ei saanud siin keskkonnas käivitada.

## 25.09.2026 — versioon 2.7.7: tumeda vaate tekst

1. Tumeda teema tavaline tekst on nüüd peaaegu valge; teisene tekst on helehall. Tabeli, sisestusväljade, kaartide ja navigeerimise tekst kasutab sama loetavat paletti.
2. Märkeruudud, valikunupud, rühmapäised ja sildid kasutavad nüüd valitud teema teksti värvi. Nestingu neutraalsed olekuteated jälgivad režiimi vahetust ka siis, kui teade on enne vahetamist juba väljas.
3. Kui mõne vaate avamisel ilmub veaaken, jälgivad ka selle pealkiri, kirjeldus ja tehniliste üksikasjade väli aktiivset teemat.

Kontroll: mõlema paleti võtmed ja tumeda vaate otseselt määratud teksti/tausta kontrast XAML-is; Windowsi WPF-käivitamine vajab veel kontrolli.

## 25.09.2026 — versioon 2.7.6: tabelite ja valiku loetavus

1. Tabelipäistel on mõlemas värvirežiimis tugevam taust, tekst ja eraldusjoon. Valitud real on nähtav sinakasroheline taust ning vasakus servas rõhumisjoon; hiirega valitud reale liikumine ei kaota enam valiku värvi.
2. Masinate, materjalide, klientide ja pakkumiste tabelid kasutavad ühist valikustiili. Kalkulatsiooni värvilised paksuse ja koguse lahtrid näitavad valimisel sama selget valikuvärvi.
3. Nestingu ülemise detailiriba ning alumise lehtede eelvaate valitud kaardil on eristatav piirjoon ja taust. Kalkulatsiooni kaartide ning nestingu tööriistariba ja eelvaate vahed on ühtlasemad.

Kontroll: XAML-i XML-struktuur, paletivõtmed ja valikustiilid; Windowsi WPF-kompileerimine ja visuaalne kontroll jäävad teha.

## 24.09.2026 — versioon 2.7.5: väiksemad ümardused

1. Vähendasin kaartide, nuppude, menüüde, märgiste ja dialoogide nurgaraadiuseid kogu WPF kasutajaliideses. Tavaline kaart on nüüd umbes 5–6 px, väike märgis 2–4 px.
2. DXF-i impordi, PDF-i valiku ja ülejäänud XAML-dialoogide sõnaselgelt valged taustad kasutavad nüüd vahetatavat paletti, et need oleksid tumedas vaates loetavad.

Kontroll: XAML-i XML-struktuur ja nurgaraadiuste jaotus; Windowsi kompileerimist ning ekraanil käivitamist tuleb veel Visual Studios kontrollida.

## 24.09.2026 — versioon 2.7.4: vahetatav hele ja tume vaade

1. Paremas ülanurgas on heleda ja tumeda režiimi lüliti. Valik salvestatakse senisesse `settings.json` faili ja taastatakse programmi järgmisel käivitamisel.
2. Ühendasin põhivaadete, dialoogide, tabelite ja vormiväljade XAML-värvid kahe ühise vahetatava paletiga. Režiimi muutmine ei tühjenda avatud lehti ega sisestatud väärtusi. Seadete lehe hilisem salvestamine säilitab ülaribalt valitud režiimi.
3. Heledas vaates on hall tekst ja piirjooned tumedamad ning read selgemalt eristatavad. Tumedas vaates on eraldi tausta, kaartide, sisestusväljade, valitud ridade ja märguannete värvid. Nestingu paigutusjoonise ja imporditava originaalpildi värve ei pöörata ümber.

Kontroll: kõigi XAML-failide XML-struktuur, paletiviidete olemasolu, nimede kordused ja sündmuste seosed. Windowsi WPF-kompileerimist ega ekraanil käivitamist ei saa selles keskkonnas teha; enne tootmiskasutust kontrolli mõlema režiimi kõiki põhivaateid Windowsis.

## 24.09.2026 — versioon 2.7.3: import, lisatööd ja lehemõõdud

1. DXF/BOX impordi eel kuvatakse kõik edukalt loetud failid nummerdatud loendis koos mõõdu ja muudetava kogusega. Tühi kogus tähendab üht detaili; seda saab kalkulatsiooni tabelis hiljem muuta.
2. Kalkulatsiooni tabel võimaldab mitme rea valimist. Ülemine koguseväli peegeldab aktiivse detaili kogust ning rakendab muudetud koguse valitud ridadele. Lisatööd saab lisada valitud ridadele; üldine „Lisatöö kõigile” nupp ja lisatöö koguse lahter eemaldati. Lisatöö aknas on eraldi „Eemalda lisatöö”.
3. Puuduvate valikute hoiatus nimetab valimata masina, materjali, margi ja/või paksuse.
4. Nestingu lehevalik ja reeglid paiknevad vasakus navigeerimispaneelis ainult nestingu vaates. Alguses on üks leht; nupuga saab lisada teise, kolmanda ja piiramatult järgmisi mõõte. Lisamõõdud salvestatakse projekti ja taastatakse avamisel. Reeglites näidatakse paksuse järgi minimaalset ja automaatset detailide vahet.
5. Joonise puhastaja avatakse vasakust menüüst. Selles on nüüd impordimootori paigaldamise nupp; PDF/pildi töötluseks on endiselt vaja Python 3.11–3.13 ja Setup-Import.cmd sõltuvusi. Avamise omanikaken leitakse ka teiselt lehelt käivitades.
6. Päises ei ole enam JV tähist; rakenduse ikoon on uus geomeetriline C ning Abi menüüs on autor Jüri Vahter. Põhivärvid on vaiksemad sinakasrohelised ning komplektide arv on eraldi kastis.

Kontroll: XAML-failide XML-struktuur, põhivaadete sündmuste nimed ning tõlgete korduvad võtmed. Windowsi WPF-kompileerimist ega PDF/DXF tegelikku töövoogu ei saanud siin keskkonnas käivitada; kontrolli Visual Studios enne tootmiskasutust.

## 24.09.2026 — tabeli loetavus ja DXF paigutused

1. Kalkulatsiooni paksuse valik ning koguse sisestus on eraldi värvilistes kastides; tabeli paksuse ja koguse lahtrid kasutavad samu eristatavaid värve.
2. Kalkulatsiooni tööriistaribalt eemaldati nähtav teine kliendivalik. Seadistuste korduv külgmenüü eemaldati; pealeht ja logid asuvad ülemises Abi-menüüs.
3. Ülemises päises on JV märk ilma lisalausega; seadistatud firma logo kuvamine säilib.
4. DXF koostab olemasolev netDxf teek: igal lehel on oma paigutuse vahekaart ning kõik detailid on koondatult Model-vaates. Enne faili üleandmist avatakse DXF uuesti ja kontrollitakse kontuuride ning vahekaartide olemasolu. Vigast eksporti ei näidata edukana.

## 24.09.2026 — ehituse ja andmebaasi parandused

1. Parandatud WPF-i käivituskoodis aknaklassi kontroll, mis põhjustas Visual Studios vea `A constant value of type 'Window' is expected`.
2. SQLite'i andmepakkuja versioon on kõigis kolmes seda kasutavas projektis ühtlustatud stabiilsele versioonile 10.0.12. Olemasoleva andmebaasifaili asukoht ja tabelid säilivad.

## 24.09.2026 — PDF-i loetavus, firma identiteet ja konfidentsiaalsed väljad

1. DXF-impordi mõõtude kinnituses on ainult detaili nimi ja mõõt millimeetrites. Kinnitamine käsitleb faili joonisühikuid mm-na; tollideks teisendamise valikut enam ei pakuta.
2. PDF-i detailitabeli rea kõrgus ja lehekülgede jaotus on muudetud: joonisega lehel kuni 7 detailirida, jätkulehel kuni 18. Read ei tohi enam üksteisele kattuda.
3. PDF-i avalehel näidatakse materjali arusaadava nimena (sh alumiinium AW-margid), paksust ning lehemõõte koos iga mõõdu lõigatavate lehtede arvuga.
4. Viimase paigutuse joonisel on mahalõike katkendjoon, kasuliku jäägi piirkond ning selle mõõt. Arvutus kasutab sama `SheetRemnant.Of` reeglit kui nestingu vaade. Jäägi saab kliendi PDF-ist peita.
5. Enne PDF-i salvestamise dialoogi avaneb konfidentsiaalsuse valik. Masina, lõikeaja, jäägi, materjalipinna, kasutusprotsendi ning detailide vahe/ääre saab eraldi peita. Kliendile mõeldud vaikimisi valik peidab need kõik.
6. Seadete lehele on lisatud firma nimi, registrikood, KMKR number, aadress, e-post, telefon ja logo valik. Seaded säilivad pärast programmi taaskäivitust; logo kopeeritakse kohalikku andmekausta. PDF-i päises on firma logo ja andmed ning aruandes ei näidata rakenduse varunime.
7. Lisatud on esmased eesti/inglise keele tõlked nähtavatele põhivaadetele, PDF-aruandele ja ekspordivalikutele ning võimalus muuta keelt Seadetes. Kõik kasutajaliidese tekstid, dialoogiteated ja abitekstid **ei ole veel täielikult inglise keelde tõlgitud**.

Kontroll: XAML-i parsingu ja koodiviidete staatiline kontroll. Windowsi .NET SDK-ga ehitamist ning päris PDF-i visuaalset kontrolli ei ole selles keskkonnas võimalik teha; suitsutest katab PDF-i struktuuri ja firmaandmete salvestamise Windowsis.

## 24.09.2026 — PDF-aruanne nestingu lehtedega

1. Nestingu tööriistaribal on **PDF lehtedega** eksport ja märkeruut **Peida lõikeaeg kliendi PDF-is**.
2. A4 rõhtformaadis aruande alguses on klient, masin, materjalid ja paksused, paigutuste arv, lõigatavate lehtede ning detailide arv, kasutatud ja vaba pind ning paigutuste loend. Kogused arvestavad sama lehe kordusi.
3. Iga paigutus saab oma joonise koos tegelike detailikontuuridega, mõõtude, materjali, vahe, ääre, kasutuse, lehe korduste ning detailide kogustega. Pikk detaililoend jätkub järgmisel lehel.
4. Tavalises aruandes näidatakse arvutatud lõikeaeg detaili ja lehe kohta ning kokkuvõttes. Puuduva aja korral näidatakse „andmed puuduvad”, mitte osalist summat. Kliendi märkeruuduga PDF-is ei ole lõikeaja ridu ega veerge; pakutud failinimi lõpeb `_kliendile.pdf`.
5. PDF koostatakse lokaalselt ilma printeridraiveri või uue paketisõltuvuseta. Lisatud on Windowsis käivitatav PDF-i struktuuri ja kliendiversiooni suitsutest.

Kontroll: XAML-i XML-struktuur ning eksporditeenuse lähtekood. Windowsi .NET SDK ei ole siin saadaval; PDF-i käivitustest, ekraanipildi kontroll ja Visual Studio Rebuild tuleb teha Windowsis. PDF-i lehed sisaldavad kõrge eraldusvõimega pilti, mistõttu aruande tekst ei ole otsitav ega kopeeritav.

## 24.09.2026 — salvestamine, seadete vaade, detailide liigutamine ja DXF

1. Lisasin vasakusse kliendivalikusse nähtava „Salvesta klient” nupu ja Kliendid vaates valitud kliendi nime muutmise; CSV import/eksport säilis.
2. Lisasin Masinad vaates masina lisamise, JSON-impordi ja JSON-ekspordi; olemasolevaid masinaid saab jätkuvalt muuta. Import kontrollib ID-sid ja nimesid, küsib kinnitust ning varundab senise faili.
3. Lisasin Tehnoloogiad vaates JSON-impordi koos varukoopiaga; senine eksport ja reeglite muutmine säilisid.
4. Jagasin Seaded vaate kolmeks vahekaardiks. Peitsin pooleli oleva TruTops LTT vaate ja väljad. Kui LTT-tabel puudub, ei blokeeri selle puudumine eksporti; XLSX ettevalmistuse viga kuvatakse olekuribal.
5. Kalkulatsioon nõuab enne nestingusse minekut või Exceli eksporti masina, materjali, margi ja paksuse valimist. Masina tühi valik kuvab „Vali masin”. Nestingu arvutamine kontrollib samu valikuid.
6. Lisasin detailide lohistamise ülemiselt ribalt lehele, kasutades allaviskamise kohta võimaluse korral. Pärast detaili kustutamist saab selle algsesse vabaks jäänud asukohta tagasi panna.
7. Parandasin DXF-i LWPOLYLINE/TEXT alamklassid, mis takistasid CAD-lugejal detailikontuure lugeda. Lehed ja detailid paigutuvad positiivsetele mudeliruumi koordinaatidele, kihtideks on LEHED, DETAILID, NIMED_KOGUSED, ANDMED. Tühja kontuuriga detail tekitab selge vea.
8. Ekspordi failinimesse lisatakse kliendi nimi; DXF-nupp ütleb „Ekspordi DXF paigutus”. DXF ühikute kinnituses on faili nimi ja mõõdud selgemalt millimeetrites.

Kontroll: XAML-i XML-struktuur, nimede ja sündmuste kontroll, DXF-vormingu näidisloendi avamine ezdxf-parseriga. Lisasin Windowsis käivitatava DXF-i suitsutesti `tests/Ui.Smoke` projekti. Windowsi .NET SDK ja AutoCAD pole selles keskkonnas saadaval; kasutaja Windowsis tuleb teha Rebuild Solution ja avada eksporditud DXF Model-ruumis. Täpsem kontroll ja piirangud on `KONTROLL_JA_PIIRANGUD.md` failis.

## 24.09.2026 — Nestingu vaade ja materjalikulu

1. Viisin lehtede eelvaated vasakult paneelilt nestingu põhivaate alla horisontaalsesse ribasse.
2. Lisasin eelvaadete kõrvale eelmise ja järgmise lehe nooled; valitud lehe pisipilt keritakse nähtavale.
3. Lisasin statistikas kogu kasutatud ja kasutamata pinna m² ning iga lehe kaardile selle lehe vastavad näidud.
4. Kasutamata pind on geomeetriline vahe lehe pinna ja detailide pindala vahel; kaartidel säilib eraldi tervikliku sabajäägi mõõt.

Kontroll: XAML-i XML-i ja nimekorduste kontroll. Windowsi WPF ehitust ja visuaalset käivitust tuleb kontrollida Visual Studios.

## 24.09.2026 — Visual Studio kompileerimisvigade parandus

1. Lisasin lõikeparameetrite vaatesse `SettingsRepository` nimeruumi viite.
2. Lisasin DXF-ekspordi teenusesse `System.IO` viite, et `InvalidDataException` ja `File` oleksid tuntud.
3. Uuendasin projekti ZIP-paki. Täielikku Windowsi ehitust tuleb kontrollida Visual Studios.

## 24.09.2026 — serveri valik Seadetes

1. Lisasin Seadete lehele eraldi **Server ja andmeallikas** osa.
2. Programmis saab valida kohaliku töörežiimi või ühise serveri; serveri aadressi ja võtit saab sisestada, ühendust kontrollida ja valikut rakendada.
3. Salvestatud valik jõustub programmi taaskäivitamisel. Režiimi muutus ei asenda ega liiguta olemasolevaid kohalikke projekte.
4. Uuendasin serveri paigaldusjuhendi kasutajaliidese juhistega.


## 24.09.2026 — ühise serveri esimene etapp

1. Lisasin eraldi `Calculaator.Server` projekti ning Windowsi serveri paigaldus- ja haldusskriptid.
2. Lisasin ühise klientide andmebaasi ning muudatuste konflikti kontrolli.
3. Lisasin serveris lõikeparameetrite faili uuendamise koos eelmise versiooni varundusega.
4. Lisasin Calculatorisse valikulise serveriühenduse: kliendid ja lõikeparameetrid laaditakse keskelt, kui `server.json` on seadistatud.
5. Lisasin lõikeparameetrite lehele käsitsi värskendamise nupu. Serverirežiimis toimub parameetrite uuendamine serveris.
6. Kirjutasin `server/README.md` faili paigaldamise, kasutamise ja praeguste piiride kirjelduse.

Kontroll: lähtekoodi ja lahenduse struktuuri staatiline kontroll. Windowsi käivitustest vajab .NET SDK-ga Windowsi arvutit.

## 24.09.2026

1. Ühendasin Nesting lehe **DXF** nupu ekspordiga: valmis nesting salvestatakse kasutaja valitud DXF-faili.
2. DXF-is paiknevad lehed järjest üksteise all; iga lehe kontuur ja tegelikud detailikontuurid on eraldi kihtidel `LEHED` ja `DETAILID`.
3. Detailide nimed ja kogused on kihil `NIMED_KOGUSED`: igal detailil nimi ning iga lehe all koondkogus, arvestades sama lehe kordusi.
4. Iga lehe juures on mõõdud, kliendi nimi, materjal ja ekspordi kuupäev kihil `ANDMED`. Kliendi nimi lisatakse ka pakutud failinime.
5. Eksport küsib kliendi valimist ning kontrollib, et nesting oleks arvutatud. Materjal võetakse nestitud detailide andmetest.

Kontroll: näidis-DXF sisaldab nelja polüjoont ja nelja selgitavat tekstielementi. Lähtekoodi võrreldi näidise paigutussooviga. Windowsi WPF-rakenduse käivitamist ja DXF-i avamist CAD-programmis tuleb kontrollida kasutaja arvutis; siin puudub .NET SDK.
## 24.09.2026 — detailide vahe paksuse järgi

- Nestingu tühja vahe välja korral valitakse automaatselt 10 mm kuni 15 mm paksusele, 14 mm üle 15 kuni 20 mm ja 25 mm üle 20 mm paksusele.
- Käsitsi positiivse vahe miinimum on 5 mm kuni 5 mm paksusel, 7,5 mm kuni 10 mm paksusel, 10 mm kuni 20 mm paksusel ning 15 mm üle 20 mm paksusel (20 mm soovitatav 20–60 mm materjalile).
- 0 mm lubatakse ainult eraldi riskikinnitusega. PDF-il kuvatakse alati punane hoiatus; projekti taasavamisel küsitakse kinnitust uuesti. Tühi automaatne vahe salvestatakse projektis eraldi valikuna.
- Lisatud piirväärtuste kontrollid UI suitsutesti. Käesolevas Linuxi keskkonnas puudub .NET SDK ja Windowsi WPF käivitustest jääb kasutaja arvutisse.
## 24.09.2026 — DXF-vahekaardid ja keelevalik

- DXF-is on endine kõigi lehtede Model-ruumi joonis ning nüüd iga paigutuse jaoks eraldi millimeetrites paberiruumi vahekaart `LEHT_001`, `LEHT_002` jne. Paberiruumi igale vahekaardile joonistatakse päris detailikontuurid, lehe kontuur, kliendi andmed ja kogused. Paigutusobjektide näidis läbis ezdxf auditi; programmi toodetud DXF-i käivitus- ja AutoCAD-test vajab Windowsit.
- Seadete keelevalik kuvab `Eesti` ja `English`, salvestab vastavalt `et` või `en`. Laiendasin dialoogide ühist tõlketeed ja tõlkisin peamised nestingu ekspordi ning seadete olekuteated. Kõik dünaamilised dialoogid ja süsteemi vead ei ole veel täielikult tõlgitud.
