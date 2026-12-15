Imports System.Globalization
Imports System.IO
Imports netDxf
Imports netDxf.Entities

Namespace Bending

    ''' <summary>Mitmevaatelisest profiilijoonisest (PDF või DXF, paberi mõõtkavas) tehtud lahtilaotus: kontuur otsalõigetega, avad
    ''' ja paindejooned. Sama kuju, mis pinnalaotuse joonisest: läheb edasi BentSolidStep-i ja STEP-i teed nagu STEP-fail.</summary>
    Public Class ProfileDrawingResult
        Public Property Blank As FlatBlank
        ''' <summary>Laotuse kontuur ja avad (paindejooni ei ole, need on <see cref="Marks"/>-is).</summary>
        Public Property FlatDocument As DxfDocument
        Public ReadOnly Property Marks As New List(Of DrawingBendMark)
        ''' <summary>Profiil lõikest, mm (välismõõdud nagu joonisel), lõike järjekorras.</summary>
        Public Property Profile As DetectedProfile
        Public Property PartLength As Double
        Public Property Thickness As Double
        Public ReadOnly Property Notes As New List(Of String)

        Public Function Describe() As String
            If Profile Is Nothing Then Return If(Blank?.Describe(), "")
            Dim culture = CultureInfo.CurrentCulture
            Dim text = "PDF-profiilijoonis: profiil " & Profile.Describe() & ", siseraadius " &
                String.Join(" / ", Profile.InnerRadii.Distinct().Select(Function(r) r.ToString("0.##", culture))) & " mm, pikkus " &
                PartLength.ToString("0.##", culture) & " mm"
            If Blank IsNot Nothing Then
                Dim shapes = Blank.Holes.Count + Blank.Cutouts.Count
                text &= ", avasid " & shapes.ToString(culture)
            End If
            Return text & "."
        End Function
    End Class

    ''' <summary>Profiilijoonis (nt alumiiniumprofiil): lõige näitab profiili (paksus, raadiused, nurgad), eestvaade pikkust, avasid ja
    ''' otsalõikeid. Lõige ja eestvaade on lehel samal kõrgusel (projektsioon). Eestvaade võib olla katkestatud: siis tuleb pikkus
    ''' mõõdutekstist ja kumbki pool mõõdetakse oma otsast.
    ''' Lahtilaotus tehakse BentSolidStep-i K-teguriga, nii et painutatud mudeli mõõdud on joonise omad; töökoja laotuse (pingi
    ''' mahaarvamised) annab STEP-i tee nagu STEP-failile (kasutaja soov 11.12.2026: PDF sama moodi kui STEP).
    ''' Eestvaate vaatesuund: profiili vaba otsa serv on eestvaates nähtav joon → vaataja on selle otsa poolel; muidu sellel poolel,
    ''' kus on suurem osa profiilist (U/C seestpoolt).</summary>
    Public Module ProfileDrawing

        Private Const Tol As Double = 0.06

        Private Structure P2
            Public X As Double, Y As Double
            Public Sub New(x As Double, y As Double)
                Me.X = x : Me.Y = y
            End Sub
            Public Shared Operator +(a As P2, b As P2) As P2
                Return New P2(a.X + b.X, a.Y + b.Y)
            End Operator
            Public Shared Operator -(a As P2, b As P2) As P2
                Return New P2(a.X - b.X, a.Y - b.Y)
            End Operator
            Public Shared Operator *(a As P2, k As Double) As P2
                Return New P2(a.X * k, a.Y * k)
            End Operator
            Public Function Length() As Double
                Return Math.Sqrt(X * X + Y * Y)
            End Function
            Public Function Unit() As P2
                Dim l = Length()
                Return New P2(X / l, Y / l)
            End Function
            Public Function Left() As P2
                Return New P2(-Y, X)
            End Function
        End Structure

        Private Class FrontView
            Public X0 As Double, X1 As Double, Y0 As Double, Y1 As Double
            Public HasBreak As Boolean, GapLeft As Double, GapRight As Double
            Public Lines As New List(Of DrawSegment)
            Public Shapes As New List(Of DrawSegment)
            Public Horizontal As New List(Of DrawSegment)
        End Class

        Private Class Sample
            Public S As Double, Y As Double, Depth As Double, Region As Integer
            Public Visible As Boolean
            Public Right As Double = Double.NaN, Left As Double = Double.NaN
        End Class

        ''' <summary>Loeb profiilijoonise. document on joonis paberi mõõtkavas (PDF-ist: PdfImporter mõõtkavaga 1, tekstidega),
        ''' facts joonise tekstist (paksus, mõõtkava). Nothing, kui joonisel ei ole lõiget koos eestvaatega (siis on see muu joonis).
        ''' Viskab InvalidDataException-i, kui profiil ja eestvaade on olemas, aga laotust ei saa teha (põhjus tekstis).</summary>
        Public Function Read(document As DxfDocument, facts As DrawingFacts, Optional requireRectangularProjection As Boolean = False) As ProfileDrawingResult
            If document Is Nothing Then Return Nothing
            If facts Is Nothing Then facts = New DrawingFacts()
            Dim scale = If(Double.IsFinite(facts.DrawingScale) AndAlso facts.DrawingScale > 0, facts.DrawingScale, 1.0)
            Dim segments = BendProfileDetector.Segments(document)
            Dim profiles = BendProfileDetector.DetectDrawing(document, False, True).Where(Function(p) p.Path.Count = p.Flanges.Count + 1 AndAlso p.Flanges.Count >= 2).ToList()
            If Double.IsFinite(facts.Thickness) AndAlso facts.Thickness > 0 Then
                Dim wanted = facts.Thickness / scale
                profiles = profiles.Where(Function(p) Math.Abs(p.Thickness - wanted) <= Math.Max(0.03, 0.1 * wanted)).ToList()
            End If
            ' Profiili otsija kast on paindekaartest; vabad otsad (nt huule ots) võivad sellest väljas olla.
            For Each p In profiles
                p.MinX = Math.Min(p.MinX, p.Path.Min(Function(q) q.X)) : p.MaxX = Math.Max(p.MaxX, p.Path.Max(Function(q) q.X))
                p.MinY = Math.Min(p.MinY, p.Path.Min(Function(q) q.Y)) : p.MaxY = Math.Max(p.MaxY, p.Path.Max(Function(q) q.Y))
            Next
            Dim chosen As DetectedProfile = Nothing, view As FrontView = Nothing
            For Each candidate In profiles.OrderByDescending(Function(p) p.Flanges.Count)
                Dim found = FindFrontView(candidate, segments)
                If found IsNot Nothing AndAlso (view Is Nothing OrElse found.Horizontal.Count > view.Horizontal.Count) Then
                    chosen = candidate : view = found
                End If
            Next
            If chosen Is Nothing Then Return Nothing
            If requireRectangularProjection AndAlso Not RectangularProjection(view) Then Return Nothing
            Return Build(chosen, view, segments, document, facts, scale)
        End Function

        ' Vektor-PDF-i uuesti kokku pandud lõike puhul võetakse vastu ainult terviklik projektsioon.
        ' Sälgud või muud hulknurkse lõike jooned võivad olla samas vaates ilma selge pinnaviiteta.
        Private Function RectangularProjection(view As FrontView) As Boolean
            If view.HasBreak Then Return False
            For Each edge In view.Shapes
                If edge.IsArc OrElse Not Flat(edge) Then Return False
            Next
            For Each edge In view.Lines
                If edge.IsArc Then Return False
                If Flat(edge) Then Continue For
                If Math.Abs(edge.X1 - edge.X2) > Tol Then Return False
                If Math.Min(Math.Abs(edge.X1 - view.X0), Math.Abs(edge.X1 - view.X1)) > Tol Then Return False
            Next
            Return True
        End Function

        ' ---------- eestvaade ----------

        ''' <summary>Pikad rõhtsad jooned lõikega samal kõrgusel (lõike servade kõrgustel) lõikest vasakul või paremal.</summary>
        Private Function FindFrontView(profile As DetectedProfile, segments As List(Of DrawSegment)) As FrontView
            Dim height = profile.MaxY - profile.MinY
            If height < 1 Then Return Nothing
            ' Lõike servade kõrgused: lõike joonte otspunktid ja kaarte ülemine/alumine punkt.
            Dim levels As New List(Of Double)
            For Each sg In segments
                If Math.Min(sg.X1, sg.X2) < profile.MinX - Tol OrElse Math.Max(sg.X1, sg.X2) > profile.MaxX + Tol Then Continue For
                If Math.Min(sg.Y1, sg.Y2) < profile.MinY - Tol OrElse Math.Max(sg.Y1, sg.Y2) > profile.MaxY + Tol Then Continue For
                levels.Add(sg.Y1) : levels.Add(sg.Y2)
                If sg.IsArc Then levels.Add(sg.CY + sg.R) : levels.Add(sg.CY - sg.R)
            Next
            Dim minLength = Math.Max(20.0, 1.5 * (profile.MaxX - profile.MinX))
            Dim candidates = segments.Where(Function(sg) Not sg.IsArc AndAlso Flat(sg) AndAlso Math.Abs(sg.X2 - sg.X1) >= minLength / 4 AndAlso
                sg.Y1 >= profile.MinY - Tol AndAlso sg.Y1 <= profile.MaxY + Tol AndAlso
                (Math.Max(sg.X1, sg.X2) < profile.MinX - 1 OrElse Math.Min(sg.X1, sg.X2) > profile.MaxX + 1) AndAlso
                levels.Any(Function(level) Math.Abs(level - sg.Y1) <= Tol)).ToList()
            Dim best As FrontView = Nothing
            For Each side In {-1, 1}
                Dim sideLines = candidates.Where(Function(sg) If(side < 0, Math.Max(sg.X1, sg.X2) < profile.MinX, Math.Min(sg.X1, sg.X2) > profile.MaxX)).ToList()
                If sideLines.Count = 0 Then Continue For
                ' Vaate kontuur on pikkadest joontest; mõõtude abijooned vaate serva kõrgusel on lühikesed (alla veerandi pikimast).
                Dim longest = sideLines.Max(Function(sg) Math.Abs(sg.X2 - sg.X1))
                Dim lines = sideLines.Where(Function(sg) Math.Abs(sg.X2 - sg.X1) >= 0.25 * longest).ToList()
                ' Väline kontuur: ülemine ja alumine serv peavad olema.
                If Not lines.Any(Function(sg) Math.Abs(sg.Y1 - profile.MaxY) <= Tol) OrElse Not lines.Any(Function(sg) Math.Abs(sg.Y1 - profile.MinY) <= Tol) Then Continue For
                Dim intervals = lines.Select(Function(sg) (A:=Math.Min(sg.X1, sg.X2), B:=Math.Max(sg.X1, sg.X2))).OrderBy(Function(i) i.A).ToList()
                Dim merged As New List(Of (A As Double, B As Double))
                For Each i In intervals
                    If merged.Count > 0 AndAlso i.A <= merged(merged.Count - 1).B + 0.3 Then
                        merged(merged.Count - 1) = (merged(merged.Count - 1).A, Math.Max(merged(merged.Count - 1).B, i.B))
                    Else
                        merged.Add(i)
                    End If
                Next
                ' Vaade on lõikest kõige kaugemal olev osa kuni lõikeni; lühikesed eraldi tükid (nt mõõdu abijooned) jäävad välja.
                Dim total = merged.Sum(Function(m) m.B - m.A)
                If total < minLength Then Continue For
                Dim found As New FrontView With {.Y0 = profile.MinY, .Y1 = profile.MaxY, .X0 = merged(0).A, .X1 = merged(merged.Count - 1).B}
                If merged.Count = 2 Then
                    found.HasBreak = True : found.GapLeft = merged(0).B : found.GapRight = merged(1).A
                ElseIf merged.Count > 2 Then
                    ' Mitu katkestust: võta kõige pikem pidev osa kummalgi pool suurimat vahet.
                    Dim gapIndex = Enumerable.Range(0, merged.Count - 1).OrderByDescending(Function(k) merged(k + 1).A - merged(k).B).First()
                    found.HasBreak = True : found.GapLeft = merged(gapIndex).B : found.GapRight = merged(gapIndex + 1).A
                End If
                found.Horizontal.AddRange(lines)
                ' Vaate geomeetria: kõik jooned ja kaared, mis jäävad vaate kasti sisse (mõõdu-, viite- ja abijooned ulatuvad välja).
                Dim inside As New List(Of DrawSegment)
                For Each sg In segments
                    Dim xs = {sg.X1, sg.X2}, ys = {sg.Y1, sg.Y2}
                    If xs.Min() < found.X0 - Tol OrElse xs.Max() > found.X1 + Tol OrElse ys.Min() < found.Y0 - Tol OrElse ys.Max() > found.Y1 + Tol Then Continue For
                    inside.Add(sg)
                Next
                ' Kontuur = pikkade servajoontega otspidi ühendatud jooned (mõõdunooled, abijooned ja avad ei puutu kontuuri).
                found.Lines.AddRange(Connected(inside, lines))
                found.Shapes.AddRange(inside.Where(Function(sg) Not found.Lines.Contains(sg)))
                If best Is Nothing OrElse found.Horizontal.Count > best.Horizontal.Count Then best = found
            Next
            Return best
        End Function

        ''' <summary>Rõhtne joon (PDF-i ümardus: otsad kuni 0,05 mm eri kõrgusel, kalle alla 0,001).</summary>
        Private Function Flat(sg As DrawSegment) As Boolean
            Dim dy = Math.Abs(sg.Y2 - sg.Y1), dx = Math.Abs(sg.X2 - sg.X1)
            Return dy < 0.05 AndAlso dy <= 0.001 * dx
        End Function

        Private Function Connected(all As List(Of DrawSegment), seeds As List(Of DrawSegment)) As List(Of DrawSegment)
            Dim result As New HashSet(Of DrawSegment)(seeds.Where(Function(sg) all.Contains(sg)))
            Dim queue As New Queue(Of DrawSegment)(result)
            Dim touches = Function(a As DrawSegment, b As DrawSegment) As Boolean
                              For Each pa In {(a.X1, a.Y1), (a.X2, a.Y2)}
                                  For Each pb In {(b.X1, b.Y1), (b.X2, b.Y2)}
                                      If Math.Abs(pa.Item1 - pb.Item1) <= 0.03 AndAlso Math.Abs(pa.Item2 - pb.Item2) <= 0.03 Then Return True
                                  Next
                              Next
                              Return False
                          End Function
            While queue.Count > 0
                Dim current = queue.Dequeue()
                For Each other In all
                    If result.Contains(other) OrElse Not touches(current, other) Then Continue For
                    result.Add(other) : queue.Enqueue(other)
                Next
            End While
            Return result.ToList()
        End Function

        ''' <summary>Vaate serva x kõrgusel y: suurim (paremal) või väikseim (vasakul) lõikepunkt vaate joontega.</summary>
        Private Function ViewEnd(view As FrontView, y As Double, right As Boolean) As Double
            Dim best = Double.NaN
            For Each sg In view.Lines
                If sg.IsArc Then
                    Dim dy = y - sg.CY
                    If Math.Abs(dy) > sg.R Then Continue For
                    Dim dx = Math.Sqrt(sg.R * sg.R - dy * dy)
                    For Each x In {sg.CX - dx, sg.CX + dx}
                        If Not OnArc(sg, Math.Atan2(dy, x - sg.CX)) Then Continue For
                        If Double.IsNaN(best) OrElse If(right, x > best, x < best) Then best = x
                    Next
                Else
                    If Flat(sg) OrElse Math.Abs(sg.Y2 - sg.Y1) < 0.000001 Then Continue For
                    If y < Math.Min(sg.Y1, sg.Y2) - 0.000001 OrElse y > Math.Max(sg.Y1, sg.Y2) + 0.000001 Then Continue For
                    Dim x = sg.X1 + (sg.X2 - sg.X1) * (y - sg.Y1) / (sg.Y2 - sg.Y1)
                    If Double.IsNaN(best) OrElse If(right, x > best, x < best) Then best = x
                End If
            Next
            Return best
        End Function

        Private Function OnArc(sg As DrawSegment, angle As Double) As Boolean
            Dim sweep = Normalize(sg.A1 - sg.A0), along = Normalize(angle - sg.A0)
            Return along <= sweep + 0.000001
        End Function

        Private Function Normalize(a As Double) As Double
            Dim r = a Mod (2 * Math.PI)
            If r < 0 Then r += 2 * Math.PI
            Return r
        End Function

        ' ---------- tekst ----------

        Private Function Numbers(document As DxfDocument) As List(Of (Value As Double, X As Double, Y As Double))
            Dim result As New List(Of (Value As Double, X As Double, Y As Double))
            For Each text In document.Entities.Texts
                Dim value As Double
                Dim raw = If(text.Value, "").Trim().Replace(",", ".")
                If raw.Length = 0 OrElse Not Double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, value) Then Continue For
                Dim rotation = Normalize(text.Rotation * Math.PI / 180)
                If Math.Min(rotation, 2 * Math.PI - rotation) > 0.05 AndAlso Math.Abs(rotation - Math.PI) > 0.05 Then Continue For
                result.Add((value, text.Position.X, text.Position.Y))
            Next
            Return result
        End Function

        ' ---------- laotus ----------

        Private Function Build(profile As DetectedProfile, view As FrontView, segments As List(Of DrawSegment), document As DxfDocument,
                               facts As DrawingFacts, scale As Double) As ProfileDrawingResult
            Dim culture = CultureInfo.CurrentCulture
            Dim result As New ProfileDrawingResult
            Dim n = profile.Flanges.Count - 1
            ' Lõige mm-des (paberi mõõt × mõõtkava). Paksus ja raadiused joonise tekstist, kui need klapivad mõõdetuga.
            Dim t = Snap(profile.Thickness * scale, If(Double.IsFinite(facts.Thickness), {facts.Thickness}, Array.Empty(Of Double)()), 0.15)
            Dim pts = profile.Path.Select(Function(q) New P2(q.X * scale, q.Y * scale)).ToList()
            Dim radii = profile.InnerRadii.Select(Function(r) Snap(r * scale, facts.Radii, 0.15)).ToList()
            Dim angles = Enumerable.Range(0, n).Select(Function(j) SnapAngle(profile.Flanges(j).BendAngle)).ToList()
            ' Sein = kõige pikem püstine osa (eestvaates vaataja poole); profiil pööratakse nii, et seinal minnakse üles.
            Dim web = Enumerable.Range(0, n + 1).OrderByDescending(Function(k) Math.Abs((pts(k + 1) - pts(k)).Y)).First()
            If (pts(web + 1) - pts(web)).Y < 0 Then
                pts.Reverse() : radii.Reverse() : angles.Reverse()
                web = n - web
            End If
            Dim dirs = Enumerable.Range(0, n + 1).Select(Function(k) (pts(k + 1) - pts(k)).Unit()).ToList()
            Dim webX = (pts(web).X + pts(web + 1).X) / 2
            ' Vaataja pool: vaba otsa serv nähtav joonena eestvaates → vaataja on selle otsa poolel.
            Dim sigma = 0
            For Each k In {0, n + 1}
                Dim e = pts(k)
                If e.Y <= Math.Min(pts(web).Y, pts(web + 1).Y) + Tol * scale OrElse e.Y >= Math.Max(pts(web).Y, pts(web + 1).Y) - Tol * scale Then Continue For
                If view.Horizontal.Any(Function(sg) Math.Abs(sg.Y1 * scale - e.Y) <= Tol * scale) AndAlso Math.Abs(e.X - webX) > t Then
                    sigma = Math.Sign(e.X - webX)
                End If
            Next
            If sigma = 0 Then
                Dim centroid = pts.Average(Function(q) q.X)
                sigma = If(centroid >= webX, 1, -1)
                result.Notes.Add("Eestvaate vaatesuund on oletatud (profiili sisemus vaataja poole). Kontrolli 3D-st otsalõigete ja avade poolt.")
            End If

            ' Lahtilaotus BentSolidStep-i K-teguriga: sirge osa = keskjoone pikkus − tagasiaste mõlemast paindest, paindetsoon β·(r + K·t).
            Dim kFactor = BentSolidStep.KFactor
            Dim beta = angles.Select(Function(a) a * Math.PI / 180).ToList()
            Dim setback = Enumerable.Range(0, n).Select(Function(j) (radii(j) + t / 2) * Math.Tan(beta(j) / 2)).ToList()
            Dim zone = Enumerable.Range(0, n).Select(Function(j) beta(j) * (radii(j) + kFactor * t)).ToList()
            Dim turn = Enumerable.Range(0, n).Select(Function(j) Math.Sign(dirs(j).X * dirs(j + 1).Y - dirs(j).Y * dirs(j + 1).X)).ToList()
            Dim straight As New List(Of Double), starts As New List(Of Double)
            Dim pos = 0.0
            For k = 0 To n
                Dim f = (pts(k + 1) - pts(k)).Length() - If(k > 0, setback(k - 1), 0) - If(k < n, setback(k), 0)
                If f < -0.01 Then Throw New InvalidDataException("Profiili osa " & (k + 1).ToString(culture) & " on painde raadiuse jaoks liiga lühike.")
                f = Math.Max(0, f)
                starts.Add(pos) : straight.Add(f)
                pos += f + If(k < n, zone(k), 0)
            Next
            Dim total = pos
            ' Painde suund: vaataja poole (lahtilaotus vaataja poolt vaadatuna, x = pikkus, y = profiil) = üles.
            Dim towardViewerIsLeft = dirs(web).Left().X * sigma > 0
            Dim ups = Enumerable.Range(0, n).Select(Function(j) (turn(j) > 0) = towardViewerIsLeft).ToList()

            ' Pikkus: katkestatud vaate puhul mõõdutekstist, muidu vaatest (mõõduga täpsustatud).
            Dim texts = Numbers(document)
            Dim visible = (view.X1 - view.X0 - If(view.HasBreak, view.GapRight - view.GapLeft, 0)) * scale
            Dim near = texts.Where(Function(q) q.X >= view.X0 AndAlso q.X <= view.X1 AndAlso (q.Y < view.Y0 OrElse q.Y > view.Y1) AndAlso
                Math.Min(Math.Abs(q.Y - view.Y0), Math.Abs(q.Y - view.Y1)) < 60).ToList()
            Dim partLength As Double
            If view.HasBreak Then
                Dim longer = near.Where(Function(q) q.Value > visible + 1).OrderBy(Function(q) Math.Min(Math.Abs(q.Y - view.Y0), Math.Abs(q.Y - view.Y1))).ToList()
                If longer.Count = 0 Then Throw New InvalidDataException("Eestvaade on katkestatud, aga detaili pikkuse mõõtu ei leitud.")
                partLength = longer(0).Value
                result.Notes.Add("Eestvaade on katkestatud: pikkus " & partLength.ToString("0.##", culture) & " mm mõõdust, avad ja otsad mõõdetud kumbki oma otsast.")
            Else
                Dim match = near.Where(Function(q) Math.Abs(q.Value - visible) <= Math.Max(1.0, 0.002 * visible)).OrderBy(Function(q) Math.Abs(q.Value - visible)).ToList()
                partLength = If(match.Count > 0, match(0).Value, Math.Round(visible, 1))
                If match.Count = 0 Then result.Notes.Add("Pikkuse mõõtu ei leitud: pikkus " & partLength.ToString("0.#", culture) & " mm on mõõdetud vaatest.")
            End If
            Dim toZ = Function(x As Double) As Double
                          If view.HasBreak Then
                              Return If(x <= (view.GapLeft + view.GapRight) / 2, (x - view.X0) * scale, partLength - (view.X1 - x) * scale)
                          End If
                          Return (x - view.X0) / (view.X1 - view.X0) * partLength
                      End Function

            ' Lõike punkt lahtilaotuse koordinaadil s: vaataja poolne pind (kõrgus y ja sügavus vaataja suunas).
            Dim pointAt = Function(sPos As Double) As (Y As Double, Depth As Double, Region As Integer)
                              For k = 0 To n
                                  If sPos <= starts(k) + straight(k) + 0.000001 OrElse k = n Then
                                      Dim u = Math.Min(Math.Max(sPos - starts(k), 0), straight(k))
                                      Dim mid = pts(k) + dirs(k) * (If(k > 0, setback(k - 1), 0) + u)
                                      Dim normal = dirs(k).Left()
                                      If normal.X * sigma < 0 Then normal = normal * -1
                                      Dim p = mid + normal * (t / 2)
                                      Return (p.Y, p.X * sigma, 2 * k)
                                  End If
                                  Dim zoneEnd = starts(k) + straight(k) + zone(k)
                                  If sPos <= zoneEnd + 0.000001 Then
                                      Dim phi = (sPos - starts(k) - straight(k)) / zone(k) * beta(k) * turn(k)
                                      Dim tangent = pts(k + 1) - dirs(k) * setback(k)
                                      Dim center = tangent + dirs(k).Left() * (turn(k) * (radii(k) + t / 2))
                                      Dim v = tangent - center
                                      Dim rotated = New P2(v.X * Math.Cos(phi) - v.Y * Math.Sin(phi), v.X * Math.Sin(phi) + v.Y * Math.Cos(phi))
                                      Dim radial = rotated.Unit()
                                      Dim p = If(radial.X * sigma > 0, center + radial * (radii(k) + t), center + radial * radii(k))
                                      Return (p.Y, p.X * sigma, 2 * k + 1)
                                  End If
                              Next
                              Return (Double.NaN, Double.NaN, -1)
                          End Function

            ' Proovipunktid üle laotuse laiuse; nähtavad punktid saavad otsa x-i eestvaatest.
            Dim stepS = Math.Max(0.05, Math.Min(0.25, t / 8))
            Dim samples As New List(Of Sample)
            Dim count = CInt(Math.Ceiling(total / stepS))
            For i = 0 To count
                Dim sPos = Math.Min(total, i * stepS)
                Dim q = pointAt(sPos)
                samples.Add(New Sample With {.S = sPos, .Y = q.Y, .Depth = q.Depth, .Region = q.Region})
            Next
            ' Nähtavus: punkt on peidus, kui mõni teine pinna lõik (kahe järjestikuse proovipunkti vahel) katab sama kõrguse ja on
            ' vaatajale lähemal. Kaldus äär on eestvaates kitsas riba, seepärast võrreldakse lõike, mitte lähimaid punkte.
            Dim pieces = Enumerable.Range(0, samples.Count - 1).Select(Function(i) (A:=samples(i), B:=samples(i + 1), Low:=Math.Min(samples(i).Y, samples(i + 1).Y), High:=Math.Max(samples(i).Y, samples(i + 1).Y))).
                OrderBy(Function(pc) pc.Low).ToList()
            Dim margin = Math.Max(0.05, t / 4)
            For Each q In samples
                Dim hidden = False
                For Each pc In pieces
                    If pc.Low > q.Y Then Exit For
                    If pc.High < q.Y Then Continue For
                    If Math.Abs(pc.A.S - q.S) < 2 * stepS OrElse Math.Abs(pc.B.S - q.S) < 2 * stepS Then Continue For
                    Dim f = If(pc.High - pc.Low < 0.0000001, 0.5, (q.Y - pc.A.Y) / (pc.B.Y - pc.A.Y))
                    Dim depth = pc.A.Depth + f * (pc.B.Depth - pc.A.Depth)
                    If depth > q.Depth + margin Then hidden = True : Exit For
                Next
                q.Visible = Not hidden
            Next
            Dim yLo = view.Y0 * scale, yHi = view.Y1 * scale
            For Each q In samples
                If Not q.Visible Then Continue For
                ' Vaate ülemise ja alumise serva kõrgusel lõikab rõhtne serv ise: sealt otsa ei loeta (osa saab teised punktid).
                If q.Y < yLo + 0.03 * scale OrElse q.Y > yHi - 0.03 * scale Then Continue For
                Dim yPaper = q.Y / scale
                Dim xr = ViewEnd(view, yPaper, True), xl = ViewEnd(view, yPaper, False)
                If Double.IsFinite(xr) Then q.Right = toZ(xr)
                If Double.IsFinite(xl) Then q.Left = toZ(xl)
            Next

            ' Iga osa (sirge osa või paindetsoon) otsajoon sirgena; nähtamatu osa saab naabri väärtuse.
            Dim regionCount = 2 * n + 1
            Dim regionStart = Function(r As Integer) If(r Mod 2 = 0, starts(r \ 2), starts(r \ 2) + straight(r \ 2))
            Dim regionEnd = Function(r As Integer) If(r Mod 2 = 0, starts(r \ 2) + straight(r \ 2), starts(r \ 2 + 1))
            Dim fits(1)() As (A As Double, B As Double, Ok As Boolean)
            Dim residual = 0.0
            For sideIndex = 0 To 1
                fits(sideIndex) = New (A As Double, B As Double, Ok As Boolean)(regionCount - 1) {}
                For r = 0 To regionCount - 1 Step 2
                    Dim region = r
                    Dim side = sideIndex
                    Dim values = samples.Where(Function(q) q.Region = region AndAlso q.Visible).
                        Select(Function(q) (q.S, If(side = 0, q.Left, q.Right))).Where(Function(v) Double.IsFinite(v.Item2)).ToList()
                    If values.Count = 0 Then Continue For
                    Dim fit = LineFit(values)
                    ' Üksikud kõrvalekalded (nt joonte ristumine täpselt proovikõrgusel) välja ja uuesti.
                    For pass = 1 To 2
                        Dim current = fit
                        Dim errors = values.Select(Function(v) Math.Abs(current.A + current.B * v.Item1 - v.Item2)).OrderBy(Function(e) e).ToList()
                        Dim limit = Math.Max(0.3, 3 * errors(errors.Count \ 2))
                        Dim kept = values.Where(Function(v) Math.Abs(current.A + current.B * v.Item1 - v.Item2) <= limit).ToList()
                        If kept.Count = 0 OrElse kept.Count = values.Count Then Exit For
                        values = kept
                        fit = LineFit(values)
                    Next
                    fits(sideIndex)(r) = (fit.A, fit.B, True)
                    Dim final = fit
                    residual = Math.Max(residual, values.Max(Function(v) Math.Abs(final.A + final.B * v.Item1 - v.Item2)))
                Next
                If Not fits(sideIndex).Any(Function(f) f.Ok) Then Throw New InvalidDataException("Eestvaatest ei saanud detaili otsi lugeda.")
            Next
            If residual > 0.5 Then result.Notes.Add("Mõne otsa kuju ei ole ühe osa piires sirge (hälve kuni " & residual.ToString("0.#", culture) & " mm): kontrolli otsalõikeid 3D-st.")
            Dim endAt As Func(Of Integer, Integer, Double, Double) = Nothing
            endAt = Function(sideIndex As Integer, r As Integer, sPos As Double) As Double
                            ' Paindetsoon: sirge joon naabrite (sirgete osade) otspunktide vahel.
                            If r Mod 2 = 1 Then
                                Dim a0 = regionStart(r), a1 = regionEnd(r)
                                Dim v0 = endAt(sideIndex, r - 1, a0), v1 = endAt(sideIndex, r + 1, a1)
                                Return v0 + (v1 - v0) * (sPos - a0) / Math.Max(a1 - a0, 0.000001)
                            End If
                            Dim f = fits(sideIndex)(r)
                            If f.Ok Then Return f.A + f.B * sPos
                            ' Naaber, mis on olemas (lähim sirge osa).
                            For d = 2 To regionCount Step 2
                                For Each other In {r - d, r + d}
                                    If other < 0 OrElse other >= regionCount Then Continue For
                                    Dim g = fits(sideIndex)(other)
                                    If g.Ok Then Return g.A + g.B * If(other < r, regionEnd(other), regionStart(other))
                                Next
                            Next
                            Return 0
                        End Function
            Dim boundaryValue = Function(sideIndex As Integer, b As Integer) As Double
                                    ' Piir b on osade b−1 ja b vahel (0 = algus, regionCount = lõpp); väärtus tuleb sirgelt osalt.
                                    If b = regionCount Then Return endAt(sideIndex, regionCount - 1, total)
                                    Dim sPos = regionStart(b)
                                    Return endAt(sideIndex, If(b Mod 2 = 0, b, b - 1), sPos)
                                End Function
            Dim boundaries = Enumerable.Range(0, regionCount + 1).Select(Function(b) If(b = regionCount, total, regionStart(b))).ToList()
            Dim leftSide = Enumerable.Range(0, regionCount + 1).Select(Function(b) New P2(boundaryValue(0, b), boundaries(b))).ToList()
            Dim rightSide = Enumerable.Range(0, regionCount + 1).Select(Function(b) New P2(boundaryValue(1, b), boundaries(b))).ToList()
            If Enumerable.Range(0, regionCount + 1).Any(Function(b) rightSide(b).X - leftSide(b).X < 1) Then
                Throw New InvalidDataException("Eestvaate otsad ei klapi lõikega (detaili pikkus mõnes kohas alla 1 mm).")
            End If
            Dim outline As New List(Of P2)
            outline.AddRange(leftSide)
            For b = regionCount To 0 Step -1
                outline.Add(rightSide(b))
            Next
            outline = Simplify(outline)

            ' Avad: kinnised kujundid eestvaates (ring, kaartega polüjoon) nähtava pinna sirgel osal.
            Dim flat As New DxfDocument()
            Dim contour As New Polyline2D(outline.Select(Function(q) New Polyline2DVertex(q.X, q.Y)), True)
            flat.Entities.Add(contour)
            Dim holes = 0, skipped = 0
            Dim sOfY = Function(y As Double) As (S As Double, Region As Integer, Slope As Double)
                           Dim best As Sample = Nothing
                           For Each q In samples
                               If Not q.Visible Then Continue For
                               If best Is Nothing OrElse Math.Abs(q.Y - y) < Math.Abs(best.Y - y) Then best = q
                           Next
                           If best Is Nothing OrElse Math.Abs(best.Y - y) > 2 * stepS Then Return (Double.NaN, -1, 0)
                           Dim index = samples.IndexOf(best)
                           Dim a = samples(Math.Max(0, index - 1)), b = samples(Math.Min(samples.Count - 1, index + 1))
                           Dim slope = If(Math.Abs(b.Y - a.Y) > 0.0000001, (b.S - a.S) / (b.Y - a.Y), 0)
                           Return (best.S + slope * (y - best.Y), best.Region, slope)
                       End Function
            Dim inView = Function(x0 As Double, y0 As Double, x1 As Double, y1 As Double) x0 >= view.X0 - Tol AndAlso x1 <= view.X1 + Tol AndAlso y0 >= view.Y0 + Tol AndAlso y1 <= view.Y1 - Tol AndAlso
                                                                   (Not view.HasBreak OrElse x1 < view.GapLeft OrElse x0 > view.GapRight)
            Dim maxHole = 0.45 * (view.Y1 - view.Y0)
            Dim accept = Function(cy As Double, half As Double) As (Ok As Boolean, S As Double, Slope As Double)
                             Dim m = sOfY(cy * scale)
                             If m.Region < 0 OrElse m.Region Mod 2 = 1 Then Return (False, 0, 0)
                             Dim k = m.Region \ 2
                             Dim reach = half * scale * Math.Abs(m.Slope)
                             If m.S - reach < starts(k) - 0.01 OrElse m.S + reach > starts(k) + straight(k) + 0.01 Then Return (False, 0, 0)
                             Return (True, m.S, m.Slope)
                         End Function
            For Each circle In document.Entities.Circles
                Dim c = circle.Center, r = circle.Radius
                If r <= 0 OrElse 2 * r > maxHole OrElse Not inView(c.X - r, c.Y - r, c.X + r, c.Y + r) Then Continue For
                Dim a = accept(c.Y, r)
                If Not a.Ok Then skipped += 1 : Continue For
                flat.Entities.Add(New Circle(New Vector2(toZ(c.X), a.S), Snap(2 * r * scale, facts.HoleDiameters, 0.1) / 2))
                holes += 1
            Next
            ' Muu kujuga ava (nt ovaal 15×7): vaate kontuuriga mitteühendatud joontest ja kaartest kinnine ahel, milles on kaar.
            For Each ring In ClosedLoops(view.Shapes.Where(Function(sg) Math.Max(Math.Abs(sg.X2 - sg.X1), Math.Abs(sg.Y2 - sg.Y1)) <= maxHole OrElse sg.IsArc AndAlso 2 * sg.R <= maxHole).ToList())
                If Not ring.Any(Function(v) Math.Abs(v.Bulge) > 0.000001) Then Continue For
                Dim xs = ring.Select(Function(v) v.X).ToList(), ys = ring.Select(Function(v) v.Y).ToList()
                If Math.Max(xs.Max() - xs.Min(), ys.Max() - ys.Min()) > maxHole OrElse Not inView(xs.Min(), ys.Min(), xs.Max(), ys.Max()) Then Continue For
                Dim cy = (ys.Min() + ys.Max()) / 2
                Dim a = accept(cy, (ys.Max() - ys.Min()) / 2)
                If Not a.Ok Then skipped += 1 : Continue For
                Dim flip = a.Slope < 0
                Dim mapped = ring.Select(Function(v) New Polyline2DVertex(toZ(v.X), a.S + (v.Y - cy) * scale * a.Slope, If(flip, -v.Bulge, v.Bulge)))
                flat.Entities.Add(New Polyline2D(mapped, True))
                holes += 1
            Next
            If skipped > 0 Then result.Notes.Add(skipped.ToString(culture) & " ava ei ole sirgel nähtaval pinnal (paindetsoonis või kaldpinnal): need jäid laotusest välja, kontrolli joonist.")

            Dim blank = FlatBlank.FromDocument(flat)
            For j = 0 To n - 1
                Dim r = 2 * j + 1
                Dim center = (regionStart(r) + regionEnd(r)) / 2
                Dim x1 = endAt(0, r, center), x2 = endAt(1, r, center)
                result.Marks.Add(New DrawingBendMark With {.X1 = x1, .Y1 = center, .X2 = x2, .Y2 = center, .Angle = angles(j), .Up = ups(j),
                    .Radius = radii(j), .Length = x2 - x1, .ClippedToContour = True})
            Next

            ' Profiil mm-des (välismõõdud), nagu joonisel.
            Dim real As New DetectedProfile With {.Certain = profile.Certain, .Thickness = t, .InnerRadii = radii.ToArray(),
                .MinX = profile.MinX * scale, .MinY = profile.MinY * scale, .MaxX = profile.MaxX * scale, .MaxY = profile.MaxY * scale}
            For k = 0 To n
                Dim outer = (pts(k + 1) - pts(k)).Length()
                If k > 0 Then outer += t / 2 * Math.Tan(beta(k - 1) / 2)
                If k < n Then outer += t / 2 * Math.Tan(beta(k) / 2)
                Dim flange As New BendFlange With {.Length = Math.Round(outer, 2)}
                If k < n Then flange.BendAngle = angles(k) : flange.Up = ups(k)
                real.Flanges.Add(flange)
            Next
            For Each q In pts
                real.Path.Add((q.X, q.Y))
            Next
            result.Profile = real
            result.PartLength = partLength
            result.Thickness = t
            result.FlatDocument = flat
            result.Blank = blank
            result.Notes.Insert(0, result.Describe())
            Return result
        End Function

        ''' <summary>Kinnised ahelad (tipp, kaare punn järgmise tipuni) joontest ja kaartest; otsad seotakse 0,02 mm täpsusega.</summary>
        Private Function ClosedLoops(parts As List(Of DrawSegment)) As List(Of List(Of (X As Double, Y As Double, Bulge As Double)))
            Dim loops As New List(Of List(Of (X As Double, Y As Double, Bulge As Double)))
            Dim used As New HashSet(Of DrawSegment)
            Dim same = Function(ax As Double, ay As Double, bx As Double, by As Double) Math.Abs(ax - bx) <= 0.02 AndAlso Math.Abs(ay - by) <= 0.02
            For Each first In parts
                If used.Contains(first) Then Continue For
                Dim chain As New List(Of (X As Double, Y As Double, Bulge As Double))
                Dim chainUsed As New List(Of DrawSegment)
                Dim current = first, forward = True
                Dim startX = first.X1, startY = first.Y1
                Dim closed = False
                For guard = 0 To 200
                    chainUsed.Add(current)
                    Dim bulge = 0.0
                    If current.IsArc Then bulge = Math.Tan(Normalize(current.A1 - current.A0) / 4) * If(forward, 1, -1)
                    chain.Add(If(forward, (current.X1, current.Y1, bulge), (current.X2, current.Y2, bulge)))
                    Dim endX = If(forward, current.X2, current.X1), endY = If(forward, current.Y2, current.Y1)
                    If same(endX, endY, startX, startY) AndAlso chain.Count > 1 Then closed = True : Exit For
                    Dim nextPart As DrawSegment = Nothing, nextForward = True
                    For Each other In parts
                        If used.Contains(other) OrElse chainUsed.Contains(other) Then Continue For
                        If same(other.X1, other.Y1, endX, endY) Then nextPart = other : nextForward = True : Exit For
                        If same(other.X2, other.Y2, endX, endY) Then nextPart = other : nextForward = False : Exit For
                    Next
                    If nextPart Is Nothing Then Exit For
                    current = nextPart : forward = nextForward
                Next
                If closed Then
                    For Each part In chainUsed
                        used.Add(part)
                    Next
                    loops.Add(chain)
                End If
            Next
            Return loops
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

        Private Function LineFit(values As List(Of (Double, Double))) As (A As Double, B As Double)
            If values.Count = 1 Then Return (values(0).Item2, 0)
            Dim mx = values.Average(Function(v) v.Item1), my = values.Average(Function(v) v.Item2)
            Dim sxx = values.Sum(Function(v) (v.Item1 - mx) ^ 2)
            If sxx < 0.0000001 Then Return (my, 0)
            Dim b = values.Sum(Function(v) (v.Item1 - mx) * (v.Item2 - my)) / sxx
            ' Ümardus: täisnurkne ots jääb täpselt sirgeks (PDF-i ümardus ei tee sellest kaldu).
            If Math.Abs(b) < 0.0005 Then b = 0
            Return (my - b * mx, b)
        End Function

        ''' <summary>Eemaldab kordused ja ühel sirgel olevad vahepunktid.</summary>
        Private Function Simplify(points As List(Of P2)) As List(Of P2)
            Dim list As New List(Of P2)
            For Each q In points
                If list.Count > 0 AndAlso (q - list(list.Count - 1)).Length() < 0.001 Then Continue For
                list.Add(q)
            Next
            If list.Count > 1 AndAlso (list(0) - list(list.Count - 1)).Length() < 0.001 Then list.RemoveAt(list.Count - 1)
            Dim changed = True
            While changed AndAlso list.Count > 3
                changed = False
                For i = 0 To list.Count - 1
                    Dim a = list((i + list.Count - 1) Mod list.Count), b = list(i), c = list((i + 1) Mod list.Count)
                    Dim ab = b - a, ac = c - a
                    Dim lengthAc = ac.Length()
                    If lengthAc < 0.001 Then Continue For
                    If Math.Abs(ab.X * ac.Y - ab.Y * ac.X) / lengthAc < 0.005 AndAlso ab.X * ac.X + ab.Y * ac.Y >= 0 AndAlso ab.Length() <= lengthAc Then
                        list.RemoveAt(i) : changed = True : Exit For
                    End If
                Next
            End While
            Return list
        End Function
    End Module
End Namespace
