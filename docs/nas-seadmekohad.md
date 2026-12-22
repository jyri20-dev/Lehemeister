# Lehemeisteri seadmekohad NAS-is

Alates versioonist **1.13.68** saab tavakasutaja vaikimisi kasutada korraga üht aktiivset seadet. Administraatorite kontod on piiranguta. Piirang kehtib Lehemeistri NAS-i sisselogimisele.

## Kasutaja

Kui teises seadmes sisselogimisel kuvatakse „Kõik seadmekohad on kasutusel“, logi kõigepealt vanas seadmes välja. Windowsis ava oma nime menüü, vali **Vaheta kasutajat…** ja sulge sisselogimisaken, kui selles arvutis enam tööle ei jää. Veebis vajuta **Logi välja**. Uue seadme saab seejärel sisse logida. Kui vana seade pole kättesaadav, saab administraator koha vabastada.

Üks arvuti on üks seadmekoht (alates 1.13.89). Windowsi programm tuvastab arvuti Windowsi paigalduse järgi. NAS tunneb sama konto sama arvuti ära ka kehtiva seansi, kohtvõrgu aadressi ja Windowsi arvuti nime järgi. Seetõttu jagavad sama arvuti Windowsi programm ja brauser üht kohta ning pärast programmi uuendust uuesti sisse logida ei ole vaja. Väljalogimine lõpetab ainult selle programmi või brauseri seansi, **Vabasta koht** kõik selle arvuti seansid.

## Administraator

1. Ava NAS-i veebivaates **Haldus → Kasutajad ja litsentsid**. Konto real näed kasutatud kohtade arvu ja seadmete nimesid.
2. Ava konto ning vali **Halda kontot → Muuda kontot ja kohti**. Sisesta seadmekohtade arv ja salvesta.
3. Koha vabastamiseks vali vastava seadme juures **Vabasta koht**.

Kui soovid kohtade arvu vähendada alla kasutusel olevate kohtade arvu, vabasta esmalt üleliigsed kohad. Deaktiveerimine lõpetab valitud seadme seansid ja vaba koha saab kohe teises seadmes kasutada. Võrgus olev veeb või Windowsi programm kontrollib seanssi umbes kord minutis. Varasema versiooni seanss seotakse arvutiga esimesel käivitamisel küsimata.

## Windowsi litsentsikontroll

Programm kontrollib litsentsi igal käivitamisel. NAS kinnitab litsentsi kehtivuse uuesti, kui seade on ettevõtte kohtvõrgus. Kui viimasest kinnitamisest on möödunud 15 päeva, kuvab programm meeldetuletuse ja proovib NAS-i võrguühenduse puudumisel vähemalt kord päevas uuesti. 30 päeva möödudes tuleb töö jätkamiseks litsents kohtvõrgus kinnitada. Käsitsi kontrolli saab teha oma nime menüüst nupuga **Kontrolli litsentsi**.

Võrguühenduseta kasutusperiood kehtib varem selles seadmes kinnitatud kontole. Ühenduseta seadmesse jõuab deaktiveerimise teade alles ühenduse taastumisel. Seadmekohtade arv säilib NAS-i kasutajate varukoopias. Aktiivsed seansid varukoopiasse ei lähe.
