Imports System.Drawing
Imports System.Text.Json
Imports System.Windows.Forms

Friend NotInheritable Class ActivityTrace
    Private ReadOnly window As Form
    Private ReadOnly notice As ToolStripStatusLabel
    Private ReadOnly attached As New HashSet(Of Control)
    Private latestError As Boolean

    Public Sub New(form As Form, label As ToolStripStatusLabel)
        window = form : notice = label
        Attach(form)
        AddHandler Diagnostics.IssueRecorded, AddressOf OnIssue
        AddHandler form.Shown, Sub()
                                   Write("Aken avatud", "Suurus=" & form.ClientSize.ToString() & "; DPI=" & form.DeviceDpi.ToString())
                                   Snapshot(form)
                                   ShowIssue(Diagnostics.LastIssue())
                               End Sub
        AddHandler form.Activated, Sub() Write("Aken aktiivne", form.Text)
        AddHandler form.Deactivate, Sub() Write("Aken taustal", form.Text)
        AddHandler form.ResizeEnd, Sub() Write("Akna suurus muutus", form.ClientSize.ToString() & "; olek=" & form.WindowState.ToString())
        AddHandler form.FormClosing, Sub(sender, e) Write("Akna sulgemise katse", "Põhjus=" & e.CloseReason.ToString())
        AddHandler form.Disposed, Sub()
                                      RemoveHandler Diagnostics.IssueRecorded, AddressOf OnIssue
                                      Write("Aken suletud", form.Text)
                                  End Sub
    End Sub

    Private Sub Write(action As String, value As String)
        Diagnostics.EventInfo(action, window.GetType().Name & " | " & value, eventKind:="ui_activity")
    End Sub

    Private Function Identity(control As Control) As String
        Dim parts As New List(Of String)
        Dim item = control
        While item IsNot Nothing AndAlso item IsNot window
            Dim index = If(item.Parent Is Nothing, 0, item.Parent.Controls.GetChildIndex(item))
            parts.Add(item.GetType().Name & "[" & index.ToString() & "]" & If(item.Name = "", "", "(" & item.Name & ")"))
            item = item.Parent
        End While
        parts.Reverse()
        Return String.Join("/", parts)
    End Function

    Private Function Value(control As Control) As String
        If TypeOf control Is CheckBox Then Return "Checked=" & DirectCast(control, CheckBox).Checked.ToString()
        If TypeOf control Is NumericUpDown Then Return "Value=" & DirectCast(control, NumericUpDown).Value.ToString(Globalization.CultureInfo.InvariantCulture)
        If TypeOf control Is ComboBox Then Return "Selected=" & Convert.ToString(DirectCast(control, ComboBox).SelectedItem)
        ' Parooli lahtri sisu ei kirjutata logisse (1.13.28: parool oli logis lihttekstina).
        If TypeOf control Is TextBox Then
            Dim box = DirectCast(control, TextBox)
            If box.UseSystemPasswordChar OrElse box.PasswordChar <> ChrW(0) Then Return If(box.TextLength = 0, "", "[peidetud]")
        End If
        Return control.Text
    End Function

    Private Sub Changed(action As String, control As Control)
        Write(action, JsonSerializer.Serialize(New With {.control = Identity(control), .label = If(TypeOf control Is TextBox, DirectCast(control, TextBox).PlaceholderText, control.Text), .value = Value(control), .enabled = control.Enabled, .visible = control.Visible}))
    End Sub

    Private Sub Snapshot(root As Control)
        For Each control As Control In root.Controls
            If TypeOf control Is TextBox OrElse TypeOf control Is CheckBox OrElse TypeOf control Is ComboBox OrElse TypeOf control Is NumericUpDown OrElse TypeOf control Is Button Then Changed("Akna seadistus", control)
            Snapshot(control)
        Next
    End Sub

    Private Sub Attach(control As Control)
        If TypeOf control Is ToolStrip OrElse Not attached.Add(control) Then Return
        AddHandler control.ControlAdded, Sub(sender, e) Attach(e.Control)
        If TypeOf control Is Button Then
            AddHandler control.Click, Sub() Changed("Nupuvajutus", control)
        ElseIf TypeOf control Is CheckBox Then
            AddHandler DirectCast(control, CheckBox).CheckedChanged, Sub() Changed("Valik muutus", control)
        ElseIf TypeOf control Is NumericUpDown Then
            AddHandler DirectCast(control, NumericUpDown).ValueChanged, Sub() Changed("Arvuline seade muutus", control)
        ElseIf TypeOf control Is ComboBox Then
            AddHandler DirectCast(control, ComboBox).SelectedIndexChanged, Sub() Changed("Loendi valik muutus", control)
        ElseIf TypeOf control Is TextBox Then
            Dim box = DirectCast(control, TextBox)
            AddHandler box.Validated, Sub() Changed("Sisestus kinnitatud", box)
            AddHandler box.TextChanged, Sub()
                                            If box.ReadOnly Then Changed("Failitee või teade muutus", box)
                                        End Sub
        ElseIf TypeOf control Is Label Then
            AddHandler control.TextChanged, Sub() Changed("Teade muutus", control)
        ElseIf TypeOf control Is CheckedListBox Then
            Dim list = DirectCast(control, CheckedListBox)
            AddHandler list.ItemCheck, Sub(sender, e) Write("Kihi valik muutus", Identity(list) & "; kiht=" & Convert.ToString(list.Items(e.Index)) & "; valik=" & e.NewValue.ToString())
        ElseIf TypeOf control Is TreeView Then
            AddHandler DirectCast(control, TreeView).AfterSelect, Sub(sender, e) Write("Koostu valik muutus", Identity(control) & "; sõlm=" & e.Node.FullPath & "; fail=" & TryCast(e.Node.Tag, String))
        ElseIf TypeOf control Is DataGridView Then
            Dim grid = DirectCast(control, DataGridView)
            AddHandler grid.CellClick, Sub(sender, e)
                                          If e.RowIndex >= 0 Then Write("Tabeli rida valitud", Identity(grid) & "; rida=" & e.RowIndex.ToString() & "; väärtused=" & JsonSerializer.Serialize(grid.Rows(e.RowIndex).Cells.Cast(Of DataGridViewCell)().Select(Function(c) Convert.ToString(c.Value)).ToArray()))
                                      End Sub
        End If
        If TypeOf control Is Button OrElse TypeOf control Is TextBox OrElse TypeOf control Is CheckBox OrElse TypeOf control Is ComboBox OrElse TypeOf control Is NumericUpDown Then
            AddHandler control.EnabledChanged, Sub() Changed("Juhtnupu olek muutus", control)
        End If
        For Each child As Control In control.Controls : Attach(child) : Next
    End Sub

    Private Sub OnIssue(sender As Object, issue As DiagnosticIssue)
        If window.IsDisposed OrElse Not window.IsHandleCreated Then Return
        If window.InvokeRequired Then
            Try
                window.BeginInvoke(New Action(Sub() ShowIssue(issue)))
            Catch ex As InvalidOperationException
                ' A closing window has no notification surface; the log remains.
            End Try
        Else
            ShowIssue(issue)
        End If
    End Sub

    Private Sub ShowIssue(issue As DiagnosticIssue)
        If issue Is Nothing OrElse window.IsDisposed OrElse (latestError AndAlso Not issue.IsError) Then Return
        latestError = issue.IsError
        Dim filename = If(String.IsNullOrWhiteSpace(issue.FilePath), issue.Context, IO.Path.GetFileName(issue.FilePath))
        Dim message = If(issue.IsError, "Viimane viga: ", "Hoiatus: ") & filename & " — " & issue.Message.Replace(ChrW(13), " ").Replace(ChrW(10), " ")
        notice.Text = If(message.Length > 150, message.Substring(0, 147) & "…", message)
        notice.ToolTipText = message & Environment.NewLine & "Klõpsa logikausta avamiseks."
        notice.ForeColor = If(issue.IsError, Color.Firebrick, Color.FromArgb(145, 80, 0))
        notice.IsLink = True
        notice.LinkColor = notice.ForeColor : notice.ActiveLinkColor = notice.ForeColor
        notice.AccessibleName = message
        notice.Tag = issue
    End Sub
End Class
