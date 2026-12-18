Imports System.Globalization
Imports System.IO
Imports System.Text
Imports DxfSorter.Bending
Imports DxfSorter.StepImport

' STEP-i import (lehtmetall): ISO 10303-21 lugeja äärejuhtumid, sünteetilised B-rep kehad (L-, Z-profiil avaga, toll-ühikud, toru, prisma),
' paksuse, painete ja profiili tuvastus, lahtilaotus (k-tegur ja töökoja mahaarvamine), painde jooned, DXF. Kliendifaile ei kasutata.
Friend Module StepRegression
    Private folder As String

    Public Sub Run()
        folder = Path.Combine(Path.GetTempPath(), "Step-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(folder)
        Try
            ParserEdgeCases()
            LProfile()
            ZProfileWithHole()
            SlantedEdge()
            InchUnits()
            Failures()
            SolidView()
            Console.WriteLine("PASS: STEP-i 3D-vaade — pindade võrk (tasapind, silinder, ava) on suletud ja õige ruumalaga: Z-profiil avaga, nelikanttoru, kolmnurkne prisma ja kahe kehaga koost; tasasel plaadil 6 nelinurka täisservadega.")
            Console.WriteLine("PASS: STEP-i import — lugeja (kommentaarid, liitkirjed, '' ja \X2\ stringid, pesastatud loendid, $, *, mitmerealised kirjed, vigane kirje ei katkesta), L-profiil (t 3, r 2, 90°: ääred 45 + 65, lahtilaotus 105,03 × 80, painde joon 42,51), Z-profiil avaga (90° üles + 60° alla, ava ja painde jooned paigas), profiil = BendCalculator = üldine lahtilaotus, toll → mm, DXF BEND-kihiga; tõrked: kaks keha, mitte-leht, koonuspaine, suletud toru.")
        Finally
            Directory.Delete(folder, True)
        End Try
    End Sub

    Private Sub Expect(condition As Boolean, message As String)
        If Not condition Then Throw New Exception("STEP: " & message)
    End Sub

    Private Function Near(a As Double, b As Double, Optional tolerance As Double = 0.001) As Boolean
        Return Math.Abs(a - b) <= tolerance
    End Function

#Region "Sünteetilise STEP-i kirjutaja"
    ' Ristlõike kontuuri lõik XY-tasapinnas: sirge või kaar (keskpunkt C, raadius R, Ccw = vastupäeva).
    Private Class Seg
        Public P As V3
        Public Q As V3
        Public IsArc As Boolean
        Public C As V3
        Public R As Double
        Public Ccw As Boolean
    End Class

    Private Class Hole
        ' Kontuuri lõigu number (välispind) ja vastaspinna lõigu number, kaugus lõigu algusest, raadius, lehe paksus.
        Public Segment As Integer
        Public Opposite As Integer
        Public Along As Double
        Public Radius As Double
        Public Thickness As Double
    End Class

    ' AP203-stiilis B-rep: ristlõige (kontuurid: esimene väline vastupäeva, järgmised sisemised päripäeva) pressitakse piki Z-telge.
    Private Class StepWriter
        Private ReadOnly records As New List(Of String)
        Private ReadOnly solids As New List(Of Integer)
        ' Faili ühikuid millimeetri kohta (toll: 1/25,4).
        Public UnitsPerMm As Double = 1
        Public Inch As Boolean

        Private Function Add(body As String) As Integer
            records.Add(body)
            Return records.Count
        End Function

        Private Shared Function Num(value As Double) As String
            Dim text = value.ToString("0.0###############", CultureInfo.InvariantCulture)
            Return text
        End Function

        Private Function Pt(p As V3) As Integer
            Return Add($"CARTESIAN_POINT ( 'NONE', ( {Num(p.X * UnitsPerMm)}, {Num(p.Y * UnitsPerMm)}, {Num(p.Z * UnitsPerMm)} ) )")
        End Function

        Private Function Dir(d As V3) As Integer
            Return Add($"DIRECTION ( 'NONE', ( {Num(d.X)}, {Num(d.Y)}, {Num(d.Z)} ) )")
        End Function

        Private Function Axis(origin As V3, z As V3, x As V3) As Integer
            Return Add($"AXIS2_PLACEMENT_3D ( 'NONE', #{Pt(origin)}, #{Dir(z)}, #{Dir(x)} )")
        End Function

        Private Function Vertex(p As V3) As Integer
            Return Add($"VERTEX_POINT ( 'NONE', #{Pt(p)} )")
        End Function

        Private Function LineEdge(v1 As Integer, p1 As V3, v2 As Integer, p2 As V3) As Integer
            Dim vector = Add($"VECTOR ( 'NONE', #{Dir((p2 - p1).Unit())}, 1000.0 )")
            Dim line = Add($"LINE ( 'NONE', #{Pt(p1)}, #{vector} )")
            Return Add($"EDGE_CURVE ( 'NONE', #{v1}, #{v2}, #{line}, .T. )")
        End Function

        Private Function CircleEdge(v1 As Integer, v2 As Integer, centre As V3, z As V3, x As V3, radius As Double, sameSense As Boolean) As Integer
            Dim circle = Add($"CIRCLE ( 'NONE', #{Axis(centre, z, x)}, {Num(radius * UnitsPerMm)} )")
            Return Add($"EDGE_CURVE ( 'NONE', #{v1}, #{v2}, #{circle}, {If(sameSense, ".T.", ".F.")} )")
        End Function

        Private Function Oriented(edge As Integer, forward As Boolean) As Integer
            Return Add($"ORIENTED_EDGE ( 'NONE', *, *, #{edge}, {If(forward, ".T.", ".F.")} )")
        End Function

        Private Function Face(surface As Integer, sameSense As Boolean, loops As List(Of Integer())) As Integer
            Dim bounds As New List(Of String)
            For i = 0 To loops.Count - 1
                Dim edgeLoop = Add("EDGE_LOOP ( 'NONE', ( " & String.Join(", ", loops(i).Select(Function(e) "#" & e.ToString(CultureInfo.InvariantCulture))) & " ) )")
                bounds.Add("#" & Add($"{If(i = 0, "FACE_OUTER_BOUND", "FACE_BOUND")} ( 'NONE', #{edgeLoop}, .T. )").ToString(CultureInfo.InvariantCulture))
            Next
            Return Add($"ADVANCED_FACE ( 'NONE', ( {String.Join(", ", bounds)} ), #{surface}, {If(sameSense, ".T.", ".F.")} )")
        End Function

        Public Sub Extrude(contours As List(Of List(Of Seg)), width As Double, Optional hole As Hole = Nothing)
            Dim up As New V3(0, 0, 1), xAxis As New V3(1, 0, 0)
            Dim top = up * width
            Dim faces As New List(Of Integer)
            Dim bottomLoops As New List(Of Integer()), topLoops As New List(Of Integer())
            Dim extra As New Dictionary(Of Integer, Integer())
            If hole IsNot Nothing Then
                ' Ümar läbiv ava: kaks täisringi (üks tipp kummalgi) ja õmblusjoon; sein on nõgus silinder.
                Dim s = contours(0)(hole.Segment)
                Dim d = (s.Q - s.P).Unit(), n = d.Cross(up)
                Dim outerCentre = s.P + d * hole.Along + up * (width / 2), innerCentre = outerCentre - n * hole.Thickness
                Dim vo = Vertex(outerCentre + d * hole.Radius), vi = Vertex(innerCentre + d * hole.Radius)
                Dim circleOuter = CircleEdge(vo, vo, outerCentre, n, d, hole.Radius, True), circleInner = CircleEdge(vi, vi, innerCentre, n, d, hole.Radius, True)
                Dim seam = LineEdge(vo, outerCentre + d * hole.Radius, vi, innerCentre + d * hole.Radius)
                Dim wall = Add($"CYLINDRICAL_SURFACE ( 'NONE', #{Axis(outerCentre, n, d)}, {Num(hole.Radius * UnitsPerMm)} )")
                faces.Add(Face(wall, False, New List(Of Integer()) From {New Integer() {Oriented(circleOuter, True), Oriented(seam, True), Oriented(circleInner, False), Oriented(seam, False)}}))
                extra(hole.Segment) = New Integer() {Oriented(circleOuter, False)}
                extra(hole.Opposite) = New Integer() {Oriented(circleInner, True)}
            End If
            For c = 0 To contours.Count - 1
                Dim segs = contours(c)
                Dim count = segs.Count
                Dim v0(count - 1) As Integer, v1(count - 1) As Integer, vertical(count - 1) As Integer, low(count - 1) As Integer, high(count - 1) As Integer
                For i = 0 To count - 1
                    v0(i) = Vertex(segs(i).P) : v1(i) = Vertex(segs(i).P + top)
                    vertical(i) = LineEdge(v0(i), segs(i).P, v1(i), segs(i).P + top)
                Next
                For i = 0 To count - 1
                    Dim s = segs(i), j = (i + 1) Mod count
                    If s.IsArc Then
                        low(i) = CircleEdge(v0(i), v0(j), s.C, up, xAxis, s.R, s.Ccw)
                        high(i) = CircleEdge(v1(i), v1(j), s.C + top, up, xAxis, s.R, s.Ccw)
                    Else
                        low(i) = LineEdge(v0(i), s.P, v0(j), s.Q)
                        high(i) = LineEdge(v1(i), s.P + top, v1(j), s.Q + top)
                    End If
                Next
                For i = 0 To count - 1
                    Dim s = segs(i), j = (i + 1) Mod count
                    Dim surface As Integer, sameSense = True
                    If s.IsArc Then
                        surface = Add($"CYLINDRICAL_SURFACE ( 'NONE', #{Axis(s.C, up, xAxis)}, {Num(s.R * UnitsPerMm)} )")
                        sameSense = s.Ccw
                    Else
                        Dim d = (s.Q - s.P).Unit()
                        surface = Add($"PLANE ( 'NONE', #{Axis(s.P, d.Cross(up), d)} )")
                    End If
                    Dim loops As New List(Of Integer()) From {New Integer() {Oriented(low(i), True), Oriented(vertical(j), True), Oriented(high(i), False), Oriented(vertical(i), False)}}
                    If c = 0 AndAlso extra.ContainsKey(i) Then loops.Add(extra(i))
                    faces.Add(Face(surface, sameSense, loops))
                Next
                topLoops.Add(Enumerable.Range(0, count).Select(Function(i) Oriented(high(i), True)).ToArray())
                bottomLoops.Add(Enumerable.Range(0, count).Select(Function(i) Oriented(low(count - 1 - i), False)).ToArray())
            Next
            faces.Add(Face(Add($"PLANE ( 'NONE', #{Axis(contours(0)(0).P, up * -1, xAxis)} )"), True, bottomLoops))
            faces.Add(Face(Add($"PLANE ( 'NONE', #{Axis(contours(0)(0).P + top, up, xAxis)} )"), True, topLoops))
            Dim shell = Add("CLOSED_SHELL ( 'NONE', ( " & String.Join(", ", faces.Select(Function(f) "#" & f.ToString(CultureInfo.InvariantCulture))) & " ) )")
            solids.Add(Add($"MANIFOLD_SOLID_BREP ( 'synteetiline', #{shell} )"))
        End Sub

        Public Function Text() As String
            Dim sb As New StringBuilder
            sb.AppendLine("ISO-10303-21;").AppendLine("HEADER;").AppendLine("FILE_DESCRIPTION (( 'STEP AP203' ),").AppendLine("    '1' );")
            sb.AppendLine("FILE_NAME ('synteetiline.STEP', '2026-01-01T00:00:00', ( '' ), ( '' ), 'kontroll', 'kontroll', '' );")
            sb.AppendLine("FILE_SCHEMA (( 'CONFIG_CONTROL_DESIGN' ));").AppendLine("ENDSEC;").AppendLine().AppendLine("DATA;")
            For i = 0 To records.Count - 1
                sb.Append("#"c).Append(i + 1).Append(" = ").Append(records(i)).AppendLine(" ;")
            Next
            Dim id = records.Count
            Dim millimetre = id + 1, lengthUnit = millimetre
            sb.AppendLine($"#{millimetre} =( LENGTH_UNIT ( ) NAMED_UNIT ( * ) SI_UNIT ( .MILLI., .METRE. ) );")
            sb.AppendLine($"#{id + 2} =( NAMED_UNIT ( * ) PLANE_ANGLE_UNIT ( ) SI_UNIT ( $, .RADIAN. ) );")
            sb.AppendLine($"#{id + 3} =( NAMED_UNIT ( * ) SI_UNIT ( $, .STERADIAN. ) SOLID_ANGLE_UNIT ( ) );")
            If Inch Then
                lengthUnit = id + 7
                sb.AppendLine($"#{id + 5} = DIMENSIONAL_EXPONENTS ( 1.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0 );")
                sb.AppendLine($"#{id + 6} = LENGTH_MEASURE_WITH_UNIT ( LENGTH_MEASURE( 25.4 ), #{millimetre} );")
                sb.AppendLine($"#{lengthUnit} =( CONVERSION_BASED_UNIT ( 'INCH', #{id + 6} ) LENGTH_UNIT ( ) NAMED_UNIT ( #{id + 5} ) );")
            End If
            sb.AppendLine($"#{id + 8} = UNCERTAINTY_MEASURE_WITH_UNIT (LENGTH_MEASURE( 1.0E-005 ), #{lengthUnit}, 'distance_accuracy_value', 'NONE');")
            sb.AppendLine($"#{id + 9} =( GEOMETRIC_REPRESENTATION_CONTEXT ( 3 ) GLOBAL_UNCERTAINTY_ASSIGNED_CONTEXT ( ( #{id + 8} ) ) GLOBAL_UNIT_ASSIGNED_CONTEXT ( ( #{lengthUnit}, #{id + 2}, #{id + 3} ) ) REPRESENTATION_CONTEXT ( 'NONE', 'WORKSPACE' ) );")
            sb.AppendLine($"#{id + 10} = ADVANCED_BREP_SHAPE_REPRESENTATION ( 'synteetiline', ( {String.Join(", ", solids.Select(Function(s) "#" & s.ToString(CultureInfo.InvariantCulture)))} ), #{id + 9} ) ;")
            sb.AppendLine("ENDSEC;").AppendLine("END-ISO-10303-21;")
            Return sb.ToString()
        End Function
    End Class

    ' Painutatud lehe ristlõige: sirged osad flats (puutujast puutujani), paindenurgad turns (° sirgest; + = vasakule, − = paremale),
    ' siseraadius r, paksus t. Kontuur vastupäeva: parem pind edasi, otsaserv, vasak pind tagasi, algusserv.
    Private Function SheetSection(flats As Double(), turns As Double(), r As Double, t As Double) As List(Of Seg)
        Dim right As New List(Of Seg), left As New List(Of Seg)
        Dim p As New V3(0, 0, 0), heading = 0.0
        For i = 0 To flats.Length - 1
            Dim d = New V3(Math.Cos(heading), Math.Sin(heading), 0), normal = New V3(-Math.Sin(heading), Math.Cos(heading), 0)
            Dim q = p + d * flats(i)
            right.Add(New Seg With {.P = p, .Q = q})
            left.Add(New Seg With {.P = p + normal * t, .Q = q + normal * t})
            p = q
            If i = flats.Length - 1 Then Exit For
            Dim turn = turns(i) * Math.PI / 180
            Dim ccw = turn > 0
            Dim rightRadius = If(ccw, r + t, r), leftRadius = If(ccw, r, r + t)
            Dim centre = If(ccw, p + normal * (r + t), p - normal * r)
            heading += turn
            Dim normal2 = New V3(-Math.Sin(heading), Math.Cos(heading), 0)
            Dim p2 = If(ccw, centre - normal2 * (r + t), centre + normal2 * r)
            right.Add(New Seg With {.P = p, .Q = p2, .IsArc = True, .C = centre, .R = rightRadius, .Ccw = ccw})
            left.Add(New Seg With {.P = p + normal * t, .Q = p2 + normal2 * t, .IsArc = True, .C = centre, .R = leftRadius, .Ccw = ccw})
            p = p2
        Next
        Dim result As New List(Of Seg)(right)
        Dim lastRight = right(right.Count - 1), lastLeft = left(left.Count - 1)
        result.Add(New Seg With {.P = lastRight.Q, .Q = lastLeft.Q})
        For i = left.Count - 1 To 0 Step -1
            result.Add(New Seg With {.P = left(i).Q, .Q = left(i).P, .IsArc = left(i).IsArc, .C = left(i).C, .R = left(i).R, .Ccw = Not left(i).Ccw})
        Next
        result.Add(New Seg With {.P = left(0).P, .Q = right(0).P})
        Return result
    End Function

    Private Function SheetStep(flats As Double(), turns As Double(), r As Double, t As Double, width As Double, Optional holeFlange As Integer = -1, Optional holeAlong As Double = 0, Optional holeRadius As Double = 0, Optional inch As Boolean = False) As String
        Dim writer As New StepWriter With {.Inch = inch, .UnitsPerMm = If(inch, 1 / 25.4, 1.0)}
        Dim hole As Hole = Nothing
        ' Parema pinna äär j on lõik 2j; sama ääre vasak pind on lõik 2m − 2j (m = parema pinna lõikude arv).
        If holeFlange >= 0 Then hole = New Hole With {.Segment = 2 * holeFlange, .Opposite = 2 * (2 * flats.Length - 1) - 2 * holeFlange, .Along = holeAlong, .Radius = holeRadius, .Thickness = t}
        writer.Extrude(New List(Of List(Of Seg)) From {SheetSection(flats, turns, r, t)}, width, hole)
        Return writer.Text()
    End Function

    ' Ümarate nurkadega ruut (külg a, nurgaraadius r), keskpunkt nullis; vastupäeva või päripäeva.
    Private Function RoundedSquare(a As Double, r As Double, ccw As Boolean) As List(Of Seg)
        Dim h = a / 2
        Dim corners = {New V3(h - r, -h + r, 0), New V3(h - r, h - r, 0), New V3(-h + r, h - r, 0), New V3(-h + r, -h + r, 0)}
        Dim result As New List(Of Seg)
        For i = 0 To 3
            Dim a0 = (i - 1) * Math.PI / 2, a1 = i * Math.PI / 2
            Dim c = corners(i), nextC = corners((i + 1) Mod 4)
            Dim startP = c + New V3(Math.Cos(a0), Math.Sin(a0), 0) * r, endP = c + New V3(Math.Cos(a1), Math.Sin(a1), 0) * r
            result.Add(New Seg With {.P = startP, .Q = endP, .IsArc = True, .C = c, .R = r, .Ccw = True})
            result.Add(New Seg With {.P = endP, .Q = nextC + New V3(Math.Cos(a1), Math.Sin(a1), 0) * r})
        Next
        If ccw Then Return result
        Dim reversed As New List(Of Seg)
        For i = result.Count - 1 To 0 Step -1
            reversed.Add(New Seg With {.P = result(i).Q, .Q = result(i).P, .IsArc = result(i).IsArc, .C = result(i).C, .R = result(i).R, .Ccw = False})
        Next
        Return reversed
    End Function
#End Region

    Private Sub ParserEdgeCases()
        Dim text = "ISO-10303-21;" & vbLf & "HEADER; /* päis */" & vbLf & "FILE_DESCRIPTION(('a;b'),'1');" & vbLf & "FILE_NAME('O''Brien.stp','',(''),(''),'','','');FILE_SCHEMA(('CONFIG_CONTROL_DESIGN'));ENDSEC;" & vbLf &
            "DATA;" & vbLf &
            "#1=CARTESIAN_POINT('it''s; ok',(1.,-2.5E-1," & vbCrLf & "   3.E+2)); /* kommentaar ; #99=X(); */" & vbLf &
            "#2 = PRODUCT ( 'K\X2\00E400F5\X0\rv', $, *, .T., .UNSPECIFIED., ( ), ( ( 1, 2 ), ( #1, 'x' ) ), LENGTH_MEASURE ( 25.4 ) ) ;" & vbLf &
            "#3=(LENGTH_UNIT()NAMED_UNIT(*)SI_UNIT($,.METRE.));" & vbLf &
            "#4=BROKEN('lõpetamata',(1,2);" & vbLf &
            "#5=(GEOMETRIC_REPRESENTATION_CONTEXT(3)GLOBAL_UNIT_ASSIGNED_CONTEXT((#3))REPRESENTATION_CONTEXT('',''));" & vbLf &
            "#6=direction('',(0.,0.,1.));" & vbLf & "ENDSEC;" & vbLf & "END-ISO-10303-21;"
        Dim parsed = StepFile.Parse(text)
        Expect(parsed.Entities.Count = 5 AndAlso parsed.Problems.Count = 1 AndAlso parsed.Find(4) Is Nothing, $"lugeja: {parsed.Entities.Count} kirjet, {parsed.Problems.Count} viga")
        Expect(parsed.Header.Count = 3 AndAlso parsed.Header(0).Args(0).Items(0).Text = "a;b" AndAlso parsed.Header(1).Args(0).Text = "O'Brien.stp", "päise stringid")
        Dim point = parsed.Find(1)
        Expect(point.Name = "CARTESIAN_POINT" AndAlso point.Args(0).Text = "it's; ok" AndAlso point.Args(1).Items.Count = 3 AndAlso Near(point.Args(1).Items(1).Number, -0.25) AndAlso Near(point.Args(1).Items(2).Number, 300), "punkt, '' ja mitmerealine kirje")
        Dim product = parsed.Find(2).Args
        Expect(product(0).Text = "Käõrv" AndAlso product(1).Kind = StepKind.Null AndAlso product(2).Kind = StepKind.Derived AndAlso product(3).AsBool(False) AndAlso product(4).Text = "UNSPECIFIED", "\X2\, $, *, loendväärtused")
        Expect(product(5).Kind = StepKind.List AndAlso product(5).Items.Count = 0 AndAlso product(6).Items(1).Items(0).RefId = 1 AndAlso product(6).Items(0).Items(1).Number = 2 AndAlso product(7).Kind = StepKind.Typed AndAlso Near(product(7).AsNumber(), 25.4), "pesastatud loendid ja tüübitud väärtus")
        Expect(parsed.Find(3).IsComplex AndAlso parsed.Find(3).Part("SI_UNIT").Args(1).Text = "METRE" AndAlso Near(parsed.LengthScale(), 1000), "liitkirje ja meeter → mm")
        Expect(parsed.Find(6).Name = "DIRECTION", "väiketähtedega kirje nimi")
        Try
            StepFile.Parse("solid ascii")
            Expect(False, "mitte-STEP fail peab andma vea")
        Catch ex As StepFormatException
        End Try
    End Sub

    ' Painde joonte kaugused lahtilaotuse algusest pikisuunas (järjestatult); pikisuund on see, mille ulatus on total.
    Private Function BendPositions(pattern As FlatPattern, total As Double) As Double()
        Dim alongX = Near(pattern.Width, total, 0.01)
        Return pattern.BendLines.Select(Function(b) If(alongX, (b.X1 + b.X2) / 2 - pattern.MinX, (b.Y1 + b.Y2) / 2 - pattern.MinY)).OrderBy(Function(x) x).ToArray()
    End Function

    Private Function SameOrMirrored(actual As Double(), expected As Double(), total As Double, tolerance As Double) As Boolean
        If actual.Length <> expected.Length Then Return False
        Dim mirrored = expected.Select(Function(x) total - x).OrderBy(Function(x) x).ToArray()
        Dim direct = True, flipped = True
        For i = 0 To actual.Length - 1
            If Not Near(actual(i), expected(i), tolerance) Then direct = False
            If Not Near(actual(i), mirrored(i), tolerance) Then flipped = False
        Next
        Return direct OrElse flipped
    End Function

    Private Sub LProfile()
        ' L: sirged osad 40 ja 60, 90°, r 2, t 3, laius 80.
        Dim model = SheetMetalModel.FromStep(StepFile.Parse(SheetStep({40, 60}, {90}, 2, 3, 80)))
        Expect(Near(model.Thickness, 3) AndAlso model.Flanges.Count = 2 AndAlso model.Bends.Count = 1, $"L: t {model.Thickness}, {model.Flanges.Count} äärt, {model.Bends.Count} painet")
        Dim bend = model.Bends(0)
        Expect(Near(bend.Angle, 90) AndAlso Near(bend.InnerRadius, 2) AndAlso Near(bend.Length, 80) AndAlso Not bend.IsRolled AndAlso bend.FlangeA IsNot Nothing AndAlso bend.FlangeB IsNot Nothing, $"L paine: {bend.Angle}° r{bend.InnerRadius} pikkus {bend.Length}")
        Dim reason As String = Nothing
        Dim profile = Unfolder.TryProfile(model, reason)
        Expect(profile IsNot Nothing, "L profiil: " & reason)
        Dim lengths = profile.Flanges.Select(Function(f) f.Length).OrderBy(Function(x) x).ToArray()
        Expect(lengths.Length = 2 AndAlso Near(lengths(0), 45) AndAlso Near(lengths(1), 65) AndAlso Near(profile.Width, 80) AndAlso Near(profile.Flanges(0).BendAngle, 90) AndAlso profile.Flanges(0).Up AndAlso profile.IsConstantSection AndAlso Near(profile.InnerRadii(0), 2), $"L profiil: {String.Join(" + ", lengths)}, laius {profile.Width}")
        ' Üldine lahtilaotus k-teguriga 0,4: BA = π/2·(2 + 1,2) = 5,0265; 40 + 60 + BA = 105,0265; painde joon 40 + BA/2.
        Dim allowance = Math.PI / 2 * 3.2
        Dim pattern = Unfolder.Unfold(model, Unfolder.KFactorAllowance(3, 0.4))
        Dim total = 100 + allowance
        Expect(pattern.IsMerged AndAlso pattern.Contours.Count = 1 AndAlso pattern.Holes.Count = 0 AndAlso pattern.Contours(0).Vertices.Count = 4, $"L kontuur: liidetud {pattern.IsMerged}, {pattern.Contours.Count} kontuuri, {pattern.Contours(0).Vertices.Count} tippu")
        Expect((Near(pattern.Width, total) AndAlso Near(pattern.Height, 80)) OrElse (Near(pattern.Height, total) AndAlso Near(pattern.Width, 80)), $"L lahtilaotus {pattern.Width} × {pattern.Height}")
        Expect(Near(Math.Abs(pattern.Contours(0).SignedArea()), total * 80, 0.01), "L pindala")
        Expect(pattern.BendLines.Count = 1 AndAlso Near(pattern.BendLines(0).Length, 80) AndAlso Near(pattern.BendLines(0).Angle, 90) AndAlso Near(pattern.BendLines(0).Radius, 2) AndAlso Near(pattern.BendLines(0).Allowance, allowance), "L painde joon")
        Expect(SameOrMirrored(BendPositions(pattern, total), {40 + allowance / 2}, total, 0.001), "L painde joone asukoht")
        ' Töökoja mahaarvamine: profiil → BendCalculator (DC01 3 mm V16: 4,85) ja sama mahaarvamine üldises lahtilaotuses annavad sama pikkuse.
        Dim data = BystronicData.LoadEmbedded()
        Dim setup As New BendSetup With {.Material = data.Material("DC01"), .Thickness = 3, .Die = New DieTool With {.Name = "V16", .OpeningWidth = 16, .OpeningRadius = 2}, .Punch = New PunchTool With {.Name = "P r1", .Radius = 1}}
        Dim calculated = BendCalculator.Calculate(profile.Flanges, DimensionMode.Outer, setup)
        Expect(Near(calculated.Value.Deduction, 4.85) AndAlso Near(calculated.FlatLength, 110 - 4.85), $"BendCalculator profiilist: {calculated.FlatLength}")
        Dim shop = Unfolder.Unfold(model, Unfolder.DeductionAllowance(3, Function(angle, radius) calculated.Value.Deduction))
        Expect(Near(Math.Max(shop.Width, shop.Height), calculated.FlatLength) AndAlso SameOrMirrored(BendPositions(shop, calculated.FlatLength), {45 - 4.85 / 2}, calculated.FlatLength, 0.001), $"L mahaarvamisega: {shop.Width} × {shop.Height}")
        ' Sama ühe kutsega (StepBending): lahtilaotus tabeli mahaarvamisega + pingi kontroll iga painde kohta.
        Dim shopResult = StepBending.ShopPattern(model, setup)
        Expect(Near(Math.Max(shopResult.Pattern.Width, shopResult.Pattern.Height), 110 - 4.85) AndAlso shopResult.Bends.Count = 1 AndAlso Near(shopResult.Bends(0).Deduction, 4.85) AndAlso Near(shopResult.Bends(0).Length, 80) AndAlso shopResult.CanBend AndAlso shopResult.Problems.Count = 0 AndAlso shopResult.MaxTons > 0 AndAlso shopResult.MaxTons < 10 AndAlso Near(shopResult.FlatLength, 110 - 4.85) AndAlso Near(shopResult.AlongLength, 80), $"StepBending L: {shopResult.Pattern.Width} × {shopResult.Pattern.Height}, {shopResult.MaxTons} t")
        Dim confirmations As New VerifiedBends
        confirmations.Records.Add(New VerifiedRecord With {.Material = "DC01", .Thickness = 3, .DieWidth = 16, .DieRadius = 2,
            .PunchRadius = 1, .DieName = "V16", .PunchName = "P r1", .Mode = DimensionMode.Outer,
            .Segments = {1000.0, 1000.0}, .FlatLength = 1996})
        confirmations.Records.Add(New VerifiedRecord With {.Material = "DC01", .Thickness = 3, .DieWidth = 16, .DieRadius = 2,
            .PunchRadius = 1, .DieName = "V16", .PunchName = "P r1", .Mode = DimensionMode.Outer,
            .Segments = {40.0, 60.0}, .FlatLength = 94})
        Dim probed = StepBending.ProbeBend(setup, 90, confirmations)
        Expect(probed.Bends(0).Source = BendSource.VerifiedRecords AndAlso Near(probed.Bends(0).Deduction, 5),
            "STEP-i prooviserva sünteetiline mõõt ei tohi rakendada võõra detaili kinnitust.")
        Expect(StepBending.MatchesThickness(model, 3.004) AndAlso Not StepBending.MatchesThickness(model, 2), "STEP-i paksuse võrdlus")
        Try
            Dim incorrect As New BendSetup With {.Material = setup.Material, .Thickness = 2, .Die = setup.Die, .Punch = setup.Punch}
            StepBending.ShopPattern(model, incorrect)
            Throw New Exception("STEP-i erineva paksusega tööriistaarvutus lubati.")
        Catch ex As ArgumentException When ex.ParamName = "setup"
        End Try
        ' Sama detail 5 m pikkusena ei mahu pinki (4100 mm): punane.
        Dim longResult = StepBending.ShopPattern(SheetMetalModel.FromStep(StepFile.Parse(SheetStep({40, 60}, {90}, 2, 3, 5000))), setup)
        Expect(Not longResult.CanBend AndAlso longResult.Problems.Count > 0 AndAlso longResult.Problems(0).StartsWith("Paine 1:"), "StepBending: 5 m paine peab olema keelatud: " & String.Join(" | ", longResult.Problems))
        Expect(Near(Unfolder.BumpAllowance(90, 882, 8, 10, 0.886), 10 * (2 * 890 * Math.Tan(Math.PI / 40) - 0.886)), "valtsimise sammud")
        ' DXF: kontuur kihil 0, painde joon kihil BEND; olemasolevat faili üle ei kirjutata.
        Dim target = StepFlatExport.Export(pattern, folder, "L-profiil")
        Dim document = netDxf.DxfDocument.Load(target)
        Expect(document.Entities.Polylines2D.Count() = 1 AndAlso document.Entities.Polylines2D.First().IsClosed AndAlso document.Entities.Polylines2D.First().Layer.Name = "0" AndAlso document.Entities.Lines.Count() = 1 AndAlso document.Entities.Lines.First().Layer.Name = StepFlatExport.BendLayer, "DXF-i sisu")
        Try
            StepFlatExport.Export(pattern, folder, "L-profiil")
            Expect(False, "DXF-i ülekirjutamine peab andma vea")
        Catch ex As IOException
        End Try
    End Sub

    ' Sünteetiline avaga Z-profiil faili (Windowsi akna suitsutesti sisend; kliendifaile ei kasutata).
    Public Sub WriteSample(fileName As String)
        File.WriteAllText(fileName, SheetStep({30, 50, 40}, {90, -60}, 2, 2, 60, 1, 25, 4))
    End Sub

    ' Kaldservaga tasane plaat (trapets 120/90 × 60, t 3): painedeta detail = üldise lahtilaotuse näide.
    Private Function SlantedPlate() As String
        Dim corners = {New V3(0, 0, 0), New V3(120, 0, 0), New V3(90, 60, 0), New V3(0, 60, 0)}
        Dim contour As New List(Of Seg)
        For i = 0 To 3
            contour.Add(New Seg With {.P = corners(i), .Q = corners((i + 1) Mod 4)})
        Next
        Dim writer As New StepWriter
        writer.Extrude(New List(Of List(Of Seg)) From {contour}, 3)
        Return writer.Text()
    End Function

    Public Sub WritePlateSample(fileName As String)
        File.WriteAllText(fileName, SlantedPlate())
        ' Samasse kausta kaks faili, mida lahti laotada ei saa: aken peab näitama mudelit 3D-s (koost ja kinnine toru).
        Dim two As New StepWriter
        two.Extrude(New List(Of List(Of Seg)) From {SheetSection({40, 60}, {90}, 2, 3)}, 80)
        two.Extrude(New List(Of List(Of Seg)) From {SheetSection({20, 20}, {90}, 2, 3)}, 30)
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(fileName)), Path.GetFileNameWithoutExtension(fileName) & "-koost.step"), two.Text())
        Dim tube As New StepWriter
        tube.Extrude(New List(Of List(Of Seg)) From {RoundedSquare(40, 4, True), RoundedSquare(36, 2, False)}, 50)
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(fileName)), Path.GetFileNameWithoutExtension(fileName) & "-toru.step"), tube.Text())
    End Sub

    Private Sub SlantedEdge()
        Dim model = SheetMetalModel.FromStep(StepFile.Parse(SlantedPlate()))
        Dim pattern = Unfolder.Unfold(model, Unfolder.KFactorAllowance(3, 0.4))
        Expect(Near(model.Thickness, 3) AndAlso model.Bends.Count = 0 AndAlso pattern.Contours.Count = 1 AndAlso pattern.Contours(0).Vertices.Count = 4, $"Kaldservaga plaat: t {model.Thickness}, {pattern.Contours.Count} kontuuri")
        Expect(Near(Math.Max(pattern.Width, pattern.Height), 120, 0.01) AndAlso Near(Math.Min(pattern.Width, pattern.Height), 60, 0.01) AndAlso Near(Math.Abs(pattern.Contours(0).SignedArea()), 6300, 0.05), $"Kaldservaga plaat: {pattern.Width} × {pattern.Height}, pindala {pattern.Contours(0).SignedArea()}")
        ViewMatchesDxf(pattern, "kaldserv")
    End Sub

    ' Lahtilaotuse vaade ja DXF kasutavad sama FlatPattern-it: DXF-i kontuuride, avade ja painde joonte arv ning piirdekast peavad klappima.
    Private Sub ViewMatchesDxf(pattern As FlatPattern, label As String)
        Dim target = StepFlatExport.Export(pattern, folder, "vaade-" & label)
        Dim document = netDxf.DxfDocument.Load(target)
        Dim minX = Double.MaxValue, minY = Double.MaxValue, maxX = Double.MinValue, maxY = Double.MinValue
        For Each polyline In document.Entities.Polylines2D
            ' Kaartega polüjoone ulatus võetakse tükeldatud punktidest, nagu vaade seda joonistab.
            For Each vertex In polyline.PolygonalVertexes(64)
                minX = Math.Min(minX, vertex.X) : maxX = Math.Max(maxX, vertex.X) : minY = Math.Min(minY, vertex.Y) : maxY = Math.Max(maxY, vertex.Y)
            Next
        Next
        Dim closed = document.Entities.Polylines2D.Count() + document.Entities.Circles.Count()
        Expect(closed = pattern.Contours.Count + pattern.Holes.Count AndAlso document.Entities.Lines.Count() = pattern.MarkingLines.Count, $"{label}: DXF-is {closed} kontuuri ja {document.Entities.Lines.Count()} painde joont, vaates {pattern.Contours.Count + pattern.Holes.Count} ja {pattern.MarkingLines.Count}")
        Expect(Near(maxX - minX, pattern.Width, 0.05) AndAlso Near(maxY - minY, pattern.Height, 0.05) AndAlso Near(minX, 0, 0.05) AndAlso Near(minY, 0, 0.05), $"{label}: DXF-i ulatus {maxX - minX} × {maxY - minY}, vaates {pattern.Width} × {pattern.Height}")
        Expect(document.Entities.Lines.All(Function(l) l.Layer.Name = StepFlatExport.BendLayer), label & ": painde jooned kihil BEND")
    End Sub

    Private Sub ZProfileWithHole()
        ' Z: sirged osad 30, 50, 40; painded 90° vasakule ja 60° paremale; r 2, t 2, laius 60; ava Ø8 keskmise ääre keskel.
        Dim model = SheetMetalModel.FromStep(StepFile.Parse(SheetStep({30, 50, 40}, {90, -60}, 2, 2, 60, 1, 25, 4)))
        Expect(Near(model.Thickness, 2) AndAlso model.Flanges.Count = 3 AndAlso model.Bends.Count = 2, $"Z: t {model.Thickness}, {model.Flanges.Count} äärt, {model.Bends.Count} painet")
        Dim angles = model.Bends.Select(Function(b) b.Angle).OrderBy(Function(x) x).ToArray()
        Expect(Near(angles(0), 60) AndAlso Near(angles(1), 90) AndAlso model.Bends.All(Function(b) Near(b.InnerRadius, 2)) AndAlso model.Bends(0).Up <> model.Bends(1).Up, $"Z painded: {angles(0)}° ja {angles(1)}°")
        Dim reason As String = Nothing
        Dim profile = Unfolder.TryProfile(model, reason)
        Expect(profile IsNot Nothing AndAlso profile.Flanges.Count = 3, "Z profiil: " & reason)
        ' Välismõõdud teravnurgani: 30 + 4; 50 + 4 + 4·tan 30°; 40 + 4·tan 30°. Rida võib alata kummastki otsast.
        Dim setback = 4 * Math.Tan(Math.PI / 6)
        Dim expected = {34.0, 54 + setback, 40 + setback}
        Dim got = profile.Flanges.Select(Function(f) f.Length).ToArray()
        Dim forward = Near(got(0), expected(0)) AndAlso Near(got(1), expected(1)) AndAlso Near(got(2), expected(2)) AndAlso Near(profile.Flanges(0).BendAngle, 90) AndAlso Near(profile.Flanges(1).BendAngle, 60)
        Dim backward = Near(got(0), expected(2)) AndAlso Near(got(1), expected(1)) AndAlso Near(got(2), expected(0)) AndAlso Near(profile.Flanges(0).BendAngle, 60) AndAlso Near(profile.Flanges(1).BendAngle, 90)
        Expect((forward OrElse backward) AndAlso profile.Flanges(0).Up <> profile.Flanges(1).Up AndAlso Near(profile.Width, 60) AndAlso Not profile.IsConstantSection, $"Z profiil: {String.Join(" + ", got)}")
        ' Lahtilaotus k = 0,5: BA1 = π/2·3, BA2 = π/3·3; kokku 120 + BA1 + BA2; ava keskpunkt 30 + BA1 + 25 otsast, laiuse keskel.
        Dim ba1 = Math.PI / 2 * 3, ba2 = Math.PI / 3 * 3
        Dim total = 120 + ba1 + ba2
        Dim pattern = Unfolder.Unfold(model, Unfolder.KFactorAllowance(2, 0.5))
        ViewMatchesDxf(pattern, "Z-avaga")
        Expect(pattern.IsMerged AndAlso pattern.Contours.Count = 1 AndAlso pattern.Holes.Count = 1, $"Z kontuur: liidetud {pattern.IsMerged}, {pattern.Holes.Count} ava")
        Dim alongX = Near(pattern.Width, total)
        Expect((alongX AndAlso Near(pattern.Height, 60)) OrElse (Near(pattern.Height, total) AndAlso Near(pattern.Width, 60)), $"Z lahtilaotus {pattern.Width} × {pattern.Height}")
        Expect(SameOrMirrored(BendPositions(pattern, total), {30 + ba1 / 2, 30 + ba1 + 50 + ba2 / 2}, total, 0.001), "Z painde joonte asukohad")
        Expect(pattern.BendLines.Count = 2 AndAlso pattern.BendLines.All(Function(b) Near(b.Length, 60)) AndAlso pattern.BendLines(0).Up <> pattern.BendLines(1).Up, "Z painde jooned")
        Dim hole = pattern.Holes(0).Vertices
        Expect(hole.Count = 2 AndAlso Near(Math.Abs(hole(0).Bulge), 1) AndAlso Near(Math.Abs(hole(1).Bulge), 1), "ava on täisring kahe kaarega")
        Dim cx = (hole(0).X + hole(1).X) / 2 - pattern.MinX, cy = (hole(0).Y + hole(1).Y) / 2 - pattern.MinY
        Dim diameter = Math.Sqrt((hole(0).X - hole(1).X) ^ 2 + (hole(0).Y - hole(1).Y) ^ 2)
        Dim along = If(alongX, cx, cy), across = If(alongX, cy, cx)
        Expect(Near(diameter, 8) AndAlso Near(across, 30) AndAlso (Near(along, 30 + ba1 + 25) OrElse Near(along, total - (30 + ba1 + 25))), $"ava Ø{diameter} kohal {along}; {across}")
        Expect(Near(Math.Abs(pattern.Contours(0).SignedArea()) - Math.Abs(pattern.Holes(0).SignedArea()), total * 60 - Math.PI * 16, 0.3), "Z pindala")
        Dim target = StepFlatExport.Export(pattern, folder, "Z-profiil")
        Dim document = netDxf.DxfDocument.Load(target)
        Expect(document.Entities.Circles.Count() = 1 AndAlso Near(document.Entities.Circles.First().Radius, 4) AndAlso document.Entities.Lines.Count() = 2 AndAlso document.Entities.Lines.All(Function(l) l.Layer.Name = "BEND"), "Z DXF: ava CIRCLE-ina ja kaks painde joont")
        ' Paljud CAD-id kirjutavad kõik kontuurid FACE_BOUND-ina ja ava võib olla esimene: väliskontuur on siis suurim, mitte esimene.
        Dim allBounds = System.Text.RegularExpressions.Regex.Replace(SheetStep({30, 50, 40}, {90, -60}, 2, 2, 60, 1, 25, 4).Replace("FACE_OUTER_BOUND", "FACE_BOUND"),
            "ADVANCED_FACE \( 'NONE', \( (#\d+), (#\d+) \)", "ADVANCED_FACE ( 'NONE', ( $2, $1 )")
        Expect(Not allBounds.Contains("FACE_OUTER_BOUND") AndAlso allBounds <> SheetStep({30, 50, 40}, {90, -60}, 2, 2, 60, 1, 25, 4).Replace("FACE_OUTER_BOUND", "FACE_BOUND"), "FACE_BOUND näidis: ava kontuur esimeseks")
        Dim boundModel = SheetMetalModel.FromStep(StepFile.Parse(allBounds))
        Dim boundProfile = Unfolder.TryProfile(boundModel, reason)
        Dim boundLengths = If(boundProfile Is Nothing, Array.Empty(Of Double)(), boundProfile.Flanges.Select(Function(f) f.Length).ToArray())
        Expect(boundLengths.Length = 3 AndAlso Enumerable.Range(0, 3).All(Function(i) Near(boundLengths(i), got(i))), $"FACE_BOUND profiil: {String.Join(" + ", boundLengths)} (oodatud {String.Join(" + ", got)})")
        Dim boundPattern = Unfolder.Unfold(boundModel, Unfolder.KFactorAllowance(2, 0.5))
        Expect(boundPattern.IsMerged AndAlso boundPattern.Contours.Count = 1 AndAlso boundPattern.Holes.Count = 1 AndAlso Near(boundPattern.Width, pattern.Width) AndAlso Near(boundPattern.Height, pattern.Height),
            $"FACE_BOUND lahtilaotus: liidetud {boundPattern.IsMerged}, {boundPattern.Holes.Count} ava, {boundPattern.Width} × {boundPattern.Height}")
        ' Suure raadiusega kaar on valtsitud osa: profiilirežiim keeldub, üldine lahtilaotus märgib joone.
        Dim rolled = SheetMetalModel.FromStep(StepFile.Parse(SheetStep({50, 50}, {45}, 100, 3, 40)))
        Expect(rolled.Bends.Count = 1 AndAlso rolled.Bends(0).IsRolled AndAlso rolled.HasRolledBends AndAlso Near(rolled.Bends(0).InnerRadius, 100) AndAlso Near(rolled.Bends(0).Angle, 45), "valtsitud osa tuvastus")
        Expect(Unfolder.TryProfile(rolled, reason) Is Nothing AndAlso reason.Contains("valtsitud"), "valtsitud osa ei ole profiil")
        ' Sammudena: 45° r100 t3 viie sammuga → 6 äärt, 5 painet à 9°; vahekülg 2·103·tan(4,5°); otsmised 50 + 103·tan(4,5°).
        Dim stepped = Unfolder.TryProfile(rolled, reason, Function(angle, radius) 5)
        Dim side = 2 * 103 * Math.Tan(4.5 * Math.PI / 180)
        Expect(stepped IsNot Nothing AndAlso stepped.Flanges.Count = 6 AndAlso stepped.RolledBends = 1 AndAlso stepped.Flanges.Take(5).All(Function(f) Near(f.BendAngle, 9)) AndAlso Near(stepped.Flanges(0).Length, 50 + side / 2) AndAlso Near(stepped.Flanges(5).Length, 50 + side / 2) AndAlso Near(stepped.Flanges(2).Length, side), "valtsitud osa sammudena: " & reason)
        ' Mahaarvamisega 0 võrdub pinnalaotus sirgete osade + BumpAllowance-iga.
        Expect(Near(stepped.Flanges.Sum(Function(f) f.Length), 100 + Unfolder.BumpAllowance(45, 100, 3, 5, 0)), "valtsimise sammude summa")
        Expect(StepBending.DefaultRolledSteps(45, 100, 3) = 6 AndAlso StepBending.DefaultRolledSteps(90, 450, 8) >= 20 AndAlso StepBending.DefaultRolledSteps(10, 30, 5) = 2, "valtsimise sammude vaikimisi arv: " & StepBending.DefaultRolledSteps(45, 100, 3).ToString() & ", " & StepBending.DefaultRolledSteps(90, 450, 8).ToString())
        ' Üldine lahtilaotus samade sammudega annab sama pikkuse kui profiil + BendCalculator (DC01 3 mm).
        Dim rolledData = BystronicData.LoadEmbedded()
        Dim rolledSetup As New BendSetup With {.Material = rolledData.Material("DC01"), .Thickness = 3, .Die = New DieTool With {.Name = "V16", .OpeningWidth = 16, .OpeningRadius = 2}, .Punch = New PunchTool With {.Name = "P r1", .Radius = 1}}
        Dim steppedFlat = BendCalculator.Calculate(stepped.Flanges, DimensionMode.Outer, rolledSetup).FlatLength
        Dim steppedShop = StepBending.ShopPattern(rolled, rolledSetup, Nothing, Function(angle, radius) 5)
        Expect(Near(steppedShop.FlatLength, steppedFlat, 0.01) AndAlso steppedShop.Bends.Count = 1 AndAlso steppedShop.Bends(0).Steps = 5 AndAlso Not Double.IsNaN(steppedShop.Bends(0).Deduction), $"valtsitud osa: profiil {steppedFlat} vs üldine {steppedShop.FlatLength}")
        Dim manySteps = StepBending.ShopPattern(rolled, rolledSetup, Nothing, Function(angle, radius) 31)
        Dim engravings = manySteps.Pattern.MarkingLines
        Expect(manySteps.Pattern.BendLines.Count = 1 AndAlso engravings.Count = 31 AndAlso
            engravings.Select(Function(line) line.StepNumber).SequenceEqual(Enumerable.Range(1, 31)) AndAlso
            engravings.All(Function(line) Near(line.Length, 40) AndAlso Near(line.Angle, 45 / 31)), "31 graveerimissammu")
        Dim pitch = manySteps.Pattern.BendLines(0).Allowance / 31
        Dim reference = Unfolder.TryProfile(rolled, reason, Function(angle, radius) 31)
        Expect(reference.BendReferences.Count = 31 AndAlso reference.BendReferences.All(
            Function(item) engravings.Any(Function(mark) mark.BendIndex = item.BendIndex AndAlso mark.SourceStepNumber = item.SourceStep)),
            "Valtsimise samm näitab sama painet kontuuris ja profiilis")
        Expect(Near(manySteps.Bends(0).StepPitch, pitch) AndAlso manySteps.Bends(0).MinimumStepPitch > pitch AndAlso
            Not manySteps.MachineCheckComplete AndAlso manySteps.Notes.Any(Function(note) note.Contains("toetuspiir")), "Tihe sammude vahe märgitakse osaliseks kontrolliks")
        For index = 1 To engravings.Count - 1
            Dim distance = Math.Sqrt((engravings(index).X1 - engravings(index - 1).X1) ^ 2 +
                                     (engravings(index).Y1 - engravings(index - 1).Y1) ^ 2)
            Expect(Near(distance, pitch), "Graveerimissammude vahe")
        Next
        ViewMatchesDxf(manySteps.Pattern, "valtsitud-sammud")
        Dim withoutMarking = netDxf.DxfDocument.Load(StepFlatExport.Export(manySteps.Pattern, folder, "ainult-kontuur", includeMarkings:=False))
        Expect(withoutMarking.Entities.Lines.Count() = 0 AndAlso withoutMarking.Entities.Polylines2D.Count() = 1, "DXF ilma graveerimisjoonteta")
        Dim shallow = SheetMetalModel.FromStep(StepFile.Parse(SheetStep({50, 50}, {7.5}, 100, 3, 40)))
        Dim shallowProfile = Unfolder.TryProfile(shallow, reason, Function(angle, radius) 40)
        Dim shallowShop = StepBending.ShopPattern(shallow, rolledSetup, Nothing, Function(angle, radius) 40)
        Expect(shallowProfile IsNot Nothing AndAlso shallowProfile.Flanges.Count = 8 AndAlso shallowShop.Bends.Single().Steps = 7 AndAlso
            Near(shallowShop.FlatLength, BendCalculator.Calculate(shallowProfile.Flanges, DimensionMode.Outer, rolledSetup).FlatLength, 0.02),
            "STEP-i väikese nurga sammud piiratakse nii profiilis kui lahtilaotusel.")
        Dim almostFlat = SheetMetalModel.FromStep(StepFile.Parse(SheetStep({50, 50}, {1.5}, 100, 3, 40)))
        Dim almostShop = StepBending.ShopPattern(almostFlat, rolledSetup, Nothing, Function(angle, radius) 5)
        Expect(Unfolder.TryProfile(almostFlat, reason, Function(angle, radius) 5) Is Nothing AndAlso
            reason.Contains("alla 2°") AndAlso Not almostShop.MachineCheckComplete AndAlso almostShop.Bends.Single().Steps = 1,
            "STEP-i alla 2° valtsitud osa laotatakse pingi kinnituseta.")
        Dim rolledPattern = Unfolder.Unfold(rolled, Unfolder.KFactorAllowance(3, 0.5))
        Expect(rolledPattern.BendLines.Count = 1 AndAlso rolledPattern.BendLines(0).IsRolled AndAlso Near(Math.Max(rolledPattern.Width, rolledPattern.Height), 100 + Math.PI / 4 * 101.5), "valtsitud osa lahtilaotus")
        ViewMatchesDxf(rolledPattern, "valtsitud")
    End Sub

    Private Sub InchUnits()
        ' Sama L tollides: mõõdud tulevad millimeetrites.
        Dim source = StepFile.Parse(SheetStep({40, 60}, {90}, 2, 3, 80, inch:=True))
        Expect(Near(source.LengthScale(), 25.4), "tolli tegur " & source.LengthScale())
        Dim model = SheetMetalModel.FromStep(source)
        Expect(Near(model.Thickness, 3, 0.0001) AndAlso model.Bends.Count = 1 AndAlso Near(model.Bends(0).InnerRadius, 2, 0.0001) AndAlso Near(model.Bends(0).Length, 80, 0.0001), $"toll: t {model.Thickness}")
    End Sub

    Private Sub ExpectFailure(text As String, reason As SheetMetalFailure, label As String, Optional unfold As Boolean = False)
        Try
            Dim model = SheetMetalModel.FromStep(StepFile.Parse(text))
            If unfold Then Unfolder.Unfold(model, Unfolder.KFactorAllowance(model.Thickness, 0.4))
        Catch ex As SheetMetalException
            Expect(ex.Reason = reason AndAlso ex.Message.Length > 20, $"{label}: oodati {reason}, sai {ex.Reason} ({ex.Message})")
            Return
        End Try
        Expect(False, label & ": oodati tõrget " & reason.ToString())
    End Sub

    ' Võrgu ruumala (divergentsiteoreem): õige ainult siis, kui kõik pinnad on kaetud ja normaalid väljapoole.
    Private Function MeshVolume(view As StepSolidView) As Double
        Dim mesh = view.ToMesh()
        Dim total = 0.0
        For Each tri In mesh.Triangles
            Dim a = mesh.Vertices(tri(0)), b = mesh.Vertices(tri(1)), c = mesh.Vertices(tri(2))
            total += a(0) * (b(1) * c(2) - b(2) * c(1)) - a(1) * (b(0) * c(2) - b(2) * c(0)) + a(2) * (b(0) * c(1) - b(1) * c(0))
        Next
        Return total / 6
    End Function

    Private Sub ExpectVolume(view As StepSolidView, expected As Double, label As String)
        Dim volume = MeshVolume(view)
        Expect(view.SkippedFaces = 0 AndAlso view.ApproximateFaces = 0, $"3D {label}: vahele jäi {view.SkippedFaces}, lihtsustatud {view.ApproximateFaces} pinda")
        Expect(Math.Abs(volume - expected) <= expected * 0.005, $"3D {label}: ruumala {volume:0.0}, oodati {expected:0.0}")
        ' Vaate teljestik on pööre (Y üles): nelinurkade arv ja servad jäävad samaks.
        Dim shown = view.ViewQuads()
        Expect(shown.Count = view.Quads.Count AndAlso shown.Count > 0, $"3D {label}: vaate nelinurgad")
    End Sub

    Private Sub SolidView()
        ' Z-profiil avaga: tasapinnad, painde silindrid (osaline kaar) ja ava silinder (täisring).
        Dim t = 3.0, r = 2.0, width = 80.0
        Dim zView = StepMesh.FromStep(StepFile.Parse(SheetStep({40, 60, 30}, {90, -60}, r, t, width, holeFlange:=1, holeAlong:=30, holeRadius:=5)))
        Dim middle = (r + t / 2) * (90 + 60) * Math.PI / 180
        ExpectVolume(zView, t * (40 + 60 + 30 + middle) * width - Math.PI * 25 * t, "Z-profiil avaga")
        Expect(zView.Solids = 1 AndAlso Near(zView.SizeZ, width, 0.01), $"3D Z-profiil: gabariit Z {zView.SizeZ}")
        ' Suletud nelikanttoru: lahti laotada ei saa, aga pilt peab tulema.
        Dim tube As New StepWriter
        tube.Extrude(New List(Of List(Of Seg)) From {RoundedSquare(40, 4, True), RoundedSquare(36, 2, False)}, 50)
        Dim rounded = Function(side As Double, radius As Double) side * side - (4 - Math.PI) * radius * radius
        ExpectVolume(StepMesh.FromStep(StepFile.Parse(tube.Text())), (rounded(40, 4) - rounded(36, 2)) * 50, "toru")
        ' Mitte-leht (prisma) ja kahe kehaga koost.
        Dim prism As New StepWriter
        Dim a As New V3(0, 0, 0), b As New V3(20, 0, 0), c As New V3(10, 17.3205, 0)
        prism.Extrude(New List(Of List(Of Seg)) From {New List(Of Seg) From {New Seg With {.P = a, .Q = b}, New Seg With {.P = b, .Q = c}, New Seg With {.P = c, .Q = a}}}, 100)
        ExpectVolume(StepMesh.FromStep(StepFile.Parse(prism.Text())), 0.5 * 20 * 17.3205 * 100, "prisma")
        Dim two As New StepWriter
        two.Extrude(New List(Of List(Of Seg)) From {SheetSection({40, 60}, {90}, 2, 3)}, 80)
        two.Extrude(New List(Of List(Of Seg)) From {SheetSection({20, 20}, {90}, 2, 3)}, 30)
        Dim twoView = StepMesh.FromStep(StepFile.Parse(two.Text()))
        Dim bend = (2 + 1.5) * Math.PI / 2
        ExpectVolume(twoView, 3 * (100 + bend) * 80 + 3 * (40 + bend) * 30, "koost")
        Expect(twoView.Solids = 2, "3D koost: kehade arv " & twoView.Solids)
        ' Tasane plaat: iga pind on üks nelinurk ja kõik neli külge on päris servad.
        Dim plate As New StepWriter
        plate.Extrude(New List(Of List(Of Seg)) From {SheetSection({120}, Array.Empty(Of Double)(), 0, 4)}, 70)
        Dim plateView = StepMesh.FromStep(StepFile.Parse(plate.Text()))
        Expect(plateView.Quads.Count = 6 AndAlso plateView.Quads.All(Function(q) q.EdgeMask = 15), $"3D plaat: {plateView.Quads.Count} nelinurka")
        ExpectVolume(plateView, 120 * 4 * 70, "plaat")
    End Sub

    Private Sub Failures()
        ' Kaks keha ühes failis.
        Dim two As New StepWriter
        two.Extrude(New List(Of List(Of Seg)) From {SheetSection({40, 60}, {90}, 2, 3)}, 80)
        two.Extrude(New List(Of List(Of Seg)) From {SheetSection({20, 20}, {90}, 2, 3)}, 30)
        ExpectFailure(two.Text(), SheetMetalFailure.NotSingleSolid, "kaks keha")
        ' Pikk kolmnurkne prisma: paralleelseid lehe pindu ei ole.
        Dim prism As New StepWriter
        Dim a As New V3(0, 0, 0), b As New V3(20, 0, 0), c As New V3(10, 17.3205, 0)
        prism.Extrude(New List(Of List(Of Seg)) From {New List(Of Seg) From {New Seg With {.P = a, .Q = b}, New Seg With {.P = b, .Q = c}, New Seg With {.P = c, .Q = a}}}, 100)
        ExpectFailure(prism.Text(), SheetMetalFailure.NotSheetMetal, "prisma")
        ' Koonuspind painde asemel (poolnurk 0 on kujult silinder, aga pinnatüüp ei ole lahtilaotatav).
        Dim cone = SheetStep({40, 60}, {90}, 2, 3, 80).Replace("CYLINDRICAL_SURFACE", "CONICAL_SURFACE").Replace(", 2.0 ) ;", ", 2.0, 0.0 ) ;").Replace(", 5.0 ) ;", ", 5.0, 0.0 ) ;")
        Expect(cone.Contains("CONICAL_SURFACE") AndAlso cone.Contains(", 5.0, 0.0 ) ;"), "koonuse testfail")
        ExpectFailure(cone, SheetMetalFailure.NonDevelopable, "koonuspaine")
        ' Suletud nelikanttoru: mudel tekib (4 äärt, 4 painet), aga lahtilaotus ei sulgu.
        Dim tube As New StepWriter
        tube.Extrude(New List(Of List(Of Seg)) From {RoundedSquare(40, 4, True), RoundedSquare(36, 2, False)}, 50)
        Dim tubeModel = SheetMetalModel.FromStep(StepFile.Parse(tube.Text()))
        Dim reason As String = Nothing
        Expect(Near(tubeModel.Thickness, 2) AndAlso tubeModel.Flanges.Count = 4 AndAlso tubeModel.Bends.Count = 4 AndAlso Unfolder.TryProfile(tubeModel, reason) Is Nothing, $"toru: {tubeModel.Flanges.Count} äärt, {tubeModel.Bends.Count} painet")
        ExpectFailure(tube.Text(), SheetMetalFailure.Cycle, "suletud toru", True)
        ' Tasane plaat ilma painedeta laotub iseendaks.
        Dim plate As New StepWriter
        plate.Extrude(New List(Of List(Of Seg)) From {SheetSection({120}, Array.Empty(Of Double)(), 0, 4)}, 70)
        Dim plateModel = SheetMetalModel.FromStep(StepFile.Parse(plate.Text()))
        Dim platePattern = Unfolder.Unfold(plateModel, Unfolder.KFactorAllowance(4, 0.4))
        Expect(Near(plateModel.Thickness, 4) AndAlso plateModel.Bends.Count = 0 AndAlso platePattern.IsMerged AndAlso Near(Math.Max(platePattern.Width, platePattern.Height), 120) AndAlso Near(Math.Min(platePattern.Width, platePattern.Height), 70) AndAlso Unfolder.TryProfile(plateModel, reason) Is Nothing, "tasane plaat")
    End Sub
End Module
