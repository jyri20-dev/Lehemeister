Imports System.Drawing
Imports System.IO
Imports System.Threading.Tasks
Imports System.Windows.Forms
Imports DxfSorter.Import

' Puuduvate mõõtude lisamine joonisele (1.13.80, kasutaja 22.12.2026: "programm oleks suuteline lisama puuduvad mõõdud, tõmban kasti
' ümber ja siis täiustan mõõtudega"). PDF, DXF või DWG: kast ümber vaate → programm pakub mõõdud (DxfSorter.AutoDimensions), loendist
' saab need välja jätta, ise lisada kahe punktiga ja eemaldada. 1.13.97 (kasutaja: "siin salvestust pole vaja ... saab välja printida"):
' tulemus prinditakse (PDF: originaalleht + sinised mõõdud vaaturis; DXF/DWG: Windowsi prindiaken). Algfaili ei muudeta. Mõõtkava loetakse joonisel olevatest mõõtudest; kui see ei õnnestu, tuleb see enne kinnitada.
' 1.13.90 (kasutaja 22.12.2026: "jooniste täiustamise osa puudub ... mingi geniaalsem nimi"): eraldi tööülesanne Mõõdumeister põhiaknas.
Friend NotInheritable Class DimensionForm
    Inherits Form

    Friend Shared ReadOnly Extensions As String() = {".pdf", ".dxf", ".dwg", ".geo", ".igs", ".iges", ".svg", ".plt", ".hpgl"}
    Private ReadOnly canvas As New SceneCanvas With {.Dock = DockStyle.Fill, .Visible = False}
    Private ReadOnly emptyArea As DropZone
    Private ReadOnly openButton As New Button With {.Text = "Ava joonis…", .AutoSize = True, .Tag = "primary"}
    Private ReadOnly pageBox As New NumericUpDown With {.Minimum = 1, .Width = 70, .AccessibleName = "PDF-i lehekülg"}
    Private ReadOnly pageLabel As New Label With {.Text = "Lehekülg", .AutoSize = True, .Margin = New Padding(3, 7, 3, 0)}
    Private ReadOnly boxTool As New RadioButton With {.Text = "Vali vaade kastiga", .AutoSize = True, .Checked = True}
    Private ReadOnly addTool As New RadioButton With {.Text = "Lisa mõõt ise", .AutoSize = True}
    Private ReadOnly removeTool As New RadioButton With {.Text = "Eemalda mõõt", .AutoSize = True}
    Private ReadOnly directionBox As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = 170, .AccessibleName = "Mõõdu suund"}
    Private ReadOnly scaleBox As New NumericUpDown With {.DecimalPlaces = 4, .Minimum = 0.0001D, .Maximum = 10000D, .Value = 1D, .Increment = 0.1D, .Width = 110, .AccessibleName = "Mõõtkava tegur"}
    Private ReadOnly scaleLabel As New Label With {.AutoSize = True, .MaximumSize = New Size(300, 0), .Tag = "muted"}
    Private ReadOnly calibrateButton As New Button With {.Text = "Tean ühte mõõtu…", .AutoSize = True}
    Private ReadOnly heightBox As New NumericUpDown With {.DecimalPlaces = 1, .Minimum = 0.1D, .Maximum = 1000D, .Value = 2.5D, .Increment = 0.5D, .Width = 80, .AccessibleName = "Arvu kõrgus"}
    Private ReadOnly list As New CheckedListBox With {.Dock = DockStyle.Fill, .CheckOnClick = True, .IntegralHeight = False}
    Private ReadOnly allButton As New Button With {.Text = "Vali kõik", .AutoSize = True}
    Private ReadOnly noneButton As New Button With {.Text = "Tühjenda", .AutoSize = True}
    Private ReadOnly printButton As New Button With {.Text = "Prindi…", .AutoSize = True, .Tag = "primary", .Enabled = False}
    Private ReadOnly message As New Label With {.AutoSize = True, .MaximumSize = New Size(300, 0)}
    Private ReadOnly items As New List(Of DxfSorter.AddedDimension)
    Private source As String
    Private plan As DxfSorter.CleaningPlan
    Private scene As DxfSorter.DrawingScene
    Private filling As Boolean
    Private busyLoading As Boolean
    Private calibrating As Boolean
    ' Mõõtkava on joonise mõõtudega või kasutaja poolt kinnitatud.
    Private scaleKnown As Boolean
    ' Mõõdud, mida ei ole veel prinditud (teise joonise avamisel ja programmi sulgemisel küsitakse).
    Private unsaved As Boolean

    Public Sub New(Optional path As String = Nothing)
        AppTheme.Initialize(Me)
        Text = "Mõõdumeister"
        StartPosition = FormStartPosition.CenterParent
        Size = New Size(1280, 820)
        MinimumSize = New Size(860, 560)
        directionBox.Items.AddRange(New Object() {"Piki punkte", "Rõhtne", "Püstine"})
        directionBox.SelectedIndex = 0
        Dim layout As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 2, .RowCount = 2, .Padding = New Padding(10)}
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.Absolute, 340))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        Dim header = AppTheme.Header("Mõõdumeister", "Lisa joonisele puuduvad mõõdud: ava PDF, DXF või DWG, tõmba kast ümber vaate ja prindi täiendatud joonis.")
        layout.Controls.Add(header, 0, 0)
        layout.SetColumnSpan(header, 2)
        emptyArea = New DropZone("Lohista joonis siia või klõpsa avamiseks" & Environment.NewLine & "PDF, DXF, DWG, GEO, IGES, SVG või PLT", Sub() ChooseFile()) With {
            .AutoSize = False, .Dock = DockStyle.Fill, .Margin = Padding.Empty}
        Dim area As New Panel With {.Dock = DockStyle.Fill, .Margin = Padding.Empty}
        area.Controls.Add(canvas)
        area.Controls.Add(emptyArea)
        layout.Controls.Add(area, 0, 1)
        Dim side As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 10, .Padding = New Padding(10, 0, 0, 0)}
        side.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        For i = 0 To 9
            side.RowStyles.Add(If(i = 7, New RowStyle(SizeType.Percent, 100), New RowStyle(SizeType.AutoSize)))
        Next
        side.Controls.Add(Flow(openButton, pageLabel, pageBox), 0, 0)
        side.Controls.Add(Heading("Mõõtkava"), 0, 1)
        side.Controls.Add(Flow(New Label With {.Text = "1 mm joonisel =", .AutoSize = True, .Margin = New Padding(3, 7, 3, 0)}, scaleBox, New Label With {.Text = "mm", .AutoSize = True, .Margin = New Padding(3, 7, 3, 0)}, calibrateButton), 0, 2)
        side.Controls.Add(scaleLabel, 0, 3)
        side.Controls.Add(Heading("Tööriist"), 0, 4)
        side.Controls.Add(Flow(boxTool, addTool, directionBox, removeTool, New Label With {.Text = "Arvu kõrgus", .AutoSize = True, .Margin = New Padding(3, 7, 3, 0)}, heightBox), 0, 5)
        side.Controls.Add(Heading("Mõõdud (linnuke = joonisele)"), 0, 6)
        side.Controls.Add(list, 0, 7)
        side.Controls.Add(message, 0, 8)
        side.Controls.Add(Flow(allButton, noneButton, printButton), 0, 9)
        layout.Controls.Add(side, 1, 1)
        Controls.Add(layout)
        AppTheme.Apply(Me)
        canvas.BackColor = Color.White
        Dim tip As New ToolTip()
        tip.SetTipText(canvas, "Ratas suumib, parem või keskmine nupp nihutab, topeltklõps mahutab joonise.")
        tip.SetTipText(calibrateButton, "Klõpsa kaks punkti, mille tegelikku vahet tead, ja kirjuta see mõõt.")
        AddHandler openButton.Click, Sub() ChooseFile()
        AddHandler pageBox.ValueChanged, Async Sub() If Not filling Then Await LoadAsync(source, CInt(pageBox.Value))
        AddHandler boxTool.CheckedChanged, Sub() If boxTool.Checked Then UseTool(SceneTool.Box, "Tõmba kast ümber vaate, mille mõõdud puuduvad.")
        AddHandler addTool.CheckedChanged, Sub() If addTool.Checked Then UseTool(SceneTool.AddDimension, "Klõpsa esimene punkt.")
        AddHandler removeTool.CheckedChanged, Sub() If removeTool.Checked Then UseTool(SceneTool.RemoveDimension, "Klõpsa sinist mõõtu, mida ei ole vaja.")
        AddHandler calibrateButton.Click, Sub()
                                              calibrating = True
                                              addTool.Checked = True
                                              UseTool(SceneTool.AddDimension, "Klõpsa kaks punkti, mille tegelikku vahet tead.")
                                          End Sub
        AddHandler scaleBox.ValueChanged, Sub()
                                              If filling Then Return
                                              scaleKnown = True
                                              DxfSorter.AutoDimensions.Rescale(items, CDbl(scaleBox.Value))
                                              scaleLabel.Text = "Mõõtkava määrasid ise."
                                              FillList()
                                          End Sub
        AddHandler heightBox.ValueChanged, Sub() If Not filling Then canvas.SetDimensions(items, TextSize())
        AddHandler list.ItemCheck, Sub(sender, e)
                                       If filling OrElse e.Index >= items.Count Then Return
                                       items(e.Index).Chosen = e.NewValue = CheckState.Checked
                                       unsaved = True
                                       BeginInvoke(Sub() ShowItems())
                                   End Sub
        AddHandler allButton.Click, Sub() SetAll(True)
        AddHandler noneButton.Click, Sub()
                                         items.Clear()
                                         FillList()
                                     End Sub
        AddHandler printButton.Click, Sub() PrintDrawing()
        AddHandler canvas.Measured, Sub(sender, text) message.Text = text
        AddHandler canvas.BoxChosen, Sub(x1, y1, x2, y2) ProposeFor(x1, y1, x2, y2)
        AddHandler canvas.PointsChosen, Sub(x1, y1, x2, y2, atX, atY) AddManual(x1, y1, x2, y2, atX, atY)
        AddHandler canvas.RemoveAt, Sub(x, y, radius)
                                        Dim hit = DxfSorter.AutoDimensions.HitTest(items, x, y, TextSize(), radius)
                                        If hit Is Nothing Then Return
                                        items.Remove(hit)
                                        unsaved = True
                                        FillList()
                                    End Sub
        FileDrop.Enable(Me, Extensions, Async Sub(names) Await LoadAsync(names(0), 1), feedback:=AddressOf emptyArea.Dragging)
        canvas.Tool = SceneTool.Box
        ShowPages(0)
        message.Text = "Ava PDF, DXF või DWG või lohista see siia."
        If path IsNot Nothing Then AddHandler Shown, Async Sub() Await LoadAsync(path, 1)
    End Sub

    ''' <summary>Põhiakna sees nagu puhastaja ja Painutus.</summary>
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

    ''' <summary>Kas programmi võib sulgeda: printimata mõõtude korral küsitakse.</summary>
    Public Function ConfirmClose() As Boolean
        If Not HasUnsaved() Then Return True
        Return UiMessage.Show(Me, "Mõõdumeistris on lisatud mõõdud printimata ja need ei salvestu. Kas sulgen programmi?", "Mõõdumeister", MessageBoxButtons.YesNo, MessageBoxIcon.Question) = DialogResult.Yes
    End Function

    Private Function HasUnsaved() As Boolean
        Return unsaved AndAlso items.Any(Function(i) i.Chosen)
    End Function

    Private Shared Function Heading(text As String) As Label
        Return New Label With {.Text = text, .AutoSize = True, .Font = New Font("Segoe UI", 10, FontStyle.Bold), .Margin = New Padding(0, 10, 0, 2)}
    End Function

    Private Shared Function Flow(ParamArray children As Control()) As FlowLayoutPanel
        Dim panel As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = True, .Dock = DockStyle.Fill, .Margin = New Padding(0)}
        panel.Controls.AddRange(children)
        Return panel
    End Function

    Private Function TextSize() As Double
        Return CDbl(heightBox.Value)
    End Function

    Private Function FromPdf() As Boolean
        Return source IsNot Nothing AndAlso IO.Path.GetExtension(source).Equals(".pdf", StringComparison.OrdinalIgnoreCase)
    End Function

    Private Sub UseTool(tool As SceneTool, hint As String)
        canvas.Tool = tool
        If tool <> SceneTool.AddDimension Then calibrating = False
        message.Text = hint
    End Sub

    Private Sub ShowPages(count As Integer)
        filling = True
        pageBox.Maximum = Math.Max(1, count)
        pageBox.Visible = count > 1
        pageLabel.Visible = count > 1
        filling = False
    End Sub

    Private Sub ChooseFile()
        Using dialog As New OpenFileDialog With {.Title = UiMessage.DialogTitle("Vali joonis"), .Filter = UiMessage.DialogFilter("Joonised (PDF, DXF, DWG, GEO, IGES, SVG, PLT)|*.pdf;*.dxf;*.dwg;*.geo;*.igs;*.iges;*.svg;*.plt;*.hpgl")}
            If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
            Dim ignored = LoadAsync(dialog.FileName, 1)
        End Using
    End Sub

    Friend Async Function LoadAsync(path As String, page As Integer) As Task
        If busyLoading OrElse path Is Nothing Then Return
        If HasUnsaved() AndAlso UiMessage.Show(Me, "Lisatud mõõdud on printimata ja kaovad. Kas avan teise lehe või joonise?", "Mõõdumeister", MessageBoxButtons.YesNo, MessageBoxIcon.Question) <> DialogResult.Yes Then
            If FromPdf() AndAlso pageBox.Visible Then
                filling = True : pageBox.Value = currentPage : filling = False
            End If
            Return
        End If
        busyLoading = True
        UseWaitCursor = True
        message.Text = "Avan joonist…"
        Try
            Dim loadedPlan As DxfSorter.CleaningPlan = Nothing
            Dim pages = 1
            Dim loaded = Await Task.Run(Function()
                                            If IO.Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase) Then
                                                pages = PdfImporter.PageCount(path)
                                                Return PdfSheetDimensions.ReadScene(path, page)
                                            End If
                                            Dim note As String = Nothing
                                            loadedPlan = DxfSorter.DrawingCleaner.AnalyzeForViewing(path, note)
                                            Return loadedPlan.Scene()
                                        End Function)
            If IsDisposed Then Return
            If loaded.Entities.Count = 0 Then Throw New InvalidDataException("Joonisel ei ole vektorjooni (skaneeritud pilt): mõõte ei saa sellelt võtta.")
            Dim guess = Await Task.Run(Function() DxfSorter.AutoDimensions.GuessScale(loaded))
            If IsDisposed Then Return
            source = path : plan = loadedPlan : scene = loaded : currentPage = page
            items.Clear()
            unsaved = False
            canvas.Visible = True
            emptyArea.Visible = False
            canvas.SetScene(scene, New HashSet(Of String)(StringComparer.OrdinalIgnoreCase))
            ShowPages(pages)
            filling = True
            If pages > 1 Then pageBox.Value = page
            ' DXF-i mudelruum on tavaliselt 1:1; PDF-il ilma kinnituseta ei tohi mõõte tõena võtta.
            scaleKnown = guess.Confirmed
            Dim factor = If(guess.Confirmed, guess.Factor, 1)
            scaleBox.Value = Math.Max(scaleBox.Minimum, Math.Min(scaleBox.Maximum, CDec(factor)))
            If guess.Confirmed Then
                scaleLabel.Text = guess.Note
            ElseIf FromPdf() Then
                scaleLabel.Text = "Mõõtkava ei saanud joonise mõõtudest kinnitada. Kirjuta tegur (1:2 joonisel 2) või klõpsa ""Tean ühte mõõtu""."
            Else
                scaleLabel.Text = "Eeldan 1:1. Võrdle üht teadaolevat mõõtu."
            End If
            Dim summary = scene.Summary(contours:=False)
            heightBox.Value = If(FromPdf(), 2.5D, Math.Max(heightBox.Minimum, Math.Min(heightBox.Maximum, CDec(Math.Round(Math.Max(summary.Width, summary.Height) / 80, 1)))))
            filling = False
            Text = "Mõõdumeister — " & IO.Path.GetFileName(path)
            boxTool.Checked = True
            UseTool(SceneTool.Box, "Tõmba kast ümber vaate, mille mõõdud puuduvad.")
            FillList()
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is InvalidDataException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is NotSupportedException OrElse TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is InvalidOperationException
            If Not IsDisposed Then message.Text = "Joonist ei saanud avada: " & ex.Message
        Finally
            filling = False
            busyLoading = False
            If Not IsDisposed Then UseWaitCursor = False
        End Try
    End Function

    Private currentPage As Integer = 1

    Friend Sub ProposeFor(x1 As Double, y1 As Double, x2 As Double, y2 As Double)
        If scene Is Nothing Then Return
        If Not scaleKnown AndAlso FromPdf() Then
            message.Text = "Kinnita enne mõõtkava (tegur või ""Tean ühte mõõtu"")."
            Return
        End If
        Dim note As String = Nothing
        Dim found = DxfSorter.AutoDimensions.Propose(scene, x1, y1, x2, y2, CDbl(scaleBox.Value), TextSize(), Nothing, note)
        ' Sama vaade uuesti: varasemad automaatsed mõõdud asendatakse, käsitsi lisatud jäävad.
        items.RemoveAll(Function(i) Not i.Manual AndAlso i.X1 >= x1 AndAlso i.X1 <= x2 AndAlso i.Y1 >= y1 AndAlso i.Y1 <= y2)
        items.AddRange(found)
        If found.Count > 0 Then unsaved = True
        FillList()
        Dim existing = found.Where(Function(i) i.Existing).Count()
        message.Text = note & If(found.Count = 0, "", " Pakun " & found.Where(Function(i) i.Chosen).Count().ToString() & " mõõtu" & If(existing > 0, ", " & existing.ToString() & " on joonisel juba olemas", "") & ". Võta üleliigsetelt linnuke ära.")
    End Sub

    Private Sub AddManual(x1 As Double, y1 As Double, x2 As Double, y2 As Double, atX As Double, atY As Double)
        If calibrating Then
            calibrating = False
            Dim measured = Math.Sqrt((x2 - x1) ^ 2 + (y2 - y1) ^ 2)
            Dim answer = UiMessage.AskText("Nende punktide tegelik vahe (mm):", "Mõõtkava", "")
            Dim value As Double
            If Double.TryParse(answer.Trim().Replace(","c, "."c), Globalization.NumberStyles.Float, Globalization.CultureInfo.InvariantCulture, value) AndAlso value > 0 AndAlso measured > 0 AndAlso
                value / measured >= CDbl(scaleBox.Minimum) AndAlso value / measured <= CDbl(scaleBox.Maximum) Then
                scaleBox.Value = CDec(value / measured)
                scaleKnown = True
                scaleLabel.Text = "Mõõtkava sinu antud mõõdu järgi: " & DxfSorter.AutoDimensions.ValueText(value) & " mm."
                message.Text = "Mõõtkava on määratud. Tõmba kast ümber vaate."
            Else
                message.Text = "Mõõtkava jäi samaks."
            End If
            boxTool.Checked = True
            Return
        End If
        If Not scaleKnown AndAlso FromPdf() Then
            message.Text = "Kinnita enne mõõtkava (tegur või ""Tean ühte mõõtu"")."
            Return
        End If
        Dim item = DxfSorter.AutoDimensions.Manual(x1, y1, x2, y2, atX, atY, directionBox.SelectedIndex, CDbl(scaleBox.Value))
        If item Is Nothing Then
            message.Text = "Selles suunas on punktide vahe null."
            Return
        End If
        items.Add(item)
        unsaved = True
        FillList()
        message.Text = "Lisatud " & item.Text & ". Klõpsa järgmise mõõdu esimene punkt."
    End Sub

    Private Sub SetAll(value As Boolean)
        For Each item In items
            item.Chosen = value
        Next
        unsaved = True
        FillList()
    End Sub

    Private Sub FillList()
        filling = True
        list.BeginUpdate()
        list.Items.Clear()
        For Each item In items
            list.Items.Add(item.Text & "  " & DxfSorter.UiText.Translate(item.Label) & If(item.Existing, " · " & DxfSorter.UiText.Translate("joonisel olemas"), ""), item.Chosen)
        Next
        list.EndUpdate()
        filling = False
        ShowItems()
    End Sub

    Private Sub ShowItems()
        If IsDisposed Then Return
        canvas.SetDimensions(items, TextSize())
        Dim any = items.Any(Function(i) i.Chosen)
        printButton.Enabled = any
    End Sub

    ' PDF: ajutine koopia originaallehest koos mõõtudega avatakse vaaturis (seal printer, paber ja mõõtkava). DXF/DWG: prindiaken.
    Private Sub PrintDrawing()
        If scene Is Nothing Then Return
        Try
            If FromPdf() Then
                Dim folder = IO.Path.Combine(IO.Path.GetTempPath(), "Lehemeister-print")
                Directory.CreateDirectory(folder)
                RemoveOldPrints(folder)
                Dim target = IO.Path.Combine(folder, IO.Path.GetFileNameWithoutExtension(source) & "_moodud_" & DateTime.Now.ToString("HHmmss") & ".pdf")
                WritePdf(target)
                Using Process.Start(New ProcessStartInfo(target) With {.UseShellExecute = True})
                End Using
                message.Text = "Mõõtudega joonis avati PDF-vaaturis. Prindi sealt (Ctrl+P)."
            Else
                Dim sheet As New DxfSorter.PdfSheet With {.Title = IO.Path.GetFileName(source), .Scene = scene, .Dimensions = items.Where(Function(i) i.Chosen).ToList(), .DimensionHeight = TextSize()}
                If Not ScenePrinter.Print(Me, {sheet}, IO.Path.GetFileNameWithoutExtension(source)) Then Return
                message.Text = "Saadetud printerisse."
            End If
            unsaved = False
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is NotSupportedException OrElse
            TypeOf ex Is System.ComponentModel.Win32Exception OrElse TypeOf ex Is System.Drawing.Printing.InvalidPrinterException
            Diagnostics.ShowError(Me, "Mõõtudega joonise printimine", ex, source)
        End Try
    End Sub

    Friend Sub WritePdf(target As String)
        PdfSheetDimensions.Save(source, currentPage, items, TextSize(), target)
    End Sub

    ' Varasemate printimiste ajutised failid (üle ühe päeva vanad).
    Private Shared Sub RemoveOldPrints(folder As String)
        For Each old In Directory.GetFiles(folder, "*.pdf")
            Try
                If File.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddDays(-1) Then File.Delete(old)
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                ' Fail on veel vaaturis lahti.
            End Try
        Next
    End Sub
End Class
