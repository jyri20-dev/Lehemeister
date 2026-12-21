# Calculaatori edasiste täiustuste nimekiri

Uuendatud 05.10.2026 pärast 2.7.26 muudatusi. Allpool on edasised ettepanekud, mitte juba valmis funktsioonid.

| Prioriteet | Täiustus | Tulemus ja kontrollimise viis |
|---|---|---|
| 1 — suur | Materjalide struktureeritud andmed | Eraldi väljad sulamile, seisundile, kilele, anodiseerimisele ja pinnatüübile. Nimetusest tuletamist jääb vähemaks; „pole anodeeritud” ei saa valesti liigituda. Migratsiooni käigus säilivad võtmed, hinnad ja päritolu. |
| 2 — suur | Masina sobivus materjali ja paksusega | Peale lehemõõdu kontrollida tegelikku masina tehnoloogia katvust, gaasi ja lubatud paksust. Puuduv reegel kuvatakse konkreetselt enne tootmisväljundit. Piirid kinnitada teie masinaandmetega. |
| 3 — suur | Päristöödel mõõdetav paigutuse kvaliteet | Koostada 10–20 tegeliku DXF-töö võrdluskomplekt: lehtede arv, materjalikulu, arvutusaeg, koguste säilimine ja geomeetria. Võrrelda ka viimase kahe lehe koos ümberarvutust. |
| 4 — suur | Paigutuse tagasivõtmine | Undo/Redo detaili liigutamisele, pööramisele, lisamisele ja eemaldamisele; vigane katse ei kaota varasemat head tulemust. Kontrollida vähemalt 20 järjestikust muudatust ja nende taastamist. |
| 5 — suur | Tootmisparameetrite kooskõlastamine | Kontrollida Fiibri tegelikku tootjat/mudelit ja TruTops/BySoft seoseid. Võrrelda hinnangut teie masina kinnitatud tööaegadega; kuvada tabelita hinnang selgelt. |
| 6 — keskmine | Paigutuse käsitsi parandamise abi | Kokkupõrke ja servavaru nähtav märgistus, klaviatuuriga sammliigutus ning juhitav lähimasse lubatud asendisse nihutamine. Iga muudatus peab läbima samad geomeetriakontrollid kui automaatne tulemus. |
| 7 — keskmine | Kasutatavate jääkide register | Salvestada tegelik jääkleht mõõtude, materjali, paksuse ja asukohaga ning kasutada seda järgmise töö sisendina. Jääk peab eristuma lihtsalt arvutatud vabast pindalast. |
| 8 — keskmine | Töö alustamise nähtav kontroll | Ühes kohas materjal → paksus → masin → kogused → paigutus. Näidata, milline kohustuslik valik puudub ja miks järgmine tegevus on keelatud. |
| 9 — keskmine | Ekraani ja DPI automaatne regressioon | Kontrollida WPF-vaateid eri aknalaiustel ja 100/125/150/200% skaleeringuga. Olulised nupud ei tohi jääda väljapoole ekraani; tabelid kerivad. Lisada mitme monitori vahel liigutamise kontroll. |
| 10 — keskmine | Arvutustulemuse põhjendus | Näidata lihtsas kokkuvõttes kasutatud laokirjet, masina nime, lõikeaja allikat, gaasi ja puuduvaid andmeid. Täpne tehniline logi avaneb eraldi. |
| 11 — keskmine | Materjalide otsing ja lemmikud | Otsing nime/sulami järgi ning teie sagedaste materjalide lemmikud. Filtri taastamine ei tohi peita kasutaja eest aktiivseid piiranguid. |
| 12 — väiksem | Kontrollitud uuenduspakett | Versiooni kuvamine, seadete/projektide varukoopia, uuenduseelne kontroll ja varasema versiooni juurde naasmise võimalus. Windowsi ehitus ja põhikontrollid peavad enne levitamist läbima. |

Soovitatud järgmine järjekord: kõigepealt 2.7.25 Windowsi ja kahe arvuti serveri vastuvõtukontroll, seejärel materjaliandmete korrastamine ja masina sobivusreeglid; nende järel päristööde kvaliteedivõrdlus ning Undo/Redo.

## Serveri järgmised täiustused

1. Kasutajarollide täpsustamine (nt hinnastaja/vaataja), enda parooli vahetamine ja auditeeritud administraatori taastamine. Administraatori/kasutaja rollid ning kontode haldus on 2.7.23-s lisatud.
2. Muudatuste ajalugu: kes, millal ja mida muutis; võrreldavad versioonid ja kontrollitud taastamine.
3. Projektide ning pakkumiste keskne hoidmine koos samaaegse muutmise ja õiguste reeglitega.
4. Serveri automaatne varundamine, taastamise kontroll ning sertifikaadi aegumise varajane teavitus.
5. Andmete muudatustest teavitamine juba avatud tööarvutites; poolelioleva muudatuse kaitse enne värskendust.
6. Mitme seotud dokumendi ühine tehing ja uuenduse tagasipööramine vea korral.

2.7.22 lähtekood sisaldab ühiseid kliente, baasandmeid ja ajaandmeid ning peaarvuti paigaldust. See ei tähenda veel keskseid projekte/pakkumisi ega eespool loetletud kasutajahalduse funktsioone.

## Brauseri ja litsentsi järgmised tööd

1. Windowsi ehitus, HTTPS-brauseri ja kahe arvuti integratsioonikatse ning päristööl võrreldud aeg/hind/paigutus samade üldseadetega.
2. Ühine projekti- ja pakkumiste andmemudel, projektide versioonid/samaaegne muutmine ning taastamine.
3. Brauseri masina-, materjali- ja tehnoloogiaseadete redaktorid koos õiguste ja auditeerimisega.
4. Aktiveerimisserver: litsentsi tühistamine, arvutivahetus, tugevam kellamanipulatsiooni kaitse, võrguta periood ja kohtade arv. Eraldi allkirjastatud võtmete generaator koos krüpteeritud privaatvõtme hoidmisega on 2.7.24 lähtekoodis lisatud.
5. Katseta 2.7.26 30-päevast proovi, aegumise lukku ja serveri administraatori taastamist reaalse väljaandja avaliku võtmega. Kohalik proov ei takista uue Windowsi konto loomist ega kõigi kaitstud salvestuste eemaldamist; selleks on vaja aktiveerimisserverit. Nõue kehtib nüüd kõigis ehitustes.
6. Windowsi koodi ja uuenduspakettide allkirjastamine ning sõltumatu turvakontroll enne levitamist.

## Jõudlus ja käivitus — järgmised katsed

1. Mõlema käivitusviisi ning sulgemise proov päris Windowsis, sealhulgas kitsas ekraan ja 125/150% DPI.
2. 0 režiimi, ressursiprofiili ning seadistatud koondpiiri kontroll Task Manageri committed mälu ja tööobjekti mõõtmistega, koos päris nestingumootoriga.
3. 10–20 päristöö mõõtmine samade ajapiiride/seadetega: esimene tulemus, lõppaeg, lehtede arv ja tipumälu. Kiiruse tõus tuleb mõõta.
4. Litsentsigeneraatori taastamine krüpteeritud varukoopiast ning varasema võtme kehtivuse kontroll pärast taastamist.

2.7.25 lisab hõredate lehtede ühise parandamise ja sama töö täieliku varasema tulemuse kaitse. Need vajavad ülal kirjeldatud päristööde kvaliteedivõrdlust; mõõdetud lehesäästu siin ei kinnitatud. Generaatori automaatne väljastus, avaliku võtme ühendamine ja .callicense fail lisatud; aktiveerimisserver ja kohtade arv jäävad tulevikku.
