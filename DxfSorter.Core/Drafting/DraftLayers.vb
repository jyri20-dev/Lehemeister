' 1.37.0: mis joonise element on: lõikekontuur, paindejoon või märkus (telg, mõõt). Pinnalaotuses lõpevad paindejooned kontuuri nurkades;
' nurga ja kontuuri käsud ühendavad ainult sama liiki elemente.
Namespace Drafting

    Public Module DraftLayers
        Public Const Contour As Integer = 0
        Public Const Bend As Integer = 1
        Public Const Note As Integer = 2

        ''' <summary>Liik kihi nime järgi (samad kihid, mida Painutus ja laseri fail paindejoonteks loevad).</summary>
        Public Function KindOf(layerName As String) As Integer
            If String.IsNullOrEmpty(layerName) Then Return Contour
            If Bending.FlatBlank.IsBendLineLayer(layerName) OrElse layerName.Equals(LaserReady.BendLayer, StringComparison.OrdinalIgnoreCase) Then Return Bend
            If Bending.FlatBlank.IsAnnotationLayer(layerName) Then Return Note
            Return Contour
        End Function
    End Module
End Namespace
