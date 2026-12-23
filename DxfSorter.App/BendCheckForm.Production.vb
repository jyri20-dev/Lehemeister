Imports System.Drawing
Imports System.IO
Imports System.Windows.Forms
Imports DxfSorter.Bending
Imports DxfSorter.StepImport

Partial Friend Class BendCheckForm
    Private ReadOnly markingsBox As New CheckBox With {.Text = "Graveeri painde jooned", .Checked = False, .AutoSize = True}
    ' 1.20.0 (kasutaja 23.12.2026: programm võiks nurga leevendused ise pakkuda, kui painutusjoonist tehakse): nähtav ainult siis,
    ' kui joonisel kohtuvad ristuvad painded terava nurgasälgu tipus. Linnukesega jääb leevendus lahtilaotusse, lõike-DXF-i ja 3D mudelisse.
    Private ReadOnly reliefBox As New CheckBox With {.Text = "Lisa nurga leevendused", .Checked = False, .AutoSize = True, .Visible = False}
    Private reliefOfferedFor As String
    Private settingRelief As Boolean

    ''' <summary>Joonisest tehtud detailil on teravaid nurgasälke, kuhu saab leevenduse pakkuda.</summary>
    Private Function ReliefOfferActive() As Boolean
        Return inputMode = "step" AndAlso stepModel IsNot Nothing AndAlso stepModel.Corners IsNot Nothing AndAlso stepModel.Corners.SharpCornerCount > 0
    End Function

    Private Function ReliefOfferText() As String
        Dim report = stepModel.Corners
        Return "Nurga leevendusi joonisel ei ole (" & report.SharpCornerCount.ToString(Globalization.CultureInfo.CurrentCulture) &
            " nurka): ristuvad painded kohtuvad terava sälgu tipus. Valik ""Lisa nurga leevendused"" lõikab igasse nurka kuni " &
            Fmt(report.ReliefSide) & " mm ruudu (kahe painde ühine tsoon): lahtilaotus, lõike-DXF ja 3D mudel on siis leevendusega."
    End Function

    ''' <summary>Pakkumine teatena üks kord detaili kohta; nupp paneb linnukese ja arvutab uuesti.</summary>
    Private Sub OfferCornerRelief()
        Dim key = If(stepName, "") & "|" & stepModel.Corners.SharpCornerCount.ToString(Globalization.CultureInfo.InvariantCulture)
        If String.Equals(reliefOfferedFor, key, StringComparison.Ordinal) Then Return
        reliefOfferedFor = key
        UiToast.Notify(Me, "Joonisel ei ole nurga leevendusi (" & stepModel.Corners.SharpCornerCount.ToString(Globalization.CultureInfo.CurrentCulture) &
                       " nurka). Programm saab need ise lisada.", ToastKind.Warning, "Lisa nurga leevendused",
                       Sub() If Not IsDisposed Then reliefBox.Checked = True)
    End Sub

    ''' <summary>Uus joonis: pakkumine algab otsast (linnuke maha, teade uuesti).</summary>
    Private Sub ResetReliefOffer()
        settingRelief = True
        Try
            reliefBox.Checked = False
        Finally
            settingRelief = False
        End Try
        reliefOfferedFor = Nothing
    End Sub
    Private ReadOnly alternativeButton As New Button With {.Text = "Paku tööriistad", .AutoSize = True, .Visible = False, .Tag = "primary"}
    Private availableAlternative As BendSetup
    Private lastStatus As BendCheckStatus
    ' Painutus blokeeritud: sobiv paar otsitakse ise (kasutaja 15.12.2026: "kirjutada miks painutada ei saa ja soovitada millega saaks"),
    ' veidi pärast arvutust, et trükkimine ei jääks ootama. Smoke-testis välja (testid kutsuvad CheckProduction-it ise).
    Private WithEvents autoCheckTimer As New Timer With {.Interval = 700}
    Private checkingAlternatives As Boolean
    Private autoChecked As Boolean
    Friend Property AutoSuggestTools As Boolean = True

    Private Sub ScheduleAutoCheck(status As BendCheckStatus)
        If Not AutoSuggestTools OrElse checkingAlternatives OrElse autoChecked OrElse status.State <> BendCheckState.Blocked Then Return
        autoCheckTimer.Stop()
        autoCheckTimer.Start()
    End Sub

    Private Sub ResetAutoCheck()
        If checkingAlternatives Then Return
        autoChecked = False
        autoCheckTimer.Stop()
    End Sub

    Private Sub AutoCheckTick(sender As Object, e As EventArgs) Handles autoCheckTimer.Tick
        autoCheckTimer.Stop()
        If IsDisposed OrElse Not Visible Then Return
        ' Kasutaja kirjutab lahtrisse: proovi hiljem uuesti.
        If flangeGrid.IsCurrentCellInEditMode OrElse trayGrid.IsCurrentCellInEditMode Then
            autoCheckTimer.Start()
            Return
        End If
        autoChecked = True
        CheckProduction()
    End Sub

    Private Sub CheckProduction()
        Dim wasChecking = checkingAlternatives
        checkingAlternatives = True
        Try
            CheckProductionCore()
        Finally
            checkingAlternatives = wasChecking
        End Try
    End Sub

    Private Sub CheckProductionCore()
        If inputMode = "tray" Then
            If Not trayGrid.EndEdit() Then Return
        ElseIf Not flangeGrid.EndEdit() Then
            Return
        End If
        Cursor = Cursors.WaitCursor
        Dim blocked As BendCheckStatus = Nothing
        Try
            RecalculateNow()
            If lastStatus Is Nothing OrElse lastStatus.State <> BendCheckState.Blocked OrElse bystronic Is Nothing Then Return
            blocked = lastStatus
            Dim selected = CurrentSetupFromInputs()
            Dim maxLength = BendRules.Active.EffectiveLengthLimit(selected.Machine)
            If maxLength.HasValue AndAlso inputMode <> "tray" AndAlso
                If(stepShop IsNot Nothing AndAlso stepShop.Bends.Count > 0, stepShop.Bends.Max(Function(bend) bend.WorkingSpan), CDbl(partWidthBox.Value)) > maxLength.Value Then Return

            ShowStatus(New BendCheckStatus With {.State = BendCheckState.Calculating, .Icon = "…", .Title = "Kontrollin teisi tööriistu"})
            summaryVerdict.Update()
            For Each candidate In BendAdvisor.AlternativeSetups(bystronic, selected)
                Dim suitability = CheckAlternative(candidate)
                If Not suitability.HasValue Then Continue For
                availableAlternative = candidate
                Dim alternative = BendStatus.WithAlternative(candidate.Die.Name, candidate.Punch.Name, suitability.Value)
                ' Põhjus jääb näha: praeguste tööriistadega ei saa, ja millega saab.
                If blocked.Detail <> "" Then alternative.Detail = "Praeguste tööriistadega ei saa: " & blocked.Detail & Environment.NewLine & "Sobib " & alternative.Detail.TrimStart("("c).Replace(")", "") & " – vajuta Paku tööriistad."
                ShowStatus(alternative)
                Return
            Next
            blocked = New BendCheckStatus With {.State = blocked.State, .Icon = blocked.Icon, .Title = blocked.Title, .SimulationMissing = blocked.SimulationMissing,
                .Detail = blocked.Detail & If(blocked.Detail = "", "", Environment.NewLine) & "Ükski selle pingi tööriistapaar ei sobi: muuda materjali, paksust, pinki või detaili."}
            ShowStatus(blocked)
        Catch ex As Exception
            If blocked IsNot Nothing Then ShowStatus(blocked)
            Diagnostics.ShowError(Me, "Painde kontroll", ex)
        Finally
            Cursor = Cursors.Default
        End Try
    End Sub

    Private Sub ApplyAlternative()
        Dim selected = availableAlternative
        If selected Is Nothing OrElse lastStatus?.State <> BendCheckState.Alternative Then Return
        SelectTools(selected.Die, selected.Punch)
        RecalculateNow()
    End Sub

    ' Nothing = teadaolev takistus, False = teadaolevad piirid sobivad, True = ka simulatsioon läbitud.
    Private Function CheckAlternative(setup As BendSetup) As Boolean?
        Try
            setup.Inventory = toolInventory
            If inputMode = "tray" Then
                Dim primary = CalculateTraySection(0, setup), cross = CalculateTraySection(1, setup)
                If pairedSource IsNot Nothing Then
                    If CheckTrayLimits(primary, cross, setup, pairedOriginal, checkSupport:=True).Any(Function(check) Not check.CanBend) Then Return Nothing
                    Dim resized = pairedSource.Resize(pairedSheet.X.Marks, pairedSheet.Y.Marks, primary, cross).Pattern
                    If CheckTrayLimits(primary, cross, setup, resized, checkSupport:=True).Any(Function(check) Not check.CanBend) Then Return Nothing
                Else
                    Dim pattern = TrayExportPattern(primary, cross)
                    If CheckTrayLimits(primary, cross, setup, pattern).Any(Function(check) Not check.CanBend) Then Return Nothing
                End If
                Dim trayToolSet = TrayTools(setup)
                If trayToolSet Is Nothing Then Return False
                Dim trayPlan = BendSimulation.FindTrayOrder({primary, cross}, trayToolSet, nominalWalls:=Not HasTraySource)
                If Not trayPlan.Feasible AndAlso Not BendSimulation.RestsOnAssumptions(trayPlan) Then Return Nothing
                Return False
            End If

            Dim complete As Boolean
            If stepModel IsNot Nothing Then
                If stepShop Is Nothing Then Return Nothing
                ' Enne tegeliku kontuuri arvutamist välista paarid, mis ületavad mõne tegeliku painde piire.
                For Each bend In stepShop.Bends
                    If bend.IsRolled AndAlso bend.Steps <= 1 Then Continue For
                    If bend.IsHem Then Continue For
                    Dim measured = StepBending.ProbeBend(setup, bend.Angle / bend.Steps, verified)
                    If Not BendCalculator.CheckMachine(measured, setup, bend.Length, bend.WorkingSpan).CanBend Then Return Nothing
                Next
                Dim shop = StepBending.ShopPattern(stepModel, setup, verified, RolledSteps())
                If Not shop.CanBend Then Return Nothing
                complete = shop.MachineCheckComplete
                If Not stepIsProfile OrElse stepRolledProfile Then Return False
            End If

            Dim mode = If(innerOption.Checked, DimensionMode.Inner, DimensionMode.Outer)
            Dim flanges = ReadFlanges()
            Dim unknown = UnknownRowIndex()
            If unknown >= 0 Then
                Dim total As Double
                If Not BendInput.TryNumber(totalBox.Text, total) Then Return Nothing
                flanges(unknown).Length = BendSolver.Solve(flanges, unknown, total, mode, setup, verified)
            End If
            If BendCalculator.Validate(flanges, setup) IsNot Nothing Then Return Nothing
            Dim answer = BendCalculator.Calculate(flanges, mode, setup, verified)
            If stepModel Is Nothing Then
                Dim verdict = BendCalculator.CheckMachine(answer, setup, CDbl(partWidthBox.Value))
                If Not verdict.CanBend Then Return Nothing
                complete = verdict.IsComplete
            End If
            If Not PressBrakeMachine.SupportsSimulation(setup.Machine) OrElse answer.BendCount > BendSimulation.MaxBends Then Return False
            If toolContours Is Nothing Then toolContours = BendTools.LoadDefault(userFolder)
            If toolContours.FindDie(setup.Die.Name) Is Nothing OrElse toolContours.FindPunch(setup.Punch.Name) Is Nothing Then Return False
            Dim tools As BendToolSet
            Try
                tools = OrientedSimulationTools(setup)
            Catch ex As ArgumentException
                Return False
            End Try
            Dim plan = BendSimulation.FindOrder(answer, tools)
            If plan.Feasible Then Return complete AndAlso Not IsReversed(setup, True) AndAlso Not IsReversed(setup, False) AndAlso tools.PunchContourMatches AndAlso (xpert320Data Is Nothing OrElse bystronic IsNot xpert320Data) AndAlso
                (stepModel Is Nothing OrElse stepConstantSection)
            If BendSimulation.RestsOnAssumptions(plan) Then Return False
            Return Nothing
        Catch ex As Exception When TypeOf ex Is ArgumentException OrElse TypeOf ex Is FormatException OrElse
            TypeOf ex Is InvalidDataException OrElse TypeOf ex Is SheetMetalException
            Return Nothing
        End Try
    End Function
    Private Sub CheckAlternativeSmoke(problems As List(Of String))
        Dim savedMachine = machineBox.SelectedItem, savedMaterial = materialBox.SelectedItem
        Dim savedThickness = thicknessBox.Text, savedLength = partWidthBox.Value
        Try
            SetInputMode("manual")
            machineBox.SelectedItem = PressBrakeMachine.Xpert150Name
            materialBox.SelectedItem = bystronic.Material("S355MC")
            thicknessBox.Text = "8"
            dieBox.SelectedItem = dieBox.Items.OfType(Of DieChoice)().First(Function(choice) choice.Tool.OpeningWidth = 6)
            SetRows(New Double() {90, 90, 160, 90, 90})
            partWidthBox.Value = 600
            RecalculateNow()
            If lastStatus.State <> BendCheckState.Blocked Then problems.Add("Kontrolli test: kitsas matriits ei põhjustanud jõupiiri ületust.")
            CheckProduction()
            If lastStatus.State <> BendCheckState.Alternative OrElse Not lastStatus.Detail.Contains(" / ") Then
                problems.Add("Kontrolli test: sobiva alternatiivi tööriistu ei kuvatud (" & lastStatus.ToString() & ").")
            Else
                Dim proposed = availableAlternative
                If proposed Is Nothing OrElse Not alternativeButton.Visible Then
                    problems.Add("Kontrolli test: leitud tööriistapaari ei saa rakendada.")
                Else
                    partWidthBox.Value += 1
                    If alternativeButton.Visible OrElse availableAlternative IsNot Nothing Then problems.Add("Muudetud mõõduga jäi vana tööriistapaar rakendatavaks.")
                    partWidthBox.Value -= 1
                    CheckProduction()
                    proposed = availableAlternative
                    If proposed IsNot Nothing Then alternativeButton.PerformClick()
                    Dim actual = CurrentSetupFromInputs()
                    If proposed Is Nothing OrElse actual.Die IsNot proposed.Die OrElse actual.Punch IsNot proposed.Punch OrElse
                        lastStatus.State = BendCheckState.Blocked OrElse alternativeButton.Visible Then
                        problems.Add("Soovitatud tööriistapaar ei rakendunud või tulemus jäi uuendamata.")
                    End If
                End If
            End If
            dieBox.SelectedItem = dieBox.Items.OfType(Of DieChoice)().First(Function(choice) choice.Tool.OpeningWidth = 6)
            RecalculateNow()
            Dim blockedSetup = CurrentSetupFromInputs()
            Dim wantedRadius = BendAdvisor.RadiusOf(blockedSetup.Material, blockedSetup.Thickness, blockedSetup.Die, blockedSetup.Punch,
                blockedSetup.Machine, FirstToolBendAngle())
            Dim nearest = FindToolsForRadius(wantedRadius, blockedSetup)
            If nearest.Pair Is Nothing OrElse nearest.Pair.Die Is blockedSetup.Die Then
                problems.Add("Raadiuse järgi valik ei välistanud ülekoormatud matriitsi.")
            Else
                SelectTools(nearest.Pair.Die, nearest.Pair.Punch)
                RecalculateNow()
                Dim applied = CurrentSetupFromInputs()
                If applied.Die IsNot nearest.Pair.Die OrElse applied.Punch IsNot nearest.Pair.Punch OrElse
                    lastStatus.State = BendCheckState.Blocked OrElse current Is Nothing OrElse Math.Abs(current.InnerRadius - nearest.Pair.Radius) > 0.001 Then
                    problems.Add("Raadiuse järgi valitud paari ei rakendatud õigesti.")
                End If
            End If
        Finally
            machineBox.SelectedItem = savedMachine
            materialBox.SelectedItem = savedMaterial
            thicknessBox.Text = savedThickness
            partWidthBox.Value = savedLength
            RecalculateNow()
        End Try
    End Sub
End Class
