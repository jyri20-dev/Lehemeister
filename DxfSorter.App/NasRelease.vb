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

    ' Kodusest serverist leitud versiooni kaust algab sellega: allalaadimine teab, kust fail tuua.
    Private Const HomeMark As String = "kodu-"
    ' Nii kaua ootab käsitsi kontroll, kuni NAS kausta pandud faili kasutusele võtab (NAS ootab ise u 20 s, et kopeerimine oleks lõppenud).
    Private Const PendingWaitSeconds As Integer = 90

    ''' <summary>Versioon, mis on NAS-i kaustas, aga ei ole veel kasutusel (viimase kontrolli seis); tühi, kui ei ole.</summary>
    Public Property PendingVersion As String = ""

    ''' <summary>Viimase kontrolli tulemus sõnadega ("NAS 192.168.1.31: 1.38.0"): kasutaja näeb, kust ja mida vaadati.</summary>
    Public Property LastLook As String = ""

    Private Function Ask(home As Boolean) As JsonNode
        Try
            ' Eraldi lõimes: HTTP ootamine ei tohi sõltuda kutsuja lõime sünkroonimiskontekstist.
            If Not home Then Return Task.Run(Function() NasAccount.SendAsync("ping")).GetAwaiter().GetResult()
            Using client = NasAccount.BackupFileClient(TimeSpan.FromSeconds(8))
                If client Is Nothing Then Return Nothing
                Return JsonNode.Parse(Task.Run(Function() client.GetStringAsync("api.php?a=ping")).GetAwaiter().GetResult())
            End Using
        Catch ex As Exception When TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException OrElse
            TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is IOException OrElse TypeOf ex Is JsonException OrElse TypeOf ex Is InvalidOperationException
            Return Nothing
        End Try
    End Function

    Private Function TextOf(reply As JsonNode, name As String) As String
        Dim value = TryCast(reply(name), JsonValue)
        Dim text As String = Nothing
        Return If(value IsNot Nothing AndAlso value.TryGetValue(text), text, "")
    End Function

    ''' <summary>
    ''' NAS-is olev versioon, kui see on installitust uuem; muidu (Nothing, Nothing). Answered = mõni server vastas ja seal on programm.
    ''' Kui töö NAS ei vasta, küsitakse kodusest serverist. waiting (käsitsi kontroll): NAS-i kausta äsja pandud programmi oodatakse,
    ''' kuni NAS selle kasutusele võtab; kutsutakse ootel versiooniga. Ei viska erindit, kui server ei vasta.
    ''' </summary>
    Public Function Find(installed As Version, ByRef answered As Boolean, Optional waiting As Action(Of String) = Nothing) As (Release As SharedRelease, Source As String)
        answered = False
        PendingVersion = ""
        Dim home = False
        Dim ping = Ask(False)
        If ping Is Nothing Then
            home = True
            ping = Ask(True)
        End If
        LastLook = If(ping Is Nothing, "NAS ei vastanud", If(home, "kodune server", "NAS " & New Uri(NasAccount.Address).Host))
        If ping Is Nothing Then Return (Nothing, Nothing)
        Dim until = Environment.TickCount64 + PendingWaitSeconds * 1000L
        Do
            Dim coming As Version = Nothing
            If Not Version.TryParse(TextOf(ping, "release_pending"), coming) Then Exit Do
            PendingVersion = SharedRelease.VersionText(coming)
            If waiting Is Nothing OrElse Environment.TickCount64 > until Then Exit Do
            waiting(PendingVersion)
            Threading.Thread.Sleep(3000)
            Dim again = Ask(home)
            If again IsNot Nothing Then
                ping = again
                PendingVersion = ""
            End If
        Loop
        Dim release = TryCast(ping("release"), JsonObject)
        If release Is Nothing Then
            LastLook &= If(PendingVersion = "", ": programmi ei ole", ": " & PendingVersion & " on kohe tulemas")
            Return (Nothing, Nothing)
        End If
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
        LastLook &= ": " & SharedRelease.VersionText(number) & If(PendingVersion = "", "", ", " & PendingVersion & " on kohe tulemas")
        Dim found As New SharedRelease With {.Version = SharedRelease.VersionText(number),
            .Files = New List(Of SharedReleaseFile) From {New SharedReleaseFile With {.Path = SharedRelease.ExecutableName, .Sha256 = sha.ToUpperInvariant()}}}
        If Not found.IsNewerThan(installed) Then Return (Nothing, Nothing)
        Return (found, Path.Combine(CacheRoot, If(home, HomeMark, "") & found.Version))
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
        Dim homeClient = If(Path.GetFileName(folder).StartsWith(HomeMark, StringComparison.Ordinal), NasAccount.BackupFileClient(TimeSpan.FromSeconds(20)), Nothing)
        Dim client = If(homeClient, NasAccount.FileClient())
        Try
            Task.Run(Async Function()
                         ' ResponseHeadersRead: kliendi ajapiir kehtib ainult vastuse päiseni, mitte suure faili lugemiseni.
                         Using response = Await client.GetAsync("api.php?a=release_get", HttpCompletionOption.ResponseHeadersRead)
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
            homeClient?.Dispose()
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
