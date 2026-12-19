Imports System.Globalization

Namespace Laser

    ''' <summary>
    ''' Laserite laua mõõdud (kasutaja vastused kalkulaatori küsimustele L2 ja L3, toodud Lehemeistrisse 19.12.2026):
    ''' fiibri laud on 1500 × 3000 mm ja suuremat fiibril teha ei tohi; gaasilaseri laud on kõige rohkem 2500 × 6000 mm.
    ''' Detail võib laual olla ükskõik kumba pidi. Laserile vaade hoiatab, kui detail fiibrile ei mahu, ja saadab detaili
    ''' kontrolli, kui see ei mahu kummalegi lauale (tavaliselt vale mõõtkava).
    ''' </summary>
    Public Module LaserTable
        Public Const FiberShort As Double = 1500
        Public Const FiberLong As Double = 3000
        Public Const GasShort As Double = 2500
        Public Const GasLong As Double = 6000

        Private Function Fits(width As Double, height As Double, shortSide As Double, longSide As Double) As Boolean
            ' 0,01 mm: ümardatud mõõt täpselt laua suurusega mahub.
            Return Math.Min(width, height) <= shortSide + 0.01 AndAlso Math.Max(width, height) <= longSide + 0.01
        End Function

        Public Function FitsFiber(width As Double, height As Double) As Boolean
            Return Fits(width, height, FiberShort, FiberLong)
        End Function

        Public Function FitsGas(width As Double, height As Double) As Boolean
            Return Fits(width, height, GasShort, GasLong)
        End Function

        ''' <summary>Hoiatuse tekst detaili kohta, mis fiibri lauale ei mahu; tühi, kui mahub.</summary>
        Public Function TableSizeNote(width As Double, height As Double) As String
            If FitsFiber(width, height) Then Return ""
            Dim size = Math.Round(width, 1).ToString("0.#", CultureInfo.InvariantCulture) & " x " & Math.Round(height, 1).ToString("0.#", CultureInfo.InvariantCulture)
            If FitsGas(width, height) Then Return "Ei mahu fiibri lauale 1500 x 3000 (detail " & size & " mm): ainult gaasilaser (laud 2500 x 6000)."
            Return "Ei mahu ühelegi lauale (detail " & size & " mm; fiiber 1500 x 3000, gaas 2500 x 6000) – kontrolli mõõtkava või tükelda detail."
        End Function
    End Module

End Namespace
