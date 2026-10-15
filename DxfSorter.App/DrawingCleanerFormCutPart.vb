Imports System.Drawing
Imports System.IO
Imports System.Threading.Tasks
Imports System.Windows.Forms

' Jooniste puhastaja režiimi valik (kavand §11.2 „Režiim“): „Puhas joonis“ (A, senine puhastaja) või „Lõikedetail“ (B, CutPartPanel).
' Sama failivalik ja tulemuste kaust; B näitab oma tabelit puhastusvalikute, tabeli ja nuppude asemel. DrawingCleanerForm.vb-s on ainult
' kutsed siia (SetUpCutPart, AnalyzeForModeAsync, CheckCutPartModeAsync).
Partial Class DrawingCleanerForm
    Private ReadOnly cleanMode As New RadioButton With {.Text = "Puhas joonis", .Checked = True, .AutoSize = True}
    Private ReadOnly cutMode As New RadioButton With {.Text = "Lõikedetail", .AutoSize = True}
    Private ReadOnly cutPanel As New CutPartPanel With {.Dock = DockStyle.Fill, .Visible = False}
    Private cleanControls As Control() = Array.Empty(Of Control)()
    ' Failid valiti režiimis „Lõikedetail“: puhastaja eelkontroll on tühistatud ja tehakse uuesti, kui operaator naaseb režiimi „Puhas joonis“.
    Private cleanStale As Boolean
    ' Viimane režiimi vahetus (akna test ootab selle lõppu).
    Private modeSwitch As Task = Task.CompletedTask

    Private Sub SetUpCutPart(layout As TableLayoutPanel, input As TableLayoutPanel, fileNote As Label, settings As Control, actions As Control)
        input.Controls.Remove(fileNote)
        fileNote.Dock = DockStyle.None
        fileNote.Margin = New Padding(16, 6, 0, 0)
        Dim modeRow As New FlowLayoutPanel With {.Dock = DockStyle.Fill, .WrapContents = False}
        modeRow.Controls.AddRange(New Control() {New Label With {.Text = "Režiim:", .AutoSize = True, .Margin = New Padding(0, 6, 6, 0)}, cleanMode, cutMode, fileNote})
        input.Controls.Add(modeRow, 1, 0)
        input.SetColumnSpan(modeRow, 2)
        layout.Controls.Add(cutPanel, 0, 2)
        layout.SetRowSpan(cutPanel, 4)
        cleanControls = {settings, summary, grid, actions}
        cutPanel.DestinationProvider = Function() destination.Text
        AddHandler cutMode.CheckedChanged, Async Sub()
                                               Try
                                                   modeSwitch = SwitchModeAsync()
                                                   Await modeSwitch
                                               Catch ex As Exception
                                                   ShowFailure(If(cutMode.Checked, "Lõikedetaili analüüs ebaõnnestus", "Analüüs ebaõnnestus"), ex)
                                               End Try
                                           End Sub
        ' Lõikedetaili analüüsi või salvestuse ajal ei saa faile ega režiimi vahetada: muidu jääks uus valik vaikselt analüüsimata.
        AddHandler cutPanel.BusyChanged, Sub()
                                             For Each control In New Control() {selectFiles, selectFolder, cleanMode, cutMode}
                                                 control.Enabled = Not cutPanel.IsBusy
                                             Next
                                         End Sub
    End Sub

    ' Lõikedetail analüüsib algfaile (DWG/DXF enne ettevalmistust; PDF/STEP/IGES rida on punane).
    Private Function CutSources() As List(Of String)
        Return files.Select(Function(file) SourceOf(file)).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
    End Function

    Private Async Function SwitchModeAsync() As Task
        Dim cut = cutMode.Checked
        For Each control In cleanControls
            control.Visible = Not cut
        Next
        cutPanel.Visible = cut
        Diagnostics.EventInfo("Programmi olek", "DrawingCleanerForm; režiim=" & If(cut, "Lõikedetail", "Puhas joonis"), eventKind:="state_changed")
        If files.Count = 0 Then Return
        If cut Then
            Await cutPanel.LoadAsync(CutSources())
        ElseIf cleanStale Then
            ' Failid valiti režiimis „Lõikedetail“: puhastaja eelkontroll nende failidega (eelmise valiku plaani ei näidata ega salvestata).
            cleanStale = False
            Await AnalyzeFilesAsync(True)
        End If
    End Function

    ' Failide valik ja peaaknast avamine: analüüs valitud režiimis. Režiimis „Lõikedetail“ tühistatakse puhastaja eelmise valiku
    ' eelkontroll (plaan, tabel, salvestusnupp); see tehakse uute failidega, kui operaator naaseb režiimi „Puhas joonis“.
    Private Async Function AnalyzeForModeAsync() As Task
        If cutMode.Checked Then
            InvalidatePlans()
            cleanStale = True
            status.Text = "Failid valiti režiimis 'Lõikedetail': puhastaja analüüsib need, kui valid režiimi 'Puhas joonis'."
            Await cutPanel.LoadAsync(CutSources())
        Else
            cleanStale = False
            Await AnalyzeFilesAsync(True)
        End If
    End Function

    ' Akna test CI-s (--clean-smoke-test, kolmas argument = prep-fixtures\scale6.dxf; samas kaustas three-views.dwg): režiim „Lõikedetail“,
    ' failivalik selles režiimis (analüüsi ajal failivalik ja režiimi vahetus keelatud, puhastaja vana eelkontroll tühistatud), värvid ja
    ' olekud, pilt loikedetail.png, „Märgi kõik kasutatavad“ ainult roheline, vaate valik real (aken), käsitsi mõõtkava tühistab kinnituse,
    ' lahtrist läbi liikumine ilma sisestuseta ei muuda rida, tabelit ei saa sortida, salvestus koos andmefailidega ja tagasi „Puhas joonis“
    ' (puhastaja analüüsib uued failid). Kohalikult seda ei käivitata (avab akna).
    Private Async Function CheckCutPartModeAsync(scaleFixture As String, folder As String) As Task
        Dim threeViews = Path.Combine(Path.GetDirectoryName(scaleFixture), "three-views.dwg")
        If Not File.Exists(threeViews) Then Throw New InvalidDataException("prep-fixtures kaustas puudub three-views.dwg: " & threeViews)
        ' Puhastaja tabelis on eelmise testi (CheckDimensionWarningAsync) scale6.dxf; operaator vahetab režiimi ja valib siis uued failid.
        destination.Text = Path.Combine(folder, "loikedetail")
        cutMode.Checked = True
        Await modeSwitch
        If Not cutPanel.Visible OrElse grid.Visible Then Throw New InvalidDataException("Režiim 'Lõikedetail' peab näitama lõikedetaili tabelit puhastaja tabeli asemel.")
        files.Clear() : files.AddRange({scaleFixture, threeViews})
        sources.Clear() : prepResults.Clear()
        sources(scaleFixture) = scaleFixture : sources(threeViews) = threeViews
        Dim loading = AnalyzeForModeAsync()
        If Not cutPanel.IsBusy OrElse selectFiles.Enabled OrElse cleanMode.Enabled Then Throw New InvalidDataException("Lõikedetaili analüüsi ajal peavad failivalik ja režiimi vahetus olema keelatud.")
        Await loading
        If Not selectFiles.Enabled OrElse Not cleanMode.Enabled Then Throw New InvalidDataException("Pärast lõikedetaili analüüsi peavad failivalik ja režiimi vahetus olema jälle lubatud.")
        If plans.Count <> 0 OrElse grid.Rows.Count <> 0 OrElse exportButton.Enabled Then Throw New InvalidDataException("Failivalik režiimis 'Lõikedetail' peab puhastaja eelmise valiku eelkontrolli tühistama.")
        AppTheme.CheckButtonLayout(Me)
        Dim rows = cutPanel.Items
        If rows.Count <> 2 Then Throw New InvalidDataException("Lõikedetaili tabelis peab olema 2 rida, sai " & rows.Count.ToString())
        Dim scale6 = rows(0), views = rows(1)
        If scale6.Level <> DxfSorter.CutPartLevel.Ok OrElse scale6.ScaleText <> "6" OrElse scale6.SizeText <> "100 × 50" Then Throw New InvalidDataException("1:6 rida peab olema roheline ×6, 100 × 50 mm; sai " & scale6.Level.ToString() & " " & scale6.Status)
        If views.Level <> DxfSorter.CutPartLevel.Choose OrElse Not views.NeedsViewChoice Then Throw New InvalidDataException("Kolme vaatega rida peab olema sinine (vali vaade), sai " & views.Level.ToString())
        If cutPanel.LevelBackColor(0) <> Color.FromArgb(223, 240, 216) OrElse cutPanel.LevelBackColor(1) <> Color.FromArgb(218, 234, 252) Then Throw New InvalidDataException("Olekuveeru värvid: roheline ja sinine.")
        ' Režiimi B paigutus (paneel puhastusjuhtelementide lahtris) CI artefaktiks.
        Using bitmap As New Bitmap(Width, Height)
            DrawToBitmap(bitmap, New Rectangle(Point.Empty, bitmap.Size))
            bitmap.Save(Path.Combine(folder, "loikedetail.png"))
        End Using
        cutPanel.SetMarkAll(True)
        If Not scale6.Reviewed OrElse views.Reviewed Then Throw New InvalidDataException("'Märgi kõik kasutatavad' peab märkima ainult rohelise rea.")
        Using picker As New ViewChoiceForm(views.Result, views.Name)
            Dim shown As New TaskCompletionSource(Of Boolean)
            AddHandler picker.Shown, Sub() shown.TrySetResult(True)
            picker.Show(Me)
            Await shown.Task
            AppTheme.CheckButtonLayout(picker)
            If picker.ConfirmEnabled Then Throw New InvalidDataException("Vaate valiku aknas ei tohi enne valikut saada kinnitada.")
            picker.SelectView(1)
            picker.ConfirmForTest()
            If picker.ChosenIndex <> 1 Then Throw New InvalidDataException("Kinnita see vaade peab valima vaate 2, sai " & picker.ChosenIndex.ToString())
            cutPanel.ApplyViewChoice(1, picker.ChosenIndex)
        End Using
        If views.NeedsViewChoice OrElse views.Result.ActiveView <> 1 OrElse views.Reviewed <> views.IsUsable Then Throw New InvalidDataException("Vaate valik peab sulgema valiku ja kinnitama rohelise rea.")
        cutPanel.SetCellText(0, "Mõõtkava ×", "5")
        If scale6.Reviewed OrElse Not scale6.Status.StartsWith("Mõõtkava käsitsi: ×5", StringComparison.Ordinal) Then Throw New InvalidDataException("Käsitsi mõõtkava peab kinnituse tühistama ja reale kirjutama 'Mõõtkava käsitsi', sai " & scale6.Status)
        cutPanel.SetReviewed(0, True)
        If Not views.Reviewed Then cutPanel.SetReviewed(1, True)
        If Not scale6.Reviewed OrElse Not views.Reviewed Then Throw New InvalidDataException("Mõlemad read peavad olema kinnitatavad.")
        ' Lahtrist läbi liikumine (EditOnEnter: klõps või Tab, tabeli sündmused CellBeginEdit/CellEndEdit) ilma sisestuseta ei ole sisestus: ka
        ' mitte-ümmarguse laiusega rida (×5 → 83,333… mm, lahtris ümardatud) jääb kinnitatuks ning laius, olek ja „Mõõtkava käsitsi“ ei muutu.
        If Math.Round(scale6.RealWidth, 3) = scale6.RealWidth Then Throw New InvalidDataException("Testi eeldus: 1:6 rea tegelik laius pärast ×5 peab olema mitte-ümmargune, sai " & scale6.RealWidthText)
        For i = 0 To rows.Count - 1
            Dim cutRow = rows(i)
            Dim before = (cutRow.RealWidth, cutRow.Reviewed, cutRow.ScaleEdited, cutRow.Level, cutRow.Status)
            Dim ended = cutPanel.PassThroughEditCells(i)
            Dim after = (cutRow.RealWidth, cutRow.Reviewed, cutRow.ScaleEdited, cutRow.Level, cutRow.Status)
            If ended <> 2 OrElse Not after.Equals(before) Then Throw New InvalidDataException($"Lahtrist läbi liikumine ilma sisestuseta ei tohi rida muuta: rida {i + 1}, lõppenud muutmisi {ended}/2, enne {before}, pärast {after}")
        Next
        ' Päise klõps ei sordi tabelit: tabeli rida i on rows(i).
        Dim sortable = cutPanel.SortableColumns()
        If sortable.Count > 0 Then Throw New InvalidDataException("Lõikedetaili tabelit ei tohi päisest sortida (linnuke ja mõõtkava läheksid teise faili külge); sorditavad veerud: " & String.Join(", ", sortable))
        Await cutPanel.ExportAsync()
        Dim written = Directory.GetFiles(destination.Text, "*.dxf")
        If written.Length <> 2 OrElse written.Any(Function(path) Not File.Exists(DxfSorter.PartSidecar.PathFor(path))) Then Throw New InvalidDataException("Salvestus peab looma 2 lõikedetaili koos andmefailidega, sai " & written.Length.ToString())
        cleanMode.Checked = True
        Await modeSwitch
        If Not grid.Visible OrElse cutPanel.Visible Then Throw New InvalidDataException("Tagasi 'Puhas joonis' režiimi: puhastaja tabel peab olema nähtav.")
        Dim cleanNames = grid.Rows.Cast(Of DataGridViewRow)().Select(Function(row) TryCast(row.Cells("Fail").Value, String)).ToList()
        If cleanNames.Count <> 2 OrElse Not cleanNames.Contains("scale6.dxf") OrElse Not cleanNames.Contains("three-views.dwg") Then Throw New InvalidDataException("Tagasi 'Puhas joonis' režiimi: puhastaja peab analüüsima režiimis 'Lõikedetail' valitud 2 faili, tabelis on: " & String.Join(", ", cleanNames))
    End Function
End Class
