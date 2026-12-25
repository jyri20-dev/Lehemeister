Imports System.Drawing
Imports System.IO
Imports System.Net
Imports System.Net.Http
Imports System.Text
Imports System.Text.Json
Imports System.Text.Json.Nodes
Imports System.Threading.Tasks
Imports System.Windows.Forms

''' <summary>
''' Windowsi programm NAS-i kasutajatega (kasutaja soov 15.12.2026): sisselogimine sama kontoga mis veebis (tavakasutaja kohtvõrgust nimega,
''' administraator parooliga) ja NAS-i administraatori valitud nähtavad tööülesanded (sort = Eralda detailid, laser = Laserile,
''' clean = Puhasta joonis, bend = Painutus). Seanss jäetakse kasutaja kausta meelde. Kui NAS ei vasta, kehtivad viimati teada
''' olnud õigused (esimesel korral kõik).
''' </summary>
Friend Module NasAccount
    Public Const DefaultAddress As String = "http://192.168.1.31/lehemeister/"
    Private Const CookieName As String = "lehemeister_session"
    Public ReadOnly Features As (Key As String, Name As String)() = {("sort", "Eralda detailid"), ("laser", "Laserile"), ("clean", "Puhasta joonis"), ("measure", "Mõõdumeister"), ("sketch", "Joonestus"), ("bend", "Painutus"), ("calc", "Kalkulaator"), ("chat", "Vestlused")}

    Private ReadOnly cookies As New CookieContainer()
    Private client As HttpClient
    Private ReadOnly DeviceId As New Lazy(Of String)(AddressOf GetDeviceId)

    Private Function GetDeviceId() As String
        Dim identity = ""
        Try
            Using machine = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64)
                Using key = machine.OpenSubKey("SOFTWARE\Microsoft\Cryptography")
                    identity = TryCast(key?.GetValue("MachineGuid"), String)
                End Using
            End Using
        Catch ex As Exception When TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is System.Security.SecurityException OrElse TypeOf ex Is IOException
        End Try
        If String.IsNullOrWhiteSpace(identity) Then identity = Environment.MachineName & "/" & Environment.UserDomainName
        Return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes("Lehemeister/Windows/" & identity))).ToLowerInvariant()
    End Function

    ''' <summary>NAS nõuab sisselogimist (pakett on paigaldatud ja vastab).</summary>
    Public Property Required As Boolean
    Public Property Online As Boolean
    Public Property UserName As String = ""
    Public Property UserKey As String = ""
    Public Property IsAdmin As Boolean
    Public Property Hidden As New HashSet(Of String)(StringComparer.Ordinal)
    Public Property StatusText As String = ""

    ' ---- 1.13.93 (kasutaja 22.12.2026): konto all operaatorid (nt painutaja → Tõnu, Sass) ----

    ''' <summary>Selle konto operaatorid (lisab administraator: Kasutajad).</summary>
    Public Property Operators As New List(Of String)
    ''' <summary>1.19.0: kasutajale näidatakse ainult vestlusi (Haldus → Kasutajad → "Näita ainult vestlusi"). NAS peidab talle
    ''' kõik muud tööülesanded (Hidden); põhiaken näitab vestlusi (MainForm.ChatOnlyMode).</summary>
    Public Property ChatOnly As Boolean
    Public Event OperatorChanged()

    Private ReadOnly Property OperatorFile As String
        Get
            Return Path.Combine(Folder, "operaator.txt")
        End Get
    End Property

    ''' <summary>Selles arvutis täna valitud operaator; tühi, kui valimata, eilne või konto nimekirjas enam pole.</summary>
    Public ReadOnly Property CurrentOperator As String
        Get
            Try
                If Operators.Count = 0 OrElse Not File.Exists(OperatorFile) Then Return ""
                Dim parts = File.ReadAllText(OperatorFile).Split(ControlChars.Tab)
                If parts.Length < 2 OrElse parts(1).Trim() <> Date.Today.ToString("yyyy-MM-dd") Then Return ""
                Return If(Operators.FirstOrDefault(Function(name) String.Equals(name, parts(0), StringComparison.CurrentCultureIgnoreCase)), "")
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                Return ""
            End Try
        End Get
    End Property

    Public Sub SetOperator(name As String)
        Try
            Directory.CreateDirectory(Folder)
            File.WriteAllText(OperatorFile, name & ControlChars.Tab & Date.Today.ToString("yyyy-MM-dd"))
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            Diagnostics.EventInfo("Operaator", "Valikut ei saanud salvestada: " & ex.Message)
        End Try
        RaiseEvent OperatorChanged()
    End Sub

    Public Function Visible(feature As String) As Boolean
        Return Not Hidden.Contains(feature)
    End Function

    Private ReadOnly Property Folder As String
        Get
            Return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DxfSorter")
        End Get
    End Property

    Private ReadOnly Property StateFile As String
        Get
            Return Path.Combine(Folder, "nas-konto.json")
        End Get
    End Property

    ''' <summary>NAS-i aadress: %LOCALAPPDATA%\DxfSorter\nas-aadress.txt (esimene rida), muidu ettevõtte NAS.</summary>
    Public ReadOnly Property Address As String
        Get
            Try
                Dim file = Path.Combine(Folder, "nas-aadress.txt")
                If IO.File.Exists(file) Then
                    Dim text = IO.File.ReadAllLines(file).FirstOrDefault()?.Trim()
                    If Not String.IsNullOrEmpty(text) Then Return If(text.EndsWith("/"), text, text & "/")
                End If
            Catch ex As IOException
            End Try
            Return DefaultAddress
        End Get
    End Property

    Private Function Http() As HttpClient
        If client Is Nothing Then
            Dim handler As New HttpClientHandler With {.CookieContainer = cookies, .UseCookies = True}
            client = New HttpClient(handler) With {.BaseAddress = New Uri(Address), .Timeout = TimeSpan.FromSeconds(6)}
            client.DefaultRequestHeaders.Add("X-Lehemeister", "1")
        End If
        Return client
    End Function

    ''' <summary>NAS-i HTTP klient (seansi küpsisega) failide alla- ja üleslaadimiseks (NasDataSync).</summary>
    Friend Function FileClient() As HttpClient
        Return Http()
    End Function

    Private bigClient As HttpClient

    ''' <summary>1.13.54: sama seansiga klient suurte failide allalaadimiseks (jagatud joonis kuni 100 MB); 10 min ooteaeg 6 s asemel.</summary>
    Friend Function LargeFileClient() As HttpClient
        If bigClient Is Nothing OrElse bigClient.BaseAddress Is Nothing OrElse bigClient.BaseAddress.ToString() <> Http().BaseAddress.ToString() Then
            Dim handler As New HttpClientHandler With {.CookieContainer = cookies, .UseCookies = True}
            bigClient = New HttpClient(handler) With {.BaseAddress = Http().BaseAddress, .Timeout = TimeSpan.FromMinutes(10)}
            bigClient.DefaultRequestHeaders.Add("X-Lehemeister", "1")
        End If
        Return bigClient
    End Function

    ''' <summary>Arvuti teade NAS-i (Haldus → Arvutid): käivitamisel ja iga tunni järel. Ei viska erindit.</summary>
    Public Async Function HelloAsync(start As Boolean) As Task
        If Not Required OrElse Not Online OrElse UserKey = "" Then Return
        Try
            Await SendAsync("client_hello", New With {.computer = Environment.MachineName, .version = GetType(NasAccount).Assembly.GetName().Version.ToString(3),
                .windows = Environment.OSVersion.VersionString, .start = start, .sync = NasDataSync.LastStatus}, post:=True).ConfigureAwait(False)
        Catch ex As Exception When TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException OrElse TypeOf ex Is NasException
            Diagnostics.EventInfo("NAS-i kasutaja", "Arvuti teadet ei saanud saata: " & ex.Message)
        End Try
    End Function

    ' ---- Salvestatud olek ----

    Private Class SavedState
        Public Property Login As String = ""
        ''' <summary>E-post + nimi sisselogimisel sisestatud nimi (1.12.46).</summary>
        Public Property Person As String = ""
        Public Property Token As String = ""
        Public Property Name As String = ""
        Public Property Admin As Boolean
        Public Property Hidden As List(Of String) = New List(Of String)()
        Public Property Operators As List(Of String) = New List(Of String)()
        Public Property ChatOnly As Boolean
        Public Property Required As Boolean
        ''' <summary>Viimane kord, kui NAS kasutaja kinnitas (UTC). Litsents: üle LicenseDays päeva → sisselogimine (1.13.0).</summary>
        Public Property Verified As DateTime
        Public Property VerifiedDevice As String = ""
        ''' <summary>NAS-i teatatud uuenduste kaust (Haldus → Seaded).</summary>
        Public Property UpdateFolder As String = ""
        ''' <summary>1.31.0: varu-NAS-i aadress (NAS annab selle sisseloginud kasutajale; Haldus → Seaded → Varu-NAS).</summary>
        Public Property Backup As String = ""
        ''' <summary>1.34.0: varu-NAS-i sertifikaadi SHA-256, kui aadress on IP (sertifikaat ei vasta nimele); tühi = tavaline kontroll.</summary>
        Public Property BackupCert As String = ""
    End Class

    ''' <summary>Litsents (kasutaja soov 16.12.2026): NAS peab kasutaja kinnitama vähemalt iga 30 päeva järel.</summary>
    Public Property LicenseDays As Integer = 30
    Public Property LicenseNoticeDays As Integer = 15

    ''' <summary>Windowsi programmi uuenduste kaust NAS-i järgi (tühi = vaikimisi server).</summary>
    Public ReadOnly Property UpdateFolder As String
        Get
            Return If(updateFolderValue, LoadState().UpdateFolder)
        End Get
    End Property
    Private updateFolderValue As String
    Private backupValue As String
    Private backupCertValue As String

    ''' <summary>Päevi litsentsi kontrollini (ainult kui NAS nõuab sisselogimist).</summary>
    Public Property LicenseDaysLeft As Integer = 30

    Private Function LoadState() As SavedState
        Try
            If File.Exists(StateFile) Then Return If(JsonSerializer.Deserialize(Of SavedState)(File.ReadAllText(StateFile)), New SavedState())
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is JsonException OrElse TypeOf ex Is UnauthorizedAccessException
        End Try
        Return New SavedState()
    End Function

    Private Sub SaveState(login As String, Optional person As String = Nothing, Optional verified As DateTime = Nothing)
        Try
            Directory.CreateDirectory(Folder)
            Dim token = cookies.GetCookies(New Uri(Address))(CookieName)?.Value
            Dim previous = LoadState()
            Dim state As New SavedState With {.Login = login, .Person = If(person, If(login = "", "", previous.Person)), .Token = If(token, ""), .Name = UserName, .Admin = IsAdmin,
                .Hidden = Hidden.ToList(), .Operators = Operators.ToList(), .ChatOnly = ChatOnly, .Required = Required, .Verified = If(verified <> DateTime.MinValue, verified, previous.Verified),
                .VerifiedDevice = If(verified <> DateTime.MinValue, DeviceId.Value, previous.VerifiedDevice),
                .UpdateFolder = If(updateFolderValue, previous.UpdateFolder), .Backup = If(backupValue, previous.Backup),
                .BackupCert = If(backupCertValue, previous.BackupCert)}
            File.WriteAllText(StateFile, JsonSerializer.Serialize(state))
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
        End Try
    End Sub

    ' ---- NAS-i päringud ----

    Public Class NasException
        Inherits Exception
        Public ReadOnly Property Status As Integer
        Public Sub New(message As String, status As Integer)
            MyBase.New(message)
            Me.Status = status
        End Sub
    End Class

    Friend Async Function SendAsync(action As String, Optional body As Object = Nothing, Optional post As Boolean = False) As Task(Of JsonNode)
        Dim response As HttpResponseMessage
        If post Then
            Dim content = New StringContent(JsonSerializer.Serialize(If(body, New Object())), Encoding.UTF8, "application/json")
            response = Await Http().PostAsync("api.php?a=" & action, content)
        Else
            response = Await Http().GetAsync("api.php?a=" & action)
        End If
        Using response
            Dim text = Await response.Content.ReadAsStringAsync()
            Dim reply As JsonNode = Nothing
            Try
                reply = JsonNode.Parse(text)
            Catch ex As JsonException
            End Try
            If reply IsNot Nothing AndAlso IsTrue(reply("ok")) Then Return reply
            ' 1.30.0 (kasutaja 24.12.2026: "NAS vastas 404 ja tööle ei hakka"): Lehemeistri api.php vastab alati JSON-iga. Veebiserveri enda
            ' leht (404, 502, 503 – pakett uueneb, on peatatud või Web Station taaskäivitub) tähendab, et Lehemeister NAS-is ei vasta:
            ' sama mis katkenud ühendus, seega töö jätkub viimaste õiguste ja kehtiva litsentsiga.
            If reply Is Nothing Then Throw New HttpRequestException("NAS vastas " & CInt(response.StatusCode).ToString() & ", aga Lehemeister selles ei tööta.", Nothing, response.StatusCode)
            Dim message = reply?("error")?.GetValue(Of String)()
            Throw New NasException(If(message, "NAS vastas " & CInt(response.StatusCode).ToString() & "."), CInt(response.StatusCode))
        End Using
    End Function

    Private Sub ApplyUser(state As JsonNode)
        Dim user = state("user")
        UserName = If(user?("name")?.GetValue(Of String)(), "")
        UserKey = If(user?("email")?.GetValue(Of String)(), "")
        If UserName = "" Then UserName = UserKey
        IsAdmin = user?("role")?.GetValue(Of String)() = "admin"
        Hidden = New HashSet(Of String)(Strings(state("hidden")), StringComparer.Ordinal)
        ' Vana NAS-i pakett ei tunne Mõõdumeistri õigust: siis kehtib talle puhastaja oma nagu enne 1.13.97.
        If Not Strings(state("features")).Contains("measure") AndAlso Hidden.Contains("clean") Then Hidden.Add("measure")
        ' Vana NAS-i pakett ei tunne Joonestuse õigust (1.22.0): siis näeb seda see, kellel on nii Painutus kui ka puhastaja.
        If Not Strings(state("features")).Contains("sketch") AndAlso (Hidden.Contains("bend") OrElse Hidden.Contains("clean")) Then Hidden.Add("sketch")
        Operators = Strings(user?("operators")).ToList()
        ChatOnly = IsTrue(user?("chat_only")) AndAlso Not IsAdmin
        Dim pendingNode = state("pending")
        Pending = If(pendingNode IsNot Nothing AndAlso pendingNode.GetValueKind() = JsonValueKind.Number, pendingNode.GetValue(Of Integer)(), 0)
    End Sub

    ''' <summary>Administraatorile: kinnitust ootavaid konto taotlusi (auth_state).</summary>
    Public Property Pending As Integer

    ' ---- Konto taotlused (kasutaja soov 15.12.2026) ----

    Public Class AccountRequest
        Public Property Id As String
        Public Property Name As String
        Public Property Email As String
        Public Property Created As DateTime
        Public Property Source As String
    End Class

    ''' <summary>Taotlus: nimi + e-post. True = sama taotlus juba ootas.</summary>
    Public Async Function RegisterAsync(name As String, email As String) As Task(Of Boolean)
        Dim reply = Await SendAsync("register", New With {.name = name, .email = email, .source = "windows", .computer = Environment.MachineName}, post:=True)
        Return IsTrue(reply("already"))
    End Function

    Public Async Function RequestsAsync() As Task(Of List(Of AccountRequest))
        Dim reply = Await SendAsync("requests")
        Dim rows As New List(Of AccountRequest)
        For Each item In If(TryCast(reply("requests"), JsonArray), New JsonArray())
            Dim seconds = If(item("created") Is Nothing, 0L, item("created").GetValue(Of Long)())
            rows.Add(New AccountRequest With {.Id = item("id")?.GetValue(Of String)(), .Name = item("name")?.GetValue(Of String)(), .Email = item("email")?.GetValue(Of String)(),
                .Created = DateTimeOffset.FromUnixTimeSeconds(seconds).LocalDateTime, .Source = item("source")?.GetValue(Of String)()})
        Next
        Return rows
    End Function

    Public Async Function DecideRequestAsync(id As String, approve As Boolean) As Task
        Await SendAsync(If(approve, "request_approve", "request_reject"), New With {.id = id}, post:=True)
        Await RefreshAsync()
    End Function

    Private Function IsTrue(node As JsonNode) As Boolean
        Return node IsNot Nothing AndAlso node.GetValueKind() = JsonValueKind.True
    End Function

    Private Function Strings(node As JsonNode) As IEnumerable(Of String)
        Dim array = TryCast(node, JsonArray)
        If array Is Nothing Then Return Enumerable.Empty(Of String)()
        Return array.Select(Function(item) item?.GetValue(Of String)()).Where(Function(item) item IsNot Nothing).ToList()
    End Function

    ''' <summary>
    ''' Käivitamisel: NAS-i olek, salvestatud seanss või nimi, vajadusel sisselogimise aken. False = kasutaja sulges akna
    ''' (NAS nõuab sisselogimist), programm suletakse.
    ''' </summary>
    ''' <summary>Vaikne käivitus ei saanud sisse, sest parool või nimi tuleb aknas sisestada.</summary>
    Public Property LoginNeeded As Boolean

    ''' <param name="quiet">Taustal käivitus: ühtegi akent ega teadet ei näidata.</param>
    Public Async Function StartAsync(owner As IWin32Window, Optional quiet As Boolean = False) As Task(Of Boolean)
        LoginNeeded = False
        Dim saved = LoadState()
        Dim failure As Exception = Nothing
        Try
            ' 1.30.0: seansi küpsis enne esimest päringut. Enne lisati see alles pärast ping-i: kui NAS käivitamisel ei vastanud ja tuli
            ' hiljem tagasi, küsis kontroll olekut ilma seansita ja lukustas töö ("Seanss on lõppenud"), kuigi seanss kehtis.
            If saved.Token <> "" Then cookies.Add(New Uri(Address), New Cookie(CookieName, saved.Token, New Uri(Address).AbsolutePath))
            Dim ping = Await SendAsync("ping")
            Online = True
            Required = IsTrue(ping("auth"))
            updateFolderValue = If(ping("update_folder")?.GetValue(Of String)(), "")
            Dim days = ping("license_days")
            If days IsNot Nothing AndAlso days.GetValueKind() = JsonValueKind.Number Then LicenseDays = Math.Max(1, days.GetValue(Of Integer)())
            If Not Required Then
                Hidden.Clear()
                ChatOnly = False
                StatusText = ""
                Return True
            End If
            Dim state = Await SendAsync("auth_state")
            If state("user") IsNot Nothing Then
                Try
                    ApplyVerifiedState(state, saved.Login)
                    Return True
                Catch ex As NasException When ex.Status = 401
                    ' Varasem seanss saab seadmekoha järgmisel sisselogimisel.
                End Try
                ' 1.13.89 (kasutaja 22.12.2026: "kui on uuendus olnud, tahab uuesti sisse logida"): NAS tunneb kasutaja seansi järgi ära,
                ' ainult arvuti tunnus puudub (vana versiooni seanss). Seotakse küsimata, ka parooliga kontol.
                Try
                    Await SendAsync("device_bind", New With {.device_id = DeviceId.Value, .device_name = Environment.MachineName}, post:=True)
                    ApplyVerifiedState(Await SendAsync("auth_state"), saved.Login)
                    Diagnostics.EventInfo("NAS-i kasutaja", "Varasem sisselogimine seoti selle arvutiga: " & UserName)
                    Return True
                Catch ex As NasException
                    Diagnostics.EventInfo("NAS-i kasutaja", "Seansi sidumine arvutiga ei õnnestunud: " & ex.Message)
                End Try
            End If
            ' Tavakasutaja: viimati kasutatud nimega ilma aknata (parooliga konto vajab akent). Litsents aegunud (üle 30 päeva
            ' kinnituseta) → sisselogimise aken: nimi ja e-post tuleb uuesti kinnitada (kasutaja soov 16.12.2026).
            Dim revoked = IsTrue(state("device_revoked"))
            If revoked Then ForgetActivation(saved)
            If Not revoked AndAlso saved.Login <> "" AndAlso Not saved.Admin AndAlso Not LicenseExpired(saved) Then
                Try
                    Await LoginAsync(saved.Login, "", saved.Person, auto:=True)
                    Return True
                Catch ex As NasException
                    Diagnostics.EventInfo("NAS-i kasutaja", "Salvestatud kasutajaga ei saanud sisse: " & ex.Message)
                End Try
            End If
            If quiet Then
                LoginNeeded = True
                Return False
            End If
            Return ShowLogin(owner, saved.Login, saved.Person)
        Catch ex As Exception When TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException
            failure = ex
        Catch ex As NasException
            If Not quiet Then UiMessage.Show(owner, ex.Message, "Lehemeister", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Return False
        End Try
        ' NAS ei vasta: kõigepealt varu-NAS (1.31.0), siis viimati teada olnud kasutaja ja õigused, kuni litsents (30 päeva viimasest kinnitusest) kehtib.
        Online = False
        Required = True
        Dim confirmed = Await AskBackupAsync()
        saved = LoadState()
        If Not HasOfflineLicense(saved) Then
            Diagnostics.EventInfo("NAS-i kasutaja", "Litsents aegunud, NAS ei vasta: " & failure.Message)
            If Not quiet Then UiMessage.Show(owner, "Lehemeistri litsents vajab kontrolli: programm ei ole " & LicenseDays.ToString() & " päeva jooksul ettevõtte NAS-iga ühendust saanud." &
                            Environment.NewLine & Environment.NewLine & "Ühenda arvuti ettevõtte võrku ja käivita programm uuesti, siis logi sisse oma e-posti ja nimega." &
                            Environment.NewLine & "(NAS: " & Address & ")", "Lehemeister", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Return False
        End If
        If saved.Required Then LicenseDaysLeft = Math.Max(0, LicenseDays - CInt(Math.Floor((DateTime.UtcNow - saved.Verified).TotalDays)))
        UserName = saved.Name
        IsAdmin = False
        Hidden = New HashSet(Of String)(saved.Hidden, StringComparer.Ordinal)
        Operators = If(saved.Operators, New List(Of String)()).ToList()
        ChatOnly = saved.ChatOnly
        StatusText = If(saved.Required, "NAS ei vasta: kasutan viimaseid õigusi (" & If(saved.Name = "", "kasutaja teadmata", saved.Name) & "), litsents kehtib veel " & LicenseDaysLeft.ToString() & " päeva.", "")
        If confirmed Then StatusText = "Põhi-NAS ei vasta: õigused ja litsentsi kontrollis varu-NAS (" & saved.Name & ")."
        Diagnostics.EventInfo("NAS-i kasutaja", "NAS ei vastanud: " & failure.Message & If(confirmed, " Kasutaja kinnitas varu-NAS.", ""))
        Return True
    End Function

    ''' <summary>
    ''' 1.31.0 (kasutaja 24.12.2026: "kui ühele ei vasta, vaatab kohe teist"): küsib varu-NAS-ilt sama seansiga, kas konto ja litsents
    ''' kehtivad, ja uuendab salvestatud õigusi. Varu-NAS on ainult lugemiseks; vestlused ja andmebaasi vahetus ootavad põhi-NAS-i.
    ''' Litsentsi aega pikendab varu-NAS ainult ettevõtte võrgust küsides. True = varu-NAS kinnitas kasutaja. Ei viska erindit.
    ''' </summary>
    Friend Async Function AskBackupAsync() As Task(Of Boolean)
        Dim saved = LoadState()
        If String.IsNullOrEmpty(saved.Backup) OrElse saved.Token = "" Then Return False
        Try
            Using backupClient = NewBackupClient(saved, TimeSpan.FromSeconds(8))
                If backupClient Is Nothing Then Return False
                backupClient.DefaultRequestHeaders.Add("Cookie", CookieName & "=" & saved.Token)
                Dim state = JsonNode.Parse(Await backupClient.GetStringAsync("api.php?a=auth_state"))
                If Not IsTrue(state("ok")) OrElse Not IsTrue(state("mirror")) Then Return False
                If state("user") Is Nothing Then
                    If IsTrue(state("device_revoked")) Then
                        ForgetActivation(saved)
                        Diagnostics.EventInfo("NAS-i kasutaja", "Varu-NAS: selle seadme seanss on lõpetatud.")
                    End If
                    Return False
                End If
                saved.Hidden = Strings(state("hidden")).ToList()
                saved.Operators = Strings(state("user")("operators")).ToList()
                Dim unixTime = state("license")("local_verified").GetValue(Of Long)()
                If unixTime > 0 Then
                    Dim verified = DateTimeOffset.FromUnixTimeSeconds(unixTime).UtcDateTime
                    If verified > saved.Verified Then
                        saved.Verified = verified
                        saved.VerifiedDevice = DeviceId.Value
                    End If
                End If
                File.WriteAllText(StateFile, JsonSerializer.Serialize(saved))
                Return True
            End Using
        Catch ex As Exception
            Diagnostics.EventInfo("NAS-i kasutaja", "Varu-NAS ei vastanud: " & ex.Message)
            Return False
        End Try
    End Function

    ''' <summary>Koduse serveri klient tõendatud sertifikaadiga; Nothing, kui aadressi ei ole või see ei ole turvaline. Seanssi ei lisata.</summary>
    Private Function NewBackupClient(saved As SavedState, wait As TimeSpan) As HttpClient
        Dim target As Uri = Nothing
        If String.IsNullOrEmpty(saved.Backup) OrElse Not Uri.TryCreate(saved.Backup, UriKind.Absolute, target) Then Return Nothing
        If target.Scheme <> Uri.UriSchemeHttps AndAlso Not PrivateHost(target.Host) Then Return Nothing
        Dim pin = If(saved.BackupCert, "")
        Dim handler As New HttpClientHandler With {.UseCookies = False, .AllowAutoRedirect = False,
            .ServerCertificateCustomValidationCallback = Function(request, certificate, chain, errors) errors = Net.Security.SslPolicyErrors.None OrElse
                (pin.Length = 64 AndAlso certificate IsNot Nothing AndAlso
                 String.Equals(certificate.GetCertHashString(System.Security.Cryptography.HashAlgorithmName.SHA256), pin, StringComparison.OrdinalIgnoreCase))}
        Dim created As New HttpClient(handler, disposeHandler:=True) With {.BaseAddress = target, .Timeout = wait}
        created.DefaultRequestHeaders.Add("X-Lehemeister", "1")
        Return created
    End Function

    ''' <summary>1.39.0: programmi uuendus kodusest serverist, kui töö NAS ei vasta (nt arvuti on väljaspool ettevõtet). Kutsuja vabastab.</summary>
    Friend Function BackupFileClient(wait As TimeSpan) As HttpClient
        Return NewBackupClient(LoadState(), wait)
    End Function

    ''' <summary>Kohtvõrgu, VPN-i või sama arvuti aadress: ainult seal tohib seanss liikuda ilma https-ita.</summary>
    Private Function PrivateHost(host As String) As Boolean
        Dim ip As IPAddress = Nothing
        If Not IPAddress.TryParse(host, ip) Then Return False
        If IPAddress.IsLoopback(ip) Then Return True
        Dim b = ip.GetAddressBytes()
        Return b.Length = 4 AndAlso (b(0) = 10 OrElse (b(0) = 192 AndAlso b(1) = 168) OrElse (b(0) = 172 AndAlso b(1) >= 16 AndAlso b(1) <= 31))
    End Function

    Private Function HasOfflineLicense(saved As SavedState) As Boolean
        Return saved.VerifiedDevice = DeviceId.Value AndAlso Not LicenseExpired(saved)
    End Function

    Private Function LicenseExpired(saved As SavedState) As Boolean
        Return (DateTime.UtcNow - saved.Verified).TotalDays >= LicenseDays
    End Function

    Private Sub ForgetActivation(saved As SavedState)
        For Each cookie As Cookie In cookies.GetCookies(New Uri(Address))
            cookie.Expired = True
        Next
        saved.Token = ""
        saved.Verified = DateTime.MinValue
        saved.VerifiedDevice = ""
        Try
            File.WriteAllText(StateFile, JsonSerializer.Serialize(saved))
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            Diagnostics.EventInfo("NAS-i kasutaja", ex.Message)
        End Try
    End Sub

    Public Function OfflineLicenseValid() As Boolean
        Return HasOfflineLicense(LoadState())
    End Function

    Public Function IsLocalVerificationDue() As Boolean
        Return (DateTime.UtcNow - LoadState().Verified).TotalDays >= LicenseNoticeDays
    End Function

    Private Sub ApplyVerifiedState(state As JsonNode, login As String, Optional person As String = Nothing)
        If state("user") Is Nothing Then Throw New NasException("Seanss on lõppenud. Logi uuesti sisse.", 401)
        Dim license = state("license")
        Dim verified = DateTime.MinValue
        If license IsNot Nothing Then
            LicenseDays = license("days").GetValue(Of Integer)()
            LicenseNoticeDays = license("notice_days").GetValue(Of Integer)()
            Dim unixTime = license("local_verified").GetValue(Of Long)()
            If unixTime > 0 AndAlso IsTrue(license("windows")) Then verified = DateTimeOffset.FromUnixTimeSeconds(unixTime).UtcDateTime
        ElseIf IsTrue(state("setup_allowed")) Then
            verified = DateTime.UtcNow  ' Vana NAS: setup_allowed näitab kohtvõrku.
        Else
            Dim previous = LoadState()
            If HasOfflineLicense(previous) Then verified = previous.Verified
        End If
        Dim age = (DateTime.UtcNow - verified).TotalDays
        If age >= LicenseDays Then Throw New NasException("Litsents vajab kinnitamist ettevõtte võrgus.", 401)
        ApplyUser(state)
        Online = True
        If state("backup") IsNot Nothing Then backupValue = state("backup").GetValue(Of String)()
        If state("backup_cert") IsNot Nothing Then backupCertValue = state("backup_cert").GetValue(Of String)()
        SaveState(login, person, verified)
        LicenseDaysLeft = Math.Max(0, CInt(Math.Floor(LicenseDays - Math.Max(0, age))))
        StatusText = If(age >= LicenseNoticeDays,
            "Kinnita litsents ettevõtte võrgus. Kehtib veel " & LicenseDaysLeft.ToString() & " päeva.", "")
    End Sub

    ''' <summary>person = nimi e-posti kõrval (tavakasutaja: e-post + nimi, parooli pole); administraator: e-post + parool.</summary>
    Public Async Function LoginAsync(login As String, password As String, Optional person As String = "", Optional pin As String = "", Optional auto As Boolean = False) As Task
        Dim reply = Await SendAsync("login", New With {.email = login, .password = password, .name = If(password = "", person, ""), .pin = pin, .auto = auto, .device_id = DeviceId.Value, .device_name = Environment.MachineName}, post:=True)
        Dim state = Await SendAsync("auth_state")
        ApplyVerifiedState(state, login, If(password = "", person, ""))
        Diagnostics.EventInfo("NAS-i kasutaja", "Sisse logitud: " & UserName & If(IsAdmin, " (administraator)", ""))
    End Function

    ''' <summary>
    ''' Sisselogimine ilma NAS-ita (kasutaja soov 19.12.2026, 1.13.27: NAS remondis, litsentsi kontroll ei tohi tööd peatada).
    ''' Ainult tavakasutaja (e-post + nimi) ja ainult siis, kui litsents (LicenseDays viimasest NAS-i kinnitusest) kehtib.
    ''' Kinnituse aega ei uuendata: NAS kinnitab kasutaja järgmisel ühendusel. Õigused = viimati teada olnud.
    ''' </summary>
    Public Function OfflineLogin(login As String, person As String) As Boolean
        Dim saved = LoadState()
        If Not HasOfflineLicense(saved) OrElse saved.Admin OrElse
            Not String.Equals(saved.Login, login, StringComparison.OrdinalIgnoreCase) OrElse
            Not String.Equals(saved.Person, person, StringComparison.OrdinalIgnoreCase) Then Return False
        Online = False
        Required = True
        UserName = If(person <> "", person, login)
        UserKey = ""
        IsAdmin = False
        Hidden = New HashSet(Of String)(saved.Hidden, StringComparer.Ordinal)
        Operators = If(saved.Operators, New List(Of String)()).ToList()
        ChatOnly = saved.ChatOnly
        LicenseDaysLeft = Math.Max(0, LicenseDays - CInt(Math.Floor((DateTime.UtcNow - saved.Verified).TotalDays)))
        SaveState(login, person)
        StatusText = "NAS ei vasta: sisse logitud ilma NAS-ita (" & UserName & "), litsents kehtib veel " & LicenseDaysLeft.ToString() & " päeva."
        Diagnostics.EventInfo("NAS-i kasutaja", "Sisse logitud ilma NAS-ita: " & UserName)
        Return True
    End Function

    Public Async Function LogoutAsync() As Task
        Try
            Await SendAsync("logout", post:=True)
        Catch ex As Exception When TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException OrElse TypeOf ex Is NasException
        End Try
        For Each cookie As Cookie In cookies.GetCookies(New Uri(Address))
            cookie.Expired = True
        Next
        UserName = "" : UserKey = "" : IsAdmin = False
        ForgetActivation(LoadState())
        SaveState("")
    End Function

    Public Function ShowLogin(owner As IWin32Window, Optional login As String = "", Optional person As String = "") As Boolean
        Using dialog As New NasLoginForm(login, person)
            Return dialog.ShowDialog(owner) = DialogResult.OK
        End Using
    End Function

    ' ---- Administraator ----

    Public Class UserRow
        Public Property Key As String
        Public Property Name As String
        Public Property Admin As Boolean
        Public Property Active As Boolean
        Public Property Hidden As HashSet(Of String)
        Public Property Operators As List(Of String)
    End Class

    Public Async Function UsersAsync() As Task(Of List(Of UserRow))
        Dim reply = Await SendAsync("users")
        Dim rows As New List(Of UserRow)
        For Each user In If(TryCast(reply("users"), JsonArray), New JsonArray())
            Dim key = user("email")?.GetValue(Of String)()
            If key Is Nothing Then Continue For
            Dim name = user("name")?.GetValue(Of String)()
            rows.Add(New UserRow With {.Key = key, .Name = If(String.IsNullOrWhiteSpace(name), key, name), .Admin = user("role")?.GetValue(Of String)() = "admin",
                .Active = user("active") Is Nothing OrElse IsTrue(user("active")), .Hidden = New HashSet(Of String)(Strings(user("hidden")), StringComparer.Ordinal),
                .Operators = Strings(user("operators")).ToList()})
        Next
        Return rows
    End Function

    Public Async Function HiddenForAllAsync() As Task(Of HashSet(Of String))
        Dim reply = Await SendAsync("settings")
        Return New HashSet(Of String)(Strings(reply("hidden")), StringComparer.Ordinal)
    End Function

    Public Async Function SaveHiddenForAllAsync(hidden As IEnumerable(Of String)) As Task
        Await SendAsync("settings_save", New With {.hidden = hidden.ToList(), .known = Features.Select(Function(f) f.Key).ToList()}, post:=True)
    End Function

    Public Async Function SaveUserOperatorsAsync(key As String, operators As IEnumerable(Of String)) As Task
        Await SendAsync("user_operators", New With {.email = key, .operators = operators.ToList()}, post:=True)
    End Function

    Public Async Function SaveUserHiddenAsync(key As String, hidden As IEnumerable(Of String)) As Task
        Await SendAsync("user_features", New With {.email = key, .hidden = hidden.ToList(), .known = Features.Select(Function(f) f.Key).ToList()}, post:=True)
    End Function

    ''' <summary>Oma õigused uuesti (pärast administraatori muudatust).</summary>
    Public Async Function RefreshAsync() As Task
        Dim state = Await SendAsync("auth_state")
        Dim saved = LoadState()
        If state("user") Is Nothing Then
            If IsTrue(state("device_revoked")) Then
                ForgetActivation(saved)
                Throw New NasException("Selle seadme seanss lõpetati. Logi uuesti sisse või palu administraatoril kontrollida seadmekohti.", 401)
            End If
            ForgetActivation(saved)
            Throw New NasException("Seanss on lõppenud. Logi uuesti sisse.", 401)
        End If
        ApplyVerifiedState(state, saved.Login)
    End Function
End Module

''' <summary>
''' Sisselogimine (kasutaja soov 15.12.2026): esmalt e-post, selle all nimi; nupud Sulge programm ja Logi sisse.
''' Üleval paremal väike „Admin“: administraatori sisselogimine e-posti ja parooliga (kontrollitakse, et konto on administraator).
''' </summary>
Friend Class NasLoginForm
    Inherits Form
    Private ReadOnly title As New Label With {.AutoSize = True, .MaximumSize = New Size(400, 0), .Font = New Font(SystemFonts.MessageBoxFont.FontFamily, 11.0F, FontStyle.Bold)}
    Private ReadOnly hint As New Label With {.AutoSize = True, .MaximumSize = New Size(440, 0), .Margin = New Padding(0, 4, 0, 10)}
    Private ReadOnly emailBox As New TextBox With {.Width = 300}
    Private ReadOnly secondLabel As New Label With {.AutoSize = True, .Anchor = AnchorStyles.Left}
    Private ReadOnly nameBox As New TextBox With {.Width = 300}
    Private ReadOnly passwordBox As New TextBox With {.Width = 300, .UseSystemPasswordChar = True, .Visible = False}
    ''' <summary>1.32.0: uues arvutis e-postile saadetud kood (NAS vastab 428).</summary>
    Private ReadOnly pinLabel As New Label With {.Text = "Kood", .AutoSize = True, .Anchor = AnchorStyles.Left, .Visible = False}
    Private ReadOnly pinBox As New TextBox With {.Width = 120, .MaxLength = 7, .Visible = False}
    Private ReadOnly message As New Label With {.AutoSize = True, .MaximumSize = New Size(440, 0), .ForeColor = Color.FromArgb(153, 35, 44)}
    Private ReadOnly registerLink As New LinkLabel With {.Text = "Pole kontot? Taotle", .AutoSize = True, .Margin = New Padding(0, 6, 0, 0)}
    Private ReadOnly okButton As New Button With {.Text = "Logi sisse", .AutoSize = True, .Tag = "primary"}
    Private ReadOnly closeButton As New Button With {.Text = "Sulge programm", .AutoSize = True}
    ''' <summary>1.32.0 (kasutaja 24.12.2026: "sisselogimist admin jne ei ole vaja mitut varianti"): üks aken kõigile. Küsitakse e-posti;
    ''' parool, nimi või kood tuleb nähtavale ainult siis, kui NAS seda selle konto jaoks küsib.</summary>
    Private ReadOnly savedLogin As String
    Private ReadOnly savedPerson As String

    Public Sub New(login As String, person As String)
        AppTheme.Initialize(Me)
        Text = "Lehemeister – logi sisse"
        FormBorderStyle = FormBorderStyle.FixedDialog
        MaximizeBox = False : MinimizeBox = False
        StartPosition = FormStartPosition.CenterParent
        AutoSize = True : AutoSizeMode = AutoSizeMode.GrowAndShrink
        Dim layout As New TableLayoutPanel With {.AutoSize = True, .ColumnCount = 2, .Padding = New Padding(18, 12, 18, 18), .Dock = DockStyle.Fill}
        Dim top As New TableLayoutPanel With {.AutoSize = True, .ColumnCount = 2, .Dock = DockStyle.Fill, .Margin = New Padding(0)}
        top.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        top.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        top.Controls.Add(title, 0, 0)
        layout.Controls.Add(top, 0, 0) : layout.SetColumnSpan(top, 2)
        layout.Controls.Add(hint, 0, 1) : layout.SetColumnSpan(hint, 2)
        layout.Controls.Add(New Label With {.Text = "E-post", .AutoSize = True, .Anchor = AnchorStyles.Left}, 0, 2)
        layout.Controls.Add(emailBox, 1, 2)
        layout.Controls.Add(secondLabel, 0, 3)
        Dim second As New FlowLayoutPanel With {.AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .Margin = Padding.Empty, .WrapContents = False}
        second.Controls.Add(nameBox) : second.Controls.Add(passwordBox)
        layout.Controls.Add(second, 1, 3)
        layout.Controls.Add(pinLabel, 0, 4) : layout.Controls.Add(pinBox, 1, 4)
        layout.Controls.Add(registerLink, 1, 5)
        layout.Controls.Add(message, 0, 6) : layout.SetColumnSpan(message, 2)
        Dim buttons As New FlowLayoutPanel With {.AutoSize = True, .FlowDirection = FlowDirection.RightToLeft, .Dock = DockStyle.Fill, .Margin = New Padding(0, 10, 0, 0)}
        buttons.Controls.Add(okButton) : buttons.Controls.Add(closeButton)
        layout.Controls.Add(buttons, 0, 7) : layout.SetColumnSpan(buttons, 2)
        Controls.Add(layout)
        AcceptButton = okButton
        CancelButton = closeButton
        savedLogin = login
        savedPerson = person
        emailBox.Text = login
        title.Text = "Logi sisse"
        hint.Text = "Sisesta oma e-post. Kui on vaja parooli või koodi, küsib programm seda järgmisena."
        AppTheme.Apply(Me)
        ShowSecond("")
        AddHandler emailBox.TextChanged, Sub()
                                             ShowSecond("")
                                             ShowPin(False)
                                         End Sub
        AddHandler okButton.Click, Async Sub() Await TryLoginAsync()
        AddHandler closeButton.Click, Sub() DialogResult = DialogResult.Cancel
        AddHandler registerLink.LinkClicked, Sub()
                                                  Using dialog As New NasRegisterForm()
                                                      If dialog.ShowDialog(Me) = DialogResult.OK Then
                                                          message.ForeColor = Color.FromArgb(30, 110, 50)
                                                          message.Text = dialog.Result
                                                      End If
                                                  End Using
                                              End Sub
        AddHandler Shown, Sub() emailBox.Focus()
    End Sub

    ''' <summary>Teine rida: "parool", "nimi" või "" (peidus).</summary>
    Private Sub ShowSecond(kind As String)
        secondLabel.Text = DxfSorter.UiText.Translate(If(kind = "parool", "Parool", "Nimi"))
        secondLabel.Visible = kind <> ""
        passwordBox.Visible = kind = "parool"
        nameBox.Visible = kind = "nimi"
        If kind = "" Then passwordBox.Text = "" : nameBox.Text = ""
    End Sub

    Private Sub ShowPin(visible As Boolean)
        pinLabel.Visible = visible
        pinBox.Visible = visible
        pinBox.Text = ""
    End Sub

    Private Async Function TryLoginAsync() As Task
        Dim email = emailBox.Text.Trim()
        message.ForeColor = Color.FromArgb(153, 35, 44)
        If email = "" Then message.Text = "Sisesta e-posti aadress." : emailBox.Focus() : Return
        Dim withPassword = passwordBox.Visible
        If withPassword AndAlso passwordBox.Text = "" Then message.Text = "Sisesta parool." : passwordBox.Focus() : Return
        If nameBox.Visible AndAlso nameBox.Text.Trim() = "" Then message.Text = "Sisesta oma nimi." : nameBox.Focus() : Return
        Dim person = If(nameBox.Visible, nameBox.Text.Trim(), If(String.Equals(email, savedLogin, StringComparison.OrdinalIgnoreCase), savedPerson, ""))
        okButton.Enabled = False
        message.Text = ""
        Try
            Await NasAccount.LoginAsync(email, If(withPassword, passwordBox.Text, ""), If(withPassword, "", person), pinBox.Text)
            DialogResult = DialogResult.OK
        Catch ex As NasAccount.NasException
            Dim asksPassword = Not withPassword AndAlso (ex.Message.StartsWith("Administraator: sisesta parool", StringComparison.Ordinal) OrElse
                ex.Message.StartsWith("Sellel kontol on parool", StringComparison.Ordinal) OrElse ex.Message.StartsWith("See on administraatori konto", StringComparison.Ordinal))
            If asksPassword Then
                ShowSecond("parool")
                message.Text = "Sellel kontol on parool: sisesta see."
                passwordBox.Focus()
                Return
            End If
            ' E-post on ainult konto kontakt (vanem konto) või salvestatud nimi ei klapi: siis on vaja ka nime.
            If Not withPassword AndAlso Not nameBox.Visible AndAlso email.Contains("@"c) AndAlso ex.Status = 401 Then
                ShowSecond("nimi")
                message.Text = "Sisesta ka oma nimi, nagu see on kontol. Kui kontot veel ei ole, taotle see."
                nameBox.Focus()
                Return
            End If
            If ex.Status = 428 Then ShowPin(True)
            message.Text = ex.Message
            If ex.Status = 428 Then pinBox.Focus()
        Catch ex As Exception When TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException
            ' NAS ei vasta (1.13.27): tavakasutaja jätkab ilma NAS-ita, kui litsents kehtib.
            If Not withPassword AndAlso NasAccount.OfflineLogin(email, person) Then
                DialogResult = DialogResult.OK
                Return
            End If
            message.Text = "NAS ei vasta (" & NasAccount.Address & "). Kontrolli võrku."
        Finally
            okButton.Enabled = True
        End Try
    End Function
End Class
''' <summary>Administraatori aken: mis tööülesandeid iga kasutaja näeb (veebis ja Windowsi programmis).</summary>
Friend Class NasUsersForm
    Inherits Form
    Private ReadOnly grid As New DataGridView With {.Dock = DockStyle.Fill, .AllowUserToAddRows = False, .AllowUserToDeleteRows = False, .RowHeadersVisible = False,
        .AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, .SelectionMode = DataGridViewSelectionMode.CellSelect}
    Private ReadOnly allBoxes As New Dictionary(Of String, CheckBox)
    Private ReadOnly message As New Label With {.AutoSize = True, .MaximumSize = New Size(900, 0)}
    Private ReadOnly saveButton As New Button With {.Text = "Salvesta", .AutoSize = True, .Tag = "primary"}
    Private ReadOnly closeButton As New Button With {.Text = "Sulge", .AutoSize = True}
    Private users As New List(Of NasAccount.UserRow)

    Public Sub New()
        AppTheme.Initialize(Me)
        Text = "Kasutajad ja nähtavad tööülesanded"
        Size = New Size(900, 560) : MinimumSize = New Size(700, 400)
        StartPosition = FormStartPosition.CenterParent
        Dim layout As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 5, .Padding = New Padding(18)}
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.Controls.Add(New Label With {.Text = "Linnuke = kasutaja näeb seda tööülesannet (Windowsi programmis ja NAS-i veebis). Muudatus kehtib kasutaja järgmisel avamisel. Operaatorid: konto all töötajad, nimed komaga (nt Mari, Jaan).",
            .AutoSize = True, .MaximumSize = New Size(860, 0), .Margin = New Padding(0, 0, 0, 8)}, 0, 0)
        Dim all As New FlowLayoutPanel With {.AutoSize = True, .Dock = DockStyle.Fill, .Margin = New Padding(0, 0, 0, 8)}
        all.Controls.Add(New Label With {.Text = "Kõigile nähtav:", .AutoSize = True, .Margin = New Padding(0, 6, 8, 0)})
        For Each feature In NasAccount.Features
            Dim box As New CheckBox With {.Text = feature.Name, .AutoSize = True, .Checked = True}
            allBoxes(feature.Key) = box
            all.Controls.Add(box)
            AddHandler box.CheckedChanged, Sub() UpdateColumns()
        Next
        layout.Controls.Add(all, 0, 1)
        grid.Columns.Add(New DataGridViewTextBoxColumn With {.Name = "Nimi", .HeaderText = "Kasutaja", .ReadOnly = True, .FillWeight = 160})
        grid.Columns.Add(New DataGridViewTextBoxColumn With {.Name = "Roll", .HeaderText = "Roll", .ReadOnly = True, .FillWeight = 90})
        For Each feature In NasAccount.Features
            grid.Columns.Add(New DataGridViewCheckBoxColumn With {.Name = feature.Key, .HeaderText = feature.Name, .FillWeight = 80})
        Next
        grid.Columns.Add(New DataGridViewTextBoxColumn With {.Name = "operaatorid", .HeaderText = "Operaatorid (komaga)", .FillWeight = 220})
        layout.Controls.Add(grid, 0, 2)
        layout.Controls.Add(message, 0, 3)
        Dim buttons As New FlowLayoutPanel With {.AutoSize = True, .FlowDirection = FlowDirection.RightToLeft, .Dock = DockStyle.Fill}
        buttons.Controls.Add(closeButton) : buttons.Controls.Add(saveButton)
        layout.Controls.Add(buttons, 0, 4)
        Controls.Add(layout)
        CancelButton = closeButton
        AppTheme.Apply(Me)
        AddHandler closeButton.Click, Sub() Close()
        AddHandler saveButton.Click, Async Sub() Await SaveAsync()
        AddHandler Shown, Async Sub() Await LoadAsync()
    End Sub

    Private Sub UpdateColumns()
        ' Kõigile peidetud tööülesannet ei saa kasutaja kaupa näidata.
        For Each feature In NasAccount.Features
            grid.Columns(feature.Key).ReadOnly = Not allBoxes(feature.Key).Checked
            grid.Columns(feature.Key).DefaultCellStyle.BackColor = If(allBoxes(feature.Key).Checked, grid.DefaultCellStyle.BackColor, Color.Gainsboro)
            grid.Columns(feature.Key).DefaultCellStyle.ForeColor = If(allBoxes(feature.Key).Checked, grid.DefaultCellStyle.ForeColor, AppTheme.Ink)
        Next
    End Sub

    Private Async Function LoadAsync() As Task
        saveButton.Enabled = False
        message.Text = "Laadin NAS-ist…"
        Try
            users = Await NasAccount.UsersAsync()
            Dim hiddenForAll = Await NasAccount.HiddenForAllAsync()
            For Each feature In NasAccount.Features
                allBoxes(feature.Key).Checked = Not hiddenForAll.Contains(feature.Key)
            Next
            grid.Rows.Clear()
            For Each user In users
                Dim values As New List(Of Object) From {user.Name, If(user.Admin, "Administraator", "Kasutaja") & If(user.Active, "", " (väljas)")}
                For Each feature In NasAccount.Features
                    values.Add(Not user.Hidden.Contains(feature.Key))
                Next
                values.Add(String.Join(", ", user.Operators))
                grid.Rows.Add(values.ToArray())
            Next
            UpdateColumns()
            message.Text = users.Count.ToString() & " kasutajat. Uusi kasutajaid lisatakse NAS-i veebis (Haldus → Kasutajad)."
            saveButton.Enabled = True
        Catch ex As Exception When TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException
            message.Text = "Kasutajaid ei saanud laadida: " & ex.Message
        End Try
    End Function

    Private Async Function SaveAsync() As Task
        grid.EndEdit()
        If NasAccount.Features.All(Function(f) Not allBoxes(f.Key).Checked) Then
            message.Text = "Vähemalt üks tööülesanne peab kasutajatele jääma."
            Return
        End If
        saveButton.Enabled = False
        Dim problems As New List(Of String)
        Try
            Await NasAccount.SaveHiddenForAllAsync(NasAccount.Features.Where(Function(f) Not allBoxes(f.Key).Checked).Select(Function(f) f.Key))
            For i = 0 To users.Count - 1
                Dim row = grid.Rows(i)
                Dim user = users(i)
                Dim hidden = NasAccount.Features.Where(Function(f) allBoxes(f.Key).Checked AndAlso Not CBool(row.Cells(f.Key).Value)).Select(Function(f) f.Key).ToList()
                Dim operators = Convert.ToString(row.Cells("operaatorid").Value).Split({","c, ";"c}, StringSplitOptions.RemoveEmptyEntries).
                    Select(Function(n) n.Trim()).Where(Function(n) n <> "").ToList()
                If Not operators.SequenceEqual(user.Operators) Then
                    Try
                        Await NasAccount.SaveUserOperatorsAsync(user.Key, operators)
                    Catch ex As NasAccount.NasException
                        problems.Add(user.Name & " (operaatorid): " & ex.Message)
                    End Try
                End If
                If hidden.Count = user.Hidden.Count AndAlso hidden.All(Function(h) user.Hidden.Contains(h)) Then Continue For
                Try
                    Await NasAccount.SaveUserHiddenAsync(user.Key, hidden)
                Catch ex As NasAccount.NasException
                    problems.Add(user.Name & ": " & ex.Message)
                End Try
            Next
            Await NasAccount.RefreshAsync()
            Await LoadAsync()
            message.Text = If(problems.Count = 0, "Salvestatud. Kasutajad näevad muudatust järgmisel avamisel.", String.Join(Environment.NewLine, problems))
        Catch ex As Exception When TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException
            message.Text = "Salvestamine ebaõnnestus: " & ex.Message
        Finally
            saveButton.Enabled = True
        End Try
    End Function
End Class
