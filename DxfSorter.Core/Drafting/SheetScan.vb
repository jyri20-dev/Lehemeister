Imports System.Collections.Generic
Imports System.Linq
Imports DxfSorter.Laser

' 1.40.0 (Jüri 25.12.2026: "võiksin saada sisse importida pdf dxf joonist ja seda seal muuta ... ning automaatselt puhastaks ära ka"):
' joonise leht joontena, enne kui sellest saab muudetav joonis. Lugeja (DxfSorter.Import.PdfSheetReader) annab jooned paberi
' millimeetrites; SheetSort ütleb, mis on kontuur, paindejoon, mõõt, raam jne; siin tehakse lühikestest lõikudest tagasi sirged,
' kaared ja ringid ning lõpuks õige suurusega joonis.
Namespace Drafting

    ''' <summary>Mis joon joonisel on. Kontuur ja paindejoon jäävad alles, muu võetakse puhastamisel välja (ja on ühe liigi kaupa tagasi toodav).</summary>
    Public Enum SheetRole
        Contour = 0
        Bend = 1
        Measure = 2
        Note = 3
        Sheet = 4
        Axis = 5
        Hidden = 6
        Fill = 7
    End Enum

    ''' <summary>Üks sirge, kaar või ring lehel (või täidetud kujundi serv).</summary>
    Public NotInheritable Class SheetItem
        Public Property Curve As LaserCurve
        ''' <summary>Joone värv RRGGBB.</summary>
        Public Property Colour As Integer
        ''' <summary>Joone jämedus paberil, mm.</summary>
        Public Property Weight As Double
        Public Property Dashed As Boolean
        ''' <summary>Kriips-punktmuster (teljejoon).</summary>
        Public Property DashDot As Boolean
        Public Property Filled As Boolean
        ''' <summary>Joonised, mis trükiti ühe käsuga (nt täidetud nool), kuuluvad kokku.</summary>
        Public Property Group As Integer
        Public Property Layer As String = ""
        Public Property Role As SheetRole = SheetRole.Contour
        ''' <summary>CAD-i joonisel: puhastaja on selle juba välja võtnud. Raami ja nurgatempli leidmisel loeb see ikka kaasa.</summary>
        Public Property Settled As Boolean
        ''' <summary>CAD-i ploki osa (telgristi märk, kirjatempel): üksikut ploki joont ei tooda vaatesse tagasi.</summary>
        Public Property InBlock As Boolean
        ''' <summary>Raami, nurgatempli või tabeli osa ka kuju järgi.</summary>
        Public Property OnSheet As Boolean
        ''' <summary>Vaate number, millesse element kuulub; -1 = ükski.</summary>
        Public Property View As Integer = -1
        ''' <summary>Paindejoonel: suund, nurk ja raadius jooniselt (NaN = jooniselt ei loetud).</summary>
        Public Property Up As Boolean
        Public Property Angle As Double = Double.NaN
        Public Property Radius As Double = Double.NaN

        Public ReadOnly Property Style As Long
            Get
                Return CLng(Colour) * 1000 + CLng(Math.Round(Math.Min(9.9, Weight) * 100))
            End Get
        End Property
    End Class

    Public NotInheritable Class SheetWord
        Public Property Value As String = ""
        ''' <summary>Teksti keskkoht, mm.</summary>
        Public Property X As Double
        Public Property Y As Double
        Public Property Height As Double
        Public Property Width As Double
        ''' <summary>Teksti suund, kraadides.</summary>
        Public Property Angle As Double
        Public Property View As Integer = -1
    End Class

    ''' <summary>Üks vaade lehel (eestvaade, külgvaade, lahtilaotus …).</summary>
    Public NotInheritable Class SheetView
        Public Property MinX As Double
        Public Property MinY As Double
        Public Property MaxX As Double
        Public Property MaxY As Double
        ''' <summary>Mitu millimeetrit on üks paberi millimeeter: 1:20 joonisel 20.</summary>
        Public Property Factor As Double = 1
        ''' <summary>Tegur on selle vaate enda mõõtude järgi (vähemalt kaks mõõtu klapivad).</summary>
        Public Property Confirmed As Boolean
        Public Property Bends As Integer
        Public Property Count As Integer

        Public ReadOnly Property Width As Double
            Get
                Return MaxX - MinX
            End Get
        End Property
        Public ReadOnly Property Height As Double
            Get
                Return MaxY - MinY
            End Get
        End Property
        Public Function Holds(x As Double, y As Double, slack As Double) As Boolean
            Return x >= MinX - slack AndAlso x <= MaxX + slack AndAlso y >= MinY - slack AndAlso y <= MaxY + slack
        End Function
    End Class

    Public Enum SheetScaleSource
        ''' <summary>Joonisel ei ole mõõtkava ega kahte klappivat mõõtu.</summary>
        Unknown = 0
        ''' <summary>Ainult nurgatempli kiri (nt 1:20).</summary>
        TitleBlock = 1
        ''' <summary>Joonise mõõdud kinnitavad.</summary>
        Dimensions = 2
    End Enum

    Public NotInheritable Class SheetScan
        ''' <summary>Lehe suurus, mm.</summary>
        Public Property Width As Double
        Public Property Height As Double
        Public Property Page As Integer = 1
        Public Property PageCount As Integer = 1
        ''' <summary>Koordinaatide samm paberil, mm: nii täpselt on punktid failis kirjas (0 = täpne).</summary>
        Public Property Grain As Double
        Public Property Factor As Double = 1
        Public Property FactorSource As SheetScaleSource = SheetScaleSource.Unknown
        ''' <summary>Mõõdud, mis mõõtkava kinnitasid.</summary>
        Public Property FactorNote As String = ""
        Public Property Thickness As Double = Double.NaN
        ''' <summary>Lehel ei ole jooni, ainult pilt (skannitud joonis).</summary>
        Public Property PictureOnly As Boolean
        Public ReadOnly Property Items As New List(Of SheetItem)
        Public ReadOnly Property Words As New List(Of SheetWord)
        Public ReadOnly Property Views As New List(Of SheetView)

        ''' <summary>Koordinaadi suurim viga joonise millimeetrites (pool sammu mõlemas otsas).</summary>
        Public ReadOnly Property Accuracy As Double
            Get
                Return Grain * Factor
            End Get
        End Property

        Public Function Count(role As SheetRole) As Integer
            If role = SheetRole.Note Then Return Words.Count
            Return Items.Where(Function(one) one.Role = role).Count()
        End Function
    End Class

    ''' <summary>Lühikestest lõikudest tagasi sirged, kaared ja ringid. PDF-i trükkimisel lõhutakse kaar paarikümneks sirgeks ja punktid
    ''' ümardatakse (SolidWorks 0,1 punkti = 0,035 mm paberil), seega sobitatakse ümardamise täpsusega, mitte täpselt.</summary>
    Public Module SheetTrace

        Private Function Gap(a As (X As Double, Y As Double), b As (X As Double, Y As Double)) As Double
            Return Math.Sqrt((a.X - b.X) ^ 2 + (a.Y - b.Y) ^ 2)
        End Function

        ''' <summary>Koordinaatide samm: suurim samm, mille täiskordsed on (peaaegu) kõik naaberpunktide vahed. 0, kui sammu ei ole.</summary>
        Public Function GrainOf(polylines As IEnumerable(Of List(Of (X As Double, Y As Double))), candidates As IEnumerable(Of Double)) As Double
            Dim steps As New List(Of Double)
            For Each trail In polylines
                For index = 1 To trail.Count - 1
                    Dim dx = Math.Abs(trail(index).X - trail(index - 1).X), dy = Math.Abs(trail(index).Y - trail(index - 1).Y)
                    If dx > 0.000001 Then steps.Add(dx)
                    If dy > 0.000001 Then steps.Add(dy)
                Next
                If steps.Count > 20000 Then Exit For
            Next
            If steps.Count < 12 Then Return 0
            For Each size In candidates.OrderByDescending(Function(value) value)
                Dim fits = steps.Where(Function(value) Math.Abs(value / size - Math.Round(value / size)) * size <= Math.Max(0.0005, size * 0.03)).Count()
                If fits >= steps.Count * 0.97 Then Return size
            Next
            Return 0
        End Function

        ''' <summary>Murdjoon sirgeteks, kaarteks ja ringiks. tolerance = kui kaugele võib punkt joonest jääda.</summary>
        Public Function Curves(source As IReadOnlyList(Of (X As Double, Y As Double)), tolerance As Double) As List(Of LaserCurve)
            Dim result As New List(Of LaserCurve)
            Dim points As New List(Of (X As Double, Y As Double))
            For Each place In source
                If points.Count = 0 OrElse Gap(points(points.Count - 1), place) > 0.000001 Then points.Add(place)
            Next
            If points.Count < 2 Then Return result
            Dim closed = points.Count > 3 AndAlso Gap(points(0), points(points.Count - 1)) <= Math.Max(tolerance, 0.000001)
            If closed AndAlso points.Count >= 9 Then
                Dim ring = CircleOf(points, 0, points.Count - 1, tolerance)
                If ring IsNot Nothing Then
                    result.Add(ring)
                    Return result
                End If
            End If
            ' Kinnise kujundi algus viiakse pikima lõigu otsa: muidu jääks alguspunkt keset kaart.
            If closed Then
                Dim longest = 0
                For index = 1 To points.Count - 2
                    If Gap(points(index), points(index + 1)) > Gap(points(longest), points(longest + 1)) Then longest = index
                Next
                If longest > 0 Then
                    points.RemoveAt(points.Count - 1)
                    points = points.Skip(longest).Concat(points.Take(longest)).ToList()
                    points.Add(points(0))
                End If
            End If
            Dim start = 0
            While start < points.Count - 1
                Dim straight = start + 1
                For last = start + 2 To points.Count - 1
                    If Not StraightRun(points, start, last, tolerance) Then Exit For
                    straight = last
                Next
                Dim bent = start
                Dim best As LaserCurve = Nothing
                Dim misses = 0
                For last = start + 3 To points.Count - 1
                    ' Kaare lõigud on lühikesed: pikk sirge lõik keset kaart on alati sirge.
                    If Gap(points(last - 1), points(last)) > 4 * MedianStep(points, start, last) + 4 * tolerance Then Exit For
                    Dim curve = ArcRun(points, start, last, tolerance)
                    If curve Is Nothing Then
                        misses += 1
                        If misses > 4 Then Exit For
                    Else
                        misses = 0
                        bent = last
                        best = curve
                    End If
                Next
                If best IsNot Nothing AndAlso bent > straight + 1 Then
                    result.Add(best)
                    start = bent
                Else
                    result.Add(New LaserCurve With {.Kind = LaserCurveKind.Line, .X1 = points(start).X, .Y1 = points(start).Y, .X2 = points(straight).X, .Y2 = points(straight).Y})
                    start = straight
                End If
            End While
            Return JoinSameCircle(result, tolerance)
        End Function

        Private Function MedianStep(points As List(Of (X As Double, Y As Double)), first As Integer, last As Integer) As Double
            Dim steps As New List(Of Double)
            For index = first To last - 1
                steps.Add(Gap(points(index), points(index + 1)))
            Next
            steps.Sort()
            Return steps(steps.Count \ 2)
        End Function

        Private Function StraightRun(points As List(Of (X As Double, Y As Double)), first As Integer, last As Integer, tolerance As Double) As Boolean
            Dim a = points(first), b = points(last)
            Dim dx = b.X - a.X, dy = b.Y - a.Y
            Dim length = Math.Sqrt(dx * dx + dy * dy)
            If length <= tolerance Then Return False
            Dim before = 0.0
            For index = first + 1 To last - 1
                Dim px = points(index).X - a.X, py = points(index).Y - a.Y
                If Math.Abs(px * dy - py * dx) / length > tolerance Then Return False
                ' Edasi-tagasi käiv joon ei ole üks sirge.
                Dim along = (px * dx + py * dy) / length
                If along < before - tolerance OrElse along > length + tolerance Then Return False
                before = along
            Next
            Return True
        End Function

        ''' <summary>Vähimruutude ring läbi punktide (Kåsa). Nothing, kui punktid on ühel sirgel.</summary>
        Private Function FitCircle(points As List(Of (X As Double, Y As Double)), first As Integer, last As Integer) As (CX As Double, CY As Double, R As Double)?
            Dim n = last - first + 1
            Dim mx = 0.0, my = 0.0
            For index = first To last
                mx += points(index).X : my += points(index).Y
            Next
            mx /= n : my /= n
            Dim suu = 0.0, suv = 0.0, svv = 0.0, suuu = 0.0, svvv = 0.0, suvv = 0.0, svuu = 0.0
            For index = first To last
                Dim u = points(index).X - mx, v = points(index).Y - my
                suu += u * u : suv += u * v : svv += v * v
                suuu += u * u * u : svvv += v * v * v : suvv += u * v * v : svuu += v * u * u
            Next
            Dim det = suu * svv - suv * suv
            If Math.Abs(det) < 0.000000000001 Then Return Nothing
            Dim uc = ((suuu + suvv) / 2 * svv - (svvv + svuu) / 2 * suv) / det
            Dim vc = ((svvv + svuu) / 2 * suu - (suuu + suvv) / 2 * suv) / det
            Return (uc + mx, vc + my, Math.Sqrt(uc * uc + vc * vc + (suu + svv) / n))
        End Function

        Private Function CircleOf(points As List(Of (X As Double, Y As Double)), first As Integer, last As Integer, tolerance As Double) As LaserCurve
            Dim fit = FitCircle(points, first, last)
            If Not fit.HasValue OrElse fit.Value.R <= tolerance * 2 Then Return Nothing
            Dim around = 0.0
            Dim before = Double.NaN
            For index = first To last
                Dim px = points(index).X - fit.Value.CX, py = points(index).Y - fit.Value.CY
                If Math.Abs(Math.Sqrt(px * px + py * py) - fit.Value.R) > tolerance Then Return Nothing
                Dim angle = Math.Atan2(py, px)
                If Not Double.IsNaN(before) Then
                    Dim turned = angle - before
                    If turned > Math.PI Then turned -= 2 * Math.PI
                    If turned < -Math.PI Then turned += 2 * Math.PI
                    ' Kuusnurk ei ole ring: lõigu keskkoht peab samuti ringile jääma.
                    If fit.Value.R * (1 - Math.Cos(Math.Abs(turned) / 2)) > tolerance * 2 Then Return Nothing
                    around += turned
                End If
                before = angle
            Next
            If Math.Abs(Math.Abs(around) - 2 * Math.PI) > 0.05 Then Return Nothing
            Return New LaserCurve With {.Kind = LaserCurveKind.Circle, .CX = fit.Value.CX, .CY = fit.Value.CY, .Radius = fit.Value.R,
                .X1 = fit.Value.CX + fit.Value.R, .Y1 = fit.Value.CY, .X2 = fit.Value.CX + fit.Value.R, .Y2 = fit.Value.CY}
        End Function

        ''' <summary>Kaar, mis algab ja lõpeb täpselt antud punktides ja läheb teistest tolerance'i kauguselt mööda.</summary>
        Private Function ArcRun(points As List(Of (X As Double, Y As Double)), first As Integer, last As Integer, tolerance As Double) As LaserCurve
            Dim fit = FitCircle(points, first, last)
            If Not fit.HasValue Then Return Nothing
            Dim a = points(first), b = points(last)
            Dim dx = b.X - a.X, dy = b.Y - a.Y
            Dim chord = Math.Sqrt(dx * dx + dy * dy)
            Dim turnSum = 0.0
            ' Ruut ja ristkülik ei ole kaar: nurgas pöördub joon järsult (kaare lõikude vahel mitte). Punktide sammust tekkinud aste (lühike lõik
            ' pilu ümaral otsal) ei ole nurk.
            For index = first + 1 To last - 1
                Dim ux = points(index).X - points(index - 1).X, uy = points(index).Y - points(index - 1).Y
                Dim wx = points(index + 1).X - points(index).X, wy = points(index + 1).Y - points(index).Y
                If ux * ux + uy * uy < 6.25 * tolerance * tolerance OrElse wx * wx + wy * wy < 6.25 * tolerance * tolerance Then Continue For
                If ux * wx + uy * wy < Math.Cos(70 * Math.PI / 180) * Math.Sqrt((ux * ux + uy * uy) * (wx * wx + wy * wy)) Then Return Nothing
            Next
            For index = first To last - 1
                Dim a1 = Math.Atan2(points(index).Y - fit.Value.CY, points(index).X - fit.Value.CX)
                Dim a2 = Math.Atan2(points(index + 1).Y - fit.Value.CY, points(index + 1).X - fit.Value.CX)
                Dim turned = a2 - a1
                If turned > Math.PI Then turned -= 2 * Math.PI
                If turned < -Math.PI Then turned += 2 * Math.PI
                If fit.Value.R * (1 - Math.Cos(Math.Abs(turned) / 2)) > tolerance * 2 Then Return Nothing
                If index > first AndAlso turned * turnSum < 0 AndAlso Math.Abs(turned) * fit.Value.R > tolerance * 2 Then Return Nothing
                turnSum += turned
            Next
            If chord <= tolerance * 2 OrElse Math.Abs(turnSum) > 1.96 * Math.PI Then Return Nothing
            ' Peaaegu sirge jada ei ole kaar.
            If fit.Value.R * (1 - Math.Cos(Math.Min(Math.PI, Math.Abs(turnSum)) / 2)) < tolerance * 1.5 Then Return Nothing
            ' Keskpunkt otspunktide keskristsirgele: siis läbib kaar mõlemat otspunkti.
            Dim mx = (a.X + b.X) / 2, my = (a.Y + b.Y) / 2
            Dim nx = -dy / chord, ny = dx / chord
            Dim off = (fit.Value.CX - mx) * nx + (fit.Value.CY - my) * ny
            Dim cx = mx + nx * off, cy = my + ny * off
            Dim radius = Math.Sqrt((a.X - cx) ^ 2 + (a.Y - cy) ^ 2)
            For index = first + 1 To last - 1
                If Math.Abs(Math.Sqrt((points(index).X - cx) ^ 2 + (points(index).Y - cy) ^ 2) - radius) > tolerance * 1.25 Then Return Nothing
            Next
            Return New LaserCurve With {.Kind = LaserCurveKind.Arc, .X1 = a.X, .Y1 = a.Y, .X2 = b.X, .Y2 = b.Y, .CX = cx, .CY = cy, .Radius = radius, .Ccw = turnSum > 0}
        End Function

        ''' <summary>Sama ringi järjestikused kaared üheks (täisring trükitakse tihti mitme kaarena).</summary>
        Friend Function JoinSameCircle(source As List(Of LaserCurve), tolerance As Double) As List(Of LaserCurve)
            Dim result As New List(Of LaserCurve)
            For Each curve In source
                Dim last = result.LastOrDefault()
                If last Is Nothing OrElse last.Kind <> LaserCurveKind.Arc OrElse curve.Kind <> LaserCurveKind.Arc OrElse last.Ccw <> curve.Ccw OrElse
                    Math.Abs(last.Radius - curve.Radius) > Math.Max(tolerance * 1.5, 0.004 * last.Radius) OrElse
                    Gap((last.CX, last.CY), (curve.CX, curve.CY)) > Math.Max(tolerance * 1.5, 0.005 * last.Radius) OrElse
                    Gap((last.X2, last.Y2), (curve.X1, curve.Y1)) > tolerance Then
                    result.Add(curve)
                    Continue For
                End If
                Dim total = Math.Abs(last.Sweep()) + Math.Abs(curve.Sweep())
                If total >= 2 * Math.PI - 0.03 Then
                    Dim r = (last.Radius + curve.Radius) / 2, cx = (last.CX + curve.CX) / 2, cy = (last.CY + curve.CY) / 2
                    result(result.Count - 1) = New LaserCurve With {.Kind = LaserCurveKind.Circle, .CX = cx, .CY = cy, .Radius = r, .X1 = cx + r, .Y1 = cy, .X2 = cx + r, .Y2 = cy}
                Else
                    ' Uus ühine kaar läbib esimese algust, liitekohta ja teise lõppu.
                    Dim whole = LaserCurve.ArcThrough(last.X1, last.Y1, last.X2, last.Y2, curve.X2, curve.Y2)
                    If whole Is Nothing OrElse whole.Kind <> LaserCurveKind.Arc Then result.Add(curve) Else result(result.Count - 1) = whole
                End If
            Next
            Return result
        End Function
    End Module
End Namespace
