Imports System.Globalization
Imports System.IO
Imports System.Text
Imports System.Text.RegularExpressions

' Exact OCS-to-WCS conversion for circles/arcs whose normal is (0,0,-1).
' No curves are approximated and no blocks, tables, text or layouts are removed.
Public NotInheritable Class NativeDxfPreparation
    Public Shared Sub CopyUnmodified(source As String, output As String)
        WriteOutput(output, Drawing.ReadInputBytes(source))
    End Sub

    Public Shared Function TryPrepareFlatNormals(source As String, output As String) As Boolean
        If Path.GetFullPath(source).Equals(Path.GetFullPath(output), StringComparison.OrdinalIgnoreCase) Then Throw New IOException("Algfaili ei tohi üle kirjutada.")
        Dim bytes = Drawing.ReadInputBytes(source)
        If Encoding.ASCII.GetString(bytes.Take(22).ToArray()).StartsWith("AutoCAD Binary DXF", StringComparison.Ordinal) Then Return False
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance)
        Dim header = Encoding.ASCII.GetString(bytes.Take(4096).ToArray())
        Dim version = Regex.Match(header, "AC(\d{4})")
        Dim page = Regex.Match(header, "\$DWGCODEPAGE\s*\r?\n\s*3\s*\r?\n\s*ANSI_(\d+)", RegexOptions.IgnoreCase)
        Dim codec As Encoding = If(version.Success AndAlso Integer.Parse(version.Groups(1).Value, CultureInfo.InvariantCulture) >= 1021, New UTF8Encoding(False, True), Encoding.GetEncoding(If(page.Success, Integer.Parse(page.Groups(1).Value, CultureInfo.InvariantCulture), 1252)))
        Dim original = codec.GetString(bytes)
        Dim newline = If(original.Contains(vbCrLf), vbCrLf, vbLf)
        Dim lines = original.Replace(vbCr, "").Split(ChrW(10))
        Dim count = lines.Length
        If count > 0 AndAlso lines(count - 1) = "" Then count -= 1
        Try
            count = DxfStructureCheck.UsableLineCount(lines, count)
        Catch ex As InvalidDataException
            ' Fail, mida see lugeja ei loe (nt ainult-CR reavahetused) või mis on struktuurilt vigane, läheb üldisesse ettevalmistusse
            ' nagu varem; poolikust failist on NeedsNormalization-i eelkontroll juba teatanud. BOM ei ole viga (UsableLineCount).
            Return False
        End Try
        Dim pairs As New List(Of (Code As Integer, ValueIndex As Integer))
        For index = 0 To count - 1 Step 2
            Dim code As Integer
            If Not Integer.TryParse(lines(index).Trim().TrimStart(ChrW(&HFEFF)), NumberStyles.Integer, CultureInfo.InvariantCulture, code) Then Return False
            pairs.Add((code, index + 1))
        Next
        Dim first = -1, finish = -1
        For index = 1 To pairs.Count - 1
            If pairs(index).Code = 2 AndAlso lines(pairs(index).ValueIndex).Trim() = "ENTITIES" AndAlso pairs(index - 1).Code = 0 AndAlso lines(pairs(index - 1).ValueIndex).Trim() = "SECTION" Then
                If first >= 0 Then Return False
                first = index + 1
            End If
            If first >= 0 AndAlso finish < 0 AndAlso pairs(index).Code = 0 AndAlso lines(pairs(index).ValueIndex).Trim() = "ENDSEC" Then finish = index
        Next
        If first < 0 OrElse finish < 0 Then Return False
        Dim changed = 0, at = first
        While at < finish
            If pairs(at).Code <> 0 Then Return False
            Dim kind = lines(pairs(at).ValueIndex).Trim()
            Dim ending = at + 1
            While ending < finish AndAlso pairs(ending).Code <> 0 : ending += 1 : End While
            If Enumerable.Range(at + 1, ending - at - 1).Any(Function(i) pairs(i).Code = 67 AndAlso lines(pairs(i).ValueIndex).Trim() = "1") Then
                at = ending : Continue While
            End If
            If Not {"LINE", "ARC", "CIRCLE", "LWPOLYLINE", "TEXT", "MTEXT"}.Contains(kind) Then Return False
            If {"LINE", "ARC", "CIRCLE", "LWPOLYLINE"}.Contains(kind) Then
                Dim fields As New Dictionary(Of Integer, Integer)
                For index = at + 1 To ending - 1
                    If {10, 20, 30, 39, 42, 50, 51, 210, 220, 230}.Contains(pairs(index).Code) Then
                        ' Polyline vertices repeat codes 10/20. Only normal values
                        ' and nonzero bulges are needed for unmodified polylines.
                        If pairs(index).Code = 42 AndAlso Math.Abs(Number(lines(pairs(index).ValueIndex))) > 0 Then Return False
                        If Not fields.ContainsKey(pairs(index).Code) Then fields.Add(pairs(index).Code, pairs(index).ValueIndex)
                    End If
                Next
                If Math.Abs(Value(fields, lines, 210, 0)) > 0.000001 OrElse Math.Abs(Value(fields, lines, 220, 0)) > 0.000001 Then Return False
                Dim normal = Value(fields, lines, 230, 1)
                If Math.Abs(normal - 1) > 0.000001 Then
                    If Not {"CIRCLE", "ARC"}.Contains(kind) OrElse normal <> -1 Then Return False
                    If Not fields.ContainsKey(210) OrElse Not fields.ContainsKey(220) Then Return False
                    If Value(fields, lines, 210, 0) <> 0 OrElse Value(fields, lines, 220, 0) <> 0 Then Return False
                    If Value(fields, lines, 30, 0) <> 0 OrElse Value(fields, lines, 39, 0) <> 0 OrElse Not fields.ContainsKey(10) Then Return False
                    ' AutoCAD arbitrary-axis algorithm gives X=(-1,0,0), Y=(0,1,0).
                    lines(fields(10)) = (-Value(fields, lines, 10, 0)).ToString("R", CultureInfo.InvariantCulture)
                    lines(fields(230)) = "1"
                    If fields.ContainsKey(210) Then lines(fields(210)) = "0"
                    If fields.ContainsKey(220) Then lines(fields(220)) = "0"
                    If kind = "ARC" Then
                        If Not fields.ContainsKey(50) OrElse Not fields.ContainsKey(51) Then Return False
                        Dim start = Value(fields, lines, 50, 0), stopAngle = Value(fields, lines, 51, 0)
                        lines(fields(50)) = NormalizeAngle(180 - stopAngle).ToString("R", CultureInfo.InvariantCulture)
                        lines(fields(51)) = NormalizeAngle(180 - start).ToString("R", CultureInfo.InvariantCulture)
                    End If
                    changed += 1
                End If
            End If
            at = ending
        End While
        If changed = 0 Then Return False
        ' All eligibility checks finish before creating an output file.
        Dim data = codec.GetBytes(String.Join(newline, lines))
        WriteOutput(output, data)
        Return True
    End Function
    Private Shared Sub WriteOutput(output As String, data As Byte())
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output)))
        Using stream As New FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None)
            Try
                stream.Write(data)
            Catch
                stream.Dispose()
                File.Delete(output)
                Throw
            End Try
        End Using
    End Sub
    Private Shared Function Number(text As String) As Double
        Dim parsed As Double
        If Not Double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, parsed) OrElse Not Double.IsFinite(parsed) Then Throw New InvalidDataException("Vigane DXF-i koordinaat või suund.")
        Return parsed
    End Function
    Private Shared Function Value(fields As Dictionary(Of Integer, Integer), lines As String(), code As Integer, fallback As Double) As Double
        Return If(fields.ContainsKey(code), Number(lines(fields(code))), fallback)
    End Function
    Private Shared Function NormalizeAngle(value As Double) As Double
        Return ((value Mod 360) + 360) Mod 360
    End Function
End Class
