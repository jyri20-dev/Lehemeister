Imports System.Windows.Forms
Imports System.IO
Imports System.Diagnostics
Imports System.Globalization
Imports System.Runtime.InteropServices
Imports System.Threading.Tasks
Imports System.Text.Json

Friend Module Diagnostics
    Public Event IssueRecorded As EventHandler(Of DiagnosticIssue)
    Private issueCount As Integer
    Private ReadOnly issueGate As New Object
    Private recentIssue As DiagnosticIssue
    Private ReadOnly session As New DxfSorter.DiagnosticSessionLog(AppContext.BaseDirectory, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DxfSorter", "Logi"), GetType(MainForm).Assembly.GetName().Version.ToString())
    Public ReadOnly Property LogPath As String
        Get
            Return session.LogPath
        End Get
    End Property
    Public Sub EventInfo(context As String, details As String, Optional filePath As String = Nothing, Optional eventKind As String = "event")
        session.Write(context, details, filePath:=filePath, eventKind:=eventKind)
    End Sub
    Public Function Record(context As String, failure As Exception, Optional filePath As String = Nothing) As String
        Dim path = session.Write(context, failure.ToString(), True, filePath, failure, "error")
        Notify(context, failure.Message, filePath, True)
        NasErrorLog.Report(context, failure, filePath, LogPath)
        Return path
    End Function
    Public Sub Problem(context As String, message As String, filePath As String)
        Record(context, New InvalidDataException(message), filePath)
    End Sub
    Public Sub Warn(context As String, message As String, Optional filePath As String = Nothing)
        session.Write(context, message, filePath:=filePath, eventKind:="warning", isWarning:=True)
        Notify(context, message, filePath, False)
    End Sub
    Private Sub Notify(context As String, message As String, filePath As String, isError As Boolean)
        Dim issue As New DiagnosticIssue(context, message, filePath, isError, Threading.Interlocked.Increment(issueCount))
        SyncLock issueGate
            ' Keep an error visible when later nonfatal warnings arrive.
            If recentIssue Is Nothing OrElse isError OrElse Not recentIssue.IsError Then recentIssue = issue
        End SyncLock
        Try
            RaiseEvent IssueRecorded(Nothing, issue)
        Catch ex As Exception
            EventInfo("Veast teavitamise probleem", ex.ToString())
        End Try
    End Sub
    Public Function LastIssue() As DiagnosticIssue
        SyncLock issueGate
            Return recentIssue
        End SyncLock
    End Function
    Public Function BeginOperation(context As String, details As String, Optional filePath As String = Nothing) As DxfSorter.DiagnosticOperation
        Return session.BeginOperation(context, details, filePath)
    End Function
    Public Sub ObserveFile(filePath As String, purpose As String)
        Try
            Dim file As New FileInfo(filePath)
            EventInfo(purpose, JsonSerializer.Serialize(New With {.path = file.FullName, .bytes = file.Length, .modified_utc = file.LastWriteTimeUtc, .extension = file.Extension}), filePath, "file_selected")
        Catch ex As Exception
            EventInfo(purpose, "Faili metaandmeid ei saanud lugeda: " & ex.Message, filePath, "file_selected")
        End Try
    End Sub
    Public Function ReportFolders() As String()
        Return {Path.Combine(AppContext.BaseDirectory, "Logi"), Path.GetDirectoryName(LogPath), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DxfSorter", "Logi")}
    End Function
    Public Async Function ExportReportAsync(owner As IWin32Window) As Task
        Try
            Using dialog As New SaveFileDialog With {.Title = UiMessage.DialogTitle("Salvesta viimase 7 päeva arendusraport"), .Filter = UiMessage.DialogFilter("ZIP-aruanne (*.zip)|*.zip"), .FileName = "CAD-arendusraport-" & DateTime.Now.ToString("yyyyMMdd-HHmmss") & ".zip", .OverwritePrompt = True}
                If dialog.ShowDialog(owner) <> DialogResult.OK Then
                    EventInfo("Arendusraport", "Salvestamine katkestati.") : Return
                End If
                If File.Exists(dialog.FileName) Then Throw New IOException("Raport on juba olemas. Vali uus failinimi.")
                Dim destination = dialog.FileName, until = DateTimeOffset.UtcNow
                Dim folders = ReportFolders()
                Using operation = BeginOperation("7 päeva arendusraport", "Väljund=" & destination)
                    Dim report = Await Task.Run(Function() DxfSorter.DiagnosticReport.Export(folders, destination, until.AddDays(-7), until))
                    operation.Complete(JsonSerializer.Serialize(report))
                    If TypeOf owner Is Form AndAlso DirectCast(owner, Form).IsDisposed Then Return
                    UiMessage.Show(owner, $"Raport salvestatud: {report.Path}" & Environment.NewLine & $"{report.IncludedLogCount} logifaili · {report.ErrorCount} viga · {report.WarningCount} hoiatust." & Environment.NewLine & If(report.CollectionIssueCount > 0, "Mõne logi kogumisel tekkis probleem; vaata raporti LoeMind.txt faili.", "ZIP sisaldab kokkuvõtet ja tööloge. Saad selle arenduseks edasi anda."), "Arendusraport", MessageBoxButtons.OK, If(report.CollectionIssueCount > 0, MessageBoxIcon.Warning, MessageBoxIcon.Information))
                End Using
            End Using
        Catch ex As Exception
            ShowError(owner, "Arendusraporti salvestamine", ex)
        End Try
    End Function
    ''' <summary>Probleem arendajale: 7 päeva raport (ZIP koos probleemi tekstiga) kausta Dokumendid\Lehemeister vead.
    ''' 1.18.0 (kasutaja 23.12.2026: "tegi see outlooki postkasti lahti ja mina seda infot ei saanud"): NAS-iga saadetakse see
    ''' Lehemeistri vestluse kaudu administraatorile koos raporti ja joonistega (files) – meiliprogrammi ei avata. Kui NAS ei vasta,
    ''' jääb raport kausta ja kasutajale öeldakse, kuhu. Ilma NAS-ita (üksik arvuti) jääb kiri meiliprogrammis nagu enne.
    ''' True = saadetud vestluse kaudu.</summary>
    Public Async Function SendToDeveloperAsync(owner As IWin32Window, subject As String, problem As String,
                                               Optional files As IEnumerable(Of String) = Nothing) As Task(Of Boolean)
        Try
            Dim folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Lehemeister vead")
            Directory.CreateDirectory(folder)
            Dim stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)
            Dim destination = Path.Combine(folder, "Lehemeister-viga-" & stamp & ".zip")
            Dim problemFile = Path.Combine(folder, "Lehemeister-viga-" & stamp & ".txt")
            File.WriteAllText(problemFile, subject & Environment.NewLine & Environment.NewLine & problem)
            EventInfo("Saada Jürile", subject & Environment.NewLine & problem)
            Dim until = DateTimeOffset.UtcNow
            Dim folders = ReportFolders()
            Await Task.Run(Function() DxfSorter.DiagnosticReport.Export(folders, destination, until.AddDays(-7), until))
            Dim showReport = Sub()
                                 Try
                                     Process.Start(New ProcessStartInfo("explorer.exe", "/select,""" & destination & """") With {.UseShellExecute = True})
                                 Catch ex As Exception When TypeOf ex Is System.ComponentModel.Win32Exception OrElse TypeOf ex Is InvalidOperationException
                                 End Try
                             End Sub
            If NasAccount.Required Then
                ' Manused: joonised (kuni 9, igaüks kuni 100 MB) ja raport. Liiga suur raport jääb kausta.
                Dim attachments = If(files, Enumerable.Empty(Of String)()).Where(Function(item) Not String.IsNullOrEmpty(item) AndAlso File.Exists(item) AndAlso
                    New FileInfo(item).Length <= NasShare.AttachmentMaxBytes AndAlso Not DxfSorter.Chat.ChatBoard.IsBlockedFile(item)).
                    GroupBy(Function(item) Path.GetFileName(item), StringComparer.OrdinalIgnoreCase).Select(Function(group) group.First()).
                    Take(NasShare.DrawingFileLimit - 1).ToList()
                Dim drawings = attachments.Count
                If File.Exists(destination) AndAlso New FileInfo(destination).Length <= NasShare.AttachmentMaxBytes Then attachments.Add(destination)
                Dim sender = NasAccount.UserName & If(NasAccount.CurrentOperator <> "", " · " & NasAccount.CurrentOperator, "")
                Dim text = "Viga programmis (" & AppTheme.ProductName & " " & GetType(MainForm).Assembly.GetName().Version.ToString(3) & ", arvuti " & Environment.MachineName &
                    If(sender.Trim() <> "", ", " & sender, "") & ")" & Environment.NewLine & Environment.NewLine & problem
                Try
                    Dim receiver = Await NasShare.SendToAdminAsync("Viga: " & subject, text, attachments)
                    EventInfo("Saada Jürile", "Saadetud vestluse kaudu: " & receiver & ", manuseid " & attachments.Count.ToString(CultureInfo.InvariantCulture))
                    UiMessage.Show(owner, "Saadetud: " & receiver & " näeb seda Lehemeistri vestlustes." & Environment.NewLine &
                                   "Manused: vearaport" & If(drawings > 0, ", joonisefaile " & drawings.ToString(CultureInfo.InvariantCulture), "") & ".",
                                   "Saada Jürile", MessageBoxButtons.OK, MessageBoxIcon.Information)
                    Return True
                Catch ex As Exception When TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is Net.Http.HttpRequestException OrElse
                    TypeOf ex Is TaskCanceledException OrElse TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                    EventInfo("Saada Jürile", "Vestluse kaudu ei saanud saata: " & ex.Message)
                    showReport()
                    UiMessage.Show(owner, "Vestluse kaudu ei saanud praegu saata: " & ex.Message & Environment.NewLine & Environment.NewLine &
                                   "Vearaport on salvestatud: " & destination & Environment.NewLine &
                                   "Kui NAS jälle vastab, vajuta uuesti nuppu Saada Jürile või lohista see fail vestlusesse.",
                                   "Saada Jürile", MessageBoxButtons.OK, MessageBoxIcon.Warning)
                    Return False
                End Try
            End If
            Dim shortText = If(problem.Length > 1200, problem.Substring(0, 1200) & "…", problem)
            Dim body = shortText & Environment.NewLine & Environment.NewLine & "Lisa kirjale fail: " & destination
            Dim address = "mailto:" & WorkspaceHelpForm.FeedbackAddress & "?subject=" & Uri.EscapeDataString(AppTheme.ProductName & " – " & subject) &
                          "&body=" & Uri.EscapeDataString(body)
            showReport()
            Try
                Process.Start(New ProcessStartInfo(address) With {.UseShellExecute = True})
            Catch ex As Exception When TypeOf ex Is System.ComponentModel.Win32Exception OrElse TypeOf ex Is InvalidOperationException
                Clipboard.SetText(body)
                UiMessage.Show(owner, "Meiliprogrammi ei õnnestunud avada. Tekst on lõikelaual; saada see ja fail " & destination & " aadressile " & WorkspaceHelpForm.FeedbackAddress & ".",
                                "Saada Jürile", MessageBoxButtons.OK, MessageBoxIcon.Information)
            End Try
        Catch ex As Exception
            ShowError(owner, "Saada Jürile", ex)
        End Try
        Return False
    End Function

    Public Sub Initialize()
        EventInfo("Käivitamine", "EXE=" & Environment.ProcessPath & Environment.NewLine & "Programmi kaust=" & AppContext.BaseDirectory & Environment.NewLine & "Töökaust=" & Environment.CurrentDirectory & Environment.NewLine & "OS=" & RuntimeInformation.OSDescription & "; arhitektuur=" & RuntimeInformation.OSArchitecture.ToString() & Environment.NewLine & ".NET=" & RuntimeInformation.FrameworkDescription & "; protsess=" & RuntimeInformation.ProcessArchitecture.ToString() & Environment.NewLine & "Keel=" & CultureInfo.CurrentCulture.Name & "; UI=" & CultureInfo.CurrentUICulture.Name & Environment.NewLine & "Logi=" & LogPath)
        EventInfo("Laaditud teegid", String.Join(Environment.NewLine, AppDomain.CurrentDomain.GetAssemblies().Select(Function(assembly) assembly.GetName().FullName).OrderBy(Function(name) name)))
    End Sub
    Public Sub OpenFolder(owner As IWin32Window)
        Try
            EventInfo("Logikausta avamine", LogPath)
            Process.Start(New ProcessStartInfo(Path.GetDirectoryName(LogPath)) With {.UseShellExecute = True})
        Catch ex As Exception
            ShowError(owner, "Logikausta avamine", ex)
        End Try
    End Sub
    Public Sub ShowError(owner As IWin32Window, context As String, failure As Exception, Optional filePath As String = Nothing)
        Dim log = Record(context, failure, filePath)
        UiMessage.Show(owner, context & ": " & failure.Message & Environment.NewLine & Environment.NewLine & "Logi: " & log,
                        "Lehemeister — viga", MessageBoxButtons.OK, MessageBoxIcon.Error)
    End Sub
End Module

Friend NotInheritable Class DiagnosticIssue
    Inherits EventArgs
    Public ReadOnly Context As String
    Public ReadOnly Message As String
    Public ReadOnly FilePath As String
    Public ReadOnly IsError As Boolean
    Public ReadOnly Number As Integer
    ''' <summary>1.13.32: millal probleem tekkis (olekuriba näitab kellaaega, kui teade on juba varasem).</summary>
    Public ReadOnly Time As DateTime = DateTime.Now
    Public Sub New(context As String, message As String, filePath As String, isError As Boolean, number As Integer)
        Me.Context = context : Me.Message = message : Me.FilePath = filePath : Me.IsError = isError : Me.Number = number
    End Sub
End Class
