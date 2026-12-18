Imports System.IO
Imports netDxf
Imports netDxf.Entities
Imports netDxf.Tables
Imports DxfSorter

' Joonise vaataja ja puhastaja uued valikud (1.13.11, ABVieweri 1. etapp): mõõtmine (lõikepikkus, sisselõiked, pindala, haaramine),
' kihtide peitmine, tekstiotsing, eemaldamine joonetüübi järgi (DXF, DWG, vana DXF) ja kasutamata kirjete eemaldus.
' Kõik joonised on sünteetilised.
Friend Module DrawingSceneRegression
    Private Sub Near(actual As Double, expected As Double, what As String, Optional slack As Double = 0.01)
        If Math.Abs(actual - expected) > slack Then Throw New InvalidDataException($"{what}: oodati {expected:0.###}, saadi {actual:0.###}.")
    End Sub

    Public Sub Run()
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance)
        Dim folder = Path.Combine(Path.GetTempPath(), "DxfScene-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(folder)
        Try
            Dim input = Path.Combine(folder, "plaat.dxf")
            Dim document As New DxfDocument(netDxf.Header.DxfVersion.AutoCad2000)
            document.DrawingVariables.InsUnits = netDxf.Units.DrawingUnits.Millimeters
            Dim cut As New Layer("CUT") With {.Color = AciColor.Red}
            Dim axis As New Layer("AXIS") With {.Linetype = Linetype.Center}
            Dim notes As New Layer("NOTES")
            Dim outline As New Polyline2D(New Polyline2DVertex() {New Polyline2DVertex(0, 0), New Polyline2DVertex(100, 0), New Polyline2DVertex(100, 50), New Polyline2DVertex(0, 50)}, True) With {.Layer = cut}
            document.Entities.Add(outline)
            document.Entities.Add(New Circle(New Vector3(20, 25, 0), 5) With {.Layer = cut})
            ' Pilu 20 × 10 ümarate otstega (bulge 1 = poolring).
            document.Entities.Add(New Polyline2D(New Polyline2DVertex() {New Polyline2DVertex(50, 20), New Polyline2DVertex(70, 20, 1), New Polyline2DVertex(70, 30), New Polyline2DVertex(50, 30, 1)}, True) With {.Layer = cut})
            document.Entities.Add(New Line(New Vector3(-10, 25, 0), New Vector3(110, 25, 0)) With {.Layer = axis})
            document.Entities.Add(New Line(New Vector3(0, 60, 0), New Vector3(100, 60, 0)) With {.Layer = cut, .Linetype = Linetype.Dashed})
            document.Entities.Add(New Text("PL 8 S355", New Vector3(10, 70, 0), 3) With {.Layer = notes})
            document.Entities.Add(New MText("Detail \fArial|b0|i0;076-A", New Vector3(10, 80, 0), 3) With {.Layer = notes})
            document.Entities.Add(New AlignedDimension(New Vector2(0, 0), New Vector2(100, 0), -8) With {.Layer = notes})
            document.Layers.Add(New Layer("KASUTAMATA"))
            document.Blocks.Add(New netDxf.Blocks.Block("KASUTAMATA_PLOKK", New EntityObject() {New Circle(Vector3.Zero, 1)}))
            If Not document.Save(input) Then Throw New InvalidDataException("Vaataja testjoonise loomine ebaõnnestus.")
            Dim original = File.ReadAllBytes(input)

            ' 1. Algne joonis: tekstid, kihid, tekstiotsing.
            Dim note As String = Nothing
            Dim whole = DrawingCleaner.AnalyzeForViewing(input, note)
            If whole.RemovedCount <> 0 OrElse note IsNot Nothing Then Throw New InvalidDataException("Vaatamiseks loetud joonisest ei tohi midagi eemaldada.")
            If Not {"Center", "Dashed", "Continuous"}.All(Function(name) whole.Linetypes.Contains(name, StringComparer.OrdinalIgnoreCase)) Then Throw New InvalidDataException("Joonetüübid: oodati Center, Dashed ja Continuous, saadi " & String.Join(", ", whole.Linetypes))
            Dim scene = whole.Scene()
            If scene.FindText("076-a").Count <> 1 OrElse scene.FindText("pl8").Count <> 1 OrElse scene.FindText("puudub").Count <> 0 Then Throw New InvalidDataException("Tekstiotsing peab leidma teksti suurtähti ja tühikuid eristamata (MTEXT-i vormingukoodideta).")
            If scene.FindText("100").Count <> 1 OrElse scene.FindText("100")(0).Kind <> "Mõõt" Then Throw New InvalidDataException("Tekstiotsing peab leidma ka mõõdu arvu.")
            If scene.FindText("pl8", {"notes"}).Count <> 0 Then Throw New InvalidDataException("Peidetud kihi teksti ei tohi otsing leida.")
            Dim layerList = scene.Layers()
            Dim cutLayer = layerList.Single(Function(l) l.Name = "CUT"), axisLayer = layerList.Single(Function(l) l.Name = "AXIS")
            If cutLayer.Objects <> 4 OrElse axisLayer.Objects <> 1 OrElse layerList.Single(Function(l) l.Name = "NOTES").Texts <> 3 Then Throw New InvalidDataException("Kihtide loend: objektide või tekstide arv ei klapi.")
            Near(axisLayer.Length, 120, "Teljekihi joonte pikkus")
            If Not axisLayer.Linetypes.Contains("Center", StringComparer.OrdinalIgnoreCase) Then Throw New InvalidDataException("Kihi joonetüüp (ByLayer) peab olema kihi oma.")

            ' 2. Eemaldamine joonetüübi järgi: telg kihi joonetüübiga ja kriipsjoon objekti enda joonetüübiga.
            Dim options As New CleaningOptions With {.RemoveDuplicates = False}
            options.ExcludedLinetypes.Add("center")
            options.ExcludedLinetypes.Add("DASHED")
            Dim plan = DrawingCleaner.Analyze(input, options)
            If plan.Removed("Joonetüüp") <> 2 OrElse plan.Removed("Tekst") <> 2 OrElse plan.Removed("Mõõdud") <> 1 OrElse plan.KeptCount <> 3 Then Throw New InvalidDataException($"Joonetüübi järgi pidi eemaldatama 2 joont, alles 3 kontuuri; saadi {plan.Removed("Joonetüüp")} ja {plan.KeptCount}.")

            ' 3. Mõõtmine puhastatud joonisel.
            scene = plan.Scene()
            Dim total = scene.Summary()
            Near(total.CutLength, 340 + 20 * Math.PI, "Lõikepikkus")
            Near(total.NetArea, 4800 - 50 * Math.PI, "Netopindala", 0.5)
            Near(total.Width, 100, "Laius") : Near(total.Height, 50, "Kõrgus")
            If total.Chains <> 3 OrElse total.OpenChains <> 0 OrElse total.Contours <> 3 OrElse total.Approximate Then Throw New InvalidDataException($"Sisselõikeid peab olema 3 kinnist, saadi {total.Chains} (lahtisi {total.OpenChains}), kontuure {total.Contours}.")
            Dim plate = scene.ContourAt(90, 40)
            If plate Is Nothing OrElse plate.Holes <> 2 Then Throw New InvalidDataException("Plaadi kontuuril peab olema 2 ava.")
            Near(plate.Area, 5000, "Plaadi pindala") : Near(plate.Perimeter, 300, "Plaadi ümbermõõt")
            Near(plate.NetArea, 4800 - 50 * Math.PI, "Plaadi netopindala", 0.5)
            Dim slot = scene.ContourAt(60, 25)
            Near(slot.Area, 200 + 25 * Math.PI, "Pilu pindala", 0.5) : Near(slot.Perimeter, 40 + 10 * Math.PI, "Pilu ümbermõõt")
            If scene.ContourAt(300, 300) IsNot Nothing Then Throw New InvalidDataException("Joonisest väljas ei ole kontuuri.")
            Dim snap = scene.Snap(99.6, 49.7, 1)
            If snap.Kind <> "ots" Then Throw New InvalidDataException("Haaramine peab leidma nurga: " & snap.Kind)
            Near(snap.X, 100, "Haaratud nurga X") : Near(snap.Y, 50, "Haaratud nurga Y")
            snap = scene.Snap(20.3, 25.2, 1)
            If snap.Kind <> "keskpunkt" OrElse Math.Abs(snap.X - 20) > 0.000001 OrElse Math.Abs(snap.Y - 25) > 0.000001 Then Throw New InvalidDataException("Haaramine peab leidma ringi keskpunkti.")
            snap = scene.Snap(30, 0.2, 1)
            If snap.Kind <> "joonel" OrElse Math.Abs(snap.Y) > 0.000001 Then Throw New InvalidDataException("Haaramine peab leidma lähima punkti joonel: " & snap.Kind)
            If scene.Snap(30, 10, 1).Kind <> "vaba" Then Throw New InvalidDataException("Tühjal kohal jääb punkt vabaks.")
            Dim hit = scene.Pick(25.2, 25, 1)
            If hit Is Nothing OrElse hit.Curve.Kind <> Laser.LaserCurveKind.Circle OrElse Not scene.DescribePick(hit).StartsWith("Ring Ø10,00", StringComparison.Ordinal) Then Throw New InvalidDataException("Objekti valik peab leidma ringi Ø10: " & scene.DescribePick(hit))
            If Not scene.DescribeDistance(0, 0, 100, 50).StartsWith("Kaugus 111,80 mm", StringComparison.Ordinal) Then Throw New InvalidDataException("Kaugus: " & scene.DescribeDistance(0, 0, 100, 50))
            ' Kihi peitmine: ilma avadeta kontuurita (kõik CUT-kihil) ei jää midagi.
            If scene.Summary({"CUT"}).Objects <> 0 Then Throw New InvalidDataException("Peidetud kihi jooni ei tohi kokkuvõttes olla.")

            ' 4. Kasutamata kirjed: ilma valikuta jäävad, valikuga kaovad; kasutusel kiht säilitab värvi.
            Dim kept = Path.Combine(folder, "alles.dxf"), purgedFile = Path.Combine(folder, "purge.dxf")
            plan.Export(kept)
            Dim keptDocument = DxfDocument.Load(kept)
            If plan.Purged <> 0 OrElse Not keptDocument.Layers.Contains("KASUTAMATA") OrElse Not keptDocument.Blocks.Contains("KASUTAMATA_PLOKK") Then Throw New InvalidDataException("Ilma valikuta ei tohi kasutamata kirjeid eemaldada.")
            options.Purge = True
            Dim purgedPlan = DrawingCleaner.Analyze(input, options)
            purgedPlan.Export(purgedFile)
            Dim purgedDocument = DxfDocument.Load(purgedFile)
            If purgedPlan.Purged < 4 OrElse purgedDocument.Layers.Contains("KASUTAMATA") OrElse purgedDocument.Layers.Contains("NOTES") OrElse purgedDocument.Layers.Contains("AXIS") OrElse purgedDocument.Blocks.Contains("KASUTAMATA_PLOKK") Then
                Throw New InvalidDataException($"Kasutamata kihid ja plokk peavad kaduma (eemaldati {purgedPlan.Purged}).")
            End If
            If purgedDocument.Entities.All.Count() <> 3 OrElse purgedDocument.Layers("CUT").Color.Index <> AciColor.Red.Index OrElse purgedPlan.KeptCount <> plan.KeptCount Then Throw New InvalidDataException("Kasutamata kirjete eemaldus ei tohi muuta geomeetriat ega kasutusel kihti.")
            If Not purgedPlan.Warnings.Any(Function(w) w.Contains("kasutamata kirjet", StringComparison.Ordinal)) Then Throw New InvalidDataException("Kasutamata kirjete eemaldus peab olema hoiatustes kirjas.")
            Near(purgedPlan.Scene().Summary().CutLength, total.CutLength, "Lõikepikkus pärast kasutamata kirjete eemaldust")
            If Not original.SequenceEqual(File.ReadAllBytes(input)) Then Throw New InvalidDataException("Algfail ei tohi muutuda.")

            LegacyLinetypes(folder)
            DwgLinetypes(folder)
            Console.WriteLine("PASS: joonise vaataja — lõikepikkus, sisselõiked, pindala, haaramine, kihid, tekstiotsing, joonetüübi järgi eemaldus (DXF, DWG, R12) ja kasutamata kirjed.")
        Finally
            Directory.Delete(folder, True)
        End Try
    End Sub

    ' Vana DXF: joonetüüp objekti koodist 6 või kihi tabelist.
    Private Sub LegacyLinetypes(folder As String)
        Dim text = String.Join(vbCrLf, {"0", "SECTION", "2", "HEADER", "9", "$ACADVER", "1", "AC1009", "0", "ENDSEC",
            "0", "SECTION", "2", "TABLES", "0", "TABLE", "2", "LAYER", "70", "2",
            "0", "LAYER", "2", "CUT", "70", "0", "62", "7", "6", "CONTINUOUS",
            "0", "LAYER", "2", "TELG", "70", "0", "62", "1", "6", "CENTER", "0", "ENDTAB", "0", "ENDSEC",
            "0", "SECTION", "2", "ENTITIES",
            "0", "LINE", "8", "CUT", "10", "0.0", "20", "0.0", "30", "0.0", "11", "100.0", "21", "0.0", "31", "0.0",
            "0", "LINE", "8", "TELG", "10", "0.0", "20", "5.0", "30", "0.0", "11", "100.0", "21", "5.0", "31", "0.0",
            "0", "LINE", "8", "CUT", "6", "HIDDEN", "10", "0.0", "20", "9.0", "30", "0.0", "11", "100.0", "21", "9.0", "31", "0.0",
            "0", "CIRCLE", "8", "CUT", "10", "25.0", "20", "25.0", "30", "0.0", "40", "5.0",
            "0", "ENDSEC", "0", "EOF", ""})
        Dim input = Path.Combine(folder, "r12-joonetyybid.dxf")
        File.WriteAllText(input, text, System.Text.Encoding.ASCII)
        Dim options As New CleaningOptions With {.Purge = True}
        options.ExcludedLinetypes.Add("Center")
        options.ExcludedLinetypes.Add("Hidden")
        Dim plan = DrawingCleaner.Analyze(input, options)
        If plan.Removed("Joonetüüp") <> 2 OrElse plan.KeptCount <> 2 OrElse Not plan.Linetypes.Contains("CENTER") OrElse Not plan.Linetypes.Contains("HIDDEN") Then Throw New InvalidDataException($"Vana DXF: joonetüübi järgi pidi eemaldatama 2 joont, saadi {plan.Removed("Joonetüüp")}.")
        If Not plan.Warnings.Any(Function(w) w.Contains("Kasutamata kihte", StringComparison.Ordinal)) Then Throw New InvalidDataException("Vana DXF: peab ütlema, et kasutamata kirjeid ei eemaldatud.")
        Near(plan.Scene().Summary().CutLength, 100 + 10 * Math.PI, "Vana DXF-i lõikepikkus")
    End Sub

    Private Sub DwgLinetypes(folder As String)
        Dim input = Path.Combine(folder, "joonetyybid.dwg")
        Dim document As New ACadSharp.CadDocument
        document.Header.InsUnits = ACadSharp.Types.Units.UnitsType.Millimeters
        Dim center As New ACadSharp.Tables.LineType("CENTER")
        document.LineTypes.Add(center)
        Dim axis As New ACadSharp.Tables.Layer("TELG") With {.LineType = center}
        document.Layers.Add(axis)
        document.Entities.Add(New ACadSharp.Entities.Line With {.StartPoint = New CSMath.XYZ(0, 0, 0), .EndPoint = New CSMath.XYZ(100, 0, 0)})
        document.Entities.Add(New ACadSharp.Entities.Line With {.StartPoint = New CSMath.XYZ(0, 5, 0), .EndPoint = New CSMath.XYZ(100, 5, 0), .Layer = axis})
        document.Entities.Add(New ACadSharp.Entities.Line With {.StartPoint = New CSMath.XYZ(0, 9, 0), .EndPoint = New CSMath.XYZ(100, 9, 0), .LineType = center})
        ACadSharp.IO.DwgWriter.Write(input, document)
        Dim options As New CleaningOptions
        options.ExcludedLinetypes.Add("Center")
        Dim plan = DrawingCleaner.Analyze(input, options)
        If plan.Removed("Joonetüüp") <> 2 OrElse plan.KeptCount <> 1 OrElse Not plan.Linetypes.Contains("CENTER", StringComparer.OrdinalIgnoreCase) Then Throw New InvalidDataException($"DWG: joonetüübi järgi pidi eemaldatama 2 joont, saadi {plan.Removed("Joonetüüp")} (alles {plan.KeptCount}).")
        Near(plan.Scene().Summary().CutLength, 100, "DWG lõikepikkus")
    End Sub
End Module
