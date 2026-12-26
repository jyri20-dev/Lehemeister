Imports System.Collections.Generic
Imports System.Drawing
Imports System.Drawing.Imaging
Imports System.IO
Imports System.Threading.Tasks
Imports System.Windows.Forms
Imports DxfSorter.Import

Friend NotInheritable Class DrawingAttachmentForm
    Inherits Form

    Friend Shared ReadOnly Extensions As String() = {".dxf", ".dwg", ".geo", ".igs", ".iges", ".svg", ".plt", ".hpgl", ".pdf", ".png", ".jpg", ".jpeg", ".bmp", ".tif", ".tiff"}
    Friend Const Filter As String = "Joonised ja pildid|*.dxf;*.dwg;*.geo;*.igs;*.iges;*.svg;*.plt;*.hpgl;*.pdf;*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff"

    Private ReadOnly source As String
    Private Const MarkHint As String = "Lohista joonisel ring või nool ja kirjuta juurde, mis on probleem. Parem nupp nihutab, rullik suumib."
    Private ReadOnly canvas As New DrawingMarkerCanvas With {.Dock = DockStyle.Fill}
    Private ReadOnly status As New Label With {.AutoSize = True, .Tag = "muted"}
    Private ReadOnly page As New NumericUpDown With {.Minimum = 1, .Width = 75, .AccessibleName = "PDF-i lehekülg", .Visible = False}
    Private ReadOnly confirm As New Button With {.Text = "Lisa märgitud pilt", .AutoSize = True, .Tag = "primary", .Enabled = False}
    Private loading As Boolean
    Private currentPage As Integer
    Private restoringPage As Boolean

    Public Property MarkedFile As String

    ''' <summary>Märgete juurde kirjutatud tekstid.</summary>
    Public ReadOnly Property Notes As List(Of String)
        Get
            Return canvas.Notes
        End Get
    End Property

    Public Property ConfirmText As String
        Get
            Return confirm.Text
        End Get
        Set(value As String)
            confirm.Text = DxfSorter.UiText.Translate(value)
        End Set
    End Property
    Public ReadOnly Property MarkedPage As Integer
        Get
            Return currentPage
        End Get
    End Property

    Public Sub New(path As String, allowMarking As Boolean, Optional autoLoad As Boolean = True)
        source = path
        AppTheme.Initialize(Me)
        Text = IO.Path.GetFileName(path)
        StartPosition = FormStartPosition.CenterParent
        Size = New Size(1050, 740)
        MinimumSize = New Size(640, 450)
        canvas.CanMark = allowMarking
        Dim tools As New FlowLayoutPanel With {.Dock = DockStyle.Top, .AutoSize = True, .Padding = New Padding(10, 6, 10, 6), .Tag = "card"}
        Dim fit As New Button With {.Text = "Mahuta", .AutoSize = True}
        Dim undo As New Button With {.Text = "Võta märge tagasi", .AutoSize = True, .Visible = allowMarking}
        Dim closeView As New Button With {.Text = "Sulge", .AutoSize = True, .DialogResult = DialogResult.Cancel}
        confirm.Visible = allowMarking
        Dim ringTool As New RadioButton With {.Text = "Ring", .Appearance = Appearance.Button, .AutoSize = True, .Checked = True, .Visible = allowMarking}
        Dim arrowTool As New RadioButton With {.Text = "Nool", .Appearance = Appearance.Button, .AutoSize = True, .Visible = allowMarking}
        Dim noteTool As New RadioButton With {.Text = "Tekst", .Appearance = Appearance.Button, .AutoSize = True, .Visible = allowMarking}
        AddHandler ringTool.CheckedChanged, Sub() If ringTool.Checked Then canvas.Tool = DrawingMarkerCanvas.MarkerTool.Ring
        AddHandler arrowTool.CheckedChanged, Sub() If arrowTool.Checked Then canvas.Tool = DrawingMarkerCanvas.MarkerTool.Arrow
        AddHandler noteTool.CheckedChanged, Sub() If noteTool.Checked Then canvas.Tool = DrawingMarkerCanvas.MarkerTool.Note
        tools.Controls.AddRange({page, ringTool, arrowTool, noteTool, fit, undo, confirm, closeView, status})
        Controls.Add(canvas)
        Controls.Add(tools)
        CancelButton = closeView
        AddHandler fit.Click, Sub() canvas.Fit()
        AddHandler undo.Click, Sub() canvas.Undo()
        ' Märked, mida ei lisatud, ei kao kogemata.
        AddHandler FormClosing,
            Sub(sender, e)
                If DialogResult <> DialogResult.OK AndAlso canvas.HasMarks AndAlso e.CloseReason = CloseReason.UserClosing AndAlso
                    UiMessage.Show(Me, "Märgitud pilti ei ole lisatud. Sulgen ja märked kaovad?", "Märgitud pilt",
                                   MessageBoxButtons.YesNo, MessageBoxIcon.Question) <> DialogResult.Yes Then e.Cancel = True
            End Sub
        AddHandler canvas.MarkChanged, Sub() confirm.Enabled = canvas.HasMarks
        If autoLoad Then AddHandler Shown, Async Sub() Await LoadPageAsync()
        AddHandler page.ValueChanged,
            Async Sub()
                If restoringPage OrElse loading Then Return
                If canvas.HasMarks AndAlso UiMessage.Show(Me, "Lehekülje vahetamisel kaovad praegused märked. Vahetan lehekülje?",
                                                           "Lehekülje vahetamine", MessageBoxButtons.YesNo, MessageBoxIcon.Question) <> DialogResult.Yes Then
                    restoringPage = True
                    page.Value = Math.Max(1, currentPage)
                    restoringPage = False
                    Return
                End If
                Await LoadPageAsync()
            End Sub
        AddHandler confirm.Click,
            Sub()
                If Not canvas.HasMarks Then Return
                ' Oma ajutine kaust jätab manuse kahele samaaegsele aknale sõltumatuks.
                Dim folder = IO.Path.Combine(IO.Path.GetTempPath(), "lehemeister-marge-" & Guid.NewGuid().ToString("N"))
                Try
                    Directory.CreateDirectory(folder)
                    Dim imagePath = IO.Path.Combine(folder, NasShare.SharePreviewName)
                    Using image = canvas.Snapshot()
                        image.Save(imagePath, ImageFormat.Png)
                    End Using
                    MarkedFile = imagePath
                    DialogResult = DialogResult.OK
                Catch ex As IOException
                    Diagnostics.ShowError(Me, "Märgitud pildi salvestamine", ex)
                End Try
            End Sub
        AppTheme.Apply(Me, showStatus:=False)
    End Sub

    Private Async Function LoadPageAsync() As Task
        If loading Then Return
        loading = True
        page.Enabled = False
        status.Text = "Avan joonist…"
        Try
            Dim extension = Path.GetExtension(source).ToLowerInvariant()
            Dim pageNumber = CInt(page.Value)
            If extension = ".pdf" AndAlso Not page.Visible Then
                Dim pageCount = Math.Max(1, Await Task.Run(Function() PdfImporter.PageCount(source)))
                If IsDisposed Then Return
                page.Maximum = pageCount
                page.Visible = pageCount > 1
            End If
            ' 1.20.0: PDF-i lehekülg tehakse pildiks suuremana, et sisse suumides oleks väike kiri loetav.
            Dim image = Await LoadBitmapAsync(source, pageNumber, If(extension = ".pdf", New Size(3400, 2400), New Size(1920, 1440)))
            If IsDisposed Then
                image.Dispose()
                Return
            End If
            canvas.ReplaceImage(image)
            currentPage = pageNumber
            status.Text = If(canvas.CanMark, MarkHint, "Ratas suumib · parem nupp liigutab")
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            If Not IsDisposed Then status.Text = "Eelvaadet ei saanud avada: " & ex.Message
        Finally
            If Not IsDisposed Then page.Enabled = True
            loading = False
        End Try
    End Function

    Friend Shared Async Function CheckMarkingAsync(owner As Form, sourcePath As String, outputFolder As String) As Task
        Using review As New DrawingAttachmentForm(sourcePath, allowMarking:=True, autoLoad:=False)
            review.Show(owner)
            Await review.LoadPageAsync()
            review.canvas.CheckMark()
            If Not review.confirm.Enabled Then Throw New InvalidOperationException("Joonise märgistus ei luba pilti lisada.")
            Using snapshot = review.canvas.Snapshot()
                snapshot.Save(IO.Path.Combine(outputFolder, "joonise-margistus.png"), ImageFormat.Png)
            End Using
            review.canvas.Undo()
            If review.confirm.Enabled Then Throw New InvalidOperationException("Joonise märgistust ei saanud tagasi võtta.")
        End Using
    End Function

    Friend Shared Async Function LoadBitmapAsync(path As String, pageNumber As Integer, renderSize As Size) As Task(Of Bitmap)
        Dim extension = IO.Path.GetExtension(path).ToLowerInvariant()
        If extension = ".pdf" Then
            ' 1.20.0 (kasutaja 23.12.2026: vestluses avatud PDF-ist ei saanud midagi lugeda): leht pildina nii, nagu PDF-is on
            ' (pildina tehtud vaated, jooned oma värviga, tekst). Kui seda teha ei saa, jääb vana joonisevaade.
            Try
                Dim picture = Await Task.Run(Function() PdfPagePicture.Render(path, pageNumber, renderSize))
                If picture IsNot Nothing Then Return picture
            Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
                Diagnostics.EventInfo("PDF-i eelvaade: lehe pilti ei saanud teha, näitan joonisevaadet", ex.Message, path)
            End Try
        End If
        If extension = ".dxf" OrElse extension = ".dwg" OrElse extension = ".pdf" OrElse DxfSorter.ForeignDrawing.Needs(path) Then
            Dim scene = Await Task.Run(Function() ReadScene(path, extension, pageNumber))
            Using renderer As New SceneCanvas With {.Size = renderSize}
                renderer.SetScene(scene, Nothing)
                Return renderer.RenderBitmap(1)
            End Using
        End If
        Return Await Task.Run(Function()
                                  Try
                                      Using loaded = Image.FromFile(path)
                                          Return New Bitmap(loaded)
                                      End Using
                                  Catch ex As OutOfMemoryException
                                      ' GDI+ kasutab sama erindit ka vigase või tundmatu pildifaili korral.
                                      Throw New InvalidDataException("Pildifaili ei saanud lugeda.", ex)
                                  End Try
                              End Function)
    End Function

    Private Shared Function ReadScene(path As String, extension As String, pageNumber As Integer) As DxfSorter.DrawingScene
        Dim note As String = Nothing
        If extension <> ".pdf" Then Return DxfSorter.DrawingCleaner.AnalyzeForViewing(path, note).Scene()
        Dim temporary = IO.Path.Combine(IO.Path.GetTempPath(), "lehemeister-eelvaade-" & Guid.NewGuid().ToString("N") & ".dxf")
        Try
            PdfImporter.Import(path, New PdfImportOptions With {.Page = pageNumber, .IncludeTexts = True}).SaveDxf(temporary)
            Return DxfSorter.DrawingCleaner.AnalyzeForViewing(temporary, note).Scene()
        Finally
            File.Delete(temporary)
        End Try
    End Function
End Class


Friend NotInheritable Class DrawingAttachmentPreview
    Inherits TableLayoutPanel

    Private ReadOnly caption As New Label With {.Dock = DockStyle.Fill, .AutoEllipsis = True, .TextAlign = ContentAlignment.MiddleLeft, .Tag = "muted"}
    Private ReadOnly imageBox As New PictureBox With {.Dock = DockStyle.Fill, .SizeMode = PictureBoxSizeMode.Zoom, .BackColor = Color.White,
        .AccessibleName = "Joonise eelvaade"}
    Private request As Integer

    Public Sub New()
        Dock = DockStyle.Fill
        ColumnCount = 1
        RowCount = 2
        ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        RowStyles.Add(New RowStyle(SizeType.Absolute, 26))
        RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        Controls.Add(caption, 0, 0)
        Controls.Add(imageBox, 0, 1)
        AddHandler imageBox.DoubleClick,
            Sub()
                If imageBox.Image Is Nothing Then Return
                Using dialog As New Form With {.Text = caption.Text, .Size = New Size(1100, 760), .StartPosition = FormStartPosition.CenterParent}
                    Dim larger As New PictureBox With {.Dock = DockStyle.Fill, .SizeMode = PictureBoxSizeMode.Zoom, .Image = imageBox.Image, .BackColor = Color.White}
                    dialog.Controls.Add(larger)
                    dialog.ShowDialog(Me)
                    larger.Image = Nothing
                End Using
            End Sub
        Reset("Vali fail, et näha eelvaadet.")
    End Sub

    Public Sub Reset(Optional text As String = "Vali fail, et näha eelvaadet.")
        request += 1
        caption.Text = text
        caption.AccessibleDescription = text
        Dim previous = imageBox.Image
        imageBox.Image = Nothing
        previous?.Dispose()
    End Sub

    Friend Async Function ShowFileAsync(name As String, getPath As Func(Of Task(Of String)), Optional marked As Boolean = False,
                                       Optional pageNumber As Integer = 1) As Task
        Reset("Avan " & name & "…")
        Dim token = request
        Try
            ' Nooleklahvidega kiiresti liikudes laadime ainult viimase valiku.
            Await Task.Delay(100)
            If IsDisposed OrElse token <> request Then Return
            Dim path = Await getPath()
            If IsDisposed OrElse token <> request Then Return
            Dim thumbnail = Await DrawingAttachmentForm.LoadBitmapAsync(path, If(marked, 1, pageNumber), New Size(990, 740))
            If IsDisposed OrElse token <> request Then
                thumbnail.Dispose()
                Return
            End If
            imageBox.Image = thumbnail
            caption.Text = If(marked, "Märgitud koht · ", "") & name &
                If(marked AndAlso pageNumber > 0 AndAlso IO.Path.GetExtension(name).Equals(".pdf", StringComparison.OrdinalIgnoreCase), $" · lk {pageNumber}", "")
            caption.AccessibleDescription = caption.Text
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            If Not IsDisposed AndAlso token = request Then caption.Text = "Eelvaadet ei saanud avada: " & ex.Message
        End Try
    End Function

    Friend ReadOnly Property HasImage As Boolean
        Get
            Return imageBox.Image IsNot Nothing
        End Get
    End Property

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then Reset("")
        MyBase.Dispose(disposing)
    End Sub
End Class
