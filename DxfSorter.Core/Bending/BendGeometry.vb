Namespace Bending

    Public Structure Vec3
        Public X As Double
        Public Y As Double
        Public Z As Double
        Public Sub New(x As Double, y As Double, z As Double)
            Me.X = x : Me.Y = y : Me.Z = z
        End Sub
    End Structure

    ' Painutatud detaili ristlõige: kaks paralleelset punktirida (pind A ja pind B, vahe = paksus). Lõik i on punktide i ja i+1 vahel;
    ' SegmentBend(i) = painde number (kaare lõigud) või −1 (sirge äär); SegmentFlange(i) = ääre number või −1.
    Public Class BendProfile
        Public ReadOnly FaceA As New List(Of (X As Double, Y As Double))
        Public ReadOnly FaceB As New List(Of (X As Double, Y As Double))
        Public ReadOnly SegmentBend As New List(Of Integer)
        Public ReadOnly SegmentFlange As New List(Of Integer)
    End Class

    Public Class MeshQuad
        Public Corners As Vec3()
        Public Normal As Vec3
        ' Painde number, kuhu nelinurk kuulub, või −1.
        Public BendIndex As Integer = -1
        Public FlangeIndex As Integer = -1
        ' Millised küljed joonistatakse servajoonena (bitt i = nurgast i järgmisse); 15 = kõik. STEP-i pinna ribadel ainult pinna tegelik serv.
        Public EdgeMask As Integer = 15
        ' 1.13.66: tipunormaalid kumeral pinnal (STEP-i silinder, koonus) sujuvaks varjutuseks; Nothing = tasane tahk (Normal).
        Public CornerNormals As Vec3()
        ' 1.41.0: lehe pool, mida nelinurk näitab: 1 = pealmine (painded "üles" on selle poole), -1 = alumine, 0 = lõigatud serv või teadmata.
        Public Side As SByte
    End Class

    ' Ekraanile projitseeritud nelinurk (ortograafiline): X paremale, Y üles, Depth = kaugus vaatajast (väiksem = kaugemal), Shade 0…1.
    Public Class ViewQuad
        Public X As Double()
        Public Y As Double()
        Public Depth As Double
        Public Shade As Double
        Public BendIndex As Integer
        Public FlangeIndex As Integer
        Public EdgeMask As Integer = 15
    End Class

    ' Painde kontrolli 3D-vaate geomeetria (1.8.0): ristlõige pinnalaotuse tulemusest, võrk (ekstrusioon detaili laiuse võrra) ja projektsioon.
    ' Kuvatakse valitud tööriistade ja iga nurga järgi arvutatud nimigeomeetriat.
    Public Module BendGeometry
        Public Const ArcStepDegrees As Double = 15

        ' Ristlõige: ääre sirge osa = välismõõt − (ri + t)·tan(β/2) kummagi painde juures; üles = pööre vasakule (pinna A poole normaali suunas).
        ' angleOverride: painde nurgad simulatsiooni jaoks (0 = veel painutamata); Nothing = lõppnurgad.
        Public Function BuildProfile(result As FlatResult, Optional angleOverride As IList(Of Double) = Nothing) As BendProfile
            Dim profile As New BendProfile
            Dim t = result.Thickness
            Dim n = result.BendCount
            Dim px = 0.0, py = 0.0, heading = 0.0
            Dim add = Sub(x As Double, y As Double, h As Double)
                          profile.FaceA.Add((x, y))
                          profile.FaceB.Add((x - Math.Sin(h) * t, y + Math.Cos(h) * t))
                      End Sub
            add(px, py, heading)
            For i = 0 To n
                Dim setbacks = If(i > 0, result.SetbackAt(i - 1), 0) + If(i < n, result.SetbackAt(i), 0)
                ' Sirge osa pikkus sõltub lõppnurkadest (materjali hulk ei muutu, kui paine on alles tegemata).
                Dim straight = Math.Max(result.OuterSegments(i) - setbacks, 0.01)
                px += Math.Cos(heading) * straight : py += Math.Sin(heading) * straight
                add(px, py, heading)
                profile.SegmentBend.Add(-1) : profile.SegmentFlange.Add(i)
                If i = n Then Exit For
                Dim ri = Math.Max(result.RadiusAt(i), 0.05)
                Dim beta = If(angleOverride Is Nothing, result.Angles(i), angleOverride(i)) * Math.PI / 180
                Dim neutral = result.Angles(i) * Math.PI / 180 * (ri + result.KFactor * t)
                If beta < 0.0001 Then
                    ' Painutamata: painde tsoon on sirge (neutraalkihi pikkus).
                    px += Math.Cos(heading) * neutral : py += Math.Sin(heading) * neutral
                    add(px, py, heading)
                    profile.SegmentBend.Add(i) : profile.SegmentFlange.Add(-1)
                    Continue For
                End If
                Dim up = result.Ups(i)
                Dim nx = -Math.Sin(heading), ny = Math.Cos(heading)
                Dim cx = If(up, px + (ri + t) * nx, px - ri * nx), cy = If(up, py + (ri + t) * ny, py - ri * ny)
                Dim steps = Math.Max(1, CInt(Math.Ceiling(beta * 180 / Math.PI / ArcStepDegrees)))
                For j = 1 To steps
                    Dim h = heading + If(up, 1, -1) * beta * j / steps
                    Dim hx = -Math.Sin(h), hy = Math.Cos(h)
                    If up Then
                        profile.FaceA.Add((cx - (ri + t) * hx, cy - (ri + t) * hy))
                        profile.FaceB.Add((cx - ri * hx, cy - ri * hy))
                    Else
                        profile.FaceA.Add((cx + ri * hx, cy + ri * hy))
                        profile.FaceB.Add((cx + (ri + t) * hx, cy + (ri + t) * hy))
                    End If
                    profile.SegmentBend.Add(i) : profile.SegmentFlange.Add(-1)
                Next
                heading += If(up, 1, -1) * beta
                px = profile.FaceA(profile.FaceA.Count - 1).X : py = profile.FaceA(profile.FaceA.Count - 1).Y
            Next
            Return profile
        End Function

        ''' <summary>Sama ristlõige pööratuna nii, et äär flangeIndex on rõhtne (algab nullpunktist, suund +X): sammhaaval painutatud
        ''' detail lebab pildil sellel äärel ega pöördu esimese painde järgi (1.18.0, painete järjekorra akna pilt).
        ''' Tundmatu äär: ristlõige tagastatakse muutmata.</summary>
        Public Function LevelProfileOn(profile As BendProfile, flangeIndex As Integer) As BendProfile
            Dim at = profile.SegmentFlange.IndexOf(flangeIndex)
            If at < 0 Then Return profile
            Dim origin = profile.FaceA(at), ending = profile.FaceA(at + 1)
            Dim angle = Math.Atan2(ending.Y - origin.Y, ending.X - origin.X)
            Dim cosine = Math.Cos(angle), sine = Math.Sin(angle)
            Dim turned As New BendProfile
            For Each face In {(Source:=profile.FaceA, Target:=turned.FaceA), (Source:=profile.FaceB, Target:=turned.FaceB)}
                For Each point In face.Source
                    Dim dx = point.X - origin.X, dy = point.Y - origin.Y
                    face.Target.Add((dx * cosine + dy * sine, -dx * sine + dy * cosine))
                Next
            Next
            turned.SegmentBend.AddRange(profile.SegmentBend)
            turned.SegmentFlange.AddRange(profile.SegmentFlange)
            Return turned
        End Function

        Private Function Quad(a As Vec3, b As Vec3, c As Vec3, d As Vec3, bend As Integer, flange As Integer, Optional side As Integer = 0) As MeshQuad
            Dim ux = b.X - a.X, uy = b.Y - a.Y, uz = b.Z - a.Z, vx = d.X - a.X, vy = d.Y - a.Y, vz = d.Z - a.Z
            Dim nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx
            Dim length = Math.Sqrt(nx * nx + ny * ny + nz * nz)
            If length < 0.000000000001 Then length = 1
            Return New MeshQuad With {.Corners = New Vec3() {a, b, c, d}, .Normal = New Vec3(nx / length, ny / length, nz / length), .BendIndex = bend, .FlangeIndex = flange, .Side = CSByte(side)}
        End Function

        ' Võrk: iga ristlõike lõigu kohta pind A, pind B ja kaks otsakatet (z = 0 ja z = laius) + kaks servapinda profiili otstes.
        ' Normaalid on suunatud väljapoole. Nelinurki = 4·lõike + 2.
        Public Function BuildMesh(profile As BendProfile, partWidth As Double) As List(Of MeshQuad)
            Dim quads As New List(Of MeshQuad)
            Dim w = Math.Max(partWidth, 0.01)
            Dim p3 = Function(p As (X As Double, Y As Double), z As Double) New Vec3(p.X, p.Y, z)
            For i = 0 To profile.FaceA.Count - 2
                Dim a0 = profile.FaceA(i), a1 = profile.FaceA(i + 1), b0 = profile.FaceB(i), b1 = profile.FaceB(i + 1)
                Dim bend = profile.SegmentBend(i), flange = profile.SegmentFlange(i)
                quads.Add(Quad(p3(a0, 0), p3(a1, 0), p3(a1, w), p3(a0, w), bend, flange, -1))   ' pind A (normaal −n)
                quads.Add(Quad(p3(b0, 0), p3(b0, w), p3(b1, w), p3(b1, 0), bend, flange, 1))   ' pind B (normaal +n)
                quads.Add(Quad(p3(a0, 0), p3(b0, 0), p3(b1, 0), p3(a1, 0), bend, flange))   ' ots z = 0 (normaal −z)
                quads.Add(Quad(p3(a0, w), p3(a1, w), p3(b1, w), p3(b0, w), bend, flange))   ' ots z = w (normaal +z)
            Next
            Dim last = profile.FaceA.Count - 1
            quads.Add(Quad(p3(profile.FaceA(0), 0), p3(profile.FaceA(0), w), p3(profile.FaceB(0), w), p3(profile.FaceB(0), 0), -1, 0))
            quads.Add(Quad(p3(profile.FaceA(last), 0), p3(profile.FaceB(last), 0), p3(profile.FaceB(last), w), p3(profile.FaceA(last), w), -1, profile.SegmentFlange(last - 1)))
            Return quads
        End Function

        ' Nelja küljega karp: mõlemad ristlõiked joondatakse ühise põhja järgi.
        Public Function BuildTrayMesh(primary As FlatResult, cross As FlatResult) As List(Of MeshQuad)
            If primary.BendCount <> 2 OrElse cross.BendCount <> 2 Then Throw New ArgumentException("Karbil peab kummaski suunas olema kaks painet.")
            Dim first = BuildProfile(primary), second = BuildProfile(cross)
            Dim firstCentre = first.SegmentFlange.IndexOf(1), secondCentre = second.SegmentFlange.IndexOf(1)
            Dim firstSpan = CentralSpan(first, firstCentre), secondSpan = CentralSpan(second, secondCentre)
            Dim mesh As New List(Of MeshQuad)
            For axis = 0 To 1
                Dim firstAxis = axis = 0
                Dim section = If(firstAxis, first, second)
                Dim centre = If(firstAxis, firstCentre, secondCentre)
                Dim origin = section.FaceA(centre)
                Dim atEnd = section.FaceA(centre + 1)
                Dim angle = Math.Atan2(atEnd.Y - origin.Y, atEnd.X - origin.X)
                Dim cosine = Math.Cos(angle), sine = Math.Sin(angle)
                For Each face In BuildMesh(section, If(firstAxis, secondSpan, firstSpan))
                    If Not firstAxis AndAlso face.FlangeIndex = 1 Then Continue For
                    Dim points = face.Corners.Select(Function(point)
                                                         Dim x = (point.X - origin.X) * cosine + (point.Y - origin.Y) * sine
                                                         Dim y = -(point.X - origin.X) * sine + (point.Y - origin.Y) * cosine
                                                         Return If(firstAxis, New Vec3(x, y, point.Z), New Vec3(point.Z, y, secondSpan - x))
                                                     End Function).ToArray()
                    mesh.Add(Quad(points(0), points(1), points(2), points(3), -1, If(face.BendIndex < 0, -1, face.BendIndex + 2 * axis), face.Side))
                Next
            Next
            Return mesh
        End Function

        Private Function CentralSpan(section As BendProfile, centre As Integer) As Double
            Dim a = section.FaceA(centre), b = section.FaceA(centre + 1)
            Return Math.Sqrt((b.X - a.X) ^ 2 + (b.Y - a.Y) ^ 2)
        End Function

        ' Võrgu keskpunkt ja ümbritseva kera raadius (vaate mahutamiseks, et pööramisel suurus ei hüppaks).
        Public Function Bounds(quads As IList(Of MeshQuad), ByRef centre As Vec3) As Double
            Dim minX = Double.MaxValue, minY = Double.MaxValue, minZ = Double.MaxValue, maxX = Double.MinValue, maxY = Double.MinValue, maxZ = Double.MinValue
            For Each q In quads
                For Each c In q.Corners
                    minX = Math.Min(minX, c.X) : maxX = Math.Max(maxX, c.X)
                    minY = Math.Min(minY, c.Y) : maxY = Math.Max(maxY, c.Y)
                    minZ = Math.Min(minZ, c.Z) : maxZ = Math.Max(maxZ, c.Z)
                Next
            Next
            centre = New Vec3((minX + maxX) / 2, (minY + maxY) / 2, (minZ + maxZ) / 2)
            Return Math.Sqrt((maxX - minX) ^ 2 + (maxY - minY) ^ 2 + (maxZ - minZ) ^ 2) / 2
        End Function

        ' Ortograafiline projektsioon: p' = Rx(pitch)·Ry(yaw)·(p − keskpunkt); vaataja on +z' suunas. Tagaküljed jäetakse välja,
        ' tulemus on järjestatud kaugemast lähemani (maalri algoritm), varjutus 0,35 + 0,65·max(0, n'·valgus).
        ' Vaates klõpsatud punkti (vaate ühikutes, +Y üles) alla jääv tabelirida: kõige eesmine nelinurk, mis punkti sisaldab.
        ' Rida i = äär i ja sellele järgnev paine i; -1, kui punkt ei taba detaili. viewQuads peab olema Project-i järjekorras (tagant ette).
        Public Function PickRow(viewQuads As IList(Of ViewQuad), x As Double, y As Double) As Integer
            Dim isBend As Boolean
            Return PickElement(viewQuads, x, y, isBend)
        End Function

        ' Sama, aga ütleb ka, kas tabati painet (isBend = True → painde number) või äärt (isBend = False → ääre number).
        Public Function PickElement(viewQuads As IList(Of ViewQuad), x As Double, y As Double, ByRef isBend As Boolean) As Integer
            isBend = False
            If viewQuads Is Nothing Then Return -1
            For index = viewQuads.Count - 1 To 0 Step -1
                Dim quad = viewQuads(index)
                Dim positive = 0, negative = 0
                For i = 0 To 3
                    Dim j = (i + 1) Mod 4
                    Dim cross = (quad.X(j) - quad.X(i)) * (y - quad.Y(i)) - (quad.Y(j) - quad.Y(i)) * (x - quad.X(i))
                    If cross > 0.000000001 Then positive += 1
                    If cross < -0.000000001 Then negative += 1
                Next
                If positive = 0 OrElse negative = 0 Then
                    isBend = quad.BendIndex >= 0
                    Return If(isBend, quad.BendIndex, quad.FlangeIndex)
                End If
            Next
            Return -1
        End Function

        Public Function Project(quads As IList(Of MeshQuad), yawDegrees As Double, pitchDegrees As Double) As List(Of ViewQuad)
            Dim centre As Vec3
            Bounds(quads, centre)
            Return ProjectAround(quads, centre, yawDegrees, pitchDegrees)
        End Function

        ' Sama kindla keskpunktiga (lõike korral jääb vaade paigale, kuigi näidatakse ainult osa detailist).
        Public Function ProjectAround(quads As IList(Of MeshQuad), centre As Vec3, yawDegrees As Double, pitchDegrees As Double) As List(Of ViewQuad)
            Dim yaw = yawDegrees * Math.PI / 180, pitch = pitchDegrees * Math.PI / 180
            Dim cy = Math.Cos(yaw), sy = Math.Sin(yaw), cp = Math.Cos(pitch), sp = Math.Sin(pitch)
            Dim rotate = Function(x As Double, y As Double, z As Double) As Vec3
                             Dim x1 = cy * x + sy * z, z1 = -sy * x + cy * z
                             Return New Vec3(x1, cp * y - sp * z1, sp * y + cp * z1)
                         End Function
            Dim lightLength = Math.Sqrt(0.3 * 0.3 + 0.5 * 0.5 + 0.81 * 0.81)
            Dim result As New List(Of ViewQuad)
            For Each q In quads
                Dim normal = rotate(q.Normal.X, q.Normal.Y, q.Normal.Z)
                If normal.Z <= 0.000001 Then Continue For
                Dim view As New ViewQuad With {.X = New Double(3) {}, .Y = New Double(3) {}, .BendIndex = q.BendIndex, .FlangeIndex = q.FlangeIndex, .EdgeMask = q.EdgeMask}
                Dim depth = 0.0
                For i = 0 To 3
                    Dim p = rotate(q.Corners(i).X - centre.X, q.Corners(i).Y - centre.Y, q.Corners(i).Z - centre.Z)
                    view.X(i) = p.X : view.Y(i) = p.Y : depth += p.Z / 4
                Next
                view.Depth = depth
                view.Shade = 0.35 + 0.65 * Math.Max(0, (normal.X * 0.3 + normal.Y * 0.5 + normal.Z * 0.81) / lightLength)
                result.Add(view)
            Next
            Return result.OrderBy(Function(v) v.Depth).ToList()
        End Function
    End Module
End Namespace
