Imports System.Globalization
Imports DxfSorter.Chat

''' <summary>1.28.1 (Jüri 24.12.2026: "vaata üle painutus osa ja chat ning testi"): vestluste ühine loogika (ChatBoard), mida
''' kasutavad Windowsi aken ja veeb – sõnumite rühmitamine otse-, rühma- ja kanalivestlusteks, lugemata arv, arhiiv, postkasti
''' kaustad, ajajoon, vastuse plaan, tekstipiirid baitides ja keelatud failid. Seni ei olnud sellel ühtegi kontrolli.
''' Kõik andmed on väljamõeldud; NAS-i ei pöörduta.</summary>
Friend Module ChatBoardRegression
    Private Const Me1 As String = "juhataja@example.test"
    Private Const Bender As String = "Painutus@Example.Test"
    Private Const Checker As String = "kontroll@example.test"

    Private Sub Expect(condition As Boolean, message As String)
        If Not condition Then Throw New Exception("Vestlused: " & message)
    End Sub

    Public Sub Run()
        Dim day = New DateTime(2026, 12, 21, 9, 0, 0)
        Dim make = Function(id As String, fromEmail As String, toEmail As String, minutes As Integer, text As String) As ChatItem
                       Return New ChatItem With {.Id = id, .FromEmail = fromEmail, .ToEmail = toEmail, .Sent = day.AddMinutes(minutes), .Text = text,
                           .Mine = ChatBoard.Fold(fromEmail) = Me1, .FromName = fromEmail, .ToName = toEmail}
                   End Function
        Dim everyone = {Me1, Bender, Checker}
        Dim items As New List(Of ChatItem)
        ' Otsevestlus jagatud kontoga (kirjutab töötaja "Mart"); aadress on NAS-is teise suurtähtedega.
        items.Add(make("a1", Bender, Me1, 0, "Tere" & vbLf & "teine rida"))
        Dim reply = make("a2", Me1, Bender, 2, "Vastus")
        reply.Thread = "a1" : reply.ReplyTo = "a1" : reply.IsRead = True
        items.Add(reply)
        For Each late In {("a3", 3), ("a4", 4)}
            Dim more = make(late.Item1, Bender, Me1, late.Item2, "Lisan mõõdu " & late.Item1)
            more.Thread = "a1" : more.FromOperator = "Mart"
            items.Add(more)
        Next
        ' Rühmavestlus (kolm osalejat) ja minu vastus.
        Dim asked = make("g1", Checker, "", 60, "Kes teeb?")
        asked.Title = "Partii 7" : asked.GroupMembers.AddRange(everyone)
        items.Add(asked)
        Dim answered = make("g2", Me1, "", 61, "Mina teen.")
        answered.Thread = "g1" : answered.Title = "Partii 7" : answered.IsRead = True : answered.GroupMembers.AddRange(everyone)
        items.Add(answered)
        ' Kanal (lahendatud teema), arhiveeritud otsesõnum ja märge iseendale.
        Dim channel = make("c1", Bender, "", 120, "Laser seisab kella 13-ni.")
        channel.Topic = "general" : channel.ToName = "Üldine" : channel.State = "solved"
        items.Add(channel)
        Dim old = make("x1", Checker, Me1, 180, "Vana küsimus")
        old.Archived = True
        items.Add(old)
        Dim note = make("n1", Me1, Me1, 210, "Meelespea: telli V16")
        note.IsRead = True
        items.Add(note)

        Dim names As New Dictionary(Of String, String) From {{Bender, "Painutus"}, {Checker, "Kontroll Näide"}}
        Dim board As New ChatBoard(Me1, items.AsEnumerable().Reverse(), names, New Dictionary(Of String, String) From {{"general", "Üldine"}},
                                   pinned:={ChatBoard.ChannelKey("general")}, stars:={"a3"})

        ' ---- vestluste loend ----
        Dim list = board.Conversations
        Expect(list.Count = 4, "neli vestlust (otse, rühm, kanal, märkmed; ainult arhiveeritud sõnumiga vestlust loendis ei ole), saadi " & list.Count)
        Dim direct = board.Find(ChatBoard.DirectKey("PAINUTUS@example.test"))
        Dim group = board.Find(ChatBoard.GroupKey(everyone))
        Dim general = board.Find(ChatBoard.ChannelKey("general"))
        Dim notes = board.Find(ChatBoard.DirectKey(Me1))
        Expect(direct IsNot Nothing AndAlso group IsNot Nothing AndAlso general IsNot Nothing AndAlso notes IsNot Nothing, "vestluse võti ei sõltu aadressi suurtähtedest")
        Expect(list(0) Is general AndAlso list(1) Is notes AndAlso list(2) Is group AndAlso list(3) Is direct,
               "järjekord: kinnitatud kanal ees, siis viimase sõnumi järgi; saadi " & String.Join(" | ", list.Select(Function(c) c.Title)))
        Expect(direct.Kind = ChatKind.Direct AndAlso direct.Title = "Painutus" AndAlso direct.Messages.Count = 4 AndAlso direct.Unread = 3 AndAlso
               direct.Messages.Select(Function(m) m.Id).SequenceEqual({"a1", "a2", "a3", "a4"}), "otsevestlus: nimi inimeste loendist, neli sõnumit ajajärjekorras, kolm lugemata")
        Expect(direct.Preview = "Mart: Lisan mõõdu a4", "jagatud konto eelvaates on kirjutaja nimi, saadi " & direct.Preview)
        Expect(group.Kind = ChatKind.Group AndAlso group.Title = "Kontroll, Painutus" AndAlso group.Members.SequenceEqual({Checker, "painutus@example.test"}) AndAlso
               group.Unread = 1 AndAlso group.Preview = "Sina: Mina teen.", "rühmavestlus: teised osalejad, pealkiri eesnimedest ja eelvaade; saadi " & group.Title & " · " & group.Preview)
        Expect(general.Kind = ChatKind.Channel AndAlso general.Title = "# Üldine" AndAlso general.Pinned AndAlso general.Unread = 1 AndAlso Not general.Unsolved AndAlso
               general.Preview = "Painutus: Laser seisab kella 13-ni.", "kanal: nimi, kinnitus, lahendatud teema; eelvaade " & general.Preview)
        Expect(notes.Title = "Mina (märkmed)" AndAlso notes.Unread = 0, "märge iseendale ei ole lugemata")
        Expect(board.Unread = 5, "lugemata kokku 5 (arhiveeritud ja loetud ei loe), saadi " & board.Unread)
        Expect(board.Filtered(ChatListFilter.Unread).Count = 3 AndAlso board.Filtered(ChatListFilter.Groups).Single() Is group AndAlso
               board.Filtered(ChatListFilter.Channels).Single() Is general AndAlso board.Filtered(ChatListFilter.Direct).Count = 2 AndAlso
               board.Filtered(ChatListFilter.Unsolved).Count = 3 AndAlso board.Filtered(ChatListFilter.All, " partii ").Single() Is group AndAlso
               board.Filtered(ChatListFilter.All, "V16").Single() Is notes, "loendi filtrid ja otsing (pealkiri, tekst)")

        ' ---- postkast ----
        Dim inbox = board.Mail(ChatMailFolder.Inbox)
        Expect(inbox.Select(Function(t) t.Id).SequenceEqual({"n1", "c1", "g1", "a1"}), "postkast: teemad uuemad ees, saadi " & String.Join(",", inbox.Select(Function(t) t.Id)))
        Dim firstThread = inbox.Last()
        Expect(firstThread.Messages.Count = 4 AndAlso firstThread.Unread = 3 AndAlso firstThread.Title = "Tere" AndAlso firstThread.Latest.Id = "a4" AndAlso firstThread.Starred AndAlso
               firstThread.ConversationTitle = "Painutus", "postkasti teema: sõnumid, lugemata, pealkiri esimesest reast, tärn")
        Expect(board.Mail(ChatMailFolder.Sent).Select(Function(t) t.Latest.Id).SequenceEqual({"n1", "g2", "a2"}), "saadetud: teema viimane oma sõnum")
        Dim archive = board.Mail(ChatMailFolder.Archive)
        Expect(archive.Count = 1 AndAlso archive(0).Id = "x1" AndAlso archive(0).ConversationTitle = "Kontroll Näide", "arhiiv: arhiveeritud teema koos vestluse nimega")
        Expect(board.Mail(ChatMailFolder.Inbox, unreadOnly:=True).Count = 3 AndAlso board.Mail(ChatMailFolder.All, starredOnly:=True).Single().Id = "a1" AndAlso
               board.Mail(ChatMailFolder.All).Count = 5 AndAlso board.Mail(ChatMailFolder.Inbox, "laser").Single().Id = "c1", "postkasti filtrid (lugemata, tärniga, kõik, otsing)")

        ' ---- ajajoon ----
        Dim rows = board.Timeline(direct.Messages, unreadFrom:="a3", today:=day.AddDays(1))
        Expect(rows.Select(Function(r) r.Kind).SequenceEqual({ChatRowKind.Day, ChatRowKind.Message, ChatRowKind.Message, ChatRowKind.NewMessages, ChatRowKind.Message, ChatRowKind.Message}),
               "ajajoon: päev, kaks sõnumit, uute sõnumite eraldaja, kaks sõnumit; saadi " & String.Join(",", rows.Select(Function(r) r.Kind.ToString())))
        Expect(rows(0).Text = "Eile" AndAlso rows(1).FirstOfRun AndAlso rows(2).FirstOfRun AndAlso rows(4).FirstOfRun AndAlso Not rows(4).LastOfRun AndAlso
               Not rows(5).FirstOfRun AndAlso rows(5).LastOfRun, "ajajoon: sama kirjutaja järjestikused sõnumid on üks rühm, eraldaja alustab uue")

        ' ---- vastuse plaan ----
        Dim toDirect = board.PlanReply(direct)
        Expect(toDirect.ToEmail = "painutus@example.test" AndAlso toDirect.ReplyTo = "a4" AndAlso toDirect.Recipients Is Nothing AndAlso toDirect.Topic = "", "vastus otsevestluses läheb viimasele sõnumile")
        Dim toGroup = board.PlanReply(group)
        Expect(toGroup.Recipients.SequenceEqual(group.Members) AndAlso toGroup.ReplyTo = "g2" AndAlso toGroup.Title = "Partii 7" AndAlso toGroup.ToEmail = "", "vastus rühmas läheb kõigile teistele osalejatele")
        Expect(board.PlanReply(general).Topic = "general" AndAlso board.PlanReply(direct, newSubject:="  Uus teema ").Title = "Uus teema" AndAlso
               board.PlanReply(direct, newSubject:="Uus").ReplyTo = "", "kanali vastus ja uus teema")
        Expect(board.Draft({Bender}) Is direct AndAlso board.Draft({Checker, Bender}) Is group AndAlso board.Draft(Array.Empty(Of String)(), "general") Is general AndAlso
               board.Draft({"uus@example.test"}).Kind = ChatKind.Direct AndAlso board.Draft({"uus@example.test"}).Title = "uus@example.test" AndAlso
               board.Draft({"uus@example.test", Checker}).Kind = ChatKind.Group, "uus vestlus leiab olemasoleva vestluse ja teeb puuduva")
        Expect(board.KeyOfThread("g1") = group.Key AndAlso board.KeyOf(old) = ChatBoard.DirectKey(Checker) AndAlso board.KeyOfThread("puudub") = "", "teema ja arhiveeritud sõnumi vestluse võti")

        ' ---- tekst, nimed, failid, ajamärgid ----
        Expect(ChatBoard.Fold(" ÕÄÖÜŠŽ@X.EE ") = "õäöüšž@x.ee" AndAlso ChatBoard.Fold("Émile") = "Émile" AndAlso ChatBoard.Addresses.Equals("A@B.ee", "a@b.EE") AndAlso
               Not ChatBoard.Addresses.Equals("É@b.ee", "é@b.ee"), "aadressi kuju nagu NAS-is (väiketäheks ainult ASCII ja eesti tähed)")
        Expect(ChatBoard.ByteLength("õ") = 2 AndAlso ChatBoard.CutBytes("õõõ", 5) = "õõ" AndAlso ChatBoard.CutBytes("ab", 5) = "ab" AndAlso
               ChatBoard.CutBytes("a" & Char.ConvertFromUtf32(&H1F600) & "b", 4) = "a" AndAlso ChatBoard.CutBytes(Nothing, 3) = "", "tekstipiir baitides ei poolita tähte ega emotikoni")
        Expect(ChatBoard.IsBlockedFile("paigaldus.EXE") AndAlso ChatBoard.IsBlockedFile("skript.ps1. ") AndAlso Not ChatBoard.IsBlockedFile("joonised.zip") AndAlso
               Not ChatBoard.IsBlockedFile("detail.step") AndAlso Not ChatBoard.IsBlockedFile("ilma laiendita"), "keelatud on programmid ja skriptid, muu fail on lubatud")
        Expect(ChatBoard.FirstName("painutaja · Tõnu") = "Tõnu" AndAlso ChatBoard.BaseName("painutaja · Tõnu") = "painutaja" AndAlso ChatBoard.FirstName("mari.maasikas@example.test") = "mari.maasikas" AndAlso
               ChatBoard.Initials("Mari Maasikas") = "MM" AndAlso ChatBoard.Initials("# Üldine") = "Ü" AndAlso ChatBoard.Initials("") = "?", "nimed ja avatari tähed")
        Expect(ChatBoard.AvatarColor("A@b.ee") = ChatBoard.AvatarColor("a@B.EE") AndAlso ChatBoard.AvatarColor("a@b.ee").StartsWith("#", StringComparison.Ordinal) AndAlso
               ChatBoard.AvatarColor(Nothing).Length = 7, "avatari värv on püsiv ega sõltu suurtähtedest")
        Dim now = New DateTime(2026, 12, 23, 15, 0, 0)   ' kolmapäev
        Expect(ChatBoard.DayLabel(now, now) = "Täna" AndAlso ChatBoard.DayLabel(now.AddDays(-1), now) = "Eile" AndAlso ChatBoard.DayLabel(now.AddDays(-2), now) = "Esmaspäev" AndAlso
               ChatBoard.DayLabel(now.AddDays(-7), now) = "16.12.2026" AndAlso ChatBoard.DayLabel(now.AddHours(20), now) = "Täna", "päeva silt ajajoonel")
        Expect(ChatBoard.ListTime(now.AddHours(-2), now) = "13:00" AndAlso ChatBoard.ListTime(now.AddDays(-1), now) = "eile" AndAlso ChatBoard.ListTime(now.AddDays(-3), now) = "P" AndAlso
               ChatBoard.ListTime(now.AddDays(-30), now) = "23.11" AndAlso ChatBoard.ListTime(now.AddYears(-1), now) = "23.12.25", "aeg vestluste loendis")
        Expect(ChatBoard.MailGroup(now, now) = "Täna" AndAlso ChatBoard.MailGroup(now.AddDays(-1), now) = "Eile" AndAlso ChatBoard.MailGroup(now.AddDays(-2), now) = "Sellel nädalal" AndAlso
               ChatBoard.MailGroup(now.AddDays(-3), now) = "Möödunud nädalal" AndAlso ChatBoard.MailGroup(now.AddDays(-10), now) = "Sellel kuul" AndAlso
               ChatBoard.MailGroup(now.AddDays(-40), now) = "Vanemad", "postkasti kuupäevarühmad")
        Dim file As New ChatFile With {.Name = "Detail.STP", .Size = 1536}
        Expect(file.KindLabel = "STEP" AndAlso file.IsDrawingFile AndAlso Not file.IsImage AndAlso file.SizeText = "2 KB" AndAlso
               New ChatFile With {.Name = ChatFile.PreviewName}.IsPreview AndAlso New ChatFile With {.Name = "märkmed"}.KindLabel = "FAIL", "manuse liik ja suurus")
        Console.WriteLine("PASS: vestlused (ChatBoard): otse-, rühma- ja kanalivestlused, lugemata arv, arhiiv, postkasti kaustad, ajajoon, vastuse plaan, tekstipiirid baitides, keelatud failid, ajamärgid.")
    End Sub
End Module
