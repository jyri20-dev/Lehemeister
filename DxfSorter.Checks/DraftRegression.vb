Imports DxfSorter.Drafting

''' <summary>Joonestuse 2D käskude geomeetria (1.37.0). Arvud on samad, mis Jüri 2D CAD-is 25.12.2026 päriselt läbi proovitud näidetel:
''' nurga väljalõige 2 × 1, sälk 3 × 1, kolmnurksälk 1 / 60° vabastusringiga 0,5, faas 2 × 1, leevendus Ø1.</summary>
Friend Module DraftRegression
    Private Function P(x As Double, y As Double) As DPoint
        Return New DPoint(x, y)
    End Function

    Private Sub Near(what As String, found As Double, expected As Double, Optional tolerance As Double = 0.000001)
        If Math.Abs(found - expected) > tolerance OrElse Double.IsNaN(found) Then
            Throw New Exception($"Joonestuse geomeetria: {what}: {found.ToString("R", Globalization.CultureInfo.InvariantCulture)}, ootus {expected.ToString("R", Globalization.CultureInfo.InvariantCulture)}.")
        End If
    End Sub

    Private Sub Near(what As String, found As DPoint, x As Double, y As Double, Optional tolerance As Double = 0.000001)
        Near(what & " X", found.X, x, tolerance)
        Near(what & " Y", found.Y, y, tolerance)
    End Sub

    Private Sub Ensure(what As String, ok As Boolean)
        If Not ok Then Throw New Exception("Joonestuse geomeetria: " & what)
    End Sub

    Private Function Box(x0 As Double, y0 As Double, x1 As Double, y1 As Double) As List(Of DraftCurve)
        Return New List(Of DraftCurve) From {DraftCurve.Line(P(x0, y0), P(x1, y0)), DraftCurve.Line(P(x1, y0), P(x1, y1)), DraftCurve.Line(P(x1, y1), P(x0, y1)), DraftCurve.Line(P(x0, y1), P(x0, y0))}
    End Function

    Private Function AreaOf(curves As List(Of DraftCurve)) As Double
        Dim ordered = DraftContours.Ordered(curves)
        If ordered Is Nothing Then Throw New Exception("Joonestuse geomeetria: kontuur ei ole kinni (" & String.Join(" | ", curves) & ").")
        Return Math.Abs(DraftContours.SignedArea(ordered))
    End Function

    Private Function Applied(shape As List(Of DraftCurve), first As Integer, second As Integer, result As CornerResult) As List(Of DraftCurve)
        If result.Problem <> "" Then Throw New Exception("Joonestuse geomeetria: " & result.Problem)
        Dim left = shape.Where(Function(item, index) index <> first AndAlso index <> second).ToList()
        If result.First IsNot Nothing Then left.Add(result.First)
        If result.Second IsNot Nothing Then left.Add(result.Second)
        left.AddRange(result.Added)
        Return left
    End Function

    Public Sub Run()
        Input()
        Crossing()
        Corners()
        Tangents()
        Restored()
        Contours()
        Moves()
        Trimming()
        Doubles()
        Console.WriteLine("PASS: Joonestuse 2D geomeetria (sisestus, lõikumised, nurgad, sälgud, puutujad, kontuurid, venitamine, trimmimine, topelt jooned).")
    End Sub

    ' 1.39.1 (Jüri 25.12.2026: 150.300 pidi tegema klotsi 150 × 300, aga tuli 109 × 103): laius ja kõrgus iga tavalise eraldajaga.
    Private Sub Sizes()
        For Each entry In {"150 300", "150x300", "150X300", "150×300", "150*300", "150;300", "150,300", "150, 300", "150.300", " 150  300 ", "300/2 300", "150 , 300", "150" & ChrW(160) & "300", "150" & ChrW(1093) & "300"}
            Dim size = DraftInput.ParseSize(entry)
            Ensure("suurus """ & entry & """", size.Kind = DraftInputKind.Numbers AndAlso size.Values.SequenceEqual({150.0, 300.0}))
        Next
        For Each pair In {("150.5", 150.5), ("150.25", 150.25), ("1200", 1200.0), ("-30", -30.0), (".125", 0.125), ("0.500", 0.5), ("97.35", 97.35), ("33.333333", 33.333333)}
            Dim size = DraftInput.ParseSize(pair.Item1)
            Ensure("ainult laius " & pair.Item1, size.Kind = DraftInputKind.Number AndAlso Math.Abs(size.Values(0) - pair.Item2) < 0.0000001)
        Next
        Ensure("300.80 on 300 x 80", DraftInput.ParseSize("300.80").Values.SequenceEqual({300.0, 80.0}))
        Ensure("150.5,300.25", DraftInput.ParseSize("150.5,300.25").Values.SequenceEqual({150.5, 300.25}))
        Ensure("150,5 300", DraftInput.ParseSize("150,5 300").Values.SequenceEqual({150.5, 300.0}))
        For Each wrong In {"", "x", "1 2 3", "1,2,3", "a 5"}
            Ensure("vale suurus """ & wrong & """", DraftInput.ParseSize(wrong).Kind = DraftInputKind.Wrong)
        Next
    End Sub

    Private Sub Input()
        Sizes()
        Dim read = Function(text As String, point As Boolean) DraftInput.Parse(text, point)
        Ensure("100 on arv", read("100", True).Kind = DraftInputKind.Number AndAlso read("100", True).Values(0) = 100)
        Dim absolute = read("10,20.5", True)
        Ensure("10,20.5 on punkt", absolute.Kind = DraftInputKind.Absolute AndAlso absolute.Values(0) = 10 AndAlso absolute.Values(1) = 20.5)
        Dim negative = read("-15,-7", True)
        Ensure("-15,-7 on punkt", negative.Kind = DraftInputKind.Absolute AndAlso negative.Values(0) = -15 AndAlso negative.Values(1) = -7)
        Ensure("12,5 arvu küsides", read("12,5", False).Kind = DraftInputKind.Number AndAlso read("12,5", False).Values(0) = 12.5)
        Ensure("10 20 30 on kolm arvu", read("10 20 30", False).Kind = DraftInputKind.Numbers AndAlso read("10 20 30", False).Values.Count = 3)
        Ensure("50 30 on nihe", read("50 30", True).Kind = DraftInputKind.Relative)
        Ensure("=50 30 on punkt", read("=50 30", True).Kind = DraftInputKind.Absolute)
        Dim polar = read("100<45", True)
        Ensure("100<45", polar.Kind = DraftInputKind.Polar AndAlso polar.Values(1) = 45)
        Near("tehe", read("(30+5)*2-10/4", False).Values(0), 67.5)
        Near("miinustehe", read("-3*-2", False).Values(0), 6)
        For Each wrong In {"", "abc", "1/0", "(2", "1,2,3", "5<", "2)", "1 2 3"}
            Ensure("vale sisestus """ & wrong & """", read(wrong, True).Kind = DraftInputKind.Wrong)
        Next
    End Sub

    Private Sub Crossing()
        Dim across = DraftCurve.Line(P(0, 0), P(10, 0)), up = DraftCurve.Line(P(4, -5), P(4, 5))
        Near("lõikepunkt", DraftGeometry.Crossings(across, up)(0), 4, 0)
        Ensure("paralleelsed ei lõiku", DraftGeometry.SupportCrossings(across, DraftCurve.Line(P(0, 1), P(10, 1))).Count = 0)
        ' Lühendamine: alles jääb klõpsatud pool.
        Near("lühendatud vasak pool", DraftGeometry.TrimTo(across, P(1, 0), up).B, 4, 0)
        Near("lühendatud parem pool", DraftGeometry.TrimTo(across, P(9, 0), up).A, 4, 0)
        Near("pikendatud", DraftGeometry.TrimTo(across, P(2, 0), DraftCurve.Line(P(15, 1), P(15, 9))).B, 15, 0)
        Near("pikendatud algusest", DraftGeometry.TrimTo(across, P(9, 0), DraftCurve.Line(P(-3, 1), P(-3, 9))).A, -3, 0)
        ' Sama näide mis tema 2D CAD-is: joon pikeneb kaare täisringini.
        Dim arc = DraftCurve.ArcBetween(P(0, 0), P(5, 0), DPoint.Polar(1, 5), True)
        Near("joon kaare ringini", DraftGeometry.TrimTo(DraftCurve.Line(P(-9, -3), P(1, -3)), P(1, -3), arc).B, 4, -3)
        ' Kaare pikendamine ja lühendamine.
        Dim quarter = DraftCurve.Arc(P(0, 0), 10, 0, Math.PI / 2)
        Dim longer = DraftGeometry.TrimAt(quarter, P(0, 10), P(-10, 0))
        Near("kaar pikemaks", longer.Sweep, Math.PI)
        Dim back = DraftGeometry.TrimAt(quarter, P(10, 0), P(0, -10))
        Near("kaar algusest pikemaks", back.Sweep, Math.PI)
        Near("kaare uus algus", back.A, 0, -10)
        Dim shorter = DraftGeometry.TrimAt(quarter, P(10, 0), DPoint.Polar(Math.PI / 4, 10))
        Near("kaar lühemaks", shorter.Sweep, Math.PI / 4)
        ' Ring poolitatakse täiskaareks, täiskaar kaheks.
        Dim ring = DraftGeometry.SplitAt(DraftCurve.Circle(P(1, 1), 2), P(1, 3))
        Ensure("ring üheks täiskaareks", ring.Count = 1 AndAlso ring(0).A.DistanceTo(P(1, 3)) < 0.000001)
        Dim halves = DraftGeometry.SplitAt(across, P(3, 0))
        Ensure("joon kaheks", halves.Count = 2 AndAlso Math.Abs(halves(0).Length - 3) < 0.000001 AndAlso Math.Abs(halves(1).Length - 7) < 0.000001)
        Near("ühendatud", DraftGeometry.Combine(halves(1), halves(0)).Length, 10)
        Ensure("murtud jooni ei ühendata", DraftGeometry.Combine(across, up) Is Nothing)
        Dim half1 = DraftCurve.Arc(P(0, 0), 3, 0, Math.PI), half2 = DraftCurve.Arc(P(0, 0), 3, Math.PI, Math.PI)
        Ensure("kaks poolringi ringiks", DraftGeometry.Combine(half1, half2).IsCircle)
        Near("päripäeva kaared", DraftGeometry.Combine(half1.Reversed(), DraftCurve.Arc(P(0, 0), 3, Math.PI, 1)).Length, 3 * (Math.PI + 1))
    End Sub

    Private Sub Corners()
        ' Ristkülik -18,-8 … -4,-1 (14 × 7), samad käsud ja mõõdud mis tema 2D CAD-is.
        Dim shape = Box(-18, -8, -4, -1)
        Dim full = 14.0 * 7.0
        Near("ristküliku pindala", AreaOf(shape), full)
        ' Väljalõige: vasakult servalt 2, ülemiselt 1.
        Dim notch = DraftCorners.Notch(shape(3), P(-18, -2), shape(2), P(-17, -1), 2, 1)
        Near("nurga väljalõige", AreaOf(Applied(shape, 3, 2, notch)), full - 2)
        Near("vasak serv algab", notch.First.A, -18, -3)
        Near("ülemine serv algab", notch.Second.A, -17, -1)
        Dim eased = DraftCorners.Notch(shape(3), P(-18, -2), shape(2), P(-17, -1), 2, 1, 0.5)
        Near("väljalõige vabastusringiga", AreaOf(Applied(shape, 3, 2, eased)), full - 2 - 0.75 * Math.PI * 0.0625)
        ' Faas 2 × 1 paremas ülanurgas ja leevendus Ø1.
        Dim bevel = DraftCorners.Bevel(shape(2), P(-5, -1), shape(1), P(-4, -2), 2, 1)
        Near("faas", AreaOf(Applied(shape, 2, 1, bevel)), full - 1)
        Near("faas algab", bevel.Added(0).A, -6, -1)
        Dim relief = DraftCorners.Relief(shape(0), P(-17, -8), shape(3), P(-18, -7), 1)
        Near("leevendus", AreaOf(Applied(shape, 0, 3, relief)), full - Math.PI * 0.25 / 4)
        Dim round = DraftCorners.Fillet(shape(0), P(-5, -8), shape(1), P(-4, -7), 1.5)
        Near("ümardus", AreaOf(Applied(shape, 0, 1, round)), full - (1.5 * 1.5 - Math.PI * 1.5 * 1.5 / 4))
        Ensure("ümardus puutub", Math.Abs(round.Added(0).Sweep) < Math.PI / 2 + 0.0001)
        Ensure("liiga suur raadius", DraftCorners.Fillet(shape(0), P(-5, -8), shape(1), P(-4, -7), 8).Problem <> "")
        ' Ümardus joone ja kaare vahel: kaar puudutab mõlemat.
        Dim dome = DraftCurve.ArcBetween(P(0, 0), P(10, 0), P(-10, 0), True), floor = DraftCurve.Line(P(-10, 0), P(10, 0))
        Dim soft = DraftCorners.Fillet(floor, P(9, 0), dome, DPoint.Polar(0.2, 10), 1)
        Ensure("ümardus kaarega: " & soft.Problem, soft.Problem = "")
        Near("kaar puudutab joont", soft.Added(0).Center.Y, 1)
        Near("kaar puudutab kaart", soft.Added(0).Center.Size, 9)
        Dim dip = New List(Of DraftCurve) From {soft.First, soft.Second, soft.Added(0)}
        Ensure("kaarega nurk jääb kinni vasakul", DraftContours.Joints(dip).All(Function(joint) joint.Count = 2))
        ' Nurk tekib ka siis, kui elemendid veel kokku ei ulatu.
        Dim apart = DraftCorners.Fillet(DraftCurve.Line(P(2, 0), P(9, 0)), P(5, 0), DraftCurve.Line(P(0, 3), P(0, 9)), P(0, 5), 1)
        Near("ümardus lahti olevate joonte vahel", apart.Added(0).Center, 1, 1)
        ' Sälgud: ülemisel serval 3 × 1, alumisel kolmnurk kõrgusega 1 ja 60°, vabastusring 0,5.
        Dim side = DraftCorners.SideNotch(shape(2), P(-10, -1), P(-10, -5), 1, 3)
        Near("ristkülikusälk", AreaOf(Applied(shape, 2, -1, side)), full - 3)
        Dim tip = DraftCorners.TriangleNotch(shape(0), P(-13, -8), P(-13, -4), 1, 60)
        Near("kolmnurksälk", AreaOf(Applied(shape, 0, -1, tip)), full - Math.Tan(Math.PI / 6))
        Dim key = DraftCorners.TriangleNotch(shape(0), P(-13, -8), P(-13, -4), 1, 60, 0.5)
        Near("kolmnurksälk ringiga", AreaOf(Applied(shape, 0, -1, key)), full - Math.Tan(Math.PI / 6) - Math.PI * 0.0625 * 300 / 360, 0.000001)
        Ensure("liiga lai sälk", DraftCorners.SideNotch(shape(1), P(-4, -4), P(-10, -4), 1, 30).Problem <> "")
        ' Sälk ringil jääb kinniseks kontuuriks.
        Dim disc = DraftCorners.SideNotch(DraftCurve.Circle(P(0, 0), 10), P(10, 0), P(0, 0), 2, 4)
        Dim slotted = New List(Of DraftCurve) From {disc.First}
        slotted.AddRange(disc.Added)
        Dim segment = 100 * Math.Asin(0.2) - 2 * Math.Sqrt(96)
        Near("sälk ringil", AreaOf(slotted), Math.PI * 100 - 8 - segment)
    End Sub

    Private Sub Tangents()
        Dim ring = DraftCurve.Circle(P(0, 0), 5)
        Dim touch = DraftGeometry.TangentPoint(ring, P(0, 5), P(13, 0)).Value
        Near("puutuja punktist: risti raadiusega", (touch - P(13, 0)).Dot(touch), 0)
        Ensure("puutepunkt üleval", touch.Y > 0)
        Ensure("ringi seest puutujat ei ole", Not DraftGeometry.TangentPoint(ring, P(0, 5), P(1, 0)).HasValue)
        Dim other = DraftCurve.Circle(P(20, 0), 3)
        Dim outer = DraftGeometry.CommonTangent(ring, P(0, 5), other, P(20, 3))
        Near("väline puutuja 1", ring.Center.DistanceTo(outer.A), 5)
        Near("väline puutuja risti 1", (outer.B - outer.A).Dot(outer.A), 0)
        Near("väline puutuja risti 2", (outer.B - outer.A).Dot(outer.B - other.Center), 0)
        Ensure("väline puutuja üleval", outer.A.Y > 0 AndAlso outer.B.Y > 0)
        Dim inner = DraftGeometry.CommonTangent(ring, P(0, 5), other, P(20, -3))
        Ensure("sisemine puutuja", inner.A.Y > 0 AndAlso inner.B.Y < 0)
        Near("sisemine puutuja risti", (inner.B - inner.A).Dot(inner.B - other.Center), 0)
        Dim three = DraftGeometry.CircleThrough(P(1, 0), P(0, 1), P(-1, 0))
        Near("kolme punkti ring", three.Radius, 1)
        Ensure("sirgel olevad punktid", DraftGeometry.CircleThrough(P(0, 0), P(1, 1), P(2, 2)) Is Nothing)
        Near("kaar kolme punktiga", DraftGeometry.ArcThrough(P(1, 0), P(-1, 0), P(0, 1)).Sweep, Math.PI)
        Ensure("kaar läbi alumise punkti", DraftGeometry.ArcThrough(P(1, 0), P(-1, 0), P(0, -1)).Covers(P(0, -1)))
        ' Ring kolme sirge vahel: 3-4-5 kolmnurga siseringi raadius on 1.
        Dim a = DraftCurve.Line(P(0, 0), P(4, 0)), b = DraftCurve.Line(P(0, 0), P(0, 3)), c = DraftCurve.Line(P(4, 0), P(0, 3))
        Dim incircle = DraftGeometry.CircleByRules({DraftGeometry.CircleRule.Tangent(a, P(1, 0)), DraftGeometry.CircleRule.Tangent(b, P(0, 1)), DraftGeometry.CircleRule.Tangent(c, P(2, 1.5))})
        Near("sisering", incircle.Radius, 1)
        Near("siseringi keskpunkt", incircle.Center, 1, 1)
        ' Kaks puutujat ja punkt; puutuja ja kaks punkti; kaks puutujat ja raadius.
        Dim corner = DraftGeometry.CircleByRules({DraftGeometry.CircleRule.Tangent(a, P(3, 0)), DraftGeometry.CircleRule.Tangent(b, P(0, 3)), DraftGeometry.CircleRule.Pass(P(1, 2))})
        Near("kaks puutujat ja punkt: raadius = X", corner.Radius, corner.Center.X)
        Near("kaks puutujat ja punkt: läbib punkti", corner.Center.DistanceTo(P(1, 2)), corner.Radius)
        Dim pair = DraftGeometry.CircleByRules({DraftGeometry.CircleRule.Tangent(a, P(2, 0)), DraftGeometry.CircleRule.Pass(P(1, 2)), DraftGeometry.CircleRule.Pass(P(3, 2))})
        Near("puutuja ja kaks punkti", pair.Center.X, 2)
        Near("puutuja ja kaks punkti: raadius", pair.Radius, 1.25)
        Dim given = DraftGeometry.CircleByRules({DraftGeometry.CircleRule.Tangent(a, P(2, 0)), DraftGeometry.CircleRule.Tangent(b, P(0, 2))}, 1.5)
        Near("kaks puutujat ja raadius", given.Center, 1.5, 1.5)
        ' Puutujad ringidele: väljast mõlemat.
        Dim left = DraftCurve.Circle(P(-10, 0), 4), right = DraftCurve.Circle(P(10, 0), 4)
        Dim between = DraftGeometry.CircleByRules({DraftGeometry.CircleRule.Tangent(left, P(-6, 0)), DraftGeometry.CircleRule.Tangent(right, P(6, 0)), DraftGeometry.CircleRule.Pass(P(0, 6))})
        Near("ring kahe ringi vahel", between.Radius, 6)
        Dim smooth = DraftGeometry.TangentArc(P(0, 0), P(1, 0), P(5, 5))
        Near("puutuv kaar", smooth.Center, 0, 5)
        Near("puutuva kaare suund", smooth.Heading(0), 1, 0)
        Ensure("otse edasi kaart ei ole", DraftGeometry.TangentArc(P(0, 0), P(1, 0), P(5, 0)) Is Nothing)
    End Sub

    ''' <summary>Ümarduse, faasi või sälgu kustutamine: naabrid pikenevad oma lõikepunktini.</summary>
    Private Sub Restored()
        Dim bottom = DraftCurve.Line(P(10, 0), P(100, 0)), side = DraftCurve.Line(P(0, 60), P(0, 10))
        Dim corner = DraftCorners.Restore(bottom, P(10, 0), side, P(0, 10))
        Near("taastatud nurk", corner.Vertex, 0, 0)
        Near("taastatud alumine", corner.First.Length, 100)
        Near("taastatud külg", corner.Second.Length, 60)
        ' Sälk serval: mõlemad pooled on samal sirgel, saab ühe elemendi.
        Dim whole = DraftCorners.Restore(DraftCurve.Line(P(0, 0), P(40, 0)), P(40, 0), DraftCurve.Line(P(100, 0), P(60, 0)), P(60, 0))
        Near("sälgu serv jälle terve", whole.First.Length, 100)
        Ensure("sälgu serv on üks element", whole.Second Is Nothing)
        Dim ring = DraftCorners.Restore(DraftCurve.Arc(P(0, 0), 10, 0, 1), P(10 * Math.Cos(1), 10 * Math.Sin(1)), DraftCurve.Arc(P(0, 0), 10, 1.5, 1), P(10 * Math.Cos(1.5), 10 * Math.Sin(1.5)))
        Near("sälk kaarel: kaar jälle terve", ring.First.Sweep, 2.5)
        ' Kaar ja sirge.
        Dim half = Math.PI / 2
        Dim mixed = DraftCorners.Restore(DraftCurve.Line(P(-20, 0), P(-12, 0)), P(-12, 0), DraftCurve.Arc(P(0, 0), 10, half, 1), P(10 * Math.Cos(half + 1), 10 * Math.Sin(half + 1)))
        Near("sirge ja kaare nurk", mixed.Vertex, -10, 0)
        Near("kaar pikeneb", mixed.Second.Length, 10 * half)
        Ensure("paralleelsetel sirgetel nurka ei ole", DraftCorners.Restore(DraftCurve.Line(P(0, 0), P(10, 0)), P(10, 0), DraftCurve.Line(P(0, 5), P(10, 5)), P(10, 5)).Problem <> "")
        Ensure("lõikepunkt teisel pool: nurka ei taastata", DraftCorners.Restore(DraftCurve.Line(P(5, 0), P(20, 0)), P(20, 0), DraftCurve.Line(P(0, 5), P(0, 20)), P(0, 5)).Problem <> "")
        Ensure("sälk elemendi otsas", DraftCorners.SideNotch(DraftCurve.Line(P(0, 0), P(100, 0)), P(15, 0), P(15, 1), 5, 30).Problem.Contains("otsani"))
        Ensure("väljalõige kogu elemendi pikkuses", DraftCorners.Notch(DraftCurve.Line(P(0, 0), P(100, 0)), P(50, 0), DraftCurve.Line(P(0, 0), P(0, 60)), P(0, 30), 10, 60).Problem <> "")
        Ensure("paindejoonte kihid", DraftLayers.KindOf("Bend Lines Up") = DraftLayers.Bend AndAlso DraftLayers.KindOf("YELLOW") = DraftLayers.Bend AndAlso DraftLayers.KindOf("0") = DraftLayers.Contour AndAlso DraftLayers.KindOf("Centerlines") = DraftLayers.Note)
    End Sub

    Private Sub Contours()
        Dim shape = Box(0, 0, 10, 5)
        shape.Add(DraftCurve.Circle(P(3, 3), 1))
        shape.Add(DraftCurve.Line(P(20, 0), P(25, 0)))
        shape.Add(DraftCurve.Line(P(25, 0), P(25, 4)))
        Ensure("kolm kontuuri", DraftContours.Groups(shape).Count = 3)
        Dim joints = DraftContours.Joints(shape)
        Ensure("lahtised otsad", joints.Where(Function(joint) joint.Count = 1).Count() = 2 AndAlso joints.Where(Function(joint) joint.Count = 2).Count() = 5)
        Dim ordered = DraftContours.Ordered(shape.Take(4).ToList())
        Ensure("sees", DraftContours.Contains(ordered, P(5, 2)) AndAlso Not DraftContours.Contains(ordered, P(11, 2)))
        Ensure("lahtine ahel ei ole kontuur", DraftContours.Ordered(shape.Skip(5).ToList()) Is Nothing)
        Ensure("lahtise ahela järjekord", DraftContours.Chain(shape.Skip(5).ToList()).Count = 2)
        Dim ccw = DraftContours.SignedArea(ordered) > 0
        Dim wider = DraftContours.Offset(ordered, If(ccw, -1, 1), True)
        Near("samakaugus väljas", Math.Abs(DraftContours.SignedArea(wider)), 12 * 7)
        Dim tighter = DraftContours.Offset(ordered, If(ccw, 1, -1), True)
        Near("samakaugus sees", Math.Abs(DraftContours.SignedArea(tighter)), 8 * 3)
    End Sub

    Private Sub Moves()
        Dim arc = DraftCurve.Arc(P(1, 0), 2, 0, Math.PI / 2)
        Dim turned = arc.Moved(DraftMove.Turn(P(0, 0), Math.PI / 2))
        Near("pööratud kaar", turned.A, 0, 3)
        Dim seen = arc.Moved(DraftMove.Mirror(P(0, 0), P(0, 1)))
        Near("peegeldatud kaar algus", seen.A, -3, 0)
        Near("peegeldatud kaar lõpp", seen.B, -1, 2)
        Near("skaleeritud", arc.Moved(DraftMove.Resize(P(1, 0), 3)).Radius, 6)
        Dim both = DraftMove.Shift(P(5, 0)).Followed(DraftMove.Turn(P(0, 0), Math.PI))
        Near("nihe ja pööre", both.Place(P(1, 1)), -6, -1)
        Dim inside = Function(q As DPoint) q.X > 5
        Near("venitatud joon", DraftGeometry.Stretch(DraftCurve.Line(P(0, 0), P(10, 0)), inside, P(2, 0)).Length, 12)
        Near("nihkunud joon", DraftGeometry.Stretch(DraftCurve.Line(P(8, 0), P(10, 0)), inside, P(2, 0)).A, 10, 0)
        Dim stretched = DraftGeometry.Stretch(DraftCurve.ArcBetween(P(5, 0), P(9, 0), P(1, 0), True), inside, P(2, 0))
        Near("venitatud poolring", stretched.Radius, 5)
        Near("venitatud poolringi lõpp jääb", stretched.B, 1, 0)
        Near("venitatud poolringi algus", stretched.A, 11, 0)
    End Sub

    ' 1.39.0: trimmimine ja pikendamine nagu tema AutoCAD-is.
    Private Sub Trimming()
        Dim level = DraftCurve.Line(P(0, 20), P(200, 20))
        Dim posts As New List(Of DraftCurve) From {DraftCurve.Line(P(50, 0), P(50, 100)), DraftCurve.Line(P(150, 0), P(150, 100))}
        Dim middle = DraftTrim.Cut(level, P(100, 21), posts)
        Near("trimmi: kaduva osa algus", middle.Removed.A, 50, 20)
        Near("trimmi: kaduva osa lõpp", middle.Removed.B, 150, 20)
        Ensure("trimmi: alles jääb kaks tükki", middle.Kept.Count = 2)
        Near("trimmi: vasak tükk", middle.Kept(0).Length, 50)
        Near("trimmi: parem tükk", middle.Kept(1).A, 150, 20)
        Dim tail = DraftTrim.Cut(level, P(10, 20), posts)
        Ensure("trimmi: otsast jääb üks tükk", tail.Kept.Count = 1)
        Near("trimmi: otsast alles", tail.Kept(0).Length, 150)
        Ensure("trimmi: ilma lõikumiseta kaob tervikuna", DraftTrim.Cut(level, P(100, 20), New List(Of DraftCurve)).Whole)
        ' Nurgas kokku saavad jooned: ots ise ei ole lõikumine.
        Dim square = Box(0, 0, 100, 60)
        Ensure("trimmi: ristküliku külg kaob tervikuna", DraftTrim.Cut(square(0), P(50, 0), square.Skip(1)).Whole)
        Dim ring = DraftCurve.Circle(P(50, 50), 30)
        Dim half = DraftTrim.Cut(ring, P(80, 50), {DraftCurve.Line(P(50, 0), P(50, 100))})
        Near("trimmi: poolring alles", half.Kept(0).Length, Math.PI * 30, 0.0001)
        Near("trimmi: poolring vasakul", half.Kept(0).At(0.5), 20, 50, 0.0001)
        Ensure("trimmi: ring ühe lõikumisega kaob tervikuna", DraftTrim.Cut(ring, P(20, 50), {DraftCurve.Line(P(50, 50), P(100, 50))}).Whole)
        ' Üle nullnurga: kaduv osa on seal, kus klõpsati.
        Dim right = DraftTrim.Cut(ring, P(79, 45), {DraftCurve.Line(P(60, 0), P(60, 100))})
        Ensure("trimmi: ringi lühem osa üle nullnurga", right.Removed.Length < right.Kept(0).Length)
        Dim arc = DraftCurve.ArcBetween(P(0, 0), P(10, 0), P(-10, 0), True)
        Dim upper = DraftTrim.Cut(arc, P(7, 7), {DraftCurve.Line(P(0, 0), P(0, 20))})
        Near("trimmi: kaarest jääb veerand", upper.Kept(0).A, 0, 10, 0.0001)
        ' Pikendamine.
        Dim added As DraftCurve = Nothing
        Dim longer = DraftTrim.Reach(DraftCurve.Line(P(60, 20), P(100, 20)), P(95, 20), posts, added)
        Near("pikenda: uus ots", longer.B, 150, 20)
        Near("pikenda: lisatud osa", added.Length, 50)
        Near("pikenda: teine ots", DraftTrim.Reach(DraftCurve.Line(P(60, 20), P(100, 20)), P(62, 20), posts, added).A, 50, 20)
        Ensure("pikenda: ei ole kuhu", DraftTrim.Reach(DraftCurve.Line(P(60, 200), P(100, 200)), P(95, 200), posts, added) Is Nothing)
        Dim bow = DraftTrim.Reach(DraftCurve.ArcBetween(P(0, 0), P(10, 0), P(0, 10), True), P(0, 10), {DraftCurve.Line(P(-20, 0), P(-5, 0))}, added)
        Near("pikenda: kaar", bow.B, -10, 0, 0.0001)
        ' Lõikejoon.
        Dim fence As New List(Of DPoint) From {P(100, -10), P(100, 90), P(20, 90), P(20, -10)}
        Dim struckAt = DraftTrim.Struck(level, fence)
        Ensure("lõikejoon läbib kaks korda", struckAt.Count = 2)
        Dim both = DraftTrim.CutAll(level, struckAt, posts)
        Ensure("lõikejoonega jääb parem ots", both.Kept.Count = 1)
        Near("lõikejoonega jääb parem ots", both.Kept(0).A, 150, 20)
    End Sub

    ' Ligikaudsed puutujad (3D-programmide DXF): ümardus läheb sirgeks üle paari tuhandiku täpsusega.
    Private Sub TrimTouches()
        For Each off In {0.0, 0.0004, -0.0004, 0.0009, -0.0009}
            Dim name = " (" & off.ToString(Globalization.CultureInfo.InvariantCulture) & ")"
            Dim base = DraftCurve.Line(P(0, 0), P(200, 0))
            Dim wheel = DraftCurve.Circle(P(100, 50 + off), 50)
            Dim cut = DraftTrim.Cut(base, P(30, 0), {wheel})
            Ensure("trimmi: puutepunkt jagab sirge kaheks" & name, cut.Kept.Count = 1)
            Near("trimmi: puutepunktist alates alles" & name, cut.Kept(0).A.X, 100, 0.001)
            Dim ring = DraftTrim.Cut(wheel, P(100, 100), {base, DraftCurve.Line(P(0, 50), P(200, 50))})
            Near("trimmi: ringist ülemine pool" & name, ring.Removed.Length, Math.PI * 50, 0.01)
            Ensure("trimmi: ringist jääb üks tükk" & name, ring.Kept.Count = 1 AndAlso ring.Kept(0).Length > 100)
            ' Ümardusega nurk: sirge ja kaare ühine ots ei ole lõikumine.
            Dim corner = DraftCurve.ArcBetween(P(200, 50 + off), P(200, 0), P(250, 50 + off), True)
            Ensure("trimmi: ümarduse algus ei jaga sirget" & name, DraftTrim.Cut(base, P(150, 0), {corner}).Whole)
            Ensure("trimmi: sirge ots ei jaga kaart" & name, DraftTrim.Cut(corner, corner.At(0.5), {base}).Whole)
            ' Kaar, mis läheb pikema sirge keskelt üles.
            Dim branch = DraftCurve.ArcBetween(P(80, 20 + off), P(80, 0), P(100, 20 + off), True)
            Dim part = DraftTrim.Cut(base, P(20, 0), {branch})
            Near("trimmi: kaare ots sirge keskel" & name, part.Kept(0).A.X, 80, 0.001)
            ' Kaks ringi: väljast ja seest puutuvad.
            Dim outside = DraftCurve.Circle(P(170 + off, 50), 20)
            Ensure("trimmi: ringid puutuvad ühes kohas" & name, DraftTrim.Cut(DraftCurve.Circle(P(100, 50), 50), P(50, 50), {outside}).Whole)
        Next
        ' Jääk alla sajandiku ei jää alles.
        Dim tiny = DraftTrim.Cut(DraftCurve.Line(P(0, 0), P(100, 0)), P(50, 0), {DraftCurve.Line(P(0.004, -5), P(0.004, 5)), DraftCurve.Line(P(60, -5), P(60, 5))})
        Ensure("trimmi: pisikest jääki ei teki", tiny.Kept.Count = 1)
        Near("trimmi: alles õige pool", tiny.Kept(0).A, 60, 0)
    End Sub

    Private Sub DoublesJudged()
        ' Ristkülik; ülemise külje asemel lühike tükk õiges mõõdus ja selle peal üle ulatuv pikk joon.
        Dim drawn As New List(Of DraftCurve) From {DraftCurve.Line(P(0, 0), P(100, 0)), DraftCurve.Line(P(100, 0), P(100, 60)), DraftCurve.Line(P(0, 60), P(0, 0)),
            DraftCurve.Line(P(0, 60), P(100, 60)), DraftCurve.Line(P(-10, 60), P(110, 60))}
        Dim found = DraftOverlap.Find(drawn)
        Ensure("topelt: üle ulatuv osa ei kao, jääb käsitsi parandada (" & String.Join(",", found.Extra) & ")", found.Extra.Count = 0 AndAlso found.Doubtful.SequenceEqual({3}))
        ' Iga koht, kus enne oli joon, peab pärast kustutamist alles olema (juhuslikud kattuvad tükid ristkülikute külgedel).
        Dim dice As New Random(7)
        For round = 1 To 400
            Dim pieces = Box(0, 0, 100, 60)
            For k = 1 To dice.Next(2, 7)
                Dim a = dice.Next(-3, 12) * 10, b = dice.Next(-3, 14) * 10
                If a <> b Then pieces.Add(DraftCurve.Line(P(a, 60), P(b, 60)))
                If k Mod 3 = 0 Then pieces.AddRange(Box(a, 60, 20, 10))
            Next
            Dim judged = DraftOverlap.Find(pieces)
            Dim left_ = Enumerable.Range(0, pieces.Count).Where(Function(k) Not judged.Extra.Contains(k)).Select(Function(k) pieces(k)).ToList()
            Ensure("topelt: midagi ei lähe kaotsi, joonis " & round, pieces.All(Function(one) Enumerable.Range(0, 41).All(Function(k) left_.Any(Function(other) other.Covers(one.At(k / 40.0), 0.02)))))
        Next
        ' Pikk joon on üleni tükkidega kaetud: üks neist kihtidest on üle.
        drawn.Add(DraftCurve.Line(P(-10, 60), P(0, 60))) : drawn.Add(DraftCurve.Line(P(-10, 60), P(-10, 90))) : drawn.Add(DraftCurve.Line(P(100, 60), P(110, 60))) : drawn.Add(DraftCurve.Line(P(110, 60), P(110, 90)))
        found = DraftOverlap.Find(drawn)
        Ensure("topelt: kaetud koht leitud (" & String.Join(",", found.Extra) & ")", found.Extra.Count > 0)
        ' 250 mm lahtine joon ja selle peal ava 30 mm külg: pikast joonest läheks 220 mm kaotsi.
        Dim hole = Box(100, 0, 30, 20)
        hole.Add(DraftCurve.Line(P(0, 0), P(250, 0)))
        found = DraftOverlap.Find(hole)
        Ensure("topelt: pikka lahtist joont ei kustutata", found.Extra.Count = 0 AndAlso found.Doubtful.Count = 1)
        ' Väike ristkülik suure küljel: kumbagi ei tohi kustutada.
        Dim nested = Box(0, 0, 100, 60)
        nested.AddRange(Box(20, 60, 30, 20))
        found = DraftOverlap.Find(nested)
        Ensure("topelt: ühine külg jääb alles", found.Extra.Count = 0 AndAlso found.Doubtful.Count = 1)
        ' Osaline kattumine.
        Dim partly As New List(Of DraftCurve) From {DraftCurve.Line(P(0, 0), P(60, 0)), DraftCurve.Line(P(40, 0), P(100, 0)), DraftCurve.Line(P(100, 0), P(140, 0)), DraftCurve.Line(P(0, 5), P(60, 5)),
            DraftCurve.ArcBetween(P(0, 0), P(200, 0), P(0, 200), True), DraftCurve.Arc(P(0, 0), 200, Math.PI / 4, Math.PI / 2), DraftCurve.Arc(P(0, 0), 200, Math.PI, 0.5)}
        found = DraftOverlap.Find(partly)
        Ensure("topelt: osaline kattumine (" & String.Join(" ", found.Partly.Select(Function(one) one.First & "-" & one.Second)) & ")",
               found.Extra.Count = 0 AndAlso found.Partly.Count = 2 AndAlso found.Partly.Contains((0, 1)) AndAlso found.Partly.Contains((4, 5)))
        ' Kolm sama joont ja lühike: kõik üleliigsed korraga.
        Dim pile = Box(0, 0, 100, 60)
        pile.Add(DraftCurve.Line(P(0, 0), P(100, 0))) : pile.Add(DraftCurve.Line(P(100, 0), P(0, 0))) : pile.Add(DraftCurve.Line(P(20, 0), P(60, 0)))
        found = DraftOverlap.Find(pile)
        Ensure("topelt: hunnik", found.Extra.SequenceEqual({4, 5, 6}))
        ' Kiirus: 5000 joont.
        Dim many As New List(Of DraftCurve)
        For k = 0 To 4999
            many.Add(DraftCurve.Line(P((k Mod 100) * 10, (k \ 100) * 10), P((k Mod 100) * 10 + 8, (k \ 100) * 10)))
        Next
        Dim clock = Diagnostics.Stopwatch.StartNew()
        Ensure("topelt: suur joonis", DraftOverlap.Find(many).Extra.Count = 0)
        Ensure("topelt: 5000 joont alla 3 s (" & clock.ElapsedMilliseconds & " ms)", clock.ElapsedMilliseconds < 3000)
    End Sub

    Private Sub Doubles()
        TrimTouches()
        DoublesJudged()
        Dim drawn = Box(0, 0, 100, 60)
        Ensure("topelt: ristkülikul ei ole", DraftOverlap.Covered(drawn).Count = 0)
        drawn.Add(DraftCurve.Line(P(60, 0), P(20, 0)))
        drawn.Add(DraftCurve.Line(P(0, 60), P(100, 60)))
        drawn.Add(DraftCurve.Line(P(100, 20), P(100, 90)))
        drawn.Add(DraftCurve.Circle(P(50, 30), 10))
        drawn.Add(DraftCurve.ArcBetween(P(50, 30), P(60, 30), P(50, 40), True))
        drawn.Add(DraftCurve.Circle(P(50, 30), 10.1))
        Dim extra = DraftOverlap.Covered(drawn)
        Ensure("topelt: lühike joon, sama joon ja kaar ringi peal (" & String.Join(",", extra) & ")", extra.SequenceEqual({4, 5, 8}))
        Dim twice As New List(Of DraftCurve) From {DraftCurve.Line(P(0, 0), P(10, 0)), DraftCurve.Line(P(10, 0), P(0, 0)), DraftCurve.Line(P(0, 0), P(10, 0))}
        Ensure("topelt: kolmest samast jääb esimene", DraftOverlap.Covered(twice).SequenceEqual({1, 2}))
    End Sub
End Module
