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
            Discovery(Path.Combine(root, "server"))
            Console.WriteLine("PASS: serveriuuendus — versioon, puuduvad ja muutunud failid, räsikontroll, taastamine ning Logi säilimine; käsitsi serverisse kopeeritud EXE ilma uuendus.json-ita.")
        Finally
            Directory.Delete(root, True)
        End Try
    End Sub

    ' 12.12.2026: uus versioon kopeeriti serverisse käsitsi (uuendus.json puudus) ja uuendus ei leidnud seda.
    ' Sünteetiline server: EXE "versioon" on faili sisu (Windowsis loeb seda FileVersionInfo).
    Private Sub Discovery(share As String)
        Dim versionOf As Func(Of String, Version) = Function(exe) Version.Parse(File.ReadAllText(exe).Trim())
        Dim installed As New Version(1, 12, 16, 0)
        Try
            SharedRelease.Discover(share, versionOf, installed)
            Throw New InvalidOperationException("Puuduv serverikaust ei andnud viga.")
        Catch ex As DirectoryNotFoundException
        End Try
        Directory.CreateDirectory(share)
        Try
            SharedRelease.Discover(share, versionOf, installed)
            Throw New InvalidOperationException("Tühi serverikaust ei andnud viga.")
        Catch ex As FileNotFoundException
            Expect(ex.Message.Contains(SharedRelease.ManifestName), "tühja serveri teade nimetab puuduva faililoendi")
        End Try
        File.WriteAllText(Path.Combine(share, SharedRelease.ExecutableName), "1.12.17")
        Directory.CreateDirectory(Path.Combine(share, "docs"))
        File.WriteAllText(Path.Combine(share, "docs", "abi.md"), "abi")
        File.WriteAllText(Path.Combine(share, "Lehemeister.pdb"), "silur")
        Directory.CreateDirectory(Path.Combine(share, "Logi"))
        File.WriteAllText(Path.Combine(share, "Logi", "x.log"), "logi")
        Dim old = Directory.CreateDirectory(Path.Combine(share, SharedRelease.VersionsFolder, "1.12.15")).FullName
        File.WriteAllText(Path.Combine(old, SharedRelease.ExecutableName), "1.12.15")
        Dim copy = Directory.CreateDirectory(Path.Combine(share, "vana")).FullName
        File.WriteAllText(Path.Combine(copy, SharedRelease.ExecutableName), "1.12.14")

        Dim found = SharedRelease.Discover(share, versionOf, installed)
        Expect(found.Release IsNot Nothing AndAlso found.Release.Version = "1.12.17" AndAlso found.Source = share, "käsitsi kopeeritud EXE serveri kaustas leitakse")
        Dim names = found.Release.Files.Select(Function(item) item.Path).OrderBy(Function(name) name, StringComparer.Ordinal).ToList()
        Expect(names.SequenceEqual({"Lehemeister.exe", "docs/abi.md"}), "faililoend ilma Logi, .pdb, versioonide ja vana koopiata: " & String.Join(", ", names))
        Dim local = Directory.CreateDirectory(Path.Combine(share, "..", "local2")).FullName
        File.WriteAllText(Path.Combine(local, SharedRelease.ExecutableName), "1.12.16")
        Dim staged = found.Release.Stage(found.Source, local, Path.Combine(share, "..", "stage2"))
        Expect(staged.Count = 2, "käsitsi kopeeritud versiooni failid laaditakse")
        Expect(SharedRelease.Discover(share, versionOf, New Version(1, 12, 17, 0)).Release Is Nothing, "sama versiooniga ei pakuta uuendust")

        ' Avaldusskripti faililoend: võrdse versiooni korral faililoend ja versioonid\X; uuem käsitsi koopia alamkaustas võidab.
        Dim published = Directory.CreateDirectory(Path.Combine(share, SharedRelease.VersionsFolder, "1.12.17")).FullName
        File.WriteAllText(Path.Combine(published, SharedRelease.ExecutableName), "1.12.17")
        Dim listed As New SharedRelease With {.Version = "1.12.17", .Files = New List(Of SharedReleaseFile) From {
            New SharedReleaseFile With {.Path = SharedRelease.ExecutableName, .Sha256 = HashOf(Path.Combine(published, SharedRelease.ExecutableName))}}}
        File.WriteAllText(Path.Combine(share, SharedRelease.ManifestName), JsonSerializer.Serialize(listed))
        found = SharedRelease.Discover(share, versionOf, installed)
        Expect(found.Release.Files.Count = 1 AndAlso found.Source = published, "faililoend on võrdse versiooni korral eelistatud")
        Dim newer = Directory.CreateDirectory(Path.Combine(share, "Lehemeister 1.12.18")).FullName
        File.WriteAllText(Path.Combine(newer, SharedRelease.ExecutableName), "1.12.18")
        found = SharedRelease.Discover(share, versionOf, installed)
        Expect(found.Release.Version = "1.12.18" AndAlso found.Source = newer AndAlso found.Release.Files.Count = 1, "uuem käsitsi koopia alamkaustas leitakse")
        File.WriteAllText(Path.Combine(newer, SharedRelease.ExecutableName), "pole versioon")
        Expect(SharedRelease.Discover(share, versionOf, installed).Release.Version = "1.12.17", "loetamatu EXE jäetakse vahele")
    End Sub

    Private Function HashOf(path As String) As String
        Return Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)))
    End Function

    Private Sub Expect(condition As Boolean, message As String)
        If Not condition Then Throw New InvalidOperationException("Serveriuuendus: " & message)
    End Sub
End Module
