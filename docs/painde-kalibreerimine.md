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
