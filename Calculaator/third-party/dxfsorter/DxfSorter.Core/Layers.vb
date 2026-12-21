Imports System.Globalization

Public Partial Class Drawing
    Private duplicateToleranceValue As Double = -1
    Private layerStates As Dictionary(Of String, String)
    Private ReadOnly skippedByLayer As New Dictionary(Of String, Integer)
    Private duplicatesRemoved As Integer
    ' Mõõdud ja viited (ei lähe lõikesse) ning paberiruumi objektid: jäetakse vahele, kokkuvõte hoiatusena.
    Private ReadOnly annotationsSkipped As New Dictionary(Of String, Integer)
    Private ReadOnly paperSpaceSkipped As New Dictionary(Of String, Integer)
    ' Eemaldatud peaaegu täpne duplikaat -> alles jäänud objekt: detaili valmimisel valitakse neist detaili materjali rohkem säilitav (ResolveDuplicates).
    Private ReadOnly nearDuplicates As New Dictionary(Of Entity, List(Of Entity))
    Private Shared ReadOnly AnnotationKinds As String() = {"DIMENSION", "ARC_DIMENSION", "LARGE_RADIAL_DIMENSION", "LEADER", "MLEADER", "MULTILEADER", "TOLERANCE", "POINT"}

    ' Külmutatud (LAYER 70. kood, bitt 1) ja väljalülitatud (62. kood negatiivne) kihid DXF-i kihitabelist.
    Private Sub ReadLayerStates()
        layerStates = New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
        Dim inTables = False, inLayerTable = False
        For i = 0 To pairs.Count - 1
            Dim code = pairs(i).Code, value = pairs(i).Value.Trim()
            If code = 2 AndAlso i > 0 AndAlso pairs(i - 1).Value.Trim() = "SECTION" Then inTables = (value = "TABLES") : Continue For
            If Not inTables OrElse code <> 0 Then Continue For
            If value = "ENDSEC" Then
                inTables = False
            ElseIf value = "TABLE" Then
                inLayerTable = i + 1 < pairs.Count AndAlso pairs(i + 1).Code = 2 AndAlso pairs(i + 1).Value.Trim().Equals("LAYER", StringComparison.OrdinalIgnoreCase)
            ElseIf value = "ENDTAB" Then
                inLayerTable = False
            ElseIf value = "LAYER" AndAlso inLayerTable Then
                Dim name = "0", flags = 0, color = 7
                Dim j = i + 1
                While j < pairs.Count AndAlso pairs(j).Code <> 0
                    Select Case pairs(j).Code
                        Case 2 : name = pairs(j).Value
                        Case 70 : Integer.TryParse(pairs(j).Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, flags)
                        Case 62 : Integer.TryParse(pairs(j).Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, color)
                    End Select
                    j += 1
                End While
                If (flags And 1) <> 0 Then
                    layerStates(name) = "külmutatud"
                ElseIf color < 0 Then
                    layerStates(name) = "väljas"
                End If
            End If
        Next
    End Sub

    ' Duplikaadi tolerants on 0,01 mm joonise ühikutes ($INSUNITS: 1 toll, 2 jalg, 5 cm, 6 m); ühikuta joonisel 0,01.
    ' Meetrites joonisel ei tohi 8 mm pilu kaks paralleelset serva duplikaadina kaduda.
    Private ReadOnly Property DuplicateTolerance As Double
        Get
            If duplicateToleranceValue < 0 Then
                Dim mm = 1.0
                For i = 0 To Math.Min(pairs.Count, firstEntity) - 2
                    If pairs(i).Code = 9 AndAlso pairs(i).Value.Trim() = "$INSUNITS" AndAlso pairs(i + 1).Code = 70 Then
                        Select Case pairs(i + 1).Value.Trim()
                            Case "1" : mm = 25.4
                            Case "2" : mm = 304.8
                            Case "5" : mm = 10
                            Case "6" : mm = 1000
                        End Select
                        Exit For
                    End If
                Next
                duplicateToleranceValue = 0.01 / mm
            End If
            Return duplicateToleranceValue
        End Get
    End Property

    ' Tühi tekst = objekt on kasutatav; muidu põhjus, miks kihi objekti ei lõigata.
    Private Function LayerExclusion(e As Entity) As String
        Dim layer = e.Value(8, "0")
        If layer.Trim().Equals("Defpoints", StringComparison.OrdinalIgnoreCase) Then Return "kiht '" & layer & "': Defpoints"
        If layerStates Is Nothing Then ReadLayerStates()
        Dim state As String = Nothing
        Return If(layerStates.TryGetValue(layer, state), "kiht '" & layer & "': " & state, "")
    End Function

    ' Külmutatud/väljalülitatud/Defpoints kihi objekt jäetakse välja (ka toetamata objekt: see ei lähe lõikesse); põhjus loetakse kokkuvõtte jaoks.
    Private Function HiddenLayerObject(e As Entity) As Boolean
        Dim reason = LayerExclusion(e)
        If reason = "" Then Return False
        skippedByLayer(reason) = If(skippedByLayer.ContainsKey(reason), skippedByLayer(reason), 0) + 1
        NoteSkipped(e, reason)
        Return True
    End Function

    ' Jätab välja külmutatud/väljalülitatud/Defpoints kihi objektid ja täpsed duplikaadid (tolerants DuplicateTolerance);
    ' kokkuvõte lisatakse hoiatustesse ReportSkipped abil.
    Private Function UsableGeometry(source As IEnumerable(Of Entity)) As List(Of Entity)
        Dim result As New List(Of Entity)
        ' Kandidaadid võtmega (DuplicateIndex), mitte ühe lahtri kaupa: tuhat samast punktist algavat joont ei tee kontrolli ruutajaks.
        Dim index As New DuplicateIndex(DuplicateTolerance)
        For Each e In source
            If HiddenLayerObject(e) Then Continue For
            Dim original = index.Candidates(e).FirstOrDefault(Function(o) SameGeometry(o, e))
            If original IsNot Nothing Then
                duplicatesRemoved += 1
                NoteSkipped(e, "duplikaat")
                ' Peaaegu täpne duplikaat (mitte täpne koopia): detaili valmimisel valib ResolveDuplicates, kumb jääb (J3a).
                If Not ExactCopy(original, e) Then
                    If Not nearDuplicates.ContainsKey(original) Then nearDuplicates(original) = New List(Of Entity)
                    nearDuplicates(original).Add(e)
                End If
                Continue For
            End If
            index.Add(e)
            result.Add(e)
        Next
        Return result
    End Function

    ' Paberiruumi objektid (v.a tekst) ning mõõdud ja viited (DIMENSION, LEADER, MLEADER, TOLERANCE, POINT) ei lähe lõikesse:
    ' jäetakse vahele ka detaili kastis. Peidetud kihi mõõt loetakse kihi kokkuvõttesse.
    Private Sub CountSkippedObjects()
        For Each e In entities
            If e.Kind = "SEQEND" Then Continue For
            ' Tavaline tekst ei ole lõikegeomeetria; paberiruumi PART_NAME märge loetakse siiski vahelejäetuks (see ei ole detaili silt).
            If {"TEXT", "MTEXT"}.Contains(e.Kind) AndAlso Not (e.InPaperSpace AndAlso EntityText(e).Contains("PART_NAME", StringComparison.OrdinalIgnoreCase)) Then Continue For
            ' Paigutuse vaateaken (VIEWPORT) on igal paigutusel ja ei kanna geomeetriat: seda hoiatuses ei nimetata.
            If e.InPaperSpace Then
                If e.Kind <> "VIEWPORT" Then Increment(paperSpaceSkipped, e.Kind)
            ElseIf IsAnnotation(e) AndAlso Not HiddenLayerObject(e) Then
                Increment(annotationsSkipped, e.Kind & " kihil '" & e.Layer & "'")
            End If
        Next
    End Sub

    Private Shared Sub Increment(counts As Dictionary(Of String, Integer), key As String)
        counts(key) = If(counts.ContainsKey(key), counts(key), 0) + 1
    End Sub

    Private Shared Function IsAnnotation(e As Entity) As Boolean
        Return AnnotationKinds.Contains(e.Kind)
    End Function

    Private Sub ReportSkipped()
        Dim total = skippedByLayer.Values.Sum() + duplicatesRemoved
        If total > 0 Then
            Dim parts As New List(Of String)
            For Each entry In skippedByLayer : parts.Add(entry.Key & ", " & entry.Value.ToString(CultureInfo.InvariantCulture) & " tk") : Next
            If duplicatesRemoved > 0 Then parts.Add(duplicatesRemoved.ToString(CultureInfo.InvariantCulture) & If(duplicatesRemoved = 1, " duplikaat", " duplikaati"))
            Warnings.Add(total.ToString(CultureInfo.InvariantCulture) & If(total = 1, " objekt", " objekti") & " jäeti välja (" & String.Join("; ", parts) & ")." &
                         If(skippedByLayer.Count > 0, " Kui mõni neist peab olema lõikes, tõsta see CAD-is tavalisele kihile.", "") & If(duplicatesRemoved > 0, " Duplikaat annaks topeltlõike.", ""))
        End If
        If annotationsSkipped.Count > 0 Then Warnings.Add("Mõõdud ja viited jäeti vahele, sest nad ei lähe lõikesse: " & CountList(annotationsSkipped) & ".")
        If paperSpaceSkipped.Count > 0 Then Warnings.Add("Paberiruumi objektid jäeti vahele: " & CountList(paperSpaceSkipped) & ".")
        skippedByLayer.Clear() : duplicatesRemoved = 0 : annotationsSkipped.Clear() : paperSpaceSkipped.Clear()
    End Sub

    Private Shared Function CountList(counts As Dictionary(Of String, Integer)) As String
        Return String.Join("; ", counts.Select(Function(c) c.Value.ToString(CultureInfo.InvariantCulture) & " x " & c.Key))
    End Function

    ' J3a: kahest peaaegu kattuvast (tolerantsi piires) objektist jääb alles see, mis jätab detaili materjali rohkem:
    ' väliskontuuril jääb välimine objekt (kustub sisemine), detaili sees oleval avas jääb ava poolt vaadates sisemine ehk väiksem ava
    ' (kustub välimine). Materjali pool selgub paarsusreegliga detaili kogu geomeetria suhtes (kontuuri pesastussügavus pole vaja), seega
    ' töötab sirgete, kaarte, ringide ja polüjoontega. Täpse duplikaadi puhul vahet pole. Kui materjali poolt ei saa kindlaks teha, jääb esimene.
    Private Sub ResolveDuplicates(p As Part)
        If nearDuplicates.Count = 0 Then Return
        Dim indexes = Enumerable.Range(0, p.Geometry.Count).Where(Function(i) nearDuplicates.ContainsKey(p.Geometry(i))).ToList()
        If indexes.Count = 0 Then Return
        Dim edges = MaterialEdges(p.Geometry)
        For Each index In indexes
            Dim original = p.Geometry(index)
            Dim best = original, bestGain = 0.0
            For Each alternative In nearDuplicates(original)
                Dim gain = MaterialGain(edges, original, alternative)
                If gain > bestGain + 0.000000001 Then
                    best = alternative : bestGain = gain
                End If
            Next
            If Not best Is original Then p.Geometry(index) = best
        Next
        p.Bounds = New Box
        For Each e In p.Geometry : p.Bounds.Add(e.Bounds()) : Next
    End Sub

    ' Detaili geomeetria lõikudena (kaared ja ringid lähendatud nii, et läbipaine on alla 0,005): materjali pool tehakse kindlaks paarsusreegliga.
    Private Function MaterialEdges(items As List(Of Entity)) As List(Of (X1 As Double, Y1 As Double, X2 As Double, Y2 As Double))
        Dim result As New List(Of (X1 As Double, Y1 As Double, X2 As Double, Y2 As Double))
        For Each e In ClosedShapes(items)
            Dim points As List(Of Point)
            Dim closed = False
            Select Case e.Kind
                Case "CIRCLE"
                    points = ArcPoints(e.Number(10), e.Number(20), e.Number(40), 0, 360) : closed = True
                Case "ARC"
                    Dim start = e.Number(50)
                    points = ArcPoints(e.Number(10), e.Number(20), e.Number(40), start, (e.Number(51) - start + 360) Mod 360)
                Case Else
                    points = e.Ends() : closed = e.Kind = "LWPOLYLINE" AndAlso (CInt(e.Number(70)) And 1) = 1
            End Select
            For i = 0 To points.Count - 2 : result.Add((points(i).X, points(i).Y, points(i + 1).X, points(i + 1).Y)) : Next
            If closed AndAlso points.Count > 2 Then result.Add((points(points.Count - 1).X, points(points.Count - 1).Y, points(0).X, points(0).Y))
        Next
        Return result
    End Function

    ' Kontuuri lähendamise läbipaine (0,005 mm) ja sondipunktide kaugus (0,05 mm) sõltuvad joonise ühikust nagu duplikaadi tolerantsgi.
    Private ReadOnly Property UnitScale As Double
        Get
            Return DuplicateTolerance / 0.01
        End Get
    End Property

    ' Materjali poole paarsus arvestab ainult kontuuri servi: ringe, suletud polüjooni ja LINE/ARC/avatud polüjoone ahelaid, mis ei lõpe
    ' ummikus. Ummikusse jooksev ots (keskjoon, graveering, osaliselt kattuv lõik) lõigataks sondi kiirt ja pööraks mõlemad sondid,
    ' seega valik läheks vastupidi. Ummikud eemaldatakse kordamööda (ahelate 2-tuum).
    Private Shared Function ClosedShapes(items As List(Of Entity)) As List(Of Entity)
        Dim result As New List(Of Entity), edges As New List(Of Entity), ends As New List(Of List(Of Point))
        For Each e In items
            Select Case e.Kind
                Case "CIRCLE" : result.Add(e)
                Case "LWPOLYLINE"
                    If (CInt(e.Number(70)) And 1) = 1 Then result.Add(e) Else AddEdge(e, edges, ends)
                Case "LINE", "ARC" : AddEdge(e, edges, ends)
            End Select
        Next
        If edges.Count = 0 Then Return result
        ' Otspunktid ühendatakse tolerantsiga 0,01; igal servel on kaks otspunkti (2i ja 2i + 1).
        Dim parent = Enumerable.Range(0, edges.Count * 2).ToArray()
        Dim cells As New Dictionary(Of (Long, Long), List(Of Integer))
        For k = 0 To edges.Count * 2 - 1
            Dim q = ends(k \ 2)(k Mod 2)
            Dim cx = CLng(Math.Floor(q.X / 0.02)), cy = CLng(Math.Floor(q.Y / 0.02))
            For dx = -1 To 1
                For dy = -1 To 1
                    Dim cell As List(Of Integer) = Nothing
                    If Not cells.TryGetValue((cx + dx, cy + dy), cell) Then Continue For
                    For Each other In cell
                        Dim o = ends(other \ 2)(other Mod 2)
                        If Math.Abs(o.X - q.X) <= 0.01 AndAlso Math.Abs(o.Y - q.Y) <= 0.01 Then parent(Root(parent, k)) = Root(parent, other)
                    Next
                Next
            Next
            If Not cells.ContainsKey((cx, cy)) Then cells((cx, cy)) = New List(Of Integer)
            cells((cx, cy)).Add(k)
        Next
        Dim degree As New Dictionary(Of Integer, Integer), incident As New Dictionary(Of Integer, List(Of Integer))
        For k = 0 To edges.Count * 2 - 1
            Dim r = Root(parent, k)
            degree(r) = If(degree.ContainsKey(r), degree(r), 0) + 1
            If Not incident.ContainsKey(r) Then incident(r) = New List(Of Integer)
            incident(r).Add(k \ 2)
        Next
        Dim removed(edges.Count - 1) As Boolean
        Dim queue As New Queue(Of Integer)(degree.Where(Function(d) d.Value = 1).Select(Function(d) d.Key))
        While queue.Count > 0
            Dim r = queue.Dequeue()
            If degree(r) <> 1 Then Continue While
            Dim edge = incident(r).First(Function(i) Not removed(i))
            removed(edge) = True
            For Each k In {edge * 2, edge * 2 + 1}
                Dim other = Root(parent, k)
                degree(other) -= 1
                If degree(other) = 1 Then queue.Enqueue(other)
            Next
        End While
        For i = 0 To edges.Count - 1
            If Not removed(i) Then result.Add(edges(i))
        Next
        Return result
    End Function

    Private Shared Sub AddEdge(e As Entity, edges As List(Of Entity), ends As List(Of List(Of Point)))
        Dim v = e.Ends()
        If v.Count < 2 Then Return
        edges.Add(e) : ends.Add(New List(Of Point) From {v(0), v(v.Count - 1)})
    End Sub

    Private Function ArcPoints(cx As Double, cy As Double, r As Double, startDegrees As Double, sweepDegrees As Double) As List(Of Point)
        Dim result As New List(Of Point)
        Dim sweep = sweepDegrees * Math.PI / 180
        Dim sag = 0.005 * UnitScale
        Dim stepAngle = If(r > 2 * sag, 2 * Math.Acos(Math.Max(0.0, 1 - sag / r)), 0.5)
        Dim count = Math.Max(2, Math.Min(4000, CInt(Math.Ceiling(sweep / Math.Max(stepAngle, 0.001)))))
        For i = 0 To count
            Dim angle = startDegrees * Math.PI / 180 + sweep * i / count
            result.Add(New Point(cx + r * Math.Cos(angle), cy + r * Math.Sin(angle)))
        Next
        Return result
    End Function

    Private Shared Function InsideMaterial(edges As List(Of (X1 As Double, Y1 As Double, X2 As Double, Y2 As Double)), q As Point) As Boolean
        Dim inside = False
        For Each edge In edges
            If (edge.Y1 > q.Y) <> (edge.Y2 > q.Y) AndAlso q.X < (edge.X2 - edge.X1) * (q.Y - edge.Y1) / (edge.Y2 - edge.Y1) + edge.X1 Then inside = Not inside
        Next
        Return inside
    End Function

    ' +1, kui materjal on objekti punktist m ühikvektori n poolel, -1 vastasel pool, 0 kui seda ei saa kindlaks teha (lahtine kontuur).
    Private Function MaterialSide(edges As List(Of (X1 As Double, Y1 As Double, X2 As Double, Y2 As Double)), m As Point, n As Point) As Integer
        Dim probe = 0.05 * UnitScale
        Dim plus = InsideMaterial(edges, New Point(m.X + n.X * probe, m.Y + n.Y * probe)), minus = InsideMaterial(edges, New Point(m.X - n.X * probe, m.Y - n.Y * probe))
        If plus = minus Then Return 0
        Return If(plus, 1, -1)
    End Function

    ' Kui palju rohkem materjali jätab objekt b kui objekt a (positiivne: b asub a-st materjalist eemal).
    Private Function MaterialGain(edges As List(Of (X1 As Double, Y1 As Double, X2 As Double, Y2 As Double)), a As Entity, b As Entity) As Double
        If a.Kind = "LWPOLYLINE" Then Return PolylineGain(edges, a, b)
        Dim n As Point, unused As Point
        Dim ma = MiddlePoint(a, n), mb = MiddlePoint(b, unused)
        Return -MaterialSide(edges, ma, n) * ((mb.X - ma.X) * n.X + (mb.Y - ma.Y) * n.Y)
    End Function

    ' Polüjoone igal lõigul: b kaugus a-st materjali suunas (märgiga) lõigu pikkusega kaalutud summa.
    Private Function PolylineGain(edges As List(Of (X1 As Double, Y1 As Double, X2 As Double, Y2 As Double)), a As Entity, b As Entity) As Double
        Dim va = a.Ends(), vb = b.Ends(), total = 0.0
        Dim closedA = (CInt(a.Number(70)) And 1) = 1, closedB = (CInt(b.Number(70)) And 1) = 1
        Dim countA = If(closedA, va.Count, va.Count - 1), countB = If(closedB, vb.Count, vb.Count - 1)
        For k = 0 To countA - 1
            Dim p0 = va(k), p1 = va((k + 1) Mod va.Count)
            Dim dx = p1.X - p0.X, dy = p1.Y - p0.Y, length = Math.Sqrt(dx * dx + dy * dy)
            If Not (length > 0) Then Continue For
            Dim n As New Point(-dy / length, dx / length), m As New Point((p0.X + p1.X) / 2, (p0.Y + p1.Y) / 2)
            Dim side = MaterialSide(edges, m, n)
            If side = 0 Then Continue For
            Dim bestDistance = Double.PositiveInfinity, signed = 0.0
            For j = 0 To countB - 1
                Dim q0 = vb(j), q1 = vb((j + 1) Mod vb.Count)
                Dim ex = q1.X - q0.X, ey = q1.Y - q0.Y, length2 = ex * ex + ey * ey
                Dim t = If(length2 > 0, Math.Max(0, Math.Min(1, ((m.X - q0.X) * ex + (m.Y - q0.Y) * ey) / length2)), 0)
                Dim cx = q0.X + t * ex, cy = q0.Y + t * ey
                Dim distance = Math.Sqrt((cx - m.X) ^ 2 + (cy - m.Y) ^ 2)
                If distance < bestDistance Then
                    bestDistance = distance : signed = (cx - m.X) * n.X + (cy - m.Y) * n.Y
                End If
            Next
            total += -side * signed * length
        Next
        Return total
    End Function

    ' Objekti keskpunkt ja sellele risti olev ühikvektor (kaarel ja ringil keskpunktist eemale).
    Private Shared Function MiddlePoint(e As Entity, ByRef normal As Point) As Point
        If e.Kind = "ARC" OrElse e.Kind = "CIRCLE" Then
            Dim start = If(e.Kind = "ARC", e.Number(50), 0.0), sweep = If(e.Kind = "ARC", (e.Number(51) - start + 360) Mod 360, 0.0)
            Dim angle = (start + sweep / 2) * Math.PI / 180
            normal = New Point(Math.Cos(angle), Math.Sin(angle))
            Return New Point(e.Number(10) + e.Number(40) * normal.X, e.Number(20) + e.Number(40) * normal.Y)
        End If
        Dim v = e.Ends()
        Dim dx = v(1).X - v(0).X, dy = v(1).Y - v(0).Y, length = Math.Sqrt(dx * dx + dy * dy)
        normal = If(length > 0, New Point(-dy / length, dx / length), New Point(0, 1))
        Return New Point((v(0).X + v(1).X) / 2, (v(0).Y + v(1).Y) / 2)
    End Function

    ' Sama kuju ja samas järjekorras samad koordinaadid (täpne koopia): valikut pole vaja.
    Private Shared Function ExactCopy(a As Entity, b As Entity) As Boolean
        Dim codes = {10, 20, 11, 21, 40, 42, 50, 51}
        Dim x = a.Data.Where(Function(item) codes.Contains(item.Code)).ToList(), y = b.Data.Where(Function(item) codes.Contains(item.Code)).ToList()
        If x.Count <> y.Count Then Return False
        For i = 0 To x.Count - 1
            Dim u, v As Double
            If x(i).Code <> y(i).Code OrElse Not Double.TryParse(x(i).Value, NumberStyles.Float, CultureInfo.InvariantCulture, u) OrElse Not Double.TryParse(y(i).Value, NumberStyles.Float, CultureInfo.InvariantCulture, v) OrElse Math.Abs(u - v) > 0.000000001 Then Return False
        Next
        Return True
    End Function

    Private Function Near(p As Point, q As Point) As Boolean
        Return Math.Abs(p.X - q.X) <= DuplicateTolerance AndAlso Math.Abs(p.Y - q.Y) <= DuplicateTolerance
    End Function

    ' Duplikaat on sama kujuga objekt samal kihil (kihtideülene koopia, nt lõige ja märgistus, jääb alles).
    Private Function SameGeometry(a As Entity, b As Entity) As Boolean
        If a.Kind <> b.Kind OrElse Not a.Layer.Equals(b.Layer, StringComparison.OrdinalIgnoreCase) Then Return False
        Select Case a.Kind
            Case "LINE"
                Dim p = a.Ends(), q = b.Ends()
                Return Near(p(0), q(0)) AndAlso Near(p(1), q(1)) OrElse Near(p(0), q(1)) AndAlso Near(p(1), q(0))
            Case "CIRCLE"
                Return Near(a.Position, b.Position) AndAlso Math.Abs(a.Number(40) - b.Number(40)) <= DuplicateTolerance
            Case "ARC"
                Dim p = a.Ends(), q = b.Ends()
                Return Near(a.Position, b.Position) AndAlso Math.Abs(a.Number(40) - b.Number(40)) <= DuplicateTolerance AndAlso Near(p(0), q(0)) AndAlso Near(p(1), q(1))
            Case "LWPOLYLINE"
                Return SamePolyline(a, b)
        End Select
        Return False
    End Function

    ' Sama tipujärjekord ja sama bulge; vastupidises järjekorras ainult sirglõikudest polüjoon.
    Private Function SamePolyline(a As Entity, b As Entity) As Boolean
        If (CInt(a.Number(70)) And 1) <> (CInt(b.Number(70)) And 1) Then Return False
        Dim v = a.CadVertices(), w = b.CadVertices()
        If v.Count = 0 OrElse v.Count <> w.Count Then Return False
        Dim forward = True, backward = True
        For i = 0 To v.Count - 1
            Dim x = v(i), y = w(i), z = w(v.Count - 1 - i)
            If Math.Abs(x.Position.X - y.Position.X) > DuplicateTolerance OrElse Math.Abs(x.Position.Y - y.Position.Y) > DuplicateTolerance OrElse Math.Abs(x.Bulge - y.Bulge) > 0.000001 Then forward = False
            If Math.Abs(x.Position.X - z.Position.X) > DuplicateTolerance OrElse Math.Abs(x.Position.Y - z.Position.Y) > DuplicateTolerance OrElse Math.Abs(x.Bulge) > 0.000001 OrElse Math.Abs(z.Bulge) > 0.000001 Then backward = False
        Next
        Return forward OrElse backward
    End Function
End Class
