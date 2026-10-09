Imports System.Diagnostics
Imports System.Drawing
Imports System.IO
Imports System.Text
Imports System.Text.Json
Imports System.Threading.Tasks
Imports System.Windows.Forms

Public Class StepAssemblyForm
    Inherits Form

    Private ReadOnly source As New TextBox With {.ReadOnly = True, .Dock = DockStyle.Fill}
    Private ReadOnly destination As New TextBox With {.ReadOnly = True, .Dock = DockStyle.Fill}
    Private ReadOnly prefix As New TextBox With {.PlaceholderText = "Soovi korral sinu eesliide", .Dock = DockStyle.Fill}
    Private ReadOnly quantity As New CheckBox With {.Text = "Lisa failinimesse kogus (_2TK)", .Checked = False, .AutoSize = True}
    Private ReadOnly assemblies As New CheckBox With {.Text = "Salvesta ka koostud ja alamkoostud", .Checked = True, .AutoSize = True}
    Private ReadOnly tree As New TreeView With {.Dock = DockStyle.Fill, .HideSelection = False}
    Private ReadOnly status As New TextBox With {.Multiline = True, .ReadOnly = True, .Dock = DockStyle.Fill, .ScrollBars = ScrollBars.Vertical}
    Private ReadOnly exportButton As New Button With {.Text = "Eralda STEP-failid", .AutoSize = True, .Tag = "primary"}
    Private ReadOnly openFileButton As New Button With {.Text = "Ava valitud detail või koost", .AutoSize = True, .Enabled = False}
    Private ReadOnly openFolderButton As New Button With {.Text = "Ava tulemuste kaust", .AutoSize = True, .Enabled = False}
    Private ReadOnly browseSource As New Button With {.Text = "Vali STEP…", .AutoSize = True}
    Private ReadOnly browseDestination As New Button With {.Text = "Vali kaust…", .AutoSize = True}
    Private ReadOnly analyzeButton As New Button With {.Text = "Analüüsi STEP-i", .AutoSize = True}
    Private ReadOnly cutButton As New Button With {.Text = "Lõikekontuur / painutus", .AutoSize = True, .Enabled = False}
    Private modelKind As String
    Private modelPartStem As String
    Private resultFolder As String
    Private busy As Boolean

    Public Sub New(Optional filename As String = Nothing, Optional destinationFolder As String = Nothing, Optional namePrefix As String = Nothing, Optional includeQuantity As Boolean = False)
        AppTheme.Initialize(Me)
        Text = "STEP-detailid ja koostud"
        Size = New Size(1180, 850)
        MinimumSize = New Size(1050, 730)
        StartPosition = FormStartPosition.CenterParent
        Dim layout As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 3, .RowCount = 8, .Padding = New Padding(12)}
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.Absolute, 150))
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.Absolute, 150))
        For index = 0 To 4
            layout.RowStyles.Add(New RowStyle(SizeType.Absolute, 48))
        Next
        layout.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.Absolute, 110))
        layout.Controls.Add(New Label With {.Text = "Algne STEP-fail", .AutoSize = True}, 0, 0)
        layout.Controls.Add(source, 1, 0)
        layout.Controls.Add(browseSource, 2, 0)
        layout.Controls.Add(New Label With {.Text = "Salvestuskaust", .AutoSize = True}, 0, 1)
        layout.Controls.Add(destination, 1, 1)
        layout.Controls.Add(browseDestination, 2, 1)
        layout.Controls.Add(New Label With {.Text = "Eesliide (valikuline)", .AutoSize = True}, 0, 2)
        layout.Controls.Add(prefix, 1, 2)
        layout.Controls.Add(quantity, 1, 3)
        layout.Controls.Add(assemblies, 1, 4)
        layout.Controls.Add(tree, 0, 5)
        layout.SetColumnSpan(tree, 3)
        Dim actions As New FlowLayoutPanel With {.Dock = DockStyle.Fill, .AutoSize = True}
        actions.Controls.AddRange({analyzeButton, exportButton, cutButton, openFileButton, openFolderButton})
        layout.Controls.Add(actions, 0, 6)
        layout.SetColumnSpan(actions, 3)
        layout.Controls.Add(status, 0, 7)
        layout.SetColumnSpan(status, 3)
        Controls.Add(layout)
        AppTheme.Apply(Me)
        status.Text = "Eraldab 3D-detailid ja alamkoostud STEP-failidena ning loob koguste tabeli. Kogus näitab komponendi esinemisi kogu valitud koostus. Vali uus salvestuskaust."
        AddHandler browseSource.Click, Async Sub()
                                          If busy Then Return
                                          Using dialog As New OpenFileDialog With {.Filter = "STEP mudel (*.step;*.stp)|*.step;*.stp", .CheckFileExists = True}
                                              If dialog.ShowDialog(Me) = DialogResult.OK Then Await LoadInputAsync(dialog.FileName)
                                          End Using
                                      End Sub
        AddHandler browseDestination.Click, Sub()
                                               Using dialog As New FolderBrowserDialog With {.Description = "Vali STEP-detailide ja koguste tabeli salvestuskaust", .UseDescriptionForTitle = True}
                                                   If dialog.ShowDialog(Me) = DialogResult.OK Then destination.Text = dialog.SelectedPath
                                               End Using
                                           End Sub
        AddHandler exportButton.Click, AddressOf ExportAssembly
        AddHandler analyzeButton.Click, Async Sub()
                                            If Not busy AndAlso source.Text <> "" Then Await LoadInputAsync(source.Text)
                                        End Sub
        AddHandler tree.AfterSelect, Sub(sender, e)
                                         openFileButton.Enabled = Not busy AndAlso TryCast(e.Node.Tag, String) IsNot Nothing
                                         cutButton.Enabled = Not busy AndAlso CutSource() IsNot Nothing
                                     End Sub
        AddHandler cutButton.Click, Sub()
                                       If busy Then Return
                                       Dim input = CutSource()
                                       If input Is Nothing Then Return
                                       Try
                                           Dim stem = Path.GetFileNameWithoutExtension(input)
                                           If input = source.Text AndAlso modelKind = "single_part" Then stem = DxfSorter.Drawing.SafeName(prefix.Text.Trim() & modelPartStem & If(quantity.Checked, "_1TK", ""))
                                           Using window As New CadImportForm(input, destinationFolder:=destination.Text, outputStem:=stem)
                                               window.ShowDialog(Me)
                                           End Using
                                       Catch ex As Exception
                                           Diagnostics.ShowError(Me, "STEP-i lõikekontuur või painutus", ex, CutSource())
                                       End Try
                                   End Sub
        AddHandler openFileButton.Click, Sub() OpenSelectedFile()
        AddHandler tree.NodeMouseDoubleClick, Sub(sender, e)
                                                  tree.SelectedNode = e.Node
                                                  OpenSelectedFile()
                                              End Sub
        AddHandler openFolderButton.Click, Sub() OpenPath(resultFolder)
        AddHandler FormClosing, Sub(sender, e)
                                    If busy Then
                                        e.Cancel = True
                                        status.Text = "Oota, kuni STEP-koostu töötlemine lõpeb."
                                    End If
                                End Sub
        If destinationFolder IsNot Nothing Then destination.Text = destinationFolder
        If namePrefix IsNot Nothing Then prefix.Text = namePrefix
        quantity.Checked = includeQuantity
        If filename IsNot Nothing Then AddHandler Shown, Async Sub() Await LoadInputAsync(filename)
    End Sub

    Friend Async Function LoadInputAsync(filename As String, Optional throwOnError As Boolean = False) As Task
        If busy Then Return
        source.Text = filename : modelKind = Nothing : modelPartStem = Nothing : resultFolder = Nothing : tree.Nodes.Clear()
        SetBusy(True)
        status.Text = "Analüüsin STEP-i: detailid, koostustruktuur, nimed ja geomeetria…"
        Try
            Using report = JsonDocument.Parse(Await StepBridge.InspectAsync(filename))
                Dim root = report.RootElement
                modelKind = root.GetProperty("model_kind").GetString()
                For Each definition In root.GetProperty("definitions").EnumerateArray()
                    Dim kind = definition.GetProperty("kind").GetString()
                    If kind = "part" AndAlso modelKind = "single_part" Then modelPartStem = definition.GetProperty("filename_stem").GetString()
                    tree.Nodes.Add(New TreeNode(definition.GetProperty("name").GetString() & " — " & If(kind = "part", "Detail", "Koost") & "; " & definition.GetProperty("quantity").GetInt32().ToString() & " TK") With {.Name = kind})
                Next
                Select Case modelKind
                    Case "single_part"
                        status.Text = "Tuvastatud üks detail. Eraldamine pole lõikekontuuri või painutuse jaoks vajalik: vajuta 'Lõikekontuur / painutus'. STEP-i nime ja koguste tabeli salvestamiseks kasuta eraldamist."
                    Case "assembly"
                        status.Text = "Tuvastatud koost. Eralda STEP-detailid, vali puust detail ning vajuta 'Lõikekontuur / painutus'. Kogused lähtuvad komponentide esinemistest."
                    Case "multiple_parts"
                        status.Text = "Fail sisaldab mitut keha või eraldi detaili. Eralda komponendid ja vali töötluseks üks detail. Ühe mitmekehalise detaili kehad vajavad CAD-is eraldi valimist."
                    Case Else
                        status.Text = "Failis ei leitud tahkeid kehi. Kontrolli CAD-programmis pindade ja kehade struktuuri."
                End Select
                status.Text &= Environment.NewLine & "Lehtmetalli geomeetriline vihje ei kinnita lahtivolditavust; lähtepind ja K-tegur valitakse eraldi." & Environment.NewLine & String.Join(Environment.NewLine, root.GetProperty("warnings").EnumerateArray().Select(Function(item) item.GetString()))
            End Using
        Catch ex As Exception
            status.Text = "STEP-i analüüs ebaõnnestus: " & ex.Message
            If throwOnError Then Throw
            Diagnostics.ShowError(Me, "STEP-i analüüs", ex, filename)
        Finally
            SetBusy(False)
        End Try
    End Function

    Private Function CutSource() As String
        If tree.SelectedNode IsNot Nothing AndAlso tree.SelectedNode.Name = "part" Then
            Dim exported = TryCast(tree.SelectedNode.Tag, String)
            If exported IsNot Nothing Then Return exported
        End If
        Return If(modelKind = "single_part", source.Text, Nothing)
    End Function

    Private Sub SetBusy(value As Boolean)
        busy = value
        Diagnostics.EventInfo("Programmi olek", "StepAssemblyForm; busy=" & value.ToString(), source.Text, "state_changed")
        For Each control As Control In New Control() {browseSource, browseDestination, prefix, quantity, assemblies, exportButton, analyzeButton}
            control.Enabled = Not value
        Next
        openFileButton.Enabled = Not value AndAlso tree.SelectedNode IsNot Nothing AndAlso TryCast(tree.SelectedNode.Tag, String) IsNot Nothing
        openFolderButton.Enabled = Not value AndAlso resultFolder IsNot Nothing
        cutButton.Enabled = Not value AndAlso CutSource() IsNot Nothing
        UseWaitCursor = value
    End Sub

    Private Async Sub ExportAssembly(sender As Object, e As EventArgs)
        If busy Then Return
        Try
            If source.Text = "" OrElse destination.Text = "" Then
                MessageBox.Show(Me, "Vali kõigepealt STEP-fail ja salvestuskaust.")
                Return
            End If
            Dim input = source.Text, output = destination.Text, namePrefix = prefix.Text
            Dim includeQuantity = quantity.Checked, includeAssemblies = assemblies.Checked
            tree.Nodes.Clear()
            resultFolder = Nothing
            SetBusy(True)
            status.Text = "Loen STEP-koostu, säilitan nimed ja eraldan komponente… Suur koost võib võtta mitu minutit."
            Try
                Await RunEngineAsync(input, output, namePrefix, includeQuantity, includeAssemblies)
                ShowManifest(output)
                resultFolder = output
            Finally
                SetBusy(False)
            End Try
        Catch ex As Exception
            status.Text = "STEP-i eraldamine ebaõnnestus: " & ex.Message
            Diagnostics.ShowError(Me, "STEP-i eraldamine ebaõnnestus", ex, source.Text)
        End Try
    End Sub

    Friend Shared Async Function RunEngineAsync(input As String, output As String, namePrefix As String, includeQuantity As Boolean, includeAssemblies As Boolean) As Task
        Await StepBridge.SplitAsync(input, output, namePrefix, includeQuantity, includeAssemblies)
    End Function

    Private Sub ShowManifest(folder As String)
        Using manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "step-manifest.json"), Encoding.UTF8))
            Dim root = manifest.RootElement
            Dim definitions As New Dictionary(Of String, JsonElement)(StringComparer.Ordinal)
            For Each definition In root.GetProperty("definitions").EnumerateArray()
                definitions.Add(definition.GetProperty("id").GetString(), definition)
            Next
            Dim nodes As New Dictionary(Of String, TreeNode)(StringComparer.Ordinal)
            ' The manifest tree replaces the flat inspection list from LoadInputAsync.
            tree.Nodes.Clear()
            Dim partCount = 0, assemblyCount = 0
            For Each definition In definitions.Values
                If definition.GetProperty("kind").GetString() = "part" Then
                    partCount += 1
                Else
                    assemblyCount += 1
                End If
            Next
            For Each occurrence In root.GetProperty("occurrences").EnumerateArray()
                Dim definition = definitions(occurrence.GetProperty("definition").GetString())
                Dim kind = If(definition.GetProperty("kind").GetString() = "assembly", "Koost", "Detail")
                Dim node As New TreeNode(occurrence.GetProperty("name").GetString() & " — " & kind & "; kokku " & definition.GetProperty("quantity").GetInt32().ToString() & " TK") With {.Name = definition.GetProperty("kind").GetString()}
                Dim file = definition.GetProperty("file")
                If file.ValueKind = JsonValueKind.String Then node.Tag = Path.Combine(folder, file.GetString().Replace("/"c, Path.DirectorySeparatorChar))
                Dim parent = occurrence.GetProperty("parent")
                If parent.ValueKind = JsonValueKind.Null Then
                    tree.Nodes.Add(node)
                Else
                    nodes(parent.GetString()).Nodes.Add(node)
                End If
                nodes.Add(occurrence.GetProperty("path").GetString(), node)
            Next
            For Each node As TreeNode In tree.Nodes
                node.Expand()
            Next
            Dim warnings = root.GetProperty("warnings").EnumerateArray().Select(Function(item) item.GetString())
            status.Text = $"Valmis: {partCount} erinevat detaili ja {assemblyCount} koostu; komponentide paigutused säilivad koostufailides." & Environment.NewLine &
                          "Koguste tabel: step-manifest.csv. Vali puus detail või alamkoost ja vajuta 'Ava valitud detail või koost'." & Environment.NewLine & String.Join(Environment.NewLine, warnings)
        End Using
    End Sub

    Private Sub OpenSelectedFile()
        If busy OrElse tree.SelectedNode Is Nothing Then Return
        Dim filename = TryCast(tree.SelectedNode.Tag, String)
        If filename IsNot Nothing Then OpenPath(filename)
    End Sub

    Friend Async Function RunSmokeTestAsync(filename As String, folder As String) As Task
        AppTheme.CheckButtonLayout(Me)
        Await LoadInputAsync(filename, True)
        If modelKind <> "assembly" Then Throw New InvalidDataException("STEP-näidis peab tuvastuma koostuna.")
        destination.Text = folder
        SetBusy(True)
        Try
            Await RunEngineAsync(filename, folder, "-TEST_", True, True)
            ShowManifest(folder)
            resultFolder = folder
            If tree.Nodes.Count <> 1 OrElse tree.GetNodeCount(True) <> 8 Then Throw New InvalidDataException("STEP-näidis peab kuvama 8 esinemisega koostupuu.")
            Dim exported = Directory.GetFiles(folder, "*.step", SearchOption.AllDirectories)
            If exported.Length <> 4 OrElse Not exported.Any(Function(name) name.EndsWith("_4TK.step", StringComparison.Ordinal)) Then Throw New InvalidDataException("STEP-näidis peab eksportima 2 detaili ja 2 koostu õigete kogustega.")
            tree.SelectedNode = tree.Nodes.Cast(Of TreeNode)().SelectMany(Function(node) Descendants(node)).First(Function(node) node.Name = "part" AndAlso TypeOf node.Tag Is String)
        Finally
            SetBusy(False)
        End Try
        If Not openFolderButton.Enabled Then Throw New InvalidOperationException("STEP tulemuste kausta peab saama avada.")
        If Not cutButton.Enabled Then Throw New InvalidOperationException("Eraldatud detaili lõikekontuuri ja painutuse tööriist peab olema kättesaadav.")
        Dim singlePart = CutSource()
        Await LoadInputAsync(singlePart, True)
        If modelKind <> "single_part" OrElse Not cutButton.Enabled Then Throw New InvalidOperationException("Üksik STEP-detail peab avanema otse lõikekontuuri ja painutuse töövoogu.")
    End Function

    Private Shared Iterator Function Descendants(node As TreeNode) As IEnumerable(Of TreeNode)
        Yield node
        For Each child As TreeNode In node.Nodes
            For Each descendant In Descendants(child) : Yield descendant : Next
        Next
    End Function

    Private Sub OpenPath(filename As String)
        Try
            If filename IsNot Nothing Then Process.Start(New ProcessStartInfo(filename) With {.UseShellExecute = True})
        Catch ex As Exception
            Diagnostics.ShowError(Me, "Faili või kausta avamine ebaõnnestus", ex)
        End Try
    End Sub
End Class
