Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Windows.Forms

''' <summary>Vestlusakna ikoonid (joonistatakse ise, et Windowsi ikoonifonti ega pilte vaja ei oleks).</summary>
Friend Enum ChatGlyph
    Chats
    Mail
    Drawing
    Star
    StarFilled
    Bulb
    Refresh
    SoundOn
    SoundOff
    Pin
    BellOff
    Clip
    Smile
    Send
    Tick
    DoubleTick
    More
    Reply
    Close
    Plus
    People
    Alert
    Back
    Copy
End Enum

''' <summary>
''' 1.16.0 vestlusakna (postkast + chat) värvid ja joonistamise abid. Kõik kasutaja sisu (nimed, tekstid, failinimed) joonistatakse
''' ise, mitte Label-ite kaudu, et UiTranslate seda ei tõlgiks. Liikmed on klassi Shared, mitte mooduli omad.
''' </summary>
Friend NotInheritable Class ChatStyle
    Private Sub New()
    End Sub

    <Runtime.InteropServices.DllImport("uxtheme.dll", CharSet:=Runtime.InteropServices.CharSet.Unicode)>
    Private Shared Function SetWindowTheme(handle As IntPtr, appName As String, idList As String) As Integer
    End Function

    ''' <summary>Tumedas vaates tume kerimisriba (Windows 10 1809+; vanemal jääb tavaline).</summary>
    Friend Shared Sub ThemeScrollBar(bar As ScrollBar)
        If Not AppTheme.Dark Then Return
        Dim apply = Sub()
                        Dim result = SetWindowTheme(bar.Handle, "DarkMode_Explorer", Nothing)
                    End Sub
        If bar.IsHandleCreated Then apply()
        AddHandler bar.HandleCreated, Sub() apply()
    End Sub

    Private Shared Function Mode(light As Color, dark As Color) As Color
        Return If(AppTheme.Dark, dark, light)
    End Function

    Friend Shared ReadOnly RailBack As Color = Mode(Color.FromArgb(19, 46, 56), Color.FromArgb(13, 22, 30))
    Friend Shared ReadOnly RailText As Color = Color.FromArgb(232, 242, 244)
    Friend Shared ReadOnly RailMuted As Color = Color.FromArgb(150, 186, 194)
    Friend Shared ReadOnly RailSelected As Color = Color.FromArgb(38, 78, 90)
    Friend Shared ReadOnly RailAccent As Color = Color.FromArgb(52, 196, 178)
    Friend Shared ReadOnly ListBack As Color = Mode(Color.White, Color.FromArgb(31, 39, 50))
    Friend Shared ReadOnly ListHover As Color = Mode(Color.FromArgb(240, 245, 250), Color.FromArgb(40, 50, 63))
    Friend Shared ReadOnly ListSelected As Color = Mode(Color.FromArgb(214, 234, 248), Color.FromArgb(0, 74, 94))
    Friend Shared ReadOnly LineColor As Color = Mode(Color.FromArgb(222, 230, 238), Color.FromArgb(58, 71, 88))
    Friend Shared ReadOnly PaneBack As Color = Mode(Color.FromArgb(236, 242, 245), Color.FromArgb(22, 30, 39))
    Friend Shared ReadOnly HeaderBack As Color = Mode(Color.White, Color.FromArgb(31, 39, 50))
    Friend Shared ReadOnly OwnBubble As Color = Mode(Color.FromArgb(214, 240, 236), Color.FromArgb(27, 66, 70))
    Friend Shared ReadOnly OtherBubble As Color = Mode(Color.White, Color.FromArgb(40, 50, 64))
    Friend Shared ReadOnly BubbleEdge As Color = Mode(Color.FromArgb(214, 224, 232), Color.FromArgb(56, 70, 88))
    Friend Shared ReadOnly InsetBack As Color = Mode(Color.FromArgb(243, 247, 251), Color.FromArgb(33, 42, 54))
    Friend Shared ReadOnly OwnInset As Color = Mode(Color.FromArgb(232, 248, 245), Color.FromArgb(21, 54, 58))
    Friend Shared ReadOnly Ink As Color = Mode(Color.FromArgb(19, 38, 57), Color.FromArgb(228, 236, 244))
    Friend Shared ReadOnly Accent As Color = Mode(Color.FromArgb(0, 98, 120), Color.FromArgb(0, 132, 160))
    Friend Shared ReadOnly UnreadColor As Color = Color.FromArgb(0, 120, 212)
    Friend Shared ReadOnly LinkColor As Color = Mode(Color.FromArgb(0, 92, 150), Color.FromArgb(125, 200, 255))
    Friend Shared ReadOnly OnlineColor As Color = Color.FromArgb(46, 184, 92)

    ''' <summary>Vestluse oleku värv (kollane ootel, punane pooleli, roheline lahendatud).</summary>
    Friend Shared Function StateColor(state As String) As Color
        Select Case state
            Case "solved" : Return Color.FromArgb(40, 160, 70)
            Case "active" : Return Color.FromArgb(215, 50, 60)
            Case Else : Return Color.FromArgb(240, 175, 20)
        End Select
    End Function

    Friend Shared Function StateName(state As String) As String
        Select Case state
            Case "solved" : Return T("Lahendatud")
            Case "active" : Return T("Pooleli")
            Case Else : Return T("Ootel")
        End Select
    End Function

    ''' <summary>Programmi enda tekst valitud keelde (kasutaja sisu siit läbi ei käi).</summary>
    Friend Shared Function T(text As String) As String
        Return DxfSorter.UiText.Translate(text)
    End Function

    Friend Shared Function Blend(baseColor As Color, tint As Color, amount As Double) As Color
        Return Color.FromArgb(CInt(baseColor.R + (CInt(tint.R) - CInt(baseColor.R)) * amount), CInt(baseColor.G + (CInt(tint.G) - CInt(baseColor.G)) * amount),
                              CInt(baseColor.B + (CInt(tint.B) - CInt(baseColor.B)) * amount))
    End Function

    Friend Shared Function HexColor(value As String) As Color
        Try
            Return ColorTranslator.FromHtml(value)
        Catch ex As Exception When TypeOf ex Is ArgumentException OrElse TypeOf ex Is FormatException
            Return Color.FromArgb(91, 122, 153)
        End Try
    End Function

    Friend Shared Function RoundPath(box As Rectangle, radius As Integer) As GraphicsPath
        Dim path As New GraphicsPath()
        Dim d = Math.Max(2, Math.Min(radius * 2, Math.Min(box.Width, box.Height)))
        path.AddArc(box.Left, box.Top, d, d, 180, 90)
        path.AddArc(box.Right - d, box.Top, d, d, 270, 90)
        path.AddArc(box.Right - d, box.Bottom - d, d, d, 0, 90)
        path.AddArc(box.Left, box.Bottom - d, d, d, 90, 90)
        path.CloseFigure()
        Return path
    End Function

    Friend Shared Sub FillRound(g As Graphics, box As Rectangle, radius As Integer, fill As Color)
        If box.Width <= 0 OrElse box.Height <= 0 Then Return
        Dim previous = g.SmoothingMode
        g.SmoothingMode = SmoothingMode.AntiAlias
        Using path = RoundPath(box, radius), brush As New SolidBrush(fill)
            g.FillPath(brush, path)
        End Using
        g.SmoothingMode = previous
    End Sub

    Friend Shared Sub StrokeRound(g As Graphics, box As Rectangle, radius As Integer, edge As Color, Optional thickness As Single = 1.0F)
        If box.Width <= 0 OrElse box.Height <= 0 Then Return
        Dim previous = g.SmoothingMode
        g.SmoothingMode = SmoothingMode.AntiAlias
        Using path = RoundPath(box, radius), pen As New Pen(edge, thickness)
            g.DrawPath(pen, path)
        End Using
        g.SmoothingMode = previous
    End Sub

    Friend Const LineFlags As TextFormatFlags = TextFormatFlags.NoPrefix Or TextFormatFlags.EndEllipsis Or TextFormatFlags.SingleLine Or
        TextFormatFlags.VerticalCenter Or TextFormatFlags.Left Or TextFormatFlags.NoPadding

    Friend Const WrapFlags As TextFormatFlags = TextFormatFlags.NoPrefix Or TextFormatFlags.WordBreak Or TextFormatFlags.TextBoxControl Or
        TextFormatFlags.NoPadding Or TextFormatFlags.Left

    Friend Const CenterFlags As TextFormatFlags = TextFormatFlags.NoPrefix Or TextFormatFlags.SingleLine Or TextFormatFlags.VerticalCenter Or
        TextFormatFlags.HorizontalCenter Or TextFormatFlags.NoPadding Or TextFormatFlags.EndEllipsis

    Friend Shared Function LineWidth(g As IDeviceContext, value As String, face As Font) As Integer
        Return TextRenderer.MeasureText(g, value, face, Unbounded, MeasureFlags).Width
    End Function

    ' Mõõtmine ilma kärpimiseta ja suure alaga (EndEllipsis + tühi ala annaks liiga väikese laiuse).
    Private Const MeasureFlags As TextFormatFlags = TextFormatFlags.NoPrefix Or TextFormatFlags.SingleLine Or TextFormatFlags.NoPadding
    Private Shared ReadOnly Unbounded As New Size(Integer.MaxValue, Integer.MaxValue)

    Friend Shared Function Measure(value As String, face As Font) As Size
        Return TextRenderer.MeasureText(value, face, Unbounded, MeasureFlags)
    End Function

    ''' <summary>AppTheme värvib lapsed loomishetke vanema järgi: konteinerid ja sildid saavad õige tausta.</summary>
    Friend Shared Sub Recolor(root As Control, fill As Color)
        For Each child As Control In root.Controls
            If TypeOf child Is Panel OrElse TypeOf child Is Label OrElse TypeOf child Is CheckBox Then child.BackColor = fill
            Recolor(child, fill)
        Next
    End Sub

    ''' <summary>Üherealine tekst (kärbitakse …-ga).</summary>
    Friend Shared Sub DrawLine(g As Graphics, value As String, face As Font, box As Rectangle, ink As Color, Optional extra As TextFormatFlags = TextFormatFlags.Default)
        If box.Width <= 0 OrElse box.Height <= 0 OrElse String.IsNullOrEmpty(value) Then Return
        TextRenderer.DrawText(g, value.Replace(vbCr, " ").Replace(vbLf, " "), face, box, ink, LineFlags Or extra)
    End Sub

    ''' <summary>Loendurimärk (lugemata arv); tagastab joonistatud ala laiuse.</summary>
    Friend Shared Function DrawBadge(g As Graphics, count As Integer, face As Font, right As Integer, centerY As Integer, fill As Color) As Integer
        If count <= 0 Then Return 0
        Dim caption = If(count > 99, "99+", count.ToString())
        Dim measured = Measure(caption, face)
        Dim height = measured.Height + 2
        Dim width = Math.Max(height, measured.Width + 8)
        Dim box As New Rectangle(right - width, centerY - height \ 2, width, height)
        FillRound(g, box, height \ 2, fill)
        TextRenderer.DrawText(g, caption, face, box, Color.White, CenterFlags)
        Return width
    End Function

    ''' <summary>Ümmargune avatar algustähtedega; värv püsiv võtme (aadress, rühm, kanal) järgi mõlemas kliendis.</summary>
    Friend Shared Sub DrawAvatar(g As Graphics, box As Rectangle, name As String, key As String, face As Font,
                                 Optional online As Boolean = False, Optional ringColor As Color = Nothing)
        Dim previous = g.SmoothingMode
        g.SmoothingMode = SmoothingMode.AntiAlias
        Using brush As New SolidBrush(HexColor(DxfSorter.Chat.ChatBoard.AvatarColor(key)))
            g.FillEllipse(brush, box)
        End Using
        Dim isChannel = key.StartsWith("c:", StringComparison.Ordinal)
        Dim isGroup = key.StartsWith("g:", StringComparison.Ordinal)
        If isGroup Then
            DrawGlyph(g, ChatGlyph.People, Rectangle.Inflate(box, -box.Width \ 5, -box.Height \ 5), Color.White)
        Else
            Dim initials = If(isChannel, "#", DxfSorter.Chat.ChatBoard.Initials(name))
            TextRenderer.DrawText(g, initials, face, box, Color.White, CenterFlags)
        End If
        If online Then
            Dim dot = Math.Max(8, box.Width \ 4)
            Dim spot As New Rectangle(box.Right - dot, box.Bottom - dot, dot, dot)
            g.SmoothingMode = SmoothingMode.AntiAlias
            Using ring As New SolidBrush(If(ringColor.IsEmpty, ListBack, ringColor))
                g.FillEllipse(ring, Rectangle.Inflate(spot, 2, 2))
            End Using
            Using brush As New SolidBrush(OnlineColor)
                g.FillEllipse(brush, spot)
            End Using
        End If
        g.SmoothingMode = previous
    End Sub

    ''' <summary>Ikoon pildina nupule (1.18.0, päise nupp "Vestlused"): ruut küljega side, paremal gap pikslit tühja,
    ''' et märk ei oleks nupu tekstiga kokku surutud. Kutsuja vabastab pildi.</summary>
    Friend Shared Function GlyphPicture(glyph As ChatGlyph, side As Integer, ink As Color, Optional gap As Integer = 0) As Bitmap
        Dim picture As New Bitmap(Math.Max(1, side + gap), Math.Max(1, side))
        Using g = Graphics.FromImage(picture)
            DrawGlyph(g, glyph, New Rectangle(0, 0, side, side), ink)
        End Using
        Return picture
    End Function

    ''' <summary>Ikoon ruudus box (joonistatakse vektorina, sobib igale skaleeringule).</summary>
    Friend Shared Sub DrawGlyph(g As Graphics, glyph As ChatGlyph, box As Rectangle, ink As Color)
        If box.Width <= 2 OrElse box.Height <= 2 Then Return
        Dim previous = g.SmoothingMode
        g.SmoothingMode = SmoothingMode.AntiAlias
        Dim s = CSng(Math.Min(box.Width, box.Height))
        Dim x = CSng(box.Left + (box.Width - s) / 2.0F)
        Dim y = CSng(box.Top + (box.Height - s) / 2.0F)
        Dim w = Math.Max(1.4F, s / 12.0F)
        Using pen As New Pen(ink, w) With {.StartCap = LineCap.Round, .EndCap = LineCap.Round, .LineJoin = LineJoin.Round}, brush As New SolidBrush(ink)
            Dim P = Function(px As Single, py As Single) New PointF(x + px * s, y + py * s)
            Dim R = Function(px As Single, py As Single, pw As Single, ph As Single) New RectangleF(x + px * s, y + py * s, pw * s, ph * s)
            Select Case glyph
                Case ChatGlyph.Chats
                    Using path As New GraphicsPath()
                        Dim body = R(0.08F, 0.14F, 0.84F, 0.6F)
                        Dim d = 0.24F * s
                        path.AddArc(body.Left, body.Top, d, d, 180, 90)
                        path.AddArc(body.Right - d, body.Top, d, d, 270, 90)
                        path.AddArc(body.Right - d, body.Bottom - d, d, d, 0, 90)
                        path.AddLine(P(0.42F, 0.74F), P(0.24F, 0.9F))
                        path.AddLine(P(0.24F, 0.9F), P(0.26F, 0.74F))
                        path.AddArc(body.Left, body.Bottom - d, d, d, 90, 90)
                        path.CloseFigure()
                        g.DrawPath(pen, path)
                    End Using
                    For Each dot In {0.32F, 0.5F, 0.68F}
                        g.FillEllipse(brush, R(dot - 0.045F, 0.395F, 0.09F, 0.09F))
                    Next
                Case ChatGlyph.Mail
                    g.DrawRectangle(pen, x + 0.08F * s, y + 0.2F * s, 0.84F * s, 0.6F * s)
                    g.DrawLines(pen, {P(0.08F, 0.24F), P(0.5F, 0.55F), P(0.92F, 0.24F)})
                Case ChatGlyph.Drawing
                    g.DrawPolygon(pen, {P(0.2F, 0.08F), P(0.62F, 0.08F), P(0.8F, 0.26F), P(0.8F, 0.92F), P(0.2F, 0.92F)})
                    g.DrawLines(pen, {P(0.62F, 0.08F), P(0.62F, 0.26F), P(0.8F, 0.26F)})
                    g.DrawLine(pen, P(0.32F, 0.68F), P(0.68F, 0.68F))
                    g.DrawLine(pen, P(0.32F, 0.6F), P(0.32F, 0.76F))
                    g.DrawLine(pen, P(0.68F, 0.6F), P(0.68F, 0.76F))
                    g.DrawLines(pen, {P(0.34F, 0.48F), P(0.34F, 0.34F), P(0.52F, 0.48F), P(0.34F, 0.48F)})
                Case ChatGlyph.Star, ChatGlyph.StarFilled
                    Dim points(9) As PointF
                    For i = 0 To 9
                        Dim angle = -Math.PI / 2 + i * Math.PI / 5
                        Dim radius = If(i Mod 2 = 0, 0.46, 0.2)
                        points(i) = P(CSng(0.5 + radius * Math.Cos(angle)), CSng(0.53 + radius * Math.Sin(angle)))
                    Next
                    If glyph = ChatGlyph.StarFilled Then g.FillPolygon(brush, points) Else g.DrawPolygon(pen, points)
                Case ChatGlyph.Bulb
                    g.DrawArc(pen, R(0.24F, 0.08F, 0.52F, 0.52F), 130, 280)
                    g.DrawLine(pen, P(0.33F, 0.53F), P(0.39F, 0.7F))
                    g.DrawLine(pen, P(0.67F, 0.53F), P(0.61F, 0.7F))
                    g.DrawLine(pen, P(0.39F, 0.72F), P(0.61F, 0.72F))
                    g.DrawLine(pen, P(0.4F, 0.82F), P(0.6F, 0.82F))
                    g.DrawLine(pen, P(0.45F, 0.92F), P(0.55F, 0.92F))
                Case ChatGlyph.Refresh
                    g.DrawArc(pen, R(0.16F, 0.16F, 0.68F, 0.68F), -30, 140)
                    g.DrawArc(pen, R(0.16F, 0.16F, 0.68F, 0.68F), 150, 140)
                    g.FillPolygon(brush, {P(0.66F, 0.1F), P(0.9F, 0.2F), P(0.68F, 0.36F)})
                    g.FillPolygon(brush, {P(0.34F, 0.9F), P(0.1F, 0.8F), P(0.32F, 0.64F)})
                Case ChatGlyph.SoundOn, ChatGlyph.SoundOff
                    g.DrawPolygon(pen, {P(0.1F, 0.36F), P(0.26F, 0.36F), P(0.48F, 0.16F), P(0.48F, 0.84F), P(0.26F, 0.64F), P(0.1F, 0.64F)})
                    If glyph = ChatGlyph.SoundOn Then
                        g.DrawArc(pen, R(0.38F, 0.3F, 0.34F, 0.4F), -55, 110)
                        g.DrawArc(pen, R(0.36F, 0.16F, 0.56F, 0.68F), -50, 100)
                    Else
                        g.DrawLine(pen, P(0.62F, 0.38F), P(0.9F, 0.62F))
                        g.DrawLine(pen, P(0.9F, 0.38F), P(0.62F, 0.62F))
                    End If
                Case ChatGlyph.Pin
                    g.DrawPolygon(pen, {P(0.56F, 0.1F), P(0.9F, 0.44F), P(0.74F, 0.48F), P(0.62F, 0.7F), P(0.3F, 0.38F), P(0.52F, 0.26F)})
                    g.DrawLine(pen, P(0.42F, 0.58F), P(0.12F, 0.88F))
                Case ChatGlyph.BellOff
                    g.DrawArc(pen, R(0.26F, 0.16F, 0.48F, 0.5F), 180, 180)
                    g.DrawLines(pen, {P(0.26F, 0.41F), P(0.24F, 0.64F), P(0.14F, 0.76F), P(0.86F, 0.76F), P(0.76F, 0.64F), P(0.74F, 0.41F)})
                    g.DrawArc(pen, R(0.42F, 0.76F, 0.16F, 0.14F), 0, 180)
                    g.DrawLine(pen, P(0.14F, 0.12F), P(0.86F, 0.88F))
                Case ChatGlyph.Clip
                    Using path As New GraphicsPath()
                        path.AddLine(P(0.72F, 0.3F), P(0.72F, 0.68F))
                        path.AddArc(R(0.28F, 0.46F, 0.44F, 0.44F), 0, 180)
                        path.AddLine(P(0.28F, 0.68F), P(0.28F, 0.24F))
                        path.AddArc(R(0.28F, 0.08F, 0.3F, 0.3F), 180, 180)
                        path.AddLine(P(0.58F, 0.23F), P(0.58F, 0.66F))
                        path.AddArc(R(0.42F, 0.58F, 0.16F, 0.16F), 0, 180)
                        path.AddLine(P(0.42F, 0.66F), P(0.42F, 0.32F))
                        g.DrawPath(pen, path)
                    End Using
                Case ChatGlyph.Smile
                    g.DrawEllipse(pen, R(0.08F, 0.08F, 0.84F, 0.84F))
                    g.FillEllipse(brush, R(0.31F, 0.32F, 0.11F, 0.11F))
                    g.FillEllipse(brush, R(0.58F, 0.32F, 0.11F, 0.11F))
                    g.DrawArc(pen, R(0.28F, 0.34F, 0.44F, 0.4F), 25, 130)
                Case ChatGlyph.Send
                    g.FillPolygon(brush, {P(0.08F, 0.14F), P(0.94F, 0.5F), P(0.08F, 0.86F), P(0.2F, 0.56F), P(0.56F, 0.5F), P(0.2F, 0.44F)})
                Case ChatGlyph.Tick
                    g.DrawLines(pen, {P(0.18F, 0.54F), P(0.4F, 0.74F), P(0.82F, 0.28F)})
                Case ChatGlyph.DoubleTick
                    g.DrawLines(pen, {P(0.04F, 0.54F), P(0.24F, 0.74F), P(0.62F, 0.28F)})
                    g.DrawLines(pen, {P(0.42F, 0.68F), P(0.48F, 0.74F), P(0.94F, 0.28F)})
                Case ChatGlyph.More
                    For Each dot In {0.2F, 0.5F, 0.8F}
                        g.FillEllipse(brush, R(dot - 0.085F, 0.415F, 0.17F, 0.17F))
                    Next
                Case ChatGlyph.Reply
                    g.DrawLines(pen, {P(0.42F, 0.2F), P(0.12F, 0.46F), P(0.42F, 0.72F)})
                    g.DrawBezier(pen, P(0.12F, 0.46F), P(0.58F, 0.44F), P(0.84F, 0.5F), P(0.88F, 0.82F))
                Case ChatGlyph.Close
                    g.DrawLine(pen, P(0.24F, 0.24F), P(0.76F, 0.76F))
                    g.DrawLine(pen, P(0.76F, 0.24F), P(0.24F, 0.76F))
                Case ChatGlyph.Plus
                    g.DrawLine(pen, P(0.5F, 0.16F), P(0.5F, 0.84F))
                    g.DrawLine(pen, P(0.16F, 0.5F), P(0.84F, 0.5F))
                Case ChatGlyph.People
                    g.DrawEllipse(pen, R(0.24F, 0.1F, 0.32F, 0.32F))
                    g.DrawArc(pen, R(0.08F, 0.5F, 0.64F, 0.72F), 180, 180)
                    g.DrawArc(pen, R(0.54F, 0.2F, 0.26F, 0.26F), -90, 200)
                    g.DrawArc(pen, R(0.56F, 0.56F, 0.38F, 0.6F), 250, 110)
                Case ChatGlyph.Alert
                    g.DrawPolygon(pen, {P(0.5F, 0.08F), P(0.94F, 0.88F), P(0.06F, 0.88F)})
                    g.DrawLine(pen, P(0.5F, 0.38F), P(0.5F, 0.62F))
                    g.FillEllipse(brush, R(0.45F, 0.7F, 0.1F, 0.1F))
                Case ChatGlyph.Back
                    g.DrawLines(pen, {P(0.6F, 0.2F), P(0.3F, 0.5F), P(0.6F, 0.8F)})
                Case ChatGlyph.Copy
                    ' Kaks lehte: tagumise nurk ja eesmine leht.
                    g.DrawRectangle(pen, x + 0.36F * s, y + 0.32F * s, 0.5F * s, 0.56F * s)
                    g.DrawLines(pen, {P(0.16F, 0.68F), P(0.16F, 0.12F), P(0.66F, 0.12F)})
            End Select
        End Using
        g.SmoothingMode = previous
    End Sub
End Class

''' <summary>Ikooniga nupp (manus, emotikon jms); tekst puudub, seletus on vihjes ja AccessibleName-is.</summary>
Friend NotInheritable Class ChatIconButton
    Inherits Button

    Public Property Glyph As ChatGlyph
    Public Property Ink As Color = ChatStyle.Ink
    ''' <summary>Täidetud ümmargune nupp (saatmine).</summary>
    Public Property Filled As Boolean
    ''' <summary>Nupp on süvendatud taustaga riba sees (vastuse- ja osalejate riba).</summary>
    Public Property OnInset As Boolean
    Private hover As Boolean

    Public Sub New(glyph As ChatGlyph, caption As String)
        Me.Glyph = glyph
        AccessibleName = ChatStyle.T(caption)
        FlatStyle = FlatStyle.Flat
        FlatAppearance.BorderSize = 0
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer, True)
        Cursor = Cursors.Hand
        Margin = New Padding(1)
        Tag = "icon"
    End Sub

    ' Ainult ikoon: suurus tuleb paigutusest.
    Public Overrides Function GetPreferredSize(proposedSize As Size) As Size
        Return Size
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
        Dim backing = If(OnInset, ChatStyle.InsetBack, If(Parent IsNot Nothing, Parent.BackColor, ChatStyle.HeaderBack))
        g.Clear(backing)
        Dim side = Math.Min(Width, Height) * 3 \ 5
        If Filled Then
            Dim size = Math.Min(Width, Height) - 2
            Dim fill = If(Not Enabled, ChatStyle.Blend(backing, ChatStyle.Accent, 0.4), If(hover, ChatStyle.Blend(ChatStyle.Accent, Color.White, 0.15), ChatStyle.Accent))
            ChatStyle.FillRound(g, New Rectangle((Width - size) \ 2, (Height - size) \ 2, size, size), size \ 2, fill)
            side = size \ 2
            ChatStyle.DrawGlyph(g, Glyph, New Rectangle((Width - side) \ 2 + LogicalToDeviceUnits(1), (Height - side) \ 2, side, side), Color.White)
        Else
            If hover AndAlso Enabled Then ChatStyle.FillRound(g, New Rectangle(0, 0, Width - 1, Height - 1), LogicalToDeviceUnits(6), ChatStyle.ListHover)
            ChatStyle.DrawGlyph(g, Glyph, New Rectangle((Width - side) \ 2, (Height - side) \ 2, side, side),
                                If(Enabled, Ink, ChatStyle.Blend(backing, Ink, 0.35)))
        End If
        If Focused AndAlso ShowFocusCues Then ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -3, -3))
    End Sub
End Class
