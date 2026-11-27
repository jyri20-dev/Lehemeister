Imports System.IO

Public NotInheritable Class DxfPreparation
    ' Mõõdud ja viited ei ole lõikegeomeetria: CAD-ettevalmistus (cad_worker.py normalize) jätab need välja,
    ' seega ainult nende pärast ettevalmistust ei avata. Eraldaja jätab need vahele hoiatusega (1.0.5 J5),
    ' puhastaja eemaldab need valikuga "Eemalda mõõdud", kontuuride parandaja jätab need vahele.
    Friend Shared ReadOnly AnnotationKinds As String() = {"DIMENSION", "ARC_DIMENSION", "LARGE_RADIAL_DIMENSION", "LEADER", "MULTILEADER", "MLEADER", "TOLERANCE"}

    ' Same snapshot as the part reader: a CAD-open file stays readable and a
    ' locked file reports "Sulge joonis …" instead of a bare sharing error.
    ' Binaarne DXF teisendatakse ASCII-ks nagu eraldajas (BinaryDxf): tekstina loetuna andis see peaaknas vale veakirje
    ' ("kood/väärtus paar on poolik") ja INSERT/SPLINE jäi märkamata. Kärbitud binaarfail annab eraldajaga sama teate.
    Private Shared Function ReadAsAscii(filename As String) As Byte()
        Dim bytes = Drawing.ReadInputBytes(filename)
        If BinaryDxf.IsBinary(bytes) Then bytes = BinaryDxf.ToAscii(bytes)
        DxfStructureCheck.Verify(bytes)
        Return bytes
    End Function
    Public Shared Function Describe(filename As String) As String
        Dim counts As New Dictionary(Of String, Integer)
        Dim issues As New List(Of String)
        Dim kind As String = "", layer As String = "", handle As String = ""
        Dim paper = False
        Dim reasons As New HashSet(Of String)
        Dim flush As Action = Sub()
                                  If kind = "" Then Return
                                  If Not counts.ContainsKey(kind) Then counts(kind) = 0
                                  counts(kind) += 1
                                  If reasons.Count > 0 AndAlso Not paper Then issues.Add(kind & " | kiht=" & layer & " | tunnus=" & handle & " | " & String.Join("; ", reasons))
                              End Sub
        Dim bytes = ReadAsAscii(filename)
        Using stream As New MemoryStream(bytes, False)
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
                        flush() : kind = value : layer = "" : handle = "" : paper = False : reasons.Clear()
                        If Not {"LINE", "ARC", "CIRCLE", "LWPOLYLINE", "TEXT", "MTEXT"}.Contains(kind) Then reasons.Add("Eraldaja ei toeta seda objekti otse")
                    End If
                    If code = "67" AndAlso value = "1" Then paper = True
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
        Dim bytes = ReadAsAscii(filename)
        Using stream As New MemoryStream(bytes, False)
            Using reader As New StreamReader(stream)
                Dim entities = False, section = False, paper = False, needs = False
                Dim kind As String = ""
                While Not reader.EndOfStream
                    Dim code = reader.ReadLine(), value = reader.ReadLine()
                    If value Is Nothing Then Return False
                    code = code.Trim() : value = value.Trim()
                    If code = "0" AndAlso value = "SECTION" Then section = True
                    If section AndAlso code = "2" Then
                        entities = value = "ENTITIES" : section = False
                    End If
                    If Not entities Then Continue While
                    If code = "0" Then
                        If needs AndAlso Not paper Then Return True
                        kind = value : paper = False : needs = False
                        If value = "ENDSEC" Then
                            entities = False : kind = "" : Continue While
                        End If
                        needs = Not {"LINE", "ARC", "CIRCLE", "LWPOLYLINE", "TEXT", "MTEXT"}.Contains(kind) AndAlso Not AnnotationKinds.Contains(kind)
                    End If
                    If code = "67" AndAlso value = "1" Then paper = True
                    ' Mõõdu anonüümse ploki (*D…) viide on samuti mõõt.
                    If kind = "INSERT" AndAlso code = "2" AndAlso value.StartsWith("*D", StringComparison.OrdinalIgnoreCase) Then needs = False
                    Dim number As Double
                    If {"LINE", "ARC", "CIRCLE", "LWPOLYLINE"}.Contains(kind) AndAlso Double.TryParse(value, Globalization.NumberStyles.Float, Globalization.CultureInfo.InvariantCulture, number) Then
                        If code = "42" AndAlso Math.Abs(number) > 0 Then needs = True
                        If {"210", "220"}.Contains(code) AndAlso Math.Abs(number) > 0.000001 Then needs = True
                        If code = "230" AndAlso Math.Abs(number - 1) > 0.000001 Then needs = True
                    End If
                End While
                Return needs AndAlso Not paper
            End Using
        End Using
    End Function

    ' Detaili olekud, mida CAD-ettevalmistus (plokkide lahtivõtmine, kõverate lähendamine, tasandi pööramine) võib muuta: toetamata
    ' objekt detaili kastis, lahtris või kontuurina, asukohata toetamata objekt ning puuduv kontuur, lahtri raam või lõikekiht (need
    ' võivad olla SPLINE-na või plokis). Nime, koguse, paksuse, mitme sildi, ebaselge seose ega kattuva kontuuri olekut ettevalmistus ei
    ' muuda, seepärast neid sinna ei saadeta.
    Private Shared ReadOnly PreparationStatuses As String() = {
        "Detaili kastis on toetamata objekt", "Detaili kontuur on toetamata objekt", "Joonisel on toetamata objekt", "Infoteksti ümber ei leitud kontuuri",
        "Lahtris on toetamata objekt", "Lõikekihil on toetamata kontuur", "Lahtris on kaldtasandi kontuur", "Positsiooni lahtris puudub lõikekontuur",
        "Positsiooni ümber ei leitud tabelilahtri raami", "Lõikekontuuride kihti ei saanud üheselt tuvastada"}

    ' NeedsNormalization mirrors the PART_NAME reader's object check. A position
    ' table is read from its cutting layer only (bulged contours included), so its
    ' dimensions, blocks and splines elsewhere need no CAD engine. Prepare only a
    ' drawing the reader cannot fully use; lock errors still reach the caller.
    Public Shared Function NeedsPreparationForExtraction(filename As String) As Boolean
        If Not NeedsNormalization(filename) Then Return False
        Try
            Dim drawing As New Drawing(filename)
            ' Sildita joonis ilma ühegi detailita (nt ainult INSERT-plokid või SPLINE-id): ettevalmistus (plokid lahti, kõverad lõikudeks) võib detailid leida.
            If drawing.Parts.Count = 0 Then Return True
            Return drawing.Parts.Any(Function(p) PreparationStatuses.Any(Function(status) p.Status.StartsWith(status, StringComparison.Ordinal)))
        Catch ex As Exception When TypeOf ex IsNot IOException
            Return True
        End Try
    End Function
End Class
