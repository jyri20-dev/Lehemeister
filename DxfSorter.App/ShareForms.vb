Imports System.Drawing
Imports System.IO
Imports System.Net.Http
Imports System.Text.Json.Nodes
Imports System.Threading.Tasks
Imports System.Windows.Forms

''' <summary>
''' "Edasta painutus" (kasutaja soov 21.12.2026): saaja valik NAS-i kasutajatest, pealkiri, küsimus või kommentaar ning
''' linnuke "parandusettepanek programmeerijale". Painutuse seadistus ja avatud joonis(ed) lähevad kaasa.
''' Vastusel on saaja eelmise sõnumi saatja; joonis, mida ei muudetud, võetakse NAS-is eelmisest sõnumist (uuesti ei laadita).
''' </summary>
Friend NotInheritable Class ShareSendForm
    Inherits Form

    Private ReadOnly peopleBox As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = 420}
    Private ReadOnly titleBox As New TextBox With {.Width = 420}
    Private ReadOnly questionBox As New TextBox With {.Multiline = True, .ScrollBars = ScrollBars.Vertical, .Width = 420, .Height = 150, .AcceptsReturn = True}
    Private ReadOnly suggestionBox As New CheckBox With {.Text = "Parandusettepanek programmeerijale (näeb ka Haldus → Ettepanekud)", .AutoSize = True}
    Private ReadOnly filesLabel As New Label With {.AutoSize = True, .MaximumSize = New Size(420, 0), .Tag = "muted"}
    Private ReadOnly statusLabel As New Label With {.AutoSize = True, .MaximumSize = New Size(420, 0)}
    Private ReadOnly sendButton As New Button With {.Text = "Saada", .AutoSize = True, .Tag = "primary"}
    Private ReadOnly cancelSend As New Button With {.Text = "Loobu", .AutoSize = True, .DialogResult = DialogResult.Cancel}
    Private ReadOnly job As JsonObject
    Private ReadOnly files As List(Of String)
    Private ReadOnly replyTo As NasShare.ShareMessage
    Private ReadOnly reuseFiles As Boolean
    ' 1.13.61: detaili pilt (Painutuse vaade) ja vastuses "Mis muutus" (Painutuse seadistuse erinevused saadud sõnumist, muudetav).
    Private ReadOnly preview As String
    Private ReadOnly changesBox As New TextBox With {.Multiline = True, .ScrollBars = ScrollBars.Vertical, .Width = 420, .Height = 110, .AcceptsReturn = True}
    ''' <summary>Pärast edukat saatmist: saaja nimi.</summary>
    Public Property SentTo As String = ""

    Public Sub New(title As String, job As JsonObject, files As List(Of String), replyTo As NasShare.ShareMessage, reuseFiles As Boolean,
                   Optional preview As String = Nothing, Optional changes As List(Of String) = Nothing)
        Me.job = job
        Me.preview = If(preview IsNot Nothing AndAlso File.Exists(preview), preview, Nothing)
        Me.files = If(files, New List(Of String))
        Me.replyTo = replyTo
        Me.reuseFiles = reuseFiles
        AppTheme.Initialize(Me)
        Text = If(replyTo Is Nothing, "Edasta painutus", "Vasta: " & replyTo.Sender)
        FormBorderStyle = FormBorderStyle.FixedDialog
        StartPosition = FormStartPosition.CenterParent
        MaximizeBox = False : MinimizeBox = False : ShowInTaskbar = False
        AutoSize = True : AutoSizeMode = AutoSizeMode.GrowAndShrink
        Dim layout As New TableLayoutPanel With {.AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .ColumnCount = 2, .Padding = New Padding(18, 14, 18, 12)}
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        Dim heading = AppTheme.Header(If(replyTo Is Nothing, "Edasta painutus", "Vasta"),
            If(replyTo Is Nothing, "Saaja näeb detaili, saab seda muuta ja vastata.", replyTo.Sender & " saab sinu vastuse ja muudatused."))
        layout.Controls.Add(heading, 0, 0) : layout.SetColumnSpan(heading, 2)
        layout.Controls.Add(New Label With {.Text = "Kellele", .AutoSize = True, .Margin = New Padding(3, 8, 10, 3)}, 0, 1)
        layout.Controls.Add(peopleBox, 1, 1)
        layout.Controls.Add(New Label With {.Text = "Pealkiri", .AutoSize = True, .Margin = New Padding(3, 8, 10, 3)}, 0, 2)
        layout.Controls.Add(titleBox, 1, 2)
        layout.Controls.Add(New Label With {.Text = If(replyTo Is Nothing, "Küsimus", "Kommentaar"), .AutoSize = True, .Margin = New Padding(3, 8, 10, 3)}, 0, 3)
        layout.Controls.Add(questionBox, 1, 3)
        Dim changesLabel As New Label With {.Text = "Mis muutus", .AutoSize = True, .Margin = New Padding(3, 8, 10, 3)}
        layout.Controls.Add(changesLabel, 0, 4)
        layout.Controls.Add(changesBox, 1, 4)
        changesLabel.Visible = replyTo IsNot Nothing
        changesBox.Visible = replyTo IsNot Nothing
        If changes IsNot Nothing Then changesBox.Text = String.Join(Environment.NewLine, changes)
        layout.Controls.Add(suggestionBox, 1, 5)
        layout.Controls.Add(filesLabel, 1, 6)
        layout.Controls.Add(statusLabel, 1, 7)
        Dim actions As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False, .Anchor = AnchorStyles.Right}
        actions.Controls.Add(sendButton) : actions.Controls.Add(cancelSend)
        layout.Controls.Add(actions, 1, 8)
        Controls.Add(layout)
        CancelButton = cancelSend
        titleBox.Text = If(replyTo Is Nothing, title, If(replyTo.Title.StartsWith("Vastus: ", StringComparison.Ordinal), replyTo.Title, "Vastus: " & replyTo.Title))
        filesLabel.Text = If(Me.files.Count = 0, "Joonist kaasas ei ole: saaja saab Painutuse mõõdud ja seaded.",
            "Kaasas: " & String.Join(", ", Me.files.Select(Function(f) Path.GetFileName(f))) & If(reuseFiles, " (sama joonis, uuesti ei laadita)", "")) &
            If(Me.preview Is Nothing, "", Environment.NewLine & "Lisaks detaili pilt (Painutuse vaade), probleem ja tööriistad.")
        AddHandler Load, Async Sub() Await LoadPeopleAsync()
        AddHandler sendButton.Click, Async Sub() Await SendAsync()
        AppTheme.Apply(Me, showStatus:=False)
    End Sub

    Private Async Function LoadPeopleAsync() As Task
        sendButton.Enabled = False
        statusLabel.Text = "Laadin kasutajaid…"
        Try
            Dim people = Await NasShare.SharePeopleAsync()
            peopleBox.Items.Clear()
            For Each person In people.Where(Function(p) Not String.Equals(p.Email, NasAccount.UserKey, StringComparison.OrdinalIgnoreCase))
                peopleBox.Items.Add(person)
            Next
            Dim target = If(replyTo Is Nothing, Nothing, If(replyTo.Mine, replyTo.ToEmail, replyTo.FromEmail))
            Dim chosen = peopleBox.Items.OfType(Of NasShare.SharePerson)().FirstOrDefault(Function(p) String.Equals(p.Email, target, StringComparison.OrdinalIgnoreCase))
            If chosen IsNot Nothing Then peopleBox.SelectedItem = chosen
            statusLabel.Text = If(peopleBox.Items.Count = 0, "NAS-is ei ole teisi kasutajaid.", "")
            sendButton.Enabled = peopleBox.Items.Count > 0
            If replyTo IsNot Nothing Then questionBox.Focus()
        Catch ex As Exception When TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException
            statusLabel.Text = "NAS ei vastanud: " & ex.Message
        End Try
    End Function

    Private Async Function SendAsync() As Task
        Dim person = TryCast(peopleBox.SelectedItem, NasShare.SharePerson)
        If person Is Nothing Then
            statusLabel.Text = "Vali saaja."
            Return
        End If
        If questionBox.Text.Trim() = "" AndAlso changesBox.Text.Trim() = "" Then
            statusLabel.Text = If(replyTo Is Nothing, "Kirjuta küsimus.", "Kirjuta kommentaar.")
            questionBox.Focus()
            Return
        End If
        sendButton.Enabled = False
        statusLabel.Text = If(files.Count > 0 AndAlso Not reuseFiles, "Saadan joonist ja sõnumit…", "Saadan…")
        Cursor = Cursors.WaitCursor
        Try
            Dim upload = If(reuseFiles, New List(Of String), files.ToList())
            If preview IsNot Nothing Then upload.Add(preview)
            Dim text = questionBox.Text.Trim()
            Dim changed = changesBox.Text.Trim()
            If changed <> "" Then
                text = If(text = "", "", text & Environment.NewLine & Environment.NewLine) & "Muudatused:" & Environment.NewLine & changed
                If job IsNot Nothing Then job("changes") = changed
            End If
            Await NasShare.ShareSendAsync(person.Email, titleBox.Text.Trim(), text, job, upload,
                suggestionBox.Checked, If(replyTo?.Id, ""), If(reuseFiles, replyTo?.Id, Nothing))
            SentTo = person.ToString()
            Diagnostics.EventInfo("Painutus edastatud", person.ToString() & " · " & titleBox.Text.Trim() & If(suggestionBox.Checked, " · ettepanek", ""))
            DialogResult = DialogResult.OK
            Close()
        Catch ex As Exception When TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException OrElse TypeOf ex Is IOException
            statusLabel.Text = "Saatmine ebaõnnestus: " & ex.Message
            sendButton.Enabled = True
        Finally
            Cursor = Cursors.Default
        End Try
    End Function
End Class

''' <summary>
''' Postkast (1.13.59, kasutaja 21.12.2026: "võiks olla nagu Outlooki meil visuaalselt; arhiveerida, siis kaob eest, aga jääb alles").
''' Vasakul kaustad (Saabunud, Saadetud, Arhiiv) ja sõnumite nimekiri (saatja, aeg, pealkiri, teksti algus; lugemata rasvaselt sinise
''' ribaga), paremal lugemispaan: pealkiri, kellelt → kellele, kaasas olev painutus ja joonis, kogu vestlus. Arhiveeritud sõnum kaob
''' saabunute ja saadetute alt ega loe uute hulka, aga jääb NAS-i (Arhiiv → Taasta). Administraatoril režiim "Parandusettepanekud".
''' </summary>
Friend NotInheritable Class ShareInboxForm
    Inherits Form

    Private Enum Folder
        Inbox
        Sent
        Archive
    End Enum

    Private ReadOnly inboxButton As New Button With {.Text = "Saabunud", .AutoSize = True, .Tag = "workspace-tab"}
    Private ReadOnly sentButton As New Button With {.Text = "Saadetud", .AutoSize = True, .Tag = "workspace-tab"}
    Private ReadOnly archiveFolderButton As New Button With {.Text = "Arhiiv", .AutoSize = True, .Tag = "workspace-tab"}
    Private ReadOnly openButton As New Button With {.Text = "Ava programmis", .AutoSize = True, .Tag = "primary", .Enabled = False}
    ' 1.13.61 (kasutaja: "kui klikin kirjale, näen kirja sisu ja pilti, tööriistu, probleemi ja nuppu ava programmis"):
    ' lugemispaanis detaili pilt (eelvaade.png) ja kõrval otsus, põhjus, tööriistad, painutus ning suur nupp "Ava programmis".
    Private ReadOnly previewBox As New PictureBox With {.Dock = DockStyle.Fill, .SizeMode = PictureBoxSizeMode.Zoom, .BorderStyle = BorderStyle.FixedSingle, .Margin = New Padding(0, 0, 12, 0)}
    Private ReadOnly noPreviewLabel As New Label With {.Dock = DockStyle.Fill, .TextAlign = ContentAlignment.MiddleCenter, .Tag = "muted", .Text = "Pilti ei ole kaasas."}
    Private ReadOnly verdictLabel As New Label With {.AutoSize = True, .MaximumSize = New Size(420, 0), .Margin = New Padding(0, 0, 0, 4)}
    Private ReadOnly reasonLabel As New Label With {.AutoSize = True, .MaximumSize = New Size(420, 0), .Margin = New Padding(0, 0, 0, 8)}
    Private ReadOnly toolsLabel As New Label With {.AutoSize = True, .MaximumSize = New Size(420, 0), .Margin = New Padding(0, 0, 0, 8), .Tag = "muted"}
    Private ReadOnly openInPane As New Button With {.Text = "Ava programmis", .AutoSize = True, .Tag = "primary", .Margin = New Padding(0, 6, 0, 0),
        .AccessibleName = "Ava see painutus Lehemeistri Painutuses, et muuta ja vastata"}
    Private ReadOnly detailRow As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 2, .RowCount = 1, .Margin = New Padding(0, 0, 0, 10)}
    Private ReadOnly previewFiles As New Dictionary(Of String, String)
    Private ReadOnly replyButton As New Button With {.Text = "Vasta…", .AutoSize = True, .Enabled = False}
    Private ReadOnly archiveButton As New Button With {.Text = "Arhiveeri", .AutoSize = True, .Enabled = False}
    Private ReadOnly deleteButton As New Button With {.Text = "Kustuta", .AutoSize = True, .Tag = "danger", .Enabled = False}
    Private ReadOnly doneButton As New Button With {.Text = "Märgi tehtuks…", .AutoSize = True, .Enabled = False}
    Private ReadOnly refreshButton As New Button With {.Text = "Uuenda", .AutoSize = True}
    Private ReadOnly statusLabel As New Label With {.AutoSize = True, .Margin = New Padding(12, 10, 0, 0), .Tag = "muted"}
    Private ReadOnly list As New ListBox With {.Dock = DockStyle.Fill, .DrawMode = DrawMode.OwnerDrawFixed, .BorderStyle = BorderStyle.None, .IntegralHeight = False}
    Private ReadOnly titleLabel As New Label With {.AutoSize = True, .MaximumSize = New Size(900, 0), .Margin = New Padding(0, 0, 0, 4)}
    Private ReadOnly metaLabel As New Label With {.AutoSize = True, .MaximumSize = New Size(900, 0), .Tag = "muted", .Margin = New Padding(0, 0, 0, 8)}
    Private ReadOnly bendLabel As New Label With {.AutoSize = True, .MaximumSize = New Size(420, 0), .Padding = New Padding(10, 8, 10, 8), .Margin = New Padding(0, 0, 0, 6)}
    Private ReadOnly thread As New RichTextBox With {.Dock = DockStyle.Fill, .ReadOnly = True, .BorderStyle = BorderStyle.None, .DetectUrls = False}
    Private ReadOnly emptyLabel As New Label With {.Dock = DockStyle.Fill, .TextAlign = ContentAlignment.MiddleCenter, .Tag = "muted", .Text = "Vali vasakult sõnum."}
    Private ReadOnly readingPane As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 4, .Padding = New Padding(22, 16, 18, 12)}
    Private ReadOnly suggestionsOnly As Boolean
    Private ReadOnly fullMessages As New Dictionary(Of String, NasShare.ShareMessage)
    Private ReadOnly paneBack As Color = If(AppTheme.Dark, Color.FromArgb(31, 39, 50), Color.White)
    Private ReadOnly paneText As Color = If(AppTheme.Dark, Color.FromArgb(228, 236, 244), Color.FromArgb(19, 38, 57))
    Private ReadOnly listSelected As Color = If(AppTheme.Dark, Color.FromArgb(0, 84, 104), Color.FromArgb(214, 234, 248))
    Private ReadOnly unreadBar As Color = Color.FromArgb(0, 120, 212)
    Private ReadOnly lineColor As Color = If(AppTheme.Dark, Color.FromArgb(64, 78, 96), Color.FromArgb(225, 231, 238))
    Private ReadOnly bendBack As Color = If(AppTheme.Dark, Color.FromArgb(43, 53, 67), Color.FromArgb(240, 246, 252))
    Private allMessages As New List(Of NasShare.ShareMessage)
    Private listed As New List(Of NasShare.ShareMessage)
    Private folderShown As Folder = Folder.Inbox
    Private loading As Boolean
    Private showToken As Integer

    ''' <summary>Pärast sulgemist: sõnum, mille kasutaja valis "Ava Painutuses" (MainForm avab selle); muidu Nothing.</summary>
    Public Property OpenRequest As NasShare.ShareMessage

    Public Sub New(suggestions As Boolean)
        suggestionsOnly = suggestions
        AppTheme.Initialize(Me)
        Text = If(suggestions, "Parandusettepanekud", "Postkast · jagatud painutused")
        Size = New Size(1240, 780) : MinimumSize = New Size(860, 520)
        StartPosition = FormStartPosition.CenterParent

        Dim bar As New FlowLayoutPanel With {.Dock = DockStyle.Top, .AutoSize = True, .Padding = New Padding(12, 10, 12, 8), .WrapContents = True}
        If Not suggestions Then
            bar.Controls.AddRange(New Control() {inboxButton, sentButton, archiveFolderButton})
            bar.Controls.Add(New Label With {.Text = "", .AutoSize = False, .Width = 18, .Height = 10})
            bar.Controls.AddRange(New Control() {openButton, replyButton, archiveButton, deleteButton, refreshButton, statusLabel})
        Else
            bar.Controls.AddRange(New Control() {openButton, doneButton, refreshButton, statusLabel})
        End If

        titleLabel.Font = New Font(Font.FontFamily, Font.Size * 1.45F, FontStyle.Bold)
        list.Font = Font
        list.ItemHeight = CInt(Math.Ceiling(Font.Height * 3.6))
        thread.Font = New Font(Font.FontFamily, Font.Size * 1.05F)
        readingPane.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        readingPane.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        readingPane.RowStyles.Add(New RowStyle(SizeType.Percent, 58))
        readingPane.RowStyles.Add(New RowStyle(SizeType.Percent, 42))
        readingPane.Controls.Add(titleLabel, 0, 0)
        readingPane.Controls.Add(metaLabel, 0, 1)
        detailRow.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 58))
        detailRow.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 42))
        Dim pictureHost As New Panel With {.Dock = DockStyle.Fill, .Margin = Padding.Empty}
        pictureHost.Controls.Add(previewBox)
        pictureHost.Controls.Add(noPreviewLabel)
        detailRow.Controls.Add(pictureHost, 0, 0)
        Dim info As New FlowLayoutPanel With {.Dock = DockStyle.Fill, .FlowDirection = FlowDirection.TopDown, .WrapContents = False, .AutoScroll = True}
        SetUpStateButtons()
        info.Controls.AddRange(New Control() {stateRow, verdictLabel, reasonLabel, toolsLabel, bendLabel, openInPane})
        stateRow.Visible = Not suggestions
        ' Infoveeru tekstid murduvad veeru laiuses (enne lõigati ära).
        AddHandler info.Resize, Sub()
                                    Dim width = Math.Max(120, info.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 8)
                                    For Each label In {verdictLabel, reasonLabel, toolsLabel, bendLabel}
                                        label.MaximumSize = New Size(width, 0)
                                    Next
                                End Sub
        detailRow.Controls.Add(info, 1, 0)
        readingPane.Controls.Add(detailRow, 0, 2)
        readingPane.Controls.Add(thread, 0, 3)
        verdictLabel.Font = New Font(Font.FontFamily, Font.Size * 1.15F, FontStyle.Bold)
        AddHandler openInPane.Click, Sub() OpenSelected()
        AddHandler previewBox.DoubleClick, Sub() ShowPreviewLarge()
        readingPane.Visible = False

        Dim split As New SplitContainer With {.Dock = DockStyle.Fill, .Orientation = Orientation.Vertical, .FixedPanel = FixedPanel.Panel1}
        split.Panel1.Controls.Add(list)
        split.Panel2.Controls.Add(readingPane)
        split.Panel2.Controls.Add(emptyLabel)
        Controls.Add(split)
        Controls.Add(bar)
        AddHandler Shown, Sub()
                              split.SplitterDistance = Math.Min(Math.Max(320, CInt(ClientSize.Width * 0.34)), ClientSize.Width - 300)
                          End Sub

        AddHandler Load, Async Sub() Await LoadMessagesAsync()
        AddHandler refreshButton.Click, Async Sub() Await LoadMessagesAsync()
        AddHandler inboxButton.Click, Sub() ShowFolder(Folder.Inbox)
        AddHandler sentButton.Click, Sub() ShowFolder(Folder.Sent)
        AddHandler archiveFolderButton.Click, Sub() ShowFolder(Folder.Archive)
        AddHandler list.DrawItem, AddressOf DrawMessage
        AddHandler list.SelectedIndexChanged, Async Sub() Await ShowSelectedAsync()
        AddHandler list.DoubleClick, Sub() OpenSelected()
        AddHandler list.Resize, Sub() list.Invalidate()
        AddHandler openButton.Click, Sub() OpenSelected()
        AddHandler replyButton.Click, Async Sub() Await ReplySelectedAsync()
        AddHandler archiveButton.Click, Async Sub() Await ArchiveSelectedAsync()
        AddHandler deleteButton.Click, Async Sub() Await DeleteSelectedAsync()
        AddHandler doneButton.Click, Async Sub() Await MarkDoneAsync()
        AppTheme.Apply(Me, showStatus:=False)
        ' Lugemispaan ja nimekiri valgel (tumedas vaates tumedal) taustal nagu meiliprogrammis.
        list.BackColor = paneBack : readingPane.BackColor = paneBack : thread.BackColor = paneBack : emptyLabel.BackColor = paneBack
        split.Panel2.BackColor = paneBack
        titleLabel.ForeColor = paneText : thread.ForeColor = paneText
        bendLabel.BackColor = bendBack : bendLabel.ForeColor = paneText
        detailRow.BackColor = paneBack : previewBox.BackColor = paneBack : noPreviewLabel.BackColor = paneBack
        verdictLabel.ForeColor = paneText : reasonLabel.ForeColor = paneText
    End Sub

    Private Function CurrentMessage() As NasShare.ShareMessage
        Dim index = list.SelectedIndex
        If index < 0 OrElse index >= listed.Count Then Return Nothing
        Return listed(index)
    End Function

    Private Async Function LoadMessagesAsync() As Task
        If loading Then Return
        loading = True
        statusLabel.Text = "Laadin…"
        Dim keepId = CurrentMessage()?.Id
        Try
            If suggestionsOnly Then
                allMessages = Await NasShare.ShareSuggestionsAsync()
            Else
                Dim inbox = Await NasShare.ShareListAsync()
                allMessages = inbox.Messages
            End If
            statusLabel.Text = ""
            ShowFolder(folderShown, keepId)
        Catch ex As Exception When TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException
            statusLabel.Text = "NAS ei vastanud: " & ex.Message
        Finally
            loading = False
        End Try
    End Function

    Private Sub ShowFolder(target As Folder, Optional keepId As String = Nothing)
        folderShown = target
        If suggestionsOnly Then
            listed = allMessages.OrderBy(Function(m) m.Done).ThenByDescending(Function(m) m.Sent).ToList()
        Else
            listed = allMessages.Where(Function(m) If(target = Folder.Archive, m.Archived, Not m.Archived AndAlso m.Mine = (target = Folder.Sent))).
                OrderByDescending(Function(m) m.Sent).ToList()
        End If
        Dim unread = allMessages.Where(Function(m) Not m.Mine AndAlso Not m.IsRead AndAlso Not m.Archived).Count()
        inboxButton.Text = "Saabunud" & If(unread > 0, " (" & unread.ToString() & ")", "")
        sentButton.Text = "Saadetud"
        archiveFolderButton.Text = "Arhiiv" & If(allMessages.Any(Function(m) m.Archived), " (" & allMessages.Where(Function(m) m.Archived).Count().ToString() & ")", "")
        AppTheme.Highlight(inboxButton, target = Folder.Inbox)
        AppTheme.Highlight(sentButton, target = Folder.Sent)
        AppTheme.Highlight(archiveFolderButton, target = Folder.Archive)
        archiveButton.Text = If(target = Folder.Archive, "Taasta", "Arhiveeri")
        list.BeginUpdate()
        list.Items.Clear()
        For Each message In listed
            list.Items.Add(message.Id)
        Next
        list.EndUpdate()
        Dim keep = If(keepId Is Nothing, -1, listed.FindIndex(Function(m) m.Id = keepId))
        If keep >= 0 Then
            list.SelectedIndex = keep
        ElseIf listed.Count > 0 Then
            list.SelectedIndex = 0
        Else
            ShowNothing()
        End If
        If listed.Count = 0 Then
            emptyLabel.Text = If(suggestionsOnly, "Ettepanekuid ei ole.",
                If(target = Folder.Archive, "Arhiiv on tühi.", If(target = Folder.Sent, "Saadetud sõnumeid ei ole.", "Postkast on tühi.")))
        End If
    End Sub

    Private Sub ShowNothing()
        readingPane.Visible = False
        emptyLabel.Visible = True
        emptyLabel.Text = "Vali vasakult sõnum."
        For Each button In {openButton, replyButton, archiveButton, deleteButton, doneButton}
            button.Enabled = False
        Next
    End Sub

    ' Nimekirja rida: saatja (või saaja) ja aeg, pealkiri, teksti algus; lugemata sinise ribaga ja rasvaselt.
    Private Sub DrawMessage(sender As Object, e As DrawItemEventArgs)
        If e.Index < 0 OrElse e.Index >= listed.Count Then Return
        Dim message = listed(e.Index)
        Dim g = e.Graphics
        Dim selected = (e.State And DrawItemState.Selected) = DrawItemState.Selected
        Dim back = If(selected, listSelected, paneBack)
        Using brush As New SolidBrush(back)
            g.FillRectangle(brush, e.Bounds)
        End Using
        Dim unread = Not message.Mine AndAlso Not message.IsRead AndAlso Not suggestionsOnly
        If unread Then
            Using bar As New SolidBrush(unreadBar)
                g.FillRectangle(bar, e.Bounds.Left, e.Bounds.Top + 4, 4, e.Bounds.Height - 8)
            End Using
        End If
        Dim lineHeight = list.Font.Height
        Dim left = e.Bounds.Left + 14, right = e.Bounds.Right - 10
        Dim who = If(message.Mine AndAlso Not suggestionsOnly, "Kellele: " & message.Receiver, message.Sender)
        Dim time = If(message.Sent.Date = Date.Today, message.Sent.ToString("HH:mm"), message.Sent.ToString("dd.MM.yyyy HH:mm"))
        Using bold As New Font(list.Font, FontStyle.Bold)
            Dim timeSize = TextRenderer.MeasureText(g, time, list.Font)
            TextRenderer.DrawText(g, who, If(unread, bold, list.Font), New Rectangle(left, e.Bounds.Top + 6, right - left - timeSize.Width - 8, lineHeight),
                                  paneText, TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix)
            TextRenderer.DrawText(g, time, list.Font, New Rectangle(right - timeSize.Width, e.Bounds.Top + 6, timeSize.Width, lineHeight),
                                  If(unread, unreadBar, AppTheme.MutedText), TextFormatFlags.NoPrefix)
            Dim title = If(message.Title = "", "(pealkirjata)", message.Title) & If(message.Files.Any(Function(f) Not f.IsPreview), "  📎", "") &
                If(message.Suggestion, If(message.Done, "  ✓ ettepanek tehtud", "  ★ parandusettepanek"), "")
            TextRenderer.DrawText(g, title, If(unread, bold, list.Font), New Rectangle(left, e.Bounds.Top + 6 + lineHeight, right - left, lineHeight),
                                  If(unread, unreadBar, paneText), TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix)
        End Using
        ' Olek (ootel / pooleli / lahendatud) värvilise sildina kolmanda rea paremas servas, vasakul värviline riba.
        Dim chip = StateName(message.State)
        Dim chipSize = TextRenderer.MeasureText(g, chip, list.Font)
        Dim chipBox As New Rectangle(right - chipSize.Width - 10, e.Bounds.Top + 4 + 2 * lineHeight, chipSize.Width + 10, lineHeight + 2)
        Using chipBrush As New SolidBrush(StateColor(message.State))
            g.FillRectangle(chipBrush, chipBox)
            If Not unread AndAlso Not suggestionsOnly Then g.FillRectangle(chipBrush, e.Bounds.Left, e.Bounds.Top + 4, 4, e.Bounds.Height - 8)
        End Using
        TextRenderer.DrawText(g, chip, list.Font, chipBox, If(message.State = "waiting", Color.Black, Color.White),
                              TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter Or TextFormatFlags.NoPrefix)
        Dim preview = message.Question.Replace(vbCr, " ").Replace(vbLf, " ").Trim()
        TextRenderer.DrawText(g, preview, list.Font, New Rectangle(left, e.Bounds.Top + 6 + 2 * lineHeight, Math.Max(10, chipBox.Left - 8 - left), lineHeight),
                              AppTheme.MutedText, TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix)
        Using pen As New Pen(lineColor)
            g.DrawLine(pen, e.Bounds.Left + 10, e.Bounds.Bottom - 1, e.Bounds.Right - 10, e.Bounds.Bottom - 1)
        End Using
    End Sub

    Private Async Function ShowSelectedAsync() As Task
        Dim message = CurrentMessage()
        If message Is Nothing Then
            ShowNothing()
            Return
        End If
        showToken += 1
        Dim token = showToken
        openButton.Enabled = True
        replyButton.Enabled = True
        archiveButton.Enabled = True
        deleteButton.Enabled = True
        doneButton.Enabled = Not message.Done
        ShowState(message.State)
        emptyLabel.Visible = False
        readingPane.Visible = True
        titleLabel.Text = If(message.Title = "", "(pealkirjata)", message.Title)
        metaLabel.Text = message.Sender & "  →  " & message.Receiver & "     " & message.Sent.ToString("dddd, dd.MM.yyyy HH:mm") &
            If(message.Suggestion, "     ★ parandusettepanek" & If(message.Done, " · tehtud" & If(message.DoneNote = "", "", ": " & message.DoneNote), ""), "")
        bendLabel.Visible = False
        verdictLabel.Text = "" : reasonLabel.Text = "" : toolsLabel.Text = ""
        ShowPreviewImage(Nothing)
        noPreviewLabel.Text = "Laadin…"
        openInPane.Enabled = True
        RenderThread(message)
        ' Painutuse seadistus (share_get; saajal märgib ühtlasi loetuks).
        Dim full As NasShare.ShareMessage = Nothing
        If Not fullMessages.TryGetValue(message.Id, full) Then
            Try
                full = Await NasShare.ShareGetAsync(message.Id)
                fullMessages(message.Id) = full
                If Not message.Mine AndAlso Not message.IsRead AndAlso Not suggestionsOnly Then
                    message.IsRead = True
                    list.Invalidate()
                    ShowFolderCounts()
                End If
            Catch ex As Exception When TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException
                statusLabel.Text = "NAS ei vastanud: " & ex.Message
            End Try
        End If
        If token <> showToken Then Return
        If full Is Nothing Then
            noPreviewLabel.Text = "Pilti ei saanud laadida."
            Return
        End If
        Dim summary = JobSummary(full)
        bendLabel.Text = If(summary = "", "", "📐  " & summary)
        bendLabel.Visible = summary <> ""
        Dim verdict = JobValue(full, "verdict"), reason = JobValue(full, "reason"), tools = JobValue(full, "tools")
        If verdict = "" Then verdict = JobValue(full, "summary")
        verdictLabel.Text = verdict
        verdictLabel.ForeColor = If(verdict.Contains("EI SAA", StringComparison.OrdinalIgnoreCase) OrElse verdict.StartsWith("✖", StringComparison.Ordinal), AppTheme.ErrorText,
            If(verdict.Contains("Küsi", StringComparison.OrdinalIgnoreCase) OrElse verdict.StartsWith("⚠", StringComparison.Ordinal), AppTheme.WarningText, paneText))
        reasonLabel.Text = If(reason = "", "", "Probleem / põhjus: " & reason)
        toolsLabel.Text = If(tools = "", "", "Tööriistad: " & tools)
        ' Detaili pilt (vanemates sõnumites pilti ei ole).
        Dim picture = full.Files.FirstOrDefault(Function(f) f.IsPreview)
        If picture Is Nothing Then
            noPreviewLabel.Text = "Pilti ei ole kaasas (saadetud enne 1.13.61)."
            Return
        End If
        Try
            Dim local As String = Nothing
            If Not previewFiles.TryGetValue(full.Id, local) Then
                local = Await NasShare.ShareDownloadFileAsync(full, picture)
                previewFiles(full.Id) = local
            End If
            If token <> showToken Then Return
            ShowPreviewImage(local)
        Catch ex As Exception When TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException OrElse TypeOf ex Is IOException
            noPreviewLabel.Text = "Pilti ei saanud laadida: " & ex.Message
        End Try
    End Function

    Private Shared Function JobValue(message As NasShare.ShareMessage, key As String) As String
        Dim value = message.Job?(key)
        If value Is Nothing OrElse value.GetValueKind() <> System.Text.Json.JsonValueKind.String Then Return ""
        Return value.GetValue(Of String)().Trim()
    End Function

    ''' <summary>Pilt failist ilma faili lukustamata (Nothing = tühjenda).</summary>
    Private Sub ShowPreviewImage(local As String)
        Dim old = previewBox.Image
        previewBox.Image = Nothing
        old?.Dispose()
        If local Is Nothing OrElse Not File.Exists(local) Then
            previewBox.Visible = False
            noPreviewLabel.Visible = True
            Return
        End If
        Try
            Using stream As New MemoryStream(File.ReadAllBytes(local))
                Using loaded = Image.FromStream(stream)
                    previewBox.Image = New Bitmap(loaded)
                End Using
            End Using
            previewBox.Visible = True
            noPreviewLabel.Visible = False
        Catch ex As Exception When TypeOf ex Is ArgumentException OrElse TypeOf ex Is IOException
            previewBox.Visible = False
            noPreviewLabel.Visible = True
            noPreviewLabel.Text = "Pilti ei saanud avada."
        End Try
    End Sub

    ''' <summary>Topeltklõps pildil: suurelt eraldi aknas.</summary>
    Private Sub ShowPreviewLarge()
        If previewBox.Image Is Nothing Then Return
        Using window As New Form With {.Text = titleLabel.Text, .Size = New Size(1200, 800), .StartPosition = FormStartPosition.CenterParent, .ShowInTaskbar = False}
            Dim large As New PictureBox With {.Dock = DockStyle.Fill, .SizeMode = PictureBoxSizeMode.Zoom, .Image = previewBox.Image, .BackColor = Color.White}
            window.Controls.Add(large)
            window.ShowDialog(Me)
            large.Image = Nothing
        End Using
    End Sub

    ' ---- 1.13.64 (kasutaja: "nupp nähtud/lahendatud; roheline kui lahendatud, punane pooleli, kollane ootel – värvisüsteem") ----
    Private ReadOnly stateRow As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = True, .Margin = New Padding(0, 4, 0, 4)}
    Private ReadOnly stateButtons As New Dictionary(Of String, Button)

    Private Shared Function StateColor(state As String) As Color
        Select Case state
            Case "solved" : Return Color.FromArgb(40, 160, 70)
            Case "active" : Return Color.FromArgb(215, 50, 60)
            Case Else : Return Color.FromArgb(240, 175, 20)
        End Select
    End Function

    Private Shared Function StateName(state As String) As String
        Select Case state
            Case "solved" : Return "Lahendatud"
            Case "active" : Return "Pooleli"
            Case Else : Return "Ootel"
        End Select
    End Function

    Private Sub SetUpStateButtons()
        stateRow.Controls.Add(New Label With {.Text = "Olek:", .AutoSize = True, .Margin = New Padding(0, 9, 6, 0), .Tag = "muted"})
        For Each state In {"waiting", "active", "solved"}
            Dim value = state
            Dim button As New Button With {.Text = StateName(state), .AutoSize = True, .FlatStyle = FlatStyle.Flat, .Margin = New Padding(0, 2, 6, 2), .Tag = "state"}
            button.FlatAppearance.BorderColor = StateColor(state)
            button.FlatAppearance.BorderSize = 2
            AddHandler button.Click, Async Sub() Await SetStateAsync(value)
            stateButtons(state) = button
            stateRow.Controls.Add(button)
        Next
    End Sub

    ''' <summary>Valitud oleku nupp täidetud värviga, teised valge taustaga ja värvilise äärega.</summary>
    Private Sub ShowState(state As String)
        For Each pair In stateButtons
            Dim active = pair.Key = state
            pair.Value.BackColor = If(active, StateColor(pair.Key), paneBack)
            pair.Value.ForeColor = If(active, If(pair.Key = "waiting", Color.Black, Color.White), paneText)
            pair.Value.Font = New Font(Font, If(active, FontStyle.Bold, FontStyle.Regular))
        Next
    End Sub

    Private Async Function SetStateAsync(state As String) As Task
        Dim message = CurrentMessage()
        If message Is Nothing Then Return
        Try
            Await NasShare.ShareSetStateAsync(message.Id, state)
            For Each item In allMessages.Where(Function(m) m Is message OrElse (m.Thread <> "" AndAlso m.Thread = message.Thread))
                item.State = state
                item.StateBy = NasAccount.UserName
            Next
            ShowState(state)
            list.Invalidate()
            statusLabel.Text = "Olek: " & StateName(state)
        Catch ex As Exception When TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException
            statusLabel.Text = "Olekut ei saanud muuta: " & ex.Message
        End Try
    End Function

    Private Sub ShowFolderCounts()
        Dim unread = allMessages.Where(Function(m) Not m.Mine AndAlso Not m.IsRead AndAlso Not m.Archived).Count()
        inboxButton.Text = "Saabunud" & If(unread > 0, " (" & unread.ToString() & ")", "")
    End Sub

    ''' <summary>Vestlus (sama lõim) vanemast uuemani: iga sõnumi päis rasvaselt, tekst, joonis; valitud sõnum on rõhutatud.</summary>
    Private Sub RenderThread(selected As NasShare.ShareMessage)
        Dim items = allMessages.Where(Function(m) m.Thread <> "" AndAlso m.Thread = selected.Thread).OrderBy(Function(m) m.Sent).ToList()
        If items.Count = 0 Then items.Add(selected)
        thread.Clear()
        Dim headerFont As New Font(thread.Font, FontStyle.Bold)
        Dim small As New Font(thread.Font.FontFamily, thread.Font.Size * 0.92F)
        Dim selectedStart = 0
        For Each item In items
            If item Is selected Then selectedStart = thread.TextLength
            AppendText(item.Sender & "  →  " & item.Receiver, headerFont, If(item Is selected, unreadBar, paneText))
            AppendText("     " & item.Sent.ToString("dd.MM.yyyy HH:mm") & Environment.NewLine, small, AppTheme.MutedText)
            AppendText(If(item.Question = "", "(tekstita)", item.Question.Replace(vbCrLf, vbLf).Replace(vbLf, Environment.NewLine)) & Environment.NewLine, thread.Font, paneText)
            Dim drawings = item.Files.Where(Function(f) Not f.IsPreview).ToList()
            If drawings.Count > 0 Then AppendText("📎 " & String.Join(", ", drawings.Select(Function(f) f.FileName)) & Environment.NewLine, small, AppTheme.MutedText)
            If item.Done Then AppendText("✓ Programmeerija: tehtud" & If(item.DoneNote = "", "", " – " & item.DoneNote) & Environment.NewLine, small, AppTheme.SuccessText)
            AppendText(New String("─"c, 60) & Environment.NewLine, small, lineColor)
        Next
        thread.SelectionStart = selectedStart
        thread.SelectionLength = 0
        thread.ScrollToCaret()
    End Sub

    Private Sub AppendText(text As String, font As Font, color As Color)
        thread.SelectionStart = thread.TextLength
        thread.SelectionLength = 0
        thread.SelectionFont = font
        thread.SelectionColor = color
        thread.AppendText(text)
    End Sub

    ''' <summary>Lühike kirjeldus sõnumiga kaasas olevast painutusest (pink, materjal, paksus, äärte mõõdud ja nurgad, joonis).</summary>
    Private Shared Function JobSummary(message As NasShare.ShareMessage) As String
        Dim parts As New List(Of String)
        Dim job = message.Job
        If job IsNot Nothing Then
            For Each key In {"machine", "material"}
                Dim value = job(key)
                If value IsNot Nothing AndAlso value.GetValueKind() = System.Text.Json.JsonValueKind.String AndAlso value.GetValue(Of String)() <> "" Then parts.Add(value.GetValue(Of String)())
            Next
            Dim thickness = job("thickness")
            If thickness IsNot Nothing AndAlso thickness.GetValueKind() = System.Text.Json.JsonValueKind.Number Then parts.Add(thickness.GetValue(Of Double)().ToString("0.##") & " mm")
            Dim rows = TryCast(job("rows"), JsonArray)
            If rows IsNot Nothing AndAlso rows.Count > 0 Then
                Dim flanges As New List(Of String)
                For i = 0 To rows.Count - 1
                    Dim length = rows(i)?("length")
                    Dim angle = rows(i)?("angle")
                    Dim item = If(length Is Nothing, "?", length.ToString())
                    If i < rows.Count - 1 AndAlso angle IsNot Nothing Then item &= " · " & angle.ToString() & "°"
                    flanges.Add(item)
                Next
                parts.Add("äärid " & String.Join(" / ", flanges))
            End If
        End If
        Dim drawings = message.Files.Where(Function(f) Not f.IsPreview).ToList()
        If drawings.Count > 0 Then parts.Add("joonis " & String.Join(", ", drawings.Select(Function(f) f.FileName)))
        Return String.Join("  ·  ", parts)
    End Function

    ' Aken suletakse enne avamist: Painutuse küsimused (salvestamata detail) ei jää postkasti alla.
    Private Sub OpenSelected()
        Dim message = CurrentMessage()
        If message Is Nothing Then Return
        OpenRequest = message
        DialogResult = DialogResult.OK
        Close()
    End Sub

    ''' <summary>Kiire vastus ilma Painutust avamata: sama seadistus ja joonis (NAS võtab joonise eelmisest sõnumist).</summary>
    Private Async Function ReplySelectedAsync() As Task
        Dim message = CurrentMessage()
        If message Is Nothing Then Return
        Try
            Dim full = Await NasShare.ShareGetAsync(message.Id)
            Dim drawings = full.Files.Where(Function(f) Not f.IsPreview).Select(Function(f) f.FileName).ToList()
            Using dialog As New ShareSendForm(full.Title, If(full.Job, New JsonObject()), drawings, full, reuseFiles:=drawings.Count > 0)
                If dialog.ShowDialog(Me) = DialogResult.OK Then Await LoadMessagesAsync()
            End Using
        Catch ex As Exception When TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException
            statusLabel.Text = "NAS ei vastanud: " & ex.Message
        End Try
    End Function

    ''' <summary>Arhiveeri (kaob saabunute/saadetute alt, jääb NAS-i) või Arhiivis taasta.</summary>
    Private Async Function ArchiveSelectedAsync() As Task
        Dim message = CurrentMessage()
        If message Is Nothing Then Return
        Dim index = list.SelectedIndex
        Try
            Await NasShare.ShareArchiveAsync(message.Id, Not message.Archived)
            message.Archived = Not message.Archived
            ShowFolder(folderShown)
            If listed.Count > 0 Then list.SelectedIndex = Math.Min(index, listed.Count - 1)
            statusLabel.Text = If(message.Archived, "Arhiveeritud: " & message.Title & " (vaata Arhiiv)", "Taastatud: " & message.Title)
        Catch ex As Exception When TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException
            statusLabel.Text = "Ei saanud arhiveerida: " & ex.Message
        End Try
    End Function

    Private Async Function DeleteSelectedAsync() As Task
        Dim message = CurrentMessage()
        If message Is Nothing Then Return
        If UiMessage.Show(Me, "Kustutan sõnumi '" & message.Title & "' oma postkastist?" & Environment.NewLine &
                          "Teise inimese postkastis jääb see alles. Kui tahad sõnumit hiljem näha, vali Arhiveeri.", "Kustuta",
                          MessageBoxButtons.YesNo, MessageBoxIcon.Question) <> DialogResult.Yes Then Return
        Try
            Await NasShare.ShareDeleteAsync(message.Id)
            fullMessages.Remove(message.Id)
            Await LoadMessagesAsync()
        Catch ex As Exception When TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException
            statusLabel.Text = "Ei saanud kustutada: " & ex.Message
        End Try
    End Function

    Private Async Function MarkDoneAsync() As Task
        Dim message = CurrentMessage()
        If message Is Nothing Then Return
        Dim note = UiMessage.AskText("Märkus (nt mis versioonis parandatud):", "Märgi tehtuks", "")
        Try
            Await NasShare.ShareMarkDoneAsync(message.Id, note)
            Await LoadMessagesAsync()
        Catch ex As Exception When TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException
            statusLabel.Text = "NAS ei vastanud: " & ex.Message
        End Try
    End Function
End Class
