Imports System.Collections.Generic
Imports System.Globalization
Imports System.Linq
Imports System.Text

' 1.16.0 (kasutaja 22.12.2026: "vestluse vaade võiks midagi sellist olla: postkast + chat"): Windowsi akna ja veebilehe ühine loogika.
' Sõnumid (NAS-i jagatud painutused, jooniseküsimused ja tavasõnumid) rühmitatakse vestlusteks (inimene, rühm, kanal) ja
' postkasti teemadeks; siin on ka ajamärgid, päevaeraldajad, avatari tähed ja värvid ning vastuse saatmise plaan.
Namespace Chat

    ''' <summary>Üks sõnum vestlusvaate jaoks. Source on kliendi enda sõnumiobjekt.</summary>
    Public Class ChatItem
        Public Property Id As String = ""
        Public Property Thread As String = ""
        Public Property ReplyTo As String = ""
        ''' <summary>Saatmise aeg arvuti kohaliku ajana.</summary>
        Public Property Sent As DateTime
        Public Property FromEmail As String = ""
        Public Property FromName As String = ""
        Public Property ToEmail As String = ""
        Public Property ToName As String = ""
        ''' <summary>1.17.0: jagatud konto all kirjutanud töötaja ("konto · nimi" teine pool); tühi, kui kontol töötajaid pole.</summary>
        Public Property FromOperator As String = ""
        ''' <summary>1.17.0: saaja konto töötaja, kellele otsesõnum on adresseeritud; tühi = kogu kontole.</summary>
        Public Property ToOperator As String = ""
        Public Property Title As String = ""
        Public Property Text As String = ""
        Public Property Topic As String = ""
        Public Property GroupMembers As New List(Of String)
        Public Property Mine As Boolean
        Public Property IsRead As Boolean
        Public Property Archived As Boolean
        ''' <summary>waiting (ootel), active (pooleli) või solved (lahendatud).</summary>
        Public Property State As String = "waiting"
        Public Property StateBy As String = ""
        ''' <summary>Jooniseküsimus või tavasõnum (mitte Painutuse seadistusega sõnum).</summary>
        Public Property IsDrawing As Boolean
        ''' <summary>Vestlusaknast saadetud tavasõnum (ilma küsimuse vormita).</summary>
        Public Property IsPlain As Boolean
        ''' <summary>Kaasas on Painutuse seadistus (saab avada Painutuses), ka rühma- ja kanalisõnumil.</summary>
        Public Property HasBend As Boolean
        Public Property Suggestion As Boolean
        Public Property Files As New List(Of ChatFile)
        Public Property Reactions As New List(Of ChatReaction)
        ''' <summary>Oma sõnumil nende nimed, kes on seda näinud.</summary>
        Public Property Seen As New List(Of String)
        Public Property Starred As Boolean
        Public Property Source As Object

        Public ReadOnly Property ThreadId As String
            Get
                Return If(Thread = "", Id, Thread)
            End Get
        End Property

        Public ReadOnly Property IsGroup As Boolean
            Get
                Return Topic = "" AndAlso GroupMembers.Count > 0
            End Get
        End Property

        ''' <summary>Painutuse seadistusega sõnum (saab avada Painutuses). Vana NAS ei saada lühiinfot: siis otsesõnumi liigi järgi.
        ''' Seadistuseta ettepanek on painutus ainult joonisefailiga.</summary>
        Public ReadOnly Property IsBend As Boolean
            Get
                Return HasBend OrElse (Not IsDrawing AndAlso (Not Suggestion OrElse Attachments.Any(Function(f) f.IsDrawingFile)))
            End Get
        End Property

        ''' <summary>Manused ilma märgitud eelvaateta.</summary>
        Public ReadOnly Property Attachments As IEnumerable(Of ChatFile)
            Get
                Return Files.Where(Function(f) Not f.IsPreview)
            End Get
        End Property
    End Class

    Public Class ChatFile
        Public Const PreviewName As String = "eelvaade.png"
        Public Property Index As Integer
        Public Property Name As String = ""
        Public Property Size As Long

        Private ReadOnly Property Extension As String
            Get
                Dim dot = Name.LastIndexOf("."c)
                Return If(dot < 0, "", Name.Substring(dot + 1).ToLowerInvariant())
            End Get
        End Property

        Public ReadOnly Property IsPreview As Boolean
            Get
                Return String.Equals(Name, PreviewName, StringComparison.OrdinalIgnoreCase)
            End Get
        End Property

        Public ReadOnly Property IsImage As Boolean
            Get
                Return {"png", "jpg", "jpeg", "gif", "bmp"}.Contains(Extension)
            End Get
        End Property

        Public ReadOnly Property IsDrawingFile As Boolean
            Get
                Return {"dxf", "dwg", "pdf", "step", "stp", "igs", "iges"}.Contains(Extension)
            End Get
        End Property

        ''' <summary>Lühike liigimärk manuse kaardil (DXF, STEP, PDF …).</summary>
        Public ReadOnly Property KindLabel As String
            Get
                Dim ext = Extension
                If ext = "" Then Return "FAIL"
                If ext = "stp" Then Return "STEP"
                Return If(ext.Length > 4, ext.Substring(0, 4), ext).ToUpperInvariant()
            End Get
        End Property

        Public ReadOnly Property KindColor As String
            Get
                Select Case Extension
                    Case "dxf" : Return "#2f80c2"
                    Case "dwg" : Return "#3a8f99"
                    Case "step", "stp", "igs", "iges" : Return "#2f9e6e"
                    Case "pdf" : Return "#c94f4f"
                    Case "bpx" : Return "#d9822b"
                    Case "png", "jpg", "jpeg", "gif", "bmp" : Return "#8e5cc4"
                    Case Else : Return "#5b7a99"
                End Select
            End Get
        End Property

        Public ReadOnly Property SizeText As String
            Get
                If Size >= 1024 * 1024 Then Return (Size / 1048576.0).ToString("0.#", CultureInfo.CurrentCulture) & " MB"
                If Size >= 1024 Then Return Math.Round(Size / 1024.0).ToString("0", CultureInfo.CurrentCulture) & " KB"
                Return Size.ToString(CultureInfo.CurrentCulture) & " B"
            End Get
        End Property
    End Class

    Public Class ChatReaction
        Public Property Emoji As String = ""
        Public Property Name As String = ""
        Public Property Mine As Boolean
    End Class

    Public Enum ChatKind
        Direct
        Group
        Channel
    End Enum

    Public Class ChatConversation
        Public Property Key As String = ""
        Public Property Kind As ChatKind
        Public Property Title As String = ""
        Public Property TopicId As String = ""
        ''' <summary>Teiste osalejate aadressid (otse- ja rühmavestlus).</summary>
        Public Property Members As New List(Of String)
        ''' <summary>Arhiveerimata sõnumid vanimast uuemani.</summary>
        Public Property Messages As New List(Of ChatItem)
        Public Property Pinned As Boolean
        Public Property Muted As Boolean
        Public Property Unread As Integer

        Public ReadOnly Property Latest As ChatItem
            Get
                Return If(Messages.Count = 0, Nothing, Messages(Messages.Count - 1))
            End Get
        End Property

        ''' <summary>Vähemalt üks teema pole lahendatud.</summary>
        Public ReadOnly Property Unsolved As Boolean
            Get
                Return Messages.GroupBy(Function(m) m.ThreadId).Any(Function(g) g.Last().State <> "solved")
            End Get
        End Property

        ''' <summary>Loendi teine rida: viimane sõnum ("Sina: …", rühmas eesnimega).</summary>
        Public ReadOnly Property Preview As String
            Get
                Dim m = Latest
                If m Is Nothing Then Return ""
                Dim body = ChatBoard.FirstLine(m.Text)
                If body = "" Then body = m.Title
                Dim files = m.Attachments.ToList()
                If files.Count > 0 Then
                    Dim label = If(files.Count = 1, files(0).Name, files.Count.ToString() & " faili")
                    body = If(body = "", "📎 " & label, "📎 " & body)
                End If
                ' 1.17.0: jagatud konto vestluses on näha, kes kirjutas ja kellele ("Nimi: …", "Sina → Nimi: …").
                If Kind = ChatKind.Direct AndAlso (m.FromOperator <> "" OrElse m.ToOperator <> "") Then Return ChatBoard.OperatorLine(m) & ": " & body
                If m.Mine Then Return "Sina: " & body
                If Kind <> ChatKind.Direct Then Return ChatBoard.FirstName(m.FromName) & ": " & body
                Return body
            End Get
        End Property
    End Class

    ''' <summary>Postkasti teema (üks pealkiri, kogu selle vastused).</summary>
    Public Class ChatThread
        Public Property Id As String = ""
        Public Property Title As String = ""
        Public Property ConversationKey As String = ""
        Public Property ConversationTitle As String = ""
        Public Property Messages As New List(Of ChatItem)
        Public Property Unread As Integer
        ''' <summary>Loendis näidatav sõnum (postkastis viimane, saadetutes viimane oma).</summary>
        Public Property Latest As ChatItem

        Public ReadOnly Property State As String
            Get
                Return If(Messages.Count = 0, "waiting", Messages(Messages.Count - 1).State)
            End Get
        End Property

        Public ReadOnly Property HasFiles As Boolean
            Get
                Return Messages.Any(Function(m) m.Attachments.Any())
            End Get
        End Property

        Public ReadOnly Property Starred As Boolean
            Get
                Return Messages.Any(Function(m) m.Starred)
            End Get
        End Property

        ''' <summary>Vaade "Joonised": joonise, pildi või Painutuse seadistusega teema.</summary>
        Public ReadOnly Property IsDrawing As Boolean
            Get
                Return Messages.Any(Function(m) m.HasBend OrElse m.Attachments.Any(Function(f) f.IsDrawingFile OrElse f.IsImage))
            End Get
        End Property
    End Class

    Public Enum ChatListFilter
        All
        Unread
        Groups
        Channels
        Unsolved
        ''' <summary>Ainult otsevestlused.</summary>
        Direct
    End Enum

    Public Enum ChatMailFolder
        Inbox
        Sent
        Archive
        ''' <summary>Kõik arhiveerimata teemad (vaade "Joonised").</summary>
        Active
        ''' <summary>Kõik teemad koos arhiiviga (tärniga sõnumid).</summary>
        All
    End Enum

    Public Enum ChatRowKind
        Day
        Subject
        NewMessages
        Message
    End Enum

    ''' <summary>Vestluse ajajoone rida (päev, teema, "uued sõnumid" või sõnum).</summary>
    Public Class ChatRow
        Public Property Kind As ChatRowKind
        Public Property Text As String = ""
        Public Property Item As ChatItem
        ''' <summary>Sama saatja järjestikuste sõnumite esimene (nimi ja avatar).</summary>
        Public Property FirstOfRun As Boolean
        Public Property LastOfRun As Boolean
    End Class

    ''' <summary>Kuhu ja kuidas vastus saata (share_send väljad).</summary>
    Public Class ChatSendPlan
        Public Property ToEmail As String = ""
        ''' <summary>Rühma liikmed (teised); Nothing = otsesõnum või kanal.</summary>
        Public Property Recipients As List(Of String)
        Public Property Topic As String = ""
        Public Property ReplyTo As String = ""
        Public Property Title As String = ""
    End Class

    Public Class ChatBoard
        Private ReadOnly myAddress As String
        Private ReadOnly allItems As List(Of ChatItem)
        Private ReadOnly people As Dictionary(Of String, String)
        Private ReadOnly topics As Dictionary(Of String, String)
        Private ReadOnly byKey As New Dictionary(Of String, ChatConversation)(StringComparer.Ordinal)
        Private ReadOnly keys As New Dictionary(Of ChatItem, String)()
        Private ReadOnly list As New List(Of ChatConversation)
        Private ReadOnly pinnedKeys As HashSet(Of String)
        Private ReadOnly mutedKeys As HashSet(Of String)

        ''' <param name="myEmail">Sisseloginud kasutaja aadress.</param>
        ''' <param name="items">Kõik kasutajale nähtavad sõnumid (ka arhiveeritud).</param>
        ''' <param name="peopleNames">Aadress → nimi (api.php people).</param>
        ''' <param name="topicNames">Kanali tunnus → nimi (alamteemal "Kanal › Teema").</param>
        Public Sub New(myEmail As String, items As IEnumerable(Of ChatItem), Optional peopleNames As IDictionary(Of String, String) = Nothing,
                       Optional topicNames As IDictionary(Of String, String) = Nothing, Optional pinned As IEnumerable(Of String) = Nothing,
                       Optional muted As IEnumerable(Of String) = Nothing, Optional stars As IEnumerable(Of String) = Nothing)
            myAddress = Fold(myEmail)
            allItems = If(items, Enumerable.Empty(Of ChatItem)()).Where(Function(m) m IsNot Nothing).
                OrderBy(Function(m) m.Sent).ThenBy(Function(m) m.Id, StringComparer.Ordinal).ToList()
            people = New Dictionary(Of String, String)(StringComparer.Ordinal)
            If peopleNames IsNot Nothing Then
                For Each pair In peopleNames
                    people(Fold(pair.Key)) = pair.Value
                Next
            End If
            topics = If(topicNames Is Nothing, New Dictionary(Of String, String)(StringComparer.Ordinal),
                        New Dictionary(Of String, String)(topicNames, StringComparer.Ordinal))
            pinnedKeys = New HashSet(Of String)(If(pinned, Enumerable.Empty(Of String)()), StringComparer.Ordinal)
            mutedKeys = New HashSet(Of String)(If(muted, Enumerable.Empty(Of String)()), StringComparer.Ordinal)
            Dim starred As New HashSet(Of String)(If(stars, Enumerable.Empty(Of String)()), StringComparer.Ordinal)
            ' Rühmavestluse liikmed: teema viimase rühmasõnumi järgi (kui keegi vahepeal lisati või eemaldati, jääb teema kokku).
            Dim groupOfThread As New Dictionary(Of String, List(Of String))(StringComparer.Ordinal)
            For Each item In allItems
                If item.IsGroup Then groupOfThread(item.ThreadId) = item.GroupMembers
            Next
            For Each item In allItems
                item.Starred = starred.Contains(item.Id)
                Dim key As String
                If item.Topic <> "" Then
                    key = ChannelKey(item.Topic)
                ElseIf item.IsGroup Then
                    key = GroupKey(groupOfThread(item.ThreadId))
                Else
                    key = DirectKey(OtherParty(item))
                End If
                keys(item) = key
                If item.Archived Then Continue For
                Dim conversation As ChatConversation = Nothing
                If Not byKey.TryGetValue(key, conversation) Then
                    conversation = NewConversation(key, item)
                    byKey(key) = conversation
                    list.Add(conversation)
                End If
                conversation.Messages.Add(item)
                If IsUnread(item) Then conversation.Unread += 1
            Next
            SortList()
        End Sub

        Private Sub SortList()
            list.Sort(Function(a, b)
                          If a.Pinned <> b.Pinned Then Return If(a.Pinned, -1, 1)
                          Dim at = If(a.Latest Is Nothing, DateTime.MinValue, a.Latest.Sent)
                          Dim bt = If(b.Latest Is Nothing, DateTime.MinValue, b.Latest.Sent)
                          Dim order = bt.CompareTo(at)
                          Return If(order <> 0, order, String.Compare(a.Title, b.Title, StringComparison.CurrentCultureIgnoreCase))
                      End Function)
        End Sub

        Private Function OtherParty(item As ChatItem) As String
            Return If(Fold(item.FromEmail) = myAddress, Fold(item.ToEmail), Fold(item.FromEmail))
        End Function

        Private Function NewConversation(key As String, item As ChatItem) As ChatConversation
            Dim conversation As New ChatConversation With {.Key = key, .Pinned = pinnedKeys.Contains(key), .Muted = mutedKeys.Contains(key)}
            If item.Topic <> "" Then
                conversation.Kind = ChatKind.Channel
                conversation.TopicId = item.Topic
                Dim name As String = Nothing
                conversation.Title = "# " & If(topics.TryGetValue(item.Topic, name), name, item.ToName)
            ElseIf item.IsGroup Then
                conversation.Kind = ChatKind.Group
                conversation.Members = key.Substring(2).Split(","c).Where(Function(m) m <> "" AndAlso m <> myAddress).ToList()
                conversation.Title = GroupTitle(conversation.Members)
            Else
                conversation.Kind = ChatKind.Direct
                Dim other = key.Substring(2)
                conversation.Members = New List(Of String) From {other}
                conversation.Title = If(other = myAddress, "Mina (märkmed)",
                    PersonName(other, If(Fold(item.FromEmail) = other, BaseName(item.FromName), item.ToName)))
            End If
            Return conversation
        End Function

        Public Function PersonName(email As String, Optional fallback As String = "") As String
            Dim name As String = Nothing
            If people.TryGetValue(Fold(email), name) AndAlso name <> "" Then Return name
            Return If(fallback <> "", fallback, email)
        End Function

        Private Function GroupTitle(members As List(Of String)) As String
            Dim names = members.Select(Function(m) FirstName(PersonName(m))).OrderBy(Function(n) n, StringComparer.CurrentCultureIgnoreCase).ToList()
            If names.Count = 0 Then Return "Rühmavestlus"
            If names.Count <= 3 Then Return String.Join(", ", names)
            Return String.Join(", ", names.Take(3)) & " +" & (names.Count - 3).ToString()
        End Function

        Private Function IsIncoming(item As ChatItem) As Boolean
            If item.Topic <> "" OrElse item.IsGroup Then Return Not item.Mine
            Return Fold(item.ToEmail) = myAddress
        End Function

        Public Function IsUnread(item As ChatItem) As Boolean
            Return Not item.Archived AndAlso Not item.IsRead AndAlso IsIncoming(item)
        End Function

        ''' <summary>Kõik vestlused: kinnitatud ees, siis viimase sõnumi järgi.</summary>
        Public ReadOnly Property Conversations As IReadOnlyList(Of ChatConversation)
            Get
                Return list
            End Get
        End Property

        Public ReadOnly Property Unread As Integer
            Get
                Return list.Sum(Function(c) c.Unread)
            End Get
        End Property

        Public Function Find(key As String) As ChatConversation
            Dim conversation As ChatConversation = Nothing
            Return If(key IsNot Nothing AndAlso byKey.TryGetValue(key, conversation), conversation, Nothing)
        End Function

        ''' <summary>Sõnumi vestluse võti (ka arhiveeritud sõnumil).</summary>
        Public Function KeyOf(item As ChatItem) As String
            Dim key As String = Nothing
            Return If(item IsNot Nothing AndAlso keys.TryGetValue(item, key), key, "")
        End Function

        ''' <summary>Teema praegune vestlus: rühma liikmete muutumisel kolib teema uue võtme alla. Tühi, kui teemat pole.</summary>
        Public Function KeyOfThread(threadId As String) As String
            Return KeyOf(allItems.LastOrDefault(Function(m) m.ThreadId = threadId))
        End Function

        ''' <summary>Uus või veel sõnumiteta vestlus valitud inimestega või kanalil.</summary>
        Public Function Draft(members As IEnumerable(Of String), Optional topicId As String = "") As ChatConversation
            Dim key As String
            Dim others = If(members, Enumerable.Empty(Of String)()).Select(Function(m) Fold(m)).Where(Function(m) m <> "").Distinct().ToList()
            If topicId <> "" Then
                key = ChannelKey(topicId)
            ElseIf others.Where(Function(m) m <> myAddress).Count() > 1 Then
                key = GroupKey(others.Concat({myAddress}))
            Else
                key = DirectKey(If(others.FirstOrDefault(Function(m) m <> myAddress), myAddress))
            End If
            Dim existing = Find(key)
            If existing IsNot Nothing Then Return existing
            Dim conversation As New ChatConversation With {.Key = key, .Pinned = pinnedKeys.Contains(key), .Muted = mutedKeys.Contains(key)}
            If topicId <> "" Then
                Dim name As String = Nothing
                conversation.Kind = ChatKind.Channel
                conversation.TopicId = topicId
                conversation.Title = "# " & If(topics.TryGetValue(topicId, name), name, topicId)
            ElseIf key.StartsWith("g:", StringComparison.Ordinal) Then
                conversation.Kind = ChatKind.Group
                conversation.Members = others.Where(Function(m) m <> myAddress).ToList()
                conversation.Title = GroupTitle(conversation.Members)
            Else
                conversation.Kind = ChatKind.Direct
                conversation.Members = New List(Of String) From {key.Substring(2)}
                conversation.Title = If(key.Substring(2) = myAddress, "Mina (märkmed)", PersonName(key.Substring(2)))
            End If
            Return conversation
        End Function

        ''' <summary>Vestluste loend valitud filtri ja otsinguga.</summary>
        Public Function Filtered(filter As ChatListFilter, Optional query As String = "") As List(Of ChatConversation)
            Dim q = If(query, "").Trim()
            Return list.Where(Function(c)
                                  Select Case filter
                                      Case ChatListFilter.Unread
                                          If c.Unread = 0 Then Return False
                                      Case ChatListFilter.Groups
                                          If c.Kind <> ChatKind.Group Then Return False
                                      Case ChatListFilter.Channels
                                          If c.Kind <> ChatKind.Channel Then Return False
                                      Case ChatListFilter.Unsolved
                                          If Not c.Unsolved Then Return False
                                      Case ChatListFilter.Direct
                                          If c.Kind <> ChatKind.Direct Then Return False
                                  End Select
                                  Return q = "" OrElse Contains(c.Title, q) OrElse c.Messages.Any(Function(m) Matches(m, q))
                              End Function).ToList()
        End Function

        ''' <summary>Postkast: teemad kaustas (saabunud, saadetud, arhiiv), uuemad ees.</summary>
        Public Function Mail(folder As ChatMailFolder, Optional query As String = "", Optional drawingsOnly As Boolean = False,
                             Optional starredOnly As Boolean = False, Optional unreadOnly As Boolean = False) As List(Of ChatThread)
            Dim q = If(query, "").Trim()
            Dim result As New List(Of ChatThread)
            Dim source = allItems.Where(Function(m)
                                            Select Case folder
                                                Case ChatMailFolder.All : Return True
                                                Case ChatMailFolder.Archive : Return m.Archived
                                                Case Else : Return Not m.Archived
                                            End Select
                                        End Function)
            For Each group In source.GroupBy(Function(m) m.ThreadId & "|" & keys(m))
                Dim messages = group.ToList()
                Dim shown = Latest(messages, folder)
                If shown Is Nothing Then Continue For
                Dim first = messages(0)
                Dim key = keys(shown)
                Dim conversation = If(Find(key), NewConversation(key, shown))
                Dim thread As New ChatThread With {.Id = shown.ThreadId, .Messages = messages, .Latest = shown, .ConversationKey = key,
                    .ConversationTitle = conversation.Title, .Unread = messages.Where(Function(m) IsUnread(m)).Count(),
                    .Title = If(messages.Select(Function(m) m.Title).LastOrDefault(Function(t) t <> ""), If(FirstLine(first.Text) <> "", FirstLine(first.Text), "(pealkirjata)"))}
                If drawingsOnly AndAlso Not thread.IsDrawing Then Continue For
                If starredOnly AndAlso Not thread.Starred Then Continue For
                If unreadOnly AndAlso thread.Unread = 0 Then Continue For
                If q <> "" AndAlso Not (Contains(thread.Title, q) OrElse Contains(thread.ConversationTitle, q) OrElse messages.Any(Function(m) Matches(m, q))) Then Continue For
                result.Add(thread)
            Next
            Return result.OrderByDescending(Function(t) t.Latest.Sent).ThenByDescending(Function(t) t.Latest.Id, StringComparer.Ordinal).ToList()
        End Function

        Private Function Latest(messages As List(Of ChatItem), folder As ChatMailFolder) As ChatItem
            Select Case folder
                Case ChatMailFolder.Inbox
                    Return If(messages.Any(Function(m) IsIncoming(m)), messages(messages.Count - 1), Nothing)
                Case ChatMailFolder.Sent
                    Return messages.LastOrDefault(Function(m) m.Mine)
                Case Else
                    Return messages(messages.Count - 1)
            End Select
        End Function

        ''' <summary>Vestluse ajajoon päeva- ja teemaeraldajatega; unreadFrom = esimese uue sõnumi tunnus.</summary>
        Public Function Timeline(messages As IEnumerable(Of ChatItem), Optional unreadFrom As String = Nothing,
                                 Optional today As DateTime = Nothing) As List(Of ChatRow)
            Dim now = If(today = Nothing, DateTime.Now, today)
            Dim rows As New List(Of ChatRow)
            Dim previous As ChatItem = Nothing
            Dim lastMessageRow As ChatRow = Nothing
            For Each item In If(messages, Enumerable.Empty(Of ChatItem)())
                Dim separated = False
                If previous Is Nothing OrElse previous.Sent.Date <> item.Sent.Date Then
                    rows.Add(New ChatRow With {.Kind = ChatRowKind.Day, .Text = DayLabel(item.Sent, now)})
                    separated = True
                End If
                If unreadFrom IsNot Nothing AndAlso item.Id = unreadFrom Then
                    rows.Add(New ChatRow With {.Kind = ChatRowKind.NewMessages, .Text = "Uued sõnumid"})
                    separated = True
                End If
                If item.Title <> "" AndAlso (previous Is Nothing OrElse previous.ThreadId <> item.ThreadId) Then
                    rows.Add(New ChatRow With {.Kind = ChatRowKind.Subject, .Text = item.Title, .Item = item})
                    separated = True
                End If
                Dim continues = Not separated AndAlso previous IsNot Nothing AndAlso Fold(previous.FromEmail) = Fold(item.FromEmail) AndAlso
                    previous.FromName = item.FromName AndAlso previous.ToOperator = item.ToOperator AndAlso
                    previous.ThreadId = item.ThreadId AndAlso (item.Sent - previous.Sent).TotalMinutes < 5
                If continues AndAlso lastMessageRow IsNot Nothing Then lastMessageRow.LastOfRun = False
                lastMessageRow = New ChatRow With {.Kind = ChatRowKind.Message, .Item = item, .FirstOfRun = Not continues, .LastOfRun = True}
                rows.Add(lastMessageRow)
                previous = item
            Next
            Return rows
        End Function

        ''' <summary>Kuhu vastus läheb. newSubject = uus teema selle pealkirjaga; muidu vastus replyItem-ile (vaikimisi viimasele).</summary>
        Public Function PlanReply(conversation As ChatConversation, Optional replyItem As ChatItem = Nothing,
                                  Optional newSubject As String = Nothing) As ChatSendPlan
            Dim plan As New ChatSendPlan
            Select Case conversation.Kind
                Case ChatKind.Channel
                    plan.Topic = conversation.TopicId
                Case ChatKind.Group
                    plan.Recipients = New List(Of String)(conversation.Members)
                Case Else
                    plan.ToEmail = conversation.Members.FirstOrDefault()
            End Select
            If newSubject IsNot Nothing Then
                plan.Title = newSubject.Trim()
                Return plan
            End If
            Dim target = If(replyItem, conversation.Latest)
            If target Is Nothing Then Return plan
            plan.Title = target.Title
            ' Otsesõnum ei saa jätkata teemat, mis on vahepeal rühmavestluseks muutunud: NAS nõuaks kõiki liikmeid. Alusta uus.
            If conversation.Kind = ChatKind.Direct AndAlso allItems.Any(Function(m) m.ThreadId = target.ThreadId AndAlso m.IsGroup) Then Return plan
            plan.ReplyTo = target.Id
            Return plan
        End Function

        ' ---- abifunktsioonid ----

        ' NAS-i tekstipiirid on baitides (api.php): õ, ä ja kirillitsa täht võtab kaks baiti.
        Public Const TitleByteLimit As Integer = 200
        Public Const TextByteLimit As Integer = 8000
        Public Const NoteByteLimit As Integer = 2000
        Public Const ChannelNameByteLimit As Integer = 90

        Public Shared Function ByteLength(text As String) As Integer
            Return Encoding.UTF8.GetByteCount(If(text, ""))
        End Function

        ''' <summary>Lõikab teksti baidipiiri sisse ilma tähte või emotikoni poolitamata.</summary>
        Public Shared Function CutBytes(text As String, maxBytes As Integer) As String
            Dim value = If(text, "")
            If ByteLength(value) <= maxBytes Then Return value
            Dim builder As New StringBuilder()
            Dim used = 0
            Dim elements = StringInfo.GetTextElementEnumerator(value)
            While elements.MoveNext()
                Dim element = elements.GetTextElement()
                used += Encoding.UTF8.GetByteCount(element)
                If used > maxBytes Then Exit While
                builder.Append(element)
            End While
            Return builder.ToString()
        End Function

        ''' <summary>Sama kuju mis NAS-il (api.php fold): väiketäheks ainult ASCII ja õ, ä, ö, ü, š, ž. E-postita kasutaja võti on nimi;
        ''' kirillitsa või É väiketäheks tegemine siin, aga mitte NAS-is, ei leiaks saajat.</summary>
        Public Shared Function Fold(email As String) As String
            Dim chars = If(email, "").Trim().ToCharArray()
            For i = 0 To chars.Length - 1
                Dim c = chars(i)
                If c >= "A"c AndAlso c <= "Z"c Then
                    chars(i) = ChrW(AscW(c) + 32)
                Else
                    Dim index = "ÕÄÖÜŠŽ".IndexOf(c)
                    If index >= 0 Then chars(i) = "õäöüšž"(index)
                End If
            Next
            Return New String(chars)
        End Function

        ''' <summary>Aadresside võrdlus Fold-i järgi (nagu NAS-il): OrdinalIgnoreCase loeks ka É/é või kirillitsa sama kasutajaks.</summary>
        Public Shared ReadOnly Addresses As IEqualityComparer(Of String) = New AddressComparer()

        Private NotInheritable Class AddressComparer
            Implements IEqualityComparer(Of String)

            Public Function SameAddress(x As String, y As String) As Boolean Implements IEqualityComparer(Of String).Equals
                Return Fold(x) = Fold(y)
            End Function

            Public Function AddressHash(value As String) As Integer Implements IEqualityComparer(Of String).GetHashCode
                Return Fold(value).GetHashCode(StringComparison.Ordinal)
            End Function
        End Class

        Public Shared Function DirectKey(other As String) As String
            Return "u:" & Fold(other)
        End Function

        Public Shared Function GroupKey(members As IEnumerable(Of String)) As String
            Return "g:" & String.Join(",", members.Select(Function(m) Fold(m)).Where(Function(m) m <> "").Distinct().OrderBy(Function(m) m, StringComparer.Ordinal))
        End Function

        Public Shared Function ChannelKey(topicId As String) As String
            Return "c:" & topicId
        End Function

        Public Shared Function FirstLine(text As String) As String
            Dim value = If(text, "").Trim()
            Dim lineEnd = value.IndexOfAny({ChrW(10), ChrW(13)})
            Return If(lineEnd < 0, value, value.Substring(0, lineEnd).TrimEnd())
        End Function

        ''' <summary>Nimi ilma operaatorita ("painutaja · Tõnu" → "painutaja").</summary>
        ''' <summary>
        ''' Jagatud konto otsevestluse nimerida: "Nimi" (kirjutas konto töötaja), "Sina → Nimi" (adresseeritud töötajale),
        ''' "→ Nimi" (teine pool kirjutas sellele töötajale). Tühi, kui sõnumil töötajaid pole.
        ''' </summary>
        Public Shared Function OperatorLine(item As ChatItem, Optional selfWord As String = "Sina") As String
            If item Is Nothing OrElse (item.FromOperator = "" AndAlso item.ToOperator = "") Then Return ""
            Dim who = If(item.FromOperator <> "", item.FromOperator, If(item.Mine, selfWord, ""))
            Return (who & If(item.ToOperator = "", "", " → " & item.ToOperator)).Trim()
        End Function

        ''' <summary>
        ''' 1.18.0 (kasutaja 23.12.2026: "saaks saata igast asju, teksti faile, zip kausta"): vestlusesse saab lisada mis tahes faili,
        ''' välja arvatud programmid ja skriptid – need käivituksid saaja arvutis topeltklõpsuga. ZIP-i pakituna võib ka neid saata.
        ''' Sama loend on NAS-is (api.php SHARE_BLOCKED_EXT).
        ''' </summary>
        Public Shared ReadOnly BlockedExtensions As String() = {".exe", ".com", ".bat", ".cmd", ".scr", ".pif", ".msi", ".msp", ".msix", ".appx",
            ".ps1", ".psm1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".hta", ".lnk", ".url", ".reg", ".dll", ".sys", ".cpl", ".msc", ".jar",
            ".application", ".gadget", ".php", ".phtml", ".phar"}

        Public Shared Function IsBlockedFile(name As String) As Boolean
            Dim value = If(name, "").Trim().TrimEnd("."c, " "c)
            Dim dot = value.LastIndexOf("."c)
            Return dot >= 0 AndAlso BlockedExtensions.Contains(value.Substring(dot).ToLowerInvariant())
        End Function

        Public Shared Function BaseName(name As String) As String
            Dim value = If(name, "")
            Dim separator = value.IndexOf(" · ", StringComparison.Ordinal)
            Return If(separator < 0, value, value.Substring(0, separator))
        End Function

        Public Shared Function FirstName(name As String) As String
            Dim value = If(name, "").Trim()
            Dim operatorAt = value.IndexOf(" · ", StringComparison.Ordinal)
            If operatorAt >= 0 Then Return value.Substring(operatorAt + 3).Trim()
            If value.Contains("@"c) AndAlso Not value.Contains(" "c) Then value = value.Substring(0, value.IndexOf("@"c))
            Dim space = value.IndexOf(" "c)
            Return If(space < 0, value, value.Substring(0, space))
        End Function

        ''' <summary>Avatari tähed: kahe esimese sõna algustähed.</summary>
        Public Shared Function Initials(name As String) As String
            Dim value = BaseName(name).Replace("#", "").Trim()
            If value.Contains("@"c) AndAlso Not value.Contains(" "c) Then value = value.Substring(0, value.IndexOf("@"c))
            Dim words = value.Split({" "c, "."c, "_"c, ","c}, StringSplitOptions.RemoveEmptyEntries).
                Where(Function(w) Char.IsLetterOrDigit(w(0))).Take(2).ToList()
            If words.Count = 0 Then Return "?"
            Return String.Concat(words.Select(Function(w) Char.ToUpper(w(0), CultureInfo.CurrentCulture)))
        End Function

        Private Shared ReadOnly Palette As String() = {"#2f80c2", "#2f9e6e", "#b8456b", "#8e5cc4", "#d9822b", "#3a8f99", "#c94f4f", "#5b7a99", "#6f8a2a", "#a86a3d"}

        ''' <summary>Püsiv avatari värv võtme (aadress, rühm, kanal) järgi, mõlemas kliendis sama.</summary>
        Public Shared Function AvatarColor(key As String) As String
            Dim hash As UInteger = 2166136261UI
            For Each ch In If(key, "").ToLowerInvariant()
                hash = CUInt(((hash Xor CUInt(AscW(ch))) * 16777619UL) And &HFFFFFFFFUL)
            Next
            Return Palette(CInt(hash Mod CUInt(Palette.Length)))
        End Function

        Private Shared ReadOnly Weekdays As String() = {"Pühapäev", "Esmaspäev", "Teisipäev", "Kolmapäev", "Neljapäev", "Reede", "Laupäev"}
        Private Shared ReadOnly ShortDays As String() = {"P", "E", "T", "K", "N", "R", "L"}

        Public Shared Function DayLabel(time As DateTime, now As DateTime) As String
            Dim age = (now.Date - time.Date).Days
            If age <= 0 Then Return "Täna"
            If age = 1 Then Return "Eile"
            If age > 1 AndAlso age < 7 Then Return Weekdays(CInt(time.DayOfWeek))
            Return time.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)
        End Function

        Public Shared Function ListTime(time As DateTime, now As DateTime) As String
            Dim age = (now.Date - time.Date).Days
            If age <= 0 Then Return time.ToString("HH:mm", CultureInfo.InvariantCulture)
            If age = 1 Then Return "eile"
            If age < 7 Then Return ShortDays(CInt(time.DayOfWeek))
            Return time.ToString(If(time.Year = now.Year, "dd.MM", "dd.MM.yy"), CultureInfo.InvariantCulture)
        End Function

        ''' <summary>Postkasti kuupäevarühm (nagu Outlookis).</summary>
        Public Shared Function MailGroup(time As DateTime, now As DateTime) As String
            Dim day = time.Date, today = now.Date
            If day >= today Then Return "Täna"
            If day = today.AddDays(-1) Then Return "Eile"
            Dim monday = today.AddDays(-((CInt(today.DayOfWeek) + 6) Mod 7))
            If day >= monday Then Return "Sellel nädalal"
            If day >= monday.AddDays(-7) Then Return "Möödunud nädalal"
            If day.Year = today.Year AndAlso day.Month = today.Month Then Return "Sellel kuul"
            Return "Vanemad"
        End Function

        Private Shared Function Contains(text As String, query As String) As Boolean
            Return If(text, "").Contains(query, StringComparison.CurrentCultureIgnoreCase)
        End Function

        Private Shared Function Matches(item As ChatItem, query As String) As Boolean
            Return Contains(item.Title, query) OrElse Contains(item.Text, query) OrElse Contains(item.FromName, query) OrElse Contains(item.ToName, query) OrElse
                item.Files.Any(Function(f) Contains(f.Name, query))
        End Function
    End Class
End Namespace
