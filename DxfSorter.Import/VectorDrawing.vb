Imports System.Globalization
Imports netDxf
Imports netDxf.Entities
Imports netDxf.Header
Imports netDxf.Tables

' Pildist või PDF-ist saadud vektorjoonis millimeetrites: suletud ja lahtised polüjooned, jooned, ringid, tekstid.
' SaveDxf kirjutab netDxf-iga DXF-i (mm, AutoCAD 2010), mille detailide eraldaja avab sildita režiimis.
Public Class VectorDrawing
    Public Const CutLayer As String = "0"
    Public Const HiddenLayer As String = "Peitjooned"
    Public Const TextLayer As String = "Tekst"
    Public Const BendLayer As String = "BEND"

    Public Class Polyline
        Public Property Points As List(Of (X As Double, Y As Double))
        Public Property CadVertices As List(Of (X As Double, Y As Double, Bulge As Double))
        Public Property Closed As Boolean
        Public Property Layer As String = CutLayer
    End Class

    Public Property Polylines As New List(Of Polyline)
    Public Property Lines As New List(Of (X1 As Double, Y1 As Double, X2 As Double, Y2 As Double, Layer As String))
    Public Property Circles As New List(Of (X As Double, Y As Double, R As Double, Layer As String))
    Public Property Texts As New List(Of (X As Double, Y As Double, Height As Double, Value As String))
    Public Property Notes As New List(Of String)
    Friend ReadOnly Property DimensionLines As New List(Of (X1 As Double, Y1 As Double, X2 As Double, Y2 As Double))
    Friend ReadOnly Property DimensionTexts As New List(Of (X As Double, Y As Double, Value As String))

    Public ReadOnly Property ClosedCount As Integer
        Get
            Return Polylines.Where(Function(p) p.Closed).Count() + Circles.Count
        End Get
    End Property

    Public Function Bounds(Optional includeHidden As Boolean = True) As (MinX As Double, MinY As Double, MaxX As Double, MaxY As Double)?
        Dim xs As New List(Of Double), ys As New List(Of Double)
        For Each p In Polylines
            If Not includeHidden AndAlso p.Layer = HiddenLayer Then Continue For
            xs.AddRange(p.Points.Select(Function(q) q.X)) : ys.AddRange(p.Points.Select(Function(q) q.Y))
        Next
        For Each l In Lines
            If Not includeHidden AndAlso l.Layer = HiddenLayer Then Continue For
            xs.Add(l.X1) : xs.Add(l.X2) : ys.Add(l.Y1) : ys.Add(l.Y2)
        Next
        For Each c In Circles
            If Not includeHidden AndAlso c.Layer = HiddenLayer Then Continue For
            xs.Add(c.X - c.R) : xs.Add(c.X + c.R) : ys.Add(c.Y - c.R) : ys.Add(c.Y + c.R)
        Next
        If xs.Count = 0 Then Return Nothing
        Return (xs.Min(), ys.Min(), xs.Max(), ys.Max())
    End Function

    ' Nihutab joonise nii, et vasak alumine nurk on (0,0).
    Public Sub MoveToOrigin()
        Dim b = Bounds()
        If b Is Nothing Then Return
        Translate(-b.Value.MinX, -b.Value.MinY)
    End Sub

    Public Sub Translate(dx As Double, dy As Double)
        For Each p In Polylines
            p.Points = p.Points.Select(Function(q) (q.X + dx, q.Y + dy)).ToList()
            If p.CadVertices IsNot Nothing Then p.CadVertices = p.CadVertices.Select(Function(q) (q.X + dx, q.Y + dy, q.Bulge)).ToList()
        Next
        Lines = Lines.Select(Function(l) (l.X1 + dx, l.Y1 + dy, l.X2 + dx, l.Y2 + dy, l.Layer)).ToList()
        Circles = Circles.Select(Function(c) (c.X + dx, c.Y + dy, c.R, c.Layer)).ToList()
        Texts = Texts.Select(Function(t) (t.X + dx, t.Y + dy, t.Height, t.Value)).ToList()
    End Sub

    Public Sub Scale(factor As Double)
        If Not (factor > 0) OrElse Not Double.IsFinite(factor) Then Throw New ArgumentException("Mõõtkava tegur peab olema positiivne.")
        For Each p In Polylines
            p.Points = p.Points.Select(Function(q) (q.X * factor, q.Y * factor)).ToList()
            If p.CadVertices IsNot Nothing Then p.CadVertices = p.CadVertices.Select(Function(q) (q.X * factor, q.Y * factor, q.Bulge)).ToList()
        Next
        Lines = Lines.Select(Function(l) (l.X1 * factor, l.Y1 * factor, l.X2 * factor, l.Y2 * factor, l.Layer)).ToList()
        Circles = Circles.Select(Function(c) (c.X * factor, c.Y * factor, c.R * factor, c.Layer)).ToList()
        Texts = Texts.Select(Function(t) (t.X * factor, t.Y * factor, t.Height * factor, t.Value)).ToList()
    End Sub

    ' Mõõtkava nii, et lõikekihi kontuuride kogulaius oleks widthMm.
    Public Sub ScaleToWidth(widthMm As Double)
        Dim b = Bounds()
        If b Is Nothing OrElse Not (b.Value.MaxX - b.Value.MinX > 0) Then Throw New InvalidOperationException("Joonisel ei ole kontuure, mille järgi mõõtkava seada.")
        Scale(widthMm / (b.Value.MaxX - b.Value.MinX))
    End Sub

    ' Rastri tulemus → joonis: ring CIRCLE-ks, muu suletud LWPOLYLINE-ks.
    Public Shared Function FromRaster(result As RasterResult) As VectorDrawing
        Dim drawing As New VectorDrawing
        drawing.Notes.AddRange(result.Notes)
        For Each polygon In result.Polygons
            If polygon.Circle.HasValue Then
                drawing.Circles.Add((polygon.Circle.Value.X, polygon.Circle.Value.Y, polygon.Circle.Value.R, CutLayer))
            Else
                drawing.Polylines.Add(New Polyline With {.Points = polygon.Points, .Closed = True})
            End If
            For k = 0 To polygon.Holes.Count - 1
                Dim circle = polygon.HoleCircles(k)
                If circle.HasValue Then
                    drawing.Circles.Add((circle.Value.X, circle.Value.Y, circle.Value.R, CutLayer))
                Else
                    drawing.Polylines.Add(New Polyline With {.Points = polygon.Holes(k), .Closed = True})
                End If
            Next
        Next
        Return drawing
    End Function

    Public Sub SaveDxf(path As String)
        If Not ToDxf().Save(path) Then Throw New System.IO.IOException("DXF-i kirjutamine ebaõnnestus: " & path)
    End Sub

    Public Function ToDxf(Optional includeHidden As Boolean = True) As DxfDocument
        Dim document As New DxfDocument(DxfVersion.AutoCad2010)
        document.DrawingVariables.InsUnits = Units.DrawingUnits.Millimeters
        Dim layers As New Dictionary(Of String, Layer)
        Dim layerOf = Function(name As String) As Layer
                          If name = "0" Then Return Layer.Default
                          If Not layers.ContainsKey(name) Then
                              Dim l As New Layer(name)
                              If name = HiddenLayer Then l.Linetype = Linetype.Dashed
                              If name = BendLayer Then l.Color = AciColor.Green
                              layers(name) = l
                          End If
                          Return layers(name)
                      End Function
        For Each p In Polylines
            If p.Points.Count < 2 OrElse (Not includeHidden AndAlso p.Layer = HiddenLayer) Then Continue For
            Dim vertices = If(p.CadVertices Is Nothing, p.Points.Select(Function(q) New Polyline2DVertex(q.X, q.Y)),
                p.CadVertices.Select(Function(q) New Polyline2DVertex(q.X, q.Y, q.Bulge)))
            Dim entity As New Polyline2D(vertices, p.Closed) With {.Layer = layerOf(p.Layer)}
            document.Entities.Add(entity)
        Next
        For Each l In Lines
            If Not includeHidden AndAlso l.Layer = HiddenLayer Then Continue For
            document.Entities.Add(New Line(New Vector2(l.X1, l.Y1), New Vector2(l.X2, l.Y2)) With {.Layer = layerOf(l.Layer)})
        Next
        For Each c In Circles
            If Not includeHidden AndAlso c.Layer = HiddenLayer Then Continue For
            document.Entities.Add(New Circle(New Vector2(c.X, c.Y), c.R) With {.Layer = layerOf(c.Layer)})
        Next
        For Each t In Texts
            If String.IsNullOrWhiteSpace(t.Value) Then Continue For
            document.Entities.Add(New Text(t.Value, New Vector2(t.X, t.Y), Math.Max(t.Height, 0.5)) With {.Layer = layerOf(TextLayer)})
        Next
        Return document
    End Function

    Public Function Summary() As String
        Dim closedPolylines = Polylines.Where(Function(p) p.Closed).Count()
        Return String.Format(CultureInfo.InvariantCulture, "{0} suletud kontuuri, {1} ringi, {2} lahtist joont, {3} teksti", closedPolylines, Circles.Count, Polylines.Count - closedPolylines + Lines.Count, Texts.Count)
    End Function
End Class
