Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Windows.Forms
Imports netDxf
Imports netDxf.Entities

Friend Class DrawingPreviewForm
    Inherits Form

    Public Sub New(plan As DxfSorter.CleaningPlan)
        AppTheme.Initialize(Me)
        Text = "Kontuuride eelvaade — " & System.IO.Path.GetFileName(plan.SourcePath)
        Size = New Size(1000, 730)
        MinimumSize = New Size(700, 500)
        StartPosition = FormStartPosition.CenterParent
        Dim layout As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 2, .Padding = New Padding(18)}
        layout.RowStyles.Add(New RowStyle(SizeType.Absolute, 75))
        layout.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        layout.Controls.Add(AppTheme.Header("Puhastatud kontuurid", "XY-eelvaade pärast valitud puhastustoiminguid. Tekste, mõõte ja täiteid siin ei kuvata."), 0, 0)
        Dim canvas As New ContourCanvas(plan.CreatePreviewDocument()) With {.Dock = DockStyle.Fill}
        layout.Controls.Add(canvas, 0, 1)
        Controls.Add(layout)
        AppTheme.Apply(Me)
        canvas.BackColor = Color.White
    End Sub
End Class

Friend Class ContourCanvas
    Inherits Panel
    Private ReadOnly paths As New List(Of Vector3())
    Private minX As Double, maxX As Double, minY As Double, maxY As Double
    Private omitted As Integer

    Public Sub New(document As DxfDocument)
        DoubleBuffered = True
        document.Entities.ActiveLayout = "Model"
        Gather(document.Entities.All, 0)
        Dim points = paths.SelectMany(Function(path) path).ToList()
        If points.Count > 0 Then
            minX = points.Min(Function(point) point.X) : maxX = points.Max(Function(point) point.X)
            minY = points.Min(Function(point) point.Y) : maxY = points.Max(Function(point) point.Y)
        End If
        AddHandler Resize, Sub() Invalidate()
    End Sub

    Private Sub Gather(entities As IEnumerable(Of EntityObject), depth As Integer)
        For Each entity In entities
            If paths.Count >= 20000 OrElse depth > 12 Then
                omitted += 1
                Continue For
            End If
            Dim points As Vector3() = Nothing
            Select Case True
                Case TypeOf entity Is Line
                    Dim line = DirectCast(entity, Line)
                    points = {line.StartPoint, line.EndPoint}
                Case TypeOf entity Is Circle
                    points = PolyPoints(DirectCast(entity, Circle).ToPolyline2D(128))
                Case TypeOf entity Is Arc
                    points = PolyPoints(DirectCast(entity, Arc).ToPolyline2D(96))
                Case TypeOf entity Is Polyline2D
                    points = PolyPoints(DirectCast(entity, Polyline2D))
                Case TypeOf entity Is Polyline3D
                    Dim poly = DirectCast(entity, Polyline3D)
                    points = poly.PolygonalVertexes(96).ToArray()
                    If poly.IsClosed AndAlso points.Length > 0 Then points = points.Concat({points(0)}).ToArray()
                Case TypeOf entity Is Ellipse
                    points = PolyPoints(DirectCast(entity, Ellipse).ToPolyline2D(128))
                Case TypeOf entity Is Spline
                    points = DirectCast(entity, Spline).PolygonalVertexes(160).ToArray()
                Case TypeOf entity Is Insert
                    Gather(DirectCast(entity, Insert).Explode(), depth + 1)
                Case Else
                    If Not (TypeOf entity Is Text OrElse TypeOf entity Is MText OrElse TypeOf entity Is Dimension OrElse TypeOf entity Is Leader OrElse TypeOf entity Is Hatch) Then omitted += 1
            End Select
            If points IsNot Nothing AndAlso points.Length >= 2 Then
                If points.All(Function(point) Double.IsFinite(point.X) AndAlso Double.IsFinite(point.Y)) Then
                    paths.Add(points)
                Else
                    omitted += 1
                End If
            End If
        Next
    End Sub

    Private Shared Function PolyPoints(poly As Polyline2D) As Vector3()
        Dim points = MathHelper.Transform(poly.PolygonalVertexes(96), poly.Normal, poly.Elevation).ToArray()
        If poly.IsClosed AndAlso points.Length > 0 Then points = points.Concat({points(0)}).ToArray()
        Return points
    End Function

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        MyBase.OnPaint(e)
        If paths.Count = 0 Then
            e.Graphics.DrawString("Valitud failis pole kuvatavaid kontuure.", Font, Brushes.DimGray, New PointF(20, 20))
            Return
        End If
        Dim width = Math.Max(maxX - minX, 0.001), height = Math.Max(maxY - minY, 0.001)
        Dim scale = Math.Max(0.000000001, Math.Min(Math.Max(1, ClientSize.Width - 60) / width, Math.Max(1, ClientSize.Height - 70) / height))
        Dim left = (ClientSize.Width - width * scale) / 2, top = (ClientSize.Height - height * scale) / 2
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias
        Using pen As New Pen(Color.FromArgb(0, 103, 192), 1.3F)
            For Each path In paths
                Dim projected = path.Select(Function(point) New PointF(CSng(left + (point.X - minX) * scale), CSng(top + (maxY - point.Y) * scale))).ToArray()
                e.Graphics.DrawLines(pen, projected)
            Next
        End Using
        Dim note = $"{paths.Count} kontuuri/joont · ulatus {width:0.##} × {height:0.##} jooniseühikut"
        If omitted > 0 Then note &= $" · {omitted} objekti eelvaates kuvamata"
        e.Graphics.DrawString(note, Font, Brushes.DimGray, New PointF(12, 10))
    End Sub
End Class
