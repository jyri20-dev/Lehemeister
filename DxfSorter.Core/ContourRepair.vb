Imports System.Globalization
Imports System.IO
Imports System.Text
Imports System.Text.Json
Imports System.Text.RegularExpressions

Public Class RepairOptions
    Public Property MaximumGap As Double = 0.01
    Public Property JoinTolerance As Double = 0.00001
    Public Property LayerName As String
End Class

Public Structure RepairPoint
    Public ReadOnly Property X As Double
    Public ReadOnly Property Y As Double
    Public Sub New(x As Double, y As Double)
        Me.X = x : Me.Y = y
    End Sub
    Friend Function Distance(other As RepairPoint) As Double
        Return Math.Sqrt((X - other.X) ^ 2 + (Y - other.Y) ^ 2)
    End Function
End Structure

Public Class RepairBridge
    Public ReadOnly Property Start As RepairPoint
    Public ReadOnly Property Finish As RepairPoint
    Public ReadOnly Property Layer As String
    Public ReadOnly Property Length As Double
        Get
            Return Start.Distance(Finish)
        End Get
    End Property
    Friend Sub New(a As RepairPoint, b As RepairPoint, layerName As String)
        Start = a : Finish = b : Layer = layerName
    End Sub
End Class

Public Class ContourRepairPlan
    Private ReadOnly outputBytes As Byte()
    Public ReadOnly Property SourcePath As String
    Public ReadOnly Property SourceSha256 As String
    Public ReadOnly Property OriginalEntityCount As Integer
    Public ReadOnly Property OpenEndpointsBefore As Integer
    Public ReadOnly Property OpenEndpointsAfter As Integer
    Public ReadOnly Property BranchEndpoints As Integer
    Public ReadOnly Property UnsupportedEntities As Integer
    Public ReadOnly Property Units As String
    Public ReadOnly Property MaximumGap As Double
    Public ReadOnly Property JoinTolerance As Double
    Public ReadOnly Property SelectedLayer As String
    Public ReadOnly Property Bridges As IReadOnlyList(Of RepairBridge)
    Public ReadOnly Property Layers As IReadOnlyList(Of String)
    Public ReadOnly Property PreviewPaths As IReadOnlyList(Of RepairPoint())
    Public ReadOnly Property RemainingEndpoints As IReadOnlyList(Of RepairPoint)

    Friend Sub New(source As String, hash As String, data As Byte(), original As Integer, before As Integer, after As Integer, branches As Integer, unsupported As Integer, unitName As String, options As RepairOptions, additions As List(Of RepairBridge), layerNames As List(Of String), paths As List(Of RepairPoint()), remaining As List(Of RepairPoint))
        SourcePath = source : SourceSha256 = hash : outputBytes = data
        OriginalEntityCount = original : OpenEndpointsBefore = before : OpenEndpointsAfter = after
        BranchEndpoints = branches : UnsupportedEntities = unsupported : Units = unitName
        MaximumGap = options.MaximumGap : JoinTolerance = options.JoinTolerance : SelectedLayer = options.LayerName
        Bridges = additions.AsReadOnly() : Layers = layerNames.AsReadOnly()
        PreviewPaths = paths.AsReadOnly() : RemainingEndpoints = remaining.AsReadOnly()
    End Sub

    Public Sub Export(filename As String)
        If UnsupportedEntities > 0 Then Throw New InvalidOperationException("Valitud kihtidel on toetamata kontuuriobjekte. Neid ei parandata automaatselt.")
        If Bridges.Count = 0 Then Throw New InvalidOperationException("Üheselt parandatavaid vahesid ei leitud.")
        filename = Path.GetFullPath(filename)
        If filename.Equals(SourcePath, StringComparison.OrdinalIgnoreCase) Then Throw New IOException("Algfaili ei tohi üle kirjutada.")
        Dim report = Path.ChangeExtension(filename, ".parandus.json")
        If File.Exists(filename) OrElse File.Exists(report) Then Throw New IOException("Väljund või aruanne on juba olemas. Vali uus salvestuskoht.")
        Directory.CreateDirectory(Path.GetDirectoryName(filename))
        Dim created As New List(Of String)
        Try
            Using stream As New FileStream(filename, FileMode.CreateNew, FileAccess.Write, FileShare.None)
                created.Add(filename)
                stream.Write(outputBytes)
            End Using
            Using stream As New FileStream(report, FileMode.CreateNew, FileAccess.Write, FileShare.None)
                created.Add(report)
                JsonSerializer.Serialize(stream, New With {.source = SourcePath, .source_sha256 = SourceSha256, .output = filename, .units = Units, .maximum_gap = MaximumGap, .join_tolerance = JoinTolerance, .selected_layer = SelectedLayer, .original_entities = OriginalEntityCount, .open_endpoints_before = OpenEndpointsBefore, .open_endpoints_after = OpenEndpointsAfter, .branch_endpoints = BranchEndpoints, .unsupported_entities = UnsupportedEntities, .bridges = Bridges}, New JsonSerializerOptions With {.WriteIndented = True})
            End Using
        Catch
            For Each item In created : File.Delete(item) : Next
            Throw
        End Try
    End Sub
End Class

Public NotInheritable Class ContourRepair
    Private Class Record
        Public Data As New List(Of Pair)
        Public Kind As String
        Public Layer As String
        Public Function Value(code As Integer, Optional fallback As String = "") As String
            Return Data.Where(Function(p) p.Code = code).Select(Function(p) p.Value).FirstOrDefault(fallback).Trim()
        End Function
        Public Function Number(code As Integer, Optional fallback As Double = 0) As Double
            Dim result As Double
            If Not Double.TryParse(Value(code, fallback.ToString("R", CultureInfo.InvariantCulture)), NumberStyles.Float, CultureInfo.InvariantCulture, result) OrElse Not Double.IsFinite(result) Then Throw New InvalidDataException("Vigane kontuuri koordinaat või mõõt.")
            Return result
        End Function
        Public Function ArcPoint(angle As Double) As RepairPoint
            Return New RepairPoint(Number(10) + Number(40) * Math.Cos(angle * Math.PI / 180), Number(20) + Number(40) * Math.Sin(angle * Math.PI / 180))
        End Function
        Public Function OwnerHandle() As String
            Dim depth = 0
            For Each pair In Data
                If pair.Code = 102 Then
                    If pair.Value.Trim().StartsWith("{", StringComparison.Ordinal) Then depth += 1
                    If pair.Value.Trim() = "}" Then depth -= 1
                End If
                If pair.Code = 330 AndAlso depth = 0 Then Return pair.Value.Trim()
            Next
            Return ""
        End Function
    End Class
    Private Class Endpoint
        Public Point As RepairPoint
        Public Owner As Record
    End Class

    Public Shared Function Analyze(filename As String, options As RepairOptions) As ContourRepairPlan
        If options Is Nothing OrElse Not Double.IsFinite(options.MaximumGap) OrElse Not Double.IsFinite(options.JoinTolerance) OrElse options.JoinTolerance <= 0 OrElse options.MaximumGap <= options.JoinTolerance Then Throw New ArgumentException("Suurim parandatav vahe peab olema ühendustäpsusest suurem; mõlemad peavad olema positiivsed.")
        filename = Path.GetFullPath(filename)
        Dim input = Drawing.ReadInputBytes(filename)
        Dim hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(input))
        If Encoding.ASCII.GetString(input.Take(22).ToArray()).StartsWith("AutoCAD Binary DXF", StringComparison.Ordinal) Then Throw New InvalidDataException("Parandaja vajab ASCII DXF-faili.")
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance)
        Dim header = Encoding.ASCII.GetString(input.Take(4096).ToArray())
        Dim version = Regex.Match(header, "AC(\d{4})")
        Dim page = Regex.Match(header, "\$DWGCODEPAGE\s*\r?\n\s*3\s*\r?\n\s*ANSI_(\d+)")
        Dim modern = version.Success AndAlso Integer.Parse(version.Groups(1).Value, CultureInfo.InvariantCulture) >= 1021
        Dim handleRequired = version.Success AndAlso Integer.Parse(version.Groups(1).Value, CultureInfo.InvariantCulture) >= 1012
        Dim textEncoding As Encoding = If(modern, New UTF8Encoding(False, True), Encoding.GetEncoding(If(page.Success, Integer.Parse(page.Groups(1).Value, CultureInfo.InvariantCulture), 1252)))
        Dim text = textEncoding.GetString(input).TrimStart(ChrW(&HFEFF))
        Dim newline = If(text.Contains(vbCrLf, StringComparison.Ordinal), vbCrLf, vbLf)
        Dim lines = text.Replace(vbCr, "").Split(ChrW(10))
        Dim count = lines.Length
        If count > 0 AndAlso lines(count - 1) = "" Then count -= 1
        If count Mod 2 <> 0 Then Throw New InvalidDataException("DXF-is on puudulik kood/väärtus paar.")
        Dim pairs As New List(Of Pair)
        Dim maxHandle As ULong = 0
        For index = 0 To count - 1 Step 2
            Dim code As Integer
            If Not Integer.TryParse(lines(index).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, code) Then Throw New InvalidDataException("Vigane DXF-kood.")
            pairs.Add(New Pair(code, lines(index + 1)))
            If code = 5 Then
                Dim handle As ULong
                If ULong.TryParse(lines(index + 1).Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, handle) Then maxHandle = Math.Max(maxHandle, handle)
            End If
        Next
        Dim first = -1, finish = -1, sections = 0
        For index = 1 To pairs.Count - 1
            If pairs(index).Code = 2 AndAlso pairs(index).Value.Trim() = "ENTITIES" AndAlso pairs(index - 1).Code = 0 AndAlso pairs(index - 1).Value.Trim() = "SECTION" Then
                first = index + 1 : sections += 1
            End If
            If first >= 0 AndAlso finish < 0 AndAlso pairs(index).Code = 0 AndAlso pairs(index).Value.Trim() = "ENDSEC" Then finish = index
        Next
        If sections <> 1 OrElse first < 0 OrElse finish < 0 OrElse Not pairs.Any(Function(p) p.Code = 0 AndAlso p.Value.Trim() = "EOF") Then Throw New InvalidDataException("DXF-i ENTITIES/EOF struktuur on puudulik.")
        Dim records As New List(Of Record), current As Record = Nothing
        For index = first To finish - 1
            If pairs(index).Code = 0 Then
                current = New Record With {.Kind = pairs(index).Value.Trim()}
                records.Add(current)
            End If
            If current Is Nothing Then Throw New InvalidDataException("DXF-i objektikirje on puudulik.")
            current.Data.Add(pairs(index))
        Next
        For Each item In records : item.Layer = item.Value(8, "0") : Next
        If handleRequired AndAlso records.Any(Function(r) {"LINE", "ARC", "CIRCLE"}.Contains(r.Kind) AndAlso r.Value(5) = "") Then Throw New InvalidDataException("Uuema DXF-i kontuuriobjektil puudub tunnus. Salvesta fail CAD-programmis uuesti ASCII DXF-ina.")
        Dim endpoints As New List(Of Endpoint), paths As New List(Of RepairPoint()), unsupported = 0
        Dim layers = records.Where(Function(r) {"LINE", "ARC", "CIRCLE", "LWPOLYLINE", "POLYLINE", "SPLINE", "ELLIPSE", "INSERT"}.Contains(r.Kind) AndAlso r.Value(67) <> "1").Select(Function(r) r.Layer).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(Function(name) name).ToList()
        Dim selected = records.Where(Function(r) r.Value(67) <> "1" AndAlso (String.IsNullOrEmpty(options.LayerName) OrElse options.LayerName.Equals(r.Layer, StringComparison.OrdinalIgnoreCase))).ToList()
        Dim geometry As New List(Of Record)
        For Each item In selected
            If {"TEXT", "MTEXT", "HATCH", "POINT", "ATTDEF", "ATTRIB", "SEQEND"}.Contains(item.Kind) OrElse DxfPreparation.AnnotationKinds.Contains(item.Kind) OrElse (item.Kind = "INSERT" AndAlso item.Value(2).StartsWith("*D", StringComparison.OrdinalIgnoreCase)) Then Continue For
            If Not {"LINE", "ARC", "CIRCLE"}.Contains(item.Kind) OrElse item.Number(210) <> 0 OrElse item.Number(220) <> 0 OrElse item.Number(230, 1) <> 1 OrElse item.Number(30) <> 0 OrElse (item.Kind = "LINE" AndAlso item.Number(31) <> 0) OrElse item.Number(39) <> 0 Then
                unsupported += 1 : Continue For
            End If
            geometry.Add(item)
            Dim shape As RepairPoint()
            If item.Kind = "LINE" Then
                shape = {New RepairPoint(item.Number(10), item.Number(20)), New RepairPoint(item.Number(11), item.Number(21))}
            Else
                If item.Number(40) <= 0 Then Throw New InvalidDataException("Kaare või ringi raadius peab olema positiivne.")
                Dim start = If(item.Kind = "CIRCLE", 0, item.Number(50))
                Dim sweep = If(item.Kind = "CIRCLE", 360, ((item.Number(51) - start) Mod 360 + 360) Mod 360)
                If item.Kind = "ARC" AndAlso sweep = 0 Then Throw New InvalidDataException("Nullpikkusega ARC vajab CAD-programmis kontrollimist.")
                shape = Enumerable.Range(0, 97).Select(Function(i) item.ArcPoint(start + sweep * i / 96)).ToArray()
            End If
            paths.Add(shape)
            If item.Kind <> "CIRCLE" Then
                endpoints.Add(New Endpoint With {.Point = shape(0), .Owner = item})
                endpoints.Add(New Endpoint With {.Point = shape(shape.Length - 1), .Owner = item})
            End If
        Next
        Dim cells As New Dictionary(Of (Layer As String, X As Long, Y As Long), List(Of Integer))
        For i = 0 To endpoints.Count - 1
            Dim key = Cell(endpoints(i), options.MaximumGap)
            If Not cells.ContainsKey(key) Then cells(key) = New List(Of Integer)
            cells(key).Add(i)
        Next
        Dim opens As New List(Of Integer), branches = 0
        For i = 0 To endpoints.Count - 1
            Dim point = endpoints(i).Point
            Dim close = Neighbours(i, endpoints, cells, options.MaximumGap).Count(Function(j) point.Distance(endpoints(j).Point) <= options.JoinTolerance)
            If close = 1 Then opens.Add(i)
            If close > 2 Then branches += 1
        Next
        Dim openSet = opens.ToHashSet(), choices As New Dictionary(Of Integer, List(Of Integer))
        For Each i In opens
            choices(i) = Neighbours(i, endpoints, cells, options.MaximumGap).Where(Function(j) j <> i AndAlso openSet.Contains(j) AndAlso Not Object.ReferenceEquals(endpoints(i).Owner, endpoints(j).Owner) AndAlso endpoints(i).Point.Distance(endpoints(j).Point) <= options.MaximumGap).ToList()
        Next
        Dim bridges As New List(Of RepairBridge), additions As New List(Of Pair), repaired As New HashSet(Of Integer)
        If unsupported = 0 Then
            For Each i In opens
                If repaired.Contains(i) OrElse choices(i).Count <> 1 Then Continue For
                Dim j = choices(i)(0)
                If choices(j).Count <> 1 OrElse choices(j)(0) <> i OrElse repaired.Contains(j) Then Continue For
                Dim a = endpoints(i).Point, b = endpoints(j).Point
                If geometry.Any(Function(r) Crosses(a, b, r, options.JoinTolerance)) OrElse bridges.Any(Function(bridge) SegmentsCross(a, b, bridge.Start, bridge.Finish, options.JoinTolerance)) Then Continue For
                additions.Add(New Pair(0, "LINE"))
                ' R12 allows records without handles. Do not introduce explicit
                ' handles that could collide with a reader's generated IDs.
                If handleRequired Then
                    maxHandle += 1UL
                    additions.Add(New Pair(5, maxHandle.ToString("X", CultureInfo.InvariantCulture)))
                End If
                Dim owner = endpoints(i).Owner
                If owner.OwnerHandle() <> "" Then additions.Add(New Pair(330, owner.OwnerHandle()))
                If version.Success AndAlso Integer.Parse(version.Groups(1).Value, CultureInfo.InvariantCulture) >= 1012 Then additions.Add(New Pair(100, "AcDbEntity"))
                additions.Add(New Pair(8, owner.Layer))
                For Each code In {6, 62, 370, 420, 440}
                    If owner.Value(code) <> "" Then additions.Add(New Pair(code, owner.Value(code)))
                Next
                If version.Success AndAlso Integer.Parse(version.Groups(1).Value, CultureInfo.InvariantCulture) >= 1012 Then additions.Add(New Pair(100, "AcDbLine"))
                For Each entry In New (Code As Integer, Value As Double)() {(10, a.X), (20, a.Y), (30, 0), (11, b.X), (21, b.Y), (31, 0)}
                    additions.Add(New Pair(entry.Code, entry.Value.ToString("R", CultureInfo.InvariantCulture)))
                Next
                bridges.Add(New RepairBridge(a, b, owner.Layer))
                repaired.Add(i) : repaired.Add(j)
            Next
        End If
        ' Preserve all original records, tables, curves and layouts verbatim;
        ' insert only new LINE records before the ENTITIES section terminator.
        pairs.InsertRange(finish, additions)
        For i = 0 To pairs.Count - 2
            If handleRequired AndAlso pairs(i).Code = 9 AndAlso pairs(i).Value.Trim() = "$HANDSEED" AndAlso pairs(i + 1).Code = 5 Then pairs(i + 1) = New Pair(5, (maxHandle + 1UL).ToString("X", CultureInfo.InvariantCulture))
        Next
        Dim output = textEncoding.GetBytes(String.Join(newline, pairs.SelectMany(Function(p) {p.Code.ToString(CultureInfo.InvariantCulture), p.Value})) & newline)
        Dim units = "määramata; väärtused on jooniseühikutes"
        For i = 0 To pairs.Count - 2
            If pairs(i).Code = 9 AndAlso pairs(i).Value.Trim() = "$INSUNITS" Then units = If(pairs(i + 1).Value.Trim() = "4", "mm", "DXF INSUNITS=" & pairs(i + 1).Value.Trim() & "; väärtused on jooniseühikutes")
        Next
        Return New ContourRepairPlan(filename, hash, output, records.Count, opens.Count, opens.Count - repaired.Count, branches, unsupported, units, options, bridges, layers, paths, opens.Where(Function(i) Not repaired.Contains(i)).Select(Function(i) endpoints(i).Point).ToList())
    End Function

    Private Shared Function Cell(endpoint As Endpoint, size As Double) As (Layer As String, X As Long, Y As Long)
        Return (endpoint.Owner.Layer.ToUpperInvariant(), CLng(Math.Floor(endpoint.Point.X / size)), CLng(Math.Floor(endpoint.Point.Y / size)))
    End Function
    Private Shared Iterator Function Neighbours(index As Integer, endpoints As List(Of Endpoint), cells As Dictionary(Of (Layer As String, X As Long, Y As Long), List(Of Integer)), size As Double) As IEnumerable(Of Integer)
        Dim key = Cell(endpoints(index), size)
        For dx = -1 To 1
            For dy = -1 To 1
                Dim near = (key.Layer, key.X + dx, key.Y + dy)
                If cells.ContainsKey(near) Then
                    For Each other In cells(near) : Yield other : Next
                End If
            Next
        Next
    End Function
    Private Shared Function Cross(a As RepairPoint, b As RepairPoint) As Double
        Return a.X * b.Y - a.Y * b.X
    End Function
    Private Shared Function SegmentsCross(a As RepairPoint, b As RepairPoint, c As RepairPoint, d As RepairPoint, tolerance As Double) As Boolean
        Dim r As New RepairPoint(b.X - a.X, b.Y - a.Y), s As New RepairPoint(d.X - c.X, d.Y - c.Y), q As New RepairPoint(c.X - a.X, c.Y - a.Y)
        Dim denom = Cross(r, s), length = a.Distance(b)
        If length = 0 Then Return False
        If Math.Abs(denom) < 0.000000000001 Then
            If Math.Abs(Cross(q, r)) > 0.000000000001 Then Return False
            Dim rr = r.X * r.X + r.Y * r.Y
            Dim t1 = (q.X * r.X + q.Y * r.Y) / rr
            Dim t2 = ((d.X - a.X) * r.X + (d.Y - a.Y) * r.Y) / rr
            Return Math.Min(1, Math.Max(t1, t2)) - Math.Max(0, Math.Min(t1, t2)) > tolerance / length
        End If
        Dim t = Cross(q, s) / denom, u = Cross(q, r) / denom
        Return t * length > tolerance AndAlso (1 - t) * length > tolerance AndAlso u >= 0 AndAlso u <= 1
    End Function
    Private Shared Function Crosses(a As RepairPoint, b As RepairPoint, item As Record, tolerance As Double) As Boolean
        If item.Kind = "LINE" Then Return SegmentsCross(a, b, New RepairPoint(item.Number(10), item.Number(20)), New RepairPoint(item.Number(11), item.Number(21)), tolerance)
        Dim dx = b.X - a.X, dy = b.Y - a.Y, cx = a.X - item.Number(10), cy = a.Y - item.Number(20)
        Dim aa = dx * dx + dy * dy, bb = 2 * (cx * dx + cy * dy), cc = cx * cx + cy * cy - item.Number(40) ^ 2
        Dim disc = bb * bb - 4 * aa * cc
        If aa = 0 OrElse disc < 0 Then Return False
        For Each t In {(-bb - Math.Sqrt(disc)) / (2 * aa), (-bb + Math.Sqrt(disc)) / (2 * aa)}
            If t * Math.Sqrt(aa) <= tolerance OrElse (1 - t) * Math.Sqrt(aa) <= tolerance Then Continue For
            If item.Kind = "CIRCLE" Then Return True
            Dim angle = (Math.Atan2(a.Y + t * dy - item.Number(20), a.X + t * dx - item.Number(10)) * 180 / Math.PI + 360) Mod 360
            Dim sweep = ((item.Number(51) - item.Number(50)) Mod 360 + 360) Mod 360
            If ((angle - item.Number(50)) Mod 360 + 360) Mod 360 <= sweep Then Return True
        Next
        Return False
    End Function
End Class
