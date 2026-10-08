# DXF detailide sorteerija — Visual Basic / Visual Studio

Windowsi töölauaprogramm, mis eraldab ühelt ASCII DXF-jooniselt detailid ning salvestab need paksuse järgi kaustadesse. AutoCADi paigaldus pole vajalik.

## Valmis programmi kasutamine

1. Paki `DxfSorter-Windows.zip` lahti ja käivita `DxfSorter.App.exe` Windows 10/11 64-bit arvutis. Kaasas on .NET käituskeskkond.
2. Vajuta **Vali DXF…** ja vali algne mitme detailiga joonis.
3. Vajuta **Vali kaust…** ja vali salvestamise põhikaust.
4. Sisesta nime eesliide, näiteks `EM2746_`.
5. Vaata leitud detailide tabelit ning teateid. Vajuta **Salvesta detailid**.

Näide: joonise `PART_NAME=5131+B`, `QUANTITY=2`, `THICKNESS=5` annab faili:

```text
Valitud kaust/
  5mm/
    EM2746_5131+B_2TK.dxf
  8mm/
    ...
  15mm/
    ...
```

Kogus lisatakse failinimesse; geomeetriat ei paljundata koguse jagu. Paksused võetakse jooniselt, need ei ole ette määratud. Ka kümnendpaksus (nt `2.5mm`) on toetatud. Infotekstid eemaldatakse väljundist vaikimisi; soovi korral märgi nende lisamise valik. Koordinaadid, ühikud, kihid ja geomeetria säilitatakse, detaile ei nihutata nullpunkti.

Olemasolevaid faile ei kirjutata üle. Korduv sama nimi salvestatakse eraldi lisandiga `_joonis2`, `_joonis3` jne, näiteks `EM2746_0059_8TK_joonis2.dxf`. Koguseid automaatselt ei liideta, sest joonisel võib sama detail korduda erineva geomeetria või kogusega. Uue ekspordi jaoks vali tühi sihtkaust.

## Visual Studios avamine

Paigalda Visual Studio 2022 (17.8 või uuem) koos **.NET desktop development** töökoormuse ja .NET 8 SDK-ga. Ava `DxfSorter.sln`, määra `DxfSorter.App` käivitusprojektiks ning vajuta **F5**.

Projektid:

- `DxfSorter.App`: eestikeelne Windows Forms kasutajaliides, Visual Basic.
- `DxfSorter.Core`: DXF lugemine, detailide leidmine ja eksport, Visual Basic; väliseid CAD-pakette ei vaja.
- `DxfSorter.Checks`: käsurea kontroll tegeliku DXF-joonisega.

```powershell
dotnet build DxfSorter.sln
dotnet run --project DxfSorter.Checks -- "C:\joonised\sisend.dxf" "C:\kontroll\uus-kaust"
dotnet publish DxfSorter.App -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish
```

## Esimese versiooni piirid

Detaili metaandmed peavad olema ühes TEXT/MTEXT objektis kujul `PART_NAME=...`, `QUANTITY=...`, `THICKNESS=...`. AutoCADi MTEXT fondi- ja lõiguvormindust puhastatakse. Infoteksti sisestuspunkt peab asuma detaili väliskontuuri piirava ristküliku sees. Programm ühendab LINE/ARC otsad 0,01 jooniseühiku tolerantsiga ning seob sisemised augud ja kontuurid sama ristküliku järgi.

See lahendus sobib kaasas olnud joonise laadile, kus detailid on üksteisest eraldi. See ei ole universaalne pesastatud kontuuride või tihedalt kokku paigutatud detailide tuvastaja: kattuvate piiravate ristkülikute, kontuurist väljas oleva teksti või mitme sildi puhul võib detail jääda eraldamata. Ebaselged seosed kuvatakse tabelis ja neid ei ekspordita. Lahtise või haruneva kontuuri puhul kuvatakse hoiatus, kuid algne geomeetria säilitatakse. Vaata eksporditud joonised CAD-programmis üle enne tootmises kasutamist.

Toetatud: ASCII DXF, tasapinnalised LINE, ARC, CIRCLE ja sirgetest lõikudest LWPOLYLINE. Binaarne DXF, INSERT-plokid, SPLINE, kõverad LWPOLYLINE lõigud ning kaldtasandid annavad selge veateate. Vajadusel kasuta CAD-is Explode/ASCII DXF eksporti. DWG otse ei toetata. Uute erikujuliste jooniste puhul võib eraldusalgoritm vajada täiendamist.

## Kontrollitud näidis

Failist `EM2746_5150+B_4TK.dxf` leiti 90 infoteksti ja eksporditi 90 DXF-i: `5mm` 37, `8mm` 43, `15mm` 10. Kõik 1373 LINE, 610 ARC, 177 CIRCLE ning üks LWPOLYLINE säilisid üks kord. Failinimi `5mm/EM2746_5131+B_2TK.dxf` vastab soovitud näitele. Näidisel on korduvad detailinimed; programm annab nende kohta teate. `5066+B` kontuuri ühendustele antakse kontrollihoiatus.

Koostamine ja eraldamine on kontrollitud Linuxi pilvekeskkonnas; Windowsi graafilist akent siin käivitada ei saa. Windowsi EXE on ristkompileeritud, selle kasutajaliidese käivitamist Windowsis pole siin kontrollitud.

## Versioon 1.0.1 — laadimise veakäsitlus

DXF-i laadimine kasutab taustal ainult failitee koopiat; failivalimise dialoog ja tabeli uuendamine jäävad kasutajaliidese lõime. Tabel täidetakse konkreetsete väärtustega. Vigase faili järel puhastatakse tabel, salvestamine keelatakse ning uut faili saab valida. Töötlemise ajal akna sulgemine ootab töö lõppu.

Veateate korral näidatakse põhjust ning logi asukohta: `%LOCALAPPDATA%\DxfSorter\error.log`. Logi sisaldab versiooni ja erindi üksikasju. Algse kasutaja kirjeldatud Windowsi krahhi täpset põhjust pole ilma vealogita kinnitatud; Linuxi kontrollis sama näidisfail krahhi ei tekitanud.

Windowsi EXE pakib kaasa ka vajalikud kohalikud DLL-id. Uus `.github/workflows/windows-checks.yml` koostab programmi Windowsis ning kontrollib avaldatud EXE-ga päris Windows Forms akent: 90 detaili kuvamine, vigase faili käsitlemine, uus laadimine ja 90 faili eksport. Windowsi testi tulemust vaata GitHubi **Actions** lehelt.

Windowsis saab sama kontrolli käsitsi käivitada PowerShelliga (väljundkaust peab olema uus):

```powershell
$p = Start-Process .\DxfSorter.App.exe -ArgumentList '--smoke-test "C:\joonised\EM2746_5150+B_4TK.dxf" "C:\kontroll\uus-kaust"' -PassThru -Wait
$p.ExitCode # 0 = edukas; muidu vaata error.log
```
