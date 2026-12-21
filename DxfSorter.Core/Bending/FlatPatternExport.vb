Imports System.Globalization
Imports System.IO
Imports netDxf
Imports netDxf.Entities
Imports netDxf.Tables

Namespace Bending

    ' Pinnalaotuse DXF: ristkülik pinnalaotus × detaili laius kihil "0" (4 LINE-i), painde jooned kihil "BEND" (kollane). Millimeetrid.
    ' Olemasolevat faili üle ei kirjutata.
    Public Module FlatPatternExport
        Public Const BendLayer As String = "BEND"

        Public Function FileNameFor(baseName As String, thickness As Double, flatLength As Double) As String
            Dim clean = Drawing.CleanName(If(String.IsNullOrWhiteSpace(baseName), "painutus", baseName.Trim()))
            If OutputNaming.KeepOriginalName Then Return clean & ".dxf"
            Return clean & "_" & thickness.ToString("0.##", CultureInfo.InvariantCulture) & "mm_L" & flatLength.ToString("0.##", CultureInfo.InvariantCulture) & ".dxf"
        End Function

        Public Function Export(result As FlatResult, partWidth As Double, folder As String, baseName As String, thickness As Double, Optional includeMarkings As Boolean = True) As String
            If result Is Nothing OrElse Not (result.FlatLength > 0) Then Throw New ArgumentException("Pinnalaotus puudub.")
            If Not (partWidth > 0) Then Throw New ArgumentException("Detaili laius peab olema positiivne.")
            Directory.CreateDirectory(folder)
            Dim target = System.IO.Path.Combine(folder, FileNameFor(baseName, thickness, result.FlatLength))
            If File.Exists(target) Then Throw New IOException("Fail on juba olemas: " & target)
            Dim document As New DxfDocument(Header.DxfVersion.AutoCad2000)
            document.DrawingVariables.InsUnits = Units.DrawingUnits.Millimeters
            Dim bend As New Layer(BendLayer) With {.Color = AciColor.Yellow}
            document.Layers.Add(bend)
            Dim l = result.FlatLength
            For Each edge In New Vector2()() {New Vector2() {New Vector2(0, 0), New Vector2(l, 0)}, New Vector2() {New Vector2(l, 0), New Vector2(l, partWidth)},
                                              New Vector2() {New Vector2(l, partWidth), New Vector2(0, partWidth)}, New Vector2() {New Vector2(0, partWidth), New Vector2(0, 0)}}
                document.Entities.Add(New Line(edge(0), edge(1)))
            Next
            Dim markings = If(includeMarkings, result.BendLines, Array.Empty(Of Double)())
            For Each x In markings
                document.Entities.Add(New Line(New Vector2(x, 0), New Vector2(x, partWidth)) With {.Layer = bend})
            Next
            Using stream As New FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None)
                If Not document.Save(stream) Then Throw New IOException("DXF-i kirjutamine ebaõnnestus: " & target)
            End Using
            Dim reopened = DxfDocument.Load(target)
            If reopened Is Nothing OrElse reopened.Entities.Lines.Count() <> 4 + markings.Length Then
                File.Delete(target)
                Throw New IOException("Kirjutatud DXF-i kontroll ebaõnnestus: " & target)
            End If
            Return target
        End Function
    End Module
End Namespace
