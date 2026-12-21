Imports System.Drawing
Imports System.Globalization
Imports System.IO
Imports System.Windows.Forms
Imports DxfSorter.Bending

Friend Class PressSettingsForm
    Inherits Form

    Private ReadOnly folder As String
    Private ReadOnly initial As BendSetup
    Private ReadOnly defaultData As BystronicData
    Private ReadOnly xpert320Data As BystronicData
    Private ReadOnly machineList As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = 270, .AccessibleName = "Painutuspink"}
    Private ReadOnly machineName As New TextBox With {.Width = 220}
    Private ReadOnly manufacturer As New TextBox With {.Width = 220}
    Private ReadOnly forceLimit As New TextBox With {.Width = 120}
    Private ReadOnly workingLength As New TextBox With {.Width = 120}
    Private ReadOnly table As New DataGridView With {.Dock = DockStyle.Fill, .AllowUserToAddRows = False, .AllowUserToDeleteRows = False,
        .AllowUserToResizeRows = False, .RowHeadersVisible = False, .AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill}
    Private ReadOnly importBySoft As New Button With {.Text = "Lisa BySofti lähteread", .AutoSize = True}
    Private ReadOnly restoreRows As New Button With {.Text = "Taasta algsed read", .AutoSize = True}
    Private ReadOnly note As New Label With {.AutoSize = True, .Tag = "muted", .MaximumSize = New Size(780, 0)}
    Private ReadOnly stableNames As HashSet(Of String)
    Private currentIndex As Integer = -1
    Private loading As Boolean

    Public ReadOnly Property Settings As PressSettings
    Public Property BackupPath As String

    Public Sub New(folder As String, settings As PressSettings, initial As BendSetup,
                   Optional defaultData As BystronicData = Nothing, Optional xpert320Data As BystronicData = Nothing)
        Me.folder = folder
        Me.Settings = settings
        Me.initial = initial
        Me.defaultData = defaultData
        Me.xpert320Data = xpert320Data
        stableNames = New HashSet(Of String)(settings.Machines.Select(Function(profile) profile.Name), StringComparer.OrdinalIgnoreCase)

        AppTheme.Initialize(Me)
        Text = "Painutuse seaded"
        StartPosition = FormStartPosition.CenterParent
        Size = New Size(960, 670)
        MinimumSize = New Size(710, 480)

        Dim layout As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 3, .Padding = New Padding(14)}
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        Dim header As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False, .Dock = DockStyle.Fill}
        Dim addMachine As New Button With {.Text = "Lisa pink", .AutoSize = True}
        header.Controls.Add(machineList)
        header.Controls.Add(addMachine)
        layout.Controls.Add(header, 0, 0)

        Dim tabs As New TabControl With {.Dock = DockStyle.Fill}
        Dim machineTab As New TabPage("Pingi andmed")
        Dim fields As New FlowLayoutPanel With {.FlowDirection = FlowDirection.TopDown, .WrapContents = False, .Dock = DockStyle.Fill, .Padding = New Padding(12)}
        fields.Controls.Add(Field("Tootja", manufacturer))
        fields.Controls.Add(Field("Pingi nimi", machineName))
        fields.Controls.Add(Field("Jõupiir (t)", forceLimit))
        fields.Controls.Add(Field("Tööpikkus (mm)", workingLength))
        fields.Controls.Add(New Label With {.Text = "Kui tööpikkus on teadmata, jäta lahter tühjaks.", .AutoSize = True, .Tag = "muted"})
        machineTab.Controls.Add(fields)

        Dim tableTab As New TabPage("Pingi paindetabel")
        Dim tableLayout As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 3, .Padding = New Padding(8)}
        tableLayout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        tableLayout.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        tableLayout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        tableLayout.Controls.Add(note, 0, 0)
        For Each caption In {"Materjal", "Paksus (mm)", "V-ava (mm)", "Matriitsi R (mm)", "Templi R (mm)", "Paine (°)", "Mahaarvamine (mm)"}
            table.Columns.Add(New DataGridViewTextBoxColumn With {.HeaderText = caption, .SortMode = DataGridViewColumnSortMode.NotSortable})
        Next
        ' Allikas on ainult näitamiseks: käsitsi lisatud rida käib arvutuses kõigest muust üle, seega peab see tabelis näha olema.
        table.Columns.Add(New DataGridViewTextBoxColumn With {.HeaderText = "Allikas", .SortMode = DataGridViewColumnSortMode.NotSortable, .ReadOnly = True})
        tableLayout.Controls.Add(table, 0, 1)
        Dim rowActions As New FlowLayoutPanel With {.AutoSize = True, .Dock = DockStyle.Fill}
        Dim add As New Button With {.Text = "Lisa rida", .AutoSize = True}
        Dim remove As New Button With {.Text = "Eemalda rida", .AutoSize = True}
        rowActions.Controls.Add(add)
        rowActions.Controls.Add(remove)
        rowActions.Controls.Add(importBySoft)
        rowActions.Controls.Add(restoreRows)
        AddHandler importBySoft.Click, Sub() CopyReferenceRows()
        AddHandler restoreRows.Click, Sub() RestoreBuiltIn()
        tableLayout.Controls.Add(rowActions, 0, 2)
        tableTab.Controls.Add(tableLayout)
        tabs.TabPages.Add(machineTab)
        tabs.TabPages.Add(tableTab)
        layout.Controls.Add(tabs, 0, 1)

        Dim actions As New FlowLayoutPanel With {.AutoSize = True, .Dock = DockStyle.Fill}
        Dim save As New Button With {.Text = "Salvesta", .AutoSize = True, .Tag = "primary"}
        Dim restore As New Button With {.Text = "Ava varukoopia…", .AutoSize = True}
        Dim cancel As New Button With {.Text = "Loobu", .AutoSize = True, .DialogResult = DialogResult.Cancel}
        actions.Controls.Add(save)
        actions.Controls.Add(restore)
        actions.Controls.Add(cancel)
        layout.Controls.Add(actions, 0, 2)
        Controls.Add(layout)
        CancelButton = cancel
        AppTheme.Apply(Me)
        table.SelectionMode = DataGridViewSelectionMode.CellSelect
        table.EditMode = DataGridViewEditMode.EditOnEnter

        AddHandler machineList.SelectedIndexChanged, Sub() ChangeMachine()
        AddHandler addMachine.Click, Sub()
                                         If Not CommitCurrent() Then Return
                                         Settings.Machines.Add(New PressProfile)
                                         FillMachineList(Settings.Machines.Count - 1)
                                         tabs.SelectedTab = machineTab
                                         manufacturer.Focus()
                                     End Sub
        AddHandler add.Click, Sub()
                                  Dim index = table.Rows.Add(If(initial.Material?.Name, ""), Number(initial.Thickness),
                                      If(initial.Die Is Nothing, "", Number(initial.Die.OpeningWidth)),
                                      If(initial.Die Is Nothing, "", Number(initial.Die.OpeningRadius)),
                                      If(initial.Punch Is Nothing, "", Number(initial.Punch.Radius)), "90", "", "käsitsi")
                                  table.CurrentCell = table.Rows(index).Cells(6)
                                  table.Focus()
                              End Sub
        AddHandler remove.Click, Sub()
                                     If table.CurrentRow IsNot Nothing Then table.Rows.Remove(table.CurrentRow)
                                 End Sub
        AddHandler save.Click, Sub() SaveSettings()
        AddHandler restore.Click, Sub() OpenBackup()
        Dim chosen = settings.Find(initial.Machine)
        FillMachineList(Math.Max(0, settings.Machines.IndexOf(chosen)))
    End Sub

    Private Shared Function Field(label As String, input As Control) As Control
        Dim line As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False}
        line.Controls.Add(New Label With {.Text = label, .Width = 140, .Margin = New Padding(3, 5, 3, 0)})
        input.AccessibleName = label
        line.Controls.Add(input)
        Return line
    End Function

    Private Shared Function Number(value As Double) As String
        Return If(Double.IsFinite(value), value.ToString(CultureInfo.CurrentCulture), "")
    End Function

    Private Shared Function MachineCaption(profile As PressProfile) As String
        If profile.Name.Trim() = "" Then Return "Uus pink"
        Return profile.Manufacturer & " · " & profile.Name
    End Function

    Private Sub FillMachineList(index As Integer)
        loading = True
        Try
            machineList.Items.Clear()
            For Each profile In Settings.Machines
                machineList.Items.Add(MachineCaption(profile))
            Next
            machineList.SelectedIndex = index
            LoadMachine(index)
        Finally
            loading = False
        End Try
    End Sub

    Private Sub LoadMachine(index As Integer)
        currentIndex = index
        Dim profile = Settings.Machines(index)
        manufacturer.Text = profile.Manufacturer
        machineName.Text = profile.Name
        machineName.ReadOnly = stableNames.Contains(profile.Name)
        forceLimit.Text = If(profile.ForceTons > 0, Number(profile.ForceTons), "")
        workingLength.Text = If(profile.WorkingLengthMm.HasValue, Number(profile.WorkingLengthMm.GetValueOrDefault()), "")
        note.Text = "Sisesta paindenurk sirgest, 90° tähendab täisnurka. " &
            If(profile.UsesBySoft, "Puuduva rea korral kasutatakse BySofti andmeid.", "Puuduva rea korral kuvatakse arvutuslik hinnang.")
        importBySoft.Visible = profile.UsesBySoft AndAlso ReferenceMaterial(profile) IsNot Nothing AndAlso initial.Thickness > 0
        FillTable(profile)
    End Sub

    Private Sub FillTable(profile As PressProfile)
        table.Rows.Clear()
        For Each entry In profile.Table
            Dim rowIndex = table.Rows.Add(entry.Material, Number(entry.Thickness), Number(entry.DieWidth), Number(entry.DieRadius),
                Number(entry.PunchRadius), Number(entry.Angle), Number(entry.Deduction), RowSource(entry))
            table.Rows(rowIndex).Tag = entry
        Next
    End Sub

    Private Shared Function RowSource(entry As PressTable.Row) As String
        If entry.IsCustom Then Return "käsitsi"
        Return If(entry.Kind, "")
    End Function

    ' Kui pingi tabelisse on sattunud vigaseid käsitsi lisatud ridu, saab tabeli korraga algseisu tagasi viia.
    ' Tabel läheb kettale alles salvestamisel ja eelmisest seisust jääb varukoopia.
    Private Sub RestoreBuiltIn()
        If currentIndex < 0 Then Return
        table.CancelEdit()
        Dim profile = Settings.Machines(currentIndex)
        Dim custom = profile.CustomRowCount()
        Dim question = "Kas asendan pingi " & MachineCaption(profile) & " paindetabeli algsete ridadega?" & Environment.NewLine &
            "Eemaldatakse " & custom.ToString(CultureInfo.CurrentCulture) & " käsitsi lisatud, käsitsi muudetud või BySoftist kopeeritud rida." & Environment.NewLine &
            "Aknas tehtud salvestamata muudatused lähevad samuti kaotsi. Muudatus jõustub pärast salvestamist."
        If UiMessage.Show(Me, question, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) <> DialogResult.Yes Then Return
        profile.RestoreBuiltInRows()
        FillTable(profile)
    End Sub

    Private Sub ChangeMachine()
        If loading OrElse machineList.SelectedIndex < 0 Then Return
        Dim requested = machineList.SelectedIndex
        If CommitCurrent() Then
            FillMachineList(requested)
        Else
            loading = True
            machineList.SelectedIndex = currentIndex
            loading = False
        End If
    End Sub

    Private Function CommitCurrent() As Boolean
        If currentIndex < 0 Then Return True
        If Not table.EndEdit() Then Return False
        Try
            Dim entries As New List(Of PressTable.Row)
            For Each gridRow As DataGridViewRow In table.Rows
                Dim values(5) As Double
                For i = 0 To values.Length - 1
                    values(i) = RequiredNumber(Convert.ToString(gridRow.Cells(i + 1).Value),
                        "Rida " & (gridRow.Index + 1).ToString() & " · " & table.Columns(i + 1).HeaderText)
                Next
                Dim entry As New PressTable.Row With {.Material = Convert.ToString(gridRow.Cells(0).Value).Trim(),
                    .Thickness = values(0), .DieWidth = values(1), .DieRadius = values(2), .PunchRadius = values(3), .Angle = values(4), .Deduction = values(5)}
                Dim previous = TryCast(gridRow.Tag, PressTable.Row)
                entry.Kind = If(previous?.Kind, "")
                entry.IsCustom = previous Is Nothing OrElse previous.IsCustom OrElse Not String.Equals(entry.Material, previous.Material, StringComparison.OrdinalIgnoreCase) OrElse
                    entry.Thickness <> previous.Thickness OrElse entry.DieWidth <> previous.DieWidth OrElse entry.DieRadius <> previous.DieRadius OrElse
                    entry.PunchRadius <> previous.PunchRadius OrElse entry.Angle <> previous.Angle OrElse entry.Deduction <> previous.Deduction
                entries.Add(entry)
            Next
            Dim tons = RequiredNumber(forceLimit.Text, "Jõupiir")
            Dim length As Double? = If(String.IsNullOrWhiteSpace(workingLength.Text), CType(Nothing, Double?), RequiredNumber(workingLength.Text, "Tööpikkus"))
            Dim profile = Settings.Machines(currentIndex)
            profile.Manufacturer = manufacturer.Text.Trim()
            profile.Name = machineName.Text.Trim()
            profile.ForceTons = tons
            profile.WorkingLengthMm = length
            profile.Table = entries
            Return True
        Catch ex As FormatException
            UiMessage.Show(Me, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return False
        End Try
    End Function

    Private Shared Function RequiredNumber(value As String, label As String) As Double
        Dim parsed As Double
        If Not BendInput.TryNumber(value, parsed) Then Throw New FormatException(label & " vajab arvulist väärtust.")
        Return parsed
    End Function

    Private Sub CopyReferenceRows()
        If Not CommitCurrent() Then Return
        Dim profile = Settings.Machines(currentIndex)
        Dim material = ReferenceMaterial(profile)
        If material Is Nothing Then Return
        Dim count = profile.CopyBySoftRows(material, initial.Thickness)
        LoadMachine(currentIndex)
        note.Text &= Environment.NewLine & material.Name & " " & Number(initial.Thickness) & " mm · lisatud ridu " & count.ToString()
    End Sub

    Private Function ReferenceMaterial(profile As PressProfile) As BendMaterial
        Dim data = If(String.Equals(profile.Name, PressBrakeMachine.Xpert320Name, StringComparison.OrdinalIgnoreCase),
            If(xpert320Data, defaultData), defaultData)
        Return If(data Is Nothing, initial.Material, data.Material(initial.Material?.Name))
    End Function

    Private Sub SaveSettings()
        If Not CommitCurrent() Then Return
        Try
            BackupPath = Settings.Save(folder)
            DialogResult = DialogResult.OK
        Catch ex As Exception
            Diagnostics.ShowError(Me, "Painutuse seadete salvestamine", ex, folder)
        End Try
    End Sub

    Private Sub OpenBackup()
        Using dialog As New OpenFileDialog With {.Title = UiMessage.DialogTitle("Vali painutuse varukoopia"), .InitialDirectory = Path.Combine(folder, PressSettings.BackupFolderName),
            .Filter = UiMessage.DialogFilter("Painutuse varukoopia (painutus_pingid-*.json)|painutus_pingid-*.json")}
            If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
            If UiMessage.Show(Me, "Kas asendan aknas olevad andmed valitud varukoopiaga? Kettal olev seis muutub pärast salvestamist.",
                               Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) <> DialogResult.Yes Then Return
            Try
                Settings.LoadBackup(dialog.FileName)
                FillMachineList(0)
            Catch ex As Exception
                Diagnostics.ShowError(Me, "Painutuse varukoopia avamine", ex, dialog.FileName)
            End Try
        End Using
    End Sub
    Friend Sub RunSmokeCheck()
        Dim source = Settings.Machines(currentIndex)
        Dim original = source.Table(0).Deduction
        Dim updated = Math.Round(original + 0.1, 3)
        table.Rows(0).Cells(6).Value = Number(updated)
        workingLength.Text = "2600"
        If Not CommitCurrent() Then Throw New InvalidOperationException("Paindetabeli lahtrit ei saanud lugeda.")
        Dim backupFile = Settings.Save(folder)
        Dim reloaded = PressSettings.Load(folder).Find(source.Name)
        If Not File.Exists(backupFile) OrElse Not reloaded.Table(0).IsCustom OrElse reloaded.Table(0).Deduction <> updated OrElse
            reloaded.WorkingLengthMm.GetValueOrDefault() <> 2600 Then Throw New InvalidOperationException("Pingi käsitsi muudetud andmed või varukoopia ei salvestunud.")
        Settings.LoadBackup(backupFile)
        If Settings.Find(source.Name).Table(0).Deduction <> original Then Throw New InvalidOperationException("Pingi varukoopias puudub algväärtus.")
    End Sub
End Class
