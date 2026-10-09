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
                For Each entity In block.Entities
                    If Not supported.Contains(entity.ObjectName) Then Throw New InvalidDataException("Sisseehitatud DWG-lugeja ei kinnita objekti säilimist: " & entity.ObjectName & "; kiht=" & entity.Layer.Name)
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
            Dim checked = netDxf.DxfDocument.Load(output)
            If checked Is Nothing OrElse checked.Entities.All.Count() <> document.Entities.Count Then Throw New InvalidDataException("DWG→DXF sõltumatu netDxf mudeliruumi kontroll ebaõnnestus.")
            If report IsNot Nothing Then report("ACadSharp 3.8.0: DWG→DXF; mudeliobjekte=" & document.Entities.Count.ToString() & "; plokke=" & document.BlockRecords.Count.ToString())
            Return True
        Catch ex As Exception When Not (TypeOf ex Is OutOfMemoryException OrElse TypeOf ex Is StackOverflowException)
            reason = ex.Message
            If created Then File.Delete(output)
            Return False
        End Try
    End Function

    Private Shared Function DescribeStructure(document As CadDocument) As String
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
