# Kasutaja juhitav joonisepuhastus ühe laaditud komplekti piires

Kuupäev: 19.10.2026. Staatus: kasutaja kinnitatud kavand; teostus on arendusharus `feat/batch-cleaner-guidance`. Kontrollitulemused on [valideerimisaruandes](../plans/2026-10-19-batch-cleaner-guidance-validation.md). Allpool kirjeldatud lähteolukord on kavandi koostamise seis.

## Eesmärk ja kinnitatud soovid

Operaator tahab tehnilisest DWG/DXF-ist saada õige lõikedetaili koos graveeringuga. Ebaselge tulemuse puhul peab programm näitama algset joonist ja võimaldama vajalikku vaadet ning joonte otstarvet otse joonisel määrata. Ühel näidisel kinnitatud reegel peab aitama käsitleda sama laaditud komplekti teisi sobivaid jooniseid. Järgmine komplekt võib kasutada teistsuguseid kokkuleppeid.

Jüri kirjeldatud tavapärane värvitähendus: roheline lõikus, kollane graveering. See on kinnitatav lähtejoonise tava. Kasutaja kinnitas 19.10: graveering säilib eraldi graveerimiskihil ja eristatakse lõikusest.

## Tõendid ja olemasoleva lahenduse piirid

19.10 uurimises analüüsiti 122 päris DWG-d. Main-puhastaja ja PR #1 andsid samad sisulised tulemused: 90 rohelist, 16 kollast, 14 vaatevalikut, 2 mõõtkavata faili, töötluserandeid 0. Neljal rohelisel põhivaate valikul tekkisid augu sisse jäävatest pool- või veerandringidest pisikesed lisadetailid. Lokaalne sisalduvuse katse kõrvaldas lisadetailid, kuid ei tõendanud ava õiget kuju. Kliendifaile ega failinimesid sellesse kavandisse või sünteetilistesse testidesse ei lisata.

Praegune üksikpuhastaja valib loendi märkeruutudega juba leitud suletud kontuure. Lõuend ei võimalda allikaobjektil klõpsates otstarvet valida. Native DWG/DXF-i „Originaali eelvaade” on praegu suletud kontuuridest tehtud mustvalge pilt: eemaldatud/avatud jooni ega nende värvi sealt taastada ei saa. Import säilitab teekonna tasemel kihi ja olemitüübi, kuid puhastatud kontuuri juures puuduvad allika ID, värv ja otstarve. Eksport kirjutab praegu ainult suletud CUT-polüjooni.

Lähtealus on main a49d29369ace302be7e6e3ff969d389d84280272. Ühise DrawingPrep.Core teegi PR #1 on eraldi, liitmata. Teostusel tuleb esmalt kokku sobitada selle jagatud API ja hostikonksud; kavand ei eelda PR #1 ega PR #2 automaatset liitmist.

## Lähenemise valik

Soovitus on deterministlikud komplektireeglid koos interaktiivse erandite ülevaatusega. Kasutaja näeb täpselt, milline värvi/kihi/joonetüübi tunnus millise töötluse põhjustab, ning saab valiku tagasi võtta.

Üksikfaili käsitsi valik jääb alati võimaluseks; ainult käsivalik ei vähendaks sama komplekti korduvat tööd. Kuju sarnasusest lähtuv üldistamine võib anda operaatorile soovitusi, kuid esimene teostus ei kanna ühe detaili koordinaate ega vaatevalikut põhjendamatult üle teistsugustele joonistele. Üldist automaatset lõikegeomeetria „õppimist” ei lubata ega eeldata.

## Operaatori töövoog

1. Operaator laadib DWG/DXF-komplekti. Programm teeb eelanalüüsi ja kogub valikut vajavad failid ülevaatusjärjekorda. Tavalisi failivaliku- ja edenemisnuppe säilitatakse.
2. Esimene ebaselge tulemus avaneb ühes kontrollivaates niipea, kui selle ülevaatus on valmis. Teiste failide eelanalüüs võib jätkuda. Järgmised küsimused lähevad samasse järjekorda; iga fail ei ava uut akent ega varasta pooleliolevalt valikult fookust.
3. Vaade näitab kõrvuti või lülitatava ülekattena algseid objekte ja puhastatud tulemust. Algvaates on tegelikud CAD-värvid, kihid, avatud jooned ning teksti- ja mõõduviited. Suum, nihutamine ja joone esiletõstmine töötavad mõlemas vaates koos.
4. Operaator valib kõigepealt vajaliku detailivaate: tuvastatud kandidaadilt klõpsates või piiritleb tööala. Tööala on valiku abivahend, mitte automaatne geomeetria kärpimine ega tõend detaili mõõtkavast.
5. Objekti või ühendatud kontuuri valimisel määratakse otstarve: **Lõikus**, **Graveering**, **Jäta välja**. Lõike puhul saab määrata väliskontuuri ja avad. Kattuvate joonte korral kuvatakse valitavate objektide loend ja eristuv esiletõst; sama värv ei ühenda objekte pöördumatult üheks.
6. Programm arvutab tulemuse uuesti. Näha on osade ja avade arv, lõike- ning graveerimisjoonte eristus, mõõtkava ja muudatused. Puudulikku või katkist kontuuri ei asendata ristkülikuga.
7. Operaator võib kinnitada **„Rakenda sama reegel selle komplekti sobivatele failidele”**. Enne rakendamist näidatakse reegli tingimust, mõjutatud failide arvu ning enne/pärast näiteid. Kohandatav tingimus võib kasutada algset kihti, lahendatud värvi, joone tüüpi ja olemi tüüpi. Vaikimisi pakutakse konkreetset kihi + värvi kombinatsiooni; värvi üksi kasutamine on operaatori teadlik valik.
8. Sobivad failid analüüsitakse reegliga uuesti, sh juba töödeldud failid. Vastuoluline tulemus, erinev ehitus või puuduva tunnusega fail jääb kontrollijärjekorda. Iga faili mõõtkava ja kontuuride terviklikkus kontrollitakse eraldi. Komplektireegel kannab üle ainult objektide otstarbe; esimese joonise tööala, vaade, kontuuride koordinaadid ega graveeringu detailiomanik ei kandu automaatselt teisele joonisele.
9. Operaator saab reegli või ühe faili paranduse tagasi võtta, parandada, kinnitada ja eksportida. Järgmise komplekti alustamine tühjendab automaatse reeglikonteksti.

### Visuaalne ja klaviatuuriga valimine

Valitud objekt eristub paksuse, selge esiletõste ja nimetusega; allikavärv jääb nähtavaks. Roheline/kollane allikavärv ja töötluse olek ei tähista sama asja. Oleku juures kasutatakse alati teksti ja märki, et lõikuse või graveeringu värv ei varjaks kontrollivajadust. Kollane joon peab valgel taustal olema loetav.

Loendi kaudu peab saama teha sama valiku kui hiirega. Tagasi/edasi muudatus, Escape valiku tühistamiseks ning suumi juhtimine säilivad ka tiheda joonise puhul. Kasutajaliides kasutab olemasolevaid WPF-komponente, Calculaatori identiteeti ning ET/EN tõlkeviisi.

## Värvi ja objekti päritolu

Allikamudel luuakse enne lõikekihi filtreerimist ja kontuuride ühendamist. Igal joonisel on muutumatu alus: allika objekti ID, plokiviite tee, teisendus, kiht, algne värvimäärang, lahendatud kuvavärv, joone tüüp, olemi tüüp ja geomeetria. Reegli valiku ning kontuuri vahele säilib seos algsete objektidega.

Värv tuleb lahendada õigesti ka **ByLayer**, **ByBlock**, ploki 0-kihi pärimise, ACI-värvi ja TrueColori puhul. Kui DWG-teisendaja vajalikku päritolu ei säilita, märgitakse tunnus teadmata; seda ei asendata oletatava rohelise või kollasega. Peidetud kihid ei muutu värvi tõttu automaatselt lõikuseks. Mõõduobjektid ja tekstid on algvaates eraldi viited, mida joonetuvastus ei tohi kogemata lõikeahelasse ühendada.

Teostuse ulatus: selle versiooni reeglivalikus on kiht + värv, värv, kiht ning kiht + värv + joone tüüp. Olemi tüübi tingimus on andmemudelis olemas, kuid pole kasutajaliideses veel valitav.

## Komplektireeglite ulatus ja kehtivus

Komplekt on ühe laadimisega saadud failide kogum. Reegli rakendamise mõjutatud failide loend on kasutajale nähtav. Hiljem lisatud failid liituvad reegliga alles eraldi sobivuse kontrolli järel; uus komplekt alustab puhtalt lehelt.

Eelistusjärjekord: üksiku objekti/joonise käsitsi kinnitatud erand, kasutaja kinnitatud komplektireegel, automaatne soovitus. Sama prioriteediga vastuolulised reeglid küsivad lahendust; viimane reegel ei kirjuta vaikselt varasemat kinnitust üle.

Reegli või geomeetria muutus loob uue analüüsiversiooni ja tühistab mõjutatud failide vana kinnituse. Taustatöö vanema versiooni tulemus ei kirjuta uuemat käsivalikut üle. Ühe objekti rollimuutus on tagasivõetav. Originaalfailid jäävad muutmata.

## Lõikuse ja graveeringu eraldi geomeetria

- **CUT** sisaldab kinnitatud väliskontuure ja lõikeavasid. Need määravad detaili materjaliala, mõõdud ja nestingu kokkupõrkekuju. Operaatori kinnitatud avatud siselõige säilib eraldi avatud CUT-teena: selle pikkus arvestatakse lõikusena, kuid see ei muutu automaatselt auguks ega graveeringuks. Katkine väliskontuur ei ole lubatud avatud siselõige ja vajab parandamist.
- **ENGRAVE** sisaldab eraldi avatud või suletud graveerimisgeomeetriat. Graveering ei muutu lõikeavaks, materjalisaareks ega eraldi detailiks ning ei lähe lõikekontuuride sulgemise või ühendamise algoritmi sisendisse.
- Graveering peab kuuluma konkreetsele detailile ja kasutama selle sama mõõtkava, pööramist, peegeldamist ning nihet. Sama ala mitu võimalikku omanikku või detailist välja jääv märgistus vajab valikut; seda ei kärbita ega jäeta vaikselt välja.
- Selgesõnaliselt graveeringuks valitud tekst säilitatakse toetatud juhul tekstina koos vajalike stiiliandmetega. Teksti muutmist masina jaoks kontuurideks selles muudatuses ei eeldata. Esimeses etapis võib toetamata teksti graveeringuks kinnitamine ekspordi blokeerida; kõigi fontide tuge ei seata esimese PR-i eeltingimuseks. Toetamata graveeringuolem või vajalik puuduv stiil peatab selle faili ekspordi selge põhjusega, mitte ei kao väljundist.
- Puhastatud DXF sisaldab rolle nii kihinimega kui selge kuvavärviga: CUT roheline, ENGRAVE kollane. Ühik on millimeeter. Mõlemale rakendatakse täpselt sama detailiteisendus; mitme detaili eksportimisel liiguvad märgistused oma detailiga.
- Ekspordi kordusavamine kontrollib eraldi lõike- ja graveerimisobjektide säilimist, geomeetriat ja asendit. Ainult objektide koguarvu kontroll ei piisa.

### Kalkulatsiooni ulatus

Graveering säilib detaili andmetes, puhastaja väljundis ja detaili kopeerimisel/salvestamisel. Lõikeaeg ja lõikepikkus arvestavad ainult CUT-geomeetriat; avade ja läbistuste arv tuletatakse kinnitatud suletud kontuuridest ning avatud lõigete radadest vastavalt olemasolevatele lõikusreeglitele. Graveeringu pikkust saab näidata eraldi; uue graveerimishinna või masinakiiruse automaatset tuletamist värvist ei lisata. Kui graveeringuaega veel ei hinnastata, peab kalkulatsiooni kasutaja sellest aru saama. Selle muudatuse vastuvõtt ei eelda uue hinnastamismudeli väljamõtlemist.

## Kontrollivajaduse põhjused

Ülevaatusjärjekorda lähevad mitu võimalikku detailivaadet, vastuoluline rollireegel, tundmatu/muundunud värvitunnus, puuduv või vastuoluline mõõtkava, katkine välispiir, ebakindel augu kuju, vastuoluline pesastus ja graveeringu määramata kuuluvus. Ühe automaatselt valitud põhivaate sees tekkivad pisisaared või mitu osa ei jää üksnes tugeva mõõtkava tõttu roheliseks.

Kontuurivalik ja detaili moodustamine kasutavad ühte piiri arvestavat sisalduvuspoliitikat. See on vajalik veaparandus, kuid poolringi ja täisringi vahelise insenertehnilise tähenduse lahendamiseks näidatakse allikat ning säilitatakse kandidaadid. Ükski komplektireegel ei kinnita teise faili mõõtu või õiget lõikeava ainult esimese faili põhjal.

## Komponendid ja seosed

1. **Allikajoonise mudel ja lugeja:** hostist sõltumatu, muutumatu originaalobjektide ning päritolu kirjeldus. DrawingPrep.Core tagastab andmed; WPF-host joonistab.
2. **Rollide ja komplektireeglite hindaja:** puhas, testitav teisendus allikamudelist rollideks; eraldi reegliversioon ja diagnoosid. Ei käsitse aknaid ega muuda lähtefaile.
3. **Kontuuride koostaja:** saab üksnes valitud CUT-objektid ning tagastab valideeritud suletud kontuurid, kinnitatud avatud siselõigete rajad ja päritoluseosed. Avatud CUT-rada mõjutab lõikepikkust ja alustusi, mitte materjaliala. ENGRAVE jääb eraldi.
4. **Ülevaatusvaade ja järjekorra koordinaator:** klikivalik, tööala, võrdlus, tagasivõtmine, sobivuse eelvaade ja kinnituse kehtivus. Piiratud tööjärjekord säilitab olemasolevad tühistamise, aja- ja mälukaitsed.
5. **Detaili ja DXF-i eksport:** kaks otstarvet, ühine koordinaaditeisendus ja eraldi kordusavamise kontrollid. Vana ainult-CUT-detaili lugemine ning eksport jätkavad samamoodi.

Suure joonise täielik mudel ei pea korraga iga faili kohta mälus olema: kasutatakse piiratud vahemälu ja säilitatakse algallika viide. Ülevaatamiseks vajalik alus säilib, kuni komplekt lõpetatakse; üksiku analüüsitöö ajutise kausta koristamine seda ei kustuta. Taastamine lähtefailist peab kontrollima faili räsi ja kinnituste kehtivust.

## Vastuvõtukontrollid

- Sünteetiline roheline väliskontuur + lõikeavad + kinnitatud avatud siselõige + kollased avatud ja suletud graveeringud: üks õige detail, eraldi ENGRAVE, graveering ei muuda CUT-pindala ega avade arvu ning avatud siselõige säilib CUT-teena.
- ByLayer/ByBlock, ploki 0-kiht, pesastatud insert, ACI ja TrueColor; tundmatu tunnus küsib kontrolli.
- Klõpsuga ja loendi kaudu sama objektivalik; kattuvad jooned, tööala, suum ning tagasivõtmine. Filtreeritud või avatud joon on algvaates valitav.
- Komplektireegel sobivatele failidele, vastuoluline erand, hiljem lisatud fail, uus komplekt, reegli eemaldamine ning poolelioleva taustatöö aegunud tulemus. Mõjutatud kinnitused tühistuvad.
- Raamiga mõõdetud põhivaade ja augu sees piiri puudutav pool-/veerandring: ei automaatselt kinnitatud pisidetaile ega tõendamata ava muutmist täisringiks.
- Graveeringu ja CUT-i kordusavamine õiges ühikus ja samas asendis, ka pööratud/peegeldatud detaili, mitme detaili ning teksti/stiiili puhul. Toetamata graveering ei kao vaikselt.
- Kalkulaatorist nestingusse lisamine, projekti salvestamine/taasavamine, detaili kopeerimine ning nestingust toetatud CAD-eksport: graveeringu ID, detailiomanik ja teisendus säilivad; toetamata eksporditee blokeeritakse selge põhjusega. Ükski tee ei tohi kinnitatud graveeringut vaikselt kaotada.
- Olemasolev ainult-CUT import, mõõtkava, vaatevalik, puhastaja ning detaili salvestamise regressioonid. ET/EN, hele/tume ja klaviatuurivalik.
- Kohalik 122 faili komplekt enne/pärast võrdlusena; tulemusi hinnatakse ka pildiliselt. Uue geomeetria õigsust ei kinnitata üksnes roheliste ridade ega detailide arvu järgi. Kliendifaile ei avaldata.

## Ulatus ja üleandmine

See kavand katab DWG/DXF-i puhastamise, ülevaatamise, komplektireeglid ning graveeringu säilitamise. PDF-i/pildi joonetuvastuse muutmine, universaalne kujuõpe, uus graveerimise hinnastamismudel ja sorteerija on eraldi tööd. Rakenduse nimi ja logo jäävad Calculaatoriks.

Enne teostust vaadatakse see kavand üle, seejärel kirjutatakse tööplaan koos kontrollitavate etappidega. Tootemuudatus läheb eraldi feature-harusse ja PR-i; Jüri teeb liitmise. Seda kavandit ei käsitleta juba valmis funktsioonina.