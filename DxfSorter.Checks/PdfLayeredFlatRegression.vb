Imports System.Globalization
Imports System.IO
Imports System.Text
Imports DxfSorter.Bending
Imports DxfSorter.Import
Imports DxfSorter.StepImport

''' <summary>Ainult PDF-ist pinnalaotus kihtidega CAD-i ekspordist (sünteetiline, Onshape/ODA PDF Export stiilis): tekst on täidetud
''' tähekujud (fonti ega tekstikihti ei ole), jooned on valikulise sisu kihtides (Visible, SHEETMETAL_BEND_LINES_UP/DOWN,
''' ANNOTATION_TEXT), paindejoon on eraldi kriipsudena. Leht 1: lõige viitemõõduga "(2)" (paksus), leht 2: lahtilaotus märgetega
''' "DOWN 90.0° R2" / "UP 90.0° R2" ja üldmõõtudega "(300)" "(140)". Kaks samal sirgel paindejoont (äärikud sälgu kõrval) on eraldi
''' painded, kuigi nende vahe on kriipsude vahest väiksem.</summary>
Friend Module PdfLayeredFlatRegression
    Private Const PlateW As Double = 300
    Private Const PlateH As Double = 140
    Private Const SlotLeft As Double = 148.5
    Private Const SlotRight As Double = 151.5
    Private Const SlotTop As Double = 46
    Private Const DownY As Double = 40
    Private Const UpY As Double = 100
    ' Leht 2 mõõtkavas 1:5, vaate nullpunkt (100, 300) pt.
    Private ReadOnly MmToPt As Double = 72 / 25.4 / 5

    Public Sub Run()
        Dim folder = Path.Combine(Path.GetTempPath(), "PdfLayeredFlat-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(folder)
        Try
            Dim pdf = Path.Combine(folder, "kihid.pdf")
            File.WriteAllBytes(pdf, MakePdf(SectionPage(), FlatPage()))

            Dim facts = DrawingFacts.FromText(PdfImporter.PlainText(pdf))
            If Math.Abs(facts.Thickness - 2) > 0.001 Then Throw New Exception("Paksus tuleb lõike viitemõõdust (2), saadi " & facts.Thickness.ToString(CultureInfo.InvariantCulture))
            If Math.Abs(facts.DrawingScale - 5) > 0.001 Then Throw New Exception("Mõõtkava SCALE 1:5 tähekujudest, saadi " & facts.DrawingScale.ToString(CultureInfo.InvariantCulture))

            Dim marks = PdfBendMarks.Read(pdf)
            If marks.PageNumber <> 2 Then Throw New Exception("Painded on lehel 2, valiti leht " & marks.PageNumber.ToString())
            If marks.Marks.Count <> 3 Then Throw New Exception("Kolm painet (kaks samal sirgel eraldi), leiti " & marks.Marks.Count.ToString() & ": " & String.Join(" | ", marks.Notes))
            If Not marks.Marks.All(Function(m) Math.Abs(m.Angle - 90) < 0.01 AndAlso Math.Abs(m.Radius - 2) < 0.01) Then Throw New Exception("Märked 90° R2 tähekujudest.")
            If marks.Marks.Where(Function(m) m.Up).Count() <> 1 Then Throw New Exception("Üks UP (kiht SHEETMETAL_BEND_LINES_UP) ja kaks DOWN.")
            If Not marks.HasBox Then Throw New Exception("Lahtilaotuse vaade kihist Visible puudub.")
            Dim scale = marks.ViewScale(facts.DrawingScale, facts.FlatLength, facts.FlatWidth)
            If Math.Abs(scale - 5 * 25.4 / 72) > 0.0001 Then Throw New Exception("Mõõtkava 1:5 üldmõõtudest (300) ja (140), saadi " & scale.ToString(CultureInfo.InvariantCulture))
            Dim downs = marks.Marks.Where(Function(m) Not m.Up).Select(Function(m) m.Length * scale).ToList()
            If downs.Any(Function(l) Math.Abs(l - SlotLeft) > 0.3) Then Throw New Exception("Sälgu kõrval kaks 148,5 mm paindejoont, saadi " & String.Join(", ", downs.Select(Function(l) l.ToString("0.##", CultureInfo.InvariantCulture))))
            Console.WriteLine("PASS: kihtidega PDF: leht 2, tähekujudest märked ja üldmõõdud, kaks samal sirgel painet eraldi, paksus lõikest.")

            Dim view = marks.ViewDocument(scale)
            If view Is Nothing Then Throw New Exception("Lahtilaotuse vaate kontuur puudub: " & String.Join(" | ", marks.Notes))
            Dim blank = FlatBlank.FromDocument(view)
            Dim xs = blank.Contour.SelectMany(Function(s) {s.X1, s.X2}).ToList(), ys = blank.Contour.SelectMany(Function(s) {s.Y1, s.Y2}).ToList()
            If Math.Abs(xs.Max() - xs.Min() - PlateW) > 0.1 OrElse Math.Abs(ys.Max() - ys.Min() - PlateH) > 0.1 Then Throw New Exception("Lõikekontuur 300 × 140.")
            If blank.Holes.Count <> 2 Then Throw New Exception("Vaates 2 ava, saadi " & blank.Holes.Count.ToString())

            Dim bends As New List(Of DrawingBendMark)
            For Each mark In marks.Marks
                Dim bend As New DrawingBendMark With {.Angle = mark.Angle, .Up = mark.Up, .Radius = mark.Radius,
                    .X1 = xs.Min() + (mark.X1 - marks.BoxMinX) * scale, .Y1 = ys.Min() + (mark.Y1 - marks.BoxMinY) * scale,
                    .X2 = xs.Min() + (mark.X2 - marks.BoxMinX) * scale, .Y2 = ys.Min() + (mark.Y2 - marks.BoxMinY) * scale}
                bend.Length = Math.Sqrt((bend.X2 - bend.X1) ^ 2 + (bend.Y2 - bend.Y1) ^ 2)
                DrawingBendCheck.ClipToContour(bend, blank.Contour, marks.CompleteLines)
                bends.Add(bend)
            Next
            Dim stepFile = Path.Combine(folder, "kihid.step")
            Dim report As New BentSolidReport With {.SimplifyCorners = True}
            BentSolidStep.Write(stepFile, "kihid", blank.Contour, blank.Holes, bends, 2, report, blank.Cutouts)
            Dim data = BystronicData.LoadEmbedded()
            Dim setup As New BendSetup With {.Material = data.Materials.First(Function(m) m.Name.Contains("S355")), .Thickness = 2, .Machine = PressBrakeMachine.Xpert320Name}
            Dim choice = BendAdvisor.RadiusChoices(data, setup.Material, 2, 2, data.Dies.First(), data.Punches.First(), setup.Machine, False, 90, True).First()
            setup.Die = choice.Die : setup.Punch = choice.Punch
            Dim model = SheetMetalModel.Load(stepFile)
            model.Corners = report
            Dim shop = StepBending.ShopPattern(model, setup)
            If shop.Pattern Is Nothing OrElse shop.CornersMissing Then Throw New Exception("Töökoja laotus: " & String.Join(" | ", shop.Problems))
            ' Sälgu kõrval olevad kaks DOWN-joont on samal teljel: mudelis üks paine kahe lõiguga (üks pingi löök).
            If model.Bends.Count <> 2 OrElse Not model.Bends.Any(Function(b) b.Segments.Count = 2) Then Throw New Exception("Mudelis 2 painet (üks kahe lõiguga), saadi " & model.Bends.Count.ToString())
            If shop.Bends.Count <> 2 Then Throw New Exception("Töökoja laotuses 2 painet, saadi " & shop.Bends.Count.ToString() & ": " & String.Join(" | ", shop.Problems))
            Console.WriteLine("PASS: kihtidega PDF-i laotusest 3D ja töökoja laotus (sälgu kõrval kaks joont ühel teljel, üks UP).")
            FlangeHoles(folder)
        Finally
            Directory.Delete(folder, True)
        End Try
    End Sub

    Private Function F(v As Double) As String
        Return v.ToString("0.###", CultureInfo.InvariantCulture)
    End Function

    Private Function Px(mm As Double) As Double
        Return 100 + mm * MmToPt
    End Function

    Private Function Py(mm As Double) As Double
        Return 300 + mm * MmToPt
    End Function

    Private Function Layer(sb As StringBuilder, tag As String, body As String) As StringBuilder
        Return sb.AppendLine("/OC /" & tag & " BDC").Append(body).AppendLine("EMC")
    End Function

    ' Tekst tähekujudena (üks täidetud tee tähe kohta), lugemissuund (dx, dy), kõrgus h punktides.
    Private Function Text(value As String, x As Double, y As Double, h As Double, dx As Double, dy As Double) As String
        Dim sb As New StringBuilder
        Dim u = 0.0
        Dim place = Function(p As (X As Double, Y As Double)) F(x + p.X * dx - p.Y * dy) & " " & F(y + p.X * dy + p.Y * dx)
        For Each ch In value
            Dim loops As List(Of List(Of (X As Double, Y As Double)))
            Dim width As Double
            If ch = " "c Then
                u += 0.6 * h
                Continue For
            ElseIf ch = "."c Then
                width = 0.2 * h
                loops = {Square(u, 0, width)}.ToList()
            ElseIf ch = ":"c Then
                ' Koolon kahe eraldi punktina (ülemine ja alumine), nagu ODA ekspordis.
                width = 0.2 * h
                sb.Append(SquarePath(Square(u, 0.5 * h, width), place)).AppendLine("f*")
                loops = {Square(u, 0, width)}.ToList()
            ElseIf ch = "°"c Then
                width = 0.3 * h
                Dim outer = Square(u, 0.62 * h, width), inner = Square(u + 0.08 * h, 0.7 * h, 0.14 * h)
                inner.Reverse()
                loops = {outer, inner}.ToList()
            Else
                Dim shape = PdfOutlineText.TemplateOutline(ch.ToString())
                If shape Is Nothing Then Throw New Exception("Mall puudub: " & ch)
                width = shape.SelectMany(Function(l) l).Max(Function(p) p.X) * h
                Dim left = u
                loops = shape.Select(Function(l) l.Select(Function(p) (left + p.X * h, p.Y * h)).ToList()).ToList()
            End If
            For Each l In loops
                sb.Append(SquarePath(l, place))
            Next
            sb.AppendLine("f*")
            u += width + 0.18 * h
        Next
        Return sb.ToString()
    End Function

    Private Function SquarePath(l As List(Of (X As Double, Y As Double)), place As Func(Of (X As Double, Y As Double), String)) As String
        Dim sb As New StringBuilder
        sb.Append(place(l(0))).Append(" m ")
        For Each p In l.Skip(1)
            sb.Append(place(p)).Append(" l ")
        Next
        Return sb.AppendLine("h").ToString()
    End Function

    Private Function Square(x As Double, y As Double, size As Double) As List(Of (X As Double, Y As Double))
        Return New List(Of (X As Double, Y As Double)) From {(x, y), (x + size, y), (x + size, y + size), (x, y + size)}
    End Function

    Private Function Line(x1 As Double, y1 As Double, x2 As Double, y2 As Double) As String
        Return $"{F(Px(x1))} {F(Py(y1))} m {F(Px(x2))} {F(Py(y2))} l S" & vbLf
    End Function

    ' Kriipsjoon eraldi kriipsudena (kriips 15,3 pt, vahe 3,54 pt, lühike kriips 3,54 pt), viimane kriips lõigatakse joone otsas.
    Private Function Dashed(x1 As Double, x2 As Double, y As Double) As String
        Dim sb As New StringBuilder
        Dim a = Px(x1), b = Px(x2)
        Dim pattern = {15.3, 3.54, 3.54, 3.54}
        Dim pos = a, k = 0
        Do While pos < b - 0.001
            Dim len = pattern(k Mod 4)
            If k Mod 2 = 0 Then sb.Append($"{F(pos)} {F(Py(y))} m {F(Math.Min(b, pos + len))} {F(Py(y))} l S").Append(vbLf)
            pos += len
            k += 1
        Loop
        Return sb.ToString()
    End Function

    ' Leht 1: lõige (Z-profiil) ja paksuse viitemõõt "(2)".
    Private Function SectionPage() As String
        Dim sb As New StringBuilder
        Dim visible As New StringBuilder
        visible.AppendLine("0 0 0 RG 0.75 w")
        visible.AppendLine("200 500 m 200 560 l 260 560 l 260 620 l S")
        visible.AppendLine("201.2 500 m 201.2 558.8 l 261.2 558.8 l 261.2 620 l S")
        Layer(sb, "OC1", visible.ToString())
        Layer(sb, "OC4", "0 0 0 rg" & vbLf & Text("(2)", 170, 530, 7, 1, 0))
        Return sb.ToString()
    End Function

    ' Leht 2: lahtilaotus. Alumised äärikud (y 0…40) sälguga x 148,5…151,5 (kuni y 46), ülemine paine y 100.
    Private Function FlatPage() As String
        Dim sb As New StringBuilder
        Dim visible As New StringBuilder
        visible.AppendLine("0 0 0 RG 0.75 w")
        visible.Append(Line(0, 0, SlotLeft, 0)).Append(Line(SlotLeft, 0, SlotLeft, SlotTop)).Append(Line(SlotLeft, SlotTop, SlotRight, SlotTop))
        visible.Append(Line(SlotRight, SlotTop, SlotRight, 0)).Append(Line(SlotRight, 0, PlateW, 0)).Append(Line(PlateW, 0, PlateW, PlateH))
        visible.Append(Line(PlateW, PlateH, 0, PlateH)).Append(Line(0, PlateH, 0, 0))
        For Each cx In {75.0, 225.0}
            Dim r = 4.0, c = 0.5523 * r, cy = 70.0
            Dim p = Function(x As Double, y As Double) F(Px(x)) & " " & F(Py(y))
            visible.AppendLine($"{p(cx + r, cy)} m {p(cx + r, cy + c)} {p(cx + c, cy + r)} {p(cx, cy + r)} c {p(cx - c, cy + r)} {p(cx - r, cy + c)} {p(cx - r, cy)} c " &
                               $"{p(cx - r, cy - c)} {p(cx - c, cy - r)} {p(cx, cy - r)} c {p(cx + c, cy - r)} {p(cx + r, cy - c)} {p(cx + r, cy)} c h S")
        Next
        Layer(sb, "OC1", visible.ToString())
        Dim h = 7.0
        Layer(sb, "OC3", "0 0 0 RG 0.75 w" & vbLf & Dashed(0, SlotLeft, DownY) & Dashed(SlotRight, PlateW, DownY) & "0 0 0 rg" & vbLf &
              Text("DOWN 90.0° R2", Px(20), Py(DownY) + 3, h, 1, 0) & Text("DOWN 90.0° R2", Px(175), Py(DownY) + 3, h, 1, 0))
        Layer(sb, "OC2", "0 0 0 RG 0.75 w" & vbLf & Dashed(0, PlateW, UpY) & "0 0 0 rg" & vbLf & Text("UP 90.0° R2", Px(110), Py(UpY) + 3, h, 1, 0))
        Layer(sb, "OC4", "0 0 0 rg" & vbLf & Text("(300)", Px(130), Py(-15), h, 1, 0) & Text("(140)", Px(PlateW + 15), Py(50), h, 0, 1))
        Layer(sb, "OC5", "0 0 0 rg" & vbLf & Text("SCALE 1:5", 900, 60, 6, 1, 0))
        Return sb.ToString()
    End Function

    ' Ääriku avad, mida lahtilaotuse vaates ei ole (laotus on ainult viiteks), aga mis on painutatud detaili vaates näha: detail
    ' kolme 90° R2 paindega (pikk äärik all, otsaäärikud vasakul ja paremal), paksus 2, painde tsoon 3,6 mm. Ääriku otsevaade on
    ' 244,4 mm pikk (236,4 + 2 × (r + t)), vaba serv all, puutejoon 38,2 mm kõrgusel kihil TANGENT_LINES.
    Private Const Zone As Double = 1.8
    Private Const EndLeft As Double = 30
    Private Const EndRight As Double = 270
    Private Const ViewLength As Double = 244.4

    Private Sub FlangeHoles(folder As String)
        Dim scale = 5 * 25.4 / 72
        Dim pdf = Path.Combine(folder, "aarik.pdf")
        File.WriteAllBytes(pdf, MakePdf(SectionPage(), FlangePage({14.0, 230.4})))
        Dim marks = PdfBendMarks.Read(pdf)
        If marks.Marks.Count <> 3 OrElse Not marks.Marks.All(Function(m) Math.Abs(m.Angle - 90) < 0.01) Then Throw New Exception("Ääriku näidis: kolm 90° painet, leiti " & marks.Marks.Count.ToString() & ": " & String.Join(" | ", marks.Notes))
        Dim view = marks.ViewDocument(scale)
        If view Is Nothing Then Throw New Exception("Ääriku näidis: lahtilaotuse vaade puudub.")
        Dim holes = view.Entities.Circles.ToList()
        If holes.Count <> 4 Then Throw New Exception("Ääriku näidis: 2 ava laotuses + 2 ääriku ava otsevaatest, saadi " & holes.Count.ToString() & ": " & String.Join(" | ", marks.ViewNotes))
        For Each x In {EndLeft + Zone - 4 + 14.0, EndLeft + Zone - 4 + 230.4}
            Dim expected = x
            If Not holes.Any(Function(c) Math.Abs(c.Center.X - expected) < 0.15 AndAlso Math.Abs(c.Center.Y - 15) < 0.15 AndAlso Math.Abs(c.Radius - 4) < 0.1) Then
                Throw New Exception("Ääriku ava peab olema kohal (" & F(expected) & "; 15), saadi " & String.Join(" ", holes.Select(Function(c) "(" & F(c.Center.X) & ";" & F(c.Center.Y) & ")")))
            End If
        Next
        If Not marks.ViewNotes.Any(Function(n) n.Contains("lisasin")) Then Throw New Exception("Lisatud avadest peab olema märkus.")
        Dim blank = FlatBlank.FromDocument(view)
        If blank.Holes.Count <> 4 Then Throw New Exception("Lõikekontuuris 4 ava, saadi " & blank.Holes.Count.ToString())

        ' Üks ava otsast 14 mm: peegelpildis vaade annaks teise koha – ei lisata, märkus.
        Dim lonePdf = Path.Combine(folder, "aarik-yks.pdf")
        File.WriteAllBytes(lonePdf, MakePdf(SectionPage(), FlangePage({14.0})))
        Dim singleMarks = PdfBendMarks.Read(lonePdf)
        Dim singleView = singleMarks.ViewDocument(scale)
        If singleView Is Nothing OrElse singleView.Entities.Circles.Count() <> 2 Then Throw New Exception("Mitmeti paigutatavat ava ei tohi lisada.")
        If Not singleMarks.ViewNotes.Any(Function(n) n.Contains("üheselt")) Then Throw New Exception("Lisamata avast peab olema märkus.")
        Console.WriteLine("PASS: kihtidega PDF: lahtilaotuse vaatest puuduvad ääriku avad tulevad otsevaatest (kaugus vabast servast, r + t otsaäärikute taga); mitmeti paigutatav ava jääb lisamata.")
    End Sub

    Private Function CirclePath(px As Double, py As Double, r As Double) As String
        Dim c = 0.5523 * r
        Dim p = Function(x As Double, y As Double) F(x) & " " & F(y)
        Return $"{p(px + r, py)} m {p(px + r, py + c)} {p(px + c, py + r)} {p(px, py + r)} c {p(px - c, py + r)} {p(px - r, py + c)} {p(px - r, py)} c " &
               $"{p(px - r, py - c)} {p(px - c, py - r)} {p(px, py - r)} c {p(px + c, py - r)} {p(px + r, py - c)} {p(px + r, py)} c h S" & vbLf
    End Function

    Private Function FlangePage(viewHoles As Double()) As String
        Dim sb As New StringBuilder
        Dim visible As New StringBuilder
        Dim left = EndLeft + Zone, right = EndRight - Zone, top = DownY + Zone
        visible.AppendLine("0 0 0 RG 0.75 w")
        visible.Append(Line(left, 0, right, 0)).Append(Line(right, 0, right, top)).Append(Line(right, top, PlateW, top)).Append(Line(PlateW, top, PlateW, PlateH))
        visible.Append(Line(PlateW, PlateH, 0, PlateH)).Append(Line(0, PlateH, 0, top)).Append(Line(0, top, left, top)).Append(Line(left, top, left, 0))
        For Each cx In {75.0, 225.0}
            visible.Append(CirclePath(Px(cx), Py(70), 4 * MmToPt))
        Next
        ' Ääriku otsevaade lehe ülaosas: välispind üleval (42,2), plaadi sisepind 40,2, vaba serv all otsaäärikute vahel.
        Dim vx = Function(mm As Double) 100 + mm * MmToPt
        Dim vy = Function(mm As Double) 620 + mm * MmToPt
        Dim seg = Function(x1 As Double, y1 As Double, x2 As Double, y2 As Double) $"{F(vx(x1))} {F(vy(y1))} m {F(vx(x2))} {F(vy(y2))} l S" & vbLf
        visible.Append(seg(0, 42.2, ViewLength, 42.2)).Append(seg(0, 40.2, ViewLength, 40.2)).Append(seg(0, 42.2, 0, 40.2)).Append(seg(ViewLength, 42.2, ViewLength, 40.2))
        visible.Append(seg(4, 0, ViewLength - 4, 0)).Append(seg(4, 0, 4, 40.2)).Append(seg(ViewLength - 4, 0, ViewLength - 4, 40.2))
        For Each u In viewHoles
            visible.Append(CirclePath(vx(u), vy(15), 4 * MmToPt))
        Next
        Layer(sb, "OC1", visible.ToString())
        Dim tangent As New StringBuilder
        tangent.AppendLine("0 0 1 RG 0.4 w")
        tangent.Append(Line(left, DownY - Zone, right, DownY - Zone)).Append(Line(left, top, right, top))
        For Each x In {EndLeft - Zone, EndLeft + Zone, EndRight - Zone, EndRight + Zone}
            tangent.Append(Line(x, top, x, PlateH))
        Next
        tangent.Append(seg(4, 38.2, ViewLength - 4, 38.2))
        Layer(sb, "OC6", tangent.ToString())
        Dim h = 7.0
        Dim vertical = Function(x As Double) $"{F(Px(x))} {F(Py(top))} m {F(Px(x))} {F(Py(PlateH))} l S" & vbLf
        Layer(sb, "OC3", "0 0 0 RG 0.75 w" & vbLf & Dashed(left, right, DownY) & vertical(EndLeft) & vertical(EndRight) & "0 0 0 rg" & vbLf &
              Text("DOWN 90.0° R2", Px(110), Py(DownY) + 3, h, 1, 0) & Text("DOWN 90.0° R2", Px(EndLeft) - 3, Py(60), h, 0, 1) & Text("DOWN 90.0° R2", Px(EndRight) - 3, Py(60), h, 0, 1))
        Layer(sb, "OC4", "0 0 0 rg" & vbLf & Text("(300)", Px(130), Py(-15), h, 1, 0) & Text("(140)", Px(PlateW + 15), Py(50), h, 0, 1))
        Layer(sb, "OC5", "0 0 0 rg" & vbLf & Text("SCALE 1:5", 900, 60, 6, 1, 0))
        Return sb.ToString()
    End Function

    ' Kahe lehega PDF (A3 rõhtpaigutus), valikulise sisu kihid lehtede ühises Resources-is (/Pages sõlmes, päritakse).
    Private Function MakePdf(page1 As String, page2 As String) As Byte()
        Dim latin = Encoding.Latin1
        Dim layers = {"Visible", "SHEETMETAL_BEND_LINES_UP", "SHEETMETAL_BEND_LINES_DOWN", "ANNOTATION_TEXT", "TITLE_BLOCK", "TANGENT_LINES"}
        Dim properties = String.Join(" ", Enumerable.Range(0, layers.Length).Select(Function(i) "/OC" & (i + 1).ToString(CultureInfo.InvariantCulture) & " " & (7 + i).ToString(CultureInfo.InvariantCulture) & " 0 R"))
        Dim ocgs = String.Join(" ", Enumerable.Range(0, layers.Length).Select(Function(i) (7 + i).ToString(CultureInfo.InvariantCulture) & " 0 R"))
        Dim stream = Function(content As String) As Byte()
                         Dim body = latin.GetBytes(content)
                         Return latin.GetBytes("<< /Length " & body.Length.ToString(CultureInfo.InvariantCulture) & " >>" & vbLf & "stream" & vbLf).Concat(body).Concat(latin.GetBytes(vbLf & "endstream")).ToArray()
                     End Function
        Dim objects As New List(Of Byte()) From {
            latin.GetBytes("<< /Type /Catalog /Pages 2 0 R /OCProperties << /OCGs [" & ocgs & "] /D << /ON [" & ocgs & "] >> >> >>"),
            latin.GetBytes("<< /Type /Pages /Kids [3 0 R 4 0 R] /Count 2 /Resources << /Properties << " & properties & " >> >> >>"),
            latin.GetBytes("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 1190.55 841.89] /Contents 5 0 R >>"),
            latin.GetBytes("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 1190.55 841.89] /Contents 6 0 R >>"),
            stream(page1),
            stream(page2)}
        For Each name In layers
            objects.Add(latin.GetBytes("<< /Type /OCG /Name (" & name & ") >>"))
        Next
        Using output As New MemoryStream
            Dim write = Sub(b As Byte()) output.Write(b, 0, b.Length)
            write(latin.GetBytes("%PDF-1.5" & vbLf))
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
