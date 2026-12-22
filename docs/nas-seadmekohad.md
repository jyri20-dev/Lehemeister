# Lehemeisteri seadmekohad NAS-is

Alates versioonist **1.13.68** saab tavakasutaja vaikimisi kasutada korraga üht aktiivset seadet. Administraatorite kontod on piiranguta. Piirang kehtib Lehemeistri NAS-i sisselogimisele.

## Kasutaja

Kui teises seadmes sisselogimisel kuvatakse „Kõik seadmekohad on kasutusel“, logi kõigepealt vanas seadmes välja. Windowsis ava oma nime menüü, vali **Vaheta kasutajat…** ja sulge sisselogimisaken, kui selles arvutis enam tööle ei jää. Veebis vajuta **Logi välja**. Uue seadme saab seejärel sisse logida. Kui vana seade pole kättesaadav, saab administraator koha vabastada.

Windowsi programm tuvastab seadme Windowsi paigalduse järgi. Veebis tuvastab NAS brauseriprofiili küpsise järgi. Windowsi programm ja veebiprofiil on kaks seadmekohta ka samas arvutis. Sama veebiprofiili vahelehed kasutavad üht kohta.

## Administraator

1. Ava NAS-i veebivaates **Haldus → Kasutajad**.
2. Vali kasutaja juures **Muuda**, sisesta seadmekohtade arv ja salvesta.
3. Koha vabastamiseks ava kasutaja veerus **Seadmekohad** loend **Aktiivsed seadmed** ning vali seadme juures **Deaktiveeri**.

Kui soovid kohtade arvu vähendada alla kasutusel olevate kohtade arvu, vabasta esmalt üleliigsed kohad. Deaktiveerimine lõpetab valitud seadme seansid ja vaba koha saab kohe teises seadmes kasutada. Võrgus olev veeb või Windowsi programm kontrollib seanssi umbes kord minutis. Tavakasutaja varasem NAS-i seanss võib uuenduse järel vajada ühekordset uut sisselogimist.

Windowsi olemasolev võrguühenduseta kasutusperiood kehtib varem selles seadmes kinnitatud kontole. Ühenduseta seadmesse jõuab deaktiveerimise teade alles ühenduse taastumisel. Seadmekohtade arv säilib NAS-i kasutajate varukoopias. Aktiivsed seansid varukoopiasse ei lähe.
