Imports System.IO
Imports System.Windows.Forms

Partial Friend Class BendCheckForm
    Private ReadOnly clearDetailButton As New Button With {.Text = "Puhasta", .AutoSize = True, .AccessibleName = "Puhasta praegune detail", .Tag = "danger"}
    Private lastExportFolder As String = ""

    Friend ReadOnly Property HasUnsavedDetail As Boolean
        Get
            Return dirty OrElse (inputMode = "sketch" AndAlso sketchCanvas.PointCount > 0)
        End Get
    End Property

    Private Function ExportDialogFolder() As String
        If Directory.Exists(lastExportFolder) Then Return lastExportFolder
        Return If(Directory.Exists(lastFolder), lastFolder, "")
    End Function

    Private Sub RememberExportFolder(folder As String)
        If String.Equals(lastExportFolder, folder, StringComparison.OrdinalIgnoreCase) Then Return
        lastExportFolder = folder
        SaveWindowSettings()
    End Sub

    Private Function AskDxfTarget(suggestedName As String) As String
        Using dialog As New SaveFileDialog With {.Title = UiMessage.DialogTitle("Salvesta nimega"), .Filter = UiMessage.DialogFilter("DXF-joonis (*.dxf)|*.dxf"),
                .DefaultExt = "dxf", .AddExtension = True, .OverwritePrompt = Not OutputNaming.KeepOriginalName, .FileName = suggestedName}
            dialog.InitialDirectory = ExportDialogFolder()
            If dialog.ShowDialog(Me) <> DialogResult.OK Then Return Nothing
            Dim target = dialog.FileName
            If Not Path.GetExtension(target).Equals(".dxf", StringComparison.OrdinalIgnoreCase) Then
                UiMessage.Show(Me, "Kasuta faililaiendit .dxf.", "Salvesta nimega", MessageBoxButtons.OK, MessageBoxIcon.Information)
                Return Nothing
            End If
            ' 1.13.42: originaalnime korral võib sama nimega fail olla algne joonis: küsitakse alati, vaikimisi "Ei".
            If OutputNaming.KeepOriginalName AndAlso File.Exists(target) Then
                If UiMessage.Show(Me, "Kaustas on juba fail " & Path.GetFileName(target) & " (võib olla algne joonis)." & Environment.NewLine &
                                   "Valitud on päises 'Originaalnimi', seega kirjutataks see üle. Kas kirjutada üle?", "Salvesta nimega",
                                   MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) <> DialogResult.Yes Then Return Nothing
                Return target
            End If
            Return target
        End Using
    End Function

    ' 1.13.85: pingi fail salvestatakse eraldi, ilma lõike-DXF-ita.
    Private Function AskPressTarget(suggestedName As String) As String
        Using dialog As New SaveFileDialog With {.Title = UiMessage.DialogTitle("Salvesta pingi programm"), .Filter = UiMessage.DialogFilter("Pingi programm (*.bpx)|*.bpx"),
                .DefaultExt = "bpx", .AddExtension = True, .OverwritePrompt = True, .FileName = suggestedName}
            dialog.InitialDirectory = ExportDialogFolder()
            If dialog.ShowDialog(Me) <> DialogResult.OK Then Return Nothing
            If Not Path.GetExtension(dialog.FileName).Equals(".bpx", StringComparison.OrdinalIgnoreCase) Then
                UiMessage.Show(Me, "Kasuta faililaiendit .bpx.", "Salvesta pingi programm", MessageBoxButtons.OK, MessageBoxIcon.Information)
                Return Nothing
            End If
            Return dialog.FileName
        End Using
    End Function

    ' Eksportijad kontrollivad faili enne avaldamist. Ajutine kaust on sihtfailiga samal kettal.
    Private Shared Sub SaveDxfTo(target As String, export As Func(Of String, String))
        Dim staging = CreateExportStaging(target)
        Try
            File.Move(export(staging.FullName), target, True)
        Finally
            staging.Delete(True)
        End Try
    End Sub

    Private Shared Function CreateExportStaging(target As String) As DirectoryInfo
        Return Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(target), ".lehemeister-" & Guid.NewGuid().ToString("N")))
    End Function

    Private Sub ShowSavedDxf(target As String)
        RememberExportFolder(Path.GetDirectoryName(target))
        lastExport = target
        dirty = False
        exportInfo.Text = "Salvestatud · " & Path.GetFileName(target)
        exportInfo.ForeColor = AppTheme.SuccessText
        openFolderButton.Visible = True
        ' 1.13.76: nähtav teade (pingi fail ja STEP näitavad oma teksti ise).
        If Not target.EndsWith(".bpx", StringComparison.OrdinalIgnoreCase) AndAlso Not target.EndsWith(".step", StringComparison.OrdinalIgnoreCase) AndAlso Not target.EndsWith(".stp", StringComparison.OrdinalIgnoreCase) Then
            UiToast.NotifyFolder(Me, "Salvestatud: " & Path.GetFileName(target), Path.GetDirectoryName(target))
        End If
    End Sub

    Private Sub ClearDetail()
        If Not ConfirmDiscard("Kas puhastan praeguse detaili?", includeSketch:=True) Then Return
        ResetDetail()
    End Sub

    ' Tühi detail ilma küsimuseta (Puhasta ja jagatud painutus ilma joonisega).
    Private Sub ResetDetail()
        openedProgram = ""
        ForgetOrder()
        openedFiles = Array.Empty(Of String)()
        flatCanvas.ClearDrawingMarks()
        shareContext = Nothing
        UpdateShareButton()
        CloseStep()
        SetInputMode("manual")
        ClearPairedTray()
        loadedBlank = Nothing
        lastFlatBlank = Nothing
        lastFlatMarks = Nothing
        pendingStepCorners = Nothing
        sheetCache = Nothing
        bentPreview = Nothing
        drawingSimSteps = Nothing
        drawingRebuildPending = False
        stepName = ""
        stepLabel.Text = ""
        totalBox.Clear()
        partWidthBox.Value = DefaultBendLength
        sketchCanvas.Clear()
        nameBox.Text = "painutus"
        lastExport = Nothing
        exportInfo.Text = ""
        openFolderButton.Visible = False
        SetRows(Array.Empty(Of Double)())
        ShowView("3d", view3dButton)
        RecalculateNow()
        dirty = False
    End Sub

    Private Sub CheckSaveAndClear(problems As List(Of String))
        Dim folder = Directory.CreateTempSubdirectory("lehemeister-save-")
        Dim savedImport = lastFolder, savedExport = lastExportFolder
        Try
            SetInputMode("manual")
            SetRows(New Double() {48, 90, 70})
            RecalculateNow()
            Dim target = Path.Combine(folder.FullName, "Minu valitud nimi.dxf")
            File.WriteAllText(target, "eelmine fail")
            SaveDxfTo(target, Function(staging) DxfSorter.Bending.FlatPatternExport.Export(current, CDbl(partWidthBox.Value), staging, "vaikimisi", currentSetup.Thickness))
            If netDxf.DxfDocument.Load(target) Is Nothing OrElse Directory.GetFiles(folder.FullName).Length <> 1 Then
                problems.Add("Salvesta nimega: valitud nimega faili ei saadud avada.")
            End If
            ShowSavedDxf(target)
            lastFolder = Directory.CreateDirectory(Path.Combine(folder.FullName, "sisendid")).FullName
            clearDetailButton.PerformClick()
            If flangeGrid.Rows.Count > 0 OrElse exportButton.Enabled OrElse current IsNot Nothing OrElse lastExport IsNot Nothing OrElse sketchCanvas.PointCount > 0 Then
                problems.Add("Puhasta: eelmise detaili andmed või eksport jäid aktiivseks.")
            End If
            SetRows(New Double() {55, 90, 90})
            RecalculateNow()
            If Not exportButton.Enabled OrElse current Is Nothing Then problems.Add("Pärast puhastamist ei saanud uut detaili arvutada.")
            If Not String.Equals(ExportDialogFolder(), folder.FullName, StringComparison.OrdinalIgnoreCase) Then
                problems.Add("Joonise avamise kaust vahetas salvestuskausta.")
            End If
            Dim changed = Directory.CreateDirectory(Path.Combine(folder.FullName, "uus siht")).FullName
            ShowSavedDxf(Path.Combine(changed, "teine.dxf"))
            If Not String.Equals(ExportDialogFolder(), changed, StringComparison.OrdinalIgnoreCase) Then
                problems.Add("Uus salvestuskaust ei jäänud meelde.")
            End If
        Finally
            lastFolder = savedImport
            lastExportFolder = savedExport
            folder.Delete(True)
        End Try
    End Sub
End Class
