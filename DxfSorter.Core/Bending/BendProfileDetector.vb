Imports System.Globalization
Imports System.IO

Namespace Bending

    ' Joonise sirglõik või kaar (kaar vastupäeva nurgast A0 nurgani A1, radiaanides).
    Public Class DrawSegment
        Public Property IsArc As Boolean
        Public Property X1 As Double
        Public Property Y1 As Double
        Public Property X2 As Double
        Public Property Y2 As Double
        Public Property CX As Double
        Public Property CY As Double
        Public Property R As Double
        Public Property A0 As Double
        Public Property A1 As Double

        Public Shared Function Line(x1 As Double, y1 As Double, x2 As Double, y2 As Double) As DrawSegment
            Return New DrawSegment With {.X1 = x1, .Y1 = y1, .X2 = x2, .Y2 = y2}
        End Function

        Public Shared Function Arc(cx As Double, cy As Double, r As Double, a0 As Double, a1 As Double) As DrawSegment
            Return New DrawSegment With {.IsArc = True, .CX = cx, .CY = cy, .R = r, .A0 = a0, .A1 = a1,
                .X1 = cx + r * Math.Cos(a0), .Y1 = cy + r * Math.Sin(a0), .X2 = cx + r * Math.Cos(a1), .Y2 = cy + r * Math.Sin(a1)}
        End Function
    End Class

    ' Jooniselt leitud painutusprofiil (külgvaade): ääred välismõõtudes, paksus ja siseraadiused.
    Public Class DetectedProfile
        ' True: mõlemad otsad on sirge otsalõikega lehe otsad (kindel külgvaade). False: ots on kaldu, ümar või lõpeb teise joonega.
        Public Property Certain As Boolean
        Public ReadOnly Property Flanges As New List(Of BendFlange)
        Public Property Thickness As Double
        Public Property InnerRadii As Double() = Array.Empty(Of Double)()
        Public Property MinX As Double
        Public Property MinY As Double
        Public Property MaxX As Double
        Public Property MaxY As Double
        Public ReadOnly Property Warnings As New List(Of String)
        ''' <summary>Profiili keskjoon joonise koordinaatides äärte järjekorras: vaba ots, iga painde keskjoone teravnurk (sirgete
        ''' keskjoonte lõikepunkt), vaba ots. Mitmevaatelisel joonisel seob see lõike teiste vaadetega (ProfileDrawing).</summary>
        Public ReadOnly Property Path As New List(Of (X As Double, Y As Double))

        Public Function Describe() As String
            Dim culture = CultureInfo.CurrentCulture
            Return String.Join(" / ", Flanges.Select(Function(f) f.Length.ToString("0.##", culture))) & " mm, paksus " & Thickness.ToString("0.##", culture) & " mm, " & (Flanges.Count - 1).ToString(culture) & " painet"
        End Function
    End Class

    ' Painutusprofiili tuvastamine 2D-jooniselt (DXF/DWG): otsitakse külgvaadet, kus leht on joonistatud kahe paralleelse joonena.
    ' Paine = kaks sama keskpunkti ja sama nurgavahemikuga kaart, mille raadiuste vahe on lehe paksus. Paindest liigutakse mööda
    ' puutujasirgeid (ka tükkideks jagatud sirgeid) järgmise painde või lehe otsani. Väljund on välismõõdud nagu STEP-i profiilil, nii et
    ' pinnalaotus tuleb samast BendCalculator-ist.
    ' PIIRID: terava (raadiuseta) nurgaga joonistatud profiili ja plokkide sees olevat geomeetriat ei tuvastata; üles/alla on suhteline;
    ' kahe painde vahel peab olema sirge osa; nurk 1…179°.
    Public Module BendProfileDetector
        Private Const PointTolerance As Double = 0.02
        Private Const AngleTolerance As Double = 0.01

        Private Class Bend
            Public Inner As DrawSegment
            Public Outer As DrawSegment
            Public Sweep As Double
            ' Otsad: 0 = nurga A0 juures, 1 = nurga A1 juures. Link = (paine, ots) või Nothing; Flat = sirge osa pikkus sellest otsast.
            Public LinkBend As Bend() = New Bend(1) {}
            Public LinkEnd As Integer() = New Integer(1) {}
            Public Flat As Double() = New Double(1) {}
            ' Vaba otsa kontroll: mõlemad pinnad lõpevad sama kaugel ja otste vahe on lehe paksus (sirge otsalõige).
            Public SquareEnd As Boolean() = New Boolean(1) {}
            ' Vaba otsa keskpunkt (mõlema pinna otste keskel).
            Public EndMid As (X As Double, Y As Double)() = New (X As Double, Y As Double)(1) {}
            Public Used As Boolean

            Public Function PointAt(arc As DrawSegment, side As Integer) As (X As Double, Y As Double)
                Return If(side = 0, (arc.X1, arc.Y1), (arc.X2, arc.Y2))
            End Function
        End Class

        Private Function Near(ax As Double, ay As Double, bx As Double, by As Double) As Boolean
            Return Math.Abs(ax - bx) <= PointTolerance AndAlso Math.Abs(ay - by) <= PointTolerance
        End Function

        Private Function NearWithin(ax As Double, ay As Double, bx As Double, by As Double, tolerance As Double) As Boolean
            Return Math.Abs(ax - bx) <= tolerance AndAlso Math.Abs(ay - by) <= tolerance
        End Function

        Private Function AngleGap(a As Double, b As Double) As Double
            Dim d = (a - b) Mod (2 * Math.PI)
            If d > Math.PI Then d -= 2 * Math.PI
            If d < -Math.PI Then d += 2 * Math.PI
            Return Math.Abs(d)
        End Function

        ' Liigu punktist (x, y) suunas (dx, dy) mööda samasihilisi sirgeid; tagastab lõpp-punkti ja läbitud pikkuse.
        Private Function Travel(lines As List(Of DrawSegment), x As Double, y As Double, dx As Double, dy As Double, ByRef endX As Double, ByRef endY As Double) As Double
            Dim total = 0.0
            Dim visited As New HashSet(Of DrawSegment)
            Do
                Dim found As DrawSegment = Nothing, nextX = 0.0, nextY = 0.0, best = 0.0
                For Each line In lines
                    If visited.Contains(line) Then Continue For
                    For side = 0 To 1
                        Dim sx = If(side = 0, line.X1, line.X2), sy = If(side = 0, line.Y1, line.Y2), ox = If(side = 0, line.X2, line.X1), oy = If(side = 0, line.Y2, line.Y1)
                        If Not Near(sx, sy, x, y) Then Continue For
                        Dim vx = ox - sx, vy = oy - sy, length = Math.Sqrt(vx * vx + vy * vy)
                        If length < PointTolerance Then Continue For
                        ' Samasihiline ja samasuunaline.
                        If Math.Abs(vx * dy - vy * dx) / length > 0.01 OrElse vx * dx + vy * dy <= 0 Then Continue For
                        If length > best Then
                            found = line : nextX = ox : nextY = oy : best = length
                        End If
                    Next
                Next
                If found Is Nothing Then Exit Do
                visited.Add(found)
                total += best
                x = nextX : y = nextY
            Loop
            endX = x : endY = y
            Return total
        End Function

        Public Function Detect(segments As IEnumerable(Of DrawSegment), Optional requireClosedEnds As Boolean = False, Optional keepUncertain As Boolean = False) As List(Of DetectedProfile)
            Dim profiles As New List(Of DetectedProfile)
            If segments Is Nothing Then Return profiles
            Dim all = segments.ToList()
            Dim lines = all.Where(Function(s) Not s.IsArc).ToList()
            Dim arcs = all.Where(Function(s) s.IsArc AndAlso s.R > 0).ToList()
            ' 1. Painded: sama keskpunkti ja nurgavahemikuga kaarepaarid.
            Dim bends As New List(Of Bend)
            Dim taken As New HashSet(Of DrawSegment)
            For i = 0 To arcs.Count - 1
                If taken.Contains(arcs(i)) Then Continue For
                For j = i + 1 To arcs.Count - 1
                    If taken.Contains(arcs(j)) Then Continue For
                    Dim a = arcs(i), b = arcs(j)
                    If Not Near(a.CX, a.CY, b.CX, b.CY) OrElse Math.Abs(a.R - b.R) < 0.2 Then Continue For
                    If AngleGap(a.A0, b.A0) > AngleTolerance OrElse AngleGap(a.A1, b.A1) > AngleTolerance Then Continue For
                    Dim sweep = (a.A1 - a.A0) Mod (2 * Math.PI)
                    If sweep < 0 Then sweep += 2 * Math.PI
                    If sweep < Math.PI / 180 OrElse sweep > 179 * Math.PI / 180 Then Continue For
                    bends.Add(New Bend With {.Inner = If(a.R < b.R, a, b), .Outer = If(a.R < b.R, b, a), .Sweep = sweep})
                    taken.Add(a) : taken.Add(b)
                    Exit For
                Next
            Next
            If bends.Count = 0 Then Return profiles
            ' 2. Igast painde otsast mööda mõlemat pinda järgmise painde või lehe otsani.
            For Each bend In bends
                For side = 0 To 1
                    Dim angle = If(side = 0, bend.Inner.A0, bend.Inner.A1)
                    ' Kaarest eemale: A0 juures päripäeva puutuja, A1 juures vastupäeva puutuja.
                    Dim dx = If(side = 0, Math.Sin(angle), -Math.Sin(angle)), dy = If(side = 0, -Math.Cos(angle), Math.Cos(angle))
                    Dim innerPoint = bend.PointAt(bend.Inner, side), outerPoint = bend.PointAt(bend.Outer, side)
                    Dim ix, iy, ox, oy As Double
                    Dim innerLength = Travel(lines, innerPoint.X, innerPoint.Y, dx, dy, ix, iy)
                    Dim outerLength = Travel(lines, outerPoint.X, outerPoint.Y, dx, dy, ox, oy)
                    bend.Flat(side) = Math.Max(innerLength, outerLength)
                    bend.EndMid(side) = ((ix + ox) / 2, (iy + oy) / 2)
                    Dim gap = Math.Sqrt((ix - ox) ^ 2 + (iy - oy) ^ 2), sheet = bend.Outer.R - bend.Inner.R
                    ' PDF-is võib otsalõike joon olla joone paksuse võrra (töökoja PDF: 0,1 mm t8 juures) pindade otstest eemal:
                    ' otsalõike lubatud nihe on 5 % lehe paksusest (vähemalt punkti tolerants), mõõtkavast sõltumata.
                    Dim capTolerance = Math.Max(PointTolerance, 0.05 * sheet)
                    bend.SquareEnd(side) = Math.Abs(innerLength - outerLength) <= 0.05 AndAlso Math.Abs(gap - sheet) <= 0.05 AndAlso
                        (Not requireClosedEnds OrElse lines.Any(Function(line) (NearWithin(line.X1, line.Y1, ix, iy, capTolerance) AndAlso NearWithin(line.X2, line.Y2, ox, oy, capTolerance)) OrElse
                            (NearWithin(line.X2, line.Y2, ix, iy, capTolerance) AndAlso NearWithin(line.X1, line.Y1, ox, oy, capTolerance))))
                    For Each other In bends
                        If other Is bend Then Continue For
                        For otherSide = 0 To 1
                            Dim p = other.PointAt(other.Inner, otherSide), q = other.PointAt(other.Outer, otherSide)
                            ' Z-kujul on ühe painde sisepind järgmise välispind: võrdle mõlemat pidi.
                            If (Near(ix, iy, p.X, p.Y) AndAlso Near(ox, oy, q.X, q.Y)) OrElse (Near(ix, iy, q.X, q.Y) AndAlso Near(ox, oy, p.X, p.Y)) Then
                                bend.LinkBend(side) = other
                                bend.LinkEnd(side) = otherSide
                                bend.Flat(side) = (innerLength + outerLength) / 2
                            End If
                        Next
                    Next
                Next
            Next
            ' 3. Ahelad vabast otsast vaba otsani.
            For Each start In bends
                If start.Used Then Continue For
                Dim freeSide = If(start.LinkBend(0) Is Nothing, 0, If(start.LinkBend(1) Is Nothing, 1, -1))
                If freeSide < 0 Then Continue For
                Dim profile As New DetectedProfile
                Dim radii As New List(Of Double), flats As New List(Of Double), angles As New List(Of Double), ups As New List(Of Boolean), chain As New List(Of Bend)
                Dim current = start, entry = freeSide, ok = True
                Dim certain = start.SquareEnd(freeSide)
                flats.Add(start.Flat(freeSide))
                profile.Path.Add(start.EndMid(freeSide))
                Do
                    If current.Used Then
                        ok = False : Exit Do
                    End If
                    current.Used = True
                    chain.Add(current)
                    Dim leave = 1 - entry
                    angles.Add(current.Sweep * 180 / Math.PI)
                    ' Sisenemine A0 otsast ja väljumine A1 otsast = vastupäeva = pööre vasakule = "üles".
                    ups.Add(entry = 0)
                    radii.Add(current.Inner.R)
                    flats.Add(current.Flat(leave))
                    ' Keskjoone teravnurk: kaare keskpunktist poolitaja suunas (r + t/2) / cos(pööre/2).
                    Dim half = current.Sweep / 2, middle = current.Inner.A0 + half
                    Dim reach = (current.Inner.R + (current.Outer.R - current.Inner.R) / 2) / Math.Cos(half)
                    profile.Path.Add((current.Inner.CX + reach * Math.Cos(middle), current.Inner.CY + reach * Math.Sin(middle)))
                    Dim following = current.LinkBend(leave)
                    If following Is Nothing Then
                        certain = certain AndAlso current.SquareEnd(leave)
                        profile.Path.Add(current.EndMid(leave))
                        Exit Do
                    End If
                    entry = current.LinkEnd(leave)
                    current = following
                Loop
                If Not ok OrElse chain.Count = 0 Then Continue For
                Dim t = chain(0).Outer.R - chain(0).Inner.R
                If chain.Any(Function(b) Math.Abs((b.Outer.R - b.Inner.R) - t) > 0.05) Then Continue For
                ' Otsaäärteta kaarejupp (nt ümardatud nurk pealtvaates) ei ole lehe profiil: vähemalt üks sirge osa peab olema paksusest pikem.
                If flats.All(Function(f) f < t) Then Continue For
                profile.Thickness = Math.Round(t, 3)
                profile.Certain = certain
                If Not certain Then profile.Warnings.Add("Profiili ots ei ole sirge otsalõikega: see võib olla ka muu vaate ümardatud nurk. Kontrolli mõõte.")
                If ups.Where(Function(u) u).Count() * 2 < ups.Count Then ups = ups.Select(Function(u) Not u).ToList()
                For i = 0 To flats.Count - 1
                    Dim length = flats(i)
                    If i > 0 Then length += (radii(i - 1) + t) * Math.Tan(angles(i - 1) * Math.PI / 360)
                    If i < angles.Count Then length += (radii(i) + t) * Math.Tan(angles(i) * Math.PI / 360)
                    Dim flange As New BendFlange With {.Length = Math.Round(length, 3)}
                    If i < angles.Count Then
                        flange.BendAngle = Math.Round(angles(i), 2)
                        flange.Up = ups(i)
                    End If
                    profile.Flanges.Add(flange)
                    If flats(i) < PointTolerance Then profile.Warnings.Add("Äär " & (i + 1).ToString(CultureInfo.InvariantCulture) & ": sirget osa ei leitud; kontrolli mõõtu.")
                Next
                profile.InnerRadii = radii.ToArray()
                profile.MinX = chain.Min(Function(b) Math.Min(Math.Min(b.Outer.X1, b.Outer.X2), b.Outer.CX - b.Outer.R))
                profile.MaxX = chain.Max(Function(b) Math.Max(Math.Max(b.Outer.X1, b.Outer.X2), b.Outer.CX + b.Outer.R))
                profile.MinY = chain.Min(Function(b) Math.Min(Math.Min(b.Outer.Y1, b.Outer.Y2), b.Outer.CY - b.Outer.R))
                profile.MaxY = chain.Max(Function(b) Math.Max(Math.Max(b.Outer.Y1, b.Outer.Y2), b.Outer.CY + b.Outer.R))
                profiles.Add(profile)
            Next
            ' Peegelvaade annab sama profiili teist korda: jäta erinevad alles (ka tagurpidi järjekord loetakse samaks).
            Dim distinct As New List(Of DetectedProfile)
            ' Kui leidub kindel külgvaade, jäetakse ebakindlad (nt pealtvaate ümardatud nurgad) kõrvale.
            If Not keepUncertain AndAlso profiles.Any(Function(p) p.Certain) Then profiles = profiles.Where(Function(p) p.Certain).ToList()
            For Each profile In profiles.OrderByDescending(Function(p) p.Flanges.Count).ThenBy(Function(p) p.MinX).ThenByDescending(Function(p) p.MaxY)
                ' Mitmevaatelisel lehel (ProfileDrawing) on vaja iga koopia asukohta: lõige ja sama kujuga skeem on eri kohtades.
                If keepUncertain OrElse Not distinct.Any(Function(d) SameShape(d, profile)) Then distinct.Add(profile)
            Next
            Return distinct
        End Function

        Private Function SameShape(a As DetectedProfile, b As DetectedProfile) As Boolean
            If a.Flanges.Count <> b.Flanges.Count OrElse Math.Abs(a.Thickness - b.Thickness) > 0.01 Then Return False
            Dim n = a.Flanges.Count
            Dim forward = True, backward = True
            For i = 0 To n - 1
                If Math.Abs(a.Flanges(i).Length - b.Flanges(i).Length) > 0.01 Then forward = False
                If Math.Abs(a.Flanges(i).Length - b.Flanges(n - 1 - i).Length) > 0.01 Then backward = False
            Next
            For i = 0 To n - 2
                If Math.Abs(a.Flanges(i).BendAngle - b.Flanges(i).BendAngle) > 0.05 Then forward = False
                If Math.Abs(a.Flanges(i).BendAngle - b.Flanges(n - 2 - i).BendAngle) > 0.05 Then backward = False
            Next
            Return forward OrElse backward
        End Function

        ' Joonise nähtavad sirged ja kaared (mudeliruum; polüjooned lahti võetud; varjatud, telg- ja abijooned välja jäetud).
        ' DWG loetakse olemasoleva DwgCleaningInput-iga (jooniste puhastaja lugeja); uut DWG-lugejat ei lisata.
        Public Function Load(fileName As String) As List(Of DrawSegment)
            Return ReadSegments(LoadDocument(fileName))
        End Function

        ''' <summary>Joonis netDxf-dokumendiks: DWG puhastaja lugejaga, DXF (ka vanad versioonid) BendDxf-iga.</summary>
        ''' <summary>Jätab alles profiilid, mille paksus klapib joonise tekstis oleva paksusega — kas 1:1 või mõõtkava järgi.
        ''' Joonislehelt (nurgatempel, lõiked, viirutus) leiab otsija kergesti juhusliku „lehe“; see kontroll hoiab need välja.
        ''' Kui joonisel paksust kirjas ei ole, jäävad kõik profiilid alles.</summary>
        Public Function MatchingThickness(profiles As List(Of DetectedProfile), facts As DrawingFacts) As List(Of DetectedProfile)
            If profiles Is Nothing OrElse profiles.Count = 0 Then Return profiles
            If facts Is Nothing OrElse Not (facts.Thickness > 0) Then Return profiles
            Dim wanted As New List(Of Double) From {facts.Thickness}
            If facts.DrawingScale > 1 Then wanted.Add(facts.Thickness / facts.DrawingScale)
            Return profiles.Where(Function(p) wanted.Any(Function(w) Math.Abs(p.Thickness - w) <= Math.Max(0.2, 0.1 * w))).ToList()
        End Function

        Public Function LoadDocument(fileName As String) As netDxf.DxfDocument
            If String.Equals(Path.GetExtension(fileName), ".dwg", StringComparison.OrdinalIgnoreCase) Then
                ' Sama lugeja mis jooniste puhastajal: mõõdud, tekstid ja täited jäetakse välja, geomeetria jääb.
                Dim cleaned = DwgCleaningInput.Read(Drawing.ReadInputBytes(fileName), New CleaningOptions())
                Return DxfStructureCheck.Load(cleaned.Data)
            End If
            ' R10-R14 DXF loetakse BendDxf-iga; mõõdud, tekstid ja toetamata objektid jäetakse külgvaates vahele.
            Return BendDxf.Load(fileName, strict:=False)
        End Function

        Private Function ReadSegments(document As netDxf.DxfDocument) As List(Of DrawSegment)
            Dim result As New List(Of DrawSegment)
            Dim pending As New List(Of netDxf.Entities.EntityObject)
            pending.AddRange(document.Entities.Lines)
            pending.AddRange(document.Entities.Arcs)
            For Each polyline In document.Entities.Polylines2D
                If Visible(polyline) Then pending.AddRange(polyline.Explode())
            Next
            ' Splain (CAD-i laotuses ja külgvaates on kaared sageli splainidena) asendatakse kaarega, kui punktid on ühel ringil;
            ' muidu jäetakse vahele, et murdjoonest ei tekiks valesid paindekaari.
            For Each spline In document.Entities.Splines
                If Not Visible(spline) Then Continue For
                Dim fitted = FlatBlank.TryFitArc(FlatBlank.SamplePoints(spline))
                If fitted IsNot Nothing Then result.Add(fitted)
            Next
            For Each entity In pending
                If Not Visible(entity) Then Continue For
                Dim line = TryCast(entity, netDxf.Entities.Line)
                If line IsNot Nothing Then
                    result.Add(DrawSegment.Line(line.StartPoint.X, line.StartPoint.Y, line.EndPoint.X, line.EndPoint.Y))
                    Continue For
                End If
                Dim arc = TryCast(entity, netDxf.Entities.Arc)
                If arc Is Nothing Then Continue For
                If arc.Normal.Z < 0 Then
                    ' Ümberpööratud kaar: netDxf annab keskpunkti maailmakoordinaatides, nurgad aga objekti koordinaatides,
                    ' kus x on vastupidi. Joonisel on see kaar vastupäeva nurgast 180° − lõpp nurgani 180° − algus.
                    result.Add(DrawSegment.Arc(arc.Center.X, arc.Center.Y, arc.Radius, (180 - arc.EndAngle) * Math.PI / 180, (180 - arc.StartAngle) * Math.PI / 180))
                Else
                    result.Add(DrawSegment.Arc(arc.Center.X, arc.Center.Y, arc.Radius, arc.StartAngle * Math.PI / 180, arc.EndAngle * Math.PI / 180))
                End If
            Next
            Return result
        End Function

        Private Function Visible(entity As netDxf.Entities.EntityObject) As Boolean
            If String.Equals(entity.Layer?.Name, FlatPatternExport.BendLayer, StringComparison.OrdinalIgnoreCase) Then Return False
            Dim name = If(entity.Linetype Is Nothing, "", entity.Linetype.Name).ToUpperInvariant()
            If name = "BYLAYER" AndAlso entity.Layer IsNot Nothing AndAlso entity.Layer.Linetype IsNot Nothing Then name = entity.Layer.Linetype.Name.ToUpperInvariant()
            Return Not (name.Contains("HIDDEN") OrElse name.Contains("CENTER") OrElse name.Contains("PHANTOM") OrElse name.Contains("DASH") OrElse name.Contains("DOT"))
        End Function

        ''' <summary>Joonise nähtavad sirged ja kaared (sama valik, mida profiili otsija kasutab).</summary>
        Public Function Segments(document As netDxf.DxfDocument) As List(Of DrawSegment)
            Return ReadSegments(document)
        End Function

        Public Function DetectFile(fileName As String) As List(Of DetectedProfile)
            Return Detect(Load(fileName))
        End Function

        Public Function DetectDrawing(document As netDxf.DxfDocument, Optional requireClosedEnds As Boolean = False, Optional keepUncertain As Boolean = False) As List(Of DetectedProfile)
            Return Detect(ReadSegments(document), requireClosedEnds, keepUncertain)
        End Function
    End Module
End Namespace
