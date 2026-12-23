Imports System.Collections.Generic
Imports System.Drawing
Imports System.IO
Imports System.Linq
Imports System.Text.Json.Nodes
Imports System.Threading.Tasks
Imports System.Windows.Forms
Imports DxfSorter.Chat

''' <summary>
''' Vestlusakna enesetest (--clean-smoke-test): kõik andmed on väljamõeldud, NAS-i ei pöörduta. Iga vaade kontrollitakse ja
''' salvestatakse pildina väljundkausta (vestlused*.png).
''' </summary>
Partial Friend NotInheritable Class ShareInboxForm
    Private Const SampleMe As String = "projektijuht@example.test"
    Private Const SampleOperator As String = "operaator@example.test"
    Private Const SampleWorkshop As String = "tootmine@example.test"
    Private Const SampleChecker As String = "kontroll@example.test"

    Friend Shared Async Function CheckDiscussionAsync(owner As Form, input As String, outputFolder As String) As Task
        Dim markedPath = Path.Combine(outputFolder, "joonise-margistus.png")
        Dim chatVersion = NasShare.ChatVersion
        Try
            NasShare.ChatVersion = 2
            Using dialog As New ShareInboxForm(False, fetchOnLoad:=False,
                                               previewPath:=Function(message, attachment) Task.FromResult(Of String)(
                                                   If(attachment.IsPreview OrElse Not File.Exists(input), markedPath, input)))
                dialog.LoadSample()
                dialog.Show(owner)
                Application.DoEvents()
                Await dialog.CheckViewsAsync(outputFolder)
            End Using
            Await CheckEmbeddedAsync(owner, input, outputFolder, markedPath)
            CheckProgramFiles()
        Finally
            NasShare.ChatVersion = chatVersion
        End Try
    End Function

    ''' <summary>1.19.0: ainult vestluste režiimi vaade – sama aken põhiakna sisse põimituna täidab ala, avab vestluse ja kaob
    ''' sulgemisel põhiaknast.</summary>
    Private Shared Async Function CheckEmbeddedAsync(owner As Form, input As String, outputFolder As String, markedPath As String) As Task
        Using host As New Form With {.Text = "Lehemeister — Vestlused", .Size = New Size(1320, 860), .StartPosition = FormStartPosition.CenterScreen, .ShowInTaskbar = False}
            Dim area As New Panel With {.Dock = DockStyle.Fill}
            host.Controls.Add(area)
            Dim view As New ShareInboxForm(False, fetchOnLoad:=False,
                                           previewPath:=Function(message, attachment) Task.FromResult(Of String)(
                                               If(attachment.IsPreview OrElse Not File.Exists(input), markedPath, input)))
            view.UseEmbedded(host)
            view.LoadSample()
            area.Controls.Add(view)
            view.Show()
            host.Show(owner)
            Application.DoEvents()
            Require(Not view.TopLevel AndAlso view.Dock = DockStyle.Fill AndAlso view.Size = area.ClientSize, "Põimitud vestluste vaade peab täitma põhiakna ala.")
            Dim direct = view.board.Find(ChatBoard.DirectKey(SampleOperator))
            Require(direct IsNot Nothing, "Otsevestlus puudub (põimitud vaade).")
            view.OpenConversation(direct)
            Require(view.composer.Visible, "Põimitud vaates peab saama sõnumit kirjutada.")
            Await view.SaveViewAsync(outputFolder, "vestlused-pohiaknas.png")
            view.Close()
            Require(view.IsDisposed AndAlso area.Controls.Count = 0, "Suletud põimitud vaade peab põhiaknast kaduma.")
        End Using
    End Function

    Private Async Function CheckViewsAsync(outputFolder As String) As Task
        ' Tühi kanal: teema ja sõnumi väli on kohe olemas.
        chipChoice(RailView.Chats) = "channels"
        RefreshList(keepScroll:=False)
        OpenConversation(board.Draft(Array.Empty(Of String)(), "general"))
        Require(timeline.MessageCount = 0 AndAlso composer.Visible AndAlso headerBar.Title.Contains("Üldine"),
                "Tühi kanal peab näitama päist ja sõnumi välja.")
        Require(searchBox.Width >= LogicalToDeviceUnits(140), "Vestluste otsing peab olema nähtav kohe avamisel.")
        Await SaveViewAsync(outputFolder, "vestlused-tuhi.png")

        ' Kanali vestlus: joonisega küsimus, vastus, reaktsioon.
        chipChoice(RailView.Chats) = "all"
        RefreshList(keepScroll:=False)
        Dim channel = board.Find(ChatBoard.ChannelKey("drawings"))
        Require(channel IsNot Nothing, "Kanali vestlus puudub.")
        OpenConversation(channel)
        Require(timeline.MessageCount = 3 AndAlso tabBar.Has("files"), "Kanali vestluses peab olema kolm sõnumit ja manuste sakk.")
        Await SaveViewAsync(outputFolder, "vestlused.png")

        ' 1.20.0: sõnumi teksti saab kopeerida sõnumi kõrval olevast nupust ja valida eraldi aknas (lõikelauda siin ei muudeta).
        Dim copyItem = timeline.CheckCopyTool()
        Require(copyItem IsNot Nothing, "Tekstiga sõnumi kõrval peab olema teksti kopeerimise nupp.")
        Using textWindow = MessageTextWindow(copyItem)
            textWindow.StartPosition = FormStartPosition.Manual
            textWindow.Location = New Point(Left + (Width - textWindow.Width) \ 2, Top + Height - textWindow.Height - LogicalToDeviceUnits(60))
            textWindow.Show(Me)
            Await Task.Delay(150)
            Dim shown = textWindow.Controls.OfType(Of Panel)().SelectMany(Function(panel) panel.Controls.OfType(Of TextBox)()).FirstOrDefault()
            Require(shown IsNot Nothing AndAlso shown.ReadOnly AndAlso shown.Text.Replace(vbCrLf, vbLf) = ChatTimeline.MessageText(copyItem).Replace(vbCrLf, vbLf),
                    "Sõnumi teksti aknas peab olema sama tekst valitavana.")
            AppTheme.CheckButtonLayout(textWindow)
            Await SaveViewAsync(outputFolder, "vestlused-teksti-kopeerimine.png")
        End Using

        ' Manused: vaikimisi märgitud joonis, varasema sõnumi teine fail avaneb originaalina.
        ShowTab("files")
        Require(fileList.SelectedId = "question|1", "Manustes peab olema vaikimisi valitud märgitud joonis.")
        Await WaitForAsync(Function() filePreview.HasImage, "Märgitud eelvaadet ei kuvatud.")
        fileList.SelectedId = "question|0"
        ShowSelectedFile()
        Await WaitForAsync(Function() shownFileId = "question|0" AndAlso filePreview.HasImage, "Varasema sõnumi manus peab avanema vestluse juures.")
        fileList.SelectedId = "question|1"
        ShowSelectedFile()
        Await WaitForAsync(Function() shownFileId = "question|1" AndAlso filePreview.HasImage, "Märgitud joonist ei avatud uuesti.")
        Await SaveViewAsync(outputFolder, "vestlused-manused.png")

        ' Painutuse andmed eraldi sakis.
        Dim direct = board.Find(ChatBoard.DirectKey(SampleOperator))
        Require(direct IsNot Nothing, "Otsevestlus puudub.")
        OpenConversation(direct)
        Await SaveViewAsync(outputFolder, "vestlused-otse.png")
        ShowTab("bend")
        Require(bendView.Visible AndAlso Not chatPage.Visible, "Painutuse andmed peavad avanema eraldi vaates.")
        Await WaitForAsync(Function() bendView.HasPicture, "Painutuse pilti ei kuvatud.")
        Require(bendView.CanOpen, "Painutuse andmetest peab saama detaili programmis avada.")
        Await SaveViewAsync(outputFolder, "vestlused-painutuse-andmed.png")

        ' Rühmavestlus.
        Dim group = board.Conversations.FirstOrDefault(Function(c) c.Kind = ChatKind.Group)
        Require(group IsNot Nothing, "Rühmavestlus puudub.")
        OpenConversation(group)
        Await SaveViewAsync(outputFolder, "vestlused-ruhm.png")

        ' Postkast: teema koos vastustega.
        SelectView(RailView.Mail)
        Dim threads = board.Mail(ChatMailFolder.Inbox)
        Require(threads.Count > 0, "Postkast on tühi.")
        OpenThread(If(threads.FirstOrDefault(Function(t) t.Id = "question"), threads(0)))
        Require(composer.Visible AndAlso composer.Reply IsNot Nothing, "Teemas peab vastus olema eeltäidetud.")
        Await SaveViewAsync(outputFolder, "vestlused-postkast.png")

        SelectView(RailView.Drawings)
        Dim drawingThreads = board.Mail(ChatMailFolder.Inbox, drawingsOnly:=True)
        If drawingThreads.Count > 0 Then OpenThread(If(drawingThreads.FirstOrDefault(Function(t) t.Id = "question"), drawingThreads(0)))
        Await SaveViewAsync(outputFolder, "vestlused-joonised.png")

        SelectView(RailView.Starred)
        Await SaveViewAsync(outputFolder, "vestlused-tarniga.png")

        SelectView(RailView.Suggestions)
        Require(suggestionList.Count > 0, "Ettepanekud puuduvad.")
        OpenSuggestion(suggestionList(0))
        Require(doneButton.Visible, "Tegemata ettepanekul peab olema tehtuks märkimise nupp.")
        Await SaveViewAsync(outputFolder, "vestlused-ettepanekud.png")
    End Function

    ' "Ava programmis": lisamanused (pildid, tabelid) ei tohi joonise avamist takistada.
    Private Shared Sub CheckProgramFiles()
        Dim names = Function(job As String(), files As String()) As String
                        Dim message As New NasShare.ShareMessage With {.Job = New JsonObject()}
                        If job.Length > 0 Then message.Job("files") = New JsonArray(job.Select(Function(n) CType(JsonValue.Create(n), JsonNode)).ToArray())
                        For Each file In files
                            AddFile(message, file, 10)
                        Next
                        Return String.Join(" ", MainForm.ProgramFiles(message).Select(Function(f) f.FileName))
                    End Function
        Require(names({"Näidis.step"}, {"foto.png", "tabel.xlsx", "Näidis.step", "Näidis.pdf"}) = "Näidis.step", "Ava programmis: saatja joonis.")
        Require(names({}, {"foto.png", "Näidis.pdf", "Näidis.dxf"}) = "Näidis.dxf Näidis.pdf", "Ava programmis: DXF ja PDF paar.")
        Require(names({}, {"Näidis.pdf", "foto.png", "Näidis.stp"}) = "Näidis.stp", "Ava programmis: eelistus STEP.")
        Require(names({}, {"foto.png"}) = "", "Ava programmis: joonist pole.")
    End Sub

    Private Shared Sub Require(condition As Boolean, message As String)
        If Not condition Then Throw New InvalidOperationException(message)
    End Sub

    Private Shared Async Function WaitForAsync(ready As Func(Of Boolean), message As String) As Task
        For attempt = 1 To 200
            Application.DoEvents()
            If ready() Then Return
            Await Task.Delay(50)
        Next
        Throw New InvalidOperationException(message)
    End Function

    Private Async Function SaveViewAsync(outputFolder As String, name As String) As Task
        Await WaitForAsync(Function() Not timeline.LoadingPictures, "Vestluse pildid jäid laadima.")
        PerformLayout()
        Application.DoEvents()
        AppTheme.CheckButtonLayout(Me)
        Using picture As New Bitmap(Width, Height)
            DrawToBitmap(picture, New Rectangle(Point.Empty, Size))
            picture.Save(Path.Combine(outputFolder, name), Imaging.ImageFormat.Png)
        End Using
    End Function

    ''' <summary>Väljamõeldud kasutajad, kanalid ja sõnumid.</summary>
    Private Sub LoadSample()
        myEmail = SampleMe
        isAdmin = True
        people = New List(Of NasShare.SharePerson) From {
            New NasShare.SharePerson With {.Email = SampleOperator, .Name = "Näidisoperaator"},
            New NasShare.SharePerson With {.Email = SampleWorkshop, .Name = "Näidistootmine"},
            New NasShare.SharePerson With {.Email = SampleChecker, .Name = "Näidiskontrolör"},
            New NasShare.SharePerson With {.Email = SampleMe, .Name = "Näidisprojektijuht"}}
        topics = New List(Of NasShare.ShareTopic) From {
            New NasShare.ShareTopic With {.Id = "production", .Name = "Tootmine"},
            New NasShare.ShareTopic With {.Id = "drawings", .Name = "Joonised ja mõõdud", .Parent = "production"},
            New NasShare.ShareTopic With {.Id = "general", .Name = "Üldine"}}
        onlineUsers = New HashSet(Of String)(StringComparer.Ordinal) From {SampleOperator}
        Dim now = Date.Today.AddHours(Math.Max(9, DateTime.Now.Hour))

        Dim question = Sample("question", SampleOperator, "Näidisoperaator", now.AddMinutes(-42), "Ava kaugus servast",
                              "Palun vaata märgitud ava. Kas jääb vähemalt 12 mm servast?")
        question.Topic = "drawings"
        question.ToName = "Joonised ja mõõdud"
        question.IsDrawing = True
        question.ListedMarkedDrawing = "Kinnitusplaat.dxf"
        question.ListedMarkedPage = 1
        question.Job = New JsonObject From {{"kind", "drawing"}, {"marked_file", "Kinnitusplaat.dxf"}, {"marked_page", 1}}
        AddFile(question, "Võrdlusjoonis.dxf", 48_200)
        AddFile(question, "Kinnitusplaat.dxf", 61_900)
        AddFile(question, NasShare.SharePreviewName, 120_400)
        Require(question.PreviewFor(question.Files(0)) Is Nothing AndAlso question.PreviewFor(question.Files(1)) Is question.Files(2),
                "Märgitud eelvaade tuleb siduda õige joonisega.")

        Dim reply = Sample("reply", SampleMe, "Näidisprojektijuht", now.AddMinutes(-40), question.Title, "Vaatan joonise üle.")
        reply.Thread = question.Id
        reply.ReplyTo = question.Id
        reply.Topic = "drawings"
        reply.ToName = question.ToName
        reply.IsDrawing = True
        reply.Mine = True
        reply.Seen.Add("Näidisoperaator")
        reply.Reactions.Add(New ChatReaction With {.Emoji = "👍", .Name = "Näidisoperaator"})

        Dim older = Sample("older", SampleWorkshop, "Näidistootmine", now.AddHours(-3), "Detaili serva mõõt",
                           "Täpsustame detaili serva mõõtu. Joonise järgi 45 mm, partiis on 44,6 mm.")
        older.Topic = "drawings"
        older.ToName = question.ToName
        older.IsDrawing = True
        older.IsRead = False
        older.State = "active"
        older.Reactions.Add(New ChatReaction With {.Emoji = "👀", .Name = "Näidiskontrolör"})

        Dim bend = Sample("bend", SampleOperator, "Näidisoperaator", now.AddMinutes(-25), "Tööriistade sobivus",
                          "Palun kontrolli valitud tööriistu enne partii alustamist.")
        bend.State = "solved"
        bend.StateBy = "Näidisprojektijuht"
        bend.Job = New JsonObject From {{"machine", "Xpert 150"}, {"material", "S355MC"}, {"thickness", 3.0},
            {"name", "Kinnitusplaat"}, {"summary", "Kinnitusplaat · S355MC 3 mm · Xpert 150"}, {"verdict", "Kontroll läbitud"},
            {"tools", "P05R-155 · V16-30"}}
        bend.Bend = ("Kinnitusplaat · S355MC 3 mm · Xpert 150", "Kontroll läbitud", "", "P05R-155 · V16-30")
        AddFile(bend, "Kinnitusplaat.step", 240_000)
        AddFile(bend, NasShare.SharePreviewName, 98_000)

        Dim answer = Sample("answer", SampleMe, "Näidisprojektijuht", now.AddMinutes(-20), "Vastus: Tööriistade sobivus",
                            "Sobivad. V16 on õige, alusta. Täpsem info: https://example.test/pink")
        answer.Thread = bend.Id
        answer.ReplyTo = bend.Id
        answer.ToEmail = SampleOperator
        answer.ToName = "Näidisoperaator"
        answer.Mine = True
        answer.IsDrawing = True
        answer.IsPlain = True
        answer.Seen.Add("Näidisoperaator")
        answer.State = "solved"

        Dim group1 = Sample("group", SampleChecker, "Näidiskontrolör", now.AddMinutes(-90), "Uus partii",
                            "Homme alustame uut partiid. Kes programmi ette valmistab?")
        group1.GroupMembers.AddRange({SampleMe, SampleOperator, SampleChecker})
        group1.ThreadMembers.AddRange(group1.GroupMembers)
        group1.IsDrawing = True
        group1.IsPlain = True
        Dim group2 = Sample("group-reply", SampleMe, "Näidisprojektijuht", now.AddMinutes(-85), "Uus partii",
                            "Mina teen. Saadan programmi õhtuks.")
        group2.Thread = group1.Id
        group2.ReplyTo = group1.Id
        group2.GroupMembers.AddRange(group1.GroupMembers)
        group2.ThreadMembers.AddRange(group1.GroupMembers)
        group2.IsDrawing = True
        group2.IsPlain = True
        group2.Mine = True
        group2.Reactions.Add(New ChatReaction With {.Emoji = "👍", .Name = "Näidiskontrolör"})
        group2.Reactions.Add(New ChatReaction With {.Emoji = "👍", .Name = "Näidisoperaator"})

        Dim note = Sample("note", SampleChecker, "Näidiskontrolör", now.AddMinutes(-5), "Joonise kinnitus",
                          "Kas joonis on juba kinnitatud?")
        note.IsDrawing = True
        note.IsPlain = True
        note.IsRead = False

        allMessages = New List(Of NasShare.ShareMessage) From {older, question, reply, group1, group2, bend, answer, note}
        fullMessages.Clear()
        For Each message In allMessages
            fullMessages(message.Id) = message
        Next
        prefs = New NasShare.SharePrefs()
        prefs.Stars.Add(question.Id)
        prefs.Pinned.Add(ChatBoard.ChannelKey("drawings"))

        Dim idea = Sample("idea", SampleOperator, "Näidisoperaator", now.AddDays(-1), "Painutusjärjekorra printimine",
                          "Ettepanek: painutusjärjekord võiks olla eraldi lehel väljaprinditav.")
        idea.Suggestion = True
        suggestionList = New List(Of NasShare.ShareMessage) From {idea}
        suggestionsLoaded = True

        BuildRail()
        ApplyData()
    End Sub

    Private Shared Function Sample(id As String, fromEmail As String, fromName As String, sent As DateTime, title As String, text As String) _
        As NasShare.ShareMessage
        Return New NasShare.ShareMessage With {.Id = id, .Thread = id, .FromEmail = fromEmail, .FromName = fromName,
            .ToEmail = If(fromEmail = SampleMe, "", SampleMe), .ToName = If(fromEmail = SampleMe, "", "Näidisprojektijuht"),
            .Sent = sent, .Title = title, .Question = text, .IsRead = True, .Mine = fromEmail = SampleMe}
    End Function

    Private Shared Sub AddFile(message As NasShare.ShareMessage, name As String, size As Long)
        message.Files.Add(New NasShare.ShareFile With {.Index = message.Files.Count, .FileName = name, .Size = size})
    End Sub
End Class
