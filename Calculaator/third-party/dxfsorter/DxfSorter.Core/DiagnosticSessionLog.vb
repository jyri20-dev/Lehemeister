Imports System.Diagnostics
Imports System.Globalization
Imports System.IO
Imports System.Text
Imports System.Text.Json
Imports System.Security.Cryptography
Imports System.Text.RegularExpressions

Public NotInheritable Class DiagnosticSessionLog
    Private ReadOnly gate As New Object
    Private ReadOnly fallback As String
    Private ReadOnly version As String
    Private ReadOnly watch As Stopwatch = Stopwatch.StartNew()
    Private ReadOnly sessionName As String = "cad-" & DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) & "-" & Environment.ProcessId.ToString(CultureInfo.InvariantCulture) & "-" & Guid.NewGuid().ToString("N").Substring(0, 8) & ".log"
    Private folder As String
    Private sequence As Long
    Friend Shared ReadOnly JsonOptions As New JsonSerializerOptions With {.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower}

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

    Public Function Write(context As String, details As String, Optional isError As Boolean = False, Optional filePath As String = Nothing, Optional failure As Exception = Nothing, Optional eventKind As String = "event", Optional operationId As String = Nothing, Optional durationMs As Long? = Nothing, Optional isWarning As Boolean = False) As String
        SyncLock gate
            sequence += 1
            Dim severity = If(isError, "ERROR", If(isWarning, "WARNING", "INFO"))
            Dim record As New DiagnosticEvent With {
                .TimestampUtc = DateTimeOffset.UtcNow, .SessionId = Path.GetFileNameWithoutExtension(sessionName),
                .Sequence = sequence, .Version = version, .ProcessId = Environment.ProcessId,
                .ThreadId = Environment.CurrentManagedThreadId, .SessionMs = watch.ElapsedMilliseconds,
                .Severity = severity, .Context = context, .Details = details, .FilePath = filePath,
                .EventKind = eventKind, .OperationId = operationId, .DurationMs = durationMs
            }
            If isError Then
                record.ErrorType = If(failure Is Nothing, "Unclassified", failure.GetBaseException().GetType().FullName)
                record.ErrorMessage = If(failure Is Nothing, details, failure.Message)
                record.ErrorTrace = If(failure Is Nothing, details, failure.ToString())
                record.ErrorFingerprint = Fingerprint(context, failure)
            End If
            Dim entry = $"{DateTimeOffset.Now:O} | {If(isError, "VIGA", If(isWarning, "HOIATUS", "INFO"))} | {context} | version {version} | PID={Environment.ProcessId} | thread={Environment.CurrentManagedThreadId} | session_ms={watch.ElapsedMilliseconds}" & Environment.NewLine & details & Environment.NewLine & Environment.NewLine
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
                        File.AppendAllText(Path.ChangeExtension(actual, ".jsonl"), JsonSerializer.Serialize(record, JsonOptions) & Environment.NewLine, New UTF8Encoding(False))
                    Catch ex As Exception
                        ' Keep the readable log authoritative if a sidecar fails.
                        Try
                            File.AppendAllText(actual, "Sündmuslogi kirjutamine ebaõnnestus: " & ex.Message & Environment.NewLine, New UTF8Encoding(False))
                        Catch
                        End Try
                    End Try
                    Try
                        File.WriteAllText(Path.Combine(candidate, "viimane-logi.txt"), actual & Environment.NewLine, New UTF8Encoding(False))
                    Catch
                    End Try
                    If isError Then
                        Try
                            File.AppendAllText(Path.Combine(candidate, "error.log"), entry, New UTF8Encoding(False))
                        Catch
                        End Try
                    End If
                    Return actual
                Catch ex As Exception
                    If firstFailure Is Nothing Then firstFailure = ex.Message
                End Try
            Next
            Return "(logi salvestamine ebaõnnestus)"
        End SyncLock
    End Function

    Public Function BeginOperation(context As String, details As String, Optional filePath As String = Nothing) As DiagnosticOperation
        Return New DiagnosticOperation(Me, context, details, filePath)
    End Function
    Private Shared Function Fingerprint(context As String, failure As Exception) As String
        Dim reason = If(failure?.GetBaseException(), failure)
        Dim frames = If(reason?.StackTrace, "").Split(ChrW(10)).Take(5).Select(Function(line) Regex.Replace(line.Trim(), " in .*$", ""))
        Dim category = context.Split(":"c)(0).Trim()
        Dim key = category & "|" & If(reason?.GetType().FullName, "Unclassified") & "|" & If(reason?.HResult, 0).ToString(CultureInfo.InvariantCulture) & "|" & String.Join("|", frames)
        Return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))).Substring(0, 16).ToLowerInvariant()
    End Function
End Class

Public NotInheritable Class DiagnosticEvent
    Public Property SchemaVersion As Integer = 1
    Public Property TimestampUtc As DateTimeOffset
    Public Property SessionId As String
    Public Property Sequence As Long
    Public Property Version As String
    Public Property ProcessId As Integer
    Public Property ThreadId As Integer
    Public Property SessionMs As Long
    Public Property Severity As String
    Public Property EventKind As String
    Public Property Context As String
    Public Property Details As String
    Public Property FilePath As String
    Public Property OperationId As String
    Public Property DurationMs As Long?
    Public Property ErrorType As String
    Public Property ErrorMessage As String
    Public Property ErrorTrace As String
    Public Property ErrorFingerprint As String
End Class

Public NotInheritable Class DiagnosticOperation
    Implements IDisposable
    Private ReadOnly log As DiagnosticSessionLog
    Private ReadOnly context As String
    Private ReadOnly filePath As String
    Private ReadOnly identifier As String = Guid.NewGuid().ToString("N").Substring(0, 8)
    Private ReadOnly watch As Stopwatch = Stopwatch.StartNew()
    Private completed As Boolean
    Private disposed As Boolean

    Friend Sub New(session As DiagnosticSessionLog, name As String, details As String, source As String)
        log = session : context = name : filePath = source
        log.Write(context & " / ALGUS / " & identifier, details, filePath:=filePath, eventKind:="operation_started", operationId:=identifier)
    End Sub
    Public Sub Complete(Optional details As String = "")
        If completed OrElse disposed Then Return
        completed = True
        log.Write(context & " / VALMIS / " & identifier, "Kestus_ms=" & watch.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture) & Environment.NewLine & details, filePath:=filePath, eventKind:="operation_completed", operationId:=identifier, durationMs:=watch.ElapsedMilliseconds)
    End Sub
    Public Sub Dispose() Implements IDisposable.Dispose
        If disposed Then Return
        disposed = True
        If Not completed Then log.Write(context & " / LÕPP EDUKUSE KINNITUSETA / " & identifier, "Kestus_ms=" & watch.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture) & "; toiming katkestati või lõppes veaga. Vaata selle käivituse veateateid.", filePath:=filePath, eventKind:="operation_unconfirmed", operationId:=identifier, durationMs:=watch.ElapsedMilliseconds)
    End Sub
End Class
