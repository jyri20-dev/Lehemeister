Imports System.Globalization
Imports System.IO
Imports System.Text
Imports netDxf
Imports netDxf.Entities

' 1.13.46 (kasutaja 21.12.2026: "et jooniseid avaks mis tahes programmiga tehtud"): IGES-fail (.igs, .iges) 2D-joonisena.
' Mõni CAD ekspordib lahtilaotuse IGES-ina. Loetakse joonelised objektid ja teisendatakse DXF-iks, mida puhastaja ja
' partiikontroll edasi töötlevad (puhastatud DXF läheb Painutusse ja Laserile nagu tavaline DXF).
' Loetakse: 100 ring/kaar, 102 liitkõver (selle osad on eraldi kirjetena), 106 polüjoon (vormid 11, 12, 63), 110 sirge,
' 124 teisendus, 126 B-splain (punktideks, kõõlu viga ≤ 0,01 mm). Tasapinnad ja 3D-pinnad (128, 143, 144 …) ning tekst (212)
' jäetakse välja ja loendatakse märkuses. Peidetud (blanked) objektid jäetakse välja. Ühikud globaalsest sektsioonist → mm.
' Vorming: IGES 5.3, fikseeritud 80-märgilised read (S, G, D, P, T sektsioonid).
Public NotInheritable Class IgesDrawing
    Private Sub New()
    End Sub

    Public Shared Function IsIges(path As String) As Boolean
        Dim extension = System.IO.Path.GetExtension(If(path, "")).ToLowerInvariant()
        Return extension = ".igs" OrElse extension = ".iges"
    End Function

    Private Class DirectoryEntry
        Public Type As Integer
        Public ParameterStart As Integer
        Public Transform As Integer
        Public Level As Integer
        Public Status As String = ""
        Public Form As Integer
        Public Parameters As String = ""
    End Class

    ''' <summary>IGES → DXF (ASCII, mm). summary = mida leiti ja mis jäi välja.</summary>
    Public Shared Function ToDxfBytes(data As Byte(), ByRef summary As String) As Byte()
        Dim document = ToDocument(data, summary)
        Using output As New MemoryStream()
            document.Save(output)
            Return output.ToArray()
        End Using
    End Function

    Public Shared Function ToDocument(data As Byte(), ByRef summary As String) As DxfDocument
        Dim text = Encoding.Latin1.GetString(data)
        Dim lines = text.Replace(vbCr, "").Split(ControlChars.Lf)
        Dim globalText As New StringBuilder()
        Dim directory As New List(Of String)
        Dim parameters As New Dictionary(Of Integer, StringBuilder)
        For Each raw In lines
            If raw.Length < 73 Then Continue For
            Dim section = raw(72)
            Select Case section
                Case "G"c : globalText.Append(raw.Substring(0, 72))
                Case "D"c : directory.Add(raw.PadRight(80))
                Case "P"c
                    Dim pointer As Integer
                    If raw.Length >= 72 AndAlso Integer.TryParse(raw.Substring(64, 8).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, pointer) Then
                        If Not parameters.ContainsKey(pointer) Then parameters(pointer) = New StringBuilder()
                        parameters(pointer).Append(raw.Substring(0, 64))
                    End If
            End Select
        Next
        If directory.Count = 0 OrElse directory.Count Mod 2 <> 0 Then Throw New InvalidDataException("See ei ole IGES-fail (kirjete sektsioon D puudub või on vigane).")

        ' Globaalne sektsioon: eraldajad (vaikimisi , ja ;), 14. väli ühikud.
        Dim globalValue = globalText.ToString()
        Dim delimiter = ","c, recordEnd = ";"c
        If globalValue.StartsWith("1H", StringComparison.Ordinal) AndAlso globalValue.Length > 2 Then delimiter = globalValue(2)
        Dim afterFirst = If(globalValue.StartsWith("1H", StringComparison.Ordinal), 4, globalValue.IndexOf(delimiter) + 1)
        If afterFirst > 0 AndAlso afterFirst + 2 < globalValue.Length AndAlso globalValue.Substring(afterFirst).StartsWith("1H", StringComparison.Ordinal) Then recordEnd = globalValue(afterFirst + 2)
        Dim globals = SplitFields(globalValue, delimiter, recordEnd)
        Dim unitFlag = If(globals.Count > 13, CInt(Math.Round(Number(globals(13), 2))), 2)
        Dim scale = UnitScale(unitFlag, If(globals.Count > 14, globals(14), ""))
        Dim modelScale = If(globals.Count > 12, Number(globals(12), 1), 1)
        If modelScale > 0 Then scale /= modelScale

        Dim entries As New Dictionary(Of Integer, DirectoryEntry)
        For i = 0 To directory.Count - 1 Step 2
            Dim a = directory(i), b = directory(i + 1)
            Dim entry As New DirectoryEntry With {
                .Type = Field(a, 0), .ParameterStart = Field(a, 1), .Level = Field(a, 4), .Transform = Field(a, 6),
                .Status = a.Substring(64, 8).Trim().PadLeft(8, "0"c), .Form = Field(b, 4)}
            If parameters.ContainsKey(i + 1) Then entry.Parameters = parameters(i + 1).ToString()
            entries(i + 1) = entry
        Next

        Dim document As New DxfDocument()
        document.DrawingVariables.InsUnits = netDxf.Units.DrawingUnits.Millimeters
        Dim counts As New SortedDictionary(Of String, Integer)
        Dim skipped As New SortedDictionary(Of Integer, Integer)
        Dim hidden = 0
        Dim count = Sub(name As String) counts(name) = If(counts.ContainsKey(name), counts(name), 0) + 1
        For Each pair In entries
            Dim entry = pair.Value
            ' Olek: 1.–2. number "01" = peidetud; 3.–4. number "01"/"02" = teise objekti osa (nt liitkõvera sees) – joonistatakse ikka.
            If entry.Status.Substring(0, 2) = "01" Then
                If {100, 102, 106, 110, 126}.Contains(entry.Type) Then hidden += 1
                Continue For
            End If
            If entry.Type = 124 OrElse entry.Type = 102 OrElse entry.Type = 0 OrElse entry.Type = 402 OrElse entry.Type = 406 Then Continue For
            Dim p = SplitFields(entry.Parameters, delimiter, recordEnd)
            Dim matrix = TransformOf(entry.Transform, entries, delimiter, recordEnd)
            Dim layer = If(entry.Level > 0, New netDxf.Tables.Layer("IGES_" & entry.Level.ToString(CultureInfo.InvariantCulture)), netDxf.Tables.Layer.Default)
            Dim map = Function(x As Double, y As Double, z As Double) As Vector2
                          Dim q = Apply(matrix, x, y, z)
                          Return New Vector2(q.X * scale, q.Y * scale)
                      End Function
            Select Case entry.Type
                Case 110
                    If p.Count < 7 Then Continue For
                    Dim s = map(Number(p(1)), Number(p(2)), Number(p(3))), e = map(Number(p(4)), Number(p(5)), Number(p(6)))
                    If Vector2.Distance(s, e) < 0.000001 Then Continue For
                    document.Entities.Add(New Line(s, e) With {.Layer = layer})
                    count("sirge")
                Case 100
                    If p.Count < 8 Then Continue For
                    Dim z = Number(p(1))
                    Dim c = map(Number(p(2)), Number(p(3)), z), s = map(Number(p(4)), Number(p(5)), z), e = map(Number(p(6)), Number(p(7)), z)
                    Dim r = Vector2.Distance(c, s)
                    If r < 0.000001 Then Continue For
                    If Vector2.Distance(s, e) < 0.000001 Then
                        document.Entities.Add(New Circle(c, r) With {.Layer = layer})
                        count("ring")
                    Else
                        ' IGES kaar on vastupäeva alguspunktist lõpppunktini; peegeldav teisendus pöörab suuna.
                        If Mirrors(matrix) Then
                            Dim t = s : s = e : e = t
                        End If
                        Dim a0 = Math.Atan2(s.Y - c.Y, s.X - c.X) * 180 / Math.PI, a1 = Math.Atan2(e.Y - c.Y, e.X - c.X) * 180 / Math.PI
                        document.Entities.Add(New Arc(c, r, Normalize(a0), Normalize(a1)) With {.Layer = layer})
                        count("kaar")
                    End If
                Case 106
                    If p.Count < 3 Then Continue For
                    Dim ip = CInt(Math.Round(Number(p(1)))), n = CInt(Math.Round(Number(p(2))))
                    Dim points As New List(Of Vector2)
                    If ip = 1 AndAlso p.Count >= 4 + 2 * n Then
                        Dim z = Number(p(3))
                        For k = 0 To n - 1 : points.Add(map(Number(p(4 + 2 * k)), Number(p(5 + 2 * k)), z)) : Next
                    ElseIf ip = 2 AndAlso p.Count >= 3 + 3 * n Then
                        For k = 0 To n - 1 : points.Add(map(Number(p(3 + 3 * k)), Number(p(4 + 3 * k)), Number(p(5 + 3 * k)))) : Next
                    ElseIf ip = 3 AndAlso p.Count >= 3 + 6 * n Then
                        For k = 0 To n - 1 : points.Add(map(Number(p(3 + 6 * k)), Number(p(4 + 6 * k)), Number(p(5 + 6 * k)))) : Next
                    End If
                    If points.Count < 2 OrElse entry.Form < 11 Then Continue For
                    Dim closed = Vector2.Distance(points(0), points(points.Count - 1)) < 0.000001
                    If closed Then points.RemoveAt(points.Count - 1)
                    document.Entities.Add(New Polyline2D(points.Select(Function(q) New Polyline2DVertex(q)), closed) With {.Layer = layer})
                    count("polüjoon")
                Case 126
                    Dim points = BSplinePoints(p, Function(x, y, z) map(x, y, z))
                    If points Is Nothing OrElse points.Count < 2 Then
                        skipped(126) = If(skipped.ContainsKey(126), skipped(126), 0) + 1
                        Continue For
                    End If
                    Dim closed = Vector2.Distance(points(0), points(points.Count - 1)) < 0.000001
                    If closed Then points.RemoveAt(points.Count - 1)
                    document.Entities.Add(New Polyline2D(points.Select(Function(q) New Polyline2DVertex(q)), closed) With {.Layer = layer})
                    count("splain")
                Case Else
                    skipped(entry.Type) = If(skipped.ContainsKey(entry.Type), skipped(entry.Type), 0) + 1
            End Select
        Next
        If document.Entities.All.Count() = 0 Then Throw New InvalidDataException("IGES-failis ei ole 2D-jooni (sirged, kaared, polüjooned, splainid)." &
            If(skipped.Count > 0, " Failis on ainult objektid tüüpidega " & String.Join(", ", skipped.Keys) & " (nt 3D-pinnad): ekspordi CAD-ist DXF või STEP.", ""))
        Dim parts As New List(Of String) From {"IGES teisendati DXF-iks (" & UnitName(unitFlag) & " → mm): " & String.Join(", ", counts.Select(Function(c) c.Key & " " & c.Value.ToString(CultureInfo.InvariantCulture)))}
        If hidden > 0 Then parts.Add(hidden.ToString(CultureInfo.InvariantCulture) & " peidetud joont jäeti välja")
        If skipped.Count > 0 Then parts.Add("lugemata objektitüübid: " & String.Join(", ", skipped.Select(Function(s) s.Key.ToString(CultureInfo.InvariantCulture) & " × " & s.Value.ToString(CultureInfo.InvariantCulture))))
        summary = String.Join("; ", parts) & "."
        Return document
    End Function

    Private Shared Function Field(line As String, index As Integer) As Integer
        Dim value As Integer
        Integer.TryParse(line.Substring(index * 8, 8).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, value)
        Return value
    End Function

    ' Parameetrid eraldajaga; Hollerithi stringid (nH…) loetakse tervikuna.
    Private Shared Function SplitFields(text As String, delimiter As Char, recordEnd As Char) As List(Of String)
        Dim result As New List(Of String)
        Dim current As New StringBuilder()
        Dim i = 0
        While i < text.Length
            Dim ch = text(i)
            If Char.IsDigit(ch) AndAlso current.ToString().Trim() = "" Then
                ' Hollerith: arv + H + nii palju märke.
                Dim j = i
                While j < text.Length AndAlso Char.IsDigit(text(j)) : j += 1 : End While
                If j < text.Length AndAlso (text(j) = "H"c OrElse text(j) = "h"c) Then
                    Dim length = Integer.Parse(text.Substring(i, j - i), CultureInfo.InvariantCulture)
                    Dim start = j + 1
                    current.Clear()
                    current.Append(text.Substring(start, Math.Min(length, Math.Max(0, text.Length - start))))
                    i = start + length
                    Continue While
                End If
            End If
            If ch = delimiter OrElse ch = recordEnd Then
                result.Add(current.ToString().Trim())
                current.Clear()
                If ch = recordEnd Then Exit While
            Else
                current.Append(ch)
            End If
            i += 1
        End While
        If current.Length > 0 Then result.Add(current.ToString().Trim())
        Return result
    End Function

    Private Shared Function Number(text As String, Optional fallback As Double = 0) As Double
        Dim value As Double
        Dim clean = If(text, "").Trim().Replace("D", "E").Replace("d", "e")
        If Double.TryParse(clean, NumberStyles.Float, CultureInfo.InvariantCulture, value) Then Return value
        Return fallback
    End Function

    Private Shared Function UnitScale(flag As Integer, name As String) As Double
        Select Case flag
            Case 1 : Return 25.4
            Case 2 : Return 1
            Case 4 : Return 304.8
            Case 5 : Return 1609344
            Case 6 : Return 1000
            Case 7 : Return 1000000
            Case 8 : Return 0.0254
            Case 9 : Return 0.001
            Case 10 : Return 10
            Case 11 : Return 0.0000254
            Case 3
                Dim u = If(name, "").Trim().ToUpperInvariant()
                If u.Contains("IN") Then Return 25.4
                If u = "M" Then Return 1000
                If u.Contains("CM") Then Return 10
                Return 1
            Case Else : Return 1
        End Select
    End Function

    Private Shared Function UnitName(flag As Integer) As String
        Select Case flag
            Case 1 : Return "tollid"
            Case 2 : Return "mm"
            Case 4 : Return "jalad"
            Case 6 : Return "m"
            Case 10 : Return "cm"
            Case Else : Return "ühik " & flag.ToString(CultureInfo.InvariantCulture)
        End Select
    End Function

    ' Teisendusmaatriks 124 (R11 R12 R13 T1 R21 … T3); 0 = ühikmaatriks. Ahel (maatriksi enda maatriks) korrutatakse kokku.
    Private Shared Function TransformOf(pointer As Integer, entries As Dictionary(Of Integer, DirectoryEntry), delimiter As Char, recordEnd As Char) As Double()
        Dim result = {1.0, 0, 0, 0, 0, 1.0, 0, 0, 0, 0, 1.0, 0}
        Dim guard = 0
        While pointer > 0 AndAlso entries.ContainsKey(pointer) AndAlso entries(pointer).Type = 124 AndAlso guard < 10
            Dim p = SplitFields(entries(pointer).Parameters, delimiter, recordEnd)
            If p.Count < 13 Then Exit While
            Dim m = Enumerable.Range(1, 12).Select(Function(k) Number(p(k))).ToArray()
            result = Multiply(m, result)
            pointer = entries(pointer).Transform
            guard += 1
        End While
        Return result
    End Function

    Private Shared Function Multiply(a As Double(), b As Double()) As Double()
        Dim r(11) As Double
        For row = 0 To 2
            For col = 0 To 2
                r(row * 4 + col) = a(row * 4) * b(col) + a(row * 4 + 1) * b(4 + col) + a(row * 4 + 2) * b(8 + col)
            Next
            r(row * 4 + 3) = a(row * 4) * b(3) + a(row * 4 + 1) * b(7) + a(row * 4 + 2) * b(11) + a(row * 4 + 3)
        Next
        Return r
    End Function

    Private Shared Function Apply(m As Double(), x As Double, y As Double, z As Double) As (X As Double, Y As Double)
        Return (m(0) * x + m(1) * y + m(2) * z + m(3), m(4) * x + m(5) * y + m(6) * z + m(7))
    End Function

    Private Shared Function Mirrors(m As Double()) As Boolean
        Return m(0) * m(5) - m(1) * m(4) < 0
    End Function

    Private Shared Function Normalize(angle As Double) As Double
        Dim a = angle Mod 360
        Return If(a < 0, a + 360, a)
    End Function

    ' Ratsionaalne B-splain (126): K, M, 4 omadust, sõlmed (N+1 = K+M+2), kaalud (K+1), kontrollpunktid (K+1)×3, V0, V1.
    ' Punktideks de Boori valemiga; lõikude arv nii, et kõõlu viga jääb alla 0,01 mm (vähemalt 16 lõiku sõlmevahe kohta).
    Private Shared Function BSplinePoints(p As List(Of String), map As Func(Of Double, Double, Double, Vector2)) As List(Of Vector2)
        If p.Count < 7 Then Return Nothing
        Dim k = CInt(Math.Round(Number(p(1)))), degree = CInt(Math.Round(Number(p(2))))
        If k < 1 OrElse degree < 1 OrElse degree > 10 Then Return Nothing
        Dim knotCount = k + degree + 2
        Dim index = 7
        If p.Count < index + knotCount + (k + 1) + 3 * (k + 1) + 2 Then Return Nothing
        Dim knots = Enumerable.Range(0, knotCount).Select(Function(i) Number(p(index + i))).ToArray()
        index += knotCount
        Dim weights = Enumerable.Range(0, k + 1).Select(Function(i) Number(p(index + i), 1)).ToArray()
        index += k + 1
        Dim control = Enumerable.Range(0, k + 1).Select(Function(i) map(Number(p(index + 3 * i)), Number(p(index + 3 * i + 1)), Number(p(index + 3 * i + 2)))).ToArray()
        index += 3 * (k + 1)
        Dim v0 = Number(p(index)), v1 = Number(p(index + 1))
        If Not (v1 > v0) Then Return Nothing
        Dim spans = Math.Max(1, knots.Skip(degree).Take(k - degree + 2).Distinct().Count() - 1)
        Dim steps = Math.Min(4000, Math.Max(16, spans * 24))
        Dim result As New List(Of Vector2)
        For s = 0 To steps
            Dim u = v0 + (v1 - v0) * s / steps
            result.Add(Evaluate(u, degree, knots, weights, control))
        Next
        Return result
    End Function

    Private Shared Function Evaluate(u As Double, degree As Integer, knots As Double(), weights As Double(), control As Vector2()) As Vector2
        Dim n = control.Length - 1
        Dim span = degree
        While span < n AndAlso u >= knots(span + 1) : span += 1 : End While
        Dim dx(degree) As Double, dy(degree) As Double, dw(degree) As Double
        For j = 0 To degree
            Dim i = span - degree + j
            Dim w = weights(i)
            dx(j) = control(i).X * w : dy(j) = control(i).Y * w : dw(j) = w
        Next
        For r = 1 To degree
            For j = degree To r Step -1
                Dim i = span - degree + j
                Dim denominator = knots(i + degree - r + 1) - knots(i)
                Dim alpha = If(Math.Abs(denominator) < 1.0E-12, 0, (u - knots(i)) / denominator)
                dx(j) = (1 - alpha) * dx(j - 1) + alpha * dx(j)
                dy(j) = (1 - alpha) * dy(j - 1) + alpha * dy(j)
                dw(j) = (1 - alpha) * dw(j - 1) + alpha * dw(j)
            Next
        Next
        Return New Vector2(dx(degree) / dw(degree), dy(degree) / dw(degree))
    End Function
End Class
