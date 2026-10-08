Imports System.IO

Public NotInheritable Class DxfPreparation
    Public Shared Function Describe(filename As String) As String
        Dim counts As New Dictionary(Of String, Integer)
        Dim issues As New List(Of String)
        Dim kind As String = "", layer As String = "", handle As String = ""
        Dim reasons As New HashSet(Of String)
        Dim flush As Action = Sub()
                                  If kind = "" Then Return
                                  If Not counts.ContainsKey(kind) Then counts(kind) = 0
                                  counts(kind) += 1
                                  If reasons.Count > 0 Then issues.Add(kind & " | kiht=" & layer & " | tunnus=" & handle & " | " & String.Join("; ", reasons))
                              End Sub
        Using stream As New FileStream(filename, FileMode.Open, FileAccess.Read, FileShare.ReadWrite Or FileShare.Delete)
            Using reader As New StreamReader(stream)
                Dim entities = False, section = False
                While Not reader.EndOfStream
                    Dim code = reader.ReadLine(), value = reader.ReadLine()
                    If value Is Nothing Then Throw New InvalidDataException("DXF-i viimane kood/väärtus paar on poolik.")
                    code = code.Trim() : value = value.Trim()
                    If code = "0" AndAlso value = "SECTION" Then section = True
                    If section AndAlso code = "2" Then
                        entities = value = "ENTITIES" : section = False
                    End If
                    If code = "0" AndAlso value = "ENDSEC" AndAlso entities Then
                        flush() : kind = "" : entities = False
                    End If
                    If Not entities Then Continue While
                    If code = "0" Then
                        flush() : kind = value : layer = "" : handle = "" : reasons.Clear()
                        If Not {"LINE", "ARC", "CIRCLE", "LWPOLYLINE", "TEXT", "MTEXT"}.Contains(kind) Then reasons.Add("Eraldaja ei toeta seda objekti otse")
                    End If
                    If code = "8" Then layer = value
                    If code = "5" Then handle = value
                    Dim number As Double
                    If {"LINE", "ARC", "CIRCLE", "LWPOLYLINE"}.Contains(kind) AndAlso Double.TryParse(value, Globalization.NumberStyles.Float, Globalization.CultureInfo.InvariantCulture, number) Then
                        If code = "42" AndAlso Math.Abs(number) > 0 Then reasons.Add("Kaarega polüjoon / bulge=" & value)
                        If {"210", "220"}.Contains(code) AndAlso Math.Abs(number) > 0.000001 Then reasons.Add("Tasandi suund " & code & "=" & value)
                        If code = "230" AndAlso Math.Abs(number - 1) > 0.000001 Then reasons.Add("Tasandi suund 230=" & value)
                        If {"30", "31", "39"}.Contains(code) AndAlso Math.Abs(number) > 0.000001 Then reasons.Add("Z/paksus " & code & "=" & value)
                    End If
                End While
                flush()
            End Using
        End Using
        Return System.Text.Json.JsonSerializer.Serialize(New With {.source = filename, .objects = counts, .problems = issues}, New System.Text.Json.JsonSerializerOptions With {.WriteIndented = True})
    End Function

    Public Shared Function NeedsNormalization(filename As String) As Boolean
        If Not Path.GetExtension(filename).Equals(".dxf", StringComparison.OrdinalIgnoreCase) Then Return False
        Using stream As New FileStream(filename, FileMode.Open, FileAccess.Read, FileShare.ReadWrite Or FileShare.Delete)
            Using reader As New StreamReader(stream)
                Dim entities = False, section = False
                Dim kind As String = ""
                While Not reader.EndOfStream
                    Dim code = reader.ReadLine(), value = reader.ReadLine()
                    If value Is Nothing Then Return False
                    code = code.Trim() : value = value.Trim()
                    If code = "0" AndAlso value = "SECTION" Then section = True
                    If section AndAlso code = "2" Then
                        entities = value = "ENTITIES" : section = False
                    End If
                    If code = "0" AndAlso value = "ENDSEC" Then entities = False
                    If entities Then
                        If code = "0" Then kind = value
                        If code = "0" AndAlso Not {"LINE", "ARC", "CIRCLE", "LWPOLYLINE", "TEXT", "MTEXT"}.Contains(value) Then Return True
                        Dim bulge As Double
                        If {"LINE", "ARC", "CIRCLE", "LWPOLYLINE"}.Contains(kind) AndAlso Double.TryParse(value, Globalization.NumberStyles.Float, Globalization.CultureInfo.InvariantCulture, bulge) Then
                            If code = "42" AndAlso Math.Abs(bulge) > 0 Then Return True
                            If {"210", "220"}.Contains(code) AndAlso Math.Abs(bulge) > 0.000001 Then Return True
                            If code = "230" AndAlso Math.Abs(bulge - 1) > 0.000001 Then Return True
                        End If
                    End If
                End While
            End Using
        End Using
        Return False
    End Function

End Class
