Imports System.IO
Imports netDxf
Imports netDxf.Entities
Imports netDxf.Tables

''' <summary>Laserivalmis väljund (LaserReady, kasutaja 19.12.2026): lõikekontuur kihil WHITE pidevjoonega ainult sirgete / kaarte /
''' ringidena, nullpunkt vasakus alumises nurgas, samal sirgel lõigud liidetud, paindejooned kihil YELLOW katkendjoonena, peidetud
''' jooned välja. Sünteetiline joonis, kliendi andmeid pole.</summary>
Friend Module LaserReadyRegression
    Private Sub Expect(condition As Boolean, message As String)
        If Not condition Then Throw New Exception("Laserivalmis väljund: " & message)
    End Sub

    Public Sub Run()
        Dim root = Directory.CreateTempSubdirectory("lehemeister-laserivalmis-test-").FullName
        Try
            Dim document As New DxfDocument()
            Dim outer As New Layer("OUTER_LOOP") With {.Color = AciColor.Green}
            Dim bendLayer As New Layer("DOWN_CENTERLINES") With {.Color = AciColor.Cyan, .Linetype = Linetype.Center}
            ' Ristkülik 200 x 100 nihutatult (500, 300): alumine serv kahes osas (liidetakse), ülejäänu polüjoonena (lõhutakse), üks nurk kaarega.
            document.Entities.Add(New Line(New Vector2(500, 300), New Vector2(560, 300)) With {.Layer = outer})
            document.Entities.Add(New Line(New Vector2(560, 300), New Vector2(700, 300)) With {.Layer = outer})
            Dim bulge = Math.Tan(Math.PI / 8)
            document.Entities.Add(New Polyline2D({New Polyline2DVertex(700, 300), New Polyline2DVertex(700, 390, bulge), New Polyline2DVertex(690, 400),
                New Polyline2DVertex(500, 400), New Polyline2DVertex(500, 300)}, False) With {.Layer = outer})
            ' Kohakuti lõik vasakul serval (osaline kattumine): ühendatakse servaga, muidu lõikaks laser kaks korda.
            document.Entities.Add(New Line(New Vector2(500, 310), New Vector2(500, 360)) With {.Layer = outer})
            document.Entities.Add(New Circle(New Vector2(550, 350), 10) With {.Layer = outer})
            ' Paindejoon (kiht + CENTER), peidetud joon ja mõõt + tekst, mille puhastaja eemaldab.
            document.Entities.Add(New Line(New Vector2(600, 300), New Vector2(600, 400)) With {.Layer = bendLayer})
            document.Entities.Add(New Line(New Vector2(520, 320), New Vector2(680, 320)) With {.Layer = outer, .Linetype = Linetype.Dashed})
            document.Entities.Add(New Text("S3 AISI304", New Vector2(520, 450), 5))
            Dim input = Path.Combine(root, "detail.dxf")
            document.Save(input)

            Dim plan = DrawingCleaner.Analyze(input, New CleaningOptions())
            Dim target = Path.Combine(root, "detail laser.dxf")
            Dim info = LaserReady.Export(plan, target)
            Dim result = DxfDocument.Load(target)
            Dim all = result.Entities.All.ToList()
            Dim cut = all.Where(Function(e) e.Layer.Name = LaserReady.CutLayer).ToList()
            Dim bends = all.Where(Function(e) e.Layer.Name = LaserReady.BendLayer).ToList()
            Expect(all.All(Function(e) TypeOf e Is Line OrElse TypeOf e Is Arc OrElse TypeOf e Is Circle), "ainult sirged, kaared ja ringid")
            Expect(cut.OfType(Of Line)().Count() = 4 AndAlso cut.OfType(Of Arc)().Count() = 1 AndAlso cut.OfType(Of Circle)().Count() = 1,
                   "lõikekihil 4 sirget (alumine serv liidetud), 1 kaar ja 1 ring; leiti " & cut.Count & " objekti")
            Expect(info.Merged = 1 AndAlso info.Overlapping = 1 AndAlso info.HiddenRemoved = 1 AndAlso info.BendCount = 1 AndAlso info.CutCount = 6, "kokkuvõte: " & info.Text())
            Expect(bends.Count = 1 AndAlso result.Layers(LaserReady.BendLayer).Linetype.Name.Equals("Dashed", StringComparison.OrdinalIgnoreCase) AndAlso
                   result.Layers(LaserReady.BendLayer).Color.Index = AciColor.Yellow.Index, "paindejoon kihil YELLOW, kollane katkendjoon")
            Dim bottom = cut.OfType(Of Line)().First(Function(l) Math.Abs(l.StartPoint.Y) < 0.0001 AndAlso Math.Abs(l.EndPoint.Y) < 0.0001)
            Expect(Math.Abs(Math.Abs(bottom.EndPoint.X - bottom.StartPoint.X) - 200) < 0.0001, "alumine serv on üks 200 mm lõik")
            Dim minX = cut.OfType(Of Line)().Min(Function(l) Math.Min(l.StartPoint.X, l.EndPoint.X)), minY = cut.OfType(Of Line)().Min(Function(l) Math.Min(l.StartPoint.Y, l.EndPoint.Y))
            Expect(Math.Abs(minX) < 0.0001 AndAlso Math.Abs(minY) < 0.0001 AndAlso Math.Abs(info.Width - 200) < 0.0001 AndAlso Math.Abs(info.Height - 100) < 0.0001,
                   "nullpunkt nurgas ja suurus 200 x 100; leiti " & info.Width & " x " & info.Height)
            Dim bend = DirectCast(bends(0), Line)
            Expect(Math.Abs(bend.StartPoint.X - 100) < 0.0001 AndAlso Math.Abs(bend.EndPoint.X - 100) < 0.0001, "paindejoon nihkus koos kontuuriga (x = 100)")
            Expect(all.All(Function(e) e.Color.IsByLayer AndAlso e.Linetype.Name.Equals("ByLayer", StringComparison.OrdinalIgnoreCase)), "värv ja joonetüüp kihi järgi")
            Expect(info.OpenEnds = 0, "suletud kontuuril ei ole lahtisi otsi; leiti " & info.OpenEnds)
            ' Lahtine kontuur: üks serv puudu -> kaks lahtist otsa ja hoiatus kokkuvõttes.
            Dim openDocument As New DxfDocument()
            openDocument.Entities.Add(New Line(New Vector2(0, 0), New Vector2(100, 0)))
            openDocument.Entities.Add(New Line(New Vector2(100, 0), New Vector2(100, 50)))
            openDocument.Entities.Add(New Line(New Vector2(100, 50), New Vector2(0, 50)))
            Dim openInfo As LaserReady.Summary = Nothing
            LaserReady.Convert(openDocument, openInfo)
            Expect(openInfo.OpenEnds = 2 AndAlso openInfo.Text().Contains("KONTROLLI"), "lahtise kontuuri hoiatus; leiti " & openInfo.OpenEnds)
            ' 1.39.0: Joonestuse mõõt on DXF-is plokk kihil Dimension (jooned plokis kihil 0): lõikekihile ei lähe, sama plokk muul kihil läheb.
            Dim measured As New DxfDocument()
            measured.Entities.Add(New Polyline2D({New Polyline2DVertex(0, 0), New Polyline2DVertex(200, 0), New Polyline2DVertex(200, 100), New Polyline2DVertex(0, 100)}, True))
            Dim dimBlock As New netDxf.Blocks.Block("AnonymousBlock1", New EntityObject() {New Line(New Vector2(0, -5), New Vector2(0, -20)), New Line(New Vector2(200, -5), New Vector2(200, -20)),
                New Line(New Vector2(0, -15), New Vector2(200, -15)), New Text("200", New Vector2(95, -13), 5)})
            Dim holeBlock As New netDxf.Blocks.Block("Ava", New EntityObject() {New Circle(New Vector2(50, 50), 10)})
            measured.Entities.Add(New Insert(dimBlock) With {.Layer = New Layer("Dimension")})
            measured.Entities.Add(New Insert(holeBlock) With {.Layer = New Layer("Dimension")})
            ' Detail plokina kihil, mille nimes on "dim": see on detail, mitte mõõt.
            Dim partBlock As New netDxf.Blocks.Block("Detail7", New EntityObject() {New Circle(New Vector2(150, 50), 12), New Text("7", New Vector2(150, 50), 5)})
            measured.Entities.Add(New Insert(partBlock) With {.Layer = New Layer("DIM")})
            Dim measuredPath = Path.Combine(root, "mootudega.dxf")
            measured.Save(measuredPath)
            Dim measuredInfo As LaserReady.Summary = Nothing
            LaserReady.Convert(DxfDocument.Load(measuredPath), measuredInfo)
            Expect(measuredInfo.CutCount = 6 AndAlso Math.Abs(measuredInfo.Height - 100) < 0.0001 AndAlso measuredInfo.OpenEnds = 0 AndAlso measuredInfo.LeftOut.Count = 1, "mõõdu plokk ei lähe lõikekihile; leiti " & measuredInfo.Text())
            Dim measuredPlan = DrawingCleaner.Analyze(measuredPath, New CleaningOptions())
            Expect(measuredPlan.Removed("Mõõdud") = 1, "puhastaja eemaldab mõõdu ploki")
            measuredInfo = LaserReady.Export(measuredPlan, Path.Combine(root, "mootudega laser.dxf"))
            Expect(measuredInfo.CutCount = 6, "mõõtudega joonis läbi puhastaja; leiti " & measuredInfo.Text())
            ' Laserile partii: roostevaba detail läheb alamkausta "a".
            Dim sheet As New DxfDocument()
            sheet.Entities.Add(New Polyline2D({New Polyline2DVertex(0, 0), New Polyline2DVertex(200, 0), New Polyline2DVertex(200, 100), New Polyline2DVertex(0, 100)}, True))
            sheet.Entities.Add(New Circle(New Vector2(50, 50), 10))
            sheet.Entities.Add(New Text("Materjal AISI 304", New Vector2(20, 130), 3.5))
            sheet.Entities.Add(New Text("Paksus 3", New Vector2(20, 140), 3.5))
            Dim sheetPath = Path.Combine(root, "roostevaba.dxf")
            sheet.Save(sheetPath)
            Dim batch = Path.Combine(root, "laserile")
            Dim batchResult = Laser.LaserPrep.Process({sheetPath}, batch)
            Dim written = batchResult.SelectMany(Function(d) d.Parts).Where(Function(p) p.OutputPath <> "").ToList()
            Expect(written.Count = 1, "roostevaba joonisest üks detail; leiti " & written.Count & " (" & String.Join("; ", batchResult.SelectMany(Function(d) d.Notes)) & ")")
            Expect(Path.GetFileName(Path.GetDirectoryName(written(0).OutputPath)) = "a" AndAlso File.Exists(written(0).OutputPath),
                   "roostevaba detail alamkaustas a; materjal '" & written(0).Material & "', tee " & written(0).OutputPath)
            ' Olemasolevat faili üle ei kirjutata.
            Dim refused = False
            Try
                LaserReady.Export(plan, target)
            Catch ex As IOException
                refused = True
            End Try
            Expect(refused, "olemasolevat väljundfaili ei kirjutata üle")
            ' Materjali alamkaust: roostevaba "a", alumiinium "al", must teras ja tundmatu põhikausta.
            For Each sample In {("AISI 304", "a"), ("1.4301", "a"), ("AISI316L", "a"), ("EN AW-5754", "al"), ("ALMG3", "al"), ("S355J2+N", ""), ("DC01", ""), ("S235JR", ""), ("", "")}
                Expect(Laser.MaterialFolders.ForMaterial(sample.Item1) = sample.Item2, "materjali " & sample.Item1 & " alamkaust peab olema '" & sample.Item2 & "'")
            Next
            Expect(Laser.MaterialFolders.Combine(root, "1.4301") = Path.Combine(root, "a") AndAlso Laser.MaterialFolders.Combine(root, "S355") = root, "alamkausta tee")
            Console.WriteLine("PASS: laserivalmis väljund — lõige kihil WHITE (4 sirget, kaar, ring), polüjoon lõhutud, 2 lõiku liidetud üheks, kohakuti lõik ühendatud, nullpunkt nurgas, paindejoon kihil YELLOW katkendjoonena, peidetud joon väljas; lahtise kontuuri hoiatus; materjali alamkaust a / al, partiis roostevaba kaustas a")
        Finally
            Try
                Directory.Delete(root, True)
            Catch ex As IOException
            End Try
        End Try
    End Sub
End Module
