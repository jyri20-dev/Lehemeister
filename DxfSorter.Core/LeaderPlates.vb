Imports System.Globalization
Imports System.IO
Imports System.Text
Imports System.Text.RegularExpressions
Imports ACadSharp
Imports ACadSharp.Entities
Imports ACadSharp.IO
Imports DxfSorter.Bending

''' <summary>Viidetega joonise plaat (nt "Terasleht 250x250 mm δ=12 mm"): kontuur ja avad millimeetrites (nullpunkt vasakul all).</summary>
Public Class LeaderPlate
    Public Property Name As String = ""
    Public Property Width As Double
    Public Property Height As Double
    Public Property Thickness As Double
    Public Property Material As String = ""
    ''' <summary>Kontuur (sirged ja kaared) mm-des. Kui pealtvaadet ei leitud, on see ristkülik Width × Height.</summary>
    Public ReadOnly Property Contour As New List(Of DrawSegment)
    Public ReadOnly Property Holes As New List(Of FlatBlank.Hole)
    ''' <summary>Kogus sõlmede korduste järgi (hinnang); kasutaja saab muuta.</summary>
    Public Property Quantity As Integer = 1
    ''' <summary>Kuidas kogus tuli (sõlm × kordused).</summary>
    Public Property QuantityDetail As String = ""
    ''' <summary>True: kontuur ja avad on joonise pealtvaatest; False: ristkülik ilma avadeta.</summary>
    Public Property FromView As Boolean
    ''' <summary>Joonise mõõtkava, millega pealtvaade leiti (päris mm ühe joonise ühiku kohta).</summary>
    Public Property ViewScale As Double = Double.NaN
    Public ReadOnly Property Notes As New List(Of String)
    ''' <summary>Detail salvestatakse (kasutaja saab välja jätta).</summary>
    Public Property Include As Boolean = True
End Class

''' <summary>
''' Viidetega ehitusjoonis (sõlmed, lõiked, raamid): detailid on viidetega märgitud plaadid "Terasleht A×B mm δ=t" (MULTILEADER).
''' Iga plaadi pealtvaade leitakse viite noole juurest: suletud polüjoon, mille mõõt × vaate mõõtkava = A × B. Augud on vaates
''' poltidena (ringid poldi, keerme ja mutri läbimõõduga): ava = poldi läbimõõt + kliirens. Kogus = plaate sõlmes × sõlme viiteid
''' raamides ("Sõlm S-1", "Sõlm S-1 järgi"); see on hinnang ja kasutaja kontrollib selle üle.
''' Joonis loetakse ACadSharp-iga (DXF otse, DWG sama lugejaga mis puhastajal), sest netDxf ei loe MULTILEADER-it.
''' </summary>
Public Class LeaderPlateDrawing
    Public ReadOnly Property Plates As New List(Of LeaderPlate)
    Public ReadOnly Property Notes As New List(Of String)
    Public Property SourceFile As String = ""

    Private Shared ReadOnly PlatePattern As New Regex("(?:Terasleht|Teraslehed|Leht|Plaat|Plate|PL)\s*(?<a>\d+(?:[.,]\d+)?)\s*[xX×]\s*(?<b>\d+(?:[.,]\d+)?)\s*(?:mm)?[\s,]*(?:[δdts]|paksus)\s*=\s*(?<t>\d+(?:[.,]\d+)?)",
                                                      RegexOptions.IgnoreCase Or RegexOptions.CultureInvariant Or RegexOptions.Singleline)
    Private Shared ReadOnly MaterialPattern As New Regex("\bS\d{3}[A-Z0-9+]*\b", RegexOptions.CultureInvariant)
    Private Shared ReadOnly NodeRef As New Regex("S\S{1,3}lm\s*S\s*-?\s*(?<n>\d+)", RegexOptions.IgnoreCase Or RegexOptions.CultureInvariant)
    Private Shared ReadOnly NodeTitle As New Regex("S\S{1,3}LM\s*S\s*-\s*(?<n>\d+)", RegexOptions.IgnoreCase Or RegexOptions.CultureInvariant)
    Private Shared ReadOnly SectionTitle As New Regex("L\S{1,3}IGE\s*(?<a>[A-Za-z])\s*-\s*(?<b>[A-Za-z])", RegexOptions.IgnoreCase Or RegexOptions.CultureInvariant)
    Private Shared ReadOnly FrameTitle As New Regex("\b(?:RAAM|FRAME)\s*(?<n>[A-Z]{0,3}\s*-?\s*\d+)", RegexOptions.IgnoreCase Or RegexOptions.CultureInvariant)
    Private Shared ReadOnly ScaleTitle As New Regex("M\s*1\s*:\s*\d", RegexOptions.CultureInvariant)
    Private Shared ReadOnly Scales As Double() = {1, 2, 2.5, 4, 5, 10, 20, 25, 50, 100, 0.5, 0.4, 0.25, 0.2, 0.1, 0.05, 0.04, 0.02, 0.01}
    Private Shared ReadOnly BoltSizes As Double() = {3, 4, 5, 6, 8, 10, 12, 14, 16, 20, 22, 24, 27, 30, 33, 36}

    Private Class Title
        Public Kind As String      ' node, section, frame, other
        Public Name As String
        Public X As Double
        Public Y As Double
        Public Height As Double
    End Class

    Private Class Shape
        Public Polyline As LwPolyline
        Public MinX As Double, MinY As Double, MaxX As Double, MaxY As Double
        Public Points As List(Of (X As Double, Y As Double))
    End Class

    Private Class LabelArrow
        Public Key As String       ' "a×b×t"
        Public A As Double, B As Double, T As Double
        Public Material As String
        Public Text As String
        Public Label As Integer    ' viite järjekorranumber (üks viide võib olla mitme noolega)
        Public X As Double, Y As Double
        Public Node As String      ' sõlm või muu vaade, kuhu nool kuulub
        Public View As String      ' vaade (sõlm, lõige või muu)
        Public Match As Shape
        Public MatchScale As Double
    End Class

    Private Sub New()
    End Sub

    Private Shared Function Num(text As String) As Double
        Return Double.Parse(text.Replace(","c, "."c), CultureInfo.InvariantCulture)
    End Function

    Private Shared Function Fmt(value As Double) As String
        Return value.ToString("0.##", CultureInfo.InvariantCulture)
    End Function

    ''' <summary>Joonis ACadSharp-i dokumendiks: DWG puhastaja lugejaga, DXF ACadSharp-i DXF-lugejaga.
    ''' dwgNotices antud (laseri ettevalmistus, Laser.LaserReader): DWG teated kogutakse, fail loetakse ikka.</summary>
    Friend Shared Function LoadDocument(fileName As String, Optional dwgNotices As List(Of String) = Nothing) As CadDocument
        Dim bytes = Drawing.ReadInputBytes(fileName)
        If Path.GetExtension(fileName).Equals(".dwg", StringComparison.OrdinalIgnoreCase) Then Return DwgCleaningInput.ReadDocument(bytes, dwgNotices)
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance)
        If Encoding.ASCII.GetString(bytes.Take(22).ToArray()).StartsWith("AutoCAD Binary DXF", StringComparison.Ordinal) Then
            Using stream As New MemoryStream(bytes, False)
                Return DxfReader.Read(stream)
            End Using
        End If
        ' Poolik fail antakse tagasi enne CAD-lugejat (sama kontroll mis mujal).
        Dim lines = DxfStructureCheck.AsciiLines(bytes)
        DxfStructureCheck.UsableLineCount(lines, DxfStructureCheck.TrimmedCount(lines))
        ' OLE-objekt (nurgatempli logo) ja tabel ei ole geomeetria; ACadSharp-i DXF-lugeja kukub tühja OLE-objekti peal.
        Dim removed = 0
        bytes = RemoveEntityTypes(bytes, {"OLE2FRAME"}, removed)
        Using stream As New MemoryStream(bytes, False)
            Return DxfReader.Read(stream)
        End Using
    End Function

    ''' <summary>Eemaldab ASCII DXF-ist antud tüüpi objektid (ENTITIES ja BLOCKS), baidid muus osas samad. removed = eemaldatud objekte.</summary>
    Friend Shared Function RemoveEntityTypes(bytes As Byte(), types As IEnumerable(Of String), ByRef removed As Integer) As Byte()
        removed = 0
        Dim wanted As New HashSet(Of String)(types, StringComparer.OrdinalIgnoreCase)
        Dim text = Encoding.Latin1.GetString(bytes)
        Dim lines = Regex.Split(text, "(?<=\n)")
        Dim output As New StringBuilder(text.Length)
        Dim skipping = False
        Dim i = 0
        While i < lines.Length
            Dim code = lines(i).Trim()
            Dim value = If(i + 1 < lines.Length, lines(i + 1).Trim(), "")
            If code = "0" Then
                skipping = wanted.Contains(value)
                If skipping Then removed += 1
            End If
            If Not skipping Then
                output.Append(lines(i))
                If i + 1 < lines.Length Then output.Append(lines(i + 1))
            End If
            i += 2
        End While
        Return If(removed = 0, bytes, Encoding.Latin1.GetBytes(output.ToString()))
    End Function

    ''' <summary>Kas joonisel on viidetega plaate (kiire kontroll enne tavalist eraldajat).</summary>
    Public Shared Function TryRead(fileName As String, Optional boltClearance As Double = 2) As LeaderPlateDrawing
        Try
            Dim result = Read(fileName, boltClearance)
            Return If(result.Plates.Count > 0, result, Nothing)
        Catch ex As Exception When TypeOf ex Is InvalidDataException OrElse TypeOf ex Is NotSupportedException OrElse TypeOf ex Is IOException OrElse
                                   TypeOf ex Is ArgumentException OrElse TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is FormatException
            Return Nothing
        End Try
    End Function

    Public Shared Function Read(fileName As String, Optional boltClearance As Double = 2) As LeaderPlateDrawing
        Dim result As New LeaderPlateDrawing With {.SourceFile = fileName}
        Dim document = LoadDocument(fileName)
        Dim model = document.Entities.ToList()

        ' Pealkirjad: SÕLM S - 1, LÕIGE a - a, TERASRAAM TR-1, muud mõõtkavaga vaated.
        Dim titles As New List(Of Title)
        For Each mtext In model.OfType(Of MText)()
            Dim plain = Drawing.PlainText(mtext.Value).ToUpperInvariant()
            Dim m = NodeTitle.Match(plain)
            Dim title As Title = Nothing
            If m.Success Then
                title = New Title With {.Kind = "node", .Name = "S-" & m.Groups("n").Value}
            Else
                m = SectionTitle.Match(plain)
                If m.Success AndAlso String.Equals(m.Groups("a").Value, m.Groups("b").Value, StringComparison.OrdinalIgnoreCase) Then
                    title = New Title With {.Kind = "section", .Name = m.Groups("a").Value.ToLowerInvariant()}
                Else
                    m = FrameTitle.Match(plain)
                    If m.Success Then
                        title = New Title With {.Kind = "frame", .Name = Regex.Replace(m.Groups("n").Value, "\s", "")}
                    ElseIf ScaleTitle.IsMatch(plain) Then
                        title = New Title With {.Kind = "other", .Name = plain.Split({ChrW(10)}, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim()}
                    End If
                End If
            End If
            If title Is Nothing Then Continue For
            title.X = mtext.InsertPoint.X : title.Y = mtext.InsertPoint.Y : title.Height = If(mtext.Height > 0, mtext.Height, 2.5)
            titles.Add(title)
        Next

        ' Lõike tähised (plokk ühe atribuudiga "a") → sõlm, mille joonisel lõige on.
        Dim markers As New Dictionary(Of String, List(Of (X As Double, Y As Double)))
        For Each insert In model.OfType(Of Insert)()
            Dim values = insert.Attributes.Select(Function(a) If(a.Value, "").Trim()).Where(Function(v) v <> "").ToList()
            If values.Count <> 1 OrElse Not Regex.IsMatch(values(0), "^[A-Za-z]$") Then Continue For
            Dim key = values(0).ToLowerInvariant()
            If Not markers.ContainsKey(key) Then markers(key) = New List(Of (X As Double, Y As Double))
            markers(key).Add((insert.InsertPoint.X, insert.InsertPoint.Y))
        Next
        Dim sectionNode As New Dictionary(Of String, String)
        For Each pair In markers
            Dim mx = pair.Value.Average(Function(p) p.X), my = pair.Value.Average(Function(p) p.Y)
            Dim owner = OwnerOf(titles, mx, my, {"node", "other"})
            If owner IsNot Nothing Then sectionNode(pair.Key) = owner.Name
        Next

        ' Kujundid: suletud polüjooned; ringid (augud ja poldid).
        Dim shapes As New List(Of Shape)
        For Each polyline In model.OfType(Of LwPolyline)()
            If polyline.Vertices.Count < 3 Then Continue For
            Dim first = polyline.Vertices(0).Location, last = polyline.Vertices(polyline.Vertices.Count - 1).Location
            If Not polyline.IsClosed AndAlso Math.Sqrt((first.X - last.X) ^ 2 + (first.Y - last.Y) ^ 2) > 0.000001 Then Continue For
            Dim points = polyline.Vertices.Select(Function(v) (v.Location.X, v.Location.Y)).ToList()
            shapes.Add(New Shape With {.Polyline = polyline, .Points = points,
                .MinX = points.Min(Function(p) p.X), .MinY = points.Min(Function(p) p.Y), .MaxX = points.Max(Function(p) p.X), .MaxY = points.Max(Function(p) p.Y)})
        Next
        Dim circles = model.OfType(Of Circle)().Select(Function(c) (X:=c.Center.X, Y:=c.Center.Y, R:=c.Radius)).ToList()

        ' Viited: plaadid ja sõlmede kordused.
        Dim arrows As New List(Of LabelArrow)
        Dim nodeUses As New Dictionary(Of String, Integer)(StringComparer.OrdinalIgnoreCase)
        Dim labelNumber = 0
        For Each leader In model.OfType(Of MultiLeader)()
            Dim context = leader.ContextData
            If context Is Nothing Then Continue For
            Dim plain = Drawing.PlainText(If(context.TextLabel, ""))
            Dim heads As New List(Of (X As Double, Y As Double))
            For Each root In context.LeaderRoots
                For Each line In root.Lines
                    If line.Points IsNot Nothing AndAlso line.Points.Count > 0 Then heads.Add((line.Points(0).X, line.Points(0).Y))
                Next
            Next
            If heads.Count = 0 Then Continue For
            Dim plate = PlatePattern.Match(plain)
            If plate.Success Then
                labelNumber += 1
                Dim a = Num(plate.Groups("a").Value), b = Num(plate.Groups("b").Value), t = Num(plate.Groups("t").Value)
                If a <= 0 OrElse b <= 0 OrElse t <= 0 OrElse t > 100 Then Continue For
                Dim material = MaterialPattern.Match(plain)
                For Each head In heads
                    arrows.Add(New LabelArrow With {.A = Math.Max(a, b), .B = Math.Min(a, b), .T = t, .Key = Fmt(Math.Max(a, b)) & "x" & Fmt(Math.Min(a, b)) & " t" & Fmt(t),
                        .Material = If(material.Success, material.Value, ""), .Text = plain.Replace(vbLf, " ").Trim(), .Label = labelNumber, .X = head.X, .Y = head.Y})
                Next
                Continue For
            End If
            Dim node = NodeRef.Match(plain)
            If node.Success Then
                Dim name = "S-" & node.Groups("n").Value
                nodeUses(name) = If(nodeUses.ContainsKey(name), nodeUses(name), 0) + heads.Count
            End If
        Next
        If arrows.Count = 0 Then
            result.Notes.Add("Joonisel ei ole viiteid kujul ""Terasleht A×B mm δ=t"".")
            Return result
        End If

        ' Iga nool: vaade (pealkiri) ja sõlm; pealtvaate kujund mõõtkavaga.
        For Each arrow In arrows
            Dim owner = OwnerOf(titles, arrow.X, arrow.Y, Nothing)
            If owner Is Nothing Then
                arrow.Node = "?" : arrow.View = "?"
            ElseIf owner.Kind = "section" Then
                arrow.View = "lõige " & owner.Name
                arrow.Node = If(sectionNode.ContainsKey(owner.Name), sectionNode(owner.Name), "lõige " & owner.Name)
            Else
                arrow.View = owner.Name
                arrow.Node = owner.Name
            End If
            Dim best As Shape = Nothing, bestScale = 0.0, bestDistance = Double.MaxValue
            For Each shape In shapes
                Dim w = shape.MaxX - shape.MinX, h = shape.MaxY - shape.MinY
                If w < 0.000001 OrElse h < 0.000001 Then Continue For
                Dim d = Math.Max(Math.Max(shape.MinX - arrow.X, 0), arrow.X - shape.MaxX) + Math.Max(Math.Max(shape.MinY - arrow.Y, 0), arrow.Y - shape.MaxY)
                If d > 0.05 * Math.Max(w, h) OrElse d > bestDistance Then Continue For
                For Each s In Scales
                    Dim tolerance = Math.Max(1.5, 0.01 * arrow.A)
                    If Math.Abs(Math.Max(w, h) * s - arrow.A) <= tolerance AndAlso Math.Abs(Math.Min(w, h) * s - arrow.B) <= tolerance Then
                        best = shape : bestScale = s : bestDistance = d
                        Exit For
                    End If
                Next
            Next
            arrow.Match = best
            arrow.MatchScale = bestScale
        Next

        ' Joonise üldine materjal (märkused: "kasutada tugevusklassi S355 terast"), kui viites seda pole.
        Dim drawingMaterial = model.OfType(Of MText)().SelectMany(Function(t) MaterialPattern.Matches(Drawing.PlainText(t.Value)).Cast(Of Match)().Select(Function(m) m.Value)).
            GroupBy(Function(v) v).OrderByDescending(Function(g) g.Count()).Select(Function(g) g.Key).FirstOrDefault()
        If drawingMaterial Is Nothing Then drawingMaterial = ""

        ' Detailid: sama mõõt ja paksus + sama avade muster = üks detail. Sõlmes ilma pealtvaateta kasutatakse sama sõlme teist vaadet.
        Dim plateByNode As New Dictionary(Of String, LeaderPlate)
        Dim plates As New List(Of LeaderPlate)
        Dim signatures As New Dictionary(Of String, LeaderPlate)
        For Each group In arrows.GroupBy(Function(x) (x.Key, x.Node))
            Dim matched = group.Where(Function(x) x.Match IsNot Nothing).
                OrderByDescending(Function(x) CirclesInside(circles, x.Match).Count).FirstOrDefault()
            Dim sample = group.First()
            Dim plate = BuildPlate(sample, matched, circles, boltClearance)
            plate.Material = If(arrows.Where(Function(x) x.Key = group.Key.Key AndAlso x.Material <> "").Select(Function(x) x.Material).FirstOrDefault(), "")
            If plate.Material = "" Then plate.Material = drawingMaterial
            Dim signature = PlateSignature(plate)
            Dim existing As LeaderPlate = Nothing
            If signatures.TryGetValue(signature, existing) Then
                plate = existing
            Else
                signatures(signature) = plate
                plates.Add(plate)
            End If
            plateByNode(group.Key.Key & "|" & group.Key.Node) = plate
        Next

        ' Kogus: plaate sõlmes (suurim noolte arv ühes vaates) × sõlme viited raamides.
        Dim quantity As New Dictionary(Of LeaderPlate, Integer)
        Dim detail As New Dictionary(Of LeaderPlate, List(Of String))
        For Each group In arrows.GroupBy(Function(x) (x.Key, x.Node))
            Dim plate = plateByNode(group.Key.Key & "|" & group.Key.Node)
            Dim perNode = group.GroupBy(Function(x) x.View).Max(Function(v) v.Count())
            Dim uses = 0
            nodeUses.TryGetValue(group.Key.Node, uses)
            Dim count = perNode * Math.Max(1, uses)
            quantity(plate) = If(quantity.ContainsKey(plate), quantity(plate), 0) + count
            If Not detail.ContainsKey(plate) Then detail(plate) = New List(Of String)
            detail(plate).Add(group.Key.Node & ": " & perNode.ToString(CultureInfo.InvariantCulture) & " × " &
                If(uses > 0, uses.ToString(CultureInfo.InvariantCulture) & " viidet", "1 (viiteid raamides ei leitud)"))
        Next

        ' Nimed: mõõt, paksus; sama mõõdu eri avadega detailid saavad tähe.
        For Each sizeGroup In plates.GroupBy(Function(p) Fmt(p.Width) & "x" & Fmt(p.Height) & "_t" & Fmt(p.Thickness))
            Dim index = 0
            For Each plate In sizeGroup
                Dim letter = If(sizeGroup.Count() > 1, ChrW(AscW("A"c) + index).ToString(), "")
                Dim name = "PL" & Fmt(plate.Thickness) & "_" & Fmt(plate.Width) & "x" & Fmt(plate.Height) & letter
                ' Detaili nimi on kuni Drawing.MaxPartNameLength märki: pikemast jäetakse "PL" ära (12_250x250A).
                If name.Length > Drawing.MaxPartNameLength Then name = name.Substring(2)
                plate.Name = name
                index += 1
            Next
        Next
        For Each plate In plates
            plate.Quantity = Math.Max(1, quantity(plate))
            plate.QuantityDetail = String.Join("; ", detail(plate))
            result.Plates.Add(plate)
        Next
        result.Notes.Add("Viidetega plaate " & plates.Count.ToString(CultureInfo.InvariantCulture) & " (viiteid " & arrows.Select(Function(x) x.Label).Distinct().Count().ToString(CultureInfo.InvariantCulture) &
            ", noolt " & arrows.Count.ToString(CultureInfo.InvariantCulture) & "), pealtvaatega " & plates.Where(Function(p) p.FromView).Count().ToString(CultureInfo.InvariantCulture) &
            ". Sõlmede viiteid: " & If(nodeUses.Count = 0, "ei leitud", String.Join(", ", nodeUses.OrderBy(Function(p) p.Key).Select(Function(p) p.Key & "×" & p.Value.ToString(CultureInfo.InvariantCulture)))) & ".")
        result.Notes.Add("Kogus on hinnang (plaate sõlmes × sõlme viited raamides): kontrolli enne lõikamist.")
        Return result
    End Function

    ''' <summary>Pealkiri, mille vaates punkt on: pealkiri on vaate kohal ja vasakul (vaade jääb pealkirjast paremale/alla), lähim.</summary>
    Private Shared Function OwnerOf(titles As List(Of Title), x As Double, y As Double, kinds As String()) As Title
        Dim best As Title = Nothing, bestDistance = Double.MaxValue
        For Each title In titles
            If kinds IsNot Nothing AndAlso Not kinds.Contains(title.Kind) Then Continue For
            If title.Y < y - title.Height Then Continue For
            If title.X > x + 6 * title.Height Then Continue For
            Dim d = Math.Sqrt((x - title.X) ^ 2 + (1.5 * (y - title.Y)) ^ 2)
            If d < bestDistance Then best = title : bestDistance = d
        Next
        Return best
    End Function

    Private Shared Function CirclesInside(circles As List(Of (X As Double, Y As Double, R As Double)), shape As Shape) As List(Of (X As Double, Y As Double, R As Double))
        Return circles.Where(Function(c) c.X > shape.MinX AndAlso c.X < shape.MaxX AndAlso c.Y > shape.MinY AndAlso c.Y < shape.MaxY AndAlso Inside(shape.Points, c.X, c.Y)).ToList()
    End Function

    Private Shared Function Inside(polygon As List(Of (X As Double, Y As Double)), x As Double, y As Double) As Boolean
        Dim result = False
        Dim j = polygon.Count - 1
        For i = 0 To polygon.Count - 1
            Dim a = polygon(i), b = polygon(j)
            If (a.Y > y) <> (b.Y > y) AndAlso x < (b.X - a.X) * (y - a.Y) / (b.Y - a.Y) + a.X Then result = Not result
            j = i
        Next
        Return result
    End Function

    Private Shared Function BuildPlate(sample As LabelArrow, matched As LabelArrow, circles As List(Of (X As Double, Y As Double, R As Double)), boltClearance As Double) As LeaderPlate
        Dim plate As New LeaderPlate With {.Thickness = sample.T, .Material = sample.Material}
        If matched Is Nothing Then
            plate.Width = sample.A : plate.Height = sample.B
            plate.Contour.Add(DrawSegment.Line(0, 0, sample.A, 0))
            plate.Contour.Add(DrawSegment.Line(sample.A, 0, sample.A, sample.B))
            plate.Contour.Add(DrawSegment.Line(sample.A, sample.B, 0, sample.B))
            plate.Contour.Add(DrawSegment.Line(0, sample.B, 0, 0))
            plate.Notes.Add("Pealtvaadet ei leitud: ristkülik " & Fmt(sample.A) & " × " & Fmt(sample.B) & " mm ilma avadeta. Lisa avad käsitsi.")
            Return plate
        End If
        Dim shape = matched.Match, s = matched.MatchScale
        plate.FromView = True
        plate.ViewScale = s
        Dim ox = shape.MinX, oy = shape.MinY
        Dim vertices = shape.Polyline.Vertices
        For i = 0 To vertices.Count - 1
            Dim v = vertices(i), w = vertices((i + 1) Mod vertices.Count)
            Dim x1 = (v.Location.X - ox) * s, y1 = (v.Location.Y - oy) * s, x2 = (w.Location.X - ox) * s, y2 = (w.Location.Y - oy) * s
            If Math.Abs(x2 - x1) < 0.000001 AndAlso Math.Abs(y2 - y1) < 0.000001 Then Continue For
            If Math.Abs(v.Bulge) < 0.000000001 Then
                plate.Contour.Add(DrawSegment.Line(x1, y1, x2, y2))
            Else
                Dim sweep = 4 * Math.Atan(v.Bulge)
                Dim chord = Math.Sqrt((x2 - x1) ^ 2 + (y2 - y1) ^ 2)
                Dim radius = chord / (2 * Math.Abs(Math.Sin(sweep / 2)))
                Dim h = radius * Math.Cos(sweep / 2) * Math.Sign(v.Bulge)
                Dim cx = (x1 + x2) / 2 - (y2 - y1) / chord * h, cy = (y1 + y2) / 2 + (x2 - x1) / chord * h
                Dim a0 = Math.Atan2(y1 - cy, x1 - cx), a1 = Math.Atan2(y2 - cy, x2 - cx)
                ' Kaar on vastupäeva A0 → A1; päripäeva kaarel vahetatakse otsad.
                plate.Contour.Add(If(v.Bulge > 0, DrawSegment.Arc(cx, cy, radius, a0, a1), DrawSegment.Arc(cx, cy, radius, a1, a0)))
            End If
        Next
        plate.Width = (shape.MaxX - shape.MinX) * s
        plate.Height = (shape.MaxY - shape.MinY) * s
        ' Poldid: samakeskse ringide rühm (polt, keere, mutter) → ava = poldi läbimõõt + kliirens. Üksik ring on ava ise.
        Dim inside = CirclesInside(circles, shape)
        Dim used As New HashSet(Of Integer)
        Dim tolerance = 0.002 * Math.Max(shape.MaxX - shape.MinX, shape.MaxY - shape.MinY)
        Dim boltNotes As New List(Of String)
        For i = 0 To inside.Count - 1
            If used.Contains(i) Then Continue For
            Dim members As New List(Of Double)
            For j = i To inside.Count - 1
                If used.Contains(j) Then Continue For
                If Math.Abs(inside(j).X - inside(i).X) <= tolerance AndAlso Math.Abs(inside(j).Y - inside(i).Y) <= tolerance Then
                    used.Add(j)
                    members.Add(2 * inside(j).R * s)
                End If
            Next
            members = members.Distinct().OrderBy(Function(d) d).ToList()
            Dim diameter As Double
            If members.Count = 1 Then
                diameter = members(0)
            Else
                Dim largest = members.Max()
                Dim bolt = members.Where(Function(d) d < largest - 0.01 AndAlso BoltSizes.Any(Function(b) Math.Abs(b - d) <= 0.05)).DefaultIfEmpty(Double.NaN).Min()
                If Double.IsNaN(bolt) Then bolt = members(If(members.Count >= 3, 1, 0))
                diameter = Math.Round(bolt, 1) + boltClearance
                Dim note = "M" & Fmt(Math.Round(bolt, 1)) & " → ava ⌀" & Fmt(diameter)
                If Not boltNotes.Contains(note) Then boltNotes.Add(note)
            End If
            plate.Holes.Add(New FlatBlank.Hole With {.X = (inside(i).X - ox) * s, .Y = (inside(i).Y - oy) * s, .Diameter = diameter})
        Next
        ' Joonis on sageli 0,1–0,2 mm ebatäpne (249,87 vs 250): kontuur ja avade asukohad viite mõõduks (avade läbimõõt jääb).
        Dim targetW = If(plate.Width >= plate.Height, sample.A, sample.B), targetH = If(plate.Width >= plate.Height, sample.B, sample.A)
        Dim kx = targetW / plate.Width, ky = targetH / plate.Height
        If Math.Abs(kx - 1) < 0.02 AndAlso Math.Abs(ky - 1) < 0.02 AndAlso (Math.Abs(kx - 1) > 0.0000001 OrElse Math.Abs(ky - 1) > 0.0000001) Then
            If Math.Abs(targetW - plate.Width) > 0.3 OrElse Math.Abs(targetH - plate.Height) > 0.3 Then
                plate.Notes.Add("Joonisel " & Fmt(plate.Width) & " × " & Fmt(plate.Height) & " mm, viite järgi " & Fmt(targetW) & " × " & Fmt(targetH) & " mm: kontuur viidi viite mõõtu.")
            End If
            Dim k = (kx + ky) / 2
            For i = 0 To plate.Contour.Count - 1
                Dim g = plate.Contour(i)
                plate.Contour(i) = If(g.IsArc, DrawSegment.Arc(g.CX * kx, g.CY * ky, g.R * k, g.A0, g.A1), DrawSegment.Line(g.X1 * kx, g.Y1 * ky, g.X2 * kx, g.Y2 * ky))
            Next
            For Each hole In plate.Holes
                hole.X *= kx : hole.Y *= ky
            Next
            plate.Width = targetW : plate.Height = targetH
        End If
        If boltNotes.Count > 0 Then plate.Notes.Add("Poldid: " & String.Join(", ", boltNotes) & " (polt + " & Fmt(boltClearance) & " mm).")
        If plate.Holes.Count = 0 Then plate.Notes.Add("Pealtvaates avasid ei ole.")
        plate.Notes.Add("Pealtvaade mõõtkavaga 1:" & Fmt(1 / s) & " (" & matched.View & ").")
        Return plate
    End Function

    Private Shared Function PlateSignature(plate As LeaderPlate) As String
        Dim holes = plate.Holes.Select(Function(h) Math.Round(h.X).ToString(CultureInfo.InvariantCulture) & "," & Math.Round(h.Y).ToString(CultureInfo.InvariantCulture) & "," & Fmt(h.Diameter)).OrderBy(Function(x) x)
        Return Fmt(Math.Round(plate.Width)) & "x" & Fmt(Math.Round(plate.Height)) & "t" & Fmt(plate.Thickness) & "|" & String.Join(";", holes)
    End Function

    ''' <summary>Salvestab valitud plaadid lõike-DXF-idena kaustadesse &lt;paksus&gt;mm/. Olemasolevaid faile üle ei kirjutata.</summary>
    Public Function Export(folder As String, prefix As String, Optional includeQuantity As Boolean = True) As List(Of String)
        Dim written As New List(Of String)
        prefix = If(prefix, "").Trim()
        For Each plate In Plates.Where(Function(p) p.Include)
            Dim problem = Drawing.NameProblem(Drawing.CleanName(If(plate.Name, "").Trim()))
            If problem IsNot Nothing Then Throw New ArgumentException("Plaadi nimi '" & plate.Name & "' ei sobi: " & problem)
            If plate.Quantity < 1 Then Throw New ArgumentException("Plaadi " & plate.Name & " kogus peab olema vähemalt 1.")
        Next
        For Each plate In Plates.Where(Function(p) p.Include)
            Dim stem = Drawing.CleanName(prefix & plate.Name.Trim() & If(includeQuantity, "_" & plate.Quantity.ToString(CultureInfo.InvariantCulture) & "TK", ""))
            Dim target = Path.Combine(folder, Fmt(plate.Thickness) & "mm", stem & ".dxf")
            If File.Exists(target) Then Throw New IOException("Fail on juba olemas: " & target)
            Directory.CreateDirectory(Path.GetDirectoryName(target))
            Dim document As New netDxf.DxfDocument(netDxf.Header.DxfVersion.AutoCad2000)
            document.DrawingVariables.InsUnits = netDxf.Units.DrawingUnits.Millimeters
            For Each segment In plate.Contour
                If segment.IsArc Then
                    document.Entities.Add(New netDxf.Entities.Arc(New netDxf.Vector2(segment.CX, segment.CY), segment.R, segment.A0 * 180 / Math.PI, segment.A1 * 180 / Math.PI))
                Else
                    document.Entities.Add(New netDxf.Entities.Line(New netDxf.Vector2(segment.X1, segment.Y1), New netDxf.Vector2(segment.X2, segment.Y2)))
                End If
            Next
            For Each hole In plate.Holes
                document.Entities.Add(New netDxf.Entities.Circle(New netDxf.Vector2(hole.X, hole.Y), hole.Diameter / 2))
            Next
            Using stream As New FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None)
                If Not document.Save(stream) Then Throw New IOException("DXF-i salvestamine ebaõnnestus: " & target)
            End Using
            written.Add(target)
        Next
        Return written
    End Function
End Class
