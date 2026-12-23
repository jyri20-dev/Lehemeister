Imports System.Globalization
Imports netDxf
Imports netDxf.Entities

''' <summary>
''' 1.13.33 (kasutaja 21.12.2026): SolidWorksi joonisel on kõik kihil 0, nii et kihi järgi ei saa midagi eemaldada. Siin leitakse joonise
''' vormistus kuju järgi: SolidWorksi märkuste plokid (SW_…), lehe raam koos kirjanurgaga, avade teljejooned ja peavaate külgvaade.
''' Midagi ei eemaldata vaikselt: iga leid läheb puhastaja aruandesse («Vormistus») ja hoiatuste ritta, valiku saab välja lülitada.
''' Raam eemaldatakse ainult siis, kui ta on paberiformaadi mõõdus JA tema küljes on kirjanurk – paljas ristkülik võib olla detail.
''' 1.17.0 (kasutaja 23.12.2026: "jooniste puhastaja ei tee joonist puhtaks"): Inventori joonisel on raam ja kirjanurk plokid
''' («Borders …», «Title Blocks …», «Sketched Symbols …»), mitte lahtised jooned: need tuntakse ära ploki nime järgi.
''' </summary>
Friend NotInheritable Class SheetDecor
    Friend Const Reason As String = "Vormistus"
    Private Const Tol As Double = 0.2
    Private Const Tight As Double = 0.05
    Private Const MaxViewEntities As Integer = 3000

    Private Sub New()
    End Sub

    Private NotInheritable Class Box
        Public MinX As Double, MinY As Double, MaxX As Double, MaxY As Double
        Public Sub New(points As IEnumerable(Of Vector2))
            MinX = Double.MaxValue : MinY = Double.MaxValue : MaxX = Double.MinValue : MaxY = Double.MinValue
            For Each p In points
                MinX = Math.Min(MinX, p.X) : MaxX = Math.Max(MaxX, p.X)
                MinY = Math.Min(MinY, p.Y) : MaxY = Math.Max(MaxY, p.Y)
            Next
        End Sub
        Public Shared Function Union(boxes As IEnumerable(Of Box)) As Box
            Return New Box(boxes.SelectMany(Function(b) {New Vector2(b.MinX, b.MinY), New Vector2(b.MaxX, b.MaxY)}))
        End Function
        Public ReadOnly Property Width As Double
            Get
                Return MaxX - MinX
            End Get
        End Property
        Public ReadOnly Property Height As Double
            Get
                Return MaxY - MinY
            End Get
        End Property
        Public Function Holds(other As Box, slack As Double) As Boolean
            Return other.MinX >= MinX - slack AndAlso other.MaxX <= MaxX + slack AndAlso other.MinY >= MinY - slack AndAlso other.MaxY <= MaxY + slack
        End Function
        Public Function Meets(other As Box, slack As Double) As Boolean
            Return other.MinX <= MaxX + slack AndAlso other.MaxX >= MinX - slack AndAlso other.MinY <= MaxY + slack AndAlso other.MaxY >= MinY - slack
        End Function
    End Class

    ''' <param name="entities">Mudeliruumi objektid.</param>
    ''' <param name="skip">Objektid, mille eemaldab juba teine valik (kiht, joonetüüp): neid siin ei arvestata.</param>
    ''' <param name="annotated">Kas joonisel oli teksti või mõõte (ka need, mille DWG-lugeja juba eemaldas): ilma nendeta raami ei otsita.</param>
    Friend Shared Function Find(entities As IReadOnlyList(Of EntityObject), skip As Func(Of EntityObject, Boolean), annotated As Boolean, notes As List(Of String)) As HashSet(Of EntityObject)
        Dim found As New HashSet(Of EntityObject)
        Dim live = entities.Where(Function(e) Not skip(e)).ToList()
        Dim symbols = 0
        For Each item In live.OfType(Of Insert)()
            If item.Block IsNot Nothing AndAlso item.Block.Name.StartsWith("SW_", StringComparison.OrdinalIgnoreCase) Then
                found.Add(item)
                symbols += 1
            End If
        Next
        Dim inventorSheet = FindInventorSheet(live, found, notes)
        Dim boxes As New Dictionary(Of EntityObject, Box)
        For Each item In live
            If found.Contains(item) Then Continue For
            Dim points = Extent(item, 0)
            If points IsNot Nothing AndAlso points.Count > 0 Then boxes(item) = New Box(points)
        Next
        Dim sheetFound = inventorSheet
        If Not sheetFound AndAlso boxes.Count > 0 AndAlso (annotated OrElse symbols > 0) Then sheetFound = FindSheet(boxes, found, notes)
        If sheetFound OrElse symbols > 0 OrElse annotated Then FindAxisLines(boxes, found, notes)
        If sheetFound Then FindSideViews(boxes, found, notes)
        If symbols > 0 Then notes.Add("SolidWorksi märkuste plokke (SW_…: teljeristid, pinnakareduse märgid, märkused) eemaldati " & symbols.ToString(CultureInfo.InvariantCulture) & ".")
        Return found
    End Function

    ''' <summary>
    ''' Inventori DXF: lehe raam, kirjanurk ja visandisümbolid on nimelised plokid. True = raam või kirjanurk leiti (see on siis
    ''' leheküljega joonis, nii et teljejooned ja külgvaated eemaldatakse samuti).
    ''' </summary>
    Private Shared Function FindInventorSheet(live As List(Of EntityObject), found As HashSet(Of EntityObject), notes As List(Of String)) As Boolean
        Dim sheet = 0, symbols = 0
        For Each item In live.OfType(Of Insert)()
            Dim name = If(item.Block Is Nothing, "", item.Block.Name)
            If name.StartsWith("Borders ", StringComparison.OrdinalIgnoreCase) OrElse name.StartsWith("Title Blocks ", StringComparison.OrdinalIgnoreCase) Then
                found.Add(item)
                sheet += 1
            ElseIf name.StartsWith("Sketched Symbols ", StringComparison.OrdinalIgnoreCase) Then
                found.Add(item)
                symbols += 1
            End If
        Next
        If sheet > 0 Then notes.Add("Eemaldati Inventori lehe raam ja kirjanurk (plokke " & sheet.ToString(CultureInfo.InvariantCulture) & "). Kui see ei olnud joonise vormistus, lülita valik «joonise vormistus» välja.")
        If symbols > 0 Then notes.Add("Inventori visandisümboleid eemaldati " & symbols.ToString(CultureInfo.InvariantCulture) & ".")
        Return sheet > 0
    End Function

    Private Shared Function FindSheet(boxes As Dictionary(Of EntityObject, Box), found As HashSet(Of EntityObject), notes As List(Of String)) As Boolean
        Dim all = Box.Union(boxes.Values)
        Dim paper = PaperName(all.Width, all.Height)
        If paper = "" Then Return False
        Dim lines = boxes.Keys.OfType(Of Line)().ToList()
        Dim border = lines.Where(Function(l) OnBorder(boxes(l), all)).ToList()
        If Not Covered(border.Select(Function(l) boxes(l)).ToList(), all) Then Return False
        Dim size = Fmt(all.Width) & " × " & Fmt(all.Height) & " mm (" & paper & ")"
        Dim limit = 0.4 * all.Width * all.Height
        Dim cluster = Touching(border, lines.Except(border).ToList(), boxes, limit)
        If cluster Is Nothing Then
            notes.Add("Leiti lehe raam " & size & ", kuid sellega ühendatud jooned katavad suure osa lehest: raami ja kirjanurka ei eemaldatud. Eemalda need kihi või joonetüübi järgi või käsitsi.")
            Return False
        End If
        If cluster.Count < 2 Then
            notes.Add("Välimine ristkülik " & size & " on paberiformaadi mõõdus, aga kirjanurka selle küljes ei ole: see võib olla detail ja jäeti alles.")
            Return False
        End If
        Dim region = Box.Union(cluster.Select(Function(l) boxes(l)))
        Dim borderSet As New HashSet(Of EntityObject)(border)
        Dim inside = boxes.Where(Function(p) Not borderSet.Contains(p.Key) AndAlso region.Holds(p.Value, Tol)).Select(Function(p) p.Key).ToList()
        If boxes.Count - border.Count - inside.Count = 0 Then Return False
        For Each item In border : found.Add(item) : Next
        For Each item In inside : found.Add(item) : Next
        notes.Add("Eemaldati lehe raam " & size & " (" & border.Count.ToString(CultureInfo.InvariantCulture) & " joont) ja kirjanurk (" & inside.Count.ToString(CultureInfo.InvariantCulture) &
                  " objekti). Kui see ei olnud joonise vormistus, lülita valik «joonise vormistus» välja.")
        Return True
    End Function

    ' ISO A-formaat, rõht- või püstpaigutus. Raam võib olla kuni 45 mm paberist väiksem (veerised), suurem mitte.
    Private Shared Function PaperName(width As Double, height As Double) As String
        Dim names = {"A0", "A1", "A2", "A3", "A4", "A5"}
        Dim longs = {1189.0, 841.0, 594.0, 420.0, 297.0, 210.0}
        Dim shorts = {841.0, 594.0, 420.0, 297.0, 210.0, 148.5}
        Dim longSide = Math.Max(width, height), shortSide = Math.Min(width, height)
        For index = 0 To names.Length - 1
            If longSide <= longs(index) + 1.5 AndAlso longSide >= longs(index) - 45 AndAlso shortSide <= shorts(index) + 1.5 AndAlso shortSide >= shorts(index) - 45 Then Return names(index)
        Next
        Return ""
    End Function

    Private Shared Function OnBorder(item As Box, all As Box) As Boolean
        If item.Height <= Tol AndAlso (Math.Abs(item.MinY - all.MinY) <= Tol OrElse Math.Abs(item.MaxY - all.MaxY) <= Tol) Then Return True
        Return item.Width <= Tol AndAlso (Math.Abs(item.MinX - all.MinX) <= Tol OrElse Math.Abs(item.MaxX - all.MaxX) <= Tol)
    End Function

    ' Kas raami neli külge on joontega kaetud (iga külg vähemalt 95%).
    Private Shared Function Covered(border As List(Of Box), all As Box) As Boolean
        Dim bottom = border.Where(Function(b) b.Height <= Tol AndAlso Math.Abs(b.MinY - all.MinY) <= Tol).Select(Function(b) (b.MinX, b.MaxX))
        Dim top = border.Where(Function(b) b.Height <= Tol AndAlso Math.Abs(b.MaxY - all.MaxY) <= Tol).Select(Function(b) (b.MinX, b.MaxX))
        Dim left = border.Where(Function(b) b.Width <= Tol AndAlso Math.Abs(b.MinX - all.MinX) <= Tol).Select(Function(b) (b.MinY, b.MaxY))
        Dim right = border.Where(Function(b) b.Width <= Tol AndAlso Math.Abs(b.MaxX - all.MaxX) <= Tol).Select(Function(b) (b.MinY, b.MaxY))
        Return Span(bottom) >= 0.95 * all.Width AndAlso Span(top) >= 0.95 * all.Width AndAlso Span(left) >= 0.95 * all.Height AndAlso Span(right) >= 0.95 * all.Height
    End Function

    Private Shared Function Span(parts As IEnumerable(Of (From As Double, Upto As Double))) As Double
        Dim total = 0.0, reach = Double.MinValue
        For Each part In parts.OrderBy(Function(p) p.From)
            If part.Upto <= reach Then Continue For
            total += part.Upto - Math.Max(part.From, reach)
            reach = part.Upto
        Next
        Return total
    End Function

    ' Raamiga otspunktist ühendatud jooned (kirjanurga võrk). Nothing = ühendatud jooned katavad üle lubatud pinna (detail puudutab raami).
    Private Shared Function Touching(border As List(Of Line), others As List(Of Line), boxes As Dictionary(Of EntityObject, Box), areaLimit As Double) As List(Of Line)
        Dim cluster As New List(Of Line)
        Dim queue As New Queue(Of Line)(border)
        Dim waiting As New List(Of Line)(others)
        Dim minX = Double.MaxValue, minY = Double.MaxValue, maxX = Double.MinValue, maxY = Double.MinValue
        While queue.Count > 0 AndAlso waiting.Count > 0
            Dim current = queue.Dequeue()
            Dim currentBox = boxes(current)
            For index = waiting.Count - 1 To 0 Step -1
                Dim candidate = waiting(index)
                Dim box = boxes(candidate)
                If Not currentBox.Meets(box, Tol) OrElse Not Touches(current, candidate) Then Continue For
                waiting.RemoveAt(index)
                cluster.Add(candidate)
                queue.Enqueue(candidate)
                minX = Math.Min(minX, box.MinX) : minY = Math.Min(minY, box.MinY) : maxX = Math.Max(maxX, box.MaxX) : maxY = Math.Max(maxY, box.MaxY)
                If (maxX - minX) * (maxY - minY) > areaLimit Then Return Nothing
            Next
        End While
        Return cluster
    End Function

    Private Shared Function Touches(a As Line, b As Line) As Boolean
        Return Distance(Flat(a.StartPoint), b) <= Tol OrElse Distance(Flat(a.EndPoint), b) <= Tol OrElse Distance(Flat(b.StartPoint), a) <= Tol OrElse Distance(Flat(b.EndPoint), a) <= Tol
    End Function

    Private Shared Function Flat(point As Vector3) As Vector2
        Return New Vector2(point.X, point.Y)
    End Function

    Private Shared Function Distance(point As Vector2, segment As Line) As Double
        Dim ax = segment.StartPoint.X, ay = segment.StartPoint.Y
        Dim dx = segment.EndPoint.X - ax, dy = segment.EndPoint.Y - ay
        Dim lengthSquared = dx * dx + dy * dy
        Dim t = If(lengthSquared <= 0, 0.0, Math.Max(0.0, Math.Min(1.0, ((point.X - ax) * dx + (point.Y - ay) * dy) / lengthSquared)))
        Dim px = ax + t * dx - point.X, py = ay + t * dy - point.Y
        Return Math.Sqrt(px * px + py * py)
    End Function

    ' Teljejoone tüüpi sirge, mis läbib ringi või kaare keskpunkti, on ava telg. Muu teljejoone tüüpi joon võib olla paindejoon: jääb alles.
    Private Shared Sub FindAxisLines(boxes As Dictionary(Of EntityObject, Box), found As HashSet(Of EntityObject), notes As List(Of String))
        Dim centres As New List(Of Vector2)
        For Each item In boxes.Keys
            If found.Contains(item) Then Continue For
            If TypeOf item Is Circle Then centres.Add(Flat(DirectCast(item, Circle).Center))
            If TypeOf item Is Arc Then centres.Add(Flat(DirectCast(item, Arc).Center))
        Next
        Dim removed = 0, kept = 0
        For Each line In boxes.Keys.OfType(Of Line)().ToList()
            If found.Contains(line) Then Continue For
            Dim name = DrawingCleaner.EffectiveLinetype(line).ToUpperInvariant()
            If Not (name.Contains("CENTER") OrElse name.Contains("CENTRE")) Then Continue For
            If centres.Any(Function(c) Distance(c, line) <= Tight) Then
                found.Add(line)
                removed += 1
            Else
                kept += 1
            End If
        Next
        If removed > 0 Then notes.Add("Avade teljejooni (teljejoone tüüpi sirge läbi ava keskpunkti) eemaldati " & removed.ToString(CultureInfo.InvariantCulture) & ".")
        If kept > 0 Then notes.Add("Teljejoone tüüpi jooni, mis ei läbi ühegi ava keskpunkti, jäi alles " & kept.ToString(CultureInfo.InvariantCulture) & ": need võivad olla paindejooned. Kontrolli ja eemalda vajadusel joonetüübi järgi.")
    End Sub

    ' Külgvaade: omaette nelja sirgega ristkülik, mis on suurima vaatega ühel kõrgusel (või ühel laiusel), sama ulatusega ja sellest kitsam.
    Private Shared Sub FindSideViews(boxes As Dictionary(Of EntityObject, Box), found As HashSet(Of EntityObject), notes As List(Of String))
        Dim rest = boxes.Keys.Where(Function(e) Not found.Contains(e)).ToList()
        If rest.Count < 5 OrElse rest.Count > MaxViewEntities Then Return
        Dim group(rest.Count - 1) As Integer
        For index = 0 To rest.Count - 1 : group(index) = index : Next
        Dim root As Func(Of Integer, Integer) = Function(index)
                                                    While group(index) <> index
                                                        group(index) = group(group(index))
                                                        index = group(index)
                                                    End While
                                                    Return index
                                                End Function
        For one = 0 To rest.Count - 1
            For other = one + 1 To rest.Count - 1
                If boxes(rest(one)).Meets(boxes(rest(other)), Tight) Then group(root(one)) = root(other)
            Next
        Next
        Dim views = Enumerable.Range(0, rest.Count).GroupBy(Function(index) root(index)).
            Select(Function(g) (Items:=g.Select(Function(index) rest(index)).ToList(), Area:=Box.Union(g.Select(Function(index) boxes(rest(index)))))).
            OrderByDescending(Function(v) v.Area.Width * v.Area.Height).ToList()
        If views.Count < 2 Then Return
        Dim main = views(0).Area
        For Each view In views.Skip(1)
            Dim side = view.Area
            If view.Items.Count <> 4 OrElse Not view.Items.All(Function(e) TypeOf e Is Line) Then Continue For
            Dim flats = view.Items.Select(Function(e) boxes(e)).ToList()
            Dim horizontal = flats.Where(Function(b) b.Height <= Tight AndAlso Math.Abs(b.Width - side.Width) <= Tight).Count()
            Dim vertical = flats.Where(Function(b) b.Width <= Tight AndAlso Math.Abs(b.Height - side.Height) <= Tight).Count()
            If horizontal <> 2 OrElse vertical <> 2 Then Continue For
            Dim beside = Math.Abs(side.MinY - main.MinY) <= Tight AndAlso Math.Abs(side.MaxY - main.MaxY) <= Tight AndAlso side.Width < main.Width
            Dim above = Math.Abs(side.MinX - main.MinX) <= Tight AndAlso Math.Abs(side.MaxX - main.MaxX) <= Tight AndAlso side.Height < main.Height
            If Not (beside OrElse above) Then Continue For
            For Each item In view.Items : found.Add(item) : Next
            notes.Add("Eemaldati külgvaade " & Fmt(side.Width) & " × " & Fmt(side.Height) & " mm (peavaatega " & If(beside, "ühel kõrgusel", "ühel laiusel") &
                      " olev ristkülik). Kui see on eraldi detail, lülita valik «joonise vormistus» välja.")
        Next
    End Sub

    Private Shared Function Fmt(value As Double) As String
        Return Math.Round(value, 1).ToString("0.#", CultureInfo.GetCultureInfo("et-EE"))
    End Function

    ' Objekti ulatust määravad punktid mudeli koordinaatides; Nothing = tüüp, mida siin ei hinnata (jääb alati alles).
    Private Shared Function Extent(entity As EntityObject, depth As Integer) As List(Of Vector2)
        If TypeOf entity Is Line Then
            Dim line = DirectCast(entity, Line)
            Return New List(Of Vector2) From {Flat(line.StartPoint), Flat(line.EndPoint)}
        End If
        If TypeOf entity Is Circle Then
            Dim circle = DirectCast(entity, Circle)
            Return New List(Of Vector2) From {New Vector2(circle.Center.X - circle.Radius, circle.Center.Y - circle.Radius), New Vector2(circle.Center.X + circle.Radius, circle.Center.Y + circle.Radius)}
        End If
        If TypeOf entity Is Arc Then
            Dim arc = DirectCast(entity, Arc)
            Dim points As New List(Of Vector2)
            Dim sweep = (arc.EndAngle - arc.StartAngle) Mod 360
            If sweep <= 0 Then sweep += 360
            Dim angles As New List(Of Double) From {arc.StartAngle, arc.StartAngle + sweep}
            For quadrant = -360 To 720 Step 90
                If quadrant > arc.StartAngle AndAlso quadrant < arc.StartAngle + sweep Then angles.Add(quadrant)
            Next
            For Each angle In angles
                points.Add(New Vector2(arc.Center.X + arc.Radius * Math.Cos(angle * Math.PI / 180), arc.Center.Y + arc.Radius * Math.Sin(angle * Math.PI / 180)))
            Next
            Return points
        End If
        If TypeOf entity Is Polyline2D Then Return DirectCast(entity, Polyline2D).Vertexes.Select(Function(v) v.Position).ToList()
        If TypeOf entity Is Insert AndAlso depth < 4 Then
            Dim insert = DirectCast(entity, Insert)
            Dim points As New List(Of Vector2)
            If insert.Block IsNot Nothing Then
                Dim cos = Math.Cos(insert.Rotation * Math.PI / 180), sin = Math.Sin(insert.Rotation * Math.PI / 180)
                For Each child In insert.Block.Entities
                    Dim inner = Extent(child, depth + 1)
                    If inner Is Nothing Then Continue For
                    For Each p In inner
                        Dim x = (p.X - insert.Block.Origin.X) * insert.Scale.X, y = (p.Y - insert.Block.Origin.Y) * insert.Scale.Y
                        points.Add(New Vector2(insert.Position.X + x * cos - y * sin, insert.Position.Y + x * sin + y * cos))
                    Next
                Next
            End If
            If points.Count = 0 Then points.Add(Flat(insert.Position))
            Return points
        End If
        Return Nothing
    End Function
End Class
