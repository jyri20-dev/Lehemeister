Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Globalization
Imports System.Windows.Forms
Imports DxfSorter.Bending

' Painutuse simulatsiooni vaade (1.9.0): ristlõige templi, matriitsi, tala ja lauaga. Geomeetria ja kokkupõrke kontroll tulevad
' DxfSorter.Core/Bending/BendSimulation-ist (kontroll BendSimulationRegression); siin on ainult joonistamine.
Friend Class BendSimCanvas
    Inherits Control

    Private shownFrame As SimulationFrame
    Private caption As String = ""
    Private emptyText As String = ""
    Private outcome As BendCheckStatus
    Private upper As ToolSpan
    Private lower As ToolSpan
    Private pressLength As Double
    Private bendSpan As Double
    Private sceneMode As Integer
    Private punchTitle As String = ""
    Private dieTitle As String = ""
    ' Detaili tegelik kontuur; Nothing = ristlõige üle painde pikkuse.
    Private partOutline As PartOutline
    ' 3D-vaate kaamera: lohistamine pöörab, parem/keskmine nupp nihutab, ratas suumib, topeltklõps taastab.
    Private ReadOnly camera As New SceneCamera
    Private sceneModel As PressSceneModel
    ' Kõigi sammude ühine ümbris (PressScene3D.SceneEnvelope): pildi mõõtkava ja kese ei muutu esitamise ajal. Nothing = kaadri enda järgi.
    Private fitModel As PressSceneModel
    ' 1.41.0: mida pildil näidatakse (pink, tööriistad, tagapiire, põrand ja operaator).
    Private options As New SceneOptions
    ''' <summary>Kas simulatsioon parajasti mängib: kui silutud pilt on selle akna suuruse juures aeglane, näidatakse esitamise ajal silumata kaadreid.</summary>
    Public Property IsPlaying As Func(Of Boolean)
    Private Const SlowFrameMs As Long = 45
    Private smoothFrameMs As Long
    Private dragButton As MouseButtons = MouseButtons.None
    Private dragLast As Point
    Private dragDistance As Integer
    ' Päise üksikasjad: klõps päisel peidab / näitab need.
    Private detailsCollapsed As Boolean
    Private captionBottom As Integer

    ' Päise paneel pildi kohal (vaikimisi väljas: pilt peab olema puhas).
    Public Property ShowCaption As Boolean
    ' Kohtspikker ilmub hiljem ja kaob kiiremini, et see pilti ei kataks (1.13.31).
    Private ReadOnly hints As New ToolTip With {.InitialDelay = 1500, .AutoPopDelay = 3500}

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw Or ControlStyles.Selectable, True)
        BackColor = Color.White
        hints.SetTipText(Me, "Lohista = pööra · parem nupp = nihuta · ratas = suum · topeltklõps = algvaade")
    End Sub

    ' frame = Nothing → näidatakse ainult teksti (nt miks simulatsiooni ei ole).
    Public Sub Display(frame As SimulationFrame, message As String, Optional span As Double = 0, Optional machineWidth As Double = 0,
                       Optional punch As ToolSpan = Nothing, Optional die As ToolSpan = Nothing,
                       Optional punchName As String = "", Optional dieName As String = "")
        shownFrame = frame
        caption = If(frame Is Nothing, "", If(message, ""))
        emptyText = If(frame Is Nothing, If(message, ""), "")
        bendSpan = span
        pressLength = machineWidth
        upper = punch
        lower = die
        punchTitle = If(punchName, "").Trim()
        dieTitle = If(dieName, "").Trim()
        sceneModel = Nothing
        Invalidate()
    End Sub

    ' Kutsutakse enne Display-d.
    Public Sub SetOutline(outline As PartOutline)
        partOutline = outline
        sceneModel = Nothing
    End Sub

    ' Ühine ümbris järgmiste kaadrite mahutamiseks; kutsutakse enne Display-d.
    Public Sub SetFit(model As PressSceneModel)
        fitModel = model
    End Sub

    Public Sub SetOptions(value As SceneOptions)
        options = If(value, New SceneOptions)
        sceneModel = Nothing
        Invalidate()
    End Sub

    Public Sub SetSceneMode(mode As Integer)
        sceneMode = mode
        sceneModel = Nothing
        fitModel = Nothing
        camera.Reset(mode = 1)
        Invalidate()
    End Sub

    ' Algvaade (vaatenurk, suum ja nihe).
    Public Sub ResetCamera()
        camera.Reset(sceneMode = 1)
        Invalidate()
    End Sub

    Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
        MyBase.OnMouseDown(e)
        Focus()
        dragButton = e.Button
        dragLast = e.Location
        dragDistance = 0
    End Sub

    Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
        MyBase.OnMouseMove(e)
        If dragButton = MouseButtons.None OrElse sceneMode = 2 Then Return
        Dim dx = e.X - dragLast.X, dy = e.Y - dragLast.Y
        dragLast = e.Location
        dragDistance += Math.Abs(dx) + Math.Abs(dy)
        If dragButton = MouseButtons.Left Then
            ' 1.13.93 (kasutaja 22.12.2026): detail pöörab hiirega samas suunas (nagu 3D detaili vaates).
            camera.Yaw += dx * 0.5
            camera.Pitch = Math.Clamp(camera.Pitch + dy * 0.5, -89, 89)
        Else
            camera.PanX += dx
            camera.PanY += dy
        End If
        camera.Moved = True
        Invalidate()
    End Sub

    Protected Overrides Sub OnMouseUp(e As MouseEventArgs)
        MyBase.OnMouseUp(e)
        ' Klõps (ilma lohistamata) päisel: peida või näita üksikasjad.
        If e.Button = MouseButtons.Left AndAlso dragDistance < 4 AndAlso e.Y <= captionBottom Then
            detailsCollapsed = Not detailsCollapsed
            Invalidate()
        End If
        Dim wasDragging = dragButton <> MouseButtons.None AndAlso dragDistance >= 4
        dragButton = MouseButtons.None
        ' Lohistamise ajal joonistati kiirelt; nüüd silutud pilt.
        If wasDragging Then Invalidate()
    End Sub

    Protected Overrides Sub OnMouseWheel(e As MouseEventArgs)
        MyBase.OnMouseWheel(e)
        If sceneMode = 2 Then Return
        camera.Zoom = Math.Clamp(camera.Zoom * If(e.Delta > 0, 1.15, 1 / 1.15), 0.2, 25)
        camera.Moved = True
        Invalidate()
    End Sub

    Protected Overrides Sub OnMouseDoubleClick(e As MouseEventArgs)
        MyBase.OnMouseDoubleClick(e)
        If e.Y > captionBottom Then ResetCamera()
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then hints.Dispose()
        MyBase.Dispose(disposing)
    End Sub

    Public Sub SetOutcome(status As BendCheckStatus)
        outcome = status
        Invalidate()
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        MyBase.OnPaint(e)
        Dim g = e.Graphics
        g.SmoothingMode = SmoothingMode.AntiAlias
        g.Clear(Color.FromArgb(242, 246, 250))
        Dim pad = DrawCaption(g)
        If shownFrame Is Nothing OrElse shownFrame.Part Is Nothing OrElse shownFrame.Part.Length < 3 Then
            If emptyText.Length > 0 Then
                Using brush As New SolidBrush(Color.Gray)
                    g.DrawString(emptyText, Font, brush, New RectangleF(14, pad + 8, Math.Max(1, Width - 28), Math.Max(1, Height - pad - 8)))
                End Using
            End If
            Return
        End If
        Dim sceneBottom = Math.Max(pad + 1, Height)
        If sceneMode <> 2 AndAlso bendSpan > 0 Then
            ' Puhas pilt kogu vaate ulatuses: teksti pildil ei ole (juhis on kohtspikris, selgitused vaate all).
            Dim scene = New Rectangle(0, pad, Math.Max(1, Width), Math.Max(1, sceneBottom - pad))
            If sceneModel Is Nothing Then
                sceneModel = PressScene3D.Visible(PressScene3D.Build(shownFrame, bendSpan, pressLength, upper, lower, sceneMode = 1, punchTitle, dieTitle, partOutline), options)
            End If
            Dim playing = IsPlaying IsNot Nothing AndAlso IsPlaying.Invoke()
            Dim quality = If(dragButton <> MouseButtons.None OrElse (playing AndAlso smoothFrameMs > SlowFrameMs), 1, 2)
            Dim watch = Stopwatch.StartNew()
            PressScene.Draw(g, scene, sceneModel, camera, sceneMode = 1, quality, fitModel, Font, options)
            If quality = 2 Then smoothFrameMs = watch.ElapsedMilliseconds
            Return
        End If
        ' Vaateaken: detail, matriits ja templi alumine osa; tala ja laud ulatuvad vajadusel pildist välja.
        Dim minX = Double.MaxValue, maxX = Double.MinValue, minY = Double.MaxValue, maxY = Double.MinValue
        For Each p In shownFrame.Part.Concat(shownFrame.Die).Concat(If(shownFrame.CrossWall, Array.Empty(Of SimPoint)()))
            minX = Math.Min(minX, p.X) : maxX = Math.Max(maxX, p.X) : minY = Math.Min(minY, p.Y) : maxY = Math.Max(maxY, p.Y)
        Next
        Dim punchLow = shownFrame.Punch.Min(Function(p) p.Y), punchHigh = shownFrame.Punch.Max(Function(p) p.Y)
        maxY = Math.Max(maxY, punchHigh + 25)
        minY = Math.Min(minY, punchLow) - 25
        For Each p In shownFrame.Punch
            minX = Math.Min(minX, p.X) : maxX = Math.Max(maxX, p.X)
        Next
        If shownFrame.FailureKind <> SimFailureKind.GaugeOutOfRange Then maxX = Math.Max(maxX, shownFrame.GaugeDistance + 12)
        ' 1.13.98: põhjajoon (ees operaator, taga sein) matriitsi aluse kõrgusel.
        Dim base = If(shownFrame.DieAdapter IsNot Nothing AndAlso shownFrame.DieAdapter.Length > 0, shownFrame.DieAdapter, shownFrame.Die)
        Dim floorY = base.Min(Function(p) p.Y)
        Dim dieLeft = shownFrame.Die.Min(Function(p) p.X), dieRight = shownFrame.Die.Max(Function(p) p.X)
        Dim sideHeight = Math.Max(1, maxY - floorY)
        Dim frontEnd = Math.Min(minX, dieLeft - 0.6 * sideHeight), wallX = maxX + 0.2 * sideHeight
        minX = frontEnd : maxX = wallX
        minY = Math.Min(minY, floorY - 0.04 * sideHeight)
        Dim topPad = pad + 10, margin = 14
        Dim spanX = Math.Max(maxX - minX, 1), spanY = Math.Max(maxY - minY, 1)
        Dim zoom = Math.Min((Width - 2 * margin) / spanX, (sceneBottom - topPad - margin) / spanY)
        If zoom <= 0 OrElse Double.IsNaN(zoom) Then Return
        Dim offsetX = margin + ((Width - 2 * margin) - spanX * zoom) / 2 - minX * zoom
        Dim offsetY = topPad + ((sceneBottom - topPad - margin) - spanY * zoom) / 2 + maxY * zoom
        Dim map As Func(Of SimPoint, PointF) = Function(p As SimPoint) New PointF(CSng(offsetX + p.X * zoom), CSng(offsetY - p.Y * zoom))
        Using toolBrush As New SolidBrush(Color.FromArgb(200, 204, 210)), frameBrush As New SolidBrush(Color.FromArgb(228, 230, 234)), toolPen As New Pen(Color.FromArgb(90, 96, 105), 1.0F),
              partBrush As New SolidBrush(If(shownFrame.Collision, Color.FromArgb(230, 90, 80), Color.FromArgb(60, 130, 215))), partPen As New Pen(If(shownFrame.Collision, Color.DarkRed, Color.FromArgb(20, 70, 140)), 1.2F),
              gaugeBrush As New SolidBrush(Color.FromArgb(142, 118, 182))
            Dim struck = Function(element As SimElement) shownFrame.Collision AndAlso shownFrame.CollisionElement = element
            Dim adapterStruck = PressScene3D.AdapterStruck(shownFrame)
            If options.Press OrElse (struck(SimElement.Table) AndAlso Not adapterStruck) Then FillShape(g, shownFrame.Table, map, frameBrush, toolPen)
            If options.Press OrElse struck(SimElement.Ram) Then FillShape(g, shownFrame.Ram, map, frameBrush, toolPen)
            If options.Tools OrElse struck(SimElement.Die) OrElse adapterStruck Then FillShape(g, shownFrame.DieAdapter, map, frameBrush, toolPen)
            If options.Tools OrElse struck(SimElement.Die) Then FillShape(g, shownFrame.Die, map, toolBrush, toolPen)
            If options.Tools OrElse struck(SimElement.Punch) Then FillShape(g, shownFrame.Punch, map, toolBrush, toolPen)
            ' Tagapiire: detaili tagumine serv enne painutust.
            If shownFrame.FailureKind = SimFailureKind.GaugeOutOfRange OrElse Not options.Gauge Then
                ' Tagapiire ei olnud selles asendis saavutatav. Näita põhjust päises, mitte oletatavat sõrme asendit.
            ElseIf shownFrame.BackGauge IsNot Nothing Then
                FillShape(g, shownFrame.BackGauge, map, gaugeBrush, toolPen)
            Else
                Dim stopAt = map(New SimPoint(shownFrame.GaugeDistance, 0))
                g.FillRectangle(gaugeBrush, stopAt.X, stopAt.Y - CSng(Math.Max(10, 14 * zoom)), CSng(Math.Max(6, 8 * zoom)), CSng(Math.Max(12, 18 * zoom)))
            End If
            If shownFrame.CrossWall IsNot Nothing Then
                Using wall As New SolidBrush(Color.FromArgb(95, partBrush.Color))
                    FillShape(g, shownFrame.CrossWall, map, wall, partPen)
                End Using
            End If
            FillShape(g, shownFrame.Part, map, partBrush, partPen)
            DrawPartSides(g, map)
            If shownFrame.Collision AndAlso shownFrame.ContactPoint.HasValue Then
                Dim hit = map(shownFrame.ContactPoint.Value)
                Using ring As New Pen(Color.FromArgb(230, 10, 10), 3.0F)
                    g.DrawEllipse(ring, hit.X - 12, hit.Y - 12, 24, 24)
                    g.DrawLine(ring, hit.X - 18, hit.Y, hit.X + 18, hit.Y)
                    g.DrawLine(ring, hit.X, hit.Y - 18, hit.X, hit.Y + 18)
                End Using
            End If
        End Using
        If Not options.Guides Then Return
        ' Külgvaates on operaator vasakul (−X) ja sein tagapiirde taga paremal (+X).
        Using frontPen As New Pen(Color.FromArgb(0, 94, 106), 4.0F), rearPen As New Pen(Color.FromArgb(157, 88, 14), 4.0F)
            g.DrawLine(frontPen, map(New SimPoint(frontEnd, floorY)), map(New SimPoint(dieLeft, floorY)))
            g.DrawLines(rearPen, New PointF() {map(New SimPoint(dieRight, floorY)), map(New SimPoint(wallX, floorY)),
                                              map(New SimPoint(wallX, maxY)), map(New SimPoint((dieLeft + dieRight) / 2, maxY))})
        End Using
        Dim floorLength = dieLeft - frontEnd, arrowY = floorY + 0.09 * sideHeight
        PressScene.DrawOperator(g, New Rectangle(0, pad, Math.Max(1, Width), Math.Max(1, sceneBottom - pad)),
                                map(New SimPoint(frontEnd + 0.2 * floorLength, arrowY)), map(New SimPoint(dieLeft - 0.04 * floorLength, arrowY)), Font)
    End Sub

    ' 1.41.0: detaili kaks poolt samades värvides mis 3D-pildil (alumine sinine, pealmine oranž).
    Private Sub DrawPartSides(g As Graphics, map As Func(Of SimPoint, PointF))
        Dim part = shownFrame.Part, count = (part.Length - 1) \ 2
        If shownFrame.Collision OrElse count < 2 OrElse part.Length <> 2 * count + 1 Then Return
        Using bottom As New Pen(Color.FromArgb(255, Color.FromArgb(MeshRaster.BottomColor)), 2.6F), top As New Pen(Color.FromArgb(255, Color.FromArgb(MeshRaster.TopColor)), 2.6F)
            g.DrawLines(bottom, part.Take(count).Select(map).ToArray())
            g.DrawLines(top, part.Skip(count).Take(count).Select(map).ToArray())
        End Using
    End Sub

    Private Function DrawCaption(g As Graphics) As Integer
        ' 14.12.2026: simulatsiooni pildil teksti ei ole. Otsus (nt „Läheb vastu – ei saa painutada“) on vaate all,
        ' üksikasjad arvutuse üksikasjades ja protokollis.
        If Not ShowCaption Then
            captionBottom = 0
            Return 0
        End If
        Dim state = If(outcome?.State, BendCheckState.NoInput)
        Dim failedFrame = shownFrame IsNot Nothing AndAlso (shownFrame.Collision OrElse shownFrame.FailureKind <> SimFailureKind.None)
        If Not failedFrame AndAlso String.IsNullOrEmpty(caption) AndAlso (outcome Is Nothing OrElse state = BendCheckState.NoInput) Then
            captionBottom = 0
            Return 5
        End If
        Dim red = state = BendCheckState.Blocked OrElse (failedFrame AndAlso state = BendCheckState.Passed)
        Dim yellow = Not red AndAlso (failedFrame OrElse state = BendCheckState.Incomplete OrElse state = BendCheckState.Alternative)
        Dim ink = If(red, Color.FromArgb(146, 41, 32), If(yellow, Color.FromArgb(117, 78, 20), Color.FromArgb(38, 63, 83)))
        Dim bg = If(red, Color.FromArgb(251, 231, 228), If(yellow, Color.FromArgb(255, 246, 219), Color.White))
        Dim title = If(red, "Takistus", If(yellow, "Kontrolli enne painutamist", "Painutuse simulatsioon"))
        Dim lines As New List(Of String)
        Dim captionText = caption
        If shownFrame IsNot Nothing AndAlso shownFrame.Details.Count > 0 AndAlso Not caption.Contains("• ") Then
            captionText &= Environment.NewLine & String.Join(Environment.NewLine, shownFrame.Details.Select(Function(line) "• " & line))
        End If
        Dim headline = captionText.Replace(vbCr, "").Split(ChrW(10))(0)
        If outcome IsNot Nothing AndAlso (red OrElse yellow) AndAlso outcome.Detail.Length > 0 AndAlso
           Not outcome.Detail.Contains(headline) AndAlso Not headline.Contains(outcome.Detail) Then lines.Add(outcome.Detail)
        If captionText.Length > 0 AndAlso Not lines.Contains(captionText) Then lines.Add(captionText)
        If upper IsNot Nothing AndAlso lower IsNot Nothing Then lines.Add(upper.Label() & "   ·   " & lower.Label())
        Dim rows = lines.SelectMany(Function(line) line.Replace(vbCr, "").Split(ChrW(10))).ToArray()
        Dim hidden = rows.Count(Function(row) row.StartsWith("• ", StringComparison.Ordinal))
        If detailsCollapsed AndAlso hidden > 0 Then
            rows = rows.Where(Function(row) Not row.StartsWith("• ", StringComparison.Ordinal)).
                Append("▸ " & hidden.ToString() & " üksikasja peidetud (klõpsa päisel)").ToArray()
        End If
        Dim maxWidth = Math.Max(1, Width - 36)
        Dim rowHeights = rows.Select(Function(row) Math.Max(Font.Height + 2, CInt(Math.Ceiling(g.MeasureString(row, Font, maxWidth).Height)))).ToArray()
        Dim messageHeight = rowHeights.Sum()
        Dim panelHeight = Math.Min(Math.Max(Font.Height + 19, Font.Height + messageHeight + 24), Math.Max(42, Me.Height * 11 \ 20))
        Using brush As New SolidBrush(bg), textBrush As New SolidBrush(ink), bold As New Font(Font, FontStyle.Bold)
            g.FillRectangle(brush, 8, 6, Math.Max(1, Width - 16), panelHeight)
            g.DrawString(title, bold, textBrush, 18, 12)
            Dim y = 16 + Font.Height
            For index = 0 To rows.Length - 1
                Dim remaining = Math.Min(rowHeights(index), panelHeight + 3 - y)
                If remaining <= 0 Then Exit For
                g.DrawString(rows(index), Font, textBrush, New RectangleF(18, y, maxWidth, remaining))
                y += rowHeights(index)
            Next
        End Using
        captionBottom = panelHeight + 8
        Return panelHeight + 8
    End Function

    Private Shared Sub FillShape(g As Graphics, points As SimPoint(), map As Func(Of SimPoint, PointF), brush As Brush, pen As Pen)
        If points Is Nothing OrElse points.Length < 3 Then Return
        Dim mapped = points.Select(map).ToArray()
        g.FillPolygon(brush, mapped)
        g.DrawPolygon(pen, mapped)
    End Sub
End Class
