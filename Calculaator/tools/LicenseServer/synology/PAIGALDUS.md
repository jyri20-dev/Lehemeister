# Calculaatori litsentsiteenuse DSM-pakett

Fail: Calculaator-License-DS920-1.4.1.spk

Pakett on ette valmistatud DS920+ x86-64 seadmele, DSM 7.2.1 või uuem ning Container Manager 1432 või uuem. See on autori käsitsi paigaldatav kolmanda osapoole pakett, mitte Synology allkirjastatud App Store'i rakendus.

## Uus versioonis 1.4.1 (Jüri 09.11): sisenemine DSM-i kontoga, ühenduse kontroll

- DSM-i aknas **ei küsita enam meilikoodi**: kinnitatud DSM-i administraator siseneb otse „Ülevaatesse”. Kui võtmehoidla on lukus, avaneb kohe selle parooli väli – võtmehoidla parool jääb privaatvõtme kaitseks kohustuslikuks.
- 1.4.0 viga „Päring ebaõnnestus (403)” nupul „Saada kontrollkood”: POST-päringu teekonda on tugevdatud (keha loetakse enne DSM-i kontrolli, authenticate.cgi käib GET-ina, SynoToken nii päises kui päringus, vastus alati HTTP 200 + tegelik olek päises). Kui DSM ikkagi blokeerib POST-i, kasutab leht automaatselt **GET-tunnelit** (kuni 6 KB; võtmehoidla impordiks kasuta HTTPS-domeeni või kohtvõrku).
- Sisselogimise lehel on DSM-i sees **„Ühenduse kontroll”**: DSM-i kasutaja, administraator jah/ei, mis kasutajana skript töötab, kas silla saladus on loetav, teenuse /health ja POST-proov. Kui midagi ebaõnnestub, näitab leht, kes vastas (paketi skript või DSM-i veebiserver, Server-päis ja lühike väljavõte).
- HTTPS-domeeni brauserivaates jääb meilikoodiga sisselogimine endiseks.

## Versioonis 1.4.0: haldus DSM-i sees, ka QuickConnectiga

- Ikoon **„Calculaator litsents”** DSM-i peamenüüs avab halduse **DSM-i enda aknas** (nagu Synology rakendused). See töötab ka siis, kui oled NAS-iga ühendatud **QuickConnecti** kaudu – võtmeid saab väljastada kus iganes oled. 1.3.0 teade „Sorry, this package cannot be accessed when connected via QuickConnect” kaob.
- Halduseks **ei ole enam vaja** reverse proxy'd ega eraldi HTTPS-domeeni.
- Ligipääs: ainult DSM-i **administraatorid** (DSM-i seanss + SynoToken kontrollitakse NAS-is). 1.4.0-s küsiti lisaks halduri **meilikoodi**; alates 1.4.1 piisab DSM-i administraatorist, **võtmehoidla parool** nagu varem.
- Paigaldus-/uuendusakna väli **„Halduse HTTPS-domeen”** on valikuline: seda on vaja ainult siis, kui Calculaatori arvutid peavad NAS-iga ühenduma väljastpoolt kohtvõrku (vt allpool).

Versioonis 1.3.0 lisandusid „Ülevaade” (ühendatud arvutid, väljastatud võtmed, taotlused, hoidla ja SMTP olek) ja teenuse ehitus NAS-is lähtekoodist (Container Manager laadib .NET 8 SDK pildi ja NuGeti paketid; esimene käivitus ja iga uuendus võtab mõne minuti ning vajab NAS-ile internetti).

## Paigaldamine

1. Logi DSM-i administraatorina sisse (ka QuickConnect vahter sobib).
2. Paigalda Package Centerist Synology Container Manager. Kui seda pole saadaval, kontrolli esmalt DSM-i versiooni.
3. Kui oled käivitanud varasema Calculaatori compose-paketi, peata selle projekt Container Manageris. Mõlemad kasutavad porti 5088; ära käivita korraga kahte teenust.
4. Package Center > Manual Install > vali .spk fail. Paigaldaja võib näidata kolmanda osapoole paketi hoiatust.
5. Sisesta paigaldusaknas licens@portfoolio.eu SMTP-parool. Parooli pole paketis ega lähtekoodis. Hoidla parool on teine parool.
6. „Halduse HTTPS-domeen” jäta tühjaks, kui Calculaatori arvutid on samas kohtvõrgus või VPN-is. Täida ainult siis, kui oled seadistanud reverse proxy (vt „Calculaatori arvutite ühendus”).
7. Luba pakett pärast paigaldamist käivitada. Container Manager loob projekti calculaator-license-spk ja ehitab pildi lähtekoodist: laadib alla Microsofti .NET 8 SDK ja käituspildi (mcr.microsoft.com) ning NuGeti paketid (MailKit). See võtab mõne minuti; Package Center näitab seni olekut „Käivitub”. Ehituse käiku ja võimalikke vigu näed Container Manager > Project > calculaator-license-spk.
8. Värskenda DSM-i lehte (F5). Peamenüüs on ikoon „Calculaator litsents”; see avab halduse DSM-i aknas.

Pakett loob automaatselt teenuse, andme- ja saladuste kaustad, taaskäivitamise seadistuse ning SMTP saatja ühenduse mail.portfoolio.eu:465 TLS-iga. Kohalik siht on http://127.0.0.1:5088.

## Uuendamine 1.4.0 / 1.3.0 (või 1.2.0) → 1.4.1

1. Package Center > Manual Install > vali Calculaator-License-DS920-1.4.1.spk. DSM tunneb paketi ära (sama pakett CalculaatorLicense) ja pakub uuendust. Seda saab teha ka QuickConnecti kaudu.
2. Uuendusaknas on väli „Halduse HTTPS-domeen” senise väärtusega. Jäta nii või tühjaks – tühi väli jätab senise alles.
3. Andmed (data/issuer.keyvault, väljastatud litsentsid, taotlused, ühendatud arvutid, auditilogi) ja SMTP-parool jäävad alles; neid ei küsita uuesti.
4. Oota mõni minut, kuni Container Manager ehitab uue pildi (calculaator-license-spk:1.4) ja pakett on olekus „Töötab”.
5. Värskenda DSM-i lehte (F5), et brauser laadiks uue peamenüü ikooni. Ava „Calculaator litsents” – haldus avaneb DSM-i aknas.
6. Haldus siseneb DSM-i kontoga otse; ava võtmehoidla parooliga. Kui sisenemine ei õnnestu, ava „Ühenduse kontroll” (sisselogimise lehel) ja saada selle read arendajale – seni saab sisse meilikoodiga.
7. Uuendus loob silla saladuse var/secrets/dsm_bridge.txt (olemasolevat ei vahetata) ja konteiner saab selle /config/secrets/dsm_bridge.txt kaudu.

## Haldus DSM-i sees (QuickConnect)

Ikoon avab DSM-i akna, mille sisu tuleb aadressilt /webman/3rdparty/CalculaatorLicense/ – sama päritolu kui DSM ise, seega töötab see kohtvõrgus, DSM-i HTTPS-aadressil ja QuickConnecti kaudu ühtemoodi.

- Halduse päringud lähevad DSM-i veebiserveris paketi vahendajale api.cgi. See lubab ainult sisse logitud DSM-i administraatoreid (DSM-i seanss ja SynoToken), ainult halduse toiminguid (kindel loend) ja kuni 32 KB päringuid ning edastab need NAS-i sees teenusele http://127.0.0.1:5088.
- 1.4.1: kontrollitud DSM-i administraatorile küsib api.cgi teenuselt tavalise 30-minutilise halduriseansi (silt „DSM: kasutaja”, logitakse data/owner-login-audit.jsonl). Selleks kasutab see juhuslikku silla saladust var/secrets/dsm_bridge.txt (64 hex, ainult paketi kasutajale loetav, 600), mis läheb ainult NAS-i sees teenuse /owner/dsm-ile – mitte brauserisse ega paketti. Teenus kontrollib saladust (mitte IP-d) ja piirab katsete arvu.
- Teenuse enda kaitse jääb: võtmehoidla parool (privaatvõtme avamiseks) ja 30-minutiline seanss. Meilikoodiga sisselogimine jääb varuvariandiks ja HTTPS-domeeni vaatesse.
- Kui DSM ei luba POST-päringut paketi skriptile, kasutab leht GET-tunnelit (api.cgi?p=…&m=POST&b=…, kuni 6 KB). Suurem päring (võtmehoidla import) tuleb siis teha HTTPS-domeeni või kohtvõrgu kaudu.
- Litsentsifaili, hoidla varukoopia ja avaliku võtme allalaadimine töötab ka DSM-i aknas.
- Teised DSM-i kasutajad ikooni ei näe (Control Panel > Application Privileges võimaldab muuta, kuid haldus nõuab ikkagi administraatorit).

## Calculaatori arvutite ühendus

QuickConnect on ainult halduseks DSM-is. Calculaatori programm (litsentsitaotlus „Taotle litsentsi NAS-ist” ja „Mis on ühendatud” teated) ühendub teenusega otse ning vajab NAS-ini teed:

- **kohtvõrk või VPN** koos HTTPS-domeeniga, mis suunab NAS-i kohalikule IP-le, või
- **HTTPS-domeen internetis** (reverse proxy, vt allpool).

Kui arvutitel teed ei ole, saab võtme ikkagi väljastada kaugelt: ava haldus QuickConnecti kaudu, väljasta litsents (Litsentsid > Väljasta uus litsents, arvuti tunnus kasutajalt), laadi litsentsifail alla ja saada see kasutajale. Kasutaja impordib faili Calculaatori litsentsivaates („Impordi litsentsifail”); litsents töötab ka ilma NAS-i ühenduseta.

HTTPS-domeeni (kui see on) näed halduses „Võtmehoidla ja seaded > Calculaatori ühendusaadress”. Selle muutmiseks: paigalda sama või uuem .spk uuesti ja muuda uuendusakna välja või SSH-ga `sudo sh -c 'echo https://litsents.firma.ee > /var/packages/CalculaatorLicense/var/admin_url.txt'`. Lubatud on ainult https://domeen või https://domeen:port.

## HTTPS-domeen (valikuline, Calculaatori arvutitele)

Paigaldaja ei muuda NAS-i sertifikaate, DNS-i ega ruuterit. Need peavad vastama sinu päris domeenile ja võrgu seadistusele.

DSM Control Panel > Login Portal > Advanced > Reverse Proxy:

- Source HTTPS, sinu valitud litsentsiteenuse domeen, port 443.
- Destination HTTP, hostname 127.0.0.1, port 5088.
- Reverse proxy peab säilitama algse Host-päise (teenuse domeeni). Kui veebitoimingud annavad 403, lisa Custom Header seadistusse Host väärtusega $host. Ära lülita veebipäringute päritolu kontrolli välja.

Määra sellele domeenile kehtiv sertifikaat Security > Certificate alt. Ära ava internetti porti 5088. Sama domeeni kaudu töötab ka halduse brauserivaade otse (https://domeen/), nagu 1.3.0-s.

## Kogu haldus brauseris

Ava DSM-i peamenüüst „Calculaator litsents” (või HTTPS-domeeni olemasolul https://domeen/). Windowsi litsentsigeneraatorit pole vaja.

1. DSM-i aknas sisened DSM-i kontoga automaatselt. HTTPS-domeenil vali halduri meiliaadress jyri.vahter@hotmail.com või info@katevolu.ee, telli meilikood ja kinnita see.
2. Ava Võtmehoidla ja seaded. Kui senine hoidla on olemas, impordi .keyvault fail koos selle parooliga. Windowsis asub senine fail tavaliselt %LOCALAPPDATA%\CalculaatorLicenseGenerator\issuer.keyvault. Import ei kirjuta NAS-is olevat hoidlat üle.
3. Ava hoidla parooliga. Nüüd saad Taotluste vaates kasutaja taotluse kinnitada või Litsentside vaates käsitsi võtme väljastada.
4. Litsentsifaili saab brauserist alla laadida. Väljastatud võtmed ja taotlused on NAS-is püsivalt meeles; võtmehoidla varukoopia ja avaliku kontrollvõtme saab alla laadida seadete vaates.
5. Väljalogimine lukustab privaatvõtme. Haldusseanss aegub 30 minutiga. Brauseri värskendamisel tuleb uuesti sisse logida (DSM-i aknas uuesti „Sisene DSM-i kontoga”, domeenil meilikoodiga).

Uue esimese hoidla saab luua veebihalduses ainult siis, kui senist hoidlat pole. Uue võtme avalik osa tuleb lisada src/Calculaator.Infrastructure/Licensing/issuer-public-key.pem faili ning Calculaator uuesti ehitada EHITA_LITSENTSIGA_WINDOWS.cmd abil. Olemasoleva programmi jaoks impordi senine hoidla.

## Ülevaade: mis on ühendatud

Pärast sisselogimist avaneb vaade „Ülevaade”:

- paanid: ühendatud arvutid (viimase 24 h jooksul), 30 päeva jooksul aeguvad ja aegunud litsentsid, võtmehoidla olek (puudub / lukus / avatud), meiliteenus (SMTP seadistatud või mitte), teenuse versioon ja tööaeg;
- **Ootel taotlused** – nupp viib taotluste vaatesse, kus saab kinnitada või tagasi lükata (kinnitamine vajab avatud hoidlat);
- **Mis on ühendatud** – arvuti nimi, Windowsi kasutaja, Calculaatori versioon, litsentsi meiliaadress ja kehtivus, viimati nähtud, olek „Võrgus” (teade viimase 24 h jooksul) või „Ammu nähtud”;
- **Väljastatud litsentsid ja võtmed** – omanik, arvuti tunnuse algus, väljastatud, kehtib kuni, olek (kehtib / aegub 30 päeva jooksul / aegunud) ja millal seda võtit kasutav arvuti viimati teatas.

Arvutid ilmuvad alles siis, kui neil töötab uuendatud Calculaator (selle muudatusega versioon), mille litsentsivaates on NAS-i HTTPS-aadress ja kehtiv litsents. Programm teatab käivitusel ja iga 6 tunni järel (taustal; võrguta või vale aadressi korral vaikib). Teade sisaldab arvuti nime, Windowsi kasutajanime, programmi versiooni ja arvuti allkirjastatud litsentsi; NAS kontrollib allkirja ja et litsents kuulub sellele arvutile. Andmed on failis data/devices.json (kuni 2000 arvutit).

## Calculaatori litsentsitaotlus

Uuendatud Calculaatoris ava Seaded > Litsents (ka prooviperioodi lõppedes kuvatavas litsentsiaknas):

1. Sisesta kasutaja meiliaadress ja NAS-i litsentsiteenuse HTTPS-aadress.
2. Vajuta Taotle litsentsi NAS-ist. Programm lisab selle arvuti tunnuse.
3. Haldur näeb NAS-i veebivaates taotlust ja kinnitab selle soovitud kehtivusajaga.
4. Vajuta programmis Kontrolli NAS-i vastust. Programm kontrollib litsentsi allkirja ning aktiveerib võtme.
5. Taotluse salajane vastusetunnus säilib Windowsis kasutajakontoga krüpteeritult ka programmi sulgemisel.

Programmi poolt usaldatud avalikku kontrollvõtit server automaatselt ei vaheta. Võõra võtmega allkirjastatud litsentsi programm vastu ei võta.

Soovi korral saab kasutaja taotluse saata ka portaali lehelt /request.html, sisestades programmist kopeeritud arvuti tunnuse. Seal hoia brauserileht vastuse saamiseni avatuna. Programmist tehtud taotlust kontrolli programmis.

Kehtiv väljastatud litsents töötab ka NAS-i ühenduseta. See versioon ei tühista juba väljastatud offline-litsentse kaugelt; uue kehtivusaja jaoks väljasta uus litsents.
## Halduse ja kontrolli info

Package Centerist saab teenuse peatada ja käivitada. Container Manageris näeb projekti ehituse tõrkeid. Teenuse /health endpoint näitab, kas hoidla ja SMTP-parool on olemas; see ei saada kontrollkirja.

Privaatne püsiv andmeasukoht:
/var/packages/CalculaatorLicense/var

Seal on secrets/dsm_bridge.txt (1.4.1 DSM-i silla saladus), data/owner-login-audit.jsonl (DSM-i sisenemised), data/issuer.keyvault, data/issuer-public-key.pem (avalik kontrollvõti), data/issued-audit.jsonl, data/issued (väljastatud litsentsid), data/requests (taotlused), data/devices.json (ühendatud arvutid), admin_url.txt (valikuline HTTPS-domeen Calculaatori arvutitele) ning secrets/smtp_password.txt. Paketi eemaldamine jätab selle püsiva andmehoidla alles, et uuesti paigaldamine ei kaotaks võtit. Varunda seda ainult privaatselt.

SMTP-parooli muutmisel muuda nimetatud faili NAS-i administraatorina ning taaskäivita teenus. Ära pane parooli käskude argumentidesse ega logidesse.

## Kontrollimise piir

SPK arhiivi ülesehitus, skriptid (bash ja POSIX sh), api.cgi (võlts-DSM-i autentimise ja testteenusega), ui/config, ikoonid, konfiguratsioon ja lähtekoodi kompileerumine on kontrollitud arvutis. Container Manageri päris ehitus NAS-is (NuGeti allalaadimine), DSM-i akna avanemine ja QuickConnecti kaudu töötamine kinnituvad DS920+ peal. Päris DSM-i installi, Container Manageri elutsüklit, sertifikaati ega SMTP saatmist ei saa kinnitada enne DS920+ peal proovimist.

Kui DSM keeldub paketist, saada veateate tekst ja DSM-i täpne versioon. Varasem ZIP/compose-paigaldus jääb alternatiiviks. Ära eemalda ega asenda NAS-i privaatset hoidlat tõrke parandamiseks.

Synology alusjuhendid:
https://help.synology.com/developer-guide/resource_acquisition/docker-project.html
https://help.synology.com/developer-guide/integrate_dsm/fhs.html
https://help.synology.com/developer-guide/integrate_dsm/desktopapp.html
https://help.synology.com/developer-guide/integrate_dsm/config.html
https://help.synology.com/developer-guide/integrate_dsm/web_authentication.html
https://help.synology.com/developer-guide/synology_package/wizard/WIZARD_UIFILES_v2.html

