Imports System.Globalization
Imports System.Text.RegularExpressions
Imports DxfSorter.Laser

' Puuduvate mõõtude lisamine joonise vaatele (1.13.79, kasutaja 22.12.2026: "programm oleks suuteline lisama puuduvad mõõdud,
' tõmban kasti ümber ja siis täiustan mõõtudega"). Kasutaja valib kastiga vaate, programm pakub mõõdud, kasutaja jätab alles sobivad
' ja lisab ise juurde (kaks punkti). Mõõt on alati joonise geomeetriast mõõdetud pikkus × mõõtkava; joonisel juba olevat arvu märgib
' Existing. Kontuur eristatakse mõõdu- ja teljejoontest joone jämeduse (PDF) või kihi ja joonetüübi (DXF) järgi.
Public Enum DimensionKind
    Linear
    Diameter
    Radius
    Angle
End Enum

''' <summary>Üks lisatav mõõt. Koordinaadid on joonise ühikutes (PDF: paberi mm), Value on tegelik mõõt.</summary>
Public Class AddedDimension
    Public Property Kind As DimensionKind = DimensionKind.Linear
    Public Property Label As String = ""
    Public Property Value As Double
    Public Property Text As String = ""
    ' Mõõdetud punktid detailil.
    Public Property X1 As Double
    Public Property Y1 As Double
    Public Property X2 As Double
    Public Property Y2 As Double
    ' Mõõdujoone otsad (Linear); Diameter/Radius: noole ots ja teksti koht.
    Public Property LX1 As Double
    Public Property LY1 As Double
    Public Property LX2 As Double
    Public Property LY2 As Double
    ' Nurk ja raadius: keskpunkt, raadius ja nurgad (rad, vastupäeva).
    Public Property CX As Double
    Public Property CY As Double
    Public Property R As Double
    Public Property A0 As Double
    Public Property A1 As Double
    Public Property Chosen As Boolean = True
    ' Sama arv on valitud kastis juba kirjas.
    Public Property Existing As Boolean
    Public Property Manual As Boolean
End Class

''' <summary>Mõõdu joonistus: jooned, nooled (kolmnurgad) ja tekst joontena, et ekraanil ja PDF-is oleks sama pilt.</summary>
Public Class DimensionStrokes
    Public ReadOnly Property Lines As New List(Of (X1 As Double, Y1 As Double, X2 As Double, Y2 As Double))
    Public ReadOnly Property Arrows As New List(Of (X1 As Double, Y1 As Double, X2 As Double, Y2 As Double, X3 As Double, Y3 As Double))
End Class

''' <summary>Jooniselt loetud painutatud profiil: välismõõdud, märgiga nurgad ja paksus (mm).</summary>
Public Class BentViewProfile
    Public ReadOnly Property Sides As New List(Of Double)
    Public ReadOnly Property Angles As New List(Of Double)
    Public Property Thickness As Double
    ''' <summary>Külgvaate asukoht lehel.</summary>
    Public Property Box As (MinX As Double, MinY As Double, MaxX As Double, MaxY As Double)
End Class

Public Class ScaleGuess
    ' Tegelik mm joonise ühiku kohta (PDF 1:2 → 2).
    Public Property Factor As Double = 1
    ' Mitu eri mõõtu joonisel seda kinnitab.
    Public Property Votes As Integer
    Public Property Note As String = ""
    Public ReadOnly Property Confirmed As Boolean
        Get
            Return Votes >= 2
        End Get
    End Property
End Class

Public NotInheritable Class AutoDimensions
    Private Sub New()
    End Sub

    Private Const AngleTolerance As Double = 0.0087 ' 0,5°

    ''' <summary>Lõik kontuurist: suunavektor, pikkus ja algpunkt.</summary>
    Private NotInheritable Class Seg
        Public X1 As Double, Y1 As Double, X2 As Double, Y2 As Double
        Public Function Len() As Double
            Return Math.Sqrt((X2 - X1) ^ 2 + (Y2 - Y1) ^ 2)
        End Function
        Public Function Ux() As Double
            Return (X2 - X1) / Len()
        End Function
        Public Function Uy() As Double
            Return (Y2 - Y1) / Len()
        End Function
        Public Function Distance(x As Double, y As Double) As Double
            Return Math.Abs((x - X1) * -Uy() + (y - Y1) * Ux())
        End Function
        Public Function Along(x As Double, y As Double) As Double
            Return (x - X1) * Ux() + (y - Y1) * Uy()
        End Function
    End Class

    Private NotInheritable Class Leg
        Public A As Seg, B As Seg
        Public Thickness As Double
        Public Function MidX() As Double
            Return (A.X1 + A.X2 + B.X1 + B.X2) / 4
        End Function
        Public Function MidY() As Double
            Return (A.Y1 + A.Y2 + B.Y1 + B.Y2) / 4
        End Function
        Public Function Length() As Double
            Return Math.Max(A.Len(), B.Len())
        End Function
    End Class

    Private Shared Function RoundText(value As Double) As String
        Return If(Math.Abs(value - Math.Round(value)) < 0.12, ValueText(Math.Round(value)), ValueText(value))
    End Function

    Public Shared Function ValueText(value As Double, Optional decimals As Integer = 1) As String
        Dim rounded = Math.Round(value, decimals, MidpointRounding.AwayFromZero)
        If Math.Abs(value - Math.Round(value)) < 0.05 Then rounded = Math.Round(value)
        Return rounded.ToString("0." & New String("#"c, decimals), CultureInfo.InvariantCulture).Replace("."c, ","c)
    End Function

    Private Shared Function Cross(ax As Double, ay As Double, bx As Double, by As Double) As Double
        Return ax * by - ay * bx
    End Function

    Private Shared Function Hypot(x As Double, y As Double) As Double
        Return Math.Sqrt(x * x + y * y)
    End Function

    Private Shared Function Intersect(a As Seg, b As Seg) As (X As Double, Y As Double)?
        Dim d = Cross(a.Ux(), a.Uy(), b.Ux(), b.Uy())
        If Math.Abs(d) < 0.02 Then Return Nothing
        Dim t = Cross(b.X1 - a.X1, b.Y1 - a.Y1, b.Ux(), b.Uy()) / d
        Return (a.X1 + a.Ux() * t, a.Y1 + a.Uy() * t)
    End Function

    Private Shared Function Parallel(a As Seg, b As Seg) As Boolean
        Return Math.Abs(Cross(a.Ux(), a.Uy(), b.Ux(), b.Uy())) < AngleTolerance
    End Function

    ' Ühel sirgel otsapidi või kattuvad lõigud üheks (servajoon poolitab pikema serva).
    Private Shared Function MergeLines(source As List(Of Seg), gap As Double) As List(Of Seg)
        Dim result = source.OrderByDescending(Function(s) s.Len()).ToList()
        Dim i = 0
        While i < result.Count
            Dim j = i + 1
            Dim changed = False
            While j < result.Count
                Dim a = result(i), b = result(j)
                If Parallel(a, b) AndAlso a.Distance(b.X1, b.Y1) <= gap AndAlso a.Distance(b.X2, b.Y2) <= gap Then
                    Dim t1 = a.Along(b.X1, b.Y1), t2 = a.Along(b.X2, b.Y2), length = a.Len()
                    If Math.Min(t1, t2) <= length + gap AndAlso Math.Max(t1, t2) >= -gap Then
                        Dim lo = Math.Min(0, Math.Min(t1, t2)), hi = Math.Max(length, Math.Max(t1, t2))
                        result(i) = New Seg With {.X1 = a.X1 + a.Ux() * lo, .Y1 = a.Y1 + a.Uy() * lo, .X2 = a.X1 + a.Ux() * hi, .Y2 = a.Y1 + a.Uy() * hi}
                        result.RemoveAt(j)
                        changed = True
                        Continue While
                    End If
                End If
                j += 1
            End While
            If Not changed Then i += 1
        End While
        Return result
    End Function

    Private Shared Function LayerIsNotation(layer As String) As Boolean
        Return LayerRules.Removes(layer)
    End Function

    Private Shared ReadOnly ThinLinetype As New Regex("(?i)(center|centre|hidden|hidn|dash|phantom|dot|telg|peit)", RegexOptions.CultureInvariant)
    Private Shared ReadOnly AxisLinetype As New Regex("(?i)(center|centre|dashdot|phantom|telg)", RegexOptions.CultureInvariant)

    ''' <summary>Kastis olevad jooned: kontuur (jämedad või pidevad) ja teljejooned (peenikesed, katkendlikud).</summary>
    Private Shared Sub Split(scene As DrawingScene, minX As Double, minY As Double, maxX As Double, maxY As Double, hidden As ICollection(Of String),
                             contour As List(Of LaserCurve), thin As List(Of LaserCurve), axes As List(Of LaserCurve))
        Dim inside = scene.Visible(hidden).SelectMany(Function(e) e.Curves.Select(Function(c) (Entity:=e, Curve:=c))).Where(
            Function(item)
                Dim box = item.Curve.Bounds()
                Return box.MinX >= minX AndAlso box.MaxX <= maxX AndAlso box.MinY >= minY AndAlso box.MaxY <= maxY
            End Function).ToList()
        If inside.Count = 0 Then Return
        ' Joone jämedus on teada (PDF): kontuur on jämedam pool. Jämedaim klass peab olema päris kontuur, mitte üks juhuslik joon.
        Dim threshold = 0.0
        Dim weights = inside.Where(Function(i) i.Entity.Weight > 0).GroupBy(Function(i) Math.Round(i.Entity.Weight, 3)).
            Select(Function(g) (Weight:=g.Key, Length:=g.Sum(Function(i) i.Curve.Length()))).OrderByDescending(Function(g) g.Weight).ToList()
        If weights.Count > 1 Then
            Dim total = weights.Sum(Function(w) w.Length)
            Dim heavy = weights.First(Function(w) w.Length >= total * 0.05)
            If weights.Any(Function(w) w.Weight < heavy.Weight * 0.75) Then threshold = heavy.Weight * 0.75
        End If
        For Each item In inside
            Dim notation = LayerIsNotation(item.Entity.Layer)
            Dim isAxis = AxisLinetype.IsMatch(item.Entity.Linetype) OrElse String.Equals(LayerRules.RoleOf(item.Entity.Layer), "keskjoon", StringComparison.Ordinal)
            If isAxis Then axes.Add(item.Curve)
            If notation OrElse ThinLinetype.IsMatch(item.Entity.Linetype) OrElse (threshold > 0 AndAlso item.Entity.Weight < threshold) Then
                thin.Add(item.Curve)
            Else
                contour.Add(item.Curve)
            End If
        Next
    End Sub

    ''' <summary>Teljed: teljejoone tüüpi sirged ja peenikesed katkendlikud sirged (vähemalt kaks tükki samal sirgel, vahed tükkide vahel).</summary>
    Private Shared Function FindAxes(thin As List(Of LaserCurve), axisCurves As List(Of LaserCurve), tolerance As Double) As List(Of Seg)
        Dim toSeg = Function(c As LaserCurve) New Seg With {.X1 = c.X1, .Y1 = c.Y1, .X2 = c.X2, .Y2 = c.Y2}
        Dim result = axisCurves.Where(Function(c) c.Kind = LaserCurveKind.Line AndAlso c.Length() > tolerance * 5).Select(toSeg).ToList()
        Dim pieces = thin.Where(Function(c) c.Kind = LaserCurveKind.Line AndAlso c.Length() > tolerance * 2).Select(toSeg).ToList()
        Dim used As New HashSet(Of Seg)
        For Each first In pieces.OrderByDescending(Function(p) p.Len())
            If used.Contains(first) Then Continue For
            Dim same = pieces.Where(Function(p) Not used.Contains(p) AndAlso Parallel(first, p) AndAlso first.Distance(p.X1, p.Y1) <= tolerance AndAlso first.Distance(p.X2, p.Y2) <= tolerance).
                Select(Function(p) (Lo:=Math.Min(first.Along(p.X1, p.Y1), first.Along(p.X2, p.Y2)), Hi:=Math.Max(first.Along(p.X1, p.Y1), first.Along(p.X2, p.Y2)), Piece:=p)).
                OrderBy(Function(p) p.Lo).ToList()
            Dim start = same.FindIndex(Function(p) p.Piece Is first)
            Dim lo = start, hi = start
            Dim reach = first.Len() * 1.5
            While lo > 0 AndAlso same(lo).Lo - same(lo - 1).Hi <= reach : lo -= 1 : End While
            While hi < same.Count - 1 AndAlso same(hi + 1).Lo - same(hi).Hi <= reach : hi += 1 : End While
            used.Add(first)
            If hi - lo < 1 Then Continue For
            For k = lo To hi : used.Add(same(k).Piece) : Next
            Dim a = same(lo).Lo, b = same.GetRange(lo, hi - lo + 1).Max(Function(p) p.Hi)
            result.Add(New Seg With {.X1 = first.X1 + first.Ux() * a, .Y1 = first.Y1 + first.Uy() * a, .X2 = first.X1 + first.Ux() * b, .Y2 = first.Y1 + first.Uy() * b})
        Next
        Return result
    End Function

    ' Painutatud (või sirge) lehe külgvaade: paralleelsete servade paarid ühesuguse vahega.
    Private Shared Function FindLegs(lines As List(Of Seg)) As List(Of Leg)
        Dim candidates As New List(Of Leg)
        For i = 0 To lines.Count - 1
            For j = i + 1 To lines.Count - 1
                Dim a = lines(i), b = lines(j)
                If Not Parallel(a, b) Then Continue For
                Dim d = a.Distance((b.X1 + b.X2) / 2, (b.Y1 + b.Y2) / 2)
                Dim shorter = Math.Min(a.Len(), b.Len())
                If d <= 0 OrElse shorter < d * 1.5 Then Continue For
                Dim t1 = a.Along(b.X1, b.Y1), t2 = a.Along(b.X2, b.Y2)
                Dim overlap = Math.Min(a.Len(), Math.Max(t1, t2)) - Math.Max(0, Math.Min(t1, t2))
                If overlap < shorter * 0.5 Then Continue For
                candidates.Add(New Leg With {.A = a, .B = b, .Thickness = d})
            Next
        Next
        Dim empty As New List(Of Leg)
        If candidates.Count = 0 Then Return empty
        ' Paksus = vahe, mis katab kõige pikema osa kontuurist; samal servapaaril ei ole kahte paksust.
        Dim best As List(Of Leg) = Nothing, bestScore = 0.0
        For Each seed In candidates
            Dim t = seed.Thickness
            Dim group As New List(Of Leg), taken As New HashSet(Of Seg)
            For Each item In candidates.Where(Function(c) Math.Abs(c.Thickness - t) <= Math.Max(t * 0.03, 0.0001)).OrderByDescending(Function(c) c.Length())
                If taken.Contains(item.A) OrElse taken.Contains(item.B) Then Continue For
                taken.Add(item.A) : taken.Add(item.B)
                group.Add(item)
            Next
            Dim score = group.Sum(Function(g) g.A.Len() + g.B.Len())
            If score > bestScore * 1.0001 OrElse (score >= bestScore * 0.98 AndAlso best IsNot Nothing AndAlso t < best(0).Thickness) Then
                bestScore = Math.Max(score, bestScore)
                best = group
            End If
        Next
        Dim totalLength = lines.Sum(Function(l) l.Len())
        If best Is Nothing OrElse bestScore < totalLength * 0.6 Then Return empty
        If best.Count = 1 AndAlso best(0).Thickness > best(0).Length() * 0.12 Then Return empty
        If best.Count > 1 AndAlso best.Max(Function(l) l.Length()) < best(0).Thickness * 4 Then Return empty
        Return best
    End Function

    ''' <summary>Pakub valitud kasti (joonise koordinaatides) vaatele mõõdud. factor = tegelik mm joonise ühiku kohta, textHeight = arvu kõrgus joonise ühikutes.</summary>
    Public Shared Function Propose(scene As DrawingScene, x1 As Double, y1 As Double, x2 As Double, y2 As Double, factor As Double, textHeight As Double,
                                   Optional hidden As ICollection(Of String) = Nothing, Optional ByRef note As String = Nothing) As List(Of AddedDimension)
        If scene Is Nothing Then Throw New ArgumentNullException(NameOf(scene))
        If Not (factor > 0) OrElse Not Double.IsFinite(factor) Then Throw New ArgumentException("Mõõtkava peab olema positiivne.")
        Dim minX = Math.Min(x1, x2), maxX = Math.Max(x1, x2), minY = Math.Min(y1, y2), maxY = Math.Max(y1, y2)
        Dim contour As New List(Of LaserCurve), thin As New List(Of LaserCurve), axisCurves As New List(Of LaserCurve)
        Split(scene, minX, minY, maxX, maxY, hidden, contour, thin, axisCurves)
        Dim result As New List(Of AddedDimension)
        If contour.Count = 0 Then
            note = "Kastis ei ole kontuuri. Tõmba kast nii, et kogu vaade jääb sisse."
            Return result
        End If
        Dim boxes = contour.Select(Function(c) c.Bounds()).ToList()
        Dim left = boxes.Min(Function(b) b.MinX), right = boxes.Max(Function(b) b.MaxX), bottom = boxes.Min(Function(b) b.MinY), top = boxes.Max(Function(b) b.MaxY)
        Dim size = Math.Max(right - left, top - bottom)
        If size <= 0 Then Return result
        Dim tolerance = size * 0.002
        Dim lines = MergeLines(contour.Where(Function(c) c.Kind = LaserCurveKind.Line AndAlso c.Length() > tolerance).
            Select(Function(c) New Seg With {.X1 = c.X1, .Y1 = c.Y1, .X2 = c.X2, .Y2 = c.Y2}).ToList(), tolerance * 0.5)
        Dim axes = FindAxes(thin, axisCurves, tolerance * 0.5)
        Dim circles = contour.Where(Function(c) c.Kind = LaserCurveKind.Circle).ToList()
        Dim legs = If(circles.Count = 0, FindLegs(lines), New List(Of Leg))
        If legs.Count > 0 Then
            ProposeProfile(result, legs, axes, factor, textHeight, left, bottom, right, top)
            note = If(legs.Count > 1, "Painutatud lehe külgvaade: " & legs.Count.ToString(CultureInfo.InvariantCulture) & " osa.", "Lehe külgvaade.")
        Else
            ' Avad võivad olla joonistatud peenema joonega: täisring, mille keskpunkt on kontuuri sees, on ava (positsiooninumbri ring jääb välja).
            Dim loops = LaserLoops.Build(contour, tolerance)
            circles.AddRange(thin.Where(Function(c) c.Kind = LaserCurveKind.Circle AndAlso (c.Radius * 2 >= textHeight OrElse
                                axes.Any(Function(a) a.Distance(c.CX, c.CY) <= tolerance AndAlso a.Along(c.CX, c.CY) > 0 AndAlso a.Along(c.CX, c.CY) < a.Len())) AndAlso loops.Any(Function(l) l.ContainsPoint(c.CX, c.CY) AndAlso l.Area > Math.PI * c.Radius * c.Radius * 1.5)))
            ProposePlane(result, lines, circles, contour, factor, textHeight, left, bottom, right, top, tolerance)
            note = "Tasapinnaline vaade."
        End If
        MarkExisting(result, scene, minX, minY, maxX, maxY, hidden)
        Return result
    End Function

    Private Shared Function Linear(label As String, x1 As Double, y1 As Double, x2 As Double, y2 As Double, dirX As Double, dirY As Double,
                                   offX As Double, offY As Double, factor As Double) As AddedDimension
        ' Mõõt suunas (dirX, dirY); mõõdujoon läbib punkti (offX, offY).
        Dim t1 = (x1 - offX) * dirX + (y1 - offY) * dirY, t2 = (x2 - offX) * dirX + (y2 - offY) * dirY
        Dim value = Math.Abs(t2 - t1) * factor
        Return New AddedDimension With {.Label = label, .Value = value, .Text = ValueText(value), .X1 = x1, .Y1 = y1, .X2 = x2, .Y2 = y2,
            .LX1 = offX + dirX * t1, .LY1 = offY + dirY * t1, .LX2 = offX + dirX * t2, .LY2 = offY + dirY * t2}
    End Function

    Private Shared Function FindJoints(legs As List(Of Leg), t As Double) As List(Of (A As Leg, B As Leg, InnerX As Double, InnerY As Double, OuterX As Double, OuterY As Double))
        Dim near = t * 6
        ' Naabrid: osad, mille otsad on kõrvuti ja suund erinev.
        Dim joints As New List(Of (A As Leg, B As Leg, InnerX As Double, InnerY As Double, OuterX As Double, OuterY As Double))
        For i = 0 To legs.Count - 1
            For j = i + 1 To legs.Count - 1
                Dim a = legs(i), b = legs(j)
                If Parallel(a.A, b.A) Then Continue For
                Dim corners As New List(Of (X As Double, Y As Double, Sum As Double))
                For Each s In {a.A, a.B}
                    For Each u In {b.A, b.B}
                        Dim p = Intersect(s, u)
                        If p.HasValue Then corners.Add((p.Value.X, p.Value.Y, Hypot(p.Value.X - a.MidX(), p.Value.Y - a.MidY()) + Hypot(p.Value.X - b.MidX(), p.Value.Y - b.MidY())))
                    Next
                Next
                If corners.Count < 4 Then Continue For
                Dim inner = corners.OrderBy(Function(c) c.Sum).First(), outer = corners.OrderByDescending(Function(c) c.Sum).First()
                Dim gap = Function(leg As Leg) New Double() {Hypot(leg.A.X1 - inner.X, leg.A.Y1 - inner.Y), Hypot(leg.A.X2 - inner.X, leg.A.Y2 - inner.Y),
                              Hypot(leg.B.X1 - inner.X, leg.B.Y1 - inner.Y), Hypot(leg.B.X2 - inner.X, leg.B.Y2 - inner.Y)}.Min()
                If gap(a) > near OrElse gap(b) > near Then Continue For
                joints.Add((a, b, inner.X, inner.Y, outer.X, outer.Y))
            Next
        Next
        Return joints
    End Function

    ''' <summary>
    ''' Painutatud detaili külgvaade joonise lehelt: välismõõdud, nurgad (kõrvalekalle sirgest, + vasakule/üles, − paremale/alla) ja paksus.
    ''' Otsitakse jämeda joonega ühendatud kujundite hulgast (kasti ei ole vaja). Nothing, kui külgvaadet ei ole või neid on mitu erinevat.
    ''' </summary>
    Public Shared Function FindBentProfile(scene As DrawingScene, factor As Double, Optional ByRef note As String = Nothing) As BentViewProfile
        Dim found As New List(Of BentViewProfile)
        For Each box In Outlines(scene)
            Dim contour As New List(Of LaserCurve), thin As New List(Of LaserCurve), axisCurves As New List(Of LaserCurve)
            Dim pad = Math.Max(box.MaxX - box.MinX, box.MaxY - box.MinY) * 0.002
            Split(scene, box.MinX - pad, box.MinY - pad, box.MaxX + pad, box.MaxY + pad, Nothing, contour, thin, axisCurves)
            If contour.Count = 0 OrElse contour.Any(Function(c) c.Kind = LaserCurveKind.Circle) Then Continue For
            Dim tolerance = pad
            Dim lines = MergeLines(contour.Where(Function(c) c.Kind = LaserCurveKind.Line AndAlso c.Length() > tolerance).
                Select(Function(c) New Seg With {.X1 = c.X1, .Y1 = c.Y1, .X2 = c.X2, .Y2 = c.Y2}).ToList(), tolerance * 0.5)
            Dim legs = FindLegs(lines)
            If legs.Count < 2 Then Continue For
            ' Suured kaared tähendavad, et see ei ole lehe külgvaade; painde enda kaared on paksuse suurusjärgus.
            Dim t = legs.Average(Function(l) l.Thickness)
            If contour.Any(Function(c) c.Kind = LaserCurveKind.Arc AndAlso c.Length() > t * 12) Then Continue For
            Dim profile = Chain(legs, t, factor)
            If profile IsNot Nothing Then
                profile.Box = box
                found.Add(profile)
            End If
        Next
        Dim distinct = found.GroupBy(Function(p) String.Join("|", p.Sides.Select(Function(x) Math.Round(x)).OrderBy(Function(x) x)) & "/" & String.Join("|", p.Angles.Select(Function(a) Math.Round(Math.Abs(a))).OrderBy(Function(a) a))).ToList()
        If distinct.Count = 1 Then Return distinct(0).First()
        note = If(distinct.Count = 0, "Joonisel ei leitud painutatud lehe külgvaadet (kaks paralleelset serva ühesuguse vahega).",
                  "Joonisel on " & distinct.Count.ToString(CultureInfo.InvariantCulture) & " erinevat külgvaadet.")
        Return Nothing
    End Function

    ''' <summary>Kogu lehe jooned: kontuur (jämedad) ja peenikesed (mõõdud, teljed, varjatud jooned).</summary>
    Friend Shared Sub SheetCurves(scene As DrawingScene, contour As List(Of LaserCurve), thin As List(Of LaserCurve))
        Dim summary = scene.Summary(Nothing, False)
        Split(scene, summary.MinX - 1, summary.MinY - 1, summary.MaxX + 1, summary.MaxY + 1, Nothing, contour, thin, New List(Of LaserCurve))
    End Sub

    ' Omavahel otsapidi ühendatud kontuurijoonte ümbrised.
    Friend Shared Function Outlines(scene As DrawingScene, Optional fewest As Integer = 6) As List(Of (MinX As Double, MinY As Double, MaxX As Double, MaxY As Double))
        Dim contour As New List(Of LaserCurve), thin As New List(Of LaserCurve), axes As New List(Of LaserCurve)
        Dim summary = scene.Summary(Nothing, False)
        Split(scene, summary.MinX - 1, summary.MinY - 1, summary.MaxX + 1, summary.MaxY + 1, Nothing, contour, thin, axes)
        Dim result As New List(Of (MinX As Double, MinY As Double, MaxX As Double, MaxY As Double))
        Dim pieces = contour.Where(Function(c) c.Kind <> LaserCurveKind.Circle).Take(20000).ToList()
        If pieces.Count = 0 Then Return result
        Dim reach = Math.Max(summary.Width, summary.Height) * 0.0006
        Dim parent = Enumerable.Range(0, pieces.Count).ToArray()
        Dim root = Function(n As Integer) As Integer
                       While parent(n) <> n
                           parent(n) = parent(parent(n))
                           n = parent(n)
                       End While
                       Return n
                   End Function
        Dim grid As New Dictionary(Of (Long, Long), List(Of (X As Double, Y As Double, Index As Integer)))
        For i = 0 To pieces.Count - 1
            For Each p In {(X:=pieces(i).X1, Y:=pieces(i).Y1), (X:=pieces(i).X2, Y:=pieces(i).Y2)}
                Dim gx = CLng(Math.Floor(p.X / reach)), gy = CLng(Math.Floor(p.Y / reach))
                For ix = gx - 1 To gx + 1
                    For iy = gy - 1 To gy + 1
                        Dim cell As List(Of (X As Double, Y As Double, Index As Integer)) = Nothing
                        If Not grid.TryGetValue((ix, iy), cell) Then Continue For
                        For Each other In cell
                            If Math.Abs(other.X - p.X) <= reach AndAlso Math.Abs(other.Y - p.Y) <= reach Then parent(root(other.Index)) = root(i)
                        Next
                    Next
                Next
                Dim own As List(Of (X As Double, Y As Double, Index As Integer)) = Nothing
                If Not grid.TryGetValue((gx, gy), own) Then
                    own = New List(Of (X As Double, Y As Double, Index As Integer))
                    grid((gx, gy)) = own
                End If
                own.Add((p.X, p.Y, i))
            Next
        Next
        For Each group In Enumerable.Range(0, pieces.Count).GroupBy(Function(n) root(n)).Where(Function(g) g.Count() >= fewest AndAlso g.Count() <= 400)
            Dim boxes = group.Select(Function(n) pieces(n).Bounds()).ToList()
            result.Add((boxes.Min(Function(b) b.MinX), boxes.Min(Function(b) b.MinY), boxes.Max(Function(b) b.MaxX), boxes.Max(Function(b) b.MaxY)))
        Next
        Return result
    End Function

    ' Osad järjekorras vasakust otsast; iga osa pikkus välisnurgast välisnurgani.
    Private Shared Function Chain(legs As List(Of Leg), t As Double, factor As Double) As BentViewProfile
        Dim joints = FindJoints(legs, t)
        If joints.Count <> legs.Count - 1 Then Return Nothing
        Dim ends = legs.Where(Function(l) joints.Where(Function(j) j.A Is l OrElse j.B Is l).Count() = 1).ToList()
        If ends.Count <> 2 Then Return Nothing
        Dim current = ends.OrderBy(Function(l) l.MidX()).First()
        Dim previous As Leg = Nothing
        Dim entryPoint As (X As Double, Y As Double)? = Nothing
        Dim result As New BentViewProfile With {.Thickness = t * factor}
        Dim lastDirection = 0.0
        For count = 1 To legs.Count
            Dim leg = current, back = previous
            Dim nextJoint = joints.Where(Function(j) (j.A Is leg OrElse j.B Is leg) AndAlso (back Is Nothing OrElse Not (j.A Is back OrElse j.B Is back))).ToList()
            If nextJoint.Count > 1 OrElse (nextJoint.Count = 0 AndAlso count < legs.Count) Then Return Nothing
            Dim points = {(X:=leg.A.X1, Y:=leg.A.Y1), (X:=leg.A.X2, Y:=leg.A.Y2), (X:=leg.B.X1, Y:=leg.B.Y1), (X:=leg.B.X2, Y:=leg.B.Y2)}
            Dim ux = leg.A.Ux(), uy = leg.A.Uy()
            Dim exitPoint As (X As Double, Y As Double)? = Nothing
            If nextJoint.Count = 1 Then exitPoint = (nextJoint(0).OuterX, nextJoint(0).OuterY)
            ' Suund ahela järgi: sisenemisest väljumiseni.
            Dim forward = If(exitPoint.HasValue, (exitPoint.Value.X - leg.MidX()) * ux + (exitPoint.Value.Y - leg.MidY()) * uy,
                             (leg.MidX() - entryPoint.Value.X) * ux + (leg.MidY() - entryPoint.Value.Y) * uy)
            If forward < 0 Then ux = -ux : uy = -uy
            Dim projections = points.Select(Function(p) p.X * ux + p.Y * uy).ToList()
            Dim start = If(entryPoint.HasValue, entryPoint.Value.X * ux + entryPoint.Value.Y * uy, projections.Min())
            Dim finish = If(exitPoint.HasValue, exitPoint.Value.X * ux + exitPoint.Value.Y * uy, projections.Max())
            result.Sides.Add((finish - start) * factor)
            Dim direction = Math.Atan2(uy, ux) * 180 / Math.PI
            If count > 1 Then
                Dim turn = direction - lastDirection
                While turn > 180 : turn -= 360 : End While
                While turn < -180 : turn += 360 : End While
                result.Angles.Add(turn)
            End If
            lastDirection = direction
            If nextJoint.Count = 1 Then
                previous = leg
                current = If(nextJoint(0).A Is leg, nextJoint(0).B, nextJoint(0).A)
                entryPoint = exitPoint
            End If
        Next
        Return If(result.Sides.All(Function(x) x > 0), result, Nothing)
    End Function

    Private Shared Sub ProposeProfile(result As List(Of AddedDimension), legs As List(Of Leg), axes As List(Of Seg), factor As Double, h As Double,
                                      left As Double, bottom As Double, right As Double, top As Double)
        Dim t = legs.Average(Function(l) l.Thickness)
        Dim joints = FindJoints(legs, t)
        Dim centreX = (left + right) / 2, centreY = (bottom + top) / 2
        Dim number = 0
        For Each leg In legs.OrderBy(Function(l) l.MidX()).ThenBy(Function(l) l.MidY())
            number += 1
            Dim current = leg
            Dim ux = leg.A.Ux(), uy = leg.A.Uy()
            If ux < -0.000001 OrElse (Math.Abs(ux) <= 0.000001 AndAlso uy < 0) Then ux = -ux : uy = -uy
            Dim along = Function(x As Double, y As Double) x * ux + y * uy
            Dim mid = along(leg.MidX(), leg.MidY())
            Dim ends = {(leg.A.X1, leg.A.Y1), (leg.A.X2, leg.A.Y2), (leg.B.X1, leg.B.Y1), (leg.B.X2, leg.B.Y2)}.ToList()
            Dim startPoint = ends.OrderBy(Function(p) along(p.Item1, p.Item2)).First(), endPoint = ends.OrderByDescending(Function(p) along(p.Item1, p.Item2)).First()
            Dim startJoint = False, endJoint = False
            For Each joint In joints.Where(Function(q) q.A Is current OrElse q.B Is current)
                ' Kui joonisel on painde telg sisenurga kohal, mõõdetakse sinna, muidu välisnurgani.
                Dim jx = joint.InnerX, jy = joint.InnerY
                Dim atInner = axes.Any(Function(q) q.Distance(jx, jy) <= t * 0.12 AndAlso q.Along(jx, jy) >= -t AndAlso q.Along(jx, jy) <= q.Len() + t)
                Dim px = If(atInner, joint.InnerX, joint.OuterX), py = If(atInner, joint.InnerY, joint.OuterY)
                If along(joint.OuterX, joint.OuterY) < mid Then
                    startPoint = (px, py) : startJoint = True
                Else
                    endPoint = (px, py) : endJoint = True
                End If
            Next
            ' Mõõdud detailist väljapoole: üles, kui osa on ülemises pooles või tasa, muidu alla.
            Dim nx = -uy, ny = ux
            Dim side = (leg.MidX() - centreX) * nx + (leg.MidY() - centreY) * ny
            If side < -t * 0.5 Then nx = -nx : ny = -ny
            Dim topOffset = ends.Max(Function(p) p.Item1 * nx + p.Item2 * ny)
            Dim place = Function(level As Integer) As (X As Double, Y As Double)
                            Dim offset = topOffset + h * 3 + level * h * 2.6
                            Return (nx * offset + ux * mid, ny * offset + uy * mid)
                        End Function
            ' Avade teljed: risti osaga, läbivad paksuse mõlemalt poolt.
            Dim holes As New List(Of (X As Double, Y As Double, S As Double))
            For Each axis In axes
                If Math.Abs(axis.Ux() * ux + axis.Uy() * uy) > 0.02 Then Continue For
                Dim s = along((axis.X1 + axis.X2) / 2, (axis.Y1 + axis.Y2) / 2)
                If s <= along(startPoint.Item1, startPoint.Item2) + t * 0.2 OrElse s >= along(endPoint.Item1, endPoint.Item2) - t * 0.2 Then Continue For
                Dim o1 = axis.X1 * nx + axis.Y1 * ny, o2 = axis.X2 * nx + axis.Y2 * ny
                Dim low = ends.Min(Function(p) p.Item1 * nx + p.Item2 * ny)
                If Math.Max(o1, o2) < topOffset + t * 0.08 OrElse Math.Min(o1, o2) > low - t * 0.08 Then Continue For
                Dim s0 = s
                If holes.Any(Function(q) Math.Abs(q.S - s0) < t * 0.05) Then Continue For
                holes.Add((nx * Math.Max(o1, o2) + ux * s, ny * Math.Max(o1, o2) + uy * s, s))
            Next
            Dim datum = If(endJoint OrElse Not startJoint, endPoint, startPoint)
            If Not endJoint AndAlso Not startJoint Then datum = startPoint
            Dim row = 0
            For Each hole In holes.OrderBy(Function(q) Math.Abs(q.S - along(datum.Item1, datum.Item2)))
                Dim at = place(row)
                result.Add(Linear("Telg " & If(startJoint OrElse endJoint, "paindest", "servast"), hole.X, hole.Y, datum.Item1, datum.Item2, ux, uy, at.X, at.Y, factor))
                row += 1
            Next
            Dim spot = place(row)
            result.Add(Linear(If(legs.Count > 1, "Osa " & number.ToString(CultureInfo.InvariantCulture), "Pikkus"), startPoint.Item1, startPoint.Item2, endPoint.Item1, endPoint.Item2, ux, uy, spot.X, spot.Y, factor))
        Next
        ' Paksus vabas otsas.
        Dim freeLeg = legs.OrderByDescending(Function(l) l.Length()).First()
        Dim fux = freeLeg.A.Ux(), fuy = freeLeg.A.Uy()
        Dim jointAt = joints.Where(Function(q) q.A Is freeLeg OrElse q.B Is freeLeg).Select(Function(q) (q.InnerX - freeLeg.MidX()) * fux + (q.InnerY - freeLeg.MidY()) * fuy).ToList()
        ' Vaba ots on paindest eemal (ilma paindeta: algussuund vasakule/alla).
        If If(jointAt.Count > 0, jointAt(0) > 0, fux > 0.000001 OrElse (Math.Abs(fux) <= 0.000001 AndAlso fuy > 0)) Then fux = -fux : fuy = -fuy
        Dim pick = Function(s As Seg) If((s.X1 - s.X2) * fux + (s.Y1 - s.Y2) * fuy > 0, (X:=s.X1, Y:=s.Y1), (X:=s.X2, Y:=s.Y2))
        Dim e1 = pick(freeLeg.A), e2 = pick(freeLeg.B)
        Dim far = Math.Max(e1.X * fux + e1.Y * fuy, e2.X * fux + e2.Y * fuy) + h * 2
        Dim perpX = -fuy, perpY = fux
        result.Add(Linear("Paksus", e1.X, e1.Y, e2.X, e2.Y, perpX, perpY, fux * far, fuy * far, factor))
        ' Nurgad: osade vaheline nurk (180° = sirge).
        For Each joint In joints
            Dim vx = joint.InnerX, vy = joint.InnerY
            Dim a0 = Math.Atan2(joint.A.MidY() - vy, joint.A.MidX() - vx), a1 = Math.Atan2(joint.B.MidY() - vy, joint.B.MidX() - vx)
            ' Suund piki osa, mitte keskpunkti järgi (paksus kallutaks nurka).
            a0 = Snapped(joint.A.A, a0) : a1 = Snapped(joint.B.A, a1)
            Dim sweep = a1 - a0
            While sweep < 0 : sweep += 2 * Math.PI : End While
            While sweep >= 2 * Math.PI : sweep -= 2 * Math.PI : End While
            If sweep > Math.PI Then
                a0 = a1 : sweep = 2 * Math.PI - sweep
            End If
            Dim degrees = sweep * 180 / Math.PI
            Dim radius = Math.Max(h * 5, t * 2)
            result.Add(New AddedDimension With {.Kind = DimensionKind.Angle, .Label = "Nurk osade vahel", .Value = degrees, .Text = ValueText(degrees) & "°",
                .CX = vx, .CY = vy, .R = radius, .A0 = a0, .A1 = a0 + sweep, .X1 = vx, .Y1 = vy, .X2 = vx, .Y2 = vy, .Chosen = Math.Abs(degrees - 90) > 0.3})
        Next
        ' Üldmõõdud, kui need ei kordu ühegi osa mõõduga.
        If legs.Count > 1 Then
            ' Osade mõõdureast välja, et arvud ei satuks üksteise peale.
            Dim lowest = Math.Min(bottom, result.Where(Function(r) r.Kind = DimensionKind.Linear).Min(Function(r) Math.Min(r.LY1, r.LY2))) - h * 3
            Dim rightmost = Math.Max(right, result.Where(Function(r) r.Kind = DimensionKind.Linear).Max(Function(r) Math.Max(r.LX1, r.LX2))) + h * 3
            AddOverall(result, Linear("Kogulaius", left, bottom, right, bottom, 1, 0, centreX, lowest, factor))
            AddOverall(result, Linear("Kogukõrgus", right, bottom, right, top, 0, 1, rightmost, centreY, factor))
        End If
    End Sub

    Private Shared Function Snapped(s As Seg, angle As Double) As Double
        Dim direction = Math.Atan2(s.Uy(), s.Ux())
        If Math.Cos(direction - angle) < 0 Then direction += Math.PI
        Return direction
    End Function

    Private Shared Sub AddOverall(result As List(Of AddedDimension), item As AddedDimension)
        Dim horizontal = Math.Abs(item.LX2 - item.LX1) > Math.Abs(item.LY2 - item.LY1)
        Dim repeated = result.Any(Function(r) r.Kind = DimensionKind.Linear AndAlso Math.Abs(r.Value - item.Value) <= Math.Max(0.05, item.Value * 0.0005) AndAlso
                                      If(horizontal, Math.Abs(r.LY2 - r.LY1) < Math.Abs(r.LX2 - r.LX1) * 0.01, Math.Abs(r.LX2 - r.LX1) < Math.Abs(r.LY2 - r.LY1) * 0.01))
        If Not repeated Then result.Add(item)
    End Sub

    Private Shared Sub ProposePlane(result As List(Of AddedDimension), lines As List(Of Seg), circles As List(Of LaserCurve), contour As List(Of LaserCurve), factor As Double, h As Double,
                                    left As Double, bottom As Double, right As Double, top As Double, tolerance As Double)
        Dim centreX = (left + right) / 2, centreY = (bottom + top) / 2
        ' Tunnuskohad: püst- ja rõhtservad ning avade keskpunktid; iga koht viitab punktile, kust abijoon algab.
        Dim xs As New List(Of (V As Double, P As Double)), ys As New List(Of (V As Double, P As Double))
        Dim put = Sub(list As List(Of (V As Double, P As Double)), value As Double, at As Double, higher As Boolean)
                      Dim index = list.FindIndex(Function(q) Math.Abs(q.V - value) <= tolerance)
                      If index < 0 Then
                          list.Add((value, at))
                      ElseIf (at > list(index).P) = higher Then
                          list(index) = (list(index).V, at)
                      End If
                  End Sub
        For Each line In lines
            If Math.Abs(line.Ux()) < 0.002 Then put(xs, (line.X1 + line.X2) / 2, Math.Max(line.Y1, line.Y2), True)
            If Math.Abs(line.Uy()) < 0.002 Then put(ys, (line.Y1 + line.Y2) / 2, Math.Max(line.X1, line.X2), True)
        Next
        For Each circle In circles
            put(xs, circle.CX, circle.CY, True)
            put(ys, circle.CY, circle.CX, True)
        Next
        ' Äärmised kohad: abijoon algab kontuuri tegelikust äärmisest punktist.
        Dim corners = contour.SelectMany(Function(c) Enumerable.Range(0, 9).Select(Function(k) c.PointAt(k / 8))).ToList()
        Dim lowX = corners.OrderBy(Function(p) p.X).First(), highX = corners.OrderByDescending(Function(p) p.X).First()
        Dim lowY = corners.OrderBy(Function(p) p.Y).First(), highY = corners.OrderByDescending(Function(p) p.Y).First()
        put(xs, left, lowX.Y, True) : put(xs, right, highX.Y, True)
        put(ys, bottom, lowY.X, True) : put(ys, top, highY.X, True)
        Dim limit = 16
        Dim columns = xs.OrderBy(Function(q) q.V).ToList(), rows = ys.OrderBy(Function(q) q.V).ToList()
        If columns.Count > 2 AndAlso columns.Count <= limit Then
            For i = 0 To columns.Count - 2
                result.Add(Linear("Vahe X", columns(i).V, columns(i).P, columns(i + 1).V, columns(i + 1).P, 1, 0, 0, top + h * 3, factor))
            Next
        End If
        If rows.Count > 2 AndAlso rows.Count <= limit Then
            For i = 0 To rows.Count - 2
                result.Add(Linear("Vahe Y", rows(i).P, rows(i).V, rows(i + 1).P, rows(i + 1).V, 0, 1, right + h * 3, 0, factor))
            Next
        End If
        Dim overallX = If(columns.Count > 2 AndAlso columns.Count <= limit, h * 5.6, h * 3), overallY = If(rows.Count > 2 AndAlso rows.Count <= limit, h * 5.6, h * 3)
        result.Add(Linear("Laius", left, lowX.Y, right, highX.Y, 1, 0, 0, top + overallX, factor))
        result.Add(Linear("Kõrgus", lowY.X, bottom, highY.X, top, 0, 1, right + overallY, 0, factor))
        ' Avad: üks mõõt suuruse kohta, arv ees.
        For Each group In circles.GroupBy(Function(c) Math.Round(c.Radius * 2 * factor, 1)).OrderByDescending(Function(g) g.Key)
            Dim first = group.OrderBy(Function(c) c.CX).ThenByDescending(Function(c) c.CY).First()
            Dim unique = group.GroupBy(Function(c) (Math.Round(c.CX / tolerance), Math.Round(c.CY / tolerance))).Count()
            Dim value = first.Radius * 2 * factor
            Dim angle = Math.PI * 0.75
            result.Add(New AddedDimension With {.Kind = DimensionKind.Diameter, .Label = "Ava", .Value = value,
                .Text = If(unique > 1, unique.ToString(CultureInfo.InvariantCulture) & "x", "") & "Ø" & RoundText(value), .CX = first.CX, .CY = first.CY, .R = first.Radius,
                .X1 = first.CX, .Y1 = first.CY, .LX1 = first.CX + first.Radius * Math.Cos(angle), .LY1 = first.CY + first.Radius * Math.Sin(angle),
                .LX2 = first.CX + (first.Radius + h * 2) * Math.Cos(angle), .LY2 = first.CY + (first.Radius + h * 2) * Math.Sin(angle)})
        Next
        For Each group In contour.Where(Function(c) c.Kind = LaserCurveKind.Arc AndAlso c.Length() > tolerance * 3).GroupBy(Function(c) Math.Round(c.Radius * factor, 1)).OrderByDescending(Function(g) g.Key).Take(8)
            Dim first = group.OrderByDescending(Function(c) c.Length()).First()
            Dim middle = first.PointAt(0.5)
            Dim value = first.Radius * factor
            ' Tekst kaare sisse (keskpunkti poole) või väikese raadiuse korral välja.
            Dim inward = first.Radius > h * 5
            Dim dx = (first.CX - middle.X) / first.Radius, dy = (first.CY - middle.Y) / first.Radius
            If Not inward Then dx = -dx : dy = -dy
            result.Add(New AddedDimension With {.Kind = DimensionKind.Radius, .Label = "Raadius", .Value = value, .Text = "R" & RoundText(value),
                .CX = first.CX, .CY = first.CY, .R = first.Radius, .X1 = middle.X, .Y1 = middle.Y, .LX1 = middle.X, .LY1 = middle.Y, .LX2 = middle.X + dx * h * 3, .LY2 = middle.Y + dy * h * 3})
        Next
        ' Kaldservad.
        For Each line In lines.Where(Function(l) Math.Abs(l.Ux()) >= 0.002 AndAlso Math.Abs(l.Uy()) >= 0.002 AndAlso l.Len() > h).OrderByDescending(Function(l) l.Len()).Take(8)
            Dim ux = line.Ux(), uy = line.Uy(), nx = -uy, ny = ux
            If ((line.X1 + line.X2) / 2 - centreX) * nx + ((line.Y1 + line.Y2) / 2 - centreY) * ny < 0 Then nx = -nx : ny = -ny
            result.Add(Linear("Kaldserv", line.X1, line.Y1, line.X2, line.Y2, ux, uy, line.X1 + nx * h * 2.5, line.Y1 + ny * h * 2.5, factor))
        Next
    End Sub

    Private Shared ReadOnly NumberText As New Regex("^\s*(?:\d+\s*[xX×]\s*)?\(?\s*(?:[ØøR⌀]\s*=?\s*)?(\d+(?:[.,]\d+)?)\s*(°|%%d)?\s*\)?\s*$", RegexOptions.CultureInvariant)

    Private Shared Function ReadNumber(text As String, ByRef isAngle As Boolean) As Double?
        Dim m = NumberText.Match(If(text, "").Replace("%%c", "Ø").Replace("%%C", "Ø"))
        If Not m.Success Then Return Nothing
        isAngle = m.Groups(2).Success
        Return Double.Parse(m.Groups(1).Value.Replace(","c, "."c), NumberStyles.Float, CultureInfo.InvariantCulture)
    End Function

    Private Shared Sub MarkExisting(items As List(Of AddedDimension), scene As DrawingScene, minX As Double, minY As Double, maxX As Double, maxY As Double, hidden As ICollection(Of String))
        Dim lengths As New List(Of Double), angles As New List(Of Double)
        For Each words In scene.VisibleTexts(hidden).Where(Function(t) t.X >= minX AndAlso t.X <= maxX AndAlso t.Y >= minY AndAlso t.Y <= maxY)
            Dim isAngle = False
            Dim number = ReadNumber(words.Value, isAngle)
            If Not number.HasValue Then Continue For
            If isAngle Then angles.Add(number.Value) Else lengths.Add(number.Value)
        Next
        For Each item In items
            If item.Kind = DimensionKind.Angle Then
                item.Existing = angles.Any(Function(a) Math.Abs(a - item.Value) <= 0.6 OrElse Math.Abs(180 - a - item.Value) <= 0.6)
            Else
                ' Täisarvuna kirjutatud mõõt on ümardatud (52 joonisel, 51,7 mõõdetult).
                item.Existing = lengths.Any(Function(v) Math.Abs(v - item.Value) <= Math.Max(If(v = Math.Round(v) AndAlso v >= 5, 0.5, 0.15), item.Value * 0.001))
            End If
            If item.Existing Then item.Chosen = False
        Next
    End Sub

    ''' <summary>Käsitsi mõõt kahe punkti vahel. direction: 0 = piki joont, 1 = rõhtne, 2 = püstine. Mõõdujoon läbib punkti (atX, atY).</summary>
    Public Shared Function Manual(x1 As Double, y1 As Double, x2 As Double, y2 As Double, atX As Double, atY As Double, direction As Integer, factor As Double) As AddedDimension
        Dim dx = x2 - x1, dy = y2 - y1, length = Hypot(dx, dy)
        If length <= 0 Then Return Nothing
        If direction = 1 Then
            dx = 1 : dy = 0
        ElseIf direction = 2 Then
            dx = 0 : dy = 1
        Else
            dx /= length : dy /= length
        End If
        Dim item = Linear("Käsitsi", x1, y1, x2, y2, dx, dy, atX, atY, factor)
        item.Manual = True
        Return If(item.Value > 0, item, Nothing)
    End Function

    ''' <summary>Mõõtkava muutus: arvud uuesti, joonise asukohad jäävad.</summary>
    Public Shared Sub Rescale(items As IEnumerable(Of AddedDimension), factor As Double)
        For Each item In items
            If item.Kind = DimensionKind.Angle Then Continue For
            Dim measured = If(item.Kind = DimensionKind.Linear, Hypot(item.LX2 - item.LX1, item.LY2 - item.LY1), If(item.Kind = DimensionKind.Diameter, item.R * 2, item.R))
            Dim prefix = If(item.Kind = DimensionKind.Linear, "", item.Text.Substring(0, item.Text.IndexOfAny({"Ø"c, "R"c}) + 1))
            item.Value = measured * factor
            item.Text = prefix & If(prefix = "", ValueText(item.Value), RoundText(item.Value))
        Next
    End Sub

    ''' <summary>
    ''' Mõõtkava joonisel olevate mõõtude järgi: arv mõõdujoone keskel ÷ mõõdujoone pikkus (noolte tippudeni). Sama teguri peavad
    ''' andma vähemalt kaks eri arvu; muidu Votes = 0 ja kasutaja peab mõõtkava ise kinnitama.
    ''' </summary>
    Public Shared Function GuessScale(scene As DrawingScene) As ScaleGuess
        Dim result As New ScaleGuess
        If scene Is Nothing Then Return result
        Dim lines = scene.Entities.SelectMany(Function(e) e.Curves).Where(Function(c) c.Kind = LaserCurveKind.Line AndAlso c.Length() > 0).
            Select(Function(c) New Seg With {.X1 = c.X1, .Y1 = c.Y1, .X2 = c.X2, .Y2 = c.Y2}).ToList()
        If lines.Count = 0 OrElse lines.Count > 60000 Then Return result
        Dim votes As New List(Of (Factor As Double, Value As Double))
        For Each label In scene.Texts
            Dim isAngle = False
            Dim number = ReadNumber(label.Value, isAngle)
            If Not number.HasValue OrElse isAngle OrElse number.Value < 5 OrElse label.Height <= 0 Then Continue For
            ' MText-i ja PDF-i teksti koht võib olla vasakul all või keskel: kaugus kuni 3 kõrgust.
            Dim h = label.Height, tx = label.X, ty = label.Y
            For Each line In lines
                Dim length = line.Len()
                If length < h * 1.5 Then Continue For
                If line.Distance(tx, ty) > h * 1.6 Then Continue For
                Dim s = line.Along(tx, ty)
                If s < length * 0.15 OrElse s > length * 0.85 Then Continue For
                Dim ux = line.Ux(), uy = line.Uy()
                ' Noolte tipud: teise joone ots samal sirgel vahetult joone otsa taga.
                Dim after = 0.0, before = 0.0, arrows = 0
                For Each other In lines
                    If other Is line OrElse other.Len() > h * 3 Then Continue For
                    For Each p In {(X:=other.X1, Y:=other.Y1), (X:=other.X2, Y:=other.Y2)}
                        If line.Distance(p.X, p.Y) > h * 0.06 Then Continue For
                        Dim q = line.Along(p.X, p.Y)
                        If q > length AndAlso q <= length + h * 2.5 Then after = Math.Max(after, q - length)
                        If q < 0 AndAlso q >= -h * 2.5 Then before = Math.Max(before, -q)
                        If Math.Abs(q) <= h * 2.5 OrElse Math.Abs(q - length) <= h * 2.5 Then arrows += 1
                    Next
                Next
                If arrows < 2 Then Continue For
                votes.Add((number.Value / (length + after + before), number.Value))
            Next
        Next
        Dim best As List(Of (Factor As Double, Value As Double)) = Nothing
        For Each seed In votes
            Dim centre = seed.Factor
            Dim group = votes.Where(Function(v) Math.Abs(v.Factor / centre - 1) <= 0.006).GroupBy(Function(v) v.Value).Select(Function(g) g.First()).ToList()
            If best Is Nothing OrElse group.Count > best.Count Then best = group
        Next
        If best Is Nothing OrElse best.Count < 2 Then Return result
        ' Pikem mõõt on täpsem: kaalutud keskmine arvu järgi.
        result.Factor = best.Sum(Function(v) v.Factor * v.Value * v.Value) / best.Sum(Function(v) v.Value * v.Value)
        If Math.Abs(result.Factor - Math.Round(result.Factor)) < 0.002 * result.Factor AndAlso result.Factor >= 0.99 Then result.Factor = Math.Round(result.Factor)
        result.Votes = best.Count
        result.Note = "Mõõtkava kinnitavad joonise mõõdud: " & String.Join(", ", best.OrderByDescending(Function(v) v.Value).Take(6).Select(Function(v) ValueText(v.Value))) & "."
        Return result
    End Function

    ' Joontena arvukiri (CAD-i kirja moodi), kõrgus 1, laius kuni 0,65. Iga märk: polüjooned "x,y x,y …" eraldajaga "|" (kümnendikes).
    Private Shared ReadOnly Glyphs As New Dictionary(Of Char, String) From {
        {"0"c, "2,0 0,2 0,8 2,10 4,10 6,8 6,2 4,0 2,0"}, {"1"c, "1,8 3,10 3,0"}, {"2"c, "0,8 2,10 4,10 6,8 6,6 0,0 6,0"},
        {"3"c, "0,9 2,10 4,10 6,8 6,7 4,5 2,5|4,5 6,3 6,2 4,0 2,0 0,1"}, {"4"c, "4,0 4,10 0,3 6,3"}, {"5"c, "6,10 1,10 0,5 2,6 4,6 6,4 6,2 4,0 2,0 0,1"},
        {"6"c, "5,10 2,9 0,5 0,2 2,0 4,0 6,2 6,4 4,6 2,6 0,4"}, {"7"c, "0,10 6,10 2,0"},
        {"8"c, "2,5 0,7 0,8 2,10 4,10 6,8 6,7 4,5 2,5 0,3 0,2 2,0 4,0 6,2 6,3 4,5"}, {"9"c, "1,0 4,1 6,5 6,8 4,10 2,10 0,8 0,6 2,4 4,4 6,6"},
        {","c, "2,1 2,0 1,-2"}, {"."c, "2,0 2,1"}, {"("c, "3,12 1,9 1,1 3,-2"}, {")"c, "1,12 3,9 3,1 1,-2"},
        {"Ø"c, "2,1 0,3 0,7 2,9 4,9 6,7 6,3 4,1 2,1|0,0 6,10"}, {"R"c, "0,0 0,10 4,10 6,8 6,7 4,5 0,5|3,5 6,0"}, {"°"c, "1,8 0,9 1,10 2,10 3,9 2,8 1,8"},
        {"x"c, "0,0 5,6|0,6 5,0"}, {"-"c, "1,5 5,5"}, {"+"c, "1,5 5,5|3,3 3,7"}, {"±"c, "1,6 5,6|3,4 3,8|1,2 5,2"}}

    Private Shared Function Advance(mark As Char) As Double
        If mark = ","c OrElse mark = "."c OrElse mark = "("c OrElse mark = ")"c OrElse mark = "°"c Then Return 0.5
        Return If(mark = " "c, 0.5, 0.9)
    End Function

    Public Shared Function TextWidth(text As String, height As Double) As Double
        Return Math.Max(0, text.Sum(Function(c) Advance(c)) - 0.25) * height
    End Function

    ''' <summary>Tekst joontena: (cx, cy) = alusjoone keskkoht, angle rad.</summary>
    Private Shared Sub AddText(target As DimensionStrokes, text As String, cx As Double, cy As Double, angle As Double, height As Double)
        Dim ux = Math.Cos(angle), uy = Math.Sin(angle)
        Dim pen = -TextWidth(text, height) / 2
        For Each mark In text
            Dim shape As String = Nothing
            If Glyphs.TryGetValue(mark, shape) Then
                For Each stroke In shape.Split("|"c)
                    Dim points = stroke.Split(" "c).Select(Function(p) p.Split(","c)).Select(Function(p) (X:=pen + Double.Parse(p(0), CultureInfo.InvariantCulture) / 10 * height, Y:=Double.Parse(p(1), CultureInfo.InvariantCulture) / 10 * height)).ToList()
                    For i = 0 To points.Count - 2
                        target.Lines.Add((cx + points(i).X * ux - points(i).Y * uy, cy + points(i).X * uy + points(i).Y * ux,
                                          cx + points(i + 1).X * ux - points(i + 1).Y * uy, cy + points(i + 1).X * uy + points(i + 1).Y * ux))
                    Next
                Next
            End If
            pen += Advance(mark) * height
        Next
    End Sub

    Private Shared Sub AddArrow(target As DimensionStrokes, x As Double, y As Double, ux As Double, uy As Double, h As Double)
        Dim bx = x - ux * h * 1.1, by = y - uy * h * 1.1
        target.Arrows.Add((x, y, bx - uy * h * 0.2, by + ux * h * 0.2, bx + uy * h * 0.2, by - ux * h * 0.2))
    End Sub

    ' Loetav suund: vasakult paremale või alt üles.
    Private Shared Function Readable(angle As Double) As Double
        Dim a = Math.Atan2(Math.Sin(angle), Math.Cos(angle))
        If a > Math.PI / 2 + 0.001 Then Return a - Math.PI
        If a <= -Math.PI / 2 + 0.001 Then Return a + Math.PI
        Return a
    End Function

    ''' <summary>Mõõdu jooned, nooled ja arv; h = arvu kõrgus joonise ühikutes.</summary>
    Public Shared Function Draw(item As AddedDimension, h As Double) As DimensionStrokes
        Dim result As New DimensionStrokes
        Select Case item.Kind
            Case DimensionKind.Linear
                For Each pair In {(PX:=item.X1, PY:=item.Y1, QX:=item.LX1, QY:=item.LY1), (PX:=item.X2, PY:=item.Y2, QX:=item.LX2, QY:=item.LY2)}
                    Dim ex = pair.QX - pair.PX, ey = pair.QY - pair.PY, el = Hypot(ex, ey)
                    If el < h * 0.6 Then Continue For
                    ex /= el : ey /= el
                    result.Lines.Add((pair.PX + ex * h * 0.3, pair.PY + ey * h * 0.3, pair.QX + ex * h * 0.5, pair.QY + ey * h * 0.5))
                Next
                Dim dx = item.LX2 - item.LX1, dy = item.LY2 - item.LY1, length = Hypot(dx, dy)
                If length <= 0 Then Return result
                Dim ux = dx / length, uy = dy / length
                Dim angle = Readable(Math.Atan2(uy, ux))
                Dim upX = -Math.Sin(angle), upY = Math.Cos(angle)
                Dim mx = (item.LX1 + item.LX2) / 2, my = (item.LY1 + item.LY2) / 2
                Dim width = TextWidth(item.Text, h)
                If length >= h * 3 Then
                    result.Lines.Add((item.LX1, item.LY1, item.LX2, item.LY2))
                    AddArrow(result, item.LX2, item.LY2, ux, uy, h)
                    AddArrow(result, item.LX1, item.LY1, -ux, -uy, h)
                Else
                    ' Kitsas vahe: nooled väljastpoolt.
                    result.Lines.Add((item.LX1 - ux * h * 2.2, item.LY1 - uy * h * 2.2, item.LX2 + ux * h * 2.2, item.LY2 + uy * h * 2.2))
                    AddArrow(result, item.LX1, item.LY1, ux, uy, h)
                    AddArrow(result, item.LX2, item.LY2, -ux, -uy, h)
                End If
                If length >= width + h * 0.6 Then
                    AddText(result, item.Text, mx + upX * h * 0.35, my + upY * h * 0.35, angle, h)
                Else
                    ' Arv ei mahu vahele: mõõdujoone pikendusele.
                    Dim shift = length / 2 + h * 2.6 + width / 2
                    Dim tx = Math.Cos(angle), ty = Math.Sin(angle)
                    result.Lines.Add((mx, my, mx + tx * (shift + width / 2), my + ty * (shift + width / 2)))
                    AddText(result, item.Text, mx + tx * shift + upX * h * 0.35, my + ty * shift + upY * h * 0.35, angle, h)
                End If
            Case DimensionKind.Diameter, DimensionKind.Radius
                Dim dx = item.LX2 - item.LX1, dy = item.LY2 - item.LY1, length = Math.Max(Hypot(dx, dy), 0.000001)
                result.Lines.Add((item.LX1, item.LY1, item.LX2, item.LY2))
                AddArrow(result, item.LX1, item.LY1, -dx / length, -dy / length, h)
                Dim width = TextWidth(item.Text, h), direction = If(dx < 0, -1.0, 1.0)
                result.Lines.Add((item.LX2, item.LY2, item.LX2 + direction * (width + h * 0.4), item.LY2))
                AddText(result, item.Text, item.LX2 + direction * (width / 2 + h * 0.2), item.LY2 + h * 0.35, 0, h)
            Case Else
                Dim sweep = item.A1 - item.A0
                Dim pieces = Math.Max(8, CInt(Math.Ceiling(Math.Abs(sweep) * 16)))
                For i = 0 To pieces - 1
                    Dim a = item.A0 + sweep * i / pieces, b = item.A0 + sweep * (i + 1) / pieces
                    result.Lines.Add((item.CX + item.R * Math.Cos(a), item.CY + item.R * Math.Sin(a), item.CX + item.R * Math.Cos(b), item.CY + item.R * Math.Sin(b)))
                Next
                AddArrow(result, item.CX + item.R * Math.Cos(item.A1), item.CY + item.R * Math.Sin(item.A1), -Math.Sin(item.A1), Math.Cos(item.A1), h)
                AddArrow(result, item.CX + item.R * Math.Cos(item.A0), item.CY + item.R * Math.Sin(item.A0), Math.Sin(item.A0), -Math.Cos(item.A0), h)
                Dim middle = item.A0 + sweep / 2
                Dim reach = item.R + h * 0.6 + Math.Abs(Math.Cos(middle)) * TextWidth(item.Text, h) / 2 + Math.Abs(Math.Sin(middle)) * h * 0.5
                AddText(result, item.Text, item.CX + reach * Math.Cos(middle), item.CY + reach * Math.Sin(middle) - h * 0.5, 0, h)
        End Select
        Return result
    End Function

    ''' <summary>Mõõt klõpsatud koha lähedal (kustutamiseks) või Nothing.</summary>
    Public Shared Function HitTest(items As IEnumerable(Of AddedDimension), x As Double, y As Double, h As Double, radius As Double) As AddedDimension
        Dim best As AddedDimension = Nothing, bestDistance = radius
        For Each item In items.Where(Function(i) i.Chosen)
            For Each line In Draw(item, h).Lines
                Dim curve As New LaserCurve With {.Kind = LaserCurveKind.Line, .X1 = line.X1, .Y1 = line.Y1, .X2 = line.X2, .Y2 = line.Y2}
                Dim d = LaserLoop.CurveDistance(curve, x, y)
                If d <= bestDistance Then
                    bestDistance = d
                    best = item
                End If
            Next
        Next
        Return best
    End Function
End Class
