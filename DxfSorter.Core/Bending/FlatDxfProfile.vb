Imports System.Globalization
Imports System.IO
Imports System.Text
Imports DxfSorter.StepImport
Imports netDxf
Imports netDxf.Entities
Imports netDxf.Units

Namespace Bending

    ''' <summary>A DXF blank with parallel bend lines or four tray bends.</summary>
    Public NotInheritable Class FlatDxfProfile
        Private Const Tolerance As Double = 0.02
        Private ReadOnly reliefRadii As Double()
        Private ReadOnly nativeTray As PairedTrayBlank

        Public ReadOnly Property StripWidths As Double()
        Public ReadOnly Property BendPositions As Double()
        Public ReadOnly Property Width As Double
        Public ReadOnly Property FlatLength As Double
        Public ReadOnly Property AssumedMillimeters As Boolean
        Public ReadOnly Property CrossStripWidths As Double()
        Public ReadOnly Property CrossBendPositions As Double()
        Public ReadOnly Property OriginalPattern As FlatPattern
        Public ReadOnly Property IsTray As Boolean
            Get
                Return CrossBendPositions.Length > 0
            End Get
        End Property

        Private Sub New(strips As Double(), positions As Double(), width As Double, length As Double, assumedMillimeters As Boolean,
            Optional crossStrips As Double() = Nothing, Optional crossPositions As Double() = Nothing, Optional pattern As FlatPattern = Nothing,
            Optional radii As Double() = Nothing, Optional nativeTray As PairedTrayBlank = Nothing)
            StripWidths = strips
            BendPositions = positions
            Me.Width = width
            FlatLength = length
            Me.AssumedMillimeters = assumedMillimeters
            CrossStripWidths = If(crossStrips, Array.Empty(Of Double)())
            CrossBendPositions = If(crossPositions, Array.Empty(Of Double)())
            OriginalPattern = pattern
            reliefRadii = radii
            Me.nativeTray = nativeTray
        End Sub

        Public Shared Function Load(fileName As String) As FlatDxfProfile
            Dim bytes = Drawing.ReadInputBytes(fileName)
            Dim document = If(IsLegacy(bytes), LoadLegacy(bytes), DxfStructureCheck.Load(bytes))
            Return FromDrawing(document)
        End Function

        Public Shared Function FromDrawing(document As DxfDocument) As FlatDxfProfile
            If document Is Nothing Then Throw New InvalidDataException("DXF-i ei saanud avada.")
            Try
                Return ReadSimpleBlank(document)
            Catch ex As InvalidDataException
                Dim tray = TryReadNativeTray(document)
                If tray IsNot Nothing Then Return tray
                Throw
            End Try
        End Function

        Private Shared Function ReadSimpleBlank(document As DxfDocument) As FlatDxfProfile
            Dim units = document.DrawingVariables.InsUnits
            Dim unitless = units = DrawingUnits.Unitless
            Dim scale = If(unitless, 1.0, UnitHelper.ConversionFactor(units, DrawingUnits.Millimeters))
            If Not Double.IsFinite(scale) OrElse scale <= 0 Then Throw New InvalidDataException("DXF-i mõõtühikut ei saanud millimeetriteks teisendada.")
            Dim outline As New List(Of (A As Vector3, B As Vector3))
            Dim markers As New List(Of (A As Vector3, B As Vector3))
            Dim arcs As New List(Of (Piece As DrawSegment, Z As Double))
            For Each entity In document.Entities.All
                If Not entity.IsVisible OrElse Not entity.Layer.IsVisible OrElse entity.Layer.IsFrozen Then Continue For
                If TypeOf entity Is Text OrElse TypeOf entity Is MText OrElse TypeOf entity Is Dimension OrElse TypeOf entity Is Leader Then Continue For

                Dim color = If(entity.Color.IsByLayer, entity.Layer.Color, entity.Color)
                Dim marked = PairedTrayBlank.IsBendMarker(entity)
                Dim white = If(color.UseTrueColor, color.R = 255 AndAlso color.G = 255 AndAlso color.B = 255, color.Index = 7 OrElse color.IsByBlock)
                If Not marked AndAlso Not white Then
                    Throw New InvalidDataException("DXF-i lõik peab olema valge kontuur või roheline paindejoon. Paindejooned võib märkida ka kihile BEND.")
                End If
                Dim target = If(marked, markers, outline)
                Dim pieces As IEnumerable(Of EntityObject) = {entity}
                If TypeOf entity Is Polyline2D Then
                    Dim polyline = DirectCast(entity, Polyline2D)
                    If Not Double.IsFinite(polyline.Thickness) OrElse Math.Abs(polyline.Thickness * scale) > Tolerance Then
                        Throw New InvalidDataException("DXF-i pinnalaotus peab olema tasapinnaline.")
                    End If
                    If polyline.Vertexes.Any(Function(vertex) vertex.StartWidth <> 0 OrElse vertex.EndWidth <> 0) Then
                        Throw New InvalidDataException("DXF-i pinnalaotuse polüjoon peab olema ilma joonelaiuseta.")
                    End If
                    pieces = polyline.Explode()
                End If
                For Each piece In pieces
                    If TypeOf piece Is Line Then
                        AddLine(target, DirectCast(piece, Line), scale)
                    ElseIf TypeOf piece Is Arc AndAlso target Is outline Then
                        Dim curve = DirectCast(piece, Arc)
                        Dim centre = curve.Center * scale, radius = curve.Radius * scale
                        If curve.Normal.Z < 0.999999 OrElse Not Double.IsFinite(curve.Thickness) OrElse Math.Abs(curve.Thickness * scale) > Tolerance OrElse
                            Not Double.IsFinite(centre.X) OrElse Not Double.IsFinite(centre.Y) OrElse Not Double.IsFinite(centre.Z) OrElse
                            Not Double.IsFinite(radius) OrElse Not Double.IsFinite(curve.StartAngle) OrElse Not Double.IsFinite(curve.EndAngle) Then
                            Throw New InvalidDataException("DXF-i paindekasti nurgakaar peab asuma XY-tasapinnas.")
                        End If
                        arcs.Add((DrawSegment.Arc(centre.X, centre.Y, radius, curve.StartAngle * Math.PI / 180, curve.EndAngle * Math.PI / 180), centre.Z))
                    Else
                        Throw New InvalidDataException("DXF-i pinnalaotuse kontuur ja paindejooned peavad koosnema sirglõikudest või kasti nurgakaartest. Leiti " & piece.Type.ToString() & ".")
                    End If
                Next
            Next

            If markers.Count = 0 Then Throw New InvalidDataException("DXF-is ei leitud rohelist paindejoont ega BEND-kihti.")
            If outline.Count < 4 Then Throw New InvalidDataException("DXF-is puudub suletud valge ristkülikukontuur.")
            Dim first = markers.OrderByDescending(Function(piece) Vector3.Distance(piece.A, piece.B)).First()
            Dim boundsZ = outline.Concat(markers).SelectMany(Function(piece) {piece.A.Z, piece.B.Z}).Concat(arcs.Select(Function(curve) curve.Z)).ToArray()
            If boundsZ.Max() - boundsZ.Min() > Tolerance Then Throw New InvalidDataException("Kontuur ja paindejooned peavad asuma samas XY-tasapinnas.")

            Dim vertical = markers.Where(Function(piece) Near(piece.A.X, piece.B.X)).OrderBy(Function(piece) piece.A.X).ToList()
            Dim horizontal = markers.Where(Function(piece) Near(piece.A.Y, piece.B.Y)).OrderBy(Function(piece) piece.A.Y).ToList()
            If markers.Count = 4 AndAlso vertical.Count = 2 AndAlso horizontal.Count = 2 Then
                Return BuildTray(outline, arcs.Select(Function(curve) curve.Piece).ToList(), vertical, horizontal, unitless)
            End If
            If arcs.Count > 0 Then Throw New InvalidDataException("Nurgakaared on toetatud nelja rõht- ja püstpaindejoonega paindekastil.")

            ' X on paindejoontega risti. Valime suuna, et samad jooned annaksid järjestusest sõltumata samad ääred.
            Dim dx = first.B.X - first.A.X, dy = first.B.Y - first.A.Y
            Dim magnitude = Math.Sqrt(dx * dx + dy * dy)
            If magnitude <= Tolerance Then Throw New InvalidDataException("DXF-i paindejoon on liiga lühike.")
            Dim ux = dy / magnitude, uy = -dx / magnitude
            If If(Math.Abs(ux) >= Math.Abs(uy), ux, uy) < 0 Then
                ux = -ux
                uy = -uy
            End If
            Dim project = Function(point As Vector3) New Vector2((point.X - first.A.X) * ux + (point.Y - first.A.Y) * uy,
                                                               (point.Y - first.A.Y) * ux - (point.X - first.A.X) * uy)
            Dim sides = outline.Select(Function(piece) (A:=project(piece.A), B:=project(piece.B))).ToList()
            Dim corners = sides.SelectMany(Function(piece) {piece.A, piece.B}).ToArray()
            Dim minX = corners.Min(Function(p) p.X), maxX = corners.Max(Function(p) p.X)
            Dim minY = corners.Min(Function(p) p.Y), maxY = corners.Max(Function(p) p.Y)
            If maxX - minX <= Tolerance OrElse maxY - minY <= Tolerance Then Throw New InvalidDataException("Ristkülikukontuuri mõlemad mõõdud peavad olema positiivsed.")
            VerifyOutline(sides, minX, maxX, minY, maxY)

            Dim projectedMarkers = markers.Select(Function(piece) (A:=project(piece.A), B:=project(piece.B))).ToList()
            If projectedMarkers.Any(Function(piece) Not Near(piece.A.X, piece.B.X)) Then
                Throw New InvalidDataException("DXF-i paindejooned peavad olema omavahel paralleelsed.")
            End If
            Dim markerIntervals = projectedMarkers.Select(Function(piece) (X:=(piece.A.X + piece.B.X) / 2,
                Start:=Math.Min(piece.A.Y, piece.B.Y), Finish:=Math.Max(piece.A.Y, piece.B.Y))).OrderBy(Function(piece) piece.X).ToList()
            Dim positions As New List(Of Double)
            Dim index = 0
            While index < markerIntervals.Count
                Dim x = markerIntervals(index).X
                If x - minX <= Tolerance OrElse maxX - x <= Tolerance Then Throw New InvalidDataException("Paindejoon peab paiknema valge kontuuri sees.")
                Dim intervals As New List(Of (Start As Double, Finish As Double))
                While index < markerIntervals.Count AndAlso Near(markerIntervals(index).X, x)
                    intervals.Add((markerIntervals(index).Start, markerIntervals(index).Finish))
                    index += 1
                End While
                If Not CoversSpan(intervals, minY, maxY) Then
                    Throw New InvalidDataException("Iga paindejoon peab ulatuma ühelt valge kontuuri servalt vastasservani.")
                End If
                positions.Add(x - minX)
            End While
            Dim total = maxX - minX
            Dim edges = {0.0}.Concat(positions).Append(total).ToArray()
            Dim strips = Enumerable.Range(0, edges.Length - 1).Select(Function(i) edges(i + 1) - edges(i)).ToArray()
            Return New FlatDxfProfile(strips, positions.ToArray(), maxY - minY, total, unitless)
        End Function

        ' CAD-i nurgavabastustega laotus võib sisaldada avasid ning lühemaid paindejooni.
        Private Shared Function TryReadNativeTray(document As DxfDocument) As FlatDxfProfile
            Dim units = document.DrawingVariables.InsUnits
            If units <> DrawingUnits.Millimeters AndAlso units <> DrawingUnits.Unitless Then Return Nothing
            Dim marks As New List(Of (A As Vector3, B As Vector3))
            For Each entity In document.Entities.All.Where(Function(item) item.IsVisible AndAlso item.Layer.IsVisible AndAlso Not item.Layer.IsFrozen AndAlso PairedTrayBlank.IsBendMarker(item))
                Dim polyline = TryCast(entity, Polyline2D)
                Dim pieces As IEnumerable(Of EntityObject) = {entity}
                If polyline IsNot Nothing Then pieces = polyline.Explode()
                For Each piece In pieces
                    Dim line = TryCast(piece, Line)
                    If line Is Nothing OrElse Not Near(line.StartPoint.Z, 0) OrElse Not Near(line.EndPoint.Z, 0) Then Return Nothing
                    AddLine(marks, line, 1)
                Next
            Next
            If marks.Count <> 4 Then Return Nothing
            Dim vertical = marks.Where(Function(mark) Near(mark.A.X, mark.B.X)).OrderBy(Function(mark) mark.A.X).ToArray()
            Dim horizontal = marks.Where(Function(mark) Near(mark.A.Y, mark.B.Y)).OrderBy(Function(mark) mark.A.Y).ToArray()
            If vertical.Length <> 2 OrElse horizontal.Length <> 2 Then Return Nothing

            Dim blank As New PairedTrayBlank(document)
            Dim x = vertical.Select(Function(mark) (mark.A.X + mark.B.X) / 2 - blank.Origin.X).ToArray()
            Dim y = horizontal.Select(Function(mark) (mark.A.Y + mark.B.Y) / 2 - blank.Origin.Y).ToArray()
            Dim strips = {x(0), x(1) - x(0), blank.Width - x(1)}
            Dim crossStrips = {y(0), y(1) - y(0), blank.Height - y(1)}
            If strips.Concat(crossStrips).Any(Function(length) length <= Tolerance) Then
                Throw New InvalidDataException("Kasti paindejooned peavad ümbritsema põhja lõikekontuuri sees.")
            End If
            For Each mark In vertical
                CheckNativeMark(mark.A.Y - blank.Origin.Y, mark.B.Y - blank.Origin.Y, y)
            Next
            For Each mark In horizontal
                CheckNativeMark(mark.A.X - blank.Origin.X, mark.B.X - blank.Origin.X, x)
            Next
            Dim segments = vertical.Concat(horizontal).Select(Function(mark, index)
                Return New FlatBendLine With {.X1 = mark.A.X - blank.Origin.X, .Y1 = mark.A.Y - blank.Origin.Y,
                    .X2 = mark.B.X - blank.Origin.X, .Y2 = mark.B.Y - blank.Origin.Y, .BendIndex = index}
            End Function).ToArray()
            Dim original = blank.Original(x, y, 0, segments)
            Dim outline = original.Contours.Single().ToPoints().Select(Function(p) New Point(p.X, p.Y)).ToArray()
            Dim outer As New Ring With {.Poly = outline}
            For Each cornerX In {x(0) / 2, (x(1) + blank.Width) / 2}
                For Each cornerY In {y(0) / 2, (y(1) + blank.Height) / 2}
                    If outer.Contains(New Point(cornerX, cornerY)) Then
                        Throw New InvalidDataException("Nelja servapaindega karbi kontuuril peavad olema nurgavabastused.")
                    End If
                Next
            Next
            For Each mark In segments
                For Each portion In {0.0, 0.5, 1.0}
                    Dim sample = New Point(mark.X1 + portion * (mark.X2 - mark.X1), mark.Y1 + portion * (mark.Y2 - mark.Y1))
                    If Not outer.Contains(sample) AndAlso Not TouchesOutline(sample, outline) Then
                        Throw New InvalidDataException("Roheline paindejoon ulatub lõikekontuurist välja.")
                    End If
                Next
            Next
            Return New FlatDxfProfile(strips, x, blank.Height, blank.Width, units = DrawingUnits.Unitless, crossStrips, y, original, nativeTray:=blank)
        End Function

        Private Shared Sub CheckNativeMark(a As Double, b As Double, baseLimits As Double())
            Dim first = Math.Min(a, b), last = Math.Max(a, b), centre = (baseLimits(0) + baseLimits(1)) / 2
            If first < baseLimits(0) - Tolerance OrElse last > baseLimits(1) + Tolerance OrElse first >= centre OrElse last <= centre Then
                Throw New InvalidDataException("Kasti paindejoon peab kulgema mööda põhja serva.")
            End If
        End Sub

        Private Shared Function TouchesOutline(sample As Point, outline As Point()) As Boolean
            For i = 0 To outline.Length - 1
                Dim a = outline(i), b = outline((i + 1) Mod outline.Length)
                Dim dx = b.X - a.X, dy = b.Y - a.Y
                Dim lengthSquared = dx * dx + dy * dy
                If lengthSquared <= 0 Then Continue For
                Dim portion = Math.Clamp(((sample.X - a.X) * dx + (sample.Y - a.Y) * dy) / lengthSquared, 0, 1)
                If (sample.X - a.X - portion * dx) ^ 2 + (sample.Y - a.Y - portion * dy) ^ 2 <= Tolerance ^ 2 Then Return True
            Next
            Return False
        End Function

        Private Shared Function BuildTray(outline As List(Of (A As Vector3, B As Vector3)), arcs As List(Of DrawSegment),
            vertical As List(Of (A As Vector3, B As Vector3)), horizontal As List(Of (A As Vector3, B As Vector3)), unitless As Boolean) As FlatDxfProfile
            Dim points = outline.SelectMany(Function(piece) {piece.A, piece.B}).ToArray()
            Dim left = points.Min(Function(p) p.X), right = points.Max(Function(p) p.X)
            Dim bottom = points.Min(Function(p) p.Y), top = points.Max(Function(p) p.Y)
            Dim x1 = (vertical(0).A.X + vertical(0).B.X) / 2, x2 = (vertical(1).A.X + vertical(1).B.X) / 2
            Dim y1 = (horizontal(0).A.Y + horizontal(0).B.Y) / 2, y2 = (horizontal(1).A.Y + horizontal(1).B.Y) / 2
            Dim strips = {x1 - left, x2 - x1, right - x2}
            Dim crossStrips = {y1 - bottom, y2 - y1, top - y2}
            If strips.Concat(crossStrips).Any(Function(length) length <= Tolerance) Then
                Throw New InvalidDataException("Kasti paindejooned peavad ümbritsema põhja valge kontuuri sees.")
            End If

            Dim corners = {New Vector2(x1, y1), New Vector2(x2, y1), New Vector2(x2, y2), New Vector2(x1, y2)}
            Dim radii(3) As Double
            Dim pending = New List(Of DrawSegment)(arcs)
            For j = 0 To 3
                Dim location = corners(j)
                Dim relief = pending.FirstOrDefault(Function(curve) Near(curve.CX, location.X) AndAlso Near(curve.CY, location.Y))
                If relief Is Nothing Then Continue For
                Dim sweep = (relief.A1 - relief.A0 + 2 * Math.PI) Mod (2 * Math.PI)
                If Not Near(sweep, 3 * Math.PI / 2) OrElse relief.R <= Tolerance OrElse relief.R >= strips.Concat(crossStrips).Min() Then
                    Throw New InvalidDataException("Kasti nurgakaar peab olema paindejoonte ristumiskohas 270° nurgavabastus.")
                End If
                radii(j) = relief.R
                pending.Remove(relief)
            Next
            If pending.Count > 0 Then Throw New InvalidDataException("Kasti kontuur sisaldab väljaspool paindejoonte ristumiskohti kaari.")

            If Not MatchesRange(vertical(0).A.Y, vertical(0).B.Y, y1 + radii(0), y2 - radii(3)) OrElse
                Not MatchesRange(vertical(1).A.Y, vertical(1).B.Y, y1 + radii(1), y2 - radii(2)) OrElse
                Not MatchesRange(horizontal(0).A.X, horizontal(0).B.X, x1 + radii(0), x2 - radii(1)) OrElse
                Not MatchesRange(horizontal(1).A.X, horizontal(1).B.X, x1 + radii(3), x2 - radii(2)) Then
                Throw New InvalidDataException("Kasti paindejooned peavad ühendama põhja nurki või lõppema nurgakaartel.")
            End If

            ' Järjesta olemasoleva kontuuri tükid kasti nelja tiiva ümber, säilitades tegelikud tipud ja kaared.
            Dim expected = TrayOutline(x1, x2, y1, y2, left, right, bottom, top, radii)
            Dim actual = outline.Select(Function(piece) DrawSegment.Line(piece.A.X, piece.A.Y, piece.B.X, piece.B.Y)).Concat(arcs).ToList()
            Dim contour As New FlatLoop
            For j = 0 To expected.Count - 1
                Dim start = expected(j), finish = expected((j + 1) Mod expected.Count).Position
                Dim segment = actual.FirstOrDefault(Function(piece) piece.IsArc = start.IsArc AndAlso
                    (MatchesEnd(piece, start.Position, finish, False) OrElse MatchesEnd(piece, start.Position, finish, True)))
                If segment Is Nothing Then Throw New InvalidDataException("Kasti valge kontuur peab koosnema neljast ristkülikukujulisest tiivast ja põhjast.")
                actual.Remove(segment)
                Dim backwards = MatchesEnd(segment, start.Position, finish, True)
                Dim bulge = If(segment.IsArc, Math.Tan(((segment.A1 - segment.A0 + 2 * Math.PI) Mod (2 * Math.PI)) / 4) * If(backwards, -1, 1), 0)
                contour.Vertices.Add(New FlatVertex(If(backwards, segment.X2, segment.X1), If(backwards, segment.Y2, segment.Y1), bulge))
            Next
            If actual.Count > 0 Then Throw New InvalidDataException("Kasti valges kontuuris on lisajooni või avasid.")

            Dim pattern As New FlatPattern With {.MinX = left, .MinY = bottom, .MaxX = right, .MaxY = top, .IsMerged = True}
            pattern.Contours.Add(contour)
            For Each marker In vertical.Concat(horizontal)
                pattern.BendLines.Add(New FlatBendLine With {.X1 = marker.A.X, .Y1 = marker.A.Y, .X2 = marker.B.X, .Y2 = marker.B.Y,
                    .BendIndex = pattern.BendLines.Count})
            Next
            Return New FlatDxfProfile(strips, {x1 - left, x2 - left}, top - bottom, right - left, unitless,
                crossStrips, {y1 - bottom, y2 - bottom}, pattern, radii)
        End Function

        ''' <summary>Rebuilds an imported tray's flat DXF outline from edited perpendicular section results.</summary>
        Public Function ResizeTrayPattern(primary As FlatResult, cross As FlatResult) As FlatPattern
            VerifyTraySections(primary, cross)
            If nativeTray IsNot Nothing Then Return ResizeNativeTray(primary, cross).Pattern

            Dim left = OriginalPattern.MinX, bottom = OriginalPattern.MinY
            Dim right = left + primary.FlatLength, top = bottom + cross.FlatLength
            Dim x1 = left + primary.BendLines(0), x2 = left + primary.BendLines(1)
            Dim y1 = bottom + cross.BendLines(0), y2 = bottom + cross.BendLines(1)
            Dim bl = reliefRadii(0), br = reliefRadii(1), tr = reliefRadii(2), tl = reliefRadii(3)
            If x1 - left <= Math.Max(bl, tl) + Tolerance OrElse right - x2 <= Math.Max(br, tr) + Tolerance OrElse
                y1 - bottom <= Math.Max(bl, br) + Tolerance OrElse top - y2 <= Math.Max(tl, tr) + Tolerance OrElse
                x2 - x1 <= Math.Max(bl + br, tl + tr) + Tolerance OrElse y2 - y1 <= Math.Max(bl + tl, br + tr) + Tolerance Then
                Throw New InvalidDataException("Muudetud mõõtudega kattuvad kasti nurgavabastused või ulatuvad üle kontuuri.")
            End If

            Dim result As New FlatPattern With {.Thickness = primary.Thickness, .MinX = left, .MinY = bottom,
                .MaxX = right, .MaxY = top, .IsMerged = True}
            Dim outline = TrayOutline(x1, x2, y1, y2, left, right, bottom, top, reliefRadii)
            Dim contour As New FlatLoop
            For Each item In outline
                contour.Vertices.Add(New FlatVertex(item.Position.X, item.Position.Y, If(item.IsArc, -Math.Tan(3 * Math.PI / 8), 0)))
            Next
            result.Contours.Add(contour)
            result.BendLines.Add(TrayBend(x1, y1 + bl, x1, y2 - tl, primary, 0, 0))
            result.BendLines.Add(TrayBend(x2, y1 + br, x2, y2 - tr, primary, 1, 1))
            result.BendLines.Add(TrayBend(x1 + bl, y1, x2 - br, y1, cross, 0, 2))
            result.BendLines.Add(TrayBend(x1 + tl, y2, x2 - tr, y2, cross, 1, 3))
            Return result
        End Function

        Public Function ResizeNativeTray(primary As FlatResult, cross As FlatResult) As PairedFlatDrawing
            If nativeTray Is Nothing Then Return Nothing
            VerifyTraySections(primary, cross)
            Return nativeTray.Resize(BendPositions, CrossBendPositions, primary, cross, OriginalPattern.BendLines)
        End Function

        Private Sub VerifyTraySections(primary As FlatResult, cross As FlatResult)
            If Not IsTray Then Throw New InvalidOperationException("DXF ei sisalda nelja paindega kasti.")
            VerifySection(primary)
            VerifySection(cross)
            If Not (primary.Thickness > 0) OrElse Not Near(cross.Thickness, primary.Thickness) Then
                Throw New InvalidDataException("Kasti mõlemal lõikel peab olema sama positiivne lehepaksus.")
            End If
        End Sub

        Private Shared Sub VerifySection(section As FlatResult)
            If section Is Nothing OrElse section.BendCount <> 2 OrElse section.BendLines Is Nothing OrElse section.BendLines.Length <> 2 OrElse
                section.Angles.Length <> 2 OrElse section.Ups.Length <> 2 OrElse Not Double.IsFinite(section.FlatLength) OrElse
                section.BendLines.Any(Function(position) Not Double.IsFinite(position)) Then
                Throw New InvalidDataException("Kasti mõlemad lõiked peavad sisaldama kaht painet koos pinnalaotuse mõõtudega.")
            End If
        End Sub

        Private Shared Function TrayBend(ax As Double, ay As Double, bx As Double, by As Double, section As FlatResult, index As Integer, overallIndex As Integer) As FlatBendLine
            Return New FlatBendLine With {.X1 = ax, .Y1 = ay, .X2 = bx, .Y2 = by, .Angle = section.Angles(index),
                .Up = section.Ups(index), .Radius = section.RadiusAt(index), .BendIndex = overallIndex}
        End Function

        Private Shared Function TrayOutline(x1 As Double, x2 As Double, y1 As Double, y2 As Double, left As Double, right As Double,
            bottom As Double, top As Double, radii As Double()) As List(Of (Position As Vector2, IsArc As Boolean))
            Dim expected As New List(Of (Position As Vector2, IsArc As Boolean)) From {
                (New Vector2(x1, bottom), False), (New Vector2(x2, bottom), False)}
            AddCorner(expected, New Vector2(x2, y1 - radii(1)), New Vector2(x2 + radii(1), y1), radii(1))
            expected.Add((New Vector2(right, y1), False))
            expected.Add((New Vector2(right, y2), False))
            AddCorner(expected, New Vector2(x2 + radii(2), y2), New Vector2(x2, y2 + radii(2)), radii(2))
            expected.Add((New Vector2(x2, top), False))
            expected.Add((New Vector2(x1, top), False))
            AddCorner(expected, New Vector2(x1, y2 + radii(3)), New Vector2(x1 - radii(3), y2), radii(3))
            expected.Add((New Vector2(left, y2), False))
            expected.Add((New Vector2(left, y1), False))
            AddCorner(expected, New Vector2(x1 - radii(0), y1), New Vector2(x1, y1 - radii(0)), radii(0))
            Return expected
        End Function

        Private Shared Sub AddCorner(target As List(Of (Position As Vector2, IsArc As Boolean)), first As Vector2, last As Vector2, radius As Double)
            If radius > 0 Then target.Add((first, True))
            target.Add((last, False))
        End Sub

        Private Shared Function MatchesRange(a As Double, b As Double, first As Double, last As Double) As Boolean
            Return Near(Math.Min(a, b), first) AndAlso Near(Math.Max(a, b), last)
        End Function

        Private Shared Function MatchesEnd(piece As DrawSegment, first As Vector2, last As Vector2, backwards As Boolean) As Boolean
            Return Near(If(backwards, piece.X2, piece.X1), first.X) AndAlso Near(If(backwards, piece.Y2, piece.Y1), first.Y) AndAlso
                Near(If(backwards, piece.X1, piece.X2), last.X) AndAlso Near(If(backwards, piece.Y1, piece.Y2), last.Y)
        End Function

        Private Shared Function IsLegacy(bytes As Byte()) As Boolean
            If BinaryDxf.IsBinary(bytes) Then Return False
            Dim header = DxfStructureCheck.SplitLines(Encoding.ASCII.GetString(bytes, 0, Math.Min(bytes.Length, 4096)))
            For i = 1 To header.Length - 3 Step 2
                If header(i).Trim() <> "$ACADVER" Then Continue For
                Dim version = header(i + 2).Trim()
                Return version = "AC1009"
            Next
            Return False
        End Function

        ' NetDxf reads newer versions. The R12 shop export uses a narrower set of model-space entities.
        Private Shared Function LoadLegacy(bytes As Byte()) As DxfDocument
            Dim skip = If(bytes.Length >= 3 AndAlso bytes(0) = &HEF AndAlso bytes(1) = &HBB AndAlso bytes(2) = &HBF, 3, 0)
            Dim lines = DxfStructureCheck.SplitLines(Encoding.Latin1.GetString(bytes, skip, bytes.Length - skip))
            Dim count = DxfStructureCheck.UsableLineCount(lines, DxfStructureCheck.TrimmedCount(lines))
            Dim records As New List(Of List(Of (Code As Integer, Value As String)))
            For i = 0 To count - 2 Step 2
                Dim code = Integer.Parse(lines(i).Trim(), CultureInfo.InvariantCulture)
                If code = 0 Then records.Add(New List(Of (Integer, String)))
                If records.Count > 0 Then records.Last().Add((code, lines(i + 1).Trim()))
            Next
            Dim document As New DxfDocument
            document.DrawingVariables.InsUnits = DrawingUnits.Unitless
            Dim layers As New Dictionary(Of String, Tables.Layer)(StringComparer.OrdinalIgnoreCase)
            Dim inTables = False, inEntities = False
            For Each record In records
                Dim kind = record(0).Value
                If kind = "SECTION" Then
                    inTables = LegacyValue(record, 2) = "TABLES"
                    inEntities = LegacyValue(record, 2) = "ENTITIES"
                    Continue For
                End If
                If kind = "ENDSEC" Then
                    inTables = False
                    inEntities = False
                    Continue For
                End If
                If inTables AndAlso kind = "LAYER" Then
                    Dim name = LegacyValue(record, 2), aci = LegacyNumber(record, 62, 7), flags = CInt(LegacyNumber(record, 70, 0))
                    If name = "" OrElse layers.ContainsKey(name) OrElse Math.Abs(aci) < 1 OrElse Math.Abs(aci) > 255 Then
                        Throw New InvalidDataException("DXF R12 sisaldab vigast kihikirjet.")
                    End If
                    layers.Add(name, New Tables.Layer(name) With {.Color = AciColor.FromCadIndex(CShort(Math.Abs(aci))), .IsVisible = aci > 0, .IsFrozen = (flags And 1) <> 0})
                End If
                If Not inEntities OrElse LegacyNumber(record, 67, 0) = 1 OrElse LegacyNumber(record, 60, 0) = 1 Then Continue For
                If {"TEXT", "MTEXT", "DIMENSION", "LEADER"}.Contains(kind) Then Continue For
                Dim layerName = LegacyValue(record, 8)
                Dim layer As Tables.Layer = Nothing
                If Not layers.TryGetValue(layerName, layer) Then
                    If layerName <> "" AndAlso layerName <> "0" Then Throw New InvalidDataException("DXF R12 joon viitab puuduvale kihile.")
                    layer = Tables.Layer.Default
                End If
                If Not layer.IsVisible OrElse layer.IsFrozen Then Continue For
                Dim entity As EntityObject
                If kind = "LINE" Then
                    entity = New Line(New Vector3(LegacyNumber(record, 10), LegacyNumber(record, 20), LegacyNumber(record, 30, 0)),
                        New Vector3(LegacyNumber(record, 11), LegacyNumber(record, 21), LegacyNumber(record, 31, 0))) With {.Thickness = LegacyNumber(record, 39, 0)}
                ElseIf kind = "ARC" Then
                    entity = New Arc(New Vector3(LegacyNumber(record, 10), LegacyNumber(record, 20), LegacyNumber(record, 30, 0)),
                        LegacyNumber(record, 40), LegacyNumber(record, 50), LegacyNumber(record, 51)) With {.Thickness = LegacyNumber(record, 39, 0)}
                Else
                    Throw New InvalidDataException("DXF R12 pinnalaotuses toetatakse praegu sirgeid ja kaari. Leiti " & kind & ".")
                End If
                Dim normal As New Vector3(LegacyNumber(record, 210, 0), LegacyNumber(record, 220, 0), LegacyNumber(record, 230, 1))
                If normal.X <> 0 OrElse normal.Y <> 0 OrElse normal.Z <= 0 Then Throw New InvalidDataException("DXF R12 pinnalaotus peab asuma XY-tasapinnas.")
                entity.Layer = layer
                Dim color = LegacyNumber(record, 62, 256)
                If color < 0 OrElse color > 256 Then Throw New InvalidDataException("DXF R12 sisaldab vigast värviindeksit.")
                entity.Color = AciColor.FromCadIndex(CShort(color))
                document.Entities.Add(entity)
            Next
            Return document
        End Function

        Private Shared Function LegacyValue(record As List(Of (Code As Integer, Value As String)), code As Integer) As String
            Return If(record.FirstOrDefault(Function(pair) pair.Code = code).Value, "")
        End Function

        Private Shared Function LegacyNumber(record As List(Of (Code As Integer, Value As String)), code As Integer, Optional fallback As Double = Double.NaN) As Double
            Dim text = LegacyValue(record, code)
            If text = "" AndAlso Not Double.IsNaN(fallback) Then Return fallback
            Dim value As Double
            If Not Double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, value) OrElse Not Double.IsFinite(value) Then
                Throw New InvalidDataException("DXF R12 sisaldab puuduvat või vigast arvuvälja.")
            End If
            Return value
        End Function

        Private Shared Sub AddLine(target As List(Of (A As Vector3, B As Vector3)), segment As Line, scale As Double)
            Dim a = segment.StartPoint * scale, b = segment.EndPoint * scale
            If Not Double.IsFinite(a.X) OrElse Not Double.IsFinite(a.Y) OrElse Not Double.IsFinite(a.Z) OrElse
                Not Double.IsFinite(b.X) OrElse Not Double.IsFinite(b.Y) OrElse Not Double.IsFinite(b.Z) Then
                Throw New InvalidDataException("DXF sisaldab vigast koordinaati.")
            End If
            If Not Double.IsFinite(segment.Thickness) OrElse Math.Abs(segment.Thickness * scale) > Tolerance OrElse Not Near(a.Z, b.Z) Then
                Throw New InvalidDataException("DXF-i pinnalaotus peab olema tasapinnaline.")
            End If
            If Vector3.Distance(a, b) > 0 Then target.Add((a, b))
        End Sub

        Private Shared Sub VerifyOutline(outline As List(Of (A As Vector2, B As Vector2)), minX As Double, maxX As Double, minY As Double, maxY As Double)
            Dim edges = Enumerable.Range(0, 4).Select(Function(i) New List(Of (Start As Double, Finish As Double))).ToArray()
            For Each piece In outline
                If Near(piece.A.X, minX) AndAlso Near(piece.B.X, minX) Then
                    edges(0).Add((Math.Min(piece.A.Y, piece.B.Y), Math.Max(piece.A.Y, piece.B.Y)))
                ElseIf Near(piece.A.X, maxX) AndAlso Near(piece.B.X, maxX) Then
                    edges(1).Add((Math.Min(piece.A.Y, piece.B.Y), Math.Max(piece.A.Y, piece.B.Y)))
                ElseIf Near(piece.A.Y, minY) AndAlso Near(piece.B.Y, minY) Then
                    edges(2).Add((Math.Min(piece.A.X, piece.B.X), Math.Max(piece.A.X, piece.B.X)))
                ElseIf Near(piece.A.Y, maxY) AndAlso Near(piece.B.Y, maxY) Then
                    edges(3).Add((Math.Min(piece.A.X, piece.B.X), Math.Max(piece.A.X, piece.B.X)))
                Else
                    Throw New InvalidDataException("DXF-i pinnalaotuseks peab olema üks ristkülik ilma avade ja väljalõigeteta.")
                End If
            Next
            If Not CoversSpan(edges(0), minY, maxY) OrElse Not CoversSpan(edges(1), minY, maxY) OrElse
                Not CoversSpan(edges(2), minX, maxX) OrElse Not CoversSpan(edges(3), minX, maxX) Then
                Throw New InvalidDataException("DXF-i valge ristkülikukontuur ei ole suletud.")
            End If
        End Sub

        Private Shared Function CoversSpan(intervals As List(Of (Start As Double, Finish As Double)), minValue As Double, maxValue As Double) As Boolean
            Dim covered = minValue
            For Each interval In intervals.OrderBy(Function(i) i.Start)
                If interval.Start < minValue - Tolerance OrElse interval.Start > covered + Tolerance OrElse interval.Finish > maxValue + Tolerance Then Return False
                covered = Math.Max(covered, interval.Finish)
            Next
            Return Near(covered, maxValue)
        End Function

        Private Shared Function Near(a As Double, b As Double) As Boolean
            Return Math.Abs(a - b) <= Tolerance
        End Function
    End Class

End Namespace
