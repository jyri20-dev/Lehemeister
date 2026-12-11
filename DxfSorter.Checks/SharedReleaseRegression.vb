Imports System.IO
Imports System.Security.Cryptography
Imports System.Text.Json
Imports DxfSorter

Friend Module SharedReleaseRegression
    Public Sub Run()
        Dim root = Directory.CreateTempSubdirectory("lehemeister-update-test-").FullName
        Try
            Dim source = Directory.CreateDirectory(Path.Combine(root, "source")).FullName
            Dim local = Directory.CreateDirectory(Path.Combine(root, "local")).FullName
            Dim stage = Path.Combine(root, "stage")
            Dim manifest = Path.Combine(root, "uuendus.json")
            Dim exe = Path.Combine(local, SharedRelease.ExecutableName)
            Dim log = Directory.CreateDirectory(Path.Combine(local, "Logi")).FullName
            File.WriteAllText(Path.Combine(log, "test.log"), "alles")
            File.WriteAllText(exe, "vana")
            File.WriteAllText(Path.Combine(local, "sama.txt"), "sama")
            File.WriteAllText(Path.Combine(source, "sama.txt"), "sama")
            File.WriteAllText(Path.Combine(source, SharedRelease.ExecutableName), "uus")
            File.WriteAllText(Path.Combine(source, "uus.txt"), "puudus")
            Dim release As New SharedRelease With {.Version = "2.0.1", .Files = {
                SharedRelease.ExecutableName, "sama.txt", "uus.txt"}.Select(Function(name) New SharedReleaseFile With {
                    .Path = name, .Sha256 = HashOf(Path.Combine(source, name))}).ToList()}
            File.WriteAllText(manifest, JsonSerializer.Serialize(release))
            release = SharedRelease.Read(manifest)
            Expect(release.IsNewerThan(New Version(2, 0, 0, 0)) AndAlso Not release.IsNewerThan(New Version(2, 0, 1, 0)), "versioonide võrdlus")
            Dim changed = release.Stage(source, local, stage)
            Expect(changed.Count = 2 AndAlso Not File.Exists(Path.Combine(stage, "sama.txt")), "laadib ainult puuduvad või muudetud failid")
            ' Takista viimase faili paigaldamist. Esimesena lisatud fail tuleb tagasi võtta.
            File.Delete(exe)
            Directory.CreateDirectory(exe)
            Try
                SharedRelease.Apply(local, stage, changed)
                Throw New InvalidOperationException("Vigase sihtkohaga uuendus õnnestus.")
            Catch ex As IOException
                Expect(Not File.Exists(Path.Combine(local, "uus.txt")), "poolik uuendus võetakse tagasi")
            End Try
            Directory.Delete(exe)
            File.WriteAllText(exe, "vana")
            SharedRelease.Apply(local, stage, changed)
            Expect(File.ReadAllText(exe) = "uus" AndAlso File.ReadAllText(Path.Combine(log, "test.log")) = "alles", "EXE uueneb ja Logi säilib")
            File.WriteAllText(Path.Combine(stage, SharedRelease.ExecutableName), "rikutud")
            Try
                SharedRelease.Apply(local, stage, changed)
                Throw New InvalidOperationException("Rikutud pakett paigaldati.")
            Catch ex As InvalidDataException
                Expect(File.ReadAllText(exe) = "uus", "vigase kontrollsummaga faili ei paigaldata")
            End Try
            For Each forbidden In {"Logi/test.log", "../valja.txt"}
                release.Files.Add(New SharedReleaseFile With {.Path = forbidden, .Sha256 = New String("0"c, 64)})
                File.WriteAllText(manifest, JsonSerializer.Serialize(release))
                Try
                    SharedRelease.Read(manifest)
                    Throw New InvalidOperationException("Lubamatu uuenduse failitee: " & forbidden)
                Catch ex As InvalidDataException
                End Try
                release.Files.RemoveAt(release.Files.Count - 1)
            Next
            Console.WriteLine("PASS: serveriuuendus — versioon, puuduvad ja muutunud failid, räsikontroll, taastamine ning Logi säilimine.")
        Finally
            Directory.Delete(root, True)
        End Try
    End Sub

    Private Function HashOf(path As String) As String
        Return Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)))
    End Function

    Private Sub Expect(condition As Boolean, message As String)
        If Not condition Then Throw New InvalidOperationException("Serveriuuendus: " & message)
    End Sub
End Module
