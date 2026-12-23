Imports System.Drawing
Imports System.IO
Imports System.Net.Http
Imports System.Text.Json.Nodes
Imports System.Threading.Tasks
Imports System.Windows.Forms
Imports DxfSorter.Chat

''' <summary>
''' "Edasta painutus" (kasutaja soov 21.12.2026): saaja valik NAS-i kasutajatest, pealkiri, küsimus või kommentaar ning
''' linnuke "parandusettepanek programmeerijale". Painutuse seadistus ja avatud joonis(ed) lähevad kaasa.
''' Vastusel on saaja eelmise sõnumi saatja; joonis, mida ei muudetud, võetakse NAS-is eelmisest sõnumist (uuesti ei laadita).
''' </summary>
Friend NotInheritable Class ShareSendForm
    Inherits Form

    Private ReadOnly peopleBox As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .Dock = DockStyle.Fill}
    Private ReadOnly recipientButton As New Button With {.Text = "Lisa osalejaid…", .AutoSize = True, .Tag = "compact", .Enabled = False}
    Private ReadOnly groupLabel As New Label With {.Dock = DockStyle.Fill, .AutoEllipsis = True, .TextAlign = ContentAlignment.MiddleLeft, .Visible = False}
    Private availablePeople As New List(Of NasShare.SharePerson)
    Private requiredRecipients As New List(Of String)
    Private selectedRecipients As New List(Of String)
    Private ReadOnly titleBox As New TextBox With {.Dock = DockStyle.Fill, .MaxLength = 200}
    Private ReadOnly questionBox As New TextBox With {.Multiline = True, .ScrollBars = ScrollBars.Vertical, .Dock = DockStyle.Fill, .AcceptsReturn = True, .MaxLength = 7600}
    Private ReadOnly suggestionBox As New CheckBox With {.Text = "Parandusettepanek programmeerijale", .AutoSize = True}
    Private ReadOnly attachments As New ListBox With {.Dock = DockStyle.Fill, .IntegralHeight = False, .HorizontalScrollbar = True, .AccessibleName = "Saadetavad failid"}
    Private ReadOnly attachmentCount As New Label With {.AutoSize = True, .Tag = "muted", .Anchor = AnchorStyles.Right}
    Private ReadOnly includePrevious As New CheckBox With {.AutoSize = True, .Checked = True, .Text = "Lisa eelmise sõnumi manused"}
    Private ReadOnly filePreview As New DrawingAttachmentPreview
    Private ReadOnly previewLabel As New Label With {.AutoSize = True, .Tag = "muted", .Anchor = AnchorStyles.Left}
    Private ReadOnly previewRow As New FlowLayoutPanel With {.Dock = DockStyle.Fill, .AutoSize = True}
    Private ReadOnly removePreview As New Button With {.Text = "Eemalda eelvaade", .AutoSize = True, .Tag = "compact"}
    Private ReadOnly markFile As New Button With {.Text = "Vaata ja märgi…", .AutoSize = True, .Tag = "compact"}
    Private ReadOnly removeFile As New Button With {.Text = "Eemalda fail", .AutoSize = True, .Tag = "compact"}
    Private ReadOnly statusLabel As New Label With {.AutoSize = True, .Tag = "muted", .MaximumSize = New Size(680, 0)}
    Private ReadOnly sendButton As New Button With {.Text = "Saada", .AutoSize = True, .Tag = "primary", .Enabled = False}
    Private ReadOnly cancelSend As New Button With {.Text = "Loobu", .AutoSize = True, .DialogResult = DialogResult.Cancel}
    Private ReadOnly operatorBox As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = 200, .AccessibleName = "Sinu nimi (operaator)"}
    Private ReadOnly job As JsonObject
    Private ReadOnly previousFiles As List(Of String)
    Private ReadOnly addedFiles As New List(Of String)
    Private ReadOnly replyTo As NasShare.ShareMessage
    ' 1.16.0: edastamine (forwardFrom) võtab failid kaasa samamoodi nagu vastus eelmisest sõnumist.
    Private ReadOnly forwardFrom As NasShare.ShareMessage
    Private presetMembers As List(Of String)
    Private ReadOnly drawingQuestion As Boolean
    Private ReadOnly topicId As String
    Private pendingId As String
    Private pendingSignature As String
    Private ReadOnly channelName As String
    Private ReadOnly preview As String
    Private markedPreview As String
    Private markedSource As String
    Private markedPage As Integer
    Private markedPrevious As Boolean
    Private sending As Boolean
    Private ReadOnly changesBox As New TextBox With {.Multiline = True, .ScrollBars = ScrollBars.Vertical, .Dock = DockStyle.Fill, .Height = 64, .AcceptsReturn = True}
    Public Property SentTo As String = ""
    Public Property SentAsGroup As Boolean
    ''' <summary>Saadetud sõnumi tunnus (vestlusaken avab selle).</summary>
    Public Property SentId As String = ""
    ''' <summary>Kellele sõnum tegelikult saadeti (kanalil tühi).</summary>
    Friend Property SentRecipients As New List(Of String)

    Public Sub New(title As String, job As JsonObject, files As List(Of String), replyTo As NasShare.ShareMessage, reuseFiles As Boolean,
                   Optional preview As String = Nothing, Optional changes As List(Of String) = Nothing, Optional drawingQuestion As Boolean = False,
                   Optional loadPeople As Boolean = True, Optional topic As NasShare.ShareTopic = Nothing,
                   Optional forwardFrom As NasShare.ShareMessage = Nothing)
        topicId = If(topic?.Id, If(replyTo?.Topic, ""))
        Dim topicName = If(topic?.Name, If(replyTo?.Receiver, ""))
        channelName = topicName
        Me.drawingQuestion = drawingQuestion OrElse topicId <> "" OrElse (replyTo IsNot Nothing AndAlso replyTo.IsDrawing) OrElse
            (forwardFrom IsNot Nothing AndAlso forwardFrom.IsDrawing)
        Me.job = If(job Is Nothing, New JsonObject(), DirectCast(job.DeepClone(), JsonObject))
        If Me.drawingQuestion Then Me.job("kind") = "drawing"
        Me.preview = If(preview IsNot Nothing AndAlso File.Exists(preview), preview, Nothing)
        previousFiles = If(reuseFiles, If(files, New List(Of String)).Select(Function(file) Path.GetFileName(file)).ToList(), New List(Of String))
        If Not reuseFiles AndAlso files IsNot Nothing Then addedFiles.AddRange(files)
        Me.replyTo = replyTo
        Me.forwardFrom = forwardFrom
        includePrevious.Visible = (Me.drawingQuestion AndAlso reuseFiles) OrElse (forwardFrom IsNot Nothing AndAlso previousFiles.Count > 0)
        includePrevious.Checked = reuseFiles
        If forwardFrom IsNot Nothing Then includePrevious.Text = "Lisa edastatava sõnumi manused"
        AppTheme.Initialize(Me)
        Text = If(replyTo IsNot Nothing, "Vasta sõnumile · " & If(topicId = "", replyTo.Sender, topicName),
                  If(forwardFrom IsNot Nothing, "Edasta sõnum" & If(topicId = "", "", " · " & topicName),
                     If(topicId <> "", "Uus sõnum · " & topicName, If(Me.drawingQuestion, "Uus sõnum", "Edasta painutus"))))
        StartPosition = FormStartPosition.CenterParent
        Size = New Size(970, 655)
        MinimumSize = New Size(790, 560)
        MinimizeBox = False
        ShowInTaskbar = False

        Dim layout As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 2, .RowCount = 4, .Padding = New Padding(20, 12, 20, 12), .Tag = "card"}
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 54))
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 46))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))

        Dim heading = AppTheme.Header(Text, "")
        layout.Controls.Add(heading, 0, 0)
        layout.SetColumnSpan(heading, 2)

        Dim messagePanel As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 9, .Margin = New Padding(0, 0, 18, 8)}
        messagePanel.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        For row = 0 To 8
            messagePanel.RowStyles.Add(If(row = 5, New RowStyle(SizeType.Percent, 100), New RowStyle(SizeType.AutoSize)))
        Next
        messagePanel.Controls.Add(New Label With {.Text = If(topicId = "", "Saaja", "Kanal"), .AutoSize = True}, 0, 0)
        If topicId = "" Then
            Dim recipientRow As New TableLayoutPanel With {.Dock = DockStyle.Fill, .AutoSize = True, .ColumnCount = 2, .RowCount = 1, .Margin = Padding.Empty}
            recipientRow.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
            recipientRow.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
            Dim choice As New Panel With {.Dock = DockStyle.Fill, .MinimumSize = New Size(0, peopleBox.PreferredHeight + 4), .Margin = New Padding(3)}
            choice.Controls.Add(peopleBox)
            choice.Controls.Add(groupLabel)
            recipientRow.Controls.Add(choice, 0, 0)
            recipientRow.Controls.Add(recipientButton, 1, 0)
            messagePanel.Controls.Add(recipientRow, 0, 1)
            AddHandler recipientButton.Click, Sub() ChooseRecipients()
        Else
            messagePanel.Controls.Add(New Label With {.Text = topicName, .AutoSize = True, .Tag = "muted"}, 0, 1)
            suggestionBox.Visible = False
            sendButton.Enabled = Not If(topic?.Closed, False)
        End If
        messagePanel.Controls.Add(New Label With {.Text = "Teema", .AutoSize = True, .Margin = New Padding(3, 10, 3, 3)}, 0, 2)
        messagePanel.Controls.Add(titleBox, 0, 3)
        messagePanel.Controls.Add(New Label With {.Text = "Sõnum", .AutoSize = True, .Margin = New Padding(3, 10, 3, 3)}, 0, 4)
        messagePanel.Controls.Add(questionBox, 0, 5)
        If replyTo IsNot Nothing AndAlso Not Me.drawingQuestion Then
            messagePanel.Controls.Add(New Label With {.Text = "Mis muutus", .AutoSize = True}, 0, 6)
            messagePanel.Controls.Add(changesBox, 0, 7)
            If changes IsNot Nothing Then changesBox.Text = String.Join(Environment.NewLine, changes)
        End If
        messagePanel.Controls.Add(suggestionBox, 0, 8)
        layout.Controls.Add(messagePanel, 0, 1)

        Dim filePanel As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 2, .RowCount = If(Me.drawingQuestion, 7, 6), .Margin = New Padding(0, 0, 0, 8)}
        filePanel.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        filePanel.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        For row = 0 To filePanel.RowCount - 1
            If row = 3 Then
                filePanel.RowStyles.Add(If(Me.drawingQuestion, New RowStyle(SizeType.Absolute, 115), New RowStyle(SizeType.Percent, 100)))
            Else
                filePanel.RowStyles.Add(If(row = 6, New RowStyle(SizeType.Percent, 100), New RowStyle(SizeType.AutoSize)))
            End If
        Next
        filePanel.Controls.Add(New Label With {.Text = "Manused", .AutoSize = True, .Font = New Font(Font, FontStyle.Bold)}, 0, 0)
        filePanel.Controls.Add(attachmentCount, 1, 0)
        Dim dropArea As New DropZone("Lisa failid või lohista siia", AddressOf ChooseFiles) With {.Dock = DockStyle.Fill}
        For Each entry In New (Control As Control, Row As Integer)() {
            (dropArea, 1), (includePrevious, 2), (attachments, 3), (previewRow, 5)}
            filePanel.Controls.Add(entry.Control, 0, entry.Row)
            filePanel.SetColumnSpan(entry.Control, 2)
        Next
        Dim fileActions As New FlowLayoutPanel With {.Dock = DockStyle.Fill, .AutoSize = True, .WrapContents = True}
        fileActions.Controls.AddRange({markFile, removeFile})
        filePanel.Controls.Add(fileActions, 0, 4)
        filePanel.SetColumnSpan(fileActions, 2)
        previewRow.Controls.AddRange({previewLabel, removePreview})
        If Me.drawingQuestion Then
            filePanel.Controls.Add(filePreview, 0, 6)
            filePanel.SetColumnSpan(filePreview, 2)
        End If
        layout.Controls.Add(filePanel, 1, 1)

        layout.Controls.Add(statusLabel, 0, 2)
        layout.SetColumnSpan(statusLabel, 2)
        Dim actions As New FlowLayoutPanel With {.AutoSize = True, .Anchor = AnchorStyles.Right, .WrapContents = False, .Margin = New Padding(0, 8, 0, 0)}
        actions.Controls.AddRange({cancelSend, sendButton})
        layout.Controls.Add(actions, 1, 3)
        ' 1.13.93 (kasutaja 22.12.2026): jagatud kontol (nt painutaja) valib saatja oma nime; sõnumil on „painutaja · Tõnu“.
        If NasAccount.Operators.Count > 0 Then
            For Each person In NasAccount.Operators
                operatorBox.Items.Add(person)
            Next
            operatorBox.SelectedIndex = operatorBox.FindStringExact(NasAccount.CurrentOperator)
            AddHandler operatorBox.SelectedIndexChanged, Sub()
                                                             If operatorBox.SelectedIndex < 0 Then Return
                                                             NasAccount.SetOperator(CStr(operatorBox.SelectedItem))
                                                             statusLabel.Text = ""
                                                         End Sub
            Dim operatorRow As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False, .Anchor = AnchorStyles.Left, .Margin = New Padding(0, 8, 0, 0)}
            operatorRow.Controls.Add(New Label With {.Text = "Sinu nimi:", .AutoSize = True, .Margin = New Padding(3, 8, 6, 0)})
            operatorRow.Controls.Add(operatorBox)
            layout.Controls.Add(operatorRow, 0, 3)
        End If
        Controls.Add(layout)
        CancelButton = cancelSend

        titleBox.Text = If(replyTo Is Nothing, title, If(replyTo.Title.StartsWith("Vastus: ", StringComparison.Ordinal), replyTo.Title, "Vastus: " & replyTo.Title))
        If forwardFrom IsNot Nothing Then
            ' Edastatud sõnumi tekst koos allika ja ajaga; saatja võib seda muuta või lisada kommentaari.
            questionBox.Text = "↪ " & ChatStyle.T("Edastatud:") & " " & forwardFrom.Sender & ", " &
                forwardFrom.Sent.ToString("dd.MM.yyyy HH:mm", Globalization.CultureInfo.InvariantCulture) & Environment.NewLine &
                NativeNewLines(forwardFrom.Question)
        End If
        If loadPeople AndAlso topicId = "" Then AddHandler Load, Async Sub() Await LoadPeopleAsync()
        AddHandler sendButton.Click, Async Sub() Await SendAsync()
        AddHandler markFile.Click, Async Sub() Await MarkAttachmentAsync()
        AddHandler attachments.DoubleClick, Async Sub() Await MarkAttachmentAsync()
        AddHandler attachments.SelectedIndexChanged,
            Async Sub()
                UpdateAttachmentActions()
                Await ShowDraftPreviewAsync()
            End Sub
        AddHandler removeFile.Click, Sub() RemoveAttachment()
        AddHandler removePreview.Click, Sub()
                                            If sending Then Return
                                            ClearMarkedPreview()
                                            UpdateAttachments()
                                        End Sub
        AddHandler includePrevious.CheckedChanged, Sub()
                                                      If Not includePrevious.Checked AndAlso markedPrevious Then ClearMarkedPreview()
                                                      statusLabel.Text = ""
                                                      UpdateAttachments()
                                                  End Sub
        AddHandler FormClosing, Sub(sender, args)
                                    If sending AndAlso DialogResult <> DialogResult.OK Then args.Cancel = True
                                End Sub
        AddHandler FormClosed, Sub() ClearMarkedPreview()
        ' 1.18.0: manuseks sobib iga fail (märkida saab ikka ainult jooniseid ja pilte).
        FileDrop.Enable(Me, Array.Empty(Of String)(), AddressOf AddFiles, anyFile:=True)
        AppTheme.Apply(Me, showStatus:=False)
        UpdateAttachments()
    End Sub

    ''' <summary>Avatud vestlusest alustatud küsimus: saaja(d) on juba valitud, kui kasutajad on laaditud.</summary>
    Friend Sub PresetTarget(members As IEnumerable(Of String))
        presetMembers = members?.ToList()
    End Sub

    ''' <summary>Kas see fail läks sõnumiga kaasa (saatmata jäänud failid jäävad vestluse manustesse).</summary>
    Friend Function Carries(path As String) As Boolean
        Return addedFiles.Contains(path, StringComparer.OrdinalIgnoreCase)
    End Function

    ''' <summary>Vestluse koostamisväljale juba kirjutatud tekst ja teema (täidab ainult tühja välja).</summary>
    Friend Sub PresetText(text As String, Optional title As String = "")
        If questionBox.Text.Trim() = "" AndAlso Not String.IsNullOrWhiteSpace(text) Then questionBox.Text = NativeNewLines(text)
        If titleBox.Text.Trim() = "" AndAlso Not String.IsNullOrWhiteSpace(title) Then
            titleBox.Text = ChatBoard.CutBytes(title.Trim(), ChatBoard.TitleByteLimit)
        End If
    End Sub

    Private Shared Function NativeNewLines(value As String) As String
        Return If(value, "").Replace(vbCrLf, vbLf).Replace(vbLf, Environment.NewLine)
    End Function

    ''' <summary>Vastus või edastamine: sõnum, mille manused saab NAS-is kaasa võtta.</summary>
    Private ReadOnly Property SourceMessage As NasShare.ShareMessage
        Get
            Return If(replyTo, forwardFrom)
        End Get
    End Property

    Friend Shared Async Function CheckComposerAsync(owner As Form, input As String, outputFolder As String) As Task
        Dim sampleFiles As New List(Of String) From {input}
        For i = 2 To NasShare.DrawingFileLimit + 1
            Dim sample = Path.Combine(outputFolder, $"Näidisjoonis {i:00}.dxf")
            File.Copy(input, sample, overwrite:=True)
            sampleFiles.Add(sample)
        Next
        Try
            Dim markedImage = Path.Combine(outputFolder, "joonise-margistus.png")
            Using dialog As New ShareSendForm("Kontrolli ava asukohta", Nothing, Nothing, Nothing,
                                              reuseFiles:=False, preview:=markedImage, drawingQuestion:=True, loadPeople:=False)
                dialog.peopleBox.Items.Add(New NasShare.SharePerson With {.Name = "Näidisoperaator"})
                dialog.peopleBox.SelectedIndex = 0
                dialog.questionBox.Text = "Kas märgitud ava kaugus servast vastab joonisele?"
                dialog.AddFiles(sampleFiles.ToArray())
                If Not dialog.HasPreview OrElse dialog.addedFiles.Count <> NasShare.DrawingFileLimit Then
                    Throw New InvalidOperationException("Jooniseküsimusele peab mahtuma kümme faili koos eelvaatega.")
                End If
                dialog.attachments.SelectedIndex = 0
                dialog.RemoveAttachment()
                dialog.AddFiles({sampleFiles.Last()})
                If dialog.addedFiles.Count <> NasShare.DrawingFileLimit Then Throw New InvalidOperationException("Eemaldatud manuse asemele ei saanud faili lisada.")
                dialog.attachments.SelectedIndex = 0
                Await dialog.ShowDraftPreviewAsync()
                If Not dialog.filePreview.HasImage Then Throw New InvalidOperationException("Manuse valimine ei avanud joonise eelvaadet.")
                dialog.sendButton.Enabled = True
                dialog.Show(owner)
                dialog.PerformLayout()
                AppTheme.CheckButtonLayout(dialog)
                Using preview As New Bitmap(dialog.Width, dialog.Height)
                    dialog.DrawToBitmap(preview, New Rectangle(Point.Empty, dialog.Size))
                    preview.Save(Path.Combine(outputFolder, "joonise-kusimus.png"), Imaging.ImageFormat.Png)
                End Using
            End Using
        Finally
            For Each sample In sampleFiles.Skip(1)
                File.Delete(sample)
            Next
        End Try
    End Function

    Private ReadOnly Property IncludedPreviousFiles As IEnumerable(Of String)
        Get
            If Not includePrevious.Checked Then Return Enumerable.Empty(Of String)()
            Dim localNames = addedFiles.Select(Function(path) IO.Path.GetFileName(path))
            Return previousFiles.Except(localNames, StringComparer.OrdinalIgnoreCase)
        End Get
    End Property

    Private ReadOnly Property PreviousCount As Integer
        Get
            Return IncludedPreviousFiles.Count()
        End Get
    End Property

    Private ReadOnly Property HasPreview As Boolean
        Get
            Return markedPreview IsNot Nothing OrElse preview IsNot Nothing OrElse
                (includePrevious.Checked AndAlso SourceMessage IsNot Nothing AndAlso SourceMessage.Files.Any(Function(file) file.IsPreview))
        End Get
    End Property

    Private ReadOnly Property FileCount As Integer
        Get
            Return PreviousCount + addedFiles.Count
        End Get
    End Property

    Private ReadOnly Property FileLimit As Integer
        Get
            Return If(drawingQuestion, NasShare.DrawingFileLimit, NasShare.BendAttachmentLimit - If(HasPreview, 1, 0))
        End Get
    End Property

    Private Sub ChooseFiles()
        If sending Then Return
        Using dialog As New OpenFileDialog With {.Filter = UiMessage.DialogFilter(DrawingAttachmentForm.Filter & "|Kõik failid (*.*)|*.*"), .Multiselect = True, .Title = UiMessage.DialogTitle("Lisa failid")}
            If dialog.ShowDialog(Me) = DialogResult.OK Then AddFiles(dialog.FileNames)
        End Using
    End Sub

    Friend Sub AddFiles(paths As String())
        If sending Then Return
        statusLabel.Text = ""
        For Each path In paths
            Dim name = IO.Path.GetFileName(path)
            If IncludedPreviousFiles.Concat(addedFiles).Any(Function(item) String.Equals(IO.Path.GetFileName(item), name, StringComparison.OrdinalIgnoreCase)) Then
                If Not addedFiles.Contains(path, StringComparer.OrdinalIgnoreCase) Then statusLabel.Text = name & " · " & DxfSorter.UiText.Translate("sama nimega fail on juba lisatud.")
                Continue For
            End If
            If FileCount >= FileLimit Then
                statusLabel.Text = $"Failide piir on {FileLimit}. Ülejäänud failide lisamiseks eemalda mõni manus."
                Exit For
            End If
            If String.Equals(name, NasShare.SharePreviewName, StringComparison.OrdinalIgnoreCase) Then
                statusLabel.Text = "Vali manusele teine failinimi kui " & NasShare.SharePreviewName & "."
                Continue For
            End If
            If ChatBoard.IsBlockedFile(name) Then
                statusLabel.Text = name & " · " & DxfSorter.UiText.Translate("programme ja skripte ei saa saata (paki ZIP-i)")
                Continue For
            End If
            If Not File.Exists(path) Then Continue For
            If New FileInfo(path).Length > NasShare.AttachmentMaxBytes Then
                statusLabel.Text = name & " on suurem kui 100 MB."
                Continue For
            End If
            addedFiles.Add(path)
            If titleBox.Text.Trim() = "" Then titleBox.Text = IO.Path.GetFileNameWithoutExtension(path)
        Next
        UpdateAttachments()
    End Sub

    Private Sub UpdateAttachments()
        Dim selected = attachments.SelectedItem
        attachments.BeginUpdate()
        attachments.Items.Clear()
        Dim origin = ChatStyle.T(If(forwardFrom Is Nothing, "(eelmisest sõnumist)", "(edastatavast sõnumist)"))
        For Each file In IncludedPreviousFiles
            attachments.Items.Add(file & " " & origin)
        Next
        For Each file In addedFiles
            attachments.Items.Add(Path.GetFileName(file))
        Next
        If attachments.Items.Count > 0 Then attachments.SelectedIndex = If(selected Is Nothing, 0, Math.Max(0, attachments.Items.IndexOf(selected)))
        attachments.EndUpdate()
        attachmentCount.Text = $"{FileCount} / {FileLimit} faili"
        attachmentCount.ForeColor = If(FileCount > FileLimit, AppTheme.ErrorText, AppTheme.MutedText)
        previewRow.Visible = HasPreview
        previewLabel.Text = If(markedPreview IsNot Nothing, "Märgitud eelvaade", "Kaasas on eelvaade")
        removePreview.Visible = markedPreview IsNot Nothing
        UpdateAttachmentActions()
    End Sub

    Private Sub UpdateAttachmentActions()
        Dim index = attachments.SelectedIndex
        markFile.Enabled = Not sending AndAlso index >= 0 AndAlso index < FileCount
        removeFile.Enabled = Not sending AndAlso index >= PreviousCount AndAlso index < FileCount
    End Sub

    Private Sub RemoveAttachment()
        If sending Then Return
        Dim index = attachments.SelectedIndex - PreviousCount
        If index < 0 OrElse index >= addedFiles.Count Then Return
        If Not markedPrevious AndAlso String.Equals(addedFiles(index), markedSource, StringComparison.OrdinalIgnoreCase) Then ClearMarkedPreview()
        addedFiles.RemoveAt(index)
        statusLabel.Text = ""
        UpdateAttachments()
    End Sub

    Private Async Function ShowDraftPreviewAsync() As Task
        If Not drawingQuestion Then Return
        Dim index = attachments.SelectedIndex
        If index < 0 OrElse index >= FileCount Then
            filePreview.Reset()
            Return
        End If
        Dim inherited = index < PreviousCount
        Dim result = If(inherited, IncludedPreviousFiles.ElementAt(index), addedFiles(index - PreviousCount))
        Dim name = Path.GetFileName(result)
        If markedPreview IsNot Nothing AndAlso inherited = markedPrevious AndAlso String.Equals(result, markedSource, StringComparison.OrdinalIgnoreCase) Then
            Dim path = markedPreview
            Await filePreview.ShowFileAsync(name, Function() Task.FromResult(path), True, markedPage)
        ElseIf inherited Then
            Dim remote = SourceMessage
            Dim file = remote.Files.First(Function(item) item.FileName = result)
            Dim annotated = If(markedPreview Is Nothing, remote.PreviewFor(file), Nothing)
            Await filePreview.ShowFileAsync(name, Function() NasShare.ShareDownloadFileAsync(remote, If(annotated, file)),
                                            annotated IsNot Nothing, remote.MarkedPage)
        Else
            Await filePreview.ShowFileAsync(name, Function() Task.FromResult(result))
        End If
    End Function

    Private Async Function MarkAttachmentAsync() As Task
        Dim index = attachments.SelectedIndex
        If sending OrElse index < 0 OrElse index >= FileCount Then Return
        Dim inherited = index < PreviousCount
        Dim source = If(inherited, IncludedPreviousFiles.ElementAt(index), addedFiles(index - PreviousCount))
        Dim selectedSource = source
        If Not DrawingAttachmentForm.Extensions.Contains(IO.Path.GetExtension(source), StringComparer.OrdinalIgnoreCase) Then
            statusLabel.Text = "Märgistada saab DXF-, DWG- ja PDF-jooniseid ning pilte."
            Return
        End If
        Try
            If inherited Then
                Dim remote = SourceMessage.Files.First(Function(f) f.FileName = source)
                source = Await NasShare.ShareDownloadFileAsync(SourceMessage, remote)
            End If
            If IsDisposed Then Return
            Dim hasRoom = drawingQuestion OrElse HasPreview OrElse FileCount < NasShare.BendAttachmentLimit
            Using viewer As New DrawingAttachmentForm(source, hasRoom)
                If Not hasRoom Then statusLabel.Text = "Märkimiseks vabasta üks manusekoht."
                If viewer.ShowDialog(Me) <> DialogResult.OK OrElse viewer.MarkedFile Is Nothing Then Return
                ClearMarkedPreview()
                markedPreview = viewer.MarkedFile
                markedSource = selectedSource
                markedPrevious = inherited
                markedPage = viewer.MarkedPage
                UpdateAttachments()
            End Using
        Catch ex As Exception When TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException OrElse TypeOf ex Is IOException
            statusLabel.Text = "Manust ei saanud avada: " & ex.Message
        End Try
    End Function

    Private Sub ClearMarkedPreview()
        If markedPreview Is Nothing Then Return
        Try
            File.Delete(markedPreview)
            Directory.Delete(IO.Path.GetDirectoryName(markedPreview))
        Catch ex As IOException
            Diagnostics.EventInfo("Ajutise eelvaate eemaldamine", ex.Message)
        Finally
            markedPreview = Nothing
            markedSource = Nothing
            markedPrevious = False
            markedPage = 0
        End Try
    End Sub

    Private Async Function LoadPeopleAsync() As Task
        sendButton.Enabled = False
        If statusLabel.Text = "" Then statusLabel.Text = "Laadin kasutajaid…"
        Try
            Dim people = Await NasShare.SharePeopleAsync()
            peopleBox.Items.Clear()
            availablePeople = people.Where(Function(p) ChatBoard.Fold(p.Email) <> ChatBoard.Fold(NasAccount.UserKey)).ToList()
            For Each person In availablePeople
                peopleBox.Items.Add(person)
            Next
            Dim target = If(replyTo Is Nothing, "", If(replyTo.Mine, replyTo.ToEmail, replyTo.FromEmail))
            If replyTo IsNot Nothing Then
                Dim required = If(replyTo.ThreadMembers.Count > 0, replyTo.ThreadMembers, New List(Of String) From {target})
                requiredRecipients = availablePeople.Select(Function(person) person.Email).Intersect(required, ChatBoard.Addresses).ToList()
                selectedRecipients = requiredRecipients.ToList()
            End If
            If presetMembers IsNot Nothing Then
                ' Vastates lisanduvad vestlusaknas valitud uued osalejad senistele.
                Dim preset = availablePeople.Select(Function(person) person.Email).Intersect(presetMembers, ChatBoard.Addresses).ToList()
                selectedRecipients = If(replyTo Is Nothing, preset, selectedRecipients.Union(preset, ChatBoard.Addresses).ToList())
            End If
            UpdateRecipientControl()
            If peopleBox.Items.Count = 0 Then
                statusLabel.Text = "NAS-is ei ole teisi kasutajaid."
            ElseIf statusLabel.Text = "Laadin kasutajaid…" Then
                statusLabel.Text = ""
            End If
            sendButton.Enabled = peopleBox.Items.Count > 0
            If replyTo IsNot Nothing Then questionBox.Focus()
        Catch ex As Exception When TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException
            statusLabel.Text = "NAS ei vastanud: " & ex.Message
        End Try
    End Function

    Private Sub ChooseRecipients()
        If sending OrElse topicId <> "" Then Return
        Dim selectedPerson = TryCast(peopleBox.SelectedItem, NasShare.SharePerson)
        Dim initial = If(selectedRecipients.Count = 0 AndAlso selectedPerson IsNot Nothing,
                         New List(Of String) From {selectedPerson.Email}, selectedRecipients)
        Using picker As New ShareRecipientsForm(availablePeople, initial, requiredRecipients)
            If picker.ShowDialog(Me) <> DialogResult.OK Then Return
            selectedRecipients = picker.Recipients()
        End Using
        UpdateRecipientControl()
        If replyTo IsNot Nothing AndAlso selectedRecipients.Except(requiredRecipients, ChatBoard.Addresses).Any() Then
            includePrevious.Checked = False
            statusLabel.Text = "Uued osalejad näevad seda ja järgmisi sõnumeid. Vali eraldi, kas eelmised manused lähevad kaasa."
        End If
    End Sub

    Private Sub UpdateRecipientControl()
        Dim group = selectedRecipients.Count > 1
        groupLabel.Visible = group
        peopleBox.Visible = Not group
        peopleBox.Enabled = replyTo Is Nothing OrElse requiredRecipients.Count = 0
        recipientButton.Enabled = Not sending AndAlso availablePeople.Count > 0
        recipientButton.Text = If(group, $"Osalejad ({selectedRecipients.Count + 1})…", "Lisa osalejaid…")
        Dim names = String.Join(", ", availablePeople.Where(Function(person) selectedRecipients.Contains(person.Email, ChatBoard.Addresses)).
            Select(Function(person) person.Name))
        groupLabel.Text = names
        groupLabel.AccessibleDescription = names
        If Not group AndAlso selectedRecipients.Count = 1 Then
            peopleBox.SelectedItem = availablePeople.FirstOrDefault(Function(person) ChatBoard.Fold(person.Email) = ChatBoard.Fold(selectedRecipients(0)))
        ElseIf Not group AndAlso selectedRecipients.Count = 0 Then
            peopleBox.SelectedIndex = -1
        End If
        suggestionBox.Visible = topicId = "" AndAlso Not group
    End Sub

    Private Async Function SendAsync() As Task
        Dim person = TryCast(peopleBox.SelectedItem, NasShare.SharePerson)
        Dim group = topicId = "" AndAlso (selectedRecipients.Count > 1 OrElse If(replyTo?.ThreadMembers.Count, 0) > 0)
        If topicId = "" AndAlso Not group AndAlso person Is Nothing Then
            statusLabel.Text = "Vali saaja."
            Return
        End If
        If questionBox.Text.Trim() = "" AndAlso changesBox.Text.Trim() = "" Then
            statusLabel.Text = If(replyTo Is Nothing, "Kirjuta küsimus.", "Kirjuta kommentaar.")
            questionBox.Focus()
            Return
        End If
        If NasAccount.Operators.Count > 0 AndAlso NasAccount.CurrentOperator = "" Then
            statusLabel.Text = "Vali all oma nimi."
            operatorBox.DroppedDown = True
            Return
        End If
        If sending Then Return
        If FileCount > FileLimit Then
            statusLabel.Text = $"Sõnumis on {FileCount} faili. Vähenda failide arvu, lubatud on {FileLimit}."
            Return
        End If
        Dim body = questionBox.Text.Trim()
        Dim changed = changesBox.Text.Trim()
        If changed <> "" Then
            body = If(body = "", "", body & Environment.NewLine & Environment.NewLine) & "Muudatused:" & Environment.NewLine & changed
        End If
        ' NAS lõikab pikema teksti ära (8000 baiti): parem öelda enne saatmist.
        If ChatBoard.ByteLength(body) > ChatBoard.TextByteLimit Then
            statusLabel.Text = "Sõnum on liiga pikk. Lühenda teksti."
            questionBox.Focus()
            Return
        End If
        Dim reuseFrom = If(includePrevious.Checked, SourceMessage?.Id, Nothing)
        sending = True
        sendButton.Enabled = False
        cancelSend.Enabled = False
        includePrevious.Enabled = False
        recipientButton.Enabled = False
        UpdateAttachmentActions()
        statusLabel.Text = "Saadan sõnumit…"
        Cursor = Cursors.WaitCursor
        Try
            Dim upload = addedFiles.ToList()
            Dim picture = If(markedPreview, preview)
            If picture IsNot Nothing Then upload.Add(picture)
            If drawingQuestion Then
                If markedPreview IsNot Nothing Then
                    job("marked_file") = Path.GetFileName(markedSource)
                    job("marked_page") = markedPage
                ElseIf Not includePrevious.Checked Then
                    job.Remove("marked_file")
                    job.Remove("marked_page")
                End If
                ' Tavaline vestlussõnum jääb edastamisel tavaliseks; märgitud joonisega on see jooniseküsimus.
                If forwardFrom IsNot Nothing AndAlso forwardFrom.IsPlain AndAlso markedPreview Is Nothing Then
                    job("plain") = True
                Else
                    job.Remove("plain")
                End If
            End If
            If changed <> "" Then job("changes") = changed
            Dim progress As IProgress(Of String) = New Progress(Of String)(Sub(message)
                                                                              If sending AndAlso Not IsDisposed Then statusLabel.Text = message
                                                                          End Sub)
            If group Then
                ' Värske loend: vahepeal eemaldatud konto ei tohi jääda rühma saajaks.
                Dim active = (Await NasShare.SharePeopleAsync()).Select(Function(p) p.Email).ToHashSet(ChatBoard.Addresses)
                selectedRecipients = selectedRecipients.Where(Function(r) active.Contains(r)).ToList()
                If selectedRecipients.Count = 0 Then Throw New IOException("Rühmas pole enam teisi aktiivseid kasutajaid.")
            End If
            ' Muutmata sõnumi kordussaatmine (ühendus katkes) kasutab sama tunnust: NAS ei tee topeltsõnumit.
            Dim signature = String.Join(vbNullChar, {If(group, String.Join(",", selectedRecipients), If(person?.Email, "")), topicId, titleBox.Text,
                body, job.ToJsonString(), If(reuseFrom, ""), String.Join("|", upload.Select(Function(f) NasShare.FileStamp(f)))})
            If signature <> pendingSignature Then
                pendingSignature = signature
                pendingId = NasShare.NewSendId()
            End If
            SentId = Await NasShare.ShareSendAsync(If(person?.Email, ""), ChatBoard.CutBytes(titleBox.Text.Trim(), ChatBoard.TitleByteLimit), body, job, upload,
                suggestionBox.Checked AndAlso Not group, If(replyTo?.Id, ""), reuseFrom, progress, topicId,
                If(group, selectedRecipients, Nothing), forwardFrom IsNot Nothing, pendingId)
            SentAsGroup = group
            SentRecipients = If(group, selectedRecipients.ToList(), If(person Is Nothing, New List(Of String), New List(Of String) From {person.Email}))
            SentTo = If(group, $"Rühmavestlus · {selectedRecipients.Count + 1} osalejat", If(person?.ToString(), channelName))
            Diagnostics.EventInfo(If(drawingQuestion, "Sõnum saadetud", "Painutus edastatud"), SentTo & " · " & titleBox.Text.Trim() & If(suggestionBox.Checked, " · ettepanek", ""))
            DialogResult = DialogResult.OK
            Close()
        Catch ex As Exception When TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException OrElse TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            statusLabel.Text = "Saatmine ebaõnnestus: " & ex.Message
            sendButton.Enabled = True
        Finally
            sending = False
            cancelSend.Enabled = True
            includePrevious.Enabled = True
            recipientButton.Enabled = availablePeople.Count > 0
            UpdateAttachmentActions()
            Cursor = Cursors.Default
        End Try
    End Function
End Class
