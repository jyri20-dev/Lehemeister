Imports System.IO
Imports System.Threading.Tasks
Imports System.Windows.Forms
Imports System.Drawing

Module Program
    Private ReadOnly NamingFile As String = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DxfSorter", "nimed.txt")

    Private Function ReadNaming() As Boolean
        Try
            Return File.Exists(NamingFile) AndAlso File.ReadAllText(NamingFile).Trim() = "originaal"
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            Return False
        End Try
    End Function

    ' 1.13.47: kasutajaliidese keel (fail keel.txt: et / en / ru). Testid kasutavad alati eesti keelt.
    Private ReadOnly LanguageFile As String = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DxfSorter", "keel.txt")

    Private Function ReadLanguage() As String
        Try
            Return If(File.Exists(LanguageFile), File.ReadAllText(LanguageFile).Trim(), "et")
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            Return "et"
        End Try
    End Function

    Friend Sub SaveLanguage(code As String)
        Try
            Directory.CreateDirectory(Path.GetDirectoryName(LanguageFile))
            File.WriteAllText(LanguageFile, code)
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            Diagnostics.Record("Keele salvestamine", ex)
        End Try
    End Sub

    Friend Sub SaveNaming()
        Try
            Directory.CreateDirectory(Path.GetDirectoryName(NamingFile))
            File.WriteAllText(NamingFile, If(OutputNaming.KeepOriginalName, "originaal", "lisandiga"))
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            Diagnostics.Record("Nimevaliku salvestamine", ex)
        End Try
    End Sub

    <STAThread>
    Public Sub Main(args As String())
        If args.Length > 0 AndAlso (args(0) = "--sorter-host" OrElse args(0) = "--dwg-convert") Then
            Environment.ExitCode = FinestSteelCalculator.App.Wpf.Services.DrawingPrepHost.RunWorker(args)
            Return
        End If
        If args.Length > 0 AndAlso args(0) = WorkspaceUpdate.ApplySwitch Then
            WorkspaceUpdate.ApplyAndRestart(args)
            Return
        End If
        ' 1.29.0: omaniku võtme tööriist (võtme loomine, NAS-i väljakutse allkirjastamine). Ei vaja NAS-i ega sisselogimist –
        ' seda kasutatakse just siis, kui haldusesse ei saa. --omanik-kontroll <kaust>: sama loogika enesekontroll ilma aknata.
        If args.Length > 0 AndAlso args(0) = OwnerKeyForm.CheckSwitch Then
            Environment.ExitCode = 1
            If args.Length <> 2 Then Return
            Dim problem As String
            Try
                problem = OwnerKey.RunCheck(args(1))
            Catch ex As Exception
                problem = ex.GetType().Name & ": " & ex.Message
            End Try
            File.WriteAllText(Path.Combine(args(1), "omaniku-voti-kontroll.txt"), If(problem = "", "PASS: omaniku võti – loomine, krüptitud fail, allkiri ja kontroll.", "FAIL: " & problem))
            If problem = "" Then Environment.ExitCode = 0
            Return
        End If
        If args.Length > 0 AndAlso args(0) = OwnerKeyForm.Switch Then
            DxfSorter.UiText.Language = ReadLanguage()
            Application.SetHighDpiMode(HighDpiMode.SystemAware)
            Application.EnableVisualStyles()
            Application.SetCompatibleTextRenderingDefault(False)
            Using ownerTool As New OwnerKeyForm()
                Application.Run(ownerTool)
            End Using
            Return
        End If
        Dim restarted = args.Length > 0 AndAlso args(0) = WorkspaceUpdate.RestartSwitch
        If restarted Then WorkspaceUpdate.CleanAfterRestart(args)
        ' 1.17.0: Windowsiga koos käivitatud Lehemeister jääb vaikselt teavitusalale.
        Dim background = args.Length > 0 AndAlso args(0) = MainForm.BackgroundArgument
        Dim cleanerSmoke = args.Length > 0 AndAlso args(0) = "--clean-smoke-test"
        Dim reportOnly = args.Length > 0 AndAlso args(0) = "--diagnostics-report"
        Dim calculatorSmoke = args.Length > 0 AndAlso args(0) = "--calculator-smoke-test"
        Dim bendSmoke = args.Length > 0 AndAlso args(0) = "--bend-smoke-test"
        Dim smoke = calculatorSmoke OrElse reportOnly OrElse cleanerSmoke OrElse bendSmoke OrElse (args.Length > 0 AndAlso args(0) = "--smoke-test")
        ' 1.6.0: JPG/BMP/GIF/TIFF loetakse System.Drawing-iga (PNG ja PGM loeb DxfSorter.Import ise).
        DxfSorter.Import.ImageImporter.PixelReader = AddressOf BitmapReader.Read
        ' 1.13.42: päise linnuke "Originaalnimi" (fail nimed.txt). Testid kasutavad alati vaikimisi nimesid.
        OutputNaming.KeepOriginalName = Not smoke AndAlso ReadNaming()
        DxfSorter.UiText.Language = If(smoke, "et", ReadLanguage())
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException)
        ' 1.13.95: rullik ei muuda valikuloendi ega arvuvälja väärtust (ainult klõpsates).
        Application.AddMessageFilter(New WheelGuard())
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
            If calculatorSmoke Then
                If args.Length <> 2 Then Throw New ArgumentException("--calculator-smoke-test aruandefail")
                Using smokeWindow As New Form With {.Text = "Lehemeister", .ClientSize = New Size(1120, 770)}
                    Using pane As New CalculatorHost
                        smokeWindow.Controls.Add(pane)
                        AddHandler smokeWindow.Shown, Sub()
                                                     Try
                                                         Dim calculator = FinestSteelCalculator.App.Wpf.App.OpenEmbedded(Sub() pane.Hide())
                                                         If calculator Is Nothing Then Throw New InvalidOperationException("Kalkulaator ei avanenud.")
                                                         pane.Attach(calculator)
                                                         If calculator.Content Is Nothing Then Throw New InvalidOperationException("Kalkulaatori töövaade on tühi.")
                                                         Dim files = FinestSteelCalculator.Infrastructure.Persistence.WorkspacePaths.Assets
                                                         If Not File.Exists(Path.Combine(files, "Engines", "packingsolver_irregular.exe")) OrElse
                                                             Not File.Exists(Path.Combine(files, "ConfigDefaults", "settings.json")) Then
                                                             Throw New InvalidDataException("Kalkulaatori mootor või vaikeseaded on paketist puudu.")
                                                         End If
                                                         File.WriteAllText(args(1), "PASS: Kalkulaator sama EXE töövaatena; mootor ja vaikefailid EXE-st.")
                                                     Finally
                                                         FinestSteelCalculator.App.Wpf.App.CloseEmbedded()
                                                         smokeWindow.Close()
                                                     End Try
                                                 End Sub
                        Application.Run(smokeWindow)
                    End Using
                End Using
                Return
            End If
            If cleanerSmoke Then
                If args.Length <> 3 Then Throw New ArgumentException(args(0) & " sisendfail väljundkaust")
                Dim toolWindow As New DrawingCleanerForm()
                AddHandler toolWindow.Shown, Async Sub(sender, e)
                                                 Try
                                                     If Directory.Exists(args(1)) Then
                                                         Await toolWindow.RunBatchSmokeTestAsync(args(1), args(2))
                                                     Else
                                                         Await toolWindow.RunSmokeTestAsync(args(1), args(2))
                                                         Await DrawingAttachmentForm.CheckMarkingAsync(toolWindow, args(1), args(2))
                                                         Await ShareSendForm.CheckComposerAsync(toolWindow, args(1), args(2))
                                                         Await ShareInboxForm.CheckDiscussionAsync(toolWindow, args(1), args(2))
                                                         ShareRecipientsForm.CheckPicker(toolWindow, args(2))
                                                     End If
                                                     File.WriteAllText(Path.Combine(args(2), "clean-ui-smoke-pass.txt"), "PASS: Windowsi aken, analüüs ja eksport.")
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
            If bendSmoke Then
                ' Painde kontrolli testi skaleeringut matkitakse kirja suurusega, mitte Windowsi DPI-ga.
                If args.Length < 2 OrElse args.Length > 5 Then Throw New ArgumentException("--bend-smoke-test väljundkaust [profiil.step [plaat.step [PDF-näidiste kaust]]]")
                Directory.CreateDirectory(args(1))
                Dim failures As New List(Of String)
                For Each factor In New Single() {1.0F, 1.25F, 1.5F, 2.0F}
                    Using bendWindow As New BendCheckForm()
                        If factor > 1 Then bendWindow.Font = New Font(bendWindow.Font.FontFamily, bendWindow.Font.Size * factor)
                        bendWindow.Show()
                        Application.DoEvents()
                        Dim problem = bendWindow.RunSmokeChecks(If(args.Length >= 3, args(2), Nothing), If(args.Length >= 4, args(3), Nothing),
                            If(args.Length = 5, args(4), Nothing))
                        If problem IsNot Nothing Then failures.Add((factor * 100).ToString("0") & " %: " & problem)
                        If factor = 1.0F Then bendWindow.SavePressSceneChecks(args(1))
                        bendWindow.Close()
                    End Using
                    ' PDF Painutusse: nupud peavad jääma nähtavaks ka madalama aknaga (kasutaja 14.12.2026: nupud kadusid alt).
                    If args.Length = 5 Then
                        Using importWindow As New ImportForm(Path.Combine(args(4), "laotus.pdf"), forBending:=True)
                            If factor > 1 Then importWindow.Font = New Font(importWindow.Font.FontFamily, importWindow.Font.Size * factor)
                            importWindow.Show()
                            importWindow.Size = New Size(1100, 640)
                            Application.DoEvents()
                            Dim problem = importWindow.ButtonsVisibleProblem()
                            If problem IsNot Nothing Then failures.Add((factor * 100).ToString("0") & " %: PDF Painutusse — " & problem)
                            importWindow.Close()
                        End Using
                    End If
                    ' Päis: kolme tööülesande nupud peavad mahtuma ka suurema kirjaga.
                    Using mainWindow As New MainForm()
                        If factor > 1 Then mainWindow.Font = New Font(mainWindow.Font.FontFamily, mainWindow.Font.Size * factor)
                        mainWindow.Show()
                        Application.DoEvents()
                        Try
                            AppTheme.CheckButtonLayout(mainWindow)
                            If factor = 1.0F Then mainWindow.SaveWorkspacePreviews(args(1))
                        Catch ex As InvalidOperationException
                            failures.Add((factor * 100).ToString("0") & " %: põhiakna päis — " & ex.Message)
                        End Try
                        mainWindow.Close()
                    End Using
                Next
                ' Painde kontroll põhiakna sees: päis on ühine ja Esc annab põhiaknale teada.
                Using host As New Form With {.Size = New Size(1200, 820), .StartPosition = FormStartPosition.CenterScreen, .Text = "Põhiaken"}
                    Dim inside As New BendCheckForm()
                    Dim backCount = 0
                    AddHandler inside.BackRequested, Sub() backCount += 1
                    inside.UseEmbedded()
                    host.Controls.Add(inside)
                    inside.Show()
                    host.Show()
                    Application.DoEvents()
                    If inside.TopLevel OrElse Not inside.Visible Then failures.Add("Põhiakna sees: painde kontroll ei ole põhiakna sisse pandud")
                    If inside.MainMenuStrip.Visible Then failures.Add("Põhiakna sees: Painutuse menüüriba on kahekordselt nähtav")
                    If Not inside.CheckEmbeddedEscape() OrElse backCount <> 1 Then failures.Add("Põhiakna sees: Esc ei andnud põhiaknale teada")
                    Application.DoEvents()
                    If inside.Controls.OfType(Of StatusStrip)().Any(Function(strip) strip.Visible) Then failures.Add("Põhiakna sees: painde kontrollil on oma olekuriba (kahekordne)")
                    host.Close()
                End Using
                If failures.Count > 0 Then Throw New InvalidOperationException(String.Join(Environment.NewLine, failures))
                File.WriteAllText(Path.Combine(args(1), "bend-ui-smoke-pass.txt"), "PASS: Painde kontrolli aken tekstisuurusega 100/125/150/200 %: sisend, piirangud, STEP/DXF-import, painde valik laotuselt, Tab, Shift+Tab, Esc, abitekstid ja kitsas aken." &
                    Environment.NewLine & "PASS: Painde kontroll avaneb põhiakna sees ja Esc viib tagasi." &
                    If(args.Length = 5, Environment.NewLine & "PASS: PDF-i külgvaade, laotuse kontuur ja paindejooned Painutuse aknas.", ""))
                Environment.ExitCode = 0
                Return
            End If
            ' 1.13.75: üks Lehemeister korraga – uus käivitus toob töötava (ka teavitusalasse peidetud) akna ette ja lõpetab.
            If Not smoke AndAlso Not SingleInstance.Claim(restarted) Then
                If background Then Return
                Dim wakeReply = SingleInstance.WakeRunning()
                If wakeReply = SingleInstance.WakeAnswer.Answered Then Return
                ' 1.44.3 (Jüri 26.12.2026: "klikan ka lehemeistrile see ei lähe ka tööle enam midagi ei tee"): töötav Lehemeister ei vastanud.
                ' Enne lõpetas uus käivitus vaikselt ja ekraanile ei tulnud midagi. Nüüd korratakse äratust 12 s ja siis küsitakse, kas sulgeda vana ja käivitada uuesti.
                If Not SingleInstance.ReplaceStuck(wakeReply) Then Return
            End If
            Dim window As New MainForm() With {.SmokeMode = smoke}
            If Not smoke Then SingleInstance.Listen(window, AddressOf window.RestoreFromOtherLaunch)
            If background Then window.PrepareBackgroundStart()
            ' Uuendused: kontroll käivitamisel (mitte kohe pärast uuendamist) ja edaspidi iga 10 minuti järel.
            ' 1.17.0 (kasutaja 23.12.2026): programm ainult näitab uuendusriba; paigaldab alles siis, kui kasutaja vajutab nuppu.
            ' NAS-i kasutaja enne uuendusi (kasutaja 15.12.2026): sisselogimine ja lubatud tööülesanded.
            If Not smoke Then AddHandler window.Shown, Async Sub(sender, e)
                                                          If Not Await window.StartAccountAsync() Then Return
                                                          Await window.StartUpdateChecksAsync(Not restarted)
                                                      End Sub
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
            SingleInstance.Release()
            window.PendingUpdate?.StartHelper()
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
    ' Avatavad failid: DXF/DWG (eraldaja), pilt ja PDF (import → sildita režiim).
    Friend Const OpenFilter As String = "Joonised ja pildid (DXF, DWG, PDF, GEO, IGES, SVG, PLT, pilt)|*.dxf;*.dwg;*.geo;*.igs;*.iges;*.svg;*.plt;*.hpgl;*.pdf;*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff|DXF ja DWG (*.dxf;*.dwg)|*.dxf;*.dwg|PDF (*.pdf)|*.pdf|Pildid (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff"
    Friend Const CadFilter As String = "DXF ja DWG (*.dxf;*.dwg)|*.dxf;*.dwg|DXF (*.dxf)|*.dxf|DWG (*.dwg)|*.dwg"
    Private ReadOnly confirmButton As New Button With {.Text = "Kinnita detailid", .AutoSize = True, .Enabled = False}
    Private ReadOnly save As New Button With {.Text = "Salvesta detailid", .AutoSize = True, .Enabled = False, .Tag = "primary"}
    Private ReadOnly open As New Button With {.Text = "Ava joonis…", .AutoSize = True}
    Private ReadOnly cleanerButton As New Button With {.Text = "Jooniste puhastaja", .AutoSize = True, .Tag = "workspace-tab"}
    ' Puuduvate mõõtude lisamine eraldi tööülesandena (1.13.90, kasutaja 22.12.2026).
    Private ReadOnly measureButton As New Button With {.Text = "Mõõdumeister", .AutoSize = True, .Tag = "workspace-tab"}
    Private ReadOnly bendButton As New Button With {.Text = "Painutus", .AutoSize = True, .Tag = "workspace-tab"}
    ' 1.22.0 (kasutaja 23.12.2026): lahtilaotuse joonestamine eraldi tööülesandena (SketchForm), õigus "sketch".
    Private ReadOnly sketchButton As New Button With {.Text = "Joonestus", .AutoSize = True, .Tag = "workspace-tab"}
    ' Kalkulaator (programm Calculaator) päises eraldi nupuna, kasutaja 19.12.2026; avab paigaldatud programmi (CalculatorLauncher).
    Private ReadOnly calculatorButton As New Button With {.Text = "Kalkulaator", .AutoSize = True, .Tag = "workspace-tab", .AccessibleName = "Ava kalkulaator"}
    Private current As DxfSorter.Drawing
    Private busy As Boolean
    ' Painde kontroll avaneb põhiakna sees, mitte eraldi aknas: vaated vahetuvad selles paneelis ja "← Tagasi" toob CAD-vaate tagasi.
    Private ReadOnly viewHost As New Panel With {.Dock = DockStyle.Fill}
    ' Uuenduse riba päise all: nähtav alati, kui serveris on uuem versioon või uuendus käib (jaluse teated ei kirjuta seda üle).
    Private ReadOnly updateBanner As New TableLayoutPanel With {.Dock = DockStyle.Top, .AutoSize = True, .ColumnCount = 3, .RowCount = 1, .Visible = False,
        .Padding = New Padding(18, 6, 18, 6), .Tag = "update-banner"}
    Private ReadOnly updateBannerText As New Label With {.AutoSize = True, .Anchor = AnchorStyles.Left, .Font = New Font("Segoe UI", 10.5F, FontStyle.Bold)}
    Private ReadOnly updateBannerBar As New ProgressBar With {.Style = ProgressBarStyle.Marquee, .MarqueeAnimationSpeed = 30, .Size = New Size(180, 16),
        .Anchor = AnchorStyles.Left, .Visible = False}
    Private ReadOnly updateBannerButton As New Button With {.Text = "Uuenda kohe", .AutoSize = True, .Anchor = AnchorStyles.Right, .Tag = "primary", .Visible = False}
    Private extractorView As Control
    ' Kalkulaator akna sees nagu teised vaated (kasutaja 19.12.2026); luuakse esimesel avamisel.
    Private calculatorView As CalculatorHost
    Private bendView As BendCheckForm
    ' Jooniste puhastaja samas aknas (14.12.2026; enne eraldi dialoog).
    Private cleanerView As DrawingCleanerForm
    Private measureView As DimensionForm
    Private sketchView As SketchForm
    Private baseTitle As String = ""
    Private extractorTaskButton As Button
    Private ReadOnly tips As New ToolTip()
    Public Sub New()
        AppTheme.Initialize(Me)
        Text = AppTheme.ProductName & " " & GetType(MainForm).Assembly.GetName().Version.ToString(3)
        Size = New Size(1280, 850) : MinimumSize = New Size(1050, 730)
        StartPosition = FormStartPosition.CenterScreen
        ' 1.13.78 (kasutaja 22.12.2026: "pidi suuremaks venitama, siis oli näha jälle"): väiksel ekraanil või suure skaleeringuga
        ' avaneb põhiaken kohe täisekraanil, et vaated ja nupud mahuksid ilma venitamata.
        If AppTheme.CompactScreen Then WindowState = FormWindowState.Maximized
        Dim inputCard As New TableLayoutPanel With {.Dock = DockStyle.Fill, .AutoSize = True, .ColumnCount = 3, .RowCount = 5, .Padding = New Padding(18, 12, 18, 12), .Tag = "card"}
        inputCard.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        inputCard.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        inputCard.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        For i = 0 To 4 : inputCard.RowStyles.Add(New RowStyle(SizeType.AutoSize)) : Next
        open.Tag = "primary"
        inputCard.Controls.Add(New Label With {.Text = "Algne joonis", .AutoSize = True, .Anchor = AnchorStyles.Left}, 0, 0)
        inputCard.Controls.Add(source, 1, 0) : inputCard.Controls.Add(open, 2, 0)
        Dim browse As New Button With {.Text = "Vali kaust…", .AutoSize = True}
        inputCard.Controls.Add(New Label With {.Text = "Salvestuskaust", .AutoSize = True, .Anchor = AnchorStyles.Left}, 0, 1)
        inputCard.Controls.Add(destination, 1, 1) : inputCard.Controls.Add(browse, 2, 1)
        inputCard.Controls.Add(New Label With {.Text = "Valikuline eesliide", .AutoSize = True}, 0, 2)
        inputCard.Controls.Add(prefix, 1, 2)
        inputCard.Controls.Add(quantityInName, 1, 3)
        inputCard.Controls.Add(labels, 1, 4)
        For Each field As Control In {source, destination, prefix}
            field.Dock = DockStyle.None
            field.Anchor = AnchorStyles.Left Or AnchorStyles.Right
        Next
        Dim results As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 3,
            .Tag = "card", .Padding = New Padding(18, 12, 18, 12), .Margin = New Padding(3, 10, 3, 3)}
        results.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        results.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        results.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        results.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        Dim gridTitle As New Label With {.Text = "Detailid", .AutoSize = True, .Font = New Font("Segoe UI", 13, FontStyle.Bold), .Margin = New Padding(0, 6, 0, 6)}
        results.Controls.Add(gridTitle, 0, 0)
        Dim listHost As New Panel With {.Dock = DockStyle.Fill, .Margin = Padding.Empty}
        ' Tühi loend on ühtlasi nähtav lohistamise ala nagu veebis (kasutaja 19.12.2026); klõps avab failivaliku.
        Dim emptyList As New DropZone("Lohista joonis siia või klõpsa avamiseks" & Environment.NewLine & "DXF, DWG, PDF, GEO, IGES, SVG, PLT või pilt", Sub() LoadDrawing(Me, EventArgs.Empty)) With {
            .AutoSize = False, .Dock = DockStyle.Fill, .Margin = Padding.Empty}
        listHost.Controls.Add(grid) : listHost.Controls.Add(emptyList)
        results.Controls.Add(listHost, 0, 1)
        Dim refreshList As Action = Sub()
                                        emptyList.Visible = grid.Rows.Count = 0
                                        grid.Visible = grid.Rows.Count > 0
                                        gridTitle.Text = If(grid.Rows.Count > 0, "Detailid (" & grid.Rows.Count.ToString() & ")", "Detailid")
                                    End Sub
        AddHandler grid.RowsAdded, Sub() refreshList()
        AddHandler grid.RowsRemoved, Sub() refreshList()
        refreshList()
        Dim actions As New FlowLayoutPanel With {.AutoSize = True, .FlowDirection = FlowDirection.LeftToRight, .WrapContents = False,
            .Anchor = AnchorStyles.Right, .Margin = New Padding(0, 8, 0, 0)}
        actions.Controls.Add(confirmButton)
        actions.Controls.Add(save)
        results.Controls.Add(actions, 0, 2)
        For Each column In New String() {"Name", "Quantity", "Thickness", "EntityCount", "Status"}
            Dim titles = New Dictionary(Of String, String) From {{"Name", "Detail"}, {"Quantity", "Kogus (TK)"}, {"Thickness", "Paksus (mm)"}, {"EntityCount", "Objekte"}, {"Status", "Kontroll"}}
            grid.Columns.Add(New DataGridViewTextBoxColumn With {.Name = column, .HeaderText = titles(column)})
        Next
        ' 1.13.76 (kasutaja 22.12.2026: olekuvärvid ühte moodi): veerg Kontroll – Valmis roheline, kinnitust ootav kollane, viga punane.
        AddHandler grid.CellFormatting, Sub(sender, e)
                                            If e.RowIndex < 0 OrElse e.ColumnIndex < 0 OrElse grid.Columns(e.ColumnIndex).Name <> "Status" Then Return
                                            Dim value = TryCast(e.Value, String)
                                            If String.IsNullOrEmpty(value) Then Return
                                            StatusCell.Apply(e.CellStyle, If(value = "Valmis", ToastKind.Success, If(value = DxfSorter.Part.ConfirmStatus, ToastKind.Warning, ToastKind.Failure)))
                                        End Sub
        SetUpContourChoice()
        SetUpUnlabelledEditing()
        ' Kolm tööülesannet on akna päises (GitHubi ülesanne #5): nupud kõrvuti, aktiivne vaade on sinine ja selle
        ' selgitus on vaate enda päises. Nuppude kohta käiv "Ava: … Saad: …" on kohtspikris.
        ' 1.13.51 (kasutaja 21.12.2026): päises vasakul logo, paremal kasutaja (nime menüüs ka keel) ja Help, nende all Originaalnimi
        ' ning hele / tume vaade. Tööülesannete nupud on päise all omal real.
        Dim headerBar As New TableLayoutPanel With {.Dock = DockStyle.Top, .AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink,
            .ColumnCount = 2, .RowCount = 2, .Padding = If(AppTheme.CompactScreen, New Padding(16, 4, 14, 3), New Padding(22, 9, 18, 6)), .Tag = "workspace-header"}
        headerBar.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        headerBar.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        headerBar.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        headerBar.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        Dim brand = AppTheme.WorkspaceBrand()
        headerBar.Controls.Add(brand, 0, 0)
        headerBar.SetRowSpan(brand, 2)
        ' Nupuriba ise on päise all täislaiuses (FlowLayoutPanel arvestab sisemist vahet; kitsas aknas murrab teise ritta).
        Dim tasks As New FlowLayoutPanel With {.Dock = DockStyle.Top, .AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .WrapContents = True,
            .Padding = If(AppTheme.CompactScreen, New Padding(16, 5, 14, 5), New Padding(22, 10, 18, 10)), .Margin = Padding.Empty}
        Dim dxfButton As New Button With {.Text = "Eralda detailid", .AutoSize = True, .Tag = "workspace-tab"}
        tasks.Controls.Add(dxfButton) : tasks.Controls.Add(cleanerButton) : tasks.Controls.Add(measureButton) : tasks.Controls.Add(sketchButton) : tasks.Controls.Add(bendButton) : tasks.Controls.Add(calculatorButton)
        ' 1.19.0: ainult vestluste režiimis on nupurida peidus (MainFormShare.ShowChatOnlyView).
        taskStrip = tasks
        For Each taskButton As Control In tasks.Controls
            taskButton.Margin = New Padding(0, 0, 10, 0)
            taskButton.Anchor = AnchorStyles.Top Or AnchorStyles.Bottom ' kõik nupud rea kõrgused
            ' 1.13.78: väiksel ekraanil (AppTheme.CompactScreen) kitsamad tööülesande nupud ja madalam päis, et vaatele jääks rohkem ruumi.
            taskButton.MinimumSize = New Size(If(AppTheme.CompactScreen, 120, 150), 0)
        Next
        Dim helpButton As New Button With {.Text = "Help", .AutoSize = True, .Tag = "workspace-tab",
            .Anchor = AnchorStyles.Right, .AccessibleName = "Help · kasutusabi ja tagasiside"}
        ' 1.13.67: Help-nupp avab menüü: kasutusabi ja Painutuse vaates ka Painutuse Seaded, Abi ja Toimingud (enne eraldi menüürida).
        Dim helpMenu As New ContextMenuStrip
        Dim helpMenuTranslated = False
        Dim helpItem As New ToolStripMenuItem("Kasutusabi, autor ja tagasiside (F1)")
        AddHandler helpItem.Click, Sub() OpenHelp()
        AddHandler helpMenu.Opening, Sub(sender, e)
                                         helpMenu.Items.Clear()
                                         helpMenu.Items.Add(helpItem)
                                         If bendView IsNot Nothing AndAlso bendView.Visible Then
                                             helpMenu.Items.Add(New ToolStripSeparator())
                                             bendView.MoveTaskMenus(helpMenu.Items)
                                         End If
                                         If Not helpMenuTranslated Then UiTranslate.TranslateMenu(helpMenu) : helpMenuTranslated = True
                                     End Sub
        AddHandler helpButton.Click, Sub()
                                         If bendView IsNot Nothing AndAlso bendView.Visible Then
                                             helpMenu.Show(helpButton, New Point(helpButton.Width, helpButton.Height), ToolStripDropDownDirection.BelowLeft)
                                         Else
                                             OpenHelp()
                                         End If
                                     End Sub
        ' NAS-i kasutaja (nimi, vahetamine, keel, administraatoril kasutajate nähtavus) Help-nupu kõrval.
        Dim rightButtons As New FlowLayoutPanel With {.AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .WrapContents = False,
            .Margin = Padding.Empty, .Anchor = AnchorStyles.Right}
        rightButtons.Controls.Add(mailButton)
        rightButtons.Controls.Add(accountButton)
        rightButtons.Controls.Add(helpButton)
        headerBar.Controls.Add(rightButtons, 1, 0)
        Dim options As New FlowLayoutPanel With {.AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .WrapContents = False,
            .Margin = New Padding(0, 4, 0, 0), .Anchor = AnchorStyles.Right}
        ' 1.13.42 (kasutaja 21.12.2026): linnuke "Originaalnimi" kehtib kõigile salvestustele (Painutus, puhastaja, Laserile).
        Dim namingBox As New CheckBox With {.Text = "Originaalnimi", .AutoSize = True, .Checked = OutputNaming.KeepOriginalName,
            .ForeColor = Color.FromArgb(229, 239, 248), .Margin = New Padding(6, 8, 10, 0), .AccessibleName = "Jäta salvestatud failile algse joonise nimi"}
        AddHandler namingBox.CheckedChanged, Sub()
                                                 OutputNaming.KeepOriginalName = namingBox.Checked
                                                 SaveNaming()
                                             End Sub
        tips.SetTipText(namingBox, "Linnuke: salvestatud fail saab algse joonise nime. Ilma: nimele lisatakse paksus ja mõõdud (Painutus, Laserile) või _puhas / _laser (puhastaja).")
        ' 1.13.58 (kasutaja 21.12.2026: postkasti märgi all ka "Uuenda"): kontrollib postkasti kohe.
        options.Controls.Add(mailRefreshButton)
        options.Controls.Add(namingBox)
        ' 1.13.40 (kasutaja 21.12.2026): hele / tume vaade (sama mis olekuriba nupp; kehtib pärast taaskäivitust).
        Dim themeButton As New Button With {.Text = If(AppTheme.Dark, "☀ Hele", "☾ Tume"), .AutoSize = True, .Tag = "workspace-tab", .Margin = Padding.Empty,
            .AccessibleName = If(AppTheme.Dark, "Vaheta heledale vaatele", "Vaheta tumedale vaatele")}
        AddHandler themeButton.Click, Sub() AppTheme.ToggleTheme(Me)
        tips.SetTipText(themeButton, "Vali hele või tume vaade (kehtib pärast taaskäivitamist)")
        options.Controls.Add(themeButton)
        headerBar.Controls.Add(options, 1, 1)
        tips.SetTipText(helpButton, "Kasutusabi, autor ja tagasiside (F1)")
        tips.SetTipText(dxfButton, "Ava: DXF, DWG, PDF, GEO, IGES, SVG, PLT või pilt." & Environment.NewLine & "Saad: iga detaili eraldi DXF-ina paksuse kaustades.")
        tips.SetTipText(cleanerButton, "Ava: DXF, DWG, GEO, IGES, SVG või PLT." & Environment.NewLine & "Saad: puhta kontuuri ilma mõõtude ja tekstideta.")
        tips.SetTipText(measureButton, "Ava: PDF, DXF, DWG, GEO, IGES, SVG või PLT, millel on mõõte puudu." & Environment.NewLine & "Saad: sama joonise koos lisatud mõõtudega (PDF või DXF).")
        tips.SetTipText(bendButton, "Ava: STEP või külgvaatega joonis, või sisesta mõõdud." & Environment.NewLine & "Saad: pinnalaotuse, pingi kontrolli ja DXF-i.")
        tips.SetTipText(sketchButton, "Joonista lahtilaotus ise või ava joonis: paindejooned, avad ja nurga leevendused." & Environment.NewLine & "Saad: 3D-eelvaate ja laotuse, mis läheb edasi Painutusse.")
        extractorTaskButton = dxfButton
        Dim content As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 3}
        content.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        content.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        content.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        content.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        content.Controls.Add(AppTheme.Header("Eralda detailid", "Salvesta joonise detailid eraldi DXF-failidena paksuse järgi."), 0, 0)
        content.Controls.Add(inputCard, 0, 1)
        content.Controls.Add(results, 0, 2)
        extractorView = content
        FileDrop.Enable(content, ExtractorExtensions, AddressOf OpenDroppedDrawing, feedback:=AddressOf emptyList.Dragging)
        viewHost.Padding = If(AppTheme.CompactScreen, New Padding(10, 6, 10, 6), New Padding(18, 12, 18, 10))
        viewHost.Controls.Add(content)
        ' Täitev ala lisatakse esimesena, siis eraldusjoon ja kõige viimasena päis: nii saab päis akna ülaserva.
        updateBanner.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        updateBanner.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        updateBanner.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        updateBanner.Controls.Add(updateBannerText, 0, 0)
        updateBanner.Controls.Add(updateBannerBar, 1, 0)
        updateBanner.Controls.Add(updateBannerButton, 2, 0)
        Controls.Add(viewHost)
        Controls.Add(licenseNotice)
        Controls.Add(updateBanner)
        Controls.Add(AppTheme.Separator())
        Controls.Add(tasks)
        Controls.Add(AppTheme.Separator())
        Controls.Add(headerBar)
        AppTheme.Apply(Me)
        AddHandler updateBannerButton.Click, Async Sub(sender, e) Await CheckForUpdatesAsync(True, confirmed:=updateBannerButton.Text = "Uuenda kohe")
        ' Aknasse naastes kontrollitakse uuesti, kui viimasest kontrollist on möödas üle 3 minuti (uus versioon võis vahepeal ilmuda).
        AddHandler Activated, Async Sub(sender, e)
                                  If updateTimer Is Nothing OrElse checkingUpdate OrElse (DateTime.Now - lastUpdateCheck).TotalMinutes < 3 Then Return
                                  Await CheckForUpdatesAsync(False)
                              End Sub
        AppTheme.Highlight(dxfButton, True)
        AddHandler dxfButton.Click, Sub()
                                        ShowExtractorView()
                                        If grid.Rows.Count > 0 Then grid.Focus() Else open.Focus()
                                    End Sub
        AddHandler open.Click, AddressOf LoadDrawing
        AddHandler browse.Click, Sub()
                                     Using dialog As New FolderBrowserDialog With {.Description = UiMessage.DialogTitle("Vali kaust, kuhu luua paksuse järgi alamkaustad"), .UseDescriptionForTitle = True}
                                         If dialog.ShowDialog() = DialogResult.OK Then destination.Text = dialog.SelectedPath
                                     End Using
                                 End Sub
        AddHandler save.Click, AddressOf SaveDrawing
        AddHandler bendButton.Click, Sub() ShowBendView()
        AddHandler calculatorButton.Click, Sub() ShowCalculatorView()
        AddHandler FormClosed, Sub() FinestSteelCalculator.App.Wpf.App.CloseEmbedded()
        tips.SetTipText(calculatorButton, "Avab kalkulaatori siin aknas: pesitus, lõikeaeg ja pakkumine.")
        AddHandler cleanerButton.Click, Sub() ShowCleanerView()
        AddHandler measureButton.Click, Sub() ShowMeasureView()
        AddHandler sketchButton.Click, Sub() ShowSketchView()
        AddHandler FormClosing, Sub(sender, e)
                                    If e.CloseReason <> CloseReason.UserClosing Then Return
                                    ' 1.13.59: NAS-iga jääb Lehemeister teavitusalasse tööle (postkast), detail ja pooleli töö jäävad alles.
                                    If KeepRunningInTray() Then
                                        e.Cancel = True
                                        Return
                                    End If
                                    ' 1.13.32: töö ajal sulgemine tühistati varem vaikides; nüüd öeldakse, miks aken ei sulgu.
                                    If busy OrElse (cleanerView IsNot Nothing AndAlso cleanerView.IsBusy) Then
                                        e.Cancel = True
                                        UiMessage.Show(Me, "Töö käib. Oota, kuni see lõpeb, ja sulge programm siis.", AppTheme.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Information)
                                        Return
                                    End If
                                    If bendView IsNot Nothing AndAlso Not bendView.ConfirmClose() Then
                                        e.Cancel = True
                                        Return
                                    End If
                                    If measureView IsNot Nothing AndAlso Not measureView.ConfirmClose() Then
                                        e.Cancel = True
                                        Return
                                    End If
                                    If calculatorView IsNot Nothing AndAlso Not FinestSteelCalculator.App.Wpf.App.ConfirmEmbeddedClose() Then e.Cancel = True
                                End Sub
    End Sub

    Protected Overrides Function ProcessCmdKey(ByRef msg As Message, keyData As Keys) As Boolean
        If keyData = Keys.F1 Then
            OpenHelp()
            Return True
        End If
        ' Painutuse suur pilt: F11 ja Esc töötavad ka siis, kui fookus on põhiakna päise nupul.
        If bendView IsNot Nothing AndAlso bendView.Visible AndAlso bendView.BigPictureKey(keyData) Then Return True
        Return MyBase.ProcessCmdKey(msg, keyData)
    End Function

    Private Sub OpenHelp()
        Using dialog As New WorkspaceHelpForm()
            If dialog.ShowDialog(Me) <> DialogResult.Retry Then Return
        End Using
        CheckUpdatesFromHelp()
    End Sub

    Private Async Sub CheckUpdatesFromHelp()
        Await CheckForUpdatesAsync(True)
    End Sub

    Private checkingUpdate As Boolean
    Friend Property PendingUpdate As WorkspaceUpdate
    ' Automaatne kontroll iga 10 minuti järel (ebaõnnestumisel 2 minuti pärast uuesti) ja aknasse naastes. Kontroll ainult näitab
    ' riba (nupp „Uuenda kohe“): midagi ei laadita ega paigaldata enne, kui kasutaja seda vajutab (1.17.0).
    Private Const UpdateCheckMinutes As Integer = 10
    Private Const UpdateRetryMinutes As Integer = 2
    Private updateTimer As System.Windows.Forms.Timer
    Private announcedUpdate As String
    Private lastUpdateCheck As DateTime = DateTime.MinValue

    Private Sub ShowUpdateBanner(message As String, Optional buttonText As String = "", Optional working As Boolean = False, Optional alert As Boolean = False)
        If IsDisposed OrElse Disposing Then Return
        Dim back = If(alert, Color.FromArgb(253, 226, 226), Color.FromArgb(255, 243, 205))
        updateBanner.BackColor = back
        updateBannerText.BackColor = back
        updateBannerText.ForeColor = If(alert, Color.FromArgb(120, 20, 20), Color.FromArgb(92, 62, 0))
        updateBannerText.Text = message
        updateBannerBar.Visible = working
        updateBannerButton.Text = If(buttonText = "", "Uuenda kohe", buttonText)
        updateBannerButton.Visible = buttonText <> ""
        updateBanner.Visible = True
    End Sub

    Private Sub HideUpdateBanner()
        If Not IsDisposed Then updateBanner.Visible = False
    End Sub

    ' Teade kaob ise; nupp „Uuenda“ töötab samal ajal edasi.
    Private Async Sub HideUpdateBannerLater()
        Dim shown = updateBannerText.Text
        Await Task.Delay(5000)
        If Not IsDisposed AndAlso updateBannerText.Text = shown Then HideUpdateBanner()
    End Sub

    Friend Async Function StartUpdateChecksAsync(checkNow As Boolean) As Task
        If updateTimer Is Nothing Then
            updateTimer = New System.Windows.Forms.Timer With {.Interval = UpdateCheckMinutes * 60 * 1000}
            AddHandler updateTimer.Tick, Async Sub(sender, e) Await CheckForUpdatesAsync(False)
            AddHandler FormClosed, Sub(sender, e) updateTimer.Dispose()
            updateTimer.Start()
        End If
        If checkNow Then
            Await CheckForUpdatesAsync(False, atStartup:=True)
        Else
            ShowUpdateNotice("Lehemeister uuendati versioonile " & WorkspaceUpdate.InstalledVersion.ToString(3) & ".")
        End If
    End Function

    ' Teade alumisel ribal (sama koht, kus probleemide teated).
    Private Sub ShowUpdateNotice(message As String)
        For Each strip In Controls.OfType(Of StatusStrip)()
            For Each item In strip.Items.Find("DiagnosticNotice", False)
                item.Text = message
            Next
        Next
    End Sub

    ' manual: kasutaja vajutas riba nuppu või Abi → Kontrolli uuendusi. Ainult siis võib uuendus paigalduda; automaatne kontroll
    ' (atStartup: programmi avamisel) näitab riba ja jätab valiku kasutajale.
    ' confirmed: kasutaja vajutas uuenduse ribal „Uuenda kohe“ (ilma pooleli tööta ei küsita uuesti).
    Private lastUpdateFailure As String = ""

    ' fromButton (1.39.0): päise nupp „Uuenda“ – leitud uuem versioon pakutakse kohe paigaldada; kui uuemat ei ole, ütleb seda riba, mitte aken.
    Friend Async Function CheckForUpdatesAsync(manual As Boolean, Optional atStartup As Boolean = False, Optional confirmed As Boolean = False, Optional fromButton As Boolean = False) As Task
        If checkingUpdate Then
            If manual Then UiMessage.Show(Me, "Uuenduste kontroll juba käib.", "Lehemeister · Uuendused")
            Return
        End If
        checkingUpdate = True
        Dim update As WorkspaceUpdate = Nothing
        Dim progress As UpdateProgressForm = Nothing
        Try
            If atStartup OrElse manual Then ShowUpdateNotice("Kontrollin uuendusi…")
            Dim waiting As Action(Of String) = Nothing
            Dim takingOver = False
            If manual Then waiting = Sub(version)
                                         takingOver = True
                                         If IsHandleCreated Then BeginInvoke(Sub() ShowUpdateBanner("NAS-i kaustas on versioon " & version & ". NAS võtab selle kasutusele, oota pool minutit…", working:=True))
                                     End Sub
            Dim findTask = Task.Run(Function() WorkspaceUpdate.Find(waiting))
            ' Server vastab aeglaselt: riba näitab, et kontroll käib (muidu jääks jalusesse ainult „Kontrollin uuendusi…“).
            If (atStartup OrElse manual) AndAlso Await Task.WhenAny(findTask, Task.Delay(4000)) IsNot findTask AndAlso Not IsDisposed AndAlso Not takingOver Then
                ShowUpdateBanner("Kontrollin uuendusi… server vastab aeglaselt.", working:=True)
            End If
            Dim found = Await findTask
            lastUpdateFailure = ""
            If IsDisposed OrElse Disposing Then Return
            lastUpdateCheck = DateTime.Now
            ' NAS võtab kausta pandud programmi kasutusele poole minutiga: siis küsitakse varem uuesti.
            If updateTimer IsNot Nothing Then updateTimer.Interval = If(NasRelease.PendingVersion = "", UpdateCheckMinutes * 60 * 1000, 45 * 1000)
            If found.Release Is Nothing Then
                HideUpdateBanner()
                Dim installed = WorkspaceUpdate.InstalledVersion.ToString(3)
                If atStartup OrElse manual Then ShowUpdateNotice("Sul on uusim versioon (" & installed & ").")
                If fromButton Then
                    ShowUpdateBanner("Sul on uusim versioon " & installed & " (" & NasRelease.LastLook & ").")
                    HideUpdateBannerLater()
                ElseIf manual Then
                    UiMessage.Show(Me, "Sul on juba uusim versioon (" & installed & ")." & Environment.NewLine & NasRelease.LastLook, "Lehemeister · Uuendused", MessageBoxButtons.OK, MessageBoxIcon.Information)
                End If
                Return
            End If
            Dim offered = found.Release.Version
            ' Riba on nähtav alati, ka siis, kui aken pole ees või dialoog on lahti.
            ShowUpdateOffer(offered)
            ShowUpdateNotice("Uus versioon " & offered & " on saadaval.")
            If Not manual Then
                AnnounceUpdateInTray(offered)
                Return
            End If
            If busy OrElse (cleanerView IsNot Nothing AndAlso cleanerView.IsBusy) OrElse
                (shareWindow IsNot Nothing AndAlso Not shareWindow.IsDisposed AndAlso shareWindow.IsSending) Then
                UiMessage.Show(Me, "Versioon " & offered & " on saadaval. Oota, kuni praegune töö lõpeb, ja kontrolli uuendusi uuesti.", "Lehemeister · Uuendused")
                Return
            End If
            Dim openWork = grid.Rows.Count > 0 OrElse (bendView IsNot Nothing AndAlso bendView.HasUnsavedDetail)
            Dim unsentChat = HasUnsentChat()
            Dim unsaved = openWork OrElse unsentChat
            Dim question = "Serveris on uuem Lehemeister " & offered & " (sinul on " & WorkspaceUpdate.InstalledVersion.ToString(3) & ")." &
                Environment.NewLine & Environment.NewLine & "Kas uuendan kohe? Programm suletakse ja avaneb uuesti uue versiooniga." &
                If(openWork, Environment.NewLine & Environment.NewLine & "Pooleli olev töö läheb kaotsi, kui see ei ole salvestatud.", "") &
                If(unsentChat, Environment.NewLine & Environment.NewLine & "Vestluses on saatmata sõnum: see läheb kaotsi.", "") &
                If(unsaved, Environment.NewLine & "Vali Ei, lõpeta töö ja vajuta siis uuesti Uuenda kohe.", "")
            If Not (confirmed AndAlso Not unsaved) AndAlso UiMessage.Show(Me, question, "Lehemeister · Uuendus saadaval", MessageBoxButtons.YesNo, MessageBoxIcon.Information,
                If(unsaved, MessageBoxDefaultButton.Button2, MessageBoxDefaultButton.Button1)) <> DialogResult.Yes Then
                Return
            End If
            Dim previousCursor = Cursor
            Dim previousTitle = Text
            Cursor = Cursors.WaitCursor
            Text = previousTitle & " · uuendan versioonile " & offered & "…"
            ShowUpdateNotice("Uuendan versioonile " & offered & "…")
            ShowUpdateBanner("Uuendan versioonile " & offered & "… laen failid serverist, programm avaneb uuesti.", working:=True)
            progress = New UpdateProgressForm("Uuendan Lehemeistrit: " & WorkspaceUpdate.InstalledVersion.ToString(3) & " → " & offered & Environment.NewLine &
                                              "Laen failid serverist. Programm suletakse ja avaneb uue versiooniga.")
            progress.Show(Me)
            Try
                update = Await Task.Run(Function() WorkspaceUpdate.Prepare(found))
            Finally
                If Not IsDisposed Then
                    Cursor = previousCursor
                    Text = previousTitle
                End If
            End Try
            If update Is Nothing OrElse IsDisposed OrElse Disposing Then Return
            ShowUpdateBanner("Uuendan versioonile " & update.Version & "… failid on laaditud, programm avaneb uuesti.", working:=True)
            progress.SetMessage("Uuendan Lehemeistrit: " & WorkspaceUpdate.InstalledVersion.ToString(3) & " → " & update.Version & Environment.NewLine &
                                "Failid on laaditud. Programm suletakse ja avaneb uue versiooniga.")
            Diagnostics.EventInfo("Uuendamine", "Paigaldan versiooni " & update.Version)
            PendingUpdate = update
            Close()
            If Not IsDisposed Then
                ' Sulgemine katkestati (nt salvestamata detail): uuendus jääb tegemata, riba pakub seda edasi.
                PendingUpdate = Nothing
                ShowUpdateOffer(offered)
            End If
        Catch ex As Exception
            ' 1.18.0: taustal korduv sama põhjus (server ei vasta, kaustas pole uuendust) läheb vealogisse üks kord, edasi ainult
            ' kohalikku logisse; käsitsi kontroll ja uus põhjus lähevad alati.
            If manual OrElse ex.Message <> lastUpdateFailure Then
                Diagnostics.Record("Uuenduste kontroll", ex)
            Else
                Diagnostics.EventInfo("Uuenduste kontroll", "Ikka sama: " & ex.Message)
            End If
            lastUpdateFailure = ex.Message
            If (atStartup OrElse manual) AndAlso Not IsDisposed Then ShowUpdateNotice("Uuendusi ei saanud kontrollida: " & ex.Message)
            ' Server ei vastanud või uuendus ei õnnestunud: riba ütleb seda ja uus katse tuleb 2 minuti pärast.
            ' (Arenduskoopia, mis ei ole paigaldatud EXE, jätab riba rahule.)
            If updateTimer IsNot Nothing Then updateTimer.Interval = UpdateRetryMinutes * 60 * 1000
            If Not IsDisposed AndAlso Not (TypeOf ex Is InvalidOperationException AndAlso ex.Message.StartsWith("Uuendamiseks käivita", StringComparison.Ordinal)) Then
                If atStartup OrElse manual Then
                    ShowUpdateBanner("Uuendusi ei saanud kontrollida: " & ex.Message & " Proovin uuesti " & UpdateRetryMinutes.ToString(Globalization.CultureInfo.InvariantCulture) & " minuti pärast.", "Proovi uuesti", alert:=True)
                End If
            End If
            If manual AndAlso Not fromButton AndAlso Not IsDisposed Then
                UiMessage.Show(Me, "Uuendust ei saanud kontrollida või ette valmistada." & Environment.NewLine & ex.Message,
                                "Lehemeister · Uuendused", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            End If
        Finally
            If progress IsNot Nothing AndAlso Not progress.IsDisposed AndAlso PendingUpdate Is Nothing Then progress.Close()
            If update IsNot Nothing AndAlso PendingUpdate Is Nothing Then WorkspaceUpdate.TryDelete(update.Folder.FullName)
            checkingUpdate = False
        End Try
    End Function

    Private Sub ShowUpdateOffer(offered As String)
        ShowUpdateBanner("Uus versioon " & offered & " on saadaval (sinul on " & WorkspaceUpdate.InstalledVersion.ToString(3) & ").", "Uuenda kohe")
    End Sub

    ''' <summary>Kirjutatud, kuid saatmata vestlussõnum: mustandid elavad ainult programmi töö ajal, uuendus kaotaks need.</summary>
    Private Function HasUnsentChat() As Boolean
        If shareWindow IsNot Nothing AndAlso Not shareWindow.IsDisposed Then shareWindow.KeepDraft()
        Return ShareInboxForm.HasUnsentDrafts
    End Function

    Friend Sub SaveWorkspacePreviews(folder As String)
        Dim originalBounds = Bounds
        Try
            Dim area = Screen.FromControl(Me).WorkingArea
            Size = New Size(Math.Min(area.Width, 1480), Math.Min(area.Height, 900))
            Location = New Point(area.Left + (area.Width - Width) \ 2, area.Top + (area.Height - Height) \ 2)
            Application.DoEvents()
            SavePreview(Me, Path.Combine(folder, "lehemeister-toolaud.png"))
            ShowBendView()
            Application.DoEvents()
            bendView.RecalculateNow()
            SavePreview(Me, Path.Combine(folder, "painutus.png"))
            Using help As New WorkspaceHelpForm()
                help.Show(Me)
                AppTheme.CheckButtonLayout(help)
                SavePreview(help, Path.Combine(folder, "help.png"))
            End Using
        Finally
            ShowExtractorView()
            Bounds = originalBounds
        End Try
    End Sub

    Private Shared Sub SavePreview(window As Form, path As String)
        window.Activate()
        window.Refresh()
        Application.DoEvents()
        Dim client = window.RectangleToScreen(window.ClientRectangle)
        Using bitmap As New Bitmap(client.Width, client.Height)
            Try
                Using canvas = Graphics.FromImage(bitmap)
                    canvas.CopyFromScreen(client.Location, Point.Empty, client.Size)
                End Using
            Catch ex As System.ComponentModel.Win32Exception
                window.DrawToBitmap(bitmap, New Rectangle(Point.Empty, bitmap.Size))
            End Try
            bitmap.Save(path, Imaging.ImageFormat.Png)
        End Using
    End Sub

    ' Painde kontroll samas aknas: esimesel korral luuakse vaade, edaspidi tuleb sama vaade koos sisestatud mõõtudega tagasi.
    Private Sub ShowBendView()
        If busy Then Return
        If bendView Is Nothing Then
            Dim view As New BendCheckForm()
            AddHandler view.BackRequested, Sub() ShowExtractorView()
            AddHandler view.OpenInSketch, AddressOf OpenBendInSketch
            view.UseEmbedded()
            viewHost.Controls.Add(view)
            bendView = view
            view.Show()
        End If
        ' Painde kontrolli vaade vajab rohkem ruumi kui detailide eraldamine; väiksem aken suurendatakse ekraani piires.
        Dim room = Screen.FromControl(Me).WorkingArea
        If WindowState = FormWindowState.Normal Then
            Size = New Size(Math.Max(Width, Math.Min(1340, room.Width)), Math.Max(Height, Math.Min(880, room.Height)))
        End If
        If baseTitle = "" Then baseTitle = Text
        Text = baseTitle & " — Painutus"
        NasErrorLog.CurrentTask = "Painutus"
        HideCalculatorView()
        AppTheme.Highlight(bendButton, True)
        AppTheme.Highlight(cleanerButton, False)
        If extractorTaskButton IsNot Nothing Then AppTheme.Highlight(extractorTaskButton, False)
        extractorView.Visible = False
        If cleanerView IsNot Nothing Then cleanerView.Visible = False
        bendView.Visible = True
        bendView.BringToFront()
        bendView.Focus()
        Diagnostics.EventInfo("Programmi olek", "MainForm; vaade=painde kontroll", "", "state_changed")
    End Sub

    ' Jooniste puhastaja põhiakna sees nagu painde kontroll: esimesel korral luuakse vaade, edaspidi tuleb sama vaade
    ' koos valitud failide ja valikutega tagasi.
    Private Sub ShowCleanerView()
        If busy Then Return
        If cleanerView Is Nothing Then
            Dim view As New DrawingCleanerForm()
            view.UseEmbedded()
            view.ShowTabs(NasAccount.Visible("laser"), NasAccount.Visible("clean"))
            view.ShowDimensionButton(NasAccount.Visible("measure"))
            AddHandler view.DimensionsRequested, Async Sub(path)
                                                     ShowMeasureView()
                                                     If path IsNot Nothing AndAlso measureView IsNot Nothing Then Await measureView.LoadAsync(path, 1)
                                                 End Sub
            viewHost.Controls.Add(view)
            cleanerView = view
            view.Show()
        End If
        If baseTitle = "" Then baseTitle = Text
        Text = baseTitle & " — Jooniste puhastaja"
        NasErrorLog.CurrentTask = "Jooniste puhastaja / Laserile"
        HideCalculatorView()
        AppTheme.Highlight(cleanerButton, True)
        AppTheme.Highlight(bendButton, False)
        If extractorTaskButton IsNot Nothing Then AppTheme.Highlight(extractorTaskButton, False)
        extractorView.Visible = False
        If bendView IsNot Nothing Then bendView.Visible = False
        cleanerView.Visible = True
        cleanerView.BringToFront()
        cleanerView.Focus()
        Diagnostics.EventInfo("Programmi olek", "MainForm; vaade=jooniste puhastaja", "", "state_changed")
    End Sub

    ' Mõõdumeister (1.13.90): sama vaade koos avatud joonise ja mõõtudega tuleb tagasi.
    Private Sub ShowMeasureView()
        If busy OrElse Not NasAccount.Visible("measure") Then Return
        If measureView Is Nothing Then
            Dim view As New DimensionForm()
            view.UseEmbedded()
            viewHost.Controls.Add(view)
            measureView = view
            view.Show()
        End If
        If baseTitle = "" Then baseTitle = Text
        Text = baseTitle & " — Mõõdumeister"
        NasErrorLog.CurrentTask = "Mõõdumeister"
        HideCalculatorView()
        AppTheme.Highlight(measureButton, True)
        AppTheme.Highlight(cleanerButton, False)
        AppTheme.Highlight(bendButton, False)
        If extractorTaskButton IsNot Nothing Then AppTheme.Highlight(extractorTaskButton, False)
        extractorView.Visible = False
        If bendView IsNot Nothing Then bendView.Visible = False
        If cleanerView IsNot Nothing Then cleanerView.Visible = False
        measureView.Visible = True
        measureView.BringToFront()
        measureView.Focus()
        Diagnostics.EventInfo("Programmi olek", "MainForm; vaade=mõõdumeister", "", "state_changed")
    End Sub

    Private Sub HideMeasureView()
        AppTheme.Highlight(measureButton, False)
        If measureView IsNot Nothing Then measureView.Visible = False
    End Sub

    ' Joonestus (1.22.0): sama vaade koos pooleli joonisega tuleb tagasi; "Edasi Painutusse" avab laotuse Painutuses.
    Private Sub ShowSketchView()
        If busy OrElse Not NasAccount.Visible("sketch") Then Return
        If sketchView Is Nothing Then
            Dim view As New SketchForm()
            view.UseEmbedded()
            AddHandler view.OpenInBending, Sub(fileName) OpenSketchInBending(fileName, view.SentMaterial)
            viewHost.Controls.Add(view)
            sketchView = view
            view.Show()
        End If
        If baseTitle = "" Then baseTitle = Text
        Text = baseTitle & " — Joonestus"
        NasErrorLog.CurrentTask = "Joonestus"
        HideCalculatorView()
        AppTheme.Highlight(sketchButton, True)
        AppTheme.Highlight(cleanerButton, False)
        AppTheme.Highlight(bendButton, False)
        If extractorTaskButton IsNot Nothing Then AppTheme.Highlight(extractorTaskButton, False)
        extractorView.Visible = False
        If bendView IsNot Nothing Then bendView.Visible = False
        If cleanerView IsNot Nothing Then cleanerView.Visible = False
        sketchView.Visible = True
        sketchView.BringToFront()
        sketchView.Focus()
        Diagnostics.EventInfo("Programmi olek", "MainForm; vaade=joonestus", "", "state_changed")
    End Sub

    Private Sub HideSketchView()
        AppTheme.Highlight(sketchButton, False)
        If sketchView IsNot Nothing Then sketchView.Visible = False
    End Sub

    ' 1.28.2 (kasutaja 24.12.2026): Painutuses avatud detail Joonestusse – laotus 2D joonisena (flat) või painutatud detail 3D mudelina.
    Private Sub OpenBendInSketch(part As SketchHandover)
        If Not NasAccount.Visible("sketch") Then
            UiMessage.Show(Me, "Joonestus ei ole sellele kasutajale lubatud.", "Painutus", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        ShowSketchView()
        If sketchView IsNot Nothing AndAlso sketchView.Visible Then sketchView.OpenFromBending(part)
    End Sub

    Private Sub OpenSketchInBending(fileName As String, material As String)
        If Not NasAccount.Visible("bend") Then
            UiMessage.Show(Me, "Painutus ei ole sellele kasutajale lubatud. Laotuse saad salvestada nupuga ""Salvesta DXF…"".", "Joonestus", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        ShowBendView()
        If bendView IsNot Nothing AndAlso bendView.Visible Then bendView.OpenDrawingFromSketch(fileName, material)
    End Sub

    Private Sub ShowCalculatorView()
        If busy OrElse calculatorShown OrElse Not NasAccount.Visible("calc") Then Return
        calculatorButton.Enabled = False
        Try
            Dim workspace = FinestSteelCalculator.App.Wpf.App.OpenEmbedded(
                Sub()
                    If calculatorShown AndAlso Not IsDisposed Then ShowViewBeforeCalculator()
                End Sub, AppTheme.Dark)
            If workspace Is Nothing Then Return
            If calculatorView Is Nothing Then
                calculatorView = New CalculatorHost() With {.Visible = False}
                viewHost.Controls.Add(calculatorView)
            End If
            calculatorView.Attach(workspace)
        Catch ex As Exception
            Diagnostics.ShowError(Me, "Kalkulaatori avamine ebaõnnestus.", ex)
            Return
        Finally
            calculatorButton.Enabled = NasAccount.Visible("calc")
        End Try
        viewBeforeCalculator = If(bendView IsNot Nothing AndAlso bendView.Visible, DirectCast(bendView, Control),
            If(cleanerView IsNot Nothing AndAlso cleanerView.Visible, DirectCast(cleanerView, Control),
            If(measureView IsNot Nothing AndAlso measureView.Visible, DirectCast(measureView, Control),
            If(sketchView IsNot Nothing AndAlso sketchView.Visible, DirectCast(sketchView, Control), extractorView))))
        If baseTitle = "" Then baseTitle = Text
        Text = baseTitle & " — Kalkulaator"
        NasErrorLog.CurrentTask = "Kalkulaator"
        HideMeasureView()
        AppTheme.Highlight(calculatorButton, True)
        AppTheme.Highlight(bendButton, False)
        AppTheme.Highlight(cleanerButton, False)
        If extractorTaskButton IsNot Nothing Then AppTheme.Highlight(extractorTaskButton, False)
        extractorView.Visible = False
        If bendView IsNot Nothing Then bendView.Visible = False
        If cleanerView IsNot Nothing Then cleanerView.Visible = False
        calculatorView.Visible = True
        calculatorView.BringToFront()
        calculatorShown = True
        calculatorView.Focus()
        Diagnostics.EventInfo("Programmi olek", "MainForm; vaade=kalkulaator", "", "state_changed")
    End Sub

    ' Kalkulaatori sulgemisel või loa lõppemisel naase eelmisse vaatesse.
    Private viewBeforeCalculator As Control
    ' Kas kalkulaatori vaade on praegu ees (paneeli Visible ei sobi: uus paneel on nähtav juba enne, kui see ette tuuakse).
    Private calculatorShown As Boolean

    Private Sub ShowViewBeforeCalculator()
        If viewBeforeCalculator IsNot Nothing AndAlso viewBeforeCalculator Is bendView Then
            ShowBendView()
        ElseIf viewBeforeCalculator IsNot Nothing AndAlso viewBeforeCalculator Is cleanerView Then
            ShowCleanerView()
        ElseIf viewBeforeCalculator IsNot Nothing AndAlso viewBeforeCalculator Is measureView Then
            ShowMeasureView()
        ElseIf viewBeforeCalculator IsNot Nothing AndAlso viewBeforeCalculator Is sketchView Then
            ShowSketchView()
        Else
            ShowExtractorView()
        End If
    End Sub

    ' Teise vaatesse minnes: kalkulaatori ja Mõõdumeistri vaade peitu ning nupud tavaliseks.
    Private Sub HideCalculatorView()
        HideMeasureView()
        HideSketchView()
        calculatorShown = False
        AppTheme.Highlight(calculatorButton, False)
        If calculatorView IsNot Nothing Then calculatorView.Visible = False
    End Sub

    Private Sub ShowExtractorView()
        HideCalculatorView()
        If baseTitle <> "" Then Text = baseTitle
        NasErrorLog.CurrentTask = "Eralda detailid"
        AppTheme.Highlight(bendButton, False)
        AppTheme.Highlight(cleanerButton, False)
        If extractorTaskButton IsNot Nothing Then AppTheme.Highlight(extractorTaskButton, True)
        If bendView IsNot Nothing Then bendView.Visible = False
        If cleanerView IsNot Nothing Then cleanerView.Visible = False
        extractorView.Visible = True
        extractorView.BringToFront()
        Diagnostics.EventInfo("Programmi olek", "MainForm; vaade=eralda detailid", source.Text, "state_changed")
    End Sub
    Private Sub SetBusy(value As Boolean)
        busy = value
        Diagnostics.EventInfo("Programmi olek", "MainForm; busy=" & value.ToString(), source.Text, "state_changed")
        open.Enabled = Not value
        cleanerButton.Enabled = Not value
        measureButton.Enabled = Not value
        sketchButton.Enabled = Not value
        bendButton.Enabled = Not value
        confirmButton.Enabled = Not value AndAlso current IsNot Nothing AndAlso current.Mode = DxfSorter.DrawingMode.Unlabelled
        UpdateSave()
        UseWaitCursor = value
    End Sub
    ' Eraldajasse lohistatud joonis (kasutaja 15.12.2026, nagu veebis): sama tee mis "Ava joonis…".
    Private droppedFile As String
    Friend Shared ReadOnly ExtractorExtensions As String() = {".dxf", ".dwg", ".geo", ".igs", ".iges", ".svg", ".plt", ".hpgl", ".pdf", ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff"}

    Private Sub OpenDroppedDrawing(names As String())
        If busy OrElse names.Length = 0 Then Return
        If names.Length > 1 Then UiMessage.Show(Me, "Eraldaja avab ühe joonise korraga: avan " & Path.GetFileName(names(0)) & ".", "Lohistamine", MessageBoxButtons.OK, MessageBoxIcon.Information)
        droppedFile = names(0)
        LoadDrawing(Me, EventArgs.Empty)
    End Sub

    Private Async Sub LoadDrawing(sender As Object, e As EventArgs)
        If busy Then Return
        Dim filename As String = Nothing
        Try
            If droppedFile IsNot Nothing Then
                filename = droppedFile
                droppedFile = Nothing
            Else
                Using dialog As New OpenFileDialog With {.Filter = UiMessage.DialogFilter(OpenFilter), .CheckFileExists = True}
                    If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
                    filename = dialog.FileName
                End Using
            End If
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
            ' 1.42.0: TruTopsi GEO ja IGES teisendatakse DXF-iks; mis failis oli ja mis jäi välja, on logis ja vigade korral teates.
            If DxfSorter.ForeignDrawing.Needs(filename) Then
                Dim foreignFile = filename, foreignNote As String = Nothing
                Dim prepared = Await Task.Run(Function() DxfSorter.ForeignDrawing.AsDxf(foreignFile, foreignNote))
                ForeignNotice.Tell(Me, foreignFile, foreignNote)
                Await LoadFileAsync(prepared, foreignFile)
                Return
            End If
            ' Viidetega ehitusjoonis (sõlmed, lõiked; viide "Terasleht A×B mm δ=t"): plaadid viidete järgi, mitte sajad sildita kontuurid.
            Dim chosen = filename
            Dim leaderPlates As DxfSorter.LeaderPlateDrawing
            SetBusy(True)
            Try
                leaderPlates = Await Task.Run(Function() DxfSorter.LeaderPlateDrawing.TryRead(chosen))
            Finally
                SetBusy(False)
            End Try
            If leaderPlates IsNot Nothing Then
                Diagnostics.EventInfo("Viidetega plaadid", String.Join(Environment.NewLine, leaderPlates.Notes), chosen)
                Dim answer = UiMessage.Show(Me, "Joonisel on " & leaderPlates.Plates.Count.ToString() & " viidetega plaati (Terasleht A×B mm δ=t)." & vbCrLf & vbCrLf &
                    "Jah = eralda plaadid viidete järgi (avad poltidest, kogus sõlmede kordustest)." & vbCrLf & "Ei = tavaline eraldaja (sildita kontuurid).",
                    "Viidetega joonis", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question)
                If answer = DialogResult.Cancel Then Return
                If answer = DialogResult.Yes Then
                    Using window As New LeaderPlatesForm(leaderPlates, destination.Text, prefix.Text, quantityInName.Checked)
                        window.ShowDialog(Me)
                    End Using
                    Return
                End If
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
                    UiMessage.Show(Me, "Sisseehitatud DWG-lugeja ei saanud joonist detailide eraldamiseks teisendada:" & vbCrLf & reason & vbCrLf & vbCrLf & "Salvesta joonis CAD-programmis DXF-ina (AutoCAD 2000 või uuem) ja ava uuesti. Täpsem info: Ava logid.", "DWG: detaile ei eraldata", MessageBoxButtons.OK, MessageBoxIcon.Warning)
                    Return
                End If
                ' Objekt, mida DXF-i ei saa kirjutada, võib olla detaili kontuur või ava; olekuriba hoiatus kirjutatakse detailide laadimisel üle, seepärast küsi.
                If skipped IsNot Nothing Then Diagnostics.Warn("DWG teisendus", DxfSorter.NativeDwgConversion.DescribeSkipped(skipped, skippedGeometry), original)
                If skippedGeometry IsNot Nothing AndAlso UiMessage.Show(Me, DxfSorter.NativeDwgConversion.DescribeSkipped(skipped, skippedGeometry) & vbCrLf & vbCrLf & "Kas jätkata?", "DWG teisendus", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) <> DialogResult.Yes Then Return
                ' 1.6.0: ka siltideta DWG läheb eraldajasse (sildita režiim).
                Await LoadFileAsync(converted, original)
                Return
            End If
            ' 1.6.0: iga joonis läheb eraldajasse; siltideta joonis on sildita režiimis (Drawing.Mode = Unlabelled), puhastaja on eraldi tööriist.
            ' Ettevalmistus (plokid lahti, kõverad lõikudeks) tehakse LoadFileAsync-is netDxf-iga (DrawingInputPreparation).
            Await LoadFileAsync(filename)
        Catch ex As OperationCanceledException
            Diagnostics.EventInfo("CAD-i avamine", "Kasutaja katkestas.")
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
                source.Text = DxfSorter.ForeignDrawing.OriginalOf(filename)
                current = Nothing
                grid.Rows.Clear()
                grid.Columns("Status").ToolTipText = ""
                ' Only immutable file data crosses the thread boundary. Dialogs and
                ' controls stay on the UI thread and are not captured by the worker.
                ' Algfaili nime kasutatakse juba sildita joonise analüüsis ja hiljem andmefailis.
                Dim originalFile = If(original, If(String.Equals(filename, requested, StringComparison.OrdinalIgnoreCase), Nothing, requested))
                Dim loaded = Await Task.Run(Function() DxfSorter.Drawing.FromSource(filename, originalFile))
                ' Explicit rows avoid reflection-based binding and deferred getters
                ' being evaluated during DataGridView painting outside the load catch.
                ' 1.13.32: varem oli iga mittevalmis detail eraldi veakirje (logi, olekuriba ja NAS): suure joonisega sadu kirjeid ja aken
                ' hangus. Nüüd üks koondkirje arvuga; iga detaili olek on allpool kirjes 'Detailide analüüs' ja tabeli veerus Kontroll.
                Dim unready As New List(Of String)
                For Each part In loaded.Parts
                    AddPartRow(part)
                    If part.Status <> "Valmis" Then unready.Add(part.Name & ": " & part.Status)
                Next
                If unready.Count > 0 Then
                    ' 1.13.65: "Kinnita paksus ja kogus" on tavaline ootel olek (kasutaja kinnitab tabelis), mitte viga – see ei lähe
                    ' NAS-i vigade nimekirja (seal oli neid sama palju kui päris vigu). Muu mittevalmis olek on endiselt viga.
                    Dim onlyConfirm = loaded.Parts.Where(Function(p) p.Status <> "Valmis").All(Function(p) p.Status = DxfSorter.Part.ConfirmStatus)
                    Dim summary = unready.Count.ToString() & " detaili " & loaded.Parts.Count.ToString() & "-st ei ole valmis (vt veerg Kontroll): " &
                        String.Join("; ", unready.Take(10)) & If(unready.Count > 10, "; …", "")
                    If onlyConfirm Then
                        Diagnostics.Warn("Detaili eraldamine", summary, filename)
                    Else
                        Diagnostics.Problem("Detaili eraldamine", summary, filename)
                    End If
                End If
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
                UiMessage.Show(Me, "Vali kõigepealt salvestuskaust.", "Salvesta detailid", MessageBoxButtons.OK, MessageBoxIcon.Information) : Return
            End If
            Dim drawing = current
            Dim skipped = drawing.Parts.Where(Function(p) Not p.IsReady).Count()
            If skipped > 0 AndAlso UiMessage.Show(Me, $"{skipped} detaili jääb vea tõttu salvestamata. Kas salvestada ülejäänud?", "Kontrolli detaile", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) <> DialogResult.Yes Then Return
            Dim folder = destination.Text, namePrefix = prefix.Text, include = labels.Checked, includeQuantity = quantityInName.Checked
            Dim savedCount As Integer
            SetBusy(True)
            Using operation = Diagnostics.BeginOperation("DXF-detailide salvestamine", System.Text.Json.JsonSerializer.Serialize(New With {.source = source.Text, .folder = folder, .prefix = namePrefix, .include_labels = include, .include_quantity = includeQuantity, .detail_count = drawing.Parts.Count, .skipped_parts = skipped}))
                Try
                    Dim created = Await Task.Run(Function() drawing.Export(folder, namePrefix, include, includeQuantity))
                    operation.Complete("Faile=" & created.Count.ToString() & Environment.NewLine & String.Join(Environment.NewLine, created))
                    savedCount = created.Count
                Finally
                    SetBusy(False)
                End Try
            End Using
            ReportFailedSaves(drawing)
            ' 1.13.32: kinnitus olekuribale (varem ei olnud pärast salvestamist ühtegi märki, et töö sai tehtud).
            Dim unsaved = drawing.Parts.Where(Function(p) p.Status.StartsWith("Salvestamine ebaõnnestus", StringComparison.Ordinal)).Count()
            AppTheme.StatusMessage(Me, "Salvestatud " & savedCount.ToString() & " faili kausta " & folder & "." &
                If(unsaved > 0, " Salvestamata jäi " & unsaved.ToString() & " detaili (vt veerg Kontroll).", "") &
                If(skipped > 0, " Vea tõttu jäi vahele " & skipped.ToString() & " detaili.", ""))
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
