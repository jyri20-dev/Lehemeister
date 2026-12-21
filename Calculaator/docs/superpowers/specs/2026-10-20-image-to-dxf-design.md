# PDF-ist ja pildist eraldi DXF-detailid

Kuupäev: 20.10.2026. Haru: `feat/image-to-dxf`. Lähtealus: main `70f2c2abae0bd61596a3974db9bd7acabf16820d`.

Staatus: kasutaja kinnitas töövoo ja käesoleva kirjaliku kavandi 20.10.2026. Olemasolevast usaldusväärsest mõõduinfost tuleb mõõtkava pakkuda automaatselt ja küsida kinnitust. Teostusplaan koostatakse selle kavandi alusel; funktsiooni ei ole veel teostatud.

## Eesmärk ja ulatus

Jyri Calculator peab tehnilisest PDF-ist või pildist välja võtma üksikud lehtmaterjali lõikedetailid, määrama nende mõõtkava 1:1 ning salvestama need eraldi DXF-failidena paksuse järgi. Faili nimi tuleb joonise/detaili tähisest; kui kogus on olemas, lisatakse see nime lõppu. Operaator peab saama tuvastatud kontuuri pildil kontrollida, parandada või ise joonistada.

Töö toimub kalkulaatori olemasoleva puhastaja juurde lisatavas ühtses detailiülevaatuses. Eraldi `DXF_korrastaja` hoidla on võrdlusmaterjal failinime ja paksusekausta tavade jaoks; seda hoidlat siin ei muudeta. Olemasoleva DWG/DXF-puhastaja lõike- ja graveerimisrollide töövoog säilib.

Väljund on DXF. See töö ei hõlma kogu tehnilise lehe DWG-ks taastamist, 3D-kuju lahtipainutamist ega puuduva geomeetria tuletamist mõnest teisest vaatest. Kui lehel on sama detaili mitu vaadet, valib operaator õige täieliku lõikevaate; teised vaated ei tekita automaatselt lisadetaile.

## Uurimisel kinnitatud lähteolukord

- Kalkulaator impordib juba PDF/SVG vektorjooni ja rasterpilte, kuid olemasolev töövoog tagastab suletud kontuuride punktloendid. Pildi joontuvastus valib suurima suletud heleda piirkonna, mitte operaatori soovitud detaili.
- Praegune mõõduväli skaleerib valitud kontuuride kogu horisontaalse ulatuse järgi. Selle tähendust ei muudeta suvalise külje pikkuseks.
- Originaali eelvaade võib olla terve leht, kuid kärbitud rasterkontuurid on kohalikus koordinaadistikus. Uus ülekate ja mõõtmine vajavad selgesõnalist teisenduste ahelat.
- Eraldi sorteerija loeb DXF-i TEXT/MTEXT-objekte, mitte rasterpildi tähti. Sellel on ranged positsiooni-, koguse- ja 12-märgilise nime reeglid. Neid piiranguid ei kanta uude töövoogu üle.
- Kasutaja antud näidis sisaldab üht rasterpilti 3454 × 2480, PDF-is pole vektorjooni ega tekstiobjekte. Näidist ei lisata avalikku hoidlasse; allika SHA-256 ja diagnostika säilivad kohalikus analüüsikaustas.
- Näidisega käivitatud muutmata puhastaja leidis vaikeseadetega vale kitsa kontuuri. Tundlikuma lävega tekkis detailikandidaat, kuid sellel olev kiri tekitas valesid sisekontuure. Üksnes läve muutmine ei lahenda töövoogu.
- Kohaliku OCR-i diagnostikas parandas algpildi kasutamine tulemuse `Kogus: 2fk` kujule `Kogus: 2tk`. Detailimärgised ja materjal leiti, kuid joonisenumbrit ei loetud kindlalt. Number `3` üksi ei tõenda paksuse kuuluvust detailile. Diagnostika ei olnud uue funktsiooni teostus ega levitatava OCR-mootori test.

## Operaatori töövoog

1. Operaator avab PDF-i või pildi ning valib olemasoleva salvestuskausta. Mitmelehelise PDF-i puhul valitakse leht. Näidatakse lehte ja tuvastatud detailikandidaate.
2. Programm pakub lõikevaateid; operaator valib soovitud detaili või piiritleb tööala ja klõpsab selle materjalipiirkonnas. Kogu lehe raam või tiitelnurk ei ole detaili vaikimisi valik. Samalt lehelt saab lisada mitu eraldi detailikirjet.
3. Ühes vaates on algpilt ning selle peal väliskontuur ja augud. Operaator saab kontuuri valida, eemaldada vale sisekontuuri, lisada ava ning punkti lisada, liigutada või kustutada. Katkise tuvastuse asemel saab joonistada suletud kontuuri käsitsi. Olemas on tagasivõtmine ja taastamine. Käsijoonistamine ei sõltu automaattuvastuse õnnestumisest.
4. Programm pakub mõõtkava automaatselt, kui mõõt ja selle geomeetriline seos on kindlad. Esile tõstetakse kasutatud mõõt ja mõõdetav lõik ning näidatakse millimeetrites saadav laius ja kõrgus. Operaator kinnitab ettepaneku; ta ei pea sama mõõtu uuesti sisestama.
5. Kui mõõdu seost ei leita või tõendid on vastuolulised, märgib operaator kaks punkti või valib sirge külje ja sisestab tegeliku pikkuse millimeetrites. Sama tegur rakendub selle detaili väliskontuurile ja kõigile avadele. Teise detaili või teistsuguse mõõtkavaga vaate suurus ei muutu selle kinnitusega.
6. Samas ülevaates on parandatavad väljad **Detaili nimi**, **Paksus mm**, **Kogus** ja soovi korral **Materjal**. Iga automaatse ettepaneku juures saab näha selle allikat. Operaator kinnitab lõpliku kontuuri, mõõdu ja metaandmed.
7. Iga kinnitatud detail salvestatakse eraldi 1:1 DXF-ina, näiteks `3mm/Osa_A_2TK.dxf`. Puuduva koguse korral kogusesufiksit ei lisata. Tundmatu nimi või paksus avab parandatava välja; puuduvat infot ei asendata vaikse oletusega.

## Geomeetria ja koordinaadid

PDF-i ühine lähteruum on lehe koordinaadistik pärast CropBoxi ja lehe pöörde rakendamist. Nii vektorraja punktid, PDF-i tekst kui ka algpildi pikslid teisendatakse sellesse ruumi; pildile rakendatakse ka selle paigutusmaatriksit. Nii on segasisuga PDF-i rasterkontuur ja vektormõõt samas ruumis. Eraldi pildifaili lähteruum on algpildi pikslites, koos rakendatud EXIF-pöördega. Allika ühik ja teisendus on mudelis selgesõnalised.

Kärbe, töötluslahutus, eelvaate skaleering, suum ja nihutamine säilitatakse eraldi teisendustena. Ekraaniklõps teisendatakse alati tagasi ühisesse lähteruumi; DXF-i millimeetrid saadakse kinnitatud kalibreeringust. Algpildi eraldamine PDF-ist ei tohi kaotada selle paigutust, pööret, peegeldust ega lõikeala.

Rasterallikal kärbitakse vajalik tööala enne töötluspildi vähendamist. Algpildi lahutus säilitatakse kontuuri- ja tekstituvastuse jaoks ressursside piires; eelvaate suurus ei määra geomeetria täpsust. Töötluspiiri ületamisel palutakse valida väiksem ala, mitte ei muudeta vaikselt mõõtmise alust.

Joontuvastus lähtub valitud tööalast ja materjalipiirkonna algpunktist. Raam, mõõdujooned ja kiri ei kinnitu automaatselt lõikeks. Välispiir ning avad on eraldi nähtavad ja valitavad. Väikeste aukude, katkenud joonte või pealetrükitud teksti ebaselgus jääb ülevaates lahendatavaks; puuduvat lõikekontuuri ei asendata ristkülikuga.

Kontuuride valideerimine kasutab olemasolevat geomeetriakontrolli: suletus, lõplikud koordinaadid, nullist erinev pindala, eneselõiked ja avade kuuluvus. Pikslist saadud kontuur jääb lähenduseks ka pärast ühe mõõdu kinnitamist. Näidatakse kasutatud mõõduviidet ja mõõtkava; pildist saadud tulemust ei nimetata taastatud algseks CAD-geomeetriaks.

## Automaatse mõõtkava tõendid

Mõõtkava tõend sisaldab detaili/vaate ID-d, allika liiki, algteksti, väärtust millimeetrites, mõõdu liiki, teksti asukohta, mõõdu- ja abijooni, seotud geomeetrilisi punkte, koordinaaditeisendust ning ebakindluse põhjuseid.

Native CAD-mõõtudel kasutatakse olemasolevaid mõõduankruid ja vaatepõhist mõõtkavaloogikat. Säilib vahe telje suunalise lineaarmõõdu ja otspunktide kaugust mõõtva joondatud mõõdu vahel.

PDF-i tekst ja OCR-i numbrid peavad kõigepealt läbima seostamise etapi:

- Loetav positiivne pikkus ja selle ühik peavad olema teada. Kogus, paksus, kuupäev, joonisenumber, nurk, raadius, läbimõõt ja tiitelnurga `1:5` ei ole esimese teostuse sirge külje kalibreering.
- Tekst peab seostuma ühe mõõdujoone ning selle kahe abijoone või noole otspunktiga. Need peavad vastama valitud detaili kindlale mõõdetavale vahemikule. Lähedus või samasse piirdekasti kuulumine üksi ei piisa.
- Kaldmõõdu puhul ei asendata telje suunalist mõõtu automaatselt kahe suvalise punkti eukleidilise kaugusega.
- Üks üheselt seotud usaldusväärne mõõt võib anda kinnitatava ettepaneku. Kui on veel sobivaid seotud mõõte, peavad need toetama sama ühtlast skaleeringut. Võimalikku vastuolu ei peideta enamushääletusega; sel juhul tuleb valida õige tõend või kalibreerida käsitsi.
- OCR-i usaldus ei ole geomeetrilise seose ega tootmistäpsuse tõend. Liiga lühike aluslõik, puuduv kümnendosa või ebakindel seos vajab täiendavat tõendit või käsitsi mõõtu. Teadaolevat perspektiivi, horisontaalse/vertikaalse skaala vastuolu ega katkestatud vaadet ei saa lahendada ühe ühtlase skaleerimisteguriga: lõplik eksport on blokeeritud, kuni allikas või valitud vaade on parandatud/asendatud. Perspektiiviparandus ja puuduva geomeetria taastamine jäävad sellest tööst välja.
- Kasutatud mõõt, seotud lõik ja tulemuse suurus jäävad operaatorile nähtavaks ka siis, kui vaja on ainult ühte kinnitust.

Valitud vaate, kontuuri, avade, kärpe või mõõduviite muutmine tühistab vastava detaili lõpliku kinnituse. Ühe detaili kinnitatud skaleeringut ei kanta automaatselt teisele vaatele.

Numbrilised otsused on eraldi testitav poliitika: minimaalne kalibreerimisvahemik lähtepikslites, otspunktide lubatud ebakindlus, mõõdu ümardusvahemik, sõltumatute skaalaettepanekute kooskõla ja X/Y skaalaerinevuse piir. DXF-i taasavamisel on eraldi mõõdu, koordinaadi ja pindala absoluutne/suhteline tolerants. Teostusplaan fikseerib nende ühikud, väärtused ja piirjuhutestid enne koodi; OCR-i usaldusprotsenti ega senise CAD-mõõtkava 2% rühmitusläve ei kasutata tootmistäpsuse garantiina.

## Tekst, nimi, paksus ja kogus

Teksti eelistatakse lugeda olemasolevatest dokumendi tekstiobjektidest. Rasterallikal kasutatakse kohalikku OCR-i, mis tagastab teksti koos asukoha ja usaldusinfoga. Teisendus töötab ilma kliendifaile välisteenusesse saatmata.

Levitatava rakenduse valik on eraldi adapteriga Tesseract 5 ja lukustatud `eng`/`est` keeleandmed. Konkreetne Windowsi binaar, kontrollsummad ja sõltuvuste litsentsiteated fikseeritakse teostusplaanis ning pakenduskontrollis. Praegust pakendamata WPF-rakendust ei seota Windows OCR-i MSIX-identiteeti eeldava toega. Kui OCR-i pole või see ebaõnnestub, jäävad kontuuritöö ja käsitsi metaandmete sisestamine kasutatavaks.

Teksti analüüs eristab joonise üldandmeid ja valitud detailiga seotud infot. Tähised nagu `Osa A` ja `Osa B` aitavad eristada detailikirjeid; üldist kogust või kõrvalvaate mõõtu ei omistata neile põhjenduseta. Paksuseks ei valita lehe iga suvalist arvu `3`. Ebaselge seos märgitakse parandamist vajavaks.

Nimed säilitavad Unicode'i ja normaliseeritakse NFC-kujule. Uues töövoos pole sorteerija 12-märgilist nimepiirangut. Failinime jaoks eemaldatakse või asendatakse ainult Windowsis keelatud märgid ning eristatakse nähtavat detailinime ja tegelikku failinime. Paksus peab olema positiivne lõplik arv; sisestus lubab koma ja punkti. Kogus on kas puuduv või positiivne täisarv. Puuduv kogus säilib puuduvana, mitte ei muutu tuvastatud koguseks 1.

## Vastutuspiirid ja eksport

- `DrawingPrep.Core` saab dokumendi/detaili mustandi, koordinaaditeisenduse, mõõdutõendi ning metaandmete ettepanekute ja kinnituste mudelid. Need ei sõltu WPF-ist ega konkreetsest OCR-käivitatavast failist.
- Olemasolevat Python-töötlust laiendatakse eraldi dokumendi/detaili analüüsi toiminguga. Senise puhastaja päringu ja vastuse tähendus säilib; uue töövoo lisainfo ei muuda varasema `width` välja tähendust.
- Kalkulaatori host haldab OCR-adapterit, töötlusprotsesse, katkestamist ja ressursside piire. OCR-i või ühe detaili ebaõnnestumine ei hävita teiste detailide kinnitatud tööd.
- Uus ülevaatus kasutab algpildi ja kontuuri ühist teisendust ning hoiab toimetamise, kalibreeringu ja metaandmed ühe detaili mustandis. Kinnituse kehtivus seotakse selle konkreetse seisuga.
- DXF kirjutatakse olemasoleva kontrollitud eksporditee abil, iga detail eraldi failina, millimeetrites. Lõikus säilib CUT-kihil; olemasoleva CAD-töövoo ENGRAVE-radu ei liideta lõikesse.
- Valitud salvestuskausta alla luuakse senise tavaga uus unikaalne väljundiseanss, selle sisse paksusekaustad. Näidise `3mm/Osa_A_2TK.dxf` tee on selle seansi suhtes. Algallikat ega varasema ekspordi faile ei kirjutata üle. Sama seansi failinimede kokkulangevused lahendatakse enne väljastamist nähtavalt.
- Fail avaldatakse alles pärast kirjutamist ja taasavamise kontrolli. Kaasa salvestatakse aruanne: allikaviide, detail, paksus, koguse olemasolu, mõõtkava tõend ja operaatori kinnitused. Kliendifailide sisu ega täielikke teid ei lisata testhoidlasse või avalikku logisse.

## Vastuvõtukriteeriumid

1. Näidisel saab valida Osa A ja Osa B jaoks eraldi õige täieliku vaate. Leheraam, külgvaade, mõõdujoon ega teksti fragment ei saa vaikselt lõikedetailiks.
2. Puhta sünteetilise vektor- ja rasterjoonise seotud mõõt annab automaatse skaalaettepaneku, näitab kasutatud lõiku ja vajab ainult kinnitust. Mitme eri mõõtkavaga vaate, mõõduahela, pööratud teksti ja vastuolude juhud ei kasuta vale mõõtu.
3. Kahe punkti käsikalibreering töötab horisontaalsel, vertikaalsel ja kaldlõigul. Suum, nihutamine, kärbe, PDF-i pööratud CropBox, pildi paigutusmaatriks ja eelvaate vähendamine ei muuda sama lähtepunkti tulemust. Segasisuga PDF-i pilt ja tekst peavad kattuma. Tõendatud perspektiivi, X/Y moonutuse või katkestatud vaate blokeering ei kao käsitsi ühe pikkuse sisestamisel.
4. Automaattuvastuse ebaõnnestumisel saab luua ja parandada kontuuri, eemaldada vale tekstiava ning lisada tõelise ava. Kinnitust ei saa kasutada pärast geomeetria või mõõduviite muutmist.
5. Nimi, paksus ja valikuline kogus liiguvad ülevaatusest DXF-ideks ja aruandeks muutumatult. Testides on pikad nimed, täpitähed, eraldatud tekstiväljad, puuduv kogus, OCR-i segiajamised ja lubamatud failinimemärgid. Kogus ei muutu skaleerimismõõduks.
6. Kogusega fail saab sufiksi `_2TK`; koguseta fail mitte. Paksused eralduvad kaustadesse. Eraldi detailid, ka nimede kokkulangevuse või osalise vea korral, ei kirjuta üksteist ega algallikat üle.
7. Väljastatud DXF avatakse uuesti ja kontrollitakse mõõte, suletust, avade arvu, pindala ning lõike/graveerimise eristust. Mõõtmise ja taasavamise numbrilise poliitika iga piir kontrollitakse vahetult all- ja ülalpool läve; viga ei tohi peita ümardamisega. Tuvastatud ja käsitsi parandatud tulemuse päritolu säilib.
8. Sünteetilised regressioonid katavad teksti segiajamise auguga, nõrgad/katkenud jooned, mitu vaadet ja leheraami. Kasutaja päris näidis on kohalik vastuvõtukatse; selle algfail jääb muutmata. Senised CAD-puhastaja, mõõtkava, rollide, salvestuskausta ja imporditöötluse kontrollid peavad läbima.

## Edasine ülevaatus

See on lahenduse kavand, mitte valmis funktsiooni kirjeldus. Pärast kirjaliku kavandi kinnitamist koostatakse konkreetne teostus- ja kontrolliplaan. Koodi teostamist, maini liitmist ega uut testipaketti käesoleva kavandi loomine ei kinnita.
