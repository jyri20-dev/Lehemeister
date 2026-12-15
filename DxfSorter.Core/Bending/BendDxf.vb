Imports System.Globalization
Imports System.IO
Imports System.Text
Imports netDxf
Imports netDxf.Entities
Imports netDxf.Units

Namespace Bending

    ''' <summary>
    ''' Painde kontrolli DXF-i lugeja. netDxf loeb ainult R2000 (AC1015) ja uuemaid faile; R10–R14 (AC1006–AC1014)
    ''' ASCII DXF loetakse siin netDxf-i dokumendiks: LINE, ARC, CIRCLE, LWPOLYLINE ja 2D POLYLINE mudeliruumist.
    ''' </summary>
    Public Module BendDxf
        Private ReadOnly LegacyNames As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase) From {
            {"AC1006", "R10"}, {"AC1009", "R11/R12"}, {"AC1012", "R13"}, {"AC1014", "R14"}}
        Private ReadOnly TooOld As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase) From {
            "AC1.2", "AC1.40", "AC1.50", "AC2.10", "AC1001", "AC1002", "AC1003", "AC1004"}
        Private ReadOnly Ignored As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase) From {
            "TEXT", "MTEXT", "DIMENSION", "LEADER", "ATTDEF", "ATTRIB", "VIEWPORT", "SEQEND", "VERTEX"}

        ''' <summary>Loeb faili. <paramref name="strict"/>: pinnalaotus, toetamata objekt annab selge vea; muidu (külgvaade) jäetakse see vahele.</summary>
        Public Function Load(fileName As String, strict As Boolean) As DxfDocument
            Return Load(Drawing.ReadInputBytes(fileName), strict)
        End Function

        Public Function Load(bytes As Byte(), strict As Boolean) As DxfDocument
            Dim version = ReadVersion(bytes)
            If LegacyNames.ContainsKey(version) Then Return LoadLegacy(bytes, version, strict)
            If TooOld.Contains(version) Then
                Throw New InvalidDataException("DXF-i versioon " & version & " on vanem kui R10 ja painde kontroll seda ei loe. Salvesta joonis CAD-is R12, R14 või uuema DXF-ina.")
            End If
            Return DxfStructureCheck.Load(bytes)
        End Function

        ''' <summary>$ACADVER väärtus (nt AC1014) või tühi, kui seda ei leitud või fail on binaarne.</summary>
        Public Function ReadVersion(bytes As Byte()) As String
            If bytes Is Nothing OrElse bytes.Length = 0 OrElse BinaryDxf.IsBinary(bytes) Then Return ""
            Dim lines = DxfStructureCheck.SplitLines(Encoding.Latin1.GetString(bytes, 0, Math.Min(bytes.Length, 65536)))
            For i = 0 To lines.Length - 3
                Dim text = lines(i).Trim()
                If text = "ENDSEC" Then Return ""
                If text = "$ACADVER" AndAlso lines(i + 1).Trim() = "1" Then Return lines(i + 2).Trim()
            Next
            Return ""
        End Function

        ''' <summary>Kasutajale näidatav versioon, nt "R14 (AC1014)"; tühi, kui versioon puudub.</summary>
        Public Function DescribeVersion(version As String) As String
            If String.IsNullOrEmpty(version) Then Return ""
            Dim name As String = Nothing
            Return If(LegacyNames.TryGetValue(version, name), name & " (" & version & ")", version)
        End Function

        Public Function IsLegacy(version As String) As Boolean
            Return version IsNot Nothing AndAlso LegacyNames.ContainsKey(version)
        End Function

        ''' <summary>Jooniste puhastaja eelvaade vanale DXF-ile (R10–R14 või versioonita, mida netDxf ei loe): joonegeomeetria nagu külgvaates.</summary>
        Friend Function LoadLegacyPreview(bytes As Byte()) As DxfDocument
            Dim version = ReadVersion(bytes)
            Return LoadLegacy(bytes, If(IsLegacy(version), version, "AC1009"), False)
        End Function

        Private Function LoadLegacy(bytes As Byte(), version As String, strict As Boolean) As DxfDocument
            Dim label = "DXF " & LegacyNames(version)
            Dim skip = DxfStructureCheck.Utf8BomLength(bytes)
            Dim lines = DxfStructureCheck.SplitLines(Encoding.Latin1.GetString(bytes, skip, bytes.Length - skip))
            Dim count = DxfStructureCheck.UsableLineCount(lines, DxfStructureCheck.TrimmedCount(lines))
            Dim records As New List(Of List(Of (Code As Integer, Value As String)))
            For i = 0 To count - 2 Step 2
                Dim code As Integer
                If Not Integer.TryParse(lines(i).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, code) Then
                    Throw New InvalidDataException(label & ": real " & (i + 1).ToString(CultureInfo.InvariantCulture) & " peaks olema grupikood, leiti '" & Shorten(lines(i)) & "'. Fail on vigane või pooleli.")
                End If
                If code = 0 Then records.Add(New List(Of (Integer, String)))
                If records.Count > 0 Then records.Last().Add((code, lines(i + 1).Trim()))
            Next

            Dim document As New DxfDocument
            document.DrawingVariables.InsUnits = DrawingUnits.Unitless
            Dim layers As New Dictionary(Of String, Tables.Layer)(StringComparer.OrdinalIgnoreCase)
            Dim section = ""
            Dim index = 0
            While index < records.Count
                Dim record = records(index)
                index += 1
                Dim kind = record(0).Value.ToUpperInvariant()
                If kind = "SECTION" Then
                    section = Value(record, 2).ToUpperInvariant()
                    If section = "HEADER" Then ReadUnits(record, document)
                    Continue While
                End If
                If kind = "ENDSEC" Then
                    section = ""
                    Continue While
                End If
                If section = "TABLES" AndAlso kind = "LAYER" Then
                    AddLayer(record, layers, label)
                    Continue While
                End If
                If section <> "ENTITIES" Then Continue While

                ' POLYLINE-i tipud on järgmistes kirjetes kuni SEQEND-ini; loe need ka siis, kui joon jäetakse vahele.
                Dim vertices As New List(Of List(Of (Code As Integer, Value As String)))
                If kind = "POLYLINE" Then
                    While index < records.Count AndAlso records(index)(0).Value.Equals("VERTEX", StringComparison.OrdinalIgnoreCase)
                        vertices.Add(records(index))
                        index += 1
                    End While
                End If
                If Number(record, 67, label, kind, 0) = 1 OrElse Number(record, 60, label, kind, 0) = 1 Then Continue While
                If Ignored.Contains(kind) Then Continue While

                Dim layer = LayerFor(Value(record, 8), layers, label)
                If Not layer.IsVisible OrElse layer.IsFrozen Then Continue While

                Dim entity As EntityObject
                Select Case kind
                    Case "LINE"
                        Dim z = Elevation(record, label, kind)
                        entity = New Line(New Vector3(Number(record, 10, label, kind), Number(record, 20, label, kind), Number(record, 30, label, kind, z)),
                            New Vector3(Number(record, 11, label, kind), Number(record, 21, label, kind), Number(record, 31, label, kind, z))) With {.Thickness = Number(record, 39, label, kind, 0)}
                    Case "ARC"
                        entity = New Arc(New Vector3(Number(record, 10, label, kind), Number(record, 20, label, kind), Number(record, 30, label, kind, Elevation(record, label, kind))),
                            Number(record, 40, label, kind), Number(record, 50, label, kind), Number(record, 51, label, kind)) With {.Thickness = Number(record, 39, label, kind, 0)}
                    Case "CIRCLE"
                        entity = New Circle(New Vector3(Number(record, 10, label, kind), Number(record, 20, label, kind), Number(record, 30, label, kind, Elevation(record, label, kind))),
                            Number(record, 40, label, kind)) With {.Thickness = Number(record, 39, label, kind, 0)}
                    Case "LWPOLYLINE"
                        entity = LightPolyline(record, label)
                    Case "POLYLINE"
                        entity = HeavyPolyline(record, vertices, label, strict)
                        If entity Is Nothing Then Continue While
                    Case Else
                        If Not strict Then Continue While
                        Throw New InvalidDataException(label & " pinnalaotuses ei toetata objekti " & kind & ". Toetatud on LINE, ARC, CIRCLE, LWPOLYLINE ja POLYLINE." & Hint(kind))
                End Select

                Dim normal As New Vector3(Number(record, 210, label, kind, 0), Number(record, 220, label, kind, 0), Number(record, 230, label, kind, 1))
                If normal.X <> 0 OrElse normal.Y <> 0 OrElse normal.Z <= 0 Then
                    If strict Then Throw New InvalidDataException(label & " pinnalaotus peab asuma XY-tasapinnas (objekt " & kind & " on pööratud või peegeldatud). Kasuta CAD-is käsku EXPLODE või joonista objekt XY-tasapinnas.")
                    ' Külgvaade: LINE on alati maailmakoordinaatides. Ümberpööratud (−Z) kaar, ring ja polüjoon on joonise
                    ' tasapinnas; muul viisil kallutatud kõverad ei ole 2D-joonisel ja jäetakse vahele.
                    If TypeOf entity IsNot Line Then
                        If Math.Abs(normal.X) > 0.000001 OrElse Math.Abs(normal.Y) > 0.000001 OrElse normal.Z >= 0 Then Continue While
                        ' DXF hoiab kaare ja ringi keskpunkti objekti koordinaatides (−Z korral x ja z vastupidi), netDxf maailmakoordinaatides.
                        Dim curve = TryCast(entity, Arc)
                        If curve IsNot Nothing Then curve.Center = New Vector3(-curve.Center.X, curve.Center.Y, -curve.Center.Z)
                        Dim round = TryCast(entity, Circle)
                        If round IsNot Nothing Then round.Center = New Vector3(-round.Center.X, round.Center.Y, -round.Center.Z)
                        entity.Normal = New Vector3(0, 0, -1)
                    End If
                End If
                entity.Layer = layer
                Dim color = Number(record, 62, label, kind, 256)
                If color < 0 OrElse color > 256 OrElse color <> Math.Floor(color) Then
                    Throw New InvalidDataException(label & ": objekti " & kind & " värviindeks " & color.ToString(CultureInfo.InvariantCulture) & " on vigane (lubatud 0–256).")
                End If
                entity.Color = AciColor.FromCadIndex(CShort(color))
                Dim linetype = Value(record, 6)
                If linetype <> "" Then entity.Linetype = MakeLinetype(linetype)
                document.Entities.Add(entity)
            End While
            Return document
        End Function

        Private Function LightPolyline(record As List(Of (Code As Integer, Value As String)), label As String) As Polyline2D
            Const kind As String = "LWPOLYLINE"
            Dim flags = CInt(Number(record, 70, label, kind, 0))
            Dim constant = Number(record, 43, label, kind, 0)
            Dim points As New List(Of Polyline2DVertex)
            Dim current As Polyline2DVertex = Nothing
            For Each pair In record.Skip(1)
                Select Case pair.Code
                    Case 10
                        current = New Polyline2DVertex(Parse(pair.Value, label, kind, 10), 0, 0) With {.StartWidth = constant, .EndWidth = constant}
                        points.Add(current)
                    Case 20, 40, 41, 42
                        If current Is Nothing Then Throw New InvalidDataException(label & ": " & kind & " väli " & pair.Code.ToString(CultureInfo.InvariantCulture) & " on enne esimest tippu.")
                        Dim amount = Parse(pair.Value, label, kind, pair.Code)
                        Select Case pair.Code
                            Case 20 : current.Position = New Vector2(current.Position.X, amount)
                            Case 40 : current.StartWidth = amount
                            Case 41 : current.EndWidth = amount
                            Case 42 : current.Bulge = amount
                        End Select
                End Select
            Next
            If points.Count < 2 Then Throw New InvalidDataException(label & ": " & kind & " peab sisaldama vähemalt kaht tippu.")
            Return New Polyline2D(points, (flags And 1) <> 0) With {.Elevation = Number(record, 38, label, kind, 0), .Thickness = Number(record, 39, label, kind, 0)}
        End Function

        Private Function HeavyPolyline(record As List(Of (Code As Integer, Value As String)), vertices As List(Of List(Of (Code As Integer, Value As String))),
            label As String, strict As Boolean) As Polyline2D
            Const kind As String = "POLYLINE"
            Dim flags = CInt(Number(record, 70, label, kind, 0))
            If (flags And (8 Or 16 Or 64)) <> 0 Then
                If Not strict Then Return Nothing
                Throw New InvalidDataException(label & " sisaldab 3D-polüjoont või võrku (POLYLINE lipp " & flags.ToString(CultureInfo.InvariantCulture) & "). Pinnalaotus peab olema 2D-joontest.")
            End If
            Dim startWidth = Number(record, 40, label, kind, 0), endWidth = Number(record, 41, label, kind, 0)
            Dim points As New List(Of Polyline2DVertex)
            For Each vertex In vertices
                ' Lipp 16: kõverdatud polüjoone raami kontrollpunkt, mida joonisel ei kuvata.
                If (CInt(Number(vertex, 70, label, "VERTEX", 0)) And 16) <> 0 Then Continue For
                points.Add(New Polyline2DVertex(Number(vertex, 10, label, "VERTEX"), Number(vertex, 20, label, "VERTEX"), Number(vertex, 42, label, "VERTEX", 0)) With {
                    .StartWidth = Number(vertex, 40, label, "VERTEX", startWidth), .EndWidth = Number(vertex, 41, label, "VERTEX", endWidth)})
            Next
            If points.Count < 2 Then
                If Not strict Then Return Nothing
                Throw New InvalidDataException(label & ": POLYLINE peab sisaldama vähemalt kaht VERTEX-tippu.")
            End If
            Return New Polyline2D(points, (flags And 1) <> 0) With {.Elevation = Number(record, 30, label, kind, Elevation(record, label, kind)), .Thickness = Number(record, 39, label, kind, 0)}
        End Function

        Private Sub ReadUnits(header As List(Of (Code As Integer, Value As String)), document As DxfDocument)
            For i = 0 To header.Count - 2
                If header(i).Code <> 9 OrElse header(i).Value <> "$INSUNITS" OrElse header(i + 1).Code <> 70 Then Continue For
                Dim units As Integer
                If Integer.TryParse(header(i + 1).Value, NumberStyles.Integer, CultureInfo.InvariantCulture, units) AndAlso [Enum].IsDefined(GetType(DrawingUnits), units) Then
                    document.DrawingVariables.InsUnits = CType(units, DrawingUnits)
                End If
                Return
            Next
        End Sub

        Private Sub AddLayer(record As List(Of (Code As Integer, Value As String)), layers As Dictionary(Of String, Tables.Layer), label As String)
            Dim name = Value(record, 2), aci = Number(record, 62, label, "LAYER", 7), flags = CInt(Number(record, 70, label, "LAYER", 0))
            If name = "" Then Throw New InvalidDataException(label & ": kihitabelis on nimeta kiht.")
            If layers.ContainsKey(name) Then Throw New InvalidDataException(label & ": kiht '" & name & "' on kihitabelis kaks korda.")
            ' Mõni CAM-programm kirjutab kihi värviks 0 (ByBlock); AutoCAD loeb selle valgeks/mustaks (7). 15.12.2026: 3 päris R12 joonist.
            If aci = 0 Then aci = 7
            If Math.Abs(aci) < 1 OrElse Math.Abs(aci) > 255 Then
                Throw New InvalidDataException(label & ": kihi '" & name & "' värv " & aci.ToString(CultureInfo.InvariantCulture) & " on vigane (lubatud 1–255).")
            End If
            Dim layer = NewLayer(name, label)
            layer.Color = AciColor.FromCadIndex(CShort(Math.Abs(aci)))
            layer.IsVisible = aci > 0
            layer.IsFrozen = (flags And 1) <> 0
            Dim linetype = Value(record, 6)
            If linetype <> "" Then layer.Linetype = MakeLinetype(linetype)
            layers.Add(name, layer)
        End Sub

        ' Vanad DXF-id võivad viidata kihile, mida kihitabelis pole (või tabelit pole üldse); AutoCAD loob siis valge kihi.
        Private Function LayerFor(name As String, layers As Dictionary(Of String, Tables.Layer), label As String) As Tables.Layer
            If name = "" Then name = "0"
            Dim layer As Tables.Layer = Nothing
            If Not layers.TryGetValue(name, layer) Then
                layer = NewLayer(name, label)
                layers.Add(name, layer)
            End If
            Return layer
        End Function

        Private Function NewLayer(name As String, label As String) As Tables.Layer
            Try
                Return New Tables.Layer(name)
            Catch ex As ArgumentException
                Throw New InvalidDataException(label & ": kihi nimi '" & name & "' sisaldab märke, mida ei saa lugeda. Nimeta kiht CAD-is ümber.", ex)
            End Try
        End Function

        Private Function MakeLinetype(name As String) As Tables.Linetype
            If name.Equals("BYLAYER", StringComparison.OrdinalIgnoreCase) Then Return Tables.Linetype.ByLayer
            If name.Equals("BYBLOCK", StringComparison.OrdinalIgnoreCase) Then Return Tables.Linetype.ByBlock
            If name.Equals("CONTINUOUS", StringComparison.OrdinalIgnoreCase) Then Return Tables.Linetype.Continuous
            Try
                Return New Tables.Linetype(name)
            Catch ex As ArgumentException
                Return Tables.Linetype.Continuous
            End Try
        End Function

        Private Function Hint(kind As String) As String
            Select Case kind
                Case "INSERT" : Return " Plokk tuleb CAD-is lahti võtta (EXPLODE)."
                Case "SPLINE", "ELLIPSE" : Return " Teisenda kõver CAD-is kaarteks või polüjooneks."
                Case "SOLID", "TRACE", "HATCH", "3DFACE", "POINT" : Return " Eemalda see objekt pinnalaotusest."
                Case Else : Return ""
            End Select
        End Function

        ' R10 hoiab Z-i sageli eraldi kõrgusväljal 38.
        Private Function Elevation(record As List(Of (Code As Integer, Value As String)), label As String, kind As String) As Double
            Return Number(record, 38, label, kind, 0)
        End Function

        Private Function Value(record As List(Of (Code As Integer, Value As String)), code As Integer) As String
            Return If(record.FirstOrDefault(Function(pair) pair.Code = code).Value, "")
        End Function

        Private Function Number(record As List(Of (Code As Integer, Value As String)), code As Integer, label As String, kind As String, Optional fallback As Double = Double.NaN) As Double
            Dim text = Value(record, code)
            If text = "" Then
                If Not Double.IsNaN(fallback) Then Return fallback
                Throw New InvalidDataException(label & ": objektil " & kind & " puudub kohustuslik väli " & code.ToString(CultureInfo.InvariantCulture) & ".")
            End If
            Return Parse(text, label, kind, code)
        End Function

        Private Function Parse(text As String, label As String, kind As String, code As Integer) As Double
            Dim result As Double
            If Not Double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, result) OrElse Not Double.IsFinite(result) Then
                Throw New InvalidDataException(label & ": objekti " & kind & " väli " & code.ToString(CultureInfo.InvariantCulture) & " ei ole arv ('" & Shorten(text) & "').")
            End If
            Return result
        End Function

        Private Function Shorten(text As String) As String
            Dim trimmed = text.Trim()
            Return If(trimmed.Length > 40, trimmed.Substring(0, 40) & "…", trimmed)
        End Function
    End Module

End Namespace
