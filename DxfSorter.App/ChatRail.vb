Imports System.Collections.Generic
Imports System.Drawing
Imports System.Linq
Imports System.Windows.Forms

''' <summary>Vestlusakna vasak riba (nagu Outlookis/Teamsis): vaated ülal, käsud (Uuenda, heli) all.</summary>
Friend NotInheritable Class ChatRail
    Inherits Control

    Friend NotInheritable Class RailItem
        Public Property Key As String = ""
        Public Property Caption As String = ""
        Public Property Tip As String = ""
        Public Property Glyph As ChatGlyph
        Public Property Badge As Integer
        ''' <summary>Alumises osas.</summary>
        Public Property Bottom As Boolean
        ''' <summary>Käsk (Uuenda, heli), mitte vaade: ei jää valituks.</summary>
        Public Property Command As Boolean
        Friend Box As Rectangle
    End Class

    Private ReadOnly items As New List(Of RailItem)
    Private ReadOnly tips As New ToolTip()
    Private ReadOnly smallFont As Font
    Private ReadOnly badgeFont As Font
    Private selectedKey As String = ""
    Private hover As RailItem
    Private focusIndex As Integer

    Public Event Chosen(key As String)

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or
                 ControlStyles.ResizeRedraw Or ControlStyles.Selectable, True)
        TabStop = True
        AccessibleName = ChatStyle.T("Vaated")
        AccessibleRole = AccessibleRole.ToolBar
        BackColor = ChatStyle.RailBack
        Dock = DockStyle.Left
        smallFont = New Font("Segoe UI", 8.25F)
        badgeFont = New Font("Segoe UI", 8.0F, FontStyle.Bold)
    End Sub

    Public Sub SetItems(entries As IEnumerable(Of RailItem))
        items.Clear()
        items.AddRange(entries)
        For Each item In items
            item.Caption = ChatStyle.T(item.Caption)
            item.Tip = If(item.Tip = "", item.Caption, ChatStyle.T(item.Tip))
        Next
        Width = PreferredRailWidth()
        Arrange()
        Invalidate()
    End Sub

    ''' <summary>Laius pikima silbi järgi (vene keeles on sõnad pikemad).</summary>
    Public Function PreferredRailWidth() As Integer
        Dim widest = 0
        For Each item In items
            widest = Math.Max(widest, ChatStyle.Measure(item.Caption, smallFont).Width)
        Next
        Return Math.Max(LogicalToDeviceUnits(72), widest + LogicalToDeviceUnits(12))
    End Function

    Public Property Selected As String
        Get
            Return selectedKey
        End Get
        Set(value As String)
            selectedKey = If(value, "")
            Dim index = items.FindIndex(Function(item) item.Key = selectedKey)
            If index >= 0 Then focusIndex = index
            Invalidate()
        End Set
    End Property

    Public Sub SetBadge(key As String, count As Integer)
        Dim item = items.FirstOrDefault(Function(entry) entry.Key = key)
        If item Is Nothing OrElse item.Badge = count Then Return
        item.Badge = count
        Invalidate()
    End Sub

    Public Sub SetItemGlyph(key As String, glyph As ChatGlyph, tip As String)
        Dim item = items.FirstOrDefault(Function(entry) entry.Key = key)
        If item Is Nothing Then Return
        item.Glyph = glyph
        item.Tip = ChatStyle.T(tip)
        If hover Is item Then tips.SetToolTip(Me, item.Tip)
        Invalidate()
    End Sub

    Private Sub Arrange()
        Dim iconSize = LogicalToDeviceUnits(22)
        Dim height = iconSize + smallFont.Height + LogicalToDeviceUnits(16)
        Dim top = LogicalToDeviceUnits(6)
        For Each item In items.Where(Function(entry) Not entry.Bottom)
            item.Box = New Rectangle(0, top, Width, height)
            top += height + LogicalToDeviceUnits(2)
        Next
        Dim bottom = ClientSize.Height - LogicalToDeviceUnits(6)
        For Each item In items.Where(Function(entry) entry.Bottom).Reverse()
            item.Box = New Rectangle(0, bottom - height, Width, height)
            bottom -= height + LogicalToDeviceUnits(2)
        Next
    End Sub

    Protected Overrides Sub OnSizeChanged(e As EventArgs)
        MyBase.OnSizeChanged(e)
        Arrange()
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics
        g.Clear(ChatStyle.RailBack)
        Dim iconSize = LogicalToDeviceUnits(22)
        For index = 0 To items.Count - 1
            Dim item = items(index)
            Dim inner = Rectangle.Inflate(item.Box, -LogicalToDeviceUnits(5), 0)
            Dim active = item.Key = selectedKey AndAlso Not item.Command
            If active Then
                ChatStyle.FillRound(g, inner, LogicalToDeviceUnits(8), ChatStyle.RailSelected)
                ChatStyle.FillRound(g, New Rectangle(0, inner.Top + LogicalToDeviceUnits(10), LogicalToDeviceUnits(3), inner.Height - LogicalToDeviceUnits(20)), 2, ChatStyle.RailAccent)
            ElseIf hover Is item Then
                ChatStyle.FillRound(g, inner, LogicalToDeviceUnits(8), ChatStyle.Blend(ChatStyle.RailBack, ChatStyle.RailSelected, 0.6))
            End If
            Dim ink = If(active, ChatStyle.RailText, ChatStyle.RailMuted)
            Dim icon As New Rectangle(item.Box.Left + (item.Box.Width - iconSize) \ 2, item.Box.Top + LogicalToDeviceUnits(6), iconSize, iconSize)
            ChatStyle.DrawGlyph(g, item.Glyph, icon, ink)
            TextRenderer.DrawText(g, item.Caption, smallFont, New Rectangle(item.Box.Left + 2, icon.Bottom + LogicalToDeviceUnits(3), item.Box.Width - 4, smallFont.Height + 2),
                                  ink, ChatStyle.CenterFlags)
            If item.Badge > 0 Then
                ChatStyle.DrawBadge(g, item.Badge, badgeFont, Math.Min(item.Box.Right - 4, icon.Right + LogicalToDeviceUnits(14)), icon.Top + LogicalToDeviceUnits(2),
                                    Color.FromArgb(232, 72, 85))
            End If
            If Focused AndAlso ShowFocusCues AndAlso index = focusIndex Then
                ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(inner, -2, -2), ChatStyle.RailText, ChatStyle.RailBack)
            End If
        Next
    End Sub

    Private Function ItemAt(point As Point) As RailItem
        Return items.FirstOrDefault(Function(item) item.Box.Contains(point))
    End Function

    Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
        MyBase.OnMouseMove(e)
        Dim item = ItemAt(e.Location)
        If item Is hover Then Return
        hover = item
        Cursor = If(item Is Nothing, Cursors.Default, Cursors.Hand)
        tips.SetToolTip(Me, If(item Is Nothing, "", item.Tip))
        Invalidate()
    End Sub

    Protected Overrides Sub OnMouseLeave(e As EventArgs)
        MyBase.OnMouseLeave(e)
        hover = Nothing
        Invalidate()
    End Sub

    Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
        MyBase.OnMouseDown(e)
        Dim item = ItemAt(e.Location)
        If e.Button = MouseButtons.Left AndAlso item IsNot Nothing Then Activate(item)
    End Sub

    Private Sub Activate(item As RailItem)
        focusIndex = items.IndexOf(item)
        RaiseEvent Chosen(item.Key)
        Invalidate()
    End Sub

    Protected Overrides Function IsInputKey(keyData As Keys) As Boolean
        Return keyData = Keys.Up OrElse keyData = Keys.Down OrElse keyData = Keys.Enter OrElse MyBase.IsInputKey(keyData)
    End Function

    Protected Overrides Sub OnKeyDown(e As KeyEventArgs)
        MyBase.OnKeyDown(e)
        If items.Count = 0 Then Return
        Select Case e.KeyCode
            Case Keys.Up
                focusIndex = (focusIndex + items.Count - 1) Mod items.Count
            Case Keys.Down
                focusIndex = (focusIndex + 1) Mod items.Count
            Case Keys.Enter, Keys.Space
                Activate(items(focusIndex))
            Case Else
                Return
        End Select
        AccessibleDescription = items(focusIndex).Caption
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

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then
            tips.Dispose()
            smallFont.Dispose()
            badgeFont.Dispose()
        End If
        MyBase.Dispose(disposing)
    End Sub
End Class
