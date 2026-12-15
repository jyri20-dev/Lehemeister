Imports System.Globalization
Imports System.IO

' Sildita joonis (Drawing.Mode = Unlabelled): joonisel ei ole PART_NAME- ega positsioonimärkeid (üksik kliendijoonis, pildist või
' PDF-ist tehtud DXF). Detail on iga suletud väliskontuur koos oma aukudega. Nimi, paksus ja kogus tulevad failinimest
' (FileNameMetadata) või operaatorilt; detail on salvestamiseks valmis alles pärast kinnitust (ConfirmPart), sest ilma sildita ei saa
' programm ise teada, mis on detail ja mis raam, kirjanurk või abijoonis.
' Turvareeglid:
'   - raam / kirjanurk: ristkülikukujuline suletud kontuur, mille sees on teisi suletud kontuure ja tekste (või vähemalt kaks detaili, millest
'     ühel on augud), ei ole detail; tema sisu tõuseb taseme võrra (saab ise detailiks);
'   - väike kujund (alla MinPartSize mm mõlemas suunas, nt mõõdunoole täidetud polüjoon) ei ole detail;
'   - peidetud/Defpoints kihid ja mõõdud ei kandideeri (nagu PART_NAME-režiimis);
'   - kokku langevad kontuurid (sama kontuur kahel kihil) on üks detail.
Public Partial Class Drawing
    ' Väikseim detaili mõõt (mm) sildita režiimis: lühema küljega kujund on nool, täide või märk, mitte detail.
    Public Const MinPartSize As Double = 2.0
    ' Suurim objektide arv ühe väliskontuuri sees, mida sildita režiim arvutab (leht tuhandete detailidega jäetakse raami reegli alla).
    Private Const MaxInsideUnlabelled As Integer = 20000

    ' Failinimest loetud andmed (ka siltidega joonisel teabeks; sildita joonisel detailide nimi, paksus ja kogus).
    Public ReadOnly Property FileName As FileNameMetadata
        Get
            If fileNameCache Is Nothing Then fileNameCache = FileNameMetadata.Parse(If(OriginalFile, SourceFile))
            Return fileNameCache
        End Get
    End Property
    Private fileNameCache As FileNameMetadata

    Private Sub AnalyzeUnlabelled()
        Mode = DrawingMode.Unlabelled
        ' Geomeetria nagu PART_NAME-režiimis; kaarega polüjoon on sildita režiimis lubatud (kasti, pesastuse ja ekspordi kood loeb bulge'i).
        Dim geometry = UsableGeometry(entities.Where(Function(e) {"LINE", "ARC", "CIRCLE", "LWPOLYLINE"}.Contains(e.Kind) AndAlso Not e.InPaperSpace AndAlso Not e.HasNonPlanarShape()))
        Dim unsupported As New List(Of UnsupportedObject)
        unsupportedObjects = unsupported
        displayGeometry = geometry
        Dim unlocated As New List(Of String)
        CountSkippedObjects()
        For Each e In entities.Where(Function(x) Not x.InPaperSpace AndAlso x.Kind <> "SEQEND" AndAlso Not {"TEXT", "MTEXT"}.Contains(x.Kind) AndAlso Not IsAnnotation(x) AndAlso Not ({"LINE", "ARC", "CIRCLE", "LWPOLYLINE"}.Contains(x.Kind) AndAlso Not x.HasNonPlanarShape()) AndAlso Not HiddenLayerObject(x))
            Dim item = UnsupportedObject.Create(e)
            If item Is Nothing Then
                Dim description = e.Kind & " kihil '" & e.Layer & "'"
                If Not unlocated.Contains(description) Then unlocated.Add(description)
            Else
                unsupported.Add(item)
            End If
        Next
        ReportSkipped()
        ' Plaadi siltidega joonisel ei sulge peidetud/painde/telje jooned kontuuri: nende otsad on sageli kontuuri tippudes (kolm joont ühes
        ' punktis = haru) ja detail jäi leidmata. Need jooned lisatakse detailile hiljem tagasi (nagu varem, oma kihil).
        Dim labelTexts = FindPlateLabels()
        Dim auxiliary = If(labelTexts.Count > 0, geometry.Where(Function(e) e.Kind = "LINE" AndAlso AuxiliaryLinePattern.IsMatch(e.Layer & "|" & e.Value(6, ""))).ToList(), New List(Of Entity))
        Dim outlineGeometry = If(auxiliary.Count > 0, geometry.Except(auxiliary).ToList(), geometry)
        Dim groups = GroupByEndpoints(outlineGeometry)
        Dim boxes = GroupBoxes(groups)
        Dim cornerGrid As New PointGrid(boxes.Select(Function(b) New Point(b.MinX, b.MinY)).ToList())
        Dim linker As New LabelLinker(groups, boxes, cornerGrid, New List(Of Point), New List(Of List(Of Integer)))
        contourGroups = groups : contourBoxes = boxes : contourLinker = linker : contourCorners = cornerGrid
        Dim minSize = MinPartSize * UnitScale
        Dim closed = Enumerable.Range(0, groups.Count).Where(Function(i) boxes(i).Area > 0 AndAlso linker.IsClosedGroup(i)).ToList()
        ' Kokku langevad kontuurid: jääb esimene.
        closed = closed.Where(Function(i) Not closed.Any(Function(j) j < i AndAlso linker.SameOutline(i, j))).ToList()
        Dim texts = entities.Where(Function(e) {"TEXT", "MTEXT"}.Contains(e.Kind) AndAlso Not e.InPaperSpace).Select(AddressOf LabelPoint).Where(Function(p) Double.IsFinite(p.X) AndAlso Double.IsFinite(p.Y)).ToList()
        ' Raamid ja kirjanurgad.
        Dim frames As New HashSet(Of Integer)
        For Each i In closed
            If Not IsRectangleOutline(groups(i), boxes(i)) Then Continue For
            Dim inner = closed.Where(Function(j) j <> i AndAlso linker.Encloses(i, j)).ToList()
            If inner.Count = 0 Then Continue For
            ' Tekst raami sees (kirjanurk, märkused) või vähemalt kaks sisemist kontuuri, millest ühel on omakorda augud (detailid lehel):
            ' plaat aukudega ei ole raam (augud on ilma sisuta), üksik plaat raamis ilma tekstita jääb kahjuks eristamatuks — operaator kinnitab.
            Dim hasText = texts.Any(Function(p) linker.EnclosesPoint(i, p))
            Dim topInner = inner.Where(Function(j) Not inner.Any(Function(k) k <> j AndAlso linker.Encloses(k, j))).ToList()
            Dim innerWithHoles = topInner.Any(Function(j) inner.Any(Function(k) k <> j AndAlso linker.Encloses(j, k)))
            If hasText OrElse (topInner.Count >= 2 AndAlso innerWithHoles) Then frames.Add(i)
        Next
        For Each i In frames
            Warnings.Add("Raam või kirjanurk jäeti välja: " & FormatSize(boxes(i)) & " (ristkülik, mille sees on teisi kontuure" & If(texts.Any(Function(p) linker.EnclosesPoint(i, p)), " ja tekste", "") & ").")
        Next
        Dim candidates = closed.Where(Function(i) Not frames.Contains(i)).ToList()
        Dim small = candidates.Where(Function(i) boxes(i).MaxX - boxes(i).MinX < minSize OrElse boxes(i).MaxY - boxes(i).MinY < minSize).ToList()
        candidates = candidates.Except(small).ToList()
        ' Väliskontuur = suletud kontuur, mida ükski teine kandidaat ei ümbritse. Väike kujund teise sees on auk (Members), üksi aga ei ole detail.
        Dim outers = candidates.Where(Function(i) Not candidates.Any(Function(j) j <> i AndAlso linker.Encloses(j, i))).OrderByDescending(Function(i) boxes(i).MaxY).ThenBy(Function(i) boxes(i).MinX).ToList()
        If small.Count > 0 AndAlso outers.Count > 0 Then
            Dim lonely = small.Where(Function(i) Not outers.Any(Function(o) linker.Encloses(o, i))).Count()
            If lonely > 0 Then Warnings.Add(lonely.ToString(CultureInfo.InvariantCulture) & " alla " & MinPartSize.ToString(CultureInfo.InvariantCulture) & " mm kujundit jäeti välja (nooled, märgid).")
        End If
        If outers.Count = 0 Then
            Warnings.Add("Sildita joonis: suletud väliskontuuri ei leitud. Detail peab olema suletud kontuur (LINE/ARC ahel, CIRCLE või suletud LWPOLYLINE); lahtised jooned ja mõõdud ei ole detail.")
            If unlocated.Count > 0 Then Warnings.Add("Toetamata objektid, mille asukohta ei saa tuvastada: " & String.Join("; ", unlocated) & ".")
            Return
        End If
        Dim meta = FileName
        ' Plaadi sildid detailide all (kasutaja 15.12.2026, koostejoonis + detailid: "Pl. 5mm AISI 316L / Antall: 2 stk"): kui need on, on
        ' detail ainult sildiga kontuur, vaated ja koost jäävad välja.
        Dim plateLabels = MatchPlateLabels(labelTexts, outers, boxes)
        If plateLabels.Count > 0 Then
            Dim views = outers.Count - plateLabels.Count
            outers = outers.Where(Function(i) plateLabels.ContainsKey(i)).ToList()
            If views > 0 Then Warnings.Add(views.ToString(CultureInfo.InvariantCulture) & " kontuuri ilma plaadi sildita (koostu vaated) jäeti välja: detailid on plaadi sildiga kontuurid (" & outers.Count.ToString(CultureInfo.InvariantCulture) & ").")
        End If
        Dim baseName = CleanName(meta.Name)
        Dim width = outers.Count.ToString(CultureInfo.InvariantCulture).Length
        Dim named As New HashSet(Of UnsupportedObject)
        For index = 0 To outers.Count - 1
            Dim c = outers(index)
            Dim p As New Part With {.IsUnlabelled = True, .Status = Part.ConfirmStatus}
            p.Name = SuggestedName(baseName, If(outers.Count = 1, "", "_" & (index + 1).ToString(CultureInfo.InvariantCulture).PadLeft(width, "0"c)))
            p.Quantity = If(meta.Quantity.HasValue, meta.Quantity.Value, 1)
            p.Thickness = meta.Thickness
            p.Note = "silt puudub: nimi" & If(meta.Thickness IsNot Nothing, ", paksus", "") & If(meta.Quantity.HasValue, ", kogus", "") & " failinimest"
            Dim label As PlateLabel = Nothing
            If plateLabels.TryGetValue(c, label) Then
                p.Thickness = label.Thickness
                p.LabelX = label.Position.X : p.LabelY = label.Position.Y
                ' Sildi kogus on ühe koostu kohta; failinime kogus (nt "Pos1 - 4tk") on koostude arv. Operaator kinnitab korrutise.
                Dim perAssembly = If(label.Quantity.HasValue, label.Quantity.Value, 1)
                p.Quantity = perAssembly * If(meta.Quantity.HasValue, meta.Quantity.Value, 1)
                p.Note = "silt: " & label.Text & If(meta.Quantity.HasValue, " | kogus " & perAssembly.ToString(CultureInfo.InvariantCulture) & " × " & meta.Quantity.Value.ToString(CultureInfo.InvariantCulture) & " (failinimest) = " & p.Quantity.ToString(CultureInfo.InvariantCulture), "")
            End If
            If baseName.Length + If(outers.Count = 1, 0, width + 1) > MaxPartNameLength Then p.Note &= " (failinimi lühendati " & MaxPartNameLength.ToString(CultureInfo.InvariantCulture) & " märgini, muuda vajadusel)"
            Dim memberGroups = linker.Members(c, MaxInsideUnlabelled)
            If memberGroups Is Nothing Then
                p.Status = "Kontuuri sees on üle " & MaxInsideUnlabelled.ToString(CultureInfo.InvariantCulture) & " objekti (leht või raam?)"
                p.Bounds = boxes(c)
                Parts.Add(p) : Continue For
            End If
            p.Bounds = boxes(c)
            For Each g In memberGroups.OrderBy(Function(m) m) : p.Geometry.AddRange(groups(g)) : Next
            If auxiliary.Count > 0 Then
                Dim b = p.Bounds, tolerance = 0.05 * UnitScale
                p.Geometry.AddRange(auxiliary.Where(Function(e) e.Ends().All(Function(v) v.X >= b.MinX - tolerance AndAlso v.X <= b.MaxX + tolerance AndAlso v.Y >= b.MinY - tolerance AndAlso v.Y <= b.MaxY + tolerance)))
            End If
            Dim inside = unsupported.Where(Function(u) u.Touches(p.Bounds)).ToList()
            If inside.Count > 0 Then
                named.UnionWith(inside)
                p.Status = "Detaili kastis on toetamata objekt: " & Describe(inside)
            End If
            Parts.Add(p)
        Next
        If unlocated.Count > 0 Then
            For Each p In Parts.Where(Function(x) x.Status = Part.ConfirmStatus)
                p.Status = "Joonisel on toetamata objekt, mille asukohta ei saa tuvastada: " & String.Join("; ", unlocated) & ". Ekspordi tasapinnaliste LINE/ARC/CIRCLE objektidena"
            Next
        End If
        ReportSkippedByPart()
        Dim ignored = unsupported.Where(Function(u) Not named.Contains(u) AndAlso Not Parts.Any(Function(p) p.Bounds IsNot Nothing AndAlso u.Touches(p.Bounds))).ToList()
        If ignored.Count > 0 Then Warnings.Add("Toetamata objektid jäeti vahele, sest nad ei asu ühegi detaili kastis: " & Describe(ignored) & ".")
        Dim assigned = New HashSet(Of Entity)(Parts.SelectMany(Function(p) p.Geometry)).Count
        If assigned < geometry.Count Then Warnings.Add($"{geometry.Count - assigned} geomeetriaobjekti jäi detailidega sidumata (lahtised jooned, mõõdud, raam).")
        Warnings.Add("Sildita joonis: leiti " & outers.Count.ToString(CultureInfo.InvariantCulture) & " väliskontuuri. Kontrolli eelvaates, sisesta paksus ja kogus ning kinnita detailid enne salvestamist.")
    End Sub

    Private NotInheritable Class PlateLabel
        Public Position As Point
        Public Height As Double
        Public Thickness As String
        Public Quantity As Integer?
        Public Text As String
    End Class

    ' "Pl. 5mm AISI 316L", "PL 3 mm S355", "PL-6 ...", "Plaat 4mm", "Plate 8 mm": paksus esimesel real.
    Private Shared ReadOnly PlateLinePattern As New Text.RegularExpressions.Regex("^\s*(?:PL|PLT|PLATE|PLAAT|LEHT|SHEET|BLECH)\s*\.?\s*-?\s*(\d+(?:[.,]\d+)?)\s*(?:mm)?(?![\dx×*])", Text.RegularExpressions.RegexOptions.IgnoreCase Or Text.RegularExpressions.RegexOptions.CultureInvariant)
    ' "Antall: 2 stk", "Arv: 4 tk", "Kogus 2", "Qty: 3 pcs", "Anzahl 2 Stk", "2 tk".
    Private Shared ReadOnly LabelQuantityPattern As New Text.RegularExpressions.Regex("(?:\b(?:ANTALL|ANTAL|ARV|ARVULT|KOGUS|QTY|QUANTITY|ANZAHL|MÄÄRÄ|KPL)\b\s*[:=.]?\s*(\d+))|(?:\b(\d+)\s*(?:STK|TK|PCS|KPL|ST)\b)", Text.RegularExpressions.RegexOptions.IgnoreCase Or Text.RegularExpressions.RegexOptions.CultureInvariant)

    ' Peidetud, katkend-, telje- ja painde jooned (kiht või joonetüüp): "Hidden (ISO)", HIDDEN, DASHED, CENTER, Bend, painde, skjult (no).
    Private Shared ReadOnly AuxiliaryLinePattern As New Text.RegularExpressions.Regex("HIDDEN|HIDN|DASH|CENTER|CENTRE|PHANTOM|BEND|PAINDE|PEIDETUD|SKJULT|BIEGE", Text.RegularExpressions.RegexOptions.IgnoreCase Or Text.RegularExpressions.RegexOptions.CultureInvariant)

    ' Plaadi sildid joonisel (mudeliruumi TEXT/MTEXT, esimene rida "Pl. 5mm …", kogus järgmistel ridadel).
    Private Function FindPlateLabels() As List(Of PlateLabel)
        Dim labels As New List(Of PlateLabel)
        For Each e In entities.Where(Function(x) {"TEXT", "MTEXT"}.Contains(x.Kind) AndAlso Not x.InPaperSpace)
            Dim text = EntityText(e)
            Dim lines = text.Split({vbLf, vbCr}, StringSplitOptions.RemoveEmptyEntries).Select(Function(l) l.Trim()).Where(Function(l) l <> "").ToList()
            If lines.Count = 0 Then Continue For
            Dim m = PlateLinePattern.Match(lines(0))
            If Not m.Success Then Continue For
            Dim thickness As Decimal
            If Not Decimal.TryParse(m.Groups(1).Value.Replace(","c, "."c), NumberStyles.Number, CultureInfo.InvariantCulture, thickness) OrElse thickness <= 0 OrElse thickness > 200 Then Continue For
            Dim position = LabelPoint(e)
            If Not Double.IsFinite(position.X) Then Continue For
            Dim height As Double
            If Not Double.TryParse(e.Value(40, "0"), NumberStyles.Float, CultureInfo.InvariantCulture, height) OrElse height <= 0 Then height = 2.5 * UnitScale
            Dim label As New PlateLabel With {.Position = position, .Height = height, .Thickness = thickness.ToString("0.############################", CultureInfo.InvariantCulture), .Text = String.Join(" / ", lines)}
            For Each line In lines.Skip(1).Concat({lines(0).Substring(m.Index + m.Length)})
                Dim q = LabelQuantityPattern.Match(line)
                If Not q.Success Then Continue For
                Dim value = Integer.Parse(If(q.Groups(1).Success, q.Groups(1).Value, q.Groups(2).Value), CultureInfo.InvariantCulture)
                If value > 0 AndAlso value < 100000 Then label.Quantity = value : Exit For
            Next
            ' Ainult kogusega silt; mõõtudega rida ("PL-6 734x1234", tükitabel) ei ole detaili all olev silt.
            If Not label.Quantity.HasValue OrElse System.Text.RegularExpressions.Regex.IsMatch(lines(0), "\d\s*[x×*]\s*\d") Then Continue For
            labels.Add(label)
        Next
        Return labels
    End Function

    ' Seob plaadi sildid kontuuridega: kontuur on sildi kohal (sildi ülaserv kontuuri all kuni 12 tekstikõrgust), silt jääb kontuuri
    ' laiusesse; lähim paar enne. Iga silt ja kontuur ainult üks kord. Tulemus: kontuur -> silt (tühi, kui silte pole).
    Private Function MatchPlateLabels(labels As List(Of PlateLabel), outers As List(Of Integer), boxes As List(Of Box)) As Dictionary(Of Integer, PlateLabel)
        Dim result As New Dictionary(Of Integer, PlateLabel)
        If labels.Count = 0 Then Return result
        Dim pairs As New List(Of (Outer As Integer, Label As PlateLabel, Gap As Double))
        For Each label In labels
            For Each i In outers
                Dim b = boxes(i)
                Dim gap = b.MinY - label.Position.Y
                If gap < -label.Height OrElse gap > 12 * label.Height Then Continue For
                Dim width = b.MaxX - b.MinX
                If label.Position.X < b.MinX - Math.Max(width, 10 * label.Height) OrElse label.Position.X > b.MaxX Then Continue For
                pairs.Add((i, label, gap))
            Next
        Next
        Dim usedLabels As New HashSet(Of PlateLabel)
        For Each pair In pairs.OrderBy(Function(p) p.Gap)
            If result.ContainsKey(pair.Outer) OrElse usedLabels.Contains(pair.Label) Then Continue For
            result(pair.Outer) = pair.Label
            usedLabels.Add(pair.Label)
        Next
        Dim lonely = labels.Count - usedLabels.Count
        If lonely > 0 Then Warnings.Add(lonely.ToString(CultureInfo.InvariantCulture) & " plaadi silti jäi kontuurita (kontuur peab olema sildi kohal): " & String.Join("; ", labels.Where(Function(l) Not usedLabels.Contains(l)).Select(Function(l) l.Text)) & ".")
        Return result
    End Function

    ' Ristkülikukujuline kontuur: ainult sirged (LINE või bulge'ita LWPOLYLINE) ja lõikude kogupikkus võrdub kasti ümbermõõduga (2 %).
    Private Shared Function IsRectangleOutline(group As List(Of Entity), box As Box) As Boolean
        If box.Area <= 0 Then Return False
        Dim total = 0.0
        For Each e In group
            Select Case e.Kind
                Case "LINE"
                    Dim v = e.Ends()
                    total += Math.Sqrt((v(1).X - v(0).X) ^ 2 + (v(1).Y - v(0).Y) ^ 2)
                Case "LWPOLYLINE"
                    If e.Data.Any(Function(item) item.Code = 42 AndAlso Math.Abs(Double.Parse(item.Value, CultureInfo.InvariantCulture)) > 0.000000001) Then Return False
                    Dim v = e.Ends()
                    For i = 0 To v.Count - 2 : total += Math.Sqrt((v(i + 1).X - v(i).X) ^ 2 + (v(i + 1).Y - v(i).Y) ^ 2) : Next
                    If (CInt(e.Number(70)) And 1) = 1 AndAlso v.Count >= 2 Then total += Math.Sqrt((v(0).X - v(v.Count - 1).X) ^ 2 + (v(0).Y - v(v.Count - 1).Y) ^ 2)
                Case Else
                    Return False
            End Select
        Next
        Dim perimeter = 2 * ((box.MaxX - box.MinX) + (box.MaxY - box.MinY))
        Return Math.Abs(total - perimeter) <= 0.02 * perimeter
    End Function

    Private Shared Function FormatSize(b As Box) As String
        Return (b.MaxX - b.MinX).ToString("0.#", CultureInfo.InvariantCulture) & " x " & (b.MaxY - b.MinY).ToString("0.#", CultureInfo.InvariantCulture)
    End Function

    ' Operaator kinnitab sildita detaili (või muudab siltidega detaili paksust/kogust): nimi failinime reeglitega, kogus > 0, paksus
    ' positiivne arv või tühi (kaust "Paksuseta"). Edu korral on olek "Valmis"; vea korral jääb detail muutmata ja Message ütleb põhjuse.
    ' Sildita detaili soovitatud nimi: failinimi + järjenumber. Pikk failinimi lühendatakse soovituses MaxPartNameLength märgini
    ' (märkus Note-is), et operaator saaks detaili kohe kinnitada; operaatori sisestatud nime ei lühendata.
    Friend Shared Function SuggestedName(baseName As String, suffix As String) As String
        Dim room = MaxPartNameLength - suffix.Length
        Dim stem = If(baseName, "").Trim()
        If stem.Length > room Then stem = stem.Substring(0, Math.Max(1, room)).TrimEnd("_"c, "-"c, "."c, " "c)
        If stem = "" Then stem = "D"
        Dim name = stem & suffix
        If ReservedNamePattern.IsMatch(name) Then name = "D_" & name
        Return If(name.Length > MaxPartNameLength, name.Substring(name.Length - MaxPartNameLength), name)
    End Function

    Public Function ConfirmPart(part As Part, name As String, quantity As Integer, thickness As String) As ContourChoiceResult
        If part Is Nothing OrElse Not Parts.Contains(part) Then Return New ContourChoiceResult(False, "Detaili ei leitud sellest joonisest.")
        If Not (part.IsUnlabelled OrElse part.IsReady) Then Return New ContourChoiceResult(False, "Detaili olek ei luba kinnitada: " & part.Status)
        If part.IsUnlabelled AndAlso part.Geometry.Count = 0 Then Return New ContourChoiceResult(False, "Detailil ei ole kontuuri: " & part.Status)
        If part.Status.StartsWith("Detaili kastis on toetamata objekt", StringComparison.Ordinal) OrElse part.Status.StartsWith("Joonisel on toetamata objekt", StringComparison.Ordinal) Then Return New ContourChoiceResult(False, part.Status)
        Dim cleanedName = CleanName(If(name, "").Trim())
        Dim problem = NameProblem(cleanedName)
        If problem IsNot Nothing Then Return New ContourChoiceResult(False, "Nimi ei sobi: " & problem)
        If quantity <= 0 Then Return New ContourChoiceResult(False, "Kogus peab olema vähemalt 1.")
        Dim thicknessValue As String = Nothing
        If Not String.IsNullOrWhiteSpace(thickness) AndAlso Not thickness.Trim().Equals("puudub", StringComparison.OrdinalIgnoreCase) Then
            Dim value As Decimal
            If Not Decimal.TryParse(thickness.Trim().Replace(","c, "."c).Replace("mm", "", StringComparison.OrdinalIgnoreCase).Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, value) OrElse value <= 0 OrElse value > 500 Then Return New ContourChoiceResult(False, "Paksus peab olema positiivne arv millimeetrites (nt 4 või 2,5) või tühi.")
            thicknessValue = value.ToString("0.############################", CultureInfo.InvariantCulture)
        End If
        If Parts.Any(Function(o) o IsNot part AndAlso o.IsReady AndAlso o.Name.Equals(cleanedName, StringComparison.OrdinalIgnoreCase) AndAlso String.Equals(o.Thickness, thicknessValue, StringComparison.OrdinalIgnoreCase)) Then
            Warnings.Add("Korduv detail " & cleanedName & ": salvestatakse eraldi failid (_joonis2 jne); koguseid ei liideta.")
        End If
        part.QuantityFromOperator = part.QuantityFromOperator OrElse part.Quantity <> quantity OrElse (part.IsUnlabelled AndAlso Not FileName.Quantity.HasValue)
        part.ThicknessFromOperator = part.ThicknessFromOperator OrElse Not String.Equals(part.Thickness, thicknessValue, StringComparison.Ordinal)
        part.Name = cleanedName : part.Quantity = quantity : part.Thickness = thicknessValue
        part.Status = If(part.ContourChosenManually, Part.ManualStatus, Part.ReadyStatus)
        If part.IsUnlabelled Then part.Note = "kinnitatud käsitsi" & If(thicknessValue Is Nothing, ", paksuseta", "")
        Return New ContourChoiceResult(True, part.Name & ": kinnitatud" & If(thicknessValue Is Nothing, " (kaust '" & NoThicknessFolder & "')", " (" & thicknessValue & " mm)"))
    End Function
End Class
