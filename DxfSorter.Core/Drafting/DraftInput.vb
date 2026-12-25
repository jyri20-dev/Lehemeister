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

        ''' <summary>
        ''' 1.39.1 (Jüri 25.12.2026: "peaks tegema klotsi 150x300, aga annab 109x103"): laius ja kõrgus. Eraldajaks sobib tühik, x, *, ; või
        ''' koma. Numbriklahvistiku koma annab punkti: "150.300" (vt SecondSize) on samuti kaks arvu, "150.5" on üks.
        ''' Tulemus on Number (ainult laius) või Numbers (laius ja kõrgus).
        ''' </summary>
        Public Shared Function ParseSize(text As String) As DraftInput
            Dim result As New DraftInput With {.Kind = DraftInputKind.Wrong}
            Dim source = If(text, "").Trim().Replace("×"c, " "c).Replace("x"c, " "c).Replace("X"c, " "c).Replace("*"c, " "c).Replace(";"c, " "c).Replace(ChrW(9), " "c).
                Replace(ChrW(160), " "c).Replace(ChrW(1093), " "c).Replace(ChrW(1061), " "c).Replace(" , ", " ").Trim()
            If source = "" Then Return result
            Dim parts = source.Split(New Char() {" "c}, StringSplitOptions.RemoveEmptyEntries)
            If parts.Length = 1 Then
                If parts(0).Contains(","c) Then
                    parts = parts(0).Split(","c)
                Else
                    Dim dot = parts(0).IndexOf("."c)
                    If dot > 0 AndAlso dot = parts(0).LastIndexOf("."c) AndAlso parts(0).Substring(dot + 1).All(AddressOf Char.IsDigit) AndAlso Char.IsDigit(parts(0)(dot - 1)) AndAlso parts(0).Substring(0, dot) <> "0" AndAlso SecondSize(parts(0).Substring(dot + 1)) Then
                        parts = {parts(0).Substring(0, dot), parts(0).Substring(dot + 1)}
                    End If
                End If
            End If
            If parts.Length > 2 Then Return result
            For Each part In parts
                Dim value As Double
                ' "150, 300": koma jääb esimese arvu külge.
                If Not Evaluate(part.Trim(","c), value) Then Return New DraftInput With {.Kind = DraftInputKind.Wrong}
                result.Values.Add(value)
            Next
            result.Kind = If(result.Values.Count = 1, DraftInputKind.Number, DraftInputKind.Numbers)
            Return result
        End Function

        ' Kolm või neli kohta (150.300, 1000.2000) ja nulliga lõppev kahekohaline (300.80) on kõrgus: kümnendmurdu nii ei kirjutata. Pikem
        ' (33.333333) on tehte tulemus ja muu kahekohaline (97.35) üks mõõt.
        Private Shared Function SecondSize(digits As String) As Boolean
            Return digits.Length = 3 OrElse digits.Length = 4 OrElse (digits.Length = 2 AndAlso digits(1) = "0"c AndAlso digits(0) <> "0"c)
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
