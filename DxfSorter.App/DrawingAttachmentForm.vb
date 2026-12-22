Imports System.Drawing
Imports System.Drawing.Imaging
Imports System.IO
Imports System.Threading.Tasks
Imports System.Windows.Forms
Imports DxfSorter.Import

Friend NotInheritable Class DrawingAttachmentForm
    Inherits Form

    Friend Shared ReadOnly Extensions As String() = {".dxf", ".dwg", ".pdf", ".png", ".jpg", ".jpeg", ".bmp", ".tif", ".tiff"}
    Friend Const Filter As String = "Joonised ja pildid|*.dxf;*.dwg;*.pdf;*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff"

    Private ReadOnly source As String
    Private ReadOnly canvas As New MarkerCanvas With {.Dock = DockStyle.Fill}
    Private ReadOnly status As New Label With {.AutoSize = True, .Tag = "muted"}
    Private ReadOnly page As New NumericUpDown With {.Minimum = 1, .Width = 75, .AccessibleName = "PDF-i lehekülg", .Visible = False}
    Private ReadOnly confirm As New Button With {.Text = "Lisa märgitud pilt", .AutoSize = True, .Tag = "primary", .Enabled = False}
    Private loading As Boolean
    Private currentPage As Integer
    Private restoringPage As Boolean

    Public Property MarkedFile As String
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
        tools.Controls.AddRange({page, fit, undo, confirm, closeView, status})
        Controls.Add(canvas)
        Controls.Add(tools)
        CancelButton = closeView
        AddHandler fit.Click, Sub() canvas.Fit()
        AddHandler undo.Click, Sub() canvas.Undo()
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
            Dim image = Await LoadBitmapAsync(source, pageNumber, New Size(1920, 1440))
            If IsDisposed Then
                image.Dispose()
                Return
            End If
            canvas.ReplaceImage(image)
            currentPage = pageNumber
            status.Text = If(canvas.CanMark, "Lohista ala ümber ring · ratas suumib · parem nupp liigutab", "Ratas suumib · parem nupp liigutab")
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
        If extension = ".dxf" OrElse extension = ".dwg" OrElse extension = ".pdf" Then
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

    Private NotInheritable Class MarkerCanvas
        Inherits Panel

        Private picture As Bitmap
        Private ReadOnly marks As New List(Of RectangleF)
        Private zoom As Single = 1
        Private position As PointF
        Private startMark As PointF?
        Private moving As Boolean
        Private lastMouse As Point
        Private draft As RectangleF
        Public Property CanMark As Boolean
        Public Event MarkChanged As EventHandler

        Public Sub New()
            DoubleBuffered = True
            SetStyle(ControlStyles.ResizeRedraw Or ControlStyles.Selectable, True)
            TabStop = True
        End Sub

        Public ReadOnly Property HasMarks As Boolean
            Get
                Return marks.Count > 0
            End Get
        End Property

        Public Sub ReplaceImage(value As Bitmap)
            picture?.Dispose()
            picture = value
            marks.Clear()
            Fit()
            RaiseEvent MarkChanged(Me, EventArgs.Empty)
        End Sub

        Public Sub Fit()
            If picture Is Nothing Then Return
            zoom = CSng(Math.Min(Math.Max(1, Width - 32) / CDbl(picture.Width), Math.Max(1, Height - 32) / CDbl(picture.Height)))
            position = New PointF((Width - picture.Width * zoom) / 2, (Height - picture.Height * zoom) / 2)
            Invalidate()
        End Sub

        Public Sub Undo()
            If marks.Count = 0 Then Return
            marks.RemoveAt(marks.Count - 1)
            Invalidate()
            RaiseEvent MarkChanged(Me, EventArgs.Empty)
        End Sub

        Private Function World(point As Point) As PointF
            Return New PointF((point.X - position.X) / zoom, (point.Y - position.Y) / zoom)
        End Function

        Protected Overrides Sub OnMouseWheel(e As MouseEventArgs)
            If picture Is Nothing Then Return
            Dim point = World(e.Location)
            zoom = Math.Clamp(zoom * If(e.Delta > 0, 1.2F, 1 / 1.2F), 0.02F, 16.0F)
            position = New PointF(e.X - point.X * zoom, e.Y - point.Y * zoom)
            Invalidate()
        End Sub

        Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
            If picture Is Nothing Then Return
            Focus()
            If e.Button = MouseButtons.Right OrElse e.Button = MouseButtons.Middle Then
                moving = True
                lastMouse = e.Location
            ElseIf e.Button = MouseButtons.Left AndAlso CanMark Then
                startMark = World(e.Location)
            End If
            Capture = moving OrElse startMark.HasValue
        End Sub

        Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
            If moving Then
                position = New PointF(position.X + e.X - lastMouse.X, position.Y + e.Y - lastMouse.Y)
                lastMouse = e.Location
            ElseIf startMark.HasValue Then
                Dim point = World(e.Location), first = startMark.Value
                draft = New RectangleF(Math.Min(first.X, point.X), Math.Min(first.Y, point.Y), Math.Abs(point.X - first.X), Math.Abs(point.Y - first.Y))
            Else
                Return
            End If
            Invalidate()
        End Sub

        Protected Overrides Sub OnMouseUp(e As MouseEventArgs)
            If startMark.HasValue AndAlso draft.Width * zoom >= 6 AndAlso draft.Height * zoom >= 6 Then marks.Add(draft)
            draft = RectangleF.Empty
            startMark = Nothing
            moving = False
            Capture = False
            Invalidate()
            RaiseEvent MarkChanged(Me, EventArgs.Empty)
        End Sub

        Private Sub PaintPicture(graphics As Graphics)
            graphics.Clear(Color.FromArgb(242, 246, 250))
            If picture Is Nothing Then Return
            graphics.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias
            Dim area As New RectangleF(position.X, position.Y, picture.Width * zoom, picture.Height * zoom)
            Using white As New SolidBrush(Color.White)
                graphics.FillRectangle(white, area)
            End Using
            graphics.DrawImage(picture, area)
            Using border As New Pen(Color.White, 7), red As New Pen(Color.Firebrick, 4)
                For Each mark In marks.Append(draft).Where(Function(bounds) Not bounds.IsEmpty)
                    Dim display = New RectangleF(position.X + mark.X * zoom, position.Y + mark.Y * zoom, mark.Width * zoom, mark.Height * zoom)
                    graphics.DrawEllipse(border, display)
                    graphics.DrawEllipse(red, display)
                Next
            End Using
        End Sub

        Public Sub CheckMark()
            If picture Is Nothing Then Throw New InvalidOperationException("Joonise märgistuse eelvaade on tühi.")
            OnMouseDown(New MouseEventArgs(MouseButtons.Left, 1, Width \ 3, Height \ 3, 0))
            OnMouseMove(New MouseEventArgs(MouseButtons.Left, 0, 2 * Width \ 3, 2 * Height \ 3, 0))
            OnMouseUp(New MouseEventArgs(MouseButtons.Left, 1, 2 * Width \ 3, 2 * Height \ 3, 0))
            If Not HasMarks Then Throw New InvalidOperationException("Joonisele ei tekkinud märgistust.")
        End Sub

        Public Function Snapshot() As Bitmap
            Dim image As New Bitmap(Math.Max(1, Width), Math.Max(1, Height))
            Using renderer = Graphics.FromImage(image)
                PaintPicture(renderer)
            End Using
            Return image
        End Function

        Protected Overrides Sub OnPaint(e As PaintEventArgs)
            PaintPicture(e.Graphics)
        End Sub

        Protected Overrides Sub Dispose(disposing As Boolean)
            If disposing Then picture?.Dispose()
            MyBase.Dispose(disposing)
        End Sub
    End Class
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
