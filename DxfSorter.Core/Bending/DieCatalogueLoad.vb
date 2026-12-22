Imports System.Globalization
Imports System.Text.RegularExpressions

Namespace Bending

    ''' <summary>Matriitsi koormuspiir Bystronicu kataloogist (Rules/matriitsi_koormus.csv). Programmi tööriistaandmetes on matriitsil
    ''' üks MaxLoad; kataloog lubab terava paine juures palju vähem (nt V16-30: 30° juures 25 t/m, 90° juures 100 t/m).
    ''' See on hoiatus joonestajale, mitte keeld.</summary>
    Public Module DieCatalogueLoad
        Public Const CatalogueFileName As String = "matriitsi_koormus.csv"
        ''' <summary>Sisenurk, millest teravam paine loetakse teravaks (°).</summary>
        Public Const AcuteBelow As Double = 89.5

        Private _rows As Dictionary(Of String, Double())

        Private Function Rows() As Dictionary(Of String, Double())
            If _rows IsNot Nothing Then Return _rows
            Dim found As New Dictionary(Of String, Double())(StringComparer.OrdinalIgnoreCase)
            For Each raw In BendRules.EmbeddedText(CatalogueFileName).Split({vbCrLf, vbLf}, StringSplitOptions.RemoveEmptyEntries)
                Dim cells = raw.Trim().Split(";"c)
                If cells.Length < 4 OrElse cells(0).StartsWith("#") Then Continue For
                Dim angle, acuteLoad, squareLoad As Double
                If BendRules.TryNum(cells(1), angle) AndAlso BendRules.TryNum(cells(2), acuteLoad) AndAlso BendRules.TryNum(cells(3), squareLoad) Then
                    found(cells(0).Trim()) = {angle, acuteLoad, squareLoad}
                End If
            Next
            _rows = found
            Return found
        End Function

        ''' <summary>Hoiatus, kui jõud (t/m) ületab kataloogi piiri selle sisenurga juures; muidu "".</summary>
        Public Function CatalogueLoadNote(die As DieTool, includedAngle As Double, tonsPerMetre As Double) As String
            If die Is Nothing OrElse Double.IsNaN(includedAngle) OrElse Double.IsNaN(tonsPerMetre) Then Return ""
            Dim key = Regex.Replace(If(die.Name, "").Trim(), "\s+H\d+$", "")
            Dim row As Double() = Nothing
            If Not Rows().TryGetValue(key, row) Then Return ""
            Dim acute = includedAngle < AcuteBelow
            Dim limit = If(acute, row(1), row(2))
            If tonsPerMetre <= limit + 0.5 Then Return ""
            Dim culture = CultureInfo.CurrentCulture
            Dim where = If(acute, "terava paine (sisenurk " & includedAngle.ToString("0.#", culture) & "°; kataloog annab " & row(0).ToString("0", culture) & "° väärtuse)", "90° paine")
            Return "Bystronicu kataloog: matriits " & die.Name.Trim() & " lubab " & where & " juures " & limit.ToString("0", culture) &
                " t/m, siin on vaja ≈ " & tonsPerMetre.ToString("0", culture) & " t/m. Vali laiem matriits või kontrolli enne painutamist."
        End Function
    End Module
End Namespace
