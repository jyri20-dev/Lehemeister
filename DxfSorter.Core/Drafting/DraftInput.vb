Imports System.Globalization

' 1.37.0: käsurea sisestus. Samad kujud mis tema 2D CAD-is, lisaks vanad Lehemeistri kujud:
'   100            arv: pikkus, kaugus, raadius, läbimõõt, nurk (oleneb käsust); lubatud on ka tehe: 1250/2, (30+5)*2
'   10,20.5        punkt X,Y joonise nullpunktist (koma eraldab, kümnendkoht on punktiga)
'   10 20 30       mitu arvu järjest (mitu paralleeli korraga); punkti küsides kaks arvu = ΔX ΔY eelmisest punktist
'   100<45         kaugus ja nurk eelmisest punktist
'   =50 30         X ja Y nullpunktist
' Kui käsk küsib ainult arvu, on koma kümnendkoht: 12,5 = 12.5.
Namespace Drafting

    Public Enum DraftInputKind
        Wrong
        Number
        Numbers
        Absolute
        Relative
        Polar
    End Enum

    Public NotInheritable Class DraftInput
        Public Property Kind As DraftInputKind
        Public ReadOnly Property Values As New List(Of Double)

        Public Shared Function Parse(text As String, pointWanted As Boolean) As DraftInput
            Dim result As New DraftInput With {.Kind = DraftInputKind.Wrong}
            Dim source = If(text, "").Trim()
            If source = "" Then Return result
            Dim absolute = source.StartsWith("=", StringComparison.Ordinal)
            If absolute Then source = source.Substring(1).Trim()
            Dim cut = source.IndexOf("<"c)
            If cut > 0 AndAlso Not absolute Then
                Dim distance, angle As Double
                If Evaluate(source.Substring(0, cut), distance) AndAlso Evaluate(source.Substring(cut + 1), angle) Then
                    result.Values.Add(distance)
                    result.Values.Add(angle)
                    result.Kind = DraftInputKind.Polar
                End If
                Return result
            End If
            Dim parts = source.Split(New Char() {" "c, ";"c, ChrW(9)}, StringSplitOptions.RemoveEmptyEntries)
            If parts.Length = 1 AndAlso (pointWanted OrElse absolute) AndAlso parts(0).Contains(","c) Then
                Dim halves = parts(0).Split(","c)
                If halves.Length <> 2 Then Return result
                Dim x, y As Double
                If Not Evaluate(halves(0), x) OrElse Not Evaluate(halves(1), y) Then Return result
                result.Values.Add(x)
                result.Values.Add(y)
                result.Kind = DraftInputKind.Absolute
                Return result
            End If
            For Each part In parts
                Dim value As Double
                If Not Evaluate(part, value) Then Return New DraftInput With {.Kind = DraftInputKind.Wrong}
                result.Values.Add(value)
            Next
            If absolute Then
                result.Kind = If(result.Values.Count = 2, DraftInputKind.Absolute, DraftInputKind.Wrong)
            ElseIf result.Values.Count = 1 Then
                result.Kind = DraftInputKind.Number
            ElseIf pointWanted Then
                result.Kind = If(result.Values.Count = 2, DraftInputKind.Relative, DraftInputKind.Wrong)
            Else
                result.Kind = DraftInputKind.Numbers
            End If
            Return result
        End Function

        ''' <summary>Arv või tehe (+ - * / ja sulud). Kümnendkoht on punkt või koma.</summary>
        Public Shared Function Evaluate(text As String, ByRef value As Double) As Boolean
            Dim place = 0
            Dim source = If(text, "").Replace(" ", "").Replace(","c, "."c)
            If source = "" Then Return False
            Dim ok = True
            value = Sum(source, place, ok)
            Return ok AndAlso place = source.Length AndAlso Double.IsFinite(value)
        End Function

        Private Shared Function Sum(source As String, ByRef place As Integer, ByRef ok As Boolean) As Double
            Dim value = Product(source, place, ok)
            While ok AndAlso place < source.Length AndAlso (source(place) = "+"c OrElse source(place) = "-"c)
                Dim minus = source(place) = "-"c
                place += 1
                Dim other = Product(source, place, ok)
                value = If(minus, value - other, value + other)
            End While
            Return value
        End Function

        Private Shared Function Product(source As String, ByRef place As Integer, ByRef ok As Boolean) As Double
            Dim value = Factor(source, place, ok)
            While ok AndAlso place < source.Length AndAlso (source(place) = "*"c OrElse source(place) = "/"c)
                Dim divide = source(place) = "/"c
                place += 1
                Dim other = Factor(source, place, ok)
                If divide AndAlso other = 0 Then
                    ok = False
                    Return 0
                End If
                value = If(divide, value / other, value * other)
            End While
            Return value
        End Function

        Private Shared Function Factor(source As String, ByRef place As Integer, ByRef ok As Boolean) As Double
            If place >= source.Length Then
                ok = False
                Return 0
            End If
            If source(place) = "-"c Then
                place += 1
                Return -Factor(source, place, ok)
            End If
            If source(place) = "+"c Then
                place += 1
                Return Factor(source, place, ok)
            End If
            If source(place) = "("c Then
                place += 1
                Dim inner = Sum(source, place, ok)
                If Not ok OrElse place >= source.Length OrElse source(place) <> ")"c Then
                    ok = False
                    Return 0
                End If
                place += 1
                Return inner
            End If
            Dim start = place
            While place < source.Length AndAlso (Char.IsDigit(source(place)) OrElse source(place) = "."c)
                place += 1
            End While
            Dim value As Double
            If place = start OrElse Not Double.TryParse(source.Substring(start, place - start), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, value) Then
                ok = False
                Return 0
            End If
            Return value
        End Function
    End Class
End Namespace
