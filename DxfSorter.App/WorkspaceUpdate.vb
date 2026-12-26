Imports System.Diagnostics
Imports System.Drawing
Imports System.IO
Imports System.Text.Json
Imports System.Threading.Tasks
Imports System.Windows.Forms
Imports DxfSorter

Friend NotInheritable Class WorkspaceUpdate
    Public Const ApplySwitch As String = "--apply-shared-update"
    Public Const RestartSwitch As String = "--after-shared-update"
    Private Const Share As String = "\\192.168.0.6\MONITOR Client Setup\Programmid\Lehemeister"
    Private Const StagePrefix As String = "lehemeister-update-"
    Private Const HelperName As String = "updater.exe"
    Private Const PayloadName As String = "failid"

    Public ReadOnly Version As String
    Public ReadOnly Folder As DirectoryInfo

    Private Sub New(version As String, folder As DirectoryInfo)
        Me.Version = version
        Me.Folder = folder
    End Sub

    ' Installitud versioon (EXE-faili versioon, nagu serveri EXE-l).
    Public Shared ReadOnly Property InstalledVersion As Version
        Get
            Return GetType(WorkspaceUpdate).Assembly.GetName().Version
        End Get
    End Property

    ' 1.39.0 (kasutaja 25.12.2026: "kui klikkan uuenda, siis ei uuenda … hakkas kontrollima alles siis, kui tõstsin uued failid 192.168.0.6
    ' serverisse"): kõigepealt NAS (üles laaditud või NAS-i kausta pandud programm; kui see ei vasta, siis kodune server). Kui seal on
    ' uuem, siis muid kohti ei vaadata. Võrgukaustad (Haldus → Seaded ja vana server) on ainult varuks ega saa kontrolli kinni hoida.
    ' Release = Nothing, kui sul on juba uusim versioon. waiting: vt NasRelease.Find (käsitsi kontroll).
    Private Const FolderWaitSeconds As Integer = 6

    Public Shared Function Find(Optional waiting As Action(Of String) = Nothing) As (Release As SharedRelease, Source As String)
        Dim executable = Environment.ProcessPath
        Dim installation = AppContext.BaseDirectory
        If Not Path.GetFileName(executable).Equals(SharedRelease.ExecutableName, StringComparison.OrdinalIgnoreCase) OrElse
            Not String.IsNullOrEmpty(GetType(WorkspaceUpdate).Assembly.Location) OrElse installation.StartsWith("\\", StringComparison.Ordinal) Then
            Throw New InvalidOperationException("Uuendamiseks käivita Lehemeister oma arvutisse kopeeritud EXE-failist.")
        End If
        Dim nasAnswered = False
        Dim best = NasRelease.Find(InstalledVersion, nasAnswered, waiting)
        If best.Release IsNot Nothing Then Return best
        Dim lastError As Exception = Nothing
        For Each root In Roots()
            Try
                ' Kättesaamatu võrgukaust vastab Windowsis alles kümnete sekundite pärast: nii kaua ei oodata.
                Dim search = Task.Run(Function() SharedRelease.Discover(root, AddressOf ExecutableVersion, InstalledVersion))
                If Not search.Wait(FolderWaitSeconds * 1000) Then Throw New IOException("Uuenduste kaust ei vasta: " & root)
                Dim found = search.Result
                nasAnswered = True
                If found.Release IsNot Nothing AndAlso (best.Release Is Nothing OrElse found.Release.IsNewerThan(VersionNumber(best.Release.Version))) Then best = found
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is InvalidDataException OrElse TypeOf ex Is AggregateException
                lastError = If(TryCast(ex, AggregateException)?.GetBaseException(), ex)
            End Try
        Next
        If Not nasAnswered AndAlso lastError IsNot Nothing Then Throw New IOException(NasRelease.LastLook & ". " & lastError.Message, lastError)
        Return best
    End Function

    ''' <summary>Uuenduste kaustad: NAS-i teatatud kaust (kui on) ja vana server.</summary>
    Public Shared Function Roots() As List(Of String)
        Dim list As New List(Of String)
        Dim nas = NasAccount.UpdateFolder
        If Not String.IsNullOrWhiteSpace(nas) Then list.Add(nas.Trim())
        If Not list.Contains(Share, StringComparer.OrdinalIgnoreCase) Then list.Add(Share)
        Return list
    End Function

    Private Shared Function ExecutableVersion(exePath As String) As Version
        Dim info = FileVersionInfo.GetVersionInfo(exePath)
        If info.FileMajorPart < 1 Then Return Nothing
        Return New Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart, info.FilePrivatePart)
    End Function

    ' Laadib leitud versiooni failid ajutisse kausta ja kontrollib need (installatsiooni veel ei muudeta).
    Public Shared Function Prepare(found As (Release As SharedRelease, Source As String)) As WorkspaceUpdate
        Dim executable = Environment.ProcessPath
        Dim installation = AppContext.BaseDirectory
        Dim release = found.Release
        If release Is Nothing Then Return Nothing
        Dim folder = Directory.CreateTempSubdirectory(StagePrefix)
        Try
            Dim payload = Path.Combine(folder.FullName, PayloadName)
            If NasRelease.IsNasSource(found.Source) Then NasRelease.Download(release, found.Source)
            Dim changed = release.Stage(found.Source, installation, payload)
            Dim stagedExe = Path.Combine(payload, SharedRelease.ExecutableName)
            If Not File.Exists(stagedExe) Then Throw New InvalidDataException("Uuema versiooni EXE-fail puudub.")
            Dim versionInfo = FileVersionInfo.GetVersionInfo(stagedExe)
            Dim actual = New Version(versionInfo.FileMajorPart, versionInfo.FileMinorPart, versionInfo.FileBuildPart, versionInfo.FilePrivatePart)
            Dim expected = VersionNumber(release.Version)
            If actual <> expected Then Throw New InvalidDataException("EXE versioon " & actual.ToString() & " ei klapi avaldatud versiooniga " & expected.ToString() & ".")
            File.WriteAllText(Path.Combine(folder.FullName, SharedRelease.ManifestName),
                              JsonSerializer.Serialize(New SharedRelease With {.Version = release.Version, .Files = changed}))
            File.Copy(executable, Path.Combine(folder.FullName, HelperName))
            Return New WorkspaceUpdate(release.Version, folder)
        Catch
            TryDelete(folder.FullName)
            Throw
        End Try
    End Function

    Private Shared Function VersionNumber(text As String) As Version
        Dim value = System.Version.Parse(text)
        Return New Version(value.Major, value.Minor, Math.Max(0, value.Build), Math.Max(0, value.Revision))
    End Function

    Public Sub StartHelper()
        Dim start As New ProcessStartInfo(Path.Combine(Folder.FullName, HelperName)) With {.UseShellExecute = False}
        start.ArgumentList.Add(ApplySwitch)
        start.ArgumentList.Add(Environment.ProcessId.ToString(Globalization.CultureInfo.InvariantCulture))
        start.ArgumentList.Add(AppContext.BaseDirectory)
        Using worker = Process.Start(start)
            If worker Is Nothing Then Throw New IOException("Uuendajat ei saanud käivitada.")
        End Using
    End Sub

    Public Shared Sub ApplyAndRestart(args As String())
        Dim folder = AppContext.BaseDirectory
        If args.Length <> 3 OrElse Not IsUpdateFolder(folder) OrElse
            Not String.Equals(Path.GetFileName(Environment.ProcessPath), HelperName, StringComparison.OrdinalIgnoreCase) Then Return
        Dim installation = args(2)
        Dim executable = Path.Combine(installation, SharedRelease.ExecutableName)
        ' Näha, et uuendus käib (vana programm on suletud, uus avaneb kohe).
        Dim progress As UpdateProgressForm = Nothing
        Try
            Application.SetHighDpiMode(HighDpiMode.SystemAware)
            Application.EnableVisualStyles()
            progress = New UpdateProgressForm("Paigaldan Lehemeistri uuendust…" & Environment.NewLine & "Programm avaneb kohe uuesti.")
            progress.Show()
            Application.DoEvents()
        Catch ex As Exception When TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is System.ComponentModel.Win32Exception
            progress = Nothing
        End Try
        Try
            If Not WaitForExit(args(1), 30000) Then Throw New IOException("Sulge Lehemeistri teised aknad ja proovi uuesti.")
            Dim release = SharedRelease.Read(Path.Combine(folder, SharedRelease.ManifestName))
            progress?.SetMessage("Paigaldan Lehemeister " & release.Version & "…" & Environment.NewLine & "Programm avaneb kohe uuesti.")
            ' Kaks korraga käivitatud uuendajat ei tohi sama installatsiooni muuta.
            Dim lockPath = Path.Combine(installation, ".lehemeister-update.lock")
            Using installationLock As New FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose)
                Dim info = FileVersionInfo.GetVersionInfo(executable)
                Dim installed = New Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart, info.FilePrivatePart)
                If release.IsNewerThan(installed) Then SharedRelease.Apply(installation, Path.Combine(folder, PayloadName), release.Files)
            End Using
        Catch ex As Exception
            progress?.Close()
            progress = Nothing
            UiMessage.Show("Lehemeistri uuendamine ebaõnnestus." & Environment.NewLine & ex.Message,
                            "Lehemeister · Uuendused", MessageBoxButtons.OK, MessageBoxIcon.Error)
        End Try
        progress?.Close()
        Try
            Dim restart As New ProcessStartInfo(executable) With {.UseShellExecute = False, .WorkingDirectory = installation}
            restart.ArgumentList.Add(RestartSwitch)
            restart.ArgumentList.Add(Environment.ProcessId.ToString(Globalization.CultureInfo.InvariantCulture))
            restart.ArgumentList.Add(folder)
            Using worker = Process.Start(restart)
            End Using
        Catch ex As Exception
            UiMessage.Show("Lehemeistrit ei saanud uuesti käivitada." & Environment.NewLine & ex.Message,
                            "Lehemeister · Uuendused", MessageBoxButtons.OK, MessageBoxIcon.Error)
        End Try
    End Sub

    Public Shared Sub CleanAfterRestart(args As String())
        If args.Length <> 3 OrElse Not IsUpdateFolder(args(2)) Then Return
        If WaitForExit(args(1), 5000) Then TryDelete(args(2))
    End Sub

    Private Shared Function WaitForExit(rawPid As String, milliseconds As Integer) As Boolean
        Dim pid As Integer
        If Not Integer.TryParse(rawPid, pid) OrElse pid <= 0 OrElse pid = Environment.ProcessId Then Return False
        Try
            Using previous = Process.GetProcessById(pid)
                Return previous.WaitForExit(milliseconds)
            End Using
        Catch ex As ArgumentException
            Return True
        End Try
    End Function

    Private Shared Function IsUpdateFolder(folder As String) As Boolean
        Dim fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder))
        Return String.Equals(Path.GetDirectoryName(fullPath), Path.TrimEndingDirectorySeparator(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase) AndAlso
            Path.GetFileName(fullPath).StartsWith(StagePrefix, StringComparison.Ordinal)
    End Function

    Public Shared Sub TryDelete(folder As String)
        Try
            Directory.Delete(folder, True)
        Catch ex As IOException
        Catch ex As UnauthorizedAccessException
        End Try
    End Sub
End Class

''' <summary>Väike aken uuendamise ajaks (allalaadimine ja paigaldus), et oleks näha, et programm uueneb.</summary>
Friend NotInheritable Class UpdateProgressForm
    Inherits Form

    Private ReadOnly messageLabel As New Label With {.AutoSize = False, .Font = New Font("Segoe UI", 10)}
    Private ReadOnly bar As New ProgressBar With {.Style = ProgressBarStyle.Marquee, .MarqueeAnimationSpeed = 30}

    Public Sub New(caption As String)
        Text = "Lehemeister · Uuendamine"
        FormBorderStyle = FormBorderStyle.FixedDialog
        ControlBox = False
        MaximizeBox = False
        MinimizeBox = False
        ShowInTaskbar = True
        TopMost = True
        StartPosition = FormStartPosition.Manual
        AutoScaleMode = AutoScaleMode.None
        Controls.Add(messageLabel)
        Controls.Add(bar)
        messageLabel.Text = caption
        Arrange()
    End Sub

    Public Sub SetMessage(caption As String)
        messageLabel.Text = caption
        Arrange()
        Refresh()
    End Sub

    ' 1.44.1 (Jüri 26.12.2026: "kõik ei mahu ära, uuendamine jäi sinna lehe taha peitu"): aken oli alati 440 × 100 punkti ja 150 %
    ' ekraanil jäi pool teksti riba taha. Nüüd on suurus teksti ja ekraani suurenduse järgi, koht programmi akna (või hiire ekraani) keskel.
    Private Sub Arrange()
        Dim px = Function(value As Integer) CInt(value * Math.Max(96, DeviceDpi) / 96.0)
        Dim wide = px(480), edge = px(20)
        Dim text_ = TextRenderer.MeasureText(messageLabel.Text, messageLabel.Font, New Size(wide - px(8), Integer.MaxValue), TextFormatFlags.WordBreak)
        messageLabel.Bounds = New Rectangle(edge, px(16), wide, text_.Height + px(4))
        bar.Bounds = New Rectangle(edge, messageLabel.Bottom + px(12), wide, px(14))
        ClientSize = New Size(wide + 2 * edge, bar.Bottom + px(18))
        Dim place = If(Owner IsNot Nothing AndAlso Owner.WindowState <> FormWindowState.Minimized, Owner.Bounds, Screen.FromPoint(Cursor.Position).WorkingArea)
        Dim area = Screen.FromRectangle(place).WorkingArea
        Location = New Point(Math.Max(area.Left, Math.Min(area.Right - Width, place.Left + (place.Width - Width) \ 2)),
                             Math.Max(area.Top, Math.Min(area.Bottom - Height, place.Top + (place.Height - Height) \ 2)))
    End Sub

    ' Omanik ja lõplik suurendus on teada alles siin.
    Protected Overrides Sub OnLoad(e As EventArgs)
        MyBase.OnLoad(e)
        Arrange()
    End Sub

    ' Vana programmi sulgedes läheks ette mõni teine aken (nt veebileht): uuendamine peab jääma näha.
    Protected Overrides Sub OnShown(e As EventArgs)
        MyBase.OnShown(e)
        Activate()
    End Sub
End Class
