Imports System.IO
Imports System.Net.Http
Imports System.Security.Cryptography
Imports System.Text.Json
Imports System.Text.Json.Nodes
Imports System.Threading.Tasks
Imports DxfSorter

''' <summary>
''' Windowsi programm NAS-is (kasutaja soov 19.12.2026: "koht kus ma nas serveris selle exeti panen et sealt saab alla edaspidi laadida").
''' Administraator laadib Lehemeister.exe veebis üles (Haldus → Kasutajad → Seaded → Windowsi programm NAS-is); programm küsib
''' NAS-ilt versiooni (api.php?a=ping, väli release) ja laadib uuema EXE HTTP-ga alla (api.php?a=release_get). Võrgukausta ei ole vaja.
''' Leidmine on kiire (ainult ping); fail laaditakse alles uuendamise ajal kasutaja kausta ja kontrollitakse SHA-256-ga.
''' </summary>
Friend Module NasRelease
    Private Const PartName As String = ".allalaadimine.tmp"

    Private ReadOnly Property CacheRoot As String
        Get
            Return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DxfSorter", "uuendus-nas")
        End Get
    End Property

    ''' <summary>Kas uuenduse allikas on NAS-i HTTP (mitte võrgukaust): siis tuleb fail enne kopeerimist alla laadida.</summary>
    Public Function IsNasSource(source As String) As Boolean
        If String.IsNullOrEmpty(source) Then Return False
        Dim root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(CacheRoot)) & Path.DirectorySeparatorChar
        Return Path.GetFullPath(source).StartsWith(root, StringComparison.OrdinalIgnoreCase)
    End Function

    ''' <summary>
    ''' NAS-i üles laaditud versioon, kui see on installitust uuem; muidu (Nothing, Nothing). Answered = NAS vastas ja seal on programm.
    ''' Ei viska erindit, kui NAS ei vasta: siis otsitakse uuendust ainult võrgukaustadest nagu enne.
    ''' </summary>
    Public Function Find(installed As Version, ByRef answered As Boolean) As (Release As SharedRelease, Source As String)
        answered = False
        Dim ping As JsonNode
        Try
            ' Eraldi lõimes: HTTP ootamine ei tohi sõltuda kutsuja lõime sünkroonimiskontekstist.
            ping = Task.Run(Function() NasAccount.SendAsync("ping")).GetAwaiter().GetResult()
        Catch ex As Exception When TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException OrElse
            TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is IOException OrElse TypeOf ex Is JsonException
            Return (Nothing, Nothing)
        End Try
        Dim release = TryCast(ping("release"), JsonObject)
        If release Is Nothing Then Return (Nothing, Nothing)
        Dim number As Version = Nothing
        Dim sha As String = Nothing
        Try
            sha = release("sha")?.GetValue(Of String)()
            If Not Version.TryParse(release("version")?.GetValue(Of String)(), number) Then Return (Nothing, Nothing)
        Catch ex As Exception When TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is FormatException
            Return (Nothing, Nothing)
        End Try
        If number.Major < 1 OrElse sha Is Nothing OrElse sha.Length <> 64 OrElse Not sha.All(AddressOf Uri.IsHexDigit) Then Return (Nothing, Nothing)
        answered = True
        Dim found As New SharedRelease With {.Version = SharedRelease.VersionText(number),
            .Files = New List(Of SharedReleaseFile) From {New SharedReleaseFile With {.Path = SharedRelease.ExecutableName, .Sha256 = sha.ToUpperInvariant()}}}
        If Not found.IsNewerThan(installed) Then Return (Nothing, Nothing)
        Return (found, Path.Combine(CacheRoot, found.Version))
    End Function

    ''' <summary>Laadib NAS-ist leitud versiooni EXE kausta <paramref name="folder"/> (Find-i Source) ja kontrollib SHA-256.</summary>
    Public Sub Download(release As SharedRelease, folder As String)
        Dim expected = release.Files.First(Function(item) item.Path.Equals(SharedRelease.ExecutableName, StringComparison.OrdinalIgnoreCase)).Sha256
        Dim target = Path.Combine(folder, SharedRelease.ExecutableName)
        If File.Exists(target) AndAlso HashOf(target).Equals(expected, StringComparison.OrdinalIgnoreCase) Then Return
        ' Vanad allalaaditud versioonid ära: kaustas hoitakse ainult viimast.
        If Directory.Exists(CacheRoot) Then
            For Each old In Directory.GetDirectories(CacheRoot)
                WorkspaceUpdate.TryDelete(old)
            Next
        End If
        Directory.CreateDirectory(folder)
        Dim part = Path.Combine(folder, PartName)
        Try
            Task.Run(Async Function()
                         ' ResponseHeadersRead: kliendi 6 s ajapiir kehtib ainult vastuse päiseni, mitte suure faili lugemiseni.
                         Using response = Await NasAccount.FileClient().GetAsync("api.php?a=release_get", HttpCompletionOption.ResponseHeadersRead)
                             If Not response.IsSuccessStatusCode Then
                                 Throw New IOException("NAS ei andnud programmi faili (vastus " & CInt(response.StatusCode).ToString(Globalization.CultureInfo.InvariantCulture) & ").")
                             End If
                             Using input = Await response.Content.ReadAsStreamAsync()
                                 Using output As New FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20)
                                     Await input.CopyToAsync(output)
                                 End Using
                             End Using
                         End Using
                     End Function).GetAwaiter().GetResult()
            If Not HashOf(part).Equals(expected, StringComparison.OrdinalIgnoreCase) Then
                Throw New InvalidDataException("NAS-ist laaditud programmi kontrollsumma ei klapi. Proovi uuesti; kui kordub, laadi Lehemeister.exe halduses uuesti üles.")
            End If
            File.Move(part, target, True)
        Catch ex As HttpRequestException
            Throw New IOException("Programmi allalaadimine NAS-ist katkes: " & ex.Message, ex)
        Catch ex As TaskCanceledException
            Throw New IOException("NAS ei vastanud programmi allalaadimisel.", ex)
        Finally
            Try
                If File.Exists(part) Then File.Delete(part)
            Catch ex As IOException
            Catch ex As UnauthorizedAccessException
            End Try
        End Try
    End Sub

    Private Function HashOf(file As String) As String
        Using stream = IO.File.OpenRead(file)
            Return Convert.ToHexString(SHA256.HashData(stream))
        End Using
    End Function
End Module
