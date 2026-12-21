# Lõikeaja kalibreerimine (STAR12 ja FIBER1, BySofti andmed)

Kalkulaatori lõikeaeg läheb Monitori, seega peab see vastama tegelikule masinaajale. Enne seda tööd oli
kalkulaatori aeg STAR12 programmidel mediaanis **4,4 korda** BySofti arvutatud ajast suurem (kontrollvalim
2025–2026, n = 4423). Kalibreeritud mudeli mediaanviga samal valimil on **7,9 %**, ±15 % sees on 72 % programmidest
(enne 3 %).

Tõeallikas on BySofti enda arvutatud `Cuttingtime` (`.ncp` päises), mitte masina logi. BySofti aeg ei sisalda lehe
vahetust ega töö seadistust.

## Mudel

Kiht = masin × materjaliperekond × gaas × paksus. Ühe detaili lõikeaeg:

```text
aeg_min = perimeeter_mm / v  +  läbistused × t_läbistus / 60  +  t_detail / 60
```

- `perimeeter` ja `läbistused` on kalkulaatori omad sisendid (kontuuride pikkus DXF-ist, üks läbistus kontuuri kohta);
- sisenemised, kerf, kiirkäik detailide vahel ja jäägi tükeldamine on koefitsientide sees (neid eraldi ei liideta);
- `t_detail` on lisaaeg paigutatud detaili kohta (kiirkäik, sisenemine);
- lehe kohta lisaaega (vabaliiget) pole: sobitatuna oli see 0–8 s lehe kohta (mediaan 0,4 s) ja kontrollvalimi
  mediaanviga muutus 7,9 % → 8,0 % (±15 % sees 72 % → 71 %); kontrolli `fit_cut_time.py --compare-intercept`;
- seadistusaeg (`machines.json` `setup_time`) ei ole enam lõikeaja sees; see on eraldi `SetupTimeMin` ja läheb ainult kulusse.

Sobitus: mittenegatiivne, suhtelise vea L1-norm (IRLS), vähemalt 30 programmi kihis. Paksuste vahel
interpoleeritakse lineaarselt (sekundit/mm, t_läbistus, t_detail). Teistel masinatel, kaardistamata materjalidel ja
kaugemal kui 1 mm kalibreeritud paksustest kasutab kalkulaator tehnoloogiareegleid (`technologies.json`) ja märgib
aja **kalibreerimata** (kollane kursiivis aeg tabelis, vihje, tööriistariba märge).

Kalibreeritud vahemiku servast kuni 1 mm väljas (`CutTimeModel.EdgeClampMm`) kasutatakse lähima kihi koefitsiente
(mitte ekstrapolatsiooni); aeg on siis samuti märgitud kalibreerimata. Reeglid on kalibreeritud kihtidest 3–5 korda
aeglasemad, seega ilma selleta hüppaks aeg servas (nt must teras 1,49 mm 0,234 min, 1,5 mm 0,071 min). BySofti
programmidel, mille paksusel oma kihti pole (n < 30), andis lähim kiht reeglitest palju väiksema vea:

| Programmid | n | lähim kiht MdAPE | reeglid MdAPE |
|---|---:|---:|---:|
| must teras N2 1 mm → kiht 1,5 mm | 16 | 27 % | 197 % |
| must teras O2 4 mm → kiht 5 mm | 12 | 13 % | 153 % |
| roostevaba N2 0,8 mm → kiht 1 mm | 13 | 17 % | 129 % |
| alumiinium N2 1 / 1,5 mm → kiht 2 mm | 3 / 4 | 24 / 42 % | 184 / 387 % |

2 mm kaugusel see enam ei kehti (must teras O2 3 mm → 5 mm: 26 %, reeglid 20 %). Kalibreeritud vahemikud STAR12-l:
must teras N2 1,5–15 mm ja O2 5–25 mm, roostevaba N2 1–30 mm, alumiinium N2 2–20 mm.

Gaas on otsingu osa: kalkulatsiooni lehel on valik „Gaas” (Automaatne, N2, O2); see salvestatakse projekti (`.fsp`,
vanas failis puudub = automaatne) ja „Uus projekt” alustab automaatsega. Automaatne = gaas, millega seda perekonda
**valitud masinal** sellel paksusel viimase 12 kuu jooksul enim lõigati (`n_recent`). Masinal, millel kalibreeringut
pole (24 kW TRUMPF, 8 kW Disc, 6 kW Fiber), jääb automaatne gaas tühjaks ja tehnoloogiareegel valitakse gaasist
sõltumata nagu enne gaasivalikut (STAR12 gaas ei kandu teistele masinatele). **Mustal terasel 8–15 mm muudab gaas aega
2–3 korda**: kuni 2025. aasta keskpaigani lõigati O2-ga, alates 2025. aasta teisest poolest valdavalt N2-ga.
Automaatne valik tabab viimase 12 kuu programmidest 87 % gaasi õigesti, mustal terasel 8–15 mm ainult 61 %.
Kui töö lõigatakse teise gaasiga, vali gaas käsitsi. Valitud gaas kehtib ainult perekonnale, mida selle gaasiga
lõigatakse (tabelis on selle gaasi kiht): nt O2 roostevabal või alumiiniumil jäetakse kõrvale (automaatne gaas,
märge vihjes). Tehnoloogiareegli valik arvestab teadaolevat gaasi.

## Materjalide kaardistus

BySofti `MaterialCode` → perekond (`bysoft_material_map` JSON-is):

| BySoft | Perekond | Märkus |
|---|---|---|
| DC01, DD11, RuukkiLaser250C, S235JR | must_teras | BySoft valib koodi paksuse järgi: DC01 ≤ 3 mm, DD11 4–12 mm, RuukkiLaser250C 15–25 mm |
| 1.4301 | roostevaba | ainus roostevaba kood andmetes |
| AW5754, AW5083, AW6082 | alumiinium | AW5083 ainult 25–30 mm |
| DX51D, DC01+ZE | tsingitud | liiga vähe andmeid, kalibreerimata |
| CuZn37, CuZn39 | messing | liiga vähe andmeid, kalibreerimata |
| OF-Cu | vask | liiga vähe andmeid, kalibreerimata |

Kalkulaatori materjal (grupp + mark) → perekond (`material_rules` JSON-is, esimene sobiv reegel võidab):

1. mitte-teras või ebaselge (kumm, POM, plastik, titaan, tsink, nikkel, pronks, Ramax) → kalibreerimata;
2. mark `AWxxxx` või „alumiinium” → alumiinium (ka siis, kui materjal on musta terase grupis);
3. mark `EN 1.4xxx`, `1.4xxx`, `AISI 3xx/4xx` või `253MA` → roostevaba (ka musta terase grupis);
4. `+Z`, `+ZE`, `+AZ`, `ZM`, `DX5xD`, `SxxxGD` → tsingitud; messing ja vask marki järgi;
5. ülejäänud musta terase grupp (S235, S355, Domex, Strenx, Hardox, …) → must_teras;
6. roostevaba grupis, kuid mark ei ole roostevaba (13CrMo4-5, 42CrMo, AISI 5140, vedruteras) → kalibreerimata;
7. alumiiniumi grupp → alumiinium.

`materials.json` (1153 materjali): must_teras 521, roostevaba 370, alumiinium 154, tsingitud 39, messing 25,
vask 20, kalibreerimata 24. Ebaselged juhud, mis jäävad kalibreerimata, on reegel 1 ja 6 ning „eri” grupi vedruteras.

## Täpsus kihtide kaupa

Kontroll: treening ≤ 2024, kontroll 2025–2026 („aastad”). Kui kihis polnud 2024. aastani piisavalt programme
(must teras N2 10–15 mm ja O2 5 mm lõigati peamiselt 2025–2026), on kasutatud ajalist 60/40 jaotust kihi sees.
„Enne” = kalkulaatori valem enne muudatust (tehnoloogiareeglid, ilma seadistuseta; seadistusega on suhe veel
suurem). „Pärast” = ainult treeningandmetel sobitatud mudel kontrollvalimil. Veerud v, t_läbistus ja t_detail on
tarnitud koefitsiendid, mis on sobitatud kõigil andmetel (2022-11 … 2026-09).

| Kiht | n | kontroll | n treen/kontr | enne MdAPE | enne ±15% | enne suhe | pärast MdAPE | pärast ±15% | v mm/min | t_läbistus s | t_detail s |
|---|---:|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| alumiinium N2 2 mm | 77 | aastad | 33/44 | 248 % | 0 % | 3.48 | 68.4 % | 7 % | 25082 | 0.48 | 0.25 |
| alumiinium N2 3 mm | 155 | aastad | 75/80 | 105 % | 4 % | 2.05 | 16.1 % | 41 % | 31397 | 0.56 | 0.45 |
| alumiinium N2 4 mm | 175 | aastad | 102/73 | 139 % | 8 % | 2.39 | 15.7 % | 49 % | 25425 | 0.65 | 0.00 |
| alumiinium N2 5 mm | 157 | aastad | 99/58 | 203 % | 7 % | 3.03 | 11.5 % | 52 % | 24010 | 0.55 | 0.96 |
| alumiinium N2 6 mm | 195 | aastad | 56/139 | 346 % | 0 % | 4.46 | 3.7 % | 98 % | 13924 | 0.63 | 0.51 |
| alumiinium N2 8 mm | 107 | aastad | 35/72 | 124 % | 0 % | 2.24 | 10.8 % | 79 % | 6507 | 0.68 | 0.27 |
| alumiinium N2 10 mm | 137 | aastad | 74/63 | 61 % | 3 % | 1.61 | 8.3 % | 81 % | 4572 | 0.98 | 0.00 |
| alumiinium N2 12 mm | 89 | aastad | 37/52 | 441 % | 0 % | 5.41 | 11.8 % | 77 % | 2878 | 1.21 | 1.64 |
| alumiinium N2 15 mm | 71 | aastad | 39/32 | 294 % | 0 % | 3.94 | 8.4 % | 78 % | 1947 | 2.46 | 0.00 |
| alumiinium N2 20 mm | 63 | aastad | 33/30 | 166 % | 0 % | 2.66 | 15.6 % | 33 % | 1317 | 3.97 | 2.11 |
| must_teras N2 1.5 mm | 41 | aastad | 24/17 | 303 % | 0 % | 4.03 | 15.2 % | 47 % | 30851 | 0.64 | 0.00 |
| must_teras N2 2 mm | 34 | 60/40 | 20/14 | 149 % | 0 % | 2.49 | 18.6 % | 36 % | 35762 | 0.59 | 1.11 |
| must_teras N2 3 mm | 589 | aastad | 288/301 | 122 % | 3 % | 2.22 | 16.4 % | 48 % | 21768 | 0.58 | 0.27 |
| must_teras N2 4 mm | 520 | aastad | 224/296 | 735 % | 0 % | 8.35 | 8.2 % | 75 % | 20520 | 0.61 | 0.35 |
| must_teras N2 5 mm | 521 | aastad | 200/321 | 740 % | 0 % | 8.40 | 8.3 % | 71 % | 15954 | 0.48 | 0.36 |
| must_teras N2 6 mm | 595 | aastad | 249/346 | 627 % | 0 % | 7.27 | 9.2 % | 78 % | 13324 | 0.61 | 0.09 |
| must_teras N2 8 mm | 207 | aastad | 28/179 | 404 % | 0 % | 5.04 | 7.1 % | 84 % | 8809 | 0.74 | 0.00 |
| must_teras N2 10 mm | 165 | 60/40 | 99/66 | 266 % | 0 % | 3.66 | 5.3 % | 79 % | 5781 | 0.86 | 0.15 |
| must_teras N2 12 mm | 84 | 60/40 | 50/34 | 178 % | 0 % | 2.78 | 4.2 % | 82 % | 4179 | 0.86 | 0.00 |
| must_teras N2 15 mm | 67 | 60/40 | 40/27 | 825 % | 0 % | 9.25 | 13.1 % | 70 % | 2176 | 2.10 | 0.00 |
| must_teras O2 5 mm | 53 | 60/40 | 31/22 | 133 % | 0 % | 2.33 | 0.7 % | 100 % | 3198 | 0.63 | 0.10 |
| must_teras O2 8 mm | 984 | aastad | 576/408 | 53 % | 1 % | 1.53 | 1.9 % | 90 % | 2455 | 1.90 | 0.04 |
| must_teras O2 10 mm | 780 | aastad | 529/251 | 26 % | 18 % | 1.26 | 3.9 % | 90 % | 2026 | 2.28 | 0.00 |
| must_teras O2 12 mm | 683 | aastad | 523/160 | 18 % | 36 % | 1.18 | 2.2 % | 90 % | 1779 | 2.45 | 0.00 |
| must_teras O2 15 mm | 810 | aastad | 681/129 | 432 % | 0 % | 5.32 | 3.7 % | 84 % | 1298 | 4.12 | 0.05 |
| must_teras O2 20 mm | 506 | aastad | 416/90 | 463 % | 0 % | 5.63 | 12.2 % | 53 % | 981 | 6.18 | 0.00 |
| must_teras O2 25 mm | 161 | aastad | 128/33 | 410 % | 0 % | 5.10 | 11.2 % | 67 % | 817 | 13.80 | 0.00 |
| roostevaba N2 1 mm | 69 | aastad | 30/39 | 87 % | 0 % | 1.87 | 8.1 % | 85 % | 26439 | 0.65 | 0.00 |
| roostevaba N2 1.5 mm | 47 | aastad | 22/25 | 92 % | 0 % | 1.92 | 25.9 % | 44 % | 21211 | 0.53 | 0.31 |
| roostevaba N2 2 mm | 140 | aastad | 67/73 | 445 % | 0 % | 5.45 | 41.0 % | 27 % | 34049 | 0.13 | 2.05 |
| roostevaba N2 3 mm | 408 | aastad | 130/278 | 259 % | 0 % | 3.59 | 18.0 % | 39 % | 20199 | 0.47 | 0.29 |
| roostevaba N2 4 mm | 172 | aastad | 105/67 | 698 % | 0 % | 7.98 | 8.6 % | 69 % | 22608 | 0.58 | 0.28 |
| roostevaba N2 5 mm | 370 | aastad | 144/226 | 599 % | 0 % | 6.99 | 7.3 % | 78 % | 16679 | 0.48 | 0.30 |
| roostevaba N2 6 mm | 209 | aastad | 92/117 | 542 % | 0 % | 6.42 | 7.8 % | 77 % | 15051 | 0.62 | 0.22 |
| roostevaba N2 8 mm | 246 | aastad | 112/134 | 292 % | 0 % | 3.92 | 6.1 % | 84 % | 8358 | 0.69 | 0.00 |
| roostevaba N2 10 mm | 234 | aastad | 126/108 | 1800 % | 0 % | 19.00 | 7.9 % | 87 % | 6252 | 0.77 | 0.00 |
| roostevaba N2 12 mm | 95 | aastad | 55/40 | 1884 % | 0 % | 19.84 | 8.6 % | 85 % | 4899 | 1.10 | 0.27 |
| roostevaba N2 15 mm | 152 | aastad | 92/60 | 1310 % | 0 % | 14.10 | 6.9 % | 82 % | 3126 | 1.60 | 0.00 |
| roostevaba N2 20 mm | 101 | aastad | 68/33 | 709 % | 0 % | 8.09 | 7.5 % | 82 % | 1900 | 2.81 | 0.28 |
| roostevaba N2 25 mm | 83 | aastad | 65/18 | 382 % | 0 % | 4.82 | 6.8 % | 67 % | 1076 | 6.62 | 0.00 |
| roostevaba N2 30 mm | 140 | aastad | 109/31 | 256 % | 0 % | 3.56 | 11.9 % | 61 % | 755 | 3.20 | 0.94 |
| **Kokku (aastapõhine kontroll)** | | | 4423 | 344 % | 3 % | 4.44 | 7.9 % | 72 % | | | |

Nõrgad kohad:

- õhuke leht (alumiinium 2–5 mm, roostevaba 1,5–3 mm, must teras 1,5–3 mm): aega määravad kiirendus ja väikesed
  detailid, mitte kontuuri pikkus; alumiinium 2 mm kontrollviga 68 % (BySofti aeg muutus 2025. aastal, sama
  pikkusega töö on nüüd kiirem). Neil paksustel on „kiirus” efektiivne suurus ja ei kahane paksusega monotoonselt;
- roostevaba N2 2 mm on halvasti määratud sobitus (t_läbistus 0,13 s, t_detail 2,05 s; naabritel umbes 0,5 s ja
  0,3 s): 200 mm ühe läbistusega detail on 2 mm-l ≈ 2,5 s, 1,5 mm-l ja 3 mm-l ≈ 1,4 s, seega paljude väikeste
  detailidega töö on seal üle hinnatud. Kiht, mille kontrollvalimi mediaanviga on üle 25 % (alumiinium 2 mm,
  roostevaba 1,5 ja 2 mm), on tabeli vihjes märgitud „madal täpsus”;
- must teras O2 5 mm 60/40 kontroll on peaaegu sama töö korduvad lehed (0,7 % on optimistlik);
- kalibreeritud real mõjuvad materjali `speed_factor` ja `pierce_factor` (praegu kõik 1,0), kuid mitte masina
  `pierce_time` ja kiirkäik ega tehnoloogiareegli kiirus ja läbistusaeg: nende muutmine mõjub ainult kalibreerimata
  ridadele (auditi sammud 4–5 ütlevad seda);
- tehnoloogiareeglitega (kalibreerimata): tsingitud, messing, vask; must teras alla 0,5 mm, O2 alla 4 mm ja üle 26 mm,
  valitud N2 üle 16 mm; alumiinium alla 1 mm ja üle 21 mm; roostevaba üle 31 mm; kõik teised masinad
  (24 kW TRUMPF, 8 kW Disc, 6 kW Fiber). Lähima kihiga (samuti kalibreerimata): kuni 1 mm vahemikust väljas.

## Uuesti kalibreerimine

Andmed on kliendiandmed ja ei lähe repo: väljavõtte CSV kirjuta repo-välisesse kausta.

```bash
python tools/cut_time_calibration/extract_ncp.py "<Andmed>/Paigutused (pingid)/STAR12" <väljas>/ncp_programs.csv
python tools/cut_time_calibration/fit_cut_time.py <väljas>/ncp_programs.csv \
    --config src/Calculaator.App/ConfigData \
    --out-json src/Calculaator.App/ConfigData/cut_time_calibration.json \
    --report-dir <väljas>/report
dotnet run -c Release --project tests/CutTime.Calibration
```

Vajalik: Python 3.11+, numpy, pandas, scipy. Väljavõte (~23 000 faili) võtab 10 protsessiga umbes 3 minutit.
Pärast ümberkalibreerimist uuenda `tests/CutTime.Calibration` kuldväärtused ja selle faili tabel
(`<väljas>/report/accuracy_by_stratum.md`).

`fit_cut_time.py` parameetrid (2.7.16):

| Parameeter | Tähendus |
|---|---|
| `--machine <id>` | kalkulaatori masina id (vaikimisi `star12`; FIBER1 = `fiiber`); kirjete `machine_id` ja „enne” valemi masin |
| `--sheet-time-s <s>` | lehe konstant, mis lahutatakse igast programmi `Cuttingtime`-ist üks kord lehe kohta (FIBER1 52 s); sobitus ja kontroll võrdlevad mudel + konstant täis-`Cuttingtime`'iga; kirjutab `sheet_time_s[masin]` |
| `--merge-into <json>` | olemasolev tabel: teiste masinate kirjed, päritolu, materjalireeglid ja muud võtmed jäävad; selle masina kirjed asendatakse (lõppu), kirjutatakse `provenance_by_machine[masin]` |
| `--exclude-files <csv>` `--exclude-machine <nimi>` | programmid (veerg `file`, valikuliselt veeru `machine` järgi), mis jäetakse sobitusest välja (nt Jüri valim) |
| `--holdout-json <tee>` | lisaks ainult treeningandmetel sobitatud kihid (valideerimise harnessile, mitte tarnimiseks) |

`extract_ncp.py` (2.7.16 parandus, S_star12_bysoft.md p 7): märkimine/graveerimine on komplekt **S2** (`MARK_TECH = 2`), S7 on kile
aurustamine / pinna puhastus (`VAPOR_TECH = 7`); kumbki ei lähe lõikekontuuri pikkusesse ega läbistustesse (uued veerud
`part_vapor_len`, `part_n_vapor`). Varem loeti S7 märkimiseks ja S2 lõikeks.

## FIBER1 (ByStar Fiber 3015, 6 kW, `fiiber`)

BySofti FIBER1 `Cuttingtime` sisaldab lehe kohta ≈ 52 s (laua vahetus 25 + serva otsing 18 + pea kalibreerimine 9 s), seega
sobitatakse mudel „kiht + 52 s lehe kohta” (B_star_fiiber_ajad.md §3c, mudel B). Kalibreeringu koefitsiendid on detaili aeg ilma
lehe konstandita; 52 s on masinaaja lehe tsükkel (`human_factor.json` `sheet_cycle_s`), mitte Monitori detailiaeg.

```bash
python tools/cut_time_calibration/extract_ncp.py "\\192.168.0.5\fiber1" <väljas>/fiber1_ncp_programs.csv --workers 12   # ainult lugemine
python tools/cut_time_calibration/fit_cut_time.py <väljas>/fiber1_ncp_programs.csv --machine fiiber --sheet-time-s 52 \
    --exclude-files <väljas>/B_star_fiiber.csv --exclude-machine FIBER1 \
    --config src/Calculaator.App/ConfigData \
    --merge-into src/Calculaator.App/ConfigData/cut_time_calibration.json \
    --out-json src/Calculaator.App/ConfigData/cut_time_calibration.json --report-dir <väljas>/report_fiber1
```

Tulemus (29.09.2026; korpus 28 162 .ncp, `Cuttingtime`'iga 5930, sobituses 5721; Jüri valimi 201 programmi sobitusest välja):
**28 kihti** (n ≥ 30), kontroll 2025–26 **MdAPE 5,1 %, ±15 % sees 83 %** (n = 3079, mediaansuhe 1,00); enne (tehnoloogiareeglid)
74,6 %. Koefitsiendid on samad mis analüüsi viiteteostusel `harness2\bysoft\fiber1_fit.py` (mudel B). Nõrgad kihid: alumiinium N2
6 mm (46 %, kaks režiimi), tsingitud N2 3 mm (10,9 %). Kalibreerimata (n < 30): must teras O2 (kokku 34 programmi), must teras
N2 ≥ 8 mm, alumiinium ≥ 8 mm, roostevaba ≥ 8 mm, messing, vask – neil kasutab kalkulaator BySofti PAR-mudelit (kui kohalik
PAR-vahemälu on olemas), muidu tehnoloogiareegleid.

| Kiht | n | kontroll | MdAPE | ±15% | v mm/min | t_läbistus s | t_detail s |
|---|---:|---|---:|---:|---:|---:|---:|
| alumiinium N2 1 mm | 70 | aastad | 5.8 % | 84 % | 19872 | 0.64 | 0.00 |
| alumiinium N2 1.5 mm | 41 | 60/40 | 8.4 % | 82 % | 15904 | 0.53 | 0.00 |
| alumiinium N2 2 mm | 347 | aastad | 3.2 % | 93 % | 10401 | 0.41 | 0.00 |
| alumiinium N2 3 mm | 199 | aastad | 5.5 % | 76 % | 5869 | 0.42 | 0.15 |
| alumiinium N2 4 mm | 242 | aastad | 3.2 % | 85 % | 4428 | 0.79 | 0.00 |
| alumiinium N2 5 mm | 179 | aastad | 1.3 % | 95 % | 7876 | 0.96 | 0.00 |
| alumiinium N2 6 mm | 210 | aastad | 46.0 % | 38 % | 6986 | 0.00 | 5.20 |
| must_teras N2 1 mm | 118 | aastad | 4.2 % | 86 % | 22026 | 0.32 | 0.18 |
| must_teras N2 1.5 mm | 134 | aastad | 4.7 % | 86 % | 22299 | 0.42 | 0.00 |
| must_teras N2 2 mm | 268 | aastad | 5.4 % | 83 % | 18690 | 0.41 | 0.24 |
| must_teras N2 3 mm | 279 | aastad | 4.0 % | 95 % | 11612 | 0.34 | 0.16 |
| must_teras N2 4 mm | 227 | aastad | 7.3 % | 77 % | 6686 | 0.37 | 0.00 |
| must_teras N2 5 mm | 104 | aastad | 2.4 % | 92 % | 5237 | 0.43 | 0.42 |
| must_teras N2 6 mm | 39 | 60/40 | 7.3 % | 88 % | 4357 | 1.43 | 0.45 |
| roostevaba N2 0.8 mm | 167 | aastad | 5.2 % | 92 % | 34440 | 0.54 | 0.20 |
| roostevaba N2 1 mm | 305 | aastad | 7.3 % | 74 % | 23422 | 0.37 | 0.43 |
| roostevaba N2 1.5 mm | 256 | aastad | 7.5 % | 84 % | 22906 | 0.41 | 0.33 |
| roostevaba N2 2 mm | 376 | aastad | 5.8 % | 83 % | 17912 | 0.38 | 0.09 |
| roostevaba N2 2.5 mm | 30 | 60/40 | 5.0 % | 92 % | 14048 | 0.25 | 0.33 |
| roostevaba N2 3 mm | 401 | aastad | 3.7 % | 94 % | 12378 | 0.28 | 0.19 |
| roostevaba N2 4 mm | 350 | aastad | 8.0 % | 75 % | 7103 | 0.37 | 0.00 |
| roostevaba N2 5 mm | 186 | aastad | 7.9 % | 84 % | 5362 | 0.47 | 0.00 |
| roostevaba N2 6 mm | 68 | aastad | 3.9 % | 100 % | 4272 | 0.76 | 0.52 |
| tsingitud N2 0.8 mm | 86 | aastad | 4.3 % | 87 % | 26718 | 0.54 | 0.18 |
| tsingitud N2 1 mm | 344 | aastad | 4.1 % | 79 % | 29108 | 0.46 | 0.35 |
| tsingitud N2 1.5 mm | 356 | aastad | 4.4 % | 88 % | 21277 | 0.41 | 0.00 |
| tsingitud N2 2 mm | 262 | aastad | 4.2 % | 81 % | 18819 | 0.40 | 0.06 |
| tsingitud N2 3 mm | 77 | aastad | 10.9 % | 63 % | 10476 | 0.33 | 0.25 |
| **Kokku (aastapõhine kontroll)** | 3079 | | **5.1 %** | **83 %** | | | |

STAR12 uus sobitus S2/S7 parandusega (sama korpus, `extract_ncp.py` 2.7.16) andis kontrollis **8,7 %** (±15 % sees 69 %) vs
praegune **7,9 %** (72 %): tingimus „ainult siis, kui kontroll-MdAPE ≤ 7,9 %” ei täitunud, STAR12 kirjed jäävad muutmata. Sama
tööriist annab vana väljavõttega STAR12 tabeli täpselt tagasi (kõik 41 kihti samad koefitsiendid, kontroll 7,94 %).

## BySofti PAR-mudel ja PAR-vahemälu

`cut_time_calibration.json` → `par_model.<masin>` (k_v, a_corner, a_start, c_pierce, c_contour, c_part) ja `par_accuracy[]` (kihi
kontrollvalimi MdAPE, n ≥ 10) on FinEsti andmetest sobitatud agregaadid. PAR-kiirused ise on Bystronicu omand ja on ainult
kohalikus failis `ConfigData\bysoft_par.json` (gitignore), mille teeb `tools\BySoftParCache` (ainult lugemine):

```bash
dotnet run -c Release --project tools\BySoftParCache -- --machine star12 --par "\\192.168.0.5\Data\Bystronic\BystronicData\BySoft7\Parameter\ByLaser_12000_Fiber\L605\SSC_V2\ByStarFiber6225_L605_12000_SSC2_20190913" --rules "\\192.168.0.5\Data\Bystronic\BystronicData\BySoft7\System\CuttingRuleSets" --out src\Calculaator.App\ConfigData\bysoft_par.json
dotnet run -c Release --project tools\BySoftParCache -- --machine fiiber --par "\\192.168.0.5\Data\Bystronic\BystronicData\BySoft7\Parameter\ByLaser_6000_Fiber\L300\BIMO2\ByStar_Fiber_3015" --rules "\\192.168.0.5\Data\Bystronic\BystronicData\BySoft7\System\CuttingRuleSets" --out src\Calculaator.App\ConfigData\bysoft_par.json
```

FIBER1 PAR-mudel sobitati uuesti fikseeritud lehe konstandiga 52 s (B §3b vaba konstant 54,4 s), et PAR ja kalibreering kasutaksid
sama lehe tsüklit: k_v 0,861, a_nurk 10,23 m/s², a_algus 1,782 m/s², c_torge 0,244 s, c_kontuur 0, c_detail 0,189 s; kontroll
2025–26 MdAPE 6,9 % (±15 % sees 87 %, n = 3234), Jüri valim 7,8 % (n = 125). STAR12 PAR-mudel: S_star12_bysoft.md §4.2 M2
(k_v 1, a 4,28, c_torge 0,18, c_kontuur 0,30, c_detail 0,57 s).
