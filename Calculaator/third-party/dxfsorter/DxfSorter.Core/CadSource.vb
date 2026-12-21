Imports System.IO
Imports System.Text

' Eksport kloonib detaili objektid algjoonise netDxf-i dokumendist. netDxf ei oska mõnda CAD-i objekti lugeda
' (nt SPLINE ainult sobituspunktidega, HATCH-i splainiserv, DWG-st tehtud DXF-i erikujulised objektid) ja annab siis
' erindi, kuigi need objektid ei lähe väljundisse: eksporditakse ainult LINE, ARC, CIRCLE, LWPOLYLINE ja infotekst.
' Seepärast proovitakse ebaõnnestumise korral uuesti kitsendatud lähtefailiga, kus on alles ainult need objektitüübid ja paigutuste (LAYOUT)
' objektid on välja jäetud (netDxf teeb vaikepaigutuse ise; eksport kasutab ainult mudeliruumi objekte).
Public Partial Class Drawing
    Private Shared ReadOnly ExportableKinds As String() = {"LINE", "ARC", "CIRCLE", "LWPOLYLINE", "TEXT", "MTEXT", "BLOCK", "ENDBLK"}

    Private Shared Function TryLoadNetDxf(bytes As Byte()) As netDxf.DxfDocument
        Try
            Using source As New MemoryStream(bytes, False)
                Return netDxf.DxfDocument.Load(source)
            End Using
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            ' netDxf annab vigase või tundmatu sisu korral mitmesuguseid erindeid (NullReference, InvalidCast jt).
            Return Nothing
        End Try
    End Function

    ' BLOCKS ja ENTITIES sektsioonist jäävad alles ainult eksporditavad objektitüübid ja plokkide BLOCK/ENDBLK, OBJECTS sektsioonist jäävad
    ' ära LAYOUT objektid; ülejäänud sektsioonid jäävad samaks. Baidid säilivad (Latin1), reavahetus on LF.
    Private Shared Function NarrowCadSource(bytes As Byte()) As Byte()
        Dim lines = Encoding.Latin1.GetString(bytes).Replace(vbCrLf, vbLf).Replace(vbCr, vbLf).Split(ChrW(10))
        Dim result As New List(Of String)(lines.Length)
        Dim section = "", keep = True, sectionName = False
        For i = 0 To lines.Length - 2 Step 2
            Dim code = lines(i).Trim()
            Dim value = lines(i + 1).Trim()
            If code = "0" Then
                If value = "SECTION" Then
                    keep = True : sectionName = True
                ElseIf value = "ENDSEC" OrElse value = "EOF" Then
                    keep = True : section = ""
                Else
                    If section = "OBJECTS" Then
                        keep = value <> "LAYOUT"
                    Else
                        keep = Not (section = "BLOCKS" OrElse section = "ENTITIES") OrElse Array.IndexOf(ExportableKinds, value) >= 0
                    End If
                End If
            ElseIf sectionName AndAlso code = "2" Then
                section = value.ToUpperInvariant() : sectionName = False
            End If
            If keep Then
                result.Add(lines(i))
                result.Add(lines(i + 1))
            End If
        Next
        Return Encoding.Latin1.GetBytes(String.Join(vbLf, result) & vbLf)
    End Function
End Class
