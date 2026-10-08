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
    Private ReadOnly page As New NumericUpDown With {.Minimum = 1, .Maximum = 10000, .Value = 1, .Width = 100}
    Private ReadOnly pdfScale As New NumericUpDown With {.Minimum = 0.0001D, .Maximum = 10000, .Value = 1, .DecimalPlaces = 4, .Width = 120}
    Private ReadOnly tolerance As New NumericUpDown With {.Minimum = 0.0001D, .Maximum = 10, .Value = 0.01D, .DecimalPlaces = 4, .Width = 120}
    Private ReadOnly crop As New TextBox With {.Width = 250, .PlaceholderText = "Valikuline x1,y1,x2,y2 (PDF-punktid)"}
    Private ReadOnly confirmed As New CheckBox With {.Text = "PDF-i mõõtkava kontrollitud (1 = joonise tegelik suurus)", .AutoSize = True}
    Private ReadOnly face As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = 530}
    Private ReadOnly unfold As New CheckBox With {.Text = "Painutustega lehtmetalli lahtivoltimine (FreeCAD + SheetMetal)", .AutoSize = True}
    Private ReadOnly kConfirmed As New CheckBox With {.Text = "K-tegur kontrollitud vastavalt materjalile ja painutusele", .AutoSize = True}
    Private ReadOnly kfactor As New NumericUpDown With {.Minimum = 0.01D, .Maximum = 0.5D, .Value = 0.4D, .DecimalPlaces = 3, .Increment = 0.01D, .Width = 100}
    Private ReadOnly oda As New TextBox With {.Dock = DockStyle.Fill}
    Private ReadOnly freecad As New TextBox With {.Dock = DockStyle.Fill}
    Private ReadOnly sheetmetal As New TextBox With {.Dock = DockStyle.Fill}
    Private ReadOnly inspect As New Button With {.Text = "Leia tasapinnalised pinnad", .AutoSize = True}
    Private ReadOnly convert As New Button With {.Text = "Teisenda DXF-iks", .AutoSize = True, .Tag = "primary"}
    Private ReadOnly print As New Button With {.Text = "Salvesta puhas PDF (1:1)", .AutoSize = True}
    Private ReadOnly preview As New Button With {.Text = "Eelvaade ja puhastamine", .AutoSize = True, .Enabled = False}
    Private ReadOnly repair As New Button With {.Text = "Kontuuride kontroll", .AutoSize = True, .Enabled = False}
    Private ReadOnly useResult As New Button With {.Text = "Kasuta DXF-i", .AutoSize = True, .Enabled = False}
    Private ReadOnly note As New TextBox With {.Multiline = True, .ReadOnly = True, .Dock = DockStyle.Fill, .ScrollBars = ScrollBars.Vertical}
    Private ReadOnly options As New FlowLayoutPanel With {.Dock = DockStyle.Fill, .AutoSize = True, .FlowDirection = FlowDirection.TopDown, .WrapContents = False}
    Private ReadOnly settingsPath As String = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DxfSorter", "cad-tools.json")
    Private busy As Boolean
    Public Property ResultPath As String
    Private ReadOnly embedded As Boolean
    Private ReadOnly requireConversion As Boolean

    Public Sub New(Optional filename As String = Nothing, Optional requireConversion As Boolean = False)
        AppTheme.Initialize(Me)
        embedded = filename IsNot Nothing
        Me.requireConversion = requireConversion
        Text = "CAD import ja PDF"
        Size = New Size(1250, 900) : MinimumSize = New Size(1050, 720)
        StartPosition = FormStartPosition.CenterParent
        Dim layout As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 6, .Padding = New Padding(20)}
        layout.RowStyles.Add(New RowStyle(SizeType.Absolute, 95))
        For i = 1 To 4 : layout.RowStyles.Add(New RowStyle(SizeType.AutoSize)) : Next
        layout.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        layout.Controls.Add(AppTheme.Header("CAD import ja PDF", "DWG → DXF · vektor-PDF → lõikekontuurid · STEP/IGES → tasapinnaline pind või lehtmetalli lahtivoltimine"), 0, 0)
        Dim paths As New TableLayoutPanel With {.Dock = DockStyle.Fill, .AutoSize = True, .ColumnCount = 3, .RowCount = 2}
        paths.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize)) : paths.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100)) : paths.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        Dim browse As New Button With {.Text = "Vali CAD / PDF…", .AutoSize = True}
        Dim destination As New Button With {.Text = "Vali kaust…", .AutoSize = True}
        paths.Controls.Add(New Label With {.Text = "Algfail", .AutoSize = True}, 0, 0) : paths.Controls.Add(source, 1, 0) : paths.Controls.Add(browse, 2, 0)
        paths.Controls.Add(New Label With {.Text = "Tulemuste kaust", .AutoSize = True}, 0, 1) : paths.Controls.Add(folder, 1, 1) : paths.Controls.Add(destination, 2, 1)
        layout.Controls.Add(paths, 0, 1)
        options.Controls.Add(Row("PDF-i leht", page, "Mõõtkava kordaja", pdfScale, "Tolerants (DXF: ühik; PDF/3D: mm)", tolerance))
        options.Controls.Add(crop) : options.Controls.Add(confirmed)
        options.Controls.Add(Row("3D lähtepind", face, "", inspect))
        options.Controls.Add(unfold) : options.Controls.Add(Row("ANSI K-tegur", kfactor)) : options.Controls.Add(kConfirmed)
        layout.Controls.Add(options, 0, 2)
        Dim engines As New TableLayoutPanel With {.Dock = DockStyle.Fill, .AutoSize = True, .ColumnCount = 3, .RowCount = 3}
        engines.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize)) : engines.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100)) : engines.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        AddEngineRow(engines, 0, "ODA File Converter.exe", oda, False)
        AddEngineRow(engines, 1, "FreeCAD.exe", freecad, False)
        AddEngineRow(engines, 2, "SheetMetal tööpingi kaust", sheetmetal, True)
        layout.Controls.Add(engines, 0, 3)
        Dim actions As New FlowLayoutPanel With {.Dock = DockStyle.Fill, .AutoSize = True}
        actions.Controls.AddRange({convert, print, preview, repair, useResult}) : useResult.Visible = embedded
        layout.Controls.Add(actions, 0, 4) : layout.Controls.Add(note, 0, 5)
        Controls.Add(layout) : AppTheme.Apply(Me)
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
                                              note.Text = "Vali 'Leia tasapinnalised pinnad' uuesti. Lahtivoltimine eeldab üht konstantse paksusega lehtmetalli detaili."
                                          End Sub
        AddHandler inspect.Click, Async Sub() Await GuardAsync(AddressOf InspectAsync)
        AddHandler convert.Click, Async Sub() Await GuardAsync(AddressOf ConvertAsync)
        AddHandler print.Click, Async Sub() Await GuardAsync(AddressOf PrintAsync)
        AddHandler preview.Click, Sub()
                                      Try
                                          Using window As New DrawingCleanerForm()
                                              AddHandler window.Shown, Async Sub() Await window.LoadInputAsync(ResultPath)
                                              window.ShowDialog(Me)
                                              If window.ExportedFiles.Count = 1 Then ResultPath = window.ExportedFiles(0)
                                          End Using
                                      Catch ex As Exception
                                          Diagnostics.ShowError(Me, "Puhastaja", ex)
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
            folder.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DxfSorter", "Prepared", Guid.NewGuid().ToString("N"))
        End If
    End Sub

    Private Function Row(ParamArray items As Object()) As Control
        Dim panel As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = True}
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
        End Try
    End Sub
    Private Sub SaveSettings()
        Directory.CreateDirectory(Path.GetDirectoryName(settingsPath))
        File.WriteAllText(settingsPath, JsonSerializer.Serialize(New With {.oda = oda.Text, .freecad = freecad.Text, .sheetmetal = sheetmetal.Text}))
    End Sub
    Private Sub SetSource(filename As String)
        source.Text = filename : face.Items.Clear() : confirmed.Checked = False
        ResultPath = If(Not requireConversion AndAlso Path.GetExtension(filename).Equals(".dxf", StringComparison.OrdinalIgnoreCase), filename, Nothing)
        preview.Enabled = ResultPath IsNot Nothing : repair.Enabled = preview.Enabled : useResult.Enabled = preview.Enabled
        Dim extension = Path.GetExtension(filename).ToLowerInvariant()
        inspect.Enabled = {".step", ".stp", ".iges", ".igs"}.Contains(extension)
        unfold.Enabled = inspect.Enabled
        note.Text = "Algfail säilib. DXF-i teisendamine avab plokid ja lähendab kõverad sirglõikudeks; infotekstid säilivad, täited, pildid ja abipunktid jäetakse välja. PDF-i tekste, täiteid ja pilte ei ekspordita; mõõdujooned võivad alles jääda. Pärast teisendamist kontrolli ja puhasta kontuurid. Skannitud PDF-i automaatset vektoriseerimist ei tehta."
    End Sub
    Private Async Function GuardAsync(action As Func(Of Task)) As Task
        If busy Then Return
        busy = True :
        For Each child As Control In Controls
            If TypeOf child Is TableLayoutPanel Then
                For Each section As Control In child.Controls
                    If section IsNot note Then section.Enabled = False
                Next
            End If
        Next
        UseWaitCursor = True
        Try
            Await action()
        Catch ex As Exception
            note.Text = ex.Message : Diagnostics.ShowError(Me, "CAD-i teisendamine", ex)
        Finally
            busy = False
            For Each child As Control In Controls
                If TypeOf child Is TableLayoutPanel Then
                    For Each section As Control In child.Controls : section.Enabled = True : Next
                End If
            Next
            UseWaitCursor = False
        End Try
    End Function
    Private Async Function InspectAsync() As Task
        If Not {".step", ".stp", ".iges", ".igs"}.Contains(Path.GetExtension(source.Text).ToLowerInvariant()) Then Throw New InvalidOperationException("Vali STEP- või IGES-fail.")
        Dim text = If(unfold.Checked, Await CadBridge.UnfoldAsync(source.Text, Nothing, freecad.Text, sheetmetal.Text, 1, kfactor.Value, True), Await CadBridge.RunWorkerAsync("faces", source.Text, Nothing))
        Using json = JsonDocument.Parse(text)
            face.Items.Clear()
            For Each f In json.RootElement.GetProperty("faces").EnumerateArray()
                face.Items.Add(New FaceItem(f.GetProperty("face").GetInt32(), f.GetProperty("area_mm2").GetDouble()))
            Next
        End Using
        note.Text = "Vali lähtepind pindala ja numbri järgi. Pinna eksport ei ole 3D-koostu siluett; lahtivoltimine kasutab FreeCADi enda pinnanumbreid."
    End Function
    Private Function OutputPath(suffix As String, extension As String) As String
        If source.Text = "" OrElse folder.Text = "" Then Throw New InvalidOperationException("Vali algfail ja tulemuste kaust.")
        Dim output = Path.Combine(folder.Text, Path.GetFileNameWithoutExtension(source.Text) & suffix & extension)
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
        Select Case extension
            Case ".dwg"
                Await CadBridge.ConvertDwgAsync(source.Text, output, oda.Text)
                note.Text = "DWG teisendatud DXF-iks. Kontrolli eelvaates mudeliruumi ja ühikuid."
            Case ".pdf"
                If Not confirmed.Checked Then Throw New InvalidOperationException("Kontrolli PDF-i mõõtkava ning märgi vastav linnuke.")
                response = Await CadBridge.RunWorkerAsync("pdf", source.Text, output, {"--page", page.Value.ToString(CultureInfo.InvariantCulture), "--scale", pdfScale.Value.ToString(CultureInfo.InvariantCulture), "--crop", crop.Text, "--tolerance", tolerance.Value.ToString(CultureInfo.InvariantCulture)})
            Case ".step", ".stp", ".iges", ".igs"
                Dim selected = TryCast(face.SelectedItem, FaceItem)
                If selected Is Nothing Then Throw New InvalidOperationException("Leia pinnad ja vali lähtepind.")
                If unfold.Checked Then
                    If Not kConfirmed.Checked Then Throw New InvalidOperationException("Kontrolli K-tegurit ja märgi vastav linnuke.")
                    response = Await CadBridge.UnfoldAsync(source.Text, output, freecad.Text, sheetmetal.Text, selected.Number, kfactor.Value)
                Else
                    response = Await CadBridge.RunWorkerAsync("face", source.Text, output, {"--face", selected.Number.ToString(), "--tolerance", tolerance.Value.ToString(CultureInfo.InvariantCulture)})
                End If
            Case ".dxf"
                response = Await CadBridge.RunWorkerAsync("normalize", source.Text, output, {"--tolerance", tolerance.Value.ToString(CultureInfo.InvariantCulture)})
            Case Else
                Throw New NotSupportedException("Selle vormingu import pole toetatud.")
        End Select
        ResultPath = output : preview.Enabled = True : repair.Enabled = True : useResult.Enabled = True
        If response IsNot Nothing Then
            Using json = JsonDocument.Parse(response)
                note.Text = "DXF salvestatud: " & output & Environment.NewLine & String.Join(Environment.NewLine, json.RootElement.GetProperty("warnings").EnumerateArray().Select(Function(x) x.GetString()))
            End Using
            File.WriteAllText(output & ".import.json", response)
        End If
        note.Text &= Environment.NewLine & "Enne lõikamist ava eelvaade ja kontuuride kontroll."
    End Function
    Private Async Function PrintAsync() As Task
        If ResultPath Is Nothing Then Throw New InvalidOperationException("Teisenda kõigepealt DXF-iks või vali puhastatud DXF-fail.")
        Dim output = OutputPath("_puhas", ".pdf")
        Dim response = Await CadBridge.RunWorkerAsync("print", ResultPath, output, {"--tolerance", tolerance.Value.ToString(CultureInfo.InvariantCulture)})
        note.Text = "Puhas vektor-PDF salvestatud: " & output & Environment.NewLine & "PDF on 1:1 millimeetrites; tekste ega täiteid ei lisata. Mõõdujooned eemalda puhastajas enne PDF-i loomist."
    End Function
    Friend Async Function RunSmokeTestAsync(filename As String, output As String) As Task
        AppTheme.CheckButtonLayout(Me)
        SetSource(filename) : folder.Text = output : confirmed.Checked = True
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
