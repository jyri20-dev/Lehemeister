Imports System.Drawing
Imports System.Globalization
Imports System.IO
Imports System.Windows.Forms

' 1.13.62 (kasutaja 21.12.2026: "seda akent võiks saada suuremaks ja väiksemaks teha, lohistada vasakule-paremale; kui lohistan
' paremale, peavad tekstid ja asjad ilusti peale mahtuma"). Vasak veerg (Detail, Painded, Pink ja tööriistad) ja vaated on
' SplitContaineris. Laiust muudab veergude vahelt lohistamine (topeltklõps = algne laius); laius jääb meelde (painde-veerg.txt).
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

    ' 1.44.1: enne seda jäi vales laiuses avatud veerg (74 px) kirja ka laiusefaili; uus nimi alustab vaikimisi laiusest.
    Private ReadOnly Property LeftWidthFile As String
        Get
            Return Path.Combine(Path.GetDirectoryName(settingsFile), "painde-veerg.txt")
        End Get
    End Property

    ' Kasutaja lohistatud laius (96 DPI ja 100% juures); 0 = vaikimisi laius.
    Private leftChosen As Integer
    Private draggingLeft As Boolean
    ' Laiust seab programm: see ei ole kasutaja valik.
    Private refittingLeft As Boolean

    Private Sub SetUpLeftColumn()
        AddHandler mainSplit.Paint, AddressOf PaintSplitGrip
        AddHandler mainSplit.HandleCreated, Sub() BeginInvoke(Sub() InitLeftColumn())
        ' 1.44.1 (Jüri 26.12.2026: "kui painutus osa hakkab siis enamus on vasakul küljel peidus"): vaade luuakse põhiakna käivitumise ajal,
        ' kui ala on hetkeks kitsas; SplitContainer surub veeru siis kokku ja ei anna laiust tagasi. Iga suuruse muutus seab laiuse uuesti.
        AddHandler mainSplit.SizeChanged, Sub() If leftCaptured Then RefitLeftColumn() Else InitLeftColumn()
        AddHandler mainSplit.SplitterMoving, Sub() draggingLeft = True
        AddHandler mainSplit.SplitterMoved, Sub()
                                                 If refittingLeft OrElse Not leftCaptured Then Return
                                                 If draggingLeft Then
                                                     draggingLeft = False
                                                     leftChosen = CInt(Math.Round(mainSplit.SplitterDistance * 96.0 / DeviceDpi / uiZoom))
                                                     SaveLeftWidth()
                                                 End If
                                                 FitLeftColumn()
                                                 ' Vaadete ala laius muutus: kõrvuti või üks vaade korraga.
                                                 UpdateViewArea()
                                             End Sub
        AddHandler mainSplit.DoubleClick, Sub()
                                               leftChosen = 0
                                               SaveLeftWidth()
                                               RefitLeftColumn()
                                               UpdateViewArea()
                                           End Sub
    End Sub

    ' Sisu algsed mõõdud võetakse vaikimisi laiusel, seega alles siis, kui see laius mahub.
    Private Sub InitLeftColumn()
        If leftCaptured OrElse refittingLeft OrElse IsDisposed OrElse leftColumn Is Nothing OrElse Not IsHandleCreated Then Return
        Dim normal = LogicalToDeviceUnits(462)
        If mainSplit.Width < normal + LogicalToDeviceUnits(240) + mainSplit.SplitterWidth Then Return
        refittingLeft = True
        Try
            mainSplit.Panel1MinSize = 25
            mainSplit.Panel2MinSize = 25
            leftDefault = normal
            mainSplit.SplitterDistance = normal
            leftColumn.PerformLayout()
            CaptureLeftColumn()
            leftChosen = LoadLeftWidth()
        Catch ex As Exception When TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is ArgumentException
            Diagnostics.EventInfo("Painutus", "Vasaku veeru laiust ei saanud seada: " & ex.Message)
        Finally
            refittingLeft = False
        End Try
        If Not leftCaptured Then Return
        RefitLeftColumn()
        StartZoom()
        UpdateViewArea()
    End Sub

    ''' <summary>Veeru laius ja piirid akna ja vaate suuruse järgi: kasutaja valitud või vaikimisi laius, aga alati nii palju, et sisu on
    ''' näha. Kitsas aknas annab ruumi vaadete pool.</summary>
    Private Sub RefitLeftColumn()
        ' Minimeeritud akna ala on null: laius jääb samaks.
        If Not leftCaptured OrElse refittingLeft OrElse mainSplit.Width < LogicalToDeviceUnits(200) Then Return
        refittingLeft = True
        Try
            Dim minimum = Zoomed(LogicalToDeviceUnits(330)), room = mainSplit.Width - mainSplit.SplitterWidth
            Dim otherMinimum = Math.Min(LogicalToDeviceUnits(420), Math.Max(LogicalToDeviceUnits(60), room - minimum))
            Dim limit = room - otherMinimum
            minimum = Math.Min(minimum, limit)
            leftDefault = Zoomed(LogicalToDeviceUnits(462))
            Dim wanted = Math.Max(minimum, Math.Min(If(leftChosen > 0, Zoomed(LogicalToDeviceUnits(leftChosen)), leftDefault), limit))
            ' Piirid lahti, siis laius, siis piirid: vastasel juhul nihutab SplitContainer laiust ise.
            mainSplit.Panel1MinSize = 25
            mainSplit.Panel2MinSize = 25
            If mainSplit.SplitterDistance <> wanted Then mainSplit.SplitterDistance = wanted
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
            ' Kui ülemine kaart muutub lühemaks, tõuseb alumine üles: vana koha pilt ei tohi sinna alles jääda.
            Dim card_ = column
            AddHandler card_.LocationChanged, Sub()
                                                  card_.Invalidate(True)
                                                  leftColumn.Invalidate()
                                              End Sub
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
        Try
            File.WriteAllText(LeftWidthFile, leftChosen.ToString(CultureInfo.InvariantCulture))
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
