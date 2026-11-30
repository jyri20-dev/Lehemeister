Imports System.Drawing
Imports System.Globalization
Imports System.IO
Imports System.Windows.Forms
Imports DxfSorter.Bending
Imports DxfSorter.StepImport

' Painde kontroll (1.8.0): materjal, paksus, matriits, tempel ja ääred ridadena (pikkus, paindenurk, suund) → pinnalaotus Bystronicu tabelist või operaatorite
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
    ' Üks rida = üks äär ja sellele järgnev paine (nurk sirgest, suund); viimase rea painet ei kasutata.
    Private ReadOnly flangeGrid As New DataGridView With {.Width = 400, .Height = 210, .AllowUserToAddRows = False, .AllowUserToDeleteRows = False, .AllowUserToResizeRows = False, .RowHeadersVisible = False, .AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, .EditMode = DataGridViewEditMode.EditOnEnter}
    Private ReadOnly addRowButton As New Button With {.Text = "Lisa järgmine äär", .AutoSize = True}
    Private ReadOnly removeRowButton As New Button With {.Text = "Eemalda viimane äär", .AutoSize = True}
    Private ReadOnly partWidthBox As New NumericUpDown With {.Minimum = 1, .Maximum = 20000, .DecimalPlaces = 1, .Value = 100D, .Width = 100}
    Private ReadOnly nameBox As New TextBox With {.Width = 200, .Text = "painutus"}
    Private ReadOnly resultLabel As New Label With {.AutoSize = True, .Text = "—", .Margin = New Padding(0, 10, 0, 0)}
    ' Kas pink (320 t, 4100 mm) jõuab: roheline või punane rida.
    Private ReadOnly machineLabel As New Label With {.AutoSize = True, .MaximumSize = New Size(400, 0), .Margin = New Padding(0, 4, 0, 4)}
    Private ReadOnly detailLabel As New Label With {.AutoSize = True, .MaximumSize = New Size(380, 0)}
    Private ReadOnly warningLabel As New Label With {.AutoSize = True, .MaximumSize = New Size(380, 0), .ForeColor = Color.DarkOrange}
    Private ReadOnly sourceLabel As New Label With {.AutoSize = True, .MaximumSize = New Size(380, 0), .Tag = "muted"}
    Private ReadOnly exportButton As New Button With {.Text = "Salvesta DXF…", .AutoSize = True, .Tag = "primary", .Enabled = False}
    Private ReadOnly verifyButton As New Button With {.Text = "Lisa kinnitatud tulemus…", .AutoSize = True, .Enabled = False}
    Private ReadOnly folderButton As New Button With {.Text = "Ava andmekaust", .AutoSize = True}
    Private ReadOnly closeButton As New Button With {.Text = "Sulge", .AutoSize = True, .DialogResult = DialogResult.Cancel}
    Private ReadOnly canvas3D As New Bend3DCanvas With {.Dock = DockStyle.Fill}
    Private ReadOnly flatCanvas As New BendFlatCanvas With {.Dock = DockStyle.Fill}
    Private ReadOnly simCanvas As New BendSimCanvas With {.Dock = DockStyle.Fill, .Visible = False}
    Private ReadOnly simLabel As New Label With {.AutoSize = True, .MaximumSize = New Size(400, 0), .Margin = New Padding(0, 0, 0, 4)}
    Private ReadOnly simPanel As New FlowLayoutPanel With {.AutoSize = True, .Visible = False, .Margin = New Padding(12, 0, 0, 0)}
    Private ReadOnly simPrevButton As New Button With {.Text = "◀", .AutoSize = True}
    Private ReadOnly simPlayButton As New Button With {.Text = "▶ Esita", .AutoSize = True}
    Private ReadOnly simNextButton As New Button With {.Text = "▶|", .AutoSize = True}
    Private ReadOnly simTimer As New System.Windows.Forms.Timer With {.Interval = 40}
    Private ReadOnly stepOpenButton As New Button With {.Text = "Ava STEP…", .AutoSize = True, .Tag = "primary"}
    Private ReadOnly stepExportButton As New Button With {.Text = "Salvesta STEP-i lahtilaotus DXF…", .AutoSize = True, .Enabled = False}
    Private ReadOnly stepCloseButton As New Button With {.Text = "Sule STEP", .AutoSize = True, .Enabled = False}
    Private ReadOnly stepLabel As New Label With {.AutoSize = True, .MaximumSize = New Size(400, 0), .Tag = "muted"}
    ' Kokkuvõte vaadete all: tööriistad, PL ja pingi otsus (alati nähtav, ei vaja vasaku paneeli kerimist).
    Private ReadOnly summaryTools As New Label With {.AutoSize = True, .Margin = New Padding(4, 6, 0, 0)}
    Private ReadOnly summaryFlat As New Label With {.AutoSize = True, .Margin = New Padding(4, 2, 0, 0)}
    Private ReadOnly summaryVerdict As New Label With {.AutoSize = True, .Margin = New Padding(4, 2, 0, 0)}
    Private ReadOnly summaryBends As New Label With {.AutoSize = True, .Margin = New Padding(4, 2, 0, 6)}
    ' Käsitsi sisestuse osad, mis peidetakse STEP-i üldise lahtilaotuse ajal.
    Private ReadOnly manualControls As New List(Of Control)
    Private stepModel As SheetMetalModel
    Private stepIsProfile As Boolean
    Private stepRolledProfile As Boolean
    Private ReadOnly stepsBox As New NumericUpDown With {.Minimum = 2, .Maximum = 40, .Value = 8, .Width = 70}
    Private stepsRow As Control
    Private ReadOnly sketchCanvas As New BendSketchCanvas With {.Dock = DockStyle.Fill, .Visible = False}
    Private ReadOnly sketchPanel As New FlowLayoutPanel With {.AutoSize = True, .Visible = False, .Margin = New Padding(12, 0, 0, 0)}
    Private stepName As String = ""
    Private stepShop As StepShopResult
    Private loadingStep As Boolean
    Private toolContours As BendTools
    Private simTools As BendToolSet
    Private simPlan As SimulationResult
    Private simIndex As Integer
    Private simFraction As Double = 1
    Private ReadOnly recalcTimer As New System.Windows.Forms.Timer With {.Interval = 300}

    Private ReadOnly userFolder As String = BystronicData.DefaultFolder()
    Private bystronic As BystronicData
    Private verified As VerifiedBends
    Private current As FlatResult
    Private currentSetup As BendSetup
    Private currentFlanges As List(Of BendFlange)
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
        Size = New Size(1280, 860)
        MinimumSize = New Size(1000, 700)
        StartPosition = FormStartPosition.CenterParent
        Me.CancelButton = closeButton

        Dim layout As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 2, .RowCount = 2, .Padding = New Padding(18)}
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.Absolute, 440))
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        layout.RowStyles.Add(New RowStyle(SizeType.Absolute, 75))
        layout.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        Dim header = AppTheme.Header("Painde kontroll", "Vali materjal ja tööriistad, lisa ääred ridadena või ava STEP-fail. Pinnalaotus Bystronicu tabelist või operaatorite kinnitustest; pingi ja kokkupõrke kontroll.")
        layout.Controls.Add(header, 0, 0)
        layout.SetColumnSpan(header, 2)

        Dim settings As New FlowLayoutPanel With {.Dock = DockStyle.Fill, .FlowDirection = FlowDirection.TopDown, .WrapContents = False, .AutoScroll = True}
        settings.Controls.Add(Row("Materjal:", materialBox))
        settings.Controls.Add(Row("Paksus (mm):", thicknessBox))
        settings.Controls.Add(Row("Matriits:", dieBox))
        settings.Controls.Add(Row("Tempel:", punchBox))
        Dim stepRow As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False}
        stepRow.Controls.Add(stepOpenButton) : stepRow.Controls.Add(stepCloseButton)
        settings.Controls.Add(stepRow)
        settings.Controls.Add(stepExportButton)
        stepsRow = Row("Valtsimise sammud:", stepsBox)
        stepsRow.Visible = False
        settings.Controls.Add(stepsRow)
        settings.Controls.Add(stepLabel)
        Dim modes As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False}
        modes.Controls.Add(outerOption) : modes.Controls.Add(innerOption)
        settings.Controls.Add(modes)
        manualControls.Add(modes)
        For Each column In New String()() {New String() {"Nr", "Nr"}, New String() {"Pikkus", "Äär (mm)"}, New String() {"Nurk", "Paine (°)"}}
            flangeGrid.Columns.Add(New DataGridViewTextBoxColumn With {.Name = column(0), .HeaderText = column(1), .SortMode = DataGridViewColumnSortMode.NotSortable})
        Next
        Dim directionColumn As New DataGridViewComboBoxColumn With {.Name = "Suund", .HeaderText = "Suund", .FlatStyle = FlatStyle.Flat}
        directionColumn.Items.Add("Üles") : directionColumn.Items.Add("Alla")
        flangeGrid.Columns.Add(directionColumn)
        flangeGrid.Columns.Add(New DataGridViewTextBoxColumn With {.Name = "Mahaarv", .HeaderText = "Mahaarv.", .ReadOnly = True, .SortMode = DataGridViewColumnSortMode.NotSortable})
        flangeGrid.Columns.Add(New DataGridViewTextBoxColumn With {.Name = "Allikas", .HeaderText = "Allikas", .ReadOnly = True, .SortMode = DataGridViewColumnSortMode.NotSortable})
        flangeGrid.Columns("Nr").ReadOnly = True
        flangeGrid.Columns("Nr").FillWeight = 30 : flangeGrid.Columns("Pikkus").FillWeight = 70 : flangeGrid.Columns("Nurk").FillWeight = 65
        flangeGrid.Columns("Suund").FillWeight = 65 : flangeGrid.Columns("Mahaarv").FillWeight = 65 : flangeGrid.Columns("Allikas").FillWeight = 110
        Dim presets As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False}
        presets.Controls.Add(New Label With {.Text = "Mall:", .AutoSize = True, .Margin = New Padding(0, 8, 6, 0)})
        For Each preset In New(Caption As String, Values As Double())() {("L", New Double() {50, 90, 50}), ("U", New Double() {50, 90, 100, 90, 50}), ("Z", New Double() {50, 90, 100, -90, 50}), ("Kübar", New Double() {30, 90, 50, -90, 100, -90, 50, 90, 30})}
            Dim presetButton As New Button With {.Text = preset.Caption, .AutoSize = True}
            Dim values = preset.Values
            AddHandler presetButton.Click, Sub()
                                               CloseStep()
                                               SetRows(values)
                                           End Sub
            presets.Controls.Add(presetButton)
        Next
        settings.Controls.Add(presets)
        Dim gridHint As New Label With {.Text = "Äär (mm) ja selle järel tulev paine: nurk sirgest (90 = täisnurk, nagu joonisel 'UP 90°') ning suund.", .AutoSize = True, .MaximumSize = New Size(400, 0), .Tag = "muted"}
        settings.Controls.Add(gridHint)
        settings.Controls.Add(flangeGrid)
        manualControls.Add(presets) : manualControls.Add(gridHint) : manualControls.Add(flangeGrid)
        Dim rowButtons As New FlowLayoutPanel With {.AutoSize = True}
        rowButtons.Controls.Add(addRowButton) : rowButtons.Controls.Add(removeRowButton)
        settings.Controls.Add(rowButtons)
        Dim widthRow = Row("Painde pikkus (mm):", partWidthBox)
        settings.Controls.Add(widthRow)
        manualControls.Add(rowButtons) : manualControls.Add(widthRow)
        settings.Controls.Add(Row("Faili nimi:", nameBox))
        settings.Controls.Add(resultLabel)
        settings.Controls.Add(machineLabel)
        settings.Controls.Add(simLabel)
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
        Dim views As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 4}
        views.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        views.RowStyles.Add(New RowStyle(SizeType.Percent, 60))
        views.RowStyles.Add(New RowStyle(SizeType.Percent, 40))
        views.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        Dim summary As New FlowLayoutPanel With {.AutoSize = True, .FlowDirection = FlowDirection.TopDown, .WrapContents = False, .Dock = DockStyle.Fill}
        summary.Controls.Add(summaryTools) : summary.Controls.Add(summaryFlat) : summary.Controls.Add(summaryVerdict) : summary.Controls.Add(summaryBends)
        views.Controls.Add(summary, 0, 3)
        Dim viewButtons As New FlowLayoutPanel With {.AutoSize = True}
        Dim sideViewButton As New Button With {.Text = "Külgvaade", .AutoSize = True}
        Dim isoViewButton As New Button With {.Text = "3D-vaade", .AutoSize = True}
        Dim simViewButton As New Button With {.Text = "Simulatsioon", .AutoSize = True}
        viewButtons.Controls.Add(isoViewButton) : viewButtons.Controls.Add(sideViewButton) : viewButtons.Controls.Add(simViewButton)
        simPanel.Controls.Add(simPrevButton) : simPanel.Controls.Add(simPlayButton) : simPanel.Controls.Add(simNextButton)
        Dim sketchViewButton As New Button With {.Text = "✎ Joonista", .AutoSize = True}
        viewButtons.Controls.Add(sketchViewButton)
        viewButtons.Controls.Add(simPanel)
        Dim sketchDoneButton As New Button With {.Text = "Valmis → tabelisse", .AutoSize = True, .Tag = "primary"}
        Dim sketchUndoButton As New Button With {.Text = "Samm tagasi", .AutoSize = True}
        Dim sketchClearButton As New Button With {.Text = "Tühjenda", .AutoSize = True}
        sketchPanel.Controls.Add(sketchDoneButton) : sketchPanel.Controls.Add(sketchUndoButton) : sketchPanel.Controls.Add(sketchClearButton)
        viewButtons.Controls.Add(sketchPanel)
        AddHandler sketchViewButton.Click, Sub() ShowView("sketch")
        AddHandler sketchDoneButton.Click, Sub() FinishSketch()
        AddHandler sketchUndoButton.Click, Sub() sketchCanvas.Undo()
        AddHandler sketchClearButton.Click, Sub() sketchCanvas.Clear()
        AddHandler sketchCanvas.Finished, Sub() FinishSketch()
        views.Controls.Add(viewButtons, 0, 0)
        Dim mainView As New Panel With {.Dock = DockStyle.Fill}
        mainView.Controls.Add(canvas3D) : mainView.Controls.Add(simCanvas) : mainView.Controls.Add(sketchCanvas)
        views.Controls.Add(mainView, 0, 1)
        views.Controls.Add(flatCanvas, 0, 2)
        layout.Controls.Add(views, 1, 1)
        Controls.Add(layout)
        AppTheme.Apply(Me)
        resultLabel.Font = New Font("Segoe UI", 16, FontStyle.Bold)
        machineLabel.Font = New Font("Segoe UI", 10, FontStyle.Bold)
        simLabel.Font = New Font("Segoe UI", 9, FontStyle.Bold)
        summaryTools.Font = New Font("Segoe UI", 10, FontStyle.Regular)
        summaryFlat.Font = New Font("Segoe UI", 18, FontStyle.Bold)
        summaryVerdict.Font = New Font("Segoe UI", 10, FontStyle.Bold)
        canvas3D.BackColor = Color.White
        flatCanvas.BackColor = Color.White
        ' AppTheme seab tabelile terve rea valiku; sisestuseks on vaja lahtri valikut.
        flangeGrid.SelectionMode = DataGridViewSelectionMode.CellSelect
        flangeGrid.ReadOnly = False
        flangeGrid.Columns("Nr").ReadOnly = True : flangeGrid.Columns("Mahaarv").ReadOnly = True : flangeGrid.Columns("Allikas").ReadOnly = True
        SetRows(New Double() {50, 90, 100, 90, 50})
        AddHandler sideViewButton.Click, Sub()
                                             ShowView("3d")
                                             canvas3D.SetView(0, 0)
                                         End Sub
        AddHandler isoViewButton.Click, Sub()
                                            ShowView("3d")
                                            canvas3D.SetView(-35, 25)
                                        End Sub
        AddHandler simViewButton.Click, Sub() ShowView("sim")
        AddHandler simPrevButton.Click, Sub() StepSimulation(-1)
        AddHandler simNextButton.Click, Sub() StepSimulation(1)
        AddHandler simPlayButton.Click, Sub() PlaySimulation()
        AddHandler simTimer.Tick, Sub() AdvanceSimulation()
        AddHandler FormClosed, Sub() simTimer.Stop()
        AddHandler stepOpenButton.Click, AddressOf OpenStep
        AddHandler stepsBox.ValueChanged, Sub()
                                              If loadingStep OrElse stepModel Is Nothing Then Return
                                              ApplyStepProfile()
                                              RecalculateNow()
                                          End Sub
        AddHandler stepExportButton.Click, AddressOf ExportStepDxf
        AddHandler stepCloseButton.Click, Sub()
                                              CloseStep()
                                              Schedule()
                                          End Sub
        AddHandler addRowButton.Click, Sub()
                                           CloseStep()
                                           AddFlangeRow()
                                       End Sub
        AddHandler removeRowButton.Click, Sub()
                                              CloseStep()
                                              RemoveFlangeRow()
                                          End Sub
        AddHandler flangeGrid.CellValueChanged, Sub(sender, e)
                                                    ' Käsitsi muudetud read ei vasta enam STEP-ile.
                                                    If Not filling AndAlso Not loadingStep AndAlso e.RowIndex >= 0 AndAlso e.ColumnIndex >= 1 AndAlso e.ColumnIndex <= 3 Then CloseStep()
                                                    If Not filling AndAlso e.RowIndex >= 0 AndAlso e.ColumnIndex >= 1 AndAlso e.ColumnIndex <= 3 Then Schedule()
                                                End Sub
        AddHandler flangeGrid.CurrentCellDirtyStateChanged, Sub()
                                                                If flangeGrid.IsCurrentCellDirty AndAlso TypeOf flangeGrid.CurrentCell Is DataGridViewComboBoxCell Then flangeGrid.CommitEdit(DataGridViewDataErrorContexts.Commit)
                                                            End Sub
        AddHandler flangeGrid.DataError, Sub(sender, e) e.ThrowException = False
        AddHandler flangeGrid.CurrentCellChanged, Sub() HighlightCurrent()

        AddHandler materialBox.SelectedIndexChanged, Sub() MaterialChanged()
        AddHandler thicknessBox.TextChanged, Sub() ToolsChanged()
        AddHandler dieBox.SelectedIndexChanged, Sub() PunchesChanged()
        AddHandler punchBox.SelectedIndexChanged, Sub() Schedule()
        AddHandler outerOption.CheckedChanged, Sub() Schedule()
        AddHandler innerOption.CheckedChanged, Sub() Schedule()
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

    ' Read paaridena: pikkus, nurk (miinus = alla), pikkus, nurk, …, viimase ääre pikkus.
    Private Sub SetRows(values As Double())
        filling = True
        Try
            flangeGrid.EndEdit()
            flangeGrid.Rows.Clear()
            For i = 0 To values.Length - 1 Step 2
                Dim hasBend = i < values.Length - 1
                flangeGrid.Rows.Add("", Fmt(values(i)), If(hasBend, Fmt(Math.Abs(values(i + 1))), "90"), If(hasBend AndAlso values(i + 1) < 0, "Alla", "Üles"), "", "")
            Next
            StyleRows()
        Finally
            filling = False
        End Try
        Schedule()
    End Sub

    Private Sub AddFlangeRow()
        filling = True
        Try
            flangeGrid.EndEdit()
            flangeGrid.Rows.Add("", "50", "90", "Üles", "", "")
            StyleRows()
            flangeGrid.CurrentCell = flangeGrid.Rows(flangeGrid.Rows.Count - 1).Cells("Pikkus")
        Finally
            filling = False
        End Try
        Schedule()
    End Sub

    Private Sub RemoveFlangeRow()
        If flangeGrid.Rows.Count <= 2 Then Return
        filling = True
        Try
            flangeGrid.EndEdit()
            flangeGrid.Rows.RemoveAt(flangeGrid.Rows.Count - 1)
            StyleRows()
        Finally
            filling = False
        End Try
        Schedule()
    End Sub

    ' Numbrid ja viimase rea painde lahtrid (hallid, ei kasutata).
    Private Sub StyleRows()
        For i = 0 To flangeGrid.Rows.Count - 1
            Dim lastRow = i = flangeGrid.Rows.Count - 1
            Dim gridRow = flangeGrid.Rows(i)
            gridRow.Cells("Nr").Value = (i + 1).ToString(CultureInfo.InvariantCulture)
            gridRow.Cells("Nurk").ReadOnly = lastRow
            gridRow.Cells("Suund").ReadOnly = lastRow
            gridRow.Cells("Nurk").Style.BackColor = If(lastRow, Color.Gainsboro, Color.Empty)
            gridRow.Cells("Nurk").Style.ForeColor = If(lastRow, Color.Gainsboro, Color.Empty)
            gridRow.Cells("Suund").Style.BackColor = If(lastRow, Color.Gainsboro, Color.Empty)
            gridRow.Cells("Suund").Style.ForeColor = If(lastRow, Color.Gainsboro, Color.Empty)
        Next
    End Sub

    Private Shared Function CellText(gridRow As DataGridViewRow, columnName As String) As String
        Dim value = gridRow.Cells(columnName).Value
        Return If(value Is Nothing, "", value.ToString().Trim())
    End Function

    Private Function ReadFlanges() As List(Of BendFlange)
        Dim flanges As New List(Of BendFlange)
        For i = 0 To flangeGrid.Rows.Count - 1
            Dim gridRow = flangeGrid.Rows(i)
            Dim lengthText = CellText(gridRow, "Pikkus")
            If lengthText = "" Then Throw New FormatException("Rida " & (i + 1).ToString(CultureInfo.InvariantCulture) & ": sisesta ääre pikkus.")
            Dim flange As New BendFlange With {.Length = BendCalculator.ParseNumber(lengthText)}
            If i < flangeGrid.Rows.Count - 1 Then
                Dim angleText = CellText(gridRow, "Nurk")
                If angleText <> "" Then flange.BendAngle = BendCalculator.ParseNumber(angleText)
                flange.Up = CellText(gridRow, "Suund") <> "Alla"
            End If
            flanges.Add(flange)
        Next
        Return flanges
    End Function

    ' Valitud rea paine tõstetakse 3D-vaates ja lahtilõikes esile.
    Private Sub HighlightCurrent()
        Dim index = If(flangeGrid.CurrentCell Is Nothing, -1, flangeGrid.CurrentCell.RowIndex)
        If index >= flangeGrid.Rows.Count - 1 Then index = flangeGrid.Rows.Count - 2
        canvas3D.Highlight(index)
        flatCanvas.Highlight(index)
    End Sub

    Private Sub ShowRowResults(result As FlatResult)
        filling = True
        Try
            For i = 0 To flangeGrid.Rows.Count - 1
                Dim hasBend = result IsNot Nothing AndAlso i < result.Bends.Length
                flangeGrid.Rows(i).Cells("Mahaarv").Value = If(hasBend, result.Bends(i).Deduction.ToString("0.00", CultureInfo.CurrentCulture), "")
                flangeGrid.Rows(i).Cells("Allikas").Value = If(hasBend, BendCalculator.SourceText(result.Bends(i).Source), "")
                flangeGrid.Rows(i).Cells("Allikas").ToolTipText = If(hasBend, result.Bends(i).Detail, "")
            Next
        Finally
            filling = False
        End Try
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
            If stepModel IsNot Nothing AndAlso Not stepIsProfile Then
                ShowStepGeneral(setup)
                Return
            End If
            Dim flanges = ReadFlanges()
            Dim problem = BendCalculator.Validate(flanges, setup)
            If problem IsNot Nothing Then
                ShowProblem(problem)
                Return
            End If
            Dim mode = If(innerOption.Checked, DimensionMode.Inner, DimensionMode.Outer)
            current = BendCalculator.Calculate(flanges, mode, setup, verified)
            currentSetup = setup
            currentFlanges = flanges
            resultLabel.Text = "Pinnalaotus: " & current.FlatLength.ToString("0.00", CultureInfo.CurrentCulture) & " mm"
            resultLabel.ForeColor = If(current.Value.Source = BendSource.Formula, Color.DarkOrange, ForeColor)
            Dim tableFlat = current.OuterSegments.Sum() - current.TableValues.Sum(Function(b) b.Deduction)
            Dim usesVerified = current.Bends.Any(Function(b) b.Source = BendSource.VerifiedPart OrElse b.Source = BendSource.VerifiedRecords OrElse b.Source = BendSource.VerifiedCorrected)
            detailLabel.Text = "Mahaarvamine kokku " & current.Bends.Sum(Function(b) b.Deduction).ToString("0.00", CultureInfo.CurrentCulture) & " mm (" & current.BendCount.ToString() & " painet; iga painde väärtus ja allikas on tabelis)" & Environment.NewLine &
                "Siseraadius ≈ " & Fmt(current.InnerRadius) & " mm" & If(Double.IsNaN(current.TonsPerMetre), "", "; jõud ≈ " & current.TonsPerMetre.ToString("0", CultureInfo.CurrentCulture) & " t meetri kohta") &
                If(usesVerified, Environment.NewLine & "Tabeli järgi oleks pinnalaotus " & tableFlat.ToString("0.00", CultureInfo.CurrentCulture) & " mm", "") & Environment.NewLine &
                "Välismõõdud: " & String.Join(" + ", current.OuterSegments.Select(AddressOf Fmt)) & " mm" & Environment.NewLine &
                "Painde jooned: " & String.Join("; ", current.BendLines.Select(Function(x) x.ToString("0.00", CultureInfo.CurrentCulture))) & " mm"
            ' Detaili laius = painde pikkus: kas 320 t ja 4100 mm on piisav.
            Dim verdict = BendCalculator.CheckMachine(current, setup, CDbl(partWidthBox.Value))
            machineLabel.Text = verdict.Summary
            machineLabel.ForeColor = If(verdict.CanBend, Color.ForestGreen, Color.Firebrick)
            ShowSummary(setup, "PL = " & current.FlatLength.ToString("0.00", CultureInfo.CurrentCulture) & " mm", verdict.Summary, verdict.CanBend,
                current.BendCount.ToString() & " painet, mahaarvamine kokku " & current.Bends.Sum(Function(b) b.Deduction).ToString("0.00", CultureInfo.CurrentCulture) & " mm; välismõõdud " & String.Join(" + ", current.OuterSegments.Select(AddressOf Fmt)) & " mm")
            canvas3D.SetEmptyMessage(Nothing)
            warningLabel.Text = String.Join(Environment.NewLine, verdict.Problems.Select(Function(w) "✖ " & w).Concat(verdict.Notes.Concat(current.Warnings).Select(Function(w) "⚠ " & w)))
            ShowRowResults(current)
            canvas3D.Display(BendGeometry.BuildMesh(BendGeometry.BuildProfile(current), CDbl(partWidthBox.Value)))
            flatCanvas.Display(current, CDbl(partWidthBox.Value))
            HighlightCurrent()
            Simulate(setup)
            ShowStepProfilePattern(setup)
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
        machineLabel.Text = ""
        detailLabel.Text = message
        warningLabel.Text = ""
        ShowRowResults(Nothing)
        canvas3D.Display(Nothing)
        flatCanvas.Display(Nothing, 0)
        ClearSimulation("")
        summaryTools.Text = "" : summaryFlat.Text = "" : summaryBends.Text = ""
        summaryVerdict.Text = message
        summaryVerdict.ForeColor = Color.DarkOrange
    End Sub

    Private Sub ShowSummary(setup As BendSetup, flatText As String, verdictText As String, canBend As Boolean, bendText As String)
        summaryTools.Text = "Tööriistad: matriits " & setup.Die.ToString().Trim() & ",  tempel " & setup.Punch.ToString().Trim() & "    Materjal: " & setup.Material.Name & " " & Fmt(setup.Thickness) & " mm"
        summaryFlat.Text = flatText
        summaryVerdict.Text = verdictText
        summaryVerdict.ForeColor = If(canBend, Color.ForestGreen, Color.Firebrick)
        summaryBends.Text = bendText
    End Sub

    Private Sub ShowManualInput(visible As Boolean)
        For Each item In manualControls
            item.Visible = visible
        Next
    End Sub

    ' ---- STEP: 3D-mudelist lahtilaotus (DxfSorter.Core/Step; kontroll StepRegression) ----

    Private Sub OpenStep(sender As Object, e As EventArgs)
        Dim fileName As String
        Using dialog As New OpenFileDialog With {.Title = "Ava STEP-fail", .Filter = "STEP (*.step;*.stp)|*.step;*.stp|Kõik failid (*.*)|*.*"}
            If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
            fileName = dialog.FileName
        End Using
        Try
            Cursor = Cursors.WaitCursor
            Dim model = SheetMetalModel.Load(fileName)
            stepModel = model
            stepName = System.IO.Path.GetFileNameWithoutExtension(fileName)
            stepShop = Nothing
            nameBox.Text = stepName
            stepCloseButton.Enabled = True
            Dim rolledBend = model.Bends.FirstOrDefault(Function(b) b.IsRolled)
            loadingStep = True
            Try
                stepsRow.Visible = rolledBend IsNot Nothing
                If rolledBend IsNot Nothing Then stepsBox.Value = Math.Min(stepsBox.Maximum, Math.Max(stepsBox.Minimum, StepBending.DefaultRolledSteps(rolledBend.Angle, rolledBend.InnerRadius, model.Thickness)))
                thicknessBox.Text = Math.Round(model.Thickness, 2).ToString("0.##", CultureInfo.CurrentCulture)
            Finally
                loadingStep = False
            End Try
            ApplyStepProfile()
            RecalculateNow()
        Catch ex As SheetMetalException
            CloseStep()
            MessageBox.Show(Me, "Seda STEP-faili ei saa lehtmetallina lahti laotada:" & Environment.NewLine & ex.Message, "Painde kontroll", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Schedule()
        Catch ex As Exception
            CloseStep()
            Diagnostics.ShowError(Me, "STEP-faili avamine", ex, fileName)
            Schedule()
        Finally
            Cursor = Cursors.Default
        End Try
    End Sub

    ' Valtsitud osa sammude arv (kõigile suure raadiusega osadele sama).
    Private Function RolledSteps() As Func(Of Double, Double, Integer)
        Dim count = CInt(stepsBox.Value)
        Return Function(angle, radius) count
    End Function

    ' STEP → äärte tabel (kui detail on profiil) või üldise lahtilaotuse režiim. Kutsutakse ka sammude arvu muutmisel.
    Private Sub ApplyStepProfile()
        If stepModel Is Nothing Then Return
        Dim reason As String = Nothing
        Dim profile = Unfolder.TryProfile(stepModel, reason, RolledSteps())
        stepIsProfile = profile IsNot Nothing
        stepRolledProfile = stepIsProfile AndAlso profile.RolledBends > 0
        loadingStep = True
        Try
            If stepIsProfile Then
                ' Profiil: ääred lähevad tabelisse välismõõtudena ja arvutus käib nagu käsitsi sisestusel.
                outerOption.Checked = True
                Dim values As New List(Of Double)
                For i = 0 To profile.Flanges.Count - 1
                    values.Add(Math.Round(profile.Flanges(i).Length, 2))
                    If i < profile.Flanges.Count - 1 Then values.Add(Math.Round(profile.Flanges(i).BendAngle, 2) * If(profile.Flanges(i).Up, 1, -1))
                Next
                SetRows(values.ToArray())
                partWidthBox.Value = CDec(Math.Min(Math.Max(Math.Round(profile.Width, 1), CDbl(partWidthBox.Minimum)), CDbl(partWidthBox.Maximum)))
                stepLabel.Text = "STEP: " & stepName & " — " & (profile.Flanges.Count - 1).ToString() & " painet, paksus " & Fmt(stepModel.Thickness) & " mm. Ääred on tabelisse pandud automaatselt." &
                    If(profile.IsConstantSection, "", " Detailil on avad või väljalõiked: tegelik kontuur on lahtilaotuse pildil ja STEP-i DXF-is.") &
                    If(profile.Warnings.Count > 0, Environment.NewLine & String.Join(Environment.NewLine, profile.Warnings.Distinct()), "")
            Else
                stepLabel.Text = "STEP: " & stepName & " — üldine lahtilaotus (" & reason & "), paksus " & Fmt(stepModel.Thickness) & " mm. Äärte tabelit ja simulatsiooni selle detaili jaoks ei kasutata; tulemus on pildi all."
            End If
        Finally
            loadingStep = False
        End Try
        ShowManualInput(stepIsProfile)
    End Sub

    Private Sub CloseStep()
        If stepModel Is Nothing AndAlso stepShop Is Nothing Then Return
        stepModel = Nothing
        stepShop = Nothing
        stepIsProfile = False
        stepRolledProfile = False
        stepsRow.Visible = False
        stepLabel.Text = ""
        stepExportButton.Enabled = False
        stepCloseButton.Enabled = False
        ShowManualInput(True)
        canvas3D.SetEmptyMessage(Nothing)
        flatCanvas.DisplayPattern(Nothing)
    End Sub

    ' Profiildetail: äärte arvutuse kõrvale tegelik kontuur (avad, väljalõiked) samade mahaarvamistega.
    Private Sub ShowStepProfilePattern(setup As BendSetup)
        If stepModel Is Nothing Then Return
        Try
            stepShop = StepBending.ShopPattern(stepModel, setup, verified, RolledSteps())
            flatCanvas.DisplayPattern(stepShop.Pattern)
            stepExportButton.Enabled = True
        Catch ex As Exception
            stepShop = Nothing
            stepExportButton.Enabled = False
            flatCanvas.DisplayPattern(Nothing)
            Diagnostics.Record("Painde kontroll: STEP-i lahtilaotus", ex)
        End Try
    End Sub

    ' Mitteprofiil (painded eri suundades või valtsitud osa): lahtilaotus ja iga painde pingi kontroll ilma äärte tabelita.
    Private Sub ShowStepGeneral(setup As BendSetup)
        stepExportButton.Enabled = False
        If setup.Material Is Nothing OrElse setup.Die Is Nothing OrElse setup.Punch Is Nothing OrElse Not (setup.Thickness > 0) Then
            ShowProblem("Vali materjal, paksus, matriits ja tempel.")
            Return
        End If
        stepShop = StepBending.ShopPattern(stepModel, setup, verified, RolledSteps())
        currentSetup = setup
        Dim pattern = stepShop.Pattern
        Dim sizeText = pattern.Width.ToString("0.00", CultureInfo.CurrentCulture) & " × " & pattern.Height.ToString("0.00", CultureInfo.CurrentCulture) & " mm"
        Dim flatText = If(Double.IsNaN(stepShop.FlatLength), "Lahtilaotus " & sizeText,
            "PL = " & stepShop.FlatLength.ToString("0.00", CultureInfo.CurrentCulture) & " mm   (laius " & stepShop.AlongLength.ToString("0.00", CultureInfo.CurrentCulture) & " mm)")
        resultLabel.Text = flatText
        resultLabel.ForeColor = ForeColor
        If stepShop.CanBend Then
            machineLabel.Text = "Pink 320 t / 4100 mm: saab painutada" & If(Double.IsNaN(stepShop.MaxTons), "", " (suurim paine ≈ " & stepShop.MaxTons.ToString("0", CultureInfo.CurrentCulture) & " t)")
            machineLabel.ForeColor = Color.ForestGreen
        Else
            machineLabel.Text = "EI SAA PAINUTADA: " & stepShop.Problems.Count.ToString() & " probleem(i), vt allpool"
            machineLabel.ForeColor = Color.Firebrick
        End If
        Dim lines As New List(Of String)
        For i = 0 To stepShop.Bends.Count - 1
            Dim bend = stepShop.Bends(i)
            lines.Add("Paine " & (i + 1).ToString() & ": " & Fmt(bend.Angle) & "° " & If(bend.Up, "üles", "alla") & ", r " & Fmt(bend.Radius) & ", pikkus " & bend.Length.ToString("0.#", CultureInfo.CurrentCulture) & " mm" &
                If(bend.IsRolled AndAlso bend.Steps <= 1, ", valtsitud", If(bend.Steps > 1, ", " & bend.Steps.ToString() & " sammu à " & Fmt(bend.Angle / bend.Steps) & "°", "") & ", mahaarv. " & bend.Deduction.ToString("0.00", CultureInfo.CurrentCulture) & " (" & bend.Source & ")" & If(Double.IsNaN(bend.RequiredTons), "", ", ≈ " & bend.RequiredTons.ToString("0", CultureInfo.CurrentCulture) & " t")))
        Next
        detailLabel.Text = String.Join(Environment.NewLine, lines)
        warningLabel.Text = String.Join(Environment.NewLine, stepShop.Problems.Select(Function(w) "✖ " & w).Concat(stepShop.Notes.Select(Function(w) "⚠ " & w)))
        ShowSummary(setup, flatText, machineLabel.Text & If(stepShop.Problems.Count > 0, ": " & stepShop.Problems(0), ""), stepShop.CanBend, String.Join(Environment.NewLine, lines))
        ShowRowResults(Nothing)
        canvas3D.SetEmptyMessage("STEP-i üldise lahtilaotuse korral 3D-vaadet ei ole. Tulemus on all: tööriistad, PL ja painded.")
        canvas3D.Display(Nothing)
        flatCanvas.DisplayPattern(pattern)
        ClearSimulation("Simulatsioon töötab profiildetailil (kõik painded paralleelsed).")
        stepExportButton.Enabled = True
    End Sub

    Private Sub ExportStepDxf(sender As Object, e As EventArgs)
        If stepShop Is Nothing OrElse stepShop.Pattern Is Nothing Then Return
        Try
            Using dialog As New FolderBrowserDialog With {.Description = "Vali kaust STEP-i lahtilaotuse DXF-i jaoks", .UseDescriptionForTitle = True}
                If lastFolder IsNot Nothing Then dialog.SelectedPath = lastFolder
                If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
                lastFolder = dialog.SelectedPath
            End Using
            Using operation = Diagnostics.BeginOperation("Painde kontroll: STEP-i DXF", "Kaust=" & lastFolder)
                Dim written = StepFlatExport.Export(stepShop.Pattern, lastFolder, If(String.IsNullOrWhiteSpace(nameBox.Text), stepName, nameBox.Text))
                operation.Complete("Fail=" & written & Environment.NewLine & "Painded=" & stepShop.Bends.Count.ToString() & Environment.NewLine & "Mõõt=" & Fmt(stepShop.Pattern.Width) & "x" & Fmt(stepShop.Pattern.Height))
                MessageBox.Show(Me, "Salvestatud:" & Environment.NewLine & written, "Painde kontroll", MessageBoxButtons.OK, MessageBoxIcon.Information)
            End Using
        Catch ex As Exception
            Diagnostics.ShowError(Me, "STEP-i lahtilaotuse DXF-i salvestamine", ex, lastFolder)
        End Try
    End Sub

    ' ---- Simulatsioon: painutusjärjekord ja kokkupõrked tööriistadega (DxfSorter.Core/Bending/BendSimulation) ----

    Private Sub ClearSimulation(message As String)
        simTimer.Stop()
        simPlayButton.Text = "▶ Esita"
        simPlan = Nothing
        simTools = Nothing
        simLabel.Text = message
        simLabel.ForeColor = Color.Gray
        simCanvas.Display(Nothing, message)
    End Sub

    Private Sub Simulate(setup As BendSetup)
        Try
            If current.BendCount = 0 Then
                ClearSimulation("")
                Return
            End If
            If stepRolledProfile Then
                ClearSimulation("Simulatsiooni ei tehta, kui suure raadiusega osa on jagatud sammudeks.")
                Return
            End If
            If current.BendCount > BendSimulation.MaxBends Then
                ClearSimulation("Simulatsioon: kuni " & BendSimulation.MaxBends.ToString() & " painet.")
                Return
            End If
            If toolContours Is Nothing Then toolContours = BendTools.LoadEmbedded()
            If toolContours.FindDie(setup.Die.Name) Is Nothing OrElse toolContours.FindPunch(setup.Punch.Name) Is Nothing Then
                ' Oma kaustast laetud tööriist: kontuur võetakse samast kaustast.
                If Directory.Exists(userFolder) Then toolContours = BendTools.LoadFolder(userFolder)
            End If
            If toolContours.FindDie(setup.Die.Name) Is Nothing OrElse toolContours.FindPunch(setup.Punch.Name) Is Nothing Then
                ClearSimulation("Simulatsioon: selle tööriista kontuuri ei ole andmetes.")
                Return
            End If
            simTimer.Stop()
            simPlayButton.Text = "▶ Esita"
            simTools = toolContours.ToolSet(setup.Die.Name, setup.Punch.Name)
            simPlan = BendSimulation.FindOrder(current, simTools)
            If simPlan.Feasible Then
                Dim moves = New List(Of String)
                If simPlan.Flips > 0 Then moves.Add(simPlan.Flips.ToString() & " ümberpööramist")
                If simPlan.Turns > 0 Then moves.Add(simPlan.Turns.ToString() & " otsa vahetust")
                simLabel.Text = "Painutusjärjekord: " & String.Join(" → ", simPlan.Order.Select(Function(b) (b + 1).ToString())) & If(moves.Count > 0, " (" & String.Join(", ", moves) & ")", "") & " — kokkupõrkeid ei ole."
                simLabel.ForeColor = Color.ForestGreen
                simIndex = simPlan.Steps.Count - 1
                simFraction = 1
            Else
                simLabel.Text = "EI SAA PAINUTADA (simulatsioon): " & simPlan.Message
                simLabel.ForeColor = Color.Firebrick
                simIndex = simPlan.Steps.Count
                simFraction = 1
            End If
            DrawSimulation()
        Catch ex As Exception
            ClearSimulation("Simulatsiooni ei saanud teha: " & ex.Message)
            Diagnostics.Record("Painde kontroll: simulatsioon", ex)
        End Try
    End Sub

    Private Sub DrawSimulation()
        If simPlan Is Nothing OrElse simTools Is Nothing OrElse current Is Nothing Then Return
        Try
            Dim total = simPlan.Steps.Count
            If simIndex >= total AndAlso simPlan.Failures.Count > 0 Then
                ' Teostamatu: näita esimest paindet, mida teha ei saa, kokkupõrke nurga juures.
                Dim failure = simPlan.Failures(0)
                Dim order = simPlan.Order.Concat(New Integer() {failure.BendIndex}).Concat(Enumerable.Range(0, current.BendCount).Where(Function(b) b <> failure.BendIndex AndAlso Not simPlan.Order.Contains(b))).ToList()
                Dim full = Math.Max(current.Angles(failure.BendIndex), 0.001)
                Dim view = BendSimulation.Frame(current, simTools, order, simPlan.Order.Length, Math.Min(Math.Max(failure.Angle, 0) / full, 1))
                simCanvas.Display(view, failure.Text)
                Return
            End If
            If total = 0 Then
                simCanvas.Display(Nothing, simPlan.Message)
                Return
            End If
            Dim index = Math.Min(Math.Max(simIndex, 0), total - 1)
            Dim planned = simPlan.Steps(index)
            Dim stepText = "Samm " & (index + 1).ToString() & "/" & total.ToString() & ": paine " & (planned.BendIndex + 1).ToString() & ", " & Fmt(planned.Angle * simFraction) & "° / " & Fmt(planned.Angle) & "°, tagapiire " & planned.GaugeDistance.ToString("0.0", CultureInfo.CurrentCulture) & " mm" &
                If(planned.FlipNeeded, " — enne pööra detail ümber", "") & If(planned.TurnNeeded, " — enne vaheta otsad", "")
            simCanvas.Display(BendSimulation.Frame(current, simTools, simPlan, index, simFraction), stepText)
            canvas3D.Highlight(planned.BendIndex)
            flatCanvas.Highlight(planned.BendIndex)
        Catch ex As Exception
            simCanvas.Display(Nothing, "Simulatsiooni kaadrit ei saanud joonistada: " & ex.Message)
        End Try
    End Sub

    ' Parema ülemise ala vaade: "3d", "sim" või "sketch".
    Private Sub ShowView(mode As String)
        simCanvas.Visible = mode = "sim"
        sketchCanvas.Visible = mode = "sketch"
        canvas3D.Visible = mode = "3d"
        simPanel.Visible = mode = "sim"
        sketchPanel.Visible = mode = "sketch"
        If mode <> "sim" Then
            simTimer.Stop()
            simPlayButton.Text = "▶ Esita"
        Else
            DrawSimulation()
        End If
        If mode = "sketch" Then sketchCanvas.Focus()
    End Sub

    ' Visand → äärte tabel: kuju ja nurgad joonisest, mõõdud kirjutab kasutaja tabelis üle.
    Private Sub FinishSketch()
        Dim flanges = BendSketch.ToFlanges(sketchCanvas.PointsMm())
        If flanges.Count < 2 Then
            MessageBox.Show(Me, "Joonista vähemalt kaks äärt: klõpsa iga nurga kohta ja lõpeta topeltklõpsuga.", "Painde kontroll", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        CloseStep()
        Dim values As New List(Of Double)
        For i = 0 To flanges.Count - 1
            values.Add(flanges(i).Length)
            If i < flanges.Count - 1 Then values.Add(flanges(i).BendAngle * If(flanges(i).Up, 1, -1))
        Next
        outerOption.Checked = True
        SetRows(values.ToArray())
        ShowView("3d")
        canvas3D.SetView(0, 0)
        RecalculateNow()
        If flangeGrid.Rows.Count > 0 Then
            flangeGrid.CurrentCell = flangeGrid.Rows(0).Cells("Pikkus")
            flangeGrid.Focus()
        End If
    End Sub

    Private Sub StepSimulation(delta As Integer)
        If simPlan Is Nothing OrElse simPlan.Steps.Count = 0 Then Return
        simTimer.Stop()
        simPlayButton.Text = "▶ Esita"
        Dim last = simPlan.Steps.Count - If(simPlan.Feasible, 1, 0)
        simIndex = Math.Min(Math.Max(simIndex + delta, 0), last)
        simFraction = 1
        DrawSimulation()
    End Sub

    Private Sub PlaySimulation()
        If simPlan Is Nothing OrElse simPlan.Steps.Count = 0 Then Return
        If simTimer.Enabled Then
            simTimer.Stop()
            simPlayButton.Text = "▶ Esita"
            Return
        End If
        simIndex = 0
        simFraction = 0
        simPlayButton.Text = "■ Peata"
        simTimer.Start()
        DrawSimulation()
    End Sub

    Private Sub AdvanceSimulation()
        If simPlan Is Nothing OrElse simPlan.Steps.Count = 0 Then
            simTimer.Stop()
            Return
        End If
        simFraction += 0.04
        If simFraction >= 1.3 Then
            ' Lühike paus lõppnurgas, siis järgmine samm.
            If simIndex >= simPlan.Steps.Count - 1 Then
                simFraction = 1
                simTimer.Stop()
                simPlayButton.Text = "▶ Esita"
                If Not simPlan.Feasible Then simIndex = simPlan.Steps.Count
            Else
                simIndex += 1
                simFraction = 0
            End If
        End If
        Dim shown = simFraction
        simFraction = Math.Min(simFraction, 1)
        DrawSimulation()
        simFraction = shown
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
                    "Painded=" & String.Join(" | ", current.Bends.Select(Function(b) Fmt(b.BendAngle) & "° " & Fmt(b.Deduction) & " (" & BendCalculator.SourceText(b.Source) & ")")), "Hoiatused=" & String.Join(" | ", current.Warnings)}))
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
                    .Mode = If(innerOption.Checked, DimensionMode.Inner, DimensionMode.Outer), .Segments = currentFlanges.Select(Function(f) f.Length).ToArray(),
                    .Angles = Enumerable.Range(0, currentFlanges.Count - 1).Select(Function(i) If(currentFlanges(i).Up, 1, -1) * currentFlanges(i).BendAngle).ToArray(),
                    .FlatLength = CDbl(flatBox.Value), .Who = whoBox.Text, .Note = noteBox.Text}
                Dim fileName = Path.Combine(userFolder, VerifiedBends.FileName)
                VerifiedBends.Append(fileName, record)
                Diagnostics.EventInfo("Painde kinnitus lisatud", VerifiedBends.FormatLine(record) & Environment.NewLine & "Tabeli järgi pinnalaotus=" & Fmt(current.OuterSegments.Sum() - current.TableValues.Sum(Function(b) b.Deduction)), fileName)
                verified = VerifiedBends.Load(fileName)
                sourceLabel.Text = "Tabelid: " & bystronic.Origin & Environment.NewLine & "Kinnitused: " & verified.Records.Count.ToString() & " (" & fileName & ")"
                RecalculateNow()
            Catch ex As Exception
                Diagnostics.ShowError(Me, "Kinnituse salvestamine", ex)
            End Try
        End Using
    End Sub
End Class
