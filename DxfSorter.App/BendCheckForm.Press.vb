Imports System.IO
Imports System.Windows.Forms
Imports DxfSorter.Bending
Imports DxfSorter.StepImport

' „Salvesta pingi fail“: ainult pingi programm (.bpx). Kuni 1.13.84 „DXF + Pink“; 1.13.85 (kasutaja 22.12.2026): ilma DXF-ita, lõike-DXF tuleb nupust „Salvesta DXF“.
' Xpert 320: lahtilaotus pindadeks (BpxExport.Write). Xpert 150: profiili lõik (BpxExport.WriteProfile), pink arvutab laotuse oma tabelist.
' Materjal, tööriistad ja pink lähevad faili pingi nimedega (BpxExport.SettingsFor), et pink neid käsitsi ei küsiks.
Partial Friend Class BendCheckForm
    Private ReadOnly pressButton As New Button With {.Text = "BPX", .AutoSize = True, .Enabled = False, .Tag = "primary", .AccessibleName = "Salvesta pingi programm (BPX)"}

    Private Sub UpdatePressExport()
        pressButton.Enabled = exportButton.Enabled AndAlso lastStatus IsNot Nothing AndAlso
            (lastStatus.State = BendCheckState.Passed OrElse lastStatus.State = BendCheckState.Incomplete)
    End Sub

    Private Sub ExportWithPress(sender As Object, e As EventArgs)
        If Not flangeGrid.EndEdit() Then Return
        RecalculateNow()
        If Not pressButton.Enabled Then Return
        If currentSetup Is Nothing OrElse currentSetup.Die Is Nothing OrElse currentSetup.Punch Is Nothing OrElse currentSetup.Material Is Nothing Then
            UiMessage.Show(Me, "Vali enne materjal, matriits ja tempel.", "Pingi fail", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Dim machine = SelectedMachine()
        If PressBrakeMachine.IsRobot(machine) Then
            UiMessage.Show(Me, "Robotpainutuse programmi (haaramised, ümberhaaramine, alused) teeb TecZone Bend. Salvesta lahtilaotuse DXF ja ava see TecZone'is.",
                            "Pingi fail", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        If BpxExport.ProgramMachine(machine) Is Nothing Then
            UiMessage.Show(Me, "Pingi programmi teeb Lehemeister Xpert 320 ja Xpert 150 jaoks. Vali pink.", "Pingi fail", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Dim small = machine = PressBrakeMachine.Xpert150Name
        If inputMode = "tray" OrElse pdfLayout IsNot Nothing OrElse loadedBlank IsNot Nothing AndAlso stepShop Is Nothing Then
            UiMessage.Show(Me, "Selle sisendi (karp, PDF-laotus, jooniselt loetud kontuur) pingi programmi veel ei tehta. Kasuta STEP-i, DWG/DXF joonist painde märgetega või mõõte.",
                            "Pingi fail", MessageBoxButtons.OK, MessageBoxIcon.Information)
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
                UiMessage.Show(Me, "Kandiku nurgasälke ei saanud lahtilaotuses taastada: seda lahtilaotust ei salvestata.", "Pingi fail", MessageBoxButtons.OK, MessageBoxIcon.Warning)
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
        Dim profileIndices As Integer() = Nothing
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
                                    "Selle detaili jaoks vali pingiks Xpert 320.", "Pingi fail", MessageBoxButtons.OK, MessageBoxIcon.Information)
                    Return
                End If
                sides = fromPattern.Value.Sides : signedAngles = fromPattern.Value.Angles : length = fromPattern.Value.Length
                profileIndices = fromPattern.Value.Indices
                profileNote = fromPattern.Value.Note
            End If
        End If
        Try
            ' 1.13.32: tööriistade kontuurid kaasa, et templi asenduse märkus võrdleks raadiust ja kõrgust.
            If toolContours Is Nothing Then toolContours = BendTools.LoadDefault(userFolder)
            Dim settings = BpxExport.SettingsFor(machine, currentSetup, "", toolContours)
            If profileNote <> "" Then settings.Notes.Add(profileNote)
            ' 1.17.0: kasutaja määratud painete järjekord läheb pingi programmi; ilma selleta jääb järjekord nagu enne.
            ' Xpert 150 profiilil on järjekord profiili painete kohtadena, lahtilaotusel lahtilaotuse paindenumbritena.
            Dim ownOrder As IList(Of Integer) = Nothing
            If Not small Then
                ownOrder = PressBendOrder(fromStep)
            ElseIf profileIndices Is Nothing Then
                ownOrder = If(current Is Nothing, Nothing, ActiveOrder(current.BendCount))
            Else
                Dim wanted = PressBendOrder(fromStep)
                Dim places = wanted?.Select(Function(b) Array.IndexOf(profileIndices, b)).ToList()
                If places IsNot Nothing AndAlso places.All(Function(p) p >= 0) Then ownOrder = places
            End If
            settings.BendOrder = ownOrder
            If ownOrder Is Nothing AndAlso HasOwnOrder() Then settings.Notes.Add("Sinu painete järjekorda ei saanud selle detaili pingi programmi kanda: programmis on tavaline järjekord.")
            ' 1.13.32: Xpert 150 arvutab laotuse oma tabelist; kui lõige on tehtud muu mahaarvamisega, öeldakse vahe millimeetrites.
            ' Ainult mõõtudest või profiiliks tuvastatud STEP-ist tehtud profiilil, kus tabeliväärtus on arvutuses olemas.
            Dim deductionNotes As New List(Of String)
            If small AndAlso current IsNot Nothing AndAlso (Not fromStep OrElse stepIsProfile) Then deductionNotes = BpxExport.ProfileDeductionNotes(current)
            settings.Notes.AddRange(deductionNotes)
            ' Kontroll enne kausta valikut: vigane lahtilaotus ei jäta poolikut paari.
            If Not small Then BpxExport.Split(pattern, bends)
            Dim baseName = If(String.IsNullOrWhiteSpace(nameBox.Text), If(stepName = "", "painutus", stepName), nameBox.Text)
            Dim suggested = If(fromStep, StepFlatExport.FileNameFor(baseName, pattern),
                               FlatPatternExport.FileNameFor(baseName, currentSetup.Thickness, current.FlatLength))
            Dim program = AskPressTarget(Path.GetFileNameWithoutExtension(suggested) & ".bpx")
            If program Is Nothing Then Return
            settings.Name = Path.GetFileNameWithoutExtension(program)
            ' 1.13.80: materjali ja tööriistade nimed pingi loendi järgi; pink ei impordi faili, kui nimi erineb kasvõi tühiku võrra.
            If Not PressNamesForm.Confirm(Me, machine, currentSetup.Material.Name, currentSetup.Punch.Name, currentSetup.Die.Name, settings) Then Return
            Using operation = Diagnostics.BeginOperation("Painde kontroll: pingi fail", "Fail=" & program & ", pink=" & machine)
                Dim summary As String
                Dim staging = CreateExportStaging(program)
                Try
                    Dim stagedProgram = Path.Combine(staging.FullName, "programm.bpx")
                    If small Then
                        BpxExport.WriteProfile(stagedProgram, sides, signedAngles, length, settings)
                        summary = "Profiil=" & String.Join(" | ", sides.Select(Function(x) Fmt(x))) & "; nurgad " & String.Join(" | ", signedAngles.Select(Function(a) Fmt(a))) & "; pikkus " & Fmt(length)
                    Else
                        Dim part = BpxExport.Write(stagedProgram, pattern, bends, settings)
                        summary = "Pinnad=" & part.Surfaces.Count.ToString() & "; painded " &
                            String.Join(" | ", part.Lines.Select(Function(l) Fmt(180 - l.Bend.Angle) & "° " & If(l.Bend.Up, "üles", "alla") & " L" & Fmt(l.Bend.Deduction)))
                    End If
                    File.Move(stagedProgram, program, True)
                    If ownOrder IsNot Nothing Then summary &= "; kasutaja järjekord " & String.Join(" → ", ownOrder.Select(Function(b) (b + 1).ToString()))
                Finally
                    staging.Delete(True)
                End Try
                operation.Complete(String.Join(Environment.NewLine, New String() {
                    "Programm=" & program, "Pink=" & settings.Machine, "Materjal=" & settings.Material & " (" & currentSetup.Material.Name & ")", "Paksus=" & Fmt(settings.Thickness),
                    "Tööriistad=" & settings.UpperTool & " / " & settings.LowerTool, summary, "Hoiatused=" & String.Join(" | ", settings.Notes)}))
                ShowSavedDxf(program)
                ' 1.13.92 (kasutaja 22.12.2026: "seda infot ei ole mul vaja, selle kontrolli teeb operaator"): pingi juhiseid ja
                ' tööriista asenduse hoiatusi enam ei näidata (need on logis). Ainult lõike-DXF-i puudutav mahaarvamise vahe jääb teatesse.
                Dim saved = "Salvestatud: " & Path.GetFileName(program) & Environment.NewLine &
                    machine & ": " & settings.Material & ", " & settings.UpperTool.Trim() & " / " & settings.LowerTool.Trim() & "."
                If deductionNotes.Count > 0 Then saved &= Environment.NewLine & String.Join(Environment.NewLine, deductionNotes)
                UiToast.NotifyFolder(Me, saved, Path.GetDirectoryName(program), If(deductionNotes.Count > 0, ToastKind.Warning, ToastKind.Success))
            End Using
        Catch ex As Exception
            Diagnostics.ShowError(Me, "Pingi fail", ex, lastFolder)
        End Try
    End Sub
End Class
