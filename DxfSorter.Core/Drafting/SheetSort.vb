Imports System.Collections.Generic
Imports System.Globalization
Imports System.Linq
Imports System.Text.RegularExpressions
Imports DxfSorter.Laser

' 1.40.0 (Jüri 25.12.2026): lehe jooned liikidesse. Kontuur, avad ja paindejooned jäävad; raam ja nurgatempel, mõõdud, telg- ja
' peitjooned ning täited võetakse välja. Kõik, mis välja võeti, jääb alles oma liigi all ja on ühe linnukesega tagasi toodav:
' programm on abivahend, joonestaja kontrollib.
Namespace Drafting

    ''' <summary>Jooniselt loetud paindejoon paberi millimeetrites.</summary>
    Public NotInheritable Class SheetBendLine
        Public Property X1 As Double
        Public Property Y1 As Double
        Public Property X2 As Double
        Public Property Y2 As Double
        Public Property Up As Boolean
        Public Property Angle As Double = Double.NaN
        Public Property Radius As Double = Double.NaN
    End Class

    Public Module SheetSort
        ' Joonte kokkupuutumise viga paberil, mm.
        Private Const Touch As Double = 0.25

        Private ReadOnly NumberText As New Regex("^\(?\s*(\d+\s*[x×]\s*)?(R|Ø|⌀|ø|M|SR|□)?\s*\d{1,5}([.,]\d{1,3})?\s*[°º]?\s*\)?$", RegexOptions.CultureInvariant)

        Private ReadOnly ContourLayer As New Regex("contour|kontuur|kontur|outline|visible|object line", RegexOptions.IgnoreCase Or RegexOptions.CultureInvariant)

        Private Structure Box
            Public MinX As Double, MinY As Double, MaxX As Double, MaxY As Double
            Public Shared Function Empty() As Box
                Return New Box With {.MinX = Double.MaxValue, .MinY = Double.MaxValue, .MaxX = Double.MinValue, .MaxY = Double.MinValue}
            End Function
            Public Shared Function Around(curve As LaserCurve) As Box
                Dim b = curve.Bounds()
                Return New Box With {.MinX = b.MinX, .MinY = b.MinY, .MaxX = b.MaxX, .MaxY = b.MaxY}
            End Function
            Public Function With_(other As Box) As Box
                Return New Box With {.MinX = Math.Min(MinX, other.MinX), .MinY = Math.Min(MinY, other.MinY), .MaxX = Math.Max(MaxX, other.MaxX), .MaxY = Math.Max(MaxY, other.MaxY)}
            End Function
            Public Function Holds(other As Box, slack As Double) As Boolean
                Return other.MinX >= MinX - slack AndAlso other.MaxX <= MaxX + slack AndAlso other.MinY >= MinY - slack AndAlso other.MaxY <= MaxY + slack
            End Function
            Public ReadOnly Property Wide As Double
                Get
                    Return Math.Max(0, MaxX - MinX)
                End Get
            End Property
            Public ReadOnly Property High As Double
                Get
                    Return Math.Max(0, MaxY - MinY)
                End Get
            End Property
            Public ReadOnly Property Diagonal As Double
                Get
                    Return Math.Sqrt(Wide * Wide + High * High)
                End Get
            End Property
        End Structure

        Private Function IsStraight(item As SheetItem) As Boolean
            Return item.Curve.Kind = LaserCurveKind.Line
        End Function

        Private Function Level(item As SheetItem) As Boolean
            Return IsStraight(item) AndAlso Math.Abs(item.Curve.Y1 - item.Curve.Y2) <= 0.08
        End Function

        Private Function Upright(item As SheetItem) As Boolean
            Return IsStraight(item) AndAlso Math.Abs(item.Curve.X1 - item.Curve.X2) <= 0.08
        End Function

        ''' <summary>Punkti kaugus sirglõigust.</summary>
        Private Function Away(x As Double, y As Double, line As LaserCurve) As Double
            Dim dx = line.X2 - line.X1, dy = line.Y2 - line.Y1
            Dim square = dx * dx + dy * dy
            Dim t = If(square <= 0, 0, Math.Max(0, Math.Min(1, ((x - line.X1) * dx + (y - line.Y1) * dy) / square)))
            Return Math.Sqrt((line.X1 + t * dx - x) ^ 2 + (line.Y1 + t * dy - y) ^ 2)
        End Function

        ''' <summary>Jaotab lehe jooned liikidesse ja leiab vaated.</summary>
        Public Sub Classify(scan As SheetScan, Optional bends As IEnumerable(Of SheetBendLine) = Nothing)
            For Each group In scan.Items.Where(Function(one) one.Filled AndAlso Not one.Settled).GroupBy(Function(one) one.Group)
                Dim area = Box.Empty()
                For Each one In group
                    area = area.With_(Box.Around(one.Curve))
                Next
                ' Väike täidetud kujund on mõõdu nool, suur on logo või viirutus.
                For Each one In group
                    one.Role = If(area.Diagonal <= 6, SheetRole.Measure, SheetRole.Fill)
                Next
            Next
            MarkSheet(scan)
            MarkTables(scan)
            ReturnSideViews(scan)
            MarkDashes(scan)
            Dim main = MainStyle(scan)
            MarkMeasures(scan, main)
            MarkLeaders(scan)
            MarkBends(scan, bends)
            MarkAxes(scan)
            MarkLooseLayer(scan)
            MarkLooseBends(scan)
            ReturnOutlines(scan)
            FindViews(scan)
        End Sub

        Private Function Live(scan As SheetScan) As List(Of SheetItem)
            Return scan.Items.Where(Function(one) one.Role = SheetRole.Contour AndAlso Not one.Filled).ToList()
        End Function

        ' ---- Raam ja nurgatempel ----------------------------------------------------------------------------------------------

        Private Sub MarkSheet(scan As SheetScan)
            Dim items = scan.Items.Where(Function(one) Not one.Filled AndAlso (one.Role = SheetRole.Contour OrElse one.Settled)).ToList()
            Dim lines = items.Where(Function(one) Level(one) OrElse Upright(one)).ToList()
            If lines.Count < 4 OrElse scan.Width <= 0 OrElse scan.Height <= 0 Then Return
            Dim boxes = items.ToDictionary(Function(one) one, Function(one) Box.Around(one.Curve))
            Dim wide = scan.Width, high = scan.Height
            ' Lehest kaugele jäänud täpp või joon (CAD-i failis on neid) ei ole raami osa.
            Dim paper As New Box With {.MinX = -0.02 * wide, .MinY = -0.02 * high, .MaxX = 1.02 * wide, .MaxY = 1.02 * high}
            Dim all = Box.Empty()
            For Each one In boxes.Values
                If paper.Holds(one, 0) Then all = all.With_(one)
            Next
            If all.MaxX < all.MinX Then Return
            ' Raami jooned: joonise äärmisel piiril (raam võib olla tükkidest) või pikad serva lähedal. Sisemine raam on lehe servast kuni
            ' 28 mm kaugusel (köiteveeris 20–25 mm) ja selle jooned puutuvad kokku; üksik pikk joon serva lähedal on detaili vaade.
            Dim marginX = Math.Min(0.15 * wide, 28), marginY = Math.Min(0.15 * high, 28)
            Dim candidates As New List(Of (Item As SheetItem, Lying As Boolean, LongOne As Boolean, OnEdge As Boolean))
            For Each one In lines
                Dim b = boxes(one)
                If Level(one) Then
                    candidates.Add((one, True, b.Wide >= 0.6 * wide AndAlso (b.MinY <= marginY OrElse b.MinY >= high - marginY),
                                    all.Wide >= 0.75 * wide AndAlso all.High >= 0.6 * high AndAlso (Math.Abs(b.MinY - all.MinY) <= 0.3 OrElse Math.Abs(b.MinY - all.MaxY) <= 0.3)))
                Else
                    candidates.Add((one, False, b.High >= 0.6 * high AndAlso (b.MinX <= marginX OrElse b.MinX >= wide - marginX),
                                    all.High >= 0.75 * high AndAlso all.Wide >= 0.6 * wide AndAlso (Math.Abs(b.MinX - all.MinX) <= 0.3 OrElse Math.Abs(b.MinX - all.MaxX) <= 0.3)))
                End If
            Next
            candidates.RemoveAll(Function(one) Not one.LongOne AndAlso Not one.OnEdge)
            candidates.RemoveAll(Function(one) Not one.OnEdge AndAlso Not candidates.Any(Function(other) other.Lying <> one.Lying AndAlso Meets(other.Item.Curve, one.Item.Curve)))
            If candidates.Count < 3 Then Return
            ' Nurgatempel (võrk, milles on kiri) on sisemise raami küljes: selle raami sees olevad pikad jooned on detail, ka siis, kui plaat
            ' täidab peaaegu kogu lehe. Ilma nurgatemplita on raam ainult paberi kujuga (1 : 1,414) ristkülik, mille ümber või sees on teine.
            Dim nets = NetsOf(lines, boxes, candidates.Select(Function(one) one.Item).ToList())
            Dim shape = Math.Max(all.Wide, all.High) / Math.Max(0.001, Math.Min(all.Wide, all.High))
            Dim paperShaped = shape >= 1.36 AndAlso shape <= 1.5
            Dim title = nets.Where(Function(mesh)
                                       If mesh.Area.Wide * mesh.Area.High > 0.45 * wide * high Then Return False
                                       Dim rows = mesh.Members.Where(Function(one) Level(one)).Select(Function(one) Math.Round(one.Curve.Y1, 0)).Distinct().Count()
                                       Dim columns = mesh.Members.Where(Function(one) Upright(one)).Select(Function(one) Math.Round(one.Curve.X1, 0)).Distinct().Count()
                                       If WordsIn(scan, mesh.Area) >= 3 Then Return rows >= 2 AndAlso columns >= 1 AndAlso rows + columns >= 4
                                       ' Kiri võib failis olla joontena: siis peab võrk ise nurgatempli moodi olema.
                                       Return scan.Words.Count = 0 AndAlso paperShaped AndAlso rows >= 4 AndAlso columns >= 2 AndAlso mesh.Area.High <= 0.35 * high
                                   End Function).ToList()
            Dim frame As New HashSet(Of SheetItem)(candidates.Where(Function(one) one.OnEdge).Select(Function(one) one.Item))
            Dim held As New Queue(Of (Item As SheetItem, Lying As Boolean, LongOne As Boolean, OnEdge As Boolean))
            If title.Count > 0 Then
                For Each one In candidates
                    If title.Any(Function(mesh) mesh.Members.Any(Function(member) Meets(member.Curve, one.Item.Curve))) Then held.Enqueue(one)
                Next
            Else
                If scan.Words.Count = 0 OrElse Not paperShaped Then Return
                Dim second = candidates.Where(Function(one) one.LongOne AndAlso Not one.OnEdge).ToList()
                If second.Where(Function(one) one.Lying).Count() < 2 OrElse second.Where(Function(one) Not one.Lying).Count() < 2 Then Return
                ' Ilma nurgatemplita: raami vahe on igal küljel sama.
                Dim gaps = second.Select(Function(one) If(one.Lying, Math.Min(one.Item.Curve.Y1 - all.MinY, all.MaxY - one.Item.Curve.Y1), Math.Min(one.Item.Curve.X1 - all.MinX, all.MaxX - one.Item.Curve.X1))).ToList()
                Dim usual = gaps.OrderBy(Function(gap) gap).First()
                For Each one In Enumerable.Range(0, second.Count).Where(Function(index) gaps(index) <= Math.Max(usual * 1.5, usual + 1)).Select(Function(index) second(index))
                    held.Enqueue(one)
                Next
                If held.Count < 3 Then Return
            End If
            ' Sama raami teised küljed puutuvad kokku.
            While held.Count > 0
                Dim current = held.Dequeue()
                frame.Add(current.Item)
                For Each other In candidates
                    If other.Lying <> current.Lying AndAlso Not frame.Contains(other.Item) AndAlso Meets(other.Item.Curve, current.Item.Curve) Then
                        frame.Add(other.Item)
                        held.Enqueue(other)
                    End If
                Next
            End While
            Dim innerLeft = all.MinX, innerRight = all.MaxX, innerBottom = all.MinY, innerTop = all.MaxY
            For Each candidate In candidates.Where(Function(one) one.LongOne AndAlso frame.Contains(one.Item))
                Dim b = boxes(candidate.Item)
                If candidate.Lying Then
                    If b.MinY < (all.MinY + all.MaxY) / 2 Then innerBottom = Math.Max(innerBottom, b.MinY) Else innerTop = Math.Min(innerTop, b.MinY)
                Else
                    If b.MinX < (all.MinX + all.MaxX) / 2 Then innerLeft = Math.Max(innerLeft, b.MinX) Else innerRight = Math.Min(innerRight, b.MinX)
                End If
            Next
            ' Mitmekordse raami vahepealsed jooned on sisemisest väljaspool.
            For Each candidate In candidates.Where(Function(one) Not frame.Contains(one.Item))
                Dim b = boxes(candidate.Item)
                If If(candidate.Lying, b.MinY <= innerBottom + 0.1 OrElse b.MinY >= innerTop - 0.1, b.MinX <= innerLeft + 0.1 OrElse b.MinX >= innerRight - 0.1) Then frame.Add(candidate.Item)
            Next
            Dim seeds = frame.ToList()
            nets = NetsOf(lines, boxes, seeds)
            Dim good = nets.Where(Function(mesh) mesh.Area.Wide * mesh.Area.High <= 0.45 * wide * high AndAlso IsMesh(scan, items, mesh.Area, mesh.Members)).ToList()
            For Each one In seeds
                TakeSheet(one)
            Next
            For Each mesh In good
                For Each one In items
                    If mesh.Area.Holds(boxes(one), 0.3) Then TakeSheet(one)
                Next
            Next
            For Each mesh In nets.Except(good)
                ' Liiga suur võrk (nt nurgatempel koos külgribaga): ainult jooned ise, mitte kõik, mis nende vahele jääb. Raami puutuv
                ' detail (kirjata kujund) jääb alles.
                If WordsIn(scan, mesh.Area) < 3 OrElse mesh.Area.Wide * mesh.Area.High <= 0.45 * wide * high Then Continue For
                For Each one In mesh.Members
                    TakeSheet(one)
                Next
            Next
            ' Raami ääres olevad tsoonide kriipsud ja kiri.
            Dim inner As New Box With {.MinX = innerLeft, .MinY = innerBottom, .MaxX = innerRight, .MaxY = innerTop}
            For Each one In items
                Dim b = boxes(one)
                If Not paper.Holds(b, 0) Then Continue For
                If b.MaxX <= inner.MinX + 0.3 OrElse b.MinX >= inner.MaxX - 0.3 OrElse b.MaxY <= inner.MinY + 0.3 OrElse b.MinY >= inner.MaxY - 0.3 Then TakeSheet(one)
            Next
        End Sub

        ' Raamiga ühendatud püst- ja rõhtjooned rühmadena: nurgatempli ja muudatuste tabeli võrk.
        Private Function NetsOf(lines As List(Of SheetItem), boxes As Dictionary(Of SheetItem, Box), seeds As List(Of SheetItem)) As List(Of (Area As Box, Members As List(Of SheetItem)))
            Dim seedSet As New HashSet(Of SheetItem)(seeds)
            Dim others = lines.Where(Function(one) Not seedSet.Contains(one)).ToList()
            Dim nets As New List(Of (Area As Box, Members As List(Of SheetItem)))
            Dim used As New HashSet(Of SheetItem)
            For Each start In others
                If used.Contains(start) OrElse Not seeds.Any(Function(seed) Meets(start.Curve, seed.Curve)) Then Continue For
                Dim members As New List(Of SheetItem) From {start}
                Dim area = boxes(start)
                used.Add(start)
                Dim waiting As New Queue(Of SheetItem)
                waiting.Enqueue(start)
                While waiting.Count > 0
                    Dim current = waiting.Dequeue()
                    For Each candidate In others
                        If used.Contains(candidate) OrElse Not Meets(current.Curve, candidate.Curve) Then Continue For
                        used.Add(candidate)
                        members.Add(candidate)
                        area = area.With_(boxes(candidate))
                        waiting.Enqueue(candidate)
                    Next
                End While
                nets.Add((area, members))
            Next
            Return nets
        End Function

        Private Function WordsIn(scan As SheetScan, area As Box) As Integer
            Return scan.Words.Where(Function(word) word.X >= area.MinX AndAlso word.X <= area.MaxX AndAlso word.Y >= area.MinY AndAlso word.Y <= area.MaxY).Count()
        End Function

        ' Raami küljes olev võrk on nurgatempel, muudatuste tabel või üksik jupp (tsooni kriips); detail, mis raami puudutab, ei ole.
        Private Function IsMesh(scan As SheetScan, items As List(Of SheetItem), area As Box, members As List(Of SheetItem)) As Boolean
            If members.Count <= 2 OrElse WordsIn(scan, area) >= 3 Then Return True
            If WordsIn(scan, area) = 0 AndAlso items.Any(Function(one) one.Curve.Kind = LaserCurveKind.Circle AndAlso area.Holds(Box.Around(one.Curve), 0)) Then Return False
            Return Math.Min(area.Wide, area.High) <= 20
        End Function

        Private Sub TakeSheet(item As SheetItem)
            item.OnSheet = True
            If item.Role = SheetRole.Contour Then item.Role = SheetRole.Sheet
        End Sub

        ' Puhastaja võtab laseri jaoks välja ka külgvaate. Muudetavale joonisele jääb see alles: kinnine kujund, mis ei ole raami, nurgatempli
        ' ega tabeli osa.
        Private Sub ReturnSideViews(scan As SheetScan)
            Dim waiting = scan.Items.Where(Function(one) one.Settled AndAlso Not one.InBlock AndAlso Not one.Filled AndAlso one.Role = SheetRole.Sheet AndAlso Not one.OnSheet).ToList()
            If waiting.Count < 3 OrElse waiting.Count > 5000 OrElse Not scan.Items.Any(Function(one) one.OnSheet) Then Return
            For Each group In Cluster(waiting.Select(Function(one) one.Curve).ToList(), 1)
                Dim members = group.Select(Function(index) waiting(index)).ToList()
                Dim joined = members.Where(Function(one) one.Curve.Kind <> LaserCurveKind.Circle AndAlso
                                                         members.Any(Function(other) other IsNot one AndAlso Ends(other, one.Curve.X1, one.Curve.Y1) <= 0.1) AndAlso
                                                         members.Any(Function(other) other IsNot one AndAlso Ends(other, one.Curve.X2, one.Curve.Y2) <= 0.1)).ToList()
                Dim whole = Around(members.Select(Function(one) one.Curve))
                If joined.Count < 3 OrElse whole.Diagonal < 12 OrElse Not Around(joined.Select(Function(one) one.Curve)).Holds(whole, 1) Then Continue For
                For Each one In members
                    one.Role = SheetRole.Contour
                Next
            Next
        End Sub

        ' Kas kaks püst-/rõhtjoont puutuvad (ühe ots teise peal või ristumine).
        Private Function Meets(a As LaserCurve, b As LaserCurve) As Boolean
            Return Away(a.X1, a.Y1, b) <= Touch OrElse Away(a.X2, a.Y2, b) <= Touch OrElse Away(b.X1, b.Y1, a) <= Touch OrElse Away(b.X2, b.Y2, a) <= Touch
        End Function

        ' Lahtine tabel (tükiloend, painete tabel): ainult püst- ja rõhtjoontest võrk, mille lahtrites on tekst.
        Private Sub MarkTables(scan As SheetScan)
            Dim items = Live(scan)
            Dim lines = items.Where(Function(one) Level(one) OrElse Upright(one)).ToList()
            If lines.Count > 6000 Then Return
            Dim used As New HashSet(Of SheetItem)
            For Each start In lines
                If used.Contains(start) Then Continue For
                used.Add(start)
                Dim members As New List(Of SheetItem) From {start}
                Dim waiting As New Queue(Of SheetItem)
                waiting.Enqueue(start)
                While waiting.Count > 0
                    Dim current = waiting.Dequeue()
                    For Each candidate In lines
                        If used.Contains(candidate) OrElse Not Meets(current.Curve, candidate.Curve) Then Continue For
                        used.Add(candidate)
                        members.Add(candidate)
                        waiting.Enqueue(candidate)
                    Next
                End While
                Dim rows = members.Where(Function(one) Level(one)).Select(Function(one) Math.Round(one.Curve.Y1, 1)).Distinct().Count()
                Dim columns = members.Where(Function(one) Upright(one)).Select(Function(one) Math.Round(one.Curve.X1, 1)).Distinct().Count()
                If rows < 3 OrElse columns < 3 Then Continue For
                Dim area = Box.Empty()
                For Each one In members
                    area = area.With_(Box.Around(one.Curve))
                Next
                Dim words = scan.Words.Where(Function(word) word.X >= area.MinX AndAlso word.X <= area.MaxX AndAlso word.Y >= area.MinY AndAlso word.Y <= area.MaxY).Count()
                If words < Math.Max(4, (rows - 1) * (columns - 1) * 0.5) Then Continue For
                If Not LooksWritten(scan, items, members, area) Then Continue For
                For Each one In items
                    If area.Holds(Box.Around(one.Curve), 0.3) Then one.Role = SheetRole.Sheet
                Next
            Next
        End Sub

        ' Tabeli read on madalad ja enamikus ridades on kiri; ringe ega kaari tabelis ei ole. Detail, mille sees on märkus või mõõtude arvud,
        ' (püst- ja rõhtjooned, avad, ümardused) ei ole tabel.
        Private Function LooksWritten(scan As SheetScan, items As List(Of SheetItem), members As List(Of SheetItem), area As Box) As Boolean
            If items.Any(Function(one) Not IsStraight(one) AndAlso area.Holds(Box.Around(one.Curve), 0.3)) Then Return False
            Dim levels = members.Where(Function(one) Level(one)).Select(Function(one) one.Curve.Y1).OrderBy(Function(y) y).ToList()
            Dim edges As New List(Of Double)
            For Each y In levels
                If edges.Count = 0 OrElse y - edges(edges.Count - 1) > 0.3 Then edges.Add(y)
            Next
            Dim rows = edges.Count - 1, low = 0, written = 0
            For index = 1 To edges.Count - 1
                Dim bottom = edges(index - 1), top = edges(index)
                If top - bottom <= 16 Then low += 1
                If scan.Words.Any(Function(word) word.X >= area.MinX AndAlso word.X <= area.MaxX AndAlso word.Y >= bottom AndAlso word.Y <= top) Then written += 1
            Next
            Return rows >= 2 AndAlso low >= 0.7 * rows AndAlso written >= 0.6 * rows
        End Function

        ' ---- Peitjooned ja teljed ---------------------------------------------------------------------------------------------

        Private Sub MarkDashes(scan As SheetScan)
            For Each one In Live(scan)
                If one.DashDot Then
                    one.Role = SheetRole.Axis
                ElseIf one.Dashed Then
                    one.Role = SheetRole.Hidden
                End If
            Next
            ' Katkendjoon, mille iga kriips on omaette joon (Autodesk Inventor): samal sirgel võrdsete vahedega lühikesed kriipsud, mille
            ' otsad ei puutu millegagi kokku.
            Dim items = Live(scan)
            Dim ends As New Dictionary(Of (Integer, Integer), List(Of (X As Double, Y As Double, Owner As SheetItem)))
            For Each one In items
                If one.Curve.Kind = LaserCurveKind.Circle Then Continue For
                For Each place In {(X:=one.Curve.X1, Y:=one.Curve.Y1), (X:=one.Curve.X2, Y:=one.Curve.Y2)}
                    Dim key = (CInt(Math.Floor(place.X)), CInt(Math.Floor(place.Y)))
                    Dim list As List(Of (X As Double, Y As Double, Owner As SheetItem)) = Nothing
                    If Not ends.TryGetValue(key, list) Then
                        list = New List(Of (X As Double, Y As Double, Owner As SheetItem))
                        ends(key) = list
                    End If
                    list.Add((place.X, place.Y, one))
                Next
            Next
            Dim free = Function(x As Double, y As Double, owner As SheetItem) As Boolean
                           For i = -1 To 1
                               For j = -1 To 1
                                   Dim list As List(Of (X As Double, Y As Double, Owner As SheetItem)) = Nothing
                                   If ends.TryGetValue((CInt(Math.Floor(x)) + i, CInt(Math.Floor(y)) + j), list) AndAlso
                                      list.Any(Function(other) other.Owner IsNot owner AndAlso Math.Abs(other.X - x) <= 0.15 AndAlso Math.Abs(other.Y - y) <= 0.15) Then Return False
                               Next
                           Next
                           Return True
                       End Function
            Dim shorts = items.Where(Function(one) IsStraight(one) AndAlso one.Curve.Length() <= 12).ToList()
            Dim keyed = shorts.Select(Function(one)
                                          Dim angle = Math.Atan2(one.Curve.Y2 - one.Curve.Y1, one.Curve.X2 - one.Curve.X1)
                                          If angle < -0.0087 Then angle += Math.PI
                                          If angle >= Math.PI - 0.0087 Then angle -= Math.PI
                                          Dim ux = Math.Cos(angle), uy = Math.Sin(angle)
                                          Dim s1 = one.Curve.X1 * ux + one.Curve.Y1 * uy, s2 = one.Curve.X2 * ux + one.Curve.Y2 * uy
                                          Return (Item:=one, Style:=one.Style, Angle:=angle, Offset:=(one.Curve.X1 + one.Curve.X2) / 2 * -uy + (one.Curve.Y1 + one.Curve.Y2) / 2 * ux, From:=Math.Min(s1, s2), Upto:=Math.Max(s1, s2))
                                      End Function).ToList()
            For Each family In keyed.GroupBy(Function(one) (one.Style, CInt(Math.Round(one.Angle * 180 / Math.PI))))
                Dim sorted = family.OrderBy(Function(one) one.Offset).ToList()
                Dim index = 0
                While index < sorted.Count
                    Dim upto = index
                    While upto + 1 < sorted.Count AndAlso sorted(upto + 1).Offset - sorted(upto).Offset <= 0.08
                        upto += 1
                    End While
                    Dim row = sorted.GetRange(index, upto - index + 1).OrderBy(Function(one) one.From).ToList()
                    index = upto + 1
                    Dim first = 0
                    While first < row.Count
                        Dim last = first
                        While last + 1 < row.Count AndAlso row(last + 1).From - row(last).Upto >= 0.15 AndAlso row(last + 1).From - row(last).Upto <= 4
                            last += 1
                        End While
                        Dim run = row.GetRange(first, last - first + 1)
                        first = last + 1
                        If run.Count < 4 Then Continue While
                        Dim gaps = Enumerable.Range(1, run.Count - 1).Select(Function(i) run(i).From - run(i - 1).Upto).ToList()
                        If gaps.Max() > 2.2 * gaps.Min() + 0.15 Then Continue While
                        Dim loose = run.Skip(1).Take(run.Count - 2).All(Function(one) free(one.Item.Curve.X1, one.Item.Curve.Y1, one.Item) AndAlso free(one.Item.Curve.X2, one.Item.Curve.Y2, one.Item))
                        If Not loose Then Continue While
                        Dim sizes = run.Skip(1).Take(run.Count - 2).Select(Function(one) one.Upto - one.From).ToList()
                        Dim role = If(sizes.Max() > 2.5 * sizes.Min() + 0.2, SheetRole.Axis, SheetRole.Hidden)
                        For Each one In run
                            one.Item.Role = role
                        Next
                    End While
                End While
            Next
        End Sub

        ' Ava telgrist: rõht- ja püstjooned (või kaldu joon, mille keskkoht on ava keskpunktis), mis ei ulatu avast kaugele. Rist võib olla ka
        ' tükkidena: keskelt servani ja servast välja. Kontuuri joone ots puutub alati joont, mis risti juurde ei kuulu.
        Private Sub MarkAxes(scan As SheetScan)
            Dim items = Live(scan)
            Dim rings = items.Where(Function(one) one.Curve.Kind = LaserCurveKind.Circle).ToList()
            If rings.Count = 0 OrElse rings.Count > 4000 Then Return
            Dim lines = items.Where(Function(one) IsStraight(one)).ToList()
            For Each ring In rings
                Dim r = ring.Curve.Radius, cx = ring.Curve.CX, cy = ring.Curve.CY
                Dim cross = lines.Where(Function(line)
                                            If line.Role <> SheetRole.Contour Then Return False
                                            Dim c = line.Curve, length = c.Length()
                                            Dim mx = (c.X1 + c.X2) / 2 - cx, my = (c.Y1 + c.Y2) / 2 - cy
                                            If Math.Abs(mx) <= 0.3 AndAlso Math.Abs(my) <= 0.3 AndAlso length <= 2 * r + 14 Then Return True
                                            Return (Level(line) AndAlso Math.Abs(my) <= 0.1 OrElse Upright(line) AndAlso Math.Abs(mx) <= 0.1) AndAlso Math.Max(Math.Abs(mx), Math.Abs(my)) + length / 2 <= r + 7
                                        End Function).ToList()
                Dim before = -1
                While cross.Count > 0 AndAlso cross.Count <> before
                    before = cross.Count
                    Dim kept As New HashSet(Of SheetItem)(cross)
                    Dim loose = Function(x As Double, y As Double) Math.Abs(x - cx) <= 0.1 AndAlso Math.Abs(y - cy) <= 0.1 OrElse
                                                                   Not lines.Any(Function(other) other.Role = SheetRole.Contour AndAlso Not kept.Contains(other) AndAlso Ends(other, x, y) <= 0.1)
                    cross = cross.Where(Function(line) loose(line.Curve.X1, line.Curve.Y1) AndAlso loose(line.Curve.X2, line.Curve.Y2)).ToList()
                End While
                For Each line In cross
                    line.Role = SheetRole.Axis
                Next
            Next
        End Sub

        ' Detail võib olla joonestatud katkendjoonega: kinnine kujund, mida ükski pidevjoonega kujund ei ümbritse, on väliskontuur, mitte peitjoon.
        Private Sub ReturnOutlines(scan As SheetScan)
            Dim dashed = scan.Items.Where(Function(one) one.Role = SheetRole.Hidden AndAlso Not one.Filled AndAlso Not one.Settled).ToList()
            If dashed.Count < 1 OrElse dashed.Count > 4000 Then Return
            Dim solid = Live(scan).Select(Function(one) Box.Around(one.Curve)).ToList()
            For Each group In Cluster(dashed.Select(Function(one) one.Curve).ToList(), 1)
                Dim members = group.Select(Function(index) dashed(index)).ToList()
                Dim area = Around(members.Select(Function(one) one.Curve))
                If area.Wide < 5 OrElse area.High < 5 Then Continue For
                Dim outside = members.Where(Function(one)
                                                Dim b = Box.Around(one.Curve)
                                                Return Math.Abs(b.MinX - area.MinX) < 0.1 OrElse Math.Abs(b.MaxX - area.MaxX) < 0.1 OrElse Math.Abs(b.MinY - area.MinY) < 0.1 OrElse Math.Abs(b.MaxY - area.MaxY) < 0.1
                                            End Function).ToList()
                If Not (Closed(members) OrElse members.Any(Function(one) one.Curve.Kind = LaserCurveKind.Circle AndAlso one.Curve.Radius * 2 >= area.Wide - 0.1)) OrElse outside.Count = 0 Then Continue For
                If solid.Any(Function(b) Not area.Holds(b, 0.1) AndAlso b.MinX <= area.MaxX AndAlso b.MaxX >= area.MinX AndAlso b.MinY <= area.MaxY AndAlso b.MaxY >= area.MinY) Then Continue For
                Dim home = Around(solid.Where(Function(b) area.Holds(b, 0.1)).Select(Function(b) New LaserCurve With {.Kind = LaserCurveKind.Line, .X1 = b.MinX, .Y1 = b.MinY, .X2 = b.MaxX, .Y2 = b.MaxY}).DefaultIfEmpty(members(0).Curve))
                If home.Wide >= area.Wide - 0.1 AndAlso home.High >= area.High - 0.1 Then Continue For
                For Each one In members
                    one.Role = SheetRole.Contour
                Next
            Next
        End Sub

        ' Kihil CONTOUR (kontuur, outline, visible …) on detail ise ja kihil 0 ainult selle vormistus: viitejooned, märgid, lahti võetud mõõdud.
        Private Sub MarkLooseLayer(scan As SheetScan)
            Dim items = Live(scan)
            Dim named = items.Where(Function(one) ContourLayer.IsMatch(If(one.Layer, ""))).ToList()
            If named.Count < 3 OrElse named.Sum(Function(one) one.Curve.Length()) < 0.4 * items.Sum(Function(one) one.Curve.Length()) Then Return
            Dim plain = items.Where(Function(one) one.Layer = "0").ToList()
            Dim holes = Openings(scan, plain, named)
            For Each one In plain
                If Not holes.Contains(one) Then one.Role = SheetRole.Measure
            Next
        End Sub

        ' Avad kontuuri sees: ringid ja lihtsad kinnised kujundid (iga ots puutub täpselt ühte teist otsa). Kirjaga ring on positsiooni
        ' number, väike täidetud või lahtine kolmnurk on nool.
        Private Function Openings(scan As SheetScan, items As List(Of SheetItem), contour As List(Of SheetItem)) As HashSet(Of SheetItem)
            Dim result As New HashSet(Of SheetItem)
            If items.Count = 0 OrElse contour.Count = 0 Then Return result
            Dim homes = Cluster(contour.Select(Function(one) one.Curve).ToList(), 1).Select(Function(group) Around(group.Select(Function(index) contour(index).Curve))).Where(Function(area) area.Wide > 0.5 AndAlso area.High > 0.5).ToList()
            Dim within = Function(area As Box) homes.Any(Function(home) home.Holds(area, 0.05)) AndAlso Not scan.Words.Any(Function(word) word.X >= area.MinX AndAlso word.X <= area.MaxX AndAlso word.Y >= area.MinY AndAlso word.Y <= area.MaxY AndAlso word.Height * 4 > area.High)
            For Each ring In items.Where(Function(one) one.Curve.Kind = LaserCurveKind.Circle)
                If within(Box.Around(ring.Curve)) Then result.Add(ring)
            Next
            Dim lines = items.Where(Function(one) one.Curve.Kind <> LaserCurveKind.Circle AndAlso one.Curve.Length() > 0.05).ToList()
            If lines.Count > 8000 Then Return result
            Dim used As New HashSet(Of SheetItem)
            For Each start In lines
                If used.Contains(start) Then Continue For
                Dim group As New List(Of SheetItem) From {start}
                used.Add(start)
                Dim simple = True
                Dim index = 0
                While index < group.Count
                    Dim one = group(index)
                    For Each spot In {(X:=one.Curve.X1, Y:=one.Curve.Y1), (X:=one.Curve.X2, Y:=one.Curve.Y2)}
                        Dim near = lines.Where(Function(other) other IsNot one AndAlso Ends(other, spot.X, spot.Y) <= 0.05).ToList()
                        If near.Count <> 1 Then simple = False
                        For Each other In near
                            If used.Add(other) Then group.Add(other)
                        Next
                    Next
                    index += 1
                    If group.Count > 400 Then simple = False : Exit While
                End While
                If Not simple OrElse group.Count < 2 Then Continue For
                Dim area = Around(group.Select(Function(one) one.Curve))
                If group.Count = 3 AndAlso area.Diagonal <= 5 AndAlso group.All(AddressOf IsStraight) Then Continue For
                If within(area) Then result.UnionWith(group)
            Next
            Return result
        End Function

        ' Kriipspunktjoon, mille mõlemad otsad on kontuuri servas, on märkimata paindejoon (sümmeetriatelg ulatub kontuurist üle ja ava telg
        ' läbib ava). Nurka ei ole teada: joonisel jääb sellele küsimärk ja joonestaja annab nurga ise.
        Private Sub MarkLooseBends(scan As SheetScan)
            Dim outline = Live(scan)
            If outline.Count = 0 OrElse outline.Count > 20000 Then Return
            Dim rings = outline.Where(Function(one) one.Curve.Kind = LaserCurveKind.Circle).ToList()
            For Each line In scan.Items.Where(Function(one) one.Role = SheetRole.Axis AndAlso one.DashDot AndAlso IsStraight(one) AndAlso one.Curve.Length() >= 5).ToList()
                Dim c = line.Curve
                Dim onEdge = Function(x As Double, y As Double) outline.Any(Function(one) IsStraight(one) AndAlso Away(x, y, one.Curve) <= 0.2)
                If Not onEdge(c.X1, c.Y1) OrElse Not onEdge(c.X2, c.Y2) Then Continue For
                If rings.Any(Function(ring) Away(ring.Curve.CX, ring.Curve.CY, c) <= 0.2) Then Continue For
                line.Role = SheetRole.Bend
                line.Angle = Double.NaN
            Next
        End Sub

        Private Function Ends(item As SheetItem, x As Double, y As Double) As Double
            Return Math.Min(Math.Sqrt((item.Curve.X1 - x) ^ 2 + (item.Curve.Y1 - y) ^ 2), Math.Sqrt((item.Curve.X2 - x) ^ 2 + (item.Curve.Y2 - y) ^ 2))
        End Function

        ' ---- Mõõdud -----------------------------------------------------------------------------------------------------------

        ''' <summary>Kontuuri joonestiil: kõige jämedam ja tumedam, mida on lehel piisavalt.</summary>
        Private Function MainStyle(scan As SheetScan) As Long
            Dim styles = Live(scan).GroupBy(Function(one) one.Style).Select(Function(g) (Style:=g.Key, Length:=g.Sum(Function(one) one.Curve.Length()), g.First().Weight, g.First().Colour)).ToList()
            If styles.Count = 0 Then Return -1
            Dim total = styles.Sum(Function(one) one.Length)
            Return styles.Where(Function(one) one.Length >= 0.12 * total).OrderByDescending(Function(one) Math.Round(one.Weight, 2)).ThenBy(Function(one) Brightness(one.Colour)).
                ThenByDescending(Function(one) one.Length).Select(Function(one) one.Style).DefaultIfEmpty(styles(0).Style).First()
        End Function

        Private Function Brightness(colour As Integer) As Integer
            Return (colour \ 65536) + ((colour \ 256) Mod 256) + (colour Mod 256)
        End Function

        Private Sub MarkMeasures(scan As SheetScan, main As Long)
            Dim items = Live(scan)
            Dim lines = items.Where(Function(one) IsStraight(one)).ToList()
            If lines.Count = 0 Then Return
            Dim numbers = scan.Words.Where(Function(word) NumberText.IsMatch(word.Value.Trim())).ToList()
            Dim smallLines = lines.Where(Function(one) one.Curve.Length() <= 5).ToList()
            Dim fills = scan.Items.Where(Function(one) one.Filled AndAlso one.Role = SheetRole.Measure).ToList()
            ' Nool joone otsas: lühikesed jooned või täidetud kolmnurk, mille tipp on joone otsas ja mis on joonega peaaegu ühes suunas.
            Dim heads = Function(x As Double, y As Double, line As SheetItem) As List(Of SheetItem)
                            Dim ux = line.Curve.X2 - line.Curve.X1, uy = line.Curve.Y2 - line.Curve.Y1
                            Dim size = Math.Max(0.000001, Math.Sqrt(ux * ux + uy * uy))
                            Return smallLines.Concat(fills).Where(Function(one)
                                                                      If one Is line OrElse Ends(one, x, y) > 0.35 Then Return False
                                                                      If one.Filled Then Return True
                                                                      Dim vx = one.Curve.X2 - one.Curve.X1, vy = one.Curve.Y2 - one.Curve.Y1
                                                                      Dim other = Math.Sqrt(vx * vx + vy * vy)
                                                                      If other < 0.5 Then Return False
                                                                      Dim cross = Math.Abs(vx * uy - vy * ux) / other / size
                                                                      Return cross >= 0.05 AndAlso cross <= 0.6
                                                                  End Function).ToList()
                        End Function
            Dim votes As New Dictionary(Of Long, Integer)
            Dim found As New List(Of (Line As SheetItem, Heads As List(Of SheetItem)))
            For Each word In numbers
                Dim h = Math.Max(1.2, word.Height)
                For Each line In lines
                    Dim length = line.Curve.Length()
                    If length < h Then Continue For
                    If Away(word.X, word.Y, line.Curve) > h * 2.2 + word.Width / 2 * If(Aligned(word, line.Curve), 0, 1) Then Continue For
                    Dim marks = heads(line.Curve.X1, line.Curve.Y1, line).Concat(heads(line.Curve.X2, line.Curve.Y2, line)).ToList()
                    If marks.Count < 2 Then Continue For
                    found.Add((line, marks))
                    votes(line.Style) = If(votes.ContainsKey(line.Style), votes(line.Style), 0) + 1
                Next
            Next
            For Each style In votes.Keys.Where(Function(key) key <> main).ToList()
                ' Ava võib olla joonestatud sama peene joonega kui mõõdud: ring ja kinnine kujund (piluauk) kontuuri sees jäävad alles.
                Dim same = items.Where(Function(one) one.Style = style AndAlso one.Role = SheetRole.Contour).ToList()
                Dim holes = Openings(scan, same, items.Where(Function(one) one.Style = main).ToList())
                For Each one In same
                    If Not holes.Contains(one) Then one.Role = SheetRole.Measure
                Next
            Next
            ' Mõõt sama jämeda joonega kui kontuur (AutoCAD ilma joonepaksusteta): ainult mõõtjoon ise, selle nooled ja abijooned.
            For Each pair In found.Where(Function(one) one.Line.Style = main)
                pair.Line.Role = SheetRole.Measure
                For Each head In pair.Heads
                    head.Role = SheetRole.Measure
                Next
                Dim c = pair.Line.Curve
                For Each place In {(X:=c.X1, Y:=c.Y1), (X:=c.X2, Y:=c.Y2)}
                    For Each other In lines
                        If other Is pair.Line OrElse other.Role <> SheetRole.Contour Then Continue For
                        If Away(place.X, place.Y, other.Curve) > 0.2 Then Continue For
                        Dim o = other.Curve
                        Dim cosine = Math.Abs((o.X2 - o.X1) * (c.X2 - c.X1) + (o.Y2 - o.Y1) * (c.Y2 - c.Y1)) / Math.Max(0.000001, o.Length() * c.Length())
                        If cosine > 0.05 Then Continue For
                        Dim d1 = Math.Sqrt((o.X1 - place.X) ^ 2 + (o.Y1 - place.Y) ^ 2), d2 = Math.Sqrt((o.X2 - place.X) ^ 2 + (o.Y2 - place.Y) ^ 2)
                        ' Abijoon ulatub mõõtjoonest paar millimeetrit üle ja see ots on vaba; kontuuri joonel ei ole vabu otsi.
                        If Math.Min(d1, d2) > 4 OrElse Math.Min(d1, d2) < 0.3 Then Continue For
                        Dim tipX = If(d1 > d2, o.X2, o.X1), tipY = If(d1 > d2, o.Y2, o.Y1)
                        If lines.Any(Function(one) one IsNot other AndAlso one.Role = SheetRole.Contour AndAlso Ends(one, tipX, tipY) <= 0.1) Then Continue For
                        other.Role = SheetRole.Measure
                    Next
                Next
            Next
        End Sub

        ' Viitejoon: algab täidetud noolest ja lõpeb vabalt (riiuliga või ilma). Kontuuri joonel vaba otsa ei ole.
        Private Sub MarkLeaders(scan As SheetScan)
            Dim arrows = scan.Items.Where(Function(one) one.Filled AndAlso one.Role = SheetRole.Measure).GroupBy(Function(one) one.Group).Select(Function(g) Around(g.Select(Function(one) one.Curve))).ToList()
            Dim lines = Live(scan).Where(Function(one) IsStraight(one)).ToList()
            If arrows.Count = 0 OrElse arrows.Count > 2000 OrElse lines.Count > 20000 Then Return
            Dim live_ = Live(scan)
            For Each arrow In arrows
                Dim near = Function(x As Double, y As Double) x >= arrow.MinX - 0.3 AndAlso x <= arrow.MaxX + 0.3 AndAlso y >= arrow.MinY - 0.3 AndAlso y <= arrow.MaxY + 0.3
                For Each start In lines
                    If start.Role <> SheetRole.Contour Then Continue For
                    Dim c = start.Curve
                    Dim first = near(c.X1, c.Y1)
                    If first = near(c.X2, c.Y2) Then Continue For
                    Dim x0 = If(first, c.X1, c.X2), y0 = If(first, c.Y1, c.Y2)
                    Dim chain As New List(Of SheetItem) From {start}
                    Dim partners = live_.Where(Function(other) other IsNot start AndAlso other.Role = SheetRole.Contour AndAlso other.Curve.Kind <> LaserCurveKind.Circle AndAlso Ends(other, x0, y0) <= 0.1).Take(2).ToList()
                    If partners.Count > 0 Then
                        ' Läbi ava minev viitejoon on noole kohal kaheks tehtud: samal sirgel jätk, mis lõpeb vabalt.
                        Dim p = partners(0).Curve
                        If partners.Count > 1 OrElse p.Kind <> LaserCurveKind.Line OrElse Math.Abs((p.X2 - p.X1) * (c.Y2 - c.Y1) - (p.Y2 - p.Y1) * (c.X2 - c.X1)) > 0.01 * p.Length() * c.Length() Then Continue For
                        If p.Length() > c.Length() OrElse live_.Any(Function(other) other IsNot start AndAlso other IsNot partners(0) AndAlso other.Curve.Kind <> LaserCurveKind.Circle AndAlso Math.Min(Ends(other, p.X1, p.Y1), Ends(other, p.X2, p.Y2)) <= 0.1) Then Continue For
                        chain.Add(partners(0))
                    End If
                    Dim x = If(first, c.X2, c.X1), y = If(first, c.Y2, c.Y1)
                    Dim loose = False
                    Do While chain.Count <= 5
                        Dim px = x, py = y
                        Dim touching = live_.Where(Function(other) other.Role = SheetRole.Contour AndAlso Not chain.Contains(other) AndAlso Reaches(other.Curve, px, py)).Take(2).ToList()
                        loose = touching.Count = 0
                        If touching.Count <> 1 OrElse Not IsStraight(touching(0)) OrElse Ends(touching(0), px, py) > 0.1 Then Exit Do
                        Dim further = touching(0).Curve
                        chain.Add(touching(0))
                        Dim turned = Math.Abs(further.X1 - px) <= 0.1 AndAlso Math.Abs(further.Y1 - py) <= 0.1
                        x = If(turned, further.X2, further.X1)
                        y = If(turned, further.Y2, further.Y1)
                    Loop
                    If Not loose Then Continue For
                    For Each one In chain
                        one.Role = SheetRole.Measure
                    Next
                Next
            Next
        End Sub

        Private Function Reaches(curve As LaserCurve, x As Double, y As Double) As Boolean
            If curve.Kind = LaserCurveKind.Line Then Return Away(x, y, curve) <= 0.1
            If Math.Abs(Math.Sqrt((x - curve.CX) ^ 2 + (y - curve.CY) ^ 2) - curve.Radius) > 0.1 Then Return False
            If curve.Kind = LaserCurveKind.Circle Then Return True
            Dim b = curve.Bounds()
            Return x >= b.MinX - 0.1 AndAlso x <= b.MaxX + 0.1 AndAlso y >= b.MinY - 0.1 AndAlso y <= b.MaxY + 0.1
        End Function

        Private Function Aligned(word As SheetWord, line As LaserCurve) As Boolean
            Dim angle = Math.Atan2(line.Y2 - line.Y1, line.X2 - line.X1) * 180 / Math.PI
            Dim turned = Math.Abs(((angle - word.Angle) Mod 180 + 180) Mod 180)
            Return Math.Min(turned, 180 - turned) <= 5
        End Function

        ' ---- Paindejooned -----------------------------------------------------------------------------------------------------

        Private Sub MarkBends(scan As SheetScan, bends As IEnumerable(Of SheetBendLine))
            If bends Is Nothing Then Return
            For Each fold In bends
                Dim axis As New LaserCurve With {.Kind = LaserCurveKind.Line, .X1 = fold.X1, .Y1 = fold.Y1, .X2 = fold.X2, .Y2 = fold.Y2}
                If axis.Length() < 1 Then Continue For
                Dim onIt = scan.Items.Where(Function(one) IsStraight(one) AndAlso Not one.Filled AndAlso one.Role <> SheetRole.Sheet AndAlso one.Role <> SheetRole.Bend AndAlso
                                                          Away(one.Curve.X1, one.Curve.Y1, axis) <= 0.3 AndAlso Away(one.Curve.X2, one.Curve.Y2, axis) <= 0.3).ToList()
                Dim pattern = onIt.FirstOrDefault()
                For Each one In onIt
                    scan.Items.Remove(one)
                Next
                scan.Items.Add(New SheetItem With {.Curve = axis, .Colour = If(pattern Is Nothing, 0, pattern.Colour), .Weight = If(pattern Is Nothing, 0.18, pattern.Weight), .Role = SheetRole.Bend,
                                                   .Up = fold.Up, .Angle = fold.Angle, .Radius = fold.Radius})
            Next
        End Sub

        ' ---- Vaated -----------------------------------------------------------------------------------------------------------

        Private Function Around(curves As IEnumerable(Of LaserCurve)) As Box
            Dim area = Box.Empty()
            For Each curve In curves
                area = area.With_(Box.Around(curve))
            Next
            Return area
        End Function

        ''' <summary>Jooned vaadete kaupa: mis paberil üle umbes 2 mm lahus on, on eri vaade; kontuuri sees olevad avad kuuluvad kontuuri juurde.
        ''' factor = mitu joonise millimeetrit on üks paberi millimeeter. Suurim vaade on esimene.</summary>
        Public Function Cluster(curves As IReadOnlyList(Of LaserCurve), factor As Double) As List(Of List(Of Integer))
            Dim parent = Enumerable.Range(0, curves.Count).ToArray()
            Dim root As Func(Of Integer, Integer) = Function(index)
                                                        While parent(index) <> index
                                                            parent(index) = parent(parent(index))
                                                            index = parent(index)
                                                        End While
                                                        Return index
                                                    End Function
            ' Jooned, mille punktid on samas või naaberruudus, on üks vaade.
            Dim cell = Math.Max(0.000001, factor)
            Dim grid As New Dictionary(Of (Long, Long), Integer)
            For index = 0 To curves.Count - 1
                Dim curve = curves(index)
                Dim pieces = CInt(Math.Max(1, Math.Min(3000, Math.Ceiling(curve.Length() / (cell * 0.8)))))
                For part = 0 To pieces
                    Dim place = curve.PointAt(part / pieces)
                    Dim gx = CLng(Math.Floor(place.X / cell)), gy = CLng(Math.Floor(place.Y / cell))
                    For i = -1 To 1
                        For j = -1 To 1
                            Dim other = 0
                            If grid.TryGetValue((gx + i, gy + j), other) Then
                                Dim a = root(index), b = root(other)
                                If a <> b Then parent(a) = b
                            End If
                        Next
                    Next
                    grid((gx, gy)) = index
                Next
            Next
            Dim groups = Enumerable.Range(0, curves.Count).GroupBy(Function(index) root(index)).Select(Function(g) (Area:=Around(g.Select(Function(index) curves(index))), Members:=g.ToList())).
                OrderByDescending(Function(g) g.Area.Wide * g.Area.High + g.Area.Diagonal * cell).ToList()
            Dim result As New List(Of (Area As Box, Members As List(Of Integer)))
            For Each group In groups
                Dim home = result.FirstOrDefault(Function(one) one.Area.Holds(group.Area, 0.5 * cell))
                If home.Members Is Nothing Then result.Add(group) Else home.Members.AddRange(group.Members)
            Next
            Return result.Select(Function(one) one.Members).ToList()
        End Function

        ' Kas joontest saab vähemalt ühe kinnise ringi (igal otsal on naaber).
        Private Function Closed(members As List(Of SheetItem)) As Boolean
            If members.Count < 3 Then Return False
            If members.Count > 60 Then Return ClosedMany(members)
            Return members.All(Function(one) members.Any(Function(other) other IsNot one AndAlso Ends(other, one.Curve.X1, one.Curve.Y1) <= 0.1) AndAlso
                                                 members.Any(Function(other) other IsNot one AndAlso Ends(other, one.Curve.X2, one.Curve.Y2) <= 0.1))
        End Function

        ' Sama paljude joontega: otsad ruudustikus (20 000 joonega oli iga paari võrdlemine poolteist minutit).
        Private Function ClosedMany(members As List(Of SheetItem)) As Boolean
            Dim cells As New Dictionary(Of (Long, Long), List(Of (Owner As Integer, X As Double, Y As Double)))
            Dim cell = Function(x As Double, y As Double) (CLng(Math.Floor(x * 10)), CLng(Math.Floor(y * 10)))
            For index = 0 To members.Count - 1
                Dim curve = members(index).Curve
                For Each spot In {(curve.X1, curve.Y1), (curve.X2, curve.Y2)}
                    Dim key = cell(spot.Item1, spot.Item2)
                    Dim list As List(Of (Owner As Integer, X As Double, Y As Double)) = Nothing
                    If Not cells.TryGetValue(key, list) Then
                        list = New List(Of (Owner As Integer, X As Double, Y As Double))
                        cells(key) = list
                    End If
                    list.Add((index, spot.Item1, spot.Item2))
                Next
            Next
            Dim touched = Function(owner As Integer, x As Double, y As Double) As Boolean
                              Dim key = cell(x, y)
                              For i = -1 To 1
                                  For j = -1 To 1
                                      Dim list As List(Of (Owner As Integer, X As Double, Y As Double)) = Nothing
                                      If cells.TryGetValue((key.Item1 + i, key.Item2 + j), list) AndAlso list.Any(Function(one) one.Owner <> owner AndAlso (one.X - x) ^ 2 + (one.Y - y) ^ 2 <= 0.01) Then Return True
                                  Next
                              Next
                              Return False
                          End Function
            For index = 0 To members.Count - 1
                Dim curve = members(index).Curve
                If Not touched(index, curve.X1, curve.Y1) OrElse Not touched(index, curve.X2, curve.Y2) Then Return False
            Next
            Return True
        End Function

        ''' <summary>CAD-i joonise leht: pikkade püst- ja rõhtjoonte ümbris (raam); ilma nendeta kõigi joonte ümbris. Tulemus joonise ühikutes.</summary>
        Public Function PageOf(curves As IEnumerable(Of LaserCurve)) As (MinX As Double, MinY As Double, Width As Double, Height As Double)
            Dim lines = curves.Where(Function(one) one.Kind = LaserCurveKind.Line AndAlso (Math.Abs(one.X1 - one.X2) <= 0.001 * one.Length() OrElse Math.Abs(one.Y1 - one.Y2) <= 0.001 * one.Length())).ToList()
            Dim longest = lines.Select(Function(one) one.Length()).DefaultIfEmpty(0).Max()
            Dim frame = FrameOf(lines, longest)
            If frame.Wide > 0 Then Return (frame.MinX, frame.MinY, frame.Wide, frame.High)
            Dim area = Around(If(longest > 0, lines.Where(Function(one) one.Length() >= 0.5 * longest), curves))
            Return (area.MinX, area.MinY, area.Wide, area.High)
        End Function

        ' Suurim ristkülik, mille küljed on paberi kujuga (A-formaat, 1 : 1,414) ja mille nurgad on kinni: joonise raam. Detail või laotus
        ' võib olla ka raamist väljas (kliendi joonisel on nii). Tühi, kui sellist ei ole.
        Private Function FrameOf(lines As List(Of LaserCurve), longest As Double) As Box
            Dim best As Box = Nothing
            Dim slack = 0.004 * longest
            Dim lying = lines.Where(Function(one) Math.Abs(one.Y1 - one.Y2) < Math.Abs(one.X1 - one.X2) AndAlso one.Length() >= 0.3 * longest).OrderByDescending(Function(one) one.Length()).Take(200).ToList()
            Dim standing = lines.Where(Function(one) Math.Abs(one.X1 - one.X2) < Math.Abs(one.Y1 - one.Y2) AndAlso one.Length() >= 0.3 * longest).ToList()
            For i = 0 To lying.Count - 1
                Dim a = Box.Around(lying(i))
                For j = i + 1 To lying.Count - 1
                    Dim b = Box.Around(lying(j))
                    If Math.Abs(a.MinX - b.MinX) > slack OrElse Math.Abs(a.MaxX - b.MaxX) > slack Then Continue For
                    Dim both = a.With_(b)
                    Dim shape = Math.Max(both.Wide, both.High) / Math.Max(0.000001, Math.Min(both.Wide, both.High))
                    If shape < 1.36 OrElse shape > 1.5 OrElse both.Wide * both.High <= best.Wide * best.High Then Continue For
                    Dim side = Function(x As Double) standing.Any(Function(one) Math.Abs(one.X1 - x) <= slack AndAlso Math.Min(one.Y1, one.Y2) <= both.MinY + slack AndAlso Math.Max(one.Y1, one.Y2) >= both.MaxY - slack)
                    If side(both.MinX) AndAlso side(both.MaxX) Then best = both
                Next
            Next
            Return best
        End Function

        ''' <summary>Mitu joonise millimeetrit on üks paberi millimeeter: raam võib olla joonestatud suurendatult (A3 raam 2100 × 1485 = 1:5).
        ''' Paberi formaadi valib teksti kõrgus (paberil tavaliselt 2,5–5 mm).</summary>
        Public Function PaperFactor(width As Double, height As Double, textHeights As IEnumerable(Of Double)) As Double
            Dim large = Math.Max(width, height)
            If large <= 0 Then Return 1
            Dim sizes = textHeights.Where(Function(value) value > 0).OrderBy(Function(value) value).ToList()
            If sizes.Count = 0 Then Return large / 420
            Dim typical = sizes(sizes.Count \ 2)
            Return {1189.0, 841.0, 594.0, 420.0, 297.0}.Select(Function(paper) large / paper).OrderBy(Function(factor) Math.Abs(Math.Log(typical / factor / 3.2))).First()
        End Function

        Private Sub FindViews(scan As SheetScan)
            scan.Views.Clear()
            Dim items = scan.Items.Where(Function(one) one.Role = SheetRole.Contour OrElse one.Role = SheetRole.Bend).ToList()
            If items.Count = 0 Then Return
            Dim merged = Cluster(items.Select(Function(one) one.Curve).ToList(), 1).Select(Function(g) (Area:=Around(g.Select(Function(index) items(index).Curve)), Members:=g.Select(Function(index) items(index)).ToList())).ToList()
            Dim biggest = merged.Max(Function(one) one.Area.Diagonal)
            Dim framed = scan.Items.Any(Function(one) one.OnSheet OrElse one.Settled AndAlso one.Role = SheetRole.Sheet)
            For Each group In merged
                ' Omaette väike märk (lõike nool, pinnakareduse või keevituse märk) ei ole vaade. Kinnine kuju võib olla väike detail: selle piir on väiksem.
                Dim ringed = group.Members.Any(Function(one) one.Curve.Kind = LaserCurveKind.Circle) OrElse Closed(group.Members)
                ' Ilma raamita fail on lõikejoonis: seal on väike kinnine kujund detail (seib, plaat), mitte märk. Kirjaga ring on number.
                If ringed AndAlso (Not framed OrElse WordsIn(scan, group.Area) = 0 AndAlso group.Members.Count = 1) Then
                    ringed = WordsIn(scan, group.Area) > 0
                    If Not ringed Then
                        KeepView(scan, group.Area, group.Members)
                        Continue For
                    End If
                End If
                If merged.Count > 1 AndAlso group.Area.Diagonal <= Math.Min(If(ringed, 7, 18), 0.12 * biggest) Then
                    For Each one In group.Members
                        one.Role = SheetRole.Measure
                    Next
                    Continue For
                End If
                KeepView(scan, group.Area, group.Members)
            Next
            For Each one In scan.Items
                If one.View >= 0 OrElse one.Role = SheetRole.Sheet Then Continue For
                Dim b = Box.Around(one.Curve)
                one.View = NearestView(scan, (b.MinX + b.MaxX) / 2, (b.MinY + b.MaxY) / 2)
            Next
            For Each word In scan.Words
                word.View = NearestView(scan, word.X, word.Y)
            Next
        End Sub

        Private Sub KeepView(scan As SheetScan, area As Box, members As List(Of SheetItem))
            Dim number = scan.Views.Count
            For Each one In members
                one.View = number
            Next
            scan.Views.Add(New SheetView With {.MinX = area.MinX, .MinY = area.MinY, .MaxX = area.MaxX, .MaxY = area.MaxY,
                                               .Count = members.Count, .Bends = members.Where(Function(one) one.Role = SheetRole.Bend).Count()})
        End Sub

        ''' <summary>Vaade, mille juurde punkt kuulub (kuni 30 mm vaatest väljas); -1 = ükski.</summary>
        Public Function NearestView(scan As SheetScan, x As Double, y As Double) As Integer
            Dim best = -1
            Dim least = 30.0
            For index = 0 To scan.Views.Count - 1
                Dim view = scan.Views(index)
                Dim dx = Math.Max(0, Math.Max(view.MinX - x, x - view.MaxX)), dy = Math.Max(0, Math.Max(view.MinY - y, y - view.MaxY))
                Dim gap = Math.Sqrt(dx * dx + dy * dy)
                If gap < least Then
                    least = gap
                    best = index
                End If
            Next
            Return best
        End Function

        ' ---- Mõõtkava ---------------------------------------------------------------------------------------------------------

        ''' <summary>Mõõtude hinnang: arv ÷ noolte tippude vahe. Tippude vahe loetakse mõõtjoonelt, nii et noolte suund (sees või väljas) ei loe.</summary>
        Private Function ReadMeasures(scan As SheetScan) As List(Of (Factor As Double, Value As Double, View As Integer))
            Dim result As New List(Of (Factor As Double, Value As Double, View As Integer))
            Dim lines = scan.Items.Where(Function(one) IsStraight(one) AndAlso Not one.Filled AndAlso one.Role = SheetRole.Measure).ToList()
            Dim strokes = lines.Where(Function(one) one.Curve.Length() >= 0.6 AndAlso one.Curve.Length() <= 6).ToList()
            Dim fills = scan.Items.Where(Function(one) one.Filled AndAlso one.Role = SheetRole.Measure).ToList()
            For Each word In scan.Words
                Dim plain = word.Value.Trim().Trim("("c, ")"c).Replace(","c, "."c)
                Dim value = 0.0
                If Not Regex.IsMatch(plain, "^\d{1,5}(\.\d{1,3})?$") OrElse Not Double.TryParse(plain, NumberStyles.Float, CultureInfo.InvariantCulture, value) OrElse value < 5 Then Continue For
                Dim h = Math.Max(1.2, word.Height)
                For Each line In lines
                    Dim c = line.Curve, length = c.Length()
                    If length < h OrElse Not Aligned(word, c) Then Continue For
                    Dim ux = (c.X2 - c.X1) / length, uy = (c.Y2 - c.Y1) / length
                    Dim across = Math.Abs((word.X - c.X1) * -uy + (word.Y - c.Y1) * ux), along = (word.X - c.X1) * ux + (word.Y - c.Y1) * uy
                    If across > h * 1.8 OrElse along < -word.Width / 2 - 1 OrElse along > length + word.Width / 2 + 1 Then Continue For
                    ' Noolte tipud: punktid mõõtjoone sirgel, kus saavad kokku kaks viltust kriipsu.
                    Dim places As New List(Of Double)
                    For Each stroke In strokes.Concat(fills)
                        If stroke Is line Then Continue For
                        For Each point In {(X:=stroke.Curve.X1, Y:=stroke.Curve.Y1, OX:=stroke.Curve.X2, OY:=stroke.Curve.Y2), (X:=stroke.Curve.X2, Y:=stroke.Curve.Y2, OX:=stroke.Curve.X1, OY:=stroke.Curve.Y1)}
                            Dim off = Math.Abs((point.X - c.X1) * -uy + (point.Y - c.Y1) * ux)
                            Dim other = Math.Abs((point.OX - c.X1) * -uy + (point.OY - c.Y1) * ux)
                            Dim s = (point.X - c.X1) * ux + (point.Y - c.Y1) * uy, o = (point.OX - c.X1) * ux + (point.OY - c.Y1) * uy
                            If off > 0.08 OrElse other < 0.15 OrElse Math.Abs(o - s) < 1.6 * other OrElse s < -8 OrElse s > length + 8 Then Continue For
                            places.Add(s)
                        Next
                    Next
                    places.Sort()
                    Dim tips As New List(Of Double)
                    For index = 1 To places.Count - 1
                        If places(index) - places(index - 1) <= 0.12 AndAlso (tips.Count = 0 OrElse places(index) - tips(tips.Count - 1) > 0.3) Then tips.Add((places(index) + places(index - 1)) / 2)
                    Next
                    If tips.Count < 2 Then Continue For
                    Dim first = 0
                    For index = 0 To tips.Count - 2
                        If along >= tips(index) Then first = index
                    Next
                    Dim size = tips(first + 1) - tips(first)
                    If size > 0.8 Then result.Add((value / size, value, word.View))
                Next
            Next
            Return result
        End Function

        Private Function Agree(votes As IEnumerable(Of (Factor As Double, Value As Double, View As Integer)), grain As Double) As (Factor As Double, Values As List(Of Double))
            Dim list = votes.ToList()
            Dim best As List(Of (Factor As Double, Value As Double, View As Integer)) = Nothing
            For Each seed In list
                Dim centre = seed.Factor
                ' Lühikese mõõdu viga on suhteliselt suurem: koordinaadi samm + tekstis ümardatud arv.
                Dim group = list.Where(Function(v) Math.Abs(v.Factor / centre - 1) <= 0.005 + (grain + 0.02) / Math.Max(0.5, v.Value / v.Factor)).GroupBy(Function(v) v.Value).Select(Function(g) g.First()).ToList()
                If best Is Nothing OrElse group.Count > best.Count Then best = group
            Next
            If best Is Nothing OrElse best.Count < 2 Then Return (0, New List(Of Double))
            Dim factor = best.Sum(Function(v) v.Factor * v.Value * v.Value) / best.Sum(Function(v) v.Value * v.Value)
            Dim even = Math.Round(factor * 2) / 2
            If even >= 1 AndAlso Math.Abs(factor / even - 1) < 0.003 Then factor = even
            Return (factor, best.Select(Function(v) v.Value).OrderByDescending(Function(v) v).ToList())
        End Function

        ''' <summary>Mõõtkava joonise mõõtudest (vähemalt kaks peavad klappima), muidu nurgatemplist. Igal vaatel võib olla oma mõõtkava
        ''' (nt suurendatud detail 1:5 lehel, mis on 1:20).</summary>
        Public Sub FindScale(scan As SheetScan, titleScale As Double)
            Dim votes = ReadMeasures(scan)
            Dim named = Double.IsFinite(titleScale) AndAlso titleScale > 0
            Dim whole = Agree(votes, scan.Grain)
            If named Then
                ' Üks mõõt, mis klapib nurgatempliga, on samuti kinnitus.
                Dim fits = votes.Where(Function(v) Math.Abs(v.Factor / titleScale - 1) <= 0.01 + (scan.Grain + 0.02) / Math.Max(0.5, v.Value / v.Factor)).Select(Function(v) v.Value).Distinct().OrderByDescending(Function(v) v).ToList()
                scan.Factor = titleScale
                scan.FactorSource = SheetScaleSource.TitleBlock
                If fits.Count > 0 AndAlso (whole.Values.Count <= fits.Count OrElse Math.Abs(whole.Factor / titleScale - 1) < 0.005) Then
                    scan.FactorSource = SheetScaleSource.Dimensions
                    scan.FactorNote = Listed(fits)
                ElseIf whole.Values.Count >= 2 Then
                    ' Nurgatempel ütleb üht, mõõdud teist (nt trükitud "mahuta lehele"): kehtivad mõõdud.
                    scan.Factor = whole.Factor
                    scan.FactorSource = SheetScaleSource.Dimensions
                    scan.FactorNote = Listed(whole.Values)
                End If
            ElseIf whole.Values.Count >= 2 Then
                scan.Factor = whole.Factor
                scan.FactorSource = SheetScaleSource.Dimensions
                scan.FactorNote = Listed(whole.Values)
            End If
            For index = 0 To scan.Views.Count - 1
                Dim number = index
                Dim view = scan.Views(index)
                view.Factor = scan.Factor
                Dim own = Agree(votes.Where(Function(v) v.View = number), scan.Grain)
                If own.Values.Count < 2 Then Continue For
                view.Confirmed = True
                ' Väike erinevus on lugemise viga, mitte teine mõõtkava.
                If Math.Abs(own.Factor / scan.Factor - 1) > 0.02 Then view.Factor = own.Factor
            Next
        End Sub

        Private Function Listed(values As IEnumerable(Of Double)) As String
            Return String.Join(", ", values.Take(6).Select(Function(v) v.ToString("0.###", CultureInfo.GetCultureInfo("et-EE"))))
        End Function

        ' ---- Õige suurusega joonis --------------------------------------------------------------------------------------------

        ''' <summary>Elemendid õiges suuruses. Ümardatud otspunktid viiakse kokku ja peaaegu rõht- ning püstjooned täpselt sirgeks (kuni
        ''' ühe koordinaadi sammu võrra), nii et kontuur on kinnine. Tulemus on samas järjekorras kui items.</summary>
        Public Function Finish(scan As SheetScan, items As IReadOnlyList(Of SheetItem), factor As Double, originX As Double, originY As Double) As List(Of LaserCurve)
            Dim tolerance = Math.Max(0.02, scan.Grain * 1.6)
            Dim xs As New List(Of Double), ys As New List(Of Double)
            Dim node(items.Count - 1, 1) As Integer
            Dim grid As New Dictionary(Of (Integer, Integer), List(Of Integer))
            Dim counts As New List(Of Integer)
            Dim place = Function(x As Double, y As Double, joins As Boolean) As Integer
                            Dim gx = CInt(Math.Floor(x / tolerance)), gy = CInt(Math.Floor(y / tolerance))
                            If joins Then
                                Dim best = -1
                                Dim least = tolerance
                                For i = -1 To 1
                                    For j = -1 To 1
                                        Dim near As List(Of Integer) = Nothing
                                        If Not grid.TryGetValue((gx + i, gy + j), near) Then Continue For
                                        For Each candidate In near
                                            Dim gap = Math.Sqrt((xs(candidate) / counts(candidate) - x) ^ 2 + (ys(candidate) / counts(candidate) - y) ^ 2)
                                            If gap <= least Then
                                                least = gap
                                                best = candidate
                                            End If
                                        Next
                                    Next
                                Next
                                If best >= 0 Then
                                    xs(best) += x : ys(best) += y : counts(best) += 1
                                    Return best
                                End If
                            End If
                            xs.Add(x) : ys.Add(y) : counts.Add(1)
                            If joins Then
                                Dim list As List(Of Integer) = Nothing
                                If Not grid.TryGetValue((gx, gy), list) Then
                                    list = New List(Of Integer)
                                    grid((gx, gy)) = list
                                End If
                                list.Add(xs.Count - 1)
                            End If
                            Return xs.Count - 1
                        End Function
            For index = 0 To items.Count - 1
                Dim curve = items(index).Curve
                If curve.Kind = LaserCurveKind.Circle Then Continue For
                Dim joins = (items(index).Role = SheetRole.Contour OrElse items(index).Role = SheetRole.Bend) AndAlso curve.Length() > 2 * tolerance
                node(index, 0) = place(curve.X1, curve.Y1, joins)
                node(index, 1) = place(curve.X2, curve.Y2, joins)
            Next
            Dim px = xs.Select(Function(value, i) value / counts(i)).ToArray(), py = ys.Select(Function(value, i) value / counts(i)).ToArray()
            StraightenAxis(items, node, px, py, tolerance, True)
            StraightenAxis(items, node, py, px, tolerance, False)
            Dim result As New List(Of LaserCurve)
            For index = 0 To items.Count - 1
                Dim curve = items(index).Curve
                If curve.Kind = LaserCurveKind.Circle Then
                    Dim cx = Fine((curve.CX - originX) * factor), cy = Fine((curve.CY - originY) * factor), r = Fine(curve.Radius * factor)
                    result.Add(New LaserCurve With {.Kind = LaserCurveKind.Circle, .CX = cx, .CY = cy, .Radius = r, .X1 = cx + r, .Y1 = cy, .X2 = cx + r, .Y2 = cy, .Layer = curve.Layer})
                    Continue For
                End If
                Dim a = node(index, 0), b = node(index, 1)
                Dim x1 = Fine((px(a) - originX) * factor), y1 = Fine((py(a) - originY) * factor), x2 = Fine((px(b) - originX) * factor), y2 = Fine((py(b) - originY) * factor)
                Dim fresh As LaserCurve = Nothing
                If curve.Kind = LaserCurveKind.Arc Then
                    Dim middle = curve.PointAt(0.5)
                    Dim mx = (middle.X + ((px(a) - curve.X1) + (px(b) - curve.X2)) / 2 - originX) * factor
                    Dim my = (middle.Y + ((py(a) - curve.Y1) + (py(b) - curve.Y2)) / 2 - originY) * factor
                    fresh = LaserCurve.ArcThrough(x1, y1, mx, my, x2, y2)
                End If
                If fresh Is Nothing Then fresh = New LaserCurve With {.Kind = LaserCurveKind.Line, .X1 = x1, .Y1 = y1, .X2 = x2, .Y2 = y2}
                fresh.Layer = curve.Layer
                result.Add(fresh)
            Next
            Return result
        End Function

        Private Function Fine(value As Double) As Double
            Return Math.Round(value, 4)
        End Function

        ' Peaaegu püstjoone (vertical) otstele üks ja sama x; rõhtjoonele üks ja sama y. main = muudetav koordinaat, other = teine.
        Private Sub StraightenAxis(items As IReadOnlyList(Of SheetItem), node As Integer(,), main As Double(), other As Double(), tolerance As Double, vertical As Boolean)
            Dim parent = Enumerable.Range(0, main.Length).ToArray()
            Dim low = main.ToArray(), high = main.ToArray()
            Dim root As Func(Of Integer, Integer) = Function(index)
                                                        While parent(index) <> index
                                                            parent(index) = parent(parent(index))
                                                            index = parent(index)
                                                        End While
                                                        Return index
                                                    End Function
            For index = 0 To items.Count - 1
                If Not IsStraight(items(index)) Then Continue For
                Dim a = node(index, 0), b = node(index, 1)
                If Math.Abs(main(a) - main(b)) > tolerance OrElse Math.Abs(other(a) - other(b)) < 20 * Math.Abs(main(a) - main(b)) OrElse Math.Abs(other(a) - other(b)) < 0.0001 Then Continue For
                Dim ra = root(a), rb = root(b)
                If ra = rb Then Continue For
                ' Pikk jada väikeste astmetega ei tohi kokku libiseda.
                If Math.Max(high(ra), high(rb)) - Math.Min(low(ra), low(rb)) > tolerance * 1.5 Then Continue For
                parent(ra) = rb
                low(rb) = Math.Min(low(ra), low(rb))
                high(rb) = Math.Max(high(ra), high(rb))
            Next
            Dim sums(main.Length - 1) As Double, members(main.Length - 1) As Integer
            For index = 0 To main.Length - 1
                sums(root(index)) += main(index)
                members(root(index)) += 1
            Next
            For index = 0 To main.Length - 1
                Dim home = root(index)
                If members(home) > 1 Then main(index) = sums(home) / members(home)
            Next
        End Sub
    End Module
End Namespace
