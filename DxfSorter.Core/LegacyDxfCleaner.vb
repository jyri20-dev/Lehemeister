Imports System.Globalization
Imports System.IO
Imports System.Text

' Jooniste puhastaja vanale ASCII DXF-ile (kasutaja 15.12.2026, 1.12.30): R10–R14 (AC1006–AC1014) ja versioonita DXF (CAM-/laseriprogrammide
' eksport), mida netDxf ei loe. 76 päris joonisest 12 olid sellised ja puhastaja keeldus. Siin puhastatakse teksti tasemel: ENTITIES-sektsioonist
' jäetakse välja ainult valitud objektide terved kirjed (tekst, mõõt/viide, täide, kiht, nullpikkusega sirge, täpne duplikaat, OLE). Kõik muu
' (päis, tabelid, plokid, tundmatud objektid, reavahetused, versioon) jääb baidiliselt samaks, nii et lõikeprogramm saab sama vormingu.
' Paberiruumi (67=1) objekte ei puudutata. Eelvaade: BendDxf.LoadLegacyPreview. Kontroll: CleaningRegression.LegacyDxf (sünteetiline R12).
Friend Module LegacyDxfCleaner
    Private ReadOnly TextKinds As String() = {"TEXT", "MTEXT", "ATTDEF"}
    Private ReadOnly DimensionKinds As String() = {"DIMENSION", "LEADER", "TOLERANCE", "MULTILEADER", "MLEADER", "ARC_DIMENSION"}
    Private ReadOnly DuplicateKinds As String() = {"LINE", "ARC", "CIRCLE", "LWPOLYLINE", "POLYLINE", "POINT"}

    Private Class Record
        Public Start As Integer
        Public Finish As Integer
        Public Kind As String
        Public Pairs As New List(Of (Code As Integer, Value As String))
    End Class

    ''' <summary>Kas fail on vana või versioonita ASCII DXF (puhastatakse siin, mitte netDxf-iga).</summary>
    Public Function Applies(bytes As Byte()) As Boolean
        If bytes Is Nothing OrElse bytes.Length = 0 OrElse BinaryDxf.IsBinary(bytes) Then Return False
        Dim version = Bending.BendDxf.ReadVersion(bytes)
        Return version = "" OrElse Bending.BendDxf.IsLegacy(version)
    End Function

    Public Function Clean(filename As String, bytes As Byte(), options As CleaningOptions, sourceHash As String) As CleaningPlan
        Dim version = Bending.BendDxf.ReadVersion(bytes)
        Dim skip = DxfStructureCheck.Utf8BomLength(bytes)
        Dim text = Encoding.Latin1.GetString(bytes, skip, bytes.Length - skip)
        Dim lines = text.Split(ChrW(10))
        Dim records = ReadEntities(lines)
        If records Is Nothing Then Throw New InvalidDataException("Vanas DXF-is ei leitud ENTITIES-sektsiooni.")
        Dim reasons As New Dictionary(Of String, Integer) From {{"Kiht", 0}, {"Joonetüüp", 0}, {"Tekst", 0}, {"Mõõdud", 0}, {"Täited", 0}, {"Duplikaadid", 0}, {"Nullpikkus", 0}, {"Muud", 0}, {"Vormistus", 0}}
        Dim layerTypes = LayerLinetypes(lines)
        Dim linetypes = records.Select(Function(r) LinetypeOf(r, layerTypes)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(Function(n) n, StringComparer.OrdinalIgnoreCase).ToList()
        Dim layers = records.Select(Function(r) LayerOf(r)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(Function(n) n, StringComparer.OrdinalIgnoreCase).ToList()
        Dim seen As New HashSet(Of String)(StringComparer.Ordinal)
        Dim drop As New HashSet(Of Record)
        For Each record In records
            Dim reason = ReasonFor(record, options, seen)
            If reason Is Nothing AndAlso options.ExcludedLinetypes.Count > 0 AndAlso Not HasValue(record, 67, "1") AndAlso options.ExcludedLinetypes.Contains(LinetypeOf(record, layerTypes)) Then reason = "Joonetüüp"
            If reason IsNot Nothing Then
                drop.Add(record)
                reasons(reason) += 1
            End If
        Next
        Dim output As New StringBuilder(text.Length)
        Dim dropped = drop.OrderBy(Function(r) r.Start).ToList(), cursor = 0
        For Each record In dropped
            For i = cursor To record.Start - 1 : output.Append(lines(i)).Append(ChrW(10)) : Next
            cursor = record.Finish
        Next
        For i = cursor To lines.Length - 1
            output.Append(lines(i))
            If i < lines.Length - 1 Then output.Append(ChrW(10))
        Next
        Dim result = Encoding.Latin1.GetBytes(output.ToString())
        If skip > 0 Then result = bytes.Take(skip).Concat(result).ToArray()
        Dim kept = records.Count - drop.Count
        ' Kontroll: väljund loetakse uuesti ja objektide arv peab klappima.
        Dim reread = ReadEntities(Encoding.Latin1.GetString(result, skip, result.Length - skip).Split(ChrW(10)))
        If reread Is Nothing OrElse reread.Count <> kept Then Throw New InvalidDataException("Vana DXF-i puhastatud koopia objektide arv ei klapi.")
        Dim notes As New List(Of String) From {
            "Vana DXF (" & If(version = "", "versioonita", Bending.BendDxf.DescribeVersion(version)) & ") puhastati teksti tasemel: versioon ja vorming jäävad samaks, eemaldati ainult valitud objektid."}
        If records.Any(Function(r) r.Kind = "INSERT") Then notes.Add("Plokkide sisu säilitatakse; teksti ja mõõtude valikud puudutavad mudeliruumi iseseisvaid objekte.")
        If kept = 0 Then notes.Add("Kõik mudeliruumi objektid eemaldataks. Salvestamine on keelatud.")
        If options.Purge Then notes.Add("Kasutamata kihte ja plokke vanast DXF-ist ei eemaldatud: tabelid ja plokid jäävad baidiliselt samaks.")
        Return New CleaningPlan(filename, result, records.Count, kept, reasons, layers, notes, sourceHash, legacy:=True, linetypeNames:=linetypes)
    End Function

    ' TABLES-sektsiooni LAYER-kirjed: kihi nimi → joonetüüp (objekt ilma koodita 6 on ByLayer).
    Private Function LayerLinetypes(lines As String()) As Dictionary(Of String, String)
        Dim result As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
        Dim count = lines.Length - (lines.Length Mod 2)
        Dim inTable = False, name As String = Nothing
        For i = 0 To count - 2 Step 2
            Dim code = lines(i).Trim(), value = lines(i + 1).Trim()
            If code = "0" Then
                name = Nothing
                If value = "TABLE" Then
                    inTable = i + 3 < count AndAlso lines(i + 2).Trim() = "2" AndAlso lines(i + 3).Trim().Equals("LAYER", StringComparison.OrdinalIgnoreCase)
                ElseIf value = "ENDTAB" Then
                    inTable = False
                ElseIf value = "ENDSEC" AndAlso result.Count > 0 Then
                    Exit For
                End If
            ElseIf inTable AndAlso code = "2" Then
                name = value
            ElseIf inTable AndAlso code = "6" AndAlso name IsNot Nothing AndAlso Not name.Equals("LAYER", StringComparison.OrdinalIgnoreCase) Then
                result(name) = value
            End If
        Next
        Return result
    End Function

    Private Function LinetypeOf(record As Record, layerTypes As Dictionary(Of String, String)) As String
        Dim own As String = Nothing
        For Each pair In record.Pairs
            If pair.Code = 6 Then own = pair.Value : Exit For
        Next
        If own Is Nothing OrElse own.Equals("BYLAYER", StringComparison.OrdinalIgnoreCase) Then
            Dim fromLayer As String = Nothing
            Return If(layerTypes.TryGetValue(LayerOf(record), fromLayer), fromLayer, "CONTINUOUS")
        End If
        Return own
    End Function

    ' ENTITIES-sektsiooni kirjed (POLYLINE koos VERTEX-ite ja SEQEND-iga, INSERT koos ATTRIB-ide ja SEQEND-iga); Nothing, kui sektsiooni pole.
    Private Function ReadEntities(lines As String()) As List(Of Record)
        Dim count = lines.Length - (lines.Length Mod 2)
        Dim inEntities = False, found = False
        Dim records As New List(Of Record)
        Dim current As Record = Nothing
        For i = 0 To count - 2 Step 2
            Dim code As Integer
            If Not Integer.TryParse(lines(i).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, code) Then
                If inEntities Then Throw New InvalidDataException("Vana DXF: real " & (i + 1).ToString(CultureInfo.InvariantCulture) & " peaks olema grupikood. Fail on vigane või pooleli.")
                Continue For
            End If
            Dim value = lines(i + 1).Trim()
            If code = 2 AndAlso i >= 2 AndAlso lines(i - 1).Trim() = "SECTION" AndAlso value.Equals("ENTITIES", StringComparison.OrdinalIgnoreCase) Then
                inEntities = True : found = True : Continue For
            End If
            If Not inEntities Then Continue For
            If code = 0 Then
                Dim kind = value.ToUpperInvariant()
                If kind = "ENDSEC" OrElse kind = "EOF" Then
                    If current IsNot Nothing Then current.Finish = i
                    current = Nothing : inEntities = False : Continue For
                End If
                If (kind = "VERTEX" OrElse kind = "SEQEND" OrElse kind = "ATTRIB") AndAlso current IsNot Nothing AndAlso (current.Kind = "POLYLINE" OrElse current.Kind = "INSERT") Then
                    current.Pairs.Add((code, kind))
                    Continue For
                End If
                If current IsNot Nothing Then current.Finish = i
                current = New Record With {.Start = i, .Kind = kind}
                records.Add(current)
                Continue For
            End If
            If current IsNot Nothing Then current.Pairs.Add((code, value))
        Next
        If current IsNot Nothing Then current.Finish = count
        Return If(found, records, Nothing)
    End Function

    Private Function LayerOf(record As Record) As String
        For Each pair In record.Pairs
            If pair.Code = 8 Then Return pair.Value
        Next
        Return "0"
    End Function

    Private Function HasValue(record As Record, code As Integer, value As String) As Boolean
        Return record.Pairs.Any(Function(p) p.Code = code AndAlso p.Value = value)
    End Function

    Private Function ReasonFor(record As Record, options As CleaningOptions, seen As HashSet(Of String)) As String
        If HasValue(record, 67, "1") Then Return Nothing
        If options.ExcludedLayers.Contains(LayerOf(record)) Then Return "Kiht"
        If options.RemoveText AndAlso TextKinds.Contains(record.Kind) Then Return "Tekst"
        If options.RemoveDimensions AndAlso DimensionKinds.Contains(record.Kind) Then Return "Mõõdud"
        If options.RemoveHatches AndAlso record.Kind = "HATCH" Then Return "Täited"
        If record.Kind = "OLE2FRAME" Then Return "Muud"
        Dim linked = record.Pairs.Any(Function(p) p.Code = 102 OrElse p.Code = 1001)
        If options.RemoveZeroLengthLines AndAlso record.Kind = "LINE" AndAlso Not linked AndAlso
            Coordinate(record, 10) = Coordinate(record, 11) AndAlso Coordinate(record, 20) = Coordinate(record, 21) AndAlso Coordinate(record, 30) = Coordinate(record, 31) AndAlso
            Coordinate(record, 39) = 0 Then Return "Nullpikkus"
        If options.RemoveDuplicates AndAlso Not linked AndAlso DuplicateKinds.Contains(record.Kind) Then
            If Not seen.Add(DuplicateKey(record)) Then Return "Duplikaadid"
        End If
        Return Nothing
    End Function

    Private Function Coordinate(record As Record, code As Integer) As Double
        For Each pair In record.Pairs
            Dim value As Double
            If pair.Code = code AndAlso Double.TryParse(pair.Value, NumberStyles.Float, CultureInfo.InvariantCulture, value) Then Return value
        Next
        Return 0
    End Function

    ' Täpne võti: kõik grupid peale tunnuse (5) ja omaniku (330); sirgel otspunktid järjestatult (sama sirge vastassuunas on duplikaat).
    Private Function DuplicateKey(record As Record) As String
        Dim pairs = record.Pairs.Where(Function(p) p.Code <> 5 AndAlso p.Code <> 330)
        If record.Kind = "LINE" Then
            Dim ends = {Coordinate(record, 10).ToString("R", CultureInfo.InvariantCulture) & "," & Coordinate(record, 20).ToString("R", CultureInfo.InvariantCulture) & "," & Coordinate(record, 30).ToString("R", CultureInfo.InvariantCulture),
                        Coordinate(record, 11).ToString("R", CultureInfo.InvariantCulture) & "," & Coordinate(record, 21).ToString("R", CultureInfo.InvariantCulture) & "," & Coordinate(record, 31).ToString("R", CultureInfo.InvariantCulture)}
            Array.Sort(ends, StringComparer.Ordinal)
            pairs = pairs.Where(Function(p) Not {10, 20, 30, 11, 21, 31}.Contains(p.Code))
            Return "LINE|" & String.Join("|", ends) & "|" & String.Join("|", pairs.Select(Function(p) p.Code.ToString(CultureInfo.InvariantCulture) & "=" & p.Value.ToUpperInvariant()))
        End If
        Return record.Kind & "|" & String.Join("|", pairs.Select(Function(p) p.Code.ToString(CultureInfo.InvariantCulture) & "=" & p.Value.ToUpperInvariant()))
    End Function
End Module
