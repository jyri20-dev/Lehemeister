Imports System.IO
Imports netDxf
Imports netDxf.Entities
Imports DxfSorter
Imports DxfSorter.Bending
Imports DxfSorter.Import

' Vaataja 2. etapp (1.13.12, ABVieweri funktsioonid): kahe joonise võrdlus, joonis PDF-iks (mõõtkava, mitu lehte), 3D-vaate
' lõige (ristlõike pindala, lõikejoon) ja 3D-mõõtmine (punkt pinnal, tipu haaramine). Kõik andmed on sünteetilised.
Friend Module ViewerStage2Regression
    Private Sub Near(actual As Double, expected As Double, what As String, Optional slack As Double = 0.01)
        If Math.Abs(actual - expected) > slack Then Throw New InvalidDataException($"{what}: oodati {expected:0.###}, saadi {actual:0.###}.")
    End Sub

    Private Function Plate(width As Double, height As Double, dx As Double, dy As Double, holeX As Double, extra As Boolean, note As String) As DrawingScene
        Dim document As New DxfDocument(netDxf.Header.DxfVersion.AutoCad2000)
        document.Entities.Add(New Polyline2D(New Polyline2DVertex() {New Polyline2DVertex(dx, dy), New Polyline2DVertex(dx + width, dy), New Polyline2DVertex(dx + width, dy + height), New Polyline2DVertex(dx, dy + height)}, True))
        document.Entities.Add(New Circle(New Vector3(dx + holeX, dy + height / 2, 0), 10))
        document.Entities.Add(New Arc(New Vector3(dx + width / 2, dy + height / 2, 0), 15, 0, 90))
        If extra Then document.Entities.Add(New Line(New Vector3(dx + 10, dy + 10, 0), New Vector3(dx + 40, dy + 10, 0)))
        document.Entities.Add(New Text(note, New Vector3(dx + 5, dy + height + 5, 0), 5))
        Return DrawingScene.FromDocument(document)
    End Function

    Private Function Face(a As Vec3, b As Vec3, c As Vec3, d As Vec3, normal As Vec3) As MeshQuad
        Return New MeshQuad With {.Corners = {a, b, c, d}, .Normal = normal}
    End Function

    ' Risttahukas (x0…x1, y0…y1, z0…z1); inward = normaalid sissepoole (õõnsuse sein).
    Private Function Box(x0 As Double, y0 As Double, z0 As Double, x1 As Double, y1 As Double, z1 As Double, Optional inward As Boolean = False) As List(Of MeshQuad)
        Dim s = If(inward, -1.0, 1.0)
        Return New List(Of MeshQuad) From {
            Face(New Vec3(x0, y0, z1), New Vec3(x1, y0, z1), New Vec3(x1, y1, z1), New Vec3(x0, y1, z1), New Vec3(0, 0, s)),
            Face(New Vec3(x0, y0, z0), New Vec3(x0, y1, z0), New Vec3(x1, y1, z0), New Vec3(x1, y0, z0), New Vec3(0, 0, -s)),
            Face(New Vec3(x0, y0, z0), New Vec3(x1, y0, z0), New Vec3(x1, y0, z1), New Vec3(x0, y0, z1), New Vec3(0, -s, 0)),
            Face(New Vec3(x0, y1, z0), New Vec3(x0, y1, z1), New Vec3(x1, y1, z1), New Vec3(x1, y1, z0), New Vec3(0, s, 0)),
            Face(New Vec3(x0, y0, z0), New Vec3(x0, y0, z1), New Vec3(x0, y1, z1), New Vec3(x0, y1, z0), New Vec3(-s, 0, 0)),
            Face(New Vec3(x1, y0, z0), New Vec3(x1, y1, z0), New Vec3(x1, y1, z1), New Vec3(x1, y0, z1), New Vec3(s, 0, 0))}
    End Function

    Public Sub Run()
        ' 1. Võrdlus: sama joonis teise nullpunktiga, ava nihutatud ja üks joon lisatud.
        Dim first = Plate(200, 100, 0, 0, 50, False, "PL 8")
        Dim same = Plate(200, 100, 0, 0, 50, False, "PL 8")
        Dim equal = DrawingCompare.Compare(first, same)
        If Not equal.Same OrElse equal.Common.Count <> 6 Then Throw New InvalidDataException("Sama joonise võrdlus peab andma 6 ühist joont ja mitte ühtegi erinevust: " & equal.Describe())
        Dim changed = Plate(200, 100, 500, 300, 60, True, "PL 10")
        Dim difference = DrawingCompare.Compare(first, changed)
        If difference.Same OrElse difference.Common.Count <> 5 OrElse difference.OnlyFirst.Count <> 1 OrElse difference.OnlySecond.Count <> 2 Then Throw New InvalidDataException("Võrdlus: oodati 5 ühist, 1 ainult esimeses (ava) ja 2 ainult teises (ava ja joon): " & difference.Describe())
        Near(difference.ShiftX, -500, "Võrdluse nihe X") : Near(difference.ShiftY, -300, "Võrdluse nihe Y")
        Dim movedHole = difference.OnlySecond.Single(Function(c) c.Kind = Laser.LaserCurveKind.Circle)
        Near(movedHole.CX, 60, "Teise joonise ava esimese koordinaatides")
        If difference.TextsOnlyFirst.Count <> 1 OrElse difference.TextsOnlySecond.Count <> 1 OrElse difference.TextsOnlySecond(0).Value <> "PL 10" Then Throw New InvalidDataException("Võrdlus peab leidma muutunud teksti.")
        If Not difference.Describe().Contains("erinevad") Then Throw New InvalidDataException("Võrdluse kirjeldus: " & difference.Describe())

        ' 2. PDF: kaks lehte, 200 × 100 mahub A4-le 1:1, 500 × 300 läheb 1:2; paberil peab mõõt klappima.
        Dim large = Plate(500, 300, 1000, 1000, 100, False, "Suur plaat")
        Dim infos As New List(Of PdfSheetInfo)
        Dim bytes = ScenePdf.Write({New PdfSheet With {.Title = "väike", .Scene = first}, New PdfSheet With {.Title = "suur õäöüšž", .Scene = large}}, "A4", True, infos)
        If infos.Count <> 2 OrElse infos(0).ScaleText <> "1:1" OrElse infos(1).ScaleText <> "1:2" Then Throw New InvalidDataException("PDF-i mõõtkava: oodati 1:1 ja 1:2, saadi " & String.Join(", ", infos.Select(Function(i) i.ScaleText)))
        Near(infos(1).WidthMm, 297, "A4 rõhtsalt") : Near(infos(1).HeightMm, 210, "A4 rõhtsalt")
        If ScenePdf.Layout(100, 300, "A3").WidthMm <> 297 OrElse ScenePdf.Layout(3000, 1500, "A3").ScaleText <> "1:10" OrElse ScenePdf.Layout(20, 10, "A4").ScaleText <> "10:1" Then Throw New InvalidDataException("PDF-i lehe valik (A3 püsti, 1:10, 10:1) ei klapi.")
        Dim folder = Path.Combine(Path.GetTempPath(), "DxfViewer2-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(folder)
        Try
            Dim pdf = Path.Combine(folder, "joonised.pdf")
            File.WriteAllBytes(pdf, bytes)
            If PdfImporter.PageCount(pdf) <> 2 Then Throw New InvalidDataException("PDF-is peab olema kaks lehte.")
            Dim text = PdfImporter.PlainText(pdf)
            If Not text.Contains("1:2") OrElse Not text.Contains("suur õäöüšž") OrElse Not text.Contains("PL 8") Then Throw New InvalidDataException("PDF-i tekst (jalus, täpitähed, joonise tekst) puudub: " & text)
            Dim page = PdfImporter.Import(pdf, New PdfImportOptions With {.Page = 2, .ScaleFactor = 1, .IncludeTexts = False})
            Dim xs As New List(Of Double), ys As New List(Of Double)
            For Each line In page.Lines
                xs.Add(line.X1) : xs.Add(line.X2) : ys.Add(line.Y1) : ys.Add(line.Y2)
            Next
            For Each polyline In page.Polylines
                xs.AddRange(polyline.Points.Select(Function(p) p.X)) : ys.AddRange(polyline.Points.Select(Function(p) p.Y))
            Next
            For Each circle In page.Circles
                xs.Add(circle.X - circle.R) : xs.Add(circle.X + circle.R) : ys.Add(circle.Y - circle.R) : ys.Add(circle.Y + circle.R)
            Next
            If xs.Count = 0 Then Throw New InvalidDataException("PDF-i teisel lehel ei ole jooni.")
            Near(xs.Max() - xs.Min(), 250, "PDF-i lehel 500 mm mõõtkavas 1:2", 0.5)
            Near(ys.Max() - ys.Min(), 150, "PDF-i lehel 300 mm mõõtkavas 1:2", 0.5)
            ' Võrdluse leht (värvilised erinevused) peab samuti olema loetav PDF.
            File.WriteAllBytes(pdf, ScenePdf.Write({New PdfSheet With {.Title = "võrdlus", .Scene = first, .Difference = difference}}))
            If PdfImporter.PageCount(pdf) <> 1 Then Throw New InvalidDataException("Võrdluse PDF-is peab olema üks leht.")
        Finally
            Directory.Delete(folder, True)
        End Try

        ' 3. 3D lõige: toru 100 × 60 × 20, sein 5 (õõnsus piki X-i) – ristlõige 60 × 20, pindala 1200 − 500.
        Dim tube = Box(0, 0, 0, 100, 60, 20)
        Dim cavity = Box(0, 5, 5, 100, 55, 15, inward:=True)
        ' Õõnsuse otsad on lahti: otsaseinad on rõngad, mida siin ei modelleerita (lõige neid ei läbi).
        Dim model = tube.Where(Function(q) q.Normal.X = 0).Concat(cavity.Where(Function(q) q.Normal.X = 0)).ToList()
        Dim section As MeshSection = Nothing
        Dim kept = MeshMeasure.Cut(model, 0, 40, False, section)
        Near(section.Width, 60, "Ristlõike laius") : Near(section.Height, 20, "Ristlõike kõrgus")
        Near(section.Length, 160 + 120, "Lõikejoone pikkus")
        If section.Loops <> 2 OrElse section.OpenEnds <> 0 Then Throw New InvalidDataException($"Ristlõikes peab olema 2 kinnist kontuuri, saadi {section.Loops} (lahtisi otsi {section.OpenEnds}).")
        Near(section.Area, 1200 - 500, "Ristlõike pindala")
        Near(MeshMeasure.Range(kept, 0).Max, 40, "Lõigatud võrgu ulatus")
        Near(MeshMeasure.Range(MeshMeasure.Cut(model, 0, 40, True, section), 0).Min, 40, "Teine pool")
        If Not section.Describe().Contains("pindala 700,00") Then Throw New InvalidDataException("Lõike kirjeldus: " & section.Describe())
        MeshMeasure.Cut(model, 0, 150, False, section)
        If section.Segments.Count <> 0 OrElse Not section.Describe().Contains("ei läbi") Then Throw New InvalidDataException("Detailist väljas olev tasapind ei tohi lõikejoont anda.")
        ' Sama kolmnurkvõrguna (veeb).
        Dim points As New List(Of Single), triangles As New List(Of Integer)
        For Each quad In model
            Dim start = points.Count \ 3
            For Each corner In quad.Corners
                points.Add(CSng(corner.X)) : points.Add(CSng(corner.Y)) : points.Add(CSng(corner.Z))
            Next
            triangles.AddRange({start, start + 1, start + 2, start, start + 2, start + 3})
        Next
        Dim cut = MeshMeasure.CutTriangles(points.ToArray(), triangles.ToArray(), 1, 30, False, section)
        ' Y = 30: läbib ülemist ja alumist seina (kumbki 5 paks, 100 pikk) – kaks ristkülikut 100 × 5 (otsad lahti → kinnist kontuuri pole).
        Near(section.Length, 400, "Kolmnurkvõrgu lõikejoon")
        If cut.Triangles.Length = 0 OrElse MeshMeasure.Range(cut.Points, 1).Max > 30.001 Then Throw New InvalidDataException("Kolmnurkvõrgu lõige ei jätnud õiget poolt.")
        Dim whole = Box(0, 0, 0, 100, 60, 20)
        MeshMeasure.Cut(whole, 2, 10, False, section)
        Near(section.Area, 6000, "Täiskeha ristlõige Z = 10") : Near(section.Length, 320, "Täiskeha lõikejoon")

        ' 4. 3D mõõtmine: pealtvaade (pitch 90 = vaataja +Y suunas … siin vaade otse +Z poolt: yaw 0, pitch 0).
        Dim centre As Vec3
        BendGeometry.Bounds(whole, centre)
        Dim hit = MeshMeasure.Pick(whole, centre, 0, 0, 10, 5, 2)
        If hit Is Nothing OrElse hit.Snapped Then Throw New InvalidDataException("Klõps pinna keskel peab andma pinna punkti (ilma haaramiseta).")
        Near(hit.Point.X, 60, "Pinna punkt X") : Near(hit.Point.Y, 35, "Pinna punkt Y") : Near(hit.Point.Z, 20, "Pinna punkt Z (eesmine pind)")
        Dim corner1 = MeshMeasure.Pick(whole, centre, 0, 0, -49, -29, 2), corner2 = MeshMeasure.Pick(whole, centre, 0, 0, 49.5, 29.5, 2)
        If corner1 Is Nothing OrElse corner2 Is Nothing OrElse Not corner1.Snapped OrElse Not corner2.Snapped Then Throw New InvalidDataException("Klõps nurga lähedal peab haarama tipu.")
        Dim described = MeshMeasure.DescribeDistance(corner1.Point, corner2.Point)
        If Not described.Contains("116,62") OrElse Not described.Contains("ΔX 100,00") OrElse Not described.Contains("ΔZ 0,00") Then Throw New InvalidDataException("3D kaugus: " & described)
        If MeshMeasure.Pick(whole, centre, 0, 0, 80, 0, 2) IsNot Nothing Then Throw New InvalidDataException("Klõps detailist mööda ei tohi punkti anda.")
        ' Pööratud vaade: tagasi teisendus peab andma punkti, mille projektsioon on klõpsu koht.
        Dim turned = MeshMeasure.Pick(whole, centre, -35, 25, 5, 3, 0)
        Dim back = MeshMeasure.ToView(turned.Point, centre, -35, 25)
        Near(back.X, 5, "Pööratud vaate punkt X", 0.000001) : Near(back.Y, 3, "Pööratud vaate punkt Y", 0.000001)

        Console.WriteLine("PASS: vaataja 2. etapp — jooniste võrdlus (nihe, erinevad jooned ja tekstid), PDF (kaks lehte, mõõtkava 1:1 ja 1:2), 3D lõige (ristlõike pindala) ja 3D mõõtmine.")
    End Sub
End Module
