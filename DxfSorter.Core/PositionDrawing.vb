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
    Private Shared ReadOnly ThicknessPattern As New Regex(ThicknessKey & "(" & NumericValue & ")(?:\s*(?:MM|ММ))?" & NumericEnd & "(?!\s*(?:(?:IN(?:CH(?:ES)?)?|CM|СМ|M|М)\b|[""″]))", LabelOptions)
    Private Shared ReadOnly QuantityPattern As New Regex("(?<![\p{L}\p{Nd}\p{M}.,+\-−])(" & NumericValue & ")\s*(?:" & QuantityUnits & ")\.?(?![\p{L}\p{Nd}\p{M}_])", LabelOptions)
    Private Shared ReadOnly NamedQuantityKeyPattern As New Regex(QuantityKey, LabelOptions)
    Private Shared ReadOnly NamedQuantityPattern As New Regex(QuantityKey & "(" & NumericValue & ")" & NumericEnd, LabelOptions)

    Private Shared Function EntityText(e As Entity) As String
        Return PlainText(String.Concat(e.Data.Where(Function(item) item.Code = 1 OrElse item.Code = 3).Select(Function(item) item.Value)))
    End Function
    Public Shared Function HasDetailLabels(filename As String) As Boolean
        Dim document = netDxf.DxfDocument.Load(filename)
        If document Is Nothing Then Throw New InvalidDataException("DXF ei ole CAD-lugejaga loetav.")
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
        If ThicknessKeyPattern.Matches(text).Count <> matches.Count Then Return False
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
        Dim texts = entities.Where(Function(e) {"TEXT", "MTEXT"}.Contains(e.Kind) AndAlso e.Value(67) <> "1").ToList()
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
        If Parts.Count = 0 Then Throw New InvalidDataException("Ei leitud PART_NAME ega positsioonimärkeid (nt Positsioon, Pos, Position, Поз., Позиция). Kogus ja paksus peavad olema märgitud, nt Kogus=2 ja Paksus=5 või 2шт. ja S=5.")
        Dim frames = entities.Where(Function(e) e.Value(67) <> "1" AndAlso IsTableRectangle(e)).ToList()
        Dim headers = texts.Where(Function(e) Not PositionPattern.IsMatch(EntityText(e)) AndAlso ThicknessPattern.IsMatch(EntityText(e))).ToList()
        Dim regions As New Dictionary(Of Part, Box)
        Dim frameByPart As New Dictionary(Of Part, Entity)
        For Each p In Parts.Where(Function(part) part.Status = "Valmis")
            Dim candidates = frames.Where(Function(item) item.Bounds().Contains(p.Label.Position)).OrderBy(Function(item) item.Bounds().Area).ToList()
            If candidates.Count = 0 Then
                p.Status = "Positsiooni ümber ei leitud tabelilahtri raami" : Continue For
            End If
            Dim frame = candidates(0), original = frame.Bounds()
            If Parts.Where(Function(other) original.Contains(other.Label.Position)).Count() <> 1 Then
                p.Status = "Tabelilahtris on mitu positsiooni" : Continue For
            End If
            If p.Thickness Is Nothing Then p.Thickness = ColumnThickness(original, headers)
            If p.Thickness Is Nothing Then
                p.Status = "S=paksus päist ei saanud selle veeruga üheselt siduda" : Continue For
            End If
            Dim region As New Box With {.MinX = original.MinX, .MinY = original.MinY, .MaxX = original.MaxX, .MaxY = original.MaxY}
            For Each divider In entities.Where(Function(e) e.Kind = "LINE" AndAlso e.Value(8, "0") = frame.Value(8, "0"))
                Dim b = divider.Bounds()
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
        ' Infer the cutting layer from closed contours in the labeled cells.
        ' Frames and annotation layers must not be exported as physical parts.
        Dim scores As New Dictionary(Of String, Integer)(StringComparer.OrdinalIgnoreCase)
        For Each entry In regions
            For Each e In entities.Where(Function(item) {"CIRCLE", "LWPOLYLINE"}.Contains(item.Kind) AndAlso item.Value(8, "0") <> frameByPart(entry.Key).Value(8, "0") AndAlso item.Value(67) <> "1")
                If e.Kind = "LWPOLYLINE" AndAlso (CInt(e.Number(70)) And 1) <> 1 Then Continue For
                If Not entry.Value.Contains(e.Bounds()) Then Continue For
                Dim layer = e.Value(8, "0")
                If Not scores.ContainsKey(layer) Then scores(layer) = 0
                scores(layer) += 1
            Next
            ' A separate layer may contain a LINE/ARC outer contour, not a
            ' closed polyline. Count its closed loops too, or a hole-only layer
            ' could win and silently discard the outer shape.
            Dim lineLayers = entities.Where(Function(e) {"LINE", "ARC"}.Contains(e.Kind) AndAlso e.Value(67) <> "1" AndAlso Not e.Value(8, "0").Equals(frameByPart(entry.Key).Value(8, "0"), StringComparison.OrdinalIgnoreCase) AndAlso entry.Value.Contains(e.Bounds())).GroupBy(Function(e) e.Value(8, "0"), StringComparer.OrdinalIgnoreCase)
            For Each layerGroup In lineLayers
                Dim closed = ClosedLineArcCount(layerGroup.ToList())
                If closed = 0 Then Continue For
                If Not scores.ContainsKey(layerGroup.Key) Then scores(layerGroup.Key) = 0
                scores(layerGroup.Key) += closed
            Next
        Next
        ' Multiple contour layers can separate the outer outline from its holes.
        ' A majority vote would silently export only a subset of the part.
        Dim ranking = scores.OrderByDescending(Function(entry) entry.Value).ToList()
        If ranking.Count <> 1 Then
            For Each p In regions.Keys : p.Status = "Lõikekontuuride kihti ei saanud üheselt tuvastada" : Next
            Return
        End If
        Dim cuttingLayer = ranking(0).Key
        If entities.Any(Function(e) e.Value(67) <> "1" AndAlso e.Value(8, "0").Equals(cuttingLayer, StringComparison.OrdinalIgnoreCase) AndAlso {"SPLINE", "INSERT", "ELLIPSE", "POLYLINE", "3DFACE"}.Contains(e.Kind)) Then
            For Each p In regions.Keys : p.Status = "Lõikekihil on toetamata kontuur (nt SPLINE või INSERT)" : Next
            Return
        End If
        Warnings.Add("Tabelirežiim: lõikekontuuride kiht '" & cuttingLayer & "'. Raamid, mõõdud ja teise vaate geomeetria jäetakse välja.")
        For Each entry In regions
            Dim p = entry.Key, region = entry.Value
            Dim layerGeometry = entities.Where(Function(e) e.Value(8, "0").Equals(cuttingLayer, StringComparison.OrdinalIgnoreCase) AndAlso {"LINE", "ARC", "CIRCLE", "LWPOLYLINE"}.Contains(e.Kind) AndAlso e.Value(67) <> "1").ToList()
            ' Reject a contour that enters the cell but extends beyond it instead
            ' of silently dropping it from an otherwise ready part.
            If layerGeometry.Any(Function(e)
                                     Dim b = e.Bounds()
                                     Return Not region.Contains(b) AndAlso b.MaxX > region.MinX + 0.01 AndAlso b.MinX < region.MaxX - 0.01 AndAlso b.MaxY > region.MinY + 0.01 AndAlso b.MinY < region.MaxY - 0.01
                                 End Function) Then
                p.Status = "Lõikekontuur ületab positsiooni lahtri või vaate piiri" : Continue For
            End If
            Dim candidates = layerGeometry.Where(Function(e) region.Contains(e.Bounds())).ToList()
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
        For Each duplicate In Parts.GroupBy(Function(p) p.Name & ":" & p.Thickness).Where(Function(g) g.Count() > 1)
            Warnings.Add("Korduv positsioon " & duplicate.First().Name & ": salvestatakse eraldi joonised; koguseid ei liideta.")
        Next
    End Sub
    Private Shared Function ClosedLineArcCount(geometry As List(Of Entity)) As Integer
        Dim parent = Enumerable.Range(0, geometry.Count).ToArray()
        Dim ends = geometry.Select(Function(e) e.Ends()).ToList()
        For i = 0 To geometry.Count - 1
            For j = 0 To i - 1
                Dim firstEnds = ends(i), secondEnds = ends(j)
                If firstEnds.Any(Function(p) secondEnds.Any(Function(q) Math.Abs(p.X - q.X) <= 0.01 AndAlso Math.Abs(p.Y - q.Y) <= 0.01)) Then parent(Root(parent, i)) = Root(parent, j)
            Next
        Next
        Dim count = 0
        For Each group In Enumerable.Range(0, geometry.Count).GroupBy(Function(i) Root(parent, i))
            Dim objects = group.Select(Function(i) geometry(i)).ToList()
            If objects.Count < 2 OrElse Not IsClosed(objects) Then Continue For
            Dim bounds As New Box
            For Each item In objects : bounds.Add(item.Bounds()) : Next
            ' The frame layer was excluded by the caller. A contour touching
            ' the cell border on another layer must not lose its outer shape.
            If bounds.Area > 0 Then count += 1
        Next
        Return count
    End Function
    Private Function ColumnThickness(region As Box, headers As List(Of Entity)) As String
        Dim matches As New List(Of String)
        For Each header In headers.Where(Function(e) e.Position.Y > region.MaxY)
            Dim verticals = entities.Where(Function(e) e.Kind = "LINE" AndAlso e.Value(8, "0") = header.Value(8, "0") AndAlso Math.Abs(e.Number(10) - e.Number(11)) < 0.01 AndAlso e.Bounds().MaxY >= header.Position.Y AndAlso e.Bounds().MinY <= region.MinY).ToList()
            Dim left = verticals.Where(Function(e) e.Position.X < header.Position.X).Select(Function(e) e.Position.X).OrderByDescending(Function(x) x).ToList()
            Dim right = verticals.Where(Function(e) e.Position.X > header.Position.X).Select(Function(e) e.Position.X).OrderBy(Function(x) x).ToList()
            If left.Count > 0 AndAlso right.Count > 0 AndAlso region.MinX >= left(0) - 0.01 AndAlso region.MaxX <= right(0) + 0.01 Then matches.Add(ParseThickness(EntityText(header)))
        Next
        Dim distinct = matches.Distinct().ToList()
        If distinct.Count <> 1 Then Return Nothing
        Return distinct(0)
    End Function
End Class
