Imports System.IO
Imports System.Text.RegularExpressions

Namespace Laser

    ''' <summary>
    ''' Materjali alamkaust nagu käsitsi peetud tootmisarhiivis (kasutaja 19.12.2026: "A on roostevaba AL on alumiinum"):
    ''' roostevaba läheb alamkausta "a", alumiinium alamkausta "al", must teras ja tundmatu materjal jäävad põhikausta.
    ''' </summary>
    Public NotInheritable Class MaterialFolders
        Private Sub New()
        End Sub

        Public Const Stainless As String = "a"
        Public Const Aluminium As String = "al"

        Private Shared ReadOnly StainlessText As New Regex("(?i)(AISI\s?[2-4]\d{2}|1\.4\d{3}|ROOSTEVABA|STAINLESS|INOX|\bRST\b)", RegexOptions.CultureInvariant)
        Private Shared ReadOnly AluminiumText As New Regex("(?i)(EN\s?AW|\bAW[- ]?\d{4}|ALMG|ALSI|ALU|\b(1050|5005|5052|5083|5754|6060|6061|6082)\b)", RegexOptions.CultureInvariant)

        ''' <summary>Alamkausta nimi materjali tähise järgi; tühi, kui materjal ei ole roostevaba ega alumiinium.</summary>
        Public Shared Function ForMaterial(material As String) As String
            If String.IsNullOrWhiteSpace(material) Then Return ""
            If StainlessText.IsMatch(material) Then Return Stainless
            If AluminiumText.IsMatch(material) Then Return Aluminium
            Return ""
        End Function

        ''' <summary>Kaust, kuhu selle materjaliga detail läheb: põhikaust või selle alamkaust "a" / "al".</summary>
        Public Shared Function Combine(folder As String, material As String) As String
            Dim name = ForMaterial(material)
            Return If(name = "", folder, Path.Combine(folder, name))
        End Function
    End Class
End Namespace
