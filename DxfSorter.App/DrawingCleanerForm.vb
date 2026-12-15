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
    Private ReadOnly selectFiles As New Button With {.Text = "Vali DXF / DWG…", .AutoSize = True}
    Private ReadOnly selectFolder As New Button With {.Text = "Vali kaust…", .AutoSize = True}
    Private ReadOnly analyzeButton As New Button With {.Text = "Analüüsi valikuid", .AutoSize = True, .Enabled = False}
    Private ReadOnly exportButton As New Button With {.Text = "Salvesta puhtad DXF-id", .AutoSize = True, .Enabled = False, .Tag = "primary"}
    Private ReadOnly previewButton As New Button With {.Text = "Vaata kontuure", .AutoSize = True, .Enabled = False}
    Private ReadOnly openFolderButton As New Button With {.Text = "Ava kaust", .AutoSize = True, .Enabled = False}
    Private ReadOnly textOption As New CheckBox With {.Text = "Eemalda tekstid", .Checked = True, .AutoSize = True}
    Private ReadOnly dimensionsOption As New CheckBox With {.Text = "Eemalda mõõdud ja viitejooned", .Checked = True, .AutoSize = True}
    Private ReadOnly hatchesOption As New CheckBox With {.Text = "Eemalda viirutused / täited", .AutoSize = True}
    Private ReadOnly duplicatesOption As New CheckBox With {.Text = "Eemalda täpsed duplikaadid", .Checked = True, .AutoSize = True}
    Friend ReadOnly ExportedFiles As New List(Of String)
    Private ReadOnly zeroOption As New CheckBox With {.Text = "Eemalda nullpikkusega sirged", .AutoSize = True}
    Private ReadOnly layers As New CheckedListBox With {.Dock = DockStyle.Fill, .CheckOnClick = True}
    Private ReadOnly grid As New DataGridView With {.Dock = DockStyle.Fill, .ReadOnly = True, .AllowUserToAddRows = False, .AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, .RowHeadersVisible = False}
    Private ReadOnly status As New TextBox With {.Multiline = True, .ReadOnly = True, .Dock = DockStyle.Fill, .ScrollBars = ScrollBars.Vertical}
    Private ReadOnly summary As New Label With {.Text = "Vali üks või mitu DXF-faili", .AutoSize = True, .Font = New Font("Segoe UI", 13, FontStyle.Bold)}
    Private busy As Boolean
    ' Laserile (14.12.2026): mitu joonist korraga, mõõtkava kontroll, 1:1 DXF iga detaili kohta (esimene vaheleht).
    Private ReadOnly laserPanel As New LaserPrepPanel()
    Private ReadOnly tabs As New TabControl With {.Dock = DockStyle.Fill}
    Private ReadOnly laserPage As New TabPage("Laserile (mitu joonist)")
    Private ReadOnly cleanPage As New TabPage("Puhasta joonis")

    ''' <summary>NAS-i administraatori valik (NasAccount): Laserile ja/või Puhasta joonis vaheleht.</summary>
    Friend Sub ShowTabs(laser As Boolean, clean As Boolean)
        If Not laser AndAlso Not clean Then laser = True
        tabs.TabPages.Clear()
        If laser Then tabs.TabPages.Add(laserPage)
        If clean Then tabs.TabPages.Add(cleanPage)
    End Sub
    Private populating As Boolean
    Private exported As Boolean

    Public Sub New()
        AppTheme.Initialize(Me)
        Text = "Jooniste puhastaja"
        Size = New Size(1180, 850)
        MinimumSize = New Size(1000, 750)
        StartPosition = FormStartPosition.CenterParent
        Dim layout As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 7, .Padding = New Padding(20)}
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.Absolute, 182))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.Absolute, 82))
        layout.Controls.Add(AppTheme.Header("Jooniste puhastaja", "Vali puhastusreeglid, kontrolli eemaldatavaid objekte ja salvesta uus koopia."), 0, 0)
        Dim input As New TableLayoutPanel With {.Dock = DockStyle.Fill, .AutoSize = True, .ColumnCount = 3, .RowCount = 2,
            .Padding = New Padding(12, 8, 12, 8), .Tag = "card"}
        input.ColumnStyles.Add(New ColumnStyle(SizeType.Absolute, 180))
        input.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        input.ColumnStyles.Add(New ColumnStyle(SizeType.Absolute, 150))
        input.Controls.Add(selectFiles, 0, 0)
        Dim fileNote As New Label With {.Text = "Puhastatakse joonise mudeliruumi. Tulemus salvestatakse uude DXF-faili.",
            .AutoSize = True, .Anchor = AnchorStyles.Left, .Tag = "muted"}
        input.Controls.Add(fileNote, 1, 0)
        input.SetColumnSpan(fileNote, 2)
        input.Controls.Add(New Label With {.Text = "Tulemuste kaust", .AutoSize = True, .Anchor = AnchorStyles.Left}, 0, 1)
        destination.Anchor = AnchorStyles.Left Or AnchorStyles.Right
        input.Controls.Add(destination, 1, 1)
        input.Controls.Add(selectFolder, 2, 1)
        layout.Controls.Add(input, 0, 1)
        Dim settings As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 2, .Padding = New Padding(12, 8, 12, 8), .Tag = "card"}
        settings.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 55))
        settings.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 45))
        Dim options As New FlowLayoutPanel With {.Dock = DockStyle.Fill, .FlowDirection = FlowDirection.TopDown, .WrapContents = False, .AutoScroll = True}
        options.Controls.Add(New Label With {.Text = "Eemaldatavad objektid", .AutoSize = True, .Font = New Font("Segoe UI", 11, FontStyle.Bold)})
        options.Controls.AddRange(New Control() {textOption, dimensionsOption, hatchesOption, duplicatesOption, zeroOption})
        settings.Controls.Add(options, 0, 0)
        Dim layerPanel As New TableLayoutPanel With {.Dock = DockStyle.Fill, .RowCount = 2}
        layerPanel.RowStyles.Add(New RowStyle(SizeType.Absolute, 28))
        layerPanel.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        layerPanel.Controls.Add(New Label With {.Text = "Eemaldatavad kihid", .AutoSize = True, .Font = New Font("Segoe UI", 11, FontStyle.Bold)}, 0, 0)
        layerPanel.Controls.Add(layers, 0, 1)
        settings.Controls.Add(layerPanel, 1, 0)
        layout.Controls.Add(settings, 0, 2)
        layout.Controls.Add(summary, 0, 3)
        For Each column In {"Fail", "Alguses", "Eemaldatakse", "Alles", "Tekstid", "Mõõdud", "Täited", "Duplikaadid", "Kihid", "Nullpikkus", "Kontroll"}
            grid.Columns.Add(column, column)
        Next
        grid.Columns(0).FillWeight = 250
        layout.Controls.Add(grid, 0, 4)
        Dim actions As New FlowLayoutPanel With {.Anchor = AnchorStyles.Right, .AutoSize = True, .WrapContents = False}
        actions.Controls.AddRange(New Control() {analyzeButton, previewButton, openFolderButton, exportButton})
        layout.Controls.Add(actions, 0, 5)
        layout.Controls.Add(status, 0, 6)
        laserPage.Controls.Add(laserPanel)
        cleanPage.Controls.Add(layout)
        tabs.TabPages.Add(laserPage)
        tabs.TabPages.Add(cleanPage)
        Controls.Add(tabs)
        AppTheme.Apply(Me)
        ' Laserile vahelehel on oma lohistamine (LaserPrepPanel); mujal avab lohistatud DXF/DWG puhastamiseks.
        FileDrop.Enable(Me, {".dxf", ".dwg"}, AddressOf OpenInputFiles, folders:=True)
        AddHandler selectFiles.Click, AddressOf SelectInputFiles
        AddHandler openFolderButton.Click, Sub()
                                               If destination.Text = "" OrElse Not Directory.Exists(destination.Text) Then Return
                                               Try
                                                   Process.Start(New ProcessStartInfo(destination.Text) With {.UseShellExecute = True})
                                               Catch ex As Exception When TypeOf ex Is System.ComponentModel.Win32Exception OrElse TypeOf ex Is InvalidOperationException
                                                   ShowFailure("Kausta avamine", ex)
                                               End Try
                                           End Sub
        AddHandler selectFolder.Click, Sub()
                                          Using dialog As New FolderBrowserDialog With {.Description = "Vali puhastatud DXF-failide kaust", .UseDescriptionForTitle = True}
                                              If dialog.ShowDialog(Me) = DialogResult.OK Then destination.Text = dialog.SelectedPath
                                          End Using
                                      End Sub
        For Each optionControl In {textOption, dimensionsOption, hatchesOption, duplicatesOption, zeroOption}
            AddHandler optionControl.CheckedChanged, Sub() InvalidatePlans()
        Next
        AddHandler layers.ItemCheck, Sub() InvalidatePlans()
        AddHandler grid.SelectionChanged, Sub() UpdatePreviewButton()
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
        For Each control In New Control() {selectFiles, selectFolder, textOption, dimensionsOption, hatchesOption, duplicatesOption, zeroOption, layers}
            control.Enabled = Not value
        Next
        analyzeButton.Enabled = Not value AndAlso files.Count > 0
        exportButton.Enabled = Not value AndAlso Not exported AndAlso plans.Any(Function(plan) plan.KeptCount > 0)
        UpdatePreviewButton()
        UseWaitCursor = value
    End Sub

    Private Sub UpdatePreviewButton()
        previewButton.Enabled = Not busy AndAlso TryCast(grid.CurrentRow?.Tag, DxfSorter.CleaningPlan) IsNot Nothing
    End Sub

    Private Sub SelectInputFiles(sender As Object, e As EventArgs)
        Using dialog As New OpenFileDialog With {.Filter = MainForm.CadFilter, .Multiselect = True, .CheckFileExists = True}
            If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
            OpenInputFiles(dialog.FileNames)
        End Using
    End Sub

    ' Valitud või aknasse lohistatud joonised (lohistamine nagu veebis, kasutaja 15.12.2026; kaustast DXF/DWG).
    Private Async Sub OpenInputFiles(names As String())
        If busy Then Return
        Try
            Dim chosen = names.SelectMany(Function(item) If(Directory.Exists(item),
                Directory.EnumerateFiles(item).Where(Function(file) file.EndsWith(".dxf", StringComparison.OrdinalIgnoreCase) OrElse file.EndsWith(".dwg", StringComparison.OrdinalIgnoreCase)),
                {item})).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            If chosen.Count = 0 Then Return
            ' DWG loetakse puhastajas otse (DwgCleaningInput); DXF samuti otse.
            files.Clear()
            files.AddRange(chosen)
            sources.Clear()
            For Each filename In chosen : sources(filename) = filename : Next
            SuggestDestination()
            layers.Items.Clear()
            Await AnalyzeFilesAsync(True)
        Catch ex As Exception
            ShowFailure("DXF-ide laadimine ebaõnnestus", ex)
        End Try
    End Sub

    Friend Async Function LoadInputAsync(filename As String, Optional originalPath As String = Nothing) As Task
        Try
            files.Clear() : files.Add(filename) : layers.Items.Clear()
            sources.Clear()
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
            .RemoveZeroLengthLines = zeroOption.Checked,
            .ExcludedLayers = New HashSet(Of String)(layers.CheckedItems.Cast(Of String)(), StringComparer.OrdinalIgnoreCase)
        }
    End Function

    Private Async Function AnalyzeFilesAsync(updateLayers As Boolean) As Task
        If busy Then Return
        Dim inputPaths = files.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(), options = GetOptions()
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
                                                 Dim items As New List(Of (Source As String, Plan As DxfSorter.CleaningPlan, ErrorText As String))
                                                 For Each filename In inputPaths
                                                     progress.Report($"Puhastan {items.Count + 1}/{inputPaths.Length}: {Path.GetFileName(filename)}")
                                                     Diagnostics.ObserveFile(filename, "Puhastaja sisend")
                                                     Dim plan As DxfSorter.CleaningPlan = Nothing, errorText As String = Nothing
                                                     Using fileOperation = Diagnostics.BeginOperation("Ühe faili puhastuse analüüs", filename, filename)
                                                         Try
                                                             plan = DxfSorter.DrawingCleaner.Analyze(filename, options)
                                                             For Each warning In plan.Warnings : Diagnostics.Warn("Puhastaja hoiatus", warning, filename) : Next
                                                             If plan.KeptCount = 0 Then Diagnostics.Warn("Puhastaja tühi tulemus", "Valitud reeglite järel ei jää lõikegeomeetriat. Faili ei salvestata.", filename)
                                                             fileOperation.Complete("Alles=" & plan.KeptCount.ToString() & "; SHA256=" & plan.SourceSha256)
                                                         Catch ex As Exception
                                                             Diagnostics.Record("Puhastaja faili analüüs: " & filename, ex, filename)
                                                             plan = Nothing
                                                             errorText = ex.Message
                                                         End Try
                                                     End Using
                                                     items.Add((filename, plan, errorText))
                                                 Next
                                                 Return items
                                             End Function)
                Dim loaded = results.Where(Function(item) item.Plan IsNot Nothing).Select(Function(item) item.Plan).ToList()
                If updateLayers Then
                    populating = True
                    Try
                        layers.Items.Clear()
                        For Each layer In loaded.SelectMany(Function(plan) plan.Layers).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(Function(name) name)
                            layers.Items.Add(layer)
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
                        Dim index = grid.Rows.Add(Path.GetFileName(item.Source), Nothing, Nothing, Nothing, Nothing, Nothing, Nothing, Nothing, Nothing, Nothing, item.ErrorText)
                        grid.Rows(index).DefaultCellStyle.ForeColor = Color.Firebrick
                    Else
                        Diagnostics.EventInfo("Puhastaja analüüs", plan.SourcePath & "; alguses=" & plan.OriginalCount.ToString() & "; alles=" & plan.KeptCount.ToString() & Environment.NewLine & String.Join(Environment.NewLine, plan.Warnings))
                        Dim index = grid.Rows.Add(Path.GetFileName(plan.SourcePath), plan.OriginalCount, plan.RemovedCount, plan.KeptCount, plan.Removed("Tekst"), plan.Removed("Mõõdud"), plan.Removed("Täited"), plan.Removed("Duplikaadid"), plan.Removed("Kiht"), plan.Removed("Nullpikkus"), If(plan.KeptCount > 0, "Valmis", "Muuda valikuid"))
                        grid.Rows(index).Tag = plan
                    End If
                Next
                summary.Text = $"{plans.Count} faili analüüsitud · {failures.Count} veaga · {plans.Sum(Function(plan) plan.RemovedCount)} objekti eemaldatakse"
                summary.ForeColor = If(failures.Count > 0, Color.Firebrick, ForeColor)
                status.Text = "Eelkontroll valmis. Salvestatakse ainult tabelis 'Valmis' failid. Väljundnimedele lisatakse '_puhas'." & Environment.NewLine & String.Join(Environment.NewLine, plans.SelectMany(Function(plan) plan.Warnings).Distinct())
                operation.Complete(JsonSerializer.Serialize(New With {.successful_files = plans.Count, .failed_files = failures.Count, .results = plans.Select(Function(p) New With {.source = p.SourcePath, .source_sha256 = p.SourceSha256, .kept = p.KeptCount, .removed = p.Removed, .warnings = p.Warnings}).ToArray()}))
            Finally
                SetBusy(False)
            End Try
        End Using
    End Function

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
            Dim basename = Path.GetFileNameWithoutExtension(plan.SourcePath) & "_puhas"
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
            If MessageBox.Show(Me, "Kaustas on juba " & existing.Count.ToString() & " varem puhastatud faili:" & Environment.NewLine & shown & Environment.NewLine & Environment.NewLine &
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
        SetBusy(True)
        Using operation = Diagnostics.BeginOperation("Puhastatud jooniste salvestamine", report)
            Try
                Await Task.Run(Sub()
                                   Dim written As New List(Of String)
                                   Try
                                       For Each oldFile In existing
                                           File.Delete(oldFile)
                                       Next
                                       For Each job In jobs
                                           Using fileOperation = Diagnostics.BeginOperation("Ühe puhastatud faili salvestamine", "Väljund=" & job.Filename, job.Plan.SourcePath)
                                               Try
                                                   job.Plan.Export(job.Filename)
                                                   written.Add(job.Filename)
                                                   fileOperation.Complete("DXF=" & job.Filename)
                                               Catch ex As Exception
                                                   ex.Data("DxfSorter.SourceFile") = job.Plan.SourcePath
                                                   Throw
                                               End Try
                                           End Using
                                       Next
                                       Using output As New FileStream(reportPath, FileMode.CreateNew, FileAccess.Write, FileShare.None)
                                           written.Add(reportPath)
                                           Dim data = Encoding.UTF8.GetBytes(report)
                                           output.Write(data, 0, data.Length)
                                       End Using
                                   Catch
                                       For Each filename In written
                                           File.Delete(filename)
                                       Next
                                       Throw
                                   End Try
                               End Sub)
                ExportedFiles.Clear() : ExportedFiles.AddRange(jobs.Select(Function(job) job.Filename))
                exported = True
                openFolderButton.Enabled = True
                status.Text = $"Salvestatud {jobs.Count} puhastatud DXF-faili kausta {folder}. Algfailid säilivad." & Environment.NewLine & "Kaasa salvestati puhastuse-aruanne.json; veaga faile ei eksporditud."
                operation.Complete("Aruanne=" & reportPath & Environment.NewLine & status.Text)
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
    End Function
End Class
