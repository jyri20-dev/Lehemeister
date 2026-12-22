Imports System.Drawing
Imports System.Globalization
Imports System.IO
Imports System.Windows.Forms

' 1.13.62 (kasutaja 21.12.2026: "seda akent võiks saada suuremaks ja väiksemaks teha, lohistada vasakule-paremale; kui lohistan
' paremale, peavad tekstid ja asjad ilusti peale mahtuma"). Vasak veerg (Detail, Painded, Pink ja tööriistad) ja vaated on
' SplitContaineris. Laiust muudab veergude vahelt lohistamine (topeltklõps = algne laius); laius jääb meelde (painde-vasak.txt).
' Sisu venib kaasa: kaartide laius, painete tabel, valikukastid ja väljad, mitmerealised tekstid ja lohistamisala rida muutuvad
' sama palju kui veerg (algsed mõõdud võetakse vaikimisi laiusel ja laiust lisatakse või lahutatakse). Kitsamaks kui ~300 px ei saa.
Partial Friend Class BendCheckForm
    Private ReadOnly mainSplit As New SplitContainer With {.Dock = DockStyle.Fill, .FixedPanel = FixedPanel.Panel1, .SplitterWidth = 9,
        .Orientation = Orientation.Vertical, .Margin = Padding.Empty, .TabStop = False}
    Private leftColumn As Control
    ' Veeru laiuse muutus vaikimisi laiusest (pikslites); lohistamisala rida (arrangeInputRow) arvestab seda.
    Private leftDelta As Integer
    ' Kaardi sisu laius (pikslites) lohistamisala rea jaoks; 0 = algne (406).
    Private leftContent As Integer
    Private arrangeInputRow As Action
    Private leftDefault As Integer
    Private leftCaptured As Boolean
    Private ReadOnly leftWidths As New Dictionary(Of Control, Integer)
    Private ReadOnly leftMaxWidths As New Dictionary(Of Control, Integer)
    Private ReadOnly leftCardWidths As New Dictionary(Of Control, Integer)

    Private ReadOnly Property LeftWidthFile As String
        Get
            Return Path.Combine(Path.GetDirectoryName(settingsFile), "painde-vasak.txt")
        End Get
    End Property

    Private Sub SetUpLeftColumn()
        AddHandler mainSplit.Paint, AddressOf PaintSplitGrip
        AddHandler mainSplit.HandleCreated, Sub() BeginInvoke(Sub() InitLeftColumn())
        AddHandler mainSplit.SplitterMoved, Sub()
                                                 FitLeftColumn()
                                                 SaveLeftWidth()
                                                 ' Vaadete ala laius muutus: kõrvuti või üks vaade korraga.
                                                 UpdateViewArea()
                                             End Sub
        AddHandler mainSplit.DoubleClick, Sub()
                                               If leftDefault > 0 Then mainSplit.SplitterDistance = leftDefault
                                           End Sub
    End Sub

    Private Sub InitLeftColumn()
        If IsDisposed OrElse leftColumn Is Nothing Then Return
        Try
            mainSplit.Panel1MinSize = LogicalToDeviceUnits(330)
            mainSplit.Panel2MinSize = LogicalToDeviceUnits(420)
            ' Vaikimisi laius = endine vasaku veeru laius (462); sisu algsed mõõdud võetakse selle juures.
            leftDefault = Math.Min(LogicalToDeviceUnits(462), Math.Max(mainSplit.Panel1MinSize, mainSplit.Width - mainSplit.Panel2MinSize - mainSplit.SplitterWidth))
            mainSplit.SplitterDistance = leftDefault
            leftColumn.PerformLayout()
            CaptureLeftColumn()
            Dim saved = LoadLeftWidth()
            If saved > 0 Then
                Dim wanted = LogicalToDeviceUnits(saved)
                Dim limit = mainSplit.Width - mainSplit.Panel2MinSize - mainSplit.SplitterWidth
                If limit > mainSplit.Panel1MinSize Then mainSplit.SplitterDistance = Math.Max(mainSplit.Panel1MinSize, Math.Min(wanted, limit))
            End If
            FitLeftColumn()
            StartZoom()
        Catch ex As Exception When TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is ArgumentException
            Diagnostics.EventInfo("Painutus", "Vasaku veeru laiust ei saanud seada: " & ex.Message)
        End Try
    End Sub

    ' 1.13.92: pärast suuruse muutmist vasaku veeru laius ja piirid samas suhtes (salvestatud laius on 100% kohta).
    Private refittingLeft As Boolean

    Private Sub RefitLeftColumn()
        If Not leftCaptured OrElse mainSplit.Width <= 0 Then Return
        refittingLeft = True
        Try
            mainSplit.Panel1MinSize = 25
            mainSplit.Panel2MinSize = 25
            Dim minimum = Zoomed(LogicalToDeviceUnits(330))
            Dim otherMinimum = LogicalToDeviceUnits(420)
            Dim limit = mainSplit.Width - otherMinimum - mainSplit.SplitterWidth
            If limit <= minimum Then Return
            leftDefault = Math.Min(Zoomed(LogicalToDeviceUnits(462)), limit)
            Dim saved = LoadLeftWidth()
            Dim wanted = If(saved > 0, Zoomed(LogicalToDeviceUnits(saved)), leftDefault)
            mainSplit.SplitterDistance = Math.Max(minimum, Math.Min(wanted, limit))
            mainSplit.Panel1MinSize = minimum
            mainSplit.Panel2MinSize = otherMinimum
            FitLeftColumn()
        Catch ex As Exception When TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is ArgumentException
            Diagnostics.EventInfo("Painutus", "Vasaku veeru laiust ei saanud seada: " & ex.Message)
        Finally
            refittingLeft = False
        End Try
    End Sub

    ' Rida = Row(): silt (fikseeritud laius) + sisend. Kitsas veerus läheb sisend sildi alla ja on kogu laiuses (1.13.63).
    Private ReadOnly leftRows As New List(Of (Row As FlowLayoutPanel, Caption As Label, Input As Control, CaptionWidth As Integer))

    ' Algsed mõõdud vaikimisi laiusel: kaardid, read, laiad sisendid ja tabelid, mitmerealiste tekstide ja paneelide piirlaius.
    Private Sub CaptureLeftColumn()
        If leftCaptured Then Return
        leftCaptured = True
        For Each column In leftColumn.Controls.OfType(Of Control)()
            If Not Equals(column.Tag, "card") Then Continue For
            leftCardWidths(column) = column.MinimumSize.Width
            For Each child In Descendants(column)
                Dim row = TryCast(child, FlowLayoutPanel)
                If row IsNot Nothing AndAlso row.Controls.Count = 2 AndAlso TypeOf row.Controls(0) Is Label AndAlso
                    row.Controls(0).MinimumSize.Width > 0 AndAlso row.Controls(0).MaximumSize.Width = row.Controls(0).MinimumSize.Width Then
                    leftRows.Add((row, DirectCast(row.Controls(0), Label), row.Controls(1), row.Controls(0).MinimumSize.Width))
                    Continue For
                End If
                If leftRows.Any(Function(r) r.Input Is child) Then Continue For
                If (TypeOf child Is ComboBox OrElse TypeOf child Is NumericUpDown OrElse (TypeOf child Is TextBox AndAlso Not DirectCast(child, TextBox).Multiline) OrElse
                    TypeOf child Is DataGridView) AndAlso child.Width >= LogicalToDeviceUnits(200) AndAlso Not TypeOf child.Parent Is TableLayoutPanel Then
                    leftWidths(child) = child.Width
                ElseIf (TypeOf child Is Label OrElse TypeOf child Is FlowLayoutPanel) AndAlso child.MaximumSize.Width >= LogicalToDeviceUnits(200) Then
                    leftMaxWidths(child) = child.MaximumSize.Width
                End If
            Next
        Next
        ' Painete tabeli veerud ei lähe kitsas veerus loetamatuks ("N.", "Suu…"): väikseim laius päise järgi.
        For Each gridColumn As DataGridViewColumn In flangeGrid.Columns
            Dim header = TextRenderer.MeasureText(gridColumn.HeaderText, flangeGrid.ColumnHeadersDefaultCellStyle.Font).Width + LogicalToDeviceUnits(14)
            gridColumn.MinimumWidth = Math.Max(gridColumn.MinimumWidth, Math.Min(header, LogicalToDeviceUnits(80)))
        Next
    End Sub

    Private Shared Iterator Function Descendants(root As Control) As IEnumerable(Of Control)
        For Each child As Control In root.Controls
            Yield child
            For Each inner In Descendants(child)
                Yield inner
            Next
        Next
    End Function

    ''' <summary>
    ''' Veeru sisu laiuse järgi (1.13.63, kasutaja: "ujub laiali, võiks ilusamalt paigutuda"): kaardid täpselt veeru laiused (kerimisriba
    ''' ruum jäetakse alati), sisendid, tabelid ja tekstid sama laiad kui kaardi sisu; kui sildi kõrvale jääks sisendile alla 170 px,
    ''' läheb sisend sildi alla kogu laiuses.
    ''' </summary>
    Private Sub FitLeftColumn()
        If Not leftCaptured OrElse leftDefault <= 0 Then Return
        Dim cardOuter = mainSplit.Panel1.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - LogicalToDeviceUnits(4)
        If cardOuter <= 0 Then Return
        leftDelta = mainSplit.SplitterDistance - leftDefault
        leftColumn.SuspendLayout()
        Try
            Dim content = cardOuter
            For Each pair In leftCardWidths
                Dim column = pair.Key
                column.MinimumSize = New Size(cardOuter, 0)
                column.MaximumSize = New Size(cardOuter, 0)
                content = cardOuter - column.Padding.Horizontal - LogicalToDeviceUnits(2)
            Next
            leftContent = content
            Dim inputMin = LogicalToDeviceUnits(170)
            For Each item In leftRows
                Dim captionWidth = Zoomed(item.CaptionWidth)
                Dim captionRoom = captionWidth + item.Caption.Margin.Horizontal
                Dim besideWidth = content - captionRoom - item.Input.Margin.Horizontal - item.Row.Padding.Horizontal
                Dim stacked = besideWidth < inputMin
                item.Row.WrapContents = stacked
                ' Piirlaius, et AutoSize-rida murduks (muidu kasvaks rida laiemaks).
                item.Row.MaximumSize = If(stacked, New Size(content, 0), Size.Empty)
                If stacked Then
                    ' Silt üle kogu rea: sisend murdub järgmisele reale.
                    item.Caption.MinimumSize = New Size(content - item.Caption.Margin.Horizontal, 0)
                    item.Caption.MaximumSize = New Size(content - item.Caption.Margin.Horizontal, 0)
                    If IsWideInput(item.Input) Then item.Input.Width = content - item.Input.Margin.Horizontal
                Else
                    item.Caption.MinimumSize = New Size(captionWidth, 0)
                    item.Caption.MaximumSize = New Size(captionWidth, 0)
                    If IsWideInput(item.Input) Then item.Input.Width = besideWidth
                End If
            Next
            For Each pair In leftWidths
                pair.Key.Width = Math.Min(content - pair.Key.Margin.Horizontal, Math.Max(CInt(pair.Value * 0.6), pair.Value + leftDelta))
            Next
            flangeGrid.Width = content - flangeGrid.Margin.Horizontal
            For Each pair In leftMaxWidths
                pair.Key.MaximumSize = New Size(content - pair.Key.Margin.Horizontal, pair.Key.MaximumSize.Height)
            Next
            arrangeInputRow?.Invoke()
        Finally
            leftColumn.ResumeLayout(True)
        End Try
    End Sub

    ''' <summary>Laiaks venitatav sisend (valikukast, tekstiväli, numbriväli); kitsad (nt siseraadius koos välisraadiusega) jäävad.</summary>
    Private Function IsWideInput(control As Control) As Boolean
        Return (TypeOf control Is ComboBox OrElse TypeOf control Is NumericUpDown OrElse (TypeOf control Is TextBox AndAlso Not DirectCast(control, TextBox).Multiline)) AndAlso
            control IsNot radiusField
    End Function

    Private Function LoadLeftWidth() As Integer
        Try
            Dim value As Integer
            If File.Exists(LeftWidthFile) AndAlso Integer.TryParse(File.ReadAllText(LeftWidthFile).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, value) Then Return value
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
        End Try
        Return 0
    End Function

    Private Sub SaveLeftWidth()
        If Not leftCaptured OrElse refittingLeft Then Return
        Try
            Dim logical = CInt(Math.Round(mainSplit.SplitterDistance * 96.0 / DeviceDpi / uiZoom))
            File.WriteAllText(LeftWidthFile, logical.ToString(CultureInfo.InvariantCulture))
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
        End Try
    End Sub

    ' Veergude vahel kolm punkti: näitab, et sealt saab lohistada (hiirekursor muutub ise ⇔).
    Private Sub PaintSplitGrip(sender As Object, e As PaintEventArgs)
        Dim area = mainSplit.SplitterRectangle
        Dim x = area.Left + area.Width \ 2
        Dim y = area.Top + area.Height \ 2
        Using brush As New SolidBrush(Color.FromArgb(150, 140, 156, 176))
            For i = -1 To 1
                e.Graphics.FillEllipse(brush, x - 2, y + i * 9 - 2, 4, 4)
            Next
        End Using
    End Sub
End Class
