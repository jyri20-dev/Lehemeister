# Miks puhastaja andis valesid detaile

Kontrollitud kaust: `E:\Puhastamata joonised`, neli DWG-faili.

Senine puhastaja leidis suletud kontuurid ja valis need kõik. Tehnilisel joonisel on suletud kujundeid ka leheraamis, kirjanurgas, külgvaadetes ja avade mitme läbimõõdu kujutistes. Need pole kõik eraldi lõigatavad detailid. Kogu komplekti vanemkontuuri/augu seoste põhjal jaotamisel võis raam muutuda detailiks ning päris detailid hoopis avadeks või saarteks. Kontuuride arv ei ole detailide arv.

## Parandus

Puhastaja tuvastab suure peaaegu täidetud ristkülikulise paberiraami, mille proportsioon on ligikaudu √2 ning mis ümbritseb mitut kontuuri. Sellise raamiga joonisel eemaldatakse raam kandidaatide hulgast ning vaikimisi valitakse suurim sisemine põhivaate kandidaat koos avade kandidaatidega. Kirjanurk ja kõrvalvaated jäävad valimata. Peaaegu kattuv sisemine põhikontuur ei muutu kogu detaili suuruseks auguks. Kontsentriliste ava kujutiste puhul pakutakse sisemist kontuuri; seda tuleb kontrollida algjoonise järgi.

Tulemusrea pikk tehniline logi asendati lühikese detailide/valitud kontuuride kokkuvõttega. Algne diagnostika säilib analüüsiandmetes. Üksikpuhastaja eelvaates saab valikut parandada. Leheraam on eemaldatud, mistõttu seda ei lisata ka kogemata valitud detailina.

Katse: `21058739.dwg`, `21058740.dwg`, `21058760.dwg` ja `21058761.dwg` annavad igaüks ühe valitud põhivaate detaili. See kontrollib detailide loomist tegelikust valikust, mitte ainult toorkontuuride leidmist. Puhastaja sihtkomplekt: 160 läbitud kontrolli, 0 ebaõnnestumist. Programm ehitub vigadeta.

## Mis ei ole veel universaalselt lahendatud

- Põhivaate valik on geomeetriline soovitus. Mitme päris detailiga leht, muu kujuga raam või võrdse suurusega vaated võivad vajada käsitsi valikut.
- Kontsentrilised ringid võivad tähendada läbivat ava, süvist või puurimisastmeid. Ainult kontuuridest pole alati võimalik lõikamiseks vajalikku läbimõõtu kindlaks teha.
- Neis DWG-des ei saanud CAD-lugeja kõiki DIMSTYLE-kirjeid lugeda. Faili ühiku kasutamine ei tõenda, et mõõdu tekst ja geomeetria skaala ühtivad. Tegelik mõõt tuleb kontrollida; automaatset skaalat ei tuletata puudulikust mõõdustiilist.
- Suletud kontuuri olemasolu ei tõenda, et joonis on detaili õige laotus. Painutatud detaili külgvaade ja laotus võivad olla erinevad.

Varasem väide „kõik neli läbivad puhastuse” tähendas kontuuride leidmise ja detailide loomise tehnilist kontrolli. See ei tõendanud õige lõikevaate tuvastamist. Nüüd kontrollitakse lisaks üht valitud põhivaate detaili faili kohta; lõikegeomeetria täpsus ja mõõdud vajavad endiselt eelvaate kontrolli.
