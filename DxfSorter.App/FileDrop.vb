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
    Public Sub Enable(root As Control, extensions As IEnumerable(Of String), handler As Action(Of String()), Optional folders As Boolean = False,
                      Optional feedback As Action(Of Boolean) = Nothing)
        Dim allowed = New HashSet(Of String)(extensions, StringComparer.OrdinalIgnoreCase)
        Dim accept As Func(Of String(), String()) =
            Function(items) items.Where(Function(item) (folders AndAlso Directory.Exists(item)) OrElse
                                            (File.Exists(item) AndAlso allowed.Contains(Path.GetExtension(item)))).ToArray()
        roots.Add(root)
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

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        MyBase.OnPaint(e)
        Using pen As New Pen(If(hot, Color.FromArgb(0, 98, 120), Color.FromArgb(150, 170, 190)), If(hot, 3.0F, 2.0F))
            pen.DashStyle = System.Drawing.Drawing2D.DashStyle.Dash
            e.Graphics.DrawRectangle(pen, 1, 1, Width - 3, Height - 3)
        End Using
    End Sub
End Class
