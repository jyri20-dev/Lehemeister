Imports System.Globalization

Namespace Bending

    ''' <summary>Toru ja selle asukoht mudelis: algus (telje ja alguse pikima serva kohal), telje suund ja toru enda "üles".</summary>
    Public NotInheritable Class TubeItem
        Public ReadOnly Property Part As TubePart
        Public ReadOnly Property Origin As Double()
        Public ReadOnly Property Axis As Double()
        Public ReadOnly Property Up As Double()
        Private ReadOnly side As Double()

        Public Sub New(part As TubePart, Optional origin As Double() = Nothing, Optional axis As Double() = Nothing, Optional up As Double() = Nothing)
            Me.Part = part
            Me.Origin = If(origin, {0.0, 0.0, 0.0})
            Me.Axis = Unit(If(axis, {1.0, 0.0, 0.0}))
            Dim wanted = If(up, {0.0, 0.0, 1.0})
            ' Püstine toru: "üles" on siis Y.
            If Math.Abs(Dot(Unit(wanted), Me.Axis)) > 0.999 Then wanted = If(Math.Abs(Me.Axis(1)) < 0.9, {0.0, 1.0, 0.0}, {1.0, 0.0, 0.0})
            Dim along = Dot(wanted, Me.Axis)
            Me.Up = Unit({wanted(0) - along * Me.Axis(0), wanted(1) - along * Me.Axis(1), wanted(2) - along * Me.Axis(2)})
            side = {Me.Up(1) * Me.Axis(2) - Me.Up(2) * Me.Axis(1), Me.Up(2) * Me.Axis(0) - Me.Up(0) * Me.Axis(2), Me.Up(0) * Me.Axis(1) - Me.Up(1) * Me.Axis(0)}
        End Sub

        Public Function WithPart(other As TubePart) As TubeItem
            Return New TubeItem(other, Origin, Axis, Up)
        End Function

        Public Function Moved(dx As Double, dy As Double, dz As Double) As TubeItem
            Return New TubeItem(Part, {Origin(0) + dx, Origin(1) + dy, Origin(2) + dz}, Axis, Up)
        End Function

        ''' <summary>Toru teljestikust mudelisse.</summary>
        Public Function Place(p As Double()) As Double()
            Dim d = Direct(p)
            Return {Origin(0) + d(0), Origin(1) + d(1), Origin(2) + d(2)}
        End Function

        Public Function Direct(v As Double()) As Double()
            Return {v(0) * Axis(0) + v(1) * side(0) + v(2) * Up(0), v(0) * Axis(1) + v(1) * side(1) + v(2) * Up(1), v(0) * Axis(2) + v(1) * side(2) + v(2) * Up(2)}
        End Function

        ''' <summary>Mudelist toru teljestikku.</summary>
        Public Function Local(p As Double()) As Double()
            Dim d = {p(0) - Origin(0), p(1) - Origin(1), p(2) - Origin(2)}
            Return {Dot(d, Axis), Dot(d, side), Dot(d, Up)}
        End Function

        Public Function LocalDirection(v As Double()) As Double()
            Return {Dot(v, Axis), Dot(v, side), Dot(v, Up)}
        End Function

        Private Shared Function Dot(a As Double(), b As Double()) As Double
            Return a(0) * b(0) + a(1) * b(1) + a(2) * b(2)
        End Function

        Private Shared Function Unit(v As Double()) As Double()
            Dim size = Math.Sqrt(Dot(v, v))
            If size < 0.000000001 Then Throw New ArgumentException("Toru suund puudub.")
            Return {v(0) / size, v(1) / size, v(2) / size}
        End Function

        Public Function ToText() As String
            Return String.Join(" ", Origin.Concat(Axis).Concat(Up).Select(Function(value) value.ToString("R", CultureInfo.InvariantCulture))) & "|" & Part.ToText()
        End Function

        Public Shared Function FromText(text As String) As TubeItem
            Dim cut = If(text, "").IndexOf("|"c)
            If cut < 0 Then Return Nothing
            Dim part = TubePart.FromText(text.Substring(cut + 1))
            Dim values As New List(Of Double)
            For Each word In text.Substring(0, cut).Split(" "c)
                Dim value As Double
                If Not Double.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, value) Then Return Nothing
                values.Add(value)
            Next
            If part Is Nothing OrElse values.Count <> 9 Then Return Nothing
            Return New TubeItem(part, values.Take(3).ToArray(), values.Skip(3).Take(3).ToArray(), values.Skip(6).ToArray())
        End Function
    End Class
End Namespace
