Imports System.Windows.Forms
Imports System.IO
Imports System.Text

Friend Module Diagnostics
    Private ReadOnly gate As New Object
    Private ReadOnly sessionName As String = "cad-" & DateTime.Now.ToString("yyyyMMdd-HHmmss") & "-" & Environment.ProcessId.ToString() & ".log"
    Private logFolder As String = Path.Combine(AppContext.BaseDirectory, "Logi")
    Public ReadOnly Property LogPath As String
        Get
            Return Path.Combine(logFolder, sessionName)
        End Get
    End Property
    Private Function WriteEntry(context As String, details As String, isError As Boolean) As String
        SyncLock gate
            Dim entry = $"{DateTimeOffset.Now:O} | {If(isError, "VIGA", "INFO")} | {context} | version {GetType(MainForm).Assembly.GetName().Version}" & Environment.NewLine & details & Environment.NewLine & Environment.NewLine
            For Each folder In {logFolder, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DxfSorter", "Logi")}.Distinct()
                Try
                    Directory.CreateDirectory(folder)
                    File.AppendAllText(Path.Combine(folder, sessionName), entry, New UTF8Encoding(False))
                    logFolder = folder
                    If isError Then File.AppendAllText(Path.Combine(folder, "error.log"), entry, New UTF8Encoding(False))
                    Return LogPath
                Catch
                    ' Logging failure must not hide the original operation or error.
                End Try
            Next
            Return "(logi salvestamine ebaõnnestus)"
        End SyncLock
    End Function
    Public Sub EventInfo(context As String, details As String)
        WriteEntry(context, details, False)
    End Sub
    Public Function Record(context As String, failure As Exception) As String
        Return WriteEntry(context, failure.ToString(), True)
    End Function
    Public Sub ShowError(owner As IWin32Window, context As String, failure As Exception)
        Dim log = Record(context, failure)
        MessageBox.Show(owner, context & ": " & failure.Message & Environment.NewLine & Environment.NewLine & "Logi: " & log,
                        "CAD töölaud — viga", MessageBoxButtons.OK, MessageBoxIcon.Error)
    End Sub
End Module
