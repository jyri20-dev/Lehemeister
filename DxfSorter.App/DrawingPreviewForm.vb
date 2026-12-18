Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Windows.Forms
Imports DxfSorter.Laser

' Joonise vaataja (1.13.11, kasutaja 18.12.2026: ABVieweri funktsioonid, 1. etapp): puhastatud või algne joonis, suum ja nihutamine,
' mõõtmine (kaugus haaramisega, kontuuri pindala ja ümbermõõt, joone pikkus), kihtide näitamine/peitmine, tekstiotsing ja kokkuvõte
' (lõikepikkus, sisselõiked, netopindala). Arvutus on Core-is (DrawingScene), sama mis veebis.
Friend Class DrawingPreviewForm
    Inherits Form

    Private ReadOnly plan As DxfSorter.CleaningPlan
    Private ReadOnly canvas As New SceneCanvas With {.Dock = DockStyle.Fill}
    Private ReadOnly viewCleaned As New RadioButton With {.Text = "Puhastatud", .AutoSize = True, .Checked = True}
    Private ReadOnly viewSource As New RadioButton With {.Text = "Algne joonis", .AutoSize = True}
    Private ReadOnly toolDistance As New RadioButton With {.Text = "Kaugus", .AutoSize = True, .Checked = True}
    Private ReadOnly toolArea As New RadioButton With {.Text = "Pindala", .AutoSize = True}
    Private ReadOnly toolObject As New RadioButton With {.Text = "Joon", .AutoSize = True}
    Private ReadOnly resultBox As New TextBox With {.Multiline = True, .ReadOnly = True, .Dock = DockStyle.Fill, .ScrollBars = ScrollBars.Vertical}
    Private ReadOnly summaryBox As New TextBox With {.Multiline = True, .ReadOnly = True, .Dock = DockStyle.Fill, .ScrollBars = ScrollBars.Vertical}
    Private ReadOnly layerList As New CheckedListBox With {.Dock = DockStyle.Fill, .CheckOnClick = True, .IntegralHeight = False}
    Private ReadOnly searchBox As New TextBox With {.Dock = DockStyle.Fill, .PlaceholderText = "Otsi teksti joonisel"}
    Private ReadOnly searchList As New ListBox With {.Dock = DockStyle.Fill, .IntegralHeight = False}
    Private ReadOnly hidden As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
    Private cleanedScene As DxfSorter.DrawingScene
    Private sourceScene As DxfSorter.DrawingScene
    Private sourceNote As String
    Private filling As Boolean
    Private hits As New List(Of DxfSorter.SceneText)

    Private Const DistanceHint As String = "Klõpsa kaks punkti. Punkt haarab otsa, keskpunkti või keskkoha külge."
    Private Const AreaHint As String = "Klõpsa suletud kontuuri sees."
    Private Const ObjectHint As String = "Klõpsa joonel, kaarel või ringil."

    Public Sub New(plan As DxfSorter.CleaningPlan)
        Me.plan = plan
        AppTheme.Initialize(Me)
        Text = "Joonise vaataja — " & System.IO.Path.GetFileName(plan.SourcePath)
        Size = New Size(1240, 800)
        MinimumSize = New Size(900, 600)
        StartPosition = FormStartPosition.CenterParent
        Dim layout As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 2, .RowCount = 1, .Padding = New Padding(12)}
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.Absolute, 340))
        layout.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        layout.Controls.Add(canvas, 0, 0)
        Dim side As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 10, .Padding = New Padding(10, 0, 0, 0)}
        side.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        For Each style In New RowStyle() {New RowStyle(SizeType.AutoSize), New RowStyle(SizeType.AutoSize), New RowStyle(SizeType.AutoSize), New RowStyle(SizeType.Absolute, 96),
                                          New RowStyle(SizeType.AutoSize), New RowStyle(SizeType.Absolute, 136), New RowStyle(SizeType.AutoSize), New RowStyle(SizeType.Percent, 55),
                                          New RowStyle(SizeType.AutoSize), New RowStyle(SizeType.Percent, 45)}
            side.RowStyles.Add(style)
        Next
        Dim views As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False, .Margin = New Padding(0)}
        views.Controls.AddRange(New Control() {viewCleaned, viewSource})
        side.Controls.Add(Title("Vaade"), 0, 0)
        side.Controls.Add(views, 0, 1)
        Dim tools As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False, .Margin = New Padding(0)}
        tools.Controls.AddRange(New Control() {toolDistance, toolArea, toolObject})
        Dim measure As New TableLayoutPanel With {.AutoSize = True, .ColumnCount = 1, .Dock = DockStyle.Fill, .Margin = New Padding(0)}
        measure.Controls.Add(Title("Mõõtmine"), 0, 0)
        measure.Controls.Add(tools, 0, 1)
        side.Controls.Add(measure, 0, 2)
        side.Controls.Add(resultBox, 0, 3)
        side.Controls.Add(Title("Kokkuvõte (nähtavad kihid)"), 0, 4)
        side.Controls.Add(summaryBox, 0, 5)
        side.Controls.Add(Title("Kihid (linnuke = nähtav)"), 0, 6)
        side.Controls.Add(layerList, 0, 7)
        Dim search As New TableLayoutPanel With {.AutoSize = True, .ColumnCount = 1, .Dock = DockStyle.Fill, .Margin = New Padding(0)}
        search.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        search.Controls.Add(Title("Tekstiotsing"), 0, 0)
        search.Controls.Add(searchBox, 0, 1)
        side.Controls.Add(search, 0, 8)
        side.Controls.Add(searchList, 0, 9)
        layout.Controls.Add(side, 1, 0)
        Controls.Add(layout)
        AppTheme.Apply(Me)
        canvas.BackColor = Color.White
        Dim tip As New ToolTip()
        tip.SetToolTip(canvas, "Ratas suumib, parem või keskmine nupp nihutab, topeltklõps mahutab joonise.")
        resultBox.Text = DistanceHint
        AddHandler canvas.Measured, Sub(sender, text) resultBox.Text = text
        AddHandler viewCleaned.CheckedChanged, Sub() If viewCleaned.Checked Then ShowScene(False)
        AddHandler viewSource.CheckedChanged, Sub() If viewSource.Checked Then ShowScene(True)
        AddHandler toolDistance.CheckedChanged, Sub() If toolDistance.Checked Then SetTool(SceneTool.Distance, DistanceHint)
        AddHandler toolArea.CheckedChanged, Sub() If toolArea.Checked Then SetTool(SceneTool.Area, AreaHint)
        AddHandler toolObject.CheckedChanged, Sub() If toolObject.Checked Then SetTool(SceneTool.Pick, ObjectHint)
        AddHandler layerList.ItemCheck, Sub(sender, e)
                                            If filling Then Return
                                            Dim name = DirectCast(layerList.Items(e.Index), LayerItem).Name
                                            If e.NewValue = CheckState.Checked Then hidden.Remove(name) Else hidden.Add(name)
                                            BeginInvoke(Sub() LayersChanged())
                                        End Sub
        AddHandler searchBox.TextChanged, Sub() RunSearch()
        AddHandler searchList.SelectedIndexChanged, Sub()
                                                        If searchList.SelectedIndex >= 0 AndAlso searchList.SelectedIndex < hits.Count Then canvas.ZoomTo(hits(searchList.SelectedIndex))
                                                    End Sub
        ShowScene(False)
    End Sub

    Private Shared Function Title(text As String) As Label
        Return New Label With {.Text = text, .AutoSize = True, .Font = New Font("Segoe UI", 10, FontStyle.Bold), .Margin = New Padding(0, 8, 0, 2)}
    End Function

    Private NotInheritable Class LayerItem
        Public Name As String
        Public Caption As String
        Public Overrides Function ToString() As String
            Return Caption
        End Function
    End Class

    Private Sub SetTool(tool As SceneTool, hint As String)
        canvas.Tool = tool
        resultBox.Text = hint
    End Sub

    Private Function CurrentScene() As DxfSorter.DrawingScene
        Return canvas.Scene
    End Function

    Private Sub ShowScene(source As Boolean)
        Dim scene As DxfSorter.DrawingScene
        UseWaitCursor = True
        Try
            If source Then
                If sourceScene Is Nothing Then sourceScene = DxfSorter.DrawingCleaner.AnalyzeForViewing(plan.SourcePath, sourceNote).Scene()
                scene = sourceScene
            Else
                If cleanedScene Is Nothing Then cleanedScene = plan.Scene()
                scene = cleanedScene
            End If
        Catch ex As Exception When TypeOf ex Is System.IO.IOException OrElse TypeOf ex Is System.IO.InvalidDataException OrElse TypeOf ex Is NotSupportedException OrElse TypeOf ex Is UnauthorizedAccessException
            resultBox.Text = "Algset joonist ei saanud vaatamiseks lugeda: " & ex.Message
            If source Then viewCleaned.Checked = True
            Return
        Finally
            UseWaitCursor = False
        End Try
        canvas.SetScene(scene, hidden)
        filling = True
        Try
            layerList.Items.Clear()
            For Each layer In scene.Layers()
                Dim caption = $"{layer.Name} — {layer.Objects} joont"
                If layer.Texts > 0 Then caption &= $", {layer.Texts} teksti"
                If layer.Linetypes.Count > 0 Then caption &= " · " & String.Join(", ", layer.Linetypes)
                layerList.Items.Add(New LayerItem With {.Name = layer.Name, .Caption = caption}, Not hidden.Contains(layer.Name))
            Next
        Finally
            filling = False
        End Try
        If source AndAlso sourceNote IsNot Nothing Then resultBox.Text = sourceNote
        LayersChanged()
    End Sub

    Private Sub LayersChanged()
        Dim scene = CurrentScene()
        If scene Is Nothing Then Return
        canvas.LayersChanged()
        Dim text = scene.DescribeSummary(scene.Summary(hidden)).Replace(" · ", Environment.NewLine)
        If scene.Texts.Count > 0 Then text &= Environment.NewLine & "tekste " & scene.VisibleTexts(hidden).Count().ToString()
        If scene.Omitted > 0 Then text &= Environment.NewLine & scene.Omitted.ToString() & " objekti ei näidata"
        summaryBox.Text = text
        RunSearch()
    End Sub

    Private Sub RunSearch()
        Dim scene = CurrentScene()
        searchList.Items.Clear()
        hits = If(scene Is Nothing, New List(Of DxfSorter.SceneText), scene.FindText(searchBox.Text, hidden))
        For Each hit In hits.Take(500)
            searchList.Items.Add($"{hit.Value}  ({hit.Kind.ToLowerInvariant()}, kiht {hit.Layer})")
        Next
        If searchBox.Text.Trim() <> "" AndAlso hits.Count = 0 Then
            searchList.Items.Add(If(scene IsNot Nothing AndAlso scene.Texts.Count = 0 AndAlso viewCleaned.Checked, "Puhastatud joonisel tekste ei ole — vali Algne joonis.", "Ei leitud."))
        End If
        canvas.Highlight(hits)
    End Sub

    ' Akna suitsutest (DrawingCleanerForm.RunSmokeTestAsync): kokkuvõte, kihi peitmine, algne vaade tekstidega, otsing ja mõõtmine.
    Friend Sub RunSelfCheck()
        Dim scene = CurrentScene()
        If scene Is Nothing OrElse scene.Entities.Count = 0 Then Throw New System.IO.InvalidDataException("Vaatajas peab olema puhastatud joonise geomeetria.")
        Dim total = scene.Summary(hidden)
        If total.CutLength <= 0 OrElse total.Chains <= 0 OrElse Not summaryBox.Text.Contains("Lõikepikkus", StringComparison.Ordinal) Then Throw New System.IO.InvalidDataException("Vaataja kokkuvõttes peab olema lõikepikkus ja sisselõigete arv.")
        If layerList.Items.Count = 0 Then Throw New System.IO.InvalidDataException("Vaatajas peab olema kihtide loend.")
        For i = 0 To layerList.Items.Count - 1 : layerList.SetItemChecked(i, False) : Next
        Application.DoEvents()
        If scene.Summary(hidden).Objects <> 0 OrElse Not summaryBox.Text.Contains("Nähtavaid jooni ei ole", StringComparison.Ordinal) Then Throw New System.IO.InvalidDataException("Kõigi kihtide peitmisel ei tohi jooni näha olla.")
        For i = 0 To layerList.Items.Count - 1 : layerList.SetItemChecked(i, True) : Next
        Application.DoEvents()
        If hidden.Count <> 0 Then Throw New System.IO.InvalidDataException("Kihtide tagasi näitamine peab peidetute loendi tühjendama.")
        ' Mõõtmine: kaks klõpsu kaugusele; objekti valik esimesel joonel.
        Dim first = scene.Entities(0).Curves(0)
        Dim a = first.PointAt(0), b = first.PointAt(1)
        canvas.ClickWorld(a.X, a.Y) : canvas.ClickWorld(b.X, b.Y)
        If first.Kind = LaserCurveKind.Line AndAlso Not resultBox.Text.StartsWith("Kaugus " & DxfSorter.DrawingScene.Number(first.Length()), StringComparison.Ordinal) Then Throw New System.IO.InvalidDataException("Kauguse mõõtmine joone otste vahel peab andma joone pikkuse: " & resultBox.Text)
        toolObject.Checked = True
        Dim middle = first.PointAt(0.5)
        canvas.ClickWorld(middle.X, middle.Y)
        If Not resultBox.Text.Contains("kiht ", StringComparison.Ordinal) Then Throw New System.IO.InvalidDataException("Joone valik peab näitama pikkust ja kihti: " & resultBox.Text)
        toolArea.Checked = True
        canvas.ClickWorld(middle.X, middle.Y)
        If resultBox.Text = AreaHint Then Throw New System.IO.InvalidDataException("Pindala tööriist peab klõpsule vastama.")
        ' Algne joonis: tekstid ja otsing.
        viewSource.Checked = True
        Application.DoEvents()
        If Not viewSource.Checked OrElse sourceScene Is Nothing Then Throw New System.IO.InvalidDataException("Algne joonis peab vaatajas avanema: " & resultBox.Text)
        If sourceScene.Texts.Count > 0 Then
            searchBox.Text = sourceScene.Texts(0).Value
            If hits.Count = 0 OrElse searchList.Items.Count = 0 Then Throw New System.IO.InvalidDataException("Tekstiotsing peab leidma joonisel oleva teksti.")
            searchList.SelectedIndex = 0
        End If
        searchBox.Text = "seda teksti joonisel ei ole 12345"
        If hits.Count <> 0 Then Throw New System.IO.InvalidDataException("Olematu tekst ei tohi otsingus vasteid anda.")
        searchBox.Text = ""
        viewCleaned.Checked = True
        toolDistance.Checked = True
        canvas.Fit()
        Application.DoEvents()
    End Sub
End Class

Friend Enum SceneTool
    Distance
    Area
    Pick
End Enum

Friend Class SceneCanvas
    Inherits Panel

    Private Structure Piece
        Public Curve As LaserCurve
        Public Layer As String
        Public MinX As Double, MinY As Double, MaxX As Double, MaxY As Double
    End Structure

    Private sceneValue As DxfSorter.DrawingScene
    Private hiddenLayers As ICollection(Of String)
    Private pieces As New List(Of Piece)
    Private shown As New List(Of Piece)
    Private zoom As Double = 1, originX As Double, originY As Double
    Private fitted As Boolean
    Private panning As Boolean, panStart As Point
    Private hover As DxfSorter.SceneSnap
    Private pointA As DxfSorter.SceneSnap, pointB As DxfSorter.SceneSnap
    Private contour As DxfSorter.SceneContour
    Private picked As DxfSorter.ScenePick
    Private marked As New List(Of DxfSorter.SceneText)
    Private toolValue As SceneTool = SceneTool.Distance
    Public Event Measured(sender As Object, text As String)

    Public Sub New()
        DoubleBuffered = True
        SetStyle(ControlStyles.ResizeRedraw Or ControlStyles.Selectable, True)
        TabStop = True
    End Sub

    Public ReadOnly Property Scene As DxfSorter.DrawingScene
        Get
            Return sceneValue
        End Get
    End Property

    Public Property Tool As SceneTool
        Get
            Return toolValue
        End Get
        Set(value As SceneTool)
            toolValue = value
            ClearMeasure()
        End Set
    End Property

    Private Sub ClearMeasure()
        pointA = Nothing : pointB = Nothing : contour = Nothing : picked = Nothing : hover = Nothing
        Invalidate()
    End Sub

    Public Sub SetScene(scene As DxfSorter.DrawingScene, hidden As ICollection(Of String))
        sceneValue = scene
        hiddenLayers = hidden
        pieces = New List(Of Piece)
        For Each entity In scene.Entities
            For Each curve In entity.Curves
                Dim box = curve.Bounds()
                pieces.Add(New Piece With {.Curve = curve, .Layer = entity.Layer, .MinX = box.MinX, .MinY = box.MinY, .MaxX = box.MaxX, .MaxY = box.MaxY})
            Next
        Next
        marked = New List(Of DxfSorter.SceneText)
        fitted = False
        ClearMeasure()
        LayersChanged()
    End Sub

    Public Sub LayersChanged()
        shown = pieces.Where(Function(p) hiddenLayers Is Nothing OrElse Not hiddenLayers.Contains(p.Layer)).ToList()
        contour = Nothing : picked = Nothing
        If Not fitted Then Fit()
        Invalidate()
    End Sub

    Public Sub Highlight(texts As List(Of DxfSorter.SceneText))
        marked = If(texts, New List(Of DxfSorter.SceneText))
        Invalidate()
    End Sub

    Public Sub Fit()
        Dim source = If(shown.Count > 0, shown, pieces)
        Dim minX As Double, minY As Double, maxX As Double, maxY As Double
        If source.Count > 0 Then
            minX = source.Min(Function(p) p.MinX) : maxX = source.Max(Function(p) p.MaxX)
            minY = source.Min(Function(p) p.MinY) : maxY = source.Max(Function(p) p.MaxY)
        ElseIf sceneValue IsNot Nothing AndAlso sceneValue.Texts.Count > 0 Then
            minX = sceneValue.Texts.Min(Function(t) t.X) : maxX = sceneValue.Texts.Max(Function(t) t.X)
            minY = sceneValue.Texts.Min(Function(t) t.Y) : maxY = sceneValue.Texts.Max(Function(t) t.Y)
        Else
            Return
        End If
        Dim width = Math.Max(maxX - minX, 0.001), height = Math.Max(maxY - minY, 0.001)
        zoom = Math.Max(0.000000001, Math.Min(Math.Max(1, ClientSize.Width - 60) / width, Math.Max(1, ClientSize.Height - 60) / height))
        originX = (minX + maxX) / 2 - ClientSize.Width / 2 / zoom
        originY = (minY + maxY) / 2 + ClientSize.Height / 2 / zoom
        fitted = ClientSize.Width > 60 AndAlso ClientSize.Height > 60
        Invalidate()
    End Sub

    Public Sub ZoomTo(text As DxfSorter.SceneText)
        Dim span = Math.Max(text.Height * Math.Max(text.Value.Length, 6) * 2, 0.001)
        zoom = Math.Max(0.000000001, Math.Min(ClientSize.Width, ClientSize.Height) / span / 2)
        originX = text.X - ClientSize.Width / 2 / zoom
        originY = text.Y + ClientSize.Height / 2 / zoom
        Invalidate()
    End Sub

    Private Function ToScreen(x As Double, y As Double) As PointF
        Return New PointF(CSng(Math.Max(-1000000, Math.Min(1000000, (x - originX) * zoom))), CSng(Math.Max(-1000000, Math.Min(1000000, (originY - y) * zoom))))
    End Function

    Private Function ToWorld(point As Point) As (X As Double, Y As Double)
        Return (originX + point.X / zoom, originY - point.Y / zoom)
    End Function

    Protected Overrides Sub OnResize(eventargs As EventArgs)
        MyBase.OnResize(eventargs)
        If Not fitted Then Fit()
    End Sub

    Protected Overrides Sub OnMouseWheel(e As MouseEventArgs)
        MyBase.OnMouseWheel(e)
        Dim before = ToWorld(e.Location)
        zoom = Math.Max(0.000000001, Math.Min(1000000000.0, zoom * If(e.Delta > 0, 1.25, 0.8)))
        originX = before.X - e.X / zoom
        originY = before.Y + e.Y / zoom
        Invalidate()
    End Sub

    Protected Overrides Sub OnMouseEnter(e As EventArgs)
        MyBase.OnMouseEnter(e)
        If Not Focused AndAlso FindForm() Is Form.ActiveForm Then Focus()
    End Sub

    Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
        MyBase.OnMouseDown(e)
        If e.Button = MouseButtons.Right OrElse e.Button = MouseButtons.Middle Then
            panning = True
            panStart = e.Location
            Cursor = Cursors.SizeAll
        ElseIf e.Button = MouseButtons.Left AndAlso e.Clicks = 1 Then
            Dim world = ToWorld(e.Location)
            ClickWorld(world.X, world.Y)
        End If
    End Sub

    Protected Overrides Sub OnMouseUp(e As MouseEventArgs)
        MyBase.OnMouseUp(e)
        If panning Then
            panning = False
            Cursor = Cursors.Default
        End If
    End Sub

    Protected Overrides Sub OnMouseDoubleClick(e As MouseEventArgs)
        MyBase.OnMouseDoubleClick(e)
        If e.Button = MouseButtons.Left Then
            ClearMeasure()
            Fit()
        End If
    End Sub

    Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
        MyBase.OnMouseMove(e)
        If panning Then
            originX -= (e.X - panStart.X) / zoom
            originY += (e.Y - panStart.Y) / zoom
            panStart = e.Location
            Invalidate()
        ElseIf toolValue = SceneTool.Distance AndAlso sceneValue IsNot Nothing Then
            Dim world = ToWorld(e.Location)
            hover = sceneValue.Snap(world.X, world.Y, 9 / zoom, hiddenLayers)
            Invalidate()
        End If
    End Sub

    ''' <summary>Klõps joonise koordinaatides (hiirest või akna testist).</summary>
    Public Sub ClickWorld(x As Double, y As Double)
        If sceneValue Is Nothing Then Return
        Dim radius = 9 / zoom
        Select Case toolValue
            Case SceneTool.Distance
                Dim point = sceneValue.Snap(x, y, radius, hiddenLayers)
                If pointA Is Nothing OrElse pointB IsNot Nothing Then
                    pointA = point : pointB = Nothing
                    RaiseEvent Measured(Me, $"Esimene punkt ({point.Kind}): X {DxfSorter.DrawingScene.Number(point.X)}  Y {DxfSorter.DrawingScene.Number(point.Y)}. Klõpsa teine punkt.")
                Else
                    pointB = point
                    RaiseEvent Measured(Me, sceneValue.DescribeDistance(pointA.X, pointA.Y, pointB.X, pointB.Y).Replace(" · ", Environment.NewLine))
                End If
            Case SceneTool.Area
                contour = sceneValue.ContourAt(x, y, hiddenLayers)
                RaiseEvent Measured(Me, sceneValue.DescribeContour(contour).Replace(" · ", Environment.NewLine))
            Case Else
                picked = sceneValue.Pick(x, y, radius, hiddenLayers)
                RaiseEvent Measured(Me, sceneValue.DescribePick(picked).Replace(" · ", Environment.NewLine))
        End Select
        Invalidate()
    End Sub

    Private Sub DrawCurve(g As Graphics, pen As Pen, curve As LaserCurve)
        Select Case curve.Kind
            Case LaserCurveKind.Line
                g.DrawLine(pen, ToScreen(curve.X1, curve.Y1), ToScreen(curve.X2, curve.Y2))
            Case LaserCurveKind.Circle
                Dim r = curve.Radius * zoom
                If r < 0.5 Then Return
                If r > 20000 Then
                    DrawPolyline(g, pen, curve)
                Else
                    Dim c = ToScreen(curve.CX, curve.CY)
                    g.DrawEllipse(pen, CSng(c.X - r), CSng(c.Y - r), CSng(2 * r), CSng(2 * r))
                End If
            Case Else
                DrawPolyline(g, pen, curve)
        End Select
    End Sub

    Private Sub DrawPolyline(g As Graphics, pen As Pen, curve As LaserCurve)
        Dim n = CInt(Math.Max(4, Math.Min(180, Math.Ceiling(Math.Abs(curve.Sweep()) * Math.Sqrt(Math.Max(curve.Radius * zoom, 1)) * 1.5))))
        Dim points(n) As PointF
        For k = 0 To n
            Dim p = curve.PointAt(k / n)
            points(k) = ToScreen(p.X, p.Y)
        Next
        g.DrawLines(pen, points)
    End Sub

    Private Sub Marker(g As Graphics, snap As DxfSorter.SceneSnap, color As Color)
        Dim p = ToScreen(snap.X, snap.Y)
        Using pen As New Pen(color, 2)
            If snap.Kind = "keskpunkt" Then
                g.DrawEllipse(pen, p.X - 6, p.Y - 6, 12, 12)
            ElseIf snap.Kind = "keskkoht" Then
                g.DrawPolygon(pen, New PointF() {New PointF(p.X, p.Y - 7), New PointF(p.X + 7, p.Y + 5), New PointF(p.X - 7, p.Y + 5)})
            ElseIf snap.Kind = "vaba" Then
                g.DrawLine(pen, p.X - 6, p.Y, p.X + 6, p.Y)
                g.DrawLine(pen, p.X, p.Y - 6, p.X, p.Y + 6)
            Else
                g.DrawRectangle(pen, p.X - 5, p.Y - 5, 10, 10)
            End If
        End Using
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        MyBase.OnPaint(e)
        Dim g = e.Graphics
        If sceneValue Is Nothing OrElse (pieces.Count = 0 AndAlso sceneValue.Texts.Count = 0) Then
            g.DrawString("Valitud failis pole kuvatavaid kontuure.", Font, Brushes.DimGray, New PointF(20, 20))
            Return
        End If
        g.SmoothingMode = SmoothingMode.AntiAlias
        Dim topLeft = ToWorld(Point.Empty), bottomRight = ToWorld(New Point(ClientSize.Width, ClientSize.Height))
        If contour IsNot Nothing AndAlso contour.Outline.Points.Count >= 3 Then
            Using path As New GraphicsPath(FillMode.Alternate), brush As New SolidBrush(Color.FromArgb(60, 255, 170, 0))
                path.AddPolygon(contour.Outline.Points.Select(Function(p) ToScreen(p.X, p.Y)).ToArray())
                For Each hole In contour.Outline.Children
                    If hole.Points.Count >= 3 Then path.AddPolygon(hole.Points.Select(Function(p) ToScreen(p.X, p.Y)).ToArray())
                Next
                g.FillPath(brush, path)
            End Using
        End If
        Using pen As New Pen(Color.FromArgb(0, 103, 192), 1.3F)
            For Each piece In shown
                If piece.MaxX < topLeft.X OrElse piece.MinX > bottomRight.X OrElse piece.MaxY < bottomRight.Y OrElse piece.MinY > topLeft.Y Then Continue For
                DrawCurve(g, pen, piece.Curve)
            Next
        End Using
        ' Tekstid (algne joonis): loetavas suuruses, muidu väike märk.
        Dim drawn = 0
        For Each note In sceneValue.Texts
            If hiddenLayers IsNot Nothing AndAlso hiddenLayers.Contains(note.Layer) Then Continue For
            If note.X < topLeft.X - 50 / zoom OrElse note.X > bottomRight.X OrElse note.Y < bottomRight.Y OrElse note.Y > topLeft.Y + 50 / zoom Then Continue For
            Dim size = note.Height * zoom
            Dim p = ToScreen(note.X, note.Y)
            Dim isMarked = marked.Contains(note)
            If size >= 5 AndAlso size <= 400 AndAlso drawn < 4000 Then
                drawn += 1
                Using font As New Font("Segoe UI", CSng(Math.Max(size * 0.75, 1)), FontStyle.Regular, GraphicsUnit.Pixel)
                    Dim state = g.Save()
                    g.TranslateTransform(p.X, p.Y)
                    If Math.Abs(note.Angle) > 0.01 Then g.RotateTransform(CSng(-note.Angle))
                    If isMarked Then
                        Dim box = g.MeasureString(note.Value, font)
                        g.FillRectangle(Brushes.Gold, 0, -box.Height, box.Width, box.Height)
                    End If
                    g.DrawString(note.Value, font, If(isMarked, Brushes.Black, Brushes.Gray), 0, CSng(-size * 1.15))
                    g.Restore(state)
                End Using
            ElseIf isMarked Then
                g.FillEllipse(Brushes.Gold, p.X - 6, p.Y - 6, 12, 12)
                g.DrawEllipse(Pens.DarkOrange, p.X - 6, p.Y - 6, 12, 12)
            ElseIf size >= 1.5 Then
                g.FillRectangle(Brushes.Silver, p.X, CSng(p.Y - size), CSng(Math.Min(size * note.Value.Length * 0.6, 4000)), CSng(Math.Max(size * 0.6, 1)))
            End If
        Next
        If picked IsNot Nothing Then
            Using pen As New Pen(Color.DarkOrange, 3)
                For Each curve In picked.Entity.Curves
                    DrawCurve(g, pen, curve)
                Next
            End Using
        End If
        If contour IsNot Nothing Then
            Using pen As New Pen(Color.DarkOrange, 2.2F)
                For Each curve In contour.Outline.Curves
                    DrawCurve(g, pen, curve)
                Next
            End Using
        End If
        If toolValue = SceneTool.Distance Then
            If pointA IsNot Nothing Then
                Dim finish = If(pointB, hover)
                If finish IsNot Nothing Then
                    Using pen As New Pen(Color.Crimson, 1.6F) With {.DashStyle = If(pointB Is Nothing, DashStyle.Dash, DashStyle.Solid)}
                        g.DrawLine(pen, ToScreen(pointA.X, pointA.Y), ToScreen(finish.X, finish.Y))
                    End Using
                    Dim length = Math.Sqrt((finish.X - pointA.X) ^ 2 + (finish.Y - pointA.Y) ^ 2)
                    Dim a = ToScreen(pointA.X, pointA.Y), b = ToScreen(finish.X, finish.Y)
                    Dim label = DxfSorter.DrawingScene.Number(length)
                    Dim box = g.MeasureString(label, Font)
                    Dim at As New PointF((a.X + b.X) / 2 + 8, (a.Y + b.Y) / 2 - box.Height - 4)
                    g.FillRectangle(Brushes.White, at.X - 2, at.Y - 1, box.Width + 4, box.Height + 2)
                    g.DrawString(label, Font, Brushes.Crimson, at)
                End If
                Marker(g, pointA, Color.Crimson)
                If pointB IsNot Nothing Then Marker(g, pointB, Color.Crimson)
            End If
            If hover IsNot Nothing AndAlso pointB Is Nothing AndAlso hover.Kind <> "vaba" Then Marker(g, hover, Color.SeaGreen)
        End If
    End Sub
End Class
