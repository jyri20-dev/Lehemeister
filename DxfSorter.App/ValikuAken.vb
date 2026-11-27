Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Globalization
Imports System.IO
Imports System.Threading.Tasks
Imports System.Windows.Forms

' Segaste detailide kontuuri valik (JC): kogu joonis õhukese halli joonega, praeguse detaili silt punase märgi ja nimega, hiire all olev suletud
' kontuur esile tõstetud. Klõps kontuuri sees valib selle, Kinnita salvestab valiku (Drawing.ChooseContourAt). Ratas = suum, lohistamine = nihutamine.
Public Class ValikuAken
    Inherits Form
    Private ReadOnly sheet As DxfSorter.Drawing
    Private ReadOnly items As List(Of DxfSorter.Part)
    Private ReadOnly changed As Action(Of DxfSorter.Part)
    Private ReadOnly view As New DrawingCanvas
    Private ReadOnly partLine As New Label With {.AutoSize = True, .Font = New Font(SystemFonts.DefaultFont, FontStyle.Bold), .Dock = DockStyle.Fill}
    Private ReadOnly statusLine As New Label With {.AutoSize = True, .Dock = DockStyle.Fill}
    Private ReadOnly hintLine As New Label With {.AutoSize = True, .Dock = DockStyle.Fill, .ForeColor = Color.FromArgb(0, 70, 160)}
    Private ReadOnly previousButton As New Button With {.Text = "Eelmine", .AutoSize = True}
    Private ReadOnly nextButton As New Button With {.Text = "Järgmine", .AutoSize = True}
    Private ReadOnly fitButton As New Button With {.Text = "Sobita", .AutoSize = True}
    Private ReadOnly labelButton As New Button With {.Text = "Silt", .AutoSize = True}
    Private ReadOnly skipButton As New Button With {.Text = "Jäta vahele", .AutoSize = True}
    Private ReadOnly confirmButton As New Button With {.Text = "Kinnita", .AutoSize = True}
    Private ReadOnly closeButton As New Button With {.Text = "Sulge", .AutoSize = True, .DialogResult = DialogResult.Cancel}
    Private ReadOnly pending As New Dictionary(Of DxfSorter.Part, (X As Double, Y As Double))
    Private ReadOnly chosen As New Dictionary(Of DxfSorter.Part, IReadOnlyList(Of DxfSorter.DrawingShape))
    Private ReadOnly skipped As New HashSet(Of DxfSorter.Part)
    Private ReadOnly none As IReadOnlyList(Of DxfSorter.DrawingShape) = New List(Of DxfSorter.DrawingShape)
    Private index As Integer

    Public Sub New(sheet As DxfSorter.Drawing, items As List(Of DxfSorter.Part), startIndex As Integer, changed As Action(Of DxfSorter.Part))
        AppTheme.Initialize(Me)
        Me.sheet = sheet : Me.items = items : Me.changed = changed
        index = Math.Max(0, Math.Min(startIndex, items.Count - 1))
        Text = "Vali detaili kontuur" : Size = New Size(1000, 720) : MinimumSize = New Size(700, 500) : StartPosition = FormStartPosition.CenterParent
        KeyPreview = True
        Dim layout As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 5, .Padding = New Padding(8)}
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        Dim buttonRow As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 3, .RowCount = 1, .AutoSize = True}
        buttonRow.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        buttonRow.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        buttonRow.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        Dim leftPanel As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False, .Dock = DockStyle.Fill}
        leftPanel.Controls.AddRange({previousButton, nextButton, fitButton, labelButton})
        Dim rightPanel As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False, .Dock = DockStyle.Fill}
        rightPanel.Controls.AddRange({skipButton, confirmButton, closeButton})
        buttonRow.Controls.Add(leftPanel, 0, 0) : buttonRow.Controls.Add(rightPanel, 2, 0)
        layout.Controls.Add(partLine, 0, 0) : layout.Controls.Add(statusLine, 0, 1) : layout.Controls.Add(hintLine, 0, 2)
        view.Dock = DockStyle.Fill : view.Margin = New Padding(0, 6, 0, 6)
        layout.Controls.Add(view, 0, 3) : layout.Controls.Add(buttonRow, 0, 4)
        ' Pikad tekstid murduvad akna laiuse järgi, mitte ei laienda akent.
        AddHandler layout.SizeChanged, Sub()
                                           For Each line In New Label() {partLine, statusLine, hintLine}
                                               line.MaximumSize = New Size(Math.Max(100, layout.ClientSize.Width - layout.Padding.Horizontal), 0)
                                           Next
                                       End Sub
        Controls.Add(layout)
        confirmButton.Tag = "primary"
        ' Korrastaja ühine kujundus (AppTheme); joonistuspind jääb valgeks ja vihje siniseks nagu kontuuride parandajas.
        AppTheme.Apply(Me) : view.BackColor = Color.White : hintLine.ForeColor = Color.FromArgb(0, 70, 160)
        AcceptButton = confirmButton : CancelButton = closeButton
        view.SetShapes(sheet.Shapes())
        AddHandler Shown, Sub()
                              view.FitTo(sheet.Extent)
                              ShowCurrent(True)
                          End Sub
        AddHandler view.PointHovered, Sub(x, y)
                                            view.Hover = sheet.ContourShapesAt(x, y)
                                            view.Invalidate()
                                        End Sub
        AddHandler view.HoverLeft, Sub()
                                         view.Hover = none
                                         view.Invalidate()
                                     End Sub
        AddHandler view.PointClicked, AddressOf PointClicked
        AddHandler previousButton.Click, Sub() Navigate(-1)
        AddHandler nextButton.Click, Sub() Navigate(1)
        AddHandler fitButton.Click, Sub() view.FitTo(sheet.Extent)
        AddHandler labelButton.Click, Sub() FocusLabel()
        AddHandler skipButton.Click, AddressOf Skip
        AddHandler confirmButton.Click, AddressOf Confirm
    End Sub

    Private ReadOnly Property CurrentPart As DxfSorter.Part
        Get
            Return items(index)
        End Get
    End Property

    Private Sub Navigate(stepBy As Integer)
        index = ((index + stepBy) Mod items.Count + items.Count) Mod items.Count
        ShowCurrent(True)
    End Sub

    ' Näitab praegust detaili: silt, olek ja (vajadusel) vaade sildile.
    Private Sub ShowCurrent(focus As Boolean)
        Dim p = CurrentPart
        Dim paksus = If(p.Thickness Is Nothing, "paksus puudub", p.Thickness & " mm")
        partLine.Text = $"Detail {p.Name} ({index + 1}/{items.Count}), kogus {p.Quantity} TK, {paksus}" & If(skipped.Contains(p), " (jäetakse vahele)", "")
        statusLine.Text = "Olek: " & p.Status
        If p.Note IsNot Nothing Then hintLine.Text = "Märkus: " & p.Note Else hintLine.Text = "Klõpsa detaili sisse (kontuuri materjalile), seejärel Kinnita. Ratas = suum, lohistamine = nihutamine."
        view.Marker = (p.Name, p.LabelX, p.LabelY)
        view.Others = items.Where(Function(q) q IsNot p).Select(Function(q) (q.Name, q.LabelX, q.LabelY)).ToList()
        view.Selected = If(pending.ContainsKey(p), sheet.ContourShapesAt(pending(p).X, pending(p).Y), If(p.IsReady, sheet.PartShapes(p), none))
        view.Assigned = chosen.Where(Function(e) e.Key IsNot p).SelectMany(Function(e) e.Value).ToList()
        If focus Then FocusLabel()
        view.Invalidate()
    End Sub

    ' Vaade sildi ümber: väikseim suletud kontuur sildi punktis kolmekordselt, muidu kümnendik joonise mõõtmetest.
    Private Sub FocusLabel()
        Dim p = CurrentPart
        If Not Double.IsFinite(p.LabelX) OrElse Not Double.IsFinite(p.LabelY) Then
            ' Sildita detail (1.6.0): vaade detaili enda kontuurile.
            Dim own = view.BoundsOf(sheet.PartShapes(p))
            If own IsNot Nothing Then
                Dim ow = own.Value.MaxX - own.Value.MinX, oh = own.Value.MaxY - own.Value.MinY, om = Math.Max(Math.Max(ow, oh), 1.0) / 2
                view.FitTo((own.Value.MinX - om, own.Value.MinY - om, own.Value.MaxX + om, own.Value.MaxY + om))
            End If
            Return
        End If
        Dim hit = sheet.ContourShapesAt(p.LabelX, p.LabelY)
        Dim box = view.BoundsOf(hit)
        If box Is Nothing Then
            Dim e = sheet.Extent, half = Math.Max(e.MaxX - e.MinX, e.MaxY - e.MinY) / 20
            If Not (half > 0) Then half = 10
            view.FitTo((p.LabelX - half, p.LabelY - half, p.LabelX + half, p.LabelY + half))
        Else
            Dim w = box.Value.MaxX - box.Value.MinX, h = box.Value.MaxY - box.Value.MinY, m = Math.Max(Math.Max(w, h), 1.0)
            view.FitTo((box.Value.MinX - m, box.Value.MinY - m, box.Value.MaxX + m, box.Value.MaxY + m))
        End If
    End Sub

    Private Sub PointClicked(x As Double, y As Double)
        Dim hit = sheet.ContourShapesAt(x, y)
        If hit.Count = 0 Then
            pending.Remove(CurrentPart)
            view.Selected = If(CurrentPart.IsReady, sheet.PartShapes(CurrentPart), none)
            hintLine.Text = "Selles punktis ei ole suletud kontuuri. Klõpsa detaili sisse."
        Else
            pending(CurrentPart) = (x, y)
            view.Selected = hit
            hintLine.Text = $"Valitud kontuur: {hit.Count} objekti (koos aukudega). Vajuta Kinnita või klõpsa mujale."
        End If
        view.Invalidate()
    End Sub

    Private Sub Confirm(sender As Object, e As EventArgs)
        Dim p = CurrentPart
        If Not pending.ContainsKey(p) Then
            If p.IsReady Then NextOpen() Else hintLine.Text = "Klõpsa kõigepealt detaili kontuurile."
            Return
        End If
        Dim picked = pending(p)
        Dim result = sheet.ChooseContourAt(p, picked.X, picked.Y)
        If Not result.Success Then
            pending.Remove(p)
            view.Selected = If(p.IsReady, sheet.PartShapes(p), none)
            hintLine.Text = "Valik ei õnnestunud: " & result.Message
            view.Invalidate()
            Return
        End If
        pending.Remove(p) : skipped.Remove(p)
        chosen(p) = sheet.PartShapes(p)
        changed?.Invoke(p)
        NextOpen()
    End Sub

    Private Sub Skip(sender As Object, e As EventArgs)
        skipped.Add(CurrentPart) : pending.Remove(CurrentPart)
        NextOpen()
    End Sub

    ' Järgmine detail, mis ootab valikut; kui ootavaid ei ole, aken sulgub.
    Private Sub NextOpen()
        For stepBy = 1 To items.Count
            Dim i = (index + stepBy) Mod items.Count
            Dim q = items(i)
            If q.NeedsContourChoice AndAlso Not skipped.Contains(q) AndAlso Not q.IsReady Then
                index = i : ShowCurrent(True) : Return
            End If
        Next
        DialogResult = DialogResult.OK
        Close()
    End Sub

    ' Akna test CI-s (--smoke-test, MainForm.RunSmokeTestAsync): silt nelinurkses augus annab segase detaili, aken avaneb,
    ' klõps plaadi materjalile ja Kinnita valivad plaadi koos auguga ning detail salvestub. Kohalikult seda ei käivitata (avab akna).
    ' Failid on oma ajutises kaustas (mitte smoke-testi väljundkaustas, mille DXF-failid CI kokku loeb) ja kustutatakse lõpus.
    Friend Shared Async Function RunSmokeTestAsync(owner As Form) As Task
        Dim folder = Path.Combine(Path.GetTempPath(), "DxfSorter-valikuaken-" & Guid.NewGuid().ToString("N"))
        Try
            Await RunChoiceSmokeAsync(owner, folder)
        Finally
            If Directory.Exists(folder) Then Directory.Delete(folder, True)
        End Try
    End Function

    Private Shared Async Function RunChoiceSmokeAsync(owner As Form, folder As String) As Task
        Dim n = Function(value As Double) value.ToString(CultureInfo.InvariantCulture)
        Dim pairs As New List(Of String) From {"0", "SECTION", "2", "ENTITIES"}
        For Each r In {(0.0, 0.0, 100.0, 60.0), (30.0, 20.0, 70.0, 40.0)}
            Dim c = {(r.Item1, r.Item2), (r.Item3, r.Item2), (r.Item3, r.Item4), (r.Item1, r.Item4)}
            For k = 0 To 3
                pairs.AddRange({"0", "LINE", "8", "0", "10", n(c(k).Item1), "20", n(c(k).Item2), "11", n(c((k + 1) Mod 4).Item1), "21", n(c((k + 1) Mod 4).Item2)})
            Next
        Next
        pairs.AddRange({"0", "MTEXT", "8", "0", "10", "50", "20", "30", "1", "QUANTITY=1\PPART_NAME=Plate\PTHICKNESS=5", "0", "ENDSEC", "0", "EOF"})
        Directory.CreateDirectory(folder)
        Dim input = Path.Combine(folder, "valikuaken.dxf")
        File.WriteAllText(input, String.Join(vbLf, pairs) & vbLf)
        Dim sheet = Await Task.Run(Function() New DxfSorter.Drawing(input))
        If Not sheet.SupportsContourChoice OrElse sheet.ChoiceParts.Count <> 1 Then Throw New Exception("Valikuakna näidis peab andma ühe segase detaili.")
        Dim part = sheet.ChoiceParts(0)
        Dim refreshed = 0
        Using window As New ValikuAken(sheet, sheet.ChoiceParts.ToList(), 0, Sub(p) refreshed += 1)
            Dim shown As New TaskCompletionSource(Of Boolean)
            AddHandler window.Shown, Sub() shown.TrySetResult(True)
            window.Show(owner)
            Await shown.Task
            AppTheme.CheckButtonLayout(window)
            window.PointClicked(10, 10)
            window.Confirm(window.confirmButton, EventArgs.Empty)
        End Using
        If Not part.IsReady OrElse Not part.ContourChosenManually OrElse part.EntityCount <> 8 OrElse refreshed <> 1 Then Throw New Exception("Valikuaken: klõps plaadile ja Kinnita peavad valima plaadi koos auguga (8 objekti), sai " & part.Status & "/" & part.EntityCount.ToString(CultureInfo.InvariantCulture))
        Dim files = Await Task.Run(Function() sheet.Export(Path.Combine(folder, "valikuaken-valjund"), ""))
        If files.Count <> 1 Then Throw New Exception("Käsitsi valitud detail peab salvestuma.")
    End Function

    ' Joonistuspind: kogu joonis, esiletõstetud kontuurid ja detaili silt. Vaate seisu (keskpunkt; mõõtkava) annab Text (UiDriveri klõpsukoordinaatide jaoks).
    Private NotInheritable Class DrawingCanvas
        Inherits Control
        Private Class Box
            Public Shape As DxfSorter.DrawingShape
            Public MinX, MinY, MaxX, MaxY As Double
        End Class
        Private items As New List(Of Box)
        Private centerX As Double, centerY As Double, zoom As Double = 1
        Private ReadOnly grey As New Pen(Color.FromArgb(150, 150, 150), 1)
        Private ReadOnly orange As New Pen(Color.FromArgb(235, 130, 0), 2.5F)
        Private ReadOnly blue As New Pen(Color.FromArgb(0, 90, 220), 3)
        Private ReadOnly paleBlue As New Pen(Color.FromArgb(140, 180, 245), 2.5F)
        Private ReadOnly red As New Pen(Color.Red, 2)
        Private ReadOnly bold As New Font(SystemFonts.DefaultFont, FontStyle.Bold)
        Private ReadOnly small As New Font(SystemFonts.DefaultFont.FontFamily, 8)
        Private dragging As Boolean, pressed As Boolean, pressAt As Point, lastAt As Point, pressedButton As MouseButtons
        Public Property Hover As IReadOnlyList(Of DxfSorter.DrawingShape) = New List(Of DxfSorter.DrawingShape)
        Public Property Selected As IReadOnlyList(Of DxfSorter.DrawingShape) = New List(Of DxfSorter.DrawingShape)
        Public Property Assigned As IReadOnlyList(Of DxfSorter.DrawingShape) = New List(Of DxfSorter.DrawingShape)
        Public Property Marker As (Name As String, X As Double, Y As Double)
        Public Property Others As List(Of (Name As String, X As Double, Y As Double)) = New List(Of (Name As String, X As Double, Y As Double))
        Public Event PointClicked(x As Double, y As Double)
        Public Event PointHovered(x As Double, y As Double)
        Public Event HoverLeft()

        Public Sub New()
            SetStyle(ControlStyles.OptimizedDoubleBuffer Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.UserPaint Or ControlStyles.Selectable, True)
            BackColor = Color.White : TabStop = True
        End Sub

        Public Sub SetShapes(shapes As IReadOnlyList(Of DxfSorter.DrawingShape))
            items = shapes.Select(Function(s) New Box With {.Shape = s}).ToList()
            For Each k In items
                Dim b = BoundsOf(New List(Of DxfSorter.DrawingShape) From {k.Shape})
                If b.HasValue Then
                    k.MinX = b.Value.MinX : k.MinY = b.Value.MinY : k.MaxX = b.Value.MaxX : k.MaxY = b.Value.MaxY
                Else
                    k.MinX = Double.NegativeInfinity : k.MinY = Double.NegativeInfinity : k.MaxX = Double.PositiveInfinity : k.MaxY = Double.PositiveInfinity
                End If
            Next
        End Sub

        Public Function BoundsOf(shapes As IReadOnlyList(Of DxfSorter.DrawingShape)) As (MinX As Double, MinY As Double, MaxX As Double, MaxY As Double)?
            Dim x0 = Double.PositiveInfinity, y0 = Double.PositiveInfinity, x1 = Double.NegativeInfinity, y1 = Double.NegativeInfinity
            Dim add = Sub(x As Double, y As Double)
                          If Not Double.IsFinite(x) OrElse Not Double.IsFinite(y) Then Return
                          x0 = Math.Min(x0, x) : y0 = Math.Min(y0, y) : x1 = Math.Max(x1, x) : y1 = Math.Max(y1, y)
                      End Sub
            For Each s In shapes
                Select Case s.Kind
                    Case DxfSorter.ShapeKind.Line
                        add(s.X1, s.Y1) : add(s.X2, s.Y2)
                    Case DxfSorter.ShapeKind.Arc, DxfSorter.ShapeKind.Circle
                        add(s.CenterX - s.Radius, s.CenterY - s.Radius) : add(s.CenterX + s.Radius, s.CenterY + s.Radius)
                    Case Else
                        For Each v In s.Vertices : add(v.X, v.Y) : Next
                End Select
            Next
            If x0 > x1 OrElse y0 > y1 Then Return Nothing
            Return (x0, y0, x1, y1)
        End Function

        Public Sub FitTo(e As (MinX As Double, MinY As Double, MaxX As Double, MaxY As Double))
            Dim w = Math.Max(e.MaxX - e.MinX, 0.000001), h = Math.Max(e.MaxY - e.MinY, 0.000001)
            zoom = Math.Min(Math.Max(Width, 50) / (w * 1.1), Math.Max(Height, 50) / (h * 1.1))
            If Not (zoom > 0) OrElse Not Double.IsFinite(zoom) Then zoom = 1
            centerX = (e.MinX + e.MaxX) / 2 : centerY = (e.MinY + e.MaxY) / 2
            ViewChanged()
        End Sub

        Private Sub ViewChanged()
            Text = String.Join(";", {centerX, centerY, zoom}.Select(Function(v) v.ToString("R", CultureInfo.InvariantCulture))) & ";" & Width.ToString(CultureInfo.InvariantCulture) & ";" & Height.ToString(CultureInfo.InvariantCulture)
            Invalidate()
        End Sub

        Private Function ToScreen(x As Double, y As Double) As PointF
            Return New PointF(CSng(Width / 2 + (x - centerX) * zoom), CSng(Height / 2 - (y - centerY) * zoom))
        End Function

        Private Function ToWorld(p As Point) As (X As Double, Y As Double)
            Return (centerX + (p.X - Width / 2) / zoom, centerY - (p.Y - Height / 2) / zoom)
        End Function

        Protected Overrides Sub OnResize(e As EventArgs)
            MyBase.OnResize(e)
            ViewChanged()
        End Sub

        Protected Overrides Sub OnMouseEnter(e As EventArgs)
            MyBase.OnMouseEnter(e)
            Me.Select()
        End Sub

        Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
            MyBase.OnMouseDown(e)
            Me.Select()
            pressed = True : dragging = False : pressAt = e.Location : lastAt = e.Location : pressedButton = e.Button
        End Sub

        Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
            MyBase.OnMouseMove(e)
            If pressed Then
                If Not dragging AndAlso Math.Abs(e.X - pressAt.X) + Math.Abs(e.Y - pressAt.Y) > 4 Then dragging = True
                If dragging Then
                    centerX -= (e.X - lastAt.X) / zoom : centerY += (e.Y - lastAt.Y) / zoom
                    lastAt = e.Location
                    ViewChanged()
                End If
            Else
                Dim w = ToWorld(e.Location)
                RaiseEvent PointHovered(w.X, w.Y)
            End If
        End Sub

        Protected Overrides Sub OnMouseUp(e As MouseEventArgs)
            MyBase.OnMouseUp(e)
            If pressed AndAlso Not dragging AndAlso pressedButton = MouseButtons.Left Then
                Dim w = ToWorld(e.Location)
                RaiseEvent PointClicked(w.X, w.Y)
            End If
            pressed = False : dragging = False
        End Sub

        Protected Overrides Sub OnMouseLeave(e As EventArgs)
            MyBase.OnMouseLeave(e)
            RaiseEvent HoverLeft()
        End Sub

        Protected Overrides Sub OnMouseWheel(e As MouseEventArgs)
            MyBase.OnMouseWheel(e)
            Dim enne = ToWorld(e.Location)
            zoom = Math.Max(0.000001, Math.Min(1.0E+9, zoom * Math.Pow(1.25, e.Delta / 120.0)))
            ' Kursori all olev joonise punkt jääb paigale.
            centerX = enne.X - (e.X - Width / 2) / zoom : centerY = enne.Y + (e.Y - Height / 2) / zoom
            ViewChanged()
        End Sub

        Protected Overrides Sub OnPaint(e As PaintEventArgs)
            Dim g = e.Graphics
            g.Clear(Color.White)
            g.SmoothingMode = If(items.Count > 20000, SmoothingMode.HighSpeed, SmoothingMode.AntiAlias)
            Dim a = ToWorld(New Point(0, Height)), b = ToWorld(New Point(Width, 0))
            For Each k In items
                If k.MaxX < a.X OrElse k.MinX > b.X OrElse k.MaxY < a.Y OrElse k.MinY > b.Y Then Continue For
                Draw(g, k.Shape, grey)
            Next
            For Each s In Assigned : Draw(g, s, paleBlue) : Next
            For Each s In Hover : Draw(g, s, orange) : Next
            For Each s In Selected : Draw(g, s, blue) : Next
            For Each o In Others
                If Not Double.IsFinite(o.X) OrElse Not Double.IsFinite(o.Y) Then Continue For
                Dim p = ToScreen(o.X, o.Y)
                Using pen As New Pen(Color.FromArgb(200, 110, 0), 1.5F)
                    g.DrawLine(pen, p.X - 4, p.Y, p.X + 4, p.Y) : g.DrawLine(pen, p.X, p.Y - 4, p.X, p.Y + 4)
                End Using
                g.DrawString(o.Name, small, Brushes.DarkOrange, p.X + 5, p.Y + 2)
            Next
            If Marker.Name IsNot Nothing AndAlso Double.IsFinite(Marker.X) AndAlso Double.IsFinite(Marker.Y) Then
                Dim p = ToScreen(Marker.X, Marker.Y)
                g.DrawEllipse(red, p.X - 7, p.Y - 7, 14, 14)
                g.DrawLine(red, p.X - 11, p.Y, p.X + 11, p.Y) : g.DrawLine(red, p.X, p.Y - 11, p.X, p.Y + 11)
                Dim size = g.MeasureString(Marker.Name, bold)
                g.FillRectangle(Brushes.White, p.X + 9, p.Y - 22, size.Width, size.Height)
                g.DrawString(Marker.Name, bold, Brushes.Red, p.X + 9, p.Y - 22)
            End If
        End Sub

        Private Sub Draw(g As Graphics, s As DxfSorter.DrawingShape, pen As Pen)
            Try
                Select Case s.Kind
                    Case DxfSorter.ShapeKind.Line
                        g.DrawLine(pen, ToScreen(s.X1, s.Y1), ToScreen(s.X2, s.Y2))
                    Case DxfSorter.ShapeKind.Circle
                        DrawArcShape(g, pen, s, 0, 360)
                    Case DxfSorter.ShapeKind.Arc
                        Dim sweep = ((s.EndAngle - s.StartAngle) Mod 360 + 360) Mod 360
                        DrawArcShape(g, pen, s, s.StartAngle, If(sweep = 0, 360, sweep))
                    Case Else
                        Dim points = s.Vertices.Select(Function(v) ToScreen(v.X, v.Y)).ToArray()
                        If points.Length > 2 AndAlso s.Closed Then
                            g.DrawPolygon(pen, points)
                        ElseIf points.Length > 1 Then
                            g.DrawLines(pen, points)
                        End If
                End Select
            Catch ex As Exception When TypeOf ex Is ArgumentException OrElse TypeOf ex Is OverflowException OrElse TypeOf ex Is OutOfMemoryException
                ' GDI+ ei joonista äärmiselt suuri või vigaseid koordinaate: objekt jäetakse kuvamata.
            End Try
        End Sub

        ' Väikesed kaared GDI+ kaarena, väga suured (ekraanil üle 4000 px raadiusega) lõikudena, et GDI+ ei ebaõnnestuks.
        Private Sub DrawArcShape(g As Graphics, pen As Pen, s As DxfSorter.DrawingShape, startDegrees As Double, sweepDegrees As Double)
            Dim r = s.Radius * zoom
            If Not (r >= 0.5) Then
                Dim c = ToScreen(s.CenterX, s.CenterY)
                g.DrawLine(pen, c.X, c.Y, c.X + 0.5F, c.Y + 0.5F)
            ElseIf r > 4000 Then
                Dim steps = 180
                Dim points(steps) As PointF
                For i = 0 To steps
                    Dim angle = (startDegrees + sweepDegrees * i / steps) * Math.PI / 180
                    points(i) = ToScreen(s.CenterX + s.Radius * Math.Cos(angle), s.CenterY + s.Radius * Math.Sin(angle))
                Next
                g.DrawLines(pen, points)
            ElseIf sweepDegrees >= 360 Then
                Dim c = ToScreen(s.CenterX, s.CenterY)
                g.DrawEllipse(pen, CSng(c.X - r), CSng(c.Y - r), CSng(2 * r), CSng(2 * r))
            Else
                ' Ekraani Y-telg on ümberpööratud: joonise nurk A on ekraanil -A, vastupäeva kaar muutub päripäeva kaareks lõpunurgast alates.
                Dim c = ToScreen(s.CenterX, s.CenterY)
                g.DrawArc(pen, CSng(c.X - r), CSng(c.Y - r), CSng(2 * r), CSng(2 * r), CSng(-(startDegrees + sweepDegrees)), CSng(sweepDegrees))
            End If
        End Sub

        Protected Overrides Sub Dispose(disposing As Boolean)
            If disposing Then
                For Each d In New IDisposable() {grey, orange, blue, paleBlue, red, bold, small} : d.Dispose() : Next
            End If
            MyBase.Dispose(disposing)
        End Sub
    End Class
End Class
