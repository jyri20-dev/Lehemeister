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
    Private image As GrayImage
    Private drawing As VectorDrawing
    Private ReadOnly canvas As New PreviewCanvas With {.Dock = DockStyle.Fill, .BackColor = Color.White}
    Private ReadOnly summary As New Label With {.AutoSize = True, .MaximumSize = New Size(360, 0), .Margin = New Padding(0, 8, 0, 0)}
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
    Private ReadOnly previewButton As New Button With {.Text = "Uuenda eelvaade", .AutoSize = True}
    Private ReadOnly okButton As New Button With {.Text = "Ava eraldajas", .AutoSize = True, .Enabled = False}
    Private ReadOnly cancelImport As New Button With {.Text = "Loobu", .AutoSize = True, .DialogResult = DialogResult.Cancel}
    Private ReadOnly refreshTimer As New System.Windows.Forms.Timer With {.Interval = 400}
    Private working As Boolean

    ' Kirjutatud DXF (pärast "Ava eraldajas").
    Public Property ResultPath As String

    Public Sub New(file As String)
        sourcePath = file
        isPdf = Path.GetExtension(file).Equals(".pdf", StringComparison.OrdinalIgnoreCase)
        AppTheme.Initialize(Me)
        Text = If(isPdf, "PDF-i import — ", "Pildi import — ") & Path.GetFileName(file)
        Size = New Size(1150, 760)
        MinimumSize = New Size(900, 600)
        StartPosition = FormStartPosition.CenterParent
        Me.CancelButton = cancelImport

        Dim layout As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 2, .RowCount = 2, .Padding = New Padding(18)}
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.Absolute, 400))
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        layout.RowStyles.Add(New RowStyle(SizeType.Absolute, 75))
        layout.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        layout.Controls.Add(AppTheme.Header(If(isPdf, "PDF → DXF", "Pilt → DXF"), "Kontrolli eelvaates, et kontuurid on õiged, sea mõõtkava ja ava detailide eraldajas. Kontuur jookseb piki joone välisserva."), 0, 0)
        layout.SetColumnSpan(layout.Controls(0), 2)

        Dim settings As New FlowLayoutPanel With {.Dock = DockStyle.Fill, .FlowDirection = FlowDirection.TopDown, .WrapContents = False, .AutoScroll = True}
        If isPdf Then
            settings.Controls.Add(Row("Leht:", pdfPage))
            settings.Controls.Add(Row("Joonise mõõtkava PDF-is (1:2 → 2):", pdfScale))
            settings.Controls.Add(pdfTexts)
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
        Dim buttons As New FlowLayoutPanel With {.AutoSize = True, .Margin = New Padding(0, 12, 0, 0)}
        buttons.Controls.Add(previewButton) : buttons.Controls.Add(okButton) : buttons.Controls.Add(cancelImport)
        settings.Controls.Add(buttons)
        settings.Controls.Add(summary)
        layout.Controls.Add(settings, 0, 1)
        layout.Controls.Add(canvas, 1, 1)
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
    End Sub

    Private Shared Function Row(caption As String, control As Control) As Control
        Dim panel As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False, .Margin = New Padding(0, 4, 0, 0)}
        panel.Controls.Add(New Label With {.Text = caption, .AutoSize = True, .Margin = New Padding(0, 6, 6, 0)})
        panel.Controls.Add(control)
        Return panel
    End Function

    Private Sub Schedule()
        refreshTimer.Stop() : refreshTimer.Start()
    End Sub

    ' Esimene laadimine: pilt mällu (DPI-st laius), PDF-il lehtede arv.
    Private Sub Prepare()
        Try
            If isPdf Then
                pdfPage.Maximum = Math.Max(1, PdfImporter.PageCount(sourcePath))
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
        working = True
        previewButton.Enabled = False : okButton.Enabled = False
        UseWaitCursor = True
        Try
            Dim raster = RasterSettings()
            Dim result As VectorDrawing
            If isPdf Then
                Dim options As New PdfImportOptions With {.Page = CInt(pdfPage.Value), .ScaleFactor = CDbl(pdfScale.Value), .IncludeTexts = pdfTexts.Checked, .Raster = raster}
                result = Await Task.Run(Function() PdfImporter.Import(sourcePath, options))
            Else
                Dim target = CDbl(widthMm.Value)
                result = Await Task.Run(Function()
                                            Dim d = ImageImporter.Import(image, raster)
                                            If d.Bounds().HasValue Then d.ScaleToWidth(target)
                                            Return d
                                        End Function)
            End If
            result.MoveToOrigin()
            drawing = result
            canvas.Display(result)
            Dim b = result.Bounds()
            summary.Text = result.Summary() & If(b.HasValue, String.Format(CultureInfo.InvariantCulture, "; {0:0.0} × {1:0.0} mm", b.Value.MaxX - b.Value.MinX, b.Value.MaxY - b.Value.MinY), "") &
                If(result.Notes.Count > 0, Environment.NewLine & String.Join(Environment.NewLine, result.Notes), "")
            okButton.Enabled = result.ClosedCount > 0
            If result.ClosedCount = 0 Then summary.Text &= Environment.NewLine & "Suletud kontuure ei leitud: muuda läve, režiimi või silumist."
        Catch ex As Exception
            drawing = Nothing
            summary.Text = "Viga: " & ex.Message
            Diagnostics.Record("Pildi/PDF-i import", ex, sourcePath)
        Finally
            UseWaitCursor = False
            previewButton.Enabled = True
            working = False
        End Try
    End Sub

    Private Sub Accept(sender As Object, e As EventArgs)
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

        Public Sub New()
            DoubleBuffered = True
            AddHandler Resize, Sub() Invalidate()
        End Sub

        Public Sub Display(value As VectorDrawing)
            current = value
            Invalidate()
        End Sub

        Protected Overrides Sub OnPaint(e As PaintEventArgs)
            MyBase.OnPaint(e)
            Dim g = e.Graphics
            g.SmoothingMode = SmoothingMode.AntiAlias
            If current Is Nothing OrElse Not current.Bounds().HasValue Then
                TextRenderer.DrawText(g, "Eelvaade puudub", Font, ClientRectangle, Color.Gray, TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter)
                Return
            End If
            Dim b = current.Bounds().Value
            Dim w = Math.Max(b.MaxX - b.MinX, 1e-6), h = Math.Max(b.MaxY - b.MinY, 1e-6)
            Dim scale = Math.Min((ClientSize.Width - 30) / w, (ClientSize.Height - 30) / h)
            Dim ox = 15 + (ClientSize.Width - 30 - w * scale) / 2, oy = 15 + (ClientSize.Height - 30 - h * scale) / 2
            Dim map = Function(x As Double, y As Double) New PointF(CSng(ox + (x - b.MinX) * scale), CSng(oy + (b.MaxY - y) * scale))
            Using cut As New Pen(Color.Black, 1.5F), hidden As New Pen(Color.Gray, 1.0F) With {.DashStyle = DashStyle.Dash}, textBrush As New SolidBrush(Color.SteelBlue)
                For Each p In current.Polylines
                    If p.Points.Count < 2 Then Continue For
                    Dim pts = p.Points.Select(Function(q) map(q.X, q.Y)).ToArray()
                    Dim pen = If(p.Layer = VectorDrawing.HiddenLayer, hidden, cut)
                    If p.Closed Then g.DrawPolygon(pen, pts) Else g.DrawLines(pen, pts)
                Next
                For Each l In current.Lines
                    g.DrawLine(If(l.Layer = VectorDrawing.HiddenLayer, hidden, cut), map(l.X1, l.Y1), map(l.X2, l.Y2))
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
        End Sub
    End Class
End Class
