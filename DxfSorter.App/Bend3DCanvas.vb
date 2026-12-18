Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Globalization
Imports System.Windows.Forms
Imports DxfSorter.Bending
Imports DxfSorter.StepImport

' Painutatud detaili 3D-vaade (1.8.0): GDI+ joonistus ilma lisateekideta. Võrk ja projektsioon tulevad DxfSorter.Core/Bending/BendGeometry-st
' (kontroll BendRegression); siin on ainult kaamera (lohistamine pöörab, ratas suumib, topeltklõps taastab) ja värvimine.
Friend Class Bend3DCanvas
    Inherits Control

    Private meshQuads As List(Of MeshQuad)
    Private viewYaw As Double = -35
    Private viewPitch As Double = 25
    Private viewZoom As Double = 1
    Private dragOrigin As Point
    Private dragActive As Boolean
    Private pickedBend As Integer = -1
    Private emptyMessage As String = DefaultEmptyMessage
    ' Lisatekst vasakul üleval (nt pinnalaotuse simulatsiooni samm); Nothing = ei näidata.
    Private overlayText As String
    Private pressOrigin As Point
    ' Mõõdusildid: klõps äärel või paindel lülitab selle sildi sisse/välja; ShowAllLabels näitab kõiki.
    Private flangeLabels As String() = Array.Empty(Of String)()
    Private bendLabels As String() = Array.Empty(Of String)()
    Private ReadOnly shownFlanges As New HashSet(Of Integer)
    Private ReadOnly shownBends As New HashSet(Of Integer)
    Private allLabels As Boolean
    ' Lukus mõõdud (kasutaja pani mõõdu lukku: selle muutmine muudab kontuuri) ja viimati joonistatud siltide kastid klõpsu jaoks.
    Private ReadOnly lockedFlanges As New HashSet(Of Integer)
    Private ReadOnly lockedBends As New HashSet(Of Integer)
    Private ReadOnly labelBoxes As New List(Of (Box As RectangleF, IsBend As Boolean, Index As Integer))
    ' Klõps mõõdusildil: kasutaja tahab seda mõõtu muuta või lukku panna.
    Public Event LabelClicked(isBend As Boolean, index As Integer)

    Public Function IsLocked(isBend As Boolean, index As Integer) As Boolean
        Return If(isBend, lockedBends.Contains(index), lockedFlanges.Contains(index))
    End Function

    Public Sub SetLocked(isBend As Boolean, index As Integer, value As Boolean)
        Dim target = If(isBend, lockedBends, lockedFlanges)
        If value Then target.Add(index) Else target.Remove(index)
        ' Lukus mõõt jääb alati nähtavale.
        If value Then
            If isBend Then shownBends.Add(index) Else shownFlanges.Add(index)
        End If
        Invalidate()
    End Sub

    ' Ääre ja painde sildid indeksite järjekorras. Nothing jätab vastavad sildid välja.
    Public Sub SetLabels(flanges As String(), bends As String())
        flangeLabels = If(flanges, Array.Empty(Of String)())
        bendLabels = If(bends, Array.Empty(Of String)())
        shownFlanges.RemoveWhere(Function(index) index >= flangeLabels.Length)
        shownBends.RemoveWhere(Function(index) index >= bendLabels.Length)
        lockedFlanges.RemoveWhere(Function(index) index >= flangeLabels.Length)
        lockedBends.RemoveWhere(Function(index) index >= bendLabels.Length)
        Invalidate()
    End Sub

    Public Sub ShowAllLabels(value As Boolean)
        allLabels = value
        If Not value Then
            shownFlanges.Clear()
            shownBends.Clear()
        End If
        Invalidate()
    End Sub

    ' Sildid detaili peale: ankur = elemendi nelinurkade keskpunkt, kast lükatakse detaili keskelt eemale ja ühendatakse joonega.
    Private Sub PaintLabels(g As Graphics, quads As List(Of ViewQuad), fit As Double, midX As Double, midY As Double)
        labelBoxes.Clear()
        If flangeLabels.Length = 0 AndAlso bendLabels.Length = 0 Then Return
        Using lockPen As New Pen(Color.DarkOrange, 2.5F), boxBrush As New SolidBrush(Color.FromArgb(245, 255, 255, 255)), flangePen As New Pen(Color.FromArgb(40, 60, 90), 1.0F), bendPen As New Pen(Color.FromArgb(0, 90, 200), 1.5F), textBrush As New SolidBrush(Color.Black)
            For pass = 0 To 1
                Dim labels = If(pass = 0, flangeLabels, bendLabels)
                For index = 0 To labels.Length - 1
                    If String.IsNullOrEmpty(labels(index)) Then Continue For
                    Dim locked = If(pass = 0, lockedFlanges.Contains(index), lockedBends.Contains(index))
                    If Not allLabels AndAlso Not locked AndAlso Not If(pass = 0, shownFlanges.Contains(index), shownBends.Contains(index)) Then Continue For
                    Dim caption = labels(index) & If(locked, "  (lukus)", "")
                    Dim sumX = 0.0, sumY = 0.0, count = 0
                    For Each quad In quads
                        If If(pass = 0, quad.BendIndex < 0 AndAlso quad.FlangeIndex = index, quad.BendIndex = index) Then
                            For corner = 0 To 3
                                sumX += quad.X(corner) : sumY += quad.Y(corner) : count += 1
                            Next
                        End If
                    Next
                    If count = 0 Then Continue For
                    Dim anchorX = CSng(midX + sumX / count * fit), anchorY = CSng(midY - sumY / count * fit)
                    ' Kast detaili keskelt eemale; painde silt kaugemale kui ääre silt, et need ei kattuks.
                    Dim awayX = anchorX - CSng(midX), awayY = anchorY - CSng(midY)
                    Dim away = CSng(Math.Sqrt(awayX * awayX + awayY * awayY))
                    If away < 1 Then
                        awayX = 0 : awayY = -1 : away = 1
                    End If
                    Dim reach = If(pass = 0, 30.0F, 54.0F)
                    Dim textSize = g.MeasureString(caption, Font)
                    Dim boxX = anchorX + awayX / away * reach - textSize.Width / 2, boxY = anchorY + awayY / away * reach - textSize.Height / 2
                    boxX = Math.Max(2, Math.Min(ClientSize.Width - textSize.Width - 6, boxX))
                    boxY = Math.Max(2, Math.Min(ClientSize.Height - textSize.Height - 6, boxY))
                    Dim linePen = If(pass = 0, flangePen, bendPen)
                    g.DrawLine(linePen, anchorX, anchorY, boxX + textSize.Width / 2, boxY + textSize.Height / 2)
                    g.FillRectangle(boxBrush, boxX - 3, boxY - 1, textSize.Width + 6, textSize.Height + 2)
                    g.DrawRectangle(If(locked, lockPen, linePen), boxX - 3, boxY - 1, textSize.Width + 6, textSize.Height + 2)
                    g.DrawString(caption, Font, textBrush, boxX, boxY)
                    labelBoxes.Add((New RectangleF(boxX - 3, boxY - 1, textSize.Width + 6, textSize.Height + 2), pass = 1, index))
                Next
            Next
        End Using
    End Sub
    ' Klõps (ilma lohistamata) detailil: tabelirea number.
    Public Event RowPicked(rowIndex As Integer)
    Public Const DefaultEmptyMessage As String = "3D-vaade ilmub, kui valikud ja mõõdud on korras."

    ' Tekst, mida näidatakse, kui detaili ei ole (nt miks 3D-vaadet ei saa teha).
    Public Sub SetOverlay(value As String)
        overlayText = value
        Invalidate()
    End Sub

    Public Sub SetEmptyMessage(message As String)
        emptyMessage = If(String.IsNullOrEmpty(message), DefaultEmptyMessage, message)
        Invalidate()
    End Sub

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw Or ControlStyles.Selectable, True)
        BackColor = Color.White
    End Sub

    Public Sub Display(quads As List(Of MeshQuad))
        meshQuads = quads
        Invalidate()
    End Sub

    ' Näidatavate nelinurkade arv (akna suitsutest).
    Friend ReadOnly Property QuadCount As Integer
        Get
            Return If(meshQuads Is Nothing, 0, meshQuads.Count)
        End Get
    End Property

    ' Esile tõstetav paine (−1 = mitte ükski).
    Public Sub Highlight(bendIndex As Integer)
        If pickedBend = bendIndex Then Return
        pickedBend = bendIndex
        Invalidate()
    End Sub

    ' Mahuta vaatesse: suum tagasi algseks, vaatenurk jääb.
    Public Sub Fit()
        viewZoom = 1
        Invalidate()
    End Sub

    Public Sub SetView(yawDegrees As Double, pitchDegrees As Double)
        viewYaw = yawDegrees : viewPitch = pitchDegrees : viewZoom = 1
        Invalidate()
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics
        g.Clear(BackColor)
        g.SmoothingMode = SmoothingMode.AntiAlias
        If meshQuads Is Nothing OrElse meshQuads.Count = 0 Then
            TextRenderer.DrawText(g, emptyMessage, Font, ClientRectangle, Color.Gray, TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter)
            Return
        End If
        Dim centre As Vec3
        Dim radius = BendGeometry.Bounds(meshQuads, centre)
        Dim fit = Math.Min(ClientSize.Width, ClientSize.Height) / (2 * Math.Max(radius, 1)) * 0.9 * viewZoom
        Dim midX = ClientSize.Width / 2.0, midY = ClientSize.Height / 2.0
        Using edgePen As New Pen(Color.FromArgb(70, 80, 95), 1.0F)
            Dim projected = BendGeometry.Project(meshQuads, viewYaw, viewPitch)
            For Each quad In projected
                Dim corners(3) As PointF
                For i = 0 To 3
                    corners(i) = New PointF(CSng(midX + quad.X(i) * fit), CSng(midY - quad.Y(i) * fit))
                Next
                Dim picked = pickedBend >= 0 AndAlso quad.BendIndex = pickedBend
                Dim red = If(picked, 255, 150), green = If(picked, 150, 172), blue = If(picked, 40, 198)
                Dim shade = Color.FromArgb(CInt(red * quad.Shade), CInt(green * quad.Shade), CInt(blue * quad.Shade))
                Using fill As New SolidBrush(shade)
                    g.FillPolygon(fill, corners)
                End Using
                ' Kaare lõikude vahele joont ei tõmmata (sile paine); äärte servad joonistatakse.
                If quad.BendIndex < 0 AndAlso quad.EdgeMask = 15 Then
                    g.DrawPolygon(edgePen, corners)
                ElseIf quad.BendIndex < 0 Then
                    ' STEP-i pinna riba: ribade vahe kaetakse pinna värviga, joon tuleb ainult pinna tegelikule servale.
                    Using seamPen As New Pen(shade, 1.0F)
                        g.DrawPolygon(seamPen, corners)
                    End Using
                    For i = 0 To 3
                        If (quad.EdgeMask And (1 << i)) <> 0 Then g.DrawLine(edgePen, corners(i), corners((i + 1) Mod 4))
                    Next
                End If
            Next
        End Using
        PaintLabels(g, BendGeometry.Project(meshQuads, viewYaw, viewPitch), fit, midX, midY)
        If meshQuads.Any(Function(quad) pickedBend >= 0 AndAlso quad.BendIndex = pickedBend) Then
            TextRenderer.DrawText(g, "Valitud paine P" & (pickedBend + 1).ToString(), Font, New Point(12, 8), Color.SaddleBrown)
        End If
        If Not String.IsNullOrEmpty(overlayText) Then
            Using overlayFont As New Font(Font.FontFamily, Font.Size * 1.15F, FontStyle.Bold)
                TextRenderer.DrawText(g, overlayText, overlayFont, New Point(12, 8 + Font.Height + 6), Color.FromArgb(0, 96, 112))
            End Using
        End If
        Dim hint = "Lohista = pööra · ratas = suum · topeltklõps = algvaade"
        If flangeLabels.Length > 0 OrElse bendLabels.Length > 0 Then hint &= " · klõps detailil = mõõt · klõps mõõdul = muuda / lukusta"
        TextRenderer.DrawText(g, hint, Font, New Point(8, ClientSize.Height - Font.Height - 8), Color.Gray)
    End Sub

    Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
        MyBase.OnMouseDown(e)
        Focus()
        If e.Button = MouseButtons.Left Then
            dragActive = True
            dragOrigin = e.Location
            pressOrigin = e.Location
            Capture = True
        End If
    End Sub

    Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
        MyBase.OnMouseMove(e)
        If Not dragActive Then Return
        viewYaw += (e.X - dragOrigin.X) * 0.5
        viewPitch = Math.Max(-89, Math.Min(89, viewPitch + (e.Y - dragOrigin.Y) * 0.5))
        dragOrigin = e.Location
        Invalidate()
    End Sub

    Protected Overrides Sub OnMouseUp(e As MouseEventArgs)
        MyBase.OnMouseUp(e)
        Dim wasClick = dragActive AndAlso e.Button = MouseButtons.Left AndAlso Math.Abs(e.X - pressOrigin.X) <= 3 AndAlso Math.Abs(e.Y - pressOrigin.Y) <= 3
        dragActive = False
        Capture = False
        If wasClick Then
            ' Klõps sildil: mõõdu muutmine / lukustamine (enne detaili enda tabamist, sest silt on detaili peal).
            For boxNumber = labelBoxes.Count - 1 To 0 Step -1
                If labelBoxes(boxNumber).Box.Contains(e.X, e.Y) Then
                    RaiseEvent LabelClicked(labelBoxes(boxNumber).IsBend, labelBoxes(boxNumber).Index)
                    Return
                End If
            Next
        End If
        If wasClick AndAlso meshQuads IsNot Nothing AndAlso meshQuads.Count > 0 Then
            ' Sama teisendus mis OnPaint-is.
            Dim centre As Vec3
            Dim radius = BendGeometry.Bounds(meshQuads, centre)
            Dim fit = Math.Min(ClientSize.Width, ClientSize.Height) / (2 * Math.Max(radius, 1)) * 0.9 * viewZoom
            If fit > 0 Then
                Dim onBend As Boolean
                Dim picked = BendGeometry.PickElement(BendGeometry.Project(meshQuads, viewYaw, viewPitch), (e.X - ClientSize.Width / 2.0) / fit, (ClientSize.Height / 2.0 - e.Y) / fit, onBend)
                If picked >= 0 Then
                    ' Klõps lülitab selle elemendi mõõdusildi ja valib sama rea tabelis.
                    Dim shown = If(onBend, shownBends, shownFlanges)
                    If Not shown.Remove(picked) Then shown.Add(picked)
                    Invalidate()
                    RaiseEvent RowPicked(picked)
                End If
            End If
        End If
    End Sub

    Protected Overrides Sub OnMouseWheel(e As MouseEventArgs)
        MyBase.OnMouseWheel(e)
        viewZoom = Math.Max(0.2, Math.Min(20, viewZoom * Math.Pow(1.1, e.Delta / 120.0)))
        Invalidate()
    End Sub

    Protected Overrides Sub OnMouseDoubleClick(e As MouseEventArgs)
        MyBase.OnMouseDoubleClick(e)
        SetView(-35, 25)
    End Sub
End Class

Friend Class BendFlatCanvas
    Inherits Control

    Private shownResult As FlatResult
    Private shownPattern As FlatPattern
    Private patternCaption As String
    Private directionUnknown As Boolean
    Private markingsVisible As Boolean = True
    Private stripWidthMm As Double
    Private pickedBend As Integer = -1
    Private rowForLine As Func(Of FlatBendLine, Integer)
    Private ReadOnly markedHoles As New HashSet(Of Integer)

    Public Event RowPicked(rowIndex As Integer)

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
        BackColor = Color.White
    End Sub

    Public Sub Display(result As FlatResult, partWidthMm As Double)
        shownResult = result
        stripWidthMm = partWidthMm
        Invalidate()
    End Sub

    Public Sub DisplayPattern(pattern As FlatPattern, Optional caption As String = "STEP-i lahtilaotus", Optional unknownDirection As Boolean = False,
                              Optional rowForLine As Func(Of FlatBendLine, Integer) = Nothing)
        shownPattern = pattern
        patternCaption = caption
        directionUnknown = unknownDirection
        Me.rowForLine = rowForLine
        markedHoles.Clear()
        Invalidate()
    End Sub

    ''' <summary>Avad (indeks FlatPattern.Holes-is), mis on paindele liiga lähedal: joonistatakse punaselt.</summary>
    Public Sub MarkHoles(indices As IEnumerable(Of Integer))
        markedHoles.Clear()
        If indices IsNot Nothing Then markedHoles.UnionWith(indices)
        Invalidate()
    End Sub

    Friend ReadOnly Property MarkedHoleCount As Integer
        Get
            Return markedHoles.Count
        End Get
    End Property

    Public Sub ShowMarkings(value As Boolean)
        markingsVisible = value
        Invalidate()
    End Sub

    Public Sub Highlight(bendIndex As Integer)
        If pickedBend = bendIndex Then Return
        pickedBend = bendIndex
        Invalidate()
    End Sub

    Friend ReadOnly Property SelectedBend As Integer
        Get
            Return pickedBend
        End Get
    End Property

    Private ReadOnly Property HasPattern As Boolean
        Get
            Return shownPattern IsNot Nothing AndAlso shownPattern.Contours.Count > 0
        End Get
    End Property

    ' Sama projektsioon joonistamiseks ja klõpsu tabamiseks.
    Private Function ProjectFlat() As Func(Of Double, Double, PointF)
        Dim width = If(HasPattern, shownPattern.Width, If(shownResult?.FlatLength, 0))
        Dim height = If(HasPattern, shownPattern.Height, Math.Max(1, stripWidthMm))
        Dim top = Font.Height + 13
        Dim areaWidth = ClientSize.Width - 40, areaHeight = ClientSize.Height - top - 12
        If areaWidth <= 10 OrElse areaHeight <= 10 OrElse width <= 0 OrElse height <= 0 Then Return Nothing
        Dim scale = Math.Min(areaWidth / width, areaHeight / height)
        Dim originX = If(HasPattern, shownPattern.MinX, 0), originY = If(HasPattern, shownPattern.MinY, 0)
        Dim left = (ClientSize.Width - width * scale) / 2
        Dim bottom = top + (areaHeight + height * scale) / 2
        Return Function(x, y) New PointF(CSng(left + (x - originX) * scale), CSng(bottom - (y - originY) * scale))
    End Function

    Private Iterator Function VisibleBends() As IEnumerable(Of (Bend As FlatBendLine, Row As Integer))
        If HasPattern Then
            If Not markingsVisible AndAlso Not directionUnknown Then Return
            For Each bend In If(directionUnknown, shownPattern.BendLines.AsEnumerable(), shownPattern.MarkingLines)
                Yield (bend, If(rowForLine Is Nothing, bend.BendIndex, rowForLine(bend)))
            Next
        ElseIf shownResult IsNot Nothing AndAlso markingsVisible Then
            For i = 0 To shownResult.BendCount - 1
                Dim x = shownResult.BendLines(i)
                Yield (New FlatBendLine With {.X1 = x, .X2 = x, .Y2 = Math.Max(1, stripWidthMm), .Up = shownResult.Ups(i)}, i)
            Next
        End If
    End Function

    Friend Function PickBend(point As Point) As Integer
        Dim project = ProjectFlat()
        If project Is Nothing Then Return -1
        Dim best = -1, distance = (9 * DeviceDpi / 96.0) ^ 2
        For Each item In VisibleBends()
            If item.Row < 0 Then Continue For
            Dim a = project(item.Bend.X1, item.Bend.Y1), b = project(item.Bend.X2, item.Bend.Y2)
            Dim dx = CDbl(b.X - a.X), dy = CDbl(b.Y - a.Y)
            Dim length = dx * dx + dy * dy
            If length = 0 Then Continue For
            Dim t = Math.Clamp(((point.X - a.X) * dx + (point.Y - a.Y) * dy) / length, 0, 1)
            Dim gap = (point.X - a.X - t * dx) ^ 2 + (point.Y - a.Y - t * dy) ^ 2
            If gap < distance Then
                best = item.Row
                distance = gap
            End If
        Next
        Return best
    End Function

    Friend Sub CheckBendClick(line As FlatBendLine, expected As Integer)
        Dim project = ProjectFlat()
        If project Is Nothing Then Throw New InvalidOperationException("Laotuse klõpsutesti vaate suurus on " & ClientSize.ToString() & ".")
        Dim clickPoint = Point.Round(project((line.X1 + line.X2) / 2, (line.Y1 + line.Y2) / 2))
        If PickBend(clickPoint) <> expected Then Throw New InvalidOperationException("Laotuse lõigult ei leitud õiget painet.")
        OnMouseClick(New MouseEventArgs(MouseButtons.Left, 1, clickPoint.X, clickPoint.Y, 0))
    End Sub

    Protected Overrides Sub OnMouseClick(e As MouseEventArgs)
        MyBase.OnMouseClick(e)
        If e.Button <> MouseButtons.Left Then Return
        Dim index = PickBend(e.Location)
        If index >= 0 Then RaiseEvent RowPicked(index)
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics
        g.Clear(BackColor)
        g.SmoothingMode = SmoothingMode.AntiAlias
        Dim project = ProjectFlat()
        If project Is Nothing Then Return
        Dim caption = If(HasPattern, patternCaption & " · " & shownPattern.Width.ToString("0.##") & " × " & shownPattern.Height.ToString("0.##"),
                         "Lahtilaotus · " & If(shownResult?.FlatLength, 0).ToString("0.##") & " × " & stripWidthMm.ToString("0.##")) & " mm"
        TextRenderer.DrawText(g, caption, Font, New Rectangle(16, 5, Math.Max(1, ClientSize.Width - 32), Font.Height + 8),
                              Color.FromArgb(32, 54, 80), TextFormatFlags.EndEllipsis Or TextFormatFlags.VerticalCenter)
        Using outline As New Pen(Color.FromArgb(46, 63, 83), 1.5F),
              upPen As New Pen(Color.Firebrick, 1.7F), downPen As New Pen(Color.RoyalBlue, 1.7F) With {.DashStyle = DashStyle.Dash},
              rolledPen As New Pen(Color.DarkOrange, 1.6F) With {.DashStyle = DashStyle.Dot}, unknownPen As New Pen(Color.ForestGreen, 1.6F),
              selectedPen As New Pen(Color.FromArgb(204, 129, 44), 5.0F), holePen As New Pen(Color.Red, 2.5F)
            If HasPattern Then
                For Each contour In shownPattern.Contours
                    Dim points = contour.ToPoints(0.05).Select(Function(v) project(v.X, v.Y)).ToArray()
                    If points.Length >= 3 Then g.DrawPolygon(outline, points)
                Next
                For holeIndex = 0 To shownPattern.Holes.Count - 1
                    Dim points = shownPattern.Holes(holeIndex).ToPoints(0.05).Select(Function(v) project(v.X, v.Y)).ToArray()
                    If points.Length >= 3 Then g.DrawPolygon(If(markedHoles.Contains(holeIndex), holePen, outline), points)
                Next
            Else
                Dim a = project(0, Math.Max(1, stripWidthMm)), b = project(shownResult.FlatLength, 0)
                g.DrawRectangle(outline, a.X, a.Y, b.X - a.X, b.Y - a.Y)
            End If
            Dim labels As New List(Of (Bend As FlatBendLine, Row As Integer, A As PointF, B As PointF))
            For Each item In VisibleBends()
                Dim a = project(item.Bend.X1, item.Bend.Y1), b = project(item.Bend.X2, item.Bend.Y2)
                If item.Row >= 0 AndAlso item.Row = pickedBend Then g.DrawLine(selectedPen, a, b)
                g.DrawLine(If(directionUnknown, unknownPen, If(item.Bend.IsRolled, rolledPen, If(item.Bend.Up, upPen, downPen))), a, b)
                If item.Row >= 0 Then labels.Add((item.Bend, item.Row, a, b))
            Next
            Dim used As New List(Of Rectangle)
            For Each group In labels.GroupBy(Function(item) item.Row).OrderByDescending(Function(items) items.Key = pickedBend)
                Dim item = group.OrderByDescending(Function(entry) entry.Bend.Length).First()
                Dim label = "P" & (item.Row + 1).ToString()
                If Not directionUnknown Then label &= If(item.Bend.Up, " ↑", " ↓")
                Dim size = TextRenderer.MeasureText(g, label, Font)
                Dim x = CInt((item.A.X + item.B.X - size.Width) / 2)
                Dim y = CInt(Math.Min(item.A.Y, item.B.Y)) - size.Height - 2
                Dim bounds As New Rectangle(Math.Clamp(x, 2, Math.Max(2, ClientSize.Width - size.Width - 2)),
                                            Math.Clamp(y, Font.Height + 8, Math.Max(Font.Height + 8, ClientSize.Height - size.Height - 2)), size.Width, size.Height)
                If used.Any(Function(box) box.IntersectsWith(bounds)) Then Continue For
                used.Add(bounds)
                Dim active = item.Row = pickedBend
                TextRenderer.DrawText(g, label, Font, bounds, If(active, Color.SaddleBrown, Color.FromArgb(32, 54, 80)),
                                      If(active, Color.Linen, BackColor), TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter)
            Next
        End Using
    End Sub
End Class
