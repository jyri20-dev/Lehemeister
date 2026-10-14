Imports System.Drawing
Imports System.Globalization
Imports System.IO
Imports System.Text.Json
Imports System.Threading.Tasks
Imports System.Windows.Forms

Public Class CadImportForm
    Inherits Form
    Private ReadOnly source As New TextBox With {.ReadOnly = True, .Dock = DockStyle.Fill}
    Private ReadOnly folder As New TextBox With {.ReadOnly = True, .Dock = DockStyle.Fill}
    Private ReadOnly outputName As New TextBox With {.Dock = DockStyle.Fill, .PlaceholderText = "Väljundi nimi ilma laiendita"}
    Private inspectedFilename As String
    Private inspectedLength As Long
    Private inspectedModified As Long
    Private ReadOnly page As New NumericUpDown With {.Minimum = 1, .Maximum = 10000, .Value = 1, .Width = 100}
    Private ReadOnly pdfScale As New NumericUpDown With {.Minimum = 0.0001D, .Maximum = 10000, .Value = 1, .DecimalPlaces = 4, .Width = 120}
    Private ReadOnly tolerance As New NumericUpDown With {.Minimum = 0.0001D, .Maximum = 10, .Value = 0.01D, .DecimalPlaces = 4, .Width = 120}
    Private ReadOnly crop As New TextBox With {.Width = 250, .PlaceholderText = "Valikuline x1,y1,x2,y2 (PDF-punktid)"}
    Private ReadOnly confirmed As New CheckBox With {.Text = "PDF-i mõõtkava kontrollitud (1 = joonise tegelik suurus)", .AutoSize = True}
    Private ReadOnly face As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = 530}
    Private ReadOnly unfold As New CheckBox With {.Text = "Painutustega lehtmetalli lahtivoltimine (FreeCAD + SheetMetal)", .AutoSize = True}
    Private ReadOnly kConfirmed As New CheckBox With {.Text = "K-tegur kontrollitud vastavalt materjalile ja painutusele", .AutoSize = True}
    Private ReadOnly bendOutputs As New CheckBox With {.Text = "Salvesta ka eraldi painutusjoonis ja painutuste andmed", .AutoSize = True, .Checked = False}
    Private ReadOnly kfactor As New NumericUpDown With {.Minimum = 0.01D, .Maximum = 0.5D, .Value = 0.4D, .DecimalPlaces = 3, .Increment = 0.01D, .Width = 100}
    Private ReadOnly oda As New TextBox With {.Dock = DockStyle.Fill}
    Private ReadOnly freecad As New TextBox With {.Dock = DockStyle.Fill}
    Private ReadOnly sheetmetal As New TextBox With {.Dock = DockStyle.Fill}
    Private ReadOnly inspect As New Button With {.Text = "Leia tasapinnalised pinnad", .AutoSize = True}
    Private ReadOnly stepComponents As New Button With {.Text = "STEP-detailid ja koostud", .AutoSize = True}
    Private ReadOnly convert As New Button With {.Text = "Teisenda DXF-iks", .AutoSize = True, .Tag = "primary"}
    Private ReadOnly print As New Button With {.Text = "Salvesta puhas PDF (1:1)", .AutoSize = True}
    Private ReadOnly preview As New Button With {.Text = "Eelvaade ja puhastamine", .AutoSize = True, .Enabled = False}
    Private ReadOnly repair As New Button With {.Text = "Kontuuride kontroll", .AutoSize = True, .Enabled = False}
    Private ReadOnly useResult As New Button With {.Text = "Kasuta DXF-i", .AutoSize = True, .Enabled = False}
    Private ReadOnly note As New TextBox With {.Multiline = True, .ReadOnly = True, .Dock = DockStyle.Fill, .ScrollBars = ScrollBars.Vertical}
    Private ReadOnly settingsViewport As New Panel With {.Dock = DockStyle.Fill, .AutoScroll = True}
    Private ReadOnly settings As New TableLayoutPanel With {.Dock = DockStyle.Top, .AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .ColumnCount = 1, .RowCount = 5}
    Private ReadOnly pdfOptions As FlowLayoutPanel = Section()
    Private ReadOnly solidOptions As FlowLayoutPanel = Section()
    Private ReadOnly unfoldingOptions As FlowLayoutPanel = Section()
    Private ReadOnly odaSettings As TableLayoutPanel = EngineTable(1)
    Private ReadOnly unfoldingSettings As TableLayoutPanel = EngineTable(2)
    Private ReadOnly actions As New FlowLayoutPanel With {.Dock = DockStyle.Fill, .AutoSize = True, .WrapContents = True}
    Private ReadOnly settingsPath As String = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DxfSorter", "cad-tools.json")
    Private busy As Boolean
    Public Property ResultPath As String
    Private ReadOnly embedded As Boolean
    Private ReadOnly requireConversion As Boolean

    Public Sub New(Optional filename As String = Nothing, Optional requireConversion As Boolean = False, Optional destinationFolder As String = Nothing, Optional outputStem As String = Nothing)
        AppTheme.Initialize(Me)
        embedded = filename IsNot Nothing
        Me.requireConversion = requireConversion
        Text = "CAD import ja PDF"
        Size = New Size(1250, 900) : MinimumSize = New Size(800, 620)
        StartPosition = FormStartPosition.CenterParent
        Dim layout As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 4, .Padding = New Padding(20)}
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.Absolute, 110))
        Dim heading = DirectCast(AppTheme.Header("CAD import ja PDF", "DXF-i ettevalmistus · DWG ja vektor-PDF-i import · STEP/IGES-i lõikekontuurid"), TableLayoutPanel)
        heading.AutoSize = True : heading.AutoSizeMode = AutoSizeMode.GrowAndShrink
        heading.RowStyles(1).SizeType = SizeType.AutoSize
        layout.Controls.Add(heading, 0, 0)
        settings.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        For i = 0 To settings.RowCount - 1 : settings.RowStyles.Add(New RowStyle(SizeType.AutoSize)) : Next
        Dim paths As New TableLayoutPanel With {.Dock = DockStyle.Fill, .AutoSize = True, .ColumnCount = 3, .RowCount = 3}
        paths.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize)) : paths.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100)) : paths.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        paths.RowStyles.Add(New RowStyle(SizeType.AutoSize)) : paths.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        paths.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        Dim browse As New Button With {.Text = "Vali CAD / PDF…", .AutoSize = True}
        Dim destination As New Button With {.Text = "Vali kaust…", .AutoSize = True}
        paths.Controls.Add(New Label With {.Text = "Algfail", .AutoSize = True}, 0, 0) : paths.Controls.Add(source, 1, 0) : paths.Controls.Add(browse, 2, 0)
        paths.Controls.Add(New Label With {.Text = "Tulemuste kaust", .AutoSize = True}, 0, 1) : paths.Controls.Add(folder, 1, 1) : paths.Controls.Add(destination, 2, 1)
        paths.Controls.Add(New Label With {.Text = "Väljundi nimi", .AutoSize = True}, 0, 2) : paths.Controls.Add(outputName, 1, 2)
        settings.Controls.Add(paths, 0, 0)
        Dim commonOptions = Section()
        commonOptions.Controls.Add(Row("Kontuuride tolerants (DXF: joonise ühik; PDF/3D: mm)", tolerance))
        pdfOptions.Controls.Add(Row("PDF-i leht", page, "Mõõtkava kordaja", pdfScale))
        pdfOptions.Controls.Add(crop) : pdfOptions.Controls.Add(confirmed)
        commonOptions.Controls.Add(pdfOptions)
        settings.Controls.Add(commonOptions, 0, 1)
        solidOptions.Controls.Add(Row("3D lähtepind", face, "", inspect))
        solidOptions.Controls.Add(unfold)
        unfoldingOptions.Controls.Add(Row("ANSI K-tegur", kfactor)) : unfoldingOptions.Controls.Add(kConfirmed) : unfoldingOptions.Controls.Add(bendOutputs)
        solidOptions.Controls.Add(unfoldingOptions)
        settings.Controls.Add(solidOptions, 0, 2)
        AddEngineRow(odaSettings, 0, "ODA File Converter.exe", oda, False)
        AddEngineRow(unfoldingSettings, 0, "FreeCAD.exe", freecad, False)
        AddEngineRow(unfoldingSettings, 1, "SheetMetal tööpingi kaust", sheetmetal, True)
        settings.Controls.Add(odaSettings, 0, 3)
        settings.Controls.Add(unfoldingSettings, 0, 4)
        settingsViewport.Controls.Add(settings)
        layout.Controls.Add(settingsViewport, 0, 1)
        actions.Controls.AddRange({stepComponents, convert, print, preview, repair, useResult}) : useResult.Visible = embedded
        layout.Controls.Add(actions, 0, 2) : layout.Controls.Add(note, 0, 3)
        Controls.Add(layout) : AppTheme.Apply(Me)
        AddHandler settingsViewport.SizeChanged, Sub() FitOptions(settings, Math.Max(250, settingsViewport.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 12))
        FitOptions(settings, Math.Max(250, settingsViewport.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 12))
        LoadSettings()
        AddHandler browse.Click, Sub()
                                     Using dialog As New OpenFileDialog With {.Filter = CadBridge.Filter, .CheckFileExists = True}
                                         If dialog.ShowDialog(Me) = DialogResult.OK Then SetSource(dialog.FileName)
                                     End Using
                                 End Sub
        AddHandler destination.Click, Sub()
                                          Using dialog As New FolderBrowserDialog()
                                              If dialog.ShowDialog(Me) = DialogResult.OK Then folder.Text = dialog.SelectedPath
                                          End Using
                                      End Sub
        AddHandler unfold.CheckedChanged, Sub()
                                              face.Items.Clear()
                                              kConfirmed.Checked = False
                                              UpdateFormatControls()
                                              note.Text = "Vali 'Leia tasapinnalised pinnad' uuesti. Lahtivoltimine eeldab üht konstantse paksusega lehtmetalli detaili."
                                          End Sub
        AddHandler inspect.Click, Async Sub() Await GuardAsync(AddressOf InspectAsync)
        AddHandler stepComponents.Click, Sub()
                                             If busy Then Return
                                             Using window As New StepAssemblyForm(source.Text, folder.Text)
                                                 window.ShowDialog(Me)
                                             End Using
                                         End Sub
        AddHandler convert.Click, Async Sub() Await GuardAsync(AddressOf ConvertAsync)
        AddHandler print.Click, Async Sub() Await GuardAsync(AddressOf PrintAsync)
        AddHandler preview.Click, Sub()
                                      Try
                                          Using window As New DrawingCleanerForm()
                                              AddHandler window.Shown, Async Sub() Await window.LoadInputAsync(ResultPath, source.Text)
                                              window.ShowDialog(Me)
                                              If window.ExportedFiles.Count = 1 Then ResultPath = window.ExportedFiles(0)
                                          End Using
                                      Catch ex As Exception
                                          Diagnostics.ShowError(Me, "Puhastaja", ex, ResultPath)
                                      End Try
                                  End Sub
        AddHandler repair.Click, Sub()
                                     Using window As New ContourRepairForm()
                                         AddHandler window.Shown, Async Sub() Await window.LoadInputAsync(ResultPath)
                                         window.ShowDialog(Me)
                                     End Using
                                 End Sub
        AddHandler useResult.Click, Sub() DialogResult = DialogResult.OK
        AddHandler FormClosing, Sub(sender, e) If busy Then e.Cancel = True
        If filename IsNot Nothing Then
            SetSource(filename)
            ' Vaikekaust jääb 7 päeva reegli alla (kasutaja võib sinna ise PDF-i või DXF-i salvestada); antud sihtkausta korral seda ei looda.
            If String.IsNullOrWhiteSpace(destinationFolder) Then folder.Text = DxfSorter.PreparedFolders.NewFolder(deleteOnExit:=False)
        Else
            UpdateFormatControls()
            note.Text = "Vali algfail. Kuvatakse ainult selle vormingu valikud. DXF-i saab kohe avada puhastajas või kontrollida selle kontuure; ettevalmistus on vajalik plokkide ja keerukamate kõverate korral."
        End If
        If Not String.IsNullOrWhiteSpace(destinationFolder) Then folder.Text = destinationFolder
        If outputStem IsNot Nothing Then outputName.Text = outputStem
    End Sub

    Private Shared Function Section() As FlowLayoutPanel
        Return New FlowLayoutPanel With {.Dock = DockStyle.Top, .AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .FlowDirection = FlowDirection.TopDown, .WrapContents = False}
    End Function
    Private Shared Function EngineTable(rows As Integer) As TableLayoutPanel
        Dim table As New TableLayoutPanel With {.Dock = DockStyle.Fill, .AutoSize = True, .ColumnCount = 3, .RowCount = rows}
        table.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize)) : table.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100)) : table.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        For i = 0 To rows - 1 : table.RowStyles.Add(New RowStyle(SizeType.AutoSize)) : Next
        Return table
    End Function
    Private Shared Sub FitOptions(root As Control, width As Integer)
        For Each child As Control In root.Controls
            If TypeOf child Is FlowLayoutPanel Then
                child.MaximumSize = New Size(width, 0)
                child.Width = width
            ElseIf TypeOf child Is CheckBox Then
                child.MaximumSize = New Size(width, 0)
            ElseIf TypeOf child Is Label AndAlso TypeOf root Is FlowLayoutPanel Then
                child.MaximumSize = New Size(width, 0)
            ElseIf TypeOf child Is ComboBox OrElse (TypeOf child Is TextBox AndAlso child.Dock = DockStyle.None) Then
                child.MaximumSize = New Size(width, 0)
            End If
            FitOptions(child, width)
        Next
    End Sub
    Private Function Row(ParamArray items As Object()) As Control
        Dim panel As New FlowLayoutPanel With {.AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .WrapContents = True}
        For Each item In items
            If TypeOf item Is Control Then
                panel.Controls.Add(DirectCast(item, Control))
            Else
                panel.Controls.Add(New Label With {.Text = CStr(item), .AutoSize = True, .Padding = New Padding(0, 5, 0, 0)})
            End If
        Next
        Return panel
    End Function
    Private Sub AddEngineRow(table As TableLayoutPanel, index As Integer, title As String, field As TextBox, isFolder As Boolean)
        Dim button As New Button With {.Text = "Vali…", .AutoSize = True}
        table.Controls.Add(New Label With {.Text = title, .AutoSize = True}, 0, index) : table.Controls.Add(field, 1, index) : table.Controls.Add(button, 2, index)
        AddHandler button.Click, Sub()
                                    If isFolder Then
                                        Using dialog As New FolderBrowserDialog()
                                            If dialog.ShowDialog(Me) = DialogResult.OK Then field.Text = dialog.SelectedPath
                                        End Using
                                    Else
                                        Using dialog As New OpenFileDialog With {.Filter = "Programm (*.exe)|*.exe", .CheckFileExists = True}
                                            If dialog.ShowDialog(Me) = DialogResult.OK Then field.Text = dialog.FileName
                                        End Using
                                    End If
                                    SaveSettings()
                                End Sub
    End Sub
    Private Sub LoadSettings()
        If Not File.Exists(settingsPath) Then Return
        Try
            Using json = JsonDocument.Parse(File.ReadAllText(settingsPath))
                oda.Text = json.RootElement.GetProperty("oda").GetString() : freecad.Text = json.RootElement.GetProperty("freecad").GetString() : sheetmetal.Text = json.RootElement.GetProperty("sheetmetal").GetString()
            End Using
        Catch ex As Exception
            note.Text = "Teisendajate seadistus tuleb uuesti valida: " & ex.Message
            Diagnostics.Record("CAD-i teisendajate seadistuse lugemine", ex)
        End Try
    End Sub
    Private Sub SaveSettings()
        Directory.CreateDirectory(Path.GetDirectoryName(settingsPath))
        File.WriteAllText(settingsPath, JsonSerializer.Serialize(New With {.oda = oda.Text, .freecad = freecad.Text, .sheetmetal = sheetmetal.Text}))
    End Sub
    Private Sub SetSource(filename As String)
        source.Text = filename : face.Items.Clear() : confirmed.Checked = False : kConfirmed.Checked = False
        outputName.Text = Path.GetFileNameWithoutExtension(filename)
        inspectedFilename = Nothing
        If Not {".step", ".stp", ".iges", ".igs"}.Contains(Path.GetExtension(filename).ToLowerInvariant()) Then unfold.Checked = False
        ResultPath = If(Not requireConversion AndAlso Path.GetExtension(filename).Equals(".dxf", StringComparison.OrdinalIgnoreCase), filename, Nothing)
        UpdateFormatControls()
        Select Case Path.GetExtension(filename).ToLowerInvariant()
            Case ".dxf"
                note.Text = If(requireConversion, "DXF vajab enne eraldamist ettevalmistust. Vajuta 'Valmista DXF ette', kontrolli tulemust ja vajuta 'Kasuta DXF-i'. ", "Valitud fail on juba DXF. Puhastamiseks või kontuuride kontrolliks kasuta vastavat nuppu. ") & "Ettevalmistus avab plokid ja lähendab keerukad kõverad sirglõikudeks eraldi failis; algfail säilib."
            Case ".pdf"
                note.Text = "Vektor-PDF-ist tehakse DXF-kontuurid. Kontrolli lehte, mõõtkava ja vajadusel lõikeala. Tekste, täiteid ega pilte ei ekspordita; mõõdujooned võivad alles jääda. Skannitud PDF-i automaatset vektoriseerimist ei tehta. Algfail säilib."
            Case ".dwg"
                note.Text = "DWG-d loeb esmalt sisseehitatud lugeja. Toetamata failide jaoks vali varuteeks ODA File Converter. Pärast importi kontrolli eelvaates ühikuid ja puhasta lõikekontuurid. Algfail säilib; 2D-joonis ei anna automaatselt 3D-painutuste infot."
            Case Else
                note.Text = "Leia ja vali mudeli tasapinnaline lähtepind. Painutuste lahtivoltimiseks märgi vastav valik ja määra FreeCADi ning SheetMetali asukohad. Kontrolli materjali K-tegurit. Algfail säilib; enne lõikamist kontrolli saadud DXF-i."
        End Select
    End Sub
    Private Sub UpdateFormatControls()
        Dim extension = Path.GetExtension(source.Text).ToLowerInvariant()
        Dim isSolid = {".step", ".stp", ".iges", ".igs"}.Contains(extension)
        stepComponents.Visible = {".step", ".stp"}.Contains(extension)
        settings.SuspendLayout()
        pdfOptions.Visible = extension = ".pdf"
        solidOptions.Visible = isSolid
        odaSettings.Visible = extension = ".dwg"
        unfoldingOptions.Visible = isSolid AndAlso unfold.Checked
        unfoldingSettings.Visible = isSolid AndAlso unfold.Checked
        convert.Text = If(extension = ".dxf", "Valmista DXF ette", "Teisenda DXF-iks")
        inspect.Text = If(unfold.Checked, "Leia lahtivoltimise lähtepinnad", "Leia tasapinnalised pinnad")
        inspect.Enabled = isSolid
        unfold.Enabled = isSolid
        Dim ready = ResultPath IsNot Nothing
        preview.Enabled = ready : repair.Enabled = ready : useResult.Enabled = ready : print.Enabled = ready
        settings.ResumeLayout(True)
    End Sub
    Private Async Function GuardAsync(action As Func(Of Task)) As Task
        If busy Then Return
        busy = True
        Diagnostics.EventInfo("Programmi olek", "CadImportForm; busy=True", source.Text, "state_changed")
        settingsViewport.Enabled = False : actions.Enabled = False
        UseWaitCursor = True
        Try
            Await action()
        Catch ex As Exception
            note.Text = ex.Message : Diagnostics.ShowError(Me, "CAD-i teisendamine", ex, source.Text)
        Finally
            busy = False
            Diagnostics.EventInfo("Programmi olek", "CadImportForm; busy=False", source.Text, "state_changed")
            settingsViewport.Enabled = True : actions.Enabled = True
            UpdateFormatControls()
            UseWaitCursor = False
        End Try
    End Function
    Private Async Function InspectAsync() As Task
        inspectedFilename = Nothing
        Dim inputStamp As New FileInfo(source.Text)
        Dim length = inputStamp.Length, modified = inputStamp.LastWriteTimeUtc.Ticks
        If Not {".step", ".stp", ".iges", ".igs"}.Contains(Path.GetExtension(source.Text).ToLowerInvariant()) Then Throw New InvalidOperationException("Vali STEP- või IGES-fail.")
        If {".step", ".stp"}.Contains(Path.GetExtension(source.Text).ToLowerInvariant()) Then
            Using model = JsonDocument.Parse(Await StepBridge.InspectAsync(source.Text))
                If model.RootElement.GetProperty("model_kind").GetString() <> "single_part" Then Throw New InvalidOperationException("STEP sisaldab koostu, mitut keha või mittetahket geomeetriat. Ava 'STEP-detailid ja koostud', eralda komponendid ning vali töötluseks üks tahke detail.")
            End Using
        End If
        Dim text = If(unfold.Checked, Await CadBridge.UnfoldAsync(source.Text, Nothing, freecad.Text, sheetmetal.Text, 1, kfactor.Value, True), Await CadBridge.RunWorkerAsync("faces", source.Text, Nothing))
        Using json = JsonDocument.Parse(text)
            face.Items.Clear()
            For Each f In json.RootElement.GetProperty("faces").EnumerateArray()
                face.Items.Add(New FaceItem(f.GetProperty("face").GetInt32(), f.GetProperty("area_mm2").GetDouble()))
            Next
        End Using
        inputStamp.Refresh()
        If inputStamp.Length <> length OrElse inputStamp.LastWriteTimeUtc.Ticks <> modified Then
            face.Items.Clear()
            Throw New IOException("3D-fail muutus analüüsi ajal. Leia pinnad uuesti.")
        End If
        inspectedFilename = source.Text : inspectedLength = length : inspectedModified = modified
        note.Text = "Vali lähtepind pindala ja numbri järgi. Pinna eksport ei ole 3D-koostu siluett; lahtivoltimine kasutab FreeCADi enda pinnanumbreid."
    End Function
    Private Function OutputPath(suffix As String, extension As String) As String
        If source.Text = "" OrElse folder.Text = "" Then Throw New InvalidOperationException("Vali algfail ja tulemuste kaust.")
        Dim stem = If(String.IsNullOrWhiteSpace(outputName.Text), Path.GetFileNameWithoutExtension(source.Text), outputName.Text.Trim())
        Dim output = Path.Combine(folder.Text, DxfSorter.Drawing.SafeName(stem) & suffix & extension)
        If File.Exists(output) OrElse File.Exists(output & ".import.json") Then Throw New IOException("Fail on olemas: " & output & ". Vali uus kaust.")
        Return output
    End Function
    Private Async Function ConvertAsync() As Task
        If source.Text = "" Then
            Using dialog As New OpenFileDialog With {.Filter = CadBridge.Filter, .CheckFileExists = True}
                If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
                SetSource(dialog.FileName)
            End Using
        End If
        If folder.Text = "" Then
            Using dialog As New FolderBrowserDialog With {.Description = "Vali teisendatud joonise tulemuste kaust"}
                If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
                folder.Text = dialog.SelectedPath
            End Using
        End If
        Directory.CreateDirectory(folder.Text)
        Dim output = OutputPath("_import", ".dxf"), extension = Path.GetExtension(source.Text).ToLowerInvariant(), response As String = Nothing
        SaveSettings()
        Using operation = Diagnostics.BeginOperation("CAD-i import", JsonSerializer.Serialize(New With {.source = source.Text, .output = output, .format = extension, .tolerance = tolerance.Value, .pdf_page = page.Value, .pdf_scale = pdfScale.Value, .pdf_crop = crop.Text, .unfold = unfold.Checked, .base_face = If(TryCast(face.SelectedItem, FaceItem)?.Number, 0), .k_factor = kfactor.Value, .bend_outputs = bendOutputs.Checked, .oda = oda.Text, .freecad = freecad.Text, .sheetmetal = sheetmetal.Text}))
            Select Case extension
                Case ".dwg"
                    Await CadBridge.ConvertDwgAsync(source.Text, output, oda.Text)
                    note.Text = "DWG teisendatud DXF-iks. Kontrolli eelvaates mudeliruumi ja ühikuid."
                Case ".pdf"
                    If Not confirmed.Checked Then Throw New InvalidOperationException("Kontrolli PDF-i mõõtkava ning märgi vastav linnuke.")
                    response = Await CadBridge.RunWorkerAsync("pdf", source.Text, output, {"--page", page.Value.ToString(CultureInfo.InvariantCulture), "--scale", pdfScale.Value.ToString(CultureInfo.InvariantCulture), "--crop", crop.Text, "--tolerance", tolerance.Value.ToString(CultureInfo.InvariantCulture)})
                Case ".step", ".stp", ".iges", ".igs"
                    Dim currentFile As New FileInfo(source.Text)
                    If inspectedFilename <> source.Text OrElse currentFile.Length <> inspectedLength OrElse currentFile.LastWriteTimeUtc.Ticks <> inspectedModified Then
                        face.Items.Clear() : inspectedFilename = Nothing
                        Throw New IOException("3D-faili tuleb uuesti analüüsida: leia pinnad ja vali lähtepind.")
                    End If
                    Dim selected = TryCast(face.SelectedItem, FaceItem)
                    If selected Is Nothing Then Throw New InvalidOperationException("Leia pinnad ja vali lähtepind.")
                    If unfold.Checked Then
                        If Not kConfirmed.Checked Then Throw New InvalidOperationException("Kontrolli K-tegurit ja märgi vastav linnuke.")
                        response = Await CadBridge.UnfoldAsync(source.Text, output, freecad.Text, sheetmetal.Text, selected.Number, kfactor.Value, includeBendOutputs:=bendOutputs.Checked)
                    Else
                        response = Await CadBridge.RunWorkerAsync("face", source.Text, output, {"--face", selected.Number.ToString(), "--tolerance", tolerance.Value.ToString(CultureInfo.InvariantCulture)})
                    End If
                Case ".dxf"
                    Dim input = source.Text
                    If Not Await Task.Run(Function() DxfSorter.DxfPreparation.NeedsNormalization(input)) Then
                        Await Task.Run(Sub() DxfSorter.NativeDxfPreparation.CopyUnmodified(input, output))
                        note.Text = "DXF on juba sobivas vormis. Salvestati muutmata töökoopia: " & output
                        Diagnostics.EventInfo("DXF-i ettevalmistus", "Sisend=" & source.Text & Environment.NewLine & "Väljund=" & output & Environment.NewLine & "Sobiv DXF kopeeriti muutmata; CAD-mootorit ei kasutatud.")
                    ElseIf Await Task.Run(Function() DxfSorter.NativeDxfPreparation.TryPrepareFlatNormals(input, output)) Then
                        note.Text = "Ringide ja kaarte tasandi suund parandati täpselt, CAD-mootorit kasutamata: " & output
                        Diagnostics.EventInfo("DXF-i täpne ettevalmistus", "Sisend=" & source.Text & Environment.NewLine & "Väljund=" & output & Environment.NewLine & "Vastupidise suunaga tasapinnalised ringid/kaared teisendati täpselt. CAD-mootorit ei kasutatud.")
                    Else
                        response = Await CadBridge.RunWorkerAsync("normalize", source.Text, output, {"--tolerance", tolerance.Value.ToString(CultureInfo.InvariantCulture)})
                    End If
                Case Else
                    Throw New NotSupportedException("Selle vormingu import pole toetatud.")
            End Select
            Dim readable = Await Task.Run(Function()
                                              Dim document = DxfSorter.DxfStructureCheck.Load(output)
                                              Return document IsNot Nothing AndAlso document.Entities.All.Any()
                                          End Function)
            If Not readable Then Throw New InvalidDataException("Valmistatud DXF ei ole CAD-lugejaga loetav või mudeliruum on tühi: " & output)
            ResultPath = output : preview.Enabled = True : repair.Enabled = True : useResult.Enabled = True
            If response IsNot Nothing Then
                Using json = JsonDocument.Parse(response)
                    note.Text = "DXF salvestatud: " & output & Environment.NewLine & String.Join(Environment.NewLine, json.RootElement.GetProperty("warnings").EnumerateArray().Select(Function(x) x.GetString()))
                End Using
                File.WriteAllText(output & ".import.json", response)
                Using json = JsonDocument.Parse(response)
                    Dim files As JsonElement
                    If json.RootElement.TryGetProperty("files", files) Then
                        note.Text &= Environment.NewLine & "Loodud failid:" & Environment.NewLine & String.Join(Environment.NewLine, files.EnumerateObject().Select(Function(item) item.Value.GetString()))
                    End If
                End Using
            End If
            note.Text &= Environment.NewLine & "Enne lõikamist ava eelvaade ja kontuuride kontroll."
            operation.Complete("Valmis DXF=" & ResultPath & Environment.NewLine & note.Text)
        End Using
    End Function
    Private Async Function PrintAsync() As Task
        If ResultPath Is Nothing Then Throw New InvalidOperationException("Teisenda kõigepealt DXF-iks või vali puhastatud DXF-fail.")
        Dim output = OutputPath("_puhas", ".pdf")
        Using operation = Diagnostics.BeginOperation("Puhta PDF-i salvestamine", "Sisend=" & ResultPath & "; väljund=" & output)
            Dim response = Await CadBridge.RunWorkerAsync("print", ResultPath, output, {"--tolerance", tolerance.Value.ToString(CultureInfo.InvariantCulture)})
            note.Text = "Puhas vektor-PDF salvestatud: " & output & Environment.NewLine & "PDF on 1:1 millimeetrites; tekste ega täiteid ei lisata. Mõõdujooned eemalda puhastajas enne PDF-i loomist."
            operation.Complete(response)
        End Using
    End Function
    Friend Async Function RunSmokeTestAsync(filename As String, output As String) As Task
        SetSource(filename) : folder.Text = output : confirmed.Checked = True
        PerformLayout()
        AppTheme.CheckButtonLayout(Me)
        If note.Height < CInt(Math.Ceiling(note.Font.GetHeight() * 3)) OrElse note.Bottom > note.Parent.ClientSize.Height Then Throw New InvalidOperationException("CAD-i importimise teateala ei mahu aknasse.")
        Await ConvertAsync()
        Dim document = netDxf.DxfDocument.Load(ResultPath)
        If document Is Nothing OrElse document.Entities.All.Count() = 0 Then Throw New IOException("PDF-i import ei loonud kontuure.")
        Await PrintAsync()
        If Not File.Exists(Path.Combine(output, Path.GetFileNameWithoutExtension(filename) & "_puhas.pdf")) Then Throw New IOException("Puhas PDF puudub.")
    End Function

    Private Class FaceItem
        Public ReadOnly Number As Integer
        Private ReadOnly Area As Double
        Public Sub New(number As Integer, area As Double)
            Me.Number = number : Me.Area = area
        End Sub
        Public Overrides Function ToString() As String
            Return $"Pind {Number} · {Area:0.###} mm²"
        End Function
    End Class
End Class
