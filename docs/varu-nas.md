# Varu-NAS

Alates versioonist **1.31.0** saab teine NAS hoida Lehemeistri kontode, õiguste, seansside ja ühise andmebaasi koopiat. Kui põhi-NAS ei vasta, küsib Windowsi programm varu-NAS-ilt, kas konto ja litsents kehtivad.

## Seadistamine

Alates **1.33.0** on kodu NAS-i jaoks eraldi pakett **Lehemeister varuserver** (`lehemeister-varu`). Seda ehitab `Build-KODU-NAS.cmd`; tulemus on `artifacts\Varu-<versioon>\Lehemeister-varuserver-<versioon>.spk`. Varuserver kuulab HTTPS-porti **53492** (muu port: `Build-KODU-NAS.cmd -Port 50000`).

1. Töö NAS: paigalda `Build-TOO-NAS.cmd` tehtud pakett. Vali **Haldus → Seaded → Varu-NAS → Loo võti** ja kopeeri võti.
2. Kodu NAS: DSM → Paketikeskus → **Käsitsi paigaldamine** (sobib ka QuickConnecti kaudu). Vali varuserveri `.spk` ja kleebi võti paigaldamise aknasse. Kontot looma ei pea: kontod tulevad põhi-NAS-ist.
3. Kodu ruuter: suuna TCP-port 53492 kodu NAS-i kohtvõrgu aadressi samale pordile. Kui DSM-i tulemüür on sees, luba port ka seal.
4. Töö NAS, sama kaart: sisesta kodu aadress ja vajuta **Ühenda**. Seis peab olema „Töötab“. Sobib staatiline IP (`https://80.0.0.1:53492/`) või nimi (`https://nimi.synology.me:53492/`). `http://` ega QuickConnecti aadress ei sobi.
5. Soovi korral tee kodu NAS-is DDNS-nimi ja Let's Encrypt sertifikaat (Juhtpaneel → Väline juurdepääs → DDNS): siis ei hoiata brauser allalaadimise lehel sertifikaadi pärast.

IP-aadressi korral (alates 1.34.0) tõendab varuserver oma sertifikaadi ühise võtmega; töö NAS ja Windowsi programmid usaldavad ainult seda. Kui sertifikaat uueneb, kinnitatakse see järgmisel saatmisel uuesti.
6. Iga arvuti programm saab varu aadressi järgmisel ühendusel põhi-NAS-iga.

## Kuidas see töötab

- Põhi-NAS saadab muudatused umbes iga 5 minuti järel, kui keegi programmi kasutab. Andmed on krüptitud ühise võtmega (AES-256-GCM).
- Ei saadeta: vestlused, vigade logi, kirjade parool ja üle 10 MB andmefailid.
- `Lehemeister.exe` saadetakse osadena ja läheb varus kasutusse alles siis, kui kontrollsumma klapib. Nii saab programmi alla laadida ka aadressilt `https://nimi.synology.me:53492/`, ilma paroolita.
- Kasutajaid ja rühmi saab muuta mõlemas serveris (vt allpool). Muu osa varu-NAS-ist on ainult lugemiseks. Väljast vastab see ainult seansi kontrollile ja programmi allalaadimisele (selle saab keelata: Haldus → Seaded → Ligipääs).
- Litsentsi 30 päeva pikendab varu-NAS ainult siis, kui küsitakse samalt avalikult aadressilt, kust põhi-NAS andmeid saadab (ettevõtte võrk). Mujalt kehtib viimane kinnitus.
- Kui põhi-NAS-is on äkki üle poole vähem andmeid, jätab varu-NAS oma koopia muutmata. **Saada kohe** kirjutab üle.
- Varu ajal on töö samasugune nagu ilma NAS-ita: vestlused ja andmebaasi vahetus ootavad põhi-NAS-i.

## Kasutajate haldus varuserveris (1.35.0)

- Haldus avaneb kodusest võrgust ja ettevõtte võrgust (avalik aadress, kust töö NAS ühendust võtab) sama omaniku parooliga. Mujalt näeb ainult allalaadimise lehte.
- Muuta saab tavakasutajaid (lisamine, kustutamine, nimi, rühm, tööülesanded, seadmekohad, töötajad, sees/väljas, ainult vestlused) ja rühmi.
- Töö NAS küsib muudatused umbes iga 5 minuti järel, kui keegi programmi kasutab, või kohe nupuga **Saada kohe**. Töö NAS-i ei pea internetti avama.
- Kui sama välja muudeti mõlemas serveris, jääb töö NAS-i oma.
- Administraatorid, paroolid, konto e-post ja muud seaded: ainult töö NAS-is. Töö NAS ei võta neid varuserverist vastu ka siis, kui varuserver oleks kellegi teise käes.
- Varuserverist tulnud muudatused on töö NAS-i turvalogis („Varuserverist: …“).

## Kui põhi-NAS on kadunud

Varu-NAS-is **Haldus → Seaded → Varu-NAS → Lülita varu välja**: siis töötab see põhi-NAS-ina. Arvutis pane selle aadress faili `%LOCALAPPDATA%\DxfSorter\nas-aadress.txt`.

Kontroll: `python DxfSorter.Checks/verify_nas_backup.py`.
