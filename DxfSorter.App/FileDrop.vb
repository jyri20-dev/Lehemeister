Imports System.IO
Imports System.Windows.Forms

''' <summary>
''' Joonise lohistamine aknasse (kasutaja 15.12.2026: "windowsi omas võiks ka saada lohistada joonist nagu veebi oma").
''' Kogu vaade võtab failid vastu, ka selle sees olevad tabelid, nupud ja hiljem lisatud juhtelemendid. Teise vaate sisse pandud
''' vaade (nt Laserile puhastaja vahelehel) jääb oma käsitleja juurde.
''' </summary>
Friend Module FileDrop
    Private ReadOnly roots As New HashSet(Of Control)()

    ''' <param name="extensions">Lubatud laiendid punktiga (".dxf"); kaust on lubatud, kui <paramref name="folders"/>.</param>
    Public Sub Enable(root As Control, extensions As IEnumerable(Of String), handler As Action(Of String()), Optional folders As Boolean = False)
        Dim allowed = New HashSet(Of String)(extensions, StringComparer.OrdinalIgnoreCase)
        Dim accept As Func(Of String(), String()) =
            Function(items) items.Where(Function(item) (folders AndAlso Directory.Exists(item)) OrElse
                                            (File.Exists(item) AndAlso allowed.Contains(Path.GetExtension(item)))).ToArray()
        roots.Add(root)
        Attach(root, root, accept, handler)
    End Sub

    Private Sub Attach(control As Control, root As Control, accept As Func(Of String(), String()), handler As Action(Of String()))
        If control IsNot root AndAlso roots.Contains(control) Then Return
        control.AllowDrop = True
        AddHandler control.DragEnter, Sub(sender, e)
                                          Dim files = Dropped(e)
                                          e.Effect = If(files IsNot Nothing AndAlso accept(files).Length > 0, DragDropEffects.Copy, DragDropEffects.None)
                                      End Sub
        AddHandler control.DragDrop, Sub(sender, e)
                                         Dim files = Dropped(e)
                                         If files Is Nothing Then Return
                                         Dim usable = accept(files)
                                         If usable.Length = 0 Then Return
                                         ' Käsitleja võib avada dialoogi: lohistamise lõpp ei tohi seda oodata (Explorer jääks kinni).
                                         Dim owner = If(root.IsHandleCreated, root, control)
                                         owner.BeginInvoke(Sub() handler(usable))
                                     End Sub
        AddHandler control.ControlAdded, Sub(sender, e) Attach(e.Control, root, accept, handler)
        For Each child As Control In control.Controls
            Attach(child, root, accept, handler)
        Next
    End Sub

    Private Function Dropped(e As DragEventArgs) As String()
        If e.Data Is Nothing OrElse Not e.Data.GetDataPresent(DataFormats.FileDrop) Then Return Nothing
        Return TryCast(e.Data.GetData(DataFormats.FileDrop), String())
    End Function
End Module
