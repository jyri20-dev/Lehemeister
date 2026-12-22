Imports System.Drawing
Imports System.Globalization
Imports System.IO
Imports System.Windows.Forms

' 1.13.92 (kasutaja 22.12.2026: "võiks enda suurust valida vastavalt ekraanile, tee alla selline kriips, kus saan ise selle vaate
' suurust panna, kas 100%, 75% jne; hetkel näitab kõike mega suurelt"). Painutuse vaate kirjad, nupud, tabelid ja vasak veerg
' skaleeritakse ühe teguriga. Liugur on akna alumisel ribal. Vaikimisi valitakse suurus ekraani järgi; liuguri liigutamine
' jätab valiku meelde (painde-suurus.txt), «Sobita ekraaniga» läheb tagasi automaatse juurde.
Partial Friend Class BendCheckForm
    Private Const ZoomMin As Integer = 60
    Private Const ZoomMax As Integer = 130
    Private uiZoom As Double = 1.0
    Private zoomAuto As Boolean = True
    Private zoomSaved As Integer = 100
    Private zoomBaseFont As Font
    Private ReadOnly zoomFonts As New Dictionary(Of Control, Font)
    Private ReadOnly zoomMinimums As New Dictionary(Of Control, Size)
    Private ReadOnly zoomGrids As New Dictionary(Of DataGridView, (HeaderFont As Font, Header As Integer, Row As Integer))
    Private ReadOnly zoomCache As New Dictionary(Of (Family As String, Size As Single, Style As FontStyle), Font)
    Private zoomSlider As TrackBar
    Private zoomPercent As ToolStripStatusLabel
    Private ReadOnly zoomTimer As New Timer With {.Interval = 250}
    Private settingZoom As Boolean
    ' Põhjuse rida: hoiatusel suurem ja rasvane, muidu väike (valitud suurusega korrutatult).
    Private reasonWarning As Boolean

    Private Sub ApplyReasonFont()
        summaryReason.Font = ZoomFont(New Font("Segoe UI", If(reasonWarning, 10.5F, 9.5F), If(reasonWarning, FontStyle.Bold, FontStyle.Regular)))
    End Sub

    Private ReadOnly Property ZoomFile As String
        Get
            Return Path.Combine(Path.GetDirectoryName(settingsFile), "painde-suurus.txt")
        End Get
    End Property

    Private Function Zoomed(value As Integer) As Integer
        Return CInt(Math.Round(value * uiZoom))
    End Function

    Private Sub SetUpZoom()
        Dim strip = Controls.OfType(Of StatusStrip)().FirstOrDefault()
        If strip Is Nothing Then Return
        zoomSlider = New TrackBar With {.AutoSize = False, .Minimum = ZoomMin, .Maximum = ZoomMax, .Value = 100, .SmallChange = 5, .LargeChange = 10,
            .TickStyle = TickStyle.None, .Size = New Size(LogicalToDeviceUnits(160), LogicalToDeviceUnits(24)), .BackColor = strip.BackColor,
            .AccessibleName = "Vaate suurus protsentides"}
        Dim host As New ToolStripControlHost(zoomSlider) With {.AutoSize = False, .Size = zoomSlider.Size}
        zoomPercent = New ToolStripStatusLabel("100%")
        Dim fit As New ToolStripButton("Sobita ekraaniga") With {.ToolTipText = "Vali suurus automaatselt ekraani järgi"}
        Dim items = New ToolStripItem() {New ToolStripStatusLabel("Suurus:"), host, zoomPercent, fit}
        For i = 0 To items.Length - 1
            strip.Items.Insert(Math.Min(1 + i, strip.Items.Count), items(i))
        Next
        AddHandler zoomSlider.ValueChanged, Sub()
                                                If settingZoom Then Return
                                                zoomAuto = False
                                                zoomPercent.Text = zoomSlider.Value.ToString() & "%"
                                                zoomTimer.Stop()
                                                zoomTimer.Start()
                                            End Sub
        AddHandler zoomTimer.Tick, Sub()
                                       zoomTimer.Stop()
                                       ApplyZoom(zoomSlider.Value)
                                       zoomSaved = CInt(Math.Round(uiZoom * 100))
                                       SaveZoom()
                                   End Sub
        AddHandler fit.Click, Sub()
                                  zoomAuto = True
                                  ApplyZoom(AutoZoom())
                                  SaveZoom()
                              End Sub
        AddHandler Disposed, Sub() zoomTimer.Dispose()
    End Sub

    ' Esimene kord pärast akna avamist (vasak veerg on siis mõõdetud).
    Private Sub StartZoom()
        LoadZoom()
        ApplyZoom(If(zoomAuto, AutoZoom(), zoomSaved))
        If Math.Abs(uiZoom - 1.0) > 0.001 Then RefitLeftColumn()
    End Sub

    ' Ekraani tööala loogilistes pikslites: 1920×1040 (Full HD, 100%) → 95%, 2560×1440 ja 150% → 85%, Full HD ja 125% → 75%.
    Private Function AutoZoom() As Integer
        Dim area = Screen.FromControl(Me).WorkingArea
        Dim scale = 96.0 / Math.Max(96, DeviceDpi)
        Dim factor = Math.Min(area.Width * scale / 1900.0, area.Height * scale / 1100.0)
        Return CInt(Math.Round(Math.Max(0.75, Math.Min(1.0, factor)) * 20)) * 5
    End Function

    ' Algsed kirjad ja mõõdud (100%), millest iga suurus arvutatakse.
    Private Sub CaptureZoom()
        If zoomBaseFont IsNot Nothing Then Return
        zoomBaseFont = Font
        For Each child In Descendants(Me).ToList()
            If TypeOf child Is ToolStrip OrElse TypeOf child Is TrackBar OrElse TypeOf child.Parent Is ToolStrip Then Continue For
            If child IsNot summaryReason AndAlso Not ReferenceEquals(child.Font, child.Parent.Font) Then zoomFonts(child) = child.Font
            Dim grid = TryCast(child, DataGridView)
            If grid IsNot Nothing Then zoomGrids(grid) = (grid.ColumnHeadersDefaultCellStyle.Font, grid.ColumnHeadersHeight, grid.RowTemplate.Height)
        Next
        For Each button In New Control() {exportButton, pressButton, shareButton}
            zoomMinimums(button) = button.MinimumSize
        Next
    End Sub

    Private Function ZoomFont(original As Font) As Font
        If Math.Abs(uiZoom - 1.0) < 0.001 Then Return original
        Dim key = (original.FontFamily.Name, CSng(Math.Round(original.SizeInPoints * uiZoom, 2)), original.Style)
        Dim result As Font = Nothing
        If Not zoomCache.TryGetValue(key, result) Then
            result = New Font(original.FontFamily, key.Item2, original.Style, GraphicsUnit.Point)
            zoomCache(key) = result
        End If
        Return result
    End Function

    Private Sub ApplyZoom(percent As Integer)
        CaptureZoom()
        Dim value = Math.Max(ZoomMin, Math.Min(ZoomMax, CInt(Math.Round(percent / 5.0)) * 5))
        If zoomSlider IsNot Nothing Then
            settingZoom = True
            zoomSlider.Value = value
            settingZoom = False
            zoomPercent.Text = value.ToString() & "%" & If(zoomAuto, " (auto)", "")
        End If
        If Math.Abs(value / 100.0 - uiZoom) < 0.001 Then Return
        uiZoom = value / 100.0
        SuspendLayout()
        Try
            Font = ZoomFont(zoomBaseFont)
            For Each pair In zoomFonts
                pair.Key.Font = ZoomFont(pair.Value)
            Next
            ApplyReasonFont()
            For Each pair In zoomGrids
                Dim grid = pair.Key
                If pair.Value.HeaderFont IsNot Nothing Then grid.ColumnHeadersDefaultCellStyle.Font = ZoomFont(pair.Value.HeaderFont)
                grid.ColumnHeadersHeight = Math.Max(20, Zoomed(pair.Value.Header))
                grid.RowTemplate.Height = Math.Max(18, Zoomed(pair.Value.Row))
                For Each row As DataGridViewRow In grid.Rows
                    row.Height = grid.RowTemplate.Height
                Next
            Next
            For Each pair In zoomMinimums
                pair.Key.MinimumSize = New Size(Zoomed(pair.Value.Width), Zoomed(pair.Value.Height))
            Next
        Finally
            ResumeLayout(True)
        End Try
        RefitLeftColumn()
        UpdateViewArea()
    End Sub

    Private Sub LoadZoom()
        zoomAuto = True
        Try
            Dim value As Integer
            If File.Exists(ZoomFile) AndAlso Integer.TryParse(File.ReadAllText(ZoomFile).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, value) Then
                zoomSaved = value
                zoomAuto = False
            End If
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
        End Try
    End Sub

    Private Sub SaveZoom()
        Try
            File.WriteAllText(ZoomFile, If(zoomAuto, "auto", zoomSaved.ToString(CultureInfo.InvariantCulture)))
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
        End Try
    End Sub
End Class
