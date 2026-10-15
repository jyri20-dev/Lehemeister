Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Globalization
Imports System.IO
Imports System.Threading.Tasks
Imports System.Windows.Forms
Imports netDxf

' Vaate valiku aken (kavand §11.2 „Tabel (B)“; Calculaatori 2.7.27 DrawingViewChoiceWindow, Jüri 08.10): joonisel on mitu sarnast mõõdetud
' vaadet ja operaator valib lõigatava. Iga vaate kaart: pisipilt (välisäär roheline, augud mustad), joonistatud ja päris suurus, mõõtude ja
' aukude arv ning kontuuri number; paremal terve leht, vaated nummerdatud ja valitud vaade roheline. Midagi ei valita enne nuppu
' „Kinnita see vaade“ (ChosenIndex = -1); varem valitud vaade on avamisel valitud.
Friend Class ViewChoiceForm
    Inherits Form
    Private ReadOnly result As DxfSorter.DrawingPrepResult
    Private ReadOnly list As New ListBox With {.Dock = DockStyle.Fill, .DrawMode = DrawMode.OwnerDrawFixed, .ItemHeight = 118, .IntegralHeight = False}
    Private ReadOnly sheet As New SheetCanvas With {.Dock = DockStyle.Fill}
    Private ReadOnly info As New Label With {.Dock = DockStyle.Fill, .AutoSize = False}
    Private ReadOnly confirm As New Button With {.Text = "Kinnita see vaade", .AutoSize = True, .Enabled = False, .Tag = "primary"}
    Private ReadOnly cancel As New Button With {.Text = "Tühista", .AutoSize = True, .DialogResult = DialogResult.Cancel}
    Private _chosenIndex As Integer = -1

    ' Kinnitatud vaate indeks DrawingPrepResult.Views-is; -1, kui midagi ei kinnitatud.
    Public ReadOnly Property ChosenIndex As Integer
        Get
            Return _chosenIndex
        End Get
    End Property

    Public Sub New(result As DxfSorter.DrawingPrepResult, fileName As String)
        AppTheme.Initialize(Me)
        Me.result = result
        Text = "Vali vaade – " & fileName
        Size = New Size(1080, 700) : MinimumSize = New Size(800, 500) : StartPosition = FormStartPosition.CenterParent
        Dim layout As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 2, .RowCount = 4, .Padding = New Padding(16)}
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.Absolute, 430))
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        layout.RowStyles.Add(New RowStyle(SizeType.Absolute, 56))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        Dim header = AppTheme.Header("Vali lõigatav vaade", "Joonisel on mitu sarnast mõõdetud vaadet ja programm ei tea, milline neist on lõigatav detail. Valik määrab detaili kontuurid ja suuruse; mõõtkava arvutatakse valitud vaate enda mõõtudest.")
        layout.Controls.Add(header, 0, 0) : layout.SetColumnSpan(header, 2)
        layout.Controls.Add(list, 0, 1)
        sheet.Margin = New Padding(12, 0, 0, 0)
        layout.Controls.Add(sheet, 1, 1)
        layout.Controls.Add(info, 0, 2) : layout.SetColumnSpan(info, 2)
        Dim buttons As New FlowLayoutPanel With {.Dock = DockStyle.Fill, .AutoSize = True}
        buttons.Controls.AddRange(New Control() {confirm, cancel})
        layout.Controls.Add(buttons, 0, 3) : layout.SetColumnSpan(buttons, 2)
        Controls.Add(layout)
        AppTheme.Apply(Me)
        list.BackColor = Color.White : sheet.BackColor = Color.White
        CancelButton = cancel
        For Each view In result.Views
            list.Items.Add(view)
        Next
        sheet.Result = result
        AddHandler list.DrawItem, AddressOf DrawCard
        AddHandler list.SelectedIndexChanged, Sub() ShowSelected()
        ' Topeltklõps kinnitab ainult kaardil: loendi tühjal alal (viimase kaardi all) ei kinnitata parajasti valitud vaadet.
        AddHandler list.MouseDoubleClick, Sub(sender, e)
                                              Dim card = list.IndexFromPoint(e.Location)
                                              If e.Button = MouseButtons.Left AndAlso card <> ListBox.NoMatches AndAlso card = list.SelectedIndex AndAlso list.GetItemRectangle(card).Contains(e.Location) Then Accept()
                                          End Sub
        AddHandler confirm.Click, Sub() Accept()
        ' Varem valitud vaade avaneb valituna; muidu ei ole midagi valitud, et kinnitus oleks operaatori tegu.
        If result.ViewChosenByOperator AndAlso result.ActiveView >= 0 AndAlso result.ActiveView < list.Items.Count Then list.SelectedIndex = result.ActiveView
        ShowSelected()
    End Sub

    ' Päris suurus ja mõõtkava sõnadega: mõõdetud, eeldatud ×1 või teadmata (Calculaatori DrawingViewVisuals.RealSize).
    Friend Shared Function RealSize(view As DxfSorter.PrepView) As String
        Dim n = Function(value As Double, format As String) value.ToString(format, CultureInfo.InvariantCulture)
        If view.ScaleFactor > 0 Then Return $"{n(view.DrawnWidth * view.ScaleFactor, "0.#")} × {n(view.DrawnHeight * view.ScaleFactor, "0.#")} mm (×{n(view.ScaleFactor, "0.####")})"
        If view.ScaleAssumed Then Return $"{n(view.DrawnWidth, "0.#")} × {n(view.DrawnHeight, "0.#")} mm (eeldatud ×1, vaatel pole mõõte)"
        Return "mõõtkava teadmata"
    End Function

    Private ReadOnly Property Selected As DxfSorter.PrepView
        Get
            Return If(list.SelectedIndex >= 0, DirectCast(list.Items(list.SelectedIndex), DxfSorter.PrepView), Nothing)
        End Get
    End Property

    Private Sub ShowSelected()
        Dim view = Selected
        confirm.Enabled = view IsNot Nothing
        info.Text = If(view Is Nothing, "Vali loendist vaade; lehel on need numbritega (1, 2, …).", $"Valitud vaade {view.Index + 1}: {RealSize(view)}. {view.ScaleMessage}")
        sheet.Highlight = view
        sheet.Invalidate()
    End Sub

    Private Sub Accept()
        If Selected Is Nothing Then Return
        _chosenIndex = list.SelectedIndex
        DialogResult = DialogResult.OK
        If Not Modal Then Close()
    End Sub

    ' Akna test CI-s (--clean-smoke-test, prep-fixtures\three-views.dwg): kolm kaarti, kinnitus alles pärast valikut, valitud vaade = ChosenIndex,
    ' pilt vaate-valik.png artefaktiks. Kohalikult seda ei käivitata (avab akna).
    Friend Shared Async Function RunSmokeTestAsync(owner As Form, threeViews As String, folder As String) As Task
        Dim result = Await Task.Run(Function() DxfSorter.DrawingPrepAnalysis.Analyze(threeViews))
        If result.Views.Count <> 3 OrElse Not result.ViewChoiceOpen Then Throw New InvalidDataException("Vaate valiku näidis peab andma 3 avatud vaadet, sai " & result.Views.Count.ToString(CultureInfo.InvariantCulture) & " " & result.ErrorText)
        Using picker As New ViewChoiceForm(result, Path.GetFileName(threeViews))
            Dim shown As New TaskCompletionSource(Of Boolean)
            AddHandler picker.Shown, Sub() shown.TrySetResult(True)
            picker.Show(owner)
            Await shown.Task
            AppTheme.CheckButtonLayout(picker)
            If picker.list.Items.Count <> 3 OrElse picker.confirm.Enabled OrElse picker.list.SelectedIndex <> -1 Then Throw New InvalidDataException("Vaate valiku aknas peab olema 3 kaarti ja kinnitus enne valikut keelatud.")
            picker.SelectView(1)
            Application.DoEvents()
            If Not picker.confirm.Enabled OrElse Not picker.info.Text.StartsWith("Valitud vaade 2:", StringComparison.Ordinal) Then Throw New InvalidDataException("Valik peab lubama kinnituse ja näitama vaadet 2, sai " & picker.info.Text)
            Using bitmap As New Bitmap(picker.Width, picker.Height)
                picker.DrawToBitmap(bitmap, New Rectangle(Point.Empty, bitmap.Size))
                bitmap.Save(Path.Combine(folder, "vaate-valik.png"))
            End Using
            picker.ConfirmForTest()
            If picker.ChosenIndex <> 1 OrElse picker.Visible Then Throw New InvalidDataException("'Kinnita see vaade' peab valima vaate 2 ja akna sulgema, sai " & picker.ChosenIndex.ToString(CultureInfo.InvariantCulture))
        End Using
    End Function

    ' Akna test (DrawingCleanerForm.CheckCutPartModeAsync): vaate valik ja kinnitus ilma hiireta.
    Friend Sub SelectView(index As Integer)
        list.SelectedIndex = index
    End Sub

    Friend ReadOnly Property ConfirmEnabled As Boolean
        Get
            Return confirm.Enabled
        End Get
    End Property

    Friend Sub ConfirmForTest()
        confirm.PerformClick()
    End Sub

    Private Sub DrawCard(sender As Object, e As DrawItemEventArgs)
        If e.Index < 0 Then Return
        Dim view = DirectCast(list.Items(e.Index), DxfSorter.PrepView)
        Dim selectedCard = (e.State And DrawItemState.Selected) = DrawItemState.Selected
        Using back As New SolidBrush(If(selectedCard, Color.FromArgb(218, 234, 252), Color.White))
            e.Graphics.FillRectangle(back, e.Bounds)
        End Using
        Dim thumb As New Rectangle(e.Bounds.Left + 6, e.Bounds.Top + 8, 150, 100)
        e.Graphics.DrawRectangle(Pens.Gray, thumb)
        Dim ids = New HashSet(Of Integer)(view.SelectedIds)
        Dim contours = result.Contours.Where(Function(c) ids.Contains(c.Id) AndAlso c.Points.Count >= 3).ToList()
        SheetCanvas.DrawContours(e.Graphics, Rectangle.Inflate(thumb, -4, -4), contours, Function(c) If(c.Id = view.ContourId, New Pen(Color.DarkGreen, 1.6F), New Pen(Color.Black, 1)))
        Dim facts = {"Vaade " & (view.Index + 1).ToString(CultureInfo.InvariantCulture) & If(view.Recommended, " · soovitus", ""),
                     "Joonistatud: " & view.DrawnWidth.ToString("0.#", CultureInfo.InvariantCulture) & " × " & view.DrawnHeight.ToString("0.#", CultureInfo.InvariantCulture),
                     "Päris suurus: " & RealSize(view),
                     "Mõõte: " & view.Dimensions.ToString(CultureInfo.InvariantCulture) & " · Auke: " & view.Holes.ToString(CultureInfo.InvariantCulture) & " · Kontuur: #" & (view.ContourId + 1).ToString(CultureInfo.InvariantCulture)}
        Dim y = e.Bounds.Top + 8
        For i = 0 To facts.Length - 1
            Using cardFont As New Font(e.Font, If(i = 0, FontStyle.Bold, FontStyle.Regular))
                TextRenderer.DrawText(e.Graphics, facts(i), cardFont, New Rectangle(thumb.Right + 10, y, e.Bounds.Right - thumb.Right - 14, 24), Color.FromArgb(25, 34, 47), TextFormatFlags.EndEllipsis Or TextFormatFlags.Left)
            End Using
            y += 25
        Next
    End Sub

    ' Terve leht: kõik kontuurid, vaated nummerdatud, valitud vaade roheline.
    Private NotInheritable Class SheetCanvas
        Inherits Panel
        Public Property Result As DxfSorter.DrawingPrepResult
        Public Property Highlight As DxfSorter.PrepView

        Public Sub New()
            DoubleBuffered = True
            AddHandler Resize, Sub() Invalidate()
        End Sub

        ' Kontuurid ristkülikusse mahutatult (y üles), pliiats kontuuri kaupa.
        Public Shared Sub DrawContours(g As Graphics, box As Rectangle, contours As IEnumerable(Of DxfSorter.PrepContour), pen As Func(Of DxfSorter.PrepContour, Pen))
            Dim all = contours.ToList()
            If all.Count = 0 OrElse box.Width < 4 OrElse box.Height < 4 Then Return
            Dim minX = all.Min(Function(c) c.Points.Min(Function(p) p.X)), maxX = all.Max(Function(c) c.Points.Max(Function(p) p.X))
            Dim minY = all.Min(Function(c) c.Points.Min(Function(p) p.Y)), maxY = all.Max(Function(c) c.Points.Max(Function(p) p.Y))
            Dim scale = Math.Min(box.Width / Math.Max(maxX - minX, 0.000000001), box.Height / Math.Max(maxY - minY, 0.000000001))
            Dim left = box.Left + (box.Width - (maxX - minX) * scale) / 2, top = box.Top + (box.Height - (maxY - minY) * scale) / 2
            g.SmoothingMode = SmoothingMode.AntiAlias
            For Each contour In all
                Dim points = contour.Points.Select(Function(p) New PointF(CSng(left + (p.X - minX) * scale), CSng(top + (maxY - p.Y) * scale))).ToArray()
                Using stroke = pen(contour)
                    g.DrawPolygon(stroke, points)
                End Using
            Next
        End Sub

        Protected Overrides Sub OnPaint(e As PaintEventArgs)
            MyBase.OnPaint(e)
            If Result Is Nothing Then Return
            Dim all = Result.Contours.Where(Function(c) c.Points.Count >= 3).ToList()
            If all.Count = 0 Then Return
            Dim box = Rectangle.Inflate(ClientRectangle, -16, -16)
            Dim candidates = New HashSet(Of Integer)(Result.Views.Select(Function(v) v.ContourId))
            Dim chosen = If(Highlight Is Nothing, New HashSet(Of Integer), New HashSet(Of Integer)(Highlight.SelectedIds))
            DrawContours(e.Graphics, box, all.OrderBy(Function(c) chosen.Contains(c.Id)), Function(c) If(chosen.Contains(c.Id), New Pen(Color.DarkGreen, 2.2F), If(candidates.Contains(c.Id), New Pen(Color.DimGray, 1.4F), New Pen(Color.LightGray, 1))))
            ' Vaate numbrid välisääre ülemises vasakus nurgas.
            Dim minX = all.Min(Function(c) c.Points.Min(Function(p) p.X)), maxX = all.Max(Function(c) c.Points.Max(Function(p) p.X))
            Dim minY = all.Min(Function(c) c.Points.Min(Function(p) p.Y)), maxY = all.Max(Function(c) c.Points.Max(Function(p) p.Y))
            Dim scale = Math.Min(box.Width / Math.Max(maxX - minX, 0.000000001), box.Height / Math.Max(maxY - minY, 0.000000001))
            Dim left = box.Left + (box.Width - (maxX - minX) * scale) / 2, top = box.Top + (box.Height - (maxY - minY) * scale) / 2
            Using numberFont As New Font(Me.Font.FontFamily, 16, FontStyle.Bold)
                For Each view In Result.Views
                    Dim outer = all.FirstOrDefault(Function(c) c.Id = view.ContourId)
                    If outer Is Nothing Then Continue For
                    Dim corner = New PointF(CSng(left + (outer.Points.Min(Function(p) p.X) - minX) * scale) + 4, CSng(top + (maxY - outer.Points.Max(Function(p) p.Y)) * scale) + 4)
                    Dim isChosen = Highlight IsNot Nothing AndAlso Highlight.Index = view.Index
                    TextRenderer.DrawText(e.Graphics, (view.Index + 1).ToString(CultureInfo.InvariantCulture), numberFont, Point.Round(corner), If(isChosen, Color.DarkGreen, Color.DarkOrange), Color.White)
                Next
            End Using
        End Sub
    End Class
End Class
