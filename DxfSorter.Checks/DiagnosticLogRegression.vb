Imports System.IO
Imports System.Text.RegularExpressions
Imports System.Threading.Tasks
Imports System.Text.Json
Imports DxfSorter

Friend Module DiagnosticLogRegression
    Public Sub Run()
        Dim temporary = Path.Combine(Path.GetTempPath(), "CadLogs-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(temporary)
        Try
            Dim primary = Path.Combine(temporary, "program"), fallback = Path.Combine(temporary, "fallback")
            Dim log As New DiagnosticSessionLog(primary, fallback, "1.2.1-test")
            Dim initial = log.Write("Käivitamine", "Jüri · позиция · thickness=5")
            Require(File.Exists(initial) AndAlso Path.GetDirectoryName(initial) = Path.Combine(primary, "Logi"), "Logi peab tekkima EXE kõrval.")
            Require(File.ReadAllText(initial).Contains("Jüri · позиция"), "Unicode peab logis säilima.")
            Require(File.ReadAllText(Path.Combine(primary, "Logi", "viimane-logi.txt")).Trim() = initial, "Viimase logi viit peab olema tegelik failitee.")
            Parallel.For(0, 80, Sub(i) log.Write("Parallel-" & i.ToString("D3"), "test"))
            Require(Regex.Matches(File.ReadAllText(initial), "\| Parallel-\d{3} \|").Count = 80, "Paralleelsed sündmused peavad säilima tervikuna.")
            Dim lines = File.ReadAllLines(Path.ChangeExtension(initial, ".jsonl"))
            Require(lines.Length = 81, "Kõik paralleelsed sündmused peavad jõudma ka JSONL-i.")
            For index = 0 To lines.Length - 1
                Using entry = JsonDocument.Parse(lines(index))
                    Require(entry.RootElement.GetProperty("sequence").GetInt64() = index + 1 AndAlso entry.RootElement.GetProperty("schema_version").GetInt32() = 1, "Sündmuste järjekord ja formaadiversioon peavad säilima.")
                End Using
            Next

            Dim failure As Exception = Nothing
            Try
                Throw New IOException("Sisemine viga")
            Catch ex As IOException
                failure = New InvalidOperationException("Faili analüüs ebaõnnestus", ex)
            End Try
            log.Write("Analüüs", failure.ToString(), True, "test.dxf", failure, "error")
            Dim errors = File.ReadAllText(Path.Combine(primary, "Logi", "error.log"))
            Require(errors.Contains("VIGA") AndAlso errors.Contains("Sisemine viga") AndAlso errors.Contains("DiagnosticLogRegression"), "Vealogis peavad olema sisemine erind ja veajälg.")
            Using operation = log.BeginOperation("Eksport", "Sisend=test.dxf")
                operation.Complete("Väljund=test_puhas.dxf")
                operation.Complete("Seda teist lõppu ei tohi lisada")
            End Using
            Using operation = log.BeginOperation("Katkestus", "cancel")
            End Using
            Dim content = File.ReadAllText(initial)
            Dim beginId = Regex.Match(content, "Eksport / ALGUS / ([a-f0-9]{8})").Groups(1).Value
            Require(beginId.Length = 8 AndAlso content.Contains("Eksport / VALMIS / " & beginId), "Tööetapi algus ja lõpp peavad jagama tunnust.")
            Require(Regex.Matches(content, "Eksport / VALMIS").Count = 1 AndAlso content.Contains("Kestus_ms=") AndAlso content.Contains("Katkestus / LÕPP EDUKUSE KINNITUSETA"), "Kestus, katkestus ja ühekordne lõpetamine peavad säilima.")
            Require(Not content.Contains("Eksport / LÕPP EDUKUSE KINNITUSETA"), "Edukat toimingut ei tohi katkestuseks märkida.")
            Dim records = File.ReadAllLines(Path.ChangeExtension(initial, ".jsonl")).Select(Function(line) JsonDocument.Parse(line)).ToArray()
            Try
                Dim problem = records.Single(Function(entry) entry.RootElement.GetProperty("severity").GetString() = "ERROR").RootElement
                Require(problem.GetProperty("file_path").GetString() = "test.dxf" AndAlso problem.GetProperty("error_fingerprint").GetString().Length = 16 AndAlso problem.GetProperty("error_trace").GetString().Contains("Sisemine viga"), "Failitee, vigade tunnus ja täielik veajälg peavad säilima JSONL-is.")
                Dim finished = records.Single(Function(entry) entry.RootElement.GetProperty("event_kind").GetString() = "operation_completed").RootElement
                Require(finished.GetProperty("operation_id").GetString() = beginId AndAlso finished.GetProperty("duration_ms").GetInt64() >= 0, "Masinloetav lõpp peab sisaldama toimingu tunnust ja kestust.")
            Finally
                For Each record In records : record.Dispose() : Next
            End Try

            ' Block with a file rather than permissions, including for admin/root tests.
            Dim blocked = Path.Combine(temporary, "blocked")
            Directory.CreateDirectory(blocked)
            File.WriteAllText(Path.Combine(blocked, "Logi"), "not a directory")
            Dim redirected As New DiagnosticSessionLog(blocked, fallback, "test")
            Dim actual = redirected.Write("Varutee", "teade", True)
            Require(File.Exists(actual) AndAlso Path.GetDirectoryName(actual) = fallback AndAlso redirected.LogPath = actual, "Kirjutuskeelu korral peab kasutama tegelikku varukausta.")
            Require(File.ReadAllText(actual).Contains("Eelistatud logikausta kirjutamine ebaõnnestus"), "Varutee põhjus peab logis nähtav olema.")
            Dim second As New DiagnosticSessionLog(blocked, fallback, "test")
            Require(second.Write("Teine käivitus", "test") <> actual, "Eraldi käivitustel peavad olema eraldi logid.")

            File.Delete(Path.Combine(primary, "Logi", "error.log"))
            Directory.CreateDirectory(Path.Combine(primary, "Logi", "error.log"))
            Dim saved = log.Write("Abilogi viga", "Peamine logi peab säilima", True)
            Require(saved = initial AndAlso File.ReadAllText(initial).Contains("Peamine logi peab säilima"), "error.log tõrge ei tohi edukat põhilogi peita ega mujale suunata.")
            Require(File.ReadAllLines(Path.ChangeExtension(initial, ".jsonl")).Last().Contains("Abilogi viga"), "error.log tõrge ei tohi takistada JSONL-i kirjutamist.")
            Dim sidecar = Path.ChangeExtension(initial, ".jsonl")
            File.Delete(sidecar) : Directory.CreateDirectory(sidecar)
            Require(log.Write("JSONL tõrge", "tekst säilib") = initial AndAlso File.ReadAllText(initial).Contains("Sündmuslogi kirjutamine ebaõnnestus"), "JSONL tõrge peab jätma põhilogi alles ja näitama kogumisprobleemi.")
            Dim impossible = Path.Combine(temporary, "no-fallback")
            File.WriteAllText(impossible, "blocked")
            Dim unavailable As New DiagnosticSessionLog(blocked, impossible, "test")
            Require(unavailable.Write("Viga", "test", True).Contains("ebaõnnestus"), "Logi tõrge ei tohi töötlust erindiga katkestada.")
            Using operation = unavailable.BeginOperation("Töö ilma logita", "test")
                operation.Complete()
            End Using
            Console.WriteLine("PASS: EXE-kausta logi, Unicode, 80 paralleelset sündmust, veajälg, kestused, varukaust ja logimise tõrgete taluvus.")
        Finally
            Directory.Delete(temporary, True)
        End Try
    End Sub

    Private Sub Require(condition As Boolean, message As String)
        If Not condition Then Throw New InvalidDataException(message)
    End Sub
End Module
