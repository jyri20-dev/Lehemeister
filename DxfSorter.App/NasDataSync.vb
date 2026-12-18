Imports System.IO
Imports System.Net.Http
Imports System.Security.Cryptography
Imports System.Text
Imports System.Text.Json
Imports System.Text.Json.Nodes
Imports System.Threading
Imports System.Threading.Tasks
Imports DxfSorter.Bending

''' <summary>
''' Painutuse andmebaas NAS-iga (kasutaja soov 16.12.2026: „andmebaasi uuendused oleks serveris, nii uueneks kõigil korraga“).
''' Sama andmekaust mis enne (%LOCALAPPDATA%\DxfSorter\Painutus = BystronicData.DefaultFolder) ja sama NAS-i api.php mis veebis
''' (list / get / put base-sha-ga / delete). Viimati sünkroonitud sha-d on failis .nas-sync.json.
''' Reeglid: NAS-is muutunud ja kohapeal mitte → alla; kohapeal muutunud ja NAS-is mitte → üles; mõlemas muutunud → NAS-i oma jääb,
''' kohalik koopia kausta .nas-varukoopiad (kinnitatud.csv read liidetakse). NAS-ist kustutatud (varem sünkroonitud) → kohapealt ära.
''' Punktiga algavad nimed, varukoopiad ja ajutised failid ei lähe NAS-i.
''' </summary>
Friend Module NasDataSync
    Private Const StateName As String = ".nas-sync.json"
    Private Const LocalBackups As String = ".nas-varukoopiad"
    Private Const PartSize As Integer = 1024 * 1024
    Private running As Integer
    Private watcher As FileSystemWatcher
    Private debounce As System.Threading.Timer

    ''' <summary>Viimase sünkroonimise kokkuvõte (põhiakna kohtspikker, Haldus → Arvutid).</summary>
    Public Property LastStatus As String = ""
    ''' <summary>NAS-ist tuli muudatusi (Painutus loeb andmed uuesti avamisel).</summary>
    Public Event Downloaded(count As Integer)

    Private ReadOnly Property Folder As String
        Get
            Return BystronicData.DefaultFolder()
        End Get
    End Property

    Private Function Enabled() As Boolean
        Return NasAccount.Required AndAlso NasAccount.Online AndAlso NasAccount.UserKey <> ""
    End Function

    ''' <summary>Kohalikud muudatused lähevad NAS-i 3 s pärast salvestamist.</summary>
    Public Sub WatchLocalChanges()
        If watcher IsNot Nothing Then Return
        Try
            Directory.CreateDirectory(Folder)
            debounce = New System.Threading.Timer(AddressOf DebounceElapsed, Nothing, Timeout.Infinite, Timeout.Infinite)
            watcher = New FileSystemWatcher(Folder) With {.IncludeSubdirectories = True, .NotifyFilter = NotifyFilters.FileName Or NotifyFilters.LastWrite Or NotifyFilters.Size}
            Dim changed As FileSystemEventHandler = Sub(sender, e)
                                                        If Not Syncable(Relative(e.FullPath)) Then Return
                                                        debounce.Change(3000, Timeout.Infinite)
                                                    End Sub
            AddHandler watcher.Changed, changed
            AddHandler watcher.Created, changed
            AddHandler watcher.Deleted, changed
            AddHandler watcher.Renamed, Sub(sender, e) debounce.Change(3000, Timeout.Infinite)
            watcher.EnableRaisingEvents = True
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is UnauthorizedAccessException
            Diagnostics.EventInfo("Andmebaas NAS-iga", "Kausta jälgimine ei käivitunud: " & ex.Message)
        End Try
    End Sub

    Private Sub DebounceElapsed(state As Object)
        Dim ignored = SyncAsync()
    End Sub

    Private Function Relative(fullPath As String) As String
        Return Path.GetRelativePath(Folder, fullPath).Replace("\"c, "/"c)
    End Function

    ''' <summary>Kas see fail käib NAS-i (sama piirang mis api.php clean_path).</summary>
    Private Function Syncable(relative As String) As Boolean
        If String.IsNullOrEmpty(relative) OrElse relative.StartsWith("..", StringComparison.Ordinal) OrElse relative.Contains("__") Then Return False
        If Encoding.UTF8.GetByteCount(relative) > 220 Then Return False
        Dim parts = relative.Split("/"c)
        If parts.Length > 8 Then Return False
        If parts(0).Equals("varukoopiad", StringComparison.OrdinalIgnoreCase) Then Return False
        For Each part In parts
            If part = "" OrElse part.StartsWith(".", StringComparison.Ordinal) OrElse part.StartsWith("~$", StringComparison.Ordinal) OrElse
                part.EndsWith(".", StringComparison.Ordinal) OrElse part.EndsWith(" ", StringComparison.Ordinal) OrElse part.Length > 151 Then Return False
            If part.IndexOfAny(":*?""<>|\".ToCharArray()) >= 0 OrElse part.Any(Function(c) AscW(c) < 32) Then Return False
        Next
        Dim name = parts(parts.Length - 1)
        Return Not (name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) OrElse name.EndsWith(".bak", StringComparison.OrdinalIgnoreCase))
    End Function

    Private Function Sha(file As String) As String
        Using stream As New FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite Or FileShare.Delete)
            Return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant()
        End Using
    End Function

    Private Function LoadKnown() As Dictionary(Of String, String)
        Try
            Dim file = Path.Combine(Folder, StateName)
            If IO.File.Exists(file) Then
                Dim value = JsonSerializer.Deserialize(Of Dictionary(Of String, String))(IO.File.ReadAllText(file))
                If value IsNot Nothing Then Return New Dictionary(Of String, String)(value, StringComparer.Ordinal)
            End If
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is JsonException OrElse TypeOf ex Is UnauthorizedAccessException
        End Try
        Return New Dictionary(Of String, String)(StringComparer.Ordinal)
    End Function

    Private Sub SaveKnown(known As Dictionary(Of String, String))
        Try
            IO.File.WriteAllText(Path.Combine(Folder, StateName), JsonSerializer.Serialize(known))
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
        End Try
    End Sub

    ''' <summary>Üks sünkroonimise käik. Ei viska erindit; tulemus LastStatus-es ja logis.</summary>
    Public Async Function SyncAsync() As Task
        If Not Enabled() Then Return
        If Interlocked.Exchange(running, 1) = 1 Then Return
        Dim down = 0, up = 0, removed = 0
        Dim problems As New List(Of String)
        Try
            Directory.CreateDirectory(Folder)
            Dim known = LoadKnown()
            Dim reply = Await NasAccount.SendAsync("list").ConfigureAwait(False)
            Dim remote As New Dictionary(Of String, String)(StringComparer.Ordinal)
            For Each item In If(TryCast(reply("files"), JsonArray), New JsonArray())
                Dim relativePath = item?("path")?.GetValue(Of String)()
                Dim remoteSha = item?("sha")?.GetValue(Of String)()
                If relativePath IsNot Nothing AndAlso remoteSha IsNot Nothing Then remote(relativePath) = remoteSha
            Next
            ' NAS-i failid
            For Each pair In remote
                Dim relativePath = pair.Key, remoteSha = pair.Value
                If Not Syncable(relativePath) Then Continue For
                Dim local = Path.Combine(Folder, relativePath.Replace("/"c, Path.DirectorySeparatorChar))
                Try
                    If Not IO.File.Exists(local) Then
                        If known.ContainsKey(relativePath) Then
                            ' Kohapeal kustutatud, NAS-is muutmata → kustuta ka NAS-ist.
                            If known(relativePath) = remoteSha Then
                                Await DeleteRemoteAsync(relativePath, remoteSha).ConfigureAwait(False)
                                known.Remove(relativePath)
                                removed += 1
                                Continue For
                            End If
                        End If
                        Await DownloadAsync(relativePath, local).ConfigureAwait(False)
                        known(relativePath) = remoteSha
                        down += 1
                        Continue For
                    End If
                    Dim localSha = Sha(local)
                    If localSha = remoteSha Then
                        known(relativePath) = remoteSha
                    ElseIf known.ContainsKey(relativePath) AndAlso known(relativePath) = localSha Then
                        Await DownloadAsync(relativePath, local).ConfigureAwait(False)
                        known(relativePath) = remoteSha
                        down += 1
                    ElseIf known.ContainsKey(relativePath) AndAlso known(relativePath) = remoteSha Then
                        known(relativePath) = Await UploadAsync(relativePath, local, remoteSha).ConfigureAwait(False)
                        up += 1
                    Else
                        ' Mõlemas muutunud (või esimene sünkroonimine): NAS on ühine allikas, kohalik koopia jääb alles.
                        Dim keep = KeepLocalCopy(local, relativePath)
                        If relativePath.Equals(VerifiedBends.FileName, StringComparison.OrdinalIgnoreCase) Then
                            Await DownloadAsync(relativePath, local).ConfigureAwait(False)
                            If MergeLines(local, keep) Then
                                known(relativePath) = Await UploadAsync(relativePath, local, remoteSha).ConfigureAwait(False)
                                up += 1
                            Else
                                known(relativePath) = remoteSha
                            End If
                        Else
                            Await DownloadAsync(relativePath, local).ConfigureAwait(False)
                            known(relativePath) = remoteSha
                            problems.Add(relativePath & ": NAS-i ja selle arvuti fail erinesid, kehtib NAS-i oma (koopia: " & keep & ")")
                        End If
                        down += 1
                    End If
                Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is UnauthorizedAccessException
                    problems.Add(relativePath & ": " & ex.Message)
                End Try
            Next
            ' Ainult selles arvutis olevad failid
            For Each local In Directory.GetFiles(Folder, "*", SearchOption.AllDirectories)
                Dim relativePath = Relative(local)
                If Not Syncable(relativePath) OrElse remote.ContainsKey(relativePath) Then Continue For
                Try
                    If known.ContainsKey(relativePath) AndAlso known(relativePath) = Sha(local) Then
                        ' Teises arvutis kustutatud ja siin muutmata → kustuta ka siit.
                        IO.File.Delete(local)
                        known.Remove(relativePath)
                        removed += 1
                    Else
                        known(relativePath) = Await UploadAsync(relativePath, local, "new").ConfigureAwait(False)
                        up += 1
                    End If
                Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is UnauthorizedAccessException
                    problems.Add(relativePath & ": " & ex.Message)
                End Try
            Next
            For Each stale In known.Keys.Where(Function(k) Not remote.ContainsKey(k) AndAlso Not IO.File.Exists(Path.Combine(Folder, k.Replace("/"c, Path.DirectorySeparatorChar)))).ToList()
                known.Remove(stale)
            Next
            SaveKnown(known)
            LastStatus = DateTime.Now.ToString("dd.MM HH:mm") & ": " & known.Count.ToString() & " faili" &
                If(down + up + removed > 0, " (alla " & down.ToString() & ", üles " & up.ToString() & ", kustutatud " & removed.ToString() & ")", ", muutusi pole") &
                If(problems.Count > 0, ", probleeme " & problems.Count.ToString(), "")
            If down + up + removed > 0 OrElse problems.Count > 0 Then
                Diagnostics.EventInfo("Andmebaas NAS-iga", LastStatus & If(problems.Count > 0, Environment.NewLine & String.Join(Environment.NewLine, problems), ""))
            End If
            If down > 0 Then RaiseEvent Downloaded(down)
        Catch ex As Exception When TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException OrElse TypeOf ex Is NasAccount.NasException OrElse
                                   TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            LastStatus = DateTime.Now.ToString("dd.MM HH:mm") & ": NAS-iga ei saanud sünkroonida (" & ex.Message & ")"
            Diagnostics.EventInfo("Andmebaas NAS-iga", LastStatus)
        Finally
            Interlocked.Exchange(running, 0)
        End Try
    End Function

    Private Function KeepLocalCopy(local As String, relativePath As String) As String
        Dim backupFolder = Path.Combine(NasDataSync.Folder, LocalBackups)
        Directory.CreateDirectory(backupFolder)
        Dim target = Path.Combine(backupFolder, relativePath.Replace("/"c, "_"c) & "." & DateTime.Now.ToString("yyyyMMdd-HHmmss"))
        IO.File.Copy(local, target, True)
        Return target
    End Function

    ''' <summary>kinnitatud.csv: kohaliku koopia read, mida NAS-i failis pole, lisatakse lõppu. True = fail muutus.</summary>
    Private Function MergeLines(target As String, copy As String) As Boolean
        Dim lines = IO.File.ReadAllLines(target, Encoding.UTF8).ToList()
        Dim present = New HashSet(Of String)(lines.Select(Function(l) l.Trim()), StringComparer.Ordinal)
        Dim added = 0
        For Each line In IO.File.ReadAllLines(copy, Encoding.UTF8).Skip(1)
            If line.Trim() = "" OrElse present.Contains(line.Trim()) Then Continue For
            lines.Add(line)
            present.Add(line.Trim())
            added += 1
        Next
        If added = 0 Then Return False
        IO.File.WriteAllLines(target, lines, New UTF8Encoding(True))
        Return True
    End Function

    Private Async Function DownloadAsync(relativePath As String, local As String) As Task
        Using response = Await NasAccount.FileClient().GetAsync("api.php?a=get&p=" & Uri.EscapeDataString(relativePath)).ConfigureAwait(False)
            If Not response.IsSuccessStatusCode Then Throw New NasAccount.NasException("Allalaadimine ebaõnnestus (" & CInt(response.StatusCode).ToString() & ")", CInt(response.StatusCode))
            Dim bytes = Await response.Content.ReadAsByteArrayAsync().ConfigureAwait(False)
            Directory.CreateDirectory(Path.GetDirectoryName(local))
            Dim temp = local & ".nas-tmp"
            IO.File.WriteAllBytes(temp, bytes)
            IO.File.Move(temp, local, True)
        End Using
    End Function

    ''' <summary>Üleslaadimine osadena (api.php put); tagastab NAS-i uue sha.</summary>
    Private Async Function UploadAsync(relativePath As String, local As String, baseSha As String) As Task(Of String)
        Dim bytes As Byte()
        Using stream As New FileStream(local, FileMode.Open, FileAccess.Read, FileShare.ReadWrite Or FileShare.Delete)
            Using memory As New MemoryStream()
                Await stream.CopyToAsync(memory).ConfigureAwait(False)
                bytes = memory.ToArray()
            End Using
        End Using
        Dim id = Guid.NewGuid().ToString("N")
        Dim parts = Math.Max(1, CInt(Math.Ceiling(bytes.Length / CDbl(PartSize))))
        Dim result As String = Nothing
        For part = 0 To parts - 1
            Dim offset = part * PartSize
            Dim count = Math.Min(PartSize, bytes.Length - offset)
            Dim url = "api.php?a=put&p=" & Uri.EscapeDataString(relativePath) & "&base=" & baseSha & "&id=" & id & "&part=" & part.ToString() & "&last=" & If(part = parts - 1, "1", "0")
            Using content As New ByteArrayContent(bytes, offset, count)
                Using response = Await NasAccount.FileClient().PostAsync(url, content).ConfigureAwait(False)
                    Dim text = Await response.Content.ReadAsStringAsync().ConfigureAwait(False)
                    Dim reply As JsonNode = Nothing
                    Try
                        reply = JsonNode.Parse(text)
                    Catch ex As JsonException
                    End Try
                    If Not response.IsSuccessStatusCode Then
                        Throw New NasAccount.NasException(If(reply?("error")?.GetValue(Of String)(), "Üleslaadimine ebaõnnestus (" & CInt(response.StatusCode).ToString() & ")"), CInt(response.StatusCode))
                    End If
                    If part = parts - 1 Then result = reply?("sha")?.GetValue(Of String)()
                End Using
            End Using
        Next
        Return If(result, Sha(local))
    End Function

    Private Async Function DeleteRemoteAsync(relativePath As String, remoteSha As String) As Task
        Using content As New ByteArrayContent(Array.Empty(Of Byte)())
            Using response = Await NasAccount.FileClient().PostAsync("api.php?a=delete&p=" & Uri.EscapeDataString(relativePath) & "&base=" & remoteSha, content).ConfigureAwait(False)
                If Not response.IsSuccessStatusCode Then Throw New NasAccount.NasException("Kustutamine NAS-ist ebaõnnestus (" & CInt(response.StatusCode).ToString() & ")", CInt(response.StatusCode))
            End Using
        End Using
    End Function
End Module
