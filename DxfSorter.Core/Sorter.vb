Imports System.Globalization
Imports System.IO
Imports System.Text
Imports System.Text.RegularExpressions

Public Enum DrawingMode
    ' Infotekstid PART_NAME=… QUANTITY=… THICKNESS=…
    PartName = 0
    ' Positsioonitabel: Pos N - N tk, S=paksus veerupäises
    PositionTable = 1
    ' Silte pole (nt pilt, PDF, üksik kliendijoonis): suletud väliskontuurid + augud, nimi ja paksus failinimest või operaatorilt
    Unlabelled = 2
End Enum

Public Class Part
    Public Const ReadyStatus As String = "Valmis"
    Public Const ManualStatus As String = "Valmis (käsitsi valitud)"
    ' Sildita joonise detail ootab operaatori kinnitust (Drawing.ConfirmPart): paksus ja kogus tabelist või failinimest.
    Public Const ConfirmStatus As String = "Kinnita paksus ja kogus"
    ' Sildita joonise detail (Drawing.Mode = Unlabelled): Label puudub, nimi failinimest.
    Public Property IsUnlabelled As Boolean
    Public Property Name As String
    ' Algne nimi, kui keelatud märgid asendati (nt 02/21 -> 02-21); muidu Nothing.
    Public Property OriginalName As String
    Public Property Quantity As Integer
    ' Nothing = paksus puudub (detail salvestatakse kausta "Paksuseta"; paksust ei valita vaikimisi).
    Public Property Thickness As String
    Public Property Status As String = ReadyStatus
    ' Detail on salvestamiseks valmis (automaatselt tuvastatud või kontuur käsitsi valitud).
    Public ReadOnly Property IsReady As Boolean
        Get
            Return Status = ReadyStatus OrElse Status = ManualStatus
        End Get
    End Property
    ' Tuvastus jäi segaseks (seos on ebaselge, mitu infotekst kontuuris, kontuuri ei leitud, kontuurid kattuvad): operaator saab kontuuri
    ' valida (Drawing.ChooseContourAt).
    Public Property NeedsContourChoice As Boolean
    ' Detaili kontuur valiti käsitsi (Drawing.ChooseContourAt).
    Public Property ContourChosenManually As Boolean
    ' Sildi asukoht joonisel (maailmakoordinaadid); NaN, kui sildi koordinaat on vigane.
    Public Property LabelX As Double = Double.NaN
    Public Property LabelY As Double = Double.NaN
    ' Märkus, kui automaatne valik tugines eeldusele (nt silt augus: valiti ümbritsev väliskontuur); muidu Nothing.
    Public Property Note As String
    Friend Property QuantityFromOperator As Boolean
    Friend Property ThicknessFromOperator As Boolean
    Friend Property Label As Entity
    Friend Property Geometry As New List(Of Entity)
    Friend Property Bounds As Box
    Public ReadOnly Property EntityCount As Integer
        Get
            Return Geometry.Count
        End Get
    End Property
End Class

Friend Structure Pair
    Public Code As Integer
    Public Value As String
    Public Sub New(c As Integer, v As String)
        Code = c : Value = v
    End Sub
End Structure

Friend Structure Point
    Public X As Double
    Public Y As Double
    Public Sub New(a As Double, b As Double)
        X = a : Y = b
    End Sub
End Structure

Friend Class Box
    Public MinX As Double = Double.PositiveInfinity
    Public MinY As Double = Double.PositiveInfinity
    Public MaxX As Double = Double.NegativeInfinity
    Public MaxY As Double = Double.NegativeInfinity
    Public Sub Add(p As Point)
        MinX = Math.Min(MinX, p.X) : MinY = Math.Min(MinY, p.Y)
        MaxX = Math.Max(MaxX, p.X) : MaxY = Math.Max(MaxY, p.Y)
    End Sub
    Public Sub Add(b As Box)
        Add(New Point(b.MinX, b.MinY)) : Add(New Point(b.MaxX, b.MaxY))
    End Sub
    Public Function Contains(p As Point) As Boolean
        Return p.X >= MinX - 0.01 AndAlso p.X <= MaxX + 0.01 AndAlso p.Y >= MinY - 0.01 AndAlso p.Y <= MaxY + 0.01
    End Function
    Public Function Contains(b As Box) As Boolean
        Return Contains(New Point(b.MinX, b.MinY)) AndAlso Contains(New Point(b.MaxX, b.MaxY))
    End Function
    Public Function Intersects(b As Box) As Boolean
        Return b.MinX <= MaxX + 0.01 AndAlso b.MaxX >= MinX - 0.01 AndAlso b.MinY <= MaxY + 0.01 AndAlso b.MaxY >= MinY - 0.01
    End Function
    Public ReadOnly Property Area As Double
        Get
            Return (MaxX - MinX) * (MaxY - MinY)
        End Get
    End Property
End Class

Friend Class Entity
    Public Data As New List(Of Pair)
    Public ReadOnly Property Kind As String
        Get
            Return Data(0).Value.Trim()
        End Get
    End Property
    ' Tsükkel LINQ-i asemel: objekti väärtust loetakse väga sageli (sadu tuhandeid kordi suurel joonisel).
    Public Function Value(code As Integer, Optional fallback As String = "") As String
        For i = 0 To Data.Count - 1
            If Data(i).Code = code Then Return Data(i).Value
        Next
        Return fallback
    End Function
    Public Function Number(code As Integer, Optional fallback As Double = 0) As Double
        For i = 0 To Data.Count - 1
            If Data(i).Code = code Then Return Double.Parse(Data(i).Value, CultureInfo.InvariantCulture)
        Next
        Return fallback
    End Function
    Public ReadOnly Property Position As Point
        Get
            Return New Point(Number(10), Number(20))
        End Get
    End Property
    Public Function Ends() As List(Of Point)
        Select Case Kind
            Case "LINE"
                Return New List(Of Point) From {Position, New Point(Number(11), Number(21))}
            Case "ARC"
                Return New List(Of Point) From {ArcPoint(Number(50)), ArcPoint(Number(51))}
            Case "LWPOLYLINE"
                Return Vertices()
            Case Else
                Return New List(Of Point)
        End Select
    End Function
    Private Function ArcPoint(angle As Double) As Point
        Dim a = angle * Math.PI / 180
        Return New Point(Number(10) + Number(40) * Math.Cos(a), Number(20) + Number(40) * Math.Sin(a))
    End Function
    Private Function Vertices() As List(Of Point)
        Dim result As New List(Of Point)
        For i = 0 To Data.Count - 2
            If Data(i).Code = 10 AndAlso Data(i + 1).Code = 20 Then
                result.Add(New Point(Double.Parse(Data(i).Value, CultureInfo.InvariantCulture), Double.Parse(Data(i + 1).Value, CultureInfo.InvariantCulture)))
            End If
        Next
        Return result
    End Function
    Public Function CadVertices() As List(Of netDxf.Entities.Polyline2DVertex)
        Dim result As New List(Of netDxf.Entities.Polyline2DVertex)
        Dim defaultWidth = Number(43)
        For i = 0 To Data.Count - 1
            If Data(i).Code <> 10 Then Continue For
            Dim x = Double.Parse(Data(i).Value, CultureInfo.InvariantCulture), y = 0.0
            Dim bulge = 0.0, startWidth = defaultWidth, endWidth = defaultWidth
            Dim j = i + 1
            While j < Data.Count AndAlso Data(j).Code <> 10
                Select Case Data(j).Code
                    Case 20 : y = Double.Parse(Data(j).Value, CultureInfo.InvariantCulture)
                    Case 42 : bulge = Double.Parse(Data(j).Value, CultureInfo.InvariantCulture)
                    Case 40 : startWidth = Double.Parse(Data(j).Value, CultureInfo.InvariantCulture)
                    Case 41 : endWidth = Double.Parse(Data(j).Value, CultureInfo.InvariantCulture)
                End Select
                j += 1
            End While
            result.Add(New netDxf.Entities.Polyline2DVertex(x, y, bulge) With {.StartWidth = startWidth, .EndWidth = endWidth})
        Next
        Return result
    End Function
    Private Sub AddPolylineBounds(b As Box)
        Dim vertices = CadVertices().Select(Function(v) (Position:=New Point(v.Position.X, v.Position.Y), Bulge:=v.Bulge)).ToList()
        For Each vertex In vertices : b.Add(vertex.Position) : Next
        Dim segmentCount = If((CInt(Number(70)) And 1) = 1, vertices.Count, vertices.Count - 1)
        For i = 0 To segmentCount - 1
            Dim a = vertices(i), finish = vertices((i + 1) Mod vertices.Count).Position
            If Math.Abs(a.Bulge) < 0.0000000001 Then Continue For
            Dim dx = finish.X - a.Position.X, dy = finish.Y - a.Position.Y
            Dim offset = (1 - a.Bulge * a.Bulge) / (4 * a.Bulge)
            Dim center As New Point((a.Position.X + finish.X) / 2 - dy * offset, (a.Position.Y + finish.Y) / 2 + dx * offset)
            Dim radius = Math.Sqrt(dx * dx + dy * dy) * (1 + a.Bulge * a.Bulge) / (4 * Math.Abs(a.Bulge))
            Dim start = If(a.Bulge > 0, a.Position, finish)
            Dim startAngle = Math.Atan2(start.Y - center.Y, start.X - center.X)
            Dim sweep = 4 * Math.Atan(Math.Abs(a.Bulge))
            For Each angle In {0.0, Math.PI / 2, Math.PI, Math.PI * 1.5}
                Dim relative = (angle - startAngle + 4 * Math.PI) Mod (2 * Math.PI)
                If relative <= sweep + 0.000000001 Then b.Add(New Point(center.X + radius * Math.Cos(angle), center.Y + radius * Math.Sin(angle)))
            Next
        Next
    End Sub

    Public Function Bounds() As Box
        Dim b As New Box
        Select Case Kind
            Case "LINE"
                For Each p In Ends() : b.Add(p) : Next
            Case "LWPOLYLINE"
                AddPolylineBounds(b)
            Case "CIRCLE"
                b.Add(New Point(Number(10) - Number(40), Number(20) - Number(40)))
                b.Add(New Point(Number(10) + Number(40), Number(20) + Number(40)))
            Case "ARC"
                For Each p In Ends() : b.Add(p) : Next
                Dim start = Number(50), sweep = (Number(51) - start + 360) Mod 360
                For Each a In {0.0, 90.0, 180.0, 270.0}
                    If (a - start + 360) Mod 360 <= sweep Then b.Add(ArcPoint(a))
                Next
        End Select
        Return b
    End Function

    ' Paberiruumi objekt (67 = 1). AutoCAD kirjutab 16-bitised täisarvud tühikutega ("     1"), seepärast Trim.
    Public ReadOnly Property InPaperSpace As Boolean
        Get
            Return Value(67).Trim() = "1"
        End Get
    End Property
    Public ReadOnly Property Layer As String
        Get
            Return Value(8, "0")
        End Get
    End Property
    ' LINE/ARC/CIRCLE/LWPOLYLINE, mida see programm ei oska lugeda: kõver lõik (bulge) või kaldtasand (extrusion).
    Public Function HasUnsupportedShape() As Boolean
        Return Data.Any(Function(p) p.Code = 42 AndAlso Math.Abs(Double.Parse(p.Value, CultureInfo.InvariantCulture)) > 0) OrElse Math.Abs(Number(210)) > 0.000001 OrElse Math.Abs(Number(220)) > 0.000001 OrElse Math.Abs(Number(230, 1) - 1) > 0.000001
    End Function
    ' Ainult kaldtasand (extrusion); kaarega polüjoon on lubatud (sildita režiim).
    Public Function HasNonPlanarShape() As Boolean
        Return Math.Abs(Number(210)) > 0.000001 OrElse Math.Abs(Number(220)) > 0.000001 OrElse Math.Abs(Number(230, 1) - 1) > 0.000001
    End Function
    ' Objekti punktid (grupikoodid 10..18 koos 20..28-ga): toetamata objekti asukoha leidmiseks. Ei ole asukohad: ELLIPSE peatelje
    ' suhteline vektor (11), SPLINE puutujad (12, 13), VIEWPORT-i lisapunktid ja HATCH-i esimene punkt (kõrgus, alati 0,0). IMAGE ja WIPEOUT:
    ' ainult sisestuspunkt (10), sest 11/12 on piksli U/V vektor, 13 suurus pikslites ja 14 lõikepunktid pikslites. XLINE ja RAY: ainult
    ' alguspunkt (10), sest 11 on suunavektor.
    Public Function PointList() As List(Of Point)
        Dim result As New List(Of Point)
        Dim lastCode = If({"ELLIPSE", "VIEWPORT", "IMAGE", "WIPEOUT", "XLINE", "RAY"}.Contains(Kind), 10, If(Kind = "SPLINE", 11, 18))
        Dim skipFirst = Kind = "HATCH"
        For i = 0 To Data.Count - 2
            Dim x, y As Double
            If Data(i).Code >= 10 AndAlso Data(i).Code <= lastCode AndAlso Data(i + 1).Code = Data(i).Code + 10 AndAlso Double.TryParse(Data(i).Value, NumberStyles.Float, CultureInfo.InvariantCulture, x) AndAlso Double.TryParse(Data(i + 1).Value, NumberStyles.Float, CultureInfo.InvariantCulture, y) Then
                If skipFirst Then skipFirst = False Else result.Add(New Point(x, y))
            End If
        Next
        Return result
    End Function
    ' Bounds() maailmakoordinaatides: tavalise normaali (0,0,1) korral muutmata, muidu AutoCADi suvalise telje algoritmi järgi.
    Public Function WcsBounds() As Box
        Dim b = Bounds()
        Dim nx = Number(210), ny = Number(220), nz = Number(230, 1)
        Dim length = Math.Sqrt(nx * nx + ny * ny + nz * nz)
        If Kind = "LINE" OrElse b.MinX > b.MaxX OrElse length < 0.000001 OrElse (Math.Abs(nx) < 0.000001 AndAlso Math.Abs(ny) < 0.000001 AndAlso nz > 0) Then Return b
        nx /= length : ny /= length : nz /= length
        Dim small = Math.Abs(nx) < 1 / 64 AndAlso Math.Abs(ny) < 1 / 64
        Dim axX = If(small, nz, -ny), axY = If(small, 0.0, nx), axZ = If(small, -nx, 0.0)
        Dim axLength = Math.Sqrt(axX * axX + axY * axY + axZ * axZ)
        axX /= axLength : axY /= axLength : axZ /= axLength
        Dim ayX = ny * axZ - nz * axY, ayY = nz * axX - nx * axZ
        Dim z = If(Kind = "LWPOLYLINE", Number(38), Number(30))
        Dim result As New Box
        For Each x In {b.MinX, b.MaxX}
            For Each y In {b.MinY, b.MaxY}
                result.Add(New Point(x * axX + y * ayX + z * nx, x * axY + y * ayY + z * ny))
            Next
        Next
        Return result
    End Function
End Class

' Mudeliruumi objekt, mida see programm ei oska lugeda (SPLINE, INSERT, DIMENSION, kõver polüjoon, kaldtasand jne).
' See ei lükka enam kogu joonist tagasi: mõjutab ainult detaili, mille kasti ta satub.
Friend Class UnsupportedObject
    Public Description As String
    Public Layer As String
    Private points As New List(Of Point)
    Private extent As Box
    ' Nothing, kui objekti asukohta ei saa tuvastada.
    Public Shared Function Create(e As Entity) As UnsupportedObject
        Dim result As New UnsupportedObject With {.Description = e.Kind, .Layer = e.Layer}
        If {"LINE", "ARC", "CIRCLE", "LWPOLYLINE"}.Contains(e.Kind) Then
            result.extent = e.WcsBounds()
            If result.extent.MinX > result.extent.MaxX Then Return Nothing
            result.Description &= If(e.Data.Any(Function(p) p.Code = 42 AndAlso Math.Abs(Double.Parse(p.Value, CultureInfo.InvariantCulture)) > 0), " (kõver lõik)", " (kaldtasand)")
        Else
            result.points = e.PointList()
            If result.points.Count = 0 Then Return Nothing
        End If
        Return result
    End Function
    ' Tavalised objektid satuvad kasti punkti järgi, kuju poolest toetamata LINE/ARC/CIRCLE/LWPOLYLINE kasti ristumise järgi.
    Public Function Touches(b As Box) As Boolean
        Return If(extent IsNot Nothing, extent.Intersects(b), points.Any(Function(p) b.Contains(p)))
    End Function
    Public Function Covers(p As Point) As Boolean
        Return extent IsNot Nothing AndAlso extent.Contains(p)
    End Function
End Class

Public Partial Class Drawing
    Private ReadOnly pairs As List(Of Pair)
    Private ReadOnly sourceBytes As Byte()
    Private ReadOnly entities As New List(Of Entity)
    Private ReadOnly firstEntity As Integer
    Private ReadOnly endEntity As Integer
    Public ReadOnly Property Parts As New List(Of Part)
    Public ReadOnly Property Warnings As New List(Of String)
    ' Kuidas detailid leiti (vt DrawingMode). Määratakse Analyze-s.
    Public Property Mode As DrawingMode

    Public Sub New(path As String)
        Me.New(path, Nothing)
    End Sub

    Public Shared Function FromSource(path As String, originalFile As String) As Drawing
        Return New Drawing(path, originalFile)
    End Function

    Private Sub New(path As String, originalFile As String)
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance)
        SourceFile = path
        Me.OriginalFile = originalFile
        Dim bytes = ConvertToAsciiDxf(path, ReadInputBytes(path))
        sourceBytes = bytes
        If bytes.Length >= 2 AndAlso ((bytes(0) = &HFF AndAlso bytes(1) = &HFE) OrElse (bytes(0) = &HFE AndAlso bytes(1) = &HFF)) Then Throw New InvalidDataException("DXF on UTF-16 kodeeringus, seda ei toetata. Salvesta joonis ASCII DXF-ina.")
        Dim header = Encoding.ASCII.GetString(bytes.Take(4096).ToArray())
        Dim version = Regex.Match(header, "AC(\d{4})")
        Dim isUnicode = version.Success AndAlso Integer.Parse(version.Groups(1).Value, CultureInfo.InvariantCulture) >= 1021
        Dim text = DecodeText(bytes, isUnicode, sourceBytes)
        Dim lines = If(text.Contains(vbLf), text.Replace(vbCr, ""), text.Replace(vbCr, vbLf)).Split(ChrW(10))
        Dim count = lines.Length
        While count > 0 AndAlso lines(count - 1).Trim().Trim(ChrW(26), ChrW(0)) = "" : count -= 1 : End While
        ' Struktuurikontroll (DxfStructureCheck) asendab paaritu reaarvu keelu: loetakse kuni 0/EOF-ini, poolik fail antakse kohe tagasi.
        count = DxfStructureCheck.UsableLineCount(lines, count)
        pairs = New List(Of Pair)
        For i = 0 To count - 1 Step 2
            Dim code As Integer
            If Not Integer.TryParse(lines(i).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, code) Then Throw New InvalidDataException($"Vigane DXF: rida {i + 1} ei ole grupikood ('{Shorten(lines(i))}'). Fail on vigane või binaarne.")
            pairs.Add(New Pair(code, lines(i + 1)))
        Next
        firstEntity = -1 : endEntity = -1
        For i = 1 To pairs.Count - 1
            If pairs(i).Code = 2 AndAlso pairs(i).Value.Trim() = "ENTITIES" AndAlso pairs(i - 1).Value.Trim() = "SECTION" Then firstEntity = i + 1
            If firstEntity >= 0 AndAlso i >= firstEntity AndAlso pairs(i).Code = 0 AndAlso pairs(i).Value.Trim() = "ENDSEC" Then
                endEntity = i : Exit For
            End If
        Next
        If firstEntity < 0 OrElse endEntity < 0 Then Throw New InvalidDataException("DXF-is puudub ENTITIES sektsioon.")
        Dim current As Entity = Nothing
        For i = firstEntity To endEntity - 1
            If pairs(i).Code = 0 Then
                current = New Entity : entities.Add(current)
            End If
            If current Is Nothing Then Throw New InvalidDataException("Vigane ENTITIES sektsioon.")
            current.Data.Add(pairs(i))
        Next
        Try
            Analyze()
        Catch ex As OverflowException
            ' Ebareaalselt suur või vigane koordinaat (rikutud fail): arvutus ei mahu arvuvahemikku, joonis lükatakse selge teatega tagasi.
            Throw New InvalidDataException("Joonisel on ebareaalselt suur või vigane koordinaat (üle 9E16); fail on tõenäoliselt rikutud. Salvesta joonis CAD-programmis uuesti (DXF või DWG).", ex)
        End Try
        CheckPartNames()
        ReportMissingThickness()
    End Sub

    Friend Shared Function ReadInputBytes(path As String) As Byte()
        Try
            ' CAD programs may keep a writable handle open while allowing reads.
            ' The reader must also allow that existing handle's write access.
            Using input As New FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite Or FileShare.Delete)
                Dim initialLength = input.Length
                Dim initialWrite = File.GetLastWriteTimeUtc(path)
                Using snapshot As New MemoryStream()
                    input.CopyTo(snapshot)
                    If input.Length <> initialLength OrElse snapshot.Length <> initialLength OrElse File.GetLastWriteTimeUtc(path) <> initialWrite Then
                        Throw New IOException("DXF-fail muutus lugemise ajal. Oota salvestamise lõppu ja vali joonis uuesti.")
                    End If
                    Return snapshot.ToArray()
                End Using
            End Using
        Catch ex As IOException When (ex.HResult And &HFFFF) = 32 OrElse (ex.HResult And &HFFFF) = 33
            Throw New IOException("DXF-fail on teises programmis lukustatud: " & System.IO.Path.GetFileName(path) & ". Sulge joonis seda kasutavas programmis ja proovi uuesti.", ex)
        End Try
    End Function

    Public Shared Function PlainText(raw As String) As String
        Dim decoded = Regex.Replace(raw, "\\U\+([0-9a-fA-F]{4})", Function(m) ChrW(Convert.ToInt32(m.Groups(1).Value, 16)).ToString())
        Dim s = decoded.Replace("\P", vbLf).Replace("\~", " ")
        s = Regex.Replace(s, "\\[A-Za-z][^;\\{}\r\n]*;", "")
        s = Regex.Replace(s, "\\[LlOoKk]", "")
        Return s.Replace("{", "").Replace("}", "").Normalize(NormalizationForm.FormC)
    End Function
    Private Sub Analyze()
        ' Paberiruumi (paigutuse) tekst ei ole detaili silt: see jäetakse vahele (kokkuvõte CountSkippedObjects).
        Dim modelTexts = entities.Where(Function(e) {"TEXT", "MTEXT"}.Contains(e.Kind) AndAlso Not e.InPaperSpace).ToList()
        If Not modelTexts.Any(Function(e) EntityText(e).Contains("PART_NAME", StringComparison.OrdinalIgnoreCase)) Then
            AnalyzePositionDrawing()
            Return
        End If
        Mode = DrawingMode.PartName
        If modelTexts.Any(Function(e) Not EntityText(e).Contains("PART_NAME", StringComparison.OrdinalIgnoreCase) AndAlso PositionPattern.IsMatch(EntityText(e))) Then Throw New InvalidDataException("Joonisel on korraga PART_NAME- ja positsioonimärked. Osalise ekspordi vältimiseks eralda need joonised enne töötlemist.")
        For Each e In modelTexts
            Dim text = PlainText(String.Concat(e.Data.Where(Function(item) item.Code = 1 OrElse item.Code = 3).Select(Function(item) item.Value)))
            If Not text.Contains("PART_NAME", StringComparison.OrdinalIgnoreCase) Then Continue For
            Dim name = Regex.Match(text, "PART_NAME[ \t]*=[ \t]*([^\r\n]+)", RegexOptions.IgnoreCase)
            Dim p As New Part With {.Name = name.Groups(1).Value.Trim(), .Label = e}
            Dim q As Integer
            Dim thickness As String = Nothing
            If Not name.Success OrElse p.Name = "" OrElse Not TryParseQuantity(text, q) Then
                p.Status = "Puudulik nimi või kogus"
            ElseIf Not TryParseThickness(text, thickness) Then
                ' Paksuse märge on olemas, kuid vigane või vastuoluline (THICKNESS=0, THICKNESS=abc, PAKSUS=5 ja THICKNESS=6): vaikimisi paksust ei panda.
                p.Quantity = q : p.Status = "Paksus on vigane või vastuoluline"
            Else
                ' Paksuse puudumisel ei valita midagi (J6): detail salvestatakse kausta "Paksuseta".
                p.Quantity = q : p.Thickness = thickness
            End If
            Parts.Add(p)
        Next
        For Each duplicate In Parts.GroupBy(Function(p) p.Name & ":" & p.Thickness, StringComparer.OrdinalIgnoreCase).Where(Function(g) g.Count() > 1)
            Warnings.Add("Korduv detail " & duplicate.First().Name & ": salvestatakse eraldi failid (_joonis2 jne); koguseid ei liideta.")
        Next
        If Parts.Count = 0 Then Throw New InvalidDataException("Ei leitud PART_NAME / QUANTITY / THICKNESS infotekste.")
        Dim geometry = UsableGeometry(entities.Where(Function(e) {"LINE", "ARC", "CIRCLE", "LWPOLYLINE"}.Contains(e.Kind) AndAlso Not e.InPaperSpace AndAlso Not e.HasUnsupportedShape()))
        ' Paberiruumi (67=1) objektid ning mõõdud ja viited (ka detaili kastis) jäetakse vahele hoiatusega. Muu toetamata objekt ei lükka
        ' kogu joonist tagasi: geomeetriat kandev objekt mõjutab ainult detaili, mille kasti ta satub.
        Dim unsupported As New List(Of UnsupportedObject)
        unsupportedObjects = unsupported
        displayGeometry = geometry
        Dim unlocated As New List(Of String)
        CountSkippedObjects()
        For Each e In entities.Where(Function(x) Not x.InPaperSpace AndAlso x.Kind <> "SEQEND" AndAlso Not {"TEXT", "MTEXT"}.Contains(x.Kind) AndAlso Not IsAnnotation(x) AndAlso Not ({"LINE", "ARC", "CIRCLE", "LWPOLYLINE"}.Contains(x.Kind) AndAlso Not x.HasUnsupportedShape()) AndAlso Not HiddenLayerObject(x))
            Dim item = UnsupportedObject.Create(e)
            If item Is Nothing Then
                Dim description = e.Kind & " kihil '" & e.Layer & "'"
                If Not unlocated.Contains(description) Then unlocated.Add(description)
            Else
                unsupported.Add(item)
            End If
        Next
        ' Objekti, mille asukohta ei saa tuvastada, ei saa ühegi detailiga siduda: ükski detail ei ole kindel, kuid joonist tervikuna tagasi ei lükata.
        If unlocated.Count > 0 Then
            For Each p In Parts.Where(Function(x) x.Status = "Valmis")
                p.Status = "Joonisel on toetamata objekt, mille asukohta ei saa tuvastada: " & String.Join("; ", unlocated) & ". Ekspordi tasapinnaliste LINE/ARC/CIRCLE objektidena"
            Next
        End If
        ReportSkipped()
        Dim groups = GroupByEndpoints(geometry)
        Dim boxes = GroupBoxes(groups)
        Dim named As New HashSet(Of UnsupportedObject)
        ' Sildi positsioon arvutatakse korra (Position parsib tekstist, varem iga detaili x rühma kohta) ja
        ' ruudustikud leiavad sildi/kasti naabrid ilma kõiki detaile x rühmi läbi käimata (varem O(n²)).
        ' Vigase koordinaadiga silt (mittenumbriline väärtus) ei kuulu ühtegi kasti ega lükka kogu joonist tagasi.
        Dim labelPositions = Parts.Select(Function(x) LabelPoint(x.Label)).ToList()
        Dim labelGrid As New PointGrid(labelPositions)
        Dim cornerGrid As New PointGrid(boxes.Select(Function(b) New Point(b.MinX, b.MinY)).ToList())
        Dim groupsAround = labelPositions.Select(Function(position) New List(Of Integer)).ToList()
        For i = 0 To groups.Count - 1
            If Not (boxes(i).Area > 0) Then Continue For
            For Each k In labelGrid.Near(boxes(i))
                If boxes(i).Contains(labelPositions(k)) Then groupsAround(k).Add(i)
            Next
        Next
        ' Kokkupuutuvad detailid (TouchingParts): mitu silti on sama väikseima rühma kastis.
        Dim smallestCount(boxes.Count - 1) As Integer
        For k = 0 To Parts.Count - 1
            Dim smallest = -1
            For Each i In groupsAround(k)
                If smallest < 0 OrElse boxes(i).Area < boxes(smallest).Area Then smallest = i
            Next
            If smallest >= 0 Then smallestCount(smallest) += 1
        Next
        ' Silt seotakse kontuuriga suletud kontuuride pesastuse järgi (vt LabelLinker): kindel seos või veaolek, mitte vaikselt vale detail.
        Dim linker As New LabelLinker(groups, boxes, cornerGrid, labelPositions, groupsAround)
        contourGroups = groups : contourBoxes = boxes : contourLinker = linker : contourCorners = cornerGrid
        For k = 0 To Parts.Count - 1
            Parts(k).LabelX = labelPositions(k).X : Parts(k).LabelY = labelPositions(k).Y
        Next
        For k = 0 To Parts.Count - 1
            Dim p = Parts(k), position = labelPositions(k)
            If p.Status <> "Valmis" Then Continue For
            If linker.ContourCount(k) = 0 Then
                Dim covering = unsupported.Where(Function(u) u.Covers(position)).ToList()
                named.UnionWith(covering)
                If covering.Count > 0 Then
                    p.Status = "Detaili kontuur on toetamata objekt: " & Describe(covering)
                Else
                    p.Status = "Infoteksti ümber ei leitud kontuuri" : p.NeedsContourChoice = True
                End If
                Continue For
            End If
            Dim problem As String = Nothing, holeLabel As Boolean
            Dim selected = linker.Choose(k, holeLabel, problem)
            If selected < 0 Then
                p.Status = problem : p.NeedsContourChoice = True : Continue For
            End If
            If Not linker.IsClosedGroup(selected) AndAlso Not NoteTouching(selected, smallestCount(selected), p.Name) Then
                Warnings.Add(p.Name & ": välimisel kontuuril on lahtine ots või harunev ühendus. Kontrolli seda CAD-programmis enne lõikamist.")
            End If
            p.Bounds = boxes(selected)
            If labelGrid.Near(p.Bounds).Where(Function(m) p.Bounds.Contains(labelPositions(m))).Count() <> 1 Then
                p.Status = "Kontuuri sees on mitu infoteksti" : p.NeedsContourChoice = True : Continue For
            End If
            Dim inside = unsupported.Where(Function(u) u.Touches(p.Bounds)).ToList()
            If inside.Count > 0 Then
                p.Status = "Detaili kastis on toetamata objekt: " & Describe(inside) : Continue For
            End If
            If holeLabel Then
                p.Note = "silt asub augus, detailiks valiti ümbritsev väliskontuur"
                Warnings.Add(p.Name & ": silt asub augus, detailiks valiti ümbritsev väliskontuur. Kontrolli seda CAD-programmis enne lõikamist.")
            End If
            For Each i In cornerGrid.Near(p.Bounds).Where(Function(m) p.Bounds.Contains(boxes(m))).OrderBy(Function(m) m)
                p.Geometry.AddRange(groups(i))
            Next
        Next
        ReportTouching()
        ReportSkippedByPart()
        Dim ignored = unsupported.Where(Function(u) Not named.Contains(u) AndAlso Not Parts.Any(Function(p) p.Bounds IsNot Nothing AndAlso u.Touches(p.Bounds))).ToList()
        If ignored.Count > 0 Then Warnings.Add("Toetamata objektid jäeti vahele, sest nad ei asu ühegi detaili kastis: " & Describe(ignored) & ".")
        Dim owners As New Dictionary(Of Entity, List(Of Part))
        For Each p In Parts.Where(Function(x) x.Status = "Valmis")
            For Each e In p.Geometry
                If Not owners.ContainsKey(e) Then owners(e) = New List(Of Part)
                owners(e).Add(p)
            Next
        Next
        For Each entry In owners.Where(Function(k) k.Value.Count > 1)
            For Each p In entry.Value : p.Status = "Kontuur kattub teise detailiga" : p.NeedsContourChoice = True : Next
        Next
        For Each p In Parts.Where(Function(x) x.Status = "Valmis")
            ResolveDuplicates(p)
        Next
        Dim assigned = owners.Keys.Count
        If assigned < geometry.Count Then Warnings.Add($"{geometry.Count - assigned} geomeetriaobjekti jäi detailidega sidumata.")
    End Sub
    ' Objektid, mille otspunktid langevad kokku (tolerants 0,01), ühte rühma (union-find ruudustikuga). Sama rühmitus PART_NAME- ja
    ' sildita režiimis.
    Friend Shared Function GroupByEndpoints(geometry As List(Of Entity)) As List(Of List(Of Entity))
        Dim parent = Enumerable.Range(0, geometry.Count).ToArray()
        Dim endpoints As New Dictionary(Of String, List(Of Integer))
        ' Otspunktid arvutatakse korra (Ends() parsib iga kutsega tekstist uuesti).
        Dim geometryEnds = geometry.Select(Function(e) e.Ends()).ToList()
        For i = 0 To geometry.Count - 1
            For Each p In geometryEnds(i)
                Dim gx = CLng(Math.Floor(p.X / 0.01)), gy = CLng(Math.Floor(p.Y / 0.01))
                For dx = -1 To 1
                    For dy = -1 To 1
                        Dim key = (gx + dx).ToString() & ":" & (gy + dy).ToString()
                        If endpoints.ContainsKey(key) Then
                            For Each j In endpoints(key)
                                ' Juba samas rühmas olevat objekti punkte ei võrrelda (tuhat samast punktist algavat joont ei tee seda ruutajaks).
                                If Root(parent, j) <> Root(parent, i) AndAlso geometryEnds(j).Any(Function(other) Math.Abs(other.X - p.X) <= 0.01 AndAlso Math.Abs(other.Y - p.Y) <= 0.01) Then parent(Root(parent, i)) = Root(parent, j)
                            Next
                        End If
                    Next
                Next
                Dim own = gx.ToString() & ":" & gy.ToString()
                If Not endpoints.ContainsKey(own) Then endpoints(own) = New List(Of Integer)
                endpoints(own).Add(i)
            Next
        Next
        Return Enumerable.Range(0, geometry.Count).GroupBy(Function(i) Root(parent, i)).Select(Function(g) g.Select(Function(i) geometry(i)).ToList()).ToList()
    End Function
    Friend Shared Function GroupBoxes(groups As List(Of List(Of Entity))) As List(Of Box)
        Return groups.Select(Function(g)
                                 Dim b As New Box
                                 For Each e In g : b.Add(e.Bounds()) : Next
                                 Return b
                             End Function).ToList()
    End Function
    Private Shared Function Describe(items As IEnumerable(Of UnsupportedObject)) As String
        Return String.Join("; ", items.GroupBy(Function(u) u.Description & " kihil '" & u.Layer & "'").Select(Function(g) If(g.Count() > 1, g.Count().ToString(CultureInfo.InvariantCulture) & " x ", "") & g.Key))
    End Function
    Private Shared Function LabelPoint(e As Entity) As Point
        Dim x, y As Double
        If Double.TryParse(e.Value(10, "0"), NumberStyles.Float, CultureInfo.InvariantCulture, x) AndAlso Double.TryParse(e.Value(20, "0"), NumberStyles.Float, CultureInfo.InvariantCulture, y) Then Return New Point(x, y)
        Return New Point(Double.NaN, Double.NaN)
    End Function
    Friend Shared Function IsClosed(group As List(Of Entity)) As Boolean
        If group.Count = 1 AndAlso group(0).Kind = "CIRCLE" Then Return True
        If group.Count = 1 AndAlso group(0).Kind = "LWPOLYLINE" Then Return (CInt(group(0).Number(70)) And 1) = 1
        If group.Any(Function(e) e.Kind <> "LINE" AndAlso e.Kind <> "ARC") Then Return False
        Dim points = group.SelectMany(Function(e) e.Ends()).ToList()
        ' Igal otspunktil peab olema tolerantsi sees täpselt üks teine otspunkt. Varem võrreldi kõiki
        ' punkte kõigiga (O(n²)); nüüd vaadatakse 0,02 laiuse ruudustiku naaberlahtreid (tolerants 0,01).
        Dim cells As New Dictionary(Of (Long, Long), List(Of Point))
        For Each p In points
            Dim key = (CLng(Math.Floor(p.X / 0.02)), CLng(Math.Floor(p.Y / 0.02)))
            If Not cells.ContainsKey(key) Then cells(key) = New List(Of Point)
            cells(key).Add(p)
        Next
        Return points.All(Function(p) NeighbourCount(cells, p) = 2)
    End Function
    Private Shared Function NeighbourCount(cells As Dictionary(Of (Long, Long), List(Of Point)), p As Point) As Integer
        Dim gx = CLng(Math.Floor(p.X / 0.02)), gy = CLng(Math.Floor(p.Y / 0.02)), count = 0
        For dx = -1 To 1
            For dy = -1 To 1
                Dim cell As List(Of Point) = Nothing
                If Not cells.TryGetValue((gx + dx, gy + dy), cell) Then Continue For
                For Each q In cell
                    If Math.Abs(p.X - q.X) <= 0.01 AndAlso Math.Abs(p.Y - q.Y) <= 0.01 Then count += 1
                Next
                If count > 2 Then Return count
            Next
        Next
        Return count
    End Function
    Private Shared Function Root(parent As Integer(), i As Integer) As Integer
        While parent(i) <> i
            parent(i) = parent(parent(i)) : i = parent(i)
        End While
        Return i
    End Function
    Public Shared Function SafeName(value As String) As String
        If String.IsNullOrWhiteSpace(value) OrElse Regex.IsMatch(value, "[<>:""/\\|?*\x00-\x1F]") OrElse value.EndsWith(".") OrElse value.EndsWith(" ") Then Throw New ArgumentException("Nimes või eesliites on Windowsi failinime jaoks keelatud märgid.")
        If Regex.IsMatch(value, "^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)", RegexOptions.IgnoreCase) Then Throw New ArgumentException("Windowsi reserveeritud failinimi.")
        Return value
    End Function
    ' Ühe detaili viga (nt operatsioonisüsteem keeldub faili kirjutamast) ei peata teisi: see detail saab veaoleku ja hoiatuse.
    Public Function Export(folder As String, prefix As String, Optional includeLabels As Boolean = False, Optional includeQuantity As Boolean = True) As List(Of String)
        prefix = prefix.Trim()
        simplifiedCopies = 0
        If prefix <> "" Then SafeName(prefix)
        Dim plans As New List(Of (Part As Part, Path As String))
        Dim planned As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        For Each p In Parts.Where(Function(x) x.IsReady).ToList()
            Dim suffix = If(includeQuantity, "_" & p.Quantity.ToString() & "TK", "")
            Dim stem = prefix & p.Name & suffix
            ' Eesliide, nimi ja kogus eraldi on lubatud, kuid kokku ei tohi anda Windowsi seadme nime (nt eesliide "CO" ja nimi "N").
            If ReservedNamePattern.IsMatch(stem) Then
                FailPart(p, "failinimi '" & stem & "' on Windowsi reserveeritud")
                Continue For
            End If
            Dim filename = stem & ".dxf"
            Dim target = Path.Combine(Path.GetFullPath(folder), ThicknessFolder(p), filename)
            Dim occurrence = 1
            While planned.Contains(target)
                occurrence += 1
                target = Path.Combine(Path.GetFullPath(folder), ThicknessFolder(p), Path.GetFileNameWithoutExtension(filename) & "_joonis" & occurrence.ToString() & ".dxf")
            End While
            If File.Exists(target) Then Throw New IOException("Fail on juba olemas: " & target & ". Vali uus sihtkaust.")
            plans.Add((p, target))
            planned.Add(target)
        Next
        If plans.Count = 0 Then Throw New InvalidOperationException("Salvestamiseks pole ühtegi üheselt tuvastatud detaili.")
        Dim sourceDocument As netDxf.DxfDocument = Nothing
        Dim fallbackUnits As netDxf.Units.DrawingUnits? = Nothing
        If entities.Any(Function(e) e.Value(5) <> "") Then
            sourceDocument = LoadSourceDocument(fallbackUnits)
        Else
            fallbackUnits = HeaderUnits()
        End If
        Dim written As New List(Of String)
        Try
            For Each plan In plans
                Dim newFolders As New List(Of String)
                Try
                    For Each folderPath In {Path.GetFullPath(folder), Path.GetDirectoryName(plan.Path)}.Distinct()
                        If Not Directory.Exists(folderPath) Then newFolders.Add(folderPath)
                    Next
                    Directory.CreateDirectory(Path.GetDirectoryName(plan.Path))
                    Dim document As New netDxf.DxfDocument(netDxf.Header.DxfVersion.AutoCad2000)
                    If sourceDocument IsNot Nothing Then document.DrawingVariables.InsUnits = sourceDocument.DrawingVariables.InsUnits Else If fallbackUnits.HasValue Then document.DrawingVariables.InsUnits = fallbackUnits.Value
                    For Each e In plan.Part.Geometry
                        document.Entities.Add(CopyCadEntity(e, sourceDocument))
                    Next
                    ' Sildita detailil (Unlabelled) silti pole: infoteksti ei lisata.
                    If includeLabels AndAlso plan.Part.Label IsNot Nothing Then document.Entities.Add(CopyCadEntity(plan.Part.Label, sourceDocument))
                    document.Viewport.ViewCenter = New netDxf.Vector2((plan.Part.Bounds.MinX + plan.Part.Bounds.MaxX) / 2, (plan.Part.Bounds.MinY + plan.Part.Bounds.MaxY) / 2)
                    document.Viewport.ViewHeight = Math.Max(1, Math.Max(plan.Part.Bounds.MaxY - plan.Part.Bounds.MinY, (plan.Part.Bounds.MaxX - plan.Part.Bounds.MinX) / document.Viewport.ViewAspectRatio) * 1.2)
                    ' CreateNew keeps the no-overwrite guarantee even when another
                    ' process creates a destination after the initial preflight.
                    Using stream As New FileStream(plan.Path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None)
                        written.Add(plan.Path)
                        Using serialized As New MemoryStream()
                            If Not document.Save(serialized, False) Then Throw New IOException("DXF-i salvestamine ebaõnnestus: " & plan.Path)
                            Dim outputBytes = NormalizeRasterOwner(serialized.ToArray())
                            stream.Write(outputBytes, 0, outputBytes.Length)
                        End Using
                        stream.Position = 0
                        Dim reopened = netDxf.DxfDocument.Load(stream)
                        Dim expectedCount = plan.Part.Geometry.Count + If(includeLabels AndAlso plan.Part.Label IsNot Nothing, 1, 0)
                        If reopened Is Nothing OrElse reopened.Entities.All.Count() <> expectedCount Then Throw New InvalidDataException("Loodud DXF-i taasavamise kontroll ebaõnnestus: " & plan.Path)
                    End Using
                    WriteSidecar(plan.Part, plan.Path, includeLabels)
                Catch ex As Exception
                    ' Ainult see fail kustutatakse (ja ainult siis, kui just meie selle lõime); teised detailid salvestatakse edasi.
                    If written.Remove(plan.Path) Then
                        Try : File.Delete(plan.Path) : Catch : End Try
                    End If
                    For Each newFolder In Enumerable.Reverse(newFolders)
                        Try
                            If Directory.Exists(newFolder) AndAlso Not Directory.EnumerateFileSystemEntries(newFolder).Any() Then Directory.Delete(newFolder)
                        Catch
                        End Try
                    Next
                    FailPart(plan.Part, FailReason(ex, plan.Path))
                End Try
            Next
        Catch
            For Each writtenPath In written : File.Delete(writtenPath) : Next
            Throw
        End Try
        ReportSimplifiedCopies()
        Return written
    End Function
    ' Eestikeelne põhjus faili salvestamise veale (operatsioonisüsteemi enda tekst lisatakse sulgudes).
    Private Shared Function FailReason(ex As Exception, path As String) As String
        If TypeOf ex Is PathTooLongException Then Return "tee on liiga pikk: " & path
        If TypeOf ex Is UnauthorizedAccessException Then Return "juurdepääs on keelatud (fail või kaust on kaitstud või kasutusel): " & ex.Message
        If TypeOf ex Is DirectoryNotFoundException Then Return "kausta ei leitud: " & ex.Message
        If TypeOf ex Is IOException Then Return "faili ei saanud kirjutada: " & ex.Message
        Return "tehniline viga: " & ex.Message
    End Function
    ' Detail jäi salvestamata: veaolek ja hoiatus (teised detailid salvestatakse edasi).
    Private Sub FailPart(p As Part, reason As String)
        p.Status = "Salvestamine ebaõnnestus: " & reason
        Warnings.Add(p.Name & ": salvestamine ebaõnnestus, " & reason & ".")
    End Sub

    ''' <summary>
    ''' 1.17.0 (kasutaja 23.12.2026: puhastatud fail ei avanenud AutoCAD-is): netDxf kirjutab SHX-kujuga joonetüüpide
    ''' tekstistiilile (ltypeshp.shx) omanikuks käepideme, mida failis ei ole. AutoCAD ei pruugi sellist faili avada.
    ''' Tabelikirje puuduva omaniku asemele pannakse tabeli enda käepide; muid ridu ei muudeta.
    ''' </summary>
    Friend Shared Function NormalizeTableOwners(data As Byte()) As Byte()
        Dim lines = Encoding.Latin1.GetString(data).Split(ChrW(10))
        Dim known As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        Dim section = "", tableStart = -1
        For i = 0 To lines.Length - 2 Step 2
            Dim code = lines(i).Trim(), value = lines(i + 1).Trim()
            If code = "0" AndAlso value = "SECTION" AndAlso i + 3 < lines.Length Then
                section = lines(i + 3).Trim()
                If section = "TABLES" Then tableStart = i
            ElseIf section <> "HEADER" AndAlso (code = "5" OrElse code = "105") Then
                known.Add(value)
            End If
        Next
        If tableStart < 0 Then Return data
        Dim table As String = Nothing, record = "", inGroup = False, changed = False
        For i = tableStart To lines.Length - 2 Step 2
            Dim code = lines(i).Trim(), value = lines(i + 1).Trim()
            If code = "0" Then
                If value = "ENDSEC" Then Exit For
                record = value
                inGroup = False
                If value = "TABLE" Then table = Nothing
            ElseIf code = "102" Then
                inGroup = value.StartsWith("{", StringComparison.Ordinal)
            ElseIf record = "TABLE" AndAlso code = "5" Then
                table = value
            ElseIf code = "330" AndAlso Not inGroup AndAlso record <> "TABLE" AndAlso table IsNot Nothing AndAlso value <> "0" AndAlso Not known.Contains(value) Then
                lines(i + 1) = table & If(lines(i + 1).EndsWith(vbCr), vbCr, "")
                changed = True
            End If
        Next
        Return If(changed, Encoding.Latin1.GetBytes(String.Join(vbLf, lines)), data)
    End Function

    Friend Shared Function NormalizeRasterOwner(data As Byte()) As Byte()
        ' netDxf 2023.11.10 points RASTERVARIABLES at the image dictionary,
        ' although ACAD_IMAGE_VARS belongs to the root dictionary. Derive the
        ' owner from that dictionary entry rather than hard-coding handles.
        ' Latin1 is a byte-preserving mapping: only ASCII handle values change.
        Dim lines = Encoding.Latin1.GetString(NormalizeTableOwners(data)).Split(ChrW(10))
        Dim owner As String = Nothing, raster As String = Nothing
        Dim objects As New List(Of (Start As Integer, Finish As Integer))
        Dim start = -1
        For i = 0 To lines.Length - 2 Step 2
            If lines(i).Trim() = "0" Then
                If start >= 0 Then objects.Add((start, i))
                start = i
            End If
        Next
        If start >= 0 Then objects.Add((start, lines.Length - 1))
        For Each obj In objects
            If lines(obj.Start + 1).Trim() <> "DICTIONARY" Then Continue For
            Dim handle As String = Nothing
            For i = obj.Start To obj.Finish - 2 Step 2
                If lines(i).Trim() = "5" Then handle = lines(i + 1).Trim()
            Next
            For i = obj.Start To obj.Finish - 4 Step 2
                If lines(i).Trim() = "3" AndAlso lines(i + 1).Trim() = "ACAD_IMAGE_VARS" AndAlso {"350", "360"}.Contains(lines(i + 2).Trim()) Then
                    owner = handle : raster = lines(i + 3).Trim()
                End If
            Next
        Next
        If owner IsNot Nothing Then
            For Each obj In objects
                If lines(obj.Start + 1).Trim() <> "RASTERVARIABLES" Then Continue For
                Dim handle As String = Nothing, ownerIndex = -1
                For i = obj.Start To obj.Finish - 2 Step 2
                    If lines(i).Trim() = "5" Then handle = lines(i + 1).Trim()
                    If lines(i).Trim() = "330" Then ownerIndex = i + 1
                Next
                If handle = raster AndAlso ownerIndex >= 0 Then lines(ownerIndex) = owner & If(lines(ownerIndex).EndsWith(vbCr), vbCr, "")
            Next
        End If
        Return Encoding.Latin1.GetBytes(String.Join(vbLf, lines))
    End Function

    Private Function CopyCadEntity(e As Entity, source As netDxf.DxfDocument) As netDxf.Entities.EntityObject
        If source IsNot Nothing Then
            Dim original = TryCast(source.GetObjectByHandle(e.Value(5)), netDxf.Entities.EntityObject)
            If original IsNot Nothing Then Return DirectCast(original.Clone(), netDxf.Entities.EntityObject)
            ' Objekti ei ole algdokumendis (nt käepide puudub): ehitatakse joonise andmetest, eksport ei peatu.
            simplifiedCopies += 1
        End If
        ' Small ASCII drawings without handles can still be exported. The CAD
        ' library generates valid handles, owners, tables and layout objects.
        Dim result As netDxf.Entities.EntityObject
        Dim position As New netDxf.Vector3(e.Number(10), e.Number(20), e.Number(30))
        Select Case e.Kind
            Case "LINE"
                result = New netDxf.Entities.Line(position, New netDxf.Vector3(e.Number(11), e.Number(21), e.Number(31)))
            Case "ARC"
                result = New netDxf.Entities.Arc(position, e.Number(40), e.Number(50), e.Number(51))
            Case "CIRCLE"
                result = New netDxf.Entities.Circle(position, e.Number(40))
            Case "LWPOLYLINE"
                Dim vertices = e.CadVertices()
                result = New netDxf.Entities.Polyline2D(vertices, (CInt(e.Number(70)) And 1) = 1) With {.Elevation = e.Number(38)}
            Case "TEXT"
                result = New netDxf.Entities.Text(e.Value(1), position, e.Number(40, 2.5))
            Case "MTEXT"
                Dim text = String.Concat(e.Data.Where(Function(item) item.Code = 1 OrElse item.Code = 3).Select(Function(item) item.Value))
                result = New netDxf.Entities.MText(text, position, e.Number(40, 2.5), e.Number(41))
            Case Else
                Throw New InvalidDataException("Toetamata CAD-objekt: " & e.Kind)
        End Select
        result.Layer = New netDxf.Tables.Layer(e.Value(8, "0"))
        Return result
    End Function
End Class
