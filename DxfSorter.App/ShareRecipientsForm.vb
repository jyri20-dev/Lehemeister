Imports System.Drawing
Imports System.Windows.Forms

''' <summary>Uue rühma saajad või olemasolevasse arutellu lisatavad kasutajad.</summary>
Friend NotInheritable Class ShareRecipientsForm
    Inherits Form

    Private ReadOnly people As List(Of NasShare.SharePerson)
    Private ReadOnly required As HashSet(Of String)
    Private ReadOnly picked As HashSet(Of String)
    Private ReadOnly search As New TextBox With {.Dock = DockStyle.Fill, .PlaceholderText = "Otsi nime või e-posti", .AccessibleName = "Otsi osalejat"}
    Private ReadOnly names As New CheckedListBox With {.Dock = DockStyle.Fill, .CheckOnClick = True, .IntegralHeight = False, .AccessibleName = "Vestluse saajad"}
    Private ReadOnly count As New Label With {.AutoSize = True, .Tag = "muted"}
    Private updating As Boolean

    Public Sub New(users As IEnumerable(Of NasShare.SharePerson), selected As IEnumerable(Of String), existing As IEnumerable(Of String))
        people = users.OrderBy(Function(person) person.Name, StringComparer.CurrentCultureIgnoreCase).ToList()
        required = New HashSet(Of String)(existing, StringComparer.OrdinalIgnoreCase)
        picked = New HashSet(Of String)(selected, StringComparer.OrdinalIgnoreCase)
        picked.UnionWith(required)
        AppTheme.Initialize(Me)
        Text = "Vestluse osalejad"
        StartPosition = FormStartPosition.CenterParent
        Size = New Size(535, 515)
        MinimumSize = New Size(440, 400)
        ShowInTaskbar = False

        Dim layout As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 5, .Padding = New Padding(18, 12, 18, 12), .Tag = "card"}
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        For row = 0 To 4
            layout.RowStyles.Add(If(row = 2, New RowStyle(SizeType.Percent, 100), New RowStyle(SizeType.AutoSize)))
        Next
        layout.Controls.Add(AppTheme.Header(Text, If(required.Count = 0, "Vali sõnumi saajad.", "Lisatud osalejad näevad uusi sõnumeid.")), 0, 0)
        layout.Controls.Add(search, 0, 1)
        layout.Controls.Add(names, 0, 2)
        layout.Controls.Add(count, 0, 3)
        Dim confirm As New Button With {.Text = "Kinnita saajad", .AutoSize = True, .Tag = "primary", .DialogResult = DialogResult.OK}
        Dim cancel As New Button With {.Text = "Loobu", .AutoSize = True, .DialogResult = DialogResult.Cancel}
        Dim actions As New FlowLayoutPanel With {.Anchor = AnchorStyles.Right, .AutoSize = True, .WrapContents = False}
        actions.Controls.AddRange({cancel, confirm})
        layout.Controls.Add(actions, 0, 4)
        Controls.Add(layout)
        AcceptButton = confirm
        CancelButton = cancel
        AddHandler search.TextChanged, Sub() UpdateList()
        AddHandler names.ItemCheck,
            Sub(sender, args)
                If updating Then Return
                Dim person = DirectCast(names.Items(args.Index), NasShare.SharePerson)
                If required.Contains(person.Email) Then
                    args.NewValue = CheckState.Checked
                ElseIf args.NewValue = CheckState.Checked Then
                    picked.Add(person.Email)
                Else
                    picked.Remove(person.Email)
                End If
                UpdateCount()
            End Sub
        AppTheme.Apply(Me, showStatus:=False)
        UpdateList()
    End Sub

    Friend Shared Sub CheckPicker(owner As Form, outputFolder As String)
        Dim users As New List(Of NasShare.SharePerson) From {
            New NasShare.SharePerson With {.Name = "Näidisoperaator", .Email = "operator@example.test"},
            New NasShare.SharePerson With {.Name = "Näidisprojektijuht", .Email = "project@example.test"},
            New NasShare.SharePerson With {.Name = "Näidistootmine", .Email = "production@example.test"}}
        Using dialog As New ShareRecipientsForm(users, {users(0).Email}, {users(0).Email})
            dialog.Show(owner)
            dialog.names.SetItemChecked(0, False)
            dialog.names.SetItemChecked(1, True)
            dialog.names.SetItemChecked(2, True)
            If dialog.Recipients().Count <> 3 Then Throw New InvalidOperationException("Rühmavestluses peab saama suhelda mitme saajaga ja senine liige peab alles jääma.")
            Using snapshot As New Bitmap(dialog.Width, dialog.Height)
                dialog.DrawToBitmap(snapshot, New Rectangle(Point.Empty, dialog.Size))
                snapshot.Save(IO.Path.Combine(outputFolder, "vestluse-osalejad.png"), Imaging.ImageFormat.Png)
            End Using
        End Using
    End Sub

    Public Function Recipients() As List(Of String)
        Return people.Where(Function(person) picked.Contains(person.Email)).Select(Function(person) person.Email).ToList()
    End Function

    Private Sub UpdateList()
        updating = True
        names.BeginUpdate()
        names.Items.Clear()
        Dim query = search.Text.Trim()
        For Each person In people.Where(Function(item) item.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase) OrElse
                                                     item.Email.Contains(query, StringComparison.OrdinalIgnoreCase))
            names.Items.Add(person, picked.Contains(person.Email))
        Next
        names.EndUpdate()
        updating = False
        UpdateCount()
    End Sub

    Private Sub UpdateCount()
        count.Text = $"{picked.Count} saajat valitud" & If(required.Count > 0, $" · {required.Count} senist osalejat", "")
    End Sub
End Class
