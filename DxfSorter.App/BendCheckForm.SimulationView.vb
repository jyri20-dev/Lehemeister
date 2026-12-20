Imports System.Diagnostics
Imports System.Drawing
Imports System.Drawing.Imaging
Imports System.IO
Imports System.Windows.Forms
Imports DxfSorter.Bending
Imports DxfSorter.StepImport

Partial Friend Class BendCheckForm
    Private ReadOnly simScenePicker As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = 128, .AccessibleName = "Simulatsiooni vaade"}
    Private simStockKey As (Machine As String, Punch As String, Die As String, Span As Double)
    Private simUpper As ToolSpan
    Private simLower As ToolSpan
    ' Painde järjekorra riba vaatenuppude all (1.13.31); klõps sammul viib simulatsiooni sellele sammule.
    Private ReadOnly simOrderStrip As New BendOrderStrip With {.Visible = False}
    ' Kõigi sammude ühine ümbris: pilt ei hüppa ega muuda suurust esitamise ajal. Arvutatakse plaani või vaate muutumisel.
    Private simFitModel As PressSceneModel
    Private simFitPlan As SimulationResult
    Private simFitOverview As Boolean

    Private Shared Function OperatorNote(notes As IEnumerable(Of String)) As String
        Return If(notes.FirstOrDefault(Function(note) note.Contains("Küsi operaatorilt üle", StringComparison.Ordinal)),
            notes.FirstOrDefault(Function(note) note.Contains("pikkus valitud pingil", StringComparison.Ordinal) OrElse
                note.Contains("üksikpikkused", StringComparison.Ordinal) OrElse note.Contains("Loendi andmed", StringComparison.Ordinal)))
    End Function

    ' Painde pikkus simulatsioonis: karbil ristuva külje järgi, STEP-profiilil painde tööpikkus, muidu detaili laius.
    Private Function SimSpanFor(bend As Integer) As Double
        Dim span = CDbl(partWidthBox.Value)
        If inputMode = "tray" AndAlso trayResults.Length = 2 Then
            Dim isFirst = bend \ 2 = 0
            span = TraySpan(If(isFirst, trayResults(1), trayResults(0)), If(trayPattern, pairedOriginal), isFirst, bend Mod 2)
        ElseIf stepShop IsNot Nothing AndAlso bend >= 0 AndAlso bend < profileBendReferences.Count Then
            Dim stepBend = stepShop.Bends.FirstOrDefault(Function(item) item.Index = profileBendReferences(bend).BendIndex)
            If stepBend IsNot Nothing Then span = stepBend.WorkingSpan
        End If
        Return span
    End Function

    Private Sub ShowPressFrame(frame As SimulationFrame, message As String, bend As Integer)
        Dim setup = CurrentSetupFromInputs()
        Dim span = SimSpanFor(bend)
        Dim key = (setup.Machine, setup.Punch.Name, setup.Die.Name, span)
        If Not key.Equals(simStockKey) Then
            simStockKey = key
            simUpper = toolInventory?.Assess(setup.Machine, "tempel", setup.Punch.Name, span)
            simLower = toolInventory?.Assess(setup.Machine, "matriits", setup.Die.Name, span)
        End If
        Dim machineLength = BendRules.Active.EffectiveLengthLimit(setup.Machine).GetValueOrDefault(span)
        simCanvas.SetFit(SimFitFor(machineLength))
        simCanvas.Display(frame, message, span, machineLength, simUpper, simLower,
                          setup.Punch.Name, setup.Die.Name)
    End Sub

    ' Ühine ümbris plaani kõigist sammudest (algus tõstetud templiga ja lõppnurk) ning takistatud paindest. Karbil ja vea korral Nothing:
    ' siis mahutatakse iga kaader eraldi nagu enne.
    Private Function SimFitFor(machineLength As Double) As PressSceneModel
        If inputMode = "tray" OrElse simPlan Is Nothing OrElse simTools Is Nothing OrElse current Is Nothing OrElse simPlan.Steps.Count = 0 Then Return Nothing
        Dim overview = simScenePicker.SelectedIndex = 1
        If simFitPlan Is simPlan AndAlso simFitOverview = overview Then Return simFitModel
        simFitPlan = simPlan
        simFitOverview = overview
        simFitModel = Nothing
        Try
            Dim models As New List(Of PressSceneModel)
            For stepIndex = 0 To simPlan.Steps.Count - 1
                Dim span = SimSpanFor(simPlan.Steps(stepIndex).BendIndex)
                Dim start = BendSimulation.Frame(current, simTools, simPlan, stepIndex, 0)
                models.Add(PressScene3D.Build(BendSequence.RaisedFrame(start, BendSequence.PunchOpenHeight(start)), span, machineLength, simUpper, simLower, overview))
                models.Add(PressScene3D.Build(BendSimulation.Frame(current, simTools, simPlan, stepIndex, 1), span, machineLength, simUpper, simLower, overview))
            Next
            If simPlan.Failures.Count > 0 Then
                Dim failure = simPlan.Failures(0)
                models.Add(PressScene3D.Build(BendSimulation.FrameAtFailure(current, simTools, simPlan, failure, 1), SimSpanFor(failure.BendIndex), machineLength, simUpper, simLower, overview))
            End If
            simFitModel = PressScene3D.SceneEnvelope(models)
        Catch ex As Exception When TypeOf ex Is ArgumentException OrElse TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is IndexOutOfRangeException
            simFitModel = Nothing
        End Try
        Return simFitModel
    End Function

    ' Riba sisu ja esiletõst praeguse oleku järgi: profiili plaan, karbi plaan või pinnalaotuse joonise 3D-järjekord.
    Private Sub RefreshOrderStrip()
        Dim items As List(Of BendSequenceItem) = Nothing
        Dim shownStep = -1
        Try
            If currentView = "sim" Then
                If IsDrawingSimMode() Then
                    If drawingSimSteps IsNot Nothing AndAlso drawingSimOrder IsNot Nothing Then
                        items = BendSequence.ItemsForOrder(drawingSimOrder, lastFlatMarks.Select(Function(mark) mark.Up).ToList(),
                                                           lastFlatMarks.Select(Function(mark) mark.Angle).ToList())
                        shownStep = drawingSimIndex
                    End If
                ElseIf simPlan IsNot Nothing AndAlso simTools IsNot Nothing Then
                    If inputMode = "tray" Then
                        items = New List(Of BendSequenceItem)
                        For Each planned In simPlan.Steps
                            items.Add(New BendSequenceItem With {.StepNumber = items.Count + 1, .BendIndex = planned.BendIndex, .Title = BendSimulation.TrayBendName(planned.BendIndex),
                                .Up = True, .Angle = planned.Angle, .FlipBefore = planned.FlipNeeded, .TurnBefore = planned.TurnNeeded, .GaugeDistance = planned.GaugeDistance})
                        Next
                        If Not simPlan.Feasible AndAlso simPlan.Failures.Count > 0 Then
                            Dim failure = simPlan.Failures(0)
                            items.Add(New BendSequenceItem With {.StepNumber = items.Count + 1, .BendIndex = failure.BendIndex, .Title = BendSimulation.TrayBendName(failure.BendIndex),
                                .Up = True, .Angle = failure.Angle, .Blocked = True, .Reason = If(failure.Text, "")})
                        End If
                    ElseIf current IsNot Nothing Then
                        items = BendSequence.ItemsForPlan(current, simPlan)
                    End If
                    If items IsNot Nothing Then shownStep = Math.Min(Math.Max(simIndex, 0), items.Count - 1)
                End If
            End If
        Catch ex As Exception When TypeOf ex Is ArgumentException OrElse TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is IndexOutOfRangeException OrElse TypeOf ex Is NullReferenceException
            items = Nothing
        End Try
        simOrderStrip.SetSequence(items, shownStep)
        Dim wanted = items IsNot Nothing AndAlso items.Count > 0
        If simOrderStrip.Visible <> wanted Then simOrderStrip.Visible = wanted
    End Sub

    ' Klõps ribal: näita seda sammu lõppnurgas (takistatud painde korral takistuse kohta).
    Private Sub JumpToSimStep(stepIndex As Integer)
        simTimer.Stop()
        simPlayButton.Text = "▶ Esita"
        If currentView <> "sim" Then Return
        If IsDrawingSimMode() Then
            If drawingSimSteps Is Nothing Then Return
            drawingSimIndex = Math.Min(Math.Max(stepIndex, 0), drawingSimSteps.Count - 1)
            drawingSimFraction = 1
            DrawDrawingSim()
            Return
        End If
        If simPlan Is Nothing Then Return
        simIndex = Math.Max(stepIndex, 0)
        simFraction = 1
        DrawSimulation()
    End Sub

    Private Sub OpenToolInventory()
        Try
            Dim inventoryFile = Path.Combine(userFolder, ToolInventory.FileName)
            toolInventory.WriteTemplate(inventoryFile)
            Process.Start(New ProcessStartInfo("notepad.exe") With {.Arguments = """" & inventoryFile & """", .UseShellExecute = True})
        Catch ex As Exception
            Diagnostics.ShowError(Me, "Tööriistade pikkuste tabel", ex)
        End Try
    End Sub

    Private Sub ReloadToolInventory()
        toolInventory = ToolInventory.LoadDefault(userFolder)
        simStockKey = Nothing
        If toolInventory.InvalidRows.Count > 0 Then
            MessageBox.Show(Me, String.Join(Environment.NewLine, toolInventory.InvalidRows.Take(8)), "Tööriistade pikkuste tabel", MessageBoxButtons.OK, MessageBoxIcon.Warning)
        End If
        RecalculateNow()
    End Sub

    Friend Sub SavePressSceneChecks(folder As String)
        dirty = False
        CloseStep()
        SetInputMode("manual")
        machineBox.SelectedItem = PressBrakeMachine.Xpert320Name
        materialBox.SelectedItem = bystronic.Material("AW5754")
        thicknessBox.Text = "3"
        Dim die = dieBox.Items.OfType(Of DieChoice)().First(Function(optionItem) optionItem.Tool.Name.Trim() = "V32-30")
        dieBox.SelectedItem = die
        punchBox.SelectedItem = punchBox.Items.OfType(Of PunchChoice)().First(Function(optionItem) optionItem.Tool.Name.Trim() = "P12SR-110-R10")
        SetRows({48.0, 90.0, 89.0})
        partWidthBox.Value = 470D
        RecalculateNow()
        ShowView("sim")
        Application.DoEvents()
        RenderPressSceneFile(folder, "simulatsioon-tooala.png")
        simScenePicker.SelectedIndex = 1
        RenderPressSceneFile(folder, "simulatsioon-pink.png")
        partWidthBox.Value = 1160D
        RecalculateNow()
        If lastStatus.State <> BendCheckState.Blocked OrElse Not lastStatus.Detail.Contains("1030") Then
            Throw New InvalidOperationException("Tööriista puuduv töökate ei blokeerinud painet simulatsioonis.")
        End If
        simScenePicker.SelectedIndex = 0
        RenderPressSceneFile(folder, "simulatsioon-pikkuse-hoiatus.png")
    End Sub

    Private Sub RenderPressSceneFile(folder As String, name As String)
        Application.DoEvents()
        Using screenshot As New Bitmap(simCanvas.Width, simCanvas.Height)
            simCanvas.DrawToBitmap(screenshot, New Rectangle(Point.Empty, screenshot.Size))
            screenshot.Save(Path.Combine(folder, name), ImageFormat.Png)
        End Using
    End Sub
End Class
