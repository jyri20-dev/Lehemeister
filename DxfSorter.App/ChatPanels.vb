Imports System.Collections.Generic
Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.IO
Imports System.Linq
Imports System.Windows.Forms

''' <summary>Filtrinupud pillidena (reavahetusega, kui ei mahu).</summary>
Friend NotInheritable Class ChatChips
    Inherits Control

    Friend NotInheritable Class Chip
        Public Property Key As String = ""
        Public Property Caption As String = ""
        Public Property Count As Integer
        Friend Box As Rectangle
    End Class

    Private ReadOnly items As New List(Of Chip)
    Private selectedKey As String = ""
    Private hover As Chip
    Private focusIndex As Integer

    Public Event Chosen(key As String)

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or
                 ControlStyles.ResizeRedraw Or ControlStyles.Selectable, True)
        TabStop = True
        AccessibleRole = AccessibleRole.PageTabList
        Margin = New Padding(0, 0, 0, 6)
        Height = 10
    End Sub

    Public Sub SetItems(entries As IEnumerable(Of (Key As String, Caption As String, Count As Integer)), selected As String)
        items.Clear()
        For Each entry In entries
            items.Add(New Chip With {.Key = entry.Key, .Caption = ChatStyle.T(entry.Caption), .Count = entry.Count})
        Next
        selectedKey = selected
        focusIndex = Math.Max(0, items.FindIndex(Function(item) item.Key = selected))
        hover = Nothing
        Arrange()
        Invalidate()
    End Sub

    Public ReadOnly Property Selected As String
        Get
            Return selectedKey
        End Get
    End Property

    Private Function Caption(chip As Chip) As String
        Return chip.Caption & If(chip.Count > 0, "  " & If(chip.Count > 99, "99+", chip.Count.ToString()), "")
    End Function

    Private Sub Arrange()
        Dim x = 0, y = 0
        Dim height = Font.Height + LogicalToDeviceUnits(8)
        Dim gap = LogicalToDeviceUnits(5)
        For Each chip In items
            Dim width = ChatStyle.Measure(Caption(chip), Font).Width + LogicalToDeviceUnits(18)
            If x > 0 AndAlso x + width > ClientSize.Width Then
                x = 0
                y += height + gap
            End If
            chip.Box = New Rectangle(x, y, width, height)
            x += width + gap
        Next
        Dim wanted = If(items.Count = 0, 0, y + height + LogicalToDeviceUnits(2))
        If Me.Height <> wanted Then Me.Height = wanted
        AccessibleDescription = items.FirstOrDefault(Function(item) item.Key = selectedKey)?.Caption
    End Sub

    Protected Overrides Sub OnSizeChanged(e As EventArgs)
        MyBase.OnSizeChanged(e)
        Arrange()
    End Sub

    Protected Overrides Sub OnFontChanged(e As EventArgs)
        MyBase.OnFontChanged(e)
        Arrange()
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics
        g.Clear(BackColor)
        For index = 0 To items.Count - 1
            Dim chip = items(index)
            Dim active = chip.Key = selectedKey
            Dim fill = If(active, ChatStyle.Accent, If(chip Is hover, ChatStyle.ListHover, ChatStyle.InsetBack))
            ChatStyle.FillRound(g, chip.Box, chip.Box.Height \ 2, fill)
            If Not active Then ChatStyle.StrokeRound(g, New Rectangle(chip.Box.X, chip.Box.Y, chip.Box.Width - 1, chip.Box.Height - 1), chip.Box.Height \ 2, ChatStyle.LineColor)
            TextRenderer.DrawText(g, Caption(chip), Font, chip.Box, If(active, Color.White, ChatStyle.Ink), ChatStyle.CenterFlags)
            If Focused AndAlso ShowFocusCues AndAlso index = focusIndex Then ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(chip.Box, -3, -3))
        Next
    End Sub

    Private Function ChipAt(point As Point) As Chip
        Return items.FirstOrDefault(Function(chip) chip.Box.Contains(point))
    End Function

    Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
        MyBase.OnMouseMove(e)
        Dim chip = ChipAt(e.Location)
        If chip Is hover Then Return
        hover = chip
        Cursor = If(chip Is Nothing, Cursors.Default, Cursors.Hand)
        Invalidate()
    End Sub

    Protected Overrides Sub OnMouseLeave(e As EventArgs)
        MyBase.OnMouseLeave(e)
        hover = Nothing
        Invalidate()
    End Sub

    Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
        MyBase.OnMouseDown(e)
        Dim chip = ChipAt(e.Location)
        If e.Button = MouseButtons.Left AndAlso chip IsNot Nothing Then Choose(chip.Key)
    End Sub

    Public Sub Choose(key As String)
        If Not items.Any(Function(chip) chip.Key = key) Then Return
        selectedKey = key
        focusIndex = items.FindIndex(Function(chip) chip.Key = key)
        Invalidate()
        RaiseEvent Chosen(key)
    End Sub

    Protected Overrides Function IsInputKey(keyData As Keys) As Boolean
        Return keyData = Keys.Left OrElse keyData = Keys.Right OrElse keyData = Keys.Enter OrElse MyBase.IsInputKey(keyData)
    End Function

    Protected Overrides Sub OnKeyDown(e As KeyEventArgs)
        MyBase.OnKeyDown(e)
        If items.Count = 0 Then Return
        If e.KeyCode = Keys.Left Then
            focusIndex = (focusIndex + items.Count - 1) Mod items.Count
        ElseIf e.KeyCode = Keys.Right Then
            focusIndex = (focusIndex + 1) Mod items.Count
        ElseIf e.KeyCode = Keys.Enter OrElse e.KeyCode = Keys.Space Then
            Choose(items(focusIndex).Key)
        Else
            Return
        End If
        e.Handled = True
        Invalidate()
    End Sub

    Protected Overrides Sub OnGotFocus(e As EventArgs)
        MyBase.OnGotFocus(e)
        Invalidate()
    End Sub

    Protected Overrides Sub OnLostFocus(e As EventArgs)
        MyBase.OnLostFocus(e)
        Invalidate()
    End Sub
End Class

''' <summary>Parema paani sakid: Vestlus, Arutelud, Manused, Painutuse andmed.</summary>
Friend NotInheritable Class ChatTabs
    Inherits Control

    Friend NotInheritable Class TabEntry
        Public Property Key As String = ""
        Public Property Caption As String = ""
        Friend Box As Rectangle
    End Class

    Private ReadOnly items As New List(Of TabEntry)
    Private selectedKey As String = ""
    Private hover As TabEntry
    Private boldFont As Font

    Public Event Chosen(key As String)

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or
                 ControlStyles.ResizeRedraw Or ControlStyles.Selectable, True)
        TabStop = True
        AccessibleRole = AccessibleRole.PageTabList
        Margin = Padding.Empty
    End Sub

    Public Sub SetItems(entries As IEnumerable(Of (Key As String, Caption As String)), selected As String)
        items.Clear()
        For Each entry In entries
            items.Add(New TabEntry With {.Key = entry.Key, .Caption = entry.Caption})
        Next
        selectedKey = selected
        hover = Nothing
        Height = Font.Height + LogicalToDeviceUnits(16)
        Arrange()
        Invalidate()
    End Sub

    Public Property Selected As String
        Get
            Return selectedKey
        End Get
        Set(value As String)
            selectedKey = value
            AccessibleDescription = items.FirstOrDefault(Function(item) item.Key = value)?.Caption
            Invalidate()
        End Set
    End Property

    Public Function Has(key As String) As Boolean
        Return items.Any(Function(item) item.Key = key)
    End Function

    Private Sub EnsureFont()
        If boldFont Is Nothing Then boldFont = New Font(Font, FontStyle.Bold)
    End Sub

    Protected Overrides Sub OnFontChanged(e As EventArgs)
        MyBase.OnFontChanged(e)
        boldFont?.Dispose()
        boldFont = Nothing
        Height = Font.Height + LogicalToDeviceUnits(16)
        Arrange()
    End Sub

    Private Sub Arrange()
        EnsureFont()
        Dim x = LogicalToDeviceUnits(12)
        For Each item In items
            Dim width = ChatStyle.Measure(item.Caption, boldFont).Width + LogicalToDeviceUnits(20)
            item.Box = New Rectangle(x, 0, width, Height)
            x += width + LogicalToDeviceUnits(4)
        Next
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        EnsureFont()
        Dim g = e.Graphics
        g.Clear(ChatStyle.HeaderBack)
        For Each item In items
            Dim active = item.Key = selectedKey
            If item Is hover AndAlso Not active Then ChatStyle.FillRound(g, New Rectangle(item.Box.X, 3, item.Box.Width, item.Box.Height - 8), LogicalToDeviceUnits(6), ChatStyle.ListHover)
            TextRenderer.DrawText(g, item.Caption, If(active, boldFont, Font), item.Box, If(active, ChatStyle.Ink, AppTheme.MutedText), ChatStyle.CenterFlags)
            If active Then
                ChatStyle.FillRound(g, New Rectangle(item.Box.Left + LogicalToDeviceUnits(6), Height - LogicalToDeviceUnits(3), item.Box.Width - LogicalToDeviceUnits(12),
                                    LogicalToDeviceUnits(3)), 2, ChatStyle.Accent)
                If Focused AndAlso ShowFocusCues Then ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(item.Box, -4, -5))
            End If
        Next
        Using pen As New Pen(ChatStyle.LineColor)
            g.DrawLine(pen, 0, Height - 1, Width, Height - 1)
        End Using
    End Sub

    Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
        MyBase.OnMouseMove(e)
        Dim item = items.FirstOrDefault(Function(entry) entry.Box.Contains(e.Location))
        If item Is hover Then Return
        hover = item
        Cursor = If(item Is Nothing, Cursors.Default, Cursors.Hand)
        Invalidate()
    End Sub

    Protected Overrides Sub OnMouseLeave(e As EventArgs)
        MyBase.OnMouseLeave(e)
        hover = Nothing
        Invalidate()
    End Sub

    Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
        MyBase.OnMouseDown(e)
        Dim item = items.FirstOrDefault(Function(entry) entry.Box.Contains(e.Location))
        If e.Button = MouseButtons.Left AndAlso item IsNot Nothing Then Choose(item.Key)
    End Sub

    Public Sub Choose(key As String)
        If Not Has(key) Then Return
        Selected = key
        RaiseEvent Chosen(key)
    End Sub

    Protected Overrides Function IsInputKey(keyData As Keys) As Boolean
        Return keyData = Keys.Left OrElse keyData = Keys.Right OrElse MyBase.IsInputKey(keyData)
    End Function

    Protected Overrides Sub OnKeyDown(e As KeyEventArgs)
        MyBase.OnKeyDown(e)
        If items.Count = 0 OrElse (e.KeyCode <> Keys.Left AndAlso e.KeyCode <> Keys.Right) Then Return
        Dim index = items.FindIndex(Function(item) item.Key = selectedKey)
        index = (Math.Max(0, index) + If(e.KeyCode = Keys.Left, items.Count - 1, 1)) Mod items.Count
        e.Handled = True
        Choose(items(index).Key)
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
        If disposing Then boldFont?.Dispose()
        MyBase.Dispose(disposing)
    End Sub
End Class

''' <summary>Oleku pill "● Ootel ▾" (klõps avab valiku).</summary>
Friend NotInheritable Class ChatPill
    Inherits Button

    Public Property State As String = "waiting"
    Private hover As Boolean

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer, True)
        FlatStyle = FlatStyle.Flat
        FlatAppearance.BorderSize = 0
        Cursor = Cursors.Hand
        Tag = "icon"
    End Sub

    Public Sub ShowState(value As String)
        State = value
        Text = ChatStyle.StateName(value)
        AccessibleName = ChatStyle.T("Muuda vestluse olekut") & ": " & Text
        Size = PreferredPill()
        Invalidate()
    End Sub

    Public Function PreferredPill() As Size
        Dim measured = ChatStyle.Measure(Text, Font)
        Return New Size(measured.Width + LogicalToDeviceUnits(48), Font.Height + LogicalToDeviceUnits(10))
    End Function

    ' Oma joonistus: eelistatud suurus on pilli enda oma (mitte tavalise nupu oma).
    Public Overrides Function GetPreferredSize(proposedSize As Size) As Size
        Return PreferredPill()
    End Function

    Protected Overrides Sub OnMouseEnter(e As EventArgs)
        hover = True
        Invalidate()
        MyBase.OnMouseEnter(e)
    End Sub

    Protected Overrides Sub OnMouseLeave(e As EventArgs)
        hover = False
        Invalidate()
        MyBase.OnMouseLeave(e)
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics
        g.Clear(If(Parent Is Nothing, ChatStyle.HeaderBack, Parent.BackColor))
        Dim box As New Rectangle(0, 0, Width - 1, Height - 1)
        ChatStyle.FillRound(g, box, Height \ 2, ChatStyle.Blend(ChatStyle.HeaderBack, ChatStyle.StateColor(State), If(hover, 0.3, 0.18)))
        Dim dot = LogicalToDeviceUnits(10)
        g.SmoothingMode = SmoothingMode.AntiAlias
        Using brush As New SolidBrush(ChatStyle.StateColor(State))
            g.FillEllipse(brush, LogicalToDeviceUnits(10), (Height - dot) \ 2, dot, dot)
        End Using
        TextRenderer.DrawText(g, Text, Font, New Rectangle(LogicalToDeviceUnits(22), 0, Width - LogicalToDeviceUnits(40), Height), ChatStyle.Ink, ChatStyle.CenterFlags)
        ' Noolekolmnurk joonistatuna (sümbol ▾ puudub mõnes fondis).
        Dim half = LogicalToDeviceUnits(4)
        Dim x = Width - LogicalToDeviceUnits(13), y = Height \ 2 - half \ 2
        Using brush As New SolidBrush(ChatStyle.Ink)
            g.FillPolygon(brush, {New Point(x - half, y), New Point(x + half, y), New Point(x, y + half)})
        End Using
        If Focused AndAlso ShowFocusCues Then ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(box, -3, -3))
    End Sub
End Class

''' <summary>Parema paani päis: avatar, nimi, alamtekst (võrgus, kirjutab…, osalejad) ja nupud.</summary>
Friend NotInheritable Class ChatHeader
    Inherits Control

    Public Property Title As String = ""
    Public Property Subtitle As String = ""
    Public Property SubtitleAccent As Boolean
    Public Property AvatarName As String = ""
    Public Property AvatarKey As String = ""
    Public Property Online As Boolean

    Private titleFont As Font
    Private ReadOnly buttons As New List(Of Control)

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
        Margin = Padding.Empty
        Dock = DockStyle.Fill
    End Sub

    ''' <summary>Paremal servas olevad nupud (järjekord vasakult paremale).</summary>
    Public Sub SetButtons(ParamArray controls As Control())
        buttons.Clear()
        buttons.AddRange(controls)
        For Each control In controls
            Me.Controls.Add(control)
        Next
    End Sub

    Public Sub ShowContent(title As String, subtitle As String, avatarName As String, avatarKey As String, online As Boolean, accent As Boolean)
        Me.Title = title
        Me.Subtitle = subtitle
        Me.AvatarName = avatarName
        Me.AvatarKey = avatarKey
        Me.Online = online
        SubtitleAccent = accent
        AccessibleName = title
        AccessibleDescription = subtitle
        PerformLayout()
        Invalidate()
    End Sub

    Public Function PreferredHeight() As Integer
        EnsureFont()
        Return Math.Max(titleFont.Height + Font.Height + LogicalToDeviceUnits(20), LogicalToDeviceUnits(58))
    End Function

    Private Sub EnsureFont()
        If titleFont Is Nothing Then titleFont = New Font(Font.FontFamily, Font.SizeInPoints + 2.5F, FontStyle.Bold)
    End Sub

    Protected Overrides Sub OnFontChanged(e As EventArgs)
        MyBase.OnFontChanged(e)
        titleFont?.Dispose()
        titleFont = Nothing
    End Sub

    Protected Overrides Sub OnLayout(levent As LayoutEventArgs)
        MyBase.OnLayout(levent)
        Dim right = ClientSize.Width - LogicalToDeviceUnits(10)
        For Each control In buttons.AsEnumerable().Reverse()
            If Not control.Visible Then Continue For
            Dim size = If(TypeOf control Is ChatIconButton, New Size(LogicalToDeviceUnits(34), LogicalToDeviceUnits(34)),
                          If(TypeOf control Is ChatPill, DirectCast(control, ChatPill).PreferredPill(), control.PreferredSize))
            control.Size = size
            control.Location = New Point(right - size.Width, (ClientSize.Height - size.Height) \ 2)
            right -= size.Width + LogicalToDeviceUnits(6)
        Next
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        EnsureFont()
        Dim g = e.Graphics
        g.Clear(ChatStyle.HeaderBack)
        Dim side = Math.Min(Height - LogicalToDeviceUnits(14), LogicalToDeviceUnits(42))
        Dim left = LogicalToDeviceUnits(16)
        If AvatarKey <> "" Then
            ChatStyle.DrawAvatar(g, New Rectangle(left, (Height - side) \ 2, side, side), AvatarName, AvatarKey, titleFont, Online, ChatStyle.HeaderBack)
            left += side + LogicalToDeviceUnits(12)
        End If
        Dim right = ClientSize.Width - LogicalToDeviceUnits(10)
        Dim visible = buttons.Where(Function(control) control.Visible).ToList()
        If visible.Count > 0 Then right = visible.Min(Function(control) control.Left) - LogicalToDeviceUnits(10)
        Dim top = (Height - titleFont.Height - Font.Height - LogicalToDeviceUnits(2)) \ 2
        ChatStyle.DrawLine(g, Title, titleFont, New Rectangle(left, top, right - left, titleFont.Height), ChatStyle.Ink)
        ChatStyle.DrawLine(g, Subtitle, Font, New Rectangle(left, top + titleFont.Height + LogicalToDeviceUnits(2), right - left, Font.Height),
                           If(SubtitleAccent, ChatStyle.Accent, AppTheme.MutedText))
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then titleFont?.Dispose()
        MyBase.Dispose(disposing)
    End Sub
End Class

''' <summary>Tühi parem paan: "Vali vestlus" või kanali / otsingu selgitus.</summary>
Friend NotInheritable Class ChatEmptyView
    Inherits Control

    Private ReadOnly action As New Button With {.AutoSize = True, .Tag = "primary", .Visible = False}
    Private titleFont As Font
    Private headingText As String = ""
    Private hint As String = ""
    Private glyph As ChatGlyph = ChatGlyph.Chats

    Public Event ActionClicked As EventHandler

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
        Dock = DockStyle.Fill
        Controls.Add(action)
        AddHandler action.Click, Sub() RaiseEvent ActionClicked(Me, EventArgs.Empty)
    End Sub

    Public Sub ShowMessage(picture As ChatGlyph, title As String, text As String, Optional actionText As String = "")
        glyph = picture
        headingText = title
        hint = text
        action.Text = actionText
        action.Visible = actionText <> ""
        AccessibleName = title
        AccessibleDescription = text
        PerformLayout()
        Invalidate()
    End Sub

    Public ReadOnly Property Heading As String
        Get
            Return headingText
        End Get
    End Property

    Private Sub EnsureFont()
        If titleFont Is Nothing Then titleFont = New Font(Font.FontFamily, Font.SizeInPoints + 6.0F, FontStyle.Bold)
    End Sub

    Private Function TopOfText() As Integer
        Return Math.Max(LogicalToDeviceUnits(20), Height \ 2 - LogicalToDeviceUnits(110))
    End Function

    Protected Overrides Sub OnLayout(levent As LayoutEventArgs)
        MyBase.OnLayout(levent)
        If Not action.Visible OrElse Width <= 0 Then Return
        EnsureFont()
        Dim size = action.PreferredSize
        action.Location = New Point((Width - size.Width) \ 2, TopOfText() + LogicalToDeviceUnits(96) + titleFont.Height * 2 + Font.Height * 3)
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        EnsureFont()
        Dim g = e.Graphics
        g.Clear(ChatStyle.PaneBack)
        Dim top = TopOfText()
        Dim icon = LogicalToDeviceUnits(64)
        Dim circle As New Rectangle((Width - icon - LogicalToDeviceUnits(24)) \ 2, top, icon + LogicalToDeviceUnits(24), icon + LogicalToDeviceUnits(24))
        g.SmoothingMode = SmoothingMode.AntiAlias
        Using brush As New SolidBrush(ChatStyle.Blend(ChatStyle.PaneBack, ChatStyle.Accent, 0.12))
            g.FillEllipse(brush, circle)
        End Using
        ChatStyle.DrawGlyph(g, glyph, Rectangle.Inflate(circle, -LogicalToDeviceUnits(22), -LogicalToDeviceUnits(22)), ChatStyle.Accent)
        top = circle.Bottom + LogicalToDeviceUnits(16)
        Dim column = Math.Min(Width - LogicalToDeviceUnits(40), LogicalToDeviceUnits(520))
        Dim flags = ChatStyle.WrapFlags Or TextFormatFlags.HorizontalCenter
        Dim measured = TextRenderer.MeasureText(g, headingText, titleFont, New Size(column, Integer.MaxValue), flags)
        TextRenderer.DrawText(g, headingText, titleFont, New Rectangle((Width - column) \ 2, top, column, measured.Height), ChatStyle.Ink, flags)
        top += measured.Height + LogicalToDeviceUnits(8)
        TextRenderer.DrawText(g, hint, Font, New Rectangle((Width - column) \ 2, top, column, Font.Height * 3), AppTheme.MutedText, flags)
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then titleFont?.Dispose()
        MyBase.Dispose(disposing)
    End Sub
End Class

''' <summary>Lõigud (tekst, font, värv) reavahetusega; kasutaja sisu joonistatakse ise.</summary>
Friend NotInheritable Class ChatParagraphs
    Inherits Control

    Private ReadOnly lines As New List(Of (Text As String, Bold As Boolean, Large As Boolean, Ink As Color, Gap As Integer))
    Private boldFont As Font
    Private largeFont As Font

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
    End Sub

    Public Sub SetLines(value As IEnumerable(Of (Text As String, Bold As Boolean, Large As Boolean, Ink As Color, Gap As Integer)))
        lines.Clear()
        lines.AddRange(value.Where(Function(line) line.Text <> ""))
        AccessibleName = String.Join(". ", lines.Select(Function(line) line.Text))
        Fit()
        Invalidate()
    End Sub

    Public ReadOnly Property AllText As String
        Get
            Return String.Join(Environment.NewLine, lines.Select(Function(line) line.Text))
        End Get
    End Property

    Private Function Face(bold As Boolean, large As Boolean) As Font
        If boldFont Is Nothing Then boldFont = New Font(Font, FontStyle.Bold)
        If largeFont Is Nothing Then largeFont = New Font(Font.FontFamily, Font.SizeInPoints + 2.0F, FontStyle.Bold)
        Return If(large, largeFont, If(bold, boldFont, Font))
    End Function

    Public Sub Fit()
        If Width <= 0 Then Return
        Dim total = 0
        For Each line In lines
            total += TextRenderer.MeasureText(line.Text, Face(line.Bold, line.Large), New Size(Width, Integer.MaxValue), ChatStyle.WrapFlags).Height + LogicalToDeviceUnits(line.Gap)
        Next
        total = Math.Max(total, 1)
        If Height <> total Then Height = total
    End Sub

    Protected Overrides Sub OnSizeChanged(e As EventArgs)
        MyBase.OnSizeChanged(e)
        Fit()
    End Sub

    Protected Overrides Sub OnFontChanged(e As EventArgs)
        MyBase.OnFontChanged(e)
        boldFont?.Dispose()
        largeFont?.Dispose()
        boldFont = Nothing
        largeFont = Nothing
        Fit()
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        e.Graphics.Clear(BackColor)
        Dim top = 0
        For Each line In lines
            top += LogicalToDeviceUnits(line.Gap)
            Dim font = Face(line.Bold, line.Large)
            Dim size = TextRenderer.MeasureText(e.Graphics, line.Text, font, New Size(Width, Integer.MaxValue), ChatStyle.WrapFlags)
            TextRenderer.DrawText(e.Graphics, line.Text, font, New Rectangle(0, top, Width, size.Height), line.Ink, ChatStyle.WrapFlags)
            top += size.Height
        Next
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then
            boldFont?.Dispose()
            largeFont?.Dispose()
        End If
        MyBase.Dispose(disposing)
    End Sub
End Class

''' <summary>Sakk "Painutuse andmed": detaili pilt suurelt, otsus, põhjus, tööriistad, mõõdud ja "Ava programmis".</summary>
Friend NotInheritable Class ChatBendView
    Inherits TableLayoutPanel

    Private ReadOnly previousButton As New Button With {.Text = "‹", .AutoSize = True, .Tag = "compact"}
    Private ReadOnly nextButton As New Button With {.Text = "›", .AutoSize = True, .Tag = "compact"}
    Private ReadOnly positionLabel As New Label With {.AutoSize = True, .Tag = "muted", .Margin = New Padding(6, 8, 6, 0)}
    Private ReadOnly picture As New PictureBox With {.Dock = DockStyle.Fill, .SizeMode = PictureBoxSizeMode.Zoom, .BackColor = Color.White,
        .BorderStyle = BorderStyle.FixedSingle, .Cursor = Cursors.Hand}
    Private ReadOnly noPicture As New Label With {.Dock = DockStyle.Fill, .TextAlign = ContentAlignment.MiddleCenter, .Tag = "muted", .Text = "Pilti ei ole kaasas."}
    Private ReadOnly info As New ChatParagraphs With {.Dock = DockStyle.Top}
    Private ReadOnly infoScroll As New Panel With {.Dock = DockStyle.Fill, .AutoScroll = True, .Padding = New Padding(14, 0, 4, 0)}
    Private ReadOnly openButton As New Button With {.Text = "Ava programmis", .AutoSize = True, .Tag = "primary"}
    Private ReadOnly replyButton As New Button With {.Text = "Vasta manustega…", .AutoSize = True}
    Private ReadOnly navigation As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False, .Margin = New Padding(0, 0, 0, 8)}

    Public Event OpenClicked As EventHandler
    Public Event ReplyClicked As EventHandler
    ''' <summary>-1 = eelmine, 1 = järgmine.</summary>
    Public Event StepClicked(direction As Integer)

    Public Sub New()
        Dock = DockStyle.Fill
        ColumnCount = 2
        RowCount = 3
        Padding = New Padding(16, 12, 16, 12)
        ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 57))
        ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 43))
        RowStyles.Add(New RowStyle(SizeType.AutoSize))
        RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        RowStyles.Add(New RowStyle(SizeType.AutoSize))
        navigation.Controls.AddRange({previousButton, positionLabel, nextButton})
        Controls.Add(navigation, 0, 0)
        SetColumnSpan(navigation, 2)
        Dim frame As New Panel With {.Dock = DockStyle.Fill, .Margin = Padding.Empty}
        frame.Controls.Add(picture)
        frame.Controls.Add(noPicture)
        Controls.Add(frame, 0, 1)
        infoScroll.Controls.Add(info)
        Controls.Add(infoScroll, 1, 1)
        Dim actions As New FlowLayoutPanel With {.AutoSize = True, .Anchor = AnchorStyles.Right, .WrapContents = False, .Margin = New Padding(0, 10, 0, 0)}
        actions.Controls.AddRange({replyButton, openButton})
        Controls.Add(actions, 0, 2)
        SetColumnSpan(actions, 2)
        AddHandler previousButton.Click, Sub() RaiseEvent StepClicked(-1)
        AddHandler nextButton.Click, Sub() RaiseEvent StepClicked(1)
        AddHandler openButton.Click, Sub() RaiseEvent OpenClicked(Me, EventArgs.Empty)
        AddHandler replyButton.Click, Sub() RaiseEvent ReplyClicked(Me, EventArgs.Empty)
        AddHandler picture.DoubleClick, Sub() Enlarge()
        AddHandler picture.Click, Sub() Enlarge()
        AddHandler infoScroll.ClientSizeChanged, Sub() info.Fit()
    End Sub

    Public Sub ApplyColors()
        BackColor = ChatStyle.HeaderBack
        ChatStyle.Recolor(Me, ChatStyle.HeaderBack)
        ' Oma joonistatud tekstiala ei kuulu Recolori alla; muidu jääks see teema taustaga kastiks.
        info.BackColor = ChatStyle.HeaderBack
        noPicture.BackColor = ChatStyle.InsetBack
        noPicture.ForeColor = AppTheme.MutedText
    End Sub

    Public Sub ShowPosition(index As Integer, count As Integer, canReply As Boolean)
        navigation.Visible = count > 1
        positionLabel.Text = (index + 1).ToString() & " / " & count.ToString()
        previousButton.Enabled = index > 0
        nextButton.Enabled = index < count - 1
        replyButton.Visible = canReply
    End Sub

    Public Sub ShowInfo(lines As IEnumerable(Of (Text As String, Bold As Boolean, Large As Boolean, Ink As Color, Gap As Integer)))
        info.SetLines(lines)
    End Sub

    Public Sub ShowPicture(local As String, message As String)
        Dim old = picture.Image
        picture.Image = Nothing
        old?.Dispose()
        noPicture.Text = message
        If local IsNot Nothing AndAlso File.Exists(local) Then
            Try
                Using stream As New MemoryStream(File.ReadAllBytes(local))
                    Using loaded = Image.FromStream(stream)
                        picture.Image = New Bitmap(loaded)
                    End Using
                End Using
            Catch ex As Exception When TypeOf ex Is ArgumentException OrElse TypeOf ex Is IOException
                noPicture.Text = ChatStyle.T("Pilti ei saanud avada.")
            End Try
        End If
        picture.Visible = picture.Image IsNot Nothing
        noPicture.Visible = picture.Image Is Nothing
    End Sub

    Public ReadOnly Property HasPicture As Boolean
        Get
            Return picture.Image IsNot Nothing
        End Get
    End Property

    Public ReadOnly Property Details As String
        Get
            Return info.AllText
        End Get
    End Property

    Public ReadOnly Property CanOpen As Boolean
        Get
            Return openButton.Visible
        End Get
    End Property

    ''' <summary>Klõps pildil: suurelt eraldi aknas.</summary>
    Private Sub Enlarge()
        If picture.Image Is Nothing Then Return
        Dim owner = FindForm()
        Using window As New Form With {.Text = ChatStyle.T("Detaili pilt"), .Size = New Size(1200, 800), .StartPosition = FormStartPosition.CenterParent, .ShowInTaskbar = False}
            AppTheme.Initialize(window)
            Dim large As New PictureBox With {.Dock = DockStyle.Fill, .SizeMode = PictureBoxSizeMode.Zoom, .Image = picture.Image, .BackColor = Color.White}
            window.Controls.Add(large)
            AddHandler window.KeyDown, Sub(sender, e)
                                           If e.KeyCode = Keys.Escape Then window.Close()
                                       End Sub
            window.KeyPreview = True
            AppTheme.Apply(window, showStatus:=False)
            window.ShowDialog(owner)
            large.Image = Nothing
        End Using
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then picture.Image?.Dispose()
        MyBase.Dispose(disposing)
    End Sub
End Class

''' <summary>Loendi all olev teade (viga punaselt); tühjana peidus. Kuni kaks rida, täistekst kohtspikris.</summary>
Friend NotInheritable Class ChatStatusLine
    Inherits Control

    Private ReadOnly tips As New ToolTip()
    ' Kinnitus ("Saadetud", "Olek: …") kaob ise; viga jääb, kuni seda uuendatakse.
    Private ReadOnly fade As New System.Windows.Forms.Timer With {.Interval = 8000}
    Private messageText As String = ""
    Private problem As Boolean

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
        Margin = Padding.Empty
        TabStop = False
        AccessibleRole = AccessibleRole.StatusBar
        Height = 1
        Visible = False
        AddHandler fade.Tick, Sub() Display("")
        AddHandler Disposed, Sub() fade.Dispose()
    End Sub

    ''' <summary>Näitab teadet (juba tõlgitud); tühi tekst peidab rea.</summary>
    Public Sub Display(text As String, Optional isProblem As Boolean = False)
        messageText = If(text, "")
        problem = isProblem
        AccessibleName = messageText
        tips.SetToolTip(Me, messageText)
        Visible = messageText <> ""
        fade.Stop()
        If messageText <> "" AndAlso Not problem Then fade.Start()
        Fit()
        Invalidate()
    End Sub

    Public ReadOnly Property Message As String
        Get
            Return messageText
        End Get
    End Property

    Public ReadOnly Property IsProblem As Boolean
        Get
            Return problem
        End Get
    End Property

    Private Function TextArea() As Rectangle
        Return New Rectangle(LogicalToDeviceUnits(14), LogicalToDeviceUnits(6), Math.Max(10, Width - LogicalToDeviceUnits(24)), Height - LogicalToDeviceUnits(12))
    End Function

    Private Sub Fit()
        If Width <= 0 Then Return
        Dim measured = TextRenderer.MeasureText(messageText, Font, New Size(Math.Max(10, Width - LogicalToDeviceUnits(24)), Integer.MaxValue), ChatStyle.WrapFlags).Height
        Dim wanted = Math.Min(measured, Font.Height * 2) + LogicalToDeviceUnits(12)
        If Height <> wanted Then Height = wanted
    End Sub

    Protected Overrides Sub OnSizeChanged(e As EventArgs)
        MyBase.OnSizeChanged(e)
        Fit()
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics
        g.Clear(BackColor)
        Using pen As New Pen(ChatStyle.LineColor)
            g.DrawLine(pen, 0, 0, Width, 0)
        End Using
        TextRenderer.DrawText(g, messageText, Font, TextArea(), If(problem, AppTheme.ErrorText, AppTheme.MutedText),
                              ChatStyle.WrapFlags Or TextFormatFlags.EndEllipsis)
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then tips.Dispose()
        MyBase.Dispose(disposing)
    End Sub
End Class
