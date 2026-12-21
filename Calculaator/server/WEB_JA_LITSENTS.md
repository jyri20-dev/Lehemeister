# Calculaator 2.7.26 — brauser, kasutajad ja litsentsi aktiveerimine

## Käivitamine Windowsis

1. Paki Calculaator.zip lahti, käivita EHITA_WINDOWS.cmd (.NET 8 SDK vajalik ehitamisel) ja seejärel valmis/Calculaator/Calculaator.exe.
2. Seaded → Server ja failid → Peaarvuti: sisesta arvutinimi (näiteks TOOTMINE-PC), port 5089, administraatori kasutajanimi ja vähemalt 10 märgiga parool. Paigalda server; taaskäivita arvutiprogramm. Juba olemasolevas serveris jäävad kasutajad alles ja nende paroole paigaldusega üle ei kirjutata.
3. Seaded → Kasutajad: lisa teistele oma kontod. „Administraator” haldab kasutajaid ja ühiseid seadeid. „Kasutaja” saab arvutada, nestida, eksportida ning klientide nimekirja kasutada/muuta. Viimast aktiivset administraatorit ei saa sulgeda ega tavakasutajaks muuta. Kontot ei kustutata: ligipääs suletakse märkeruuduga „Aktiivne”.
4. Käivitamisel saad kohe valida brauseri või arvutiprogrammi. Brauseri valik avab sisestatud/salvestatud serveriaadressi ja sulgeb töölaua käivitaja. Seaded → Ava brauseris avab samuti salvestatud serveri aadressi. Näide: https://TOOTMINE-PC:5089/. Peaarvuti peab töötama; teistele brauserikasutajatele pole arvutiprogrammi paigaldamine vajalik.
5. Töölauaprogrammi tööarvutis määra Server ja failid → Tööarvuti, sama serveri nimi/port, selle kasutaja konto ning peaarvuti sertifikaadi sõrmejälg. Ühendusparool salvestatakse Windowsi kasutajakonto krüpteeringuga.

## Brauseri sertifikaat

Paigaldus loob peaarvutile HTTPS-sertifikaadi ja usaldab seda selles arvutis. Tööarvutite brauserid ei usalda seda automaatselt. Peaarvutis ekspordi **Seaded → Server ja failid → Ekspordi brauseri sertifikaat**. Edasta avalik .cer tööarvutisse, kontrolli SHA-256 sõrmejälge peaarvuti kuvatud sõrmejälje vastu ning impordi sertifikaat Windowsi „Trusted Root Certification Authorities / Usaldatud juursertifitseerimiskeskused” hoidlasse. Serveri .pfx ja privaatvõtit ei jagata. Kasuta sertifikaadil olevat serveri arvutinime; IP-ga avamine võib anda nime mittevastavuse. Organisatsiooni IT saab kasutada oma usaldatud TLS-sertifikaati.

Sertifikaadi usaldamine on vajalik nii Edge'i kui ka Chrome'i brauserivaatele. HTTP üle võrgu ei ole parooliga töötamiseks lubatud. HTTP on kasutatav üksnes peaarvuti loopback-ühenduses. Paigaldus lubab serveri porti privaatses/domeeni kohalikus võrgus. Internetti avalikustamist see versioon ei seadista.

## Veebivariandi ulatus

Brauseris on materjalirühm → sulam/seisund → paksus, masin ja klient; ristkülikdetailid ning DXF-import millimeetrites; hind/lõikeaeg/inimfaktor; leheformaatide valik, nesting ja valitud detailide ümberarvutus; eelvaate lehed, sobitamine, suurendamine, hiirega liigutamine; DXF ja XLSX/Monitor eksport ning PDF brauseri printimise kaudu. Printimisel on hinnad, ajad ja kasulik jääk vaikimisi välja lülitatud.

Projekt salvestatakse kasutaja allalaadimisse `.calculaator.json` failina ja sisaldab sisendandmeid. See on veebiprojekti formaat `CalculaatorWeb/1`; olemasoleva arvutiversiooni projektide otseavamine ja pakkumiste ajalugu pole veebivaates veel toetatud. Serveri tööde tulemused/seansid on ajutised (kuni 8 tundi); serveri taaskäivitamisel kaovad. Töö tuleb ise projektifailina salvestada. Brauser ei saa töötada serverita/offline.

Masinaid, materjale, tehnoloogiaid ja ajaandmeid muudetakse praegu administraatori arvutiversioonis. Brauser loeb nende samu SQLite dokumente. Muudatuste järel värskenda baasandmed ja arvuta uuesti. Kohalikud üldseaded (sh ettevõtte nimi ja üldised hinnastamise eelistused) kopeeritakse peaarvutist serverisse paigaldamisel/uuendamisel; üheteistkümne ühise lõikeaja seade muutmine käib olemasoleva ühise API kaudu. Seetõttu tuleb võrreldavate tulemuste jaoks kontrollida mõlema vaate samu lähteandmeid ja üldseadeid.

Arvutamine käib peaarvutis sama C# PricingService, JobTime ja nestingumootoriga. Brauser ei muuda mootorit iseenesest kiiremaks. Võimas peaarvuti võib nõrgast tööarvutist kiirem olla; tegelik tulemus sõltub töö mahust, arvutist, järjekorrast ja võrgust. Aeganõudvad arvutused lähevad ühisesse järjekorda. Ühe seansi kohta saab korraga olla üks nestingutöö. Kogu töö paigutamata jäämisel tootmiseks DXF/XLSX/PDF eksporti ei lubata.

## Paroolid ja õigused

Serveri SQLite kasutajatabel hoiab soolatud PBKDF2-SHA256 parooliräsisid (uutel paroolidel 600 000 iteratsiooni), mitte paroole. Veebis on juhuslik HttpOnly/SameSite seansiküpsis, HTTPS-is Secure, kaheksatunnine eluiga ning kirjutamisel CSRF/Origin kontroll. Parooli, rolli või aktiivsuse muutmine tühistab selle kasutaja senised brauseriseansid. Ühiseid masina-/materjali-/tehnoloogia-/ajaandmeid ja keskset lõiketabelit võib muuta ainult administraator. API kontrollib õigusi ka siis, kui liidese nuppe käsitsi võltsitakse. Senised tehnilised API-võtmed säilivad ühilduvuseks; serveri kaustale pääsevad Windowsi administraatorid ja SYSTEM.

Brauseris ei salvestata parooli localStorage'i. Windowsi ühendusparool on DPAPI-ga kaitstud. Administraator peab hoidma serveri andmebaasi ja varukoopiaid turvaliselt; autentimine ei asenda varundamist. Õiguste ja sisselogimise päris võrgukontroll on enne kasutuselevõttu vajalik.

## Litsents — 30-päevane proov ja kehtiv võti

Omanikul on eraldi `Calculaator_Litsentsigeneraator.zip` pakett. Seal luuakse parooliga kaitstud väljaandja võtmehoidla ja väljastatakse meilipõhiseid või arvutiga seotud ECDSA P-256/SHA-256 litsentse. Täpne protsess on generaatori `LOE_MIND.md` failis. Kliendiprogrammi läheb ainult avalik kontrollvõti.

**Alates 2.7.26 kehtib 30-päevane proov kõigis ehitustes.** Serveri proov algab esimesel käivitamisel ja on ühine brauserikasutajatele. Pärast seda on tootmiseks vaja kehtivat allkirjastatud võtit. Avalik võti on paketis tühi: ühenda generaator selle Calculaator.sln-ga ning ehita EHITA_LITSENTSIGA_WINDOWS.cmd abil enne klientidele jagamist. Kontakt aegumisel: jyri.vahter@hotmail.com.

Arvutiversioonis Seaded → Litsents kuvab arvuti tunnuse ning salvestab meili ja võtme praeguse Windowsi kasutaja DPAPI kaitsega. Nõudvas ehituses tuleb kehtetu/puuduva võtme puhul aktiveerimisaken enne töölaua tootmisvaadet.

Serveri administraator logib brauseris sisse ning avab Seaded → Litsents. Sisesta litsentsi meiliaadress ja võti ning salvesta. Arvutiga seotud serverivõti peab olema väljastatud **peaarvuti tunnusele**, mis kuvatakse serveri litsentsiseadetes. Server salvestab aktiveerimise oma andmekausta LocalMachine DPAPI kaitsega, et SYSTEM-ina töötav teenus saaks seda lugeda; kausta ligipääs peab jääma administraatoritele ja SYSTEM-ile. Töölaua ja serveri salvestused on eraldi.

Pärast prooviperioodi ei luba server kehtiva võtmeta uut hinnastust, DXF-importi, nestingut ega tootmiseksporti. Sisselogimine, kasutajate/baasandmete haldus ja litsentsiseaded jäävad taastamiseks kättesaadavaks. Käimasolevat tööd saab peatada/katkestada; litsents kontrollitakse uuesti tootmiseks ekspordil. Piirang rakendub kõigis ehitustes pärast proovi aegumist.

Meilipõhist võtit saab kasutada ka teises arvutis sama meili/võtmega; see ei kontrolli postkasti omanikku ega kohtade arvu. Ühe arvuti piiramiseks vali generaatoris arvutiga sidumine. Litsentsi tühistamine, kellakaitse, kohtade arv ja arvutivahetuse kord vajavad aktiveerimisserverit. Enne levitamist jäävad vajalikuks päriskatsed, koodi allkirjastamine ja sõltumatu turvakontroll. Täielikku kopeerimiskindlust ei lubata.

## Mälu ja kiirus

Koondpiir 0 tähendab fikseeritud ülempiirita režiimi. Peaarvuti Seaded → Jõudlus → Kasuta arvuti ressursse lubab mootori eelarve kuni 90% RAM-ist, kõik loogilised tuumad ja normal prioriteedi. Uuenda/paigalda server peaarvuti muudetud üldseadetega; koondpiir rakendub järgmisel käivitusel. Senine 10 GB piir jääb vanas konfiguratsioonis alles kuni selle muutmiseni. Soovi korral saad jätkuvalt valida 1–256 GB fikseeritud piiri. Täpne selgitus ja kvaliteedivõrdlus on JOUDLUS_JA_MALUPIIR.md failis.

Generaatori .callicense faili saab serveri administraator litsentsiseadetes importida; see täidab meili/võtme väljad. Seejärel vajuta Salvesta, et server selle kontrolliks ja salvestaks. Kehtetus vormingus fail ei kirjuta vormi üle. Litsentsinõue kehtib pärast 30-päevase proovi aegumist ka tavalises ehituses.

## Kontrollid ja piirangud

Siinses keskkonnas kontrolliti JavaScripti süntaksit ning frontend-loogikat väikese DOM-testasendajaga (sisselogimise olek, kõik valitud sulami paksused, masina kohustuslikkus, CSRF päis, lehed/suurendamine, osalise töö ekspordikeeld, käimasoleva töö kaitse DXF-lohistamisel, vigase projekti avamine, tavakasutaja vaade). See ei ole päris brauseri renderdus ega serveri integratsioonitest.

C# failide süntaksipuu ja XAML/csproj XML-i ning sündmusekäsitlejate viited on üle vaadatud. Vana FinalCheckInputBuilder.cs `partial` muutuja annab kasutatud süntaksiparseris sama varasema vea; uus kood selle vea alla ei kuulu. Süntaksikontroll ei asenda kompileerimist.

**.NET SDK, Windows ja PowerShell pole siinses keskkonnas saadaval. EHITA_WINDOWS.cmd, KONTROLLI_WINDOWS.cmd ning päris WPF/brauseri/serveri proov tuleb Windowsis käivitada.** Lisatud .NET litsentsitest kontrollib kehtivat võtit, muudetud sisu, teist väljaandjat/arvutit, aegumist ja valet toodet. Laiendatud serveritest kontrollib rolle, administraatori kaitset, kasutaja sulgemist ning brauseriseanssi/CSRF-i. Need kaks käivitatavat testi pole siin käivitatud.

Proovi algus/viimane kellaaeg on serveri andmekaustas kahes LocalMachine DPAPI kaitstud failis. Kaust tuleb uuendamisel säilitada. Kellatagastus üle 5 minuti või rikutud andmed sulgevad proovi, kehtiv litsents võib endiselt programmi avada. Töölaua proov/salvestus on Windowsi kasutajakonto kohta eraldi. Kohalik kaitse ei asenda aktiveerimisserverit; täielik kustutamine või administraatori sekkumine ei ole täielikult takistatud.
