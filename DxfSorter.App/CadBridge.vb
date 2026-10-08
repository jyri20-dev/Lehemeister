Imports System.Diagnostics
Imports System.IO
Imports System.Text
Imports System.Text.Json
Imports System.Threading.Tasks
Imports System.Windows.Forms

Friend Module CadBridge
    Public Const Filter As String = "CAD ja PDF (*.dxf;*.dwg;*.pdf;*.step;*.stp;*.iges;*.igs)|*.dxf;*.dwg;*.pdf;*.step;*.stp;*.iges;*.igs|DXF (*.dxf)|*.dxf|DWG (*.dwg)|*.dwg|PDF (*.pdf)|*.pdf|3D STEP / IGES|*.step;*.stp;*.iges;*.igs"
    Public Function Prepare(owner As IWin32Window, filename As String, Optional force As Boolean = False) As String
        If Not force AndAlso Path.GetExtension(filename).Equals(".dxf", StringComparison.OrdinalIgnoreCase) Then Return filename
        Using window As New CadImportForm(filename, force)
            If window.ShowDialog(owner) <> DialogResult.OK Then Throw New OperationCanceledException("CAD-i import katkestati.")
            Return window.ResultPath
        End Using
    End Function

    Public Function NeedsNormalization(filename As String) As Boolean
        If Not Path.GetExtension(filename).Equals(".dxf", StringComparison.OrdinalIgnoreCase) Then Return False
        Using stream As New FileStream(filename, FileMode.Open, FileAccess.Read, FileShare.ReadWrite Or FileShare.Delete)
            Using reader As New StreamReader(stream)
                Dim entities = False, section = False
                Dim kind As String = ""
                While Not reader.EndOfStream
                    Dim code = reader.ReadLine(), value = reader.ReadLine()
                    If value Is Nothing Then Return False
                    code = code.Trim() : value = value.Trim()
                    If code = "0" AndAlso value = "SECTION" Then section = True
                    If section AndAlso code = "2" Then
                        entities = value = "ENTITIES" : section = False
                    End If
                    If code = "0" AndAlso value = "ENDSEC" Then entities = False
                    If entities Then
                        If code = "0" Then kind = value
                        If code = "0" AndAlso {"INSERT", "SPLINE", "ELLIPSE", "POLYLINE"}.Contains(value) Then Return True
                        Dim bulge As Double
                        If kind = "LWPOLYLINE" AndAlso code = "42" AndAlso Double.TryParse(value, Globalization.NumberStyles.Float, Globalization.CultureInfo.InvariantCulture, bulge) AndAlso Math.Abs(bulge) > 0 Then Return True
                    End If
                End While
            End Using
        End Using
        Return False
    End Function

    Public Async Function RunWorkerAsync(mode As String, input As String, output As String, Optional extra As String() = Nothing) As Task(Of String)
        Dim python = Path.Combine(AppContext.BaseDirectory, "StepTools", "runtime", "python.exe")
        Dim worker = Path.Combine(AppContext.BaseDirectory, "CadTools", "cad_worker.py")
        If Not File.Exists(python) OrElse Not File.Exists(worker) Then Throw New InvalidOperationException("CAD/PDF-mootor puudub. Kasuta täielikku Windowsi ZIP-paketti.")
        Dim arguments As New List(Of String) From {"-I", "-X", "utf8", worker, mode, "--input", input}
        If output IsNot Nothing Then arguments.AddRange({"--output", output})
        If extra IsNot Nothing Then arguments.AddRange(extra)
        Dim stdout = Await RunProcessAsync(python, arguments)
        Dim last = stdout.Trim().Split(ChrW(10)).Last().Trim()
        Using response = JsonDocument.Parse(last)
            If Not response.RootElement.GetProperty("ok").GetBoolean() Then Throw New IOException(response.RootElement.GetProperty("error").GetString())
        End Using
        Return last
    End Function

    Public Async Function RunProcessAsync(exe As String, arguments As IEnumerable(Of String), Optional environment As Dictionary(Of String, String) = Nothing) As Task(Of String)
        Dim start As New ProcessStartInfo(exe) With {.UseShellExecute = False, .CreateNoWindow = True, .RedirectStandardOutput = True, .RedirectStandardError = True, .StandardOutputEncoding = Encoding.UTF8, .StandardErrorEncoding = Encoding.UTF8}
        For Each argument In arguments : start.ArgumentList.Add(argument) : Next
        If environment IsNot Nothing Then
            For Each entry In environment : start.Environment(entry.Key) = entry.Value : Next
        End If
        Using process As New Process With {.StartInfo = start}
            If Not process.Start() Then Throw New IOException("Teisendajat ei saanud käivitada.")
            Dim stdout = process.StandardOutput.ReadToEndAsync(), stderr = process.StandardError.ReadToEndAsync()
            Using timeout As New Threading.CancellationTokenSource(TimeSpan.FromMinutes(10))
                Try
                    Await process.WaitForExitAsync(timeout.Token)
                Catch ex As OperationCanceledException
                    process.Kill(True)
                    process.WaitForExit(5000)
                    Throw New TimeoutException("Teisendamine kestis üle 10 minuti ja peatati.")
                End Try
            End Using
            Dim text = Await stdout, errors = Await stderr
            If process.ExitCode <> 0 Then Throw New IOException("Teisendaja viga: " & text & " " & errors)
            Return text
        End Using
    End Function

    Public Async Function ConvertDwgAsync(input As String, output As String, converter As String) As Task
        If Not File.Exists(converter) Then Throw New FileNotFoundException("Vali paigaldatud ODA File Converteri EXE. DWG teisendajat ei ole paketis.")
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
            Dim check = netDxf.DxfDocument.Load(converted)
            If check Is Nothing Then Throw New IOException("DWG teisenduse DXF ei ole loetav.")
            File.Copy(converted, output, False)
        Finally
            Directory.Delete(staging, True)
        End Try
    End Function

    Public Async Function UnfoldAsync(input As String, output As String, freecad As String, sheetmetal As String, face As Integer, k As Decimal, Optional inspect As Boolean = False) As Task(Of String)
        If Not File.Exists(freecad) OrElse Not File.Exists(Path.Combine(sheetmetal, "SheetMetalNewUnfolder.py")) Then Throw New FileNotFoundException("Vali FreeCAD.exe ja paigaldatud SheetMetal tööpingi kaust. Vajalik on uue lahtivoltija ja NetworkX toega versioon.")
        Dim staging = Path.Combine(Path.GetTempPath(), "CadUnfold-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(staging)
        Try
            Dim request = Path.Combine(staging, "request.json"), result = Path.Combine(staging, "result.json"), converted = Path.Combine(staging, "unfold.dxf")
            File.WriteAllText(request, JsonSerializer.Serialize(New With {.input = input, .output = converted, .result = result, .sheetmetal = sheetmetal, .face = face, .k_factor = k, .inspect = inspect}))
            Dim macro = Path.Combine(staging, "unfold.FCMacro")
            File.Copy(Path.Combine(AppContext.BaseDirectory, "CadTools", "unfold_macro.py"), macro)
            Await RunProcessAsync(freecad, {macro}, New Dictionary(Of String, String) From {{"CAD_UNFOLD_REQUEST", request}, {"CAD_UNFOLD_LIBRARY", Path.Combine(AppContext.BaseDirectory, "CadTools")}})
            If Not File.Exists(result) Then Throw New IOException("FreeCAD ei loonud lahtivoltimise tulemust.")
            Dim json = File.ReadAllText(result)
            Using response = JsonDocument.Parse(json)
                If Not response.RootElement.GetProperty("ok").GetBoolean() Then Throw New IOException(response.RootElement.GetProperty("error").GetString())
            End Using
            If inspect Then Return json
            Dim check = netDxf.DxfDocument.Load(converted)
            If check Is Nothing Then Throw New IOException("Lahtivolditud DXF ei ole loetav.")
            File.Copy(converted, output, False)
            Return json
        Finally
            Directory.Delete(staging, True)
        End Try
    End Function
End Module
