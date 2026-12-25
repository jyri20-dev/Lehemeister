Imports System.Diagnostics
Imports System.Drawing
Imports System.Drawing.Imaging
Imports System.IO
Imports System.Windows.Forms
Imports DxfSorter.Bending
Imports DxfSorter.StepImport

Partial Friend Class BendCheckForm
    Private ReadOnly simScenePicker As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = 108, .AccessibleName = "Simulatsiooni vaade"}
    Private ReadOnly simOrientationButton As New Button With {.Text = "Tööriistade suund ▾", .AutoSize = True, .Tag = "compact", .Enabled = False}
    Private ReadOnly reversedPunches As New HashSet(Of (Machine As String, Tool As String))
    Private ReadOnly reversedDies As New HashSet(Of (Machine As String, Tool As String))

    ' Menüüd ei tohi hävitada Closed-sündmuses: valiku klõps tuleb pärast seda ("Cannot access a disposed object", 1.13.98).
    Private simOrientationMenu As ContextMenuStrip

    Private Function IsReversed(setup As BendSetup, punch As Boolean) As Boolean
        Return If(punch, reversedPunches, reversedDies).Contains((setup.Machine, If(punch, setup.Punch.Name, setup.Die.Name)))
    End Function

    Private Function OrientedSimulationTools(setup As BendSetup) As BendToolSet
        Return toolContours.ToolSet(setup.Die, setup.Punch, reverseDie:=IsReversed(setup, False), reversePunch:=IsReversed(setup, True))
    End Function

    Private Sub SelectSimulationOrientation(sender As Object, args As EventArgs)
        If simTools Is Nothing Then Return
        Dim setup = CurrentSetupFromInputs()
        simOrientationMenu?.Dispose()
        Dim menu As New ContextMenuStrip
        simOrientationMenu = menu
        For Each optionItem In {(True, "Pööra tempel · " & setup.Punch.Name), (False, "Pööra matriits · " & setup.Die.Name)}
            Dim isPunch = optionItem.Item1
            Dim item As New ToolStripMenuItem(optionItem.Item2) With {.Checked = IsReversed(setup, isPunch)}
            AddHandler item.Click, Sub() ToggleSimulationTool(setup, isPunch)
            menu.Items.Add(item)
        Next
        menu.Show(simOrientationButton, New Point(0, simOrientationButton.Height))
    End Sub

    Private Sub ToggleSimulationTool(setup As BendSetup, punch As Boolean)
        Dim collection = If(punch, reversedPunches, reversedDies)
        Dim tool = (setup.Machine, If(punch, setup.Punch.Name, setup.Die.Name))
        If Not collection.Add(tool) Then collection.Remove(tool)
        simTimer.Stop()
        RecalculateNow()
        DrawSimulation()
    End Sub

    ' ---- 1.26.0 (kasutaja 24.12.2026: "vaata painutuse osas üle simulatsioon, et see alati näitaks ka pilti") ----
    ' Pingi simulatsiooni ei saa alati teha: tööriista kontuuri ei ole andmetes, pingil ei ole kokkupõrkemudelit, paindeid on liiga
    ' palju, suure raadiusega osa on jagatud sammudeks, paindeid ei ole või arvutus ei õnnestunud. Seni oli Simulatsiooni vaates siis
    ' ainult tekst (või eelmise arvutuse pilt). Nüüd näidatakse sel juhul detaili ennast samas 3D-vaates mis sakil "3D-detail" ja
    ' põhjus on pildi peal kirjas. Midagi ei arvata juurde: tööriistu ega painutamise järjekorda sellel pildil ei ole.

    ''' <summary>Kas pingi simulatsioonil on midagi joonistada (samm või takistus).</summary>
    Private Function HasPressScene() As Boolean
        If simPlan Is Nothing OrElse simTools Is Nothing Then Return False
        If inputMode <> "tray" AndAlso current Is Nothing Then Return False
        Return simPlan.Steps.Count + simPlan.Failures.Count > 0
    End Function

    ''' <summary>Simulatsiooni vaates näidatakse ainult detaili: pingi vaadet ega 3D-voltimist ei ole, aga 3D-detail on olemas.</summary>
    Private Function SimShowsPartOnly() As Boolean
        Return Not IsDrawingSimMode() AndAlso Not HasPressScene() AndAlso canvas3D.QuadCount > 0
    End Function

    Private Sub ShowPartOnlySim()
        simTimer.Stop()
        simPlayButton.Text = "▶ Esita"
        Dim noBends = inputMode <> "tray" AndAlso current IsNot Nothing AndAlso current.BendCount = 0
        Dim reason = If(noBends, "Paindeid ei ole: simuleerida ei ole midagi.", If(simNote, "").Trim())
        Dim lines As New List(Of String)
        ' Pildile joonistatud tekst tõlgitakse siin (vaade ise seda ei tõlgi).
        If reason <> "" Then lines.Add(UiText.Translate(reason))
        lines.Add(UiText.Translate(If(noBends, "Pildil on detail.", "Pildil on detail ise; pingi simulatsiooni selle kohta ei ole.")))
        canvas3D.SetOverlay(String.Join(Environment.NewLine, lines))
    End Sub

    ''' <summary>Pärast ümberarvutust: Simulatsiooni vaates peab ees olema õige pilt – pingi vaade, 3D-voltimine või detail ise.</summary>
    Private Sub SyncSimPicture()
        If currentView <> "sim" OrElse inputMode = "pdf-layout" Then Return
        Dim partOnly = SimShowsPartOnly()
        Dim wants3D = partOnly OrElse IsDrawingSimMode()
        If canvas3D.Visible <> wants3D OrElse simCanvas.Visible = wants3D Then
            ShowView("sim", viewSimButton)
        ElseIf partOnly Then
            ShowPartOnlySim()
        End If
    End Sub

    Private simStockKey As (Machine As String, Punch As String, Die As String, Span As Double)
    Private simUpper As ToolSpan
    Private simLower As ToolSpan
    ' Painde järjekorra riba vaatenuppude all (1.13.31); klõps sammul viib simulatsiooni sellele sammule.
    Private ReadOnly simOrderStrip As New BendOrderStrip With {.Visible = False}
    ' Kõigi sammude ühine ümbris: pilt ei hüppa ega muuda suurust esitamise ajal. Arvutatakse plaani või vaate muutumisel.
    Private simFitModel As PressSceneModel
    Private simFitPlan As SimulationResult
    Private simFitOverview As Boolean
    Private simFitOutline As PartOutline
    Private simFitOptions As SceneOptions

    ' STEP-ist (ka joonisest tehtud STEP-ist) detaili tegelik väliskontuur simulatsiooni (1.15.0).
    Private simOutlineShop As StepShopResult
    Private simOutlineResult As FlatResult
    Private simOutline As PartOutline

    Private Function CurrentOutline() As PartOutline
        If inputMode <> "step" OrElse Not stepIsProfile OrElse stepRolledProfile OrElse stepShop?.Pattern Is Nothing OrElse current Is Nothing Then Return Nothing
        If simOutlineShop IsNot stepShop OrElse simOutlineResult IsNot current Then
            simOutlineShop = stepShop
            simOutlineResult = current
            Dim reason As String = Nothing
            Try
                simOutline = PartOutline.TryCreate(current, stepShop.Pattern, reason)
                If simOutline Is Nothing Then Diagnostics.EventInfo("Simulatsioon: detaili kontuuri ei näidata", reason, stepName)
            Catch ex As Exception When TypeOf ex Is ArgumentException OrElse TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is IndexOutOfRangeException
                simOutline = Nothing
                Diagnostics.Record("Simulatsioon: detaili kontuur", ex)
            End Try
        End If
        Return simOutline
    End Function

    Private Shared Function OperatorNote(notes As IEnumerable(Of String)) As String
        ' 1.13.87: tööriista pikkuse loendi märkused (pikkus kinnitamata jms) jäävad ainult üksikasjadesse.
        Return notes.FirstOrDefault(Function(note) note.Contains(BendStatus.AskOperator, StringComparison.Ordinal))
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

    ' 1.13.32 (jõudlus esitamisel): seadistust ei loeta sisestusväljadelt iga kaadri juures uuesti. Esitamise ajal (taimer töötab) on see
    ' sama plaani piires sama, sest sisendi muutus teeb uue plaani ja peatab esitamise. Muul ajal loetakse alati, nagu enne.
    Private simFrameSetup As BendSetup
    Private simFrameSetupPlan As SimulationResult

    Private Sub ShowPressFrame(frame As SimulationFrame, message As String, bend As Integer)
        Dim setup As BendSetup
        If simTimer.Enabled AndAlso simPlan IsNot Nothing AndAlso simFrameSetup IsNot Nothing AndAlso simFrameSetupPlan Is simPlan Then
            setup = simFrameSetup
        Else
            setup = CurrentSetupFromInputs()
            simFrameSetup = setup
            simFrameSetupPlan = simPlan
        End If
        Dim punchReversed = IsReversed(setup, True), dieReversed = IsReversed(setup, False)
        simOrientationButton.Text = If(punchReversed OrElse dieReversed, "Tööriistade suund · pööratud ▾", "Tööriistade suund ▾")
        Dim span = SimSpanFor(bend)
        Dim key = (setup.Machine, setup.Punch.Name, setup.Die.Name, span)
        If Not key.Equals(simStockKey) Then
            simStockKey = key
            simUpper = toolInventory?.Assess(setup.Machine, "tempel", setup.Punch.Name, span)
            simLower = toolInventory?.Assess(setup.Machine, "matriits", setup.Die.Name, span)
        End If
        Dim machineLength = BendRules.Active.EffectiveLengthLimit(setup.Machine).GetValueOrDefault(span)
        simCanvas.SetOutline(CurrentOutline())
        simCanvas.SetFit(SimFitFor(machineLength))
        simCanvas.Display(frame, message, span, machineLength, simUpper, simLower,
                          setup.Punch.Name & If(punchReversed, " · pööratud", ""), setup.Die.Name & If(dieReversed, " · pööratud", ""))
    End Sub

    ' Ühine ümbris plaani kõigist sammudest (algus tõstetud templiga ja lõppnurk) ning takistatud paindest. Karbil ja vea korral Nothing:
    ' siis mahutatakse iga kaader eraldi nagu enne.
    Private Function SimFitFor(machineLength As Double) As PressSceneModel
        If inputMode = "tray" OrElse simPlan Is Nothing OrElse simTools Is Nothing OrElse current Is Nothing OrElse simPlan.Steps.Count = 0 Then Return Nothing
        Dim overview = simScenePicker.SelectedIndex = 1
        Dim outline = CurrentOutline()
        If simFitPlan Is simPlan AndAlso simFitOverview = overview AndAlso simFitOutline Is outline AndAlso simOptions.Same(simFitOptions) Then Return simFitModel
        simFitPlan = simPlan
        simFitOutline = outline
        simFitOverview = overview
        simFitOptions = simOptions
        simFitModel = Nothing
        Try
            Dim models As New List(Of PressSceneModel)
            For stepIndex = 0 To simPlan.Steps.Count - 1
                Dim span = SimSpanFor(simPlan.Steps(stepIndex).BendIndex)
                Dim start = BendSimulation.Frame(current, simTools, simPlan, stepIndex, 0)
                models.Add(PressScene3D.Build(BendSequence.RaisedFrame(start, BendSequence.PunchOpenHeight(start)), span, machineLength, simUpper, simLower, overview, outline:=outline))
                models.Add(PressScene3D.Build(BendSimulation.Frame(current, simTools, simPlan, stepIndex, 1), span, machineLength, simUpper, simLower, overview, outline:=outline))
            Next
            If simPlan.Failures.Count > 0 Then
                Dim failure = simPlan.Failures(0)
                models.Add(PressScene3D.Build(BendSimulation.FrameAtFailure(current, simTools, simPlan, failure, 1), SimSpanFor(failure.BendIndex), machineLength, simUpper, simLower, overview, outline:=outline))
            End If
            simFitModel = PressScene3D.SceneEnvelope(models.Select(Function(model) PressScene3D.Visible(model, simOptions)))
        Catch ex As Exception When TypeOf ex Is ArgumentException OrElse TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is IndexOutOfRangeException
            simFitModel = Nothing
        End Try
        Return simFitModel
    End Function

    ' Riba sisu ja esiletõst praeguse oleku järgi: profiili plaan, karbi plaan või pinnalaotuse joonise 3D-järjekord.
    Private Sub RefreshOrderStrip()
        Dim items As List(Of BendSequenceItem) = Nothing
        Dim shownStep = -1
        Dim heading = BendOrderStrip.DefaultHeading
        orderStripKey = OrderStripState()
        Try
            If currentView = "sim" Then
                If IsDrawingSimMode() Then
                    ' 1.13.32: joonise 3D-järjekorras kokkupõrkeid ei kontrollita, pealkiri ütleb seda.
                    Dim foldSim = HasStepFold()
                    heading = If(foldSim, If(ActiveOrder(stepShop.Bends.Count) IsNot Nothing, "Sinu järjekord (kontrollimata):", "Mudeli järjekord (kontrollimata):"),
                                 If(current Is Nothing AndAlso drawingSimOrder IsNot Nothing AndAlso ActiveOrder(drawingSimOrder.Count) IsNot Nothing,
                                    "Sinu järjekord (kontrollimata):", "Joonise järjekord (kontrollimata):"))
                    If drawingSimSteps IsNot Nothing AndAlso drawingSimOrder IsNot Nothing Then
                        ' 1.24.0: STEP-mudeli 3D-järjekorras tulevad suund ja nurk painete tabelist.
                        items = If(foldSim, BendSequence.ItemsForOrder(drawingSimOrder, stepShop.Bends.Select(Function(bend) bend.Up).ToList(),
                                                                       stepShop.Bends.Select(Function(bend) bend.Angle).ToList()),
                                   BendSequence.ItemsForOrder(drawingSimOrder, lastFlatMarks.Select(Function(mark) mark.Up).ToList(),
                                                              lastFlatMarks.Select(Function(mark) mark.Angle).ToList()))
                        shownStep = drawingSimIndex
                    End If
                ElseIf simPlan IsNot Nothing AndAlso simTools IsNot Nothing Then
                    If inputMode = "tray" Then
                        ' 1.13.32: karbi kirjed tulevad tuumast (takistatud paine koos tagapiirdega, kui see on teada).
                        items = BendSequence.ItemsForTrayPlan(simPlan)
                    ElseIf current IsNot Nothing Then
                        items = BendSequence.ItemsForPlan(current, simPlan)
                    End If
                    ' 1.13.32: kui pilt näitab takistust, on esil takistatud paine (viimane kirje), ka karbil.
                    If items IsNot Nothing Then shownStep = BendSequence.SequenceHighlight(items, simPlan, simIndex)
                End If
            End If
        Catch ex As Exception When TypeOf ex Is ArgumentException OrElse TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is IndexOutOfRangeException OrElse TypeOf ex Is NullReferenceException
            items = Nothing
        End Try
        simOrderStrip.Heading = heading
        simOrderStrip.SetSequence(items, shownStep)
        Dim wanted = items IsNot Nothing AndAlso items.Count > 0
        If simOrderStrip.Visible <> wanted Then simOrderStrip.Visible = wanted
        UpdateScrubBar()
    End Sub

    ' Riba olek, millest selle sisu ja esiletõst sõltuvad esitamise ajal: plaan (või joonise järjekord), samm, vaade ja sisendi liik.
    Private orderStripKey As (Source As Object, StepIndex As Integer, View As String, Mode As String)

    Private Function OrderStripState() As (Source As Object, StepIndex As Integer, View As String, Mode As String)
        If IsDrawingSimMode() Then Return (DirectCast(drawingSimOrder, Object), drawingSimIndex, currentView, inputMode)
        Return (DirectCast(simPlan, Object), simIndex, currentView, inputMode)
    End Function

    ' 1.13.32 (jõudlus esitamisel): riba kirjeid ei arvutata iga kaadri juures uuesti. Esitamise ajal (taimer töötab) uuendatakse riba
    ' ainult siis, kui plaan, samm, vaade või sisendi liik on muutunud; muul ajal alati, nagu enne.
    Private Sub RefreshOrderStripForFrame()
        If simTimer.Enabled Then
            Dim state = OrderStripState()
            If state.Source IsNot Nothing AndAlso state.Source Is orderStripKey.Source AndAlso state.StepIndex = orderStripKey.StepIndex AndAlso
                String.Equals(state.View, orderStripKey.View, StringComparison.Ordinal) AndAlso String.Equals(state.Mode, orderStripKey.Mode, StringComparison.Ordinal) Then
                UpdateScrubBar()
                Return
            End If
        End If
        RefreshOrderStrip()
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
            UiMessage.Show(Me, String.Join(Environment.NewLine, toolInventory.InvalidRows.Take(8)), "Tööriistade pikkuste tabel", MessageBoxButtons.OK, MessageBoxIcon.Warning)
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
        Dim normalMinX = simTools.Punch.MinX, normalMaxX = simTools.Punch.MaxX
        Dim setup = CurrentSetupFromInputs()
        ToggleSimulationTool(setup, True)
        If simTools Is Nothing OrElse Math.Abs(simTools.Punch.MinX + normalMaxX) > 0.01 OrElse Math.Abs(simTools.Punch.MaxX + normalMinX) > 0.01 Then
            Throw New InvalidOperationException("Simulatsioon peab kasutama pööratud templi kontuuri.")
        End If
        RenderPressSceneFile(folder, "simulatsioon-pooratud.png")
        ToggleSimulationTool(setup, True)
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
