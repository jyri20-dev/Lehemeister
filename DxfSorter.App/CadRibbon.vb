Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Linq
Imports System.Windows.Forms

' 1.27.0: Joonestuse 2D joonise ja 3D mudeli lint (sakid, rühmad, suured ja väikesed nupud). Jüri 24.12.2026: välimus nagu tema 3D CAD-il
' (lint sakkidega üleval, struktuur ja valikud vasakul, hele lõuend võrguga). Kõik mõõdud arvutatakse ekraani DPI järgi: 1.25.0/1.26.0
' nupuribade pildid olid suure eraldusega ekraanil 16 pikslit ja paneeli tekst lõigati pooleks.
' Nupupildid on CADability 16 × 15 pildid, mis suurendatakse täisarv korda (terav, mitte udune). Oma ikoone, logosid ega tekste teistest
' programmidest ei ole.

Friend NotInheritable Class RibbonItem
    Public Caption As String
    Public Tip As String
    Public Large As Boolean
    Public IconOnly As Boolean
    Public Icon As Image
    Public MenuId As String
    Public Spare As Integer = -1
    Public Aux As Boolean
    Public Run As Action
    Public Choices As List(Of RibbonItem)
    Public IsChecked As Func(Of Boolean)
    Public Bounds As Rectangle
End Class

Friend NotInheritable Class RibbonGroup
    Public Caption As String
    Public ReadOnly Items As New List(Of RibbonItem)
    Public Bounds As Rectangle
End Class

Friend NotInheritable Class RibbonTab
    Public Caption As String
    Public Mode As String = ""
    Public Shown As Boolean = True
    Public ReadOnly Groups As New List(Of RibbonGroup)
    Public Bounds As Rectangle
End Class

Friend NotInheritable Class CadRibbon
    Inherits Control

    Private ReadOnly tabs As New List(Of RibbonTab)
    Private activeTab As RibbonTab
    Private hoverItem As RibbonItem
    Private hoverTab As RibbonTab
    Private ReadOnly tips As New ToolTip()
    Private ReadOnly scaledIcons As New Dictionary(Of (Image, Integer), Bitmap)
    Private ReadOnly captionFont As New Font("Segoe UI", 9.0F)
    Private ReadOnly smallFont As New Font("Segoe UI", 8.25F)
    Private currentTab As RibbonTab
    Private currentGroup As RibbonGroup

    Public Sub New()
        SetStyle(ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.UserPaint Or ControlStyles.ResizeRedraw, True)
        Dock = DockStyle.Top
        TabStop = False
    End Sub

    Friend ReadOnly Property AllItems As IEnumerable(Of RibbonItem)
        Get
            Return tabs.SelectMany(Function(t) t.Groups).SelectMany(Function(g) g.Items).SelectMany(
                Function(i) If(i.Choices Is Nothing, {i}, {i}.Concat(i.Choices)))
        End Get
    End Property

    ' ---------- sisu lisamine ----------

    Friend Sub AddTab(caption As String, Optional mode As String = "")
        currentTab = New RibbonTab With {.Caption = DxfSorter.UiText.Translate(caption), .Mode = mode}
        tabs.Add(currentTab)
        If activeTab Is Nothing Then activeTab = currentTab
    End Sub

    Friend Sub AddGroup(caption As String)
        currentGroup = New RibbonGroup With {.Caption = DxfSorter.UiText.Translate(caption)}
        currentTab.Groups.Add(currentGroup)
    End Sub

    Friend Function AddItem(caption As String, tip As String, large As Boolean, menuId As String, spare As Integer, run As Action,
                            Optional iconOnly As Boolean = False, Optional aux As Boolean = False, Optional isChecked As Func(Of Boolean) = Nothing) As RibbonItem
        Dim item As New RibbonItem With {.Caption = DxfSorter.UiText.Translate(caption), .Tip = DxfSorter.UiText.Translate(tip), .Large = large, .IconOnly = iconOnly,
            .MenuId = menuId, .Spare = spare, .Aux = aux, .Run = run, .IsChecked = isChecked}
        currentGroup.Items.Add(item)
        Return item
    End Function

    ' Nupp, mille alt avaneb valik (nt joone kõik variandid).
    Friend Function AddMenu(caption As String, tip As String, large As Boolean, menuId As String, spare As Integer) As RibbonItem
        Dim item = AddItem(caption, tip, large, menuId, spare, Nothing)
        item.Choices = New List(Of RibbonItem)
        Return item
    End Function

    Friend Shared Sub AddChoice(owner As RibbonItem, caption As String, menuId As String, spare As Integer, run As Action, Optional aux As Boolean = False)
        owner.Choices.Add(New RibbonItem With {.Caption = DxfSorter.UiText.Translate(caption), .MenuId = menuId, .Spare = spare, .Aux = aux, .Run = run})
    End Sub

    ' Näitab ainult selle režiimi sakke ("2d" või "3d"); märgita sakid on alati näha.
    Friend Sub ShowMode(mode As String)
        For Each page In tabs
            page.Shown = page.Mode = "" OrElse page.Mode = mode
        Next
        If activeTab Is Nothing OrElse Not activeTab.Shown Then activeTab = tabs.FirstOrDefault(Function(t) t.Shown)
        Invalidate()
    End Sub

    Friend Sub IconsChanged()
        For Each picture In scaledIcons.Values
            picture.Dispose()
        Next
        scaledIcons.Clear()
        Invalidate()
    End Sub

    ' ---------- mõõdud ----------

    Private ReadOnly Property Ratio As Single
        Get
            Return Math.Max(1.0F, DeviceDpi / 96.0F)
        End Get
    End Property

    Private Function Px(value As Single) As Integer
        Return CInt(Math.Round(value * Ratio))
    End Function

    Friend Function WantedHeight() As Integer
        Return Px(28) + Px(94) + 1
    End Function

    Protected Overrides Sub SetBoundsCore(x As Integer, y As Integer, width As Integer, height As Integer, specified As BoundsSpecified)
        MyBase.SetBoundsCore(x, y, width, WantedHeight(), specified)
    End Sub

    Protected Overrides Sub OnDpiChangedAfterParent(e As EventArgs)
        MyBase.OnDpiChangedAfterParent(e)
        IconsChanged()
        Height = WantedHeight()
    End Sub

    Private Function SmallScale() As Integer
        Return Math.Max(1, CInt(Math.Floor(Ratio + 0.5F)))
    End Function

    Private Function LargeScale() As Integer
        Return Math.Max(2, CInt(Math.Floor(2 * Ratio + 0.25F)))
    End Function

    Private Function Scaled(source As Image, times As Integer) As Bitmap
        Dim found As Bitmap = Nothing
        If scaledIcons.TryGetValue((source, times), found) Then Return found
        Dim picture As New Bitmap(source.Width * times, source.Height * times)
        Using g = Graphics.FromImage(picture)
            g.InterpolationMode = InterpolationMode.NearestNeighbor
            g.PixelOffsetMode = PixelOffsetMode.Half
            g.DrawImage(source, New Rectangle(0, 0, picture.Width, picture.Height), New Rectangle(0, 0, source.Width, source.Height), GraphicsUnit.Pixel)
        End Using
        scaledIcons((source, times)) = picture
        Return picture
    End Function

    ' ---------- paigutus ----------

    Private Sub Arrange(g As Graphics)
        Dim tabHeight = Px(28), bodyTop = tabHeight, bodyHeight = Px(94), captionHeight = Px(17)
        Dim x = Px(8)
        For Each page In tabs
            If Not page.Shown Then
                page.Bounds = Rectangle.Empty
                Continue For
            End If
            Dim width = CInt(Math.Ceiling(g.MeasureString(page.Caption, captionFont).Width)) + Px(22)
            page.Bounds = New Rectangle(x, Px(3), width, tabHeight - Px(3))
            x += width + Px(2)
        Next
        If activeTab Is Nothing Then Return
        Dim rowHeight = (bodyHeight - captionHeight - Px(6)) \ 3
        Dim smallIcon = 16 * SmallScale(), largeIcon = 16 * LargeScale()
        Dim groupLeft = Px(4)
        For Each group In activeTab.Groups
            Dim cursor = groupLeft + Px(4)
            Dim index = 0
            While index < group.Items.Count
                Dim item = group.Items(index)
                If item.Large Then
                    Dim textWidth = LargeTextLines(item.Caption).Max(Function(line) CInt(Math.Ceiling(g.MeasureString(line, smallFont).Width)))
                    Dim width = Math.Max(Math.Max(Px(50), largeIcon + Px(10)), textWidth + Px(8) + If(item.Choices Is Nothing, 0, Px(8)))
                    item.Bounds = New Rectangle(cursor, bodyTop + Px(3), width, bodyHeight - captionHeight - Px(5))
                    cursor += width + Px(2)
                    index += 1
                Else
                    Dim column = group.Items.Skip(index).TakeWhile(Function(entry) Not entry.Large).Take(3).ToList()
                    Dim width = 0
                    For Each entry In column
                        Dim wanted = smallIcon + Px(8)
                        If Not entry.IconOnly Then wanted += CInt(Math.Ceiling(g.MeasureString(entry.Caption, smallFont).Width)) + Px(4)
                        If entry.Choices IsNot Nothing Then wanted += Px(10)
                        width = Math.Max(width, wanted)
                    Next
                    width = Math.Max(width, rowHeight + Px(2))
                    For row = 0 To column.Count - 1
                        column(row).Bounds = New Rectangle(cursor, bodyTop + Px(3) + row * rowHeight, width, rowHeight)
                    Next
                    cursor += width + Px(2)
                    index += column.Count
                End If
            End While
            Dim groupWidth = Math.Max(cursor - groupLeft + Px(2), CInt(Math.Ceiling(g.MeasureString(group.Caption, smallFont).Width)) + Px(12))
            group.Bounds = New Rectangle(groupLeft, bodyTop, groupWidth, bodyHeight)
            groupLeft += groupWidth + 1
        Next
    End Sub

    Private Shared Function LargeTextLines(caption As String) As String()
        Dim cut = caption.IndexOf(" "c)
        If caption.Length <= 11 OrElse cut < 0 Then Return {caption}
        Dim middle = caption.Length \ 2, best = cut
        For index = 0 To caption.Length - 1
            If caption(index) = " "c AndAlso Math.Abs(index - middle) < Math.Abs(best - middle) Then best = index
        Next
        Return {caption.Substring(0, best), caption.Substring(best + 1)}
    End Function

    ' ---------- joonistamine ----------

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics
        Dim dark = AppTheme.Dark
        Dim strip = If(dark, Color.FromArgb(24, 32, 42), Color.FromArgb(63, 78, 95))
        Dim body = If(dark, Color.FromArgb(44, 54, 66), Color.FromArgb(243, 243, 243))
        Dim ink = If(dark, Color.FromArgb(235, 238, 242), Color.FromArgb(30, 30, 30))
        Dim faint = If(dark, Color.FromArgb(165, 175, 188), Color.FromArgb(95, 95, 95))
        Dim edge = If(dark, Color.FromArgb(70, 82, 96), Color.FromArgb(205, 205, 205))
        Dim hot = If(dark, Color.FromArgb(62, 92, 128), Color.FromArgb(201, 224, 247))
        Dim hotEdge = If(dark, Color.FromArgb(110, 160, 220), Color.FromArgb(98, 162, 228))
        Dim held = If(dark, Color.FromArgb(52, 78, 110), Color.FromArgb(178, 210, 242))
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit
        Arrange(g)
        Dim tabHeight = Px(28), bodyHeight = Px(94), captionHeight = Px(17)
        Using stripBrush As New SolidBrush(strip), bodyBrush As New SolidBrush(body), inkBrush As New SolidBrush(ink), faintBrush As New SolidBrush(faint),
              edgePen As New Pen(edge), hotBrush As New SolidBrush(hot), hotPen As New Pen(hotEdge), heldBrush As New SolidBrush(held),
              centre As New StringFormat With {.Alignment = StringAlignment.Center, .LineAlignment = StringAlignment.Center},
              leftMiddle As New StringFormat With {.Alignment = StringAlignment.Near, .LineAlignment = StringAlignment.Center, .FormatFlags = StringFormatFlags.NoWrap}
            g.FillRectangle(stripBrush, 0, 0, Width, tabHeight)
            g.FillRectangle(bodyBrush, 0, tabHeight, Width, bodyHeight)
            g.DrawLine(edgePen, 0, tabHeight + bodyHeight, Width, tabHeight + bodyHeight)
            For Each page In tabs
                If Not page.Shown Then Continue For
                If page Is activeTab Then
                    g.FillRectangle(bodyBrush, page.Bounds)
                    g.DrawString(page.Caption, captionFont, inkBrush, page.Bounds, centre)
                Else
                    If page Is hoverTab Then
                        Using lift As New SolidBrush(Color.FromArgb(40, 255, 255, 255))
                            g.FillRectangle(lift, page.Bounds)
                        End Using
                    End If
                    g.DrawString(page.Caption, captionFont, Brushes.White, page.Bounds, centre)
                End If
            Next
            If activeTab Is Nothing Then Return
            g.InterpolationMode = InterpolationMode.NearestNeighbor
            g.PixelOffsetMode = PixelOffsetMode.Half
            For Each group In activeTab.Groups
                g.DrawLine(edgePen, group.Bounds.Right, group.Bounds.Top + Px(4), group.Bounds.Right, group.Bounds.Bottom - Px(4))
                g.DrawString(group.Caption, smallFont, faintBrush, New Rectangle(group.Bounds.Left, group.Bounds.Bottom - captionHeight, group.Bounds.Width, captionHeight), centre)
                For Each item In group.Items
                    Dim box = item.Bounds
                    Dim checked = False
                    If item.IsChecked IsNot Nothing Then
                        Try
                            checked = item.IsChecked()
                        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
                        End Try
                    End If
                    If checked OrElse item Is hoverItem Then
                        g.FillRectangle(If(item Is hoverItem, hotBrush, heldBrush), box)
                        g.DrawRectangle(hotPen, box.X, box.Y, box.Width - 1, box.Height - 1)
                    End If
                    If item.Large Then
                        Dim times = LargeScale()
                        Dim iconSize = 16 * times
                        Dim iconBox As New Rectangle(box.X + (box.Width - iconSize) \ 2, box.Y + Px(3), iconSize, 15 * times)
                        DrawIcon(g, item, iconBox, times, ink, edge)
                        Dim lines = LargeTextLines(item.Caption)
                        Dim textTop = iconBox.Bottom + Px(2)
                        Dim textBox As New Rectangle(box.X, textTop, box.Width, box.Bottom - textTop - 1)
                        Dim label = String.Join(vbLf, lines)
                        If item.Choices IsNot Nothing Then label &= " ▾"
                        g.DrawString(label, smallFont, inkBrush, textBox, centre)
                    Else
                        Dim times = SmallScale()
                        Dim iconSize = 16 * times
                        Dim iconBox As New Rectangle(box.X + Px(3), box.Y + (box.Height - 15 * times) \ 2, iconSize, 15 * times)
                        If item.IconOnly AndAlso item.Choices Is Nothing Then iconBox.X = box.X + (box.Width - iconSize) \ 2
                        DrawIcon(g, item, iconBox, times, ink, edge)
                        Dim textLeft = iconBox.Right + Px(3)
                        If Not item.IconOnly Then
                            g.DrawString(If(item.Choices Is Nothing, item.Caption, item.Caption & " ▾"), smallFont, inkBrush,
                                         New Rectangle(textLeft, box.Y, box.Right - textLeft, box.Height), leftMiddle)
                        ElseIf item.Choices IsNot Nothing Then
                            g.DrawString("▾", smallFont, inkBrush, New Rectangle(textLeft, box.Y, box.Right - textLeft, box.Height), leftMiddle)
                        End If
                    End If
                Next
            Next
        End Using
    End Sub

    Private Sub DrawIcon(g As Graphics, item As RibbonItem, box As Rectangle, times As Integer, ink As Color, edge As Color)
        If item.Icon IsNot Nothing Then
            Try
                g.DrawImageUnscaled(Scaled(item.Icon, times), box.X, box.Y)
                Return
            Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            End Try
        End If
        ' Pilti ei ole: nupu esitäht raamis, et nupp oleks ikka leitav.
        Using pen As New Pen(edge), brush As New SolidBrush(ink), centre As New StringFormat With {.Alignment = StringAlignment.Center, .LineAlignment = StringAlignment.Center}
            g.DrawRectangle(pen, box.X, box.Y, box.Width - 1, box.Height - 1)
            If item.Caption.Length > 0 Then g.DrawString(item.Caption.Substring(0, 1).ToUpperInvariant(), If(item.Large, captionFont, smallFont), brush, box, centre)
        End Using
    End Sub

    ' ---------- hiir ----------

    Private Function ItemAt(point As Point) As RibbonItem
        If activeTab Is Nothing Then Return Nothing
        For Each group In activeTab.Groups
            For Each item In group.Items
                If item.Bounds.Contains(point) Then Return item
            Next
        Next
        Return Nothing
    End Function

    Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
        MyBase.OnMouseMove(e)
        Dim item = ItemAt(e.Location)
        Dim page = tabs.FirstOrDefault(Function(t) t.Shown AndAlso t.Bounds.Contains(e.Location))
        If item Is hoverItem AndAlso page Is hoverTab Then Return
        hoverItem = item
        hoverTab = page
        Dim text = ""
        If item IsNot Nothing Then text = If(String.IsNullOrEmpty(item.Tip) OrElse item.Tip = item.Caption, item.Caption, item.Caption & vbCrLf & item.Tip)
        tips.SetToolTip(Me, text)
        Invalidate()
    End Sub

    Protected Overrides Sub OnMouseLeave(e As EventArgs)
        MyBase.OnMouseLeave(e)
        If hoverItem Is Nothing AndAlso hoverTab Is Nothing Then Return
        hoverItem = Nothing
        hoverTab = Nothing
        Invalidate()
    End Sub

    Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
        MyBase.OnMouseDown(e)
        If e.Button <> MouseButtons.Left Then Return
        Dim page = tabs.FirstOrDefault(Function(t) t.Shown AndAlso t.Bounds.Contains(e.Location))
        If page IsNot Nothing Then
            activeTab = page
            hoverItem = Nothing
            Invalidate()
            Return
        End If
        Dim item = ItemAt(e.Location)
        If item Is Nothing Then Return
        tips.Hide(Me)
        If item.Choices IsNot Nothing Then
            ShowChoices(item)
        ElseIf item.Run IsNot Nothing Then
            item.Run()
            Invalidate()
        End If
    End Sub

    Private Sub ShowChoices(owner As RibbonItem)
        Dim menu As New ContextMenuStrip With {.Font = captionFont, .ShowImageMargin = True, .ImageScalingSize = New Size(16 * SmallScale(), 15 * SmallScale())}
        For Each choice In owner.Choices
            Dim picked = choice
            Dim entry As New ToolStripMenuItem(choice.Caption)
            If choice.Icon IsNot Nothing Then entry.Image = New Bitmap(Scaled(choice.Icon, SmallScale()))
            AddHandler entry.Click, Sub()
                                        If picked.Run IsNot Nothing Then picked.Run()
                                    End Sub
            menu.Items.Add(entry)
        Next
        AddHandler menu.Closed, Sub()
                                    If IsHandleCreated Then BeginInvoke(New Action(Sub() menu.Dispose()))
                                End Sub
        menu.Show(Me, New Point(owner.Bounds.Left, owner.Bounds.Bottom))
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then
            IconsChanged()
            tips.Dispose()
            captionFont.Dispose()
            smallFont.Dispose()
        End If
        MyBase.Dispose(disposing)
    End Sub
End Class
