Imports System.Globalization
Imports System.IO
Imports System.Text.RegularExpressions

Public Partial Class Drawing
    ' Keep keywords explicit: arbitrary drawing text must not become a part label.
    ' Longer words come before abbreviations; Unicode boundaries prevent substring matches.
    Private Const PositionKeywords As String = "POSITSIOON|POSITION|POSITIO|ПОЗИЦИЯ|ПОЗИЦІЯ|ПОЗИЦ|POZĪCIJA|POZICIJA|POZYCJA|ПОЗ|POZ|POS"
    Private Const ThicknessKeywords As String = "THICKNESS|PAKSUS|ТОЛЩИНА|ТОЛЩ|ТОВЩИНА|DICKE|STÄRKE|STAERKE|PAKSUUS|VAHVUUS|TJOCKLEK|BIEZUMS|STORIS|GRUBOŚĆ|GRUBOSC"
    Private Const QuantityKeywords As String = "QUANTITY|Q['’]?TY|KOGUS|КОЛИЧЕСТВО|КОЛ\s*[-.]?\s*ВО|КІЛЬКІСТЬ|ANZAHL|MENGE|MÄÄRÄ|MAARA|LUKUMÄÄRÄ|ANTAL|DAUDZUMS|SKAITS|KIEKIS|ILOŚĆ|ILOSC"
    Private Const QuantityUnits As String = "TÜKKI|TÜKK|TUKKI|TUKK|TK|ШТУКИ|ШТУКА|ШТУК|ШТ|PCS|PC|PIECES|PIECE|STÜCK|STUECK|STK|KPL|ST|GAB|VNT|SZT"
    Private Const NumericValue As String = "[+\-−]?[0-9]+(?:[.,][0-9]+)?"
    Private Const NumericEnd As String = "(?![\p{L}\p{Nd}\p{M}.,/+\-−_])"
    Private Const QuantityKey As String = "(?<![\p{L}\p{Nd}\p{M}_])(?:" & QuantityKeywords & ")\.?(?:\s*[:=]\s*|\s+)"
    Private Const ThicknessKey As String = "(?<![\p{L}\p{Nd}\p{M}_])(?:(?:" & ThicknessKeywords & ")\.?(?:\s*[:=]\s*|\s+)|(?:S|С)\s*[:=]\s*)"
    Private Const LabelOptions As RegexOptions = RegexOptions.IgnoreCase Or RegexOptions.CultureInvariant
    Private Shared ReadOnly PositionPattern As New Regex("(?<![\p{L}\p{Nd}\p{M}_])(?:" & PositionKeywords & ")\.?\s*[:=]?\s*(?:(?:NR|NO|N)\.?\s*|[№#]\s*)?([0-9]+(?:[/._-][0-9]+)*[\p{L}]?)(?![\p{L}\p{Nd}\p{M}]|[/._+\-][\p{L}\p{Nd}\p{M}])", LabelOptions)
    Private Shared ReadOnly ThicknessKeyPattern As New Regex(ThicknessKey, LabelOptions)
    ' Tühi paksuse märge (THICKNESS= rea lõpus) on puuduv paksus, mitte vigane (J6: detail läheb kausta "Paksuseta"). Kui märksõnale järgneb
    ' arv ka pärast tühikuid või reavahetusi (MTEXT \P), on see paksus nagu 1.3.0-s (ThicknessPattern), mitte tühi märge.
    Private Shared ReadOnly EmptyThicknessPattern As New Regex(ThicknessKey & "(?=[ \t]*(?:\r?\n|$))(?!\s*" & NumericValue & ")", LabelOptions)
    Private Shared ReadOnly ThicknessPattern As New Regex(ThicknessKey & "(" & NumericValue & ")(?:\s*(?:MM|ММ))?" & NumericEnd & "(?!\s*(?:(?:IN(?:CH(?:ES)?)?|CM|СМ|M|М)\b|[""″]))", LabelOptions)
    Private Shared ReadOnly QuantityPattern As New Regex("(?<![\p{L}\p{Nd}\p{M}.,+\-−])(" & NumericValue & ")\s*(?:" & QuantityUnits & ")\.?(?![\p{L}\p{Nd}\p{M}_])", LabelOptions)
    Private Shared ReadOnly NamedQuantityKeyPattern As New Regex(QuantityKey, LabelOptions)
    Private Shared ReadOnly NamedQuantityPattern As New Regex(QuantityKey & "(" & NumericValue & ")" & NumericEnd, LabelOptions)

    Private Shared Function EntityText(e As Entity) As String
        Return PlainText(String.Concat(e.Data.Where(Function(item) item.Code = 1 OrElse item.Code = 3).Select(Function(item) item.Value)))
    End Function
    ' Kas joonisel on detailide sildid (PART_NAME või positsioonimärge). Alates sildita režiimist (1.6.0) ei otsusta see enam, kas joonis
    ' läheb eraldajasse: eraldaja võtab iga joonise (Drawing.Mode). Jääb teabeks ja kontrollidele.
    Public Shared Function HasDetailLabels(filename As String) As Boolean
        Dim document As netDxf.DxfDocument
        Try
            document = DxfStructureCheck.Load(NetDxfInput(ReadInputBytes(filename)))
        Catch ex As netDxf.IO.DxfVersionNotSupportedException
            document = Nothing
        End Try
        ' netDxf ei loe kõike, mida eraldaja loeb (ainult ENTITIES-sektsiooniga või R12 DXF, tundmatu koodilehe nimi, ploki SPLINE):
        ' siis otsustab eraldaja ise.
        If document Is Nothing Then Return New Drawing(filename).Mode <> DrawingMode.Unlabelled
        Dim labels = document.Entities.Texts.Select(Function(item) item.Value).Concat(document.Entities.MTexts.Select(Function(item) item.Value))
        Return labels.Any(Function(value)
                              Dim text = PlainText(value).Normalize(System.Text.NormalizationForm.FormC)
                              Return text.Contains("PART_NAME", StringComparison.OrdinalIgnoreCase) OrElse PositionPattern.IsMatch(text)
                          End Function)
    End Function
    Private Shared Function TryParseThickness(text As String, ByRef thickness As String) As Boolean
        thickness = Nothing
        Dim values As New List(Of Decimal)
        Dim matches = ThicknessPattern.Matches(text)
        If ThicknessKeyPattern.Matches(text).Count - EmptyThicknessPattern.Matches(text).Count <> matches.Count Then Return False
        For Each match As Match In matches
            Dim value As Decimal
            If Not Decimal.TryParse(match.Groups(1).Value.Replace(",", "."), NumberStyles.Number, CultureInfo.InvariantCulture, value) OrElse value <= 0 Then Return False
            values.Add(value)
        Next
        Dim distinct = values.Distinct().ToList()
        If distinct.Count > 1 Then Return False
        If distinct.Count = 1 Then thickness = distinct(0).ToString("0.############################", CultureInfo.InvariantCulture)
        Return True
    End Function
    Private Shared Function ParseThickness(text As String) As String
        Dim thickness As String = Nothing
        If Not TryParseThickness(text, thickness) Then Return Nothing
        Return thickness
    End Function
    Private Shared Function TryParseQuantity(text As String, ByRef quantity As Integer) As Boolean
        quantity = 0
        Dim values As New List(Of Integer)
        Dim namedMatches = NamedQuantityPattern.Matches(text)
        If NamedQuantityKeyPattern.Matches(text).Count <> namedMatches.Count Then Return False
        For Each match As Match In QuantityPattern.Matches(text).Cast(Of Match)().Concat(namedMatches.Cast(Of Match)())
            Dim value As Integer
            If Not Integer.TryParse(match.Groups(1).Value, value) OrElse value <= 0 Then Return False
            values.Add(value)
        Next
        Dim distinct = values.Distinct().ToList()
        If distinct.Count <> 1 Then Return False
        quantity = distinct(0)
        Return True
    End Function
    ' Neljast telgedega paralleelsest LINE-ist kokku pandud ristkülikud mudeliruumis, iga ristkülik sünteetilise suletud LWPOLYLINE-ina
    ' (kiht ülemise joone kiht). Kasutatakse tabelilahtri raamina, kui polüjoon-raami ei ole (lahti võetud plokid, Explode). Lahtrid
    ' leitakse joonte paaridest, mitte ühendatud rühmadest: tabeli võrgustikus jagavad naaberlahtrid otspunkte ja rühm oleks kogu tabel.
    Private Function LineRectangles() As List(Of Entity)
        Dim result As New List(Of Entity)
        Dim key = Function(value As Double) CLng(Math.Round(value / 0.02))
        Dim horizontals As New Dictionary(Of (Long, Long), List(Of (Y As Double, Layer As String)))
        Dim verticals As New HashSet(Of (Long, Long, Long))
        For Each e In entities
            If e.Kind <> "LINE" OrElse e.InPaperSpace Then Continue For
            Dim v = e.Ends()
            Dim dx = Math.Abs(v(1).X - v(0).X), dy = Math.Abs(v(1).Y - v(0).Y)
            If dy <= 0.01 AndAlso dx > 0.01 Then
                Dim k = (key(Math.Min(v(0).X, v(1).X)), key(Math.Max(v(0).X, v(1).X)))
                If Not horizontals.ContainsKey(k) Then horizontals(k) = New List(Of (Y As Double, Layer As String))
                horizontals(k).Add((v(0).Y, e.Layer))
            ElseIf dx <= 0.01 AndAlso dy > 0.01 Then
                verticals.Add((key(v(0).X), key(Math.Min(v(0).Y, v(1).Y)), key(Math.Max(v(0).Y, v(1).Y))))
            End If
        Next
        Dim n = Function(value As Double) value.ToString("R", CultureInfo.InvariantCulture)
        For Each entry In horizontals
            Dim ys = entry.Value.OrderBy(Function(item) item.Y).ToList()
            If ys.Count < 2 OrElse ys.Count > 400 Then Continue For
            For a = 0 To ys.Count - 2
                For b = a + 1 To ys.Count - 1
                    Dim y0 = ys(a).Y, y1 = ys(b).Y
                    If y1 - y0 <= 0.01 Then Continue For
                    If Not verticals.Contains((entry.Key.Item1, key(y0), key(y1))) OrElse Not verticals.Contains((entry.Key.Item2, key(y0), key(y1))) Then Continue For
                    Dim x0 = entry.Key.Item1 * 0.02, x1 = entry.Key.Item2 * 0.02
                    Dim frame As New Entity
                    frame.Data.Add(New Pair(0, "LWPOLYLINE"))
                    frame.Data.Add(New Pair(8, ys(b).Layer))
                    frame.Data.Add(New Pair(70, "1"))
                    frame.Data.Add(New Pair(10, n(x0))) : frame.Data.Add(New Pair(20, n(y0)))
                    frame.Data.Add(New Pair(10, n(x1))) : frame.Data.Add(New Pair(20, n(y0)))
                    frame.Data.Add(New Pair(10, n(x1))) : frame.Data.Add(New Pair(20, n(y1)))
                    frame.Data.Add(New Pair(10, n(x0))) : frame.Data.Add(New Pair(20, n(y1)))
                    result.Add(frame)
                Next
            Next
        Next
        Return result
    End Function

    Private Shared Function IsTableRectangle(e As Entity) As Boolean
        If e.Kind <> "LWPOLYLINE" OrElse (CInt(e.Number(70)) And 1) <> 1 Then Return False
        If e.Data.Any(Function(item) item.Code = 42 AndAlso Math.Abs(Double.Parse(item.Value, CultureInfo.InvariantCulture)) > 0.000000001) Then Return False
        Dim vertices = e.Ends()
        If vertices.Count = 5 AndAlso Math.Abs(vertices(0).X - vertices(4).X) < 0.01 AndAlso Math.Abs(vertices(0).Y - vertices(4).Y) < 0.01 Then vertices.RemoveAt(4)
        If vertices.Count <> 4 Then Return False
        Dim b = e.Bounds()
        If b.Area <= 0 Then Return False
        For i = 0 To 3
            Dim p = vertices(i), q = vertices((i + 1) Mod 4)
            If Math.Abs(p.X - q.X) > 0.01 AndAlso Math.Abs(p.Y - q.Y) > 0.01 Then Return False
            If Math.Min(Math.Abs(p.X - b.MinX), Math.Abs(p.X - b.MaxX)) > 0.01 OrElse Math.Min(Math.Abs(p.Y - b.MinY), Math.Abs(p.Y - b.MaxY)) > 0.01 Then Return False
        Next
        Return True
    End Function
    Private Sub AnalyzePositionDrawing()
        Dim texts = entities.Where(Function(e) {"TEXT", "MTEXT"}.Contains(e.Kind) AndAlso Not e.InPaperSpace).ToList()
        For Each label In texts
            Dim text = EntityText(label)
            Dim names = PositionPattern.Matches(text).Cast(Of Match)().Select(Function(match) match.Groups(1).Value.Replace("/", "-")).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            If names.Count = 0 Then Continue For
            Dim p As New Part With {.Name = names(0), .Label = label}
            Dim quantity As Integer, thickness As String = Nothing
            If names.Count > 1 Then
                p.Status = "Ühes infotekstis on vastuolulised positsioonid"
            ElseIf Not TryParseQuantity(text, quantity) Then
                p.Status = "Positsiooni kogus puudub, on vigane või vastuoluline"
            ElseIf Not TryParseThickness(text, thickness) Then
                p.Status = "Positsiooni paksus on vigane või vastuoluline"
            Else
                p.Quantity = quantity
                p.Thickness = thickness
            End If
            Parts.Add(p)
        Next
        ' Silte pole (üksik kliendijoonis, pilt, PDF): sildita režiim leiab suletud väliskontuurid ise (UnlabelledDrawing.vb).
        If Parts.Count = 0 Then
            AnalyzeUnlabelled()
            Return
        End If
        Mode = DrawingMode.PositionTable
        Dim frames = entities.Where(Function(e) Not e.InPaperSpace AndAlso IsTableRectangle(e)).ToList()
        Dim headers = texts.Where(Function(e) Not PositionPattern.IsMatch(EntityText(e)) AndAlso ThicknessPattern.IsMatch(EntityText(e))).ToList()
        Dim regions As New Dictionary(Of Part, Box)
        Dim frameByPart As New Dictionary(Of Part, Entity)
        ' Sildi raamid ja raami sildid leitakse ruudustiku kaudu (800 positsiooni = 15-23 s, kui iga silti võrreldakse iga raamiga).
        Dim frameBounds = frames.Select(Function(f) f.Bounds()).ToList()
        Dim labelPositions = Parts.Select(Function(x) LabelPoint(x.Label)).ToList()
        Dim labelGrid As New PointGrid(labelPositions)
        Dim framesAround = labelPositions.Select(Function(position) New List(Of Integer)).ToList()
        For i = 0 To frames.Count - 1
            For Each k In labelGrid.Near(frameBounds(i))
                If frameBounds(i).Contains(labelPositions(k)) Then framesAround(k).Add(i)
            Next
        Next
        ' Plokkide lahtivõtmine või CAD-i Explode teeb lahtri raamist (suletud LWPOLYLINE) neli LINE-i: kui sildil ei ole ühtegi polüjoon-raami,
        ' otsitakse raami neljast joonest kokku pandud ristkülikutest (sünteetiline suletud polüjoon joonte kihil). Ainult varuvariandina,
        ' et neljast joonest ristkülikukujuline detail ei saaks polüjoon-raami asemel raamiks.
        If Enumerable.Range(0, Parts.Count).Any(Function(k) Parts(k).Status = "Valmis" AndAlso framesAround(k).Count = 0) Then
            Dim lineFrames = LineRectangles()
            If lineFrames.Count > 0 Then
                Dim offset = frames.Count
                frames.AddRange(lineFrames)
                frameBounds.AddRange(lineFrames.Select(Function(f) f.Bounds()))
                For i = offset To frames.Count - 1
                    For Each k In labelGrid.Near(frameBounds(i))
                        If framesAround(k).Count = 0 OrElse framesAround(k).All(Function(m) m >= offset) Then
                            If frameBounds(i).Contains(labelPositions(k)) Then framesAround(k).Add(i)
                        End If
                    Next
                Next
            End If
        End If
        For partIndex = 0 To Parts.Count - 1
            Dim p = Parts(partIndex)
            If p.Status <> "Valmis" Then Continue For
            Dim candidates = framesAround(partIndex).OrderBy(Function(i) frameBounds(i).Area).ToList()
            If candidates.Count = 0 Then
                p.Status = "Positsiooni ümber ei leitud tabelilahtri raami" : Continue For
            End If
            Dim frame = frames(candidates(0)), original = frameBounds(candidates(0))
            If labelGrid.Near(original).Where(Function(m) original.Contains(labelPositions(m))).Count() <> 1 Then
                p.Status = "Tabelilahtris on mitu positsiooni" : Continue For
            End If
            ' Paksust ei valita vaikimisi: puuduva paksusega positsioon salvestatakse kausta "Paksuseta".
            If p.Thickness Is Nothing Then
                Dim conflict As Boolean
                p.Thickness = ColumnThickness(original, headers, conflict)
                If conflict Then
                    p.Status = "S=paksus päist ei saanud selle veeruga üheselt siduda" : Continue For
                End If
            End If
            Dim region As New Box With {.MinX = original.MinX, .MinY = original.MinY, .MaxX = original.MaxX, .MaxY = original.MaxY}
            For Each b In LineBounds(frame.Value(8, "0"))
                If Math.Abs(b.MaxX - b.MinX) <= 0.01 AndAlso Math.Abs(b.MinY - original.MinY) < 0.01 AndAlso Math.Abs(b.MaxY - original.MaxY) < 0.01 AndAlso b.MinX > original.MinX + 0.01 AndAlso b.MinX < original.MaxX - 0.01 Then
                    If Math.Abs(p.Label.Position.X - b.MinX) <= 0.01 Then
                        p.Status = "Positsiooni tekst asub vaadete eraldusjoonel" : Exit For
                    End If
                    If p.Label.Position.X < b.MinX Then region.MaxX = Math.Min(region.MaxX, b.MinX) Else region.MinX = Math.Max(region.MinX, b.MinX)
                ElseIf Math.Abs(b.MaxY - b.MinY) <= 0.01 AndAlso Math.Abs(b.MinX - original.MinX) < 0.01 AndAlso Math.Abs(b.MaxX - original.MaxX) < 0.01 AndAlso b.MinY > original.MinY + 0.01 AndAlso b.MinY < original.MaxY - 0.01 Then
                    If Math.Abs(p.Label.Position.Y - b.MinY) <= 0.01 Then
                        p.Status = "Positsiooni tekst asub vaadete eraldusjoonel" : Exit For
                    End If
                    If p.Label.Position.Y < b.MinY Then region.MaxY = Math.Min(region.MaxY, b.MinY) Else region.MinY = Math.Max(region.MinY, b.MinY)
                End If
            Next
            If p.Status <> "Valmis" Then Continue For
            regions.Add(p, region) : frameByPart.Add(p, frame)
        Next
        ' Lõikekiht leitakse iga lahtri kohta eraldi: lahtri suurima suletud kontuuri (väliskontuuri) kiht. Varem hääletati üks kiht
        ' kogu joonisele ja teise kihi iga suletud kujund (ka mõõdunoole täidetud polüjoon kihil 30_Dim või kolme positsiooni kontuur
        ' kihil КОНТУР, kui ülejäänud on kihil 03) tühistas kogu tabeli ("Lõikekontuuride kihti ei saanud üheselt tuvastada").
        ' Raamid ja peidetud kihid ei kandideeri. Väliskontuuri SEES olev teise kihi suletud kujund (nt augud eraldi kihil) on endiselt
        ' vastuolu: osa detailist ei tohi vaikselt välja jääda (PositionRegression "Mitu lõikekihti ei tohi kaotada väliskontuuri").
        ' Väliskontuurist VÄLJAS olev teise kihi kujund (mõõdunooled, raamid, teise vaate geomeetria) ei sega.
        ' Suletud kujundid (ring, suletud polüjoon) kastide indeksina: iga positsiooni kohta vaadatakse ainult tema lahtrisse jäävaid.
        Dim shapes = If(regions.Count = 0, New List(Of Entity), entities.Where(Function(item) {"CIRCLE", "LWPOLYLINE"}.Contains(item.Kind) AndAlso Not item.InPaperSpace AndAlso LayerExclusion(item) = "" AndAlso Not (item.Kind = "LWPOLYLINE" AndAlso (CInt(item.Number(70)) And 1) <> 1)).ToList())
        Dim shapeIndex As New BoxIndex(shapes.Select(Function(item) item.Bounds()).ToList())
        ' LINE/ARC objektid ja nende kastid indeksina üks kord: iga lahtri kohta kogu objektide loendi läbimine võttis 1500 positsiooni juures 4-5 s.
        ' Külmutatud, väljalülitatud ja Defpoints kihi objektid ei kandideeri, nagu ring ja suletud polüjoon ülal.
        Dim lineArcs = If(regions.Count = 0, New List(Of Entity), entities.Where(Function(e) {"LINE", "ARC"}.Contains(e.Kind) AndAlso Not e.InPaperSpace AndAlso LayerExclusion(e) = "").ToList())
        Dim lineArcIndex As New BoxIndex(lineArcs.Select(Function(e) e.Bounds()).ToList())
        Dim cutLayerByPart As New Dictionary(Of Part, String)
        For Each entry In regions
            Dim frameLayer = frameByPart(entry.Key).Value(8, "0")
            Dim loops As New List(Of (Layer As String, Bounds As Box))
            For Each k In shapeIndex.Inside(entry.Value)
                Dim layer = shapes(k).Value(8, "0")
                If layer.Equals(frameLayer, StringComparison.OrdinalIgnoreCase) Then Continue For
                loops.Add((layer, shapes(k).Bounds()))
            Next
            ' A separate layer may contain a LINE/ARC outer contour, not a closed polyline: its closed loops count too.
            Dim lineLayers = lineArcIndex.Inside(entry.Value).Select(Function(m) lineArcs(m)).Where(Function(e) Not e.Value(8, "0").Equals(frameLayer, StringComparison.OrdinalIgnoreCase)).GroupBy(Function(e) e.Value(8, "0"), StringComparer.OrdinalIgnoreCase)
            For Each layerGroup In lineLayers
                For Each bounds In ClosedLineArcBounds(layerGroup.ToList())
                    loops.Add((layerGroup.Key, bounds))
                Next
            Next
            If loops.Count = 0 Then Continue For
            Dim outer = loops.OrderByDescending(Function(l) l.Bounds.Area).First()
            Dim competing = loops.Where(Function(l) Not l.Layer.Equals(outer.Layer, StringComparison.OrdinalIgnoreCase) AndAlso outer.Bounds.Contains(l.Bounds)).Select(Function(l) l.Layer).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            If competing.Count > 0 Then
                entry.Key.Status = "Lahtris on suletud kontuurid mitmel kihil: '" & outer.Layer & "', '" & String.Join("', '", competing) & "'. Vii lõikekontuurid ja augud ühele kihile"
                Continue For
            End If
            cutLayerByPart(entry.Key) = outer.Layer
        Next
        If cutLayerByPart.Count = 0 Then
            For Each p In regions.Keys.Where(Function(x) x.Status = "Valmis") : p.Status = "Lõikekontuuride kihti ei saanud üheselt tuvastada" : Next
            Return
        End If
        ' Lahter ilma suletud kontuurita saab teiste lahtrite tavalisima kihi: nii jõuab ta edasi toetamata objekti või puuduva kontuuri kontrollini.
        Dim commonLayer = cutLayerByPart.Values.GroupBy(Function(l) l, StringComparer.OrdinalIgnoreCase).OrderByDescending(Function(g) g.Count()).ThenBy(Function(g) g.Key, StringComparer.Ordinal).First().Key
        For Each p In regions.Keys.Where(Function(x) x.Status = "Valmis" AndAlso Not cutLayerByPart.ContainsKey(x)).ToList()
            cutLayerByPart(p) = commonLayer
        Next
        Dim cuttingLayers = cutLayerByPart.Values.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(Function(l) l, StringComparer.Ordinal).ToList()
        ' Toetamata objekt lõikekihil (SPLINE, INSERT, HATCH, SOLID, MLINE jne): veaoleku saab ainult lahter, mille sisse objekt jääb, ja
        ' midagi ei jää vaikselt lõikest välja. Tekstid ning mõõdud ja viited (IsAnnotation, J5) ei ole lõikegeomeetria. Paberiruumi (67=1) objekte ei vaadata.
        Dim unsupported As New List(Of UnsupportedObject)
        For Each e In entities.Where(Function(x) Not x.InPaperSpace AndAlso cuttingLayers.Contains(x.Value(8, "0"), StringComparer.OrdinalIgnoreCase) AndAlso Not {"LINE", "ARC", "CIRCLE", "LWPOLYLINE", "TEXT", "MTEXT", "SEQEND"}.Contains(x.Kind) AndAlso Not IsAnnotation(x))
            Dim item = UnsupportedObject.Create(e)
            If item Is Nothing Then
                For Each p In regions.Keys.Where(Function(x) x.Status = "Valmis") : p.Status = "Lõikekihil on toetamata kontuur, mille asukohta ei saa tuvastada: " & e.Kind : Next
                Return
            End If
            unsupported.Add(item)
        Next
        Warnings.Add(If(cuttingLayers.Count = 1, "Tabelirežiim: lõikekontuuride kiht '" & cuttingLayers(0) & "'.", "Tabelirežiim: lõikekontuuride kihid '" & String.Join("', '", cuttingLayers) & "' (iga lahtri väliskontuuri kiht).") & " Raamid, mõõdud ja teise vaate geomeetria jäetakse välja.")
        Dim ignored = unsupported.Where(Function(u) Not regions.Values.Any(Function(r) u.Touches(r))).ToList()
        If ignored.Count > 0 Then Warnings.Add("Toetamata objektid jäeti vahele, sest nad ei asu ühegi positsiooni lahtris: " & Describe(ignored) & ".")
        Dim cutGeometry = UsableGeometry(entities.Where(Function(e) cuttingLayers.Contains(e.Value(8, "0"), StringComparer.OrdinalIgnoreCase) AndAlso {"LINE", "ARC", "CIRCLE", "LWPOLYLINE"}.Contains(e.Kind) AndAlso Not e.InPaperSpace))
        displayGeometry = cutGeometry
        CountSkippedObjects()
        ReportSkipped()
        Dim cutBounds = cutGeometry.Select(Function(e) e.Bounds()).ToList()
        Dim cutIndex As New BoxIndex(cutBounds)
        Dim collected = 0
        For Each entry In regions
            collected += 1
            Dim p = entry.Key, region = entry.Value
            If p.Status <> "Valmis" Then Continue For
            Dim partLayer = cutLayerByPart(p)
            Dim inside = unsupported.Where(Function(u) u.Touches(region)).ToList()
            If inside.Count > 0 Then
                p.Status = "Lahtris on toetamata objekt: " & Describe(inside) : Continue For
            End If
            ' Lõikekontuur, mis ulatub lahtrist või vaatest välja, lükkab positsiooni tagasi (1.2.x reegel); lahtri sisu tuleb indeksist (1.0.5 kiirus).
            If Enumerable.Range(0, cutGeometry.Count).Any(Function(m) cutGeometry(m).Value(8, "0").Equals(partLayer, StringComparison.OrdinalIgnoreCase) AndAlso Not region.Contains(cutBounds(m)) AndAlso cutBounds(m).MaxX > region.MinX + 0.01 AndAlso cutBounds(m).MinX < region.MaxX - 0.01 AndAlso cutBounds(m).MaxY > region.MinY + 0.01 AndAlso cutBounds(m).MinY < region.MaxY - 0.01) Then
                p.Status = "Lõikekontuur ületab positsiooni lahtri või vaate piiri" : Continue For
            End If
            Dim candidates = cutIndex.Inside(region).Select(Function(m) cutGeometry(m)).Where(Function(e) e.Value(8, "0").Equals(partLayer, StringComparison.OrdinalIgnoreCase)).ToList()
            If candidates.Any(Function(e) Math.Abs(e.Number(210)) > 0.000001 OrElse Math.Abs(e.Number(220)) > 0.000001 OrElse Math.Abs(e.Number(230, 1) - 1) > 0.000001) Then
                p.Status = "Lahtris on kaldtasandi kontuur" : Continue For
            End If
            If candidates.Count = 0 Then
                p.Status = "Positsiooni lahtris puudub lõikekontuur" : Continue For
            End If
            p.Geometry.AddRange(candidates)
            p.Bounds = New Box
            For Each e In candidates : p.Bounds.Add(e.Bounds()) : Next
        Next
        ReportSkippedByPart()
        Dim owners As New Dictionary(Of Entity, Part)
        For Each p In Parts.Where(Function(part) part.Status = "Valmis")
            For Each e In p.Geometry
                If owners.ContainsKey(e) Then
                    p.Status = "Lõikekontuur kuulub mitmesse tabelilahtrisse"
                    owners(e).Status = p.Status
                Else
                    owners.Add(e, p)
                End If
            Next
        Next
        For Each p In Parts.Where(Function(part) part.Status = "Valmis")
            ResolveDuplicates(p)
        Next
        For Each duplicate In Parts.GroupBy(Function(p) p.Name & ":" & p.Thickness, StringComparer.OrdinalIgnoreCase).Where(Function(g) g.Count() > 1)
            Warnings.Add("Korduv positsioon " & duplicate.First().Name & ": salvestatakse eraldi joonised; koguseid ei liideta.")
        Next
    End Sub
    ' Ühe kihi LINE/ARC objektidest kokku ühendatud suletud kontuuride kastid (ühe lahtri sisu).
    Private Shared Function ClosedLineArcBounds(geometry As List(Of Entity)) As List(Of Box)
        Dim parent = Enumerable.Range(0, geometry.Count).ToArray()
        Dim ends = geometry.Select(Function(e) e.Ends()).ToList()
        For i = 0 To geometry.Count - 1
            For j = 0 To i - 1
                Dim firstEnds = ends(i), secondEnds = ends(j)
                If firstEnds.Any(Function(p) secondEnds.Any(Function(q) Math.Abs(p.X - q.X) <= 0.01 AndAlso Math.Abs(p.Y - q.Y) <= 0.01)) Then parent(Root(parent, i)) = Root(parent, j)
            Next
        Next
        Dim result As New List(Of Box)
        For Each group In Enumerable.Range(0, geometry.Count).GroupBy(Function(i) Root(parent, i))
            Dim objects = group.Select(Function(i) geometry(i)).ToList()
            If objects.Count < 2 OrElse Not IsClosed(objects) Then Continue For
            Dim bounds As New Box
            For Each item In objects : bounds.Add(item.Bounds()) : Next
            ' The frame layer was excluded by the caller. A contour touching
            ' the cell border on another layer must not lose its outer shape.
            If bounds.Area > 0 Then result.Add(bounds)
        Next
        Return result
    End Function
    ' Nothing ja conflict = False: ühtegi sobivat päist pole (paksus puudub); conflict = True: päised on vastuolus.
    Private Function ColumnThickness(region As Box, headers As List(Of Entity), ByRef conflict As Boolean) As String
        Dim matches As New List(Of String)
        For Each header In headers.Where(Function(e) e.Position.Y > region.MaxY)
            Dim verticals = HeaderVerticals(header).Where(Function(v) v.MinY <= region.MinY).Select(Function(v) v.X).ToList()
            Dim headerX = header.Position.X
            Dim left = verticals.Where(Function(x) x < headerX).OrderByDescending(Function(x) x).ToList()
            Dim right = verticals.Where(Function(x) x > headerX).OrderBy(Function(x) x).ToList()
            If left.Count > 0 AndAlso right.Count > 0 AndAlso region.MinX >= left(0) - 0.01 AndAlso region.MaxX <= right(0) + 0.01 Then matches.Add(If(ParseThickness(EntityText(header)), "vigane"))
        Next
        Dim distinct = matches.Distinct().ToList()
        conflict = distinct.Count > 1
        ' Vigane või vastuoluline veerupäis (S=0, S=6 S=10) ei tähenda puuduvat paksust: positsioon saab veaoleku (sama mis 1.0.5 5631068).
        If distinct.Count = 1 AndAlso distinct(0) = "vigane" Then conflict = True
        Return If(distinct.Count = 1 AndAlso Not conflict, distinct(0), Nothing)
    End Function
End Class
