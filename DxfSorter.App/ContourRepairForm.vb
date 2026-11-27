Imports System.Drawing
Imports System.IO
Imports System.Text.Json
Imports System.Threading.Tasks
Imports System.Windows.Forms
Imports DxfSorter

Public Class ContourRepairForm
    Inherits Form
    Private ReadOnly source As New TextBox With {.Dock = DockStyle.Fill, .ReadOnly = True}
    Private ReadOnly destination As New TextBox With {.Dock = DockStyle.Fill, .ReadOnly = True}
    Private ReadOnly openButton As New Button With {.Text = "Vali DXF…", .AutoSize = True}
    Private ReadOnly folderButton As New Button With {.Text = "Vali kaust…", .AutoSize = True}
    Private ReadOnly analyzeButton As New Button With {.Text = "Analüüsi kontuure", .AutoSize = True, .Enabled = False}
    Private ReadOnly saveButton As New Button With {.Text = "Salvesta parandatud DXF", .AutoSize = True, .Tag = "primary", .Enabled = False}
    Private ReadOnly gap As New NumericUpDown With {.DecimalPlaces = 5, .Minimum = 0.00001D, .Maximum = 100000D, .Increment = 0.001D, .Value = 0.01D, .Width = 115}
    Private ReadOnly precision As New NumericUpDown With {.DecimalPlaces = 8, .Minimum = 0.00000001D, .Maximum = 100D, .Increment = 0.00001D, .Value = 0.00001D, .Width = 125}
    Private ReadOnly layer As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = 180}
    Private ReadOnly summary As New Label With {.Dock = DockStyle.Fill, .AutoSize = True}
    Private ReadOnly grid As New DataGridView With {.Dock = DockStyle.Fill, .ReadOnly = True, .AllowUserToAddRows = False, .AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill}
    Private ReadOnly canvas As New RepairCanvas With {.Dock = DockStyle.Fill}
    Private plan As ContourRepairPlan
    Private busy As Boolean, populating As Boolean

    Public Sub New()
        AppTheme.Initialize(Me)
        Text = "Kontuuride parandaja"
        Size = New Size(1250, 850) : MinimumSize = New Size(1050, 720)
        StartPosition = FormStartPosition.CenterParent
        Dim layout As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 6, .Padding = New Padding(20)}
        For Each rowHeight As Integer In {90, 95, 55, 65} : layout.RowStyles.Add(New RowStyle(SizeType.Absolute, rowHeight)) : Next
        layout.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        layout.RowStyles.Add(New RowStyle(SizeType.Absolute, 56))
        layout.Controls.Add(AppTheme.Header("Kontuuride parandaja", "Leia lahtised otsad ja ühenda ainult väikesed, üheselt sobivad vahed. Algfail säilib."), 0, 0)
        Dim paths As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 3, .RowCount = 2}
        paths.ColumnStyles.Add(New ColumnStyle(SizeType.Absolute, 155))
        paths.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        paths.ColumnStyles.Add(New ColumnStyle(SizeType.Absolute, 150))
        paths.Controls.Add(New Label With {.Text = "Algne joonis", .AutoSize = True}, 0, 0)
        paths.Controls.Add(source, 1, 0) : paths.Controls.Add(openButton, 2, 0)
        paths.Controls.Add(New Label With {.Text = "Salvestuskaust", .AutoSize = True}, 0, 1)
        paths.Controls.Add(destination, 1, 1) : paths.Controls.Add(folderButton, 2, 1)
        layout.Controls.Add(paths, 0, 1)
        Dim settings As New FlowLayoutPanel With {.Dock = DockStyle.Fill, .Padding = New Padding(0, 8, 0, 0)}
        settings.Controls.AddRange(New Control() {New Label With {.Text = "Suurim vahe", .AutoSize = True}, gap, New Label With {.Text = "Ühendustäpsus", .AutoSize = True}, precision, New Label With {.Text = "Kiht", .AutoSize = True}, layer})
        layer.Items.Add("Kõik geomeetriakihid") : layer.SelectedIndex = 0
        layout.Controls.Add(settings, 0, 2)
        summary.Text = "Vali DXF. Vahede mõõdud on jooniseühikutes. Sinine = algne geomeetria, roheline = lisatav ühendus, oranž = alles jääv lahtine ots."
        layout.Controls.Add(summary, 0, 3)
        Dim results As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 2, .RowCount = 1}
        results.ColumnStyles.Add(New ColumnStyle(SizeType.Absolute, 370))
        results.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        For Each title In {"Ühendus", "Kiht", "Vahe"} : grid.Columns.Add(title, title) : Next
        results.Controls.Add(grid, 0, 0) : results.Controls.Add(canvas, 1, 0)
        layout.Controls.Add(results, 0, 4)
        Dim actions As New FlowLayoutPanel With {.Dock = DockStyle.Fill}
        Dim fitButton As New Button With {.Text = "Vaata kogu joonist", .AutoSize = True}
        actions.Controls.AddRange(New Control() {analyzeButton, fitButton, saveButton})
        layout.Controls.Add(actions, 0, 5)
        Controls.Add(layout) : AppTheme.Apply(Me) : canvas.BackColor = Color.White
        AddHandler fitButton.Click, Sub() canvas.FocusBridge = Nothing
        AddHandler grid.CellClick, Sub(sender, e)
                                       If plan IsNot Nothing AndAlso e.RowIndex >= 0 AndAlso e.RowIndex < plan.Bridges.Count Then canvas.FocusBridge = plan.Bridges(e.RowIndex)
                                   End Sub
        AddHandler openButton.Click, Async Sub()
                                        Try
                                            Using dialog As New OpenFileDialog With {.Filter = MainForm.CadFilter, .CheckFileExists = True}
                                                If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
                                                source.Text = DrawingInputPreparation.ConvertDwgIfNeeded(Me, dialog.FileName)
                                            End Using
                                            populating = True : layer.Items.Clear() : layer.Items.Add("Kõik geomeetriakihid") : layer.SelectedIndex = 0 : populating = False
                                            Await AnalyzeAsync(True)
                                        Catch ex As Exception
                                            Diagnostics.ShowError(Me, "Kontuuride analüüs ebaõnnestus", ex, source.Text)
                                        End Try
                                    End Sub
        AddHandler folderButton.Click, Sub()
                                          Using dialog As New FolderBrowserDialog With {.Description = "Vali parandatud joonise salvestuskaust", .UseDescriptionForTitle = True}
                                              If dialog.ShowDialog(Me) = DialogResult.OK Then destination.Text = dialog.SelectedPath
                                          End Using
                                      End Sub
        AddHandler gap.ValueChanged, Sub() InvalidatePlan()
        AddHandler precision.ValueChanged, Sub() InvalidatePlan()
        AddHandler layer.SelectedIndexChanged, Sub() InvalidatePlan()
        AddHandler analyzeButton.Click, Async Sub()
                                           Try
                                               Await AnalyzeAsync(False)
                                           Catch ex As Exception
                                               Diagnostics.ShowError(Me, "Kontuuride analüüs ebaõnnestus", ex, source.Text)
                                           End Try
                                       End Sub
        AddHandler saveButton.Click, Async Sub()
                                        Try
                                            Await SaveAsync()
                                        Catch ex As Exception
                                            Diagnostics.ShowError(Me, "Parandatud joonise salvestamine ebaõnnestus", ex, source.Text)
                                        End Try
                                    End Sub
        AddHandler FormClosing, Sub(sender, e)
                                    If busy Then e.Cancel = True
                                End Sub
    End Sub
    Private Sub InvalidatePlan()
        If busy OrElse populating Then Return
        plan = Nothing : canvas.Plan = Nothing : grid.Rows.Clear() : saveButton.Enabled = False
        summary.Text = "Valikud muutusid. Analüüsi kontuure uuesti."
    End Sub
    Private Sub SetBusy(value As Boolean)
        busy = value : UseWaitCursor = value
        Diagnostics.EventInfo("Programmi olek", "ContourRepairForm; busy=" & value.ToString(), source.Text, "state_changed")
        For Each control In New Control() {openButton, folderButton, gap, precision, layer} : control.Enabled = Not value : Next
        analyzeButton.Enabled = Not value AndAlso source.Text <> ""
        saveButton.Enabled = Not value AndAlso plan IsNot Nothing AndAlso plan.Bridges.Count > 0 AndAlso plan.UnsupportedEntities = 0
    End Sub
    Friend Async Function LoadInputAsync(filename As String) As Task
        Try
            source.Text = filename
            Await AnalyzeAsync(True)
        Catch ex As Exception
            Diagnostics.ShowError(Me, "Kontuuride laadimine", ex, filename)
        End Try
    End Function

    Private Async Function AnalyzeAsync(updateLayers As Boolean) As Task
        If busy Then Return
        InvalidatePlan()
        Dim filename = source.Text
        Dim options As New RepairOptions With {.MaximumGap = CDbl(gap.Value), .JoinTolerance = CDbl(precision.Value), .LayerName = If(layer.SelectedIndex > 0, CStr(layer.SelectedItem), Nothing)}
        SetBusy(True)
        Using operation = Diagnostics.BeginOperation("Kontuuride analüüs", JsonSerializer.Serialize(New With {.source = filename, .options = options}))
            Try
                filename = Await DrawingInputPreparation.PrepareIfRequiredAsync(Me, filename)
                source.Text = filename
                plan = Await Task.Run(Function() ContourRepair.Analyze(filename, options))
            If plan.OpenEndpointsAfter > 0 OrElse plan.BranchEndpoints > 0 OrElse plan.UnsupportedEntities > 0 Then Diagnostics.Problem("Kontuuride kontroll", $"Lõikekontuur vajab kontrolli: alles jäävaid lahtisi otsi {plan.OpenEndpointsAfter}, harunevaid otsi {plan.BranchEndpoints}, toetamata objekte {plan.UnsupportedEntities}.", filename)
            If plan.Bridges.Count > 0 Then Diagnostics.Warn("Kontuuride parandus leitud", $"Leiti {plan.Bridges.Count} parandatavat vahet. Parandus rakendub uue faili salvestamisel.", filename)
                Diagnostics.EventInfo("Kontuuride kontroll", filename & "; lahtisi otsi=" & plan.OpenEndpointsBefore.ToString() & "; pärast=" & plan.OpenEndpointsAfter.ToString() & "; harunevaid=" & plan.BranchEndpoints.ToString() & "; toetamata=" & plan.UnsupportedEntities.ToString())
                If updateLayers Then
                    populating = True
                    Try
                        For Each layerName As String In plan.Layers : layer.Items.Add(layerName) : Next
                    Finally
                        populating = False
                    End Try
                End If
                For i = 0 To plan.Bridges.Count - 1
                    grid.Rows.Add(i + 1, plan.Bridges(i).Layer, plan.Bridges(i).Length.ToString("0.########"))
                Next
                canvas.Plan = plan
                summary.Text = $"Lahtisi otsi: {plan.OpenEndpointsBefore} → {plan.OpenEndpointsAfter}. Lisatakse {plan.Bridges.Count} ühendusjoont. Harunevaid otsi: {plan.BranchEndpoints}; toetamata objekte: {plan.UnsupportedEntities}." & Environment.NewLine & "Ühikud: " & plan.Units & ". Vajuta ühenduse reale, et vahet suurendada."
                saveButton.Text = If(plan.OpenEndpointsAfter > 0 OrElse plan.BranchEndpoints > 0, "Salvesta osaline parandus", "Salvesta parandatud DXF")
                operation.Complete(summary.Text & Environment.NewLine & "Algfaili SHA256=" & plan.SourceSha256 & Environment.NewLine & "Ühendused=" & JsonSerializer.Serialize(plan.Bridges))
            Finally
                SetBusy(False)
            End Try
        End Using
    End Function
    Private Async Function SaveAsync() As Task
        If busy OrElse plan Is Nothing Then Return
        If destination.Text = "" Then Throw New InvalidOperationException("Vali salvestuskaust.")
        Dim current = plan
        Dim filename = Path.Combine(destination.Text, Path.GetFileNameWithoutExtension(source.Text) & "_parandatud.dxf")
        SetBusy(True)
        Using operation = Diagnostics.BeginOperation("Kontuuride paranduse salvestamine", JsonSerializer.Serialize(New With {.source = source.Text, .source_sha256 = current.SourceSha256, .output = filename, .maximum_gap = current.MaximumGap, .join_tolerance = current.JoinTolerance, .layer = current.SelectedLayer, .bridges = current.Bridges.Count}))
            Try
                Await Task.Run(Sub() current.Export(filename))
                summary.Text = "Salvestatud " & filename & Environment.NewLine & "Kaasa salvestati parandus.json aruanne. Algfail säilib."
                operation.Complete(summary.Text)
                plan = Nothing
            Finally
                SetBusy(False)
            End Try
        End Using
    End Function
    Friend Async Function RunSmokeTestAsync(filename As String, folder As String) As Task
        source.Text = filename : destination.Text = folder
        Await AnalyzeAsync(True)
        If plan Is Nothing OrElse plan.Bridges.Count <> 7 OrElse plan.OpenEndpointsAfter <> 0 OrElse Not saveButton.Enabled Then Throw New InvalidDataException("Näidis peab leidma seitse üheselt parandatavat vahet.")
        Using bitmap As New Bitmap(Width, Height)
            DrawToBitmap(bitmap, New Rectangle(Point.Empty, bitmap.Size))
        End Using
        Await SaveAsync()
        If Not File.Exists(Path.Combine(folder, "3AFP9464428_parandatud.dxf")) Then Throw New IOException("Parandaja eksport puudub.")
    End Function
End Class

Friend Class RepairCanvas
    Inherits Panel
    Private current As ContourRepairPlan
    Private selectedGap As RepairBridge
    Public Property Plan As ContourRepairPlan
        Get
            Return current
        End Get
        Set(value As ContourRepairPlan)
            current = value : selectedGap = Nothing : Invalidate()
        End Set
    End Property
    Public Property FocusBridge As RepairBridge
        Get
            Return selectedGap
        End Get
        Set(value As RepairBridge)
            selectedGap = value : Invalidate()
        End Set
    End Property
    Public Sub New()
        DoubleBuffered = True
        AddHandler Resize, Sub() Invalidate()
    End Sub
    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        MyBase.OnPaint(e)
        If current Is Nothing OrElse current.PreviewPaths.Count = 0 Then Return
        Dim points = current.PreviewPaths.SelectMany(Function(p) p).ToList()
        Dim minX = points.Min(Function(p) p.X), maxX = points.Max(Function(p) p.X), minY = points.Min(Function(p) p.Y), maxY = points.Max(Function(p) p.Y)
        If selectedGap IsNot Nothing Then
            Dim padding = Math.Max(current.MaximumGap * 4, selectedGap.Length * 4)
            minX = Math.Min(selectedGap.Start.X, selectedGap.Finish.X) - padding : maxX = Math.Max(selectedGap.Start.X, selectedGap.Finish.X) + padding
            minY = Math.Min(selectedGap.Start.Y, selectedGap.Finish.Y) - padding : maxY = Math.Max(selectedGap.Start.Y, selectedGap.Finish.Y) + padding
        End If
        Dim width = Math.Max(maxX - minX, 0.00001), height = Math.Max(maxY - minY, 0.00001)
        Dim scale = Math.Min(Math.Max(1, ClientSize.Width - 50) / width, Math.Max(1, ClientSize.Height - 50) / height)
        Dim left = (ClientSize.Width - width * scale) / 2, top = (ClientSize.Height - height * scale) / 2
        Dim project As Func(Of RepairPoint, PointF) = Function(p) New PointF(CSng(left + (p.X - minX) * scale), CSng(top + (maxY - p.Y) * scale))
        e.Graphics.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias
        Using originalPen As New Pen(Color.FromArgb(0, 103, 192), 1.2F), repairPen As New Pen(Color.SeaGreen, 3)
            For Each path In current.PreviewPaths : e.Graphics.DrawLines(originalPen, path.Select(project).ToArray()) : Next
            For Each bridge In current.Bridges
                e.Graphics.DrawLine(repairPen, project(bridge.Start), project(bridge.Finish))
                Dim midpoint As New RepairPoint((bridge.Start.X + bridge.Finish.X) / 2, (bridge.Start.Y + bridge.Finish.Y) / 2)
                Dim p = project(midpoint)
                e.Graphics.DrawEllipse(repairPen, p.X - 5, p.Y - 5, 10, 10)
            Next
        End Using
        For Each point In current.RemainingEndpoints
            Dim p = project(point) : e.Graphics.FillEllipse(Brushes.DarkOrange, p.X - 4, p.Y - 4, 8, 8)
        Next
    End Sub
End Class
