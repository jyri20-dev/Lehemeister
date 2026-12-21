# Ühine andmebaas — Calculaator 2.7.22

## Peaarvuti

1. Ehita täielik Windowsi pakett projekti juures oleva `EHITA_WINDOWS.cmd` abil. Käivita `valmis/Calculaator/Calculaator.exe`.
2. Kontrolli oma materjale, masinaid ja kliente enne serveri paigaldamist. Esmakordne paigaldus võtab nende algandmed peaarvuti ConfigData kaustast.
3. Ava **Seaded → Server ja failid**, vali **Peaarvuti**, sisesta oma arvuti nimi, port (vaikimisi 5089), kasutajanimi ja vähemalt 10 märgiga parool.
4. Vajuta **Paigalda / uuenda peaarvuti server**. Windows küsib administraatori kinnitust. Paigaldus loob ajastatud käivituse, HTTPS-sertifikaadi ning kohaliku alamvõrgu tulemüürireegli ettevõtte või privaatse võrgu jaoks.
5. Kopeeri kuvatud sertifikaadi SHA-256 sõrmejälg tööarvutisse. See ei ole parool. Taaskäivita Calculaator ja kontrolli ühendust.

Server asub vaikimisi `C:\ProgramData\FinestSteelCalculator\Server`; ühine SQLite andmebaas on `Data\shared.sqlite`. Peaarvuti peab olema sisse lülitatud ja võrguühendusega. Server käivitub Windowsi käivitumisel SYSTEM-konto all. Üks installitud konto/parool on praeguses versioonis ettevõtte ühine ühenduskonto; eraldi kasutajarolle ja auditit ei ole veel lisatud.

## Tööarvuti

Vali **Tööarvuti**, sisesta sama peaarvuti nimi või IP, port, kasutaja ja parool ning sertifikaadi sõrmejälg. Vajuta **Kontrolli ühendust**, seejärel **Salvesta ühendus** ja taaskäivita programm. Näide: nimi `TOOTMINE-PC`, port `5089` → `https://TOOTMINE-PC:5089/`. Sama töötab IP-aadressiga, kui see kuulub peaarvutile ja on tööarvutist kättesaadav.

Sõrmejälg kinnitab just paigaldamisel loodud serveri sertifikaati; seda ei hangita automaatselt tundmatult serverilt. Ettevõtte usaldatud HTTPS-sertifikaadiga serveri puhul võib sõrmejälje välja tühjaks jätta. Vana HTTPS-aadressi ja ühendusvõtmega seadistus on endiselt loetav, kuid uue ühise andmestiku jaoks tuleb ka server uuendada. HTTP on lubatud ainult peaarvuti sees localhost-ühendusena; parooli üle võrgu HTTP-ga ei saadeta.

## Mis on ühine

| Andmed | Asukoht ja käitumine |
|---|---|
| Kliendid | SQLite `clients`, versioonikontrolliga lugemine ja salvestamine |
| Masinad, materjalid ja tehnoloogiad | SQLite `configurations`, failikaupa versioonikontroll |
| Kalibreering, inimfaktor, BySofti PAR, TruTopsi reeglid ja LST tabel | Ühine andmestik, kohalik lugemiskoopia arvutuse jaoks |
| Lõikeaja allikate järjekord ja põhiseaded | Ühine `cut_time_settings.json` dokument; 11 võtme lubatud loend koodis |
| Imporditud lõikeparameetrite tabel | Serveri `cutting_parameters.json`; tööarvutis kirjutuskaitstud |
| Projektid, pakkumised, kasutajaliidese eelistused, jõudlus ja kohalikud kaustateed | Jäävad selle arvuti andmeteks |

Ühised dokumendid värskendatakse programmi käivitamisel või **Värskenda ühised andmed** nupuga. Muudatus ei ilmu teise juba avatud programmi automaatselt. Masinate, materjalihindade, tehnoloogiate, inimfaktori ning kalibreeringu salvestused saadetakse serverisse enne kohalikku salvestust. Kui teine kasutaja muutis sama dokumenti, server keeldub vana versiooni salvestamisest. Värskenda andmed ning korda muudatust. Dokumendid ei moodusta ühte mitme faili tehingut.

LST otseimport on serverirežiimis senise loogika järgi keelatud. LTT tabeli keskne uuendamine käib peaarvuti haldusskriptiga `Update-CuttingParameters.ps1`; see kasutab eraldi haldusvõtit. Kohalike seadete pakettide või varukoopiate import ei ole ühise andmebaasi taastamine: serverist värskendamine asendab kohaliku koopia serveri versiooniga. Ühise baasi varundamiseks peata server, kopeeri terve Data kaust ja käivita server uuesti; faili `shared.sqlite` kõrval võivad töötamise ajal olla ka WAL/SHM failid.

## Parool ja paigaldus

Klient salvestab parooli Windowsi kasutajaga seotud DPAPI krüptimisel, mitte lihttekstina. Server salvestab paroolist juhusliku soolaga PBKDF2-SHA256 tuletise (600 000 kordust). Paigaldus ei pane parooli käsureale. Serveri privaatsete failide juurdepääs antakse SYSTEM-ile ja administraatoritele. Paigaldatud sertifikaat kestab kolm aastat; sertifikaadi uuendamine ja nime vahetamine vajavad administraatori tegevust ning tööarvutite sõrmejälje uuendamist.

## Kontrollimine

`KONTROLLI_WINDOWS.cmd` ehitab serveri ja käivitab muu hulgas `tests/Server-Integration.ps1`. See kontrollib parooliga autentimist, keelatud päringuid, versioonikonflikte ja SQLite andmete säilimist serveri taaskäivituse järel. Test kasutab ajutist andmebaasi ja localhost HTTP-d ning ei puuduta päris serverit.

Siinses töökeskkonnas puuduvad .NET SDK, Windows ja PowerShell: serveri integratsioonitest, WPF-ehitus, UAC-paigaldus ja HTTPS-ühendus tuleb käivitada Windowsis. Paigaldusnupu edu tähendab, et paigaldusskript lõppes; serveri tegelikku kättesaadavust kinnitab **Kontrolli ühendust**.

## NAS-i server (Docker)

Sama serveri saab käivitada ka NAS-is (Synology DS920+, QNAP, TrueNAS SCALE, Unraid, Linux) Dockeri konteinerina pordil 5090. Seal on lisaks ühised tööd (`/api/v1/projects`, .fsp-failid jagatud kaustas) ja kõigi kasutajate pakkumised (`/api/v1/quotes`) serveri andmebaasis. Juhend: [deploy/server/PAIGALDUS_NAS.md](../deploy/server/PAIGALDUS_NAS.md).
