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
        Dim groups = GroupByEndpoints(geometry)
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
            If baseName.Length + If(outers.Count = 1, 0, width + 1) > MaxPartNameLength Then p.Note &= " (failinimi lühendati " & MaxPartNameLength.ToString(CultureInfo.InvariantCulture) & " märgini, muuda vajadusel)"
            Dim memberGroups = linker.Members(c, MaxInsideUnlabelled)
            If memberGroups Is Nothing Then
                p.Status = "Kontuuri sees on üle " & MaxInsideUnlabelled.ToString(CultureInfo.InvariantCulture) & " objekti (leht või raam?)"
                p.Bounds = boxes(c)
                Parts.Add(p) : Continue For
            End If
            p.Bounds = boxes(c)
            For Each g In memberGroups.OrderBy(Function(m) m) : p.Geometry.AddRange(groups(g)) : Next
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
