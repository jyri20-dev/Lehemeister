Imports System.Diagnostics
Imports System.IO
Imports System.IO.Compression
Imports System.Net.Http
Imports System.Security.Cryptography
Imports System.Text.Json
Imports System.Text.Json.Nodes
Imports System.Threading.Tasks
Imports System.Windows.Forms

''' <summary>
''' Kalkulaator (programm Calculaator, hoidla jyri20-dev/Calculaator) Lehemeistri päises eraldi nupuna (kasutaja 19.12.2026:
''' "liida need 2 kokku ... lehemeistris oleks üleval eraldi see Calculaator", "eraldi lisa calculaator"; kalkulaatorit hakkab kasutama müük).
''' Kalkulaator on eraldi WPF-programm (pesitus, lõikeaeg, pakkumised, litsents, oma kontrollid); selle koodi ei ole Lehemeistri sisse
''' kopeeritud, et kumbki ei läheks teise muudatustest katki. Lehemeister toob selle kaasa:
''' - administraator laadib kalkulaatori ZIP-i NAS-i (veebis Haldus → Kasutajad → Seaded → Kalkulaator NAS-is);
''' - nupp laadib paki NAS-ist (api.php?a=calc_get), pakib kausta %LOCALAPPDATA%\Lehemeister\Calculaator ja hoiab ajakohasena
'''   (võrdleb NAS-i SHA-256 paigaldatuga); olemasolevaid ConfigData faile (masinad, materjalid, seaded) uuendus üle ei kirjuta;
''' - kui kasutajal on kalkulaator mujal käsitsi paigaldatud, avatakse see ja NAS-ist ei laadita.
''' </summary>
Friend Module CalculatorLauncher
    Public Const ExecutableName As String = "Calculaator.exe"
    Private Const ProcessName As String = "Calculaator"
    Private Const MarkerName As String = ".nas-sha"
    Private Const KeepFolder As String = "ConfigData"

    Private ReadOnly Property RememberedFile As String
        Get
            Return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DxfSorter", "kalkulaator.txt")
        End Get
    End Property

    ''' <summary>Kaust, kuhu Lehemeister NAS-ist toodud kalkulaatori paigaldab.</summary>
    Public ReadOnly Property ManagedFolder As String
        Get
            Return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lehemeister", "Calculaator")
        End Get
    End Property

    ''' <summary>Käsitsi paigaldatud kalkulaatori võimalikud asukohad, eelistuse järjekorras; esimene on kasutaja enda valitud.</summary>
    Public Function Candidates(applicationFolder As String) As List(Of String)
        Dim found As New List(Of String)
        Try
            If File.Exists(RememberedFile) Then
                Dim saved = File.ReadAllText(RememberedFile).Trim()
                If saved <> "" Then found.Add(saved)
            End If
        Catch ex As IOException
        Catch ex As UnauthorizedAccessException
        End Try
        If Not String.IsNullOrEmpty(applicationFolder) Then
            found.Add(Path.Combine(applicationFolder, "Calculaator", ExecutableName))
            found.Add(Path.Combine(applicationFolder, ExecutableName))
        End If
        found.Add(Path.Combine("C:\Calculaator", ExecutableName))
        found.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Calculaator", ExecutableName))
        found.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "GitHub", "Fineststeel", "Calculaator", "valmis", "Calculaator", ExecutableName))
        Return found
    End Function

    ''' <summary>Toob eraldi aknas töötava kalkulaatori ette (kui selle aken on olemas).</summary>
    Public Sub Activate(process As Process)
        Try
            Microsoft.VisualBasic.Interaction.AppActivate(process.Id)
        Catch ex As ArgumentException
        Catch ex As InvalidOperationException
        End Try
    End Sub

    ''' <summary>
    ''' Käivitab kalkulaatori ja tagastab selle protsessi; kui kalkulaator juba töötab, tagastab töötava. Nothing: ei käivitatud
    ''' (kasutaja loobus või viga, millest on juba teatatud). <paramref name="status"/> saab nupu teksti pika töö ajal
    ''' ("Kalkulaator: laen…"); kutsutakse ainult kasutajaliidese lõimest.
    ''' </summary>
    Public Async Function StartAsync(owner As Form, status As Action(Of String)) As Task(Of Process)
        Try
            Dim running = Process.GetProcessesByName(ProcessName)
            If running.Length > 0 Then Return running(0)

            ' 1) Käsitsi paigaldatud kalkulaator: avatakse nagu on.
            Dim target = Candidates(AppContext.BaseDirectory).FirstOrDefault(Function(candidate) File.Exists(candidate))

            ' 2) Muidu NAS-ist toodud kalkulaator: paigalda või uuenda, kui NAS-is on teine pakk.
            If target Is Nothing Then
                Dim managed = Path.Combine(ManagedFolder, ExecutableName)
                status("Kalkulaator: kontrollin…")
                Dim offered = Await Task.Run(Function() NasPackage())
                Dim installed = InstalledSha()
                If offered.Sha IsNot Nothing AndAlso Not offered.Sha.Equals(installed, StringComparison.OrdinalIgnoreCase) Then
                    Dim megabytes = (offered.Size / 1048576.0).ToString("0", Globalization.CultureInfo.InvariantCulture)
                    If File.Exists(managed) OrElse UiMessage.Show(owner, "Kalkulaatorit ei ole selles arvutis. Laen selle NAS-ist (versioon " & offered.Version & ", " & megabytes & " MB)?",
                                                                   "Kalkulaator", MessageBoxButtons.OKCancel, MessageBoxIcon.Information) = DialogResult.OK Then
                        status("Kalkulaator: laen " & megabytes & " MB…")
                        Dim sha = offered.Sha
                        Try
                            Await Task.Run(Sub() DownloadAndInstall(sha, ManagedFolder))
                        Catch ex As Exception When File.Exists(managed) AndAlso (TypeOf ex Is IOException OrElse TypeOf ex Is HttpRequestException OrElse
                            TypeOf ex Is TaskCanceledException OrElse TypeOf ex Is InvalidDataException OrElse TypeOf ex Is UnauthorizedAccessException)
                            ' Uuendus ei õnnestunud, aga vana paigaldus on olemas: ava see ja ütle, miks uuendust ei tulnud.
                            UiMessage.Show(owner, "Kalkulaatori uuendust ei saanud NAS-ist laadida (" & ex.Message & "). Avan olemasoleva versiooni.", "Kalkulaator",
                                            MessageBoxButtons.OK, MessageBoxIcon.Warning)
                        End Try
                    End If
                End If
                If File.Exists(managed) Then target = managed
            End If

            ' 3) Kumbagi ei ole: küsi asukohta.
            If target Is Nothing Then target = Ask(owner)
            If target Is Nothing Then Return Nothing
            Return Process.Start(New ProcessStartInfo(target) With {.UseShellExecute = False, .WorkingDirectory = Path.GetDirectoryName(target)})
        Catch ex As Exception When TypeOf ex Is System.ComponentModel.Win32Exception OrElse TypeOf ex Is IOException OrElse
            TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is HttpRequestException OrElse
            TypeOf ex Is TaskCanceledException OrElse TypeOf ex Is InvalidDataException
            UiMessage.Show(owner, "Kalkulaatorit ei saanud avada: " & ex.Message, "Kalkulaator", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Return Nothing
        End Try
    End Function

    ''' <summary>NAS-i pakutav kalkulaatori pakk (ping, väli calculator); Sha = Nothing, kui NAS ei vasta või pakki ei ole.</summary>
    Private Function NasPackage() As (Version As String, Sha As String, Size As Long)
        Try
            Dim ping = NasAccount.SendAsync("ping").GetAwaiter().GetResult()
            Dim node = TryCast(ping("calculator"), JsonObject)
            If node Is Nothing Then Return (Nothing, Nothing, 0)
            Dim sha = node("sha")?.GetValue(Of String)()
            If sha Is Nothing OrElse sha.Length <> 64 OrElse Not sha.All(AddressOf Uri.IsHexDigit) Then Return (Nothing, Nothing, 0)
            Dim size = node("size")
            Return (If(node("version")?.GetValue(Of String)(), ""), sha.ToUpperInvariant(), If(size Is Nothing, 0L, size.GetValue(Of Long)()))
        Catch ex As Exception When TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException OrElse TypeOf ex Is NasAccount.NasException OrElse
            TypeOf ex Is IOException OrElse TypeOf ex Is JsonException OrElse TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is FormatException
            Return (Nothing, Nothing, 0)
        End Try
    End Function

    Private Function InstalledSha() As String
        Try
            Dim marker = Path.Combine(ManagedFolder, MarkerName)
            Return If(File.Exists(marker) AndAlso File.Exists(Path.Combine(ManagedFolder, ExecutableName)), File.ReadAllText(marker).Trim(), "")
        Catch ex As IOException
            Return ""
        Catch ex As UnauthorizedAccessException
            Return ""
        End Try
    End Function

    Private Sub DownloadAndInstall(expectedSha As String, folder As String)
        Dim parent = Path.GetDirectoryName(folder)
        Directory.CreateDirectory(parent)
        Dim archive = Path.Combine(parent, "Calculaator.allalaadimine.zip")
        Try
            Using response = NasAccount.FileClient().GetAsync("api.php?a=calc_get", HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult()
                If Not response.IsSuccessStatusCode Then Throw New IOException("NAS ei andnud kalkulaatori pakki (vastus " & CInt(response.StatusCode).ToString(Globalization.CultureInfo.InvariantCulture) & ").")
                Using input = response.Content.ReadAsStreamAsync().GetAwaiter().GetResult()
                    Using output As New FileStream(archive, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20)
                        input.CopyTo(output)
                    End Using
                End Using
            End Using
            Dim actual As String
            Using stream = File.OpenRead(archive)
                actual = Convert.ToHexString(SHA256.HashData(stream))
            End Using
            If Not actual.Equals(expectedSha, StringComparison.OrdinalIgnoreCase) Then Throw New InvalidDataException("NAS-ist laaditud kalkulaatori paki kontrollsumma ei klapi.")
            CalculatorPackage.Install(archive, folder)
            File.WriteAllText(Path.Combine(folder, MarkerName), expectedSha)
        Finally
            Try
                If File.Exists(archive) Then File.Delete(archive)
            Catch ex As IOException
            Catch ex As UnauthorizedAccessException
            End Try
        End Try
    End Sub

    Private Function Ask(owner As Form) As String
        If UiMessage.Show(owner, "Kalkulaatorit (Calculaator.exe) ei leitud sellest arvutist ega NAS-ist." & Environment.NewLine & Environment.NewLine &
                           "Kui see on paigaldatud, näita, kus Calculaator.exe asub. Asukoht jäetakse meelde." & Environment.NewLine &
                           "Administraator saab kalkulaatori NAS-i panna: veebis Haldus → Kasutajad → Seaded.", "Kalkulaator",
                           MessageBoxButtons.OKCancel, MessageBoxIcon.Information) <> DialogResult.OK Then Return Nothing
        Using dialog As New OpenFileDialog With {.Title = UiMessage.DialogTitle("Vali Calculaator.exe"), .Filter = UiMessage.DialogFilter("Calculaator.exe|Calculaator.exe|Programmid (*.exe)|*.exe"), .CheckFileExists = True}
            If dialog.ShowDialog(owner) <> DialogResult.OK Then Return Nothing
            Try
                Directory.CreateDirectory(Path.GetDirectoryName(RememberedFile))
                File.WriteAllText(RememberedFile, dialog.FileName)
            Catch ex As IOException
            Catch ex As UnauthorizedAccessException
            End Try
            Return dialog.FileName
        End Using
    End Function
End Module
