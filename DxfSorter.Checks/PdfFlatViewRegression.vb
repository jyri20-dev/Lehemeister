Imports System.Globalization
Imports System.IO
Imports System.Text
Imports DxfSorter.Bending
Imports DxfSorter.Import
Imports DxfSorter.StepImport

''' <summary>Ainult PDF-ist pinnalaotus (sünteetiline, ORFER-i laotusjoonise stiilis): nähtav kontuur 0,71 pt mustana, paindejoon hall
''' katkendjoon kahes pooles, märge "DOWN 90° R3", PL-rida ja "s= 3", kõrval teine vaade oma halli varjatud joonega. Lõikekontuur tuleb
''' PDF-i vaatest, paksus tekstist. Ava ja kevendusava on painde joonel: 3D-s jäävad välja, töökoja laotusse tulevad tagasi ja
''' painde joon jagatakse nende kohalt (pingi programm).</summary>
Friend Module PdfFlatViewRegression
    Private Const PlateW As Double = 320
    Private Const PlateH As Double = 180
    Private Const BendX As Double = 150

    Public Sub Run()
        Dim folder = Path.Combine(Path.GetTempPath(), "PdfFlatView-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(folder)
        Try
            Dim pdf = Path.Combine(folder, "laotus.pdf")
            File.WriteAllBytes(pdf, MakePdf(Content()))

            Dim facts = DrawingFacts.FromText(PdfImporter.PlainText(pdf))
            If Math.Abs(facts.Thickness - 3) > 0.001 Then Throw New Exception("Paksus tuleb reast s= 3 / PL3, saadi " & facts.Thickness.ToString(CultureInfo.InvariantCulture))
            If Math.Abs(facts.FlatLength - PlateW) > 0.01 OrElse Math.Abs(facts.FlatWidth - PlateH) > 0.01 Then Throw New Exception("PL-rea mõõdud 320 × 180.")

            Dim marks = PdfBendMarks.Read(pdf)
            If marks.Marks.Count <> 1 Then Throw New Exception("Üks paine (kaks poolt üheks, teise vaate varjatud joon kõrvale), leiti " & marks.Marks.Count.ToString() & ": " & String.Join(" | ", marks.Notes))
            Dim mark = marks.Marks(0)
            If mark.Up OrElse Math.Abs(mark.Angle - 90) > 0.01 OrElse Math.Abs(mark.Radius - 3) > 0.01 Then Throw New Exception("Märge DOWN 90° R3.")
            If Not marks.HasBox Then Throw New Exception("Lahtilaotuse vaade peab leiduma õhukeste (0,71 pt) joontega.")
            Dim scale = marks.ViewScale(facts.DrawingScale, facts.FlatLength, facts.FlatWidth)
            If Math.Abs(scale - 2 * 25.4 / 72) > 0.0005 Then Throw New Exception("Mõõtkava 1:2.")
            If Math.Abs(mark.Length * scale - (PlateH + 4)) > 0.5 Then Throw New Exception("Kahe poolega paindejoon on üks 184 mm joon (2 mm üle servade), saadi " & (mark.Length * scale).ToString("0.##", CultureInfo.InvariantCulture))

            Dim view = marks.ViewDocument(scale)
            If view Is Nothing Then Throw New Exception("Lahtilaotuse vaate kontuur PDF-ist puudub: " & String.Join(" | ", marks.Notes))
            Dim blank = FlatBlank.FromDocument(view)
            Dim xs = blank.Contour.SelectMany(Function(s) {s.X1, s.X2}).ToList(), ys = blank.Contour.SelectMany(Function(s) {s.Y1, s.Y2}).ToList()
            If Math.Abs(xs.Max() - xs.Min() - PlateW) > 0.1 OrElse Math.Abs(ys.Max() - ys.Min() - PlateH) > 0.1 Then Throw New Exception("Lõikekontuur 320 × 180 PDF-i vaatest.")
            If blank.Holes.Count <> 1 OrElse blank.Cutouts.Count <> 1 Then Throw New Exception("Vaates 1 ava ja 1 kevendusava, saadi " & blank.Holes.Count.ToString() & " / " & blank.Cutouts.Count.ToString())
            Console.WriteLine("PASS: ainult PDF-ist laotus: 0,71 pt kontuur, kaheks jagatud paindejoon, teine vaade kõrval, s= 3 ja PL3 320x180.")

            Dim bend As New DrawingBendMark With {.Angle = 90, .Up = False, .Radius = 3,
                .X1 = (mark.X1 - marks.BoxMinX) * scale, .Y1 = (mark.Y1 - marks.BoxMinY) * scale, .X2 = (mark.X2 - marks.BoxMinX) * scale, .Y2 = (mark.Y2 - marks.BoxMinY) * scale}
            bend.Length = Math.Sqrt((bend.X2 - bend.X1) ^ 2 + (bend.Y2 - bend.Y1) ^ 2)
            DrawingBendCheck.ClipToContour(bend, blank.Contour)
            Dim stepFile = Path.Combine(folder, "laotus.step")
            Try
                BentSolidStep.Write(stepFile, "laotus", blank.Contour, blank.Holes, {bend}.ToList(), 3, cutouts:=blank.Cutouts)
                Throw New Exception("Painde tsoonis ava ilma aruandeta on keeld.")
            Catch ex As InvalidDataException
            End Try
            Dim report As New BentSolidReport With {.SimplifyCorners = True}
            BentSolidStep.Write(stepFile, "laotus", blank.Contour, blank.Holes, {bend}.ToList(), 3, report, blank.Cutouts)
            If report.SkippedCutouts.Count <> 2 Then Throw New Exception("Ava ja kevendusava jäävad tahkisest välja, saadi " & report.SkippedCutouts.Count.ToString())
            Dim data = BystronicData.LoadEmbedded()
            Dim setup As New BendSetup With {.Material = data.Materials.First(Function(m) m.Name.Contains("S355")), .Thickness = 3, .Machine = PressBrakeMachine.Xpert320Name}
            Dim choice = BendAdvisor.RadiusChoices(data, setup.Material, 3, 4, data.Dies.First(), data.Punches.First(), setup.Machine, False, 90, True).First()
            setup.Die = choice.Die : setup.Punch = choice.Punch
            Dim model = SheetMetalModel.Load(stepFile)
            model.Corners = report
            Dim shop = StepBending.ShopPattern(model, setup)
            If shop.Pattern Is Nothing OrElse shop.CornersMissing Then Throw New Exception("Töökoja laotus ja avad tagasi: " & String.Join(" | ", shop.Problems))
            If shop.Pattern.Holes.Count <> 2 Then Throw New Exception("Töökoja laotuses 2 ava, saadi " & shop.Pattern.Holes.Count.ToString())
            Dim pieces = shop.Pattern.BendLines.Where(Function(b) b.BendIndex = shop.Bends(0).Index).ToList()
            If pieces.Count <> 3 Then Throw New Exception("Painde joon jagatakse ava ja kevendusava kohalt kolmeks, saadi " & pieces.Count.ToString())
            Dim hole = shop.Pattern.Holes.Select(Function(h) h.ToPoints()).OrderBy(Function(p) p.Count).Last()
            Dim lineX = pieces(0).X1
            If Not hole.Any(Function(p) p.X < lineX) OrElse Not hole.Any(Function(p) p.X > lineX) Then Throw New Exception("Taastatud ava on painde joone peal (mõlemal pool joont).")
            Dim bends = shop.Bends.Select(Function(b) New BpxBend With {.BendIndex = b.Index, .Angle = b.Angle, .Up = b.Up, .Deduction = b.Deduction, .Tons = b.RequiredTons}).ToList()
            Dim part = BpxExport.Split(shop.Pattern, bends)
            If part Is Nothing Then Throw New Exception("Pingi programmi tükeldus peab õnnestuma.")
            Console.WriteLine("PASS: painde joonel ava ja kevendusava: 3D ilma nendeta, töökoja laotuses tagasi, painde joon 3 tükis, pingi programm tehtav.")
        Finally
            Directory.Delete(folder, True)
        End Try
    End Sub

    ' Leht 1:2, vaade alates (40, 300) pt. Nähtav 0,71 pt must, paindejoon hall 0,5 pt katkendjoon, mõõtjoon hall 0,51 pt pidev.
    Private Function Content() As String
        Dim f = Function(v As Double) v.ToString("0.####", CultureInfo.InvariantCulture)
        Dim px = Function(mm As Double) 40 + mm * 72 / 25.4 / 2
        Dim py = Function(mm As Double) 300 + mm * 72 / 25.4 / 2
        Dim pt = Function(x As Double, y As Double) f(px(x)) & " " & f(py(y))
        Dim sb As New StringBuilder
        sb.AppendLine("0 0 0 RG 0.71 w []0 d")
        sb.AppendLine($"{pt(0, 0)} m {pt(PlateW, 0)} l {pt(PlateW, PlateH)} l {pt(0, PlateH)} l h S")
        ' Ava ⌀6 painde joonel (y 40) neljast Bézier' kaarest.
        Dim r = 3.0, k = 0.5523 * r, cx = BendX, cy = 40.0
        sb.AppendLine($"{pt(cx + r, cy)} m {pt(cx + r, cy + k)} {pt(cx + k, cy + r)} {pt(cx, cy + r)} c {pt(cx - k, cy + r)} {pt(cx - r, cy + k)} {pt(cx - r, cy)} c " &
                      $"{pt(cx - r, cy - k)} {pt(cx - k, cy - r)} {pt(cx, cy - r)} c {pt(cx + k, cy - r)} {pt(cx + r, cy - k)} {pt(cx + r, cy)} c h S")
        ' Kevendusava 20 × 6 üle painde joone (y 97…103).
        sb.AppendLine($"{pt(BendX - 10, 97)} m {pt(BendX + 10, 97)} l {pt(BendX + 10, 103)} l {pt(BendX - 10, 103)} l h S")
        ' Teine vaade (külgvaade) kõrval, sees varjatud hall katkendjoon ilma märketa.
        sb.AppendLine($"{pt(350, 0)} m {pt(360, 0)} l {pt(360, PlateH)} l {pt(350, PlateH)} l h S")
        sb.AppendLine("0.5 0.5 0.5 RG 0.5 w [6 3] 0 d")
        sb.AppendLine($"{pt(355, 10)} m {pt(355, 170)} l S")
        ' Paindejoon kahes pooles (märke kohal vahe).
        sb.AppendLine($"{pt(BendX, -2)} m {pt(BendX, 120)} l S {pt(BendX, 135)} m {pt(BendX, PlateH + 2)} l S")
        ' Mõõtjoon.
        sb.AppendLine("0.51 w []0 d")
        sb.AppendLine($"{pt(0, PlateH + 15)} m {pt(PlateW, PlateH + 15)} l S")
        sb.AppendLine("0 0 0 rg")
        ' Märge paindejoone suunas (pööratud tekst), joone vahe kohal.
        sb.AppendLine($"BT /F1 7 Tf 0 1 -1 0 {f(px(BendX) - 2)} {f(py(121))} Tm (DOWN 90\260 R3) Tj ET")
        sb.AppendLine($"BT /F1 9 Tf 300 200 Td (PL3 320x180) Tj ET")
        sb.AppendLine($"BT /F1 9 Tf 300 180 Td (s= 3) Tj ET")
        sb.AppendLine($"BT /F1 9 Tf 300 160 Td (1:2) Tj ET")
        sb.AppendLine($"BT /F1 9 Tf 300 140 Td (1.4301) Tj ET")
        Return sb.ToString()
    End Function

    ' Minimaalne PDF (A4), Helvetica WinAnsi kodeeringuga (kraadimärk \260).
    Private Function MakePdf(content As String) As Byte()
        Dim latin = Encoding.Latin1
        Dim objects As New List(Of Byte()) From {
            latin.GetBytes("<< /Type /Catalog /Pages 2 0 R >>"),
            latin.GetBytes("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            latin.GetBytes("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595.276 841.89] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>")}
        Dim body = latin.GetBytes(content)
        objects.Add(latin.GetBytes("<< /Length " & body.Length.ToString(CultureInfo.InvariantCulture) & " >>" & vbLf & "stream" & vbLf).Concat(body).Concat(latin.GetBytes(vbLf & "endstream")).ToArray())
        objects.Add(latin.GetBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"))
        Using output As New MemoryStream
            Dim write = Sub(b As Byte()) output.Write(b, 0, b.Length)
            write(latin.GetBytes("%PDF-1.4" & vbLf))
            Dim offsets As New List(Of Long)
            For i = 0 To objects.Count - 1
                offsets.Add(output.Position)
                write(latin.GetBytes((i + 1).ToString(CultureInfo.InvariantCulture) & " 0 obj" & vbLf))
                write(objects(i))
                write(latin.GetBytes(vbLf & "endobj" & vbLf))
            Next
            Dim xref = output.Position
            write(latin.GetBytes("xref" & vbLf & "0 " & (objects.Count + 1).ToString(CultureInfo.InvariantCulture) & vbLf & "0000000000 65535 f " & vbLf))
            For Each o In offsets
                write(latin.GetBytes(o.ToString("0000000000", CultureInfo.InvariantCulture) & " 00000 n " & vbLf))
            Next
            write(latin.GetBytes("trailer" & vbLf & "<< /Size " & (objects.Count + 1).ToString(CultureInfo.InvariantCulture) & " /Root 1 0 R >>" & vbLf & "startxref" & vbLf & xref.ToString(CultureInfo.InvariantCulture) & vbLf & "%%EOF" & vbLf))
            Return output.ToArray()
        End Using
    End Function
End Module
