# Varu-NAS

Alates versioonist **1.31.0** saab teine NAS hoida Lehemeistri kontode, õiguste, seansside ja ühise andmebaasi koopiat. Kui põhi-NAS ei vasta, küsib Windowsi programm varu-NAS-ilt, kas konto ja litsents kehtivad.

## Seadistamine

Alates **1.33.0** on kodu NAS-i jaoks eraldi pakett **Lehemeister varuserver** (`lehemeister-varu`). Seda ehitab `Build-Varu.cmd`; tulemus on `artifacts\Varu-<versioon>\Lehemeister-varuserver-<versioon>.spk`. Varuserver kuulab HTTPS-porti **53492** (muu port: `Build-Varu.cmd -Port 50000`).

1. Töö NAS: paigalda `Build-Nas.cmd` tehtud pakett. Vali **Haldus → Seaded → Varu-NAS → Loo võti** ja kopeeri võti.
2. Kodu NAS: DSM → Paketikeskus → **Käsitsi paigaldamine** (sobib ka QuickConnecti kaudu). Vali varuserveri `.spk` ja kleebi võti paigaldamise aknasse. Kontot looma ei pea: kontod tulevad põhi-NAS-ist.
3. Kodu NAS: Juhtpaneel → Väline juurdepääs → DDNS: lisa Synology nimi (nt `nimi.synology.me`) ja lase sellele teha Let's Encrypt sertifikaat (vaikimisi sertifikaadiks). Kontrolli, et Turvalisus → Sertifikaat → Seaded all on varuserveril see sertifikaat. Kui DSM-i tulemüür on sees, luba port 53492.
4. Kodu ruuter: suuna TCP-port 53492 kodu NAS-i kohtvõrgu aadressi samale pordile. Muid porte Lehemeistri jaoks avada ei ole vaja.
5. Töö NAS, sama kaart: sisesta `https://nimi.synology.me:53492/` ja vajuta **Ühenda**. Seis peab olema „Töötab“. Paljas avalik IP-aadress, `http://` ega QuickConnecti aadress ei sobi.
6. Iga arvuti programm saab varu aadressi järgmisel ühendusel põhi-NAS-iga.

## Kuidas see töötab

- Põhi-NAS saadab muudatused umbes iga 10 minuti järel, kui keegi programmi kasutab. Andmed on krüptitud ühise võtmega (AES-256-GCM).
- Ei saadeta: vestlused, vigade logi, kirjade parool ja üle 10 MB andmefailid.
- `Lehemeister.exe` saadetakse osadena ja läheb varus kasutusse alles siis, kui kontrollsumma klapib. Nii saab programmi alla laadida ka aadressilt `https://nimi.synology.me:53492/`, ilma paroolita.
- Varu-NAS on ainult lugemiseks. Väljast vastab see ainult seansi kontrollile ja programmi allalaadimisele (selle saab keelata: Haldus → Seaded → Ligipääs).
- Litsentsi 30 päeva pikendab varu-NAS ainult siis, kui küsitakse samalt avalikult aadressilt, kust põhi-NAS andmeid saadab (ettevõtte võrk). Mujalt kehtib viimane kinnitus.
- Kui põhi-NAS-is on äkki üle poole vähem andmeid, jätab varu-NAS oma koopia muutmata. **Saada kohe** kirjutab üle.
- Varu ajal on töö samasugune nagu ilma NAS-ita: vestlused ja andmebaasi vahetus ootavad põhi-NAS-i.

## Kui põhi-NAS on kadunud

Varu-NAS-is **Haldus → Seaded → Varu-NAS → Lülita varu välja**: siis töötab see põhi-NAS-ina. Arvutis pane selle aadress faili `%LOCALAPPDATA%\DxfSorter\nas-aadress.txt`.

Kontroll: `python DxfSorter.Checks/verify_nas_backup.py`.
