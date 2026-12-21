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
    ''' <summary>Pärast edukat saatmist: saaja nimi.</summary>
    Public Property SentTo As String = ""

    Public Sub New(title As String, job As JsonObject, files As List(Of String), replyTo As NasShare.ShareMessage, reuseFiles As Boolean)
        Me.job = job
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
        layout.Controls.Add(suggestionBox, 1, 4)
        layout.Controls.Add(filesLabel, 1, 5)
        layout.Controls.Add(statusLabel, 1, 6)
        Dim actions As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False, .Anchor = AnchorStyles.Right}
        actions.Controls.Add(sendButton) : actions.Controls.Add(cancelSend)
        layout.Controls.Add(actions, 1, 7)
        Controls.Add(layout)
        CancelButton = cancelSend
        titleBox.Text = If(replyTo Is Nothing, title, If(replyTo.Title.StartsWith("Vastus: ", StringComparison.Ordinal), replyTo.Title, "Vastus: " & replyTo.Title))
        filesLabel.Text = If(Me.files.Count = 0, "Joonist kaasas ei ole: saaja saab Painutuse mõõdud ja seaded.",
            "Kaasas: " & String.Join(", ", Me.files.Select(Function(f) Path.GetFileName(f))) & If(reuseFiles, " (sama joonis, uuesti ei laadita)", ""))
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
        If questionBox.Text.Trim() = "" Then
            statusLabel.Text = If(replyTo Is Nothing, "Kirjuta küsimus.", "Kirjuta kommentaar.")
            questionBox.Focus()
            Return
        End If
        sendButton.Enabled = False
        statusLabel.Text = If(files.Count > 0 AndAlso Not reuseFiles, "Saadan joonist ja sõnumit…", "Saadan…")
        Cursor = Cursors.WaitCursor
        Try
            Await NasShare.ShareSendAsync(person.Email, titleBox.Text.Trim(), questionBox.Text.Trim(), job, If(reuseFiles, New List(Of String), files),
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
''' Postkast: saabunud ja saadetud painutused (lugemata rasvaselt), valitud sõnumi vestlus ja nupud "Ava Painutuses" ja "Vasta…".
''' Administraatoril režiim "Ettepanekud": kõik parandusettepanekud ja nupp "Märgi tehtuks…".
''' </summary>
Friend NotInheritable Class ShareInboxForm
    Inherits Form

    Private ReadOnly grid As New DataGridView With {.Dock = DockStyle.Fill, .AllowUserToAddRows = False, .AllowUserToDeleteRows = False, .RowHeadersVisible = False,
        .ReadOnly = True, .SelectionMode = DataGridViewSelectionMode.FullRowSelect, .MultiSelect = False, .AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill}
    Private ReadOnly conversation As New TextBox With {.Dock = DockStyle.Fill, .Multiline = True, .ReadOnly = True, .ScrollBars = ScrollBars.Vertical, .WordWrap = True}
    Private ReadOnly statusLabel As New Label With {.AutoSize = True, .Margin = New Padding(8, 9, 0, 0)}
    Private ReadOnly openButton As New Button With {.Text = "Ava Painutuses", .AutoSize = True, .Tag = "primary", .Enabled = False}
    Private ReadOnly replyButton As New Button With {.Text = "Vasta…", .AutoSize = True, .Enabled = False}
    Private ReadOnly doneButton As New Button With {.Text = "Märgi tehtuks…", .AutoSize = True, .Enabled = False}
    Private ReadOnly refreshButton As New Button With {.Text = "Uuenda", .AutoSize = True}
    Private ReadOnly deleteButton As New Button With {.Text = "Kustuta", .AutoSize = True, .Tag = "danger", .Enabled = False}
    ' Valitud sõnumid koos Painutuse seadistusega (share_get), et näidata, milline painutus kaasas on.
    Private ReadOnly fullMessages As New Dictionary(Of String, NasShare.ShareMessage)
    Private ReadOnly suggestionsOnly As Boolean
    ''' <summary>Pärast sulgemist: sõnum, mille kasutaja valis "Ava Painutuses" (MainForm avab selle); muidu Nothing.</summary>
    Public Property OpenRequest As NasShare.ShareMessage
    Private messages As New List(Of NasShare.ShareMessage)
    Private loading As Boolean

    Public Sub New(suggestions As Boolean)
        suggestionsOnly = suggestions
        AppTheme.Initialize(Me)
        Text = If(suggestions, "Parandusettepanekud", "Jagatud painutused")
        Size = New Size(1100, 720) : MinimumSize = New Size(760, 480)
        StartPosition = FormStartPosition.CenterParent
        Dim bar As New FlowLayoutPanel With {.Dock = DockStyle.Top, .AutoSize = True, .Padding = New Padding(12, 10, 12, 6), .WrapContents = True}
        bar.Controls.AddRange(New Control() {openButton, replyButton, refreshButton})
        If suggestions Then bar.Controls.Add(doneButton) Else bar.Controls.Add(deleteButton)
        bar.Controls.Add(statusLabel)
        grid.Columns.Add("Aeg", "Aeg") : grid.Columns("Aeg").FillWeight = 55
        grid.Columns.Add("Kellelt", "Kellelt") : grid.Columns("Kellelt").FillWeight = 55
        grid.Columns.Add("Kellele", "Kellele") : grid.Columns("Kellele").FillWeight = 55
        grid.Columns.Add("Pealkiri", "Pealkiri") : grid.Columns("Pealkiri").FillWeight = 120
        grid.Columns.Add("Olek", "Olek") : grid.Columns("Olek").FillWeight = 60
        Dim split As New SplitContainer With {.Dock = DockStyle.Fill, .Orientation = Orientation.Horizontal, .SplitterDistance = 300}
        split.Panel1.Controls.Add(grid)
        split.Panel2.Controls.Add(conversation)
        split.Panel2.Padding = New Padding(10)
        Controls.Add(split)
        Controls.Add(bar)
        replyButton.Visible = Not suggestions
        AddHandler Load, Async Sub() Await LoadMessagesAsync()
        AddHandler refreshButton.Click, Async Sub() Await LoadMessagesAsync()
        AddHandler grid.SelectionChanged, Async Sub() Await ShowSelectedAsync()
        AddHandler grid.CellDoubleClick, Sub(sender, e)
                                              If e.RowIndex >= 0 Then OpenSelected()
                                          End Sub
        AddHandler openButton.Click, Sub() OpenSelected()
        AddHandler replyButton.Click, Async Sub() Await ReplySelectedAsync()
        AddHandler doneButton.Click, Async Sub() Await MarkDoneAsync()
        AddHandler deleteButton.Click, Async Sub() Await DeleteSelectedAsync()
        AppTheme.Apply(Me, showStatus:=False)
    End Sub

    Private Function CurrentMessage() As NasShare.ShareMessage
        If grid.CurrentRow Is Nothing OrElse grid.CurrentRow.Index < 0 OrElse grid.CurrentRow.Index >= messages.Count Then Return Nothing
        Return messages(grid.CurrentRow.Index)
    End Function

    Private Async Function LoadMessagesAsync() As Task
        If loading Then Return
        loading = True
        statusLabel.Text = "Laadin…"
        Try
            If suggestionsOnly Then
                messages = Await NasShare.ShareSuggestionsAsync()
            Else
                Dim inbox = Await NasShare.ShareListAsync()
                messages = inbox.Messages
            End If
            grid.Rows.Clear()
            For Each message In messages
                Dim index = grid.Rows.Add(message.Sent.ToString("dd.MM.yyyy HH:mm"), message.Sender, message.Receiver, message.Title, StateText(message))
                If Not message.Mine AndAlso Not message.IsRead AndAlso Not suggestionsOnly Then grid.Rows(index).DefaultCellStyle.Font = New Font(grid.Font, FontStyle.Bold)
            Next
            Dim unread = messages.Where(Function(m) Not m.Mine AndAlso Not m.IsRead).Count()
            statusLabel.Text = If(messages.Count = 0, If(suggestionsOnly, "Ettepanekuid ei ole.", "Jagatud painutusi ei ole."),
                If(suggestionsOnly, "Ettepanekuid: ", "Sõnumeid: ") & messages.Count.ToString() & If(unread > 0 AndAlso Not suggestionsOnly, " · uusi: " & unread.ToString(), ""))
        Catch ex As Exception When TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException
            statusLabel.Text = "NAS ei vastanud: " & ex.Message
        Finally
            loading = False
        End Try
    End Function

    Private Function StateText(message As NasShare.ShareMessage) As String
        Dim state = If(message.Mine, If(message.IsRead, "Saadetud ja loetud", "Saadetud"), If(message.IsRead, "Loetud", "Uus"))
        If message.Suggestion Then state &= If(message.Done, " · parandusettepanek tehtud", " · parandusettepanek")
        Return state
    End Function

    Private Async Function ShowSelectedAsync() As Task
        Dim message = CurrentMessage()
        openButton.Enabled = message IsNot Nothing
        replyButton.Enabled = message IsNot Nothing
        doneButton.Enabled = message IsNot Nothing AndAlso Not message.Done
        deleteButton.Enabled = message IsNot Nothing
        If message Is Nothing Then
            conversation.Clear()
            Return
        End If
        ' Vestlus: kõik sama lõime sõnumid ajalises järjekorras.
        Dim thread = messages.Where(Function(m) m.Thread = message.Thread AndAlso m.Thread <> "").OrderBy(Function(m) m.Sent).ToList()
        If thread.Count = 0 Then thread.Add(message)
        Dim lines As New List(Of String)
        For Each item In thread
            lines.Add(item.Sent.ToString("dd.MM.yyyy HH:mm") & " · " & item.Sender & " → " & item.Receiver & If(item.Suggestion, " · parandusettepanek", ""))
            lines.Add(item.Title)
            lines.AddRange(item.Question.Replace(vbCrLf, vbLf).Split(ChrW(10)))
            If item.Files.Count > 0 Then lines.Add("Joonis: " & String.Join(", ", item.Files.Select(Function(f) f.FileName)))
            If item.Done Then lines.Add("Programmeerija: tehtud" & If(item.DoneNote = "", "", " – " & item.DoneNote))
            lines.Add("")
        Next
        conversation.Text = String.Join(Environment.NewLine, lines)
        ' Valitud sõnumi painutus (share_get; saajal märgib ühtlasi loetuks).
        Dim full As NasShare.ShareMessage = Nothing
        If Not fullMessages.TryGetValue(message.Id, full) Then
            Try
                full = Await NasShare.ShareGetAsync(message.Id)
                fullMessages(message.Id) = full
                If Not message.Mine AndAlso Not message.IsRead AndAlso Not suggestionsOnly Then
                    message.IsRead = True
                    Dim row = messages.IndexOf(message)
                    If row >= 0 AndAlso row < grid.Rows.Count Then
                        grid.Rows(row).DefaultCellStyle.Font = grid.Font
                        grid.Rows(row).Cells("Olek").Value = StateText(message)
                    End If
                End If
            Catch ex As Exception When TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException
            End Try
        End If
        If full IsNot Nothing AndAlso CurrentMessage() Is message Then
            Dim summary = JobSummary(full)
            If summary <> "" Then conversation.Text &= "Valitud sõnumi painutus: " & summary
        End If
    End Function

    ''' <summary>Lühike kirjeldus sõnumiga kaasas olevast painutusest (pink, materjal, paksus, äärte mõõdud ja nurgad).</summary>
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
        If message.Files.Count > 0 Then parts.Add("joonis " & String.Join(", ", message.Files.Select(Function(f) f.FileName)))
        Return String.Join(" · ", parts)
    End Function

    Private Async Function DeleteSelectedAsync() As Task
        Dim message = CurrentMessage()
        If message Is Nothing Then Return
        If UiMessage.Show(Me, "Kustutan sõnumi '" & message.Title & "' oma postkastist?" & Environment.NewLine &
                          "Teise inimese postkastis jääb see alles.", "Kustuta", MessageBoxButtons.YesNo, MessageBoxIcon.Question) <> DialogResult.Yes Then Return
        Try
            Await NasShare.ShareDeleteAsync(message.Id)
            fullMessages.Remove(message.Id)
            Await LoadMessagesAsync()
        Catch ex As Exception When TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException
            statusLabel.Text = "Ei saanud kustutada: " & ex.Message
        End Try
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
            Using dialog As New ShareSendForm(full.Title, If(full.Job, New JsonObject()), full.Files.Select(Function(f) f.FileName).ToList(), full, reuseFiles:=full.Files.Count > 0)
                If dialog.ShowDialog(Me) = DialogResult.OK Then Await LoadMessagesAsync()
            End Using
        Catch ex As Exception When TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException
            statusLabel.Text = "NAS ei vastanud: " & ex.Message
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
