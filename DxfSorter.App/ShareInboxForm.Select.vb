Imports System.Collections.Generic
Imports System.Drawing
Imports System.Linq
Imports System.Windows.Forms
Imports DxfSorter.Chat

''' <summary>
''' 1.17.0 (kasutaja 23.12.2026: "ma võiks saada mitu kirja korraga võtta ja kustutada või siis arhiveerida"): nupp "Vali"
''' (või Ctrl/Shift+klõps loendis) lülitab linnukesed sisse; all on "Vali kõik", "Arhiveeri" (arhiivis "Taasta") ja "Kustuta"; loobumiseks sama nupp üleval või Esc.
''' Kustutamine ja arhiveerimine käivad nagu üksikul kirjal: ainult minu postkastis, teisel jääb alles.
''' </summary>
Partial Friend NotInheritable Class ShareInboxForm
    Private ReadOnly selectButton As New Button With {.Text = "Vali", .AutoSize = True, .Tag = "compact", .Anchor = AnchorStyles.Right,
        .Margin = New Padding(0, 0, 8, 0), .AccessibleName = "Vali mitu kirja"}
    Private ReadOnly selectBar As New TableLayoutPanel With {.Dock = DockStyle.Fill, .AutoSize = True, .ColumnCount = 1, .RowCount = 2,
        .Margin = Padding.Empty, .Padding = New Padding(12, 6, 8, 8), .Visible = False}
    Private ReadOnly selectCount As New Label With {.AutoSize = True, .Margin = New Padding(2, 0, 0, 4), .UseMnemonic = False}
    Private ReadOnly selectButtons As New FlowLayoutPanel With {.Dock = DockStyle.Fill, .AutoSize = True, .WrapContents = True, .Margin = Padding.Empty}
    Private ReadOnly selectAllButton As New Button With {.Text = "Vali kõik", .AutoSize = True, .Tag = "compact"}
    Private ReadOnly selectArchiveButton As New Button With {.Text = "Arhiveeri", .AutoSize = True, .Tag = "compact"}
    Private ReadOnly selectDeleteButton As New Button With {.Text = "Kustuta", .AutoSize = True, .Tag = "compact"}
    Private bulkRunning As Boolean

    Private Sub BuildSelectBar()
        selectBar.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        selectButtons.Controls.AddRange({selectAllButton, selectArchiveButton, selectDeleteButton})
        selectBar.Controls.Add(selectCount, 0, 0)
        selectBar.Controls.Add(selectButtons, 0, 1)
        entryList.CanCheck = True
        AddHandler selectButton.Click, Sub()
                                           entryList.Checking = Not entryList.Checking
                                           entryList.Focus()
                                       End Sub
        AddHandler entryList.CheckedChanged, Sub() ShowSelectBar()
        AddHandler entryList.DeleteRequested, Async Sub() Await DeleteCheckedAsync()
        AddHandler selectAllButton.Click, Sub()
                                              entryList.CheckAll()
                                              entryList.Focus()
                                          End Sub
        AddHandler selectArchiveButton.Click, Async Sub() Await ArchiveCheckedAsync()
        AddHandler selectDeleteButton.Click, Async Sub() Await DeleteCheckedAsync()
    End Sub

    ''' <summary>Arhiivis (Postkast, Arhiiv) taastatakse, mujal arhiveeritakse.</summary>
    Private ReadOnly Property RestoringFolder As Boolean
        Get
            Return view = RailView.Mail AndAlso mailFolderKey = "archive"
        End Get
    End Property

    Private Sub ShowSelectBar()
        Dim checking = entryList.Checking
        Dim count = entryList.CheckedEntries.Count
        selectBar.Visible = checking
        selectButton.Text = ChatStyle.T(If(checking, "Loobu", "Vali"))
        If checking Then selectButton.Enabled = True
        If Not checking Then Return
        selectCount.Text = If(count = 0, ChatStyle.T("Märgi kirjad, mida arhiveerida või kustutada."), ChatStyle.T("Valitud:") & " " & count.ToString())
        selectArchiveButton.Text = ChatStyle.T(If(RestoringFolder, "Taasta", "Arhiveeri"))
        selectArchiveButton.Enabled = count > 0 AndAlso Not bulkRunning
        selectDeleteButton.Enabled = count > 0 AndAlso Not bulkRunning
        selectAllButton.Enabled = Not bulkRunning
    End Sub

    ''' <summary>Loendi rea sõnumid: vestluse omad (ka arhiveeritud) või teema omad selles vestluses.</summary>
    Private Function EntryMessages(entry As ChatEntry) As List(Of ChatItem)
        Dim conversation = TryCast(entry.Tag, ChatConversation)
        If conversation IsNot Nothing Then Return chatItems.Where(Function(m) board.KeyOf(m) = conversation.Key).ToList()
        Dim thread = TryCast(entry.Tag, ChatThread)
        If thread Is Nothing Then Return New List(Of ChatItem)
        Return chatItems.Where(Function(m) m.ThreadId = thread.Id AndAlso board.KeyOf(m) = thread.ConversationKey).OrderBy(Function(m) m.Sent).ToList()
    End Function

    ''' <summary>Milliseid ridu saab märkida (ettepanekuid ja tühje kanaleid mitte).</summary>
    Private Sub MarkCheckable(entries As List(Of ChatEntry))
        Dim withMessages As New HashSet(Of String)(chatItems.Select(Function(m) board.KeyOf(m)), StringComparer.Ordinal)
        For Each entry In entries
            Dim conversation = TryCast(entry.Tag, ChatConversation)
            entry.Checkable = Not entry.Section AndAlso
                (TypeOf entry.Tag Is ChatThread OrElse (conversation IsNot Nothing AndAlso withMessages.Contains(conversation.Key)))
        Next
        selectButton.Visible = chatAllowed AndAlso view <> RailView.Suggestions
        selectButton.Enabled = entryList.Checking OrElse entries.Any(Function(entry) entry.Checkable)
    End Sub

    Private Shared Function CheckedSummary(rows As Integer) As String
        Return rows.ToString() & " " & ChatStyle.T(If(rows = 1, "kiri", "kirja"))
    End Function

    Private Async Function ArchiveCheckedAsync() As Task
        If bulkRunning Then Return
        Dim chosen = entryList.CheckedEntries
        Dim restore = RestoringFolder
        Dim items = chosen.SelectMany(Function(entry) EntryMessages(entry)).Where(Function(m) m.Archived = restore).
            GroupBy(Function(m) m.Id).Select(Function(g) g.First()).ToList()
        If items.Count = 0 Then
            entryList.Checking = False
            Return
        End If
        bulkRunning = True
        Try
            entryList.Checking = False
            Await ArchiveAsync(items, Not restore, CheckedSummary(chosen.Count), closePane:=True)
        Finally
            bulkRunning = False
        End Try
    End Function

    Private Async Function DeleteCheckedAsync() As Task
        If bulkRunning Then Return
        Dim chosen = entryList.CheckedEntries
        Dim items = chosen.SelectMany(Function(entry) EntryMessages(entry)).GroupBy(Function(m) m.Id).Select(Function(g) g.First()).ToList()
        If items.Count = 0 Then Return
        ' Kinnitus enne: kustutatud kirja minu postkasti tagasi ei saa.
        Dim question = "Kustutan valitud kirjad oma postkastist?" & Environment.NewLine &
            CheckedSummary(chosen.Count) & " · " & MessageCountText(items.Count) & Environment.NewLine &
            "Teiste postkastis jääb see alles. Kui tahad sõnumeid hiljem näha, vali Arhiveeri."
        bulkRunning = True
        Try
            Await DeleteAsync(items, question, Sub() entryList.Checking = False)
            ' Kustutatud vestlus või teema ei jää paremale lahti.
            If IsDisposed Then Return
            If (paneMode = PaneKind.Conversation AndAlso paneDraft Is Nothing AndAlso board.Find(paneKey) Is Nothing) OrElse
               (paneMode = PaneKind.Thread AndAlso Not chatItems.Any(Function(m) m.ThreadId = paneThread)) Then
                ClearPane()
                ShowPane(reset:=True)
                RefreshList()
            End If
        Finally
            bulkRunning = False
            If Not IsDisposed Then ShowSelectBar()
        End Try
    End Function
End Class
