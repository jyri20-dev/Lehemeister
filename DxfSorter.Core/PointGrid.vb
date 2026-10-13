' Punktide otsing: leiab ristküliku sees olevad punktid ilma kõiki punkte läbi vaatamata. Sisemiselt tasakaalus 2-d puu
' (jagab punktid vaheldumisi X ja Y mediaani järgi), seega päringu aeg ei sõltu punktide jaotusest. Ruudustik, mille lahtri
' suuruse määras kogu joonise ulatus, sai ühe kauge sildi tõttu kõik punktid ühte lahtrisse ja päringud muutusid ruutajaks.
' Vastus on kandidaatide hulk; täpse kontrolli teeb kutsuja (Box.Contains), tulemus on sama mis täieliku läbivaatuse puhul.
Friend Class PointGrid
    Private Const LeafSize As Integer = 8
    Private ReadOnly xs() As Double
    Private ReadOnly ys() As Double
    ' Punktide numbrid puu järjekorras: iga lõigu keskmine element on sõlm, vasakul ja paremal on alampuud.
    Private ReadOnly order() As Integer
    Private ReadOnly splitAxis() As Byte
    ' Lõpmatute või NaN koordinaatidega punkte puusse ei panda; need on kandidaadid igas päringus.
    Private ReadOnly irregular As New List(Of Integer)

    Public Sub New(points As List(Of Point))
        xs = New Double(points.Count - 1) {}
        ys = New Double(points.Count - 1) {}
        Dim regular As New List(Of Integer)(points.Count)
        For i = 0 To points.Count - 1
            xs(i) = points(i).X : ys(i) = points(i).Y
            If Double.IsFinite(xs(i)) AndAlso Double.IsFinite(ys(i)) Then regular.Add(i) Else irregular.Add(i)
        Next
        order = regular.ToArray()
        splitAxis = New Byte(order.Length - 1) {}
        Build(0, order.Length - 1, New Double(order.Length - 1) {})
    End Sub

    Private Sub Build(low As Integer, high As Integer, keys() As Double)
        If high - low + 1 <= LeafSize Then Return
        Dim minX = Double.PositiveInfinity, maxX = Double.NegativeInfinity, minY = Double.PositiveInfinity, maxY = Double.NegativeInfinity
        For k = low To high
            minX = Math.Min(minX, xs(order(k))) : maxX = Math.Max(maxX, xs(order(k)))
            minY = Math.Min(minY, ys(order(k))) : maxY = Math.Max(maxY, ys(order(k)))
        Next
        Dim axis As Byte = If(maxX - minX >= maxY - minY, CByte(0), CByte(1))
        For k = low To high
            keys(k) = If(axis = 0, xs(order(k)), ys(order(k)))
        Next
        Array.Sort(keys, order, low, high - low + 1)
        Dim middle = (low + high) \ 2
        splitAxis(middle) = axis
        Build(low, middle - 1, keys)
        Build(middle + 1, high, keys)
    End Sub

    ' Punktide numbrid, mis võivad jääda kasti sisse (sama 0,01 tolerants mis Box.Contains).
    Public Function Near(b As Box) As List(Of Integer)
        Dim result As New List(Of Integer)(irregular)
        Query(0, order.Length - 1, b.MinX - 0.01, b.MaxX + 0.01, b.MinY - 0.01, b.MaxY + 0.01, result)
        Return result
    End Function

    Private Sub Query(low As Integer, high As Integer, minX As Double, maxX As Double, minY As Double, maxY As Double, result As List(Of Integer))
        If high < low Then Return
        If high - low + 1 <= LeafSize Then
            For k = low To high
                Dim id = order(k)
                If xs(id) >= minX AndAlso xs(id) <= maxX AndAlso ys(id) >= minY AndAlso ys(id) <= maxY Then result.Add(id)
            Next
            Return
        End If
        Dim middle = (low + high) \ 2, node = order(middle)
        If xs(node) >= minX AndAlso xs(node) <= maxX AndAlso ys(node) >= minY AndAlso ys(node) <= maxY Then result.Add(node)
        If splitAxis(middle) = 0 Then
            If minX <= xs(node) Then Query(low, middle - 1, minX, maxX, minY, maxY, result)
            If maxX >= xs(node) Then Query(middle + 1, high, minX, maxX, minY, maxY, result)
        Else
            If minY <= ys(node) Then Query(low, middle - 1, minX, maxX, minY, maxY, result)
            If maxY >= ys(node) Then Query(middle + 1, high, minX, maxX, minY, maxY, result)
        End If
    End Sub
End Class

' Kastide otsing: leiab piirkonda täielikult jäävad kastid (nurgad Box.Contains(Box) mõttes) ilma kõiki kaste läbi vaatamata.
Friend Class BoxIndex
    Private ReadOnly boxes As List(Of Box)
    Private ReadOnly corners As PointGrid

    Public Sub New(boxes As List(Of Box))
        Me.boxes = boxes
        corners = New PointGrid(boxes.Select(Function(b) New Point(b.MinX, b.MinY)).ToList())
    End Sub

    ' Piirkonda jäävate kastide numbrid kasvavas järjekorras (sama järjekord, mis kõigi kastide läbivaatusel).
    Public Function Inside(region As Box) As List(Of Integer)
        Dim result = corners.Near(region).Where(Function(m) region.Contains(boxes(m))).ToList()
        result.Sort()
        Return result
    End Function
End Class
