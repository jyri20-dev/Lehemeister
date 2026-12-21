# Calculaatori ühine server NAS-is (Docker)

See server hoiab ühe koha peal firma ühiseid andmeid: **ühised tööd** (kõigi salvestatud nestingud), **pakkumised**, kasutajad, kliendid, ühised seaded, **kasutusandmed** ja **ettepanekud**. Töötajad ühenduvad sellega arvutiversioonist (Seaded → Server) ja brauseris (`https://NAS:5090`).

- Pakett: `deploy/server/` (Dockerfile, compose.yaml, .env.example). Pilt ehitatakse repo lähtekoodist NAS-is endas, .NET-i pole vaja eraldi paigaldada.
- Port: **5090**. Samas DS920+-is töötav litsentsiteenus kasutab 5088 – ära pane neid samale pordile.
- NAS-i server **ei arvuta nestingut brauseris**: nestingumootor on Windowsi programm ja serveri litsents salvestatakse Windowsi DPAPI-ga. Nesting arvutatakse töölaual; brauseris saab vaadata ühiseid töid ja pakkumisi ning hallata kasutajaid. Brauseri tootmisvaate jaoks jääb alles Windowsi peaarvuti server.

## Kus andmed on

| NAS-i kaust | Konteineris | Sisu | Kellele |
|---|---|---|---|
| `data` (`FS_DATA_HOST`) | `/data` | `shared.sqlite` – kasutajad, **pakkumised**, ühiste tööde andmed ja lukud, kliendid, ühised seaded, kasutusandmed, ettepanekud; `tls/` sertifikaat; `xdg/` seadme-ID | ainult NAS-i administraator |
| `Projektid` (`FS_PROJECTS_HOST`) | `/projects` | ühiste tööde `.fsp`-failid (`Nimi__1a2b3c4d.fsp`), eelmine versioon `.fsp.bak`, kustutatud tööd `_kustutatud/` | võib jagada töötajatele **lugemiseks** |
| `secrets/` | `/run/secrets` | ühendusvõtmed failidena (soovitatav, punkt 1.3) | ainult NAS-i administraator |
| `.env` | – | seaded ja sertifikaadi parool (ilma `secrets/`-ita ka võtmed) | ainult NAS-i administraator |

Töid avatakse ja salvestatakse programmi kaudu (lukud, versioonid). Projektide kausta ära anna töötajatele kirjutusõigust – käsitsi muudetud faili server ei märka.

## 1. Ettevalmistus (kõigil NAS-idel ühine)

1. Kopeeri NAS-i repo (git clone või ZIP), vähemalt `src`, `engines`, `deploy` ja juurfail `.dockerignore`, nt `/volume1/docker/calculaator`. Compose-projekti kaust on siis `…/calculaator/deploy/server`.
2. Loo kaustad: `deploy/server/data` (privaatne) ja jagatud kaust ühistele töödele, nt `/volume1/Calculaator/Projektid`.
3. Kopeeri `.env.example` → `.env` ja täida: `FS_PROJECTS_HOST=/volume1/Calculaator/Projektid` (oma tee), seejärel `chmod 600 .env`.
   Ühendusvõtmed (kaks erinevat, ≥ 32 märki) – **soovitatav Dockeri saladustena** (`deploy/server` kaustas):

   ```sh
   mkdir -p secrets && chmod 700 secrets
   openssl rand -base64 48 > secrets/fs_server_key
   openssl rand -base64 48 > secrets/fs_server_admin_key
   chmod 600 secrets/*
   ```

   `compose.yaml`-is eemalda #-märgid ridadelt `FS_SERVER_KEY_FILE`, `FS_SERVER_ADMIN_KEY_FILE`, teenuse `secrets:` plokist ja faili lõpu `secrets:` plokist; `.env`-is jäta `FS_SERVER_KEY` ja `FS_SERVER_ADMIN_KEY` tühjaks. Server loeb võtme failist (`*_FILE`), kui see on määratud.
   Lihtsam variant: pane `openssl rand -base64 48` väljund otse `.env`-i ridadele `FS_SERVER_KEY=` ja `FS_SERVER_ADMIN_KEY=`. See töötab samamoodi, aga võtmed on siis konteineri keskkonnamuutujad: need näeb igaüks, kellel on NAS-is Dockeri ligipääs (`docker inspect`, Container Manageri keskkonna vaade), ja need satuvad tõrkeotsingul kergesti ekraanipiltidele. Sertifikaadi parool (`Kestrel__Certificates__Default__Password`) jääb mõlemal juhul `.env`-i.
4. Vali HTTPS (kasutajanime ja parooliga ühendus töötab ainult HTTPS-iga):
   - **Variant A – serveri oma sertifikaat (vaikimisi, soovitatav töölaudadele).** Loo sertifikaat (CN/SAN = NAS-i nimi ja IP, mida töölauad kasutavad):

     ```sh
     cd deploy/server && mkdir -p data/tls
     openssl req -x509 -newkey rsa:3072 -sha256 -days 1095 -nodes -keyout data/tls/server.key -out data/tls/server.crt \
       -subj "/CN=nas.firma.local" -addext "subjectAltName=DNS:nas.firma.local,DNS:nas,IP:192.168.1.10"
     openssl pkcs12 -export -inkey data/tls/server.key -in data/tls/server.crt -out data/tls/server.pfx -passout pass:SINU_PFX_PAROOL
     openssl x509 -in data/tls/server.crt -outform der | sha256sum   # 64 märki = sõrmejälg töölaua seadetesse
     rm data/tls/server.key && chmod 600 data/tls/server.pfx
     ```

     `.env`: `Kestrel__Certificates__Default__Password=SINU_PFX_PAROOL`. Kui NAS-i `openssl` ei tunne `-addext`-i, käivita samad käsud konteineris: `docker run --rm -v "$PWD/data/tls:/out" -w /out alpine/openssl req …`.
     Brauser hoiatab omasigneeritud sertifikaadi eest; vajadusel impordi `server.crt` Windowsis usaldatud juursertifikaatide hulka.
   - **Variant B – NAS-i pöördproksi** (päris sertifikaat, nt Let's Encrypt DSM-ist). `.env`-is kommenteeri variandi A kolm rida välja ning lülita sisse `ASPNETCORE_URLS=http://+:5090;…`, `FS_PUBLISH=127.0.0.1:5090` ja `FS_TRUSTED_PROXIES`. Proksi siht: `http://127.0.0.1:5090`.
     - **`FS_TRUSTED_PROXIES` = ainult proksi täpne aadress**, nagu konteiner seda näeb. NAS-i proksi ühendub `127.0.0.1:5090`-ga, Docker edastab selle konteinerisse compose-võrgu lüüsi aadressilt. Käivita projekt üks kord ja vaata lüüs: `docker network inspect calculaator-server_default -f '{{range .IPAM.Config}}{{.Gateway}}{{end}}'` (nt `172.18.0.1`), pane see `.env`-i (`FS_TRUSTED_PROXIES=172.18.0.1`) ja taaskäivita. Kui proksi töötab teises masinas, pane selle LAN-IP (nt `192.168.1.20`).
     - Miks mitte `172.16.0.0/12`: server usaldab `X-Forwarded-For/-Proto` päiseid ainult nendelt aadressidelt. Lai vahemik hõlmab kõiki NAS-i konteinereid ja ka firmavõrke, mis kasutavad 172.16–31 aadresse – sealt saaks võltsida „HTTPS”-i (parooliga sisselogimine üle krüpteerimata ühenduse) ja kliendi IP (päringupiirangust mööda).
     - **Proksi peab säilitama `Host` päise** (koos pordiga, kui see pole 443). Brauseri salvestused ja sisselogimine kontrollivad, et `Origin` vastaks serveri nähtavale aadressile (`https://` + `Host`); muudetud `Host` annab vea 403. DSM-i Reverse Proxy, Traefik ja Nginx Proxy Manager edastavad algse `Host`-i tavaliselt ise; käsitsi nginx: `proxy_set_header Host $http_host;` ja `proxy_set_header X-Forwarded-Proto $scheme;`.
   - **A + B koos:** jäta variant A, lisa ainult `FS_TRUSTED_PROXIES` ja pane proksi sihiks `https://127.0.0.1:5090`. Töölauad ühenduvad otse (sõrmejäljega), brauserid proksi kaudu.

## 2. Platvormid

### Synology DS920+ (DSM 7.2, Container Manager)
1. Package Center → **Container Manager**. File Stationis loo `docker/calculaator` ja jagatud kaust `Calculaator` (alamkaust `Projektid`); kopeeri repo sinna (punkt 1).
2. Container Manager → **Project → Create**: nimi `calculaator-server`, Path `/docker/calculaator/deploy/server`, Source „Use existing compose.yaml” (kui DSM faili ei leia, kopeeri see nimega `docker-compose.yml`). Build + Start. Esimene ehitus laeb Microsofti .NET-i pildid ja NuGet-paketid (internet vajalik, ~5–10 min).
3. Control Panel → Security → Firewall: luba TCP 5090 ainult kohtvõrgust. Porti 5088 (litsentsiteenus) ära muuda.
4. Variant B: Control Panel → Login Portal → Advanced → **Reverse Proxy** → Create: Source HTTPS, oma hostinimi, port 443 → Destination HTTP `127.0.0.1` port 5090. Määra sertifikaat (Security → Certificate). Kui brauseri sisselogimine annab 403, lisa Custom Header → `X-Forwarded-Proto` = `$scheme` ja kontrolli `FS_TRUSTED_PROXIES` (lüüsi aadress, punkt 1.4) ning et Host-päist ei ole Custom Headeriga üle kirjutatud. Suured tööd (üle mõnekümne MB) võivad proksi piiri tõttu saada vea 413 – siis kasuta töölaudadel varianti A.

### QNAP (QTS/QuTS hero, Container Station 3)
Kopeeri repo nt `/share/Container/calculaator`, ühiste tööde kaust nt `/share/Calculaator/Projektid`. Container Station → Applications → Create saab kasutada ainult valmis pildiga; ehitamiseks ava SSH:

```sh
cd /share/Container/calculaator/deploy/server && docker compose up -d --build
```

Rakendus ilmub Container Stationi nimekirja. HTTPS: variant A või QNAP-i „Reverse Proxy” (Control Panel → Network & File Services → Network Access → Reverse Proxy) variandi B järgi.

### TrueNAS SCALE (24.10 „Electric Eel” või uuem)
Loo datasetid, nt `tank/apps/calculaator` (repo + `data`) ja SMB-jagatud `tank/Projektid`. Apps peab olema seadistatud (pool valitud). Shellis (System → Shell):

```sh
cd /mnt/tank/apps/calculaator/deploy/server && docker compose up -d --build
```

Apps → Discover → Custom App → „Install via YAML” ei ehita pilti; seda saab kasutada siis, kui pilt on juba ehitatud (`image: calculaator-server:local`, eemalda `build:`). Vanem SCALE (k3s, ≤ 24.04): uuenda või kasuta Linuxi VM-i.

### Unraid (6.12+)
Paigalda Community Applications → **Docker Compose Manager**. Kopeeri repo `/mnt/user/appdata/calculaator`, jagatud tööde kaust `/mnt/user/Projektid`. Compose Manageris Add New Stack, „Stack directory” = `…/calculaator/deploy/server`, või terminalis `docker compose up -d --build`. Et SMB-jagamises oleks failid loetavad, pane `.env`-i `FS_UID=99` ja `FS_GID=100` (nobody:users).

### Tavaline Linux (Docker Engine + compose plugin)

```sh
git clone … calculaator && cd calculaator/deploy/server
cp .env.example .env && nano .env && chmod 600 .env
docker compose up -d --build && docker compose ps   # STATUS peab olema healthy
```

### Valmis pilt ilma NAS-is ehitamata
Arvutis, kus on Docker: `docker build -f deploy/server/Dockerfile -t calculaator-server:local .` (repo juurest), siis `docker save calculaator-server:local | gzip > calculaator-server.tar.gz`. NAS-is impordi pilt (Synology: Container Manager → Image → Import) ja eemalda compose.yaml-ist `build:` plokk.

## Õigused (root või eraldi kasutaja) ja mälu

- **Vaikimisi töötab konteiner root-ina** (`FS_UID`/`FS_GID` määramata), aga ilma lisavõimeteta (`cap_drop: ALL`, ainult failide omaniku/õiguste võimed), kirjutuskaitstud juurfailisüsteemiga ja `no-new-privileges`-iga. Põhjus: Synology/QNAP jagatud kaustade ACL-id ei luba tavakasutajale sageli kirjutada ning olemasolevad paigaldused (root-i failid `data`-s) jäävad uuendusel tööle. Puudus: serveri turvavea korral on ründajal konteineris root-i õigused kaustadele `data` ja `Projektid`.
- **Turvalisem: eraldi NAS-i kasutaja.** Loo NAS-is kasutaja (nt `calculaator`), vaata selle numbrid (`id calculaator` → nt `uid=1030 gid=100`) ja pane `.env`-i `FS_UID=1030` ja `FS_GID=100`. Peata projekt ja anna kaustad sellele kasutajale:

  ```sh
  cd …/deploy/server
  sudo chown -R 1030:100 data secrets /volume1/Calculaator/Projektid
  sudo chmod 700 data secrets && sudo chmod 600 secrets/*
  ```

  Synology-s vaata ka File Station → kaust → Properties → Permission: kasutajal `calculaator` peab olema Read/Write (ACL võib `chown`-i üle sõita). Töötajatele jagamiseks anna Projektid-kaustale nende grupile ainult lugemisõigus. Kui konteiner ei käivitu („Access to the path … is denied”), on mõne kausta õigus puudu.
- **Mälu:** `mem_limit: 2g`. 64 MB ühine töö tuleb serverisse ~85 MB base64-JSON-ina ja pakitakse mälus lahti, seega üks suur salvestus võtab mitusada MB; 1 GB piir võib kahe samaaegse salvestuse korral konteineri peatada. DS920+ (4 GB) jaoks on 2 GB sobiv; väga väikese mäluga NAS-is võib piiri vähendada, kui suuri töid ei salvestata.

## 3. Esimene administraator

Uues andmekaustas kasutajaid veel ei ole. Loo administraator NAS-i terminalis (Synology: luba ajutiselt SSH ja kasuta `sudo`):

```sh
cd …/deploy/server && docker compose run --rm -it server --create-admin admin
```

Parooli küsitakse kaks korda (vähemalt 10 märki, ekraanile ei kuvata). Sama käsk olemasoleva nimega teeb kasutaja uuesti aktiivseks administraatoriks uue parooliga (unustatud parool). Ilma SSH-ta: Container Manager → Container → calculaator-server → Terminal → Create → `dotnet Calculaator.Server.dll --create-admin admin`.

Ülejäänud kasutajad lisa brauseris (**Admin** menüü, nähtav ainult administraatorile) või arvutiversiooni seadetes.

**Kolimine Windowsi peaarvuti serverist:** peata Windowsi server (Task Scheduler → FinestSteelCalculatorServer → End), kopeeri `C:\ProgramData\FinestSteelCalculator\Server\Data` sisu (`shared.sqlite*`, `cutting_parameters.json`, `ConfigStore`, `server.auth.json`) NAS-i `data` kausta ja käivita projekt. Kasutajad, kliendid ja seaded tulevad kaasa. `server.auth.json` loob administraatori ainult siis, kui andmebaasis pole ühtegi kasutajat. Võtmed on NAS-is uued (`.env`); kasutajanime ja parooliga töölauad ei pea midagi muutma peale aadressi ja sõrmejälje.

## 4. Töölaua ühendamine

Arvutiversioon → Seaded → Server: aadress `https://NAS-I-NIMI-VÕI-IP:5090` (variant B: proksi aadress), kasutajanimi ja parool, variandi A puhul sertifikaadi SHA-256 sõrmejälg (64 märki punktist 1). Kontroll: `https://NAS:5090/health` vastab `{"status":"ok",…}`.

## Kasutusandmed ja ettepanekud

**Kasutusandmed** näitavad, kuidas programmi tegelikult kasutatakse, et seda saaks parandada. Arvutiversioon saadab need serverisse pakkidena (sisse/välja ja „anonüümne” on arvutiversiooni seadetes).

- **Mida kogutakse:** avatud lehed ja seal oldud aeg, vajutatud nupud ja menüüd (nupu nime järgi), ajamõõdud (nt nesting, import, eksport), vea tüüp ja koht (nt „nesting”, ilma veateateta), programmi käivitus ja sulgemine, versioon, kasutajanimi ja arvuti juhuslik tunnus (GUID, mitte arvuti nimi).
- **Mida ei koguta:** failinimesid ega kaustu, kliente, hindu ega jooniste sisu. Server kärbib vea teate 200 märgini ja asendab sealt failiteed ja failinimed (`<fail>`); ühes päringus on kuni 500 sündmust (512 KB), üle 90 päeva vanad või tulevikus olevad sündmused jäetakse vahele. Igal sündmusel on arvutiversiooni antud tunnus (`id`, valikuline, kuni 64 märki; veerg `event_id`): sama tunnusega korduvalt saadetud sündmus salvestatakse üks kord.
- **Anonüümne:** kui kasutaja valib anonüümse saatmise, salvestatakse kasutajaks „anonüümne” ja arvuti tunnust ei salvestata.
- **Kus:** `data/shared.sqlite`, tabel `usage_events`. **Säilitus 365 päeva** – server kustutab vanemad ise käivitusel ja kord ööpäevas. Varem saab kustutada Admin vaates (**Kustuta vanemad kui…** – kirjuta kuupäev ise; kinnituses on täpne kuupäev, kustutamist ei saa tagasi võtta).
- **Vaatamine:** brauseris `https://NAS:5090` → **Admin → Kasutusandmed** (ainult administraator): periood (vaikimisi 30 päeva), kasutaja ja versiooni filter, kokkuvõte (sündmusi, kasutajaid, käivitusi, arvuteid), sündmused päevas, lehed, enim kasutatud nupud, ajamõõdud (keskmine, p90, max), vead, versioonid, kasutajad ning varem kasutatud, aga perioodil vajutamata nupud. Sama kokkuvõte JSON-ina: `GET /api/v1/usage/summary?from=AAAA-KK-PP&to=AAAA-KK-PP` administraatori kontoga.
- Kasutusandmed on seotud kasutajanimega (isikuandmed): anna töötajatele teada, et need kogutakse programmi parandamiseks ja et saatmise saab välja lülitada või muuta anonüümseks.

**Ettepanekud** (brauseris menüü **Ettepanekud**, arvutiversioonis menüü Abi → „Ettepanekud ja soovid…”): iga kasutaja saab lisada soovi või veateate (pealkiri, kategooria Viga / Uus võimalus / Kasutajaliides / Muu, kirjeldus), näeb kõigi ettepanekuid ja saab hääletada (üks hääl kasutaja kohta). Uusi ettepanekuid saab üks kasutaja lisada kuni 20 tunnis (keskkonnamuutuja `FS_SUGGESTIONS_PER_HOUR`). Autor saab oma ettepanekut muuta või kustutada, kuni selle staatus on „Uus”; administraator muudab staatust (Uus, Plaanis, Töös, Tehtud, Ei tee), vastab ja kustutab. Tabelid `suggestions` ja `suggestion_votes` samas `shared.sqlite` failis; ettepanekuid ise ei kustutata.

## Jäägiladu (Jüri 10.11)

Nestingu lehe äralõigatav kasutatav jääk pannakse arvutiversioonis lattu (**Tulemus → Salvesta jääk lattu** või lehe kaardi paremklõps) ja seda saab hiljem nestingus kasutada (**Lehe formaadid → + Jääk laost…** – jääk on üks leht kogusega 1, nesting täidab jäägid enne täislehti). Serveri seadistusega töölauad kasutavad **ühist** ladu – kõik töökohad näevad samu jääke; ilma serverita on ladu iga arvuti oma failis (`%LocalAppData%\FinestSteelCalculator\remnants.json`).

- **Kus:** `data/shared.sqlite`, tabel `remnants` (luuakse ise esimesel käivitusel, uuendus ei vaja midagi). Number J-0001 … tuleb serveri loendurist (`revisions`, võti `remnant-number`); kustutatud jäägi numbrit uuesti ei anta.
- **Väljad:** number, materjali võti, nimi ja paksus, mõõt (pikem külg ees), kaal kg, päritolu (töö, partii, lehe nr, paigutuse sõrmejälg), autor ja aeg, staatus `laos` / `reserveeritud` / `kasutatud` / `maha kantud`, asukoht („riiul 3”), kasutanud töö ja aeg.
- **API** (sama mis teistel: Basic-kasutaja HTTPS-iga või võti + `X-FS-User`; brauseris `/api/web/remnants` seansi ja CSRF-iga): `GET /api/v1/remnants?status=&material=&thickness=&search=` – nimekiri (uuemad ees); `POST /api/v1/remnants` – uus jääk (kliendi `id` GUID: sama id ja autor uuesti = olemasolev kirje, võrguta salvestatud jääk saadetakse nii ohutult hiljem; sama id teisel kasutajal = 409); `PUT /api/v1/remnants/{id}` – `status`, `location`, `usedProject`, valikuliselt `expectedRevision` (teine versioon serveris = 409 koos praeguse kirjega) ja `job` (töö reserveeringu tunnus; iga kasutaja). Lubatud on ainult õiged üleminekud: kasutatud jääki ei saa uuesti kasutada ega reserveerida, teise töö reserveeringut (`reservedFor`) ei saa reserveerida, kasutada ega töö nimel vabastada (409); ilma `job`-ita (veeb, käsitsi parandus) võib kasutatud jäägi lattu tagasi panna; `DELETE /api/v1/remnants/{id}` – **ainult administraator** (tavaliselt piisab staatusest „maha kantud”, siis jääb ajalugu alles).
- **Reserveering:** töölaual Lehe formaatidesse valitud jääk on staatusega „reserveeritud” (veerg `reserved_for` = töö nimi + tunnus), eemaldamisel jälle „laos”. **Kasutatuks:** Monitori eksport ja „Saada Monitori” küsivad töölaual (vaikimisi „Ei” = jäta reserveerituks); lisaks nupp „Märgi jäägid kasutatuks”.
- **Võrguta töölaud:** uus jääk ja staatuse muudatus jäävad töölaua faili `remnants_outbox.json` ja saadetakse järgmisel lao avamisel (numbri annab server siis); ladu näidatakse viimati laetud koopiast (`remnants_cache.json`). Muudatus saadetakse oodatud versiooniga; serveri püsiv keeldumine (400/403, 409 = keegi muutis vahepeal või teise töö reserveering, 404 kustutatud jäägile) eemaldab selle muudatuse järjekorrast ja töölaud ütleb seda; vanem server ilma jäägilao API-ta (tühi 404) jätab järjekorra alles.
- **Veebis:** menüü **Jäägiladu** – nimekiri (vaikimisi ainult laos olevad), filter materjal / paksus / staatus / otsing, asukoha ja staatuse muutmine reas, administraatorile Kustuta.

## 5. Varundus

- **`data` kaust** – kõige tähtsam: `shared.sqlite` sisaldab kasutajaid, pakkumisi, ühiste tööde andmeid (nimi, autor, versioon, lukk), ühiseid seadeid, kasutusandmeid, ettepanekuid ja jäägiladu. Kopeeri koos failidega `shared.sqlite-wal` ja `-shm` või tee koopia peatatud konteineriga / NAS-i hetktõmmisega (Synology Snapshot Replication, Hyper Backup).
- **`Projektid` kaust** – `.fsp`-failid koos `.bak` ja `_kustutatud` alamkaustaga.
- **`.env`** ja `data/tls/server.pfx` – eraldi turvalisse kohta (sertifikaadi vahetus muudab töölaudade sõrmejälge).

Taastamine: pane kaustad tagasi samadele teedele ja käivita projekt.

## 6. Uuendamine

Võta uus lähtekood (git pull või uus ZIP sama kausta peale; `.env`, `data` ja tööde kaust jäävad alles), siis:

```sh
docker compose build --pull && docker compose up -d
```

Synology: Container Manager → Project → calculaator-server → Action → Build (seejärel Start). Andmebaasi tabelid uuenevad käivitusel ise. Enne suuremat uuendust tee varukoopia.

## Tõrked

- Konteiner peatub kohe: `docker compose logs server`. „FS_SERVER_KEY peab olema…” → `.env` võtmed; sertifikaadi viga → `data/tls/server.pfx` tee või parool.
- Töölaud: „sertifikaat ei vasta” → sõrmejälg vale või sertifikaat vahetatud.
- Brauseris 403 sisselogimisel või salvestamisel → kasuta HTTPS-i; variandis B kontrolli `FS_TRUSTED_PROXIES` (lüüsi täpne aadress), `X-Forwarded-Proto` päist ja et proksi säilitab `Host` päise.
- Failid on Projektid-kaustas root-kasutaja omad → pane `FS_UID`/`FS_GID` NAS-i kasutaja järgi ja muuda kaustade omanik (lõik „Õigused”).
- Lukus töö: lukk aegub 2 minutiga, kui programm seda ei uuenda; administraator saab luku vabastada.
