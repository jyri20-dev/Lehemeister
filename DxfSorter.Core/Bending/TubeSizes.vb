Imports System.Globalization

Namespace Bending

    ''' <summary>Torude tavalised mõõdud (EN 10219 / EN 10305 enimkasutatavad) ja mõõdu lugemine tekstist: 60,3×3 = ümartoru, 60×40×3 = nelikanttoru.</summary>
    Public Module TubeSizes

        Public ReadOnly CommonRoundTubes As String() = {"21,3×2", "26,9×2,3", "33,7×2,6", "42,4×2,6", "48,3×3", "60,3×3", "76,1×3", "88,9×3", "101,6×3,6", "114,3×4", "139,7×4", "168,3×5", "219,1×6"}

        Public ReadOnly CommonBoxTubes As String() = {"20×20×2", "25×25×2", "30×30×2", "30×30×3", "40×20×2", "40×40×2", "40×40×3", "50×30×3", "50×50×3", "60×40×3", "60×60×3", "60×60×4", "80×40×3", "80×80×3", "80×80×4", "100×50×4",
            "100×100×4", "100×100×5", "120×60×4", "120×120×5", "150×100×5", "150×150×6", "200×100×6", "200×200×8"}

        ''' <summary>Toru mõõdu lugemine. False: tekstis ei ole kahte (ümartoru) või kolme (nelikanttoru) mõistlikku arvu.</summary>
        Public Function TryTubeSize(text As String, ByRef shape As TubeShape, ByRef width As Double, ByRef height As Double, ByRef thickness As Double) As Boolean
            Dim plain = If(text, "").ToLowerInvariant().Replace("⌀", " ").Replace("ø", " ").Replace("d", " ").Replace("mm", " ").Replace("×"c, " "c).Replace("x"c, " "c).Replace("*"c, " "c).Replace(","c, "."c)
            Dim numbers As New List(Of Double)
            For Each word In plain.Split({" "c}, StringSplitOptions.RemoveEmptyEntries)
                Dim value As Double
                If Not Double.TryParse(word, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, value) OrElse value <= 0 OrElse value > 5000 Then Return False
                numbers.Add(value)
            Next
            If numbers.Count < 2 OrElse numbers.Count > 3 Then Return False
            shape = If(numbers.Count = 2, TubeShape.Round, TubeShape.Box)
            width = numbers(0)
            height = If(numbers.Count = 2, numbers(0), numbers(1))
            thickness = numbers(numbers.Count - 1)
            Return True
        End Function
    End Module
End Namespace
