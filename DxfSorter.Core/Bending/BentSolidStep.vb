Imports System.Globalization
Imports System.IO
Imports System.Text
Imports DxfSorter.StepImport

Namespace Bending

    ''' <summary>Painutatud lehtdetail täpse tahkisena STEP-faili (AP203, MANIFOLD_SOLID_BREP): ääred on tasapinnad (PLANE),
    ''' painded silindrid (CYLINDRICAL_SURFACE, sise- ja välisraadius), kontuuri kaared ja avad ringikaared (CIRCLE). Sellise faili avab
    ''' CAD tahkisena ja Painutuse STEP-sisend (SheetMetalModel) lehtmetalldetailina.
    ''' Kontuuri lõik painde tsoonis on painde silindril murdjoonena (samm ≤ 1°), selle külgpind kolmnurkadena.</summary>
    Public NotInheritable Class BentSolidStep
        ''' <summary>Neutraalkiu asukoht paindes (K-tegur), millega joonise lahtilaotus kokku painutatakse.</summary>
        Public Const KFactor As Double = 0.45
        Private Const StepDegrees As Double = 1.0

        Private Sub New()
        End Sub

        ' ---------- 2D ----------
        Private Structure P2
            Public X As Double, Y As Double
            Public Sub New(x As Double, y As Double)
                Me.X = x : Me.Y = y
            End Sub
        End Structure

        ''' <summary>Sirge (A → B) või kaar keskpunktiga C, raadiusega R, nurgast T0 nurgani T1 (T1 &gt; T0 = vastupäeva).</summary>
        Private Class Piece
            Public IsArc As Boolean
            Public A As P2, B As P2
            Public C As P2, R As Double, T0 As Double, T1 As Double

            Public Shared Function Line(a As P2, b As P2) As Piece
                Return New Piece With {.A = a, .B = b}
            End Function

            Public Shared Function Arc(c As P2, r As Double, t0 As Double, t1 As Double) As Piece
                Return New Piece With {.IsArc = True, .C = c, .R = r, .T0 = t0, .T1 = t1}
            End Function

            Public Function StartPoint() As P2
                Return If(IsArc, New P2(C.X + R * Math.Cos(T0), C.Y + R * Math.Sin(T0)), A)
            End Function

            Public Function EndPoint() As P2
                Return If(IsArc, New P2(C.X + R * Math.Cos(T1), C.Y + R * Math.Sin(T1)), B)
            End Function

            Public Function PointAt(f As Double) As P2
                If IsArc Then
                    Dim t = T0 + (T1 - T0) * f
                    Return New P2(C.X + R * Math.Cos(t), C.Y + R * Math.Sin(t))
                End If
                Return New P2(A.X + (B.X - A.X) * f, A.Y + (B.Y - A.Y) * f)
            End Function

            Public Function Reversed() As Piece
                If IsArc Then Return Arc(C, R, T1, T0)
                Return Line(B, A)
            End Function

            Public Function Slice(f0 As Double, f1 As Double) As Piece
                If IsArc Then Return Arc(C, R, T0 + (T1 - T0) * f0, T0 + (T1 - T0) * f1)
                Return Line(PointAt(f0), PointAt(f1))
            End Function
        End Class

        ''' <summary>Silmuse osa: Label -1 = tasane osa, 0.. = painde tsoon. Kind: 0 kontuur, 1 ava, 2 painde piirjoon.</summary>
        Private Class Item
            Public Label As Integer
            Public Part As Piece
            Public Kind As Integer
            Public BendIndex As Integer = -1
        End Class

        Private Class Bend
            Public Cx, Cy, Ux, Uy, Nx, Ny As Double
            Public Beta, R, Rho, W, Sg As Double
            Public Lo0, Lo1, Hi0, Hi1 As Double
            ''' <summary>Tsooni serv on detaili serva taga või kohe selle juures: sellel poolel tasast osa ei ole ja tsoon ulatub lehe servani
            ''' (ExtLo / ExtHi võrra üle arvutusliku serva).</summary>
            Public LoOpen, HiOpen As Boolean
            Public ExtLo, ExtHi As Double
            Public Half As Double
            Public Path As New List(Of Integer)
            Public HasParent As Boolean
        End Class

        Private Class Region
            Public Label As Integer
            Public Outer As List(Of Integer)
            Public Holes As New List(Of List(Of Integer))
            Public Area As Double
            Public Bends As New HashSet(Of Integer)
            Public Path As List(Of Integer)
        End Class

        ' ---------- 3D ----------
        Private Structure V
            Public X As Double, Y As Double, Z As Double
            Public Sub New(x As Double, y As Double, z As Double)
                Me.X = x : Me.Y = y : Me.Z = z
            End Sub
            Public Shared Operator -(a As V, b As V) As V
                Return New V(a.X - b.X, a.Y - b.Y, a.Z - b.Z)
            End Operator
            Public Function Length() As Double
                Return Math.Sqrt(X * X + Y * Y + Z * Z)
            End Function
            Public Function Unit() As V
                Dim l = Length()
                Return New V(X / l, Y / l, Z / l)
            End Function
            Public Function Cross(o As V) As V
                Return New V(Y * o.Z - Z * o.Y, Z * o.X - X * o.Z, X * o.Y - Y * o.X)
            End Function
            Public Function Dot(o As V) As Double
                Return X * o.X + Y * o.Y + Z * o.Z
            End Function
        End Structure

        Private Class EdgeDef
            Public IsCircle As Boolean
            Public V0 As Integer, V1 As Integer
            Public Center As V, Axis As V, Ref As V, Radius As Double
        End Class

        Private Class FaceDef
            Public IsCylinder As Boolean
            Public Origin As V, Axis As V, Ref As V, Radius As Double
            Public SameSense As Boolean = True
            Public ReadOnly Loops As New List(Of List(Of (Edge As Integer, Sense As Boolean)))
        End Class

        Private ReadOnly t As Double
        Private ReadOnly ring As New List(Of Piece)
        Private ReadOnly items As New List(Of Item)
        Private ReadOnly bends As New List(Of Bend)
        Private ReadOnly flats As New List(Of Region)
        Private ReadOnly zones As New List(Of Region)
        Private ReadOnly vertexIds As New Dictionary(Of (Long, Long, Integer), Integer)
        Private ReadOnly vertexPos As New List(Of V)
        Private ReadOnly edgeDefs As New List(Of EdgeDef)
        Private ReadOnly edgeKeys As New Dictionary(Of String, Integer)
        Private ReadOnly faceDefs As New List(Of FaceDef)
        Private ReadOnly sampleCache As New Dictionary(Of Integer, List(Of P2))
        Private ReadOnly cornerCuts As New List(Of P2())
        ' Iga välja lõigatud nurga kohta joonise kontuuri osa, mis nelinurgast eemaldati (sisenemisest väljumiseni); Nothing, kui
        ' kontuur läbis nelinurka mitu korda.
        Private ReadOnly cornerOutlines As New List(Of List(Of P2))
        Private lastRemoved As List(Of P2)
        Private simplifyCorners As Boolean
        ' Painde tsooni ulatuvad avad ja väljalõiked (kevendussälgud), mis jäeti tahkisest välja (ainult SimplifyCorners korral).
        Private ReadOnly skippedCutouts As New List(Of BentSkippedCutout)

        ' Neutraalkihi koht paksuses; vaikimisi KFactor, Joonestuse lehtdetailil valitud tööriista mahaarvamise järgi.
        Private neutral As Double = KFactor

        Private Sub New(thickness As Double)
            t = thickness
        End Sub

        ''' <summary>Kirjutab painutatud detaili STEP-faili. Tagastab tahkude arvu. Viskab InvalidDataException, kui kuju ei sobi
        ''' (nt ava painde tsoonis, ristuvad painded ilma nurgasälguta).
        ''' report: kui SimplifyCorners = True, lõigatakse ristuvate painete kattuv nurk välja ja kirjutatakse aruandesse
        ''' (lahtilaotuse nurgad taastab siis <see cref="RestoreCorners"/>); ilma selleta selline kuju ei sobi.</summary>
        Public Shared Function Write(fileName As String, partName As String, contour As IEnumerable(Of DrawSegment),
                                     holes As IEnumerable(Of FlatBlank.Hole), marks As IEnumerable(Of DrawingBendMark), thickness As Double,
                                     Optional report As BentSolidReport = Nothing, Optional cutouts As IEnumerable(Of List(Of DrawSegment)) = Nothing) As Integer
            If Not (thickness > 0) Then Throw New ArgumentException("Paksus peab olema suurem kui 0.", NameOf(thickness))
            Dim builder As New BentSolidStep(thickness) With {.simplifyCorners = report IsNot Nothing AndAlso report.SimplifyCorners}
            builder.ReadContour(contour)
            builder.ReadBends(marks, allowFlat:=True)
            builder.SplitAndLoop(holes, cutouts)
            builder.BuildTree()
            builder.BuildFaces()
            builder.CheckClosed()
            builder.WriteFile(fileName, partName)
            If report IsNot Nothing Then
                report.DrawingContour.Clear()
                report.DrawingContour.AddRange(contour)
                If builder.faceDefs.Count > 0 AndAlso builder.flats.Count > 0 Then
                    ' BuildFaces: esimene tahk on esimese sirge osa pealmine pool.
                    Dim top = builder.faceDefs(0)
                    report.TopPoint = New StepImport.V3(top.Origin.X, top.Origin.Y, top.Origin.Z)
                    report.TopNormal = New StepImport.V3(top.Axis.X, top.Axis.Y, top.Axis.Z)
                End If
                report.DrawingBends.Clear()
                report.DrawingBends.AddRange(builder.bends.Select(Function(b) (b.Cx, b.Cy, b.Ux, b.Uy, b.Sg > 0)))
                report.DrawingHoles.Clear()
                If holes IsNot Nothing Then report.DrawingHoles.AddRange(holes.Select(Function(h) (h.X, h.Y)))
            End If
            If report IsNot Nothing AndAlso builder.skippedCutouts.Count > 0 Then
                report.SkippedCutouts.AddRange(builder.skippedCutouts)
                report.Notes.Add("Painde tsooni ulatuvad avad/väljalõiked (" & builder.skippedCutouts.Count.ToString(CultureInfo.InvariantCulture) &
                                 ", nt kevendussälgud) jäeti 3D mudelist välja; töökoja lahtilaotusse pannakse need joonise järgi tagasi.")
            End If
            If report IsNot Nothing Then
                For Each openSide In builder.openSides
                    Dim edgeNote = "Painde R" & openSide.Bend.R.ToString("0.#", CultureInfo.CurrentCulture) & " tsoon ulatub lehe servani: mudelis ei ole selle taga tasast osa" &
                                     If(openSide.Reach > 0.005, " (serva taha jääv kuni " & openSide.Reach.ToString("0.##", CultureInfo.CurrentCulture) & " mm riba on painde osa)", "") & "."
                    report.Notes.Add(edgeNote)
                    ' 1.28.1: see märkus peab olema ka Painutuse aknas näha (enne läks ainult logisse).
                    report.UserNotes.Add(edgeNote)
                Next
            End If
            If report IsNot Nothing AndAlso builder.cornerCuts.Count > 0 Then
                Dim size = builder.cornerCuts.Select(Function(q) Math.Max(Dist(q(0), q(1)), Dist(q(1), q(2)))).Max()
                report.Notes.Add("Ristuvate painete nurgad (" & builder.cornerCuts.Count.ToString(CultureInfo.InvariantCulture) & "): 3D mudelis on nurgasälgu all kuni " &
                                 size.ToString("0.#", CultureInfo.CurrentCulture) & " mm ruut välja lõigatud (kahe painde tsoon ei saa kattuda).")
                For index = 0 To builder.cornerCuts.Count - 1
                    Dim q = builder.cornerCuts(index)
                    Dim cx = q.Average(Function(c) c.X), cy = q.Average(Function(c) c.Y)
                    Dim corner As New BentCornerCut With {.X = cx, .Y = cy, .Reach = q.Max(Function(c) Dist(c, New P2(cx, cy)))}
                    If builder.cornerOutlines(index) IsNot Nothing Then corner.Outline.AddRange(builder.cornerOutlines(index).Select(Function(pt) (pt.X, pt.Y)))
                    report.CornerCuts.Add(corner)
                Next
            End If
            Return builder.faceDefs.Count
        End Function

        ' ---------- kontuur ----------
        Private Shared Function Dist(a As P2, b As P2) As Double
            Return Math.Sqrt((a.X - b.X) ^ 2 + (a.Y - b.Y) ^ 2)
        End Function

        Private Shared Function AreaOf(parts As IEnumerable(Of Piece)) As Double
            Dim sum = 0.0
            For Each p In parts
                Dim n = If(p.IsArc, 16, 1)
                For k = 0 To n - 1
                    Dim a = p.PointAt(k / n), b = p.PointAt((k + 1) / n)
                    sum += a.X * b.Y - b.X * a.Y
                Next
            Next
            Return sum / 2
        End Function

        Private Shared Function Inside(pt As P2, parts As IEnumerable(Of Piece)) As Boolean
            Dim crossings = 0
            For Each p In parts
                Dim n = If(p.IsArc, 16, 1)
                For k = 0 To n - 1
                    Dim a = p.PointAt(k / n), b = p.PointAt((k + 1) / n)
                    If (a.Y > pt.Y) <> (b.Y > pt.Y) Then
                        Dim x = a.X + (pt.Y - a.Y) * (b.X - a.X) / (b.Y - a.Y)
                        If x > pt.X Then crossings += 1
                    End If
                Next
            Next
            Return crossings Mod 2 = 1
        End Function

        Private Sub ReadContour(contour As IEnumerable(Of DrawSegment))
            Dim rest As New List(Of Piece)
            For Each s In contour
                If s.IsArc Then
                    Dim a1 = s.A1
                    Do While a1 <= s.A0
                        a1 += 2 * Math.PI
                    Loop
                    rest.Add(Piece.Arc(New P2(s.CX, s.CY), s.R, s.A0, a1))
                Else
                    rest.Add(Piece.Line(New P2(s.X1, s.Y1), New P2(s.X2, s.Y2)))
                End If
            Next
            ' Nullpikkusega sirged (CAD-i splaini jäägid) välja.
            rest.RemoveAll(Function(piece) Not piece.IsArc AndAlso Dist(piece.A, piece.B) < 0.000001)
            If rest.Count < 2 Then Throw New InvalidDataException("Kontuuris on liiga vähe lõike.")
            ring.Add(rest(0))
            rest.RemoveAt(0)
            Do While rest.Count > 0
                Dim tail = ring(ring.Count - 1).EndPoint()
                ' Lähim järgmine lõik; joonislehelt (mõõtkavaga 1:3 jne) loetud kontuuris võivad vahed olla kuni mõnikümmend mikronit × mõõtkava.
                Dim best = -1, bestReverse = False, bestDistance = Double.MaxValue
                For i = 0 To rest.Count - 1
                    Dim d0 = Dist(tail, rest(i).StartPoint()), d1 = Dist(tail, rest(i).EndPoint())
                    If d0 < bestDistance Then
                        best = i : bestReverse = False : bestDistance = d0
                    End If
                    If d1 < bestDistance Then
                        best = i : bestReverse = True : bestDistance = d1
                    End If
                Next
                ' Kui ahela algus on lähemal kui ükski järgmine lõik, on silmus kinni ja ülejäänud lõigud on muu kujund.
                If best < 0 OrElse bestDistance > MaxContourGap OrElse (ring.Count > 2 AndAlso Dist(tail, ring(0).StartPoint()) < bestDistance) Then Exit Do
                ring.Add(If(bestReverse, rest(best).Reversed(), rest(best)))
                rest.RemoveAt(best)
            Loop
            ' Kontuuri ei tohi vaikselt lühendada: kui mõni pikk lõik jäi ahelast välja, on kontuur katki.
            Dim leftover = rest.Where(Function(piece) PieceLength(piece) > MaxContourGap).ToList()
            If leftover.Count > 0 Then
                Throw New InvalidDataException("Kontuur ei sulgu: " & leftover.Count.ToString(CultureInfo.InvariantCulture) & " lõiku jäi ahelast välja (vahe üle " &
                    MaxContourGap.ToString("0.##", CultureInfo.CurrentCulture) & " mm). 3D mudelit ei tehtud.")
            End If
            If Dist(ring(ring.Count - 1).EndPoint(), ring(0).StartPoint()) > MaxContourGap Then Throw New InvalidDataException("Kontuur ei sulgu (algus ja lõpp on üle " & MaxContourGap.ToString("0.##", CultureInfo.CurrentCulture) & " mm lahus). 3D mudelit ei tehtud.")
            MergeCollinear()
            ' Väikesed vahed kinni: sirglõigu ots naabri otspunkti, kahe kaare vahele lühike sirge.
            Dim i2 = 0
            Do While i2 < ring.Count
                Dim p = ring(i2), q = ring((i2 + 1) Mod ring.Count)
                Dim e = p.EndPoint(), s = q.StartPoint()
                If Dist(e, s) > 0.000000001 Then
                    If Not q.IsArc Then
                        ring((i2 + 1) Mod ring.Count) = Piece.Line(e, q.B)
                    ElseIf Not p.IsArc Then
                        ring(i2) = Piece.Line(p.A, s)
                    Else
                        ring.Insert(i2 + 1, Piece.Line(e, s))
                        i2 += 1
                    End If
                End If
                i2 += 1
            Loop
            If AreaOf(ring) < 0 Then
                Dim reversedRing = ring.AsEnumerable().Reverse().Select(Function(p) p.Reversed()).ToList()
                ring.Clear()
                ring.AddRange(reversedRing)
            End If
        End Sub

        ''' <summary>Väljalõike suletud silmus lõikudest: järjestus lähima otsa järgi, väikesed vahed kinni.</summary>
        Private Shared Function ChainPieces(segments As IEnumerable(Of DrawSegment)) As List(Of Piece)
            Dim rest As New List(Of Piece)
            For Each s In segments
                If s.IsArc Then
                    Dim a1 = s.A1
                    Do While a1 <= s.A0
                        a1 += 2 * Math.PI
                    Loop
                    rest.Add(Piece.Arc(New P2(s.CX, s.CY), s.R, s.A0, a1))
                ElseIf Math.Abs(s.X2 - s.X1) + Math.Abs(s.Y2 - s.Y1) > 0.000001 Then
                    rest.Add(Piece.Line(New P2(s.X1, s.Y1), New P2(s.X2, s.Y2)))
                End If
            Next
            If rest.Count < 2 Then Throw New InvalidDataException("Väljalõikes on liiga vähe lõike.")
            Dim chain As New List(Of Piece) From {rest(0)}
            rest.RemoveAt(0)
            Do While rest.Count > 0
                Dim tail = chain(chain.Count - 1).EndPoint()
                Dim best = -1, bestReverse = False, bestDistance = Double.MaxValue
                For i = 0 To rest.Count - 1
                    Dim d0 = Dist(tail, rest(i).StartPoint()), d1 = Dist(tail, rest(i).EndPoint())
                    If d0 < bestDistance Then best = i : bestReverse = False : bestDistance = d0
                    If d1 < bestDistance Then best = i : bestReverse = True : bestDistance = d1
                Next
                If bestDistance > MaxContourGap Then Throw New InvalidDataException("Väljalõike kontuur ei sulgu: 3D mudelit ei tehtud.")
                chain.Add(If(bestReverse, rest(best).Reversed(), rest(best)))
                rest.RemoveAt(best)
            Loop
            If Dist(chain(chain.Count - 1).EndPoint(), chain(0).StartPoint()) > MaxContourGap Then Throw New InvalidDataException("Väljalõike kontuur ei sulgu: 3D mudelit ei tehtud.")
            Dim i2 = 0
            Do While i2 < chain.Count
                Dim p = chain(i2), q = chain((i2 + 1) Mod chain.Count)
                Dim e = p.EndPoint(), st = q.StartPoint()
                If Dist(e, st) > 0.000000001 Then
                    If Not q.IsArc Then
                        chain((i2 + 1) Mod chain.Count) = Piece.Line(e, q.B)
                    ElseIf Not p.IsArc Then
                        chain(i2) = Piece.Line(p.A, st)
                    Else
                        chain.Insert(i2 + 1, Piece.Line(e, st))
                        i2 += 1
                    End If
                End If
                i2 += 1
            Loop
            Return chain
        End Function

        ' Suurim lubatud vahe kontuuri lõikude vahel (mm); väiksemad vahed suletakse.
        Private Const MaxContourGap As Double = 0.5

        Private Shared Function PieceLength(piece As Piece) As Double
            If Not piece.IsArc Then Return Dist(piece.A, piece.B)
            Return piece.R * Math.Abs(piece.T1 - piece.T0)
        End Function

        ''' <summary>Järjestikused samal sirgel olevad sirglõigud üheks (CAD-i splaini jäägid, katkine joon): mikroskoopilised lõigud
        ''' segaksid painde tsoonide lõikamist.</summary>
        Private Sub MergeCollinear()
            Dim changed = True
            Do While changed AndAlso ring.Count > 3
                changed = False
                For i = 0 To ring.Count - 1
                    Dim p = ring(i), q = ring((i + 1) Mod ring.Count)
                    If p.IsArc OrElse q.IsArc Then Continue For
                    Dim a = p.A, b = q.B
                    Dim length = Dist(a, b)
                    If length < 0.000001 Then Continue For
                    ' Mõlema lõigu otsad peavad olema uuest sirgest alla 0,005 mm.
                    Dim off = Function(m As P2) Math.Abs((b.X - a.X) * (m.Y - a.Y) - (b.Y - a.Y) * (m.X - a.X)) / length
                    If off(p.B) > 0.005 OrElse off(q.A) > 0.005 Then Continue For
                    ' Suund ei tohi pöörduda (sirge ei käi tagasi).
                    If (p.B.X - a.X) * (b.X - a.X) + (p.B.Y - a.Y) * (b.Y - a.Y) < 0 Then Continue For
                    ring(i) = Piece.Line(a, b)
                    ring.RemoveAt((i + 1) Mod ring.Count)
                    changed = True
                    Exit For
                Next
            Loop
        End Sub

        ' ---------- painded ----------
        Private Shared Function LineHits(ox As Double, oy As Double, dx As Double, dy As Double, p As Piece) As List(Of Double)
            Dim result As New List(Of Double)
            If Not p.IsArc Then
                Dim sx = p.B.X - p.A.X, sy = p.B.Y - p.A.Y
                Dim den = dx * sy - dy * sx
                If Math.Abs(den) < 0.000000000001 Then Return result
                Dim qx = p.A.X - ox, qy = p.A.Y - oy
                Dim tt = (qx * sy - qy * sx) / den, f = (qx * dy - qy * dx) / den
                If f >= -0.000000001 AndAlso f <= 1.000000001 Then result.Add(tt)
                Return result
            End If
            Dim px = ox - p.C.X, py = oy - p.C.Y
            Dim qa = dx * dx + dy * dy, qb = 2 * (px * dx + py * dy), qc = px * px + py * py - p.R * p.R
            Dim disc = qb * qb - 4 * qa * qc
            If disc < 0 Then Return result
            For Each sign In {-1.0, 1.0}
                Dim tt = (-qb + sign * Math.Sqrt(disc)) / (2 * qa)
                If AngleOn(p, Math.Atan2(py + dy * tt, px + dx * tt)) >= 0 Then result.Add(tt)
            Next
            Return result
        End Function

        ''' <summary>Kaare osa (0..1), kus on nurk; -1, kui nurk ei jää kaarele.</summary>
        Private Shared Function AngleOn(p As Piece, angle As Double) As Double
            Dim lo = Math.Min(p.T0, p.T1), hi = Math.Max(p.T0, p.T1)
            Do While angle < lo - 0.000000000001
                angle += 2 * Math.PI
            Loop
            Do While angle > hi + 0.000000000001
                angle -= 2 * Math.PI
            Loop
            If angle < lo - 0.000000001 OrElse angle > hi + 0.000000001 Then Return -1
            Return Math.Min(1, Math.Max(0, (angle - p.T0) / (p.T1 - p.T0)))
        End Function

        Private Function BoundaryInterval(bd As Bend, s0 As Double, ByRef t0 As Double, ByRef t1 As Double) As Boolean
            Dim ox = bd.Cx + bd.Nx * s0, oy = bd.Cy + bd.Ny * s0
            Dim hits As New List(Of Double)
            For Each p In ring
                hits.AddRange(LineHits(ox, oy, bd.Ux, bd.Uy, p))
            Next
            hits = hits.Select(Function(h) Math.Round(h, 9)).Distinct().OrderBy(Function(h) h).ToList()
            Dim found = False
            For i = 0 To hits.Count - 2
                Dim m = (hits(i) + hits(i + 1)) / 2
                If Not Inside(New P2(ox + bd.Ux * m, oy + bd.Uy * m), ring) Then Continue For
                If Not found OrElse Math.Abs(m) < Math.Abs((t0 + t1) / 2) Then
                    t0 = hits(i) : t1 = hits(i + 1) : found = True
                End If
            Next
            Return found
        End Function

        Private Sub ReadBends(marks As IEnumerable(Of DrawingBendMark), Optional allowFlat As Boolean = False)
            Dim source = marks.ToList()
            For Each mark In source
                ' Kuni 180° (kinnipressitud tagasipööre, ClosedHem); üle selle ei ole lehtmetallis võimalik.
                If Double.IsNaN(mark.Angle) OrElse mark.Angle <= 0 OrElse mark.Angle > 180.001 Then Continue For
                Dim dx = mark.X2 - mark.X1, dy = mark.Y2 - mark.Y1
                Dim len = Math.Sqrt(dx * dx + dy * dy)
                If len < 0.001 Then Continue For
                Dim bd As New Bend With {.Cx = (mark.X1 + mark.X2) / 2, .Cy = (mark.Y1 + mark.Y2) / 2, .Ux = dx / len, .Uy = dy / len, .Half = len / 2}
                bd.Nx = -bd.Uy : bd.Ny = bd.Ux
                bd.Beta = mark.Angle * Math.PI / 180
                bd.R = If(Double.IsNaN(mark.Radius) OrElse mark.Radius < 0, t, mark.Radius)
                ' Tagasipöörde kihid ei tohi kokku langeda (null raadius annaks kattuvad tahud).
                If ClosedHem.IsHem(mark.Angle) Then bd.R = Math.Max(bd.R, 0.1)
                bd.Rho = If(Double.IsNaN(mark.Zone), bd.R + If(Double.IsNaN(mark.KFactor), neutral, mark.KFactor) * t, mark.Zone / bd.Beta)
                ' Oma joonise kinnipressitud äär: sama rusikareegel mis detaili tegemisel.
                If Double.IsNaN(mark.Zone) AndAlso Not Double.IsNaN(mark.KFactor) AndAlso ClosedHem.IsHem(mark.Angle) Then bd.Rho = (2 * ClosedHem.OuterSetback(bd.R, t) - ClosedHem.DefaultFactor * t) / bd.Beta
                bd.W = bd.Beta * bd.Rho
                bd.Sg = If(mark.Up, 1.0, -1.0)
                bends.Add(bd)
            Next
            If bends.Count = 0 Then
                If allowFlat AndAlso source.Count = 0 Then Return
                Throw New InvalidOperationException("Painutatud mudeli jaoks ei ole ühtegi painet nurgaga.")
            End If
            CutCrossingCorners()
            For Each bd In bends
                Dim loFound = BoundaryInterval(bd, -bd.W / 2, bd.Lo0, bd.Lo1), hiFound = BoundaryInterval(bd, bd.W / 2, bd.Hi0, bd.Hi1)
                ' Suure raadiusega paine, mis ulatub lehe servani (24.12.2026, kumer plaat R450, 38°: tsoon on 302 mm lai, selle alumine serv
                ' jäi 0,65 mm kaugusele nelja keele otstest – serv lõikas kontuuri neljas lühikeses kohas ja silmus jäi lahti). Kui tsooni
                ' serva taha jääb kontuurist ainult kitsas riba (kuni 1 mm või 2 % tsooni laiusest – joonise ja meie K-teguri vahe), siis sellel
                ' poolel tasast osa ei ole: tsoon ulatub lehe servani ja riba on painde osa.
                ' Kas pool on lahtine, otsustab materjal, mitte kontuuri tipud: kui serva taga kaugusel "limit" ei ole painde kohal enam detaili
                ' sees ühtegi kohta, siis tasast osa seal ei ole. (Suure plaadi serv, mille tipud on paindest kaugel, ei tee poolt lahtiseks.)
                Dim limit = Math.Max(1.0, 0.02 * bd.W)
                bd.LoOpen = Not MaterialBeyond(bd, -(bd.W / 2 + limit))
                bd.HiOpen = Not MaterialBeyond(bd, bd.W / 2 + limit)
                If bd.LoOpen AndAlso bd.HiOpen Then Throw New InvalidDataException("Painde tsoon katab kogu detaili: 3D mudelit ei saa teha.")
                If (Not bd.LoOpen AndAlso Not loFound) OrElse (Not bd.HiOpen AndAlso Not hiFound) Then
                    Throw New InvalidDataException("Paindejoon ei läbi kontuuri: 3D mudelit ei saa teha.")
                End If
                If bd.LoOpen Then
                    bd.ExtLo = limit + 0.01
                    OpenRange(bd, -1, bd.Hi0, bd.Hi1, bd.Lo0, bd.Lo1)
                    openSides.Add((bd, SideReach(bd, -1)))
                ElseIf bd.HiOpen Then
                    bd.ExtHi = limit + 0.01
                    OpenRange(bd, 1, bd.Lo0, bd.Lo1, bd.Hi0, bd.Hi1)
                    openSides.Add((bd, SideReach(bd, 1)))
                End If
            Next
        End Sub

        Private ReadOnly openSides As New List(Of (Bend As Bend, Reach As Double))

        ' Kontuuri punktid paindejoone lähedal (piki joont painde pikkuse ja ühe tsoonilaiuse piires): otsad, keskkohad ja kaarte vahepunktid.
        Private Iterator Function NearPoints(bd As Bend) As IEnumerable(Of (A As Double, S As Double))
            For Each p In ring
                Dim steps = If(p.IsArc, 8, 2)
                For k = 0 To steps
                    Dim pt = p.PointAt(k / steps)
                    Dim vx = pt.X - bd.Cx, vy = pt.Y - bd.Cy
                    Dim a = vx * bd.Ux + vy * bd.Uy
                    If Math.Abs(a) <= bd.Half + bd.W Then Yield (a, vx * bd.Nx + vy * bd.Ny)
                Next
            Next
        End Function

        ' Kas paindejoonega rööpne sirge kaugusel s0 läbib painde kohal (piki joont painde pikkus + üks tsoonilaius) detaili sisemust.
        Private Function MaterialBeyond(bd As Bend, s0 As Double) As Boolean
            Dim ox = bd.Cx + bd.Nx * s0, oy = bd.Cy + bd.Ny * s0
            Dim hits As New List(Of Double)
            For Each p In ring
                hits.AddRange(LineHits(ox, oy, bd.Ux, bd.Uy, p))
            Next
            hits = hits.Select(Function(h) Math.Round(h, 9)).Distinct().OrderBy(Function(h) h).ToList()
            Dim reach = bd.Half + bd.W
            For i = 0 To hits.Count - 2
                If hits(i + 1) < -reach OrElse hits(i) > reach OrElse hits(i + 1) - hits(i) < 0.000001 Then Continue For
                Dim m = (Math.Max(hits(i), -reach) + Math.Min(hits(i + 1), reach)) / 2
                If Inside(New P2(ox + bd.Ux * m, oy + bd.Uy * m), ring) Then Return True
            Next
            Return False
        End Function

        ' Kui kaugele ulatub kontuur tsooni serva taha (side = -1 alumine, +1 ülemine pool); 0, kui ei ulatu.
        Private Function SideReach(bd As Bend, side As Integer) As Double
            Dim reach = 0.0
            For Each near In NearPoints(bd)
                reach = Math.Max(reach, side * near.S - bd.W / 2)
            Next
            Return reach
        End Function

        ' Lahtise poole ulatus piki paindejoont: teise poole serva vahemik, laiendatud kontuuri punktideni, mis on tsooni selles pooles.
        Private Sub OpenRange(bd As Bend, side As Integer, from0 As Double, from1 As Double, ByRef to0 As Double, ByRef to1 As Double)
            to0 = from0
            to1 = from1
            For Each near In NearPoints(bd)
                If side * near.S <= 0 OrElse side * near.S > bd.W / 2 + bd.ExtLo + bd.ExtHi Then Continue For
                to0 = Math.Min(to0, near.A)
                to1 = Math.Max(to1, near.A)
            Next
        End Sub

        ' ---------- ristuvad painded (kast, kandik) ----------

        ''' <summary>Kahe ristuva painde tsoonid kattuvad nende ristumiskohas (nt kandiku nurk sälgu all). Üks koht ei saa olla kahes
        ''' paindes, seepärast lõigatakse kattuv rööpkülik (+0,01 mm) kontuurist välja. Ainult siis, kui kontuur juba läbib seda
        ''' rööpkülikut (nurgasälk): keset plaati ristuvaid painded see ei paranda.</summary>
        Private Sub CutCrossingCorners()
            For i = 0 To bends.Count - 1
                For j = i + 1 To bends.Count - 1
                    Dim a = bends(i), b = bends(j)
                    Dim cross = a.Ux * b.Uy - a.Uy * b.Ux
                    If Math.Abs(cross) < 0.05 Then Continue For
                    ' Ristumispunkt X = a.C + ta·a.U = b.C + tb·b.U; peab olema mõlema paindejoone otsa lähedal või joonel.
                    Dim dx = b.Cx - a.Cx, dy = b.Cy - a.Cy
                    Dim ta = (dx * b.Uy - dy * b.Ux) / cross
                    Dim tb = (dx * a.Uy - dy * a.Ux) / cross
                    ' Paindejoon võib lõppeda nurga kevenduse serval, kuni tsooni laiuse jagu enne ristumiskohta (18.12.2026: kapi detailid,
                    ' joon lõppes 4,4 mm enne): lubatud 1,5 × teise painde tsooni laius. Kontuur peab nelinurka läbima (CutQuad), muidu ei lõigata.
                    If Math.Abs(ta) > a.Half + 1.5 * b.W + 1 OrElse Math.Abs(tb) > b.Half + 1.5 * a.W + 1 Then Continue For
                    Dim x = New P2(a.Cx + a.Ux * ta, a.Cy + a.Uy * ta)
                    Dim ha = a.W / 2 + 0.01, hb = b.W / 2 + 0.01
                    Dim det = a.Nx * b.Ny - a.Ny * b.Nx
                    Dim corner = Function(c1 As Double, c2 As Double) New P2(x.X + (c1 * b.Ny - c2 * a.Ny) / det, x.Y + (a.Nx * c2 - b.Nx * c1) / det)
                    Dim quad = {corner(ha, hb), corner(-ha, hb), corner(-ha, -hb), corner(ha, -hb)}
                    If AreaOf(Enumerable.Range(0, 4).Select(Function(k) Piece.Line(quad(k), quad((k + 1) Mod 4)))) < 0 Then Array.Reverse(quad)
                    ' Sama nurk teise tüki kaudu (sälguga tükeldatud paindejoon): üks kord.
                    If cornerCuts.Any(Function(q) quad.All(Function(c) q.Any(Function(o) Dist(c, o) < 0.01))) Then Continue For
                    If Not CutQuad(quad) Then Continue For
                    If Not simplifyCorners Then
                        Throw New InvalidDataException("Ristuvad painded kohtuvad nurgasälgus (kandik/kast): sellise kuju painutatud tahkist ja töökoja " &
                                                       "lahtilaotust siin ei tehta. Lõika joonise laotuse järgi; paindetabel ja tööriistade kontroll kehtivad.")
                    End If
                    cornerCuts.Add(quad)
                    cornerOutlines.Add(lastRemoved)
                Next
            Next
        End Sub

        Private Shared Function StrictlyInside(pt As P2, quad As P2()) As Boolean
            For k = 0 To 3
                Dim a = quad(k), b = quad((k + 1) Mod 4)
                If (b.X - a.X) * (pt.Y - a.Y) - (b.Y - a.Y) * (pt.X - a.X) <= 0.000000001 Then Return False
            Next
            Return True
        End Function

        ''' <summary>Sirge osa (f0..f1) kumera nelinurga sees (Cyrus-Beck); False, kui ei lõiku.</summary>
        Private Shared Function ClipLine(p As Piece, quad As P2(), ByRef f0 As Double, ByRef f1 As Double) As Boolean
            f0 = 0 : f1 = 1
            Dim dx = p.B.X - p.A.X, dy = p.B.Y - p.A.Y
            For k = 0 To 3
                Dim a = quad(k), b = quad((k + 1) Mod 4)
                ' Sisemine normaal (vastupäeva nelinurk: vasak pool).
                Dim nx = -(b.Y - a.Y), ny = b.X - a.X
                Dim num = nx * (p.A.X - a.X) + ny * (p.A.Y - a.Y)
                Dim den = nx * dx + ny * dy
                If Math.Abs(den) < 0.000000000001 Then
                    If num < 0 Then Return False
                    Continue For
                End If
                Dim f = -num / den
                If den > 0 Then f0 = Math.Max(f0, f) Else f1 = Math.Min(f1, f)
                If f0 >= f1 Then Return False
            Next
            Return f1 - f0 > 0.000000001
        End Function

        ''' <summary>Lõikab nelinurga kontuurist välja: kontuuri osa nelinurga sees asendatakse nelinurga servaga päripäeva
        ''' (materjal jääb vasakule). False, kui kontuur nelinurka ei läbi või kaar läbib seda (siis jääb kontuur samaks).</summary>
        Private Function CutQuad(quad As P2()) As Boolean
            Dim parts As New List(Of (Part As Piece, Inside As Boolean))
            ' Kaar, mis ulatub nelinurka (nurga kevenduskaar kahe ristuva painde vahel, kasutaja 18.12.2026: kapi detailid), asendatakse
            ' lühikeste sirgetega (kõrvalekalle alla 0,005 mm), et selle saaks nelinurga servaga lõigata nagu sirge serva.
            Dim source As New List(Of Piece)
            For Each p In ring
                If Not p.IsArc OrElse Not Enumerable.Range(0, 33).Any(Function(k) StrictlyInside(p.PointAt(k / 32), quad)) Then
                    source.Add(p)
                    Continue For
                End If
                Dim sweep = Math.Abs(p.T1 - p.T0)
                Dim stepAngle = 2 * Math.Acos(Math.Max(0, 1 - 0.005 / Math.Max(p.R, 0.01)))
                Dim count = Math.Max(2, CInt(Math.Ceiling(sweep / Math.Max(stepAngle, 0.001))))
                For k = 0 To count - 1
                    Dim a = p.PointAt(k / count), b = p.PointAt((k + 1) / count)
                    If Dist(a, b) > 0.000000001 Then source.Add(Piece.Line(a, b))
                Next
            Next
            For Each p In source
                Dim f0 As Double, f1 As Double
                If Not ClipLine(p, quad, f0, f1) OrElse Not StrictlyInside(p.PointAt((f0 + f1) / 2), quad) Then
                    parts.Add((p, False))
                    Continue For
                End If
                If f0 > 0.000000001 Then parts.Add((p.Slice(0, f0), False))
                parts.Add((p.Slice(f0, f1), True))
                If f1 < 1 - 0.000000001 Then parts.Add((p.Slice(f1, 1), False))
            Next
            ' Kevenduskaar võib nelinurgast juuksekarva võrra (alla 0,05 mm) välja ulatuda ja kohe tagasi tulla: selline jupp kahe
            ' nelinurgas oleva osa vahel loetakse samuti nelinurga sisse, muidu tekiks sinna iseennast lõikav serv.
            Dim nearInside = Function(pt As P2) As Boolean
                                 For k = 0 To 3
                                     Dim a = quad(k), b = quad((k + 1) Mod 4)
                                     If ((b.X - a.X) * (pt.Y - a.Y) - (b.Y - a.Y) * (pt.X - a.X)) / Dist(a, b) < -0.05 Then Return False
                                 Next
                                 Return True
                             End Function
            If parts.Any(Function(x) x.Inside) Then
                Dim grown = True
                Do While grown
                    grown = False
                    For idx = 0 To parts.Count - 1
                        If parts(idx).Inside Then Continue For
                        Dim piece = parts(idx).Part
                        If Not (nearInside(piece.StartPoint()) AndAlso nearInside(piece.EndPoint()) AndAlso nearInside(piece.PointAt(0.5))) Then Continue For
                        If parts((idx + parts.Count - 1) Mod parts.Count).Inside OrElse parts((idx + 1) Mod parts.Count).Inside Then
                            parts(idx) = (piece, True)
                            grown = True
                        End If
                    Next
                Loop
            End If
            Dim first = parts.FindIndex(Function(x) Not x.Inside)
            If first < 0 OrElse Not parts.Any(Function(x) x.Inside) Then Return False
            parts = parts.Skip(first).Concat(parts.Take(first)).ToList()
            Dim result As New List(Of Piece)
            Dim removedRuns As New List(Of List(Of P2))
            Dim i = 0
            Do While i < parts.Count
                If Not parts(i).Inside Then
                    result.Add(parts(i).Part)
                    i += 1
                    Continue Do
                End If
                Dim entry = parts(i).Part.StartPoint()
                Dim removed As New List(Of P2) From {entry}
                Do While i < parts.Count AndAlso parts(i).Inside
                    Dim gone = parts(i).Part
                    If gone.IsArc Then
                        For k = 1 To 7
                            removed.Add(gone.PointAt(k / 8))
                        Next
                    End If
                    removed.Add(gone.EndPoint())
                    i += 1
                Loop
                removedRuns.Add(removed)
                Dim leave = parts(i - 1).Part.EndPoint()
                Dim path = QuadPathClockwise(quad, entry, leave)
                For k = 0 To path.Count - 2
                    If Dist(path(k), path(k + 1)) > 0.000000001 Then result.Add(Piece.Line(path(k), path(k + 1)))
                Next
            Loop
            ring.Clear()
            ring.AddRange(result)
            lastRemoved = If(removedRuns.Count = 1, removedRuns(0), Nothing)
            Return True
        End Function

        ''' <summary>Nelinurga serva mööda päripäeva punktist entry punkti leave (mõlemad serval).</summary>
        Private Shared Function QuadPathClockwise(quad As P2(), entry As P2, leave As P2) As List(Of P2)
            Dim edgeOf = Function(pt As P2) As Integer
                             Dim best = 0, bestDistance = Double.MaxValue
                             For k = 0 To 3
                                 Dim a = quad(k), b = quad((k + 1) Mod 4)
                                 Dim len = Dist(a, b)
                                 Dim f = Math.Min(1, Math.Max(0, ((pt.X - a.X) * (b.X - a.X) + (pt.Y - a.Y) * (b.Y - a.Y)) / (len * len)))
                                 Dim d = Dist(pt, New P2(a.X + (b.X - a.X) * f, a.Y + (b.Y - a.Y) * f))
                                 If d < bestDistance Then best = k : bestDistance = d
                             Next
                             Return best
                         End Function
            Dim ke = edgeOf(entry), kl = edgeOf(leave)
            Dim path As New List(Of P2) From {entry}
            If ke = kl AndAlso Dist(leave, quad(ke)) <= Dist(entry, quad(ke)) Then
                path.Add(leave)
                Return path
            End If
            ' Päripäeva: serva k algusesse (quad(k)), siis eelmised tipud, kuni jõutakse lahkumisserva lõppu (quad(kl + 1)).
            Dim k2 = ke
            Do
                path.Add(quad(k2))
                If k2 = (kl + 1) Mod 4 Then Exit Do
                k2 = (k2 + 3) Mod 4
            Loop
            path.Add(leave)
            Return path
        End Function

        ' Kas kaugus paindejoonest (s) on tsooni ribas; lahtisel poolel on riba ExtLo / ExtHi võrra laiem.
        Private Shared Function InStrip(b As Bend, s As Double, Optional inset As Double = 0) As Boolean
            Return s > -(b.W / 2 + b.ExtLo) + inset AndAlso s < b.W / 2 + b.ExtHi - inset
        End Function

        Private Function ZoneOf(pt As P2) As Integer
            For i = 0 To bends.Count - 1
                Dim b = bends(i)
                Dim vx = pt.X - b.Cx, vy = pt.Y - b.Cy
                Dim s = vx * b.Nx + vy * b.Ny, a = vx * b.Ux + vy * b.Uy
                ' Tsooni otsas on kontuuri serv, mis ei pruugi olla paindejoonega täpselt risti (PDF-i ümardatud koordinaadid,
                ' 0,01 mm kalle): selle serva keskpunkt võib olla otspunktidest veidi väljas, seepärast 0,005 mm lõtk.
                If InStrip(b, s, 0.000000001) AndAlso a >= Math.Min(b.Lo0, b.Hi0) - 0.005 AndAlso a <= Math.Max(b.Lo1, b.Hi1) + 0.005 Then Return i
            Next
            Return -1
        End Function

        ' ---------- lahtilaotuse nurgad tagasi ----------

        ' Joonise lahtilaotus → töökoja lahtilaotus: parim kaheksast pöördest/peegeldusest ümber kontuuride keskpunkti (mahaarvamiste
        ' võrra on töökoja laotus veidi väiksem). Nothing, kui keskmine vahe on üle 3 mm (ei ole sama kontuur).
        Private Shared Function DrawingToShop(pattern As FlatPattern, drawingContour As IEnumerable(Of DrawSegment), Optional tied As List(Of Func(Of P2, P2)) = Nothing,
                                              Optional report As BentSolidReport = Nothing) As Func(Of P2, P2)
            If pattern Is Nothing OrElse pattern.Contours.Count = 0 Then Return Nothing
            Dim outer = pattern.Contours.OrderByDescending(Function(c) Math.Abs(c.SignedArea())).First()
            Dim shop = outer.ToPoints(0.05).Select(Function(v) New P2(v.X, v.Y)).ToList()
            Dim drawing As New List(Of P2)
            For Each segment In drawingContour
                If segment.IsArc Then
                    Dim sweep = segment.A1 - segment.A0
                    If sweep <= 0 Then sweep += 2 * Math.PI
                    For k = 0 To 8
                        Dim a = segment.A0 + sweep * k / 8
                        drawing.Add(New P2(segment.CX + segment.R * Math.Cos(a), segment.CY + segment.R * Math.Sin(a)))
                    Next
                Else
                    drawing.Add(New P2(segment.X1, segment.Y1))
                    drawing.Add(New P2(segment.X2, segment.Y2))
                End If
            Next
            If drawing.Count < 3 OrElse shop.Count < 3 Then Return Nothing
            Dim centre = Function(points As List(Of P2)) New P2((points.Min(Function(q) q.X) + points.Max(Function(q) q.X)) / 2, (points.Min(Function(q) q.Y) + points.Max(Function(q) q.Y)) / 2)
            Dim dc = centre(drawing), sc = centre(shop)
            ' Parim kaheksast pöördest/peegeldusest: joonise tipud lähimate lahtilaotuse punktideni.
            Dim bestMap As Func(Of P2, P2) = Nothing
            Dim bestScore = Double.MaxValue
            Dim scored As New List(Of (Score As Double, Map As Func(Of P2, P2), Mirror As Boolean))
            For Each mirror In {False, True}
                For turn = 0 To 3
                    Dim m = mirror, tn = turn
                    Dim map = Function(q As P2) As P2
                                  Dim x = q.X - dc.X, y = q.Y - dc.Y
                                  If m Then x = -x
                                  For k = 1 To tn
                                      Dim old = x : x = -y : y = old
                                  Next
                                  Return New P2(sc.X + x, sc.Y + y)
                              End Function
                    Dim score = drawing.Average(Function(q) ToOutline(map(q), shop))
                    If Environment.GetEnvironmentVariable("LM_DEBUG") = "1" Then Console.WriteLine("   map mirror=" & m & " turn=" & tn & " score=" & score.ToString("0.###", CultureInfo.InvariantCulture))
                    scored.Add((score, map, m))
                    If score < bestScore Then bestScore = score : bestMap = map
                Next
            Next
            ' Lahtilaotus on mahaarvamiste võrra veidi väiksem; üle 3 mm keskmine vahe = ei ole sama kontuur.
            If bestMap Is Nothing OrElse bestScore > 3 Then Return Nothing
            ' Sümmeetriline kontuur: mitu pööret/peegeldust sobivad sama hästi. Kutsuja kontrollib, et tulemus neist ei sõltuks.
            Dim equalScored = scored.Where(Function(x) x.Score <= bestScore + 0.05).ToList()
            If equalScored.Count > 1 AndAlso report IsNot Nothing AndAlso report.DrawingBends.Count > 0 AndAlso pattern.BendLines.Count > 0 Then
                ' Painded näitavad õige poole: joonise paine → lähim rööpne paindejoon laotuses (mahaarvamiste võrra nihkes). Peegeldatud
                ' laotus on sama detail teiselt poolt vaadatuna, seega peab seal üles/alla olema vastupidi.
                Dim misfit = Function(candidate As (Score As Double, Map As Func(Of P2, P2), Mirror As Boolean)) As Double
                                 Dim total = 0.0
                                 For Each bd In report.DrawingBends
                                     Dim q0 = candidate.Map(New P2(bd.X, bd.Y)), q1 = candidate.Map(New P2(bd.X + bd.Ux * 10, bd.Y + bd.Uy * 10))
                                     Dim wx = (q1.X - q0.X) / 10, wy = (q1.Y - q0.Y) / 10
                                     Dim wantUp = bd.Up Xor candidate.Mirror
                                     Dim nearest = Double.MaxValue
                                     For Each line In pattern.BendLines
                                         If line.Length < 0.001 OrElse line.Up <> wantUp Then Continue For
                                         If Math.Abs(((line.X2 - line.X1) / line.Length) * wy - ((line.Y2 - line.Y1) / line.Length) * wx) > 0.02 Then Continue For
                                         nearest = Math.Min(nearest, Math.Abs(-(line.X1 - q0.X) * wy + (line.Y1 - q0.Y) * wx))
                                     Next
                                     total += Math.Min(nearest, 1000)
                                 Next
                                 Return total / report.DrawingBends.Count
                             End Function
                Dim fits = equalScored.Select(Function(x) (Fit:=misfit(x), Item:=x)).ToList()
                Dim leastFit = fits.Min(Function(x) x.Fit)
                If Environment.GetEnvironmentVariable("LM_DEBUG") = "1" Then Console.WriteLine("   bends: " & String.Join(" ", fits.Select(Function(x) x.Fit.ToString("0.###", CultureInfo.InvariantCulture))))
                equalScored = fits.Where(Function(x) x.Fit <= leastFit + 1).Select(Function(x) x.Item).ToList()
                bestMap = equalScored(0).Map
            End If
            Dim equal = equalScored.Select(Function(x) x.Map).ToList()
            If equal.Count > 1 AndAlso report IsNot Nothing AndAlso report.DrawingHoles.Count > 0 AndAlso pattern.Holes.Count > 0 Then
                ' Avad näitavad õige poole: joonise ava keskpunkt → lähim lahtilaotuse ava (mahaarvamiste võrra nihkes, kuid muster on sama).
                ' Mõõduks on halvima ava kaugus: ühe asümmeetrilise ava korral on keskmine peaaegu sama, suurim aga selgelt erinev.
                Dim centres = pattern.Holes.Where(Function(h) h.Vertices.Count > 0).
                    Select(Function(h) New P2((h.Vertices.Min(Function(v) v.X) + h.Vertices.Max(Function(v) v.X)) / 2, (h.Vertices.Min(Function(v) v.Y) + h.Vertices.Max(Function(v) v.Y)) / 2)).ToList()
                If centres.Count > 0 Then
                    Dim byHoles = equal.Select(Function(candidate) (Score:=report.DrawingHoles.Max(Function(h) centres.Min(Function(c) Dist(candidate(New P2(h.X, h.Y)), c))), Map:=candidate)).ToList()
                    Dim least = byHoles.Min(Function(x) x.Score)
                    If Environment.GetEnvironmentVariable("LM_DEBUG") = "1" Then Console.WriteLine("   holes " & report.DrawingHoles.Count & "/" & centres.Count & ": " & String.Join(" ", byHoles.Select(Function(x) x.Score.ToString("0.###", CultureInfo.InvariantCulture))))
                    equal = byHoles.Where(Function(x) x.Score <= least + 0.1).Select(Function(x) x.Map).ToList()
                    bestMap = equal(0)
                End If
            End If
            If tied IsNot Nothing Then tied.AddRange(equal)
            Return bestMap
        End Function

        ' Punkti kaugus suletud murdjoonest (serva lõigust, mitte ainult tipust: pikal sirgel serval on tipud ainult otstes).
        Private Shared Function ToOutline(pt As P2, outline As List(Of P2)) As Double
            Dim best = Double.MaxValue
            For k = 0 To outline.Count - 1
                Dim a = outline(k), b = outline((k + 1) Mod outline.Count)
                Dim dx = b.X - a.X, dy = b.Y - a.Y
                Dim len2 = dx * dx + dy * dy
                Dim f = If(len2 < 0.000000000001, 0, Math.Min(1, Math.Max(0, ((pt.X - a.X) * dx + (pt.Y - a.Y) * dy) / len2)))
                Dim d = Dist(pt, New P2(a.X + dx * f, a.Y + dy * f))
                If d < best Then best = d
            Next
            Return best
        End Function

        ''' <summary>Paneb tahkisest välja jäetud avad/väljalõiked (<see cref="BentSolidReport.SkippedCutouts"/>) töökoja lahtilaotusse
        ''' tagasi: kuju joonise järgi, kaugus painde joonest sama mis joonisel (painde joon on töökoja laotuses mahaarvamiste võrra nihkes).
        ''' Tagastab taastatud arvu; vähem kui SkippedCutouts.Count = seda lahtilaotust ei tohi lõigata.</summary>
        Public Shared Function RestoreCutouts(pattern As FlatPattern, drawingContour As IEnumerable(Of DrawSegment), report As BentSolidReport) As Integer
            If pattern Is Nothing OrElse report Is Nothing OrElse report.SkippedCutouts.Count = 0 Then Return 0
            Dim tied As New List(Of Func(Of P2, P2))
            Dim map = DrawingToShop(pattern, drawingContour, tied, report)
            If map Is Nothing Then Return 0
            Dim restored = 0
            For Each cut In report.SkippedCutouts
                ' Sümmeetrilise kontuuriga detail: kui ava satuks teise sama hea pöörde/peegelduse korral mujale, ei ole asukoht kindel
                ' (ava jääb taastamata ja seda lahtilaotust ei lõigata).
                ' Täiesti sümmeetriline detail (teine pööre viib ava teise samasuguse ava kohale) on korras.
                Dim centreOf = Function(c As BentSkippedCutout) New P2((c.Segments.Min(Function(s) Math.Min(s.X1, s.X2)) + c.Segments.Max(Function(s) Math.Max(s.X1, s.X2))) / 2,
                                                                     (c.Segments.Min(Function(s) Math.Min(s.Y1, s.Y2)) + c.Segments.Max(Function(s) Math.Max(s.Y1, s.Y2))) / 2)
                Dim spot = centreOf(cut)
                If tied.Any(Function(other) Not report.SkippedCutouts.Any(Function(twin) Dist(other(spot), map(centreOf(twin))) <= 0.5)) Then Continue For
                Dim p0 = map(New P2(cut.BendX, cut.BendY)), p1 = map(New P2(cut.BendX + cut.BendUx * 10, cut.BendY + cut.BendUy * 10))
                Dim dl = Dist(p0, p1)
                If dl < 0.001 Then Continue For
                Dim ux = (p1.X - p0.X) / dl, uy = (p1.Y - p0.Y) / dl
                ' Sama painde joon töökoja laotuses: rööpne ja lähim.
                Dim line = pattern.BendLines.Where(Function(b) b.Length > 0.001 AndAlso Math.Abs(((b.X2 - b.X1) / b.Length) * uy - ((b.Y2 - b.Y1) / b.Length) * ux) < 0.02).
                    OrderBy(Function(b) Math.Abs(-(b.X1 - p0.X) * uy + (b.Y1 - p0.Y) * ux)).FirstOrDefault()
                If line Is Nothing Then Continue For
                Dim shift = -(line.X1 - p0.X) * uy + (line.Y1 - p0.Y) * ux
                If Math.Abs(shift) > 10 Then Continue For
                Dim moved = Function(q As P2) As P2
                                Dim m = map(q)
                                Return New P2(m.X - uy * shift, m.Y + ux * shift)
                            End Function
                Dim loopShape As New FlatLoop()
                For Each piece In ChainPieces(cut.Segments)
                    Dim a = moved(piece.StartPoint())
                    If piece.IsArc Then
                        Dim mid = moved(piece.PointAt(0.5)), e = moved(piece.EndPoint())
                        ' Kõverus kaare keskpunkti poole järgi (peegeldus muudab suuna): positiivne = vastupäeva.
                        Dim side = (e.X - a.X) * (mid.Y - a.Y) - (e.Y - a.Y) * (mid.X - a.X)
                        loopShape.Vertices.Add(New FlatVertex(a.X, a.Y, If(side < 0, 1, -1) * Math.Tan(Math.Abs(piece.T1 - piece.T0) / 4)))
                    Else
                        loopShape.Vertices.Add(New FlatVertex(a.X, a.Y))
                    End If
                Next
                If loopShape.Vertices.Count < 2 Then Continue For
                SplitBendLines(pattern, loopShape)
                pattern.Holes.Add(loopShape)
                restored += 1
            Next
            Return restored
        End Function

        ' Ava, mida painde joon läbib (kevendusava painde keskel): painde joon jagatakse ava kohalt tükkideks, et pingi programm
        ' ja laser näeksid joont ainult materjalil (BpxExport.Split nõuab, et joone otsad oleksid servadel).
        Private Shared Sub SplitBendLines(pattern As FlatPattern, hole As FlatLoop)
            Dim pts = hole.ToPoints(0.05)
            If pts.Count < 3 Then Return
            Dim insideHole = Function(x As Double, y As Double) As Boolean
                                 Dim inside = False
                                 For k = 0 To pts.Count - 1
                                     Dim p = pts(k), q = pts((k + 1) Mod pts.Count)
                                     If (p.Y > y) <> (q.Y > y) AndAlso x < p.X + (y - p.Y) * (q.X - p.X) / (q.Y - p.Y) Then inside = Not inside
                                 Next
                                 Return inside
                             End Function
            For Each line In pattern.BendLines.ToList()
                Dim length = line.Length
                If length < 0.01 Then Continue For
                Dim dx = (line.X2 - line.X1) / length, dy = (line.Y2 - line.Y1) / length
                Dim cuts As New List(Of Double) From {0, length}
                For k = 0 To pts.Count - 1
                    Dim p = pts(k), q = pts((k + 1) Mod pts.Count)
                    Dim ex = q.X - p.X, ey = q.Y - p.Y
                    Dim den = dx * ey - dy * ex
                    If Math.Abs(den) < 0.000000001 Then Continue For
                    Dim wx = p.X - line.X1, wy = p.Y - line.Y1
                    Dim t = (wx * ey - wy * ex) / den, u = (wx * dy - wy * dx) / den
                    If u >= 0 AndAlso u <= 1 AndAlso t > 0 AndAlso t < length Then cuts.Add(t)
                Next
                If cuts.Count = 2 Then Continue For
                cuts.Sort()
                Dim keep As New List(Of (T0 As Double, T1 As Double))
                For k = 0 To cuts.Count - 2
                    Dim t0 = cuts(k), t1 = cuts(k + 1)
                    If t1 - t0 < 0.01 Then Continue For
                    Dim tm = (t0 + t1) / 2
                    If insideHole(line.X1 + dx * tm, line.Y1 + dy * tm) Then Continue For
                    If keep.Count > 0 AndAlso Math.Abs(keep(keep.Count - 1).T1 - t0) < 0.01 Then
                        keep(keep.Count - 1) = (keep(keep.Count - 1).T0, t1)
                    Else
                        keep.Add((t0, t1))
                    End If
                Next
                If keep.Count = 1 AndAlso keep(0).T0 < 0.01 AndAlso keep(0).T1 > length - 0.01 Then Continue For
                Dim at = pattern.BendLines.IndexOf(line)
                pattern.BendLines.RemoveAt(at)
                For Each piece In keep.Where(Function(r) r.T1 - r.T0 >= 0.5)
                    pattern.BendLines.Insert(at, New FlatBendLine With {
                        .X1 = line.X1 + dx * piece.T0, .Y1 = line.Y1 + dy * piece.T0, .X2 = line.X1 + dx * piece.T1, .Y2 = line.Y1 + dy * piece.T1,
                        .Angle = line.Angle, .Up = line.Up, .Radius = line.Radius, .Allowance = line.Allowance, .BendIndex = line.BendIndex,
                        .StepNumber = line.StepNumber, .SourceStepNumber = line.SourceStepNumber, .IsRolled = line.IsRolled})
                    at += 1
                Next
            Next
        End Sub

        ''' <summary>Töökoja lahtilaotus tehti mudelist, kust ristuvate painete nurk oli välja lõigatud (<see cref="BentSolidReport"/>):
        ''' iga sellise nurga kohal asendatakse lahtilaotuse kontuuri lõik sälgu külgede pikenduste lõikepunktiga (joonise V-sälgu tipp).
        ''' Lahtilaotus seotakse joonise kontuuriga (pööre/peegeldus, keskpunktid kohakuti). Tagastab taastatud nurkade arvu.</summary>
        ''' <param name="shapedOnly">True (nurga leevendused valitud): terava V-sälguga nurki ei taastata, ainult oma kujuga nurgad.</param>
        Public Shared Function RestoreCorners(pattern As FlatPattern, drawingContour As IEnumerable(Of DrawSegment), report As BentSolidReport,
                                              Optional shapedOnly As Boolean = False) As Integer
            If pattern Is Nothing OrElse report Is Nothing OrElse report.CornerCuts.Count = 0 OrElse pattern.Contours.Count = 0 Then Return 0
            If shapedOnly AndAlso report.SharpCornerCount = report.CornerCuts.Count Then Return 0
            Dim outer = pattern.Contours.OrderByDescending(Function(c) Math.Abs(c.SignedArea())).First()
            Dim bestMap = DrawingToShop(pattern, drawingContour, Nothing, report)
            If bestMap Is Nothing Then Return 0
            Dim restored = 0
            For Each cut In report.CornerCuts
                If shapedOnly AndAlso cut.Outline.Count <= 3 Then Continue For
                ' V-sälk (eemaldatud osa on kaks sirget: sisenemine, tipp, väljumine) taastatakse külgede pikenduste lõikepunktina. Muu kuju
                ' (kevenduskaar, ring või ristkülikukujuline sälk nurgas) ainult joonise järgi: külgede pikendus täidaks seal sälgu materjaliga.
                Dim done = If(cut.Outline.Count > 3,
                              RestoreOutline(outer, cut, bestMap),
                              RestoreVTip(outer, cut, bestMap) OrElse RestoreOutline(outer, cut, bestMap))
                If done Then restored += 1
            Next
            Return restored
        End Function

        ' Kevenduskaarega nurk: joonise kontuuri osa (cut.Outline) pannakse töökoja laotuse nurka tagasi. Otspunktid seotakse laotuse
        ' kontuuri lähimate tippudega (mahaarvamiste võrra kuni 3 mm nihkes) ja kuju sobitatakse nende vahele (lõpu jääkviga kuni
        ' 1,5 mm jaotatakse piki kuju); pindala peab kasvama.
        Private Shared Function OutlineFail(reason As Integer) As Boolean
            If Environment.GetEnvironmentVariable("LM_DEBUG") = "1" Then Console.WriteLine("   outline restore failed at check " & reason)
            Return False
        End Function

        Private Shared Function RestoreOutline(outer As FlatLoop, cut As BentCornerCut, map As Func(Of P2, P2)) As Boolean
            Dim saved = outer.Vertices.ToList()
            If PlaceOutline(outer, cut, map) Then Return True
            outer.Vertices.Clear()
            outer.Vertices.AddRange(saved)
            Return False
        End Function

        ' Punktile lähim koht laotuse kontuuril: tipp, või kui punkt on sirge lõigu keskel (lõige jätkub samal sirgel ja tippu seal
        ' ei ole), lisatakse lõigule tipp. Tagastab tipu indeksi.
        Private Shared Function AnchorOn(vertices As List(Of FlatVertex), pt As P2) As Integer
            Dim n = vertices.Count
            Dim bestVertex = Enumerable.Range(0, n).OrderBy(Function(k) Dist(New P2(vertices(k).X, vertices(k).Y), pt)).First()
            Dim vertexDistance = Dist(New P2(vertices(bestVertex).X, vertices(bestVertex).Y), pt)
            Dim bestSegment = -1, bestF = 0.0, segmentDistance = Double.MaxValue
            For k = 0 To n - 1
                If Math.Abs(vertices(k).Bulge) > 0.000000001 Then Continue For
                Dim a = vertices(k), b = vertices((k + 1) Mod n)
                Dim dx = b.X - a.X, dy = b.Y - a.Y
                Dim len2 = dx * dx + dy * dy
                If len2 < 0.0001 Then Continue For
                Dim f = ((pt.X - a.X) * dx + (pt.Y - a.Y) * dy) / len2
                If f <= 0.001 OrElse f >= 0.999 Then Continue For
                Dim d = Dist(pt, New P2(a.X + dx * f, a.Y + dy * f))
                If d < segmentDistance Then segmentDistance = d : bestSegment = k : bestF = f
            Next
            If bestSegment < 0 OrElse vertexDistance <= segmentDistance + 0.3 Then Return bestVertex
            Dim p = vertices(bestSegment), q = vertices((bestSegment + 1) Mod n)
            vertices.Insert(bestSegment + 1, New FlatVertex(p.X + (q.X - p.X) * bestF, p.Y + (q.Y - p.Y) * bestF))
            Return bestSegment + 1
        End Function

        Private Shared Function PlaceOutline(outer As FlatLoop, cut As BentCornerCut, map As Func(Of P2, P2)) As Boolean
            If cut.Outline.Count < 2 Then Return OutlineFail(1)
            Dim shape = cut.Outline.Select(Function(o) map(New P2(o.X, o.Y))).ToList()
            Dim vertices = outer.Vertices
            If vertices.Count < 4 Then Return OutlineFail(2)
            Dim ie = AnchorOn(vertices, shape(0))
            Dim before = vertices.Count
            Dim il = AnchorOn(vertices, shape(shape.Count - 1))
            If vertices.Count > before AndAlso il <= ie Then ie += 1
            Dim n = vertices.Count
            If ie = il Then Return OutlineFail(3)
            Dim se = New P2(vertices(ie).X, vertices(ie).Y), sl = New P2(vertices(il).X, vertices(il).Y)
            If Dist(se, shape(0)) > 3 OrElse Dist(sl, shape(shape.Count - 1)) > 3 Then Return OutlineFail(4)
            ' Laotuse kontuuris lühem tee ie → il (päri- või vastassuunas) on välja lõigatud nelinurga serv.
            Dim forward = (il - ie + n) Mod n, backward = (ie - il + n) Mod n
            Dim startIndex = ie, count = forward
            If backward < forward Then
                startIndex = il : count = backward
                shape.Reverse()
                Dim swap = se : se = sl : sl = swap
            End If
            If count > 10 Then Return OutlineFail(5)
            For k = 0 To count - 1
                If Math.Abs(vertices((startIndex + k) Mod n).Bulge) > 0.000000001 Then Return OutlineFail(6)
            Next
            ' Kuju algus pannakse laotuse tippu. Lõpu jääkviga (mahaarvamiste erinevus joonise ja töökoja vahel, kuni 3 mm) jaotatakse
            ' telgede kaupa: x-viga selle järgi, kui palju kuju x-suunas liigub, y-viga y-suuna järgi. Nii jäävad püst- ja rõhtlõigud
            ' sirgeks ja venib ainult see osa, mis painde tsooni ületab (tsooni laius on töökojas teine kui joonisel).
            Dim e0 = shape(0), l0 = shape(shape.Count - 1)
            Dim restX = sl.X - (l0.X + se.X - e0.X), restY = sl.Y - (l0.Y + se.Y - e0.Y)
            If Environment.GetEnvironmentVariable("LM_DEBUG") = "1" Then Console.WriteLine("   outline rest " & Math.Sqrt(restX * restX + restY * restY).ToString("0.###", CultureInfo.InvariantCulture))
            If Math.Sqrt(restX * restX + restY * restY) > 3 Then Return OutlineFail(8)
            Dim along As New List(Of Double) From {0}, alongX As New List(Of Double) From {0}, alongY As New List(Of Double) From {0}
            For k = 1 To shape.Count - 1
                along.Add(along(k - 1) + Dist(shape(k - 1), shape(k)))
                alongX.Add(alongX(k - 1) + Math.Abs(shape(k).X - shape(k - 1).X))
                alongY.Add(alongY(k - 1) + Math.Abs(shape(k).Y - shape(k - 1).Y))
            Next
            Dim last = shape.Count - 1
            If along(last) < 0.01 Then Return OutlineFail(7)
            Dim shareX = Function(k As Integer) If(alongX(last) > 0.01, alongX(k) / alongX(last), along(k) / along(last))
            Dim shareY = Function(k As Integer) If(alongY(last) > 0.01, alongY(k) / alongY(last), along(k) / along(last))
            Dim placed = Enumerable.Range(0, shape.Count).Select(Function(k) New FlatVertex(shape(k).X + se.X - e0.X + restX * shareX(k), shape(k).Y + se.Y - e0.Y + restY * shareY(k))).ToList()
            Dim skip As New HashSet(Of Integer)(Enumerable.Range(0, count + 1).Select(Function(k) (startIndex + k) Mod n))
            Dim replaced As New List(Of FlatVertex)
            For k = 0 To n - 1
                If k = startIndex Then
                    replaced.AddRange(placed)
                ElseIf Not skip.Contains(k) Then
                    replaced.Add(vertices(k))
                End If
            Next
            ' Pindala võib muutuda ainult nurga suuruse piires (välja lõigatud ruut on kuni 2 × Reach lai).
            Dim oldArea = Math.Abs(outer.SignedArea())
            vertices.Clear()
            vertices.AddRange(replaced)
            If Math.Abs(Math.Abs(outer.SignedArea()) - oldArea) > 4 * (cut.Reach + 3) * (cut.Reach + 3) Then Return OutlineFail(9)
            Return True
        End Function

        Private Shared Function RestoreVTip(outer As FlatLoop, cut As BentCornerCut, bestMap As Func(Of P2, P2)) As Boolean


                Dim c = bestMap(New P2(cut.X, cut.Y))
                Dim reach = cut.Reach + 2
                Dim vertices = outer.Vertices
                Dim n = vertices.Count
                Dim near = Enumerable.Range(0, n).Select(Function(k) Dist(New P2(vertices(k).X, vertices(k).Y), c) <= reach).ToArray()
                If near.All(Function(x) x) OrElse Not near.Any(Function(x) x) Then

                    Return False
                End If
                ' Järjestikuste lähedaste tippude jada (ümber lõpu); kui neid on mitu, siis keskmele lähim.
                Dim runs As New List(Of List(Of Integer))
                Dim startIndex = Array.FindIndex(near, Function(x) Not x)
                Dim current As List(Of Integer) = Nothing
                For step2 = 1 To n
                    Dim k = (startIndex + step2) Mod n
                    If near(k) Then
                        If current Is Nothing Then current = New List(Of Integer) : runs.Add(current)
                        current.Add(k)
                    Else
                        current = Nothing
                    End If
                Next
                Dim run = runs.OrderBy(Function(r) r.Min(Function(k) Dist(New P2(vertices(k).X, vertices(k).Y), c))).First()
                If run.Count < 2 Then

                    Return False
                End If
                Dim before = (run(0) - 1 + n) Mod n, last = run(run.Count - 1), after = (last + 1) Mod n
                ' Sälgu küljed: sirge enne jada (before → run(0)) ja pärast jada (last → after).
                If Math.Abs(vertices(before).Bulge) > 0.000000001 OrElse Math.Abs(vertices(last).Bulge) > 0.000000001 Then

                    Return False
                End If
                Dim a0 = New P2(vertices(before).X, vertices(before).Y), a1 = New P2(vertices(run(0)).X, vertices(run(0)).Y)
                Dim b0 = New P2(vertices(last).X, vertices(last).Y), b1 = New P2(vertices(after).X, vertices(after).Y)
                Dim ux = a1.X - a0.X, uy = a1.Y - a0.Y, vx = b1.X - b0.X, vy = b1.Y - b0.Y
                Dim den = ux * vy - uy * vx
                If Math.Abs(den) < 0.000001 * Math.Sqrt((ux * ux + uy * uy) * (vx * vx + vy * vy)) Then

                    Return False
                End If
                Dim ta = ((b0.X - a0.X) * vy - (b0.Y - a0.Y) * vx) / den
                Dim tip = New P2(a0.X + ux * ta, a0.Y + uy * ta)
                If ta <= 0 OrElse Dist(tip, c) > reach Then

                    Return False
                End If
                ' Uus kontuur: jada asemel üks tipp; pindala peab kasvama (sälgu all olev ruut täitub).
                Dim oldArea = Math.Abs(outer.SignedArea())
                Dim replaced As New List(Of FlatVertex)
                For k = 0 To n - 1
                    If k = run(0) Then
                        replaced.Add(New FlatVertex(tip.X, tip.Y))
                    ElseIf Not run.Contains(k) Then
                        replaced.Add(vertices(k))
                    End If
                Next
                Dim saved = vertices.ToList()
                vertices.Clear()
                vertices.AddRange(replaced)
                If Math.Abs(outer.SignedArea()) <= oldArea Then
                    vertices.Clear()
                    vertices.AddRange(saved)
                    Return False
                End If
                Return True


        End Function

        ' ---------- tükeldamine ja silmused ----------
        Private Sub SplitAndLoop(holes As IEnumerable(Of FlatBlank.Hole), Optional cutouts As IEnumerable(Of List(Of DrawSegment)) = Nothing)
            Dim cuts As New List(Of P2)
            Dim ends As New List(Of (Bend As Integer, A0 As P2, A1 As P2, B0 As P2, B1 As P2))
            For i = 0 To bends.Count - 1
                Dim b = bends(i)
                Dim lx = b.Cx - b.Nx * b.W / 2, ly = b.Cy - b.Ny * b.W / 2
                Dim hx = b.Cx + b.Nx * b.W / 2, hy = b.Cy + b.Ny * b.W / 2
                Dim a0 = New P2(lx + b.Ux * b.Lo0, ly + b.Uy * b.Lo0), a1 = New P2(lx + b.Ux * b.Lo1, ly + b.Uy * b.Lo1)
                Dim b0 = New P2(hx + b.Ux * b.Hi0, hy + b.Uy * b.Hi0), b1 = New P2(hx + b.Ux * b.Hi1, hy + b.Uy * b.Hi1)
                If Not b.LoOpen Then cuts.AddRange({a0, a1})
                If Not b.HiOpen Then cuts.AddRange({b0, b1})
                ends.Add((i, a0, a1, b0, b1))
            Next
            Dim snap = Function(pt As P2) As P2
                           For Each c In cuts
                               If Dist(pt, c) < 0.000001 Then Return c
                           Next
                           Return pt
                       End Function
            For Each p In ring
                Dim fractions As New List(Of Double)
                For Each c In cuts
                    Dim f As Double
                    If p.IsArc Then
                        If Math.Abs(Dist(c, p.C) - p.R) > 0.000001 Then Continue For
                        f = AngleOn(p, Math.Atan2(c.Y - p.C.Y, c.X - p.C.X))
                    Else
                        Dim dx = p.B.X - p.A.X, dy = p.B.Y - p.A.Y
                        f = ((c.X - p.A.X) * dx + (c.Y - p.A.Y) * dy) / (dx * dx + dy * dy)
                        If Dist(p.PointAt(f), c) > 0.000001 Then Continue For
                    End If
                    If f > 0.000000001 AndAlso f < 1 - 0.000000001 Then fractions.Add(f)
                Next
                fractions.Sort()
                Dim prev = 0.0
                For Each f In fractions.Concat({1.0})
                    Dim part = p.Slice(prev, f)
                    If Not part.IsArc Then part = Piece.Line(snap(part.A), snap(part.B))
                    Dim zone = ZoneOf(part.PointAt(0.5))
                    If zone < 0 Then
                        ' Kumer serv painde tsoonis (kaarekujuline detail, kasutaja 18.12.2026): kaare tipp ulatub tsooni servajoonte otstest
                        ' veidi välja. Jupp, mille mõlemad otsad on sama painde tsooni lõikepunktid ja keskkoht tsooni ribas, kuulub paindesse.
                        Dim sliceStart = part.StartPoint(), sliceEnd = part.EndPoint(), middle = part.PointAt(0.5)
                        For Each e In ends
                            Dim bd = bends(e.Bend)
                            Dim corners As New List(Of P2)
                            If Not bd.LoOpen Then corners.AddRange({e.A0, e.A1})
                            If Not bd.HiOpen Then corners.AddRange({e.B0, e.B1})
                            If corners.Any(Function(c) Dist(c, sliceStart) < 0.000001) AndAlso corners.Any(Function(c) Dist(c, sliceEnd) < 0.000001) AndAlso
                                InStrip(bd, (middle.X - bd.Cx) * bd.Nx + (middle.Y - bd.Cy) * bd.Ny, 0.000000001) Then
                                zone = e.Bend
                                Exit For
                            End If
                        Next
                    End If
                    items.Add(New Item With {.Label = zone, .Part = part, .Kind = 0})
                    prev = f
                Next
            Next
            ' 1.28.1 (Jüri 24.12.2026, Painutuse ülevaatus: valtsitud plaadi külgserval on 2,8 mm kõrv; kui suure raadiusega painde
            ' tsoon kõrva katab, jäi silmus lahti). Tsooni ribas olev kontuuri jupp, mis ulatub tsooni otsajoonest väljapoole (kõrv,
            ' aste), sai sildi "tasane", kuigi mõlemal pool seda on paindeosa. Kontuuri lõik sama painde ühest tsooninurgast
            ' järgmiseni, mis ribast ei välju, on tsooni külg tervikuna ja kuulub paindesse.
            Dim ringCount = items.Count
            For Each e In ends
                Dim bd = bends(e.Bend)
                Dim bendIndex = e.Bend
                Dim corners As New List(Of P2)
                If Not bd.LoOpen Then corners.AddRange({e.A0, e.A1})
                If Not bd.HiOpen Then corners.AddRange({e.B0, e.B1})
                If corners.Count = 0 Then Continue For
                Dim atCorner = Function(pt As P2) corners.Any(Function(c) Dist(c, pt) < 0.000001)
                For first = 0 To ringCount - 1
                    If Not atCorner(items(first).Part.StartPoint()) Then Continue For
                    Dim run As New List(Of Integer)
                    Dim k = first
                    Dim whole = False
                    Do
                        Dim candidate = items(k)
                        If candidate.Label <> -1 AndAlso candidate.Label <> bendIndex Then Exit Do
                        Dim steps = If(candidate.Part.IsArc, 8, 2)
                        Dim within = True
                        For j = 0 To steps
                            Dim pt = candidate.Part.PointAt(j / steps)
                            If Not InStrip(bd, (pt.X - bd.Cx) * bd.Nx + (pt.Y - bd.Cy) * bd.Ny, -0.000001) Then
                                within = False
                                Exit For
                            End If
                        Next
                        ' Keskkoht peab olema riba sees: tsooni serval jooksev kontuur on tasase osa piir, mitte tsooni külg.
                        Dim centre = candidate.Part.PointAt(0.5)
                        If Not within OrElse Not InStrip(bd, (centre.X - bd.Cx) * bd.Nx + (centre.Y - bd.Cy) * bd.Ny, 0.000000001) Then Exit Do
                        run.Add(k)
                        If atCorner(candidate.Part.EndPoint()) Then
                            whole = True
                            Exit Do
                        End If
                        k = (k + 1) Mod ringCount
                        If k = first Then Exit Do
                    Loop
                    If whole AndAlso run.Any(Function(j) items(j).Label = -1) Then
                        For Each j In run
                            items(j).Label = bendIndex
                        Next
                    End If
                Next
            Next
            For Each e In ends
                If Not bends(e.Bend).LoOpen Then
                    items.Add(New Item With {.Label = e.Bend, .Part = Piece.Line(e.A0, e.A1), .Kind = 2, .BendIndex = e.Bend})
                    items.Add(New Item With {.Label = -1, .Part = Piece.Line(e.A1, e.A0), .Kind = 2, .BendIndex = e.Bend})
                End If
                If Not bends(e.Bend).HiOpen Then
                    items.Add(New Item With {.Label = e.Bend, .Part = Piece.Line(e.B1, e.B0), .Kind = 2, .BendIndex = e.Bend})
                    items.Add(New Item With {.Label = -1, .Part = Piece.Line(e.B0, e.B1), .Kind = 2, .BendIndex = e.Bend})
                End If
            Next
            For Each hole In holes
                Dim c = New P2(hole.X, hole.Y), r = hole.Diameter / 2
                For Each b In bends
                    Dim s = (c.X - b.Cx) * b.Nx + (c.Y - b.Cy) * b.Ny
                    Dim a = (c.X - b.Cx) * b.Ux + (c.Y - b.Cy) * b.Uy
                    If s > -(b.W / 2 + b.ExtLo) - r AndAlso s < b.W / 2 + b.ExtHi + r AndAlso a >= Math.Min(b.Lo0, b.Hi0) - r AndAlso a <= Math.Max(b.Lo1, b.Hi1) + r Then
                        If Not simplifyCorners Then
                            Throw New InvalidDataException("Ava ⌀" & (2 * r).ToString("0.##", CultureInfo.CurrentCulture) & " on painde tsoonis või selle serval: 3D mudelit ei tehtud.")
                        End If
                        skippedCutouts.Add(New BentSkippedCutout With {.BendX = b.Cx, .BendY = b.Cy, .BendUx = b.Ux, .BendUy = b.Uy, .Segments = New List(Of DrawSegment) From {
                            New DrawSegment With {.IsArc = True, .CX = c.X, .CY = c.Y, .R = r, .A0 = 0, .A1 = Math.PI, .X1 = c.X + r, .Y1 = c.Y, .X2 = c.X - r, .Y2 = c.Y},
                            New DrawSegment With {.IsArc = True, .CX = c.X, .CY = c.Y, .R = r, .A0 = Math.PI, .A1 = 2 * Math.PI, .X1 = c.X - r, .Y1 = c.Y, .X2 = c.X + r, .Y2 = c.Y}}})
                        GoTo NextHole
                    End If
                Next
                ' Ava silmus päripäeva (tasane osa jääb vasakule): kaks poolkaart.
                items.Add(New Item With {.Label = -1, .Part = Piece.Arc(c, r, Math.PI, 0), .Kind = 1})
                items.Add(New Item With {.Label = -1, .Part = Piece.Arc(c, r, 2 * Math.PI, Math.PI), .Kind = 1})
NextHole:
            Next
            ' Muukujulised väljalõiked (aknad, pilud): samuti päripäeva silmus tasases osas; painde tsoonis ei ole lubatud.
            For Each cutout In If(cutouts, Enumerable.Empty(Of List(Of DrawSegment))())
                Dim pieces = ChainPieces(cutout)
                Dim zoneBend As Bend = Nothing
                For Each p In pieces
                    For k = 0 To 8
                        Dim pt = p.PointAt(k / 8)
                        For Each b In bends
                            Dim s = (pt.X - b.Cx) * b.Nx + (pt.Y - b.Cy) * b.Ny
                            Dim a = (pt.X - b.Cx) * b.Ux + (pt.Y - b.Cy) * b.Uy
                            If InStrip(b, s) AndAlso a > Math.Min(b.Lo0, b.Hi0) AndAlso a < Math.Max(b.Lo1, b.Hi1) Then
                                If Not simplifyCorners Then Throw New InvalidDataException("Väljalõige on painde tsoonis: 3D mudelit ei tehtud.")
                                zoneBend = b
                            End If
                        Next
                    Next
                Next
                If zoneBend IsNot Nothing Then
                    ' Kevendussälk vms painde tsoonis: tahkisest välja, töökoja lahtilaotusse joonise järgi tagasi (RestoreCutouts).
                    skippedCutouts.Add(New BentSkippedCutout With {.BendX = zoneBend.Cx, .BendY = zoneBend.Cy, .BendUx = zoneBend.Ux, .BendUy = zoneBend.Uy, .Segments = cutout.ToList()})
                    Continue For
                End If
                If AreaOf(pieces) > 0 Then pieces = pieces.AsEnumerable().Reverse().Select(Function(p) p.Reversed()).ToList()
                For Each p In pieces
                    items.Add(New Item With {.Label = -1, .Part = p, .Kind = 1})
                Next
            Next

            ' Silmused sildi kaupa: lõpp → järgmise algus.
            Dim used(items.Count - 1) As Boolean
            Dim key = Function(pt As P2) As (Long, Long)
                          Return (CLng(Math.Round(pt.X * 1000000.0)), CLng(Math.Round(pt.Y * 1000000.0)))
                      End Function
            For Each label In items.Select(Function(it) it.Label).Distinct().OrderBy(Function(l) l).ToList()
                Dim idx = Enumerable.Range(0, items.Count).Where(Function(k) items(k).Label = label).ToList()
                Dim starts As New Dictionary(Of (Long, Long), List(Of Integer))
                For Each k In idx
                    Dim sk = key(items(k).Part.StartPoint())
                    If Not starts.ContainsKey(sk) Then starts(sk) = New List(Of Integer)
                    starts(sk).Add(k)
                Next
                Dim loopsOfLabel As New List(Of List(Of Integer))
                For Each k In idx
                    If used(k) Then Continue For
                    Dim chain As New List(Of Integer) From {k}
                    used(k) = True
                    Do
                        Dim tail = key(items(chain(chain.Count - 1)).Part.EndPoint())
                        If tail.Equals(key(items(chain(0)).Part.StartPoint())) Then Exit Do
                        Dim candidates As List(Of Integer) = Nothing
                        If Not starts.TryGetValue(tail, candidates) Then
                            Dim openEnd = items(chain(chain.Count - 1)).Part.EndPoint()
                            If Environment.GetEnvironmentVariable("LM_DEBUG") = "1" Then
                                For Each it In items
                                    If Dist(it.Part.StartPoint(), openEnd) < 12 OrElse Dist(it.Part.EndPoint(), openEnd) < 12 Then
                                        Console.WriteLine("   item L" & it.Label & " K" & it.Kind & If(it.Part.IsArc, " ARC R" & it.Part.R.ToString("0.###", CultureInfo.InvariantCulture), " LINE") & " " & it.Part.StartPoint().X.ToString("0.####", CultureInfo.InvariantCulture) & "," & it.Part.StartPoint().Y.ToString("0.####", CultureInfo.InvariantCulture) & " -> " & it.Part.EndPoint().X.ToString("0.####", CultureInfo.InvariantCulture) & "," & it.Part.EndPoint().Y.ToString("0.####", CultureInfo.InvariantCulture))
                                    End If
                                Next
                            End If
                            Throw New InvalidDataException("Kontuuri silmus jäi lahti (painde tsoonis " & label.ToString(CultureInfo.InvariantCulture) & ", koht " &
                                openEnd.X.ToString("0.##", CultureInfo.InvariantCulture) & "; " & openEnd.Y.ToString("0.##", CultureInfo.InvariantCulture) & ")." & OpenLoopHint(openEnd))
                        End If
                        Dim nextItem = candidates.FirstOrDefault(Function(j) Not used(j), -1)
                        If nextItem < 0 Then
                            Dim stuck = items(chain(chain.Count - 1)).Part.EndPoint()
                            If Environment.GetEnvironmentVariable("LM_DEBUG") = "1" Then
                                Console.WriteLine("   stuck label " & label & " chain=" & chain.Count)
                                For Each it In items
                                    If Dist(it.Part.StartPoint(), stuck) < 8 OrElse Dist(it.Part.EndPoint(), stuck) < 8 Then
                                        Console.WriteLine("   item L" & it.Label & " K" & it.Kind & If(it.Part.IsArc, " ARC", " LINE") & " " & it.Part.StartPoint().X.ToString("0.####", CultureInfo.InvariantCulture) & "," & it.Part.StartPoint().Y.ToString("0.####", CultureInfo.InvariantCulture) & " -> " & it.Part.EndPoint().X.ToString("0.####", CultureInfo.InvariantCulture) & "," & it.Part.EndPoint().Y.ToString("0.####", CultureInfo.InvariantCulture))
                                    End If
                                Next
                            End If
                            Throw New InvalidDataException("Kontuuri silmus jäi lahti (koht " & stuck.X.ToString("0.##", CultureInfo.InvariantCulture) & "; " & stuck.Y.ToString("0.##", CultureInfo.InvariantCulture) & ")." & OpenLoopHint(stuck))
                        End If
                        chain.Add(nextItem)
                        used(nextItem) = True
                    Loop
                    loopsOfLabel.Add(chain)
                Next
                Dim partsOf = Function(l As List(Of Integer)) l.Select(Function(j) items(j).Part)
                Dim outers = loopsOfLabel.Where(Function(l) AreaOf(partsOf(l)) > 0).ToList()
                Dim inners = loopsOfLabel.Where(Function(l) AreaOf(partsOf(l)) <= 0).ToList()
                For Each o In outers
                    Dim reg As New Region With {.Label = label, .Outer = o, .Area = AreaOf(partsOf(o))}
                    For Each h In inners
                        If Inside(items(h(0)).Part.StartPoint(), partsOf(o)) Then reg.Holes.Add(h)
                    Next
                    For Each j In o
                        If items(j).Kind = 2 Then reg.Bends.Add(items(j).BendIndex)
                    Next
                    If label < 0 Then flats.Add(reg) Else zones.Add(reg)
                Next
            Next
        End Sub

        ''' <summary>1.28.1: lahtiseks jäänud silmuse teate selgitus kasutajale – milline paine selles kohas on ja kui lai on selle
        ''' tsoon lahtilaotusel (suure raadiusega painde tsoon on sadu millimeetreid lai ja võib katta teise painde või kontuuri osa).</summary>
        Private Function OpenLoopHint(pt As P2) As String
            Dim near = bends.Where(Function(b)
                                       Dim vx = pt.X - b.Cx, vy = pt.Y - b.Cy
                                       Dim s = vx * b.Nx + vy * b.Ny, a = vx * b.Ux + vy * b.Uy
                                       Return Math.Abs(s) <= b.W / 2 + b.ExtLo + b.ExtHi + 1 AndAlso a >= -(b.Half + b.W) AndAlso a <= b.Half + b.W
                                   End Function).ToList()
            Dim name = Function(b As Bend) "R" & b.R.ToString("0.#", CultureInfo.CurrentCulture) & " (" & (b.Beta * 180 / Math.PI).ToString("0.##", CultureInfo.CurrentCulture) &
                           "°, tsooni laius lahtilaotusel " & b.W.ToString("0.#", CultureInfo.CurrentCulture) & " mm)"
            If near.Count = 0 Then
                ' Koht ei ole ühegi painde tsoonis (nt tsooni serv lõikab sälku ja selle taga on kaks eraldi tasast tükki): nimetatakse
                ' lähim paine, et kasutaja teaks, kust otsida.
                Dim closest = bends.OrderBy(Function(b)
                                                Dim vx = pt.X - b.Cx, vy = pt.Y - b.Cy
                                                Dim s = vx * b.Nx + vy * b.Ny, a = vx * b.Ux + vy * b.Uy
                                                Dim ds = Math.Max(0, Math.Max(-(b.W / 2 + b.ExtLo) - s, s - (b.W / 2 + b.ExtHi)))
                                                Dim da = Math.Max(0, Math.Abs(a) - b.Half)
                                                Return ds * ds + da * da
                                            End Function).FirstOrDefault()
                If closest Is Nothing Then Return ""
                Return " Lähim paine: " & name(closest) & ". Kontrolli painde raadiust, nurka ja asukohta."
            End If
            If near.Count > 1 Then
                Return " Selles kohas kattuvad kahe painde tsoonid: " & String.Join(" / ", near.Take(2).Select(name)) & ". Üks koht ei saa olla kahes paindes. Kontrolli raadiusi ja nurki."
            End If
            Return " Selles kohas lõikab painde tsoon kontuuri nii, et paindeosa ja tasast osa ei saa eraldada: " & name(near(0)) & ". Kontrolli painde raadiust, nurka ja asukohta."
        End Function

        ' ---------- puu: põhiosa → paine → osa ----------
        Private Sub BuildTree()
            If flats.Count = 0 Then Throw New InvalidDataException("Tasaseid osi ei leitud.")
            Dim root = RootRegion()
            root.Path = New List(Of Integer)
            Dim queue As New Queue(Of Region)
            queue.Enqueue(root)
            Do While queue.Count > 0
                Dim parentPart = queue.Dequeue()
                For Each bi In parentPart.Bends
                    Dim b = bends(bi)
                    If b.HasParent Then Continue For
                    b.HasParent = True
                    ' Telg nii, et vanem osa jääb -n poolele. 1.39.1: poole näitab vanema osa oma painde serv; enne võeti kontuuri esimene
                    ' serv, mis kitsama seina kõrval (leevendus) võib olla painde keskjoonest teisel pool – siis volditi sein vale joone ümber.
                    Dim border = parentPart.Outer.Concat(parentPart.Holes.SelectMany(Function(hole) hole)).FirstOrDefault(Function(j) items(j).Kind = 2 AndAlso items(j).BendIndex = bi, -1)
                    Dim probe = items(If(border >= 0, border, parentPart.Outer.First(Function(j) items(j).Kind = 0))).Part.PointAt(0.5)
                    If (probe.X - b.Cx) * b.Nx + (probe.Y - b.Cy) * b.Ny > 0 Then
                        b.Ux = -b.Ux : b.Uy = -b.Uy
                        b.Nx = -b.Uy : b.Ny = b.Ux
                    End If
                    b.Path = New List(Of Integer)(parentPart.Path)
                    For Each child In flats
                        If child.Path Is Nothing AndAlso child.Bends.Contains(bi) Then
                            child.Path = parentPart.Path.Concat({bi}).ToList()
                            queue.Enqueue(child)
                        End If
                    Next
                Next
            Loop
            If flats.Any(Function(f) f.Path Is Nothing) OrElse bends.Any(Function(b) Not b.HasParent) Then
                Throw New InvalidDataException("Kõik detaili osad ei ole painetega seotud (ristuvad või katkised painded).")
            End If
        End Sub

        Private Function Rigid(b As Bend, p As V) As V
            Dim vx = p.X - b.Cx, vy = p.Y - b.Cy
            Dim a = vx * b.Ux + vy * b.Uy, s = vx * b.Nx + vy * b.Ny, zz = p.Z * b.Sg, h = t / 2 + b.R
            Dim sp = -b.W / 2 + (h - zz) * Math.Sin(b.Beta) + (s - b.W / 2) * Math.Cos(b.Beta)
            Dim zp = h - (h - zz) * Math.Cos(b.Beta) + (s - b.W / 2) * Math.Sin(b.Beta)
            Return New V(b.Cx + b.Ux * a + b.Nx * sp, b.Cy + b.Uy * a + b.Ny * sp, zp * b.Sg)
        End Function

        Private Shared Function RigidDir(b As Bend, d As V) As V
            Dim a = d.X * b.Ux + d.Y * b.Uy, s = d.X * b.Nx + d.Y * b.Ny, zz = d.Z * b.Sg
            Dim sp = s * Math.Cos(b.Beta) - zz * Math.Sin(b.Beta)
            Dim zp = zz * Math.Cos(b.Beta) + s * Math.Sin(b.Beta)
            Return New V(b.Ux * a + b.Nx * sp, b.Uy * a + b.Ny * sp, zp * b.Sg)
        End Function

        Private Function ArcMap(b As Bend, x As Double, y As Double, z As Double) As V
            Dim vx = x - b.Cx, vy = y - b.Cy
            Dim a = vx * b.Ux + vy * b.Uy, s = vx * b.Nx + vy * b.Ny, zz = z * b.Sg, h = t / 2 + b.R
            Dim th = (s + b.W / 2) / b.Rho, r = h - zz
            Dim sp = -b.W / 2 + r * Math.Sin(th), zp = h - r * Math.Cos(th)
            Return New V(b.Cx + b.Ux * a + b.Nx * sp, b.Cy + b.Uy * a + b.Ny * sp, zp * b.Sg)
        End Function

        Private Function UpChain(path As List(Of Integer), p As V) As V
            For i = path.Count - 1 To 0 Step -1
                p = Rigid(bends(path(i)), p)
            Next
            Return p
        End Function

        Private Function UpDir(path As List(Of Integer), d As V) As V
            For i = path.Count - 1 To 0 Step -1
                d = RigidDir(bends(path(i)), d)
            Next
            Return d
        End Function

        ' ---------- tipud, servad, tahud ----------
        Private Function VertexId(pt As P2, layer As Integer, mapper As Func(Of Double, Double, Double, V)) As Integer
            Dim k = (CLng(Math.Round(pt.X * 1000000.0)), CLng(Math.Round(pt.Y * 1000000.0)), layer)
            Dim found As Integer
            If vertexIds.TryGetValue(k, found) Then Return found
            found = vertexPos.Count
            vertexIds.Add(k, found)
            vertexPos.Add(mapper(pt.X, pt.Y, If(layer > 0, t / 2, -t / 2)))
            Return found
        End Function

        Private Function LineEdge(va As Integer, vb As Integer) As (Edge As Integer, Sense As Boolean)
            Dim k = "L" & Math.Min(va, vb).ToString(CultureInfo.InvariantCulture) & "_" & Math.Max(va, vb).ToString(CultureInfo.InvariantCulture)
            Dim id As Integer
            If Not edgeKeys.TryGetValue(k, id) Then
                id = edgeDefs.Count
                edgeKeys.Add(k, id)
                edgeDefs.Add(New EdgeDef With {.V0 = va, .V1 = vb})
            End If
            Return (id, edgeDefs(id).V0 = va)
        End Function

        Private Function PieceUses(p As Piece, layer As Integer, mapper As Func(Of Double, Double, Double, V), path As List(Of Integer)) As List(Of (Edge As Integer, Sense As Boolean))
            Dim vs = VertexId(p.StartPoint(), layer, mapper), ve = VertexId(p.EndPoint(), layer, mapper)
            If Not p.IsArc Then Return New List(Of (Edge As Integer, Sense As Boolean)) From {LineEdge(vs, ve)}
            Dim ccw = p.T1 > p.T0
            Dim a = If(ccw, vs, ve), b = If(ccw, ve, vs)
            Dim k = "C" & a.ToString(CultureInfo.InvariantCulture) & "_" & b.ToString(CultureInfo.InvariantCulture) & "_" &
                Math.Round(p.C.X, 6).ToString(CultureInfo.InvariantCulture) & "_" & Math.Round(p.C.Y, 6).ToString(CultureInfo.InvariantCulture)
            Dim id As Integer
            If Not edgeKeys.TryGetValue(k, id) Then
                id = edgeDefs.Count
                edgeKeys.Add(k, id)
                edgeDefs.Add(New EdgeDef With {.IsCircle = True, .V0 = a, .V1 = b, .Radius = p.R,
                    .Center = mapper(p.C.X, p.C.Y, If(layer > 0, t / 2, -t / 2)), .Axis = UpDir(path, New V(0, 0, 1)), .Ref = UpDir(path, New V(1, 0, 0))})
            End If
            Return New List(Of (Edge As Integer, Sense As Boolean)) From {(id, ccw)}
        End Function

        Private Function Samples(k As Integer) As List(Of P2)
            Dim cached As List(Of P2) = Nothing
            If sampleCache.TryGetValue(k, cached) Then Return cached
            Dim p = items(k).Part, b = bends(items(k).Label)
            Dim s0 = (p.StartPoint().X - b.Cx) * b.Nx + (p.StartPoint().Y - b.Cy) * b.Ny
            Dim s1 = (p.EndPoint().X - b.Cx) * b.Nx + (p.EndPoint().Y - b.Cy) * b.Ny
            Dim span = Math.Abs(s1 - s0) / b.Rho
            If p.IsArc Then span = Math.Max(span, Math.Abs(p.T1 - p.T0))
            Dim n = Math.Max(1, CInt(Math.Ceiling(span / (StepDegrees * Math.PI / 180))))
            Dim pts As New List(Of P2) From {p.StartPoint()}
            For j = 1 To n - 1
                pts.Add(p.PointAt(j / n))
            Next
            pts.Add(p.EndPoint())
            sampleCache(k) = pts
            Return pts
        End Function

        Private Function LoopUses(loopItems As List(Of Integer), layer As Integer, mapper As Func(Of Double, Double, Double, V),
                                  path As List(Of Integer), inZone As Boolean) As List(Of (Edge As Integer, Sense As Boolean))
            Dim uses As New List(Of (Edge As Integer, Sense As Boolean))
            For Each k In loopItems
                If inZone AndAlso items(k).Kind = 0 Then
                    Dim pts = Samples(k)
                    For j = 0 To pts.Count - 2
                        uses.Add(LineEdge(VertexId(pts(j), layer, mapper), VertexId(pts(j + 1), layer, mapper)))
                    Next
                Else
                    uses.AddRange(PieceUses(items(k).Part, layer, mapper, path))
                End If
            Next
            If layer < 0 Then
                uses.Reverse()
                uses = uses.Select(Function(u) (Edge:=u.Edge, Sense:=Not u.Sense)).ToList()
            End If
            Return uses
        End Function

        Private Sub BuildFaces()
            For Each f In flats
                Dim part = f
                Dim mapper As Func(Of Double, Double, Double, V) = Function(x, y, z) UpChain(part.Path, New V(x, y, z))
                For Each layer In {1, -1}
                    Dim face As New FaceDef With {.Origin = mapper(0, 0, layer * t / 2), .Axis = UpDir(part.Path, New V(0, 0, layer)), .Ref = UpDir(part.Path, New V(1, 0, 0))}
                    For Each l In {part.Outer}.Concat(part.Holes)
                        face.Loops.Add(LoopUses(l, layer, mapper, part.Path, False))
                    Next
                    faceDefs.Add(face)
                Next
                For Each l In {part.Outer}.Concat(part.Holes)
                    For Each k In l
                        If items(k).Kind = 2 Then Continue For
                        Dim p = items(k).Part
                        Dim s = p.StartPoint(), e = p.EndPoint()
                        Dim uses As New List(Of (Edge As Integer, Sense As Boolean)) From {LineEdge(VertexId(s, 1, mapper), VertexId(s, -1, mapper))}
                        uses.AddRange(PieceUses(p, -1, mapper, part.Path))
                        uses.Add(LineEdge(VertexId(e, -1, mapper), VertexId(e, 1, mapper)))
                        Dim top = PieceUses(p, 1, mapper, part.Path)
                        top.Reverse()
                        uses.AddRange(top.Select(Function(u) (Edge:=u.Edge, Sense:=Not u.Sense)))
                        Dim side As FaceDef
                        If p.IsArc Then
                            side = New FaceDef With {.IsCylinder = True, .Origin = mapper(p.C.X, p.C.Y, 0), .Axis = UpDir(part.Path, New V(0, 0, 1)),
                                .Ref = UpDir(part.Path, New V(1, 0, 0)), .Radius = p.R, .SameSense = p.T1 > p.T0}
                        Else
                            Dim dx = e.X - s.X, dy = e.Y - s.Y, dl = Math.Sqrt(dx * dx + dy * dy)
                            side = New FaceDef With {.Origin = vertexPos(VertexId(s, 1, mapper)), .Axis = UpDir(part.Path, New V(dy / dl, -dx / dl, 0)),
                                .Ref = UpDir(part.Path, New V(dx / dl, dy / dl, 0))}
                        End If
                        side.Loops.Add(uses)
                        faceDefs.Add(side)
                    Next
                Next
            Next
            For Each z In zones
                Dim b = bends(z.Label)
                Dim label = z.Label
                Dim mapper As Func(Of Double, Double, Double, V) = Function(x, y, zz) UpChain(bends(label).Path, ArcMap(bends(label), x, y, zz))
                Dim h = t / 2 + b.R
                Dim axisPoint = UpChain(b.Path, New V(b.Cx - b.Nx * b.W / 2, b.Cy - b.Ny * b.W / 2, b.Sg * h))
                Dim axisDir = UpDir(b.Path, New V(b.Ux, b.Uy, 0)), refDir = UpDir(b.Path, New V(b.Nx, b.Ny, 0))
                For Each layer In {1, -1}
                    Dim face As New FaceDef With {.IsCylinder = True, .Origin = axisPoint, .Axis = axisDir, .Ref = refDir,
                        .Radius = h - b.Sg * layer * t / 2, .SameSense = (layer > 0) = (b.Sg < 0)}
                    For Each l In {z.Outer}.Concat(z.Holes)
                        face.Loops.Add(LoopUses(l, layer, mapper, b.Path, True))
                    Next
                    faceDefs.Add(face)
                Next
                For Each l In {z.Outer}.Concat(z.Holes)
                    For Each k In l
                        If items(k).Kind <> 0 Then Continue For
                        Dim pts = Samples(k)
                        For j = 0 To pts.Count - 2
                            Dim at = VertexId(pts(j), 1, mapper), ab = VertexId(pts(j), -1, mapper)
                            Dim bt = VertexId(pts(j + 1), 1, mapper), bb = VertexId(pts(j + 1), -1, mapper)
                            For Each tri In {New Integer() {at, ab, bb}, New Integer() {at, bb, bt}}
                                Dim p0 = vertexPos(tri(0)), p1 = vertexPos(tri(1)), p2 = vertexPos(tri(2))
                                Dim normal = (p1 - p0).Cross(p2 - p0)
                                If normal.Length() < 0.000000000001 Then Continue For
                                Dim face As New FaceDef With {.Origin = p0, .Axis = normal.Unit(), .Ref = (p1 - p0).Unit()}
                                face.Loops.Add(New List(Of (Edge As Integer, Sense As Boolean)) From {LineEdge(tri(0), tri(1)), LineEdge(tri(1), tri(2)), LineEdge(tri(2), tri(0))})
                                faceDefs.Add(face)
                            Next
                        Next
                    Next
                Next
            Next
        End Sub

        ' ---------- 3D-vaate võrk ----------

        ''' <summary>Painutatud detaili kolmnurkvõrk 3D-vaatele: sama osade jaotus ja voltimine mis STEP-is (painded, mis ei ulatu üle
        ''' kogu detaili, ristuvad painded nurgasälguga, väljalõiked). Ristuvate painete kattuv nurk on võrgus välja lõigatud.</summary>
        Public Shared Function BuildMesh(contour As IEnumerable(Of DrawSegment), holes As IEnumerable(Of FlatBlank.Hole),
                                         marks As IEnumerable(Of DrawingBendMark), thickness As Double,
                                         Optional cutouts As IEnumerable(Of List(Of DrawSegment)) = Nothing) As BentMesh
            If Not (thickness > 0) Then Throw New ArgumentException("Paksus peab olema suurem kui 0.", NameOf(thickness))
            Dim builder As New BentSolidStep(thickness) With {.simplifyCorners = True}
            builder.ReadContour(contour)
            builder.ReadBends(marks)
            builder.SplitAndLoop(holes, cutouts)
            builder.BuildTree()
            Return builder.Tessellate()
        End Function

        ' Painde tsooni ribade samm võrgus (kraadi).
        Private Const MeshStepDegrees As Double = 6

        Private Function LoopPoints(loopItems As List(Of Integer), inZone As Boolean) As List(Of P2)
            Dim pts As New List(Of P2)
            For Each k In loopItems
                Dim p = items(k).Part
                If inZone AndAlso items(k).Kind = 0 Then
                    Dim s = Samples(k)
                    pts.AddRange(s.Take(s.Count - 1))
                ElseIf p.IsArc Then
                    Dim n = Math.Max(2, CInt(Math.Ceiling(Math.Abs(p.T1 - p.T0) / (10 * Math.PI / 180))))
                    For j = 0 To n - 1
                        pts.Add(p.PointAt(j / n))
                    Next
                Else
                    pts.Add(p.StartPoint())
                End If
            Next
            Return pts
        End Function

        Private Function Tessellate() As BentMesh
            Dim mesh As New BentMesh
            Dim ids As New Dictionary(Of (Long, Long, Integer), Integer)
            Dim vertex = Function(pt As P2, layer As Integer, mapper As Func(Of Double, Double, Double, V)) As Integer
                             Dim key = (CLng(Math.Round(pt.X * 100000.0)), CLng(Math.Round(pt.Y * 100000.0)), layer)
                             Dim found As Integer
                             If ids.TryGetValue(key, found) Then Return found
                             found = mesh.Vertices.Count
                             ids.Add(key, found)
                             Dim v3 = mapper(pt.X, pt.Y, layer * t / 2)
                             mesh.Vertices.Add({v3.X, v3.Y, v3.Z})
                             Return found
                         End Function
            Dim addTriangle = Sub(a As Integer, b As Integer, c As Integer, side As SByte)
                                  If a = b OrElse b = c OrElse a = c Then Return
                                  mesh.Triangles.Add({a, b, c})
                                  mesh.Sides.Add(side)
                              End Sub
            Dim regions = flats.Select(Function(f) (Region:=f, Zone:=False)).Concat(zones.Select(Function(z) (Region:=z, Zone:=True))).ToList()
            For Each entry In regions
                Dim reg = entry.Region
                Dim inZone = entry.Zone
                Dim mapper As Func(Of Double, Double, Double, V)
                If inZone Then
                    Dim label = reg.Label
                    mapper = Function(x, y, zz) UpChain(bends(label).Path, ArcMap(bends(label), x, y, zz))
                Else
                    Dim path = reg.Path
                    mapper = Function(x, y, zz) UpChain(path, New V(x, y, zz))
                End If
                ' Pealis- ja alumine pind kolmnurkadeks. Tasane osa (võib olla auke ja aknaid): ribadeks tippude x järgi, iga riba sees
                ' servade vahel paaris-paaritu reegliga trapetsid — sildu ei ole vaja. Painde tsoon (auke ei ole): kõrvade lõikamine.
                Dim tris As List(Of P2())
                If inZone Then
                    Dim poly = BentModelBuilder.Dedupe(LoopPoints(reg.Outer, True).Select(Function(p) New Double() {p.X, p.Y}).ToList(), 0.000001)
                    If poly.Count < 3 Then Continue For
                    Dim raw = BentModelBuilder.EarClip(poly)
                    tris = New List(Of P2())
                    For i = 0 To raw.Count - 1 Step 6
                        tris.Add({New P2(raw(i), raw(i + 1)), New P2(raw(i + 2), raw(i + 3)), New P2(raw(i + 4), raw(i + 5))})
                    Next
                Else
                    tris = SlabTriangles({reg.Outer}.Concat(reg.Holes).Select(Function(l) LoopPoints(l, False)).ToList())
                End If
                If inZone Then
                    ' Painde tsoon ribadeks, et kaar oleks näha.
                    Dim b = bends(reg.Label)
                    Dim n = Math.Max(2, CInt(Math.Ceiling(b.Beta / (MeshStepDegrees * Math.PI / 180))))
                    For j = 1 To n - 1
                        Dim s0 = -b.W / 2 + b.W * j / n
                        Dim split As New List(Of P2())
                        For Each tri In tris
                            SplitTriangle(tri, b, s0, split)
                        Next
                        tris = split
                    Next
                End If
                For Each tri In tris
                    Dim top = tri.Select(Function(p) vertex(p, 1, mapper)).ToArray()
                    Dim bottom = tri.Select(Function(p) vertex(p, -1, mapper)).ToArray()
                    addTriangle(top(0), top(1), top(2), 1)
                    addTriangle(bottom(0), bottom(2), bottom(1), -1)
                Next
                ' Küljed: kontuuri ja avade servad (mitte painde piirjooned, need on naaberosaga ühised).
                For Each l In {reg.Outer}.Concat(reg.Holes)
                    For Each k In l
                        If items(k).Kind = 2 Then Continue For
                        Dim pts As New List(Of P2)
                        If inZone AndAlso items(k).Kind = 0 Then
                            pts.AddRange(Samples(k))
                        ElseIf items(k).Part.IsArc Then
                            Dim p = items(k).Part
                            Dim n = Math.Max(2, CInt(Math.Ceiling(Math.Abs(p.T1 - p.T0) / (10 * Math.PI / 180))))
                            For j = 0 To n
                                pts.Add(p.PointAt(j / n))
                            Next
                        Else
                            pts.Add(items(k).Part.StartPoint())
                            pts.Add(items(k).Part.EndPoint())
                        End If
                        For j = 0 To pts.Count - 2
                            Dim pb = vertex(pts(j), -1, mapper), qb = vertex(pts(j + 1), -1, mapper)
                            Dim qt = vertex(pts(j + 1), 1, mapper), pt = vertex(pts(j), 1, mapper)
                            addTriangle(pb, qb, qt, 0)
                            addTriangle(pb, qt, pt, 0)
                        Next
                    Next
                Next
            Next
            If mesh.Triangles.Count = 0 Then Throw New InvalidDataException("3D-vaate võrk jäi tühjaks.")
            Dim used As New Dictionary(Of Long, Integer)
            For Each tri In mesh.Triangles
                For i = 0 To 2
                    Dim u = tri(i), w = tri((i + 1) Mod 3)
                    Dim edgeKey = CLng(Math.Min(u, w)) * 100000000L + Math.Max(u, w)
                    used(edgeKey) = If(used.ContainsKey(edgeKey), used(edgeKey), 0) + 1
                Next
            Next
            ' Ribade servadel on tasase osa ja naaberosa tipud eri kohtades (T-ühendused): võrk on vaatamiseks, mitte veekindel.
            mesh.OpenEdges = used.Values.Where(Function(c) c <> 2).Count()
            If cornerCuts.Count > 0 Then mesh.Notes.Add("Ristuvate painete nurgad on 3D-vaates lihtsustatud (nurgasälgu all väike ruut puudu).")
            Return mesh
        End Function

        ''' <summary>Silmuste (välimine ja augud) sisemus kolmnurkadeks: ribad tippude x-koordinaatide vahel, iga riba sees servad
        ''' järjestatakse ja paaris-paaritu reegli järgi tehakse trapetsid. Uued tipud on ainult servadel.</summary>
        Private Shared Function SlabTriangles(loops As List(Of List(Of P2))) As List(Of P2())
            Dim edges As New List(Of (Lo As P2, Hi As P2))
            For Each l In loops
                For i = 0 To l.Count - 1
                    Dim p = l(i), q = l((i + 1) Mod l.Count)
                    If p.X = q.X Then Continue For
                    edges.Add(If(p.X < q.X, (p, q), (q, p)))
                Next
            Next
            Dim yAt = Function(e As (Lo As P2, Hi As P2), x As Double) As Double
                          If x = e.Lo.X Then Return e.Lo.Y
                          If x = e.Hi.X Then Return e.Hi.Y
                          Return e.Lo.Y + (e.Hi.Y - e.Lo.Y) * (x - e.Lo.X) / (e.Hi.X - e.Lo.X)
                      End Function
            Dim xs = loops.SelectMany(Function(l) l.Select(Function(p) p.X)).Distinct().OrderBy(Function(x) x).ToList()
            Dim result As New List(Of P2())
            For i = 0 To xs.Count - 2
                Dim x0 = xs(i), x1 = xs(i + 1)
                If x1 - x0 < 0.000000001 Then Continue For
                Dim xm = (x0 + x1) / 2
                Dim crossing = edges.Where(Function(e) e.Lo.X <= x0 AndAlso e.Hi.X >= x1).OrderBy(Function(e) yAt(e, xm)).ToList()
                For k = 0 To crossing.Count - 2 Step 2
                    Dim lower = crossing(k), upper = crossing(k + 1)
                    Dim a = New P2(x0, yAt(lower, x0)), b = New P2(x1, yAt(lower, x1)), c = New P2(x1, yAt(upper, x1)), d = New P2(x0, yAt(upper, x0))
                    If Math.Abs(c.Y - b.Y) > 0.000000001 Then result.Add({a, b, c})
                    If Math.Abs(d.Y - a.Y) > 0.000000001 Then result.Add({a, c, d})
                Next
            Next
            Return result
        End Function

        ''' <summary>Kolmnurk tükkideks joonega s = s0 (painde ristisuunas).</summary>
        Private Shared Sub SplitTriangle(tri As P2(), b As Bend, s0 As Double, result As List(Of P2()))
            Dim d = tri.Select(Function(p) (p.X - b.Cx) * b.Nx + (p.Y - b.Cy) * b.Ny - s0).ToArray()
            Dim pos = d.Count(Function(x) x > 0.0000001), neg = d.Count(Function(x) x < -0.0000001)
            If pos = 0 OrElse neg = 0 Then
                result.Add(tri)
                Return
            End If
            ' Tipp, mis on üksi ühel pool (või joonel).
            Dim lone = -1
            For i = 0 To 2
                Dim others = {d((i + 1) Mod 3), d((i + 2) Mod 3)}
                If (d(i) > 0.0000001 AndAlso others.All(Function(x) x <= 0.0000001)) OrElse (d(i) < -0.0000001 AndAlso others.All(Function(x) x >= -0.0000001)) Then lone = i : Exit For
            Next
            If lone < 0 Then
                result.Add(tri)
                Return
            End If
            Dim a = tri(lone), p1 = tri((lone + 1) Mod 3), p2 = tri((lone + 2) Mod 3)
            Dim da = d(lone), d1 = d((lone + 1) Mod 3), d2 = d((lone + 2) Mod 3)
            Dim cut = Function(p As P2, q As P2, dp As Double, dq As Double) As P2
                          Dim f = dp / (dp - dq)
                          Return New P2(p.X + (q.X - p.X) * f, p.Y + (q.Y - p.Y) * f)
                      End Function
            If Math.Abs(d1) <= 0.0000001 Then
                Dim m2 = cut(a, p2, da, d2)
                result.Add({a, p1, m2}) : result.Add({p1, p2, m2})
            ElseIf Math.Abs(d2) <= 0.0000001 Then
                Dim m1 = cut(a, p1, da, d1)
                result.Add({a, m1, p2}) : result.Add({m1, p1, p2})
            Else
                Dim m1 = cut(a, p1, da, d1), m2 = cut(a, p2, da, d2)
                result.Add({a, m1, m2}) : result.Add({m1, p1, p2}) : result.Add({m1, p2, m2})
            End If
        End Sub

        ' Iga serv peab olema täpselt kahel tahul vastassuunas, muidu ei ole keha suletud.
        Private Sub CheckClosed()
            Dim count As New Dictionary(Of Integer, List(Of Boolean))
            For Each f In faceDefs
                For Each l In f.Loops
                    For Each u In l
                        If Not count.ContainsKey(u.Edge) Then count(u.Edge) = New List(Of Boolean)
                        count(u.Edge).Add(u.Sense)
                    Next
                Next
            Next
            Dim bad = count.Values.Where(Function(v) v.Count <> 2 OrElse v(0) = v(1)).Count()
            If bad > 0 Then Throw New InvalidDataException("3D mudeli pind ei sulgunud (" & bad.ToString(CultureInfo.InvariantCulture) & " serva). STEP-i ei kirjutatud.")
        End Sub

        ' ---------- STEP ----------
        Private Shared Function Num(value As Double) As String
            If Math.Abs(value) < 0.000000001 Then Return "0."
            Return value.ToString("0.0#########", CultureInfo.InvariantCulture)
        End Function

        Private Sub WriteFile(fileName As String, partName As String)
            Dim name = If(String.IsNullOrWhiteSpace(partName), "Detail", partName.Replace("'", ""))
            Dim lines As New List(Of String)
            Dim n = 0
            Dim add = Function(text As String) As Integer
                          n += 1
                          lines.Add("#" & n.ToString(CultureInfo.InvariantCulture) & "=" & text & ";")
                          Return n
                      End Function
            Dim r = Function(id As Integer) "#" & id.ToString(CultureInfo.InvariantCulture)
            Dim point = Function(p As V) add("CARTESIAN_POINT('',(" & Num(p.X) & "," & Num(p.Y) & "," & Num(p.Z) & "))")
            Dim direction = Function(d As V)
                                Dim u = d.Unit()
                                Return add("DIRECTION('',(" & Num(u.X) & "," & Num(u.Y) & "," & Num(u.Z) & "))")
                            End Function
            Dim placement = Function(origin As V, axis As V, refDir As V)
                                Dim z = axis.Unit()
                                Dim d = refDir.Dot(z)
                                Dim x = New V(refDir.X - z.X * d, refDir.Y - z.Y * d, refDir.Z - z.Z * d)
                                If x.Length() < 0.000001 Then x = If(Math.Abs(z.X) < 0.9, New V(1, 0, 0), New V(0, 1, 0)).Cross(z)
                                Return add("AXIS2_PLACEMENT_3D(''," & r(point(origin)) & "," & r(direction(z)) & "," & r(direction(x)) & ")")
                            End Function
            Dim unused As Integer
            Dim ac = add("APPLICATION_CONTEXT('configuration controlled 3d designs of mechanical parts and assemblies')")
            unused = add("APPLICATION_PROTOCOL_DEFINITION('international standard','config_control_design',1994," & r(ac) & ")")
            Dim mc = add("MECHANICAL_CONTEXT('none'," & r(ac) & ",'mechanical')")
            Dim pr = add("PRODUCT('" & name & "','" & name & "',''," & "(" & r(mc) & "))")
            unused = add("PRODUCT_RELATED_PRODUCT_CATEGORY('part',$,(" & r(pr) & "))")
            Dim pf = add("PRODUCT_DEFINITION_FORMATION('',$," & r(pr) & ")")
            Dim dc = add("DESIGN_CONTEXT(''," & r(ac) & ",'design')")
            Dim pd = add("PRODUCT_DEFINITION('',$," & r(pf) & "," & r(dc) & ")")
            Dim ps = add("PRODUCT_DEFINITION_SHAPE('',$," & r(pd) & ")")
            Dim lu = add("(LENGTH_UNIT()NAMED_UNIT(*)SI_UNIT(.MILLI.,.METRE.))")
            Dim au = add("(NAMED_UNIT(*)PLANE_ANGLE_UNIT()SI_UNIT($,.RADIAN.))")
            Dim su = add("(NAMED_UNIT(*)SI_UNIT($,.STERADIAN.)SOLID_ANGLE_UNIT())")
            Dim um = add("UNCERTAINTY_MEASURE_WITH_UNIT(LENGTH_MEASURE(0.001)," & r(lu) & ",'distance_accuracy_value','')")
            Dim ctx = add("(GEOMETRIC_REPRESENTATION_CONTEXT(3)GLOBAL_UNCERTAINTY_ASSIGNED_CONTEXT((" & r(um) & "))GLOBAL_UNIT_ASSIGNED_CONTEXT((" &
                          r(lu) & "," & r(au) & "," & r(su) & "))REPRESENTATION_CONTEXT('',''))")
            Dim vertexRefs = vertexPos.Select(Function(p) add("VERTEX_POINT(''," & r(point(p)) & ")")).ToList()
            Dim edgeRefs As New List(Of Integer)
            For Each e In edgeDefs
                Dim curve As Integer
                If e.IsCircle Then
                    curve = add("CIRCLE(''," & r(placement(e.Center, e.Axis, e.Ref)) & "," & Num(e.Radius) & ")")
                Else
                    Dim d = vertexPos(e.V1) - vertexPos(e.V0)
                    Dim vec = add("VECTOR(''," & r(direction(d)) & "," & Num(d.Length()) & ")")
                    curve = add("LINE(''," & r(point(vertexPos(e.V0))) & "," & r(vec) & ")")
                End If
                edgeRefs.Add(add("EDGE_CURVE(''," & r(vertexRefs(e.V0)) & "," & r(vertexRefs(e.V1)) & "," & r(curve) & ",.T.)"))
            Next
            Dim faceRefs As New List(Of String)
            For Each f In faceDefs
                Dim surface As Integer
                If f.IsCylinder Then
                    surface = add("CYLINDRICAL_SURFACE(''," & r(placement(f.Origin, f.Axis, f.Ref)) & "," & Num(f.Radius) & ")")
                Else
                    surface = add("PLANE(''," & r(placement(f.Origin, f.Axis, f.Ref)) & ")")
                End If
                Dim bounds As New List(Of String)
                For i = 0 To f.Loops.Count - 1
                    Dim oriented = f.Loops(i).Select(Function(u) r(add("ORIENTED_EDGE('',*,*," & r(edgeRefs(u.Edge)) & "," & If(u.Sense, ".T.", ".F.") & ")"))).ToList()
                    Dim edgeLoop = add("EDGE_LOOP('',(" & String.Join(",", oriented) & "))")
                    bounds.Add(r(add(If(i = 0, "FACE_OUTER_BOUND", "FACE_BOUND") & "(''," & r(edgeLoop) & ",.T.)")))
                Next
                faceRefs.Add(r(add("ADVANCED_FACE('',(" & String.Join(",", bounds) & ")," & r(surface) & "," & If(f.SameSense, ".T.", ".F.") & ")")))
            Next
            Dim closedShell = add("CLOSED_SHELL('',(" & String.Join(",", faceRefs) & "))")
            Dim brep = add("MANIFOLD_SOLID_BREP('" & name & "'," & r(closedShell) & ")")
            Dim rootAxis = placement(New V(0, 0, 0), New V(0, 0, 1), New V(1, 0, 0))
            Dim rep = add("ADVANCED_BREP_SHAPE_REPRESENTATION('',(" & r(rootAxis) & "," & r(brep) & ")," & r(ctx) & ")")
            unused = add("SHAPE_DEFINITION_REPRESENTATION(" & r(ps) & "," & r(rep) & ")")
            Using writer As New StreamWriter(fileName, False, New UTF8Encoding(False))
                writer.NewLine = vbLf
                writer.WriteLine("ISO-10303-21;")
                writer.WriteLine("HEADER;")
                writer.WriteLine("FILE_DESCRIPTION(('Painutatud detail'),'2;1');")
                writer.WriteLine("FILE_NAME('" & Path.GetFileName(fileName).Replace("'", "") & "','" & DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture) & "',('Lehemeister'),(''),'Lehemeister','Lehemeister','');")
                writer.WriteLine("FILE_SCHEMA(('CONFIG_CONTROL_DESIGN'));")
                writer.WriteLine("ENDSEC;")
                writer.WriteLine("DATA;")
                For Each line In lines
                    writer.WriteLine(line)
                Next
                writer.WriteLine("ENDSEC;")
                writer.WriteLine("END-ISO-10303-21;")
            End Using
        End Sub
    End Class
    ''' <summary>Painutatud tahkise kirjutamise valikud ja tulemus (<see cref="BentSolidStep.Write"/>).</summary>
    Public NotInheritable Class BentSolidReport
        ''' <summary>True: ristuvate painete kattuv nurk lõigatakse mudelist välja (kandik, kast nurgasälkudega). Siis peab töökoja
        ''' lahtilaotuse nurgad taastama <see cref="BentSolidStep.RestoreCorners"/>-iga, muidu jääks laserifaili ruudukujuline sälk.</summary>
        Public Property SimplifyCorners As Boolean
        ''' <summary>1.20.0 (kasutaja 23.12.2026: "programm tekitaks ise nurga leevendused nagu Boostis Corner Relief … pakuks"):
        ''' True = kasutaja valis nurga leevendused. Terava sälguga (V) nurkades jääb töökoja lahtilaotusse sama ruut, mis mudelist
        ''' välja lõigati (kahe painde tsooni ühine osa) – sälgu tippu tagasi ei panda. Oma kujuga nurgad (kevenduskaar joonisel)
        ''' taastatakse ikka joonise järgi.</summary>
        Public Property KeepCornerRelief As Boolean
        ''' <summary>Terava sälguga (V) nurkade arv: neile saab leevenduse lisada (KeepCornerRelief).</summary>
        Public ReadOnly Property SharpCornerCount As Integer
            Get
                Return CornerCuts.Where(Function(cut) cut.Outline.Count <= 3).Count()
            End Get
        End Property
        ''' <summary>Leevenduse ruudu külg millimeetrites (suurim nurkade seast); 0, kui nurki ei ole.</summary>
        Public ReadOnly Property ReliefSide As Double
            Get
                Return If(CornerCuts.Count = 0, 0, CornerCuts.Max(Function(cut) cut.Reach) * Math.Sqrt(2))
            End Get
        End Property
        ''' <summary>1.41.0: joonise pealmise poole (painded "üles" on selle poole) punkt ja normaal STEP-mudelis; normaal 0 = teadmata.</summary>
        Public Property TopPoint As StepImport.V3
        Public Property TopNormal As StepImport.V3
        ''' <summary>Mida mudelis lihtsustati.</summary>
        Public ReadOnly Property Notes As New List(Of String)
        ''' <summary>1.28.1: märkused, mida kasutaja peab Painutuse aknas nägema (need on ka loendis <see cref="Notes"/>).</summary>
        Public ReadOnly Property UserNotes As New List(Of String)
        ''' <summary>Välja lõigatud nurgad lahtilaotuse (joonise) koordinaatides.</summary>
        Public ReadOnly Property CornerCuts As New List(Of BentCornerCut)
        ''' <summary>Joonise lahtilaotuse kontuur, millest mudel tehti (nurkade taastamiseks).</summary>
        Public ReadOnly Property DrawingContour As New List(Of DrawSegment)
        ''' <summary>Joonise lahtilaotuse ümaravade keskpunktid: sümmeetrilise kontuuri korral näitavad, kumba pidi lahtilaotus on.</summary>
        Public ReadOnly Property DrawingHoles As New List(Of (X As Double, Y As Double))
        ''' <summary>Joonise painded (punkt joonel, suund, üles/alla): sümmeetrilise kontuuri korral näitavad, kumba pidi lahtilaotus on.</summary>
        Public ReadOnly Property DrawingBends As New List(Of (X As Double, Y As Double, Ux As Double, Uy As Double, Up As Boolean))
        ''' <summary>Painde tsooni ulatuvad avad/väljalõiked, mis tahkisest välja jäid; töökoja lahtilaotusse paneb need tagasi
        ''' <see cref="BentSolidStep.RestoreCutouts"/>.</summary>
        Public ReadOnly Property SkippedCutouts As New List(Of BentSkippedCutout)
    End Class

    ''' <summary>Tahkisest välja jäetud ava või väljalõige joonise koordinaatides ja painde joon (punkt + suund), mille tsoonis see on.</summary>
    Public NotInheritable Class BentSkippedCutout
        Public Property Segments As List(Of DrawSegment)
        Public Property BendX As Double
        Public Property BendY As Double
        Public Property BendUx As Double
        Public Property BendUy As Double
    End Class

    ''' <summary>Välja lõigatud nurk: keskpunkt ja kaugeim tipp keskpunktist (mm).</summary>
    Public NotInheritable Class BentCornerCut
        Public Property X As Double
        Public Property Y As Double
        Public Property Reach As Double
        ''' <summary>Joonise kontuuri osa, mis nurgast välja lõigati (punktid sisenemisest väljumiseni, kaared sirglõikudena); tühi, kui teada ei ole.
        ''' Kui sälk ei ole V-kujuline (kevenduskaar), pannakse see kuju töökoja lahtilaotusse tagasi.</summary>
        Public ReadOnly Property Outline As New List(Of (X As Double, Y As Double))
    End Class
End Namespace
