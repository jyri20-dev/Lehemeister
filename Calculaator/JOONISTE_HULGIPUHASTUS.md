# Mitme joonise puhastus

## Pildist või PDF-ist eraldi detailid (arendusharu, 20.10.2026)

Üksikpuhastaja **Pildist / PDF-ist detailid…** avab PDF-i või pildi detailide ülevaatuse. Igal detailil on oma tööala, kontuurid/avad, mõõdutõend või käsimõõt, nimi, paksus ja valikuline kogus. Pärast eraldi kinnitamist saab salvestada eraldi DXF-id uude seansikausta või lisada kontrollitud detailid kalkulatsiooni. OCR-i või jälituse ebaõnnestumisel säilib käsitsi parandamise tee. Enne lõikamist tuleb üle vaadata ka rastrijoone servanihe ja tsentrimärkidega avad. Täpne töövoog ja piirangud: [Pildist või PDF-ist DXF](PILDIST_DXF.md).

Senine DWG/DXF-i hulgipuhastus, tegeliku laiuse tähendus, CUT/ENGRAVE rollid ja hinnangulise PDF-i ekspordikeeld säilivad. PDF-i/pildi detailide töövoog ei paku painutatud kuju automaatset lahtipainutamist ega puuduva geomeetria oletamist.

## Salvestuskaust (20.10.2026)

Üksik- ja pakipuhastaja akna ülaosas on **Salvestuskaust** ning **Vali kaust…**. Vali puhastatud DXF-ide sihtkaust enne töö alustamist; kui kaust on valimata, küsib puhastaja seda esimese puhastuse alguses. Kaustavaliku tühistamine jätab analüüsi alustamata ja varasemad tulemused alles. Valitud tee on aknas nähtav ning sama akna järgmised puhastused ja salvestused kasutavad seda uuesti. Üksikpuhastajast pakipuhastajasse minnes antakse kaustavalik kaasa.

**Salvesta DXF** / **Salvesta kontrollitud DXF-id…** loob valitud kausta iga salvestuse jaoks uue **Puhastatud_…** alamkausta. Nii jäävad originaalid ja varasemad tulemused alles. Pakipuhastuse tulemuste juures säilib `puhastuse-aruanne.json`. Hinnangulise PDF-i kalkulatsioon ei vaja salvestuskausta ja selle DXF-eksport jääb keelatuks.

## Algjooniselt valimine ja graveering (arendusharu, 19.10.2026)

Ebaselge fail pakutakse ülevaatuseks automaatselt; korraga on avatud üks ülevaatus. **Vaata / paranda valitut** avab sama vaate käsitsi. Üksikpuhastajas vali **Vali joonelt / graveering**. Vasakul on algjoonise objektid ja nende värvid, paremal valiku tulemus.

1. Klõpsa algjoonisel joont või vali see objektide loendist. Ctrl lisab valikusse; korduv klõps samas kohas liigub kattuvate objektide vahel. Hiireratas suumib, keskmine nupp nihutab, Home sobitab joonise aknasse.
2. Määra valitud objektidele **Lõikus**, **Graveering** või **Jäta välja**. Roheline ja kollane algvärv on vihjed; graveering tuleb kinnitada. Tabelirea olekuvärv kirjeldab kontrolli tulemust, mitte joonte otstarvet.
3. Vali lõigatav vaade või piira selle faili tööala. Väljaspool ala olevad objektid jäävad analüüsist välja; piiri ületavaid jooni ei kärbita ja need vajavad lahendamist. Vaade, tööala ja tegelik mõõt ei kandu teistele failidele.
4. Sama üleslaaditud paki teiste failide jaoks vali näidisobjekt, reegli tingimused ja otstarve, vaata **reegli eelvaadet**, seejärel rakenda. Tingimused kasutavad lähtekihti, tegelikku värvi ja vajadusel joone tüüpi. Vastuolulised reeglid tuleb lahendada. Hiljem lisatud failidele reeglit automaatselt ei laiendata.
5. Kontrolli kontuure, avasid ja tegelikku laiust, märgi kontrollituks ning kinnita. Reegli või objekti muutus tühistab mõjutatud failide varasema kinnituse. Valikuid saab tagasi võtta ja taastada. **Uus pakk / lähtesta reeglid** tühjendab failid ja ajutised reeglid.

Suletud lõikekontuurid määravad detaili kuju ja avad. Selgesõnaliselt valitud avatud siselõige säilib CUT-rajana. Graveering säilib eraldi avatud või suletud rajana: see ei muuda pindala, avasid ega nestimise kokkupõrkeid. Projekt, kalkulatsioon ja CAD-väljund kannavad rajad kaasa; DXF-is on roheline **CUT** ja kollane **ENGRAVE**, millimeetrites. Paigutatud rajad pöörduvad ja peegelduvad koos oma detailiga. Väljund loetakse uuesti üle ja kontrollitakse. Graveeringu või avatud siselõikega puhastaja DXF-i tavapärane import suunab tagasi joonisepuhastajasse, sest vana imporditee ei säilita neid radu.

**Graveeringuaega ega hinda ei lisata lõikeajale.** Kalkulatsioon näitab selle kohta hoiatust. Graveerimise hinnastamine vajab eraldi tööoperatsiooni. SVG, tootmise XML ja vanad eksporditeed, mis neid radu säilitada ei oska, keelduvad selge teatega. Binaar-DXF-i täielikku algobjektide loendit ei saa selles vaates kinnitada: salvesta CAD-is tekstipõhine ASCII DXF. Teksti graveerimiseks ei teisendata fonte automaatselt joonekontuurideks: toetamata valitud objekt blokeerib kinnitamise.

Puutuvaid ava-alternatiive ja võimalikke materjalisaari ei kinnitata automaatselt ka siis, kui mõõtkava on kindel. Operaator peab algjooniselt otsustama, milline ava kuju on õige. Programm ei paranda poolringi oletuse põhjal täisringiks. Algfailid jäävad muutmata; enne kinnitamist kontrollitakse, et avatud algfail pole vahepeal muutunud. Täieliku alggeomeetria vahemälu on piiratud; vajadusel loetakse fail uuesti. Reeglid kuuluvad ainult avatud puhastuspaki juurde.


Joonise puhastaja → **Puhasta mitu DWG/DXF-i…** → **Vali DWG/DXF-failid…** (võib valida 10 või rohkem, ka segamini) → **Puhasta kõik**.

Ka kalkulatsiooni **Lisa CAD** failivalik näitab DWG-faile. Sealt valitud DWG-d avatakse hulgipuhastajas ja analüüs algab automaatselt. Pärast mõõtude ja kontuuride kontrollimist vali **Lisa kontrollitud kalkulatsiooni**. Kui valikus oli ka DXF- või BOX-faile, jätkub nende tavapärane import seejärel. Puhastaja sulgemine ilma lisamiseta katkestab selle failivaliku impordi.

DWG teisendatakse kohalikult ajutiseks DXF-iks ACadSharp 3.8.0 abil. AutoCADi, välist teisendusprogrammi ega AI-võtit pole vaja. Mõõduobjektid säilitatakse teisendusel mõõtkava analüüsi jaoks; seejärel rakendatakse sama puhastust nagu DXF-i puhul. Lugeja teatatud vigade ja geomeetriat kandvate toetamata olemite (Region, 3D-keha) korral fail peatatakse, mitte ei kasutata vaikselt osalist geomeetriat; mitte-geomeetria objektid (visuaalstiil, mõõduseos, proxy-objekt, tabelikirje, AutoCAD Mechanical osaloend) ja proxy-/tabeliolemid ei peata faili (2.7.29, vt allpool). Teisenduse hoiatused kuvatakse faili tulemusreas. Originaalne DWG jääb alles. Puhas väljund on DXF.

**Ingliskeelne vaade (2.7.28):** kui liides on inglise keeles (Seaded → English), on hulgi- ja üksikpuhastaja analüüsil tekkivad tekstid (rea tulemus ja põhjus, hoiatused, olekurida, mõõtkava ja vaate valiku laused, vead) inglise keeles; eestikeelne vaade on endine. Logiread, väljundkaust ja failinimed jäävad eesti keelde. Juba arvutatud read ei tõlgi ümber, kui keelt vahetada: vajuta uuesti **Puhasta kõik**.

Iga fail analüüsitakse eraldi. Olemasolev DXF-lugeja eemaldab teksti ja mõõduelemendid, ühendab topeltjooni ning tuvastab suletud kontuure. Avad jäävad detaili juurde. Vigane fail ei katkesta ülejäänud faile. Töötlust saab peatada; ühe faili ajapiir on kolm minutit.

„Märgi kõik kasutatavad” märgib korraga read, millel on puhastatud kontuurid ja positiivne tegelik laius (2.7.27: mitte punaseid, kollaseid ega vaate valikut ootavaid ridu, vt allpool). Linnukese eemaldamine tühjendab kõigi ridade kinnituse. Puhastaja saab avatud lisajooned eemaldada, kui failis on tegelikud suletud kontuurid ning ainus blokeeriv leid on avatud geomeetria. Kattuvad kontuurid ja täielikult avatud detail jäävad blokeerituks. Puhastaja ei asenda puuduvat kontuuri ristkülikuga. Kontrolli eelvaates, et eemaldatud jooned ei olnud detaili vajalik osa.

Puudulik DIMSTYLE ei muuda millimeetrites deklareeritud faili automaatselt ühikuta failiks: algne laius tuleb faili geomeetriast, kuid mõõdutekstide järgi skaalat ei tuletata. Puuduv mõõtkavasoovitus on lubatud; seda ei üritata arvuna lugeda.

Kuni 2.7.26 (2.7.27 kohta vt järgmine jaotis): mõõtkava soovitus kasutab mudeliruumi lineaarse või joondatud DIMENSION-objekti lihtsat arvulist mõõduülekirjutust. Näiteks mõõt „100 mm” kahe 10 ühiku kaugusel asuva mõõdupunkti vahel annab soovituse ×10. Mitme mõõdu suhted peavad ühtima 1% piires. Vastuolu korral jäetakse tegelik laius tühjaks. Tavaline tekst, nurkmõõt, tolerantsitekst ja paberiruumi mõõt ei muuda mõõtkava.

## Mõõtkava, olek ja mitu vaadet (2.7.27)

DWG teisendatakse nüüd eraldi alamprotsessis (`Calculaator.exe --dwg-convert`, ilma aknata) mälu- ja ajapiiriga; rikutud fail ei sulge programmi, rida ütleb põhjuse ja app.log-is on kirje (`[Puhastaja]`). R13/R14 failid (varem „Fail on tühi”) loetakse: ainult mudeliruumi plokk saab standardnime, paberiruumi vaated ei lähe detaili hulka. Kirjanurk ei ole detail ja lõikuvad kontuurid ei blokeeri, kui suletud detail on olemas.

Mõõtkava tuletatakse joonise enda mõõtudest: mõõdu **kuvatud väärtus ÷ joonistatud pikkus** (ka SolidWorksi „<>” mõõdud ja DIMLFAC), ainult valitud kontuuri mõõdud. Tabelis on veerud **Olek**, **Mõõtkava ×**, **Tegelik laius mm** ja **Suurus mm** ning tulemuse lahter on roheline (≥ 3 ühtivat mõõtu), kollane (vähe mõõte, hälbiv mõõt, ×1 ainult eeldatud mõõtudeta mm-failis) või punane (mõõtkava teadmata või vastuolus – tegelik laius jääb tühjaks). Massimärge ja lehe suurus on ainult vihjed. Mõõtkava ja tegeliku laiuse saab alati ise sisestada; rida ütleb siis „Mõõtkava käsitsi: …”.

„Märgi kõik kasutatavad” ei märgi punaseid ega kollaseid ridu (ka mitte mõõtudeta joonist eeldatud ×1-ga) – need kontrollib ja märgib operaator.

**Mitu sarnast mõõdetud vaadet:** fail tuleb eraldi loendisse („Vajab vaate valikut”, sinine rida) ja vaate valib operaator: topeltklõps või **Vali vaade…** avab valikuakna (pisipilt, joonistatud ja päris suurus, mõõtude ja aukude arv). Valimata faili ei märgita, ei lisata ega ekspordita. Üksikpuhastajas on vasakul loend „Vaated”.

**Vaata / paranda valitut** avab algjoonise ja puhastatud tulemuse kõrvuti. Seal saab määrata objektide otstarbed, valida kontuure ja kinnitada mõõtu. Tabelis saab sisestada tegeliku laiuse mm ning märkida faili kontrollituks. Mõõdu muutmine tühistab eelmise kinnituse. Märkimata faile ei ekspordita ega lisata kalkulatsiooni.

**Salvesta kontrollitud DXF-id…** loob valitud kausta uue alamkausta. Sinna salvestatakse CUT-kihiga millimeetrites DXF-id ja `puhastuse-aruanne.json`. Originaale ei kirjutata üle. Eksport kontrollib iga salvestatud faili CAD-teegiga uuesti avades. **Lisa kontrollitud kalkulatsiooni** lisab kontrollitud detailid olemasoleva puhastaja töövooga.

## Mida puhastaja teeb, kui detaili ei saa selgelt valida (2.7.29)

2.7.28 peal oli 4736 päris DWG-st punane 98,7 %: ACadSharp-i DXF-kirjutaja teatab iga 2007+ DWG visuaalstiilist (`VisualStyle`), mõõduseosest ja proxy-objektist „Object not implemented” ja puhastaja pidas seda veaks. Need objektid ei kanna lõikejooni; nüüd jäävad nad vahele (logis `[Puhastaja]` rida, reale hoiatust ei tule). Proxy- ja tabeliolemid jäetakse vahele hoiatusega „jättis vahele N proxy- või tabeliolemit”; Region ja 3D-keha keeldumine nimetab olemitüübi. Lugemisel ei peata faili dubleeruv tabelikirje (`ByBlock`/`ByLayer`) ega AutoCAD Mechanical osaloend. Korduvad hoiatused (ainult käepide erineb) on üks rida koos arvuga.

- **Puutuvad kontuurid ei ole viga.** Kontuurid, mis puudutavad üksteist punktis (ava puudutab välisjoont, kaks vaadet ühes nurgas), saavad detailiks; lõikumine, ühine joonelõik, kahekordne kontuur ja iseennast lõikav kontuur on endiselt keelatud. Rea tooltipis on märge „N kontuuripaari puudutavad üksteist”.
- **Paberiraami ei leitud ja kõigi kontuuride valik ei sobi kokku** (kontuurid lõikuvad või puudutavad; plokiviidetena joonistatud vaated): puhastaja valib põhivaate raamita (joonise mõõtudega varustatud kontuuridest suurim, muidu suurim välimine kontuur koos avadega), jätab ülejäänud valimata ja märgib valiku **arvamuseks** – rida on kollane ja „Märgi kõik kasutatavad” seda ei märgi. Kui teine välisjoon on peaaegu sama suur, läheb fail loendisse „Vajab vaate valikut” (sinine). Joonise välimine ristkülik proportsiooniga 1,34–1,5 (nt 277 × 190 vasaku servaga raam), mis ümbritseb vaadet, loetakse raamiks.
- **Valitud kontuure ei saa detailideks teha** (kontuurid lõikuvad, liiga keerukas valik): tabeli rida ei lähe enam punaseks veateatega, vaid on kollane „VAJAB KONTUURIDE VALIKUT”; **Vaata / paranda valitut** avab algjoonise ülevaatuse ning kontuurid ja joonte otstarbed valib operaator; enne seda rida ei märgi ega kinnita.
- Ikka punased: tühi mudeliruum (geomeetria välises viites), UNDERLAY/ainult mõõdud, Region/3D-keha, 3D-objektid (`N objekti ei ole XY-tasandis`), puuduv plokk, liiga keeruline joonis, mõõtkava teadmata ühikuta joonisel.

## Piirangud

- Käesolev hulgipuhastus toetab DWG-d ja DXF-i. PDF ja pildid jäävad üksikpuhastajasse.
- Mõõtkava analüüs (2.7.27) loeb lineaarsete, joondatud ja ordinaatmõõtude kuvatud väärtust ja DIMLFAC-i; raadius-, diameeter- ja nurkmõõdud, binaar-DXF, vabatekstina või joonteks lõhutud mõõdud ei ole tõend. Ühikuta mitte-meetrilise või tollides joonise mõõdu sisestab operaator.
- Mõõduülekirjutus võib olla tahtlik või vaade katkestatud. Soovitus vajab kontuuri ja mõõdu kontrolli enne lõikefaili kasutamist.
- Tundmatul kihil olevat suletud kirjanurka või mitut projektsiooni pole alati võimalik detailist eristada. Kontrolli eelvaadet ning eemalda üleliigsed kontuurid üksikpuhastajas.
- AI-teenust ega API-võtme salvestamist selles muudatuses ei lisatud: kirjeldatud DXF-puhastus töötab kohalikult. AI vajadus sõltub tegelikest ebaselgetest joonistest.

## Katsed

12 DXF-i täistsüklis eemaldati tekst/mõõduelemendid ja topeltjooned, 10× mõõtkava rakendati ning ekspordid loeti uuesti 100 × 50 mm kontuuridena. Eraldi kontrollitud vastuolulised mõõdud, paberiruum, nurkmõõdud, tolerantsitekst, vabatekst ja katkestamine. DXF regressioonikomplekt: 313 läbitud kontrolli; puhastaja sihtkomplekt: 144 läbitud kontrolli. Kasutaja tegelikke puhastamata jooniseid pole selle muudatuse katses veel kasutatud.

DWG lisakontroll: tekitatud päris binaarne DWG koos teksti, ava ja 100 mm mõõduülekirjutusega 10 ühiku kontuuril. Kohalik puhastus säilitas ava ja pakkus 10× mõõtkava; originaalfaili SHA-256 jäi samaks. Vigane DWG peatati. Puhastaja sihtkomplekt pärast DWG lisamist: 147 kontrolli, 0 ebaõnnestumist. Kasutaja tegelikke DWG-faile pole veel kontrollitud.

CAD-lugeja dokumentatsioon: https://github.com/DomCR/ACadSharp/tree/v3.8.0
