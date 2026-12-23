Imports System.Drawing
Imports System.IO
Imports System.Net.Http
Imports System.Text
Imports System.Text.Json
Imports System.Text.Json.Nodes
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows.Forms

''' <summary>
''' Vigade logi NAS-is (kasutaja soov 15.12.2026): kui joonise avamine või töötlemine ebaõnnestub (Diagnostics.Record), saadetakse NAS-i
''' kirje – kasutaja, arvuti, versioon, tööülesanne, faili nimi, veateade ja logi väljavõte. Joonist ennast ei saadeta.
''' Kirje läheb esmalt järjekorda (%LOCALAPPDATA%\DxfSorter\nas-vead) ja saadetakse, kui NAS vastab ja kasutaja on sisse logitud.
''' </summary>
Friend Module NasErrorLog
    Private Const MaxQueued As Integer = 200
    ''' <summary>Kirjed, mida NAS vastu ei võtnud (1.13.32): järjekorra alamkaust, hoitakse viimased MaxRejected.</summary>
    Private Const RejectedFolder As String = "tagasi-lykatud"
    Private Const MaxRejected As Integer = 20
    Private flushing As Integer

    ''' <summary>Põhiakna aktiivne tööülesanne (Eralda detailid, Jooniste puhastaja, Painutus).</summary>
    Public Property CurrentTask As String = ""

    Private ReadOnly Property QueueFolder As String
        Get
            Return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DxfSorter", "nas-vead")
        End Get
    End Property

    ' 1.18.0 (kasutaja 23.12.2026, vealogi: sama uuenduste kontrolli viga 35 korda 20 minutiga, sama joonistusviga 15 korda mõne
    ' sekundiga): sama viga (kontekst, teade ja fail) läheb NAS-i kuni kord 5 minuti jooksul. Kohalikus logis on kõik korrad alles.
    Private Const RepeatMinutes As Integer = 5
    Private ReadOnly recentReports As New Dictionary(Of String, DateTime)(StringComparer.Ordinal)

    Private Function IsRepeat(context As String, message As String, filePath As String) As Boolean
        Dim key = If(context, "") & vbNullChar & If(message, "") & vbNullChar & If(filePath, "")
        SyncLock recentReports
            Dim now = DateTime.UtcNow
            Dim last As DateTime
            If recentReports.TryGetValue(key, last) AndAlso (now - last).TotalMinutes < RepeatMinutes Then Return True
            If recentReports.Count > 200 Then recentReports.Clear()
            recentReports(key) = now
            Return False
        End SyncLock
    End Function

    ''' <summary>Diagnostics.Record kutsub: kirje järjekorda ja saatmine taustal. Ei viska kunagi erindit.</summary>
    Public Sub Report(context As String, failure As Exception, filePath As String, logPath As String)
        Try
            If Not NasAccount.Required Then Return
            If IsRepeat(context, failure.Message, filePath) Then Return
            Directory.CreateDirectory(QueueFolder)
            Dim record As New JsonObject From {
                {"source", "windows"},
                {"time", DateTimeOffset.UtcNow.ToUnixTimeSeconds()},
                {"computer", Environment.MachineName},
                {"version", GetType(MainForm).Assembly.GetName().Version.ToString(3)},
                {"task", CurrentTask},
                {"context", context},
                {"file", If(filePath, "")},
                {"message", failure.Message},
                {"details", failure.ToString()},
                {"log", LogTail(logPath, 48 * 1024)}}
            Dim name = Path.Combine(QueueFolder, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") & "-" & Guid.NewGuid().ToString("N").Substring(0, 6) & ".json")
            WriteQueued(name, record)
            ' Järjekord ei kasva lõputult (NAS pikalt kättesaamatu).
            Dim queued = Directory.GetFiles(QueueFolder, "*.json").OrderBy(Function(f) f, StringComparer.Ordinal).ToList()
            For i = 0 To queued.Count - MaxQueued - 1
                File.Delete(queued(i))
            Next
            Dim ignored = FlushAsync()
        Catch ex As Exception
            Diagnostics.EventInfo("Vigade logi NAS-i", "Kirjet ei saanud järjekorda panna: " & ex.Message)
        End Try
    End Sub

    ''' <summary>
    ''' Logi NAS-i (kasutaja soov 16.12.2026: Windowsi programmid saadavad logi serverisse, admin näeb Haldus → Vead):
    ''' kasutaja nupp „Saada logi administraatorile“ (task "Logi") ja automaatselt kord päevas eelmise päeva hoiatused (task "Päevalogi").
    ''' Sama järjekord mis vigadel, liik "logi". Joonist ei saadeta, ainult logi tekst.
    ''' </summary>
    Public Sub SendLog(task As String, note As String, logPath As String, Optional maxBytes As Integer = 120 * 1024)
        Try
            If Not NasAccount.Required Then Return
            Directory.CreateDirectory(QueueFolder)
            Dim record As New JsonObject From {
                {"source", "windows"},
                {"kind", "logi"},
                {"time", DateTimeOffset.UtcNow.ToUnixTimeSeconds()},
                {"computer", Environment.MachineName},
                {"version", GetType(MainForm).Assembly.GetName().Version.ToString(3)},
                {"task", task},
                {"context", CurrentTask},
                {"file", ""},
                {"message", note},
                {"details", "Andmebaas: " & NasDataSync.LastStatus},
                {"log", LogTail(logPath, maxBytes)}}
            Dim name = Path.Combine(QueueFolder, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") & "-" & Guid.NewGuid().ToString("N").Substring(0, 6) & ".json")
            WriteQueued(name, record)
            Dim ignored = FlushAsync()
        Catch ex As Exception
            Diagnostics.EventInfo("Logi NAS-i", "Logi ei saanud järjekorda panna: " & ex.Message)
        End Try
    End Sub

    ''' <summary>Kord päevas: logikausta eelmiste käivituste hoiatused/vead (ridu „Hoiatus“, „Viga“, „VIGA“, „Error“) NAS-i.</summary>
    Public Sub SendDailyLog()
        Try
            If Not NasAccount.Required OrElse Not NasAccount.Online Then Return
            Dim marker = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DxfSorter", "nas-paevalogi.txt")
            If File.Exists(marker) AndAlso (DateTime.UtcNow - File.GetLastWriteTimeUtc(marker)).TotalHours < 24 Then Return
            Dim current = Diagnostics.LogPath
            Dim folder = Path.GetDirectoryName(current)
            If String.IsNullOrEmpty(folder) OrElse Not Directory.Exists(folder) Then Return
            Dim since = If(File.Exists(marker), File.GetLastWriteTimeUtc(marker), DateTime.UtcNow.AddDays(-1))
            Dim lines As New List(Of String)
            For Each file In Directory.GetFiles(folder, "*.log").Where(Function(f) Not String.Equals(f, current, StringComparison.OrdinalIgnoreCase) AndAlso IO.File.GetLastWriteTimeUtc(f) > since).OrderBy(Function(f) IO.File.GetLastWriteTimeUtc(f))
                For Each line In IO.File.ReadLines(file)
                    If line.IndexOf("hoiatus", StringComparison.OrdinalIgnoreCase) >= 0 OrElse line.IndexOf("viga", StringComparison.OrdinalIgnoreCase) >= 0 OrElse
                       line.IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0 OrElse line.IndexOf("exception", StringComparison.OrdinalIgnoreCase) >= 0 Then
                        lines.Add(Path.GetFileName(file) & ": " & line)
                    End If
                Next
            Next
            File.WriteAllText(marker, DateTime.Now.ToString("s"))
            If lines.Count = 0 Then Return
            Dim temp = Path.Combine(Path.GetTempPath(), "lehemeister-paevalogi.txt")
            File.WriteAllLines(temp, lines.Skip(Math.Max(0, lines.Count - 2000)))
            SendLog("Päevalogi", lines.Count.ToString() & " hoiatust/viga eelmistest käivitustest", temp, 96 * 1024)
            File.Delete(temp)
        Catch ex As Exception
            Diagnostics.EventInfo("Logi NAS-i", "Päevalogi ei saanud koostada: " & ex.Message)
        End Try
    End Sub

    Private Sub WriteQueued(path As String, record As JsonObject)
        Dim temporary = path & ".tmp"
        Try
            File.WriteAllText(temporary, record.ToJsonString(), New UTF8Encoding(False))
            File.Move(temporary, path)
        Finally
            File.Delete(temporary)
        End Try
    End Sub

    Private Function LogTail(logPath As String, maxBytes As Integer) As String
        Try
            If String.IsNullOrEmpty(logPath) OrElse Not File.Exists(logPath) Then Return ""
            Using stream As New FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite Or FileShare.Delete)
                Dim start = Math.Max(0L, stream.Length - maxBytes)
                stream.Seek(start, SeekOrigin.Begin)
                Using reader As New StreamReader(stream, Encoding.UTF8)
                    Dim text = reader.ReadToEnd()
                    If start > 0 Then
                        Dim lineStart = text.IndexOf(ControlChars.Lf)
                        If lineStart >= 0 Then text = text.Substring(lineStart + 1)
                    End If
                    Return text
                End Using
            End Using
        Catch ex As Exception
            Return "Logi ei saanud lugeda: " & ex.Message
        End Try
    End Function

    ''' <summary>Saadab järjekorras olevad kirjed (vanimad enne). Kui NAS ei vasta või seanss puudub, jäävad need järgmiseks korraks.</summary>
    Public Async Function FlushAsync() As Task
        If Interlocked.Exchange(flushing, 1) = 1 Then Return
        Try
            If Not NasAccount.Required OrElse Not NasAccount.Online OrElse NasAccount.UserName = "" Then Return
            If Not Directory.Exists(QueueFolder) Then Return
            For Each file In Directory.GetFiles(QueueFolder, "*.json").OrderBy(Function(f) f, StringComparer.Ordinal)
                Dim node As JsonNode
                Try
                    node = JsonNode.Parse(IO.File.ReadAllText(file))
                Catch ex As Exception When TypeOf ex Is JsonException OrElse TypeOf ex Is IOException
                    IO.File.Delete(file)
                    Continue For
                End Try
                Try
                    Await NasAccount.SendAsync("error_report", node, post:=True).ConfigureAwait(False)
                    IO.File.Delete(file)
                Catch ex As NasAccount.NasException When ex.Status = 413
                    SetAside(file, ex.Message)
                Catch ex As NasAccount.NasException When RejectedRecord(ex)
                    ' 1.13.32: NAS lükkas just selle kirje tagasi (nt 400 "Vigane kirje"). Enne jäi see järjekorra ette ja ükski
                    ' järgmine kirje ei jõudnud enam NAS-i: nüüd tõstetakse kõrvale ja jätkatakse järgmistega.
                    SetAside(file, ex.Message)
                End Try
                ' Vana NAS-i pakett (vigade logi veel pole) vastab 400 "Tundmatu toiming": siis jäävad kirjed järjekorda (Catch allpool).
            Next
        Catch ex As Exception
            ' NAS ei vasta, seanss aegus vms: kirjed jäävad järjekorda.
            Diagnostics.EventInfo("Vigade logi NAS-i", "Saatmine jäi ootele: " & ex.Message)
        Finally
            Interlocked.Exchange(flushing, 0)
        End Try
    End Function

    ''' <summary>
    ''' Kas NAS lükkas tagasi just selle kirje (1.13.32): 400 või 422, välja arvatud vana paketi 400 "Tundmatu toiming" (siis ei
    ''' võeta vastu ühtegi kirjet ja järjekord jääb ootele). 401/403/429 ja muud vastused ei ole kirje viga: saatmine jääb ootele.
    ''' </summary>
    Private Function RejectedRecord(failure As NasAccount.NasException) As Boolean
        If failure.Status <> 400 AndAlso failure.Status <> 422 Then Return False
        Return Not failure.Message.StartsWith("Tundmatu toiming", StringComparison.Ordinal)
    End Function

    ''' <summary>Tagasi lükatud kirje järjekorrast alamkausta (viimased MaxRejected jäävad uurimiseks alles). Ei viska erindit.</summary>
    Private Sub SetAside(queued As String, reason As String)
        Try
            Dim folder = Path.Combine(QueueFolder, RejectedFolder)
            Directory.CreateDirectory(folder)
            IO.File.Move(queued, Path.Combine(folder, Path.GetFileName(queued)), True)
            Dim kept = Directory.GetFiles(folder, "*.json").OrderBy(Function(f) f, StringComparer.Ordinal).ToList()
            For i = 0 To kept.Count - MaxRejected - 1
                IO.File.Delete(kept(i))
            Next
            Diagnostics.EventInfo("Vigade logi NAS-i", "NAS ei võtnud kirjet vastu (" & reason & "): tõstsin kõrvale kausta " & folder & " ja jätkan järgmistega.")
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            ' Kõrvale tõsta ei saanud: kirje kustutatakse, et see järjekorda ei blokeeriks.
            Try
                IO.File.Delete(queued)
            Catch inner As Exception When TypeOf inner Is IOException OrElse TypeOf inner Is UnauthorizedAccessException
            End Try
        End Try
    End Sub

    ' ---- Administraator ----

    Public Class ErrorRow
        Public Property Id As String
        Public Property Time As DateTime
        Public Property User As String
        Public Property Source As String
        Public Property Computer As String
        Public Property Version As String
        Public Property Task As String
        Public Property Context As String
        Public Property File As String
        Public Property Message As String
    End Class

    Private Function Text(node As JsonNode, key As String) As String
        Dim value = node?(key)
        If value Is Nothing Then Return ""
        Return If(value.GetValueKind() = JsonValueKind.String, value.GetValue(Of String)(), value.ToJsonString())
    End Function

    Public Async Function ListAsync(days As Integer, user As String, query As String) As Task(Of (Rows As List(Of ErrorRow), Users As List(Of String)))
        Dim reply = Await NasAccount.SendAsync("errors&days=" & days.ToString() & "&user=" & Uri.EscapeDataString(If(user, "")) & "&q=" & Uri.EscapeDataString(If(query, "")))
        Dim rows As New List(Of ErrorRow)
        For Each item In If(TryCast(reply("errors"), JsonArray), New JsonArray())
            Dim seconds As Long
            Long.TryParse(Text(item, "time"), seconds)
            rows.Add(New ErrorRow With {.Id = Text(item, "id"), .Time = DateTimeOffset.FromUnixTimeSeconds(seconds).LocalDateTime, .User = Text(item, "user"),
                .Source = Text(item, "source"), .Computer = Text(item, "computer"), .Version = Text(item, "version"), .Task = Text(item, "task"),
                .Context = Text(item, "context"), .File = Text(item, "file"), .Message = Text(item, "message")})
        Next
        Dim users = If(TryCast(reply("users"), JsonArray), New JsonArray()).Select(Function(u) u?.GetValue(Of String)()).Where(Function(u) Not String.IsNullOrEmpty(u)).ToList()
        Return (rows, users)
    End Function

    Public Async Function DetailAsync(id As String) As Task(Of String)
        Dim reply = Await NasAccount.SendAsync("error_get&id=" & Uri.EscapeDataString(id))
        Dim item = reply("error")
        Dim seconds As Long
        Long.TryParse(Text(item, "time"), seconds)
        Dim nl = Environment.NewLine
        Return "Aeg: " & DateTimeOffset.FromUnixTimeSeconds(seconds).LocalDateTime.ToString("dd.MM.yyyy HH:mm:ss") & nl &
            "Kasutaja: " & Text(item, "user") & " (" & Text(item, "login") & ")" & nl &
            "Kust: " & If(Text(item, "source") = "veeb", "veeb", "Windows") & " · arvuti " & Text(item, "computer") & " · " & Text(item, "ip") & " · versioon " & Text(item, "version") & nl &
            "Tööülesanne: " & Text(item, "task") & nl &
            "Toiming: " & Text(item, "context") & nl &
            "Fail: " & Text(item, "file") & nl & nl &
            "Viga: " & Text(item, "message") & nl & nl &
            "Üksikasjad:" & nl & Text(item, "details") & nl & nl &
            "Logi (lõpp):" & nl & Text(item, "log")
    End Function

    Public Async Function DeleteAsync(id As String) As Task
        Await NasAccount.SendAsync("errors_delete", If(id Is Nothing, CObj(New With {.all = True}), New With {.id = id}), post:=True)
    End Function
End Module

''' <summary>Administraatori aken: kasutajate vead NAS-is (kes, millal, mis failiga, mis viga).</summary>
Friend Class NasErrorsForm
    Inherits Form
    Private ReadOnly grid As New DataGridView With {.Dock = DockStyle.Fill, .AllowUserToAddRows = False, .AllowUserToDeleteRows = False, .RowHeadersVisible = False,
        .ReadOnly = True, .SelectionMode = DataGridViewSelectionMode.FullRowSelect, .MultiSelect = False, .AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill}
    Private ReadOnly detail As New TextBox With {.Dock = DockStyle.Fill, .Multiline = True, .ReadOnly = True, .ScrollBars = ScrollBars.Both, .WordWrap = False,
        .Font = New Font("Consolas", 9.0F)}
    Private ReadOnly userBox As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = 180}
    Private ReadOnly daysBox As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = 110}
    Private ReadOnly searchBox As New TextBox With {.Width = 220, .PlaceholderText = "Otsi faili või vea järgi"}
    Private ReadOnly message As New Label With {.AutoSize = True, .Margin = New Padding(8, 7, 0, 0)}
    Private ReadOnly refreshButton As New Button With {.Text = "Uuenda", .AutoSize = True, .Tag = "primary"}
    Private ReadOnly deleteButton As New Button With {.Text = "Kustuta valitud", .AutoSize = True}
    Private ReadOnly copyButton As New Button With {.Text = "Kopeeri", .AutoSize = True}
    Private rows As New List(Of NasErrorLog.ErrorRow)
    Private loading As Boolean

    Public Sub New()
        AppTheme.Initialize(Me)
        Text = "Kasutajate vead (NAS)"
        Size = New Size(1200, 760) : MinimumSize = New Size(800, 500)
        StartPosition = FormStartPosition.CenterParent
        Dim bar As New FlowLayoutPanel With {.Dock = DockStyle.Top, .AutoSize = True, .Padding = New Padding(12, 10, 12, 6), .WrapContents = True}
        bar.Controls.Add(New Label With {.Text = "Kasutaja", .AutoSize = True, .Margin = New Padding(0, 7, 4, 0)})
        bar.Controls.Add(userBox)
        bar.Controls.Add(New Label With {.Text = "Ajavahemik", .AutoSize = True, .Margin = New Padding(10, 7, 4, 0)})
        bar.Controls.Add(daysBox)
        bar.Controls.Add(searchBox)
        bar.Controls.Add(refreshButton)
        bar.Controls.Add(deleteButton)
        bar.Controls.Add(copyButton)
        bar.Controls.Add(message)
        daysBox.Items.AddRange({"1 päev", "7 päeva", "30 päeva", "90 päeva"})
        daysBox.SelectedIndex = 2
        userBox.Items.Add("Kõik kasutajad")
        userBox.SelectedIndex = 0
        grid.Columns.Add("Aeg", "Aeg") : grid.Columns("Aeg").FillWeight = 70
        grid.Columns.Add("Kasutaja", "Kasutaja") : grid.Columns("Kasutaja").FillWeight = 60
        grid.Columns.Add("Kust", "Kust") : grid.Columns("Kust").FillWeight = 55
        grid.Columns.Add("Too", "Tööülesanne") : grid.Columns("Too").FillWeight = 60
        grid.Columns.Add("Fail", "Fail") : grid.Columns("Fail").FillWeight = 110
        grid.Columns.Add("Viga", "Viga") : grid.Columns("Viga").FillWeight = 200
        Dim split As New SplitContainer With {.Dock = DockStyle.Fill, .Orientation = Orientation.Horizontal, .SplitterDistance = 330}
        split.Panel1.Controls.Add(grid)
        split.Panel2.Controls.Add(detail)
        Controls.Add(split)
        Controls.Add(bar)
        AppTheme.Apply(Me)
        AddHandler Shown, Async Sub() Await LoadAsync()
        AddHandler refreshButton.Click, Async Sub() Await LoadAsync()
        AddHandler searchBox.KeyDown, Async Sub(sender, e)
                                          If e.KeyCode = Keys.Enter Then e.SuppressKeyPress = True : Await LoadAsync()
                                      End Sub
        AddHandler userBox.SelectionChangeCommitted, Async Sub() Await LoadAsync()
        AddHandler daysBox.SelectionChangeCommitted, Async Sub() Await LoadAsync()
        AddHandler grid.SelectionChanged, Async Sub() Await ShowDetailAsync()
        AddHandler deleteButton.Click, Async Sub() Await DeleteSelectedAsync()
        AddHandler copyButton.Click, Sub() If detail.Text <> "" Then Clipboard.SetText(detail.Text)
    End Sub

    Private ReadOnly Property Days As Integer
        Get
            Return {1, 7, 30, 90}(Math.Max(0, daysBox.SelectedIndex))
        End Get
    End Property

    Private Async Function LoadAsync() As Task
        If loading Then Return
        loading = True
        refreshButton.Enabled = False
        message.Text = "Laadin…"
        Try
            Dim user = If(userBox.SelectedIndex > 0, CStr(userBox.SelectedItem), "")
            Dim result = Await NasErrorLog.ListAsync(Days, user, searchBox.Text.Trim())
            rows = result.Rows
            Dim selected = If(userBox.SelectedIndex > 0, CStr(userBox.SelectedItem), Nothing)
            userBox.Items.Clear()
            userBox.Items.Add("Kõik kasutajad")
            For Each person In result.Users
                userBox.Items.Add(person)
            Next
            userBox.SelectedIndex = If(selected Is Nothing, 0, Math.Max(0, userBox.Items.IndexOf(selected)))
            grid.Rows.Clear()
            For Each row In rows
                grid.Rows.Add(row.Time.ToString("dd.MM HH:mm"), row.User, If(row.Source = "veeb", "veeb", If(row.Source = "nas", "NAS", "Windows " & row.Computer)), row.Task,
                              Path.GetFileName(row.File), row.Message.Replace(Environment.NewLine, " "))
            Next
            message.Text = rows.Count.ToString() & " viga" & If(rows.Count >= 1000, " (näidatakse 1000 uusimat)", "")
            If rows.Count = 0 Then detail.Text = ""
        Catch ex As Exception When TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException
            message.Text = "NAS-ist ei saanud laadida: " & ex.Message
        Finally
            loading = False
            refreshButton.Enabled = True
        End Try
    End Function

    Private Async Function ShowDetailAsync() As Task
        If grid.CurrentRow Is Nothing OrElse grid.CurrentRow.Index >= rows.Count Then Return
        Dim id = rows(grid.CurrentRow.Index).Id
        Try
            Dim text = Await NasErrorLog.DetailAsync(id)
            If grid.CurrentRow IsNot Nothing AndAlso grid.CurrentRow.Index < rows.Count AndAlso rows(grid.CurrentRow.Index).Id = id Then detail.Text = text
        Catch ex As Exception When TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException
            detail.Text = "Kirjet ei saanud laadida: " & ex.Message
        End Try
    End Function

    Private Async Function DeleteSelectedAsync() As Task
        If grid.CurrentRow Is Nothing OrElse grid.CurrentRow.Index >= rows.Count Then Return
        Try
            Await NasErrorLog.DeleteAsync(rows(grid.CurrentRow.Index).Id)
            Await LoadAsync()
        Catch ex As Exception When TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException
            message.Text = "Kustutamine ebaõnnestus: " & ex.Message
        End Try
    End Function
End Class
