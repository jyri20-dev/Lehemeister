Imports System.Globalization
Imports System.IO
Imports System.Text
Imports System.Text.RegularExpressions

Public Class Part
    Public Property Name As String
    Public Property Quantity As Integer
    Public Property Thickness As String
    Public Property Status As String = "Valmis"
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
    Public Function Value(code As Integer, Optional fallback As String = "") As String
        Return Data.Where(Function(p) p.Code = code).Select(Function(p) p.Value).FirstOrDefault(fallback)
    End Function
    Public Function Number(code As Integer, Optional fallback As Double = 0) As Double
        Return Double.Parse(Value(code, fallback.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture)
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
        For i = 0 To Data.Count - 1
            If Data(i).Code <> 10 Then Continue For
            Dim x = Double.Parse(Data(i).Value, CultureInfo.InvariantCulture), y = 0.0
            Dim bulge = 0.0, startWidth = Number(43), endWidth = Number(43)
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
End Class

Public Partial Class Drawing
    Private ReadOnly pairs As List(Of Pair)
    Private ReadOnly sourceBytes As Byte()
    Private ReadOnly textEncoding As Encoding
    Private ReadOnly entities As New List(Of Entity)
    Private ReadOnly firstEntity As Integer
    Private ReadOnly endEntity As Integer
    Public ReadOnly Property Parts As New List(Of Part)
    Public ReadOnly Property Warnings As New List(Of String)

    Public Sub New(path As String)
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance)
        Dim bytes = ReadInputBytes(path)
        sourceBytes = bytes
        If Encoding.ASCII.GetString(bytes.Take(22).ToArray()).StartsWith("AutoCAD Binary DXF") Then Throw New InvalidDataException("Binaarne DXF ei ole toetatud. Salvesta ASCII DXF-ina.")
        Dim header = Encoding.ASCII.GetString(bytes.Take(4096).ToArray())
        Dim version = Regex.Match(header, "AC(\d{4})")
        Dim codePage = Regex.Match(header, "\$DWGCODEPAGE\s*\r?\n\s*3\s*\r?\n\s*ANSI_(\d+)", RegexOptions.IgnoreCase Or RegexOptions.CultureInvariant)
        Dim legacyCodePage = If(codePage.Success, Integer.Parse(codePage.Groups(1).Value, CultureInfo.InvariantCulture), 1252)
        textEncoding = If(version.Success AndAlso Integer.Parse(version.Groups(1).Value, CultureInfo.InvariantCulture) >= 1021, New UTF8Encoding(False, True), Encoding.GetEncoding(legacyCodePage))
        Dim lines = textEncoding.GetString(bytes).Replace(vbCr, "").Split(ChrW(10))
        Dim count = lines.Length
        If count > 0 AndAlso lines(count - 1) = "" Then count -= 1
        If count Mod 2 <> 0 Then Throw New InvalidDataException("Vigane DXF: puudulik kood/väärtus paar.")
        pairs = New List(Of Pair)
        For i = 0 To count - 1 Step 2
            pairs.Add(New Pair(Integer.Parse(lines(i).Trim(), CultureInfo.InvariantCulture), lines(i + 1)))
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
        Analyze()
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
        Dim modelTexts = entities.Where(Function(e) {"TEXT", "MTEXT"}.Contains(e.Kind) AndAlso e.Value(67) <> "1").ToList()
        If Not modelTexts.Any(Function(e) EntityText(e).Contains("PART_NAME", StringComparison.OrdinalIgnoreCase)) Then
            AnalyzePositionDrawing()
            Return
        End If
        If modelTexts.Any(Function(e) Not EntityText(e).Contains("PART_NAME", StringComparison.OrdinalIgnoreCase) AndAlso PositionPattern.IsMatch(EntityText(e))) Then Throw New InvalidDataException("Joonisel on korraga PART_NAME- ja positsioonimärked. Osalise ekspordi vältimiseks eralda need joonised enne töötlemist.")
        For Each e In modelTexts
            Dim text = PlainText(String.Concat(e.Data.Where(Function(item) item.Code = 1 OrElse item.Code = 3).Select(Function(item) item.Value)))
            If Not text.Contains("PART_NAME", StringComparison.OrdinalIgnoreCase) Then Continue For
            Dim name = Regex.Match(text, "PART_NAME\s*=\s*([^\r\n]+)", RegexOptions.IgnoreCase)
            Dim p As New Part With {.Name = name.Groups(1).Value.Trim(), .Label = e}
            Dim q As Integer
            Dim thickness As String = Nothing
            If Not name.Success OrElse Not TryParseQuantity(text, q) OrElse Not TryParseThickness(text, thickness) OrElse thickness Is Nothing Then
                p.Status = "Puudulik nimi, kogus või paksus"
            Else
                p.Quantity = q : p.Thickness = thickness
            End If
            Parts.Add(p)
        Next
        For Each duplicate In Parts.GroupBy(Function(p) p.Name & ":" & p.Thickness).Where(Function(g) g.Count() > 1)
            Warnings.Add("Korduv detail " & duplicate.First().Name & ": salvestatakse eraldi failid (_joonis2 jne); koguseid ei liideta.")
        Next
        If Parts.Count = 0 Then Throw New InvalidDataException("Ei leitud PART_NAME / QUANTITY / THICKNESS infotekste.")
        Dim geometry = entities.Where(Function(e) {"LINE", "ARC", "CIRCLE", "LWPOLYLINE"}.Contains(e.Kind) AndAlso e.Value(67) <> "1").ToList()
        If entities.Any(Function(e) e.Value(67) <> "1" AndAlso Not {"LINE", "ARC", "CIRCLE", "LWPOLYLINE", "TEXT", "MTEXT"}.Contains(e.Kind)) OrElse geometry.Any(Function(e) e.Data.Any(Function(p) p.Code = 42 AndAlso Math.Abs(Double.Parse(p.Value, CultureInfo.InvariantCulture)) > 0) OrElse Math.Abs(e.Number(210)) > 0.000001 OrElse Math.Abs(e.Number(220)) > 0.000001 OrElse Math.Abs(e.Number(230, 1) - 1) > 0.000001) Then
            Throw New InvalidDataException("Joonisel on toetamata objektid (nt INSERT, SPLINE, kõver polüjoon või kaldtasand). Ekspordi tasapinnaliste LINE/ARC/CIRCLE objektidena.")
        End If
        Dim parent = Enumerable.Range(0, geometry.Count).ToArray()
        Dim endpoints As New Dictionary(Of String, List(Of Integer))
        For i = 0 To geometry.Count - 1
            For Each p In geometry(i).Ends()
                Dim gx = CLng(Math.Floor(p.X / 0.01)), gy = CLng(Math.Floor(p.Y / 0.01))
                For dx = -1 To 1
                    For dy = -1 To 1
                        Dim key = (gx + dx).ToString() & ":" & (gy + dy).ToString()
                        If endpoints.ContainsKey(key) Then
                            For Each j In endpoints(key)
                                If geometry(j).Ends().Any(Function(other) Math.Abs(other.X - p.X) <= 0.01 AndAlso Math.Abs(other.Y - p.Y) <= 0.01) Then parent(Root(parent, i)) = Root(parent, j)
                            Next
                        End If
                    Next
                Next
                Dim own = gx.ToString() & ":" & gy.ToString()
                If Not endpoints.ContainsKey(own) Then endpoints(own) = New List(Of Integer)
                endpoints(own).Add(i)
            Next
        Next
        Dim groups = Enumerable.Range(0, geometry.Count).GroupBy(Function(i) Root(parent, i)).Select(Function(g) g.Select(Function(i) geometry(i)).ToList()).ToList()
        Dim boxes = groups.Select(Function(g)
                                      Dim b As New Box
                                      For Each e In g : b.Add(e.Bounds()) : Next
                                      Return b
                                  End Function).ToList()
        For Each p In Parts.Where(Function(x) x.Status = "Valmis")
            Dim candidates = Enumerable.Range(0, groups.Count).Where(Function(i) boxes(i).Area > 0 AndAlso boxes(i).Contains(p.Label.Position)).OrderBy(Function(i) boxes(i).Area).ToList()
            If candidates.Count = 0 Then
                p.Status = "Infoteksti ümber ei leitud kontuuri" : Continue For
            End If
            Dim selected = candidates(0)
            If Not IsClosed(groups(selected)) Then
                Warnings.Add(p.Name & ": välimisel kontuuril on lahtine ots või harunev ühendus. Kontrolli seda CAD-programmis enne lõikamist.")
            End If
            p.Bounds = boxes(selected)
            If Parts.Where(Function(other) p.Bounds.Contains(other.Label.Position)).Count() <> 1 Then
                p.Status = "Kontuuri sees on mitu infoteksti" : Continue For
            End If
            For i = 0 To groups.Count - 1
                If p.Bounds.Contains(boxes(i)) Then p.Geometry.AddRange(groups(i))
            Next
        Next
        Dim owners As New Dictionary(Of Entity, List(Of Part))
        For Each p In Parts.Where(Function(x) x.Status = "Valmis")
            For Each e In p.Geometry
                If Not owners.ContainsKey(e) Then owners(e) = New List(Of Part)
                owners(e).Add(p)
            Next
        Next
        For Each entry In owners.Where(Function(k) k.Value.Count > 1)
            For Each p In entry.Value : p.Status = "Kontuur kattub teise detailiga" : Next
        Next
        Dim assigned = owners.Keys.Count
        If assigned < geometry.Count Then Warnings.Add($"{geometry.Count - assigned} geomeetriaobjekti jäi detailidega sidumata.")
    End Sub
    Private Shared Function IsClosed(group As List(Of Entity)) As Boolean
        If group.Count = 1 AndAlso group(0).Kind = "CIRCLE" Then Return True
        If group.Count = 1 AndAlso group(0).Kind = "LWPOLYLINE" Then Return (CInt(group(0).Number(70)) And 1) = 1
        If group.Any(Function(e) e.Kind <> "LINE" AndAlso e.Kind <> "ARC") Then Return False
        Dim points = group.SelectMany(Function(e) e.Ends()).ToList()
        Return points.All(Function(p) points.Where(Function(q) Math.Abs(p.X - q.X) <= 0.01 AndAlso Math.Abs(p.Y - q.Y) <= 0.01).Count() = 2)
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
    Public Function Export(folder As String, prefix As String, Optional includeLabels As Boolean = False, Optional includeQuantity As Boolean = True) As List(Of String)
        prefix = prefix.Trim()
        If prefix <> "" Then SafeName(prefix)
        Dim plans As New List(Of (Part As Part, Path As String))
        For Each p In Parts.Where(Function(x) x.Status = "Valmis")
            Dim suffix = If(includeQuantity, "_" & p.Quantity.ToString() & "TK", "")
            Dim filename = SafeName(prefix & p.Name & suffix) & ".dxf"
            Dim target = Path.Combine(Path.GetFullPath(folder), p.Thickness & "mm", filename)
            Dim occurrence = 1
            While plans.Any(Function(item) String.Equals(item.Path, target, StringComparison.OrdinalIgnoreCase))
                occurrence += 1
                target = Path.Combine(Path.GetFullPath(folder), p.Thickness & "mm", Path.GetFileNameWithoutExtension(filename) & "_joonis" & occurrence.ToString() & ".dxf")
            End While
            If File.Exists(target) Then Throw New IOException("Fail on juba olemas: " & target & ". Vali uus sihtkaust.")
            plans.Add((p, target))
        Next
        If plans.Count = 0 Then Throw New InvalidOperationException("Salvestamiseks pole ühtegi üheselt tuvastatud detaili.")
        Dim sourceDocument As netDxf.DxfDocument = Nothing
        If entities.Any(Function(e) e.Value(5) <> "") Then
            Using source As New MemoryStream(sourceBytes, False)
                sourceDocument = netDxf.DxfDocument.Load(source)
            End Using
            If sourceDocument Is Nothing Then Throw New InvalidDataException("DXF-i CAD-struktuuri ei saanud lugeda. Salvesta algjoonis CAD-programmis uuesti ASCII DXF-ina.")
        End If
        Dim written As New List(Of String)
        Try
            For Each plan In plans
                Directory.CreateDirectory(Path.GetDirectoryName(plan.Path))
                Dim document As New netDxf.DxfDocument(netDxf.Header.DxfVersion.AutoCad2000)
                If sourceDocument IsNot Nothing Then document.DrawingVariables.InsUnits = sourceDocument.DrawingVariables.InsUnits
                For Each e In plan.Part.Geometry
                    document.Entities.Add(CopyCadEntity(e, sourceDocument))
                Next
                If includeLabels Then document.Entities.Add(CopyCadEntity(plan.Part.Label, sourceDocument))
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
                    Dim expectedCount = plan.Part.Geometry.Count + If(includeLabels, 1, 0)
                    If reopened Is Nothing OrElse reopened.Entities.All.Count() <> expectedCount Then Throw New InvalidDataException("Loodud DXF-i taasavamise kontroll ebaõnnestus: " & plan.Path)
                End Using
            Next
        Catch
            For Each writtenPath In written : File.Delete(writtenPath) : Next
            Throw
        End Try
        Return written
    End Function
    Friend Shared Function NormalizeRasterOwner(data As Byte()) As Byte()
        ' netDxf 2023.11.10 points RASTERVARIABLES at the image dictionary,
        ' although ACAD_IMAGE_VARS belongs to the root dictionary. Derive the
        ' owner from that dictionary entry rather than hard-coding handles.
        ' Latin1 is a byte-preserving mapping: only ASCII handle values change.
        Dim lines = Encoding.Latin1.GetString(data).Split(ChrW(10))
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

    Private Shared Function CopyCadEntity(e As Entity, source As netDxf.DxfDocument) As netDxf.Entities.EntityObject
        If source IsNot Nothing Then
            Dim original = TryCast(source.GetObjectByHandle(e.Value(5)), netDxf.Entities.EntityObject)
            If original Is Nothing Then Throw New InvalidDataException("DXF-objekti ei leitud: " & e.Value(5))
            Return DirectCast(original.Clone(), netDxf.Entities.EntityObject)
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
