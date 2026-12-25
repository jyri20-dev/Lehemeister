' 1.37.0 (Jüri 25.12.2026: "täiuslik joonestus 1/1 TruTopsiga ... mitte ära oleta"): Joonestuse 2D käskude geomeetria.
' Puhas arvutus ilma ekraanita: sirge lõik, kaar ja ring ning nende lõikumised, puutujad, nurgad ja sälgud. Joonestuse käsud (rakendus,
' CadWorkspace.Kask*.vb) annavad siia elemendid ja klõpsatud kohad ning panevad tulemuse joonisele. Kontroll: DraftRegression.
Namespace Drafting

    ''' <summary>Punkt või vektor tasapinnal (mm).</summary>
    Public Structure DPoint
        Public ReadOnly X As Double
        Public ReadOnly Y As Double

        Public Sub New(x As Double, y As Double)
            Me.X = x
            Me.Y = y
        End Sub

        Public ReadOnly Property Size As Double
            Get
                Return Math.Sqrt(X * X + Y * Y)
            End Get
        End Property

        Public ReadOnly Property Angle As Double
            Get
                Return Math.Atan2(Y, X)
            End Get
        End Property

        ''' <summary>Sama suund, pikkus 1.</summary>
        Public Function Unit() As DPoint
            Dim s = Size
            Return If(s < 0.000000000001, New DPoint(1, 0), New DPoint(X / s, Y / s))
        End Function

        ''' <summary>Pööratud 90° vastupäeva.</summary>
        Public Function Left() As DPoint
            Return New DPoint(-Y, X)
        End Function

        Public Function DistanceTo(other As DPoint) As Double
            Return (other - Me).Size
        End Function

        Public Function Dot(other As DPoint) As Double
            Return X * other.X + Y * other.Y
        End Function

        Public Function Cross(other As DPoint) As Double
            Return X * other.Y - Y * other.X
        End Function

        Public Shared Function Polar(angle As Double, Optional length As Double = 1.0) As DPoint
            Return New DPoint(length * Math.Cos(angle), length * Math.Sin(angle))
        End Function

        Public Shared Operator +(a As DPoint, b As DPoint) As DPoint
            Return New DPoint(a.X + b.X, a.Y + b.Y)
        End Operator

        Public Shared Operator -(a As DPoint, b As DPoint) As DPoint
            Return New DPoint(a.X - b.X, a.Y - b.Y)
        End Operator

        Public Shared Operator *(factor As Double, a As DPoint) As DPoint
            Return New DPoint(factor * a.X, factor * a.Y)
        End Operator

        Public Overrides Function ToString() As String
            Return X.ToString("0.####", Globalization.CultureInfo.InvariantCulture) & "," & Y.ToString("0.####", Globalization.CultureInfo.InvariantCulture)
        End Function
    End Structure

    ''' <summary>Nihe, pööre, skaleerimine või peegeldus (kujud jäävad sarnaseks: ring jääb ringiks).</summary>
    Public Structure DraftMove
        Private ReadOnly a As Double
        Private ReadOnly b As Double
        Private ReadOnly c As Double
        Private ReadOnly d As Double
        Private ReadOnly dx As Double
        Private ReadOnly dy As Double

        Private Sub New(a As Double, b As Double, c As Double, d As Double, dx As Double, dy As Double)
            Me.a = a : Me.b = b : Me.c = c : Me.d = d : Me.dx = dx : Me.dy = dy
        End Sub

        Public Shared Function Shift(by As DPoint) As DraftMove
            Return New DraftMove(1, 0, 0, 1, by.X, by.Y)
        End Function

        Private Shared Function Around(center As DPoint, a As Double, b As Double, c As Double, d As Double) As DraftMove
            Return New DraftMove(a, b, c, d, center.X - a * center.X - b * center.Y, center.Y - c * center.X - d * center.Y)
        End Function

        Public Shared Function Turn(center As DPoint, radians As Double) As DraftMove
            Dim cosine = Math.Cos(radians), sine = Math.Sin(radians)
            Return Around(center, cosine, -sine, sine, cosine)
        End Function

        Public Shared Function Resize(center As DPoint, factor As Double) As DraftMove
            Return Around(center, factor, 0, 0, factor)
        End Function

        ''' <summary>Peegeldus sirge suhtes, mis läbib punkti p suunas along.</summary>
        Public Shared Function Mirror(p As DPoint, along As DPoint) As DraftMove
            Dim u = along.Unit()
            Return Around(p, 2 * u.X * u.X - 1, 2 * u.X * u.Y, 2 * u.X * u.Y, 2 * u.Y * u.Y - 1)
        End Function

        ''' <summary>Kõigepealt see, siis järgmine.</summary>
        Public Function Followed(other As DraftMove) As DraftMove
            Return New DraftMove(other.a * a + other.b * c, other.a * b + other.b * d, other.c * a + other.d * c, other.c * b + other.d * d,
                                 other.a * dx + other.b * dy + other.dx, other.c * dx + other.d * dy + other.dy)
        End Function

        Public Function Place(p As DPoint) As DPoint
            Return New DPoint(a * p.X + b * p.Y + dx, c * p.X + d * p.Y + dy)
        End Function

        Public ReadOnly Property Determinant As Double
            Get
                Return a * d - b * c
            End Get
        End Property

        Public ReadOnly Property Factor As Double
            Get
                Return Math.Sqrt(Math.Abs(Determinant))
            End Get
        End Property

        ''' <summary>Maatriks ridade kaupa: a b dx / c d dy.</summary>
        Public Function Values() As Double()
            Return {a, b, dx, c, d, dy}
        End Function
    End Structure

    ''' <summary>Joonise element: sirge lõik, kaar või täisring. Kaare ulatus on märgiga: pluss on vastupäeva.</summary>
    Public NotInheritable Class DraftCurve
        Public Const TwoPi As Double = 2 * Math.PI
        Private Const Tiny As Double = 0.000000001

        Public ReadOnly Property IsArc As Boolean
        Public ReadOnly Property A As DPoint
        Public ReadOnly Property B As DPoint
        Public ReadOnly Property Center As DPoint
        Public ReadOnly Property Radius As Double
        Public ReadOnly Property StartAngle As Double
        Public ReadOnly Property Sweep As Double
        ''' <summary>Abijoon: lõigu otsad ei tähenda midagi, sirge või ring jätkub.</summary>
        Public Property Endless As Boolean
        ''' <summary>Lahti lõigatud ring: täiskaar, mis algab ja lõpeb samas punktis ning mida saab edasi poolitada ja lühendada.</summary>
        Public Property Opened As Boolean

        Private Sub New(first As DPoint, last As DPoint)
            A = first
            B = last
        End Sub

        Private Sub New(center As DPoint, radius As Double, startAngle As Double, sweep As Double)
            IsArc = True
            Me.Center = center
            Me.Radius = radius
            Me.StartAngle = startAngle
            Me.Sweep = If(Math.Abs(sweep) > TwoPi, Math.Sign(sweep) * TwoPi, sweep)
            A = center + DPoint.Polar(startAngle, radius)
            B = center + DPoint.Polar(startAngle + Me.Sweep, radius)
        End Sub

        Public Shared Function Line(first As DPoint, last As DPoint) As DraftCurve
            Return New DraftCurve(first, last)
        End Function

        Public Shared Function Circle(center As DPoint, radius As Double) As DraftCurve
            Return New DraftCurve(center, radius, 0, TwoPi)
        End Function

        Public Shared Function Arc(center As DPoint, radius As Double, startAngle As Double, sweep As Double) As DraftCurve
            Return New DraftCurve(center, radius, startAngle, sweep)
        End Function

        ''' <summary>Kaar keskpunkti ümber punktist first punkti last suunas; vastupäeva või päripäeva.</summary>
        Public Shared Function ArcBetween(center As DPoint, first As DPoint, last As DPoint, counterClockwise As Boolean) As DraftCurve
            Dim start = (first - center).Angle
            Dim turn = Wrap((last - center).Angle - start)
            If turn < Tiny Then turn = TwoPi
            If Not counterClockwise Then turn -= TwoPi
            If Math.Abs(turn) < Tiny Then turn = -TwoPi
            Return New DraftCurve(center, (first - center).Size, start, turn)
        End Function

        ''' <summary>Nurk vahemikku 0 … 2π.</summary>
        Public Shared Function Wrap(angle As Double) As Double
            Dim value = angle - TwoPi * Math.Floor(angle / TwoPi)
            Return If(value >= TwoPi, 0.0, value)
        End Function

        Public ReadOnly Property IsCircle As Boolean
            Get
                Return IsArc AndAlso Not Opened AndAlso Math.Abs(Sweep) >= TwoPi - 0.0000001
            End Get
        End Property

        Public ReadOnly Property Length As Double
            Get
                Return If(IsArc, Radius * Math.Abs(Sweep), A.DistanceTo(B))
            End Get
        End Property

        ''' <summary>Punkt kohal t (0 = algus, 1 = lõpp; väljaspool vahemikku elemendi pikendusel).</summary>
        Public Function At(t As Double) As DPoint
            Return If(IsArc, Center + DPoint.Polar(StartAngle + t * Sweep, Radius), A + t * (B - A))
        End Function

        ''' <summary>Suund kohal t (pikkus 1) algusest lõpu poole.</summary>
        Public Function Heading(t As Double) As DPoint
            If Not IsArc Then Return (B - A).Unit()
            Dim out = DPoint.Polar(StartAngle + t * Sweep)
            Return If(Sweep >= 0, out.Left(), -1.0 * out.Left())
        End Function

        ''' <summary>Koht t elemendi kandval sirgel või ringil, mis on punktile p lähim. Kaarel vahemikus 0 … 2π/ulatus.</summary>
        Public Function Locate(p As DPoint) As Double
            If Not IsArc Then
                Dim along = B - A
                Dim square = along.Dot(along)
                Return If(square < Tiny * Tiny, 0.0, (p - A).Dot(along) / square)
            End If
            If Math.Abs(Sweep) < Tiny Then Return 0
            Dim turn = Wrap(If(Sweep >= 0, 1.0, -1.0) * ((p - Center).Angle - StartAngle))
            ' Vahetult enne algust olev punkt on algus, mitte terve ring edasi.
            If TwoPi - turn < 0.0000001 Then turn = 0
            Return turn / Math.Abs(Sweep)
        End Function

        ''' <summary>Lähim punkt elemendil endal (otsad piiravad; abijoonel mitte).</summary>
        Public Function Nearest(p As DPoint) As DPoint
            Dim t = Locate(p)
            If Endless Then Return At(t)
            If Not IsArc Then Return At(Math.Max(0.0, Math.Min(1.0, t)))
            If t <= 1.0 Then Return At(t)
            Return If(p.DistanceTo(A) <= p.DistanceTo(B), A, B)
        End Function

        Public Function Distance(p As DPoint) As Double
            Return Nearest(p).DistanceTo(p)
        End Function

        ''' <summary>Kas kandval sirgel või ringil olev punkt jääb elemendi otste vahele.</summary>
        Public Function Covers(p As DPoint, Optional tolerance As Double = 0.000001) As Boolean
            Return Distance(p) <= tolerance
        End Function

        ''' <summary>Osa kohast from kohani upto (võib ulatuda elemendist välja).</summary>
        Public Function Part(from As Double, upto As Double) As DraftCurve
            If Not IsArc Then Return New DraftCurve(At(from), At(upto))
            Return New DraftCurve(Center, Radius, StartAngle + from * Sweep, (upto - from) * Sweep)
        End Function

        Public Function Reversed() As DraftCurve
            If Not IsArc Then Return New DraftCurve(B, A) With {.Endless = Endless}
            Return New DraftCurve(Center, Radius, StartAngle + Sweep, -Sweep) With {.Endless = Endless, .Opened = Opened}
        End Function

        Public Function Moved(move As DraftMove) As DraftCurve
            If Not IsArc Then Return New DraftCurve(move.Place(A), move.Place(B)) With {.Endless = Endless}
            Dim place = move.Place(Center)
            Dim turned = (move.Place(A) - place).Angle
            Return New DraftCurve(place, Radius * move.Factor, turned, If(move.Determinant < 0, -Sweep, Sweep)) With {.Endless = Endless, .Opened = Opened}
        End Function

        ''' <summary>Paralleelne element: vasakule (algusest lõpu poole vaadates) on pluss. Nothing, kui kaar kaoks.</summary>
        Public Function Offset(distance As Double) As DraftCurve
            If Not IsArc Then
                Dim side = distance * (B - A).Unit().Left()
                Return New DraftCurve(A + side, B + side) With {.Endless = Endless}
            End If
            Dim size = If(Sweep >= 0, Radius - distance, Radius + distance)
            If size <= 0.000001 Then Return Nothing
            Return New DraftCurve(Center, size, StartAngle, Sweep) With {.Endless = Endless}
        End Function

        ''' <summary>Murdjoon elemendi asemel (pindala, sees või väljas, ekraani eelvaade).</summary>
        Public Function Outline(Optional stepAngle As Double = Math.PI / 36) As DPoint()
            If Not IsArc Then Return {A, B}
            Dim count = Math.Max(2, CInt(Math.Ceiling(Math.Abs(Sweep) / stepAngle)))
            Dim result(count) As DPoint
            For index = 0 To count
                result(index) = At(index / count)
            Next
            Return result
        End Function

        Public Overrides Function ToString() As String
            If Not IsArc Then Return "joon " & A.ToString() & " - " & B.ToString()
            Return If(IsCircle, "ring ", "kaar ") & Center.ToString() & " R" & Radius.ToString("0.####", Globalization.CultureInfo.InvariantCulture) & " " & A.ToString() & " - " & B.ToString()
        End Function
    End Class
End Namespace
