Public Partial Class Drawing
    ' Positsioonitabeli režiimi vahemälu: päringud, mida varem tehti iga positsiooni kohta kogu objektide loendist uuesti
    ' (800 positsiooni = 15-23 s), arvutatakse nüüd kihi või päise kohta ühe korra.
    Private ReadOnly lineBoundsByLayer As New Dictionary(Of String, List(Of Box))(StringComparer.OrdinalIgnoreCase)
    Private ReadOnly headerVerticalLines As New Dictionary(Of Entity, List(Of (X As Double, MinY As Double)))

    ' Kihi LINE-objektide piirkastid (tabeli eraldusjooned).
    Private Function LineBounds(layer As String) As List(Of Box)
        Dim result As List(Of Box) = Nothing
        If Not lineBoundsByLayer.TryGetValue(layer, result) Then
            result = entities.Where(Function(e) e.Kind = "LINE" AndAlso Not e.InPaperSpace AndAlso e.Layer.Equals(layer, StringComparison.OrdinalIgnoreCase)).Select(Function(e) e.Bounds()).ToList()
            lineBoundsByLayer(layer) = result
        End If
        Return result
    End Function

    ' S=paksus päise veeru piirjooned: päisega samal kihil olevad püstjooned, mis ulatuvad päiseni (alumine ots filtreeritakse positsiooni kaupa).
    Private Function HeaderVerticals(header As Entity) As List(Of (X As Double, MinY As Double))
        Dim result As List(Of (X As Double, MinY As Double)) = Nothing
        If Not headerVerticalLines.TryGetValue(header, result) Then
            Dim layer = header.Value(8, "0"), top = header.Position.Y
            result = New List(Of (X As Double, MinY As Double))
            For Each e In entities
                If e.Kind <> "LINE" OrElse e.InPaperSpace OrElse Not e.Layer.Equals(layer, StringComparison.OrdinalIgnoreCase) OrElse Not (Math.Abs(e.Number(10) - e.Number(11)) < 0.01) Then Continue For
                Dim b = e.Bounds()
                If b.MaxY >= top Then result.Add((e.Position.X, b.MinY))
            Next
            headerVerticalLines(header) = result
        End If
        Return result
    End Function
End Class
