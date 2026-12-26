Imports System.Diagnostics
Imports System.Drawing
Imports System.IO
Imports System.Text
Imports System.Text.Json
Imports System.Threading.Tasks
Imports System.Windows.Forms

Public Class DrawingCleanerForm
    Inherits Form
    Private ReadOnly files As New List(Of String)
    Private plans As New List(Of DxfSorter.CleaningPlan)
    Private ReadOnly failures As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
    ' Puhastatava faili algfail (DWG enne teisendust): aruandesse.
    Private ReadOnly sources As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
    Private ReadOnly destination As New TextBox With {.ReadOnly = True, .Dock = DockStyle.Fill}
    Private ReadOnly selectFolder As New Button With {.Text = "Vali kaust…", .AutoSize = True}
    Private ReadOnly analyzeButton As New Button With {.Text = "Analüüsi valikuid", .AutoSize = True, .Enabled = False}
    Private ReadOnly exportButton As New Button With {.Text = "Salvesta puhtad DXF-id", .AutoSize = True, .Enabled = False, .Tag = "primary"}
    Private ReadOnly dimensionButton As New Button With {.Text = "Lisa mõõdud…", .AutoSize = True}
    ''' <summary>Ava joonis tööülesandes Mõõdumeister (tee võib puududa).</summary>
    Friend Event DimensionsRequested(path As String)
    Private ReadOnly previewButton As New Button With {.Text = "Vaata ja mõõda…", .AutoSize = True, .Enabled = False}
    ' 1.13.12: kõik analüüsitud joonised üheks PDF-iks või printerisse (iga joonis omal lehel).
    Private ReadOnly outputButton As New Button With {.Text = "PDF / print ▾", .AutoSize = True, .Enabled = False}
    Private ReadOnly outputMenu As New ContextMenuStrip()
    ' 1.13.11 (ABVieweri 1. etapp): joonetüübi järgi eemaldus, kasutamata kirjed, tekstiotsing kõigist avatud joonistest.
    Private ReadOnly purgeOption As New CheckBox With {.Text = "Eemalda kasutamata kihid, plokid ja stiilid", .AutoSize = True}
    Private ReadOnly linetypes As New CheckedListBox With {.Dock = DockStyle.Fill, .CheckOnClick = True}
    Private ReadOnly searchBox As New TextBox With {.Width = 200, .PlaceholderText = "Otsi teksti joonistest", .Anchor = AnchorStyles.Left}
    Private ReadOnly searchButton As New Button With {.Text = "Otsi", .AutoSize = True, .Enabled = False}
    Private ReadOnly sourceScenes As New Dictionary(Of String, DxfSorter.DrawingScene)(StringComparer.OrdinalIgnoreCase)
    Private ReadOnly openFolderButton As New Button With {.Text = "Ava kaust", .AutoSize = True, .Enabled = False}
    Private ReadOnly textOption As New CheckBox With {.Text = "Eemalda tekstid", .Checked = True, .AutoSize = True}
    Private ReadOnly dimensionsOption As New CheckBox With {.Text = "Eemalda mõõdud ja viitejooned", .Checked = True, .AutoSize = True}
    Private ReadOnly hatchesOption As New CheckBox With {.Text = "Eemalda viirutused / täited", .AutoSize = True}
    Private ReadOnly duplicatesOption As New CheckBox With {.Text = "Eemalda täpsed duplikaadid", .Checked = True, .AutoSize = True}
    Friend ReadOnly ExportedFiles As New List(Of String)
    Private ReadOnly zeroOption As New CheckBox With {.Text = "Eemalda nullpikkusega sirged", .AutoSize = True}
    ' 1.13.33: SolidWorksi joonis ilma kihtideta (kasutaja 21.12.2026), vt DxfSorter.Core/SheetDecor.vb.
    ' 1.13.45: CAD-i vormistuskihid kihireeglite järgi (DxfSorter.LayerRules): leitud kihid märgitakse kihiloendis, kasutaja saab neid maha võtta.
    Private ReadOnly ruleOption As New CheckBox With {.Text = "Eemalda CAD-i vormistuskihid (mõõdu-, kesk-, varjatud-, viirutus- ja raamikihid nime järgi)", .Checked = True, .AutoSize = True}
    Private ReadOnly ruleLayerNames As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
    Private ReadOnly sheetOption As New CheckBox With {.Text = "Eemalda joonise vormistus (raam, kirjanurk, SW sümbolid, teljed, külgvaade)", .Checked = True, .AutoSize = True}
    ' 1.13.25: väljund nagu käsitsi puhastatud tootmisfailides (DxfSorter.LaserReady). Ei muuda analüüsi, ainult salvestatavat faili.
    Private ReadOnly laserReadyOption As New CheckBox With {.Text = "Laserivalmis väljund (kiht WHITE, nullpunkt nurgas, painded kollase katkendjoonena)", .AutoSize = True}
    Private ReadOnly layers As New CheckedListBox With {.Dock = DockStyle.Fill, .CheckOnClick = True}
    Private ReadOnly grid As New DataGridView With {.Dock = DockStyle.Fill, .ReadOnly = True, .AllowUserToAddRows = False, .AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, .RowHeadersVisible = False}
    Private ReadOnly status As New TextBox With {.Multiline = True, .ReadOnly = True, .Dock = DockStyle.Fill, .ScrollBars = ScrollBars.Vertical}
    Private ReadOnly summary As New Label With {.Text = "Jooniseid pole avatud", .AutoSize = True, .Font = New Font("Segoe UI", 13, FontStyle.Bold)}
    Private busy As Boolean
    ' Laserile (14.12.2026): mitu joonist korraga, mõõtkava kontroll, 1:1 DXF iga detaili kohta (esimene vaheleht).
    Private ReadOnly laserPanel As New LaserPrepPanel()
    Private ReadOnly tabs As New ThemedTabs With {.Dock = DockStyle.Fill}
    Private ReadOnly laserPage As New TabPage("Laserile (mitu joonist)")
    Private ReadOnly cleanPage As New TabPage("Puhasta joonis")

    ''' <summary>NAS-i administraatori valik (NasAccount): Laserile ja/või Puhasta joonis vaheleht.</summary>
    Friend Sub ShowTabs(laser As Boolean, clean As Boolean)
        If Not laser AndAlso Not clean Then laser = True
        wantedTabs = (laser, clean)
        ApplyTabs()
    End Sub

    Private wantedTabs As (Laser As Boolean, Clean As Boolean)? = Nothing

    ' 1.44.1 (Jüri logi 26.12.2026: "Value of '-2147483648' is not valid for 'SplitterWidth'"): õigusi kontrollitakse iga minut ja
    ' vahelehed tehti iga kord uuesti. Teavitusalale peidetud programmis andis vahelehe lisamine vea. Nüüd muudetakse vahelehti ainult
    ' siis, kui valik muutus, ja peidetud aknas oodatakse, kuni see on jälle näha.
    Private Sub ApplyTabs()
        If Not wantedTabs.HasValue Then Return
        Dim wanted = wantedTabs.Value
        If tabs.TabPages.Contains(laserPage) = wanted.Laser AndAlso tabs.TabPages.Contains(cleanPage) = wanted.Clean Then Return
        Dim host = FindForm()
        If tabs.TabPages.Count > 0 AndAlso (host Is Nothing OrElse Not host.Visible OrElse host.WindowState = FormWindowState.Minimized OrElse tabs.Width <= 0) Then Return
        tabs.TabPages.Clear()
        If wanted.Laser Then tabs.TabPages.Add(laserPage)
        If wanted.Clean Then tabs.TabPages.Add(cleanPage)
    End Sub

    Protected Overrides Sub OnVisibleChanged(e As EventArgs)
        MyBase.OnVisibleChanged(e)
        If Visible Then ApplyTabs()
    End Sub
    ''' <summary>„Lisa mõõdud…“ ainult siis, kui kasutajal on Mõõdumeistri õigus.</summary>
    Friend Sub ShowDimensionButton(allowed As Boolean)
        dimensionButton.Visible = allowed
    End Sub
    Private populating As Boolean
    Private exported As Boolean

    Public Sub New()
        AppTheme.Initialize(Me)
        Text = "Jooniste puhastaja"
        Size = New Size(1180, 850)
        MinimumSize = New Size(1000, 750)
        StartPosition = FormStartPosition.CenterParent
        Dim layout As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 8, .Padding = New Padding(14)}
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.Absolute, 0))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.Absolute, 82))
        layout.Controls.Add(AppTheme.Header("Jooniste puhastaja", "Ava joonised, vaata tulemus üle ja salvesta puhtad DXF-id."), 0, 0)
        Dim input As New TableLayoutPanel With {.Dock = DockStyle.Fill, .AutoSize = True, .ColumnCount = 3, .RowCount = 2,
            .Padding = New Padding(12, 8, 12, 8), .Tag = "card"}
        input.ColumnStyles.Add(New ColumnStyle(SizeType.Absolute, 180))
        input.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        input.ColumnStyles.Add(New ColumnStyle(SizeType.Absolute, 150))
        input.Controls.Add(New Label With {.Text = "Tulemuste kaust", .AutoSize = True, .Anchor = AnchorStyles.Left}, 0, 1)
        destination.Anchor = AnchorStyles.Left Or AnchorStyles.Right
        input.Controls.Add(destination, 1, 1)
        input.Controls.Add(selectFolder, 2, 1)
        ' Nähtav lohistamise ala nagu veebis (kasutaja 19.12.2026): klõps avab failivaliku, faili võib lasta lahti kogu vahelehel.
        Dim dropArea As New DropZone("Ava joonised või lohista siia" & Environment.NewLine & "DXF, DWG või kaust", Sub() SelectInputFiles(Me, EventArgs.Empty)) With {
            .Dock = DockStyle.Fill, .Margin = New Padding(3, 8, 3, 2)}
        input.Controls.Add(dropArea, 0, 0)
        input.SetColumnSpan(dropArea, 3)
        layout.Controls.Add(input, 0, 1)
        Dim settings As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 3, .Padding = New Padding(12, 8, 12, 8), .Tag = "card"}
        settings.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 40))
        settings.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 32))
        settings.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 28))
        Dim options As New FlowLayoutPanel With {.Dock = DockStyle.Fill, .FlowDirection = FlowDirection.TopDown, .WrapContents = False, .AutoScroll = True}
        options.Controls.Add(New Label With {.Text = "Eemaldatavad objektid", .AutoSize = True, .Font = New Font("Segoe UI", 11, FontStyle.Bold)})
        options.Controls.AddRange(New Control() {textOption, dimensionsOption, hatchesOption, duplicatesOption, zeroOption, sheetOption, ruleOption, purgeOption})
        options.Controls.Add(New Label With {.Text = "Väljund", .AutoSize = True, .Font = New Font("Segoe UI", 11, FontStyle.Bold), .Margin = New Padding(3, 10, 3, 0)})
        options.Controls.Add(laserReadyOption)
        AddHandler options.SizeChanged, Sub()
                                            Dim available = Math.Max(1, options.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 8)
                                            For Each optionBox In options.Controls.OfType(Of CheckBox)()
                                                optionBox.MaximumSize = New Size(available, 0)
                                            Next
                                        End Sub
        settings.Controls.Add(options, 0, 0)
        Dim layerPanel As New TableLayoutPanel With {.Dock = DockStyle.Fill, .RowCount = 2}
        layerPanel.RowStyles.Add(New RowStyle(SizeType.Absolute, 28))
        layerPanel.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        layerPanel.Controls.Add(New Label With {.Text = "Eemaldatavad kihid", .AutoSize = True, .Font = New Font("Segoe UI", 11, FontStyle.Bold)}, 0, 0)
        layerPanel.Controls.Add(layers, 0, 1)
        settings.Controls.Add(layerPanel, 1, 0)
        Dim linetypePanel As New TableLayoutPanel With {.Dock = DockStyle.Fill, .RowCount = 2}
        linetypePanel.RowStyles.Add(New RowStyle(SizeType.Absolute, 28))
        linetypePanel.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        linetypePanel.Controls.Add(New Label With {.Text = "Eemaldatavad joonetüübid", .AutoSize = True, .Font = New Font("Segoe UI", 11, FontStyle.Bold)}, 0, 0)
        linetypePanel.Controls.Add(linetypes, 0, 1)
        settings.Controls.Add(linetypePanel, 2, 0)
        Dim rulesToggle As New CheckBox With {.Text = "Puhastusreeglid", .Appearance = Appearance.Button,
            .AutoSize = True, .Anchor = AnchorStyles.Left, .Padding = New Padding(8, 3, 8, 3)}
        rulesToggle.AccessibleDescription = "Ava või sule eemaldatavate objektide, kihtide ja joonetüüpide valikud."
        settings.Visible = False
        AddHandler rulesToggle.CheckedChanged, Sub()
                                                  settings.Visible = rulesToggle.Checked
                                                  layout.RowStyles(3).Height = If(settings.Visible, LogicalToDeviceUnits(206), 0)
                                              End Sub
        layout.Controls.Add(rulesToggle, 0, 2)
        layout.Controls.Add(settings, 0, 3)
        layout.Controls.Add(summary, 0, 4)
        For Each column In {"Fail", "Alguses", "Eemaldatakse", "Alles", "Tekstid", "Mõõdud", "Täited", "Duplikaadid", "Kihid", "Joonetüübid", "Nullpikkus", "Lõikepikkus", "Sisselõikeid", "Kontroll"}
            grid.Columns.Add(column, column)
        Next
        grid.Columns(0).FillWeight = 250
        ' 1.13.76: veerg Kontroll värviga (nagu Laserile): Valmis roheline, "Muuda valikuid" kollane, viga punane.
        AddHandler grid.CellFormatting, Sub(sender, e)
                                            If e.RowIndex < 0 OrElse e.ColumnIndex <> grid.Columns.Count - 1 Then Return
                                            Dim value = TryCast(e.Value, String)
                                            If String.IsNullOrEmpty(value) Then Return
                                            StatusCell.Apply(e.CellStyle, If(value = "Valmis", ToastKind.Success, If(value = "Muuda valikuid", ToastKind.Warning, ToastKind.Failure)))
                                        End Sub
        layout.Controls.Add(grid, 0, 5)
        Dim actions As New FlowLayoutPanel With {.Dock = DockStyle.Fill, .AutoSize = True, .WrapContents = True, .Tag = "card",
            .Padding = New Padding(6), .FlowDirection = FlowDirection.RightToLeft}
        actions.Controls.AddRange(New Control() {exportButton, openFolderButton, previewButton, dimensionButton, analyzeButton, outputButton, searchButton, searchBox})
        outputMenu.Items.Add("Salvesta kõik puhastatud joonised PDF-iks…", Nothing, Sub()
                                                                                      Try
                                                                                          Dim saved = ScenePrinter.SavePdf(Me, OutputSheets(), "joonised.pdf", destination.Text)
                                                                                          If saved IsNot Nothing Then
                                                                                              status.Text = $"PDF salvestatud ({plans.Where(Function(item) item.KeptCount > 0).Count()} lehte): {saved}"
                                                                                              UiToast.NotifyFolder(Me, $"PDF salvestatud: {Path.GetFileName(saved)}", Path.GetDirectoryName(saved))
                                                                                          End If
                                                                                      Catch ex As Exception
                                                                                          ShowFailure("PDF-i salvestamine ebaõnnestus", ex)
                                                                                      End Try
                                                                                  End Sub)
        outputMenu.Items.Add("Prindi kõik puhastatud joonised…", Nothing, Sub()
                                                                            Try
                                                                                If ScenePrinter.Print(Me, OutputSheets(), "Lehemeister – joonised") Then status.Text = "Joonised saadeti printerisse."
                                                                            Catch ex As Exception
                                                                                ShowFailure("Printimine ebaõnnestus", ex)
                                                                            End Try
                                                                        End Sub)
        AddHandler outputButton.Click, Sub() outputMenu.Show(outputButton, New Point(0, outputButton.Height))
        layout.Controls.Add(actions, 0, 6)
        layout.Controls.Add(status, 0, 7)
        laserPage.Controls.Add(laserPanel)
        cleanPage.Controls.Add(layout)
        tabs.TabPages.Add(laserPage)
        tabs.TabPages.Add(cleanPage)
        Controls.Add(tabs)
        AppTheme.Apply(Me)
        ' Laserile vahelehel on oma lohistamine (LaserPrepPanel); mujal avab lohistatud DXF/DWG puhastamiseks.
        FileDrop.Enable(Me, {".dxf", ".dwg", ".geo", ".igs", ".iges", ".svg", ".plt", ".hpgl"}, AddressOf OpenInputFiles, folders:=True, feedback:=AddressOf dropArea.Dragging)
        AddHandler openFolderButton.Click, Sub()
                                               If destination.Text = "" OrElse Not Directory.Exists(destination.Text) Then Return
                                               Try
                                                   Process.Start(New ProcessStartInfo(destination.Text) With {.UseShellExecute = True})
                                               Catch ex As Exception When TypeOf ex Is System.ComponentModel.Win32Exception OrElse TypeOf ex Is InvalidOperationException
                                                   ShowFailure("Kausta avamine", ex)
                                               End Try
                                           End Sub
        AddHandler selectFolder.Click, Sub()
                                          Using dialog As New FolderBrowserDialog With {.Description = UiMessage.DialogTitle("Vali puhastatud DXF-failide kaust"), .UseDescriptionForTitle = True}
                                              If dialog.ShowDialog(Me) = DialogResult.OK Then destination.Text = dialog.SelectedPath
                                          End Using
                                      End Sub
        For Each optionControl In {textOption, dimensionsOption, hatchesOption, duplicatesOption, zeroOption, sheetOption, purgeOption}
            AddHandler optionControl.CheckedChanged, Sub() InvalidatePlans()
        Next
        AddHandler layers.ItemCheck, Sub() InvalidatePlans()
        AddHandler ruleOption.CheckedChanged, Sub()
                                                  populating = True
                                                  Try
                                                      For i = 0 To layers.Items.Count - 1
                                                          If ruleLayerNames.Contains(CStr(layers.Items(i))) Then layers.SetItemChecked(i, ruleOption.Checked)
                                                      Next
                                                  Finally
                                                      populating = False
                                                  End Try
                                                  InvalidatePlans()
                                              End Sub
        AddHandler linetypes.ItemCheck, Sub() InvalidatePlans()
        AddHandler searchButton.Click, Async Sub()
                                           Try
                                               Await SearchTextAsync()
                                           Catch ex As Exception
                                               ShowFailure("Tekstiotsing ebaõnnestus", ex)
                                           End Try
                                       End Sub
        AddHandler searchBox.KeyDown, Sub(sender, e)
                                          If e.KeyCode = Keys.Enter Then
                                              e.SuppressKeyPress = True
                                              searchButton.PerformClick()
                                          End If
                                      End Sub
        AddHandler grid.SelectionChanged, Sub() UpdatePreviewButton()
        ' 1.13.80 (kasutaja 22.12.2026): puuduvad mõõdud joonisele; valitud rea joonis või aknas avatud PDF/DXF/DWG.
        AddHandler dimensionButton.Click, Sub()
                                              Dim plan = TryCast(grid.CurrentRow?.Tag, DxfSorter.CleaningPlan)
                                              RaiseEvent DimensionsRequested(plan?.SourcePath)
                                          End Sub
        AddHandler previewButton.Click, Sub()
                                            Try
                                                Dim plan = TryCast(grid.CurrentRow?.Tag, DxfSorter.CleaningPlan)
                                                If plan IsNot Nothing Then
                                                    Using window As New DrawingPreviewForm(plan)
                                                        window.ShowDialog(Me)
                                                    End Using
                                                End If
                                            Catch ex As Exception
                                                ShowFailure("Eelvaate avamine ebaõnnestus", ex)
                                            End Try
                                        End Sub
        AddHandler analyzeButton.Click, Async Sub()
                                            Try
                                                Await AnalyzeFilesAsync(False)
                                            Catch ex As Exception
                                                ShowFailure("Analüüs ebaõnnestus", ex)
                                            End Try
                                        End Sub
        AddHandler exportButton.Click, Async Sub()
                                           Try
                                               Await ExportFilesAsync()
                                           Catch ex As Exception
                                               ShowFailure("Puhastatud DXF-ide salvestamine ebaõnnestus", ex)
                                           End Try
                                       End Sub
        AddHandler FormClosing, Sub(sender, e)
                                    If busy OrElse laserPanel.IsBusy Then
                                        e.Cancel = True
                                        status.Text = "Oota, kuni puhastamine lõpeb."
                                    End If
                                End Sub
    End Sub

    ' Põhiakna sees (14.12.2026): ilma oma raami ja olekuribata, nagu painde kontroll.
    Public Sub UseEmbedded()
        WindowState = FormWindowState.Normal
        TopLevel = False
        FormBorderStyle = FormBorderStyle.None
        Dock = DockStyle.Fill
        MinimumSize = Size.Empty
        For Each strip In Controls.OfType(Of StatusStrip)().ToList()
            strip.Visible = False
        Next
    End Sub

    Public ReadOnly Property IsBusy As Boolean
        Get
            Return busy OrElse laserPanel.IsBusy
        End Get
    End Property

    ' Vaikimisi salvestuskaust: esimese algfaili kaust (DWG korral DWG-faili kaust).
    Private Sub SuggestDestination()
        If destination.Text <> "" OrElse files.Count = 0 Then Return
        Dim folder = Path.GetDirectoryName(Path.GetFullPath(SourceOf(files(0))))
        If Not String.IsNullOrEmpty(folder) AndAlso Directory.Exists(folder) Then destination.Text = folder
    End Sub

    Private Sub ShowFailure(context As String, ex As Exception)
        status.Text = context & ": " & ex.Message
        Diagnostics.ShowError(Me, context, ex, If(TryCast(ex.Data("DxfSorter.SourceFile"), String), If(files.Count = 1, files(0), Nothing)))
    End Sub

    Private Function SourceOf(filename As String) As String
        Dim original As String = Nothing
        Return If(sources.TryGetValue(filename, original), original, filename)
    End Function


    Private Sub InvalidatePlans()
        If populating OrElse busy Then Return
        plans.Clear()
        failures.Clear()
        exportButton.Enabled = False
        exported = False
        grid.Rows.Clear()
        summary.Text = "Valikud muutusid — analüüsi uuesti"
        status.Text = "Enne salvestamist vajuta 'Analüüsi valikuid'."
    End Sub

    Private Sub SetBusy(value As Boolean)
        busy = value
        Diagnostics.EventInfo("Programmi olek", "DrawingCleanerForm; busy=" & value.ToString() & "; faile=" & files.Count.ToString(), eventKind:="state_changed")
        For Each control In New Control() {selectFolder, textOption, dimensionsOption, hatchesOption, duplicatesOption, zeroOption, sheetOption, ruleOption, purgeOption, laserReadyOption, layers, linetypes, searchBox}
            control.Enabled = Not value
        Next
        searchButton.Enabled = Not value AndAlso files.Count > 0
        analyzeButton.Enabled = Not value AndAlso files.Count > 0
        exportButton.Enabled = Not value AndAlso Not exported AndAlso plans.Any(Function(plan) plan.KeptCount > 0)
        UpdatePreviewButton()
        UseWaitCursor = value
    End Sub

    ' Kõik analüüsitud joonised (puhastatud kujul), iga joonis omal lehel.
    Friend Function OutputSheets() As List(Of DxfSorter.PdfSheet)
        Return plans.Where(Function(item) item.KeptCount > 0).Select(Function(item) New DxfSorter.PdfSheet With {.Title = Path.GetFileName(item.SourcePath) & " (puhastatud)", .Scene = item.Scene()}).ToList()
    End Function

    Private Sub UpdatePreviewButton()
        outputButton.Enabled = Not busy AndAlso plans.Any(Function(item) item.KeptCount > 0)
        previewButton.Enabled = Not busy AndAlso TryCast(grid.CurrentRow?.Tag, DxfSorter.CleaningPlan) IsNot Nothing
    End Sub

    Private Sub SelectInputFiles(sender As Object, e As EventArgs)
        ' 1.13.46: ka IGES (DxfSorter.IgesDrawing teisendab DXF-iks).
        Using dialog As New OpenFileDialog With {.Filter = UiMessage.DialogFilter("DXF, DWG, GEO, IGES, SVG ja PLT|*.dxf;*.dwg;*.geo;*.igs;*.iges;*.svg;*.plt;*.hpgl|" & MainForm.CadFilter & "|TruTops GEO (*.geo)|*.geo|IGES (*.igs;*.iges)|*.igs;*.iges"), .Multiselect = True, .CheckFileExists = True}
            If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
            OpenInputFiles(dialog.FileNames)
        End Using
    End Sub

    ' Valitud või aknasse lohistatud joonised (lohistamine nagu veebis, kasutaja 15.12.2026; kaustast DXF/DWG).
    Private Async Sub OpenInputFiles(names As String())
        If busy Then Return
        Try
            Dim chosen = names.SelectMany(Function(item) If(Directory.Exists(item),
                Directory.EnumerateFiles(item).Where(Function(file) file.EndsWith(".dxf", StringComparison.OrdinalIgnoreCase) OrElse file.EndsWith(".dwg", StringComparison.OrdinalIgnoreCase) OrElse DxfSorter.ForeignDrawing.Needs(file)),
                {item})).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            If chosen.Count = 0 Then Return
            ' DWG loetakse puhastajas otse (DwgCleaningInput); DXF samuti otse.
            files.Clear()
            files.AddRange(chosen)
            sources.Clear()
            sourceScenes.Clear()
            For Each filename In chosen : sources(filename) = filename : Next
            SuggestDestination()
            layers.Items.Clear()
            linetypes.Items.Clear()
            Await AnalyzeFilesAsync(True)
        Catch ex As Exception
            ShowFailure("DXF-ide laadimine ebaõnnestus", ex)
        End Try
    End Sub

    Friend Async Function LoadInputAsync(filename As String, Optional originalPath As String = Nothing) As Task
        Try
            files.Clear() : files.Add(filename) : layers.Items.Clear() : linetypes.Items.Clear()
            sources.Clear()
            sourceScenes.Clear()
            sources(filename) = If(originalPath, filename)
            SuggestDestination()
            Await AnalyzeFilesAsync(True)
        Catch ex As Exception
            ShowFailure("Joonise laadimine", ex)
        End Try
    End Function

    Private Function GetOptions() As DxfSorter.CleaningOptions
        Return New DxfSorter.CleaningOptions With {
            .RemoveText = textOption.Checked, .RemoveDimensions = dimensionsOption.Checked,
            .RemoveHatches = hatchesOption.Checked, .RemoveDuplicates = duplicatesOption.Checked,
            .RemoveZeroLengthLines = zeroOption.Checked, .Purge = purgeOption.Checked, .RemoveSheetDecor = sheetOption.Checked,
            .ExcludedLayers = New HashSet(Of String)(layers.CheckedItems.Cast(Of String)(), StringComparer.OrdinalIgnoreCase),
            .ExcludedLinetypes = New HashSet(Of String)(linetypes.CheckedItems.Cast(Of String)(), StringComparer.OrdinalIgnoreCase)
        }
    End Function

    Private Async Function AnalyzeFilesAsync(updateLayers As Boolean) As Task
        If busy Then Return
        Dim inputPaths = files.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(), options = GetOptions()
        ' Kihireeglid ainult uute failide esimesel analüüsil; edasi kehtib kihiloend (reeglite kihid on seal märgitud).
        options.RemoveRuleLayers = updateLayers AndAlso ruleOption.Checked
        plans.Clear()
        failures.Clear()
        exported = False
        grid.Rows.Clear()
        SetBusy(True)
        status.Text = "Analüüsin jooniseid ja kontrollin puhastatud DXF-ide taasavamist…"
        ' Edenemine (kasutaja 15.12.2026: kuni 20 joonist korraga, iga joonis võib võtta sekundi).
        Dim progress As IProgress(Of String) = New Progress(Of String)(Sub(text) status.Text = text)
        Using operation = Diagnostics.BeginOperation("Jooniste puhastamise analüüs", JsonSerializer.Serialize(New With {.files = inputPaths, .options = options}))
            Try
                Dim results = Await Task.Run(Function()
                                                 Dim items As New List(Of (Source As String, Plan As DxfSorter.CleaningPlan, ErrorText As String, Total As DxfSorter.SceneSummary))
                                                 For Each filename In inputPaths
                                                     progress.Report($"Puhastan {items.Count + 1}/{inputPaths.Length}: {Path.GetFileName(filename)}")
                                                     Diagnostics.ObserveFile(filename, "Puhastaja sisend")
                                                     Dim plan As DxfSorter.CleaningPlan = Nothing, errorText As String = Nothing
                                                     Dim total As DxfSorter.SceneSummary = Nothing
                                                     Using fileOperation = Diagnostics.BeginOperation("Ühe faili puhastuse analüüs", filename, filename)
                                                         Try
                                                             plan = DxfSorter.DrawingCleaner.Analyze(filename, options)
                                                             For Each warning In plan.Warnings : Diagnostics.Warn("Puhastaja hoiatus", warning, filename) : Next
                                                             If plan.KeptCount = 0 Then Diagnostics.Problem("Puhastaja tühi tulemus", "Valitud reeglite järel ei jää lõikegeomeetriat. Faili ei salvestata.", filename)
                                                             fileOperation.Complete("Alles=" & plan.KeptCount.ToString() & "; SHA256=" & plan.SourceSha256)
                                                             ' Lõikepikkus ja sisselõiked tabelisse (1.13.11); kui eelvaadet ei saa lugeda, jääb lahter tühjaks.
                                                             If plan.KeptCount > 0 Then
                                                                 Try
                                                                     total = plan.Scene().Summary(contours:=False)
                                                                 Catch ex As Exception When TypeOf ex Is InvalidDataException OrElse TypeOf ex Is IOException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is InvalidOperationException
                                                                     Diagnostics.Warn("Puhastaja lõikepikkus", ex.Message, filename)
                                                                 End Try
                                                             End If
                                                         Catch ex As Exception
                                                             Diagnostics.Record("Puhastaja faili analüüs: " & filename, ex, filename)
                                                             plan = Nothing
                                                             errorText = ex.Message
                                                         End Try
                                                     End Using
                                                     items.Add((filename, plan, errorText, total))
                                                 Next
                                                 Return items
                                             End Function)
                Dim loaded = results.Where(Function(item) item.Plan IsNot Nothing).Select(Function(item) item.Plan).ToList()
                If updateLayers Then
                    populating = True
                    Try
                        layers.Items.Clear()
                        ruleLayerNames.Clear()
                        For Each layer In loaded.SelectMany(Function(plan) plan.RuleLayers) : ruleLayerNames.Add(layer) : Next
                        For Each layer In loaded.SelectMany(Function(plan) plan.Layers).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(Function(name) name)
                            layers.Items.Add(layer, ruleLayerNames.Contains(layer))
                        Next
                        linetypes.Items.Clear()
                        For Each linetype In loaded.SelectMany(Function(plan) plan.Linetypes).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(Function(name) name)
                            linetypes.Items.Add(linetype)
                        Next
                    Finally
                        populating = False
                    End Try
                End If
                plans = loaded
                For Each item In results
                    Dim plan = item.Plan
                    If plan Is Nothing Then
                        failures.Add(item.Source, item.ErrorText)
                        Diagnostics.EventInfo("Puhastaja probleem", item.Source & Environment.NewLine & item.ErrorText)
                        Dim index = grid.Rows.Add(Path.GetFileName(item.Source), Nothing, Nothing, Nothing, Nothing, Nothing, Nothing, Nothing, Nothing, Nothing, Nothing, Nothing, Nothing, item.ErrorText)
                        grid.Rows(index).DefaultCellStyle.ForeColor = AppTheme.ErrorText
                    Else
                        Diagnostics.EventInfo("Puhastaja analüüs", plan.SourcePath & "; alguses=" & plan.OriginalCount.ToString() & "; alles=" & plan.KeptCount.ToString() & Environment.NewLine & String.Join(Environment.NewLine, plan.Warnings))
                        Dim index = grid.Rows.Add(Path.GetFileName(plan.SourcePath), plan.OriginalCount, plan.RemovedCount, plan.KeptCount, plan.Removed("Tekst"), plan.Removed("Mõõdud"), plan.Removed("Täited"), plan.Removed("Duplikaadid"), plan.Removed("Kiht"), plan.Removed("Joonetüüp"), plan.Removed("Nullpikkus"),
                            If(item.Total Is Nothing, Nothing, DxfSorter.DrawingScene.Number(item.Total.CutLength, 1) & If(item.Total.Approximate, " ~", "")),
                            If(item.Total Is Nothing, Nothing, item.Total.Chains.ToString() & If(item.Total.OpenChains > 0, " (lahtisi " & item.Total.OpenChains.ToString() & ")", "")),
                            If(plan.KeptCount > 0, "Valmis", "Muuda valikuid"))
                        grid.Rows(index).Tag = plan
                    End If
                Next
                summary.Text = $"{plans.Count} faili analüüsitud · {failures.Count} veaga · {plans.Sum(Function(plan) plan.RemovedCount)} objekti eemaldatakse"
                summary.ForeColor = If(failures.Count > 0, AppTheme.ErrorText, ForeColor)
                status.Text = "Eelkontroll valmis. Salvestatakse ainult tabelis 'Valmis' failid. " & If(OutputNaming.KeepOriginalName, "Väljund saab algse nime (päises 'Originaalnimi'); kui salvestuskaust on algfaili kaust, lisatakse '_puhas'.", "Väljundnimedele lisatakse '_puhas'.") & Environment.NewLine & String.Join(Environment.NewLine, plans.SelectMany(Function(plan) plan.Warnings).Distinct())
                operation.Complete(JsonSerializer.Serialize(New With {.successful_files = plans.Count, .failed_files = failures.Count, .results = plans.Select(Function(p) New With {.source = p.SourcePath, .source_sha256 = p.SourceSha256, .kept = p.KeptCount, .removed = p.Removed, .warnings = p.Warnings}).ToArray()}))
            Finally
                SetBusy(False)
            End Try
        End Using
    End Function

    ' Tekstiotsing kõigist avatud joonistest (algsed joonised, mitte puhastatud): leidudega read märgitakse ja loetletakse all.
    Private Async Function SearchTextAsync() As Task
        Dim query = searchBox.Text.Trim()
        If busy OrElse files.Count = 0 Then Return
        For Each row As DataGridViewRow In grid.Rows
            ' 1.13.32: tabamuse real on oma taust ja tekst (AppTheme); veaga rea punane tekst (Tag puudub) jääb alles.
            If row.DefaultCellStyle.BackColor <> Color.Empty AndAlso row.Tag IsNot Nothing Then row.DefaultCellStyle.ForeColor = Color.Empty
            row.DefaultCellStyle.BackColor = Color.Empty
        Next
        If query = "" Then
            status.Text = "Kirjuta otsitav tekst (nt detaili number või materjal) ja vajuta Otsi."
            Return
        End If
        Dim inputPaths = files.Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
        SetBusy(True)
        Dim progress As IProgress(Of String) = New Progress(Of String)(Sub(text) status.Text = text)
        Try
            Dim found = Await Task.Run(Function()
                                           Dim result As New List(Of (Source As String, Hits As List(Of String), Problem As String))
                                           For Each filename In inputPaths
                                               progress.Report($"Otsin {result.Count + 1}/{inputPaths.Length}: {Path.GetFileName(filename)}")
                                               Try
                                                   Dim scene As DxfSorter.DrawingScene = Nothing
                                                   SyncLock sourceScenes
                                                       sourceScenes.TryGetValue(filename, scene)
                                                   End SyncLock
                                                   If scene Is Nothing Then
                                                       Dim note As String = Nothing
                                                       scene = DxfSorter.DrawingCleaner.AnalyzeForViewing(filename, note).Scene()
                                                       SyncLock sourceScenes
                                                           sourceScenes(filename) = scene
                                                       End SyncLock
                                                   End If
                                                   result.Add((filename, scene.FindText(query).Select(Function(hit) hit.Value).Distinct().ToList(), Nothing))
                                               Catch ex As Exception When TypeOf ex Is InvalidDataException OrElse TypeOf ex Is IOException OrElse TypeOf ex Is NotSupportedException OrElse TypeOf ex Is UnauthorizedAccessException
                                                   result.Add((filename, New List(Of String), ex.Message))
                                               End Try
                                           Next
                                           Return result
                                       End Function)
            Dim lines As New List(Of String)
            For Each item In found.Where(Function(entry) entry.Hits.Count > 0)
                lines.Add(Path.GetFileName(item.Source) & ": " & String.Join(" | ", item.Hits.Take(6)) & If(item.Hits.Count > 6, " | …", ""))
                For Each row As DataGridViewRow In grid.Rows
                    Dim plan = TryCast(row.Tag, DxfSorter.CleaningPlan)
                    If plan IsNot Nothing AndAlso String.Equals(plan.SourcePath, Path.GetFullPath(item.Source), StringComparison.OrdinalIgnoreCase) Then
                        ' 1.13.32: tumedas vaates oli helekollane taust heleda tekstiga loetamatu.
                        row.DefaultCellStyle.BackColor = AppTheme.HighlightBack
                        row.DefaultCellStyle.ForeColor = AppTheme.HighlightText
                    End If
                Next
            Next
            Dim unread = found.Where(Function(entry) entry.Problem IsNot Nothing).Count()
            status.Text = $"Tekst ""{query}"" leiti {lines.Count} joonisest {found.Count}-st." & If(unread > 0, $" {unread} joonist ei saanud lugeda.", "") & Environment.NewLine & String.Join(Environment.NewLine, lines)
            LastSearchHits = lines.Count
        Finally
            SetBusy(False)
        End Try
    End Function

    Friend LastSearchHits As Integer

    Private Async Function ExportFilesAsync() As Task
        If busy OrElse plans.Count = 0 OrElse exported Then Return
        SuggestDestination()
        If destination.Text = "" Then Throw New InvalidOperationException("Vali kõigepealt salvestuskaust.")
        Dim folder = Path.GetFullPath(destination.Text)
        Dim reportPath = Path.Combine(folder, "puhastuse-aruanne.json")
        Dim options = GetOptions()
        Dim jobs As New List(Of (Plan As DxfSorter.CleaningPlan, Filename As String))
        Dim names As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        For Each plan In plans.Where(Function(item) item.KeptCount > 0)
            Dim suffix = If(laserReadyOption.Checked, "_laser", "_puhas")
            ' 1.13.42: päise valik "Originaalnimi" jätab lisandi ära, aga algfaili (sama kaust, DXF) üle ei kirjutata: siis jääb lisand.
            Dim basename = Path.GetFileNameWithoutExtension(plan.SourcePath)
            If Not OutputNaming.KeepOriginalName OrElse String.Equals(Path.GetFullPath(Path.Combine(folder, basename & ".dxf")), Path.GetFullPath(plan.SourcePath), StringComparison.OrdinalIgnoreCase) Then basename &= suffix
            Dim name = basename & ".dxf", serial = 2
            While Not names.Add(name)
                name = basename & "_" & serial.ToString() & ".dxf"
                serial += 1
            End While
            Dim filename = Path.Combine(folder, name)
            If String.Equals(Path.GetFullPath(filename), plan.SourcePath, StringComparison.OrdinalIgnoreCase) Then Throw New IOException("Algfaili ei kirjutata üle: " & filename)
            jobs.Add((plan, filename))
        Next
        ' Varem puhastatud failid samas kaustas: küsi üle (enne tuli viga „Vali uus kaust“ ja sama kausta ei saanud uuesti kasutada).
        Dim existing = jobs.Select(Function(job) job.Filename).Append(reportPath).Where(Function(name) File.Exists(name)).ToList()
        If existing.Count > 0 Then
            Dim shown = String.Join(Environment.NewLine, existing.Take(6).Select(Function(name) Path.GetFileName(name))) & If(existing.Count > 6, Environment.NewLine & "…", "")
            If UiMessage.Show(Me, "Kaustas on juba " & existing.Count.ToString() & " varem puhastatud faili:" & Environment.NewLine & shown & Environment.NewLine & Environment.NewLine &
                               "Kirjutan need üle? Algfailid jäävad alles.", "Jooniste puhastaja", MessageBoxButtons.YesNo, MessageBoxIcon.Question) <> DialogResult.Yes Then
                status.Text = "Salvestamata: vali teine kaust või luba olemasolevad failid üle kirjutada."
                Return
            End If
        End If
        Dim report = JsonSerializer.Serialize(New With {
            .version = 1,
            .created = DateTimeOffset.Now,
            .options = options,
            .files = jobs.Select(Function(job) New With {
                .source = job.Plan.SourcePath, .source_sha256 = job.Plan.SourceSha256,
                .output = job.Filename, .original_count = job.Plan.OriginalCount,
                .kept_count = job.Plan.KeptCount, .removed = job.Plan.Removed,
                .warnings = job.Plan.Warnings
            }).ToArray(),
            .failed_files = failures.Select(Function(entry) New With {.source = entry.Key, .error_message = entry.Value}).ToArray(),
            .skipped_empty_files = plans.Where(Function(plan) plan.KeptCount = 0).Select(Function(plan) plan.SourcePath).ToArray()
        }, New JsonSerializerOptions With {.WriteIndented = True})
        Dim laserOutput = laserReadyOption.Checked
        Dim laserNotes As New List(Of String)
        SetBusy(True)
        Using operation = Diagnostics.BeginOperation("Puhastatud jooniste salvestamine", report)
            Try
                Await Task.Run(Sub()
                                   ' 1.13.32: uued failid kirjutatakse enne ajutise nimega (sama kaust, lõpp .tmp) ja tõstetakse õige nime alla alles
                                   ' siis, kui kõik on kirjutatud. Varem kustutati vanad väljundfailid kõigepealt: ühe faili tõrkel kadusid nii vanad
                                   ' kui ka uued. Nüüd jäävad tõrke korral varasemad failid alles (üle kirjutatakse alles tõstmisel).
                                   Dim temporary As New List(Of String)
                                   Try
                                       For Each job In jobs
                                           Using fileOperation = Diagnostics.BeginOperation("Ühe puhastatud faili salvestamine", "Väljund=" & job.Filename, job.Plan.SourcePath)
                                               Try
                                                   Dim draft = job.Filename & ".tmp"
                                                   If File.Exists(draft) Then File.Delete(draft)
                                                   temporary.Add(draft)
                                                   If laserOutput Then
                                                       laserNotes.Add(Path.GetFileName(job.Filename) & ": " & DxfSorter.LaserReady.Export(job.Plan, draft).Text())
                                                   Else
                                                       job.Plan.Export(draft)
                                                   End If
                                                   fileOperation.Complete("DXF=" & job.Filename)
                                               Catch ex As Exception
                                                   ex.Data("DxfSorter.SourceFile") = job.Plan.SourcePath
                                                   Throw
                                               End Try
                                           End Using
                                       Next
                                       Dim reportDraft = reportPath & ".tmp"
                                       If File.Exists(reportDraft) Then File.Delete(reportDraft)
                                       temporary.Add(reportDraft)
                                       Using output As New FileStream(reportDraft, FileMode.CreateNew, FileAccess.Write, FileShare.None)
                                           Dim data = Encoding.UTF8.GetBytes(report)
                                           output.Write(data, 0, data.Length)
                                       End Using
                                       ' Kõik on kirjutatud: tõsta õige nime alla (varasem samanimeline fail kirjutatakse üle; kasutaja lubas seda eespool).
                                       For Each draft In temporary
                                           File.Move(draft, draft.Substring(0, draft.Length - 4), True)
                                       Next
                                   Catch
                                       For Each draft In temporary
                                           Try
                                               If File.Exists(draft) Then File.Delete(draft)
                                           Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                                               ' Ajutist faili ei saanud kustutada; algne viga on olulisem ja läheb edasi.
                                           End Try
                                       Next
                                       Throw
                                   End Try
                               End Sub)
                ExportedFiles.Clear() : ExportedFiles.AddRange(jobs.Select(Function(job) job.Filename))
                exported = True
                openFolderButton.Enabled = True
                status.Text = $"Salvestatud {jobs.Count} puhastatud DXF-faili kausta {folder}. Algfailid säilivad." & Environment.NewLine & "Kaasa salvestati puhastuse-aruanne.json; veaga faile ei eksporditud."
                ' Laserivalmis väljundi kokkuvõte iga faili kohta; lahtise kontuuriga failid kõige ees.
                If laserNotes.Count > 0 Then
                    Dim ordered = laserNotes.OrderByDescending(Function(line) line.Contains("KONTROLLI")).ToList()
                    status.Text &= Environment.NewLine & "Laserivalmis: " & String.Join(Environment.NewLine, ordered.Take(15)) &
                        If(ordered.Count > 15, Environment.NewLine & "… ja veel " & (ordered.Count - 15).ToString() & " faili", "")
                End If
                operation.Complete("Aruanne=" & reportPath & Environment.NewLine & status.Text)
                ' 1.13.76: nähtav teade; lahtise kontuuriga (KONTROLLI) failid teevad sellest hoiatuse.
                Dim toCheck = laserNotes.Where(Function(line) line.Contains("KONTROLLI")).Count()
                UiToast.NotifyFolder(Me, $"Salvestatud {jobs.Count} puhastatud DXF-faili." & If(toCheck > 0, $" {toCheck} faili vajab kontrolli (lahtine kontuur) – vaata allpool.", " Algfailid säilivad."),
                                     folder, If(toCheck > 0, ToastKind.Warning, ToastKind.Success))
            Finally
                SetBusy(False)
            End Try
        End Using
    End Function

    ' Mitme joonise test (kasutaja 15.12.2026: kuni 20 joonist korraga): --clean-smoke-test <sisendkaust> <väljundkaust>. Kõik kausta
    ' DXF/DWG-d avatakse korraga nagu failidialoogis mitut valides; iga analüüsitud joonis peab salvestuma ja algfailid jääma samaks.
    Friend Async Function RunBatchSmokeTestAsync(inputFolder As String, folder As String) As Task
        Directory.CreateDirectory(folder)
        Dim inputs = Directory.GetFiles(inputFolder).Where(Function(name) {".dxf", ".dwg"}.Contains(Path.GetExtension(name).ToLowerInvariant())).OrderBy(Function(name) name).ToList()
        If inputs.Count = 0 Then Throw New InvalidDataException("Sisendkaustas pole DXF/DWG faile.")
        Dim before = inputs.ToDictionary(Function(name) name, Function(name) File.ReadAllBytes(name))
        files.Clear() : files.AddRange(inputs)
        sources.Clear()
        For Each item In inputs : sources(item) = item : Next
        destination.Text = folder
        Dim watch = System.Diagnostics.Stopwatch.StartNew()
        Await AnalyzeFilesAsync(True)
        Dim analysed = watch.Elapsed
        If grid.Rows.Count <> inputs.Count Then Throw New InvalidDataException("Tabelis peab olema iga avatud joonis.")
        If failures.Count > 0 Then Throw New InvalidDataException("Puhastamata jäi: " & String.Join("; ", failures.Select(Function(entry) Path.GetFileName(entry.Key) & ": " & entry.Value)))
        For Each plan In plans
            Using preview As New DrawingPreviewForm(plan)
            End Using
        Next
        Await ExportFilesAsync()
        Dim written = Directory.GetFiles(folder, "*_puhas*.dxf").Length
        If written <> plans.Where(Function(plan) plan.KeptCount > 0).Count() Then Throw New InvalidDataException($"Salvestati {written} faili, oodati {plans.Count}.")
        If inputs.Any(Function(name) Not before(name).SequenceEqual(File.ReadAllBytes(name))) Then Throw New InvalidDataException("Algfail muutus.")
        File.WriteAllText(Path.Combine(folder, "clean-batch-summary.txt"), $"{inputs.Count} joonist, salvestati {written}, analüüs {analysed.TotalSeconds:0.0} s, kokku {watch.Elapsed.TotalSeconds:0.0} s")
    End Function

    Friend Async Function RunSmokeTestAsync(filename As String, folder As String) As Task
        Directory.CreateDirectory(folder)
        Dim invalid = Path.Combine(folder, "invalid.dxf")
        File.WriteAllText(invalid, "not a DXF")
        files.Add(filename)
        files.Add(invalid)
        sources(filename) = filename : sources(invalid) = invalid
        destination.Text = folder
        Await AnalyzeFilesAsync(True)
        Dim notice = Controls.OfType(Of StatusStrip)().Single().Items.OfType(Of ToolStripStatusLabel)().Single(Function(item) item.Name = "DiagnosticNotice")
        Dim liveIssue = TryCast(notice.Tag, DiagnosticIssue)
        If liveIssue Is Nothing OrElse Not liveIssue.IsError OrElse liveIssue.FilePath <> invalid Then Throw New InvalidDataException("Taustal leitud failiviga peab kohe ilmuma akna teateribale.")
        File.Delete(invalid)
        files.Remove(invalid)
        If plans.Count <> 1 OrElse failures.Count <> 1 OrElse grid.Rows.Count <> 2 OrElse Not exportButton.Enabled Then Throw New InvalidDataException("Vigane fail ei tohi takistada korras faili salvestamist.")
        Using preview As New DrawingPreviewForm(plans(0))
            preview.Show(Me)
            Application.DoEvents()
            preview.RunSelfCheck()
            Using bitmap As New Bitmap(preview.Width, preview.Height)
                preview.DrawToBitmap(bitmap, New Rectangle(Point.Empty, bitmap.Size))
                bitmap.Save(Path.Combine(folder, "puhastaja-eelvaade.png"))
            End Using
            preview.Close()
        End Using
        Dim original = File.ReadAllBytes(filename)
        Await ExportFilesAsync()
        If Directory.GetFiles(folder, "*.dxf").Length <> 1 OrElse Not original.SequenceEqual(File.ReadAllBytes(filename)) Then Throw New InvalidDataException("Puhastaja peab looma uue DXF-i ja säilitama algfaili.")
        If Not File.Exists(Path.Combine(folder, "puhastuse-aruanne.json")) Then Throw New InvalidDataException("Puhastus peab looma failipõhise aruande.")
        Using report = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "puhastuse-aruanne.json")))
            Dim exportedFiles = report.RootElement.GetProperty("files"), failedFiles = report.RootElement.GetProperty("failed_files")
            If exportedFiles.GetArrayLength() = 0 OrElse failedFiles.GetArrayLength() = 0 Then Throw New InvalidDataException("Aruandes peavad olema nii salvestatud kui ka veaga fail.")
        End Using
        textOption.Checked = False
        If exportButton.Enabled OrElse plans.Count <> 0 Then Throw New InvalidOperationException("Valikute muutmine peab vana eelkontrolli tühistama.")
        Await AnalyzeFilesAsync(False)
        If plans(0).Removed("Tekst") <> 0 Then Throw New InvalidOperationException("Tekstide eemaldamise valik peab toimima.")
        ' 1.13.11: lõikepikkus tabelis, joonetüüpide loend, kasutamata kirjete valik ja tekstiotsing üle avatud jooniste.
        If String.IsNullOrEmpty(TryCast(grid.Rows(0).Cells("Lõikepikkus").Value, String)) OrElse String.IsNullOrEmpty(TryCast(grid.Rows(0).Cells("Sisselõikeid").Value, String)) Then Throw New InvalidDataException("Tabelis peab olema lõikepikkus ja sisselõigete arv.")
        If linetypes.Items.Count = 0 Then Throw New InvalidDataException("Joonetüüpide loend peab täituma.")
        ' 1.13.12: kõik joonised üheks PDF-iks (lehti = joonisi).
        If Not outputButton.Enabled OrElse OutputSheets().Count <> plans.Count Then Throw New InvalidDataException("PDF / print peab olema lubatud ja sisaldama iga analüüsitud joonist.")
        Dim allPdf = Path.Combine(folder, "koik-joonised.pdf")
        File.WriteAllBytes(allPdf, DxfSorter.ScenePdf.Write(OutputSheets(), "A3"))
        If DxfSorter.Import.PdfImporter.PageCount(allPdf) <> plans.Count Then Throw New InvalidDataException("Partii-PDF-is peab olema iga joonise kohta üks leht.")
        Dim keptBefore = plans(0).KeptCount
        purgeOption.Checked = True
        If plans.Count <> 0 Then Throw New InvalidOperationException("Kasutamata kirjete valik peab eelkontrolli tühistama.")
        Await AnalyzeFilesAsync(False)
        If plans.Count <> 1 OrElse plans(0).KeptCount <> keptBefore Then Throw New InvalidDataException("Kasutamata kirjete eemaldus ei tohi muuta objektide arvu.")
        purgeOption.Checked = False
        Await AnalyzeFilesAsync(False)
        Dim anyText = DxfSorter.DrawingCleaner.AnalyzeForViewing(filename, Nothing).Scene().Texts.FirstOrDefault()
        If anyText IsNot Nothing Then
            searchBox.Text = anyText.Value
            Await SearchTextAsync()
            If LastSearchHits <> 1 OrElse grid.Rows(0).DefaultCellStyle.BackColor = Color.Empty Then Throw New InvalidDataException("Tekstiotsing peab leidma joonisel oleva teksti ja märkima rea.")
            searchBox.Text = "seda teksti joonistel ei ole 12345"
            Await SearchTextAsync()
            If LastSearchHits <> 0 OrElse grid.Rows(0).DefaultCellStyle.BackColor <> Color.Empty Then Throw New InvalidDataException("Olematu tekst ei tohi vasteid anda.")
        End If
    End Function
End Class
