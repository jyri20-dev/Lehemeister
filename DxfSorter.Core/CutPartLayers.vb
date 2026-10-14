Imports System.Text.RegularExpressions

' Kihi roll lõikedetailis (kavand §11.2 „Kihid (B)“). Mustrid on Calculaatori 2.7.27 DxfLayerPolicy-st (DrawingPrep teegis internal,
' seepärast siin; soov Calculaatorile: avalik kihirolli API) ja lisaks painut.*, biege.* ning märg.*. Nimi on vihje, mitte tõend:
' lõikekontuur tuleb alati teegi valikust, kiht otsustab ainult valitud vaate sees oleva ülejäänud geomeetria saatuse.
Public Enum CutPartRole
    ' Lõikekiht või tundmatu nimi: valimata geomeetria jääb välja (loendatakse).
    Cut
    ' Painutusjoon: kiht BEND.
    Bend
    ' Märgistus või graveering: kiht ANNOTATION.
    Annotation
    ' Raam, kirjanurk, mõõdud, tekst, teljed, abijooned: jääb välja.
    Excluded
End Enum

Public NotInheritable Class CutPartLayers
    Public Const CutLayer As String = "CUT"
    Public Const BendLayer As String = "BEND"
    Public Const AnnotationLayer As String = "ANNOTATION"
    Private Const Options As RegexOptions = RegexOptions.IgnoreCase Or RegexOptions.CultureInvariant
    Private Shared ReadOnly KnownCut As New Regex("^(0|cut.*|l[oõ]ige.*|laser.*|geometry|outline.*|outer.*|inner.*|interior.*|holes?|contour.*|kontuur.*|part|bolt|white)$", Options)
    Private Shared ReadOnly BendPattern As New Regex("^(bend.*|painut.*|biege.*)$", Options)
    Private Shared ReadOnly AnnotationPattern As New Regex("^(.*mark.*|engrav.*|graveer.*|märg.*)$", Options)
    Private Shared ReadOnly ExcludedPattern As New Regex("^(defpoints|.*dim.*|m[oõ][oõ]t.*|m[oõ][oõ]d.*|.*text.*|tekst.*|raam.*|piir2|frame.*|title.*|drawingsheet|otherobjecttype|template|format|hatch.*|viirutus.*|centre.*|center.*|.*tsenter.*|telg.*|abijoon.*|konstruktsioon.*)$", Options)

    Private Sub New()
    End Sub

    Public Shared Function Role(layer As String) As CutPartRole
        Dim name = If(layer, "").Trim()
        If name.Length = 0 OrElse KnownCut.IsMatch(name) Then Return CutPartRole.Cut
        If BendPattern.IsMatch(name) Then Return CutPartRole.Bend
        If AnnotationPattern.IsMatch(name) Then Return CutPartRole.Annotation
        If ExcludedPattern.IsMatch(name) Then Return CutPartRole.Excluded
        Return CutPartRole.Cut
    End Function
End Class
