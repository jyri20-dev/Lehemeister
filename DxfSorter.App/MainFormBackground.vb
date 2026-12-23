Imports System.IO
Imports System.Threading.Tasks
Imports System.Windows.Forms
Imports Microsoft.Win32

' 1.17.0 (kasutaja 23.12.2026: "kui kasutaja kirjutab mulle ja mul programm kinni, siis tuleks kohe paremal teade"):
' Lehemeister käivitub koos Windowsiga vaikselt teavitusalale (võti --taustal) ja kontrollib postkasti nagu suletud aknaga.
' Valik on nime menüüs "Käivita koos Windowsiga (teated)"; vaikimisi sees kasutajal, kellel on vestlused.
Partial Public Class MainForm
    Friend Const BackgroundArgument As String = "--taustal"
    Private Const RunKeyPath As String = "Software\Microsoft\Windows\CurrentVersion\Run"
    Private Const RunValueName As String = "Lehemeister"
    Private Const BackgroundRetrySeconds As Integer = 30
    Private Shared ReadOnly AutostartFile As String = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DxfSorter", "autostart.txt")
    Private startHidden As Boolean
    ''' <summary>Sisse logitud ja NAS-i teenused käivitatud (aknas või taustal).</summary>
    Private accountStarted As Boolean
    ''' <summary>Pooleli sisselogimiskatse taustal (akna avamine ootab selle ära).</summary>
    Private signInAttempt As Task(Of Boolean)
    Private requestsSkipped As Boolean

    ''' <summary>Käivitus teavitusalale: akent ei näidata enne, kui kasutaja selle avab.</summary>
    Friend Sub PrepareBackgroundStart()
        startHidden = True
    End Sub

    Protected Overrides Sub SetVisibleCore(value As Boolean)
        If startHidden AndAlso value Then
            startHidden = False
            If Not IsHandleCreated Then CreateHandle()
            MyBase.SetVisibleCore(False)
            BeginInvoke(Async Sub() Await RunInBackgroundAsync())
            Return
        End If
        MyBase.SetVisibleCore(value)
    End Sub

    ''' <summary>
    ''' Taustal: logi küsimata sisse ja alusta postkasti kontrolli. NAS võib Windowsi käivitumisel alles mitte vastata,
    ''' siis proovitakse uuesti. Kui sisselogimine vajab akent, antakse sellest teade.
    ''' </summary>
    Private Async Function RunInBackgroundAsync() As Task
        CreateTrayIcon()
        trayIcon.Visible = True
        Do While Not accountStarted AndAlso Not IsDisposed AndAlso Not Visible
            signInAttempt = NasAccount.StartAsync(Me, quiet:=True)
            Dim ok = Await signInAttempt
            signInAttempt = Nothing
            ' Aken avati vahepeal: edasi teeb akna avamine.
            If IsDisposed OrElse Visible OrElse accountStarted Then Return
            If ok AndAlso NasAccount.Online Then
                If NasAccount.Required AndAlso ChatAllowed Then
                    Await CompleteSignInAsync()
                    If Not IsDisposed Then Await StartUpdateChecksAsync(True)
                Else
                    ' Sellel kasutajal vestlusi pole: taustal ei ole midagi teha.
                    exitRequested = True
                    Close()
                End If
                Return
            End If
            If NasAccount.LoginNeeded Then
                If trayIcon Is Nothing Then Return
                updateBalloon = True
                trayIcon.ShowBalloonTip(8000, DxfSorter.UiText.Translate("Logi Lehemeistrisse sisse"),
                    DxfSorter.UiText.Translate("Uute sõnumite teadete saamiseks ava Lehemeister ja logi sisse."), ToolTipIcon.Info)
                Return
            End If
            Await Task.Delay(TimeSpan.FromSeconds(BackgroundRetrySeconds))
        Loop
    End Function

    Private Async Function CompleteSignInAsync() As Task
        If accountStarted Then Return
        accountStarted = True
        AddHandler accountButton.Click, Sub() ShowAccountMenu()
        viewHost.Enabled = True
        ApplyAccess()
        Dim pending = NasErrorLog.FlushAsync()
        If Visible Then AskPendingRequests() Else requestsSkipped = True
        Await StartNasServicesAsync()
        If ChatAllowed Then ApplyAutostart()
    End Function

    ' ---- käivitamine koos Windowsiga ----

    Private Shared ReadOnly Property AutostartEnabled As Boolean
        Get
            Try
                Return Not File.Exists(AutostartFile) OrElse File.ReadAllText(AutostartFile).Trim() <> "0"
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                Return True
            End Try
        End Get
    End Property

    Private Sub SetAutostart(enabled As Boolean)
        Try
            Directory.CreateDirectory(Path.GetDirectoryName(AutostartFile))
            File.WriteAllText(AutostartFile, If(enabled, "1", "0"))
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            Diagnostics.EventInfo("Käivitus", "Valikut ei saanud salvestada: " & ex.Message)
        End Try
        ApplyAutostart()
    End Sub

    ''' <summary>Windowsi käivituskirje (ainult selle Windowsi kasutaja oma); Visual Studiost käivitades ei muudeta.</summary>
    Private Sub ApplyAutostart()
        If SmokeMode OrElse System.Diagnostics.Debugger.IsAttached Then Return
        Try
            Using key = Registry.CurrentUser.CreateSubKey(RunKeyPath)
                If key Is Nothing Then Return
                If AutostartEnabled Then
                    Dim command = """" & Application.ExecutablePath & """ " & BackgroundArgument
                    If TryCast(key.GetValue(RunValueName), String) <> command Then key.SetValue(RunValueName, command)
                Else
                    key.DeleteValue(RunValueName, throwOnMissingValue:=False)
                End If
            End Using
        Catch ex As Exception When TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is IOException OrElse TypeOf ex Is System.Security.SecurityException
            Diagnostics.EventInfo("Käivitus", "Windowsi käivituskirjet ei saanud muuta: " & ex.Message)
        End Try
    End Sub

    Private Function AutostartMenuItem() As ToolStripMenuItem
        Dim item As New ToolStripMenuItem("Käivita koos Windowsiga (teated)") With {.Checked = AutostartEnabled}
        AddHandler item.Click, Sub() SetAutostart(Not AutostartEnabled)
        Return item
    End Function
End Class
