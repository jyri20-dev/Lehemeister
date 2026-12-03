# Painutuse pingid ja paindetabelid

Ava painutusaknas **Seaded → Painutuspingid ja paindetabelid…**. Vali nimekirjast tootja ja pink. **Pingi andmed** sisaldab jõupiiri ja tööpikkust. **Pingi paindetabelis** saab muuta, lisada ja eemaldada mahaarvamise ridu. Nurk on kõrvalekalle sirgest. Täisnurk sisestatakse 90°-na. Bystronicu pingil toob **Lisa BySofti lähteread** painutusaknas valitud materjali ja paksuse read pingi muudetavasse tabelisse, jättes olemasolevad read alles.

Pingi rida sobitatakse materjali, paksuse, V-ava, matriitsi ja templi raadiuse ning paindenurga järgi. Käsitsi muudetud rida saab kasutada järgmisest arvutusest. Sama detaili kinnitatud tulemus jääb eelistatuks. Xpert 150 algtabel tuleb pingi mõõteandmetest. Xpert 320 ja Xpert 150 kasutavad puuduva sobiva rea korral BySofti alusandmeid. Teise tootja pingil kuvatakse puuduva tabelirea korral arvutuslik hinnang.

**Lisa pink** loob eraldi profiili. Näiteks TRUMPF-i pingi puhul sisesta tootja, pingi kordumatu nimi ja selle pingi dokumentatsioonist pärit piirid. Olemasolevat nime kasutatakse kinnituste ja töökoja reeglite sidumiseks. Uue pingi kokkupõrkekontroll sõltub eraldi mudeli olemasolust. Tööriistade mõõdud tulevad programmi praegusest tööriistakogust.

Seaded salvestatakse andmekausta faili `painutus_pingid.json`. Enne iga uuendust tehakse eelmisest seisust kuupäevaga varukoopia alamkausta `varukoopiad`. Esimese salvestuse varukoopia sisaldab programmi algseadeid. **Ava varukoopia…** laadib versiooni aknasse ülevaatamiseks. **Salvesta** taastab selle andmebaasis ja varundab vahetult enne taastamist kehtinud seisu. Need on kohalikud töökoja andmed.

## Xpert 320 BySofti andmebaas

**Seaded → Impordi Xpert 320 BySofti ZIP…** avab BySofti kaustadega ZIP-i ja salvestab selle kohalikuks lähtefailiks. Xpert 320 valikul kasutatakse selle paketi paindetabeleid, tööriistade mõõte ja kontuure. Uue paketi import varundab varasema lähtefaili alamkausta `varukoopiad`.

Paindetabeli parandamiseks vali painutusaknas materjal ja paksus. Ava pingi paindetabel, vali **Lisa BySofti lähteread**, muuda soovitud mahaarvamist ja salvesta. **Seaded → Ekspordi Xpert 320 BySofti ZIP…** kirjutab eraldi ekspordifaili samade kaustade, failinimede ja BySofti failivorminguga. Rakendatakse olemasoleva võtmega käsitsi muudetud read. Kui mõnel käsitsi lisatud real puudub lähtefailis vaste, kuvab eksport selle teate enne sihtfaili muutmist. Muutmata ekspordi sisu on originaaliga baidi täpsusega sama.

Programm loeb uuesti eksporditud faili. Füüsilise pingi importi tuleb eraldi kontrollida BySoftis või pingi juhtprogrammis.
