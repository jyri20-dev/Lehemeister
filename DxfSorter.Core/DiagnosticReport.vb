Imports System.Globalization
Imports System.IO
Imports System.IO.Compression
Imports System.Text
Imports System.Text.Json

Public NotInheritable Class DiagnosticReport
    Private Sub New()
    End Sub

    ' Collect only application diagnostics. CAD inputs are never added implicitly.
    Public Shared Function Export(folders As IEnumerable(Of String), output As String, since As DateTimeOffset, until As DateTimeOffset) As DiagnosticReportResult
        If since >= until Then Throw New ArgumentException("Aruande ajavahemik peab olema kasvav.")
        Dim events As New List(Of DiagnosticEvent)
        Dim included As New List(Of String), collectionIssues As New List(Of String)
        Dim legacyLogs As New List(Of String), sources As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        Dim destination = Path.GetFullPath(output), owned As Boolean
        Directory.CreateDirectory(Path.GetDirectoryName(destination))
        Try
            Using stream As New FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None)
                owned = True
                Using archive As New ZipArchive(stream, ZipArchiveMode.Create)
                    Dim folderNumber = 0
                    For Each folder In folders.Distinct(StringComparer.OrdinalIgnoreCase)
                        folderNumber += 1
                        Dim paths As String()
                        Try
                            If Not Directory.Exists(folder) Then Continue For
                            paths = Directory.GetFiles(folder, "*", SearchOption.TopDirectoryOnly)
                        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                            collectionIssues.Add(folder & ": " & ex.Message) : Continue For
                        End Try
                        For Each filename In paths.OrderBy(Function(p) p, StringComparer.OrdinalIgnoreCase)
                            Dim name = Path.GetFileName(filename)
                            Dim sessionLog = name.StartsWith("cad-", StringComparison.OrdinalIgnoreCase)
                            Dim buildLog = name.StartsWith("build-", StringComparison.OrdinalIgnoreCase)
                            Dim extension = Path.GetExtension(name).ToLowerInvariant()
                            If Not ((sessionLog AndAlso {".log", ".jsonl"}.Contains(extension)) OrElse (buildLog AndAlso extension = ".log") OrElse name.Equals("error.log", StringComparison.OrdinalIgnoreCase) OrElse name.Equals("viimane-logi.txt", StringComparison.OrdinalIgnoreCase)) Then Continue For
                            If Not sources.Add(Path.GetFullPath(filename)) Then Continue For
                            Dim data As Byte()
                            Try
                                If File.GetLastWriteTimeUtc(filename) < since.UtcDateTime Then Continue For
                                Using source As New FileStream(filename, FileMode.Open, FileAccess.Read, FileShare.ReadWrite Or FileShare.Delete)
                                    Using snapshot As New MemoryStream
                                        source.CopyTo(snapshot) : data = snapshot.ToArray()
                                    End Using
                                End Using
                            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                                collectionIssues.Add(filename & ": " & ex.Message) : Continue For
                            End Try
                            Dim archivePath = "logid/kaust" & folderNumber.ToString(CultureInfo.InvariantCulture) & "/" & name
                            Using entry = archive.CreateEntry(archivePath, CompressionLevel.Optimal).Open()
                                entry.Write(data, 0, data.Length)
                            End Using
                            included.Add(archivePath)
                            If sessionLog AndAlso extension = ".log" AndAlso Not File.Exists(Path.ChangeExtension(filename, ".jsonl")) Then legacyLogs.Add(archivePath)
                            If extension = ".jsonl" Then
                                Dim lineNumber = 0
                                Using reader As New StringReader(Encoding.UTF8.GetString(data))
                                    Dim line = reader.ReadLine()
                                    While line IsNot Nothing
                                        lineNumber += 1
                                        If Not String.IsNullOrWhiteSpace(line) Then
                                            Try
                                                Dim item = JsonSerializer.Deserialize(Of DiagnosticEvent)(line, DiagnosticSessionLog.JsonOptions)
                                                If item Is Nothing OrElse item.SchemaVersion <> 1 OrElse String.IsNullOrWhiteSpace(item.SessionId) OrElse String.IsNullOrWhiteSpace(item.Context) OrElse item.Sequence <= 0 OrElse Not {"INFO", "WARNING", "ERROR"}.Contains(item.Severity) OrElse item.TimestampUtc = DateTimeOffset.MinValue Then Throw New JsonException("Tundmatu sündmuse formaat.")
                                                If item.TimestampUtc >= since AndAlso item.TimestampUtc <= until Then events.Add(item)
                                            Catch ex As JsonException
                                                collectionIssues.Add(archivePath & ": rida " & lineNumber.ToString() & ": " & ex.Message)
                                            End Try
                                        End If
                                        line = reader.ReadLine()
                                    End While
                                End Using
                            End If
                        Next
                    Next
                    ' A session can span primary/fallback folders; do not double-count copied events.
                    events = events.GroupBy(Function(e) e.SessionId & ":" & e.Sequence.ToString(CultureInfo.InvariantCulture)).Select(Function(g) g.First()).OrderBy(Function(e) e.TimestampUtc).ToList()
                    Dim errors = events.Where(Function(e) e.Severity = "ERROR").ToList()
                    Dim warnings = events.Where(Function(e) e.Severity = "WARNING").ToList()
                    Dim repeated = errors.GroupBy(Function(e) If(e.ErrorFingerprint, e.Context)).Select(Function(g) New With {
                        .fingerprint = g.Key, .count = g.Count(), .context = g.First().Context, .error_type = g.First().ErrorType,
                        .sample_message = g.First().ErrorMessage, .first_utc = g.Min(Function(e) e.TimestampUtc), .last_utc = g.Max(Function(e) e.TimestampUtc),
                        .files = g.Select(Function(e) e.FilePath).Where(Function(p) Not String.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                        .versions = g.Select(Function(e) e.Version).Distinct().ToArray()
                    }).OrderByDescending(Function(g) g.count).ToArray()
                    Dim timings = events.Where(Function(e) e.EventKind = "operation_completed" AndAlso e.DurationMs.HasValue).GroupBy(Function(e) e.Context.Split(New String() {" / VALMIS / "}, StringSplitOptions.None)(0)).Select(Function(g) New With {
                        .operation = g.Key, .count = g.Count(), .total_ms = g.Sum(Function(e) e.DurationMs.Value), .average_ms = g.Average(Function(e) CDbl(e.DurationMs.Value)), .maximum_ms = g.Max(Function(e) e.DurationMs.Value)
                    }).ToArray()
                    Dim summary = New With {
                        .schema_version = 1, .created_utc = DateTimeOffset.UtcNow, .from_utc = since, .until_utc = until,
                        .session_count = events.Select(Function(e) e.SessionId).Distinct().Count(), .event_count = events.Count,
                        .error_count = errors.Count, .warning_count = warnings.Count,
                        .affected_file_count = errors.Select(Function(e) e.FilePath).Where(Function(p) Not String.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
                        .file_summaries = events.Where(Function(e) Not String.IsNullOrWhiteSpace(e.FilePath)).GroupBy(Function(e) e.FilePath, StringComparer.OrdinalIgnoreCase).Select(Function(g) New With {.path = g.Key, .events = g.Count(), .errors = g.Count(Function(e) e.Severity = "ERROR"), .warnings = g.Count(Function(e) e.Severity = "WARNING"), .last_event_utc = g.Max(Function(e) e.TimestampUtc)}).ToArray(),
                        .unconfirmed_operations = events.Where(Function(e) e.EventKind = "operation_unconfirmed").Count(),
                        .versions = events.GroupBy(Function(e) e.Version).Select(Function(g) New With {.version = g.Key, .events = g.Count(), .errors = g.Count(Function(e) e.Severity = "ERROR"), .warnings = g.Count(Function(e) e.Severity = "WARNING")}).ToArray(),
                        .repeated_errors = repeated, .operation_timings = timings,
                        .included_logs = included.ToArray(), .legacy_logs_without_structured_events = legacyLogs.ToArray(), .collection_issues = collectionIssues.ToArray()
                    }
                    WriteEntry(archive, "arendusraport.json", JsonSerializer.Serialize(summary, New JsonSerializerOptions(DiagnosticSessionLog.JsonOptions) With {.WriteIndented = True}))
                    Dim text As New StringBuilder
                    text.AppendLine("CAD töölaud — arendusraport")
                    text.AppendLine("Ajavahemik (UTC): " & since.ToString("O") & " kuni " & until.ToString("O"))
                    text.AppendLine($"Käivitusi: {summary.session_count}; sündmusi: {events.Count}; vigu: {errors.Count}; hoiatusi: {warnings.Count}; vigadega faile: {summary.affected_file_count}.")
                    text.AppendLine("Versioonid: " & String.Join(", ", events.Select(Function(e) e.Version).Distinct()))
                    text.AppendLine("Vead (tunnuse järgi rühmitatud):")
                    For Each issue In repeated
                        text.AppendLine($"{issue.count} korda | {issue.fingerprint} | {issue.context} | {issue.sample_message}")
                        For Each filename In issue.files : text.AppendLine("  Fail: " & filename) : Next
                    Next
                    text.AppendLine("Tööetappide kestused:")
                    For Each timing In timings
                        text.AppendLine($"{timing.operation}: {timing.count} korda; keskmine {timing.average_ms:0.##} ms; suurim {timing.maximum_ms} ms.")
                    Next
                    text.AppendLine("Koondarvud põhinevad ajavahemiku JSONL-sündmustel. Vanad tekstilogid ja pooleli sündmused säilivad ZIP-is, kuid ei pruugi koondarvudes sisalduda.")
                    text.AppendLine("Kogumise probleemid / vanad tekstilogid: " & collectionIssues.Count.ToString() & " / " & legacyLogs.Count.ToString())
                    For Each issue In collectionIssues : text.AppendLine(issue) : Next
                    text.AppendLine("CAD-algfaile ei lisatud. Logid sisaldavad failiteid ja detailinimesid. Raporti saad ise arenduseks edasi anda.")
                    WriteEntry(archive, "LoeMind.txt", text.ToString())
                    Return New DiagnosticReportResult With {.Path = destination, .IncludedLogCount = included.Count, .EventCount = events.Count, .ErrorCount = errors.Count, .WarningCount = warnings.Count, .CollectionIssueCount = collectionIssues.Count}
                End Using
            End Using
        Catch
            If owned Then
                Try
                    File.Delete(destination)
                Catch
                End Try
            End If
            Throw
        End Try
    End Function

    Private Shared Sub WriteEntry(archive As ZipArchive, name As String, text As String)
        Using writer As New StreamWriter(archive.CreateEntry(name, CompressionLevel.Optimal).Open(), New UTF8Encoding(False))
            writer.Write(text)
        End Using
    End Sub
End Class

Public NotInheritable Class DiagnosticReportResult
    Public Property Path As String
    Public Property IncludedLogCount As Integer
    Public Property EventCount As Integer
    Public Property ErrorCount As Integer
    Public Property WarningCount As Integer
    Public Property CollectionIssueCount As Integer
End Class
