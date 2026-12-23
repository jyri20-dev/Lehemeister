Imports System.Globalization
Imports DxfSorter.Bending

''' <summary>
''' PDF-i paindemärkide (PDF-i punktides) sidumine sama detaili lahtilaotuse DXF-i kontuuriga (mm). 1.18.0, kasutaja 23.12.2026
''' vealogi: "Paindejooni ei õnnestunud lahtilaotuse kontuuriga siduda".
''' 1. Vaate kast ja DXF-i kontuuri kast on sama kujuga: mõõtkava ja nihe kastidest (nagu enne 1.18.0).
''' 2. Kastid ei klapi või vaate jooned ei lange kontuuriga kokku: DXF on vaate suhtes pööratud (salvestatud teise nurga all) või
'''    teiselt poolt vaadatud. Otsitakse asend, kus vaate väliskontuur langeb DXF-i kontuuriga kokku.
''' 3. Vaade on PDF-is pilt (<see cref="PdfBendMarks.BoxFromImage"/>): kast on piksli täpsusega, nihe täpsustatakse nii, et
'''    paindejoonte otsad on kontuuril.
''' Kui sobivat asendit ei leita, jääb <see cref="Mapped"/> = False ja põhjus on märkustes: midagi ei arvata.
''' </summary>
Public NotInheritable Class PdfFlatPairing
    ''' <summary>Paindejooned on DXF-i koordinaatides (<see cref="ToFlat"/> kehtib).</summary>
    Public Property Mapped As Boolean
    ''' <summary>mm PDF-i punkti kohta.</summary>
    Public Property ScaleMm As Double
    ''' <summary>DXF-i pööre PDF-i vaate suhtes kraadides (vastupäeva); 0, kui samas asendis.</summary>
    Public Property Rotation As Double
    ''' <summary>DXF on PDF-i vaate peegelpilt (detail teiselt poolt vaadatuna): painde suund UP/DOWN on DXF-i poolelt vastupidine.</summary>
    Public Property Mirrored As Boolean
    ''' <summary>Vaate väliskontuuri suurim kaugus DXF-i kontuurist (mm) valitud asendis; NaN, kui vaate jooni ei olnud.</summary>
    Public Property Deviation As Double = Double.NaN
    Public ReadOnly Property Notes As New List(Of String)

    Private m11 As Double = 1, m12 As Double, m21 As Double, m22 As Double = 1, offX As Double, offY As Double

    Private Structure Seg
        Public X1 As Double, Y1 As Double, X2 As Double, Y2 As Double
    End Structure

    ''' <summary>PDF-i punkt (pt) DXF-i koordinaatides (mm).</summary>
    Public Function ToFlat(x As Double, y As Double) As (X As Double, Y As Double)
        Return (m11 * x + m12 * y + offX, m21 * x + m22 * y + offY)
    End Function

    Private Function ToPdf(x As Double, y As Double) As (X As Double, Y As Double)
        Dim det = m11 * m22 - m12 * m21
        Dim dx = x - offX, dy = y - offY
        Return ((m22 * dx - m12 * dy) / det, (-m21 * dx + m11 * dy) / det)
    End Function

    Private Shared Function Fmt(value As Double) As String
        Return value.ToString("0.##", CultureInfo.InvariantCulture).Replace("."c, ","c)
    End Function

    ''' <param name="nominalScaleMm">Joonise mõõtkava järgi mm punkti kohta (nurgatempli 1:5 → 5 × 25,4 / 72); NaN, kui teadmata.</param>
    ''' <param name="outline">Vaate jooned PDF-i punktides; Nothing = <see cref="PdfBendMarks.ViewPolylines"/>.</param>
    Public Shared Function Pair(marks As PdfBendMarks, blank As FlatBlank, nominalScaleMm As Double,
                                Optional outline As IList(Of IList(Of (X As Double, Y As Double))) = Nothing) As PdfFlatPairing
        Dim result As New PdfFlatPairing With {.ScaleMm = nominalScaleMm}
        If marks Is Nothing OrElse blank Is Nothing OrElse Not marks.HasBox Then Return result
        Dim contour = Flatten(blank.Contour)
        If contour.Count = 0 Then Return result
        Dim bounds = BoundsOf(contour.SelectMany(Function(s) {(s.X1, s.Y1), (s.X2, s.Y2)}))
        Dim boxW = marks.BoxMaxX - marks.BoxMinX, boxH = marks.BoxMaxY - marks.BoxMinY
        If Not (boxW > 1 AndAlso boxH > 1 AndAlso bounds.W > 1 AndAlso bounds.H > 1) Then Return result
        Dim sx = bounds.W / boxW, sy = bounds.H / boxH
        Dim direct As PdfFlatPairing = Nothing
        If Math.Abs(sx - sy) / sx < 0.02 Then
            ' Nagu enne 1.18.0: kastide vasak alumine nurk kohakuti, mõõtkava külgede keskmine.
            Dim scale = (sx + sy) / 2
            direct = New PdfFlatPairing With {.Mapped = True, .ScaleMm = scale, .m11 = scale, .m22 = scale,
                .offX = bounds.MinX - marks.BoxMinX * scale, .offY = bounds.MinY - marks.BoxMinY * scale}
        End If
        Dim mismatch = "PDF-i lahtilaotuse vaate kuju ei klapi DXF-i kontuuriga (" &
            Fmt(boxW * If(Double.IsFinite(nominalScaleMm), nominalScaleMm, 1)) & " × " & Fmt(boxH * If(Double.IsFinite(nominalScaleMm), nominalScaleMm, 1)) &
            " mm vs " & Fmt(bounds.W) & " × " & Fmt(bounds.H) & " mm): paindejooni DXF-i ei seotud."

        Dim everything = contour.ToList()
        For Each cutout In blank.Cutouts
            everything.AddRange(Flatten(cutout))
        Next
        For Each hole In blank.Holes
            everything.AddRange(Flatten({New DrawSegment With {.IsArc = True, .CX = hole.X, .CY = hole.Y, .R = hole.Diameter / 2, .A0 = 0, .A1 = 2 * Math.PI}}))
        Next

        If marks.BoxFromImage Then Return PairImage(marks, direct, contour, everything, bounds, nominalScaleMm, mismatch)

        Dim lines = If(outline, marks.ViewPolylines())
        Dim viewSegs As New List(Of Seg)
        For Each line In lines
            For i = 0 To line.Count - 2
                viewSegs.Add(New Seg With {.X1 = line(i).X, .Y1 = line(i).Y, .X2 = line(i + 1).X, .Y2 = line(i + 1).Y})
            Next
        Next
        Dim viewHull = Hull(lines.SelectMany(Function(line) line))
        If viewHull.Count < 3 Then
            ' Vaate jooni ei ole käes: ainult kastide võrdlus nagu enne.
            If direct IsNot Nothing Then Return direct
            result.Notes.Add(mismatch)
            Return result
        End If
        Dim contourHull = Hull(contour.SelectMany(Function(s) {(s.X1, s.Y1), (s.X2, s.Y2)}))
        Dim diagonal = Math.Sqrt(bounds.W * bounds.W + bounds.H * bounds.H)
        Dim score = Function(candidate As PdfFlatPairing) As Double
                        Dim worst = 0.0
                        For Each p In viewHull
                            Dim q = candidate.ToFlat(p.X, p.Y)
                            worst = Math.Max(worst, Nearest(q.X, q.Y, contour).Distance)
                        Next
                        For Each p In contourHull
                            Dim q = candidate.ToPdf(p.X, p.Y)
                            worst = Math.Max(worst, Nearest(q.X, q.Y, viewSegs).Distance * candidate.ScaleMm)
                        Next
                        Return worst
                    End Function
        If direct IsNot Nothing Then
            direct.Deviation = score(direct)
            If direct.Deviation <= Tolerance(direct.ScaleMm, diagonal) Then Return direct
        End If

        ' Pööre: mõni DXF-i kumera katte serv on vaates rõht- või püstsuunas (CAD paneb laotuse sirge serva järgi). Iga sellise suuna
        ' ja veerandpöörde korral peab pööratud kontuuri kast olema vaate kastiga sama kujuga; siis võrreldakse kontuure.
        Dim best As PdfFlatPairing = Nothing
        For Each flipped In {False, True}
            For Each direction In HullDirections(contourHull)
                For quarter = 0 To 3
                    Dim candidate = Turned(marks, contour, direction + quarter * Math.PI / 2, flipped, 0.01)
                    If candidate Is Nothing Then Continue For
                    candidate.Deviation = score(candidate)
                    If best Is Nothing OrElse candidate.Deviation < best.Deviation - 0.000001 Then best = candidate
                Next
            Next
            ' Peegelpilti proovitakse ainult siis, kui samalt poolt vaadatuna ei sobi ükski asend.
            If best IsNot Nothing AndAlso best.Deviation <= Tolerance(best.ScaleMm, diagonal) Then Exit For
        Next
        If best IsNot Nothing AndAlso best.Deviation <= Tolerance(best.ScaleMm, diagonal) AndAlso MarksInside(marks, best, contour) Then
            best.Notes.Add("DXF on PDF-i lahtilaotuse vaate suhtes pööratud " & Fmt(best.Rotation) & "°" &
                           If(best.Mirrored, " ja teiselt poolt vaadatud (peegelpilt): painde suunad UP/DOWN on DXF-i poole järgi ümber pööratud", "") &
                           ". Paindejooned on viidud DXF-i kontuurile (kontuuride suurim vahe " & Fmt(best.Deviation) & " mm). Kontrolli joonisega.")
            Return best
        End If
        If direct IsNot Nothing Then Return direct
        result.Notes.Add(mismatch)
        Return result
    End Function

    ' Vaate ja DXF-i kontuuri lubatud vahe (mm): PDF-i koordinaatide ja kaarte jaotuse täpsus, suurel detailil 0,15 % diagonaalist
    ' (splainid on DXF-is ja PDF-is eri moodi lähendatud).
    Private Shared Function Tolerance(scaleMm As Double, Optional size As Double = 0) As Double
        Return Math.Max(Math.Max(0.6, 0.3 * scaleMm), 0.0015 * size)
    End Function

    ' Asend, kus DXF-i suund "direction" (rad) on vaates rõhtne: pööratud kontuuri kast peab olema vaate kastiga sama kujuga.
    Private Shared Function Turned(marks As PdfBendMarks, contour As List(Of Seg), direction As Double, flipped As Boolean, aspectTolerance As Double) As PdfFlatPairing
        Dim c = Math.Cos(direction), s = Math.Sin(direction)
        Dim minX = Double.MaxValue, minY = Double.MaxValue, maxX = Double.MinValue, maxY = Double.MinValue
        For Each seg In contour
            For Each p In {(X:=seg.X1, Y:=seg.Y1), (X:=seg.X2, Y:=seg.Y2)}
                ' Kontuur pööratuna -direction võrra.
                Dim rx = c * p.X + s * p.Y, ry = -s * p.X + c * p.Y
                If rx < minX Then minX = rx
                If rx > maxX Then maxX = rx
                If ry < minY Then minY = ry
                If ry > maxY Then maxY = ry
            Next
        Next
        Dim boxW = marks.BoxMaxX - marks.BoxMinX, boxH = marks.BoxMaxY - marks.BoxMinY
        Dim sx = (maxX - minX) / boxW, sy = (maxY - minY) / boxH
        Dim scale = (sx + sy) / 2
        If Not (scale > 0) OrElse Math.Abs(sx - sy) / scale > aspectTolerance Then Return Nothing
        Dim flip = If(flipped, -1.0, 1.0)
        Dim boxCx = (marks.BoxMinX + marks.BoxMaxX) / 2, boxCy = (marks.BoxMinY + marks.BoxMaxY) / 2
        ' Pööratud teljestikus: (cx + flip·scale·(x − boxCx), cy + scale·(y − boxCy)); siis tagasi pööre +direction.
        Dim ax = (minX + maxX) / 2 - flip * scale * boxCx, ay = (minY + maxY) / 2 - scale * boxCy
        Dim degrees = direction * 180 / Math.PI
        degrees = degrees - 360 * Math.Floor((degrees + 180) / 360)
        Return New PdfFlatPairing With {.Mapped = True, .ScaleMm = scale, .Mirrored = flipped, .Rotation = Math.Round(degrees, 2),
            .m11 = c * flip * scale, .m12 = -s * scale, .offX = c * ax - s * ay,
            .m21 = s * flip * scale, .m22 = c * scale, .offY = s * ax + c * ay}
    End Function

    ' Kumera katte servade suunad (0…90°), pikemad servad enne; 0 on alati esimene.
    Private Shared Function HullDirections(hull As List(Of (X As Double, Y As Double))) As List(Of Double)
        Dim edges As New List(Of (Angle As Double, Length As Double))
        For i = 0 To hull.Count - 1
            Dim a = hull(i), b = hull((i + 1) Mod hull.Count)
            Dim length = Math.Sqrt((b.X - a.X) ^ 2 + (b.Y - a.Y) ^ 2)
            If length < 0.5 Then Continue For
            Dim angle = Math.Atan2(b.Y - a.Y, b.X - a.X)
            angle -= Math.Floor(angle / (Math.PI / 2)) * (Math.PI / 2)
            edges.Add((angle, length))
        Next
        Dim result As New List(Of Double) From {0.0}
        For Each edge In edges.OrderByDescending(Function(e) e.Length)
            If result.Count >= 48 Then Exit For
            Dim near = result.Any(Function(known) Math.Min(Math.Abs(known - edge.Angle), Math.PI / 2 - Math.Abs(known - edge.Angle)) < 0.0003)
            If Not near Then result.Add(edge.Angle)
        Next
        Return result
    End Function

    ' Iga märkega paindejoone keskpunkt peab olema kontuuri sees (muidu on asend vale, kuigi kontuurid sobivad).
    Private Shared Function MarksInside(marks As PdfBendMarks, candidate As PdfFlatPairing, contour As List(Of Seg)) As Boolean
        For Each mark In marks.Marks
            Dim p = candidate.ToFlat((mark.X1 + mark.X2) / 2, (mark.Y1 + mark.Y2) / 2)
            If Not Inside(p.X, p.Y, contour) AndAlso Nearest(p.X, p.Y, contour).Distance > Tolerance(candidate.ScaleMm) Then Return False
        Next
        Return True
    End Function

    ' ---- Vaade on pilt ---------------------------------------------------------------------------------------------------

    Private Shared ReadOnly StandardScales As Double() = {0.1, 0.2, 0.25, 0.5, 1, 1.5, 2, 2.5, 3, 4, 5, 6, 8, 10, 12, 15, 16, 20, 25, 30, 40, 50}

    Private Shared Function PairImage(marks As PdfBendMarks, direct As PdfFlatPairing, contour As List(Of Seg), everything As List(Of Seg),
                                      bounds As (MinX As Double, MinY As Double, W As Double, H As Double), nominalScaleMm As Double, mismatch As String) As PdfFlatPairing
        Dim candidates As New List(Of PdfFlatPairing)
        If direct IsNot Nothing Then
            candidates.Add(Turned(marks, contour, 0, False, 0.02))
        Else
            ' Pildi kast on piksli täpsusega: proovitakse ainult veerandpöördeid ja asend peab olema ühene.
            For quarter = 1 To 3
                candidates.Add(Turned(marks, contour, quarter * Math.PI / 2, False, 0.02))
            Next
        End If
        candidates.RemoveAll(Function(c) c Is Nothing)
        Dim pixelMm = 0.0
        Dim fitted As New List(Of (Candidate As PdfFlatPairing, Rms As Double, Matched As Integer))
        For Each candidate In candidates
            ' CAD trükib vaate tavalises mõõtkavas: kui pildi kastist saadud mõõtkava on sellest kuni 1,5 %, võetakse tavaline täpselt.
            Dim exact = StandardScales.Select(Function(n) n * 25.4 / 72).Concat({nominalScaleMm}).
                Where(Function(k) Double.IsFinite(k) AndAlso k > 0 AndAlso Math.Abs(k - candidate.ScaleMm) / candidate.ScaleMm < 0.015).
                OrderBy(Function(k) Math.Abs(k - candidate.ScaleMm)).FirstOrDefault()
            If exact > 0 Then candidate.Rescale(exact, marks)
            pixelMm = marks.BoxPixel * candidate.ScaleMm
            Dim fit = candidate.SnapToContour(marks, everything, Math.Max(3.0, 3 * pixelMm))
            If MarksInside(marks, candidate, contour) Then fitted.Add((candidate, fit.Rms, fit.Matched))
        Next
        Dim ends = marks.Marks.Count * 2
        Dim good = fitted.Where(Function(f) f.Matched >= Math.Max(2, CInt(Math.Ceiling(0.6 * ends))) AndAlso f.Rms <= 0.35).OrderBy(Function(f) f.Rms).ToList()
        If direct IsNot Nothing Then
            Dim chosen = fitted.FirstOrDefault().Candidate
            If chosen Is Nothing Then Return direct
            If good.Count > 0 Then
                chosen.Notes.Add("Paindejoonte otsad on viidud DXF-i kontuurile (" & good(0).Matched.ToString(CultureInfo.InvariantCulture) & "/" &
                                 ends.ToString(CultureInfo.InvariantCulture) & ", jääkviga " & Fmt(good(0).Rms) & " mm).")
            Else
                chosen.Notes.Add("Paindejoonte asukoht DXF-i kontuuril on pildi täpsusega (umbes ± " & Fmt(Math.Max(pixelMm, 0.1)) & " mm). Kontrolli äärte mõõdud joonisega.")
            End If
            Return chosen
        End If
        If good.Count = 1 OrElse (good.Count > 1 AndAlso good(1).Rms > 3 * Math.Max(good(0).Rms, 0.05)) Then
            good(0).Candidate.Notes.Add("DXF on PDF-i lahtilaotuse vaate suhtes pööratud " & Fmt(good(0).Candidate.Rotation) & "°. Paindejoonte otsad on viidud DXF-i kontuurile. Kontrolli joonisega.")
            Return good(0).Candidate
        End If
        Dim failed As New PdfFlatPairing With {.ScaleMm = nominalScaleMm}
        failed.Notes.Add(mismatch)
        Return failed
    End Function

    ' Sama asend teise mõõtkavaga: kasti keskpunkt jääb paika.
    Private Sub Rescale(scale As Double, marks As PdfBendMarks)
        Dim cx = (marks.BoxMinX + marks.BoxMaxX) / 2, cy = (marks.BoxMinY + marks.BoxMaxY) / 2
        Dim centre = ToFlat(cx, cy)
        Dim factor = scale / ScaleMm
        m11 *= factor : m12 *= factor : m21 *= factor : m22 *= factor
        ScaleMm = scale
        offX = centre.X - (m11 * cx + m12 * cy)
        offY = centre.Y - (m21 * cx + m22 * cy)
    End Sub

    ' Nihe (ilma pöörde ja mõõtkavata), mille korral paindejoonte otsad on kontuuril: lähima kontuuripunkti suunaline vähimruutude
    ' samm, kuni nihe enam ei muutu. Suunas, mida ükski ots ei määra (rööpsed painded üle ristküliku), jääb pildist loetud asukoht.
    Private Function SnapToContour(marks As PdfBendMarks, segments As List(Of Seg), capture As Double) As (Rms As Double, Matched As Integer)
        Dim points As New List(Of (X As Double, Y As Double))
        For Each mark In marks.Marks
            points.Add((mark.X1, mark.Y1))
            points.Add((mark.X2, mark.Y2))
        Next
        Dim startX = offX, startY = offY
        For pass = 1 To 12
            Dim a11 = 0.000001, a12 = 0.0, a22 = 0.000001, r1 = 0.0, r2 = 0.0
            For Each p In points
                Dim q = ToFlat(p.X, p.Y)
                Dim hit = Nearest(q.X, q.Y, segments)
                If hit.Distance > capture OrElse hit.Distance < 0.000000001 Then Continue For
                Dim nx = (hit.X - q.X) / hit.Distance, ny = (hit.Y - q.Y) / hit.Distance
                a11 += nx * nx : a12 += nx * ny : a22 += ny * ny
                r1 += nx * hit.Distance : r2 += ny * hit.Distance
            Next
            Dim det = a11 * a22 - a12 * a12
            If Math.Abs(det) < 0.000000000001 Then Exit For
            Dim dx = (r1 * a22 - r2 * a12) / det, dy = (a11 * r2 - a12 * r1) / det
            offX += dx : offY += dy
            If Math.Sqrt(dx * dx + dy * dy) < 0.002 Then Exit For
        Next
        Dim sum = 0.0, matched = 0
        For Each p In points
            Dim q = ToFlat(p.X, p.Y)
            Dim d = Nearest(q.X, q.Y, segments).Distance
            If d <= Math.Min(capture, 1.0) Then
                sum += d * d
                matched += 1
            End If
        Next
        ' Nihe üle haardeulatuse tähendab, et otsad haarasid vale serva: jääb pildist loetud asukoht.
        If Math.Sqrt((offX - startX) ^ 2 + (offY - startY) ^ 2) > capture Then
            offX = startX : offY = startY
            Return (Double.MaxValue, 0)
        End If
        Return (If(matched = 0, Double.MaxValue, Math.Sqrt(sum / matched)), matched)
    End Function

    ' ---- Geomeetria ------------------------------------------------------------------------------------------------------

    Private Shared Function Flatten(segments As IEnumerable(Of DrawSegment)) As List(Of Seg)
        Dim result As New List(Of Seg)
        For Each segment In segments
            If Not segment.IsArc Then
                result.Add(New Seg With {.X1 = segment.X1, .Y1 = segment.Y1, .X2 = segment.X2, .Y2 = segment.Y2})
                Continue For
            End If
            Dim sweep = segment.A1 - segment.A0
            If sweep <= 0 Then sweep += 2 * Math.PI
            ' Kõõlu kõrgus kuni 0,02 mm.
            Dim stepAngle = If(segment.R > 0.02, 2 * Math.Acos(1 - 0.02 / segment.R), Math.PI / 4)
            Dim n = Math.Max(4, Math.Min(720, CInt(Math.Ceiling(sweep / Math.Max(stepAngle, 0.002)))))
            Dim px = segment.CX + segment.R * Math.Cos(segment.A0), py = segment.CY + segment.R * Math.Sin(segment.A0)
            For k = 1 To n
                Dim angle = segment.A0 + sweep * k / n
                Dim x = segment.CX + segment.R * Math.Cos(angle), y = segment.CY + segment.R * Math.Sin(angle)
                result.Add(New Seg With {.X1 = px, .Y1 = py, .X2 = x, .Y2 = y})
                px = x : py = y
            Next
        Next
        Return result
    End Function

    Private Shared Function BoundsOf(points As IEnumerable(Of (X As Double, Y As Double))) As (MinX As Double, MinY As Double, W As Double, H As Double)
        Dim minX = Double.MaxValue, minY = Double.MaxValue, maxX = Double.MinValue, maxY = Double.MinValue
        For Each p In points
            If p.X < minX Then minX = p.X
            If p.X > maxX Then maxX = p.X
            If p.Y < minY Then minY = p.Y
            If p.Y > maxY Then maxY = p.Y
        Next
        If maxX < minX Then Return (0.0, 0.0, 0.0, 0.0)
        Return (minX, minY, maxX - minX, maxY - minY)
    End Function

    Private Shared Function Nearest(x As Double, y As Double, segments As List(Of Seg)) As (Distance As Double, X As Double, Y As Double)
        Dim best = Double.MaxValue, bx = x, by = y
        For Each s In segments
            Dim dx = s.X2 - s.X1, dy = s.Y2 - s.Y1
            Dim len2 = dx * dx + dy * dy
            Dim t = If(len2 < 0.000000000001, 0.0, Math.Max(0.0, Math.Min(1.0, ((x - s.X1) * dx + (y - s.Y1) * dy) / len2)))
            Dim cx = s.X1 + t * dx, cy = s.Y1 + t * dy
            Dim d = (x - cx) * (x - cx) + (y - cy) * (y - cy)
            If d < best Then
                best = d : bx = cx : by = cy
            End If
        Next
        Return (If(best = Double.MaxValue, Double.MaxValue, Math.Sqrt(best)), bx, by)
    End Function

    ' Paaris-paaritu reegel: rõhtne kiir punktist paremale.
    Private Shared Function Inside(x As Double, y As Double, segments As List(Of Seg)) As Boolean
        Dim crossings = 0
        For Each s In segments
            If (s.Y1 > y) = (s.Y2 > y) Then Continue For
            Dim at = s.X1 + (y - s.Y1) / (s.Y2 - s.Y1) * (s.X2 - s.X1)
            If at > x Then crossings += 1
        Next
        Return crossings Mod 2 = 1
    End Function

    Private Shared Function Hull(points As IEnumerable(Of (X As Double, Y As Double))) As List(Of (X As Double, Y As Double))
        Dim sorted = points.Distinct().OrderBy(Function(p) p.X).ThenBy(Function(p) p.Y).ToList()
        If sorted.Count < 3 Then Return sorted
        Dim cross = Function(o As (X As Double, Y As Double), a As (X As Double, Y As Double), b As (X As Double, Y As Double)) (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X)
        Dim lower As New List(Of (X As Double, Y As Double))
        For Each p In sorted
            While lower.Count >= 2 AndAlso cross(lower(lower.Count - 2), lower(lower.Count - 1), p) <= 0
                lower.RemoveAt(lower.Count - 1)
            End While
            lower.Add(p)
        Next
        Dim upper As New List(Of (X As Double, Y As Double))
        For i = sorted.Count - 1 To 0 Step -1
            Dim p = sorted(i)
            While upper.Count >= 2 AndAlso cross(upper(upper.Count - 2), upper(upper.Count - 1), p) <= 0
                upper.RemoveAt(upper.Count - 1)
            End While
            upper.Add(p)
        Next
        lower.RemoveAt(lower.Count - 1)
        upper.RemoveAt(upper.Count - 1)
        lower.AddRange(upper)
        Return lower
    End Function
End Class
