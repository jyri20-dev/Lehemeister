# GitHubi projektid DXF-sorteerija täiustamiseks

Vaadatud 8. oktoobril 2026. Uuritud on allpool lingitud hoidlate README-faile ning ezdxf-i kontuurimooduleid. See on valik sobivaid projekte, mitte kogu GitHubi otsing.

| Projekt | Milleks sobib | Kasutus meie programmis |
| --- | --- | --- |
| [netDxf](https://github.com/haplokuon/netDxf) | .NET DXF-lugemine ja kirjutamine; loob objektitunnused, kihitabelid ja CAD-seosed | Kasutusel alates 1.0.2: iga detaili jaoks uus AutoCAD 2000 DXF, lähteobjektide kloonimine ning taasavamise kontroll. MIT litsents on kaasas. |
| [ezdxf](https://github.com/mozman/ezdxf) | Sõltumatu DXF-audit, geomeetria, kontuuride ühendamine, joonise renderdamine | Kasutusel arenduskontrollis: kõik 90 väljundit loetakse uuesti, audit ei tohi vajada parandusi ning geomeetria võrreldakse algjoonisega. Kasutaja Windowsi programmi jaoks Pythonit ei nõuta. |
| [LibreCAD](https://github.com/LibreCAD/LibreCAD) | Valmis 2D CAD-programm; DXF-vaade ja PNG/PDF/SVG eksport | Eeskuju detaili eelvaate ja visuaalse kontrolli jaoks. Koodi ega sõltuvust pole projekti kopeeritud. |
| [IxMilia.Dxf](https://github.com/IxMilia/Dxf) | Alternatiivne .NET DXF-lugeja ja kirjutaja | Uuritud võrdluseks. README hoiatab AutoCADi rangemate nõuete ning mõne objekti ekspordipiirangute eest. Praegu teist kirjutamisteeki juurde ei lisata. |

## Juba rakendatud

1. Vana pooliku lähtefaili kopeerimise asemel terviklik uus DXF-dokument. netDxf-i juhend kinnitab, et `DxfDocument` haldab vajalikke tabeleid ise.
2. Iga loodud faili taasavamise kontroll enne eduka ekspordi kinnitamist.
3. Teise teegiga sõltumatu audit ja koordinaatide, kaarte, ringide ning polüjoonte võrdlus.
4. Väljundi vaate keskendamine detailile, et kaugel algpunktist asuv detail oleks avamisel nähtav.

## Järgmised põhjendatud täiendused

- **Täpsem kontuuride sidumine.** [edgeminer](https://github.com/mozman/ezdxf/blob/master/src/ezdxf/edgeminer.py) eristab ühendatud ahelaid, suletud silmuseid ja harunevaid sõlmi. [edgesmith](https://github.com/mozman/ezdxf/blob/master/src/ezdxf/edgesmith.py) seob CAD-objekte nende servadega. Meie praegune ristkülikute meetod tuleks asendada suletud kontuuri ja selle sisemuse kontrolliga. See aitab lähestikku ja keerukalt paigutatud detailide puhul.
- **Valitud detaili eelvaade.** Tabelirea valimisel näidata selle kontuuri, auke ja seotud infoteksti. Vigane tekstiseos oleks nähtav enne eksporti. LibreCADi DXF-vaatur ja ezdxf-i `drawing` lisamoodul on sobivad eeskujud.
- **Korduvate detailide võrdlemine.** Võrrelda sama nimega detailide geomeetriat ning anda kasutajale valik identsete jooniste ühendamiseks. Koguseid ei tohi vaikimisi liita, sest lähtejoonise korduv silt ei tõesta täiendavat tellimuskogust.

Need kolm täiendust on ettepanekud; neid ei ole versioonis 1.0.2 veel rakendatud. Uute toetatud objektide (INSERT, SPLINE, kõver polüjoon) lisamine vajab samuti eraldi eraldamis- ja geomeetriateste. Teegi lugemisvõime üksi ei taga, et meie sorteerija need õigesti jagab.
