Imports System.IO
Imports DxfSorter.StepImport
Imports netDxf
Imports netDxf.Entities
Imports netDxf.Tables
Imports netDxf.Units

Namespace Bending

    Public NotInheritable Class PairedTrayBlank
        Private ReadOnly cutters As List(Of EntityObject)
        Private ReadOnly protectedX As List(Of (Low As Double, High As Double))
        Private ReadOnly protectedY As List(Of (Low As Double, High As Double))
        Friend ReadOnly Origin As Vector2
        Public ReadOnly Property Width As Double
        Public ReadOnly Property Height As Double

        Friend Sub New(document As DxfDocument)
            If document.DrawingVariables.InsUnits <> DrawingUnits.Millimeters AndAlso document.DrawingVariables.InsUnits <> DrawingUnits.Unitless Then
                Throw New InvalidDataException("DXF-laotus peab olema millimeetrites.")
            End If
            cutters = document.Entities.All.Where(Function(entity) entity.IsVisible AndAlso entity.Layer.IsVisible AndAlso Not entity.Layer.IsFrozen AndAlso
                Not IsBendMarker(entity) AndAlso
                Not (TypeOf entity Is Text OrElse TypeOf entity Is MText OrElse TypeOf entity Is Dimension OrElse TypeOf entity Is Leader)).ToList()
            If cutters.Count = 0 Then Throw New InvalidDataException("DXF-is ei ole lõikekontuuri.")
            Dim measured = cutters.SelectMany(AddressOf SamplePoints).ToList()
            If measured.Count = 0 OrElse measured.Any(Function(p) Math.Abs(p.Z) > 0.001 OrElse Not Double.IsFinite(p.X) OrElse Not Double.IsFinite(p.Y)) Then
                Throw New InvalidDataException("DXF-laotus peab olema XY-tasandil.")
            End If
            origin = New Vector2(measured.Min(Function(p) p.X), measured.Min(Function(p) p.Y))
            Width = measured.Max(Function(p) p.X) - origin.X
            Height = measured.Max(Function(p) p.Y) - origin.Y
            protectedX = New List(Of (Low As Double, High As Double))
            protectedY = New List(Of (Low As Double, High As Double))
            For Each curve In cutters.Where(Function(entity) Not IsStraight(entity))
                Dim points = ControlBounds(curve)
                protectedX.Add((points.Min(Function(p) p.X) - origin.X, points.Max(Function(p) p.X) - origin.X))
                protectedY.Add((points.Min(Function(p) p.Y) - origin.Y, points.Max(Function(p) p.Y) - origin.Y))
            Next
        End Sub

        Friend Shared Function IsBendMarker(entity As EntityObject) As Boolean
            Dim layer = entity.Layer.Name.Trim()
            If String.Equals(layer, StepFlatExport.BendLayer, StringComparison.OrdinalIgnoreCase) OrElse
                String.Equals(layer, "Bend Centerline (ISO)", StringComparison.OrdinalIgnoreCase) Then Return True
            If Not (TypeOf entity Is Line OrElse TypeOf entity Is Polyline2D) Then Return False
            Dim color = If(entity.Color.IsByLayer, entity.Layer.Color, entity.Color)
            Return If(color.UseTrueColor, color.R = 0 AndAlso color.G > 0 AndAlso color.B = 0, color.Index = 3)
        End Function

        Public Shared Function Load(path As String) As PairedTrayBlank
            Return New PairedTrayBlank(BendDxf.Load(path, strict:=True))
        End Function

        Public Shared Function FoldedLengths(length As Double, marks As Double(), finished As Double, angle As Double, radius As Double, thickness As Double) As Double()
            Dim outerRadius = radius + thickness
            Dim turn = Math.Abs(angle) * Math.PI / 180
            Dim coreSpan = marks(1) - marks(0)
            Dim slope = Math.Max(0, Math.Cos(turn))
            ' Madala painde korral ulatub äär kaarest kaugemale. Teraval paindel määravad gabariidi väliskaared.
            Dim projection = coreSpan + 2 * outerRadius * Math.Sin(Math.Min(turn, Math.PI / 2)) + (length - coreSpan) * slope
            Dim allowance = (projection - finished) / (1 + slope)
            Dim deduction = 2 * outerRadius * Math.Tan(turn / 2) - allowance
            Dim virtualBase = coreSpan + deduction
            Return {marks(0) + deduction / 2, virtualBase, length - marks(1) + deduction / 2}
        End Function

        Public Shared Function ToolAdjustedLengths(nominal As Double(), angles As Double(), nominalRadius As Double, toolRadii As Double()) As Double()
            Dim actual = DirectCast(nominal.Clone(), Double())
            For bend = 0 To 1
                If angles(bend) <= 0 Then Continue For
                Dim turn = angles(bend) * Math.PI / 180
                Dim radiusChange = toolRadii(bend) - nominalRadius
                Dim setbackChange = radiusChange * Math.Tan(turn / 2)
                ' Ääre sirge osa ja karbi välimine gabariit säilivad ka tööriistast tingitud raadiuse muutusel.
                actual(2 * bend) += setbackChange
                actual(1) += setbackChange - radiusChange * Math.Sin(Math.Min(turn, Math.PI / 2))
            Next
            Return actual
        End Function

        Public Function Original(x As Double(), y As Double(), thickness As Double, Optional marks As IReadOnlyList(Of FlatBendLine) = Nothing) As FlatPattern
            Return Build(x, y, x, y, Width, Height, thickness, Nothing, Nothing, marks).Pattern
        End Function

        Public Function Resize(x As Double(), y As Double(), primary As FlatResult, cross As FlatResult,
                               Optional marks As IReadOnlyList(Of FlatBendLine) = Nothing) As PairedFlatDrawing
            Return Build(x, y, primary.BendLines, cross.BendLines, primary.FlatLength, cross.FlatLength, primary.Thickness, primary, cross, marks)
        End Function

        Private Function Build(x As Double(), y As Double(), newX As Double(), newY As Double(), widthMm As Double, heightMm As Double,
                               thickness As Double, primary As FlatResult, cross As FlatResult, marks As IReadOnlyList(Of FlatBendLine)) As PairedFlatDrawing
            Dim mapX As New AxisMap({0.0, x(0), x(1), Width}, {0.0, newX(0), newX(1), widthMm}, protectedX)
            Dim mapY As New AxisMap({0.0, y(0), y(1), Height}, {0.0, newY(0), newY(1), heightMm}, protectedY)
            Dim output As New DxfDocument(Header.DxfVersion.AutoCad2010)
            output.DrawingVariables.InsUnits = DrawingUnits.Millimeters
            Dim preview As New DxfDocument
            For Each cutter In cutters
                Dim copy As EntityObject
                If IsStraight(cutter) Then
                    copy = MapStraight(cutter, mapX, mapY)
                    copy.Layer = DirectCast(cutter.Layer.Clone(), Layer)
                    copy.Color = cutter.Color
                Else
                    Dim anchor = ControlBounds(cutter)(0)
                    copy = DirectCast(cutter.Clone(), EntityObject)
                    ' Muutusenihe jääb kogu ringi, kaare või splaini ulatuses samaks.
                    copy.TransformBy(Matrix3.Identity, New Vector3(mapX.Position(anchor.X - origin.X) - anchor.X, mapY.Position(anchor.Y - origin.Y) - anchor.Y, 0))
                End If
                output.Entities.Add(copy)
                If TypeOf copy Is Arc OrElse TypeOf copy Is Spline Then
                    preview.Entities.Add(New Polyline2D(SamplePoints(copy).Select(Function(p) New Vector2(p.X, p.Y)), False))
                Else
                    preview.Entities.Add(DirectCast(copy.Clone(), EntityObject))
                End If
            Next
            Dim pattern = BendDrawingLayout.FromDrawing(preview)
            pattern.Thickness = thickness
            If marks Is Nothing Then
                For i = 0 To 1
                    pattern.BendLines.Add(Marking(newX(i), newY(0), newX(i), newY(1), i, primary))
                Next
                For i = 0 To 1
                    pattern.BendLines.Add(Marking(newX(0), newY(i), newX(1), newY(i), 2 + i, cross))
                Next
            Else
                For Each mark In marks
                    pattern.BendLines.Add(Marking(mapX.Position(mark.X1), mapY.Position(mark.Y1), mapX.Position(mark.X2),
                        mapY.Position(mark.Y2), mark.BendIndex, If(mark.BendIndex < 2, primary, cross)))
                Next
            End If
            Return New PairedFlatDrawing With {.Drawing = output, .Pattern = pattern}
        End Function

        Private Shared Function Marking(x1 As Double, y1 As Double, x2 As Double, y2 As Double, index As Integer, section As FlatResult) As FlatBendLine
            Dim line As New FlatBendLine With {.X1 = x1, .Y1 = y1, .X2 = x2, .Y2 = y2, .BendIndex = index}
            If section IsNot Nothing Then
                line.Angle = section.Angles(index Mod 2)
                line.Up = section.Ups(index Mod 2)
                line.Radius = section.RadiusAt(index Mod 2)
            End If
            Return line
        End Function

        Private Function MapStraight(entity As EntityObject, mapX As AxisMap, mapY As AxisMap) As EntityObject
            Dim points = SamplePoints(entity).Select(Function(p) New Vector2(p.X - origin.X, p.Y - origin.Y)).ToList()
            Dim polyline = TryCast(entity, Polyline2D)
            Dim closed = polyline IsNot Nothing AndAlso polyline.IsClosed
            If closed Then points.Add(points(0))
            Dim mapped As New List(Of Vector2) From {New Vector2(mapX.Position(points(0).X), mapY.Position(points(0).Y))}
            For i = 1 To points.Count - 1
                Dim a = points(i - 1), b = points(i)
                For Each t In mapX.Crossings(a.X, b.X).Concat(mapY.Crossings(a.Y, b.Y)).Append(1.0).Distinct().OrderBy(Function(value) value)
                    mapped.Add(New Vector2(mapX.Position(a.X + t * (b.X - a.X)), mapY.Position(a.Y + t * (b.Y - a.Y))))
                Next
            Next
            If TypeOf entity Is Line AndAlso mapped.Count = 2 Then Return New Line(mapped(0), mapped(1))
            If closed Then mapped.RemoveAt(mapped.Count - 1)
            Return New Polyline2D(mapped, closed)
        End Function

        Private Shared Function IsStraight(entity As EntityObject) As Boolean
            Dim polyline = TryCast(entity, Polyline2D)
            Return TypeOf entity Is Line OrElse (polyline IsNot Nothing AndAlso polyline.Vertexes.All(Function(vertex) vertex.Bulge = 0))
        End Function

        Private Shared Function SamplePoints(entity As EntityObject) As List(Of Vector3)
            Select Case entity.Type
                Case EntityType.Line
                    Dim line = DirectCast(entity, Line)
                    Return New List(Of Vector3) From {line.StartPoint, line.EndPoint}
                Case EntityType.Polyline2D
                    Dim polyline = DirectCast(entity, Polyline2D)
                    If polyline.Normal.Z < 0.999999 OrElse Math.Abs(polyline.Thickness) > 0.001 Then Throw New InvalidDataException("Laotuse polüjoon peab olema XY-tasandil.")
                    Return polyline.Vertexes.Select(Function(v) New Vector3(v.Position.X, v.Position.Y, polyline.Elevation)).ToList()
                Case EntityType.Circle
                    Return ControlBounds(entity)
                Case EntityType.Arc
                    Dim arc = DirectCast(entity, Arc)
                    Return arc.ToPolyline2D(96).Vertexes.Select(Function(v) New Vector3(v.Position.X, v.Position.Y, arc.Center.Z)).ToList()
                Case EntityType.Spline
                    Return DirectCast(entity, Spline).ToPolyline3D(128).Vertexes.ToList()
                Case Else
                    Throw New InvalidDataException("DXF-laotus sisaldab tundmatut lõikeobjekti " & entity.Type.ToString() & ".")
            End Select
        End Function

        Private Shared Function ControlBounds(entity As EntityObject) As List(Of Vector3)
            If TypeOf entity Is Spline Then
                Dim spline = DirectCast(entity, Spline)
                Return spline.ControlPoints.Concat(spline.FitPoints).ToList()
            End If
            If TypeOf entity Is Arc OrElse TypeOf entity Is Circle Then
                Dim arc = TryCast(entity, Arc), circle = TryCast(entity, Circle)
                Dim centre = If(arc IsNot Nothing, arc.Center, circle.Center)
                Dim normal = If(arc IsNot Nothing, arc.Normal, circle.Normal)
                Dim radius = If(arc IsNot Nothing, arc.Radius, circle.Radius)
                If normal.Z < 0.999999 Then Throw New InvalidDataException("Laotuse kaared ja ringid peavad paiknema XY-tasandil.")
                Return New List(Of Vector3) From {New Vector3(centre.X - radius, centre.Y - radius, centre.Z), New Vector3(centre.X + radius, centre.Y + radius, centre.Z)}
            End If
            If TypeOf entity Is Polyline2D Then
                Return DirectCast(entity, Polyline2D).Explode().SelectMany(AddressOf ControlBounds).ToList()
            End If
            Return SamplePoints(entity)
        End Function

        Private Class AxisMap
            Private ReadOnly changes As New List(Of (Start As Double, Finish As Double, Delta As Double))

            Public Sub New(source As Double(), target As Double(), protectedRanges As List(Of (Low As Double, High As Double)))
                For i = 0 To source.Length - 2
                    Dim begin = source(i), finish = source(i + 1)
                    Dim nextLength = target(i + 1) - target(i)
                    Dim delta = nextLength - (finish - begin)
                    If nextLength <= 0 Then Throw New InvalidDataException("Uued paindejooned peavad jääma kontuuri sisse ja olema õiges järjekorras.")
                    If Math.Abs(delta) < 0.000001 Then Continue For
                    Dim gaps As New List(Of (Start As Double, Finish As Double))
                    Dim cursor = begin
                    For Each blocked In protectedRanges.Where(Function(item) item.High >= begin AndAlso item.Low <= finish).OrderBy(Function(item) item.Low)
                        If blocked.Low > cursor Then gaps.Add((cursor, blocked.Low))
                        cursor = Math.Max(cursor, blocked.High)
                    Next
                    If cursor < finish Then gaps.Add((cursor, finish))
                    If gaps.Count = 0 Then Throw New InvalidDataException("Pinnalaotuse pikkust ei saa muuta ilma ava või kõvera kuju muutmata.")
                    Dim gap = gaps.OrderByDescending(Function(item) item.Finish - item.Start).First()
                    Dim clearance = Math.Min(0.5, (gap.Finish - gap.Start) / 10)
                    If gap.Finish - gap.Start - 2 * clearance + delta <= 0 Then
                        Throw New InvalidDataException("Uus mõõt on liiga lühike, et DXF-i kaari ja avasid säilitada.")
                    End If
                    changes.Add((gap.Start + clearance, gap.Finish - clearance, delta))
                Next
            End Sub

            Public Function Position(value As Double) As Double
                Return value + changes.Sum(Function(item) item.Delta * Math.Clamp((value - item.Start) / (item.Finish - item.Start), 0, 1))
            End Function

            Public Function Crossings(a As Double, b As Double) As IEnumerable(Of Double)
                If a = b Then Return Enumerable.Empty(Of Double)()
                Return changes.SelectMany(Function(item) {item.Start, item.Finish}).Select(Function(edge) (edge - a) / (b - a)).
                    Where(Function(t) t > 0.000000001 AndAlso t < 0.999999999)
            End Function
        End Class
    End Class

    Public Class PairedFlatDrawing
        Public Property Drawing As DxfDocument
        Public Property Pattern As FlatPattern

        Public Function Export(folder As String, baseName As String, includeMarkings As Boolean) As String
            Directory.CreateDirectory(folder)
            Dim target = Path.Combine(folder, StepFlatExport.FileNameFor(baseName, Pattern))
            Dim document = New DxfDocument(Header.DxfVersion.AutoCad2010)
            document.DrawingVariables.InsUnits = DrawingUnits.Millimeters
            For Each entity In Drawing.Entities.All
                document.Entities.Add(DirectCast(entity.Clone(), EntityObject))
            Next
            If includeMarkings Then
                Dim layer As New Layer(StepFlatExport.BendLayer) With {.Color = AciColor.Green}
                For Each marking In Pattern.BendLines
                    document.Entities.Add(New Line(New Vector2(marking.X1, marking.Y1), New Vector2(marking.X2, marking.Y2)) With {.Layer = layer})
                Next
            End If
            Dim temporary = Path.Combine(folder, ".paired-" & Guid.NewGuid().ToString("N") & ".dxf")
            Try
                Using serialized As New MemoryStream
                    If Not document.Save(serialized) Then Throw New IOException("DXF-i ei saanud salvestada.")
                    File.WriteAllBytes(temporary, Global.DxfSorter.Drawing.NormalizeRasterOwner(serialized.ToArray()))
                End Using
                Dim reopened = DxfStructureCheck.Load(temporary)
                If reopened Is Nothing OrElse reopened.Entities.All.Count() <> document.Entities.All.Count() Then Throw New IOException("Salvestatud DXF-i kontroll ebaõnnestus.")
                File.Move(temporary, target)
                Return target
            Finally
                File.Delete(temporary)
            End Try
        End Function
    End Class
End Namespace
