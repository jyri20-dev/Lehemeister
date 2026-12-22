Imports System.IO
Imports System.Net.Http
Imports System.Security.Cryptography
Imports System.Text.Json
Imports System.Text.Json.Nodes
Imports System.Threading.Tasks

''' <summary>
''' Jagatud painutused (kasutaja soov 21.12.2026): Painutuse detail koos küsimusega teisele kasutajale, tema vaatab, muudab,
''' kommenteerib ja saadab tagasi; märkega "parandusettepanek" näeb sõnumit ka administraator (Haldus → Ettepanekud).
''' NAS on vahejaam (api.php share_*): joonis(ed) laaditakse üles osadena, sõnum (pealkiri, küsimus, Painutuse seadistus) JSON-ina.
''' Saabunud joonised salvestatakse kausta %LOCALAPPDATA%\DxfSorter\Jagatud\&lt;sõnum&gt;.
''' </summary>
Friend Module NasShare
    Private Const UploadPart As Integer = 1024 * 1024
    Friend Const DrawingFileLimit As Integer = 10
    Friend Const BendAttachmentLimit As Integer = 4
    Friend Const AttachmentMaxBytes As Long = 100L * 1024 * 1024

    Friend Class ShareTopic
        Public Property Id As String = ""
        Public Property Name As String = ""
        Public Property Parent As String = ""
        Public Property Closed As Boolean
        Public Overrides Function ToString() As String
            Return Name & If(Closed, " · suletud", "")
        End Function
    End Class

    Friend Async Function ShareTopicsAsync() As Task(Of List(Of ShareTopic))
        Try
            Dim reply = Await NasAccount.SendAsync("share_topics")
            Return If(TryCast(reply("topics"), JsonArray), New JsonArray()).Select(
                Function(item) New ShareTopic With {.Id = JsonText(item, "id"), .Name = JsonText(item, "name"),
                    .Parent = JsonText(item, "parent"), .Closed = JsonFlag(item, "closed")}).ToList()
        Catch ex As NasAccount.NasException When ex.Status = 404 OrElse (ex.Status = 400 AndAlso ex.Message.StartsWith("Tundmatu toiming", StringComparison.OrdinalIgnoreCase))
            Return New List(Of ShareTopic)
        End Try
    End Function

    Friend Class SharePerson
        Public Property Email As String = ""
        Public Property Name As String = ""
        Public Property Admin As Boolean
        Public Overrides Function ToString() As String
            Return If(Name <> "", Name, Email) & If(Admin, " (programmeerija / administraator)", "")
        End Function
    End Class

    ''' <summary>1.13.61: detaili pilt (Painutuse vaade), mis saadetakse koos joonisega; Painutusse seda ei avata.</summary>
    Friend Const SharePreviewName As String = "eelvaade.png"

    Friend Class ShareFile
        Public Property Index As Integer
        Public Property FileName As String = ""
        Public Property Size As Long

        Public ReadOnly Property IsPreview As Boolean
            Get
                Return String.Equals(FileName, SharePreviewName, StringComparison.OrdinalIgnoreCase)
            End Get
        End Property
    End Class

    Friend Class ShareMessage
        Public Property Id As String = ""
        Public Property Thread As String = ""
        Public Property ReplyTo As String = ""
        Public Property Sent As DateTime
        Public Property FromEmail As String = ""
        Public Property FromName As String = ""
        Public Property ToEmail As String = ""
        Public Property ToName As String = ""
        Public Property Title As String = ""
        Public Property Question As String = ""
        Public Property Suggestion As Boolean
        Public Property IsRead As Boolean
        Public Property Mine As Boolean
        Public Property Done As Boolean
        ''' <summary>1.13.59: kasutaja arhiveeris (kaob saabunute ja saadetute alt, jääb NAS-i).</summary>
        Public Property Archived As Boolean
        ''' <summary>1.13.64: vestluse olek: waiting (ootel, kollane), active (pooleli, punane), solved (lahendatud, roheline).</summary>
        Public Property State As String = "waiting"
        Public Property StateBy As String = ""
        Public Property DoneNote As String = ""
        Public Property Files As New List(Of ShareFile)
        Public Property Job As JsonObject
        Public Property ListedMarkedDrawing As String = ""
        Public Property ListedMarkedPage As Integer
        Public Property IsDrawing As Boolean
        Public Property Topic As String = ""
        Public Property GroupMembers As New List(Of String)
        Public Property ThreadMembers As New List(Of String)

        Public ReadOnly Property IsGroup As Boolean
            Get
                Return GroupMembers.Count > 0
            End Get
        End Property

        Public ReadOnly Property MarkedDrawing As String
            Get
                Return If(Job Is Nothing, ListedMarkedDrawing, JsonText(Job, "marked_file"))
            End Get
        End Property

        Public ReadOnly Property MarkedPage As Integer
            Get
                Return Math.Max(1, If(Job Is Nothing, ListedMarkedPage, JsonNumber(Job, "marked_page")))
            End Get
        End Property

        Public Function PreviewFor(drawing As ShareFile) As ShareFile
            If drawing.IsPreview Then Return drawing
            If Not String.Equals(drawing.FileName, MarkedDrawing, StringComparison.OrdinalIgnoreCase) Then Return Nothing
            Return Files.FirstOrDefault(Function(file) file.IsPreview)
        End Function

        Public ReadOnly Property Sender As String
            Get
                Return If(FromName <> "", FromName, FromEmail)
            End Get
        End Property

        Public ReadOnly Property Receiver As String
            Get
                Return If(ToName <> "", ToName, ToEmail)
            End Get
        End Property
    End Class

    Friend Async Function SharePeopleAsync() As Task(Of List(Of SharePerson))
        Dim reply = Await NasAccount.SendAsync("people")
        Dim list As New List(Of SharePerson)
        For Each item In If(TryCast(reply("people"), JsonArray), New JsonArray())
            list.Add(New SharePerson With {.Email = JsonText(item, "email"), .Name = JsonText(item, "name"), .Admin = JsonFlag(item, "admin")})
        Next
        Return list
    End Function

    ''' <summary>Saadab sõnumi: esmalt failid osadena, siis sõnum. Tagastab sõnumi tunnuse.</summary>
    Friend Async Function ShareSendAsync(toEmail As String, title As String, question As String, job As JsonObject, files As IList(Of String),
                                         suggestion As Boolean, replyTo As String, Optional reuseFrom As String = Nothing,
                                         Optional progress As IProgress(Of String) = Nothing, Optional topic As String = "",
                                         Optional recipients As IEnumerable(Of String) = Nothing) As Task(Of String)
        If recipients IsNot Nothing Then
            Dim capabilities = Await NasAccount.SendAsync("share_topics")
            If Not JsonFlag(capabilities, "group_chat") Then Throw New IOException("Rühmavestluseks uuenda ka NAS-i veebipakett versioonile 1.13.73.")
        End If
        Dim id = DateTime.Now.ToString("yyyyMMdd-HHmmss", Globalization.CultureInfo.InvariantCulture) & "-" & Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant()
        Dim attachments = If(files, Array.Empty(Of String)())
        Dim drawing = JsonText(job, "kind") = "drawing"
        Dim previews = attachments.Where(Function(path) String.Equals(IO.Path.GetFileName(path), SharePreviewName, StringComparison.OrdinalIgnoreCase)).Count()
        If drawing AndAlso (attachments.Count - previews > DrawingFileLimit OrElse previews > 1) Then
            Throw New IOException("Jooniseküsimusele saab lisada kuni 10 faili ja ühe märgitud eelvaate.")
        End If
        If Not drawing AndAlso attachments.Count > BendAttachmentLimit Then
            Throw New IOException("Ühes painutuse sõnumis saab olla kuni neli manust.")
        End If
        For Each local In attachments
            Dim info As New FileInfo(local)
            If Not info.Exists Then Throw New FileNotFoundException("Manus on teisaldatud või eemaldatud.", local)
            If info.Length > AttachmentMaxBytes Then Throw New IOException(info.Name & " on suurem kui 100 MB.")
        Next

        Dim buffer(UploadPart - 1) As Byte
        For index = 0 To attachments.Count - 1
            Dim local = attachments(index)
            Dim name = Path.GetFileName(local)
            progress?.Report($"Saadan {index + 1}/{attachments.Count} · {name}")
            Using stream As New FileStream(local, FileMode.Open, FileAccess.Read, FileShare.Read, UploadPart, FileOptions.Asynchronous Or FileOptions.SequentialScan)
                If stream.Length > AttachmentMaxBytes Then Throw New IOException(name & " on suurem kui 100 MB.")
                Dim remaining = stream.Length
                Dim part = 0
                Do
                    Dim count = CInt(Math.Min(remaining, UploadPart))
                    Await stream.ReadExactlyAsync(buffer.AsMemory(0, count))
                    remaining -= count
                    Dim url = "api.php?a=share_upload&id=" & id & "&n=" & index.ToString() & "&name=" & Uri.EscapeDataString(name) &
                        "&part=" & part.ToString() & "&last=" & If(remaining = 0, "1", "0")
                    Using content As New ByteArrayContent(buffer, 0, count)
                        content.Headers.ContentType = New Headers.MediaTypeHeaderValue("application/octet-stream")
                        Using response = Await NasAccount.LargeFileClient().PostAsync(url, content)
                            If Not response.IsSuccessStatusCode Then
                                Dim text = Await response.Content.ReadAsStringAsync()
                                Throw New NasAccount.NasException(name & " · " & ReplyError(text, "Manuse üleslaadimine ebaõnnestus (" & CInt(response.StatusCode).ToString() & ")"), CInt(response.StatusCode))
                            End If
                        End Using
                    End Using
                    part += 1
                Loop While remaining > 0
            End Using
        Next
        progress?.Report("Salvestan sõnumit NAS-i…")
        Dim recipientsBody As New JsonArray
        For Each recipient In If(recipients, Enumerable.Empty(Of String)())
            recipientsBody.Add(recipient)
        Next
        Dim body As New JsonObject From {
            {"id", id}, {"operator", NasAccount.CurrentOperator}, {"to", toEmail}, {"recipients", recipientsBody}, {"topic", topic}, {"title", title}, {"question", question}, {"suggestion", suggestion},
            {"reply_to", If(replyTo, "")}, {"version", GetType(NasShare).Assembly.GetName().Version.ToString(3)}, {"computer", Environment.MachineName},
            {"reuse_files", If(reuseFrom, "")}, {"job", If(job?.DeepClone(), New JsonObject())}}
        Await NasAccount.SendAsync("share_send", body, post:=True)
        Return id
    End Function

    Friend Async Function ShareListAsync() As Task(Of (Messages As List(Of ShareMessage), Unread As Integer))
        Dim reply = Await NasAccount.SendAsync("share_list&channels=1")
        Dim list = If(TryCast(reply("messages"), JsonArray), New JsonArray()).Select(Function(item) ReadMessage(item)).ToList()
        Return (list, JsonNumber(reply, "unread"))
    End Function

    Friend Async Function ShareSuggestionsAsync() As Task(Of List(Of ShareMessage))
        Dim reply = Await NasAccount.SendAsync("suggestions")
        Return If(TryCast(reply("suggestions"), JsonArray), New JsonArray()).Select(Function(item) ReadMessage(item)).ToList()
    End Function

    ''' <summary>Lugemata saabunud sõnumite arv ja viimase pealkiri (märgutuli). Ei viska erindit: kui NAS ei vasta, Count = -1 ja Latest = põhjus.</summary>
    Friend Async Function ShareUnreadAsync() As Task(Of (Count As Integer, Latest As String))
        Try
            Dim reply = Await NasAccount.SendAsync("share_unread&channels=1")
            Dim latest = reply("latest")
            Dim text = If(latest Is Nothing, "", JsonText(latest, "title") & " · " & JsonText(latest, "from"))
            Return (JsonNumber(reply, "unread"), text)
        Catch ex As Exception When TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException
            Return (-1, ex.Message)
        End Try
    End Function

    ''' <summary>Sõnum koos Painutuse seadistusega; saajal märgitakse loetuks.</summary>
    Friend Async Function ShareGetAsync(id As String, Optional markThread As Boolean = False) As Task(Of ShareMessage)
        Dim reply = Await NasAccount.SendAsync("share_get&id=" & Uri.EscapeDataString(id) & If(markThread, "&thread=1", ""))
        Return ReadMessage(reply("message"))
    End Function

    ''' <summary>Sõnumi joonised kohalikku kausta; tagastab failiteed (failide järjekorras).</summary>
    Friend Async Function ShareDownloadAsync(message As ShareMessage) As Task(Of List(Of String))
        Dim result As New List(Of String)
        ' Detaili pilt ei ole joonis: Painutusse lähevad ainult joonised.
        For Each item In message.Files.Where(Function(f) Not f.IsPreview).OrderBy(Function(f) f.Index)
            result.Add(Await ShareDownloadFileAsync(message, item))
        Next
        Return result
    End Function

    ''' <summary>Üks sõnumi fail kohalikku kausta (%LOCALAPPDATA%\DxfSorter\Jagatud\&lt;sõnum&gt;); juba olemas ja sama suur = ei laadi uuesti.</summary>
    Friend Async Function ShareDownloadFileAsync(message As ShareMessage, item As ShareFile) As Task(Of String)
        Dim folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DxfSorter", "Jagatud", message.Id)
        Directory.CreateDirectory(folder)
        Dim target = Path.Combine(folder, Path.GetFileName(item.FileName))
        If Not File.Exists(target) OrElse New FileInfo(target).Length <> item.Size Then
            Dim temporary = target & "." & Guid.NewGuid().ToString("N") & ".nas-tmp"
            Try
                Using timeout As New Threading.CancellationTokenSource(TimeSpan.FromMinutes(10))
                    Dim url = "api.php?a=share_download&id=" & Uri.EscapeDataString(message.Id) & "&n=" & item.Index.ToString()
                    Using response = Await NasAccount.LargeFileClient().GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                        If Not response.IsSuccessStatusCode Then Throw New NasAccount.NasException("Joonise allalaadimine ebaõnnestus (" & CInt(response.StatusCode).ToString() & ")", CInt(response.StatusCode))
                        Using output As New FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, useAsync:=True)
                            Await response.Content.CopyToAsync(output, timeout.Token)
                            If output.Length <> item.Size Then Throw New IOException("Manuse allalaadimine jäi pooleli.")
                        End Using
                    End Using
                End Using
                If Not File.Exists(target) OrElse New FileInfo(target).Length <> item.Size Then File.Move(temporary, target, True)
            Finally
                File.Delete(temporary)
            End Try
        End If
        Return target
    End Function

    ''' <summary>
    ''' 1.13.61 (kasutaja: "tagasi saata, kus saab lisada märkuse, mis muutus"): saadud ja saadetava Painutuse seadistuse erinevused
    ''' loetavalt (pink, materjal, paksus, tööriistad, mõõtude liik, painde pikkus, äärte arv, äärte mõõdud, nurgad ja suunad).
    ''' </summary>
    Friend Function DescribeJobChanges(before As JsonObject, after As JsonObject) As List(Of String)
        Dim changes As New List(Of String)
        If before Is Nothing OrElse after Is Nothing Then Return changes
        For Each item In {("machine", "Pink"), ("material", "Materjal"), ("die", "Matriits"), ("punch", "Tempel")}
            Dim a = JsonText(before, item.Item1), b = JsonText(after, item.Item1)
            If a <> b AndAlso b <> "" Then changes.Add(item.Item2 & ": " & If(a = "", "–", a) & " → " & b)
        Next
        Dim t0 = JsonDouble(before, "thickness"), t1 = JsonDouble(after, "thickness")
        If Double.IsFinite(t1) AndAlso (Not Double.IsFinite(t0) OrElse Math.Abs(t0 - t1) > 0.0001) Then changes.Add("Paksus: " & ShortNumber(t0) & " → " & ShortNumber(t1) & " mm")
        If JsonFlag(before, "inner") <> JsonFlag(after, "inner") Then changes.Add("Mõõdud: " & If(JsonFlag(after, "inner"), "välismõõdud → sisemõõdud", "sisemõõdud → välismõõdud"))
        Dim w0 = JsonDouble(before, "width"), w1 = JsonDouble(after, "width")
        If Double.IsFinite(w1) AndAlso (Not Double.IsFinite(w0) OrElse Math.Abs(w0 - w1) > 0.0001) Then changes.Add("Painde pikkus: " & ShortNumber(w0) & " → " & ShortNumber(w1) & " mm")
        Dim rows0 = If(TryCast(before("rows"), JsonArray), New JsonArray()), rows1 = If(TryCast(after("rows"), JsonArray), New JsonArray())
        If rows0.Count <> rows1.Count Then changes.Add("Äärte arv: " & rows0.Count.ToString() & " → " & rows1.Count.ToString())
        For i = 0 To Math.Min(rows0.Count, rows1.Count) - 1
            Dim name = "Äär " & (i + 1).ToString()
            Dim l0 = JsonText(rows0(i), "length"), l1 = JsonText(rows1(i), "length")
            If l0 <> l1 Then changes.Add(name & ": " & If(l0 = "", "–", l0) & " → " & l1 & " mm")
            If i < Math.Min(rows0.Count, rows1.Count) - 1 Then
                Dim a0 = JsonText(rows0(i), "angle"), a1 = JsonText(rows1(i), "angle")
                If a0 <> a1 Then changes.Add("P" & (i + 1).ToString() & " nurk: " & If(a0 = "", "–", a0) & "° → " & a1 & "°")
                Dim d0 = JsonText(rows0(i), "direction"), d1 = JsonText(rows1(i), "direction")
                If d0 <> d1 AndAlso d1 <> "" Then changes.Add("P" & (i + 1).ToString() & " suund: " & If(d0 = "", "–", d0) & " → " & d1)
            End If
        Next
        Return changes
    End Function

    Private Function JsonDouble(node As JsonNode, key As String) As Double
        Dim value = node?(key)
        If value Is Nothing OrElse value.GetValueKind() <> JsonValueKind.Number Then Return Double.NaN
        Return value.GetValue(Of Double)()
    End Function

    Private Function ShortNumber(value As Double) As String
        Return If(Double.IsFinite(value), value.ToString("0.##", Globalization.CultureInfo.CurrentCulture), "–")
    End Function

    ''' <summary>1.13.57: sõnum kaob minu postkastist (teisel jääb); kui mõlemad kustutasid, kustutab NAS selle koos joonistega.</summary>
    Friend Async Function ShareDeleteAsync(id As String) As Task
        Await NasAccount.SendAsync("share_delete", New JsonObject From {{"id", id}}, post:=True)
    End Function

    ''' <summary>1.13.64: kogu vestluse olek (waiting / active / solved).</summary>
    Friend Async Function ShareSetStateAsync(id As String, state As String) As Task
        Await NasAccount.SendAsync("share_state", New JsonObject From {{"id", id}, {"state", state}, {"operator", NasAccount.CurrentOperator}}, post:=True)
    End Function

    Friend Async Function ShareArchiveAsync(id As String, archived As Boolean) As Task
        Await NasAccount.SendAsync("share_archive", New JsonObject From {{"id", id}, {"archived", archived}}, post:=True)
    End Function

    Friend Async Function ShareMarkDoneAsync(id As String, note As String) As Task
        Await NasAccount.SendAsync("suggestion_done", New JsonObject From {{"id", id}, {"done", True}, {"note", If(note, "")}}, post:=True)
    End Function

    Private Function ReadMessage(item As JsonNode) As ShareMessage
        Dim message As New ShareMessage With {
            .Id = JsonText(item, "id"), .Thread = JsonText(item, "thread"), .ReplyTo = JsonText(item, "reply_to"),
            .Sent = DateTimeOffset.FromUnixTimeSeconds(JsonNumber(item, "time")).LocalDateTime,
            .FromEmail = JsonText(item?("from"), "email"), .FromName = JsonText(item?("from"), "name"),
            .ToEmail = JsonText(item?("to"), "email"), .ToName = JsonText(item?("to"), "name"),
            .Title = JsonText(item, "title"), .Question = JsonText(item, "question"), .Suggestion = JsonFlag(item, "suggestion"),
            .IsRead = JsonFlag(item, "read"), .Mine = JsonFlag(item, "mine"), .Archived = JsonFlag(item, "archived"),
            .State = If(JsonText(item, "state") = "", "waiting", JsonText(item, "state")), .StateBy = JsonText(item, "state_by"), .Done = JsonFlag(item, "done"), .DoneNote = JsonText(item, "done_note"),
            .Job = TryCast(item?("job"), JsonObject), .Topic = JsonText(item, "topic"),
            .ListedMarkedDrawing = JsonText(item, "marked_file"), .ListedMarkedPage = JsonNumber(item, "marked_page"),
            .IsDrawing = JsonText(item, "kind") = "drawing" OrElse JsonText(item?("job"), "kind") = "drawing"}
        For Each member In If(TryCast(item?("group_members"), JsonArray), New JsonArray())
            If member IsNot Nothing Then message.GroupMembers.Add(member.GetValue(Of String)())
        Next
        For Each member In If(TryCast(item?("thread_members"), JsonArray), New JsonArray())
            If member IsNot Nothing Then message.ThreadMembers.Add(member.GetValue(Of String)())
        Next
        For Each entry In If(TryCast(item?("files"), JsonArray), New JsonArray())
            message.Files.Add(New ShareFile With {.Index = JsonNumber(entry, "n"), .FileName = JsonText(entry, "name"), .Size = JsonNumber(entry, "size")})
        Next
        Return message
    End Function

    Private Function JsonText(node As JsonNode, key As String) As String
        Dim value = node?(key)
        If value Is Nothing OrElse value.GetValueKind() <> JsonValueKind.String Then Return ""
        Return value.GetValue(Of String)()
    End Function

    Private Function JsonFlag(node As JsonNode, key As String) As Boolean
        Dim value = node?(key)
        Return value IsNot Nothing AndAlso value.GetValueKind() = JsonValueKind.True
    End Function

    Private Function JsonNumber(node As JsonNode, key As String) As Integer
        Dim value = TryCast(node?(key), JsonValue)
        If value Is Nothing OrElse value.GetValueKind() <> JsonValueKind.Number Then Return 0
        Dim wholeNumber As Integer
        If value.TryGetValue(wholeNumber) Then Return wholeNumber
        Dim number As Double
        If Not value.TryGetValue(number) OrElse Not Double.IsFinite(number) Then Return 0
        Return CInt(Math.Clamp(number, Integer.MinValue, Integer.MaxValue))
    End Function

    Private Function ReplyError(json As String, fallback As String) As String
        Try
            Dim node = JsonNode.Parse(json)
            Dim message = JsonText(node, "error")
            Return If(message <> "", message, fallback)
        Catch ex As JsonException
            Return fallback
        End Try
    End Function
End Module
