# Vestlused Lehemeistris

Alates versioonist 1.16.0 on postkast ja vestlused ühes kohas. Windowsis avab selle päise nupp **Vestlused**, NAS-i veebis leht **Vestlused**. Vasakul ribal vali vaade, keskel on loend, paremal avatud vestlus. Kitsal ekraanil näidatakse korraga loendit või vestlust. Vestluse juures on vahelehed **Vestlus** ja **Manused**; Windowsis ka teemade loend (**Teemad**, kanalil **Arutelud**).

## Vaated

- **Vestlused** – nagu sõnumiäpis: inimesed, rühmad ja kanalid. Loendi saab piirata lugemata, rühmade, kanalite või lahendamata vestlustega.
- **Postkast** – nagu e-post: iga teema koos vastustega on üks kiri. Kaustad on **Saabunud**, **Saadetud** ja **Arhiiv**.
- **Joonised** – kõik jooniste, failide ja painutustega teemad.
- **Tärniga** – sõnumid, mille oled tärniga märkinud.
- **Ettepanekud** – parandusettepanekud programmeerijale (näeb administraator).

Uue vestluse alustamisel vali üks inimene, mitu inimest (rühm) või kanal. **Mina (märkmed)** on ainult sulle nähtavad märkmed.

## Sõnumid

- **Enter** saadab, **Shift+Enter** teeb uue rea.
- Faili saab lisada nupuga, lohistada aknasse või kleepida pildina lõikelaualt. Ühes sõnumis on kuni 10 faili, iga fail kuni 100 MB, tekst kuni 8000 baiti (umbes 8000 tavalist tähte, õ, ä ja kirillitsa puhul vähem).
- Sõnumi menüüst (parem klõps või «…») saad vastata, edastada, kopeerida, lisada reaktsiooni või tärni, muuta olekut ja kustutada. Vastus näitab tsiteeritud sõnumit, millele klõps viib algse juurde.
- Edastada saab inimesele, rühmale või kanalile, soovi korral koos manustega.
- Kustutamine eemaldab sõnumi ainult sinu postkastist. Teistel jääb see alles. Kui tahad hiljem uuesti näha, vali arhiveerimine.

## Vestluse seaded

Vestluse menüüst saab selle **üles kinnitada**, **vaigistada** (heli ja märguanne jäävad ära), rühma **osalejaid** lisada, arhiveerida või kustutada. Uus osaleja näeb sõnumeid alates lisamisest. Heli saab vasaku riba kellukesega kogu programmis välja lülitada.

## Joonised ja painutus

- Manustatud joonise, pildi või PDF-i eelvaade avaneb sõnumis; klõps avab suurema vaate (rullik suurendab, lohistamine nihutab, topeltklõps taastab).
- Küsimuse saab lisada joonisele märgitud kohaga (Windows).
- Pingiseadistusega jagatud töö näitab sõnumis, kas seda saab teha või mis on probleem. Windowsis on täpsed andmed vahelehel **Painutuse andmed**, kust töö saab avada programmis; veebis avanevad need nupust **Näita andmeid**, avamiseks kasuta Windowsi programmi.

## Kanalite haldamine

Ava NAS-i veebis **Haldus → Vestluskanalid**. Loo kanal, näiteks „Tootmine“. Seejärel võid lisada alamteemad „Joonised ja mõõdud“ ning „Materjalid“. Mõlemal tasandil saad lubada kõik aktiivsed kasutajad või valida liikmed nimekirjast. Alamteema ligipääs eeldab ka kanali ligipääsu.

Valik **Sulge uute sõnumite saatmine** jätab senise arutelu liikmetele loetavaks. Kanali sulgemine peatab saatmise ka selle alamteemades. Haldusõigus lubab muuta kanalite seadeid. Piiratud kanali sisu avamiseks peab ka administraator olema lubatud kasutajate hulgas.

## Õigused ja NAS

- Administraator saab kasutajate ja rühmade lehel otsustada, kas kasutajal on **Vestlused** lubatud.
- Lugemismärgid, „kirjutab…“, võrgusolek, reaktsioonid, tärnid, kinnitamine, vaigistamine ja painutuse kaart vajavad NAS-i veebipaketti 1.16.0. Vanema serveriga saab sõnumeid saata ja lugeda, kuid neid lisasid ei ole.

## Paigutuse lähtekohad

Teamsi kanalid annavad eraldi koha püsivatele tööteemadele ja lubavad liikmespõhist nähtavust. [Microsoft Teamsi kanalite ülevaade](https://learn.microsoft.com/en-us/microsoftteams/teams-channels-overview)

WhatsApp Communities koondab seotud rühmad ühte kohta. Lehemeistris on selleks kanal koos alamteemadega. [WhatsApp Communities](https://www.whatsapp.com/communities)

Slack eristab kõigile avatud tööalasid ja valitud liikmetega kanaleid. Lehemeistris valib administraator selle nähtavuse NAS-i halduses. [Slacki kanalite ülevaade](https://slack.com/help/articles/360017938993-What-is-a-channel)

Slacki lõimed hoiavad vastused algse arutelu juures. Lehemeistris jääb selle juurde ka joonis. [Slacki lõimed](https://slack.com/help/articles/115000769927-Use-threads-to-organize-discussions)

WhatsAppi filtrid paigutavad kiirvalikud vestluste loendi kohale. Lehemeistris on samas kohas otsing ja filtrid. [WhatsAppi vestlusfiltrid](https://blog.whatsapp.com/find-messages-faster-with-chat-filters)

Zulip eristab tööteema vestlusest. Mattermost hoiab lugemata lõimed eraldi valikus ning Rocket.Chat avab lõime koos selle failidega. Lehemeistris on nende põhjal teemad, lugemis- ja lahendusoleku filtrid ning eraldi manuste vaade. [Zulip](https://github.com/zulip/zulip) · [Mattermost](https://github.com/mattermost/mattermost) · [Rocket.Chat](https://github.com/RocketChat/Rocket.Chat)
