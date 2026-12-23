Imports System.Collections.Generic
Imports System.Drawing
Imports System.Drawing.Imaging
Imports System.IO
Imports System.Linq
Imports System.Threading.Tasks
Imports System.Windows.Forms
Imports DxfSorter.Chat

''' <summary>Pooleli jäänud vastus vestluse kaupa (jääb alles ka akna sulgemisel, programmi töö ajal).</summary>
Friend NotInheritable Class ChatDraft
    Public Property Text As String = ""
    Public Property Subject As String = ""
    Public Property NewTopic As Boolean
    Public Property ReplyId As String = ""
    Public ReadOnly Property Files As New List(Of String)
    ''' <summary>Viimane sõnum hetkel, kui kirjutama hakati (vastus läheb selle teemasse).</summary>
    Public Property AnchorId As String = ""
    ''' <summary>Mustandi teema: rühma koosseisu muutudes kolib mustand koos teemaga.</summary>
    Public Property ThreadId As String = ""
    ''' <summary>"Lisa osalejaid…" valik, mis pole veel saadetud.</summary>
    Public ReadOnly Property Added As New List(Of String)

    Public ReadOnly Property IsEmpty As Boolean
        Get
            Return Text.Trim() = "" AndAlso Subject.Trim() = "" AndAlso Files.Count = 0 AndAlso ReplyId = "" AndAlso Added.Count = 0
        End Get
    End Property
End Class

''' <summary>
''' Kirjutamisriba: vastatav sõnum, uue teema pealkiri, manused (klõps, lohistamine, kuvatõmmise kleepimine), emotikonid,
''' Enter saadab / Shift+Enter uus rida. Kõik piirangud (10 faili, 100 MB, 8000 baiti) kontrollitakse enne saatmist.
''' </summary>
Friend NotInheritable Class ChatComposer
    Inherits TableLayoutPanel

    Friend Const FileLimit As Integer = NasShare.DrawingFileLimit
    ' 1.18.0 (kasutaja 23.12.2026: "saaks saata igast asju, teksti faile, zip kausta"): manuseks sobib iga fail peale programmide ja
    ' skriptide (ChatBoard.IsBlockedFile); lohistatud kaust pakitakse ZIP-iks. Loend on ainult failivaliku filtri jaoks.
    Friend Shared ReadOnly DrawingPatterns As String() = DrawingAttachmentForm.Extensions.Concat({".step", ".stp", ".igs", ".iges", ".bpx"}).ToArray()

    Private ReadOnly replyBar As New ChatReplyBar()
    Private ReadOnly addedBar As New ChatReplyBar("Eemalda lisatud osalejad")
    Private addedNames As String = ""
    Private Const PastedPrefix As String = "lehemeister-kuvatommis-"
    Private Shared pastedSwept As Boolean
    Private ReadOnly subjectBox As New TextBox With {.Dock = DockStyle.Fill, .Margin = New Padding(0, 0, 0, 6)}
    Private ReadOnly fileRow As New FlowLayoutPanel With {.Dock = DockStyle.Fill, .AutoSize = True, .WrapContents = True, .Margin = New Padding(0, 0, 0, 4)}
    Private ReadOnly frame As New ChatFrame With {.Dock = DockStyle.Fill, .Margin = New Padding(4, 0, 4, 0)}
    Private ReadOnly input As New ChatInput With {.Multiline = True, .AcceptsReturn = True, .WordWrap = True, .BorderStyle = BorderStyle.None, .Dock = DockStyle.Fill}
    Private ReadOnly attachButton As New ChatIconButton(ChatGlyph.Clip, "Lisa fail")
    Private ReadOnly drawingButton As New ChatIconButton(ChatGlyph.Drawing, "Küsimus joonisega (märgi koht)")
    Private ReadOnly emojiButton As New ChatIconButton(ChatGlyph.Smile, "Emotikon")
    Private ReadOnly sendButton As New ChatIconButton(ChatGlyph.Send, "Saada") With {.Filled = True}
    Private ReadOnly newTopicBox As New CheckBox With {.Text = "Uus teema", .AutoSize = True, .Margin = New Padding(4, 4, 14, 0)}
    Private ReadOnly operatorLabel As New Label With {.Text = "Sinu nimi:", .AutoSize = True, .Margin = New Padding(0, 6, 6, 0)}
    Private ReadOnly operatorBox As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .AccessibleName = "Sinu nimi (operaator)", .Margin = New Padding(0, 1, 14, 0)}
    ' 1.17.0 (kasutaja 23.12.2026: "ma võiks kirja saada ka talle eraldi saata"): otsesõnum ühele saaja konto töötajale.
    Private ReadOnly targetLabel As New Label With {.Text = "Kellele:", .AutoSize = True, .Margin = New Padding(0, 6, 6, 0), .Visible = False}
    Private ReadOnly targetBox As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .AccessibleName = "Kellele (konto töötaja)", .Margin = New Padding(0, 1, 14, 0), .Visible = False}
    Private targetNames As New List(Of String)
    Private ReadOnly statusLabel As New Label With {.AutoSize = True, .Anchor = AnchorStyles.Right, .Tag = "muted", .Margin = New Padding(0, 6, 4, 0), .UseMnemonic = False}
    Private ReadOnly closedLabel As New Label With {.Text = "Kanal on kirjutamiseks suletud.", .AutoSize = True, .Tag = "muted", .Margin = New Padding(8, 10, 8, 8), .Visible = False}
    Private ReadOnly inputRow As New TableLayoutPanel With {.Dock = DockStyle.Fill, .AutoSize = True, .ColumnCount = 5, .RowCount = 1, .Margin = Padding.Empty}
    Private ReadOnly optionRow As New TableLayoutPanel With {.Dock = DockStyle.Fill, .AutoSize = True, .ColumnCount = 2, .RowCount = 1, .Margin = New Padding(0, 2, 0, 0)}
    Private ReadOnly optionLeft As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False, .Margin = Padding.Empty}
    Private ReadOnly files As New List(Of String)
    Private ReadOnly tips As New ToolTip()
    Private closedMode As Boolean
    Private forcedTopic As Boolean
    Private topicAllowed As Boolean = True
    Private busy As Boolean
    Private quiet As Boolean
    Private replyItem As ChatItem

    Public Event SendRequested As EventHandler
    Public Event AttachRequested As EventHandler
    Public Event DrawingRequested As EventHandler
    ''' <summary>Kasutaja kirjutab (NAS-i "kirjutab…" teatele).</summary>
    Public Event Typing As EventHandler
    ''' <summary>Teksti või manuste muutus.</summary>
    Public Event ContentChanged As EventHandler
    Public Event FileClicked(path As String)
    Public Event ReplyCleared As EventHandler
    ''' <summary>Kasutaja eemaldas "Lisa osalejaid…" valiku.</summary>
    Public Event AddedCleared As EventHandler

    Public Sub New()
        Dock = DockStyle.Bottom
        AutoSize = True
        AutoSizeMode = AutoSizeMode.GrowAndShrink
        ColumnCount = 1
        RowCount = 7
        ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        For row = 0 To 6
            RowStyles.Add(New RowStyle(SizeType.AutoSize))
        Next
        Padding = New Padding(12, 8, 12, 8)
        Margin = Padding.Empty
        AccessibleName = ChatStyle.T("Sõnumi kirjutamine")

        input.Hint = ChatStyle.T("Kirjuta sõnum…")
        input.AccessibleName = ChatStyle.T("Sõnum")
        subjectBox.PlaceholderText = ChatStyle.T("Teema (nt detaili nimi, võib jätta tühjaks)")
        subjectBox.AccessibleName = ChatStyle.T("Teema")
        subjectBox.MaxLength = 200

        frame.Controls.Add(input)
        inputRow.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        inputRow.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        inputRow.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        inputRow.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        inputRow.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        inputRow.Controls.Add(attachButton, 0, 0)
        inputRow.Controls.Add(drawingButton, 1, 0)
        inputRow.Controls.Add(frame, 2, 0)
        inputRow.Controls.Add(emojiButton, 3, 0)
        inputRow.Controls.Add(sendButton, 4, 0)
        For Each button In {attachButton, drawingButton, emojiButton, sendButton}
            button.Anchor = AnchorStyles.Bottom
        Next

        optionLeft.Controls.AddRange({newTopicBox, operatorLabel, operatorBox, targetLabel, targetBox})
        optionRow.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        optionRow.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        optionRow.Controls.Add(optionLeft, 0, 0)
        optionRow.Controls.Add(statusLabel, 1, 0)

        Controls.Add(addedBar, 0, 0)
        Controls.Add(replyBar, 0, 1)
        Controls.Add(subjectBox, 0, 2)
        Controls.Add(fileRow, 0, 3)
        Controls.Add(inputRow, 0, 4)
        Controls.Add(optionRow, 0, 5)
        Controls.Add(closedLabel, 0, 6)
        addedBar.Visible = False
        replyBar.Visible = False
        subjectBox.Visible = False
        fileRow.Visible = False

        tips.SetToolTip(attachButton, ChatStyle.T("Lisa fail (või lohista vestlusesse; pildi saab ka kleepida)"))
        tips.SetToolTip(drawingButton, ChatStyle.T("Küsimus joonisega (märgi koht)"))
        tips.SetToolTip(emojiButton, ChatStyle.T("Emotikon"))
        tips.SetToolTip(sendButton, ChatStyle.T("Saada (Enter)"))

        Dim operators = NasAccount.Operators
        operatorBox.Visible = operators.Count > 0
        operatorLabel.Visible = operators.Count > 0
        If operators.Count > 0 Then
            For Each person In operators
                operatorBox.Items.Add(person)
            Next
        End If

        AddHandler operatorBox.SelectedIndexChanged, Sub()
                                                         If quiet OrElse operatorBox.SelectedIndex < 0 Then Return
                                                         NasAccount.SetOperator(CStr(operatorBox.SelectedItem))
                                                         SetStatus("")
                                                     End Sub
        AddHandler newTopicBox.CheckedChanged, Sub()
                                                   subjectBox.Visible = NewTopic
                                                   If Not quiet AndAlso NewTopic Then
                                                       ClearReply()
                                                       subjectBox.Focus()
                                                   End If
                                               End Sub
        AddHandler input.TextChanged, Sub()
                                          AutoHeight()
                                          UpdateStatus()
                                          If Not quiet AndAlso input.TextLength > 0 Then RaiseEvent Typing(Me, EventArgs.Empty)
                                          RaiseEvent ContentChanged(Me, EventArgs.Empty)
                                      End Sub
        AddHandler subjectBox.TextChanged, Sub() UpdateStatus()
        AddHandler input.KeyDown, AddressOf InputKey
        AddHandler subjectBox.KeyDown, Sub(sender, e)
                                           If e.KeyCode = Keys.Enter Then
                                               e.SuppressKeyPress = True
                                               input.Focus()
                                           End If
                                       End Sub
        AddHandler input.ImagePasted, AddressOf PasteImage
        AddHandler input.FilesPasted, Sub(paths) SetStatus(AddFiles(paths), True)
        AddHandler frame.Resize, Sub() AutoHeight()
        AddHandler sendButton.Click, Sub() RaiseEvent SendRequested(Me, EventArgs.Empty)
        AddHandler attachButton.Click, Sub() RaiseEvent AttachRequested(Me, EventArgs.Empty)
        AddHandler drawingButton.Click, Sub() RaiseEvent DrawingRequested(Me, EventArgs.Empty)
        AddHandler emojiButton.Click, Sub() ChatPopups.PickEmoji(emojiButton, ChatPopups.ComposerEmojis,
                                                                 Sub(emoji)
                                                                     input.SelectedText = emoji
                                                                     input.Focus()
                                                                 End Sub)
        AddHandler replyBar.Closed, Sub()
                                        ClearReply()
                                        input.Focus()
                                    End Sub
        AddHandler addedBar.Closed, Sub() RaiseEvent AddedCleared(Me, EventArgs.Empty)
    End Sub

    ''' <summary>Värvid ja suurused pärast AppTheme.Apply-d.</summary>
    Public Sub ApplyColors()
        BackColor = ChatStyle.HeaderBack
        ChatStyle.Recolor(Me, ChatStyle.HeaderBack)
        For Each control In New Control() {inputRow, optionRow, optionLeft, fileRow}
            control.BackColor = ChatStyle.HeaderBack
        Next
        ' Vastuse riba: sulgemisnupp saab riba enda tausta.
        replyBar.BackColor = ChatStyle.InsetBack
        frame.BackColor = ChatStyle.HeaderBack
        frame.Fill = ChatStyle.InsetBack
        input.BorderStyle = BorderStyle.None
        input.BackColor = ChatStyle.InsetBack
        input.ForeColor = ChatStyle.Ink
        Dim side = Math.Max(LogicalToDeviceUnits(34), Font.Height + LogicalToDeviceUnits(14))
        For Each button In {attachButton, drawingButton, emojiButton, sendButton}
            button.Size = New Size(side, side)
            button.MinimumSize = New Size(side, side)
        Next
        operatorBox.Width = LogicalToDeviceUnits(170)
        AutoHeight()
    End Sub

    Private Sub InputKey(sender As Object, e As KeyEventArgs)
        If e.KeyCode = Keys.Enter AndAlso Not e.Shift Then
            e.SuppressKeyPress = True
            If Not busy Then RaiseEvent SendRequested(Me, EventArgs.Empty)
        ElseIf e.Control AndAlso e.KeyCode = Keys.A Then
            e.SuppressKeyPress = True
            input.SelectAll()
        End If
    End Sub

    Private Sub PasteImage(image As Image)
        Try
            Dim folder = Path.Combine(Path.GetTempPath(), PastedPrefix & Guid.NewGuid().ToString("N"))
            Directory.CreateDirectory(folder)
            ' Sama sekundi kaks kleebet ei tohi saada sama nime (teine jääks lisamata).
            Dim stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", Globalization.CultureInfo.InvariantCulture)
            Dim fileName = "Kuvatommis-" & stamp & ".png"
            Dim number = 2
            While files.Any(Function(f) String.Equals(IO.Path.GetFileName(f), fileName, StringComparison.OrdinalIgnoreCase))
                fileName = "Kuvatommis-" & stamp & "-" & number.ToString() & ".png"
                number += 1
            End While
            Dim target = Path.Combine(folder, fileName)
            image.Save(target, ImageFormat.Png)
            SetStatus(AddFiles({target}), True)
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is Runtime.InteropServices.ExternalException
            SetStatus(ChatStyle.T("Kuvatõmmist ei saanud lisada:") & " " & ex.Message, True)
        End Try
    End Sub

    Private Sub AutoHeight()
        If input.Width <= 0 Then Return
        Dim line = TextRenderer.MeasureText("Ag", input.Font, Size.Empty, TextFormatFlags.NoPadding).Height
        Dim text = input.Text
        If text = "" OrElse text.EndsWith(vbLf, StringComparison.Ordinal) Then text &= "A"
        Dim measured = TextRenderer.MeasureText(text, input.Font, New Size(Math.Max(20, input.Width - 4), Integer.MaxValue), ChatStyle.WrapFlags).Height
        Dim lines = Math.Clamp(CInt(Math.Ceiling(measured / CDbl(Math.Max(1, line)))), 1, 7)
        Dim wanted = lines * line + LogicalToDeviceUnits(14)
        wanted = Math.Max(wanted, Math.Max(LogicalToDeviceUnits(34), Font.Height + LogicalToDeviceUnits(14)))
        If frame.MinimumSize.Height <> wanted Then
            frame.MinimumSize = New Size(0, wanted)
            frame.Height = wanted
        End If
    End Sub

    ' ---- olek ----

    Public Property MessageText As String
        Get
            Return input.Text
        End Get
        Set(value As String)
            quiet = True
            input.Text = If(value, "")
            input.SelectionStart = input.TextLength
            quiet = False
            UpdateStatus()
        End Set
    End Property

    Public ReadOnly Property Subject As String
        Get
            Return subjectBox.Text.Trim()
        End Get
    End Property

    Public ReadOnly Property NewTopic As Boolean
        Get
            Return topicAllowed AndAlso (forcedTopic OrElse newTopicBox.Checked)
        End Get
    End Property

    Public ReadOnly Property Attachments As IReadOnlyList(Of String)
        Get
            Return files
        End Get
    End Property

    Public ReadOnly Property Reply As ChatItem
        Get
            Return replyItem
        End Get
    End Property

    Public ReadOnly Property IsBusy As Boolean
        Get
            Return busy
        End Get
    End Property

    Public ReadOnly Property HasContent As Boolean
        Get
            Return input.Text.Trim() <> "" OrElse files.Count > 0
        End Get
    End Property

    Public ReadOnly Property IsClosed As Boolean
        Get
            Return closedMode
        End Get
    End Property

    ''' <param name="allowTopic">Uue teema valik (vestluses; postkasti teemas mitte).</param>
    ''' <param name="requireTopic">Uus vestlus: esimene sõnum alustab teemat.</param>
    ''' <param name="closed">Suletud kanal.</param>
    ''' <param name="allowDrawing">Küsimus joonisega nupp.</param>
    Public Sub Configure(allowTopic As Boolean, requireTopic As Boolean, closed As Boolean, allowDrawing As Boolean)
        closedMode = closed
        topicAllowed = allowTopic OrElse requireTopic
        forcedTopic = requireTopic
        newTopicBox.Visible = allowTopic AndAlso Not requireTopic
        subjectBox.Visible = Not closed AndAlso NewTopic
        drawingButton.Visible = allowDrawing
        closedLabel.Visible = closed
        replyBar.Visible = Not closed AndAlso replyItem IsNot Nothing
        addedBar.Visible = Not closed AndAlso addedNames <> ""
        fileRow.Visible = Not closed AndAlso files.Count > 0
        inputRow.Visible = Not closed
        optionRow.Visible = Not closed
        If NasAccount.Operators.Count > 0 Then
            quiet = True
            operatorBox.SelectedIndex = operatorBox.FindStringExact(NasAccount.CurrentOperator)
            quiet = False
        End If
        UpdateStatus()
    End Sub

    ''' <summary>"+ Uus arutelu": uue teema väli lahti ja kursor teemale.</summary>
    Public Sub StartTopic()
        If closedMode OrElse Not topicAllowed Then Return
        If Not forcedTopic Then newTopicBox.Checked = True
        subjectBox.Visible = True
        subjectBox.Focus()
    End Sub

    ''' <summary>1.17.0: saaja konto töötajad, kellele otsesõnumi saab adresseerida; tühi loend peidab valiku.</summary>
    Public Sub SetTargets(names As IEnumerable(Of String))
        Dim wanted = If(names, Enumerable.Empty(Of String)()).ToList()
        If Not wanted.SequenceEqual(targetNames) Then
            Dim chosen = TargetOperator
            targetNames = wanted
            targetBox.Items.Clear()
            targetBox.Items.Add(ChatStyle.T("Kõigile"))
            For Each person In wanted
                targetBox.Items.Add(person)
            Next
            TargetOperator = chosen
        End If
        targetLabel.Visible = targetNames.Count > 0
        targetBox.Visible = targetNames.Count > 0
    End Sub

    ''' <summary>Valitud töötaja; tühi = sõnum kogu kontole.</summary>
    Public Property TargetOperator As String
        Get
            Return If(targetNames.Count = 0 OrElse targetBox.SelectedIndex <= 0, "", CStr(targetBox.SelectedItem))
        End Get
        Set(value As String)
            If targetNames.Count = 0 Then Return
            Dim index = If(String.IsNullOrEmpty(value), 0, targetNames.FindIndex(Function(n) String.Equals(n, value, StringComparison.CurrentCultureIgnoreCase)) + 1)
            targetBox.SelectedIndex = Math.Max(0, index)
        End Set
    End Property

    ''' <summary>Vastamine kindlale sõnumile (ilma uue teemata). pickTarget: kasutaja valis ise "Vasta" – vastus läheb sellele töötajale.</summary>
    Public Sub SetReply(item As ChatItem, Optional pickTarget As Boolean = False)
        replyItem = item
        If item Is Nothing Then
            replyBar.Visible = False
            Return
        End If
        If pickTarget AndAlso Not item.Mine AndAlso item.FromOperator <> "" Then TargetOperator = item.FromOperator
        If newTopicBox.Checked AndAlso Not forcedTopic Then
            quiet = True
            newTopicBox.Checked = False
            subjectBox.Visible = False
            quiet = False
        End If
        Dim preview = ChatBoard.FirstLine(item.Text)
        If preview = "" Then preview = If(item.Attachments.Any(), "📎 " & item.Attachments.First().Name, item.Title)
        replyBar.SetTarget(If(item.Mine, ChatStyle.T("Vastus sinu sõnumile"), ChatStyle.T("Vastad:") & " " & item.FromName), preview)
        replyBar.Visible = Not closedMode
    End Sub

    Public Sub ClearReply()
        If replyItem Is Nothing Then Return
        replyItem = Nothing
        replyBar.Visible = False
        RaiseEvent ReplyCleared(Me, EventArgs.Empty)
    End Sub

    ''' <summary>"Lisa osalejaid…" valik on näha, kuni sõnum saadetakse või kasutaja selle eemaldab.</summary>
    Public Sub SetAdded(names As String)
        addedNames = names
        If names <> "" Then addedBar.SetTarget(ChatStyle.T("Uued osalejad näevad järgmisi sõnumeid."), names)
        addedBar.Visible = Not closedMode AndAlso names <> ""
    End Sub

    ''' <summary>Kleebitud kuvatõmmise ajutine fail kustutatakse pärast saatmist või eemaldamist.</summary>
    ''' <summary>
    ''' Märgitud pilt ("Märge - nimi.png") ajutisse kausta, mis kustub koos kleebitud kuvatõmmistega pärast saatmist.
    ''' </summary>
    Public Shared Function MarkedCopy(markedFile As String, sourceName As String, taken As IEnumerable(Of String)) As String
        Dim folder = IO.Path.Combine(IO.Path.GetTempPath(), PastedPrefix & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(folder)
        Dim stem = IO.Path.GetFileNameWithoutExtension(sourceName)
        If stem.StartsWith("Märge - ", StringComparison.OrdinalIgnoreCase) Then stem = stem.Substring(8)
        Dim names = taken.Select(Function(item) IO.Path.GetFileName(item)).ToList()
        Dim fileName = "Märge - " & stem & ".png"
        Dim number = 2
        While names.Contains(fileName, StringComparer.OrdinalIgnoreCase)
            fileName = "Märge - " & stem & " " & number.ToString() & ".png"
            number += 1
        End While
        Dim target = IO.Path.Combine(folder, fileName)
        File.Copy(markedFile, target, overwrite:=True)
        Try
            File.Delete(markedFile)
            Directory.Delete(IO.Path.GetDirectoryName(markedFile))
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
        End Try
        Return target
    End Function

    Public Shared Sub DeletePasted(paths As IEnumerable(Of String))
        Dim temp = IO.Path.GetTempPath().TrimEnd(IO.Path.DirectorySeparatorChar)
        For Each item In paths
            Dim folder = IO.Path.GetDirectoryName(item)
            If String.IsNullOrEmpty(folder) OrElse Not IO.Path.GetFileName(folder).StartsWith(PastedPrefix, StringComparison.Ordinal) OrElse
               Not String.Equals(IO.Path.GetDirectoryName(folder), temp, StringComparison.OrdinalIgnoreCase) Then Continue For
            DeleteFolder(folder)
        Next
    End Sub

    ''' <summary>Vanad saatmata jäänud kleepefailid: kustutatakse programmi töö jooksul esimese vestlusakna avamisel.</summary>
    Public Shared Sub SweepPasted()
        If pastedSwept Then Return
        pastedSwept = True
        Try
            For Each folder In Directory.GetDirectories(IO.Path.GetTempPath(), PastedPrefix & "*")
                If Directory.GetLastWriteTimeUtc(folder) < DateTime.UtcNow.AddDays(-7) Then DeleteFolder(folder)
            Next
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
        End Try
    End Sub

    Private Shared Sub DeleteFolder(folder As String)
        Try
            Directory.Delete(folder, True)
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            ' Fail on veel kasutusel (eelvaade): kustub hiljem koristusega.
        End Try
    End Sub

    ''' <summary>
    ''' Lohistatud failid ja kaustad (1.18.0): kaust pakitakse ZIP-iks ajutisse kausta, mis kustub pärast saatmist või eemaldamist
    ''' nagu kleebitud kuvatõmmis. Pakkimine käib taustal, olekureal on "Pakin kausta…".
    ''' </summary>
    Public Async Function AddDroppedAsync(paths As IEnumerable(Of String)) As Task
        Dim items = paths.ToList()
        Dim folders = items.Where(Function(item) Directory.Exists(item)).ToList()
        Dim list = items.Where(Function(item) File.Exists(item)).ToList()
        Dim problem = ""
        If folders.Count > 0 Then
            If closedMode OrElse busy Then
                SetStatus(ChatStyle.T(If(closedMode, "Kanal on kirjutamiseks suletud.", "Oota, kuni sõnum on saadetud.")), True)
                Return
            End If
            For Each folder In folders
                Dim name = IO.Path.GetFileName(IO.Path.TrimEndingDirectorySeparator(folder))
                SetStatus(ChatStyle.T("Pakin kausta ZIP-iks…") & " " & name)
                Try
                    Dim packed = Await Task.Run(Function() ZipFolder(folder))
                    If IsDisposed Then
                        DeletePasted({packed})
                        Return
                    End If
                    list.Add(packed)
                Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is InvalidDataException
                    problem = name & " · " & ex.Message
                End Try
            Next
            If IsDisposed Then Return
        End If
        Dim refused = AddFiles(list)
        ' Lisamata jäänud pakitud kaust (nt faile on juba 10) ei jää ajutisse kausta vedelema.
        DeletePasted(list.Where(Function(item) Not files.Contains(item)).ToList())
        If refused <> "" OrElse problem <> "" Then
            SetStatus(If(refused <> "", refused, problem), True)
        Else
            UpdateStatus()
        End If
    End Function

    ' Kaust → ZIP (kausta nimi jääb arhiivi sisse). Piirid enne pakkimist: kuni 1 GB ja 5000 faili; pakitud fail kuni 100 MB.
    Private Shared Function ZipFolder(folder As String) As String
        Dim name = IO.Path.GetFileName(IO.Path.TrimEndingDirectorySeparator(folder))
        If name = "" Then Throw New IOException(ChatStyle.T("tervet ketast ei saa pakkida."))
        Dim total = 0L, count = 0
        For Each item In Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            total += New FileInfo(item).Length
            count += 1
            If total > 1024L * 1024 * 1024 OrElse count > 5000 Then Throw New IOException(ChatStyle.T("kaust on pakkimiseks liiga suur (üle 1 GB või 5000 faili)."))
        Next
        If count = 0 Then Throw New IOException(ChatStyle.T("kaust on tühi."))
        Dim holder = IO.Path.Combine(IO.Path.GetTempPath(), PastedPrefix & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(holder)
        Dim target = IO.Path.Combine(holder, name & ".zip")
        Try
            Compression.ZipFile.CreateFromDirectory(folder, target, Compression.CompressionLevel.Optimal, includeBaseDirectory:=True)
            If New FileInfo(target).Length > NasShare.AttachmentMaxBytes Then Throw New IOException(ChatStyle.T("pakitud kaust on suurem kui 100 MB."))
        Catch
            DeleteFolder(holder)
            Throw
        End Try
        Return target
    End Function

    ''' <summary>Lisab failid; tagastab esimese veateate või "".</summary>
    Public Function AddFiles(paths As IEnumerable(Of String)) As String
        If closedMode Then Return ChatStyle.T("Kanal on kirjutamiseks suletud.")
        ' Saatmise ajal võib lahtris olla teise vestluse mustand: fail läheks kaotsi.
        If busy Then Return ChatStyle.T("Oota, kuni sõnum on saadetud.")
        Dim problem = ""
        For Each path In paths
            Dim name = IO.Path.GetFileName(path)
            If Not File.Exists(path) Then Continue For
            Dim same = files.FirstOrDefault(Function(item) String.Equals(IO.Path.GetFileName(item), name, StringComparison.OrdinalIgnoreCase))
            If same IsNot Nothing Then
                If Not String.Equals(same, path, StringComparison.OrdinalIgnoreCase) Then problem = name & " · " & ChatStyle.T("sama nimega fail on juba lisatud.")
                Continue For
            End If
            If ChatBoard.IsBlockedFile(name) Then
                problem = name & " · " & ChatStyle.T("programme ja skripte ei saa saata (paki ZIP-i)")
                Continue For
            End If
            If String.Equals(name, NasShare.SharePreviewName, StringComparison.OrdinalIgnoreCase) Then
                problem = ChatStyle.T("Vali manusele teine failinimi kui") & " " & NasShare.SharePreviewName
                Continue For
            End If
            If New FileInfo(path).Length > NasShare.AttachmentMaxBytes Then
                problem = name & " " & ChatStyle.T("on suurem kui 100 MB.")
                Continue For
            End If
            If files.Count >= FileLimit Then
                problem = ChatStyle.T("Ühes sõnumis saab olla kuni 10 faili.")
                Exit For
            End If
            files.Add(path)
        Next
        RebuildFiles()
        Return problem
    End Function

    Public Sub RemoveFile(path As String)
        If busy Then Return
        files.Remove(path)
        RebuildFiles()
        DeletePasted({path})
    End Sub

    Private Sub RebuildFiles()
        fileRow.SuspendLayout()
        For Each old In fileRow.Controls.Cast(Of Control)().ToList()
            fileRow.Controls.Remove(old)
            old.Dispose()
        Next
        For Each path In files
            Dim chosen = path
            Dim tag As New ChatFileTag(chosen)
            AddHandler tag.Removed, Sub() RemoveFile(chosen)
            AddHandler tag.Opened, Sub() RaiseEvent FileClicked(chosen)
            tips.SetToolTip(tag, IO.Path.GetFileName(chosen))
            fileRow.Controls.Add(tag)
        Next
        fileRow.ResumeLayout(True)
        fileRow.Visible = Not closedMode AndAlso files.Count > 0
        UpdateStatus()
        RaiseEvent ContentChanged(Me, EventArgs.Empty)
    End Sub

    Public Sub SetBusy(value As Boolean, Optional status As String = "")
        busy = value
        input.ReadOnly = value
        subjectBox.ReadOnly = value
        For Each button In {attachButton, drawingButton, emojiButton, sendButton}
            button.Enabled = Not value
        Next
        newTopicBox.Enabled = Not value
        operatorBox.Enabled = Not value
        If value Then SetStatus(status) Else UpdateStatus()
    End Sub

    Public Sub SetStatus(text As String, Optional problem As Boolean = False)
        If problem AndAlso text = "" Then
            UpdateStatus()
            Return
        End If
        statusLabel.ForeColor = If(problem, AppTheme.ErrorText, AppTheme.MutedText)
        statusLabel.Text = text
    End Sub

    Private Sub UpdateStatus()
        If busy Then Return
        Dim bytes = ChatBoard.ByteLength(input.Text)
        If bytes > 6000 Then
            statusLabel.ForeColor = If(bytes > ChatBoard.TextByteLimit, AppTheme.ErrorText, AppTheme.MutedText)
            statusLabel.Text = bytes.ToString() & " / " & ChatBoard.TextByteLimit.ToString() & " B"
        ElseIf files.Any(Function(f) DrawingAttachmentForm.Extensions.Contains(IO.Path.GetExtension(f), StringComparer.OrdinalIgnoreCase)) Then
            ' 1.17.0: et märkimine leitaks üles.
            statusLabel.ForeColor = AppTheme.MutedText
            statusLabel.Text = ChatStyle.T("Probleemi märkimiseks klõpsa failil · Enter saadab")
        Else
            statusLabel.ForeColor = AppTheme.MutedText
            statusLabel.Text = ChatStyle.T("Enter saadab · Shift+Enter uus rida")
        End If
    End Sub

    Public Sub ChooseOperator()
        If operatorBox.Visible Then
            operatorBox.Focus()
            operatorBox.DroppedDown = True
        End If
    End Sub

    Public Sub FocusInput()
        If Not closedMode Then input.Focus()
    End Sub

    Public Sub FocusSubject()
        If subjectBox.Visible Then subjectBox.Focus() Else FocusInput()
    End Sub

    Public Function TakeDraft() As ChatDraft
        Dim draft As New ChatDraft With {.Text = input.Text, .Subject = subjectBox.Text, .NewTopic = newTopicBox.Checked, .ReplyId = If(replyItem?.Id, "")}
        draft.Files.AddRange(files)
        Return draft
    End Function

    ''' <summary>Vestluse vahetus: eelmise vestluse tekst eemaldatakse, selle vestluse mustand tagasi.</summary>
    Public Sub LoadDraft(draft As ChatDraft, reply As ChatItem)
        quiet = True
        replyItem = Nothing
        replyBar.Visible = False
        input.Text = If(draft?.Text, "")
        input.SelectionStart = input.TextLength
        subjectBox.Text = If(draft?.Subject, "")
        newTopicBox.Checked = If(draft?.NewTopic, False)
        files.Clear()
        If draft IsNot Nothing Then files.AddRange(draft.Files.Where(Function(path) File.Exists(path)))
        RebuildFiles()
        quiet = False
        subjectBox.Visible = Not closedMode AndAlso NewTopic
        If reply IsNot Nothing Then SetReply(reply)
        AutoHeight()
        UpdateStatus()
    End Sub

    Public Sub Clear()
        LoadDraft(Nothing, Nothing)
    End Sub

    Protected Overrides Sub OnPaintBackground(e As PaintEventArgs)
        MyBase.OnPaintBackground(e)
        Using pen As New Pen(ChatStyle.LineColor)
            e.Graphics.DrawLine(pen, 0, 0, Width, 0)
        End Using
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then tips.Dispose()
        MyBase.Dispose(disposing)
    End Sub
End Class

''' <summary>Kirjutamisvälja ümar raam.</summary>
Friend NotInheritable Class ChatFrame
    Inherits Panel

    Public Property Fill As Color = ChatStyle.InsetBack

    Public Sub New()
        SetStyle(ControlStyles.OptimizedDoubleBuffer Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.UserPaint Or ControlStyles.ResizeRedraw, True)
        Padding = New Padding(12, 7, 8, 6)
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        e.Graphics.Clear(BackColor)
        Dim box As New Rectangle(0, 0, Width - 1, Height - 1)
        ChatStyle.FillRound(e.Graphics, box, LogicalToDeviceUnits(14), Fill)
        ChatStyle.StrokeRound(e.Graphics, box, LogicalToDeviceUnits(14), ChatStyle.LineColor)
    End Sub
End Class

''' <summary>Mitmerealine tekstiväli vihjetekstiga; kleepimisel saab lisada kuvatõmmise või kopeeritud failid.</summary>
Friend NotInheritable Class ChatInput
    Inherits TextBox

    Private Const WM_PAINT As Integer = &HF
    Private Const WM_PASTE As Integer = &H302

    Public Event ImagePasted(image As Image)
    Public Event FilesPasted(paths As String())

    ''' <summary>Tühja välja vihje. Mitte PlaceholderText: .NET joonistaks selle teist korda.</summary>
    Public Property Hint As String = ""

    Protected Overrides Sub WndProc(ByRef m As Message)
        If m.Msg = WM_PASTE AndAlso Not [ReadOnly] Then
            Try
                If Clipboard.ContainsFileDropList() Then
                    Dim list = Clipboard.GetFileDropList()
                    RaiseEvent FilesPasted(list.Cast(Of String)().ToArray())
                    Return
                End If
                If Not Clipboard.ContainsText() AndAlso Clipboard.ContainsImage() Then
                    Using image = Clipboard.GetImage()
                        If image IsNot Nothing Then RaiseEvent ImagePasted(image)
                    End Using
                    Return
                End If
            Catch ex As Exception When TypeOf ex Is Runtime.InteropServices.ExternalException OrElse TypeOf ex Is Threading.ThreadStateException
                ' Lõikelaud on hetkeks hõivatud: tavaline kleepimine.
            End Try
        End If
        MyBase.WndProc(m)
        If m.Msg = WM_PAINT AndAlso TextLength = 0 AndAlso Hint <> "" Then
            Using g = CreateGraphics()
                TextRenderer.DrawText(g, Hint, Font, New Point(If(Focused, 3, 1), 0), AppTheme.MutedText, TextFormatFlags.NoPrefix)
            End Using
        End If
    End Sub

    Protected Overrides Sub OnGotFocus(e As EventArgs)
        MyBase.OnGotFocus(e)
        Invalidate()
    End Sub

    Protected Overrides Sub OnLostFocus(e As EventArgs)
        MyBase.OnLostFocus(e)
        Invalidate()
    End Sub

    Protected Overrides Sub OnTextChanged(e As EventArgs)
        MyBase.OnTextChanged(e)
        If TextLength <= 1 Then Invalidate()
    End Sub
End Class

''' <summary>"Vastad: …" riba kirjutamisvälja kohal.</summary>
Friend NotInheritable Class ChatReplyBar
    Inherits Control

    Private ReadOnly closeButton As ChatIconButton
    Private who As String = ""
    Private preview As String = ""
    Public Event Closed As EventHandler

    Public Sub New(Optional closeName As String = "Loobu vastamisest")
        closeButton = New ChatIconButton(ChatGlyph.Close, closeName) With {.OnInset = True}
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
        Dock = DockStyle.Fill
        Margin = New Padding(0, 0, 0, 6)
        Controls.Add(closeButton)
        AddHandler closeButton.Click, Sub() RaiseEvent Closed(Me, EventArgs.Empty)
    End Sub

    Public Sub SetTarget(sender As String, text As String)
        who = sender
        preview = text
        Height = Font.Height * 2 + LogicalToDeviceUnits(10)
        AccessibleName = sender & " " & text
        Invalidate()
    End Sub

    Protected Overrides Sub OnLayout(levent As LayoutEventArgs)
        MyBase.OnLayout(levent)
        Dim side = Math.Min(Height - 4, LogicalToDeviceUnits(28))
        If side <= 0 Then Return
        ' Teema nuppude väikseim kõrgus ei tohi ristinuppu riba servast välja ajada.
        closeButton.MinimumSize = Size.Empty
        closeButton.SetBounds(Width - side - LogicalToDeviceUnits(6), (Height - side) \ 2, side, side)
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics
        g.Clear(If(Parent Is Nothing, ChatStyle.HeaderBack, Parent.BackColor))
        ChatStyle.FillRound(g, New Rectangle(0, 0, Width - 1, Height - 1), LogicalToDeviceUnits(8), ChatStyle.InsetBack)
        Using brush As New SolidBrush(ChatStyle.Accent)
            g.FillRectangle(brush, 0, LogicalToDeviceUnits(5), LogicalToDeviceUnits(3), Height - LogicalToDeviceUnits(10))
        End Using
        Dim left = LogicalToDeviceUnits(12)
        Dim room = Width - left - closeButton.Width - LogicalToDeviceUnits(12)
        Using bold As New Font(Font, FontStyle.Bold)
            ChatStyle.DrawLine(g, who, bold, New Rectangle(left, LogicalToDeviceUnits(4), room, Font.Height), ChatStyle.Accent)
        End Using
        ChatStyle.DrawLine(g, preview, Font, New Rectangle(left, LogicalToDeviceUnits(5) + Font.Height, room, Font.Height), AppTheme.MutedText)
    End Sub
End Class

''' <summary>Lisatud faili silt: liigimärk, nimi, ✕.</summary>
Friend NotInheritable Class ChatFileTag
    Inherits Control

    Private ReadOnly file As ChatFile
    Private closeBox As Rectangle
    Public Event Removed As EventHandler
    Public Event Opened As EventHandler

    Public Sub New(path As String)
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw Or
                 ControlStyles.Selectable, True)
        Dim info As New FileInfo(path)
        file = New ChatFile With {.Name = info.Name, .Size = If(info.Exists, info.Length, 0L)}
        TabStop = True
        Margin = New Padding(0, 0, 6, 4)
        Cursor = Cursors.Hand
        AccessibleName = info.Name
        AccessibleRole = AccessibleRole.PushButton
    End Sub

    Protected Overrides Sub OnCreateControl()
        MyBase.OnCreateControl()
        FitSize()
    End Sub

    Protected Overrides Sub OnFontChanged(e As EventArgs)
        MyBase.OnFontChanged(e)
        FitSize()
    End Sub

    Private Sub FitSize()
        Dim text = ChatStyle.Measure(file.Name, Font).Width
        Size = New Size(Math.Min(LogicalToDeviceUnits(260), text + LogicalToDeviceUnits(72)), Font.Height + LogicalToDeviceUnits(14))
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics
        g.Clear(If(Parent Is Nothing, ChatStyle.HeaderBack, Parent.BackColor))
        Dim box As New Rectangle(0, 0, Width - 1, Height - 1)
        ChatStyle.FillRound(g, box, LogicalToDeviceUnits(8), ChatStyle.InsetBack)
        ChatStyle.StrokeRound(g, box, LogicalToDeviceUnits(8), If(Focused, ChatStyle.Accent, ChatStyle.LineColor))
        Dim square As New Rectangle(LogicalToDeviceUnits(4), LogicalToDeviceUnits(4), LogicalToDeviceUnits(30), Height - LogicalToDeviceUnits(9))
        ChatStyle.FillRound(g, square, LogicalToDeviceUnits(5), ChatStyle.HexColor(file.KindColor))
        Using small As New Font(Font.FontFamily, Math.Max(7.0F, Font.SizeInPoints - 3.0F), FontStyle.Bold)
            TextRenderer.DrawText(g, file.KindLabel, small, square, Color.White, ChatStyle.CenterFlags)
        End Using
        closeBox = New Rectangle(Width - LogicalToDeviceUnits(24), (Height - LogicalToDeviceUnits(16)) \ 2, LogicalToDeviceUnits(16), LogicalToDeviceUnits(16))
        ChatStyle.DrawLine(g, file.Name, Font, New Rectangle(square.Right + LogicalToDeviceUnits(6), 0, closeBox.Left - square.Right - LogicalToDeviceUnits(10), Height), ChatStyle.Ink)
        ChatStyle.DrawGlyph(g, ChatGlyph.Close, closeBox, AppTheme.MutedText)
    End Sub

    Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
        MyBase.OnMouseDown(e)
        If e.Button <> MouseButtons.Left Then Return
        If closeBox.Contains(e.Location) OrElse e.X > closeBox.Left - 4 Then
            RaiseEvent Removed(Me, EventArgs.Empty)
        Else
            RaiseEvent Opened(Me, EventArgs.Empty)
        End If
    End Sub

    Protected Overrides Sub OnKeyDown(e As KeyEventArgs)
        MyBase.OnKeyDown(e)
        If e.KeyCode = Keys.Delete OrElse e.KeyCode = Keys.Back Then
            RaiseEvent Removed(Me, EventArgs.Empty)
        ElseIf e.KeyCode = Keys.Enter OrElse e.KeyCode = Keys.Space Then
            RaiseEvent Opened(Me, EventArgs.Empty)
        End If
    End Sub

    Protected Overrides Sub OnGotFocus(e As EventArgs)
        MyBase.OnGotFocus(e)
        Invalidate()
    End Sub

    Protected Overrides Sub OnLostFocus(e As EventArgs)
        MyBase.OnLostFocus(e)
        Invalidate()
    End Sub
End Class
