Imports System.Globalization
Imports System.IO
Imports System.Text
Imports DxfSorter.Bending
Imports DxfSorter.Import

''' <summary>1.13.95 (kasutaja 22.12.2026: "vahepeal loeb, siis mingi uuendusega unustab"): PDF-joonise lugemine läbi sama funktsiooni,
''' mida kasutavad Windows ja veeb (PdfPartReader). Näidisjoonised tehakse siin (sünteetilised, kliendi andmeid pole): iga kord, kui
''' mõni joonisetüüp ei avane ja parandatakse, lisatakse siia tema näidis, et järgmine muudatus seda enam ei lõhuks.</summary>
Friend Module PdfReadingRegression
    Private Const HandNote As String = "Knife, left issue shown. Right issue bended opposite way."

    Private Sub Expect(condition As Boolean, message As String)
        If Not condition Then Throw New Exception("PDF-joonise lugemine: " & message)
    End Sub

    Public Sub Run()
        Dim root = Directory.CreateTempSubdirectory("lehemeister-pdf-lugemine-").FullName
        Try
            BentFlat(root, rotated:=False)
            BentFlat(root, rotated:=True)
            AnnotationDrawingAndHistory(root)
            Hands()
            FlatViewPairing(root)
            TitleBlockThicknessAndScales(root)
        Finally
            Directory.Delete(root, True)
        End Try
        Console.WriteLine("PASS: PDF-joonise lugemine (külgvaade + lahtilaotus, vasak/parem, pööratud leht; PDF + DXF: vaade pildina, pööratud ja teiselt poolt vaadatud DXF; lehe vaade pildi, joonte ja tekstiga; nurgatempli paksus ja mitu mõõtkava ühel lehel).")
    End Sub

    ' Külgvaade (180 + 70 mm, 30°, paksus 8, siseraadius 8) ja sama detaili lahtilaotus paindejoonega, mõõtkava 1:2, ilma DOWN/UP märketa.
    Private Sub BentFlat(root As String, rotated As Boolean)
        Dim suffix = If(rotated, "-pooratud", "")
        For Each item In {("naidis_vasak", HandNote, True), ("naidis_parem", HandNote, False), ("naidis", "", True)}
            Dim file = Path.Combine(root, item.Item1 & suffix & ".pdf")
            IO.File.WriteAllBytes(file, Sheet(item.Item2, rotated))
            Dim text = PdfImporter.PlainText(file)
            Dim facts = DrawingFacts.FromText(text)
            Dim reading = PdfPartReader.ReadPdfPart(file, facts, text)
            Dim name = Path.GetFileName(file)
            Dim result = reading.Result
            Expect(result IsNot Nothing, name & " ei avanenud. " & reading.Problem & " " & String.Join(" ", reading.Errors) & " " & facts.Describe())
            Expect(result.Marks.Count = 1, name & ": paindeid " & result.Marks.Count)
            Dim mark = result.Marks(0)
            Expect(Math.Abs(mark.Angle - 30) <= 0.5, name & ": nurk " & mark.Angle)
            Expect(Math.Abs(mark.Length - 80) <= 0.6, name & ": painde pikkus " & mark.Length)
            Expect(Math.Abs(result.Thickness - 8) <= 0.01, name & ": paksus " & result.Thickness)
            Expect(mark.Up = item.Item3, name & ": painde suund " & If(mark.Up, "üles", "alla"))
            Expect(result.Blank.Holes.Count = 2, name & ": avasid " & result.Blank.Holes.Count)
            Expect(result.Notes.Any(Function(n) n.Contains("pööratud")) = Not item.Item3, name & ": käe märkus " & String.Join(" / ", result.Notes))
        Next
    End Sub

    Private Sub AnnotationDrawingAndHistory(root As String)
        Dim original = Sheet(HandNote, rotated:=True, annotationOnly:=True)
        Dim leftPath = Path.Combine(root, "kirjadeta_vasak.pdf")
        Dim rightPath = Path.Combine(root, "kirjadeta_parem.pdf")
        File.WriteAllBytes(leftPath, original)
        File.WriteAllBytes(rightPath, original)
        Dim historyFolder = Path.Combine(root, "ajalugu")
        For Each file In {leftPath, rightPath}
            Dim text = PdfImporter.PlainText(file)
            Dim facts = DrawingFacts.FromText(text)
            Dim reading = PdfPartReader.ReadPdfPart(file, facts, text)
            Dim result = reading.Result
            Expect(result IsNot Nothing AndAlso result.Marks.Count = 1, "märkustega CAD-PDF ei avanenud")
            Expect(result.Thickness = 8 AndAlso facts.DrawingScale = 2, "paksus ja mõõtkava tuleb lugeda PDF-i märkustest")
            Expect(result.Marks(0).Up = (file = leftPath), "ühesuguse sisuga vasak ja parem vajavad eri paindesuunda")
            Expect(result.Blank.Holes.Count = 2, "CAD-PDF-i mõlemad avad peavad säilima")
            Dim blank = result.Blank
            Dim stepPath = Path.ChangeExtension(file, ".step")
            Expect(BentSolidStep.Write(stepPath, "Näidis", blank.Contour, blank.Holes, result.Marks.ToList(), result.Thickness, cutouts:=blank.Cutouts) > 0,
                   "märkustega PDF-ist peab saama painutatud STEP-i")
            Dim history As New PdfReadHistory(historyFolder, file)
            Expect(history.Previous() = "", "teise käe puhul algab eraldi võrdluskirje")
            Expect(history.Remember(blank, result.Marks, result.Thickness) = "", "esimene tulemus salvestub")
            Expect(history.Remember(blank, result.Marks, result.Thickness) = "", "sama avamistulemus sobib")
            Dim saved = history.Previous()
            result.Marks(0).Angle += 2
            Expect(history.Remember(blank, result.Marks, result.Thickness).Contains("erineb"), "muutunud nurk tuleb välja")
            Expect(history.Previous() = saved, "muutunud tulemus ei kirjuta varasemat üle")
        Next
    End Sub

    Private Sub Hands()
        Expect(PdfPartReader.ShownHand(HandNote) = "left" AndAlso PdfPartReader.ShownHand("Right hand shown, left mirrored.") = "right", "joonisel näidatud käsi")
        Expect(PdfPartReader.ShownHand("Left flange shown in section A-A.") = "", "ilma vastupidise detaili märketa suunda ei muudeta")
        Expect(PdfPartReader.FileHand("603_parem.pdf") = "right" AndAlso PdfPartReader.FileHand("603 VASAK.pdf") = "left" AndAlso
               PdfPartReader.FileHand("bright-leftover.pdf") = "", "käsi failinimest")
    End Sub

    ' ---- näidisleht (A4 rõhtpaigutus, ainult vektorjooned ja tekst) ----------------------------------

    Private Function Sheet(note As String, rotated As Boolean, Optional annotationOnly As Boolean = False) As Byte()
        Const t As Double = 8, r As Double = 8, a As Double = 180, b As Double = 70, width As Double = 80
        Dim angle = 30 * Math.PI / 180
        Dim k = 72 / 25.4 / 2   ' mõõtkava 1:2: mm detailil -> punkt lehel
        Dim content As New StringBuilder()
        Dim n = Function(v As Double) v.ToString("0.###", CultureInfo.InvariantCulture)

        ' Külgvaade: alumine ja ülemine pind (sirge, kaar, sirge) ja otsad.
        Dim ox = 70.0, oy = 420.0
        Dim at = Function(x As Double, y As Double) n(ox + x * k) & " " & n(oy + y * k)
        Dim cx = a, cy = t + r
        Dim line = Sub(x1 As Double, y1 As Double, x2 As Double, y2 As Double) content.Append(at(x1, y1) & " m " & at(x2, y2) & " l S" & vbLf)
        Dim arc = Sub(radius As Double)
                      Dim a0 = 1.5 * Math.PI, a1 = a0 + angle, h = 4.0 / 3 * Math.Tan((a1 - a0) / 4) * radius
                      content.Append(at(cx + radius * Math.Cos(a0), cy + radius * Math.Sin(a0)) & " m " &
                                     at(cx + radius * Math.Cos(a0) - h * Math.Sin(a0), cy + radius * Math.Sin(a0) + h * Math.Cos(a0)) & " " &
                                     at(cx + radius * Math.Cos(a1) + h * Math.Sin(a1), cy + radius * Math.Sin(a1) - h * Math.Cos(a1)) & " " &
                                     at(cx + radius * Math.Cos(a1), cy + radius * Math.Sin(a1)) & " c S" & vbLf)
                  End Sub
        content.Append("1.4 w 0 G" & vbLf)
        line(0, 0, a, 0) : line(0, t, a, t) : line(0, 0, 0, t)
        arc(r + t) : arc(r)
        Dim outerX = cx + (r + t) * Math.Cos(1.5 * Math.PI + angle), outerY = cy + (r + t) * Math.Sin(1.5 * Math.PI + angle)
        Dim innerX = cx + r * Math.Cos(1.5 * Math.PI + angle), innerY = cy + r * Math.Sin(1.5 * Math.PI + angle)
        Dim dx = Math.Cos(angle) * b, dy = Math.Sin(angle) * b
        line(outerX, outerY, outerX + dx, outerY + dy)
        line(innerX, innerY, innerX + dx, innerY + dy)
        line(outerX + dx, outerY + dy, innerX + dx, innerY + dy)

        ' Lahtilaotus: ristkülik, paindejoon ja kaks ava Ø12.
        ox = 70 : oy = 200
        Dim allowance = 1.42 * t * angle, total = a + b + allowance, bend = a + allowance / 2
        line(0, 0, total, 0) : line(total, 0, total, width) : line(total, width, 0, width) : line(0, width, 0, 0)
        line(bend, 0, bend, width)
        For Each hole In {(30.0, 40.0), (90.0, 40.0)}
            Const radius As Double = 6, q As Double = 0.5522847 * 6
            Dim x = hole.Item1, y = hole.Item2
            content.Append(at(x + radius, y) & " m " & at(x + radius, y + q) & " " & at(x + q, y + radius) & " " & at(x, y + radius) & " c " &
                           at(x - q, y + radius) & " " & at(x - radius, y + q) & " " & at(x - radius, y) & " c " &
                           at(x - radius, y - q) & " " & at(x - q, y - radius) & " " & at(x, y - radius) & " c " &
                           at(x + q, y - radius) & " " & at(x + radius, y - q) & " " & at(x + radius, y) & " c h S" & vbLf)
        Next

        Dim annotations As New List(Of String)
        Dim put = Sub(x As Double, y As Double, value As String)
                      Dim encoded = value.Replace("\", "\\").Replace("(", "\(").Replace(")", "\)").Replace("°", "\260")
                      If annotationOnly Then
                          Dim left = If(rotated, y, x), bottom = If(rotated, 841.89 - x - 24, y)
                          annotations.Add("<< /Type /Annot /Subtype /Text /T (AutoCAD SHX Text) /Rect [" &
                                          n(left) & " " & n(bottom) & " " & n(left + 8) & " " & n(bottom + 24) & "] /Contents (" & encoded & ") >>")
                      Else
                          content.Append("BT /F1 10 Tf " & n(x) & " " & n(y) & " Td (" & encoded & ") Tj ET" & vbLf)
                      End If
                  End Sub
        put(ox + (a + 20) * k, 432, "30°")
        put(520, 90, "PL.8x80x256") : put(640, 90, "Hardox 400")
        put(520, 70, "SCALE 1:2")
        If note <> "" Then put(70, 120, note)
        Return MakePdf(content.ToString(), rotated, annotations)
    End Function

    ' 1.18.0 (kasutaja 23.12.2026, vealogi: "Paindejooni ei õnnestunud lahtilaotuse kontuuriga siduda"): PDF-i paindemärked + sama
    ' detaili lahtilaotuse DXF (PdfBendMarks + PdfFlatPairing, sama tee mis Painutuses).
    ' a) SolidWorksi mustandkvaliteediga vaade on PDF-is pilt: vektorina on ainult paindejooned, märked ja lehe raam. Vaate kastiks
    '    tuli lehe raam ja DXF-iga ei klappinud. Nüüd loetakse kast pildilt ja paindejoonte otsad viiakse DXF-i kontuurile.
    ' b) DXF on salvestatud vaate suhtes pööratuna (suvaline nurk) või teiselt poolt vaadatuna (peegelpilt: painde suund pöördub).
    Private Sub FlatViewPairing(root As String)
        Dim k = 72 / 25.4 / 2   ' mõõtkava 1:2
        Dim near = Function(a As (X As Double, Y As Double), x As Double, y As Double, tolerance As Double) Math.Abs(a.X - x) <= tolerance AndAlso Math.Abs(a.Y - y) <= tolerance
        Dim blankOf = Function(points As IEnumerable(Of (X As Double, Y As Double))) As FlatBlank
                          Dim document As New netDxf.DxfDocument()
                          document.Entities.Add(New netDxf.Entities.Polyline2D(points.Select(Function(p) New netDxf.Entities.Polyline2DVertex(p.X, p.Y)), True))
                          Return FlatBlank.FromDocument(document)
                      End Function

        ' a) Karbi laotus 200 × 160, nurgasälgud 20 mm, painded 19 mm servast; DXF on nihutatud (54,6; −0,6).
        Dim trayFile = Path.Combine(root, "karp-pildina.pdf")
        IO.File.WriteAllBytes(trayFile, RasterViewSheet(k))
        Dim trayMarks = PdfBendMarks.Read(trayFile)
        Expect(trayMarks.Marks.Count = 4 AndAlso trayMarks.Marks.All(Function(m) m.Angle = 90 AndAlso Not m.Up AndAlso m.Radius = 2),
               "pildina vaade: 4 märkega paindejoont, saadi " & trayMarks.Marks.Count & ": " & String.Join(" | ", trayMarks.Notes))
        Expect(trayMarks.HasBox AndAlso trayMarks.BoxFromImage AndAlso Math.Abs((trayMarks.BoxMaxX - trayMarks.BoxMinX) - 200 * k) < 1.5 AndAlso
               Math.Abs((trayMarks.BoxMaxY - trayMarks.BoxMinY) - 160 * k) < 1.5,
               "pildina vaade: kast peab tulema pildilt (200 × 160 mm), saadi " & F((trayMarks.BoxMaxX - trayMarks.BoxMinX) / k) & " × " & F((trayMarks.BoxMaxY - trayMarks.BoxMinY) / k) &
               " pildilt=" & trayMarks.BoxFromImage)
        ' 1.20.0 (kasutaja 23.12.2026: vestluses avatud PDF-ist ei saanud midagi lugeda): sama leht vaatamiseks (PdfPageView) –
        ' pildina tehtud vaade on alles, paindejooned on hallid katkendjooned ja märgete tekst on oma kohal (püstine kiri püsti).
        Dim pageView = PdfPageView.Read(trayFile, 1)
        Expect(Math.Abs(pageView.Width - 841.89) < 0.01 AndAlso Math.Abs(pageView.Height - 595.276) < 0.01, "lehe vaade: lehe mõõt " & F(pageView.Width) & " × " & F(pageView.Height))
        Expect(pageView.Pictures.Count = 1 AndAlso Math.Abs(pageView.Pictures(0).Width - (200 * k + 2 * 20 * 72 / 150.0)) < 1.5 AndAlso pageView.Pictures(0).Data.Length > 8 AndAlso
               pageView.Pictures(0).Data(1) = AscW("P"c), "lehe vaade: pildina tehtud vaade peab olema PNG-na olemas")
        Dim dashedShapes = pageView.Shapes.Where(Function(s) s.Stroked AndAlso s.Dashes IsNot Nothing).ToList()
        Expect(dashedShapes.Count = 4 AndAlso dashedShapes.All(Function(s) s.StrokeRed > 100 AndAlso s.StrokeRed < 150 AndAlso s.Dashes.Length = 2),
               "lehe vaade: 4 halli katkendjoonega paindejoont, saadi " & dashedShapes.Count)
        Expect(pageView.Shapes.Where(Function(s) s.Stroked AndAlso s.Dashes Is Nothing AndAlso s.StrokeRed = 0).Count() = 6, "lehe vaade: raam ja nurgatempel mustade joontena")
        ' Püstise kirja annab PDF-i lugeja tähthaaval: iga täht on oma alusjoonega (alt üles), nii et pildil jääb kiri püsti.
        Dim uprightWords = pageView.Texts.Where(Function(t) t.Text = "D" AndAlso Math.Abs(t.EndX - t.X) < 0.5 AndAlso t.EndY > t.Y + 2).Count()
        Dim levelWords = pageView.Texts.Where(Function(t) t.Text = "DOWN" AndAlso Math.Abs(t.EndY - t.Y) < 0.5 AndAlso t.EndX > t.X + 5).Count()
        Expect(uprightWords = 2 AndAlso levelWords = 2 AndAlso pageView.Texts.All(Function(t) t.Size > 6 AndAlso t.Size < 12),
               "lehe vaade: märgete tekst (2 rõhtsat sõna DOWN ja 2 püstist algustähte D), saadi " & levelWords & " ja " & uprightWords)
        Dim tray = {(20.0, 0.0), (180.0, 0.0), (180.0, 20.0), (200.0, 20.0), (200.0, 140.0), (180.0, 140.0), (180.0, 160.0), (20.0, 160.0), (20.0, 140.0), (0.0, 140.0), (0.0, 20.0), (20.0, 20.0)}
        Dim trayPair = PdfFlatPairing.Pair(trayMarks, blankOf(tray.Select(Function(p) (X:=p.Item1 + 54.6, Y:=p.Item2 - 0.6))), 1 / k)
        Expect(trayPair.Mapped AndAlso Math.Abs(trayPair.ScaleMm - 1 / k) < 0.000001 AndAlso trayPair.Rotation = 0 AndAlso Not trayPair.Mirrored,
               "pildina vaade: peab siduma mõõtkavas 1:2, saadi " & trayPair.Mapped & " " & F(trayPair.ScaleMm * k) & " " & String.Join(" | ", trayPair.Notes))
        Dim ends = trayMarks.Marks.SelectMany(Function(m) {trayPair.ToFlat(m.X1, m.Y1), trayPair.ToFlat(m.X2, m.Y2)}).ToList()
        For Each expected In {(74.6, 18.4), (234.6, 18.4), (74.6, 140.4), (234.6, 140.4), (73.6, 19.4), (73.6, 139.4), (235.6, 19.4), (235.6, 139.4)}
            Expect(ends.Any(Function(p) near(p, expected.Item1, expected.Item2, 0.05)),
                   "pildina vaade: paindejoone ots (" & F(expected.Item1) & "; " & F(expected.Item2) & ") puudub: " & String.Join(" ", ends.Select(Function(p) "(" & F(p.X) & ";" & F(p.Y) & ")")))
        Next

        ' b) Vaade joontena: 300 × 150, üks nurk maha lõigatud (60 × 60), paine x = 80 (UP 45° R 3).
        Dim plateFile = Path.Combine(root, "plaat-pooratud.pdf")
        IO.File.WriteAllBytes(plateFile, TurnedViewSheet(k))
        Dim plateMarks = PdfBendMarks.Read(plateFile)
        Expect(plateMarks.Marks.Count = 1 AndAlso plateMarks.Marks(0).Up AndAlso plateMarks.Marks(0).Angle = 45 AndAlso plateMarks.HasBox AndAlso Not plateMarks.BoxFromImage,
               "pööratud DXF: üks UP 45° paindejoon ja vaate kast joontest: " & String.Join(" | ", plateMarks.Notes))
        Dim plate = {(0.0, 0.0), (300.0, 0.0), (300.0, 90.0), (240.0, 150.0), (0.0, 150.0)}
        Dim mark = plateMarks.Marks(0)
        ' Samas asendis (ainult nihe): nagu enne 1.18.0.
        Dim same = PdfFlatPairing.Pair(plateMarks, blankOf(plate.Select(Function(p) (X:=p.Item1 + 10, Y:=p.Item2 + 7))), 1 / k)
        Dim sameEnds = {same.ToFlat(mark.X1, mark.Y1), same.ToFlat(mark.X2, mark.Y2)}
        Expect(same.Mapped AndAlso same.Rotation = 0 AndAlso Not same.Mirrored AndAlso sameEnds.Any(Function(p) near(p, 90, 7, 0.1)) AndAlso sameEnds.Any(Function(p) near(p, 90, 157, 0.1)),
               "samas asendis DXF: paine x = 90, saadi " & String.Join(" ", sameEnds.Select(Function(p) "(" & F(p.X) & ";" & F(p.Y) & ")")))
        ' Pööratud 31,5° ja nihutatud.
        Dim turn = 31.5 * Math.PI / 180
        Dim turned = Function(x As Double, y As Double) (X:=Math.Cos(turn) * x - Math.Sin(turn) * y + 500, Y:=Math.Sin(turn) * x + Math.Cos(turn) * y - 40)
        Dim rotated = PdfFlatPairing.Pair(plateMarks, blankOf(plate.Select(Function(p) turned(p.Item1, p.Item2))), 1 / k)
        Dim rotatedEnds = {rotated.ToFlat(mark.X1, mark.Y1), rotated.ToFlat(mark.X2, mark.Y2)}
        Dim low = turned(80, 0), high = turned(80, 150)
        Expect(rotated.Mapped AndAlso Not rotated.Mirrored AndAlso Math.Abs(rotated.Rotation - 31.5) < 0.05 AndAlso rotated.Notes.Any(Function(n) n.Contains("pööratud")) AndAlso
               rotatedEnds.Any(Function(p) near(p, low.X, low.Y, 0.1)) AndAlso rotatedEnds.Any(Function(p) near(p, high.X, high.Y, 0.1)),
               "pööratud DXF: pööre 31,5° ja paindejoon õiges kohas, saadi " & rotated.Mapped & " " & F(rotated.Rotation) & "° " & String.Join(" | ", rotated.Notes))
        ' Teiselt poolt vaadatud (peegelpilt) ja 10° pööratud: suund pöördub.
        turn = 10 * Math.PI / 180
        Dim flipped = PdfFlatPairing.Pair(plateMarks, blankOf(plate.Select(Function(p) turned(-p.Item1, p.Item2))), 1 / k)
        Dim flippedEnds = {flipped.ToFlat(mark.X1, mark.Y1), flipped.ToFlat(mark.X2, mark.Y2)}
        low = turned(-80, 0) : high = turned(-80, 150)
        Expect(flipped.Mapped AndAlso flipped.Mirrored AndAlso flipped.Notes.Any(Function(n) n.Contains("teiselt poolt")) AndAlso
               flippedEnds.Any(Function(p) near(p, low.X, low.Y, 0.1)) AndAlso flippedEnds.Any(Function(p) near(p, high.X, high.Y, 0.1)),
               "teiselt poolt vaadatud DXF: peegelpilt ja paindejoon õiges kohas, saadi " & flipped.Mapped & " peegel=" & flipped.Mirrored & " " & String.Join(" | ", flipped.Notes))
        ' Teine detail (kuju ei klapi): ei seota, põhjus märkuses.
        Dim other = PdfFlatPairing.Pair(plateMarks, blankOf({(0.0, 0.0), (300.0, 0.0), (300.0, 100.0), (0.0, 100.0)}), 1 / k)
        Expect(Not other.Mapped AndAlso other.Notes.Any(Function(n) n.Contains("ei klapi")), "teise kujuga DXF-i ei tohi siduda")
    End Sub

    Private Function F(value As Double) As String
        Return value.ToString("0.##", CultureInfo.InvariantCulture)
    End Function

    ' 1.28.1 (Jüri 24.12.2026, SolidWorksi leht mõõtkavas 1:20): (a) paksus on nurgatempli lahtris "SHEET METAL THICKNESS: 8 mm" –
    ' seda ei loetud ja Painutus arvutas 8 mm detaili vaikimisi 0,5 mm paksusega; (b) lehel on enne nurgatempli mõõtkava 1:20 kirjas
    ' detailivaate "SCALE 1 : 5" – võeti esimene ja ainult PDF-ist tehtud laotus tuli neli korda väiksem. Näidis: plaat 2400 × 900
    ' kaldäärega nurgas, kaks paindejoont märkega, detailivaate silt ja nurgatempel.
    Private Sub TitleBlockThicknessAndScales(root As String)
        Dim file = Path.Combine(root, "nurgatempel-1-20.pdf")
        IO.File.WriteAllBytes(file, TitleBlockSheet())
        Dim text = PdfImporter.PlainText(file)
        Dim facts = DrawingFacts.FromText(text)
        Expect(Math.Abs(facts.Thickness - 8) < 0.001, "nurgatempli paksus (SHEET METAL THICKNESS: 8 mm) peab olema 8, saadi " & F(facts.Thickness) & " · " & text)
        Expect(facts.DrawingScale = 20 AndAlso facts.Scales.Count = 2 AndAlso facts.Scales.Contains(5) AndAlso facts.Scales.Contains(20),
               "lehe mõõtkava peab olema 1:20 (1:5 on detailivaate oma) ja mõlemad peavad olema loendis, saadi 1:" & F(facts.DrawingScale) & " ja " & String.Join("; ", facts.Scales.Select(AddressOf F)))
        Dim marks = PdfBendMarks.Read(file)
        Expect(marks.Marks.Count = 2 AndAlso marks.HasBox AndAlso marks.Marks.Any(Function(m) m.Up AndAlso m.Angle = 90 AndAlso m.Radius = 8) AndAlso
               marks.Marks.Any(Function(m) Not m.Up AndAlso Math.Abs(m.Angle - 38.16) < 0.001 AndAlso m.Radius = 450),
               "nurgatempliga leht: kaks märkega paindejoont (UP 90° R 8, DOWN 38.16° R 450), saadi " & marks.Marks.Count & ": " & String.Join(" | ", marks.Notes))
        Dim viewScale = marks.ViewScale(facts.DrawingScale, facts.FlatLength, facts.FlatWidth)
        Dim wide = (marks.BoxMaxX - marks.BoxMinX) * viewScale, tall = (marks.BoxMaxY - marks.BoxMinY) * viewScale
        Expect(Math.Abs(wide - 2440) < 4 AndAlso Math.Abs(tall - 900) < 4, "ainult PDF-ist laotus peab tulema mõõtkavas 1:20 (2440 × 900 mm), saadi " & F(wide) & " × " & F(tall))
        ' Sama joonis koos lahtilaotuse DXF-iga: painutatud detail peab tekkima jooniselt loetud paksusega ja avanema kahe paindena.
        Dim sampleFolder = Path.Combine(root, "nurgatempel")
        WriteTitleBlockSamples(sampleFolder)
        Dim blank = FlatBlank.Load(Path.Combine(sampleFolder, "nurgatempel-1-20.dxf"))
        Dim pairing = PdfFlatPairing.Pair(marks, blank, facts.DrawingScale * 25.4 / 72)
        Expect(pairing.Mapped AndAlso Math.Abs(pairing.ScaleMm - 20 * 25.4 / 72) < 0.01, "nurgatempliga leht: PDF-i vaade peab DXF-iga siduma mõõtkavas 1:20: " & String.Join(" | ", pairing.Notes))
        Dim bends As New List(Of DrawingBendMark)
        For Each m In marks.Marks
            Dim first = pairing.ToFlat(m.X1, m.Y1), second = pairing.ToFlat(m.X2, m.Y2)
            Dim bend As New DrawingBendMark With {.Angle = m.Angle, .Up = m.Up, .Radius = m.Radius, .X1 = first.X, .Y1 = first.Y, .X2 = second.X, .Y2 = second.Y}
            DrawingBendCheck.ClipToContour(bend, blank.Contour, marks.CompleteLines, Math.Max(DrawingBendCheck.DrawnEndTolerance, Math.Min(3.0, 2.5 * pairing.Deviation)))
            bends.Add(bend)
        Next
        Expect(bends.Any(Function(b) Math.Abs(b.Length - 2200) < 1.5) AndAlso bends.Any(Function(b) Math.Abs(b.Length - 2400) < 1.5),
               "nurgatempliga leht: painete pikkused 2200 ja 2400 mm, saadi " & String.Join("; ", bends.Select(Function(b) F(b.Length))))
        Dim solidFile = Path.Combine(sampleFolder, "nurgatempel.step")
        BentSolidStep.Write(solidFile, "nurgatempel", blank.Contour, blank.Holes, bends, facts.Thickness, New BentSolidReport With {.SimplifyCorners = True}, blank.Cutouts)
        Dim solid = DxfSorter.StepImport.SheetMetalModel.Load(solidFile)
        Expect(solid.Bends.Count = 2 AndAlso Math.Abs(solid.Thickness - 8) < 0.001, "nurgatempliga leht: painutatud detail 8 mm paksusega ja kahe paindega, saadi " & solid.Bends.Count & " painet, paksus " & F(solid.Thickness))

        ' Teksti tasemel: sama järjekord, milles lugeja Jüri joonise sõnad andis (detaili silt ja selle mõõtkava enne nurgatemplit).
        Dim plain = DrawingFacts.FromText("DOWN 38.16° R 450 A DETAIL 1830 1 : 5 SCALE SHEET METAL THICKNESS: 8 mm DWG NUMBER/TITLE: TOLERANCES: WEIGHT: MATERIAL: SCALE: A3 120.5 kg S355 1:20 ISO 2768-m")
        Expect(plain.Thickness = 8 AndAlso plain.DrawingScale = 20 AndAlso plain.MaterialToken = "S355", "lugeja sõnajärjega tekst: paksus 8, mõõtkava 1:20, materjal S355; saadi " & plain.Describe())
        ' Paksuse silt: kooloni, võrdusmärgi või ühikuga; palja arvuga tabelipäis, katte paksus ja mikromeetrid ei loe.
        For Each sample In {("Paksus: 3", 3.0), ("MATERIAL THICKNESS 6.00mm", 6.0), ("Blechdicke = 2,5", 2.5), ("t=5 THICKNESS: 8 mm", 5.0)}
            Expect(Math.Abs(DrawingFacts.FromText(sample.Item1).Thickness - sample.Item2) < 0.001, "paksuse silt """ & sample.Item1 & """ peab andma " & F(sample.Item2) & ", saadi " & F(DrawingFacts.FromText(sample.Item1).Thickness))
        Next
        For Each sample In {"ITEM QTY LENGTH THICKNESS 1 4 2500 8", "COATING THICKNESS: 80 µm", "PAINT THICKNESS: 40 mm", "THICKNESS: SEE TABLE", "THICKNESS: 80 mm"}
            Expect(Double.IsNaN(DrawingFacts.FromText(sample).Thickness), "tekstist """ & sample & """ ei tohi lehe paksust lugeda, saadi " & F(DrawingFacts.FromText(sample).Thickness))
        Next
        ' Mõõtkava: üks mõõtkava nagu enne; lõikevaate oma ei ole lehe mõõtkava; ainult vaate mõõtkava korral jääb see.
        Expect(DrawingFacts.FromText("SCALE 1:2").DrawingScale = 2 AndAlso DrawingFacts.FromText("SECTION B-B SCALE 1:2 PL8 SCALE 1:10").DrawingScale = 10 AndAlso
               DrawingFacts.FromText("DETAIL A SCALE 1 : 5").DrawingScale = 5, "mõõtkava valik: üks mõõtkava, lõikevaate ja lehe mõõtkava, ainult detailivaate mõõtkava")
        ' Nurgatempli lahter kooloniga on lehe mõõtkava ka siis, kui joonise nimes on sõna DETAIL; kaks vaate mõõtkava: jääb esimene.
        Expect(DrawingFacts.FromText("TITLE: BRACKET DETAIL SCALE: 1:10 SHEET 1 OF 1 B (1 : 2)").DrawingScale = 10 AndAlso
               DrawingFacts.FromText("DETAIL A SCALE 1 : 5 SECTION B-B SCALE 1 : 2").DrawingScale = 5 AndAlso
               DrawingFacts.FromText("DETAIL A SCALE 1 : 5 Mõõtkava: 1:20").DrawingScale = 20, "mõõtkava valik: nurgatempli lahter kooloniga, kaks vaate mõõtkava")
    End Sub

    ''' <summary>Samad näidised failidena akna käsitsi proovimiseks (--title-block-samples kaust): PDF + sama nimega lahtilaotuse DXF
    ''' paksusega nurgatemplis ja teine paar ilma paksuseta (Painutus peab siis ütlema, et paksust jooniselt ei leitud).</summary>
    Friend Sub WriteTitleBlockSamples(folder As String)
        Directory.CreateDirectory(folder)
        For Each sample In {("nurgatempel-1-20", True), ("nurgatempel-paksuseta", False)}
            IO.File.WriteAllBytes(Path.Combine(folder, sample.Item1 & ".pdf"), TitleBlockSheet(sample.Item2))
            Dim document As New netDxf.DxfDocument()
            document.Entities.Add(New netDxf.Entities.Polyline2D(TitleBlockPlate.Select(Function(p) New netDxf.Entities.Polyline2DVertex(p.Item1, p.Item2)), True))
            document.Save(Path.Combine(folder, sample.Item1 & ".dxf"))
        Next
    End Sub

    ' V-sälgu tipp (200; 838) on ülemise painde tsoonist allpool (8 mm paksusega on tsooni serv y = 840,9): äär ja kaldäär on lahus.
    Private ReadOnly TitleBlockPlate As (Double, Double)() = {(0.0, 0.0), (2400.0, 0.0), (2400.0, 900.0), (200.0, 900.0), (200.0, 838.0), (154.0, 884.0), (-40.0, 690.0), (0.0, 650.0)}

    ' Leht mõõtkavas 1:20: plaat 2400 × 900, vasakul üleval kaldäär (V-sälk tipuga 200; 838), hallid katkendjoonega paindejooned märkega.
    Private Function TitleBlockSheet(Optional withThickness As Boolean = True) As Byte()
        Const ox As Double = 150, oy As Double = 250
        Dim k = 72 / 25.4 / 20
        Dim n = Function(v As Double) v.ToString("0.###", CultureInfo.InvariantCulture)
        Dim at = Function(x As Double, y As Double) n(ox + x * k) & " " & n(oy + y * k)
        Dim content As New StringBuilder()
        content.Append("1.4 w 0 G" & vbLf)
        Dim plate = TitleBlockPlate
        For i = 0 To plate.Length - 1
            Dim a = plate(i), b = plate((i + 1) Mod plate.Length)
            content.Append(at(a.Item1, a.Item2) & " m " & at(b.Item1, b.Item2) & " l S" & vbLf)
        Next
        content.Append("0.51 w 0.5 G [4 2] 0 d" & vbLf)
        content.Append(at(200, 850) & " m " & at(2400, 850) & " l S" & vbLf)
        content.Append(at(0, 150) & " m " & at(2400, 150) & " l S" & vbLf)
        content.Append("[] 0 d 0 G" & vbLf)
        content.Append("BT /F1 8 Tf " & n(ox + 1200 * k) & " " & n(oy + 850 * k - 9) & " Td (UP 90\260 R 8) Tj ET" & vbLf)
        content.Append("BT /F1 8 Tf " & n(ox + 1200 * k) & " " & n(oy + 150 * k + 3) & " Td (DOWN 38.16\260 R 450) Tj ET" & vbLf)
        ' Detailivaate silt ja selle mõõtkava on sisus enne nurgatemplit (nagu Jüri joonisel).
        content.Append("BT /F1 10 Tf 600 470 Td (DETAIL A) Tj ET" & vbLf)
        content.Append("BT /F1 10 Tf 600 456 Td (SCALE 1 : 5) Tj ET" & vbLf)
        If withThickness Then content.Append("BT /F1 8 Tf 520 110 Td (SHEET METAL THICKNESS:  8 mm) Tj ET" & vbLf)
        content.Append("BT /F1 8 Tf 520 90 Td (WEIGHT:    SCALE:    MATERIAL:) Tj ET" & vbLf)
        content.Append("BT /F1 8 Tf 520 76 Td (120.5 kg    1:20    S355) Tj ET" & vbLf)
        Return MakePdf(content.ToString(), False, New List(Of String))
    End Function

    ' Leht nagu SolidWorksi mustandkvaliteediga väljatrükk: karbi laotus on pilt (150 dpi, joon 3 pikslit), vektorina hallid
    ' katkendjoonega paindejooned, märked, lehe raam neljast joonest ja nurgatempli jooned. Laotuse vasak alumine nurk (300; 180) pt.
    Private Function RasterViewSheet(k As Double) As Byte()
        Const dpi As Double = 150, margin As Integer = 20
        Dim pixel = 72 / dpi
        Dim wide = CInt(Math.Ceiling(200 * k / pixel)) + 2 * margin, tall = CInt(Math.Ceiling(160 * k / pixel)) + 2 * margin
        Dim rgb(wide * tall * 3 - 1) As Byte
        For i = 0 To rgb.Length - 1
            rgb(i) = 255
        Next
        Dim dot = Sub(column As Integer, rowFromBottom As Integer)
                      If column < 0 OrElse column >= wide OrElse rowFromBottom < 0 OrElse rowFromBottom >= tall Then Return
                      Dim index = ((tall - 1 - rowFromBottom) * wide + column) * 3
                      rgb(index) = 0 : rgb(index + 1) = 0 : rgb(index + 2) = 0
                  End Sub
        Dim tray = {(20.0, 0.0), (180.0, 0.0), (180.0, 20.0), (200.0, 20.0), (200.0, 140.0), (180.0, 140.0), (180.0, 160.0), (20.0, 160.0), (20.0, 140.0), (0.0, 140.0), (0.0, 20.0), (20.0, 20.0)}
        For i = 0 To tray.Length - 1
            Dim a = tray(i), b = tray((i + 1) Mod tray.Length)
            Dim c1 = CInt(Math.Round(margin + a.Item1 * k / pixel)), r1 = CInt(Math.Round(margin + a.Item2 * k / pixel))
            Dim c2 = CInt(Math.Round(margin + b.Item1 * k / pixel)), r2 = CInt(Math.Round(margin + b.Item2 * k / pixel))
            For column = Math.Min(c1, c2) - 1 To Math.Max(c1, c2) + 1
                For row = Math.Min(r1, r2) - 1 To Math.Max(r1, r2) + 1
                    dot(column, row)
                Next
            Next
        Next
        Dim packed As New MemoryStream
        Using zlib As New IO.Compression.ZLibStream(packed, IO.Compression.CompressionLevel.Optimal, True)
            zlib.Write(rgb, 0, rgb.Length)
        End Using

        Const ox As Double = 300, oy As Double = 180
        Dim n = Function(v As Double) v.ToString("0.###", CultureInfo.InvariantCulture)
        Dim at = Function(x As Double, y As Double) n(ox + x * k) & " " & n(oy + y * k)
        Dim content As New StringBuilder()
        content.Append("q " & n(wide * pixel) & " 0 0 " & n(tall * pixel) & " " & n(ox - margin * pixel) & " " & n(oy - margin * pixel) & " cm /Im1 Do Q" & vbLf)
        ' Lehe raam ja nurgatempel: peened mustad jooned, iga joon eraldi.
        content.Append("0.51 w 0 G" & vbLf)
        For Each line In {(20.0, 20.0, 821.0, 20.0), (821.0, 20.0, 821.0, 575.0), (821.0, 575.0, 20.0, 575.0), (20.0, 575.0, 20.0, 20.0), (560.0, 20.0, 560.0, 110.0), (560.0, 110.0, 821.0, 110.0)}
            content.Append(n(line.Item1) & " " & n(line.Item2) & " m " & n(line.Item3) & " " & n(line.Item4) & " l S" & vbLf)
        Next
        ' Paindejooned: hall katkendjoon sälgust sälguni, 19 mm servast.
        content.Append("0.5 G [4 2] 0 d" & vbLf)
        For Each line In {(20.0, 19.0, 180.0, 19.0), (20.0, 141.0, 180.0, 141.0), (19.0, 20.0, 19.0, 140.0), (181.0, 20.0, 181.0, 140.0)}
            content.Append(at(line.Item1, line.Item2) & " m " & at(line.Item3, line.Item4) & " l S" & vbLf)
        Next
        content.Append("[] 0 d 0 G" & vbLf)
        Const note As String = "DOWN 90\260 R 2"
        content.Append("BT /F1 8 Tf " & n(ox + 70 * k) & " " & n(oy + 19 * k + 4) & " Td (" & note & ") Tj ET" & vbLf)
        content.Append("BT /F1 8 Tf " & n(ox + 70 * k) & " " & n(oy + 141 * k - 10) & " Td (" & note & ") Tj ET" & vbLf)
        content.Append("BT /F1 8 Tf 0 1 -1 0 " & n(ox + 19 * k + 10) & " " & n(oy + 60 * k) & " Tm (" & note & ") Tj ET" & vbLf)
        content.Append("BT /F1 8 Tf 0 1 -1 0 " & n(ox + 181 * k - 4) & " " & n(oy + 60 * k) & " Tm (" & note & ") Tj ET" & vbLf)
        content.Append("BT /F1 10 Tf 580 60 Td (SCALE 1:2) Tj ET" & vbLf)
        Return MakePdf(content.ToString(), False, New List(Of String), packed.ToArray(), wide, tall)
    End Function

    ' Lahtilaotuse vaade paksude mustade joontena (300 × 150, üks nurk maha lõigatud) ja üks paindejoon märkega UP 45° R 3.
    Private Function TurnedViewSheet(k As Double) As Byte()
        Const ox As Double = 200, oy As Double = 150
        Dim n = Function(v As Double) v.ToString("0.###", CultureInfo.InvariantCulture)
        Dim at = Function(x As Double, y As Double) n(ox + x * k) & " " & n(oy + y * k)
        Dim content As New StringBuilder()
        content.Append("1.4 w 0 G" & vbLf)
        Dim plate = {(0.0, 0.0), (300.0, 0.0), (300.0, 90.0), (240.0, 150.0), (0.0, 150.0)}
        For i = 0 To plate.Length - 1
            Dim a = plate(i), b = plate((i + 1) Mod plate.Length)
            content.Append(at(a.Item1, a.Item2) & " m " & at(b.Item1, b.Item2) & " l S" & vbLf)
        Next
        content.Append("0.51 w 0.5 G [4 2] 0 d" & vbLf)
        content.Append(at(80, 0) & " m " & at(80, 150) & " l S" & vbLf)
        content.Append("[] 0 d 0 G" & vbLf)
        content.Append("BT /F1 8 Tf 0 1 -1 0 " & n(ox + 80 * k - 4) & " " & n(oy + 50 * k) & " Tm (UP 45\260 R 3) Tj ET" & vbLf)
        content.Append("BT /F1 10 Tf 580 60 Td (SCALE 1:2) Tj ET" & vbLf)
        Return MakePdf(content.ToString(), False, New List(Of String))
    End Function

    Private Function MakePdf(content As String, rotated As Boolean, annotations As List(Of String),
                             Optional image As Byte() = Nothing, Optional imageWidth As Integer = 0, Optional imageHeight As Integer = 0) As Byte()
        ' Pööratud: püstine leht /Rotate 270, nagu paljudel CAD-i väljatrükkidel.
        If rotated Then content = "0 -1 1 0 0 841.89 cm" & vbLf & content
        Dim page = If(rotated, "/MediaBox [0 0 595.276 841.89] /Rotate 270", "/MediaBox [0 0 841.89 595.276]")
        Dim latin = Encoding.Latin1
        Dim objects As New List(Of Byte()) From {
            latin.GetBytes("<< /Type /Catalog /Pages 2 0 R >>"),
            latin.GetBytes("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            latin.GetBytes("<< /Type /Page /Parent 2 0 R " & page & " /Contents 4 0 R /Resources << /Font << /F1 5 0 R >>" &
                           If(image Is Nothing, "", " /XObject << /Im1 " & (6 + annotations.Count).ToString(CultureInfo.InvariantCulture) & " 0 R >>") & " >> /Annots [" &
                           String.Join(" ", Enumerable.Range(6, annotations.Count).Select(Function(i) i.ToString(CultureInfo.InvariantCulture) & " 0 R")) & "] >>"),
            latin.GetBytes("<< /Length " & latin.GetByteCount(content) & " >>" & vbLf & "stream" & vbLf & content & vbLf & "endstream"),
            latin.GetBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>")}
        objects.AddRange(annotations.Select(Function(note) latin.GetBytes(note)))
        If image IsNot Nothing Then
            ' Pilt (Flate, RGB 8 bitti) pärast märkusi.
            Dim head = latin.GetBytes("<< /Type /XObject /Subtype /Image /Width " & imageWidth & " /Height " & imageHeight &
                                      " /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode /Length " & image.Length & " >>" & vbLf & "stream" & vbLf)
            objects.Add(head.Concat(image).Concat(latin.GetBytes(vbLf & "endstream")).ToArray())
        End If
        Dim output As New MemoryStream
        Dim write = Sub(bytes As Byte()) output.Write(bytes, 0, bytes.Length)
        write(latin.GetBytes("%PDF-1.4" & vbLf))
        Dim offsets As New List(Of Long)
        For i = 0 To objects.Count - 1
            offsets.Add(output.Position)
            write(latin.GetBytes((i + 1) & " 0 obj" & vbLf))
            write(objects(i))
            write(latin.GetBytes(vbLf & "endobj" & vbLf))
        Next
        Dim xref = output.Position
        write(latin.GetBytes("xref" & vbLf & "0 " & (objects.Count + 1) & vbLf & "0000000000 65535 f " & vbLf))
        For Each offset In offsets
            write(latin.GetBytes(offset.ToString("0000000000", CultureInfo.InvariantCulture) & " 00000 n " & vbLf))
        Next
        write(latin.GetBytes("trailer" & vbLf & "<< /Size " & (objects.Count + 1) & " /Root 1 0 R >>" & vbLf & "startxref" & vbLf & xref & vbLf & "%%EOF" & vbLf))
        Return output.ToArray()
    End Function
End Module
