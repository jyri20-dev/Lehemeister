# Joonise keelemärkide tuvastamine

Tuvastatakse konkreetsed märksõnad, mitte ei tõlgita kogu joonist. Suur- ja väiketähed ei mõjuta tuvastamist. Positsiooni ees võib olla `nr.`, `no.`, `№` või `#`, eraldajaks koolon või võrdusmärk. Toetatakse ka DXF-i Unicode-koodidega ja kombineeritud tähemärkidega teksti.

| Keel | Positsiooni näide | Koguse näide | Paksuse näide |
| --- | --- | --- | --- |
| Eesti | `Positsioon nr. 2`, `Pos 2` | `Kogus=2`, `2 tk`, `2 tükki` | `Paksus=5`, `S=5` |
| Vene | `Позиция №2`, `Поз.2`, `Позиц.2` | `Количество=2`, `Кол-во=2`, `2 шт.` | `Толщина=5`, `Толщ.=5`, `С=5` |
| Inglise | `Position No. 2`, `Pos 2` | `Quantity=2`, `Qty=2`, `2 pcs`, `2 pieces` | `Thickness=5` |
| Saksa | `Position Nr. 2`, `Pos 2` | `Menge=2`, `Anzahl=2`, `2 Stk.`, `2 Stück` | `Dicke=5`, `Stärke=5` |
| Soome | `Positio 2`, `Pos 2` | `Määrä=2`, `2 kpl` | `Paksuus=5`, `Vahvuus=5` |
| Rootsi | `Position 2`, `Pos 2` | `Antal=2`, `2 st` | `Tjocklek=5` |
| Läti | `Pozīcija 2`, `Poz.2` | `Daudzums=2`, `Skaits=2`, `2 gab.` | `Biezums=5` |
| Leedu | `Pozicija 2`, `Poz.2` | `Kiekis=2`, `2 vnt.` | `Storis=5` |
| Poola | `Pozycja 2`, `Poz.2` | `Ilość=2`, `2 szt.` | `Grubość=5` |
| Ukraina | `Позиція 2` | `Кількість=2` | `Товщина=5` |

Koolon, võrdusmärk ja pikemate märksõnade puhul tühik sobivad väärtuse eraldamiseks. `S` ja vene `С` nõuavad koolonit või võrdusmärki, et näiteks terasemarki `S 355` ei peetaks paksuseks. ASCII-asendusmärgid nagu `Maara`, `Staerke`, `Ilosc` ja `Grubosc` on samuti toetatud. Paksus võib olla koma või punktiga kümnendarv ning lõpus võib olla `mm` või `мм`. Tolli, sentimeetri või meetri märget ei teisendata automaatselt millimeetriks, vaid see annab vea.

Positsiooni tunnus on numbriline, võib sisaldada numbrilisi osi eraldajatega `/`, `-`, `_` või `.`, ning lõpus võib olla üks täht. Näited: `2`, `02/16`, `02-16A`, `2Ä`. Kaldkriips asendatakse väljundnimes sidekriipsuga. Keerulisemat toetamata tunnust, näiteks `2-ABC`, ei lühendata automaatselt `2`-ks.

Positsioon ja kogus peavad olema samas TEXT/MTEXT-objektis. Paksus võib olla seal või sama tabeliveeru päises. Tabelilahtri leidmine ja geomeetria reeglid on samad mis senises positsioonirežiimis; ainult uue märksõna olemasolu ei tee iga joonise paigutust toetatuks. Eraldi tekstikastides olevate andmete ühendamine on järgmise täienduse ettepanek.

Mitmekordsed eri keelte märked peavad andma sama väärtuse. `Kogus=2 Quantity=3`, `Paksus=5 Толщина=6` või `Positsioon 2 Поз.3` annavad vea. Vigast selgesõnalist väärtust, nt `Kogus=abc`, ei jäeta kehtiva `2TK` märke kõrval tähelepanuta. Puuduvat kogust ei oletata üheks. Paksuse kümnendkohti ei ümardata kolme kohani.

`PART_NAME` vormingus jääb detaili nime võtmesõna `PART_NAME`-ks, koguse ja paksuse jaoks saab kasutada tabelis toodud sõnu. PART_NAME- ja positsioonivormingu segu mudeliruumis ei ekspordita osaliselt: mõlemad vormingud tuleb enne töötlemist eraldada. Paberiruumi infotekst ei vali mudeliruumi tuvastamisrežiimi.

`PositionRegression.vb` kontrollib 33 keele- ja kirjapildinäidet, sõnapiire, Unicode'i, täpsust, ühikuid ja vigaseid/vastuolulisi väärtusi. `Regression.vb` kontrollib sama lugejat PART_NAME-vormingus. Ka mõlemad algsed kasutaja näidisjoonised läbivad ekspordi- ja sõltumatu geomeetriakontrolli.

Alates versioonist 1.4.0: kui paksust ei ole (ka tühi `THICKNESS=` või `PAKSUS=` rea lõpus), salvestatakse detail kausta `Paksuseta`; paksust ei oletata. Märksõna on tühi ainult siis, kui talle ei järgne arv: kui väärtus on järgmisel real (`THICKNESS=` ja uuel real `5`, MTEXT-is `THICKNESS=\P5`), on paksus 5 nagu varem; kui järgmine rida on teine väli (`THICKNESS=\PQUANTITY=2`), on paksus puudu. Vigane, vastuoluline või vale ühikuga paksus annab endiselt vea. Positsioonitabelis annab vigane või vastuoluline `S=` veerupäis (nt `S=0`, `S=6 S=10`) vea, mitte paksuseta positsiooni.
