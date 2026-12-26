Imports System.Drawing
Imports System.IO
Imports System.Windows.Forms

''' <summary>
''' Joonise lohistamine aknasse (kasutaja 15.12.2026: "windowsi omas võiks ka saada lohistada joonist nagu veebi oma").
''' Kogu vaade võtab failid vastu, ka selle sees olevad tabelid, nupud ja hiljem lisatud juhtelemendid. Teise vaate sisse pandud
''' vaade (nt Laserile puhastaja vahelehel) jääb oma käsitleja juurde.
''' 19.12.2026 (kasutaja: "siia võiks saada faili avamise asemel ka faili lohistada nagu veebi variandil on ... kõikide nende akendele"):
''' lohistamine töötas, aga seda ei olnud näha. Nüüd on igas töövaates nähtav katkendjoonega ala (<see cref="DropZone"/>), mis
''' värvub, kui sobiv fail on akna kohal; klõps alal avab failivaliku.
''' </summary>
Friend Module FileDrop
    Private ReadOnly roots As New HashSet(Of Control)()

    ''' <param name="extensions">Lubatud laiendid punktiga (".dxf"); kaust on lubatud, kui <paramref name="folders"/>.</param>
    ''' <param name="feedback">Kutsutakse True-ga, kui sobiv fail jõuab akna kohale, ja False-ga, kui see lahkub või lastakse lahti.</param>
    ''' <param name="anyFile">1.18.0: iga fail sobib (vestluse manused), laiendeid ei vaadata.</param>
    Public Sub Enable(root As Control, extensions As IEnumerable(Of String), handler As Action(Of String()), Optional folders As Boolean = False,
                      Optional feedback As Action(Of Boolean) = Nothing, Optional anyFile As Boolean = False)
        Dim allowed = New HashSet(Of String)(extensions, StringComparer.OrdinalIgnoreCase)
        Dim accept As Func(Of String(), String()) =
            Function(items) items.Where(Function(item) (folders AndAlso Directory.Exists(item)) OrElse
                                            (File.Exists(item) AndAlso (anyFile OrElse allowed.Contains(Path.GetExtension(item))))).ToArray()
        roots.Add(root)
        AddHandler root.Disposed, Sub() roots.Remove(root)
        Attach(root, root, accept, handler, feedback)
    End Sub

    Private Sub Attach(control As Control, root As Control, accept As Func(Of String(), String()), handler As Action(Of String()), feedback As Action(Of Boolean))
        If control IsNot root AndAlso roots.Contains(control) Then Return
        control.AllowDrop = True
        AddHandler control.DragEnter, Sub(sender, e)
                                          Dim files = Dropped(e)
                                          Dim usable = files IsNot Nothing AndAlso accept(files).Length > 0
                                          e.Effect = If(usable, DragDropEffects.Copy, DragDropEffects.None)
                                          If usable AndAlso feedback IsNot Nothing Then feedback(True)
                                      End Sub
        AddHandler control.DragLeave, Sub(sender, e)
                                          If feedback IsNot Nothing Then feedback(False)
                                      End Sub
        AddHandler control.DragDrop, Sub(sender, e)
                                         If feedback IsNot Nothing Then feedback(False)
                                         Dim files = Dropped(e)
                                         If files Is Nothing Then Return
                                         Dim usable = accept(files)
                                         If usable.Length = 0 Then Return
                                         ' Käsitleja võib avada dialoogi: lohistamise lõpp ei tohi seda oodata (Explorer jääks kinni).
                                         Dim owner = If(root.IsHandleCreated, root, control)
                                         owner.BeginInvoke(Sub() handler(usable))
                                     End Sub
        AddHandler control.ControlAdded, Sub(sender, e) Attach(e.Control, root, accept, handler, feedback)
        For Each child As Control In control.Controls
            Attach(child, root, accept, handler, feedback)
        Next
    End Sub

    Private Function Dropped(e As DragEventArgs) As String()
        If e.Data Is Nothing OrElse Not e.Data.GetDataPresent(DataFormats.FileDrop) Then Return Nothing
        Return TryCast(e.Data.GetData(DataFormats.FileDrop), String())
    End Function
End Module

''' <summary>
''' Nähtav lohistamise ala nagu veebis (katkendjoonega kast, kasutaja soov 19.12.2026). Klõps avab failivaliku; kui sobiv fail on akna
''' kohal, läheb raam tumedaks (<see cref="Dragging"/>, mille kutsub <see cref="FileDrop"/>). Faili võib lasta lahti ükskõik kus vaates.
''' </summary>
Friend NotInheritable Class DropZone
    Inherits Label

    Private hot As Boolean

    Public Sub New(caption As String, open As Action)
        SetStyle(ControlStyles.Selectable, True)
        TabStop = True
        AccessibleRole = AccessibleRole.PushButton
        AddHandler KeyDown, Sub(sender, e)
                                If e.KeyCode <> Keys.Enter AndAlso e.KeyCode <> Keys.Space Then Return
                                e.SuppressKeyPress = True
                                open()
                            End Sub
        AddHandler GotFocus, Sub() Invalidate()
        AddHandler LostFocus, Sub() Invalidate()
        Text = caption
        AutoSize = True
        TextAlign = ContentAlignment.MiddleCenter
        Padding = New Padding(10, 9, 10, 9)
        Margin = New Padding(0, 0, 0, 6)
        Cursor = Cursors.Hand
        Tag = "muted"
        AddHandler Click, Sub(sender, e) open()
        AddHandler MouseEnter, Sub(sender, e) SetHot(True)
        AddHandler MouseLeave, Sub(sender, e) SetHot(False)
    End Sub

    ''' <summary>Sobiv fail on akna kohal (True) või lahkus / lasti lahti (False).</summary>
    Public Sub Dragging(active As Boolean)
        SetHot(active)
    End Sub

    Private Sub SetHot(value As Boolean)
        If hot = value Then Return
        hot = value
        Invalidate()
    End Sub

    ' 1.13.53 (kasutaja 21.12.2026: "see aken visuaalselt ilusamaks"): ümarad nurgad, kerge taust, kursori all sinakas.
    ' Mitmerealise teksti esimene rida on rõhutatud (pealkiri), ülejäänud read hallimad (failitüübid).
    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics
        g.Clear(BackColor)
        ' Akna käivitumisel või väga kitsas veerus ei mahu ala raamigi (GDI+ annaks vea).
        If Width < 24 OrElse Height < 24 Then Return
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias
        Dim dark = AppTheme.Dark
        Dim fill = If(hot, If(dark, Color.FromArgb(0, 64, 80), Color.FromArgb(226, 242, 246)), If(dark, Color.FromArgb(36, 45, 57), Color.FromArgb(245, 249, 252)))
        Dim edge = If(hot, If(dark, Color.FromArgb(0, 142, 170), Color.FromArgb(0, 98, 120)), If(dark, Color.FromArgb(90, 108, 128), Color.FromArgb(160, 178, 196)))
        Using path = RoundedRectangle(New RectangleF(1.5F, 1.5F, Width - 4, Height - 4), 8), brush As New SolidBrush(fill), pen As New Pen(edge, If(hot, 2.5F, 1.5F))
            pen.DashStyle = System.Drawing.Drawing2D.DashStyle.Dash
            g.FillPath(brush, path)
            g.DrawPath(pen, path)
        End Using
        Dim lines = Text.Replace(vbCr, "").Split(ChrW(10))
        Dim title = lines(0)
        Dim rest = String.Join(Environment.NewLine, lines.Skip(1))
        Dim titleColor = If(hot, If(dark, Color.FromArgb(130, 210, 230), Color.FromArgb(0, 98, 120)), If(dark, Color.FromArgb(228, 236, 244), Color.FromArgb(19, 38, 57)))
        Dim restColor = If(dark, Color.FromArgb(156, 172, 190), Color.FromArgb(70, 91, 111))
        Dim area As New Rectangle(Padding.Left, Padding.Top, Math.Max(1, Width - Padding.Horizontal), Math.Max(1, Height - Padding.Vertical))
        Dim flags = TextFormatFlags.HorizontalCenter Or TextFormatFlags.WordBreak Or TextFormatFlags.NoPrefix
        Using strong As New Font(Font, If(rest = "", FontStyle.Regular, FontStyle.Bold))
            Dim titleSize = TextRenderer.MeasureText(g, title, strong, New Size(area.Width, 0), flags)
            Dim restSize = If(rest = "", Size.Empty, TextRenderer.MeasureText(g, rest, Font, New Size(area.Width, 0), flags))
            Dim top = area.Top + Math.Max(0, (area.Height - titleSize.Height - restSize.Height) \ 2)
            TextRenderer.DrawText(g, title, strong, New Rectangle(area.Left, top, area.Width, titleSize.Height), titleColor, flags)
            If rest <> "" Then TextRenderer.DrawText(g, rest, Font, New Rectangle(area.Left, top + titleSize.Height + 2, area.Width, restSize.Height), restColor, flags)
        End Using
        If Focused Then ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -5, -5))
    End Sub

    Private Shared Function RoundedRectangle(bounds As RectangleF, radius As Single) As System.Drawing.Drawing2D.GraphicsPath
        Dim path As New System.Drawing.Drawing2D.GraphicsPath()
        Dim d = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height))
        path.AddArc(bounds.Left, bounds.Top, d, d, 180, 90)
        path.AddArc(bounds.Right - d, bounds.Top, d, d, 270, 90)
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90)
        path.AddArc(bounds.Left, bounds.Bottom - d, d, d, 90, 90)
        path.CloseFigure()
        Return path
    End Function
End Class
