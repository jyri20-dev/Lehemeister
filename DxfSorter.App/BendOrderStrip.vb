Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Globalization
Imports System.Windows.Forms
Imports DxfSorter.Bending

' Painde järjekorra riba simulatsiooni kohal (1.13.31, kasutaja soov 20.12.2026): üks nupp sammu kohta ("1  P3 ↑90°"), noolega järgmise
' juurde; enne sammu vajalik liigutus ("↻ pööra ümber", "↔ vaheta otsad") on kollase märkena nupu ees. Käesolev samm on esile tõstetud,
' takistatud paine punane. Klõps sammul viib simulatsiooni sellele sammule. Tekstid tulevad DxfSorter.Core/Bending/BendSequence-ist.
' Värvid tuletatakse tausta ja teksti värvist (hele ja tume vaade), nagu DropZone.
Friend NotInheritable Class BendOrderStrip
    Inherits Control

    Private Const RowHeight As Integer = 28
    ''' <summary>Riba vaikepealkiri: järjekord, mille kokkupõrked on simulatsioonis kontrollitud.</summary>
    Public Const DefaultHeading As String = "Painde järjekord:"
    Private headingText As String = DefaultHeading

    Private shownItems As New List(Of BendSequenceItem)
    Private signature As String = ""
    Private currentStep As Integer = -1
    Private hotStep As Integer = -1
    Private laidOutWidth As Integer = -1
    Private ReadOnly chipBounds As New List(Of Rectangle)
    Private ReadOnly tagBounds As New List(Of Rectangle)
    Private ReadOnly arrowBounds As New List(Of Rectangle)
    Private titleBounds As Rectangle
    Private ReadOnly hints As New ToolTip With {.InitialDelay = 400, .AutoPopDelay = 9000}

    ''' <summary>Kasutaja klõpsas sammul (0-põhine).</summary>
    Public Event StepChosen(stepIndex As Integer)

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
        SetStyle(ControlStyles.Selectable, False)
        TabStop = False
        Height = RowHeight + 4
        Width = 400
        Margin = New Padding(3, 4, 3, 2)
        AccessibleName = "Painde järjekord"
        AccessibleRole = System.Windows.Forms.AccessibleRole.StaticText
    End Sub

    Public ReadOnly Property StepCount As Integer
        Get
            Return shownItems.Count
        End Get
    End Property

    ''' <summary>Riba pealkiri (1.13.32). Pinnalaotuse joonise 3D-järjekorral "Joonise järjekord (kontrollimata):", sest seal
    ''' kokkupõrkeid ei kontrollita. Tühi väärtus = vaikepealkiri. Pealkirja muutumisel arvutatakse paigutus uuesti.</summary>
    Public Property Heading As String
        Get
            Return headingText
        End Get
        Set(value As String)
            Dim wanted = If(String.IsNullOrWhiteSpace(value), DefaultHeading, value.Trim())
            If String.Equals(wanted, headingText, StringComparison.Ordinal) Then Return
            headingText = wanted
            AccessibleName = wanted.TrimEnd(":"c)
            Arrange()
        End Set
    End Property

    ''' <summary>Uus järjekord ja käesolev samm (−1 = ükski). Sama sisu korral joonistatakse ainult esiletõst ümber.
    ''' 1.13.32: sisu võrreldakse koos kohtspikri tekstidega (BendSequence.SequenceSignature), sest tagapiire ja takistuse põhjus
    ''' ei ole järjekorra real ja kohtspikker jäi muidu vana info peale.</summary>
    Public Sub SetSequence(items As List(Of BendSequenceItem), current As Integer)
        Dim incoming = If(items, New List(Of BendSequenceItem))
        Dim incomingSignature = BendSequence.SequenceSignature(incoming)
        If Not String.Equals(incomingSignature, signature, StringComparison.Ordinal) Then
            shownItems = incoming
            signature = incomingSignature
            AccessibleDescription = BendSequence.SequenceLine(incoming)
            hotStep = -1
            hints.SetTipText(Me, "")
            Arrange()
        End If
        If current <> currentStep Then
            currentStep = current
            Invalidate()
        End If
    End Sub

    ''' <summary>Riba laius = vaatenuppude rea laius; sammud murduvad vajadusel mitmele reale.</summary>
    Public Sub FitWidth(available As Integer)
        Dim wanted = Math.Max(160, available - Margin.Horizontal)
        If wanted <> Width Then Width = wanted
    End Sub

    Protected Overrides Sub OnSizeChanged(e As EventArgs)
        MyBase.OnSizeChanged(e)
        If Width <> laidOutWidth Then Arrange()
    End Sub

    Protected Overrides Sub OnFontChanged(e As EventArgs)
        MyBase.OnFontChanged(e)
        Arrange()
    End Sub

    Private Function Measure(value As String) As Integer
        Return TextRenderer.MeasureText(value, Font, New Size(Integer.MaxValue, RowHeight), TextFormatFlags.NoPadding Or TextFormatFlags.SingleLine).Width
    End Function

    Private Shared Function ChipText(item As BendSequenceItem) As String
        Return item.StepNumber.ToString(CultureInfo.InvariantCulture) & "   " & item.Caption & If(item.Blocked, "  ✖", "")
    End Function

    Private Shared Function TagText(item As BendSequenceItem) As String
        If item.Handling.Length = 0 Then Return ""
        Return If(item.FlipBefore, "↻ ", "") & If(item.TurnBefore AndAlso Not item.FlipBefore, "↔ ", "") & item.Handling
    End Function

    ' Paigutus: pealkiri, siis iga sammu kohta [nool] [liigutuse märge] [nupp]; rea lõpus murtakse.
    Private Sub Arrange()
        laidOutWidth = Width
        chipBounds.Clear()
        tagBounds.Clear()
        arrowBounds.Clear()
        Dim x = 2, row = 0
        Dim limit = Math.Max(120, Width - 2)
        ' 1.24.0: pealkiri tõlgitakse joonistamisel (nt "Mudeli järjekord (kontrollimata):").
        titleBounds = New Rectangle(x, 2, Measure(DxfSorter.UiText.Translate(headingText)) + 8, RowHeight)
        x = titleBounds.Right
        For index = 0 To shownItems.Count - 1
            Dim item = shownItems(index)
            Dim arrowWidth = If(index = 0, 0, Measure("→") + 10)
            Dim handling = TagText(item)
            Dim tagWidth = If(handling.Length = 0, 0, Measure(handling) + 10)
            Dim chipWidth = Measure(ChipText(item)) + 20
            If x + arrowWidth + tagWidth + chipWidth > limit AndAlso x > titleBounds.Right Then
                row += 1
                x = titleBounds.Right
            End If
            Dim top = 2 + row * RowHeight
            arrowBounds.Add(New Rectangle(x, top, arrowWidth, RowHeight))
            x += arrowWidth
            tagBounds.Add(New Rectangle(x, top, tagWidth, RowHeight))
            x += tagWidth
            chipBounds.Add(New Rectangle(x, top + 2, chipWidth, RowHeight - 4))
            x += chipWidth
        Next
        Dim wantedHeight = (row + 1) * RowHeight + 4
        If Height <> wantedHeight Then Height = wantedHeight
        Invalidate()
    End Sub

    Private Shared Function Blend(front As Color, back As Color, share As Double) As Color
        Dim mix = Function(a As Byte, b As Byte) CInt(Math.Round(a * share + b * (1 - share)))
        Return Color.FromArgb(mix(front.R, back.R), mix(front.G, back.G), mix(front.B, back.B))
    End Function

    Private Shared Function Rounded(bounds As Rectangle, radius As Integer) As GraphicsPath
        Dim path As New GraphicsPath
        Dim d = radius * 2
        path.AddArc(bounds.Left, bounds.Top, d, d, 180, 90)
        path.AddArc(bounds.Right - d - 1, bounds.Top, d, d, 270, 90)
        path.AddArc(bounds.Right - d - 1, bounds.Bottom - d - 1, d, d, 0, 90)
        path.AddArc(bounds.Left, bounds.Bottom - d - 1, d, d, 90, 90)
        path.CloseFigure()
        Return path
    End Function

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        MyBase.OnPaint(e)
        Dim g = e.Graphics
        g.Clear(BackColor)
        If shownItems.Count = 0 Then Return
        g.SmoothingMode = SmoothingMode.AntiAlias
        Dim darkTheme = BackColor.GetBrightness() < 0.5F
        Dim accent = If(darkTheme, Color.FromArgb(0, 142, 170), Color.FromArgb(0, 98, 120))
        Dim danger = If(darkTheme, Color.FromArgb(255, 128, 116), Color.FromArgb(178, 40, 30))
        Dim caution = If(darkTheme, Color.FromArgb(240, 186, 92), Color.FromArgb(150, 92, 8))
        Dim soft = Blend(ForeColor, BackColor, 0.55)
        Dim outline = Blend(ForeColor, BackColor, 0.28)
        Dim fill = Blend(ForeColor, BackColor, 0.06)
        Dim flags = TextFormatFlags.VerticalCenter Or TextFormatFlags.SingleLine Or TextFormatFlags.NoPadding
        TextRenderer.DrawText(g, DxfSorter.UiText.Translate(headingText), Font, titleBounds, soft, flags Or TextFormatFlags.Left)
        For index = 0 To shownItems.Count - 1
            Dim item = shownItems(index)
            If arrowBounds(index).Width > 0 Then
                TextRenderer.DrawText(g, "→", Font, arrowBounds(index), soft, flags Or TextFormatFlags.HorizontalCenter)
            End If
            If tagBounds(index).Width > 0 Then
                TextRenderer.DrawText(g, TagText(item), Font, tagBounds(index), caution, flags Or TextFormatFlags.HorizontalCenter)
            End If
            Dim bounds = chipBounds(index)
            Dim active = index = currentStep
            Dim ink = If(active, Color.White, If(item.Blocked, danger, ForeColor))
            Dim back = If(active, If(item.Blocked, If(darkTheme, Color.FromArgb(150, 44, 36), Color.FromArgb(178, 40, 30)), accent), fill)
            Dim edge = If(active, back, If(item.Blocked, danger, If(index = hotStep, accent, outline)))
            Using path = Rounded(bounds, 6), brush As New SolidBrush(back), pen As New Pen(edge, If(index = hotStep AndAlso Not active, 2.0F, 1.0F))
                g.FillPath(brush, path)
                g.DrawPath(pen, path)
            End Using
            TextRenderer.DrawText(g, ChipText(item), Font, bounds, ink, flags Or TextFormatFlags.HorizontalCenter)
        Next
    End Sub

    Private Function StepAt(location As Point) As Integer
        For index = 0 To chipBounds.Count - 1
            If chipBounds(index).Contains(location) Then Return index
        Next
        Return -1
    End Function

    Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
        MyBase.OnMouseMove(e)
        Dim over = StepAt(e.Location)
        If over = hotStep Then Return
        hotStep = over
        Cursor = If(over >= 0, Cursors.Hand, Cursors.Default)
        hints.SetTipText(Me, If(over >= 0 AndAlso over < shownItems.Count, shownItems(over).Summary & " Klõps näitab seda sammu.", ""))
        Invalidate()
    End Sub

    Protected Overrides Sub OnMouseLeave(e As EventArgs)
        MyBase.OnMouseLeave(e)
        If hotStep < 0 Then Return
        hotStep = -1
        Cursor = Cursors.Default
        Invalidate()
    End Sub

    Protected Overrides Sub OnMouseClick(e As MouseEventArgs)
        MyBase.OnMouseClick(e)
        If e.Button <> MouseButtons.Left Then Return
        Dim chosen = StepAt(e.Location)
        If chosen >= 0 Then RaiseEvent StepChosen(chosen)
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then hints.Dispose()
        MyBase.Dispose(disposing)
    End Sub
End Class
