Imports System.IO
Imports System.Threading.Tasks
Imports System.Windows.Forms
Imports System.Drawing

Module Program
    <STAThread>
    Public Sub Main(args As String())
        Dim cadSmoke = args.Length > 0 AndAlso args(0) = "--cad-smoke-test"
        Dim stepSmoke = args.Length > 0 AndAlso args(0) = "--step-smoke-test"
        Dim cleanerSmoke = args.Length > 0 AndAlso args(0) = "--clean-smoke-test"
        Dim repairSmoke = args.Length > 0 AndAlso args(0) = "--repair-smoke-test"
        Dim reportOnly = args.Length > 0 AndAlso args(0) = "--diagnostics-report"
        Dim smoke = reportOnly OrElse cadSmoke OrElse stepSmoke OrElse cleanerSmoke OrElse repairSmoke OrElse (args.Length > 0 AndAlso args(0) = "--smoke-test")
        ' 1.6.0: JPG/BMP/GIF/TIFF loetakse System.Drawing-iga (PNG ja PGM loeb DxfSorter.Import ise).
        DxfSorter.Import.ImageImporter.PixelReader = AddressOf BitmapReader.Read
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException)
        AddHandler Application.ThreadException, Sub(sender, e)
                                                   If smoke Then
                                                       Diagnostics.Record("Windows UI smoke test", e.Exception)
                                                       Environment.Exit(1)
                                                   Else
                                                       Diagnostics.ShowError(Nothing, "Kasutajaliidese viga", e.Exception)
                                                   End If
                                               End Sub
        AddHandler AppDomain.CurrentDomain.UnhandledException, Sub(sender, e)
                                                                  Dim failure = TryCast(e.ExceptionObject, Exception)
                                                                  If failure IsNot Nothing Then Diagnostics.Record("Käsitlemata viga", failure)
                                                              End Sub
        AddHandler AppDomain.CurrentDomain.ProcessExit, Sub() Diagnostics.EventInfo("Sulgemine", "ExitCode=" & Environment.ExitCode.ToString() & "; mälu_baiti=" & Environment.WorkingSet.ToString())
        Try
            Diagnostics.Initialize()
            If reportOnly Then
                If args.Length <> 2 Then Throw New ArgumentException("--diagnostics-report väljund.zip")
                Dim until = DateTimeOffset.UtcNow
                Dim report = DxfSorter.DiagnosticReport.Export(Diagnostics.ReportFolders(), args(1), until.AddDays(-7), until)
                Diagnostics.EventInfo("7 päeva arendusraport", System.Text.Json.JsonSerializer.Serialize(report))
                Return
            End If
            PreparedWork.Start()
            Application.SetHighDpiMode(HighDpiMode.SystemAware)
            Application.EnableVisualStyles()
            Application.SetCompatibleTextRenderingDefault(False)
            If cadSmoke OrElse stepSmoke OrElse cleanerSmoke OrElse repairSmoke Then
                If args.Length <> 3 AndAlso Not (cleanerSmoke AndAlso args.Length = 4) Then Throw New ArgumentException(args(0) & " sisendfail väljundkaust [puhastaja: mõõtkava näidis]")
                Dim toolWindow As Form = If(cadSmoke, DirectCast(New CadImportForm(), Form), If(stepSmoke, DirectCast(New StepAssemblyForm(), Form), If(cleanerSmoke, DirectCast(New DrawingCleanerForm(), Form), New ContourRepairForm())))
                AddHandler toolWindow.Shown, Async Sub(sender, e)
                                                 Try
                                                     If cadSmoke Then
                                                         Await DirectCast(toolWindow, CadImportForm).RunSmokeTestAsync(args(1), args(2))
                                                     ElseIf stepSmoke Then
                                                         Await DirectCast(toolWindow, StepAssemblyForm).RunSmokeTestAsync(args(1), args(2))
                                                     ElseIf cleanerSmoke Then
                                                         Await DirectCast(toolWindow, DrawingCleanerForm).RunSmokeTestAsync(args(1), args(2), If(args.Length = 4, args(3), Nothing))
                                                     Else
                                                         Await DirectCast(toolWindow, ContourRepairForm).RunSmokeTestAsync(args(1), args(2))
                                                     End If
                                                     File.WriteAllText(Path.Combine(args(2), If(cadSmoke, "cad-ui-smoke-pass.txt", If(stepSmoke, "step-ui-smoke-pass.txt", If(cleanerSmoke, "clean-ui-smoke-pass.txt", "repair-ui-smoke-pass.txt")))), "PASS: Windowsi aken, analüüs ja eksport.")
                                                     Environment.ExitCode = 0
                                                 Catch ex As Exception
                                                     Diagnostics.Record(args(0) & " Windows UI smoke test", ex)
                                                     Environment.ExitCode = 1
                                                 Finally
                                                     toolWindow.Close()
                                                 End Try
                                             End Sub
                Application.Run(toolWindow)
                Return
            End If
            Dim window As New MainForm() With {.SmokeMode = smoke}
            If smoke Then
                If args.Length < 3 OrElse args.Length > 4 Then Throw New ArgumentException("--smoke-test sisend.dxf väljundkaust [detailide-arv]")
                Dim expectedParts = If(args.Length = 4, Integer.Parse(args(3)), 90)
                AddHandler window.Shown, Async Sub(sender, e)
                                             Try
                                                 Await window.RunSmokeTestAsync(args(1), args(2), expectedParts)
                                                 File.WriteAllText(Path.Combine(args(2), "ui-smoke-pass.txt"), "PASS: Windowsi aken, laadimine, tabel, vigane fail, uus laadimine ja eksport.")
                                                 Environment.ExitCode = 0
                                             Catch ex As Exception
                                                 Diagnostics.Record("Windows UI smoke test", ex)
                                                 Environment.ExitCode = 1
                                             Finally
                                                 window.Close()
                                             End Try
                                         End Sub
            End If
            Application.Run(window)
        Catch ex As Exception
            If smoke Then
                Diagnostics.Record("Käivitamise viga", ex)
                Environment.ExitCode = 1
            Else
                Diagnostics.ShowError(Nothing, "Programmi käivitamine ebaõnnestus", ex)
            End If
        End Try
    End Sub
End Module

Public Class MainForm
    Inherits Form
    Private ReadOnly source As New TextBox With {.Dock = DockStyle.Fill, .ReadOnly = True}
    Private ReadOnly destination As New TextBox With {.Dock = DockStyle.Fill, .ReadOnly = True}
    Private ReadOnly prefix As New TextBox With {.PlaceholderText = "Soovi korral, näiteks EM2746_", .Dock = DockStyle.Fill}
    Private ReadOnly quantityInName As New CheckBox With {.Text = "Lisa failinimesse kogus (_2TK)", .Checked = False, .AutoSize = True}
    Private ReadOnly labels As New CheckBox With {.Text = "Lisa DXF-faili ka detaili infotekst", .AutoSize = True}
    ' Tabel on muudetav ainult sildita režiimis (MainFormChoice.SetUpUnlabelledEditing): Detail, Kogus ja Paksus.
    Private ReadOnly grid As New DataGridView With {.Dock = DockStyle.Fill, .ReadOnly = True, .AutoGenerateColumns = False, .AllowUserToAddRows = False, .AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill}
    ' Avatavad failid: CAD (eraldaja), pilt ja PDF (import), 3D (STEP/IGES).
    Friend Const OpenFilter As String = "Joonised ja pildid (*.dxf;*.dwg;*.pdf;*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.step;*.stp;*.iges;*.igs)|*.dxf;*.dwg;*.pdf;*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.step;*.stp;*.iges;*.igs|DXF ja DWG (*.dxf;*.dwg)|*.dxf;*.dwg|PDF (*.pdf)|*.pdf|Pildid (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff|3D STEP / IGES|*.step;*.stp;*.iges;*.igs"
    Private ReadOnly confirmButton As New Button With {.Text = "Kinnita detailid", .AutoSize = True, .Enabled = False}
    Private ReadOnly save As New Button With {.Text = "Salvesta detailid", .AutoSize = True, .Enabled = False, .Tag = "primary"}
    Private ReadOnly open As New Button With {.Text = "Ava CAD-fail…", .AutoSize = True}
    Private ReadOnly stepButton As New Button With {.Text = "STEP-detailid / koostud", .AutoSize = True}
    Private ReadOnly cleanerButton As New Button With {.Text = "Jooniste puhastaja", .AutoSize = True}
    Private ReadOnly repairButton As New Button With {.Text = "Kontuuride parandaja", .AutoSize = True}
    Private current As DxfSorter.Drawing
    Private busy As Boolean
    Public Sub New()
        AppTheme.Initialize(Me)
        Text = "CAD töölaud 1.6.0" : Size = New Size(1280, 850) : MinimumSize = New Size(1050, 730)
        StartPosition = FormStartPosition.CenterScreen
        Dim layout As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 3, .RowCount = 7, .Padding = New Padding(16), .Tag = "card"}
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        For i = 0 To 4 : layout.RowStyles.Add(New RowStyle(SizeType.AutoSize)) : Next
        layout.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.Controls.Add(New Label With {.Text = "Algne joonis", .AutoSize = True}, 0, 0)
        layout.Controls.Add(source, 1, 0) : layout.Controls.Add(open, 2, 0)
        Dim browse As New Button With {.Text = "Vali kaust…", .AutoSize = True}
        layout.Controls.Add(New Label With {.Text = "Salvestuskaust", .AutoSize = True}, 0, 1)
        layout.Controls.Add(destination, 1, 1) : layout.Controls.Add(browse, 2, 1)
        layout.Controls.Add(New Label With {.Text = "Valikuline eesliide", .AutoSize = True}, 0, 2)
        layout.Controls.Add(prefix, 1, 2)
        layout.Controls.Add(quantityInName, 1, 3)
        layout.Controls.Add(labels, 1, 4)
        layout.Controls.Add(grid, 0, 5) : layout.SetColumnSpan(grid, 3)
        Dim actions As New FlowLayoutPanel With {.AutoSize = True, .FlowDirection = FlowDirection.LeftToRight, .WrapContents = False}
        actions.Controls.Add(confirmButton)
        actions.Controls.Add(save)
        layout.Controls.Add(actions, 1, 6)
        For Each column In New String() {"Name", "Quantity", "Thickness", "EntityCount", "Status"}
            Dim titles = New Dictionary(Of String, String) From {{"Name", "Detail"}, {"Quantity", "Kogus (TK)"}, {"Thickness", "Paksus (mm)"}, {"EntityCount", "Objekte"}, {"Status", "Kontroll"}}
            grid.Columns.Add(New DataGridViewTextBoxColumn With {.Name = column, .HeaderText = titles(column)})
        Next
        SetUpContourChoice()
        SetUpUnlabelledEditing()
        Dim workspace As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 2, .RowCount = 1, .Padding = New Padding(18)}
        workspace.ColumnStyles.Add(New ColumnStyle(SizeType.Absolute, 260))
        workspace.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        Dim navigation As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 8, .Padding = New Padding(0, 0, 16, 0)}
        navigation.RowStyles.Add(New RowStyle(SizeType.Absolute, 115))
        For index = 1 To 6 : navigation.RowStyles.Add(New RowStyle(SizeType.Absolute, 62)) : Next
        navigation.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        navigation.Controls.Add(New Label With {.Text = "CAD", .Dock = DockStyle.Fill, .Font = New Font("Segoe UI", 23, FontStyle.Bold)}, 0, 0)
        Dim dxfButton As New Button With {.Text = "DXF-detailid", .Dock = DockStyle.Fill, .Tag = "primary"}
        stepButton.Dock = DockStyle.Fill
        cleanerButton.Dock = DockStyle.Fill
        repairButton.Dock = DockStyle.Fill
        navigation.Controls.Add(dxfButton, 0, 1)
        navigation.Controls.Add(stepButton, 0, 2)
        navigation.Controls.Add(cleanerButton, 0, 3)
        navigation.Controls.Add(repairButton, 0, 4)
        Dim importButton As New Button With {.Text = "CAD import ja PDF", .Dock = DockStyle.Fill}
        navigation.Controls.Add(importButton, 0, 5)
        AddHandler importButton.Click, Sub()
                                           If busy Then Return
                                           Using window As New CadImportForm()
                                               window.ShowDialog(Me)
                                           End Using
                                       End Sub
        Dim logs As New Button With {.Text = "Ava logid", .Dock = DockStyle.Fill}
        navigation.Controls.Add(logs, 0, 6)
        AddHandler logs.Click, Sub() Diagnostics.OpenFolder(Me)
        navigation.Controls.Add(New Label With {.Text = "Detailide eraldamine" & Environment.NewLine & "STEP-koostude avamine" & Environment.NewLine & "DXF-ide puhastamine" & Environment.NewLine & "Kontuuride parandamine", .Dock = DockStyle.Fill, .Tag = "muted", .Padding = New Padding(0, 12, 0, 0)}, 0, 7)
        Dim content As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 2}
        content.RowStyles.Add(New RowStyle(SizeType.Absolute, 94))
        content.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        content.Controls.Add(AppTheme.Header("DXF-detailid", "Eralda detailid, vali failinimed ja salvesta paksuse järgi kaustadesse."), 0, 0)
        content.Controls.Add(layout, 0, 1)
        workspace.Controls.Add(navigation, 0, 0)
        workspace.Controls.Add(content, 1, 0)
        Controls.Add(workspace)
        AppTheme.Apply(Me)
        AddHandler dxfButton.Click, Sub() grid.Focus()
        AddHandler open.Click, AddressOf LoadDrawing
        AddHandler browse.Click, Sub()
                                     Using dialog As New FolderBrowserDialog With {.Description = "Vali kaust, kuhu luua paksuse järgi alamkaustad", .UseDescriptionForTitle = True}
                                         If dialog.ShowDialog() = DialogResult.OK Then destination.Text = dialog.SelectedPath
                                     End Using
                                 End Sub
        AddHandler save.Click, AddressOf SaveDrawing
        AddHandler stepButton.Click, Sub()
                                         If busy Then Return
                                         Using window As New StepAssemblyForm()
                                             window.ShowDialog(Me)
                                         End Using
                                     End Sub
        AddHandler cleanerButton.Click, Sub()
                                            If busy Then Return
                                            Using window As New DrawingCleanerForm()
                                                window.ShowDialog(Me)
                                            End Using
                                        End Sub
        AddHandler repairButton.Click, Sub()
                                           If busy Then Return
                                           Using window As New ContourRepairForm()
                                               window.ShowDialog(Me)
                                           End Using
                                       End Sub
        AddHandler FormClosing, Sub(sender, e)
                                    If busy AndAlso e.CloseReason = CloseReason.UserClosing Then
                                        e.Cancel = True
                                    End If
                                End Sub
    End Sub
    Private Sub SetBusy(value As Boolean)
        busy = value
        Diagnostics.EventInfo("Programmi olek", "MainForm; busy=" & value.ToString(), source.Text, "state_changed")
        open.Enabled = Not value
        stepButton.Enabled = Not value
        cleanerButton.Enabled = Not value
        repairButton.Enabled = Not value
        confirmButton.Enabled = Not value AndAlso current IsNot Nothing AndAlso current.Mode = DxfSorter.DrawingMode.Unlabelled
        UpdateSave()
        UseWaitCursor = value
    End Sub
    Private Async Sub LoadDrawing(sender As Object, e As EventArgs)
        If busy Then Return
        Dim filename As String = Nothing
        Try
            Using dialog As New OpenFileDialog With {.Filter = OpenFilter, .CheckFileExists = True}
                If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
                filename = dialog.FileName
            End Using
            Diagnostics.ObserveFile(filename, "CAD-fail valitud")
            ' 1.6.0: pilt või PDF → DXF importaknas (eelvaade, lävi, mõõtkava), seejärel eraldajasse sildita režiimis.
            If Path.GetExtension(filename).Equals(".pdf", StringComparison.OrdinalIgnoreCase) OrElse DxfSorter.Import.ImageImporter.IsRaster(filename) Then
                Dim imported As String = Nothing
                Using window As New ImportForm(filename)
                    If window.ShowDialog(Me) <> DialogResult.OK OrElse window.ResultPath Is Nothing Then Return
                    imported = window.ResultPath
                End Using
                Await LoadFileAsync(imported, filename)
                Return
            End If
            If {".step", ".stp"}.Contains(Path.GetExtension(filename).ToLowerInvariant()) Then
                Using window As New StepAssemblyForm(filename, destination.Text, prefix.Text, quantityInName.Checked)
                    window.ShowDialog(Me)
                End Using
                Return
            End If
            If {".iges", ".igs"}.Contains(Path.GetExtension(filename).ToLowerInvariant()) Then
                Using window As New CadImportForm(filename)
                    window.ShowDialog(Me)
                End Using
                Return
            End If
            If Path.GetExtension(filename).Equals(".dwg", StringComparison.OrdinalIgnoreCase) OrElse DxfSorter.Drawing.IsDwgFile(filename) Then
                Dim original = filename
                Dim folder = DxfSorter.PreparedFolders.NewFolder()
                Dim converted = Path.Combine(folder, Path.GetFileNameWithoutExtension(filename) & ".dxf"), reason As String = Nothing, skipped As String = Nothing
                Dim skippedGeometry As String = Nothing
                Dim dwgConverted As Boolean
                SetBusy(True)
                Try
                    dwgConverted = Await Task.Run(Function() DxfSorter.NativeDwgConversion.TryConvertForExtraction(original, converted, reason, skipped, skippedGeometry, Sub(message) Diagnostics.EventInfo("DWG-i eelkontroll", message, original)))
                    If Not dwgConverted Then Diagnostics.Warn("DWG teisendus", "Sisseehitatud DWG-lugeja ei saanud joonist detailide eraldamiseks teisendada: " & reason, original)
                Finally
                    SetBusy(False)
                End Try
                If Not dwgConverted Then
                    ' Varem avanes puhastaja vaikselt ja põhjus jäi ainult logisse: kasutaja ei saanud teada, miks detaile ei eraldatud.
                    MessageBox.Show(Me, "Sisseehitatud DWG-lugeja ei saanud joonist detailide eraldamiseks teisendada:" & vbCrLf & reason & vbCrLf & vbCrLf & "Salvesta joonis CAD-programmis DXF-ina (AutoCAD 2000 või uuem) ja ava uuesti. Täpsem info: Ava logid.", "DWG: detaile ei eraldata", MessageBoxButtons.OK, MessageBoxIcon.Warning)
                    Return
                End If
                ' Objekt, mida DXF-i ei saa kirjutada, võib olla detaili kontuur või ava; olekuriba hoiatus kirjutatakse detailide laadimisel üle, seepärast küsi.
                If skipped IsNot Nothing Then Diagnostics.Warn("DWG teisendus", DxfSorter.NativeDwgConversion.DescribeSkipped(skipped, skippedGeometry), original)
                If skippedGeometry IsNot Nothing AndAlso MessageBox.Show(Me, DxfSorter.NativeDwgConversion.DescribeSkipped(skipped, skippedGeometry) & vbCrLf & vbCrLf & "Kas jätkata?", "DWG teisendus", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) <> DialogResult.Yes Then Return
                ' 1.6.0: ka siltideta DWG läheb eraldajasse (sildita režiim).
                Await LoadFileAsync(converted, original)
                Return
            End If
            Dim sourceFile = filename
            filename = CadBridge.Prepare(Me, filename)
            SetBusy(True)
            Try
                filename = Await DrawingInputPreparation.PrepareIfRequiredAsync(Me, filename, forPartExtraction:=True)
            Finally
                SetBusy(False)
            End Try
            ' 1.6.0: iga joonis läheb eraldajasse; siltideta joonis on sildita režiimis (Drawing.Mode = Unlabelled), puhastaja on eraldi tööriist.
            Await LoadFileAsync(filename, If(String.Equals(filename, sourceFile, StringComparison.OrdinalIgnoreCase), Nothing, sourceFile))
        Catch ex As OperationCanceledException
            Diagnostics.EventInfo("CAD-i avamine", "Kasutaja katkestas importimise.")
        Catch ex As Exception
            Diagnostics.ShowError(Me, "Joonise laadimine ebaõnnestus", ex, filename)
        End Try
    End Sub
    Friend Async Function LoadFileAsync(filename As String, Optional original As String = Nothing) As Task
        Dim requested = filename
        If busy Then Throw New InvalidOperationException("Joonise töötlemine juba käib.")
        SetBusy(True)
        Diagnostics.ObserveFile(filename, "DXF-faili töötlemine")
        Using operation = Diagnostics.BeginOperation("DXF-detailide laadimine", "Sisend=" & filename, filename)
            Try
                Diagnostics.EventInfo("Joonise laadimine", filename)
                Try
                    Diagnostics.EventInfo("DXF-i objektide ja probleemide analüüs", Await Task.Run(Function() DxfSorter.DxfPreparation.Describe(filename)))
                Catch ex As Exception
                    Diagnostics.Record("DXF-i diagnostika", ex, filename)
                End Try
                filename = Await DrawingInputPreparation.PrepareIfRequiredAsync(Me, filename, forPartExtraction:=True)
                source.Text = filename
                current = Nothing
                grid.Rows.Clear()
                grid.Columns("Status").ToolTipText = ""
                ' Only immutable file data crosses the thread boundary. Dialogs and
                ' controls stay on the UI thread and are not captured by the worker.
                Dim loaded = Await Task.Run(Function() New DxfSorter.Drawing(filename))
                ' Andmefaili algfail: peaakna teisendatud või ettevalmistatud joonise puhul kasutaja valitud fail.
                loaded.OriginalFile = If(original, If(String.Equals(filename, requested, StringComparison.OrdinalIgnoreCase), Nothing, requested))
                ' Explicit rows avoid reflection-based binding and deferred getters
                ' being evaluated during DataGridView painting outside the load catch.
                For Each part In loaded.Parts
                    AddPartRow(part)
                    If part.Status <> "Valmis" Then Diagnostics.Problem("Detaili eraldamine", part.Name & ": " & part.Status, filename)
                Next
                For Each warning In loaded.Warnings : Diagnostics.Warn("Detailide analüüsi hoiatus", warning, filename) : Next
                current = loaded
                Diagnostics.EventInfo("Detailide analüüs", "Faile/detailide ridu=" & loaded.Parts.Count.ToString() & Environment.NewLine & String.Join(Environment.NewLine, loaded.Warnings) & Environment.NewLine & String.Join(Environment.NewLine, loaded.Parts.Select(Function(p) p.Name & "; kogus=" & p.Quantity.ToString() & "; paksus=" & p.Thickness & "; objekte=" & p.EntityCount.ToString() & "; kontroll=" & p.Status)))
                grid.Columns("Status").ToolTipText = String.Join(Environment.NewLine, loaded.Warnings)
                ApplyModeToGrid(loaded)
                operation.Complete("Detailide ridu=" & loaded.Parts.Count.ToString() & "; režiim=" & loaded.Mode.ToString())
            Catch
                current = Nothing
                grid.Rows.Clear()
                Throw
            Finally
                SetBusy(False)
            End Try
        End Using
        OfferContourChoice()
    End Function
    Private Async Sub SaveDrawing(sender As Object, e As EventArgs)
        If busy OrElse current Is Nothing Then Return
        Try
            If destination.Text = "" Then
                MessageBox.Show(Me, "Vali kõigepealt salvestuskaust.") : Return
            End If
            Dim drawing = current
            Dim skipped = drawing.Parts.Where(Function(p) Not p.IsReady).Count()
            If skipped > 0 AndAlso MessageBox.Show(Me, $"{skipped} detaili jääb vea tõttu salvestamata. Kas salvestada ülejäänud?", "Kontrolli detaile", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) <> DialogResult.Yes Then Return
            Dim folder = destination.Text, namePrefix = prefix.Text, include = labels.Checked, includeQuantity = quantityInName.Checked
            SetBusy(True)
            Using operation = Diagnostics.BeginOperation("DXF-detailide salvestamine", System.Text.Json.JsonSerializer.Serialize(New With {.source = source.Text, .folder = folder, .prefix = namePrefix, .include_labels = include, .include_quantity = includeQuantity, .detail_count = drawing.Parts.Count, .skipped_parts = skipped}))
                Try
                    Dim created = Await Task.Run(Function() drawing.Export(folder, namePrefix, include, includeQuantity))
                    operation.Complete("Faile=" & created.Count.ToString() & Environment.NewLine & String.Join(Environment.NewLine, created))
                Finally
                    SetBusy(False)
                End Try
            End Using
            ReportFailedSaves(drawing)
        Catch ex As Exception
            Diagnostics.ShowError(Me, "Salvestamine ebaõnnestus", ex, source.Text)
        End Try
    End Sub
    Friend Async Function RunSmokeTestAsync(filename As String, folder As String, expectedParts As Integer) As Task
        AppTheme.CheckButtonLayout(Me)
        Await LoadFileAsync(filename)
        If current.Parts.Count <> expectedParts OrElse grid.Rows.Count <> expectedParts OrElse Not save.Enabled Then Throw New Exception($"Näidis peab kuvama {expectedParts} detaili ja võimaldama salvestamist.")
        Directory.CreateDirectory(folder)
        Dim invalid = Path.Combine(folder, "invalid.dxf")
        File.WriteAllText(invalid, "not a DXF")
        Try
            Await LoadFileAsync(invalid)
            Throw New Exception("Vigane DXF peab andma veateate.")
        Catch ex As FormatException
            ' Expected for a nonnumeric group code.
        Catch ex As InvalidDataException
            ' Expected for incomplete group-code/value data.
        Finally
            File.Delete(invalid)
        End Try
        If current IsNot Nothing OrElse save.Enabled OrElse grid.Rows.Count <> 0 OrElse Not open.Enabled Then Throw New Exception("Laadimisvea järel peab olek taastuma.")
        Await LoadFileAsync(filename)
        If current Is Nothing OrElse grid.Rows.Count <> expectedParts OrElse Not save.Enabled Then Throw New Exception("Uuesti laadimine ebaõnnestus.")
        ' Exercise the exact reported failure through the async UI load path.
        Using cad As New FileStream(filename, FileMode.Open, FileAccess.ReadWrite, FileShare.Read)
            Await LoadFileAsync(filename)
            If current Is Nothing OrElse grid.Rows.Count <> expectedParts Then Throw New Exception("Jagatud CAD-faili laadimine ebaõnnestus.")
        End Using
        Using exclusive As New FileStream(filename, FileMode.Open, FileAccess.ReadWrite, FileShare.None)
            Try
                Await LoadFileAsync(filename)
                Throw New Exception("Täielik faililukk peab andma veateate.")
            Catch ex As IOException
                If Not ex.Message.Contains("Sulge joonis") Then Throw
            End Try
        End Using
        If current IsNot Nothing OrElse save.Enabled OrElse Not open.Enabled Then Throw New Exception("Faililuku järel peab olema võimalik uuesti laadida.")
        Await LoadFileAsync(filename)
        Dim loaded = current
        Dim files = Await Task.Run(Function() loaded.Export(folder, "EM2746_"))
        If files.Count <> expectedParts Then Throw New Exception($"Eksport peab looma {expectedParts} DXF-faili.")
        Await ValikuAken.RunSmokeTestAsync(Me)
    End Function
End Class
