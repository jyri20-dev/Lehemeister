Imports System.IO
Imports System.Windows.Forms
Imports DxfSorter.Bending
Imports DxfSorter.StepImport

' „DXF + Pink“: lõike-DXF ja pingi programm (.bpx) samast arvutusest samasse kausta.
' Xpert 320: lahtilaotus pindadeks (BpxExport.Write). Xpert 150: profiili lõik (BpxExport.WriteProfile), pink arvutab laotuse oma tabelist.
' Materjal, tööriistad ja pink lähevad faili pingi nimedega (BpxExport.SettingsFor), et pink neid käsitsi ei küsiks.
Partial Friend Class BendCheckForm
    Private ReadOnly pressButton As New Button With {.Text = "DXF + Pink…", .AutoSize = True, .Enabled = False}

    Private Sub UpdatePressExport()
        pressButton.Enabled = exportButton.Enabled AndAlso lastStatus IsNot Nothing AndAlso
            (lastStatus.State = BendCheckState.Passed OrElse lastStatus.State = BendCheckState.Incomplete)
    End Sub

    Private Sub ExportWithPress(sender As Object, e As EventArgs)
        If Not flangeGrid.EndEdit() Then Return
        RecalculateNow()
        If Not pressButton.Enabled Then Return
        If currentSetup Is Nothing OrElse currentSetup.Die Is Nothing OrElse currentSetup.Punch Is Nothing OrElse currentSetup.Material Is Nothing Then
            UiMessage.Show(Me, "Vali enne materjal, matriits ja tempel.", "DXF + Pink", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Dim machine = SelectedMachine()
        If PressBrakeMachine.IsRobot(machine) Then
            UiMessage.Show(Me, "Robotpainutuse programmi (haaramised, ümberhaaramine, alused) teeb TecZone Bend. Salvesta lahtilaotuse DXF ja ava see TecZone'is.",
                            "DXF + Pink", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        If BpxExport.ProgramMachine(machine) Is Nothing Then
            UiMessage.Show(Me, "Pingi programmi teeb Lehemeister Xpert 320 ja Xpert 150 jaoks. Vali pink.", "DXF + Pink", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Dim small = machine = PressBrakeMachine.Xpert150Name
        If inputMode = "tray" OrElse pdfLayout IsNot Nothing OrElse loadedBlank IsNot Nothing AndAlso stepShop Is Nothing Then
            UiMessage.Show(Me, "Selle sisendi (karp, PDF-laotus, jooniselt loetud kontuur) pingi programmi veel ei tehta. Kasuta STEP-i, DWG/DXF joonist painde märgetega või mõõte.",
                            "DXF + Pink", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        If openedProgram <> "" AndAlso inputMode = "manual" AndAlso current IsNot Nothing Then
            Try
                SaveChangedProgram(machine)
            Catch ex As Exception
                Diagnostics.ShowError(Me, "Pingi programmi salvestamine", ex, openedProgram)
            End Try
            Return
        End If
        Dim pattern As FlatPattern
        Dim bends As List(Of BpxBend)
        ' STEP-i tegelik kontuur (avad, aknad, väljalõiked) alati, kui see on olemas — ka siis, kui STEP tunti ära profiilina.
        ' Mõõtudest ristkülik ainult käsitsi sisestatud mõõtudel (kontuuri pole).
        Dim fromStep = stepShop IsNot Nothing AndAlso stepShop.Pattern IsNot Nothing AndAlso stepShop.Pattern.Contours.Count > 0
        If fromStep Then
            If stepShop.CornersMissing Then
                UiMessage.Show(Me, "Kandiku nurgasälke ei saanud lahtilaotuses taastada: seda lahtilaotust ei salvestata.", "DXF + Pink", MessageBoxButtons.OK, MessageBoxIcon.Warning)
                Return
            End If
            pattern = stepShop.Pattern
            bends = stepShop.Bends.Select(Function(b) New BpxBend With {.BendIndex = b.Index, .Angle = b.Angle, .Up = b.Up, .Deduction = b.Deduction, .Tons = b.RequiredTons}).ToList()
        ElseIf current IsNot Nothing Then
            Dim profile = BpxExport.ProfilePattern(current, CDbl(partWidthBox.Value))
            pattern = profile.Pattern
            bends = profile.Bends
        Else
            Return
        End If
        ' Xpert 150 programm on profiili lõik: vaja on profiili (mõõdud või profiiliks tuvastatud STEP).
        ' Mõõtudest profiil, muidu lahtilaotusest (paralleelsed painded üle detaili, nt STEP-ist või joonisest).
        Dim sides As Double() = Nothing, signedAngles As Double() = Nothing
        Dim length As Double
        Dim profileNote = ""
        If small Then
            If current IsNot Nothing AndAlso (Not fromStep OrElse stepIsProfile) Then
                Dim profile = BpxExport.ProfileFrom(current)
                sides = profile.Sides : signedAngles = profile.Angles
                length = If(fromStep, stepShop.Bends.Select(Function(b) b.Length).DefaultIfEmpty(0).Max(), CDbl(partWidthBox.Value))
            Else
                Dim fromPattern = BpxExport.ProfileFromPattern(pattern, bends)
                If Not fromPattern.HasValue Then
                    UiMessage.Show(Me, "Xpert 150 programm tehakse profiilist: selle detaili painded ei ole paralleelsed üle detaili." & Environment.NewLine &
                                    "Selle detaili jaoks vali pingiks Xpert 320.", "DXF + Pink", MessageBoxButtons.OK, MessageBoxIcon.Information)
                    Return
                End If
                sides = fromPattern.Value.Sides : signedAngles = fromPattern.Value.Angles : length = fromPattern.Value.Length
                profileNote = fromPattern.Value.Note
            End If
        End If
        Try
            ' 1.13.32: tööriistade kontuurid kaasa, et templi asenduse märkus võrdleks raadiust ja kõrgust.
            If toolContours Is Nothing Then toolContours = BendTools.LoadDefault(userFolder)
            Dim settings = BpxExport.SettingsFor(machine, currentSetup, "", toolContours)
            If profileNote <> "" Then settings.Notes.Add(profileNote)
            ' 1.13.32: Xpert 150 arvutab laotuse oma tabelist; kui lõige on tehtud muu mahaarvamisega, öeldakse vahe millimeetrites.
            ' Ainult mõõtudest või profiiliks tuvastatud STEP-ist tehtud profiilil, kus tabeliväärtus on arvutuses olemas.
            If small AndAlso current IsNot Nothing AndAlso (Not fromStep OrElse stepIsProfile) Then settings.Notes.AddRange(BpxExport.ProfileDeductionNotes(current))
            ' Kontroll enne kausta valikut: vigane lahtilaotus ei jäta poolikut paari.
            If Not small Then BpxExport.Split(pattern, bends)
            Dim baseName = If(String.IsNullOrWhiteSpace(nameBox.Text), If(stepName = "", "painutus", stepName), nameBox.Text)
            Dim suggested = If(fromStep, StepFlatExport.FileNameFor(baseName, pattern),
                               FlatPatternExport.FileNameFor(baseName, currentSetup.Thickness, current.FlatLength))
            Dim dxf = AskDxfTarget(suggested, withPress:=True)
            If dxf Is Nothing Then Return
            Dim program = Path.ChangeExtension(dxf, ".bpx")
            settings.Name = Path.GetFileNameWithoutExtension(dxf)
            ' 1.13.80: materjali ja tööriistade nimed pingi loendi järgi; pink ei impordi faili, kui nimi erineb kasvõi tühiku võrra.
            Using names As New PressNamesForm(machine, currentSetup.Material.Name, currentSetup.Punch.Name, currentSetup.Die.Name, settings)
                If names.ShowDialog(Me) <> DialogResult.OK Then Return
            End Using
            Using operation = Diagnostics.BeginOperation("Painde kontroll: DXF + Pink", "Fail=" & dxf & ", pink=" & machine)
                Dim summary As String
                Dim staging = CreateExportStaging(dxf)
                Try
                    Dim stagedDxf = If(fromStep, StepFlatExport.Export(pattern, staging.FullName, baseName, markingsBox.Checked),
                        FlatPatternExport.Export(current, CDbl(partWidthBox.Value), staging.FullName, baseName, currentSetup.Thickness, markingsBox.Checked))
                    Dim stagedProgram = Path.ChangeExtension(stagedDxf, ".bpx")
                    If small Then
                        BpxExport.WriteProfile(stagedProgram, sides, signedAngles, length, settings)
                        summary = "Profiil=" & String.Join(" | ", sides.Select(Function(x) Fmt(x))) & "; nurgad " & String.Join(" | ", signedAngles.Select(Function(a) Fmt(a))) & "; pikkus " & Fmt(length)
                    Else
                        Dim part = BpxExport.Write(stagedProgram, pattern, bends, settings)
                        summary = "Pinnad=" & part.Surfaces.Count.ToString() & "; painded " &
                            String.Join(" | ", part.Lines.Select(Function(l) Fmt(180 - l.Bend.Angle) & "° " & If(l.Bend.Up, "üles", "alla") & " L" & Fmt(l.Bend.Deduction)))
                    End If
                    CommitExportPair(stagedDxf, stagedProgram, dxf)
                Finally
                    staging.Delete(True)
                End Try
                operation.Complete(String.Join(Environment.NewLine, New String() {
                    "DXF=" & dxf, "Programm=" & program, "Pink=" & settings.Machine, "Materjal=" & settings.Material & " (" & currentSetup.Material.Name & ")", "Paksus=" & Fmt(settings.Thickness),
                    "Tööriistad=" & settings.UpperTool & " / " & settings.LowerTool, summary, "Hoiatused=" & String.Join(" | ", settings.Notes)}))
                ShowSavedDxf(dxf, program)
                Dim notes = If(settings.Notes.Count = 0, "", Environment.NewLine & Environment.NewLine & String.Join(Environment.NewLine, settings.Notes))
                ' 1.13.76: hoiatusteta tulemus teatena; hoiatustega jääb aken, et neid ei jäetaks lugemata.
                If settings.Notes.Count = 0 Then
                    UiToast.NotifyFolder(Me, "Salvestatud: " & Path.GetFileName(dxf) & " + " & Path.GetFileName(program) & Environment.NewLine &
                        machine & ": " & settings.Material & ", " & settings.UpperTool.Trim() & " / " & settings.LowerTool.Trim() & "." & Environment.NewLine &
                        "Pingis lase arvutada järjestus, tööriistade paigutus ja tagatoed, vaata simulatsioon läbi. Esimene detail proovimaterjalist ja mõõda üle.",
                        Path.GetDirectoryName(dxf))
                Else
                UiMessage.Show(Me, "Salvestatud:" & Environment.NewLine & Path.GetFileName(dxf) & Environment.NewLine & Path.GetFileName(program) & Environment.NewLine & Environment.NewLine &
                    machine & ": " & settings.Material & ", " & settings.UpperTool.Trim() & " / " & settings.LowerTool.Trim() & "." & Environment.NewLine &
                    "Pingis lase arvutada järjestus, tööriistade paigutus ja tagatoed, vaata simulatsioon läbi. Esimene detail proovimaterjalist ja mõõda üle." & notes,
                    "DXF + Pink", MessageBoxButtons.OK, If(settings.Notes.Count = 0, MessageBoxIcon.Information, MessageBoxIcon.Warning))
                End If
            End Using
        Catch ex As Exception
            Diagnostics.ShowError(Me, "DXF + Pink", ex, lastFolder)
        End Try
    End Sub
End Class
