# Omanik ja halduse taastamine

Alates versioonist **1.29.0** on Lehemeistri NAS-i haldusel üks omanik. Omaniku e-posti aadress on koodi sisse ehitatud (`auth.php`, `OWNER_EMAIL`) ja seda ei saa halduses muuta. Omanik on administraatori konto, mille e-post on see aadress.

## Mida saab ainult omanik

- lisada ja eemaldada administraatoreid ning muuta kasutaja rolli;
- muuta teise administraatori kontot, lõpetada tema seadmete seansse ja teha talle parooli linki;
- muuta kirjade saatmise (SMTP), väljast ligipääsu, avaliku aadressi ja uuenduste kausta seadeid;
- laadida kontod alla ja taastada need varukoopiast;
- panna NAS-i Windowsi programmi ja Kalkulaatori faile ning neid kustutada;
- vaadata turvalogi (**Haldus → Turvalogi**).

Teine administraator haldab endiselt tavakasutajaid, rühmi, tööülesandeid, seadmekohti ja konto taotlusi. Omaniku kontot ei saa muuta ega kustutada keegi peale omaniku.

## Enne 1.29.0 paigaldamist

Sinu administraatori konto e-post peab olema omaniku aadress. Kui see on teine aadress, muuda see enne uuendamist halduses ära (**Kasutajad ja rühmad → sinu konto → Muuda nime ja e-posti**).

Kui see jäi tegemata:

- kui NAS-is on üks parooliga administraator, näitab haldus pärast uuendamist teadet „Omaniku konto puudub“ ja nuppu, mis muudab selle konto aadressi omaniku aadressiks;
- kui administraatoreid on mitu, tee omaniku konto lingiga (sisselogimise leht → **Unustasid parooli?** → omaniku aadress; link tuleb ainult sellele aadressile) või omaniku võtmega (vt allpool).

## Omaniku võti

Võti on teine tee haldusesse juhuks, kui parool on ununenud ja kirjad ei liigu. See on ECDSA P-256 võtmepaar: salajane pool on parooliga krüptitud failis ainult omaniku käes, avalik pool on NAS-i paketis.

### Võtme loomine (üks kord)

1. Käivita oma arvutis `Lehemeister.exe --omanik`. NAS-i ega sisselogimist selleks vaja ei ole.
2. Vajuta **Loo uus võti…**, sisesta parool (vähemalt 12 märki) ja vali, kuhu võtmefail `Lehemeistri-omaniku-voti.pem` salvestada. Fail on krüptitud, seega võib see olla ka kaustas, mida sünkroonitakse teise NAS-iga. Parooli ei salvestata kuhugi.
3. Salvesta avalik pool faili `DxfSorter.Web\wwwroot\omanik.pub` (programm küsib seda kohe pärast võtme loomist).
4. Ehita NAS-i paketid uuesti (`Build-TOO-NAS.cmd` ja `Build-KODU-NAS.cmd`). Ehitus teatab, kas `omanik.pub` on paketis.
5. Paigalda pakett. **Haldus → Seaded → Omanik ja taastamine** näitab: „Omaniku võti: paketti sisse ehitatud“.

Võtmefaili ei panda reposse (`.gitignore`: `Lehemeistri-omaniku-voti*.pem`; jäta failile see nimi). Fail `omanik.pub` käib reposse: ilma selleta ehitatud paketis võtmega taastamist ei ole.

Kui võtmefail või selle parool kaob, ei saa selle võtmega enam midagi taastada. Tee uus võti, salvesta uus `omanik.pub` ja ehita pakett uuesti. Kuni haldusesse saab parooliga sisse, ei ole midagi katki.

### Taastamine võtmega

1. Ava NAS-i sisselogimise lehel administraatori vaade ja vajuta **Omaniku taastamine võtmega**.
2. Vajuta **Küsi väljakutse**. NAS näitab ühekordset koodi (40 märki), mis kehtib 15 minutit.
3. Käivita oma arvutis `Lehemeister.exe --omanik`, vali võtmefail, kleebi väljakutse, sisesta võtmefaili parool ja vajuta **Allkirjasta**.
4. Kopeeri allkiri NAS-i lehele, sisesta uus parool ja vajuta **Taasta ligipääs**.

Omaniku konto saab uue parooli ja kõik omaniku senised seansid lõpevad. Kui omaniku kontot ei olnud, luuakse see. Salajane võti ei liigu arvutist kuhugi: NAS-i jõuab ainult allkiri.

Tühjas paigalduses, mille paketis on `omanik.pub`, küsib ka esimese konto loomine sama allkirja. Ilma võtmeta paketis saab esimese konto luua ainult kohtvõrgust ja ainult omaniku aadressiga.

## Taastamine lingiga

Sisselogimise lehe **Unustasid parooli?** saadab administraatori parooli lingi ainult selle konto enda aadressile. Omaniku link läheb ainult omaniku aadressile. Selleks peab kirjade saatmine olema halduses seadistatud.

NAS-i (DSM) administraatori taastelinki ja taasteaadresse alates 1.29.0 ei ole. Varem tehtud taastelingid ja teise administraatori tehtud administraatori kutsed enam ei kehti.

## Turvalogi

**Haldus → Turvalogi** (ainult omanik) näitab, kes, mida ja kust halduses tegi: administraatorite sisselogimised (Windowsi programmist või brauserist), iga vale parool administraatori kontole, kontode lukustumised, kontode ja seadete muudatused, parooli lingid, varukoopiad, programmifailide üleslaadimised ja keelatud katsed. Logi on failis `auth/audit.log` NAS-i andmekaustas; kirjeid halduse kaudu kustutada ei saa. NAS hoiab viimased kirjed (kaks faili, kumbki kuni 2 MB).

## Mida see ei kaitse

- NAS-i enda (DSM) administraator pääseb NAS-i failidele ligi ja saab paketi asendada. Omaniku reeglid kehtivad Lehemeistri halduse kaudu tehtavale.
- Ühendus NAS-iga on praegu HTTP. Parool ja seansiküpsis liiguvad kohtvõrgus krüptimata, kuni NAS-ile on pandud sertifikaat ja leht käib HTTPS-i kaudu.

## Kontrollid arendajale

- `python DxfSorter.Checks/verify_nas_owner.py` käivitab ajutise NAS-i (`php -S`) ja kontrollib omaniku reegleid päris `api.php` ja `auth.php` vastu. Vajab PHP-d koos `openssl` laiendiga.
- `python DxfSorter.Checks/verify_nas_seats.py` kontrollib seadmekohti.
- `Lehemeister.exe --omanik-kontroll <kaust>` loob proovivõtme, allkirjastab väljakutse ja kontrollib allkirja; tulemus on failis `omaniku-voti-kontroll.txt`.

### CI samm (lisamata)

Võtme tööriista kontroll päris Windowsis sobib faili `.github/workflows/windows-checks.yml` pärast sammu „Check that the release opens its built-in Calculator“. Faili ei saanud kaugelt muuta, seega lisa samm käsitsi:

```yaml
      - name: Check the owner key tool (create key, encrypted file, sign, verify)
        if: ${{ !cancelled() }}
        shell: pwsh
        run: |
          $folder = Join-Path '${{ runner.temp }}' 'omanik-kontroll'
          $process = Start-Process -FilePath './publish/Lehemeister.exe' -ArgumentList ('--omanik-kontroll "' + $folder + '"') -PassThru
          if (-not $process.WaitForExit(60000)) {
            Stop-Process -Id $process.Id -Force
            throw 'Owner key check timed out.'
          }
          $report = Join-Path $folder 'omaniku-voti-kontroll.txt'
          if (Test-Path -LiteralPath $report) { Get-Content -LiteralPath $report -Encoding utf8 }
          if ($process.ExitCode -ne 0) { throw "Owner key check failed: $($process.ExitCode)" }
```
