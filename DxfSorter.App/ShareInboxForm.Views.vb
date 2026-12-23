Imports System.Collections.Generic
Imports System.Drawing
Imports System.Linq
Imports System.Windows.Forms
Imports DxfSorter.Chat

''' <summary>Vaadete riba, filtrid ja vasak loend (vestlused, joonised, tärniga, ettepanekud).
''' 1.18.0 (kasutaja 23.12.2026: "selle postkasti märgi võib eemaldada, kuna tegemist on ikka chatiga"): ribal ei ole enam
''' vaadet "Postkast". Saabunud ja saadetud sõnumid on vestlustes; arhiiv avaneb vestluste filtrist "Arhiiv" (seesmiselt
''' endine postkasti teemavaade RailView.Mail kaustaga "archive").</summary>
Partial Friend NotInheritable Class ShareInboxForm
    Private Shared ReadOnly BendColor As Color = Color.FromArgb(217, 130, 43)
    Private ReadOnly chipChoice As New Dictionary(Of RailView, String)
    Private mailFolderKey As String = "inbox"

    ' ---- vaadete riba ----

    Private Sub BuildRail()
        Dim entries As New List(Of ChatRail.RailItem)
        If chatAllowed Then
            entries.Add(New ChatRail.RailItem With {.Key = "chats", .Caption = "Vestlused", .Glyph = ChatGlyph.Chats})
            entries.Add(New ChatRail.RailItem With {.Key = "drawings", .Caption = "Joonised", .Glyph = ChatGlyph.Drawing})
            entries.Add(New ChatRail.RailItem With {.Key = "starred", .Caption = "Tärniga", .Glyph = ChatGlyph.Star})
        End If
        If isAdmin OrElse suggestionsRequested OrElse Not chatAllowed Then
            entries.Add(New ChatRail.RailItem With {.Key = "suggestions", .Caption = "Ettepanekud", .Tip = "Parandusettepanekud", .Glyph = ChatGlyph.Bulb})
        End If
        entries.Add(New ChatRail.RailItem With {.Key = "refresh", .Caption = "Uuenda", .Tip = "Kontrolli uusi sõnumeid kohe", .Glyph = ChatGlyph.Refresh,
            .Bottom = True, .Command = True})
        entries.Add(New ChatRail.RailItem With {.Key = "sound", .Caption = "Heli", .Glyph = ChatGlyph.SoundOn, .Bottom = True, .Command = True})
        railBar.SetItems(entries)
        ShowSoundState()
        railBar.Selected = RailKey(view)
    End Sub

    Private Shared Function RailKey(value As RailView) As String
        Select Case value
            Case RailView.Chats : Return "chats"
            Case RailView.Mail : Return "chats"
            Case RailView.Drawings : Return "drawings"
            Case RailView.Starred : Return "starred"
            Case Else : Return "suggestions"
        End Select
    End Function

    Private Shared Function ViewName(value As RailView) As String
        Select Case value
            Case RailView.Chats : Return "Vestlused"
            Case RailView.Mail : Return "Arhiiv"
            Case RailView.Drawings : Return "Joonised"
            Case RailView.Starred : Return "Tärniga"
            Case Else : Return "Ettepanekud"
        End Select
    End Function

    Private Sub RailChosen(key As String)
        Select Case key
            Case "chats" : SelectView(RailView.Chats)
            Case "drawings" : SelectView(RailView.Drawings)
            Case "starred" : SelectView(RailView.Starred)
            Case "suggestions" : SelectView(RailView.Suggestions)
            Case "refresh" : RunReload()
            Case "sound"
                ChatSettings.SoundEnabled = Not ChatSettings.SoundEnabled
                ShowSoundState()
        End Select
    End Sub

    Private Sub ShowSoundState()
        Dim enabled = ChatSettings.SoundEnabled
        railBar.SetItemGlyph("sound", If(enabled, ChatGlyph.SoundOn, ChatGlyph.SoundOff),
                             If(enabled, "Uue sõnumi heli on sees (klõps lülitab välja)", "Uue sõnumi heli on väljas (klõps lülitab sisse)"))
    End Sub

    ''' <summary>Vaate vahetus: pooleli tekst jääb mustandisse, parem paan tühjaks.</summary>
    Private Sub SelectView(target As RailView)
        If Not chatAllowed AndAlso target <> RailView.Suggestions Then Return
        SaveDraft()
        entryList.Checking = False
        view = target
        railBar.Selected = RailKey(view)
        ClearPane()
        If searchBox.Text <> "" Then searchBox.Clear()
        RefreshList(keepScroll:=False)
        ShowPane(reset:=True)
        If view = RailView.Suggestions Then RunReload()
    End Sub

    Private Sub UpdateBadges()
        If chatAllowed Then
            railBar.SetBadge("chats", board.Conversations.Where(Function(c) Not c.Muted).Sum(Function(c) c.Unread))
        End If
        railBar.SetBadge("suggestions", suggestionList.Where(Function(s) Not s.Done).Count())
    End Sub

    ' ---- loend ----

    Private Function ChipFor(value As RailView) As String
        Dim chosen As String = Nothing
        Return If(chipChoice.TryGetValue(value, chosen), chosen, "all")
    End Function

    ''' <summary>Vestlused vaates avatud kanal (nupp "+ Uus arutelu").</summary>
    Private Function OpenChannel() As NasShare.ShareTopic
        If view <> RailView.Chats OrElse paneMode <> PaneKind.Conversation OrElse Not paneKey.StartsWith("c:", StringComparison.Ordinal) Then Return Nothing
        Return topics.FirstOrDefault(Function(topic) ChatBoard.ChannelKey(topic.Id) = paneKey)
    End Function

    Private Sub UpdateListHeader()
        viewTitle.Text = ViewName(view)
        newButton.Visible = chatAllowed AndAlso view <> RailView.Suggestions
        Dim channel = OpenChannel()
        ' 1.17.0: lühikesed nimed, et nupu „Vali“ kõrval ei murduks vaate pealkiri kahele reale.
        If view = RailView.Drawings Then
            newButton.Text = "+  Küsi"
            newButton.AccessibleName = "Küsi joonise kohta"
        ElseIf channel IsNot Nothing Then
            newButton.Text = "+  Uus"
            newButton.AccessibleName = "Uus arutelu"
        Else
            newButton.Text = "+  Uus"
            newButton.AccessibleName = "Uus sõnum"
        End If
        newButton.Enabled = channel Is Nothing OrElse Not channel.Closed
    End Sub

    Private Sub UpdateChips()
        Dim chosen = ChipFor(view)
        chipsExtra.Visible = False
        Select Case view
            Case RailView.Chats, RailView.Mail
                ' Arhiiv on vestluste filter: sama rida ka arhiivis, et teise filtriga saaks kohe tagasi.
                chipsMain.SetItems({("all", "Kõik", 0), ("unread", "Lugemata", board.Conversations.Where(Function(c) c.Unread > 0).Count()),
                    ("direct", "Otsesed", 0), ("groups", "Rühmad", 0), ("channels", "Kanalid", 0), ("unsolved", "Lahendamata", 0),
                    ("archive", "Arhiiv", 0)}, If(view = RailView.Mail, "archive", chosen))
            Case RailView.Suggestions
                chipsMain.SetItems({("all", "Kõik", 0), ("open", "Tegemata", suggestionList.Where(Function(s) Not s.Done).Count())}, chosen)
            Case Else
                chipsMain.SetItems({("all", "Kõik", 0), ("unread", "Lugemata", 0), ("unsolved", "Lahendamata", 0)}, chosen)
        End Select
    End Sub

    Private Sub ChipChosen(key As String, folderRow As Boolean)
        entryList.Checking = False
        If view = RailView.Chats AndAlso key = "archive" Then
            ' Vestluste filter "Arhiiv": arhiveeritud teemad (taastamine nupuga "Vali" või paremklõpsuga).
            mailFolderKey = "archive"
            chipChoice(RailView.Mail) = "all"
            SelectView(RailView.Mail)
            Return
        ElseIf view = RailView.Mail Then
            If key = "archive" Then Return
            chipChoice(RailView.Chats) = key
            SelectView(RailView.Chats)
            Return
        Else
            chipChoice(view) = key
        End If
        RefreshList(keepScroll:=False)
    End Sub

    Private Sub RefreshList(Optional keepScroll As Boolean = True)
        If IsDisposed Then Return
        UpdateListHeader()
        UpdateChips()
        Dim query = searchBox.Text.Trim()
        Dim entries As List(Of ChatEntry)
        Select Case view
            Case RailView.Chats : entries = ConversationEntries(query)
            Case RailView.Mail : entries = MailEntries(query)
            Case RailView.Drawings : entries = DrawingEntries(query)
            Case RailView.Starred : entries = StarredEntries(query)
            Case Else : entries = SuggestionEntries(query)
        End Select
        If entries.Count = 0 Then ShowEmptyList(query)
        MarkCheckable(entries)
        entryList.SetEntries(entries, keepScroll)
        entryList.SelectedId = CurrentEntryId()
        UpdateBadges()
    End Sub

    Private Function CurrentEntryId() As String
        Select Case paneMode
            Case PaneKind.Conversation
                Return paneKey
            Case PaneKind.Thread
                Return If(view = RailView.Chats, paneKey, paneThread & "|" & paneKey)
            Case PaneKind.Suggestion
                Return paneSuggestion
        End Select
        Return ""
    End Function

    Private Function ConversationEntries(query As String) As List(Of ChatEntry)
        Dim chosen = ChipFor(RailView.Chats)
        If chosen = "channels" Then Return ChannelEntries(query)
        Dim filter As ChatListFilter
        Select Case chosen
            Case "unread" : filter = ChatListFilter.Unread
            Case "direct" : filter = ChatListFilter.Direct
            Case "groups" : filter = ChatListFilter.Groups
            Case "unsolved" : filter = ChatListFilter.Unsolved
            Case Else : filter = ChatListFilter.All
        End Select
        Dim conversations = board.Filtered(filter, query)
        ' Uus, veel saatmata vestlus on kõige üleval.
        If paneMode = PaneKind.Conversation AndAlso paneDraft IsNot Nothing AndAlso board.Find(paneKey) Is Nothing AndAlso
           filter = ChatListFilter.All AndAlso query = "" Then conversations.Insert(0, paneDraft)
        Return conversations.Select(Function(c) ConversationEntry(c)).ToList()
    End Function

    ''' <summary>"Kanalid": kogu teemapuu (ka tühjad kanalid), alamkanalid taandega.</summary>
    Private Function ChannelEntries(query As String) As List(Of ChatEntry)
        Dim result As New List(Of ChatEntry)
        Dim matching As New HashSet(Of String)(board.Filtered(ChatListFilter.Channels, query).Select(Function(c) c.Key), StringComparer.Ordinal)
        Dim ids As New HashSet(Of String)(topics.Select(Function(topic) topic.Id), StringComparer.Ordinal)
        Dim visited As New HashSet(Of String)(StringComparer.Ordinal)
        For Each topic In topics.Where(Function(entry) entry.Parent = "" OrElse Not ids.Contains(entry.Parent))
            AddChannel(topic, 0, query, matching, visited, result)
        Next
        ' Kanalid, mida teemade loendis enam ei ole, aga sõnumid on alles.
        For Each conversation In board.Filtered(ChatListFilter.Channels, query)
            If Not ids.Contains(conversation.TopicId) Then result.Add(ConversationEntry(conversation))
        Next
        Return result
    End Function

    Private Sub AddChannel(topic As NasShare.ShareTopic, depth As Integer, query As String, matching As HashSet(Of String),
                           visited As HashSet(Of String), result As List(Of ChatEntry))
        If Not visited.Add(topic.Id) Then Return
        Dim children As New List(Of ChatEntry)
        For Each child In topics.Where(Function(t) t.Parent = topic.Id)
            AddChannel(child, depth + 1, query, matching, visited, children)
        Next
        Dim key = ChatBoard.ChannelKey(topic.Id)
        Dim own = query = "" OrElse topic.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase) OrElse matching.Contains(key)
        If Not own AndAlso children.Count = 0 Then Return
        Dim entry = ConversationEntry(If(board.Find(key), board.Draft(Array.Empty(Of String)(), topic.Id)))
        entry.Title = "# " & topic.Name & If(topic.Closed, " · " & ChatStyle.T("suletud"), "")
        entry.Dimmed = topic.Closed
        entry.Indent = depth
        result.Add(entry)
        result.AddRange(children)
    End Sub

    Private Function ConversationEntry(conversation As ChatConversation) As ChatEntry
        Dim title = ConversationName(conversation)
        Dim entry As New ChatEntry With {.Id = conversation.Key, .Tag = conversation, .Title = title, .AvatarName = title,
            .AvatarKey = conversation.Key, .Unread = conversation.Unread, .Pinned = conversation.Pinned, .Muted = conversation.Muted,
            .Online = conversation.Kind = ChatKind.Direct AndAlso IsOnline(conversation.Members.FirstOrDefault())}
        Dim typing = TypingText(conversation.Key)
        Dim latest = conversation.Latest
        If latest IsNot Nothing Then
            entry.Time = ShortTime(latest.Sent)
            entry.State = ShownState(latest)
        End If
        If typing <> "" Then
            entry.Subtitle = typing
            entry.Accent = True
        ElseIf latest Is Nothing Then
            entry.Subtitle = ChatStyle.T("Arutelusid veel pole")
        Else
            entry.Subtitle = Excerpt(latest, conversation.Kind <> ChatKind.Direct)
        End If
        Return entry
    End Function

    ''' <summary>Loendi teine rida: saatja (rühmas ja kanalil) ja teksti algus või fail.</summary>
    Private Function Excerpt(item As ChatItem, named As Boolean) As String
        Dim text = Summary(item)
        ' 1.17.0: jagatud konto otsevestluses on näha, kes kirjutas ja kellele ("Nimi: …", "Sina → Nimi: …").
        If Not named AndAlso ChatBoard.OperatorLine(item) <> "" Then Return ChatBoard.OperatorLine(item, ChatStyle.T("Sina")) & ": " & text
        If item.Mine Then Return ChatStyle.T("Sina:") & " " & text
        If named Then Return ChatBoard.FirstName(item.FromName) & ": " & text
        Return text
    End Function

    Private Function Summary(item As ChatItem) As String
        Dim text = ChatBoard.FirstLine(item.Text)
        If text = "" Then
            Dim attachments = item.Attachments.ToList()
            If attachments.Count = 1 Then
                text = "📎 " & attachments(0).Name
            ElseIf attachments.Count > 1 Then
                text = "📎 " & attachments.Count.ToString() & " " & ChatStyle.T("faili")
            Else
                text = item.Title
            End If
        End If
        Return If(item.IsBend AndAlso Not item.Suggestion, ChatStyle.T("Painutus") & " · " & text, text)
    End Function

    ''' <summary>Tavalisel vestlusel "Ootel" täppi ei näidata; küsimusel ja painutusel küll.</summary>
    Private Shared Function ShownState(item As ChatItem) As String
        Return If(item.State <> "waiting" OrElse item.IsBend OrElse (item.IsDrawing AndAlso Not item.IsPlain), item.State, "")
    End Function

    Private Function MailEntries(query As String) As List(Of ChatEntry)
        Dim folder = If(mailFolderKey = "sent", ChatMailFolder.Sent, If(mailFolderKey = "archive", ChatMailFolder.Archive, ChatMailFolder.Inbox))
        Dim chosen = ChipFor(RailView.Mail)
        Dim threads = board.Mail(folder, query, unreadOnly:=chosen = "unread")
        If chosen = "unsolved" Then threads = threads.Where(Function(t) t.State <> "solved").ToList()
        Dim result As New List(Of ChatEntry)
        Dim section = ""
        For Each thread In threads
            Dim dated = ChatBoard.MailGroup(thread.Latest.Sent, DateTime.Now)
            If dated <> section Then
                section = dated
                result.Add(New ChatEntry With {.Id = "§" & dated, .Section = True, .Title = ChatStyle.T(dated)})
            End If
            result.Add(MailEntry(thread, folder))
        Next
        Return result
    End Function

    Private Function MailEntry(thread As ChatThread, folder As ChatMailFolder) As ChatEntry
        Dim latest = thread.Latest
        Dim sender = If(folder = ChatMailFolder.Sent, Nothing, thread.Messages.LastOrDefault(Function(m) Not m.Mine))
        Dim conversationName = DisplayName(thread.ConversationTitle)
        Dim entry As New ChatEntry With {.Id = ThreadEntryId(thread), .Tag = thread, .Subtitle = ThreadTitle(thread),
            .Time = ShortTime(latest.Sent), .Unread = thread.Unread, .State = ShownState(thread.Messages.Last()),
            .HasFiles = thread.HasFiles, .Starred = thread.Starred}
        If sender Is Nothing Then
            entry.Title = ChatStyle.T("Kellele:") & " " & conversationName
            entry.AvatarName = conversationName
            entry.AvatarKey = thread.ConversationKey
        Else
            entry.Title = sender.FromName
            entry.AvatarName = sender.FromName
            entry.AvatarKey = ChatBoard.DirectKey(sender.FromEmail)
            entry.Online = IsOnline(sender.FromEmail)
        End If
        Dim text = Summary(latest)
        If latest.Mine Then text = ChatStyle.T("Sina:") & " " & text
        ' Rühmas ja kanalil on ees, millisest vestlusest kiri on.
        If Not thread.ConversationKey.StartsWith("u:", StringComparison.Ordinal) Then text = conversationName & " · " & text
        entry.Preview = If(text = "", " ", text)
        Return entry
    End Function

    ''' <summary>"Joonised": teemad, kus on joonis, pilt või painutus; kaardil viimase faili liik.</summary>
    Private Function DrawingEntries(query As String) As List(Of ChatEntry)
        Dim chosen = ChipFor(RailView.Drawings)
        Dim threads = board.Mail(ChatMailFolder.Active, query, drawingsOnly:=True, unreadOnly:=chosen = "unread")
        If chosen = "unsolved" Then threads = threads.Where(Function(t) t.State <> "solved").ToList()
        Return threads.Select(Function(thread)
                                  Dim drawings = thread.Messages.AsEnumerable().Reverse().SelectMany(Function(m) m.Attachments).
                                      Where(Function(f) f.IsDrawingFile OrElse f.IsImage).ToList()
                                  Dim latest = thread.Latest
                                  Dim text = DisplayName(thread.ConversationTitle) & " · " & ChatBoard.BaseName(latest.FromName)
                                  Return New ChatEntry With {.Id = ThreadEntryId(thread), .Tag = thread, .Title = ThreadTitle(thread),
                                      .Subtitle = If(drawings.Count = 0, ChatStyle.T("Painutuse seadistus"),
                                                     String.Join(", ", drawings.Select(Function(f) f.Name).Distinct(StringComparer.OrdinalIgnoreCase))),
                                      .Preview = text, .Time = ShortTime(latest.Sent), .Unread = thread.Unread,
                                      .State = ShownState(thread.Messages.Last()), .Starred = thread.Starred,
                                      .KindLabel = If(drawings.Count = 0, "∠", drawings(0).KindLabel),
                                      .KindColor = If(drawings.Count = 0, BendColor, ChatStyle.HexColor(drawings(0).KindColor))}
                              End Function).ToList()
    End Function

    ''' <summary>Tärniga sõnumitega teemad; kaardil viimane tärniga sõnum.</summary>
    Private Function StarredEntries(query As String) As List(Of ChatEntry)
        Dim chosen = ChipFor(RailView.Starred)
        Dim threads = board.Mail(ChatMailFolder.All, query, starredOnly:=True, unreadOnly:=chosen = "unread")
        If chosen = "unsolved" Then threads = threads.Where(Function(t) t.State <> "solved").ToList()
        Return threads.Select(Function(thread)
                                  Dim starred = thread.Messages.Last(Function(m) m.Starred)
                                  Dim text = Summary(starred)
                                  If Not thread.ConversationKey.StartsWith("u:", StringComparison.Ordinal) Then
                                      text = DisplayName(thread.ConversationTitle) & " · " & text
                                  End If
                                  Return New ChatEntry With {.Id = ThreadEntryId(thread), .Tag = thread, .Title = starred.FromName,
                                      .Subtitle = ThreadTitle(thread), .Preview = If(text = "", " ", text), .Time = ShortTime(starred.Sent),
                                      .AvatarName = starred.FromName, .AvatarKey = ChatBoard.DirectKey(starred.FromEmail),
                                      .Starred = True, .HasFiles = starred.Attachments.Any(), .Unread = thread.Unread}
                              End Function).ToList()
    End Function

    Private Function SuggestionEntries(query As String) As List(Of ChatEntry)
        Dim openOnly = ChipFor(RailView.Suggestions) = "open"
        Return suggestionList.
            Where(Function(s) (Not openOnly OrElse Not s.Done) AndAlso (query = "" OrElse
                  {s.Title, s.Question, s.FromName}.Any(Function(value) value.Contains(query, StringComparison.CurrentCultureIgnoreCase)))).
            OrderBy(Function(s) s.Done).ThenByDescending(Function(s) s.Sent).
            Select(Function(s)
                       Dim text = ChatBoard.FirstLine(s.Question)
                       Return New ChatEntry With {.Id = s.Id, .Tag = s, .Title = s.FromName,
                           .Subtitle = If(s.Title <> "", s.Title, text), .Preview = If(s.Title <> "" AndAlso text <> "", text, " "),
                           .Time = ShortTime(s.Sent), .AvatarName = s.FromName, .AvatarKey = ChatBoard.DirectKey(s.FromEmail),
                           .Chip = If(s.Done, "✓ " & ChatStyle.T("Tehtud"), ""), .HasFiles = s.Files.Any(Function(f) Not f.IsPreview)}
                   End Function).ToList()
    End Function

    ''' <summary>Tühja loendi selgitus ja (kui on, mida teha) nupp.</summary>
    Private Sub ShowEmptyList(query As String)
        Dim title = "", hint = "", action = ""
        If live AndAlso Not loadedOnce Then
            title = If(loadError <> "", "Vestlusi ei saanud laadida", "Laadin…")
            hint = loadError
            If loadError <> "" Then action = "Proovi uuesti"
        ElseIf query <> "" Then
            title = "Otsing ei leidnud vasteid"
            hint = "Proovi teist sõna või failinime."
            action = "Tühjenda otsing"
        Else
            Dim chosen = ChipFor(view)
            If chosen = "unread" Then
                title = "Lugemata sõnumeid ei ole"
            ElseIf chosen = "unsolved" Then
                title = "Lahendamata vestlusi pole"
            Else
                Select Case view
                    Case RailView.Chats
                        If chosen = "channels" Then
                            title = "Kanaleid ei ole"
                            hint = "Administraator saab kanaleid luua."
                        Else
                            title = If(chosen = "groups", "Rühmavestlusi veel ei ole", "Vestlusi veel ei ole")
                            hint = If(chosen = "groups", "Rühma alustamiseks vali mitu saajat.", "Saada esimene sõnum või küsi joonise kohta.")
                            action = "Kirjuta sõnum"
                        End If
                    Case RailView.Mail
                        title = If(mailFolderKey = "sent", "Saadetud sõnumeid ei ole", If(mailFolderKey = "archive", "Arhiiv on tühi", "Saabunud kirju ei ole"))
                        If mailFolderKey = "archive" Then hint = "Arhiveeritud vestlused ja teemad on siin."
                    Case RailView.Drawings
                        title = "Jooniseid veel ei ole"
                        hint = "Küsi joonise kohta: märgi koht ja saada."
                        action = "Küsi joonise kohta"
                    Case RailView.Starred
                        title = "Tärniga sõnumeid ei ole"
                        hint = "Märgi oluline sõnum tärniga (parem klõps sõnumil)."
                    Case Else
                        title = "Ettepanekuid ei ole"
                End Select
            End If
        End If
        entryList.SetEmpty(ChatStyle.T(title), ChatStyle.T(hint), ChatStyle.T(action))
    End Sub

    ' ---- nimed ja ajad ----

    Private Shared Function DisplayName(title As String) As String
        Return If(title = "Mina (märkmed)" OrElse title = "Rühmavestlus", ChatStyle.T(title), title)
    End Function

    Private Shared Function ConversationName(conversation As ChatConversation) As String
        Return If(conversation.Kind = ChatKind.Channel, conversation.Title, DisplayName(conversation.Title))
    End Function

    Private Shared Function ThreadTitle(thread As ChatThread) As String
        Return If(thread.Title = "(pealkirjata)", ChatStyle.T(thread.Title), thread.Title)
    End Function

    Private Shared Function ThreadEntryId(thread As ChatThread) As String
        Return thread.Id & "|" & thread.ConversationKey
    End Function

    Private Function IsOnline(email As String) As Boolean
        Return email IsNot Nothing AndAlso onlineUsers.Contains(ChatBoard.Fold(email))
    End Function

    Private Function TypingText(key As String) As String
        Dim names As List(Of String) = Nothing
        If key Is Nothing OrElse Not typingNow.TryGetValue(key, names) OrElse names.Count = 0 Then Return ""
        Dim who = String.Join(", ", names.Where(Function(n) n <> "").Select(Function(n) ChatBoard.FirstName(n)))
        Return If(who = "", "", who & " ") & ChatStyle.T(If(names.Count > 1, "kirjutavad…", "kirjutab…"))
    End Function

    ''' <summary>Loendi kellaaeg: täna kell, eile, nädalapäev või kuupäev (kasutaja keeles).</summary>
    Private Shared Function ShortTime(time As DateTime) As String
        Dim now = DateTime.Now
        Dim language = DxfSorter.UiText.Language
        If language = "et" Then Return ChatBoard.ListTime(time, now)
        Dim age = (now.Date - time.Date).Days
        If age = 1 Then Return ChatStyle.T("eile")
        If age > 1 AndAlso age < 7 Then Return time.ToString("ddd", Globalization.CultureInfo.GetCultureInfo(If(language = "ru", "ru-RU", "en-GB")))
        Return ChatBoard.ListTime(time, now)
    End Function
End Class
