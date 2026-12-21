# Calculaatori litsentsiteenus Synology DS920+ jaoks

Lihtsam paigaldus: DSM-i .spk pakett (praegu Calculaator-License-DS920-1.4.1.spk) ja selle juhend synology/PAIGALDUS.md. Pakett lisab DSM-i peamenüüsse ikooni „Calculaator litsents”, mis avab halduse DSM-i aknas (töötab ka QuickConnecti kaudu, reverse proxy't halduseks vaja ei ole; DSM-i administraator siseneb ilma meilikoodita), halduse „Ülevaate” (ühendatud arvutid, võtmed, taotlused) ning ehitab teenuse NAS-is lähtekoodist. Allolev compose-paigaldus on alternatiiv. Ära käivita mõlemat korraga samal pordil 5088.

Pakett ei sisalda SMTP-parooli ega privaatset võtmehoidlat. Kontrollkoodi saavad tellida ainult jyri.vahter@hotmail.com ja info@katevolu.ee. Koode saadab licens@portfoolio.eu, mail.portfoolio.eu:465 TLS-iga.

## 1. NAS-i ettevalmistus

Paigalda DSM Package Centerist Container Manager (vanemas DSM-is Docker). Kui Container Manager puudub, uuenda DSM toetatud versioonile. .NET-i, Pythonit ega meiliserverit NAS-i eraldi paigaldada pole vaja.

File Stationis loo näiteks /volume1/docker/calculaator-license. Laadi ZIP-i sisu sinna ja paki lahti. Selle kausta sees peavad olema compose.yaml, Dockerfile, publish, data ja secrets. Kui sinu andmemaht on volume2, vali sellel sobiv kaust.

Anna kausta juurdepääs ainult NAS-i administraatoritele. Ära jaga data ja secrets kaustu töötajatele ega avaliku lingiga.

## 2. Sisesta saladused NAS-is

Loo secrets/smtp_password.txt tavalise UTF-8 tekstifailina. Pane sinna ainult licens@portfoolio.eu konto SMTP-parool; ära lisa jutumärke. Näidisfaili ega parooli paketti lisatud ei ole.

Kopeeri oma olemasolev krüpteeritud issuer.keyvault fail data/issuer.keyvault nime alla. Varasema Windowsi generaatori hoidla asub:

%LOCALAPPDATA%\CalculaatorLicenseGenerator\issuer.keyvault

Ära loo olemasoleva programmi jaoks uut võtit: programm kontrollib litsentse senise avaliku võtmega. Võtmehoidla parool sisestatakse generaatoris pärast meilikoodi kinnitamist; serveri konfiguratsiooni seda ei salvestata.

Kui hoidlat veel pole, loe eraldi LITSENTSIDE_HALDAMINE.md ja loo väljaandjavõti enne lõppversiooni ehitamist. See pakett ei tekita ega vaheta automaatselt privaatvõtit.

## 3. Käivita projekt

Container Manager > Project > Create. Nimi: calculaator-license. Path: eelnev kaust. Source: olemasolev compose.yaml. Käivita ehitamine ja projekt. NAS peab saama alla laadida Microsofti .NET 8 käituspildi ning ühenduda mail.portfoolio.eu porti 465.

Teenuse sisemine aadress NAS-is on http://127.0.0.1:5088. Seda porti ei avata koduvõrku ega internetti. Konteineri automaatne taaskäivitamine on seadistatud.

## 4. HTTPS-ühendus

QuickConnect ID vahter on NAS-i haldamiseks. Selle põhjal ei teki selle konteineri API-le automaatselt avalikku aadressi.

Vali päriselt sinu hallatav domeen, näiteks litsents.portfoolio.eu, või DSM-i DDNS-aadress. Näide on soovitus, DNS-kirjet pole loodud.

DSM Control Panel > Login Portal > Advanced > Reverse Proxy > Create:

- Source: HTTPS, hostname sinu valitud teenuse domeen, port 443.
- Destination: HTTP, hostname 127.0.0.1, port 5088.
- Ära lisa teenusele DSM-i sisselogimislehte ega täiendavat ümbersuunamist.

Control Panel > Security > Certificate: hangi domeenile kehtiv sertifikaat ja määra see vastavale reverse proxy teenusele. Generaator ei aktsepteeri vigast ega omasigneeritud sertifikaati.

Kohalikus võrgus/VPN-is kasuta sama HTTPS-hostinime ja suuna DNS NAS-i kohalikule IP-le. Kui vajad ühendust internetist, seadista DNS ja ruuteris ainult selle HTTPS-ühenduse jaoks port 443 NAS-i. Ära ava konteineri porti 5088 ega DSM-i haldusporte teenuse jaoks. CGNAT-i korral kasuta VPN-i; QuickConnect ei asenda selle API ühendust.

## 5. Kontroll

Ava https://SINUTEENUSEAADRESS/health. Peab ilmuma service: Calculaator owner licensing ja vaultExists: true. Kui ilmub DSM-i leht, on reverse proxy hostinimi või siht vale.

Windowsi uuendatud generaatoris sisesta sama HTTPS-aadress. Vali üks kahest lubatud haldurimeilist, vajuta Saada kontrollkood, sisesta 8-kohaline kood ja kinnita. Seejärel sisesta võtmehoidla parool ning ava hoidla. Nüüd saab kasutajatele litsentse väljastada.

Meilikood kehtib 5 minutit, seda saab kasutada ühe korra ja lubatud on 5 vale katset. Seanss kestab 30 minutit. Uue koodi vahel on vähemalt minut; kokku saadetakse kuni 20 koodi UTC-päevas. Serveri taaskäivitus lõpetab seansid. SMTP-parool ja privaatvõti Windowsi generaatorisse ei kopeeritu.

## Tõrked ja varundus

- vaultExists false: kontrolli data/issuer.keyvault failinime ja köidet.
- Meili ei tule: kontrolli paroolifaili, väljuvat porti 465, rämpsposti ja konto saatmisõigust. Rakendus ei väljasta kontrollkoodi logides.
- Vale hoidlaparool: kasuta võtmehoidla parooli, mitte SMTP-konto parooli.
- Litsents ei sobi Calculaatorile: kontrolli, et põhiprogrammi avalik võti vastab samale hoidlale. Olemasolevat kontrollvõtit generaator teisega üle ei kirjuta.
- NAS-i seansid kaovad taaskäivitamisel: see on ootuspärane; telli uus kontrollkood.

Varunda data/issuer.keyvault ja hoia hoidla parooli eraldi. data/issued-audit.jsonl sisaldab väljastaja, saaja ja kehtivusaja ajalugu; ei sisalda litsentsivõtmeid ega koode. SMTP-parooli muudetakse ainult NAS-i secrets failis; seejärel taaskäivita projekt. Ära avalda neid kaustu varukoopia jagamislingiga.

Litsentsi saaja Calculaator töötab senise allkirja kontrolliga ka ilma NAS-i ühenduseta. See teenus haldab väljastamist, mitte juba väljastatud offline-litsentside tühistamist.

Synology juhendid:
https://www.synology.com/en-global/dsm/packages/ContainerManager
https://kb.synology.com/en-global/DSM/tutorial/Which_services_support_QuickConnect

## Ainult esmakordne uue võtme loomine

Kui olemasolevat issuer.keyvault faili kindlasti pole, ava NAS-i SSH-terminal ja mine projekti kausta. Pärast pildi ehitamist käivita:

docker compose run --rm -it license-server --initialize-vault

Sisesta uus vähemalt 12-märgiline hoidlaparool kaks korda; seda terminalis ei näidata. Olemasolevat hoidlat ei kirjutata üle. data kausta tekivad issuer.keyvault ja issuer-public-key.pem. Lisa avalik võti Calculaatori lähtekoodi src/Calculaator.Infrastructure/Licensing/issuer-public-key.pem ja ehita uus litsentsiga programm. Uus privaatvõti ei sobi varasema teise avaliku võtmega ehitatud programmile. Kui SSH lubasid selle toimingu jaoks ajutiselt, lülita see pärast välja.
