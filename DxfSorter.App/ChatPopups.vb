Imports System.Collections.Generic
Imports System.Drawing
Imports System.Globalization
Imports System.IO
Imports System.Linq
Imports System.Windows.Forms

''' <summary>Vestlusakna väikesed hüpikaknad: emotikonid, reaktsioonid ja märkuse sisestamine.</summary>
Friend NotInheritable Class ChatPopups
    Private Sub New()
    End Sub

    ''' <summary>Kirjutamisriba emotikonid (töökoja jaoks ka mõõdulint, mutrivõti jne).</summary>
    Friend Shared ReadOnly ComposerEmojis As String() = {
        "👍", "👎", "👌", "🙏", "✅", "❌", "⚠️", "❓", "❗", "👀",
        "🙂", "😀", "😉", "😂", "😅", "😎", "🤔", "😮", "😢", "😡",
        "🎉", "🔥", "💪", "🤝", "💡", "⭐", "➡️", "⬅️", "📎", "📷",
        "📐", "📏", "🔧", "🔩", "⚙️", "🛠️", "🚚", "📦", "📅", "🕐"}

    ''' <summary>NAS-i lubatud reaktsioonid (api.php SHARE_REACTIONS).</summary>
    Friend Shared ReadOnly ReactionEmojis As String() = {"👍", "❤️", "😂", "😮", "😢", "🙏", "✅"}

    ' Eelmine hüpik hävitatakse järgmise avamisel: valiku klõps tuleb pärast sulgemist.
    Private Shared open As ToolStripDropDown

    Friend Shared Sub PickEmoji(anchor As Control, emojis As String(), chosen As Action(Of String))
        ShowGrid(anchor, New Point(0, 0), emojis, "", chosen, above:=True)
    End Sub

    ''' <summary>Reaktsiooni valik sõnumi juures; valitud reaktsioon on märgitud.</summary>
    Friend Shared Sub PickReaction(owner As Control, location As Point, current As String, chosen As Action(Of String))
        ShowGrid(owner, location, ReactionEmojis, current, chosen, above:=False)
    End Sub

    Private Shared Sub ShowGrid(owner As Control, location As Point, emojis As String(), current As String, chosen As Action(Of String), above As Boolean)
        open?.Dispose()
        Dim drop As New ToolStripDropDown With {.AutoClose = True, .Padding = New Padding(4), .DropShadowEnabled = True}
        open = drop
        Dim columns = Math.Min(emojis.Length, If(emojis.Length > 12, 10, emojis.Length))
        Dim face As New Font("Segoe UI Emoji", 13.0F)
        Dim side = Math.Max(owner.LogicalToDeviceUnits(36), face.Height + owner.LogicalToDeviceUnits(10))
        Dim grid As New TableLayoutPanel With {.ColumnCount = columns, .AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .BackColor = ChatStyle.HeaderBack,
            .Margin = Padding.Empty, .Padding = New Padding(2)}
        For Each emoji In emojis
            Dim value = emoji
            Dim button As New Button With {.Text = value, .Font = face, .Size = New Size(side, side), .Margin = New Padding(1), .FlatStyle = FlatStyle.Flat,
                .BackColor = If(value = current, ChatStyle.ListSelected, ChatStyle.HeaderBack), .ForeColor = ChatStyle.Ink, .UseMnemonic = False,
                .TextAlign = ContentAlignment.MiddleCenter, .Cursor = Cursors.Hand}
            button.FlatAppearance.BorderSize = 0
            button.FlatAppearance.MouseOverBackColor = ChatStyle.ListHover
            AddHandler button.Click, Sub()
                                         drop.Close()
                                         chosen(value)
                                     End Sub
            grid.Controls.Add(button)
        Next
        Dim host As New ToolStripControlHost(grid) With {.Margin = Padding.Empty, .Padding = Padding.Empty, .AutoSize = True}
        drop.Items.Add(host)
        drop.BackColor = ChatStyle.HeaderBack
        AddHandler drop.Disposed, Sub() face.Dispose()
        If above Then
            drop.Show(owner, New Point(owner.Width, 0), ToolStripDropDownDirection.AboveLeft)
        Else
            drop.Show(owner, location, ToolStripDropDownDirection.BelowRight)
        End If
    End Sub
End Class

''' <summary>Märkuse küsimine: "Loobu" ei tee midagi (InputBox ei eristanud tühja märkust ja loobumist).</summary>
Friend NotInheritable Class ChatNoteDialog
    Inherits Form

    Private ReadOnly note As New TextBox With {.Multiline = True, .AcceptsReturn = True, .ScrollBars = ScrollBars.Vertical, .Dock = DockStyle.Fill}
    Private ReadOnly counter As New Label With {.AutoSize = True, .Tag = "muted", .Anchor = AnchorStyles.Left}

    Private Sub New(title As String, prompt As String, confirmText As String)
        AppTheme.Initialize(Me)
        Text = title
        StartPosition = FormStartPosition.CenterParent
        ShowInTaskbar = False
        MinimizeBox = False
        MaximizeBox = False
        Size = New Size(520, 300)
        MinimumSize = New Size(420, 260)
        Dim layout As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 2, .RowCount = 3, .Padding = New Padding(16, 14, 16, 12), .Tag = "card"}
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        Dim label As New Label With {.Text = prompt, .AutoSize = True, .Margin = New Padding(0, 0, 0, 8)}
        layout.Controls.Add(label, 0, 0)
        layout.SetColumnSpan(label, 2)
        layout.Controls.Add(note, 0, 1)
        layout.SetColumnSpan(note, 2)
        layout.Controls.Add(counter, 0, 2)
        Dim ok As New Button With {.Text = confirmText, .AutoSize = True, .Tag = "primary", .DialogResult = DialogResult.OK}
        Dim cancel As New Button With {.Text = "Loobu", .AutoSize = True, .DialogResult = DialogResult.Cancel}
        Dim actions As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False, .Anchor = AnchorStyles.Right, .Margin = New Padding(0, 8, 0, 0)}
        actions.Controls.AddRange({cancel, ok})
        layout.Controls.Add(actions, 1, 2)
        Controls.Add(layout)
        CancelButton = cancel
        AddHandler note.TextChanged, Sub()
                                         Dim bytes = DxfSorter.Chat.ChatBoard.ByteLength(note.Text)
                                         counter.Text = If(bytes > 1500, bytes.ToString() & " / " & DxfSorter.Chat.ChatBoard.NoteByteLimit.ToString() & " B", "")
                                     End Sub
        AppTheme.Apply(Me, showStatus:=False)
    End Sub

    ''' <summary>Nothing = loobus; muidu märkus (võib olla tühi), lõigatud NAS-i piirini.</summary>
    Friend Shared Function Ask(owner As IWin32Window, title As String, prompt As String, confirmText As String) As String
        Using dialog As New ChatNoteDialog(title, prompt, confirmText)
            If dialog.ShowDialog(owner) <> DialogResult.OK Then Return Nothing
            Return DxfSorter.Chat.ChatBoard.CutBytes(dialog.note.Text.Trim(), DxfSorter.Chat.ChatBoard.NoteByteLimit)
        End Using
    End Function
End Class

''' <summary>Vestlusakna kasutajapõhised seaded: heli ja akna asukoht (%LOCALAPPDATA%\DxfSorter).</summary>
Friend NotInheritable Class ChatSettings
    Private Sub New()
    End Sub

    Private Shared Function FilePath(name As String) As String
        Return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DxfSorter", name)
    End Function

    Private Shared soundValue As Boolean?

    ''' <summary>Uue sõnumi heli (märguaken põhiaknas).</summary>
    Friend Shared Property SoundEnabled As Boolean
        Get
            If Not soundValue.HasValue Then soundValue = ReadText("heli.txt").Trim() <> "0"
            Return soundValue.Value
        End Get
        Set(value As Boolean)
            soundValue = value
            WriteText("heli.txt", If(value, "1", "0"))
        End Set
    End Property

    ''' <summary>Vestlusakna asukoht, suurus, suurendus ja loendi laius.</summary>
    Friend Shared Sub SaveWindow(bounds As Rectangle, maximized As Boolean, listWidth As Integer)
        WriteText("vestlus-aken.txt", String.Join(",", {bounds.X, bounds.Y, bounds.Width, bounds.Height, If(maximized, 1, 0), listWidth}.
                                                  Select(Function(value) value.ToString(CultureInfo.InvariantCulture))))
    End Sub

    Friend Shared Function LoadWindow() As (Bounds As Rectangle, Maximized As Boolean, ListWidth As Integer)?
        Dim parts = ReadText("vestlus-aken.txt").Trim().Split(","c)
        Dim values(5) As Integer
        If parts.Length <> 6 Then Return Nothing
        For i = 0 To 5
            If Not Integer.TryParse(parts(i), NumberStyles.Integer, CultureInfo.InvariantCulture, values(i)) Then Return Nothing
        Next
        Return (New Rectangle(values(0), values(1), values(2), values(3)), values(4) = 1, values(5))
    End Function

    Private Shared Function ReadText(name As String) As String
        Try
            Dim target = FilePath(name)
            Return If(File.Exists(target), File.ReadAllText(target), "")
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            Return ""
        End Try
    End Function

    Private Shared Sub WriteText(name As String, value As String)
        Try
            Dim target = FilePath(name)
            Directory.CreateDirectory(Path.GetDirectoryName(target))
            File.WriteAllText(target, value)
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            Diagnostics.EventInfo("Vestluse seaded", ex.Message)
        End Try
    End Sub
End Class
