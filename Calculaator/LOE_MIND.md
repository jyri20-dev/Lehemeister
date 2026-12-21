| # | Küsimus | Miks | Kehtib kuni vastuseni |
|---|---|---|---|
| **L1** | **Automaatse mälupiiri alampiir 2 GB** (8 GB+ arvutis): kas sobib? Kui palju mälu Sinu arvutis on? | alampiir võib olla üle praegu vaba mälu (Windows vabastab mälu teistelt programmidelt); 1 GB alampiir oleks peatanud töid, mis varem töötasid (päris detailid 164–275 MB, päriselt pesitatavate aukudega sünteetiline töö 1,1–1,4 GB); väiksem mälu annab F2 tüüpi riski | alampiir 2 GB (8 GB+), veerand mälust väiksemas (512 MB … 2 GB); Seaded → Jõudlus lubab protsenti või kindlat mahtu |
| **L2** | **Gaasi laud / suurim leht:** TruTops V09 ütleb L3050 tööala 6000×2500, Calculate'i masinaandmed 6550×2550, nimi „5030” viitab 3000×1500-le; programmides kasutatud lehed 3000×1500 (975), 2500×1250 (907), 2000×1000, 2500×1500 ja 27 korda 2500×2000; LST-des `WorkingRange` puudub (8757 programmi). Mis on tegelik laud? | lõppkontroll H16/H23, lehtede hinnang | Gaas 3000×1500 |
| **L3** | **Fiiberi laud:** 3106×1582 (BySofti `MachineSize`) või nominaal 3000×1500? (Kõrvalküsimus: kas Discil on vaja 3100×1500 lehti – 110 programmi, `WorkingRange` 3000?) | lõppkontroll H16/H23 | Fiiber 3106×1582, Disc 3000×1500 |
| **L4** | **FIBER1 N2 1,5 mm (2025):** BySofti programmid kasutavad komplekti S0, tarnitud reeglistik ütleb S3 (komplekti kokkulangevus 34,5 %, 33 432 kontuuri; tsingitud 8,7 %, roostevaba 46,6 %; roostevaba 2022–2024 98–100 %; teistes FIBER1 N2 paksustes 98–100 %, 2,0 mm 89,5 %). Kas jagatud kaustas on uuem ByFiber_N2 reeglistik või PAR S3 on keelatud? | mõjutab ainult Fiibri PAR-allikat 1,5 mm N2 ridadel; need on praegu kalibreeritud (PAR neid ei kasuta) | reeglistik nagu on |
| **L5** | **Millist versiooni (2.7.16 või 2.7.15) Sa kasutasid, kui programm sulgus?** Ja mida ütleb Windowsi Sündmuste vaatur 01.10 kohta (Windowsi logid → Rakendus; „Application Error”, „.NET Runtime”, „Application Hang”; Calculaator.exe ja packingsolver_irregular.exe), kaust `%TEMP%\FinestSteelNest` (jääkkaustad) ja selle päeva `nesting_*.log`? | kinnitaks või lükkaks ümber mälukrahhi (ptk 1: reprodutseeritud ainult simulatsioonis) | kinnitamata; 2.7.17 jätab nüüd jälje |
| **L6** | **11 750 detaili:** kas eelistada 47 erinevat programmi × 10 (470 lehte) või 482 lehte väiksema lehepinnaga (4621,5 vs 4695 m², 1,6 % vähem)? | `Better` reegel võtab enne väiksema lehepinna, siis paigutuste arvu; võitja sõltub arvuti kiirusest | reegel nagu on |
| **L7** | **O2 → ByFiber_N2 tõlgendus** (`rule_o2_source: "n2"`): kas lasta pärast O2 konstantide ümbersobitust sisse lülitada? Sellega peaks uuendama `par_accuracy` ja `par_model_source` | komplekti kokkulangevus 94,2 → 96,8 %, aga O2 aja viga halveneb | välja lülitatud |
| **L8** | **Tõendikaust `nest_failed_<aeg>` sisaldab kliendi detailide kontuure.** Kas Sa tohid selle meile saata ja kas piisab viimasest jooksust? | kliendi andmed | saadad ainult siis, kui lubad |
| **L9** | **Lehesuuruste järjekord puuotsingus:** kas „suurim leht enne” peaks olema valitav (sünteetilisel tööl 14 % vähem lehepinda)? | lehepind | täidetakse Sinu valitud järjekorras |

**Sinult vaja (kokkuvõte):**
1. Masinad-lehel lauad sisestada (L2, L3 vastused, kui tead).
2. Oma töö (ptk 6 punkt 7) üle proovida; kui programm ikka sulgub, saata `app.log` ja `nest_failed_<aeg>` (ptk 3.3).
3. L5 – versioon ja Windowsi sündmuste logi 01.10 kohta.
4. L1 – kas 2 GB alampiir sobib ja kui palju mälu arvutis on.

Vastused.muudatused-
L1:Automaatse mälupiiri alampiir 4 GB Seadete all võiks olla võimalik muuta, näiteks kui arvutil on 125gb mälu siis on võimalik programmi kiiremaks saada suunata selle kasutusse 32gb või isegi 64gb mälu. nii  oleks võimalik Galkulatsioone kiirendada.Proovin ise selle algatuse teha aga vaata seadete all üle.
L2:Gaasi laud on ja jääb alati maksimaalselt 2500x6000 
L3: fiibri laud  võiks olla ka 1500x3000. see võiks vaikimisi olla ja suuremat fiibril ei tohi saada  teha mingi turva asi võiks olla, et kui oled pingiks valinud fiibri siis sa ei sa valida eraldi fiibti all lauaks 2000x6000 see annaks automatselt errori  ja veateate ning ütleks mis valesti on.
L4:kasuta saadud infot vajadusel vaata kodulehelt või otsi juurde mis oleks vastav meie pingile.
L5: panen alati kõige uuema versiooni  tegemis kausta   alati kasutan seda.kui olen seal muudatused teinud siis on ka seal  kõige uuem info kasuta alati seda kausta -
L6: kõige tähtsam et  suurte detailide arvutustega oleks võimalik teha võimalikult kiiresti paigutus ja materjali kasutamine oleks väga optimeeritud.
L7:Lõike parameetrid valib alati operaator, programm on meldud müügile abi nõu kui on roostevaba teras valib N2 kui alumiinium N2 mus o2 jne .
L8: kliendi andmed jne  kui koostada pdf siis saan alati valida mis ma soovin talle edastada, kuna mingi on firmale  salastatud siis kõike ei pea saama.
L9: jah alati võiks valida suurema lehe esmalt ja siis alles väiksema .

Palun vaata üle  Nestingu tegemise loogika  hetkel on läinud veidi halvemaks. vaata ka jooniste puhastamise osa võimalik kontrollida möötu ja et paneks detailid vajadusel ka möötkavase, kui seda ei suuda siis jäta võimalus operaatoril seda teha.
Kui võtta kõik failid Puhastamata joonised alt siis jookseb kokku ja  programm ei pane  neid möötkavasse ka see vaja üle vaadata. võiks tuua ka välja mööteviga või nii et saaks aru et midagi on valesti .