# PDF-i ja DXF-i arenduskontroll

Windowsi rakendus loeb PDF-i PdfPigiga ning DXF-i netDxf-iga. Sõltumatu arenduskontroll kasutab PDF-i teksti ja vektorobjektide lugemiseks pdfplumberit ning DXF-i struktuuri kontrolliks ezdxf-i. PNG-eelvaade kasutab PDFiumi ja Pillow’d. Kõik allolevad Python-paketid saab paigaldada koos arenduskontrolliga.

## Paketid ja litsentsid

| Pakett | Litsents | Kasutus |
| --- | --- | --- |
| pdfplumber 0.11.11 | MIT | PDF-i sõnad, jooned, ristkülikud, kõverad ja pildid. [Litsents](https://github.com/jsvine/pdfplumber/blob/stable/LICENSE.txt) |
| pdfminer.six | MIT | pdfplumberi PDF-i lugemise alus. [Litsents](https://github.com/pdfminer/pdfminer.six/blob/master/LICENSE) |
| pypdfium2 | Apache-2.0 või BSD-3-Clause | PDF-lehe rasterdamine PNG-eelvaates. PDFiumi binaarpaketiga kaasnevad kolmandate osapoolte litsentsid. [Litsentsid](https://pypi.org/project/pypdfium2/5.15.2/) |
| Pillow | MIT-CMU | Rasterpildi töötlemine ja PNG salvestamine. [Litsents](https://pillow.readthedocs.io/en/stable/about.html#license) |
| charset-normalizer | MIT | Märgikodeeringute tuvastamise teek, mille paigaldab pdfminer.six. [Litsents](https://github.com/jawah/charset_normalizer/blob/master/LICENSE) |
| cryptography | Apache-2.0 või BSD-3-Clause | Krüptograafiatoe annab pdfminer.six-ile. [Litsents](https://cryptography.io/en/latest/license/) |
| ezdxf 1.4.5 | MIT | DXF-i sõltumatu lugemine, objektide loendus ja struktuuriaudit. [Litsents](https://github.com/mozman/ezdxf/blob/master/LICENSE) |

Pythoni tööriist paigaldatakse arenduskeskkonda. Windowsi rakenduse pakett sisaldab .NET-i teeke. Kui arendustööriista kunagi levitatakse koos sõltuvustega, tuleb säilitada nende litsentsitekstid ja teated, sealhulgas PDFiumi kolmandate osapoolte teated. PyMuPDF on eraldi AGPL-i või tasulise kommertslitsentsiga. [PyMuPDF-i litsents](https://pymupdf.readthedocs.io/en/latest/about.html#license-and-copyright)

## Käivitamine

```powershell
python -m pip install -r DxfSorter.Checks/requirements-drawing-audit.txt
python DxfSorter.Checks/audit_drawing.py "joonis.pdf" --page 1 --preview "eelvaade.png"
python DxfSorter.Checks/audit_drawing.py "väljund.dxf"
```

Kontroll väljastab PDF-lehe objektide või DXF-i olemite loenduse JSON-ina. DXF-i auditi parandustest ja vigadest annab märku ka väljumiskood 1. DXF-i avamine ja audit jätavad lähtefaili puutumata.

## Mõõdistatud vaadetega tootmis-PDF

Kui „Ava joonis“ leiab vektor-PDF-ist lehtmetalli nurgatempli, eraldab Lehemeister
tumedad detailijooned sinistest mõõtjoontest. Paberi mõõtkava tuletatakse
mõõtjoonte pikkustest ja mõõduarvudest. Paksus ja materjal loetakse nurgatemplist.
Kui failinimes on teine materjalitähis, kuvatakse see protokollis.

Tasapinnalise ristkülikplaadi tuvastamiseks peavad kaks mõõtu ja paksust näitav
külgvaade klappima. Ringavad taastatakse ka lühikestest vektorjoontest ja
joonisel mõõdistatud läbimõõt võetakse kasutusele, kui see klapib geomeetriaga.
Plaadist saab salvestada lõike-DXF-i ja tahke STEP-i.

Lihtsa mitme paindega profiili puhul peavad lõike välismõõdud ja eestvaate
pikkus vastama mõõdustusele. Nurgad ja siseraadiused tuletatakse lõikest.
Detail avaneb Painutuses samal kujul kui STEP-ist avatud detail ning kasutab
sama tööriistade, pinnalaotuse ja pingi ekspordi loogikat. Kontrolli enne
eksporti painde suunda ja tööriistade valikut.

Katkestatud vaade, vaates kattuvad sälgud või paindetsooni läbivad avad võivad
vajada algset STEP-i või lahtilaotuse DXF-i koos PDF-iga. Senine märgitud
paindejoontega PDF-i import töötab endiselt.
