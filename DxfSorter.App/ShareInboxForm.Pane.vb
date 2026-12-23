Imports System.Collections.Generic
Imports System.Drawing
Imports System.IO
Imports System.Linq
Imports System.Text.Json
Imports System.Text.Json.Nodes
Imports System.Windows.Forms
Imports DxfSorter.Chat

''' <summary>Parem paan: päis, sakid, vestlus, teemad, manused ja painutuse andmed.</summary>
Partial Friend NotInheritable Class ShareInboxForm
    Private fileRows As New List(Of (Id As String, Message As NasShare.ShareMessage, File As NasShare.ShareFile))
    Private bendItems As New List(Of ChatItem)
    Private bendIndex As Integer
    Private bendRequest As Integer
    ''' <summary>Postkasti teemas automaatselt valitud vastuse sihtmärk (viimane sõnum).</summary>
    Private autoReplyId As String = ""

    ' ---- valik ----

    Private Sub ClearPane()
        paneMode = PaneKind.Empty
        paneKey = ""
        paneThread = ""
        paneSuggestion = ""
        paneDraft = Nothing
        paneTab = "chat"
        unreadFrom = Nothing
        autoReplyId = ""
        anchorId = ""
        extraRecipients.Clear()
        UpdateAddedBar()
        fileRows.Clear()
        bendItems.Clear()
        bendRequest += 1
    End Sub

    Private Sub OpenConversation(conversation As ChatConversation, Optional focusInput As Boolean = True)
        If paneMode = PaneKind.Conversation AndAlso paneKey = conversation.Key Then
            If paneTab <> "chat" Then ShowTab("chat")
        Else
            SaveDraft()
            ClearPane()
            paneMode = PaneKind.Conversation
            paneKey = conversation.Key
            paneDraft = conversation
            unreadFrom = conversation.Messages.FirstOrDefault(Function(m) board.IsUnread(m))?.Id
            ShowPane(reset:=True)
            LoadDraft()
            ' Ka eelmine saatmata vestlus kaob nimekirjast.
            RefreshList()
            MarkVisibleRead()
        End If
        If focusInput Then composer.FocusInput()
    End Sub

    ''' <summary>Postkasti teema. Jooniste vaates avaneb kohe fail või painutus, tärniga vaates märgitud sõnum.</summary>
    Private Sub OpenThread(thread As ChatThread)
        If paneMode <> PaneKind.Thread OrElse paneThread <> thread.Id OrElse paneKey <> thread.ConversationKey Then
            SaveDraft()
            ClearPane()
            paneMode = PaneKind.Thread
            paneKey = thread.ConversationKey
            paneThread = thread.Id
            unreadFrom = thread.Messages.FirstOrDefault(Function(m) board.IsUnread(m))?.Id
            ShowPane(reset:=True)
            LoadDraft()
            entryList.SelectedId = CurrentEntryId()
            UpdateListHeader()
        End If
        Select Case view
            Case RailView.Drawings
                ShowTab(If(tabBar.Has("files"), "files", "bend"))
            Case RailView.Starred
                ShowTab("chat")
                Dim starred = PaneMessages().LastOrDefault(Function(m) m.Starred)
                If starred IsNot Nothing Then timeline.ScrollToMessage(starred.Id)
            Case Else
                ShowTab("chat")
        End Select
        MarkVisibleRead()
    End Sub

    Private Sub OpenSuggestion(message As NasShare.ShareMessage)
        If paneMode <> PaneKind.Suggestion OrElse paneSuggestion <> message.Id Then
            SaveDraft()
            ClearPane()
            paneMode = PaneKind.Suggestion
            paneSuggestion = message.Id
            ShowPane(reset:=True)
            entryList.SelectedId = CurrentEntryId()
        End If
        MarkSuggestionRead(message)
    End Sub

    Private Async Sub MarkSuggestionRead(message As NasShare.ShareMessage)
        If Not live OrElse message.IsRead OrElse message.Mine Then Return
        message.IsRead = True
        Try
            Await NasShare.ShareReadAsync(New List(Of String) From {message.Id})
            RaiseEvent UnreadChanged()
        Catch ex As Exception When IsExpected(ex)
            Diagnostics.EventInfo("Ettepaneku loetuks märkimine", ex.Message)
        End Try
    End Sub

    Private Function CurrentSuggestion() As NasShare.ShareMessage
        Return suggestionList.FirstOrDefault(Function(s) s.Id = paneSuggestion)
    End Function

    ''' <summary>Paanis näidatavad sõnumid vanimast uuemani.</summary>
    Private Function PaneMessages() As List(Of ChatItem)
        Select Case paneMode
            Case PaneKind.Conversation
                Dim found = board.Find(paneKey)
                Return If(found Is Nothing, New List(Of ChatItem), found.Messages.ToList())
            Case PaneKind.Thread
                Return chatItems.Where(Function(m) m.ThreadId = paneThread AndAlso board.KeyOf(m) = paneKey).
                    OrderBy(Function(m) m.Sent).ThenBy(Function(m) m.Id, StringComparer.Ordinal).ToList()
            Case PaneKind.Suggestion
                Dim suggestion = CurrentSuggestion()
                If suggestion IsNot Nothing Then Return New List(Of ChatItem) From {NasShare.ToChatItem(suggestion)}
        End Select
        Return New List(Of ChatItem)
    End Function

    Private Function ConversationFor(messages As List(Of ChatItem)) As ChatConversation
        Dim found = board.Find(paneKey)
        If found IsNot Nothing Then Return found
        If paneDraft IsNot Nothing AndAlso paneDraft.Key = paneKey Then Return paneDraft
        Dim last = messages.LastOrDefault()
        If last Is Nothing Then Return board.Draft({myEmail})
        If last.Topic <> "" Then Return board.Draft(Array.Empty(Of String)(), last.Topic)
        If last.IsGroup Then Return board.Draft(last.GroupMembers)
        Return board.Draft({If(ChatBoard.Fold(last.FromEmail) = ChatBoard.Fold(myEmail), last.ToEmail, last.FromEmail)})
    End Function

    Private Function IsClosedChannel(conversation As ChatConversation) As Boolean
        Return conversation.Kind = ChatKind.Channel AndAlso topics.Any(Function(topic) topic.Id = conversation.TopicId AndAlso topic.Closed)
    End Function

    ' ---- mustandid ----

    Private Function DraftKey() As String
        Select Case paneMode
            Case PaneKind.Conversation : Return myEmail & "|c:" & paneKey
            Case PaneKind.Thread : Return myEmail & "|t:" & paneThread
        End Select
        Return ""
    End Function

    ''' <summary>Pooleli tekst jääb selle vestluse juurde. Saatmise ajal on mustand juba salvestatud.</summary>
    Private Sub SaveDraft()
        Dim key = DraftKey()
        If key = "" OrElse composer.IsBusy Then Return
        Dim draft = composer.TakeDraft()
        ' Teemas on vaikimisi vastus viimasele sõnumile: seda ei pea meeles pidama.
        If draft.ReplyId = autoReplyId Then draft.ReplyId = ""
        ' Ankur, teema ja lisatud osalejad jäävad selle vestluse mustandiga.
        draft.AnchorId = anchorId
        draft.ThreadId = PaneThreadId()
        draft.Added.AddRange(extraRecipients)
        If draft.IsEmpty Then
            Drafts.Remove(key)
        Else
            Drafts(key) = draft
        End If
    End Sub

    Private Sub LoadDraft()
        autoReplyId = ""
        Dim key = DraftKey()
        If key = "" Then
            composer.Clear()
            UpdateAddedBar()
            Return
        End If
        Dim draft As ChatDraft = Nothing
        Drafts.TryGetValue(key, draft)
        Dim messages = PaneMessages()
        Dim reply = If(draft Is Nothing OrElse draft.ReplyId = "", Nothing, messages.FirstOrDefault(Function(m) m.Id = draft.ReplyId))
        If reply Is Nothing AndAlso paneMode = PaneKind.Thread AndAlso messages.Count > 0 Then
            reply = messages.Last()
            autoReplyId = reply.Id
        End If
        composer.LoadDraft(draft, reply)
        anchorId = If(draft?.AnchorId, "")
        extraRecipients.Clear()
        If draft IsNot Nothing Then extraRecipients.AddRange(draft.Added)
        UpdateAddedBar()
    End Sub

    ''' <summary>Vastus läheb teemasse, mis oli viimane, kui kasutaja hakkas kirjutama või lisas faili.</summary>
    Private Sub NoteAnchor()
        If Not composer.HasContent Then
            anchorId = ""
        ElseIf anchorId = "" AndAlso paneMode = PaneKind.Conversation Then
            anchorId = If(PaneMessages().LastOrDefault()?.Id, "")
        End If
    End Sub

    ' ---- paan ----

    ''' <param name="reset">True: uus valik (alusta uutest sõnumitest või lõpust).</param>
    Private Sub ShowPane(reset As Boolean)
        Dim messages = PaneMessages()
        ' Valitud sisu on kadunud (kustutatud või arhiveeritud): uus saatmata vestlus jääb, pooleli tekst mustandisse.
        If paneMode <> PaneKind.Empty AndAlso messages.Count = 0 AndAlso
           (paneMode <> PaneKind.Conversation OrElse (board.Find(paneKey) Is Nothing AndAlso
                                                      (paneDraft Is Nothing OrElse paneDraft.Messages.Count > 0))) Then
            SaveDraft()
            ClearPane()
        End If
        If paneMode = PaneKind.Empty Then
            ShowEmptyPane()
            paneStack.Visible = False
            emptyView.Visible = True
            Return
        End If
        paneStack.Visible = True
        emptyView.Visible = False
        UpdateHeader(messages)
        UpdateTabs(messages)
        ShowTabPage()
        Dim conversation = If(paneMode = PaneKind.Suggestion, Nothing, ConversationFor(messages))
        timeline.ShowSenders = conversation IsNot Nothing AndAlso conversation.Kind <> ChatKind.Direct
        timeline.CanReact = chatAllowed AndAlso paneMode <> PaneKind.Suggestion AndAlso NasShare.ChatVersion >= 2
        timeline.CanReply = paneMode <> PaneKind.Suggestion
        timeline.EmptyText = ChatStyle.T(If(conversation IsNot Nothing AndAlso conversation.Kind = ChatKind.Channel,
            "Kanalil pole veel arutelusid. Alusta: kirjuta teema ja sõnum.", "Kirjuta esimene sõnum."))
        timeline.SetRows(board.Timeline(messages, unreadFrom, DateTime.Now), reset)
        composer.Visible = paneMode <> PaneKind.Suggestion
        composer.SetTargets(OperatorsOf(conversation))
        If paneMode = PaneKind.Conversation Then
            composer.Configure(allowTopic:=True, requireTopic:=messages.Count = 0, closed:=IsClosedChannel(conversation), allowDrawing:=True)
        ElseIf paneMode = PaneKind.Thread Then
            composer.Configure(allowTopic:=False, requireTopic:=False, closed:=IsClosedChannel(conversation), allowDrawing:=True)
            ' Uus sõnum teemas: automaatne vastus liigub uuele viimasele.
            If autoReplyId <> "" AndAlso composer.Reply?.Id = autoReplyId AndAlso messages.Last().Id <> autoReplyId Then
                autoReplyId = messages.Last().Id
                composer.SetReply(messages.Last())
            End If
        End If
        Select Case paneTab
            Case "threads" : FillThreads()
            Case "files" : FillFiles()
            Case "bend" : FillBend()
        End Select
    End Sub

    Private Sub ShowEmptyPane()
        Dim glyph = ChatGlyph.Chats, title = "Vali vestlus", hint = "", action = ""
        Select Case view
            Case RailView.Chats
                hint = "Vestlused on vasakul. Joonisega küsimuse saad ka failina siia aknasse lohistada."
                action = "+  Uus sõnum"
            Case RailView.Mail
                glyph = ChatGlyph.Mail
                title = "Vali kiri"
                hint = "Iga teema koos vastustega on üks kiri, nagu postkastis."
            Case RailView.Drawings
                glyph = ChatGlyph.Drawing
                title = "Vali joonis"
                hint = "Siin on kõik jooniste ja painutuste teemad."
                action = "+  Küsi joonise kohta"
            Case RailView.Starred
                glyph = ChatGlyph.Star
                title = "Vali sõnum"
                hint = "Märgi oluline sõnum tärniga: parem klõps sõnumil."
            Case Else
                glyph = ChatGlyph.Bulb
                title = "Vali ettepanek"
                hint = "Parandusettepanekud programmeerijale."
        End Select
        If Not chatAllowed Then action = ""
        emptyView.ShowMessage(glyph, ChatStyle.T(title), ChatStyle.T(hint), ChatStyle.T(action))
    End Sub

    Private Sub UpdateHeader(messages As List(Of ChatItem))
        If paneMode = PaneKind.Empty Then Return
        If paneMode = PaneKind.Suggestion Then
            Dim suggestion = CurrentSuggestion()
            If suggestion Is Nothing Then Return
            headerBar.ShowContent(If(suggestion.Title <> "", suggestion.Title, ChatStyle.T("Parandusettepanek")),
                suggestion.FromName & " → " & suggestion.ToName & " · " & suggestion.Sent.ToString("dd.MM.yyyy HH:mm") &
                If(suggestion.Done, " · " & ChatStyle.T("Tehtud") & If(suggestion.DoneNote = "", "", ": " & suggestion.DoneNote), ""),
                suggestion.FromName, ChatBoard.DirectKey(suggestion.FromEmail), IsOnline(suggestion.FromEmail), False)
        Else
            Dim conversation = ConversationFor(messages)
            Dim name = ConversationName(conversation)
            Dim title = name, subtitle As String, online = False
            Dim typing = TypingText(paneKey)
            If paneMode = PaneKind.Thread Then
                title = messages.Select(Function(m) m.Title).LastOrDefault(Function(t) t <> "")
                If title Is Nothing Then title = ChatBoard.FirstLine(messages.FirstOrDefault()?.Text)
                If title = "" Then title = ChatStyle.T("(pealkirjata)")
                subtitle = name & " · " & messages.Count.ToString() & " " & ChatStyle.T(If(messages.Count = 1, "sõnum", "sõnumit"))
            Else
                subtitle = ConversationSubtitle(conversation, online)
            End If
            If typing <> "" Then subtitle = typing
            headerBar.ShowContent(title, subtitle, name, conversation.Key, online, typing <> "")
        End If
        Dim latest = messages.LastOrDefault()
        statePill.Visible = paneMode <> PaneKind.Suggestion AndAlso latest IsNot Nothing
        If statePill.Visible Then statePill.ShowState(latest.State)
        openThreadButton.Visible = paneMode = PaneKind.Thread
        doneButton.Visible = paneMode = PaneKind.Suggestion AndAlso Not If(CurrentSuggestion()?.Done, True)
        openButton.Visible = (paneMode = PaneKind.Thread OrElse paneMode = PaneKind.Suggestion) AndAlso messages.Any(Function(m) m.IsBend)
        moreButton.Visible = True
        headerBar.PerformLayout()
        headerBar.Invalidate()
    End Sub

    Private Function ConversationSubtitle(conversation As ChatConversation, ByRef online As Boolean) As String
        Select Case conversation.Kind
            Case ChatKind.Channel
                Dim topic = topics.FirstOrDefault(Function(t) t.Id = conversation.TopicId)
                If topic Is Nothing Then Return ChatStyle.T("Kanal")
                Return ChatStyle.T("Kanal") & " · " & TopicPath(topic) & If(topic.Closed, " · " & ChatStyle.T("suletud"), "")
            Case ChatKind.Group
                Return String.Join(", ", conversation.Members.Select(Function(m) If(IsOnline(m), "● ", "") & board.PersonName(m))) &
                    " · " & ChatStyle.T("sina")
            Case Else
                Dim other = conversation.Members.FirstOrDefault()
                If other Is Nothing OrElse ChatBoard.Fold(other) = ChatBoard.Fold(myEmail) Then Return ChatStyle.T("Märkmed iseendale")
                online = IsOnline(other)
                ' 1.17.0: jagatud konto all töötajate nimed pealkirja all (kes selle konto alt kirjutavad).
                Dim staff = OperatorsOf(conversation)
                Return If(online, "● " & ChatStyle.T("võrgus"), other) & If(staff.Count = 0, "", " · " & String.Join(", ", staff))
        End Select
    End Function

    ''' <summary>1.17.0: otsevestluse teise poole konto töötajad (sõnumi saab adresseerida ühele neist).</summary>
    Private Function OperatorsOf(conversation As ChatConversation) As List(Of String)
        If conversation Is Nothing OrElse conversation.Kind <> ChatKind.Direct Then Return New List(Of String)
        Dim other = ChatBoard.Fold(If(conversation.Members.FirstOrDefault(), ""))
        If other = "" OrElse other = ChatBoard.Fold(myEmail) Then Return New List(Of String)
        Dim person = people.FirstOrDefault(Function(p) ChatBoard.Fold(p.Email) = other)
        Return If(person Is Nothing, New List(Of String), person.Operators.ToList())
    End Function

    ' ---- sakid ----

    Private Sub UpdateTabs(messages As List(Of ChatItem))
        Dim entries As New List(Of (Key As String, Caption As String)) From {
            ("chat", ChatStyle.T(If(paneMode = PaneKind.Suggestion, "Sõnum", "Vestlus")))}
        If paneMode = PaneKind.Conversation Then
            Dim conversation = ConversationFor(messages)
            Dim count = messages.Select(Function(m) m.ThreadId).Distinct().Count()
            If count >= 2 OrElse (count = 1 AndAlso conversation.Kind = ChatKind.Channel) Then
                entries.Add(("threads", ChatStyle.T(If(conversation.Kind = ChatKind.Direct, "Teemad", "Arutelud")) & " (" & count.ToString() & ")"))
            End If
        End If
        Dim files = PaneFiles(messages).Count
        If files > 0 Then entries.Add(("files", ChatStyle.T("Manused") & " (" & files.ToString() & ")"))
        If messages.Any(Function(m) m.IsBend) Then entries.Add(("bend", ChatStyle.T("Painutuse andmed")))
        If Not entries.Any(Function(tab) tab.Key = paneTab) Then paneTab = "chat"
        tabBar.SetItems(entries, paneTab)
        ' Üks sakk ei ütle midagi: siis vestlus kohe päise all.
        tabBar.Visible = entries.Count > 1
    End Sub

    Private Sub ShowTab(key As String)
        If Not tabBar.Has(key) Then key = "chat"
        paneTab = key
        tabBar.Selected = key
        ShowTabPage()
        Select Case key
            Case "threads" : FillThreads()
            Case "files" : FillFiles()
            Case "bend" : FillBend()
            Case Else : MarkVisibleRead()
        End Select
    End Sub

    Private Sub ShowTabPage()
        chatPage.Visible = paneTab = "chat"
        threadList.Visible = paneTab = "threads"
        filesPage.Visible = paneTab = "files"
        bendView.Visible = paneTab = "bend"
    End Sub

    ' ---- teemad ----

    Private Sub FillThreads()
        Dim rows = PaneMessages().GroupBy(Function(m) m.ThreadId).
            Select(Function(g) g.ToList()).
            OrderByDescending(Function(g) g.Last().Sent).
            Select(Function(g)
                       Dim first = g(0)
                       Dim last = g.Last()
                       Dim subject = g.Select(Function(m) m.Title).LastOrDefault(Function(t) t <> "")
                       If subject Is Nothing Then subject = ChatBoard.FirstLine(first.Text)
                       Return New ChatEntry With {.Id = first.ThreadId, .Title = If(subject = "", ChatStyle.T("(pealkirjata)"), subject),
                           .Subtitle = Excerpt(last, True),
                           .Preview = g.Count.ToString() & " " & ChatStyle.T(If(g.Count = 1, "sõnum", "sõnumit")) & " · " & ChatStyle.StateName(last.State),
                           .Time = ShortTime(last.Sent), .Unread = g.Where(Function(m) board.IsUnread(m)).Count(), .State = last.State,
                           .HasFiles = g.Any(Function(m) m.Attachments.Any()), .Starred = g.Any(Function(m) m.Starred),
                           .AvatarName = first.FromName, .AvatarKey = ChatBoard.DirectKey(first.FromEmail), .Tag = first.ThreadId}
                   End Function).ToList()
        threadList.SetEmpty(ChatStyle.T("Arutelusid veel pole"), "")
        threadList.SetEntries(rows)
    End Sub

    Private Sub ThreadPicked(entry As ChatEntry)
        Dim threadId = TryCast(entry.Tag, String)
        Dim messages = PaneMessages().Where(Function(m) m.ThreadId = threadId).ToList()
        If messages.Count = 0 Then Return
        ShowTab("chat")
        timeline.ScrollToMessage(If(messages.FirstOrDefault(Function(m) board.IsUnread(m)), messages(0)).Id)
    End Sub

    ' ---- manused ----

    ''' <summary>Vestluse failid uuemast alates; märkimata joonisega küsimusel ka eelvaade.</summary>
    Private Function PaneFiles(messages As List(Of ChatItem)) As List(Of (Id As String, Message As NasShare.ShareMessage, File As NasShare.ShareFile))
        Dim result As New List(Of (Id As String, Message As NasShare.ShareMessage, File As NasShare.ShareFile))
        For Each item In messages.AsEnumerable().Reverse()
            Dim listed = ShareOf(item)
            If listed Is Nothing Then Continue For
            Dim message As NasShare.ShareMessage = Nothing
            If Not fullMessages.TryGetValue(listed.Id, message) Then message = listed
            For Each attachment In message.Files
                If Not attachment.IsPreview OrElse (message.IsDrawing AndAlso message.MarkedDrawing = "") Then
                    result.Add((message.Id & "|" & attachment.Index.ToString(), message, attachment))
                End If
            Next
        Next
        Return result
    End Function

    Private Sub FillFiles()
        fileRows = PaneFiles(PaneMessages())
        Dim entries = fileRows.Select(Function(row)
                                          Dim sample As New ChatFile With {.Name = row.File.FileName, .Size = row.File.Size}
                                          Dim marked = Not row.File.IsPreview AndAlso row.Message.PreviewFor(row.File) IsNot Nothing
                                          Dim name = If(row.File.IsPreview, ChatStyle.T("Märgitud eelvaade"), row.File.FileName)
                                          Return New ChatEntry With {.Id = row.Id, .Title = If(marked, "● ", "") & name,
                                              .Subtitle = row.Message.Sender & " · " & ShortTime(row.Message.Sent) & " · " & sample.SizeText,
                                              .KindLabel = sample.KindLabel, .KindColor = ChatStyle.HexColor(sample.KindColor)}
                                      End Function).ToList()
        fileList.SetEmpty(ChatStyle.T("Manuseid ei ole"), "")
        fileList.SetEntries(entries)
        If Not fileRows.Any(Function(row) row.Id = fileList.SelectedId) Then
            ' Vaikimisi viimase sõnumi märgitud joonis, muidu uusim fail.
            Dim latest = fileRows.FirstOrDefault()
            Dim marked = fileRows.FirstOrDefault(Function(row) row.Message Is latest.Message AndAlso Not row.File.IsPreview AndAlso
                row.Message.PreviewFor(row.File) IsNot Nothing)
            fileList.SelectedId = If(marked.Id, latest.Id)
            fileList.EnsureVisible(fileList.SelectedId)
        End If
        ShowSelectedFile()
    End Sub

    Private Function SelectedFile() As (Id As String, Message As NasShare.ShareMessage, File As NasShare.ShareFile)
        Return fileRows.FirstOrDefault(Function(row) row.Id = fileList.SelectedId)
    End Function

    Private Shared Function CanPreview(name As String) As Boolean
        Return DrawingAttachmentForm.Extensions.Contains(IO.Path.GetExtension(name), StringComparer.OrdinalIgnoreCase)
    End Function

    Private shownFileId As String = ""

    Private Async Sub ShowSelectedFile()
        Dim chosen = SelectedFile()
        openOriginalButton.Enabled = chosen.File IsNot Nothing AndAlso CanPreview(chosen.File.FileName)
        saveFileButton.Enabled = chosen.File IsNot Nothing
        showInChatButton.Enabled = chosen.File IsNot Nothing
        If chosen.File Is Nothing Then
            shownFileId = ""
            filePreview.Reset(ChatStyle.T("Vali fail, et näha eelvaadet."))
            Return
        End If
        ' Sama faili ei laadi uuesti (andmete uuendamisel).
        If chosen.Id = shownFileId AndAlso filePreview.HasImage Then Return
        shownFileId = chosen.Id
        If Not CanPreview(chosen.File.FileName) Then
            filePreview.Reset(ChatStyle.T("Eelvaadet ei ole. Vali «Salvesta…»."))
            Return
        End If
        Dim marked = chosen.Message.PreviewFor(chosen.File)
        Await filePreview.ShowFileAsync(If(chosen.File.IsPreview, ChatStyle.T("Märgitud eelvaade"), chosen.File.FileName),
                                        Function() getPreviewPath(chosen.Message, If(marked, chosen.File)),
                                        marked IsNot Nothing AndAlso Not chosen.File.IsPreview, chosen.Message.MarkedPage)
    End Sub

    Private Sub ShowSelectedFileInChat()
        Dim chosen = SelectedFile()
        If chosen.Message Is Nothing Then Return
        ShowTab("chat")
        timeline.ScrollToMessage(chosen.Message.Id)
    End Sub

    ' ---- painutuse andmed ----

    Private Sub FillBend(Optional focusId As String = Nothing)
        Dim current = If(focusId, If(bendIndex >= 0 AndAlso bendIndex < bendItems.Count, bendItems(bendIndex).Id, Nothing))
        bendItems = PaneMessages().Where(Function(m) m.IsBend).Reverse().ToList()
        If bendItems.Count = 0 Then Return
        bendIndex = bendItems.FindIndex(Function(m) m.Id = current)
        ' Vaikimisi uusim sõnum, millel on seadistus (mitte pelgalt tekst).
        If bendIndex < 0 Then bendIndex = Math.Max(0, bendItems.FindIndex(Function(m) m.HasBend))
        ShowBend()
    End Sub

    Private Sub StepBend(direction As Integer)
        If bendItems.Count = 0 Then Return
        bendIndex = Math.Clamp(bendIndex + direction, 0, bendItems.Count - 1)
        ShowBend()
    End Sub

    Private Function CurrentBend() As NasShare.ShareMessage
        Return If(bendIndex >= 0 AndAlso bendIndex < bendItems.Count, ShareOf(bendItems(bendIndex)), Nothing)
    End Function

    Private Async Sub ShowBend()
        bendRequest += 1
        Dim token = bendRequest
        Dim message = CurrentBend()
        If message Is Nothing Then Return
        bendView.ShowPosition(bendIndex, bendItems.Count, chatAllowed AndAlso paneMode <> PaneKind.Suggestion)
        Dim full As NasShare.ShareMessage = Nothing
        If Not fullMessages.TryGetValue(message.Id, full) Then
            If live Then
                ShowBendInfo(message)
                bendView.ShowPicture(Nothing, ChatStyle.T("Laadin…"))
                Try
                    full = Await NasShare.ShareGetAsync(message.Id)
                Catch ex As Exception When IsExpected(ex)
                    If IsDisposed OrElse token <> bendRequest Then Return
                    bendView.ShowPicture(Nothing, ChatStyle.T("Pilti ei saanud laadida.") & " " & ex.Message)
                    Return
                End Try
                If IsDisposed Then Return
                fullMessages(message.Id) = full
                If token <> bendRequest Then Return
            Else
                full = message
            End If
        End If
        ShowBendInfo(full)
        Dim picture = full.Files.FirstOrDefault(Function(f) f.IsPreview)
        If picture Is Nothing Then
            bendView.ShowPicture(Nothing, ChatStyle.T("Pilti ei ole kaasas."))
            Return
        End If
        Try
            Dim local = Await getPreviewPath(full, picture)
            If IsDisposed OrElse token <> bendRequest Then Return
            bendView.ShowPicture(local, ChatStyle.T("Pilti ei saanud laadida."))
        Catch ex As Exception When IsExpected(ex)
            If IsDisposed OrElse token <> bendRequest Then Return
            bendView.ShowPicture(Nothing, ChatStyle.T("Pilti ei saanud laadida:") & " " & ex.Message)
        End Try
    End Sub

    Private Sub ShowBendInfo(message As NasShare.ShareMessage)
        Dim lines As New List(Of (Text As String, Bold As Boolean, Large As Boolean, Ink As Color, Gap As Integer))
        lines.Add((If(message.Title = "", ChatStyle.T("(pealkirjata)"), message.Title), True, True, ChatStyle.Ink, 0))
        lines.Add((message.Sender & " · " & message.Sent.ToString("dd.MM.yyyy HH:mm"), False, False, AppTheme.MutedText, 2))
        If live AndAlso NasShare.ChatVersion < 2 Then
            lines.Add((ChatStyle.T("Vana NAS-i veebipakett: painutuse kaarte vestluses ei näidata. Uuenda NAS-i pakett."), False, False, AppTheme.WarningText, 8))
        End If
        Dim summary = JobSummary(message)
        If summary <> "" Then lines.Add((summary, True, False, ChatStyle.Ink, 10))
        Dim bend = message.Bend
        Dim verdict = JobValue(message, "verdict")
        If verdict = "" Then verdict = If(bend.HasValue, bend.Value.Verdict, "")
        If verdict = "" Then verdict = JobValue(message, "summary")
        If verdict = "" Then verdict = If(bend.HasValue, bend.Value.Summary, "")
        Dim reason = JobValue(message, "reason")
        If reason = "" AndAlso bend.HasValue Then reason = bend.Value.Reason
        Dim tools = JobValue(message, "tools")
        If tools = "" AndAlso bend.HasValue Then tools = bend.Value.Tools
        If verdict <> "" Then lines.Add((verdict, True, False, ChatTimeline.VerdictColor(verdict), 10))
        If reason <> "" Then lines.Add((ChatStyle.T("Probleem / põhjus:") & " " & reason, False, False, ChatStyle.Ink, 8))
        If tools <> "" Then lines.Add((ChatStyle.T("Tööriistad:") & " " & tools, False, False, ChatStyle.Ink, 8))
        Dim drawings = message.Files.Where(Function(f) Not f.IsPreview).Select(Function(f) f.FileName).ToList()
        If drawings.Count > 0 Then lines.Add((ChatStyle.T("Kaasas:") & " " & String.Join(", ", drawings), False, False, AppTheme.MutedText, 10))
        If message.Question <> "" Then lines.Add((message.Question, False, False, ChatStyle.Ink, 10))
        bendView.ShowInfo(lines)
    End Sub

    ''' <summary>Masin, materjal, paksus ja äärid (nt "Xpert 150 · S355MC · 3 mm · äärid 40 · 90° / 60").</summary>
    Private Shared Function JobSummary(message As NasShare.ShareMessage) As String
        Dim parts As New List(Of String)
        Dim job = message.Job
        If job Is Nothing Then Return ""
        For Each key In {"machine", "material"}
            Dim value = JobValue(message, key)
            If value <> "" Then parts.Add(value)
        Next
        Dim thickness = job("thickness")
        If thickness IsNot Nothing AndAlso thickness.GetValueKind() = JsonValueKind.Number Then
            parts.Add(Double.Parse(thickness.ToJsonString(), Globalization.CultureInfo.InvariantCulture).ToString("0.##") & " mm")
        End If
        Dim rows = TryCast(job("rows"), JsonArray)
        If rows IsNot Nothing AndAlso rows.Count > 0 Then
            Dim flanges As New List(Of String)
            For i = 0 To rows.Count - 1
                Dim length = TryCast(rows(i), JsonObject)?("length")
                Dim angle = TryCast(rows(i), JsonObject)?("angle")
                Dim text = If(length Is Nothing, "?", length.ToString())
                If i < rows.Count - 1 AndAlso angle IsNot Nothing Then text &= " · " & angle.ToString() & "°"
                flanges.Add(text)
            Next
            parts.Add(ChatStyle.T("äärid") & " " & String.Join(" / ", flanges))
        End If
        Return String.Join("  ·  ", parts)
    End Function

    Private Shared Function JobValue(message As NasShare.ShareMessage, key As String) As String
        Dim value = message.Job?(key)
        Return If(value IsNot Nothing AndAlso value.GetValueKind() = JsonValueKind.String, value.GetValue(Of String)(), "")
    End Function

    ''' <summary>Vanem NAS (loendis lühiinfot pole): vestluse painutuskaardi andmed avatud sõnumist.</summary>
    Private Async Sub FetchBend(item As ChatItem)
        Dim message = ShareOf(item)
        If message Is Nothing OrElse Not live Then Return
        Try
            Dim full As NasShare.ShareMessage = Nothing
            If Not fullMessages.TryGetValue(message.Id, full) Then
                full = Await NasShare.ShareGetAsync(message.Id)
                If IsDisposed Then Return
                fullMessages(message.Id) = full
            End If
            message.Job = If(full.Job, New JsonObject())
            message.Bend = full.Bend
            item.HasBend = full.Bend.HasValue
            timeline.Relayout()
        Catch ex As Exception When IsExpected(ex)
            Diagnostics.EventInfo("Painutuse andmed vestluses", ex.Message)
        End Try
    End Sub
End Class
