Imports System.Collections.Generic
Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Linq
Imports System.Windows.Forms

' 1.28.0: Joonestuse vasak tööriistariba. Jüri 24.12.2026 kell 13.56 (1.27.3 päris ekraanil, juures pilt TruTops CAD-i püstisest
' abijoonte ribast): "sooviks siia veel lisana neid tööriistu, mis oli; vasakul seda suurt infot ei pea olema, võiks muutuda nendeks,
' mis ma soovin". Kitsas püstine riba ainult piltidega (nimi ja selgitus tulevad hiirega peal olles): vaikimisi abijooned ja abiringid
' samas järjekorras nagu TruTops CAD-is. Riba sisu on kasutaja oma: lindi nupul paremklõps lisab käsu siia, siin paremklõps võtab ära
' või nihutab. Käsud on samad RibbonItem-id mis lindil – käivitamine ja esiletõstmine käivad lindi kaudu.
Friend NotInheritable Class CadSideBar
    Inherits Control

    Private ReadOnly ribbon As CadRibbon
    ''' <summary>Nothing = eraldaja.</summary>
    Private ReadOnly entries As New List(Of RibbonItem)
    Private ReadOnly boxes As New List(Of Rectangle)
    Private hover As Integer = -1
    Private ReadOnly tips As New ToolTip()

    Public Event ItemRightClicked(index As Integer, place As Point)

    Public Sub New(owner As CadRibbon)
        ribbon = owner
        SetStyle(ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.UserPaint Or ControlStyles.ResizeRedraw, True)
        Dock = DockStyle.Left
        TabStop = False
        Width = 44
        AddHandler ribbon.RunningChanged, Sub() Invalidate()
    End Sub

    Friend Sub SetItems(list As IEnumerable(Of RibbonItem))
        entries.Clear()
        entries.AddRange(list)
        hover = -1
        FitWidth()
        Invalidate()
    End Sub

    Friend ReadOnly Property Items As List(Of RibbonItem)
        Get
            Return entries
        End Get
    End Property

    Private ReadOnly Property Ratio As Single
        Get
            Return Math.Max(1.0F, DeviceDpi / 96.0F)
        End Get
    End Property

    Private Function Px(value As Single) As Integer
        Return CInt(Math.Round(value * Ratio))
    End Function

    ' Nupud ühes veerus; kui kõrgusest ei jätku, lähevad nupud enne väiksemaks (1.39.0) ja alles siis tuleb teine veerg.
    Private Function Arrange() As Integer
        boxes.Clear()
        Dim cell = Px(38), gap = Px(9), pad = Px(4)
        Dim buttons = entries.Where(Function(entry) entry IsNot Nothing).Count(), breaks = entries.Count - buttons
        If buttons > 0 AndAlso buttons * cell + breaks * gap + 2 * pad > Height Then
            gap = Px(5)
            cell = Math.Min(cell, (Height - 2 * pad - breaks * gap) \ buttons)
            If cell < Px(27) Then cell = Px(32)
        End If
        Dim x = pad, y = pad
        Dim columns = 1
        For Each entry In entries
            Dim tall = If(entry Is Nothing, gap, cell)
            If y + tall > Height - pad AndAlso y > pad Then
                x += cell
                y = pad
                columns += 1
            End If
            boxes.Add(If(entry Is Nothing, New Rectangle(x, y, cell, gap), New Rectangle(x, y, cell, cell)))
            y += tall
        Next
        Return columns * cell + pad * 2 + 1
    End Function

    Private Sub FitWidth()
        If Height <= 0 Then Return
        Dim wanted = Arrange()
        If Width <> wanted Then Width = wanted
    End Sub

    Protected Overrides Sub OnResize(e As EventArgs)
        MyBase.OnResize(e)
        FitWidth()
    End Sub

    Protected Overrides Sub OnDpiChangedAfterParent(e As EventArgs)
        MyBase.OnDpiChangedAfterParent(e)
        FitWidth()
        Invalidate()
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics
        Dim dark = AppTheme.Dark
        Dim body = If(dark, Color.FromArgb(44, 54, 66), Color.FromArgb(250, 251, 253))
        Dim edge = If(dark, Color.FromArgb(70, 84, 100), Color.FromArgb(198, 205, 216))
        Dim hoverFill = If(dark, Color.FromArgb(62, 80, 104), Color.FromArgb(222, 234, 250))
        Dim hoverEdge = If(dark, Color.FromArgb(100, 140, 196), Color.FromArgb(150, 186, 236))
        Dim onFill = If(dark, Color.FromArgb(52, 92, 150), Color.FromArgb(198, 220, 250))
        Dim onEdge = If(dark, Color.FromArgb(120, 172, 240), Color.FromArgb(78, 140, 226))
        Arrange()
        g.Clear(body)
        Using line As New Pen(edge)
            g.DrawLine(line, Width - 1, 0, Width - 1, Height)
            For index = 0 To entries.Count - 1
                Dim box = boxes(index)
                Dim item = entries(index)
                If item Is Nothing Then
                    g.DrawLine(line, box.Left + Px(6), box.Top + box.Height \ 2, box.Right - Px(6), box.Top + box.Height \ 2)
                    Continue For
                End If
                Dim isOn = item Is ribbon.ActiveItem
                If Not isOn AndAlso item.IsChecked IsNot Nothing Then
                    Try
                        isOn = item.IsChecked()
                    Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
                    End Try
                End If
                If isOn OrElse index = hover Then
                    Dim frame As New Rectangle(box.Left + 1, box.Top + 1, box.Width - 3, box.Height - 3)
                    Using fill As New SolidBrush(If(isOn, onFill, hoverFill)), border As New Pen(If(isOn, onEdge, hoverEdge))
                        g.FillRectangle(fill, frame)
                        g.DrawRectangle(border, frame)
                    End Using
                End If
                Dim side = Math.Min(Px(26), box.Width - Px(6))
                Dim iconBox As New Rectangle(box.Left + (box.Width - side) \ 2, box.Top + (box.Height - side) \ 2, side, side)
                If CadIcons.Has(item.IconKey) Then
                    CadIcons.Draw(g, item.IconKey, iconBox, dark)
                ElseIf item.Icon IsNot Nothing Then
                    g.DrawImage(item.Icon, iconBox)
                End If
            Next
        End Using
    End Sub

    Private Function IndexAt(point As Point) As Integer
        For index = 0 To Math.Min(boxes.Count, entries.Count) - 1
            If entries(index) IsNot Nothing AndAlso boxes(index).Contains(point) Then Return index
        Next
        Return -1
    End Function

    Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
        MyBase.OnMouseMove(e)
        Dim index = IndexAt(e.Location)
        If index = hover Then Return
        hover = index
        Invalidate()
        Dim text = ""
        If index >= 0 Then
            Dim item = entries(index)
            text = If(String.IsNullOrEmpty(item.Tip) OrElse item.Tip = item.Caption, item.Caption, item.Caption & vbCrLf & item.Tip)
        End If
        tips.SetToolTip(Me, text)
    End Sub

    Protected Overrides Sub OnMouseLeave(e As EventArgs)
        MyBase.OnMouseLeave(e)
        If hover < 0 Then Return
        hover = -1
        Invalidate()
    End Sub

    Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
        MyBase.OnMouseDown(e)
        Dim index = IndexAt(e.Location)
        tips.Hide(Me)
        If e.Button = MouseButtons.Right Then
            RaiseEvent ItemRightClicked(index, PointToScreen(e.Location))
        ElseIf e.Button = MouseButtons.Left AndAlso index >= 0 Then
            ribbon.Press(entries(index))
            Invalidate()
        End If
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then tips.Dispose()
        MyBase.Dispose(disposing)
    End Sub
End Class
