Imports System.ComponentModel
Imports System.Diagnostics
Imports System.Drawing
Imports System.Windows.Forms

Friend NotInheritable Class WorkspaceHelpForm
    Inherits Form

    Friend Const FeedbackAddress As String = "jyri.vahter@hotmail.com"

    Public Sub New()
        AppTheme.Initialize(Me)
        Text = AppTheme.ProductName & " · Help"
        FormBorderStyle = FormBorderStyle.FixedDialog
        StartPosition = FormStartPosition.CenterParent
        ShowInTaskbar = False
        MaximizeBox = False
        MinimizeBox = False

        ' 1.43.0: tekst on keritav ja nupud jäävad alati nähtavale (väikesel ekraanil läks aken üle serva).
        Dim layout As New TableLayoutPanel With {.AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink,
            .ColumnCount = 1, .Padding = New Padding(20, 16, 20, 12)}
        Dim scroller As New Panel With {.Dock = DockStyle.Fill, .AutoScroll = True}
        scroller.Controls.Add(layout)
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        ' 1.19.0 (kasutaja 23.12.2026: "omanik olen mina, Jüri Vahter, programm on tehtud AI abil ning kuulub Jürile, aga kõigile
        ' soovin head kasutust; algus on esimene versioon 0.1 jaanuar ja alati uuenda, mis versioonini on jõutud ja kuupäev").
        layout.Controls.Add(AppTheme.Header(AppTheme.ProductName & " · Abi", "Programmi omanik ja autor on " & AppTheme.AuthorName & "."))
        AddSection(layout, "Programmist",
                   "Lehemeister kuulub Jüri Vahterile ja on tehtud tehisintellekti (AI) abil. Head kasutamist kõigile!" & Environment.NewLine &
                   "Esimene versioon " & AppTheme.FirstVersionText & ". Praegune versioon " & AppTheme.CurrentVersionText() & ".")
        AddSection(layout, "Eralda detailid", "Ava joonis, kontrolli detailide andmeid ja salvesta need eraldi DXF-failidena.")
        AddSection(layout, "Jooniste puhastaja", "Vali eemaldatavad objektid ja kihid. Vaata tulemust ning salvesta puhastatud koopia.")
        AddSection(layout, "Mõõdumeister", "Lisa joonisele puuduvad mõõdud: ava PDF, DXF või DWG, tõmba kast ümber vaate, kontrolli pakutud mõõdud ja prindi.")
        AddSection(layout, "Joonestus", "Joonista lahtilaotus pealtvaates või ava joonis: lisa paindejooned ja avad, vali igale nurgale leevendus (ruut, ümar auk või kinnine nurk) ja mine nupuga edasi Painutusse. Vaates 2D joonis on üleval lint: sakil Joonesta on kõik joonistamise, abijoonte, muutmise ja mõõtmise käsud. Vali käsk (näiteks Joon), klõpsa alguspunkt ja siis kas klõpsa järgmine punkt või trüki täpne mõõt ja vajuta Enter: 100 = kaugus hiire suunas, 100<45 = kaugus ja nurk, 50 30 = ΔX ja ΔY, =50 30 = X ja Y. Joon jätkub eelmise otsast, Esc lõpetab käsu. Hiir haarab joonte otstesse, keskpunktidesse ja lõikepunktidesse (lülitid all ribal). Vasakul on kitsas tööriistariba (algul abijooned ja abiringid): lindi nupul paremklõps lisab käsu sinna, ribal paremklõps võtab ära. Abijooned on oranžid lõpmatud sirged, mida faili ei salvestata. Käsu väljad ja valitud objekti mõõdud ilmuvad lõuendi paremasse ülanurka; Delete kustutab, Ctrl+Z võtab tagasi. 2D lõuend on must (sakil Vaade saab valgeks). Vaates 3D mudel saab modelleerida (kast, väljapressimine, liitmine, lahutamine, servade ümardus) ja saata keha Painutusse. Mõlemad vaated näitavad sama mudelit.")
        AddSection(layout, "Toru", "Joonestuse vaates 3D mudel on sakk Toru: vali ümar- või nelikanttoru, sisesta pikkus ja lisa kaldlõiked, sadul või avad. Kõik mõõdud on paremal paneelil. Toru salvestub STEP-ina; välispinna laotuse saab printida 1 : 1, keerata ümber toru ja märkida selle järgi lõikejoone.")
        AddSection(layout, "Painutus", "Ava joonis või sisesta mõõdud. Vali pink ja tööriistad, kontrolli painet ning salvesta pinnalaotus.")
        ' Kasutaja soov 15.12.2026: Abi all on näha, millal painutuse andmebaasi muudeti; nupp näitab, mis oli enne ja mis on nüüd.
        AddSection(layout, "Painutuse andmebaas", DxfSorter.Bending.DatabaseHistory.Summary())
        AddSection(layout, "Tagasiside ja muudatusettepanekud",
                   If(NasAccount.Required, "Nupp avab akna, kuhu saad soovituse kirjutada. See jõuab Lehemeistri vestluse kaudu programmi haldajale.",
                      FeedbackAddress & Environment.NewLine & "Nupp avab mustandi sinu meiliprogrammis."))

        Dim actions As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False, .FlowDirection = FlowDirection.RightToLeft, .Dock = DockStyle.Bottom, .Padding = New Padding(16, 6, 16, 10)}
        Dim updateButton As New Button With {.Text = "Kontrolli uuendusi", .AutoSize = True, .DialogResult = DialogResult.Retry}
        Dim historyButton As New Button With {.Text = "Andmebaasi muudatused…", .AutoSize = True}
        Dim feedbackButton As New Button With {.Text = "Saada soovitus…", .AutoSize = True, .Tag = "primary"}
        Dim closeButton As New Button With {.Text = "Sulge", .AutoSize = True, .DialogResult = DialogResult.Cancel}
        AddHandler feedbackButton.Click, Sub() OpenFeedbackDraft()
        AddHandler historyButton.Click, Sub() ShowDatabaseHistory()
        actions.Controls.AddRange({closeButton, feedbackButton, historyButton, updateButton})
        Controls.Add(scroller)
        Controls.Add(actions)
        AddHandler Load, Sub()
                             Dim area = Screen.FromControl(Me).WorkingArea
                             Dim wanted = layout.PreferredSize, buttons = actions.PreferredSize
                             Dim room = CInt(area.Height * 0.9) - buttons.Height - (Height - ClientSize.Height)
                             ClientSize = New Size(Math.Min(CInt(area.Width * 0.95), Math.Max(wanted.Width + If(wanted.Height > room, SystemInformation.VerticalScrollBarWidth, 0), buttons.Width)), Math.Min(wanted.Height, room) + buttons.Height)
                             CenterToParent()
                             ' Aken jääb tervenisti ekraanile ka siis, kui põhiaken on serva lähedal.
                             Location = New Point(Math.Max(area.Left, Math.Min(Left, area.Right - Width)), Math.Max(area.Top, Math.Min(Top, area.Bottom - Height)))
                         End Sub
        CancelButton = closeButton
        AppTheme.Apply(Me, showStatus:=False)
    End Sub

    Private Shared Sub AddSection(layout As TableLayoutPanel, title As String, description As String)
        layout.Controls.Add(New Label With {.Text = title, .AutoSize = True, .Font = New Font("Segoe UI", 11, FontStyle.Bold),
            .Margin = New Padding(3, 5, 3, 1)})
        layout.Controls.Add(New Label With {.Text = description, .AutoSize = True, .MaximumSize = New Size(layout.LogicalToDeviceUnits(560), 0),
            .Margin = New Padding(3, 0, 3, 9), .Tag = "muted"})
    End Sub

    Private Sub ShowDatabaseHistory()
        Using dialog As New DatabaseHistoryForm()
            dialog.ShowDialog(Me)
        End Using
    End Sub

    ' 1.18.0 (kasutaja 23.12.2026: meiliprogrammi avamine ei vii infot kohale): NAS-iga läheb soovitus Lehemeistri vestluse kaudu
    ' administraatorile (parandusettepanekuna). Ilma NAS-ita jääb kiri meiliprogrammis.
    Private Sub SendFeedbackInChat()
        Using dialog As New Form With {.Text = "Saada soovitus", .Width = 600, .Height = 380, .StartPosition = FormStartPosition.CenterParent,
            .ShowIcon = False, .ShowInTaskbar = False, .MinimizeBox = False, .MaximizeBox = False}
            Dim layout As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 3, .Padding = New Padding(14)}
            layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
            layout.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
            layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
            layout.Controls.Add(New Label With {.Text = "Kirjuta, mida võiks programmis muuta või parandada. Soovitus jõuab Lehemeistri vestluse kaudu programmi haldajale.",
                                                .AutoSize = True, .MaximumSize = New Size(560, 0), .Margin = New Padding(0, 0, 0, 8)}, 0, 0)
            Dim box As New TextBox With {.Multiline = True, .AcceptsReturn = True, .ScrollBars = ScrollBars.Vertical, .Dock = DockStyle.Fill, .MaxLength = 6000,
                                         .AccessibleName = "Soovitus"}
            layout.Controls.Add(box, 0, 1)
            Dim buttons As New FlowLayoutPanel With {.AutoSize = True, .FlowDirection = FlowDirection.RightToLeft, .Dock = DockStyle.Fill, .Margin = New Padding(0, 8, 0, 0)}
            Dim cancel As New Button With {.Text = "Loobu", .AutoSize = True, .DialogResult = DialogResult.Cancel}
            Dim send As New Button With {.Text = "Saada", .AutoSize = True, .Tag = "primary"}
            AddHandler send.Click, Async Sub()
                                       Dim text = box.Text.Trim()
                                       If text = "" Then
                                           box.Focus()
                                           Return
                                       End If
                                       send.Enabled = False
                                       Try
                                           Dim receiver = Await NasShare.SendToAdminAsync("Soovitus programmile", text, Nothing)
                                           If dialog.IsDisposed Then Return
                                           UiMessage.Show(dialog, "Saadetud: " & receiver & " näeb seda Lehemeistri vestlustes.", dialog.Text, MessageBoxButtons.OK, MessageBoxIcon.Information)
                                           dialog.DialogResult = DialogResult.OK
                                       Catch ex As Exception When TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is Net.Http.HttpRequestException OrElse
                                           TypeOf ex Is Threading.Tasks.TaskCanceledException OrElse TypeOf ex Is IO.IOException
                                           If dialog.IsDisposed Then Return
                                           send.Enabled = True
                                           UiMessage.Show(dialog, "Soovitust ei saanud praegu saata: " & ex.Message & Environment.NewLine & "Tekst jäi alles, proovi hiljem uuesti.",
                                                          dialog.Text, MessageBoxButtons.OK, MessageBoxIcon.Warning)
                                       End Try
                                   End Sub
            buttons.Controls.Add(cancel) : buttons.Controls.Add(send)
            layout.Controls.Add(buttons, 0, 2)
            dialog.Controls.Add(layout)
            dialog.CancelButton = cancel
            AppTheme.Apply(dialog, showStatus:=False)
            dialog.ShowDialog(Me)
        End Using
    End Sub

    Private Sub OpenFeedbackDraft()
        If NasAccount.Required Then
            SendFeedbackInChat()
            Return
        End If
        Dim address = "mailto:" & FeedbackAddress & "?subject=" & Uri.EscapeDataString(AppTheme.ProductName & " – muudatusettepanek")
        Try
            Process.Start(New ProcessStartInfo(address) With {.UseShellExecute = True})
        Catch ex As Exception When TypeOf ex Is Win32Exception OrElse TypeOf ex Is InvalidOperationException
            UiMessage.Show(Me, "Meiliprogrammi ei õnnestunud avada. Saada oma ettepanek aadressile " & FeedbackAddress & ".",
                            Text, MessageBoxButtons.OK, MessageBoxIcon.Information)
        End Try
    End Sub
End Class
