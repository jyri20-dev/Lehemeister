Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports DxfSorter.Bending
Imports DxfSorter.Drafting
Imports DxfSorter.Laser

' 1.40.0: imporditud joonise puhastamine kuju järgi (raam, mõõdud, viited, teljed, peitjooned), mõõtkava mõõtudest, õige suurus;
' joonise detailid Painutusse ja Painutuse profiil Joonestusse. Kõik joonised on siin välja mõeldud.
Friend Module SheetSortRegression
    Private Sub Ensure(name As String, ok As Boolean)
        If Not ok Then Throw New InvalidDataException("Joonise import: " & name)
    End Sub

    Private Sub Same(name As String, actual As Double, expected As Double, Optional tolerance As Double = 0.001)
        If Not Math.Abs(actual - expected) <= tolerance Then Throw New InvalidDataException("Joonise import: " & name & ": " & actual.ToString("0.####") & ", ootus " & expected.ToString("0.####"))
    End Sub

    Private NotInheritable Class Sheet
        Public ReadOnly Scan As New SheetScan With {.Width = 420, .Height = 297}
        Public Weight As Double = 0.5
        Public Settled As SheetRole?
        Public Layer As String = ""
        Private group As Integer

        Public Function Line(x1 As Double, y1 As Double, x2 As Double, y2 As Double) As SheetItem
            Return Add(New LaserCurve With {.Kind = LaserCurveKind.Line, .X1 = x1, .Y1 = y1, .X2 = x2, .Y2 = y2})
        End Function

        Public Function Ring(x As Double, y As Double, r As Double) As SheetItem
            Return Add(New LaserCurve With {.Kind = LaserCurveKind.Circle, .CX = x, .CY = y, .Radius = r, .X1 = x + r, .Y1 = y, .X2 = x + r, .Y2 = y})
        End Function

        Private Function Add(curve As LaserCurve) As SheetItem
            group += 1
            Dim item As New SheetItem With {.Curve = curve, .Weight = Weight, .Group = group, .Layer = Layer, .Settled = Settled.HasValue, .Role = If(Settled, SheetRole.Contour)}
            Scan.Items.Add(item)
            Return item
        End Function

        Public Function Box(x As Double, y As Double, w As Double, h As Double) As List(Of SheetItem)
            Return New List(Of SheetItem) From {Line(x, y, x + w, y), Line(x + w, y, x + w, y + h), Line(x + w, y + h, x, y + h), Line(x, y + h, x, y)}
        End Function

        Public Sub Word(text As String, x As Double, y As Double, Optional angle As Double = 0)
            Scan.Words.Add(New SheetWord With {.Value = text, .X = x, .Y = y, .Height = 3, .Width = 2.2 * text.Length, .Angle = angle})
        End Sub

        ' Täidetud nool: tipp ja suund, kuhu tipp näitab.
        Public Sub Arrow(x As Double, y As Double, dx As Double, dy As Double)
            Dim corners = {(X:=x, Y:=y), (X:=x - 3 * dx + 0.5 * dy, Y:=y - 3 * dy - 0.5 * dx), (X:=x - 3 * dx - 0.5 * dy, Y:=y - 3 * dy + 0.5 * dx)}
            group += 1
            Dim one = group
            For i = 0 To 2
                Dim side = Line(corners(i).X, corners(i).Y, corners((i + 1) Mod 3).X, corners((i + 1) Mod 3).Y)
                side.Filled = True
                side.Group = one
            Next
        End Sub

        Public Sub Size(x1 As Double, x2 As Double, from As Double, y As Double, text As String)
            Line(x1, from - 0.5, x1, y - 2)
            Line(x2, from - 0.5, x2, y - 2)
            Line(x1, y, x2, y)
            Arrow(x1, y, -1, 0)
            Arrow(x2, y, 1, 0)
            Word(text, (x1 + x2) / 2, y + 2)
        End Sub

        Public Sub Frame()
            Box(5, 5, 410, 287)
            Box(10, 10, 400, 277)
            For i = 1 To 4
                Line(300, 10 + 8 * i, 410, 10 + 8 * i)
            Next
            Line(300, 10, 300, 42)
            Line(350, 10, 350, 42)
            For Each label In {"NAIDIS OU", "LEHT 1", "PLAAT-01", "t=4", "S235"}
                Word(label, 320, 14 + 8 * (Scan.Words.Count Mod 4))
            Next
        End Sub
    End Class

    ' Väike ruut ja ristkülik jämeda punktisammu juures ei tohi ringiks muutuda; väike ring jääb ringiks.
    Private Sub SmallShapes()
        For Each wide In {1.0, 2.0, 3.0, 6.0}
            Dim square As New List(Of (X As Double, Y As Double)) From {(5, 5), (5 + wide, 5), (5 + wide, 5 + wide), (5, 5 + wide), (5, 5)}
            Dim made = SheetTrace.Curves(square, 0.5)
            Ensure("ruut " & wide.ToString() & " jääb ruuduks", made.Count = 4 AndAlso made.All(Function(curve) curve.Kind = LaserCurveKind.Line))
            Dim turned = square.Select(Function(p) (X:=(p.X - p.Y) * Math.Sqrt(0.5), Y:=(p.X + p.Y) * Math.Sqrt(0.5))).ToList()
            Ensure("pööratud ruut " & wide.ToString(), SheetTrace.Curves(turned, 0.5).All(Function(curve) curve.Kind = LaserCurveKind.Line))
        Next
        For Each count In {12, 24, 48}
            Dim corners = count
            Dim ring = Enumerable.Range(0, corners + 1).Select(Function(k) (X:=Math.Round((20 + 4 * Math.Cos(2 * Math.PI * k / corners)) / 0.24) * 0.24, Y:=Math.Round((20 + 4 * Math.Sin(2 * Math.PI * k / corners)) / 0.24) * 0.24)).ToList()
            Dim made = SheetTrace.Curves(ring, 0.2)
            Ensure("ring " & corners.ToString() & " punktiga", made.Count = 1 AndAlso made(0).Kind = LaserCurveKind.Circle)
        Next
        ' Pikk ava (300 dpi trükk: samm 0,24 punkti, otsa raadius 0,3 mm paberil): otsad jäävad kaarteks.
        Dim grain = 0.24 * 25.4 / 72, good = 0
        For place = 0 To 19
            Dim x0 = 10 + place * 0.037, y0 = 10 + place * 0.053
            Dim slot As New List(Of (X As Double, Y As Double))
            For Each side In {(8.0, -90.0), (0.0, 90.0)}
                For k = 0 To 12
                    Dim angle = (side.Item2 + 15 * k) * Math.PI / 180
                    slot.Add((Math.Round((x0 + side.Item1 + 0.3 * Math.Cos(angle)) / grain) * grain, Math.Round((y0 + 0.3 * Math.Sin(angle)) / grain) * grain))
                Next
            Next
            slot.Add(slot(0))
            If SheetTrace.Curves(slot, grain * 0.85).Where(Function(curve) curve.Kind = LaserCurveKind.Arc).Count() = 2 Then good += 1
        Next
        Ensure("väikese pika ava otsad kaartena (" & good.ToString() & " / 20)", good >= 19)
    End Sub

    Public Sub Run()
        SmallShapes()
        ' ---- Leht nagu PDF-is: jämedam kontuur, peened mõõdud.
        Dim page As New Sheet
        page.Weight = 0.7
        page.Frame()
        Dim outline = page.Box(80, 120, 60, 40)
        Dim hole = page.Ring(96, 140, 4)
        Dim side = page.Box(170, 120, 0.8, 40)
        page.Weight = 0.25
        Dim cross = page.Line(90, 140, 102, 140), up = page.Line(96, 134, 96, 146)
        cross.DashDot = True
        up.DashDot = True
        page.Size(80, 140, 120, 105, "300")
        page.Size(80, 96, 120, 112, "80")
        Dim hidden As New List(Of SheetItem)
        For i = 0 To 9
            hidden.Add(page.Line(82 + 4.5 * i, 124, 85 + 4.5 * i, 124))
        Next
        SheetSort.Classify(page.Scan)
        SheetSort.FindScale(page.Scan, Double.NaN)
        Ensure("kontuur ja ava alles", outline.Concat({hole}).Concat(side).All(Function(one) one.Role = SheetRole.Contour))
        Ensure("ava telgrist", cross.Role = SheetRole.Axis AndAlso up.Role = SheetRole.Axis)
        Ensure("peitjoon", hidden.All(Function(one) one.Role = SheetRole.Hidden))
        Ensure("muud kontuuri ei jäänud", page.Scan.Items.Where(Function(one) one.Role = SheetRole.Contour).Count() = 9)
        Same("raam ja nurgatempel", page.Scan.Count(SheetRole.Sheet), 14)
        Same("vaateid", page.Scan.Views.Count, 2)
        Same("mõõtkava mõõtudest", page.Scan.Factor, 5)
        Ensure("mõõtkava allikas", page.Scan.FactorSource = SheetScaleSource.Dimensions)
        Dim finished = SheetSort.Finish(page.Scan, page.Scan.Items, 5, 80, 120)
        Dim plate = outline.Select(Function(one) finished(page.Scan.Items.IndexOf(one))).ToList()
        Same("õige laius", plate.Max(Function(one) Math.Max(one.X1, one.X2)), 300)
        Same("õige kõrgus", plate.Max(Function(one) Math.Max(one.Y1, one.Y2)), 200)

        ' ---- PDF-i punktid on ümardatud: Finish viib otsad kokku.
        Dim rough As New Sheet
        rough.Scan.Grain = 0.03
        rough.Line(0, 0, 50.01, 0.02)
        rough.Line(50.02, 0, 50, 30.02)
        rough.Line(50, 30, 0.02, 30.01)
        rough.Line(0, 30.02, 0.01, 0.01)
        Dim healed = SheetSort.Finish(rough.Scan, rough.Scan.Items, 10, 0, 0)
        For i = 0 To 3
            Dim a = healed(i), b = healed((i + 1) Mod 4)
            Same("otsad koos", Math.Abs(a.X2 - b.X1) + Math.Abs(a.Y2 - b.Y1), 0, 0.0002)
            Same("sirge", Math.Min(Math.Abs(a.X1 - a.X2), Math.Abs(a.Y1 - a.Y2)), 0, 0.0002)
        Next

        ' ---- Pikk kitsas vaade lehe ülaservas ei ole raam (enne läks see koos raamiga välja).
        Dim high As New Sheet
        high.Frame()
        Dim strip = high.Box(65, 270, 300, 6)
        high.Box(65, 150, 300, 50)
        SheetSort.Classify(high.Scan)
        Ensure("kitsas vaade serva lähedal", strip.All(Function(one) one.Role = SheetRole.Contour))
        Same("raam vaate kõrval", high.Scan.Count(SheetRole.Sheet), 14)

        ' ---- CAD-i joonis: puhastaja võttis raami, kirja ja külgvaate juba välja; ülejäänu eristatakse kuju järgi.
        Dim cad As New Sheet
        cad.Settled = SheetRole.Sheet
        cad.Box(5, 5, 410, 287)
        Dim thin = cad.Box(40, 250, 120, 3)
        cad.Settled = Nothing
        For i = 0 To 4
            cad.Line(300, 5 + 8 * i, 415, 5 + 8 * i)
        Next
        cad.Line(300, 5, 300, 37)
        For Each label In {"NAIDIS OU", "LEHT 1", "PLAAT-02", "t=4"}
            cad.Word(label, 330, 9 + 8 * cad.Scan.Words.Count)
        Next
        Dim body = cad.Box(40, 100, 120, 80)
        Dim ring = cad.Ring(60, 120, 6), port = cad.Ring(100, 251.5, 1)
        ' Viitejoon riiuliga, nool kontuuri serval; telgrist neljas tükis; paindejoon servast servani jääb.
        cad.Arrow(160, 150, -0.8, -0.6)
        Dim leader = cad.Line(160, 150, 180, 165), shelf = cad.Line(180, 165, 200, 165)
        Dim ticks = {cad.Line(60, 120, 63, 120), cad.Line(60, 120, 57, 120), cad.Line(60, 120, 60, 123), cad.Line(60, 120, 60, 117)}
        Dim fold = cad.Line(40, 140, 160, 140)
        SheetSort.Classify(cad.Scan)
        Ensure("detail alles", body.Concat({ring, fold}).All(Function(one) one.Role = SheetRole.Contour))
        Ensure("viitejoon", leader.Role = SheetRole.Measure AndAlso shelf.Role = SheetRole.Measure)
        Ensure("telgrist tükkidena", ticks.All(Function(one) one.Role = SheetRole.Axis))
        Ensure("nurgatempel juba väljas oleva raami küljes", cad.Scan.Items.Where(Function(one) one.Curve.X1 >= 300 AndAlso one.Curve.Y2 <= 37).All(Function(one) one.Role = SheetRole.Sheet))
        Ensure("külgvaade ja selle ava tagasi, raam mitte", thin.Concat({port}).All(Function(one) one.Role = SheetRole.Contour) AndAlso cad.Scan.Items.Take(4).All(Function(one) one.Role = SheetRole.Sheet))

        ' ---- Kontuurikiht: kihil 0 on ainult vormistus.
        Dim named As New Sheet With {.Layer = "CONTOUR"}
        Dim real = named.Box(40, 100, 120, 80)
        named.Layer = "AVAD"
        Dim slot = named.Ring(80, 140, 5)
        named.Layer = "0"
        Dim note = named.Line(100, 180, 110, 195)
        SheetSort.Classify(named.Scan)
        Ensure("kontuurikiht", real.Concat({slot}).All(Function(one) one.Role = SheetRole.Contour) AndAlso note.Role = SheetRole.Measure)

        ' ---- Puhas lõikefail ilma raami ja kirjata: midagi ei võeta välja (enne läks astmega plaadi väliskontuur raamina välja).
        Dim clean As New Sheet
        clean.Scan.Height = 222.6
        For Each side_ In {(0.0, 0.0, 420.0, 0.0), (420.0, 0.0, 420.0, 222.6), (420.0, 222.6, 294.0, 222.6), (294.0, 222.6, 294.0, 210.0), (294.0, 210.0, 0.0, 210.0), (0.0, 210.0, 0.0, 0.0)}
            clean.Line(side_.Item1, side_.Item2, side_.Item3, side_.Item4)
        Next
        clean.Ring(100, 100, 5)
        ' Kõrval on väikesed detailid: seib ja plaadike.
        clean.Scan.Width = 460
        clean.Ring(440, 20, 2.4)
        clean.Box(436, 60, 4, 3)
        SheetSort.Classify(clean.Scan)
        Ensure("puhas lõikefail jääb puutumata", clean.Scan.Items.All(Function(one) one.Role = SheetRole.Contour))
        ' ---- Plaat, mis täidab peaaegu kogu lehe: raam ja nurgatempel välja, plaat alles.
        Dim full As New Sheet
        full.Frame()
        Dim large = full.Box(16, 48, 388, 232)
        Dim bore = full.Ring(100, 150, 8)
        SheetSort.Classify(full.Scan)
        Ensure("suur plaat raami lähedal", large.Concat({bore}).All(Function(one) one.Role = SheetRole.Contour))
        Same("raam suure plaadi ümber", full.Scan.Count(SheetRole.Sheet), 14)
        ' ---- Avad sama peene joonega kui mõõdud ja avad kihil 0, kui kontuur on oma kihil: jäävad alles.
        Dim fine As New Sheet
        fine.Weight = 0.7
        fine.Box(80, 120, 60, 40)
        fine.Weight = 0.25
        Dim openings = New List(Of SheetItem) From {fine.Ring(100, 140, 4)}
        openings.AddRange(fine.Box(115, 135, 10, 6))
        fine.Size(80, 140, 120, 105, "300")
        fine.Size(80, 100, 120, 112, "100")
        Dim bubble = fine.Ring(170, 150, 4)
        fine.Word("3", 170, 150)
        SheetSort.Classify(fine.Scan)
        Ensure("peene joonega avad", openings.All(Function(one) one.Role = SheetRole.Contour) AndAlso bubble.Role = SheetRole.Measure)
        Dim layered As New Sheet With {.Layer = "Outline"}
        layered.Box(40, 100, 120, 80)
        layered.Layer = "0"
        Dim port0 = layered.Ring(60, 120, 4)
        SheetSort.Classify(layered.Scan)
        Ensure("ava kihil 0", port0.Role = SheetRole.Contour)
        ' ---- Tabeli moodi detail: rõhtjooned, avad ja arvud sees ei tee sellest tabelit.
        Dim plate0 As New Sheet
        plate0.Box(40, 100, 120, 80)
        For Each y In {170.0, 174.0}
            plate0.Line(40, y, 160, y)
        Next
        plate0.Line(100, 100, 100, 180)
        plate0.Ring(60, 120, 4)
        For i = 0 To 5
            plate0.Word((20 + i).ToString(), 50 + 15 * i, 150)
        Next
        SheetSort.Classify(plate0.Scan)
        Ensure("detail ei ole tabel", plate0.Scan.Count(SheetRole.Sheet) = 0)

        ' ---- Joonise detailid: kaks plaati, ava ja paindejoon oma plaadi küljes.
        Dim box = Function(x As Double, y As Double, w As Double, h As Double) As DraftCurve()
                      Dim c = {New DPoint(x, y), New DPoint(x + w, y), New DPoint(x + w, y + h), New DPoint(x, y + h)}
                      Return Enumerable.Range(0, 4).Select(Function(i) DraftCurve.Line(c(i), c((i + 1) Mod 4))).ToArray()
                  End Function
        Dim drawn = box(0, 0, 200, 100).Concat(box(300, 0, 50, 50)).Concat({DraftCurve.Circle(New DPoint(40, 50), 5), DraftCurve.Circle(New DPoint(325, 25), 5), DraftCurve.Line(New DPoint(0, 30), New DPoint(200, 30))}).ToList()
        Dim parts = DraftParts.Find(drawn).OrderByDescending(Function(part) part.Members.Count).ToList()
        Same("detaile", parts.Count, 2)
        Ensure("esimese detaili osad", parts(0).Members.OrderBy(Function(i) i).SequenceEqual({0, 1, 2, 3, 8, 10}))
        Ensure("teise detaili osad", parts(1).Members.OrderBy(Function(i) i).SequenceEqual({4, 5, 6, 7, 9}))

        ' ---- Kaks kontuuri failis: Painutus loeb suurima ega pea teist selle väljalõikeks.
        Dim two As New netDxf.DxfDocument()
        For Each curve In drawn.Take(8)
            two.Entities.Add(New netDxf.Entities.Line(New netDxf.Vector2(curve.A.X, curve.A.Y), New netDxf.Vector2(curve.B.X, curve.B.Y)))
        Next
        two.Entities.Add(New netDxf.Entities.Circle(New netDxf.Vector2(40, 50), 5))
        two.Entities.Add(New netDxf.Entities.Circle(New netDxf.Vector2(325, 25), 5))
        Dim blank = FlatBlank.FromDocument(two)
        Ensure("teine detail ei ole väljalõige", blank.InnerLoops = 0 AndAlso blank.Cutouts.Count = 0 AndAlso blank.Holes.Count = 1 AndAlso blank.Separate = 1)
        Same("pindala ilma teise detaili avata", blank.Area, 200 * 100 - Math.PI * 25, 0.01)

        ' ---- 3D: ava, mis jääks uue seina painde alasse või lühendatud plaadist välja, peatab muudatuse (enne kadus see 3D-st vaikselt).
        Dim sheet3 = SheetPart.Plate(box(0, 0, 300, 200), {New List(Of DraftCurve) From {DraftCurve.Circle(New DPoint(293, 100), 5)}}, 2)
        Ensure("ava painde alas", sheet3.WithFlange(New DPoint(300, 0), New DPoint(300, 200), 60, 90, 2, True, inside:=True).Flatten().Problem.Contains("painde alasse"))
        Dim sheet4 = SheetPart.Plate(box(0, 0, 300, 200), {New List(Of DraftCurve) From {DraftCurve.Circle(New DPoint(280, 100), 5)}}, 2)
        Ensure("ava väljaspool plaati", sheet4.Pulled(New DPoint(300, 0), New DPoint(300, 200), -50).Flatten().Problem.Contains("detailist välja"))
        Ensure("ava serva peal", sheet4.Pulled(New DPoint(300, 0), New DPoint(300, 200), -20).Flatten().Problem.Contains("detailist välja"))
        Ensure("ava mahub", sheet4.Pulled(New DPoint(300, 0), New DPoint(300, 200), -10).Flatten().Problem = "")
        Dim file_ = IO.Path.Combine(IO.Path.GetTempPath(), "tasane-plaat.dxf")
        sheet4.ToDxf(3).Save(file_)
        Ensure("tasane plaat ilma paineteta", SheetPart.FromDrawing(file_, 2, 2).Cutouts.Count = 1)
        IO.File.Delete(file_)

        ' ---- Painutuse profiil Joonestusse: laotusest loetud painded on samade mõõtudega.
        For Each shape In {(Sizes:=New Double() {50, 100, 50}, Angles:=New Double() {90, 90}, Ups:={True, True}), (Sizes:=New Double() {40, 120, 60, 30}, Angles:=New Double() {90, 90, 45}, Ups:={True, False, True}),
                           (Sizes:=New Double() {40, 80}, Angles:=New Double() {135}, Ups:={True})}
            Dim profile As New FlatResult With {.OuterSegments = shape.Sizes, .Angles = shape.Angles, .Ups = shape.Ups, .BendRadii = shape.Angles.Select(Function(a) 2.5).ToArray(), .Thickness = 2}
            Dim made = SheetPart.FromProfile(profile, 70)
            Dim flat = made.Flatten()
            Dim marks = flat.Marks.OrderBy(Function(mark) mark.X1).ToList()
            Same("profiili painded", marks.Count, shape.Angles.Length)
            Ensure("profiili nurgad ja suunad", Enumerable.Range(0, marks.Count).All(Function(i) Math.Abs(marks(i).Angle - shape.Angles(i)) < 0.001 AndAlso marks(i).Up = shape.Ups(i)))
            Dim left = flat.Outline.Min(Function(curve) Math.Min(curve.A.X, curve.B.X)), right = flat.Outline.Max(Function(curve) Math.Max(curve.A.X, curve.B.X))
            Dim places = {left}.Concat(marks.Select(Function(mark) mark.X1)).Concat({right}).ToArray()
            For i = 0 To shape.Sizes.Length - 1
                ' Välismõõt = tasane osa + pikendatud pindade lõikeni mõlemas otsas.
                Dim outer = places(i + 1) - places(i)
                For Each number In {i - 1, i}
                    If number < 0 OrElse number >= shape.Angles.Length Then Continue For
                    Dim turn = shape.Angles(number) * Math.PI / 180
                    outer += (2.5 + 2) * Math.Tan(turn / 2) - turn * (2.5 + made.KFactor * 2) / 2
                Next
                Same("profiili külg " & i.ToString(), outer, shape.Sizes(i), 0.001)
            Next
            Same("profiili pikkus", flat.Outline.Max(Function(curve) Math.Max(curve.A.Y, curve.B.Y)), 70)
        Next
        Console.WriteLine("PASS: Joonise import (raam, mõõdud, viited, teljed, peitjooned, külgvaade, mõõtkava), joonise detailid Painutusse ja Painutuse profiil Joonestusse.")
    End Sub
End Module
