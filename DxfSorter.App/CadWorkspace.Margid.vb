Imports System.Collections.Generic
Imports System.Drawing
Imports System.Linq
Imports CADability
Imports CADability.GeoObject
Imports DxfSorter.Drafting

' 1.36.0 (Jüri video 24.12.2026: "kui ma joone peal, siis see hakkab nagu kinni, et saab täpselt joont sättida"): haaramise märk.
' 1.37.0: märgid on samad mis tema 2D CAD-is (kasutusjuhendi tabel "Special element points"):
'   ots – ruut · ringi või kaare keskpunkt – helesinine rist · lõikepunkt – suur ring ja x · joone keskkoht – 1/2
'   ringi 0, 90, 180 ja 270 kraadi – arv · muu koht elemendil – väike ring
' Haaratav punkt otsitakse Joonestuse elementide seast (lõikepunkt ka abijoonte vahel); tekst, splain ja mõõt CADability haaramisega.
Partial Friend NotInheritable Class CadWorkspace

    Friend Enum SnapKind
        EndPoint
        Crossing
        Core
        Middle
        Quarter
        Foot
        Touching
        GridSpot
        Online
    End Enum

    Friend Structure SnapResult
        Public Found As Boolean
        Public Spot As GeoPoint
        Public Kind As SnapKind
        Public Label As String
        Public Element As Piece
    End Structure

    Private Shared ReadOnly MarkColour As Color = Color.FromArgb(0, 230, 230)
    Private Shared ReadOnly HoverColour As Color = Color.FromArgb(235, 60, 235)
    Private Shared ReadOnly PickedColour As Color = Color.FromArgb(0, 200, 255)
    Private markNow As SnapResult
    Private marksShown As Boolean
    Private markView As ModelView
    ' Punktide näitamine: 0 = ei, 1 = lahtised otsad, 2 = kõik punktid.
    Private jointsShown As Integer
    Private jointCache As List(Of DraftJoint)
    Private jointCacheFor As List(Of Piece)

    Private Function SnapWanted(mode As SnapPointFinder.SnapModes) As Boolean
        Return (cad.CadFrame.SnapMode And mode) <> 0
    End Function

    ''' <summary>Mida selles kohas haarata: kõigepealt eripunktid (ots, lõikepunkt, keskpunkt …), siis lähim koht joonel.</summary>
    Friend Function FindSnap(p As DPoint, base As DPoint?) As SnapResult
        Dim reach = PixelsToMm(11), online = PixelsToMm(9)
        Dim best As SnapResult = Nothing
        Dim bestValue = Double.MaxValue
        Dim offer = Sub(spot As DPoint, kind As SnapKind, bonus As Double, element As Piece, label As String)
                        Dim distance = spot.DistanceTo(p)
                        If distance > reach Then Return
                        Dim value = distance - PixelsToMm(bonus)
                        If value >= bestValue Then Return
                        bestValue = value
                        best = New SnapResult With {.Found = True, .Spot = Gp(spot), .Kind = kind, .Label = label, .Element = element}
                    End Sub
        Dim ends = SnapWanted(SnapPointFinder.SnapModes.SnapToObjectSnapPoint), cores = SnapWanted(SnapPointFinder.SnapModes.SnapToObjectCenter)
        Dim close As New List(Of Piece)
        Dim others = False
        For Each found In AllPieces()
            If found.Guide AndAlso Not auxShown Then Continue For
            Dim curve = found.Curve
            If curve Is Nothing Then
                others = True
                Continue For
            End If
            If cores AndAlso curve.IsArc Then offer(curve.Center, SnapKind.Core, 1, found, Nothing)
            If curve.Distance(p) > reach Then Continue For
            close.Add(found)
            If Not ends Then Continue For
            If curve.IsArc Then
                For quarter = 0 To 3
                    Dim spot = curve.Center + DPoint.Polar(quarter * Math.PI / 2, curve.Radius)
                    If curve.IsCircle OrElse curve.Covers(spot, 0.0001) Then offer(spot, SnapKind.Quarter, 0, found, (quarter * 90).ToString(Globalization.CultureInfo.InvariantCulture))
                Next
            End If
            If found.Guide OrElse curve.IsCircle Then Continue For
            offer(curve.A, SnapKind.EndPoint, 3, found, Nothing)
            offer(curve.B, SnapKind.EndPoint, 3, found, Nothing)
            offer(curve.At(0.5), SnapKind.Middle, 0, found, "1/2")
        Next
        If ends Then
            For Each spot In OldCornerSpots()
                offer(spot, SnapKind.EndPoint, 2, Nothing, Nothing)
            Next
        End If
        If SnapWanted(SnapPointFinder.SnapModes.SnapToIntersectionPoint) AndAlso close.Count <= 60 Then
            For i = 0 To close.Count - 2
                For j = i + 1 To close.Count - 1
                    For Each spot In DraftGeometry.SupportCrossings(close(i).Curve, close(j).Curve)
                        If spot.DistanceTo(p) > reach OrElse Not Reaches(close(i), spot) OrElse Not Reaches(close(j), spot) Then Continue For
                        offer(spot, SnapKind.Crossing, 2.5, close(i), Nothing)
                    Next
                Next
            Next
        End If
        If base.HasValue Then
            Dim foot = SnapWanted(SnapPointFinder.SnapModes.SnapToDropPoint), touching = SnapWanted(SnapPointFinder.SnapModes.SnapToTangentPoint)
            If foot OrElse touching Then
                For Each found In close
                    If foot Then
                        Dim spot = found.Curve.At(found.Curve.Locate(base.Value))
                        If Reaches(found, spot) AndAlso spot.DistanceTo(base.Value) > 0.000001 Then offer(spot, SnapKind.Foot, 1.5, found, Nothing)
                    End If
                    If touching AndAlso found.Curve.IsArc Then
                        Dim spot = DraftGeometry.TangentPoint(found.Curve, p, base.Value)
                        If spot.HasValue AndAlso Reaches(found, spot.Value) Then offer(spot.Value, SnapKind.Touching, 1.5, found, Nothing)
                    End If
                Next
            End If
        End If
        If best.Found Then Return best
        If others Then
            Dim foreign = ForeignSnap(p)
            If foreign.Found Then Return foreign
        End If
        If SnapWanted(SnapPointFinder.SnapModes.SnapToObjectPoint) Then
            Dim nearest As Piece = Nothing
            Dim nearestDistance = online
            For Each found In close
                Dim distance = found.Curve.Distance(p)
                If distance >= nearestDistance Then Continue For
                nearestDistance = distance
                nearest = found
            Next
            If nearest.Found Then Return New SnapResult With {.Found = True, .Spot = Gp(nearest.Curve.Nearest(p)), .Kind = SnapKind.Online, .Element = nearest}
        End If
        If SnapWanted(SnapPointFinder.SnapModes.SnapToGridPoint) OrElse CommandChecked("Activate.Grid").GetValueOrDefault() Then
            Dim pace = GridPace()
            Dim spot = New DPoint(Math.Round(p.X / pace) * pace, Math.Round(p.Y / pace) * pace)
            If spot.DistanceTo(p) <= reach Then Return New SnapResult With {.Found = True, .Spot = Gp(spot), .Kind = SnapKind.GridSpot}
        End If
        Return Nothing
    End Function

    Private Shared Function Reaches(found As Piece, spot As DPoint) As Boolean
        Return found.Guide OrElse found.Curve.Covers(spot, 0.0001)
    End Function

    ' Tekst, splain, ellips ja mõõt: CADability enda haaramine (ainult punktid, mitte koht joonel).
    Private Function ForeignSnap(p As DPoint) As SnapResult
        Try
            Dim view = TryCast(cad.CadFrame.ActiveView, ModelView)
            If view Is Nothing Then Return Nothing
            Dim at = view.Projection.ProjectF(Gp(p))
            Dim finder As New SnapPointFinder()
            finder.FilterList = cad.CadFrame.Project.FilterList
            Dim mode = cad.CadFrame.SnapMode And (SnapPointFinder.SnapModes.SnapToObjectSnapPoint Or SnapPointFinder.SnapModes.SnapToObjectCenter Or SnapPointFinder.SnapModes.SnapToIntersectionPoint)
            If CInt(mode) = 0 Then Return Nothing
            finder.Init(New System.Drawing.Point(CInt(Math.Round(at.X)), CInt(Math.Round(at.Y))), view.Projection, mode, CInt(Math.Round(11 * Math.Max(1.0, DeviceDpi / 96.0))))
            view.ProjectedModel.AdjustPoint(finder)
            Select Case finder.DidSnap
                Case SnapPointFinder.DidSnapModes.DidSnapToObjectSnapPoint
                    Return New SnapResult With {.Found = True, .Spot = finder.SnapPoint, .Kind = SnapKind.EndPoint}
                Case SnapPointFinder.DidSnapModes.DidSnapToObjectCenter
                    Return New SnapResult With {.Found = True, .Spot = finder.SnapPoint, .Kind = SnapKind.Core}
                Case SnapPointFinder.DidSnapModes.DidSnapToIntersectionPoint
                    Return New SnapResult With {.Found = True, .Spot = finder.SnapPoint, .Kind = SnapKind.Crossing}
            End Select
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
        End Try
        Return Nothing
    End Function

    ''' <summary>Haaratav punkt hiire kohas CADability enda käskudele (viirutus vms; CadWorkspace.Magnet.vb).</summary>
    Friend Function SnapAt(place As System.Drawing.Point) As SnapResult
        If cad.CadFrame.Project Is Nothing Then Return Nothing
        Return FindSnap(PlaceAt(place), Nothing)
    End Function

    ''' <summary>Orto: teine punkt jääb eelmisega samale kõrgusele või laiusele.</summary>
    Friend Function Straightened(p As DPoint, base As DPoint?) As DPoint
        If Not base.HasValue OrElse Not CommandChecked("Activate.Ortho").GetValueOrDefault() Then Return p
        Dim d = p - base.Value
        Return If(Math.Abs(d.X) >= Math.Abs(d.Y), New DPoint(p.X, base.Value.Y), New DPoint(base.Value.X, p.Y))
    End Function

    Private Sub ShowMark(found As SnapResult)
        If found.Found = markNow.Found AndAlso (Not found.Found OrElse (found.Kind = markNow.Kind AndAlso found.Element.Same(markNow.Element) AndAlso
            Math.Abs(found.Spot.x - markNow.Spot.x) < 0.0000001 AndAlso Math.Abs(found.Spot.y - markNow.Spot.y) < 0.0000001)) Then Return
        markNow = found
        RefreshMarks()
    End Sub

    Private Sub HookMarks(view As ModelView)
        If markView Is view Then Return
        If markView IsNot Nothing Then DirectCast(markView, IView).RemovePaintHandler(PaintBuffer.DrawingAspect.Active, AddressOf PaintMarks)
        markView = view
        If view IsNot Nothing Then DirectCast(view, IView).SetPaintHandler(PaintBuffer.DrawingAspect.Active, AddressOf PaintMarks)
    End Sub

    Friend Sub RefreshMarks()
        If markView Is Nothing Then Return
        DirectCast(markView, IView).InvalidateAll()
    End Sub

    Private Sub ClearMarks()
        If Not markNow.Found AndAlso Not marksShown Then Return
        markNow = Nothing
        marksShown = False
        RefreshMarks()
    End Sub

    ' ---------- joonistamine lõuendile ----------

    Private Shared Sub Stroke(paint As IPaintTo3D, ParamArray points As GeoPoint())
        paint.Polyline(points)
    End Sub

    Private Sub Trace_(paint As IPaintTo3D, curve As DraftCurve, colour As Color)
        If curve Is Nothing Then Return
        paint.SetColor(colour)
        paint.Polyline(curve.Outline(Math.PI / 60).Select(Function(p) Gp(p)).ToArray())
    End Sub

    ' Joone laius ekraani punktides (haaratud ja valitud element on jämedam, et see mustal taustal silma paistaks).
    Private Function ScreenWidth(points As Double) As CADability.Attribute.LineWidth
        Dim list = cad.CadFrame.Project?.LineWidthList
        If list Is Nothing Then Return Nothing
        Dim width = list.CreateOrFind("Esiletõst " & points.ToString("0.##", Globalization.CultureInfo.InvariantCulture), Math.Round(0.1 * points * Math.Max(1.0, DeviceDpi / 96.0), 2))
        width.Scale = CADability.Attribute.LineWidth.Scaling.Device
        Return width
    End Function

    ' Numbrid ja kaldkriips väikeste joontena: 7 × 10 ühikut, alumine vasak nurk 0,0.
    Private Shared ReadOnly DigitStrokes As New Dictionary(Of Char, Double()()) From {
        {"0"c, {New Double() {0, 0, 5, 0, 5, 10, 0, 10, 0, 0}}},
        {"1"c, {New Double() {1, 8, 3, 10, 3, 0}}},
        {"2"c, {New Double() {0, 10, 5, 10, 5, 5, 0, 5, 0, 0, 5, 0}}},
        {"7"c, {New Double() {0, 10, 5, 10, 2, 0}}},
        {"8"c, {New Double() {0, 0, 5, 0, 5, 10, 0, 10, 0, 0}, New Double() {0, 5, 5, 5}}},
        {"9"c, {New Double() {5, 5, 0, 5, 0, 10, 5, 10, 5, 0, 0, 0}}},
        {"/"c, {New Double() {0, 0, 4, 10}}}}

    Private Sub PaintLabel(paint As IPaintTo3D, label As String, spot As DPoint)
        Dim unit = PixelsToMm(0.9)
        Dim left = spot.X + PixelsToMm(9), bottom = spot.Y + PixelsToMm(5)
        For Each letter In label
            Dim strokes As Double()() = Nothing
            If DigitStrokes.TryGetValue(letter, strokes) Then
                For Each line In strokes
                    Dim points(line.Length \ 2 - 1) As GeoPoint
                    For index = 0 To points.Length - 1
                        points(index) = New GeoPoint(left + line(index * 2) * unit, bottom + line(index * 2 + 1) * unit, 0)
                    Next
                    paint.Polyline(points)
                Next
            End If
            left += 7.5 * unit
        Next
    End Sub

    Private Sub PaintMark(paint As IPaintTo3D, mark As SnapResult)
        Dim s = PixelsToMm(5), spot = Dp(mark.Spot)
        Dim at = Function(dx As Double, dy As Double) New GeoPoint(spot.X + dx, spot.Y + dy, 0)
        Dim ring = Sub(radius As Double) paint.Polyline(DraftCurve.Circle(spot, radius).Outline(Math.PI / 12).Select(Function(p) Gp(p)).ToArray())
        paint.SetColor(If(darkCanvas, MarkColour, Color.FromArgb(0, 120, 150)))
        Select Case mark.Kind
            Case SnapKind.EndPoint
                Stroke(paint, at(-s, -s), at(s, -s), at(s, s), at(-s, s), at(-s, -s))
            Case SnapKind.Core, SnapKind.GridSpot
                Stroke(paint, at(-1.3 * s, 0), at(1.3 * s, 0))
                Stroke(paint, at(0, -1.3 * s), at(0, 1.3 * s))
            Case SnapKind.Crossing
                ring(1.5 * s)
                Dim x = 2.6 * s, y = 1.2 * s, half = 0.6 * s
                Stroke(paint, at(x - half, y - half), at(x + half, y + half))
                Stroke(paint, at(x - half, y + half), at(x + half, y - half))
            Case SnapKind.Foot
                Stroke(paint, at(-s, s), at(-s, -s), at(s, -s))
                Stroke(paint, at(-s, 0), at(0, 0), at(0, -s))
            Case SnapKind.Touching
                ring(s)
                Stroke(paint, at(-1.4 * s, s), at(1.4 * s, s))
            Case Else
                ring(0.6 * s)
        End Select
        If mark.Label IsNot Nothing Then PaintLabel(paint, mark.Label, spot)
    End Sub

    Private Sub PaintJoints(paint As IPaintTo3D)
        If jointsShown = 0 Then Return
        Dim known = AllPieces()
        If jointCache Is Nothing OrElse jointCacheFor IsNot known Then
            jointCache = DraftContours.Joints(ContourPieces().Select(Function(found) found.Curve).ToList())
            jointCacheFor = known
        End If
        Dim s = PixelsToMm(4.5)
        paint.SetLineWidth(ScreenWidth(2))
        For Each joint In jointCache
            If jointsShown = 1 AndAlso joint.Count = 2 Then Continue For
            ' Sama tähendus mis tema 2D CAD-is: roheline = kinni, punane = lahtine ots, kollane = rohkem kui kaks elementi koos.
            paint.SetColor(If(joint.Count = 1, Color.FromArgb(255, 60, 60), If(joint.Count = 2, Color.FromArgb(60, 210, 90), Color.FromArgb(240, 210, 40))))
            Dim c = joint.Place
            Stroke(paint, New GeoPoint(c.X - s, c.Y - s, 0), New GeoPoint(c.X + s, c.Y - s, 0), New GeoPoint(c.X + s, c.Y + s, 0), New GeoPoint(c.X - s, c.Y + s, 0), New GeoPoint(c.X - s, c.Y - s, 0))
        Next
    End Sub

    Private Sub PaintMarks(area As Rectangle, view As IView, paint As IPaintTo3D)
        If cad Is Nothing OrElse Not draftStyle Then Return
        Try
            paint.UseZBuffer(False)
            paint.SetLineWidth(Nothing)
            paint.SetLinePattern(Nothing)
            PaintJoints(paint)
            paint.SetLineWidth(Nothing)
            Dim ink = If(darkCanvas, Color.White, Color.Black)
            Dim running = TryCast(cad.CadFrame.ActiveAction, StepAction)
            If running Is Nothing Then
                If TypeOf cad.CadFrame.ActiveAction Is CADability.Actions.ConstructAction AndAlso markNow.Found Then
                    marksShown = True
                    paint.SetLineWidth(ScreenWidth(1.6))
                    PaintMark(paint, markNow)
                End If
                Return
            End If
            marksShown = True
            paint.SetLineWidth(ScreenWidth(2))
            If running.Current?.Chosen IsNot Nothing Then
                For Each curve In running.Current.Chosen
                    Trace_(paint, curve, If(darkCanvas, PickedColour, Color.FromArgb(0, 110, 190)))
                Next
            End If
            For Each found In running.Highlighted()
                If found.Curve IsNot Nothing Then
                    Trace_(paint, found.Curve, HoverColour)
                Else
                    Dim box = found.Item.GetBoundingBox()
                    paint.SetColor(HoverColour)
                    Stroke(paint, New GeoPoint(box.Xmin, box.Ymin, 0), New GeoPoint(box.Xmax, box.Ymin, 0), New GeoPoint(box.Xmax, box.Ymax, 0), New GeoPoint(box.Xmin, box.Ymax, 0), New GeoPoint(box.Xmin, box.Ymin, 0))
                End If
            Next
            paint.SetLineWidth(Nothing)
            For Each curve In running.Ghost()
                Trace_(paint, curve, ink)
            Next
            If running.FrameStart.HasValue Then
                Dim a = running.FrameStart.Value, b = running.RawPointer
                paint.SetColor(ink)
                Stroke(paint, Gp(a), New GeoPoint(b.X, a.Y, 0), Gp(b), New GeoPoint(a.X, b.Y, 0), Gp(a))
                If running.Current IsNot Nothing AndAlso running.Current.PointFrame Then
                    running.Current.FrameA = a
                    running.Current.FrameB = b
                    Dim s = PixelsToMm(3)
                    paint.SetColor(HoverColour)
                    For Each found In DrawnPieces()
                        For Each spot In If(found.Curve.IsCircle, {found.Curve.Center}, {found.Curve.A, found.Curve.B})
                            If running.Current.InFrame(spot) Then
                                Stroke(paint, New GeoPoint(spot.X - s, spot.Y - s, 0), New GeoPoint(spot.X + s, spot.Y - s, 0), New GeoPoint(spot.X + s, spot.Y + s, 0), New GeoPoint(spot.X - s, spot.Y + s, 0), New GeoPoint(spot.X - s, spot.Y - s, 0))
                            End If
                        Next
                    Next
                End If
            End If
            paint.SetLineWidth(ScreenWidth(1.6))
            If running.HoverOther.Found Then
                PaintMark(paint, New SnapResult With {.Found = True, .Spot = Gp(running.HoverVertex), .Kind = SnapKind.EndPoint})
            ElseIf running.Snap.Found Then
                PaintMark(paint, running.Snap)
            End If
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
        End Try
    End Sub
End Class
