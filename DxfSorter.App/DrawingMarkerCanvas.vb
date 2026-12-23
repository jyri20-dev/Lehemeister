Imports System.Collections.Generic
Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Drawing.Text
Imports System.Linq
Imports System.Windows.Forms

''' <summary>
''' 1.17.0 (kasutaja 23.12.2026: "kui ma esitan mingit joonist, millel probleem, siis võiks olla marker, et saan pildile ringi või
''' näidata, kus probleem, ja kirjutada sinna juurde"): joonise või pildi peale ring, nool või tekst koos märkusega.
''' Märked hoitakse pildi koordinaatides, nii et salvestatud pilt on sama, mida ekraanil näha, ka sisse suumitult.
''' </summary>
Friend NotInheritable Class DrawingMarkerCanvas
    Inherits Panel

    Friend Enum MarkerTool
        Ring
        Arrow
        Note
    End Enum

    Private NotInheritable Class Mark
        Public Kind As MarkerTool
        Public First As PointF
        Public Second As PointF
        Public Text As String = ""
    End Class

    Private Const SmallestSide As Integer = 900
    Private Const LargestSide As Integer = 2400
    Private Shared ReadOnly Red As Color = Color.FromArgb(214, 40, 40)

    Private picture As Bitmap
    Private ReadOnly marks As New List(Of Mark)
    Private ReadOnly editor As New NoteBox With {.Visible = False, .AccessibleName = "Märkus märgitud koha juurde"}
    Private editing As Mark
    Private dragging As Mark
    Private zoom As Single = 1
    Private position As PointF
    Private moving As Boolean
    Private lastMouse As Point
    Private noteFont As Font
    Public Property CanMark As Boolean
    Public Property Tool As MarkerTool = MarkerTool.Ring
    Public Event MarkChanged As EventHandler

    Public Sub New()
        DoubleBuffered = True
        SetStyle(ControlStyles.ResizeRedraw Or ControlStyles.Selectable, True)
        TabStop = True
        Controls.Add(editor)
        editor.PlaceholderText = DxfSorter.UiText.Translate("Mis siin probleem on? (Enter)")
        AddHandler editor.Accepted, Sub() CommitNote(editor.Text)
        AddHandler editor.Cancelled, Sub() CommitNote(Nothing)
        AddHandler editor.LostFocus, Sub() CommitNote(editor.Text)
    End Sub

    Public ReadOnly Property HasMarks As Boolean
        Get
            Return marks.Count > 0
        End Get
    End Property

    ''' <summary>Kirjutatud märkused märkimise järjekorras.</summary>
    Public ReadOnly Property Notes As List(Of String)
        Get
            Return marks.Where(Function(m) m.Text <> "").Select(Function(m) m.Text).ToList()
        End Get
    End Property

    ''' <summary>Uus pilt (lõuend võtab selle omandisse). Väike pilt suurendatakse, et märkus oleks loetav.</summary>
    Public Sub ReplaceImage(value As Bitmap)
        HideEditor()
        picture?.Dispose()
        Dim side = Math.Max(value.Width, value.Height)
        If side < SmallestSide Then
            picture = Resized(value, SmallestSide / CSng(side))
            value.Dispose()
        Else
            picture = value
        End If
        marks.Clear()
        dragging = Nothing
        Fit()
        RaiseEvent MarkChanged(Me, EventArgs.Empty)
    End Sub

    Private Shared Function Resized(source As Bitmap, factor As Single) As Bitmap
        Dim result As New Bitmap(Math.Max(1, CInt(source.Width * factor)), Math.Max(1, CInt(source.Height * factor)))
        Using g = Graphics.FromImage(result)
            g.InterpolationMode = InterpolationMode.HighQualityBicubic
            g.DrawImage(source, 0, 0, result.Width, result.Height)
        End Using
        Return result
    End Function

    Public Sub Fit()
        If picture Is Nothing Then Return
        CommitNote(editor.Text)
        zoom = CSng(Math.Min(Math.Max(1, Width - 32) / CDbl(picture.Width), Math.Max(1, Height - 32) / CDbl(picture.Height)))
        position = New PointF((Width - picture.Width * zoom) / 2, (Height - picture.Height * zoom) / 2)
        Invalidate()
    End Sub

    Public Sub Undo()
        If marks.Count = 0 Then Return
        HideEditor()
        marks.RemoveAt(marks.Count - 1)
        Invalidate()
        RaiseEvent MarkChanged(Me, EventArgs.Empty)
    End Sub

    ''' <summary>Joone ja kirja suurus pildi pikslites.</summary>
    Private ReadOnly Property Unit As Single
        Get
            Return If(picture Is Nothing, 1.0F, Math.Max(1.0F, Math.Max(picture.Width, picture.Height) / CSng(SmallestSide)))
        End Get
    End Property

    Private Function LabelFont() As Font
        Dim size = 18 * Unit
        If noteFont Is Nothing OrElse Math.Abs(noteFont.Size - size) > 0.1F Then
            noteFont?.Dispose()
            noteFont = New Font(Font.FontFamily, size, FontStyle.Bold, GraphicsUnit.Pixel)
        End If
        Return noteFont
    End Function

    ' ---- hiir ----

    Private Function World(point As Point) As PointF
        Return New PointF((point.X - position.X) / zoom, (point.Y - position.Y) / zoom)
    End Function

    Protected Overrides Sub OnMouseWheel(e As MouseEventArgs)
        If picture Is Nothing Then Return
        CommitNote(editor.Text)
        Dim point = World(e.Location)
        zoom = Math.Clamp(zoom * If(e.Delta > 0, 1.2F, 1 / 1.2F), 0.02F, 16.0F)
        position = New PointF(e.X - point.X * zoom, e.Y - point.Y * zoom)
        Invalidate()
    End Sub

    Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
        If picture Is Nothing Then Return
        CommitNote(editor.Text)
        Focus()
        If e.Button = MouseButtons.Right OrElse e.Button = MouseButtons.Middle Then
            moving = True
            lastMouse = e.Location
        ElseIf e.Button = MouseButtons.Left AndAlso CanMark Then
            Dim point = Inside(World(e.Location))
            dragging = New Mark With {.Kind = Tool, .First = point, .Second = point}
        End If
        Capture = moving OrElse dragging IsNot Nothing
    End Sub

    Private Function Inside(point As PointF) As PointF
        Return New PointF(Math.Clamp(point.X, 0, picture.Width), Math.Clamp(point.Y, 0, picture.Height))
    End Function

    Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
        If moving Then
            position = New PointF(position.X + e.X - lastMouse.X, position.Y + e.Y - lastMouse.Y)
            lastMouse = e.Location
        ElseIf dragging IsNot Nothing Then
            dragging.Second = Inside(World(e.Location))
        Else
            Return
        End If
        Invalidate()
    End Sub

    Protected Overrides Sub OnMouseUp(e As MouseEventArgs)
        Dim added = dragging
        dragging = Nothing
        moving = False
        Capture = False
        If added IsNot Nothing Then
            Dim width = Math.Abs(added.Second.X - added.First.X) * zoom
            Dim height = Math.Abs(added.Second.Y - added.First.Y) * zoom
            Dim keep = added.Kind = MarkerTool.Note OrElse
                If(added.Kind = MarkerTool.Ring, width >= 6 AndAlso height >= 6, width * width + height * height >= 144)
            If keep Then
                marks.Add(added)
                OpenEditor(added)
            End If
        End If
        Invalidate()
        RaiseEvent MarkChanged(Me, EventArgs.Empty)
    End Sub

    ' ---- märkuse kirjutamine ----

    Private Sub OpenEditor(mark As Mark)
        editing = mark
        editor.Text = mark.Text
        Dim anchor = If(mark.Kind = MarkerTool.Ring,
                        New PointF(Math.Min(mark.First.X, mark.Second.X), Math.Max(mark.First.Y, mark.Second.Y)), mark.First)
        editor.Width = Math.Min(LogicalToDeviceUnits(320), Math.Max(60, ClientSize.Width - 8))
        Dim x = CInt(position.X + anchor.X * zoom)
        Dim y = CInt(position.Y + anchor.Y * zoom) + LogicalToDeviceUnits(8)
        editor.Location = New Point(Math.Clamp(x, 4, Math.Max(4, ClientSize.Width - editor.Width - 4)),
                                    Math.Clamp(y, 4, Math.Max(4, ClientSize.Height - editor.Height - 4)))
        editor.Visible = True
        editor.BringToFront()
        editor.Focus()
    End Sub

    ''' <summary>Lõpetab märkuse kirjutamise; Nothing = loobuti (tühi tekstimärge eemaldatakse).</summary>
    Public Sub CommitNote(text As String)
        If editing Is Nothing Then Return
        Dim mark = editing
        editing = Nothing
        If text IsNot Nothing Then mark.Text = text.Trim()
        If mark.Kind = MarkerTool.Note AndAlso mark.Text = "" Then marks.Remove(mark)
        Dim hadFocus = editor.Focused
        editor.Visible = False
        If hadFocus Then Focus()
        Invalidate()
        RaiseEvent MarkChanged(Me, EventArgs.Empty)
    End Sub

    Private Sub HideEditor()
        editing = Nothing
        editor.Visible = False
    End Sub

    ' ---- joonistamine ----

    Private Sub PaintMarks(g As Graphics)
        Dim unit = Me.Unit
        g.SmoothingMode = SmoothingMode.AntiAlias
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit
        Dim all = If(dragging Is Nothing, marks, marks.Append(dragging).ToList())
        Dim numbered = all.Where(Function(m) m.Text <> "").Count() > 1
        Dim number = 0
        Using halo As New Pen(Color.White, 8 * unit) With {.StartCap = LineCap.Round, .EndCap = LineCap.Round, .LineJoin = LineJoin.Round},
              line As New Pen(Red, 4.5F * unit) With {.StartCap = LineCap.Round, .EndCap = LineCap.Round, .LineJoin = LineJoin.Round}
            For Each mark In all
                If mark.Kind = MarkerTool.Ring Then
                    Dim box = Bounds2(mark)
                    If box.Width < 1 OrElse box.Height < 1 Then Continue For
                    g.DrawEllipse(halo, box)
                    g.DrawEllipse(line, box)
                ElseIf mark.Kind = MarkerTool.Arrow Then
                    PaintArrow(g, halo, line, mark, unit)
                End If
            Next
            ' Märkused kõigi märkide peale, et ring ei kataks teksti.
            For Each mark In all
                If mark.Text = "" Then Continue For
                number += 1
                PaintNote(g, mark, If(numbered, number.ToString() & ". ", "") & mark.Text, unit)
            Next
        End Using
    End Sub

    Private Shared Function Bounds2(mark As Mark) As RectangleF
        Return New RectangleF(Math.Min(mark.First.X, mark.Second.X), Math.Min(mark.First.Y, mark.Second.Y),
                              Math.Abs(mark.Second.X - mark.First.X), Math.Abs(mark.Second.Y - mark.First.Y))
    End Function

    ''' <summary>Nool algab lohistuse algusest ja näitab lõpp-punkti.</summary>
    Private Shared Sub PaintArrow(g As Graphics, halo As Pen, line As Pen, mark As Mark, unit As Single)
        Dim dx = mark.Second.X - mark.First.X, dy = mark.Second.Y - mark.First.Y
        Dim length = CSng(Math.Sqrt(dx * dx + dy * dy))
        If length < 1 Then Return
        Dim ux = dx / length, uy = dy / length
        Dim head = Math.Min(length * 0.6F, 24 * unit)
        Dim base As New PointF(mark.Second.X - ux * head, mark.Second.Y - uy * head)
        Dim tip = {mark.Second, New PointF(base.X - uy * head * 0.55F, base.Y + ux * head * 0.55F),
                   New PointF(base.X + uy * head * 0.55F, base.Y - ux * head * 0.55F)}
        g.DrawLine(halo, mark.First, base)
        g.DrawPolygon(halo, tip)
        g.DrawLine(line, mark.First, base)
        Using fill As New SolidBrush(Red)
            g.FillPolygon(fill, tip)
        End Using
    End Sub

    Private Sub PaintNote(g As Graphics, mark As Mark, text As String, unit As Single)
        Dim font = LabelFont()
        Dim pad = 8 * unit, gap = 8 * unit, edge = 4 * unit
        Dim limit = CInt(Math.Max(80, Math.Min(picture.Width * 0.45F, 460 * unit)))
        Dim measured = g.MeasureString(text, font, limit)
        Dim size As New SizeF(measured.Width + 2 * pad, measured.Height + 2 * pad)
        Dim x As Single, y As Single
        If mark.Kind = MarkerTool.Ring Then
            Dim box = Bounds2(mark)
            x = box.Left
            y = box.Bottom + gap
            If y + size.Height > picture.Height - edge Then y = box.Top - size.Height - gap
        ElseIf mark.Kind = MarkerTool.Arrow Then
            ' Silt noole saba taha, mitte näidatava koha peale.
            x = If(mark.Second.X >= mark.First.X, mark.First.X - size.Width, mark.First.X)
            y = If(mark.Second.Y >= mark.First.Y, mark.First.Y - size.Height, mark.First.Y)
        Else
            x = mark.First.X
            y = mark.First.Y
        End If
        x = Math.Clamp(x, edge, Math.Max(edge, picture.Width - size.Width - edge))
        y = Math.Clamp(y, edge, Math.Max(edge, picture.Height - size.Height - edge))
        Using path As New GraphicsPath(), back As New SolidBrush(Color.FromArgb(245, 255, 250, 232)),
              border As New Pen(Red, 2.5F * unit), ink As New SolidBrush(Color.FromArgb(90, 10, 10))
            Dim round = 12 * unit
            path.AddArc(x, y, round, round, 180, 90)
            path.AddArc(x + size.Width - round, y, round, round, 270, 90)
            path.AddArc(x + size.Width - round, y + size.Height - round, round, round, 0, 90)
            path.AddArc(x, y + size.Height - round, round, round, 90, 90)
            path.CloseFigure()
            g.FillPath(back, path)
            g.DrawPath(border, path)
            g.DrawString(text, font, ink, New RectangleF(x + pad, y + pad, measured.Width + 2, measured.Height + 2))
        End Using
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics
        g.Clear(Color.FromArgb(242, 246, 250))
        If picture Is Nothing Then Return
        Dim area As New RectangleF(position.X, position.Y, picture.Width * zoom, picture.Height * zoom)
        Using white As New SolidBrush(Color.White)
            g.FillRectangle(white, area)
        End Using
        g.DrawImage(picture, area)
        Dim state = g.Save()
        g.TranslateTransform(position.X, position.Y)
        g.ScaleTransform(zoom, zoom)
        PaintMarks(g)
        g.Restore(state)
    End Sub

    ''' <summary>Kogu pilt märgetega (mitte ainult akna nähtav osa).</summary>
    Public Function Snapshot() As Bitmap
        CommitNote(editor.Text)
        If picture Is Nothing Then Return New Bitmap(1, 1)
        Dim full As New Bitmap(picture.Width, picture.Height)
        Using g = Graphics.FromImage(full)
            g.Clear(Color.White)
            g.DrawImage(picture, New Rectangle(0, 0, picture.Width, picture.Height))
            PaintMarks(g)
        End Using
        Dim side = Math.Max(full.Width, full.Height)
        If side <= LargestSide Then Return full
        Using full
            Return Resized(full, LargestSide / CSng(side))
        End Using
    End Function

    Friend Sub CheckMark()
        If picture Is Nothing Then Throw New InvalidOperationException("Joonise märgistuse eelvaade on tühi.")
        OnMouseDown(New MouseEventArgs(MouseButtons.Left, 1, Width \ 3, Height \ 3, 0))
        OnMouseMove(New MouseEventArgs(MouseButtons.Left, 0, 2 * Width \ 3, 2 * Height \ 3, 0))
        OnMouseUp(New MouseEventArgs(MouseButtons.Left, 1, 2 * Width \ 3, 2 * Height \ 3, 0))
        CommitNote("Kontrolli seda kohta")
        If Not HasMarks Then Throw New InvalidOperationException("Joonisele ei tekkinud märgistust.")
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then
            picture?.Dispose()
            noteFont?.Dispose()
        End If
        MyBase.Dispose(disposing)
    End Sub

    ''' <summary>Üherealine märkuse väli: Enter ja Esc jäävad väljale (Esc ei sulge akent).</summary>
    Private NotInheritable Class NoteBox
        Inherits TextBox

        Public Event Accepted As EventHandler
        Public Event Cancelled As EventHandler

        Public Sub New()
            BorderStyle = BorderStyle.FixedSingle
            MaxLength = 200
        End Sub

        Protected Overrides Function IsInputKey(keyData As Keys) As Boolean
            If keyData = Keys.Enter OrElse keyData = Keys.Escape Then Return True
            Return MyBase.IsInputKey(keyData)
        End Function

        Protected Overrides Sub OnKeyDown(e As KeyEventArgs)
            If e.KeyCode = Keys.Enter OrElse e.KeyCode = Keys.Escape Then
                e.Handled = True
                e.SuppressKeyPress = True
                If e.KeyCode = Keys.Enter Then RaiseEvent Accepted(Me, EventArgs.Empty) Else RaiseEvent Cancelled(Me, EventArgs.Empty)
                Return
            End If
            MyBase.OnKeyDown(e)
        End Sub
    End Class
End Class
