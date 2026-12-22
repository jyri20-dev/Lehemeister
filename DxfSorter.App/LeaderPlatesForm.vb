Imports System.Drawing
Imports System.Globalization
Imports System.IO
Imports System.Windows.Forms

' Viidetega ehitusjoonise plaadid (DxfSorter.LeaderPlateDrawing, nt "Terasleht 250x250 mm δ=12 mm"): tabelis valik, nimi ja kogus
' (kogus on hinnang sõlmede korduste järgi), salvestus lõike-DXF-idena paksuse kaustadesse. Sama loogika on veebis (Eraldaja.razor).
Friend Class LeaderPlatesForm
    Inherits Form

    Private ReadOnly plates As DxfSorter.LeaderPlateDrawing
    Private ReadOnly grid As New DataGridView With {.Dock = DockStyle.Fill, .AllowUserToAddRows = False, .AllowUserToDeleteRows = False,
        .AllowUserToResizeRows = False, .RowHeadersVisible = False, .AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill}
    Private ReadOnly folderBox As New TextBox With {.Width = 560}
    Private ReadOnly prefixBox As New TextBox With {.Width = 220}
    Private ReadOnly quantityBox As New CheckBox With {.Text = "Lisa failinimesse kogus (_4TK)", .AutoSize = True}
    Private ReadOnly note As New Label With {.AutoSize = True, .MaximumSize = New Size(1100, 0), .Tag = "muted"}

    Public Sub New(drawing As DxfSorter.LeaderPlateDrawing, folder As String, namePrefix As String, includeQuantity As Boolean)
        plates = drawing
        AppTheme.Initialize(Me)
        Text = "Viidetega plaadid — " & Path.GetFileName(drawing.SourceFile)
        Size = New Size(1240, 760)
        MinimumSize = New Size(900, 520)
        StartPosition = FormStartPosition.CenterParent
        folderBox.Text = folder
        prefixBox.Text = namePrefix
        quantityBox.Checked = includeQuantity

        Dim layout As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 5, .Padding = New Padding(18)}
        layout.RowStyles.Add(New RowStyle(SizeType.Absolute, 75))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.Controls.Add(AppTheme.Header("Viidetega plaadid", "Plaadid viidete järgi (Terasleht A×B mm δ=t). Kogus = plaate sõlmes × sõlme viited raamides: kontrolli enne salvestamist."), 0, 0)

        Dim options As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = True, .Dock = DockStyle.Top}
        Dim browse As New Button With {.Text = "Vali kaust…", .AutoSize = True}
        options.Controls.Add(New Label With {.Text = "Salvestuskaust", .AutoSize = True, .Margin = New Padding(3, 8, 3, 3)})
        options.Controls.Add(folderBox)
        options.Controls.Add(browse)
        options.Controls.Add(New Label With {.Text = "Eesliide", .AutoSize = True, .Margin = New Padding(12, 8, 3, 3)})
        options.Controls.Add(prefixBox)
        options.Controls.Add(quantityBox)
        layout.Controls.Add(options, 0, 1)

        grid.Columns.Add(New DataGridViewCheckBoxColumn With {.Name = "Include", .HeaderText = "Salvesta", .FillWeight = 30})
        grid.Columns.Add(New DataGridViewTextBoxColumn With {.Name = "Name", .HeaderText = "Nimi", .FillWeight = 70})
        grid.Columns.Add(New DataGridViewTextBoxColumn With {.Name = "Size", .HeaderText = "Mõõt (mm)", .ReadOnly = True, .FillWeight = 60})
        grid.Columns.Add(New DataGridViewTextBoxColumn With {.Name = "Thickness", .HeaderText = "Paksus", .ReadOnly = True, .FillWeight = 35})
        grid.Columns.Add(New DataGridViewTextBoxColumn With {.Name = "Material", .HeaderText = "Materjal", .ReadOnly = True, .FillWeight = 40})
        grid.Columns.Add(New DataGridViewTextBoxColumn With {.Name = "Quantity", .HeaderText = "Kogus (TK)", .FillWeight = 40})
        grid.Columns.Add(New DataGridViewTextBoxColumn With {.Name = "Holes", .HeaderText = "Avad", .ReadOnly = True, .FillWeight = 60})
        grid.Columns.Add(New DataGridViewTextBoxColumn With {.Name = "Notes", .HeaderText = "Kogus ja märkused", .ReadOnly = True, .FillWeight = 230})
        For Each plate In drawing.Plates
            Dim index = grid.Rows.Add(plate.Include, plate.Name, Fmt(plate.Width) & " × " & Fmt(plate.Height), Fmt(plate.Thickness), plate.Material,
                                      plate.Quantity.ToString(CultureInfo.InvariantCulture), HoleText(plate), plate.QuantityDetail & " " & String.Join(" ", plate.Notes))
            grid.Rows(index).Tag = plate
        Next
        layout.Controls.Add(grid, 0, 2)

        note.Text = String.Join(" ", drawing.Notes)
        layout.Controls.Add(note, 0, 3)

        Dim actions As New FlowLayoutPanel With {.AutoSize = True, .Anchor = AnchorStyles.Right, .WrapContents = False}
        Dim saveButton As New Button With {.Text = "Salvesta plaadid", .AutoSize = True, .Tag = "primary"}
        Dim closeButton As New Button With {.Text = "Sulge", .AutoSize = True, .DialogResult = DialogResult.Cancel}
        actions.Controls.Add(saveButton)
        actions.Controls.Add(closeButton)
        layout.Controls.Add(actions, 0, 4)
        CancelButton = closeButton
        Controls.Add(layout)
        AppTheme.Apply(Me)

        AddHandler browse.Click, Sub()
                                     Using dialog As New FolderBrowserDialog With {.SelectedPath = folderBox.Text}
                                         If dialog.ShowDialog(Me) = DialogResult.OK Then folderBox.Text = dialog.SelectedPath
                                     End Using
                                 End Sub
        AddHandler saveButton.Click, Sub() SavePlates()
    End Sub

    Private Shared Function Fmt(value As Double) As String
        Return value.ToString("0.##", CultureInfo.CurrentCulture)
    End Function

    Private Shared Function HoleText(plate As DxfSorter.LeaderPlate) As String
        If plate.Holes.Count = 0 Then Return If(plate.FromView, "–", "? (pealtvaadet pole)")
        Return String.Join(", ", plate.Holes.GroupBy(Function(h) Math.Round(h.Diameter, 1)).Select(Function(g) g.Count().ToString(CultureInfo.InvariantCulture) & "× ⌀" & Fmt(g.Key)))
    End Function

    Private Sub SavePlates()
        grid.EndEdit()
        If folderBox.Text.Trim() = "" Then
            UiMessage.Show(Me, "Vali kõigepealt salvestuskaust.", "Viidetega plaadid", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        For Each row As DataGridViewRow In grid.Rows
            Dim plate = DirectCast(row.Tag, DxfSorter.LeaderPlate)
            plate.Include = row.Cells("Include").Value IsNot Nothing AndAlso CBool(row.Cells("Include").Value)
            plate.Name = Convert.ToString(row.Cells("Name").Value, CultureInfo.InvariantCulture).Trim()
            Dim quantity As Integer
            If Not Integer.TryParse(Convert.ToString(row.Cells("Quantity").Value, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, quantity) OrElse quantity < 1 Then
                UiMessage.Show(Me, "Plaadi " & plate.Name & " kogus peab olema täisarv vähemalt 1.", "Viidetega plaadid", MessageBoxButtons.OK, MessageBoxIcon.Warning)
                Return
            End If
            plate.Quantity = quantity
        Next
        Dim folder = folderBox.Text.Trim(), namePrefix = prefixBox.Text, includeQuantity = quantityBox.Checked
        Try
            Dim written = plates.Export(folder, namePrefix, includeQuantity)
            Diagnostics.EventInfo("Viidetega plaatide salvestamine", "Kaust=" & folder & Environment.NewLine & String.Join(Environment.NewLine, written), plates.SourceFile)
            ' 1.13.76: teade põhiaknas (see aken sulgub kohe).
            UiToast.NotifyFolder(If(Owner, DirectCast(Me, Control)), "Salvestatud " & written.Count.ToString(CultureInfo.InvariantCulture) & " plaati kausta " & folder & ".", folder)
            DialogResult = DialogResult.OK
            Close()
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is UnauthorizedAccessException
            Diagnostics.ShowError(Me, "Plaatide salvestamine ebaõnnestus", ex, plates.SourceFile)
        End Try
    End Sub
End Class
