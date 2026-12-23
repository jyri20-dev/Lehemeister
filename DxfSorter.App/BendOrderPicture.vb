Imports System.Collections.Generic
Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Globalization
Imports System.Linq
Imports System.Windows.Forms
Imports DxfSorter.Bending

''' <summary>Painete järjekorra akna pildi andmed (1.18.0): lahtilaotus paindejoontega ja 3D-detail valitud sammuni.
''' Painde Id on sama, mis järjekorra akna real.</summary>
Friend NotInheritable Class BendOrderScene
    ''' <summary>Lahtilaotuse suletud jooned (kontuur, avad) millimeetrites, Y üles.</summary>
    Public ReadOnly Property Outlines As New List(Of PointF())
    ''' <summary>Paindejooned; ühel paindel võib olla mitu lõiku (katkestatud või valtsitud paine).</summary>
    Public ReadOnly Property Lines As New List(Of (Id As Integer, A As PointF, B As PointF))
    ''' <summary>3D-detail: järjekord, valitud koht (−1 = valmis detail) ja valitud painde osa lõppnurgast (0…1).
    ''' Nothing = 3D-pilti ei ole, näidatakse ainult lahtilaotust.</summary>
    Public Property Stage As Func(Of Integer(), Integer, Double, List(Of MeshQuad))
    ''' <summary>True: võrgu BendIndex on painde Id (3D-s saab painde esile tõsta ja sammu numbriga tähistada).</summary>
    Public Property MeshHasBendIds As Boolean
    ''' <summary>True: Stage on kiire, valitud paine painutatakse pildil sujuvalt.</summary>
    Public Property Animated As Boolean
    ''' <summary>Selgitus 3D-pildi kohta (mida pilt näitab).</summary>
    Public Property StageNote As String = ""
    ''' <summary>Vaate kindel raadius millimeetrites, et sammhaaval muutuv detail ei muudaks suurust (0 = võrgu enda järgi).</summary>
    Public Property ViewRadius As Double
    ''' <summary>Märkus lahtilaotuse pildi kohta (nt et pika profiili laius on pildil lühendatud); "" = ei ole.</summary>
    Public Property FlatNote As String = ""

    ''' <summary>Lahtilaotus on kõrgem kui lai: pilt mahub paremini 3D-vaate kõrvale kui alla.</summary>
    Public Function FlatIsTall() As Boolean
        Dim all = Outlines.SelectMany(Function(outline) outline).Concat(Lines.SelectMany(Function(line) New PointF() {line.A, line.B})).ToList()
        If all.Count < 2 Then Return False
        Return all.Max(Function(p) p.Y) - all.Min(Function(p) p.Y) >= 0.9 * (all.Max(Function(p) p.X) - all.Min(Function(p) p.X))
    End Function
End Class

''' <summary>Painete järjekorra akna pilt (1.18.0, kasutaja 23.12.2026: "võiks kuvada kõrval ka seda pilti et mida muudad" ja
''' "3d formaadis võiks muutus näidata"): üleval 3D-detail, mis on painutatud valitud sammuni (varasemad painded tehtud, valitud
''' paine esile tõstetud, hilisemad veel sirged), all lahtilaotus, kus iga paindejoone juures on sammu number.</summary>
Friend NotInheritable Class BendOrderPicture
    Inherits Panel

    Private Const FrameCount As Integer = 12
    Private ReadOnly scene As BendOrderScene
    Private ReadOnly captions As Func(Of Integer, String)
    Private ReadOnly details As Func(Of Integer, String)
    Private ReadOnly title As New Label With {.AutoSize = True, .Margin = New Padding(3, 0, 3, 2)}
    Private ReadOnly note As New Label With {.AutoSize = True, .Margin = New Padding(3, 0, 3, 6), .Tag = "muted"}
    Private ReadOnly canvas As Bend3DCanvas
    Private ReadOnly flat As BendOrderFlatCanvas
    Private ReadOnly timer As New Timer With {.Interval = 35}
    Private shownOrder As Integer() = Array.Empty(Of Integer)()
    Private shownPosition As Integer = -1
    Private frame As Integer

    ''' <summary>Kasutaja klõpsas pildil paindel (painde Id).</summary>
    Public Event BendPicked(id As Integer)

    ''' <param name="captions">Painde lühike nimi tähisele, nt "P2".</param>
    ''' <param name="details">Painde nimi, suund ja nurk pealkirja, nt "P2 ↑ 90°".</param>
    Public Sub New(scene As BendOrderScene, captions As Func(Of Integer, String), details As Func(Of Integer, String))
        Me.scene = scene
        Me.captions = captions
        Me.details = details
        Margin = New Padding(14, 0, 0, 0)
        Dim layout As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 2, .RowCount = 4, .Margin = New Padding(0)}
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.Controls.Add(title, 0, 0)
        layout.SetColumnSpan(title, 2)
        layout.Controls.Add(note, 0, 1)
        layout.SetColumnSpan(note, 2)
        flat = New BendOrderFlatCanvas(scene, captions) With {.Dock = DockStyle.Fill, .Margin = New Padding(0)}
        If scene.Stage IsNot Nothing Then
            canvas = New Bend3DCanvas With {.Dock = DockStyle.Fill, .Margin = New Padding(0), .ToolsAllowed = False, .PlainHint = True,
                .FixedRadius = scene.ViewRadius, .AccessibleName = "Detail valitud sammuni (3D)"}
            canvas.SetEmptyMessage("3D-pilti selle sammu kohta ei ole.")
            ' Paigutus lahtilaotuse kuju järgi: kõrge laotus 3D kõrvale, lai laotus 3D alla (nii on mõlemad pildid võimalikult suured).
            If scene.FlatIsTall() Then
                layout.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 60))
                layout.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 40))
                layout.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
                layout.RowStyles.Add(New RowStyle(SizeType.Absolute, 0))
                flat.Margin = New Padding(8, 0, 0, 0)
                layout.Controls.Add(canvas, 0, 2)
                layout.Controls.Add(flat, 1, 2)
            Else
                layout.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
                layout.ColumnStyles.Add(New ColumnStyle(SizeType.Absolute, 0))
                layout.RowStyles.Add(New RowStyle(SizeType.Percent, 62))
                layout.RowStyles.Add(New RowStyle(SizeType.Percent, 38))
                flat.Margin = New Padding(0, 8, 0, 0)
                layout.Controls.Add(canvas, 0, 2)
                layout.Controls.Add(flat, 0, 3)
            End If
            AddHandler canvas.LabelClicked, Sub(isBend, index) If isBend Then RaiseEvent BendPicked(index)
        Else
            layout.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
            layout.ColumnStyles.Add(New ColumnStyle(SizeType.Absolute, 0))
            layout.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
            layout.RowStyles.Add(New RowStyle(SizeType.Absolute, 0))
            layout.Controls.Add(flat, 0, 2)
        End If
        Controls.Add(layout)
        AddHandler flat.BendPicked, Sub(id) RaiseEvent BendPicked(id)
        AddHandler timer.Tick, AddressOf NextFrame
        AddHandler SizeChanged, Sub() note.MaximumSize = New Size(Math.Max(120, ClientSize.Width - 8), 0)
    End Sub

    ' Pealkiri akna kirjast veidi suurem ja paks; kiri tuleb aknalt (teema, väike ekraan), seepärast seatakse see kirja muutumisel.
    Private titleFont As Font

    Protected Overrides Sub OnFontChanged(e As EventArgs)
        MyBase.OnFontChanged(e)
        Dim previous = titleFont
        titleFont = New Font(Font.FontFamily, Font.Size * 1.2F, FontStyle.Bold)
        title.Font = titleFont
        previous?.Dispose()
    End Sub

    Protected Overrides Sub OnParentChanged(e As EventArgs)
        MyBase.OnParentChanged(e)
        OnFontChanged(EventArgs.Empty)
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then
            timer.Stop()
            timer.Dispose()
            titleFont?.Dispose()
        End If
        MyBase.Dispose(disposing)
    End Sub

    ''' <summary>Näitab järjekorra sammu position (−1 = midagi ei ole valitud: valmis detail). animate: valitud paine painutatakse
    ''' pildil sirgest lõppnurgani (ainult kiire 3D korral).</summary>
    Public Sub ShowStep(order As Integer(), position As Integer, animate As Boolean)
        shownOrder = If(order, Array.Empty(Of Integer)()).ToArray()
        shownPosition = If(position >= 0 AndAlso position < shownOrder.Length, position, -1)
        flat.SetState(shownOrder, shownPosition)
        If shownPosition < 0 Then
            title.Text = "Valmis detail"
        Else
            title.Text = "Samm " & (shownPosition + 1).ToString(CultureInfo.CurrentCulture) & "/" & shownOrder.Length.ToString(CultureInfo.CurrentCulture) &
                " · " & details(shownOrder(shownPosition))
        End If
        note.Text = If(canvas Is Nothing, "Paindejoone juures on sammu number. Valitud paine on esile tõstetud.",
                       If(scene.StageNote <> "", scene.StageNote, "Detail pärast seda sammu: varasemad painded on tehtud, hilisemad veel sirged."))
        If canvas Is Nothing Then Return
        timer.Stop()
        If scene.MeshHasBendIds Then
            Dim labels(If(shownOrder.Length = 0, -1, shownOrder.Max())) As String
            For stepIndex = 0 To shownOrder.Length - 1
                If shownOrder(stepIndex) >= 0 Then labels(shownOrder(stepIndex)) = (stepIndex + 1).ToString(CultureInfo.CurrentCulture) & " · " & captions(shownOrder(stepIndex))
            Next
            canvas.SetLabels(Nothing, labels)
            canvas.ShowAllLabels(True)
        End If
        If scene.Animated AndAlso animate AndAlso shownPosition >= 0 AndAlso Visible AndAlso IsHandleCreated Then
            frame = 0
            DrawStage(0)
            timer.Start()
        Else
            DrawStage(1)
        End If
    End Sub

    Private Sub NextFrame(sender As Object, e As EventArgs)
        frame += 1
        Dim t = Math.Min(1.0, frame / CDbl(FrameCount))
        ' Aeglustuv lõpp: paine jõuab nurgani sujuvalt.
        DrawStage(1 - (1 - t) * (1 - t))
        If frame >= FrameCount Then timer.Stop()
    End Sub

    Private Sub DrawStage(fraction As Double)
        Dim quads As List(Of MeshQuad) = Nothing
        Dim previous = Cursor
        If Not scene.Animated Then Cursor = Cursors.WaitCursor
        Try
            quads = scene.Stage(shownOrder, shownPosition, fraction)
        Catch ex As Exception When TypeOf ex Is IO.InvalidDataException OrElse TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is ArgumentException OrElse
            TypeOf ex Is IndexOutOfRangeException
            ' Pilt on abiks, mitte kontroll: kui seda sammu ei saa voltida, jääb lahtilaotus ja järjekorda saab ikka muuta.
            timer.Stop()
            Diagnostics.EventInfo("Painete järjekord: 3D-pilt", ex.Message, Nothing)
        Finally
            If Not scene.Animated Then Cursor = previous
        End Try
        canvas.Display(quads)
        If scene.MeshHasBendIds Then canvas.Highlight(If(shownPosition >= 0, shownOrder(shownPosition), -1))
    End Sub
End Class

''' <summary>Lahtilaotus paindejoontega järjekorra aknas: iga joone juures "samm · paine". Tehtud painded on pideva joonega,
''' valitud paine jämeda oranžiga, tegemata painded katkendjoonega. Klõps joonel või sildil valib selle painde.</summary>
Friend NotInheritable Class BendOrderFlatCanvas
    Inherits Control

    Private ReadOnly scene As BendOrderScene
    Private ReadOnly captions As Func(Of Integer, String)
    Private order As Integer() = Array.Empty(Of Integer)()
    Private position As Integer = -1
    Private ReadOnly chipBoxes As New List(Of (Box As RectangleF, Id As Integer))
    Private ReadOnly lineHits As New List(Of (A As PointF, B As PointF, Id As Integer))

    Public Event BendPicked(id As Integer)

    Public Sub New(scene As BendOrderScene, captions As Func(Of Integer, String))
        Me.scene = scene
        Me.captions = captions
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
        SetStyle(ControlStyles.Selectable, False)
        TabStop = False
        BackColor = Color.White
        AccessibleName = "Lahtilaotus paindejoonte ja sammu numbritega"
        AccessibleRole = System.Windows.Forms.AccessibleRole.Graphic
    End Sub

    Public Sub SetState(newOrder As Integer(), newPosition As Integer)
        order = If(newOrder, Array.Empty(Of Integer)())
        position = newPosition
        Invalidate()
    End Sub

    Private Shared Function Blend(first As Color, second As Color, share As Double) As Color
        Dim keep = 1 - share
        Return Color.FromArgb(CInt(first.R * keep + second.R * share), CInt(first.G * keep + second.G * share), CInt(first.B * keep + second.B * share))
    End Function

    Private Shared Function RoundedBox(bounds As RectangleF, radius As Single) As GraphicsPath
        Dim path As New GraphicsPath()
        Dim d = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height))
        path.AddArc(bounds.Left, bounds.Top, d, d, 180, 90)
        path.AddArc(bounds.Right - d, bounds.Top, d, d, 270, 90)
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90)
        path.AddArc(bounds.Left, bounds.Bottom - d, d, d, 90, 90)
        path.CloseFigure()
        Return path
    End Function

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics
        g.Clear(BackColor)
        g.SmoothingMode = SmoothingMode.AntiAlias
        chipBoxes.Clear()
        lineHits.Clear()
        Dim dark = BackColor.GetBrightness() < 0.5
        Dim ink = If(dark, Color.FromArgb(226, 232, 240), Color.FromArgb(28, 40, 56))
        Dim soft = Blend(ink, BackColor, 0.5)
        Dim doneColor = If(dark, Color.FromArgb(96, 200, 214), Color.FromArgb(0, 112, 128))
        Dim pickColor = If(dark, Color.FromArgb(255, 170, 80), Color.FromArgb(206, 92, 0))
        Dim caption = DxfSorter.UiText.Translate("Lahtilaotus") & If(scene.FlatNote = "", "", " · " & DxfSorter.UiText.Translate(scene.FlatNote))
        TextRenderer.DrawText(g, caption, Font, New Point(8, 5), soft)

        Dim points = scene.Outlines.SelectMany(Function(outline) outline).Concat(scene.Lines.SelectMany(Function(line) New PointF() {line.A, line.B})).ToList()
        If points.Count < 2 Then
            TextRenderer.DrawText(g, DxfSorter.UiText.Translate("Lahtilaotuse pilti selle detaili kohta ei ole."), Font, ClientRectangle, soft,
                                  TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter)
            Return
        End If
        Dim minX = points.Min(Function(p) p.X), maxX = points.Max(Function(p) p.X), minY = points.Min(Function(p) p.Y), maxY = points.Max(Function(p) p.Y)
        Dim spanX = Math.Max(maxX - minX, 0.001F), spanY = Math.Max(maxY - minY, 0.001F)
        ' Seletus all: mida joone kuju tähendab. Kitsas pildis murtakse see mitmele reale (arvutatakse enne, et detail mahuks kohale).
        Dim samples = New(Text As String, Colour As Color, Width As Single, Dashed As Boolean)() {
            (DxfSorter.UiText.Translate("tehtud"), doneColor, 2.0F, False), (DxfSorter.UiText.Translate("valitud"), pickColor, 3.4F, False),
            (DxfSorter.UiText.Translate("tegemata"), soft, 1.5F, True)}
        Dim legendPlaces As New List(Of Point)
        Dim legendRows = 1, legendX = 10
        For Each sample In samples
            Dim itemWidth = 28 + TextRenderer.MeasureText(g, sample.Text, Font).Width + 12
            If legendX > 10 AndAlso legendX + itemWidth - 12 > ClientSize.Width - 4 Then
                legendRows += 1
                legendX = 10
            End If
            legendPlaces.Add(New Point(legendX, legendRows - 1))
            legendX += itemWidth
        Next
        Dim top = Font.Height + 12, bottom = legendRows * (Font.Height + 3) + 11, side = 16
        Dim area As New RectangleF(side, top, ClientSize.Width - 2 * side, ClientSize.Height - top - bottom)
        If area.Width < 30 OrElse area.Height < 30 Then Return
        Dim scale = Math.Min(area.Width / spanX, area.Height / spanY)
        Dim offsetX = area.Left + (area.Width - spanX * scale) / 2, offsetY = area.Top + (area.Height - spanY * scale) / 2
        Dim map = Function(p As PointF) New PointF(offsetX + (p.X - minX) * scale, offsetY + (maxY - p.Y) * scale)

        ' Detail: kontuurid ühe kujundina (paaris-paaritu täide jätab avad tühjaks).
        Using shape As New GraphicsPath(FillMode.Alternate), fill As New SolidBrush(Blend(BackColor, ink, 0.07)), outlinePen As New Pen(ink, 1.4F)
            For Each outline In scene.Outlines
                If outline.Length >= 3 Then shape.AddPolygon(outline.Select(map).ToArray())
            Next
            If shape.PointCount > 0 Then
                g.FillPath(fill, shape)
                g.DrawPath(outlinePen, shape)
            End If
        End Using

        Dim stepOf As New Dictionary(Of Integer, Integer)
        For stepIndex = 0 To order.Length - 1
            stepOf(order(stepIndex)) = stepIndex
        Next
        Dim pickedId = If(position >= 0 AndAlso position < order.Length, order(position), -1)
        Dim groups = scene.Lines.GroupBy(Function(line) line.Id).OrderBy(Function(group) group.Key).ToList()
        ' Valitud paine joonistatakse viimasena, et see jääks teiste peale.
        Dim drawOrder = groups.Where(Function(group) group.Key <> pickedId).Concat(groups.Where(Function(group) group.Key = pickedId)).ToList()
        Using chipFont As New Font(Font.FontFamily, Font.Size * 0.95F, FontStyle.Bold)
            For Each group In drawOrder
                Dim id = group.Key
                Dim stepIndex = -1
                If Not stepOf.TryGetValue(id, stepIndex) Then stepIndex = -1
                Dim picked = id = pickedId
                Dim made = Not picked AndAlso stepIndex >= 0 AndAlso (position < 0 OrElse stepIndex < position)
                Dim colour = If(picked, pickColor, If(made, doneColor, soft))
                Using pen As New Pen(colour, If(picked, 3.4F, If(made, 2.0F, 1.5F)))
                    If Not picked AndAlso Not made Then pen.DashPattern = New Single() {5.0F, 4.0F}
                    pen.StartCap = LineCap.Round
                    pen.EndCap = LineCap.Round
                    For Each line In group
                        Dim a = map(line.A), b = map(line.B)
                        g.DrawLine(pen, a, b)
                        lineHits.Add((a, b, id))
                    Next
                End Using
                ' Silt pikima lõigu juures; kõrvuti joontel eri kõrgusel, et sildid ei kattuks.
                Dim longest = group.OrderByDescending(Function(line) (line.A.X - line.B.X) * (line.A.X - line.B.X) + (line.A.Y - line.B.Y) * (line.A.Y - line.B.Y)).First()
                Dim rank = groups.FindIndex(Function(item) item.Key = id)
                Dim along = 0.5F + ((rank Mod 3) - 1) * 0.26F
                Dim start = map(longest.A), finish = map(longest.B)
                Dim centre As New PointF(start.X + (finish.X - start.X) * along, start.Y + (finish.Y - start.Y) * along)
                Dim text = If(stepIndex >= 0, (stepIndex + 1).ToString(CultureInfo.CurrentCulture) & " · ", "") & captions(id)
                Dim size = g.MeasureString(text, chipFont)
                Dim box As New RectangleF(centre.X - size.Width / 2 - 5, centre.Y - size.Height / 2 - 2, size.Width + 10, size.Height + 4)
                box.X = Math.Max(2, Math.Min(ClientSize.Width - box.Width - 2, box.X))
                box.Y = Math.Max(2, Math.Min(ClientSize.Height - box.Height - 2, box.Y))
                Using chip = RoundedBox(box, 7), back As New SolidBrush(If(picked, pickColor, BackColor)), edge As New Pen(colour, If(picked, 1.0F, 1.4F)),
                    textBrush As New SolidBrush(If(picked, Color.White, If(made, doneColor, ink)))
                    g.FillPath(back, chip)
                    g.DrawPath(edge, chip)
                    g.DrawString(text, chipFont, textBrush, box.X + 5, box.Y + 2)
                End Using
                chipBoxes.Add((box, id))
            Next
        End Using

        For index = 0 To samples.Length - 1
            Dim sample = samples(index)
            Dim x = legendPlaces(index).X
            Dim y = ClientSize.Height - 7 - (legendRows - legendPlaces(index).Y) * (Font.Height + 3) + 3
            Using pen As New Pen(sample.Colour, sample.Width)
                If sample.Dashed Then pen.DashPattern = New Single() {5.0F, 4.0F}
                g.DrawLine(pen, x, y + Font.Height / 2.0F, x + 24, y + Font.Height / 2.0F)
            End Using
            TextRenderer.DrawText(g, sample.Text, Font, New Point(x + 28, y), soft)
        Next
    End Sub

    Private Function HitBend(location As Point) As Integer
        For index = chipBoxes.Count - 1 To 0 Step -1
            If chipBoxes(index).Box.Contains(location.X, location.Y) Then Return chipBoxes(index).Id
        Next
        Dim best = -1, bestDistance = 8.0 * DeviceDpi / 96.0
        For Each line In lineHits
            Dim dx = line.B.X - line.A.X, dy = line.B.Y - line.A.Y
            Dim lengthSquared = dx * dx + dy * dy
            Dim t = If(lengthSquared < 0.0001, 0.0, Math.Max(0.0, Math.Min(1.0, ((location.X - line.A.X) * dx + (location.Y - line.A.Y) * dy) / lengthSquared)))
            Dim px = line.A.X + t * dx - location.X, py = line.A.Y + t * dy - location.Y
            Dim distance = Math.Sqrt(px * px + py * py)
            If distance < bestDistance Then
                bestDistance = distance
                best = line.Id
            End If
        Next
        Return best
    End Function

    Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
        MyBase.OnMouseMove(e)
        Cursor = If(HitBend(e.Location) >= 0, Cursors.Hand, Cursors.Default)
    End Sub

    Protected Overrides Sub OnMouseClick(e As MouseEventArgs)
        MyBase.OnMouseClick(e)
        If e.Button <> MouseButtons.Left Then Return
        Dim id = HitBend(e.Location)
        If id >= 0 Then RaiseEvent BendPicked(id)
    End Sub
End Class

''' <summary>Järjekorra akna pildi koostamine detaili liigi järgi (1.18.0). Lahtilaotus tuleb samast allikast mis Painutuse lahtilaotuse
''' vaade. 3D: profiil painutatakse äärte arvutusest sujuvalt valitud sammuni; joonise laotus volditakse sama voltimisega mis
''' simulatsioonis; STEP-i üldine detail painutatakse mudeli enda pindadega (ForFold, 1.24.0) või, kui seda ei saa, näidatakse
''' valmis mudelit ja sammu näitab lahtilaotus (ForSolid).</summary>
Friend NotInheritable Class BendOrderScenes
    Private Sub New()
    End Sub

    ' Profiili laius pildil kõige rohkem nii mitu korda laotuse pikkusest.
    Private Const ShownWidthRatio As Double = 1.5

    Private Shared Function At(x As Double, y As Double) As PointF
        Return New PointF(CSng(x), CSng(y))
    End Function

    Private Shared Sub AddPattern(scene As BendOrderScene, pattern As DxfSorter.StepImport.FlatPattern, rowForLine As Func(Of DxfSorter.StepImport.FlatBendLine, Integer))
        If pattern Is Nothing Then Return
        For Each contour In pattern.Contours.Concat(pattern.Holes)
            Dim points = contour.ToPoints(0.2).Select(Function(vertex) At(vertex.X, vertex.Y)).ToArray()
            If points.Length >= 3 Then scene.Outlines.Add(points)
        Next
        For Each bendLine In pattern.BendLines
            Dim id = rowForLine(bendLine)
            If id >= 0 Then scene.Lines.Add((id, At(bendLine.X1, bendLine.Y1), At(bendLine.X2, bendLine.Y2)))
        Next
    End Sub

    ' Joonise kontuur murdjoonena: lõigud on järjest, kaar jagatakse umbes 6° sammudeks.
    Private Shared Function SegmentsToPoints(segments As IEnumerable(Of DrawSegment)) As PointF()
        Dim points As New List(Of PointF)
        For Each segment In segments
            If Not segment.IsArc Then
                points.Add(At(segment.X1, segment.Y1))
                points.Add(At(segment.X2, segment.Y2))
                Continue For
            End If
            Dim sweep = segment.A1 - segment.A0
            If sweep <= 0 Then sweep += 2 * Math.PI
            Dim parts = Math.Max(2, CInt(Math.Ceiling(sweep / (Math.PI / 30))))
            Dim arc = Enumerable.Range(0, parts + 1).Select(Function(k) At(segment.CX + segment.R * Math.Cos(segment.A0 + sweep * k / parts),
                                                                         segment.CY + segment.R * Math.Sin(segment.A0 + sweep * k / parts))).ToList()
            ' Kaar on kirjas vastupäeva; kontuuris võib see olla läbitud ka teistpidi: liitu eelmise punkti järgi.
            If points.Count > 0 Then
                Dim last = points(points.Count - 1)
                Dim toStart = (arc(0).X - last.X) * (arc(0).X - last.X) + (arc(0).Y - last.Y) * (arc(0).Y - last.Y)
                Dim toEnd = (arc(parts).X - last.X) * (arc(parts).X - last.X) + (arc(parts).Y - last.Y) * (arc(parts).Y - last.Y)
                If toEnd < toStart Then arc.Reverse()
            End If
            points.AddRange(arc)
        Next
        Return points.ToArray()
    End Function

    Private Shared Sub SetRadius(scene As BendOrderScene)
        Dim all = scene.Outlines.SelectMany(Function(outline) outline).ToList()
        If scene.ViewRadius > 0 OrElse all.Count = 0 Then Return
        Dim spanX = all.Max(Function(p) p.X) - all.Min(Function(p) p.X), spanY = all.Max(Function(p) p.Y) - all.Min(Function(p) p.Y)
        scene.ViewRadius = Math.Sqrt(spanX * spanX + spanY * spanY) / 2
    End Sub

    ''' <summary>Profiil (äärte tabel, STEP-profiil): 3D painutatakse sujuvalt valitud sammuni, võrk kannab painde numbrit.
    ''' pattern: STEP-i tegelik laotus, kui on (iga paine peab seal leiduma); muidu äärte järgi arvutatud riba.</summary>
    Public Shared Function ForProfile(part As FlatResult, width As Double, pattern As DxfSorter.StepImport.FlatPattern,
                                      rowForLine As Func(Of DxfSorter.StepImport.FlatBendLine, Integer)) As BendOrderScene
        Dim scene As New BendOrderScene
        If pattern IsNot Nothing AndAlso rowForLine IsNot Nothing Then AddPattern(scene, pattern, rowForLine)
        ' Pikk profiil (laius mitu korda suurem kui laotus) oleks pildil peenike riba, kus painded ei eristu: pildil on laius
        ' lühendatud. Pilt näitab järjekorda, mitte mõõte.
        Dim shown = Math.Min(Math.Max(width, 1), ShownWidthRatio * Math.Max(part.FlatLength, 1))
        Dim shortened = shown < width - 0.5
        If scene.Lines.Select(Function(line) line.Id).Distinct().Count() <> part.BendCount Then
            ' Äärte tabelist arvutatud riba: paindejooned on risti ribaga.
            scene.Outlines.Clear()
            scene.Lines.Clear()
            scene.Outlines.Add({At(0, 0), At(part.FlatLength, 0), At(part.FlatLength, shown), At(0, shown)})
            For i = 0 To part.BendCount - 1
                scene.Lines.Add((i, At(part.BendLines(i), 0), At(part.BendLines(i), shown)))
            Next
            If shortened Then scene.FlatNote = "laius lühendatud"
        End If
        ' Detail lebab pildil oma pikimal äärel (nagu pingi laual), mitte ei pöördu esimese painde järgi.
        Dim base = Array.IndexOf(part.OuterSegments, part.OuterSegments.Max())
        scene.Stage = Function(order, position, fraction) BendGeometry.BuildMesh(BendGeometry.LevelProfileOn(
            BendGeometry.BuildProfile(part, BendOrdering.StageAngles(part.Angles, order, position, fraction)), base), shown)
        scene.MeshHasBendIds = True
        scene.Animated = True
        scene.ViewRadius = Math.Sqrt(part.FlatLength * part.FlatLength + shown * shown + part.Thickness * part.Thickness) / 2
        If shortened Then scene.StageNote = "Detail pärast seda sammu: varasemad painded on tehtud, hilisemad veel sirged. Detaili laius on pildil lühendatud."
        Return scene
    End Function

    ''' <summary>Joonise laotuse painded, mida saab 3D-s voltida, on samad read mis järjekorra aknas (rea Id = märke number).</summary>
    Public Shared Function MarksMatch(marks As IList(Of DrawingBendMark), ids As IEnumerable(Of Integer)) As Boolean
        If marks Is Nothing Then Return False
        Dim valid = Enumerable.Range(0, marks.Count).Where(Function(i) Not Double.IsNaN(marks(i).Angle) AndAlso marks(i).Angle > 0).ToList()
        Return valid.Count > 0 AndAlso valid.SequenceEqual(ids.OrderBy(Function(id) id))
    End Function

    ''' <summary>Pinnalaotuse joonis: kontuur ja paindejooned joonisest; 3D-s on tehtud painded lõppnurgaga ja tegemata painded sirged
    ''' (sama voltimine mis simulatsioonis, kokkupõrkeid ei kontrollita).</summary>
    Public Shared Function ForDrawing(contour As IEnumerable(Of DrawSegment), holes As IEnumerable(Of FlatBlank.Hole), cutouts As IEnumerable(Of List(Of DrawSegment)),
                                      marks As IList(Of DrawingBendMark), thickness As Double, ids As IEnumerable(Of Integer)) As BendOrderScene
        Dim scene As New BendOrderScene
        scene.Outlines.Add(SegmentsToPoints(contour))
        If cutouts IsNot Nothing Then
            For Each cutout In cutouts
                scene.Outlines.Add(SegmentsToPoints(cutout))
            Next
        End If
        For Each id In ids
            scene.Lines.Add((id, At(marks(id).X1, marks(id).Y1), At(marks(id).X2, marks(id).Y2)))
        Next
        Dim cache As New Dictionary(Of String, List(Of MeshQuad))
        scene.Stage = Function(order, position, fraction)
                          Dim made = order.Take(If(position < 0, order.Length, position + 1)).OrderBy(Function(id) id).ToList()
                          Dim key = String.Join(",", made)
                          Dim quads As List(Of MeshQuad) = Nothing
                          If cache.TryGetValue(key, quads) Then Return quads
                          quads = BentMeshPreview.Quads(BentModelBuilder.Build(contour, holes, made.Select(Function(id) marks(id)).ToList(), thickness, cutouts))
                          If cache.Count >= 128 Then cache.Clear()
                          cache(key) = quads
                          Return quads
                      End Function
        scene.StageNote = "Detail pärast seda sammu (kokkupõrkeid tööriistade ja pingiga siin ei kontrollita)."
        SetRadius(scene)
        Return scene
    End Function

    ''' <summary>STEP-i üldine detail: lahtilaotus paindejoontega ja valmis mudel (sammhaaval 3D-d ei ole).</summary>
    Public Shared Function ForSolid(pattern As DxfSorter.StepImport.FlatPattern, rowForLine As Func(Of DxfSorter.StepImport.FlatBendLine, Integer),
                                    solid As List(Of MeshQuad)) As BendOrderScene
        Dim scene As New BendOrderScene
        AddPattern(scene, pattern, rowForLine)
        If solid IsNot Nothing AndAlso solid.Count > 0 Then
            scene.Stage = Function(order, position, fraction) solid
            scene.StageNote = "3D-s on valmis detail. Valitud paine ja sammude numbrid on lahtilaotusel."
        End If
        Return If(scene.Lines.Count = 0 AndAlso scene.Stage Is Nothing, Nothing, scene)
    End Function

    ''' <summary>STEP-i üldine detail, mida saab sammhaaval painutada (1.24.0, <see cref="DxfSorter.StepImport.SolidFold"/>): lahtilaotus
    ''' paindejoontega ja mudel valitud sammuni – varasemad painded tehtud, valitud paine painutatakse pildil, hilisemad veel sirged.
    ''' bendOfRow: rea number → mudeli painde number. Kokkupõrkeid ei kontrollita.</summary>
    Public Shared Function ForFold(pattern As DxfSorter.StepImport.FlatPattern, rowForLine As Func(Of DxfSorter.StepImport.FlatBendLine, Integer),
                                   fold As DxfSorter.StepImport.SolidFold, bendOfRow As IList(Of Integer)) As BendOrderScene
        Dim scene As New BendOrderScene
        AddPattern(scene, pattern, rowForLine)
        Dim rowOfBend As New Dictionary(Of Integer, Integer)
        For rowIndex = 0 To bendOfRow.Count - 1
            rowOfBend(bendOfRow(rowIndex)) = rowIndex
        Next
        Dim tagOf = Function(bendIndex As Integer)
                        Dim found As Integer
                        Return If(rowOfBend.TryGetValue(bendIndex, found), found, -1)
                    End Function
        scene.Stage = Function(order, position, fraction)
                          Dim bends = order.Select(Function(id) If(id >= 0 AndAlso id < bendOfRow.Count, bendOfRow(id), -1)).ToList()
                          Return fold.Frame(fold.StageFractions(bends, position, fraction), tagOf)
                      End Function
        scene.MeshHasBendIds = True
        scene.Animated = True
        scene.StageNote = "Detail pärast seda sammu: varasemad painded on tehtud, hilisemad veel sirged. Kokkupõrkeid tööriistade ja pingiga siin ei kontrollita."
        SetRadius(scene)
        Return scene
    End Function
End Class
