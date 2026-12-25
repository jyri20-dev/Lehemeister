Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Globalization
Imports System.IO
Imports System.Windows.Forms
Imports DxfSorter.Import

' Pildi (JPG/PNG/BMP) või PDF-i import (1.6.0): seaded vasakul, eelvaade paremal; "Ava eraldajas" kirjutab DXF-i ettevalmistuskausta
' ja peaaken avab selle sildita režiimis. Mõõtkava: pildil kontuuride kogulaius mm (eeltäidetud DPI-st), PDF-il joonise mõõtkava (1:2 → 2).
Friend Class ImportForm
    Inherits Form

    Private ReadOnly sourcePath As String
    Private ReadOnly isPdf As Boolean
    Private ReadOnly forBending As Boolean
    Private image As GrayImage
    Private drawing As VectorDrawing
    Private ReadOnly canvas As New PreviewCanvas With {.Dock = DockStyle.Fill, .BackColor = Color.White}
    Private ReadOnly summary As New Label With {.AutoSize = True, .MaximumSize = New Size(360, 0), .Margin = New Padding(0, 6, 12, 0), .Anchor = AnchorStyles.Left}
    Private ReadOnly modeOutline As New RadioButton With {.Text = "Joonis: jooned on kontuurid", .AutoSize = True, .Checked = True}
    Private ReadOnly modeFilled As New RadioButton With {.Text = "Täidetud kujund: tume ala on materjal", .AutoSize = True}
    Private ReadOnly invert As New CheckBox With {.Text = "Hele on materjal (tume taust)", .AutoSize = True}
    Private ReadOnly autoThreshold As New CheckBox With {.Text = "Lävi automaatselt", .AutoSize = True, .Checked = True}
    Private ReadOnly threshold As New TrackBar With {.Minimum = 0, .Maximum = 255, .Value = 128, .TickFrequency = 32, .Width = 300, .Enabled = False}
    Private ReadOnly smoothing As New NumericUpDown With {.Minimum = 0, .Maximum = 4, .Value = 1, .Width = 70}
    Private ReadOnly simplify As New NumericUpDown With {.Minimum = 0, .Maximum = 10, .DecimalPlaces = 1, .Increment = 0.5D, .Value = 1D, .Width = 70}
    Private ReadOnly minHole As New NumericUpDown With {.Minimum = 0, .Maximum = 1000, .DecimalPlaces = 1, .Value = 1D, .Width = 70}
    Private ReadOnly widthMm As New NumericUpDown With {.Minimum = 1, .Maximum = 100000, .DecimalPlaces = 2, .Value = 100D, .Width = 100}
    Private ReadOnly pdfPage As New NumericUpDown With {.Minimum = 1, .Maximum = 1, .Value = 1, .Width = 70}
    Private ReadOnly pdfScale As New NumericUpDown With {.Minimum = 0.001D, .Maximum = 1000, .DecimalPlaces = 3, .Value = 1D, .Width = 100}
    Private ReadOnly pdfTexts As New CheckBox With {.Text = "Võta tekstid kaasa (kirjanurk, märkused)", .AutoSize = True, .Checked = True}
    Private ReadOnly pdfView As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = 210}
    Private ReadOnly bendLength As New TextBox With {.Width = 100, .AccessibleName = "Painde pikkus millimeetrites"}
    Private ReadOnly previewButton As New Button With {.Text = "Uuenda eelvaade", .AutoSize = True}
    Private ReadOnly okButton As New Button With {.Text = "Ava eraldajas", .AutoSize = True, .Enabled = False}
    Private ReadOnly cancelImport As New Button With {.Text = "Loobu", .AutoSize = True, .DialogResult = DialogResult.Cancel}
    Private ReadOnly refreshTimer As New System.Windows.Forms.Timer With {.Interval = 400}
    Private working As Boolean

    ' Kirjutatud DXF (pärast "Ava eraldajas").
    Public Property ResultPath As String
    Public Property ResultBendDrawing As PdfBendDrawing
    Public Property ResultBendLength As Double

    Private ReadOnly Property BendView As PdfBendView
        Get
            Return CType(pdfView.SelectedIndex, PdfBendView)
        End Get
    End Property

    ' Nutitest (--bend-smoke-test): kõik kolm nuppu peavad olema aknas nähtavad, ka olekuriba kohal ja suurema kirjaga.
    Friend Function ButtonsVisibleProblem() As String
        Dim strip = Controls.OfType(Of StatusStrip)().FirstOrDefault(Function(item) item.Visible)
        Dim limit = ClientSize.Height - If(strip Is Nothing, 0, strip.Height)
        For Each button In New Button() {previewButton, okButton, cancelImport}
            Dim bounds = RectangleToClient(button.RectangleToScreen(button.ClientRectangle))
            If Not button.Visible OrElse bounds.Top < 0 OrElse bounds.Bottom > limit OrElse bounds.Right > ClientSize.Width Then
                Return "nupp '" & button.Text & "' ei ole aknas nähtav"
            End If
        Next
        Return Nothing
    End Function

    Private ReadOnly startPage As Integer

    Public Sub New(file As String, Optional forBending As Boolean = False, Optional scale As Double = 1, Optional firstPage As Integer = 1)
        ' 1.13.80: mõõtkava joonise mõõtudest ette antud (mitte alati 1).
        If scale >= CDbl(pdfScale.Minimum) AndAlso scale <= CDbl(pdfScale.Maximum) Then pdfScale.Value = CDec(Math.Round(scale, 3))
        sourcePath = file
        startPage = firstPage
        isPdf = Path.GetExtension(file).Equals(".pdf", StringComparison.OrdinalIgnoreCase)
        Me.forBending = forBending AndAlso isPdf
        AppTheme.Initialize(Me)
        Text = If(isPdf, "PDF-i import — ", "Pildi import — ") & Path.GetFileName(file)
        Size = New Size(1150, 760)
        MinimumSize = New Size(900, 600)
        StartPosition = FormStartPosition.CenterParent
        Me.CancelButton = cancelImport

        ' Nupud ja kokkuvõte on alumisel ribal väljaspool keritavat seadete veergu: väiksel ekraanil või suurema skaleerimisega
        ' (PDF Painutusse lisab vaate ja pikkuse read) jäid need seadete alla peitu (kasutaja 14.12.2026, 1.12.23).
        Dim layout As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 2, .RowCount = 3, .Padding = New Padding(18)}
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.Absolute, 400))
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        layout.RowStyles.Add(New RowStyle(SizeType.Absolute, 75))
        layout.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        Dim instruction = If(Me.forBending, "Vali PDF-i leht, määra mõõtkava ja märgi eelvaates lohistades vajalik vaade.",
            "Kontrolli eelvaates, et kontuurid on õiged, sea mõõtkava ja ava detailide eraldajas. Kontuur jookseb piki joone välisserva.")
        layout.Controls.Add(AppTheme.Header(If(Me.forBending, "PDF Painutusse", If(isPdf, "PDF → DXF", "Pilt → DXF")), instruction), 0, 0)
        layout.SetColumnSpan(layout.Controls(0), 2)

        Dim settings As New FlowLayoutPanel With {.Dock = DockStyle.Fill, .FlowDirection = FlowDirection.TopDown, .WrapContents = False, .AutoScroll = True}
        If isPdf Then
            settings.Controls.Add(Row("Leht:", pdfPage))
            settings.Controls.Add(Row("Joonise mõõtkava PDF-is (1:2 → 2):", pdfScale))
            If Me.forBending Then
                pdfTexts.Checked = False
                pdfView.Items.AddRange(New Object() {"Tuvasta automaatselt", "Painutatud külgvaade", "Olemasolev laotus"})
                pdfView.SelectedIndex = 0
                settings.Controls.Add(Row("Joonise vaade", pdfView))
                Dim lengthRow = Row("Painde pikkus külgvaate puhul (mm)", bendLength)
                AddHandler pdfView.SelectedIndexChanged, Sub()
                                                            lengthRow.Visible = BendView <> PdfBendView.FlatLayout
                                                            UpdatePreviewSummary()
                                                        End Sub
                settings.Controls.Add(lengthRow)
                Dim clearChoice As New Button With {.Text = "Vali kogu leht", .AutoSize = True}
                AddHandler clearChoice.Click, Sub() canvas.ClearSelection()
                settings.Controls.Add(clearChoice)
                okButton.Text = "Ava Painutuses"
                canvas.AllowSelection = True
                AddHandler canvas.SelectionChanged, Sub() UpdatePreviewSummary()
            Else
                settings.Controls.Add(pdfTexts)
            End If
            settings.Controls.Add(New Label With {.Text = "Skaneeritud PDF (ainult pilt) kasutab alltoodud pildi seadeid:", .AutoSize = True, .Margin = New Padding(0, 12, 0, 0)})
        Else
            settings.Controls.Add(Row("Kontuuride kogulaius (mm):", widthMm))
        End If
        settings.Controls.Add(modeOutline)
        settings.Controls.Add(modeFilled)
        settings.Controls.Add(invert)
        settings.Controls.Add(autoThreshold)
        settings.Controls.Add(Row("Lävi (0–255):", threshold))
        settings.Controls.Add(Row("Silumine (pikslit, sulgeb katkendid):", smoothing))
        settings.Controls.Add(Row("Lihtsustus (pikslit):", simplify))
        settings.Controls.Add(Row("Väikseim auk (mm²):", minHole))
        layout.Controls.Add(settings, 0, 1)
        layout.Controls.Add(canvas, 1, 1)
        Dim actionBar As New TableLayoutPanel With {.Dock = DockStyle.Fill, .AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink,
            .ColumnCount = 2, .RowCount = 1, .Margin = New Padding(0, 10, 0, 0)}
        actionBar.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        actionBar.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        Dim buttons As New FlowLayoutPanel With {.AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .WrapContents = False,
            .Anchor = AnchorStyles.Right Or AnchorStyles.Top, .Margin = Padding.Empty}
        buttons.Controls.Add(previewButton) : buttons.Controls.Add(okButton) : buttons.Controls.Add(cancelImport)
        actionBar.Controls.Add(summary, 0, 0)
        actionBar.Controls.Add(buttons, 1, 0)
        AddHandler actionBar.Resize, Sub() summary.MaximumSize = New Size(Math.Max(200, actionBar.ClientSize.Width - buttons.PreferredSize.Width - 24), 0)
        layout.Controls.Add(actionBar, 0, 2)
        layout.SetColumnSpan(actionBar, 2)
        Controls.Add(layout)
        AppTheme.Apply(Me)
        canvas.BackColor = Color.White

        AddHandler autoThreshold.CheckedChanged, Sub()
                                                     threshold.Enabled = Not autoThreshold.Checked
                                                     Schedule()
                                                 End Sub
        For Each control In New CheckBox() {invert, pdfTexts}
            AddHandler control.CheckedChanged, Sub() Schedule()
        Next
        For Each control In New RadioButton() {modeOutline, modeFilled}
            AddHandler control.CheckedChanged, Sub() Schedule()
        Next
        For Each control In New NumericUpDown() {smoothing, simplify, minHole, widthMm, pdfPage, pdfScale}
            AddHandler control.ValueChanged, Sub() Schedule()
        Next
        AddHandler threshold.ValueChanged, Sub() Schedule()
        AddHandler refreshTimer.Tick, Sub()
                                     refreshTimer.Stop()
                                     RunPreview()
                                 End Sub
        AddHandler previewButton.Click, Sub() RunPreview()
        AddHandler okButton.Click, AddressOf Accept
        AddHandler Shown, Sub() Prepare()
        AddHandler FormClosed, Sub() refreshTimer.Dispose()
    End Sub

    Private Shared Function Row(caption As String, control As Control) As Control
        Dim panel As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False, .Margin = New Padding(0, 4, 0, 0)}
        panel.Controls.Add(New Label With {.Text = caption, .AutoSize = True, .Margin = New Padding(0, 6, 6, 0)})
        panel.Controls.Add(control)
        Return panel
    End Function

    Private Sub Schedule()
        okButton.Enabled = False
        refreshTimer.Stop() : refreshTimer.Start()
    End Sub

    ' Esimene laadimine: pilt mällu (DPI-st laius), PDF-il lehtede arv.
    Private Sub Prepare()
        Try
            If isPdf Then
                pdfPage.Maximum = Math.Max(1, PdfImporter.PageCount(sourcePath))
                If startPage > 1 Then pdfPage.Value = Math.Min(pdfPage.Maximum, startPage)
            Else
                image = ImageImporter.Load(sourcePath)
                Dim perPixel = ImageImporter.MillimetresPerPixelFromDpi(image)
                If perPixel.HasValue Then widthMm.Value = CDec(Math.Clamp(Math.Round(image.Width * perPixel.Value, 2), 1, 100000))
            End If
            RunPreview()
        Catch ex As Exception
            Diagnostics.ShowError(Me, "Faili lugemine ebaõnnestus", ex, sourcePath)
            Close()
        End Try
    End Sub

    Private Function RasterSettings() As RasterOptions
        Return New RasterOptions With {
            .Threshold = If(autoThreshold.Checked, CType(Nothing, Integer?), threshold.Value),
            .DarkIsMaterial = Not invert.Checked,
            .FillOutlines = modeOutline.Checked,
            .MorphologyRadius = CInt(smoothing.Value),
            .SimplifyPixels = CDbl(simplify.Value),
            .MinHoleAreaMm = CDbl(minHole.Value),
            .MillimetresPerPixel = 1.0}
    End Function

    Private Async Sub RunPreview()
        If working Then Schedule() : Return
        refreshTimer.Stop()
        working = True
        previewButton.Enabled = False : okButton.Enabled = False
        UseWaitCursor = True
        Try
            Dim raster = RasterSettings()
            Dim result As VectorDrawing
            If isPdf Then
                Dim options As New PdfImportOptions With {.Page = CInt(pdfPage.Value), .ScaleFactor = CDbl(pdfScale.Value), .IncludeTexts = pdfTexts.Checked,
                    .BendingGeometry = forBending, .Raster = raster}
                result = Await Task.Run(Function() PdfImporter.Import(sourcePath, options))
            Else
                Dim target = CDbl(widthMm.Value)
                result = Await Task.Run(Function()
                                            Dim d = ImageImporter.Import(image, raster)
                                            If d.Bounds().HasValue Then d.ScaleToWidth(target)
                                            Return d
                                        End Function)
            End If
            If IsDisposed OrElse Disposing Then Return
            result.MoveToOrigin()
            drawing = result
            canvas.Display(result)
        Catch ex As Exception
            drawing = Nothing
            If Not IsDisposed Then
                canvas.Display(Nothing)
                summary.Text = "Viga: " & ex.Message
            End If
            Diagnostics.Record("Pildi/PDF-i import", ex, sourcePath)
        Finally
            working = False
            If Not IsDisposed Then
                UseWaitCursor = False
                previewButton.Enabled = True
                UpdatePreviewSummary()
            End If
        End Try
    End Sub

    Private Sub UpdatePreviewSummary()
        If drawing Is Nothing Then Return
        Dim selected = If(forBending, canvas.SelectedDrawing(), drawing)
        If selected Is Nothing Then Return
        Dim bounds = selected.Bounds(includeHidden:=Not forBending)
        summary.Text = selected.Summary() & If(bounds.HasValue, String.Format(CultureInfo.CurrentCulture, " · {0:0.##} × {1:0.##} mm",
            bounds.Value.MaxX - bounds.Value.MinX, bounds.Value.MaxY - bounds.Value.MinY), "") &
            If(drawing.Notes.Count > 0, Environment.NewLine & String.Join(Environment.NewLine, drawing.Notes), "")
        okButton.Enabled = Not working AndAlso Not refreshTimer.Enabled AndAlso If(forBending, bounds.HasValue, selected.ClosedCount > 0)
        If Not forBending AndAlso selected.ClosedCount = 0 Then summary.Text &= Environment.NewLine & "Suletud kontuure ei leitud: muuda läve, režiimi või silumist."
    End Sub

    Private Sub Accept(sender As Object, e As EventArgs)
        If working OrElse refreshTimer.Enabled Then Return
        If forBending Then
            Dim selected = canvas.SelectedDrawing()
            If selected Is Nothing OrElse Not selected.Bounds(includeHidden:=False).HasValue Then Return
            Try
                Dim detected = PdfBendDrawing.Analyze(selected, BendView)
                If detected.SideProfiles IsNot Nothing AndAlso
                    (Not Bending.BendInput.TryNumber(bendLength.Text, ResultBendLength) OrElse Not (ResultBendLength >= 1)) Then
                    summary.Text = "Külgvaade tuvastatud. Sisesta detaili pikkus piki paindejoont millimeetrites."
                    bendLength.Focus()
                    Return
                End If
                ResultBendDrawing = detected
            Catch ex As InvalidDataException
                summary.Text = ex.Message
                Return
            End Try
            DialogResult = DialogResult.OK
            Close()
            Return
        End If
        If drawing Is Nothing OrElse drawing.ClosedCount = 0 Then Return
        Try
            Dim folder = DxfSorter.PreparedFolders.NewFolder()
            Dim target = Path.Combine(folder, Path.GetFileNameWithoutExtension(sourcePath) & ".dxf")
            drawing.SaveDxf(target)
            Diagnostics.EventInfo("Pildi/PDF-i import", "Kirjutati " & target & ": " & drawing.Summary(), sourcePath)
            ResultPath = target
            DialogResult = DialogResult.OK
            Close()
        Catch ex As Exception
            Diagnostics.ShowError(Me, "DXF-i kirjutamine ebaõnnestus", ex, sourcePath)
        End Try
    End Sub

    ' Vektorjoonise eelvaade: lõikekiht must, peitjooned hallid katkendlikud, tekstid sinised punktid.
    Private Class PreviewCanvas
        Inherits Panel
        Private current As VectorDrawing
        Private selection As RectangleF?
        Private start As Point?
        Private finish As Point
        Public Property AllowSelection As Boolean
        Public Event SelectionChanged()

        Public Sub New()
            DoubleBuffered = True
            AddHandler Resize, Sub() Invalidate()
        End Sub

        Public Sub Display(value As VectorDrawing)
            current = value
            selection = Nothing
            Invalidate()
        End Sub

        Public Sub ClearSelection()
            selection = Nothing
            Invalidate()
            RaiseEvent SelectionChanged()
        End Sub

        Public Function SelectedDrawing() As VectorDrawing
            If Not selection.HasValue OrElse current Is Nothing Then Return current
            Dim area = selection.Value
            Dim within = Function(x As Double, y As Double) x >= area.Left AndAlso x <= area.Right AndAlso y >= area.Top AndAlso y <= area.Bottom
            Return New VectorDrawing With {
                .Polylines = current.Polylines.Where(Function(poly) poly.Points.All(Function(p) within(p.X, p.Y))).ToList(),
                .Lines = current.Lines.Where(Function(line) within(line.X1, line.Y1) AndAlso within(line.X2, line.Y2)).ToList(),
                .Circles = current.Circles.Where(Function(c) within(c.X - c.R, c.Y - c.R) AndAlso within(c.X + c.R, c.Y + c.R)).ToList()}
        End Function

        Private Function Projection() As (Scale As Double, OffsetX As Double, OffsetY As Double)?
            Dim b = current?.Bounds()
            If Not b.HasValue OrElse ClientSize.Width <= 30 OrElse ClientSize.Height <= 30 Then Return Nothing
            Dim width = Math.Max(b.Value.MaxX - b.Value.MinX, 0.000001), height = Math.Max(b.Value.MaxY - b.Value.MinY, 0.000001)
            Dim scale = Math.Min((ClientSize.Width - 30) / width, (ClientSize.Height - 30) / height)
            Return (scale, (ClientSize.Width - width * scale) / 2 - b.Value.MinX * scale,
                (ClientSize.Height - height * scale) / 2 + b.Value.MaxY * scale)
        End Function

        Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
            MyBase.OnMouseDown(e)
            If Not AllowSelection OrElse e.Button <> MouseButtons.Left OrElse Not Projection().HasValue Then Return
            start = e.Location
            finish = e.Location
            Capture = True
        End Sub

        Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
            MyBase.OnMouseMove(e)
            If Not start.HasValue Then Return
            finish = e.Location
            Invalidate()
        End Sub

        Protected Overrides Sub OnMouseUp(e As MouseEventArgs)
            MyBase.OnMouseUp(e)
            If Not start.HasValue OrElse e.Button <> MouseButtons.Left Then Return
            Dim bounds = Rectangle.FromLTRB(Math.Min(start.Value.X, e.X), Math.Min(start.Value.Y, e.Y), Math.Max(start.Value.X, e.X), Math.Max(start.Value.Y, e.Y))
            start = Nothing
            Capture = False
            Dim projection = Me.Projection()
            If projection.HasValue AndAlso bounds.Width >= 5 AndAlso bounds.Height >= 5 Then
                Dim p = projection.Value
                selection = RectangleF.FromLTRB(CSng((bounds.Left - p.OffsetX) / p.Scale), CSng((p.OffsetY - bounds.Bottom) / p.Scale),
                    CSng((bounds.Right - p.OffsetX) / p.Scale), CSng((p.OffsetY - bounds.Top) / p.Scale))
                RaiseEvent SelectionChanged()
            End If
            Invalidate()
        End Sub

        Protected Overrides Sub OnPaint(e As PaintEventArgs)
            MyBase.OnPaint(e)
            Dim g = e.Graphics
            g.SmoothingMode = SmoothingMode.AntiAlias
            Dim project = Projection()
            If Not project.HasValue Then
                TextRenderer.DrawText(g, "Eelvaade puudub", Font, ClientRectangle, Color.Gray, TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter)
                Return
            End If
            Dim transform = project.Value
            Dim scale = transform.Scale
            Dim map = Function(x As Double, y As Double) New PointF(CSng(transform.OffsetX + x * scale), CSng(transform.OffsetY - y * scale))
            Using cut As New Pen(Color.Black, 1.5F), hidden As New Pen(Color.Gray, 1.0F) With {.DashStyle = DashStyle.Dash},
                bend As New Pen(Color.SeaGreen, 1.5F), textBrush As New SolidBrush(Color.SteelBlue)
                Dim penFor = Function(layer As String) If(layer = VectorDrawing.BendLayer, bend, If(layer = VectorDrawing.HiddenLayer, hidden, cut))
                For Each p In current.Polylines
                    If p.Points.Count < 2 Then Continue For
                    Dim pts = p.Points.Select(Function(q) map(q.X, q.Y)).ToArray()
                    Dim pen = penFor(p.Layer)
                    If p.Closed Then g.DrawPolygon(pen, pts) Else g.DrawLines(pen, pts)
                Next
                For Each l In current.Lines
                    g.DrawLine(penFor(l.Layer), map(l.X1, l.Y1), map(l.X2, l.Y2))
                Next
                For Each c In current.Circles
                    Dim centre = map(c.X, c.Y), r = CSng(c.R * scale)
                    g.DrawEllipse(If(c.Layer = VectorDrawing.HiddenLayer, hidden, cut), centre.X - r, centre.Y - r, 2 * r, 2 * r)
                Next
                For Each t In current.Texts
                    Dim p = map(t.X, t.Y)
                    g.FillRectangle(textBrush, p.X - 2, p.Y - 2, 4, 4)
                Next
            End Using
            Using border As New Pen(Color.RoyalBlue)
                If start.HasValue Then
                    Dim first = start.Value
                    g.DrawRectangle(border, Math.Min(first.X, finish.X), Math.Min(first.Y, finish.Y), Math.Abs(first.X - finish.X), Math.Abs(first.Y - finish.Y))
                ElseIf selection.HasValue Then
                    Dim area = selection.Value
                    Dim corner = map(area.Left, area.Bottom)
                    g.DrawRectangle(border, corner.X, corner.Y, CSng(area.Width * scale), CSng(area.Height * scale))
                End If
            End Using
        End Sub
    End Class
End Class
