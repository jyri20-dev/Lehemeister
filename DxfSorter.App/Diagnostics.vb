Imports System.Windows.Forms
Imports System.IO
Imports System.Diagnostics
Imports System.Globalization
Imports System.Runtime.InteropServices

Friend Module Diagnostics
    Private ReadOnly session As New DxfSorter.DiagnosticSessionLog(AppContext.BaseDirectory, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DxfSorter", "Logi"), GetType(MainForm).Assembly.GetName().Version.ToString())
    Public ReadOnly Property LogPath As String
        Get
            Return session.LogPath
        End Get
    End Property
    Private Function WriteEntry(context As String, details As String, isError As Boolean) As String
        Return session.Write(context, details, isError)
    End Function
    Public Sub EventInfo(context As String, details As String)
        WriteEntry(context, details, False)
    End Sub
    Public Function Record(context As String, failure As Exception) As String
        Return WriteEntry(context, failure.ToString(), True)
    End Function
    Public Function BeginOperation(context As String, details As String) As DxfSorter.DiagnosticOperation
        Return session.BeginOperation(context, details)
    End Function
    Public Sub Initialize()
        EventInfo("Käivitamine", "EXE=" & Environment.ProcessPath & Environment.NewLine & "Programmi kaust=" & AppContext.BaseDirectory & Environment.NewLine & "Töökaust=" & Environment.CurrentDirectory & Environment.NewLine & "OS=" & RuntimeInformation.OSDescription & "; arhitektuur=" & RuntimeInformation.OSArchitecture.ToString() & Environment.NewLine & ".NET=" & RuntimeInformation.FrameworkDescription & "; protsess=" & RuntimeInformation.ProcessArchitecture.ToString() & Environment.NewLine & "Keel=" & CultureInfo.CurrentCulture.Name & "; UI=" & CultureInfo.CurrentUICulture.Name & Environment.NewLine & "Logi=" & LogPath)
        For Each worker In {"CadTools/cad_worker.py", "StepTools/step_splitter.py"}
            Try
                Dim engine = DxfSorter.CadEngineLocator.Resolve(AppContext.BaseDirectory, worker, Environment.GetEnvironmentVariable(DxfSorter.CadEngineLocator.HomeVariable))
                EventInfo("Mootori olemasolu", "Skript=" & engine.Worker & "; Python=" & engine.Python)
            Catch ex As Exception
                EventInfo("Mootori olemasolu", "Lisamootor pole saadaval: " & worker & Environment.NewLine & ex.Message)
            End Try
        Next
    End Sub
    Public Sub OpenFolder(owner As IWin32Window)
        Try
            EventInfo("Logikausta avamine", LogPath)
            Process.Start(New ProcessStartInfo(Path.GetDirectoryName(LogPath)) With {.UseShellExecute = True})
        Catch ex As Exception
            ShowError(owner, "Logikausta avamine", ex)
        End Try
    End Sub
    Public Sub ShowError(owner As IWin32Window, context As String, failure As Exception)
        Dim log = Record(context, failure)
        MessageBox.Show(owner, context & ": " & failure.Message & Environment.NewLine & Environment.NewLine & "Logi: " & log,
                        "CAD töölaud — viga", MessageBoxButtons.OK, MessageBoxIcon.Error)
    End Sub
End Module
