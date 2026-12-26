Imports System.Collections.Generic
Imports System.Drawing
Imports System.IO
Imports System.Linq
Imports System.Net.Http
Imports System.Runtime.InteropServices
Imports System.Text.Json.Nodes
Imports System.Threading.Tasks
Imports System.Windows.Forms
Imports DxfSorter.Chat

' 1.13.54 (kasutaja 21.12.2026): jagatud painutuste teavitus põhiaknas.
' 1.13.57 (kasutaja 21.12.2026: "saatsin sõnumi, mis ei ilmu kuskile; kuskil peaks märku andma"): päises alati nähtav nupp
' "✉ Vestlused" (uute sõnumite korral "✉ n uut", oranž ja vilgub), uue sõnumi saabudes hüpikaken paremas allnurgas ja heli.
' 1.16.0: vestlusaken on eraldi (mittemodaalne) aken, mida avatakse üks kord; kogu sõnumside on õiguse "chat" all
' (NasAccount.Visible("chat")), administraatori parandusettepanekud jäävad ka ilma selleta.
' NAS-ilt küsitakse iga 15 s järel ja kohe, kui aken saab fookuse (kasutaja: "tuleb kohale, aga väga aeglaselt"); kui NAS ei vasta või ei tunne postkasti (vana api.php), on nupul "✉ !" ja põhjus vihjes ja logis.
Partial Public Class MainForm
    ' 1.18.0 (kasutaja 23.12.2026: "lisa sinna ka see chati ikoon"): nupul on sama jutumulli märk mis vestluste aknas
    ' (enne ümbriku märk ✉). Pilt joonistatakse nupu kirja värviga (UpdateChatGlyph).
    Private ReadOnly mailButton As New Button With {.Text = "Vestlused", .AutoSize = True, .Tag = "workspace-tab", .Visible = False,
        .AccessibleName = "Lehemeistri vestlused", .TextImageRelation = TextImageRelation.ImageBeforeText}
    Private chatGlyphInk As Color = Color.Empty

    Private Sub UpdateChatGlyph()
        Dim ink = mailButton.ForeColor
        If mailButton.Image IsNot Nothing AndAlso ink = chatGlyphInk Then Return
        chatGlyphInk = ink
        Dim side = Math.Max(16, CInt(Math.Round(mailButton.Font.Height * 0.95)))
        Dim previous = mailButton.Image
        mailButton.Image = ChatStyle.GlyphPicture(ChatGlyph.Chats, side, ink, Math.Max(4, side \ 4))
        previous?.Dispose()
    End Sub
    Private ReadOnly mailRefreshButton As New Button With {.Text = "⟳ Uuenda", .AutoSize = True, .Tag = "workspace-tab", .Visible = False,
        .Margin = New Padding(0, 0, 10, 0), .AccessibleName = "Kontrolli uusi sõnumeid kohe"}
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
    Private updateBalloon As Boolean
    Private shareChecked As Long
    Private shareChecking As Boolean
    ' Juba teada antud uued sõnumid (NAS-i tunnus kasvab ajas), et teade ei korduks.
    Private ReadOnly announcedShares As New HashSet(Of String)(StringComparer.Ordinal)
    Private newestAnnounced As String = ""
    Private newestAnnouncedTime As Integer
    Private shareWindow As ShareInboxForm
    Private shareWindowChat As Boolean
    Private trayMailItem As ToolStripItem
    Private openingShared As Boolean

    ''' <summary>Vestlused on lubatud: NAS-i kasutaja, kellel on õigus "chat".</summary>
    Private Shared ReadOnly Property ChatAllowed As Boolean
        Get
            Return NasAccount.Required AndAlso NasAccount.Visible("chat")
        End Get
    End Property

    Private Sub StartSharePolling()
        ApplyShareAccess()
        If sharePoll IsNot Nothing Then
            Dim check = CheckSharesAsync()
            Return
        End If
        AddHandler mailButton.Click, Sub() ShowShareWindow(False)
        ' Põhiakna sulgemisel sulgub ka vestlusaken (salvestab oma asukoha).
        AddHandler FormClosed, Sub()
                                   sharePopup?.Close()
                                   CloseShareWindow()
                               End Sub
        AddHandler mailRefreshButton.Click, Async Sub()
                                                mailRefreshButton.Enabled = False
                                                Try
                                                    If ChatAllowed Then Await CheckSharesAsync()
                                                    ' 1.27.2 (Jüri 24.12.2026: "kui ma siin Uuenda vajutan, võiks programmi ka uuendada"): sama nupp kontrollib ka
                                                    ' programmi uuendust. 1.39.0: uuem versioon pakutakse kohe paigaldada (küsib enne), ootab ära ka äsja NAS-i kausta pandud faili.
                                                    Await CheckForUpdatesAsync(True, fromButton:=True)
                                                Finally
                                                    mailRefreshButton.Enabled = True
                                                End Try
                                            End Sub
        tips.SetTipText(mailRefreshButton, "Kontrolli kohe, kas on programmi uuem versioon või uusi sõnumeid")
        ' Suurem nupp ja märk (kasutaja: "postkasti märk võiks suurem olla").
        mailButton.Font = New Font(mailButton.Font.FontFamily, mailButton.Font.Size * 1.35F, FontStyle.Bold)
        UpdateChatGlyph()
        AddHandler mailButton.ForeColorChanged, Sub() UpdateChatGlyph()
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
        ApplyShareAccess()
        Dim first = CheckSharesAsync()
    End Sub

    ''' <summary>
    ''' Õiguse "chat" järgi: päise nupud, teavitusala ikoon, hüpikaken, Painutuse "Edasta vestlusesse" ja avatud vestlusaken.
    ''' Kutsutakse ApplyAccess lõpus.
    ''' </summary>
    Private Sub ApplyShareAccess()
        Dim chat = ChatAllowed
        mailButton.Visible = chat
        mailRefreshButton.Visible = True
        ' Peidetud põhiakna ikoon jääb alles, muidu ei saaks programmi enam avada.
        If trayIcon IsNot Nothing Then trayIcon.Visible = chat OrElse Not Visible
        If trayMailItem IsNot Nothing Then trayMailItem.Available = chat
        bendView?.ApplyShareAccess()
        If Not chat Then
            sharePopup?.Close()
            shareBlink?.Stop()
            If shareWindow IsNot Nothing AndAlso shareWindowChat Then CloseShareWindow()
        End If
    End Sub

    ''' <summary>Kasutaja vahetus või litsentsi lukk: vestlusaken ja teade kinni, loendur ja pooleli tekstid maha.</summary>
    Private Sub ResetShareSession(dropDrafts As Boolean)
        sharePopup?.Close()
        CloseShareWindow()
        If Not dropDrafts Then Return
        ShareInboxForm.ClearDrafts()
        shareUnread = 0
        shareLatest = ""
        shareProblem = ""
        announcedShares.Clear()
        newestAnnounced = ""
        newestAnnouncedTime = 0
        shareBlink?.Stop()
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

    ''' <summary>Nime menüü alammenüü "Uute sõnumite kontroll" (valitud sagedus linnukesega).</summary>
    Private Function ShareCheckMenu() As ToolStripMenuItem
        Dim current = ShareCheckSeconds
        Dim item As New ToolStripMenuItem("Uute sõnumite kontroll")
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
        trayMailItem = menu.Items.Add("Vestlused…")
        AddHandler trayMailItem.Click, Sub()
                                           RestoreFromTray()
                                           ShowShareWindow(False)
                                       End Sub
        menu.Items.Add(New ToolStripSeparator())
        AddHandler menu.Items.Add("Sulge Lehemeister").Click, Sub() ExitFromTray()
        UiTranslate.TranslateMenu(menu)
        trayIcon = New NotifyIcon With {.Icon = If(Icon, SystemIcons.Application), .Text = "Lehemeister", .ContextMenuStrip = menu, .Visible = True}
        AddHandler trayIcon.DoubleClick, Sub() RestoreFromTray()
        AddHandler trayIcon.BalloonTipClicked, Sub()
                                                   RestoreFromTray()
                                                   ' Uuenduse teade avab programmi (riba on peaaknas), muud teated postkasti.
                                                   If Not updateBalloon Then ShowShareWindow(False)
                                               End Sub
        ' 1.18.0 (vealogi 23.12.2026: NullReferenceException NotifyIcon.UpdateIcon ← ApplyAccess ← CheckSharesAsync): pärast akna
        ' sulgemist lõppenud postkasti päring puutus juba vabastatud ikooni. Väli tühjendatakse, kõik kasutajad kontrollivad Nothing-ut.
        AddHandler FormClosed, Sub()
                                   Dim icon = trayIcon
                                   trayIcon = Nothing
                                   If icon Is Nothing Then Return
                                   icon.Visible = False
                                   icon.Dispose()
                               End Sub
    End Sub

    ''' <summary>Põhiakna sulgemisel (kasutaja): peida aken ja jää teavitusalasse tööle. True = sulgemine tühistati.</summary>
    Private Function KeepRunningInTray() As Boolean
        If trayIcon Is Nothing OrElse exitRequested OrElse PendingUpdate IsNot Nothing OrElse Not ChatAllowed Then Return False
        sharePopup?.Close()
        CloseShareWindow(keepEmbedded:=True)
        Hide()
        trayIcon.Visible = True
        If Not trayHintShown Then
            trayHintShown = True
            updateBalloon = False
            trayIcon.ShowBalloonTip(6000, DxfSorter.UiText.Translate("Lehemeister töötab taustal"),
                DxfSorter.UiText.Translate("Annan teada, kui keegi sulle kirjutab. Avamiseks topeltklõps ikoonil, sulgemiseks paremklõps → Sulge Lehemeister."), ToolTipIcon.Info)
        End If
        Diagnostics.EventInfo("Postkast", "Aken peidetud, Lehemeister jääb teavitusalasse tööle.")
        Return True
    End Function

    ''' <summary>Teavitusalas töötav programm: uuest versioonist teatatakse üks kord; paigaldamine jääb kasutaja teha.</summary>
    Private Sub AnnounceUpdateInTray(offered As String)
        If trayIcon Is Nothing OrElse Visible OrElse announcedUpdate = offered Then Return
        announcedUpdate = offered
        updateBalloon = True
        trayIcon.Visible = True
        trayIcon.ShowBalloonTip(8000, DxfSorter.UiText.Translate("Uus versioon on saadaval") & ": " & offered,
            DxfSorter.UiText.Translate("Ava Lehemeister ja vajuta ülaribal nuppu Uuenda kohe."), ToolTipIcon.Info)
    End Sub

    Private Sub RestoreFromTray()
        If IsDisposed Then Return
        Show()
        If WindowState = FormWindowState.Minimized Then WindowState = FormWindowState.Normal
        Activate()
        If trayIcon IsNot Nothing Then trayIcon.Visible = ChatAllowed
    End Sub

    ''' <summary>1.13.75: teine Lehemeistri käivitus palus akna ette tuua (SingleInstance).</summary>
    Friend Sub RestoreFromOtherLaunch()
        RestoreFromTray()
        ' Windows ei lase taustaprogrammil akent ette tõsta: hetkeks pealmiseks, siis tagasi.
        TopMost = True
        TopMost = False
        Activate()
    End Sub

    Private Sub ExitFromTray()
        exitRequested = True
        ' Taustal käivitunud ja veel sisse logimata programm suletakse akent näitamata (muidu küsiks see sisselogimist).
        If Not Visible AndAlso accountStarted Then Show()
        Close()
        ' Sulgemine võis katkeda (pooleli töö, salvestamata detail): järgmine sulgemine peidab jälle.
        If Not IsDisposed Then exitRequested = False
    End Sub

    Private Async Function CheckSharesAsync() As Task
        If Not ChatAllowed OrElse licenseLocked OrElse IsDisposed OrElse shareChecking Then Return
        shareChecking = True
        shareChecked = Environment.TickCount64
        Dim account = NasAccount.UserKey
        Dim state As (Count As Integer, Latest As String, Id As String, Time As Integer)
        Try
            state = Await NasShare.ShareUnreadAsync()
        Finally
            shareChecking = False
        End Try
        ' Vahepeal võis kasutaja vahetuda või aken kinni minna.
        If IsDisposed OrElse Not ChatAllowed OrElse account <> NasAccount.UserKey Then Return
        If state.Count < 0 Then
            ' Viga logisse üks kord (mitte iga 30 s järel).
            If shareProblem <> state.Latest Then Diagnostics.EventInfo("Postkast", "NAS-i postkasti ei saanud lugeda: " & state.Latest)
            shareProblem = state.Latest
            ShowShareState()
            Return
        End If
        If shareProblem <> "" Then Diagnostics.EventInfo("Postkast", "NAS-i postkast vastab jälle.")
        shareProblem = ""
        Dim previous = shareUnread
        shareUnread = state.Count
        shareLatest = state.Latest
        Dim arrived = IsNewShare(state.Id, state.Time, state.Count, previous)
        ShowShareState()
        ' Avatud ja nähtava vestluse uus sõnum on juba ees: teadet ega heli pole vaja.
        If arrived AndAlso shareWindow IsNot Nothing AndAlso Not shareWindow.IsDisposed Then
            If Await shareWindow.IsShowingAsync(state.Id) Then arrived = False
            If IsDisposed OrElse Not ChatAllowed OrElse account <> NasAccount.UserKey Then Return
        End If
        If arrived Then
            Diagnostics.EventInfo("Jagatud painutus saabus", shareUnread.ToString() & " lugemata · " & shareLatest)
            ShowSharePopup()
        End If
    End Function

    ''' <summary>
    ''' Kas NAS-i viimane lugemata (vaigistamata) sõnum on uus. Uus NAS annab serveri aja; vanemal loeb hilisem tunnus või lugemata
    ''' arvu kasv. Kui kõik lugemata sõnumid on vaigistatud vestlustes, on "latest" tühi ja teadet ei ole (ka enne akna avamist).
    ''' </summary>
    Private Function IsNewShare(id As String, time As Integer, count As Integer, previous As Integer) As Boolean
        If count <= 0 OrElse id = "" OrElse announcedShares.Contains(id) Then Return False
        If time > 0 Then
            announcedShares.Add(id)
            ' Serveri aja järgi vanem sõnum tuli uuema lugemise järel esile: see pole uus.
            If time < newestAnnouncedTime Then Return False
            newestAnnouncedTime = time
            Return True
        End If
        Dim newer = String.CompareOrdinal(id, newestAnnounced) > 0
        If Not newer AndAlso count <= previous Then Return False
        announcedShares.Add(id)
        If newer Then newestAnnounced = id
        Return True
    End Function

    Private Sub ShowShareState()
        If trayIcon IsNot Nothing Then trayIcon.Text = If(shareUnread > 0, "Lehemeister – " & shareUnread.ToString() & " uut sõnumit", "Lehemeister")
        If shareProblem <> "" Then
            mailButton.Text = "!"
            tips.SetTipText(mailButton, "Vestlused: NAS ei vastanud – " & shareProblem & Environment.NewLine & "Kui NAS-i pakett on vanem kui 1.13.54, paigalda uus pakett (Build-Nas).")
        ElseIf shareUnread > 0 Then
            mailButton.Text = shareUnread.ToString() & " uut"
            tips.SetTipText(mailButton, shareUnread.ToString() & If(shareUnread = 1, " uus sõnum", " uut sõnumit") &
                If(shareLatest = "", "", Environment.NewLine & shareLatest) & Environment.NewLine & "Klõpsa, et avada vestlused")
        Else
            mailButton.Text = "Vestlused"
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
        Return If(ChatAllowed AndAlso shareUnread > 0, " · uusi: " & shareUnread.ToString(), "")
    End Function

    <DllImport("user32.dll")>
    Private Shared Function MessageBeep(sound As UInteger) As Boolean
    End Function

    ''' <summary>Hüpikaken paremas allnurgas (ei võta fookust); kaob 20 s pärast või klõpsuga.</summary>
    Private Sub ShowSharePopup()
        Try
            If ChatSettings.SoundEnabled Then MessageBeep(&H40UI)
            sharePopup?.Close()
            Dim popup As New ShareNoticeForm With {.FormBorderStyle = FormBorderStyle.FixedToolWindow, .ShowInTaskbar = False,
                .StartPosition = FormStartPosition.Manual, .Text = "Lehemeister", .AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink,
                .MinimizeBox = False, .MaximizeBox = False}
            AppTheme.Initialize(popup)
            Dim layout As New FlowLayoutPanel With {.FlowDirection = FlowDirection.TopDown, .AutoSize = True, .WrapContents = False, .Padding = New Padding(14, 10, 14, 10)}
            layout.Controls.Add(New Label With {.Text = "Uus sõnum", .AutoSize = True, .Font = New Font(popup.Font, FontStyle.Bold)})
            ' Pealkiri ja saatja on kasutaja tekst: oma joonistusega, et seda ei tõlgitaks.
            layout.Controls.Add(New ShareNoticeText(If(shareLatest = "",
                shareUnread.ToString() & " " & DxfSorter.UiText.Translate("lugemata"), shareLatest)) With {.Margin = New Padding(3, 6, 3, 8)})
            Dim openButton As New Button With {.Text = "Ava vestlused", .AutoSize = True, .Tag = "primary"}
            Dim laterButton As New Button With {.Text = "Hiljem", .AutoSize = True}
            Dim actions As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False}
            actions.Controls.Add(openButton) : actions.Controls.Add(laterButton)
            layout.Controls.Add(actions)
            popup.Controls.Add(layout)
            AppTheme.Apply(popup, showStatus:=False)
            AddHandler laterButton.Click, Sub() popup.Close()
            AddHandler openButton.Click, Sub()
                                             popup.Close()
                                             RestoreFromTray()
                                             ShowShareWindow(False)
                                         End Sub
            Dim closer As New Timer With {.Interval = 20000}
            AddHandler closer.Tick, Sub()
                                        closer.Stop()
                                        If Not popup.IsDisposed Then popup.Close()
                                    End Sub
            ' 1.17.0: kui programmi aken on kinni või minimeeritud, jääb teade ekraanile, kuni kasutaja selle sulgeb.
            Dim unattended = Not Visible OrElse WindowState = FormWindowState.Minimized
            AddHandler popup.FormClosed, Sub()
                                             closer.Dispose()
                                             If sharePopup Is popup Then sharePopup = Nothing
                                         End Sub
            sharePopup = popup
            ' Ilma omanikuta: peidetud või minimeeritud põhiakna korral jääks teade muidu samuti peitu.
            popup.Show()
            Dim area = If(Visible AndAlso WindowState <> FormWindowState.Minimized, Screen.FromControl(Me), Screen.PrimaryScreen).WorkingArea
            popup.Location = New Point(area.Right - popup.Width - 16, area.Bottom - popup.Height - 16)
            If Not unattended Then closer.Start()
        Catch ex As Exception When TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is ObjectDisposedException
            Diagnostics.EventInfo("Postkast", "Teadet ei saanud näidata: " & ex.Message)
        End Try
    End Sub

    ''' <summary>Vestlusaken (suggestions = False) või administraatori parandusettepanekud. Aken ei ole modaalne ja avatakse üks kord.</summary>
    Private Sub ShowShareWindow(suggestions As Boolean)
        sharePopup?.Close()
        If IsDisposed OrElse licenseLocked OrElse Not NasAccount.Required Then Return
        ' 1.19.0: ainult vestluste režiimis on vestlused põhiaknas – eraldi akent ei avata.
        If chatOnlyView IsNot Nothing AndAlso Not chatOnlyView.IsDisposed Then
            chatOnlyView.ShowChatsView()
            chatOnlyView.Focus()
            Return
        End If
        Dim chat = ChatAllowed
        If Not chat AndAlso Not (suggestions AndAlso NasAccount.IsAdmin) Then Return
        If shareWindow IsNot Nothing AndAlso Not shareWindow.IsDisposed AndAlso shareWindowChat = chat Then
            If suggestions Then shareWindow.ShowSuggestionsView() Else shareWindow.ShowChatsView()
            If shareWindow.WindowState = FormWindowState.Minimized Then shareWindow.WindowState = FormWindowState.Normal
            shareWindow.Activate()
            Return
        End If
        CloseShareWindow()
        Dim window As New ShareInboxForm(suggestions, chatAllowed:=chat)
        shareWindow = window
        shareWindowChat = chat
        AddHandler window.OpenRequested, Async Sub(message)
                                             RestoreFromTray()
                                             Await OpenSharedAsync(message)
                                         End Sub
        AddHandler window.UnreadChanged, Async Sub() Await CheckSharesAsync()
        AddHandler window.FormClosed, Async Sub()
                                          If shareWindow Is window Then shareWindow = Nothing
                                          If Not IsDisposed Then Await CheckSharesAsync()
                                      End Sub
        window.Show()
        window.Activate()
    End Sub

    ''' <param name="keepEmbedded">True: põhiaknasse põimitud vestlus (ainult vestluste režiim) jääb alles – aken peidetakse
    ''' teavitusalasse ja tuleb sama vestlusega tagasi.</param>
    Private Sub CloseShareWindow(Optional keepEmbedded As Boolean = False)
        Dim window = shareWindow
        If keepEmbedded AndAlso window IsNot Nothing AndAlso window Is chatOnlyView Then
            If Not window.IsDisposed Then window.KeepDraft()
            Return
        End If
        shareWindow = Nothing
        If window IsNot Nothing AndAlso window Is chatOnlyView Then chatOnlyView = Nothing
        If window IsNot Nothing AndAlso Not window.IsDisposed Then window.Close()
    End Sub

    ' ---- 1.19.0 (kasutaja 23.12.2026: "programmi saab panna kuvama ka ainult vestluseid … haldus menüüs peaksin linnukese
    ' panema et kuvatakse ainult Vestlus akent"): ainult vestluste režiim. Haldus → Kasutajad → "Näita ainult vestlusi"
    ' (NAS: kasutaja väli chat_only; auth_state peidab talle kõik muud tööülesanded). Põhiaknas on siis tööülesannete nupurea ja
    ' vaadete asemel vestluste aken (sama ShareInboxForm, põimitud nagu Painutus); päis (nimi, uuendus, Help) jääb alles. ----

    Private chatOnlyView As ShareInboxForm
    Private chatOnlyActive As Boolean
    Private taskStrip As Control
    Private viewPaddingBeforeChat As Padding

    Private ReadOnly Property ChatOnlyMode As Boolean
        Get
            Return NasAccount.Required AndAlso NasAccount.ChatOnly AndAlso ChatAllowed AndAlso Not licenseLocked
        End Get
    End Property

    ''' <summary>Vestlused põhiakna sisse (korduv kutse ei tee midagi: ApplyAccess käib iga postkasti kontrolliga).</summary>
    Private Sub ShowChatOnlyView()
        If chatOnlyView IsNot Nothing AndAlso Not chatOnlyView.IsDisposed Then
            If Not chatOnlyView.Visible Then chatOnlyView.Visible = True
            Return
        End If
        ' Eraldi vestlusaken (kui oli lahti) kinni: sama vestlus on nüüd põhiaknas.
        CloseShareWindow()
        Dim window As New ShareInboxForm(False, chatAllowed:=True)
        window.UseEmbedded(Me)
        AddHandler window.OpenRequested, Async Sub(message)
                                             RestoreFromTray()
                                             Await OpenSharedAsync(message)
                                         End Sub
        AddHandler window.UnreadChanged, Async Sub() Await CheckSharesAsync()
        AddHandler window.FormClosed, Sub()
                                          If chatOnlyView Is window Then chatOnlyView = Nothing
                                          If shareWindow Is window Then shareWindow = Nothing
                                      End Sub
        chatOnlyView = window
        shareWindow = window
        shareWindowChat = True
        HideCalculatorView()
        extractorView.Visible = False
        If bendView IsNot Nothing Then bendView.Visible = False
        If cleanerView IsNot Nothing Then cleanerView.Visible = False
        If taskStrip IsNot Nothing Then taskStrip.Visible = False
        If Not chatOnlyActive Then viewPaddingBeforeChat = viewHost.Padding
        chatOnlyActive = True
        viewHost.Padding = Padding.Empty
        viewHost.Controls.Add(window)
        window.Show()
        window.BringToFront()
        If baseTitle = "" Then baseTitle = Text
        Text = baseTitle & " — Vestlused"
        NasErrorLog.CurrentTask = "Vestlused"
        Diagnostics.EventInfo("Programmi olek", "MainForm; vaade=ainult vestlused", "", "state_changed")
    End Sub

    ''' <summary>Režiim lõppes (linnuke võeti maha, kasutaja vahetus, litsentsi lukk): nupurida ja tavalised vaated tagasi.
    ''' True = režiim oli sees (kutsuja näitab esimese lubatud vaate).</summary>
    Private Function LeaveChatOnlyView() As Boolean
        ' Oma lipp, mitte nupurea Visible: peidetud põhiaknas (teavitusala, käivitus) on see alati False.
        If Not chatOnlyActive Then Return False
        chatOnlyActive = False
        Dim window = chatOnlyView
        chatOnlyView = Nothing
        If window IsNot Nothing Then
            If shareWindow Is window Then shareWindow = Nothing
            If Not window.IsDisposed Then window.Close()
        End If
        If taskStrip IsNot Nothing Then taskStrip.Visible = True
        viewHost.Padding = viewPaddingBeforeChat
        If baseTitle <> "" Then Text = baseTitle
        Return True
    End Function

    ''' <summary>
    ''' "Ava programmis" failid: saatja avatud joonised (seadistuse "files"), muidu DXF + PDF paar, muidu üks joonis
    ''' eelistusjärjekorras. Muud manused (pildid, tabelid jm) jäävad vestlusesse.
    ''' </summary>
    Friend Shared Function ProgramFiles(message As NasShare.ShareMessage) As List(Of NasShare.ShareFile)
        Dim drawings = message.Files.Where(Function(f) Not f.IsPreview AndAlso
            BendCheckForm.DrawingExtensions.Contains(Path.GetExtension(f.FileName), StringComparer.OrdinalIgnoreCase)).
            OrderBy(Function(f) f.Index).ToList()
        Dim named = TryCast(message.Job?("files"), JsonArray)
        If named IsNot Nothing Then
            Dim names = named.OfType(Of JsonValue)().Select(Function(v) v.ToString()).ToHashSet(StringComparer.OrdinalIgnoreCase)
            Dim chosen = drawings.Where(Function(f) names.Contains(f.FileName)).ToList()
            If IsOpenable(chosen) Then Return chosen
        End If
        Dim dxf = drawings.FirstOrDefault(Function(f) IsExtension(f, ".dxf"))
        Dim pdf = drawings.FirstOrDefault(Function(f) IsExtension(f, ".pdf"))
        If dxf IsNot Nothing AndAlso pdf IsNot Nothing Then Return New List(Of NasShare.ShareFile) From {dxf, pdf}
        For Each extension In {".step", ".stp", ".dxf", ".dwg", ".geo", ".igs", ".iges", ".svg", ".plt", ".hpgl", ".pdf", ".bpx"}
            Dim found = drawings.FirstOrDefault(Function(f) IsExtension(f, extension))
            If found IsNot Nothing Then Return New List(Of NasShare.ShareFile) From {found}
        Next
        Return New List(Of NasShare.ShareFile)
    End Function

    Private Shared Function IsExtension(file As NasShare.ShareFile, extension As String) As Boolean
        Return String.Equals(Path.GetExtension(file.FileName), extension, StringComparison.OrdinalIgnoreCase)
    End Function

    ''' <summary>Painutus avab ühe joonise, DXF + PDF paari või mitme PDF-i hulgast valitu.</summary>
    Private Shared Function IsOpenable(files As List(Of NasShare.ShareFile)) As Boolean
        Return files.Count = 1 OrElse
            (files.Count = 2 AndAlso files.Any(Function(f) IsExtension(f, ".dxf")) AndAlso files.Any(Function(f) IsExtension(f, ".pdf"))) OrElse
            (files.Count > 1 AndAlso files.All(Function(f) IsExtension(f, ".pdf")))
    End Function

    Private Async Function OpenSharedAsync(message As NasShare.ShareMessage) As Task
        If openingShared OrElse IsDisposed Then Return
        If Not NasAccount.Visible("bend") Then
            UiMessage.Show(Me, "Painutus ei ole sellele kasutajale lubatud.", "Jagatud painutus", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        If busy Then
            UiMessage.Show(Me, "Oota, kuni käimasolev töö lõpeb, ja proovi uuesti.", "Jagatud painutus", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Dim full As NasShare.ShareMessage
        Dim files As New List(Of String)
        openingShared = True
        Cursor = Cursors.WaitCursor
        Try
            full = Await NasShare.ShareGetAsync(message.Id)
            For Each item In ProgramFiles(full)
                files.Add(Await NasShare.ShareDownloadFileAsync(full, item))
            Next
        Catch ex As Exception When TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException OrElse TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            UiMessage.Show(Me, "Jagatud painutust ei saanud avada: " & ex.Message, "Jagatud painutus", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        Finally
            openingShared = False
            Cursor = Cursors.Default
        End Try
        If IsDisposed Then Return
        ShowBendView()
        If bendView Is Nothing Then Return
        bendView.OpenShareMessage(full, files)
        Await CheckSharesAsync()
    End Function

    ''' <summary>Hüpikaken, mis ei võta fookust (kasutaja trükib samal ajal edasi).</summary>
    Private NotInheritable Class ShareNoticeForm
        Inherits Form

        Protected Overrides ReadOnly Property ShowWithoutActivation As Boolean
            Get
                Return True
            End Get
        End Property

        Protected Overrides ReadOnly Property CreateParams As CreateParams
            Get
                Dim value = MyBase.CreateParams
                ' WS_EX_NOACTIVATE, WS_EX_TOPMOST, WS_EX_TOOLWINDOW
                value.ExStyle = value.ExStyle Or &H8000000 Or &H8 Or &H80
                Return value
            End Get
        End Property
    End Class

    ''' <summary>Kasutaja tekst teates (oma joonistusega, murtud kuni 360 px laiuses).</summary>
    Private NotInheritable Class ShareNoticeText
        Inherits Control

        Private Const Flags As TextFormatFlags = TextFormatFlags.WordBreak Or TextFormatFlags.NoPrefix

        Friend Sub New(value As String)
            SetStyle(ControlStyles.OptimizedDoubleBuffer Or ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint, True)
            Text = value
            AutoSize = True
        End Sub

        Public Overrides Function GetPreferredSize(proposedSize As Size) As Size
            Dim width = LogicalToDeviceUnits(360)
            Dim measured = TextRenderer.MeasureText(Text, Font, New Size(width, Integer.MaxValue), Flags)
            Return New Size(Math.Min(width, measured.Width + LogicalToDeviceUnits(2)), measured.Height)
        End Function

        Protected Overrides Sub OnPaint(e As PaintEventArgs)
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, ForeColor, Flags)
        End Sub
    End Class
End Class
