Imports System.Drawing
Imports System.Windows.Forms

''' <summary>
''' 1.16.0 vestlusakna juhtelemendid ja paigutus: vaadete riba | loend (pealkiri, otsing, filtrid, loend) | parem paan
''' (päis, sakid, vestlus / teemad / manused / painutuse andmed). Kasutaja sisu (nimed, tekstid, failinimed) joonistavad
''' elemendid ise, seda ei tõlgita.
''' </summary>
Partial Friend NotInheritable Class ShareInboxForm
    ' ---- vaadete riba ja loend ----
    Private ReadOnly railBar As New ChatRail()
    Private ReadOnly listColumn As New Panel With {.Dock = DockStyle.Left, .Width = 370, .Margin = Padding.Empty, .Padding = Padding.Empty}
    Private ReadOnly listStack As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 7, .Margin = Padding.Empty}
    Private ReadOnly titleRow As New TableLayoutPanel With {.ColumnCount = 3, .RowCount = 1, .Dock = DockStyle.Fill, .AutoSize = True,
        .Margin = Padding.Empty, .Padding = New Padding(14, 12, 10, 6)}
    Private ReadOnly viewTitle As New Label With {.AutoSize = True, .UseMnemonic = False, .Anchor = AnchorStyles.Left, .Margin = Padding.Empty}
    Private ReadOnly newButton As New Button With {.Text = "+  Uus", .AutoSize = True, .Tag = "primary", .Anchor = AnchorStyles.Right,
        .Margin = Padding.Empty}
    Private ReadOnly searchBox As New TextBox With {.Dock = DockStyle.Fill, .Margin = New Padding(14, 2, 12, 8)}
    Private ReadOnly chipsMain As New ChatChips With {.Dock = DockStyle.Top, .Margin = New Padding(12, 0, 8, 6)}
    Private ReadOnly chipsExtra As New ChatChips With {.Dock = DockStyle.Top, .Margin = New Padding(12, 0, 8, 6), .Visible = False}
    Private ReadOnly entryList As New ChatListView With {.Dock = DockStyle.Fill, .Margin = Padding.Empty}
    Private ReadOnly statusLine As New ChatStatusLine With {.Dock = DockStyle.Top}
    Private ReadOnly listSplitter As New Splitter With {.Dock = DockStyle.Left, .Width = 5}

    ' ---- parem paan ----
    Private ReadOnly mainArea As New Panel With {.Dock = DockStyle.Fill, .Margin = Padding.Empty}
    Private ReadOnly emptyView As New ChatEmptyView()
    Private ReadOnly paneStack As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 3, .Margin = Padding.Empty,
        .Visible = False}
    Private ReadOnly headerBar As New ChatHeader()
    Private ReadOnly statePill As New ChatPill()
    Private ReadOnly openThreadButton As New Button With {.Text = "Ava vestluses", .AutoSize = True, .Tag = "compact"}
    Private ReadOnly doneButton As New Button With {.Text = "Märgi tehtuks…", .AutoSize = True, .Tag = "compact"}
    Private ReadOnly openButton As New Button With {.Text = "Ava programmis", .AutoSize = True, .Tag = "primary"}
    Private ReadOnly moreButton As New ChatIconButton(ChatGlyph.More, "Rohkem")
    Private ReadOnly tabBar As New ChatTabs With {.Anchor = AnchorStyles.Left Or AnchorStyles.Right Or AnchorStyles.Top}
    Private ReadOnly pageHost As New Panel With {.Dock = DockStyle.Fill, .Margin = Padding.Empty}
    Private ReadOnly chatPage As New Panel With {.Dock = DockStyle.Fill, .Margin = Padding.Empty}
    Private ReadOnly timeline As New ChatTimeline With {.Dock = DockStyle.Fill}
    Private ReadOnly composer As New ChatComposer()
    Private ReadOnly threadList As New ChatListView With {.Dock = DockStyle.Fill}
    Private ReadOnly filesPage As New Panel With {.Dock = DockStyle.Fill, .Margin = Padding.Empty}
    Private ReadOnly fileList As New ChatListView With {.Dock = DockStyle.Left, .Width = 300}
    Private ReadOnly fileSplitter As New Splitter With {.Dock = DockStyle.Left, .Width = 5}
    Private ReadOnly fileSide As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 2, .Margin = Padding.Empty,
        .Padding = New Padding(14, 12, 14, 12)}
    Private ReadOnly filePreview As New DrawingAttachmentPreview With {.Margin = Padding.Empty}
    Private ReadOnly fileButtons As New FlowLayoutPanel With {.Dock = DockStyle.Fill, .AutoSize = True, .WrapContents = True,
        .FlowDirection = FlowDirection.RightToLeft, .Margin = New Padding(0, 10, 0, 0)}
    Private ReadOnly openOriginalButton As New Button With {.Text = "Ava originaal…", .AutoSize = True, .Tag = "primary"}
    Private ReadOnly saveFileButton As New Button With {.Text = "Salvesta…", .AutoSize = True}
    Private ReadOnly showInChatButton As New Button With {.Text = "Näita vestluses", .AutoSize = True}
    Private ReadOnly bendView As New ChatBendView()

    Private Sub BuildLayout()
        viewTitle.Font = New Font(Font.FontFamily, Font.SizeInPoints + 6.0F, FontStyle.Bold)
        searchBox.PlaceholderText = ChatStyle.T("Otsi sõnumit või manust")
        searchBox.AccessibleName = ChatStyle.T("Otsi postkastist")

        titleRow.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        titleRow.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        titleRow.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        titleRow.Controls.Add(viewTitle, 0, 0)
        titleRow.Controls.Add(selectButton, 1, 0)
        titleRow.Controls.Add(newButton, 2, 0)
        BuildSelectBar()

        listStack.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        For row = 0 To 6
            listStack.RowStyles.Add(If(row = 4, New RowStyle(SizeType.Percent, 100), New RowStyle(SizeType.AutoSize)))
        Next
        listStack.Controls.Add(titleRow, 0, 0)
        listStack.Controls.Add(searchBox, 0, 1)
        listStack.Controls.Add(chipsMain, 0, 2)
        listStack.Controls.Add(chipsExtra, 0, 3)
        listStack.Controls.Add(entryList, 0, 4)
        listStack.Controls.Add(selectBar, 0, 5)
        listStack.Controls.Add(statusLine, 0, 6)
        listColumn.Controls.Add(listStack)

        headerBar.SetButtons(statePill, openThreadButton, doneButton, openButton, moreButton)
        paneStack.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        paneStack.RowStyles.Add(New RowStyle(SizeType.Absolute, 60))
        paneStack.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        paneStack.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        paneStack.Controls.Add(headerBar, 0, 0)
        paneStack.Controls.Add(tabBar, 0, 1)
        paneStack.Controls.Add(pageHost, 0, 2)

        ' Dokkimine käib lisamise vastupidises järjekorras: kirjutamisriba alla, vestlus täidab ülejäänu.
        chatPage.Controls.Add(timeline)
        chatPage.Controls.Add(composer)

        fileButtons.Controls.AddRange({openOriginalButton, saveFileButton, showInChatButton})
        fileSide.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        fileSide.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        fileSide.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        fileSide.Controls.Add(filePreview, 0, 0)
        fileSide.Controls.Add(fileButtons, 0, 1)
        filesPage.Controls.Add(fileSide)
        filesPage.Controls.Add(fileSplitter)
        filesPage.Controls.Add(fileList)

        For Each page In New Control() {chatPage, threadList, filesPage, bendView}
            page.Visible = page Is chatPage
            pageHost.Controls.Add(page)
        Next

        mainArea.Controls.Add(paneStack)
        mainArea.Controls.Add(emptyView)
        Controls.Add(mainArea)
        Controls.Add(listSplitter)
        Controls.Add(listColumn)
        Controls.Add(railBar)
    End Sub

    ''' <summary>Vestluse värvid ja seadme pikslites suurused (pärast AppTheme.Apply-d, mis kõik üle värvib).</summary>
    Private Sub ApplyColors()
        For Each control In New Control() {listColumn, listStack, titleRow, chipsMain, chipsExtra, entryList, statusLine, selectBar, selectButtons, selectCount}
            control.BackColor = ChatStyle.ListBack
        Next
        selectCount.ForeColor = ChatStyle.Ink
        viewTitle.BackColor = ChatStyle.ListBack
        viewTitle.ForeColor = ChatStyle.Ink
        listSplitter.BackColor = ChatStyle.LineColor
        fileSplitter.BackColor = ChatStyle.LineColor
        mainArea.BackColor = ChatStyle.PaneBack
        timeline.BackColor = ChatStyle.PaneBack
        emptyView.BackColor = ChatStyle.PaneBack
        For Each control In New Control() {paneStack, headerBar, tabBar, pageHost, chatPage, threadList, filesPage, fileList, fileSide,
                                           filePreview, fileButtons}
            control.BackColor = ChatStyle.HeaderBack
        Next
        For Each label In filePreview.Controls.OfType(Of Label)()
            label.BackColor = ChatStyle.HeaderBack
        Next
        composer.ApplyColors()
        bendView.ApplyColors()
        ChatStyle.Recolor(filesPage, ChatStyle.HeaderBack)
        fileSplitter.BackColor = ChatStyle.LineColor

        Dim icon = LogicalToDeviceUnits(34)
        moreButton.MinimumSize = New Size(icon, icon)
        statePill.MinimumSize = Size.Empty
        statePill.Padding = Padding.Empty
        paneStack.RowStyles(0).Height = headerBar.PreferredHeight()
        listSplitter.MinSize = LogicalToDeviceUnits(280)
        listSplitter.MinExtra = LogicalToDeviceUnits(440)
        fileSplitter.MinSize = LogicalToDeviceUnits(190)
        fileSplitter.MinExtra = LogicalToDeviceUnits(240)
    End Sub

    ''' <summary>Loendi veeru laius: vähemalt 280, paremale paanile jääb vähemalt 440.</summary>
    Private Sub SetListWidth(width As Integer)
        Dim least = LogicalToDeviceUnits(280)
        Dim most = Math.Max(least, ClientSize.Width - railBar.Width - listSplitter.Width - LogicalToDeviceUnits(440))
        Dim wanted = Math.Clamp(width, least, most)
        If listColumn.Width <> wanted Then listColumn.Width = wanted
    End Sub
End Class
