Imports System.Globalization
Imports System.Text
Imports UglyToad.PdfPig.Core

' Kõverateks teisendatud tekst PDF-is (CAD-i eksport ilma fondita, nt ODA PDF Export / Onshape): iga täht on üks täidetud tee.
' Tähed loetakse joonistamise järjekorras ridadeks (sama kiht, sarnane kõrgus, väike vahe), rea suund tuleb tähtede järjestusest
' (ka pööratud tekst). Iga täht rasterdatakse rea raamistikus 8×12 võrguks ja võrreldakse mallidega (lihtne sans-serif font:
' numbrid, punkt, koma, kraad, sulud, koolon, miinus, x ja suurtähed, mida paindemärked ja nurgatempel vajavad).
Public Class OutlineTextLine
    Public Property Text As String = ""
    Public Property Layer As String = ""
    ''' <summary>Rea algus (esimese tähe vasak alumine nurk rea raamistikus) PDF-i punktides.</summary>
    Public Property X As Double
    Public Property Y As Double
    ''' <summary>Lugemissuund (ühikvektor).</summary>
    Public Property DirX As Double = 1
    Public Property DirY As Double
    ''' <summary>Suurtähe kõrgus punktides.</summary>
    Public Property Height As Double
    Public Property MinX As Double
    Public Property MinY As Double
    Public Property MaxX As Double
    Public Property MaxY As Double
    ''' <summary>Halvima tähe kaugus mallist (0 = täpne, üle 0,3 = ebakindel).</summary>
    Public Property WorstDistance As Double

    Public ReadOnly Property CenterX As Double
        Get
            Return (MinX + MaxX) / 2
        End Get
    End Property
    Public ReadOnly Property CenterY As Double
        Get
            Return (MinY + MaxY) / 2
        End Get
    End Property
End Class

Public Module PdfOutlineText
    Friend Const GridW As Integer = 8
    Friend Const GridH As Integer = 12
    Private Const Sub3 As Integer = 3

    Friend Class Glyph
        Public Loops As New List(Of List(Of (X As Double, Y As Double)))
        Public Layer As String = ""
        Public MinX, MinY, MaxX, MaxY As Double
        Public ReadOnly Property CX As Double
            Get
                Return (MinX + MaxX) / 2
            End Get
        End Property
        Public ReadOnly Property CY As Double
            Get
                Return (MinY + MaxY) / 2
            End Get
        End Property
        Public ReadOnly Property Size As Double
            Get
                Return Math.Max(MaxX - MinX, MaxY - MinY)
            End Get
        End Property
    End Class

    ''' <summary>Kõverateks teisendatud tekstiread kihtidega teedest. Ainult kihtidel, mille nimi vastab filtrile (Nothing = kõik).</summary>
    Public Function Read(paths As IEnumerable(Of PdfLayeredPath), Optional layerFilter As Func(Of String, Boolean) = Nothing) As List(Of OutlineTextLine)
        Dim glyphs As New List(Of Glyph)
        For Each item In paths
            If item.Path.IsClipping OrElse Not item.Path.IsFilled Then Continue For
            If layerFilter IsNot Nothing AndAlso Not layerFilter(item.Layer) Then Continue For
            Dim g As New Glyph With {.Layer = item.Layer}
            For Each subpath In item.Path
                Dim pts = PdfImporter.Flatten(subpath, 1.0, 0.02)
                If pts.Count >= 3 Then g.Loops.Add(pts)
            Next
            If g.Loops.Count = 0 OrElse g.Loops.Count > 4 Then Continue For
            ' Mõõdunoole ots (täidetud kolmnurk) ei ole täht: see lõhuks rea ("(2)" noolte vahel).
            If g.Loops.Count = 1 AndAlso g.Loops(0).Distinct().Count() <= 3 Then Continue For
            Dim all = g.Loops.SelectMany(Function(l) l).ToList()
            g.MinX = all.Min(Function(p) p.X) : g.MaxX = all.Max(Function(p) p.X)
            g.MinY = all.Min(Function(p) p.Y) : g.MaxY = all.Max(Function(p) p.Y)
            If g.Size < 0.3 OrElse g.Size > 60 Then Continue For
            glyphs.Add(g)
        Next
        Return Lines(glyphs)
    End Function

    ''' <summary>Lehe kõveratekst ühe tekstina (PdfImporter.PlainText, kui lehel tähti ei ole). Ebakindlad tähed jäetakse välja.
    ''' Lõikevaate viitemõõt ainult paksusega (Onshape'i lehtmetalli joonis: "(2)" lõikes A-A) lisatakse kujul "t= 2", kui see on
    ''' joonisel ainus selline (muud sulgudes arvud on üldmõõdud või koguse märked "(16X)").</summary>
    Public Function PageText(document As UglyToad.PdfPig.PdfDocument, page As UglyToad.PdfPig.Content.Page) As String
        Dim layered = PdfLayers.Read(document, page)
        ' Ainult kihtidega CAD-i eksport (ODA/Onshape): kihita tekstita PDF (skaneering, viirutused) jääb nagu enne.
        If layered Is Nothing OrElse Not layered.Any(Function(p) p.Layer.Length > 0) Then Return ""
        If Not layered.Any(Function(p) p.Path.IsFilled AndAlso Not p.Path.IsClipping) Then Return ""
        Dim lines = Read(layered)
        Dim parts = lines.Select(Function(l) l.Text.Replace("?"c, " "c).Trim()).Where(Function(t) t.Length > 0).ToList()
        Dim thin = lines.Select(Function(l) RegularExpressions.Regex.Match(l.Text.Trim(), "^\((?<t>\d{1,2}(?:\.\d+)?)\)$")).
            Where(Function(m) m.Success).Select(Function(m) m.Groups("t").Value).Distinct().ToList()
        If thin.Count = 1 Then
            Dim t = Double.Parse(thin(0), CultureInfo.InvariantCulture)
            If t >= 0.3 AndAlso t <= 30 Then parts.Add("t= " & thin(0))
        End If
        Return String.Join(" ", parts)
    End Function

    ' Järjestikused tähed samal kihil, mille vahe on alla rea kõrguse, on üks rida.
    Private Function Lines(glyphs As List(Of Glyph)) As List(Of OutlineTextLine)
        Dim result As New List(Of OutlineTextLine)
        Dim current As New List(Of Glyph)
        Dim flush = Sub()
                        If current.Count > 0 Then
                            Dim line = Recognize(current)
                            If line IsNot Nothing Then result.Add(line)
                        End If
                        current = New List(Of Glyph)
                    End Sub
        For Each g In glyphs
            If current.Count > 0 Then
                Dim last = current.Last()
                Dim big = current.Max(Function(q) q.Size)
                Dim gap = Math.Max(Math.Max(g.MinX - last.MaxX, last.MinX - g.MaxX), Math.Max(g.MinY - last.MaxY, last.MinY - g.MaxY))
                Dim sameSize = g.Size <= 2.2 * big AndAlso (g.Size >= 0.12 * big)
                If g.Layer <> last.Layer OrElse Not sameSize OrElse gap > 0.9 * Math.Max(big, g.Size) Then flush()
            End If
            current.Add(g)
        Next
        flush()
        Return result
    End Function

    Private Function Recognize(glyphs As List(Of Glyph)) As OutlineTextLine
        ' Lugemissuund: esimese ja viimase suure tähe keskpunktist; üks täht → vaakasuund.
        Dim big = glyphs.Max(Function(g) g.Size)
        Dim tall = glyphs.Where(Function(g) g.Size >= 0.55 * big).ToList()
        Dim dx = 1.0, dy = 0.0
        If tall.Count >= 2 Then
            Dim a = tall.First(), b = tall.Last()
            Dim len = Math.Sqrt((b.CX - a.CX) ^ 2 + (b.CY - a.CY) ^ 2)
            If len > 0.3 * big Then dx = (b.CX - a.CX) / len : dy = (b.CY - a.CY) / len
        End If
        ' Telgedega joondatud tekst: suund ümardatakse (pööratud tekst on CAD-is enamasti 90° kaupa).
        For Each axis In {(1.0, 0.0), (0.0, 1.0), (-1.0, 0.0), (0.0, -1.0)}
            If dx * axis.Item1 + dy * axis.Item2 > 0.995 Then dx = axis.Item1 : dy = axis.Item2
        Next
        Dim ux = dx, uy = dy, vx = -dy, vy = dx
        Dim frame = Function(p As (X As Double, Y As Double)) (U:=p.X * ux + p.Y * uy, V:=p.X * vx + p.Y * vy)
        Dim boxes = glyphs.Select(Function(g)
                                      Dim pts = g.Loops.SelectMany(Function(l) l).Select(frame).ToList()
                                      Return (U0:=pts.Min(Function(p) p.U), U1:=pts.Max(Function(p) p.U), V0:=pts.Min(Function(p) p.V), V1:=pts.Max(Function(p) p.V))
                                  End Function).ToList()
        ' Rea kõrgus ja alusjoon: suurte tähtede kõrguse ja alumise serva mediaan.
        Dim heights = boxes.Select(Function(b) b.V1 - b.V0).ToList()
        Dim maxH = heights.Max()
        Dim tallIdx = Enumerable.Range(0, boxes.Count).Where(Function(i) heights(i) >= 0.7 * maxH).ToList()
        Dim h = Median(tallIdx.Select(Function(i) heights(i)))
        Dim baseV = Median(tallIdx.Select(Function(i) boxes(i).V0))
        If Not (h > 0) Then Return Nothing
        Dim text As New StringBuilder
        Dim worst = 0.0
        For i = 0 To glyphs.Count - 1
            Dim b = boxes(i)
            If i > 0 AndAlso b.U0 - boxes(i - 1).U1 > 0.45 * h Then text.Append(" "c)
            Dim distance As Double
            text.Append(Classify(glyphs(i), b.U0, b.U1, b.V0, b.V1, baseV, h, frame, distance))
            worst = Math.Max(worst, distance)
        Next
        Dim line As New OutlineTextLine With {.Text = text.ToString().Replace("·.", ":").Replace(".·", ":").Replace("·", ":"), .Layer = glyphs(0).Layer, .DirX = ux, .DirY = uy, .Height = h, .WorstDistance = worst,
            .MinX = glyphs.Min(Function(g) g.MinX), .MinY = glyphs.Min(Function(g) g.MinY), .MaxX = glyphs.Max(Function(g) g.MaxX), .MaxY = glyphs.Max(Function(g) g.MaxY)}
        Dim u0 = boxes(0).U0
        line.X = u0 * ux + baseV * vx : line.Y = u0 * uy + baseV * vy
        Return line
    End Function

    Private Function Median(values As IEnumerable(Of Double)) As Double
        Dim sorted = values.OrderBy(Function(v) v).ToList()
        If sorted.Count = 0 Then Return Double.NaN
        Return sorted(sorted.Count \ 2)
    End Function

    ' Väikesed märgid asendi järgi, muud võrgu mallist.
    Private Function Classify(g As Glyph, u0 As Double, u1 As Double, v0 As Double, v1 As Double, baseV As Double, h As Double,
                              frame As Func(Of (X As Double, Y As Double), (U As Double, V As Double)), ByRef distance As Double) As String
        distance = 0
        Dim relH = (v1 - v0) / h, relW = (u1 - u0) / h
        Dim top = (v1 - baseV) / h, bottom = (v0 - baseV) / h
        If relH < 0.3 AndAlso relW < 0.3 AndAlso top < 0.3 Then Return "."
        ' Kooloni ülemine punkt (koolon võib olla kaks eraldi teed); Recognize liidab selle alumise punktiga.
        If relH < 0.3 AndAlso relW < 0.3 AndAlso bottom > 0.3 AndAlso top < 0.9 Then Return "·"
        If relH < 0.45 AndAlso relW < 0.5 AndAlso bottom > 0.45 AndAlso g.Loops.Count = 2 Then Return "°"
        If relH < 0.2 AndAlso bottom > 0.2 AndAlso top < 0.75 Then Return "-"
        If relH < 0.45 AndAlso top < 0.3 AndAlso bottom < -0.05 Then Return ","
        If relH < 0.85 AndAlso relW < 0.3 AndAlso bottom > -0.05 AndAlso top < 0.9 AndAlso g.Loops.Count = 2 AndAlso top > 0.45 Then Return ":"
        Dim grid = Raster(g, u0, u1, v0, v1, frame)
        Dim best = "?"
        Dim bestD = Double.MaxValue
        For Each t In Templates
            ' Kõrguse ja laiuse suhe peab sobima (1 vs l, sulud vs I).
            Dim d = 0.0
            For k = 0 To grid.Length - 1
                d += Math.Abs(grid(k) - t.Grid(k))
            Next
            d /= grid.Length
            d += 0.5 * Math.Abs(relW / relH - t.Aspect) / Math.Max(0.2, t.Aspect)
            d += If(g.Loops.Count = t.Loops, 0, 0.15)
            If d < bestD Then bestD = d : best = t.Name
        Next
        distance = bestD
        Return If(bestD <= 0.35, best, "?")
    End Function

    ''' <summary>Tähe kate võrgus (0…1), rida ülevalt alla, veerg vasakult paremale, paaritu-paaris reegliga.</summary>
    Friend Function Raster(g As Glyph, u0 As Double, u1 As Double, v0 As Double, v1 As Double,
                           frame As Func(Of (X As Double, Y As Double), (U As Double, V As Double))) As Double()
        Dim loops = g.Loops.Select(Function(l) l.Select(frame).ToList()).ToList()
        Dim grid(GridW * GridH - 1) As Double
        Dim w = Math.Max(u1 - u0, 0.000001), hh = Math.Max(v1 - v0, 0.000001)
        For r = 0 To GridH - 1
            For c = 0 To GridW - 1
                Dim hits = 0
                For sy = 0 To Sub3 - 1
                    For sx = 0 To Sub3 - 1
                        Dim u = u0 + (c + (sx + 0.5) / Sub3) / GridW * w
                        Dim v = v1 - (r + (sy + 0.5) / Sub3) / GridH * hh
                        Dim inside = False
                        For Each l In loops
                            Dim j = l.Count - 1
                            For i = 0 To l.Count - 1
                                If (l(i).V > v) <> (l(j).V > v) AndAlso u < (l(j).U - l(i).U) * (v - l(i).V) / (l(j).V - l(i).V) + l(i).U Then inside = Not inside
                                j = i
                            Next
                        Next
                        If inside Then hits += 1
                    Next
                Next
                grid(r * GridW + c) = hits / (Sub3 * Sub3)
            Next
        Next
        Return grid
    End Function

    ''' <summary>Malli tähe kontuur (sünteetiliste kontrollide jaoks): võrgu täidetud lahtrite (kate ≥ 0,3, et peenikesed kaldjooned, nt W, jääksid ühte tükki) piir silmustena,
    ''' kõrgus 1, laius malli laiuse ja kõrguse suhe; alumine vasak nurk (0, 0). Nothing, kui malli ei ole.</summary>
    Public Function TemplateOutline(name As String) As List(Of List(Of (X As Double, Y As Double)))
        Dim t = Templates.FirstOrDefault(Function(q) q.Name = name)
        If t Is Nothing Then Return Nothing
        Dim filled = Function(r As Integer, c As Integer) r >= 0 AndAlso r < GridH AndAlso c >= 0 AndAlso c < GridW AndAlso t.Grid(r * GridW + c) >= 0.3
        ' Suunatud servad (täidetud lahter vasakul): võrgu tipp (veerg, rida alt üles).
        Dim edges As New Dictionary(Of (Integer, Integer), List(Of (Integer, Integer)))
        Dim addEdge = Sub(a As (Integer, Integer), b As (Integer, Integer))
                          If Not edges.ContainsKey(a) Then edges(a) = New List(Of (Integer, Integer))
                          edges(a).Add(b)
                      End Sub
        For r = 0 To GridH - 1
            For c = 0 To GridW - 1
                If Not filled(r, c) Then Continue For
                Dim y0 = GridH - 1 - r, y1 = GridH - r
                If Not filled(r + 1, c) Then addEdge((c, y0), (c + 1, y0))
                If Not filled(r, c + 1) Then addEdge((c + 1, y0), (c + 1, y1))
                If Not filled(r - 1, c) Then addEdge((c + 1, y1), (c, y1))
                If Not filled(r, c - 1) Then addEdge((c, y1), (c, y0))
            Next
        Next
        Dim loops As New List(Of List(Of (X As Double, Y As Double)))
        Do While edges.Count > 0
            Dim start = edges.Keys.First()
            Dim current = start
            Dim ring As New List(Of (X As Double, Y As Double))
            Do
                ring.Add((current.Item1 / GridW * t.Aspect, current.Item2 / GridH))
                Dim targets = edges(current)
                Dim nextPoint = targets(targets.Count - 1)
                targets.RemoveAt(targets.Count - 1)
                If targets.Count = 0 Then edges.Remove(current)
                current = nextPoint
            Loop Until current.Equals(start)
            loops.Add(ring)
        Loop
        Return loops
    End Function

    Friend Class Template
        Public Name As String
        Public Aspect As Double
        Public Loops As Integer
        Public Grid As Double()
    End Class

    Friend ReadOnly Templates As List(Of Template) = BuildTemplates()

    ' Mallid: kate 0…9 (rida ülevalt alla, 8 veergu × 12 rida), laiuse ja kõrguse suhe, silmuste arv (O, 0, 6, 9, 4, A, D, P, R = 2; 8, B, Ø = 3).
    ' Tavaline sans-serif CAD-i font (sama kuju on ODA/Onshape'i ekspordis); väikesed märgid (. , ° - :) tuntakse asendi järgi.
    Private Function BuildTemplates() As List(Of Template)
        Dim list As New List(Of Template)
        Dim Add = Sub(name As String, aspect As Double, loops As Integer, cells As String)
                      list.Add(New Template With {.Name = name, .Aspect = aspect, .Loops = loops,
                               .Grid = cells.Select(Function(ch) (AscW(ch) - AscW("0"c)) / 9.0).ToArray()})
                  End Sub
        Add("0", 0.65, 2, "017996101873388059100194760000669600006995000069940000699600006966000067491001941873378101799710")
        Add("1", 0.37, 1, "000048990159979969951699030006990000069900000699000006990000069900000699000006990000069900000699")
        Add("2", 0.65, 1, "047996106843388111000193000000940000029200000870000068100006810000681000068100006943333399999999")
        Add("3", 0.64, 1, "158997306743369210000096000000950000069100679710003368810000008700000069000000787433379358999620")
        Add("4", 0.74, 2, "000029300000883000057630001918300074093004800930182009306500093099999999333339530000093000000930")
        Add("5", 0.62, 1, "399999903933333039000000590000006833320059879971000003950000006900000069000000877433389258998610")
        Add("5", 0.64, 1, "029866640393666706700000066000000963200008999950000004950000006900000069100000779633379226999720")
        Add("6", 0.64, 2, "002699900396333019400000580000007603330097876881981001869600005986000059581000771873369301699730")
        Add("7", 0.67, 1, "999999993333337800000194000005800000195000004910000085000004910000087000002920000077000002940000")
        Add("8", 0.64, 3, "037997302963369269000096590000951871168101899700068459605810018594000049950000585942249504799740")
        Add("9", 0.64, 2, "037996103963378177000185950000689600006968100189188678790033306700000085000004910333693009996200")
        Add("A", 0.89, 2, "000660000009900000277200005555000073370001900910036006300699996009333490380000835500006583000038")
        Add("B", 0.70, 3, "999996309533379293000096930000959300039299999920953337829300007893000069930000789533379499999740")
        Add("C", 0.74, 1, "003799850595335529400000680000008500000093000000930000009500000067000000293000000695334400489984")
        Add("D", 0.80, 2, "999974009533596093000392930000769300004993000039930000399300004893000076930003929533696099997300")
        Add("E", 0.56, 1, "999999999733333396000000960000009600000099999996973333329600000096000000960000009733333399999999")
        Add("F", 0.56, 1, "999999999733333396000000960000009600000097333332999999969600000096000000960000009600000096000000")
        Add("G", 0.81, 1, "003799730595335529300000670000008300000093001333930039999300003966000039392000390695335900589985")
        Add("H", 0.76, 1, "930000399300003993000039930000399300003999999999953333599300003993000039930000399300003993000039")
        Add("I", 0.36, 1, "999999990049940000399300003993000039930000399300003993000039930000399300003993000049940099999999")
        Add("K", 0.73, 1, "930002939300186093007600930681009348100096970000995930009406810093018600930039309300068193000186")
        Add("L", 0.56, 1, "960000009600000096000000960000009600000096000000960000009600000096000000960000009733333399999999")
        Add("M", 1.00, 1, "960000699800008998100179963003599360063991800809908117099063350990366309901880099008600990064009")
        Add("N", 0.79, 1, "970000399920003995700039919400399158003993184039930481399300853993004919930008599300029993000079")
        Add("O", 0.90, 2, "016996100873378048000084640000469300003992000019920000199300003964000046480000840873378001699610")
        Add("P", 0.64, 2, "999996209733479396000088960000699600007896001594999998409733200096000000960000009600000096000000")
        Add("R", 0.71, 2, "999985009533596093000490930003909300049095334950999993009301940093005810930018509300049193000087")
        Add("S", 0.61, 1, "037999633973346368000000680000004961000005996200001489710000039700000069000000787533379368999620")
        Add("T", 0.75, 1, "999999993337733300066000000660000006600000066000000660000006600000066000000660000006600000066000")
        Add("U", 0.76, 1, "930000399300003993000039930000399300003993000039930000399300003993000039670000762963369202799720")
        Add("W", 1.27, 1, "900540097006600761076016530670353316603336345363063333600761267007600670066006600560065003500630")
        Add("X", 0.91, 1, "591000851950049105910850019549100059850000199100001992000078770002944920078008702940049278000087")
        Add("Ø", 0.85, 3, "004664420686689138100592650028469300733992027029910820299346003965810046495001821986686024466400")
        Add("(", 0.27, 1, "000169820039960003996000299800006994000099900000999000007993000029970000069960000049960000027972")
        Add(")", 0.27, 1, "279710000069940000069950000079920000399600000999000009990000499700008992000699300069930028951000")
        Add("+", 0.97, 1, "000660000006600000066000000660000006600099999999999999990006600000066000000660000006600000066000")
        Add("a", 0.78, 2, "026998500786679502000088000000690000017903799999397331698800006996000079980003995976695905997226")
        Add("e", 0.82, 2, "005997100696688129300195680000778600006999999999973333339600000068000000296000020697668600589962")
        Add("n", 0.83, 1, "623798509697689499300187980000699600006996000069960000699600006996000069960000699600006996000069")
        Add("r", 0.57, 1, "660159999918976699871000998000009940000099300000993000009930000099300000993000009930000099300000")
        Add("t", 0.48, 1, "004900000089000047996666339933330099000000990000009900000099000000990000009910000079833300159997")
        Add("f", 0.49, 1, "000589960059512200990000139933206699664000990000009900000099000000990000009900000099000000990000")
        Add("h", 0.60, 1, "960000009600000096000000961465209796679399100078960000699600006996000069960000699600006996000069")
        Add("p", 0.60, 2, "935997309841269297000087950000699400006996000068981001959696698093133300930000009300000093000000")
        Add("y", 0.66, 1, "760000674910009409400490057007600192192000754800003874000008910000067000001930001168000099710000")
        Return list
    End Function
End Module
