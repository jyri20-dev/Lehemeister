Imports System.IO
Imports DxfSorter.StepImport
Imports netDxf
Imports netDxf.Entities

Namespace Bending

    ' PDF-ist loetud laotus on millimeetrites. Üks suletud väliskontuur võib sisaldada avasid.
    Public Module BendDrawingLayout
        Public Function FromDrawing(document As DxfDocument) As FlatPattern
            Dim pattern As New FlatPattern With {.IsMerged = True}
            Dim loops As New List(Of FlatLoop)
            Dim edges As New List(Of (A As FlatVertex, B As FlatVertex))
            For Each entity In document.Entities.All
                If TypeOf entity Is Text OrElse TypeOf entity Is MText Then Continue For
                Dim marking = String.Equals(entity.Layer.Name, FlatPatternExport.BendLayer, StringComparison.OrdinalIgnoreCase)
                If TypeOf entity Is Circle AndAlso Not marking Then
                    Dim circle = DirectCast(entity, Circle)
                    Dim loopShape As New FlatLoop
                    loopShape.Vertices.Add(New FlatVertex(circle.Center.X - circle.Radius, circle.Center.Y, 1))
                    loopShape.Vertices.Add(New FlatVertex(circle.Center.X + circle.Radius, circle.Center.Y, 1))
                    loops.Add(loopShape)
                    Continue For
                End If
                Dim vertices As List(Of FlatVertex)
                If TypeOf entity Is Line Then
                    Dim line = DirectCast(entity, Line)
                    vertices = New List(Of FlatVertex) From {New FlatVertex(line.StartPoint.X, line.StartPoint.Y), New FlatVertex(line.EndPoint.X, line.EndPoint.Y)}
                ElseIf TypeOf entity Is Polyline2D Then
                    Dim poly = DirectCast(entity, Polyline2D)
                    vertices = poly.Vertexes.Select(Function(v) New FlatVertex(v.Position.X, v.Position.Y, v.Bulge)).ToList()
                    If poly.IsClosed AndAlso Not marking Then
                        Dim loopShape As New FlatLoop
                        loopShape.Vertices.AddRange(vertices)
                        loops.Add(loopShape)
                        Continue For
                    End If
                    If marking AndAlso poly.IsClosed Then Throw New InvalidDataException("Paindejoon peab olema lahtine sirgjoon.")
                Else
                    Throw New InvalidDataException("Valitud laotuse kontuur peab koosnema joontest, kaartest või ringidest.")
                End If
                For i = 0 To vertices.Count - 2
                    Dim a = vertices(i), b = vertices(i + 1)
                    If a.X = b.X AndAlso a.Y = b.Y Then Continue For
                    If marking Then
                        If a.Bulge <> 0 Then Throw New InvalidDataException("Roheline paindejoon peab olema sirge.")
                        pattern.BendLines.Add(New FlatBendLine With {.X1 = a.X, .Y1 = a.Y, .X2 = b.X, .Y2 = b.Y, .BendIndex = pattern.BendLines.Count})
                    Else
                        edges.Add((a, b))
                    End If
                Next
            Next

            loops.AddRange(JoinEdges(edges))
            Dim ordered = loops.Select(Function(loopShape) (Shape:=loopShape, Area:=Math.Abs(loopShape.SignedArea()))).
                Where(Function(item) item.Area > 0.0001).OrderByDescending(Function(item) item.Area).ToList()
            If ordered.Count = 0 Then Throw New InvalidDataException("Valitud alas puudub suletud väliskontuur.")
            Dim outer = ordered(0).Shape
            Dim points = outer.ToPoints().Select(Function(p) New Point(p.X, p.Y)).ToArray()
            Dim boundary As New Ring With {.Poly = points}
            For Each inner In ordered.Skip(1)
                If Not inner.Shape.ToPoints().All(Function(p) boundary.Contains(New Point(p.X, p.Y))) Then
                    Throw New InvalidDataException("Valitud alas on mitu väliskontuuri. Vali PDF-i eelvaates üks detail.")
                End If
                pattern.Holes.Add(inner.Shape)
            Next
            pattern.Contours.Add(outer)
            pattern.MinX = points.Min(Function(p) p.X) : pattern.MaxX = points.Max(Function(p) p.X)
            pattern.MinY = points.Min(Function(p) p.Y) : pattern.MaxY = points.Max(Function(p) p.Y)
            Return pattern
        End Function

        ' PDF võib trükkida sama kontuuri eri suundades eraldi lõikudena.
        Private Function JoinEdges(edges As List(Of (A As FlatVertex, B As FlatVertex))) As List(Of FlatLoop)
            Dim loops As New List(Of FlatLoop)
            Dim endpoints = edges.SelectMany(Function(edge) {New Point(edge.A.X, edge.A.Y), New Point(edge.B.X, edge.B.Y)}).ToList()
            Dim index As New PointGrid(endpoints)
            Dim used(edges.Count - 1) As Boolean
            For firstEdge = 0 To edges.Count - 1
                If used(firstEdge) Then Continue For
                Dim contour As New FlatLoop
                Dim first = edges(firstEdge).A, finish = edges(firstEdge).B
                contour.Vertices.Add(first)
                used(firstEdge) = True
                Do
                    Dim area As New Box With {.MinX = finish.X - 0.01, .MaxX = finish.X + 0.01, .MinY = finish.Y - 0.01, .MaxY = finish.Y + 0.01}
                    Dim candidates = index.Near(area).Where(Function(endpoint) Not used(endpoint \ 2)).
                        Select(Function(endpoint) (Id:=endpoint, Distance:=(finish.X - endpoints(endpoint).X) ^ 2 + (finish.Y - endpoints(endpoint).Y) ^ 2)).
                        OrderBy(Function(candidate) candidate.Distance).Take(2).ToArray()
                    Dim closure = (finish.X - first.X) ^ 2 + (finish.Y - first.Y) ^ 2
                    If closure <= 0.02 ^ 2 AndAlso (candidates.Length = 0 OrElse closure <= candidates(0).Distance) Then Exit Do
                    If candidates.Length = 0 OrElse (candidates.Length > 1 AndAlso Math.Abs(candidates(0).Distance - candidates(1).Distance) < 0.000000000001) Then
                        Throw New InvalidDataException("Laotuse kontuur on lahtine või hargneb. Vali kontuur ilma mõõt- ja abijoonteta.")
                    End If
                    Dim id = candidates(0).Id, nextEdge = edges(id \ 2)
                    Dim reverse = id Mod 2 = 1
                    Dim start = If(reverse, nextEdge.B, nextEdge.A)
                    contour.Vertices.Add(New FlatVertex(start.X, start.Y, If(reverse, -nextEdge.A.Bulge, nextEdge.A.Bulge)))
                    used(id \ 2) = True
                    finish = If(reverse, nextEdge.A, nextEdge.B)
                Loop
                loops.Add(contour)
            Next
            Return loops
        End Function
    End Module
End Namespace
