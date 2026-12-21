# Calculaatori jõudlus ja paigutuse kvaliteet — 2.7.26

## Fikseeritud ülempiir või arvuti ressursid

**2.7.25-s kasutaja viimase soovi järgi: 0 tähendab fikseeritud koondpiirita režiimi.** Uue/puuduva seadistuse vaikeväärtus on 0. Olemasolev salvestatud piir (näiteks 10 GB) jääb alles kuni muutmiseni. Mootori mälueelarve ja vaba RAM-i kontroll ei kao.

Seaded → Jõudlus → **Kasuta arvuti ressursse** seab: koondpiir 0; mootor kuni 90% selle arvuti RAM-ist; lubatud kõik loogilised tuumad; normal prioriteet; eelvaate ümberjoonistamise vahe 1 s. See profiil lubab 32/64/128 GB arvutis ületada vana 10 GB piiri. Mootorile ei eraldata kogu lubatud mälu ette. Lubatud tuumad ei tähenda uut paralleelalgoritmi ega garanteeritud kiiruse kasvu. Väga suur otsing võib siiski jõuda mälupuuduse/vaba RAM-i piirini.

Koondpiiri muutus rakendub järgmisel käivitamisel. Oota seadete automaatsalvestus ja taaskäivita programm. Peaarvuti serverile uuenda/paigalda server muudetud peaarvuti üldseadetega. Töölaua ja serveri seaded/käivitused on eraldi. Brauseri teiste sakkide mälu Calculaatori piir ei hõlma.

Soovi korral vali koondpiir **1–256 GB**. See seatakse Windowsi tööobjektiga ning hõlmab rakendust ja selle tööobjekti pärivaid abiprotsesse, sh mootorit. Piir on committed mälu ülempiir, mitte reserveeritud RAM ega Task Manageri kõigi eri mälunäidikute ühine definitsioon. Üle piiri uue mälu eraldamine ebaõnnestub. Kui fikseeritud piiri ei saa seada, näidatakse käivitusviga. Failivõti on `perf_app_memory_limit_gb`.

Mootori eelarve arvutatakse nüüd tegelikust RAM-ist ja alles seejärel piiratakse aktiivse tööobjekti jääkruumiga (256 MB lisavaru rakendusele). Koondpiiri ei kasutata esmalt pooleks jaotatava füüsilise RAM-ina. Senised auto/protsent/MB valikud jäävad olemas; fikseeritud aktiivset koondpiiri need ületada ei saa.

## Paigutuse kvaliteedi uus parandamise katse

Pärast põhiotsingut pakitakse kuni kolme kõige hõredama füüsilise lehe detailid koos uuesti. Kasutatakse kuni 15 s allesjäänud ajast; automaatrežiimis saab kasutada olemasolevat pikendust, käsitsi ajapiiri ei suurendata. Korduva paigutuse koopiad arvestatakse kogustesse. Täielik/kehtiv tulemus võetakse vastu ainult paremaks hinnatud eesmärgiga; senine paigutus säilib muidu. Ka sama töö uuesti arvutamisel ei kirjutata täielikku paremat tulemust halvema katsega üle.

See lisakatse võib võtta rohkem aega, et vähendada materjalikulu või parandada terviklikku jäägiriba. Igal tööl lehte kokku hoida ei saa lubada. Pildil nähtud töö tegelikuks võrdluseks on vaja selle DXF/projekti ja Windowsi jooksu.

## Mis mõjutab kiirust

| Tegur | Mõju | Praktiline tähendus |
|---|---|---|
| Protsessor | Arvutab paigutuse otsingut ja geomeetriat | Kiirem protsessor võib töö lõpetada kiiremini. Lubatud tuumade arv ei tõesta, et mootor kasutab neid kõiki paralleelselt; sellele mootorile pole siin lisatud uut paralleelalgoritmi. |
| Peaarvuti võimsus | Brauseri töö arvutatakse serveris | Võimas peaarvuti võib nõrga tööarvuti asemel kiiremini arvutada. Mitme kasutaja tööd ootavad ühises järjekorras. Brauser ise ei kiirenda sama mootorit. |
| Rohkem mälu | Vähendab mälupuudusest tingitud katkemist | Suurem piir lubab mahukamaid otsinguid. Piiri tõstmine ei kiirenda väikest tööd, mis juba mahub mällu; liiga suur lubatud koormus võib viia saalefaili kasutamiseni. |
| Detailide kontuurid | Rohkem nurki, auke ja keerukat geomeetriat tähendab rohkem tööd | Liigsete punktide/duplikaatide mõistlik puhastamine võib vähendada koormust. Mõõte ja lõigatavaid kontuure ei tohi kiiruse nimel kaotada. |
| Arvutuse ajapiir | Piirab otsingu kestust | Lühem otsing jõuab kiiremini lõpptulemuseni, kuid võib jätta halvema paigutuse. Pikem otsing võib säästa lehti, kuid paremat tulemust ei saa lubada iga töö jaoks. |
| Valitud detailide ümberarvutus | Töödeldakse väiksemat sisendit | Võimaldab väikest parandust kiiremini proovida. Tulemus sisaldab sel juhul ainult valitud detaile, mitte automaatselt ülejäänud töö varasemat paigutust. |
| Protsessi prioriteet | Mõjutab CPU aja jagamist teiste programmidega | Madalam prioriteet jätab arvuti teisteks töödeks reageerivamaks. „Normal” võib koormatud arvutis anda rohkem CPU aega; see ei muuda mootorit ennast kiiremaks. |
| Eelvaate ümberjoonistamise vahe | Vähendab UI ümberjoonistamisi | Harvem joonistamine jätab rohkem aega arvutusele, kuid pilt uueneb harvem. |
| Graafikakaart | Aitab WPF-i/brauseri eelvaadet kuvada | Selles programmis graafikakaart nestingut ei arvuta. Tarkvaraline joonistamine võib aidata draiveri/kaugtöölaua probleemidel, kuid pole tavaliselt kiirusevalik. |
| Ühiste andmete vahemälu veebis | Muutumatud masina-/materjaliandmed jäävad mällu | Sama konfiguratsiooni ei parsita iga päringuga uuesti. Andmete versiooni muutudes tehakse uus hetktõmmis. |

Varasemalt lisatud kiirust mõjutavad ühendused: brauseri avamisel jäetakse töölaua andmebaasi/teenuste alglaadimine vahele; serveri nestingule antakse nüüd sama jõudlusseadistuse mälu-, prioriteedi- ja afiinsuspiirid. Arvutusvalemeid ei muudetud; 2.7.25 lisab eespool kirjeldatud kohaliku paigutuse parandamise katse. **Kiiruseprotsenti ei lubata: uut versiooni pole Windowsis päristöödega mõõdetud.**

## Mõõda sama tööga

Võrdle sama DXF-i, koguseid, masinat, materjali/paksust, leheformaate, servavaru/vahet, hinnastamise üldseadeid ning ajapiiri. Kirjuta üles impordiaeg, esimese paigutuse aeg, lõppaeg, kasutatud lehtede arv ja tipumälu. Tee kordus sama koormusega. Brauseris näidatud peaarvuti arvutusaeg ei sisalda kõiki võrgu või ootejärjekorra viivitusi.

## Kontrollimise seis

Süntaks/XML ja frontend-loogika kontrollid on tehtud. Lisatud .NET test kontrollib 0 režiimi, ise seatud koondpiiri, eelarve ühekordset piiramist ja Windowsis eraldi protsessis tööobjekti tegelikku olemasolu. Windowsi/.NET keskkond puudub siin, seega native mälupiiri test, käivitusvaliku päris aken ja tootmiskoormus tuleb Windowsis läbi proovida (`KONTROLLI_WINDOWS.cmd`).

Microsofti tehniline alus: [Windowsi tööobjekti mälupiir](https://learn.microsoft.com/en-us/windows/win32/api/winnt/ns-winnt-jobobject_basic_limit_information), [tööobjektide pärimine](https://learn.microsoft.com/en-us/windows/win32/procthread/job-objects).

## 2.7.26 optimeerimine

Kuni viie hõreda füüsilise lehe detailidele proovitakse ühe lehe võrra väiksemat koopiapiiri ja eraldi lubatud püstiseid nurki. See on piiratud alamülesanne, mitte kogu tellimuse iga võimaliku paigutuse läbimine. Vähemalt 12 s grupieelarvel reserveeritakse 25% põhiajast (kuni 30 s), et üldotsing ei kulutaks kogu aega ära. Kogu senist grupi tähtaega ei pikendata. Uus paigutus peab säilitama kõik kogused ja tootmisreeglid ning parandama eesmärki; varasem parem täielik tulemus jääb alles. Väga lühike ajapiir võib paranduse otsimise võimalust vähendada. Päris tööde kvaliteet ja ajakulu vajavad Windowsis mõõtmist.
