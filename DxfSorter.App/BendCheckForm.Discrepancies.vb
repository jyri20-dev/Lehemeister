Imports System.Drawing
Imports System.Globalization
Imports System.IO
Imports System.Windows.Forms
Imports DxfSorter.Bending

' Seaded → „Kinnituste lahknevused tabelist…“: kinnitatud.csv seadistused, kus mõõdetud mahaarvamine erineb tabelist üle 0,3 mm painde
' kohta (VerifiedDiscrepancies). Ainult vaatamiseks; CSV salvestamine. Tabel = praegu laaditud tööriistaandmed ja pingi tabelid.
Partial Friend Class BendCheckForm

    Private Sub ShowVerifiedDiscrepancies()
        Try
            If verified Is Nothing OrElse bystronic Is Nothing Then Return
            Dim report = VerifiedDiscrepancies.Build(verified, bystronic)
            Using dialog As New Form With {.Text = "Kinnituste lahknevused tabelist", .StartPosition = FormStartPosition.CenterParent, .Size = New Size(1100, 520),
                                           .MinimizeBox = False, .ShowIcon = False}
                Dim heading As New Label With {.Dock = DockStyle.Top, .AutoSize = False, .Height = 44, .Padding = New Padding(8, 6, 8, 0),
                    .Text = verified.Records.Count.ToString(CultureInfo.CurrentCulture) & " kinnitust, " & report.Groups.Count.ToString(CultureInfo.CurrentCulture) &
                        " seadistust. Üle " & report.Limit.ToString("0.0", CultureInfo.CurrentCulture) & " mm painde kohta erineb " &
                        report.Discrepant.Count.ToString(CultureInfo.CurrentCulture) & " seadistust" &
                        If(report.Skipped.Count > 0, "; vahele jäi " & report.Skipped.Count.ToString(CultureInfo.CurrentCulture) & " rida (materjal puudub või vigane rida)", "") &
                        "." & Environment.NewLine & "Vahe = mõõdetud − tabel (mm painde kohta). Tabel = sama seadistus ilma kinnitusteta."}
                Dim grid As New DataGridView With {.Dock = DockStyle.Fill, .ReadOnly = True, .AllowUserToAddRows = False, .AllowUserToDeleteRows = False,
                    .RowHeadersVisible = False, .AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.AllCells, .SelectionMode = DataGridViewSelectionMode.FullRowSelect}
                For Each title In {"Pink", "Materjal", "t", "V", "Matriits r", "Tempel r", "Matriits", "Tempel", "Kinnitusi", "Üle piiri", "Mõõdetud", "Tabel", "Vahe", "Vahemik", "Tabeli allikas"}
                    grid.Columns.Add(title, title)
                Next
                For Each g In report.Discrepant
                    Dim diffs = g.Items.Select(Function(i) i.Difference).ToList()
                    grid.Rows.Add(If(g.Machine = "", PressBrakeMachine.Xpert320Name, g.Machine), g.Material, Fmt(g.Thickness), Fmt(g.DieWidth), Fmt(g.DieRadius), Fmt(g.PunchRadius),
                        g.DieName, g.PunchName, g.Items.Count, g.Over.Count, g.MeanMeasured.ToString("0.00", CultureInfo.CurrentCulture), g.MeanTable.ToString("0.00", CultureInfo.CurrentCulture),
                        g.MeanDifference.ToString("+0.00;-0.00;0.00", CultureInfo.CurrentCulture),
                        If(g.Items.Count > 1, diffs.Min().ToString("+0.00;-0.00;0.00", CultureInfo.CurrentCulture) & "…" & diffs.Max().ToString("+0.00;-0.00;0.00", CultureInfo.CurrentCulture), ""), g.Sources)
                Next
                Dim buttons As New FlowLayoutPanel With {.Dock = DockStyle.Bottom, .FlowDirection = FlowDirection.RightToLeft, .AutoSize = True, .Padding = New Padding(6)}
                Dim closeButton As New Button With {.Text = "Sulge", .AutoSize = True, .DialogResult = DialogResult.Cancel}
                Dim saveButton As New Button With {.Text = "Salvesta CSV…", .AutoSize = True, .Enabled = report.Discrepant.Count > 0}
                AddHandler saveButton.Click, Sub()
                                                 Using picker As New SaveFileDialog With {.Filter = UiMessage.DialogFilter("CSV (*.csv)|*.csv"), .FileName = "kinnituste_lahknevused.csv", .InitialDirectory = userFolder}
                                                     If picker.ShowDialog(dialog) = DialogResult.OK Then report.WriteCsv(picker.FileName)
                                                 End Using
                                             End Sub
                buttons.Controls.Add(closeButton) : buttons.Controls.Add(saveButton)
                dialog.CancelButton = closeButton
                dialog.Controls.Add(grid)
                dialog.Controls.Add(buttons)
                dialog.Controls.Add(heading)
                AppTheme.Apply(dialog)
                dialog.ShowDialog(Me)
            End Using
        Catch ex As Exception
            Diagnostics.ShowError(Me, "Kinnituste lahknevused", ex, Path.Combine(userFolder, VerifiedBends.FileName))
        End Try
    End Sub
End Class
