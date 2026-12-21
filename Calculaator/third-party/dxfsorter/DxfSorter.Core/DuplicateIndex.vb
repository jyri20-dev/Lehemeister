' Duplikaatide kandidaatide otsing võtme järgi: iga objekt pannakse kasti oma kuju järgi (tüüp, kiht, otspunktide lahtrid),
' seega ühe objekti kandidaate on tavaliselt 0-1 ka siis, kui tuhanded jooned algavad samast punktist (varem oli võtmeks
' ainult piirkasti alumine vasak nurk, mis tegi sellisel joonisel kontrolli ruutajaks). Täpse otsuse ("on duplikaat või mitte")
' teeb kutsuja (Drawing.SameGeometry), indeks annab ainult kandidaadid. Tolerants on sama mis SameGeometry-l.
Friend Class DuplicateIndex
    Private ReadOnly tolerance As Double
    Private ReadOnly size As Double
    Private ReadOnly limit As Double
    Private ReadOnly buckets As New Dictionary(Of Integer, List(Of Entity))
    Private lastEntity As Entity
    Private lastKeys As List(Of Integer)
    Private lastOwnKey As Integer

    Public Sub New(tolerance As Double)
        Me.tolerance = tolerance
        ' Lahtri suurus on vähemalt 2 x tolerants, siis jääb tolerantsi sees olev punkt samasse või naaberlahtrisse.
        size = Math.Max(tolerance * 5, 1.0E-9)
        limit = 1.0E+12
    End Sub

    ' Varem lisatud objektid, mis võivad olla e duplikaadid (tüüp, kiht ja otspunktid tolerantsi piires).
    Public Function Candidates(e As Entity) As List(Of Entity)
        Dim result As New List(Of Entity)
        Dim keys = LookupKeys(e)
        If keys Is Nothing Then Return result
        For Each key In keys
            Dim bucket As List(Of Entity) = Nothing
            If buckets.TryGetValue(key, bucket) Then result.AddRange(bucket)
        Next
        Return result
    End Function

    ' Lisab objekti indeksisse (objekt, millel pole kindlat kuju või asukohta, jäetakse indeksist välja: ta ei ole kellegi duplikaat).
    Public Sub Add(e As Entity)
        If LookupKeys(e) Is Nothing Then Return
        Dim bucket As List(Of Entity) = Nothing
        If Not buckets.TryGetValue(lastOwnKey, bucket) Then
            bucket = New List(Of Entity)
            buckets(lastOwnKey) = bucket
        End If
        bucket.Add(e)
    End Sub

    Private Function Cell(value As Double) As Long
        Return CLng(Math.Floor(value / size))
    End Function

    ' Lahtrid, kuhu tolerantsi sees olev väärtus võib sattuda (1 või 2 lahtrit). Veidi suurem varu (1%) katab ujukomaümardused tolerantsi piiril.
    Private Function Around(value As Double) As Long()
        Dim low = Cell(value - tolerance * 1.01), high = Cell(value + tolerance * 1.01)
        Return If(low = high, New Long() {low}, New Long() {low, high})
    End Function

    Private Function CellsAround(p As Point) As List(Of (X As Long, Y As Long))
        Dim result As New List(Of (X As Long, Y As Long))
        For Each x In Around(p.X)
            For Each y In Around(p.Y)
                result.Add((x, y))
            Next
        Next
        Return result
    End Function

    Private Function Usable(ParamArray values As Double()) As Boolean
        For Each v In values
            If Not Double.IsFinite(v) OrElse Math.Abs(v) > limit Then Return False
        Next
        Return True
    End Function

    Private Shared Function Mix(ParamArray parts As Long()) As Integer
        Dim h As New HashCode()
        For Each part In parts : h.Add(part) : Next
        Return h.ToHashCode()
    End Function

    ' Järjestatud lahtripaar: sama võti, olenemata sellest, kumb ots on esimene.
    Private Shared Function UnorderedKey(kind As Long, extra As Long, a As (X As Long, Y As Long), b As (X As Long, Y As Long)) As Integer
        If a.X > b.X OrElse (a.X = b.X AndAlso a.Y > b.Y) Then Return Mix(kind, extra, b.X, b.Y, a.X, a.Y)
        Return Mix(kind, extra, a.X, a.Y, b.X, b.Y)
    End Function

    Private Shared Function OrderedKey(kind As Long, extra As Long, a As (X As Long, Y As Long), b As (X As Long, Y As Long)) As Integer
        Return Mix(kind, extra, a.X, a.Y, b.X, b.Y)
    End Function

    ' Arvutab objekti oma võtme (lastOwnKey) ja otsingu võtmed; Nothing, kui objektil pole kindlat kuju.
    Private Function LookupKeys(e As Entity) As List(Of Integer)
        If ReferenceEquals(e, lastEntity) Then Return lastKeys
        lastEntity = e : lastKeys = Nothing
        Dim layer As Long = StringComparer.OrdinalIgnoreCase.GetHashCode(e.Layer)
        Dim keys As New List(Of Integer)
        Select Case e.Kind
            Case "LINE"
                Dim ends = e.Ends()
                If Not Usable(ends(0).X, ends(0).Y, ends(1).X, ends(1).Y) Then Return Nothing
                ' Joont võrreldakse mõlemas suunas.
                Collect(1, layer, ends(0), ends(1), False, keys)
            Case "LWPOLYLINE"
                Dim vertices = e.CadVertices()
                If vertices.Count = 0 Then Return Nothing
                Dim first = New Point(vertices(0).Position.X, vertices(0).Position.Y)
                Dim last = New Point(vertices(vertices.Count - 1).Position.X, vertices(vertices.Count - 1).Position.Y)
                If Not Usable(first.X, first.Y, last.X, last.Y) Then Return Nothing
                ' Sama tipujärjekord või vastupidine: esimene ja viimane tipp mõlemas järjekorras; lisaks tippude arv ja suletus.
                Collect(2, layer * 31 + vertices.Count * 2 + (CInt(e.Number(70)) And 1), first, last, False, keys)
            Case "ARC"
                Dim ends = e.Ends()
                If Not Usable(ends(0).X, ends(0).Y, ends(1).X, ends(1).Y) Then Return Nothing
                ' Kaare alguspunkti võrreldakse alguspunktiga ja lõpp-punkti lõpp-punktiga (otsi ei vahetata).
                Collect(3, layer, ends(0), ends(1), True, keys)
            Case "CIRCLE"
                Dim centre = e.Position, radius = e.Number(40)
                If Not Usable(centre.X, centre.Y, radius) Then Return Nothing
                lastOwnKey = Mix(4, layer, Cell(centre.X), Cell(centre.Y), Cell(radius))
                For Each c In CellsAround(centre)
                    For Each r In Around(radius)
                        keys.Add(Mix(4, layer, c.X, c.Y, r))
                    Next
                Next
            Case Else
                Return Nothing
        End Select
        lastKeys = keys
        Return keys
    End Function

    Private Sub Collect(kind As Long, extra As Long, a As Point, b As Point, ordered As Boolean, keys As List(Of Integer))
        Dim own = (X:=Cell(a.X), Y:=Cell(a.Y)), ownB = (X:=Cell(b.X), Y:=Cell(b.Y))
        lastOwnKey = If(ordered, OrderedKey(kind, extra, own, ownB), UnorderedKey(kind, extra, own, ownB))
        For Each cellA In CellsAround(a)
            For Each cellB In CellsAround(b)
                keys.Add(If(ordered, OrderedKey(kind, extra, cellA, cellB), UnorderedKey(kind, extra, cellA, cellB)))
            Next
        Next
    End Sub
End Class
