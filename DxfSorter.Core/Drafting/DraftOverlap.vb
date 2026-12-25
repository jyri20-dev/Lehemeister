Imports System.Collections.Generic
Imports System.Linq

Namespace Drafting
    ''' <summary>
    ''' 1.39.0: topelt jooned. Laser lõikaks sama koha kaks korda. Leitakse elemendid, mis on tervikuna teise elemendi all: täpselt sama
    ''' joon või ring teist korda või lühem tükk pikema peal. Ise midagi ei kustutata.
    ''' </summary>
    ' Klass, mitte Module: Module'i avalikud nimed (Cut, Reach …) oleksid nähtavad kogu tuumas ja varjaksid kohalikke nimesid.
    Public NotInheritable Class DraftOverlap
        Private Sub New()
        End Sub


        ''' <summary>Kas small on tervikuna elemendi big peal (sama joon, lühem tükk või sama kaar).</summary>
        Public Shared Function Lies(small As DraftCurve, big As DraftCurve, Optional tolerance As Double = 0.01) As Boolean
            If small.IsArc <> big.IsArc OrElse small.Length > big.Length + tolerance Then Return False
            If small.IsArc Then
                If Math.Abs(small.Radius - big.Radius) > tolerance OrElse small.Center.DistanceTo(big.Center) > tolerance Then Return False
                If big.IsCircle Then Return True
                If small.IsCircle Then Return False
                Return {0.0, 0.25, 0.5, 0.75, 1.0}.All(Function(t) big.Covers(small.At(t), tolerance))
            End If
            Return big.Covers(small.A, tolerance) AndAlso big.Covers(small.B, tolerance)
        End Function

        ''' <summary>Üleliigsete elementide järjekorranumbrid; kahest täpselt samasugusest jääb esimene alles.</summary>
        Public Shared Function Covered(curves As IList(Of DraftCurve), Optional tolerance As Double = 0.01) As List(Of Integer)
            Dim result As New List(Of Integer)
            Dim gone As New HashSet(Of Integer)
            ' Pikemad enne: lühike tükk leitakse ka siis, kui see on joonisel eespool.
            Dim order = Enumerable.Range(0, curves.Count).Where(Function(index) curves(index) IsNot Nothing AndAlso Not curves(index).Endless).
                OrderByDescending(Function(index) Math.Round(curves(index).Length, 6)).ThenBy(Function(index) index).ToList()
            Dim boxes = order.Select(Function(index)
                                         Dim points = curves(index).Outline(Math.PI / 8)
                                         Return (Left:=points.Min(Function(p) p.X), Right:=points.Max(Function(p) p.X), Bottom:=points.Min(Function(p) p.Y), Top:=points.Max(Function(p) p.Y))
                                     End Function).ToArray()
            For i = 1 To order.Count - 1
                Dim small = curves(order(i))
                Dim room = tolerance + If(small.IsArc, small.Radius * 0.02, 0)
                Dim left_ = boxes(i).Left, right_ = boxes(i).Right, bottom_ = boxes(i).Bottom, top_ = boxes(i).Top
                For j = 0 To i - 1
                    If left_ < boxes(j).Left - room OrElse right_ > boxes(j).Right + room OrElse
                        bottom_ < boxes(j).Bottom - room OrElse top_ > boxes(j).Top + room OrElse gone.Contains(j) Then Continue For
                    If Not Lies(small, curves(order(j)), tolerance) Then Continue For
                    gone.Add(i)
                    result.Add(order(i))
                    Exit For
                Next
            Next
            result.Sort()
            Return result
        End Function

        ''' <summary>Topelt jooned koos hinnanguga, mida tohib kustutada.</summary>
        Public NotInheritable Class Finding
            ''' <summary>Üleliigsed: ilma nendeta jäävad kõik kontuurid kinni.</summary>
            Public ReadOnly Property Extra As New List(Of Integer)
            ''' <summary>Topelt, aga kustutamine avaks kontuuri: need tuleb käsitsi parandada.</summary>
            Public ReadOnly Property Doubtful As New List(Of Integer)
            ''' <summary>Paarid, mis kattuvad ainult osaliselt.</summary>
            Public ReadOnly Property Partly As New List(Of (First As Integer, Second As Integer))
        End Class

        Private Shared Function Same(small As DraftCurve, big As DraftCurve, tolerance As Double) As Boolean
            Return Math.Abs(small.Length - big.Length) <= tolerance
        End Function

        ' Kas elemendi eemaldamine jätaks mõnda otsa, kus enne kõik otsad paaris olid, üksiku otsa.
        Private Shared Function Opens(index As Integer, curves As IList(Of DraftCurve), gone As HashSet(Of Integer), tolerance As Double) As Boolean
            Dim item = curves(index)
            If item.IsCircle Then Return False
            For Each spot In {item.A, item.B}
                Dim place = spot, others = 0
                For k = 0 To curves.Count - 1
                    If k = index OrElse gone.Contains(k) OrElse curves(k) Is Nothing OrElse curves(k).Endless OrElse curves(k).IsCircle Then Continue For
                    If curves(k).A.DistanceTo(place) <= tolerance Then others += 1
                    If curves(k).B.DistanceTo(place) <= tolerance Then others += 1
                Next
                If others Mod 2 = 1 Then Return True
            Next
            Return False
        End Function

        ' Kas elemendi iga koht on ka mõne alles jääva elemendi peal: ainult siis ei kao kustutamisega ühtegi lõiget.
        Private Shared Function Spared(index As Integer, curves As IList(Of DraftCurve), gone As HashSet(Of Integer), tolerance As Double) As Boolean
            Dim item = curves(index)
            Dim rest = Enumerable.Range(0, curves.Count).Where(Function(k) k <> index AndAlso curves(k) IsNot Nothing AndAlso curves(k).IsArc = item.IsArc AndAlso Not curves(k).Endless AndAlso Not gone.Contains(k) AndAlso
                Share(item, curves(k), tolerance)).Select(Function(k) curves(k)).ToList()
            Dim stops = rest.SelectMany(Function(one) {one.A, one.B}).Where(Function(spot) item.Covers(spot, tolerance)).Select(Function(spot) item.Locate(spot)).Concat({0.0, 1.0}).OrderBy(Function(t) t).ToList()
            For k = 1 To stops.Count - 1
                If (stops(k) - stops(k - 1)) * item.Length <= tolerance Then Continue For
                Dim middle = item.At((stops(k) + stops(k - 1)) / 2)
                If Not rest.Any(Function(one) one.Covers(middle, tolerance)) Then Return False
            Next
            Return True
        End Function

        Private Shared Function Share(first As DraftCurve, second As DraftCurve, tolerance As Double) As Boolean
            If first.IsArc <> second.IsArc Then Return False
            If first.IsArc Then
                If Math.Abs(first.Radius - second.Radius) > tolerance OrElse first.Center.DistanceTo(second.Center) > tolerance Then Return False
                Dim small = If(first.Length <= second.Length, first, second), big = If(first.Length <= second.Length, second, first)
                Dim run = 0
                For k = 0 To 64
                    run = If(big.Covers(small.At(k / 64.0), tolerance), run + 1, 0)
                    If run >= 2 AndAlso small.Length / 64 * (run - 1) > 5 * tolerance Then Return True
                Next
                Return False
            End If
            Dim longer = If(first.Length >= second.Length, first, second), other = If(first.Length >= second.Length, second, first)
            Dim u = longer.Heading(0)
            If Math.Abs((other.A - longer.A).Cross(u)) > tolerance OrElse Math.Abs((other.B - longer.A).Cross(u)) > tolerance Then Return False
            Dim a = (other.A - longer.A).Dot(u), b = (other.B - longer.A).Dot(u)
            Return Math.Min(Math.Max(a, b), longer.Length) - Math.Max(Math.Min(a, b), 0) > 5 * tolerance
        End Function

        ''' <summary>
        ''' Kõik topelt kohad. Kui lühema tüki kustutamine avaks kinnise kontuuri, pakutakse kustutada hoopis pikem joon, aga ainult siis,
        ''' kui see on üleni teiste joontega kaetud; muidu läheb element kahtlaste hulka ja jääb alles.
        ''' </summary>
        Public Shared Function Find(curves As IList(Of DraftCurve), Optional tolerance As Double = 0.01) As Finding
            Dim result As New Finding
            Dim gone As New HashSet(Of Integer)
            For Each index In Covered(curves, tolerance)
                Dim small = index
                Dim holders = Enumerable.Range(0, curves.Count).Where(Function(k) k <> small AndAlso Not gone.Contains(k) AndAlso curves(k) IsNot Nothing AndAlso Not curves(k).Endless AndAlso
                    Lies(curves(small), curves(k), tolerance)).ToList()
                ' Kate võis vahepeal ise kustutatavaks saada: siis ei ole see enam topelt.
                If holders.Count = 0 Then Continue For
                If holders.Any(Function(k) Same(curves(small), curves(k), tolerance)) OrElse Not Opens(small, curves, gone, tolerance) Then
                    gone.Add(small)
                    result.Extra.Add(small)
                    Continue For
                End If
                Dim swap = holders.FindIndex(Function(k) Not Opens(k, curves, gone, tolerance) AndAlso Spared(k, curves, gone, tolerance))
                If swap >= 0 Then
                    gone.Add(holders(swap))
                    result.Extra.Add(holders(swap))
                Else
                    result.Doubtful.Add(small)
                End If
            Next
            Dim rest = Enumerable.Range(0, curves.Count).Where(Function(k) curves(k) IsNot Nothing AndAlso Not curves(k).Endless AndAlso Not gone.Contains(k)).ToList()
            Dim spans = rest.Select(Function(k)
                                        Dim points = curves(k).Outline(Math.PI / 8)
                                        Return (Index:=k, Left:=points.Min(Function(p) p.X) - tolerance, Right:=points.Max(Function(p) p.X) + tolerance,
                                                Bottom:=points.Min(Function(p) p.Y) - tolerance, Top:=points.Max(Function(p) p.Y) + tolerance)
                                    End Function).OrderBy(Function(one) one.Left).ToList()
            For i = 0 To spans.Count - 1
                For j = i + 1 To spans.Count - 1
                    If spans(j).Left > spans(i).Right Then Exit For
                    If spans(j).Bottom > spans(i).Top OrElse spans(j).Top < spans(i).Bottom Then Continue For
                    Dim a = spans(i).Index, b = spans(j).Index
                    If result.Doubtful.Contains(a) OrElse result.Doubtful.Contains(b) Then Continue For
                    If Share(curves(a), curves(b), tolerance) Then result.Partly.Add((Math.Min(a, b), Math.Max(a, b)))
                Next
            Next
            result.Extra.Sort()
            Return result
        End Function
    End Class
End Namespace
