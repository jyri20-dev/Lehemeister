Imports System.IO
Imports DxfSorter.Bending
Imports DxfSorter.Import

' Avamisel valitakse materjal joonise PDF-ist (kasutaja otsus 08.12.2026): STEP-i, DXF-i ja DWG-i kõrval sama nimega PDF, PDF-i puhul fail ise.
' Valitakse ainult siis, kui tähis on üheselt tuntud ja tabelis on see paksus; muidu jääb valik samaks ja kasutaja näeb põhjust.
Partial Friend Class BendCheckForm

    ''' <summary>Valib materjali joonise PDF-i järgi. Tagastab märkuse kasutajale ("" kui PDF-i või tähist ei leitud).</summary>
    Private Function AutoSelectMaterial(fileName As String, thicknessMm As Double, Optional materialToken As String = Nothing) As String
        If bystronic Is Nothing Then Return ""
        Dim pdf = DrawingMaterial.CompanionPdf(fileName)
        If pdf Is Nothing Then Return ""
        Dim pdfText = materialToken
        If pdfText Is Nothing Then
            Try
                pdfText = PdfImporter.PlainText(pdf)
            Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
                Diagnostics.EventInfo("Painde kontroll: joonise materjali ei saanud lugeda", ex.Message, pdf)
                Return ""
            End Try
        End If
        Dim match = DrawingMaterial.Recognize(pdfText, bystronic, thicknessMm)
        If match Is Nothing Then Return ""
        Dim message As String
        If match.Name = "" Then
            message = match.Note
        Else
            Dim material = bystronic.Material(match.Name)
            Dim current = SelectedMaterial()
            If current IsNot Nothing AndAlso String.Equals(current.Name, material.Name, StringComparison.OrdinalIgnoreCase) Then
                message = "Materjal joonise järgi: " & match.Token & " → " & material.Name & "."
            Else
                materialBox.SelectedItem = material
                message = "Materjal valiti joonise järgi: " & match.Token & " → " & material.Name &
                    If(current Is Nothing, "", " (oli " & current.Name & ")") & "."
            End If
            If Not Path.GetExtension(fileName).Equals(".pdf", StringComparison.OrdinalIgnoreCase) Then message &= " Allikas: " & Path.GetFileName(pdf) & "."
        End If
        Diagnostics.EventInfo("Painde kontroll: materjal joonisest", message, pdf)
        Return message
    End Function
End Class
