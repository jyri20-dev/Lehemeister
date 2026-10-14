Imports System.Diagnostics
Imports System.IO
Imports System.Text
Imports System.Text.Json
Imports System.Threading.Tasks
Imports System.Windows.Forms

Friend Module CadBridge
    Public Const Filter As String = "CAD ja PDF (*.dxf;*.dwg;*.pdf;*.step;*.stp;*.iges;*.igs)|*.dxf;*.dwg;*.pdf;*.step;*.stp;*.iges;*.igs|DXF (*.dxf)|*.dxf|DWG (*.dwg)|*.dwg|PDF (*.pdf)|*.pdf|3D STEP / IGES|*.step;*.stp;*.iges;*.igs"
    Public Function Prepare(owner As IWin32Window, filename As String, Optional force As Boolean = False) As String
        Diagnostics.ObserveFile(filename, "CAD-i ettevalmistuse sisend")
        If Not force AndAlso Path.GetExtension(filename).Equals(".dxf", StringComparison.OrdinalIgnoreCase) Then Return filename
        Using window As New CadImportForm(filename, force)
            If window.ShowDialog(owner) <> DialogResult.OK Then Throw New OperationCanceledException("CAD-i import katkestati.")
            Return window.ResultPath
        End Using
    End Function

    Public Function NeedsNormalization(filename As String) As Boolean
        Return DxfSorter.DxfPreparation.NeedsNormalization(filename)
    End Function

    Public Async Function RunWorkerAsync(mode As String, input As String, output As String, Optional extra As String() = Nothing) As Task(Of String)
        Dim engine = DxfSorter.CadEngineLocator.Resolve(AppContext.BaseDirectory, "CadTools/cad_worker.py", Environment.GetEnvironmentVariable(DxfSorter.CadEngineLocator.HomeVariable))
        Dim python = engine.Python, worker = engine.Worker
        Diagnostics.EventInfo("CAD-mootori asukoht", "Python=" & python & "; skript=" & worker)
        Dim arguments As New List(Of String) From {"-I", "-X", "utf8", worker, mode, "--input", input}
        If output IsNot Nothing Then arguments.AddRange({"--output", output})
        If extra IsNot Nothing Then arguments.AddRange(extra)
        Diagnostics.EventInfo("CAD-mootor " & mode, "Sisend=" & input & "; väljund=" & output)
        Dim stdout = Await RunProcessAsync(python, arguments)
        Diagnostics.EventInfo("CAD-mootori tulemus", stdout)
        Dim last = stdout.Trim().Split(ChrW(10)).Last().Trim()
        Using response = JsonDocument.Parse(last)
            If Not response.RootElement.GetProperty("ok").GetBoolean() Then Throw New IOException(response.RootElement.GetProperty("error").GetString())
            Dim warnings As JsonElement
            If response.RootElement.TryGetProperty("warnings", warnings) Then
                For Each warning In warnings.EnumerateArray() : Diagnostics.Warn("CAD-mootori hoiatus: " & mode, warning.GetString(), input) : Next
            End If
        End Using
        Return last
    End Function

    Public Async Function RunProcessAsync(exe As String, arguments As IEnumerable(Of String), Optional environment As Dictionary(Of String, String) = Nothing) As Task(Of String)
        Dim start As New ProcessStartInfo(exe) With {.UseShellExecute = False, .CreateNoWindow = True, .RedirectStandardOutput = True, .RedirectStandardError = True, .StandardOutputEncoding = Encoding.UTF8, .StandardErrorEncoding = Encoding.UTF8}
        For Each argument In arguments : start.ArgumentList.Add(argument) : Next
        If environment IsNot Nothing Then
            For Each entry In environment : start.Environment(entry.Key) = entry.Value : Next
        End If
        Using operation = Diagnostics.BeginOperation("Väline mootor", "EXE=" & exe & System.Environment.NewLine & "Argumendid=" & JsonSerializer.Serialize(start.ArgumentList.ToArray()))
            Using process As New Process With {.StartInfo = start}
                If Not process.Start() Then Throw New IOException("Teisendajat ei saanud käivitada.")
                Dim stdout = process.StandardOutput.ReadToEndAsync(), stderr = process.StandardError.ReadToEndAsync()
                Dim timedOut As Boolean
                Using timeout As New Threading.CancellationTokenSource(TimeSpan.FromMinutes(10))
                    Try
                        Await process.WaitForExitAsync(timeout.Token)
                    Catch ex As OperationCanceledException
                        process.Kill(True)
                        process.WaitForExit(5000)
                        timedOut = True
                    End Try
                End Using
                If timedOut Then
                    Diagnostics.EventInfo("Mootori ajalõpp", "EXE=" & exe & System.Environment.NewLine & "STDOUT=" & If(stdout.IsCompletedSuccessfully, stdout.Result, "Väljundvoog ei sulgunud pärast peatamist.") & System.Environment.NewLine & "STDERR=" & If(stderr.IsCompletedSuccessfully, stderr.Result, "Veavoog ei sulgunud pärast peatamist."))
                    Throw New TimeoutException("Teisendamine kestis üle 10 minuti ja peatati.")
                End If
                Dim text = Await stdout, errors = Await stderr
                Diagnostics.EventInfo("Mootori väljund", "EXE=" & exe & "; ExitCode=" & process.ExitCode.ToString() & System.Environment.NewLine & "STDOUT:" & System.Environment.NewLine & text & System.Environment.NewLine & "STDERR:" & System.Environment.NewLine & errors)
                If process.ExitCode <> 0 Then Throw New IOException("Teisendaja viga: " & text & " " & errors)
                operation.Complete("ExitCode=0")
                Return text
            End Using
        End Using
    End Function

    Public Async Function ConvertDwgAsync(input As String, output As String, converter As String) As Task
        Diagnostics.EventInfo("DWG teisendamine", "Sisend=" & input & "; väljund=" & output)
        Dim reason As String = Nothing
        If Await Task.Run(Function() DxfSorter.NativeDwgConversion.TryConvert(input, output, reason, Sub(message) Diagnostics.EventInfo("DWG-lugeja", message))) Then
            Diagnostics.EventInfo("DWG teisendamine", "Sisseehitatud DWG-lugeja lõi kontrollitud DXF-i.")
            Return
        End If
        Diagnostics.EventInfo("DWG-lugeja varutee", reason)
        If Not File.Exists(converter) Then Throw New FileNotFoundException("Sisseehitatud DWG-lugeja ei saanud seda faili täielikult teisendada: " & reason & Environment.NewLine & "Vali varuteeks paigaldatud ODA File Converteri EXE.")
        Dim staging = Path.Combine(Path.GetTempPath(), "CadDwg-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(Path.Combine(staging, "in"))
        Directory.CreateDirectory(Path.Combine(staging, "out"))
        Try
            Dim name = Path.GetFileName(input)
            Using source As New FileStream(input, FileMode.Open, FileAccess.Read, FileShare.ReadWrite Or FileShare.Delete)
                Using copy As New FileStream(Path.Combine(staging, "in", name), FileMode.CreateNew)
                    Await source.CopyToAsync(copy)
                End Using
            End Using
            Await RunProcessAsync(converter, {Path.Combine(staging, "in"), Path.Combine(staging, "out"), "ACAD2000", "DXF", "0", "1", "*.dwg"})
            Dim converted = Path.Combine(staging, "out", Path.GetFileNameWithoutExtension(name) & ".dxf")
            If Not File.Exists(converted) Then Throw New IOException("DWG teisendaja ei loonud DXF-faili.")
            Dim check = DxfSorter.DxfStructureCheck.Load(converted)
            If check Is Nothing Then Throw New IOException("DWG teisenduse DXF ei ole loetav.")
            File.Copy(converted, output, False)
        Finally
            Directory.Delete(staging, True)
        End Try
    End Function

    Public Async Function UnfoldAsync(input As String, output As String, freecad As String, sheetmetal As String, face As Integer, k As Decimal, Optional inspect As Boolean = False, Optional includeBendOutputs As Boolean = False) As Task(Of String)
        If Not File.Exists(freecad) OrElse Not File.Exists(Path.Combine(sheetmetal, "SheetMetalNewUnfolder.py")) Then Throw New FileNotFoundException("Vali FreeCAD.exe ja paigaldatud SheetMetal tööpingi kaust. Vajalik on uue lahtivoltija ja NetworkX toega versioon.")
        Dim targets As New Dictionary(Of String, String)
        If Not inspect Then
            targets.Add("cut_dxf", output)
            If includeBendOutputs Then
                Dim stem = Path.Combine(Path.GetDirectoryName(output), Path.GetFileNameWithoutExtension(output) & "_painutus")
                targets.Add("bend_dxf", stem & ".dxf") : targets.Add("bend_data_json", stem & ".json")
            End If
            For Each target In targets.Values
                If File.Exists(target) Then Throw New IOException("Fail on juba olemas: " & target)
            Next
        End If
        Dim staging = Path.Combine(Path.GetTempPath(), "CadUnfold-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(staging)
        Try
            Dim request = Path.Combine(staging, "request.json"), result = Path.Combine(staging, "result.json"), converted = Path.Combine(staging, "unfold.dxf")
            File.WriteAllText(request, JsonSerializer.Serialize(New With {.input = input, .output = converted, .result = result, .sheetmetal = sheetmetal, .face = face, .k_factor = k, .inspect = inspect, .include_bend_outputs = includeBendOutputs}))
            Dim macro = Path.Combine(staging, "unfold.FCMacro")
            Dim unfoldScript = DxfSorter.CadEngineLocator.ResolveScript(AppContext.BaseDirectory, "CadTools/unfold_macro.py", Environment.GetEnvironmentVariable(DxfSorter.CadEngineLocator.HomeVariable))
            Dim unfoldLibrary = Path.GetDirectoryName(unfoldScript)
            If Not File.Exists(Path.Combine(unfoldLibrary, "freecad_unfold.py")) Then Throw New FileNotFoundException("Lahtivoltimise abiskript freecad_unfold.py puudub kaustast " & unfoldLibrary)
            File.Copy(unfoldScript, macro)
            Await RunProcessAsync(freecad, {macro}, New Dictionary(Of String, String) From {{"CAD_UNFOLD_REQUEST", request}, {"CAD_UNFOLD_LIBRARY", unfoldLibrary}})
            If Not File.Exists(result) Then Throw New IOException("FreeCAD ei loonud lahtivoltimise tulemust.")
            Dim json = File.ReadAllText(result)
            Diagnostics.EventInfo("FreeCAD-i tulemus", json)
            Diagnostics.EventInfo("FreeCAD lahtivoltimine", "Sisend=" & input & "; väljund=" & output & Environment.NewLine & json)
            Using response = JsonDocument.Parse(json)
                If Not response.RootElement.GetProperty("ok").GetBoolean() Then Throw New IOException(response.RootElement.GetProperty("error").GetString())
            End Using
            If inspect Then Return json
            Dim responseNode = System.Text.Json.Nodes.JsonNode.Parse(json)
            Dim staged As New Dictionary(Of String, String)
            For Each target In targets
                Dim path = responseNode("files")(target.Key).GetValue(Of String)()
                If Not System.IO.Path.GetFullPath(path).StartsWith(staging & System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) OrElse Not File.Exists(path) Then Throw New IOException("Lahtivoltimise väljund puudub ajutisest töökaustast: " & target.Key)
                staged.Add(target.Key, path)
                If target.Key.EndsWith("dxf", StringComparison.Ordinal) Then
                    Dim valid = Await Task.Run(Function() DxfSorter.DxfStructureCheck.Load(path) IsNot Nothing)
                    If Not valid Then Throw New IOException("Lahtivolditud DXF ei ole loetav: " & target.Key)
                End If
            Next
            Dim created As New List(Of String)
            Try
                For Each target In targets
                    Using destination As New FileStream(target.Value, FileMode.CreateNew, FileAccess.Write, FileShare.None)
                        created.Add(target.Value)
                        Using source As New FileStream(staged(target.Key), FileMode.Open, FileAccess.Read)
                            Await source.CopyToAsync(destination)
                        End Using
                    End Using
                    responseNode("files")(target.Key) = System.Text.Json.Nodes.JsonValue.Create(target.Value)
                Next
            Catch
                For Each path In created : File.Delete(path) : Next
                Throw
            End Try
            Dim published = responseNode.ToJsonString()
            Diagnostics.EventInfo("Lahtivoltimisel loodud failid", published)
            Return published
        Finally
            Directory.Delete(staging, True)
        End Try
    End Function
End Module
