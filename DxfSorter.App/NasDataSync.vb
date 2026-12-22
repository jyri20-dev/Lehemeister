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
''' kohalik koopia kausta .nas-varukoopiad (kinnitatud.csv ja hooldus_tehtud.csv read liidetakse). NAS-ist kustutatud (varem sünkroonitud) → kohapealt ära.
''' Punktiga algavad nimed, varukoopiad ja ajutised failid ei lähe NAS-i.
''' 1.13.32 (andmekao kaitse): NAS-ist puuduva faili kohalik kustutamine otsustatakse enne ühtegi kustutamist (NasSyncRules):
''' tühi NAS-i loend või üle 25 % puuduvaid faile → ei kustutata midagi ja LastStatus-es on hoiatus; lubatud kustutamisest jääb
''' alati koopia kausta .nas-varukoopiad. NAS-i failihoidla tunnus (list → store) on failis .nas-hoidla.txt: teine tunnus kui
''' eelmisel korral (uus või teine NAS) → sünk nagu esimesel korral, ainult üles- ja allalaadimine, mitte ühtegi kustutamist.
''' </summary>
Friend Module NasDataSync
    Private Const StateName As String = ".nas-sync.json"
    Private Const StoreName As String = ".nas-hoidla.txt"
    ''' <summary>Faili allalaadimise ajapiir (kliendi 6 s kehtib ainult vastuse päiseni, vt DownloadAsync).</summary>
    Private Const DownloadMinutes As Integer = 10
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

    ''' <summary>Viimati nähtud NAS-i failihoidla tunnus (1.13.32); tühi = pole veel nähtud või vana NAS-i pakett.</summary>
    Private Function LoadStore() As String
        Try
            Dim file = Path.Combine(Folder, StoreName)
            If IO.File.Exists(file) Then Return IO.File.ReadAllText(file).Trim()
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
        End Try
        Return ""
    End Function

    Private Sub SaveStore(store As String)
        Try
            IO.File.WriteAllText(Path.Combine(Folder, StoreName), store)
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
        End Try
    End Sub

    ''' <summary>NAS-i list-vastuse väli store; vana pakett seda ei saada (siis tühi).</summary>
    Private Function StoreOf(reply As JsonNode) As String
        Dim node As JsonNode = reply("store")
        If node Is Nothing OrElse node.GetValueKind() <> JsonValueKind.String Then Return ""
        Return node.GetValue(Of String)().Trim()
    End Function

    ''' <summary>Üks sünkroonimise käik. Ei viska erindit; tulemus LastStatus-es ja logis.</summary>
    Public Async Function SyncAsync() As Task
        If Not Enabled() Then Return
        If Interlocked.Exchange(running, 1) = 1 Then Return
        Dim down = 0, up = 0, removed = 0
        Dim problems As New List(Of String)
        ' 1.13.32: hoiatused lähevad LastStatus-esse (põhiakna kohtspikker, Haldus → Arvutid) ja logisse hoiatusena.
        Dim warnings As New List(Of String)
        Try
            Directory.CreateDirectory(Folder)
            Dim known = LoadKnown()
            Dim reply = Await NasAccount.SendAsync("list").ConfigureAwait(False)
            ' 1.13.32: teine failihoidla kui eelmisel korral (uus, tühi või teine NAS) → varasem olek ei kehti: nagu esimene sünk,
            ' ainult üles- ja allalaadimine (tühja olekuga ei tee kumbki haru allpool ühtegi kustutamist).
            Dim savedStore = LoadStore()
            Dim remoteStore = StoreOf(reply)
            If NasSyncRules.StoreChanged(savedStore, remoteStore) Then
                known = New Dictionary(Of String, String)(StringComparer.Ordinal)
                Dim storeNote = "NAS-i failihoidla on teine kui eelmisel korral (uus või teine NAS): faile ei kustutatud, ainult laaditi üles ja alla."
                warnings.Add(storeNote)
                Diagnostics.Warn("Andmebaas NAS-iga", storeNote & " Enne: " & savedStore & ", nüüd: " & remoteStore & ", NAS: " & NasAccount.Address)
            End If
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
                        If relativePath.Equals(VerifiedBends.FileName, StringComparison.OrdinalIgnoreCase) OrElse
                            relativePath.Equals(MaintenancePlan.RecordsFileName, StringComparison.OrdinalIgnoreCase) Then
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
                            ' 1.13.32: kohalik fail asendati NAS-i omaga: hoiatus logisse ja koopia asukoht LastStatus-esse.
                            Diagnostics.Warn("Andmebaas NAS-iga", relativePath & ": selle arvuti fail asendati NAS-i omaga, senine fail on koopiana " & keep, local)
                            warnings.Add(relativePath & " asendati NAS-i omaga, koopia: " & keep)
                        End If
                        down += 1
                    End If
                Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is UnauthorizedAccessException
                    problems.Add(relativePath & ": " & ex.Message)
                End Try
            Next
            ' Ainult selles arvutis olevad failid. 1.13.32: enne koostatakse nimekirjad, siis otsustatakse, kas kustutada tohib.
            Dim knownBefore = known.Count
            Dim toDelete As New List(Of String)
            Dim toUpload As New List(Of String)
            For Each local In Directory.GetFiles(Folder, "*", SearchOption.AllDirectories)
                Dim relativePath = Relative(local)
                If Not Syncable(relativePath) OrElse remote.ContainsKey(relativePath) Then Continue For
                Try
                    ' Varem sünkroonitud ja siin muutmata, aga NAS-is enam ei ole → kustutamise kandidaat; muu → üles.
                    If known.ContainsKey(relativePath) AndAlso known(relativePath) = Sha(local) Then toDelete.Add(local) Else toUpload.Add(local)
                Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                    problems.Add(relativePath & ": " & ex.Message)
                End Try
            Next
            If NasSyncRules.BlockLocalDeletes(knownBefore, remote.Count, toDelete.Count) Then
                ' Tühi või vale NAS (uus paigaldus, andmed taastamata) ei tohi arvuti andmebaasi tühjendada: midagi ei kustutata,
                ' olek (known) jääb alles ja järgmine sünk kontrollib uuesti.
                Dim blocked = "NAS-is puudub " & toDelete.Count.ToString() & " faili: kohalikke faile ei kustutatud. Kontrolli, kas NAS on õige ja andmed seal olemas."
                warnings.Add(blocked)
                Diagnostics.Warn("Andmebaas NAS-iga", blocked & " NAS: " & NasAccount.Address & ", NAS-i loendis " & remote.Count.ToString() & " faili, varem sünkroonitud " &
                                 knownBefore.ToString() & ". Kui failid kustutati NAS-ist meelega, kustuta need ka siit kaustast: " & Folder & Environment.NewLine &
                                 String.Join(Environment.NewLine, toDelete.Select(Function(item) Relative(item))))
            Else
                For Each local In toDelete
                    Dim relativePath = Relative(local)
                    Try
                        ' Teises arvutis kustutatud ja siin muutmata → kustuta ka siit, koopia jääb kausta .nas-varukoopiad.
                        Dim keep = KeepLocalCopy(local, relativePath)
                        IO.File.Delete(local)
                        known.Remove(relativePath)
                        removed += 1
                        Diagnostics.EventInfo("Andmebaas NAS-iga", relativePath & ": NAS-ist kustutatud, kustutasin ka siit (koopia: " & keep & ")")
                    Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                        problems.Add(relativePath & ": " & ex.Message)
                    End Try
                Next
            End If
            For Each local In toUpload
                Dim relativePath = Relative(local)
                Try
                    known(relativePath) = Await UploadAsync(relativePath, local, "new").ConfigureAwait(False)
                    up += 1
                Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is UnauthorizedAccessException
                    problems.Add(relativePath & ": " & ex.Message)
                End Try
            Next
            For Each stale In known.Keys.Where(Function(k) Not remote.ContainsKey(k) AndAlso Not IO.File.Exists(Path.Combine(Folder, k.Replace("/"c, Path.DirectorySeparatorChar)))).ToList()
                known.Remove(stale)
            Next
            SaveKnown(known)
            If remoteStore <> "" AndAlso remoteStore <> savedStore Then SaveStore(remoteStore)
            LastStatus = DateTime.Now.ToString("dd.MM HH:mm") & ": " & known.Count.ToString() & " faili" &
                If(down + up + removed > 0, " (alla " & down.ToString() & ", üles " & up.ToString() & ", kustutatud " & removed.ToString() & ")", ", muutusi pole") &
                If(problems.Count > 0, ", probleeme " & problems.Count.ToString(), "") &
                If(warnings.Count > 0, ". HOIATUS: " & String.Join(" ", warnings), "")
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

    ''' <summary>kinnitatud.csv ja hooldus_tehtud.csv: kohaliku koopia read, mida NAS-i failis pole, lisatakse lõppu. True = fail muutus.</summary>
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
        ' 1.13.32: ResponseHeadersRead nagu NasRelease.Download: kliendi 6 s ajapiir kehtib ainult vastuse päiseni, suure faili
        ' (nt BySofti pakett) sisu lugemisel on eraldi piir DownloadMinutes.
        Dim temp = local & ".nas-tmp"
        Using limit As New CancellationTokenSource(TimeSpan.FromMinutes(DownloadMinutes))
            Try
                Using response = Await NasAccount.FileClient().GetAsync("api.php?a=get&p=" & Uri.EscapeDataString(relativePath), HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(False)
                    If Not response.IsSuccessStatusCode Then Throw New NasAccount.NasException("Allalaadimine ebaõnnestus (" & CInt(response.StatusCode).ToString() & ")", CInt(response.StatusCode))
                    Directory.CreateDirectory(Path.GetDirectoryName(local))
                    Using input = Await response.Content.ReadAsStreamAsync(limit.Token).ConfigureAwait(False)
                        Using output As New FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16)
                            Await input.CopyToAsync(output, limit.Token).ConfigureAwait(False)
                        End Using
                    End Using
                End Using
                IO.File.Move(temp, local, True)
            Catch ex As OperationCanceledException When limit.IsCancellationRequested
                ' Meie enda ajapiir (mitte kliendi 6 s, mis jõuab nagu enne SyncAsync-i üldisesse Catch-i).
                Throw New IOException("Allalaadimine NAS-ist ei jõudnud " & DownloadMinutes.ToString() & " minutiga lõpule.", ex)
            Finally
                Try
                    If IO.File.Exists(temp) Then IO.File.Delete(temp)
                Catch ex As IOException
                Catch ex As UnauthorizedAccessException
                End Try
            End Try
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

''' <summary>
''' Sünkroonimise otsused puhta loogikana (1.13.32), et neid saaks eraldi kontrollida: ei loe ega kirjuta midagi.
''' </summary>
Friend Module NasSyncRules
    ''' <summary>Alla selle arvu puuduvaid faile osakaalu ei vaadata (üksik teises arvutis kustutatud fail on tavaline).</summary>
    Public Const MinBlockedDeletes As Integer = 3

    ''' <summary>
    ''' Kas NAS-ist puuduvate (varem sünkroonitud, siin muutmata) failide kohalik kustutamine tuleb ära jätta.
    ''' knownCount = varem sünkroonitud faile, remoteCount = NAS-i loendis faile, deleteCount = kustutamise kandidaate.
    ''' True, kui NAS-i loend on tühi (uus või vale NAS) või kandidaate on vähemalt 3 ja üle 25 % varem sünkroonitutest.
    ''' </summary>
    Public Function BlockLocalDeletes(knownCount As Integer, remoteCount As Integer, deleteCount As Integer) As Boolean
        If deleteCount <= 0 Then Return False
        If remoteCount <= 0 Then Return True
        Return deleteCount >= MinBlockedDeletes AndAlso CLng(deleteCount) * 4L > CLng(knownCount)
    End Function

    ''' <summary>Kas NAS-i failihoidla on teine kui varem nähtud. Tühi tunnus (vana NAS-i pakett või esimene kord) ei loe muutuseks.</summary>
    Public Function StoreChanged(savedStore As String, remoteStore As String) As Boolean
        Return Not String.IsNullOrEmpty(savedStore) AndAlso Not String.IsNullOrEmpty(remoteStore) AndAlso
            Not String.Equals(savedStore, remoteStore, StringComparison.Ordinal)
    End Function
End Module
