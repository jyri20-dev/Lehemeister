Imports System.Collections.Generic
Imports System.Drawing
Imports System.Linq
Imports System.Windows.Forms

''' <summary>Üks loendi rida: jaotise pealkiri, vestlus, teema, fail või ettepanek. Kõik tekstid joonistatakse ise.</summary>
Friend NotInheritable Class ChatEntry
    ''' <summary>Valiku hoidmiseks uuendamisel.</summary>
    Public Property Id As String = ""
    Public Property Section As Boolean
    Public Property Title As String = ""
    Public Property Subtitle As String = ""
    ''' <summary>Kolmas rida (postkasti teemad).</summary>
    Public Property Preview As String = ""
    Public Property Time As String = ""
    Public Property AvatarName As String = ""
    Public Property AvatarKey As String = ""
    ''' <summary>Avatari asemel liigimärk (DXF, STEP …).</summary>
    Public Property KindLabel As String = ""
    Public Property KindColor As Color
    Public Property Online As Boolean
    Public Property Unread As Integer
    Public Property Pinned As Boolean
    Public Property Muted As Boolean
    Public Property Starred As Boolean
    Public Property HasFiles As Boolean
    Public Property Dimmed As Boolean
    ''' <summary>Tühi = olekut ei näidata.</summary>
    Public Property State As String = ""
    ''' <summary>Lühike silt paremal (nt "✓ Tehtud").</summary>
    Public Property Chip As String = ""
    ''' <summary>Teine rida esile (nt "kirjutab…").</summary>
    Public Property Accent As Boolean
    Public Property Indent As Integer
    ''' <summary>Saab mitme kirja valikus märkida (vestlus või teema, millel on sõnumeid).</summary>
    Public Property Checkable As Boolean
    Public Property Tag As Object
    Friend Top As Integer
    Friend Height As Integer
End Class

''' <summary>Vestluste, teemade, kanalite ja failide loend: joonistab ainult nähtavad read, seega kiire ka pika ajalooga.</summary>
Friend NotInheritable Class ChatListView
    Inherits Control

    Private ReadOnly scroll As New VScrollBar With {.Dock = DockStyle.Right, .Visible = False}
    Private ReadOnly actionButton As New Button With {.AutoSize = True, .Visible = False, .Tag = "primary"}
    Private entries As New List(Of ChatEntry)
    Private titleFont As Font
    Private boldFont As Font
    Private smallFont As Font
    Private badgeFont As Font
    Private selectedIdValue As String
    Private hoverIndex As Integer = -1
    Private contentHeight As Integer
    Private emptyTitle As String = ""
    Private emptyHint As String = ""

    ''' <summary>Kasutaja valis rea (hiir või klaviatuur).</summary>
    Public Event Picked(entry As ChatEntry)
    ''' <summary>Topeltklõps või Enter.</summary>
    Public Event Activated(entry As ChatEntry)
    Public Event MenuRequested(entry As ChatEntry, location As Point)
    Public Event EmptyActionClicked As EventHandler
    ''' <summary>Märgitud read muutusid (või valik lülitus sisse).</summary>
    Public Event CheckedChanged As EventHandler
    ''' <summary>Valiku ajal vajutati Delete.</summary>
    Public Event DeleteRequested As EventHandler

    ' ---- mitme rea valimine (1.17.0, kasutaja 23.12.2026: "mitu kirja korraga võtta ja kustutada või arhiveerida") ----
    Private ReadOnly checkedIds As New HashSet(Of String)(StringComparer.Ordinal)
    Private checkingValue As Boolean
    Private rangeAnchor As String

    ''' <summary>Linnukestega valik: klõps märgib rea, mitte ei ava seda.</summary>
    Public Property Checking As Boolean
        Get
            Return checkingValue
        End Get
        Set(value As Boolean)
            If checkingValue = value Then Return
            checkingValue = value
            checkedIds.Clear()
            rangeAnchor = Nothing
            Invalidate()
            RaiseEvent CheckedChanged(Me, EventArgs.Empty)
        End Set
    End Property

    ''' <summary>Märgitud read loendi järjekorras (ainult need, mis on praegu loendis).</summary>
    Public ReadOnly Property CheckedEntries As List(Of ChatEntry)
        Get
            Return entries.Where(Function(entry) Not entry.Section AndAlso checkedIds.Contains(entry.Id)).ToList()
        End Get
    End Property

    Public Sub SetChecked(id As String, value As Boolean)
        If Not checkingValue Then Return
        If value Then checkedIds.Add(id) Else checkedIds.Remove(id)
        rangeAnchor = id
        Invalidate()
        RaiseEvent CheckedChanged(Me, EventArgs.Empty)
    End Sub

    ''' <summary>Märgib kõik märgitavad read; kui kõik on juba märgitud, eemaldab märked.</summary>
    Public Sub CheckAll()
        If Not checkingValue Then Return
        Dim all = entries.Where(Function(entry) entry.Checkable).Select(Function(entry) entry.Id).ToList()
        If all.All(Function(id) checkedIds.Contains(id)) Then
            checkedIds.Clear()
        Else
            checkedIds.UnionWith(all)
        End If
        Invalidate()
        RaiseEvent CheckedChanged(Me, EventArgs.Empty)
    End Sub

    Private Sub CheckRange(fromId As String, toId As String)
        Dim first = entries.FindIndex(Function(entry) entry.Id = fromId)
        Dim last = entries.FindIndex(Function(entry) entry.Id = toId)
        If last < 0 Then Return
        If first < 0 Then first = last
        For index = Math.Min(first, last) To Math.Max(first, last)
            If entries(index).Checkable Then checkedIds.Add(entries(index).Id)
        Next
        Invalidate()
        RaiseEvent CheckedChanged(Me, EventArgs.Empty)
    End Sub

    ''' <summary>Kas Ctrl/Shift+klõps võib valiku alustada (põhiloendis jah).</summary>
    Public Property CanCheck As Boolean

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or
                 ControlStyles.ResizeRedraw Or ControlStyles.Selectable Or ControlStyles.StandardDoubleClick Or ControlStyles.StandardClick, True)
        TabStop = True
        AccessibleRole = AccessibleRole.List
        BackColor = ChatStyle.ListBack
        Controls.Add(actionButton)
        Controls.Add(scroll)
        ChatStyle.ThemeScrollBar(scroll)
        AddHandler scroll.ValueChanged, Sub() Invalidate()
        AddHandler actionButton.Click, Sub() RaiseEvent EmptyActionClicked(Me, EventArgs.Empty)
    End Sub

    Protected Overrides Sub OnFontChanged(e As EventArgs)
        MyBase.OnFontChanged(e)
        ResetFonts()
        Arrange()
    End Sub

    Private Sub ResetFonts()
        titleFont?.Dispose() : boldFont?.Dispose() : smallFont?.Dispose() : badgeFont?.Dispose()
        titleFont = New Font(Font.FontFamily, Font.SizeInPoints)
        boldFont = New Font(Font.FontFamily, Font.SizeInPoints, FontStyle.Bold)
        smallFont = New Font(Font.FontFamily, Math.Max(7.5F, Font.SizeInPoints - 1.75F))
        badgeFont = New Font(Font.FontFamily, Math.Max(7.0F, Font.SizeInPoints - 2.25F), FontStyle.Bold)
    End Sub

    Private Sub EnsureFonts()
        If titleFont Is Nothing Then ResetFonts()
    End Sub

    Public ReadOnly Property Items As IReadOnlyList(Of ChatEntry)
        Get
            Return entries
        End Get
    End Property

    ''' <summary>Uus sisu; valik jääb tunnuse järgi alles ja kerimiskoht võimalusel samaks.</summary>
    Public Sub SetEntries(value As List(Of ChatEntry), Optional keepScroll As Boolean = True)
        Dim anchorId As String = Nothing
        Dim anchorOffset = 0
        If keepScroll AndAlso scroll.Visible Then
            Dim first = entries.FirstOrDefault(Function(entry) Not entry.Section AndAlso entry.Top + entry.Height > scroll.Value)
            If first IsNot Nothing Then
                anchorId = first.Id
                anchorOffset = first.Top - scroll.Value
            End If
        End If
        Dim wasTop = Not scroll.Visible OrElse scroll.Value = 0
        entries = If(value, New List(Of ChatEntry))
        hoverIndex = -1
        ' Peidetud (otsinguga välja jäänud või kadunud) rida ei jää märgituks: tegevus käib ainult nähtava kohta.
        If checkingValue AndAlso checkedIds.RemoveWhere(Function(id) Not entries.Any(Function(entry) entry.Id = id)) > 0 Then
            RaiseEvent CheckedChanged(Me, EventArgs.Empty)
        End If
        Arrange()
        If Not keepScroll Then
            ScrollTo(0)
        ElseIf Not wasTop AndAlso anchorId IsNot Nothing Then
            Dim same = entries.FirstOrDefault(Function(entry) entry.Id = anchorId)
            If same IsNot Nothing Then ScrollTo(same.Top - anchorOffset)
        End If
        Invalidate()
    End Sub

    ''' <summary>Tühja loendi selgitus (ja soovi korral nupp).</summary>
    Public Sub SetEmpty(title As String, hint As String, Optional action As String = "")
        emptyTitle = title
        emptyHint = hint
        actionButton.Text = action
        Arrange()
        Invalidate()
    End Sub

    Public ReadOnly Property EmptyText As String
        Get
            Return emptyTitle
        End Get
    End Property

    Public ReadOnly Property EmptyActionVisible As Boolean
        Get
            Return actionButton.Visible
        End Get
    End Property

    Public Property SelectedId As String
        Get
            Return selectedIdValue
        End Get
        Set(value As String)
            If selectedIdValue = value Then Return
            selectedIdValue = value
            AccessibleDescription = If(SelectedEntry Is Nothing, "", SelectedEntry.Title & " " & SelectedEntry.Subtitle)
            Invalidate()
        End Set
    End Property

    Public ReadOnly Property SelectedEntry As ChatEntry
        Get
            Return entries.FirstOrDefault(Function(entry) Not entry.Section AndAlso entry.Id = selectedIdValue)
        End Get
    End Property

    Private Function RowHeight(entry As ChatEntry) As Integer
        Dim line = titleFont.Height
        If entry.Section Then Return line + LogicalToDeviceUnits(12)
        Return If(entry.Preview <> "", line * 3 + LogicalToDeviceUnits(20), line * 2 + LogicalToDeviceUnits(20))
    End Function

    Private Sub Arrange()
        If Not IsHandleCreated AndAlso Width = 0 Then Return
        EnsureFonts()
        Dim top = 0
        For Each entry In entries
            entry.Top = top
            entry.Height = RowHeight(entry)
            top += entry.Height
        Next
        contentHeight = top
        Dim visible = contentHeight > ClientSize.Height AndAlso ClientSize.Height > 0
        scroll.Visible = visible
        If visible Then
            scroll.Minimum = 0
            scroll.LargeChange = Math.Max(1, ClientSize.Height)
            scroll.SmallChange = titleFont.Height * 2
            scroll.Maximum = Math.Max(0, contentHeight - 1)
            ScrollTo(scroll.Value)
        ElseIf scroll.Value <> 0 Then
            scroll.Value = 0
        End If
        Dim showAction = entries.Count = 0 AndAlso actionButton.Text <> ""
        If showAction Then
            Dim size = actionButton.PreferredSize
            actionButton.Location = New Point(Math.Max(0, (ClientSize.Width - size.Width) \ 2), LogicalToDeviceUnits(64) + titleFont.Height * 4)
        End If
        actionButton.Visible = showAction
    End Sub

    Private Sub ScrollTo(value As Integer)
        If Not scroll.Visible Then Return
        Dim max = Math.Max(0, contentHeight - ClientSize.Height)
        scroll.Value = Math.Clamp(value, 0, max)
    End Sub

    Public Sub EnsureVisible(id As String)
        Dim entry = entries.FirstOrDefault(Function(item) Not item.Section AndAlso item.Id = id)
        If entry Is Nothing OrElse Not scroll.Visible Then Return
        If entry.Top < scroll.Value Then
            ScrollTo(entry.Top)
        ElseIf entry.Top + entry.Height > scroll.Value + ClientSize.Height Then
            ScrollTo(entry.Top + entry.Height - ClientSize.Height)
        End If
        Invalidate()
    End Sub

    Protected Overrides Sub OnSizeChanged(e As EventArgs)
        MyBase.OnSizeChanged(e)
        Arrange()
    End Sub

    Protected Overrides Sub OnHandleCreated(e As EventArgs)
        MyBase.OnHandleCreated(e)
        Arrange()
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        EnsureFonts()
        Dim g = e.Graphics
        g.Clear(ChatStyle.ListBack)
        Dim width = ClientSize.Width - If(scroll.Visible, scroll.Width, 0)
        If entries.Count = 0 Then
            PaintEmpty(g, width)
            Return
        End If
        Dim offset = If(scroll.Visible, scroll.Value, 0)
        For index = 0 To entries.Count - 1
            Dim entry = entries(index)
            If entry.Top + entry.Height < offset Then Continue For
            If entry.Top - offset > ClientSize.Height Then Exit For
            Dim box As New Rectangle(0, entry.Top - offset, width, entry.Height)
            If entry.Section Then
                PaintSection(g, entry, box)
            Else
                PaintRow(g, entry, box, index = hoverIndex)
            End If
        Next
        If Focused AndAlso ShowFocusCues Then
            Dim selected = SelectedEntry
            If selected IsNot Nothing Then
                ControlPaint.DrawFocusRectangle(g, New Rectangle(1, selected.Top - offset + 1, width - 2, selected.Height - 2))
            End If
        End If
    End Sub

    Private Sub PaintEmpty(g As Graphics, width As Integer)
        Dim margin = LogicalToDeviceUnits(18)
        Dim top = LogicalToDeviceUnits(40)
        If emptyTitle <> "" Then
            Dim size = TextRenderer.MeasureText(g, emptyTitle, boldFont, New Size(width - margin * 2, Integer.MaxValue), ChatStyle.WrapFlags Or TextFormatFlags.HorizontalCenter)
            TextRenderer.DrawText(g, emptyTitle, boldFont, New Rectangle(margin, top, width - margin * 2, size.Height), ChatStyle.Ink, ChatStyle.WrapFlags Or TextFormatFlags.HorizontalCenter)
            top += size.Height + LogicalToDeviceUnits(8)
        End If
        If emptyHint <> "" Then
            TextRenderer.DrawText(g, emptyHint, titleFont, New Rectangle(margin, top, width - margin * 2, titleFont.Height * 4), AppTheme.MutedText,
                                  ChatStyle.WrapFlags Or TextFormatFlags.HorizontalCenter)
        End If
    End Sub

    Private Sub PaintSection(g As Graphics, entry As ChatEntry, box As Rectangle)
        ChatStyle.DrawLine(g, entry.Title, badgeFont, New Rectangle(box.Left + LogicalToDeviceUnits(14), box.Top + LogicalToDeviceUnits(4),
                           box.Width - LogicalToDeviceUnits(20), box.Height - LogicalToDeviceUnits(4)), AppTheme.MutedText)
    End Sub

    Private Sub PaintRow(g As Graphics, entry As ChatEntry, box As Rectangle, hovered As Boolean)
        Dim selected = entry.Id = selectedIdValue
        Dim back = If(selected, ChatStyle.ListSelected, If(hovered, ChatStyle.ListHover, ChatStyle.ListBack))
        Using brush As New SolidBrush(back)
            g.FillRectangle(brush, box)
        End Using
        If entry.Unread > 0 AndAlso entry.Preview <> "" Then
            Using brush As New SolidBrush(ChatStyle.UnreadColor)
                g.FillRectangle(brush, box.Left, box.Top + LogicalToDeviceUnits(6), LogicalToDeviceUnits(3), box.Height - LogicalToDeviceUnits(12))
            End Using
        End If
        Dim margin = LogicalToDeviceUnits(12)
        Dim line = titleFont.Height
        Dim avatar = Math.Min(LogicalToDeviceUnits(40), line * 2 + LogicalToDeviceUnits(2))
        Dim indent = entry.Indent * LogicalToDeviceUnits(18)
        Dim left = box.Left + margin + indent
        Dim avatarTop = If(entry.Preview <> "", box.Top + LogicalToDeviceUnits(10), box.Top + (box.Height - avatar) \ 2)
        Dim picture As New Rectangle(left, avatarTop, avatar, avatar)
        If checkingValue Then
            Dim size = LogicalToDeviceUnits(18)
            PaintCheck(g, New Rectangle(picture.Left, picture.Top + (picture.Height - size) \ 2, size, size), entry)
            picture.X += size + LogicalToDeviceUnits(10)
        End If
        If entry.KindLabel <> "" Then
            ChatStyle.FillRound(g, picture, LogicalToDeviceUnits(7), entry.KindColor)
            TextRenderer.DrawText(g, entry.KindLabel, badgeFont, picture, Color.White, ChatStyle.CenterFlags)
        ElseIf entry.AvatarKey <> "" Then
            ChatStyle.DrawAvatar(g, picture, entry.AvatarName, entry.AvatarKey, boldFont, entry.Online, back)
        End If
        Dim textLeft = picture.Right + LogicalToDeviceUnits(10)
        Dim right = box.Right - LogicalToDeviceUnits(10)
        Dim top = box.Top + LogicalToDeviceUnits(9)
        Dim ink = If(entry.Dimmed, AppTheme.MutedText, ChatStyle.Ink)

        ' 1. rida: nimi ja kellaaeg.
        Dim timeWidth = 0
        If entry.Time <> "" Then
            timeWidth = ChatStyle.LineWidth(g, entry.Time, smallFont) + 1
            ChatStyle.DrawLine(g, entry.Time, smallFont, New Rectangle(right - timeWidth, top, timeWidth + 1, line),
                               If(entry.Unread > 0, ChatStyle.UnreadColor, AppTheme.MutedText))
        End If
        ChatStyle.DrawLine(g, entry.Title, If(entry.Unread > 0, boldFont, titleFont),
                           New Rectangle(textLeft, top, right - timeWidth - textLeft - LogicalToDeviceUnits(6), line), ink)

        ' 2. rida: teema või viimane sõnum; paremal märgid.
        top += line + LogicalToDeviceUnits(2)
        Dim secondRight = right
        If entry.Preview = "" Then secondRight = PaintMarks(g, entry, secondRight, top, line, back)
        ChatStyle.DrawLine(g, entry.Subtitle, If(entry.Preview <> "" AndAlso entry.Unread > 0, boldFont, titleFont),
                           New Rectangle(textLeft, top, secondRight - textLeft - LogicalToDeviceUnits(4), line),
                           If(entry.Accent, ChatStyle.Accent, If(entry.Preview <> "", ink, AppTheme.MutedText)))
        If entry.Preview <> "" Then
            top += line + LogicalToDeviceUnits(2)
            Dim thirdRight = PaintMarks(g, entry, right, top, line, back)
            ChatStyle.DrawLine(g, entry.Preview, titleFont, New Rectangle(textLeft, top, thirdRight - textLeft - LogicalToDeviceUnits(4), line), AppTheme.MutedText)
        End If
        Using pen As New Pen(ChatStyle.LineColor)
            g.DrawLine(pen, textLeft, box.Bottom - 1, box.Right, box.Bottom - 1)
        End Using
    End Sub

    ''' <summary>Paremalt vasakule: lugemata arv, silt, olek, täht, manus, vaigistus, kinnitus. Tagastab vaba ruumi parema serva.</summary>
    Private Function PaintMarks(g As Graphics, entry As ChatEntry, right As Integer, top As Integer, line As Integer, back As Color) As Integer
        Dim x = right
        Dim icon = LogicalToDeviceUnits(14)
        Dim gap = LogicalToDeviceUnits(5)
        Dim center = top + line \ 2
        If entry.Unread > 0 Then
            x -= ChatStyle.DrawBadge(g, entry.Unread, badgeFont, x, center, If(entry.Muted, AppTheme.MutedText, ChatStyle.UnreadColor)) + gap
        End If
        If entry.Chip <> "" Then
            Dim measured = ChatStyle.Measure(entry.Chip, badgeFont)
            Dim chip As New Rectangle(x - measured.Width - LogicalToDeviceUnits(10), center - measured.Height \ 2 - 1, measured.Width + LogicalToDeviceUnits(10), measured.Height + 2)
            ChatStyle.FillRound(g, chip, chip.Height \ 2, ChatStyle.Blend(back, ChatStyle.StateColor("solved"), 0.22))
            TextRenderer.DrawText(g, entry.Chip, badgeFont, chip, ChatStyle.Ink, ChatStyle.CenterFlags)
            x = chip.Left - gap
        End If
        If entry.State <> "" Then
            Dim dot = LogicalToDeviceUnits(9)
            Dim previous = g.SmoothingMode
            g.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias
            Using brush As New SolidBrush(ChatStyle.StateColor(entry.State))
                g.FillEllipse(brush, x - dot, center - dot \ 2, dot, dot)
            End Using
            g.SmoothingMode = previous
            x -= dot + gap
        End If
        For Each mark In {(Show:=entry.Starred, Glyph:=ChatGlyph.StarFilled, Ink:=Color.FromArgb(240, 175, 20)),
                          (Show:=entry.HasFiles, Glyph:=ChatGlyph.Clip, Ink:=AppTheme.MutedText),
                          (Show:=entry.Muted, Glyph:=ChatGlyph.BellOff, Ink:=AppTheme.MutedText),
                          (Show:=entry.Pinned, Glyph:=ChatGlyph.Pin, Ink:=AppTheme.MutedText)}
            If Not mark.Show Then Continue For
            ChatStyle.DrawGlyph(g, mark.Glyph, New Rectangle(x - icon, center - icon \ 2, icon, icon), mark.Ink)
            x -= icon + gap
        Next
        Return x
    End Function

    Private Sub PaintCheck(g As Graphics, box As Rectangle, entry As ChatEntry)
        If Not entry.Checkable Then Return
        Dim previous = g.SmoothingMode
        g.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias
        If checkedIds.Contains(entry.Id) Then
            ChatStyle.FillRound(g, box, LogicalToDeviceUnits(5), ChatStyle.Accent)
            Using pen As New Pen(Color.White, Math.Max(2.0F, box.Width / 9.0F))
                g.DrawLines(pen, {New PointF(box.Left + box.Width * 0.22F, box.Top + box.Height * 0.52F),
                                  New PointF(box.Left + box.Width * 0.43F, box.Top + box.Height * 0.72F),
                                  New PointF(box.Left + box.Width * 0.78F, box.Top + box.Height * 0.3F)})
            End Using
        Else
            Using pen As New Pen(AppTheme.MutedText, Math.Max(1.5F, box.Width / 12.0F))
                g.DrawRectangle(pen, box.Left + 1, box.Top + 1, box.Width - 3, box.Height - 3)
            End Using
        End If
        g.SmoothingMode = previous
    End Sub

    Private Function IndexAt(y As Integer) As Integer
        Dim offset = If(scroll.Visible, scroll.Value, 0)
        Return entries.FindIndex(Function(entry) y + offset >= entry.Top AndAlso y + offset < entry.Top + entry.Height)
    End Function

    Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
        MyBase.OnMouseMove(e)
        Dim index = IndexAt(e.Y)
        If index >= 0 AndAlso entries(index).Section Then index = -1
        If index <> hoverIndex Then
            hoverIndex = index
            Cursor = If(index < 0, Cursors.Default, Cursors.Hand)
            Invalidate()
        End If
    End Sub

    Protected Overrides Sub OnMouseLeave(e As EventArgs)
        MyBase.OnMouseLeave(e)
        hoverIndex = -1
        Invalidate()
    End Sub

    Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
        MyBase.OnMouseDown(e)
        Focus()
        Dim index = IndexAt(e.Y)
        If index < 0 OrElse entries(index).Section Then Return
        Dim entry = entries(index)
        If e.Button = MouseButtons.Left Then
            Dim control = (ModifierKeys And Keys.Control) = Keys.Control
            Dim shift = (ModifierKeys And Keys.Shift) = Keys.Shift
            If checkingValue Then
                If Not entry.Checkable Then Return
                If shift Then CheckRange(rangeAnchor, entry.Id) Else SetChecked(entry.Id, Not checkedIds.Contains(entry.Id))
            ElseIf CanCheck AndAlso entry.Checkable AndAlso (control OrElse shift) Then
                Dim current = SelectedEntry
                Checking = True
                If current IsNot Nothing AndAlso current.Checkable Then
                    checkedIds.Add(current.Id)
                    rangeAnchor = current.Id
                End If
                If shift Then CheckRange(rangeAnchor, entry.Id) Else SetChecked(entry.Id, True)
            Else
                Pick(entry)
            End If
        ElseIf e.Button = MouseButtons.Right Then
            RaiseEvent MenuRequested(entry, e.Location)
        End If
    End Sub

    Protected Overrides Sub OnMouseDoubleClick(e As MouseEventArgs)
        MyBase.OnMouseDoubleClick(e)
        Dim index = IndexAt(e.Y)
        If checkingValue Then
            ' Kiire teine klõps märgib uuesti (muidu jääks iga teine klõps vahele).
            If e.Button = MouseButtons.Left AndAlso index >= 0 AndAlso entries(index).Checkable Then SetChecked(entries(index).Id, Not checkedIds.Contains(entries(index).Id))
            Return
        End If
        If e.Button = MouseButtons.Left AndAlso index >= 0 AndAlso Not entries(index).Section Then RaiseEvent Activated(entries(index))
    End Sub

    Private Sub Pick(entry As ChatEntry)
        SelectedId = entry.Id
        EnsureVisible(entry.Id)
        RaiseEvent Picked(entry)
    End Sub

    Protected Overrides Sub OnMouseWheel(e As MouseEventArgs)
        MyBase.OnMouseWheel(e)
        If Not scroll.Visible Then Return
        EnsureFonts()
        ScrollTo(scroll.Value - Math.Sign(e.Delta) * titleFont.Height * 4)
        hoverIndex = IndexAt(e.Y)
        Invalidate()
    End Sub

    Protected Overrides Function IsInputKey(keyData As Keys) As Boolean
        Select Case keyData
            Case Keys.Up, Keys.Down, Keys.Home, Keys.End, Keys.PageUp, Keys.PageDown, Keys.Enter
                Return True
            Case Keys.Space, Keys.Delete, Keys.Control Or Keys.A
                If checkingValue Then Return True
        End Select
        Return MyBase.IsInputKey(keyData)
    End Function

    Protected Overrides Sub OnKeyDown(e As KeyEventArgs)
        MyBase.OnKeyDown(e)
        Dim rows = entries.Where(Function(entry) Not entry.Section).ToList()
        If rows.Count = 0 Then Return
        Dim current = rows.FindIndex(Function(entry) entry.Id = selectedIdValue)
        Dim page = Math.Max(1, ClientSize.Height \ Math.Max(1, rows(0).Height))
        If checkingValue Then
            If e.KeyCode = Keys.Space OrElse e.KeyCode = Keys.Enter Then
                If current >= 0 AndAlso rows(current).Checkable Then SetChecked(rows(current).Id, Not checkedIds.Contains(rows(current).Id))
                e.Handled = True
                e.SuppressKeyPress = True
                Return
            ElseIf e.KeyCode = Keys.Delete Then
                RaiseEvent DeleteRequested(Me, EventArgs.Empty)
                e.Handled = True
                Return
            ElseIf e.Control AndAlso e.KeyCode = Keys.A Then
                CheckAll()
                e.Handled = True
                Return
            End If
        End If
        Dim target As Integer
        Select Case e.KeyCode
            Case Keys.Down : target = Math.Min(rows.Count - 1, current + 1)
            Case Keys.Up : target = Math.Max(0, current - 1)
            Case Keys.PageDown : target = Math.Min(rows.Count - 1, Math.Max(0, current) + page)
            Case Keys.PageUp : target = Math.Max(0, current - page)
            Case Keys.Home : target = 0
            Case Keys.End : target = rows.Count - 1
            Case Keys.Enter
                If current >= 0 Then RaiseEvent Activated(rows(current))
                e.Handled = True
                Return
            Case Keys.Apps
                If current >= 0 Then RaiseEvent MenuRequested(rows(current), New Point(LogicalToDeviceUnits(40), rows(current).Top - If(scroll.Visible, scroll.Value, 0)))
                e.Handled = True
                Return
            Case Else
                Return
        End Select
        e.Handled = True
        If target < 0 OrElse target >= rows.Count Then Return
        If Not checkingValue Then
            Pick(rows(target))
        Else
            ' Valiku ajal liigub ainult valikuraam; kirja ei avata.
            SelectedId = rows(target).Id
            EnsureVisible(rows(target).Id)
        End If
    End Sub

    Protected Overrides Sub OnGotFocus(e As EventArgs)
        MyBase.OnGotFocus(e)
        Invalidate()
    End Sub

    Protected Overrides Sub OnLostFocus(e As EventArgs)
        MyBase.OnLostFocus(e)
        Invalidate()
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then
            titleFont?.Dispose() : boldFont?.Dispose() : smallFont?.Dispose() : badgeFont?.Dispose()
        End If
        MyBase.Dispose(disposing)
    End Sub
End Class
