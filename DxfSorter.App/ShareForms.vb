Imports System.Drawing
Imports System.IO
Imports System.Net.Http
Imports System.Text.Json.Nodes
Imports System.Threading.Tasks
Imports System.Windows.Forms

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
    Private ReadOnly drawingQuestion As Boolean
    Private ReadOnly topicId As String
    Private ReadOnly preview As String
    Private markedPreview As String
    Private markedSource As String
    Private markedPage As Integer
    Private markedPrevious As Boolean
    Private sending As Boolean
    Private ReadOnly changesBox As New TextBox With {.Multiline = True, .ScrollBars = ScrollBars.Vertical, .Dock = DockStyle.Fill, .Height = 64, .AcceptsReturn = True}
    Public Property SentTo As String = ""
    Public Property SentAsGroup As Boolean

    Public Sub New(title As String, job As JsonObject, files As List(Of String), replyTo As NasShare.ShareMessage, reuseFiles As Boolean,
                   Optional preview As String = Nothing, Optional changes As List(Of String) = Nothing, Optional drawingQuestion As Boolean = False,
                   Optional loadPeople As Boolean = True, Optional topic As NasShare.ShareTopic = Nothing)
        topicId = If(topic?.Id, If(replyTo?.Topic, ""))
        Dim topicName = If(topic?.Name, If(replyTo?.Receiver, ""))
        Me.drawingQuestion = drawingQuestion OrElse topicId <> "" OrElse (replyTo IsNot Nothing AndAlso replyTo.IsDrawing)
        Me.job = If(job Is Nothing, New JsonObject(), DirectCast(job.DeepClone(), JsonObject))
        If Me.drawingQuestion Then Me.job("kind") = "drawing"
        Me.preview = If(preview IsNot Nothing AndAlso File.Exists(preview), preview, Nothing)
        previousFiles = If(reuseFiles, If(files, New List(Of String)).Select(Function(file) Path.GetFileName(file)).ToList(), New List(Of String))
        If Not reuseFiles AndAlso files IsNot Nothing Then addedFiles.AddRange(files)
        Me.replyTo = replyTo
        includePrevious.Visible = Me.drawingQuestion AndAlso reuseFiles
        includePrevious.Checked = reuseFiles
        AppTheme.Initialize(Me)
        Text = If(replyTo IsNot Nothing, "Vasta sõnumile · " & If(topicId = "", replyTo.Sender, topicName),
                  If(topicId <> "", "Uus sõnum · " & topicName, If(Me.drawingQuestion, "Uus sõnum", "Edasta painutus")))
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
        ' 1.13.93 (kasutaja 22.12.2026): jagatud kontol (nt painutaja) valib saatja oma nime; sõnumil on „painutaja · Eger“.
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
        FileDrop.Enable(Me, DrawingAttachmentForm.Extensions, AddressOf AddFiles)
        AppTheme.Apply(Me, showStatus:=False)
        UpdateAttachments()
    End Sub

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
                (includePrevious.Checked AndAlso replyTo IsNot Nothing AndAlso replyTo.Files.Any(Function(file) file.IsPreview))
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
        Using dialog As New OpenFileDialog With {.Filter = DrawingAttachmentForm.Filter, .Multiselect = True, .Title = "Lisa joonised või pildid"}
            If dialog.ShowDialog(Me) = DialogResult.OK Then AddFiles(dialog.FileNames)
        End Using
    End Sub

    Friend Sub AddFiles(paths As String())
        If sending Then Return
        statusLabel.Text = ""
        For Each path In paths
            Dim name = IO.Path.GetFileName(path)
            If IncludedPreviousFiles.Concat(addedFiles).Any(Function(item) String.Equals(IO.Path.GetFileName(item), name, StringComparison.OrdinalIgnoreCase)) Then Continue For
            If FileCount >= FileLimit Then
                statusLabel.Text = $"Failide piir on {FileLimit}. Ülejäänud failide lisamiseks eemalda mõni manus."
                Exit For
            End If
            If String.Equals(name, NasShare.SharePreviewName, StringComparison.OrdinalIgnoreCase) Then
                statusLabel.Text = "Vali manusele teine failinimi kui " & NasShare.SharePreviewName & "."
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
        For Each file In IncludedPreviousFiles
            attachments.Items.Add(file & " (eelmisest sõnumist)")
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
            Dim file = replyTo.Files.First(Function(item) item.FileName = result)
            Dim annotated = If(markedPreview Is Nothing, replyTo.PreviewFor(file), Nothing)
            Await filePreview.ShowFileAsync(name, Function() NasShare.ShareDownloadFileAsync(replyTo, If(annotated, file)),
                                            annotated IsNot Nothing, replyTo.MarkedPage)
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
                Dim remote = replyTo.Files.First(Function(f) f.FileName = source)
                source = Await NasShare.ShareDownloadFileAsync(replyTo, remote)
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
            availablePeople = people.Where(Function(p) Not String.Equals(p.Email, NasAccount.UserKey, StringComparison.OrdinalIgnoreCase)).ToList()
            For Each person In availablePeople
                peopleBox.Items.Add(person)
            Next
            Dim target = If(replyTo Is Nothing, "", If(replyTo.Mine, replyTo.ToEmail, replyTo.FromEmail))
            If replyTo IsNot Nothing Then
                Dim required = If(replyTo.ThreadMembers.Count > 0, replyTo.ThreadMembers, New List(Of String) From {target})
                requiredRecipients = availablePeople.Select(Function(person) person.Email).Intersect(required, StringComparer.OrdinalIgnoreCase).ToList()
                selectedRecipients = requiredRecipients.ToList()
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
        If replyTo IsNot Nothing AndAlso selectedRecipients.Except(requiredRecipients, StringComparer.OrdinalIgnoreCase).Any() Then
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
        Dim names = String.Join(", ", availablePeople.Where(Function(person) selectedRecipients.Contains(person.Email, StringComparer.OrdinalIgnoreCase)).
            Select(Function(person) person.Name))
        groupLabel.Text = names
        groupLabel.AccessibleDescription = names
        If Not group AndAlso selectedRecipients.Count = 1 Then
            peopleBox.SelectedItem = availablePeople.FirstOrDefault(Function(person) String.Equals(person.Email, selectedRecipients(0), StringComparison.OrdinalIgnoreCase))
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
        Dim reuseFrom = If(includePrevious.Checked, replyTo?.Id, Nothing)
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
            End If
            Dim text = questionBox.Text.Trim()
            Dim changed = changesBox.Text.Trim()
            If changed <> "" Then
                text = If(text = "", "", text & Environment.NewLine & Environment.NewLine) & "Muudatused:" & Environment.NewLine & changed
                If job IsNot Nothing Then job("changes") = changed
            End If
            Dim progress As IProgress(Of String) = New Progress(Of String)(Sub(message)
                                                                              If sending AndAlso Not IsDisposed Then statusLabel.Text = message
                                                                          End Sub)
            Await NasShare.ShareSendAsync(If(person?.Email, ""), titleBox.Text.Trim(), text, job, upload,
                suggestionBox.Checked AndAlso Not group, If(replyTo?.Id, ""), reuseFrom, progress, topicId,
                If(group, selectedRecipients, Nothing))
            SentAsGroup = group
            SentTo = If(group, $"Rühmavestlus · {selectedRecipients.Count + 1} osalejat", If(person?.ToString(), Text))
            Diagnostics.EventInfo(If(drawingQuestion, "Sõnum saadetud", "Painutus edastatud"), SentTo & " · " & titleBox.Text.Trim() & If(suggestionBox.Checked, " · ettepanek", ""))
            DialogResult = DialogResult.OK
            Close()
        Catch ex As Exception When TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException OrElse TypeOf ex Is IOException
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

''' <summary>
''' Postkast (1.13.59, kasutaja 21.12.2026: "võiks olla nagu Outlooki meil visuaalselt; arhiveerida, siis kaob eest, aga jääb alles").
''' Vasakul kaustad (Saabunud, Saadetud, Arhiiv) ja sõnumite nimekiri (saatja, aeg, pealkiri, teksti algus; lugemata rasvaselt sinise
''' ribaga), paremal lugemispaan: pealkiri, kellelt → kellele, kaasas olev painutus ja joonis, kogu vestlus. Arhiveeritud sõnum kaob
''' saabunute ja saadetute alt ega loe uute hulka, aga jääb NAS-i (Arhiiv → Taasta). Administraatoril režiim "Parandusettepanekud".
''' </summary>
Friend NotInheritable Class ShareInboxForm
    Inherits Form

    Private Enum Folder
        Inbox
        Sent
        Archive
    End Enum

    ' Vasaku veeru rida: jaotis, kanal või vahepealkiri (Tag nagu varem puu sõlmel).
    Private NotInheritable Class NavigationItem
        Public Property Text As String = ""
        Public Property Tag As Object
        Public Property Level As Integer
        Public Overrides Function ToString() As String
            Return Text
        End Function
    End Class

    Private ReadOnly inboxButton As New Button With {.Text = "Saabunud", .AutoSize = True, .Tag = "workspace-tab"}
    Private ReadOnly sentButton As New Button With {.Text = "Saadetud", .AutoSize = True, .Tag = "workspace-tab"}
    Private ReadOnly archiveFolderButton As New Button With {.Text = "Arhiiv", .AutoSize = True, .Tag = "workspace-tab"}
    Private ReadOnly openButton As New Button With {.Text = "Ava programmis", .AutoSize = True, .Tag = "primary", .Enabled = False}
    ' 1.13.61 (kasutaja: "kui klikin kirjale, näen kirja sisu ja pilti, tööriistu, probleemi ja nuppu ava programmis"):
    ' lugemispaanis detaili pilt (eelvaade.png) ja kõrval otsus, põhjus, tööriistad, painutus ning suur nupp "Ava programmis".
    Private ReadOnly previewBox As New PictureBox With {.Dock = DockStyle.Fill, .SizeMode = PictureBoxSizeMode.Zoom, .BorderStyle = BorderStyle.FixedSingle, .Margin = New Padding(0, 0, 12, 0)}
    Private ReadOnly noPreviewLabel As New Label With {.Dock = DockStyle.Fill, .TextAlign = ContentAlignment.MiddleCenter, .Tag = "muted", .Text = "Pilti ei ole kaasas."}
    Private ReadOnly verdictLabel As New Label With {.AutoSize = True, .MaximumSize = New Size(420, 0), .Margin = New Padding(0, 0, 0, 4)}
    Private ReadOnly reasonLabel As New Label With {.AutoSize = True, .MaximumSize = New Size(420, 0), .Margin = New Padding(0, 0, 0, 8)}
    Private ReadOnly toolsLabel As New Label With {.AutoSize = True, .MaximumSize = New Size(420, 0), .Margin = New Padding(0, 0, 0, 8), .Tag = "muted"}
    Private ReadOnly newButton As New Button With {.Text = "Uus sõnum…", .AutoSize = True, .Tag = "primary"}
    Private ReadOnly fileButton As New Button With {.Text = "Manused", .AutoSize = True, .Visible = False}
    Private ReadOnly searchBox As New TextBox With {.Dock = DockStyle.Top, .PlaceholderText = "Otsi sõnumit või manust", .AccessibleName = "Otsi postkastist"}
    Private ReadOnly detailRow As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 2, .RowCount = 1, .Margin = New Padding(0, 0, 0, 10)}
    Private ReadOnly drawingPreview As New DrawingAttachmentPreview With {.Visible = False}
    Private ReadOnly receivedFiles As New ListBox With {.Dock = DockStyle.Fill, .IntegralHeight = False, .HorizontalScrollbar = True,
        .AccessibleName = "Sõnumi manused"}
    Private ReadOnly openAttachment As New Button With {.Text = "Ava originaal…", .Tag = "compact", .AutoSize = True}
    Private ReadOnly fileList As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 3,
        .Padding = New Padding(8, 0, 0, 0), .Visible = False}
    ' 1.13.92 (kasutaja 22.12.2026 pildiga "siin osas midagi väga katki"): vasak veerg oli TreeView, mille read olid Windowsis
    ' madalamad kui joonistatud rida, nii et iga rida kattis eelmise teksti. Omajoonistatud ListBox hoiab reakõrgust.
    Private ReadOnly navigation As New ListBox With {.Dock = DockStyle.Fill, .DrawMode = DrawMode.OwnerDrawFixed, .BorderStyle = BorderStyle.None,
        .IntegralHeight = False, .AccessibleName = "Vestluste kanalid"}
    Private lastNavigation As NavigationItem
    Private ReadOnly refreshTimer As New Timer With {.Interval = 12000}
    Private visibleTopics As New List(Of NasShare.ShareTopic)
    Private currentTopic As NasShare.ShareTopic
    Private showingDrawings As Boolean
    Private showingGroups As Boolean
    Private ReadOnly getPreviewPath As Func(Of NasShare.ShareMessage, NasShare.ShareFile, Task(Of String))
    Private ReadOnly drawingFiles As New List(Of (Message As NasShare.ShareMessage, File As NasShare.ShareFile))
    Private rebuildingTopics As Boolean
    Private ReadOnly previewFiles As New Dictionary(Of String, String)
    Private ReadOnly messageButtons As New FlowLayoutPanel With {.Dock = DockStyle.Top, .AutoSize = True, .WrapContents = True, .Padding = New Padding(18, 10, 12, 4), .Visible = False}
    Private ReadOnly replyButton As New Button With {.Text = "Vasta…", .AutoSize = True, .Enabled = False}
    Private ReadOnly archiveButton As New Button With {.Text = "Arhiveeri", .AutoSize = True, .Enabled = False}
    Private ReadOnly deleteButton As New Button With {.Text = "Kustuta", .AutoSize = True, .Tag = "danger", .Enabled = False}
    Private ReadOnly doneButton As New Button With {.Text = "Märgi tehtuks…", .AutoSize = True, .Enabled = False}
    Private ReadOnly refreshButton As New Button With {.Text = "Uuenda", .AutoSize = True}
    Private ReadOnly statusLabel As New Label With {.AutoSize = True, .Margin = New Padding(12, 10, 0, 0), .Tag = "muted"}
    Private ReadOnly list As New ListBox With {.Dock = DockStyle.Fill, .DrawMode = DrawMode.OwnerDrawFixed, .BorderStyle = BorderStyle.None, .IntegralHeight = False}
    Private ReadOnly titleLabel As New Label With {.AutoSize = True, .MaximumSize = New Size(900, 0), .Margin = New Padding(0, 0, 0, 4)}
    Private ReadOnly metaLabel As New Label With {.AutoSize = True, .MaximumSize = New Size(900, 0), .Tag = "muted", .Margin = New Padding(0, 0, 0, 8)}
    Private ReadOnly bendLabel As New Label With {.AutoSize = True, .MaximumSize = New Size(420, 0), .Padding = New Padding(10, 8, 10, 8), .Margin = New Padding(0, 0, 0, 6)}
    Private ReadOnly thread As New RichTextBox With {.Dock = DockStyle.Fill, .ReadOnly = True, .BorderStyle = BorderStyle.None, .DetectUrls = False}
    Private ReadOnly emptyLabel As New Label With {.Dock = DockStyle.Fill, .TextAlign = ContentAlignment.MiddleCenter, .Tag = "muted", .Text = "Vali vasakult sõnum."}
    Private ReadOnly readingPane As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 5, .Padding = New Padding(22, 16, 18, 12)}
    Private ReadOnly suggestionsOnly As Boolean
    Private ReadOnly fullMessages As New Dictionary(Of String, NasShare.ShareMessage)
    Private ReadOnly paneBack As Color = If(AppTheme.Dark, Color.FromArgb(31, 39, 50), Color.White)
    Private ReadOnly paneText As Color = If(AppTheme.Dark, Color.FromArgb(228, 236, 244), Color.FromArgb(19, 38, 57))
    Private ReadOnly listSelected As Color = If(AppTheme.Dark, Color.FromArgb(0, 84, 104), Color.FromArgb(214, 234, 248))
    Private ReadOnly unreadBar As Color = Color.FromArgb(0, 120, 212)
    Private ReadOnly lineColor As Color = If(AppTheme.Dark, Color.FromArgb(64, 78, 96), Color.FromArgb(225, 231, 238))
    Private ReadOnly bendBack As Color = If(AppTheme.Dark, Color.FromArgb(43, 53, 67), Color.FromArgb(240, 246, 252))
    Private allMessages As New List(Of NasShare.ShareMessage)
    Private listed As New List(Of NasShare.ShareMessage)
    Private folderShown As Folder = Folder.Inbox
    Private loading As Boolean
    Private showToken As Integer

    ''' <summary>Pärast sulgemist: sõnum, mille kasutaja valis "Ava Painutuses" (MainForm avab selle); muidu Nothing.</summary>
    Public Property OpenRequest As NasShare.ShareMessage

    Public Sub New(suggestions As Boolean, Optional fetchOnLoad As Boolean = True,
                   Optional previewPath As Func(Of NasShare.ShareMessage, NasShare.ShareFile, Task(Of String)) = Nothing)
        getPreviewPath = If(previewPath, AddressOf NasShare.ShareDownloadFileAsync)
        suggestionsOnly = suggestions
        AppTheme.Initialize(Me)
        Text = If(suggestions, "Parandusettepanekud", "Vestlused")
        Size = New Size(1330, 810) : MinimumSize = New Size(980, 560)
        StartPosition = FormStartPosition.CenterParent

        Dim bar As New FlowLayoutPanel With {.Dock = DockStyle.Top, .AutoSize = True, .Padding = New Padding(12, 10, 12, 8), .WrapContents = True}
        If Not suggestions Then
            newButton.Text = "Uus sõnum…"
            bar.Controls.AddRange(New Control() {newButton, inboxButton, sentButton, archiveFolderButton, refreshButton, statusLabel})
            ' 1.13.86: valitud sõnumi nupud on sõnumi kohal, mitte ülemisel ribal; ilma sõnumita neid ei näidata.
            messageButtons.Controls.AddRange(New Control() {replyButton, openButton, archiveButton, deleteButton})
        Else
            bar.Controls.AddRange(New Control() {refreshButton, statusLabel})
            messageButtons.Controls.AddRange(New Control() {openButton, doneButton})
        End If

        titleLabel.Font = New Font(Font.FontFamily, Font.Size * 1.45F, FontStyle.Bold)
        list.Font = Font
        list.ItemHeight = CInt(Math.Ceiling(Font.Height * 3.6))
        thread.Font = New Font(Font.FontFamily, Font.Size * 1.05F)
        readingPane.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        readingPane.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        readingPane.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        readingPane.RowStyles.Add(New RowStyle(SizeType.Percent, 33))
        readingPane.RowStyles.Add(New RowStyle(SizeType.Percent, 67))
        readingPane.Controls.Add(titleLabel, 0, 0)
        readingPane.Controls.Add(metaLabel, 0, 1)
        Dim messageActions As New FlowLayoutPanel With {.AutoSize = True, .Dock = DockStyle.Fill, .Margin = Padding.Empty}
        messageActions.Controls.AddRange({stateRow, fileButton})
        readingPane.Controls.Add(messageActions, 0, 2)
        detailRow.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 62))
        detailRow.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 38))
        Dim pictureHost As New Panel With {.Dock = DockStyle.Fill, .Margin = Padding.Empty}
        pictureHost.Controls.Add(previewBox)
        pictureHost.Controls.Add(noPreviewLabel)
        pictureHost.Controls.Add(drawingPreview)
        detailRow.Controls.Add(pictureHost, 0, 0)
        Dim info As New FlowLayoutPanel With {.Dock = DockStyle.Fill, .FlowDirection = FlowDirection.TopDown, .WrapContents = False, .AutoScroll = True}
        SetUpStateButtons()
        fileList.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        fileList.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        fileList.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        fileList.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        fileList.Controls.Add(New Label With {.Text = "Vestluse manused", .AutoSize = True}, 0, 0)
        fileList.Controls.Add(receivedFiles, 0, 1)
        fileList.Controls.Add(openAttachment, 0, 2)
        info.Controls.AddRange(New Control() {verdictLabel, reasonLabel, toolsLabel, bendLabel})
        stateRow.Visible = Not suggestions
        ' Infoveeru tekstid murduvad veeru laiuses (enne lõigati ära).
        AddHandler info.Resize, Sub()
                                    Dim width = Math.Max(120, info.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 8)
                                    For Each label In {verdictLabel, reasonLabel, toolsLabel, bendLabel}
                                        label.MaximumSize = New Size(width, 0)
                                    Next
                                End Sub
        Dim infoHost As New Panel With {.Dock = DockStyle.Fill, .Margin = Padding.Empty}
        infoHost.Controls.Add(info)
        infoHost.Controls.Add(fileList)
        AddHandler fileList.VisibleChanged, Sub() info.Visible = Not fileList.Visible
        detailRow.Controls.Add(infoHost, 1, 0)
        readingPane.Controls.Add(detailRow, 0, 3)
        readingPane.Controls.Add(thread, 0, 4)
        verdictLabel.Font = New Font(Font.FontFamily, Font.Size * 1.15F, FontStyle.Bold)
        AddHandler previewBox.DoubleClick, Sub() ShowPreviewLarge()
        readingPane.Visible = False

        Dim split As New SplitContainer With {.Dock = DockStyle.Fill, .Orientation = Orientation.Vertical, .FixedPanel = FixedPanel.Panel1}
        Dim searchHost As New Panel With {.Dock = DockStyle.Top, .Padding = New Padding(10, 8, 10, 8), .Height = searchBox.PreferredHeight + 18}
        searchHost.Controls.Add(searchBox)
        AddHandler searchBox.SizeChanged, Sub() searchHost.Height = searchBox.Height + 18
        split.Panel1.Controls.Add(list)
        split.Panel1.Controls.Add(searchHost)
        split.Panel2.Controls.Add(readingPane)
        split.Panel2.Controls.Add(emptyLabel)
        split.Panel2.Controls.Add(messageButtons)
        Controls.Add(split)
        If Not suggestions Then
            Dim sidebar As New Panel With {.Dock = DockStyle.Left, .Width = LogicalToDeviceUnits(225), .Padding = New Padding(8), .Tag = "card"}
            sidebar.Controls.Add(navigation)
            AddHandler navigation.DrawItem, AddressOf DrawTopic
            Controls.Add(sidebar)
            AddHandler navigation.SelectedIndexChanged, Sub() SelectTopic(TryCast(navigation.SelectedItem, NavigationItem))
            RebuildTopics()
        End If
        Controls.Add(bar)
        AddHandler Shown, Sub()
                              ' 1.13.86: laius arvestab ekraani suurendust (150% juures jäi loend kitsaks ja tekst lõigati ära).
                              split.SplitterDistance = Math.Min(LogicalToDeviceUnits(380), Math.Max(LogicalToDeviceUnits(240), CInt(split.Width * 0.36)))
                          End Sub
        AddHandler readingPane.Resize, Sub()
                                          Dim width = Math.Max(160, readingPane.ClientSize.Width - readingPane.Padding.Horizontal)
                                          titleLabel.MaximumSize = New Size(width, 0)
                                          metaLabel.MaximumSize = New Size(width, 0)
                                          stateRow.MaximumSize = New Size(width, 0)
                                      End Sub

        If fetchOnLoad Then
            AddHandler Load, Async Sub() Await LoadMessagesAsync()
            AddHandler Shown, Sub() refreshTimer.Start()
            AddHandler refreshTimer.Tick, Async Sub() Await LoadMessagesAsync(silent:=True)
        End If
        AddHandler Disposed, Sub() refreshTimer.Dispose()
        AddHandler receivedFiles.SelectedIndexChanged, Async Sub() Await ShowReceivedPreviewAsync()
        AddHandler receivedFiles.DoubleClick, Async Sub() Await OpenReceivedOriginalAsync()
        AddHandler openAttachment.Click, Async Sub() Await OpenReceivedOriginalAsync()
        AddHandler newButton.Click, Async Sub() Await ComposeAsync(Array.Empty(Of String)())
        AddHandler fileButton.Click, Sub() ShowAttachments(fileButton)
        AddHandler searchBox.TextChanged, Sub() ShowFolder(folderShown, CurrentMessage()?.Id)
        If Not suggestions Then
            FileDrop.Enable(Me, DrawingAttachmentForm.Extensions,
                Async Sub(paths)
                    Await ComposeAsync(paths)
                End Sub)
        End If
        AddHandler refreshButton.Click, Async Sub() Await LoadMessagesAsync()
        AddHandler inboxButton.Click, Sub() ShowFolder(Folder.Inbox)
        AddHandler sentButton.Click, Sub() ShowFolder(Folder.Sent)
        AddHandler archiveFolderButton.Click, Sub() ShowFolder(Folder.Archive)
        AddHandler list.DrawItem, AddressOf DrawMessage
        AddHandler list.SelectedIndexChanged, Async Sub() Await ShowSelectedAsync()
        AddHandler list.DoubleClick, Sub() OpenSelected()
        AddHandler list.Resize, Sub() list.Invalidate()
        AddHandler openButton.Click, Sub() OpenSelected()
        AddHandler replyButton.Click, Async Sub() Await ReplySelectedAsync()
        AddHandler archiveButton.Click, Async Sub() Await ArchiveSelectedAsync()
        AddHandler deleteButton.Click, Async Sub() Await DeleteSelectedAsync()
        AddHandler doneButton.Click, Async Sub() Await MarkDoneAsync()
        AppTheme.Apply(Me, showStatus:=False)
        ' Lugemispaan ja nimekiri valgel (tumedas vaates tumedal) taustal nagu meiliprogrammis.
        list.BackColor = paneBack : readingPane.BackColor = paneBack : thread.BackColor = paneBack : emptyLabel.BackColor = paneBack
        navigation.BackColor = paneBack
        navigation.ForeColor = paneText
        navigation.ItemHeight = Math.Min(255, Math.Max(Font.Height + 12, LogicalToDeviceUnits(32)))
        messageButtons.BackColor = paneBack : split.Panel1.BackColor = paneBack
        split.Panel2.BackColor = paneBack
        titleLabel.ForeColor = paneText : thread.ForeColor = paneText
        bendLabel.BackColor = bendBack : bendLabel.ForeColor = paneText
        detailRow.BackColor = paneBack : previewBox.BackColor = paneBack : noPreviewLabel.BackColor = paneBack
        verdictLabel.ForeColor = paneText : reasonLabel.ForeColor = paneText
    End Sub

    Friend Shared Async Function CheckDiscussionAsync(owner As Form, input As String, outputFolder As String) As Task
        Dim markedPath = Path.Combine(outputFolder, "joonise-margistus.png")
        Using dialog As New ShareInboxForm(suggestions:=False, fetchOnLoad:=False,
                                          previewPath:=Function(message, file) Task.FromResult(If(file.IsPreview, markedPath, input)))
            Dim channel As New NasShare.ShareTopic With {.Id = "production", .Name = "Tootmine"}
            Dim drawings As New NasShare.ShareTopic With {.Id = "drawings", .Name = "Joonised ja mõõdud", .Parent = channel.Id}
            dialog.visibleTopics = New List(Of NasShare.ShareTopic) From {channel, drawings,
                New NasShare.ShareTopic With {.Id = "general", .Name = "Üldine"}}
            dialog.currentTopic = drawings
            Dim question As New NasShare.ShareMessage With {.Id = "question", .Thread = "question", .Title = "Ava kaugus servast",
                .FromName = "Näidisoperaator", .ToName = drawings.Name, .Topic = drawings.Id, .Sent = DateTime.Now,
                .Question = "Palun vaata märgitud ava. Kas jääb vähemalt 12 mm servast?", .IsDrawing = True, .IsRead = True,
                .Job = New JsonObject From {{"marked_file", "Kinnitusplaat.dxf"}, {"marked_page", 1}}}
            question.Files.Add(New NasShare.ShareFile With {.Index = 0, .FileName = "Võrdlusjoonis.dxf"})
            question.Files.Add(New NasShare.ShareFile With {.Index = 1, .FileName = "Kinnitusplaat.dxf"})
            question.Files.Add(New NasShare.ShareFile With {.Index = 2, .FileName = NasShare.SharePreviewName})
            If question.PreviewFor(question.Files(0)) IsNot Nothing OrElse question.PreviewFor(question.Files(1)) IsNot question.Files(2) Then
                Throw New InvalidOperationException("Märgitud eelvaade tuleb siduda õige joonisega.")
            End If
            dialog.allMessages.Add(question)
            dialog.fullMessages(question.Id) = question
            Dim reply As New NasShare.ShareMessage With {.Id = "reply", .Thread = question.Id, .Title = question.Title,
                .FromName = "Näidisprojektijuht", .ToName = drawings.Name, .Topic = drawings.Id, .Sent = question.Sent.AddMinutes(2),
                .Question = "Vaatan joonise üle.", .IsDrawing = True, .IsRead = True}
            dialog.allMessages.Add(reply)
            dialog.fullMessages(reply.Id) = reply
            dialog.RebuildTopics()
            dialog.Show(owner)
            dialog.ShowFolder(Folder.Inbox)
            Await dialog.ShowReceivedPreviewAsync()
            If Not dialog.drawingPreview.HasImage OrElse dialog.noPreviewLabel.Visible OrElse dialog.receivedFiles.SelectedIndex <> 1 Then
                Throw New InvalidOperationException("Vestluse avamisel ei kuvatud varasemat märgitud joonist.")
            End If
            dialog.receivedFiles.SelectedIndex = 0
            Await dialog.ShowReceivedPreviewAsync()
            If Not dialog.drawingPreview.HasImage Then Throw New InvalidOperationException("Teise manuse valimisel ei kuvatud originaaljoonist.")
            dialog.receivedFiles.SelectedIndex = 1
            Await dialog.ShowReceivedPreviewAsync()
            Using preview As New Bitmap(dialog.Width, dialog.Height)
                dialog.DrawToBitmap(preview, New Rectangle(Point.Empty, dialog.Size))
                preview.Save(Path.Combine(outputFolder, "vestlused.png"), Imaging.ImageFormat.Png)
            End Using
        End Using
    End Function

    Private Function CurrentMessage() As NasShare.ShareMessage
        Dim index = list.SelectedIndex
        If index < 0 OrElse index >= listed.Count Then Return Nothing
        Return listed(index)
    End Function

    Private Async Function LoadMessagesAsync(Optional silent As Boolean = False) As Task
        If loading Then Return
        loading = True
        If Not silent Then statusLabel.Text = "Laadin…"
        Dim keepId = CurrentMessage()?.Id
        Try
            Dim messages As List(Of NasShare.ShareMessage)
            Dim topicsChanged As Boolean
            If suggestionsOnly Then
                messages = Await NasShare.ShareSuggestionsAsync()
            Else
                Dim topics = Await NasShare.ShareTopicsAsync()
                Dim inbox = Await NasShare.ShareListAsync()
                If IsDisposed Then Return
                messages = inbox.Messages
                topicsChanged = Not topics.Select(Function(topic) (topic.Id, topic.Name, topic.Parent, topic.Closed)).
                    SequenceEqual(visibleTopics.Select(Function(topic) (topic.Id, topic.Name, topic.Parent, topic.Closed)))
                If topicsChanged Then visibleTopics = topics
            End If
            If IsDisposed Then Return
            statusLabel.Text = ""
            Dim staleIds = fullMessages.Keys.Except(messages.Select(Function(message) message.Id)).ToList()
            For Each stale In staleIds
                fullMessages.Remove(stale)
            Next
            If silent AndAlso Not topicsChanged AndAlso messages.Select(Function(message) (message.Id, message.State, message.IsRead, message.Archived)).
                SequenceEqual(allMessages.Select(Function(message) (message.Id, message.State, message.IsRead, message.Archived))) Then Return
            allMessages = messages
            If Not suggestionsOnly Then RebuildTopics()
            ShowFolder(folderShown, keepId)
        Catch ex As Exception When TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException
            If Not IsDisposed Then statusLabel.Text = "NAS ei vastanud: " & ex.Message
        Finally
            loading = False
        End Try
    End Function

    Private Sub RebuildTopics()
        Dim chosen = currentTopic?.Id
        Dim selected As NavigationItem = Nothing
        rebuildingTopics = True
        navigation.BeginUpdate()
        navigation.Items.Clear()
        Dim direct = AddNavigation("Otsesõnumid", Nothing, 0)
        Dim groups = AddNavigation("Rühmavestlused", "groups", 0)
        Dim drawings = AddNavigation("Jooniste küsimused", "drawings", 0)
        AddNavigation("Kanalid", "heading", 0)
        For Each topic In visibleTopics.Where(Function(item) item.Parent = "").OrderBy(Function(item) item.Name)
            Dim node = AddNavigation(topic.ToString(), topic, 1)
            If topic.Id = chosen Then selected = node
            For Each child In visibleTopics.Where(Function(item) item.Parent = topic.Id).OrderBy(Function(item) item.Name)
                Dim childNode = AddNavigation(child.ToString(), child, 2)
                If child.Id = chosen Then selected = childNode
            Next
        Next
        navigation.SelectedItem = If(selected, If(showingDrawings, drawings, If(showingGroups, groups, direct)))
        lastNavigation = TryCast(navigation.SelectedItem, NavigationItem)
        navigation.EndUpdate()
        rebuildingTopics = False
        currentTopic = TryCast(selected?.Tag, NasShare.ShareTopic)
    End Sub

    Private Function AddNavigation(text As String, tag As Object, level As Integer) As NavigationItem
        Dim item As New NavigationItem With {.Text = text, .Tag = tag, .Level = level}
        navigation.Items.Add(item)
        Return item
    End Function

    ' Valib rea sildi järgi (nt "groups" pärast rühmasõnumi saatmist).
    Private Sub SelectNavigation(tag As String)
        For Each item As NavigationItem In navigation.Items
            If tag.Equals(TryCast(item.Tag, String)) Then
                navigation.SelectedItem = item
                Return
            End If
        Next
    End Sub

    ' Lugemata sõnumite arv kanali või jaotise kohta.
    Private Function UnreadIn(node As NavigationItem) As Integer
        Dim topic = TryCast(node.Tag, NasShare.ShareTopic), tab = TryCast(node.Tag, String)
        If tab = "heading" Then Return 0
        Return allMessages.Where(Function(m) Not m.Mine AndAlso Not m.IsRead AndAlso Not m.Archived AndAlso m.Topic = If(topic?.Id, "") AndAlso
            (topic IsNot Nothing OrElse If(tab = "drawings", m.IsDrawing, m.IsGroup = (tab = "groups")))).Count()
    End Function

    ' 1.13.86: jaotised kõrgemate ridadena, valitu ümara taustaga, lugemata arv sinise sildina; Kanalid on hall vahepealkiri.
    Private Sub DrawTopic(sender As Object, e As DrawItemEventArgs)
        If e.Index < 0 OrElse e.Index >= navigation.Items.Count Then Return
        Dim node = DirectCast(navigation.Items(e.Index), NavigationItem)
        Dim g = e.Graphics
        Dim row = e.Bounds
        Using back As New SolidBrush(paneBack)
            g.FillRectangle(back, row)
        End Using
        Dim heading = "heading".Equals(TryCast(node.Tag, String))
        Dim selected = (e.State And DrawItemState.Selected) = DrawItemState.Selected AndAlso Not heading
        Dim unread = UnreadIn(node)
        g.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias
        If selected Then
            Using back As New SolidBrush(listSelected), shape = RoundedBox(New Rectangle(2, row.Top + 1, Math.Max(4, row.Width - 5), row.Height - 3), 6)
                g.FillPath(back, shape)
            End Using
        End If
        Dim right = row.Right - 10
        Using bold As New Font(navigation.Font, FontStyle.Bold)
            If unread > 0 Then
                Dim size = TextRenderer.MeasureText(g, unread.ToString(), bold)
                Dim box As New Rectangle(right - size.Width - 6, row.Top + (row.Height - size.Height - 2) \ 2, size.Width + 6, size.Height + 2)
                Using fill As New SolidBrush(unreadBar), shape = RoundedBox(box, box.Height \ 2)
                    g.FillPath(fill, shape)
                End Using
                TextRenderer.DrawText(g, unread.ToString(), bold, box, Color.White, TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter)
                right = box.Left - 6
            End If
            Dim left = 12 + node.Level * LogicalToDeviceUnits(12)
            TextRenderer.DrawText(g, node.Text, If(selected OrElse unread > 0, bold, navigation.Font), New Rectangle(left, row.Top, Math.Max(10, right - left), row.Height),
                                  If(heading, AppTheme.MutedText, paneText), TextFormatFlags.VerticalCenter Or TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix)
        End Using
        g.SmoothingMode = Drawing2D.SmoothingMode.Default
    End Sub

    Private Sub SelectTopic(node As NavigationItem)
        If rebuildingTopics OrElse node Is Nothing Then Return
        Dim tab = TryCast(node.Tag, String)
        If tab = "heading" Then
            ' Vahepealkirja ei valita: valik läheb tagasi.
            rebuildingTopics = True
            navigation.SelectedItem = lastNavigation
            rebuildingTopics = False
            Return
        End If
        lastNavigation = node
        currentTopic = TryCast(node.Tag, NasShare.ShareTopic)
        showingDrawings = tab = "drawings"
        showingGroups = tab = "groups"
        ShowFolder(Folder.Inbox)
    End Sub

    Private Sub ShowFolder(target As Folder, Optional keepId As String = Nothing)
        folderShown = target
        If suggestionsOnly Then
            listed = allMessages.OrderBy(Function(m) m.Done).ThenByDescending(Function(m) m.Sent).ToList()
        ElseIf currentTopic IsNot Nothing Then
            listed = allMessages.Where(Function(m) m.Topic = currentTopic.Id AndAlso m.Archived = (target = Folder.Archive)).
                OrderByDescending(Function(m) m.Sent).ToList()
        Else
            listed = allMessages.Where(Function(m) m.Topic = "" AndAlso
                If(showingDrawings, m.IsDrawing, showingGroups = m.IsGroup) AndAlso
                If(target = Folder.Archive, m.Archived, Not m.Archived AndAlso (showingGroups OrElse m.Mine = (target = Folder.Sent)))).
                OrderByDescending(Function(m) m.Sent).ToList()
        End If
        newButton.Text = If(showingDrawings, "Küsi joonise kohta…", "Uus sõnum…")
        newButton.Enabled = currentTopic Is Nothing OrElse Not currentTopic.Closed
        sentButton.Visible = Not suggestionsOnly AndAlso currentTopic Is Nothing AndAlso Not showingGroups
        inboxButton.Text = If(currentTopic Is Nothing AndAlso Not showingGroups, "Saabunud", "Arutelud")
        Dim section = allMessages.Where(Function(m) m.Topic = If(currentTopic?.Id, "") AndAlso
            (currentTopic IsNot Nothing OrElse If(showingDrawings, m.IsDrawing, showingGroups = m.IsGroup)))
        Dim unread = section.Where(Function(m) Not m.Mine AndAlso Not m.IsRead AndAlso Not m.Archived).Count()
        inboxButton.Text &= If(unread > 0, " (" & unread.ToString() & ")", "")
        sentButton.Text = "Saadetud"
        Dim archived = section.Where(Function(m) m.Archived).Count()
        archiveFolderButton.Text = "Arhiiv" & If(archived > 0, $" ({archived})", "")
        AppTheme.Highlight(inboxButton, target = Folder.Inbox)
        AppTheme.Highlight(sentButton, target = Folder.Sent)
        AppTheme.Highlight(archiveFolderButton, target = Folder.Archive)
        archiveButton.Text = If(target = Folder.Archive, "Taasta", "Arhiveeri")
        Dim query = searchBox.Text.Trim()
        If query <> "" Then
            listed = listed.Where(Function(m) m.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase) OrElse
                m.Sender.Contains(query, StringComparison.CurrentCultureIgnoreCase) OrElse
                m.Receiver.Contains(query, StringComparison.CurrentCultureIgnoreCase) OrElse
                m.Question.Contains(query, StringComparison.CurrentCultureIgnoreCase) OrElse
                m.Files.Any(Function(f) f.FileName.Contains(query, StringComparison.CurrentCultureIgnoreCase))).ToList()
        End If
        If currentTopic IsNot Nothing OrElse showingGroups Then
            listed = listed.GroupBy(Function(message) If(message.Thread = "", message.Id, message.Thread)).
                Select(Function(group) group.First()).ToList()
        End If
        list.BeginUpdate()
        list.Items.Clear()
        For Each message In listed
            list.Items.Add(message.Id)
        Next
        list.EndUpdate()
        Dim keep = If(keepId Is Nothing, -1, listed.FindIndex(Function(m) m.Id = keepId))
        If keep >= 0 Then
            list.SelectedIndex = keep
        ElseIf listed.Count > 0 Then
            list.SelectedIndex = 0
        Else
            ShowNothing()
        End If
        If listed.Count = 0 Then
            emptyLabel.Text = If(query <> "", "Otsingule vastavaid sõnumeid ei leitud.",
                If(suggestionsOnly, "Ettepanekuid ei ole.",
                   If(target = Folder.Archive, "Arhiiv on tühi.", If(target = Folder.Sent, "Saadetud sõnumeid ei ole.", "Postkast on tühi."))))
        End If
    End Sub

    Private Sub ShowNothing()
        showToken += 1
        ClearReceivedFiles()
        readingPane.Visible = False
        messageButtons.Visible = False
        emptyLabel.Visible = True
        emptyLabel.Text = "Vali vasakult sõnum."
        For Each button In {openButton, replyButton, archiveButton, deleteButton, doneButton}
            button.Enabled = False
        Next
    End Sub

    ' Nimekirja rida: saatja (või saaja) ja aeg, pealkiri, teksti algus; lugemata sinise ribaga ja rasvaselt.
    Private Sub DrawMessage(sender As Object, e As DrawItemEventArgs)
        If e.Index < 0 OrElse e.Index >= listed.Count Then Return
        Dim message = listed(e.Index)
        Dim g = e.Graphics
        Dim selected = (e.State And DrawItemState.Selected) = DrawItemState.Selected
        Dim unread = Not message.Mine AndAlso Not message.IsRead AndAlso Not suggestionsOnly
        ' 1.13.77 (kasutaja 22.12.2026: "et oleks silmaga näha"): lugemata kiri sinaka taustaga, saatja ring algustähtedega,
        ' olek ümara sildina.
        Dim back = If(selected, listSelected, If(unread, Blend(paneBack, unreadBar, 0.1), paneBack))
        Using brush As New SolidBrush(back)
            g.FillRectangle(brush, e.Bounds)
        End Using
        If unread Then
            Using bar As New SolidBrush(unreadBar)
                g.FillRectangle(bar, e.Bounds.Left, e.Bounds.Top + 4, 4, e.Bounds.Height - 8)
            End Using
        End If
        Dim lineHeight = list.Font.Height
        Dim who = If(message.Mine AndAlso Not suggestionsOnly AndAlso message.Topic = "", "Kellele: " & message.Receiver, message.Sender)
        Dim circle = Math.Min(LogicalToDeviceUnits(36), e.Bounds.Height - 16)
        Dim circleBox As New Rectangle(e.Bounds.Left + 12, e.Bounds.Top + 8, circle, circle)
        Dim person = If(message.Mine AndAlso Not suggestionsOnly AndAlso message.Topic = "", message.Receiver, message.Sender)
        g.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias
        Using face As New SolidBrush(PersonColor(person))
            g.FillEllipse(face, circleBox)
        End Using
        g.SmoothingMode = Drawing2D.SmoothingMode.Default
        Using initialsFont As New Font(list.Font.FontFamily, list.Font.Size * 0.9F, FontStyle.Bold)
            TextRenderer.DrawText(g, Initials(person), initialsFont, circleBox, Color.White,
                                  TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter Or TextFormatFlags.NoPrefix)
        End Using
        Dim left = circleBox.Right + 10, right = e.Bounds.Right - 10
        Dim time = If(message.Sent.Date = Date.Today, message.Sent.ToString("HH:mm"), message.Sent.ToString(If(message.Sent.Year = Date.Today.Year, "dd.MM", "dd.MM.yyyy")))
        Using bold As New Font(list.Font, FontStyle.Bold)
            Dim timeSize = TextRenderer.MeasureText(g, time, list.Font)
            TextRenderer.DrawText(g, who, If(unread, bold, list.Font), New Rectangle(left, e.Bounds.Top + 6, right - left - timeSize.Width - 8, lineHeight),
                                  paneText, TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix)
            TextRenderer.DrawText(g, time, list.Font, New Rectangle(right - timeSize.Width, e.Bounds.Top + 6, timeSize.Width, lineHeight),
                                  If(unread, unreadBar, AppTheme.MutedText), TextFormatFlags.NoPrefix)
            Dim title = If(message.Title = "", "(pealkirjata)", message.Title) & If(message.Files.Any(Function(f) Not f.IsPreview), "  📎", "") &
                If(message.Suggestion, If(message.Done, "  ✓ ettepanek tehtud", "  ★ parandusettepanek"), "")
            TextRenderer.DrawText(g, title, If(unread, bold, list.Font), New Rectangle(left, e.Bounds.Top + 6 + lineHeight, right - left, lineHeight),
                                  If(unread, unreadBar, paneText), TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix)
        End Using
        ' Olek (ootel / pooleli / lahendatud) värvilise sildina kolmanda rea paremas servas, vasakul värviline riba.
        Dim chip = StateName(message.State)
        Dim chipSize = TextRenderer.MeasureText(g, chip, list.Font)
        Dim chipBox As New Rectangle(right - chipSize.Width - 10, e.Bounds.Top + 4 + 2 * lineHeight, chipSize.Width + 10, lineHeight + 2)
        Using chipBrush As New SolidBrush(StateColor(message.State)), chipPath = RoundedBox(chipBox, chipBox.Height \ 2)
            g.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias
            g.FillPath(chipBrush, chipPath)
            g.SmoothingMode = Drawing2D.SmoothingMode.Default
            If Not unread AndAlso Not suggestionsOnly Then g.FillRectangle(chipBrush, e.Bounds.Left, e.Bounds.Top + 4, 4, e.Bounds.Height - 8)
        End Using
        TextRenderer.DrawText(g, chip, list.Font, chipBox, If(message.State = "waiting", Color.Black, Color.White),
                              TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter Or TextFormatFlags.NoPrefix)
        Dim preview = message.Question.Replace(vbCr, " ").Replace(vbLf, " ").Trim()
        TextRenderer.DrawText(g, preview, list.Font, New Rectangle(left, e.Bounds.Top + 6 + 2 * lineHeight, Math.Max(10, chipBox.Left - 8 - left), lineHeight),
                              AppTheme.MutedText, TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix)
        Using pen As New Pen(lineColor)
            g.DrawLine(pen, e.Bounds.Left + 10, e.Bounds.Bottom - 1, e.Bounds.Right - 10, e.Bounds.Bottom - 1)
        End Using
    End Sub

    Private Shared Function Blend(baseColor As Color, tint As Color, amount As Double) As Color
        Return Color.FromArgb(CInt(baseColor.R + (tint.R - CInt(baseColor.R)) * amount), CInt(baseColor.G + (tint.G - CInt(baseColor.G)) * amount),
                              CInt(baseColor.B + (tint.B - CInt(baseColor.B)) * amount))
    End Function

    ''' <summary>Inimese värv nime järgi (sama nimi = sama värv igas reas).</summary>
    Private Shared Function PersonColor(name As String) As Color
        Dim palette = {Color.FromArgb(0, 120, 150), Color.FromArgb(200, 110, 30), Color.FromArgb(47, 128, 194), Color.FromArgb(142, 92, 196),
                       Color.FromArgb(47, 150, 100), Color.FromArgb(184, 69, 107), Color.FromArgb(90, 110, 130)}
        ' 1.13.86 (kasutaja 22.12.2026: "Kui vestluse avan on error"): Integer läks juba kuuetähelise nimega üle piiri
        ' (VB kontrollib ületäitumist); Long mahutab 2^31 × 31.
        Dim hash = 0L
        For Each letter In If(name, "").ToLowerInvariant()
            hash = (hash * 31 + AscW(letter)) And &H7FFFFFFF
        Next
        Return palette(CInt(hash Mod palette.Length))
    End Function

    Private Shared Function Initials(name As String) As String
        Dim parts = If(name, "").Split(New Char() {" "c, "."c, "@"c, "_"c, "-"c, ","c}, StringSplitOptions.RemoveEmptyEntries)
        If parts.Length = 0 Then Return "?"
        Dim text = If(parts.Length = 1, parts(0).Substring(0, Math.Min(2, parts(0).Length)), parts(0).Substring(0, 1) & parts(1).Substring(0, 1))
        Return text.ToUpperInvariant()
    End Function

    Private Shared Function RoundedBox(box As Rectangle, radius As Integer) As Drawing2D.GraphicsPath
        Dim path As New Drawing2D.GraphicsPath()
        Dim d = Math.Max(2, Math.Min(radius * 2, Math.Min(box.Width, box.Height)))
        path.AddArc(box.Left, box.Top, d, d, 180, 90)
        path.AddArc(box.Right - d, box.Top, d, d, 270, 90)
        path.AddArc(box.Right - d, box.Bottom - d, d, d, 0, 90)
        path.AddArc(box.Left, box.Bottom - d, d, d, 90, 90)
        path.CloseFigure()
        Return path
    End Function

    Private Async Function ShowSelectedAsync() As Task
        Dim message = CurrentMessage()
        If message Is Nothing Then
            ShowNothing()
            Return
        End If
        showToken += 1
        Dim token = showToken
        ClearReceivedFiles()
        openButton.Visible = Not message.IsDrawing
        openButton.Enabled = Not message.IsDrawing
        fileButton.Text = "Manused (" & message.Files.Where(Function(file) Not file.IsPreview).Count().ToString() &
            If(message.Files.Any(Function(file) file.IsPreview), " + eelvaade)", ")")
        fileButton.Visible = Not message.IsDrawing AndAlso message.Files.Count > 0
        replyButton.Enabled = currentTopic Is Nothing OrElse Not currentTopic.Closed
        archiveButton.Enabled = True
        deleteButton.Enabled = True
        doneButton.Enabled = Not message.Done
        ShowState(message.State)
        emptyLabel.Visible = False
        messageButtons.Visible = True
        readingPane.Visible = True
        titleLabel.Text = If(message.Title = "", "(pealkirjata)", message.Title)
        metaLabel.Text = message.Sender & "  →  " & message.Receiver & "     " & message.Sent.ToString("dd.MM.yyyy HH:mm") &
            If(message.Suggestion, "     ★ parandusettepanek" & If(message.Done, " · tehtud" & If(message.DoneNote = "", "", ": " & message.DoneNote), ""), "")
        bendLabel.Visible = False
        verdictLabel.Text = "" : reasonLabel.Text = "" : toolsLabel.Text = ""
        ShowPreviewImage(Nothing)
        noPreviewLabel.Text = "Laadin…"
        RenderThread(message)
        ' Painutuse seadistus (share_get; saajal märgib ühtlasi loetuks).
        Dim full As NasShare.ShareMessage = Nothing
        If Not fullMessages.TryGetValue(message.Id, full) Then
            Try
                Dim threadView = message.IsGroup OrElse message.Topic <> ""
                full = Await NasShare.ShareGetAsync(message.Id, markThread:=threadView)
                fullMessages(message.Id) = full
                If threadView Then
                    For Each entry In allMessages.Where(Function(item) item.Thread = message.Thread AndAlso
                        (item.IsGroup OrElse item.Topic <> "") AndAlso Not item.Mine)
                        entry.IsRead = True
                    Next
                    list.Invalidate()
                    ShowFolderCounts()
                End If
                If Not message.Mine AndAlso Not message.IsRead AndAlso Not suggestionsOnly Then
                    message.IsRead = True
                    list.Invalidate()
                    ShowFolderCounts()
                End If
            Catch ex As Exception When TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException
                statusLabel.Text = "NAS ei vastanud: " & ex.Message
            End Try
        End If
        If IsDisposed OrElse token <> showToken Then Return
        If full Is Nothing Then
            noPreviewLabel.Text = "Pilti ei saanud laadida."
            Return
        End If
        If full.IsDrawing Then
            ShowReceivedFiles(full)
            Return
        End If
        Dim summary = JobSummary(full)
        bendLabel.Text = If(summary = "", "", "📐  " & summary)
        bendLabel.Visible = summary <> ""
        Dim verdict = JobValue(full, "verdict"), reason = JobValue(full, "reason"), tools = JobValue(full, "tools")
        If verdict = "" Then verdict = JobValue(full, "summary")
        verdictLabel.Text = verdict
        verdictLabel.ForeColor = If(verdict.Contains("EI SAA", StringComparison.OrdinalIgnoreCase) OrElse verdict.StartsWith("✖", StringComparison.Ordinal), AppTheme.ErrorText,
            If(verdict.Contains("Küsi", StringComparison.OrdinalIgnoreCase) OrElse verdict.StartsWith("⚠", StringComparison.Ordinal), AppTheme.WarningText, paneText))
        reasonLabel.Text = If(reason = "", "", "Probleem / põhjus: " & reason)
        toolsLabel.Text = If(tools = "", "", "Tööriistad: " & tools)
        ' Detaili pilt (vanemates sõnumites pilti ei ole).
        Dim picture = full.Files.FirstOrDefault(Function(f) f.IsPreview)
        If picture Is Nothing Then
            noPreviewLabel.Text = If(full.Files.Count > 0, "Ava joonis või pilt manuste menüüst.", "")
            SetPreviewHeight(False)
            Return
        End If
        Try
            Dim local As String = Nothing
            If Not previewFiles.TryGetValue(full.Id, local) Then
                local = Await NasShare.ShareDownloadFileAsync(full, picture)
                previewFiles(full.Id) = local
            End If
            If token <> showToken Then Return
            ShowPreviewImage(local)
            SetPreviewHeight(True)
        Catch ex As Exception When TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException OrElse TypeOf ex Is IOException
            noPreviewLabel.Text = "Pilti ei saanud laadida: " & ex.Message
        End Try
    End Function

    Private Shared Function JobValue(message As NasShare.ShareMessage, key As String) As String
        Dim value = message.Job?(key)
        If value Is Nothing OrElse value.GetValueKind() <> System.Text.Json.JsonValueKind.String Then Return ""
        Return value.GetValue(Of String)().Trim()
    End Function

    ''' <summary>Pilt failist ilma faili lukustamata (Nothing = tühjenda).</summary>
    Private Sub ShowPreviewImage(local As String)
        Dim old = previewBox.Image
        previewBox.Image = Nothing
        old?.Dispose()
        If local Is Nothing OrElse Not File.Exists(local) Then
            previewBox.Visible = False
            noPreviewLabel.Visible = True
            Return
        End If
        Try
            Using stream As New MemoryStream(File.ReadAllBytes(local))
                Using loaded = Image.FromStream(stream)
                    previewBox.Image = New Bitmap(loaded)
                End Using
            End Using
            previewBox.Visible = True
            noPreviewLabel.Visible = False
        Catch ex As Exception When TypeOf ex Is ArgumentException OrElse TypeOf ex Is IOException
            previewBox.Visible = False
            noPreviewLabel.Visible = True
            noPreviewLabel.Text = "Pilti ei saanud avada."
        End Try
    End Sub

    ''' <summary>Topeltklõps pildil: suurelt eraldi aknas.</summary>
    Private Sub ShowPreviewLarge()
        If previewBox.Image Is Nothing Then Return
        Using window As New Form With {.Text = titleLabel.Text, .Size = New Size(1200, 800), .StartPosition = FormStartPosition.CenterParent, .ShowInTaskbar = False}
            Dim large As New PictureBox With {.Dock = DockStyle.Fill, .SizeMode = PictureBoxSizeMode.Zoom, .Image = previewBox.Image, .BackColor = Color.White}
            window.Controls.Add(large)
            window.ShowDialog(Me)
            large.Image = Nothing
        End Using
    End Sub

    ' ---- 1.13.64 (kasutaja: "nupp nähtud/lahendatud; roheline kui lahendatud, punane pooleli, kollane ootel – värvisüsteem") ----
    Private ReadOnly stateRow As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = True, .Margin = New Padding(0, 4, 0, 4)}
    Private ReadOnly stateButtons As New Dictionary(Of String, Button)

    Private Shared Function StateColor(state As String) As Color
        Select Case state
            Case "solved" : Return Color.FromArgb(40, 160, 70)
            Case "active" : Return Color.FromArgb(215, 50, 60)
            Case Else : Return Color.FromArgb(240, 175, 20)
        End Select
    End Function

    Private Shared Function StateName(state As String) As String
        Select Case state
            Case "solved" : Return "Lahendatud"
            Case "active" : Return "Pooleli"
            Case Else : Return "Ootel"
        End Select
    End Function

    Private Sub SetUpStateButtons()
        stateRow.Controls.Add(New Label With {.Text = "Olek:", .AutoSize = True, .Margin = New Padding(0, 9, 6, 0), .Tag = "muted"})
        For Each state In {"waiting", "active", "solved"}
            Dim value = state
            Dim button As New Button With {.Text = StateName(state), .AutoSize = True, .FlatStyle = FlatStyle.Flat, .Margin = New Padding(0, 2, 6, 2), .Tag = "state"}
            button.FlatAppearance.BorderColor = StateColor(state)
            button.FlatAppearance.BorderSize = 2
            AddHandler button.Click, Async Sub() Await SetStateAsync(value)
            stateButtons(state) = button
            stateRow.Controls.Add(button)
        Next
    End Sub

    ''' <summary>Valitud oleku nupp täidetud värviga, teised valge taustaga ja värvilise äärega.</summary>
    Private Sub ShowState(state As String)
        For Each pair In stateButtons
            Dim active = pair.Key = state
            pair.Value.BackColor = If(active, StateColor(pair.Key), paneBack)
            pair.Value.ForeColor = If(active, If(pair.Key = "waiting", Color.Black, Color.White), paneText)
            pair.Value.Font = New Font(Font, If(active, FontStyle.Bold, FontStyle.Regular))
        Next
    End Sub

    Private Async Function SetStateAsync(state As String) As Task
        Dim message = CurrentMessage()
        If message Is Nothing Then Return
        Try
            Await NasShare.ShareSetStateAsync(message.Id, state)
            For Each item In allMessages.Where(Function(m) m Is message OrElse (m.Thread <> "" AndAlso m.Thread = message.Thread))
                item.State = state
                item.StateBy = NasAccount.UserName
            Next
            ShowState(state)
            list.Invalidate()
            statusLabel.Text = "Olek: " & StateName(state)
        Catch ex As Exception When TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException
            statusLabel.Text = "Olekut ei saanud muuta: " & ex.Message
        End Try
    End Function

    Private Sub ShowFolderCounts()
        Dim unread = allMessages.Where(Function(m) m.Topic = If(currentTopic?.Id, "") AndAlso Not m.Mine AndAlso Not m.IsRead AndAlso Not m.Archived).Count()
        inboxButton.Text = If(currentTopic Is Nothing AndAlso Not showingGroups, "Saabunud", "Arutelud") & If(unread > 0, " (" & unread.ToString() & ")", "")
        navigation.Invalidate()
    End Sub

    ''' <summary>Vestlus (sama lõim) vanemast uuemani: iga sõnumi päis rasvaselt, tekst, joonis; valitud sõnum on rõhutatud.</summary>
    Private Sub RenderThread(selected As NasShare.ShareMessage)
        Dim items = allMessages.Where(Function(m) m.Thread <> "" AndAlso m.Thread = selected.Thread).OrderBy(Function(m) m.Sent).ToList()
        If items.Count = 0 Then items.Add(selected)
        thread.Clear()
        Dim selectedStart = 0
        Using headerFont As New Font(thread.Font, FontStyle.Bold), small As New Font(thread.Font.FontFamily, thread.Font.Size * 0.92F)
            For Each item In items
                If item Is selected Then selectedStart = thread.TextLength
                ' 1.13.86: enda vastused on taandega, nimi inimese värviga, sõnumite vahel tühi rida (enne kriipsujoon).
                thread.SelectionStart = thread.TextLength
                thread.SelectionIndent = If(item.Mine, LogicalToDeviceUnits(36), 0)
                AppendText(item.Sender & "  →  " & item.Receiver, headerFont, PersonColor(item.Sender))
                AppendText("     " & item.Sent.ToString("dd.MM.yyyy HH:mm") & Environment.NewLine, small, AppTheme.MutedText)
                AppendText(If(item.Question = "", "(tekstita)", item.Question.Replace(vbCrLf, vbLf).Replace(vbLf, Environment.NewLine)) & Environment.NewLine, thread.Font, paneText)
                Dim drawings = item.Files.Where(Function(f) Not f.IsPreview).ToList()
                If drawings.Count > 0 Then AppendText("📎 " & String.Join(", ", drawings.Select(Function(f) f.FileName)) & Environment.NewLine, small, AppTheme.MutedText)
                If item.Done Then AppendText("✓ Programmeerija: tehtud" & If(item.DoneNote = "", "", " – " & item.DoneNote) & Environment.NewLine, small, AppTheme.SuccessText)
                AppendText(Environment.NewLine, small, lineColor)
            Next
        End Using
        thread.SelectionStart = selectedStart
        thread.SelectionLength = 0
        thread.ScrollToCaret()
    End Sub

    Private Sub AppendText(text As String, font As Font, color As Color)
        thread.SelectionStart = thread.TextLength
        thread.SelectionLength = 0
        thread.SelectionFont = font
        thread.SelectionColor = color
        thread.AppendText(text)
    End Sub

    ''' <summary>Lühike kirjeldus sõnumiga kaasas olevast painutusest (pink, materjal, paksus, äärte mõõdud ja nurgad, joonis).</summary>
    Private Shared Function JobSummary(message As NasShare.ShareMessage) As String
        Dim parts As New List(Of String)
        Dim job = message.Job
        If job IsNot Nothing Then
            For Each key In {"machine", "material"}
                Dim value = job(key)
                If value IsNot Nothing AndAlso value.GetValueKind() = System.Text.Json.JsonValueKind.String AndAlso value.GetValue(Of String)() <> "" Then parts.Add(value.GetValue(Of String)())
            Next
            Dim thickness = job("thickness")
            If thickness IsNot Nothing AndAlso thickness.GetValueKind() = System.Text.Json.JsonValueKind.Number Then parts.Add(thickness.GetValue(Of Double)().ToString("0.##") & " mm")
            Dim rows = TryCast(job("rows"), JsonArray)
            If rows IsNot Nothing AndAlso rows.Count > 0 Then
                Dim flanges As New List(Of String)
                For i = 0 To rows.Count - 1
                    Dim length = rows(i)?("length")
                    Dim angle = rows(i)?("angle")
                    Dim item = If(length Is Nothing, "?", length.ToString())
                    If i < rows.Count - 1 AndAlso angle IsNot Nothing Then item &= " · " & angle.ToString() & "°"
                    flanges.Add(item)
                Next
                parts.Add("äärid " & String.Join(" / ", flanges))
            End If
        End If
        Dim drawings = message.Files.Where(Function(f) Not f.IsPreview).ToList()
        If drawings.Count > 0 Then parts.Add("joonis " & String.Join(", ", drawings.Select(Function(f) f.FileName)))
        Return String.Join("  ·  ", parts)
    End Function

    ' Aken suletakse enne avamist: Painutuse küsimused (salvestamata detail) ei jää postkasti alla.
    Private Sub OpenSelected()
        Dim message = CurrentMessage()
        If message Is Nothing Then Return
        If message.IsDrawing Then
            If receivedFiles.CanFocus Then receivedFiles.Focus()
            Return
        End If
        OpenRequest = message
        DialogResult = DialogResult.OK
        Close()
    End Sub

    Private Sub SetPreviewHeight(hasPicture As Boolean)
        readingPane.RowStyles(3).Height = If(hasPicture, 35, 18)
        readingPane.RowStyles(4).Height = If(hasPicture, 65, 82)
    End Sub

    Private Async Function ComposeAsync(paths As String()) As Task
        If currentTopic IsNot Nothing AndAlso currentTopic.Closed Then Return
        Using dialog As New ShareSendForm("", Nothing, Nothing, Nothing, reuseFiles:=False, drawingQuestion:=True, topic:=currentTopic)
            dialog.AddFiles(paths)
            If dialog.ShowDialog(Me) = DialogResult.OK Then
                If dialog.SentAsGroup AndAlso Not showingDrawings Then SelectNavigation("groups")
                folderShown = If(currentTopic Is Nothing AndAlso Not showingGroups, Folder.Sent, Folder.Inbox)
                Await LoadMessagesAsync()
            End If
        End Using
    End Function

    Private Sub ClearReceivedFiles()
        drawingFiles.Clear()
        receivedFiles.Items.Clear()
        fileList.Visible = False
        drawingPreview.Visible = False
        drawingPreview.Reset()
    End Sub

    Private Sub ShowReceivedFiles(message As NasShare.ShareMessage)
        Dim earlier = allMessages.Where(Function(entry) entry.Id <> message.Id AndAlso entry.IsDrawing AndAlso
            entry.Thread <> "" AndAlso entry.Thread = message.Thread).OrderByDescending(Function(entry) entry.Sent)
        For Each entry In {message}.Concat(earlier)
            Dim source As NasShare.ShareMessage = Nothing
            If Not fullMessages.TryGetValue(entry.Id, source) Then source = entry
            For Each file In source.Files
                If Not file.IsPreview OrElse source.MarkedDrawing = "" Then drawingFiles.Add((source, file))
            Next
        Next
        fileList.Visible = drawingFiles.Count > 0
        drawingPreview.Visible = fileList.Visible
        If Not fileList.Visible Then
            noPreviewLabel.Text = ""
            readingPane.RowStyles(3).Height = 0
            readingPane.RowStyles(4).Height = 100
            Return
        End If
        noPreviewLabel.Visible = False
        readingPane.RowStyles(3).Height = 62
        readingPane.RowStyles(4).Height = 38
        Dim byName = drawingFiles.ToLookup(Function(item) item.File.FileName, StringComparer.OrdinalIgnoreCase)
        For Each attachment In drawingFiles
            Dim name = If(attachment.File.IsPreview, "Märgitud eelvaade", attachment.File.FileName)
            Dim marked = Not attachment.File.IsPreview AndAlso attachment.Message.PreviewFor(attachment.File) IsNot Nothing
            If byName(attachment.File.FileName).Count() > 1 Then
                name &= " · " & attachment.Message.Sender & " " & attachment.Message.Sent.ToString("dd.MM HH:mm")
            End If
            receivedFiles.Items.Add(If(marked, "◉ ", "") & name)
        Next
        Dim latestFiles = drawingFiles(0).Message.Id
        Dim markedIndex = drawingFiles.FindIndex(Function(item) item.Message.Id = latestFiles AndAlso Not item.File.IsPreview AndAlso
            item.Message.PreviewFor(item.File) IsNot Nothing)
        receivedFiles.SelectedIndex = Math.Max(0, markedIndex)
    End Sub

    Private Async Function ShowReceivedPreviewAsync() As Task
        Dim index = receivedFiles.SelectedIndex
        openAttachment.Enabled = index >= 0 AndAlso index < drawingFiles.Count
        If Not openAttachment.Enabled Then Return
        Dim message = drawingFiles(index).Message
        Dim selected = drawingFiles(index).File
        Dim marked = message.PreviewFor(selected)
        Dim name = If(selected.IsPreview, "Märgitud eelvaade", selected.FileName)
        Await drawingPreview.ShowFileAsync(name, Function() getPreviewPath(message, If(marked, selected)),
                                           marked IsNot Nothing AndAlso Not selected.IsPreview, message.MarkedPage)
    End Function

    Private Async Function OpenReceivedOriginalAsync() As Task
        Dim selected = receivedFiles.SelectedIndex
        If selected < 0 OrElse selected >= drawingFiles.Count Then Return
        Dim attachment = drawingFiles(selected)
        Await PreviewAttachmentAsync(attachment.Message, attachment.File)
    End Function

    Private Sub ShowAttachments(anchor As Control)
        Dim message = CurrentMessage()
        If message Is Nothing OrElse message.Files.Count = 0 Then Return
        Dim menu As New ContextMenuStrip
        For Each file In message.Files
            Dim attachment = file
            Dim supported = DrawingAttachmentForm.Extensions.Contains(Path.GetExtension(attachment.FileName), StringComparer.OrdinalIgnoreCase)
            menu.Items.Add(If(attachment.IsPreview, "Eelvaade", attachment.FileName), Nothing,
                           Async Sub() Await PreviewAttachmentAsync(message, attachment)).Enabled = supported
        Next
        AddHandler menu.Closed, Sub() menu.Dispose()
        menu.Show(anchor, New Point(0, anchor.Height))
    End Sub

    Private Async Function PreviewAttachmentAsync(message As NasShare.ShareMessage, attachment As NasShare.ShareFile) As Task
        Try
            Dim path = Await NasShare.ShareDownloadFileAsync(message, attachment)
            If IsDisposed Then Return
            Using viewer As New DrawingAttachmentForm(path, allowMarking:=False)
                viewer.ShowDialog(Me)
            End Using
        Catch ex As Exception When TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException OrElse TypeOf ex Is IOException
            statusLabel.Text = "Manust ei saanud laadida: " & ex.Message
        End Try
    End Function

    ''' <summary>Kiire vastus ilma Painutust avamata: sama seadistus ja joonis (NAS võtab joonise eelmisest sõnumist).</summary>
    Private Async Function ReplySelectedAsync() As Task
        Dim message = CurrentMessage()
        If message Is Nothing Then Return
        Try
            Dim full = Await NasShare.ShareGetAsync(message.Id)
            Dim drawings = full.Files.Where(Function(f) Not f.IsPreview).Select(Function(f) f.FileName).ToList()
            Using dialog As New ShareSendForm(full.Title, If(full.Job, New JsonObject()), drawings, full, reuseFiles:=full.Files.Count > 0, topic:=currentTopic)
                If dialog.ShowDialog(Me) = DialogResult.OK Then
                    If dialog.SentAsGroup AndAlso Not showingDrawings AndAlso Not suggestionsOnly Then SelectNavigation("groups")
                    Await LoadMessagesAsync()
                End If
            End Using
        Catch ex As Exception When TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException
            statusLabel.Text = "NAS ei vastanud: " & ex.Message
        End Try
    End Function

    ''' <summary>Arhiveeri (kaob saabunute/saadetute alt, jääb NAS-i) või Arhiivis taasta.</summary>
    Private Async Function ArchiveSelectedAsync() As Task
        Dim message = CurrentMessage()
        If message Is Nothing Then Return
        Dim index = list.SelectedIndex
        Try
            Await NasShare.ShareArchiveAsync(message.Id, Not message.Archived)
            message.Archived = Not message.Archived
            ShowFolder(folderShown)
            If listed.Count > 0 Then list.SelectedIndex = Math.Min(index, listed.Count - 1)
            statusLabel.Text = If(message.Archived, "Arhiveeritud: " & message.Title & " (vaata Arhiiv)", "Taastatud: " & message.Title)
        Catch ex As Exception When TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException
            statusLabel.Text = "Ei saanud arhiveerida: " & ex.Message
        End Try
    End Function

    Private Async Function DeleteSelectedAsync() As Task
        Dim message = CurrentMessage()
        If message Is Nothing Then Return
        If UiMessage.Show(Me, "Kustutan sõnumi '" & message.Title & "' oma postkastist?" & Environment.NewLine &
                          "Teise inimese postkastis jääb see alles. Kui tahad sõnumit hiljem näha, vali Arhiveeri.", "Kustuta",
                          MessageBoxButtons.YesNo, MessageBoxIcon.Question) <> DialogResult.Yes Then Return
        Try
            Await NasShare.ShareDeleteAsync(message.Id)
            fullMessages.Remove(message.Id)
            Await LoadMessagesAsync()
        Catch ex As Exception When TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException
            statusLabel.Text = "Ei saanud kustutada: " & ex.Message
        End Try
    End Function

    Private Async Function MarkDoneAsync() As Task
        Dim message = CurrentMessage()
        If message Is Nothing Then Return
        Dim note = UiMessage.AskText("Märkus (nt mis versioonis parandatud):", "Märgi tehtuks", "")
        Try
            Await NasShare.ShareMarkDoneAsync(message.Id, note)
            Await LoadMessagesAsync()
        Catch ex As Exception When TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException
            statusLabel.Text = "NAS ei vastanud: " & ex.Message
        End Try
    End Function
End Class
