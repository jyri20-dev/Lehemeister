Imports System.IO
Imports netDxf
Imports netDxf.Entities
Imports DxfSorter.Checks.CutPartChecks

' E3a: lõikedetaili eksport (CutPartExport, docs/cut-part.md §3): mm, kiht CUT täpsete kaartega, mõõtkava geomeetrial, detail nullpunktis,
' BEND/ANNOTATION valitud vaate sees, üks detail faili kohta, CreateNew ja taasavamine. Failid jäävad väljundkausta (CI: verify_sidecars.py).
Module CutPartExportRegression
    Private output As String
    Private temp As String

    Public Sub Run(fixtures As String, outputFolder As String, workFolder As String)
        output = outputFolder
        temp = workFolder
        Check("Eksport: 1:6 DXF → 100 × 50 mm, auk CIRCLE r 5", Sub() ExportScale6(fixtures, "scale6.dxf"))
        Check("Eksport: 1:6 DWG annab sama tulemuse kui DXF", Sub() ExportScale6(fixtures, "scale6.dwg"))
        Check("Eksport: kaared jäävad kaarteks ka mõõtkavas 1:6", AddressOf ExportArcsAtScale)
        Check("Eksport: painutus BEND, märgistus ANNOTATION, lahtine joon lõikekihil välja", AddressOf ExportLayers)
        Check("Eksport: kaks detaili → kaks faili, suurem enne", AddressOf ExportTwoParts)
        Check("Eksport: kinnitamata päringut ei ekspordita, olemasolevat faili üle ei kirjutata, vale failide arv keelatakse", AddressOf ExportRefusals)
        Check("Eksport: SPLINE kontuur kirjutatakse polüjoonena ja märgitakse", AddressOf ExportApproximation)
        Check("Eksport: plokina detail, ploki painutus BEND ja märgistus ANNOTATION", AddressOf ExportBlockPart)
        Check("Eksport: lähendatud kontuuri algobjekt (SPLINE, ELLIPSE) ei ole välja jäetud ega BEND/ANNOTATION", AddressOf ExportApproximatedSources)
        Check("Eksport: algfail muutus pärast analüüsi → rida keeldub, faile ei teki, teine rida salvestub; uus analüüs salvestab", AddressOf ExportStaleSource)
    End Sub

    Private Function RowFor(path As String) As DxfSorter.CutPartRow
        Dim row As New DxfSorter.CutPartRow(path)
        row.Assign(DxfSorter.DrawingPrepAnalysis.Analyze(path))
        Return row
    End Function

    ' Operaator kinnitab rea (CutPartRow.TrySetReviewed): Export võtab vastu ainult kinnitatud päringu.
    Private Sub Confirm(row As DxfSorter.CutPartRow, name As String)
        Dim reason As String = Nothing
        Require(row.TrySetReviewed(True, reason), name & ": kinnitus " & reason)
    End Sub

    ' Joonis netDxf-iga (mm) ja selle eksport kinnitatud reana (mõõtkava käsitsi, kui antud).
    Private Function ExportDrawing(name As String, document As DxfDocument, Optional scaleText As String = Nothing) As (Row As DxfSorter.CutPartRow, Files As List(Of DxfSorter.CutPartFile))
        Dim drawingFile = Path.Combine(temp, name & ".dxf")
        document.DrawingVariables.InsUnits = Units.DrawingUnits.Millimeters
        document.Save(drawingFile)
        Dim row = RowFor(drawingFile)
        If scaleText IsNot Nothing Then row.SetScaleText(scaleText)
        Require(row.CanExport, name & ": rida peab olema eksporditav, sai " & row.Level.ToString() & " " & row.Status)
        Confirm(row, name)
        Dim folder = Path.Combine(output, name)
        Dim targets = DxfSorter.CutPartExport.FileNames(Path.GetFileNameWithoutExtension(drawingFile), row.Result.PartCount).Select(Function(n) Path.Combine(folder, n)).ToList()
        Return (row, DxfSorter.CutPartExport.Export(row.ToRequest(targets)))
    End Function

    Private Function Reopen(path As String) As DxfDocument
        Dim document = DxfDocument.Load(path)
        Require(document IsNot Nothing, "väljund ei avanenud: " & path)
        document.Entities.ActiveLayout = "Model"
        Return document
    End Function

    Private Sub ExportScale6(fixtures As String, name As String)
        Dim row = RowFor(Path.Combine(fixtures, name))
        Dim reason As String = Nothing
        Require(row.TrySetReviewed(True, reason), name & ": kinnitus " & reason)
        Dim target = Path.Combine(output, Path.GetFileNameWithoutExtension(name) & "-" & Path.GetExtension(name).TrimStart("."c), "scale6_detail.dxf")
        Dim files = DxfSorter.CutPartExport.Export(row.ToRequest({target}))
        Require(files.Count = 1 AndAlso File.Exists(target), name & ": üks fail")
        Dim info = files(0)
        Require(Near(info.WidthMm, 100, 0.000001) AndAlso Near(info.HeightMm, 50, 0.000001) AndAlso info.Outer = 1 AndAlso info.Holes = 1 AndAlso info.ApproximatedEdges = 0, name & ": 100 × 50 mm, 1 auk, täpne; sai " & info.WidthMm.ToString() & " × " & info.HeightMm.ToString())
        Require(Near(info.AreaMm2, 5000 - Math.PI * 25, 0.000001), name & ": pindala 5000 − π·25, sai " & info.AreaMm2.ToString())
        Dim document = Reopen(target)
        Require(document.DrawingVariables.InsUnits = Units.DrawingUnits.Millimeters, name & ": $INSUNITS = 4")
        Dim entities = document.Entities.All.ToList()
        Require(entities.Count = 2 AndAlso entities.All(Function(e) e.Layer.Name = "CUT"), name & ": 2 objekti kihil CUT, sai " & entities.Count.ToString())
        Dim outline = document.Entities.Polylines2D.Single()
        Require(outline.IsClosed AndAlso outline.Vertexes.Count = 4 AndAlso outline.Vertexes.All(Function(v) v.Bulge = 0), name & ": välisäär suletud LWPOLYLINE 4 tipuga")
        Require(Near(outline.Vertexes.Min(Function(v) v.Position.X), 0, 0.000001) AndAlso Near(outline.Vertexes.Max(Function(v) v.Position.X), 100, 0.000001) AndAlso Near(outline.Vertexes.Min(Function(v) v.Position.Y), 0, 0.000001) AndAlso Near(outline.Vertexes.Max(Function(v) v.Position.Y), 50, 0.000001), name & ": detail algab nullpunktist")
        Dim hole = document.Entities.Circles.Single()
        Require(Near(hole.Radius, 5, 0.000000001) AndAlso Near(hole.Center.X, 50, 0.000001) AndAlso Near(hole.Center.Y, 25, 0.000001), name & ": auk CIRCLE (50,25) r 5, sai r " & hole.Radius.ToString())
    End Sub

    Private Sub ExportArcsAtScale()
        Dim document As New DxfDocument()
        document.Entities.Add(New Polyline2D({New Polyline2DVertex(0, 0, 0), New Polyline2DVertex(15, 0, Math.Tan(Math.PI / 8)), New Polyline2DVertex(17, 2, 0), New Polyline2DVertex(17, 10, 0), New Polyline2DVertex(0, 10, 0)}, True))
        document.Entities.Add(New Line(New Vector3(3, 4, 0), New Vector3(8, 4, 0)))
        document.Entities.Add(New Arc(New Vector3(8, 5, 0), 1, -90, 90))
        document.Entities.Add(New Line(New Vector3(8, 6, 0), New Vector3(3, 6, 0)))
        document.Entities.Add(New Arc(New Vector3(3, 5, 0), 1, 90, 270))
        document.Entities.Add(New Circle(New Vector3(13, 6, 0), 1.25))
        Dim result = ExportDrawing("arcs-x6", document, "6")
        Dim info = result.Files.Single()
        Require(info.ApproximatedEdges = 0 AndAlso info.Arcs = 3 AndAlso info.Circles = 1 AndAlso info.Lines = 6, "kaared 3 (ümardus + 2 pilu), ring 1, sirged 6; sai " & info.Arcs.ToString() & "/" & info.Circles.ToString() & "/" & info.Lines.ToString())
        Dim reopened = Reopen(info.Path)
        Require(Near(reopened.Entities.Circles.Single().Radius, 7.5, 0.000000001), "ring r 1,25 × 6 = 7,5")
        ' Kumerusega lõigu raadius: chord·(1+b²)/(4|b|); kõik peavad olema algraadius × 6 (12 ümardusel, 6 pilul).
        Dim radii As New List(Of Double)
        For Each poly In reopened.Entities.Polylines2D
            For i = 0 To poly.Vertexes.Count - 1
                Dim v = poly.Vertexes(i), w = poly.Vertexes((i + 1) Mod poly.Vertexes.Count)
                If v.Bulge = 0 Then Continue For
                radii.Add(Vector2.Distance(v.Position, w.Position) * (1 + v.Bulge * v.Bulge) / (4 * Math.Abs(v.Bulge)))
            Next
        Next
        Require(radii.Count = 3 AndAlso radii.Where(Function(r) Near(r, 12, 0.000000001)).Count() = 1 AndAlso radii.Where(Function(r) Near(r, 6, 0.000000001)).Count() = 2, "raadiused 12, 6, 6; sai " & String.Join(", ", radii))
    End Sub

    Private Sub ExportLayers()
        Dim document As New DxfDocument()
        document.Entities.Add(New Polyline2D({New Polyline2DVertex(0, 0), New Polyline2DVertex(200, 0), New Polyline2DVertex(200, 100), New Polyline2DVertex(0, 100)}, True))
        document.Entities.Add(New Circle(New Vector3(170, 50, 0), 10))
        document.Entities.Add(New Line(New Vector3(50, 0, 0), New Vector3(50, 100, 0)) With {.Layer = New Tables.Layer("BENDLINE")})
        document.Entities.Add(New Line(New Vector3(60, 0, 0), New Vector3(60, 100, 0)) With {.Layer = New Tables.Layer("Painutus")})
        document.Entities.Add(New Circle(New Vector3(120, 50, 0), 2) With {.Layer = New Tables.Layer("Marking")})
        document.Entities.Add(New Line(New Vector3(80, 10, 0), New Vector3(90, 10, 0)) With {.Layer = New Tables.Layer("DIM")})
        document.Entities.Add(New Line(New Vector3(100, 20, 0), New Vector3(110, 20, 0)))
        document.Entities.Add(New Line(New Vector3(300, 0, 0), New Vector3(300, 100, 0)) With {.Layer = New Tables.Layer("BENDLINE")})
        document.Entities.Add(New Text("NB", New Vector3(30, 30, 0), 5) With {.Layer = New Tables.Layer("Marking")})
        Dim result = ExportDrawing("layers", document)
        Dim info = result.Files.Single()
        Require(info.BendLines = 2 AndAlso info.AnnotationEntities = 1 AndAlso info.UnclassifiedEntities = 1, "BEND 2, ANNOTATION 1, välja 1; sai " & info.BendLines.ToString() & "/" & info.AnnotationEntities.ToString() & "/" & info.UnclassifiedEntities.ToString())
        Dim reopened = Reopen(info.Path)
        Dim byLayer = reopened.Entities.All.GroupBy(Function(e) e.Layer.Name).ToDictionary(Function(g) g.Key, Function(g) g.Count())
        Require(byLayer.Count = 3 AndAlso byLayer("CUT") = 2 AndAlso byLayer("BEND") = 2 AndAlso byLayer("ANNOTATION") = 1, "kihid CUT 2, BEND 2, ANNOTATION 1; sai " & String.Join(", ", byLayer.Select(Function(p) p.Key & "=" & p.Value.ToString())))
        Require(reopened.Entities.Lines.Where(Function(l) l.Layer.Name = "BEND").All(Function(l) Near(l.StartPoint.Y, 0, 0.000001) AndAlso Near(l.EndPoint.Y, 100, 0.000001)), "painutusjooned servast servani")
        Require(Not reopened.Entities.Texts.Any(), "tekst jääb välja")
    End Sub

    Private Sub ExportTwoParts()
        Dim document As New DxfDocument()
        document.Entities.Add(New Polyline2D({New Polyline2DVertex(0, 0), New Polyline2DVertex(50, 0), New Polyline2DVertex(50, 20), New Polyline2DVertex(0, 20)}, True))
        document.Entities.Add(New Polyline2D({New Polyline2DVertex(100, 0), New Polyline2DVertex(200, 0), New Polyline2DVertex(200, 40), New Polyline2DVertex(100, 40)}, True))
        Dim result = ExportDrawing("two-parts", document)
        Require(result.Row.Result.PartCount = 2 AndAlso result.Row.Level = DxfSorter.CutPartLevel.Warn, "kaks detaili: kollane rida")
        Require(result.Files.Count = 2 AndAlso Path.GetFileName(result.Files(0).Path) = "two-parts_detail_1.dxf" AndAlso Path.GetFileName(result.Files(1).Path) = "two-parts_detail_2.dxf", "failid _1 ja _2")
        Require(Near(result.Files(0).WidthMm, 100, 0.000001) AndAlso Near(result.Files(1).WidthMm, 50, 0.000001), "suurem detail esimesena")
    End Sub

    Private Sub ExportRefusals()
        Dim document As New DxfDocument()
        document.Entities.Add(New Circle(New Vector3(0, 0, 0), 10))
        Dim drawingFile = Path.Combine(temp, "refuse.dxf")
        document.DrawingVariables.InsUnits = Units.DrawingUnits.Millimeters
        document.Save(drawingFile)
        Dim row = RowFor(drawingFile)
        Dim folder = Path.Combine(temp, "refuse-out")
        Directory.CreateDirectory(folder)
        Dim target = Path.Combine(folder, "refuse_detail.dxf")
        File.WriteAllText(target, "olemas")
        ' Kinnitamata rida ei ekspordita ja keeldumine tuleb enne faili olemasolu kontrolli (kinnitus ei jää andmefaili konstandiks).
        Require(row.CanExport AndAlso Not row.Reviewed AndAlso Not row.ToRequest({target}).Confirmed, "kinnitamata rida kannab päringusse kinnituse false")
        Try
            DxfSorter.CutPartExport.Export(row.ToRequest({target}))
            Throw New Exception("kinnitamata päring peab andma InvalidOperationException-i")
        Catch ex As InvalidOperationException
        End Try
        Require(Directory.GetFiles(folder).Length = 1 AndAlso File.ReadAllText(target) = "olemas", "kinnitamata päringuga ei teki ega muutu faile")
        Confirm(row, "refuse")
        Require(row.ToRequest({target}).Confirmed, "kinnitatud rida kannab päringusse kinnituse true")
        Try
            DxfSorter.CutPartExport.Export(row.ToRequest({target}))
            Throw New Exception("olemasolev fail peab andma IOException-i")
        Catch ex As IOException
        End Try
        Require(File.ReadAllText(target) = "olemas", "olemasolev fail jääb puutumata")
        Try
            DxfSorter.CutPartExport.Export(row.ToRequest({Path.Combine(folder, "a.dxf"), Path.Combine(folder, "b.dxf")}))
            Throw New Exception("vale failide arv peab andma ArgumentException-i")
        Catch ex As ArgumentException
        End Try
        Require(Directory.GetFiles(folder).Length = 1, "keeldumisel ei teki faile")
    End Sub

    Private Sub ExportApproximation()
        Dim document As New DxfDocument()
        document.Entities.Add(New Line(New Vector3(0, 0, 0), New Vector3(40, 0, 0)))
        document.Entities.Add(New Line(New Vector3(40, 0, 0), New Vector3(40, 20, 0)))
        document.Entities.Add(New Line(New Vector3(0, 20, 0), New Vector3(0, 0, 0)))
        document.Entities.Add(New Spline(New List(Of Vector3) From {New Vector3(40, 20, 0), New Vector3(30, 30, 0), New Vector3(10, 10, 0), New Vector3(0, 20, 0)}, Nothing, 3, False))
        Dim result = ExportDrawing("spline", document)
        Dim info = result.Files.Single()
        Require(info.ApproximatedEdges > 0 AndAlso info.ApproximationKinds.SequenceEqual({"SPLINE"}) AndAlso info.Lines = 3, "splaini osa on lähendus (SPLINE), 3 sirget täpsed; sai " & info.ApproximatedEdges.ToString() & " " & String.Join(",", info.ApproximationKinds))
        Require(info.UnclassifiedEntities = 0 AndAlso info.BendLines = 0 AndAlso info.AnnotationEntities = 0, "splain on lõikes, mitte välja jäetud: välja 0, BEND 0, ANNOTATION 0; sai " & info.UnclassifiedEntities.ToString() & "/" & info.BendLines.ToString() & "/" & info.AnnotationEntities.ToString())
        Dim outline = Reopen(info.Path).Entities.Polylines2D.Single()
        Require(outline.IsClosed AndAlso outline.Vertexes.All(Function(v) v.Bulge = 0) AndAlso outline.Vertexes.Count = 3 + info.ApproximatedEdges, "üks suletud polüjoon, splain sirglõikudena")
    End Sub

    ' Lähendatud kontuuri algobjekt on lõikes, mitte välja jäetud ega märgistus: SPLINE kihil Painutus (teegile tundmatu lõikekiht, siin
    ' painutuskiht) ei lähe BEND-ile lõikejoone peale ja mitteringikujuline ELLIPSE-auk lõikekihil ei ole välja jäetute hulgas. Päris
    ' painutusjoon samal kihil ja lahtine joon lõikekihil loetakse edasi. Fail kirjutatakse ajutisse kausta (väljundkausta failide arv ei muutu).
    Private Sub ExportApproximatedSources()
        Dim document As New DxfDocument()
        Dim painutus As New Tables.Layer("Painutus")
        document.Entities.Add(New Line(New Vector3(0, 0, 0), New Vector3(80, 0, 0)))
        document.Entities.Add(New Line(New Vector3(80, 0, 0), New Vector3(80, 40, 0)))
        document.Entities.Add(New Line(New Vector3(0, 40, 0), New Vector3(0, 0, 0)))
        document.Entities.Add(New Spline(New List(Of Vector3) From {New Vector3(80, 40, 0), New Vector3(60, 60, 0), New Vector3(20, 20, 0), New Vector3(0, 40, 0)}, Nothing, 3, False) With {.Layer = painutus})
        document.Entities.Add(New Ellipse(New Vector3(40, 15, 0), 20, 10))
        document.Entities.Add(New Line(New Vector3(70, 0, 0), New Vector3(70, 40, 0)) With {.Layer = painutus})
        document.Entities.Add(New Line(New Vector3(10, 5, 0), New Vector3(20, 5, 0)))
        Dim drawingFile = Path.Combine(temp, "approximated.dxf")
        document.DrawingVariables.InsUnits = Units.DrawingUnits.Millimeters
        document.Save(drawingFile)
        Dim row = RowFor(drawingFile)
        Require(row.CanExport, "lähendus: rida peab olema eksporditav, sai " & row.Level.ToString() & " " & row.Status)
        Confirm(row, "lähendus")
        Dim info = DxfSorter.CutPartExport.Export(row.ToRequest({Path.Combine(temp, "approximated-out", "approximated_detail.dxf")})).Single()
        Require(info.Lines = 3 AndAlso info.Holes = 1 AndAlso info.ApproximationKinds.SequenceEqual({"ELLIPSE", "SPLINE"}), "3 täpset sirget, 1 auk, lähendus ELLIPSE ja SPLINE; sai " & info.Lines.ToString() & "/" & info.Holes.ToString() & " " & String.Join(",", info.ApproximationKinds))
        Require(info.BendLines = 1 AndAlso info.AnnotationEntities = 0 AndAlso info.UnclassifiedEntities = 1, "BEND 1 (ainult päris painutusjoon), ANNOTATION 0, välja 1 (ainult lahtine joon); sai " & info.BendLines.ToString() & "/" & info.AnnotationEntities.ToString() & "/" & info.UnclassifiedEntities.ToString())
        Dim reopened = Reopen(info.Path)
        Dim byLayer = reopened.Entities.All.GroupBy(Function(e) e.Layer.Name).ToDictionary(Function(g) g.Key, Function(g) g.Count())
        Require(byLayer.Count = 2 AndAlso byLayer("CUT") = 2 AndAlso byLayer("BEND") = 1, "kihid CUT 2, BEND 1; sai " & String.Join(", ", byLayer.Select(Function(p) p.Key & "=" & p.Value.ToString())))
        Dim bend = reopened.Entities.Lines.Single(Function(l) l.Layer.Name = "BEND")
        Require(Near(bend.StartPoint.X, 70, 0.000001) AndAlso Near(bend.EndPoint.X, 70, 0.000001), "BEND-il on päris painutusjoon x = 70, mitte splain")
    End Sub

    ' Plokina joonistatud detail: lõikesse lähevad ainult ploki välisääre jooned, sama ploki painutusjoon (kiht BEND) ja märgistus (kiht MARK)
    ' kihtidele BEND ja ANNOTATION. Fail kirjutatakse ajutisse kausta, et väljundkausta failide arv (sõltumatu ezdxf-i kontroll) jääks samaks.
    Private Sub ExportBlockPart()
        Dim detail As New Blocks.Block("DETAIL")
        detail.Entities.Add(New Line(New Vector3(0, 0, 0), New Vector3(60, 0, 0)))
        detail.Entities.Add(New Line(New Vector3(60, 0, 0), New Vector3(60, 40, 0)))
        detail.Entities.Add(New Line(New Vector3(60, 40, 0), New Vector3(0, 40, 0)))
        detail.Entities.Add(New Line(New Vector3(0, 40, 0), New Vector3(0, 0, 0)))
        detail.Entities.Add(New Line(New Vector3(20, 0, 0), New Vector3(20, 40, 0)) With {.Layer = New Tables.Layer("BEND")})
        detail.Entities.Add(New Line(New Vector3(30, 15, 0), New Vector3(45, 15, 0)) With {.Layer = New Tables.Layer("MARK")})
        Dim document As New DxfDocument()
        document.Entities.Add(New Insert(detail, New Vector3(100, 50, 0)) With {.Layer = New Tables.Layer("CUT")})
        Dim drawingFile = Path.Combine(temp, "block.dxf")
        document.DrawingVariables.InsUnits = Units.DrawingUnits.Millimeters
        document.Save(drawingFile)
        Dim row = RowFor(drawingFile)
        Require(row.CanExport, "plokk: rida peab olema eksporditav, sai " & row.Level.ToString() & " " & row.Status)
        Confirm(row, "plokk")
        Dim info = DxfSorter.CutPartExport.Export(row.ToRequest({Path.Combine(temp, "block-out", "block_detail.dxf")})).Single()
        Require(info.Lines = 4 AndAlso info.ApproximatedEdges = 0 AndAlso info.BendLines = 1 AndAlso info.AnnotationEntities = 1 AndAlso info.UnclassifiedEntities = 0, "sirged 4, BEND 1, ANNOTATION 1, välja 0; sai " & info.Lines.ToString() & "/" & info.BendLines.ToString() & "/" & info.AnnotationEntities.ToString() & "/" & info.UnclassifiedEntities.ToString())
        Dim reopened = Reopen(info.Path)
        Dim byLayer = reopened.Entities.All.GroupBy(Function(e) e.Layer.Name).ToDictionary(Function(g) g.Key, Function(g) g.Count())
        Require(byLayer.Count = 3 AndAlso byLayer("CUT") = 1 AndAlso byLayer("BEND") = 1 AndAlso byLayer("ANNOTATION") = 1, "kihid CUT 1, BEND 1, ANNOTATION 1; sai " & String.Join(", ", byLayer.Select(Function(p) p.Key & "=" & p.Value.ToString())))
        Dim bend = reopened.Entities.Lines.Single(Function(l) l.Layer.Name = "BEND")
        Require(Near(bend.StartPoint.X, 20, 0.000001) AndAlso Near(bend.EndPoint.X, 20, 0.000001) AndAlso Near(Math.Min(bend.StartPoint.Y, bend.EndPoint.Y), 0, 0.000001) AndAlso Near(Math.Max(bend.StartPoint.Y, bend.EndPoint.Y), 40, 0.000001), "painutusjoon x = 20 servast servani (detail nullpunktis)")
    End Sub

    ' Operaator analüüsib, parandab joonise CAD-is (lisab augu) ja salvestab kohe, ilma uue analüüsita. Salvestus loeb algfaili uuesti
    ' (CutPartSource): vana analüüsi kontuurid kaardistataks uue faili vastu, lisatud auk puuduks väljundist vaikselt ja andmefail kannaks uue
    ' faili räsi. Puhastaja salvestab iga rea CutPartRow.ExportParts-iga: muutunud algfailiga rida keeldub (punane, kinnitus maas, põhjus reas),
    ' faile ei teki ja järgmine rida salvestub. Pärast uut analüüsi ja kinnitust salvestub muudetud joonis koos auguga ning andmefaili räsi on
    ' selle faili oma. Failid on ajutises kaustas, et väljundkausta failide arv (sõltumatu ezdxf-i kontroll) jääks samaks.
    Private Sub ExportStaleSource()
        Dim drawingFile = Path.Combine(temp, "stale.dxf"), otherFile = Path.Combine(temp, "fresh.dxf")
        Dim document As New DxfDocument()
        document.Entities.Add(New Polyline2D({New Polyline2DVertex(0, 0), New Polyline2DVertex(100, 0), New Polyline2DVertex(100, 50), New Polyline2DVertex(0, 50)}, True))
        document.DrawingVariables.InsUnits = Units.DrawingUnits.Millimeters
        document.Save(drawingFile)
        Dim otherDocument As New DxfDocument()
        otherDocument.Entities.Add(New Polyline2D({New Polyline2DVertex(0, 0), New Polyline2DVertex(60, 0), New Polyline2DVertex(60, 30), New Polyline2DVertex(0, 30)}, True))
        otherDocument.DrawingVariables.InsUnits = Units.DrawingUnits.Millimeters
        otherDocument.Save(otherFile)
        Dim row = RowFor(drawingFile), other = RowFor(otherFile)
        Confirm(row, "muutunud algfail")
        Confirm(other, "muutmata algfail")
        ' CAD-is lisatud auk: algfaili suurus ja muutmisaeg muutuvad pärast analüüsi.
        document.Entities.Add(New Circle(New Vector3(50, 25, 0), 5))
        document.Save(drawingFile)
        Require(Not row.Result.IsCurrent(), "testi eeldus: analüüs peab pärast algfaili muutmist olema aegunud")
        Dim folder = Path.Combine(temp, "stale-out")
        Dim target = Path.Combine(folder, "stale_detail.dxf")
        Dim refused = row.ExportParts({target})
        Require(refused Is Nothing, "muutunud algfail: rida peab salvestamisest keelduma, sai " & If(refused Is Nothing, "", refused.Count.ToString() & " faili, auke " & refused.Sum(Function(f) f.Holes).ToString()))
        Require(Not Directory.Exists(folder) OrElse Not Directory.EnumerateFileSystemEntries(folder).Any(), "muutunud algfail: väljundit ega andmefaili ei teki")
        Require(row.Level = DxfSorter.CutPartLevel.Error AndAlso Not row.Reviewed AndAlso row.Status.StartsWith("Algfail muutus pärast analüüsi — analüüsi uuesti ja kinnita uuesti", StringComparison.Ordinal), "muutunud algfail: rida punane, kinnitus tühistatud ja põhjus reas; sai " & row.Level.ToString() & " " & row.Reviewed.ToString() & " " & row.Status)
        Dim otherTarget = Path.Combine(temp, "fresh-out", "fresh_detail.dxf")
        Dim otherFiles = other.ExportParts({otherTarget})
        Require(otherFiles IsNot Nothing AndAlso otherFiles.Count = 1 AndAlso File.Exists(otherTarget) AndAlso File.Exists(DxfSorter.PartSidecar.PathFor(otherTarget)), "muutmata algfailiga rida salvestub edasi")
        ' Uus analüüs ja kinnitus: muudetud joonis salvestub koos lisatud auguga ja andmefail kannab selle faili räsi.
        row.Assign(DxfSorter.DrawingPrepAnalysis.Analyze(drawingFile))
        Confirm(row, "uuesti analüüsitud algfail")
        Dim saved = row.ExportParts({target})
        Require(saved IsNot Nothing AndAlso saved.Count = 1 AndAlso saved(0).Holes = 1 AndAlso File.Exists(target), "uus analüüs: üks fail lisatud auguga; sai " & If(saved Is Nothing, "keeldumine " & row.Status, saved.Count.ToString() & " faili, auke " & saved.Sum(Function(f) f.Holes).ToString()))
        Dim expectedHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(drawingFile))).ToLowerInvariant()
        Using json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(DxfSorter.PartSidecar.PathFor(target)))
            Require(json.RootElement.GetProperty("source").GetProperty("sha256").GetString() = expectedHash, "andmefaili source.sha256 peab olema analüüsitud algfaili räsi")
        End Using
    End Sub
End Module
