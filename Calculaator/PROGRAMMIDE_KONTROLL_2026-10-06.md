# Calculaatori ja litsentsiprogrammi kontroll — 06.10.2026

## Parandatud

- Server käivitub ka väljaspool oma programmikausta. Sisukaust määratakse rakenduse loomisel; varasem käivitus võis lõppeda NotSupportedException veaga.
- DXF-i korduv import kasutab võrdlemisel sama tegelikku materjalivõtit kui olemasolevad read. 320 faili kontrollis tekkis 300 rida ning 20 kordust suurendasid õigete ridade koguseid. Ka muudetud kontuuri võrdlus läbib testi.
- Litsentsi kleepimisel lubatakse ümbritsevaid tühikuid ja reavahetusi. Generaatori ja Calculaatori kontroll kasutavad sama protokolli.
- Generaatori tähtajatu litsentsi valik lülitab aegumiskuupäeva välja. Eksitav teade litsentsivaba arendusversiooni kohta eemaldatud.
- Lõikeaja puudumise põhjendus eristab puuduvat valitud gaasi rida paksuse probleemist.
- Kalibreerimise testiprojekti puuduvad sõltuvused lisatud; kogu lahendus ehitub.
- Seadete navigeerimine rühmitatud, visuaalseid stiile ühtlustatud ning käivitusvaliku nuppude teksti lõikumine parandatud.
- Avamisviisi valik on vaikimisi välja lülitatud. Seda näidatakse pärast seadetes lubamist ja toimiva serveriseadistuse olemasolul.

## Kontrollitud

Calculaatori Release-ehitus: 0 viga. Litsentsigeneraatori ehitus ja turvatestid läbivad kontrolli. Tegeliku generaatoriga väljastatud seadme- ja e-posti litsentse kontrolliti Calculaatori litsentsipoega; vale seadmega litsents lükatakse tagasi. Isiklikke võtmeid ega võtmehoidlat ei loetud.

Läbivad: litsentsid, serveri integratsioon (autentimine, õigused, CSRF, SQLite taaskäivitus), sisendi regressioonid, DXF import, Monitori eksport, inimfaktor, hinnapakkumiste ajalugu, seadete paketid, konfiguratsiooni uuendused, masinaseaded, lõppkontrolli põhikomplekt, nestingu sisemised vastupidavus- ja reageerimistestid ning brauserikliendi test.

Sihtkontroll pärast impordiparandust: UI import 150 läbitud / 0 ebaõnnestunud.

## Lahendamata kontrollid ja piirangud

Kõik testikomplektid pole rohelised. Viimane täielik UI-kontroll enne impordiparandust: 645 läbitud / 18 ebaõnnestunud; kaks neist olid nüüd parandatud impordivead. Ülejäänutes on vananenud teksti-, paigutuse- ja vaheleheootusi ning lõppkontrolli testiseisundi küsimusi. Täielikku komplekti pärast viimast impordiparandust uuesti ei käivitatud.

CuttingParameters ja CutTime.Calibration komplektides jäävad ebaõnnestumised automaatse gaasivaliku vanemate ootuste ümber. Praegune arvutus säilitab selgesõnalise gaasivaliku ning kasutab tühja valiku korral materjali soovituslikku gaasi. Hinnastamise arvulisi koefitsiente ei muudetud nende testide läbimiseks. Neid vastuolusid tuleb eraldi lõpuni kontrollida.

Konkreetset 15 versus 14 lehe tööd ei saanud korrata: projekti/detailide täielikke andmeid pole antud. Nestingu algoritmi sellele tööle vastavat parandust ei ole tõendatud. Pildil eristatakse 15 füüsilist lehte ja 14 erinevat paigutust, kuid kasutaja kirjeldatud käsitsi tihendamise erinevus vajab sama tööga katset.

Testid kasutasid ajutisi andmeid. Tootmises oleva serveri ega kasutaja tegeliku tööga täielikku vastuvõtukatset ei tehtud.

## Programmid

- Calculaator: `E:\Calculaator\src\Calculaator.App\bin\Release\net8.0-windows\Calculaator.exe`
- Litsentsigeneraator: `E:\Calculaator.LicenseGenerator\bin\Release\net8.0-windows\Calculaator.LicenseGenerator.exe`

Kontrollide logid on Calculaatori kaustas `review-*.log`.
