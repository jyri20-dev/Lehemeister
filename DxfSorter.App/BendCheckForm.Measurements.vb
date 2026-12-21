Imports System.IO
Imports System.Windows.Forms
Imports DxfSorter.Bending

Partial Friend Class BendCheckForm

    Private Sub ImportWorkshopMeasurements(fromClipboard As Boolean)
        Try
            Dim setup = CurrentSetupFromInputs()
            Dim problem = BendCalculator.Validate({50.0, 50.0}, setup)
            If problem IsNot Nothing OrElse String.IsNullOrWhiteSpace(setup.Machine) Then
                UiMessage.Show(Me, If(problem, "Vali pink, millel mõõtmised tehti."), "Operaatori PL-id", MessageBoxButtons.OK, MessageBoxIcon.Information)
                Return
            End If
            Dim source As WorkshopMeasurements
            If fromClipboard Then
                source = WorkshopMeasurements.FromText(Clipboard.GetText(), setup, Date.Today)
            Else
                Using picker As New OpenFileDialog With {.Title = UiMessage.DialogTitle("Vali operaatori kinnitatud pinnalaotuste CSV"),
                    .Filter = UiMessage.DialogFilter("Operaatori mõõtmised (*.csv)|*.csv"), .CheckFileExists = True}
                    If picker.ShowDialog(Me) <> DialogResult.OK Then Return
                    source = New WorkshopMeasurements(picker.FileName, setup, Date.Today)
                End Using
            End If
            Dim notes As String = If(source.OtherSetups = 0, "",
                source.OtherSetups.ToString() & " rida kuulub teise seadistuse juurde. Nende lisamiseks vali vastav seadistus ja korda importi.")
            If source.Problems.Count > 0 Then notes = String.Join(Environment.NewLine, source.Problems.Prepend(notes))
            If source.Records.Count = 0 Then
                UiMessage.Show(Me, "Valitud seadistusele ei leitud sobivaid ridu." & Environment.NewLine & notes,
                                "Operaatori PL-id", MessageBoxButtons.OK, MessageBoxIcon.Information)
                Return
            End If
            If Not ConfirmWorkshopMeasurements(source, setup, notes) Then Return
            Dim target = Path.Combine(userFolder, VerifiedBends.FileName)
            Dim imported = VerifiedBends.ImportMeasurements(target, source.Records)
            verified = VerifiedBends.Load(target)
            UpdateDataSources()
            RecalculateNow()
            UiMessage.Show(Me, If(imported = 0, "Need mõõtmised on juba andmefailis.",
                "Lisati " & imported.ToString() & " kinnitatud pinnalaotust."), "Operaatori PL-id", MessageBoxButtons.OK, MessageBoxIcon.Information)
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is InvalidDataException OrElse
            TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is System.Runtime.InteropServices.ExternalException
            Diagnostics.ShowError(Me, "Operaatori pinnalaotuste import", ex)
        End Try
    End Sub

    Private Function ConfirmWorkshopMeasurements(source As WorkshopMeasurements, setup As BendSetup, notes As String) As Boolean
        Dim rows As New List(Of String) From {
            setup.Machine & " · " & setup.Material.Name & " " & Fmt(setup.Thickness) & " mm",
            setup.Die.Name & " / " & setup.Punch.Name,
            "Kinnita, et jooniste mõõtmised tehti selle pingi ja nende tööriistadega.", ""}
        For Each measurement In source.Records
            Dim flanges = measurement.Segments.Select(Function(length, i) New BendFlange With {.Length = length,
                .BendAngle = If(i < measurement.Angles.Length, Math.Abs(measurement.Angles(i)), 90),
                .Up = i >= measurement.Angles.Length OrElse measurement.Angles(i) > 0}).ToList()
            Dim baseline = BendCalculator.Calculate(flanges, DimensionMode.Outer, setup)
            rows.Add(String.Join(" + ", measurement.Segments.Select(AddressOf Fmt)) & " mm | " &
                String.Join(" / ", measurement.Angles.Select(AddressOf Fmt)) & "° | PL " & Fmt(measurement.FlatLength) &
                " mm (programmis " & Fmt(baseline.FlatLength) & " mm)")
            If measurement.Note <> "" Then rows.Add(measurement.Note)
        Next
        If notes.Trim() <> "" Then rows.AddRange({"", notes})
        Using dialog As New Form With {.Text = "Kinnita operaatori PL-id", .StartPosition = FormStartPosition.CenterParent,
            .ClientSize = New System.Drawing.Size(660, 350), .MinimizeBox = False, .MaximizeBox = False}
            AppTheme.Initialize(dialog)
            Dim layout As New TableLayoutPanel With {.Dock = DockStyle.Fill, .RowCount = 2, .ColumnCount = 1, .Padding = New Padding(12)}
            layout.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
            layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
            layout.Controls.Add(New TextBox With {.Dock = DockStyle.Fill, .Multiline = True, .ReadOnly = True,
                .ScrollBars = ScrollBars.Vertical, .Text = String.Join(Environment.NewLine, rows)}, 0, 0)
            Dim addButton As New Button With {.Text = "Lisa kinnitused", .AutoSize = True, .DialogResult = DialogResult.OK, .Tag = "primary"}
            Dim cancelButton As New Button With {.Text = "Loobu", .AutoSize = True, .DialogResult = DialogResult.Cancel}
            Dim actions As New FlowLayoutPanel With {.AutoSize = True, .Dock = DockStyle.Fill}
            actions.Controls.AddRange({addButton, cancelButton})
            layout.Controls.Add(actions, 0, 1)
            dialog.Controls.Add(layout)
            dialog.CancelButton = cancelButton
            AppTheme.Apply(dialog)
            Return dialog.ShowDialog(Me) = DialogResult.OK
        End Using
    End Function
End Class
