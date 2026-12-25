Imports System.IO
Imports DxfSorter.Drafting

Namespace Bending

    ' 1.40.0: lehtdetaili muutmine – nurkade ümardus ja faas, avade mõõdud ja mustrid, seina välismõõdud ning painete ümberarvutus, kui
    ' tööriist, paksus või nurk muutub (nagu BySoft Designeri "uuenda mahaarvamine": detaili välismõõdud jäävad, lahtilaotus muutub).
    Partial Public NotInheritable Class SheetPart

        ' ---------- nurgad ----------

        ''' <summary>Ümardatud või faasitud nurk; Owner nagu aval.</summary>
        Public NotInheritable Class Corner
            Public Property Owner As Integer
            Public Property Spot As Anchor
            Public Property Size As Double
            Public Property Chamfer As Boolean

            Public Function Copy() As Corner
                Return DirectCast(MemberwiseClone(), Corner)
            End Function
        End Class

        Public ReadOnly Property Corners As New List(Of Corner)

        Private Function CornerPlace(one As Corner, known As Dictionary(Of Integer, Frame)) As DPoint?
            If one.Owner = 0 Then Return New DPoint(one.Spot.U, one.Spot.V)
            Dim frame As Frame = Nothing
            If known.TryGetValue(one.Owner, frame) Then Return frame.Place(one.Spot)
            Return Nothing
        End Function

        ' Nurgad valmis lahtilaotuse kontuuril. Nurk, mida enam ei ole (sein kasvas selle asemele), jääb vahele.
        Private Function Finished(outline As List(Of DraftCurve), known As Dictionary(Of Integer, Frame)) As String
            For Each one In Corners
                Dim place = CornerPlace(one, known)
                If Not place.HasValue Then Continue For
                Dim index = outline.FindIndex(Function(curve) curve.B.DistanceTo(place.Value) < 0.002)
                If index < 0 Then Continue For
                Dim following = (index + 1) Mod outline.Count
                Dim before = outline(index), after = outline(following)
                If before.IsArc OrElse after.IsArc Then Continue For
                Dim turn = Math.Acos(Math.Max(-1.0, Math.Min(1.0, before.Heading(0).Dot(after.Heading(0)))))
                If turn < 0.01 OrElse turn > Math.PI - 0.01 Then Continue For
                Dim cut = If(one.Chamfer, one.Size, one.Size * Math.Tan(turn / 2))
                If cut > before.A.DistanceTo(before.B) + 0.0001 OrElse cut > after.A.DistanceTo(after.B) + 0.0001 Then Return "Nurga ümardus või faas on serva jaoks liiga suur."
                Dim p = before.B - cut * before.Heading(0), q = after.A + cut * after.Heading(0)
                Dim side = If(before.Heading(0).Cross(after.Heading(0)) > 0, 1.0, -1.0)
                Dim middle = If(one.Chamfer, DraftCurve.Line(p, q), Nothing)
                If middle Is Nothing Then
                    Dim center = p + (side * one.Size) * before.Heading(0).Left()
                    middle = DraftCurve.Arc(center, one.Size, (p - center).Angle, side * turn)
                End If
                outline(index) = DraftCurve.Line(before.A, p)
                outline(following) = DraftCurve.Line(q, after.B)
                outline.Insert(index + 1, middle)
                outline.RemoveAll(Function(curve) Not curve.IsArc AndAlso curve.A.DistanceTo(curve.B) < 0.0005)
            Next
            Return ""
        End Function

        ''' <summary>Lahtilaotuse kontuuri nurgad, mida saab ümardada: kahe sirge vahel, painde alast väljas; onlyOuter jätab nõgusad (leevendused) välja.</summary>
        Public Function CornerSpots(Optional onlyOuter As Boolean = False) As List(Of DPoint)
            Dim flat = Flatten()
            Dim result As New List(Of DPoint)
            For index = 0 To flat.Outline.Count - 1
                Dim before = flat.Outline(index), after = flat.Outline((index + 1) Mod flat.Outline.Count)
                If before.IsArc OrElse after.IsArc OrElse Math.Abs(before.Heading(0).Cross(after.Heading(0))) < 0.01 Then Continue For
                If onlyOuter AndAlso before.Heading(0).Cross(after.Heading(0)) < 0 Then Continue For
                Dim p = before.B
                If flat.Marks.Any(Function(mark) InZone(mark, p, Math.Max(2, Thickness))) Then Continue For
                result.Add(p)
            Next
            Return result
        End Function

        Private Function ZoneWide(mark As DrawingBendMark) As Double
            Return If(Double.IsNaN(mark.Zone), mark.Angle * Math.PI / 180 * (If(Double.IsNaN(mark.Radius), Thickness, mark.Radius) + KFactor * Thickness), mark.Zone)
        End Function

        Private Function InZone(mark As DrawingBendMark, p As DPoint, Optional beside As Double = 0.002) As Boolean
            Dim a As New DPoint(mark.X1, mark.Y1), b As New DPoint(mark.X2, mark.Y2)
            Dim u = (b - a).Unit()
            Dim along = (p - a).Dot(u)
            Return Math.Abs((p - a).Dot(u.Left())) <= ZoneWide(mark) / 2 + 0.002 AndAlso along > -beside AndAlso along < a.DistanceTo(b) + beside
        End Function

        ''' <summary>Ümardab (või faasib) nurga; size 0 võtab ümarduse ära.</summary>
        Public Function WithCorner(p As DPoint, size As Double, chamfer As Boolean) As SheetPart
            Dim known = Frames()
            Dim result = Copy()
            result.Corners.RemoveAll(Function(one)
                                         Dim place = CornerPlace(one, known)
                                         Return place.HasValue AndAlso place.Value.DistanceTo(p) < 0.002
                                     End Function)
            If size <= 0 Then Return result
            Dim owner = Flanges.Where(Function(wall)
                                          Dim frame = known(wall.Id)
                                          Dim along = (p - frame.P0).Dot(frame.U), out = (p - frame.P0).Dot(frame.N)
                                          Return out > frame.Zone - 0.001 AndAlso out < frame.Depth + 0.001 AndAlso along > -frame.Before - 0.001 AndAlso along < frame.Length + frame.After + 0.001
                                      End Function).Select(Function(wall) wall.Id).LastOrDefault()
            result.Corners.Add(New Corner With {.Owner = owner, .Size = size, .Chamfer = chamfer,
                .Spot = If(owner = 0, New Anchor With {.U = p.X, .V = p.Y}, known(owner).Anchored(p))})
            Return result
        End Function

        ''' <summary>Juba ümardatud nurga algne koht, kui p on ümarduse peal; muidu Nothing.</summary>
        Public Function RoundedAt(p As DPoint) As DPoint?
            Dim known = Frames()
            For Each one In Corners
                Dim place = CornerPlace(one, known)
                If place.HasValue AndAlso place.Value.DistanceTo(p) <= one.Size * 1.5 + 0.01 Then Return place
            Next
            Return Nothing
        End Function

        ' ---------- seina teljed ja välismõõdud ----------

        ''' <summary>Seina ulatus: Corner on nurk, kust kohti loetakse; Wide ja Deep on välismõõdud (painde poolel seina välispinnani).</summary>
        Public NotInheritable Class WallRoom
            Public Property Corner As DPoint
            Public Property U As DPoint
            Public Property N As DPoint
            Public Property Wide As Double
            Public Property Deep As Double
        End Class

        Private Shared Function LoopOf(wall As FoldedSheet.Wall, index As Integer) As List(Of DraftCurve)
            Return wall.Loops(index).Select(AddressOf CurveOf).ToList()
        End Function

        ' Volditud detaili sein, mille sees punkt on.
        Private Shared Function WallAt(folded As FoldedSheet, p As DPoint) As FoldedSheet.Wall
            Return If(folded.Walls.FirstOrDefault(Function(wall) DraftContours.Contains(LoopOf(wall, 0), p)),
                folded.Walls.FirstOrDefault(Function(wall) LoopOf(wall, 0).Any(Function(curve) curve.Distance(p) < 0.01)))
        End Function

        ''' <summary>
        ''' Seina teljed ja välismõõdud. Mõõdud loetakse nagu joonisel ja pingil: painde poolel on äär seina välispind, mitte painde algus.
        ''' </summary>
        Public Function RoomAt(folded As FoldedSheet, p As DPoint) As WallRoom
            Dim wall = WallAt(folded, p)
            If wall Is Nothing Then Return Nothing
            Dim marks_ = Flatten().Marks
            Dim ring = LoopOf(wall, 0)
            Dim axes = AxesAt(p)
            If OwnerAt(p) = 0 Then
                If wall.Path.Count > 0 Then
                    ' STEP-ist või jooniselt tulnud sein: teljed viimase painde järgi, N paindest eemale.
                    Dim mark = marks_(wall.Path(wall.Path.Count - 1))
                    Dim a As New DPoint(mark.X1, mark.Y1), u_ = (New DPoint(mark.X2, mark.Y2) - a).Unit()
                    Dim n_ = u_.Left()
                    If (InnerSpot(ring) - a).Dot(n_) < 0 Then n_ = -1.0 * n_
                    If Math.Abs(u_.X) > 0.999 AndAlso u_.X < 0 OrElse Math.Abs(u_.Y) > 0.999 AndAlso u_.Y < 0 Then u_ = -1.0 * u_
                    axes = (u_, n_)
                Else
                    Dim straight = ring.Where(Function(curve) Not curve.IsArc).OrderByDescending(Function(curve) curve.A.DistanceTo(curve.B)).FirstOrDefault()
                    If straight IsNot Nothing Then
                        Dim u_ = straight.Heading(0)
                        If Math.Min(Math.Abs(u_.X), Math.Abs(u_.Y)) > 0.0001 Then
                            If u_.X < 0 Then u_ = -1.0 * u_
                            axes = (u_, u_.Left())
                        End If
                    End If
                End If
            End If
            Dim points = ring.SelectMany(Function(curve) curve.Outline(Math.PI / 12)).ToList()
            For Each edge In ring.Where(Function(curve) Not curve.IsArc)
                Dim h = edge.Heading(0)
                For Each mark In marks_
                    Dim a As New DPoint(mark.X1, mark.Y1), b As New DPoint(mark.X2, mark.Y2)
                    If Math.Abs(h.Cross((b - a).Unit())) > 0.00001 Then Continue For
                    Dim gap = (a - edge.A).Dot(h.Left())
                    If Math.Abs(Math.Abs(gap) - ZoneWide(mark) / 2) > 0.01 Then Continue For
                    Dim s0 = (a - edge.A).Dot(h), s1 = (b - edge.A).Dot(h)
                    If Math.Min(Math.Max(s0, s1), edge.A.DistanceTo(edge.B)) - Math.Max(Math.Min(s0, s1), 0) < 0.01 Then Continue For
                    Dim beyond = Math.Sign(gap) * SetbackOf(mark.Angle, If(Double.IsNaN(mark.Radius), Thickness, mark.Radius), Thickness) * h.Left()
                    points.Add(edge.A + beyond)
                    points.Add(edge.B + beyond)
                Next
            Next
            Dim u = points.Select(Function(q) q.Dot(axes.U)).ToList(), n = points.Select(Function(q) q.Dot(axes.N)).ToList()
            Return New WallRoom With {.Corner = u.Min() * axes.U + n.Min() * axes.N, .U = axes.U, .N = axes.N, .Wide = u.Max() - u.Min(), .Deep = n.Max() - n.Min()}
        End Function

        Private Shared Function SetbackOf(angle As Double, radius As Double, thickness As Double) As Double
            Return (radius + thickness) * If(angle <= 90, Math.Tan(angle * Math.PI / 360), 1.0)
        End Function

        ' ---------- avad ----------

        Public Enum HoleKind
            Round
            Square
            Slot
            Free
        End Enum

        ''' <summary>Ava kuju: keskpunkt lahtilaotuses ja mõõdud telgede U, N järgi.</summary>
        Public NotInheritable Class HoleShape
            Public Property Kind As HoleKind
            Public Property Center As DPoint
            Public Property U As DPoint
            Public Property N As DPoint
            Public Property Wide As Double
            Public Property Deep As Double
        End Class

        Public Function HoleAt(index As Integer, u As DPoint, n As DPoint) As HoleShape
            Dim curves = Flatten().Cutouts(index)
            If curves.Count = 1 AndAlso curves(0).IsCircle Then Return New HoleShape With {.Kind = HoleKind.Round, .Center = curves(0).Center, .U = u, .N = n, .Wide = 2 * curves(0).Radius, .Deep = 2 * curves(0).Radius}
            Dim points = curves.SelectMany(Function(curve) curve.Outline(Math.PI / 90)).ToList()
            Dim along = points.Select(Function(p) p.Dot(u)).ToList(), out = points.Select(Function(p) p.Dot(n)).ToList()
            Dim result As New HoleShape With {.Kind = HoleKind.Free, .U = u, .N = n, .Wide = along.Max() - along.Min(), .Deep = out.Max() - out.Min(),
                .Center = (along.Max() + along.Min()) / 2 * u + (out.Max() + out.Min()) / 2 * n}
            Dim lines = curves.Where(Function(curve) Not curve.IsArc).ToList(), arcs = curves.Where(Function(curve) curve.IsArc).ToList()
            Dim level = lines.All(Function(curve) Math.Abs(curve.Heading(0).Dot(u)) < 0.00001 OrElse Math.Abs(curve.Heading(0).Dot(n)) < 0.00001)
            If level AndAlso lines.Count = 4 AndAlso arcs.Count = 0 Then result.Kind = HoleKind.Square
            If level AndAlso lines.Count = 2 AndAlso arcs.Count = 2 AndAlso arcs.All(Function(curve) Math.Abs(Math.Abs(curve.Sweep) - Math.PI) < 0.001 AndAlso Math.Abs(2 * curve.Radius - Math.Min(result.Wide, result.Deep)) < 0.001) Then result.Kind = HoleKind.Slot
            Return result
        End Function

        ''' <summary>Ring, ristkülik või pikkava antud mõõtudega.</summary>
        Public Shared Function HoleCurves(kind As HoleKind, center As DPoint, u As DPoint, n As DPoint, wide As Double, deep As Double) As List(Of DraftCurve)
            If kind = HoleKind.Round OrElse (kind = HoleKind.Slot AndAlso Math.Abs(wide - deep) < 0.001) Then Return New List(Of DraftCurve) From {DraftCurve.Circle(center, wide / 2)}
            If kind = HoleKind.Slot Then
                Dim along = If(wide > deep, u, n), r = Math.Min(wide, deep) / 2, half = (Math.Max(wide, deep) / 2 - r) * along, side = r * along.Left()
                Return New List(Of DraftCurve) From {DraftCurve.Line(center - half - side, center + half - side), DraftCurve.Arc(center + half, r, (-1.0 * side).Angle, Math.PI),
                    DraftCurve.Line(center + half + side, center - half + side), DraftCurve.Arc(center - half, r, side.Angle, Math.PI)}
            End If
            Dim x = wide / 2 * u, y = deep / 2 * n
            Dim c = {center - x - y, center + x - y, center + x + y, center - x + y}
            Return Enumerable.Range(0, 4).Select(Function(k) DraftCurve.Line(c(k), c((k + 1) Mod 4))).ToList()
        End Function

        ''' <summary>Ava uude kohta või uue suurusega (vaba kujuga ava ainult nihkub). Muudetud ava on tulemuses viimane.</summary>
        Public Function WithHoleChanged(index As Integer, wanted As HoleShape, ByRef problem As String) As SheetPart
            Dim old = HoleAt(index, wanted.U, wanted.N), curves = Flatten().Cutouts(index)
            If wanted.Wide <= 0 OrElse wanted.Deep <= 0 Then
                problem = "Suurus peab olema nullist suurem."
                Return Nothing
            End If
            Dim fresh = If(old.Kind = HoleKind.Free, curves.Select(Function(curve) curve.Moved(DraftMove.Shift(wanted.Center - old.Center))).ToList(),
                HoleCurves(old.Kind, wanted.Center, wanted.U, wanted.N, wanted.Wide, If(old.Kind = HoleKind.Round, wanted.Wide, wanted.Deep)))
            Return WithoutCutout(index).WithCutout(fresh, problem)
        End Function

        ''' <summary>Sama ava korduvalt antud nihetega. Kohad, kuhu ava ei mahu, jäävad vahele (missed).</summary>
        Public Function WithCopies(index As Integer, moves As IEnumerable(Of DraftMove), ByRef missed As Integer) As SheetPart
            Dim curves = Flatten().Cutouts(index)
            Dim result = Me
            missed = 0
            For Each move In moves
                Dim now = move, problem = ""
                Dim added = result.WithCutout(curves.Select(Function(curve) curve.Moved(now)).ToList(), problem)
                If added Is Nothing Then missed += 1 Else result = added
            Next
            Return result
        End Function

        ''' <summary>Rida või võrk: countU × countN tükki koos olemasolevaga, sammudega piki U ja N.</summary>
        Public Shared Function GridMoves(u As DPoint, n As DPoint, countU As Integer, stepU As Double, countN As Integer, stepN As Double) As IEnumerable(Of DraftMove)
            Return From j In Enumerable.Range(0, Math.Max(1, countN)) From i In Enumerable.Range(0, Math.Max(1, countU)) Where i + j > 0 Select DraftMove.Shift((i * stepU) * u + (j * stepN) * n)
        End Function

        ''' <summary>Tervel ringil võrdsete vahedega.</summary>
        Public Shared Function RingMoves(center As DPoint, count As Integer) As IEnumerable(Of DraftMove)
            Return Enumerable.Range(1, Math.Max(0, count - 1)).Select(Function(k) DraftMove.Turn(center, DraftCurve.TwoPi * k / count))
        End Function

        ' ---------- painded uue raadiuse, paksuse või nurgaga ----------

        ''' <summary>
        ''' Arvutab lahtilaotuse ümber nii, et detaili välismõõdud jäävad samaks: iga painde juures muutub riba laius mahaarvamise vahe võrra
        ''' ja painde taha jääv osa nihkub kaasa. radiusOf ja angleOf: kaasa tulnud painde uus raadius ja nurk (vana väärtuse asemel).
        ''' Nothing: kontuur seda ei luba.
        ''' </summary>
        Public Function Rebent(newThickness As Double, newFactor As Double, radiusOf As Func(Of Integer, Double), Optional angleOf As Func(Of Integer, Double) = Nothing) As SheetPart
            If Marks.Count = 0 Then
                Dim plain = Copy()
                plain.Thickness = newThickness
                plain.KFactor = newFactor
                Return plain
            End If
            ' Ainult kaasa tulnud painded: seinad (Flanges) arvutatakse nagunii iga kord uuesti.
            Dim bare = Copy()
            bare.Flanges.Clear()
            bare.Corners.Clear()
            bare.Cutouts.Clear()
            Dim folded = bare.Fold("")
            Dim walls = folded.Walls.Select(Function(wall) (Path:=wall.Path, Ring:=LoopOf(wall, 0))).ToList()
            Dim count = Marks.Count
            Dim away(count - 1) As DPoint, wide(count - 1), grow(count - 1), near(count - 1) As Double
            Dim before(count - 1) As List(Of Integer)
            Dim result = Copy()
            For index = 0 To count - 1
                Dim now = index, mark = Marks(index)
                Dim child = walls.FirstOrDefault(Function(wall) wall.Path.Count > 0 AndAlso wall.Path(wall.Path.Count - 1) = now)
                If child.Ring Is Nothing Then Return Nothing
                before(index) = child.Path.Take(child.Path.Count - 1).ToList()
                Dim a As New DPoint(mark.X1, mark.Y1), n = (New DPoint(mark.X2, mark.Y2) - a).Unit().Left()
                ' Laps on see pool, kus tema painde poolne serv asub.
                Dim touching = child.Ring.Where(Function(curve) Not curve.IsArc AndAlso Math.Abs(curve.Heading(0).Dot(n)) < 0.00001).Select(Function(curve) (curve.At(0.5) - a).Dot(n)).OrderBy(Function(gap) Math.Abs(Math.Abs(gap) - ZoneWide(mark) / 2)).First()
                away(index) = Math.Sign(touching) * n
                wide(index) = ZoneWide(mark)
                Dim radius = If(Double.IsNaN(mark.Radius), Thickness, mark.Radius)
                Dim newRadius = radiusOf(index), newAngle = If(angleOf Is Nothing, mark.Angle, angleOf(index))
                ' Paine, mille juures midagi ei muutu, jääb täpselt samaks (tagasipöörde ala võib failis olla teise valemiga).
                Dim same = Math.Abs(newRadius - radius) < 0.000001 AndAlso Math.Abs(newAngle - mark.Angle) < 0.000001 AndAlso Math.Abs(newThickness - Thickness) < 0.000001 AndAlso Math.Abs(newFactor - KFactor) < 0.000001
                Dim newWide = If(same, wide(index), ZoneFor(newAngle, newRadius, newThickness, newFactor))
                near(index) = SetbackOf(mark.Angle, radius, Thickness) - SetbackOf(newAngle, newRadius, newThickness)
                grow(index) = newWide - wide(index) + 2 * near(index)
                result.Marks(index) = New DrawingBendMark With {.Angle = newAngle, .Radius = newRadius, .Up = mark.Up, .Length = mark.Length, .ClippedToContour = mark.ClippedToContour,
                    .Zone = If(same, mark.Zone, If(ClosedHem.IsHem(newAngle), newWide, Double.NaN))}
            Next
            Dim along = Function(path As IEnumerable(Of Integer)) path.Aggregate(New DPoint(0, 0), Function(sum, bend) sum + grow(bend) * away(bend))
            ' Kui palju üks lahtilaotuse punkt nihkub: seina punkt koos seinaga, painde alas kahe seina vahel ühtlaselt.
            Dim shift = Function(p As DPoint) As DPoint
                            Dim home = walls.Where(Function(wall) wall.Ring.Any(Function(curve) curve.A.DistanceTo(p) < 0.002 OrElse curve.B.DistanceTo(p) < 0.002)).OrderBy(Function(wall) wall.Path.Count).FirstOrDefault()
                            If home.Ring Is Nothing Then
                                For index = 0 To count - 1
                                    If Not InZone(Marks(index), p) Then Continue For
                                    Dim s = (p - New DPoint(Marks(index).X1, Marks(index).Y1)).Dot(away(index)) / wide(index) + 0.5
                                    Return along(before(index)) + (near(index) + s * (grow(index) - 2 * near(index))) * away(index)
                                Next
                                home = walls.Where(Function(wall) DraftContours.Contains(wall.Ring, p)).FirstOrDefault()
                                If home.Ring Is Nothing Then home = walls.OrderBy(Function(wall) wall.Ring.Min(Function(curve) curve.Distance(p))).First()
                            End If
                            Return along(home.Path)
                        End Function
            For index = 0 To count - 1
                Dim move = along(before(index)) + grow(index) / 2 * away(index), mark = Marks(index)
                result.Marks(index).X1 = mark.X1 + move.X : result.Marks(index).Y1 = mark.Y1 + move.Y
                result.Marks(index).X2 = mark.X2 + move.X : result.Marks(index).Y2 = mark.Y2 + move.Y
            Next
            result.Outline.Clear()
            For Each curve In Outline
                If curve.IsCircle Then
                    result.Outline.Add(curve.Moved(DraftMove.Shift(shift(curve.Center))))
                    Continue For
                End If
                Dim first = shift(curve.A), last = shift(curve.B)
                If curve.IsArc Then
                    If first.DistanceTo(last) > 0.0005 Then Return Nothing
                    result.Outline.Add(curve.Moved(DraftMove.Shift(first)))
                Else
                    result.Outline.Add(DraftCurve.Line(curve.A + first, curve.B + last))
                End If
            Next
            ' Kõrvuti otsad täpselt kokku (kahe painde ala piiril võivad nihked erineda).
            If Enumerable.Range(0, result.Outline.Count).Any(Function(k) result.Outline(k).B.DistanceTo(result.Outline((k + 1) Mod result.Outline.Count).A) > 0.002) Then Return Nothing
            result.Cutouts.Clear()
            For Each cut In Cutouts
                If cut.Owner <> 0 Then
                    result.Cutouts.Add(cut)
                    Continue For
                End If
                Dim points = cut.Curves.SelectMany(Function(curve) curve.Outline(Math.PI / 12)).ToList()
                Dim middle As New DPoint(points.Average(Function(p) p.X), points.Average(Function(p) p.Y))
                Dim move = DraftMove.Shift(shift(middle))
                result.Cutouts.Add(New Cutout With {.Curves = cut.Curves.Select(Function(curve) curve.Moved(move)).ToList()})
            Next
            Dim follow = Function(spot As Anchor) As Anchor
                             Dim p As New DPoint(spot.U, spot.V)
                             p += shift(p)
                             Return New Anchor With {.U = p.X, .V = p.Y}
                         End Function
            For Each wall In result.Flanges.Where(Function(one) one.Parent = 0)
                wall.A = follow(wall.A)
                wall.B = follow(wall.B)
            Next
            For Each one In result.Corners.Where(Function(corner) corner.Owner = 0)
                one.Spot = follow(one.Spot)
            Next
            result.Thickness = newThickness
            result.KFactor = newFactor
            result.Root = Root + shift(Root)
            ' Seinale peab ka uue raadiusega jääma tasane osa.
            For Each wall In walls
                Dim now = wall
                For turn_ = 0 To count - 1
                    Dim here = now.Path.Count > 0 AndAlso now.Path(now.Path.Count - 1) = turn_ OrElse before(turn_).SequenceEqual(now.Path)
                    If Not here Then Continue For
                    Dim n = away(turn_), was = now.Ring.Select(Function(curve) curve.A.Dot(n)).ToList(), fresh = now.Ring.Select(Function(curve) (curve.A + shift(curve.A)).Dot(n)).ToList()
                    Dim lost = Enumerable.Range(0, count).Where(Function(other) (now.Path.Count > 0 AndAlso now.Path(now.Path.Count - 1) = other OrElse before(other).SequenceEqual(now.Path)) AndAlso Math.Abs(away(other).Dot(n)) > 0.999).Sum(Function(other) -near(other))
                    If was.Max() - was.Min() - lost < 1.5 Then Return Nothing
                Next
            Next
            Try
                If result.Fold("").Walls.Count <> Copy().Fold("").Walls.Count Then Return Nothing
            Catch ex As InvalidDataException
                Return Nothing
            End Try
            Return result
        End Function

        ''' <summary>Kaasa tulnud painde number (Marks), mille taga punkt on (seina ühendav paine); -1: põhiplaat või ise tehtud sein.</summary>
        Public Function MarkBehind(folded As FoldedSheet, p As DPoint) As Integer
            If OwnerAt(p) <> 0 Then Return -1
            Dim wall = WallAt(folded, p)
            If wall Is Nothing OrElse wall.Path.Count = 0 Then Return -1
            Dim index = wall.Path(wall.Path.Count - 1)
            Return If(index < Marks.Count, index, -1)
        End Function
    End Class
End Namespace
