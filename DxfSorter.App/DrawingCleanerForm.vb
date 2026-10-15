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
    ' Puhastatava faili algfail (DXF/DWG enne ettevalmistust; PDF/STEP/IGES puhul nende fail): DrawingPrep analüüsib alati algfaili.
    Private ReadOnly sources As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
    ' DrawingPrep tulemus algfaili kaupa; valikute muutmine ei mõjuta analüüsi, seega arvutatakse uuesti uue failivaliku korral või kui algfail kettal muutus (IsCurrent).
    Private ReadOnly prepResults As New Dictionary(Of String, DxfSorter.DrawingPrepResult)(StringComparer.OrdinalIgnoreCase)
    Private ReadOnly destination As New TextBox With {.ReadOnly = True, .Dock = DockStyle.Fill}
    Private ReadOnly selectFiles As New Button With {.Text = "Vali CAD / PDF…", .AutoSize = True}
    Private ReadOnly selectFolder As New Button With {.Text = "Vali kaust…", .AutoSize = True}
    Private ReadOnly analyzeButton As New Button With {.Text = "Analüüsi valikuid", .AutoSize = True, .Enabled = False}
    Private ReadOnly exportButton As New Button With {.Text = "Salvesta puhtad DXF-id", .AutoSize = True, .Enabled = False, .Tag = "primary"}
    Private ReadOnly previewButton As New Button With {.Text = "Vaata kontuure", .AutoSize = True, .Enabled = False}
    Private ReadOnly textOption As New CheckBox With {.Text = "Eemalda tekstid", .Checked = True, .AutoSize = True}
    Private ReadOnly dimensionsOption As New CheckBox With {.Text = "Eemalda mõõdud ja viitejooned", .Checked = True, .AutoSize = True}
    Private ReadOnly hatchesOption As New CheckBox With {.Text = "Eemalda viirutused / täited", .AutoSize = True}
    Private ReadOnly duplicatesOption As New CheckBox With {.Text = "Eemalda täpsed duplikaadid", .Checked = True, .AutoSize = True}
    Private ReadOnly pdfOption As New CheckBox With {.Text = "Salvesta ka puhas PDF (1:1)", .AutoSize = True}
    Friend ReadOnly ExportedFiles As New List(Of String)
    Private ReadOnly zeroOption As New CheckBox With {.Text = "Eemalda nullpikkusega sirged", .AutoSize = True}
    Private ReadOnly layers As New CheckedListBox With {.Dock = DockStyle.Fill, .CheckOnClick = True}
    Private ReadOnly grid As New DataGridView With {.Dock = DockStyle.Fill, .ReadOnly = True, .AllowUserToAddRows = False, .AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, .RowHeadersVisible = False}
    Private ReadOnly status As New TextBox With {.Multiline = True, .ReadOnly = True, .Dock = DockStyle.Fill, .ScrollBars = ScrollBars.Vertical}
    Private ReadOnly summary As New Label With {.Text = "Vali üks või mitu DXF-faili", .AutoSize = True, .Font = New Font("Segoe UI", 13, FontStyle.Bold)}
    Private busy As Boolean
    Private populating As Boolean
    Private exported As Boolean

    Public Sub New()
        AppTheme.Initialize(Me)
        DxfSorter.DrawingPrepAnalysis.LogSink = Sub(category, message) Diagnostics.EventInfo("Puhastaja analüüs (DrawingPrep): " & category, message)
        Text = "Jooniste puhastaja"
        Size = New Size(1180, 850)
        MinimumSize = New Size(1000, 750)
        StartPosition = FormStartPosition.CenterParent
        Dim layout As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 7, .Padding = New Padding(20)}
        For Each rowHeight In {90, 85, 170, 38}
            layout.RowStyles.Add(New RowStyle(SizeType.Absolute, rowHeight))
        Next
        layout.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        layout.RowStyles.Add(New RowStyle(SizeType.Absolute, 52))
        layout.RowStyles.Add(New RowStyle(SizeType.Absolute, 95))
        layout.Controls.Add(AppTheme.Header("Jooniste puhastaja", "Vali puhastusreeglid, kontrolli eemaldatavaid objekte ja salvesta uus koopia."), 0, 0)
        Dim input As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 3, .RowCount = 2}
        input.ColumnStyles.Add(New ColumnStyle(SizeType.Absolute, 180))
        input.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        input.ColumnStyles.Add(New ColumnStyle(SizeType.Absolute, 150))
        input.Controls.Add(selectFiles, 0, 0)
        Dim fileNote As New Label With {.Text = "Algfailid säilivad. Puhastatakse joonise mudeliruumi.", .AutoSize = True, .Dock = DockStyle.Fill}
        input.Controls.Add(fileNote, 1, 0)
        input.SetColumnSpan(fileNote, 2)
        input.Controls.Add(New Label With {.Text = "Tulemuste kaust", .AutoSize = True}, 0, 1)
        input.Controls.Add(destination, 1, 1)
        input.Controls.Add(selectFolder, 2, 1)
        layout.Controls.Add(input, 0, 1)
        Dim settings As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 2}
        settings.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 55))
        settings.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 45))
        Dim options As New FlowLayoutPanel With {.Dock = DockStyle.Fill, .FlowDirection = FlowDirection.TopDown, .WrapContents = False, .Padding = New Padding(8)}
        options.Controls.AddRange(New Control() {textOption, dimensionsOption, hatchesOption, duplicatesOption, zeroOption, pdfOption})
        settings.Controls.Add(options, 0, 0)
        Dim layerPanel As New TableLayoutPanel With {.Dock = DockStyle.Fill, .RowCount = 2}
        layerPanel.RowStyles.Add(New RowStyle(SizeType.Absolute, 28))
        layerPanel.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        layerPanel.Controls.Add(New Label With {.Text = "Eemaldatavad kihid (linnuke = eemalda)", .AutoSize = True}, 0, 0)
        layerPanel.Controls.Add(layers, 0, 1)
        settings.Controls.Add(layerPanel, 1, 0)
        layout.Controls.Add(settings, 0, 2)
        layout.Controls.Add(summary, 0, 3)
        For Each column In {"Fail", "Alguses", "Eemaldatakse", "Alles", "Tekstid", "Mõõdud", "Täited", "Duplikaadid", "Kihid", "Nullpikkus", "Mõõtkava", "Leht/vaated", "Kontroll"}
            grid.Columns.Add(column, column)
        Next
        grid.Columns(0).FillWeight = 250
        layout.Controls.Add(grid, 0, 4)
        Dim actions As New FlowLayoutPanel With {.Dock = DockStyle.Fill}
        actions.Controls.AddRange(New Control() {analyzeButton, previewButton, exportButton})
        layout.Controls.Add(actions, 0, 5)
        layout.Controls.Add(status, 0, 6)
        SetUpCutPart(layout, input, fileNote, settings, actions)
        Controls.Add(layout)
        AppTheme.Apply(Me)
        AddHandler selectFiles.Click, AddressOf SelectInputFiles
        AddHandler selectFolder.Click, Sub()
                                          Using dialog As New FolderBrowserDialog With {.Description = "Vali puhastatud DXF-failide kaust", .UseDescriptionForTitle = True}
                                              If dialog.ShowDialog(Me) = DialogResult.OK Then destination.Text = dialog.SelectedPath
                                          End Using
                                      End Sub
        For Each optionControl In {textOption, dimensionsOption, hatchesOption, duplicatesOption, zeroOption, pdfOption}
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
                                    If busy OrElse cutPanel.IsBusy Then
                                        e.Cancel = True
                                        status.Text = "Oota, kuni puhastamine lõpeb."
                                    End If
                                End Sub
    End Sub

    Private Sub ShowFailure(context As String, ex As Exception)
        status.Text = context & ": " & ex.Message
        Diagnostics.ShowError(Me, context, ex, If(TryCast(ex.Data("DxfSorter.SourceFile"), String), If(files.Count = 1, files(0), Nothing)))
    End Sub

    Private Function SourceOf(filename As String) As String
        Dim original As String = Nothing
        Return If(sources.TryGetValue(filename, original), original, filename)
    End Function

    Private Function AnalysisFor(filename As String) As Object
        Dim result As DxfSorter.DrawingPrepResult = Nothing
        Return If(prepResults.TryGetValue(SourceOf(filename), result), result.ToReport(), Nothing)
    End Function

    ' Mõõtkava lahter näitab ainult lühikest 'analüüs ebaõnnestus' / 'analüüs katkestati (ajapiir)'; põhjus (ErrorText) on lahtri vihjes, et operaator näeks, miks analüüs ei õnnestunud.
    Private Shared Sub ShowPrepError(row As DataGridViewRow, prep As DxfSorter.DrawingPrepResult)
        If prep IsNot Nothing AndAlso prep.ErrorText IsNot Nothing Then row.Cells("Mõõtkava").ToolTipText = prep.ErrorText
    End Sub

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
        For Each control In New Control() {selectFiles, selectFolder, textOption, dimensionsOption, hatchesOption, duplicatesOption, zeroOption, pdfOption, layers, cleanMode, cutMode}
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

    Private Async Sub SelectInputFiles(sender As Object, e As EventArgs)
        Try
            Using dialog As New OpenFileDialog With {.Filter = CadBridge.Filter, .Multiselect = True, .CheckFileExists = True}
                If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
                Dim imported As New List(Of String)
                Dim origins As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
                For Each filename In dialog.FileNames
                    Dim input = If(Path.GetExtension(filename).Equals(".dwg", StringComparison.OrdinalIgnoreCase), filename, CadBridge.Prepare(Me, filename))
                    imported.Add(input)
                    origins(input) = filename
                Next
                files.Clear()
                files.AddRange(imported)
                sources.Clear() : prepResults.Clear()
                For Each origin In origins : sources(origin.Key) = origin.Value : Next
            End Using
            layers.Items.Clear()
            Await AnalyzeForModeAsync()
        Catch ex As Exception
            ShowFailure("DXF-ide laadimine ebaõnnestus", ex)
        End Try
    End Sub

    Friend Async Function LoadInputAsync(filename As String, Optional originalPath As String = Nothing) As Task
        Try
            files.Clear() : files.Add(filename) : layers.Items.Clear()
            sources.Clear() : prepResults.Clear()
            sources(filename) = If(originalPath, filename)
            Await AnalyzeForModeAsync()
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
        Dim known = New Dictionary(Of String, DxfSorter.DrawingPrepResult)(prepResults, StringComparer.OrdinalIgnoreCase)
        Dim originals = inputPaths.ToDictionary(Function(file) file, Function(file) SourceOf(file), StringComparer.OrdinalIgnoreCase)
        plans.Clear()
        failures.Clear()
        exported = False
        grid.Rows.Clear()
        SetBusy(True)
        status.Text = "Analüüsin jooniseid ja kontrollin puhastatud DXF-ide taasavamist…"
        Using operation = Diagnostics.BeginOperation("Jooniste puhastamise analüüs", JsonSerializer.Serialize(New With {.files = inputPaths, .options = options}))
            Try
                Dim results = Await Task.Run(Function()
                                                 Dim items As New List(Of (Source As String, Plan As DxfSorter.CleaningPlan, ErrorText As String, Prep As DxfSorter.DrawingPrepResult))
                                                 For Each filename In inputPaths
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
                                                     Dim original = originals(filename), prep As DxfSorter.DrawingPrepResult = Nothing
                                                     If Not known.TryGetValue(original, prep) OrElse Not prep.IsCurrent() Then
                                                         Using prepOperation = Diagnostics.BeginOperation("Mõõtkava ja vaadete analüüs (DrawingPrep)", original, original)
                                                             prep = DxfSorter.DrawingPrepAnalysis.Analyze(original)
                                                             known(original) = prep
                                                             prepOperation.Complete(prep.ScaleText & "; " & prep.SheetText & If(prep.ErrorText Is Nothing, "", "; " & prep.ErrorText))
                                                         End Using
                                                     End If
                                                     items.Add((filename, plan, errorText, prep))
                                                 Next
                                                 Return items
                                             End Function)
                For Each item In results
                    If item.Prep IsNot Nothing Then prepResults(originals(item.Source)) = item.Prep
                Next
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
                Dim dimensionWarnings As New List(Of String)
                For Each item In results
                    Dim plan = item.Plan
                    If plan Is Nothing Then
                        failures.Add(item.Source, item.ErrorText)
                        Diagnostics.EventInfo("Puhastaja probleem", item.Source & Environment.NewLine & item.ErrorText)
                        Dim index = grid.Rows.Add(Path.GetFileName(item.Source), Nothing, Nothing, Nothing, Nothing, Nothing, Nothing, Nothing, Nothing, Nothing, item.Prep?.ScaleText, item.Prep?.SheetText, item.ErrorText)
                        grid.Rows(index).DefaultCellStyle.ForeColor = Color.Firebrick
                        ShowPrepError(grid.Rows(index), item.Prep)
                    Else
                        Diagnostics.EventInfo("Puhastaja analüüs", plan.SourcePath & "; alguses=" & plan.OriginalCount.ToString() & "; alles=" & plan.KeptCount.ToString() & Environment.NewLine & String.Join(Environment.NewLine, plan.Warnings))
                        ' Hoiatus ainult kasutataval real (alles jääb geomeetriat), kui 'Eemalda mõõdud' on sees ja see plaan eemaldab tegelikult mõõte.
                        Dim warning = If(item.Prep IsNot Nothing, item.Prep.RowDimensionWarning(plan.KeptCount, options.RemoveDimensions, plan.Removed("Mõõdud")), Nothing)
                        Dim index = grid.Rows.Add(Path.GetFileName(plan.SourcePath), plan.OriginalCount, plan.RemovedCount, plan.KeptCount, plan.Removed("Tekst"), plan.Removed("Mõõdud"), plan.Removed("Täited"), plan.Removed("Duplikaadid"), plan.Removed("Kiht"), plan.Removed("Nullpikkus"), item.Prep?.ScaleText, item.Prep?.SheetText, If(plan.KeptCount > 0, If(warning Is Nothing, "Valmis", "Valmis · ⚠ mõõdud"), "Muuda valikuid"))
                        grid.Rows(index).Tag = plan
                        ShowPrepError(grid.Rows(index), item.Prep)
                        If warning IsNot Nothing Then
                            grid.Rows(index).Cells("Kontroll").Style.ForeColor = Color.DarkOrange
                            grid.Rows(index).Cells("Kontroll").ToolTipText = warning
                            dimensionWarnings.Add(Path.GetFileName(plan.SourcePath) & ": " & warning)
                            Diagnostics.Warn("Puhastaja mõõtkava hoiatus", warning, plan.SourcePath)
                        End If
                    End If
                Next
                summary.Text = $"{plans.Count} faili analüüsitud · {failures.Count} veaga · {plans.Sum(Function(plan) plan.RemovedCount)} objekti eemaldatakse" & If(dimensionWarnings.Count > 0, $" · {dimensionWarnings.Count} mõõtkava hoiatust", "")
                summary.ForeColor = If(failures.Count > 0, Color.Firebrick, ForeColor)
                status.Text = "Eelkontroll valmis. Salvestatakse ainult tabelis 'Valmis' failid. Väljundnimedele lisatakse '_puhas'." & Environment.NewLine & String.Join(Environment.NewLine, plans.SelectMany(Function(plan) plan.Warnings).Distinct()) & If(dimensionWarnings.Count > 0, Environment.NewLine & String.Join(Environment.NewLine, dimensionWarnings.Select(Function(w) "⚠ " & w)), "")
                operation.Complete(JsonSerializer.Serialize(New With {.successful_files = plans.Count, .failed_files = failures.Count, .results = plans.Select(Function(p) New With {.source = p.SourcePath, .source_sha256 = p.SourceSha256, .kept = p.KeptCount, .removed = p.Removed, .warnings = p.Warnings}).ToArray()}))
            Finally
                SetBusy(False)
            End Try
        End Using
    End Function

    Private Async Function ExportFilesAsync() As Task
        If busy OrElse plans.Count = 0 OrElse exported Then Return
        If destination.Text = "" Then Throw New InvalidOperationException("Vali kõigepealt salvestuskaust.")
        Dim folder = Path.GetFullPath(destination.Text)
        Dim reportPath = Path.Combine(folder, "puhastuse-aruanne.json")
        If File.Exists(reportPath) Then Throw New IOException("Puhastusaruande fail on juba olemas. Vali uus kaust.")
        Dim options = GetOptions(), includePdf = pdfOption.Checked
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
            If File.Exists(filename) Then Throw New IOException("Fail on juba olemas: " & filename & ". Vali uus kaust.")
            If includePdf AndAlso File.Exists(Path.ChangeExtension(filename, ".pdf")) Then Throw New IOException("PDF on juba olemas: " & Path.ChangeExtension(filename, ".pdf"))
            jobs.Add((plan, filename))
        Next
        Dim report = JsonSerializer.Serialize(New With {
            .version = 1,
            .created = DateTimeOffset.Now,
            .options = options,
            .files = jobs.Select(Function(job) New With {
                .source = job.Plan.SourcePath, .source_sha256 = job.Plan.SourceSha256,
                .output = job.Filename, .pdf = If(includePdf, Path.ChangeExtension(job.Filename, ".pdf"), Nothing), .original_count = job.Plan.OriginalCount,
                .kept_count = job.Plan.KeptCount, .removed = job.Plan.Removed,
                .warnings = job.Plan.Warnings,
                .analysis = AnalysisFor(job.Plan.SourcePath)
            }).ToArray(),
            .failed_files = failures.Select(Function(entry) New With {.source = entry.Key, .error_message = entry.Value, .analysis = AnalysisFor(entry.Key)}).ToArray(),
            .skipped_empty_files = plans.Where(Function(plan) plan.KeptCount = 0).Select(Function(plan) plan.SourcePath).ToArray()
        }, New JsonSerializerOptions With {.WriteIndented = True})
        SetBusy(True)
        Using operation = Diagnostics.BeginOperation("Puhastatud jooniste salvestamine", report)
            Try
                Await Task.Run(Async Function()
                                   Dim written As New List(Of String)
                                   Try
                                       For Each job In jobs
                                           Using fileOperation = Diagnostics.BeginOperation("Ühe puhastatud faili salvestamine", "Väljund=" & job.Filename, job.Plan.SourcePath)
                                               Try
                                                   job.Plan.Export(job.Filename)
                                                   written.Add(job.Filename)
                                                   If includePdf Then
                                                       Dim pdfPath = Path.ChangeExtension(job.Filename, ".pdf")
                                                       Await CadBridge.RunWorkerAsync("print", job.Filename, pdfPath)
                                                       written.Add(pdfPath)
                                                   End If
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
                               End Function)
                ExportedFiles.Clear() : ExportedFiles.AddRange(jobs.Select(Function(job) job.Filename))
                exported = True
                status.Text = $"Salvestatud {jobs.Count} puhastatud DXF-faili kausta {folder}. Algfailid säilivad." & Environment.NewLine & If(includePdf, "Salvestati ka puhtad PDF-id mõõtkavas 1:1. ", "") & "Kaasa salvestati puhastuse-aruanne.json; veaga faile ei eksporditud."
                operation.Complete("Aruanne=" & reportPath & Environment.NewLine & status.Text)
            Finally
                SetBusy(False)
            End Try
        End Using
    End Function

    ' Aruande analüüsi plokk peab olema objekt (mitte null, mis tuleb siis, kui analüüsi tulemust ei leitud) ja pärinema DrawingPrepist.
    Private Shared Function IsPrepAnalysisBlock(block As JsonElement) As Boolean
        Dim library As JsonElement
        Return block.ValueKind = JsonValueKind.Object AndAlso block.TryGetProperty("library", library) AndAlso library.ValueKind = JsonValueKind.String AndAlso library.GetString() = "DrawingPrep"
    End Function

    Friend Async Function RunSmokeTestAsync(filename As String, folder As String, Optional scaleFixture As String = Nothing) As Task
        Directory.CreateDirectory(folder)
        Dim invalid = Path.Combine(folder, "invalid.dxf")
        File.WriteAllText(invalid, "not a DXF")
        files.Add(filename)
        files.Add(invalid)
        destination.Text = folder
        Await AnalyzeFilesAsync(True)
        If Not grid.Columns.Contains("Mõõtkava") OrElse Not grid.Columns.Contains("Leht/vaated") Then Throw New InvalidDataException("Puhastaja tabelis peavad olema veerud Mõõtkava ja Leht/vaated.")
        ' Avaldatud single-file exe on ainus koht, kus DrawingPrep teek päriselt koos rakendusega jookseb: analüüsi viga ei tohi jääda märkamata.
        Dim scaleCell = TryCast(grid.Rows(0).Cells("Mõõtkava").Value, String), prep As DxfSorter.DrawingPrepResult = Nothing
        If String.IsNullOrEmpty(scaleCell) Then Throw New InvalidDataException("Korras faili real peab olema mõõtkava analüüsi tulemus.")
        If Not prepResults.TryGetValue(SourceOf(filename), prep) Then Throw New InvalidDataException("Korras faili DrawingPrep analüüsi tulemust ei jäetud meelde.")
        If prep.ScaleState = "Error" Then Throw New InvalidDataException("Korras faili DrawingPrep analüüs ebaõnnestus: " & prep.ErrorText & Environment.NewLine & prep.ErrorDetail)
        If scaleCell <> prep.ScaleText Then Throw New InvalidDataException("Korras faili real peab Mõõtkava veerus olema analüüsi tulemus '" & prep.ScaleText & "', sai '" & scaleCell & "'.")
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
            ' Salvestatud faili analüüs peab olema õnnestunud; veaga faili puhul piisab plokist endast (vigane fail ei pruugi analüüsida).
            Dim analysis As JsonElement, errorValue As JsonElement, stateValue As JsonElement
            If Not exportedFiles(0).TryGetProperty("analysis", analysis) OrElse Not IsPrepAnalysisBlock(analysis) Then Throw New InvalidDataException("Aruandes peab iga faili juures olema DrawingPrep analüüsi plokk.")
            If analysis.TryGetProperty("error", errorValue) OrElse Not analysis.TryGetProperty("scale_state", stateValue) OrElse stateValue.GetString() = "Error" Then Throw New InvalidDataException("Salvestatud faili DrawingPrep analüüs ei tohi aruandes veaga olla: " & analysis.GetRawText())
            Dim failedAnalysis As JsonElement
            If Not failedFiles(0).TryGetProperty("analysis", failedAnalysis) OrElse Not IsPrepAnalysisBlock(failedAnalysis) Then Throw New InvalidDataException("Aruandes peab veaga faili juures olema DrawingPrep analüüsi plokk.")
        End Using
        textOption.Checked = False
        If exportButton.Enabled OrElse plans.Count <> 0 Then Throw New InvalidOperationException("Valikute muutmine peab vana eelkontrolli tühistama.")
        Await AnalyzeFilesAsync(False)
        If plans(0).Removed("Tekst") <> 0 Then Throw New InvalidOperationException("Tekstide eemaldamise valik peab toimima.")
        If scaleFixture IsNot Nothing Then Await CheckDimensionWarningAsync(scaleFixture)
        If scaleFixture IsNot Nothing Then Await ViewChoiceForm.RunSmokeTestAsync(Me, Path.Combine(Path.GetDirectoryName(scaleFixture), "three-views.dwg"), folder)
        If scaleFixture IsNot Nothing Then Await CheckCutPartModeAsync(scaleFixture, folder)
    End Function

    ' Hoiatuse haru: 1:6 joonis (DrawingPrep --write-prep-fixtures scale6.dxf), mille mõõdud "Eemalda mõõdud" eemaldaks.
    Private Async Function CheckDimensionWarningAsync(scaleFixture As String) As Task
        dimensionsOption.Checked = True
        files.Clear() : files.Add(scaleFixture)
        sources.Clear() : prepResults.Clear()
        sources(scaleFixture) = scaleFixture
        Await AnalyzeFilesAsync(True)
        Dim row = grid.Rows(0), check = row.Cells("Kontroll")
        If TryCast(row.Cells("Mõõtkava").Value, String) <> "✔ ×6" Then Throw New InvalidDataException("1:6 joonise mõõtkava peab olema ✔ ×6, sai " & TryCast(row.Cells("Mõõtkava").Value, String))
        If TryCast(check.Value, String) <> "Valmis · ⚠ mõõdud" OrElse check.Style.ForeColor <> Color.DarkOrange OrElse String.IsNullOrEmpty(check.ToolTipText) Then Throw New InvalidDataException("Mõõtude eemaldamine kaotab ×6 tõendi: real peab olema oranž 'Valmis · ⚠ mõõdud' koos selgitusega.")
        If Not summary.Text.Contains("1 mõõtkava hoiatust") OrElse Not status.Text.Contains("⚠ ") Then Throw New InvalidDataException("Kokkuvõte ja olek peavad mõõtkava hoiatust näitama: " & summary.Text)
        ' Sama algfail kettal muutunud kujul: vahemälu aegub ja analüüs tehakse uuesti.
        Dim cached = prepResults(scaleFixture)
        File.SetLastWriteTimeUtc(scaleFixture, File.GetLastWriteTimeUtc(scaleFixture).AddMinutes(1))
        Await AnalyzeFilesAsync(False)
        If ReferenceEquals(prepResults(scaleFixture), cached) Then Throw New InvalidDataException("Muutunud algfaili mõõtkava analüüs peab uuesti tehtama.")
    End Function
End Class
