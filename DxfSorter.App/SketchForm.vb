Imports System.Collections.Generic
Imports System.Drawing
Imports System.Globalization
Imports System.IO
Imports System.Linq
Imports System.Threading.Tasks
Imports System.Windows.Forms
Imports DxfSorter.Bending

''' <summary>
''' 1.22.0 (kasutaja 23.12.2026: "tee juurde joonestuse osa … laen joonise sisse ja saan nurgad määrata … peab olema ka võimalus 2D
''' joonistada ise ja siis vajutan nuppu, teeb 3D … eesmärk, et oleks hästi lihtne"): tööülesanne Joonestus põhiaknas.
''' Lahtilaotus pealtvaates: plaat või oma kontuur, paindejooned, avad ja iga paindejoonte ristumiskoha nurga töötlus
''' (ei muuda, sälk, ruut, ümar auk, kinnine nurk). Paremal 3D-eelvaade; "Edasi Painutusse" salvestab laotuse paindejoonte
''' kihiga DXF-ina ja avab selle Painutuses nagu iga teise joonise.
''' </summary>
Friend NotInheritable Class SketchForm
    Inherits Form

    ''' <summary>Laotus on salvestatud (ajutine DXF): põhiaken avab selle Painutuses.</summary>
    Public Event OpenInBending(fileName As String)
    ''' <summary>Painutusse saadetud 2D/3D detaili materjal; "" laotuse režiimis, kus materjali ei valita.</summary>
    Friend Property SentMaterial As String = ""

    Private sketch As New FlatSketch
    Private built As SketchResult
    ' 1.23.0: teine režiim samas sakis – üldine 2D/3D joonestus (CadWorkspace, CADability tuum). Lahtilaotuse vaade jääb nagu oli.
    Private ReadOnly flatModeButton As New RadioButton With {.Text = "Lahtilaotus", .Appearance = Appearance.Button, .AutoSize = True, .Checked = True}
    ' 1.25.0: 2D joonis (paigutus nagu tavalises 2D joonestusprogrammis) ja 3D mudel on sama CadWorkspace kaks vaadet.
    Private ReadOnly draftModeButton As New RadioButton With {.Text = "2D joonis", .Appearance = Appearance.Button, .AutoSize = True}
    Private ReadOnly cadModeButton As New RadioButton With {.Text = "3D mudel", .Appearance = Appearance.Button, .AutoSize = True}
    Private ReadOnly cadView As New CadWorkspace With {.Visible = False}
    Private flatLayout As Control
    Private ReadOnly canvas As New SketchCanvas With {.Dock = DockStyle.Fill}
    Private ReadOnly preview As New Bend3DCanvas With {.Dock = DockStyle.Fill}
    Private ReadOnly nameBox As New TextBox With {.Width = 170, .AccessibleName = "Detaili nimi"}
    Private ReadOnly thicknessBox As New NumericUpDown With {.Minimum = 0.3D, .Maximum = 40, .DecimalPlaces = 2, .Increment = 0.5D, .Value = 2, .Width = 80, .AccessibleName = "Paksus millimeetrites"}
    Private ReadOnly newButton As New Button With {.Text = "Uus plaat…", .AutoSize = True}
    Private ReadOnly openButton As New Button With {.Text = "Ava joonis…", .AutoSize = True}
    Private ReadOnly pickTool As New RadioButton With {.Text = "Vali", .Appearance = Appearance.Button, .AutoSize = True, .Checked = True}
    Private ReadOnly outlineTool As New RadioButton With {.Text = "Kontuur", .Appearance = Appearance.Button, .AutoSize = True}
    Private ReadOnly bendTool As New RadioButton With {.Text = "Paindejoon", .Appearance = Appearance.Button, .AutoSize = True}
    Private ReadOnly holeTool As New RadioButton With {.Text = "Auk", .Appearance = Appearance.Button, .AutoSize = True}
    Private ReadOnly toolHint As New Label With {.AutoSize = True, .Tag = "muted", .MaximumSize = New Size(300, 0)}
    Private ReadOnly chosenLabel As New Label With {.AutoSize = True, .MaximumSize = New Size(300, 0), .Text = "Midagi ei ole valitud."}
    Private ReadOnly angleLabel As New Label With {.Text = "Nurk (°):", .AutoSize = True, .Margin = New Padding(3, 7, 3, 0)}
    Private ReadOnly angleBox As New NumericUpDown With {.Minimum = 1, .Maximum = 179, .DecimalPlaces = 1, .Value = 90, .Width = 70, .AccessibleName = "Painde nurk"}
    Private ReadOnly directionBox As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = 80, .AccessibleName = "Painde suund"}
    Private ReadOnly radiusLabel As New Label With {.Text = "Sise-R (0 = tööriistast):", .AutoSize = True, .Margin = New Padding(3, 7, 3, 0)}
    Private ReadOnly radiusBox As New NumericUpDown With {.Minimum = 0, .Maximum = 100, .DecimalPlaces = 2, .Increment = 0.5D, .Width = 70, .AccessibleName = "Painde siseraadius"}
    Private ReadOnly placeLabel As New Label With {.Text = "Asukoht (mm):", .AutoSize = True, .Margin = New Padding(3, 7, 3, 0)}
    Private ReadOnly placeBox As New NumericUpDown With {.Minimum = -100000, .Maximum = 100000, .DecimalPlaces = 2, .Width = 90, .AccessibleName = "Paindejoone asukoht"}
    Private ReadOnly diameterLabel As New Label With {.Text = "Ava Ø (mm):", .AutoSize = True, .Margin = New Padding(3, 7, 3, 0)}
    Private ReadOnly diameterBox As New NumericUpDown With {.Minimum = 0.5D, .Maximum = 2000, .DecimalPlaces = 2, .Value = 10, .Width = 80, .AccessibleName = "Ava läbimõõt"}
    Private ReadOnly holeXLabel As New Label With {.Text = "X:", .AutoSize = True, .Margin = New Padding(3, 7, 3, 0)}
    Private ReadOnly holeXBox As New NumericUpDown With {.Minimum = -100000, .Maximum = 100000, .DecimalPlaces = 2, .Width = 80, .AccessibleName = "Ava keskkoha X"}
    Private ReadOnly holeYLabel As New Label With {.Text = "Y:", .AutoSize = True, .Margin = New Padding(3, 7, 3, 0)}
    Private ReadOnly holeYBox As New NumericUpDown With {.Minimum = -100000, .Maximum = 100000, .DecimalPlaces = 2, .Width = 80, .AccessibleName = "Ava keskkoha Y"}
    Private ReadOnly reliefLabel As New Label With {.Text = "Nurga leevendus:", .AutoSize = True, .Margin = New Padding(3, 7, 3, 0)}
    Private ReadOnly reliefBox As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = 200, .AccessibleName = "Nurga leevendus"}
    Private ReadOnly sizeLabel As New Label With {.Text = "Suurus (mm):", .AutoSize = True, .Margin = New Padding(3, 7, 3, 0)}
    Private ReadOnly sizeBox As New NumericUpDown With {.Minimum = 0, .Maximum = 500, .DecimalPlaces = 2, .Increment = 0.5D, .Width = 80, .AccessibleName = "Leevenduse suurus"}
    Private ReadOnly allCornersButton As New Button With {.Text = "Sama kõigile nurkadele", .AutoSize = True}
    Private ReadOnly deleteButton As New Button With {.Text = "Kustuta valitud", .AutoSize = True}
    Private ReadOnly bendingButton As New Button With {.Text = "Edasi Painutusse", .AutoSize = True, .Tag = "primary"}
    Private ReadOnly saveButton As New Button With {.Text = "Salvesta DXF…", .AutoSize = True}
    Private ReadOnly fitButton As New Button With {.Text = "Mahuta", .AutoSize = True}
    Private ReadOnly message As New Label With {.AutoSize = True, .Tag = "muted", .MaximumSize = New Size(1200, 0), .Margin = New Padding(3, 6, 3, 3)}
    Private ReadOnly previewTimer As New Timer With {.Interval = 350}
    Private filling As Boolean
    Private previewRun As Integer

    Private Shared ReadOnly ReliefNames As String() = {"Ei muuda", "Ainult sälk", "Ruut", "Ümar auk", "Kinnine nurk (nagu Boostis)"}

    Public Sub New()
        AppTheme.Initialize(Me)
        Text = "Joonestus"
        StartPosition = FormStartPosition.CenterParent
        Size = New Size(1320, 840)
        MinimumSize = New Size(900, 580)
        directionBox.Items.AddRange(New Object() {DxfSorter.UiText.Translate("Üles"), DxfSorter.UiText.Translate("Alla")})
        directionBox.SelectedIndex = 0
        reliefBox.Items.AddRange(ReliefNames.Select(Function(name) DirectCast(DxfSorter.UiText.Translate(name), Object)).ToArray())
        reliefBox.SelectedIndex = 0

        Dim layout As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 3, .RowCount = 3, .Padding = New Padding(10)}
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.Absolute, 330))
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 58))
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 42))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        Dim header = AppTheme.Header("Joonestus", "Joonista lahtilaotus pealtvaates või ava joonis: lisa paindejooned ja avad, vali nurkadele leevendus ja mine edasi Painutusse.")
        layout.Controls.Add(header, 0, 0)
        layout.SetColumnSpan(header, 3)

        ' Vasak veerg: omadused keritavas osas, tulemuse nupud all alati näha (ka madalas aknas).
        Dim side As New TableLayoutPanel With {.Dock = DockStyle.Top, .ColumnCount = 1, .RowCount = 13, .AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink}
        side.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        For i = 0 To 12
            side.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        Next
        side.Controls.Add(Heading("Detail"), 0, 0)
        side.Controls.Add(Flow(newButton, openButton), 0, 1)
        side.Controls.Add(Flow(New Label With {.Text = "Nimi:", .AutoSize = True, .Margin = New Padding(3, 7, 3, 0)}, nameBox), 0, 2)
        side.Controls.Add(Flow(New Label With {.Text = "Paksus (mm):", .AutoSize = True, .Margin = New Padding(3, 7, 3, 0)}, thicknessBox), 0, 3)
        side.Controls.Add(Heading("Tööriist"), 0, 4)
        side.Controls.Add(Flow(pickTool, outlineTool, bendTool, holeTool), 0, 5)
        side.Controls.Add(toolHint, 0, 6)
        side.Controls.Add(Heading("Valitud"), 0, 7)
        side.Controls.Add(chosenLabel, 0, 8)
        side.Controls.Add(Flow(angleLabel, angleBox, directionBox), 0, 9)
        side.Controls.Add(Flow(radiusLabel, radiusBox, placeLabel, placeBox), 0, 10)
        side.Controls.Add(Flow(diameterLabel, diameterBox, holeXLabel, holeXBox, holeYLabel, holeYBox), 0, 11)
        side.Controls.Add(Flow(reliefLabel, reliefBox, sizeLabel, sizeBox, allCornersButton, deleteButton), 0, 12)
        Dim sideScroll As New Panel With {.Dock = DockStyle.Fill, .AutoScroll = True, .Margin = Padding.Empty}
        sideScroll.Controls.Add(side)
        Dim sideHost As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 3, .Padding = New Padding(0, 0, 10, 0), .Margin = Padding.Empty}
        sideHost.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        sideHost.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        sideHost.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        sideHost.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        sideHost.Controls.Add(sideScroll, 0, 0)
        sideHost.Controls.Add(Heading("Tulemus"), 0, 1)
        sideHost.Controls.Add(Flow(bendingButton, saveButton, fitButton), 0, 2)
        layout.Controls.Add(sideHost, 0, 1)

        Dim drawArea As New Panel With {.Dock = DockStyle.Fill, .Margin = New Padding(0, 0, 8, 0), .BorderStyle = BorderStyle.FixedSingle}
        drawArea.Controls.Add(canvas)
        layout.Controls.Add(drawArea, 1, 1)
        Dim solidArea As New Panel With {.Dock = DockStyle.Fill, .Margin = Padding.Empty, .BorderStyle = BorderStyle.FixedSingle}
        ' 3D-vaate tööriistad (Mõõda, Lõige) on eelvaate kohal omal real, mitte pildi peal.
        Dim solidTools As New FlowLayoutPanel With {.Dock = DockStyle.Top, .AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .WrapContents = False,
            .Padding = New Padding(4, 2, 4, 2)}
        solidTools.Controls.Add(New Label With {.Text = "3D-eelvaade", .AutoSize = True, .Font = New Font(Font, FontStyle.Bold), .Margin = New Padding(3, 8, 3, 0)})
        preview.DockTools(solidTools)
        solidArea.Controls.Add(preview)
        solidArea.Controls.Add(solidTools)
        layout.Controls.Add(solidArea, 2, 1)
        layout.Controls.Add(message, 0, 2)
        layout.SetColumnSpan(message, 3)
        Controls.Add(layout)
        flatLayout = layout
        Dim modeBar As New FlowLayoutPanel With {.Dock = DockStyle.Top, .AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .WrapContents = False,
            .Padding = New Padding(10, 6, 10, 0)}
        ' 1.32.0 (kasutaja 24.12.2026: "siin seda osa ei ole ka vaja"): lahtilaotuse režiim on peidus. See avaneb ainult varuna, kui
        ' 2D/3D aken selles arvutis ei käivitu (ShowMode).
        flatModeButton.Visible = False
        flatLayout.Visible = False
        modeBar.Controls.Add(flatModeButton)
        modeBar.Controls.Add(draftModeButton)
        modeBar.Controls.Add(cadModeButton)
        Controls.Add(cadView)
        Controls.Add(modeBar)
        cadView.BentStepSource = AddressOf WriteBentStep
        AddHandler cadView.OpenInBending, Sub(fileName)
                                              SentMaterial = cadView.StockMaterial
                                              Try
                                                  RaiseEvent OpenInBending(fileName)
                                              Finally
                                                  SentMaterial = ""
                                              End Try
                                          End Sub
        AddHandler cadView.OpenFlat, Sub(fileName) OpenFromBending(New SketchHandover With {.FileName = fileName, .Flat = True})
        AddHandler cadView.WantsSolidStyle, Sub() If cadModeButton.Checked Then ShowMode() Else cadModeButton.Checked = True
        AddHandler cadView.WantsDraftStyle, Sub() If draftModeButton.Checked Then ShowMode() Else draftModeButton.Checked = True
        ' Raadionupud teatavad muutusest kaks korda (üks välja, teine sisse): vaade vahetatakse sisse lülitatud nupu peale.
        AddHandler flatModeButton.CheckedChanged, Sub() If flatModeButton.Checked Then ShowMode()
        AddHandler draftModeButton.CheckedChanged, Sub() If draftModeButton.Checked Then ShowMode()
        AddHandler cadModeButton.CheckedChanged, Sub() If cadModeButton.Checked Then ShowMode()
        ' Kasutaja enda valik (mitte faili avamine): 3D-s tehakse joonisest kohe detail, 2D-s tuleb joonis tagasi.
        AddHandler draftModeButton.Click, Sub() cadView.ModePicked()
        AddHandler cadModeButton.Click, Sub() cadView.ModePicked()

        AddHandler VisibleChanged, Sub()
                                       If Not Visible OrElse Not flatModeButton.Checked OrElse flatModeButton.Visible Then Return
                                       If IsHandleCreated Then BeginInvoke(Sub() If flatModeButton.Checked AndAlso Not flatModeButton.Visible Then draftModeButton.Checked = True)
                                   End Sub
        AddHandler newButton.Click, Sub() NewPlate()
        AddHandler openButton.Click, Sub() ChooseDrawing()
        AddHandler nameBox.TextChanged, Sub() If Not filling Then sketch.Name = nameBox.Text.Trim()
        AddHandler thicknessBox.ValueChanged, Sub()
                                                  If filling Then Return
                                                  sketch.Thickness = CDbl(thicknessBox.Value)
                                                  Rebuild()
                                              End Sub
        For Each choice In {(pickTool, SketchCanvas.SketchTool.Pick), (outlineTool, SketchCanvas.SketchTool.Outline), (bendTool, SketchCanvas.SketchTool.Bend), (holeTool, SketchCanvas.SketchTool.Hole)}
            Dim button = choice.Item1, tool = choice.Item2
            AddHandler button.CheckedChanged, Sub()
                                                  If Not button.Checked Then Return
                                                  canvas.CancelDrawing()
                                                  canvas.Tool = tool
                                                  ShowToolHint()
                                              End Sub
        Next
        AddHandler canvas.Edited, Sub() Rebuild()
        AddHandler canvas.SelectionChanged, Sub() ShowSelection()
        AddHandler canvas.DeleteRequested, Sub() DeleteChosen()
        AddHandler deleteButton.Click, Sub() DeleteChosen()
        AddHandler fitButton.Click, Sub() canvas.Fit()
        For Each box In {angleBox, radiusBox, placeBox, diameterBox, holeXBox, holeYBox, sizeBox}
            AddHandler box.ValueChanged, Sub() ApplyValues()
        Next
        AddHandler directionBox.SelectedIndexChanged, Sub() ApplyValues()
        AddHandler reliefBox.SelectedIndexChanged, Sub() ApplyRelief()
        AddHandler allCornersButton.Click, Sub() ApplyToAllCorners()
        AddHandler bendingButton.Click, Sub() SendToBending()
        AddHandler saveButton.Click, Sub() SaveDrawing()
        AddHandler previewTimer.Tick, Async Sub()
                                          previewTimer.Stop()
                                          Await ShowPreviewAsync()
                                      End Sub
        FileDrop.Enable(Me, {".dxf", ".dwg", ".geo", ".igs", ".iges", ".svg", ".plt", ".hpgl"}, Sub(names) LoadDrawing(names(0)))
        sketch.SetRectangle(300, 200)
        nameBox.Text = sketch.Name
        ShowToolHint()
        AppTheme.Apply(Me)
        AddHandler Shown, Sub()
                              Rebuild(fitView:=True)
                              ShowSelection()
                          End Sub
    End Sub

    ''' <summary>Põhiakna sees nagu Mõõdumeister ja Painutus.</summary>
    Public Sub UseEmbedded()
        WindowState = FormWindowState.Normal
        TopLevel = False
        FormBorderStyle = FormBorderStyle.None
        Dock = DockStyle.Fill
        MinimumSize = Size.Empty
        For Each strip In Controls.OfType(Of StatusStrip)().ToList()
            strip.Visible = False
        Next
    End Sub

    Private Shared Function Heading(text As String) As Label
        Return New Label With {.Text = text, .AutoSize = True, .Font = New Font("Segoe UI", 10, FontStyle.Bold), .Margin = New Padding(0, 10, 0, 2)}
    End Function

    Private Shared Function Flow(ParamArray children As Control()) As FlowLayoutPanel
        Dim panel As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = True, .Dock = DockStyle.Fill, .Margin = New Padding(0)}
        panel.Controls.AddRange(children)
        Return panel
    End Function

    Private Shared Function Fmt(value As Double) As String
        Return value.ToString("0.##", CultureInfo.CurrentCulture)
    End Function

    Private Sub ShowToolHint()
        Select Case canvas.Tool
            Case SketchCanvas.SketchTool.Outline
                toolHint.Text = "Klõpsa kontuuri nurgad järjest; topeltklõps, Enter või klõps esimesel punktil sulgeb. Tagasilüke võtab viimase punkti, Esc katkestab."
            Case SketchCanvas.SketchTool.Bend
                toolHint.Text = "Klõpsa detailil: paindejoon tuleb lähima serva suunas üle kogu detaili. Lohistades saad joone punktist punkti."
            Case SketchCanvas.SketchTool.Hole
                toolHint.Text = "Klõpsa ava keskkoht. Läbimõõtu ja asukohta saad muuta all."
            Case Else
                toolHint.Text = "Klõpsa paindejoonel, aval või nurga rombil. Paindejoont ja ava saab lohistada; Delete kustutab. Rullik suumib, parem nupp nihutab."
        End Select
    End Sub

    ' ---- joonis ----

    Private Sub NewPlate()
        Using dialog As New Form With {.Text = "Uus plaat", .FormBorderStyle = FormBorderStyle.FixedDialog, .MaximizeBox = False, .MinimizeBox = False, .ShowInTaskbar = False,
                                       .StartPosition = FormStartPosition.CenterParent, .AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .Padding = New Padding(12)}
            AppTheme.Initialize(dialog)
            Dim box = sketch.Bounds()
            Dim widthBox As New NumericUpDown With {.Minimum = 1, .Maximum = 20000, .DecimalPlaces = 2, .Width = 100, .Value = CDec(Math.Max(1, Math.Min(20000, If(box.MaxX > box.MinX, box.MaxX - box.MinX, 300)))), .AccessibleName = "Plaadi laius"}
            Dim heightBox As New NumericUpDown With {.Minimum = 1, .Maximum = 20000, .DecimalPlaces = 2, .Width = 100, .Value = CDec(Math.Max(1, Math.Min(20000, If(box.MaxY > box.MinY, box.MaxY - box.MinY, 200)))), .AccessibleName = "Plaadi kõrgus"}
            Dim accept As New Button With {.Text = "Tee plaat", .AutoSize = True, .DialogResult = DialogResult.OK, .Tag = "primary"}
            Dim cancel As New Button With {.Text = "Loobu", .AutoSize = True, .DialogResult = DialogResult.Cancel}
            Dim rows As New TableLayoutPanel With {.AutoSize = True, .ColumnCount = 2, .RowCount = 4}
            rows.Controls.Add(New Label With {.Text = "Lahtilaotuse laius (mm):", .AutoSize = True, .Margin = New Padding(3, 7, 3, 0)}, 0, 0)
            rows.Controls.Add(widthBox, 1, 0)
            rows.Controls.Add(New Label With {.Text = "Lahtilaotuse kõrgus (mm):", .AutoSize = True, .Margin = New Padding(3, 7, 3, 0)}, 0, 1)
            rows.Controls.Add(heightBox, 1, 1)
            Dim note As New Label With {.Text = "Praegune joonis (painded, avad) asendatakse uue plaadiga.", .AutoSize = True, .Tag = "muted", .Margin = New Padding(3, 8, 3, 8)}
            rows.Controls.Add(note, 0, 2)
            rows.SetColumnSpan(note, 2)
            Dim buttons = Flow(accept, cancel)
            rows.Controls.Add(buttons, 0, 3)
            rows.SetColumnSpan(buttons, 2)
            dialog.Controls.Add(rows)
            dialog.AcceptButton = accept
            dialog.CancelButton = cancel
            AppTheme.Apply(dialog, showStatus:=False)
            If dialog.ShowDialog(FindForm()) <> DialogResult.OK Then Return
            Dim fresh As New FlatSketch With {.Name = If(nameBox.Text.Trim() = "", "detail", nameBox.Text.Trim()), .Thickness = CDbl(thicknessBox.Value)}
            fresh.SetRectangle(CDbl(widthBox.Value), CDbl(heightBox.Value))
            SetSketch(fresh)
        End Using
    End Sub

    Private Sub ChooseDrawing()
        Using dialog As New OpenFileDialog With {.Title = UiMessage.DialogTitle("Ava lahtilaotuse joonis"), .Filter = UiMessage.DialogFilter("Joonised (DXF, DWG, GEO, IGES, SVG, PLT)|*.dxf;*.dwg;*.geo;*.igs;*.iges;*.svg;*.plt;*.hpgl")}
            If dialog.ShowDialog(FindForm()) = DialogResult.OK Then LoadDrawing(dialog.FileName)
        End Using
    End Sub

    ''' <summary>Laeb joonise muutmiseks (laotus paindejoontega või ainult kontuur).</summary>
    Friend Sub LoadDrawing(fileName As String)
        Try
            Cursor = Cursors.WaitCursor
            Dim note As String = Nothing
            Dim loaded = FlatSketch.FromFile(DxfSorter.ForeignDrawing.AsDxf(fileName, note))
            ForeignNotice.Tell(Me, fileName, note)
            SetSketch(loaded)
            message.Text = "Joonis avatud: " & Path.GetFileName(fileName) & " – paindejooni " & loaded.Bends.Count.ToString(CultureInfo.CurrentCulture) & ", nurki " &
                loaded.Corners.Count.ToString(CultureInfo.CurrentCulture) & ". Nurgad on muutmata: vali nurga romb ja määra leevendus."
        Catch ex As InvalidDataException
            Diagnostics.EventInfo("Joonestus: joonist ei avatud", ex.Message, fileName, "rejected_input")
            UiMessage.Show(Me, ex.Message, "Joonestus", MessageBoxButtons.OK, MessageBoxIcon.Information)
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "Joonestus: joonise avamine", ex, fileName)
        Finally
            Cursor = Cursors.Default
        End Try
    End Sub

    Private Sub SetSketch(value As FlatSketch)
        sketch = value
        filling = True
        Try
            nameBox.Text = sketch.Name
            thicknessBox.Value = CDec(Math.Max(CDbl(thicknessBox.Minimum), Math.Min(CDbl(thicknessBox.Maximum), sketch.Thickness)))
            sketch.Thickness = CDbl(thicknessBox.Value)
        Finally
            filling = False
        End Try
        canvas.SelectedBend = Nothing : canvas.SelectedHole = Nothing : canvas.SelectedCorner = Nothing
        Rebuild(fitView:=True)
        ShowSelection()
    End Sub

    ''' <summary>Arvutab nurgad ja lõikekontuuri uuesti ning tellib 3D-eelvaate.</summary>
    Private Sub Rebuild(Optional fitView As Boolean = False)
        sketch.RefreshCorners()
        built = sketch.Build()
        canvas.SetSketch(sketch, built, fitView)
        Dim lines As New List(Of String)
        If built.Problem <> "" Then
            lines.Add(built.Problem)
        Else
            Dim box = sketch.Bounds()
            Dim openings = sketch.Holes.Count + sketch.Cutouts.Count
            lines.Add("Lahtilaotus: " & Fmt(box.MaxX - box.MinX) & " × " & Fmt(box.MaxY - box.MinY) & " mm" &
                      If(openings > 0, ", avasid " & openings.ToString(CultureInfo.CurrentCulture), "") & ". Paindeid " & built.Marks.Count.ToString(CultureInfo.CurrentCulture) & ", nurki " & sketch.Corners.Count.ToString(CultureInfo.CurrentCulture) & ".")
            lines.AddRange(built.Notes)
        End If
        message.Text = String.Join(" ", lines)
        bendingButton.Enabled = built.Problem = "" AndAlso built.Marks.Count > 0
        saveButton.Enabled = built.Problem = ""
        previewTimer.Stop()
        previewTimer.Start()
    End Sub

    Private Async Function ShowPreviewAsync() As Task
        previewRun += 1
        Dim run = previewRun
        Dim source = built
        Dim thickness = sketch.Thickness
        If source Is Nothing OrElse source.Problem <> "" OrElse source.Blank Is Nothing Then
            preview.SetEmptyMessage(DxfSorter.UiText.Translate("3D-eelvaade tekib, kui kontuur on korras."))
            preview.Display(New List(Of MeshQuad))
            Return
        End If
        If source.Marks.Count = 0 Then
            preview.SetEmptyMessage(DxfSorter.UiText.Translate("Lisa paindejoon: 3D-eelvaade näitab painutatud detaili."))
            preview.Display(New List(Of MeshQuad))
            Return
        End If
        Try
            Dim quads = Await Task.Run(Function() BentMeshPreview.Quads(BentModelBuilder.Build(source.Blank.Contour, source.Blank.Holes, source.Marks, thickness, source.Blank.Cutouts)))
            If run <> previewRun OrElse IsDisposed Then Return
            preview.SetEmptyMessage(Nothing)
            preview.Display(quads)
        Catch ex As Exception When TypeOf ex Is InvalidDataException OrElse TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is ArgumentException
            If run <> previewRun OrElse IsDisposed Then Return
            preview.SetEmptyMessage(DxfSorter.UiText.Translate("3D-eelvaadet ei saanud teha: " & ex.Message))
            preview.Display(New List(Of MeshQuad))
        End Try
    End Function

    ' ---- valik ja omadused ----

    Private Sub ShowSelection()
        Dim bend = canvas.SelectedBend, hole = canvas.SelectedHole, corner = canvas.SelectedCorner
        filling = True
        Try
            For Each item In New Control() {angleLabel, angleBox, directionBox, radiusLabel, radiusBox}
                item.Visible = bend IsNot Nothing
            Next
            Dim straight = bend IsNot Nothing AndAlso (Math.Abs(bend.X2 - bend.X1) < 0.001 OrElse Math.Abs(bend.Y2 - bend.Y1) < 0.001)
            placeLabel.Visible = straight : placeBox.Visible = straight
            For Each item In New Control() {diameterLabel, diameterBox}
                item.Visible = hole IsNot Nothing OrElse canvas.Tool = SketchCanvas.SketchTool.Hole
            Next
            For Each item In New Control() {holeXLabel, holeXBox, holeYLabel, holeYBox}
                item.Visible = hole IsNot Nothing
            Next
            For Each item In New Control() {reliefLabel, reliefBox, allCornersButton}
                item.Visible = corner IsNot Nothing
            Next
            sizeLabel.Visible = corner IsNot Nothing AndAlso corner.Relief >= SketchRelief.Square
            sizeBox.Visible = sizeLabel.Visible
            deleteButton.Visible = bend IsNot Nothing OrElse hole IsNot Nothing
            If bend IsNot Nothing Then
                Dim index = sketch.Bends.IndexOf(bend) + 1
                chosenLabel.Text = "Paindejoon P" & index.ToString(CultureInfo.CurrentCulture) & ", pikkus " & Fmt(Math.Sqrt((bend.X2 - bend.X1) ^ 2 + (bend.Y2 - bend.Y1) ^ 2)) & " mm."
                angleBox.Value = CDec(Math.Max(1, Math.Min(179, bend.Angle)))
                directionBox.SelectedIndex = If(bend.Up, 0, 1)
                radiusBox.Value = CDec(If(Double.IsNaN(bend.Radius), 0, Math.Max(0, Math.Min(100, bend.Radius))))
                If straight Then
                    Dim upright = Math.Abs(bend.X2 - bend.X1) < 0.001
                    placeLabel.Text = If(upright, "Asukoht X (mm):", "Asukoht Y (mm):")
                    placeBox.Value = CDec(Math.Max(-100000, Math.Min(100000, If(upright, bend.X1, bend.Y1))))
                End If
            ElseIf hole IsNot Nothing Then
                chosenLabel.Text = "Ümar ava."
                diameterBox.Value = CDec(Math.Max(0.5, Math.Min(2000, hole.Diameter)))
                holeXBox.Value = CDec(hole.X) : holeYBox.Value = CDec(hole.Y)
            ElseIf corner IsNot Nothing Then
                chosenLabel.Text = "Nurk kohas X " & Fmt(corner.X) & ", Y " & Fmt(corner.Y) & " (paindejoonte ristumiskoht)."
                reliefBox.SelectedIndex = CInt(corner.Relief)
                ShowCornerSize(corner)
            Else
                chosenLabel.Text = If(sketch.Corners.Count > 0, "Midagi ei ole valitud. Nurga leevenduse määramiseks klõpsa nurga rombil.", "Midagi ei ole valitud.")
            End If
        Finally
            filling = False
        End Try
    End Sub

    Private Sub ShowCornerSize(corner As SketchCorner)
        sizeLabel.Text = If(corner.Relief = SketchRelief.Square, "Ruudu külg (mm):", If(corner.Relief = SketchRelief.Round, "Augu läbimõõt (mm):", "Tipu raadius (mm):"))
        Dim size = If(corner.Size > 0, corner.Size, sketch.DefaultSize(corner))
        sizeBox.Value = CDec(Math.Max(0, Math.Min(500, size)))
    End Sub

    Private Sub ApplyValues()
        If filling Then Return
        Dim bend = canvas.SelectedBend, hole = canvas.SelectedHole, corner = canvas.SelectedCorner
        If bend IsNot Nothing Then
            bend.Angle = CDbl(angleBox.Value)
            bend.Up = directionBox.SelectedIndex = 0
            bend.Radius = If(radiusBox.Value <= 0, Double.NaN, CDbl(radiusBox.Value))
            If placeBox.Visible Then
                If Math.Abs(bend.X2 - bend.X1) < 0.001 Then
                    bend.X1 = CDbl(placeBox.Value) : bend.X2 = bend.X1
                Else
                    bend.Y1 = CDbl(placeBox.Value) : bend.Y2 = bend.Y1
                End If
            End If
        ElseIf hole IsNot Nothing Then
            hole.Diameter = CDbl(diameterBox.Value)
            hole.X = CDbl(holeXBox.Value) : hole.Y = CDbl(holeYBox.Value)
        ElseIf corner IsNot Nothing Then
            corner.Size = CDbl(sizeBox.Value)
        Else
            canvas.NewHoleDiameter = CDbl(diameterBox.Value)
            Return
        End If
        canvas.NewHoleDiameter = CDbl(diameterBox.Value)
        Rebuild()
    End Sub

    Private Sub ApplyRelief()
        If filling Then Return
        Dim corner = canvas.SelectedCorner
        If corner Is Nothing OrElse reliefBox.SelectedIndex < 0 Then Return
        corner.Relief = CType(reliefBox.SelectedIndex, SketchRelief)
        ' Uus kuju saab oma vaikesuuruse.
        corner.Size = 0
        Rebuild()
        ShowSelection()
    End Sub

    Private Sub ApplyToAllCorners()
        Dim corner = canvas.SelectedCorner
        If corner Is Nothing Then Return
        For Each other In sketch.Corners
            other.Relief = corner.Relief
            other.Size = corner.Size
        Next
        sketch.DefaultRelief = corner.Relief
        Rebuild()
    End Sub

    Private Sub DeleteChosen()
        If canvas.SelectedBend IsNot Nothing Then
            sketch.Bends.Remove(canvas.SelectedBend)
            canvas.SelectedBend = Nothing
        ElseIf canvas.SelectedHole IsNot Nothing Then
            sketch.Holes.Remove(canvas.SelectedHole)
            canvas.SelectedHole = Nothing
        Else
            Return
        End If
        Rebuild()
        ShowSelection()
    End Sub

    ' ---- tulemus ----

    Private Function SafeName() As String
        Dim raw = If(nameBox.Text.Trim() = "", "detail", nameBox.Text.Trim())
        Return String.Join("_", raw.Split(Path.GetInvalidFileNameChars()))
    End Function

    ''' <summary>Vahetab lahtilaotuse ja 2D/3D joonestuse vahel; 2D/3D aken tehakse esimesel avamisel.</summary>
    Private Sub ShowMode()
        Dim draftMode = draftModeButton.Checked
        Dim cadMode = draftMode OrElse cadModeButton.Checked
        If cadMode AndAlso Not cadView.EnsureStarted() Then
            flatModeButton.Visible = True
            flatModeButton.Checked = True
            Return
        End If
        flatLayout.Visible = Not cadMode
        cadView.Visible = cadMode
        If cadMode Then cadView.ShowStyle(draftMode)
        Diagnostics.EventInfo("Joonestus", If(draftMode, "režiim=2D joonis", If(cadMode, "režiim=3D mudel", "režiim=lahtilaotus")), "", "state_changed")
    End Sub

    ''' <summary>1.28.2: Painutuses avatud detail – laotus paindejoonte kihiga 2D joonisena (flat) või painutatud detail 3D mudelina.
    ''' Vahetab režiimi ja avab faili; kui Joonestuses on pooleli mudel, küsib CadWorkspace enne asendamist.</summary>
    Friend Sub OpenFromBending(part As SketchHandover)
        Dim wanted = If(part.Flat, draftModeButton, cadModeButton), before = {flatModeButton, draftModeButton, cadModeButton}.FirstOrDefault(Function(one) one.Checked)
        ' Märkimine käivitab ShowMode (teeb 2D/3D akna esimesel korral); kui aken ei käivitu, läheb režiim tagasi lahtilaotusele.
        If Not wanted.Checked Then wanted.Checked = True
        If Not wanted.Checked OrElse Not cadView.Visible Then Return
        cadView.OpenHanded(part)
        ' Vastus „Ei“: tagasi sinna, kust tuldi (toru on 3D mudelis alles, 2D leht näis tühi).
        If cadView.Declined AndAlso before IsNot Nothing Then before.Checked = True
    End Sub

    ''' <summary>Lahtilaotuse detail painutatud tahkisena 2D/3D režiimi jaoks; Nothing, kui kontuur või painded puuduvad.</summary>
    Private Function WriteBentStep() As String
        If built Is Nothing OrElse built.Problem <> "" OrElse built.Blank Is Nothing OrElse built.Marks.Count = 0 OrElse built.UncutCorners > 0 Then Return Nothing
        Try
            ' Määramata siseraadius: mudelis paksusega võrdne (Painutus võtab oma väärtuse tööriistast).
            Dim marks = built.Marks.Select(Function(m) New DrawingBendMark With {.X1 = m.X1, .Y1 = m.Y1, .X2 = m.X2, .Y2 = m.Y2, .Angle = m.Angle, .Up = m.Up,
                .Length = m.Length, .Radius = If(Double.IsNaN(m.Radius), sketch.Thickness, m.Radius)}).ToList()
            Dim folder = Path.Combine(Path.GetTempPath(), "Lehemeister", "joonestus")
            Directory.CreateDirectory(folder)
            Dim target = Path.Combine(folder, SafeName() & "_3d.step")
            BentSolidStep.Write(target, SafeName(), built.Blank.Contour, built.Blank.Holes, marks, sketch.Thickness, New BentSolidReport With {.SimplifyCorners = True}, built.Blank.Cutouts)
            Return target
        Catch ex As Exception When TypeOf ex Is InvalidDataException OrElse TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is IOException
            Diagnostics.EventInfo("Joonestus: 3D-keha ei saanud teha", ex.Message)
            Return Nothing
        End Try
    End Function

    Private Sub SendToBending()
        ' 1.22.1: lahti lõikamata nurgaga (ristuvad painded, leevendus "Ei muuda") detaili Painutus lahti laotada ei saa – öeldakse siin välja.
        If built IsNot Nothing AndAlso built.UncutCorners > 0 Then
            UiMessage.Show(Me, "Paindejooned ristuvad nurgas, mis on lahti lõikamata. Vali nurga romb ja määra leevendus (ruut, ümar auk, kinnine nurk või ainult sälk), siis saab detaili Painutusse saata.", "Joonestus", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Try
            Dim folder = Path.Combine(Path.GetTempPath(), "Lehemeister", "joonestus")
            Directory.CreateDirectory(folder)
            Dim target = Path.Combine(folder, SafeName() & ".dxf")
            sketch.Name = SafeName()
            sketch.Save(target, overwrite:=True)
            Diagnostics.EventInfo("Joonestus: edasi Painutusse", message.Text, target)
            RaiseEvent OpenInBending(target)
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "Joonestus: laotuse saatmine Painutusse", ex)
        End Try
    End Sub

    Private Sub SaveDrawing()
        Using dialog As New SaveFileDialog With {.Title = UiMessage.DialogTitle("Salvesta lahtilaotus"), .Filter = UiMessage.DialogFilter("DXF-joonis (*.dxf)|*.dxf"),
                                                 .FileName = SafeName() & "_laotus.dxf", .OverwritePrompt = True}
            If dialog.ShowDialog(FindForm()) <> DialogResult.OK Then Return
            Try
                sketch.Save(dialog.FileName, overwrite:=True)
                UiToast.NotifyFolder(Me, "Lahtilaotus salvestatud: " & Path.GetFileName(dialog.FileName), Path.GetDirectoryName(dialog.FileName))
            Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
                Diagnostics.ShowError(Me, "Joonestus: lahtilaotuse salvestamine", ex, dialog.FileName)
            End Try
        End Using
    End Sub

    ''' <summary>Enesekontroll ja pildi proov: näidiskandik nelja paindejoone ja valitud nurga töötlusega.</summary>
    Friend Sub ShowSample(relief As SketchRelief)
        Dim sample As New FlatSketch With {.Name = "kandik", .Thickness = 3, .DefaultRelief = relief}
        sample.SetRectangle(289, 289)
        For Each line In {(0.0, 28.0, 289.0, 28.0), (0.0, 261.0, 289.0, 261.0), (28.0, 0.0, 28.0, 289.0), (261.0, 0.0, 261.0, 289.0)}
            sample.Bends.Add(New SketchBend With {.X1 = line.Item1, .Y1 = line.Item2, .X2 = line.Item3, .Y2 = line.Item4, .Angle = 90, .Up = True, .Radius = 5})
        Next
        sample.Holes.Add(New SketchHole With {.X = 144.5, .Y = 144.5, .Diameter = 30})
        SetSketch(sample)
        canvas.SelectedCorner = sketch.Corners.FirstOrDefault()
        ShowSelection()
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then previewTimer.Dispose()
        MyBase.Dispose(disposing)
    End Sub
End Class
