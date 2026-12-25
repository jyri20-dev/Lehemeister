Imports System.Drawing
Imports System.Windows.Forms
Imports DxfSorter.Bending
Imports DxfSorter.StepImport

Partial Friend Class BendCheckForm
    Private ReadOnly selectedBendLabel As New Label With {.AutoSize = True, .Dock = DockStyle.Fill, .Tag = "card",
        .Padding = New Padding(10, 5, 10, 5), .Margin = New Padding(3, 5, 3, 0), .Visible = False}
    Private profileBendReferences As New List(Of (BendIndex As Integer, SourceStep As Integer))
    Private trayResults As FlatResult() = Array.Empty(Of FlatResult)()

    Private Function ProfileBendRow(line As FlatBendLine) As Integer
        Return profileBendReferences.FindIndex(Function(item) item.BendIndex = line.BendIndex AndAlso
            (line.SourceStepNumber = 0 OrElse item.SourceStep = line.SourceStepNumber))
    End Function

    Private Sub HighlightCurrent()
        If inputMode = "tray" Then
            Dim cell = trayGrid.CurrentCell
            ShowBendSelection(If(cell Is Nothing, -1, 2 * cell.RowIndex + If(cell.ColumnIndex = 3 OrElse cell.ColumnIndex = 5, 1, 0)))
            Return
        End If
        If stepModel IsNot Nothing AndAlso Not stepIsProfile Then
            ShowBendSelection(If(protocolGrid.CurrentCell?.RowIndex, -1))
            Return
        End If
        Dim index = If(flangeGrid.CurrentCell Is Nothing, -1, flangeGrid.CurrentCell.RowIndex)
        ShowBendSelection(Math.Min(index, flangeGrid.Rows.Count - 2))
    End Sub

    Private Sub SelectRow(rowIndex As Integer)
        If rowIndex < 0 Then Return
        If inputMode = "tray" AndAlso rowIndex < 2 * trayGrid.Rows.Count Then
            trayGrid.CurrentCell = trayGrid.Rows(rowIndex \ 2).Cells(4 + rowIndex Mod 2)
        ElseIf stepModel IsNot Nothing AndAlso Not stepIsProfile AndAlso rowIndex < protocolGrid.Rows.Count Then
            protocolGrid.CurrentCell = protocolGrid.Rows(rowIndex).Cells(0)
        ElseIf flangeGrid.Visible AndAlso rowIndex < flangeGrid.Rows.Count Then
            flangeGrid.CurrentCell = flangeGrid.Rows(rowIndex).Cells("Pikkus")
        End If
        ShowBendSelection(rowIndex)
    End Sub

    Private Sub ShowBendSelection(index As Integer)
        canvas3D.Highlight(index)
        flatCanvas.Highlight(index)
        Dim text = ""
        If index >= 0 Then
            If inputMode = "tray" AndAlso index \ 2 < trayResults.Length Then
                Dim section = trayResults(index \ 2), bend = index Mod 2
                If section.Angles(bend) > 0 Then text = BendSelectionText(index, section.Angles(bend), section.Ups(bend), RadiusPairText(section.RadiusAt(bend), section.Thickness),
                    section.Bends(bend).Deduction, BendCalculator.SourceText(section.Bends(bend).Source))
            ElseIf current IsNot Nothing AndAlso index < current.BendCount Then
                text = BendSelectionText(index, current.Angles(index), current.Ups(index), RadiusPairText(current.RadiusAt(index), current.Thickness),
                    current.Bends(index).Deduction, BendCalculator.SourceText(current.Bends(index).Source))
            ElseIf stepShop IsNot Nothing AndAlso Not stepIsProfile AndAlso index < stepShop.Bends.Count Then
                Dim bend = stepShop.Bends(index)
                text = BendSelectionText(index, bend.Angle, bend.Up, "STEP " & RadiusPairText(bend.Radius, stepModel.Thickness), bend.Deduction, bend.Source)
                Dim toolRadius = StepToolRadius(bend, currentSetup)
                If Double.IsFinite(toolRadius) Then text &= "  ·  " & If(bend.Steps > 1, "Tööriistasamm ", "Tööriistaga ") & RadiusPairText(toolRadius, currentSetup.Thickness)
                If bend.Steps > 1 Then text &= "  ·  " & bend.Steps.ToString() & " sammu à " & Fmt(bend.Angle / bend.Steps) &
                    "°  ·  vahe " & Fmt(bend.StepPitch) & " / toetus ≥ " & Fmt(bend.MinimumStepPitch) & " mm"
            End If
        End If
        selectedBendLabel.Text = text
        selectedBendLabel.Visible = text.Length > 0 AndAlso Not tightView AndAlso currentView <> "sketch"
    End Sub

    Private Shared Function BendSelectionText(index As Integer, angle As Double, up As Boolean, radii As String, deduction As Double, source As String) As String
        Return "P" & (index + 1).ToString() & "  " & If(up, "↑ üles", "↓ alla") & " " & Fmt(angle) & "°" &
            "  ·  " & radii &
            If(Double.IsFinite(deduction), "  ·  Mahaarvamine " & Fmt(deduction) & " mm", "") & If(String.IsNullOrEmpty(source), "", "  ·  " & source)
    End Function
End Class
