Imports System.Globalization
Imports System.IO
Imports System.IO.Compression
Imports System.Text
Imports DxfSorter.Laser

' Joonis PDF-iks (1.13.12, ABVieweri 2. etapp: salvestus PDF-ina ja printimine): vektor-PDF ilma välise teegita. Iga joonis omal
' lehel (A4 või A3, suund joonise kuju järgi), suurimas tavalises mõõtkavas, mis lehele mahub (1:1, 1:2, 1:5 …; kui ükski ei sobi,
' mahutatakse). Jalus: nimi, mõõt, mõõtkava. Sirged ja kaared täpselt (kaar Bézier' kõveratena), tekstid Helveticaga (Windows-1252).
' Võrdluse korral (PdfSheet.Difference) ühised jooned hallid, ainult selles joonises punased, ainult teises rohelised.
Public Class PdfSheet
    Public Property Title As String = ""
    Public Property Scene As DrawingScene
    Public Property Hidden As ICollection(Of String)
    Public Property Difference As SceneDifference
    ' 1.13.80: lisatud mõõdud (sinised), DimensionHeight = arvu kõrgus joonise ühikutes.
    Public Property Dimensions As List(Of AddedDimension)
    Public Property DimensionHeight As Double = 2.5
End Class

Public Class PdfSheetInfo
    Public Property WidthMm As Double
    Public Property HeightMm As Double
    ' Paberi mm joonise ühiku kohta (1 = 1:1, 0,5 = 1:2).
    Public Property Scale As Double
    Public Property ScaleText As String = ""
End Class

Public NotInheritable Class ScenePdf
    Private Const PointsPerMm As Double = 72 / 25.4
    Private Const MarginMm As Double = 10
    Private Const FooterMm As Double = 8
    Private Shared ReadOnly Standard As Double() = {100, 50, 20, 10, 5, 2, 1, 1 / 2, 1 / 5, 1 / 10, 1 / 20, 1 / 50, 1 / 100, 1 / 200, 1 / 500, 1 / 1000}

    Private Shared Function N(value As Double) As String
        Return value.ToString("0.##", CultureInfo.InvariantCulture)
    End Function

    Public Shared Function ScaleLabel(scale As Double) As String
        If scale >= 1 Then
            Dim factor = Math.Round(scale, 2)
            Return factor.ToString("0.##", CultureInfo.GetCultureInfo("et-EE")) & ":1"
        End If
        Return "1:" & Math.Round(1 / scale, 2).ToString("0.##", CultureInfo.GetCultureInfo("et-EE"))
    End Function

    ''' <summary>Lehe suurus ja mõõtkava joonise ümbrise järgi (paper = A4 või A3).</summary>
    Public Shared Function Layout(width As Double, height As Double, paper As String) As PdfSheetInfo
        Dim shortSide = If(String.Equals(paper, "A3", StringComparison.OrdinalIgnoreCase), 297.0, 210.0)
        Dim longSide = If(String.Equals(paper, "A3", StringComparison.OrdinalIgnoreCase), 420.0, 297.0)
        Dim landscape = width >= height
        Dim info As New PdfSheetInfo With {.WidthMm = If(landscape, longSide, shortSide), .HeightMm = If(landscape, shortSide, longSide)}
        Dim fit = Math.Min((info.WidthMm - 2 * MarginMm) / Math.Max(width, 0.000001), (info.HeightMm - 2 * MarginMm - FooterMm) / Math.Max(height, 0.000001))
        info.Scale = StandardScale(fit)
        info.ScaleText = ScaleLabel(info.Scale)
        Return info
    End Function

    ''' <summary>Suurim tavaline mõõtkava (100:1 … 1:1000), mis ei ületa antud tegurit; kui ükski ei sobi, tegur ise.</summary>
    Public Shared Function StandardScale(fit As Double) As Double
        For Each candidate In Standard
            If candidate <= fit * 1.0000001 Then Return candidate
        Next
        Return fit
    End Function

    ' WinAnsi (Windows-1252) ilma koodilehe teegita (veebis ei pruugi koodilehti olla): Latin-1 otse, lisaks š, ž ja kirjavahemärgid.
    Private Shared Function WinAnsi(text As String) As Byte()
        ' Unicode'i koodid, mille WinAnsi kood on 128…159 (stringina ei saa kirjutada: VB loeb kõverad jutumärgid stringi lõpuks).
        Dim special = {&H20AC, &H201A, &H192, &H201E, &H2026, &H2020, &H2021, &H2C6, &H2030, &H160, &H2039, &H152, &H17D, &H2018, &H2019, &H201C, &H201D, &H2022, &H2013, &H2014, &H2DC, &H2122, &H161, &H203A, &H153, &H17E, &H178}
        Dim codes = {128, 130, 131, 132, 133, 134, 135, 136, 137, 138, 139, 140, 142, 145, 146, 147, 148, 149, 150, 151, 152, 153, 154, 155, 156, 158, 159}
        Dim result(text.Length - 1) As Byte
        For i = 0 To text.Length - 1
            Dim code = AscW(text(i))
            If code < 128 OrElse (code >= 160 AndAlso code <= 255) Then
                result(i) = CByte(code)
            Else
                Dim index = Array.IndexOf(special, code)
                result(i) = If(index >= 0, CByte(codes(index)), CByte(63))
            End If
        Next
        Return result
    End Function

    Private Shared Function Escape(text As String) As Byte()
        Dim raw = WinAnsi(text)
        Dim output As New List(Of Byte)
        For Each value In raw
            If value = AscW("\"c) OrElse value = AscW("("c) OrElse value = AscW(")"c) Then output.Add(CByte(AscW("\"c)))
            If value < 32 Then output.Add(32) Else output.Add(value)
        Next
        Return output.ToArray()
    End Function

    Private Shared Sub AppendCurve(content As StringBuilder, curve As LaserCurve, map As Func(Of Double, Double, (X As Double, Y As Double)))
        Select Case curve.Kind
            Case LaserCurveKind.Line
                Dim a = map(curve.X1, curve.Y1), b = map(curve.X2, curve.Y2)
                content.Append(N(a.X)).Append(" "c).Append(N(a.Y)).Append(" m ").Append(N(b.X)).Append(" "c).Append(N(b.Y)).Append(" l S").Append(vbLf)
            Case Else
                Dim start = If(curve.Kind = LaserCurveKind.Circle, 0, Math.Atan2(curve.Y1 - curve.CY, curve.X1 - curve.CX))
                Dim sweep = curve.Sweep()
                Dim pieces = Math.Max(1, CInt(Math.Ceiling(Math.Abs(sweep) / (Math.PI / 2) - 0.000001)))
                Dim stepAngle = sweep / pieces
                Dim k = 4.0 / 3.0 * Math.Tan(stepAngle / 4)
                Dim point = Function(angle As Double) (curve.CX + curve.Radius * Math.Cos(angle), curve.CY + curve.Radius * Math.Sin(angle))
                Dim p0 = point(start)
                Dim first = map(p0.Item1, p0.Item2)
                content.Append(N(first.X)).Append(" "c).Append(N(first.Y)).Append(" m ")
                For i = 0 To pieces - 1
                    Dim a0 = start + i * stepAngle, a1 = a0 + stepAngle
                    Dim s = point(a0), e = point(a1)
                    Dim c1 = map(s.Item1 - k * curve.Radius * Math.Sin(a0), s.Item2 + k * curve.Radius * Math.Cos(a0))
                    Dim c2 = map(e.Item1 + k * curve.Radius * Math.Sin(a1), e.Item2 - k * curve.Radius * Math.Cos(a1))
                    Dim finish = map(e.Item1, e.Item2)
                    content.Append(N(c1.X)).Append(" "c).Append(N(c1.Y)).Append(" "c).Append(N(c2.X)).Append(" "c).Append(N(c2.Y)).Append(" "c).Append(N(finish.X)).Append(" "c).Append(N(finish.Y)).Append(" c ")
                Next
                content.Append("S").Append(vbLf)
        End Select
    End Sub

    Private Shared Function PageContent(sheet As PdfSheet, paper As String, withTexts As Boolean, ByRef info As PdfSheetInfo) As Byte()
        Dim scene = sheet.Scene
        Dim curves = scene.Visible(sheet.Hidden).SelectMany(Function(e) e.Curves).ToList()
        Dim extra = If(sheet.Difference Is Nothing, New List(Of LaserCurve), sheet.Difference.OnlySecond)
        Dim all = curves.Concat(extra).ToList()
        Dim minX = 0.0, minY = 0.0, maxX = 1.0, maxY = 1.0
        If all.Count > 0 Then
            Dim boxes = all.Select(Function(c) c.Bounds()).ToList()
            minX = boxes.Min(Function(b) b.MinX) : maxX = boxes.Max(Function(b) b.MaxX) : minY = boxes.Min(Function(b) b.MinY) : maxY = boxes.Max(Function(b) b.MaxY)
        ElseIf scene.Texts.Count > 0 Then
            minX = scene.Texts.Min(Function(t) t.X) : maxX = scene.Texts.Max(Function(t) t.X) : minY = scene.Texts.Min(Function(t) t.Y) : maxY = scene.Texts.Max(Function(t) t.Y)
        End If
        Dim strokes = If(sheet.Dimensions Is Nothing, New List(Of DimensionStrokes), sheet.Dimensions.Where(Function(d) d.Chosen).Select(Function(d) AutoDimensions.Draw(d, sheet.DimensionHeight)).ToList())
        For Each line In strokes.SelectMany(Function(q) q.Lines)
            minX = Math.Min(minX, Math.Min(line.X1, line.X2)) : maxX = Math.Max(maxX, Math.Max(line.X1, line.X2))
            minY = Math.Min(minY, Math.Min(line.Y1, line.Y2)) : maxY = Math.Max(maxY, Math.Max(line.Y1, line.Y2))
        Next
        Dim width = Math.Max(maxX - minX, 0.000001), height = Math.Max(maxY - minY, 0.000001)
        info = Layout(width, height, paper)
        Dim factor = info.Scale * PointsPerMm
        Dim areaW = (info.WidthMm - 2 * MarginMm) * PointsPerMm, areaH = (info.HeightMm - 2 * MarginMm - FooterMm) * PointsPerMm
        Dim left = MarginMm * PointsPerMm + (areaW - width * factor) / 2, bottom = (MarginMm + FooterMm) * PointsPerMm + (areaH - height * factor) / 2
        Dim originX = minX, originY = minY
        Dim map As Func(Of Double, Double, (X As Double, Y As Double)) = Function(x, y) (left + (x - originX) * factor, bottom + (y - originY) * factor)
        Dim content As New StringBuilder
        content.Append("1 J 1 j 0.35 w").Append(vbLf)
        If sheet.Difference Is Nothing Then
            content.Append("0 G").Append(vbLf)
            For Each curve In curves : AppendCurve(content, curve, map) : Next
        Else
            content.Append("0.6 G").Append(vbLf)
            For Each curve In sheet.Difference.Common : AppendCurve(content, curve, map) : Next
            content.Append("0.7 w 0.85 0.1 0.1 RG").Append(vbLf)
            For Each curve In sheet.Difference.OnlyFirst : AppendCurve(content, curve, map) : Next
            content.Append("0 0.55 0.2 RG").Append(vbLf)
            For Each curve In sheet.Difference.OnlySecond : AppendCurve(content, curve, map) : Next
        End If
        If strokes.Count > 0 Then
            content.Append("0.5 w 0 0.2 0.75 RG 0 0.2 0.75 rg").Append(vbLf)
            For Each stroke In strokes
                For Each line In stroke.Lines
                    Dim a = map(line.X1, line.Y1), b = map(line.X2, line.Y2)
                    content.Append(N(a.X)).Append(" "c).Append(N(a.Y)).Append(" m ").Append(N(b.X)).Append(" "c).Append(N(b.Y)).Append(" l S").Append(vbLf)
                Next
                For Each arrow In stroke.Arrows
                    Dim a = map(arrow.X1, arrow.Y1), b = map(arrow.X2, arrow.Y2), c = map(arrow.X3, arrow.Y3)
                    content.Append(N(a.X)).Append(" "c).Append(N(a.Y)).Append(" m ").Append(N(b.X)).Append(" "c).Append(N(b.Y)).Append(" l ").Append(N(c.X)).Append(" "c).Append(N(c.Y)).Append(" l h f").Append(vbLf)
                Next
            Next
        End If
        Dim bytes As New List(Of Byte)(Encoding.ASCII.GetBytes(content.ToString()))
        Dim addText = Sub(value As String, x As Double, y As Double, size As Double, angle As Double, gray As Double)
                          Dim radians = angle * Math.PI / 180
                          Dim head = $"BT /F1 {N(size)} Tf {N(gray)} g {N(Math.Cos(radians))} {N(Math.Sin(radians))} {N(-Math.Sin(radians))} {N(Math.Cos(radians))} {N(x)} {N(y)} Tm ("
                          bytes.AddRange(Encoding.ASCII.GetBytes(head))
                          bytes.AddRange(Escape(value))
                          bytes.AddRange(Encoding.ASCII.GetBytes(") Tj ET" & vbLf))
                      End Sub
        If withTexts Then
            ' DXF-i teksti kõrgus on suurtähe kõrgus (~0,72 kirja suurusest).
            For Each item In scene.VisibleTexts(sheet.Hidden).Take(5000)
                Dim size = item.Height * factor / 0.72
                If size < 1.5 OrElse size > 400 Then Continue For
                Dim p = map(item.X, item.Y)
                addText(item.Value, p.X, p.Y, size, item.Angle, 0.4)
            Next
        End If
        Dim footer = $"{sheet.Title} · mõõt {DrawingScene.Number(width)} × {DrawingScene.Number(height)} {scene.Units} · mõõtkava {info.ScaleText}"
        If sheet.Difference IsNot Nothing Then footer &= " · " & sheet.Difference.Describe(scene.Units)
        If footer.Length > 190 Then footer = footer.Substring(0, 189) & "…"
        addText(footer, MarginMm * PointsPerMm, MarginMm * PointsPerMm, 8, 0, 0)
        Return bytes.ToArray()
    End Function

    ''' <summary>Kirjutab joonised PDF-iks (iga joonis omal lehel). Tagastab PDF-i baidid; infos = iga lehe suurus ja mõõtkava.</summary>
    Public Shared Function Write(sheets As IEnumerable(Of PdfSheet), Optional paper As String = "A4", Optional withTexts As Boolean = True, Optional infos As List(Of PdfSheetInfo) = Nothing) As Byte()
        Dim list = sheets.Where(Function(s) s IsNot Nothing AndAlso s.Scene IsNot Nothing).ToList()
        If list.Count = 0 Then Throw New InvalidOperationException("PDF-i jaoks ei ole ühtegi joonist.")
        Using output As New MemoryStream
            Dim offsets As New List(Of Long)
            Dim put = Sub(text As String)
                            Dim data = System.Text.Encoding.ASCII.GetBytes(text)
                            output.Write(data, 0, data.Length)
                        End Sub
            Dim begin = Sub(number As Integer)
                            While offsets.Count < number : offsets.Add(0) : End While
                            offsets(number - 1) = output.Position
                            put(number.ToString(CultureInfo.InvariantCulture) & " 0 obj" & vbLf)
                        End Sub
            put("%PDF-1.4" & vbLf)
            output.Write(New Byte() {37, 226, 227, 207, 211, 10}, 0, 6)
            ' 1 = kataloog, 2 = lehtede puu, 3 = kiri; leht i: 4 + 2i (leht), 5 + 2i (sisu).
            begin(1) : put("<< /Type /Catalog /Pages 2 0 R >>" & vbLf & "endobj" & vbLf)
            begin(2) : put("<< /Type /Pages /Count " & list.Count.ToString(CultureInfo.InvariantCulture) & " /Kids [" &
                             String.Join(" ", Enumerable.Range(0, list.Count).Select(Function(i) (4 + 2 * i).ToString(CultureInfo.InvariantCulture) & " 0 R")) & "] >>" & vbLf & "endobj" & vbLf)
            begin(3) : put("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>" & vbLf & "endobj" & vbLf)
            For i = 0 To list.Count - 1
                Dim info As PdfSheetInfo = Nothing
                Dim raw = PageContent(list(i), paper, withTexts, info)
                If infos IsNot Nothing Then infos.Add(info)
                Dim packed As Byte()
                Using buffer As New MemoryStream
                    Using zip As New ZLibStream(buffer, CompressionLevel.Optimal, True)
                        zip.Write(raw, 0, raw.Length)
                    End Using
                    packed = buffer.ToArray()
                End Using
                begin(4 + 2 * i)
                put($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {N(info.WidthMm * PointsPerMm)} {N(info.HeightMm * PointsPerMm)}] /Resources << /Font << /F1 3 0 R >> >> /Contents {5 + 2 * i} 0 R >>" & vbLf & "endobj" & vbLf)
                begin(5 + 2 * i)
                put("<< /Length " & packed.Length.ToString(CultureInfo.InvariantCulture) & " /Filter /FlateDecode >>" & vbLf & "stream" & vbLf)
                output.Write(packed, 0, packed.Length)
                put(vbLf & "endstream" & vbLf & "endobj" & vbLf)
            Next
            Dim xref = output.Position
            put("xref" & vbLf & "0 " & (offsets.Count + 1).ToString(CultureInfo.InvariantCulture) & vbLf & "0000000000 65535 f " & vbLf)
            For Each offset In offsets
                put(offset.ToString("0000000000", CultureInfo.InvariantCulture) & " 00000 n " & vbLf)
            Next
            put("trailer" & vbLf & "<< /Size " & (offsets.Count + 1).ToString(CultureInfo.InvariantCulture) & " /Root 1 0 R >>" & vbLf & "startxref" & vbLf & xref.ToString(CultureInfo.InvariantCulture) & vbLf & "%%EOF" & vbLf)
            Return output.ToArray()
        End Using
    End Function
End Class
