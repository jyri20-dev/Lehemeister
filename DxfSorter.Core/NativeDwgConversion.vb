Imports System.IO
Imports System.Text
Imports ACadSharp
Imports ACadSharp.IO

Public NotInheritable Class NativeDwgConversion
    Private Sub New()
    End Sub

    ' This adapter preserves CAD entities. It never projects or unfolds 3D geometry.
    ' False requests the explicitly configured external converter instead.
    Public Shared Function TryConvert(source As String, output As String, ByRef reason As String, Optional report As Action(Of String) = Nothing) As Boolean
        Return ConvertCore(source, output, reason, report, Nothing, Nothing)
    End Function

    ' Detailide eraldamiseks (peaaken, 1.0.5 J7 "DXF ja DWG alates AutoCAD 2004"): kõik TryConvert-i kontrollid (dünaamiline plokk,
    ' välisviide, struktuuri ja objektide arvu võrdlus) kehtivad, kuid objekt, mida CAD-import ei kinnita, ei lükka DWG-d tagasi.
    ' Selle saatus sõltub liigist:
    '   - ExtractionKept (3DFACE, MLINE): jääb DXF-i, eraldaja otsustab ise nagu ASCII DXF-i puhul (J5: detaili kastis olev toetamata
    '     objekt annab sellele detailile vea), seega sama joonis annab DWG-na ja DXF-ina sama tulemuse;
    '   - ExtractionNonCutting (mõõdud ja viited, pildid, tabelid, abijooned): ei lähe lõikesse, jäetakse välja ja loendatakse skipped-is;
    '   - muu (REGION, 3DSOLID, BODY, MESH jt): ACadSharp ei kirjuta seda DXF-i või netDxf ei loe seda, aga see võib olla detaili kontuur
    '     või ava. Jäetakse välja, loendatakse skipped-is ja eraldi skippedGeometry-s, et kutsuja saaks kasutajat hoiatada.
    ' Teadaolev piirang (E3): eraldaja ei tea, et välja jäetud objekt oli detaili kastis, seega detail võib jääda "Valmis".
    ' skipped ja skippedGeometry on Nothing, kui midagi ei jäetud välja või teisendus ebaõnnestus ("2 x REGION, 1 x MULTILEADER").
    Public Shared Function TryConvertForExtraction(source As String, output As String, ByRef reason As String, ByRef skipped As String, Optional report As Action(Of String) = Nothing) As Boolean
        Dim skippedGeometry As String = Nothing
        Return TryConvertForExtraction(source, output, reason, skipped, skippedGeometry, report)
    End Function

    Public Shared Function TryConvertForExtraction(source As String, output As String, ByRef reason As String, ByRef skipped As String, ByRef skippedGeometry As String, Optional report As Action(Of String) = Nothing) As Boolean
        Dim counts As New Dictionary(Of String, Integer)(StringComparer.Ordinal), geometry As New Dictionary(Of String, Integer)(StringComparer.Ordinal)
        Dim converted = ConvertCore(source, output, reason, report, counts, geometry)
        skipped = If(converted, FormatCounts(counts), Nothing)
        skippedGeometry = If(converted, FormatCounts(geometry), Nothing)
        Return converted
    End Function

    ' Kasutajale nähtav kokkuvõte väljajäetud objektidest (peaaken: olekuriba ja teatekast). Nothing, kui midagi ei jäetud välja.
    Public Shared Function DescribeSkipped(skipped As String, skippedGeometry As String) As String
        If skipped Is Nothing Then Return Nothing
        If skippedGeometry Is Nothing Then Return "Detailide eraldamiseks jäeti DWG-st välja objektid, mis ei lähe lõikesse: " & skipped & "."
        Return "Detailide eraldamiseks jäeti DWG-st välja objektid, mida teisendus ei säilita: " & skipped & ". Neist võivad olla lõikegeomeetria (detaili kontuur või ava): " & skippedGeometry & ". Kui need kuuluvad detaili, ei ole eraldatud detail õige; kontrolli joonist CAD-is."
    End Function

    ' Geomeetriat kandvad objektid, mida ACadSharp kirjutab DXF-i ja loeb tagasi ning mille liigi, kihi ja asukoha eraldaja loeb.
    ' Lisa liik siia ainult koos kontrolliga (CadInputRegression.KeptGeometryInDwg).
    Private Shared ReadOnly ExtractionKept As String() = {"3DFACE", "MLINE"}
    ' Ei lähe lõikesse ega muuda ühegi detaili kontuuri: mõõdud ja viited (eraldaja jätab need ka ise vahele), pildid, kattemask,
    ' manustatud objektid, tabelid ja lõputud abijooned.
    Private Shared ReadOnly ExtractionNonCutting As String() = {"MULTILEADER", "MLEADER", "TOLERANCE", "ARC_DIMENSION", "LARGE_RADIAL_DIMENSION", "IMAGE", "WIPEOUT", "OLE2FRAME", "PDFUNDERLAY", "DWFUNDERLAY", "DGNUNDERLAY", "ACAD_TABLE", "RAY", "XLINE"}

    Private Shared Function FormatCounts(counts As Dictionary(Of String, Integer)) As String
        If counts.Count = 0 Then Return Nothing
        Return String.Join(", ", counts.OrderByDescending(Function(item) item.Value).ThenBy(Function(item) item.Key, StringComparer.Ordinal).Select(Function(item) item.Value.ToString(Globalization.CultureInfo.InvariantCulture) & " x " & item.Key))
    End Function

    Private Shared Sub Increment(counts As Dictionary(Of String, Integer), kind As String)
        counts(kind) = If(counts.ContainsKey(kind), counts(kind), 0) + 1
    End Sub

    Private Shared Function ConvertCore(source As String, output As String, ByRef reason As String, report As Action(Of String), skippedCounts As Dictionary(Of String, Integer), geometryCounts As Dictionary(Of String, Integer)) As Boolean
        If File.Exists(output) Then Throw New IOException("Väljundfail on juba olemas: " & output)
        Dim created As Boolean = False
        reason = Nothing
        Try
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance)
            Dim notifications As New List(Of String)
            Dim notify As NotificationEventHandler =
                Sub(sender, entry)
                    Dim message = entry.NotificationType.ToString() & ": " & entry.Message
                    If report IsNot Nothing Then report(message)
                    ' Geomeetriat mitte mõjutav hoiatus (DwgNotices, nt puuduv reaktor) ei lükka päris AutoCADi DWG-d tagasi.
                    If (entry.NotificationType = NotificationType.Warning OrElse entry.NotificationType = NotificationType.NotImplemented) AndAlso entry.Exception Is Nothing AndAlso DwgNotices.IsHarmless(entry.Message) Then Return
                    If entry.NotificationType = NotificationType.NotImplemented OrElse entry.NotificationType = NotificationType.NotSupported OrElse entry.NotificationType = NotificationType.Error OrElse entry.NotificationType = NotificationType.Warning OrElse entry.Exception IsNot Nothing Then notifications.Add(message)
                End Sub
            Dim document As CadDocument
            Using snapshot As New MemoryStream(Drawing.ReadInputBytes(source), False)
                document = DwgReader.Read(snapshot, New DwgReaderConfiguration With {.Failsafe = False, .KeepUnknownEntities = True, .KeepUnknownNonGraphicalObjects = True, .IgnoreProxyGraphics = False}, notify)
            End Using
            If notifications.Count > 0 Then Throw New InvalidDataException(String.Join(Environment.NewLine, notifications))
            If document.Entities.Count = 0 Then Throw New InvalidDataException("DWG mudeliruumis puuduvad objektid.")
            Dim supported As New HashSet(Of String)(StringComparer.Ordinal) From {"LINE", "ARC", "CIRCLE", "LWPOLYLINE", "POLYLINE", "TEXT", "MTEXT", "INSERT", "ATTRIB", "ATTDEF", "ELLIPSE", "SPLINE", "DIMENSION", "HATCH", "POINT", "SOLID", "TRACE", "LEADER", "VIEWPORT"}
            For Each block In document.BlockRecords
                If block.IsDynamic Then Throw New InvalidDataException("DWG dünaamiline plokk vajab välist teisendajat: " & block.Name)
                If block.BlockEntity.Flags.HasFlag(ACadSharp.Blocks.BlockTypeFlags.XRef) OrElse block.BlockEntity.Flags.HasFlag(ACadSharp.Blocks.BlockTypeFlags.XRefOverlay) Then Throw New InvalidDataException("DWG sisaldab välist plokiviidet: " & block.Name)
                For Each entity In block.Entities.ToList()
                    If supported.Contains(entity.ObjectName) Then Continue For
                    If skippedCounts Is Nothing Then Throw New InvalidDataException("Sisseehitatud DWG-lugeja ei kinnita objekti säilimist: " & entity.ObjectName & "; kiht=" & entity.Layer.Name)
                    ' Detailide eraldamisel (vt TryConvertForExtraction): säilitatav objekt jääb DXF-i, muu jäetakse välja ja loendatakse.
                    If ExtractionKept.Contains(entity.ObjectName) Then Continue For
                    block.Entities.Remove(entity)
                    Increment(skippedCounts, entity.ObjectName)
                    If Not ExtractionNonCutting.Contains(entity.ObjectName) Then Increment(geometryCounts, entity.ObjectName)
                Next
            Next
            Dim expected = DescribeStructure(document)
            ' FileMode.CreateNew prevents races and never replaces an existing file.
            Using destination As New FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None)
                created = True
                DxfWriter.Write(destination, document, False, Nothing, notify)
            End Using
            If notifications.Count > 0 Then Throw New InvalidDataException(String.Join(Environment.NewLine, notifications))
            Dim reread = DxfReader.Read(output, notify)
            If notifications.Count > 0 OrElse DescribeStructure(reread) <> expected Then Throw New InvalidDataException("DWG→DXF objektide, kihtide või plokkide kontroll ebaõnnestus.")
            ' netDxf-i taaslugemine on lisateave, mitte otsustaja: netDxf ei loe kõike, mida ACadSharp kirjutab (nt ploki SPLINE tiitelploki
            ' logos lõpetas kogu dokumendi lugemise), aga eraldaja loeb DXF-i oma tekstilugejaga ega vaja netDxf-i. Varem lükkas see rida
            ' päris AutoCAD 2026 DWG vaikselt tagasi. Erinevus kirjutatakse logisse (report).
            Dim checked = netDxf.DxfDocument.Load(output)
            Dim netDxfNotice As String = Nothing
            If checked Is Nothing Then
                netDxfNotice = "netDxf ei lugenud teisendatud DXF-i (nt plokis olev SPLINE); eraldaja kasutab oma lugejat."
            ElseIf checked.Entities.All.Count() <> document.Entities.Count Then
                netDxfNotice = "netDxf luges mudeliruumist " & checked.Entities.All.Count().ToString(Globalization.CultureInfo.InvariantCulture) & " objekti, ACadSharp " & document.Entities.Count.ToString(Globalization.CultureInfo.InvariantCulture) & "; eraldaja kasutab oma lugejat."
            End If
            If netDxfNotice IsNot Nothing AndAlso report IsNot Nothing Then report("Kontroll: " & netDxfNotice)
            If report IsNot Nothing Then report("ACadSharp 3.8.0: DWG→DXF; mudeliobjekte=" & document.Entities.Count.ToString() & "; plokke=" & document.BlockRecords.Count.ToString())
            Return True
        Catch ex As Exception When Not (TypeOf ex Is OutOfMemoryException OrElse TypeOf ex Is StackOverflowException)
            reason = ex.Message
            If created Then File.Delete(output)
            Return False
        End Try
    End Function

    Friend Shared Function DescribeStructure(document As CadDocument) As String
        Dim parts As New List(Of String) From {"Units=" & document.Header.InsUnits.ToString()}
        For Each block In document.BlockRecords.OrderBy(Function(item) item.Name, StringComparer.Ordinal)
            parts.Add("Block=" & block.Name)
            For Each group In block.Entities.GroupBy(Function(entity) entity.ObjectName & ":" & entity.Layer.Name).OrderBy(Function(item) item.Key, StringComparer.Ordinal)
                parts.Add(group.Key & "=" & group.Count().ToString(Globalization.CultureInfo.InvariantCulture))
            Next
            For Each entity In block.Entities.OfType(Of ACadSharp.Entities.Insert)()
                parts.Add("Insert=" & entity.Block.Name & ":" & PointText(entity.InsertPoint) & ":" & ScalarText(entity.Rotation) & ":" & ScalarText(entity.XScale) & ":" & ScalarText(entity.YScale) & ":" & ScalarText(entity.ZScale))
                For Each attribute In entity.Attributes.OrderBy(Function(item) item.Tag, StringComparer.Ordinal)
                    parts.Add("Attribute=" & attribute.Tag & ":" & attribute.Value)
                Next
            Next
            For Each entity In block.Entities
                If TypeOf entity Is ACadSharp.Entities.Line Then
                    Dim line = DirectCast(entity, ACadSharp.Entities.Line)
                    parts.Add("Line=" & PointText(line.StartPoint) & ":" & PointText(line.EndPoint))
                ElseIf TypeOf entity Is ACadSharp.Entities.Arc Then
                    Dim arc = DirectCast(entity, ACadSharp.Entities.Arc)
                    parts.Add("Arc=" & PointText(arc.Center) & ":" & PointText(arc.Normal) & ":" & ScalarText(arc.Radius) & ":" & ScalarText(arc.StartAngle) & ":" & ScalarText(arc.EndAngle))
                ElseIf TypeOf entity Is ACadSharp.Entities.Circle Then
                    Dim circle = DirectCast(entity, ACadSharp.Entities.Circle)
                    parts.Add("Circle=" & PointText(circle.Center) & ":" & PointText(circle.Normal) & ":" & ScalarText(circle.Radius))
                ElseIf TypeOf entity Is ACadSharp.Entities.MText Then
                    parts.Add("MText=" & DirectCast(entity, ACadSharp.Entities.MText).Value)
                ElseIf TypeOf entity Is ACadSharp.Entities.TextEntity Then
                    parts.Add("Text=" & DirectCast(entity, ACadSharp.Entities.TextEntity).Value)
                End If
            Next
        Next
        Return String.Join(vbLf, parts)
    End Function

    Private Shared Function ScalarText(value As Double) As String
        Return Math.Round(value, 10).ToString("R", Globalization.CultureInfo.InvariantCulture)
    End Function

    Private Shared Function PointText(value As CSMath.XYZ) As String
        Return ScalarText(value.X) & "," & ScalarText(value.Y) & "," & ScalarText(value.Z)
    End Function
End Class
