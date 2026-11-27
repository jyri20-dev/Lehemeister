Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Globalization
Imports System.IO
Imports System.Windows.Forms
Imports DxfSorter.Bending

' Painde kontroll (1.7.0): materjal, paksus, matriits, tempel ja äärte mõõdud (90° painded) → pinnalaotus Bystronicu tabelist või operaatorite
' kinnitustest; profiili visand ja lahtilõige; DXF painde joontega (kiht BEND); kinnitatud tulemuse lisamine (kinnitatud.csv).
' Arvutus on DxfSorter.Core/Bending-is (kontroll BendRegression); see aken ainult kogub valikud ja näitab tulemust.
Friend Class BendCheckForm
    Inherits Form

    Private ReadOnly materialBox As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = 220}
    Private ReadOnly thicknessBox As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDown, .Width = 100}
    Private ReadOnly dieBox As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = 260}
    Private ReadOnly punchBox As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = 260}
    Private ReadOnly outerOption As New RadioButton With {.Text = "Välismõõdud", .AutoSize = True, .Checked = True}
    Private ReadOnly innerOption As New RadioButton With {.Text = "Sisemõõdud", .AutoSize = True}
    Private ReadOnly segmentsBox As New TextBox With {.Width = 260, .Text = "50 100 50"}
    Private ReadOnly partWidthBox As New NumericUpDown With {.Minimum = 1, .Maximum = 10000, .DecimalPlaces = 1, .Value = 100D, .Width = 100}
    Private ReadOnly nameBox As New TextBox With {.Width = 200, .Text = "painutus"}
    Private ReadOnly resultLabel As New Label With {.AutoSize = True, .Text = "—", .Margin = New Padding(0, 10, 0, 0)}
    Private ReadOnly detailLabel As New Label With {.AutoSize = True, .MaximumSize = New Size(380, 0)}
    Private ReadOnly warningLabel As New Label With {.AutoSize = True, .MaximumSize = New Size(380, 0), .ForeColor = Color.DarkOrange}
    Private ReadOnly sourceLabel As New Label With {.AutoSize = True, .MaximumSize = New Size(380, 0), .Tag = "muted"}
    Private ReadOnly exportButton As New Button With {.Text = "Salvesta DXF…", .AutoSize = True, .Tag = "primary", .Enabled = False}
    Private ReadOnly verifyButton As New Button With {.Text = "Lisa kinnitatud tulemus…", .AutoSize = True, .Enabled = False}
    Private ReadOnly folderButton As New Button With {.Text = "Ava andmekaust", .AutoSize = True}
    Private ReadOnly closeButton As New Button With {.Text = "Sulge", .AutoSize = True, .DialogResult = DialogResult.Cancel}
    Private ReadOnly canvas As New BendCanvas With {.Dock = DockStyle.Fill}
    Private ReadOnly recalcTimer As New System.Windows.Forms.Timer With {.Interval = 300}

    Private ReadOnly userFolder As String = BystronicData.DefaultFolder()
    Private bystronic As BystronicData
    Private verified As VerifiedBends
    Private current As FlatResult
    Private currentSetup As BendSetup
    Private currentSegments As List(Of Double)
    Private filling As Boolean
    Private lastFolder As String

    Private Class DieChoice
        Public Tool As DieTool
        Public InTable As Boolean
        Public Overrides Function ToString() As String
            Return Tool.ToString() & If(InTable, "  ✓ tabelis", "")
        End Function
    End Class

    Private Class PunchChoice
        Public Tool As PunchTool
        Public InTable As Boolean
        Public Overrides Function ToString() As String
            Return Tool.ToString() & If(InTable, "  ✓ tabelis", "")
        End Function
    End Class

    Public Sub New()
        AppTheme.Initialize(Me)
        Text = "Painde kontroll"
        Size = New Size(1200, 800)
        MinimumSize = New Size(950, 650)
        StartPosition = FormStartPosition.CenterParent
        Me.CancelButton = closeButton

        Dim layout As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 2, .RowCount = 2, .Padding = New Padding(18)}
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.Absolute, 420))
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        layout.RowStyles.Add(New RowStyle(SizeType.Absolute, 75))
        layout.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        Dim header = AppTheme.Header("Painde kontroll", "Vali materjal ja tööriistad, sisesta äärte mõõdud (90° painded). Pinnalaotus Bystronicu tabelist või operaatorite kinnitustest.")
        layout.Controls.Add(header, 0, 0)
        layout.SetColumnSpan(header, 2)

        Dim settings As New FlowLayoutPanel With {.Dock = DockStyle.Fill, .FlowDirection = FlowDirection.TopDown, .WrapContents = False, .AutoScroll = True}
        settings.Controls.Add(Row("Materjal:", materialBox))
        settings.Controls.Add(Row("Paksus (mm):", thicknessBox))
        settings.Controls.Add(Row("Matriits:", dieBox))
        settings.Controls.Add(Row("Tempel:", punchBox))
        Dim modes As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False}
        modes.Controls.Add(outerOption) : modes.Controls.Add(innerOption)
        settings.Controls.Add(modes)
        settings.Controls.Add(Row("Ääred (mm):", segmentsBox))
        settings.Controls.Add(New Label With {.Text = "nt 50 100 50 = U-profiil; 40 60 = L-nurk", .AutoSize = True, .Tag = "muted"})
        settings.Controls.Add(Row("Detaili laius (mm):", partWidthBox))
        settings.Controls.Add(Row("Faili nimi:", nameBox))
        settings.Controls.Add(resultLabel)
        settings.Controls.Add(detailLabel)
        settings.Controls.Add(warningLabel)
        Dim buttons As New FlowLayoutPanel With {.AutoSize = True, .Margin = New Padding(0, 10, 0, 0)}
        buttons.Controls.Add(exportButton) : buttons.Controls.Add(verifyButton)
        settings.Controls.Add(buttons)
        Dim more As New FlowLayoutPanel With {.AutoSize = True}
        more.Controls.Add(folderButton) : more.Controls.Add(closeButton)
        settings.Controls.Add(more)
        settings.Controls.Add(sourceLabel)
        layout.Controls.Add(settings, 0, 1)
        layout.Controls.Add(canvas, 1, 1)
        Controls.Add(layout)
        AppTheme.Apply(Me)
        resultLabel.Font = New Font("Segoe UI", 16, FontStyle.Bold)
        canvas.BackColor = Color.White

        AddHandler materialBox.SelectedIndexChanged, Sub() MaterialChanged()
        AddHandler thicknessBox.TextChanged, Sub() ToolsChanged()
        AddHandler dieBox.SelectedIndexChanged, Sub() PunchesChanged()
        AddHandler punchBox.SelectedIndexChanged, Sub() Schedule()
        AddHandler outerOption.CheckedChanged, Sub() Schedule()
        AddHandler innerOption.CheckedChanged, Sub() Schedule()
        AddHandler segmentsBox.TextChanged, Sub() Schedule()
        AddHandler partWidthBox.ValueChanged, Sub() Schedule()
        AddHandler recalcTimer.Tick, Sub()
                                         recalcTimer.Stop()
                                         RecalculateNow()
                                     End Sub
        AddHandler exportButton.Click, AddressOf ExportDxf
        AddHandler verifyButton.Click, AddressOf AddVerified
        AddHandler folderButton.Click, Sub()
                                           Try
                                               Directory.CreateDirectory(userFolder)
                                               Global.System.Diagnostics.Process.Start(New Global.System.Diagnostics.ProcessStartInfo(userFolder) With {.UseShellExecute = True})
                                           Catch ex As Exception
                                               Diagnostics.ShowError(Me, "Andmekausta avamine", ex, userFolder)
                                           End Try
                                       End Sub
        AddHandler Shown, Sub() LoadData()
    End Sub

    Private Shared Function Row(caption As String, control As Control) As Control
        Dim panel As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False, .Margin = New Padding(0, 4, 0, 0)}
        panel.Controls.Add(New Label With {.Text = caption, .AutoSize = False, .Width = 130, .Margin = New Padding(0, 6, 6, 0)})
        panel.Controls.Add(control)
        Return panel
    End Function

    Private Shared Function Fmt(value As Double) As String
        Return value.ToString("0.##", CultureInfo.CurrentCulture)
    End Function

    Private Sub LoadData()
        Try
            bystronic = BystronicData.LoadDefault(userFolder)
            verified = VerifiedBends.Load(Path.Combine(userFolder, VerifiedBends.FileName))
            Diagnostics.EventInfo("Painde andmed", "Allikas=" & bystronic.Origin & "; materjale=" & bystronic.Materials.Count.ToString() & "; matriitse=" & bystronic.Dies.Count.ToString() & "; tempeid=" & bystronic.Punches.Count.ToString() & "; kinnitusi=" & verified.Records.Count.ToString() & If(bystronic.Problems.Count + verified.Problems.Count > 0, Environment.NewLine & String.Join(Environment.NewLine, bystronic.Problems.Concat(verified.Problems)), ""))
            If verified.Problems.Count > 0 Then Diagnostics.Warn("Painde kinnitused", VerifiedBends.FileName & ": " & verified.Problems.Count.ToString() & " rida jäeti vahele (" & verified.Problems(0) & ")", Path.Combine(userFolder, VerifiedBends.FileName))
            sourceLabel.Text = "Tabelid: " & bystronic.Origin & Environment.NewLine & "Kinnitused: " & verified.Records.Count.ToString() & " (" & Path.Combine(userFolder, VerifiedBends.FileName) & ")"
            filling = True
            materialBox.Items.Clear()
            For Each material In bystronic.Materials : materialBox.Items.Add(material) : Next
            filling = False
            Dim preferred = bystronic.Material("S355MC")
            materialBox.SelectedItem = If(preferred, If(bystronic.Materials.Count > 0, bystronic.Materials(0), Nothing))
        Catch ex As Exception
            Diagnostics.ShowError(Me, "Painde andmete laadimine", ex, userFolder)
        End Try
    End Sub

    Private Function SelectedMaterial() As BendMaterial
        Return TryCast(materialBox.SelectedItem, BendMaterial)
    End Function

    Private Function Thickness() As Double
        Dim value As Double
        If Double.TryParse(thicknessBox.Text.Trim().Replace(","c, "."c), NumberStyles.Float, CultureInfo.InvariantCulture, value) Then Return value
        Return Double.NaN
    End Function

    Private Sub MaterialChanged()
        If filling Then Return
        Dim material = SelectedMaterial()
        If material Is Nothing Then Return
        Dim previous = thicknessBox.Text
        filling = True
        thicknessBox.Items.Clear()
        For Each t In material.Thicknesses() : thicknessBox.Items.Add(Fmt(t)) : Next
        thicknessBox.Text = If(thicknessBox.Items.Contains(previous), previous, If(thicknessBox.Items.Count > 0, thicknessBox.Items(0).ToString(), ""))
        filling = False
        ToolsChanged()
    End Sub

    ' Matriitsid: need, millega materjalil on selle paksusega tabel, eespool (✓).
    Private Sub ToolsChanged()
        If filling OrElse bystronic Is Nothing Then Return
        Dim material = SelectedMaterial()
        Dim t = Thickness()
        If material Is Nothing Then Return
        Dim previous = TryCast(dieBox.SelectedItem, DieChoice)
        filling = True
        dieBox.Items.Clear()
        Dim choices = bystronic.Dies.Select(Function(d) New DieChoice With {.Tool = d, .InTable = material.Tables.Any(Function(x) BystronicData.Same(x.DieWidth, d.OpeningWidth) AndAlso BystronicData.Same(x.Thickness, t, 0.001))}).
            OrderByDescending(Function(c) c.InTable).ThenBy(Function(c) c.Tool.OpeningWidth).ThenBy(Function(c) c.Tool.Name).ToList()
        For Each choice In choices : dieBox.Items.Add(choice) : Next
        Dim keep = If(previous Is Nothing, Nothing, choices.FirstOrDefault(Function(c) c.Tool.Name = previous.Tool.Name))
        filling = False
        dieBox.SelectedItem = If(keep, choices.FirstOrDefault())
        PunchesChanged()
    End Sub

    Private Sub PunchesChanged()
        If filling OrElse bystronic Is Nothing Then Return
        Dim material = SelectedMaterial()
        Dim die = TryCast(dieBox.SelectedItem, DieChoice)
        Dim t = Thickness()
        If material Is Nothing Then Return
        Dim previous = TryCast(punchBox.SelectedItem, PunchChoice)
        filling = True
        punchBox.Items.Clear()
        Dim choices = bystronic.Punches.Select(Function(p) New PunchChoice With {.Tool = p, .InTable = die IsNot Nothing AndAlso material.Tables.Any(Function(x) BystronicData.Same(x.DieWidth, die.Tool.OpeningWidth) AndAlso BystronicData.Same(x.Thickness, t, 0.001) AndAlso BystronicData.Same(x.PunchRadius, p.Radius))}).
            OrderByDescending(Function(c) c.InTable).ThenBy(Function(c) c.Tool.Radius).ThenBy(Function(c) c.Tool.Name).ToList()
        For Each choice In choices : punchBox.Items.Add(choice) : Next
        Dim keep = If(previous Is Nothing, Nothing, choices.FirstOrDefault(Function(c) c.Tool.Name = previous.Tool.Name AndAlso c.InTable = previous.InTable))
        If keep Is Nothing AndAlso previous IsNot Nothing Then keep = choices.FirstOrDefault(Function(c) c.Tool.Name = previous.Tool.Name AndAlso c.InTable)
        filling = False
        punchBox.SelectedItem = If(keep, choices.FirstOrDefault())
        Schedule()
    End Sub

    Private Sub Schedule()
        If filling Then Return
        recalcTimer.Stop() : recalcTimer.Start()
    End Sub

    Private Sub RecalculateNow()
        current = Nothing
        exportButton.Enabled = False
        verifyButton.Enabled = False
        Try
            Dim die = TryCast(dieBox.SelectedItem, DieChoice), punch = TryCast(punchBox.SelectedItem, PunchChoice)
            Dim setup As New BendSetup With {.Material = SelectedMaterial(), .Thickness = Thickness(), .Die = If(die Is Nothing, Nothing, die.Tool), .Punch = If(punch Is Nothing, Nothing, punch.Tool)}
            Dim segments = BendCalculator.ParseSegments(segmentsBox.Text)
            Dim problem = BendCalculator.Validate(segments, setup)
            If problem IsNot Nothing Then
                ShowProblem(problem)
                Return
            End If
            Dim mode = If(innerOption.Checked, DimensionMode.Inner, DimensionMode.Outer)
            current = BendCalculator.Calculate(segments, mode, setup, verified)
            currentSetup = setup
            currentSegments = segments
            resultLabel.Text = "Pinnalaotus: " & current.FlatLength.ToString("0.00", CultureInfo.CurrentCulture) & " mm"
            resultLabel.ForeColor = If(current.Value.Source = BendSource.Formula, Color.DarkOrange, ForeColor)
            detailLabel.Text = "Mahaarvamine " & current.Value.Deduction.ToString("0.00", CultureInfo.CurrentCulture) & " mm painde kohta × " & current.BendCount.ToString() & Environment.NewLine &
                "Allikas: " & BendCalculator.SourceText(current.Value.Source) & " — " & current.Value.Detail &
                If(current.Value.Source = BendSource.VerifiedPart OrElse current.Value.Source = BendSource.VerifiedRecords, Environment.NewLine & "Tabel võrdluseks: " & current.TableValue.Deduction.ToString("0.00", CultureInfo.CurrentCulture) & " mm (" & BendCalculator.SourceText(current.TableValue.Source) & ")", "") & Environment.NewLine &
                "Välismõõdud: " & String.Join(" + ", current.OuterSegments.Select(AddressOf Fmt)) & " mm" & Environment.NewLine &
                "Painde jooned: " & String.Join("; ", current.BendLines.Select(Function(x) x.ToString("0.00", CultureInfo.CurrentCulture))) & " mm"
            warningLabel.Text = String.Join(Environment.NewLine, current.Warnings.Select(Function(w) "⚠ " & w))
            canvas.Display(current, setup.Thickness, CDbl(partWidthBox.Value))
            exportButton.Enabled = True
            verifyButton.Enabled = True
        Catch ex As FormatException
            ShowProblem(ex.Message)
        Catch ex As Exception
            ShowProblem(ex.Message)
            Diagnostics.Record("Painde kontroll: arvutus", ex)
        End Try
    End Sub

    Private Sub ShowProblem(message As String)
        resultLabel.Text = "—"
        resultLabel.ForeColor = ForeColor
        detailLabel.Text = message
        warningLabel.Text = ""
        canvas.Display(Nothing, 0, 0)
    End Sub

    Private Sub ExportDxf(sender As Object, e As EventArgs)
        If current Is Nothing Then Return
        Try
            Using dialog As New FolderBrowserDialog With {.Description = "Vali kaust pinnalaotuse DXF-i jaoks", .UseDescriptionForTitle = True}
                If lastFolder IsNot Nothing Then dialog.SelectedPath = lastFolder
                If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
                lastFolder = dialog.SelectedPath
            End Using
            Using operation = Diagnostics.BeginOperation("Painde kontroll: DXF", "Kaust=" & lastFolder)
                Dim written = FlatPatternExport.Export(current, CDbl(partWidthBox.Value), lastFolder, nameBox.Text, currentSetup.Thickness)
                operation.Complete(String.Join(Environment.NewLine, New String() {
                    "Fail=" & written, "Materjal=" & currentSetup.Material.Name, "Paksus=" & Fmt(currentSetup.Thickness), "Matriits=" & currentSetup.Die.Name, "Tempel=" & currentSetup.Punch.Name,
                    "Välismõõdud=" & String.Join("+", current.OuterSegments.Select(AddressOf Fmt)), "Pinnalaotus=" & Fmt(current.FlatLength),
                    "Mahaarvamine=" & Fmt(current.Value.Deduction) & " (" & BendCalculator.SourceText(current.Value.Source) & ")", "Hoiatused=" & String.Join(" | ", current.Warnings)}))
                MessageBox.Show(Me, "Salvestatud:" & Environment.NewLine & written, "Painde kontroll", MessageBoxButtons.OK, MessageBoxIcon.Information)
            End Using
        Catch ex As Exception
            Diagnostics.ShowError(Me, "Pinnalaotuse DXF-i salvestamine", ex, lastFolder)
        End Try
    End Sub

    ' Väike aken: tegelik pinnalaotus (eeltäidetud), kes ja märkus → kinnitatud.csv.
    Private Sub AddVerified(sender As Object, e As EventArgs)
        If current Is Nothing OrElse currentSetup Is Nothing Then Return
        Using dialog As New Form With {.Text = "Lisa kinnitatud tulemus", .FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedDialog, .StartPosition = FormStartPosition.CenterParent, .MinimizeBox = False, .MaximizeBox = False, .AutoSize = True, .AutoSizeMode = System.Windows.Forms.AutoSizeMode.GrowAndShrink, .Padding = New Padding(16)}
            AppTheme.Initialize(dialog)
            Dim flatBox As New NumericUpDown With {.Minimum = 0.01D, .Maximum = 100000, .DecimalPlaces = 2, .Value = CDec(Math.Round(current.FlatLength, 2)), .Width = 120}
            Dim whoBox As New TextBox With {.Width = 200}
            Dim noteBox As New TextBox With {.Width = 300}
            Dim saveButton As New Button With {.Text = "Salvesta", .AutoSize = True, .DialogResult = DialogResult.OK, .Tag = "primary"}
            Dim cancelDialog As New Button With {.Text = "Loobu", .AutoSize = True, .DialogResult = DialogResult.Cancel}
            Dim panel As New FlowLayoutPanel With {.FlowDirection = FlowDirection.TopDown, .AutoSize = True, .WrapContents = False}
            panel.Controls.Add(New Label With {.Text = currentSetup.Material.Name & " " & Fmt(currentSetup.Thickness) & " mm, " & currentSetup.Die.Name & ", " & currentSetup.Punch.Name & Environment.NewLine & "Välismõõdud " & String.Join(" + ", current.OuterSegments.Select(AddressOf Fmt)) & " mm", .AutoSize = True})
            panel.Controls.Add(Row("Pinnalaotus, mis sobis (mm):", flatBox))
            panel.Controls.Add(Row("Kes:", whoBox))
            panel.Controls.Add(Row("Märkus:", noteBox))
            Dim actions As New FlowLayoutPanel With {.AutoSize = True}
            actions.Controls.Add(saveButton) : actions.Controls.Add(cancelDialog)
            panel.Controls.Add(actions)
            dialog.Controls.Add(panel)
            dialog.AcceptButton = saveButton
            dialog.CancelButton = cancelDialog
            AppTheme.Apply(dialog)
            If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
            Try
                Dim record As New VerifiedRecord With {
                    .Date = DateTime.Today, .Material = currentSetup.Material.Name, .Thickness = currentSetup.Thickness,
                    .DieWidth = currentSetup.Die.OpeningWidth, .DieRadius = currentSetup.Die.OpeningRadius, .PunchRadius = currentSetup.Punch.Radius,
                    .DieName = currentSetup.Die.Name, .PunchName = currentSetup.Punch.Name,
                    .Mode = If(innerOption.Checked, DimensionMode.Inner, DimensionMode.Outer), .Segments = currentSegments.ToArray(),
                    .FlatLength = CDbl(flatBox.Value), .Who = whoBox.Text, .Note = noteBox.Text}
                Dim fileName = Path.Combine(userFolder, VerifiedBends.FileName)
                VerifiedBends.Append(fileName, record)
                Diagnostics.EventInfo("Painde kinnitus lisatud", VerifiedBends.FormatLine(record) & Environment.NewLine & "Tabel=" & Fmt(current.TableValue.Deduction) & "; kinnitusest=" & Fmt(record.Deduction()), fileName)
                verified = VerifiedBends.Load(fileName)
                sourceLabel.Text = "Tabelid: " & bystronic.Origin & Environment.NewLine & "Kinnitused: " & verified.Records.Count.ToString() & " (" & fileName & ")"
                RecalculateNow()
            Catch ex As Exception
                Diagnostics.ShowError(Me, "Kinnituse salvestamine", ex)
            End Try
        End Using
    End Sub

    ' Ülemine pool: profiil (ääred, 90° pöörded vastupäeva: L, U, kast); alumine pool: lahtilõige painde joontega.
    Private Class BendCanvas
        Inherits Panel
        Private shownResult As FlatResult
        Private sheet As Double
        Private stripWidth As Double

        Public Sub New()
            DoubleBuffered = True
            AddHandler Resize, Sub() Invalidate()
        End Sub

        Public Sub Display(result As FlatResult, thickness As Double, partWidth As Double)
            shownResult = result
            sheet = thickness
            stripWidth = partWidth
            Invalidate()
        End Sub

        Protected Overrides Sub OnPaint(e As PaintEventArgs)
            MyBase.OnPaint(e)
            Dim g = e.Graphics
            g.SmoothingMode = SmoothingMode.AntiAlias
            If shownResult Is Nothing Then
                TextRenderer.DrawText(g, "Eelvaade ilmub, kui valikud ja mõõdud on korras.", Font, ClientRectangle, Color.Gray, TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter)
                Return
            End If
            Dim upper As New RectangleF(20, 20, ClientSize.Width - 40, ClientSize.Height * 0.55F - 30)
            Dim lower As New RectangleF(20, ClientSize.Height * 0.55F + 10, ClientSize.Width - 40, ClientSize.Height * 0.45F - 30)
            ' Profiil.
            Dim directions = New PointF() {New PointF(0, -1), New PointF(1, 0), New PointF(0, 1), New PointF(-1, 0)}
            Dim points As New List(Of PointF) From {New PointF(0, 0)}
            For i = 0 To shownResult.OuterSegments.Length - 1
                Dim d = directions(i Mod 4)
                Dim last = points(points.Count - 1)
                points.Add(New PointF(last.X + d.X * CSng(shownResult.OuterSegments(i)), last.Y + d.Y * CSng(shownResult.OuterSegments(i))))
            Next
            Dim minX = points.Min(Function(p) p.X), maxX = points.Max(Function(p) p.X), minY = points.Min(Function(p) p.Y), maxY = points.Max(Function(p) p.Y)
            Dim zoom = Math.Min(upper.Width / Math.Max(maxX - minX, 1), upper.Height / Math.Max(maxY - minY, 1)) * 0.8F
            Dim ox = upper.X + (upper.Width - (maxX - minX) * zoom) / 2 - minX * zoom
            Dim oy = upper.Y + (upper.Height + (maxY - minY) * zoom) / 2 + minY * zoom
            Dim map = Function(p As PointF) New PointF(ox + p.X * zoom, oy - p.Y * zoom)
            Using profilePen As New Pen(Color.FromArgb(30, 30, 30), Math.Max(2.0F, CSng(sheet) * zoom)), textBrush As New SolidBrush(Color.FromArgb(40, 70, 140))
                profilePen.LineJoin = LineJoin.Round
                g.DrawLines(profilePen, points.Select(map).ToArray())
                For i = 0 To shownResult.OuterSegments.Length - 1
                    Dim a = map(points(i)), b = map(points(i + 1))
                    g.DrawString(shownResult.OuterSegments(i).ToString("0.##", CultureInfo.CurrentCulture), Font, textBrush, (a.X + b.X) / 2 + 6, (a.Y + b.Y) / 2 + 4)
                Next
            End Using
            ' Lahtilõige.
            Dim flat = CSng(shownResult.FlatLength)
            Dim stripW = CSng(Math.Max(stripWidth, 1))
            Dim s2 = Math.Min(lower.Width / flat, (lower.Height - 30) / stripW)
            Dim leftX = lower.X + (lower.Width - flat * s2) / 2, topY = lower.Y + 20
            Using outline As New Pen(Color.Black, 1.5F), bendPen As New Pen(Color.DarkOrange, 1.5F) With {.DashStyle = DashStyle.Dash}, labelBrush As New SolidBrush(Color.Black)
                g.DrawRectangle(outline, leftX, topY, flat * s2, stripW * s2)
                For Each x In shownResult.BendLines
                    Dim px = leftX + CSng(x) * s2
                    g.DrawLine(bendPen, px, topY, px, topY + stripW * s2)
                    g.DrawString(x.ToString("0.##", CultureInfo.CurrentCulture), Font, labelBrush, px + 2, topY + stripW * s2 + 2)
                Next
                g.DrawString("Pinnalaotus " & shownResult.FlatLength.ToString("0.00", CultureInfo.CurrentCulture) & " × " & stripWidth.ToString("0.##", CultureInfo.CurrentCulture) & " mm", Font, labelBrush, leftX, lower.Y)
            End Using
        End Sub
    End Class
End Class
