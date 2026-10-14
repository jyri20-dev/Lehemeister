Imports System.Globalization
Imports System.IO
Imports netDxf
Imports netDxf.Blocks
Imports netDxf.Entities
Imports DxfSorter.Checks.CutPartChecks

' E3a: tagasikaardistus algobjektidele (ExactContours, docs/cut-part.md §2). Rõngad tehakse siin teegi tessellatsiooni moodi
' (tipud kõveral, kõõluviga kuni 0,02, veerandpunktid) või tulevad DrawingPrep teegist endast.
Module ExactContoursRegression
    Private temp As String

    Public Sub Run(fixtures As String, workFolder As String)
        temp = workFolder
        Check("Kaardistus: ring", AddressOf MapCircle)
        Check("Kaardistus: kaarega ava (2 sirget + 2 kaart)", AddressOf MapSlot)
        Check("Kaardistus: LWPOLYLINE kumerusega", AddressOf MapBulgePolyline)
        Check("Kaardistus: peegeldatud kaar (normaal -Z)", AddressOf MapMirroredArc)
        Check("Kaardistus: plokk (pööratud ×2 ja peegeldatud)", AddressOf MapInsert)
        Check("Kaardistus: plokina detail, painutus- ja märgistusjoon jäävad lõikest välja", AddressOf MapBlockPart)
        Check("Kaardistus: kuusnurk abiringi sees jääb sirgeteks", AddressOf MapHexagonInCircle)
        Check("Kaardistus: SPLINE lähendatakse ja märgitakse", AddressOf MapSpline)
        Check("Kaardistus: puuduv vaste ja loetamatu algfail → polüjoon lipuga", AddressOf MapMissing)
        Check("Kaardistus: teegi sulgetud vahe märgitakse (GAP)", AddressOf MapGap)
        Check("Kaardistus teegi rõngastega: ava, kumerus ja ring", AddressOf MapLibraryRings)
        Check("Kaardistus teegi rõngastega: ülejooksuga sirge ja kaar → täpne lõikepunkt", AddressOf MapCrossingJunction)
        Check("Kaardistus teegi rõngastega: 1:6 DXF ja DWG", Sub() MapFixtureRings(fixtures))
        Check("Kaardistus: peaaegu sirge kumerus ja kauge suure raadiusega kaar", AddressOf MapNearlyStraight)
    End Sub

    Private Function ArcPoints(cx As Double, cy As Double, r As Double, start As Double, sweep As Double) As List(Of Vector2)
        Dim stepAngle = Math.Min(4 * Math.Asin(Math.Sqrt(0.02 / (2 * r))), 2 * Math.PI / 8)
        Dim n = Math.Max(1, CInt(Math.Ceiling(Math.Abs(sweep) / stepAngle - 0.000000001)))
        Dim angles = Enumerable.Range(0, n + 1).Select(Function(i) start + sweep * i / n).ToList()
        Dim lo = Math.Min(start, start + sweep), hi = Math.Max(start, start + sweep)
        Dim q = Math.Ceiling(lo / (Math.PI / 2)) * (Math.PI / 2)
        While q < hi
            If angles.All(Function(a) Math.Abs(a - q) > Math.Abs(sweep) / n * 0.001) Then angles.Add(q)
            q += Math.PI / 2
        End While
        angles = If(sweep >= 0, angles.OrderBy(Function(a) a).ToList(), angles.OrderByDescending(Function(a) a).ToList())
        Return angles.Select(Function(a) New Vector2(cx + r * Math.Cos(a), cy + r * Math.Sin(a))).ToList()
    End Function

    ' Rõngas tükkidest: iga tüki viimane tipp on järgmise esimene (korduvad jäetakse ära), viimane tipp = esimene.
    Private Function MakeRing(ParamArray pieces As List(Of Vector2)()) As IReadOnlyList(Of Vector2)
        Dim result As New List(Of Vector2)
        For Each piece In pieces
            For Each p In piece
                If result.Count = 0 OrElse Vector2.Distance(result(result.Count - 1), p) > 0.000000001 Then result.Add(p)
            Next
        Next
        If Vector2.Distance(result(0), result(result.Count - 1)) < 0.000000001 Then result.RemoveAt(result.Count - 1)
        Return result
    End Function

    Private Function Segment(x1 As Double, y1 As Double, x2 As Double, y2 As Double) As List(Of Vector2)
        Return New List(Of Vector2) From {New Vector2(x1, y1), New Vector2(x2, y2)}
    End Function

    Private Function MapOne(document As DxfDocument, ring As IReadOnlyList(Of Vector2)) As DxfSorter.MappedContour
        Return DxfSorter.ExactContours.Map(document, {ring}).Contours(0)
    End Function

    Private Sub MapCircle()
        Dim document As New DxfDocument()
        document.Entities.Add(New Circle(New Vector3(10, 20, 0), 5))
        Dim mapped = MapOne(document, MakeRing(ArcPoints(10, 20, 5, 0, 2 * Math.PI)))
        Require(mapped.IsCircle AndAlso mapped.ApproximatedEdges = 0, "ring peab olema üks täisring, sai " & mapped.Pieces.Count.ToString() & " tükki")
        Dim piece = mapped.Pieces(0)
        Require(Near(piece.Center.X, 10) AndAlso Near(piece.Center.Y, 20) AndAlso Near(piece.Radius, 5) AndAlso piece.SourceKind = "CIRCLE", "keskpunkt ja raadius algobjektist")
        Require(Near(Math.Abs(mapped.SignedArea), Math.PI * 25, 0.000001), "ringi pindala")
    End Sub

    Private Sub MapSlot()
        Dim document As New DxfDocument()
        document.Entities.Add(New Line(New Vector3(0, 0, 0), New Vector3(20, 0, 0)))
        document.Entities.Add(New Arc(New Vector3(20, 5, 0), 5, -90, 90))
        document.Entities.Add(New Line(New Vector3(20, 10, 0), New Vector3(0, 10, 0)))
        document.Entities.Add(New Arc(New Vector3(0, 5, 0), 5, 90, 270))
        Dim ring = MakeRing(Segment(0, 0, 20, 0), ArcPoints(20, 5, 5, -Math.PI / 2, Math.PI), Segment(20, 10, 0, 10), ArcPoints(0, 5, 5, Math.PI / 2, Math.PI))
        Dim mapped = MapOne(document, ring)
        Require(mapped.ApproximatedEdges = 0 AndAlso mapped.Pieces.Count = 4, "kaarega ava: 4 täpset tükki, sai " & mapped.Pieces.Count.ToString() & ", lähendusi " & mapped.ApproximatedEdges.ToString())
        Dim arcs = mapped.Pieces.Where(Function(p) p.Kind = DxfSorter.ContourPieceKind.Arc).ToList()
        Require(arcs.Count = 2 AndAlso arcs.All(Function(a) Near(a.Radius, 5) AndAlso Near(Math.Abs(a.Sweep), Math.PI, 0.000000001) AndAlso a.SourceKind = "ARC"), "kaks poolringi raadiusega 5")
        Require(arcs.Any(Function(a) Near(a.Center.X, 20) AndAlso Near(a.Center.Y, 5)) AndAlso arcs.Any(Function(a) Near(a.Center.X, 0) AndAlso Near(a.Center.Y, 5)), "kaare keskpunktid algobjektidest")
        Require(Near(Math.Abs(mapped.SignedArea), 200 + Math.PI * 25, 0.000001), "pindala 20 × 10 + π·5², sai " & mapped.SignedArea.ToString(CultureInfo.InvariantCulture))
        ' Ühenduspunktid on täpselt kaarel ja sirgete otstes.
        For Each piece In mapped.Pieces
            For Each p In {piece.Start, piece.Finish}
                Require({New Vector2(0, 0), New Vector2(20, 0), New Vector2(20, 10), New Vector2(0, 10)}.Any(Function(q) Vector2.Distance(p, q) < 0.000000001), "ühenduspunkt " & p.ToString())
            Next
        Next
    End Sub

    Private Sub MapBulgePolyline()
        Dim document As New DxfDocument()
        ' Ristkülik, mille parem ots on poolring (kumerus 1 = 180° vastupäeva).
        document.Entities.Add(New Polyline2D({New Polyline2DVertex(0, 0, 0), New Polyline2DVertex(30, 0, 1), New Polyline2DVertex(30, 20, 0), New Polyline2DVertex(0, 20, 0)}, True))
        Dim ring = MakeRing(Segment(0, 0, 30, 0), ArcPoints(30, 10, 10, -Math.PI / 2, Math.PI), Segment(30, 20, 0, 20), Segment(0, 20, 0, 0))
        Dim mapped = MapOne(document, ring)
        Require(mapped.ApproximatedEdges = 0 AndAlso mapped.Pieces.Count = 4, "kumerusega polüjoon: 4 täpset tükki, sai " & mapped.Pieces.Count.ToString())
        Dim arc = mapped.Pieces.Single(Function(p) p.Kind = DxfSorter.ContourPieceKind.Arc)
        Require(Near(arc.Center.X, 30) AndAlso Near(arc.Center.Y, 10) AndAlso Near(arc.Radius, 10) AndAlso Near(arc.Sweep, Math.PI, 0.000000001) AndAlso Near(arc.Bulge, 1, 0.000000001) AndAlso arc.SourceKind = "LWPOLYLINE", "kumeruse kaar: keskpunkt (30,10), r 10, +180°")
        Require(Near(mapped.SignedArea, 600 + Math.PI * 50, 0.000001), "pindala (vastupäeva positiivne)")
    End Sub

    Private Sub MapMirroredArc()
        Dim document As New DxfDocument()
        ' Normaal -Z: OCS-i nurgad 0..90 on maailmas 180..90 (päripäeva), keskpunkt (10,0) maailmas.
        document.Entities.Add(New Arc(New Vector3(10, 0, 0), 10, 0, 90) With {.Normal = New Vector3(0, 0, -1)})
        document.Entities.Add(New Line(New Vector3(0, 0, 0), New Vector3(10, 0, 0)))
        document.Entities.Add(New Line(New Vector3(10, 0, 0), New Vector3(10, 10, 0)))
        Dim ring = MakeRing(ArcPoints(10, 0, 10, Math.PI, -Math.PI / 2), Segment(10, 10, 10, 0), Segment(10, 0, 0, 0))
        Dim mapped = MapOne(document, ring)
        Dim arc = mapped.Pieces.SingleOrDefault(Function(p) p.Kind = DxfSorter.ContourPieceKind.Arc)
        Require(mapped.ApproximatedEdges = 0 AndAlso arc IsNot Nothing, "peegeldatud kaar peab olema täpne kaar")
        Require(Near(arc.Center.X, 10) AndAlso Near(arc.Center.Y, 0) AndAlso Near(arc.Radius, 10) AndAlso Near(Math.Abs(arc.Sweep), Math.PI / 2, 0.000000001), "keskpunkt (10,0), r 10, 90°")
    End Sub

    Private Sub MapInsert()
        Dim block As New Block("RING")
        block.Entities.Add(New Circle(New Vector3(10, 0, 0), 2))
        Dim document As New DxfDocument()
        document.Entities.Add(New Insert(block, New Vector3(100, 50, 0)) With {.Scale = New Vector3(2, 2, 1), .Rotation = 90})
        document.Entities.Add(New Insert(block, New Vector3(200, 50, 0)) With {.Scale = New Vector3(-1, 1, 1)})
        Dim result = DxfSorter.ExactContours.Map(document, {MakeRing(ArcPoints(100, 70, 4, 0, 2 * Math.PI)), MakeRing(ArcPoints(190, 50, 2, 0, 2 * Math.PI))})
        Dim rotated = result.Contours(0), mirrored = result.Contours(1)
        Require(rotated.IsCircle AndAlso Near(rotated.Pieces(0).Center.X, 100, 0.000000001) AndAlso Near(rotated.Pieces(0).Center.Y, 70, 0.000000001) AndAlso Near(rotated.Pieces(0).Radius, 4, 0.000000001), "pööratud ×2 plokk: ring (100,70) r 4")
        Require(mirrored.IsCircle AndAlso Near(mirrored.Pieces(0).Center.X, 190, 0.000000001) AndAlso Near(mirrored.Pieces(0).Radius, 2, 0.000000001), "peegeldatud plokk: võrdsete telgedega ELLIPSE on ring (190,50) r 2")
        Require(result.UsedSourceEntities.Count = 2 AndAlso result.UsedSourceEntities.All(Function(e) TypeOf e Is Circle OrElse TypeOf e Is Ellipse), "lõikes on ploki lahti võetud ringid (mitte INSERT-id), sai " & String.Join(",", result.UsedSourceEntities.Select(Function(e) e.Type.ToString())))
    End Sub

    ' Plokina joonistatud detail: välisäär (4 LINE ploki kihil 0), painutusjoon kihil BEND ja märgistus kihil MARK. Lõikes on ainult
    ' välisääre jooned: painutus- ja märgistusjoon jäävad kasutamata, et eksport (ülesanne 5) kirjutaks need kihtidele BEND ja ANNOTATION.
    Private Sub MapBlockPart()
        Dim block As New Block("DETAIL")
        block.Entities.Add(New Line(New Vector3(0, 0, 0), New Vector3(60, 0, 0)))
        block.Entities.Add(New Line(New Vector3(60, 0, 0), New Vector3(60, 40, 0)))
        block.Entities.Add(New Line(New Vector3(60, 40, 0), New Vector3(0, 40, 0)))
        block.Entities.Add(New Line(New Vector3(0, 40, 0), New Vector3(0, 0, 0)))
        block.Entities.Add(New Line(New Vector3(20, 0, 0), New Vector3(20, 40, 0)) With {.Layer = New netDxf.Tables.Layer("BEND")})
        block.Entities.Add(New Line(New Vector3(30, 15, 0), New Vector3(45, 15, 0)) With {.Layer = New netDxf.Tables.Layer("MARK")})
        Dim document As New DxfDocument()
        document.Entities.Add(New Insert(block, New Vector3(100, 50, 0)) With {.Layer = New netDxf.Tables.Layer("CUT")})
        Dim result = DxfSorter.ExactContours.Map(document, {MakeRing(Segment(100, 50, 160, 50), Segment(160, 50, 160, 90), Segment(160, 90, 100, 90), Segment(100, 90, 100, 50))})
        Dim mapped = result.Contours(0)
        Require(mapped.ApproximatedEdges = 0 AndAlso mapped.Pieces.Count = 4 AndAlso mapped.Pieces.All(Function(p) p.Kind = DxfSorter.ContourPieceKind.Line), "ploki välisäär: 4 täpset sirget, sai " & String.Join(",", mapped.Pieces.Select(Function(p) p.Kind.ToString())))
        Require(result.SourceEntities.Count = 6 AndAlso result.SourceEntities.All(Function(e) TypeOf e Is Line), "algjoonises 6 lahti võetud joont, sai " & result.SourceEntities.Count.ToString())
        Require(result.UsedSourceEntities.Count = 4 AndAlso result.UsedSourceEntities.All(Function(e) result.SourceEntities.Contains(e)), "lõikes 4 välisääre joont, sai " & result.UsedSourceEntities.Count.ToString())
        Dim unused = result.SourceEntities.Where(Function(e) Not result.UsedSourceEntities.Contains(e)).Select(Function(e) e.Layer.Name).OrderBy(Function(name) name, StringComparer.Ordinal).ToList()
        Require(unused.SequenceEqual({"BEND", "MARK"}), "kasutamata jäävad painutus- ja märgistusjoon, sai " & String.Join(",", unused))
    End Sub

    Private Sub MapHexagonInCircle()
        Dim document As New DxfDocument()
        Dim corners = Enumerable.Range(0, 6).Select(Function(i) New Vector2(50 * Math.Cos(i * Math.PI / 3), 50 * Math.Sin(i * Math.PI / 3))).ToList()
        For i = 0 To 5
            document.Entities.Add(New Line(New Vector3(corners(i).X, corners(i).Y, 0), New Vector3(corners((i + 1) Mod 6).X, corners((i + 1) Mod 6).Y, 0)))
        Next
        ' Abiring läbib kuusnurga tippe: kuusnurga küljed ei tohi saada kaarteks.
        document.Entities.Add(New Circle(Vector3.Zero, 50))
        Dim mapped = MapOne(document, corners)
        Require(mapped.Pieces.Count = 6 AndAlso mapped.Pieces.All(Function(p) p.Kind = DxfSorter.ContourPieceKind.Line), "kuusnurk: 6 sirget, sai " & String.Join(",", mapped.Pieces.Select(Function(p) p.Kind.ToString())))
    End Sub

    Private Sub MapSpline()
        Dim document As New DxfDocument()
        document.Entities.Add(New Line(New Vector3(0, 0, 0), New Vector3(40, 0, 0)))
        document.Entities.Add(New Line(New Vector3(40, 0, 0), New Vector3(40, 20, 0)))
        document.Entities.Add(New Line(New Vector3(0, 20, 0), New Vector3(0, 0, 0)))
        Dim spline = New Spline(New List(Of Vector3) From {New Vector3(40, 20, 0), New Vector3(30, 30, 0), New Vector3(10, 10, 0), New Vector3(0, 20, 0)}, Nothing, 3, False)
        document.Entities.Add(spline)
        Dim curve = spline.PolygonalVertexes(64).Select(Function(v) New Vector2(v.X, v.Y)).ToList()
        Dim mapped = MapOne(document, MakeRing(Segment(0, 0, 40, 0), Segment(40, 0, 40, 20), curve, Segment(0, 20, 0, 0)))
        Require(mapped.ApproximatedEdges = curve.Count - 1, "splaini osa on lähendus: " & mapped.ApproximatedEdges.ToString() & " lõiku")
        Require(mapped.ApproximationKinds.SequenceEqual({"SPLINE"}), "lähenduse põhjus SPLINE, sai " & String.Join(",", mapped.ApproximationKinds))
        Require(mapped.Pieces.Where(Function(p) p.Kind = DxfSorter.ContourPieceKind.Line).Count() = 3, "kolm sirget on täpsed")
    End Sub

    Private Sub MapMissing()
        Dim document As New DxfDocument()
        document.Entities.Add(New Circle(New Vector3(0, 0, 0), 10))
        ' Rõngas on 1 ühiku võrra suurem kui ring: vastet ei ole.
        Dim offset = MapOne(document, MakeRing(ArcPoints(0, 0, 11, 0, 2 * Math.PI)))
        Require(offset.Pieces.All(Function(p) p.Kind = DxfSorter.ContourPieceKind.Approximation) AndAlso offset.ApproximationKinds.SequenceEqual({"UNKNOWN"}), "puuduv vaste: kõik lähendus, põhjus UNKNOWN, sai " & String.Join(",", offset.ApproximationKinds))
        Dim unreadableMap = DxfSorter.ExactContours.Map(Nothing, {MakeRing(ArcPoints(0, 0, 10, 0, 2 * Math.PI))})
        Dim unreadable = unreadableMap.Contours(0)
        Require(unreadable.Pieces.All(Function(p) p.Kind = DxfSorter.ContourPieceKind.Approximation) AndAlso unreadable.ApproximationKinds.SequenceEqual({"SOURCE"}), "loetamatu algfail: põhjus SOURCE")
        Require(unreadableMap.SourceEntities.Count = 0 AndAlso unreadableMap.UsedSourceEntities.Count = 0, "loetamatu algfail: algobjekte ei ole")
    End Sub

    Private Sub MapGap()
        Dim document As New DxfDocument()
        document.Entities.Add(New Line(New Vector3(0, 0, 0), New Vector3(30, 0, 0)))
        document.Entities.Add(New Line(New Vector3(30, 0, 0), New Vector3(30, 20, 0)))
        document.Entities.Add(New Line(New Vector3(30, 20, 0), New Vector3(0, 20, 0)))
        document.Entities.Add(New Line(New Vector3(0, 20, 0), New Vector3(0, 0.1, 0)))
        ' Teek sulges 0,1 vahe (0,0.1)→(0,0) oma sirgega.
        Dim mapped = MapOne(document, {New Vector2(0, 0), New Vector2(30, 0), New Vector2(30, 20), New Vector2(0, 20), New Vector2(0, 0.1)})
        Require(mapped.ApproximatedEdges = 1 AndAlso mapped.ApproximationKinds.SequenceEqual({"GAP"}), "vahe: üks lähendatud lõik põhjusega GAP, sai " & mapped.ApproximatedEdges.ToString() & " " & String.Join(",", mapped.ApproximationKinds))
    End Sub

    ' Joonis netDxf-iga, rõngad DrawingPrep teegist (päris tessellatsioon, sõlmed ja vahede sulgemine).
    Private Sub MapLibraryRings()
        Dim document As New DxfDocument()
        document.DrawingVariables.InsUnits = Units.DrawingUnits.Millimeters
        ' Välisäär: LWPOLYLINE kahe ümardatud nurgaga; ava: kaarega pilu (LINE + ARC); ring.
        document.Entities.Add(New Polyline2D({New Polyline2DVertex(0, 0, 0), New Polyline2DVertex(90, 0, Math.Tan(Math.PI / 8)), New Polyline2DVertex(100, 10, 0), New Polyline2DVertex(100, 50, Math.Tan(Math.PI / 8)), New Polyline2DVertex(90, 60, 0), New Polyline2DVertex(0, 60, 0)}, True))
        document.Entities.Add(New Line(New Vector3(20, 20, 0), New Vector3(50, 20, 0)))
        document.Entities.Add(New Arc(New Vector3(50, 25, 0), 5, -90, 90))
        document.Entities.Add(New Line(New Vector3(50, 30, 0), New Vector3(20, 30, 0)))
        document.Entities.Add(New Arc(New Vector3(20, 25, 0), 5, 90, 270))
        document.Entities.Add(New Circle(New Vector3(75, 40, 0), 6.5))
        Dim file = Path.Combine(temp, "library-rings.dxf")
        document.Save(file)
        Dim analysis = DxfSorter.DrawingPrepAnalysis.Analyze(file)
        Require(analysis.ScaleState <> "Error" AndAlso analysis.SelectedRings.Count = 3, "teek leiab 3 kontuuri, sai " & analysis.SelectedRings.Count.ToString() & " " & analysis.ErrorText)
        Dim result = DxfSorter.ExactContours.Map(DxfSorter.DxfStructureCheck.Load(file), analysis.SelectedRings)
        Require(result.Contours.All(Function(c) c.ApproximatedEdges = 0), "kõik kontuurid täpsed, lähendusi " & String.Join(",", result.Contours.Select(Function(c) c.ApproximatedEdges)))
        Dim arcs = result.Contours.SelectMany(Function(c) c.Pieces).Where(Function(p) p.Kind = DxfSorter.ContourPieceKind.Arc).ToList()
        Require(result.Contours.Where(Function(c) c.IsCircle).Count() = 1 AndAlso arcs.Count = 5, "1 ring + 2 ümardust + 2 pilu kaart, sai " & arcs.Count.ToString())
        Require(arcs.Where(Function(a) a.SourceKind = "LWPOLYLINE").All(Function(a) Near(a.Radius, 10, 0.000000001) AndAlso Near(Math.Abs(a.Sweep), Math.PI / 2, 0.000000001)), "ümardused r 10, 90°")
        Require(result.UsedSourceEntities.Count = 6, "kõik 6 algobjekti on lõikes, sai " & result.UsedSourceEntities.Count.ToString())
    End Sub

    ' Sirge lõikab kaart ja jookseb üle: teegi sõlm on kaare kõõlul (mitte ringil). Ühenduspunkt peab olema sirge ja ringi täpne lõikepunkt.
    Private Sub MapCrossingJunction()
        Dim document As New DxfDocument()
        document.DrawingVariables.InsUnits = Units.DrawingUnits.Millimeters
        document.Entities.Add(New Arc(New Vector3(0, 0, 0), 20, -10, 190))
        document.Entities.Add(New Line(New Vector3(-25, -2, 0), New Vector3(25, -2, 0)))
        Dim file = Path.Combine(temp, "crossing.dxf")
        document.Save(file)
        Dim analysis = DxfSorter.DrawingPrepAnalysis.Analyze(file)
        Require(analysis.SelectedRings.Count = 1, "teek leiab ühe kontuuri, sai " & analysis.SelectedRings.Count.ToString() & " " & analysis.ErrorText)
        Dim mapped = DxfSorter.ExactContours.Map(DxfSorter.DxfStructureCheck.Load(file), analysis.SelectedRings).Contours(0)
        Require(mapped.ApproximatedEdges = 0 AndAlso mapped.Pieces.Count = 2, "sirge + kaar, sai " & mapped.Pieces.Count.ToString() & " tükki, lähendusi " & mapped.ApproximatedEdges.ToString())
        Dim x = Math.Sqrt(400 - 4)
        For Each piece In mapped.Pieces
            For Each p In {piece.Start, piece.Finish}
                Require(Near(p.Y, -2, 0.000000001) AndAlso Near(Math.Abs(p.X), x, 0.000000001), "ühenduspunkt (±" & x.ToString("0.######", CultureInfo.InvariantCulture) & ", -2), sai " & p.ToString())
            Next
        Next
        Dim arc = mapped.Pieces.Single(Function(p) p.Kind = DxfSorter.ContourPieceKind.Arc)
        Require(Near(arc.Radius, 20) AndAlso Near(arc.Center.X, 0) AndAlso Near(arc.Center.Y, 0), "kaar algobjektist (0,0) r 20")
    End Sub

    Private Sub MapFixtureRings(fixtures As String)
        For Each name In {"scale6.dxf", "scale6.dwg"}
            Dim file = Path.Combine(fixtures, name)
            Dim analysis = DxfSorter.DrawingPrepAnalysis.Analyze(file)
            Dim source = DxfSorter.CutPartSource.Load(file)
            Require(source.Document IsNot Nothing, name & ": algfail loetav, sai " & source.Problem)
            Dim result = DxfSorter.ExactContours.Map(source.Document, analysis.SelectedRings)
            Require(result.Contours.All(Function(c) c.ApproximatedEdges = 0), name & ": täpne, lähendusi " & String.Join(",", result.Contours.Select(Function(c) c.ApproximatedEdges)))
            Dim circle = result.Contours.SingleOrDefault(Function(c) c.IsCircle)
            Require(circle IsNot Nothing AndAlso Near(circle.Pieces(0).Radius, 5 / 6, 0.000000001), name & ": auk on ring r 5/6 joonisühikut")
            Require(result.Contours.Any(Function(c) c.Pieces.Count = 4 AndAlso c.Pieces.All(Function(p) p.Kind = DxfSorter.ContourPieceKind.Line)), name & ": välisäär 4 sirget")
        Next
    End Sub

    ' Peaaegu sirge kumerus (|b| ≈ 1e-9 … 2e-8) on kaarena raadiusega kõõl / (4|b|), 100 ühiku kõõlul kuni 2,5e10; ka kauge suur ARC
    ' katab oma piirkastiga rõnga. Piirkast ei mahtunud ruudustiku Int32 lahtrinumbrisse ja kogu kaardistus katkes (OverflowException).
    ' Teek teeb sellisest lõigust ühe kõõlu (pluss veerandpunkti); alla 1e-8 on kumerus sirge, sellest suurem jääb täpseks kaareks.
    Private Sub MapNearlyStraight()
        For Each bulge In {0.000000001, -0.000000001, 0.000000005}
            Dim mapped = MapLibraryRectangle(bulge)
            Dim label = "kumerus " & bulge.ToString("R", CultureInfo.InvariantCulture)
            Require(mapped.ApproximatedEdges = 0 AndAlso mapped.Pieces.Count = 4 AndAlso mapped.Pieces.All(Function(p) p.Kind = DxfSorter.ContourPieceKind.Line), label & ": 4 täpset sirget, sai " & String.Join(",", mapped.Pieces.Select(Function(p) p.Kind.ToString())) & ", lähendusi " & mapped.ApproximatedEdges.ToString())
            RequireRectangleCorners(mapped, 0.000000001, label)
        Next
        Dim curved = MapLibraryRectangle(0.00000002)
        Require(curved.ApproximatedEdges = 0 AndAlso curved.Pieces.Count = 4, "kumerus 2e-8: 4 täpset tükki, sai " & curved.Pieces.Count.ToString() & ", lähendusi " & curved.ApproximatedEdges.ToString())
        Dim arc = curved.Pieces.SingleOrDefault(Function(p) p.Kind = DxfSorter.ContourPieceKind.Arc)
        Require(arc IsNot Nothing AndAlso Near(arc.Radius, 100 / (4 * 0.00000002), 1) AndAlso Near(Math.Abs(arc.Bulge), 0.00000002, 0.000000000001) AndAlso arc.SourceKind = "LWPOLYLINE", "kumerus 2e-8: kaar r 1,25e9 ja kumerus 2e-8 algobjektist")
        RequireRectangleCorners(curved, 0.000001, "kumerus 2e-8")
        Dim document As New DxfDocument()
        document.Entities.Add(New Line(New Vector3(0, 0, 0), New Vector3(100, 0, 0)))
        document.Entities.Add(New Line(New Vector3(100, 0, 0), New Vector3(100, 50, 0)))
        document.Entities.Add(New Line(New Vector3(100, 50, 0), New Vector3(0, 50, 0)))
        document.Entities.Add(New Line(New Vector3(0, 50, 0), New Vector3(0, 0, 0)))
        ' Kaar on rõngast 1e10 kaugusel, aga selle ringi piirkast katab rõnga.
        document.Entities.Add(New Arc(New Vector3(50, 25, 0), 10000000000.0, 0, 1))
        Dim far = MapOne(document, MakeRing(Segment(0, 0, 100, 0), Segment(100, 0, 100, 50), Segment(100, 50, 0, 50), Segment(0, 50, 0, 0)))
        Require(far.ApproximatedEdges = 0 AndAlso far.Pieces.Count = 4 AndAlso far.Pieces.All(Function(p) p.Kind = DxfSorter.ContourPieceKind.Line AndAlso p.SourceKind = "LINE"), "kauge kaar R 1e10: 4 täpset sirget, sai " & String.Join(",", far.Pieces.Select(Function(p) p.Kind.ToString())))
        RequireRectangleCorners(far, 0.000000001, "kauge kaar R 1e10")
    End Sub

    ' Ristkülik 100 × 50, mille alumisel lõigul on kumerus; rõngas tuleb DrawingPrep teegist.
    Private Function MapLibraryRectangle(bulge As Double) As DxfSorter.MappedContour
        Dim document As New DxfDocument()
        document.DrawingVariables.InsUnits = Units.DrawingUnits.Millimeters
        document.Entities.Add(New Polyline2D({New Polyline2DVertex(0, 0, bulge), New Polyline2DVertex(100, 0, 0), New Polyline2DVertex(100, 50, 0), New Polyline2DVertex(0, 50, 0)}, True))
        Dim drawingPath = Path.Combine(temp, "near-straight.dxf")
        document.Save(drawingPath)
        Dim analysis = DxfSorter.DrawingPrepAnalysis.Analyze(drawingPath)
        Require(analysis.SelectedRings.Count = 1, "kumerus " & bulge.ToString("R", CultureInfo.InvariantCulture) & ": teek leiab ühe kontuuri, sai " & analysis.SelectedRings.Count.ToString() & " " & analysis.ErrorText)
        Return DxfSorter.ExactContours.Map(DxfSorter.DxfStructureCheck.Load(drawingPath), analysis.SelectedRings).Contours(0)
    End Function

    ' Kõik ühenduspunktid on ristküliku 100 × 50 nurgad.
    Private Sub RequireRectangleCorners(mapped As DxfSorter.MappedContour, tolerance As Double, label As String)
        Dim corners = {New Vector2(0, 0), New Vector2(100, 0), New Vector2(100, 50), New Vector2(0, 50)}
        For Each piece In mapped.Pieces
            For Each p In {piece.Start, piece.Finish}
                Require(corners.Any(Function(q) Vector2.Distance(p, q) <= tolerance), label & ": ühenduspunkt nurgas, sai " & p.ToString())
            Next
        Next
    End Sub
End Module
