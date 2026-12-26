Imports System.Drawing
Imports System.IO
Imports System.Text
Imports System.Windows.Forms

' 1.29.0 (kasutaja 24.12.2026: "litsentsi saan ainult mina taastada … sisse ehitatud peab olema"): omaniku tööriist.
' Käivitus: Lehemeister.exe --omanik (ei vaja NAS-i ega sisselogimist – seda kasutatakse just siis, kui haldusesse ei saa).
'   1. Loo uus võti: parooliga krüptitud võtmefail (ainult omanikule) ja avalik pool omanik.pub (läheb NAS-i paketti).
'   2. Allkirjasta NAS-i väljakutse (esimene käivitus, omaniku taastamine): väljakutse NAS-i lehelt siia, allkiri tagasi lehele.
' Parooli ei salvestata kuhugi; meelde jääb ainult võtmefaili asukoht (%LocalAppData%\DxfSorter\omaniku-voti.txt).
Friend NotInheritable Class OwnerKeyForm
    Inherits Form

    Friend Const Switch As String = "--omanik"
    Friend Const CheckSwitch As String = "--omanik-kontroll"

    Private ReadOnly keyFileBox As New TextBox With {.Width = 470, .ReadOnly = True, .TabStop = False}
    Private ReadOnly challengeBox As New TextBox With {.Width = 470}
    Private ReadOnly passwordBox As New TextBox With {.Width = 280, .UseSystemPasswordChar = True}
    Private ReadOnly signatureBox As New TextBox With {.Width = 580, .Height = 76, .Multiline = True, .ReadOnly = True, .TabStop = False}
    Private ReadOnly statusLabel As New Label With {.AutoSize = True, .MaximumSize = New Size(580, 0), .Margin = New Padding(0, 10, 0, 0)}
    Private ReadOnly signButton As New Button With {.Text = "Allkirjasta", .AutoSize = True, .Tag = "primary"}
    Private ReadOnly copyButton As New Button With {.Text = "Kopeeri allkiri", .AutoSize = True, .Enabled = False}
    Private ReadOnly publicButton As New Button With {.Text = "Salvesta avalik pool (omanik.pub)…", .AutoSize = True}

    Private Shared ReadOnly Property MemoryFile As String
        Get
            Return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DxfSorter", "omaniku-voti.txt")
        End Get
    End Property

    Public Sub New()
        AppTheme.Initialize(Me)
        Text = "Lehemeistri omaniku võti"
        FormBorderStyle = FormBorderStyle.FixedDialog
        StartPosition = FormStartPosition.CenterScreen
        MaximizeBox = False
        MinimizeBox = False
        AutoSize = True
        AutoSizeMode = AutoSizeMode.GrowAndShrink
        Dim layout As New TableLayoutPanel With {.AutoSize = True, .ColumnCount = 1, .Padding = New Padding(18), .Dock = DockStyle.Fill}
        layout.Controls.Add(New Label With {.AutoSize = True, .MaximumSize = New Size(580, 0), .Margin = New Padding(0, 0, 0, 6),
            .Text = "Omaniku võti tõestab NAS-ile, et halduse ligipääsu taastab omanik. Võtmefail on parooliga krüptitud: faili ja parooli hoia ainult enda käes. NAS-is on ainult võtme avalik pool."})

        layout.Controls.Add(Heading("1. Võtmefail"))
        Dim chooseButton As New Button With {.Text = "Vali võtmefail…", .AutoSize = True}
        Dim createButton As New Button With {.Text = "Loo uus võti…", .AutoSize = True}
        layout.Controls.Add(keyFileBox)
        layout.Controls.Add(Row(chooseButton, createButton, publicButton))

        layout.Controls.Add(Heading("2. Allkirjasta NAS-i väljakutse"))
        layout.Controls.Add(Caption("Väljakutse (kopeeri NAS-i lehelt)"))
        layout.Controls.Add(challengeBox)
        layout.Controls.Add(Caption("Võtmefaili parool"))
        layout.Controls.Add(passwordBox)
        layout.Controls.Add(Row(signButton))
        layout.Controls.Add(Caption("Allkiri (kleebi NAS-i lehele)"))
        layout.Controls.Add(signatureBox)
        layout.Controls.Add(Row(copyButton))
        layout.Controls.Add(statusLabel)

        Dim closeButton As New Button With {.Text = "Sulge", .AutoSize = True, .DialogResult = DialogResult.Cancel}
        Dim bottom As New FlowLayoutPanel With {.AutoSize = True, .FlowDirection = FlowDirection.RightToLeft, .Dock = DockStyle.Fill, .Margin = New Padding(0, 12, 0, 0)}
        bottom.Controls.Add(closeButton)
        layout.Controls.Add(bottom)
        Controls.Add(layout)
        AcceptButton = signButton
        CancelButton = closeButton

        AddHandler chooseButton.Click, Sub() ChooseKeyFile()
        AddHandler createButton.Click, Sub() CreateKey()
        AddHandler publicButton.Click, Sub() SavePublicPart()
        AddHandler signButton.Click, Sub() SignChallenge()
        AddHandler copyButton.Click, Sub() CopySignature()
        AddHandler closeButton.Click, Sub() Close()
        AddHandler Shown, Sub() If keyFileBox.Text = "" Then chooseButton.Focus() Else challengeBox.Focus()
        Try
            If File.Exists(MemoryFile) Then
                Dim remembered = File.ReadAllText(MemoryFile).Trim()
                If File.Exists(remembered) Then keyFileBox.Text = remembered
            End If
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is ArgumentException
        End Try
        AppTheme.Apply(Me, showStatus:=False)
        UpdateButtons()
    End Sub

    Private Function Heading(text As String) As Label
        ' Kiri akna kirja järgi (AppTheme.Initialize): ilma vanemata sildi vaikekiri oleks väiksem.
        Return New Label With {.AutoSize = True, .Text = text, .Margin = New Padding(0, 14, 0, 4), .Font = New Font(Font, FontStyle.Bold)}
    End Function

    Private Shared Function Caption(text As String) As Label
        Return New Label With {.AutoSize = True, .Text = text, .Margin = New Padding(0, 6, 0, 2)}
    End Function

    Private Shared Function Row(ParamArray items As Control()) As FlowLayoutPanel
        Dim panel As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False, .Margin = New Padding(0, 4, 0, 0)}
        panel.Controls.AddRange(items)
        Return panel
    End Function

    Private Sub UpdateButtons()
        Dim hasKey = keyFileBox.Text <> ""
        signButton.Enabled = hasKey
        publicButton.Enabled = hasKey
    End Sub

    Private Sub ShowStatus(text As String, good As Boolean)
        statusLabel.Text = DxfSorter.UiText.Translate(text)
        statusLabel.ForeColor = If(good, AppTheme.SuccessText, AppTheme.ErrorText)
    End Sub

    Private Sub Remember(fileName As String)
        keyFileBox.Text = fileName
        UpdateButtons()
        Try
            Directory.CreateDirectory(Path.GetDirectoryName(MemoryFile))
            File.WriteAllText(MemoryFile, fileName)
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
        End Try
    End Sub

    Private Sub ChooseKeyFile()
        Using dialog As New OpenFileDialog With {.Title = UiMessage.DialogTitle("Vali omaniku võtmefail"), .Filter = UiMessage.DialogFilter("Omaniku võti (*.pem)|*.pem|Kõik failid (*.*)|*.*")}
            If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
            Remember(dialog.FileName)
            signatureBox.Clear()
            copyButton.Enabled = False
            ShowStatus("Võtmefail valitud. Kleebi väljakutse ja sisesta võtmefaili parool.", True)
        End Using
    End Sub

    ''' <summary>Uus võti: parool kaks korda, siis võtmefaili ja avaliku poole salvestamine. Olemasolevat faili üle ei kirjutata küsimata
    ''' (SaveFileDialog küsib); vana võtme asendamisel tuleb NAS-i pakett uue avaliku poolega uuesti ehitada.</summary>
    Private Sub CreateKey()
        Dim password = AskNewPassword()
        If password Is Nothing Then Return
        Try
            Dim created = OwnerKey.Create(password)
            Dim target As String
            Using dialog As New SaveFileDialog With {.Title = UiMessage.DialogTitle("Salvesta omaniku võtmefail (hoia ainult enda käes)"), .FileName = OwnerKey.PrivateFileName,
                .Filter = UiMessage.DialogFilter("Omaniku võti (*.pem)|*.pem"), .OverwritePrompt = True}
                If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
                target = dialog.FileName
            End Using
            File.WriteAllText(target, created.PrivatePem, New UTF8Encoding(False))
            ' Enesekontroll: fail avaneb sama parooliga ja allkiri sobib avaliku poolega.
            Dim probe = New String("0"c, 40)
            If Not OwnerKey.Verify(created.PublicPem, probe, OwnerKey.Sign(File.ReadAllText(target), password, probe)) Then Throw New OwnerKey.OwnerKeyException("Loodud võti ei läbinud kontrolli. Proovi uuesti.")
            Remember(target)
            Dim savedPublic = SavePublicText(created.PublicPem, Path.GetDirectoryName(target))
            ShowStatus(If(savedPublic = "", "Võtmefail on salvestatud. Avalik pool jäi salvestamata: vajuta ""Salvesta avalik pool (omanik.pub)…"".",
                "Võti on loodud. Pane omanik.pub kausta DxfSorter.Web\wwwroot ja ehita NAS-i paketid uuesti (Build-TOO-NAS.cmd ja Build-KODU-NAS.cmd)."), savedPublic <> "")
            UiMessage.Show(Me, "Võti on loodud." & Environment.NewLine & Environment.NewLine &
                "1. Võtmefail ja selle parool on ainult sinu käes. Kui kaotad faili või parooli, ei saa selle võtmega enam midagi taastada." & Environment.NewLine &
                "2. Avalik pool (omanik.pub) pane repo kausta DxfSorter.Web\wwwroot ja ehita NAS-i paketid uuesti (Build-TOO-NAS.cmd ja Build-KODU-NAS.cmd)." & Environment.NewLine &
                "3. Pärast paketi paigaldamist näitab Haldus → Seaded: ""Omaniku võti: paketti sisse ehitatud"".", "Lehemeistri omaniku võti", MessageBoxButtons.OK, MessageBoxIcon.Information)
        Catch ex As OwnerKey.OwnerKeyException
            ShowStatus(ex.Message, False)
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            ShowStatus("Faili ei saanud salvestada:", False)
            statusLabel.Text &= " " & ex.Message
        End Try
    End Sub

    ''' <summary>Salvestab avaliku poole; tagastab faili nime või tühja, kui kasutaja loobus.</summary>
    Private Function SavePublicText(publicPem As String, folder As String) As String
        Using dialog As New SaveFileDialog With {.Title = UiMessage.DialogTitle("Salvesta avalik pool: repo kaust DxfSorter.Web\wwwroot"), .FileName = OwnerKey.PublicFileName,
            .Filter = UiMessage.DialogFilter("Omaniku võtme avalik pool (omanik.pub)|*.pub"), .OverwritePrompt = True, .InitialDirectory = folder}
            If dialog.ShowDialog(Me) <> DialogResult.OK Then Return ""
            File.WriteAllText(dialog.FileName, publicPem.Trim() & vbLf, New UTF8Encoding(False))
            Return dialog.FileName
        End Using
    End Function

    Private Sub SavePublicPart()
        If keyFileBox.Text = "" Then Return
        If passwordBox.Text = "" Then ShowStatus("Sisesta võtmefaili parool.", False) : passwordBox.Focus() : Return
        Try
            Dim publicPem = OwnerKey.PublicPemOf(File.ReadAllText(keyFileBox.Text), passwordBox.Text)
            Dim saved = SavePublicText(publicPem, Path.GetDirectoryName(keyFileBox.Text))
            If saved <> "" Then ShowStatus("Avalik pool on salvestatud. Pane see kausta DxfSorter.Web\wwwroot ja ehita NAS-i pakett uuesti.", True)
        Catch ex As OwnerKey.OwnerKeyException
            ShowStatus(ex.Message, False)
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            ShowStatus("Faili ei saanud lugeda ega salvestada:", False)
            statusLabel.Text &= " " & ex.Message
        End Try
    End Sub

    Private Sub SignChallenge()
        signatureBox.Clear()
        copyButton.Enabled = False
        If keyFileBox.Text = "" Then ShowStatus("Vali võtmefail või loo uus võti.", False) : Return
        If OwnerKey.CleanChallenge(challengeBox.Text) = "" Then ShowStatus("Väljakutse peab olema 40 märki (numbrid 0–9 ja tähed A–F). Kopeeri see NAS-i lehelt uuesti.", False) : challengeBox.Focus() : Return
        If passwordBox.Text = "" Then ShowStatus("Sisesta võtmefaili parool.", False) : passwordBox.Focus() : Return
        Try
            signatureBox.Text = OwnerKey.Sign(File.ReadAllText(keyFileBox.Text), passwordBox.Text, challengeBox.Text)
            copyButton.Enabled = True
            passwordBox.Clear()
            ShowStatus("Allkiri on valmis. Kopeeri see ja kleebi NAS-i lehele (väljakutse kehtib 15 minutit ja ühe korra).", True)
            copyButton.Focus()
        Catch ex As OwnerKey.OwnerKeyException
            ShowStatus(ex.Message, False)
            passwordBox.SelectAll()
            passwordBox.Focus()
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            ShowStatus("Võtmefaili ei saanud lugeda:", False)
            statusLabel.Text &= " " & ex.Message
        End Try
    End Sub

    Private Sub CopySignature()
        If signatureBox.Text = "" Then Return
        Try
            Clipboard.SetText(signatureBox.Text)
            ShowStatus("Allkiri on lõikelaual. Kleebi see NAS-i lehele.", True)
        Catch ex As System.Runtime.InteropServices.ExternalException
            ShowStatus("Lõikelauale ei saanud kopeerida. Vali allkirja tekst ja kopeeri käsitsi (Ctrl+C).", False)
            signatureBox.SelectAll()
            signatureBox.Focus()
        End Try
    End Sub

    ''' <summary>Uue võtmefaili parool (kaks korda). Nothing = loobuti.</summary>
    Private Function AskNewPassword() As String
        Using ask As New Form()
            AppTheme.Initialize(ask)
            ask.Text = "Uue võtmefaili parool"
            ask.FormBorderStyle = FormBorderStyle.FixedDialog
            ask.StartPosition = FormStartPosition.CenterParent
            ask.MaximizeBox = False
            ask.MinimizeBox = False
            ask.AutoSize = True
            ask.AutoSizeMode = AutoSizeMode.GrowAndShrink
            Dim first As New TextBox With {.Width = 320, .UseSystemPasswordChar = True}
            Dim second As New TextBox With {.Width = 320, .UseSystemPasswordChar = True}
            Dim note As New Label With {.AutoSize = True, .MaximumSize = New Size(420, 0)}
            Dim accept As New Button With {.Text = "Loo võti", .AutoSize = True, .Tag = "primary"}
            Dim cancel As New Button With {.Text = "Loobu", .AutoSize = True, .DialogResult = DialogResult.Cancel}
            Dim layout As New TableLayoutPanel With {.AutoSize = True, .ColumnCount = 1, .Padding = New Padding(16), .Dock = DockStyle.Fill}
            layout.Controls.Add(New Label With {.AutoSize = True, .MaximumSize = New Size(420, 0), .Margin = New Padding(0, 0, 0, 8),
                .Text = "Parool kaitseb võtmefaili: ilma selleta on fail kasutu. Vähemalt 12 märki. Parooli ei salvestata kuhugi – kui see ununeb, tuleb teha uus võti ja NAS-i pakett uuesti ehitada."})
            layout.Controls.Add(Caption("Parool"))
            layout.Controls.Add(first)
            layout.Controls.Add(Caption("Parool uuesti"))
            layout.Controls.Add(second)
            layout.Controls.Add(note)
            Dim buttons As New FlowLayoutPanel With {.AutoSize = True, .FlowDirection = FlowDirection.RightToLeft, .Dock = DockStyle.Fill, .Margin = New Padding(0, 12, 0, 0)}
            buttons.Controls.Add(accept)
            buttons.Controls.Add(cancel)
            layout.Controls.Add(buttons)
            ask.Controls.Add(layout)
            ask.AcceptButton = accept
            ask.CancelButton = cancel
            Dim chosen As String = Nothing
            AddHandler accept.Click, Sub()
                                         note.ForeColor = AppTheme.ErrorText
                                         If first.Text.Length < OwnerKey.MinPassword Then
                                             note.Text = DxfSorter.UiText.Translate("Parool peab olema vähemalt 12 märki.")
                                             first.Focus()
                                         ElseIf first.Text <> second.Text Then
                                             note.Text = DxfSorter.UiText.Translate("Paroolid ei ole samad.")
                                             second.Focus()
                                         Else
                                             chosen = first.Text
                                             ask.DialogResult = DialogResult.OK
                                         End If
                                     End Sub
            AppTheme.Apply(ask, showStatus:=False)
            Return If(ask.ShowDialog(Me) = DialogResult.OK, chosen, Nothing)
        End Using
    End Function
End Class
