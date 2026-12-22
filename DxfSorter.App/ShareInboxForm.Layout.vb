Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Windows.Forms

Partial Friend NotInheritable Class ShareInboxForm
    Private ReadOnly discussionFilter As New ComboBox With {.Dock = DockStyle.Fill, .DropDownStyle = ComboBoxStyle.DropDownList,
        .AccessibleName = "Vestluste filter"}
    Private ReadOnly sectionTitle As New Label With {.AutoSize = True, .Margin = New Padding(0, 0, 0, 8)}
    Private ReadOnly emptyPane As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 3, .Padding = New Padding(28)}
    Private ReadOnly emptyTitle As New Label With {.AutoSize = True, .Anchor = AnchorStyles.None, .TextAlign = ContentAlignment.MiddleCenter}
    Private ReadOnly emptyHint As New Label With {.AutoSize = True, .Anchor = AnchorStyles.None, .TextAlign = ContentAlignment.MiddleCenter, .Tag = "muted"}
    Private ReadOnly emptyAction As New Button With {.AutoSize = True, .Anchor = AnchorStyles.None, .Margin = New Padding(0, 14, 0, 0), .Tag = "primary"}
    Private ReadOnly replyNotice As New Label With {.Text = "Kanal on kirjutamiseks suletud.", .AutoSize = True,
        .Margin = New Padding(4, 8, 8, 4), .Tag = "muted", .Visible = False}
    Private ReadOnly actionsButton As New Button With {.Text = "Rohkem…", .Tag = "compact", .AutoSize = True}
    Private ReadOnly conversationTab As New Button With {.Text = "Vestlus", .AutoSize = True, .Tag = "compact"}
    Private ReadOnly previewToggle As New Button With {.AutoSize = True, .Tag = "compact", .Visible = False}
    Private ReadOnly bendTab As New Button With {.Text = "Painutuse andmed", .AutoSize = True, .Tag = "compact", .Visible = False}
    Private ReadOnly stateButton As New Button With {.AutoSize = True, .Tag = "compact", .AccessibleName = "Muuda vestluse olekut"}
    Private ReadOnly messageScroll As New Panel With {.Dock = DockStyle.Fill, .AutoScroll = True, .Margin = Padding.Empty}
    Private ReadOnly messageCards As New TableLayoutPanel With {.Dock = DockStyle.Top, .AutoSize = True,
        .AutoSizeMode = AutoSizeMode.GrowAndShrink, .ColumnCount = 3, .Padding = New Padding(18, 14, 18, 14)}
    Private ReadOnly actionMenu As New ContextMenuStrip
    Private ReadOnly stateMenu As New ContextMenuStrip
    Private ReadOnly copyMenu As New ContextMenuStrip
    Private ReadOnly sidebar As New Panel With {.Dock = DockStyle.Left, .Width = 216, .Padding = New Padding(13, 16, 13, 14)}
    Private ReadOnly sidebarTitle As New Label With {.Text = "Vestlused", .AutoSize = True, .Margin = New Padding(2, 0, 0, 16)}
    Private ReadOnly conversationBack As Color = If(AppTheme.Dark, Color.FromArgb(22, 30, 39), Color.FromArgb(238, 244, 246))
    Private ReadOnly railBack As Color = If(AppTheme.Dark, Color.FromArgb(16, 28, 37), Color.FromArgb(19, 46, 56))
    Private ReadOnly railText As Color = Color.FromArgb(225, 238, 241)
    Private ReadOnly railMuted As Color = Color.FromArgb(164, 196, 203)
    Private ReadOnly railSelection As Color = Color.FromArgb(41, 79, 88)
    Private ReadOnly ownMessageBack As Color = If(AppTheme.Dark, Color.FromArgb(28, 61, 65), Color.FromArgb(221, 241, 238))
    Private ReadOnly linkColor As Color = If(AppTheme.Dark, Color.FromArgb(121, 218, 210), Color.FromArgb(0, 97, 102))
    Private ReadOnly archiveMenuItem As New ToolStripMenuItem("Arhiveeri")
    Private Enum ReadingView
        Conversation
        Attachments
        Bend
    End Enum

    Private activeView As ReadingView
    Private lastThreadId As String
    Private hasBendDetails As Boolean
    Private messageNameFont As Font

    Private Shared Function Stack(rows As Integer, Optional padding As Padding = Nothing) As TableLayoutPanel
        Dim table As New TableLayoutPanel With {.ColumnCount = 1, .RowCount = rows, .Dock = DockStyle.Fill, .Padding = padding, .Margin = Padding.Empty}
        table.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        Return table
    End Function

    Private Sub BuildConversationLayout()
        messageNameFont = New Font(Font, FontStyle.Bold)
        sectionTitle.Text = CurrentSectionName()
        emptyTitle.Text = "Laadin vestlusi…"
        emptyAction.Visible = False
        sectionTitle.Font = New Font(Font.FontFamily, 17, FontStyle.Bold)
        sidebarTitle.Font = New Font(Font.FontFamily, 21, FontStyle.Bold)
        emptyTitle.Font = New Font(Font.FontFamily, 21, FontStyle.Bold)
        titleLabel.Font = New Font(Font.FontFamily, 19, FontStyle.Bold)
        verdictLabel.Font = New Font(Font.FontFamily, Font.Size, FontStyle.Bold)
        list.ItemHeight = CInt(Math.Ceiling(Font.Height * 4.25))
        list.AccessibleName = "Vestluste nimekiri"
        readingPane.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        For rowIndex = 0 To 5
            Dim style = If(rowIndex = 3 OrElse rowIndex = 4, New RowStyle(SizeType.Percent, If(rowIndex = 3, 100, 0)),
                New RowStyle(SizeType.AutoSize))
            readingPane.RowStyles.Add(style)
        Next
        titleLabel.Margin = New Padding(20, 15, 20, 3)
        metaLabel.Margin = New Padding(21, 0, 20, 8)
        readingPane.Controls.Add(titleLabel, 0, 0)
        readingPane.Controls.Add(metaLabel, 0, 1)
        Dim messageActions As New FlowLayoutPanel With {.AutoSize = True, .Dock = DockStyle.Fill, .Margin = Padding.Empty,
            .Padding = New Padding(18, 0, 16, 9)}
        messageActions.Controls.AddRange({conversationTab, previewToggle, bendTab, stateButton, actionsButton, doneButton})
        stateButton.Visible = Not suggestionsOnly
        actionsButton.Visible = Not suggestionsOnly
        doneButton.Visible = suggestionsOnly
        readingPane.Controls.Add(messageActions, 0, 2)

        messageCards.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 18))
        messageCards.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 64))
        messageCards.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 18))
        messageScroll.Controls.Add(messageCards)
        readingPane.Controls.Add(messageScroll, 0, 3)
        AddHandler messageScroll.ClientSizeChanged, Sub() SizeMessageCards()
        readingPane.Controls.Add(BuildAttachmentPanel(), 0, 4)

        Dim replyBar As New FlowLayoutPanel With {.AutoSize = True, .Dock = DockStyle.Fill, .FlowDirection = FlowDirection.RightToLeft,
            .WrapContents = False, .Padding = New Padding(14, 6, 14, 5), .Margin = Padding.Empty}
        replyBar.Controls.AddRange({replyButton, openButton, fileButton, replyNotice})
        readingPane.Controls.Add(replyBar, 0, 5)
        readingPane.Visible = False

        Dim split As New SplitContainer With {.Dock = DockStyle.Fill, .FixedPanel = FixedPanel.Panel1, .SplitterWidth = 5}
        split.Panel1.Controls.Add(BuildMessageList())
        split.Panel2.Controls.Add(BuildEmptyPane())
        split.Panel2.Controls.Add(readingPane)
        Controls.Add(split)
        If Not suggestionsOnly Then Controls.Add(BuildNavigation())

        statusLabel.Dock = DockStyle.Bottom
        statusLabel.Padding = New Padding(14, 6, 14, 6)
        statusLabel.Visible = False
        AddHandler statusLabel.TextChanged, Sub() statusLabel.Visible = statusLabel.Text <> ""
        Controls.Add(statusLabel)

        AddHandler Load,
            Sub()
                PerformLayout()
                Dim target = Math.Clamp(CInt(split.ClientSize.Width * 0.3), 252, 310)
                split.SplitterDistance = Math.Min(target, Math.Max(110, split.ClientSize.Width - 230))
                LayoutReaderWidth()
            End Sub
        AddHandler readingPane.ClientSizeChanged, Sub() LayoutReaderWidth()
        AddHandler emptyAction.Click,
            Sub()
                If searchBox.TextLength > 0 Then
                    searchBox.Clear()
                    searchBox.Focus()
                Else
                    newButton.PerformClick()
                End If
            End Sub
        AddHandler conversationTab.Click, Sub() SetReaderView(ReadingView.Conversation)
        AddHandler previewToggle.Click, Sub() SetReaderView(ReadingView.Attachments)
        AddHandler bendTab.Click, Sub() SetReaderView(ReadingView.Bend)
        AddHandler stateButton.Click, Sub() stateMenu.Show(stateButton, New Point(0, stateButton.Height))
        For Each state In {"waiting", "active", "solved"}
            Dim chosen = state
            Dim item As New ToolStripMenuItem(StateName(chosen)) With {.Tag = chosen}
            AddHandler item.Click, Async Sub() Await SetStateAsync(chosen)
            stateMenu.Items.Add(item)
        Next
        AddHandler archiveMenuItem.Click, Async Sub() Await ArchiveSelectedAsync()
        actionMenu.Items.Add(archiveMenuItem)
        actionMenu.Items.Add("Kustuta…", Nothing, Async Sub() Await DeleteSelectedAsync())
        AddHandler actionsButton.Click,
            Sub()
                archiveMenuItem.Text = If(folderShown = Folder.Archive, "Taasta", "Arhiveeri")
                actionMenu.Show(actionsButton, New Point(0, actionsButton.Height))
            End Sub
        copyMenu.Items.Add("Kopeeri sõnum", Nothing,
            Sub()
                Dim body = TryCast(copyMenu.SourceControl, TextBox)
                If body IsNot Nothing AndAlso body.Text <> "" Then Clipboard.SetText(body.Text)
            End Sub)
        AddHandler Disposed,
            Sub()
                actionMenu.Dispose()
                stateMenu.Dispose()
                copyMenu.Dispose()
                messageNameFont.Dispose()
            End Sub
    End Sub

    Private Function BuildNavigation() As Control
        Dim side = Stack(3)
        side.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        side.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        side.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        Dim header = Stack(2)
        header.AutoSize = True
        header.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        header.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        header.Controls.Add(sidebarTitle, 0, 0)
        newButton.Dock = DockStyle.Top
        newButton.Margin = New Padding(0, 0, 0, 14)
        header.Controls.Add(newButton, 0, 1)
        side.Controls.Add(header, 0, 0)
        navigation.ItemHeight = Math.Min(255, Math.Max(Font.Height + 12, LogicalToDeviceUnits(32)))
        side.Controls.Add(navigation, 0, 1)
        refreshButton.Anchor = AnchorStyles.Left
        refreshButton.Text = "Uuenda vestlusi"
        side.Controls.Add(refreshButton, 0, 2)
        sidebar.Controls.Add(side)
        AddHandler navigation.DrawItem, AddressOf DrawTopic
        AddHandler navigation.SelectedIndexChanged, Sub() SelectTopic(TryCast(navigation.SelectedItem, NavigationItem))
        RebuildTopics()
        Return sidebar
    End Function

    Private Function BuildMessageList() As Control
        Dim browser = Stack(2)
        browser.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        browser.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        Dim filters = Stack(5, New Padding(14, 15, 14, 0))
        filters.AutoSize = True
        For index = 0 To 4
            filters.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        Next
        Dim tabs As New FlowLayoutPanel With {.AutoSize = True, .Dock = DockStyle.Fill, .Margin = New Padding(0, 7, 0, 7)}
        tabs.Controls.AddRange({inboxButton, sentButton, archiveFolderButton})
        For Each button In {inboxButton, sentButton, archiveFolderButton}
            button.Margin = New Padding(0, 0, 4, 4)
        Next
        tabs.Visible = Not suggestionsOnly
        filters.Controls.Add(sectionTitle, 0, 0)
        searchBox.PlaceholderText = "Otsi sõnumit või manust"
        Dim searchRow As New TableLayoutPanel With {.ColumnCount = 2, .RowCount = 1, .AutoSize = True, .Dock = DockStyle.Fill, .Margin = Padding.Empty}
        searchRow.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        searchRow.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        searchRow.Controls.Add(New Label With {.Text = "Otsi", .AutoSize = True, .Margin = New Padding(0, 0, 7, 0), .Anchor = AnchorStyles.Left}, 0, 0)
        searchRow.Controls.Add(searchBox, 1, 0)
        filters.Controls.Add(searchRow, 0, 1)
        filters.Controls.Add(tabs, 0, 2)
        discussionFilter.Items.AddRange({"Kõik vestlused", "Lugemata", "Lahendamata"})
        discussionFilter.SelectedIndex = 0
        discussionFilter.Visible = Not suggestionsOnly
        filters.Controls.Add(discussionFilter, 0, 3)
        filters.Controls.Add(AppTheme.Separator(), 0, 4)
        AddHandler discussionFilter.SelectedIndexChanged, Sub() ShowFolder(folderShown)
        browser.Controls.Add(filters, 0, 0)
        browser.Controls.Add(list, 0, 1)
        AddHandler browser.ClientSizeChanged, Sub() sectionTitle.MaximumSize = New Size(Math.Max(100, browser.ClientSize.Width - filters.Padding.Horizontal), 0)
        list.Margin = Padding.Empty
        If suggestionsOnly Then
            refreshButton.Anchor = AnchorStyles.Left
            tabs.Controls.Clear()
            tabs.Controls.Add(refreshButton)
            tabs.Visible = True
        End If
        Return browser
    End Function

    Private Function BuildEmptyPane() As Control
        emptyPane.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        emptyPane.RowStyles.Add(New RowStyle(SizeType.Percent, 40))
        emptyPane.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        emptyPane.RowStyles.Add(New RowStyle(SizeType.Percent, 60))
        Dim prompt = Stack(3, New Padding(18, 16, 18, 18))
        prompt.AutoSize = True
        For index = 0 To 2
            prompt.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        Next
        prompt.Controls.Add(emptyTitle, 0, 0)
        prompt.Controls.Add(emptyHint, 0, 1)
        prompt.Controls.Add(emptyAction, 0, 2)
        emptyPane.Controls.Add(prompt, 0, 1)
        AddHandler emptyPane.Resize,
            Sub()
                Dim width = Math.Max(120, Math.Min(440, emptyPane.ClientSize.Width - emptyPane.Padding.Horizontal - prompt.Padding.Horizontal))
                emptyTitle.MaximumSize = New Size(width, 0)
                emptyHint.MaximumSize = New Size(width, 0)
            End Sub
        Return emptyPane
    End Function

    Private Function BuildAttachmentPanel() As Control
        detailRow.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 61))
        detailRow.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 39))
        detailRow.Margin = New Padding(15, 10, 15, 0)
        Dim pictureHost As New Panel With {.Dock = DockStyle.Fill, .Margin = Padding.Empty}
        pictureHost.Controls.AddRange({previewBox, noPreviewLabel, drawingPreview})
        detailRow.Controls.Add(pictureHost, 0, 0)
        AddHandler previewBox.DoubleClick, Sub() ShowPreviewLarge()
        fileList.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        fileList.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        fileList.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        fileList.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        fileList.Controls.Add(New Label With {.Text = "Vestluse failid", .AutoSize = True, .Font = New Font(Font, FontStyle.Bold)}, 0, 0)
        fileList.Controls.Add(receivedFiles, 0, 1)
        fileList.Controls.Add(openAttachment, 0, 2)
        Dim info As New FlowLayoutPanel With {.Dock = DockStyle.Fill, .FlowDirection = FlowDirection.TopDown, .WrapContents = False, .AutoScroll = True}
        info.Controls.AddRange({verdictLabel, reasonLabel, toolsLabel, bendLabel})
        AddHandler info.Resize,
            Sub()
                Dim width = Math.Max(70, info.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 8)
                For Each field In {verdictLabel, reasonLabel, toolsLabel, bendLabel}
                    field.MaximumSize = New Size(width, 0)
                Next
            End Sub
        Dim infoHost As New Panel With {.Dock = DockStyle.Fill, .Margin = Padding.Empty}
        infoHost.Controls.AddRange({info, fileList})
        AddHandler fileList.VisibleChanged, Sub() info.Visible = Not fileList.Visible
        detailRow.Controls.Add(infoHost, 1, 0)
        Return detailRow
    End Function

    Private Sub LayoutReaderWidth()
        Dim width = Math.Max(120, readingPane.ClientSize.Width - 44)
        titleLabel.MaximumSize = New Size(width, 0)
        metaLabel.MaximumSize = New Size(width, 0)
    End Sub

    Private Sub ApplyConversationColors()
        list.BackColor = paneBack
        readingPane.BackColor = paneBack
        messageScroll.BackColor = conversationBack
        messageCards.BackColor = conversationBack
        emptyPane.BackColor = conversationBack
        emptyPane.Controls(0).BackColor = conversationBack
        emptyTitle.BackColor = conversationBack
        emptyHint.BackColor = conversationBack
        titleLabel.BackColor = paneBack
        metaLabel.BackColor = paneBack
        For Each panel In {readingPane.GetControlFromPosition(0, 2), readingPane.GetControlFromPosition(0, 5)}
            If panel IsNot Nothing Then panel.BackColor = paneBack
        Next
        If Not suggestionsOnly Then
            sidebar.BackColor = railBack
            sidebar.Controls(0).BackColor = railBack
            sidebarTitle.Parent.BackColor = railBack
            sidebarTitle.BackColor = railBack
            sidebarTitle.ForeColor = railText
            navigation.BackColor = railBack
            navigation.ForeColor = railText
            refreshButton.BackColor = railBack
            refreshButton.ForeColor = railText
            refreshButton.FlatAppearance.BorderColor = railSelection
            refreshButton.FlatAppearance.MouseOverBackColor = railSelection
        End If
        bendLabel.BackColor = bendBack
        noPreviewLabel.BackColor = conversationBack
        drawingPreview.BackColor = conversationBack
    End Sub

    Private Function CurrentSectionName() As String
        If suggestionsOnly Then Return "Ettepanekud"
        If currentTopic IsNot Nothing Then Return currentTopic.Name
        If showingGroups Then Return "Rühmavestlused"
        If showingDrawings Then Return "Jooniste küsimused"
        Return "Otsesõnumid"
    End Function

    Private Function ChannelPath() As String
        If currentTopic Is Nothing Then Return ""
        Dim parent = visibleTopics.FirstOrDefault(Function(topic) topic.Id = currentTopic.Parent)
        Return If(parent Is Nothing, "# " & currentTopic.Name, parent.Name & "  /  " & currentTopic.Name)
    End Function

    Private Sub ShowEmptyState(query As String)
        emptyAction.Visible = False
        emptyHint.Text = ""
        If query <> "" Then
            emptyTitle.Text = "Otsing ei leidnud vasteid"
            emptyHint.Text = "Proovi teist sõna või failinime."
            emptyAction.Text = "Tühjenda otsing"
            emptyAction.Visible = True
        ElseIf discussionFilter.SelectedIndex > 0 AndAlso Not suggestionsOnly Then
            emptyTitle.Text = If(discussionFilter.SelectedIndex = 1, "Lugemata vestlusi pole", "Lahendamata vestlusi pole")
        ElseIf folderShown = Folder.Archive Then
            emptyTitle.Text = "Arhiiv on tühi"
        ElseIf suggestionsOnly Then
            emptyTitle.Text = "Ettepanekuid ei ole"
        ElseIf currentTopic IsNot Nothing Then
            emptyTitle.Text = "Kanal " & currentTopic.Name & " on tühi"
            emptyHint.Text = If(currentTopic.Closed, "Kanal on kirjutamiseks suletud.", "Selle kanali arutelud ilmuvad siia.")
            emptyAction.Text = "Alusta arutelu"
            emptyAction.Visible = Not currentTopic.Closed
        Else
            emptyTitle.Text = If(folderShown = Folder.Sent, "Saadetud sõnumeid ei ole", If(showingGroups,
                "Rühmavestlusi veel ei ole", If(showingDrawings, "Jooniseküsimusi veel ei ole", "Otsesõnumeid veel ei ole")))
            emptyHint.Text = If(showingGroups, "Rühma alustamiseks vali sõnumit koostades mitu saajat.",
                If(showingDrawings, "Küsimusele saad lisada joonise ja märkida koha, mida teised peaksid vaatama.", "Alusta vestlust kolleegiga."))
            emptyAction.Text = If(showingDrawings, "Küsi joonise kohta", "Kirjuta sõnum")
            emptyAction.Visible = True
        End If
        emptyHint.Visible = emptyHint.Text <> ""
    End Sub

    Private Sub SetReaderView(view As ReadingView)
        If view = ReadingView.Attachments AndAlso drawingFiles.Count = 0 OrElse
            view = ReadingView.Bend AndAlso Not hasBendDetails Then view = ReadingView.Conversation

        activeView = view
        Dim showConversation = view = ReadingView.Conversation
        messageScroll.Visible = showConversation
        detailRow.Visible = Not showConversation
        readingPane.RowStyles(3).Height = If(showConversation, 100, 0)
        readingPane.RowStyles(4).Height = If(showConversation, 0, 100)

        Dim message = CurrentMessage()
        openButton.Visible = message IsNot Nothing AndAlso Not message.IsDrawing AndAlso (view = ReadingView.Bend OrElse suggestionsOnly)
        fileButton.Visible = view = ReadingView.Bend AndAlso message IsNot Nothing AndAlso message.Files.Any(Function(file) Not file.IsPreview)
        replyButton.Visible = showConversation AndAlso Not suggestionsOnly AndAlso (currentTopic Is Nothing OrElse Not currentTopic.Closed)
        replyNotice.Visible = showConversation AndAlso currentTopic IsNot Nothing AndAlso currentTopic.Closed
        previewToggle.Visible = drawingFiles.Count > 0
        previewToggle.Text = $"Manused ({drawingFiles.Count})"
        bendTab.Visible = hasBendDetails
        AppTheme.Highlight(conversationTab, showConversation)
        AppTheme.Highlight(previewToggle, view = ReadingView.Attachments)
        AppTheme.Highlight(bendTab, view = ReadingView.Bend)
    End Sub

    Private Sub ShowState(state As String)
        stateButton.Text = StateName(state) & "  ▾"
        stateButton.AccessibleName = "Muuda vestluse olekut, praegu " & StateName(state)
        stateButton.BackColor = Blend(paneBack, StateColor(state), If(AppTheme.Dark, 0.26, 0.18))
        stateButton.FlatAppearance.MouseOverBackColor = Blend(paneBack, StateColor(state), 0.33)
        stateButton.ForeColor = paneText
        For Each item As ToolStripMenuItem In stateMenu.Items
            item.Checked = CStr(item.Tag) = state
        Next
    End Sub

    Private Sub RenderThread(selected As NasShare.ShareMessage)
        Dim entries = allMessages.Where(Function(entry) entry.Thread <> "" AndAlso entry.Thread = selected.Thread).
            OrderBy(Function(entry) entry.Sent).ToList()
        If entries.Count = 0 Then entries.Add(selected)
        messageCards.SuspendLayout()
        For Each card In messageCards.Controls.Cast(Of Control)().ToArray()
            card.Dispose()
        Next
        messageCards.RowStyles.Clear()
        messageCards.RowCount = entries.Count
        Dim selectedCard As Control = Nothing
        For index = 0 To entries.Count - 1
            Dim entry = entries(index)
            Dim card = BuildMessageCard(entry)
            messageCards.RowStyles.Add(New RowStyle(SizeType.AutoSize))
            messageCards.Controls.Add(card, If(entry.Mine, 1, 0), index)
            messageCards.SetColumnSpan(card, 2)
            If entry.Id = selected.Id Then selectedCard = card
        Next
        SizeMessageCards()
        messageCards.ResumeLayout(True)
        If selectedCard IsNot Nothing Then messageScroll.ScrollControlIntoView(selectedCard)
    End Sub

    Private Function BuildMessageCard(entry As NasShare.ShareMessage) As Control
        Dim card = Stack(3, New Padding(14, 9, 14, 11))
        card.Dock = DockStyle.Top
        card.AutoSize = True
        card.Margin = New Padding(2, 0, 2, 10)
        card.BackColor = If(entry.Mine, ownMessageBack, paneBack)
        For index = 0 To 2
            card.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        Next
        Dim header As New TableLayoutPanel With {.ColumnCount = 2, .RowCount = 1, .Dock = DockStyle.Top, .AutoSize = True,
            .Margin = New Padding(0, 0, 0, 4), .BackColor = card.BackColor}
        header.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        header.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        header.Controls.Add(New Label With {.Text = If(entry.Mine, "Sina", entry.Sender), .AutoEllipsis = True,
            .Dock = DockStyle.Fill, .Margin = Padding.Empty, .Font = messageNameFont, .ForeColor = paneText}, 0, 0)
        Dim stamp = If(entry.Sent.Date = Date.Today, entry.Sent.ToString("HH:mm"), entry.Sent.ToString("dd.MM.yyyy HH:mm"))
        header.Controls.Add(New Label With {.Text = stamp, .AutoSize = True, .Margin = New Padding(8, 0, 0, 0),
            .ForeColor = AppTheme.MutedText}, 1, 0)
        card.Controls.Add(header, 0, 0)
        Dim body As New TextBox With {.Dock = DockStyle.Top, .Multiline = True, .ReadOnly = True, .BorderStyle = BorderStyle.None,
            .BackColor = card.BackColor, .ForeColor = paneText, .Margin = Padding.Empty, .ContextMenuStrip = copyMenu,
            .Text = entry.Question, .AccessibleName = "Sõnum kasutajalt " & If(entry.Mine, "sina", entry.Sender)}
        card.Controls.Add(body, 0, 1)

        Dim files = Stack(Math.Max(1, entry.Files.Count))
        files.AutoSize = True
        files.Dock = DockStyle.Top
        files.Margin = New Padding(0, 3, 0, 0)
        For Each item In entry.Files.Where(Function(file) Not file.IsPreview)
            Dim attachment = item
            If Not DrawingAttachmentForm.Extensions.Contains(IO.Path.GetExtension(attachment.FileName), StringComparer.OrdinalIgnoreCase) Then Continue For
            Dim link As New LinkLabel With {.Text = attachment.FileName, .AutoSize = True, .UseMnemonic = False, .LinkColor = linkColor,
                .ActiveLinkColor = linkColor, .VisitedLinkColor = linkColor, .Margin = New Padding(0, 4, 0, 0)}
            AddHandler link.LinkClicked, Async Sub() Await OpenThreadAttachmentAsync(entry, attachment)
            files.Controls.Add(link)
        Next
        If entry.Done Then files.Controls.Add(New Label With {.Text = "Tehtud" & If(entry.DoneNote = "", "", " · " & entry.DoneNote),
            .AutoSize = True, .UseMnemonic = False, .ForeColor = AppTheme.SuccessText, .Margin = New Padding(0, 5, 0, 0)})
        If files.Controls.Count > 0 Then
            files.RowCount = files.Controls.Count
            For index = 0 To files.RowCount - 1
                files.RowStyles.Add(New RowStyle(SizeType.AutoSize))
            Next
            card.Controls.Add(files, 0, 2)
        Else
            files.Dispose()
        End If
        Return card
    End Function

    Private Sub SizeMessageCards()
        Dim width = Math.Max(100, CInt((messageScroll.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - messageCards.Padding.Horizontal) * 0.82) - 36)
        messageCards.SuspendLayout()
        For Each card As TableLayoutPanel In messageCards.Controls
            Dim body = card.Controls.OfType(Of TextBox)().First()
            body.Visible = body.Text <> ""
            If body.Visible Then
                Dim measureFlags = TextFormatFlags.WordBreak Or TextFormatFlags.TextBoxControl Or TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding
                Dim height = TextRenderer.MeasureText(body.Text & " ", body.Font, New Size(width, Integer.MaxValue), measureFlags).Height
                body.Height = Math.Max(body.Font.Height, height) + 2
            End If
            Dim files = card.GetControlFromPosition(0, 2)
            If files Is Nothing Then Continue For
            For Each item As Control In files.Controls
                item.MaximumSize = New Size(width, 0)
            Next
        Next
        messageCards.ResumeLayout(True)
    End Sub

    Private Async Function OpenThreadAttachmentAsync(entry As NasShare.ShareMessage, attachment As NasShare.ShareFile) As Task
        Dim index = drawingFiles.FindIndex(Function(item) item.Message.Id = entry.Id AndAlso item.File.Index = attachment.Index)
        If index < 0 Then
            Await PreviewAttachmentAsync(entry, attachment)
        Else
            SetReaderView(ReadingView.Attachments)
            receivedFiles.SelectedIndex = index
            receivedFiles.Focus()
        End If
    End Function

    Protected Overrides Function ProcessCmdKey(ByRef msg As Message, keyData As Keys) As Boolean
        If keyData = (Keys.Control Or Keys.F) Then
            searchBox.Focus()
            searchBox.SelectAll()
            Return True
        End If
        If keyData = (Keys.Control Or Keys.N) AndAlso newButton.Visible AndAlso newButton.Enabled Then
            newButton.PerformClick()
            Return True
        End If
        Return MyBase.ProcessCmdKey(msg, keyData)
    End Function
End Class
