Imports System.IO
Imports System.IO.Compression
Imports System.Text.Json
Imports DxfSorter

Friend Module DiagnosticReportRegression
    Public Sub Run()
        Dim root = Path.Combine(Path.GetTempPath(), "CadReport-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(root)
        Try
            Dim current As New DiagnosticSessionLog(Path.Combine(root, "current"), Path.Combine(root, "fallback"), "1.2.2")
            current.Write("Nupuvajutus", "Analüüsi kontuure", eventKind:="ui_activity")
            For Each filename In {"pos-1.dxf", "pos-2.dxf"}
                Dim failure = MakeFailure(filename)
                current.Write("Faili analüüs: " & filename, failure.ToString(), True, filename, failure, "error")
            Next
            current.Write("Hoiatus", "Kontrolli mõõtkava", isWarning:=True)
            Using operation = current.BeginOperation("Kontuuride analüüs", "test", "pos-1.dxf")
                operation.Complete("tulemus")
            End Using
            Using operation = current.BeginOperation("Katkestatud eksport", "test")
            End Using
            Dim folder = Path.GetDirectoryName(current.LogPath)
            Dim historical As New DiagnosticEvent With {.SessionId = "older-version", .Sequence = 1, .Version = "1.2.1", .TimestampUtc = DateTimeOffset.UtcNow, .Severity = "INFO", .EventKind = "state_changed", .Context = "Programmi olek", .Details = "test"}
            Dim jsonOptions As New JsonSerializerOptions With {.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower}
            File.AppendAllText(Path.ChangeExtension(current.LogPath, ".jsonl"), JsonSerializer.Serialize(historical, jsonOptions) & Environment.NewLine)
            historical.Sequence = 2 : historical.TimestampUtc = DateTimeOffset.UtcNow.AddDays(-10)
            File.AppendAllText(Path.ChangeExtension(current.LogPath, ".jsonl"), JsonSerializer.Serialize(historical, jsonOptions) & Environment.NewLine)
            File.WriteAllText(Path.Combine(folder, "algjoonis.dxf"), "must not be archived")
            File.WriteAllText(Path.Combine(folder, "suvaline.txt"), "must not be archived")
            Dim old = Path.Combine(folder, "cad-old.log")
            File.WriteAllText(old, "old") : File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-10))
            Dim legacy = Path.Combine(folder, "cad-legacy.log") : File.WriteAllText(legacy, "legacy log")
            Dim malformed = Path.Combine(folder, "cad-partial.jsonl") : File.WriteAllText(malformed, "{" & ChrW(10))
            Dim blocked = Path.Combine(folder, "cad-unreadable.log") : File.WriteAllText(blocked, "exclusive")
            Dim now = DateTimeOffset.UtcNow
            Dim output = Path.Combine(root, "report.zip")
            Using exclusive As New FileStream(blocked, FileMode.Open, FileAccess.ReadWrite, FileShare.None)
                Dim result = DiagnosticReport.Export({folder, folder, Path.Combine(root, "missing")}, output, now.AddDays(-7), now)
                If result.ErrorCount <> 2 OrElse result.WarningCount <> 1 OrElse result.EventCount <> 9 OrElse result.CollectionIssueCount <> 2 Then Throw New InvalidDataException("Nädala sündmuste või tõrgete arv ei klapi.")
            End Using
            Using archive = ZipFile.OpenRead(output)
                If archive.Entries.Any(Function(e) e.FullName.EndsWith("algjoonis.dxf") OrElse e.FullName.EndsWith("suvaline.txt") OrElse e.FullName.EndsWith("cad-old.log")) Then Throw New InvalidDataException("Raport peab sisaldama ainult viimase nädala diagnostikat.")
                Using reader As New StreamReader(archive.GetEntry("arendusraport.json").Open())
                    Using report = JsonDocument.Parse(reader.ReadToEnd())
                        Dim summary = report.RootElement
                        If summary.GetProperty("affected_file_count").GetInt32() <> 2 OrElse summary.GetProperty("file_summaries").GetArrayLength() <> 2 Then Throw New InvalidDataException("Vigadega failide nimed ja arv peavad raportis säilima.")
                        If summary.GetProperty("versions").GetArrayLength() <> 2 OrElse summary.GetProperty("session_count").GetInt32() <> 2 Then Throw New InvalidDataException("Raport peab näitama eri versioone ja ajavahemiku käivitusi.")
                        If summary.GetProperty("repeated_errors").GetArrayLength() <> 1 OrElse summary.GetProperty("repeated_errors")(0).GetProperty("files").GetArrayLength() <> 2 Then Throw New InvalidDataException("Sama viga eri failides peab koonduma ühe tunnuse alla koos failide nimedega.")
                        If summary.GetProperty("operation_timings").GetArrayLength() <> 1 OrElse summary.GetProperty("unconfirmed_operations").GetInt32() <> 1 OrElse summary.GetProperty("legacy_logs_without_structured_events").GetArrayLength() <> 1 Then Throw New InvalidDataException("Kestused, katkestused ja vanade logide piirang peavad raportis nähtavad olema.")
                    End Using
                End Using
                If archive.GetEntry("LoeMind.txt") Is Nothing Then Throw New InvalidDataException("Raport peab sisaldama loetavat kokkuvõtet.")
            End Using
            Dim original = File.ReadAllBytes(output)
            Try
                DiagnosticReport.Export({folder}, output, now.AddDays(-7), now)
                Throw New InvalidDataException("Raport ei tohi olemasolevat faili üle kirjutada.")
            Catch ex As IOException
                If Not original.SequenceEqual(File.ReadAllBytes(output)) Then Throw New InvalidDataException("Olemasolev raport peab säilima.")
            End Try
            Console.WriteLine("PASS: 7 päeva raport, korduvate vigade koondamine, failinimed, kestused, pooleli logi ja kirjutus-/lugemistõrgete taluvus; algjooniseid ei lisata.")
        Finally
            Directory.Delete(root, True)
        End Try
    End Sub

    Private Function MakeFailure(filename As String) As Exception
        Try
            Throw New InvalidDataException("Vigane fail: " & filename)
        Catch ex As InvalidDataException
            Return ex
        End Try
    End Function
End Module
