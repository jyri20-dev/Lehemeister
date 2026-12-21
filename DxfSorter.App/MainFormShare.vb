Imports System.Drawing
Imports System.Net.Http
Imports System.Threading.Tasks
Imports System.Windows.Forms

' 1.13.54 (kasutaja 21.12.2026): jagatud painutuste teavitus põhiaknas. Nime nupul "· ✉ n" ja selle ees vilkuv tuli, kui on
' lugemata painutusi; NAS-ilt küsitakse iga minuti järel. Tulel või menüüs "Postkast…" klõps avab postkasti.
Partial Public Class MainForm
    Private ReadOnly shareLight As New Label With {.Text = "●", .AutoSize = True, .Visible = False, .Cursor = Cursors.Hand,
        .Font = New Font("Segoe UI", 14.0F, FontStyle.Bold), .ForeColor = Color.FromArgb(230, 150, 0), .Margin = New Padding(0, 6, 4, 0),
        .AccessibleName = "Uued jagatud painutused"}
    Private shareUnread As Integer
    Private shareLatest As String = ""
    Private sharePoll As Timer
    Private shareBlink As Timer
    Private shareBlinkOn As Boolean

    Private Sub StartSharePolling()
        If sharePoll IsNot Nothing Then
            Dim check = CheckSharesAsync()
            Return
        End If
        AddHandler shareLight.Click, Async Sub() Await ShowShareInboxAsync(False)
        sharePoll = New Timer With {.Interval = 60 * 1000}
        AddHandler sharePoll.Tick, Async Sub() Await CheckSharesAsync()
        shareBlink = New Timer With {.Interval = 600}
        AddHandler shareBlink.Tick,
            Sub()
                shareBlinkOn = Not shareBlinkOn
                shareLight.ForeColor = If(shareBlinkOn, Color.FromArgb(230, 150, 0), Color.FromArgb(255, 214, 120))
            End Sub
        sharePoll.Start()
        Dim first = CheckSharesAsync()
    End Sub

    Private Async Function CheckSharesAsync() As Task
        If Not NasAccount.Required OrElse IsDisposed Then Return
        Dim state = Await NasShare.ShareUnreadAsync()
        Dim count = state.Count
        If count < 0 OrElse IsDisposed Then Return
        Dim arrived = count > shareUnread
        Dim changed = count <> shareUnread OrElse state.Latest <> shareLatest
        shareUnread = count
        shareLatest = state.Latest
        If changed Then ShowShareState()
        If arrived Then Diagnostics.EventInfo("Jagatud painutus saabus", count.ToString() & " lugemata")
    End Function

    Private Sub ShowShareState()
        shareLight.Visible = shareUnread > 0
        tips.SetTipText(shareLight, shareUnread.ToString() & If(shareUnread = 1, " uus jagatud painutus", " uut jagatud painutust") &
            If(shareLatest = "", "", Environment.NewLine & shareLatest) & Environment.NewLine & "Klõpsa, et avada postkast")
        If shareUnread > 0 Then shareBlink?.Start() Else shareBlink?.Stop()
        ApplyAccess()
    End Sub

    Private Function ShareBadge() As String
        Return If(shareUnread > 0, " · ✉ " & shareUnread.ToString(), "")
    End Function

    ''' <summary>Postkast (suggestions = False) või administraatori parandusettepanekud.</summary>
    Private Async Function ShowShareInboxAsync(suggestions As Boolean) As Task
        Dim chosen As NasShare.ShareMessage
        Using window As New ShareInboxForm(suggestions)
            window.ShowDialog(Me)
            chosen = window.OpenRequest
        End Using
        If chosen IsNot Nothing Then Await OpenSharedAsync(chosen)
        Await CheckSharesAsync()
    End Function

    Private Async Function OpenSharedAsync(message As NasShare.ShareMessage) As Task
        Dim full As NasShare.ShareMessage
        Dim files As List(Of String)
        Cursor = Cursors.WaitCursor
        Try
            full = Await NasShare.ShareGetAsync(message.Id)
            files = Await NasShare.ShareDownloadAsync(full)
        Catch ex As Exception When TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException OrElse TypeOf ex Is IO.IOException
            UiMessage.Show(Me, "Jagatud painutust ei saanud avada: " & ex.Message, "Jagatud painutus", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        Finally
            Cursor = Cursors.Default
        End Try
        If Not bendButton.Visible Then
            UiMessage.Show(Me, "Painutus ei ole sellele kasutajale lubatud.", "Jagatud painutus", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        ShowBendView()
        If bendView Is Nothing Then Return
        bendView.OpenShareMessage(full, files)
    End Function
End Class
