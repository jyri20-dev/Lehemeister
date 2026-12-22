Imports System.Drawing
Imports System.Globalization
Imports System.IO
Imports System.Windows.Forms
Imports DxfSorter.Bending
Imports DxfSorter.StepImport

Partial Friend Class BendCheckForm

    Private ReadOnly trayButton As New Button With {.Text = "Karp", .AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .AccessibleName = "Karbi painded"}
    Private ReadOnly trayInputs As New FlowLayoutPanel With {.FlowDirection = FlowDirection.TopDown, .WrapContents = False, .AutoSize = True}
    Private ReadOnly trayGrid As New DataGridView With {.Width = 400, .Height = 118, .AllowUserToAddRows = False, .AllowUserToDeleteRows = False,
        .AllowUserToResizeRows = False, .RowHeadersVisible = False, .AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
        .EditMode = DataGridViewEditMode.EditOnEnter}
    Private ReadOnly trayOriginal As New CheckBox With {.Text = "Algne DXF", .AutoSize = True, .Margin = New Padding(10, 10, 3, 3)}
    Private ReadOnly trayDimensions As New Label With {.AutoSize = True, .MaximumSize = New Size(395, 0), .Tag = "muted"}
    Private traySource As FlatDxfProfile
    Private trayPattern As FlatPattern

    Private Sub BuildTrayInputs()
        trayInputs.Controls.Add(trayDimensions)
        For Each heading In New(Caption As String, Help As String)() {("Suund", "Pinnalaotuse suund"), ("Äär A", "Esimese ääre välismõõt (mm)"),
            ("Põhi", "Põhja välismõõt (mm)"), ("Äär B", "Teise ääre välismõõt (mm)"), ("Paine A", "Esimene paine (°)"), ("Paine B", "Teine paine (°)")}
            trayGrid.Columns.Add(New DataGridViewTextBoxColumn With {.HeaderText = heading.Caption, .ToolTipText = heading.Help, .SortMode = DataGridViewColumnSortMode.NotSortable})
        Next
        trayGrid.Columns(0).ReadOnly = True
        trayInputs.Controls.Add(trayGrid)
        AddHandler trayGrid.CurrentCellChanged, Sub()
                                                    If Not filling AndAlso inputMode = "tray" Then HighlightCurrent()
                                                End Sub
        AddHandler trayGrid.CellValueChanged, Sub(sender, e)
                                                 If filling OrElse inputMode <> "tray" OrElse e.RowIndex < 0 Then Return
                                                 dirty = True
                                                 Schedule()
                                             End Sub
        AddHandler trayOriginal.CheckedChanged, Sub()
                                                    If inputMode <> "tray" Then Return
                                                    ShowTrayFlat()
                                                    If trayOriginal.Checked AndAlso Not flatCanvas.Visible Then ShowView("flat")
                                                End Sub
    End Sub

    Private Sub OpenTray(Optional profile As FlatDxfProfile = Nothing, Optional baseName As String = "karp", Optional confirmReplacement As Boolean = True)
        Dim setup = CurrentSetupFromInputs()
        Dim problem = BendCalculator.Validate(New Double() {50, 100, 50}, setup)
        If problem IsNot Nothing Then
            UiMessage.Show(Me, problem, "Karbi painded", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Dim primary = If(profile Is Nothing, New Double() {30, 200, 30}, OuterLengthsFromFlat(profile.StripWidths, setup))
        Dim cross = If(profile Is Nothing, New Double() {30, 150, 30}, OuterLengthsFromFlat(profile.CrossStripWidths, setup))
        If confirmReplacement AndAlso Not ConfirmDiscard("Kas asendan praeguse detaili karbiga?") Then Return
        CloseStep()
        ClearPairedTray()
        traySource = profile
        trayPattern = Nothing
        SetTrayRows(primary, cross, {90.0, 90.0}, {90.0, 90.0}, baseName)
        SetInputMode("tray")
        trayOriginal.Checked = False
        stepLabel.Text = If(profile Is Nothing, "Karbi mall · välismõõdud",
            "Karbi DXF-laotus: " & Fmt(profile.FlatLength) & " × " & Fmt(profile.Width) & " mm · algnurk 90° üles. Muuda nurki lahtrites Paine A ja Paine B." &
            If(profile.AssumedMillimeters, " DXF-is puudus ühik, kasutatud on millimeetreid.", ""))
        ShowView("3d", view3dButton)
        canvas3D.SetView(-35, 25)
        dirty = False
        RecalculateNow()
    End Sub

    Private Sub SetTrayRows(primary As Double(), cross As Double(), primaryAngles As Double(), crossAngles As Double(), baseName As String)
        trayDimensions.Text = If(pairedSource Is Nothing, "Välismõõdud (mm)", "Välismõõdud PDF-i raadiusega (mm)") &
            " · Painded (°): + üles, − alla, 0 sirge"
        filling = True
        Try
            Dim displayLength = Function(value As Double) value.ToString("0.####", CultureInfo.CurrentCulture)
            trayGrid.Rows.Clear()
            trayGrid.Rows.Add("PL1", displayLength(primary(0)), displayLength(primary(1)), displayLength(primary(2)), Fmt(primaryAngles(0)), Fmt(primaryAngles(1)))
            trayGrid.Rows.Add("PL2", displayLength(cross(0)), displayLength(cross(1)), displayLength(cross(2)), Fmt(crossAngles(0)), Fmt(crossAngles(1)))
            outerOption.Checked = True
            nameBox.Text = baseName
        Finally
            filling = False
        End Try
    End Sub

    Private Function ReadTraySection(index As Integer) As (Flanges As List(Of BendFlange), Turns As Double())
        Dim cells = trayGrid.Rows(index).Cells
        Dim numbers(4) As Double
        For column = 1 To numbers.Length
            If Not BendInput.TryNumber(Convert.ToString(cells(column).Value, CultureInfo.CurrentCulture), numbers(column - 1)) Then
                Throw New FormatException("PL" & (index + 1).ToString() & " · " & trayGrid.Columns(column).HeaderText & " vajab arvulist väärtust.")
            End If
        Next
        Dim turns = {numbers(3), numbers(4)}
        For Each turn In turns
            If turn <> 0 AndAlso (Math.Abs(turn) < 1 OrElse Math.Abs(turn) > 179) Then Throw New FormatException("Paine peab olema 0° või vahemikus 1…179° üles või alla.")
        Next
        Dim flanges As New List(Of BendFlange) From {New BendFlange With {.Length = numbers(0), .BendAngle = Math.Max(1, Math.Abs(turns(0))), .Up = turns(0) >= 0},
            New BendFlange With {.Length = numbers(1), .BendAngle = Math.Max(1, Math.Abs(turns(1))), .Up = turns(1) >= 0},
            New BendFlange With {.Length = numbers(2)}}
        Return (flanges, turns)
    End Function

    Private Function CalculateTraySection(index As Integer, setup As BendSetup) As FlatResult
        Dim section = ReadTraySection(index)
        Dim issue = BendCalculator.Validate(section.Flanges, setup)
        If issue IsNot Nothing Then Throw New FormatException(issue)
        Dim result = BendCalculator.Calculate(section.Flanges, DimensionMode.Outer, setup, verified)
        If pairedSource IsNot Nothing Then
            Dim axis = If(index = 0, pairedSheet.X, pairedSheet.Y)
            Dim nominal = section.Flanges.Select(Function(flange) flange.Length).ToArray()
            Dim actual = PairedTrayBlank.ToolAdjustedLengths(nominal, section.Turns.Select(Function(turn) Math.Abs(turn)).ToArray(), axis.Radius, result.BendRadii)
            If Not actual.SequenceEqual(nominal) Then
                For i = 0 To actual.Length - 1
                    section.Flanges(i).Length = actual(i)
                Next
                result = BendCalculator.Calculate(section.Flanges, DimensionMode.Outer, setup, verified)
            End If
        End If
        For n = 0 To section.Turns.Length - 1
            If section.Turns(n) <> 0 Then Continue For
            result.FlatLength += result.Bends(n).Deduction
            result.Angles(n) = 0
        Next
        Return result
    End Function

    Private Sub RecalculateTray(setup As BendSetup)
        Dim primary = CalculateTraySection(0, setup), cross = CalculateTraySection(1, setup)
        trayResults = {primary, cross}
        canvas3D.SetEmptyMessage(Nothing)
        canvas3D.SetLabels(Nothing, trayResults.SelectMany(Function(section)
            Return section.Angles.Select(Function(angle, bend) If(angle > 0, BendMeasureText(angle, section.RadiusAt(bend), section.Thickness), ""))
        End Function).ToArray())
        canvas3D.Highlight(-1)
        canvas3D.Display(BendGeometry.BuildTrayMesh(primary, cross))
        flatCanvas.Display(Nothing, 0)
        FillProtocol(New List(Of BendProtocolRow))
        ClearSimulation("")
        machineLabel.Text = ""
        detailLabel.Text = "PL1 ja PL2 on karbi kahe ristlõike pinnalaotused."
        warningLabel.Text = String.Join(Environment.NewLine, primary.Warnings.Concat(cross.Warnings).Distinct().Select(Function(note) "⚠ " & note))
        Dim firstRadius = trayResults.SelectMany(Function(section)
            Return Enumerable.Range(0, section.BendCount).Where(Function(bend) section.Angles(bend) > 0).Select(Function(bend) section.RadiusAt(bend))
        End Function).DefaultIfEmpty(Double.NaN).First()
        ShowRadius(firstRadius, setup.Thickness)

        Dim flatText = "PL1 = " & primary.FlatLength.ToString("0.00", CultureInfo.CurrentCulture) & " mm   ·   PL2 = " &
            cross.FlatLength.ToString("0.00", CultureInfo.CurrentCulture) & " mm"
        resultLabel.Text = flatText
        trayDrawing = Nothing
        If Not HasTraySource Then
            detailLabel.Text &= Environment.NewLine & "Karbi DXF-i salvestamiseks ava nurgavabastustega algne DXF-laotus."
        ElseIf primary.Angles.Concat(cross.Angles).Any(Function(angle) angle = 0) Then
            warningLabel.Text &= Environment.NewLine & "⚠ Selle DXF-i nurgavabastused on nelja paindega karbile. Sirge külje korral eksporti ei pakuta."
        Else
            Try
                If pairedSource IsNot Nothing Then
                    trayDrawing = pairedSource.Resize(pairedSheet.X.Marks, pairedSheet.Y.Marks, primary, cross)
                Else
                    trayDrawing = traySource.ResizeNativeTray(primary, cross)
                End If
                trayPattern = If(trayDrawing?.Pattern, TrayExportPattern(primary, cross))
            Catch ex As InvalidDataException
                warningLabel.Text &= Environment.NewLine & "⚠ " & ex.Message
            End Try
        End If
        Dim checks = CheckTrayLimits(primary, cross, setup, If(trayPattern, pairedOriginal), checkSupport:=pairedSource IsNot Nothing)
        Dim problems = checks.SelectMany(Function(check) check.Problems).Distinct().ToList()
        Dim edgeWarnings = If(trayPattern IsNot Nothing, FlatEdgeCheck.ForPattern(trayPattern, setup),
            FlatEdgeCheck.ForProfile(primary, setup).Select(Function(note) "PL1 · " & note).
                Concat(FlatEdgeCheck.ForProfile(cross, setup).Select(Function(note) "PL2 · " & note)).ToList())
        Dim findings = problems.Select(Function(problem) "✖ " & problem).
            Concat(checks.SelectMany(Function(check) check.Notes).Concat(edgeWarnings).Distinct().Select(Function(note) "⚠ " & note))
        warningLabel.Text = String.Join(Environment.NewLine, findings.Append(warningLabel.Text).Where(Function(line) line <> ""))
        RunTraySimulation(setup)
        If simState = SimulationState.Infeasible AndAlso simNote <> "" Then
            warningLabel.Text = "✖ " & simNote & Environment.NewLine & warningLabel.Text
        End If
        Dim advisory = edgeWarnings.Concat(checks.Where(Function(check) Not check.IsComplete).SelectMany(Function(check) check.Notes)).FirstOrDefault()
        ShowSummary(setup, flatText, problems.Count = 0, problems, checks.All(Function(check) check.IsComplete), advisory)
        If pairedSource IsNot Nothing Then
            Dim radii = trayResults.SelectMany(Function(section) section.BendRadii).Select(AddressOf Fmt).Distinct()
            summaryTools.Text &= Environment.NewLine & "PDF-i R " & Fmt(PairedTargetRadius()) & " mm · tööriistade R " & String.Join(" / ", radii) & " mm" &
                If(pairedAutoTools.Length > 0 AndAlso pairedAutoTools = ToolsKey(), " · tööriistad valiti automaatselt", "")
        End If
        ShowTrayFlat()
        HighlightCurrent()
        exportButton.Enabled = trayPattern IsNot Nothing
        UpdateDetailsToggle()
    End Sub

    Private Function TrayTools(setup As BendSetup) As BendToolSet
        If Not PressBrakeMachine.SupportsSimulation(setup.Machine) Then Return Nothing
        If toolContours Is Nothing Then toolContours = BendTools.LoadDefault(userFolder)
        If toolContours.FindDie(setup.Die.Name) Is Nothing OrElse toolContours.FindPunch(setup.Punch.Name) Is Nothing Then Return Nothing
        Try
            Return OrientedSimulationTools(setup)
        Catch ex As ArgumentException
            Return Nothing
        End Try
    End Function

    Private Sub RunTraySimulation(setup As BendSetup)
        simTools = TrayTools(setup)
        If simTools Is Nothing Then
            ClearSimulation(If(PressBrakeMachine.SupportsSimulation(setup.Machine),
                "Karbi simulatsiooniks puudub valitud tööriista kontuur.",
                setup.Machine & " kokkupõrkemudel puudub. Kontrolli karbi külgede liikumist ja tööriista paigutust."))
            Return
        End If
        simOrientationButton.Enabled = True
        simPlan = BendSimulation.FindTrayOrder(trayResults, simTools, nominalWalls:=Not HasTraySource)
        If simPlan.Feasible Then
            simNote = If(simPlan.Steps.Count = 0, "Karbil ei ole paindeid.", "Ristlõike kontroll läbitud. Karbi nurgad ja tööriistasegmendid kontrolli pingis.")
            simLabel.Text = String.Join(" → ", simPlan.Order.Select(AddressOf BendSimulation.TrayBendName))
            simLabel.ForeColor = Color.SaddleBrown
            simIndex = Math.Max(0, simPlan.Steps.Count - 1)
        Else
            simNote = simPlan.Message
            simState = If(BendSimulation.RestsOnAssumptions(simPlan), SimulationState.NotRun, SimulationState.Infeasible)
            simLabel.Text = simNote
            simLabel.ForeColor = If(simState = SimulationState.Infeasible, Color.Firebrick, Color.SaddleBrown)
            simIndex = simPlan.Steps.Count
            AddSimulationFindings()
        End If
        simFraction = 1
        DrawTraySimulation()
    End Sub

    Private Sub DrawTraySimulation()
        If simPlan Is Nothing OrElse simTools Is Nothing Then Return
        If simIndex >= simPlan.Steps.Count AndAlso simPlan.Failures.Count > 0 Then
            Dim failure = simPlan.Failures(0)
            ' Esitamisel liigub paine takistuseni (simFraction 0…1), muidu näidatakse takistuse nurka.
            Dim angle = If(failure.Kind = SimFailureKind.Collision, failure.Angle * Math.Min(simFraction, 1), 0)
            Dim view = BendSimulation.TrayFrame(trayResults, simTools, simPlan.Order, failure.BendIndex, angle, failure.Turned, failure)
            ShowPressFrame(view, failure.Report, failure.BendIndex)
            If currentView = "sim" Then ShowBendSelection(failure.BendIndex)
        ElseIf simPlan.Steps.Count > 0 Then
            Dim index = Math.Clamp(simIndex, 0, simPlan.Steps.Count - 1)
            Dim stepInfo = simPlan.Steps(index)
            Dim view = BendSimulation.TrayFrame(trayResults, simTools, simPlan.Order.Take(index), stepInfo.BendIndex,
                stepInfo.Angle * simFraction, stepInfo.Turned)
            ShowPressFrame(view, "Samm " & (index + 1).ToString() & "/" & simPlan.Steps.Count.ToString() & " · " &
                BendSimulation.TrayBendName(stepInfo.BendIndex) & " · " & Fmt(view.Angle) & "°" & Environment.NewLine &
                String.Join(Environment.NewLine, BendSimulation.TrayStepLines(trayResults, stepInfo).Select(Function(line) "• " & line)), stepInfo.BendIndex)
            If currentView = "sim" Then ShowBendSelection(stepInfo.BendIndex)
        Else
            simCanvas.Display(Nothing, simNote)
        End If
    End Sub

    Private Function TrayExportPattern(primary As FlatResult, cross As FlatResult) As FlatPattern
        If traySource Is Nothing OrElse primary.Angles.Concat(cross.Angles).Any(Function(angle) angle = 0) Then Return Nothing
        Return traySource.ResizeTrayPattern(primary, cross)
    End Function

    Private Shared Function CheckTrayLimits(primary As FlatResult, cross As FlatResult, setup As BendSetup, pattern As FlatPattern,
                                            Optional checkSupport As Boolean = False) As List(Of BendCalculator.MachineVerdict)
        Dim checks As New List(Of BendCalculator.MachineVerdict)
        For Each section In {primary, cross}
            If Not section.Angles.Any(Function(angle) angle > 0) Then Continue For
            Dim firstDirection = section Is primary
            Dim other = If(firstDirection, cross, primary)
            Dim length = Enumerable.Range(0, section.BendCount).Where(Function(bend) section.Angles(bend) > 0).
                Max(Function(bend) TraySpan(other, pattern, firstDirection, bend))
            Dim verdict = BendCalculator.CheckMachine(section, setup, length)
            Dim axisName = If(firstDirection, "PL1", "PL2") & " · "
            For index = 0 To verdict.Problems.Count - 1
                verdict.Problems(index) = axisName & verdict.Problems(index)
            Next
            For index = 0 To verdict.Notes.Count - 1
                verdict.Notes(index) = axisName & verdict.Notes(index)
            Next
            If checkSupport Then
                For bend = 0 To section.BendCount - 1
                    If section.Angles(bend) <= 0 Then Continue For
                    Dim required = BendSimulation.MinimumSupportedFlange(setup.Die.OpeningWidth, setup.Die.OpeningRadius, setup.Die.OpeningAngle, section.Angles(bend))
                    Dim support = Math.Min(section.OuterSegments(bend), section.OuterSegments(bend + 1))
                    If support < required Then
                        verdict.CanBend = False
                        verdict.Problems.Add(If(firstDirection, "PL1", "PL2") & " paine " & (bend + 1).ToString() &
                            " · äär " & Fmt(support) & " mm, matriitsi jaoks vaja vähemalt " & Fmt(required) & " mm.")
                    End If
                Next
            End If
            checks.Add(verdict)
        Next
        Return checks
    End Function

    Private Shared Function TraySpan(other As FlatResult, pattern As FlatPattern, firstDirection As Boolean, bend As Integer) As Double
        If pattern Is Nothing Then Return other.OuterSegments(1)
        Dim index = If(firstDirection, 0, 2) + bend
        Return pattern.BendLines.Where(Function(line) line.BendIndex = index).
            Select(Function(line) line.Length).DefaultIfEmpty(other.OuterSegments(1)).Max()
    End Function

    Private Sub ShowTrayFlat()
        If trayOriginal.Checked AndAlso HasTraySource Then
            flatCanvas.DisplayPattern(If(pairedOriginal, traySource?.OriginalPattern), "Algne DXF", unknownDirection:=True)
        Else
            flatCanvas.DisplayPattern(trayPattern, "Arvutatud karbi laotus")
        End If
    End Sub
    Private Sub CheckTrayInMainWindow(problems As List(Of String))
        Dim testFile = Path.Combine(Path.GetTempPath(), "karp-" & Guid.NewGuid().ToString("N") & ".dxf")
        Dim originalSetup = CurrentSetupFromInputs()
        Try
            Dim drawing As New netDxf.DxfDocument
            Dim outline = {(25, 0), (110, 0), (110, 20), (150, 20), (150, 53), (110, 53),
                (110, 72), (25, 72), (25, 53), (0, 53), (0, 20), (25, 20)}
            drawing.Entities.Add(New netDxf.Entities.Polyline2D(outline.Select(Function(point) New netDxf.Vector2(point.Item1, point.Item2)), True))
            For Each fold In {(25, 20, 25, 53), (110, 20, 110, 53), (25, 20, 110, 20), (25, 53, 110, 53)}
                drawing.Entities.Add(New netDxf.Entities.Line(New netDxf.Vector2(fold.Item1, fold.Item2), New netDxf.Vector2(fold.Item3, fold.Item4)) With {.Color = netDxf.AciColor.Green})
            Next
            drawing.Save(testFile)
            ImportDrawing(testFile)
            If inputMode <> "tray" OrElse Not trayInputs.Visible OrElse flangeGrid.Visible OrElse currentView <> "3d" OrElse
                trayGrid.Rows.Count <> 2 OrElse trayPattern Is Nothing OrElse Not exportButton.Enabled Then
                problems.Add("Karbi sisend, vaated või salvestus ei ole Painde kontrolli põhiaknas.")
                Return
            End If
            AppTheme.CheckButtonLayout(Me)
            ShowView("flat")
            Application.DoEvents()
            flatCanvas.CheckBendClick(trayPattern.BendLines(3), 3)
            If trayGrid.CurrentCell?.RowIndex <> 1 OrElse trayGrid.CurrentCell?.ColumnIndex <> 5 OrElse flatCanvas.SelectedBend <> 3 Then
                problems.Add("Karbi laotus ei valinud PL2 teist painet.")
            End If
            ShowView("3d")
            trayOriginal.Checked = True
            If Not flatCanvas.Visible Then problems.Add("Karbi algse DXF-i vaade ei avanenud.")
            trayOriginal.Checked = False

            Dim oldWidth = trayPattern.Width, oldHeight = trayPattern.Height
            Dim added = CalculateTraySection(0, CurrentSetupFromInputs()).OuterSegments(1) + 10
            trayGrid.Rows(0).Cells(2).Value = Fmt(added)
            RecalculateNow()
            If trayPattern Is Nothing OrElse Math.Abs(trayPattern.Width - oldWidth - 10) > 0.02 OrElse Math.Abs(trayPattern.Height - oldHeight) > 0.02 Then
                problems.Add("Karbi muudetud PL1 ei jõudnud põhiakna laotusse.")
            End If

            trayGrid.Rows(0).Cells(2).Value = "vigane"
            RecalculateNow()
            If exportButton.Enabled OrElse trayPattern IsNot Nothing Then problems.Add("Vigase karbi korral jäi varasem eksport aktiivseks.")

            drawing.Entities.Add(New netDxf.Entities.Circle(New netDxf.Vector2(42, 30), 2))
            drawing.Entities.Add(New netDxf.Entities.Circle(New netDxf.Vector2(60, 38), 3))
            drawing.Save(testFile)
            ImportDrawing(testFile)
            If trayDrawing Is Nothing OrElse trayPattern.Holes.Count <> 2 OrElse
                Not trayResults.SelectMany(Function(section) section.Angles).SequenceEqual({90.0, 90.0, 90.0, 90.0}) Then
                problems.Add("Avadega DXF-karp ei avanenud nelja 90° paindega.")
                Return
            End If
            trayGrid.Rows(0).Cells(4).Value = "75"
            RecalculateNow()
            If trayResults(0).Angles(0) <> 75 OrElse Not exportButton.Enabled OrElse trayDrawing Is Nothing OrElse trayPattern.Holes.Count <> 2 Then
                problems.Add("Avadega DXF-karbi muudetud nurk ei jõudnud laotusse.")
            End If
            machineBox.SelectedItem = PressBrakeMachine.Xpert150Name
            materialBox.SelectedItem = bystronic.Material("S355MC")
            thicknessBox.Text = "3"
            dieBox.SelectedItem = dieBox.Items.OfType(Of DieChoice)().First(Function(choice) choice.Tool.OpeningWidth = 24)
            OpenTray(confirmReplacement:=False)
            ' 14.12.2026: Xpert 150 on simulatsioonis (PressBrakeMachine.SupportsSimulation), karp peab saama kokkupõrke kontrolli.
            If simPlan Is Nothing OrElse summaryReason.Text.Contains("kokkupõrkemudel puudub") Then
                problems.Add("Karbi kontroll: Xpert 150 karbil peab kokkupõrke simulatsioon jooksma (" & summaryReason.Text & ").")
            End If
            trayGrid.Rows(1).Cells(2).Value = "3200"
            RecalculateNow()
            If lastStatus.State <> BendCheckState.Blocked OrElse Not summaryReason.Text.Contains("3100 mm") OrElse pressButton.Enabled Then
                problems.Add("Karp kontrollib tegelikku paindepikkust ja blokeerib liiga pika painde pingi ekspordi.")
            End If
        Finally
            dirty = False
            SetInputMode("manual")
            machineBox.SelectedItem = originalSetup.Machine
            materialBox.SelectedItem = bystronic.Material(originalSetup.Material.Name)
            thicknessBox.Text = Fmt(originalSetup.Thickness)
            SelectTools(originalSetup.Die, originalSetup.Punch)
            ShowView("3d")
            RecalculateNow()
            If File.Exists(testFile) Then File.Delete(testFile)
        End Try
        If trayInputs.Visible OrElse Not flangeGrid.Visible OrElse trayPattern IsNot Nothing OrElse current Is Nothing Then
            problems.Add("Karbi vahetamisel käsitsi mõõtude vastu ei taastunud profiil.")
        End If
    End Sub
End Class
