Imports System.Globalization
Imports System.IO
Imports System.Text
Imports netDxf
Imports netDxf.Entities

' 1.42.0 (kasutaja 25.12.2026: "võiks suuta eraldi erinevaid cad jooniseid ka lugeda Geo Jne."): TruTopsi geomeetriafail (.geo) 2D-joonisena.
' Tekstifail, osad "#~nn" … "##~~", kirjed lõpevad reaga "|~". Vorming on loetud töökoja enda failidest (versioon 1.03, aastad 2005–2026)
' ja kontrollitud sama nimega DXF-idega:
'   #~1    päis: versioon, …, detaili vasak alumine ja parem ülemine nurk, pindala;
'   #~11   detaili nimi, materjal, paksus;
'   #~3    detaili plokk (failis võib neid olla mitu): laserile minev või ainult abijoonis (NO_LASER, NO_ACTIV…), 4×4 asendimaatriks;
'   #~30   lisaandmed VÕTI@väärtus (ANSI_CODEPAGE, MAT …);
'   #~31   punktid: P, number, X Y Z;
'   #~32   tekstid (TXT) ja punktmärgid (PKT);
'   #~33   kontuur: number, liik (24 = suletud, 25 = lahtine), tase; gabariit; pindala; #~331 selle elemendid:
'          LIN (algus lõpp), ARC ja FIL (keskpunkt algus lõpp; suund 1 = vastupäeva, −1 = päripäeva), CIR (keskpunkt; raadius).
'   Elemendi esimene rida on "värv joonetüüp" (TruTopsi värvid ja joonetüübid, vt ColorNames, LinetypeOf).
' Kriips- või värviline sirge kontuuri servast servani on paindejoon (MarkBends); muu värviline joon on tavaliselt märgistus.
' Midagi ei parandata: tundmatu element, vigane viide või kontuur, mille gabariit ei klapi failis kirjas olevaga, öeldakse kokkuvõttes välja.
Public NotInheritable Class GeoDrawing
    Private Sub New()
    End Sub

    ''' <summary>Abijoonise ploki kiht: TruTops neid jooni laserile ei saada.</summary>
    Public Const HelperLayer As String = "GEO_ABIJOONED"
    ''' <summary>Paindejoonte kiht: sama nimi mis Lehemeistri enda lahtilaotusel.</summary>
    Public Const BendLayer As String = "BEND"
    Private Const Slack As Double = 0.02
    ' Paindejoon lõpeb töökoja joonistel kontuuril või leevenduse servas; väike vahe on lubatud.
    Private Const EdgeGap As Double = 0.6

    Public Shared Function IsGeo(path As String) As Boolean
        Return String.Equals(System.IO.Path.GetExtension(If(path, "")), ".geo", StringComparison.OrdinalIgnoreCase)
    End Function

    Private Class Part
        Public IsHelper As Boolean
        Public Matrix As Double() = {1.0, 0, 0, 0, 0, 1.0, 0, 0}
        Public ReadOnly Points As New Dictionary(Of Integer, Vector2)
    End Class

    ' Üks kontuur (#~33) kontrolliks: failis kirjas olev gabariit ja loetud elementide oma.
    Private Class Outline
        Public Name As String = ""
        Public IsClosed As Boolean
        ' Punktid elementide järjekorras (kaar punktideks), ainult pideva lõikejoone jaoks.
        Public ReadOnly Path As New List(Of Vector2)
        ' Failis kirjas olev gabariit: ploki enda koordinaatides ja (nihutatud plokil) joonise omades.
        Public ReadOnly Boxes As New List(Of (Low As Vector2, High As Vector2))
        Public Seen As Boolean
        Public MinX As Double = Double.MaxValue
        Public MinY As Double = Double.MaxValue
        Public MaxX As Double = Double.MinValue
        Public MaxY As Double = Double.MinValue

        Public Sub Add(p As Vector2)
            Seen = True
            MinX = Math.Min(MinX, p.X) : MaxX = Math.Max(MaxX, p.X)
            MinY = Math.Min(MinY, p.Y) : MaxY = Math.Max(MaxY, p.Y)
        End Sub

        Public ReadOnly Property Differs As Boolean
            Get
                Return Seen AndAlso Boxes.Count > 0 AndAlso Not Boxes.Any(Function(box) Math.Abs(MinX - box.Low.X) <= Slack AndAlso Math.Abs(MinY - box.Low.Y) <= Slack AndAlso
                                                                              Math.Abs(MaxX - box.High.X) <= Slack AndAlso Math.Abs(MaxY - box.High.Y) <= Slack)
            End Get
        End Property
    End Class

    ''' <summary>GEO → DXF (ASCII, mm). summary = mida leiti ja mis jäi välja.</summary>
    Public Shared Function ToDxfBytes(data As Byte(), ByRef summary As String) As Byte()
        Dim document = ToDocument(data, summary)
        Using output As New MemoryStream()
            document.Save(output)
            Return output.ToArray()
        End Using
    End Function

    Public Shared Function ToDocument(data As Byte(), ByRef summary As String) As DxfDocument
        Dim lines = Decode(data).Replace(vbCr, "").Split(ControlChars.Lf)
        If Not lines.Take(5).Any(Function(line) line.Trim() = "#~1") Then Throw New InvalidDataException("See ei ole TruTopsi GEO-fail (päis #~1 puudub).")
        Dim document As New DxfDocument()
        document.DrawingVariables.InsUnits = netDxf.Units.DrawingUnits.Millimeters
        Dim counts As New SortedDictionary(Of String, Integer)
        Dim unknown As New SortedDictionary(Of String, Integer)
        Dim layers As New Dictionary(Of String, netDxf.Tables.Layer)
        Dim outlines As New List(Of Outline)
        Dim broken = 0, helpers = 0
        ' Värvilised ja katkendlikud sirged lahtistes kontuurides: nende hulgas võivad olla paindejooned.
        Dim loose As New List(Of Line)
        Dim part As New Part
        Dim outline As Outline = Nothing
        Dim section = "", material = "", thickness = 0.0
        Dim note = Sub(list As SortedDictionary(Of String, Integer), name As String) list(name) = If(list.ContainsKey(name), list(name), 0) + 1

        ' Punktid võivad failis olla elementidest tagapool ainult teises plokis; oma plokis on nad alati enne.
        Dim i = 0
        While i < lines.Length
            Dim line = lines(i).Trim()
            If line.StartsWith("#~", StringComparison.Ordinal) Then
                section = line.Substring(2)
                If section = "11" Then
                    ' Detaili andmed: 1. rida nimi, 6. materjal (St37-80 = sort ja paksus 8,0), 7. paksus mm (0 = TruTopsis määramata).
                    material = Text(lines, i + 6)
                    Dim stock = Numbers(Text(lines, i + 7))
                    If stock.Length = 1 AndAlso stock(0) > 0 AndAlso stock(0) <= 100 Then thickness = stock(0)
                ElseIf section = "3" Then
                    part = ReadPart(lines, i)
                    outline = Nothing
                ElseIf section = "33" Then
                    outline = ReadOutline(lines, i, part)
                    outlines.Add(outline)
                ElseIf Not KnownSections.Contains(section) Then
                    note(unknown, "osa #~" & section)
                End If
                i += 1
                Continue While
            End If
            If line = "##~~" Then
                section = If(section = "331", "331", "")
                i += 1
                Continue While
            End If
            If section <> "31" AndAlso section <> "32" AndAlso section <> "331" Then
                i += 1
                Continue While
            End If
            If line = "" Then
                i += 1
                Continue While
            End If
            ' Kirje: nimi, read, "|~".
            Dim body As New List(Of String)
            Dim k = i + 1
            While k < lines.Length AndAlso lines(k).Trim() <> "|~" AndAlso Not lines(k).StartsWith("#~", StringComparison.Ordinal) AndAlso lines(k).Trim() <> "##~~"
                body.Add(lines(k))
                k += 1
            End While
            i = If(k < lines.Length AndAlso lines(k).Trim() = "|~", k + 1, k)
            Select Case section
                Case "31"
                    Dim place = Numbers(If(body.Count > 1, body(1), ""))
                    Dim number As Integer
                    If line = "P" AndAlso body.Count >= 2 AndAlso Integer.TryParse(body(0).Trim(), number) AndAlso place.Length >= 2 Then part.Points(number) = Apply(part.Matrix, place(0), place(1)) Else broken += 1
                Case "32"
                    If line = "TXT" Then
                        If AddText(document, body, part, layers) Then note(counts, "tekst") Else broken += 1
                    ElseIf line = "PKT" Then
                        Dim where As Vector2
                        If body.Count >= 2 AndAlso PointAt(part, body(1), where) Then
                            document.Entities.Add(New netDxf.Entities.Point(where) With {.Layer = LayerOf(layers, part, Attributes(body(0)))})
                            note(counts, "punkt")
                        Else
                            broken += 1
                        End If
                    Else
                        note(unknown, line)
                    End If
                Case "331"
                    Dim added = False
                    Select Case line
                        Case "LIN" : added = AddLine(document, body, part, layers, outline, loose)
                        Case "ARC", "FIL" : added = AddArc(document, body, part, layers, outline)
                        Case "CIR" : added = AddCircle(document, body, part, layers, outline)
                        Case Else
                            note(unknown, line)
                            Continue While
                    End Select
                    If Not added Then
                        broken += 1
                    Else
                        note(counts, If(line = "LIN", "sirge", If(line = "CIR", "ring", "kaar")))
                        If part.IsHelper Then helpers += 1
                    End If
            End Select
        End While

        If document.Entities.All.Count() = 0 Then Throw New InvalidDataException("GEO-failis ei ole jooni." &
            If(unknown.Count > 0, " Failis on ainult tundmatud elemendid: " & String.Join(", ", unknown.Keys) & ".", ""))
        Dim bends = MarkBends(document, outlines, loose)
        AddStockNote(document, thickness, material)
        Dim notes As New List(Of String) From {"TruTopsi GEO teisendati DXF-iks: " & String.Join(", ", counts.Select(Function(c) c.Key & " " & c.Value.ToString(CultureInfo.InvariantCulture)))}
        If thickness > 0 OrElse material <> "" Then notes.Add("faili andmed: " & If(thickness > 0, "paksus " & thickness.ToString("0.##", CultureInfo.InvariantCulture) & " mm", "") & If(thickness > 0 AndAlso material <> "", ", ", "") & If(material <> "", "materjal " & material, ""))
        If helpers > 0 Then notes.Add(helpers.ToString(CultureInfo.InvariantCulture) & " abijoont (TruTops neid laserile ei saada) on kihil " & HelperLayer)
        If bends > 0 Then notes.Add(bends.ToString(CultureInfo.InvariantCulture) & " kriips- või värvilist joont servast servani loeti paindejoonteks (kiht " & BendLayer & "); nurka ega suunda failis ei ole")
        If unknown.Count > 0 Then notes.Add("lugemata elemendid: " & String.Join(", ", unknown.Select(Function(s) s.Key & " × " & s.Value.ToString(CultureInfo.InvariantCulture))))
        If broken > 0 Then notes.Add("vigaseid kirjeid jäi vahele " & broken.ToString(CultureInfo.InvariantCulture))
        Dim differing = outlines.Where(Function(item) item.Differs).ToList()
        If differing.Count > 0 Then notes.Add("KONTROLLI: " & differing.Count.ToString(CultureInfo.InvariantCulture) & " kontuuri gabariit erineb failis kirjas olevast (nr " &
                                              String.Join(", ", differing.Take(5).Select(Function(item) item.Name)) & If(differing.Count > 5, " …", "") & ")")
        summary = String.Join("; ", notes) & "."
        Return document
    End Function

    Private Shared ReadOnly KnownSections As New HashSet(Of String) From {"1", "11", "3", "30", "31", "32", "33", "331", "36", "END", "EOF", "KONT_END", "TTINFO_END", "ATTRIBUTE_END"}

    ' Kooditabel on failis endas (ANSI_CODEPAGE@1257); kui seda ei ole, siis Balti.
    Private Shared Function Decode(data As Byte()) As String
        Dim raw = Encoding.Latin1.GetString(data)
        Dim page = 1257
        Dim at = raw.IndexOf("ANSI_CODEPAGE@", StringComparison.Ordinal)
        If at >= 0 Then
            Dim digits = New String(raw.Substring(at + 14, Math.Min(6, raw.Length - at - 14)).TakeWhile(AddressOf Char.IsDigit).ToArray())
            Dim value As Integer
            If Integer.TryParse(digits, value) AndAlso value > 0 Then page = value
        End If
        Try
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance)
            Return Encoding.GetEncoding(page).GetString(data)
        Catch ex As Exception When TypeOf ex Is ArgumentException OrElse TypeOf ex Is NotSupportedException
            Return raw
        End Try
    End Function

    ' Ploki päis: 1.–2. rida nimi ja kasutus, 4. rida normaal, 5.–8. rida 4×4 asendimaatriks (nihe viimases veerus).
    Private Shared Function ReadPart(lines As String(), start As Integer) As Part
        Dim result As New Part
        Dim use = Text(lines, start + 1) & " " & Text(lines, start + 2)
        result.IsHelper = use.Contains("NO_LASER") OrElse use.Contains("NO_ACTIV")
        Dim first = Numbers(Text(lines, start + 5)), second = Numbers(Text(lines, start + 6))
        If first.Length = 4 AndAlso second.Length = 4 Then result.Matrix = {first(0), first(1), first(2), first(3), second(0), second(1), second(2), second(3)}
        Return result
    End Function

    Private Shared Function ReadOutline(lines As String(), start As Integer, part As Part) As Outline
        Dim head = Text(lines, start + 2).Split({" "c}, StringSplitOptions.RemoveEmptyEntries)
        Dim result As New Outline With {.Name = If(head.Length > 0, head(0), ""), .IsClosed = head.Length > 1 AndAlso head(1) = "24"}
        Dim low = Numbers(Text(lines, start + 5)), high = Numbers(Text(lines, start + 6))
        If low.Length >= 2 AndAlso high.Length >= 2 AndAlso high(0) >= low(0) AndAlso high(1) >= low(1) AndAlso (high(0) > low(0) OrElse high(1) > low(1)) Then
            result.Boxes.Add((New Vector2(low(0), low(1)), New Vector2(high(0), high(1))))
            Dim corners = {Apply(part.Matrix, low(0), low(1)), Apply(part.Matrix, high(0), low(1)), Apply(part.Matrix, high(0), high(1)), Apply(part.Matrix, low(0), high(1))}
            result.Boxes.Add((New Vector2(corners.Min(Function(p) p.X), corners.Min(Function(p) p.Y)), New Vector2(corners.Max(Function(p) p.X), corners.Max(Function(p) p.Y))))
        End If
        Return result
    End Function

    Private Shared Function Text(lines As String(), index As Integer) As String
        Return If(index < lines.Length, lines(index).Trim(), "")
    End Function

    Private Shared Function Numbers(line As String) As Double()
        Dim result As New List(Of Double)
        For Each item In If(line, "").Split({" "c, ControlChars.Tab}, StringSplitOptions.RemoveEmptyEntries)
            Dim value As Double
            If Not Double.TryParse(item, NumberStyles.Float, CultureInfo.InvariantCulture, value) OrElse Double.IsNaN(value) OrElse Double.IsInfinity(value) Then Return Array.Empty(Of Double)()
            result.Add(value)
        Next
        Return result.ToArray()
    End Function

    Private Shared Function Apply(m As Double(), x As Double, y As Double) As Vector2
        Return New Vector2(m(0) * x + m(1) * y + m(3), m(4) * x + m(5) * y + m(7))
    End Function

    Private Shared Function Mirrors(m As Double()) As Boolean
        Return m(0) * m(5) - m(1) * m(4) < 0
    End Function

    Private Shared Function PointAt(part As Part, line As String, ByRef place As Vector2, Optional item As Integer = 0) As Boolean
        Dim fields = Numbers(line)
        Return fields.Length > item AndAlso part.Points.TryGetValue(CInt(fields(item)), place)
    End Function

    ' ---- värv ja joonetüüp ----

    Private Shared Function Attributes(line As String) As (Color As Integer, Linetype As Integer)
        Dim fields = Numbers(line)
        Return (If(fields.Length > 0, CInt(fields(0)), 1), If(fields.Length > 1, CInt(fields(1)), 0))
    End Function

    ' TruTops CAD-i käsiraamat, tabel 2-4: 0 must, 1 valge, 2 punane, 3 kollane, 4 roheline, 5 tsüaan, 6 sinine, 7 magenta.
    ' Must ja valge on tavaline lõikejoon (kiht 0); muu värv saab oma kihi, et märgistust ja abijooni saaks eraldi välja jätta.
    Private Shared ReadOnly ColorNames As String() = {"", "", "PUNANE", "KOLLANE", "ROHELINE", "TSUAAN", "SININE", "MAGENTA"}

    Private Shared Function LayerOf(layers As Dictionary(Of String, netDxf.Tables.Layer), part As Part, look As (Color As Integer, Linetype As Integer)) As netDxf.Tables.Layer
        Dim colored = look.Color >= 2
        If Not part.IsHelper AndAlso Not colored Then Return netDxf.Tables.Layer.Default
        Dim name = If(part.IsHelper, HelperLayer, "GEO_" & If(look.Color < ColorNames.Length, ColorNames(look.Color), "VARV_" & look.Color.ToString(CultureInfo.InvariantCulture)))
        Dim layer As netDxf.Tables.Layer = Nothing
        If Not layers.TryGetValue(name, layer) Then
            layer = New netDxf.Tables.Layer(name) With {.Color = New AciColor(CShort(If(part.IsHelper, 8, If(look.Color <= 7, look.Color - 1, 9))))}
            layers(name) = layer
        End If
        Return layer
    End Function

    ' Sama tabel: 0 pidev, 1 kriips, 2 punktiir, 3 kriipspunkt; muu ("others") tuleb võõrast failist ja on siin kriipsjoon.
    Private Shared Function LinetypeOf(look As (Color As Integer, Linetype As Integer)) As netDxf.Tables.Linetype
        Select Case look.Linetype
            Case 0 : Return netDxf.Tables.Linetype.ByLayer
            Case 2 : Return netDxf.Tables.Linetype.Dot
            Case 3 : Return netDxf.Tables.Linetype.DashDot
            Case Else : Return netDxf.Tables.Linetype.Dashed
        End Select
    End Function

    ' ---- elemendid ----

    Private Shared Function AddLine(document As DxfDocument, body As List(Of String), part As Part, layers As Dictionary(Of String, netDxf.Tables.Layer), outline As Outline, loose As List(Of Line)) As Boolean
        Dim a, b As Vector2
        If body.Count < 2 OrElse Not PointAt(part, body(1), a, 0) OrElse Not PointAt(part, body(1), b, 1) Then Return False
        outline?.Add(a) : outline?.Add(b)
        If Vector2.Distance(a, b) < 0.000001 Then Return True
        Dim look = Attributes(body(0))
        Dim made As New Line(a, b) With {.Layer = LayerOf(layers, part, look), .Linetype = LinetypeOf(look)}
        document.Entities.Add(made)
        If outline IsNot Nothing AndAlso outline.IsClosed Then
            If Not part.IsHelper Then outline.Path.AddRange({a, b})
        ElseIf Not part.IsHelper AndAlso (look.Linetype <> 0 OrElse look.Color >= 2) Then
            loose.Add(made)
        End If
        Return True
    End Function

    Private Shared Function AddArc(document As DxfDocument, body As List(Of String), part As Part, layers As Dictionary(Of String, netDxf.Tables.Layer), outline As Outline) As Boolean
        Dim c, a, b As Vector2
        If body.Count < 3 OrElse Not PointAt(part, body(1), c, 0) OrElse Not PointAt(part, body(1), a, 1) OrElse Not PointAt(part, body(1), b, 2) Then Return False
        Dim turn = Numbers(body(2))
        If turn.Length = 0 OrElse turn(0) = 0 Then Return False
        Dim radius = Vector2.Distance(c, a)
        If radius < 0.000001 OrElse Math.Abs(radius - Vector2.Distance(c, b)) > Slack Then Return False
        Dim look = Attributes(body(0))
        Dim layer = LayerOf(layers, part, look), style = LinetypeOf(look)
        If Vector2.Distance(a, b) < 0.000001 Then
            document.Entities.Add(New Circle(c, radius) With {.Layer = layer, .Linetype = style})
            AddRound(outline, c, radius, 0, 360)
            AddPath(outline, part, c, radius, 0, 360)
            Return True
        End If
        If (turn(0) < 0) <> Mirrors(part.Matrix) Then
            Dim swap = a : a = b : b = swap
        End If
        Dim first = Degrees(c, a), last = Degrees(c, b)
        document.Entities.Add(New Arc(c, radius, first, last) With {.Layer = layer, .Linetype = style})
        outline?.Add(a) : outline?.Add(b)
        If last <= first Then last += 360
        AddRound(outline, c, radius, first, last)
        If (turn(0) < 0) <> Mirrors(part.Matrix) Then AddPath(outline, part, c, radius, last, first) Else AddPath(outline, part, c, radius, first, last)
        Return True
    End Function

    Private Shared Function AddCircle(document As DxfDocument, body As List(Of String), part As Part, layers As Dictionary(Of String, netDxf.Tables.Layer), outline As Outline) As Boolean
        Dim c As Vector2
        If body.Count < 3 OrElse Not PointAt(part, body(1), c) Then Return False
        Dim size = Numbers(body(2))
        If size.Length = 0 OrElse size(0) < 0.000001 Then Return False
        Dim look = Attributes(body(0))
        document.Entities.Add(New Circle(c, size(0)) With {.Layer = LayerOf(layers, part, look), .Linetype = LinetypeOf(look)})
        AddRound(outline, c, size(0), 0, 360)
        AddPath(outline, part, c, size(0), 0, 360)
        Return True
    End Function

    Private Shared Sub AddPath(outline As Outline, part As Part, c As Vector2, radius As Double, first As Double, last As Double)
        If outline Is Nothing OrElse Not outline.IsClosed OrElse part.IsHelper Then Return
        Dim steps = Math.Max(2, CInt(Math.Ceiling(Math.Abs(last - first) / 7.5)))
        For index = 0 To steps
            Dim angle = (first + (last - first) * index / steps) * Math.PI / 180
            outline.Path.Add(New Vector2(c.X + radius * Math.Cos(angle), c.Y + radius * Math.Sin(angle)))
        Next
    End Sub

    ' ---- paindejooned ----

    ' TruTopsi joonisel ei ole paindejoonel oma märki: töökojas joonistatakse see kriipsjoonega või värviliselt ja see läheb servast servani.
    ' Sellised jooned saavad paindejoonte kihi (muidu läheksid nad laserile lõikejoonteks); kokkuvõte ütleb, mitu neid on.
    Private Shared Function MarkBends(document As DxfDocument, outlines As List(Of Outline), loose As List(Of Line)) As Integer
        Dim loops = outlines.Where(Function(item) item.IsClosed AndAlso item.Path.Count >= 3).Select(Function(item) item.Path).ToList()
        If loose.Count = 0 OrElse loops.Count = 0 Then Return 0
        Dim layer As netDxf.Tables.Layer = Nothing
        Dim found = 0
        For Each line In loose
            Dim a As New Vector2(line.StartPoint.X, line.StartPoint.Y), b As New Vector2(line.EndPoint.X, line.EndPoint.Y)
            If Vector2.Distance(a, b) < 5 Then Continue For
            If EdgeDistance(loops, a) > EdgeGap OrElse EdgeDistance(loops, b) > EdgeGap Then Continue For
            ' Joon käib lehe sees, mitte mööda serva ega üle ava.
            If {0.25, 0.5, 0.75}.Any(Function(part)
                                         Dim p As New Vector2(a.X + (b.X - a.X) * part, a.Y + (b.Y - a.Y) * part)
                                         Return Not Inside(loops, p) OrElse EdgeDistance(loops, p) < 1
                                     End Function) Then Continue For
            If layer Is Nothing Then layer = New netDxf.Tables.Layer(BendLayer) With {.Color = AciColor.Yellow}
            line.Layer = layer
            If line.Linetype.IsByLayer Then line.Linetype = netDxf.Tables.Linetype.Dashed
            found += 1
        Next
        Return found
    End Function

    Private Shared Function EdgeDistance(loops As List(Of List(Of Vector2)), p As Vector2) As Double
        Dim best = Double.MaxValue
        For Each outline In loops
            For index = 0 To outline.Count - 1
                Dim a = outline(index), b = outline((index + 1) Mod outline.Count)
                Dim dx = b.X - a.X, dy = b.Y - a.Y, size = dx * dx + dy * dy
                Dim along = If(size > 0, Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / size, 0, 1), 0)
                Dim ex = a.X + dx * along - p.X, ey = a.Y + dy * along - p.Y
                best = Math.Min(best, Math.Sqrt(ex * ex + ey * ey))
            Next
        Next
        Return best
    End Function

    ' Paaris arv ületusi = väljas või avas.
    Private Shared Function Inside(loops As List(Of List(Of Vector2)), p As Vector2) As Boolean
        Dim result = False
        For Each outline In loops
            For index = 0 To outline.Count - 1
                Dim a = outline(index), b = outline((index + 1) Mod outline.Count)
                If (a.Y > p.Y) <> (b.Y > p.Y) AndAlso p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X Then result = Not result
            Next
        Next
        Return result
    End Function

    Private Shared Function Degrees(c As Vector2, p As Vector2) As Double
        Dim angle = Math.Atan2(p.Y - c.Y, p.X - c.X) * 180 / Math.PI
        Return If(angle < 0, angle + 360, angle)
    End Function

    ' Kaare äärmised punktid (0°, 90°, 180°, 270°), mis jäävad kaarele.
    Private Shared Sub AddRound(outline As Outline, c As Vector2, radius As Double, first As Double, last As Double)
        If outline Is Nothing Then Return
        For quarter = 0 To 7
            Dim angle = quarter * 90.0
            If angle < first OrElse angle > last Then Continue For
            outline.Add(New Vector2(c.X + radius * Math.Cos(angle * Math.PI / 180), c.Y + radius * Math.Sin(angle * Math.PI / 180)))
        Next
    End Sub

    ' TXT: "värv …", punkt, "kõrgus laiustegur kalle", "vahe pööre", "font … ridu", read (nende järel võib olla lisaridu, mis ei ole tekst).
    Private Shared Function AddText(document As DxfDocument, body As List(Of String), part As Part, layers As Dictionary(Of String, netDxf.Tables.Layer)) As Boolean
        Dim place As Vector2
        If body.Count < 6 OrElse Not PointAt(part, body(1), place) Then Return False
        Dim size = Numbers(body(2)), turn = Numbers(body(3)), kind = Numbers(body(4))
        If size.Length = 0 OrElse size(0) <= 0 OrElse kind.Length < 3 Then Return False
        Dim rows = body.Skip(5).Take(Math.Max(1, CInt(kind(2)))).Select(AddressOf PlainText).ToList()
        If rows.All(Function(row) row.Trim() = "") Then Return True
        Dim angle = If(turn.Length > 1, turn(1), 0)
        Dim layer = LayerOf(layers, part, Attributes(body(0)))
        Dim radians = angle * Math.PI / 180
        For index = 0 To rows.Count - 1
            If rows(index).Trim() = "" Then Continue For
            ' Järgmine rida on eelmise all (reavahe 1,5 × kõrgus).
            Dim down = index * 1.5 * size(0)
            document.Entities.Add(New netDxf.Entities.Text(rows(index).TrimEnd(), New Vector2(place.X + Math.Sin(radians) * down, place.Y - Math.Cos(radians) * down), size(0)) With {
                .Rotation = angle, .Layer = layer, .WidthFactor = If(size.Length > 1 AndAlso size(1) >= 0.01 AndAlso size(1) <= 100, size(1), 1)})
        Next
        Return True
    End Function

    ''' <summary>Paksus ja materjal tekstina kontuuri all, samal kihil ja kujul nagu Lehemeistri enda lahtilaotusel (t=8): nii loevad
    ''' selle Painutus, Joonestus ja Laserile ilma eraldi teeta ning kasutaja näeb, kust arv tuli.</summary>
    Friend Shared Sub AddStockNote(document As DxfDocument, thickness As Double, material As String)
        If Not (thickness > 0) AndAlso String.IsNullOrEmpty(material) Then Return
        Dim lines = document.Entities.Lines.ToList(), circles = document.Entities.Circles.ToList(), arcs = document.Entities.Arcs.ToList()
        Dim xs = lines.Select(Function(item) Math.Min(item.StartPoint.X, item.EndPoint.X)).Concat(circles.Select(Function(item) item.Center.X - item.Radius)).Concat(arcs.Select(Function(item) item.Center.X - item.Radius)).ToList()
        Dim ys = lines.Select(Function(item) Math.Min(item.StartPoint.Y, item.EndPoint.Y)).Concat(circles.Select(Function(item) item.Center.Y - item.Radius)).Concat(arcs.Select(Function(item) item.Center.Y - item.Radius)).ToList()
        If xs.Count = 0 Then Return
        Dim layer As New netDxf.Tables.Layer("Bend Dimensions")
        If thickness > 0 Then document.Entities.Add(New MText("t=" & thickness.ToString("0.##", CultureInfo.InvariantCulture), New Vector2(xs.Min(), ys.Min() - 12), 3.5) With {.Layer = layer})
        If Not String.IsNullOrEmpty(material) Then document.Entities.Add(New MText(material, New Vector2(xs.Min(), ys.Min() - 18), 2.5) With {.Layer = layer})
    End Sub

    ' DXF-ist jäänud koodid: \A1; ja \U+0432.
    Private Shared Function PlainText(row As String) As String
        Dim result = RegularExpressions.Regex.Replace(row, "\\U\+([0-9A-Fa-f]{4})", Function(match) ChrW(Convert.ToInt32(match.Groups(1).Value, 16)))
        Return RegularExpressions.Regex.Replace(result, "\\A[0-2];", "")
    End Function
End Class
