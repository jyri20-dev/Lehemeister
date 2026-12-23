Imports System.Collections.Generic
Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.IO
Imports System.Linq
Imports System.Net.Http
Imports System.Text.RegularExpressions
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows.Forms
Imports DxfSorter.Chat

''' <summary>
''' Vestluse ajajoon (Messengeri/WhatsAppi moodi mullid, Outlooki teemad): päeva- ja teemaeraldajad, pildid, failid, Painutuse kaart,
''' reaktsioonid, ✓/✓✓. Kogu kasutaja sisu joonistatakse ise (UiTranslate seda ei puutu). Joonistatakse ainult nähtav osa.
''' </summary>
Friend NotInheritable Class ChatTimeline
    Inherits Control

    Private Enum HitKind
        Bubble
        File
        BendOpen
        BendData
        Link
        Quote
        Reaction
        Subject
        Footer
        ToolReact
        ToolReply
        ToolCopy
        ToolMore
        Jump
    End Enum

    Private NotInheritable Class Hit
        Public Kind As HitKind
        Public Box As Rectangle
        Public Block As Block
        Public File As ChatFile
        Public Text As String = ""
        Public Tip As String = ""
    End Class

    Private NotInheritable Class Block
        Public Row As ChatRow
        Public Top As Integer
        Public Height As Integer
        Public Bubble As Rectangle
        Public Avatar As Rectangle
        Public NameBox As Rectangle
        Public Quote As ChatItem
        Public QuoteBox As Rectangle
        Public SuggestionBox As Rectangle
        Public ReadOnly Pictures As New List(Of (File As ChatFile, Box As Rectangle, Marked As Boolean))
        Public BendBox As Rectangle
        Public BendPicture As Rectangle
        Public BendPictureFile As ChatFile
        Public ReadOnly BendLines As New List(Of (Text As String, Box As Rectangle, Ink As Color, Bold As Boolean))
        Public OpenButton As Rectangle
        Public DataButton As Rectangle
        Public ReadOnly Chips As New List(Of (File As ChatFile, Box As Rectangle))
        Public TextBox As Rectangle
        Public Body As String = ""
        Public ReadOnly Links As New List(Of (Url As String, Box As Rectangle))
        Public NoteBox As Rectangle
        Public Note As String = ""
        Public Footer As Rectangle
        Public ReadOnly Reactions As New List(Of (Emoji As String, Count As Integer, Mine As Boolean, Box As Rectangle, Names As String))

        Public ReadOnly Property Item As ChatItem
            Get
                Return Row.Item
            End Get
        End Property
    End Class

    Private Shared ReadOnly LinkPattern As New Regex("https?://[^\s<>""]+", RegexOptions.Compiled Or RegexOptions.IgnoreCase)
    Private Const PictureLimit As Long = 15L * 1024 * 1024

    Private ReadOnly scroll As New VScrollBar With {.Dock = DockStyle.Right}
    Private ReadOnly tips As New ToolTip With {.AutoPopDelay = 15000}
    Private ReadOnly highlightTimer As New System.Windows.Forms.Timer With {.Interval = 1600}
    Private ReadOnly thumbnails As New Dictionary(Of String, Bitmap)(StringComparer.Ordinal)
    Private ReadOnly pendingThumbs As New HashSet(Of String)(StringComparer.Ordinal)
    Private ReadOnly failedThumbs As New HashSet(Of String)(StringComparer.Ordinal)
    Private ReadOnly requestedBends As New HashSet(Of String)(StringComparer.Ordinal)
    Private ReadOnly thumbGate As New SemaphoreSlim(2)
    Private ReadOnly blocks As New List(Of Block)
    Private rows As New List(Of ChatRow)
    Private textFont As Font
    Private boldFont As Font
    Private smallFont As Font
    Private smallBold As Font
    Private emojiFont As Font
    Private offset As Integer
    Private contentHeight As Integer
    Private hoverBlock As Block
    Private hoverHit As Hit
    Private selectedIdValue As String = ""
    Private highlightId As String = ""
    Private unseenBelow As Integer
    Private knownIds As New HashSet(Of String)(StringComparer.Ordinal)
    Private lastTip As String = ""

    ''' <summary>Rühmas ja kanalil näidatakse teiste nimesid.</summary>
    Public Property ShowSenders As Boolean
    ''' <summary>Reaktsioonid, tärnid ja nägemise märgid (NAS chat ≥ 2).</summary>
    Public Property CanReact As Boolean
    Public Property CanReply As Boolean = True
    ''' <summary>Tekst, kui sõnumeid veel pole.</summary>
    Public Property EmptyText As String = ""
    ''' <summary>Manuse kohalik fail (laadib vajadusel NAS-ist).</summary>
    Public Property FetchFile As Func(Of ChatItem, ChatFile, Task(Of String))

    Public Event FileOpened(item As ChatItem, file As ChatFile)
    Public Event BendOpenClicked(item As ChatItem)
    Public Event BendDataClicked(item As ChatItem)
    Public Event ReplyClicked(item As ChatItem)
    Public Event ReactClicked(item As ChatItem, location As Point)
    Public Event ReactionToggled(item As ChatItem, emoji As String)
    Public Event MenuRequested(item As ChatItem, file As ChatFile, location As Point)
    Public Event StateClicked(item As ChatItem, location As Point)
    Public Event LinkClicked(url As String)
    ''' <summary>Sõnumi tekst kopeeriti lõikelauale (nupp sõnumi kõrval või Ctrl+C).</summary>
    Public Event TextCopied(item As ChatItem)
    ''' <summary>Topeltklõps sõnumi tekstil: tekst valitavana eraldi aknas (osa tekstist saab kopeerida).</summary>
    Public Event TextViewRequested(item As ChatItem)
    ''' <summary>Vanem NAS: Painutuse kaardi andmed tuleb eraldi küsida.</summary>
    Public Event NeedBend(item As ChatItem)

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or
                 ControlStyles.ResizeRedraw Or ControlStyles.Selectable Or ControlStyles.StandardClick Or ControlStyles.StandardDoubleClick, True)
        TabStop = True
        AccessibleName = ChatStyle.T("Vestlus")
        AccessibleRole = AccessibleRole.List
        BackColor = ChatStyle.PaneBack
        Controls.Add(scroll)
        ChatStyle.ThemeScrollBar(scroll)
        AddHandler scroll.ValueChanged, Sub()
                                            offset = scroll.Value
                                            If AtBottom Then unseenBelow = 0
                                            Invalidate()
                                        End Sub
        AddHandler highlightTimer.Tick, Sub()
                                            highlightTimer.Stop()
                                            highlightId = ""
                                            Invalidate()
                                        End Sub
    End Sub

    Protected Overrides Sub OnFontChanged(e As EventArgs)
        MyBase.OnFontChanged(e)
        ResetFonts()
        Relayout(keepPosition:=True)
    End Sub

    Private Sub ResetFonts()
        textFont?.Dispose() : boldFont?.Dispose() : smallFont?.Dispose() : smallBold?.Dispose() : emojiFont?.Dispose()
        textFont = New Font(Font.FontFamily, Font.SizeInPoints)
        boldFont = New Font(Font.FontFamily, Font.SizeInPoints, FontStyle.Bold)
        smallFont = New Font(Font.FontFamily, Math.Max(7.5F, Font.SizeInPoints - 2.0F))
        smallBold = New Font(Font.FontFamily, Math.Max(7.5F, Font.SizeInPoints - 2.0F), FontStyle.Bold)
        emojiFont = New Font("Segoe UI Emoji", Math.Max(8.0F, Font.SizeInPoints - 1.0F))
    End Sub

    Private Sub EnsureFonts()
        If textFont Is Nothing Then ResetFonts()
    End Sub

    Private Function U(value As Integer) As Integer
        Return LogicalToDeviceUnits(value)
    End Function

    Private ReadOnly Property ViewWidth As Integer
        Get
            Return Math.Max(U(200), ClientSize.Width - scroll.Width)
        End Get
    End Property

    Private ReadOnly Property MaxOffset As Integer
        Get
            Return Math.Max(0, contentHeight - ClientSize.Height)
        End Get
    End Property

    Public ReadOnly Property AtBottom As Boolean
        Get
            Return offset >= MaxOffset - U(6)
        End Get
    End Property

    Public ReadOnly Property SelectedItem As ChatItem
        Get
            Return rows.Where(Function(row) row.Kind = ChatRowKind.Message).Select(Function(row) row.Item).FirstOrDefault(Function(item) item.Id = selectedIdValue)
        End Get
    End Property

    Public ReadOnly Property MessageCount As Integer
        Get
            Return rows.Where(Function(row) row.Kind = ChatRowKind.Message).Count()
        End Get
    End Property

    ''' <summary>Näitab read. reset = uus vestlus (alusta uutest sõnumitest või lõpust), muidu kerimiskoht püsib.</summary>
    Public Sub SetRows(value As List(Of ChatRow), reset As Boolean)
        EnsureFonts()
        Dim arrived = value.Where(Function(row) row.Kind = ChatRowKind.Message AndAlso Not knownIds.Contains(row.Item.Id) AndAlso Not row.Item.Mine).Count()
        Dim wasBottom = reset OrElse AtBottom
        Dim mineArrived = Not reset AndAlso value.Any(Function(row) row.Kind = ChatRowKind.Message AndAlso row.Item.Mine AndAlso Not knownIds.Contains(row.Item.Id))
        If reset Then
            unseenBelow = 0
            requestedBends.Clear()
            selectedIdValue = ""
            highlightId = ""
            failedThumbs.Clear()
        ElseIf Not wasBottom Then
            unseenBelow += arrived
        End If
        Dim anchor = CaptureAnchor()
        rows = value
        knownIds = New HashSet(Of String)(value.Where(Function(row) row.Kind = ChatRowKind.Message).Select(Function(row) row.Item.Id), StringComparer.Ordinal)
        Build()
        If reset Then
            Dim unread = blocks.FirstOrDefault(Function(block) block.Row.Kind = ChatRowKind.NewMessages)
            If unread IsNot Nothing Then ScrollTo(unread.Top - U(8)) Else ScrollTo(MaxOffset)
        ElseIf wasBottom OrElse mineArrived Then
            ScrollTo(MaxOffset)
        Else
            Restore(anchor)
        End If
        If AtBottom Then unseenBelow = 0
        hoverBlock = Nothing
        hoverHit = Nothing
        Invalidate()
    End Sub

    ''' <summary>Uuesti paigutamine (laius või andmed muutusid).</summary>
    Public Sub Relayout(Optional keepPosition As Boolean = True)
        If textFont Is Nothing Then Return
        Dim bottom = AtBottom
        Dim anchor = CaptureAnchor()
        Build()
        If keepPosition Then
            If bottom Then ScrollTo(MaxOffset) Else Restore(anchor)
        End If
        Invalidate()
    End Sub

    Private Function CaptureAnchor() As (Id As String, Delta As Integer)
        Dim first = blocks.FirstOrDefault(Function(block) block.Row.Kind = ChatRowKind.Message AndAlso block.Top + block.Height > offset)
        If first Is Nothing Then Return (Nothing, 0)
        Return (first.Item.Id, first.Top - offset)
    End Function

    Private Sub Restore(anchor As (Id As String, Delta As Integer))
        Dim same = If(anchor.Id Is Nothing, Nothing, blocks.FirstOrDefault(Function(block) block.Row.Kind = ChatRowKind.Message AndAlso block.Item.Id = anchor.Id))
        ScrollTo(If(same Is Nothing, offset, same.Top - anchor.Delta))
    End Sub

    Private Sub ScrollTo(value As Integer)
        offset = Math.Clamp(value, 0, MaxOffset)
        scroll.Minimum = 0
        scroll.LargeChange = Math.Max(1, ClientSize.Height)
        scroll.SmallChange = U(24)
        scroll.Maximum = Math.Max(0, Math.Max(contentHeight, ClientSize.Height) - 1)
        ' Laius on kerimisribale alati reserveeritud (ViewWidth), seega peitmine ei muuda paigutust.
        scroll.Visible = contentHeight > ClientSize.Height
        Dim target = Math.Clamp(offset, 0, Math.Max(0, scroll.Maximum - scroll.LargeChange + 1))
        If scroll.Value <> target Then scroll.Value = target
        offset = scroll.Value
        Invalidate()
    End Sub

    ''' <summary>Keri sõnumini ja tõsta see hetkeks esile.</summary>
    Public Function ScrollToMessage(id As String) As Boolean
        Dim target = blocks.FirstOrDefault(Function(block) block.Row.Kind = ChatRowKind.Message AndAlso block.Item.Id = id)
        If target Is Nothing Then Return False
        ScrollTo(target.Top - Math.Max(U(12), (ClientSize.Height - target.Height) \ 3))
        highlightId = id
        selectedIdValue = id
        highlightTimer.Stop()
        highlightTimer.Start()
        Invalidate()
        Return True
    End Function

    Protected Overrides Sub OnSizeChanged(e As EventArgs)
        MyBase.OnSizeChanged(e)
        If Width > 0 AndAlso Height > 0 Then Relayout(keepPosition:=True)
    End Sub

    ' ---- paigutus ----

    Private Sub Build()
        blocks.Clear()
        contentHeight = U(6)
        If textFont Is Nothing Then Return
        Dim width = ViewWidth
        Dim byId = rows.Where(Function(row) row.Kind = ChatRowKind.Message).ToDictionary(Function(row) row.Item.Id, Function(row) row.Item, StringComparer.Ordinal)
        Dim previous As ChatItem = Nothing
        Using g = CreateGraphics()
            For Each row In rows
                Dim block As New Block With {.Row = row, .Top = contentHeight}
                Select Case row.Kind
                    Case ChatRowKind.Day
                        block.Height = smallFont.Height + U(16)
                    Case ChatRowKind.NewMessages
                        block.Height = smallFont.Height + U(14)
                    Case ChatRowKind.Subject
                        block.Height = boldFont.Height + U(22)
                        LayoutSubject(g, block, width)
                    Case Else
                        LayoutMessage(g, block, width, previous, byId)
                        previous = row.Item
                End Select
                blocks.Add(block)
                contentHeight += block.Height
            Next
        End Using
        contentHeight += U(10)
    End Sub

    Private Sub LayoutSubject(g As Graphics, block As Block, width As Integer)
        Dim title = block.Row.Text
        ' Ettepanekul pole vestluse olekut (tehtud/tegemata on päises); lahendatud vms olek näidatakse siiski.
        Dim item = block.Row.Item
        Dim stated = Not item.Suggestion OrElse item.State <> "waiting"
        Dim stateWidth = If(stated, ChatStyle.LineWidth(g, ChatStyle.StateName(item.State), smallFont) + U(34), 0)
        Dim titleWidth = Math.Min(width - U(60) - stateWidth, ChatStyle.LineWidth(g, title, boldFont) + U(2))
        Dim total = titleWidth + stateWidth + U(If(stated, 30, 24))
        Dim left = (width - total) \ 2
        block.Bubble = New Rectangle(left, U(8), total, boldFont.Height + U(10))
        block.TextBox = New Rectangle(left + U(12), block.Bubble.Top + U(5), titleWidth, boldFont.Height)
        block.Footer = If(stated, New Rectangle(block.TextBox.Right + U(10), block.Bubble.Top + U(3), stateWidth - U(4), block.Bubble.Height - U(6)), Rectangle.Empty)
    End Sub

    Private Function Wrapped(g As Graphics, value As String, face As Font, maxWidth As Integer) As Size
        If value = "" Then Return Size.Empty
        Dim measured = TextRenderer.MeasureText(g, value, face, New Size(maxWidth, Integer.MaxValue), ChatStyle.WrapFlags)
        Return New Size(Math.Min(maxWidth, measured.Width), measured.Height)
    End Function

    Private Shared Function Source(item As ChatItem) As NasShare.ShareMessage
        Return TryCast(item.Source, NasShare.ShareMessage)
    End Function

    ''' <summary>
    ''' Mulli nimerida. Rühmas ja kanalil saatja nimi; 1.17.0: jagatud konto otsevestluses töötaja nimi ja kellele sõnum on
    ''' ("Nimi", "Sina → Nimi"), et oleks näha, kes sama konto alt kirjutas.
    ''' </summary>
    Private Function SenderText(item As ChatItem) As String
        If item.FromOperator = "" AndAlso item.ToOperator = "" Then Return If(ShowSenders AndAlso Not item.Mine, item.FromName, "")
        If ShowSenders AndAlso Not item.Mine Then Return item.FromName
        Return ChatBoard.OperatorLine(item, ChatStyle.T("Sina"))
    End Function

    Private Sub LayoutMessage(g As Graphics, block As Block, width As Integer, previous As ChatItem, byId As Dictionary(Of String, ChatItem))
        Dim item = block.Item
        Dim share = Source(item)
        Dim mine = item.Mine
        Dim side = U(16)
        Dim avatarSize = U(32)
        Dim avatarSpace = avatarSize + U(8)
        Dim padX = U(12)
        Dim padY = U(8)
        Dim room = width - side * 2 - avatarSpace
        Dim maxBubble = Math.Max(U(200), Math.Min(U(640), CInt(room * 0.88)))
        maxBubble = Math.Min(maxBubble, width - side * 2 - If(mine, 0, avatarSpace))
        Dim inner = maxBubble - padX * 2

        ' 1. Osade suurused.
        Dim nameSize = Size.Empty
        Dim nameText = SenderText(item)
        If nameText <> "" AndAlso block.Row.FirstOfRun Then
            nameSize = New Size(Math.Min(inner, ChatStyle.LineWidth(g, nameText, smallBold) + U(4)), smallBold.Height + U(3))
        End If
        Dim target As ChatItem = Nothing
        If item.ReplyTo <> "" AndAlso byId.TryGetValue(item.ReplyTo, target) AndAlso (previous Is Nothing OrElse previous.Id <> target.Id) Then block.Quote = target
        Dim quoteSize = Size.Empty
        If block.Quote IsNot Nothing Then
            Dim excerpt = QuoteText(block.Quote)
            Dim widest = Math.Max(ChatStyle.LineWidth(g, block.Quote.FromName, smallBold), ChatStyle.LineWidth(g, excerpt, smallFont))
            quoteSize = New Size(Math.Min(inner, Math.Max(U(160), widest + U(24))), smallFont.Height * 2 + U(12))
        End If
        Dim suggestionSize = If(item.Suggestion, New Size(ChatStyle.LineWidth(g, "★ " & ChatStyle.T("parandusettepanek"), smallBold) + U(6), smallBold.Height + U(4)), Size.Empty)

        Dim pictures As New List(Of (File As ChatFile, Size As Size, Marked As Boolean))
        Dim pictureBox As New Size(Math.Min(inner, U(280)), U(180))
        Dim preview = item.Files.FirstOrDefault(Function(file) file.IsPreview)
        If preview IsNot Nothing AndAlso Not item.IsBend Then pictures.Add((preview, pictureBox, True))
        Dim attachments = item.Attachments.ToList()
        For Each file In attachments.Where(Function(entry) entry.IsImage AndAlso entry.Size <= PictureLimit)
            pictures.Add((file, pictureBox, False))
        Next
        Dim chips = attachments.Where(Function(entry) Not (entry.IsImage AndAlso entry.Size <= PictureLimit)).ToList()
        Dim chipWidth = 0
        For Each file In chips
            chipWidth = Math.Max(chipWidth, Math.Max(ChatStyle.LineWidth(g, file.Name, textFont), ChatStyle.LineWidth(g, file.SizeText, smallFont)) + U(64))
        Next
        chipWidth = If(chips.Count = 0, 0, Math.Min(inner, Math.Max(U(220), chipWidth)))
        Dim chipHeight = textFont.Height + smallFont.Height + U(10)

        Dim bendSize = Size.Empty
        Dim bendLines As New List(Of (Text As String, Height As Integer, Ink As Color, Bold As Boolean))
        Dim bendPictureHeight = 0
        Dim buttonHeight = textFont.Height + U(10)
        If item.IsBend Then
            Dim bendWidth = Math.Min(inner, Math.Max(U(260), Math.Min(U(380), inner)))
            Dim info = BendOf(item)
            Dim content = bendWidth - U(20)
            bendLines.Add((ChatStyle.T("Painutuse seadistus"), smallBold.Height, AppTheme.MutedText, True))
            If info.Known Then
                If info.Verdict <> "" Then bendLines.Add((info.Verdict, Wrapped(g, info.Verdict, boldFont, content).Height, VerdictColor(info.Verdict), True))
                If info.Summary <> "" Then bendLines.Add((info.Summary, Wrapped(g, info.Summary, smallFont, content).Height, ChatStyle.Ink, False))
                If info.Tools <> "" Then
                    Dim text = ChatStyle.T("Tööriistad:") & " " & info.Tools
                    bendLines.Add((text, Wrapped(g, text, smallFont, content).Height, AppTheme.MutedText, False))
                End If
                If info.Reason <> "" Then
                    Dim text = ChatStyle.T("Probleem / põhjus:") & " " & info.Reason
                    bendLines.Add((text, Wrapped(g, text, smallFont, content).Height, AppTheme.WarningText, False))
                End If
            Else
                bendLines.Add((ChatStyle.T("Laadin andmeid…"), smallFont.Height, AppTheme.MutedText, False))
            End If
            bendPictureHeight = If(preview IsNot Nothing, U(130), 0)
            Dim height = U(10) + bendLines.Sum(Function(line) line.Height + U(3)) + bendPictureHeight + If(bendPictureHeight > 0, U(6), 0) + buttonHeight + U(14)
            bendSize = New Size(bendWidth, height)
        End If

        Dim body = item.Text.TrimEnd()
        If body = "" AndAlso attachments.Count = 0 AndAlso preview Is Nothing AndAlso Not item.IsBend Then body = item.Title
        block.Body = body
        Dim textSize = Wrapped(g, body, textFont, inner)
        Dim links = LinkPattern.Matches(body).Cast(Of Match)().Select(Function(match) match.Value.TrimEnd("."c, ","c, ")"c, ";"c, "!"c, "?"c)).Distinct().Take(5).ToList()
        Dim linkWidth = 0
        For Each link In links
            linkWidth = Math.Max(linkWidth, Math.Min(inner, ChatStyle.LineWidth(g, link, smallFont) + U(20)))
        Next

        If item.Suggestion AndAlso share IsNot Nothing AndAlso share.Done Then
            block.Note = "✓ " & ChatStyle.T("Tehtud") & If(share.DoneNote = "", "", ": " & share.DoneNote)
        End If
        Dim noteSize = If(block.Note = "", Size.Empty, Wrapped(g, block.Note, smallFont, inner))

        Dim time = item.Sent.ToString("HH:mm", Globalization.CultureInfo.InvariantCulture)
        Dim footerWidth = ChatStyle.LineWidth(g, time, smallFont) + If(mine AndAlso CanReact, U(22), 0) + If(item.Starred, U(18), 0) + U(4)

        ' 2. Mulli laius.
        Dim widths = {nameSize.Width, quoteSize.Width, suggestionSize.Width, textSize.Width, chipWidth, linkWidth, bendSize.Width, noteSize.Width, footerWidth,
                      If(pictures.Count > 0, pictureBox.Width, 0)}
        Dim bubbleWidth = Math.Min(maxBubble, Math.Max(U(76), widths.Max() + padX * 2))
        Dim left = If(mine, width - side - bubbleWidth, side + avatarSpace)
        Dim x = left + padX
        Dim y = If(block.Row.FirstOfRun, U(8), U(2))
        Dim bubbleTop = y
        y += padY

        ' 3. Osade asukohad.
        If Not nameSize.IsEmpty Then
            block.NameBox = New Rectangle(x, y, bubbleWidth - padX * 2, nameSize.Height)
            y += nameSize.Height
        End If
        If Not quoteSize.IsEmpty Then
            block.QuoteBox = New Rectangle(x, y, bubbleWidth - padX * 2, quoteSize.Height)
            y += quoteSize.Height + U(6)
        End If
        If Not suggestionSize.IsEmpty Then
            block.SuggestionBox = New Rectangle(x, y, bubbleWidth - padX * 2, suggestionSize.Height)
            y += suggestionSize.Height
        End If
        For Each picture In pictures
            block.Pictures.Add((picture.File, New Rectangle(x, y, picture.Size.Width, picture.Size.Height), picture.Marked))
            y += picture.Size.Height + U(6)
        Next
        If Not bendSize.IsEmpty Then
            block.BendBox = New Rectangle(x, y, bubbleWidth - padX * 2, bendSize.Height)
            Dim by = y + U(8)
            Dim contentWidth = block.BendBox.Width - U(20)
            For index = 0 To bendLines.Count - 1
                Dim line = bendLines(index)
                block.BendLines.Add((line.Text, New Rectangle(x + U(10), by, contentWidth, line.Height), line.Ink, line.Bold))
                by += line.Height + U(3)
                If index = 0 AndAlso bendPictureHeight > 0 Then
                    block.BendPictureFile = preview
                    block.BendPicture = New Rectangle(x + U(10), by, contentWidth, bendPictureHeight)
                    by += bendPictureHeight + U(6)
                End If
            Next
            by += U(4)
            Dim openText = ChatStyle.T("Ava programmis")
            Dim dataText = ChatStyle.T("Andmed")
            Dim openWidth = ChatStyle.LineWidth(g, openText, textFont) + U(24)
            Dim dataWidth = ChatStyle.LineWidth(g, dataText, textFont) + U(24)
            block.OpenButton = New Rectangle(x + U(10), by, Math.Min(openWidth, contentWidth), buttonHeight)
            If openWidth + U(8) + dataWidth <= contentWidth Then
                block.DataButton = New Rectangle(block.OpenButton.Right + U(8), by, dataWidth, buttonHeight)
            Else
                block.DataButton = New Rectangle(x + U(10), by + buttonHeight + U(6), Math.Min(dataWidth, contentWidth), buttonHeight)
                block.BendBox = New Rectangle(block.BendBox.Left, block.BendBox.Top, block.BendBox.Width, block.BendBox.Height + buttonHeight + U(6))
            End If
            y = block.BendBox.Bottom + U(6)
        End If
        For Each file In chips
            block.Chips.Add((file, New Rectangle(x, y, bubbleWidth - padX * 2, chipHeight)))
            y += chipHeight + U(6)
        Next
        If textSize.Height > 0 Then
            block.TextBox = New Rectangle(x, y, bubbleWidth - padX * 2, textSize.Height)
            y += textSize.Height + U(2)
        End If
        For Each link In links
            block.Links.Add((link, New Rectangle(x, y, bubbleWidth - padX * 2, smallFont.Height + U(4))))
            y += smallFont.Height + U(4)
        Next
        If block.Note <> "" Then
            block.NoteBox = New Rectangle(x, y, bubbleWidth - padX * 2, noteSize.Height)
            y += noteSize.Height + U(2)
        End If
        block.Footer = New Rectangle(left + bubbleWidth - padX - footerWidth, y, footerWidth, smallFont.Height + U(2))
        y += smallFont.Height + U(2) + U(4)
        block.Bubble = New Rectangle(left, bubbleTop, bubbleWidth, y - bubbleTop)
        If Not mine Then block.Avatar = New Rectangle(side, bubbleTop, avatarSize, avatarSize)

        If item.Reactions.Count > 0 Then
            Dim groups = item.Reactions.GroupBy(Function(r) r.Emoji).ToList()
            Dim chipsList = groups.Select(Function(group)
                                              Dim label = group.Key & If(group.Count() > 1, " " & group.Count().ToString(), "")
                                              Return (Emoji:=group.Key, Count:=group.Count(), Mine:=group.Any(Function(r) r.Mine),
                                                      Width:=ChatStyle.LineWidth(g, label, emojiFont) + U(16),
                                                      Names:=String.Join(", ", group.Select(Function(r) r.Name)))
                                          End Function).ToList()
            Dim total = chipsList.Sum(Function(c) c.Width + U(4))
            Dim rx = If(mine, block.Bubble.Right - total, block.Bubble.Left + U(8))
            rx = Math.Max(U(4), rx)
            Dim height = emojiFont.Height + U(6)
            For Each chip In chipsList
                block.Reactions.Add((chip.Emoji, chip.Count, chip.Mine, New Rectangle(rx, block.Bubble.Bottom - U(6), chip.Width, height), chip.Names))
                rx += chip.Width + U(4)
            Next
            y = block.Bubble.Bottom - U(6) + height
        End If
        block.Height = y + U(1)
    End Sub

    Private Shared Function QuoteText(item As ChatItem) As String
        Dim text = ChatBoard.FirstLine(item.Text)
        If text <> "" Then Return text
        Dim files = item.Attachments.ToList()
        If files.Count > 0 Then Return "📎 " & files(0).Name
        Return item.Title
    End Function

    ''' <summary>Painutuse kaardi andmed loendist (uus NAS) või avatud sõnumist (vanem NAS).</summary>
    Friend Shared Function BendOf(item As ChatItem) As (Known As Boolean, Summary As String, Verdict As String, Reason As String, Tools As String)
        Dim share = Source(item)
        If share IsNot Nothing AndAlso share.Bend.HasValue Then
            Dim bend = share.Bend.Value
            Return (True, bend.Summary, bend.Verdict, bend.Reason, bend.Tools)
        End If
        Return (share Is Nothing OrElse share.Job IsNot Nothing OrElse NasShare.ChatVersion >= 2, "", "", "", "")
    End Function

    Friend Shared Function VerdictColor(verdict As String) As Color
        If verdict.Contains("EI SAA", StringComparison.OrdinalIgnoreCase) OrElse verdict.StartsWith("✖", StringComparison.Ordinal) Then Return AppTheme.ErrorText
        If verdict.Contains("Küsi", StringComparison.OrdinalIgnoreCase) OrElse verdict.StartsWith("⚠", StringComparison.Ordinal) Then Return AppTheme.WarningText
        Return AppTheme.SuccessText
    End Function

    ' ---- joonistamine ----

    Private Function Shift(box As Rectangle, block As Block) As Rectangle
        Return New Rectangle(box.Left, box.Top + block.Top - offset, box.Width, box.Height)
    End Function

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        EnsureFonts()
        Dim g = e.Graphics
        g.Clear(ChatStyle.PaneBack)
        If blocks.Count = 0 Then
            If EmptyText <> "" Then
                Dim width = Math.Min(ViewWidth - U(40), U(420))
                TextRenderer.DrawText(g, EmptyText, textFont, New Rectangle((ViewWidth - width) \ 2, ClientSize.Height \ 2 - textFont.Height * 2, width, textFont.Height * 4),
                                      AppTheme.MutedText, ChatStyle.WrapFlags Or TextFormatFlags.HorizontalCenter)
            End If
            Return
        End If
        For Each block In blocks
            If block.Top + block.Height < offset Then Continue For
            If block.Top - offset > ClientSize.Height Then Exit For
            Select Case block.Row.Kind
                Case ChatRowKind.Day : PaintDay(g, block)
                Case ChatRowKind.NewMessages : PaintNewMarker(g, block)
                Case ChatRowKind.Subject : PaintSubject(g, block)
                Case Else : PaintMessage(g, block)
            End Select
        Next
        If hoverBlock IsNot Nothing AndAlso hoverBlock.Row.Kind = ChatRowKind.Message Then PaintTools(g, hoverBlock)
        If Not AtBottom AndAlso MaxOffset - offset > ClientSize.Height \ 3 Then PaintJump(g)
    End Sub

    Private Sub PaintDay(g As Graphics, block As Block)
        Dim caption = ChatStyle.T(block.Row.Text)
        Dim w = ChatStyle.LineWidth(g, caption, smallBold) + U(20)
        Dim box = Shift(New Rectangle((ViewWidth - w) \ 2, U(6), w, smallFont.Height + U(4)), block)
        ChatStyle.FillRound(g, box, box.Height \ 2, ChatStyle.Blend(ChatStyle.PaneBack, ChatStyle.Ink, 0.08))
        TextRenderer.DrawText(g, caption, smallBold, box, AppTheme.MutedText, ChatStyle.CenterFlags)
    End Sub

    Private Sub PaintNewMarker(g As Graphics, block As Block)
        Dim caption = ChatStyle.T("Uued sõnumid")
        Dim w = ChatStyle.LineWidth(g, caption, smallBold) + U(16)
        Dim middle = block.Top - offset + block.Height \ 2
        Using pen As New Pen(ChatStyle.UnreadColor)
            g.DrawLine(pen, U(16), middle, (ViewWidth - w) \ 2 - U(4), middle)
            g.DrawLine(pen, (ViewWidth + w) \ 2 + U(4), middle, ViewWidth - U(16), middle)
        End Using
        TextRenderer.DrawText(g, caption, smallBold, New Rectangle((ViewWidth - w) \ 2, middle - smallFont.Height \ 2, w, smallFont.Height), ChatStyle.UnreadColor, ChatStyle.CenterFlags)
    End Sub

    Private Sub PaintSubject(g As Graphics, block As Block)
        Dim pill = Shift(block.Bubble, block)
        ChatStyle.FillRound(g, pill, U(10), ChatStyle.HeaderBack)
        ChatStyle.StrokeRound(g, pill, U(10), ChatStyle.LineColor)
        ChatStyle.DrawLine(g, block.Row.Text, boldFont, Shift(block.TextBox, block), ChatStyle.Ink)
        If block.Footer.IsEmpty Then Return
        Dim state = Shift(block.Footer, block)
        ChatStyle.FillRound(g, state, state.Height \ 2, ChatStyle.Blend(ChatStyle.HeaderBack, ChatStyle.StateColor(block.Row.Item.State), 0.18))
        Dim dot = U(9)
        Dim previous = g.SmoothingMode
        g.SmoothingMode = SmoothingMode.AntiAlias
        Using brush As New SolidBrush(ChatStyle.StateColor(block.Row.Item.State))
            g.FillEllipse(brush, state.Left + U(8), state.Top + (state.Height - dot) \ 2, dot, dot)
        End Using
        g.SmoothingMode = previous
        ChatStyle.DrawLine(g, ChatStyle.StateName(block.Row.Item.State), smallFont, New Rectangle(state.Left + U(21), state.Top, state.Width - U(23), state.Height), ChatStyle.Ink)
    End Sub

    Private Sub PaintMessage(g As Graphics, block As Block)
        Dim item = block.Item
        Dim share = Source(item)
        Dim bubble = Shift(block.Bubble, block)
        Dim back = If(item.Mine, ChatStyle.OwnBubble, ChatStyle.OtherBubble)
        Dim inset = If(item.Mine, ChatStyle.OwnInset, ChatStyle.InsetBack)
        ChatStyle.FillRound(g, bubble, U(12), back)
        If Not item.Mine Then ChatStyle.StrokeRound(g, bubble, U(12), ChatStyle.BubbleEdge)
        If item.Id = highlightId Then
            ChatStyle.StrokeRound(g, Rectangle.Inflate(bubble, U(2), U(2)), U(13), ChatStyle.UnreadColor, U(2))
        ElseIf item.Id = selectedIdValue AndAlso Focused Then
            ChatStyle.StrokeRound(g, Rectangle.Inflate(bubble, 1, 1), U(12), ChatStyle.Accent, 1.5F)
        End If
        If Not item.Mine AndAlso block.Row.FirstOfRun Then
            Dim avatar = Shift(block.Avatar, block)
            ChatStyle.DrawAvatar(g, avatar, item.FromName, ChatBoard.DirectKey(item.FromEmail), smallBold)
        End If
        If Not block.NameBox.IsEmpty Then
            Dim nameInk = ChatStyle.HexColor(ChatBoard.AvatarColor(ChatBoard.DirectKey(item.FromEmail)))
            If AppTheme.Dark Then nameInk = ChatStyle.Blend(nameInk, Color.White, 0.35)
            ChatStyle.DrawLine(g, SenderText(item), smallBold, Shift(block.NameBox, block), If(item.Mine, AppTheme.MutedText, nameInk))
        End If
        If block.Quote IsNot Nothing Then
            Dim quote = Shift(block.QuoteBox, block)
            ChatStyle.FillRound(g, quote, U(6), inset)
            Using brush As New SolidBrush(ChatStyle.Accent)
                g.FillRectangle(brush, quote.Left, quote.Top + U(4), U(3), quote.Height - U(8))
            End Using
            ChatStyle.DrawLine(g, block.Quote.FromName, smallBold, New Rectangle(quote.Left + U(10), quote.Top + U(5), quote.Width - U(16), smallFont.Height), ChatStyle.Accent)
            ChatStyle.DrawLine(g, QuoteText(block.Quote), smallFont, New Rectangle(quote.Left + U(10), quote.Top + U(7) + smallFont.Height, quote.Width - U(16), smallFont.Height), AppTheme.MutedText)
        End If
        If Not block.SuggestionBox.IsEmpty Then
            ChatStyle.DrawLine(g, "★ " & ChatStyle.T("parandusettepanek"), smallBold, Shift(block.SuggestionBox, block), Color.FromArgb(214, 146, 0))
        End If
        For Each picture In block.Pictures
            PaintPicture(g, item, picture.File, Shift(picture.Box, block), If(picture.Marked, ChatStyle.T("Märgitud koht"), ""))
        Next
        If Not block.BendBox.IsEmpty Then PaintBend(g, block, share, inset)
        For Each chip In block.Chips
            PaintChip(g, chip.File, Shift(chip.Box, block), inset)
        Next
        If Not block.TextBox.IsEmpty Then TextRenderer.DrawText(g, block.Body, textFont, Shift(block.TextBox, block), ChatStyle.Ink, ChatStyle.WrapFlags)
        For Each link In block.Links
            Dim box = Shift(link.Box, block)
            ChatStyle.DrawLine(g, "↗ " & link.Url, smallFont, box, ChatStyle.LinkColor)
        Next
        If block.Note <> "" Then TextRenderer.DrawText(g, block.Note, smallFont, Shift(block.NoteBox, block), AppTheme.SuccessText, ChatStyle.WrapFlags)
        PaintFooter(g, block, back)
        For Each reaction In block.Reactions
            Dim box = Shift(reaction.Box, block)
            Dim fill = If(reaction.Mine, ChatStyle.Blend(ChatStyle.OtherBubble, ChatStyle.Accent, 0.28), ChatStyle.OtherBubble)
            ChatStyle.FillRound(g, box, box.Height \ 2, fill)
            ChatStyle.StrokeRound(g, box, box.Height \ 2, If(reaction.Mine, ChatStyle.Accent, ChatStyle.BubbleEdge))
            TextRenderer.DrawText(g, reaction.Emoji & If(reaction.Count > 1, " " & reaction.Count.ToString(), ""), emojiFont, box, ChatStyle.Ink, ChatStyle.CenterFlags)
        Next
    End Sub

    Private Sub PaintFooter(g As Graphics, block As Block, back As Color)
        Dim item = block.Item
        Dim box = Shift(block.Footer, block)
        Dim x = box.Right
        If item.Mine AndAlso CanReact Then
            Dim icon = U(16)
            x -= icon
            Dim seen = item.Seen.Count > 0
            ChatStyle.DrawGlyph(g, If(seen, ChatGlyph.DoubleTick, ChatGlyph.Tick), New Rectangle(x, box.Top + (box.Height - icon) \ 2, icon, icon),
                                If(seen, ChatStyle.UnreadColor, AppTheme.MutedText))
            x -= U(4)
        End If
        Dim time = item.Sent.ToString("HH:mm", Globalization.CultureInfo.InvariantCulture)
        Dim width = ChatStyle.LineWidth(g, time, smallFont)
        ChatStyle.DrawLine(g, time, smallFont, New Rectangle(x - width, box.Top, width + 1, box.Height), AppTheme.MutedText)
        x -= width + U(4)
        If item.Starred Then
            Dim icon = U(14)
            ChatStyle.DrawGlyph(g, ChatGlyph.StarFilled, New Rectangle(x - icon, box.Top + (box.Height - icon) \ 2, icon, icon), Color.FromArgb(240, 175, 20))
        End If
    End Sub

    Private Sub PaintPicture(g As Graphics, item As ChatItem, file As ChatFile, box As Rectangle, caption As String)
        ChatStyle.FillRound(g, box, U(8), Color.White)
        Dim key = item.Id & "/" & file.Index.ToString()
        Dim image As Bitmap = Nothing
        If thumbnails.TryGetValue(key, image) Then
            Dim scale = Math.Min(1.0, Math.Min((box.Width - U(6)) / CDbl(image.Width), (box.Height - U(6)) / CDbl(image.Height)))
            Dim size As New Size(CInt(image.Width * scale), CInt(image.Height * scale))
            g.InterpolationMode = InterpolationMode.HighQualityBicubic
            g.DrawImage(image, New Rectangle(box.Left + (box.Width - size.Width) \ 2, box.Top + (box.Height - size.Height) \ 2, size.Width, size.Height))
        ElseIf failedThumbs.Contains(key) Then
            TextRenderer.DrawText(g, ChatStyle.T("Pilti ei saanud laadida."), smallFont, box, Color.FromArgb(90, 100, 115), ChatStyle.CenterFlags)
        Else
            TextRenderer.DrawText(g, ChatStyle.T("Laadin…"), smallFont, box, Color.FromArgb(90, 100, 115), ChatStyle.CenterFlags)
            RequestThumbnail(item, file)
        End If
        ChatStyle.StrokeRound(g, box, U(8), ChatStyle.BubbleEdge)
        If caption <> "" Then
            Dim w = ChatStyle.LineWidth(g, caption, smallBold) + U(14)
            Dim label As New Rectangle(box.Left + U(6), box.Top + U(6), Math.Min(w, box.Width - U(12)), smallFont.Height + U(4))
            ChatStyle.FillRound(g, label, label.Height \ 2, Color.FromArgb(214, 70, 60))
            TextRenderer.DrawText(g, caption, smallBold, label, Color.White, ChatStyle.CenterFlags)
        End If
    End Sub

    Private Sub PaintChip(g As Graphics, file As ChatFile, box As Rectangle, inset As Color)
        ChatStyle.FillRound(g, box, U(8), inset)
        ChatStyle.StrokeRound(g, box, U(8), ChatStyle.BubbleEdge)
        Dim square As New Rectangle(box.Left + U(6), box.Top + U(5), box.Height - U(10), box.Height - U(10))
        ChatStyle.FillRound(g, square, U(6), ChatStyle.HexColor(file.KindColor))
        TextRenderer.DrawText(g, file.KindLabel, smallBold, square, Color.White, ChatStyle.CenterFlags)
        Dim x = square.Right + U(8)
        ChatStyle.DrawLine(g, file.Name, textFont, New Rectangle(x, box.Top + U(5), box.Right - x - U(8), textFont.Height), ChatStyle.Ink)
        ChatStyle.DrawLine(g, file.SizeText, smallFont, New Rectangle(x, box.Top + U(5) + textFont.Height, box.Right - x - U(8), smallFont.Height), AppTheme.MutedText)
    End Sub

    Private Sub PaintBend(g As Graphics, block As Block, share As NasShare.ShareMessage, inset As Color)
        Dim box = Shift(block.BendBox, block)
        ChatStyle.FillRound(g, box, U(9), inset)
        ChatStyle.StrokeRound(g, box, U(9), ChatStyle.BubbleEdge)
        For Each line In block.BendLines
            Dim face = If(line.Bold, If(line.Ink = AppTheme.MutedText, smallBold, boldFont), smallFont)
            TextRenderer.DrawText(g, line.Text, face, Shift(line.Box, block), line.Ink, ChatStyle.WrapFlags)
        Next
        If block.BendPictureFile IsNot Nothing Then PaintPicture(g, block.Item, block.BendPictureFile, Shift(block.BendPicture, block), "")
        PaintButton(g, Shift(block.OpenButton, block), ChatStyle.T("Ava programmis"), True, hoverHit IsNot Nothing AndAlso hoverHit.Block Is block AndAlso hoverHit.Kind = HitKind.BendOpen)
        PaintButton(g, Shift(block.DataButton, block), ChatStyle.T("Andmed"), False, hoverHit IsNot Nothing AndAlso hoverHit.Block Is block AndAlso hoverHit.Kind = HitKind.BendData)
        If NasShare.ChatVersion < 2 AndAlso Not BendOf(block.Item).Known AndAlso requestedBends.Add(block.Item.Id) Then
            Dim item = block.Item
            BeginInvoke(Sub() RaiseEvent NeedBend(item))
        End If
    End Sub

    Private Sub PaintButton(g As Graphics, box As Rectangle, caption As String, primary As Boolean, hovered As Boolean)
        Dim fill = If(primary, ChatStyle.Accent, ChatStyle.HeaderBack)
        If hovered Then fill = ChatStyle.Blend(fill, Color.White, 0.18)
        ChatStyle.FillRound(g, box, U(7), fill)
        If Not primary Then ChatStyle.StrokeRound(g, box, U(7), ChatStyle.LineColor)
        TextRenderer.DrawText(g, caption, textFont, box, If(primary, Color.White, ChatStyle.Ink), ChatStyle.CenterFlags)
    End Sub

    Private Function ToolRects(block As Block) As List(Of (Kind As HitKind, Box As Rectangle, Tip As String))
        Dim result As New List(Of (Kind As HitKind, Box As Rectangle, Tip As String))
        Dim tools As New List(Of (Kind As HitKind, Tip As String))
        If CanReact Then tools.Add((HitKind.ToolReact, ChatStyle.T("Reageeri")))
        If CanReply Then tools.Add((HitKind.ToolReply, ChatStyle.T("Vasta")))
        ' 1.20.0 (kasutaja 23.12.2026: sõnumi teksti ei saanud kopeerida): kopeerimine on kohe sõnumi kõrval, mitte ainult menüüs.
        If MessageText(block.Item) <> "" Then tools.Add((HitKind.ToolCopy, ChatStyle.T("Kopeeri tekst")))
        tools.Add((HitKind.ToolMore, ChatStyle.T("Rohkem")))
        Dim size = U(26)
        Dim total = size * tools.Count + U(4)
        Dim bubble = Shift(block.Bubble, block)
        Dim x = If(block.Item.Mine, bubble.Left - total - U(4), bubble.Right + U(4))
        Dim y = bubble.Top + U(2)
        If x < U(2) OrElse x + total > ViewWidth - U(2) Then
            x = If(block.Item.Mine, bubble.Left + U(4), bubble.Right - total - U(4))
            y = bubble.Top - size \ 2
        End If
        For Each tool In tools
            result.Add((tool.Kind, New Rectangle(x + U(2), y, size, size), tool.Tip))
            x += size
        Next
        Return result
    End Function

    Private Sub PaintTools(g As Graphics, block As Block)
        Dim tools = ToolRects(block)
        If tools.Count = 0 Then Return
        Dim frame = Rectangle.FromLTRB(tools(0).Box.Left - U(2), tools(0).Box.Top - U(1), tools(tools.Count - 1).Box.Right + U(2), tools(0).Box.Bottom + U(1))
        ChatStyle.FillRound(g, frame, frame.Height \ 2, ChatStyle.HeaderBack)
        ChatStyle.StrokeRound(g, frame, frame.Height \ 2, ChatStyle.LineColor)
        For Each tool In tools
            If hoverHit IsNot Nothing AndAlso hoverHit.Kind = tool.Kind AndAlso hoverHit.Block Is block Then
                ChatStyle.FillRound(g, tool.Box, tool.Box.Height \ 2, ChatStyle.ListSelected)
            End If
            Dim glyph = If(tool.Kind = HitKind.ToolReact, ChatGlyph.Smile, If(tool.Kind = HitKind.ToolReply, ChatGlyph.Reply,
                           If(tool.Kind = HitKind.ToolCopy, ChatGlyph.Copy, ChatGlyph.More)))
            ChatStyle.DrawGlyph(g, glyph, Rectangle.Inflate(tool.Box, -U(5), -U(5)), ChatStyle.Ink)
        Next
    End Sub

    Private Function JumpRect() As Rectangle
        Dim size = U(38)
        Return New Rectangle(ViewWidth - size - U(18), ClientSize.Height - size - U(14), size, size)
    End Function

    Private Sub PaintJump(g As Graphics)
        Dim box = JumpRect()
        Dim previous = g.SmoothingMode
        g.SmoothingMode = SmoothingMode.AntiAlias
        Using brush As New SolidBrush(ChatStyle.HeaderBack), pen As New Pen(ChatStyle.LineColor)
            g.FillEllipse(brush, box)
            g.DrawEllipse(pen, box)
        End Using
        Using pen As New Pen(ChatStyle.Ink, U(2)) With {.StartCap = LineCap.Round, .EndCap = LineCap.Round}
            Dim cx = box.Left + box.Width \ 2
            Dim cy = box.Top + box.Height \ 2
            g.DrawLines(pen, {New Point(cx - U(7), cy - U(3)), New Point(cx, cy + U(5)), New Point(cx + U(7), cy - U(3))})
        End Using
        g.SmoothingMode = previous
        If unseenBelow > 0 Then ChatStyle.DrawBadge(g, unseenBelow, smallBold, box.Right + U(4), box.Top + U(2), ChatStyle.UnreadColor)
    End Sub

    ' ---- pildid ----

    Private Async Sub RequestThumbnail(item As ChatItem, file As ChatFile)
        Dim key = item.Id & "/" & file.Index.ToString()
        If FetchFile Is Nothing OrElse thumbnails.ContainsKey(key) OrElse failedThumbs.Contains(key) OrElse Not pendingThumbs.Add(key) Then Return
        Try
            Await thumbGate.WaitAsync()
            Try
                If IsDisposed Then Return
                Dim path = Await FetchFile(item, file)
                Dim side = U(560)
                Dim image = Await Task.Run(Function() Thumbnail(path, side))
                If IsDisposed Then
                    image.Dispose()
                    Return
                End If
                If thumbnails.Count > 80 Then
                    For Each old In thumbnails.Keys.Take(20).ToList()
                        thumbnails(old).Dispose()
                        thumbnails.Remove(old)
                    Next
                End If
                thumbnails(key) = image
            Finally
                thumbGate.Release()
            End Try
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is HttpRequestException OrElse
            TypeOf ex Is TaskCanceledException OrElse TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is UnauthorizedAccessException
            failedThumbs.Add(key)
        Finally
            pendingThumbs.Remove(key)
            If Not IsDisposed Then Invalidate()
        End Try
    End Sub

    ''' <summary>Vähendatud koopia (fail ei jää lukku).</summary>
    Private Shared Function Thumbnail(path As String, side As Integer) As Bitmap
        Using stream As New MemoryStream(File.ReadAllBytes(path))
            Using source = Image.FromStream(stream)
                Dim scale = Math.Min(1.0, side / CDbl(Math.Max(source.Width, source.Height)))
                Dim result As New Bitmap(Math.Max(1, CInt(source.Width * scale)), Math.Max(1, CInt(source.Height * scale)))
                Using g = Graphics.FromImage(result)
                    g.Clear(Color.White)
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic
                    g.DrawImage(source, New Rectangle(Point.Empty, result.Size))
                End Using
                Return result
            End Using
        End Using
    End Function

    ''' <summary>Kas pildid on veel laadimisel (enesetesti jaoks).</summary>
    Friend ReadOnly Property LoadingPictures As Boolean
        Get
            Return pendingThumbs.Count > 0
        End Get
    End Property

    Friend ReadOnly Property LoadedPictures As Integer
        Get
            Return thumbnails.Count
        End Get
    End Property

    ' ---- hiir ja klaviatuur ----

    Private Function HitAt(point As Point) As Hit
        If Not AtBottom AndAlso MaxOffset - offset > ClientSize.Height \ 3 AndAlso JumpRect().Contains(point) Then
            Return New Hit With {.Kind = HitKind.Jump, .Box = JumpRect(), .Tip = ChatStyle.T("Uusimate juurde")}
        End If
        If hoverBlock IsNot Nothing AndAlso hoverBlock.Row.Kind = ChatRowKind.Message Then
            For Each tool In ToolRects(hoverBlock)
                If tool.Box.Contains(point) Then Return New Hit With {.Kind = tool.Kind, .Box = tool.Box, .Block = hoverBlock, .Tip = tool.Tip}
            Next
        End If
        Dim y = point.Y + offset
        Dim block = blocks.FirstOrDefault(Function(entry) y >= entry.Top AndAlso y < entry.Top + entry.Height)
        If block Is Nothing Then Return Nothing
        Dim local As New Point(point.X, y - block.Top)
        If block.Row.Kind = ChatRowKind.Subject Then
            If block.Footer.Contains(local) Then Return New Hit With {.Kind = HitKind.Subject, .Block = block, .Box = block.Footer, .Tip = ChatStyle.T("Muuda olekut")}
            Return Nothing
        End If
        If block.Row.Kind <> ChatRowKind.Message Then Return Nothing
        For Each reaction In block.Reactions
            If reaction.Box.Contains(local) Then Return New Hit With {.Kind = HitKind.Reaction, .Block = block, .Text = reaction.Emoji, .Box = reaction.Box, .Tip = reaction.Names}
        Next
        For Each picture In block.Pictures
            If picture.Box.Contains(local) Then Return New Hit With {.Kind = HitKind.File, .Block = block, .File = picture.File, .Box = picture.Box}
        Next
        If block.BendPictureFile IsNot Nothing AndAlso block.BendPicture.Contains(local) Then
            Return New Hit With {.Kind = HitKind.File, .Block = block, .File = block.BendPictureFile, .Box = block.BendPicture}
        End If
        If Not block.BendBox.IsEmpty Then
            If block.OpenButton.Contains(local) Then Return New Hit With {.Kind = HitKind.BendOpen, .Block = block, .Box = block.OpenButton}
            If block.DataButton.Contains(local) Then Return New Hit With {.Kind = HitKind.BendData, .Block = block, .Box = block.DataButton}
        End If
        For Each chip In block.Chips
            If chip.Box.Contains(local) Then Return New Hit With {.Kind = HitKind.File, .Block = block, .File = chip.File, .Box = chip.Box,
                .Tip = chip.File.Name & " · " & chip.File.SizeText}
        Next
        For Each link In block.Links
            If link.Box.Contains(local) Then Return New Hit With {.Kind = HitKind.Link, .Block = block, .Text = link.Url, .Box = link.Box, .Tip = link.Url}
        Next
        If block.Quote IsNot Nothing AndAlso block.QuoteBox.Contains(local) Then Return New Hit With {.Kind = HitKind.Quote, .Block = block, .Box = block.QuoteBox}
        If block.Footer.Contains(local) AndAlso block.Item.Mine AndAlso block.Item.Seen.Count > 0 Then
            Return New Hit With {.Kind = HitKind.Footer, .Block = block, .Box = block.Footer, .Tip = ChatStyle.T("Nägid:") & " " & String.Join(", ", block.Item.Seen)}
        End If
        If block.Bubble.Contains(local) Then Return New Hit With {.Kind = HitKind.Bubble, .Block = block, .Box = block.Bubble}
        Return Nothing
    End Function

    ''' <summary>Hiire all olev sõnum (mulli või selle vasaku/parema serva real).</summary>
    Private Function BlockAt(point As Point) As Block
        Dim y = point.Y + offset
        Return blocks.FirstOrDefault(Function(entry) entry.Row.Kind = ChatRowKind.Message AndAlso y >= entry.Top AndAlso y < entry.Top + entry.Height)
    End Function

    Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
        MyBase.OnMouseMove(e)
        Dim block = BlockAt(e.Location)
        ' Tööriistariba võib ulatuda mulli kohale: hoia see seni, kuni hiir on ribal.
        If hoverBlock IsNot Nothing AndAlso ToolRects(hoverBlock).Any(Function(tool) tool.Box.Contains(e.Location)) Then block = hoverBlock
        Dim hit = HitAt(e.Location)
        Dim changed = block IsNot hoverBlock OrElse If(hit Is Nothing, "", hit.Kind.ToString() & hit.Box.ToString()) <>
            If(hoverHit Is Nothing, "", hoverHit.Kind.ToString() & hoverHit.Box.ToString())
        hoverBlock = block
        hoverHit = hit
        Cursor = If(hit IsNot Nothing AndAlso hit.Kind <> HitKind.Bubble AndAlso hit.Kind <> HitKind.Footer, Cursors.Hand, Cursors.Default)
        Dim tip = If(hit Is Nothing, "", hit.Tip)
        If tip <> lastTip Then
            lastTip = tip
            tips.SetToolTip(Me, tip)
        End If
        If changed Then Invalidate()
    End Sub

    Protected Overrides Sub OnMouseLeave(e As EventArgs)
        MyBase.OnMouseLeave(e)
        hoverBlock = Nothing
        hoverHit = Nothing
        Invalidate()
    End Sub

    Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
        MyBase.OnMouseDown(e)
        Focus()
        Dim hit = HitAt(e.Location)
        Dim block = If(hit?.Block, BlockAt(e.Location))
        If block IsNot Nothing AndAlso block.Row.Kind = ChatRowKind.Message Then
            selectedIdValue = block.Item.Id
            AccessibleDescription = block.Item.FromName & ": " & block.Body
        End If
        Invalidate()
        If e.Button = MouseButtons.Right Then
            If block IsNot Nothing AndAlso block.Row.Kind = ChatRowKind.Message Then
                RaiseEvent MenuRequested(block.Item, If(hit IsNot Nothing AndAlso hit.Kind = HitKind.File, hit.File, Nothing), e.Location)
            End If
            Return
        End If
        If e.Button <> MouseButtons.Left OrElse hit Is Nothing Then Return
        Select Case hit.Kind
            Case HitKind.Jump
                unseenBelow = 0
                ScrollTo(MaxOffset)
            Case HitKind.File : RaiseEvent FileOpened(hit.Block.Item, hit.File)
            Case HitKind.BendOpen : RaiseEvent BendOpenClicked(hit.Block.Item)
            Case HitKind.BendData : RaiseEvent BendDataClicked(hit.Block.Item)
            Case HitKind.Link : RaiseEvent LinkClicked(hit.Text)
            Case HitKind.Quote : ScrollToMessage(hit.Block.Quote.Id)
            Case HitKind.Reaction
                If CanReact Then
                    Dim already = hit.Block.Item.Reactions.Any(Function(r) r.Mine AndAlso r.Emoji = hit.Text)
                    RaiseEvent ReactionToggled(hit.Block.Item, If(already, "", hit.Text))
                End If
            Case HitKind.Subject : RaiseEvent StateClicked(hit.Block.Row.Item, New Point(hit.Box.Left, hit.Box.Bottom + hit.Block.Top - offset))
            Case HitKind.ToolReact : RaiseEvent ReactClicked(hit.Block.Item, New Point(hit.Box.Left, hit.Box.Bottom))
            Case HitKind.ToolReply : RaiseEvent ReplyClicked(hit.Block.Item)
            Case HitKind.ToolCopy
                If CopyMessage(hit.Block.Item) Then RaiseEvent TextCopied(hit.Block.Item)
            Case HitKind.ToolMore : RaiseEvent MenuRequested(hit.Block.Item, Nothing, New Point(hit.Box.Left, hit.Box.Bottom))
        End Select
    End Sub

    Protected Overrides Sub OnMouseDoubleClick(e As MouseEventArgs)
        MyBase.OnMouseDoubleClick(e)
        If e.Button <> MouseButtons.Left Then Return
        Dim hit = HitAt(e.Location)
        If hit Is Nothing OrElse hit.Kind <> HitKind.Bubble OrElse hit.Block Is Nothing OrElse hit.Block.Row.Kind <> ChatRowKind.Message Then Return
        If MessageText(hit.Block.Item) <> "" Then RaiseEvent TextViewRequested(hit.Block.Item)
    End Sub

    Protected Overrides Sub OnMouseWheel(e As MouseEventArgs)
        MyBase.OnMouseWheel(e)
        EnsureFonts()
        ScrollTo(offset - CInt(e.Delta / 120.0 * textFont.Height * 4))
        hoverBlock = BlockAt(e.Location)
        hoverHit = HitAt(e.Location)
        Invalidate()
    End Sub

    Protected Overrides Function IsInputKey(keyData As Keys) As Boolean
        Select Case keyData
            Case Keys.Up, Keys.Down, Keys.Home, Keys.End, Keys.PageUp, Keys.PageDown, Keys.Enter
                Return True
        End Select
        Return MyBase.IsInputKey(keyData)
    End Function

    Protected Overrides Sub OnKeyDown(e As KeyEventArgs)
        MyBase.OnKeyDown(e)
        Dim messages = blocks.Where(Function(block) block.Row.Kind = ChatRowKind.Message).ToList()
        If messages.Count = 0 Then Return
        Dim current = messages.FindIndex(Function(block) block.Item.Id = selectedIdValue)
        If e.Control AndAlso e.KeyCode = Keys.C Then
            If current >= 0 AndAlso CopyMessage(messages(current).Item) Then RaiseEvent TextCopied(messages(current).Item)
            e.Handled = True
            Return
        End If
        Dim target = -1
        Select Case e.KeyCode
            Case Keys.Up : target = If(current < 0, messages.Count - 1, Math.Max(0, current - 1))
            Case Keys.Down : target = If(current < 0, messages.Count - 1, Math.Min(messages.Count - 1, current + 1))
            Case Keys.PageUp : ScrollTo(offset - ClientSize.Height * 4 \ 5)
            Case Keys.PageDown : ScrollTo(offset + ClientSize.Height * 4 \ 5)
            Case Keys.Home : ScrollTo(0)
            Case Keys.End : ScrollTo(MaxOffset)
            Case Keys.Enter
                If current >= 0 Then
                    Dim first = messages(current).Item.Files.FirstOrDefault()
                    If first IsNot Nothing Then RaiseEvent FileOpened(messages(current).Item, first)
                End If
            Case Keys.Apps
                If current >= 0 Then
                    Dim block = messages(current)
                    RaiseEvent MenuRequested(block.Item, Nothing, New Point(block.Bubble.Left, Math.Max(0, block.Top - offset + block.Bubble.Top)))
                End If
            Case Else
                Return
        End Select
        e.Handled = True
        If target >= 0 Then
            Dim block = messages(target)
            selectedIdValue = block.Item.Id
            AccessibleDescription = block.Item.FromName & ": " & block.Body
            If block.Top < offset Then ScrollTo(block.Top)
            If block.Top + block.Height > offset + ClientSize.Height Then ScrollTo(block.Top + block.Height - ClientSize.Height)
            Invalidate()
        End If
    End Sub

    ''' <summary>Enesekontroll: viimase tekstiga sõnumi kõrval on teksti kopeerimise nupp; nupuriba jääb näha (pildi jaoks).
    ''' Tagastab selle sõnumi või Nothing, kui nuppu ei ole.</summary>
    Friend Function CheckCopyTool() As ChatItem
        Dim block = blocks.LastOrDefault(Function(entry) entry.Row.Kind = ChatRowKind.Message AndAlso MessageText(entry.Item) <> "")
        If block Is Nothing Then Return Nothing
        If Not ToolRects(block).Any(Function(tool) tool.Kind = HitKind.ToolCopy AndAlso tool.Box.Width > 0) Then Return Nothing
        hoverBlock = block
        hoverHit = Nothing
        Invalidate()
        Return block.Item
    End Function

    ''' <summary>Sõnumi tekst nii, nagu see mullis on (tekstita sõnumil pealkiri).</summary>
    Friend Shared Function MessageText(item As ChatItem) As String
        If item Is Nothing Then Return ""
        Dim text = If(item.Text, "")
        Return If(text.Trim() <> "", text.Trim(), If(item.Title, "").Trim())
    End Function

    ''' <summary>Sõnumi tekst lõikelauale. False: teksti ei ole või lõikelaud on teise programmi käes kinni.</summary>
    Friend Shared Function CopyMessage(item As ChatItem) As Boolean
        Dim text = MessageText(item)
        If text = "" Then Return False
        Try
            Clipboard.SetText(text.Replace(vbCrLf, vbLf).Replace(vbLf, vbCrLf))
            Return True
        Catch ex As Runtime.InteropServices.ExternalException
            Return False
        End Try
    End Function

    Protected Overrides Sub OnGotFocus(e As EventArgs)
        MyBase.OnGotFocus(e)
        Invalidate()
    End Sub

    Protected Overrides Sub OnLostFocus(e As EventArgs)
        MyBase.OnLostFocus(e)
        Invalidate()
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then
            highlightTimer.Dispose()
            tips.Dispose()
            For Each image In thumbnails.Values
                image.Dispose()
            Next
            thumbnails.Clear()
            textFont?.Dispose() : boldFont?.Dispose() : smallFont?.Dispose() : smallBold?.Dispose() : emojiFont?.Dispose()
        End If
        MyBase.Dispose(disposing)
    End Sub
End Class
