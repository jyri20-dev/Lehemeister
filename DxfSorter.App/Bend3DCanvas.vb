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

    ' Ääre i silt (nt "47 mm") ja painde i silt (nt "R 3 · 90° · −5,30"); Nothing = silte ei ole.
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
                Using fill As New SolidBrush(Color.FromArgb(CInt(red * quad.Shade), CInt(green * quad.Shade), CInt(blue * quad.Shade)))
                    g.FillPolygon(fill, corners)
                End Using
                ' Kaare lõikude vahele joont ei tõmmata (sile paine); äärte servad joonistatakse.
                If quad.BendIndex < 0 Then g.DrawPolygon(edgePen, corners)
            Next
        End Using
        PaintLabels(g, BendGeometry.Project(meshQuads, viewYaw, viewPitch), fit, midX, midY)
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

' Lahtilõige: ristkülik pinnalaotus × laius, painde jooned (üles = punane pidev, alla = sinine katkend, nagu BySofti 2D-vaates) ja nende kaugused.
Friend Class BendFlatCanvas
    Inherits Control

    Private shownResult As FlatResult
    Private markingsVisible As Boolean = True

    Public Sub ShowMarkings(value As Boolean)
        markingsVisible = value
        Invalidate()
    End Sub
    Private shownPattern As FlatPattern
    Private patternCaption As String = "STEP-i lahtilaotus"
    Private directionUnknown As Boolean
    ' Klõps painde joonel (ristküliku vaates): tabelirea number.
    Public Event RowPicked(rowIndex As Integer)

    Protected Overrides Sub OnMouseClick(e As MouseEventArgs)
        MyBase.OnMouseClick(e)
        If Not markingsVisible OrElse shownResult Is Nothing OrElse (shownPattern IsNot Nothing AndAlso shownPattern.Contours.Count > 0) Then Return
        ' Sama paigutus mis OnPaint-is.
        Dim flatLen = CSng(shownResult.FlatLength), stripW = CSng(Math.Max(stripWidthMm, 1))
        Dim areaW = ClientSize.Width - 40.0F, areaH = ClientSize.Height - 70.0F
        If areaW <= 10 OrElse areaH <= 10 OrElse flatLen <= 0 Then Return
        Dim fit = Math.Min(areaW / flatLen, areaH / stripW)
        Dim leftX = 20 + (areaW - flatLen * fit) / 2
        Dim best = -1, bestGap = 10.0
        For i = 0 To shownResult.BendLines.Length - 1
            Dim gap = Math.Abs(leftX + shownResult.BendLines(i) * fit - e.X)
            If gap < bestGap Then
                best = i : bestGap = gap
            End If
        Next
        If best >= 0 Then RaiseEvent RowPicked(best)
    End Sub
    Private stripWidthMm As Double
    Private pickedBend As Integer = -1

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
        BackColor = Color.White
    End Sub

    ' STEP-ist loetud detaili tegelik lahtilaotus (kontuur, avad, painde jooned); Nothing = tagasi ristküliku vaatesse.
    Public Sub DisplayPattern(pattern As FlatPattern, Optional caption As String = "STEP-i lahtilaotus", Optional unknownDirection As Boolean = False)
        shownPattern = pattern
        patternCaption = caption
        directionUnknown = unknownDirection
        Invalidate()
    End Sub

    Private Sub PaintPattern(g As Graphics)
        Dim spanX = CSng(Math.Max(shownPattern.Width, 0.001)), spanY = CSng(Math.Max(shownPattern.Height, 0.001))
        Dim areaW = ClientSize.Width - 40.0F, areaH = ClientSize.Height - 50.0F
        If areaW <= 10 OrElse areaH <= 10 Then Return
        Dim fit = Math.Min(areaW / spanX, areaH / spanY)
        Dim leftX = 20 + (areaW - spanX * fit) / 2, bottomY = 34 + (areaH + spanY * fit) / 2
        Dim originX = shownPattern.MinX, originY = shownPattern.MinY
        Dim place As Func(Of Double, Double, PointF) = Function(x, y) New PointF(leftX + CSng(x - originX) * fit, bottomY - CSng(y - originY) * fit)
        Using outline As New Pen(Color.Black, 1.5F), upPen As New Pen(Color.Red, 2.0F), downPen As New Pen(Color.Blue, 1.5F) With {.DashStyle = DashStyle.Dash}, rolledPen As New Pen(Color.DarkOrange, 1.5F) With {.DashStyle = DashStyle.Dot}, unknownPen As New Pen(Color.ForestGreen, 1.5F), labelBrush As New SolidBrush(Color.Black)
            g.DrawString(patternCaption & " " & shownPattern.Width.ToString("0.00", CultureInfo.CurrentCulture) & " × " & shownPattern.Height.ToString("0.00", CultureInfo.CurrentCulture) & " mm" & If(directionUnknown, " · roheline = paindejoon", If(markingsVisible, " · punane = üles, sinine katkend = alla, oranž = valtsimissamm", "")), Font, labelBrush, 20, 8)
            For Each contour In shownPattern.Contours.Concat(shownPattern.Holes)
                Dim points = contour.ToPoints(0.05).Select(Function(v) place(v.X, v.Y)).ToArray()
                If points.Length >= 3 Then g.DrawPolygon(outline, points)
            Next
            If Not markingsVisible AndAlso Not directionUnknown Then Return
            For Each line In If(directionUnknown, shownPattern.BendLines.AsEnumerable(), shownPattern.MarkingLines)
                g.DrawLine(If(directionUnknown, unknownPen, If(line.IsRolled, rolledPen, If(line.Up, upPen, downPen))), place(line.X1, line.Y1), place(line.X2, line.Y2))
            Next
        End Using
    End Sub

    Public Sub Display(result As FlatResult, partWidthMm As Double)
        shownResult = result
        stripWidthMm = partWidthMm
        Invalidate()
    End Sub

    Public Sub Highlight(bendIndex As Integer)
        If pickedBend = bendIndex Then Return
        pickedBend = bendIndex
        Invalidate()
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics
        g.Clear(BackColor)
        g.SmoothingMode = SmoothingMode.AntiAlias
        If shownPattern IsNot Nothing AndAlso shownPattern.Contours.Count > 0 Then
            PaintPattern(g)
            Return
        End If
        If shownResult Is Nothing Then Return
        Dim flatLen = CSng(shownResult.FlatLength), stripW = CSng(Math.Max(stripWidthMm, 1))
        Dim areaW = ClientSize.Width - 40.0F, areaH = ClientSize.Height - 70.0F
        If areaW <= 10 OrElse areaH <= 10 OrElse flatLen <= 0 Then Return
        Dim fit = Math.Min(areaW / flatLen, areaH / stripW)
        Dim leftX = 20 + (areaW - flatLen * fit) / 2, topY = 30.0F
        Using outline As New Pen(Color.Black, 1.5F), upPen As New Pen(Color.Red, 2.0F), downPen As New Pen(Color.Blue, 1.5F) With {.DashStyle = DashStyle.Dash}, pickPen As New Pen(Color.DarkOrange, 4.0F), labelBrush As New SolidBrush(Color.Black)
            g.DrawString("Pinnalaotus " & shownResult.FlatLength.ToString("0.00", CultureInfo.CurrentCulture) & " × " & stripWidthMm.ToString("0.##", CultureInfo.CurrentCulture) & " mm    (punane = paine üles, sinine katkend = alla)", Font, labelBrush, 20, 8)
            g.DrawRectangle(outline, leftX, topY, flatLen * fit, stripW * fit)
            If Not markingsVisible Then Return
            For i = 0 To shownResult.BendLines.Length - 1
                Dim px = leftX + CSng(shownResult.BendLines(i)) * fit
                If i = pickedBend Then g.DrawLine(pickPen, px, topY, px, topY + stripW * fit)
                g.DrawLine(If(shownResult.Ups(i), upPen, downPen), px, topY, px, topY + stripW * fit)
                g.DrawString(shownResult.BendLines(i).ToString("0.##", CultureInfo.CurrentCulture), Font, labelBrush, px + 2, topY + stripW * fit + 2 + (i Mod 2) * Font.Height)
            Next
        End Using
    End Sub
End Class
