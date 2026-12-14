Imports System.IO
Imports System.Security.Cryptography
Imports System.Text.Json

''' <summary>Võrgukettal avaldatud muutumatu versioon ja kohalikult ette valmistatud failid.</summary>
Public NotInheritable Class SharedRelease
    Public Const ManifestName As String = "uuendus.json"
    Public Const ExecutableName As String = "Lehemeister.exe"
    Private Shared ReadOnly JsonOptions As New JsonSerializerOptions With {.PropertyNameCaseInsensitive = True}

    Public Property Version As String
    Public Property Files As List(Of SharedReleaseFile)

    Public Shared Function Read(manifest As String) As SharedRelease
        Using stream As New FileStream(manifest, FileMode.Open, FileAccess.Read, FileShare.Read Or FileShare.Delete)
            If stream.Length > 1024 * 1024 Then Throw New InvalidDataException("Uuenduse faililoend on liiga suur.")
            Dim release = JsonSerializer.Deserialize(Of SharedRelease)(stream, JsonOptions)
            Dim number As System.Version = Nothing
            If release Is Nothing OrElse Not System.Version.TryParse(release.Version, number) OrElse release.Version <> number.ToString() OrElse release.Files Is Nothing Then
                Throw New InvalidDataException("Uuenduse versioon või faililoend on vigane.")
            End If
            Dim names As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
            For Each item In release.Files
                If item Is Nothing OrElse String.IsNullOrEmpty(item.Path) OrElse Not names.Add(item.Path) OrElse
                    item.Sha256 Is Nothing OrElse item.Sha256.Length <> 64 OrElse Not item.Sha256.All(AddressOf Uri.IsHexDigit) Then
                    Throw New InvalidDataException("Uuenduse faililoendis on vigane kirje.")
                End If
                ValidatePath(item.Path)
            Next
            If Not names.Contains(ExecutableName) Then Throw New InvalidDataException("Uuendusest puudub " & ExecutableName & ".")
            Return release
        End Using
    End Function

    Public Function IsNewerThan(installed As System.Version) As Boolean
        Dim candidate = System.Version.Parse(Version)
        Dim normalized As New System.Version(candidate.Major, candidate.Minor, Math.Max(0, candidate.Build), Math.Max(0, candidate.Revision))
        Return normalized > installed
    End Function

    Public Const VersionsFolder As String = "versioonid"
    ' Käsitsi serverisse kopeeritud versioonis loetakse failid ise läbi; nii suurt kausta ei käida läbi.
    Private Const MaxDiscoveredFiles As Integer = 5000

    ''' <summary>
    ''' Serveri uusim versioon ja kaust, kust failid kopeeritakse, või Nothing, kui installitud versioon on uusim.
    ''' Avaldusskripti faililoend (uuendus.json + versioonid\X) ja käsitsi kopeeritud Lehemeister.exe (serveri kaust,
    ''' selle alamkaust või versioonid\X) on mõlemad lubatud; võrdse versiooni korral eelistatakse faililoendit.
    ''' versionOf loeb EXE-faili versiooni (Windowsis FileVersionInfo); faile räsitakse ainult siis, kui versioon on uuem.
    ''' </summary>
    Public Shared Function Discover(share As String, versionOf As Func(Of String, System.Version), installed As System.Version) As (Release As SharedRelease, Source As String)
        If Not Directory.Exists(share) Then Throw New DirectoryNotFoundException("Uuenduste serverikaust ei ole kättesaadav: " & share)
        Dim manifest = Path.Combine(share, ManifestName)
        Dim listed As SharedRelease = Nothing
        Dim bestNumber As System.Version = Nothing
        Dim bestFolder As String = Nothing
        If File.Exists(manifest) Then
            listed = Read(manifest)
            bestNumber = Normalize(System.Version.Parse(listed.Version))
        End If
        For Each folder In CandidateFolders(share)
            Dim number As System.Version = Nothing
            Try
                number = versionOf(Path.Combine(folder, ExecutableName))
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException OrElse
                TypeOf ex Is InvalidDataException OrElse TypeOf ex Is FormatException OrElse TypeOf ex Is ArgumentException
                Continue For
            End Try
            If number Is Nothing OrElse number.Major < 1 Then Continue For
            number = Normalize(number)
            If bestNumber IsNot Nothing AndAlso number <= bestNumber Then Continue For
            bestNumber = number
            bestFolder = folder
        Next
        If bestNumber Is Nothing Then
            Throw New FileNotFoundException("Serveri kaustas ei ole uuendust: puudub nii " & ManifestName & " kui ka " & ExecutableName & ". Kaust: " & share)
        End If
        If bestNumber <= Normalize(installed) Then Return (Nothing, Nothing)
        If bestFolder Is Nothing Then Return (listed, Path.Combine(share, VersionsFolder, listed.Version))
        Dim isRoot = String.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(bestFolder)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(share)), StringComparison.OrdinalIgnoreCase)
        Return (FromFolder(bestFolder, bestNumber, isRoot), bestFolder)
    End Function

    ' Kaustad, kus võib olla käsitsi kopeeritud Lehemeister.exe: serveri kaust, selle alamkaustad ja versioonid\*.
    Private Shared Function CandidateFolders(share As String) As List(Of String)
        Dim folders As New List(Of String) From {share}
        For Each parent In {share, Path.Combine(share, VersionsFolder)}
            If Not Directory.Exists(parent) Then Continue For
            For Each child In Directory.EnumerateDirectories(parent)
                Dim name = Path.GetFileName(child)
                If name.StartsWith(".", StringComparison.Ordinal) OrElse name.Equals("Logi", StringComparison.OrdinalIgnoreCase) OrElse
                    name.Equals(VersionsFolder, StringComparison.OrdinalIgnoreCase) Then Continue For
                folders.Add(child)
            Next
        Next
        Return folders.Where(Function(folder) File.Exists(Path.Combine(folder, ExecutableName))).ToList()
    End Function

    ' Faililoend kaustast, kuhu uus versioon on käsitsi kopeeritud (Logi, .pdb, ajutised failid ja teised versioonid jäävad välja).
    Friend Shared Function FromFolder(folder As String, number As System.Version, isShareRoot As Boolean) As SharedRelease
        Dim files As New List(Of SharedReleaseFile)
        Dim pending As New Stack(Of String)
        pending.Push(folder)
        While pending.Count > 0
            Dim current = pending.Pop()
            Dim atTop = String.Equals(current, folder, StringComparison.Ordinal)
            For Each child In Directory.EnumerateDirectories(current)
                Dim name = Path.GetFileName(child)
                If name.StartsWith(".", StringComparison.Ordinal) OrElse name.Equals("Logi", StringComparison.OrdinalIgnoreCase) Then Continue For
                If (File.GetAttributes(child) And FileAttributes.ReparsePoint) <> 0 Then Continue For
                If isShareRoot AndAlso atTop AndAlso name.Equals(VersionsFolder, StringComparison.OrdinalIgnoreCase) Then Continue For
                ' Teine versioon samas kaustas (nt vana koopia alamkaustas) ei kuulu sellesse uuendusse.
                If File.Exists(Path.Combine(child, ExecutableName)) Then Continue For
                pending.Push(child)
            Next
            For Each entry In Directory.EnumerateFiles(current)
                Dim name = Path.GetFileName(entry)
                If name.StartsWith(".", StringComparison.Ordinal) OrElse name.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase) OrElse
                    (atTop AndAlso name.Equals(ManifestName, StringComparison.OrdinalIgnoreCase)) Then Continue For
                Dim relative = Path.GetRelativePath(folder, entry).Replace(Path.DirectorySeparatorChar, "/"c)
                ValidatePath(relative)
                Using stream As New FileStream(entry, FileMode.Open, FileAccess.Read, FileShare.Read Or FileShare.Delete)
                    files.Add(New SharedReleaseFile With {.Path = relative, .Sha256 = Convert.ToHexString(SHA256.HashData(stream))})
                End Using
                If files.Count > MaxDiscoveredFiles Then Throw New InvalidDataException("Uuenduse kaustas on liiga palju faile: " & folder)
            Next
        End While
        Return New SharedRelease With {.Version = VersionText(number), .Files = files}
    End Function

    ' Nagu avaldusskript: 1.12.17 (neljas osa ainult siis, kui see ei ole 0).
    Public Shared Function VersionText(number As System.Version) As String
        Dim value = Normalize(number)
        Return If(value.Revision = 0, value.ToString(3), value.ToString())
    End Function

    Private Shared Function Normalize(value As System.Version) As System.Version
        Return New System.Version(value.Major, value.Minor, Math.Max(0, value.Build), Math.Max(0, value.Revision))
    End Function

    ''' <summary>Koopiad ja räsikontroll enne installatsiooni muutmist. Tagastab ainult asendamist vajavad failid.</summary>
    Public Function Stage(source As String, installation As String, staging As String) As List(Of SharedReleaseFile)
        Dim changed As New List(Of SharedReleaseFile)
        For Each item In Files
            Dim target = Under(installation, item.Path)
            If Matches(target, item.Sha256) Then Continue For
            Dim staged = Under(staging, item.Path)
            Directory.CreateDirectory(Path.GetDirectoryName(staged))
            File.Copy(Under(source, item.Path), staged)
            If Not Matches(staged, item.Sha256) Then Throw New InvalidDataException("Uuenduse faili kontrollsumma ei klapi: " & item.Path)
            changed.Add(item)
        Next
        Return changed
    End Function

    Public Shared Sub Apply(installation As String, staging As String, changed As IEnumerable(Of SharedReleaseFile))
        Dim entries = changed.OrderBy(Function(item) item.Path.Equals(ExecutableName, StringComparison.OrdinalIgnoreCase)).ToList()
        ' Kontrolli kõik failid uuesti enne esimese faili asendamist.
        For Each item In entries
            If Not Matches(Under(staging, item.Path), item.Sha256) Then Throw New InvalidDataException("Uuenduse faili kontrollsumma ei klapi: " & item.Path)
        Next
        Dim backups As New List(Of (Target As String, Backup As String))
        Try
            For Each item In entries
                Dim target = Under(installation, item.Path)
                Dim folder = Path.GetDirectoryName(target)
                Directory.CreateDirectory(folder)
                Dim suffix = Guid.NewGuid().ToString("N")
                Dim incoming = Path.Combine(folder, ".lehemeister-" & suffix & ".tmp")
                Dim backup = If(File.Exists(target), Path.Combine(folder, ".lehemeister-" & suffix & ".bak"), Nothing)
                Try
                    File.Copy(Under(staging, item.Path), incoming)
                    If backup Is Nothing Then
                        File.Move(incoming, target)
                    Else
                        File.Replace(incoming, target, backup)
                    End If
                    backups.Add((target, backup))
                Finally
                    File.Delete(incoming)
                End Try
            Next
        Catch original As Exception
            Dim errors As New List(Of Exception) From {original}
            For i = backups.Count - 1 To 0 Step -1
                Dim item = backups(i)
                Try
                    If item.Backup Is Nothing Then
                        File.Delete(item.Target)
                    Else
                        File.Move(item.Backup, item.Target, True)
                    End If
                Catch restoreError As Exception
                    errors.Add(New IOException("Eelmist faili ei saanud taastada: " & item.Backup, restoreError))
                End Try
            Next
            If errors.Count > 1 Then Throw New AggregateException("Uuendus katkes ja osa faile vajab varukoopiast taastamist.", errors)
            Throw
        End Try
        For Each item In backups
            If item.Backup Is Nothing Then Continue For
            Try
                File.Delete(item.Backup)
            Catch ex As IOException
                ' Uuendus on juba rakendatud. Varukoopia võib kustutada hiljem.
            Catch ex As UnauthorizedAccessException
            End Try
        Next
    End Sub

    Private Shared Function Matches(file As String, hash As String) As Boolean
        If Not System.IO.File.Exists(file) Then Return False
        Using stream = System.IO.File.OpenRead(file)
            Return Convert.ToHexString(SHA256.HashData(stream)).Equals(hash, StringComparison.OrdinalIgnoreCase)
        End Using
    End Function

    Private Shared Sub ValidatePath(relative As String)
        Dim segments = relative.Split("/"c)
        If segments.Any(Function(segment) segment.Length = 0 OrElse segment = "." OrElse segment = ".." OrElse
            segment.EndsWith(".", StringComparison.Ordinal) OrElse segment.EndsWith(" ", StringComparison.Ordinal) OrElse
            segment.Any(Function(c) Char.IsControl(c) OrElse "\:<>|*?""".Contains(c))) OrElse
            segments(0).Equals("Logi", StringComparison.OrdinalIgnoreCase) OrElse
            segments(0).StartsWith(".lehemeister-", StringComparison.OrdinalIgnoreCase) Then
            Throw New InvalidDataException("Uuendus sisaldab lubamatut failiteed: " & relative)
        End If
    End Sub

    Private Shared Function Under(root As String, relative As String) As String
        ValidatePath(relative)
        Dim current = root
        For Each segment In relative.Split("/"c)
            current = Path.Combine(current, segment)
            If (File.Exists(current) OrElse Directory.Exists(current)) AndAlso
                (File.GetAttributes(current) And FileAttributes.ReparsePoint) <> 0 Then
                Throw New IOException("Uuendus ei läbi sümbollinki: " & current)
            End If
        Next
        Return current
    End Function
End Class

Public NotInheritable Class SharedReleaseFile
    Public Property Path As String
    Public Property Sha256 As String
End Class
