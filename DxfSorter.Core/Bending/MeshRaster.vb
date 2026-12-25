Imports System.Runtime.CompilerServices

Namespace Bending

    ' Painde kontrolli 3D-detaili pilt sügavuspuhvriga (1.13.66, kasutaja 21.12.2026: "joonise vaade ilusamaks, mega palju jooni ja
    ' keerutades hakkib"). Enne joonistati iga nelinurk GDI+-iga eraldi (maalija algoritm, silutud servad, iga riba ümber värviline joon):
    ' STEP-i detailil tuhanded ribad, pööramine aeglane ja pikad ribad paistsid valesti läbi. Nüüd: kolmnurgad sügavuspuhvrisse,
    ' kumeral pinnal sujuv varjutus (tipunormaalid), servad sügavuskontrolliga, silumine ülediskreetimisega (lohistamise ajal 1).
    ' Pööramine ja mõõtkava on samad mis BendGeometry.ProjectAround-is ja MeshMeasure.ToView-s (sildid ja mõõtjooned joonistatakse peale).
    Public NotInheritable Class MeshRaster
        Private Sub New()
        End Sub

        Public Const TopColor As Integer = &HF5A623
        Public Const BottomColor As Integer = &H4682B4
        Public Const PlainColor As Integer = &HA6B4C4
        Public Const PickedColor As Integer = &H3CBE64

        Private Shared ReadOnly normalCache As New ConditionalWeakTable(Of Object, Vec3())

        Private Shared Function Rgb(r As Integer, g As Integer, b As Integer) As Integer
            Return (255 << 24) Or (Math.Clamp(r, 0, 255) << 16) Or (Math.Clamp(g, 0, 255) << 8) Or Math.Clamp(b, 0, 255)
        End Function

        ''' <summary>Detaili pilt: pikslid 0xAARRGGBB rida-realt ülevalt, suurus width × height. fit = pikslit millimeetri kohta
        ''' (nagu vaates), keskpunkt ekraani keskel. highlightBend: esiletõstetud paine (−1 = mitte ükski). supersample 1…3.</summary>
        Public Shared Function Render(quads As IList(Of MeshQuad), centre As Vec3, yawDegrees As Double, pitchDegrees As Double, fit As Double,
                                      width As Integer, height As Integer, highlightBend As Integer, supersample As Integer, background As Integer, Optional lowBackground As Integer = 0) As Integer()
            Dim ss = Math.Clamp(supersample, 1, 3)
            Dim w = Math.Max(1, width) * ss, h = Math.Max(1, height) * ss
            Dim pixels(w * h - 1) As Integer
            Dim depth(w * h - 1) As Single
            ' Taust: ülevalt alla sujuv üleminek, kui alumine värv on antud.
            Dim low = If(lowBackground = 0, background, lowBackground)
            For row = 0 To h - 1
                Dim t = row / Math.Max(1, h - 1)
                Dim back = Rgb(CInt(((background >> 16) And 255) * (1 - t) + ((low >> 16) And 255) * t), CInt(((background >> 8) And 255) * (1 - t) + ((low >> 8) And 255) * t),
                               CInt((background And 255) * (1 - t) + (low And 255) * t))
                For i = row * w To row * w + w - 1
                    pixels(i) = back
                    depth(i) = Single.NegativeInfinity
                Next
            Next
            If quads Is Nothing OrElse quads.Count = 0 OrElse fit <= 0 Then Return Downsample(pixels, w, h, ss)
            Dim normals = CornerNormalsOf(quads)
            Dim yaw = yawDegrees * Math.PI / 180, pitch = pitchDegrees * Math.PI / 180
            Dim cy = Math.Cos(yaw), sy = Math.Sin(yaw), cp = Math.Cos(pitch), sp = Math.Sin(pitch)
            Dim scale = fit * ss
            Dim ox = w / 2.0, oy = h / 2.0
            Dim lightLength = Math.Sqrt(0.3 * 0.3 + 0.5 * 0.5 + 0.81 * 0.81)
            Dim lx = 0.3 / lightLength, ly = 0.5 / lightLength, lz = 0.81 / lightLength
            Dim px(3) As Double, py(3) As Double, pz(3) As Double, light(3) As Double
            Dim front(quads.Count - 1) As Boolean
            For qi = 0 To quads.Count - 1
                Dim q = quads(qi)
                If q.Corners Is Nothing OrElse q.Corners.Length < 4 Then Continue For
                ' Tagakülg ära (nagu ProjectAround): vaataja poole on ainult normaal, mille sügavuskomponent on positiivne.
                Dim nz = ViewZ(q.Normal.X, q.Normal.Y, q.Normal.Z, cy, sy, cp, sp)
                If nz <= 0.000001 Then Continue For
                front(qi) = True
                For c = 0 To 3
                    Dim p = q.Corners(c)
                    Dim x = p.X - centre.X, y = p.Y - centre.Y, z = p.Z - centre.Z
                    Dim x1 = cy * x + sy * z, z1 = -sy * x + cy * z
                    px(c) = ox + x1 * scale
                    py(c) = oy - (cp * y - sp * z1) * scale
                    pz(c) = sp * y + cp * z1
                    Dim n = normals(qi * 4 + c)
                    Dim n1x = cy * n.X + sy * n.Z, n1z = -sy * n.X + cy * n.Z
                    Dim vx = n1x, vy = cp * n.Y - sp * n1z, vz = sp * n.Y + cp * n1z
                    ' Lehe pooled on heledamad (värv peab olema äratuntav ka varjus), paksuse küljed tumedamad.
                    light(c) = If(q.Side = 0, 0.42 + 0.58 * Math.Max(0, vx * lx + vy * ly + vz * lz), 0.62 + 0.4 * Math.Max(0, vx * lx + vy * ly + vz * lz))
                Next
                Dim picked = highlightBend >= 0 AndAlso q.BendIndex = highlightBend
                ' Pealt oranž, alt sinine, paksus hall; valitud paine roheline.
                Dim tint = If(picked, PickedColor, If(q.Side > 0, TopColor, If(q.Side < 0, BottomColor, PlainColor)))
                Dim r = (tint >> 16) And 255, g = (tint >> 8) And 255, b = tint And 255
                FillTriangle(px(0), py(0), pz(0), light(0), px(1), py(1), pz(1), light(1), px(2), py(2), pz(2), light(2), r, g, b, pixels, depth, w, h)
                FillTriangle(px(0), py(0), pz(0), light(0), px(2), py(2), pz(2), light(2), px(3), py(3), pz(3), light(3), r, g, b, pixels, depth, w, h)
            Next
            ' Servad: STEP-i pinna tegelik serv (EdgeMask), paindekaare tükkide vahel joont ei ole (sile paine).
            Dim bias = CSng(0.3 + 4 / Math.Max(scale, 0.01))
            For qi = 0 To quads.Count - 1
                If Not front(qi) Then Continue For
                Dim q = quads(qi)
                ' 1.41.0: valitud painde ääred jämeda rohelise joonega, et väikese raadiusega paine oleks ka kaugelt näha.
                Dim picked = highlightBend >= 0 AndAlso q.BendIndex = highlightBend AndAlso q.Side <> 0
                If Not picked AndAlso (q.EdgeMask = 0 OrElse (q.BendIndex >= 0 AndAlso q.EdgeMask = 15)) Then Continue For
                For c = 0 To 3
                    If Not picked AndAlso (q.EdgeMask And (1 << c)) = 0 Then Continue For
                    Dim a = q.Corners(c), e = q.Corners((c + 1) Mod 4)
                    Dim ax = a.X - centre.X, ay = a.Y - centre.Y, az = a.Z - centre.Z
                    Dim ex = e.X - centre.X, ey = e.Y - centre.Y, ez = e.Z - centre.Z
                    Dim a1 = cy * ax + sy * az, a2 = -sy * ax + cy * az
                    Dim e1 = cy * ex + sy * ez, e2 = -sy * ex + cy * ez
                    DrawEdge(ox + a1 * scale, oy - (cp * ay - sp * a2) * scale, sp * ay + cp * a2,
                             ox + e1 * scale, oy - (cp * ey - sp * e2) * scale, sp * ey + cp * e2, bias, pixels, depth, w, h, If(picked, 2 * ss + 1, ss), If(picked, PickedColor, 0))
                Next
            Next
            Return Downsample(pixels, w, h, ss)
        End Function

        Private Shared Function ViewZ(x As Double, y As Double, z As Double, cy As Double, sy As Double, cp As Double, sp As Double) As Double
            Return sp * y + cp * (-sy * x + cy * z)
        End Function

        ' Tipunormaalid (kõik nelinurgad × 4): STEP-i kumeral pinnal antud, paindekaarel sama painde naabrite keskmine, mujal tahu normaal.
        Friend Shared Function CornerNormalsOf(quads As IList(Of MeshQuad)) As Vec3()
            Dim cached As Vec3() = Nothing
            If normalCache.TryGetValue(quads, cached) AndAlso cached.Length = quads.Count * 4 Then Return cached
            Dim result(quads.Count * 4 - 1) As Vec3
            Dim sums As New Dictionary(Of (Long, Long, Long, Integer), List(Of Vec3))
            Dim keyOf = Function(p As Vec3, bend As Integer) (CLng(Math.Round(p.X * 100)), CLng(Math.Round(p.Y * 100)), CLng(Math.Round(p.Z * 100)), bend)
            For qi = 0 To quads.Count - 1
                Dim q = quads(qi)
                If q.Corners Is Nothing OrElse q.Corners.Length < 4 OrElse q.BendIndex < 0 OrElse q.CornerNormals IsNot Nothing Then Continue For
                For c = 0 To 3
                    Dim key = keyOf(q.Corners(c), q.BendIndex)
                    Dim list As List(Of Vec3) = Nothing
                    If Not sums.TryGetValue(key, list) Then
                        list = New List(Of Vec3)
                        sums(key) = list
                    End If
                    list.Add(q.Normal)
                Next
            Next
            For qi = 0 To quads.Count - 1
                Dim q = quads(qi)
                For c = 0 To 3
                    Dim n = q.Normal
                    If q.CornerNormals IsNot Nothing AndAlso q.CornerNormals.Length = 4 Then
                        n = q.CornerNormals(c)
                    ElseIf q.BendIndex >= 0 AndAlso q.Corners IsNot Nothing AndAlso q.Corners.Length >= 4 Then
                        Dim list As List(Of Vec3) = Nothing
                        If sums.TryGetValue(keyOf(q.Corners(c), q.BendIndex), list) Then
                            ' Ainult sama kaare naabrid (alla ~40°): painde otsatahk jääb teravaks.
                            Dim sx = 0.0, sy = 0.0, sz = 0.0
                            For Each other In list
                                If other.X * q.Normal.X + other.Y * q.Normal.Y + other.Z * q.Normal.Z < 0.75 Then Continue For
                                sx += other.X : sy += other.Y : sz += other.Z
                            Next
                            Dim length = Math.Sqrt(sx * sx + sy * sy + sz * sz)
                            If length > 0.000000001 Then n = New Vec3(sx / length, sy / length, sz / length)
                        End If
                    End If
                    result(qi * 4 + c) = n
                Next
            Next
            normalCache.AddOrUpdate(quads, result)
            Return result
        End Function

        ' Kolmnurk ridade kaupa: iga rea piksli keskpunktid servade vahel; sügavus ja valgus tasandi gradientidest (Gouraud).
        Private Shared Sub FillTriangle(ax As Double, ay As Double, az As Double, al As Double, bx As Double, by As Double, bz As Double, bl As Double,
                                        cx As Double, cy As Double, cz As Double, cl As Double, r As Integer, g As Integer, b As Integer,
                                        pixels As Integer(), depth As Single(), w As Integer, h As Integer)
            Dim area = (bx - ax) * (cy - ay) - (cx - ax) * (by - ay)
            If Math.Abs(area) < 0.000000001 Then Return
            Dim dzdx = ((bz - az) * (cy - ay) - (cz - az) * (by - ay)) / area
            Dim dzdy = ((cz - az) * (bx - ax) - (bz - az) * (cx - ax)) / area
            Dim dldx = ((bl - al) * (cy - ay) - (cl - al) * (by - ay)) / area
            Dim dldy = ((cl - al) * (bx - ax) - (bl - al) * (cx - ax)) / area
            Dim top = Math.Max(0, CInt(Math.Ceiling(Math.Min(ay, Math.Min(by, cy)) - 0.5)))
            Dim bottom = Math.Min(h - 1, CInt(Math.Floor(Math.Max(ay, Math.Max(by, cy)) - 0.5)))
            For row = top To bottom
                Dim yc = row + 0.5
                Dim left = Double.MaxValue, right = Double.MinValue
                Crossing(ax, ay, bx, by, yc, left, right)
                Crossing(bx, by, cx, cy, yc, left, right)
                Crossing(cx, cy, ax, ay, yc, left, right)
                If left > right Then Continue For
                Dim x0 = Math.Max(0, CInt(Math.Ceiling(left - 0.5)))
                Dim x1 = Math.Min(w - 1, CInt(Math.Ceiling(right - 0.5)) - 1)
                If x1 < x0 Then Continue For
                Dim xc = x0 + 0.5
                Dim z = az + dzdx * (xc - ax) + dzdy * (yc - ay)
                Dim l = al + dldx * (xc - ax) + dldy * (yc - ay)
                Dim index = row * w + x0
                For x = x0 To x1
                    Dim zs = CSng(z)
                    If zs > depth(index) Then
                        depth(index) = zs
                        Dim s = Math.Max(0.0, Math.Min(1.0, l))
                        pixels(index) = (255 << 24) Or (CInt(r * s) << 16) Or (CInt(g * s) << 8) Or CInt(b * s)
                    End If
                    z += dzdx : l += dldx : index += 1
                Next
            Next
        End Sub

        Private Shared Sub Crossing(x0 As Double, y0 As Double, x1 As Double, y1 As Double, yc As Double, ByRef left As Double, ByRef right As Double)
            If (y0 <= yc AndAlso y1 > yc) OrElse (y1 <= yc AndAlso y0 > yc) Then
                Dim x = x0 + (yc - y0) * (x1 - x0) / (y1 - y0)
                If x < left Then left = x
                If x > right Then right = x
            End If
        End Sub

        Private Shared Sub DrawEdge(ax As Double, ay As Double, az As Double, bx As Double, by As Double, bz As Double, bias As Single,
                                    pixels As Integer(), depth As Single(), w As Integer, h As Integer, ss As Integer, Optional color As Integer = 0)
            ' Väljaspool pilti olev osa ära (suurendatud vaates võivad servad olla väga pikad).
            Dim t0 = 0.0, t1 = 1.0
            If Not Clip(ax, bx, -2, w + 2, t0, t1) OrElse Not Clip(ay, by, -2, h + 2, t0, t1) Then Return
            Dim sx = ax + (bx - ax) * t0, sy = ay + (by - ay) * t0, sz = az + (bz - az) * t0
            Dim fx = ax + (bx - ax) * t1, fy = ay + (by - ay) * t1, fz = az + (bz - az) * t1
            Dim steps = CInt(Math.Ceiling(Math.Max(Math.Abs(fx - sx), Math.Abs(fy - sy))))
            Dim size = Math.Max(1, ss)
            For i = 0 To Math.Max(steps, 1)
                Dim t = If(steps = 0, 0.0, i / steps)
                Dim x = CInt(Math.Floor(sx + (fx - sx) * t - (size - 1) / 2.0)), y = CInt(Math.Floor(sy + (fy - sy) * t - (size - 1) / 2.0))
                Dim z = CSng(sz + (fz - sz) * t)
                For dy = 0 To size - 1
                    Dim yy = y + dy
                    If yy < 0 OrElse yy >= h Then Continue For
                    For dx = 0 To size - 1
                        Dim xx = x + dx
                        If xx < 0 OrElse xx >= w Then Continue For
                        Dim index = yy * w + xx
                        If z + bias < depth(index) Then Continue For
                        If color <> 0 Then
                            pixels(index) = Rgb((color >> 16) And 255, (color >> 8) And 255, color And 255)
                            Continue For
                        End If
                        Dim old = pixels(index)
                        pixels(index) = Rgb((((old >> 16) And 255) * 30 + 45 * 70) \ 100, (((old >> 8) And 255) * 30 + 55 * 70) \ 100, ((old And 255) * 30 + 70 * 70) \ 100)
                    Next
                Next
            Next
        End Sub

        ' Lõigu parameetri vahemik [t0, t1] ühe telje piiridesse (Liang–Barsky); False = lõik jääb täiesti välja.
        Private Shared Function Clip(a As Double, b As Double, low As Double, high As Double, ByRef t0 As Double, ByRef t1 As Double) As Boolean
            Dim d = b - a
            If Math.Abs(d) < 0.000000001 Then Return a >= low AndAlso a <= high
            Dim ta = (low - a) / d, tb = (high - a) / d
            If ta > tb Then
                Dim swap = ta : ta = tb : tb = swap
            End If
            t0 = Math.Max(t0, ta) : t1 = Math.Min(t1, tb)
            Return t0 <= t1
        End Function

        Private Shared Function Downsample(pixels As Integer(), w As Integer, h As Integer, ss As Integer) As Integer()
            If ss = 1 Then Return pixels
            Dim width = w \ ss, height = h \ ss
            Dim result(width * height - 1) As Integer
            Dim count = ss * ss
            For y = 0 To height - 1
                For x = 0 To width - 1
                    Dim r = 0, g = 0, b = 0
                    For sy = 0 To ss - 1
                        Dim row = (y * ss + sy) * w + x * ss
                        For sx = 0 To ss - 1
                            Dim p = pixels(row + sx)
                            r += (p >> 16) And 255 : g += (p >> 8) And 255 : b += p And 255
                        Next
                    Next
                    result(y * width + x) = (255 << 24) Or ((r \ count) << 16) Or ((g \ count) << 8) Or (b \ count)
                Next
            Next
            Return result
        End Function
    End Class
End Namespace
