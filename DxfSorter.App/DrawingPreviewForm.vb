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
    ' 1.13.12 (2. etapp): võrdlus teise joonisega, PDF, pilt ja printimine.
    Private ReadOnly compareButton As New Button With {.Text = "Võrdle…", .AutoSize = True}
    Private ReadOnly pdfButton As New Button With {.Text = "PDF…", .AutoSize = True}
    Private ReadOnly imageButton As New Button With {.Text = "Pilt…", .AutoSize = True}
    Private ReadOnly printButton As New Button With {.Text = "Prindi…", .AutoSize = True}
    Private ReadOnly tipOutputs As New ToolTip()
    Private compareScene As DxfSorter.DrawingScene
    Private compareName As String
    Private difference As DxfSorter.SceneDifference

    Private Sub Guarded(what As String, action As Action)
        Try
            action()
        Catch ex As Exception When TypeOf ex Is System.IO.IOException OrElse TypeOf ex Is System.IO.InvalidDataException OrElse TypeOf ex Is NotSupportedException OrElse TypeOf ex Is UnauthorizedAccessException OrElse
                                   TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is System.ComponentModel.Win32Exception OrElse TypeOf ex Is System.Runtime.InteropServices.ExternalException
            resultBox.Text = what & " ebaõnnestus: " & ex.Message
        End Try
    End Sub

    Private Function CurrentSheet() As DxfSorter.PdfSheet
        Dim title = System.IO.Path.GetFileName(plan.SourcePath) & If(viewSource.Checked, "", " (puhastatud)")
        If difference IsNot Nothing Then title &= " ↔ " & compareName
        Return New DxfSorter.PdfSheet With {.Title = title, .Scene = CurrentScene(), .Hidden = hidden, .Difference = difference}
    End Function

    Private Sub ChooseCompare()
        If compareScene IsNot Nothing Then
            CompareWith(Nothing)
            Return
        End If
        Using dialog As New OpenFileDialog With {.Filter = UiMessage.DialogFilter("Joonised (DXF, DWG, GEO, IGES, SVG, PLT)|*.dxf;*.dwg;*.geo;*.igs;*.iges;*.svg;*.plt;*.hpgl"), .Title = UiMessage.DialogTitle("Vali joonis, millega võrrelda"), .InitialDirectory = System.IO.Path.GetDirectoryName(plan.SourcePath)}
            If dialog.ShowDialog(Me) = DialogResult.OK Then CompareWith(dialog.FileName)
        End Using
    End Sub

    ''' <summary>Võrdleb näidatavat joonist teise failiga (Nothing = lõpeta võrdlus).</summary>
    Friend Sub CompareWith(path As String)
        If path Is Nothing Then
            compareScene = Nothing : compareName = Nothing
            compareButton.Text = "Võrdle…"
            UpdateDifference()
            resultBox.Text = "Võrdlus lõpetatud."
            Return
        End If
        UseWaitCursor = True
        Try
            Dim note As String = Nothing
            compareScene = DxfSorter.DrawingCleaner.AnalyzeForViewing(path, note).Scene()
            compareName = System.IO.Path.GetFileName(path)
            compareButton.Text = "Lõpeta võrdlus"
            UpdateDifference()
            If note IsNot Nothing Then resultBox.Text &= Environment.NewLine & note
        Finally
            UseWaitCursor = False
        End Try
    End Sub

    Private Sub UpdateDifference()
        Dim scene = CurrentScene()
        difference = If(compareScene Is Nothing OrElse scene Is Nothing, Nothing, DxfSorter.DrawingCompare.Compare(scene, compareScene, hidden))
        canvas.SetDifference(difference)
        If difference IsNot Nothing Then resultBox.Text = "Võrdlus failiga " & compareName & Environment.NewLine & difference.Describe(scene.Units).Replace(" · ", Environment.NewLine)
    End Sub

    Private Sub SaveImage()
        Using dialog As New SaveFileDialog With {.Filter = UiMessage.DialogFilter("PNG pilt (*.png)|*.png"), .FileName = System.IO.Path.GetFileNameWithoutExtension(plan.SourcePath) & ".png", .InitialDirectory = System.IO.Path.GetDirectoryName(plan.SourcePath), .Title = UiMessage.DialogTitle("Salvesta pilt")}
            If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
            Using bitmap = canvas.RenderBitmap(2)
                bitmap.Save(dialog.FileName, System.Drawing.Imaging.ImageFormat.Png)
            End Using
            resultBox.Text = "Pilt salvestatud: " & dialog.FileName
        End Using
    End Sub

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
        Dim viewBlock As New TableLayoutPanel With {.AutoSize = True, .ColumnCount = 1, .Dock = DockStyle.Fill, .Margin = New Padding(0)}
        viewBlock.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        Dim outputs As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = True, .Dock = DockStyle.Fill, .Margin = New Padding(0, 4, 0, 0)}
        outputs.Controls.AddRange(New Control() {compareButton, pdfButton, imageButton, printButton})
        viewBlock.Controls.Add(views, 0, 0)
        viewBlock.Controls.Add(outputs, 0, 1)
        side.Controls.Add(viewBlock, 0, 1)
        tipOutputs.SetTipText(compareButton, "Vali teine DXF või DWG: ühised jooned hallid, ainult selles joonises punased, ainult teises rohelised.")
        tipOutputs.SetTipText(pdfButton, "Salvesta nähtav joonis PDF-iks (A4 või A3, mõõtkavas).")
        tipOutputs.SetTipText(imageButton, "Salvesta praegune vaade pildina (PNG).")
        AddHandler compareButton.Click, Sub() Guarded("Võrdlus", AddressOf ChooseCompare)
        AddHandler pdfButton.Click, Sub() Guarded("PDF-i salvestamine", Sub()
                                                                            Dim saved = ScenePrinter.SavePdf(Me, {CurrentSheet()}, System.IO.Path.GetFileNameWithoutExtension(plan.SourcePath) & ".pdf", System.IO.Path.GetDirectoryName(plan.SourcePath))
                                                                            If saved IsNot Nothing Then resultBox.Text = "PDF salvestatud: " & saved
                                                                        End Sub)
        AddHandler printButton.Click, Sub() Guarded("Printimine", Sub() ScenePrinter.Print(Me, {CurrentSheet()}, System.IO.Path.GetFileName(plan.SourcePath)))
        AddHandler imageButton.Click, Sub() Guarded("Pildi salvestamine", AddressOf SaveImage)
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
        tip.SetTipText(canvas, "Ratas suumib, parem või keskmine nupp nihutab, topeltklõps mahutab joonise.")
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
        UpdateDifference()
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
        ' 1.13.12: võrdlus iseendaga (algne vaade ↔ sama fail) ei tohi erinevusi anda; PDF, pilt ja prindileht peavad tekkima.
        CompareWith(plan.SourcePath)
        If difference Is Nothing OrElse Not difference.Same OrElse difference.Common.Count = 0 OrElse Not resultBox.Text.Contains("samad", StringComparison.Ordinal) Then Throw New System.IO.InvalidDataException("Joonise võrdlus iseendaga peab ütlema, et joonised on samad: " & resultBox.Text)
        Dim sheet = CurrentSheet()
        Dim pdf = DxfSorter.ScenePdf.Write({sheet})
        If pdf.Length < 200 OrElse pdf(0) <> AscW("%"c) OrElse pdf(1) <> AscW("P"c) Then Throw New System.IO.InvalidDataException("Vaataja PDF ei tekkinud.")
        CompareWith(Nothing)
        If difference IsNot Nothing OrElse compareButton.Text <> "Võrdle…" Then Throw New System.IO.InvalidDataException("Võrdluse lõpetamine peab tavalise vaate taastama.")
        Dim inked = Function(bitmap As Bitmap) As Integer
                        Dim count = 0
                        For y = 0 To bitmap.Height - 1 Step 3
                            For x = 0 To bitmap.Width - 1 Step 3
                                Dim pixel = bitmap.GetPixel(x, y)
                                If pixel.R < 200 OrElse pixel.G < 200 OrElse pixel.B < 200 Then count += 1
                            Next
                        Next
                        Return count
                    End Function
        Using picture = canvas.RenderBitmap(2)
            If picture.Width < canvas.ClientSize.Width * 2 OrElse inked(picture) = 0 Then Throw New System.IO.InvalidDataException("Vaate pilt peab sisaldama joonist.")
        End Using
        Using page As New Bitmap(842, 595), g = Graphics.FromImage(page)
            g.Clear(Color.White)
            g.PageUnit = GraphicsUnit.Millimeter
            Dim label = ScenePrinter.DrawSheet(g, CurrentSheet(), New RectangleF(10, 10, 842 * 25.4F / page.HorizontalResolution - 20, 595 * 25.4F / page.VerticalResolution - 20))
            If String.IsNullOrEmpty(label) OrElse inked(page) = 0 Then Throw New System.IO.InvalidDataException("Prindileht peab sisaldama joonist ja mõõtkava.")
        End Using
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
    ' 1.13.80 (DimensionForm): vaate valik kastiga, mõõdu lisamine kahe punktiga, mõõdu eemaldamine.
    Box
    AddDimension
    RemoveDimension
End Enum

Friend Class SceneCanvas
    Inherits Panel

    Private Structure Piece
        Public Curve As LaserCurve
        Public Layer As String
        Public Weight As Double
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
    ' 1.13.80: lisatavad mõõdud (DimensionForm). Punktid haaravad joone otsa, keskpunkti või keskkoha külge nagu mõõtmisel.
    Public Event BoxChosen(minX As Double, minY As Double, maxX As Double, maxY As Double)
    Public Event PointsChosen(x1 As Double, y1 As Double, x2 As Double, y2 As Double, atX As Double, atY As Double)
    Public Event RemoveAt(x As Double, y As Double, radius As Double)
    Private dimensionItems As IEnumerable(Of DxfSorter.AddedDimension)
    Private dimensionHeight As Double = 2.5
    Private boxStart As Point?, boxEnd As Point
    Private lastWorld As (X As Double, Y As Double)

    Public Sub SetDimensions(items As IEnumerable(Of DxfSorter.AddedDimension), height As Double)
        dimensionItems = items
        dimensionHeight = height
        Invalidate()
    End Sub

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
                pieces.Add(New Piece With {.Curve = curve, .Layer = entity.Layer, .Weight = entity.Weight, .MinX = box.MinX, .MinY = box.MinY, .MaxX = box.MaxX, .MaxY = box.MaxY})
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

    Private differenceValue As DxfSorter.SceneDifference

    ''' <summary>Võrdluse tulemus: ühised jooned hallid, ainult selles joonises punased, ainult teises rohelised (Nothing = tavaline vaade).</summary>
    Public Sub SetDifference(value As DxfSorter.SceneDifference)
        differenceValue = value
        Invalidate()
    End Sub

    ''' <summary>Praegune vaade pildina (factor = pikslite kordaja).</summary>
    Public Function RenderBitmap(factor As Integer) As Bitmap
        Dim bitmap As New Bitmap(Math.Max(1, ClientSize.Width * factor), Math.Max(1, ClientSize.Height * factor))
        Using g = Graphics.FromImage(bitmap)
            g.Clear(Color.White)
            g.ScaleTransform(factor, factor)
            PaintScene(g)
        End Using
        Return bitmap
    End Function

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
            If toolValue = SceneTool.Box Then
                boxStart = e.Location : boxEnd = e.Location
                Return
            End If
            Dim world = ToWorld(e.Location)
            ClickWorld(world.X, world.Y)
        End If
    End Sub

    Protected Overrides Sub OnMouseUp(e As MouseEventArgs)
        MyBase.OnMouseUp(e)
        If boxStart.HasValue AndAlso e.Button = MouseButtons.Left Then
            Dim a = ToWorld(boxStart.Value), b = ToWorld(e.Location)
            Dim wide = Math.Abs(e.X - boxStart.Value.X) > 6 AndAlso Math.Abs(e.Y - boxStart.Value.Y) > 6
            boxStart = Nothing
            Invalidate()
            If wide Then RaiseEvent BoxChosen(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y))
        End If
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
        ElseIf boxStart.HasValue Then
            boxEnd = e.Location
            Invalidate()
        ElseIf (toolValue = SceneTool.Distance OrElse toolValue = SceneTool.AddDimension) AndAlso sceneValue IsNot Nothing Then
            Dim world = ToWorld(e.Location)
            lastWorld = world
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
            Case SceneTool.AddDimension
                If pointA Is Nothing Then
                    pointA = sceneValue.Snap(x, y, radius, hiddenLayers)
                    RaiseEvent Measured(Me, "Klõpsa teine punkt.")
                ElseIf pointB Is Nothing Then
                    Dim second = sceneValue.Snap(x, y, radius, hiddenLayers)
                    If Math.Abs(second.X - pointA.X) + Math.Abs(second.Y - pointA.Y) > 0.000001 Then
                        pointB = second
                        RaiseEvent Measured(Me, "Klõpsa kohta, kuhu mõõdujoon tuleb.")
                    End If
                Else
                    Dim first = pointA, second = pointB
                    pointA = Nothing : pointB = Nothing : hover = Nothing
                    RaiseEvent PointsChosen(first.X, first.Y, second.X, second.Y, x, y)
                End If
            Case SceneTool.RemoveDimension
                RaiseEvent RemoveAt(x, y, radius)
            Case SceneTool.Box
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
        PaintScene(e.Graphics)
    End Sub

    Private Sub PaintScene(g As Graphics)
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
        If differenceValue IsNot Nothing Then
            Using same As New Pen(Color.FromArgb(165, 170, 178), 1.0F), removed As New Pen(Color.FromArgb(215, 25, 25), 2.2F), added As New Pen(Color.FromArgb(0, 150, 60), 2.2F)
                For Each curve In differenceValue.Common : DrawCurve(g, same, curve) : Next
                For Each curve In differenceValue.OnlyFirst : DrawCurve(g, removed, curve) : Next
                For Each curve In differenceValue.OnlySecond : DrawCurve(g, added, curve) : Next
            End Using
        Else
            Dim heaviest = If(shown.Count = 0, 0.0, shown.Max(Function(p) p.Weight))
            Using pen As New Pen(If(heaviest > 0, Color.FromArgb(40, 44, 52), Color.FromArgb(0, 103, 192)), 1.3F)
                For Each piece In shown
                    ' PDF: joone jämedus näha, et kontuur eristuks mõõdujoontest.
                    If heaviest > 0 Then pen.Width = If(piece.Weight >= heaviest * 0.75, 1.9F, 0.9F)
                    If piece.MaxX < topLeft.X OrElse piece.MinX > bottomRight.X OrElse piece.MaxY < bottomRight.Y OrElse piece.MinY > topLeft.Y Then Continue For
                    DrawCurve(g, pen, piece.Curve)
                Next
            End Using
        End If
        ' Tekstid (algne joonis): loetavas suuruses, muidu väike märk.
        Dim drawn = 0
        For Each note In sceneValue.Texts
            If note.Outlined Then Continue For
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
                    If note.Centered Then
                        Dim whole = g.MeasureString(note.Value, font)
                        g.TranslateTransform(-whole.Width / 2, CSng(size / 2))
                    End If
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
        If dimensionItems IsNot Nothing Then
            Using pen As New Pen(Color.FromArgb(0, 80, 210), 1.3F), brush As New SolidBrush(Color.FromArgb(0, 80, 210))
                For Each item In dimensionItems
                    If Not item.Chosen Then Continue For
                    Dim strokes = DxfSorter.AutoDimensions.Draw(item, dimensionHeight)
                    For Each line In strokes.Lines
                        g.DrawLine(pen, ToScreen(line.X1, line.Y1), ToScreen(line.X2, line.Y2))
                    Next
                    For Each arrow In strokes.Arrows
                        g.FillPolygon(brush, New PointF() {ToScreen(arrow.X1, arrow.Y1), ToScreen(arrow.X2, arrow.Y2), ToScreen(arrow.X3, arrow.Y3)})
                    Next
                Next
            End Using
        End If
        If boxStart.HasValue Then
            Dim area = Rectangle.FromLTRB(Math.Min(boxStart.Value.X, boxEnd.X), Math.Min(boxStart.Value.Y, boxEnd.Y), Math.Max(boxStart.Value.X, boxEnd.X), Math.Max(boxStart.Value.Y, boxEnd.Y))
            Using brush As New SolidBrush(Color.FromArgb(28, 0, 80, 210)), pen As New Pen(Color.FromArgb(0, 80, 210), 1.4F) With {.DashStyle = DashStyle.Dash}
                g.FillRectangle(brush, area)
                g.DrawRectangle(pen, area)
            End Using
        End If
        If toolValue = SceneTool.AddDimension Then
            If pointA IsNot Nothing Then Marker(g, pointA, Color.Crimson)
            If pointB IsNot Nothing Then
                Marker(g, pointB, Color.Crimson)
                Using pen As New Pen(Color.Crimson, 1.2F) With {.DashStyle = DashStyle.Dash}
                    g.DrawLine(pen, ToScreen(pointA.X, pointA.Y), ToScreen(pointB.X, pointB.Y))
                    g.DrawLine(pen, ToScreen((pointA.X + pointB.X) / 2, (pointA.Y + pointB.Y) / 2), ToScreen(lastWorld.X, lastWorld.Y))
                End Using
            ElseIf hover IsNot Nothing AndAlso hover.Kind <> "vaba" Then
                Marker(g, hover, Color.SeaGreen)
            End If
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
