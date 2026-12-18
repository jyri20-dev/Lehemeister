# Operaatori pinnalaotused – kuus skaneeritud PDF-i (analüüs 18.12.2026)

Ainult analüüs: repo faile ei muudetud. Detailide nimesid, numbreid, kliente ega mõõte siin ei ole, ainult materjal, paksus,
tööriistad, nurk, mahaarvamised ja arvud.

Meetod: mahaarvamine painde kohta = (välismõõtude summa − käsitsi kirjutatud PL) / painete arv. Sisemõõdud teisendati
välismõõtudeks (+t seina kohta; „coil plate“ lehtedel on B ja H sisemõõdud). PL, mis on märgitud ORIG/OG või võrdub joonise
CAD-laotusega, ei ole operaatori oma väärtus ja jäeti arvestusest välja. Programmi väärtus: Xpert 320 (või pingita) tee –
`xpert320.csv` rida, muidu BySofti tabel (täpne → lähim tööriist → interpoleerimine → valem `FormulaDeduction`).
Tööriistade raadiused: P02/P05 r1, P04 r1,5, P07 r3, P12-R10 r10; V06/V10(S) rd 0,5, V16 rd 2, V24 rd 3, V32 rd 4, V50 rd 5, V80 rd 10.

## Loetud lehed

Read-tööriist ei saanud PDF-e avada (pdftoppm puudub), seepärast võeti lehepildid PDF-ist välja (JPEG ja CCITT G4, ~2000 px)
ja loeti kõik lehed.

| Fail | Lehti | Loetud | PL + tööriistaga lehti (ligikaudu) | Märkus |
|---|---|---|---|---|
| Document_20261211_0001.pdf | 180 | 1–180 | ~95 | 1. partii (12.12) lehed |
| Document_20261214_0001.pdf | 118 | 1–118 | ~45 | 2. partii (15.12) lehed koos _0002-ga (158 lk) |
| Document_20261214_0002.pdf | 40 | 1–40 | ~13 | 2. partii |
| Document_20261215_0001.pdf | 82 | 1–82 | ~55 | uus |
| Document_20261215_0002.pdf | 95 | 1–95 | ~40 | uus |
| Document_20261216_0001.pdf | 72 | 1–72 | ~50 | uus |

Täiesti loetamatuid lehti ei olnud. Üksikud PL-id on üle kirjutatud või maha tõmmatud numbriga ja jäid välja (nt 1211 lk 116, 132,
138, 146, 149, 152, 175; 1215_0002 lk 1, 4–6, 21–25, 31–36, 57, 61). „PL=OG/ORIG“ lehed: 1211 lk 85–87, 94, 139; 1214 lk 75, 101;
1215_0001 lk 43–49.

## Kokkuvõte võtmete kaupa (90°)

n = eri detailid (peegel- ja sama lõikega detail on märgitud). Programm = mida Lehemeister praegu annab (Xpert 320).

| Materjal | t | V | Tempel | n | Mõõdetud (keskm.; hajuvus) | Programm (allikas) | Vahe | Hinnang |
|---|---|---|---|---|---|---|---|---|
| DC01/DX51D/S355MC | 1 | 10(S) | P05/P02 | 5 | 2,21 (2,20–2,21) | 2,21 (tabel) | 0 | klapib |
| DX51D+Z | 0,6 | 10 | P05 | 2 | 1,73 | 1,73 (xpert320 rida) | 0 | klapib (1. partii) |
| DX51D+Z | 0,7 | 10 | P05 | 4 (ühest seeriast, tööriist kirjas 1 lehel) | 1,85 (0) | 1,68 (valem) | +0,17 | uus rida (tingimuslik) |
| DX51D+Z | 0,8 | 10 või 6 (maha tõmmatud) | P05 | 3 | 1,97 (0) | 1,81 (valem, V10) | +0,16 | tööriist ebaselge – ei lisa |
| DC01/DX51D/S355MC | 2 | 10(S) | P05 | 12+ | 3,41 (0) | 3,41 (tabel) | 0 | klapib |
| DX51D | 2 | 16 | P05 | 1 | 3,82 | 3,82 | 0 | klapib |
| DC01 coil plate | 3 | 16 | P05 | 20+ profiili | 4,85 (0) | 4,85 (tabel) | 0 | klapib (PL = B + H + 1,15) |
| DX51D/DX54D/S350GD | 3 | 16 | P05 | 4 | 4,98 (0) | 4,98 (tabel) | 0 | klapib |
| S355 (J2/K2/MC) | 3 | 16 | P05 | 3 (2 × 4,85, 1 × 4,98) | 4,89 (4,85–4,98) | 5,33 (S355MC tabel) | −0,44 | uus rida |
| S355JR/MC | 3 | 10 | P07 | 4 | 5,76 (5,755–5,76) | 5,76 (xpert320 rida) | 0 | klapib |
| S355MC | 4 | 24 | P05 | 3 (2 ilma tööriistata) | 6,86 (0) | 6,86 | 0 | klapib |
| S355MC/COR-TEN | 5 | 32 | P07 | 5 | 9,06 (0) | 9,06 | 0 | klapib |
| S355MC | 5 | 32 | P04 | 3 | 9,02 (9,00–9,03) | 9,03 | 0 | klapib |
| S235/S355 | 5 | 24 | P07 | 2 | 8,50 | 8,50 (xpert320 rida) | 0 | klapib |
| COR-TEN (S355J2W) | 5 | 50 | P04 | 1 tööriistaga + 3 ilma | 9,58 (9,50–9,60) | 9,85 (S355MC tabel) | −0,27 | tööriist ainult 1 lehel; teine leht sama lõikega 6,50 (kahtlane) – ei lisa |
| S355 | 6 | 32 | P07 | 10+ | 10,21 (0) | 10,21 | 0 | klapib; 1216 ühes seerias 10,47 × 4 (2 lõiget) |
| S355 | 8 | 80 | P07 | 6 | 15,10 (0) | 15,10 | 0 | klapib |
| S355J2 | 8 | 50 | P07 | 2 | 14,77 (0) | 13,81 (S355MC tabel) | +0,96 | uus rida (= Xpert 150 pingi tabel) |
| S355MC/S235JR | 10 | 80 | P07 | 5 (sh peegel) | 18,07 × 4, 18,42 × 1 | **17,51 (xpert320 rida)**; BySoft 18,07 | +0,56 | xpert320 rida eemaldada |
| S355 | 10 | 50 | P07 | 2 | 17,44 (0) | 17,44 | 0 | klapib |
| 1.4301 | 1 | 6 | P02/P05 | 2 | 1,96 | 1,96 | 0 | klapib |
| 1.4301 | 1,5 | 6 | P05 | 9 | 2,955 (2,95–2,955) | 2,955 (xpert320 rida) | 0 | klapib |
| 1.4301 | 1,5 | 10 | P05 | 3 | 3,12 (0) | 3,12 (interpoleeritud t1↔t2) | 0 | klapib (Xpert 150 rida 2,81 – vt märkused) |
| 1.4301/316 | 2 | 10(S) | P05 | 6 | 3,93 (3,86–4,13) | 3,93 | 0 | klapib |
| 1.4301 | 2 | 16 | P05 | 1 | 4,08 | 4,08 | 0 | klapib |
| 1.4301 | 2 | 16 | P07 | 2 | 4,58 | 4,58 (xpert320 rida) | 0 | klapib |
| 1.4301 | 2 | 16 | P04 | 5 (+1 madala kindlusega) | 4,58 (4,58–4,585) | 4,08 (lähim tempel r1) | +0,50 | uus rida |
| 1.4301/316 | 3 | 16 | P05 | 14+ | 5,30 (0) | 5,30 | 0 | klapib |
| 316 | 3 | 16 | P07 | 1 | 5,73 | 5,73 (xpert320 rida) | 0 | klapib |
| 1.4301/316/Polarit | 4 | 24 | P05/P07 | 9 | 7,75 (0) | 7,75 | 0 | klapib |
| 1.4301 | 4 | 32 | P07 | 1 | 8,59 | 8,59 | 0 | klapib |
| 1.4301/1.4404 | 5 | 32 | P05/P02 | 8 | 9,28 (0) | 9,28 | 0 | klapib |
| 316 | 5 | 32 | P07 | 2 | 9,0 | 9,00 | 0 | klapib |
| 1.4404/1.4301/S355 | 5 | 32 | P12-R10 | 3 (1 = CAD) | 11,15 | 11,15 (xpert320 1.4401 rida) | 0 | klapib (S355MC-l 1 detail, programm 9,06) |
| 1.4301 | 6 | 32 | P07 | 2 | 9,61 / 9,40 (madal) | 11,17 (valem) | −1,6 | lõike alus ebakindel – ei lisa |
| 1.4404 | 6 | 50 | P12-R10 | 1 | 11,16 | 11,08 (lähim) | +0,08 | klapib |
| 1.4301 | 8 | 50 | P07 | 3 | 14,70–14,97 | 14,77 | ≤0,2 | klapib |
| 1.4404 | 8 | 50 | P07 | 1 | 15,35 | 15,35 (xpert320 rida) | 0 | klapib |
| 1.4301 | 8 | 50 | P12-R10 | 2 (sama lõige) | 15,9 (0) | 14,77 (lähim tempel r3) | +1,13 | ootab 3. detaili |
| 1.4301 | 10 | 80 | P07 | 1 (number ebaselge) + 1. partii 1 | 18,07 | 20,68 (valem); BySofti arhiiv 20,26 | −2,6 | ei lisa (vt BySoftDeductionRegression) |
| 1.4404 | 10 | 50 | P07 | 1 | 18,31 | – | – | 1 detail |
| AW5754 | 2 | 10(S) | P05 | 4 | 3,10 (0) | 3,36 (valem) | −0,26 | uus rida |
| AW5754 | 2 | 16 | P05 | 3 × 3,18; 2 × 3,75 (sama lõige) + ORIG-lehed | 3,18 / 3,75 | 3,75 (tabel) | −0,57 / 0 | vastuolu; 3,18 = Xpert 150 rida – ei lisa |
| AW5754 | 3 | 16 | P05 | 4 (2 ≈ CAD) | 5,03 (5,0–5,05) | 5,05 | 0 | klapib |
| AW5754 | 3 | 24 | P07 | 3 | 6,32 (0) | 5,41 (lähim tempel r1,5) | +0,91 | uus rida |
| AW5754 | 4 | 32 | P07 | 5 | 7,53 (0) | 7,75 (lähim tempel r1) | −0,22 | uus rida |
| AW5754 | 4 | 32 | P05 | 1 | 7,44 | 7,75 | −0,31 | 1 detail |
| AW5754 | 4 | 24 | P07 | 2 (lugemine keskmise/madala kindlusega) | 8,43 | 6,83 (lähim tempel r2) | +1,6 | ei lisa |
| AW5754/6082 | 6 | 32 | P07 | 2 + peegel | 12,3 (0) | 10,20 (valem) | +2,1 | uus rida (tingimuslik, sulam võib olla 6082) |
| AW (5754/5083) | 1,5 | 10(S) | P05 | 2 lehte | 2,30 | 2,76 (tabel) | −0,46 | = Xpert 150 rida 2,3 – ei lisa 320-le |
| AW5754 | 8 | 50-60 | P10-R20 | 1 | 19,25 | – | – | 1 detail |
| S355 | 12 | 80 | P12-R10 | 1 | 26,06 | 20,99 (lähim tempel r6) | +5,1 | 1 detail |
| S355MC | 10 | 80 | P12-R10 | 1 | 20,66 | 18,99 (lähim tempel r12) | +1,7 | 1 detail |

Xpert 150-ks märgitud lehed: DC01 t1 V10S 2,21; DX51D t1,5 V10 P05 2,81; 1.4301 t1 V6 P05 2,12; 1.4301 t1,5 V10 P05 3,12 (üks leht
võrdub CAD-iga); S355JR t2 V10 P02 4,115; S235JR t2 V24 P12-R06 5,38 – igaüks 1 detail.

## Märkused

1. **S355MC t10 V80 + P07 = 17,51 (xpert320.csv) on vale.** Uues failis 1215_0001 annavad 4 S355MC detaili (sh peegeldetail) 18,07
   (üks 18,42) ja 2. partii S235JR detail 18,07 = BySofti tabel. 1. partii kaks lehte, mis annavad 17,51, on joonisel 91,5° sisenurgaga
   (paine 88,5°, mitte 90°): 1,5° vähem painet vähendab mahaarvamist ~0,6 mm (dBD/dβ ≈ ri + (2 − k)·t ≈ 26 mm/rad), nii et ka need
   lehed sobivad 18,07-ga. Rida tuleks failist eemaldada (BySoft 18,07 jääb kehtima; failist eemaldatud rida kustutatakse ka
   salvestatud seadistusest).
2. Uutes failides klapib enamik võtmeid tabeli või olemasolevate mõõdetud ridadega täpselt (DC01/DX51D t1–t3, 1.4301 t1,5 V6
   2,955, t2 V10 3,93, t3 V16 5,30, t4 V24 7,75, t5 V32 9,28, S355 t5/t6 V32, t8 V80 15,1, t10 V50 17,44, S355MC t3 V10 P07 5,76,
   1.4401 t5 V32 P12-R10 11,15). Operaatorid kasutavad tihti sama numbrit kogu seeria kohta.
3. Alumiiniumil annavad operaatorid sageli terase väärtuse (AW t4 V32 P07 7,53 = DX51D/S235 rida; AW t3 V24 P07 6,32 = DC01 rp3 rida;
   AW t4 V32 P05 7,44 = S355MC rp1 rida). Need on töökojas töötanud PL-id, aga pole kindel, kas neid pingis mõõdeti või võeti terase
   tabelist. Seepärast on alumiiniumi read allpool tingimuslikud.
4. AW5754 t2 V16 P05: 3,18 (3 detaili) on sama mis Xpert 150 pingi tabelis, 3,75 (BySoft) tuleb ORIG/CAD lehtedelt ja ühelt
   sama lõikega detailipaarilt. Arvatavasti on 3,18 painutatud Xpert 150-l. Xpert 320 rida ei lisata. Sama kehtib AW t1,5 V10 2,30
   kohta.
5. 1.4301 t1,5 V10 P05 = 3,12 (BySofti interpoleeritud). Xpert 150 tabelis on 1.4301 jaoks 2,81 (mõõdetud 1.4401-st, 1.4301 „kuni
   seda eraldi ei mõõdeta“). Kaks 1. partii lehte on märgitud Xpert 150, mõlemal 3,12, aga üks võrdub CAD-iga. Xpert 150 rida
   ei muudetud: vaja on pingis mõõdetud 1.4301 detaili.
6. 1.4301 t10 V80 P07: operaatori 18,07 (nüüd 2 detaili, uues number ebaselge) ja BySofti arhiiv 20,26 on endiselt vastuolus. Lisamata,
   nagu 15.12 otsuses (`BySoftDeductionRegression`).
7. S355 t6 V32 P07: failis 1216 ühes seerias 10,47 × 4 (2 lõiget), mujal 10+ detaili 10,21. Tabelit ei muudeta.
8. COR-TEN t5 V50 P04: 9,60 (tööriist kirjas ainult ühel lehel), samal lõikel teises failis 6,50. Selgita operaatoriga.
9. Mitte-90° tulemusi (20°–100°) on palju, aga peaaegu kõik ühest detailist ja madala kindlusega. Ridu ei ettepandud
   (nt DC01 t2 V10 P05 25° ≈ 0,52 × 2; 304 t6 V50 P10-R20 65° 7,28 / 70° 8,64; S355MC t3 V16 P05 45° 1,61 × 2).

## Ettepanek xpert320.csv / xpert150_90.csv

xpert320.csv (veerud `materjal;t;V;matriitsi_r;templi_r;mahaarvamine;liik;bysoft;nurk`):

Eemaldada (1. punkt):
```
S355MC;10;80;10;3;17.51;mõõdetud;18.07;90
```

Lisada (≥ 2 eri detaili, vahe programmist > 0,15 mm või tabelirida puudub):
```
1.4301;2;16;2;1.5;4.58;mõõdetud;;90
S355MC;3;16;2;1;4.85;mõõdetud;5.33;90
S355MC;8;50;5;3;14.77;mõõdetud;13.81;90
AW5754;2;10;0.5;1;3.1;mõõdetud;;90
AW5754;3;24;3;3;6.32;mõõdetud;;90
AW5754;4;32;4;3;7.53;mõõdetud;;90
```
- 1.4301 t2 V16 P04 (r1,5): 5 detaili, kõik 4,58; programm kasutab lähimat templit r1 (4,08).
- S355 t3 V16 P05: 2 sõltumatut detaili 4,85 ja 1 detail 4,98 (Xpert 150 pingi rida 4,97); BySoft 5,33.
- S355 t8 V50 P07: 2 detaili 14,77 = Xpert 150 pingi tabel; BySofti täpne rida 13,81. Kui need detailid tehti Xpert 150-l, on
  rida juba olemas ja 320 rida pole vaja – kontrolli pinki.
- AW5754 t2 V10(S) P05: 4 detaili 3,10; BySoftis rida pole (valem 3,36). Matriitsi raadius 0,5 = V10S-30/V10-30.
- AW5754 t3 V24 P07 ja t4 V32 P07: 3 ja 5 detaili; BySoftis on ainult templi r1/r1,5 read. Tingimuslik (3. märkus).

Tingimuslikud (lisada ainult siis, kui operaator kinnitab tööriista või sulami):
```
DX51D;0.7;10;0.5;1;1.85;mõõdetud;;90
AW5754;6;32;4;3;12.3;mõõdetud;;90
```
- DX51D t0,7: 4 detaili ühest seeriast, tööriist (V10 + P05) on kirjas ainult ühel lehel. Rida sobib olemasolevate
  t0,6 1,73 → t1 2,21 vahele (+0,12 iga 0,1 mm kohta, t0,8 seerias 1,97).
- AW t6 V32 P07: 2 detaili + peegeldetail, materjal kirjas „AW6082/5754“. Kui sulam on 6082, ei kuulu see AW5754 alla.

xpert150_90.csv: muudatusi ei pakuta. Xpert 150-ks märgitud lehti on igal võtmel ainult 1. Olemasolevaid ridu toetavad:
AW5754 t2 V16 3,18, AW t1,5 V10 2,3, S355MC t3 V16 4,97 (4,98) ja S355MC t8 V50 14,77.
