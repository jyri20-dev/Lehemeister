Imports System.Diagnostics
Imports System.Globalization
Imports System.IO
Imports System.Text

Public NotInheritable Class DiagnosticSessionLog
    Private ReadOnly gate As New Object
    Private ReadOnly fallback As String
    Private ReadOnly version As String
    Private ReadOnly watch As Stopwatch = Stopwatch.StartNew()
    Private ReadOnly sessionName As String = "cad-" & DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) & "-" & Environment.ProcessId.ToString(CultureInfo.InvariantCulture) & "-" & Guid.NewGuid().ToString("N").Substring(0, 8) & ".log"
    Private folder As String

    Public Sub New(baseDirectory As String, fallbackDirectory As String, applicationVersion As String)
        folder = Path.Combine(Path.GetFullPath(baseDirectory), "Logi")
        fallback = Path.GetFullPath(fallbackDirectory)
        version = applicationVersion
    End Sub

    Public ReadOnly Property LogPath As String
        Get
            SyncLock gate
                Return Path.Combine(folder, sessionName)
            End SyncLock
        End Get
    End Property

    Public Function Write(context As String, details As String, Optional isError As Boolean = False) As String
        SyncLock gate
            Dim entry = $"{DateTimeOffset.Now:O} | {If(isError, "VIGA", "INFO")} | {context} | version {version} | PID={Environment.ProcessId} | thread={Environment.CurrentManagedThreadId} | session_ms={watch.ElapsedMilliseconds}" & Environment.NewLine & details & Environment.NewLine & Environment.NewLine
            Dim firstFailure As String = Nothing
            For Each candidate In {folder, fallback}.Distinct(StringComparer.OrdinalIgnoreCase)
                Try
                    Directory.CreateDirectory(candidate)
                    Dim actual = Path.Combine(candidate, sessionName)
                    Dim redirect = If(firstFailure Is Nothing, "", "Logi varukausta: " & candidate & Environment.NewLine & "Eelistatud logikausta kirjutamine ebaõnnestus: " & firstFailure & Environment.NewLine & Environment.NewLine)
                    File.AppendAllText(actual, redirect & entry, New UTF8Encoding(False))
                    folder = candidate
                    ' Auxiliary files must never redirect or suppress an entry
                    ' that was successfully written to the session log.
                    Try
                        File.WriteAllText(Path.Combine(candidate, "viimane-logi.txt"), actual & Environment.NewLine, New UTF8Encoding(False))
                        If isError Then File.AppendAllText(Path.Combine(candidate, "error.log"), entry, New UTF8Encoding(False))
                    Catch
                    End Try
                    Return actual
                Catch ex As Exception
                    If firstFailure Is Nothing Then firstFailure = ex.Message
                End Try
            Next
            Return "(logi salvestamine ebaõnnestus)"
        End SyncLock
    End Function

    Public Function BeginOperation(context As String, details As String) As DiagnosticOperation
        Return New DiagnosticOperation(Me, context, details)
    End Function
End Class

Public NotInheritable Class DiagnosticOperation
    Implements IDisposable
    Private ReadOnly log As DiagnosticSessionLog
    Private ReadOnly context As String
    Private ReadOnly identifier As String = Guid.NewGuid().ToString("N").Substring(0, 8)
    Private ReadOnly watch As Stopwatch = Stopwatch.StartNew()
    Private completed As Boolean
    Private disposed As Boolean

    Friend Sub New(session As DiagnosticSessionLog, name As String, details As String)
        log = session : context = name
        log.Write(context & " / ALGUS / " & identifier, details)
    End Sub
    Public Sub Complete(Optional details As String = "")
        If completed OrElse disposed Then Return
        completed = True
        log.Write(context & " / VALMIS / " & identifier, "Kestus_ms=" & watch.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture) & Environment.NewLine & details)
    End Sub
    Public Sub Dispose() Implements IDisposable.Dispose
        If disposed Then Return
        disposed = True
        If Not completed Then log.Write(context & " / LÕPP EDUKUSE KINNITUSETA / " & identifier, "Kestus_ms=" & watch.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture) & "; toiming katkestati või lõppes veaga. Vaata selle käivituse veateateid.")
    End Sub
End Class
