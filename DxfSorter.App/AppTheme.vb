Imports System.Drawing
Imports System.Windows.Forms

Friend Module AppTheme
    Private ReadOnly DrawingIcon As Icon = LoadIcon()
    Private ReadOnly Background As Color = Color.FromArgb(243, 246, 249)
    Private ReadOnly Surface As Color = Color.White
    Private ReadOnly Input As Color = Color.FromArgb(249, 250, 252)
    Private ReadOnly Border As Color = Color.FromArgb(217, 225, 234)
    Private ReadOnly TextColor As Color = Color.FromArgb(25, 34, 47)
    Private ReadOnly Muted As Color = Color.FromArgb(58, 73, 94)
    Private ReadOnly Accent As Color = Color.FromArgb(0, 103, 192)

    Private Function LoadIcon() As Icon
        Using stream = GetType(MainForm).Assembly.GetManifestResourceStream("CadDrawing.ico")
            If stream Is Nothing Then Return Nothing
            Using resourceIcon As New Icon(stream)
                Return DirectCast(resourceIcon.Clone(), Icon)
            End Using
        End Using
    End Function

    Public Function Header(title As String, subtitle As String) As Control
        Dim panel As New TableLayoutPanel With {.Dock = DockStyle.Fill, .RowCount = 2, .ColumnCount = 1, .Margin = New Padding(0, 0, 0, 12)}
        panel.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        panel.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        panel.Controls.Add(New Label With {.Text = title, .Dock = DockStyle.Fill, .AutoSize = True, .Font = New Font("Segoe UI", 23, FontStyle.Bold)}, 0, 0)
        panel.Controls.Add(New Label With {.Text = subtitle, .Dock = DockStyle.Fill, .AutoSize = True, .Tag = "muted"}, 0, 1)
        Return panel
    End Function

    Public Sub Initialize(form As Form)
        form.SuspendLayout()
        form.AutoScaleMode = AutoScaleMode.Dpi
        form.AutoScaleDimensions = New SizeF(96, 96)
        form.Font = New Font("Segoe UI", 11)
    End Sub

    Public Sub Apply(form As Form)
        form.BackColor = Background
        form.ForeColor = TextColor
        If DrawingIcon IsNot Nothing Then form.Icon = DirectCast(DrawingIcon.Clone(), Icon)
        For Each control As Control In form.Controls
            Style(control)
        Next
        Dim status As New StatusStrip With {.Dock = DockStyle.Bottom, .SizingGrip = False, .BackColor = Background, .Font = New Font("Segoe UI", 9), .ShowItemToolTips = True}
        Dim author As New ToolStripStatusLabel("Autor: Jüri") With {.ForeColor = Muted, .Margin = New Padding(16, 0, 12, 0)}
        Dim notice As New ToolStripStatusLabel("Probleemide teated ilmuvad siia") With {.Name = "DiagnosticNotice", .Spring = True, .TextAlign = ContentAlignment.MiddleLeft, .ForeColor = Muted}
        Dim report As New ToolStripButton("Arendusraport (7 päeva)")
        Dim logs As New ToolStripButton("Logid")
        status.Items.AddRange(New ToolStripItem() {author, notice, report, logs})
        form.Controls.Add(status)
        Dim trace As New ActivityTrace(form, notice)
        AddHandler logs.Click, Sub() Diagnostics.OpenFolder(form)
        AddHandler notice.Click, Sub() Diagnostics.OpenFolder(form)
        AddHandler report.Click, Async Sub()
                                     report.Enabled = False
                                     Try
                                         Await Diagnostics.ExportReportAsync(form)
                                     Finally
                                         If Not form.IsDisposed Then report.Enabled = True
                                     End Try
                                 End Sub
        form.ResumeLayout(True)
        AddHandler form.Shown, Sub()
                                   Dim area = Screen.FromControl(form).WorkingArea
                                   Dim limit As New Size(Math.Max(480, area.Width - 40), Math.Max(400, area.Height - 40))
                                   form.MinimumSize = New Size(Math.Min(form.MinimumSize.Width, limit.Width), Math.Min(form.MinimumSize.Height, limit.Height))
                                   If form.Width > limit.Width OrElse form.Height > limit.Height Then
                                       form.Size = New Size(Math.Min(form.Width, limit.Width), Math.Min(form.Height, limit.Height))
                                       form.Location = New Point(area.Left + (area.Width - form.Width) \ 2, area.Top + (area.Height - form.Height) \ 2)
                                   End If
                               End Sub
    End Sub

    ' Päise aktiivse vaate nupp: sama kujundus mis "primary" nupul, aga vahetatav pärast teema rakendamist.
    Public Sub Highlight(button As Button, active As Boolean)
        button.Tag = If(active, "primary", Nothing)
        button.FlatAppearance.BorderSize = If(active, 0, 1)
        button.FlatAppearance.MouseOverBackColor = If(active, Color.FromArgb(25, 122, 206), Input)
        button.BackColor = If(active, Accent, Surface)
        button.ForeColor = If(active, Color.White, TextColor)
    End Sub

    ' Õhuke eraldusjoon (nt päise all); värv tuleb teemast.
    Public Function Separator(Optional edge As DockStyle = DockStyle.Top) As Control
        Return New Panel With {.Dock = edge, .Height = 1, .BackColor = Border, .Tag = "separator"}
    End Function

    Public Sub CheckButtonLayout(root As Control)
        For Each control As Control In root.Controls
            If TypeOf control Is Button AndAlso control.Visible Then
                Dim required = control.GetPreferredSize(Size.Empty)
                If control.Width + 1 < required.Width OrElse control.Height + 1 < required.Height Then Throw New InvalidOperationException("Nupu tekst ei mahu: " & control.Text)
            End If
            CheckButtonLayout(control)
        Next
    End Sub

    Private Sub Style(control As Control)
        If CStr(control.Tag) = "separator" Then
            control.BackColor = Border
            Return
        End If
        control.BackColor = If(CStr(control.Tag) = "card", Surface, If(control.Parent IsNot Nothing, control.Parent.BackColor, Background))
        control.ForeColor = If(CStr(control.Tag) = "muted", Muted, TextColor)
        If TypeOf control Is Button Then
            Dim button = DirectCast(control, Button)
            Dim primary = CStr(button.Tag) = "primary"
            button.FlatStyle = FlatStyle.Flat
            button.FlatAppearance.BorderSize = If(primary, 0, 1)
            button.FlatAppearance.BorderColor = Border
            button.FlatAppearance.MouseOverBackColor = If(primary, Color.FromArgb(25, 122, 206), Input)
            button.BackColor = If(primary, Accent, Surface)
            button.ForeColor = If(primary, Color.White, TextColor)
            button.Padding = New Padding(12, 3, 12, 3)
            button.MinimumSize = New Size(0, 38)
            button.Cursor = Cursors.Hand
            button.UseVisualStyleBackColor = False
            ' Fookuse tähis klaviatuuriga liikumiseks: sinine (põhinupul tume) raam, kui nupp on fookuses.
            AddHandler button.Enter, Sub()
                                         button.FlatAppearance.BorderColor = If(button.BackColor = Accent, Color.FromArgb(0, 46, 92), Accent)
                                         button.FlatAppearance.BorderSize = 2
                                     End Sub
            AddHandler button.Leave, Sub()
                                         button.FlatAppearance.BorderColor = Border
                                         button.FlatAppearance.BorderSize = If(button.BackColor = Accent, 0, 1)
                                     End Sub
        ElseIf TypeOf control Is TextBox Then
            Dim box = DirectCast(control, TextBox)
            box.BorderStyle = BorderStyle.FixedSingle
            box.BackColor = Input
            box.ForeColor = TextColor
        ElseIf TypeOf control Is DataGridView Then
            Dim grid = DirectCast(control, DataGridView)
            grid.BackgroundColor = Surface
            grid.BorderStyle = BorderStyle.None
            grid.GridColor = Border
            grid.EnableHeadersVisualStyles = False
            grid.ColumnHeadersDefaultCellStyle.BackColor = Input
            grid.ColumnHeadersDefaultCellStyle.ForeColor = TextColor
            grid.ColumnHeadersDefaultCellStyle.Font = New Font("Segoe UI", 11, FontStyle.Bold)
            grid.ColumnHeadersHeight = 42
            grid.DefaultCellStyle.BackColor = Surface
            grid.DefaultCellStyle.ForeColor = TextColor
            grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(218, 234, 252)
            grid.DefaultCellStyle.SelectionForeColor = TextColor
            grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(248, 250, 253)
            grid.RowTemplate.Height = 32
            grid.RowHeadersVisible = False
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect
            grid.MultiSelect = False
        ElseIf TypeOf control Is TreeView Then
            Dim tree = DirectCast(control, TreeView)
            tree.BackColor = Surface
            tree.ForeColor = TextColor
            tree.BorderStyle = BorderStyle.None
            tree.LineColor = Muted
            tree.ItemHeight = 30
        ElseIf TypeOf control Is CheckedListBox Then
            Dim list = DirectCast(control, CheckedListBox)
            list.BackColor = Surface
            list.ForeColor = TextColor
            list.BorderStyle = BorderStyle.FixedSingle
        End If
        For Each child As Control In control.Controls
            Style(child)
        Next
    End Sub
End Module
