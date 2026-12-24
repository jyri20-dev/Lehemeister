# Varu-NAS

Alates versioonist **1.31.0** saab teine NAS hoida Lehemeistri kontode, õiguste, seansside ja ühise andmebaasi koopiat. Kui põhi-NAS ei vasta, küsib Windowsi programm varu-NAS-ilt, kas konto ja litsents kehtivad.

## Seadistamine

1. Põhi-NAS: **Haldus → Seaded → Varu-NAS → Loo võti**, kopeeri võti.
2. Kodu NAS: DSM → Paketikeskus → **Käsitsi paigaldamine**, vali sama `.spk` ja kleebi võti paigaldamise aknasse (alates 1.32.0). Sobib ka QuickConnecti kaudu. Kontot seal looma ei pea: kontod tulevad põhi-NAS-ist. Kui pakett on seal juba olemas, eemalda see enne; uuendamisel võtit ei küsita.
3. Varu-NAS peab olema väljast kättesaadav aadressil `https://…/lehemeister/` kehtiva sertifikaadiga (DSM: Juhtpaneel → Turvalisus → Sertifikaat, Let's Encrypt vajab domeeninime, nt `nimi.synology.me`; ruuteris suuna port 443). **QuickConnecti aadress ei sobi: see avab ainult DSM-i.** Paljas avalik IP-aadress ega `http://` ei sobi. VPN-i või kohtvõrgu aadressi korral võib olla ka `http://`.
4. Põhi-NAS, sama kaart: sisesta aadress (võti on juba väljal), vajuta **Ühenda**. Seis peab olema „Töötab“.
5. Iga arvuti programm saab varu aadressi järgmisel ühendusel põhi-NAS-iga.

## Kuidas see töötab

- Põhi-NAS saadab muudatused umbes iga 10 minuti järel, kui keegi programmi kasutab. Andmed on krüptitud ühise võtmega (AES-256-GCM).
- Ei saadeta: vestlused, vigade logi, kirjade parool, programmifailid ja üle 10 MB failid.
- Varu-NAS on ainult lugemiseks. Väljast vastab see ainult seansi kontrollile.
- Litsentsi 30 päeva pikendab varu-NAS ainult siis, kui küsitakse samalt avalikult aadressilt, kust põhi-NAS andmeid saadab (ettevõtte võrk). Mujalt kehtib viimane kinnitus.
- Kui põhi-NAS-is on äkki üle poole vähem andmeid, jätab varu-NAS oma koopia muutmata. **Saada kohe** kirjutab üle.
- Varu ajal on töö samasugune nagu ilma NAS-ita: vestlused ja andmebaasi vahetus ootavad põhi-NAS-i.

## Kui põhi-NAS on kadunud

Varu-NAS-is **Haldus → Seaded → Varu-NAS → Lülita varu välja**: siis töötab see põhi-NAS-ina. Arvutis pane selle aadress faili `%LOCALAPPDATA%\DxfSorter\nas-aadress.txt`.

Kontroll: `python DxfSorter.Checks/verify_nas_backup.py`.
