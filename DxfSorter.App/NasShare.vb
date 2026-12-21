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

    Friend Class SharePerson
        Public Property Email As String = ""
        Public Property Name As String = ""
        Public Property Admin As Boolean
        Public Overrides Function ToString() As String
            Return If(Name <> "", Name, Email) & If(Admin, " (programmeerija / administraator)", "")
        End Function
    End Class

    Friend Class ShareFile
        Public Property Index As Integer
        Public Property FileName As String = ""
        Public Property Size As Long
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
        Public Property DoneNote As String = ""
        Public Property Files As New List(Of ShareFile)
        Public Property Job As JsonObject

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
                                         suggestion As Boolean, replyTo As String, Optional reuseFrom As String = Nothing) As Task(Of String)
        Dim id = DateTime.Now.ToString("yyyyMMdd-HHmmss", Globalization.CultureInfo.InvariantCulture) & "-" & Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant()
        Dim index = 0
        For Each local In If(files, Array.Empty(Of String)())
            If Not File.Exists(local) Then Continue For
            Dim bytes = File.ReadAllBytes(local)
            Dim parts = Math.Max(1, CInt(Math.Ceiling(bytes.Length / CDbl(UploadPart))))
            For part = 0 To parts - 1
                Dim offset = part * UploadPart
                Dim count = Math.Min(UploadPart, bytes.Length - offset)
                Dim url = "api.php?a=share_upload&id=" & id & "&n=" & index.ToString() & "&name=" & Uri.EscapeDataString(Path.GetFileName(local)) &
                    "&part=" & part.ToString() & "&last=" & If(part = parts - 1, "1", "0")
                Using content As New ByteArrayContent(bytes, offset, count)
                    content.Headers.ContentType = New Headers.MediaTypeHeaderValue("application/octet-stream")
                    Using response = Await NasAccount.FileClient().PostAsync(url, content)
                        If Not response.IsSuccessStatusCode Then
                            Dim text = Await response.Content.ReadAsStringAsync()
                            Throw New NasAccount.NasException(ReplyError(text, "Joonise üleslaadimine ebaõnnestus (" & CInt(response.StatusCode).ToString() & ")"), CInt(response.StatusCode))
                        End If
                    End Using
                End Using
            Next
            index += 1
            If index >= 4 Then Exit For
        Next
        Dim body As New JsonObject From {
            {"id", id}, {"to", toEmail}, {"title", title}, {"question", question}, {"suggestion", suggestion},
            {"reply_to", If(replyTo, "")}, {"version", GetType(NasShare).Assembly.GetName().Version.ToString(3)}, {"computer", Environment.MachineName},
            {"reuse_files", If(reuseFrom, "")}, {"job", If(job?.DeepClone(), New JsonObject())}}
        Await NasAccount.SendAsync("share_send", body, post:=True)
        Return id
    End Function

    Friend Async Function ShareListAsync() As Task(Of (Messages As List(Of ShareMessage), Unread As Integer))
        Dim reply = Await NasAccount.SendAsync("share_list")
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
            Dim reply = Await NasAccount.SendAsync("share_unread")
            Dim latest = reply("latest")
            Dim text = If(latest Is Nothing, "", JsonText(latest, "title") & " · " & JsonText(latest, "from"))
            Return (JsonNumber(reply, "unread"), text)
        Catch ex As Exception When TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException
            Return (-1, ex.Message)
        End Try
    End Function

    ''' <summary>Sõnum koos Painutuse seadistusega; saajal märgitakse loetuks.</summary>
    Friend Async Function ShareGetAsync(id As String) As Task(Of ShareMessage)
        Dim reply = Await NasAccount.SendAsync("share_get&id=" & Uri.EscapeDataString(id))
        Return ReadMessage(reply("message"))
    End Function

    ''' <summary>Sõnumi joonised kohalikku kausta; tagastab failiteed (failide järjekorras).</summary>
    Friend Async Function ShareDownloadAsync(message As ShareMessage) As Task(Of List(Of String))
        Dim folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DxfSorter", "Jagatud", message.Id)
        Directory.CreateDirectory(folder)
        Dim result As New List(Of String)
        For Each item In message.Files.OrderBy(Function(f) f.Index)
            Dim target = Path.Combine(folder, Path.GetFileName(item.FileName))
            If Not File.Exists(target) OrElse New FileInfo(target).Length <> item.Size Then
                Using response = Await NasAccount.LargeFileClient().GetAsync("api.php?a=share_download&id=" & Uri.EscapeDataString(message.Id) & "&n=" & item.Index.ToString())
                    If Not response.IsSuccessStatusCode Then Throw New NasAccount.NasException("Joonise allalaadimine ebaõnnestus (" & CInt(response.StatusCode).ToString() & ")", CInt(response.StatusCode))
                    Dim bytes = Await response.Content.ReadAsByteArrayAsync()
                    Dim temp = target & ".nas-tmp"
                    File.WriteAllBytes(temp, bytes)
                    File.Move(temp, target, True)
                End Using
            End If
            result.Add(target)
        Next
        Return result
    End Function

    ''' <summary>1.13.57: sõnum kaob minu postkastist (teisel jääb); kui mõlemad kustutasid, kustutab NAS selle koos joonistega.</summary>
    Friend Async Function ShareDeleteAsync(id As String) As Task
        Await NasAccount.SendAsync("share_delete", New JsonObject From {{"id", id}}, post:=True)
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
            .IsRead = JsonFlag(item, "read"), .Mine = JsonFlag(item, "mine"), .Archived = JsonFlag(item, "archived"), .Done = JsonFlag(item, "done"), .DoneNote = JsonText(item, "done_note"),
            .Job = TryCast(item?("job"), JsonObject)}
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
        Dim value = node?(key)
        If value Is Nothing OrElse value.GetValueKind() <> JsonValueKind.Number Then Return 0
        Return CInt(Math.Min(Integer.MaxValue, value.GetValue(Of Double)()))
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
