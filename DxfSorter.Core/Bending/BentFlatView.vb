Imports System.Globalization
Imports System.Text.RegularExpressions
Imports DxfSorter.Laser
Imports netDxf
Imports netDxf.Entities

Namespace Bending
    ' 1.13.82 (kasutaja 22.12.2026, 603671A: "enne uuendamist näitas ikka õigesti", "suudaks painde pikkuse ise tuvastada"):
    ' joonislehel on painutatud detaili külgvaade (nurk, osade pikkused, paksus) ja sama detaili lahtilaotus koos paindejoonega, aga
    ' paindemärget (DOWN/UP nurk R) ei ole. Lahtilaotus tuntakse ära selle järgi, et paindejoon jagab suletud kontuuri samadeks pikkusteks
    ' nagu külgvaate osad. Tulemus läheb Painutusse sama teed nagu profiilijoonis: õige kuju, avad ja painde pikkus joonelt.
    ''' <summary>Külgvaatele vastav lahtilaotus samalt joonislehelt.</summary>
    Public NotInheritable Class BentFlatView
        Private Sub New()
        End Sub

        Private NotInheritable Class Loop2
            Public Curves As New List(Of LaserCurve)
            Public Outline As New List(Of (X As Double, Y As Double))
        End Class

        Private Structure Match
            Public View As Loop2
            Public Lines As List(Of LaserCurve)
            Public BendIndex As List(Of Integer)
            Public Total As Double
            Public Score As Double
        End Structure

        ''' <summary>Osade pikkused lahtilaotuses paindejoonest paindejooneni (ligikaudne: neutraalkiht 0,42·t, siseraadius = paksus).</summary>
        Private Shared Function FlatLegs(profile As BentViewProfile) As List(Of Double)
            Dim t = profile.Thickness
            Dim half = profile.Angles.Select(Function(a)
                                                 Dim rad = Math.Min(Math.Abs(a), 170) * Math.PI / 180
                                                 If Math.Abs(a) > 100 Then Return t
                                                 Return (2 * (2 * t) * Math.Tan(rad / 2) - rad * 1.42 * t) / 2
                                             End Function).ToList()
            Return profile.Sides.Select(Function(s, i) s - If(i > 0, half(i - 1), 0) - If(i < half.Count, half(i), 0)).ToList()
        End Function

        ''' <summary>Otsib lehelt lahtilaotuse. Nothing (ja põhjus), kui kindlat vastet ei ole. factor = mm detailil / mm paberil.</summary>
        Public Shared Function Read(scene As DrawingScene, profile As BentViewProfile, factor As Double, Optional ByRef note As String = Nothing) As ProfileDrawingResult
            note = "Joonisel ei leitud lahtilaotust, mille paindejoon vastaks külgvaatele."
            If scene Is Nothing OrElse profile Is Nothing OrElse profile.Angles.Count = 0 OrElse Not (factor > 0) Then Return Nothing
            Dim contour As New List(Of LaserCurve), thin As New List(Of LaserCurve)
            AutoDimensions.SheetCurves(scene, contour, thin)
            Dim inner As New List(Of LaserCurve)
            Dim views = Loops(contour, inner)
            Dim legs = FlatLegs(profile).Select(Function(l) l / factor).ToList()
            If legs.Any(Function(l) l <= 0) Then Return Nothing
            Dim straight = inner.Concat(thin.Where(Function(c) c.Kind = LaserCurveKind.Line AndAlso c.Length() > 3)).ToList()
            Dim found As New List(Of Match)
            For Each view In views
                For Each m In Matches(view, straight, legs, 1.5 / factor)
                    found.Add(m)
                Next
            Next
            If found.Count = 0 Then Return Nothing
            ' Painutatud pealtvaade on lahtilaotusest lühem: väikese nurga puhul sobiksid mõlemad, õige on pikem.
            Dim best = found.OrderByDescending(Function(m) Math.Round(m.Total * factor)).ThenBy(Function(m) m.Score).First()

            Dim result As New ProfileDrawingResult With {.Thickness = profile.Thickness}
            Dim exact = ExactFactor(scene, best.View, factor)
            If Math.Abs(exact / factor - 1) > 0.0000001 Then factor = exact
            Dim ox = best.View.Outline.Min(Function(p) p.X), oy = best.View.Outline.Min(Function(p) p.Y)
            Dim document As New DxfDocument()
            For Each c In best.View.Curves
                AddCurve(document, c, factor, ox, oy)
            Next
            Dim skipped = 0
            For Each opening In Openings(best, contour, thin, scene, skipped)
                For Each c In opening
                    AddCurve(document, c, factor, ox, oy)
                Next
            Next
            result.Blank = FlatBlank.FromDocument(document)
            result.FlatDocument = document
            Dim culture = CultureInfo.CurrentCulture
            For i = 0 To best.Lines.Count - 1
                Dim line = best.Lines(i), angle = profile.Angles(best.BendIndex(i))
                Dim mark As New DrawingBendMark With {.Angle = Math.Round(Math.Abs(angle) * 2) / 2, .Up = angle > 0, .X1 = (line.X1 - ox) * factor, .Y1 = (line.Y1 - oy) * factor,
                    .X2 = (line.X2 - ox) * factor, .Y2 = (line.Y2 - oy) * factor, .Length = line.Length() * factor}
                If Not DrawingBendCheck.ClipToContour(mark, result.Blank.Contour) Then
                    note = "Lahtilaotuse paindejoon ei lõiku kontuuriga."
                    Return Nothing
                End If
                result.Marks.Add(mark)
            Next
            result.PartLength = result.Marks.Max(Function(m) m.Length)
            result.Notes.Add("Lahtilaotus ja painde pikkus on loetud PDF-i lahtilaotuse vaatest, nurk külgvaatest: painde pikkus " &
                             String.Join(" | ", result.Marks.Select(Function(m) m.Length.ToString("0.##", culture))) & " mm, nurk " &
                             String.Join(" | ", result.Marks.Select(Function(m) m.Angle.ToString("0.##", culture) & "°")) & ".")
            ' Joonisele kirjutatud nurk on sageli ümardatud: kui see erineb mõõdetust, öeldakse mõlemad.
            For Each label In scene.Texts
                Dim written = Regex.Match(If(label.Value, "").Trim(), "^(\d+(?:[.,]\d+)?)\s*°$", RegexOptions.CultureInvariant)
                If Not written.Success OrElse label.X < profile.Box.MinX - 10 OrElse label.X > profile.Box.MaxX + 15 OrElse label.Y < profile.Box.MinY - 15 OrElse label.Y > profile.Box.MaxY + 15 Then Continue For
                Dim value = Double.Parse(written.Groups(1).Value.Replace(","c, "."c), CultureInfo.InvariantCulture)
                Dim measured = result.Marks.Select(Function(m) If(Math.Abs(180 - value - m.Angle) < Math.Abs(value - m.Angle), 180 - m.Angle, m.Angle)).OrderBy(Function(a) Math.Abs(a - value)).First()
                If Math.Abs(measured - value) >= 0.3 AndAlso Math.Abs(measured - value) <= 2 Then
                    result.Notes.Add("Joonisele on kirjutatud " & value.ToString("0.##", culture) & "°, joontest mõõdetud " & measured.ToString("0.##", culture) & "°: vajadusel muuda nurka.")
                End If
            Next
            Dim gap = (best.Total - legs.Sum()) * factor
            If Math.Abs(gap) > 1.5 Then
                result.Notes.Add("Joonise külgvaade ja lahtilaotus erinevad " & Math.Abs(gap).ToString("0.#", culture) & " mm: arvutus on lahtilaotuse järgi.")
            End If
            result.Notes.Add("Painde suund on võetud külgvaatest (" & String.Join(" | ", result.Marks.Select(Function(m) If(m.Up, "üles", "alla"))) & "): võrdle joonisega (vasak / parem detail).")
            If skipped > 0 Then result.Notes.Add("NB! Kontuuri sees on " & skipped.ToString(culture) & " ringi, mida ei loetud avaks (telgjooni ei ole). Võrdle avad joonisega.")
            note = Nothing
            Return result
        End Function

        ''' <summary>Painde pikkus teistest vaadetest, kui lahtilaotust ei ole: vaade, mille üks mõõt on külgvaate osa või kogumõõt,
        ''' annab teise mõõduga painde pikkuse. NaN, kui vastus ei ole ühene.</summary>
        Public Shared Function BendLength(scene As DrawingScene, profile As BentViewProfile, factor As Double) As Double
            If scene Is Nothing OrElse profile Is Nothing OrElse Not (factor > 0) Then Return Double.NaN
            Dim contour As New List(Of LaserCurve), thin As New List(Of LaserCurve)
            AutoDimensions.SheetCurves(scene, contour, thin)
            Dim lines = contour.Where(Function(c) c.Kind = LaserCurveKind.Line AndAlso c.Length() > 1).ToList()
            Dim side = profile.Box
            Dim found As New List(Of Double)
            Dim fits = Function(a0 As Double, a1 As Double, b0 As Double, b1 As Double) As Boolean
                           Dim slack = Math.Max(1.5 / factor, (b1 - b0) * 0.012)
                           Return Math.Abs(a0 - b0) <= slack AndAlso Math.Abs(a1 - b1) <= slack
                       End Function
            For Each view In AutoDimensions.Outlines(scene, 4)
                Dim v = view
                If v.MinX < side.MaxX AndAlso v.MaxX > side.MinX AndAlso v.MinY < side.MaxY AndAlso v.MaxY > side.MinY Then Continue For
                ' Ainult vaade, mis on külgvaatega kohakuti (projektsioon): sama vahemik X- või Y-suunas.
                If fits(v.MinX, v.MaxX, side.MinX, side.MaxX) Then found.Add(AcrossLength(v, lines, True) * factor)
                If fits(v.MinY, v.MaxY, side.MinY, side.MaxY) Then found.Add(AcrossLength(v, lines, False) * factor)
            Next
            If found.Count = 0 OrElse found.Max() - found.Min() > Math.Max(0.5, found.Max() * 0.01) Then Return Double.NaN
            Return Math.Round(found.Average(), 1)
        End Function

        ' Vaate sees olev paindejoon on täpsem kui vaate kogumõõt: kõvera kujuga detailil on paine lühem.
        Private Shared Function AcrossLength(view As (MinX As Double, MinY As Double, MaxX As Double, MaxY As Double), lines As List(Of LaserCurve), vertical As Boolean) As Double
            Const edge As Double = 0.5
            Dim inside = lines.Where(Function(l) Math.Min(l.X1, l.X2) > view.MinX - edge AndAlso Math.Max(l.X1, l.X2) < view.MaxX + edge AndAlso
                                         Math.Min(l.Y1, l.Y2) > view.MinY - edge AndAlso Math.Max(l.Y1, l.Y2) < view.MaxY + edge AndAlso
                                         If(vertical, Math.Abs(l.X2 - l.X1) < 0.01 * l.Length() AndAlso l.X1 > view.MinX + edge AndAlso l.X1 < view.MaxX - edge,
                                            Math.Abs(l.Y2 - l.Y1) < 0.01 * l.Length() AndAlso l.Y1 > view.MinY + edge AndAlso l.Y1 < view.MaxY - edge)).ToList()
            Return If(inside.Count > 0, inside.Max(Function(l) l.Length()), If(vertical, view.MaxY - view.MinY, view.MaxX - view.MinX))
        End Function

        Private Shared Function Matches(view As Loop2, lines As List(Of LaserCurve), legs As List(Of Double), slack As Double) As List(Of Match)
            Dim result As New List(Of Match)
            Dim near = 0.35
            Dim across = lines.Where(Function(l) InPolygon(view.Outline, (l.X1 + l.X2) / 2, (l.Y1 + l.Y2) / 2) AndAlso
                                         ToOutline(view.Outline, l.X1, l.Y1) <= near AndAlso ToOutline(view.Outline, l.X2, l.Y2) <= near).ToList()
            If across.Count > 400 Then Return result
            Dim used As New HashSet(Of LaserCurve)
            For Each seed In across
                If used.Contains(seed) Then Continue For
                Dim length = seed.Length()
                Dim nx = -(seed.Y2 - seed.Y1) / length, ny = (seed.X2 - seed.X1) / length
                Dim group = across.Where(Function(l) Math.Abs((l.X2 - l.X1) * nx + (l.Y2 - l.Y1) * ny) <= 0.01 * l.Length()).ToList()
                For Each item In group : used.Add(item) : Next
                Dim low = view.Outline.Min(Function(p) p.X * nx + p.Y * ny), high = view.Outline.Max(Function(p) p.X * nx + p.Y * ny)
                For Each reversed In {False, True}
                    Dim ordered = If(reversed, Enumerable.Reverse(legs).ToList(), legs)
                    Dim total = ordered.Sum()
                    Dim limit = Math.Max(slack, total * 0.04)
                    If Math.Abs(high - low - total) > limit Then Continue For
                    Dim picked As New List(Of LaserCurve), worst = Math.Abs(high - low - total), at = 0.0
                    For i = 0 To ordered.Count - 2
                        at += ordered(i) * (high - low) / total
                        Dim wanted = low + at
                        Dim nearest = group.Where(Function(l) Not picked.Contains(l)).OrderBy(Function(l) Math.Abs(l.X1 * nx + l.Y1 * ny - wanted)).FirstOrDefault()
                        If nearest Is Nothing Then Exit For
                        Dim off = Math.Abs(nearest.X1 * nx + nearest.Y1 * ny - wanted)
                        If off > Math.Max(slack, total * 0.02) Then Exit For
                        worst = Math.Max(worst, off)
                        picked.Add(nearest)
                    Next
                    If picked.Count <> ordered.Count - 1 Then Continue For
                    Dim count = picked.Count, turned = reversed
                    result.Add(New Match With {.View = view, .Lines = picked, .Total = high - low, .Score = worst,
                                               .BendIndex = Enumerable.Range(0, count).Select(Function(i) If(turned, count - 1 - i, i)).ToList()})
                Next
            Next
            Return result
        End Function

        ' Joonisel antud raadius (R145) on täpne arv: kui kontuuri kaar on peaaegu sama, parandab see mõõtkava viimased kümnendikud.
        Private Shared Function ExactFactor(scene As DrawingScene, view As Loop2, factor As Double) As Double
            Dim best = 0.0, exact = factor
            For Each label In scene.Texts
                Dim found = Regex.Match(If(label.Value, "").Trim(), "^R\s*=?\s*(\d+(?:[.,]\d+)?)$", RegexOptions.CultureInvariant)
                If Not found.Success Then Continue For
                Dim value = Double.Parse(found.Groups(1).Value.Replace(","c, "."c), CultureInfo.InvariantCulture)
                If value < 20 OrElse value <= best Then Continue For
                Dim arc = view.Curves.Where(Function(c) c.Kind = LaserCurveKind.Arc AndAlso Math.Abs(c.Radius * factor / value - 1) < 0.004).OrderBy(Function(c) Math.Abs(c.Radius * factor - value)).FirstOrDefault()
                If arc Is Nothing Then Continue For
                best = value
                exact = value / arc.Radius
            Next
            Return exact
        End Function

        ' Kontuuri sees olevad avad: jämedad suletud kontuurid; peenikesed ringid ja pikliku ava kaared ainult siis, kui
        ' keskpunkti läbivad telgjooned kahes suunas (Ø-märk, positsiooninumber ja kirja ringid ei ole avad).
        Private Shared Function Openings(best As Match, contour As List(Of LaserCurve), thin As List(Of LaserCurve), scene As DrawingScene, ByRef skipped As Integer) As List(Of List(Of LaserCurve))
            Dim outline = best.View.Outline, own = best.View.Curves, bends = best.Lines
            Dim within = Function(c As LaserCurve) As Boolean
                             Dim x = If(c.Kind = LaserCurveKind.Line, (c.X1 + c.X2) / 2, c.CX), y = If(c.Kind = LaserCurveKind.Line, (c.Y1 + c.Y2) / 2, c.CY)
                             Return InPolygon(outline, x, y) AndAlso Not own.Contains(c) AndAlso Not bends.Contains(c)
                         End Function
            Dim heavy = contour.Where(Function(c) within(c) AndAlso c.Length() > 0.3).ToList()
            Dim round = thin.Where(Function(c) c.Kind <> LaserCurveKind.Line AndAlso c.Radius > 0.4 AndAlso within(c)).ToList()
            Dim axes = thin.Where(Function(c) c.Kind = LaserCurveKind.Line AndAlso c.Length() > 0.4).ToList()
            Dim crossed = Function(cx As Double, cy As Double, r As Double) As Boolean
                              Dim directions As New List(Of Double)
                              For Each a In axes
                                  Dim l = a.Length()
                                  Dim mx = (a.X1 + a.X2) / 2 - cx, my = (a.Y1 + a.Y2) / 2 - cy
                                  If Math.Sqrt(mx * mx + my * my) > r * 1.6 + l / 2 Then Continue For
                                  If Math.Abs(mx * (a.Y2 - a.Y1) - my * (a.X2 - a.X1)) / l > 0.25 Then Continue For
                                  Dim angle = Math.Atan2(a.Y2 - a.Y1, a.X2 - a.X1)
                                  directions.Add((angle + 2 * Math.PI) Mod Math.PI)
                              Next
                              Return directions.Any(Function(p) directions.Any(Function(q) Math.Abs(Math.Sin(p - q)) > 0.7))
                          End Function
            Dim result As New List(Of List(Of LaserCurve))
            Dim circles As New List(Of LaserCurve)
            For Each c In heavy.Concat(round).Where(Function(q) q.Kind = LaserCurveKind.Circle).OrderByDescending(Function(q) q.Radius)
                Dim ring = c
                If circles.Any(Function(o) Math.Abs(o.CX - ring.CX) + Math.Abs(o.CY - ring.CY) < 0.1) Then Continue For
                If heavy.Contains(ring) OrElse crossed(ring.CX, ring.CY, ring.Radius) Then
                    circles.Add(ring)
                    result.Add(New List(Of LaserCurve) From {ring})
                ElseIf ring.Radius > 2.4 Then
                    skipped += 1
                End If
            Next
            Dim unused As New List(Of LaserCurve)
            For Each piece In Loops(heavy.Concat(round).Where(Function(q) q.Kind <> LaserCurveKind.Circle).ToList(), unused)
                Dim members = piece.Curves
                If members.Any(Function(c) heavy.Contains(c) OrElse c.Source IsNot Nothing AndAlso heavy.Contains(c.Source)) OrElse
                    members.Any(Function(c) c.Kind = LaserCurveKind.Arc AndAlso crossed(c.CX, c.CY, c.Radius)) Then result.Add(members)
            Next
            Return result
        End Function

        ' ---- suletud kontuurid -----------------------------------------------------------------

        Private Const Reach As Double = 0.25

        ''' <summary>Suletud kontuurid joontest; kontuurist kontuurini jooksvad sirged (paindejooned) lähevad nimekirja inner.</summary>
        Private Shared Function Loops(source As List(Of LaserCurve), inner As List(Of LaserCurve)) As List(Of Loop2)
            Dim result As New List(Of Loop2)
            Dim pieces = source.Where(Function(c) c.Kind <> LaserCurveKind.Circle AndAlso c.Length() > 0.05).ToList()
            If pieces.Count < 2 OrElse pieces.Count > 6000 Then Return result
            Dim nodes = NodesOf(pieces)
            Dim removed As New HashSet(Of LaserCurve)
            For i = 0 To pieces.Count - 1
                If pieces(i).Kind <> LaserCurveKind.Line OrElse pieces(i).Length() < 2 Then Continue For
                If Joins(pieces, nodes, i, True) AndAlso Joins(pieces, nodes, i, False) Then removed.Add(pieces(i))
            Next
            inner.AddRange(removed)
            pieces = pieces.Where(Function(c) Not removed.Contains(c)).ToList()
            ' Lahtised jupid ära, kuni jäävad ainult suletud ahelad.
            Dim changed = True
            While changed AndAlso pieces.Count > 1
                nodes = NodesOf(pieces)
                Dim degree = nodes.GroupBy(Function(n) n).ToDictionary(Function(g) g.Key, Function(g) g.Count())
                Dim keep = pieces.Where(Function(c, i) degree(nodes(2 * i)) > 1 AndAlso degree(nodes(2 * i + 1)) > 1).ToList()
                changed = keep.Count < pieces.Count
                pieces = keep
            End While
            If pieces.Count < 2 Then Return result
            nodes = NodesOf(pieces)
            Dim places = Enumerable.Range(0, nodes.Length).GroupBy(Function(n) nodes(n)).ToDictionary(Function(g) g.Key, Function(g) g.ToList())
            Dim centre = places.ToDictionary(Function(p) p.Key, Function(p) (X:=p.Value.Average(Function(n) EndX(pieces(n \ 2), n Mod 2 = 0)), Y:=p.Value.Average(Function(n) EndY(pieces(n \ 2), n Mod 2 = 0))))
            Dim seen(pieces.Count - 1) As Boolean
            For first = 0 To pieces.Count - 1
                If seen(first) Then Continue For
                Dim chain As New Loop2
                Dim at = 2 * first, ok = True
                Do
                    Dim index = at \ 2
                    If seen(index) Then
                        ok = index = first
                        Exit Do
                    End If
                    seen(index) = True
                    Dim forward = at Mod 2 = 0
                    Dim exitEnd = If(forward, at + 1, at - 1)
                    Dim a = centre(nodes(at)), b = centre(nodes(exitEnd))
                    chain.Curves.Add(Snapped(pieces(index), forward, a, b))
                    Dim others = places(nodes(exitEnd)).Where(Function(n) n <> exitEnd).ToList()
                    If others.Count <> 1 Then
                        ok = False
                        Exit Do
                    End If
                    at = others(0)
                Loop
                If Not ok OrElse chain.Curves.Count < 2 Then Continue For
                For Each c In chain.Curves
                    Dim steps = If(c.Kind = LaserCurveKind.Arc, Math.Max(8, CInt(Math.Ceiling(Math.Abs(c.Sweep()) / 0.02))), 1)
                    For k = 0 To steps - 1
                        chain.Outline.Add(c.PointAt(k / steps))
                    Next
                Next
                result.Add(chain)
            Next
            Return result
        End Function

        Private Shared Function EndX(c As LaserCurve, atStart As Boolean) As Double
            Return If(atStart, c.X1, c.X2)
        End Function

        Private Shared Function EndY(c As LaserCurve, atStart As Boolean) As Double
            Return If(atStart, c.Y1, c.Y2)
        End Function

        ' Iga joone otsad (2·i algus, 2·i+1 lõpp) sõlme numbriga: lähemal kui Reach on sama sõlm.
        Private Shared Function NodesOf(pieces As List(Of LaserCurve)) As Integer()
            Dim result(2 * pieces.Count - 1) As Integer
            Dim nodes As New List(Of (X As Double, Y As Double))
            Dim grid As New Dictionary(Of (Long, Long), List(Of Integer))
            For n = 0 To result.Length - 1
                Dim x = EndX(pieces(n \ 2), n Mod 2 = 0), y = EndY(pieces(n \ 2), n Mod 2 = 0)
                Dim gx = CLng(Math.Floor(x / Reach)), gy = CLng(Math.Floor(y / Reach))
                Dim best = -1, distance = Reach
                For ix = gx - 1 To gx + 1
                    For iy = gy - 1 To gy + 1
                        Dim cell As List(Of Integer) = Nothing
                        If Not grid.TryGetValue((ix, iy), cell) Then Continue For
                        For Each candidate In cell
                            Dim d = Math.Sqrt((nodes(candidate).X - x) ^ 2 + (nodes(candidate).Y - y) ^ 2)
                            If d <= distance Then best = candidate : distance = d
                        Next
                    Next
                Next
                If best < 0 Then
                    best = nodes.Count
                    nodes.Add((x, y))
                    If Not grid.ContainsKey((gx, gy)) Then grid((gx, gy)) = New List(Of Integer)
                    grid((gx, gy)).Add(best)
                End If
                result(n) = best
            Next
            Return result
        End Function

        ' Sirge ots toetub teise joone keskele või sõlme, kus kaks teist joont on teineteise jätk (T-ühendus).
        Private Shared Function Joins(pieces As List(Of LaserCurve), nodes As Integer(), index As Integer, atStart As Boolean) As Boolean
            Dim own = 2 * index + If(atStart, 0, 1)
            Dim others As New List(Of Integer)
            For n = 0 To nodes.Length - 1
                If n <> own AndAlso nodes(n) = nodes(own) Then others.Add(n)
            Next
            If others.Count = 2 Then
                Dim a = Outward(pieces(others(0) \ 2), others(0) Mod 2 = 0), b = Outward(pieces(others(1) \ 2), others(1) Mod 2 = 0)
                Return Math.Abs(a.X + b.X) + Math.Abs(a.Y + b.Y) < 0.25
            End If
            If others.Count > 0 Then Return False
            Dim x = EndX(pieces(index), atStart), y = EndY(pieces(index), atStart)
            For i = 0 To pieces.Count - 1
                If i <> index AndAlso OnCurve(pieces(i), x, y) Then Return True
            Next
            Return False
        End Function

        Private Shared Function Outward(c As LaserCurve, atStart As Boolean) As (X As Double, Y As Double)
            Dim p = c.PointAt(If(atStart, 0.02, 0.98)), x = EndX(c, atStart), y = EndY(c, atStart)
            Dim l = Math.Max(0.000001, Math.Sqrt((p.X - x) ^ 2 + (p.Y - y) ^ 2))
            Return ((p.X - x) / l, (p.Y - y) / l)
        End Function

        Private Shared Function OnCurve(c As LaserCurve, x As Double, y As Double) As Boolean
            If c.Kind = LaserCurveKind.Line Then Return ToSegment(c.X1, c.Y1, c.X2, c.Y2, x, y) <= Reach
            If Math.Abs(Math.Sqrt((x - c.CX) ^ 2 + (y - c.CY) ^ 2) - c.Radius) > Reach Then Return False
            Dim steps = Math.Max(12, CInt(Math.Ceiling(Math.Abs(c.Sweep()) / 0.02)))
            Dim last = c.PointAt(0)
            For k = 1 To steps
                Dim p = c.PointAt(k / steps)
                If ToSegment(last.X, last.Y, p.X, p.Y, x, y) <= Reach * 1.2 Then Return True
                last = p
            Next
            Return False
        End Function

        Private Shared Function Snapped(c As LaserCurve, forward As Boolean, a As (X As Double, Y As Double), b As (X As Double, Y As Double)) As LaserCurve
            If c.Kind = LaserCurveKind.Arc Then
                Dim m = c.PointAt(0.5)
                Dim arc = LaserCurve.ArcThrough(a.X, a.Y, m.X, m.Y, b.X, b.Y)
                If arc IsNot Nothing AndAlso arc.Kind = LaserCurveKind.Arc Then
                    arc.Source = c
                    Return arc
                End If
            End If
            Return New LaserCurve With {.Kind = LaserCurveKind.Line, .X1 = a.X, .Y1 = a.Y, .X2 = b.X, .Y2 = b.Y, .Source = c}
        End Function

        Private Shared Function ToSegment(x1 As Double, y1 As Double, x2 As Double, y2 As Double, x As Double, y As Double) As Double
            Dim dx = x2 - x1, dy = y2 - y1, l = dx * dx + dy * dy
            Dim t = If(l < 0.0000001, 0, Math.Clamp(((x - x1) * dx + (y - y1) * dy) / l, 0, 1))
            Return Math.Sqrt((x1 + t * dx - x) ^ 2 + (y1 + t * dy - y) ^ 2)
        End Function

        Private Shared Function ToOutline(outline As List(Of (X As Double, Y As Double)), x As Double, y As Double) As Double
            Dim best = Double.MaxValue
            For i = 0 To outline.Count - 1
                Dim a = outline(i), b = outline((i + 1) Mod outline.Count)
                best = Math.Min(best, ToSegment(a.X, a.Y, b.X, b.Y, x, y))
            Next
            Return best
        End Function

        Private Shared Function InPolygon(polygon As List(Of (X As Double, Y As Double)), x As Double, y As Double) As Boolean
            Dim inside = False
            Dim j = polygon.Count - 1
            For i = 0 To polygon.Count - 1
                If (polygon(i).Y > y) <> (polygon(j).Y > y) AndAlso x < (polygon(j).X - polygon(i).X) * (y - polygon(i).Y) / (polygon(j).Y - polygon(i).Y) + polygon(i).X Then inside = Not inside
                j = i
            Next
            Return inside
        End Function

        Private Shared Sub AddCurve(document As DxfDocument, c As LaserCurve, factor As Double, ox As Double, oy As Double)
            Dim at = Function(x As Double, y As Double) New Vector2((x - ox) * factor, (y - oy) * factor)
            If c.Kind = LaserCurveKind.Circle Then
                ' PDF ümardab koordinaadid: Ø12,1 on Ø12 (0,15 mm piires täisarv, muidu 0,1 mm täpsusega).
                Dim d = 2 * c.Radius * factor
                document.Entities.Add(New Circle(at(c.CX, c.CY), If(Math.Abs(d - Math.Round(d)) <= 0.15, Math.Round(d), Math.Round(d, 1)) / 2))
            ElseIf c.Kind = LaserCurveKind.Arc Then
                Dim a0 = Math.Atan2(c.Y1 - c.CY, c.X1 - c.CX) * 180 / Math.PI, a1 = Math.Atan2(c.Y2 - c.CY, c.X2 - c.CX) * 180 / Math.PI
                document.Entities.Add(If(c.Sweep() > 0, New Arc(at(c.CX, c.CY), c.Radius * factor, a0, a1), New Arc(at(c.CX, c.CY), c.Radius * factor, a1, a0)))
            Else
                document.Entities.Add(New Line(at(c.X1, c.Y1), at(c.X2, c.Y2)))
            End If
        End Sub
    End Class
End Namespace
