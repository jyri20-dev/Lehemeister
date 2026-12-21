# Litsentsihaldus
Autor: Jüri Vahter. Volitatud haldurid: jyri.vahter@hotmail.com ja info@katevolu.ee.

Calculaator on loodud autori töökohas töötajate müügitöö lihtsustamiseks ja kalkuleerimisprotsessi kiirendamiseks. Kolmandate isikute kasutus ja programmi edastamine vajavad Jüri Vahteri eelnevat luba. Generaatorit, privaatvõtit, hoidlat ega paroole ei anta kolmandatele isikutele ilma autori loata. Kasutajale antakse tema litsentsifail või võti.

NAS-i teenus ja Windowsi generaatori ühendus on rakendatud. Allkirjastamine toimub NAS-is, generaatoris on ainult lühiajaline haldusseanss ja avalik võti. Koodi saavad tellida ainult kaks haldurit; litsentsi saaja meiliaadress on eraldi väli.

SMTP-parool ja olemasolev krüpteeritud issuer.keyvault tuleb seadistada NAS-is. Pakett ei sisalda neid. Paigaldusjuhend: tools/LicenseServer/PAIGALDUS_DS920.md.

Kontrollitud 16 testi: lubatud haldurid, kordussaatmise piirang, 5 vale katset, koodi ühekordsus ja aegumine, seansside aegumine ning väljalogimine, NAS-i allkirja ühilduvus Calculaatori kontrolliga. Mõlemad projektid ehituvad vigade ja hoiatusteta. Tegelikku SMTP saatmist, Dockeris käivitamist ja NAS-i HTTPS-ühendust pole selles arvutis kontrollitud; need kontrollitakse pärast paigaldamist.

Olemasolevat privaatset hoidlat ega programmi avalikku võtit ei muudetud. Juba väljastatud offline-litsentse see teenus kaugelt ei tühista.

## DSM-i paigalduspakett
Valmis on artifacts/Calculaator-License-DS920-1.1.0.spk. Juhend: tools/LicenseServer/synology/PAIGALDUS.md.
Pakett kasutab Synology Container Manageri docker-project workerit ega käivita DSM-is juurkasutaja paigaldusskripte.
Paigaldusaken küsib SMTP-parooli. Windowsi generaatoris on ühenduse kontroll, olemasoleva krüpteeritud hoidla import ja esimese hoidla loomine. Hoidla loomine/import vajab kinnitatud haldusseanssi ja ei kirjuta olemasolevat hoidlat üle.
Kontrollitud SPK struktuur, checksum, JSON, ikoonid ja käivitatavate skriptide õigused, shell-süntaks ning uuendamise/eemaldamise ajal andmete säilimine eraldatud testkaustas. HTTP kontroll kinnitas, et anonüümne klient ei saa hoidlat importida/luua/avada ega litsentsi väljastada.
DSM-i päris paigaldus, Container Manageri käivitus ja SMTP saatmine jäävad NAS-i paigaldusjärgseks kontrolliks.

## NAS-i veebihaldus, versioon 1.2
Kogu litsentsihaldus on nüüd teenuse brauserivaates. Windowsi generaatorit ei ole vaja: halduri meilikinnitus, hoidla avamine/import/loomine/varundus, käsitsi litsentsi väljastamine ja litsentsifaili allalaadimine töötavad NAS-i portaali kaudu.
Calculaatori litsentsivaates saab saata NAS-i taotluse ning pärast halduri kinnitust võtta võtme NAS-ist vastu. Taotluse vastusetunnus salvestatakse kasutaja Windowsi kontoga krüpteeritult. Programm kontrollib sama senise avaliku võtmega allkirja ja ei võta NAS-ist vastu uut usaldatud avalikku võtit.
NAS-is säilivad taotlused ja väljastatud litsentside failid. Ajalugu on ligipääsetav ainult kinnitatud haldurile. Taotluse vastus on ligipääsetav ainult selle salajase tunnusega.
Kaugelt juba aktiveeritud offline-litsentse ei tühistata; need kehtivad oma tähtajani. Haldur saab taotluse tagasi lükata või väljastada uue kehtivusajaga litsentsi.

Uus paigalduspakett: artifacts/Calculaator-License-DS920-1.2.0.spk.
Juhend: tools/LicenseServer/synology/PAIGALDUS.md.
Calculaatori uuendatud käivitatav versioon: src/Calculaator.App/bin/Release/net8.0-windows/Calculaator.exe.

Kontrollitud 26 teenuse testi, Calculaatori litsentside ühilduvus, paketi skriptide säilivus ning HTTP testid (veebiliides, CSP, päritolukontroll, anonüümsete haldustoimingute tõkestamine, taotluse saatmine ja salajane vastusetunnus). Brauseris katsetatud kohaliku eraldatud teenuse taotlust ja vastuse kontrolli. Testpilt: artifacts/NAS-veeb-taotlus-test.jpg.
NAS-i tegelik install, SMTP saatmine ja NAS-i päris HTTPS-sertifikaat ei ole sellest arvutist kontrollitud.

## NAS-i pakett 1.3.0: peamenüü ikoon ja „Mis on ühendatud”
Pakett: artifacts/Calculaator-License-DS920-1.3.0.spk (ehitab: python tools/LicenseServer/build_synology.py; artifacts/ ei ole gitis). Juhend: tools/LicenseServer/synology/PAIGALDUS.md.
DSM-i peamenüüsse tekib ikoon „Calculaator litsents”, mis avab halduse paigaldus- või uuendusaknas antud HTTPS-aadressil (muidu juhendi). Halduse esimene vaade on „Ülevaade”: ühendatud arvutid, väljastatud võtmed ja kehtivus, ootel taotlused, hoidla ja SMTP olek, teenuse versioon ja tööaeg.
Calculaator teatab NAS-ile käivitusel ja iga 6 tunni järel (POST /licenses/heartbeat): arvuti nimi, Windowsi kasutaja, versioon ja allkirjastatud litsents. NAS kontrollib allkirja avaliku võtmega ja arvuti seost; vale allkiri või teise arvuti litsents lükatakse tagasi. Nimekiri (GET /licenses/devices) on ainult kinnitatud haldurile.
Kui ehitusarvutis puudub eelnevalt avaldatud artifacts/NAS-LicenseServer/publish, teeb build_synology.py lähtekoodipaketi ja Container Manager ehitab teenuse NAS-is (dotnet/sdk:8.0 → dotnet/aspnet:8.0); publish-kausta olemasolul tehakse binaarpakett nagu varem.

## NAS-i pakett 1.4.0: haldus DSM-i sees ka QuickConnectiga
Pakett: artifacts/Calculaator-License-DS920-1.4.0.spk. Peamenüü ikoon „Calculaator litsents” on nüüd DSM-i rakenduseaken (ui/config tüüp "app", litsents.js), mille sees on halduse leht /webman/3rdparty/CalculaatorLicense/index.html. API käib läbi DSM-i veebiserveri vahendaja ui/api.cgi: DSM-i seanss + SynoToken (authenticate.cgi), administrators-grupp, kindel marsruutide loend, keha ≤ 32 KB, edastus http://127.0.0.1:5088. Meilikood ja võtmehoidla parool jäävad kohustuslikuks; teenuse HTTPS-päritolureegel brauserile ei muutunud.
Calculaatori arvutid (taotlus ja teated) vajavad endiselt teed NAS-i teenuseni: kohtvõrk, VPN või HTTPS-domeen (valikuline väli „Halduse HTTPS-domeen”). Kaugelt QuickConnecti kaudu saab litsentsi väljastada ja litsentsifaili kasutajale saata.

## NAS-i pakett 1.4.1: sisenemine DSM-i kontoga
Pakett: artifacts/Calculaator-License-DS920-1.4.1.spk. DSM-i aknas siseneb kinnitatud DSM-i administraator ilma meilikoodita: api.cgi küsib teenuse /owner/dsm-ilt tavalise 30-minutilise seansi juhusliku silla saladusega (var/secrets/dsm_bridge.txt, 600, ei lähe brauserisse ega paketti). Võtmehoidla parool jääb kohustuslikuks. Sisselogimise lehel on „Ühenduse kontroll” (DSM-i kasutaja, administraator, skripti kasutaja, saladuse loetavus, /health, POST-proov); kui DSM blokeerib POST-i, kasutatakse GET-tunnelit (kuni 6 KB). HTTPS-domeenil jääb meilikoodiga sisselogimine.
