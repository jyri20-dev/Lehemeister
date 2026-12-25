Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Globalization
Imports System.Windows.Forms

''' <summary>
''' 1.41.0 (Jüri 25.12.2026: "vaata ka bysofy kui võtad painutus detaili millisena seal näitab"): simulatsiooni esitusriba. Iga paine on
''' üks lõik; lohistamine viib painutamise suvalisse kohta, paremal on nurk ja esitamise kiirus. Takistatud paine on punane.
''' </summary>
Friend NotInheritable Class SimScrubBar
    Inherits Control

    Private Shared ReadOnly speeds As Double() = {0.25, 0.5, 1, 2, 4}
    Private count As Integer
    Private blocked As Boolean
    Private shownAt As Double
    Private note As String = ""
    Private speedIndex As Integer = 2
    Private dragging As Boolean
    Private hotSpeed As Boolean

    ''' <summary>Kasutaja valis koha: täisosa = paine (0-põhine), murdosa = painde osa lõppnurgast.</summary>
    Public Event Scrubbed(position As Double)

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
        SetStyle(ControlStyles.Selectable, False)
        TabStop = False
        Height = 30
        Width = 400
        Margin = New Padding(3, 2, 3, 2)
        AccessibleName = "Simulatsiooni esitusriba"
        AccessibleRole = System.Windows.Forms.AccessibleRole.Slider
    End Sub

    Public ReadOnly Property Speed As Double
        Get
            Return speeds(speedIndex)
        End Get
    End Property

    Public ReadOnly Property Position As Double
        Get
            Return shownAt
        End Get
    End Property

    Public ReadOnly Property SegmentCount As Integer
        Get
            Return count
        End Get
    End Property

    Public Sub ShowPosition(segments As Integer, lastBlocked As Boolean, at As Double, caption As String)
        Dim wanted = Math.Clamp(at, 0, Math.Max(0, segments))
        If segments = count AndAlso lastBlocked = blocked AndAlso Math.Abs(wanted - shownAt) < 0.0005 AndAlso caption = note Then Return
        count = segments
        blocked = lastBlocked
        shownAt = wanted
        note = caption
        Invalidate()
    End Sub

    Public Sub FitWidth(available As Integer)
        Dim wanted = Math.Max(160, available - Margin.Horizontal)
        If wanted <> Width Then Width = wanted
        Dim tall = Math.Max(26, Font.Height + 12)
        If tall <> Height Then Height = tall
    End Sub

    Private Function SpeedText() As String
        Return Speed.ToString("0.##", CultureInfo.CurrentCulture) & "×"
    End Function

    Private Function SpeedBox() As Rectangle
        Dim size = TextRenderer.MeasureText("0,25×", Font).Width + 12
        Return New Rectangle(Width - size - 1, 2, size, Height - 5)
    End Function

    Private Function Track() As Rectangle
        Dim text = TextRenderer.MeasureText("P99 · 180° / 180°", Font).Width + 8
        Dim left = 10, right = SpeedBox().Left - text - 10
        Return New Rectangle(left, Height \ 2 - 3, Math.Max(20, right - left), 6)
    End Function

    Private Sub Pick(x As Integer)
        If count = 0 Then Return
        Dim area = Track()
        Dim value = Math.Clamp((x - area.Left) / CDbl(area.Width), 0, 1) * count
        ' Lõigu lõpu lähedal haakub lõppnurka (täisarv = eelmine paine valmis).
        Dim whole = Math.Round(value)
        If whole > 0 AndAlso Math.Abs(value - whole) * area.Width / count < 4 Then value = whole
        RaiseEvent Scrubbed(value)
    End Sub

    Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
        MyBase.OnMouseDown(e)
        If SpeedBox().Contains(e.Location) Then
            If e.Button = MouseButtons.Left Then speedIndex = (speedIndex + 1) Mod speeds.Length
            If e.Button = MouseButtons.Right Then speedIndex = (speedIndex + speeds.Length - 1) Mod speeds.Length
            Invalidate()
            Return
        End If
        If e.Button <> MouseButtons.Left OrElse e.X > Track().Right + 8 Then Return
        dragging = True
        Pick(e.X)
    End Sub

    Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
        MyBase.OnMouseMove(e)
        If dragging Then Pick(e.X)
        Dim over = SpeedBox().Contains(e.Location)
        If over <> hotSpeed Then
            hotSpeed = over
            Invalidate()
        End If
        Cursor = If(over OrElse e.X <= Track().Right + 8, Cursors.Hand, Cursors.Default)
    End Sub

    Protected Overrides Sub OnMouseUp(e As MouseEventArgs)
        MyBase.OnMouseUp(e)
        dragging = False
    End Sub

    Protected Overrides Sub OnMouseLeave(e As EventArgs)
        MyBase.OnMouseLeave(e)
        If hotSpeed Then
            hotSpeed = False
            Invalidate()
        End If
    End Sub

    Private Shared Function Blend(front As Color, back As Color, share As Double) As Color
        Dim mix = Function(a As Byte, b As Byte) CInt(Math.Round(a * share + b * (1 - share)))
        Return Color.FromArgb(mix(front.R, back.R), mix(front.G, back.G), mix(front.B, back.B))
    End Function

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics
        g.Clear(BackColor)
        g.SmoothingMode = SmoothingMode.AntiAlias
        Dim area = Track(), accent = Color.FromArgb(0, 140, 160), alarm = Color.FromArgb(214, 60, 48)
        If count > 0 Then
            Dim stepWidth = area.Width / CDbl(count)
            For index = 0 To count - 1
                Dim left = CSng(area.Left + index * stepWidth) + 1, right = CSng(area.Left + (index + 1) * stepWidth) - 1
                If right - left < 1 Then right = left + 1
                Dim red = blocked AndAlso index = count - 1
                Using rest As New SolidBrush(Blend(If(red, alarm, ForeColor), BackColor, If(red, 0.4, 0.22)))
                    g.FillRectangle(rest, left, area.Top, right - left, area.Height)
                End Using
                Dim part = Math.Clamp(shownAt - index, 0, 1)
                If part > 0 Then
                    Using done As New SolidBrush(If(red, alarm, accent))
                        g.FillRectangle(done, left, area.Top, CSng((right - left) * part), area.Height)
                    End Using
                End If
            Next
            Dim x = CSng(area.Left + shownAt * stepWidth), y = area.Top + area.Height / 2.0F
            Using knob As New SolidBrush(Color.White), ring As New Pen(If(blocked AndAlso shownAt > count - 1, alarm, accent), 3.0F)
                g.FillEllipse(knob, x - 7, y - 7, 14, 14)
                g.DrawEllipse(ring, x - 7, y - 7, 14, 14)
            End Using
        End If
        Dim box = SpeedBox()
        TextRenderer.DrawText(g, note, Font, New Rectangle(area.Right + 12, 0, box.Left - area.Right - 14, Height), ForeColor,
                              TextFormatFlags.VerticalCenter Or TextFormatFlags.SingleLine Or TextFormatFlags.NoPrefix Or TextFormatFlags.EndEllipsis)
        Using fill As New SolidBrush(Blend(ForeColor, BackColor, If(hotSpeed, 0.24, 0.12)))
            g.FillRectangle(fill, box)
        End Using
        TextRenderer.DrawText(g, SpeedText(), Font, box, ForeColor, TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter Or TextFormatFlags.SingleLine)
    End Sub
End Class
