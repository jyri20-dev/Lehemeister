Imports System.IO
Imports netDxf
Imports netDxf.Entities

' DXF-i ettevalmistus netDxf-iga (1.6.0, DxfNormalization asendab Pythoni normalize): plokk (INSERT, mõõtkava ja pööre) avatakse, atribuut
' muutub tekstiks, SPLINE lähendatakse, kaarega polüjoon jagatakse LINE/ARC-ideks, HATCH ja mõõt jäetakse välja; ettevalmistatud fail avaneb
' eraldajas PART_NAME-režiimis ja sildita režiimis.
Friend Module NormalizationRegression
    Public Sub Run()
        Dim folder = Path.Combine(Path.GetTempPath(), "Normalization-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(folder)
        Try
            BlockWithLabel(folder)
            SplineAndBulge(folder)
            WorldCoordinatesAndLayers(folder)
            Console.WriteLine("PASS: DXF-i ettevalmistus netDxf-iga — plokk mõõtkava ja pöördega lahti, atribuut tekstiks, HATCH ja mõõt välja, SPLINE lähendatud ja kaarega polüjoon LINE/ARC-ideks; eraldaja loeb ettevalmistatud faili.")
        Finally
            Directory.Delete(folder, True)
        End Try
    End Sub

    ' Plokk "PLAAT": 100×50 ristkülik (LWPOLYLINE), ring r=5 ja atribuut; INSERT mõõtkavaga 2 ja pöördega 90°; PART_NAME silt INSERT-i sees; HATCH ja DIMENSION.
    Private Sub BlockWithLabel(folder As String)
        Dim document As New DxfDocument(Header.DxfVersion.AutoCad2010)
        document.DrawingVariables.InsUnits = Units.DrawingUnits.Millimeters
        Dim block As New Blocks.Block("PLAAT")
        block.Entities.Add(New Polyline2D({New Polyline2DVertex(0, 0), New Polyline2DVertex(100, 0), New Polyline2DVertex(100, 50), New Polyline2DVertex(0, 50)}, True))
        block.Entities.Add(New Circle(New Vector2(50, 25), 5))
        block.Entities.Add(New MText("PART_NAME=PLOKK\PQUANTITY=2\PTHICKNESS=5", New Vector3(10, 40, 0), 3))
        block.AttributeDefinitions.Add(New Entities.AttributeDefinition("MARKUS") With {.Value = "Märkus", .Height = 3, .Position = New Vector3(10, 10, 0)})
        Dim insert As New Insert(block, New Vector2(300, 100)) With {.Scale = New Vector3(2, 2, 1), .Rotation = 90}
        document.Entities.Add(insert)
        Dim hatch As New Hatch(HatchPattern.Solid, False)
        hatch.BoundaryPaths.Add(New HatchBoundaryPath({New Line(New Vector2(-100, -100), New Vector2(-90, -100)), New Line(New Vector2(-90, -100), New Vector2(-90, -90)), New Line(New Vector2(-90, -90), New Vector2(-100, -100))}))
        document.Entities.Add(hatch)
        document.Entities.Add(New LinearDimension(New Line(New Vector2(0, -50), New Vector2(100, -50)), 10, 0))
        Dim source = Path.Combine(folder, "plokk.dxf"), output = Path.Combine(folder, "plokk_ettevalmistatud.dxf")
        document.Save(source)
        If Not DxfSorter.DxfPreparation.NeedsNormalization(source) Then Throw New Exception("INSERT-iga joonis vajab ettevalmistust")
        Dim result = DxfSorter.DxfNormalization.Normalize(source, output)
        If result.Skipped.Count = 0 OrElse result.Dropped <> 1 Then Throw New Exception("Mõõt peab olema Skipped-is ja HATCH Dropped: " & result.Skipped.Count & " / " & result.Dropped)
        If DxfSorter.DxfPreparation.NeedsNormalization(output) Then Throw New Exception("Ettevalmistatud fail ei tohi uuesti ettevalmistust vajada")
        Dim prepared = netDxf.DxfDocument.Load(output)
        If prepared Is Nothing Then Throw New Exception("Ettevalmistatud fail ei avane netDxf-is")
        Dim circle = prepared.Entities.Circles.Single()
        ' Keskpunkt (50,25) → mõõtkava 2 → (100,50) → pööre 90° → (-50,100) → + (300,100) = (250,200); raadius 10.
        If Math.Abs(circle.Center.X - 250) > 1e-6 OrElse Math.Abs(circle.Center.Y - 200) > 1e-6 OrElse Math.Abs(circle.Radius - 10) > 1e-9 Then Throw New Exception($"Ploki ring peab olema (250,200) r10: ({circle.Center.X},{circle.Center.Y}) r{circle.Radius}")
        If prepared.Entities.Polylines2D.Count() <> 1 OrElse prepared.Entities.Texts.Count() <> 1 OrElse prepared.Entities.MTexts.Count() <> 1 OrElse prepared.Entities.Hatches.Any() OrElse prepared.Entities.Dimensions.Any() OrElse prepared.Entities.Inserts.Any() Then Throw New Exception("Ettevalmistatud failis peab olema polüjoon, ring ja tekst; HATCH, mõõt ja INSERT välja: " & String.Join(",", prepared.Entities.All.Select(Function(e) e.Type.ToString())))
        Dim drawing As New DxfSorter.Drawing(output)
        If drawing.Mode <> DxfSorter.DrawingMode.PartName OrElse drawing.Parts.Count <> 1 OrElse drawing.Parts(0).Name <> "PLOKK" OrElse drawing.Parts(0).Status <> "Valmis" OrElse drawing.Parts(0).EntityCount <> 2 OrElse drawing.Parts(0).Quantity <> 2 OrElse drawing.Parts(0).Thickness <> "5" Then Throw New Exception("Eraldaja peab leidma ploki detaili PLOKK (2 objekti): " & drawing.Parts.Count & " " & If(drawing.Parts.Count > 0, drawing.Parts(0).Name & " " & drawing.Parts(0).Status & " " & drawing.Parts(0).EntityCount, ""))
        If Not DxfSorter.DxfPreparation.NeedsPreparationForExtraction(source) Then Throw New Exception("Algfail vajab eraldamiseks ettevalmistust (detail plokis)")
    End Sub

    ' SPLINE (suletud, 4 kontrollpunkti) ja kaarega polüjoon (lovi: kaks sirget + kaks poolringi): sildita režiim, kaks detaili.
    Private Sub SplineAndBulge(folder As String)
        Dim document As New DxfDocument(Header.DxfVersion.AutoCad2010)
        document.DrawingVariables.InsUnits = Units.DrawingUnits.Millimeters
        Dim controls = New List(Of Vector3) From {New Vector3(0, 0, 0), New Vector3(60, 0, 0), New Vector3(60, 40, 0), New Vector3(0, 40, 0)}
        document.Entities.Add(New Spline(controls, Nothing, 3, True))
        document.Entities.Add(New Polyline2D({New Polyline2DVertex(200, 0, 0), New Polyline2DVertex(300, 0, 1), New Polyline2DVertex(300, 20, 0), New Polyline2DVertex(200, 20, 1)}, True))
        Dim source = Path.Combine(folder, "kover_s3_2tk.dxf"), output = Path.Combine(folder, "kover_ettevalmistatud_s3_2tk.dxf")
        document.Save(source)
        Dim result = DxfSorter.DxfNormalization.Normalize(source, output, 0.01)
        If result.Approximated <> 2 Then Throw New Exception("Kaks kõverat/polüjoont peab olema töödeldud: " & result.Approximated)
        Dim prepared = netDxf.DxfDocument.Load(output)
        If prepared.Entities.Arcs.Count() <> 2 OrElse prepared.Entities.Splines.Any() OrElse prepared.Entities.Polylines2D.Any() Then Throw New Exception("Lovi peab koosnema kahest kaarest ja sirgetest; SPLINE-i ega polüjoont ei tohi jääda")
        Dim arc = prepared.Entities.Arcs.First()
        If Math.Abs(arc.Radius - 10) > 1e-6 Then Throw New Exception("Poolringi raadius peab olema 10: " & arc.Radius)
        Dim drawing As New DxfSorter.Drawing(output)
        If drawing.Mode <> DxfSorter.DrawingMode.Unlabelled OrElse drawing.Parts.Count <> 2 Then Throw New Exception("Sildita režiimis kaks detaili: " & drawing.Parts.Count & " " & String.Join(" | ", drawing.Warnings))
        If drawing.Parts.Any(Function(p) p.Thickness <> "3" OrElse p.Quantity <> 2) Then Throw New Exception("Failinime paksus ja kogus (s3, 2tk) peavad säilima ettevalmistatud faili nimes")
    End Sub
    Private Sub WorldCoordinatesAndLayers(folder As String)
        Dim document As New DxfDocument(Header.DxfVersion.AutoCad2010)
        Dim frozen As New Tables.Layer("Frozen") With {.IsFrozen = True}
        Dim off As New Tables.Layer("Off") With {.IsVisible = False}
        document.Entities.Add(New Circle(New Vector3(12, 34, 0), 5) With {.Normal = New Vector3(0, 0, -1)})
        document.Entities.Add(New Circle(New Vector2(70, 40), 5) With {.Layer = frozen})
        document.Entities.Add(New Circle(New Vector2(90, 40), 5) With {.Layer = off})
        Dim source = Path.Combine(folder, "kihid_s1.dxf"), output = Path.Combine(folder, "kihid_ettevalmistatud_s1.dxf")
        document.Save(source)
        DxfSorter.DxfNormalization.Normalize(source, output)
        Dim prepared = DxfSorter.DxfStructureCheck.Load(output)
        Dim circle = prepared.Entities.Circles.Single(Function(c) c.Layer.Name = "0")
        If Math.Abs(circle.Center.X - 12) > 1e-6 OrElse Math.Abs(circle.Center.Y - 34) > 1e-6 OrElse circle.Normal.Z <> 1 Then Throw New Exception("−Z ring peab säilitama keskpunkti maailma koordinaatides.")
        If Not prepared.Layers("Frozen").IsFrozen OrElse prepared.Layers("Off").IsVisible Then Throw New Exception("Ettevalmistus peab säilitama kihi nähtavuse.")
        Dim drawing As New DxfSorter.Drawing(output)
        If drawing.Parts.Count <> 1 Then Throw New Exception("Külmutatud või väljalülitatud kihi ring ei tohi saada lõikedetailiks.")
    End Sub
End Module
