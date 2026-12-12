# Painutuse pingid ja paindetabelid

**Kontrolli** kontrollib valitud pingi ja tööriistade piire ning käivitab simulatsiooni, kui mudel on olemas. **Kontroll osaline** tähendab, et kõiki piire või kokkupõrget ei saanud kontrollida. Põhjus on kirjas pinnalaotuse all. Blokeeritud seadistusele leitud tööriistade puhul saad valida **Rakenda soovitatud paar**. Programm arvutab uue paari pinnalaotuse ja kontrolli tulemuse kohe uuesti.

Ava painutusaknas **Seaded → Painutuspingid ja paindetabelid…**. Vali nimekirjast tootja ja pink. **Pingi andmed** sisaldab jõupiiri ja tööpikkust. **Pingi paindetabelis** saab muuta, lisada ja eemaldada mahaarvamise ridu. Nurk on kõrvalekalle sirgest. Täisnurk sisestatakse 90°-na. Bystronicu pingil toob **Lisa BySofti lähteread** painutusaknas valitud materjali ja paksuse read pingi muudetavasse tabelisse, jättes olemasolevad read alles.

Pingi rida sobitatakse materjali, paksuse, V-ava, matriitsi ja templi raadiuse ning paindenurga järgi. Käsitsi muudetud rida saab kasutada järgmisest arvutusest. Sama detaili kinnitatud tulemus jääb eelistatuks. Xpert 150 algtabel tuleb pingi mõõteandmetest. Xpert 320 ja Xpert 150 kasutavad puuduva sobiva rea korral BySofti alusandmeid. Teise tootja pingil kuvatakse puuduva tabelirea korral arvutuslik hinnang.

**Lisa pink** loob eraldi profiili. Näiteks TRUMPF-i pingi puhul sisesta tootja, pingi kordumatu nimi ja selle pingi dokumentatsioonist pärit piirid. Olemasolevat nime kasutatakse kinnituste ja töökoja reeglite sidumiseks. Uue pingi kokkupõrkekontroll sõltub eraldi mudeli olemasolust. Tööriistade mõõdud tulevad programmi praegusest tööriistakogust.

Seaded salvestatakse andmekausta faili `painutus_pingid.json`. Enne iga uuendust tehakse eelmisest seisust kuupäevaga varukoopia alamkausta `varukoopiad`. Esimese salvestuse varukoopia sisaldab programmi algseadeid. **Ava varukoopia…** laadib versiooni aknasse ülevaatamiseks. **Salvesta** taastab selle andmebaasis ja varundab vahetult enne taastamist kehtinud seisu. Need on kohalikud töökoja andmed.

## Xpert 320 BySofti andmebaas

**Seaded → Impordi Xpert 320 BySofti kaust…** avab BySoftist eksporditud peakausta koos alamkaustadega. Kui andmed on pakitud, vali **Impordi Xpert 320 BySofti ZIP…**. Xpert 320 kasutab paketi paindetabeleid, tööriistade mõõte ja kontuure. Uue kausta või ZIP-i import varundab varasema lähtefaili alamkausta `varukoopiad`.

Paindetabeli parandamiseks vali painutusaknas materjal ja paksus. Ava pingi paindetabel, vali **Lisa BySofti lähteread**, muuda soovitud mahaarvamist ja salvesta. Vali **Seaded → Ekspordi Xpert 320 BySofti kausta…**, et luua valitud asukohta uus `Xpert320-eksport` kaust. ZIP-faili jaoks vali **Ekspordi Xpert 320 BySofti ZIP…**. Mõlemad väljundid säilitavad alamkaustad, failinimed ja BySofti failivormingu. Eksport rakendab käsitsi muudatused olemasolevatele tabeliridadele. Kui lisatud real lähtefailis vaste puudub, annab eksport sellest teada. Muudatusteta ekspordis säilivad failid baidi täpsusega.

3D-vaade arvutab iga painde siseraadiuse valitud tööriistade ja selle painde nurga järgi. Kui imporditud Xpert 320 tabelis leidub täpne vaste, tuletatakse raadius mahaarvamisest ja paindetsooni pikkusest. Muudel juhtudel kuvab programm V-ava ja templi põhjal arvutatud hinnangu. Välisraadius on siseraadius pluss lehe paksus. Mõlemad uuenevad tööriista või paksuse muutmisel. Esimese painde raadiused on tööriistade all. Iga painde raadiusi näeb painde valimisel või vaates **Mõõdud peal**. Üldise STEP-laotuse valitud painde juures kuvatakse STEP-mudeli raadiused ja tööriistaga arvutatud raadiused eraldi.

Programm loeb uuesti eksporditud faili. Füüsilise pingi importi tuleb eraldi kontrollida BySoftis või pingi juhtprogrammis.

## Operaatori mõõdetud pinnalaotused

Vali **Painutus → Seaded → Operaatori pinnalaotused → Ava CSV…** või **Kleebi CSV…**. Enne importi vali pink, materjal, paksus ning täpne matriits ja tempel. Eelvaade võrdleb operaatori PL-i programmi tabelarvutusega. Kui märkmetel on tööriista lühinimi (nt P05 või V16), kontrolli eelvaates, et valitud oleks sama tööriistavariant. Kui CSV-s puudub pingi nimi, kinnita eelvaates tegelikult kasutatud pink. Kinnitused salvestatakse ainult valitud seadistusele. Olemasolevast **kinnitatud.csv** failist tehakse enne täiendamist varukoopia. Sama faili uuesti importides topeltkirjeid ei teki.

CSV on UTF-8 ja veerueraldaja on semikoolon. Välismõõdud ja nurgad on järjestatud samast äärest alates ning eraldatud märgiga `|`. Nurgad on kõrvalekalded sirgest. Näiteks 135° sisenurk tähendab 45° painet. Positiivne on üles ja negatiivne alla. Karbi PL1 ja PL2 jaoks saab kasutada kahte rida, kummaski oma ristlõike mõõdud ning nurgad.

```csv
materjal;paksus;matriits;tempel;pink;valismoodud;nurgad_sirgest;pinnalaotus;markus
S355MC;3;V16;P05;Xpert 150;30|120|25;90|90;165,20;näidisrida
```

**Teravnurga mõõtmine (nurk sirgest üle 90°, sisenurk alla 90°).** Programm arvutab välismõõdu virtuaalse teravnurgani, nagu joonise profiil. Operaator ei saa teravnurgani mõõta. Ta mõõdab äärt kaare puutujani, mis on DIN 6935 tava. Seepärast loetakse operaatori CSV teravnurga välismõõdud **vaikimisi puutujani mõõdetuks**. Impordil teisendatakse need teravnurgani: mõlemale naaberäärele lisatakse (ri + t)(tan(β/2) − 1), painde kohta kokku 2(ri + t)(tan(β/2) − 1). Siin on β nurk sirgest ja ri programmi siseraadius selle seadistusega. Sama valemit kasutab BySofti regressioon (#33). Näiteks 135° paine 2 mm lehel, kui ri = 2,5, annab ääre kohta +6,4 mm ja painde kohta +12,7 mm. Teisendus on näha eelvaate märkuses ja `kinnitatud.csv` märkuse veerus. Kuni 90° painde mõõte ei muudeta.

Päise lõppu võib lisada kaks valikulist veergu, suvalises järjekorras:

- `teravnurga_moot`: `puutuja` (vaikimisi, kui veerg on tühi või puudub) või `teravnurk`. Kasuta `teravnurk`, kui mõõt on juba teravnurgani arvutatud, näiteks võetud jooniselt.
- `kuupaev`: mõõtmise kuupäev kujul `2026-12-06` või `06.12.2026`. Tühja välja korral kasutatakse impordi kuupäeva.

```csv
materjal;paksus;matriits;tempel;pink;valismoodud;nurgad_sirgest;pinnalaotus;markus;teravnurga_moot;kuupaev
S355MC;3;V16;P05;Xpert 150;60|70;135;118,4;terav paine;puutuja;2026-12-04
```

Nurk loetakse samaks, kui see erineb kuni 0,5°. Näiteks 135,4° detail kasutab 135° kinnituste mediaani, 136° detail mitte.

Sama mõõtude ja nurkadega detail kasutab kinnitatud PL-i mahaarvamist. Teise detaili puhul kasutatakse sama seadistuse ja nurga kinnituste mediaani. Selleks sobivad ühe paindega detailid ning detailid, mille kõik painded on sama nurga all. Eri nurkadega detaili ühest PL-ist saab kasutada kogu profiili mahaarvamist. Täpse nurgamõõtmise puudumisel saab programm hinnata teise nurga mahaarvamist 90° kinnituse põhjal. Käsitsi muudetud pingi paindetabeli rida jääb konkreetse detaili kinnituseta eelistatuks.

## PDF-joonise import

Ava **Painutus → Impordi joonis** ja vali PDF. Vali lehekülg ning sisesta PDF-i mõõtkava. Näiteks 1:2 joonise tegur on 2. Mitme vaatega lehel piiritle vajalik vaade eelvaates hiirega. Vaikimisi tuvastab programm suletud painutatud külgvaate või roheliste paindejoontega laotuse. Ebaselge või märgisteta vaate puhul vali vaate liik käsitsi.

- **Painutatud külgvaade** loeb vektorjooniselt painde sise- ja väliskaared, lehe paksuse, ääred ja nurgad. Programm oskab liita sama ringikaare osad ning taastada kaare lühikestest ühtlaselt pööravatest sirglõikudest. Sisesta detaili pikkus piki paindejoont. PDF-ist tuvastatud paine kuvatakse samas tabelis ja 3D-vaates nagu **Joonista** tööriistaga tehtud paine. Vali materjal ja tööriistad, vaata laotust ning salvesta DXF.
- **Olemasolev laotus** avab suletud kontuuri koos avade ja roheliste märgistusjoontega. Ristkülikulise laotuse ja toetatud karbi paindejooned saab avada ka muudetava 3D-detailina. Paindenurga algväärtus on 90° üles. Muul kujul säilitatakse PDF-i tasapinnaline kontuur.

Vektor-PDF annab mõõtkava ja kaarte jaoks täpseima tulemuse. Skaneeritud laotusest saadud kontuur on rasterpildi järgi ligikaudne. Kontrolli eelvaates mõõte enne lõikefaili salvestamist.

## Roheliste paindejoontega DXF

Vali **Painutus → Impordi joonis** ja ava DXF. Rohelised jooned ning jooned kihil **BEND** või **Bend Centerline (ISO)** tähistavad paindeid. Nelja servapaindega karp avaneb ka siis, kui lõikekontuuril on nurgavabastused ja avad või rohelised jooned lõpevad enne nurki. Kõik neli painet alustavad 90° üles. Muuda nurka tabeli veerus **Paine A** või **Paine B**. Uus DXF säilitab avad ja nurgavabastused.

### DXF-laotus koos PDF-paindejoonisega

Vali **Impordi joonis** aknas korraga üks DXF ja üks PDF. Nelja servapaindega karbil seob programm PDF-i rõhtsad ja püstised paindejooned DXF-i väliskontuuriga. Kummaski suunas vajab automaatne import kahte sama nurga ja raadiusega painet samas suunas. PDF-ist kasutatakse mõõtkava, lehe paksust, painutatud gabariite ning painde suunda, nurka ja siseraadiust. Materjalimargi puudumisel näitab aken, et valitud mark vajab kontrollimist.

Programm eelistab soovitud raadiusele lähedast tööriistapaari ning kontrollib mõlemas suunas pingi jõudu, tööpikkust, tööriistade nurgapiire ja ääre toetust. Valitud paari saab Seadistusest muuta. Paindetabeli mõõdud on PDF-i nimiraadiusega. Laotuse arvutus kompenseerib tööriista raadiuse erinevuse, et painutatud gabariit ja ääre sirge osa säiliksid. Nelja külje kokkupõrkekontroll vajab eraldi kinnitamist. **Algne DXF** võrdleb algset kontuuri uue laotusega. DXF-i ekspordis jäävad ringavad, kaared ja splainid alles ning paindejooned salvestatakse eraldi **BEND**-kihile.

## Painutuse ohutuskontroll

Punane **Painutus blokeeritud** tähendab, et valitud seadistus ületab teadaoleva
piiri või simulatsioon tuvastas kindla takistuse. Alumisel real näed põhjust
ja üksikasjadest ülejäänud leide. Punase olekuga saab lõike-DXF-i salvestada,
pingi programmi eksport on blokeeritud.

Kollane **Küsi operaatorilt üle** näitab, milline piir jäi kinnitamata. Seda
kuvatakse näiteks serva lähedal oleva painde, ebaselge tööriistavaru, oletusliku
kokkupõrke või puuduva mudeli korral. Karbi puhul vajavad tööriistasegmendid
ja nurgavabastused ka sobiva ristlõikejärjekorra korral ülevaatust.

Xpert 150 piirid on pingi andmetel 150 t ja 3100 mm. Xpert 320 piirid on
320 t ja 4100 mm. Seadetes või töökoja reegliga saab piire vähendada. Xpert 320
tööriistavaru võrreldakse töökoja loendiga. Xpert 150 kinnitamata
tööriistapikkused küsitakse üle paindepingil.
