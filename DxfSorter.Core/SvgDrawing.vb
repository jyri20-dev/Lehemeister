Imports System.Globalization
Imports System.IO
Imports System.Text
Imports System.Xml
Imports System.Xml.Linq
Imports netDxf
Imports netDxf.Entities

' 1.42.0 (kasutaja 25.12.2026: "võiks suuta eraldi erinevaid cad jooniseid ka lugeda Geo Jne."): SVG-joonis (Inkscape, Illustrator, CorelDRAW,
' veebist tehtud kontuurid) DXF-iks. Loetakse path, rect, circle, ellipse, line, polyline, polygon koos teisendustega (transform, viewBox)
' ja rühmadega. Suurus: kui lehel on laius või kõrgus mm, cm, in, pt ühikutes, tuleb mõõtkava sealt; muidu on ühik 1/96 tolli (SVG reegel) ja
' kokkuvõte palub mõõtu kontrollida. Kõverad saavad murdjooneks (viga kuni 0,01 mm), ringid ja kaared jäävad kaarteks, kui teisendus neid ei venita.
' Tekst, pilt, viide (use), maskid ja lõikerajad jäävad välja ning loendatakse kokkuvõttes. Joone laiust ei arvestata: loetakse keskjoon.
Public NotInheritable Class SvgDrawing
    Private Sub New()
    End Sub

    Private Const ChordError As Double = 0.01
    Private Shared ReadOnly Skipped As New HashSet(Of String) From {"defs", "clipPath", "mask", "symbol", "marker", "pattern", "metadata", "title", "desc", "style", "linearGradient", "radialGradient", "filter", "script", "namedview"}

    Public Shared Function IsSvg(path As String) As Boolean
        Return String.Equals(System.IO.Path.GetExtension(If(path, "")), ".svg", StringComparison.OrdinalIgnoreCase)
    End Function

    Public Shared Function ToDocument(data As Byte(), ByRef summary As String) As DxfDocument
        Dim root As XElement
        Try
            Using stream As New MemoryStream(data, False), reader = XmlReader.Create(stream, New XmlReaderSettings With {.DtdProcessing = DtdProcessing.Parse, .XmlResolver = Nothing, .MaxCharactersFromEntities = 1000000})
                root = XDocument.Load(reader).Root
            End Using
        Catch ex As XmlException
            Throw New InvalidDataException("SVG-faili ei saanud lugeda: " & ex.Message, ex)
        End Try
        If root Is Nothing OrElse root.Name.LocalName <> "svg" Then Throw New InvalidDataException("See ei ole SVG-joonis.")
        Dim work As New Reader
        Dim known As Boolean
        Dim matrix = PageMatrix(root, known)
        work.ReadStyles(root)
        work.Area = AreaOf(root)
        work.Walk(root, matrix, "0", True)
        If work.Document.Entities.All.Count() = 0 Then Throw New InvalidDataException("SVG-failis ei ole jooni." & If(work.LeftOut.Count > 0, " Failis on ainult: " & String.Join(", ", work.LeftOut.Keys) & ".", ""))
        Dim notes As New List(Of String) From {"SVG teisendati DXF-iks: " & String.Join(", ", work.Counts.Select(Function(c) c.Key & " " & c.Value.ToString(CultureInfo.InvariantCulture)))}
        If Not known Then notes.Add("KONTROLLI mõõtu: failis ei ole lehe suurust millimeetrites, ühikuks võeti 1/96 tolli")
        If work.LeftOut.Count > 0 Then notes.Add("lugemata elemendid: " & String.Join(", ", work.LeftOut.Select(Function(s) s.Key & " × " & s.Value.ToString(CultureInfo.InvariantCulture))))
        If work.Broken > 0 Then notes.Add("vigaseid kirjeid jäi vahele " & work.Broken.ToString(CultureInfo.InvariantCulture))
        summary = String.Join("; ", notes) & "."
        Return work.Document
    End Function

    ' SVG ühik → mm ja Y-telg üles. known = suurus tuleb failist (mm, cm, in, pt, pc).
    Private Shared Function PageMatrix(root As XElement, ByRef known As Boolean) As Double()
        Dim unit = 25.4 / 96
        Dim wide = 0.0, high = 0.0
        Dim wideKnown = Length(Value(root, "width"), wide), highKnown = Length(Value(root, "height"), high)
        Dim box = Numbers(Value(root, "viewBox"))
        Dim sx = unit, sy = unit, x0 = 0.0, y0 = 0.0
        If box.Count = 4 AndAlso box(2) > 0 AndAlso box(3) > 0 Then
            x0 = box(0) : y0 = box(1)
            If wide > 0 AndAlso high > 0 Then
                Dim fit = FitOf(root, wide / box(2), high / box(3))
                sx = fit.X : sy = fit.Y
            ElseIf wide > 0 Then
                sx = wide / box(2) : sy = sx
            ElseIf high > 0 Then
                sx = high / box(3) : sy = sx
            End If
        End If
        known = wideKnown OrElse highKnown
        Return {sx, 0, 0, -sy, -x0 * sx, y0 * sy}
    End Function

    ' preserveAspectRatio: vaikimisi sama tegur mõlemas suunas (mahub sisse), "slice" katab, "none" venitab.
    Private Shared Function FitOf(element As XElement, x As Double, y As Double) As (X As Double, Y As Double)
        Dim rule = Value(element, "preserveAspectRatio").Trim()
        If rule.StartsWith("none", StringComparison.Ordinal) Then Return (x, y)
        Dim one = If(rule.EndsWith("slice", StringComparison.Ordinal), Math.Max(x, y), Math.Min(x, y))
        Return (one, one)
    End Function

    ' Lehe suurus joonise enda ühikutes (sisemise svg protsendid ja puuduv laius on sellest).
    Private Shared Function AreaOf(element As XElement) As (Wide As Double, High As Double)
        Dim box = Numbers(Value(element, "viewBox")), wide = 0.0, high = 0.0
        If box.Count = 4 AndAlso box(2) > 0 AndAlso box(3) > 0 Then Return (box(2), box(3))
        Length(Value(element, "width"), wide) : Length(Value(element, "height"), high)
        Return (wide * 96 / 25.4, high * 96 / 25.4)
    End Function

    ' Pikkus mm-tes; True, kui ühik on päris mõõt (mitte px, protsent ega ühikuta).
    Private Shared Function Length(text As String, ByRef mm As Double) As Boolean
        mm = 0
        If String.IsNullOrWhiteSpace(text) Then Return False
        Dim match = RegularExpressions.Regex.Match(text.Trim(), "^([+-]?[\d.]+(?:[eE][+-]?\d+)?)\s*([a-zA-Z%]*)$")
        Dim number As Double
        If Not match.Success OrElse Not Double.TryParse(match.Groups(1).Value, NumberStyles.Float, CultureInfo.InvariantCulture, number) OrElse number <= 0 Then Return False
        Select Case match.Groups(2).Value.ToLowerInvariant()
            Case "mm" : mm = number : Return True
            Case "cm" : mm = number * 10 : Return True
            Case "in" : mm = number * 25.4 : Return True
            Case "pt" : mm = number * 25.4 / 72 : Return True
            Case "pc" : mm = number * 25.4 / 6 : Return True
            Case "", "px" : mm = number * 25.4 / 96
        End Select
        Return False
    End Function

    Private Shared Function Value(element As XElement, name As String) As String
        Return If(element.Attribute(name)?.Value, "")
    End Function

    Private Shared Function Numbers(text As String) As List(Of Double)
        Dim result As New List(Of Double)
        For Each match As RegularExpressions.Match In RegularExpressions.Regex.Matches(If(text, ""), "[+-]?(?:\d+\.?\d*|\.\d+)(?:[eE][+-]?\d+)?")
            Dim number As Double
            If Double.TryParse(match.Value, NumberStyles.Float, CultureInfo.InvariantCulture, number) Then result.Add(number)
        Next
        Return result
    End Function

    ' a·b: enne b, siis a. Maatriks {a, b, c, d, e, f} nagu SVG-s: x' = a·x + c·y + e, y' = b·x + d·y + f.
    Private Shared Function Multiply(a As Double(), b As Double()) As Double()
        Return {a(0) * b(0) + a(2) * b(1), a(1) * b(0) + a(3) * b(1), a(0) * b(2) + a(2) * b(3), a(1) * b(2) + a(3) * b(3),
                a(0) * b(4) + a(2) * b(5) + a(4), a(1) * b(4) + a(3) * b(5) + a(5)}
    End Function

    Private Shared Function TransformOf(text As String) As Double()
        Dim result = {1.0, 0, 0, 1.0, 0, 0}
        For Each match As RegularExpressions.Match In RegularExpressions.Regex.Matches(If(text, ""), "(matrix|translate|scale|rotate|skewX|skewY)\s*\(([^)]*)\)")
            Dim n = Numbers(match.Groups(2).Value)
            Dim m As Double() = Nothing
            Select Case match.Groups(1).Value
                Case "matrix" : If n.Count = 6 Then m = n.ToArray()
                Case "translate" : If n.Count >= 1 Then m = {1, 0, 0, 1, n(0), If(n.Count > 1, n(1), 0)}
                Case "scale" : If n.Count >= 1 Then m = {n(0), 0, 0, If(n.Count > 1, n(1), n(0)), 0, 0}
                Case "rotate"
                    If n.Count >= 1 Then
                        Dim c = Math.Cos(n(0) * Math.PI / 180), s = Math.Sin(n(0) * Math.PI / 180)
                        m = {c, s, -s, c, 0, 0}
                        If n.Count >= 3 Then m = Multiply(Multiply({1, 0, 0, 1, n(1), n(2)}, m), {1, 0, 0, 1, -n(1), -n(2)})
                    End If
                Case "skewX" : If n.Count >= 1 Then m = {1, 0, Math.Tan(n(0) * Math.PI / 180), 1, 0, 0}
                Case "skewY" : If n.Count >= 1 Then m = {1, Math.Tan(n(0) * Math.PI / 180), 0, 1, 0, 0}
            End Select
            If m IsNot Nothing Then result = Multiply(result, m)
        Next
        Return result
    End Function

    Private NotInheritable Class Reader
        Public ReadOnly Document As New DxfDocument()
        Public ReadOnly Counts As New SortedDictionary(Of String, Integer)
        Public ReadOnly LeftOut As New SortedDictionary(Of String, Integer)
        Public Broken As Integer
        Private ReadOnly layers As New Dictionary(Of String, netDxf.Tables.Layer)(StringComparer.OrdinalIgnoreCase)
        Private layer As netDxf.Tables.Layer = netDxf.Tables.Layer.Default
        ' Ümbritseva lehe (svg) suurus tema enda ühikutes.
        Public Area As (Wide As Double, High As Double)
        ' Stiililehel (<style>) peidetud klassid, nimed ja elemendid.
        Private ReadOnly rules As New List(Of (Steps As String(), Off As Boolean))

        Public Sub ReadStyles(root As XElement)
            For Each sheet In root.Descendants().Where(Function(item) item.Name.LocalName = "style")
                Dim text = RegularExpressions.Regex.Replace(sheet.Value, "/\*.*?\*/", "", RegularExpressions.RegexOptions.Singleline)
                ' Ainult trükkimiseks mõeldud reeglid ei kehti.
                text = RegularExpressions.Regex.Replace(text, "@media\s+print\s*\{(?:[^{}]*\{[^{}]*\})*[^{}]*\}", "")
                For Each rule As RegularExpressions.Match In RegularExpressions.Regex.Matches(text, "([^{}]+)\{([^{}]*)\}")
                    Dim said = RegularExpressions.Regex.Matches(rule.Groups(2).Value, "(?:^|;)\s*(?:display|visibility)\s*:\s*([a-z-]+)")
                    If said.Count = 0 Then Continue For
                    Dim off = said.Any(Function(one) one.Groups(1).Value = "none" OrElse one.Groups(1).Value = "hidden" OrElse one.Groups(1).Value = "collapse")
                    For Each name In rule.Groups(1).Value.Split(","c)
                        Dim steps = name.Replace(">", " ").Split({" "c, ControlChars.Tab, ControlChars.Cr, ControlChars.Lf}, StringSplitOptions.RemoveEmptyEntries)
                        If steps.Length > 0 Then rules.Add((steps, off))
                    Next
                Next
            Next
        End Sub

        Private Shared Function Fits(element As XElement, one As String) As Boolean
            Dim parts = RegularExpressions.Regex.Matches(one, "[.#]?[^.#]+").Select(Function(found) found.Value).ToList()
            Dim classes = Value(element, "class").Split({" "c}, StringSplitOptions.RemoveEmptyEntries)
            Return parts.All(Function(part) part = "*" OrElse If(part(0) = "."c, classes.Contains(part.Substring(1)), If(part(0) = "#"c, Value(element, "id") = part.Substring(1), element.Name.LocalName = part)))
        End Function

        ' Viimane sobiv reegel jääb kehtima; enda atribuut style on kõige tugevam.
        Private Function IsHidden(element As XElement) As Boolean
            Dim style = Value(element, "style").Replace(" ", "")
            If style.Contains("display:none") OrElse style.Contains("visibility:hidden") Then Return True
            Dim off = Value(element, "display") = "none" OrElse Value(element, "visibility") = "hidden"
            For Each rule In rules
                If Not Fits(element, rule.Steps(rule.Steps.Length - 1)) Then Continue For
                Dim left = rule.Steps.Length - 2, above = element.Parent
                While left >= 0 AndAlso above IsNot Nothing
                    If Fits(above, rule.Steps(left)) Then left -= 1
                    above = above.Parent
                End While
                If left < 0 Then off = rule.Off
            Next
            Return off AndAlso Not style.Contains("display:")
        End Function

        ' Sisemine svg: oma asukoht, suurus ja viewBox.
        Private Function InnerPage(element As XElement, outer As Double(), ByRef inside As (Wide As Double, High As Double)) As Double()
            Dim size = Function(name As String, whole As Double) As Double
                           Dim text = Value(element, name).Trim()
                           If text = "" OrElse text = "auto" Then Return whole
                           If text.EndsWith("%", StringComparison.Ordinal) Then Return whole * First(element, name) / 100
                           Return First(element, name)
                       End Function
            Dim wide = size("width", Area.Wide), high = size("height", Area.High)
            Dim result = Multiply(outer, {1, 0, 0, 1, First(element, "x"), First(element, "y")})
            Dim box = Numbers(Value(element, "viewBox"))
            inside = (wide, high)
            If box.Count <> 4 OrElse Not (box(2) > 0 AndAlso box(3) > 0) OrElse Not (wide > 0 AndAlso high > 0) Then Return result
            inside = (box(2), box(3))
            Dim fit = FitOf(element, wide / box(2), high / box(3)), rule = Value(element, "preserveAspectRatio")
            Dim place = Function(axis As String, free As Double) If(rule.Contains(axis & "Min"), 0.0, If(rule.Contains(axis & "Max"), free, free / 2))
            Return Multiply(result, {fit.X, 0, 0, fit.Y, place("x", wide - box(2) * fit.X) - box(0) * fit.X, place("Y", high - box(3) * fit.Y) - box(1) * fit.Y})
        End Function

        Public Sub New()
            Document.DrawingVariables.InsUnits = netDxf.Units.DrawingUnits.Millimeters
        End Sub

        Private Shared Sub Count(list As SortedDictionary(Of String, Integer), name As String)
            list(name) = If(list.ContainsKey(name), list(name), 0) + 1
        End Sub

        ' Inkscape'i kiht (inkscape:groupmode="layer") jääb DXF-i kihiks.
        Private Function LayerFor(name As String) As netDxf.Tables.Layer
            Dim clean = New String(If(name, "").Where(Function(ch) Not "<>/\"":;?*|=`,".Contains(ch) AndAlso Not Char.IsControl(ch)).ToArray()).Trim()
            If clean = "" OrElse clean = "0" Then Return netDxf.Tables.Layer.Default
            Dim found As netDxf.Tables.Layer = Nothing
            If Not layers.TryGetValue(clean, found) Then
                found = New netDxf.Tables.Layer(clean)
                layers(clean) = found
            End If
            Return found
        End Function

        Public Sub Walk(parent As XElement, matrix As Double(), layerName As String, isRoot As Boolean)
            For Each element In parent.Elements()
                Dim name = element.Name.LocalName
                If Skipped.Contains(name) Then Continue For
                If IsHidden(element) Then
                    Count(LeftOut, "peidetud element")
                    Continue For
                End If
                Dim own = Multiply(matrix, TransformOf(Value(element, "transform")))
                Dim ownLayer = layerName
                layer = LayerFor(layerName)
                Try
                    Select Case name
                        Case "g", "a", "svg", "switch"
                            Dim label = element.Attributes().FirstOrDefault(Function(item) item.Name.LocalName = "label" AndAlso item.Name.NamespaceName.Contains("inkscape"))
                            If name = "g" AndAlso label IsNot Nothing AndAlso element.Attributes().Any(Function(item) item.Name.LocalName = "groupmode" AndAlso item.Value = "layer") Then ownLayer = label.Value
                            Dim outside = Area
                            If name = "svg" Then
                                Dim inside As (Wide As Double, High As Double) = Nothing
                                own = InnerPage(element, own, inside)
                                Area = inside
                            End If
                            Walk(element, own, ownLayer, False)
                            Area = outside
                        Case "path" : ReadPath(Value(element, "d"), own)
                        Case "line" : AddLine(At(own, First(element, "x1"), First(element, "y1")), At(own, First(element, "x2"), First(element, "y2")))
                        Case "polyline", "polygon"
                            Dim n = Numbers(Value(element, "points"))
                            Dim points = Enumerable.Range(0, n.Count \ 2).Select(Function(k) At(own, n(2 * k), n(2 * k + 1))).ToList()
                            For k = 1 To points.Count - 1
                                AddLine(points(k - 1), points(k))
                            Next
                            If name = "polygon" AndAlso points.Count > 2 Then AddLine(points(points.Count - 1), points(0))
                        Case "rect" : AddRect(element, own)
                        Case "circle"
                            Dim r = First(element, "r")
                            If r > 0 Then AddEllipse(own, First(element, "cx"), First(element, "cy"), r, r, 0, 0, 2 * Math.PI)
                        Case "ellipse"
                            Dim rx = First(element, "rx"), ry = First(element, "ry")
                            If rx > 0 AndAlso ry > 0 Then AddEllipse(own, First(element, "cx"), First(element, "cy"), rx, ry, 0, 0, 2 * Math.PI)
                        Case Else : Count(LeftOut, name)
                    End Select
                Catch ex As FormatException
                    Broken += 1
                End Try
            Next
        End Sub

        Private Shared Function First(element As XElement, name As String) As Double
            Dim text = Value(element, name), mm = 0.0
            If Length(text, mm) Then Return mm * 96 / 25.4
            Dim n = Numbers(text)
            Return If(n.Count > 0, n(0), 0)
        End Function

        Private Shared Function At(m As Double(), x As Double, y As Double) As Vector2
            Return New Vector2(m(0) * x + m(2) * y + m(4), m(1) * x + m(3) * y + m(5))
        End Function

        Private Sub AddLine(a As Vector2, b As Vector2)
            If Vector2.Distance(a, b) < 0.0001 Then Return
            Document.Entities.Add(New Line(a, b) With {.Layer = layer})
            Count(Counts, "sirge")
        End Sub

        Private Sub AddCurve(points As List(Of Vector2))
            If points.Count < 2 Then Return
            Dim closed = points.Count > 3 AndAlso Vector2.Distance(points(0), points(points.Count - 1)) < 0.0001
            If closed Then points.RemoveAt(points.Count - 1)
            Document.Entities.Add(New Polyline2D(points.Select(Function(p) New Polyline2DVertex(p)), closed) With {.Layer = layer})
            Count(Counts, "kõver")
        End Sub

        Private Sub AddRect(element As XElement, m As Double())
            Dim x = First(element, "x"), y = First(element, "y"), w = First(element, "width"), h = First(element, "height")
            If w <= 0 OrElse h <= 0 Then Return
            Dim hasX = Value(element, "rx") <> "" AndAlso Value(element, "rx") <> "auto", hasY = Value(element, "ry") <> "" AndAlso Value(element, "ry") <> "auto"
            Dim rx = If(hasX, First(element, "rx"), If(hasY, First(element, "ry"), 0)), ry = If(hasY, First(element, "ry"), rx)
            rx = Math.Clamp(rx, 0, w / 2) : ry = Math.Clamp(ry, 0, h / 2)
            If rx = 0 OrElse ry = 0 Then rx = 0 : ry = 0
            AddLine(At(m, x + rx, y), At(m, x + w - rx, y)) : AddLine(At(m, x + w, y + ry), At(m, x + w, y + h - ry))
            AddLine(At(m, x + w - rx, y + h), At(m, x + rx, y + h)) : AddLine(At(m, x, y + h - ry), At(m, x, y + ry))
            If rx = 0 Then Return
            Dim quarter = Math.PI / 2
            AddEllipse(m, x + w - rx, y + ry, rx, ry, 0, -quarter, 0) : AddEllipse(m, x + w - rx, y + h - ry, rx, ry, 0, 0, quarter)
            AddEllipse(m, x + rx, y + h - ry, rx, ry, 0, quarter, 2 * quarter) : AddEllipse(m, x + rx, y + ry, rx, ry, 0, 2 * quarter, 3 * quarter)
        End Sub

        ' Ellipsi kaar parameetriga t0…t1. Kui kujutis on ring, siis ring või kaar, muidu murdjoon.
        Private Sub AddEllipse(m As Double(), cx As Double, cy As Double, rx As Double, ry As Double, turn As Double, t0 As Double, t1 As Double)
            Dim c = Math.Cos(turn), s = Math.Sin(turn)
            Dim place = Function(t As Double) At(m, cx + rx * Math.Cos(t) * c - ry * Math.Sin(t) * s, cy + rx * Math.Cos(t) * s + ry * Math.Sin(t) * c)
            Dim centre = At(m, cx, cy)
            Dim probes = Enumerable.Range(0, 8).Select(Function(k) Vector2.Distance(centre, place(k * Math.PI / 4))).ToList()
            Dim radius = probes.Average()
            If radius < 0.0001 Then Return
            If probes.Max() - probes.Min() <= Math.Max(0.002, 0.00001 * radius) Then
                If Math.Abs(t1 - t0) >= 2 * Math.PI - 0.000001 Then
                    Document.Entities.Add(New Circle(centre, radius) With {.Layer = layer})
                    Count(Counts, "ring")
                Else
                    Dim a = place(t0), b = place(t1)
                    ' Suund pärast teisendust (SVG Y on alla, teisendus võib ka peegeldada).
                    Dim positive = (t1 > t0) = (m(0) * m(3) - m(1) * m(2) > 0)
                    If Not positive Then
                        Dim swap = a : a = b : b = swap
                    End If
                    Document.Entities.Add(New Arc(centre, radius, Angle(centre, a), Angle(centre, b)) With {.Layer = layer})
                    Count(Counts, "kaar")
                End If
                Return
            End If
            Dim biggest = probes.Max()
            Dim stepAngle = 2 * Math.Acos(Math.Max(0.5, 1 - ChordError / Math.Max(biggest, ChordError * 2)))
            Dim steps = Math.Clamp(CInt(Math.Ceiling(Math.Abs(t1 - t0) / stepAngle)), 4, 2000)
            AddCurve(Enumerable.Range(0, steps + 1).Select(Function(k) place(t0 + (t1 - t0) * k / steps)).ToList())
        End Sub

        Private Shared Function Angle(centre As Vector2, p As Vector2) As Double
            Dim value = Math.Atan2(p.Y - centre.Y, p.X - centre.X) * 180 / Math.PI
            Return If(value < 0, value + 360, value)
        End Function

        ' ---- path ----

        Private Sub ReadPath(data As String, m As Double())
            Dim tokens = RegularExpressions.Regex.Matches(data, "[MmLlHhVvCcSsQqTtAaZz]|[+-]?(?:\d+\.?\d*|\.\d+)(?:[eE][+-]?\d+)?").Select(Function(item) item.Value).ToList()
            Dim index = 0, command = "", x = 0.0, y = 0.0, startX = 0.0, startY = 0.0, lastX = 0.0, lastY = 0.0, lastKind = ""
            ' Kaare lipud võivad olla kokku kirjutatud ("a5 5 0 0110 10"): need võetakse märgi kaupa.
            Dim pending As New Queue(Of String)
            Dim isNumber = Function() pending.Count > 0 OrElse (index < tokens.Count AndAlso Not Char.IsLetter(tokens(index)(0)))
            Dim take = Function() As Double
                           If pending.Count > 0 Then Return Double.Parse(pending.Dequeue(), NumberStyles.Float, CultureInfo.InvariantCulture)
                           If index >= tokens.Count OrElse Char.IsLetter(tokens(index)(0)) Then Throw New FormatException("path")
                           index += 1
                           Return Double.Parse(tokens(index - 1), NumberStyles.Float, CultureInfo.InvariantCulture)
                       End Function
            Dim takeFlag = Function() As Boolean
                               Dim text As String
                               If pending.Count > 0 Then
                                   text = pending.Dequeue()
                               Else
                                   If index >= tokens.Count Then Throw New FormatException("path")
                                   text = tokens(index) : index += 1
                               End If
                               If text.Length > 1 Then
                                   Dim rest = New Queue(Of String)({text.Substring(1)}.Concat(pending))
                                   pending.Clear()
                                   For Each item In rest
                                       pending.Enqueue(item)
                                   Next
                               End If
                               If text(0) <> "0"c AndAlso text(0) <> "1"c Then Throw New FormatException("path")
                               Return text(0) = "1"c
                           End Function
            While index < tokens.Count OrElse pending.Count > 0
                If Not isNumber() Then
                    command = tokens(index) : index += 1
                ElseIf command = "" Then
                    Throw New FormatException("path")
                ElseIf command = "M" Then
                    command = "L"
                ElseIf command = "m" Then
                    command = "l"
                End If
                Dim relative = Char.IsLower(command(0)), bx = If(relative, x, 0), by = If(relative, y, 0)
                Dim kind = command.ToUpperInvariant()
                Select Case kind
                    Case "M"
                        x = bx + take() : y = by + take() : startX = x : startY = y
                    Case "Z"
                        AddLine(At(m, x, y), At(m, startX, startY))
                        x = startX : y = startY
                        lastKind = kind
                        If isNumber() Then Throw New FormatException("path")
                        Continue While
                    Case "L", "H", "V"
                        Dim nx = x, ny = y
                        If kind <> "V" Then nx = bx + take()
                        If kind <> "H" Then ny = by + take()
                        AddLine(At(m, x, y), At(m, nx, ny))
                        x = nx : y = ny
                    Case "C", "S"
                        Dim c1x = x, c1y = y
                        If kind = "C" Then
                            c1x = bx + take() : c1y = by + take()
                        ElseIf lastKind = "C" OrElse lastKind = "S" Then
                            c1x = 2 * x - lastX : c1y = 2 * y - lastY
                        End If
                        Dim c2x = bx + take(), c2y = by + take(), nx = bx + take(), ny = by + take()
                        AddBezier(At(m, x, y), At(m, c1x, c1y), At(m, c2x, c2y), At(m, nx, ny))
                        lastX = c2x : lastY = c2y : x = nx : y = ny
                    Case "Q", "T"
                        Dim qx = x, qy = y
                        If kind = "Q" Then
                            qx = bx + take() : qy = by + take()
                        ElseIf lastKind = "Q" OrElse lastKind = "T" Then
                            qx = 2 * x - lastX : qy = 2 * y - lastY
                        End If
                        Dim nx = bx + take(), ny = by + take()
                        AddBezier(At(m, x, y), At(m, x + 2 * (qx - x) / 3, y + 2 * (qy - y) / 3), At(m, nx + 2 * (qx - nx) / 3, ny + 2 * (qy - ny) / 3), At(m, nx, ny))
                        lastX = qx : lastY = qy : x = nx : y = ny
                    Case "A"
                        Dim rx = Math.Abs(take()), ry = Math.Abs(take()), turn = take() * Math.PI / 180
                        Dim large = takeFlag(), sweep = takeFlag()
                        Dim nx = bx + take(), ny = by + take()
                        AddArc(m, x, y, rx, ry, turn, large, sweep, nx, ny)
                        x = nx : y = ny
                End Select
                lastKind = kind
            End While
        End Sub

        ' SVG 1.1, F.6.5: otspunktidest keskpunkt ja nurgad.
        Private Sub AddArc(m As Double(), x1 As Double, y1 As Double, rx As Double, ry As Double, turn As Double, large As Boolean, sweep As Boolean, x2 As Double, y2 As Double)
            If x1 = x2 AndAlso y1 = y2 Then Return
            If rx = 0 OrElse ry = 0 Then
                AddLine(At(m, x1, y1), At(m, x2, y2))
                Return
            End If
            Dim c = Math.Cos(turn), s = Math.Sin(turn)
            Dim dx = (x1 - x2) / 2, dy = (y1 - y2) / 2
            Dim px = c * dx + s * dy, py = -s * dx + c * dy
            Dim check = px * px / (rx * rx) + py * py / (ry * ry)
            If check > 1 Then rx *= Math.Sqrt(check) : ry *= Math.Sqrt(check)
            Dim factor = Math.Sqrt(Math.Max(0, (rx * rx * ry * ry - rx * rx * py * py - ry * ry * px * px) / (rx * rx * py * py + ry * ry * px * px)))
            If large = sweep Then factor = -factor
            Dim qx = factor * rx * py / ry, qy = -factor * ry * px / rx
            Dim cx = c * qx - s * qy + (x1 + x2) / 2, cy = s * qx + c * qy + (y1 + y2) / 2
            Dim t0 = Math.Atan2((py - qy) / ry, (px - qx) / rx), t1 = Math.Atan2((-py - qy) / ry, (-px - qx) / rx)
            If sweep AndAlso t1 <= t0 Then t1 += 2 * Math.PI
            If Not sweep AndAlso t1 >= t0 Then t1 -= 2 * Math.PI
            AddEllipse(m, cx, cy, rx, ry, turn, t0, t1)
        End Sub

        Private Sub AddBezier(a As Vector2, b As Vector2, c As Vector2, d As Vector2)
            ' Sirge, mis on kõverana kirjutatud.
            Dim span = Vector2.Distance(a, d)
            Dim off = Function(p As Vector2) If(span < 0.0001, Vector2.Distance(a, p), Math.Abs((d.X - a.X) * (a.Y - p.Y) - (a.X - p.X) * (d.Y - a.Y)) / span)
            If span >= 0.0001 AndAlso off(b) < 0.001 AndAlso off(c) < 0.001 AndAlso Vector2.Distance(a, b) + Vector2.Distance(b, c) + Vector2.Distance(c, d) < span + 0.002 Then
                AddLine(a, d)
                Return
            End If
            ' Teise tuletise järgi: kõõlu viga ≤ h²·|B''|/8.
            Dim ax = Math.Max(Math.Abs(a.X - 2 * b.X + c.X), Math.Abs(b.X - 2 * c.X + d.X)), ay = Math.Max(Math.Abs(a.Y - 2 * b.Y + c.Y), Math.Abs(b.Y - 2 * c.Y + d.Y))
            Dim steps = Math.Clamp(CInt(Math.Ceiling(Math.Sqrt(6 * Math.Sqrt(ax * ax + ay * ay) / (8 * ChordError)))), 2, 2000)
            Dim points As New List(Of Vector2)
            For k = 0 To steps
                Dim t = k / steps, u = 1 - t
                points.Add(New Vector2(u * u * u * a.X + 3 * u * u * t * b.X + 3 * u * t * t * c.X + t * t * t * d.X, u * u * u * a.Y + 3 * u * u * t * b.Y + 3 * u * t * t * c.Y + t * t * t * d.Y))
            Next
            AddCurve(points)
        End Sub
    End Class
End Class
