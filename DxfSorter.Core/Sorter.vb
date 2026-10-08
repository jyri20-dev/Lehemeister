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
    Public Function Bounds() As Box
        Dim b As New Box
        Select Case Kind
            Case "LINE", "LWPOLYLINE"
                For Each p In Ends() : b.Add(p) : Next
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

Public Class Drawing
    Private ReadOnly pairs As List(Of Pair)
    Private ReadOnly textEncoding As Encoding
    Private ReadOnly entities As New List(Of Entity)
    Private ReadOnly firstEntity As Integer
    Private ReadOnly endEntity As Integer
    Public ReadOnly Property Parts As New List(Of Part)
    Public ReadOnly Property Warnings As New List(Of String)

    Public Sub New(path As String)
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance)
        Dim bytes = File.ReadAllBytes(path)
        If Encoding.ASCII.GetString(bytes.Take(22).ToArray()).StartsWith("AutoCAD Binary DXF") Then Throw New InvalidDataException("Binaarne DXF ei ole toetatud. Salvesta ASCII DXF-ina.")
        Dim header = Encoding.ASCII.GetString(bytes.Take(4096).ToArray())
        Dim version = Regex.Match(header, "AC(\d{4})")
        textEncoding = If(version.Success AndAlso Integer.Parse(version.Groups(1).Value, CultureInfo.InvariantCulture) >= 1021, New UTF8Encoding(False, True), Encoding.GetEncoding(1252))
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

    Public Shared Function PlainText(raw As String) As String
        Dim s = raw.Replace("\P", vbLf).Replace("\~", " ")
        s = Regex.Replace(s, "\\[A-Za-z][^;\\{}\r\n]*;", "")
        s = Regex.Replace(s, "\\[LlOoKk]", "")
        Return s.Replace("{", "").Replace("}", "")
    End Function
    Private Sub Analyze()
        For Each e In entities.Where(Function(x) x.Kind = "MTEXT" OrElse x.Kind = "TEXT")
            Dim text = PlainText(String.Concat(e.Data.Where(Function(item) item.Code = 1 OrElse item.Code = 3).Select(Function(item) item.Value)))
            If Not text.Contains("PART_NAME", StringComparison.OrdinalIgnoreCase) Then Continue For
            Dim name = Regex.Match(text, "PART_NAME\s*=\s*([^\r\n]+)", RegexOptions.IgnoreCase)
            Dim qty = Regex.Match(text, "QUANTITY\s*=\s*(\d+)\s*(?=\r?\n|$)", RegexOptions.IgnoreCase)
            Dim thick = Regex.Match(text, "THICKNESS\s*=\s*(\d+(?:[.,]\d+)?)\s*(?:mm)?\s*(?=\r?\n|$)", RegexOptions.IgnoreCase)
            Dim p As New Part With {.Name = name.Groups(1).Value.Trim(), .Label = e}
            Dim q As Integer
            Dim t As Decimal
            If Not name.Success OrElse Not Integer.TryParse(qty.Groups(1).Value, q) OrElse q <= 0 OrElse Not Decimal.TryParse(thick.Groups(1).Value.Replace(",", "."), NumberStyles.Number, CultureInfo.InvariantCulture, t) OrElse t <= 0 Then
                p.Status = "Puudulik nimi, kogus või paksus"
            Else
                p.Quantity = q : p.Thickness = t.ToString("0.###", CultureInfo.InvariantCulture)
            End If
            Parts.Add(p)
        Next
        For Each duplicate In Parts.GroupBy(Function(p) p.Name & ":" & p.Thickness).Where(Function(g) g.Count() > 1)
            Warnings.Add("Korduv detail " & duplicate.First().Name & ": salvestatakse eraldi failid (_joonis2 jne); koguseid ei liideta.")
        Next
        If Parts.Count = 0 Then Throw New InvalidDataException("Ei leitud PART_NAME / QUANTITY / THICKNESS infotekste.")
        Dim geometry = entities.Where(Function(e) {"LINE", "ARC", "CIRCLE", "LWPOLYLINE"}.Contains(e.Kind) AndAlso e.Value(67) <> "1").ToList()
        If entities.Any(Function(e) Not {"LINE", "ARC", "CIRCLE", "LWPOLYLINE", "TEXT", "MTEXT"}.Contains(e.Kind)) OrElse geometry.Any(Function(e) e.Data.Any(Function(p) p.Code = 42 AndAlso Math.Abs(Double.Parse(p.Value, CultureInfo.InvariantCulture)) > 0) OrElse Math.Abs(e.Number(210)) > 0.000001 OrElse Math.Abs(e.Number(220)) > 0.000001 OrElse Math.Abs(e.Number(230, 1) - 1) > 0.000001) Then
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
    Public Function Export(folder As String, prefix As String, Optional includeLabels As Boolean = False) As List(Of String)
        If prefix <> "" Then SafeName(prefix)
        Dim plans As New List(Of (Part As Part, Path As String))
        For Each p In Parts.Where(Function(x) x.Status = "Valmis")
            Dim filename = SafeName(prefix & p.Name & "_" & p.Quantity.ToString() & "TK") & ".dxf"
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
        Dim written As New List(Of String)
        Try
            For Each plan In plans
                Directory.CreateDirectory(Path.GetDirectoryName(plan.Path))
                Using stream As New FileStream(plan.Path, FileMode.CreateNew, FileAccess.Write)
                    written.Add(plan.Path)
                    Using writer As New StreamWriter(stream, textEncoding)
                        ' Keep HEADER/TABLES/BLOCKS, but omit source OBJECTS dictionaries
                        ' that reference entities excluded from this individual drawing.
                        WritePairs(writer, ExportPreamble())
                        For Each e In plan.Part.Geometry : WritePairs(writer, e.Data) : Next
                        If includeLabels Then WritePairs(writer, plan.Part.Label.Data)
                        WritePairs(writer, New Pair() {New Pair(0, "ENDSEC"), New Pair(0, "EOF")})
                    End Using
                End Using
            Next
        Catch
            For Each writtenPath In written : File.Delete(writtenPath) : Next
            Throw
        End Try
        Return written
    End Function
    Private Function ExportPreamble() As List(Of Pair)
        Dim result As New List(Of Pair)
        Dim i = 0
        While i < firstEntity
            If pairs(i).Code = 0 AndAlso {"BLOCK_RECORD", "BLOCK"}.Contains(pairs(i).Value.Trim()) Then
                Dim finish = i + 1
                While finish < firstEntity AndAlso pairs(finish).Code <> 0 : finish += 1 : End While
                Dim blockName = pairs.Skip(i).Take(finish - i).Where(Function(p) p.Code = 2).Select(Function(p) p.Value.Trim()).FirstOrDefault("")
                If blockName.StartsWith("*Paper_Space", StringComparison.OrdinalIgnoreCase) AndAlso blockName <> "*Paper_Space" Then
                    If pairs(i).Value.Trim() = "BLOCK" Then
                        While finish < firstEntity AndAlso Not (pairs(finish).Code = 0 AndAlso pairs(finish).Value.Trim() = "ENDBLK") : finish += 1 : End While
                        finish += 1
                        While finish < firstEntity AndAlso pairs(finish).Code <> 0 : finish += 1 : End While
                    End If
                    i = finish : Continue While
                End If
            End If
            result.Add(pairs(i)) : i += 1
        End While
        Return result
    End Function
    Private Shared Sub WritePairs(writer As TextWriter, data As IEnumerable(Of Pair))
        For Each p In data
            writer.WriteLine(p.Code.ToString(CultureInfo.InvariantCulture)) : writer.WriteLine(p.Value)
        Next
    End Sub
End Class
