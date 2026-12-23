Imports System.Collections.Generic
Imports System.Drawing
Imports System.IO
Imports System.Linq
Imports System.Net.Http
Imports System.Text
Imports System.Threading.Tasks
Imports System.Windows.Forms
Imports DxfSorter.Chat

''' <summary>
''' 1.16.0 vestlused (kasutaja 22.12.2026: "vestluse vaade võiks midagi sellist olla ... postkast + chat ... üks konkreetne tervik"):
''' vasakul vaadete riba (vestlused, postkast, joonised, tärniga, ettepanekud), keskel loend, paremal vestlus. Sama sõnum on nii
''' vestlus (Messengeri ja WhatsAppi moodi) kui ka postkasti teema (Outlooki moodi). Aken ei ole modaalne: joonist saab teha
''' samal ajal. Failid: .Layout (juhtelemendid), .Views (vaated ja loend), .Pane (parem paan), .Actions (toimingud), .Check (enesetest).
''' </summary>
Partial Friend NotInheritable Class ShareInboxForm
    Inherits Form

    Private Enum RailView
        Chats
        Mail
        Drawings
        Starred
        Suggestions
    End Enum

    Private Enum PaneKind
        Empty
        Conversation
        Thread
        Suggestion
    End Enum

    ' Pooleli tekstid vestluse või teema kaupa (jäävad alles ka akna sulgemisel, kuni programm töötab).
    Private Shared ReadOnly Drafts As New Dictionary(Of String, ChatDraft)(StringComparer.Ordinal)
    ''' <summary>Õnnestumata saatmise tunnus mustandi kaupa (kordussaatmine ei tee topeltsõnumit).</summary>
    Private Shared ReadOnly PendingSends As New Dictionary(Of String, (Signature As String, Id As String))(StringComparer.Ordinal)

    Private ReadOnly getPreviewPath As Func(Of NasShare.ShareMessage, NasShare.ShareFile, Task(Of String))
    Private ReadOnly chatAllowed As Boolean
    Private ReadOnly live As Boolean
    Private ReadOnly suggestionsRequested As Boolean
    Private myEmail As String
    Private isAdmin As Boolean

    Private view As RailView
    Private paneMode As PaneKind = PaneKind.Empty
    Private paneKey As String = ""
    Private paneThread As String = ""
    Private paneSuggestion As String = ""
    Private paneDraft As ChatConversation
    Private paneTab As String = "chat"
    Private unreadFrom As String

    Private allMessages As New List(Of NasShare.ShareMessage)
    Private suggestionList As New List(Of NasShare.ShareMessage)
    Private topics As New List(Of NasShare.ShareTopic)
    Private people As New List(Of NasShare.SharePerson)
    Private prefs As New NasShare.SharePrefs
    Private chatItems As New List(Of ChatItem)
    Private board As ChatBoard
    Private ReadOnly fullMessages As New Dictionary(Of String, NasShare.ShareMessage)(StringComparer.Ordinal)
    Private ReadOnly extraRecipients As New List(Of String)
    Private onlineUsers As New HashSet(Of String)(StringComparer.Ordinal)
    Private typingNow As New Dictionary(Of String, List(Of String))(StringComparer.Ordinal)

    Private ReadOnly pollTimer As New System.Windows.Forms.Timer With {.Interval = 3000}
    Private loadTask As Task
    Private lastPoll As DateTime
    Private reloadPending As Boolean
    Private liveStamp As String = ""
    Private liveReads As String = ""
    Private lastLoad As DateTime
    Private lastFailure As DateTime
    ''' <summary>Vastus läheb teemasse, mis oli viimane kirjutama hakkamise või faili lisamise hetkel.</summary>
    Private anchorId As String = ""
    Private lastTyping As DateTime
    Private loadedOnce As Boolean
    Private suggestionsLoaded As Boolean
    Private loadedSignature As String = ""
    Private loadError As String = ""
    Private polling As Boolean
    Private sending As Boolean

    ''' <summary>"Ava programmis" sulgemisel (kui keegi OpenRequested sündmust ei kuula).</summary>
    Public Property OpenRequest As NasShare.ShareMessage

    ''' <summary>"Ava programmis": mittemodaalne aken jääb lahti, avamise teeb peaaken.</summary>
    Public Event OpenRequested(message As NasShare.ShareMessage)

    ''' <summary>Sõnumid märgiti loetuks: peaakna loendur tuleb uuendada.</summary>
    Public Event UnreadChanged()

    ''' <param name="suggestions">Ava parandusettepanekute vaatega (administraator).</param>
    ''' <param name="fetchOnLoad">False = andmed antakse ette (enesetest), NAS-i ei pöörduta.</param>
    ''' <param name="previewPath">Manuse kohalik fail (vaikimisi laaditakse NAS-ist).</param>
    ''' <param name="chatAllowed">False = vestluste luba puudub: ainult ettepanekud.</param>
    Public Sub New(suggestions As Boolean, Optional fetchOnLoad As Boolean = True,
                   Optional previewPath As Func(Of NasShare.ShareMessage, NasShare.ShareFile, Task(Of String)) = Nothing,
                   Optional chatAllowed As Boolean = True)
        suggestionsRequested = suggestions
        Me.chatAllowed = chatAllowed
        live = fetchOnLoad
        If live Then ChatComposer.SweepPasted()
        getPreviewPath = If(previewPath, Function(message As NasShare.ShareMessage, file As NasShare.ShareFile) NasShare.ShareDownloadFileAsync(message, file))
        myEmail = NasAccount.UserKey
        isAdmin = NasAccount.IsAdmin
        view = If(suggestions OrElse Not chatAllowed, RailView.Suggestions, RailView.Chats)
        board = New ChatBoard(myEmail, chatItems)

        AppTheme.Initialize(Me)
        Text = ChatStyle.T(If(chatAllowed, "Vestlused", "Parandusettepanekud")) & " — Lehemeister"
        StartPosition = FormStartPosition.CenterScreen
        Size = New Size(1280, 820)
        MinimumSize = New Size(940, 580)
        ShowInTaskbar = True
        KeyPreview = True
        BuildLayout()
        WireEvents()
        AppTheme.Apply(Me, showStatus:=False)
        ApplyColors()
        BuildRail()
        RefreshList(keepScroll:=False)
        ShowPane(reset:=True)

        AddHandler Load, Async Sub()
                             RestoreWindow()
                             If live Then Await ReloadAsync(silent:=False)
                         End Sub
        AddHandler Shown, Sub()
                              If live Then pollTimer.Start()
                          End Sub
        AddHandler Activated, Sub() MarkVisibleRead()
        AddHandler FormClosing, Sub() CloseWindow()
        ' Põimitud vaade (UseEmbedded) kuulab põhiakna aktiveerimist: suletud vaade ei tohi sinna rippuma jääda.
        AddHandler Disposed, Sub() If hostForm IsNot Nothing Then RemoveHandler hostForm.Activated, AddressOf HostActivated
        AddHandler pollTimer.Tick, Async Sub() Await PollAsync()
        AddHandler Disposed, Sub() pollTimer.Dispose()
    End Sub

    ''' <summary>Kasutaja vahetus: pooleli tekstid ei tohi jääda järgmisele kasutajale.</summary>
    ''' <summary>Kas mõnes vestluses on kirjutatud, kuid saatmata tekst või fail.</summary>
    Public Shared ReadOnly Property HasUnsentDrafts As Boolean
        Get
            Return Drafts.Values.Any(Function(d) d.Text.Trim() <> "" OrElse d.Subject.Trim() <> "" OrElse d.Files.Count > 0)
        End Get
    End Property

    ''' <summary>Avatud vestluses kirjutatu mustandisse (enne uuenduse küsimust).</summary>
    Public Sub KeepDraft()
        SaveDraft()
    End Sub

    Public ReadOnly Property IsSending As Boolean
        Get
            Return sending
        End Get
    End Property

    Public Shared Sub ClearDrafts()
        Drafts.Clear()
        PendingSends.Clear()
    End Sub

    ''' <summary>Haldus → Parandusettepanekud: juba avatud aknas.</summary>
    Public Sub ShowSuggestionsView()
        If view <> RailView.Suggestions Then SelectView(RailView.Suggestions)
    End Sub

    ''' <summary>"Vestlused" nupp: kui aken oli ettepanekute peal, tagasi vestlustesse.</summary>
    Public Sub ShowChatsView()
        If chatAllowed AndAlso view = RailView.Suggestions Then SelectView(RailView.Chats)
    End Sub

    ' ---- 1.19.0: vestlused põhiakna sees (ainult vestluste režiim, MainForm.ShowChatOnlyView) ----
    Private hostForm As Form

    ''' <summary>Vestluste aken põhiakna vaatena (nagu Painutus): ilma oma raami ja asukohata. Kutsutakse enne Show.</summary>
    Public Sub UseEmbedded(host As Form)
        If hostForm IsNot Nothing OrElse host Is Nothing Then Return
        hostForm = host
        WindowState = FormWindowState.Normal
        TopLevel = False
        FormBorderStyle = FormBorderStyle.None
        MinimumSize = Size.Empty
        Dock = DockStyle.Fill
        ' Põhiakna aktiveerimine = vestlus on jälle näha (eraldi aknal teeb seda aken ise).
        AddHandler host.Activated, AddressOf HostActivated
    End Sub

    Private Sub HostActivated(sender As Object, e As EventArgs)
        If Not IsDisposed AndAlso Visible Then MarkVisibleRead()
    End Sub

    ''' <summary>Aken, mille järgi otsustatakse "kasutaja vaatab vestlust": põimitud vaatel põhiaken.</summary>
    Private ReadOnly Property OuterWindow As Form
        Get
            Return If(hostForm, DirectCast(Me, Form))
        End Get
    End Property

    Private ReadOnly Property WindowActive As Boolean
        Get
            Return Form.ActiveForm Is OuterWindow
        End Get
    End Property

    Private ReadOnly Property WindowMinimized As Boolean
        Get
            Return OuterWindow.IsDisposed OrElse OuterWindow.WindowState = FormWindowState.Minimized
        End Get
    End Property

    Private Sub RestoreWindow()
        If Not live Then Return
        Dim saved = ChatSettings.LoadWindow()
        If hostForm IsNot Nothing Then
            ' Põimitud vaatel on ainult loendi laius; akna asukoht kuulub põhiaknale.
            If saved.HasValue AndAlso saved.Value.ListWidth > 0 Then SetListWidth(saved.Value.ListWidth)
            Return
        End If
        If saved.HasValue Then
            Dim spot = saved.Value.Bounds
            Dim title As New Rectangle(spot.X + 60, spot.Y, Math.Max(40, spot.Width - 120), 30)
            If spot.Width >= 400 AndAlso spot.Height >= 300 AndAlso Screen.AllScreens.Any(Function(s) s.WorkingArea.IntersectsWith(title)) Then
                StartPosition = FormStartPosition.Manual
                Bounds = spot
            End If
            If saved.Value.Maximized Then WindowState = FormWindowState.Maximized
            If saved.Value.ListWidth > 0 Then SetListWidth(saved.Value.ListWidth)
        End If
    End Sub

    Private Sub CloseWindow()
        SaveDraft()
        pollTimer.Stop()
        If live AndAlso hostForm IsNot Nothing Then
            ' Eraldi akna salvestatud asukoht jääb alles, uueneb ainult loendi laius.
            Dim kept = ChatSettings.LoadWindow()
            ChatSettings.SaveWindow(If(kept.HasValue, kept.Value.Bounds, Rectangle.Empty), kept.HasValue AndAlso kept.Value.Maximized, listColumn.Width)
        ElseIf live Then
            ChatSettings.SaveWindow(If(WindowState = FormWindowState.Normal, Bounds, RestoreBounds), WindowState = FormWindowState.Maximized, listColumn.Width)
        End If
    End Sub

    Protected Overrides Function ProcessCmdKey(ByRef msg As Message, keyData As Keys) As Boolean
        Select Case keyData
            Case Keys.Control Or Keys.F
                searchBox.Focus()
                searchBox.SelectAll()
                Return True
            Case Keys.Control Or Keys.N
                If newButton.Visible AndAlso newButton.Enabled Then newButton.PerformClick()
                Return True
            Case Keys.F5
                RunReload()
                Return True
            Case Keys.Escape
                If entryList.Checking Then
                    entryList.Checking = False
                ElseIf paneMode <> PaneKind.Empty AndAlso composer.Reply IsNot Nothing AndAlso paneMode <> PaneKind.Thread Then
                    composer.ClearReply()
                ElseIf searchBox.Text <> "" Then
                    searchBox.Clear()
                Else
                    Close()
                End If
                Return True
        End Select
        Return MyBase.ProcessCmdKey(msg, keyData)
    End Function

    ' ---- andmed NAS-ist ----

    Private Async Sub RunReload()
        If live Then Await ReloadAsync(silent:=False)
    End Sub

    ''' <summary>Laadib andmed uuesti. Kui laadimine juba käib, tehakse pärast veel üks ring ja oodatakse ka see ära.</summary>
    Private Function ReloadAsync(Optional silent As Boolean = True) As Task
        If Not live OrElse IsDisposed Then Return Task.CompletedTask
        If loadTask IsNot Nothing AndAlso Not loadTask.IsCompleted Then
            reloadPending = True
            Return loadTask
        End If
        loadTask = LoadLoopAsync(silent)
        Return loadTask
    End Function

    Private Async Function LoadLoopAsync(silent As Boolean) As Task
        Do
            reloadPending = False
            Await LoadOnceAsync(silent)
            silent = True
        Loop While reloadPending AndAlso Not IsDisposed
    End Function

    Private Async Function LoadOnceAsync(silent As Boolean) As Task
        Try
            Dim state As NasShare.ShareLive = Nothing
            If chatAllowed Then
                topics = Await NasShare.ShareTopicsAsync()
                If IsDisposed Then Return
                If people.Count = 0 OrElse Not silent Then people = Await NasShare.SharePeopleAsync()
                If IsDisposed Then Return
                prefs = Await NasShare.SharePrefsAsync()
                ' Tempel enne loendit: vahepeal saabunud muudatus laaditakse järgmise küsimisega uuesti.
                state = Await NasShare.ShareLiveAsync()
                If IsDisposed Then Return
                If state IsNot Nothing Then
                    onlineUsers = state.Online
                    typingNow = state.Typing
                End If
                Dim reply = Await NasShare.ShareListAsync()
                If IsDisposed Then Return
                allMessages = reply.Messages
            End If
            If (isAdmin OrElse suggestionsRequested OrElse Not chatAllowed) AndAlso
               (view = RailView.Suggestions OrElse Not silent OrElse Not suggestionsLoaded) Then
                suggestionList = Await NasShare.ShareSuggestionsAsync()
                suggestionsLoaded = True
                If IsDisposed Then Return
            End If
            lastLoad = DateTime.UtcNow
            ' Tempel loetakse nähtuks alles pärast õnnestunud laadimist, muidu jääks muudatus järgmise muutuseni nägemata.
            If state IsNot Nothing Then
                liveStamp = state.Stamp
                liveReads = state.Reads
            End If
            Dim hadError = loadError <> ""
            loadError = ""
            If hadError Then Notice("")
            Dim signature = DataSignature()
            If silent AndAlso loadedOnce AndAlso Not hadError AndAlso signature = loadedSignature Then Return
            loadedSignature = signature
            If Not loadedOnce AndAlso chatAllowed AndAlso NasShare.ChatVersion < 2 Then
                Notice(ChatStyle.T("Vana NAS-i veebipakett: painutuse kaarte vestluses ei näidata. Uuenda NAS-i pakett."))
            End If
            loadedOnce = True
            ApplyData()
        Catch ex As Exception When IsExpected(ex)
            If IsDisposed Then Return
            lastFailure = DateTime.UtcNow
            loadError = ex.Message
            Notice(ChatStyle.T("NAS ei vastanud:") & " " & ex.Message, True)
            If Not loadedOnce Then
                RefreshList(keepScroll:=False)
                ShowPane(reset:=False)
            End If
        End Try
    End Function

    ''' <summary>Iga 3 sekundi järel: uuel NAS-il kerge küsimine (tempel, võrgus, kirjutamine), vanemal loend 12 s järel.</summary>
    Private Async Function PollAsync() As Task
        If polling OrElse sending OrElse Not live OrElse IsDisposed OrElse Not Visible OrElse Not CanFocus OrElse
           WindowMinimized OrElse (loadTask IsNot Nothing AndAlso Not loadTask.IsCompleted) Then Return
        ' Taustal (aken pole aktiivne) küsitakse NAS-ist harvem.
        If Not WindowActive AndAlso (DateTime.UtcNow - lastPoll).TotalSeconds < 14 Then Return
        lastPoll = DateTime.UtcNow
        polling = True
        Try
            If chatAllowed AndAlso NasShare.ChatVersion >= 2 Then
                Dim state = Await NasShare.ShareLiveAsync()
                If IsDisposed OrElse state Is Nothing Then Return
                Dim changed = Not state.Online.SetEquals(onlineUsers) OrElse TypingSignature(state.Typing) <> TypingSignature(typingNow)
                onlineUsers = state.Online
                typingNow = state.Typing
                ' Uus sõnum: kohe; ainult loetuks märkimised või eelistused: kõige rohkem iga 15 s järel. Ebaõnnestunud laadimine
                ' proovitakse uuesti 12 s pärast (tempel jääb nägemata).
                Dim age = (DateTime.UtcNow - lastLoad).TotalSeconds
                If (state.Stamp <> liveStamp OrElse age > 300 OrElse (state.Reads <> liveReads AndAlso age >= 15)) AndAlso
                   (DateTime.UtcNow - lastFailure).TotalSeconds >= 12 Then Await ReloadAsync()
                If changed AndAlso Not IsDisposed Then
                    RefreshList()
                    If paneMode <> PaneKind.Empty Then UpdateHeader(PaneMessages())
                End If
            ElseIf (DateTime.UtcNow - lastLoad).TotalSeconds >= 12 Then
                Await ReloadAsync()
            End If
        Catch ex As Exception When IsExpected(ex)
            If Not IsDisposed Then
                loadError = ex.Message
                Notice(ChatStyle.T("NAS ei vastanud:") & " " & ex.Message, True)
            End If
        Finally
            polling = False
        End Try
    End Function

    Private Shared Function TypingSignature(value As Dictionary(Of String, List(Of String))) As String
        Return String.Join(";", value.OrderBy(Function(pair) pair.Key, StringComparer.Ordinal).Select(Function(pair) pair.Key & "=" & String.Join(",", pair.Value)))
    End Function

    Private Function DataSignature() As String
        Dim builder As New StringBuilder()
        For Each message In allMessages.Concat(suggestionList)
            builder.Append(message.Id).Append("|"c).Append(message.State).Append(If(message.IsRead, "r", "")).Append(If(message.Archived, "a", "")).
                Append(If(message.Done, "d", "")).Append(message.DoneNote).Append(message.Seen.Count)
            For Each reaction In message.Reactions
                builder.Append(reaction.Emoji).Append(reaction.Name)
            Next
            builder.Append(";"c)
        Next
        For Each topic In topics
            builder.Append(topic.Id).Append(topic.Name).Append(topic.Parent).Append(If(topic.Closed, "x", "")).Append(";"c)
        Next
        For Each keys In {prefs.Pinned, prefs.Muted, prefs.Stars}
            builder.Append("#"c).Append(String.Join(",", keys.OrderBy(Function(k) k, StringComparer.Ordinal)))
        Next
        builder.Append("#"c).Append(people.Count)
        Return builder.ToString()
    End Function

    ''' <summary>Uued andmed: vestlused kokku, loend ja parem paan uuendada.</summary>
    Private Sub ApplyData()
        ' Varem avatud sõnumite seadistus tuleb vahemälust (vanem NAS annab loendis ilma).
        For Each message In allMessages
            Dim full As NasShare.ShareMessage = Nothing
            If message.Job Is Nothing AndAlso fullMessages.TryGetValue(message.Id, full) Then
                message.Job = full.Job
                If Not message.Bend.HasValue Then message.Bend = full.Bend
            End If
        Next
        Dim current = PaneThreadId()
        BuildBoard()
        FollowMovedThread(current)
        FollowMovedDrafts()
        UpdateBadges()
        RefreshList()
        ShowPane(reset:=False)
        MarkVisibleRead()
    End Sub

    ''' <summary>Paani praegune teema: kirjutama hakates valitud või viimane.</summary>
    Private Function PaneThreadId() As String
        If paneMode = PaneKind.Thread Then Return paneThread
        If paneMode <> PaneKind.Conversation Then Return ""
        Dim messages = PaneMessages()
        Dim anchor = messages.FirstOrDefault(Function(m) m.Id = anchorId)
        Return If(If(anchor, messages.LastOrDefault())?.ThreadId, "")
    End Function

    ''' <summary>Rühma lisati või sealt lahkus liige: teema on uue võtme all, valik ja mustand kolivad kaasa.</summary>
    Private Sub FollowMovedThread(threadId As String)
        If threadId = "" OrElse Not paneKey.StartsWith("g:", StringComparison.Ordinal) Then Return
        Dim key = board.KeyOfThread(threadId)
        If key = paneKey OrElse Not key.StartsWith("g:", StringComparison.Ordinal) Then Return
        Dim previous = paneKey
        Dim draftBefore = DraftKey()
        paneKey = key
        If paneMode = PaneKind.Conversation Then paneDraft = board.Find(key)
        MoveDraft(draftBefore, DraftKey())
        Notice(ChatStyle.T("Rühma koosseis muutus: vestlus jätkub uue koosseisuga."))
        MovePreferences(previous, key)
    End Sub

    ''' <summary>Avamata rühma mustand kolib koos oma teemaga.</summary>
    Private Sub FollowMovedDrafts()
        Dim prefix = myEmail & "|c:"
        For Each entry In Drafts.ToList()
            Dim draft = entry.Value
            If draft.ThreadId = "" OrElse Not entry.Key.StartsWith(prefix & "g:", StringComparison.Ordinal) Then Continue For
            Dim previous = entry.Key.Substring(prefix.Length)
            Dim key = board.KeyOfThread(draft.ThreadId)
            If key = previous OrElse Not key.StartsWith("g:", StringComparison.Ordinal) Then Continue For
            ' Uue teema mustand jääb vana rühma juurde, kuni see veel on.
            If draft.NewTopic AndAlso board.Find(previous) IsNot Nothing Then Continue For
            MoveDraft(entry.Key, prefix & key)
            MovePreferences(previous, key)
        Next
    End Sub

    Private Shared Sub MoveDraft(source As String, target As String)
        If source = "" OrElse source = target Then Return
        Dim draft As ChatDraft = Nothing
        If Drafts.TryGetValue(source, draft) Then
            Drafts.Remove(source)
            If Not Drafts.ContainsKey(target) Then Drafts(target) = draft
        End If
        Dim pending As (Signature As String, Id As String) = Nothing
        If PendingSends.TryGetValue(source, pending) Then
            PendingSends.Remove(source)
            PendingSends(target) = pending
        End If
    End Sub

    ''' <summary>Kui vana rühmavestlus kadus, kolivad selle kinnitus ja vaigistus uuele.</summary>
    Private Async Sub MovePreferences(previous As String, key As String)
        If Not live OrElse NasShare.ChatVersion < 2 OrElse board.Find(previous) IsNot Nothing Then Return
        Dim pinned = prefs.Pinned.Contains(previous), muted = prefs.Muted.Contains(previous)
        If Not pinned AndAlso Not muted Then Return
        prefs.Pinned.Remove(previous)
        prefs.Muted.Remove(previous)
        Try
            Await NasShare.SharePrefsSaveAsync(previous, pinned:=False, muted:=False)
            Dim saved = Await NasShare.SharePrefsSaveAsync(key, pinned:=pinned, muted:=muted)
            If IsDisposed Then Return
            prefs = saved
            BuildBoard()
            RefreshList()
        Catch ex As Exception When IsExpected(ex)
            Diagnostics.EventInfo("Vestluse kinnituse kolimine", ex.Message)
        End Try
    End Sub

    Private Sub BuildBoard()
        chatItems = allMessages.Select(Function(message) NasShare.ToChatItem(message)).ToList()
        Dim names As New Dictionary(Of String, String)(StringComparer.Ordinal)
        For Each person In people
            If person.Name <> "" Then names(ChatBoard.Fold(person.Email)) = person.Name
        Next
        Dim topicNames As New Dictionary(Of String, String)(StringComparer.Ordinal)
        For Each topic In topics
            topicNames(topic.Id) = TopicPath(topic)
        Next
        board = New ChatBoard(myEmail, chatItems, names, topicNames, prefs.Pinned, prefs.Muted, prefs.Stars)
    End Sub

    Private Function TopicPath(topic As NasShare.ShareTopic) As String
        Dim parent = topics.FirstOrDefault(Function(t) t.Id = topic.Parent)
        Return If(parent Is Nothing, topic.Name, parent.Name & " › " & topic.Name)
    End Function

    ''' <summary>Vestlus on päriselt ekraanil: aken aktiivne, mitte minimeeritud, avatud vahekaart "Vestlus".</summary>
    Private Function IsConversationVisible() As Boolean
        Return Not IsDisposed AndAlso Visible AndAlso Not WindowMinimized AndAlso WindowActive AndAlso
            (paneMode = PaneKind.Conversation OrElse paneMode = PaneKind.Thread) AndAlso paneTab = "chat"
    End Function

    ''' <summary>Peaakna teate jaoks: kas see sõnum on avatud ja nähtavas vestluses (siis teadet ega heli pole vaja).</summary>
    Friend Async Function IsShowingAsync(messageId As String) As Task(Of Boolean)
        If Not IsConversationVisible() Then Return False
        If Not allMessages.Any(Function(m) m.Id = messageId) Then Await ReloadAsync()
        Return IsConversationVisible() AndAlso PaneMessages().Any(Function(m) m.Id = messageId)
    End Function

    ''' <summary>Kuvatud sõnumid märgitakse loetuks (ainult kui vestlus on ekraanil).</summary>
    Private Async Sub MarkVisibleRead()
        If Not live OrElse Not IsConversationVisible() Then Return
        Dim unread = PaneMessages().Where(Function(item) board.IsUnread(item)).ToList()
        If unread.Count = 0 Then Return
        For Each item In unread
            Dim share = ShareOf(item)
            If share IsNot Nothing Then share.IsRead = True
        Next
        loadedSignature = DataSignature()
        BuildBoard()
        UpdateBadges()
        RefreshList()
        Try
            Await NasShare.ShareReadAsync(unread.Select(Function(item) item.Id).ToList())
            RaiseEvent UnreadChanged()
        Catch ex As Exception When IsExpected(ex)
            Diagnostics.EventInfo("Sõnumite loetuks märkimine", ex.Message)
        End Try
    End Sub

    Private Shared Function ShareOf(item As ChatItem) As NasShare.ShareMessage
        Return TryCast(item?.Source, NasShare.ShareMessage)
    End Function

    Private Shared Function ThreadOf(message As NasShare.ShareMessage) As String
        Return If(message.Thread = "", message.Id, message.Thread)
    End Function

    Private Shared Function IsExpected(ex As Exception) As Boolean
        Return TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException OrElse
            TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is System.Text.Json.JsonException
    End Function

    Private Sub Notice(text As String, Optional problem As Boolean = False)
        statusLine.Display(text, problem)
    End Sub
End Class
