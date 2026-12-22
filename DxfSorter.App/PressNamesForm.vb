Imports System.Drawing
Imports System.IO
Imports System.Windows.Forms
Imports DxfSorter.StepImport

' Materjali ja tööriistade nimed pingi loendi järgi enne .bpx-i salvestamist (1.13.80, kasutaja 22.12.2026: pink vastas
' "Cannot import bending part because material ... is missing", kuigi materjal on pingis teise kirjapildiga). Vali loendist või kirjuta
' nimi täpselt nii, nagu see on pingis; parandus jääb selle arvuti kasutajale meelde (PressNames).
Friend NotInheritable Class PressNamesForm
    Inherits Form

    Private ReadOnly memory As PressNames
    Private ReadOnly machine As String
    Private ReadOnly target As BpxSettings
    Private ReadOnly rows As New List(Of (Kind As String, Ours As String, Standard As String, Box As ComboBox, Hint As Label))

    Friend Shared ReadOnly Property MemoryFile As String
        Get
            Return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DxfSorter", "pingi-nimed.csv")
        End Get
    End Property

    ''' <summary>1.13.84 (kasutaja 22.12.2026: "Seda ei ole vaja sinna ette"): aken avaneb ainult siis, kui mõnda nime ei ole selle pingi
    ''' programmides nähtud ega meelde jäetud. Muidu lähevad nimed faili küsimata. False = kasutaja loobus.</summary>
    Friend Shared Function Confirm(owner As IWin32Window, machine As String, material As String, punch As String, die As String, settings As BpxSettings) As Boolean
        Dim memory As New PressNames(MemoryFile)
        Dim pick = Function(kind As String, ours As String, standard As String) As String
                       Dim name = If(memory.Find(machine, kind, ours), standard)
                       Return If(memory.Choices(machine, kind).Contains(name, StringComparer.Ordinal), name, Nothing)
                   End Function
        Dim pressMaterial = pick(PressNames.MaterialKind, material, settings.Material)
        Dim upper = pick(PressNames.UpperKind, punch, settings.UpperTool)
        Dim lower = pick(PressNames.LowerKind, die, settings.LowerTool)
        If pressMaterial IsNot Nothing AndAlso upper IsNot Nothing AndAlso lower IsNot Nothing Then
            settings.Material = pressMaterial
            settings.UpperTool = upper
            settings.LowerTool = lower
            settings.Notes.RemoveAll(Function(n) n.Contains("programmides nähtud", StringComparison.Ordinal))
            Return True
        End If
        Using names As New PressNamesForm(machine, material, punch, die, settings)
            Return names.ShowDialog(owner) = DialogResult.OK
        End Using
    End Function

    Public Sub New(machine As String, material As String, punch As String, die As String, settings As BpxSettings)
        Me.machine = machine
        target = settings
        memory = New PressNames(MemoryFile)
        AppTheme.Initialize(Me)
        Text = "Nimed pingis"
        FormBorderStyle = FormBorderStyle.FixedDialog
        StartPosition = FormStartPosition.CenterParent
        MaximizeBox = False
        MinimizeBox = False
        AutoSize = True
        AutoSizeMode = AutoSizeMode.GrowAndShrink
        Dim layout As New TableLayoutPanel With {.AutoSize = True, .ColumnCount = 3, .Padding = New Padding(16), .Dock = DockStyle.Fill}
        Dim intro As New Label With {.AutoSize = True, .MaximumSize = New Size(620, 0), .Margin = New Padding(0, 0, 0, 10),
            .Text = machine & ": pink võtab faili vastu ainult siis, kui nimed on täht-tähelt samad mis pingi loendis (ka tühikud). Vali loendist või kirjuta nimi pingilt."}
        layout.Controls.Add(intro, 0, 0)
        layout.SetColumnSpan(intro, 3)
        AddRow(layout, "Materjal", PressNames.MaterialKind, material, settings.Material)
        AddRow(layout, "Tempel", PressNames.UpperKind, punch, settings.UpperTool)
        AddRow(layout, "Matriits", PressNames.LowerKind, die, settings.LowerTool)
        Dim accept As New Button With {.Text = "Salvesta pingi fail", .AutoSize = True, .Tag = "primary"}
        Dim cancel As New Button With {.Text = "Loobu", .AutoSize = True, .DialogResult = DialogResult.Cancel}
        Dim buttons As New FlowLayoutPanel With {.AutoSize = True, .FlowDirection = FlowDirection.RightToLeft, .Dock = DockStyle.Fill, .Margin = New Padding(0, 12, 0, 0)}
        buttons.Controls.Add(accept)
        buttons.Controls.Add(cancel)
        layout.Controls.Add(buttons, 0, 4)
        layout.SetColumnSpan(buttons, 3)
        Controls.Add(layout)
        AcceptButton = accept
        CancelButton = cancel
        AddHandler accept.Click, Sub() ApplyNames()
        AppTheme.Apply(Me, showStatus:=False)
    End Sub

    Private Sub AddRow(layout As TableLayoutPanel, title As String, kind As String, ours As String, standard As String)
        Dim box As New ComboBox With {.Width = 260, .DropDownStyle = ComboBoxStyle.DropDown, .AccessibleName = title & " pingis"}
        For Each item In memory.Choices(machine, kind)
            box.Items.Add(item)
        Next
        box.Text = If(memory.Find(machine, kind, ours), standard)
        Dim hint As New Label With {.AutoSize = True, .MaximumSize = New Size(260, 0), .Margin = New Padding(10, 7, 0, 0), .Tag = "muted"}
        Dim number = rows.Count + 1
        layout.Controls.Add(New Label With {.Text = title & " (" & If(ours, "").Trim() & ")", .AutoSize = True, .Margin = New Padding(0, 7, 12, 0)}, 0, number)
        layout.Controls.Add(box, 1, number)
        layout.Controls.Add(hint, 2, number)
        rows.Add((kind, ours, standard, box, hint))
        Dim update = Sub() hint.Text = If(box.Items.Cast(Of String)().Any(Function(n) String.Equals(n, box.Text, StringComparison.Ordinal)),
                                          "Nähtud selle pingi programmides.", "Ei ole selle pingi programmides nähtud: kontrolli pingi loendist.")
        AddHandler box.TextChanged, Sub() update()
        update()
    End Sub

    Private Sub ApplyNames()
        If rows.Any(Function(r) r.Box.Text.Trim() = "") Then
            UiMessage.Show(Me, "Täida kõik nimed.", "Nimed pingis", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Try
            For Each row In rows
                memory.Remember(machine, row.Kind, row.Ours, row.Box.Text, row.Standard)
            Next
        Catch ex As ArgumentException
            UiMessage.Show(Me, ex.Message, "Nimed pingis", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End Try
        Try
            memory.Save()
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            ' Meeldejätmine ei tohi pingi faili salvestamist takistada.
            Diagnostics.EventInfo("Pingi nimed", "Nimesid ei saanud meelde jätta: " & ex.Message)
        End Try
        target.Material = rows(0).Box.Text
        target.UpperTool = rows(1).Box.Text
        target.LowerTool = rows(2).Box.Text
        ' Nime parandas kasutaja: "ei ole nähtud" hoiatus selle kohta enam ei kehti.
        target.Notes.RemoveAll(Function(n) n.Contains("programmides nähtud", StringComparison.Ordinal))
        DialogResult = DialogResult.OK
    End Sub
End Class
