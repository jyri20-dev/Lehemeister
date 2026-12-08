Imports System.Drawing
Imports System.Windows.Forms

Friend Module AppTheme
    Friend Const ProductName As String = "Lehemeister"
    Friend Const AuthorName As String = "Jüri Vahter"
    Private ReadOnly DrawingIcon As Icon = LoadIcon()
    Private ReadOnly BrandMark As Bitmap = DrawingIcon?.ToBitmap()
    Private ReadOnly Background As Color = Color.FromArgb(234, 240, 246)
    Private ReadOnly Surface As Color = Color.White
    Private ReadOnly Input As Color = Color.FromArgb(243, 247, 251)
    Private ReadOnly Border As Color = Color.FromArgb(207, 220, 233)
    Private ReadOnly TextColor As Color = Color.FromArgb(19, 38, 57)
    Private ReadOnly Muted As Color = Color.FromArgb(70, 91, 111)
    Private ReadOnly Accent As Color = Color.FromArgb(0, 98, 120)
    Private ReadOnly AccentHover As Color = Color.FromArgb(0, 78, 98)
    Private ReadOnly Navy As Color = Color.FromArgb(18, 38, 59)
    Private ReadOnly NavyHover As Color = Color.FromArgb(43, 66, 89)
    Private ReadOnly HeaderText As Color = Color.FromArgb(229, 239, 248)

    Private Function LoadIcon() As Icon
        Using stream = GetType(MainForm).Assembly.GetManifestResourceStream("Lehemeister.ico")
            If stream Is Nothing Then Return Nothing
            Using resourceIcon As New Icon(stream, 64, 64)
                Return DirectCast(resourceIcon.Clone(), Icon)
            End Using
        End Using
    End Function

    Public Function WorkspaceBrand() As Control
        Dim panel As New FlowLayoutPanel With {.AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .WrapContents = False,
            .Margin = New Padding(0, 0, 24, 0), .Anchor = AnchorStyles.Left}
        If BrandMark IsNot Nothing Then
            panel.Controls.Add(New PictureBox With {.Image = BrandMark, .Size = New Size(46, 46), .SizeMode = PictureBoxSizeMode.Zoom,
                .Margin = New Padding(0, 0, 9, 0), .Anchor = AnchorStyles.Left})
        End If
        panel.Controls.Add(New Label With {.Text = ProductName, .AutoSize = True, .Font = New Font("Segoe UI", 19, FontStyle.Bold),
            .Margin = Padding.Empty, .Anchor = AnchorStyles.Left})
        Return panel
    End Function

    Public Function Header(title As String, subtitle As String) As Control
        Dim panel As New TableLayoutPanel With {.Dock = DockStyle.Fill, .AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink,
            .RowCount = 2, .ColumnCount = 1, .Margin = New Padding(0, 0, 0, 12)}
        panel.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        panel.RowStyles.Add(New RowStyle(SizeType.AutoSize))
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

    Public Sub Apply(form As Form, Optional showStatus As Boolean = True)
        form.BackColor = Background
        form.ForeColor = TextColor
        If DrawingIcon IsNot Nothing Then form.Icon = DirectCast(DrawingIcon.Clone(), Icon)
        For Each control As Control In form.Controls
            Style(control)
        Next
        If showStatus Then AddStatusStrip(form)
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

    Private Sub AddStatusStrip(form As Form)
        Dim status As New StatusStrip With {.Dock = DockStyle.Bottom, .SizingGrip = False, .BackColor = Background, .Font = New Font("Segoe UI", 9), .ShowItemToolTips = True}
        Dim author As New ToolStripStatusLabel("Autor: " & AuthorName) With {.ForeColor = Muted, .Margin = New Padding(16, 0, 12, 0)}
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
    End Sub

    ' Päise aktiivse vaate nupp: sama kujundus mis "primary" nupul, aga vahetatav pärast teema rakendamist.
    Public Sub Highlight(button As Button, active As Boolean)
        Dim navigation = CStr(button.Tag) = "workspace-tab"
        button.FlatAppearance.BorderSize = If(active, 0, 1)
        button.FlatAppearance.BorderColor = If(navigation, NavyHover, Border)
        button.FlatAppearance.MouseOverBackColor = If(active, AccentHover, If(navigation, NavyHover, Input))
        button.BackColor = If(active, Accent, If(navigation, Navy, Surface))
        button.ForeColor = If(active, Color.White, If(navigation, HeaderText, TextColor))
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
        Dim role = CStr(control.Tag)
        control.BackColor = If(role = "workspace-header", Navy, If(role = "card", Surface, If(control.Parent IsNot Nothing, control.Parent.BackColor, Background)))
        control.ForeColor = If(control.BackColor = Navy, HeaderText, If(role = "muted", Muted, TextColor))
        If TypeOf control Is Button Then
            Dim button = DirectCast(control, Button)
            button.FlatStyle = FlatStyle.Flat
            Highlight(button, role = "primary" AndAlso button.Enabled)
            If role = "primary" Then AddHandler button.EnabledChanged, Sub() Highlight(button, button.Enabled)
            button.Padding = If(role = "compact", New Padding(8, 1, 8, 1), New Padding(12, 3, 12, 3))
            button.MinimumSize = New Size(button.MinimumSize.Width, Math.Max(button.MinimumSize.Height, If(role = "compact", 31, 38)))
            button.Cursor = Cursors.Hand
            button.UseVisualStyleBackColor = False
            ' Fookuse tähis klaviatuuriga liikumiseks: sinine (põhinupul tume) raam, kui nupp on fookuses.
            AddHandler button.Enter, Sub()
                                         button.FlatAppearance.BorderColor = If(role = "workspace-tab", Color.FromArgb(132, 213, 230), Accent)
                                         button.FlatAppearance.BorderSize = 2
                                     End Sub
            AddHandler button.Leave, Sub()
                                         button.FlatAppearance.BorderColor = If(role = "workspace-tab", NavyHover, Border)
                                         button.FlatAppearance.BorderSize = If(button.BackColor = Accent, 0, 1)
                                     End Sub
        ElseIf TypeOf control Is TextBox Then
            Dim box = DirectCast(control, TextBox)
            box.BorderStyle = BorderStyle.FixedSingle
            box.BackColor = Input
            box.ForeColor = TextColor
        ElseIf TypeOf control Is MenuStrip Then
            control.BackColor = Surface
            control.Padding = New Padding(8, 3, 8, 3)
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
            grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(216, 238, 241)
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
