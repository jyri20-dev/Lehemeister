Imports System.Collections.Generic
Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Linq
Imports System.Windows.Forms

' Joonestuse lint (1.27.0, uuesti tehtud 1.27.3-s). Jüri 24.12.2026 kell 12:08 (1.27.2 kohta): "Siin ei ole midagi, joonistada
' tööriistad jne puuduvad" – lint avanes sakil "Fail" ja joonistamise käsud olid teise saki all, pealegi ilma nimedeta väikeste
' piltidena. Nüüd: esimesena avaneb töösakk (2D-s "Joonesta", 3D-s "Mudel"), kus peamised käsud on kohe näha suurte nuppudena ja
' ülejäänud nimega väikeste nuppudena; pildid on oma joonistatud (CadIcons) ja teravad igal ekraani eraldusel. Kui aken on kitsas,
' jäävad parempoolsetel rühmadel kõigepealt nimed ära, siis muutuvad suured nupud väikeseks ja viimaks lähevad rühmad nupu "»" alla –
' ükski käsk ei kao ära.

Friend NotInheritable Class RibbonItem
    Public Caption As String
    ''' <summary>Püsiv tunnus (tõlkimata nimi ja pildi võti): selle järgi jäetakse meelde, mis käsud on vasakul tööriistaribal.</summary>
    Public Key As String
    Public Tip As String
    Public Large As Boolean
    Public IconOnly As Boolean
    Public IconKey As String
    Public Icon As Image
    Public MenuId As String
    Public Spare As Integer
    Public Aux As Boolean
    Public Run As Action
    Public Choices As List(Of RibbonItem)
    Public IsChecked As Func(Of Boolean)
    ''' <summary>Käsk jääb käima (nupp on esile tõstetud, kuni käsk lõpeb).</summary>
    Public Sticky As Boolean
    Public Bounds As Rectangle
    Friend DrawLarge As Boolean
    Friend DrawLabel As Boolean
End Class

Friend NotInheritable Class RibbonGroup
    Public Caption As String
    Public ReadOnly Items As New List(Of RibbonItem)
    Public Bounds As Rectangle
    Friend Level As Integer
    Friend Hidden As Boolean
    Friend Wide As Integer
End Class

Friend NotInheritable Class RibbonTab
    Public Caption As String
    Public Name As String
    Public Mode As String
    Public Shown As Boolean = True
    ''' <summary>Töösakk: see avaneb režiimi vahetamisel esimesena.</summary>
    Public Home As Boolean
    ''' <summary>Faili sakk: värviline nagu kontoritarkvaras.</summary>
    Public Accent As Boolean
    Public ReadOnly Groups As New List(Of RibbonGroup)
    Public Bounds As Rectangle
End Class

Friend NotInheritable Class CadRibbon
    Inherits Control

    Private ReadOnly tabs As New List(Of RibbonTab)
    Private activeTab As RibbonTab
    Private currentTab As RibbonTab
    Private currentGroup As RibbonGroup
    Private hoverItem As RibbonItem
    Private hoverTab As RibbonTab
    Private runningItem As RibbonItem
    Private shownMode As String = ""
    Private overflowBounds As Rectangle
    Private hoverOverflow As Boolean
    Private ReadOnly tips As New ToolTip()
    Private ReadOnly captionFont As New Font("Segoe UI", 9.0F)
    Private ReadOnly groupFont As New Font("Segoe UI", 8.0F)
    Private ReadOnly tabFont As New Font("Segoe UI", 9.5F)

    Public Sub New()
        SetStyle(ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.UserPaint Or ControlStyles.ResizeRedraw, True)
        Dock = DockStyle.Top
        TabStop = False
    End Sub

    Friend ReadOnly Property AllItems As IEnumerable(Of RibbonItem)
        Get
            Dim result As New List(Of RibbonItem)
            For Each page In tabs
                For Each group In page.Groups
                    For Each item In group.Items
                        result.Add(item)
                        If item.Choices IsNot Nothing Then result.AddRange(item.Choices)
                    Next
                Next
            Next
            Return result
        End Get
    End Property

    Friend Sub AddTab(caption As String, Optional mode As String = "", Optional home As Boolean = False, Optional accent As Boolean = False)
        currentTab = New RibbonTab With {.Caption = DxfSorter.UiText.Translate(caption), .Name = caption, .Mode = mode, .Home = home, .Accent = accent}
        tabs.Add(currentTab)
        currentGroup = Nothing
    End Sub

    Friend Sub AddGroup(caption As String)
        currentGroup = New RibbonGroup With {.Caption = DxfSorter.UiText.Translate(caption)}
        currentTab.Groups.Add(currentGroup)
    End Sub

    Friend Function AddItem(caption As String, tip As String, large As Boolean, menuId As String, spare As Integer, run As Action,
                            Optional iconOnly As Boolean = False, Optional aux As Boolean = False, Optional isChecked As Func(Of Boolean) = Nothing,
                            Optional iconKey As String = Nothing, Optional sticky As Boolean = False) As RibbonItem
        Dim item As New RibbonItem With {.Caption = DxfSorter.UiText.Translate(caption), .Tip = DxfSorter.UiText.Translate(tip), .Large = large, .IconOnly = iconOnly,
            .MenuId = menuId, .Spare = spare, .Aux = aux, .Run = run, .IsChecked = isChecked, .IconKey = iconKey, .Sticky = sticky,
            .Key = caption & "|" & iconKey}
        currentGroup.Items.Add(item)
        Return item
    End Function

    Friend Function AddMenu(caption As String, tip As String, large As Boolean, menuId As String, spare As Integer, Optional iconKey As String = Nothing) As RibbonItem
        Dim item = AddItem(caption, tip, large, menuId, spare, Nothing, iconKey:=iconKey)
        item.Choices = New List(Of RibbonItem)
        Return item
    End Function

    Friend Shared Sub AddChoice(owner As RibbonItem, caption As String, menuId As String, spare As Integer, run As Action, Optional aux As Boolean = False,
                                Optional iconKey As String = Nothing)
        owner.Choices.Add(New RibbonItem With {.Caption = DxfSorter.UiText.Translate(caption), .MenuId = menuId, .Spare = spare, .Aux = aux, .Run = run, .IconKey = iconKey})
    End Sub

    ''' <summary>Näitab režiimi ("2d" või "3d") sakke; režiimi vahetusel avaneb selle töösakk.</summary>
    Friend Sub ShowMode(mode As String)
        For Each page In tabs
            page.Shown = page.Mode = "" OrElse page.Mode = mode
        Next
        If mode <> shownMode OrElse activeTab Is Nothing OrElse Not activeTab.Shown Then
            activeTab = If(tabs.FirstOrDefault(Function(t) t.Shown AndAlso t.Home), tabs.FirstOrDefault(Function(t) t.Shown))
        End If
        shownMode = mode
        hoverItem = Nothing
        Invalidate()
        RaiseEvent TabChanged()
    End Sub

    ''' <summary>Avati teine sakk.</summary>
    Public Event TabChanged()

    ''' <summary>Avatud on režiimi mõni lisasakk (mitte töösakk ega Fail).</summary>
    Friend ReadOnly Property OnSideTab As Boolean
        Get
            Return activeTab IsNot Nothing AndAlso activeTab.Mode <> "" AndAlso Not activeTab.Home
        End Get
    End Property

    ''' <summary>Kohe hakkab käsk: pooleli olev väli paneelil tuleb enne arvesse võtta. Cancel: väli on vigane, käsk ei alga.</summary>
    Public Event Pressing(e As System.ComponentModel.CancelEventArgs)

    ''' <summary>Avatud saki nimi nii, nagu see koodis on (tõlkimata).</summary>
    Friend ReadOnly Property OpenTab As String
        Get
            Return If(activeTab?.Name, "")
        End Get
    End Property

    ''' <summary>Avab saki nime järgi (kui see praeguses režiimis on).</summary>
    Friend Sub Open(name As String)
        Dim page = tabs.FirstOrDefault(Function(t) t.Shown AndAlso t.Name = name)
        If page Is Nothing OrElse page Is activeTab Then Return
        activeTab = page
        hoverItem = Nothing
        Invalidate()
        RaiseEvent TabChanged()
    End Sub

    ''' <summary>Paremklõps nupul (vasaku tööriistariba kohandamiseks).</summary>
    Public Event ItemRightClicked(item As RibbonItem, place As Point)
    ''' <summary>Käimasoleva käsu nupp muutus (vasak tööriistariba joonistab end uuesti).</summary>
    Public Event RunningChanged()

    Friend ReadOnly Property ActiveItem As RibbonItem
        Get
            Return runningItem
        End Get
    End Property

    ''' <summary>Käsud, mis on režiimis ("2d" või "3d") lindil olemas (ilma menüüde alamvalikuteta), saki järjekorras.</summary>
    Friend Function ItemsForMode(mode As String) As List(Of RibbonItem)
        Dim result As New List(Of RibbonItem)
        For Each page In tabs
            If page.Mode <> "" AndAlso page.Mode <> mode Then Continue For
            For Each group In page.Groups
                For Each item In group.Items
                    If item.Choices Is Nothing AndAlso item.Run IsNot Nothing Then result.Add(item)
                Next
            Next
        Next
        Return result
    End Function

    ''' <summary>Käsk lõppes: ükski nupp ei ole enam esile tõstetud.</summary>
    Friend Sub ClearRunning()
        If runningItem Is Nothing Then Return
        runningItem = Nothing
        Invalidate()
        RaiseEvent RunningChanged()
    End Sub

    Friend ReadOnly Property HasRunning As Boolean
        Get
            Return runningItem IsNot Nothing
        End Get
    End Property

    Friend Sub IconsChanged()
        Invalidate()
    End Sub

    Private ReadOnly Property Ratio As Single
        Get
            Return Math.Max(1.0F, DeviceDpi / 96.0F)
        End Get
    End Property

    Private Function Px(value As Single) As Integer
        Return CInt(Math.Round(value * Ratio))
    End Function

    Friend Function WantedHeight() As Integer
        Return Px(30) + Px(98) + 1
    End Function

    Protected Overrides Sub SetBoundsCore(x As Integer, y As Integer, width As Integer, height As Integer, specified As BoundsSpecified)
        MyBase.SetBoundsCore(x, y, width, WantedHeight(), specified)
    End Sub

    Protected Overrides Sub OnDpiChangedAfterParent(e As EventArgs)
        MyBase.OnDpiChangedAfterParent(e)
        Height = WantedHeight()
        Invalidate()
    End Sub

    ' ---------- paigutus ----------

    Private Function TextWidth(g As Graphics, text As String, face As Font) As Integer
        Return TextRenderer.MeasureText(g, text, face, Size.Empty, TextFormatFlags.NoPadding Or TextFormatFlags.SingleLine).Width
    End Function

    Private Shared Function LargeTextLines(caption As String) As String()
        If caption.Length <= 9 OrElse Not caption.Contains(" "c) Then Return {caption}
        Dim best = -1
        For index = 0 To caption.Length - 1
            If caption(index) = " "c AndAlso (best < 0 OrElse Math.Abs(index - caption.Length \ 2) < Math.Abs(best - caption.Length \ 2)) Then best = index
        Next
        Return {caption.Substring(0, best), caption.Substring(best + 1)}
    End Function

    Private Function ItemWidth(g As Graphics, item As RibbonItem) As Integer
        If item.DrawLarge Then
            Dim widest = LargeTextLines(item.Caption).Max(Function(line) TextWidth(g, line, captionFont))
            Return Math.Max(Px(50), widest + Px(12))
        End If
        Dim width = Px(28)
        If item.DrawLabel Then width = Px(27) + TextWidth(g, item.Caption, captionFont) + Px(7)
        If item.Choices IsNot Nothing Then width += Px(9)
        Return width
    End Function

    ' Paigutab rühma nupud alates kohast left; tagastab rühma laiuse. Väikesed nupud lähevad kolme kaupa veergu.
    Private Function ArrangeGroup(g As Graphics, group As RibbonGroup, left As Integer, top As Integer, rowHeight As Integer) As Integer
        Dim pad = Px(5)
        Dim x = left + pad
        Dim column As New List(Of RibbonItem)
        Dim flush = Sub()
                        If column.Count = 0 Then Return
                        Dim wide = column.Max(Function(entry) ItemWidth(g, entry))
                        For index = 0 To column.Count - 1
                            column(index).Bounds = New Rectangle(x, top + index * rowHeight, wide, rowHeight)
                        Next
                        x += wide + Px(2)
                        column.Clear()
                    End Sub
        For Each item In group.Items
            item.DrawLarge = item.Large AndAlso group.Level < 2
            item.DrawLabel = Not item.IconOnly AndAlso Not item.DrawLarge AndAlso group.Level = 0
            If item.DrawLarge Then
                flush()
                Dim wide = ItemWidth(g, item)
                item.Bounds = New Rectangle(x, top, wide, rowHeight * 3)
                x += wide + Px(2)
            Else
                column.Add(item)
                If column.Count = 3 Then flush()
            End If
        Next
        flush()
        Return Math.Max(x - left + pad - Px(2), Px(44))
    End Function

    Private Sub Arrange(g As Graphics)
        Dim x = Px(6)
        For Each page In tabs
            If Not page.Shown Then
                page.Bounds = Rectangle.Empty
                Continue For
            End If
            Dim wide = TextWidth(g, page.Caption, tabFont) + Px(28)
            page.Bounds = New Rectangle(x, Px(4), wide, Px(26))
            x += wide + Px(2)
        Next
        overflowBounds = Rectangle.Empty
        If activeTab Is Nothing Then Return
        Dim top = Px(30) + Px(4), rowHeight = Px(25)
        Dim room = Width - Px(4)
        For Each group In activeTab.Groups
            group.Level = 0
            group.Hidden = False
        Next
        Dim measure = Function() As Integer
                          Dim total = Px(2)
                          For Each group In activeTab.Groups
                              If group.Hidden Then Continue For
                              group.Wide = ArrangeGroup(g, group, 0, top, rowHeight)
                              total += group.Wide + 1
                          Next
                          Return total
                      End Function
        ' Kitsas aken: paremalt alates jäävad kõigepealt nimed ära, siis muutuvad suured nupud väikeseks, viimaks läheb rühm nupu "»" alla.
        For level = 1 To 2
            For index = activeTab.Groups.Count - 1 To 0 Step -1
                If measure() <= room Then Exit For
                Dim group = activeTab.Groups(index)
                Dim useful = If(level = 1, group.Items.Any(Function(item) Not item.Large AndAlso Not item.IconOnly), group.Items.Any(Function(item) item.Large))
                If useful Then group.Level = level
            Next
        Next
        If measure() > room Then
            room -= Px(26)
            For index = activeTab.Groups.Count - 1 To 1 Step -1
                If measure() <= room Then Exit For
                activeTab.Groups(index).Hidden = True
            Next
            overflowBounds = New Rectangle(Width - Px(26), Px(30) + Px(2), Px(24), Px(98) - Px(6))
        End If
        x = Px(2)
        For Each group In activeTab.Groups
            If group.Hidden Then
                group.Bounds = Rectangle.Empty
                For Each item In group.Items
                    item.Bounds = Rectangle.Empty
                Next
                Continue For
            End If
            Dim wide = ArrangeGroup(g, group, x, top, rowHeight)
            group.Bounds = New Rectangle(x, Px(30), wide, Px(98))
            x += wide + 1
        Next
    End Sub

    ' ---------- joonistamine ----------

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics
        Dim dark = AppTheme.Dark
        Dim strip = If(dark, Color.FromArgb(30, 38, 48), Color.FromArgb(228, 232, 238))
        Dim body = If(dark, Color.FromArgb(44, 54, 66), Color.FromArgb(250, 251, 253))
        Dim edge = If(dark, Color.FromArgb(70, 84, 100), Color.FromArgb(198, 205, 216))
        Dim ink = If(dark, Color.FromArgb(232, 236, 242), Color.FromArgb(34, 42, 54))
        Dim muted = If(dark, Color.FromArgb(160, 172, 188), Color.FromArgb(104, 114, 128))
        Dim accent = If(dark, Color.FromArgb(72, 140, 232), Color.FromArgb(22, 108, 214))
        Dim hoverFill = If(dark, Color.FromArgb(62, 80, 104), Color.FromArgb(222, 234, 250))
        Dim hoverEdge = If(dark, Color.FromArgb(100, 140, 196), Color.FromArgb(150, 186, 236))
        Dim onFill = If(dark, Color.FromArgb(52, 92, 150), Color.FromArgb(198, 220, 250))
        Dim onEdge = If(dark, Color.FromArgb(120, 172, 240), Color.FromArgb(78, 140, 226))
        Arrange(g)
        g.Clear(strip)
        Dim bodyTop = Px(30)
        Using fill As New SolidBrush(body)
            g.FillRectangle(fill, 0, bodyTop, Width, Height - bodyTop)
        End Using
        Using line As New Pen(edge)
            g.DrawLine(line, 0, bodyTop, Width, bodyTop)
            g.DrawLine(line, 0, Height - 1, Width, Height - 1)
        End Using
        ' sakid
        For Each page In tabs
            If Not page.Shown Then Continue For
            Dim box = page.Bounds
            Dim textColour = ink
            If page Is activeTab Then
                Using fill As New SolidBrush(body), line As New Pen(edge), bar As New SolidBrush(accent)
                    g.FillRectangle(fill, box.Left, box.Top, box.Width, box.Height + 1)
                    g.DrawLines(line, New Point() {New Point(box.Left, box.Bottom), New Point(box.Left, box.Top), New Point(box.Right, box.Top), New Point(box.Right, box.Bottom)})
                    g.FillRectangle(bar, box.Left, box.Top, box.Width + 1, Px(2))
                End Using
            ElseIf page.Accent Then
                Using fill As New SolidBrush(If(page Is hoverTab, ControlPaint.Light(accent, 0.3F), accent))
                    g.FillRectangle(fill, box.Left, box.Top, box.Width, box.Height)
                End Using
                textColour = Color.White
            ElseIf page Is hoverTab Then
                Using fill As New SolidBrush(hoverFill)
                    g.FillRectangle(fill, box.Left, box.Top, box.Width, box.Height)
                End Using
            End If
            TextRenderer.DrawText(g, page.Caption, tabFont, box, textColour, TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter Or TextFormatFlags.SingleLine Or TextFormatFlags.NoPadding)
        Next
        If activeTab Is Nothing Then Return
        For Each group In activeTab.Groups
            If group.Hidden Then Continue For
            Using line As New Pen(edge)
                g.DrawLine(line, group.Bounds.Right, group.Bounds.Top + Px(6), group.Bounds.Right, group.Bounds.Bottom - Px(6))
            End Using
            Dim captionBox As New Rectangle(group.Bounds.Left + 1, group.Bounds.Bottom - Px(19), group.Bounds.Width - 2, Px(16))
            TextRenderer.DrawText(g, group.Caption, groupFont, captionBox, muted,
                                  TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter Or TextFormatFlags.SingleLine Or TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPadding)
            For Each item In group.Items
                PaintItem(g, item, dark, ink, hoverFill, hoverEdge, onFill, onEdge)
            Next
        Next
        If Not overflowBounds.IsEmpty Then
            If hoverOverflow Then
                Using fill As New SolidBrush(hoverFill), line As New Pen(hoverEdge)
                    g.FillRectangle(fill, overflowBounds)
                    g.DrawRectangle(line, overflowBounds)
                End Using
            End If
            Dim state = g.Save()
            g.SmoothingMode = SmoothingMode.AntiAlias
            Dim cx = overflowBounds.Left + overflowBounds.Width / 2.0F, cy = overflowBounds.Top + overflowBounds.Height / 2.0F, reach = Px(4)
            Using pen As New Pen(ink, Math.Max(1.5F, Ratio * 1.3F))
                For shift = -1 To 1 Step 2
                    Dim sx = cx + shift * reach * 0.6F - reach * 0.5F
                    g.DrawLines(pen, New PointF() {New PointF(sx, cy - reach), New PointF(sx + reach, cy), New PointF(sx, cy + reach)})
                Next
            End Using
            g.Restore(state)
        End If
    End Sub

    Private Sub PaintItem(g As Graphics, item As RibbonItem, dark As Boolean, ink As Color, hoverFill As Color, hoverEdge As Color, onFill As Color, onEdge As Color)
        Dim box = item.Bounds
        If box.IsEmpty Then Return
        Dim isOn = item Is runningItem
        If Not isOn AndAlso item.IsChecked IsNot Nothing Then
            Try
                isOn = item.IsChecked()
            Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            End Try
        End If
        If isOn OrElse item Is hoverItem Then
            Dim frame As New Rectangle(box.Left, box.Top, box.Width - 1, box.Height - 1)
            Using fill As New SolidBrush(If(isOn, onFill, hoverFill)), line As New Pen(If(isOn, onEdge, hoverEdge))
                g.FillRectangle(fill, frame)
                g.DrawRectangle(line, frame)
            End Using
        End If
        If item.DrawLarge Then
            Dim side = Px(32)
            DrawIcon(g, item, New Rectangle(box.Left + (box.Width - side) \ 2, box.Top + Px(4), side, side), dark)
            Dim lines = LargeTextLines(item.Caption)
            Dim textTop = box.Top + Px(38)
            Dim lineHeight = Px(15)
            For index = 0 To lines.Length - 1
                Dim lineBox As New Rectangle(box.Left, textTop + index * lineHeight, box.Width, lineHeight)
                TextRenderer.DrawText(g, lines(index), captionFont, lineBox, ink, TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter Or TextFormatFlags.SingleLine Or TextFormatFlags.NoPadding)
            Next
            If item.Choices IsNot Nothing Then DrawArrow(g, box.Left + box.Width \ 2, textTop + lines.Length * lineHeight + Px(3), ink)
        Else
            Dim side = Px(19)
            DrawIcon(g, item, New Rectangle(box.Left + Px(4), box.Top + (box.Height - side) \ 2, side, side), dark)
            Dim textRight = box.Right - Px(3)
            If item.Choices IsNot Nothing Then
                DrawArrow(g, box.Right - Px(7), box.Top + box.Height \ 2, ink)
                textRight -= Px(9)
            End If
            If item.DrawLabel Then
                Dim textBox = Rectangle.FromLTRB(box.Left + Px(27), box.Top, textRight, box.Bottom)
                TextRenderer.DrawText(g, item.Caption, captionFont, textBox, ink, TextFormatFlags.Left Or TextFormatFlags.VerticalCenter Or TextFormatFlags.SingleLine Or TextFormatFlags.NoPadding)
            End If
        End If
    End Sub

    Private Sub DrawArrow(g As Graphics, cx As Integer, cy As Integer, ink As Color)
        Dim state = g.Save()
        g.SmoothingMode = SmoothingMode.AntiAlias
        Dim reach = Px(3.2F)
        Using fill As New SolidBrush(ink)
            g.FillPolygon(fill, New PointF() {New PointF(cx - reach, cy - reach * 0.55F), New PointF(cx + reach, cy - reach * 0.55F), New PointF(cx, cy + reach * 0.75F)})
        End Using
        g.Restore(state)
    End Sub

    Private Sub DrawIcon(g As Graphics, item As RibbonItem, box As Rectangle, dark As Boolean)
        If CadIcons.Has(item.IconKey) Then
            CadIcons.Draw(g, item.IconKey, box, dark)
            Return
        End If
        If item.Icon Is Nothing Then Return
        Dim times = Math.Max(1, Math.Min(box.Width \ item.Icon.Width, box.Height \ item.Icon.Height))
        Dim wide = item.Icon.Width * times, tall = item.Icon.Height * times
        Dim state = g.Save()
        g.InterpolationMode = InterpolationMode.NearestNeighbor
        g.PixelOffsetMode = PixelOffsetMode.Half
        g.DrawImage(item.Icon, New Rectangle(box.Left + (box.Width - wide) \ 2, box.Top + (box.Height - tall) \ 2, wide, tall))
        g.Restore(state)
    End Sub

    ' ---------- hiir ----------

    Private Function ItemAt(point As Point) As RibbonItem
        If activeTab Is Nothing Then Return Nothing
        For Each group In activeTab.Groups
            If group.Hidden Then Continue For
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
        Dim over = Not overflowBounds.IsEmpty AndAlso overflowBounds.Contains(e.Location)
        If item Is hoverItem AndAlso page Is hoverTab AndAlso over = hoverOverflow Then Return
        Dim itemChanged = item IsNot hoverItem OrElse over <> hoverOverflow
        hoverItem = item
        hoverTab = page
        hoverOverflow = over
        Invalidate()
        If Not itemChanged Then Return
        Dim text = ""
        If item IsNot Nothing Then
            text = If(String.IsNullOrEmpty(item.Tip) OrElse item.Tip = item.Caption, item.Caption, item.Caption & vbCrLf & item.Tip)
        ElseIf over Then
            text = DxfSorter.UiText.Translate("Veel käske, mis kitsasse aknasse ei mahtunud")
        End If
        tips.SetToolTip(Me, text)
    End Sub

    Protected Overrides Sub OnMouseLeave(e As EventArgs)
        MyBase.OnMouseLeave(e)
        ' Vana spikker ei tohi jääda ootama: muidu ilmus see järgmise saki kohale ja varjas selle.
        tips.SetToolTip(Me, "")
        If hoverItem Is Nothing AndAlso hoverTab Is Nothing AndAlso Not hoverOverflow Then Return
        hoverItem = Nothing
        hoverTab = Nothing
        hoverOverflow = False
        Invalidate()
    End Sub

    Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
        MyBase.OnMouseDown(e)
        If e.Button = MouseButtons.Right Then
            Dim picked = ItemAt(e.Location)
            If picked IsNot Nothing AndAlso picked.Choices Is Nothing AndAlso picked.Run IsNot Nothing Then
                tips.Hide(Me)
                RaiseEvent ItemRightClicked(picked, PointToScreen(e.Location))
            End If
            Return
        End If
        If e.Button <> MouseButtons.Left Then Return
        Dim page = tabs.FirstOrDefault(Function(t) t.Shown AndAlso t.Bounds.Contains(e.Location))
        If page IsNot Nothing Then
            activeTab = page
            RaiseEvent TabChanged()
            hoverItem = Nothing
            tips.SetToolTip(Me, "")
            Invalidate()
            Return
        End If
        tips.Hide(Me)
        If Not overflowBounds.IsEmpty AndAlso overflowBounds.Contains(e.Location) Then
            ShowOverflow()
            Return
        End If
        Dim item = ItemAt(e.Location)
        If item Is Nothing Then Return
        If item.Choices IsNot Nothing Then
            ShowChoices(item.Choices, New Point(item.Bounds.Left, item.Bounds.Bottom))
        Else
            Press(item)
        End If
    End Sub

    Friend Sub Press(item As RibbonItem)
        If item.Run Is Nothing Then Return
        Dim ask As New System.ComponentModel.CancelEventArgs()
        RaiseEvent Pressing(ask)
        If ask.Cancel Then Return
        runningItem = If(item.Sticky, item, Nothing)
        Invalidate()
        RaiseEvent RunningChanged()
        item.Run()
        Invalidate()
        RaiseEvent RunningChanged()
    End Sub

    Private Function MenuEntry(item As RibbonItem) As ToolStripMenuItem
        Dim entry As New ToolStripMenuItem(item.Caption)
        If CadIcons.Has(item.IconKey) Then
            entry.Image = CadIcons.Render(item.IconKey, Px(20), AppTheme.Dark)
        ElseIf item.Icon IsNot Nothing Then
            entry.Image = item.Icon
        End If
        If item.Choices IsNot Nothing Then
            For Each choice In item.Choices
                entry.DropDownItems.Add(MenuEntry(choice))
            Next
        Else
            AddHandler entry.Click, Sub() Press(item)
        End If
        Return entry
    End Function

    Private Sub ShowMenu(menu As ContextMenuStrip, place As Point)
        AddHandler menu.Closed, Sub()
                                    If IsHandleCreated Then BeginInvoke(New Action(Sub() menu.Dispose()))
                                End Sub
        menu.Show(Me, place)
    End Sub

    Private Sub ShowChoices(choices As List(Of RibbonItem), place As Point)
        Dim menu As New ContextMenuStrip With {.Font = captionFont, .ShowImageMargin = True, .ImageScalingSize = New Size(Px(20), Px(20))}
        For Each choice In choices
            menu.Items.Add(MenuEntry(choice))
        Next
        ShowMenu(menu, place)
    End Sub

    ' Kitsas aken: rühmad, mis lindile ei mahtunud, on nupu "»" all menüüna.
    Private Sub ShowOverflow()
        If activeTab Is Nothing Then Return
        Dim menu As New ContextMenuStrip With {.Font = captionFont, .ShowImageMargin = True, .ImageScalingSize = New Size(Px(20), Px(20))}
        For Each group In activeTab.Groups
            If Not group.Hidden Then Continue For
            If menu.Items.Count > 0 Then menu.Items.Add(New ToolStripSeparator())
            menu.Items.Add(New ToolStripMenuItem(group.Caption) With {.Enabled = False})
            For Each item In group.Items
                menu.Items.Add(MenuEntry(item))
            Next
        Next
        ShowMenu(menu, New Point(overflowBounds.Left, overflowBounds.Bottom))
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then
            tips.Dispose()
            captionFont.Dispose()
            groupFont.Dispose()
            tabFont.Dispose()
        End If
        MyBase.Dispose(disposing)
    End Sub
End Class
