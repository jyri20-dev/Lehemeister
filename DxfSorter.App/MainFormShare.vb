Imports System.Drawing
Imports System.Net.Http
Imports System.Runtime.InteropServices
Imports System.Threading.Tasks
Imports System.Windows.Forms

' 1.13.54 (kasutaja 21.12.2026): jagatud painutuste teavitus põhiaknas.
' 1.13.57 (kasutaja 21.12.2026: "saatsin sõnumi, mis ei ilmu kuskile; kuskil peaks märku andma"): päises alati nähtav nupp
' "✉ Postkast" (uute sõnumite korral "✉ n uut", oranž ja vilgub), uue sõnumi saabudes hüpikaken paremas allnurgas ja heli.
' NAS-ilt küsitakse iga 15 s järel ja kohe, kui aken saab fookuse (kasutaja: "tuleb kohale, aga väga aeglaselt"); kui NAS ei vasta või ei tunne postkasti (vana api.php), on nupul "✉ !" ja põhjus vihjes ja logis.
Partial Public Class MainForm
    Private ReadOnly mailButton As New Button With {.Text = "✉ Postkast", .AutoSize = True, .Tag = "workspace-tab", .Visible = False,
        .AccessibleName = "Lehemeistri postkast"}
    Private ReadOnly drawingsButton As New Button With {.Text = "Joonised", .AutoSize = True, .Tag = "workspace-tab", .Visible = False}
    Private ReadOnly mailRefreshButton As New Button With {.Text = "⟳ Uuenda", .AutoSize = True, .Tag = "workspace-tab", .Visible = False,
        .Margin = New Padding(0, 0, 10, 0), .AccessibleName = "Kontrolli postkasti kohe"}
    Private shareUnread As Integer
    Private shareLatest As String = ""
    Private shareProblem As String = ""
    Private sharePoll As Timer
    Private shareBlink As Timer
    Private shareBlinkOn As Boolean
    Private sharePopup As Form
    ' 1.13.59 (kasutaja 21.12.2026: "kui ma kinni panen, oleks ikka kuskil tööl ja teavitus tuleks paremasse nurka"): NAS-iga töötades
    ' jääb Lehemeister sulgemisel teavitusalasse (kella kõrval) tööle ja annab uutest painutustest teada. Päriselt sulgeb ikooni menüü
    ' "Sulge Lehemeister". Uuendus, keele vahetus ja kasutaja vahetus sulgevad nagu enne.
    Private trayIcon As NotifyIcon
    Private exitRequested As Boolean
    Private trayHintShown As Boolean
    Private shareChecked As Long
    Private shareChecking As Boolean

    Private Sub StartSharePolling()
        mailButton.Visible = NasAccount.Required
        drawingsButton.Visible = NasAccount.Required
        mailRefreshButton.Visible = NasAccount.Required
        If sharePoll IsNot Nothing Then
            Dim check = CheckSharesAsync()
            Return
        End If
        AddHandler mailButton.Click, Async Sub() Await ShowShareInboxAsync(False)
        AddHandler drawingsButton.Click, Async Sub() Await ShowShareInboxAsync(False, drawings:=True)
        AddHandler mailRefreshButton.Click, Async Sub()
                                                mailRefreshButton.Enabled = False
                                                Try
                                                    Await CheckSharesAsync()
                                                Finally
                                                    mailRefreshButton.Enabled = True
                                                End Try
                                            End Sub
        tips.SetTipText(mailRefreshButton, "Kontrolli postkasti kohe (sagedus: nime menüü → Postkasti kontroll)")
        ' Suurem ümbriku märk (kasutaja: "postkasti märk võiks suurem olla").
        mailButton.Font = New Font(mailButton.Font.FontFamily, mailButton.Font.Size * 1.35F, FontStyle.Bold)
        AddHandler Activated, Async Sub()
                                  If sharePoll IsNot Nothing AndAlso Environment.TickCount64 - shareChecked > 2000 Then Await CheckSharesAsync()
                              End Sub
        ' 1.13.58 (kasutaja: "võiks kohe hakata vilkuma, kui uus kiri tuleb"): iga 5 s järel (lühike päring, ainult lugemata arv).
        ' 1.13.61 (kasutaja: "saaks määrata, et kontrollib iga 5 min, või seadete all ise panna"): sagedus failist postkast.txt.
        sharePoll = New Timer With {.Interval = ShareCheckSeconds * 1000}
        AddHandler sharePoll.Tick, Async Sub() Await CheckSharesAsync()
        shareBlink = New Timer With {.Interval = 600}
        AddHandler shareBlink.Tick,
            Sub()
                shareBlinkOn = Not shareBlinkOn
                mailButton.BackColor = If(shareBlinkOn, Color.FromArgb(240, 150, 20), Color.FromArgb(255, 205, 110))
            End Sub
        sharePoll.Start()
        CreateTrayIcon()
        Dim first = CheckSharesAsync()
    End Sub

    ' ---- Postkasti kontrolli sagedus (nime menüü → Postkasti kontroll), fail %LOCALAPPDATA%\DxfSorter\postkast.txt sekundites ----
    Friend Shared ReadOnly ShareCheckChoices As (Seconds As Integer, Text As String)() = {
        (5, "iga 5 sekundi järel"), (30, "iga 30 sekundi järel"), (60, "iga minuti järel"), (300, "iga 5 minuti järel"), (900, "iga 15 minuti järel")}
    Private Shared ReadOnly ShareCheckFile As String = IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DxfSorter", "postkast.txt")

    Private Shared ReadOnly Property ShareCheckSeconds As Integer
        Get
            Try
                Dim value As Integer
                If IO.File.Exists(ShareCheckFile) AndAlso Integer.TryParse(IO.File.ReadAllText(ShareCheckFile).Trim(), value) AndAlso
                    ShareCheckChoices.Any(Function(c) c.Seconds = value) Then Return value
            Catch ex As Exception When TypeOf ex Is IO.IOException OrElse TypeOf ex Is UnauthorizedAccessException
            End Try
            Return 5
        End Get
    End Property

    Private Sub SetShareCheckSeconds(seconds As Integer)
        Try
            IO.Directory.CreateDirectory(IO.Path.GetDirectoryName(ShareCheckFile))
            IO.File.WriteAllText(ShareCheckFile, seconds.ToString(Globalization.CultureInfo.InvariantCulture))
        Catch ex As Exception When TypeOf ex Is IO.IOException OrElse TypeOf ex Is UnauthorizedAccessException
            Diagnostics.EventInfo("Postkast", "Sagedust ei saanud salvestada: " & ex.Message)
        End Try
        If sharePoll IsNot Nothing Then sharePoll.Interval = seconds * 1000
        Diagnostics.EventInfo("Postkast", "Kontrolli sagedus " & seconds.ToString() & " s")
    End Sub

    ''' <summary>Nime menüü alammenüü "Postkasti kontroll" (valitud sagedus linnukesega).</summary>
    Private Function ShareCheckMenu() As ToolStripMenuItem
        Dim current = ShareCheckSeconds
        Dim item As New ToolStripMenuItem("Postkasti kontroll")
        For Each choice In ShareCheckChoices
            Dim seconds = choice.Seconds
            Dim entry = New ToolStripMenuItem(choice.Text) With {.Checked = seconds = current}
            AddHandler entry.Click, Sub() SetShareCheckSeconds(seconds)
            item.DropDownItems.Add(entry)
        Next
        Return item
    End Function

    Private Sub CreateTrayIcon()
        If trayIcon IsNot Nothing Then Return
        Dim menu As New ContextMenuStrip()
        AddHandler menu.Items.Add("Ava Lehemeister").Click, Sub() RestoreFromTray()
        AddHandler menu.Items.Add("Postkast…").Click, Async Sub()
                                                         RestoreFromTray()
                                                         Await ShowShareInboxAsync(False)
                                                     End Sub
        menu.Items.Add(New ToolStripSeparator())
        AddHandler menu.Items.Add("Sulge Lehemeister").Click, Sub() ExitFromTray()
        UiTranslate.TranslateMenu(menu)
        trayIcon = New NotifyIcon With {.Icon = If(Icon, SystemIcons.Application), .Text = "Lehemeister", .ContextMenuStrip = menu, .Visible = True}
        AddHandler trayIcon.DoubleClick, Sub() RestoreFromTray()
        AddHandler trayIcon.BalloonTipClicked, Async Sub()
                                                   RestoreFromTray()
                                                   Await ShowShareInboxAsync(False)
                                               End Sub
        AddHandler FormClosed, Sub()
                                   trayIcon.Visible = False
                                   trayIcon.Dispose()
                               End Sub
    End Sub

    ''' <summary>Põhiakna sulgemisel (kasutaja): peida aken ja jää teavitusalasse tööle. True = sulgemine tühistati.</summary>
    Private Function KeepRunningInTray() As Boolean
        If trayIcon Is Nothing OrElse exitRequested OrElse PendingUpdate IsNot Nothing OrElse Not NasAccount.Required Then Return False
        Hide()
        sharePopup?.Close()
        If Not trayHintShown Then
            trayHintShown = True
            trayIcon.ShowBalloonTip(6000, DxfSorter.UiText.Translate("Lehemeister töötab taustal"),
                DxfSorter.UiText.Translate("Annan teada, kui keegi saadab painutuse. Avamiseks topeltklõps ikoonil, sulgemiseks paremklõps → Sulge Lehemeister."), ToolTipIcon.Info)
        End If
        Diagnostics.EventInfo("Postkast", "Aken peidetud, Lehemeister jääb teavitusalasse tööle.")
        Return True
    End Function

    Private Sub RestoreFromTray()
        If IsDisposed Then Return
        Show()
        If WindowState = FormWindowState.Minimized Then WindowState = FormWindowState.Normal
        Activate()
    End Sub

    Private Sub ExitFromTray()
        exitRequested = True
        If Not Visible Then Show()
        Close()
        ' Sulgemine võis katkeda (pooleli töö, salvestamata detail): järgmine sulgemine peidab jälle.
        If Not IsDisposed Then exitRequested = False
    End Sub

    Private Async Function CheckSharesAsync() As Task
        If Not NasAccount.Required OrElse IsDisposed OrElse shareChecking Then Return
        shareChecking = True
        shareChecked = Environment.TickCount64
        Dim state As (Count As Integer, Latest As String)
        Try
            state = Await NasShare.ShareUnreadAsync()
        Finally
            shareChecking = False
        End Try
        If IsDisposed Then Return
        If state.Count < 0 Then
            ' Viga logisse üks kord (mitte iga 30 s järel).
            If shareProblem <> state.Latest Then Diagnostics.EventInfo("Postkast", "NAS-i postkasti ei saanud lugeda: " & state.Latest)
            shareProblem = state.Latest
            ShowShareState()
            Return
        End If
        If shareProblem <> "" Then Diagnostics.EventInfo("Postkast", "NAS-i postkast vastab jälle.")
        shareProblem = ""
        Dim arrived = state.Count > shareUnread
        shareUnread = state.Count
        shareLatest = state.Latest
        ShowShareState()
        If arrived Then
            Diagnostics.EventInfo("Jagatud painutus saabus", shareUnread.ToString() & " lugemata · " & shareLatest)
            ShowSharePopup()
        End If
    End Function

    Private Sub ShowShareState()
        mailButton.Visible = NasAccount.Required
        drawingsButton.Visible = NasAccount.Required
        mailRefreshButton.Visible = NasAccount.Required
        If trayIcon IsNot Nothing Then trayIcon.Text = If(shareUnread > 0, "Lehemeister – " & shareUnread.ToString() & " uut sõnumit", "Lehemeister")
        If shareProblem <> "" Then
            mailButton.Text = "✉ !"
            tips.SetTipText(mailButton, "Postkast: NAS ei vastanud – " & shareProblem & Environment.NewLine & "Kui NAS-i pakett on vanem kui 1.13.54, paigalda uus pakett (Build-Nas).")
        ElseIf shareUnread > 0 Then
            mailButton.Text = "✉ " & shareUnread.ToString() & " uut"
            tips.SetTipText(mailButton, shareUnread.ToString() & If(shareUnread = 1, " uus sõnum", " uut sõnumit") &
                If(shareLatest = "", "", Environment.NewLine & shareLatest) & Environment.NewLine & "Klõpsa, et avada postkast")
        Else
            mailButton.Text = "✉ Postkast"
            tips.SetTipText(mailButton, "Jooniste küsimused ja jagatud painutused")
        End If
        If shareUnread > 0 AndAlso shareProblem = "" Then
            mailButton.ForeColor = Color.Black
            shareBlink?.Start()
        Else
            shareBlink?.Stop()
            mailButton.UseVisualStyleBackColor = True
            AppTheme.Highlight(mailButton, False)
        End If
        ApplyAccess()
    End Sub

    Private Function ShareBadge() As String
        Return If(shareUnread > 0, " · ✉ " & shareUnread.ToString(), "")
    End Function

    ''' <summary>Hüpikaken paremas allnurgas (ei võta fookust); kaob 20 s pärast või klõpsuga.</summary>
    <DllImport("user32.dll")>
    Private Shared Function MessageBeep(sound As UInteger) As Boolean
    End Function

    Private Sub ShowSharePopup()
        Try
            MessageBeep(&H40UI)
            sharePopup?.Close()
            Dim popup As New Form With {.FormBorderStyle = FormBorderStyle.FixedToolWindow, .ShowInTaskbar = False, .TopMost = True,
                .StartPosition = FormStartPosition.Manual, .Text = "Lehemeister", .AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink,
                .MinimizeBox = False, .MaximizeBox = False}
            AppTheme.Initialize(popup)
            Dim layout As New FlowLayoutPanel With {.FlowDirection = FlowDirection.TopDown, .AutoSize = True, .WrapContents = False, .Padding = New Padding(14, 10, 14, 10)}
            layout.Controls.Add(New Label With {.Text = "✉ Uus sõnum", .AutoSize = True, .Font = New Font(popup.Font, FontStyle.Bold)})
            layout.Controls.Add(New Label With {.Text = If(shareLatest = "", shareUnread.ToString() & " lugemata", shareLatest), .AutoSize = True, .MaximumSize = New Size(360, 0), .Margin = New Padding(3, 6, 3, 8)})
            Dim openButton As New Button With {.Text = "Ava postkast", .AutoSize = True, .Tag = "primary"}
            Dim laterButton As New Button With {.Text = "Hiljem", .AutoSize = True}
            Dim actions As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False}
            actions.Controls.Add(openButton) : actions.Controls.Add(laterButton)
            layout.Controls.Add(actions)
            popup.Controls.Add(layout)
            AppTheme.Apply(popup, showStatus:=False)
            AddHandler laterButton.Click, Sub() popup.Close()
            AddHandler openButton.Click, Async Sub()
                                             popup.Close()
                                             RestoreFromTray()
                                             Await ShowShareInboxAsync(False)
                                         End Sub
            Dim closer As New Timer With {.Interval = 20000}
            AddHandler closer.Tick, Sub()
                                        closer.Stop()
                                        If Not popup.IsDisposed Then popup.Close()
                                    End Sub
            AddHandler popup.FormClosed, Sub()
                                             closer.Dispose()
                                             If sharePopup Is popup Then sharePopup = Nothing
                                         End Sub
            sharePopup = popup
            ' Peidetud põhiaken (teavitusalas): teade ilma omanikuta, muidu jääks see samuti peitu.
            If Visible Then popup.Show(Me) Else popup.Show()
            Dim area = If(Visible, Screen.FromControl(Me), Screen.PrimaryScreen).WorkingArea
            popup.Location = New Point(area.Right - popup.Width - 16, area.Bottom - popup.Height - 16)
            closer.Start()
        Catch ex As Exception When TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is ObjectDisposedException
            Diagnostics.EventInfo("Postkast", "Teadet ei saanud näidata: " & ex.Message)
        End Try
    End Sub

    ''' <summary>Postkast (suggestions = False) või administraatori parandusettepanekud.</summary>
    Private Async Function ShowShareInboxAsync(suggestions As Boolean, Optional drawings As Boolean = False) As Task
        sharePopup?.Close()
        Dim chosen As NasShare.ShareMessage
        Using window As New ShareInboxForm(suggestions, drawings)
            window.ShowDialog(Me)
            chosen = window.OpenRequest
        End Using
        If chosen IsNot Nothing Then Await OpenSharedAsync(chosen)
        Await CheckSharesAsync()
    End Function

    Private Async Function OpenSharedAsync(message As NasShare.ShareMessage) As Task
        Dim full As NasShare.ShareMessage
        Dim files As List(Of String)
        Cursor = Cursors.WaitCursor
        Try
            full = Await NasShare.ShareGetAsync(message.Id)
            files = Await NasShare.ShareDownloadAsync(full)
        Catch ex As Exception When TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException OrElse TypeOf ex Is IO.IOException
            UiMessage.Show(Me, "Jagatud painutust ei saanud avada: " & ex.Message, "Jagatud painutus", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        Finally
            Cursor = Cursors.Default
        End Try
        If Not bendButton.Visible Then
            UiMessage.Show(Me, "Painutus ei ole sellele kasutajale lubatud.", "Jagatud painutus", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        ShowBendView()
        If bendView Is Nothing Then Return
        bendView.OpenShareMessage(full, files)
    End Function
End Class
