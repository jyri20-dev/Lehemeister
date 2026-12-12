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

    Private Shared Function OperatorNote(notes As IEnumerable(Of String)) As String
        Return If(notes.FirstOrDefault(Function(note) note.Contains("Küsi operaatorilt üle", StringComparison.Ordinal)),
            notes.FirstOrDefault(Function(note) note.Contains("pikkus valitud pingil", StringComparison.Ordinal) OrElse
                note.Contains("üksikpikkused", StringComparison.Ordinal) OrElse note.Contains("Loendi andmed", StringComparison.Ordinal)))
    End Function

    Private Sub ShowPressFrame(frame As SimulationFrame, message As String, bend As Integer)
        Dim setup = CurrentSetupFromInputs()
        Dim span = CDbl(partWidthBox.Value)
        If inputMode = "tray" AndAlso trayResults.Length = 2 Then
            Dim isFirst = bend \ 2 = 0
            span = TraySpan(If(isFirst, trayResults(1), trayResults(0)), If(trayPattern, pairedOriginal), isFirst, bend Mod 2)
        ElseIf stepShop IsNot Nothing AndAlso bend >= 0 AndAlso bend < profileBendReferences.Count Then
            Dim stepBend = stepShop.Bends.FirstOrDefault(Function(item) item.Index = profileBendReferences(bend).BendIndex)
            If stepBend IsNot Nothing Then span = stepBend.WorkingSpan
        End If
        Dim key = (setup.Machine, setup.Punch.Name, setup.Die.Name, span)
        If Not key.Equals(simStockKey) Then
            simStockKey = key
            simUpper = toolInventory?.Assess(setup.Machine, "tempel", setup.Punch.Name, span)
            simLower = toolInventory?.Assess(setup.Machine, "matriits", setup.Die.Name, span)
        End If
        simCanvas.Display(frame, message, span, BendRules.Active.EffectiveLengthLimit(setup.Machine).GetValueOrDefault(span), simUpper, simLower,
                          setup.Punch.Name, setup.Die.Name)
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
