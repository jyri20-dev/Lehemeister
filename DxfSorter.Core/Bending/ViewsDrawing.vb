Imports System.Globalization
Imports System.IO
Imports netDxf
Imports netDxf.Entities

Namespace Bending

    ''' <summary>Painutatud detaili joonis vaadetega, millel lahtilaotust ei ole (kasutaja soov 14.12.2026, nt U-kronstein):
    ''' eestvaade näitab profiili (paksus, siseraadiused, nurgad), pealt-/altvaade ja külgvaade näitavad pindu tõelises suuruses
    ''' (detaili laius, avad, otste kuju). Vaated on projektsioonis: pealtvaade profiili all või kohal sama laiusega, külgvaade
    ''' profiili kõrval sama kõrgusega.
    ''' Lahtilaotus tehakse BentSolidStep-i K-teguriga nagu ProfileDrawing-is (painutatud mudeli mõõdud = joonise mõõdud);
    ''' töökoja laotuse (pingi mahaarvamised) annab Painutus STEP-i teed.
    ''' Sügavus mõõdetakse vaate profiilipoolsest servast (ISO E projektsioon). Kolmanda nurga joonisel tuleb detail peegelpildis,
    ''' mis on sama, mis lehe ümberpööramine (lahtilaotus ja painded sobivad, ainult suund on vastupidi).</summary>
    Public Module ViewsDrawing

        Private Const Tol As Double = 0.06

        Private Class SheetView
            Public MinX As Double, MinY As Double, MaxX As Double, MaxY As Double
            ''' <summary>True: pealt-/altvaade (ühine telg x, sügavus y); False: külgvaade (ühine telg y, sügavus x).</summary>
            Public Vertical As Boolean
            ''' <summary>+1: vaade on profiilist üleval/paremal, −1: all/vasakul.</summary>
            Public Away As Integer
            Public Gap As Double
            Public Outline As New List(Of DrawSegment)
            Public Inner As New List(Of List(Of DrawSegment))

            Public ReadOnly Property Depth As Double
                Get
                    Return If(Vertical, MaxY - MinY, MaxX - MinX)
                End Get
            End Property

            ''' <summary>Vaate serv, mis on profiili poole (sügavus 0).</summary>
            Public ReadOnly Property Near As Double
                Get
                    Return If(Vertical, If(Away < 0, MaxY, MinY), If(Away < 0, MaxX, MinX))
                End Get
            End Property

            Public Function Contains(x As Double, y As Double, margin As Double) As Boolean
                Return x > MinX + margin AndAlso x < MaxX - margin AndAlso y > MinY + margin AndAlso y < MaxY - margin
            End Function
        End Class

        ''' <summary>Profiili sirge osa (äärik) lahtilaotuses.</summary>
        Private Class Flange
            Public Index As Integer
            ''' <summary>True: äärik on rõhtne (näha pealt-/altvaates), False: püstine (näha külgvaates), Nothing-väärtust ei ole: vt Axis.</summary>
            Public AlongX As Boolean
            Public Aligned As Boolean
            Public StartC As Double
            Public DirSign As Double
            Public Start As Double
            Public Straight As Double
            Public MidX As Double
            Public MidY As Double
        End Class

        ''' <summary>Loeb vaadetega joonise. document joonise ühikutes, facts joonise tekstist (paksus, mõõtkava, avad).
        ''' thruAll: joonisel on ava märge THRU ALL (ava läbib kõik samas suunas olevad äärikud). Nothing, kui profiili koos pealt- või
        ''' külgvaatega ei leitud. Viskab InvalidDataException-i, kui profiil ja vaated on olemas, aga laotust ei saa teha.</summary>
        Public Function Read(document As DxfDocument, facts As DrawingFacts, Optional thruAll As Boolean = False) As ProfileDrawingResult
            If document Is Nothing Then Return Nothing
            If facts Is Nothing Then facts = New DrawingFacts()
            Dim scale = If(Double.IsFinite(facts.DrawingScale) AndAlso facts.DrawingScale > 0, facts.DrawingScale, 1.0)
            Dim segments = BendProfileDetector.Segments(document)
            Dim profiles = BendProfileDetector.DetectDrawing(document, False, True).Where(Function(p) p.Path.Count = p.Flanges.Count + 1 AndAlso p.Flanges.Count >= 2).ToList()
            If Double.IsFinite(facts.Thickness) AndAlso facts.Thickness > 0 Then
                Dim wanted = facts.Thickness / scale
                profiles = profiles.Where(Function(p) Math.Abs(p.Thickness - wanted) <= Math.Max(0.03, 0.1 * wanted)).ToList()
            End If
            For Each candidate In profiles.OrderByDescending(Function(p) BoxOf(p).Area)
                Dim box = BoxOf(candidate)
                Dim views = FindViews(box, segments)
                If views.Count = 0 Then Continue For
                Return Build(candidate, views, document, facts, scale, thruAll)
            Next
            Return Nothing
        End Function

        ' ---------- profiil ja vaated ----------

        ''' <summary>Profiili väliskast keskjoone tippudest (iga äärik ± pool paksust).</summary>
        Private Function BoxOf(profile As DetectedProfile) As (MinX As Double, MinY As Double, MaxX As Double, MaxY As Double, Area As Double)
            Dim minX = Double.MaxValue, minY = Double.MaxValue, maxX = Double.MinValue, maxY = Double.MinValue
            Dim half = profile.Thickness / 2
            For k = 0 To profile.Path.Count - 2
                Dim a = profile.Path(k), b = profile.Path(k + 1)
                Dim dx = b.X - a.X, dy = b.Y - a.Y, l = Math.Sqrt(dx * dx + dy * dy)
                If l < 0.000001 Then Continue For
                Dim nx = -dy / l * half, ny = dx / l * half
                For Each q In {(a.X + nx, a.Y + ny), (a.X - nx, a.Y - ny), (b.X + nx, b.Y + ny), (b.X - nx, b.Y - ny)}
                    minX = Math.Min(minX, q.Item1) : maxX = Math.Max(maxX, q.Item1)
                    minY = Math.Min(minY, q.Item2) : maxY = Math.Max(maxY, q.Item2)
                Next
            Next
            Return (minX, minY, maxX, maxY, (maxX - minX) * (maxY - minY))
        End Function

        ''' <summary>Projektsioonis vaated: ühendatud joonte rühm, mille ulatus ühel teljel on sama mis profiilil ja mis on profiilist
        ''' üleval/all (pealtvaade) või kõrval (külgvaade). Igas suunas lähim.</summary>
        Private Function FindViews(box As (MinX As Double, MinY As Double, MaxX As Double, MaxY As Double, Area As Double), segments As List(Of DrawSegment)) As List(Of SheetView)
            Dim outside = segments.Where(Function(sg)
                                             Dim b = Bounds(sg)
                                             Return b.MaxX < box.MinX - Tol OrElse b.MinX > box.MaxX + Tol OrElse b.MaxY < box.MinY - Tol OrElse b.MinY > box.MaxY + Tol
                                         End Function).ToList()
            Dim groups = Components(outside)
            Dim found As New List(Of SheetView)
            Dim tolX = Math.Max(0.3, 0.01 * (box.MaxX - box.MinX)), tolY = Math.Max(0.3, 0.01 * (box.MaxY - box.MinY))
            For Each group In groups
                Dim gx0 = Double.MaxValue, gy0 = Double.MaxValue, gx1 = Double.MinValue, gy1 = Double.MinValue
                For Each sg In group
                    Dim b = Bounds(sg)
                    gx0 = Math.Min(gx0, b.MinX) : gy0 = Math.Min(gy0, b.MinY) : gx1 = Math.Max(gx1, b.MaxX) : gy1 = Math.Max(gy1, b.MaxY)
                Next
                ' Vaade on kinnine joonis: igal joone otsal on naaber (lahtisi otsi ei ole), mitte juhuslik puutuvate joonte rühm.
                Dim ends = group.SelectMany(Function(sg) {(sg.X1, sg.Y1), (sg.X2, sg.Y2)}).ToList()
                Dim dangling = ends.Where(Function(e) ends.Where(Function(o) Math.Abs(o.Item1 - e.Item1) <= 0.02 AndAlso Math.Abs(o.Item2 - e.Item2) <= 0.02).Count() < 2).Count()
                If dangling > 0 Then Continue For
                Dim candidate As SheetView = Nothing
                If Math.Abs(gx0 - box.MinX) <= tolX AndAlso Math.Abs(gx1 - box.MaxX) <= tolX AndAlso gy1 - gy0 > 1 Then
                    If gy1 < box.MinY Then candidate = New SheetView With {.Vertical = True, .Away = -1, .Gap = box.MinY - gy1}
                    If gy0 > box.MaxY Then candidate = New SheetView With {.Vertical = True, .Away = 1, .Gap = gy0 - box.MaxY}
                ElseIf Math.Abs(gy0 - box.MinY) <= tolY AndAlso Math.Abs(gy1 - box.MaxY) <= tolY AndAlso gx1 - gx0 > 1 Then
                    If gx1 < box.MinX Then candidate = New SheetView With {.Vertical = False, .Away = -1, .Gap = box.MinX - gx1}
                    If gx0 > box.MaxX Then candidate = New SheetView With {.Vertical = False, .Away = 1, .Gap = gx0 - box.MaxX}
                End If
                If candidate Is Nothing Then Continue For
                candidate.MinX = gx0 : candidate.MinY = gy0 : candidate.MaxX = gx1 : candidate.MaxY = gy1
                candidate.Outline.AddRange(group)
                Dim existing = found.FirstOrDefault(Function(v) v.Vertical = candidate.Vertical AndAlso v.Away = candidate.Away)
                If existing IsNot Nothing Then
                    If existing.Gap <= candidate.Gap Then Continue For
                    found.Remove(existing)
                End If
                found.Add(candidate)
            Next
            ' Vaate sees olevad eraldi kinnised kujundid (pikliku ava, sälgu jms) – ringid tulevad eraldi.
            For Each sheetView In found
                For Each group In groups
                    If group Is sheetView.Outline OrElse sheetView.Outline.Contains(group(0)) Then Continue For
                    If Not group.All(Function(sg)
                                         Dim b = Bounds(sg)
                                         Return sheetView.Contains(b.MinX, b.MinY, 0) AndAlso sheetView.Contains(b.MaxX, b.MaxY, 0)
                                     End Function) Then Continue For
                    For Each chain In FlatBlank.ChainsOf(group)
                        If FlatBlank.ChainIsClosed(chain) Then sheetView.Inner.Add(chain)
                    Next
                Next
            Next
            Return found
        End Function

        ''' <summary>Joonte rühmad, mille otsad puutuvad (0,02 ühikut).</summary>
        Private Function Components(segments As List(Of DrawSegment)) As List(Of List(Of DrawSegment))
            Dim parent = Enumerable.Range(0, segments.Count).ToArray()
            Dim find As Func(Of Integer, Integer) = Nothing
            find = Function(i As Integer) As Integer
                       While parent(i) <> i
                           parent(i) = parent(parent(i))
                           i = parent(i)
                       End While
                       Return i
                   End Function
            Dim ends = segments.Select(Function(sg) {(sg.X1, sg.Y1), (sg.X2, sg.Y2)}).ToList()
            ' Otsad ruudustikku (0,02-ühikuline täpsus): naabrid ainult samas või kõrvalruudus.
            Const cell As Double = 0.05
            Dim grid As New Dictionary(Of (Long, Long), List(Of Integer))
            For i = 0 To segments.Count - 1
                For Each e In ends(i)
                    Dim key = (CLng(Math.Floor(e.Item1 / cell)), CLng(Math.Floor(e.Item2 / cell)))
                    Dim list As List(Of Integer) = Nothing
                    If Not grid.TryGetValue(key, list) Then
                        list = New List(Of Integer)
                        grid(key) = list
                    End If
                    list.Add(i)
                Next
            Next
            For i = 0 To segments.Count - 1
                For Each e In ends(i)
                    Dim gx = CLng(Math.Floor(e.Item1 / cell)), gy = CLng(Math.Floor(e.Item2 / cell))
                    For ix = gx - 1 To gx + 1
                        For iy = gy - 1 To gy + 1
                            Dim list As List(Of Integer) = Nothing
                            If Not grid.TryGetValue((ix, iy), list) Then Continue For
                            For Each j In list
                                If j = i Then Continue For
                                If ends(j).Any(Function(f) Math.Abs(f.Item1 - e.Item1) <= 0.02 AndAlso Math.Abs(f.Item2 - e.Item2) <= 0.02) Then
                                    Dim a = find(i), b = find(j)
                                    If a <> b Then parent(a) = b
                                End If
                            Next
                        Next
                    Next
                Next
            Next
            Return Enumerable.Range(0, segments.Count).GroupBy(Function(i) find(i)).Select(Function(g) g.Select(Function(i) segments(i)).ToList()).ToList()
        End Function

        Private Function Bounds(sg As DrawSegment) As (MinX As Double, MinY As Double, MaxX As Double, MaxY As Double)
            If Not sg.IsArc Then Return (Math.Min(sg.X1, sg.X2), Math.Min(sg.Y1, sg.Y2), Math.Max(sg.X1, sg.X2), Math.Max(sg.Y1, sg.Y2))
            Dim pts = ArcPoints(sg, 24)
            Return (pts.Min(Function(q) q.X), pts.Min(Function(q) q.Y), pts.Max(Function(q) q.X), pts.Max(Function(q) q.Y))
        End Function

        Private Function ArcPoints(sg As DrawSegment, count As Integer) As List(Of (X As Double, Y As Double))
            Dim sweep = Normalize(sg.A1 - sg.A0)
            If sweep < 0.000001 Then sweep = 2 * Math.PI
            Return Enumerable.Range(0, count + 1).Select(Function(i)
                                                              Dim a = sg.A0 + sweep * i / count
                                                              Return (sg.CX + sg.R * Math.Cos(a), sg.CY + sg.R * Math.Sin(a))
                                                          End Function).ToList()
        End Function

        Private Function Normalize(a As Double) As Double
            Dim r = a Mod (2 * Math.PI)
            If r < 0 Then r += 2 * Math.PI
            Return r
        End Function

        ' ---------- laotus ----------

        Private Function Build(profile As DetectedProfile, views As List(Of SheetView), document As DxfDocument, facts As DrawingFacts, scale As Double, thruAll As Boolean) As ProfileDrawingResult
            Dim culture = CultureInfo.CurrentCulture
            Dim result As New ProfileDrawingResult
            Dim n = profile.Flanges.Count - 1
            Dim t = Snap(profile.Thickness * scale, If(Double.IsFinite(facts.Thickness), {facts.Thickness}, Array.Empty(Of Double)()), 0.15)
            Dim pts = profile.Path.Select(Function(q) (X:=q.X * scale, Y:=q.Y * scale)).ToList()
            Dim radii = profile.InnerRadii.Select(Function(r) Snap(r * scale, facts.Radii, 0.15)).ToList()
            Dim angles = Enumerable.Range(0, n).Select(Function(j) SnapAngle(profile.Flanges(j).BendAngle)).ToList()
            Dim dirs = Enumerable.Range(0, n + 1).Select(Function(k)
                                                             Dim dx = pts(k + 1).X - pts(k).X, dy = pts(k + 1).Y - pts(k).Y, l = Math.Sqrt(dx * dx + dy * dy)
                                                             Return (X:=dx / l, Y:=dy / l)
                                                         End Function).ToList()
            Dim turn = Enumerable.Range(0, n).Select(Function(j) Math.Sign(dirs(j).X * dirs(j + 1).Y - dirs(j).Y * dirs(j + 1).X)).ToList()

            ' Sügavus (detaili laius painde suunas) vaadetest; mitme vaate korral peavad need klappima.
            Dim depths = views.Select(Function(v) v.Depth * scale).ToList()
            Dim width = Math.Round(depths(0), 2)
            If depths.Any(Function(d) Math.Abs(d - depths(0)) > 0.5) Then
                result.Notes.Add("Vaadete laiused erinevad (" & String.Join(" / ", depths.Select(Function(d) d.ToString("0.##", culture))) & " mm): kasutan " & width.ToString("0.##", culture) & " mm.")
            End If

            ' Lahtilaotus BentSolidStep-i K-teguriga (nagu ProfileDrawing): sirge osa = keskjoone pikkus − tagasiaste, paindetsoon β·(r + K·t).
            Dim kFactor = BentSolidStep.KFactor
            Dim beta = angles.Select(Function(a) a * Math.PI / 180).ToList()
            Dim setback = Enumerable.Range(0, n).Select(Function(j) (radii(j) + t / 2) * Math.Tan(beta(j) / 2)).ToList()
            Dim zone = Enumerable.Range(0, n).Select(Function(j) beta(j) * (radii(j) + kFactor * t)).ToList()
            Dim flanges As New List(Of Flange)
            Dim pos = 0.0
            For k = 0 To n
                Dim l = Math.Sqrt((pts(k + 1).X - pts(k).X) ^ 2 + (pts(k + 1).Y - pts(k).Y) ^ 2)
                Dim before = If(k > 0, setback(k - 1), 0), after = If(k < n, setback(k), 0)
                Dim f = l - before - after
                If f < -0.01 Then Throw New InvalidDataException("Profiili osa " & (k + 1).ToString(culture) & " on painde raadiuse jaoks liiga lühike.")
                f = Math.Max(0, f)
                Dim alongX = Math.Abs(dirs(k).X) > 0.999, alongY = Math.Abs(dirs(k).Y) > 0.999
                Dim sx = pts(k).X + dirs(k).X * before, sy = pts(k).Y + dirs(k).Y * before
                flanges.Add(New Flange With {.Index = k, .AlongX = alongX, .Aligned = alongX OrElse alongY, .StartC = If(alongX, sx, sy),
                    .DirSign = If(alongX, Math.Sign(dirs(k).X), Math.Sign(dirs(k).Y)), .Start = pos, .Straight = f,
                    .MidX = (pts(k).X + pts(k + 1).X) / 2, .MidY = (pts(k).Y + pts(k + 1).Y) / 2})
                pos += f + If(k < n, zone(k), 0)
            Next
            Dim total = pos
            If t > 30 OrElse width > 4000 OrElse total > 15000 Then
                Throw New InvalidDataException("Vaadetest tuleks ebatavaline detail (paksus " & t.ToString("0.##", culture) & " mm, laotus " & width.ToString("0.#", culture) & " × " & total.ToString("0.#", culture) & " mm): kontrolli joonise mõõtkava.")
            End If

            ' Vaate punkt → laotus: X = sügavus vaate profiilipoolsest servast, Y = koht laotuses (äärikul oma alguse järgi).
            Dim viewOf = Function(f As Flange) As SheetView
                             If Not f.Aligned Then Return Nothing
                             Return views.Where(Function(v) v.Vertical = f.AlongX).OrderBy(Function(v) v.Gap).FirstOrDefault()
                         End Function
            Dim along = Function(f As Flange, v As SheetView, x As Double, y As Double) (If(v.Vertical, x, y) * scale - f.StartC) * f.DirSign
            Dim depth = Function(v As SheetView, x As Double, y As Double) (If(v.Vertical, y, x) - v.Near) * v.Away * scale
            Dim mirrored = Function(f As Flange, v As SheetView) If(v.Vertical, -1, 1) * v.Away * f.DirSign < 0
            Dim mapPoint = Function(f As Flange, v As SheetView, x As Double, y As Double) (X:=depth(v, x, y), Y:=f.Start + along(f, v, x, y))
            Dim mapSegment = Function(f As Flange, v As SheetView, sg As DrawSegment) As DrawSegment
                                 Dim a = mapPoint(f, v, sg.X1, sg.Y1), b = mapPoint(f, v, sg.X2, sg.Y2)
                                 If Not sg.IsArc Then Return DrawSegment.Line(a.X, a.Y, b.X, b.Y)
                                 Dim c = mapPoint(f, v, sg.CX, sg.CY)
                                 Dim angleA = Math.Atan2(a.Y - c.Y, a.X - c.X), angleB = Math.Atan2(b.Y - c.Y, b.X - c.X)
                                 ' Peegeldus pöörab kaare suuna: vastupäeva kaar on siis lõpust alguseni.
                                 If mirrored(f, v) Then Return DrawSegment.Arc(c.X, c.Y, sg.R * scale, angleB, angleA)
                                 Return DrawSegment.Arc(c.X, c.Y, sg.R * scale, angleA, angleB)
                             End Function

            ' Kontuur: iga ääriku vaatest selle sirge osa piires (otste kuju, sälgud), paindetsoonides ja vaateta äärikutel sirged servad.
            Dim pieces As New List(Of DrawSegment)
            Dim skippedArcs = 0
            For Each f In flanges
                Dim v = viewOf(f)
                Dim added = 0
                If v IsNot Nothing Then
                    For Each sg In v.Outline
                        Dim mapped = Clip(f, v, sg, along, mapSegment, flanges.Count - 1, skippedArcs)
                        If mapped Is Nothing Then Continue For
                        pieces.Add(mapped) : added += 1
                    Next
                End If
                If added = 0 Then
                    pieces.Add(DrawSegment.Line(0, f.Start, 0, f.Start + f.Straight))
                    pieces.Add(DrawSegment.Line(width, f.Start, width, f.Start + f.Straight))
                    If f.Index = 0 Then pieces.Add(DrawSegment.Line(0, 0, width, 0))
                    If f.Index = n Then pieces.Add(DrawSegment.Line(0, total, width, total))
                End If
            Next
            For j = 0 To n - 1
                Dim a = flanges(j).Start + flanges(j).Straight, b = flanges(j + 1).Start
                pieces.Add(DrawSegment.Line(0, a, 0, b))
                pieces.Add(DrawSegment.Line(width, a, width, b))
            Next
            pieces = pieces.Where(Function(sg) sg.IsArc OrElse Math.Abs(sg.X2 - sg.X1) + Math.Abs(sg.Y2 - sg.Y1) > 0.0005).ToList()
            Dim outer = FlatBlank.ChainsOf(pieces).Where(Function(c) FlatBlank.ChainIsClosed(c)).OrderByDescending(Function(c) Area(c)).FirstOrDefault()
            If outer Is Nothing OrElse Area(outer) < 0.9 * width * total Then
                result.Notes.Add("Otste kuju ei saanud vaadetest kokku panna: lahtilaotus on ristkülik " & width.ToString("0.##", culture) & " × " & total.ToString("0.##", culture) & " mm, kontrolli otsi joonisega.")
                outer = New List(Of DrawSegment) From {DrawSegment.Line(0, 0, width, 0), DrawSegment.Line(width, 0, width, total), DrawSegment.Line(width, total, 0, total), DrawSegment.Line(0, total, 0, 0)}
            End If
            If skippedArcs > 0 Then result.Notes.Add(skippedArcs.ToString(culture) & " kaart ulatub vaates paindetsooni: need jäid kontuurist välja, kontrolli otsi.")

            ' Avad: ringid vaadetes ääriku sirgel osal; THRU ALL korral kõigis samasuunalistes äärikutes, muidu vaatajale lähimas.
            Dim holes As New List(Of FlatBlank.Hole)
            Dim cutouts As New List(Of List(Of DrawSegment))
            Dim skippedHoles = 0, doubled = 0
            Dim targets = Function(v As SheetView, x0 As Double, y0 As Double, x1 As Double, y1 As Double) As List(Of Flange)
                              Dim fits = flanges.Where(Function(f) f.Aligned AndAlso f.AlongX = v.Vertical AndAlso
                                  Math.Min(along(f, v, x0, y0), along(f, v, x1, y1)) >= -0.01 AndAlso Math.Max(along(f, v, x0, y0), along(f, v, x1, y1)) <= f.Straight + 0.01).ToList()
                              If fits.Count <= 1 OrElse thruAll Then Return fits
                              ' Vaataja pool (ISO E): altvaade (all) vaadatakse ülalt, parempoolne külgvaade vasakult.
                              Dim nearest = If(v.Vertical, If(v.Away < 0, fits.OrderByDescending(Function(f) f.MidY), fits.OrderBy(Function(f) f.MidY)),
                                                           If(v.Away > 0, fits.OrderBy(Function(f) f.MidX), fits.OrderByDescending(Function(f) f.MidX))).First()
                              Return New List(Of Flange) From {nearest}
                          End Function
            For Each circle In document.Entities.Circles
                Dim cx = circle.Center.X, cy = circle.Center.Y, r = circle.Radius
                If r <= 0 Then Continue For
                Dim v = views.FirstOrDefault(Function(w) w.Contains(cx, cy, r * 0.5))
                If v Is Nothing Then Continue For
                Dim fits = targets(v, cx - r, cy - r, cx + r, cy + r)
                If fits.Count = 0 Then skippedHoles += 1 : Continue For
                If fits.Count > 1 Then doubled += 1
                For Each f In fits
                    Dim q = mapPoint(f, v, cx, cy)
                    holes.Add(New FlatBlank.Hole With {.X = q.X, .Y = q.Y, .Diameter = Snap(2 * r * scale, facts.HoleDiameters, 0.1)})
                Next
            Next
            For Each v In views
                For Each shape In v.Inner
                    Dim xs = shape.SelectMany(Function(sg) {Bounds(sg).MinX, Bounds(sg).MaxX}).ToList(), ys = shape.SelectMany(Function(sg) {Bounds(sg).MinY, Bounds(sg).MaxY}).ToList()
                    Dim fits = targets(v, xs.Min(), ys.Min(), xs.Max(), ys.Max())
                    If fits.Count = 0 Then skippedHoles += 1 : Continue For
                    If fits.Count > 1 Then doubled += 1
                    For Each f In fits
                        Dim owner = f, sheetView = v
                        cutouts.Add(shape.Select(Function(sg) mapSegment(owner, sheetView, sg)).ToList())
                    Next
                Next
            Next
            If skippedHoles > 0 Then result.Notes.Add(skippedHoles.ToString(culture) & " ava ei ole ääriku sirgel osal (paindetsoonis või kaldpinnal): need jäid laotusest välja, kontrolli joonist.")
            If doubled > 0 Then result.Notes.Add(doubled.ToString(culture) & " ava läbib mitu äärikut (THRU ALL): ava on igas äärikus.")

            Dim blank = FlatBlank.FromChain(outer, holes, cutouts.Count, Nothing, cutouts)
            For j = 0 To n - 1
                Dim center = flanges(j).Start + flanges(j).Straight + zone(j) / 2
                Dim mark As New DrawingBendMark With {.X1 = -1, .Y1 = center, .X2 = width + 1, .Y2 = center, .Angle = angles(j), .Up = turn(j) > 0,
                    .Radius = radii(j), .Length = width}
                DrawingBendCheck.ClipToContour(mark, blank.Contour, ownStretch:=True)
                result.Marks.Add(mark)
            Next
            result.Blank = blank
            result.Thickness = t
            result.PartLength = width
            Dim lengths = Enumerable.Range(0, n + 1).Select(Function(k)
                                                                Dim outerLength = Math.Sqrt((pts(k + 1).X - pts(k).X) ^ 2 + (pts(k + 1).Y - pts(k).Y) ^ 2)
                                                                If k > 0 Then outerLength += t / 2 * Math.Tan(beta(k - 1) / 2)
                                                                If k < n Then outerLength += t / 2 * Math.Tan(beta(k) / 2)
                                                                Return outerLength.ToString("0.##", culture)
                                                            End Function)
            Dim viewNames = views.Select(Function(v) If(v.Vertical, If(v.Away < 0, "all", "üleval"), If(v.Away > 0, "paremal", "vasakul")))
            result.Notes.Insert(0, "Lahtilaotus vaadetest (joonisel lahtilaotust ei ole): profiil " & String.Join(" / ", lengths) & " mm, paksus " & t.ToString("0.##", culture) &
                                " mm, siseraadius " & String.Join(" / ", radii.Distinct().Select(Function(r) r.ToString("0.##", culture))) & " mm, laius " & width.ToString("0.##", culture) &
                                " mm (vaade " & String.Join(", ", viewNames) & "), " & n.ToString(culture) & " painet, avasid " & (holes.Count + cutouts.Count).ToString(culture) &
                                ". Laotus K-teguriga; töökoja mahaarvamistega laotus tuleb Painutusest.")
            Return result
        End Function

        ''' <summary>Vaate joon ääriku sirge osa piires laotuse koordinaatidesse. Painde poolne servajoon (sügavuse suunas) jääb välja,
        ''' vaba otsa joon jääb alles. Nothing, kui joon on väljaspool.</summary>
        Private Function Clip(f As Flange, v As SheetView, sg As DrawSegment, along As Func(Of Flange, SheetView, Double, Double, Double),
                              mapSegment As Func(Of Flange, SheetView, DrawSegment, DrawSegment), last As Integer, ByRef skippedArcs As Integer) As DrawSegment
            If sg.IsArc Then
                Dim values = ArcPoints(sg, 16).Select(Function(pt) along(f, v, pt.X, pt.Y)).ToList()
                If values.Max() < -Tol OrElse values.Min() > f.Straight + Tol Then Return Nothing
                If values.Min() < -Tol OrElse values.Max() > f.Straight + Tol Then
                    skippedArcs += 1
                    Return Nothing
                End If
                Return mapSegment(f, v, sg)
            End If
            Dim a1 = along(f, v, sg.X1, sg.Y1), a2 = along(f, v, sg.X2, sg.Y2)
            If Math.Max(a1, a2) < -Tol OrElse Math.Min(a1, a2) > f.Straight + Tol Then Return Nothing
            If Math.Abs(a1 - a2) < 0.001 Then
                ' Sügavuse suunas joon: ainult vaba ots (esimese ääriku algus, viimase lõpp).
                Dim freeStart = f.Index = 0 AndAlso Math.Abs(a1) <= Tol
                Dim freeEnd = f.Index = last AndAlso Math.Abs(a1 - f.Straight) <= Tol
                If Not (freeStart OrElse freeEnd) Then Return Nothing
                Return mapSegment(f, v, sg)
            End If
            ' Lõikamine sirge osa piiridele.
            Dim lo = Math.Max(0, Math.Min(a1, a2)), hi = Math.Min(f.Straight, Math.Max(a1, a2))
            If hi - lo < 0.0005 Then Return Nothing
            Dim at = Function(a As Double) (sg.X1 + (sg.X2 - sg.X1) * (a - a1) / (a2 - a1), sg.Y1 + (sg.Y2 - sg.Y1) * (a - a1) / (a2 - a1))
            Dim p = at(If(a1 < a2, lo, hi)), q = at(If(a1 < a2, hi, lo))
            Return mapSegment(f, v, DrawSegment.Line(p.Item1, p.Item2, q.Item1, q.Item2))
        End Function

        Private Function Area(chain As List(Of DrawSegment)) As Double
            Dim pts = FlatBlank.Outline(chain)
            Dim sum = 0.0
            For i = 0 To pts.Count - 1
                Dim a = pts(i), b = pts((i + 1) Mod pts.Count)
                sum += a.X * b.Y - b.X * a.Y
            Next
            Return Math.Abs(sum) / 2
        End Function

        Private Function Snap(value As Double, known As IEnumerable(Of Double), tolerance As Double) As Double
            If known IsNot Nothing Then
                For Each k In known
                    If Double.IsFinite(k) AndAlso Math.Abs(k - value) <= tolerance Then Return k
                Next
            End If
            Return Math.Round(value, 2)
        End Function

        Private Function SnapAngle(value As Double) As Double
            Dim whole = Math.Round(value)
            Return If(Math.Abs(value - whole) <= 0.15, whole, Math.Round(value, 2))
        End Function
    End Module
End Namespace
