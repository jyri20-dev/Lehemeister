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
    Private resultFolder As String
    Private busy As Boolean

    Public Sub New()
        AppTheme.Initialize(Me)
        Text = "STEP-koostude eraldamine"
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
        layout.RowStyles.Add(New RowStyle(SizeType.Absolute, 56))
        layout.RowStyles.Add(New RowStyle(SizeType.Absolute, 110))
        layout.Controls.Add(New Label With {.Text = "Algne STEP-koost", .AutoSize = True}, 0, 0)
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
        actions.Controls.AddRange({exportButton, openFileButton, openFolderButton})
        layout.Controls.Add(actions, 0, 6)
        layout.SetColumnSpan(actions, 3)
        layout.Controls.Add(status, 0, 7)
        layout.SetColumnSpan(status, 3)
        Controls.Add(layout)
        AppTheme.Apply(Me)
        status.Text = "Eraldab 3D-detailid ja alamkoostud STEP-failidena ning loob koguste tabeli. Kogus näitab komponendi esinemisi kogu valitud koostus. Vali uus salvestuskaust."
        AddHandler browseSource.Click, Sub()
                                          Using dialog As New OpenFileDialog With {.Filter = "STEP mudel (*.step;*.stp)|*.step;*.stp", .CheckFileExists = True}
                                              If dialog.ShowDialog(Me) = DialogResult.OK Then source.Text = dialog.FileName
                                          End Using
                                      End Sub
        AddHandler browseDestination.Click, Sub()
                                               Using dialog As New FolderBrowserDialog With {.Description = "Vali STEP-detailide ja koguste tabeli salvestuskaust", .UseDescriptionForTitle = True}
                                                   If dialog.ShowDialog(Me) = DialogResult.OK Then destination.Text = dialog.SelectedPath
                                               End Using
                                           End Sub
        AddHandler exportButton.Click, AddressOf ExportAssembly
        AddHandler tree.AfterSelect, Sub(sender, e) openFileButton.Enabled = Not busy AndAlso TryCast(e.Node.Tag, String) IsNot Nothing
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
    End Sub

    Private Sub SetBusy(value As Boolean)
        busy = value
        For Each control As Control In New Control() {browseSource, browseDestination, prefix, quantity, assemblies, exportButton}
            control.Enabled = Not value
        Next
        openFileButton.Enabled = Not value AndAlso tree.SelectedNode IsNot Nothing AndAlso TryCast(tree.SelectedNode.Tag, String) IsNot Nothing
        openFolderButton.Enabled = Not value AndAlso resultFolder IsNot Nothing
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
            Diagnostics.ShowError(Me, "STEP-i eraldamine ebaõnnestus", ex)
        End Try
    End Sub

    Friend Shared Async Function RunEngineAsync(input As String, output As String, namePrefix As String, includeQuantity As Boolean, includeAssemblies As Boolean) As Task
        input = Path.GetFullPath(input)
        output = Path.GetFullPath(output)
        Dim engineFolder = Path.Combine(AppContext.BaseDirectory, "StepTools")
        Dim python = Path.Combine(engineFolder, "runtime", "python.exe")
        Dim worker = Path.Combine(engineFolder, "step_splitter.py")
        If Not File.Exists(python) OrElse Not File.Exists(worker) Then
            Throw New InvalidOperationException("STEP-mootor puudub. Kasuta täielikku Windowsi ZIP-paketti või loo programm Build-Exe.cmd abil ilma -SkipStepEngine valikuta.")
        End If
        Dim start As New ProcessStartInfo With {
            .FileName = python, .UseShellExecute = False, .CreateNoWindow = True,
            .RedirectStandardOutput = True, .RedirectStandardError = True,
            .StandardOutputEncoding = Encoding.UTF8, .StandardErrorEncoding = Encoding.UTF8,
            .WorkingDirectory = engineFolder
        }
        For Each argument In {"-I", "-X", "utf8", worker, "--input", input, "--output", output}
            start.ArgumentList.Add(argument)
        Next
        start.ArgumentList.Add("--prefix=" & namePrefix)
        If includeQuantity Then start.ArgumentList.Add("--include-quantity")
        If includeAssemblies Then start.ArgumentList.Add("--include-assemblies")
        Using process As New Process With {.StartInfo = start}
            If Not process.Start() Then Throw New IOException("STEP-mootorit ei saanud käivitada.")
            Dim stdoutTask = process.StandardOutput.ReadToEndAsync()
            Dim stderrTask = process.StandardError.ReadToEndAsync()
            Await process.WaitForExitAsync()
            Dim stdout = Await stdoutTask
            Diagnostics.EventInfo("STEP-mootor", "Sisend=" & input & "; väljund=" & output & Environment.NewLine & stdout)
            Dim stderr = Await stderrTask
            Try
                Using response = JsonDocument.Parse(stdout.Trim())
                    If process.ExitCode = 0 AndAlso response.RootElement.GetProperty("ok").GetBoolean() Then Return
                    Dim errorText As JsonElement
                    If response.RootElement.TryGetProperty("error", errorText) Then Throw New IOException(errorText.GetString())
                End Using
            Catch ex As JsonException
                ' Preserve the worker diagnostics if startup failed before JSON was available.
            End Try
            Throw New IOException("STEP-mootor lõpetas veaga " & process.ExitCode.ToString() & ". " & stderr & " " & stdout)
        End Using
    End Function

    Private Sub ShowManifest(folder As String)
        Using manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "step-manifest.json"), Encoding.UTF8))
            Dim root = manifest.RootElement
            Dim definitions As New Dictionary(Of String, JsonElement)(StringComparer.Ordinal)
            For Each definition In root.GetProperty("definitions").EnumerateArray()
                definitions.Add(definition.GetProperty("id").GetString(), definition)
            Next
            Dim nodes As New Dictionary(Of String, TreeNode)(StringComparer.Ordinal)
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
                Dim node As New TreeNode(occurrence.GetProperty("name").GetString() & " — " & kind & "; kokku " & definition.GetProperty("quantity").GetInt32().ToString() & " TK")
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
        source.Text = filename
        destination.Text = folder
        SetBusy(True)
        Try
            Await RunEngineAsync(filename, folder, "-TEST_", True, True)
            ShowManifest(folder)
            resultFolder = folder
            If tree.Nodes.Count <> 1 OrElse tree.GetNodeCount(True) <> 8 Then Throw New InvalidDataException("STEP-näidis peab kuvama 8 esinemisega koostupuu.")
            Dim exported = Directory.GetFiles(folder, "*.step", SearchOption.AllDirectories)
            If exported.Length <> 4 OrElse Not exported.Any(Function(name) name.EndsWith("_4TK.step", StringComparison.Ordinal)) Then Throw New InvalidDataException("STEP-näidis peab eksportima 2 detaili ja 2 koostu õigete kogustega.")
        Finally
            SetBusy(False)
        End Try
        If Not openFolderButton.Enabled Then Throw New InvalidOperationException("STEP tulemuste kausta peab saama avada.")
    End Function

    Private Sub OpenPath(filename As String)
        Try
            If filename IsNot Nothing Then Process.Start(New ProcessStartInfo(filename) With {.UseShellExecute = True})
        Catch ex As Exception
            Diagnostics.ShowError(Me, "Faili või kausta avamine ebaõnnestus", ex)
        End Try
    End Sub
End Class
