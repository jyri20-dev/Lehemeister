# Agentide ülevaatus ja järgmised täiendusvõimalused

Kolm sõltumatut agenti uurisid keelemärkide lugejat, CAD-geomeetria säilimist ning töövoo täiendusvõimalusi. Kontrollid tehti eraldi ajutiste näidisfailidega, põhikoodi muutis põhiagent.

## Versioonis 1.0.8 parandatud juhtumid

- Positsiooninime ja numbrilise väärtuse osaline lugemine (`2-ABC` → `2`, `2/5` → `2`).
- Vigase selgesõnalise koguse/paksuse kadumine kehtiva alternatiivse märke kõrval.
- Paksuse ümardamine kolme kümnendkohani ja tollimärke ekslik käsitlemine millimeetrina.
- Kombineeritud Unicode-tähtede erinev käsitlemine.
- Ainult augu eksport, kui LINE/ARC-väliskontuur paikneb teisel kihil.
- Positsioonideta osaline eksport segajooniselt, mis sisaldab ka PART_NAME-märkeid.

Nende juhtumite jaoks on regressioonikontrollid. LINE/ARC-kontuurid arvestatakse nüüd kihi valiku tõendina; mitme kontuurikihi puhul keeldutakse endiselt puudulikust ekspordist.

## Uuritud järgmised täiendused — veel teostamata

1. **Andmete ühendamine sama lahtri eraldi tekstikastidest.** Positsioon, kogus ja paksus võivad CAD-is olla eri TEXT/MTEXT-objektid. Lahter tuleb leida enne andmete ühendamist ning säilitada vastuolude kontroll. Vormindatud teksti töötlemise võrdluseks sobivad netDxf-i [MText.PlainText](https://github.com/haplokuon/netDxf/blob/master/netDxf/Entities/MText.cs) ja ezdxf-i [MTextParser](https://github.com/mozman/ezdxf/blob/master/src/ezdxf/tools/text.py).
2. **LINE-objektidest joonistatud tabelilahtrid.** Praegune raamileidja nõuab ristkülikukujulist suletud LWPOLYLINE-i. Sama väljanägemisega LINE-ruudustiku lahtrite leidmiseks on kasulikud ezdxf-i [edgeminer](https://github.com/mozman/ezdxf/blob/master/src/ezdxf/edgeminer.py) ja [edgesmith](https://github.com/mozman/ezdxf/blob/master/src/ezdxf/edgesmith.py) algoritmid. See ei tohiks muuta lõikekontuure.
3. **Tuvastamise tõenditega detaili eelvaade.** Peatabeli valitud rea jaoks saaks näidata algteksti, tuvastatud väärtusi, lahtripiire ja valitud kontuure. Puhastaja olemasolevat `ContourCanvas`-t saab kasutada alusena.

netDxf ja ezdxf on [MIT](https://github.com/haplokuon/netDxf/blob/master/LICENSE) [litsentsiga](https://github.com/mozman/ezdxf/blob/master/LICENSE). Allikad uuriti võrdluseks; nende algoritme selles muudatuses ei kopeeritud ega lisatud rakenduse sõltuvuseks. ezdxf-i kasutatakse sõltumatutes kontrollides, rakenduse CAD-koodi teostus jääb Visual Basicusse.

STEP-mootori asendamiseks põhjust ei leitud. Olemasolev XCAF-teostus säilitab määratluste ja esinemiste nimed eraldi, nagu kirjeldab [OpenCascade XDE juhend](https://github.com/Open-Cascade-SAS/OCCT/blob/master/dox/user_guides/xde/xde.md).
