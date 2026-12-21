# Detailide värvid ja nestingu järelotsing

- Detailidel on 15 eristatavat värvitooni. Nime järgi arvutatud püsiv värv on sama põhivaates, detailikaartidel ja lehtede eelvaadetes; see ei sõltu lehe detailide järjekorrast ega programmi taaskäivitusest.
- Kontuuride täide on tugevam, valiku kollane piirjoon jääb nähtavaks.
- Ühe lehemõõdu korral reserveeritakse suuremast otsinguajast 40% (kuni 45 sekundit) järelotsingule. Kogu töö ajalimiiti see ei pikenda.
- Järelotsing alustab pindala järgi sobivast hõredamate lehtede rühmast ning proovib vajadusel suuremat rühma, kuni 16 füüsilist lehte. Korduslehtede koopiad arvestatakse eraldi.
- Võrreldakse lubatud pööretega üldotsingut ja püstist varianti. Püstine variant ei lisa keelatud pöördeid ega peegeldusi.
- Pindala järgi võimatu ühe lehe säästmise katse jäetakse vahele. Pindala piisavus ei taga kontuuride tegelikku sobivust.
- Uus tulemus võetakse vastu ainult koguste ja geomeetria valideerimise ning parema skoori korral. Mitme lehemõõdu töö säilitab eraldi materjalipindala eesmärgi.

## Kontroll

- Programm ehitus edukalt.
- Kasutajaliidese sihitud kontroll: 150 läbitud, 0 ebaõnnestunud.
- Nestingu sisemised kontrollid koos uute regressioonidega: 36 läbitud, 0 ebaõnnestunud.
- Mitme lehemõõdu sihitud kontrollis läbisid kõik selle jaotise kontrollid. Laiemas jooksus leitud kõrvalmõju parandati, reserveerides uue järelotsingu ainult ühe lehemõõdu jaoks.
- Paneelide võrdlus: 14 × 520 mm + 9 × 640 mm paneelid, 3000 × 1500 mm lehed, vahe 5 mm, servavaru 10 mm. 90° ja 1° sammuga 23/23 detaili viiel lehel, viimase lehe kasutatud pikkus 1585 mm, umbes 6 sekundit. Ainult 0/180° lubamisel kuus lehte. Kõik tulemused valideeritud.
- Vananenud mälupiirangu testi 2 GB ootus viidi kooskõlla olemasoleva PerformanceSettings 4 GB alampiiriga; tegelikku mälupiirangu poliitikat ei muudetud.

## Päris töö võrdlus

Kasutaja näitas 100 detailiga tööd, mille automaatne tulemus oli 15 lehte ja käsitsi parandatud tulemus 14 lehte. Ekraanipildid näitavad püstiste paneelide ja viimase lehe koondamise võimalust. Selle konkreetse töö 14 lehe saavutamist pole veel automaatselt tõendatud: vaja on sama projekti .fsp-faili või algseid detaile koos koguste ja reeglitega.

## 50 detaili kiiruse siht

Kuni 50 füüsilise detailiga töö otsingule kehtib ühine 48 sekundi stopp, mis hõlmab kõiki materjalirühmi, korduskatseid ja mootori hilise tulemuse ootamist. Kaks sekundit jäetakse sulgemiseks ja lõppkontrolliks. Stopp säilitab kontrollitud tulemuse; lõpetamata tööl kuvatakse ajalimiidi põhjus, mitte kasutaja peatamine. Väga mahuka geomeetria lõppkontroll ja operatsioonisüsteemi viivitus võivad kogukestust pikendada; 50 sekundit ei tõenda suvalise geomeetria optimaalse lahenduse leidmist.

Kui lehtede pindala alampiir on juba saavutatud, jäetakse täiendav lehtede koondamise otsing vahele. Põhiotsing parandab endiselt viimase lehe jääki.

Päris mootoriga mõõdetud sellel arvutil:

- 25 × 520 mm + 25 × 640 mm suured paneelid: 50/50 detaili, 10 lehte, esimene kontrollitud paigutus 1,0 s, kokku 7,8 s.
- Kolmnurgad, L-detailid, aukudega plaadid ja rõngad, kokku 50 detaili, 1° samm: 50/50 detaili, üks leht, esimene kontrollitud paigutus 0,5 s, kokku 6,9 s.
- Mõlema töö kõik paigutused valideeritud.
- Kiiruse ja sisemiste reeglite sihitud kontroll: 39 läbitud, 0 ebaõnnestunud, sh rippuva mootori ajapiir ning parima paigutuse säilitamine.
- Kasutajaliidese sihitud kontroll: 150 läbitud, 0 ebaõnnestunud.
