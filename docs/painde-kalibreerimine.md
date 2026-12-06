# Pinnalaotuse kalibreerimine

## S355MC, 3 mm, Xpert 150

2026-12-02 andsid kaks Xpert 150 pingil kontrollitud U-profiili sama erinevuse. Mõlemal profiilil oli kaks 90° ülespainet, võrdsed otsaääred ja nendest pikem põhi. Kasutati matriitsi **V16-30 H105** ja templit **P05R-155**.

| Allikas | Mahaarvamine ühe painde kohta |
| --- | ---: |
| Bystronicu tabel | 5,33 mm |
| Pingis kinnitatud | 4,97 mm |

Mõlema proovi pinnalaotus oli tabelihinnangust 0,72 mm pikem. Seetõttu valib kalkulaator selle seadistuse ja profiili jaoks töökoja kinnitatud **4,97 mm** mahaarvamise. Aluseks on kaks sarnast töökojaproovi. Teiste nurkade, profiilide, tööriistade, paksuste, materjalide ja pinkide jaoks kehtib nende enda tabel või kinnitus.

Seadistus asub faili `DxfSorter.Core/Bending/Rules/painutus_reeglid.csv` reas `PL_U90_kinnitus`. Sobiv operaatorikinnitus kohalikus `kinnitatud.csv` failis on eelistatud. Protokollis on töökoja kinnitusel oma allikas, üksikasjades on näha ka Bystronicu tabeli järgi arvutatud pinnalaotus.

Karbi vaates arvutatakse PL1 ja PL2 eraldi ristlõigetena. Mõlema suuna mõõdud ja painded annavad koos 3D-vaate. Toetatud DXF-karbi mallis liiguvad nurgavabastused koos mõõtudega ja nende raadiused säilivad. Karbi tegelik painutusjärjekord vajab eraldi kontrolli.

## Xpert 150, 1,5 mm ja V10/P05

V10S-30 H155 puhul kasutab tabel lähima õlaraadiusega rida. DD11 1,5 mm töökojatulemust saab lisada kohaliku detailikinnitusena pärast materjali ja seadistuse võrdlemist. Xpert 150 jõupiir on 150 t. Töökoja reeglifailist saab kasutada konkreetse pingi tööpikkust. Kokkupõrgete kontroll vajab selle pingi mudelit.

## Xpert 320 simulatsiooni täpsustamine

Imporditud BySofti ZIP annab tala ja laua kontuurid ning tööriistade ühenduspunktid. Kaadris võib näha ka tagapiirde sõrme ja masinafaili järgi pakutavat X-asendit. Teljevahemikud on näha arvutuse üksikasjades. R-, Z- ja Y-telje tegelikud asendid ning tööjärjekord vajavad võrdlust BySoftis või pingil. Seetõttu on masinafailiga ristlõike kontroll märgitud osaliseks.

Sama materjali, paksuse, tööriistade raadiuste ja nurga positiivne `SpringBack` väärtus läheb simulatsiooni ülepainutuse arvutusse. Ülepainutuse allikas on näha simulatsiooni sammul ja paindeprotokollis. Puuduv või nullväärtus jätab simulatsioonis kasutusele 3° hinnangu koos tööriista nurgapiiriga. Pinnalaotus arvutatakse edasi `DeltaX` järgi.

Lühikese ääre toetuspiir arvestab V-ava, õlaraadiust ja nurka. Suure raadiuse sammude puhul võrreldakse laotusel määratud sammu vahet selle hinnanguga. Kui vahe on toetuspiirist väiksem, tuleb sammude plaan töökojas üle kontrollida.

## Kinnituste lahknevused tabelist

**Hoiatus joonestajale painde tulemuses.** Painde kontroll on joonestaja tööriist. Kui selle seadistuse (materjal, paksus, tööriistad, pink) 90° tabeliväärtus erineb kinnitatud mõõdust üle 0,3 mm painde kohta, näitab tulemus ühe hoiatuse. Tabeliväärtus võib olla Bystronicu tabel, pingi tabel või valem, kinnitatud mõõt on `kinnitatud.csv` kinnituste mediaan. Hoiatus on näiteks: „Selle seadistuse tabeliväärtus erineb kinnitatud mõõdust +0,36 mm painde kohta (Bystronicu tabel 5,33, kinnitatud 4,97, …)“. Hoiatuse lõpus on kirjas, kas arvutus kasutab kinnitatud mõõtu või millised painded kasutavad tabeliväärtust. Joonestaja teab siis, millist arvu mitte usaldada, näiteks BySofti tabeliga tehtud joonise PL-i. Mitme painde korral on hoiatus üks. See asendab varasema üldise hoiatuse „Kinnitus erineb tabelist“.

Lisaks on olemas koondaruanne kõigi kinnituste kohta:

Painde kontroll võrdleb iga `kinnitatud.csv` rida tabeli väärtusega. Tabeli väärtus arvutatakse sama seadistusega: materjal, paksus, tööriistad, pink ja nurgad, kuid ilma kinnitusteta. Kui vahe on üle **0,3 mm painde kohta**, on seadistus lahknevate nimekirjas. Ühe seadistuse kinnitused on koondatud ühele reale, kus on kinnituste arv, piiri ületavate arv, keskmine mõõdetud väärtus, tabeli väärtus, vahe (mõõdetud − tabel) ja tabeli allikas. Suurim lahknevus on eespool.

- Aknas: **Seaded → Kinnituste lahknevused tabelist…**. Seal saab nimekirja ka CSV-na salvestada.
- Konsoolis: `dotnet run --project DxfSorter.Checks -c Release -- --kinnituste-lahknevused [kinnitatud.csv] [aruanne.csv]`. Ilma failita loetakse `%LOCALAPPDATA%\DxfSorter\Painutus\kinnitatud.csv`.
- Kontrollide tavajooks trükib sama aruande selle arvuti kohta infona (`INFO:`). Aruanne kontrolli kukkuma ei pane.
- Pingi kinnitust võrreldakse selle pingi tabeliga. Xpert 150 kinnituse puhul on see pingi enda tabel, kui see seadistus seal olemas on.
