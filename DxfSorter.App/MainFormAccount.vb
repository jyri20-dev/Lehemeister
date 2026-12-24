Imports System.Threading.Tasks
Imports System.Windows.Forms

' NAS-i kasutaja põhiaknas (kasutaja soov 15.12.2026): programm on seotud NAS-i kasutajaga ja näitab ainult tööülesandeid,
' mida NAS-i administraator sellele kasutajale lubab. Administraator muudab seda ka siit (Kasutajad ja nähtavus…).
Partial Public Class MainForm
    Private ReadOnly accountButton As New Button With {.Text = "Kasutaja", .AutoSize = True, .Tag = "workspace-tab", .Visible = False,
        .AccessibleName = "NAS-i kasutaja"}
    Private accountMenu As ContextMenuStrip

    ''' <summary>Käivitamisel enne uuenduste kontrolli. False = NAS nõuab sisselogimist ja kasutaja sulges akna.</summary>
    Friend Async Function StartAccountAsync() As Task(Of Boolean)
        ' Taustal käivitunud programm võib juba sisse logida: oota see ära ja ära logi teist korda.
        If signInAttempt IsNot Nothing Then Await signInAttempt
        If Not accountStarted Then
            viewHost.Enabled = False
            Dim ok = Await NasAccount.StartAsync(Me)
            If Not ok Then
                Close()
                Return False
            End If
            Await CompleteSignInAsync()
        ElseIf requestsSkipped Then
            requestsSkipped = False
            AskPendingRequests()
        End If
        Return True
    End Function

    Private nasTimer As Timer

    ''' <summary>
    ''' NAS-i teenused (kasutaja soov 16.12.2026): Painutuse andmebaas NAS-iga (enne Painutuse avamist), arvuti teade halduse
    ''' ülevaatesse ja päevalogi; litsentsikontroll iga minuti järel, andmebaasi sünkroonimine iga tunni järel.
    ''' </summary>
    Private Async Function StartNasServicesAsync() As Task
        If Not NasAccount.Required Then Return
        Try
            Await NasDataSync.SyncAsync()
        Catch ex As Exception
            Diagnostics.EventInfo("Andmebaas NAS-iga", ex.Message)
        End Try
        NasDataSync.WatchLocalChanges()
        Await NasAccount.HelloAsync(start:=True)
        NasErrorLog.SendDailyLog()
        ' 1.13.54: jagatud painutuste märgutuli (iga minuti järel).
        StartSharePolling()
        If licenseTimer Is Nothing Then
            licenseTimer = New Timer With {.Interval = 60 * 1000}
            AddHandler licenseTimer.Tick, AddressOf CheckNasSession
            AddHandler Disposed, Sub() licenseTimer.Dispose()
            licenseTimer.Start()
        End If
        If nasTimer Is Nothing Then
            nasTimer = New Timer With {.Interval = 60 * 60 * 1000}
            AddHandler nasTimer.Tick,
                Async Sub()
                    Await NasDataSync.SyncAsync()
                    Await NasAccount.HelloAsync(start:=False)
                    Dim flushed = NasErrorLog.FlushAsync()
                    ApplyAccess()
                End Sub
            nasTimer.Start()
        End If
    End Function

    Private ReadOnly licenseNotice As New Label With {.Dock = DockStyle.Top, .AutoSize = True, .Visible = False,
        .Padding = New Padding(14, 6, 14, 6), .Tag = "card"}

    Private licenseTimer As Timer
    Private licenseRetry As DateTime
    Private licenseLocked As Boolean

    Private Async Sub CheckNasSession(sender As Object, e As EventArgs)
        If licenseTimer Is Nothing OrElse Not licenseTimer.Enabled Then Return
        licenseTimer.Stop()
        Dim unreachable = False
        Try
            If DateTime.UtcNow < licenseRetry Then
                If Not NasAccount.OfflineLicenseValid() Then LockWorkspace("Litsents aegus. Ühenda arvuti ettevõtte võrku ja kontrolli litsentsi uuesti.")
                Return
            End If
            Await NasAccount.RefreshAsync()
            If IsDisposed Then Return
            licenseLocked = False
            Dim flush = NasErrorLog.FlushAsync()
            viewHost.Enabled = True
            ApplyAccess()
        Catch ex As NasAccount.NasException When ex.Status = 401 OrElse ex.Status = 403 OrElse ex.Status = 409
            LockWorkspace(ex.Message)
        Catch ex As Exception When TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is Net.Http.HttpRequestException OrElse TypeOf ex Is TaskCanceledException
            unreachable = True
        End Try
        ' 1.31.0: põhi-NAS ei vasta → varu-NAS võib litsentsi kinnitada või lõpetatud seadme lukustada.
        Try
            If IsDisposed OrElse Not unreachable Then Return
            Dim confirmed = Await NasAccount.AskBackupAsync()
            If IsDisposed Then Return
            licenseRetry = DateTime.UtcNow.AddMinutes(If(NasAccount.IsLocalVerificationDue(), 1440, 5))
            If Not NasAccount.OfflineLicenseValid() Then
                LockWorkspace("Litsents vajab kinnitamist ettevõtte võrgus.")
            ElseIf NasAccount.IsLocalVerificationDue() Then
                PublishLicenseNotice("Kinnita litsents ettevõtte võrgus. Lehemeister proovib ühendust uuesti kord päevas.")
            End If
        Finally
            If Not IsDisposed Then licenseTimer.Start()
        End Try
    End Sub

    Private Sub LockWorkspace(message As String)
        If IsDisposed OrElse licenseLocked Then Return
        licenseLocked = True
        viewHost.Enabled = False
        ResetShareSession(dropDrafts:=False)
        PublishLicenseNotice(message)
        UiMessage.Show(Me, message & Environment.NewLine & "Uuesti proovimiseks ava oma konto menüü.", "Lehemeister", MessageBoxButtons.OK, MessageBoxIcon.Warning)
    End Sub

    Private Sub PublishLicenseNotice(message As String)
        licenseNotice.ForeColor = AppTheme.WarningText
        licenseNotice.Text = DxfSorter.UiText.Translate(message)
        licenseNotice.Visible = message <> ""
    End Sub

    ''' <summary>Administraatori teavitus: konto taotlused ootavad kinnitust (käivitamisel ja kasutaja vahetamisel).</summary>
    Private Sub AskPendingRequests()
        If Not NasAccount.IsAdmin OrElse Not NasAccount.Online OrElse NasAccount.Pending <= 0 Then Return
        Dim text = NasAccount.Pending.ToString() & If(NasAccount.Pending = 1, " kasutaja ootab", " kasutajat ootavad") & " Lehemeistri konto kinnitust. Avan taotlused?"
        If UiMessage.Show(Me, text, "Konto taotlused", MessageBoxButtons.YesNo, MessageBoxIcon.Information) = DialogResult.Yes Then ShowRequests()
    End Sub

    Private Sub ShowRequests()
        Using window As New NasRequestsForm()
            window.ShowDialog(Me)
        End Using
        ApplyAccess()
    End Sub

    Private operatorHooked As Boolean

    Private Sub OperatorSelected()
        If IsDisposed Then Return
        If InvokeRequired Then
            BeginInvoke(Sub() ApplyAccess())
        Else
            ApplyAccess()
        End If
    End Sub

    Private Sub ApplyAccess()
        If Not licenseLocked Then PublishLicenseNotice(If(NasAccount.Required AndAlso NasAccount.IsLocalVerificationDue(), NasAccount.StatusText, ""))
        Dim sort = NasAccount.Visible("sort"), laser = NasAccount.Visible("laser"), clean = NasAccount.Visible("clean"), bend = NasAccount.Visible("bend")
        Dim measure = NasAccount.Visible("measure")
        ' 1.19.0: ainult vestluste kasutajal ei ole ühtegi tööülesande nuppu (põhiaknas on vestlused).
        Dim chatOnly = ChatOnlyMode
        If chatOnly Then
            sort = False : laser = False : clean = False : measure = False : bend = False
        ElseIf Not (sort OrElse laser OrElse clean OrElse measure OrElse bend) Then
            sort = True
        End If
        If extractorTaskButton IsNot Nothing Then extractorTaskButton.Visible = sort
        cleanerButton.Visible = laser OrElse clean
        cleanerButton.Text = If(laser AndAlso Not clean, "Laserile", "Jooniste puhastaja")
        ' 1.13.97 (kasutaja 22.12.2026): Mõõdumeistril on kasutajate all oma linnuke.
        measureButton.Visible = measure
        ' 1.22.0: Joonestusel on kasutajate all oma linnuke (võti sketch).
        sketchButton.Visible = NasAccount.Visible("sketch") AndAlso Not chatOnly
        bendButton.Visible = bend
        ' 1.13.33 (kasutaja 21.12.2026): kalkulaatori nähtavus kasutaja kaupa nagu teistel ülesannetel (võti calc).
        Dim calc = NasAccount.Visible("calc") AndAlso Not chatOnly
        calculatorButton.Visible = calc
        ' 1.13.51: nupp on alati nähtav, sest selle menüüs on keel; ilma NAS-ita on nimi "Seaded".
        accountButton.Visible = True
        If NasAccount.Required Then
            If Not operatorHooked Then
                operatorHooked = True
                AddHandler NasAccount.OperatorChanged, AddressOf OperatorSelected
            End If
            accountButton.Text = "👤 " & If(NasAccount.UserName = "", "Logi sisse", NasAccount.UserName) &
                If(NasAccount.CurrentOperator <> "", " · " & NasAccount.CurrentOperator, "") & If(NasAccount.Online, "", " (NAS ei vasta)") &
                If(NasAccount.IsAdmin AndAlso NasAccount.Pending > 0, " · " & NasAccount.Pending.ToString() & " ootab", "") & ShareBadge()
            tips.SetTipText(accountButton, If(NasAccount.StatusText <> "", NasAccount.StatusText, "NAS-i kasutaja" & If(NasAccount.IsAdmin, " (administraator)", "")) & Environment.NewLine & "Keel / Language / Язык")
        Else
            accountButton.Text = "⚙ Seaded"
            tips.SetTipText(accountButton, "Keel / Language / Язык")
        End If
        If chatOnly Then
            ShowChatOnlyView()
            ApplyShareAccess()
            Return
        End If
        Dim leftChatOnly = LeaveChatOnlyView()
        ' Praegune vaade peidetud: esimene lubatud.
        Dim showingExtractor = extractorView IsNot Nothing AndAlso extractorView.Visible
        Dim showingCleaner = cleanerView IsNot Nothing AndAlso cleanerView.Visible
        Dim showingBend = bendView IsNot Nothing AndAlso bendView.Visible
        Dim showingMeasure = measureView IsNot Nothing AndAlso measureView.Visible
        If (showingMeasure AndAlso Not measure) OrElse (showingExtractor AndAlso Not sort) OrElse (showingCleaner AndAlso Not (laser OrElse clean)) OrElse (showingBend AndAlso Not bend) OrElse (calculatorShown AndAlso Not calc) OrElse leftChatOnly Then
            If sort Then
                ShowExtractorView()
            ElseIf bend Then
                ShowBendView()
            ElseIf laser OrElse clean Then
                ShowCleanerView()
            Else
                ShowMeasureView()
            End If
        End If
        If cleanerView IsNot Nothing Then
            cleanerView.ShowTabs(laser, clean)
            cleanerView.ShowDimensionButton(measure)
        End If
        ApplyShareAccess()
    End Sub

    Private Sub ShowAccountMenu()
        accountMenu?.Dispose()
        accountMenu = New ContextMenuStrip()
        ' 1.13.51: ilma NAS-ita on nupp "Seaded" ja menüüs ainult keel.
        If NasAccount.Required Then
            Dim who = accountMenu.Items.Add(If(NasAccount.UserName = "", "Pole sisse logitud", NasAccount.UserName & If(NasAccount.IsAdmin, " · administraator", "")))
            who.Enabled = False
            ' 1.13.93: konto all töötaja valik (nimi läheb sõnumile).
            If NasAccount.Operators.Count > 0 Then
                Dim current = NasAccount.CurrentOperator
                Dim operatorMenu As New ToolStripMenuItem("Kes töötab" & If(current = "", "…", ": " & current))
                For Each person In NasAccount.Operators
                    Dim name = person
                    Dim item As New ToolStripMenuItem(name) With {.Checked = String.Equals(name, current, StringComparison.CurrentCultureIgnoreCase)}
                    AddHandler item.Click, Sub() NasAccount.SetOperator(name)
                    operatorMenu.DropDownItems.Add(item)
                Next
                accountMenu.Items.Add(operatorMenu)
            End If
            If Not NasAccount.Online Then accountMenu.Items.Add("NAS ei vasta – kasutan viimaseid õigusi").Enabled = False
            accountMenu.Items.Add(New ToolStripSeparator())
            ' 1.13.54: jagatud painutused (Painutuse "Edasta…") ja administraatoril parandusettepanekud.
            Dim messaging = accountMenu.Items.Count
            If ChatAllowed Then
                AddHandler accountMenu.Items.Add("Vestlused" & If(shareUnread > 0, " · uusi: " & shareUnread.ToString(), "") & "…").Click, Sub() ShowShareWindow(False)
                accountMenu.Items.Add(ShareCheckMenu())
                accountMenu.Items.Add(AutostartMenuItem())
            End If
            If NasAccount.IsAdmin AndAlso NasAccount.Online Then
                AddHandler accountMenu.Items.Add("Parandusettepanekud…").Click, Sub() ShowShareWindow(True)
            End If
            If accountMenu.Items.Count > messaging Then accountMenu.Items.Add(New ToolStripSeparator())
            If NasAccount.IsAdmin AndAlso NasAccount.Online Then
                AddHandler accountMenu.Items.Add("Ootavad kinnitust" & If(NasAccount.Pending > 0, " (" & NasAccount.Pending.ToString() & ")", "") & "…").Click, Sub() ShowRequests()
                AddHandler accountMenu.Items.Add("Kasutajad ja nähtavad tööülesanded…").Click,
                    Sub()
                        Using window As New NasUsersForm()
                            window.ShowDialog(Me)
                        End Using
                        ApplyAccess()
                    End Sub
                AddHandler accountMenu.Items.Add("Kasutajate vead…").Click,
                    Sub()
                        Using window As New NasErrorsForm()
                            window.ShowDialog(Me)
                        End Using
                    End Sub
            End If
            If NasAccount.Required Then
                AddHandler accountMenu.Items.Add("Saada logi administraatorile…").Click,
                    Sub()
                        Dim note = UiMessage.AskText("Kirjelda lühidalt, mis juhtus (fail, toiming). Logi läheb NAS-i administraatorile (joonist ei saadeta).", "Saada logi", "")
                        NasErrorLog.SendLog("Logi", If(note.Trim() = "", "Kasutaja saatis logi", note.Trim()), Diagnostics.LogPath)
                        UiToast.Notify(Me, If(NasAccount.Online, "Logi saadeti administraatorile (Haldus → Vead).", "NAS ei vasta: logi saadetakse, kui ühendus taastub."),
                                       If(NasAccount.Online, ToastKind.Success, ToastKind.Warning))
                    End Sub
                Dim syncItem = accountMenu.Items.Add("Andmebaas NAS-iga: " & If(NasDataSync.LastStatus = "", "sünkroonimata", NasDataSync.LastStatus))
                AddHandler syncItem.Click, Async Sub()
                                               Await NasDataSync.SyncAsync()
                                               UiMessage.Show(Me, "Andmebaas NAS-iga: " & NasDataSync.LastStatus, "Lehemeister", MessageBoxButtons.OK, MessageBoxIcon.Information)
                                           End Sub
                If NasAccount.Online Then accountMenu.Items.Add("Litsents kinnitatud (kontroll iga " & NasAccount.LicenseDays.ToString() & " päeva järel)").Enabled = False Else accountMenu.Items.Add("Litsents kehtib veel " & NasAccount.LicenseDaysLeft.ToString() & " päeva").Enabled = False
                accountMenu.Items.Add(New ToolStripSeparator())
            End If
            AddHandler accountMenu.Items.Add("Kontrolli litsentsi").Click,
                Sub()
                    licenseRetry = DateTime.MinValue
                    CheckNasSession(Me, EventArgs.Empty)
                End Sub
            AddHandler accountMenu.Items.Add("Vaheta kasutajat…").Click, Async Sub() Await SwitchUserAsync()
            AddHandler accountMenu.Items.Add("Uuenda õigusi NAS-ist").Click,
                Async Sub()
                    Try
                        Await NasAccount.RefreshAsync()
                    Catch ex As Exception When TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is Net.Http.HttpRequestException OrElse TypeOf ex Is TaskCanceledException
                        UiMessage.Show(Me, "NAS ei vastanud: " & ex.Message, "Lehemeister", MessageBoxButtons.OK, MessageBoxIcon.Information)
                    End Try
                    ApplyAccess()
                End Sub
            accountMenu.Items.Add(New ToolStripSeparator())
        End If
        ' 1.13.51 (kasutaja 21.12.2026): keele valik on nime all seadetes (enne päises). Keele nimed on igaühe omas keeles.
        Dim languageItem As New ToolStripMenuItem("Keel / Language / Язык")
        For i = 0 To DxfSorter.UiText.Codes.Length - 1
            Dim code = DxfSorter.UiText.Codes(i)
            Dim choice As New ToolStripMenuItem(DxfSorter.UiText.Names(i)) With {.Checked = code = DxfSorter.UiText.Language}
            AddHandler choice.Click, Sub() ChangeLanguage(code)
            languageItem.DropDownItems.Add(choice)
        Next
        accountMenu.Items.Add(languageItem)
        UiTranslate.TranslateMenu(accountMenu)
        accountMenu.Show(accountButton, New System.Drawing.Point(0, accountButton.Height))
    End Sub

    ''' <summary>Keele vahetus (salvestatakse keel.txt-sse, kehtib pärast taaskäivitust).</summary>
    Private Sub ChangeLanguage(code As String)
        If code = DxfSorter.UiText.Language Then Return
        SaveLanguage(code)
        ' Teade on kolmes keeles korraga, seepärast otse MessageBox (UiMessage tõlgiks eestikeelse rea ja keel kordaks).
        If MessageBox.Show(Me, "Keel vahetub pärast programmi taaskäivitust. Taaskäivitan kohe?" & Environment.NewLine &
                           "The language changes after a restart. Restart now?" & Environment.NewLine &
                           "Язык сменится после перезапуска. Перезапустить сейчас?", "Keel / Language / Язык",
                           MessageBoxButtons.YesNo, MessageBoxIcon.Question) = DialogResult.Yes Then Application.Restart()
    End Sub

    Private Async Function SwitchUserAsync() As Task
        If busy Then Return
        ResetShareSession(dropDrafts:=True)
        Await NasAccount.LogoutAsync()
        If Not NasAccount.ShowLogin(Me) Then
            ' 1.13.59: sisselogimisest loobumine sulgeb programmi (mitte ei peida teavitusalasse).
            exitRequested = True
            Close()
            Return
        End If
        licenseLocked = False
        licenseRetry = DateTime.MinValue
        viewHost.Enabled = True
        ApplyAccess()
        Dim pending = NasErrorLog.FlushAsync()
        AskPendingRequests()
        Await StartNasServicesAsync()
    End Function
End Class
