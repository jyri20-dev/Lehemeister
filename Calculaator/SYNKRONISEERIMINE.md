> **Ei kehti enam (27.10.2026):** muudatused laaditakse ainult GitHubi, Forgejosse ei laadita – vt [AGENTS.md](AGENTS.md). Allolev juhend on alles ainult ajaloo jaoks.

# GitHubi ja Forgejo samaaegne uuendamine

**Jyri Calculatorit ja Jyri Puhastajat tuleb uuendada nii GitHubis kui ka Forgejos. Kummagi projekti muudatus on avaldatud alles siis, kui sama haru ja tag osutab mõlemas teenuses samale Git-objekti SHA-le.** See nõue kehtib ka dokumentatsioonile ning arendajate ja AI-abiliste tehtud muudatustele.

| Projekt | GitHub | Forgejo |
| --- | --- | --- |
| Jyri Calculator | [jyri20-dev/Calculaator](https://github.com/jyri20-dev/Calculaator) | [Laur/Calculaator](http://192.168.1.254:3000/Laur/Calculaator) |
| Jyri Puhastaja | [jyri20-dev/DXF_korrastaja](https://github.com/jyri20-dev/DXF_korrastaja) | [Laur/DXF_korrastaja](http://192.168.1.254:3000/Laur/DXF_korrastaja) |

Mõlemad Forgejo hoidlad on privaatsed. Vaikeharu on `main`. Hoia samanimelised harud ja tag'id mõlemas teenuses kooskõlas.

## Töökoopia seadistamine

Tee arendust omaette töökoopias või worktree's. Allolev juhend eeldab, et `origin` osutab vastavale GitHubi hoidlale. Kontrolli olemasolevaid aadresse käsuga `git remote -v`; kui sinu remote'ide nimed erinevad, kasuta käskudes nende tegelikke nimesid.

Lisa puuduv Forgejo remote **ainult vastava projekti töökoopias**:

```powershell
# Calculaatori töökoopias:
git remote add forgejo http://192.168.1.254:3000/Laur/Calculaator.git

# DXF_korrastaja töökoopias:
git remote add forgejo http://192.168.1.254:3000/Laur/DXF_korrastaja.git
```

Kasuta salvestatud autentimist; paroole ega tokeneid remote'i URL-i või faili ei kirjutata.

## Iga muudatuse avaldamine

Iga Git-käsk peab lõppema edukalt. Vea korral peatu ning lahenda tõrge enne järgmisi avaldamiskäske.

1. Värskenda enne tööd mõlema serveri seis: `git fetch origin --prune` ja `git fetch forgejo --prune`. Võrdle harude seisu ning säilita mõlema serveri muudatused. Ära alusta uut avaldamist lahendamata lahknemise pealt.
2. Tee muudatus oma harul, vaata diff üle ning käivita muudatusele asjakohased kontrollid. Integreeri muudatus projekti tavapärase ülevaatuse ja kontrollide järgi.
3. Avalda täpselt sama commit mõlema serveri samanimelisse harusse. PowerShelli näide eeldab, et oled avaldatava commit'i peal; muuda `$branch` arendusharu nimeks, kui avaldad arendusharu:

   ```powershell
   $branch = 'main'
   $commit = (git rev-parse HEAD).Trim()
   if ($LASTEXITCODE -ne 0) { throw 'Avaldatava commit SHA lugemine ebaõnnestus' }
   git push origin "${commit}:refs/heads/${branch}"
   if ($LASTEXITCODE -ne 0) { throw 'GitHubi push ebaõnnestus; peatu' }
   git push forgejo "${commit}:refs/heads/${branch}"
   if ($LASTEXITCODE -ne 0) { throw 'Forgejo push ebaõnnestus; sünkroonimine on lõpetamata' }
   ```

4. Saada iga uus tag mõlemasse teenusesse, näiteks `git push origin refs/tags/v1.2.3:refs/tags/v1.2.3` ja `git push forgejo refs/tags/v1.2.3:refs/tags/v1.2.3`. Kasuta tegelikku tag'i nime. Mõlemasse peab jõudma sama tag-objekt.
5. Kontrolli serverite tegelikku seisu alloleva käsuplokiga. Töö on lõpetatud alles siis, kui kontroll läbib. Sama kontroll käib ka veebiliideses liidetud pull request'i või muudetud haru järel; vii puuduv muudatus teise teenusesse.

## Harude ja tag'ide lõppkontroll

Käivita PowerShellis projekti töökoopia juurkaustas:

```powershell
$githubRefs = @(git ls-remote --heads --tags --refs origin | Sort-Object -CaseSensitive)
if ($LASTEXITCODE -ne 0) { throw 'GitHubi viidete lugemine ebaõnnestus' }
$forgejoRefs = @(git ls-remote --heads --tags --refs forgejo | Sort-Object -CaseSensitive)
if ($LASTEXITCODE -ne 0) { throw 'Forgejo viidete lugemine ebaõnnestus' }
$erinevused = @(Compare-Object -ReferenceObject $githubRefs -DifferenceObject $forgejoRefs -CaseSensitive)
if ($erinevused.Count -ne 0) {
    $erinevused | Format-Table
    throw 'GitHub ja Forgejo erinevad; sünkroonimine on lõpetamata'
}
Write-Host 'GitHubi ja Forgejo kõik harud ning tagid ühtivad.'
```

Kontroll võrdleb kõigi harude ja tag'ide nimesid ning SHA-sid. `--refs` jätab välja annoteeritud tag'ide täiendavad `^{}` read.

## Osaline tõrge või lahknemine

Kahe serveri push'id on eraldi toimingud. Kui üks õnnestub ja teine ebaõnnestub, salvesta avaldatud SHA ja puuduv sihtkoht ning märgi sünkroonimine lõpetamata. Taasta kooskõla enne järgmisi avaldamisi.

- Kui teise serveri haru pole vahepeal edasi liikunud, korda ebaõnnestunud push'i sama SHA-ga ning tee lõppkontroll uuesti.
- Kui üks haru on teisest ainult ees, vii mahajäänud haru samale commit'ile tavalise fast-forward-push'iga.
- Kui mõlemal pool on eraldi muudatusi, fetch'i mõlemad seisud, ühenda need mõlema ajaloo säilitamisega, kontrolli tulemust ja avalda ühendatud commit mõlemasse teenusesse.
- Ära kirjuta lahknemise lahendamiseks ajalugu ega tag'e jõuga üle. Erineva SHA-ga samanimeline tag vajab põhjuse selgitamist.
- Haru või tag'i kustutamine kooskõlasta eraldi ning rakenda teadlikult mõlemas teenuses. Tavapäraseks sünkroonimiseks ära kasuta `git push --mirror`, `--force` ega `--prune`.

## Mida Git-koopia sisaldab

19.10.2026 algkoopia sisaldab GitHubi Git-ajalugu, kõiki harusid ja tag'e. GitHubi teenusesisesed `refs/pull/*` viited jäävad GitHubi. Algkoopia tegemisel ei olnud kummalgi projektil GitHubi release-kirjeid ega aktiivse vaikeharu Git LFS-faile või submoduleid.

Issues, pull request'id ja kommentaarid, release-kirjeldused ning manused, CI käitusajalugu, runner'id, secrets, webhook'id, õigused ja harukaitsed on teenusepõhised. Git-push neid üle ei kanna. GitHub Actionsi töövoofailid kopeeruvad koos koodiga; Forgejo CI töökindlus ja runner'id vajavad eraldi seadistust. Kui lisad edaspidi release'i, avalda selle kirjeldus ja failid mõlemas teenuses. LFS-i või submoduleid kasutusele võttes kontrolli eraldi ka objektide ülekannet ja URL-e.
