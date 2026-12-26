Imports System.Diagnostics
Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.IO
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows.Forms
Imports DxfSorter.Laser

' Laserile (14.12.2026): 10–50 DWG/DXF korraga → iga detail eraldi 1:1 mm DXF-iks. Mõõtkava kontrollitakse joonise mõõtudega
' (LaserPrep). Kinnitatud detailid sihtkausta, kahtlased alamkausta "Kontrolli" (eelvaade, "Kinnita valitud" tõstab üle).
Public Class LaserPrepPanel
    Inherits UserControl

    Private ReadOnly inputs As New List(Of String)
    Private results As New List(Of LaserDrawing)
    Private ReadOnly destination As New TextBox With {.ReadOnly = True, .Dock = DockStyle.Fill}
    Private ReadOnly addFilesButton As New Button With {.Text = "Lisa joonised…", .AutoSize = True}
    Private ReadOnly addFolderButton As New Button With {.Text = "Lisa kaust…", .AutoSize = True}
    Private ReadOnly clearButton As New Button With {.Text = "Tühjenda", .AutoSize = True}
    Private ReadOnly chooseFolderButton As New Button With {.Text = "Vali…", .AutoSize = True}
    Private ReadOnly runButton As New Button With {.Text = "Kontrolli ja tee laserifailid", .AutoSize = True, .Enabled = False, .Tag = "primary"}
    Private ReadOnly confirmButton As New Button With {.Text = "Kinnita valitud", .AutoSize = True, .Enabled = False}
    Private ReadOnly openFolderButton As New Button With {.Text = "Ava kaust", .AutoSize = True, .Enabled = False}
    Private ReadOnly grid As New DataGridView With {.Dock = DockStyle.Fill, .ReadOnly = True, .AllowUserToAddRows = False, .RowHeadersVisible = False,
        .SelectionMode = DataGridViewSelectionMode.FullRowSelect, .MultiSelect = True, .AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill}
    Private ReadOnly preview As New PreviewCanvas With {.Dock = DockStyle.Fill}
    Private ReadOnly summary As New Label With {.Text = "Lisa joonised (DXF, DWG, GEO, IGES, SVG, PLT, ka 10–50 korraga) või lohista need siia.", .AutoSize = True, .Font = New Font("Segoe UI", 12, FontStyle.Bold)}
    Private ReadOnly runProgress As New ProgressBar With {.Dock = DockStyle.Fill, .Visible = False}
    Private busy As Boolean
    ' 1.13.32: viimase jooksu sihtkaust. 'Kinnita valitud' tõstab failid sinna, mitte kausta, mis on praegu tekstiväljal
    ' (kasutaja võis kausta pärast jooksu muuta).
    Private runTarget As String = ""

    Public Sub New()
        Dock = DockStyle.Fill
        Dim layout As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 6, .Padding = New Padding(20)}
        ' Üks veerg akna laiuses: pikk tekst ei tohi veergu laiemaks venitada (muidu nupud jäävad aknast välja).
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        layout.RowStyles.Add(New RowStyle(SizeType.Absolute, 22))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.Controls.Add(AppTheme.Header("Laserile", "Mitu joonist korraga: detailid leitakse, mõõtkava kontrollitakse joonise mõõtudega ja iga detail salvestatakse 1:1 DXF-ina."), 0, 0)
        Dim input As New TableLayoutPanel With {.Dock = DockStyle.Fill, .AutoSize = True, .ColumnCount = 3, .RowCount = 3, .Padding = New Padding(12, 8, 12, 8), .Tag = "card"}
        input.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        input.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        input.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        Dim sources As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = True, .Dock = DockStyle.Fill, .Margin = Padding.Empty}
        sources.Controls.AddRange(New Control() {addFilesButton, addFolderButton, clearButton})
        input.Controls.Add(sources, 0, 0)
        input.SetColumnSpan(sources, 3)
        input.Controls.Add(New Label With {.Text = "Tulemuste kaust", .AutoSize = True, .Anchor = AnchorStyles.Left}, 0, 1)
        destination.Dock = DockStyle.None
        destination.Anchor = AnchorStyles.Left Or AnchorStyles.Right
        input.Controls.Add(destination, 1, 1)
        input.Controls.Add(chooseFolderButton, 2, 1)
        ' Selgitus omal real, murdub akna laiuses.
        Dim note As New Label With {.Text = "OK = mõõtkava kinnitatud mõõtudega. Kahtlased lähevad kausta 'Kontrolli' – vaata eelvaadet ja kinnita.", .AutoSize = True, .Tag = "muted", .Margin = New Padding(3, 6, 3, 0)}
        input.Controls.Add(note, 0, 2)
        input.SetColumnSpan(note, 3)
        layout.Controls.Add(input, 0, 1)
        layout.Controls.Add(summary, 0, 2)
        ' Pikad tekstid murduvad akna laiuses (ei lükka midagi paremale välja).
        AddHandler layout.SizeChanged, Sub()
                                           Dim room = Math.Max(240, layout.ClientSize.Width - layout.Padding.Horizontal - 30)
                                           note.MaximumSize = New Size(room, 0)
                                           summary.MaximumSize = New Size(room, 0)
                                       End Sub
        Dim split As New SplitContainer With {.Dock = DockStyle.Fill, .SplitterWidth = 6}
        ' Tabel ~68 % laiusest (kõik veerud nähtaval); suhe jääb samaks akna suuruse muutmisel ja vaate avamisel,
        ' kuni kasutaja ise jaotajat hiirega ei lohista (SplitterMoved tuleb ka paigutusest, see ei ole kasutaja liigutus).
        Dim userMoved = False, dragging = False
        AddHandler split.MouseDown, Sub() dragging = True
        AddHandler split.MouseUp, Sub() dragging = False
        AddHandler split.SplitterMoved, Sub()
                                            If dragging Then userMoved = True
                                        End Sub
        ' 1.44.1 (Jüri logi 26.12.2026: "SplitterDistance must be between Panel1MinSize and Width - Panel2MinSize"): kui programm on
        ' peidetud teavitusalale, on vaate suurus ajutine ja soovitud koht ei pruugi lubatud vahemikku mahtuda. Siis jääb jaotus nagu on.
        Dim fitSplit = Sub()
                           If userMoved OrElse split.Width < 400 OrElse Not split.IsHandleCreated OrElse Not split.Visible Then Return
                           Dim wanted = CInt(split.Width * 0.68)
                           If wanted < split.Panel1MinSize OrElse wanted > split.Width - split.Panel2MinSize - split.SplitterWidth Then Return
                           Try
                               If Math.Abs(split.SplitterDistance - wanted) > 2 Then split.SplitterDistance = wanted
                           Catch ex As InvalidOperationException
                               Diagnostics.EventInfo("Jooniste puhastaja", "Jaotust ei saanud seada: " & ex.Message)
                           End Try
                       End Sub
        AddHandler split.SizeChanged, Sub() fitSplit()
        AddHandler split.VisibleChanged, Sub() fitSplit()
        AddHandler split.HandleCreated, Sub() fitSplit()
        For Each column In {"Fail", "Detail", "Olek", "Mõõtkava", "Kontroll", "Paksus", "Materjal", "Kogus", "Mõõdud (mm)", "Märkused"}
            grid.Columns.Add(column, column)
        Next
        grid.Columns(0).FillWeight = 150
        grid.Columns(1).FillWeight = 130
        grid.Columns(4).FillWeight = 130
        grid.Columns(9).FillWeight = 260
        ' Päised ühel real ja täies pikkuses (veerg ei lähe päisest kitsamaks; vajadusel tuleb rõhtkerimisriba).
        grid.ColumnHeadersDefaultCellStyle.WrapMode = DataGridViewTriState.False
        grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize
        Dim fitHeaders = Sub()
                             Dim headerFont = If(grid.ColumnHeadersDefaultCellStyle.Font, grid.Font)
                             For Each column As DataGridViewColumn In grid.Columns
                                 column.MinimumWidth = Math.Max(40, TextRenderer.MeasureText(column.HeaderText, headerFont).Width + 16)
                             Next
                         End Sub
        AddHandler grid.HandleCreated, Sub() fitHeaders()
        AddHandler grid.FontChanged, Sub() fitHeaders()
        split.Panel1.Controls.Add(grid)
        split.Panel2.Controls.Add(preview)
        layout.Controls.Add(split, 0, 3)
        layout.Controls.Add(runProgress, 0, 4)
        Dim actions As New FlowLayoutPanel With {.Anchor = AnchorStyles.Right, .AutoSize = True, .WrapContents = False}
        actions.Controls.AddRange(New Control() {confirmButton, openFolderButton, runButton})
        layout.Controls.Add(actions, 0, 5)
        Controls.Add(layout)
        AddHandler addFilesButton.Click, Sub()
                                             Using dialog As New OpenFileDialog With {.Multiselect = True, .Filter = UiMessage.DialogFilter("Joonised (DXF, DWG, GEO, IGES, SVG, PLT)|*.dwg;*.dxf;*.geo;*.igs;*.iges;*.svg;*.plt;*.hpgl"), .Title = UiMessage.DialogTitle("Vali joonised laserile")}
                                                 If dialog.ShowDialog(Me) = DialogResult.OK Then AddInputs(dialog.FileNames)
                                             End Using
                                         End Sub
        AddHandler addFolderButton.Click, Sub()
                                              Using dialog As New FolderBrowserDialog With {.Description = UiMessage.DialogTitle("Vali joonistega kaust"), .UseDescriptionForTitle = True}
                                                  If dialog.ShowDialog(Me) = DialogResult.OK Then AddInputs(DrawingsIn(dialog.SelectedPath))
                                              End Using
                                          End Sub
        AddHandler clearButton.Click, Sub()
                                          If busy Then Return
                                          inputs.Clear()
                                          results.Clear()
                                          destination.Text = ""
                                          RefreshGrid()
                                      End Sub
        AddHandler chooseFolderButton.Click, Sub()
                                                 Using dialog As New FolderBrowserDialog With {.Description = UiMessage.DialogTitle("Vali laserifailide kaust"), .UseDescriptionForTitle = True}
                                                     If dialog.ShowDialog(Me) = DialogResult.OK Then destination.Text = dialog.SelectedPath
                                                 End Using
                                             End Sub
        ' Lohistamine kogu vahelehele (ka tabelile), failid ja kaustad.
        FileDrop.Enable(Me, {".dxf", ".dwg", ".geo", ".igs", ".iges", ".svg", ".plt", ".hpgl"}, Sub(dropped) AddInputs(dropped.SelectMany(Function(item) If(Directory.Exists(item), DrawingsIn(item), {item}))), folders:=True)
        AddHandler grid.SelectionChanged, Sub() ShowSelection()
        AddHandler runButton.Click, Async Sub()
                                        Try
                                            Await RunAsync()
                                        Catch ex As Exception
                                            ShowFailure("Laserifailide tegemine ebaõnnestus", ex)
                                        End Try
                                    End Sub
        AddHandler confirmButton.Click, Sub()
                                            Try
                                                ConfirmSelected()
                                            Catch ex As Exception
                                                ShowFailure("Kinnitamine ebaõnnestus", ex)
                                            End Try
                                        End Sub
        AddHandler openFolderButton.Click, Sub()
                                               If destination.Text = "" OrElse Not Directory.Exists(destination.Text) Then Return
                                               Try
                                                   Process.Start(New ProcessStartInfo(destination.Text) With {.UseShellExecute = True})
                                               Catch ex As Exception When TypeOf ex Is System.ComponentModel.Win32Exception OrElse TypeOf ex Is InvalidOperationException
                                                   ShowFailure("Kausta avamine", ex)
                                               End Try
                                           End Sub
    End Sub

    Public ReadOnly Property IsBusy As Boolean
        Get
            Return busy
        End Get
    End Property

    Private Shared Function DrawingsIn(folder As String) As IEnumerable(Of String)
        Return Directory.EnumerateFiles(folder).Where(Function(item) item.EndsWith(".dwg", StringComparison.OrdinalIgnoreCase) OrElse item.EndsWith(".dxf", StringComparison.OrdinalIgnoreCase) OrElse DxfSorter.ForeignDrawing.Needs(item))
    End Function

    Private Sub AddInputs(paths As IEnumerable(Of String))
        If busy Then Return
        Dim troubles As New List(Of String)
        For Each given In paths
            Dim item = given
            ' 1.42.0: GEO ja IGES teisendatakse kohe DXF-iks; tulemuste kaust tuleb algfaili järgi.
            If DxfSorter.ForeignDrawing.Needs(given) Then
                Try
                    Dim note As String = Nothing
                    item = DxfSorter.ForeignDrawing.AsDxf(given, note)
                    Diagnostics.EventInfo("Laserile: joonis teisendatud", If(note, ""), given)
                    If ForeignNotice.IsWarning(note) Then troubles.Add(Path.GetFileName(given) & ": " & note)
                Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is InvalidDataException OrElse TypeOf ex Is UnauthorizedAccessException
                    troubles.Add(Path.GetFileName(given) & ": " & ex.Message)
                    Diagnostics.Record("Laserile: joonise teisendamine", ex, given)
                    Continue For
                End Try
            End If
            If Not (item.EndsWith(".dwg", StringComparison.OrdinalIgnoreCase) OrElse item.EndsWith(".dxf", StringComparison.OrdinalIgnoreCase)) Then Continue For
            If Not inputs.Contains(item, StringComparer.OrdinalIgnoreCase) Then inputs.Add(item)
        Next
        If troubles.Count > 0 Then UiMessage.Show(Me, String.Join(Environment.NewLine & Environment.NewLine, troubles.Take(8)) & If(troubles.Count > 8, Environment.NewLine & "…", ""), "Laserile", MessageBoxButtons.OK, MessageBoxIcon.Warning)
        results.Clear()
        ' Uus kaust iga partii jaoks: vanu faile üle ei kirjutata ega segata.
        If inputs.Count > 0 AndAlso (destination.Text = "" OrElse Directory.Exists(destination.Text) AndAlso Directory.EnumerateFileSystemEntries(destination.Text).Any()) Then
            Dim folder = Path.GetDirectoryName(Path.GetFullPath(DxfSorter.ForeignDrawing.OriginalOf(inputs(0))))
            If Not String.IsNullOrEmpty(folder) Then destination.Text = Path.Combine(folder, "Laserile " & DateTime.Now.ToString("yyyy-MM-dd HHmm", Globalization.CultureInfo.InvariantCulture))
        End If
        RefreshGrid()
    End Sub

    ' 1.13.76: järgmine tabeli uuendus näitab töö tulemuse teatena (ainult pärast käivitust, mitte iga uuenduse peale).
    Private announceRun As Boolean

    Private Async Function RunAsync() As Task
        If busy OrElse inputs.Count = 0 OrElse destination.Text = "" Then Return
        If Directory.Exists(destination.Text) AndAlso Directory.EnumerateFileSystemEntries(destination.Text).Any() Then
            If UiMessage.Show(Me, "Kaustas on juba faile. Uued failid saavad vajadusel järjenumbri, olemasolevaid üle ei kirjutata." & Environment.NewLine & "Jätkan?", "Laserile",
                               MessageBoxButtons.YesNo, MessageBoxIcon.Question) <> DialogResult.Yes Then Return
        End If
        busy = True
        SetEnabled()
        runProgress.Visible = True
        runProgress.Maximum = inputs.Count
        runProgress.Value = 0
        Dim target = destination.Text
        Dim work = inputs.ToList()
        Try
            Dim reporter As New Progress(Of (Done As Integer, Total As Integer, File As String))(
                Sub(p)
                    runProgress.Value = Math.Min(runProgress.Maximum, p.Done)
                    summary.Text = If(p.File = "", "Valmis.", "Kontrollin " & (p.Done + 1).ToString(Globalization.CultureInfo.InvariantCulture) & "/" & p.Total.ToString(Globalization.CultureInfo.InvariantCulture) & ": " & p.File)
                End Sub)
            results = Await Task.Run(Function() LaserPrep.Process(work, target, reporter, CancellationToken.None))
            runTarget = target
            announceRun = True
        Finally
            busy = False
            runProgress.Visible = False
            SetEnabled()
        End Try
        RefreshGrid()
    End Function

    ' Kontrolli kaustas olev detail tõstetakse sihtkausta (kasutaja vaatas eelvaate üle) ja aruanne kirjutatakse uuesti.
    Private Sub ConfirmSelected()
        Dim chosen = grid.SelectedRows.Cast(Of DataGridViewRow)().Select(Function(r) TryCast(r.Tag, LaserPart)).Where(Function(p) p IsNot Nothing AndAlso p.Status = LaserStatus.Check AndAlso p.OutputPath <> "" AndAlso File.Exists(p.OutputPath)).ToList()
        If chosen.Count = 0 Then Return
        If UiMessage.Show(Me, "Kinnitan " & chosen.Count.ToString(Globalization.CultureInfo.InvariantCulture) & " detaili ja tõstan need kaustast 'Kontrolli' põhikausta?" & Environment.NewLine &
                           "Vaata enne eelvaadet ja märkusi.", "Kinnita", MessageBoxButtons.YesNo, MessageBoxIcon.Question) <> DialogResult.Yes Then Return
        Dim target = If(runTarget <> "", runTarget, destination.Text)
        Dim completed = False
        Try
            For Each part In chosen
                ' Materjali alamkaust ("a" roostevaba, "al" alumiinium) jääb kinnitamisel alles.
                Dim movedFolder = MaterialFolders.Combine(target, part.Material)
                Directory.CreateDirectory(movedFolder)
                Dim moved = Path.Combine(movedFolder, Path.GetFileName(part.OutputPath))
                If File.Exists(moved) Then
                    Throw New IOException("Põhikaustas on juba fail " & Path.GetFileName(moved) & ".")
                End If
                File.Move(part.OutputPath, moved)
                part.OutputPath = moved
                part.Status = LaserStatus.Ok
                part.Notes.Add("Kinnitas kasutaja.")
            Next
            completed = True
        Finally
            ' 1.13.32: aruanne ja tabel uuendatakse ka siis, kui mõne faili tõstmine ebaõnnestus (juba tõstetud detailid on aruandes õiges
            ' kohas). Kui tõstmine ise ebaõnnestus, ei tohi aruande kirjutamise viga algset viga varjata: see läheb hoiatusena logisse.
            Try
                LaserPrep.WriteReport(results, Path.Combine(target, LaserPrep.ReportName))
            Catch ex As Exception When Not completed AndAlso (TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException)
                Diagnostics.Warn("Laserile: aruanne", "Aruannet ei saanud pärast tõrget uuesti kirjutada: " & ex.Message, Path.Combine(target, LaserPrep.ReportName))
            End Try
            If Not completed Then RefreshGrid()
        End Try
        RefreshGrid()
    End Sub

    Private Sub SetEnabled()
        For Each item In {addFilesButton, addFolderButton, clearButton, chooseFolderButton}
            item.Enabled = Not busy
        Next
        runButton.Enabled = Not busy AndAlso inputs.Count > 0
        openFolderButton.Enabled = Not busy AndAlso destination.Text <> "" AndAlso Directory.Exists(destination.Text)
        confirmButton.Enabled = Not busy AndAlso grid.SelectedRows.Cast(Of DataGridViewRow)().Any(Function(r) TypeOf r.Tag Is LaserPart AndAlso DirectCast(r.Tag, LaserPart).Status = LaserStatus.Check)
    End Sub

    Private Shared Function Fmt(value As Double) As String
        Return value.ToString("0.##", Globalization.CultureInfo.InvariantCulture)
    End Function

    Private Shared Function StatusText(value As LaserStatus) As String
        Select Case value
            Case LaserStatus.Ok : Return "OK"
            Case LaserStatus.Check : Return "Kontrolli"
            Case Else : Return "Ei sobi"
        End Select
    End Function

    Private Sub RefreshGrid()
        grid.Rows.Clear()
        If results.Count = 0 Then
            For Each item In inputs
                grid.Rows.Add(Path.GetFileName(DxfSorter.ForeignDrawing.OriginalOf(item)), "", "ootel", "", "", "", "", "", "", "")
            Next
            summary.ForeColor = ForeColor
            summary.Text = If(inputs.Count = 0, "Lisa joonised (DXF, DWG, GEO, IGES, SVG, PLT, ka 10–50 korraga) või lohista need siia.", inputs.Count.ToString(Globalization.CultureInfo.InvariantCulture) & " joonist valmis kontrolliks.")
        Else
            For Each entry In results
                ' Kasutaja näeb oma faili nime, mitte ajutist DXF-i.
                Dim fileName = Path.GetFileName(DxfSorter.ForeignDrawing.OriginalOf(entry.SourcePath))
                If entry.Parts.Count = 0 Then
                    Dim index = grid.Rows.Add(fileName, "", If(entry.DuplicateOf <> "", "sama fail", StatusText(entry.Status)), "", "", "", "", "", "", String.Join(" ", entry.Notes))
                    grid.Rows(index).Tag = entry
                    Colorize(grid.Rows(index), If(entry.DuplicateOf <> "", LaserStatus.Ok, entry.Status))
                    Continue For
                End If
                For Each part In entry.Parts
                    Dim index = grid.Rows.Add(fileName, part.Name, StatusText(part.Status), part.ScaleText, part.ScaleSource,
                        If(part.Thickness.HasValue, Fmt(part.Thickness.Value), ""), part.Material, If(part.Quantity.HasValue, part.Quantity.Value.ToString(Globalization.CultureInfo.InvariantCulture), ""),
                        Fmt(part.Width) & " x " & Fmt(part.Height), String.Join(" ", part.Notes))
                    grid.Rows(index).Tag = part
                    Colorize(grid.Rows(index), part.Status)
                Next
            Next
            Dim parts = results.SelectMany(Function(d) d.Parts).ToList()
            summary.Text = "OK (mõõtkava kinnitatud): " & parts.Where(Function(p) p.Status = LaserStatus.Ok).Count().ToString(Globalization.CultureInfo.InvariantCulture) &
                "   Kontrolli: " & parts.Where(Function(p) p.Status = LaserStatus.Check).Count().ToString(Globalization.CultureInfo.InvariantCulture) &
                "   Ei sobi: " & (parts.Where(Function(p) p.Status = LaserStatus.Rejected).Count() + results.Where(Function(d) d.Parts.Count = 0 AndAlso d.DuplicateOf = "").Count()).ToString(Globalization.CultureInfo.InvariantCulture) &
                "   (" & results.Count.ToString(Globalization.CultureInfo.InvariantCulture) & " joonist; aruanne " & LaserPrep.ReportName & ")"
            ' 1.13.76: värviline kokkuvõte: kõik korras = roheline, kontrollida = kollane, ei sobi = punane.
            Dim rejected = parts.Where(Function(p) p.Status = LaserStatus.Rejected).Count() + results.Where(Function(d) d.Parts.Count = 0 AndAlso d.DuplicateOf = "").Count()
            Dim checking = parts.Where(Function(p) p.Status = LaserStatus.Check).Count()
            summary.ForeColor = If(rejected > 0, AppTheme.ErrorText, If(checking > 0, AppTheme.WarningText, AppTheme.SuccessText))
            If announceRun Then
                announceRun = False
                UiToast.NotifyFolder(Me, "Laserile valmis: " & parts.Where(Function(p) p.Status = LaserStatus.Ok).Count().ToString(Globalization.CultureInfo.InvariantCulture) & " korras" &
                    If(checking > 0, ", " & checking.ToString(Globalization.CultureInfo.InvariantCulture) & " kontrollida", "") &
                    If(rejected > 0, ", " & rejected.ToString(Globalization.CultureInfo.InvariantCulture) & " ei sobi", "") & ".",
                    If(runTarget <> "", runTarget, destination.Text), If(rejected > 0, ToastKind.Failure, If(checking > 0, ToastKind.Warning, ToastKind.Success)))
            End If
        End If
        SetEnabled()
        ShowSelection()
    End Sub

    Private Shared Sub Colorize(row As DataGridViewRow, value As LaserStatus)
        row.Cells(2).Style.BackColor = If(value = LaserStatus.Ok, Color.FromArgb(214, 240, 218), If(value = LaserStatus.Check, Color.FromArgb(255, 236, 200), Color.FromArgb(250, 214, 214)))
        row.Cells(2).Style.ForeColor = AppTheme.Ink
    End Sub

    Private Sub ShowSelection()
        SetEnabled()
        Dim row = grid.CurrentRow
        If row Is Nothing Then
            preview.Display(Nothing, Nothing)
            Return
        End If
        Dim part = TryCast(row.Tag, LaserPart)
        Dim owner = If(TryCast(row.Tag, LaserDrawing), results.FirstOrDefault(Function(d) part IsNot Nothing AndAlso d.Parts.Contains(part)))
        preview.Display(owner, part)
    End Sub

    Private Sub ShowFailure(context As String, ex As Exception)
        summary.Text = context & ": " & ex.Message
        summary.ForeColor = AppTheme.ErrorText
        Diagnostics.ShowError(FindForm(), context, ex, If(inputs.Count = 1, inputs(0), Nothing))
    End Sub

    ' Joonise eelvaade: kogu leht hallina, valitud detail täidetud (roheline OK, oranž kontrolli, punane ei sobi), teised detailid raamiga.
    Private Class PreviewCanvas
        Inherits Panel

        Private shown As LaserDrawing
        Private part As LaserPart
        Private lines As List(Of PointF())
        Private minX, minY, maxX, maxY As Double

        Public Sub New()
            DoubleBuffered = True
            BackColor = Color.White
            ResizeRedraw = True
        End Sub

        Public Sub Display(selectedDrawing As LaserDrawing, selectedPart As LaserPart)
            If selectedDrawing IsNot shown Then
                shown = selectedDrawing
                lines = Nothing
                If shown?.Sheet IsNot Nothing AndAlso shown.Sheet.Curves.Count > 0 Then
                    lines = shown.Sheet.Curves.Select(Function(c)
                                                            Dim n = If(c.Kind = LaserCurveKind.Line, 1, 24)
                                                            Return Enumerable.Range(0, n + 1).Select(Function(k)
                                                                                                         Dim p = c.PointAt(k / n)
                                                                                                         Return New PointF(CSng(p.X), CSng(p.Y))
                                                                                                     End Function).ToArray()
                                                        End Function).ToList()
                    ' Vaade detailide ümber (kaugele jäänud prügi ei vähenda pilti).
                    Dim boxes = If(shown.Parts.Count > 0, shown.Parts.Select(Function(p) p.SourceBounds).ToList(), Nothing)
                    If boxes IsNot Nothing Then
                        minX = boxes.Min(Function(b) b.MinX) : maxX = boxes.Max(Function(b) b.MaxX)
                        minY = boxes.Min(Function(b) b.MinY) : maxY = boxes.Max(Function(b) b.MaxY)
                        Dim padX = (maxX - minX) * 0.15 + 1, padY = (maxY - minY) * 0.15 + 1
                        minX -= padX : maxX += padX : minY -= padY : maxY += padY
                    Else
                        minX = lines.Min(Function(l) l.Min(Function(p) p.X)) : maxX = lines.Max(Function(l) l.Max(Function(p) p.X))
                        minY = lines.Min(Function(l) l.Min(Function(p) p.Y)) : maxY = lines.Max(Function(l) l.Max(Function(p) p.Y))
                    End If
                End If
            End If
            part = selectedPart
            Invalidate()
        End Sub

        Protected Overrides Sub OnPaint(e As PaintEventArgs)
            MyBase.OnPaint(e)
            If lines Is Nothing OrElse maxX <= minX OrElse maxY <= minY Then
                TextRenderer.DrawText(e.Graphics, "Eelvaade: vali rida", Font, ClientRectangle, Color.Gray, TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter)
                Return
            End If
            Dim g = e.Graphics
            g.SmoothingMode = SmoothingMode.AntiAlias
            Dim scale = CSng(Math.Min((Width - 20) / (maxX - minX), (Height - 20) / (maxY - minY)))
            Dim ox = CSng(10 + ((Width - 20) - (maxX - minX) * scale) / 2), oy = CSng(10 + ((Height - 20) - (maxY - minY) * scale) / 2)
            Dim map = Function(x As Double, y As Double) New PointF(CSng(ox + (x - minX) * scale), CSng(Height - oy - (y - minY) * scale))
            Using gray As New Pen(Color.FromArgb(170, 170, 170), 1)
                For Each line In lines
                    g.DrawLines(gray, line.Select(Function(p) map(p.X, p.Y)).ToArray())
                Next
            End Using
            For Each other In shown.Parts
                Dim b = other.SourceBounds
                Dim tone = If(other.Status = LaserStatus.Ok, Color.FromArgb(40, 160, 70), If(other.Status = LaserStatus.Check, Color.FromArgb(230, 140, 0), Color.FromArgb(200, 40, 40)))
                Dim corner = map(b.MinX, b.MaxY), far = map(b.MaxX, b.MinY)
                Using pen As New Pen(tone, If(other Is part, 2.5F, 1.2F))
                    g.DrawRectangle(pen, corner.X, corner.Y, Math.Max(1, far.X - corner.X), Math.Max(1, far.Y - corner.Y))
                End Using
                If other Is part Then
                    Using shape As New GraphicsPath(FillMode.Alternate)
                        For Each contour In other.SourceContours()
                            If contour.Count >= 3 Then shape.AddPolygon(contour.Select(Function(p) map(p.X, p.Y)).ToArray())
                        Next
                        Using fill As New SolidBrush(Color.FromArgb(90, tone))
                            g.FillPath(fill, shape)
                        End Using
                        Using pen As New Pen(tone, 2)
                            g.DrawPath(pen, shape)
                        End Using
                    End Using
                End If
            Next
        End Sub
    End Class
End Class
