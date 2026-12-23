Imports System.Collections.Generic
Imports System.Drawing
Imports System.IO
Imports System.Linq
Imports System.Text.Json.Nodes
Imports System.Threading.Tasks
Imports System.Windows.Forms
Imports DxfSorter.Chat

''' <summary>Toimingud: sündmused, saatmine, joonisega küsimus, menüüd, olek, reaktsioonid, failid ja lohistamine.</summary>
Partial Friend NotInheritable Class ShareInboxForm
    ' Menüü hävitatakse alles järgmise avamisel: valiku klõps tuleb pärast sulgemist.
    Private openMenu As ContextMenuStrip

    Private Sub WireEvents()
        AddHandler railBar.Chosen, AddressOf RailChosen
        AddHandler searchBox.TextChanged, Sub() RefreshList(keepScroll:=False)
        AddHandler chipsMain.Chosen, Sub(key) ChipChosen(key, folderRow:=True)
        AddHandler chipsExtra.Chosen, Sub(key) ChipChosen(key, folderRow:=False)
        AddHandler entryList.Picked, AddressOf EntryPicked
        AddHandler entryList.Activated, Sub(entry)
                                            EntryPicked(entry)
                                            composer.FocusInput()
                                        End Sub
        AddHandler entryList.MenuRequested, AddressOf ShowEntryMenu
        AddHandler entryList.EmptyActionClicked, Sub() ListActionClicked()
        AddHandler newButton.Click, Sub() NewClicked()
        AddHandler emptyView.ActionClicked, Sub() NewClicked()
        Dim minimized = False
        AddHandler Resize, Sub()
                               ' Põimitud vaade: põhiakna minimeerimisel jääb vaate laius tühiseks – loendi laiust siis ei muudeta.
                               If WindowState = FormWindowState.Minimized OrElse (hostForm IsNot Nothing AndAlso (WindowMinimized OrElse ClientSize.Width < LogicalToDeviceUnits(400))) Then
                                   minimized = True
                                   Return
                               End If
                               SetListWidth(listColumn.Width)
                               ' Taastatud aknas on avatud vestlus jälle näha; aktiveerimine võib tulla enne taastamist.
                               If minimized AndAlso IsHandleCreated Then BeginInvoke(New MethodInvoker(AddressOf MarkVisibleRead))
                               minimized = False
                           End Sub
        AddHandler tabBar.Chosen, AddressOf ShowTab

        AddHandler statePill.Click, Sub() ShowStateMenu(statePill, New Point(0, statePill.Height))
        AddHandler openThreadButton.Click, Sub()
                                               Dim messages = PaneMessages()
                                               OpenInConversation(If(messages.LastOrDefault(Function(m) Not m.Archived), messages.LastOrDefault()))
                                           End Sub
        AddHandler doneButton.Click, Async Sub() Await MarkDoneAsync(CurrentSuggestion())
        AddHandler openButton.Click, Sub() OpenInProgram(LatestBendShare())
        AddHandler moreButton.Click, Sub() ShowMoreMenu()

        timeline.FetchFile = AddressOf FetchChatFileAsync
        AddHandler timeline.FileOpened, Async Sub(item, file) Await OpenChatFileAsync(item, file)
        AddHandler timeline.BendOpenClicked, Sub(item) OpenInProgram(ShareOf(item))
        AddHandler timeline.BendDataClicked, Sub(item) ShowBendOf(item)
        AddHandler timeline.ReplyClicked, Sub(item) StartReply(item)
        AddHandler timeline.ReactClicked, Sub(item, location) PickReaction(item, location)
        AddHandler timeline.ReactionToggled, Async Sub(item, emoji) Await ReactAsync(item, If(MyReaction(item) = emoji, "", emoji))
        AddHandler timeline.MenuRequested, AddressOf ShowMessageMenu
        AddHandler timeline.StateClicked, Sub(item, location) ShowStateMenu(timeline, location, item)
        AddHandler timeline.LinkClicked, AddressOf OpenLink
        AddHandler timeline.TextCopied, Sub(item) Notice(ChatStyle.T("Sõnumi tekst on kopeeritud."))
        AddHandler timeline.TextViewRequested, Sub(item) ShowMessageText(item)
        AddHandler timeline.NeedBend, AddressOf FetchBend

        AddHandler composer.SendRequested, Async Sub() Await SendMessageAsync()
        AddHandler composer.AttachRequested, Sub() PickFiles()
        AddHandler composer.DrawingRequested, Async Sub() Await AskDrawingAsync(Nothing)
        AddHandler composer.Typing, Sub() SendTyping()
        AddHandler composer.ContentChanged, Sub() NoteAnchor()
        AddHandler composer.FileClicked, AddressOf PreviewLocal
        AddHandler composer.AddedCleared, Sub() ClearAdded()

        AddHandler threadList.Picked, AddressOf ThreadPicked
        AddHandler fileList.Picked, Sub() ShowSelectedFile()
        AddHandler fileList.Activated, Async Sub() Await OpenSelectedFileAsync()
        AddHandler fileList.MenuRequested, AddressOf ShowFileMenu
        AddHandler openOriginalButton.Click, Async Sub() Await OpenSelectedFileAsync()
        AddHandler saveFileButton.Click, Async Sub() Await SaveSelectedFileAsync()
        AddHandler showInChatButton.Click, Sub() ShowSelectedFileInChat()
        AddHandler bendView.OpenClicked, Sub() OpenInProgram(CurrentBend())
        AddHandler bendView.ReplyClicked, Async Sub()
                                              If bendIndex >= 0 AndAlso bendIndex < bendItems.Count Then Await ReplyWithFilesAsync(bendItems(bendIndex))
                                          End Sub
        AddHandler bendView.StepClicked, AddressOf StepBend

        ' Vestluse peale lohistatud failid lähevad sõnumi manuseks, mujale lohistatud joonis avab joonisega küsimuse.
        If chatAllowed Then
            ' 1.18.0: vestlusesse saab lohistada mis tahes faili ja kausta (kaust pakitakse ZIP-iks).
            FileDrop.Enable(chatPage, Array.Empty(Of String)(), Async Sub(files) Await composer.AddDroppedAsync(files), folders:=True, anyFile:=True)
            FileDrop.Enable(Me, Array.Empty(Of String)(), Async Sub(files) Await DroppedOutsideAsync(files), folders:=True, anyFile:=True)
        End If
    End Sub

    ' ---- loendi valikud ----

    Private Sub EntryPicked(entry As ChatEntry)
        Dim conversation = TryCast(entry.Tag, ChatConversation)
        Dim thread = TryCast(entry.Tag, ChatThread)
        Dim suggestion = TryCast(entry.Tag, NasShare.ShareMessage)
        If conversation IsNot Nothing Then
            OpenConversation(conversation, focusInput:=False)
        ElseIf thread IsNot Nothing Then
            OpenThread(thread)
        ElseIf suggestion IsNot Nothing Then
            OpenSuggestion(suggestion)
        End If
    End Sub

    Private Sub ListActionClicked()
        If live AndAlso Not loadedOnce Then
            RunReload()
        ElseIf searchBox.Text <> "" Then
            searchBox.Clear()
        Else
            NewClicked()
        End If
    End Sub

    ''' <summary>"+" nupp: joonise vaates joonisega küsimus, avatud kanalil uus arutelu, muidu uus sõnum.</summary>
    Private Async Sub NewClicked()
        If Not chatAllowed OrElse view = RailView.Suggestions Then Return
        If view = RailView.Drawings Then
            Await AskDrawingAsync(Nothing)
            Return
        End If
        If OpenChannel() IsNot Nothing Then
            ShowTab("chat")
            composer.StartTopic()
            Return
        End If
        Dim chosen = PickRecipients(Nothing)
        If chosen Is Nothing OrElse chosen.Count = 0 Then Return
        Dim fromMail = view <> RailView.Chats
        If fromMail Then SelectView(RailView.Chats)
        OpenConversation(board.Draft(chosen))
        ' Postkasti vaatest alustatud sõnum on alati uus teema.
        If fromMail Then composer.StartTopic()
        composer.FocusSubject()
    End Sub

    ''' <summary>Saajate valik; senised osalejad jäävad (neid ei saa eemaldada). Nothing = loobus.</summary>
    Private Function PickRecipients(existing As IEnumerable(Of String)) As List(Of String)
        Dim others = people.Where(Function(p) ChatBoard.Fold(p.Email) <> ChatBoard.Fold(myEmail)).ToList()
        Dim kept = If(existing, Enumerable.Empty(Of String)()).ToList()
        Using dialog As New ShareRecipientsForm(others, kept, kept)
            If dialog.ShowDialog(Me) <> DialogResult.OK Then Return Nothing
            Return dialog.Recipients()
        End Using
    End Function

    ' ---- saatmine ----

    Private Async Function SendMessageAsync() As Task
        If sending OrElse composer.IsBusy OrElse composer.IsClosed OrElse
           (paneMode <> PaneKind.Conversation AndAlso paneMode <> PaneKind.Thread) Then Return
        Dim text = composer.MessageText.Trim()
        Dim files = composer.Attachments.ToList()
        If text = "" AndAlso files.Count = 0 Then
            composer.FocusInput()
            Return
        End If
        If ChatBoard.ByteLength(text) > ChatBoard.TextByteLimit Then
            composer.SetStatus(ChatStyle.T("Sõnum on liiga pikk (kuni 8000 baiti). Lühenda teksti või lisa see failina."), True)
            Return
        End If
        If NasAccount.Operators.Count > 0 AndAlso NasAccount.CurrentOperator = "" Then
            composer.ChooseOperator()
            composer.SetStatus(ChatStyle.T("Vali oma nimi (Sinu nimi)."), True)
            Return
        End If

        Dim messages = PaneMessages()
        Dim conversation = ConversationFor(messages)
        Dim replyItem = composer.Reply
        If replyItem Is Nothing AndAlso paneMode = PaneKind.Thread Then replyItem = messages.LastOrDefault()
        Dim subject = If(composer.NewTopic, ChatBoard.CutBytes(composer.Subject, ChatBoard.TitleByteLimit), Nothing)
        ' Vastus teemasse, mis oli viimane kirjutama hakates (vahepeal saabunud teemasse mitte).
        If replyItem Is Nothing AndAlso subject Is Nothing AndAlso anchorId <> "" Then replyItem = messages.FirstOrDefault(Function(m) m.Id = anchorId)
        Dim plan = board.PlanReply(conversation, replyItem, subject)
        Dim title = If(plan.Title, "")
        ' Uus teema ilma pealkirjata, aga failiga: pealkirjaks faili nimi.
        If title = "" AndAlso If(plan.ReplyTo, "") = "" AndAlso files.Count > 0 Then title = ChatBoard.BaseName(IO.Path.GetFileName(files(0)))
        Dim toEmail = If(plan.ToEmail, "")
        Dim replyTo = If(plan.ReplyTo, "")
        Dim recipients = ActiveRecipients(plan.Recipients)
        If extraRecipients.Count > 0 AndAlso conversation.Kind <> ChatKind.Channel Then
            recipients = ActiveRecipients(conversation.Members.Concat(extraRecipients).ToList())
            toEmail = ""
            If replyTo = "" AndAlso subject Is Nothing Then replyTo = If(messages.LastOrDefault()?.Id, "")
        End If
        ' 1.17.0: otsesõnum ühele saaja konto töötajale ("Kellele"); rühmas ja kanalil seda ei ole.
        Dim toOperator = If(conversation.Kind = ChatKind.Direct AndAlso recipients Is Nothing, composer.TargetOperator, "")
        ' Vestlusaknast saadetud tekst on tavasõnum (vanem NAS ja programm ei näita "Ava programmis").
        Dim job As New JsonObject From {{"plain", True}, {"kind", "drawing"}}

        Dim savedKey = DraftKey()
        ' Kordussaatmise võrdlus mustandi järgi (automaatne vastus võib vahepeal uuemale sõnumile liikuda).
        Dim explicitReply = If(composer.Reply Is Nothing OrElse composer.Reply.Id = autoReplyId, "", composer.Reply.Id)
        Dim signature = String.Join(vbNullChar, {text, If(subject, ""), explicitReply, anchorId,
                                                 String.Join("|", files.Select(Function(f) NasShare.FileStamp(f))), String.Join(",", extraRecipients), toOperator})
        SaveDraft()
        sending = True
        composer.SetBusy(True, ChatStyle.T("Saadan sõnumit…"))
        Dim sentId As String = Nothing
        Try
            Dim progress As IProgress(Of String) = New Progress(Of String)(Sub(status)
                                                                              If Not IsDisposed AndAlso composer.IsBusy Then composer.SetStatus(status)
                                                                          End Sub)
            If recipients IsNot Nothing Then
                ' Värske kasutajate loend: vahepeal eemaldatud konto ei tohi jääda rühma saajaks.
                people = Await NasShare.SharePeopleAsync()
                recipients = ActiveRecipients(recipients)
                If recipients Is Nothing Then Throw New IOException(ChatStyle.T("Rühmas pole enam teisi aktiivseid kasutajaid."))
            End If
            sentId = Await NasShare.ShareSendAsync(toEmail, ChatBoard.CutBytes(title, ChatBoard.TitleByteLimit), text, job, files, False, replyTo,
                                                   Nothing, progress, If(plan.Topic, ""), recipients, sendId:=PendingSendId(savedKey, signature),
                                                   toOperator:=toOperator)
        Catch ex As Exception When IsExpected(ex)
            If IsDisposed Then
                ReportLostSend(conversation.Title, ex.Message)
                Return
            End If
            composer.SetBusy(False)
            Dim problem = ChatStyle.T("Saatmine ebaõnnestus:") & " " & ex.Message
            ' Kui kasutaja avas vahepeal teise vestluse, on veateade selle vestluse nimega, mitte teise kirjutamisriba all.
            If DraftKey() = savedKey Then composer.SetStatus(problem, True) Else Notice(conversation.Title & " · " & problem, True)
            Return
        Finally
            sending = False
        End Try
        ' Mustand kustub ka siis, kui aken saatmise ajal suleti.
        Drafts.Remove(savedKey)
        PendingSends.Remove(savedKey)
        ChatComposer.DeletePasted(files)
        If IsDisposed Then Return
        Diagnostics.EventInfo("Sõnum saadetud", conversation.Title)
        composer.SetBusy(False)
        Dim stayed = DraftKey() = savedKey
        If stayed Then
            extraRecipients.Clear()
            UpdateAddedBar()
            composer.Clear()
        End If
        Await ReloadAsync()
        If IsDisposed OrElse Not stayed OrElse DraftKey() <> savedKey Then Return
        FollowSent(sentId)
        If paneMode = PaneKind.Thread Then LoadDraft()
    End Function

    ''' <summary>Aken suleti saatmise ajal ja saatmine ei õnnestunud: viga ei tohi jääda märkamata (tekst ja failid jäävad mustandisse).</summary>
    Private Sub ReportLostSend(title As String, problem As String)
        ' Kasutaja on vahepeal vahetunud: eelmise kasutaja vestluse nime ei näidata.
        If Not String.Equals(NasAccount.UserKey, myEmail, StringComparison.OrdinalIgnoreCase) Then Return
        UiMessage.Show(title & vbCrLf & ChatStyle.T("Saatmine ebaõnnestus:") & " " & problem & vbCrLf & vbCrLf &
                       ChatStyle.T("Tekst ja failid jäid vestluse mustandisse."), ChatStyle.T("Vestlused"),
                       MessageBoxButtons.OK, MessageBoxIcon.Warning)
    End Sub

    ''' <summary>Sama mustandi kordussaatmine (ühendus katkes) kasutab sama tunnust: NAS ei tee topeltsõnumit.</summary>
    Private Shared Function PendingSendId(key As String, signature As String) As String
        Dim pending As (Signature As String, Id As String) = Nothing
        If PendingSends.TryGetValue(key, pending) AndAlso pending.Signature = signature Then Return pending.Id
        Dim id = NasShare.NewSendId()
        PendingSends(key) = (signature, id)
        Return id
    End Function

    ''' <summary>Praegune valik: pärast pikka ootamist ei viida kasutajat tagasi, kui ta on vahepeal midagi muud avanud.</summary>
    Private Function SelectionStamp() As String
        Return String.Join("|", view.ToString(), paneMode.ToString(), paneKey, paneThread, paneSuggestion)
    End Function

    ''' <summary>Joonis (ka märgitud eelvaade); pelgalt tekst või muud failid mitte.</summary>
    Private Shared Function HasDrawing(message As NasShare.ShareMessage) As Boolean
        Return message.Files.Any(Function(f) f.IsPreview OrElse
            BendCheckForm.DrawingExtensions.Contains(Path.GetExtension(f.FileName), StringComparer.OrdinalIgnoreCase))
    End Function

    ''' <summary>Rühma saajad ilma eemaldatud kontodeta; Nothing, kui sõnum pole rühmale.</summary>
    Private Function ActiveRecipients(list As IEnumerable(Of String)) As List(Of String)
        If list Is Nothing Then Return Nothing
        Dim result = list.Where(Function(r) r <> "" AndAlso ChatBoard.Fold(r) <> ChatBoard.Fold(myEmail)).
            Distinct(ChatBoard.Addresses).ToList()
        If people.Count > 0 Then
            result = result.Where(Function(r) people.Any(Function(p) ChatBoard.Fold(p.Email) = ChatBoard.Fold(r))).ToList()
        End If
        Return If(result.Count = 0, Nothing, result)
    End Function

    ''' <summary>Pärast saatmist: kui sõnum läks teise vestlusse (nt rühmaks muutunud), ava see.</summary>
    Private Sub FollowSent(id As String)
        Dim sent = chatItems.FirstOrDefault(Function(m) m.Id = id)
        If sent Is Nothing Then Return
        Dim key = board.KeyOf(sent)
        If paneMode = PaneKind.Conversation AndAlso key <> paneKey Then
            Dim found = board.Find(key)
            If found IsNot Nothing Then OpenConversation(found)
        ElseIf paneMode = PaneKind.Thread AndAlso (sent.ThreadId <> paneThread OrElse key <> paneKey) Then
            Dim thread = board.Mail(ChatMailFolder.All, "").FirstOrDefault(Function(t) t.Id = sent.ThreadId AndAlso t.ConversationKey = key)
            If thread IsNot Nothing Then OpenThread(thread)
        End If
    End Sub

    ''' <summary>Avab vestluse, kuhu saadetud sõnum läks.</summary>
    Private Sub OpenSent(id As String)
        Dim sent = chatItems.FirstOrDefault(Function(m) m.Id = id)
        If sent Is Nothing Then Return
        Dim conversation = board.Find(board.KeyOf(sent))
        If conversation Is Nothing Then Return
        If view <> RailView.Chats Then SelectView(RailView.Chats)
        OpenConversation(conversation)
        timeline.ScrollToMessage(id)
    End Sub

    ''' <summary>"kirjutab…" teade NAS-i (kuni kord 3 sekundis).</summary>
    Private Async Sub SendTyping()
        If Not live OrElse NasShare.ChatVersion < 2 OrElse (DateTime.UtcNow - lastTyping).TotalSeconds < 3 Then Return
        If paneMode <> PaneKind.Conversation AndAlso paneMode <> PaneKind.Thread Then Return
        lastTyping = DateTime.UtcNow
        Dim conversation = ConversationFor(PaneMessages())
        Select Case conversation.Kind
            Case ChatKind.Channel
                Await NasShare.ShareTypingAsync(topic:=conversation.TopicId)
            Case ChatKind.Group
                Await NasShare.ShareTypingAsync(members:=conversation.Members)
            Case Else
                Dim other = conversation.Members.FirstOrDefault()
                If other IsNot Nothing AndAlso ChatBoard.Fold(other) <> ChatBoard.Fold(myEmail) Then Await NasShare.ShareTypingAsync(toEmail:=other)
        End Select
    End Sub

    ' Vestluse kõrvale (loend, päis) lohistatud failid: joonised avavad joonisega küsimuse nagu enne; muud failid ja kaustad lähevad
    ' avatud vestluse manuseks. Kui vestlust ei ole avatud, küsib saatmisaken saaja.
    Private Async Function DroppedOutsideAsync(paths As String()) As Task
        Dim drawings = paths.All(Function(item) File.Exists(item) AndAlso
            DrawingAttachmentForm.Extensions.Contains(IO.Path.GetExtension(item), StringComparer.OrdinalIgnoreCase))
        Dim inPane = paneMode = PaneKind.Conversation OrElse paneMode = PaneKind.Thread
        If Not drawings AndAlso inPane AndAlso composer.Visible AndAlso Not composer.IsClosed Then
            Await composer.AddDroppedAsync(paths)
            composer.FocusInput()
            Return
        End If
        Dim usable = paths.Where(Function(item) File.Exists(item) AndAlso Not ChatBoard.IsBlockedFile(item)).ToArray()
        If usable.Length = 0 Then
            Notice(ChatStyle.T("Ava vestlus ja lohista kaust sinna: kaust pakitakse ZIP-iks."), True)
            Return
        End If
        Await AskDrawingAsync(usable)
    End Function

    ' ---- joonisega küsimus, manustega vastus ja edastamine ----

    ''' <summary>Küsimus joonisega (koha märkimine) saatmisaknas; avatud vestlusel on saaja juba valitud.</summary>
    Private Async Function AskDrawingAsync(paths As String()) As Task
        If Not chatAllowed Then Return
        Dim inPane = paneMode = PaneKind.Conversation OrElse paneMode = PaneKind.Thread
        ' Saatmise ajal on kirjutamisriba manused juba teel: need ei tohi teist korda kaasa minna.
        If inPane AndAlso sending Then
            Notice(ChatStyle.T("Oota, kuni sõnum on saadetud."))
            Return
        End If
        Dim conversation = If(inPane, ConversationFor(PaneMessages()), Nothing)
        Dim channel As NasShare.ShareTopic = Nothing
        If conversation IsNot Nothing AndAlso conversation.Kind = ChatKind.Channel Then
            channel = topics.FirstOrDefault(Function(t) t.Id = conversation.TopicId)
            If channel IsNot Nothing AndAlso channel.Closed Then
                Notice(ChatStyle.T("Kanal on kirjutamiseks suletud."), True)
                Return
            End If
        End If
        Dim savedKey = DraftKey()
        ' Pooleli sõnumi manused lähevad küsimusega kaasa (ka lohistamisel), muidu kustuks need pärast saatmist.
        Dim attached = If(inPane, composer.Attachments.ToList(), New List(Of String))
        If paths IsNot Nothing Then attached.AddRange(paths.Where(Function(p) Not attached.Contains(p, StringComparer.OrdinalIgnoreCase)))
        ' Vastates (või teema vaates) on joonisega küsimus sama teema vastus, mitte uus teema.
        Dim replyShare As NasShare.ShareMessage = Nothing
        If inPane AndAlso Not composer.NewTopic Then
            Dim target = composer.Reply
            If target Is Nothing AndAlso paneMode = PaneKind.Thread Then target = PaneMessages().LastOrDefault()
            Dim listed = If(target Is Nothing, Nothing, ShareOf(target))
            If listed IsNot Nothing Then
                Dim selected = SelectionStamp()
                Try
                    replyShare = Await NasShare.ShareGetAsync(listed.Id)
                Catch ex As Exception When IsExpected(ex)
                    If Not IsDisposed Then Notice(ChatStyle.T("NAS ei vastanud:") & " " & ex.Message, True)
                    Return
                End Try
                If IsDisposed OrElse sending OrElse SelectionStamp() <> selected Then Return
                fullMessages(replyShare.Id) = replyShare
            End If
        End If
        Dim sentId As String, sentTo As String
        Dim unsent As New List(Of String)
        Dim addedSent As Boolean
        Using dialog As New ShareSendForm("", Nothing, Nothing, replyShare, reuseFiles:=False, drawingQuestion:=True, topic:=channel)
            If conversation IsNot Nothing AndAlso conversation.Kind <> ChatKind.Channel Then
                dialog.PresetTarget(conversation.Members.Concat(extraRecipients).ToList())
            End If
            If inPane Then dialog.PresetText(composer.MessageText, If(composer.NewTopic, composer.Subject, ""))
            dialog.AddFiles(attached.ToArray())
            If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
            sentId = dialog.SentId
            sentTo = dialog.SentTo
            If inPane Then
                unsent = composer.Attachments.Where(Function(p) Not dialog.Carries(p)).ToList()
                ChatComposer.DeletePasted(composer.Attachments.Where(Function(p) dialog.Carries(p)).ToList())
                ' "Lisa osalejaid…" valik läks selle sõnumiga kaasa.
                addedSent = extraRecipients.Count > 0 AndAlso
                    extraRecipients.All(Function(item) dialog.SentRecipients.Contains(item, ChatBoard.Addresses))
            End If
        End Using
        If inPane AndAlso DraftKey() = savedKey Then
            If addedSent Then
                extraRecipients.Clear()
                UpdateAddedBar()
            End If
            ClearSentDraft(savedKey, unsent)
        End If
        Dim selection = SelectionStamp()
        Await ReloadAsync()
        If IsDisposed Then Return
        If SelectionStamp() = selection Then OpenSent(sentId)
        Notice(ChatStyle.T("Saadetud:") & " " & sentTo)
    End Function

    ''' <summary>Saatmisaknast saadetud mustand kustub; kaasa läinud mitte olnud failid jäävad manustesse.</summary>
    Private Sub ClearSentDraft(key As String, unsent As List(Of String))
        composer.Clear()
        Drafts.Remove(key)
        If unsent.Count > 0 Then composer.AddFiles(unsent)
        SaveDraft()
        If unsent.Count > 0 Then composer.SetStatus(ChatStyle.T("Saatmata jäänud failid on manustes alles."), True)
    End Sub

    ''' <summary>Vastus sama seadistuse ja joonisega (nagu seni "Vasta"): joonise saab enne saatmist üle märkida.</summary>
    Private Async Function ReplyWithFilesAsync(item As ChatItem) As Task
        Dim listed = ShareOf(item)
        If listed Is Nothing OrElse Not chatAllowed Then Return
        Dim selection = SelectionStamp()
        Dim savedKey = DraftKey()
        Try
            Dim full = Await NasShare.ShareGetAsync(listed.Id)
            ' Kasutaja avas vahepeal midagi muud: teise vestluse teksti ei tohi vastusesse võtta.
            If IsDisposed OrElse SelectionStamp() <> selection Then Return
            fullMessages(full.Id) = full
            Dim channel = topics.FirstOrDefault(Function(t) t.Id = full.Topic)
            If channel IsNot Nothing AndAlso channel.Closed Then
                Notice(ChatStyle.T("Kanal on kirjutamiseks suletud."), True)
                Return
            End If
            Dim names = full.Files.Where(Function(f) Not f.IsPreview).Select(Function(f) f.FileName).ToList()
            Dim carried = savedKey <> "" AndAlso composer.HasContent
            Dim sentId As String
            Dim unsent As New List(Of String)
            Using dialog As New ShareSendForm(full.Title, If(full.Job, New JsonObject()), names, full, reuseFiles:=full.Files.Count > 0, topic:=channel)
                If carried Then
                    dialog.PresetText(composer.MessageText)
                    dialog.AddFiles(composer.Attachments.ToArray())
                End If
                If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
                sentId = dialog.SentId
                If carried Then
                    unsent = composer.Attachments.Where(Function(p) Not dialog.Carries(p)).ToList()
                    ChatComposer.DeletePasted(composer.Attachments.Where(Function(p) dialog.Carries(p)).ToList())
                End If
            End Using
            If carried AndAlso DraftKey() = savedKey Then ClearSentDraft(savedKey, unsent)
            selection = SelectionStamp()
            Await ReloadAsync()
            If Not IsDisposed AndAlso SelectionStamp() = selection Then OpenSent(sentId)
        Catch ex As Exception When IsExpected(ex)
            If Not IsDisposed Then Notice(ChatStyle.T("NAS ei vastanud:") & " " & ex.Message, True)
        End Try
    End Function

    Private Async Function ForwardAsync(item As ChatItem, channel As NasShare.ShareTopic) As Task
        Dim listed = ShareOf(item)
        If listed Is Nothing OrElse Not chatAllowed Then Return
        If channel IsNot Nothing AndAlso NasShare.ChatVersion < 2 AndAlso HasDrawing(listed) Then
            UiMessage.Show(Me, "Vana NAS-i veebipakett ei saa joonist kanalile edastada. Uuenda NAS-i pakett või edasta joonis inimesele.",
                           "Edasta", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Dim selection = SelectionStamp()
        Try
            Dim full = Await NasShare.ShareGetAsync(listed.Id)
            If IsDisposed OrElse SelectionStamp() <> selection Then Return
            fullMessages(full.Id) = full
            Dim names = full.Files.Where(Function(f) Not f.IsPreview).Select(Function(f) f.FileName).ToList()
            Dim sentId As String, sentTo As String
            Using dialog As New ShareSendForm(full.Title, If(full.Job, New JsonObject()), names, Nothing, reuseFiles:=names.Count > 0,
                                              topic:=channel, forwardFrom:=full)
                If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
                sentId = dialog.SentId
                sentTo = dialog.SentTo
            End Using
            selection = SelectionStamp()
            Await ReloadAsync()
            If IsDisposed Then Return
            If SelectionStamp() = selection Then OpenSent(sentId)
            Notice(ChatStyle.T("Saadetud:") & " " & sentTo)
        Catch ex As Exception When IsExpected(ex)
            If Not IsDisposed Then Notice(ChatStyle.T("NAS ei vastanud:") & " " & ex.Message, True)
        End Try
    End Function

    ' ---- menüüd ----

    Private Function NewMenu() As ContextMenuStrip
        openMenu?.Dispose()
        openMenu = New ContextMenuStrip With {.Font = Font}
        Return openMenu
    End Function

    Private Shared Function AddItem(menu As ToolStripDropDown, text As String, action As Action) As ToolStripMenuItem
        Dim entry As New ToolStripMenuItem(ChatStyle.T(text), Nothing, Sub() action())
        menu.Items.Add(entry)
        Return entry
    End Function

    Private Shared Sub AddSeparator(menu As ToolStripDropDown)
        If menu.Items.Count > 0 AndAlso Not TypeOf menu.Items(menu.Items.Count - 1) Is ToolStripSeparator Then menu.Items.Add(New ToolStripSeparator())
    End Sub

    Private Sub ShowMoreMenu()
        Dim menu = NewMenu()
        Select Case paneMode
            Case PaneKind.Conversation : FillConversationMenu(menu, ConversationFor(PaneMessages()))
            Case PaneKind.Thread : FillThreadMenu(menu, PaneMessages())
            Case PaneKind.Suggestion : FillSuggestionMenu(menu, CurrentSuggestion())
        End Select
        If menu.Items.Count > 0 Then menu.Show(moreButton, New Point(moreButton.Width, moreButton.Height), ToolStripDropDownDirection.BelowLeft)
    End Sub

    Private Sub ShowEntryMenu(entry As ChatEntry, location As Point)
        If entryList.Checking Then
            entryList.SetChecked(entry.Id, True)
            Return
        End If
        Dim menu = NewMenu()
        Dim conversation = TryCast(entry.Tag, ChatConversation)
        Dim thread = TryCast(entry.Tag, ChatThread)
        Dim suggestion = TryCast(entry.Tag, NasShare.ShareMessage)
        If conversation IsNot Nothing Then
            FillConversationMenu(menu, conversation)
        ElseIf thread IsNot Nothing Then
            FillThreadMenu(menu, chatItems.Where(Function(m) m.ThreadId = thread.Id AndAlso board.KeyOf(m) = thread.ConversationKey).
                           OrderBy(Function(m) m.Sent).ToList())
        ElseIf suggestion IsNot Nothing Then
            FillSuggestionMenu(menu, suggestion)
        End If
        If menu.Items.Count > 0 AndAlso entry.Checkable Then
            AddSeparator(menu)
            AddItem(menu, "Vali mitu…", Sub()
                                            entryList.Checking = True
                                            entryList.SetChecked(entry.Id, True)
                                            entryList.Focus()
                                        End Sub)
        End If
        If menu.Items.Count > 0 Then menu.Show(entryList, location)
    End Sub

    Private Function IsSelfNotes(conversation As ChatConversation) As Boolean
        Return conversation.Kind = ChatKind.Direct AndAlso ChatBoard.Fold(If(conversation.Members.FirstOrDefault(), myEmail)) = ChatBoard.Fold(myEmail)
    End Function

    Private Sub FillConversationMenu(menu As ContextMenuStrip, conversation As ChatConversation)
        Dim key = conversation.Key
        Dim messages = If(board.Find(key)?.Messages.ToList(), New List(Of ChatItem))
        If NasShare.ChatVersion >= 2 AndAlso chatAllowed Then
            Dim pinned = conversation.Pinned, muted = conversation.Muted
            AddItem(menu, If(pinned, "Eemalda kinnitus", "Kinnita vestlus"), Async Sub() Await SavePreferenceAsync(key, pinned:=Not pinned))
            AddItem(menu, If(muted, "Lõpeta vaigistus", "Vaigista vestlus"), Async Sub() Await SavePreferenceAsync(key, muted:=Not muted))
        End If
        If conversation.Kind <> ChatKind.Channel AndAlso Not IsSelfNotes(conversation) AndAlso chatAllowed Then
            AddItem(menu, "Lisa osalejaid…", Sub() AddParticipants(conversation))
        End If
        If messages.Any(Function(m) board.IsUnread(m)) Then AddItem(menu, "Märgi loetuks", Async Sub() Await MarkReadAsync(messages))
        If messages.Count > 0 Then
            AddSeparator(menu)
            Dim name = ConversationName(conversation)
            AddItem(menu, "Arhiveeri vestlus", Async Sub() Await ArchiveAsync(messages, True, name, closePane:=True))
            AddItem(menu, "Kustuta vestlus…", Async Sub() Await DeleteConversationAsync(conversation))
        End If
    End Sub

    Private Sub AddParticipants(conversation As ChatConversation)
        If paneMode <> PaneKind.Conversation OrElse paneKey <> conversation.Key Then
            If view <> RailView.Chats Then SelectView(RailView.Chats)
            OpenConversation(conversation, focusInput:=False)
        End If
        Dim members = conversation.Members.Where(Function(m) ChatBoard.Fold(m) <> ChatBoard.Fold(myEmail)).ToList()
        Dim chosen = PickRecipients(members)
        If chosen Is Nothing Then Return
        extraRecipients.Clear()
        extraRecipients.AddRange(chosen.Where(Function(c) Not members.Any(Function(m) ChatBoard.Fold(m) = ChatBoard.Fold(c))))
        ShowTab("chat")
        UpdateAddedBar()
        SaveDraft()
        If extraRecipients.Count > 0 Then composer.FocusInput()
    End Sub

    ''' <summary>"Lisa osalejaid…" valik kirjutamisriba kohal (kuni saatmiseni või eemaldamiseni).</summary>
    Private Sub UpdateAddedBar()
        composer.SetAdded(String.Join(", ", extraRecipients.Select(Function(item) board.PersonName(item))))
    End Sub

    Private Sub ClearAdded()
        extraRecipients.Clear()
        Dim draft As ChatDraft = Nothing
        If Drafts.TryGetValue(DraftKey(), draft) Then draft.Added.Clear()
        UpdateAddedBar()
        SaveDraft()
        composer.FocusInput()
    End Sub

    Private Sub FillThreadMenu(menu As ContextMenuStrip, messages As List(Of ChatItem))
        If messages.Count = 0 Then Return
        Dim latest = messages.Last()
        Dim name = messages.Select(Function(m) m.Title).LastOrDefault(Function(t) t <> "")
        If name Is Nothing Then name = ChatBoard.FirstLine(messages(0).Text)
        AddItem(menu, "Ava vestluses", Sub() OpenInConversation(If(messages.LastOrDefault(Function(m) Not m.Archived), latest)))
        If messages.Any(Function(m) board.IsUnread(m)) Then AddItem(menu, "Märgi loetuks", Async Sub() Await MarkReadAsync(messages))
        Dim archived = messages.All(Function(m) m.Archived)
        Dim affected = messages.Where(Function(m) m.Archived = archived).ToList()
        AddItem(menu, If(archived, "Taasta arhiivist", "Arhiveeri teema"),
                Async Sub() Await ArchiveAsync(affected, Not archived, name, closePane:=view = RailView.Mail))
        Dim states As New ToolStripMenuItem(ChatStyle.T("Olek"))
        AddStates(states.DropDown, latest)
        menu.Items.Add(states)
        AddSeparator(menu)
        AddItem(menu, "Kustuta teema…", Async Sub() Await DeleteThreadAsync(messages, name))
    End Sub

    Private Sub FillSuggestionMenu(menu As ContextMenuStrip, message As NasShare.ShareMessage)
        If message Is Nothing Then Return
        ' Arhiveerimist ja kustutamist siin pole: NAS näitab kõiki ettepanekuid; lahendatud märgitakse tehtuks.
        Dim item = NasShare.ToChatItem(message)
        If item.IsBend Then AddItem(menu, "Ava programmis", Sub() OpenInProgram(message))
        If Not message.Done Then AddItem(menu, "Märgi tehtuks…", Async Sub() Await MarkDoneAsync(message))
        AddItem(menu, "Kopeeri sõnum", Sub() CopyMessageText(item))
        AddItem(menu, "Vali tekst…", Sub() ShowMessageText(item))
    End Sub

    Private Sub ShowMessageMenu(item As ChatItem, file As ChatFile, location As Point)
        Dim message = ShareOf(item)
        If message Is Nothing Then Return
        Dim menu = NewMenu()
        Dim suggestion = paneMode = PaneKind.Suggestion
        If file IsNot Nothing Then
            Dim attachment = message.Files.FirstOrDefault(Function(f) f.Index = file.Index)
            If attachment IsNot Nothing Then
                If CanPreview(attachment.FileName) Then AddItem(menu, "Ava…", Async Sub() Await OpenAttachmentAsync(message, attachment))
                AddItem(menu, "Salvesta…", Async Sub() Await SaveAttachmentAsync(message, attachment))
                AddSeparator(menu)
            End If
        End If
        If Not suggestion AndAlso Not composer.IsClosed Then AddItem(menu, "Vasta", Sub() StartReply(item))
        If timeline.CanReact Then
            AddItem(menu, "Reageeri…", Sub() PickReaction(item, location))
            AddItem(menu, If(item.Starred, "Eemalda tärn", "Lisa tärn"), Async Sub() Await ToggleStarAsync(item))
        End If
        AddItem(menu, "Kopeeri sõnum", Sub() CopyMessageText(item))
        If ChatTimeline.MessageText(item) <> "" Then AddItem(menu, "Vali tekst…", Sub() ShowMessageText(item))
        If item.IsBend Then AddItem(menu, "Ava programmis", Sub() OpenInProgram(message))
        If suggestion Then
            If Not message.Done Then AddItem(menu, "Märgi tehtuks…", Async Sub() Await MarkDoneAsync(message))
        ElseIf chatAllowed Then
            AddSeparator(menu)
            If Not composer.IsClosed Then AddItem(menu, "Vasta manustega…", Async Sub() Await ReplyWithFilesAsync(item))
            AddItem(menu, "Edasta…", Async Sub() Await ForwardAsync(item, Nothing))
            Dim openTopics = topics.Where(Function(t) Not t.Closed).ToList()
            If openTopics.Count > 0 Then
                Dim forward As New ToolStripMenuItem(ChatStyle.T("Edasta kanalile"))
                For Each topic In openTopics.OrderBy(Function(t) TopicPath(t), StringComparer.CurrentCultureIgnoreCase)
                    Dim chosen = topic
                    forward.DropDownItems.Add(New ToolStripMenuItem(TopicPath(chosen).Replace("&", "&&"), Nothing,
                                                                    Async Sub() Await ForwardAsync(item, chosen)))
                Next
                menu.Items.Add(forward)
            End If
            AddSeparator(menu)
            AddItem(menu, "Kustuta sõnum…", Async Sub() Await DeleteMessageAsync(item))
        End If
        menu.Show(timeline, location)
    End Sub

    Private Sub ShowFileMenu(entry As ChatEntry, location As Point)
        fileList.SelectedId = entry.Id
        ShowSelectedFile()
        Dim chosen = SelectedFile()
        If chosen.File Is Nothing Then Return
        Dim menu = NewMenu()
        If CanPreview(chosen.File.FileName) Then AddItem(menu, "Ava originaal…", Async Sub() Await OpenSelectedFileAsync())
        AddItem(menu, "Salvesta…", Async Sub() Await SaveSelectedFileAsync())
        AddItem(menu, "Näita vestluses", Sub() ShowSelectedFileInChat())
        menu.Show(fileList, location)
    End Sub

    ' ---- olek, reaktsioonid, tärnid ja eelistused ----

    ''' <param name="target">Sõnum, mille vestluse olek muutub (vaikimisi paani viimane).</param>
    Private Sub ShowStateMenu(anchor As Control, location As Point, Optional target As ChatItem = Nothing)
        If paneMode = PaneKind.Empty OrElse paneMode = PaneKind.Suggestion Then Return
        Dim item = If(target, PaneMessages().LastOrDefault())
        If item Is Nothing Then Return
        Dim menu = NewMenu()
        AddStates(menu, item)
        menu.Show(anchor, location)
    End Sub

    Private Sub AddStates(menu As ToolStripDropDown, item As ChatItem)
        For Each state In {"waiting", "active", "solved"}
            Dim value = state
            Dim entry As New ToolStripMenuItem(ChatStyle.StateName(value), Nothing, Async Sub() Await SetStateAsync(item, value)) With {
                .Checked = item.State = value}
            menu.Items.Add(entry)
        Next
    End Sub

    Private Async Function SetStateAsync(item As ChatItem, state As String) As Task
        If item Is Nothing OrElse item.State = state Then Return
        Try
            Await NasShare.ShareSetStateAsync(item.Id, state)
            If IsDisposed Then Return
            For Each message In allMessages.Where(Function(m) ThreadOf(m) = item.ThreadId)
                message.State = state
                message.StateBy = NasAccount.UserName
            Next
            AfterLocalChange()
            Notice(ChatStyle.T("Olek:") & " " & ChatStyle.StateName(state))
            Await ReloadAsync()
        Catch ex As Exception When IsExpected(ex)
            If Not IsDisposed Then Notice(ChatStyle.T("Olekut ei saanud muuta:") & " " & ex.Message, True)
        End Try
    End Function

    Private Shared Function MyReaction(item As ChatItem) As String
        Return If(item.Reactions.FirstOrDefault(Function(r) r.Mine)?.Emoji, "")
    End Function

    Private Sub PickReaction(item As ChatItem, location As Point)
        If Not timeline.CanReact Then Return
        Dim current = MyReaction(item)
        ChatPopups.PickReaction(timeline, location, current, Async Sub(value) Await ReactAsync(item, If(value = current, "", value)))
    End Sub

    Private Async Function ReactAsync(item As ChatItem, emoji As String) As Task
        Dim message = ShareOf(item)
        If message Is Nothing OrElse Not timeline.CanReact Then Return
        Try
            Dim updated = Await NasShare.ShareReactAsync(item.Id, emoji)
            If IsDisposed Then Return
            message.Reactions = updated.Reactions
            AfterLocalChange()
        Catch ex As Exception When IsExpected(ex)
            If Not IsDisposed Then Notice(ChatStyle.T("Reaktsiooni ei saanud lisada:") & " " & ex.Message, True)
        End Try
    End Function

    Private Async Function ToggleStarAsync(item As ChatItem) As Task
        Try
            Dim updated = Await NasShare.ShareStarAsync(item.Id, Not item.Starred)
            If IsDisposed Then Return
            prefs = updated
            AfterLocalChange()
        Catch ex As Exception When IsExpected(ex)
            If Not IsDisposed Then Notice(ChatStyle.T("Tärni ei saanud muuta:") & " " & ex.Message, True)
        End Try
    End Function

    Private Async Function SavePreferenceAsync(key As String, Optional pinned As Boolean? = Nothing, Optional muted As Boolean? = Nothing) As Task
        Try
            Dim updated = Await NasShare.SharePrefsSaveAsync(key, pinned, muted)
            If IsDisposed Then Return
            prefs = updated
            AfterLocalChange()
            RaiseEvent UnreadChanged()
        Catch ex As Exception When IsExpected(ex)
            If Not IsDisposed Then Notice(ChatStyle.T("NAS ei vastanud:") & " " & ex.Message, True)
        End Try
    End Function

    ''' <summary>Kohalik muudatus kohe nähtavaks (NAS-ist laaditakse hiljem üle).</summary>
    Private Sub AfterLocalChange()
        loadedSignature = DataSignature()
        BuildBoard()
        UpdateBadges()
        RefreshList()
        ShowPane(reset:=False)
    End Sub

    ' ---- loetuks, arhiveerimine, kustutamine, tehtuks ----

    Private Async Function MarkReadAsync(items As List(Of ChatItem)) As Task
        Dim unread = items.Where(Function(m) board.IsUnread(m)).ToList()
        If unread.Count = 0 Then Return
        For Each item In unread
            Dim message = ShareOf(item)
            If message IsNot Nothing Then message.IsRead = True
        Next
        AfterLocalChange()
        Try
            Await NasShare.ShareReadAsync(unread.Select(Function(m) m.Id).ToList())
            RaiseEvent UnreadChanged()
        Catch ex As Exception When IsExpected(ex)
            If Not IsDisposed Then Notice(ChatStyle.T("NAS ei vastanud:") & " " & ex.Message, True)
        End Try
    End Function

    ''' <summary>Arhiveerib või taastab sõnumid ükshaaval (NAS arhiveerib sõnumi kaupa).</summary>
    Private Async Function ArchiveAsync(items As List(Of ChatItem), archived As Boolean, name As String, closePane As Boolean) As Task
        If items.Count = 0 Then Return
        Dim count = 0
        Try
            For Each item In items
                count += 1
                If items.Count > 1 Then Notice(ChatStyle.T(If(archived, "Arhiveerin…", "Taastan…")) & " " & count.ToString() & "/" & items.Count.ToString())
                Await NasShare.ShareArchiveAsync(item.Id, archived)
                If IsDisposed Then Return
                Dim message = ShareOf(item)
                If message IsNot Nothing Then message.Archived = archived
            Next
            Notice(ChatStyle.T(If(archived, "Arhiveeritud:", "Taastatud:")) & " " & name &
                   If(archived, " " & ChatStyle.T("(vaata Arhiiv)"), ""))
            If closePane AndAlso archived AndAlso (paneMode = PaneKind.Thread AndAlso items.Any(Function(m) m.ThreadId = paneThread) OrElse
                                                   paneMode = PaneKind.Conversation AndAlso items.Any(Function(m) board.KeyOf(m) = paneKey)) Then
                SaveDraft()
                ClearPane()
            End If
        Catch ex As Exception When IsExpected(ex)
            If IsDisposed Then Return
            Notice(ChatStyle.T(If(archived, "Ei saanud arhiveerida:", "Ei saanud taastada:")) & " " & ex.Message, True)
        End Try
        AfterLocalChange()
        RaiseEvent UnreadChanged()
        Await ReloadAsync()
    End Function

    Private Async Function DeleteMessageAsync(item As ChatItem) As Task
        Dim title = If(item.Title <> "", item.Title, ChatBoard.CutBytes(ChatBoard.FirstLine(item.Text), 80))
        Await DeleteAsync(New List(Of ChatItem) From {item},
            "Kustutan sõnumi '" & title & "' oma postkastist?" & Environment.NewLine &
            "Teise inimese postkastis jääb see alles. Kui tahad sõnumit hiljem näha, vali Arhiveeri.")
    End Function

    Private Async Function DeleteThreadAsync(messages As List(Of ChatItem), name As String) As Task
        Await DeleteAsync(messages, "Kustutan teema oma postkastist?" & Environment.NewLine &
            "«" & name & "» · " & MessageCountText(messages.Count) & Environment.NewLine &
            "Teiste postkastis jääb see alles. Kui tahad sõnumeid hiljem näha, vali Arhiveeri.")
    End Function

    Private Async Function DeleteConversationAsync(conversation As ChatConversation) As Task
        ' Ka arhiveeritud sõnumid: muidu jääks osa vestlusest postkasti alles.
        Dim messages = chatItems.Where(Function(m) board.KeyOf(m) = conversation.Key).ToList()
        Await DeleteAsync(messages, "Kustutan vestluse oma postkastist?" & Environment.NewLine &
            "«" & ConversationName(conversation) & "» · " & MessageCountText(messages.Count) & Environment.NewLine &
            "Teiste postkastis jääb see alles. Kui tahad sõnumeid hiljem näha, vali Arhiveeri.")
    End Function

    Private Shared Function MessageCountText(count As Integer) As String
        Return count.ToString() & " " & ChatStyle.T(If(count = 1, "sõnum", "sõnumit"))
    End Function

    Private Async Function DeleteAsync(items As List(Of ChatItem), question As String, Optional confirmed As Action = Nothing) As Task
        If items.Count = 0 OrElse UiMessage.Show(Me, question, "Kustuta", MessageBoxButtons.YesNo, MessageBoxIcon.Question) <> DialogResult.Yes Then Return
        confirmed?.Invoke()
        Dim count = 0
        Try
            For Each item In items
                count += 1
                If items.Count > 1 Then Notice(ChatStyle.T("Kustutan…") & " " & count.ToString() & "/" & items.Count.ToString())
                Await NasShare.ShareDeleteAsync(item.Id)
                If IsDisposed Then Return
                Dim removed = item.Id
                allMessages.RemoveAll(Function(m) m.Id = removed)
                fullMessages.Remove(removed)
            Next
            Notice("")
        Catch ex As Exception When IsExpected(ex)
            If IsDisposed Then Return
            Notice(ChatStyle.T("Ei saanud kustutada:") & " " & ex.Message, True)
        End Try
        AfterLocalChange()
        RaiseEvent UnreadChanged()
        Await ReloadAsync()
    End Function

    Private Async Function MarkDoneAsync(message As NasShare.ShareMessage) As Task
        If message Is Nothing OrElse message.Done Then Return
        Dim note = ChatNoteDialog.Ask(Me, ChatStyle.T("Märgi tehtuks"), ChatStyle.T("Märkus (nt mis versioonis parandatud):"), ChatStyle.T("Märgi tehtuks"))
        If note Is Nothing Then Return
        Try
            Await NasShare.ShareMarkDoneAsync(message.Id, note)
            If IsDisposed Then Return
            message.Done = True
            message.DoneNote = note
            AfterLocalChange()
            Await ReloadAsync()
        Catch ex As Exception When IsExpected(ex)
            If Not IsDisposed Then Notice(ChatStyle.T("NAS ei vastanud:") & " " & ex.Message, True)
        End Try
    End Function

    ' ---- liikumine ----

    Private Sub StartReply(item As ChatItem)
        If paneMode = PaneKind.Suggestion OrElse composer.IsClosed OrElse composer.IsBusy Then Return
        composer.SetReply(item, pickTarget:=True)
        composer.FocusInput()
    End Sub

    ''' <summary>Postkasti teema vestlusena: kogu jutt, teema sõnum keskele keritud.</summary>
    Private Sub OpenInConversation(item As ChatItem)
        If item Is Nothing Then Return
        Dim conversation = board.Find(board.KeyOf(item))
        If conversation Is Nothing Then
            Notice(ChatStyle.T("Teema on arhiivis. Taasta see, et vestlusena avada."))
            Return
        End If
        SelectView(RailView.Chats)
        OpenConversation(conversation)
        timeline.ScrollToMessage(item.Id)
    End Sub

    Private Sub ShowBendOf(item As ChatItem)
        If Not tabBar.Has("bend") Then Return
        paneTab = "bend"
        tabBar.Selected = "bend"
        ShowTabPage()
        FillBend(item.Id)
    End Sub

    Private Function LatestBendShare() As NasShare.ShareMessage
        If paneMode = PaneKind.Suggestion Then Return CurrentSuggestion()
        Return ShareOf(PaneMessages().LastOrDefault(Function(m) m.IsBend))
    End Function

    ''' <summary>"Ava programmis": peaaken laadib sõnumi joonised ja seadistuse Painutusse.</summary>
    Private Sub OpenInProgram(message As NasShare.ShareMessage)
        If message Is Nothing Then Return
        If OpenRequestedEvent IsNot Nothing Then
            RaiseEvent OpenRequested(message)
        Else
            OpenRequest = message
            DialogResult = DialogResult.OK
            Close()
        End If
    End Sub

    Private Sub CopyMessageText(item As ChatItem)
        If ChatTimeline.CopyMessage(item) Then
            Notice(ChatStyle.T("Sõnumi tekst on kopeeritud."))
        Else
            Notice(ChatStyle.T("Teksti ei saanud kopeerida."), True)
        End If
    End Sub

    ''' <summary>1.20.0 (kasutaja 23.12.2026: vestluse teksti ei saanud kopeerida): sõnumi tekst valitavana, et kopeerida saaks ka
    ''' osa tekstist. Avaneb topeltklõpsuga sõnumil ja menüüst "Vali tekst…".</summary>
    Private Sub ShowMessageText(item As ChatItem)
        If ChatTimeline.MessageText(item) = "" Then Return
        Using window = MessageTextWindow(item)
            window.ShowDialog(OuterWindow)
        End Using
    End Sub

    Private Function MessageTextWindow(item As ChatItem) As Form
        Dim text = ChatTimeline.MessageText(item)
        Dim window As New Form With {.Text = ChatStyle.T("Sõnumi tekst"), .StartPosition = FormStartPosition.CenterParent, .Size = New Size(580, 360),
                                     .MinimumSize = New Size(380, 240), .ShowInTaskbar = False, .MinimizeBox = False, .MaximizeBox = False}
        Try
            AppTheme.Initialize(window)
            Dim box As New TextBox With {.Multiline = True, .ReadOnly = True, .ScrollBars = ScrollBars.Vertical, .Dock = DockStyle.Fill,
                                         .Text = text.Replace(vbCrLf, vbLf).Replace(vbLf, vbCrLf), .AccessibleName = "Sõnumi tekst", .HideSelection = False}
            Dim hint As New Label With {.Text = "Vali hiirega osa tekstist ja vajuta Ctrl+C või kopeeri kõik.", .AutoSize = True, .Tag = "muted", .Margin = New Padding(3, 8, 12, 0)}
            Dim copyAll As New Button With {.Text = "Kopeeri kõik", .AutoSize = True, .Tag = "primary"}
            Dim closeButton As New Button With {.Text = "Sulge", .AutoSize = True, .DialogResult = DialogResult.Cancel}
            Dim bar As New FlowLayoutPanel With {.Dock = DockStyle.Bottom, .AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink,
                                                 .FlowDirection = FlowDirection.RightToLeft, .Padding = New Padding(8, 6, 8, 8)}
            bar.Controls.AddRange({closeButton, copyAll, hint})
            Dim frame As New Panel With {.Dock = DockStyle.Fill, .Padding = New Padding(10, 10, 10, 0)}
            frame.Controls.Add(box)
            window.Controls.Add(frame)
            window.Controls.Add(bar)
            window.CancelButton = closeButton
            AddHandler copyAll.Click, Sub()
                                          CopyMessageText(item)
                                          window.Close()
                                      End Sub
            AddHandler window.Shown, Sub()
                                         box.Focus()
                                         box.SelectAll()
                                     End Sub
            AppTheme.Apply(window, showStatus:=False)
            Return window
        Catch
            window.Dispose()
            Throw
        End Try
    End Function

    Private Sub OpenLink(url As String)
        Dim target As Uri = Nothing
        If Not Uri.TryCreate(url, UriKind.Absolute, target) OrElse
           (target.Scheme <> Uri.UriSchemeHttp AndAlso target.Scheme <> Uri.UriSchemeHttps) Then Return
        Try
            System.Diagnostics.Process.Start(New System.Diagnostics.ProcessStartInfo(target.AbsoluteUri) With {.UseShellExecute = True})
        Catch ex As Exception When TypeOf ex Is System.ComponentModel.Win32Exception OrElse TypeOf ex Is InvalidOperationException
            Notice(ChatStyle.T("Linki ei saanud avada:") & " " & ex.Message, True)
        End Try
    End Sub

    ' ---- failid ----

    Private Function FetchChatFileAsync(item As ChatItem, file As ChatFile) As Task(Of String)
        Dim message = ShareOf(item)
        Dim attachment = message?.Files.FirstOrDefault(Function(f) f.Index = file.Index)
        If attachment Is Nothing Then Return Task.FromException(Of String)(New FileNotFoundException(file.Name))
        Return getPreviewPath(message, attachment)
    End Function

    Private Async Function OpenChatFileAsync(item As ChatItem, file As ChatFile) As Task
        Dim message = ShareOf(item)
        Dim attachment = message?.Files.FirstOrDefault(Function(f) f.Index = file.Index)
        If attachment IsNot Nothing Then Await OpenAttachmentAsync(message, attachment)
    End Function

    ''' <summary>Joonis või pilt avaneb vaatajas, muu fail salvestatakse.</summary>
    Private Async Function OpenAttachmentAsync(message As NasShare.ShareMessage, attachment As NasShare.ShareFile) As Task
        If Not CanPreview(attachment.FileName) Then
            Await SaveAttachmentAsync(message, attachment)
            Return
        End If
        Try
            Notice(ChatStyle.T("Laadin…"))
            Dim local = Await getPreviewPath(message, attachment)
            If IsDisposed Then Return
            Notice("")
            ' Avatud vestluse manusele saab märke teha ja selle vastuseks saata ("kle, siin on probleem, küsi kliendilt").
            Dim item = chatItems.FirstOrDefault(Function(m) m.Id = message.Id)
            Dim marking = item IsNot Nothing AndAlso CanAddMarked AndAlso PaneMessages().Any(Function(m) m.Id = item.Id)
            Using viewer As New DrawingAttachmentForm(local, allowMarking:=marking)
                If marking Then viewer.ConfirmText = "Lisa vestlusesse"
                If viewer.ShowDialog(Me) <> DialogResult.OK OrElse viewer.MarkedFile Is Nothing OrElse Not CanAddMarked Then Return
                StartReply(item)
                AttachMarked(viewer, attachment.FileName, Nothing)
            End Using
        Catch ex As Exception When IsExpected(ex)
            If Not IsDisposed Then Notice(ChatStyle.T("Manust ei saanud laadida:") & " " & ex.Message, True)
        End Try
    End Function

    Private Async Function SaveAttachmentAsync(message As NasShare.ShareMessage, attachment As NasShare.ShareFile) As Task
        Dim target As String
        Using picker As New SaveFileDialog With {.FileName = attachment.FileName, .Title = UiMessage.DialogTitle("Salvesta manus"), .OverwritePrompt = True}
            If picker.ShowDialog(Me) <> DialogResult.OK Then Return
            target = picker.FileName
        End Using
        Try
            Notice(ChatStyle.T("Laadin…"))
            Dim source = Await getPreviewPath(message, attachment)
            File.Copy(source, target, overwrite:=True)
            If Not IsDisposed Then Notice(ChatStyle.T("Salvestatud:") & " " & target)
        Catch ex As Exception When IsExpected(ex)
            If Not IsDisposed Then Notice(ChatStyle.T("Manust ei saanud salvestada:") & " " & ex.Message, True)
        End Try
    End Function

    Private Async Function OpenSelectedFileAsync() As Task
        Dim chosen = SelectedFile()
        If chosen.File IsNot Nothing Then Await OpenAttachmentAsync(chosen.Message, chosen.File)
    End Function

    Private Async Function SaveSelectedFileAsync() As Task
        Dim chosen = SelectedFile()
        If chosen.File IsNot Nothing Then Await SaveAttachmentAsync(chosen.Message, chosen.File)
    End Function

    Private Sub PickFiles()
        Dim patterns = String.Join(";", ChatComposer.DrawingPatterns.Select(Function(extension) "*" & extension))
        Using picker As New OpenFileDialog With {.Multiselect = True, .Title = UiMessage.DialogTitle("Lisa fail vestlusesse"),
            .Filter = UiMessage.DialogFilter("Kõik failid (*.*)|*.*|Joonised, pildid ja mudelid|" & patterns)}
            If picker.ShowDialog(Me) <> DialogResult.OK Then Return
            composer.SetStatus(composer.AddFiles(picker.FileNames), True)
        End Using
        composer.FocusInput()
    End Sub

    ''' <summary>Saatmata manus (klõps failisildil): vaata ja soovi korral märgi probleemi koht.</summary>
    Private Sub PreviewLocal(path As String)
        If Not CanPreview(path) OrElse Not File.Exists(path) Then Return
        Dim marking = CanAddMarked
        Using viewer As New DrawingAttachmentForm(path, allowMarking:=marking)
            If marking Then viewer.ConfirmText = "Lisa märgitud pilt"
            If viewer.ShowDialog(Me) <> DialogResult.OK OrElse viewer.MarkedFile Is Nothing Then Return
            ' Märgitud pilt asendab saatmata pildi; joonise (DXF, DWG, PDF) originaal jääb samuti kaasa.
            Dim picture = {".png", ".jpg", ".jpeg", ".bmp", ".tif", ".tiff"}.Contains(IO.Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)
            AttachMarked(viewer, IO.Path.GetFileName(path), If(picture, path, Nothing))
        End Using
    End Sub

    ' 1.17.0 (kasutaja 23.12.2026): märgitud pilt lisatakse kirjutatavale sõnumile.
    Private ReadOnly Property CanAddMarked As Boolean
        Get
            Return chatAllowed AndAlso (paneMode = PaneKind.Conversation OrElse paneMode = PaneKind.Thread) AndAlso
                Not composer.IsBusy AndAlso Not composer.IsClosed
        End Get
    End Property

    Private Sub AttachMarked(viewer As DrawingAttachmentForm, sourceName As String, replaced As String)
        Try
            Dim target = ChatComposer.MarkedCopy(viewer.MarkedFile, sourceName, composer.Attachments)
            If replaced IsNot Nothing Then composer.RemoveFile(replaced)
            Dim problem = composer.AddFiles({target})
            ShowTab("chat")
            If problem <> "" Then
                composer.SetStatus(problem, True)
                Return
            End If
            ' Märkus läheb ka sõnumi tekstiks (nähtav loendis ja teates); oma teksti üle ei kirjutata.
            If composer.MessageText.Trim() = "" AndAlso viewer.Notes.Count > 0 Then composer.MessageText = String.Join(Environment.NewLine, viewer.Notes)
            composer.SetStatus(ChatStyle.T("Märgitud pilt on lisatud: täienda teksti ja saada."))
            composer.FocusInput()
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            Notice(ChatStyle.T("Märgitud pilti ei saanud lisada:") & " " & ex.Message, True)
        End Try
    End Sub
End Class
