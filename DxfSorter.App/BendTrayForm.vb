Imports System.Drawing
Imports System.Globalization
Imports System.IO
Imports System.Windows.Forms
Imports DxfSorter.Bending
Imports DxfSorter.StepImport

Friend Class BendTrayForm
    Inherits Form

    Private ReadOnly setup As BendSetup
    Private ReadOnly verified As VerifiedBends
    Private ReadOnly source As FlatDxfProfile
    Private ReadOnly baseName As String
    Private ReadOnly flatPreview As New BendFlatCanvas With {.Dock = DockStyle.Fill}
    Private ReadOnly saveButton As New Button With {.Text = "Salvesta DXF…", .Tag = "primary", .AutoSize = True, .Enabled = False}
    Private savedPattern As FlatPattern
    Private ReadOnly sectionGrid As New DataGridView With {.Dock = DockStyle.Fill, .AllowUserToAddRows = False, .AllowUserToDeleteRows = False,
        .AllowUserToResizeRows = False, .RowHeadersVisible = False, .AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
        .EditMode = DataGridViewEditMode.EditOnEnter}
    Private ReadOnly preview As New Bend3DCanvas With {.Dock = DockStyle.Fill}
    Private ReadOnly dimensions As New Label With {.AutoSize = True}
    Private ReadOnly detail As New Label With {.AutoSize = True, .MaximumSize = New Size(680, 0), .Tag = "muted"}

    Public Sub New(setup As BendSetup, verified As VerifiedBends, primary As Double(), cross As Double(), Optional source As FlatDxfProfile = Nothing, Optional baseName As String = "karp")
        Me.setup = setup
        Me.verified = verified
        Me.source = source
        Me.baseName = baseName
        AppTheme.Initialize(Me)
        Text = "Karbi painded"
        Size = New Size(1050, 730)
        MinimumSize = New Size(750, 590)
        StartPosition = FormStartPosition.CenterParent
        Dim layout As New TableLayoutPanel With {.Dock = DockStyle.Fill, .Padding = New Padding(14), .ColumnCount = 1, .RowCount = 6}
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.Absolute, 115))
        layout.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.Controls.Add(New Label With {.Text = "Välismõõdud millimeetrites · Paine kraadides · Positiivne üles, negatiivne alla, 0 jätab külje sirgeks",
            .AutoSize = True, .MaximumSize = New Size(680, 0)}, 0, 0)
        For Each title In {"Suund", "Äär A (mm)", "Põhi (mm)", "Äär B (mm)", "Paine A (°)", "Paine B (°)"}
            sectionGrid.Columns.Add(New DataGridViewTextBoxColumn With {.HeaderText = title, .SortMode = DataGridViewColumnSortMode.NotSortable})
        Next
        sectionGrid.Columns(0).ReadOnly = True
        sectionGrid.Rows.Add("PL1", Fmt(primary(0)), Fmt(primary(1)), Fmt(primary(2)), "90", "90")
        sectionGrid.Rows.Add("PL2", Fmt(cross(0)), Fmt(cross(1)), Fmt(cross(2)), "90", "90")
        layout.Controls.Add(sectionGrid, 0, 1)
        If source Is Nothing Then
            layout.Controls.Add(preview, 0, 2)
        Else
            Dim views As New TabControl With {.Dock = DockStyle.Fill}
            Dim folded As New TabPage("Karbi 3D")
            folded.Controls.Add(preview)
            Dim calculated As New TabPage("Arvutatud laotus")
            calculated.Controls.Add(flatPreview)
            Dim original As New TabPage("Algne DXF")
            Dim flat As New BendFlatCanvas With {.Dock = DockStyle.Fill}
            flat.DisplayPattern(source.OriginalPattern, "Algne DXF", unknownDirection:=True)
            original.Controls.Add(flat)
            views.TabPages.Add(folded)
            views.TabPages.Add(calculated)
            views.TabPages.Add(original)
            layout.Controls.Add(views, 0, 2)
        End If
        layout.Controls.Add(dimensions, 0, 3)
        layout.Controls.Add(detail, 0, 4)
        Dim actions As New FlowLayoutPanel With {.Dock = DockStyle.Fill, .AutoSize = True, .FlowDirection = FlowDirection.RightToLeft}
        Dim done As New Button With {.Text = "Sulge", .AutoSize = True, .DialogResult = DialogResult.Cancel}
        actions.Controls.Add(done)
        If source IsNot Nothing Then actions.Controls.Add(saveButton)
        AddHandler saveButton.Click, Sub() SaveTray()
        layout.Controls.Add(actions, 0, 5)
        CancelButton = done
        Controls.Add(layout)
        AppTheme.Apply(Me)
        sectionGrid.Rows(0).Height = 30
        sectionGrid.Rows(1).Height = 30
        sectionGrid.SelectionMode = DataGridViewSelectionMode.CellSelect
        dimensions.Font = New Font(Font.FontFamily, 15, FontStyle.Bold)
        AddHandler sectionGrid.CellValueChanged, Sub() RefreshTray()
        RefreshTray()
    End Sub

    Private Shared Function Fmt(value As Double) As String
        Return value.ToString("0.##", CultureInfo.CurrentCulture)
    End Function

    Private Function ReadSection(index As Integer) As (Flanges As List(Of BendFlange), Turns As Double())
        Dim cells = sectionGrid.Rows(index).Cells
        Dim numbers(4) As Double
        For column = 1 To numbers.Length
            If Not BendInput.TryNumber(Convert.ToString(cells(column).Value, CultureInfo.CurrentCulture), numbers(column - 1)) Then
                Throw New FormatException("PL" & (index + 1).ToString() & " · " & sectionGrid.Columns(column).HeaderText & " vajab arvulist väärtust.")
            End If
        Next
        Dim turns = {numbers(3), numbers(4)}
        For Each turn In turns
            If turn <> 0 AndAlso (Math.Abs(turn) < 1 OrElse Math.Abs(turn) > 179) Then Throw New FormatException("Paine peab olema 0° või vahemikus 1…179° üles või alla.")
        Next
        Dim flanges As New List(Of BendFlange) From {New BendFlange With {.Length = numbers(0), .BendAngle = Math.Max(1, Math.Abs(turns(0))), .Up = turns(0) >= 0},
            New BendFlange With {.Length = numbers(1), .BendAngle = Math.Max(1, Math.Abs(turns(1))), .Up = turns(1) >= 0},
            New BendFlange With {.Length = numbers(2)}}
        Dim issue = BendCalculator.Validate(flanges, setup)
        If issue IsNot Nothing Then Throw New FormatException(issue)
        Return (flanges, turns)
    End Function

    Private Function CalculateSection(index As Integer) As FlatResult
        Dim section = ReadSection(index)
        Dim result = BendCalculator.Calculate(section.Flanges, DimensionMode.Outer, setup, verified)
        For n = 0 To section.Turns.Length - 1
            If section.Turns(n) <> 0 Then Continue For
            result.FlatLength += result.Bends(n).Deduction
            result.Angles(n) = 0
        Next
        Return result
    End Function

    Private Sub RefreshTray()
        savedPattern = Nothing
        saveButton.Enabled = False
        flatPreview.DisplayPattern(Nothing)
        Try
            Dim primary = CalculateSection(0), cross = CalculateSection(1)
            preview.Display(BendGeometry.BuildTrayMesh(primary, cross))
            dimensions.Text = "PL1  " & Fmt(primary.FlatLength) & " mm      PL2  " & Fmt(cross.FlatLength) & " mm"
            detail.Text = setup.Material.Name & " " & Fmt(setup.Thickness) & " mm · " & setup.Die.Name.Trim() & " / " & setup.Punch.Name.Trim() &
                Environment.NewLine & "Karbi 3D on mõõtudest arvutatud. Painutusjärjekorda ja nurkade kokkupõrget siin ei kontrollita."
            If source Is Nothing Then Return
            If source.AssumedMillimeters Then detail.Text &= Environment.NewLine & "DXF-is puudus ühik, kasutatud on millimeetreid."
            If primary.Angles.Concat(cross.Angles).Any(Function(angle) angle = 0) Then
                detail.Text &= Environment.NewLine & "Selle DXF-i nurgavabastused on nelja paindega karbile. Sirge külje korral eksporti ei pakuta."
                Return
            End If
            Try
                savedPattern = source.ResizeTrayPattern(primary, cross)
                flatPreview.DisplayPattern(savedPattern, "Arvutatud karbi laotus")
                saveButton.Enabled = True
            Catch ex As InvalidDataException
                detail.Text &= Environment.NewLine & ex.Message
            End Try
        Catch ex As FormatException
            preview.Display(Nothing)
            dimensions.Text = "PL1  —      PL2  —"
            detail.Text = ex.Message
        End Try
    End Sub

    Private Sub SaveTray()
        sectionGrid.EndEdit()
        RefreshTray()
        If savedPattern Is Nothing Then Return
        Try
            Using folder As New FolderBrowserDialog With {.Description = "Vali kaust karbi DXF-i jaoks", .UseDescriptionForTitle = True}
                If folder.ShowDialog(Me) <> DialogResult.OK Then Return
                Dim path = StepFlatExport.Export(savedPattern, folder.SelectedPath, baseName)
                MessageBox.Show(Me, "Salvestatud " & path, "Karbi painded", MessageBoxButtons.OK, MessageBoxIcon.Information)
            End Using
        Catch ex As Exception
            Diagnostics.ShowError(Me, "Karbi DXF-i salvestamine", ex)
        End Try
    End Sub
End Class
