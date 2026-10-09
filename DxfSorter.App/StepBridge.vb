Imports System.IO
Imports System.Text.Json
Imports System.Threading.Tasks

Friend Module StepBridge
    Public Function InspectAsync(input As String) As Task(Of String)
        Return RunAsync(input, {"--mode", "inspect"})
    End Function

    Public Async Function SplitAsync(input As String, output As String, prefix As String, includeQuantity As Boolean, includeAssemblies As Boolean) As Task
        Dim options As New List(Of String) From {"--output", Path.GetFullPath(output), "--prefix=" & prefix}
        If includeQuantity Then options.Add("--include-quantity")
        If includeAssemblies Then options.Add("--include-assemblies")
        Await RunAsync(input, options)
    End Function

    Private Async Function RunAsync(input As String, options As IEnumerable(Of String)) As Task(Of String)
        Dim engine = DxfSorter.CadEngineLocator.Resolve(AppContext.BaseDirectory, "StepTools/step_splitter.py", Environment.GetEnvironmentVariable(DxfSorter.CadEngineLocator.HomeVariable))
        Dim arguments As New List(Of String) From {"-I", "-X", "utf8", engine.Worker, "--input", Path.GetFullPath(input)}
        arguments.AddRange(options)
        Diagnostics.EventInfo("STEP-mootor", "Python=" & engine.Python & "; sisend=" & input)
        Dim stdout = Await CadBridge.RunProcessAsync(engine.Python, arguments)
        Dim responseText = stdout.Trim().Split(ChrW(10)).Last().Trim()
        Using response = JsonDocument.Parse(responseText)
            If Not response.RootElement.GetProperty("ok").GetBoolean() Then Throw New IOException(response.RootElement.GetProperty("error").GetString())
        End Using
        Diagnostics.EventInfo("STEP-mootori tulemus", responseText)
        Return responseText
    End Function
End Module
