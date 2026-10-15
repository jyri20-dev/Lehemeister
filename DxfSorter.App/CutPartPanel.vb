Imports System.Drawing
Imports System.Globalization
Imports System.IO
Imports System.Text.Json
Imports System.Threading.Tasks
Imports System.Windows.Forms

' Jooniste puhastaja režiim „Lõikedetail“ (kavand §11.2 „Tabel (B)“ ja „Eksport (B)“). Iga algfail (DXF/DWG) analüüsitakse DrawingPrep teegiga;
' rida (DxfSorter.CutPartRow) näitab olekut värviga: roheline = kinnita, kollane = kontrolli, punane = sisesta mõõtkava või paranda, sinine = vali
' vaade. Mõõtkava ja tegeliku laiuse saab tabelis muuta (rida „Mõõtkava käsitsi“), muutus tühistab kinnituse. „Märgi kõik kasutatavad“ märgib
' ainult rohelised read. Salvestatakse ainult kinnitatud read: üks detail faili kohta, kõrval andmefail (CutPartExport).
Friend Class CutPartPanel
    Inherits UserControl
    Private ReadOnly rows As New List(Of DxfSorter.CutPartRow)
    Private ReadOnly grid As New DataGridView With {.Dock = DockStyle.Fill, .AllowUserToAddRows = False, .AllowUserToDeleteRows = False, .AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, .RowHeadersVisible = False, .EditMode = DataGridViewEditMode.EditOnEnter}
    Private ReadOnly chooseView As New Button With {.Text = "Vali vaade…", .AutoSize = True, .Enabled = False}
    Private ReadOnly markAll As New CheckBox With {.Text = "Märgi kõik kasutatavad", .AutoSize = True, .Enabled = False}
    Private ReadOnly export As New Button With {.Text = "Salvesta lõikedetailid", .AutoSize = True, .Enabled = False, .Tag = "primary"}
    Private ReadOnly summary As New Label With {.AutoSize = True, .Font = New Font("Segoe UI", 13, FontStyle.Bold), .Text = "Vali DXF- või DWG-failid"}
    Private ReadOnly status As New TextBox With {.Multiline = True, .ReadOnly = True, .Dock = DockStyle.Fill, .ScrollBars = ScrollBars.Vertical}
    Private busy As Boolean
    Private refreshing As Boolean
    Private ReadOnly Levels As New Dictionary(Of DxfSorter.CutPartLevel, (Back As Color, Fore As Color)) From {
        {DxfSorter.CutPartLevel.Ok, (Color.FromArgb(223, 240, 216), Color.FromArgb(30, 100, 40))},
        {DxfSorter.CutPartLevel.Warn, (Color.FromArgb(252, 243, 207), Color.FromArgb(138, 90, 0))},
        {DxfSorter.CutPartLevel.Error, (Color.FromArgb(248, 215, 218), Color.FromArgb(160, 30, 40))},
        {DxfSorter.CutPartLevel.Choose, (Color.FromArgb(218, 234, 252), Color.FromArgb(0, 90, 170))}}

    ' Salvestuskaust (puhastaja vormi väli „Tulemuste kaust“).
    Public Property DestinationProvider As Func(Of String)
    ' Viimane analüüs või salvestus (akna test ootab selle lõppu).
    Friend Property Pending As Task = Task.CompletedTask
    Friend ReadOnly Property IsBusy As Boolean
        Get
            Return busy
        End Get
    End Property
    ' Analüüsi või salvestuse algus ja lõpp: puhastaja vorm keelab selle ajaks failivaliku ja režiimi vahetuse.
    Friend Event BusyChanged As EventHandler
    Friend ReadOnly Property Items As IReadOnlyList(Of DxfSorter.CutPartRow)
        Get
            Return rows
        End Get
    End Property

    Public Sub New()
        Dim layout As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 5}
        layout.RowStyles.Add(New RowStyle(SizeType.Absolute, 56))
        layout.RowStyles.Add(New RowStyle(SizeType.Absolute, 38))
        layout.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        layout.RowStyles.Add(New RowStyle(SizeType.Absolute, 52))
        layout.RowStyles.Add(New RowStyle(SizeType.Absolute, 95))
        layout.Controls.Add(New Label With {.Dock = DockStyle.Fill, .Tag = "muted", .Text = "Lõikedetail: üks detail faili kohta, mm, kiht CUT täpsete kaartega, painutus BEND ja märgistus ANNOTATION. Roheline = kinnita, kollane = kontrolli, punane = sisesta mõõtkava või paranda, sinine = vali vaade. Salvestatakse ainult kinnitatud read; mõõtkava või laiuse muutmine tühistab kinnituse."}, 0, 0)
        layout.Controls.Add(summary, 0, 1)
        layout.Controls.Add(grid, 0, 2)
        Dim actions As New FlowLayoutPanel With {.Dock = DockStyle.Fill}
        actions.Controls.AddRange(New Control() {chooseView, markAll, export})
        layout.Controls.Add(actions, 0, 3)
        layout.Controls.Add(status, 0, 4)
        Controls.Add(layout)
        grid.Columns.Add(New DataGridViewCheckBoxColumn With {.Name = "Kinnitatud", .HeaderText = "Kinnitatud", .FillWeight = 60})
        For Each column In {("Olek", 40), ("Fail", 170), ("Allika laius", 70), ("Mõõtkava ×", 70), ("Tegelik laius mm", 80), ("Suurus mm", 90), ("Detaile", 50), ("Tulemus", 330)}
            grid.Columns.Add(New DataGridViewTextBoxColumn With {.Name = column.Item1, .HeaderText = column.Item1, .FillWeight = column.Item2, .ReadOnly = column.Item1 <> "Mõõtkava ×" AndAlso column.Item1 <> "Tegelik laius mm"})
        Next
        ' Tabelit ei sordita: tabeli rida i on rows(i) (linnuke, mõõtkava, laius, vaate valik). Päise klõpsuga sorditud tabelis läheks operaatori
        ' muudatus teise faili külge ja RefreshRows kirjutaks read vaikselt tagasi algjärjekorda.
        For Each gridColumn As DataGridViewColumn In grid.Columns
            gridColumn.SortMode = DataGridViewColumnSortMode.NotSortable
        Next
        grid.Columns("Olek").DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter
        grid.Columns("Tulemus").DefaultCellStyle.WrapMode = DataGridViewTriState.True
        AddHandler grid.CellBeginEdit, AddressOf BeginEdit
        AddHandler grid.CellEndEdit, AddressOf EndEdit
        AddHandler grid.CurrentCellDirtyStateChanged, Sub()
                                                          If grid.IsCurrentCellDirty AndAlso TypeOf grid.CurrentCell Is DataGridViewCheckBoxCell Then grid.CommitEdit(DataGridViewDataErrorContexts.Commit)
                                                      End Sub
        AddHandler grid.CellValueChanged, AddressOf ReviewChanged
        AddHandler grid.SelectionChanged, Sub() UpdateButtons()
        AddHandler grid.CellDoubleClick, Sub(sender, e)
                                             If e.RowIndex >= 0 AndAlso rows(e.RowIndex).Result IsNot Nothing AndAlso rows(e.RowIndex).Result.Views.Count > 1 Then PickView(e.RowIndex)
                                         End Sub
        AddHandler chooseView.Click, Sub()
                                         If grid.CurrentRow IsNot Nothing Then PickView(grid.CurrentRow.Index)
                                     End Sub
        AddHandler markAll.CheckedChanged, Sub()
                                               If refreshing OrElse busy Then Return
                                               status.Text = DxfSorter.CutPartRow.MarkUsable(rows, markAll.Checked)
                                               RefreshRows()
                                           End Sub
        AddHandler export.Click, Async Sub()
                                     Try
                                         Await ExportAsync()
                                     Catch ex As Exception
                                         status.Text = "Lõikedetailide salvestamine ebaõnnestus: " & ex.Message
                                         Diagnostics.ShowError(FindForm(), "Lõikedetailide salvestamine ebaõnnestus", ex)
                                     End Try
                                 End Sub
    End Sub

    ''' <summary>Analüüsib algfailid (DXF/DWG; PDF/STEP/IGES rida on punane) ja täidab tabeli. Samad failid, mis kettal ei muutunud: tabel jääb
    ''' (režiimi vahetamine ei analüüsi uuesti ega kaota kinnitusi).</summary>
    Public Function LoadAsync(sources As IEnumerable(Of String)) As Task
        Dim list = sources.Distinct(StringComparer.OrdinalIgnoreCase).ToList()
        If rows.Count > 0 AndAlso rows.Select(Function(r) r.SourcePath).SequenceEqual(list, StringComparer.OrdinalIgnoreCase) AndAlso rows.All(Function(r) r.Result IsNot Nothing AndAlso r.Result.IsCurrent()) Then
            Pending = Task.CompletedTask
        Else
            Pending = LoadCoreAsync(list)
        End If
        Return Pending
    End Function

    ' Akna test: olekuveeru taustavärv ja „Märgi kõik kasutatavad“.
    Friend Function LevelBackColor(index As Integer) As Color
        Return grid.Rows(index).Cells("Olek").Style.BackColor
    End Function

    Friend Sub SetMarkAll(value As Boolean)
        markAll.Checked = value
    End Sub

    ' Akna test: sorditavate veergude nimed (peab olema tühi).
    Friend Function SortableColumns() As List(Of String)
        Return grid.Columns.Cast(Of DataGridViewColumn)().Where(Function(c) c.SortMode <> DataGridViewColumnSortMode.NotSortable).Select(Function(c) c.Name).ToList()
    End Function

    ' Akna test: operaator liigub tabelis rea mõõtkava ja tegeliku laiuse lahtrist läbi midagi sisestamata (CurrentCell nagu klõps või Tab:
    ' muutmine algab ja lõpeb tabeli enda sündmustega CellBeginEdit/CellEndEdit). Tagastab nende lahtrite lõppenud muutmiste arvu, et test
    ' ei läbiks tühjalt.
    Friend Function PassThroughEditCells(index As Integer) As Integer
        Dim ended = 0
        Dim onEnd As DataGridViewCellEventHandler = Sub(sender, e)
                                                        Dim edited = grid.Columns(e.ColumnIndex).Name
                                                        If e.RowIndex = index AndAlso (edited = "Mõõtkava ×" OrElse edited = "Tegelik laius mm") Then ended += 1
                                                    End Sub
        AddHandler grid.CellEndEdit, onEnd
        Try
            For Each columnName In {"Mõõtkava ×", "Tegelik laius mm"}
                grid.CurrentCell = grid.Rows(index).Cells(columnName)
                If Not grid.IsCurrentCellInEditMode AndAlso Not grid.BeginEdit(False) Then Throw New InvalidOperationException(rows(index).Name & ": lahter '" & columnName & "' ei läinud muutmisrežiimi. " & status.Text)
            Next
            grid.CurrentCell = Nothing
        Finally
            RemoveHandler grid.CellEndEdit, onEnd
        End Try
        Return ended
    End Function

    Private Async Function LoadCoreAsync(sources As List(Of String)) As Task
        If busy Then Return
        rows.Clear()
        rows.AddRange(sources.Select(Function(source) New DxfSorter.CutPartRow(source)))
        SetBusy(True)
        status.Text = "Analüüsin mõõtkava, raami ja vaateid…"
        Try
            Dim results = Await Task.Run(Function()
                                             Dim analysed As New List(Of DxfSorter.DrawingPrepResult)
                                             For Each row In rows
                                                 Using operation = Diagnostics.BeginOperation("Lõikedetaili analüüs (DrawingPrep)", row.SourcePath, row.SourcePath)
                                                     Dim result = DxfSorter.DrawingPrepAnalysis.Analyze(row.SourcePath)
                                                     operation.Complete(result.ScaleText & "; " & result.SheetText & If(result.ErrorText Is Nothing, "", "; " & result.ErrorText))
                                                     analysed.Add(result)
                                                 End Using
                                             Next
                                             Return analysed
                                         End Function)
            For i = 0 To rows.Count - 1
                rows(i).Assign(results(i))
                Diagnostics.EventInfo("Lõikedetaili rida", rows(i).Name & ": " & rows(i).Level.ToString() & "; " & rows(i).Status, rows(i).SourcePath)
            Next
            Dim open = rows.Where(Function(r) r.NeedsViewChoice).Count()
            status.Text = $"Analüüsitud {rows.Count} faili. Kontrolli mõõtkava ja suurust ning märgi read kinnitatuks." & If(open > 0, $" {open} failil on mitu sarnast vaadet: vali rida ja vajuta 'Vali vaade…'.", "")
        Finally
            SetBusy(False)
        End Try
        refreshing = True : markAll.Checked = False : refreshing = False
        RefreshRows()
    End Function

    Private Sub SetBusy(value As Boolean)
        busy = value
        grid.Enabled = Not value
        markAll.Enabled = Not value AndAlso rows.Count > 0
        UpdateButtons()
        UseWaitCursor = value
        RaiseEvent BusyChanged(Me, EventArgs.Empty)
    End Sub

    Private Sub UpdateButtons()
        Dim current = If(grid.CurrentRow Is Nothing OrElse grid.CurrentRow.Index >= rows.Count, Nothing, rows(grid.CurrentRow.Index))
        chooseView.Enabled = Not busy AndAlso current IsNot Nothing AndAlso current.Result IsNot Nothing AndAlso current.Result.Views.Count > 1
        export.Enabled = Not busy AndAlso rows.Any(Function(r) r.Reviewed)
    End Sub

    Private Sub RefreshRows()
        refreshing = True
        Try
            If grid.Rows.Count <> rows.Count Then
                grid.Rows.Clear()
                For Each row In rows : grid.Rows.Add() : Next
            End If
            For i = 0 To rows.Count - 1
                Dim row = rows(i), cells = grid.Rows(i).Cells
                cells("Kinnitatud").Value = row.Reviewed
                cells("Olek").Value = row.LevelSymbol
                cells("Fail").Value = row.Name
                cells("Allika laius").Value = row.SourceWidthText
                cells("Mõõtkava ×").Value = row.ScaleText
                cells("Tegelik laius mm").Value = row.RealWidthText
                cells("Suurus mm").Value = row.SizeText
                cells("Detaile").Value = If(row.Result Is Nothing OrElse row.Result.PartCount = 0, "", row.Result.PartCount.ToString(CultureInfo.InvariantCulture))
                cells("Tulemus").Value = row.Status
                cells("Tulemus").ToolTipText = row.Detail
                Dim colors As (Back As Color, Fore As Color) = Nothing
                If Levels.TryGetValue(row.Level, colors) Then
                    cells("Olek").Style.BackColor = colors.Back : cells("Olek").Style.ForeColor = colors.Fore
                    cells("Tulemus").Style.ForeColor = colors.Fore
                Else
                    cells("Olek").Style.BackColor = Color.Empty : cells("Olek").Style.ForeColor = Color.Empty
                    cells("Tulemus").Style.ForeColor = Color.Empty
                End If
            Next
            Dim green = rows.Where(Function(r) r.Level = DxfSorter.CutPartLevel.Ok).Count()
            summary.Text = $"{rows.Count} faili · {green} rohelist · {rows.Where(Function(r) r.NeedsViewChoice).Count()} vajab vaate valikut · {rows.Where(Function(r) r.Reviewed).Count()} kinnitatud"
        Finally
            refreshing = False
        End Try
        UpdateButtons()
    End Sub

    ' Mõõtkava ja laiust saab muuta ainult analüüsitud ja vaate valikuta real.
    Private Sub BeginEdit(sender As Object, e As DataGridViewCellCancelEventArgs)
        Dim name = grid.Columns(e.ColumnIndex).Name
        If name <> "Mõõtkava ×" AndAlso name <> "Tegelik laius mm" Then Return
        Dim row = rows(e.RowIndex)
        If row.NeedsViewChoice Then
            e.Cancel = True
            status.Text = row.Name & ": vali enne vaade ('Vali vaade…'): mõõtkava ja tegelik laius arvutatakse valitud vaate mõõtudest."
        ElseIf row.Result Is Nothing OrElse row.Result.ScaleState = "Error" OrElse row.Result.ScaleState = "NotApplicable" Then
            e.Cancel = True
            status.Text = row.Name & ": analüüsi tulemus puudub, mõõtkava ei saa sisestada."
        End If
    End Sub

    ' EditOnEnter: muutmine algab juba lahtrisse klõpsamisel või Tabiga liikumisel ja lõpeb ka muutmata (Esc, teine lahter, fookus mujale, nt
    ' „Salvesta lõikedetailid“). Lahtri tekst on ümardatud ("0.###", "0.####"): muutmata tekst ei ole operaatori sisestus. Muidu muutuks
    ' mitte-ümmarguse laiusega (nt 100,0002 mm) rida „Mõõtkava käsitsi“-ks, kaotaks kinnituse ja kollane rida võiks muutuda roheliseks.
    Private Sub EndEdit(sender As Object, e As DataGridViewCellEventArgs)
        Dim name = grid.Columns(e.ColumnIndex).Name
        If name <> "Mõõtkava ×" AndAlso name <> "Tegelik laius mm" Then Return
        Dim text = TryCast(grid.Rows(e.RowIndex).Cells(e.ColumnIndex).Value, String)
        Dim row = rows(e.RowIndex)
        Dim shown = If(name = "Mõõtkava ×", row.ScaleText, row.RealWidthText)
        If String.Equals(If(text, ""), shown, StringComparison.Ordinal) Then Return
        SetCellText(e.RowIndex, name, text)
    End Sub

    ''' <summary>Operaatori mõõtkava või tegelik laius (ka akna testis). Vigane arv: rida jääb endiseks ja põhjus on olekureal.</summary>
    Friend Sub SetCellText(index As Integer, column As String, text As String)
        Dim row = rows(index)
        Try
            If column = "Mõõtkava ×" Then row.SetScaleText(text) Else row.SetRealWidthText(text)
            status.Text = row.Name & ": " & row.Status
            Diagnostics.EventInfo("Lõikedetaili mõõtkava käsitsi", row.Name & ": " & row.Status, row.SourcePath)
        Catch ex As Exception When TypeOf ex Is ArgumentException OrElse TypeOf ex Is InvalidOperationException
            status.Text = ex.Message
        End Try
        RefreshRows()
    End Sub

    Private Sub ReviewChanged(sender As Object, e As DataGridViewCellEventArgs)
        If refreshing OrElse e.RowIndex < 0 OrElse grid.Columns(e.ColumnIndex).Name <> "Kinnitatud" Then Return
        SetReviewed(e.RowIndex, CBool(grid.Rows(e.RowIndex).Cells(e.ColumnIndex).Value))
    End Sub

    ''' <summary>Kinnituse linnuke (ka akna testis). Keeldumisel (vaate valik, puuduv laius) jääb linnuke maha ja põhjus on olekureal.</summary>
    Friend Sub SetReviewed(index As Integer, value As Boolean)
        Dim reason As String = Nothing
        If Not rows(index).TrySetReviewed(value, reason) Then status.Text = reason
        BeginInvoke(New Action(AddressOf RefreshRows))
    End Sub

    Private Sub PickView(index As Integer)
        Dim row = rows(index)
        If row.Result Is Nothing OrElse row.Result.Views.Count < 2 Then
            status.Text = "Vali tabelist fail, mille joonisel on mitu sarnast vaadet."
            Return
        End If
        Using picker As New ViewChoiceForm(row.Result, row.Name)
            If picker.ShowDialog(FindForm()) <> DialogResult.OK OrElse picker.ChosenIndex < 0 Then Return
            ApplyViewChoice(index, picker.ChosenIndex)
        End Using
    End Sub

    ''' <summary>Operaatori vaate valik real (vaate valiku aken või akna test).</summary>
    Friend Sub ApplyViewChoice(index As Integer, view As Integer)
        Dim row = rows(index)
        Try
            row.ChooseView(view)
            status.Text = $"{row.Name}: vaade {view + 1}/{row.Result.Views.Count} valitud, suurus {row.SizeText} mm" & If(row.Reviewed, "; rida on kinnitatud.", "; kontrolli rida (mõõtkava) ja kinnita see ise.")
            Diagnostics.EventInfo("Lõikedetaili vaate valik", status.Text, row.SourcePath)
        Catch ex As Exception When TypeOf ex Is ArgumentException OrElse TypeOf ex Is InvalidOperationException
            status.Text = $"{row.Name}: vaadet ei saanud valida ({ex.Message})."
        End Try
        RefreshRows()
    End Sub

    ''' <summary>Salvestab kinnitatud read. Kõik sihtfailid kontrollitakse enne kirjutamist (olemasolevat üle ei kirjutata); ühe rea viga ei peata teisi.
    ''' Rida, mille algfail muutus pärast analüüsi, jääb salvestamata (CutPartRow.ExportParts).</summary>
    Friend Function ExportAsync() As Task
        Pending = ExportCoreAsync()
        Return Pending
    End Function

    Private Async Function ExportCoreAsync() As Task
        If busy Then Return
        grid.EndEdit()
        Dim folderText = If(DestinationProvider Is Nothing, "", DestinationProvider.Invoke())
        If String.IsNullOrWhiteSpace(folderText) Then Throw New InvalidOperationException("Vali kõigepealt salvestuskaust.")
        Dim folder = Path.GetFullPath(folderText)
        Dim jobs As New List(Of (Row As DxfSorter.CutPartRow, Targets As List(Of String)))
        Dim stems As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        For Each row In rows.Where(Function(r) r.Reviewed)
            Dim stem = Path.GetFileNameWithoutExtension(row.SourcePath), unique = stem, occurrence = 1
            While Not stems.Add(unique)
                occurrence += 1
                unique = stem & "_joonis" & occurrence.ToString(CultureInfo.InvariantCulture)
            End While
            ' Failide arv nagu CutPartExport.Export-is (GroupParts), mitte teegi PartCount: lahknemisel ei kuku rida failide arvu pärast.
            Dim targets = DxfSorter.CutPartExport.FileNames(unique, DxfSorter.CutPartExport.GroupParts(row.Result.SelectedRings).Count).Select(Function(n) Path.Combine(folder, n)).ToList()
            For Each target In targets
                If File.Exists(target) OrElse File.Exists(DxfSorter.PartSidecar.PathFor(target)) Then Throw New IOException("Fail on juba olemas: " & target & ". Vali uus kaust.")
            Next
            jobs.Add((row, targets))
        Next
        If jobs.Count = 0 Then Throw New InvalidOperationException("Kinnita vähemalt üks rida.")
        SetBusy(True)
        Dim saved As New List(Of String), failed As New List(Of String), notes As New List(Of String)
        Using operation = Diagnostics.BeginOperation("Lõikedetailide salvestamine", JsonSerializer.Serialize(jobs.Select(Function(j) New With {.source = j.Row.SourcePath, .targets = j.Targets, .scale = j.Row.Scale})))
            Try
                For Each job In jobs
                    Try
                        Dim row = job.Row, targets = job.Targets
                        Dim files = Await Task.Run(Function() row.ExportParts(targets))
                        If files Is Nothing Then
                            ' Algfail muutus pärast analüüsi: rida keeldus (punane, kinnitus maas), teised read salvestatakse.
                            Diagnostics.Warn("Lõikedetaili salvestamine", row.Name & ": " & row.Status, row.SourcePath)
                            failed.Add(row.Name & ": " & row.Status)
                            Continue For
                        End If
                        saved.AddRange(files.Select(Function(f) f.Path))
                        For Each item In files.Where(Function(f) f.ApproximatedEdges > 0)
                            Dim note = Path.GetFileName(item.Path) & ": " & item.ApproximatedEdges.ToString(CultureInfo.InvariantCulture) & " lõiku polüjoonena (" & String.Join(", ", item.ApproximationKinds) & "), vt andmefail."
                            notes.Add(note)
                            Diagnostics.Warn("Lõikedetaili lähendus", note, row.SourcePath)
                        Next
                    Catch ex As Exception
                        Diagnostics.Record("Lõikedetaili salvestamine: " & job.Row.SourcePath, ex, job.Row.SourcePath)
                        job.Row.SetFailure("Salvestamine ebaõnnestus: " & ex.Message, ex.ToString())
                        failed.Add(job.Row.Name & ": " & ex.Message)
                    End Try
                Next
                operation.Complete("Faile=" & saved.Count.ToString(CultureInfo.InvariantCulture) & Environment.NewLine & String.Join(Environment.NewLine, saved))
            Finally
                SetBusy(False)
            End Try
        End Using
        status.Text = $"Salvestatud {saved.Count} lõikedetaili faili kausta {folder}; iga faili kõrval on andmefail (.dxf.json). Algfailid säilivad." &
            If(notes.Count > 0, Environment.NewLine & String.Join(Environment.NewLine, notes.Select(Function(n) "⚠ " & n)), "") &
            If(failed.Count > 0, Environment.NewLine & String.Join(Environment.NewLine, failed.Select(Function(f) "✖ " & f)), "")
        RefreshRows()
    End Function
End Class
