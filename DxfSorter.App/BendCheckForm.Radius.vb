Imports System.Drawing
Imports System.Windows.Forms
Imports DxfSorter.Bending

Partial Friend Class BendCheckForm
    Private ReadOnly chooseToolsButton As New Button With {.Text = "Vali tööriistad…", .AutoSize = True}

    Private Sub SelectTools(die As DieTool, punch As PunchTool)
        Dim lower = dieBox.Items.OfType(Of DieChoice)().FirstOrDefault(Function(choice) choice.Tool Is die)
        If lower IsNot Nothing Then dieBox.SelectedItem = lower
        ' Matriitsi vahetus täidab templite loendi uuesti.
        Dim upper = punchBox.Items.OfType(Of PunchChoice)().FirstOrDefault(Function(choice) choice.Tool Is punch)
        If upper IsNot Nothing Then punchBox.SelectedItem = upper
    End Sub

    Private Function FirstToolBendAngle() As Double
        If inputMode = "tray" Then
            Return trayResults.SelectMany(Function(section) section.Angles).Where(Function(angle) angle > 0).DefaultIfEmpty(90).First()
        End If
        Return If(current IsNot Nothing AndAlso current.Angles.Length > 0, current.Angles(0), 90.0)
    End Function

    Private Function FindToolsForRadius(target As Double, selected As BendSetup) As (Pair As RadiusChoice, Complete As Boolean)
        For Each choice In BendAdvisor.RadiusChoices(bystronic, selected.Material, selected.Thickness, target, selected.Die, selected.Punch,
                                                      selected.Machine, rankByExactDistance:=True, bendAngle:=FirstToolBendAngle())
            Dim candidate As New BendSetup With {.Material = selected.Material, .Thickness = selected.Thickness, .Machine = selected.Machine,
                .Die = choice.Die, .Punch = choice.Punch}
            Dim outcome = CheckAlternative(candidate)
            If outcome.HasValue Then Return (choice, outcome.Value)
        Next
        Return (Nothing, False)
    End Function

    Private Sub ChooseProductionTools()
        If inputMode = "sketch" Then
            MessageBox.Show(Me, "Kanna visand enne tööriistade valimist paindetabelisse.", "Vali tööriistad", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        If inputMode = "tray" Then
            If Not trayGrid.EndEdit() Then Return
        ElseIf Not flangeGrid.EndEdit() Then
            Return
        End If
        RecalculateNow()
        If bystronic Is Nothing OrElse lastStatus Is Nothing OrElse lastStatus.State = BendCheckState.NoInput Then
            MessageBox.Show(Me, "Enne tööriistade valimist paranda põhiaknas märgitud sisend.", "Vali tööriistad", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If

        Dim setup = CurrentSetupFromInputs()
        Dim chosen As RadiusChoice = Nothing
        Dim target As Double
        Using dialog As New Form With {.Text = "Vali tööriistad raadiuse järgi", .StartPosition = FormStartPosition.CenterParent,
            .FormBorderStyle = FormBorderStyle.FixedDialog, .ClientSize = New Size(590, 290), .MinimizeBox = False, .MaximizeBox = False}
            AppTheme.Initialize(dialog)
            Dim radiusBox As New TextBox With {.Width = 100, .AccessibleName = "Soovitud siseraadius millimeetrites"}
            Dim angle = FirstToolBendAngle()
            Dim guess = BendAdvisor.RadiusOf(setup.Material, setup.Thickness, setup.Die, setup.Punch, setup.Machine, angle)
            If Double.IsFinite(guess) Then radiusBox.Text = Fmt(guess)
            Dim result As New Label With {.AutoSize = True, .MaximumSize = New Size(550, 0), .Margin = New Padding(4, 8, 4, 6)}
            Dim findButton As New Button With {.Text = "Leia lähim paar", .AutoSize = True}
            Dim useButton As New Button With {.Text = "Kasuta paari", .AutoSize = True, .Tag = "primary", .Enabled = False, .DialogResult = DialogResult.OK}
            Dim cancel As New Button With {.Text = "Loobu", .AutoSize = True, .DialogResult = DialogResult.Cancel}
            Dim actions As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False}
            actions.Controls.Add(findButton)
            actions.Controls.Add(useButton)
            actions.Controls.Add(cancel)
            Dim panel As New FlowLayoutPanel With {.Dock = DockStyle.Fill, .FlowDirection = FlowDirection.TopDown, .WrapContents = False, .Padding = New Padding(12)}
            panel.Controls.Add(New Label With {.Text = setup.Machine & " · " & setup.Material.Name & " " & Fmt(setup.Thickness) & " mm", .AutoSize = True, .Tag = "muted"})
            panel.Controls.Add(Row("Soovitud R (mm), paine " & Fmt(angle) & "°", radiusBox))
            If stepModel IsNot Nothing Then
                panel.Controls.Add(New Label With {.Text = "Raadius kehtib ühe tööriistapainde kohta. STEP-i mudeli raadius jääb samaks.",
                    .AutoSize = True, .MaximumSize = New Size(550, 0), .Tag = "muted"})
            End If
            panel.Controls.Add(actions)
            panel.Controls.Add(result)
            dialog.Controls.Add(panel)
            dialog.AcceptButton = findButton
            dialog.CancelButton = cancel
            AddHandler radiusBox.TextChanged, Sub()
                                                  chosen = Nothing
                                                  result.Text = ""
                                                  useButton.Enabled = False
                                                  dialog.AcceptButton = findButton
                                              End Sub
            AddHandler findButton.Click, Sub()
                                             If Not BendInput.TryNumber(radiusBox.Text, target) OrElse Not (target > 0) Then
                                                 result.Text = "Sisesta nullist suurem raadius millimeetrites."
                                                 radiusBox.Focus()
                                                 Return
                                             End If
                                             dialog.Cursor = Cursors.WaitCursor
                                             findButton.Enabled = False
                                             Try
                                                 result.Text = "Kontrollin tööriistapaare…"
                                                 result.Update()
                                                 Dim match = FindToolsForRadius(target, setup)
                                                 chosen = match.Pair
                                                 If chosen Is Nothing Then
                                                     result.Text = If(lastStatus.State = BendCheckState.Blocked, lastStatus.Detail & Environment.NewLine, "") &
                                                         "Valitud pingi ja detaili jaoks ei leitud kontrollitud piiridesse jäävat paari."
                                                     Return
                                                 End If
                                                 result.Text = chosen.Die.Name.Trim() & " / " & chosen.Punch.Name.Trim() & Environment.NewLine &
                                                     "Arvutuslik R " & Fmt(chosen.Radius) & " mm · erinevus " & Fmt(Math.Abs(chosen.Radius - target)) & " mm" &
                                                     Environment.NewLine & If(match.Complete, "Pingi ja tööriista piirid ning simulatsioon on läbitud.",
                                                         "Teadaolevad piirid sobivad. Osa kontrolle vajab kinnitamist.")
                                                 useButton.Enabled = True
                                                 dialog.AcceptButton = useButton
                                             Catch ex As Exception
                                                 Diagnostics.ShowError(dialog, "Tööriistapaari otsimine", ex)
                                                 result.Text = "Tööriistapaari otsing ebaõnnestus."
                                             Finally
                                                 findButton.Enabled = True
                                                 dialog.Cursor = Cursors.Default
                                             End Try
                                         End Sub
            AppTheme.Apply(dialog)
            dialog.ActiveControl = radiusBox
            radiusBox.SelectAll()
            If dialog.ShowDialog(Me) <> DialogResult.OK OrElse chosen Is Nothing Then Return
        End Using
        SelectTools(chosen.Die, chosen.Punch)
        RecalculateNow()
        summaryTools.Text &= Environment.NewLine & "Soovitud R " & Fmt(target) & " mm · tööriistapainde arvutuslik R " & Fmt(chosen.Radius) & " mm"
    End Sub
End Class
