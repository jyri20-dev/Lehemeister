Imports System.Runtime.CompilerServices

Namespace Bending

    ''' <summary>Joonistatud 3D-stseen pikslitena (0xAARRGGBB, rida-realt ülevalt) ja kokkupuutepunkt ekraanil.</summary>
    Public Class SceneImage
        Public Property Width As Integer
        Public Property Height As Integer
        Public Property Pixels As Integer()
        ' 1.41.0: operaatori silti ei joonistata, kui põrand ja sein on peidetud.
        Public Property ShowOperator As Boolean = True
        ' Kokkupuutepunkt pildi koordinaatides; Nothing = kokkupõrget ei ole.
        Public Property ContactX As Double?
        Public Property ContactY As Double?
        ' Pingi esikülje (operaator, −X) ja tagakülje (tagapiire, +X) sildi koht pildi koordinaatides: põranda / seina alumine serv.
        Public Property OperatorX As Double
        Public Property OperatorY As Double
        Public Property ArrowX As Double
        Public Property ArrowY As Double
    End Class

    ' 3D-stseeni joonistus sügavuspuhvriga (14.12.2026): tahud ei paista enam üksteisest läbi (maalija algoritm pani templi
    ' detaili ette ja karbi seinad valesti). Tasapinnaline tahk kolmnurkadeks (kõrvalõikamine oma tasandil, vahemälus),
    ' läbipaistvad tala/laud/raam teises käigus, servad ainult murdekohtadel (kaarte tükid ei joonistu triipudena),
    ' silumine ülediskreetimisega. Ilma tekstita: pilt peab olema puhas (sildid ja selgitused on vaate all).
    Public Module PressSceneRaster
        Private ReadOnly triangleCache As New ConditionalWeakTable(Of SceneFace, Integer())
        Private ReadOnly edgeCache As New ConditionalWeakTable(Of PressSceneModel, List(Of (A As Vec3, B As Vec3)))

        Private Structure ScreenPoint
            Public X As Double
            Public Y As Double
            Public Z As Double
        End Structure

        Public Function KindColor(kind As SceneKind) As Integer
            Select Case kind
                Case SceneKind.Frame : Return Rgb(150, 163, 180)
                Case SceneKind.Table, SceneKind.Ram : Return Rgb(168, 180, 196)
                Case SceneKind.DieAdapter : Return Rgb(140, 156, 176)
                Case SceneKind.Die : Return Rgb(104, 122, 144)
                ' 1.41.0: oranž ja sinine on detaili pooled, tööriistad on hallid ja tagapiire lilla.
                Case SceneKind.Punch : Return Rgb(132, 146, 166)
                Case SceneKind.Part : Return Rgb(166, 180, 196)
                Case SceneKind.CrossWall : Return Rgb(72, 146, 200)
                Case SceneKind.BackGauge : Return Rgb(142, 118, 182)
                Case Else : Return Rgb(226, 40, 34)
            End Select
        End Function

        ' 1.13.98 (kasutaja 22.12.2026, joonise järgi): ees operaatori põrand, taga põrand, sein ja ülemine tala nagu C-raam.
        ' See on ainult suuna näitamiseks: pingi tegelikke mõõte sellel ei ole ja kokkupõrget sellega ei kontrollita.
        Public ReadOnly FrontGuideColor As Integer = Rgb(0, 94, 106)
        Public ReadOnly RearGuideColor As Integer = Rgb(157, 88, 14)

        Private Class SideGuide
            Public Boxes As New List(Of (X0 As Double, X1 As Double, Y0 As Double, Y1 As Double, Color As Integer, Alpha As Integer))
            Public Z0 As Double
            Public Z1 As Double
            ' Operaatori nool eesmise plaadi kohal: saba (sildi koht) ja ots pingi poole.
            Public ArrowTail As Vec3
            Public ArrowTip As Vec3

            Public Function Corners(box As (X0 As Double, X1 As Double, Y0 As Double, Y1 As Double, Color As Integer, Alpha As Integer)) As Vec3()
                Return {New Vec3(box.X0, box.Y0, Z0), New Vec3(box.X1, box.Y0, Z0), New Vec3(box.X1, box.Y1, Z0), New Vec3(box.X0, box.Y1, Z0),
                        New Vec3(box.X0, box.Y0, Z1), New Vec3(box.X1, box.Y0, Z1), New Vec3(box.X1, box.Y1, Z1), New Vec3(box.X0, box.Y1, Z1)}
            End Function
        End Class

        Private ReadOnly boxFaces As Integer()() = {New Integer() {0, 1, 2, 3}, New Integer() {4, 5, 6, 7}, New Integer() {0, 1, 5, 4},
                                                    New Integer() {3, 2, 6, 7}, New Integer() {0, 3, 7, 4}, New Integer() {1, 2, 6, 5}}
        Private ReadOnly boxEdges As Integer()() = {New Integer() {0, 1}, New Integer() {1, 2}, New Integer() {2, 3}, New Integer() {3, 0},
                                                    New Integer() {4, 5}, New Integer() {5, 6}, New Integer() {6, 7}, New Integer() {7, 4},
                                                    New Integer() {0, 4}, New Integer() {1, 5}, New Integer() {2, 6}, New Integer() {3, 7}}

        Private Function BuildGuide(points As Vec3(), centre As Vec3) As SideGuide
            Dim x0 = points.Min(Function(p) p.X), x1 = points.Max(Function(p) p.X)
            Dim y0 = points.Min(Function(p) p.Y), y1 = points.Max(Function(p) p.Y)
            Dim height = Math.Max(1, y1 - y0)
            Dim thick = Math.Max(1.5, 0.018 * height)
            Dim frontEnd = x0 - 0.7 * height, wall = x1 + 0.4 * height
            Dim guide As New SideGuide With {.Z0 = points.Min(Function(p) p.Z), .Z1 = points.Max(Function(p) p.Z)}
            guide.Boxes.Add((frontEnd, x0, y0 - thick, y0, FrontGuideColor, 130))
            guide.Boxes.Add((x1, wall, y0 - thick, y0, RearGuideColor, 130))
            guide.Boxes.Add((wall, wall + thick, y0 - thick, y1 + thick, RearGuideColor, 50))
            guide.Boxes.Add(((x0 + x1) / 2, wall, y1, y1 + thick, RearGuideColor, 50))
            Dim floorLength = x0 - frontEnd
            guide.ArrowTail = New Vec3(frontEnd + 0.2 * floorLength, y0 + 0.07 * height, centre.Z)
            guide.ArrowTip = New Vec3(x0 - 0.04 * floorLength, y0 + 0.07 * height, centre.Z)
            Return guide
        End Function

        Private Function Rgb(r As Integer, g As Integer, b As Integer) As Integer
            Return (255 << 24) Or (r << 16) Or (g << 8) Or b
        End Function

        Private Function Rotate(p As Vec3, centre As Vec3, yaw As Double, pitch As Double) As ScreenPoint
            Dim cy = Math.Cos(yaw * Math.PI / 180), sy = Math.Sin(yaw * Math.PI / 180)
            Dim cp = Math.Cos(pitch * Math.PI / 180), sp = Math.Sin(pitch * Math.PI / 180)
            Dim x = p.X - centre.X, y = p.Y - centre.Y, z = p.Z - centre.Z
            Dim depth = -x * sy + z * cy
            Return New ScreenPoint With {.X = x * cy + z * sy, .Y = y * cp - depth * sp, .Z = y * sp + depth * cp}
        End Function

        ''' <summary>Stseen pildiks. fitYaw/fitPitch: algvaate nurgad mõõtkava jaoks (pööramine ei muuda suurust hüplikult).
        ''' supersample 1…3: silumine (lohistamise ajal 1, muidu 2).</summary>
        Public Function Render(model As PressSceneModel, width As Integer, height As Integer, yaw As Double, pitch As Double, zoom As Double,
                               panX As Double, panY As Double, overview As Boolean, fitYaw As Double, fitPitch As Double,
                               Optional supersample As Integer = 2, Optional margin As Integer = 24, Optional fitModel As PressSceneModel = Nothing,
                               Optional options As SceneOptions = Nothing) As SceneImage
            If model Is Nothing OrElse model.Faces.Count = 0 OrElse width < 8 OrElse height < 8 Then Return Nothing
            Dim ss = Math.Clamp(supersample, 1, 3)
            ' fitModel (nt PressScene3D.SceneEnvelope kõigist sammudest): mõõtkava ja pööramise kese selle järgi, et pilt esitamisel paigal püsiks.
            Dim fit = If(fitModel IsNot Nothing AndAlso fitModel.Faces.Count > 0, fitModel, model)
            Dim centre As Vec3
            fit.Bounds(centre)
            Dim minX = Double.MaxValue, maxX = Double.MinValue, minY = Double.MaxValue, maxY = Double.MinValue
            For Each face In fit.Faces
                For Each p In face.Points
                    Dim v = Rotate(p, centre, fitYaw, fitPitch)
                    minX = Math.Min(minX, v.X) : maxX = Math.Max(maxX, v.X) : minY = Math.Min(minY, v.Y) : maxY = Math.Max(maxY, v.Y)
                Next
            Next
            Dim solidPoints = fit.Faces.SelectMany(Function(face) face.Points).ToArray()
            Dim guide = BuildGuide(solidPoints, centre)
            Dim showGuide = options Is Nothing OrElse options.Guides
            If Not showGuide Then guide.Boxes.Clear()
            ' Põrand ja sein peavad pildile mahtuma.
            For Each p In guide.Boxes.SelectMany(Function(box) guide.Corners(box))
                Dim v = Rotate(p, centre, fitYaw, fitPitch)
                minX = Math.Min(minX, v.X) : maxX = Math.Max(maxX, v.X) : minY = Math.Min(minY, v.Y) : maxY = Math.Max(maxY, v.Y)
            Next
            Dim fitW = Math.Max(8, width - 2 * margin), fitH = Math.Max(8, height - 2 * margin)
            Dim scale = Math.Min(fitW / Math.Max(1, maxX - minX), fitH / Math.Max(1, maxY - minY)) * zoom
            Dim offsetX = (minX + maxX) / 2, offsetY = (minY + maxY) / 2
            Dim w = width * ss, h = height * ss
            Dim project = Function(p As Vec3) As ScreenPoint
                              Dim v = Rotate(p, centre, yaw, pitch)
                              Return New ScreenPoint With {.X = (width / 2 + (v.X - offsetX) * scale + panX) * ss,
                                                           .Y = (height / 2 - (v.Y - offsetY) * scale + panY) * ss, .Z = v.Z}
                          End Function

            Dim pixels(w * h - 1) As Integer
            Dim depth(w * h - 1) As Single
            ' Taust: hele ülevalt alla tumenev gradient.
            For y = 0 To h - 1
                Dim t = y / Math.Max(1, h - 1)
                Dim back = Rgb(CInt(249 - 22 * t), CInt(251 - 19 * t), CInt(253 - 13 * t))
                Dim row = y * w
                For x = 0 To w - 1
                    pixels(row + x) = back
                    depth(row + x) = Single.NegativeInfinity
                Next
            Next

            ' Valgus vaataja poolt, veidi ülevalt ja paremalt.
            Dim lightLength = Math.Sqrt(0.35 * 0.35 + 0.55 * 0.55 + 1)
            Dim lx = 0.35 / lightLength, ly = 0.55 / lightLength, lz = 1 / lightLength
            Dim translucent As New List(Of (Depth As Double, A As ScreenPoint, B As ScreenPoint, C As ScreenPoint, Color As Integer, Alpha As Integer))
            For Each face In model.Faces
                Dim tris = Triangles(face)
                If tris.Length = 0 Then Continue For
                Dim screen = face.Points.Select(project).ToArray()
                Dim view = face.Points.Select(Function(p) Rotate(p, centre, yaw, pitch)).ToArray()
                Dim n = Normal(view)
                Dim light = If(n.Item4 < 0.000000001, 0.8, Math.Abs(n.Item1 * lx + n.Item2 * ly + n.Item3 * lz))
                Dim tint = If(face.Hazard, Rgb(226, 64, 48), If(face.Side > 0, MeshRaster.TopColor, If(face.Side < 0, MeshRaster.BottomColor, KindColor(face.Kind))))
                Dim strength = If(face.Side = 0, 0.5 + 0.5 * light, 0.66 + 0.36 * light)
                Dim shaded = Shade(tint, strength)
                Dim see = face.Kind = SceneKind.Ram OrElse face.Kind = SceneKind.Table OrElse face.Kind = SceneKind.Frame
                Dim alpha = If(see AndAlso Not (options IsNot Nothing AndAlso options.SolidPress), If(overview, 225, If(face.Hazard, 175, 120)), 255)
                If options IsNot Nothing AndAlso options.ClearTools AndAlso Not face.Hazard AndAlso
                    (face.Kind = SceneKind.Punch OrElse face.Kind = SceneKind.Die OrElse face.Kind = SceneKind.DieAdapter) Then alpha = 105
                For i = 0 To tris.Length - 1 Step 3
                    Dim a = screen(tris(i)), b = screen(tris(i + 1)), c = screen(tris(i + 2))
                    If alpha = 255 Then
                        FillTriangle(a, b, c, shaded, 255, True, pixels, depth, w, h)
                    Else
                        translucent.Add(((a.Z + b.Z + c.Z) / 3, a, b, c, shaded, alpha))
                    End If
                Next
            Next
            For Each box In guide.Boxes
                Dim corners = guide.Corners(box).Select(project).ToArray()
                For Each side In boxFaces
                    Dim a = corners(side(0)), b = corners(side(1)), c = corners(side(2)), d = corners(side(3))
                    translucent.Add(((a.Z + b.Z + c.Z) / 3, a, b, c, box.Color, box.Alpha))
                    translucent.Add(((a.Z + c.Z + d.Z) / 3, a, c, d, box.Color, box.Alpha))
                Next
            Next
            For Each item In translucent.OrderBy(Function(t) t.Depth)
                FillTriangle(item.A, item.B, item.C, item.Color, item.Alpha, False, pixels, depth, w, h)
            Next
            ' Murdeservad (sügavuskontrolliga): kuju on loetav ka sama värvi tahkude vahel.
            Dim bias = CSng(0.6 + 1.2 / Math.Max(scale, 0.01))
            For Each edge In FeatureEdges(model)
                DrawEdge(project(edge.A), project(edge.B), bias, pixels, depth, w, h, ss)
            Next

            For Each box In guide.Boxes
                Dim corners = guide.Corners(box).Select(project).ToArray()
                For Each edge In boxEdges
                    DrawEdge(corners(edge(0)), corners(edge(1)), bias, pixels, depth, w, h, ss, box.Color)
                Next
            Next

            Dim image As New SceneImage With {.Width = width, .Height = height, .Pixels = Downsample(pixels, w, h, ss)}
            ' Operaatori nool ja silt pööravad vaatega kaasa (X: − operaatori pool, + tagapiirde pool).
            Dim tail = project(guide.ArrowTail), tip = project(guide.ArrowTip)
            image.ShowOperator = showGuide
            image.OperatorX = tail.X / ss : image.OperatorY = tail.Y / ss
            image.ArrowX = tip.X / ss : image.ArrowY = tip.Y / ss
            If model.Contact.HasValue Then
                Dim hit = project(model.Contact.Value)
                image.ContactX = hit.X / ss
                image.ContactY = hit.Y / ss
            End If
            Return image
        End Function

        Private Function Shade(color As Integer, strength As Double) As Integer
            Dim r = Math.Min(255, CInt(((color >> 16) And 255) * strength))
            Dim g = Math.Min(255, CInt(((color >> 8) And 255) * strength))
            Dim b = Math.Min(255, CInt((color And 255) * strength))
            Return Rgb(r, g, b)
        End Function

        ' Newelli normaal: (nx, ny, nz, pikkus) ühikvektorina.
        Private Function Normal(points As ScreenPoint()) As (Double, Double, Double, Double)
            Dim nx = 0.0, ny = 0.0, nz = 0.0
            For i = 0 To points.Length - 1
                Dim a = points(i), b = points((i + 1) Mod points.Length)
                nx += (a.Y - b.Y) * (a.Z + b.Z)
                ny += (a.Z - b.Z) * (a.X + b.X)
                nz += (a.X - b.X) * (a.Y + b.Y)
            Next
            Dim length = Math.Sqrt(nx * nx + ny * ny + nz * nz)
            If length < 0.000000001 Then Return (0, 0, 0, 0)
            Return (nx / length, ny / length, nz / length, length)
        End Function

        Private Function Normal3(points As Vec3()) As Vec3
            Dim nx = 0.0, ny = 0.0, nz = 0.0
            For i = 0 To points.Length - 1
                Dim a = points(i), b = points((i + 1) Mod points.Length)
                nx += (a.Y - b.Y) * (a.Z + b.Z)
                ny += (a.Z - b.Z) * (a.X + b.X)
                nz += (a.X - b.X) * (a.Y + b.Y)
            Next
            Dim length = Math.Sqrt(nx * nx + ny * ny + nz * nz)
            If length < 0.000000001 Then Return New Vec3(0, 0, 0)
            Return New Vec3(nx / length, ny / length, nz / length)
        End Function

        ''' <summary>Tahu kolmnurgad (tipuindeksid kolmikutena). Tasapinnaline hulknurk jaotatakse oma tasandil; sama jaotus kehtib
        ''' igas vaates (rööpprojektsioon säilitab kolmnurkade paiknemise).</summary>
        Friend Function Triangles(face As SceneFace) As Integer()
            Return triangleCache.GetValue(face, Function(f) Triangulate(f.Points))
        End Function

        Public Function Triangulate(points As Vec3()) As Integer()
            If points Is Nothing OrElse points.Length < 3 Then Return Array.Empty(Of Integer)()
            Dim n = Normal3(points)
            Dim ax = Math.Abs(n.X), ay = Math.Abs(n.Y), az = Math.Abs(n.Z)
            If ax + ay + az < 0.5 Then Return Array.Empty(Of Integer)()
            ' Tasandi 2D-kujutis: jäetakse ära normaali suurim telg.
            Dim flat = points.Select(Function(p) If(az >= ax AndAlso az >= ay, (p.X, p.Y), If(ay >= ax, (p.X, p.Z), (p.Y, p.Z)))).ToArray()
            Dim order As New List(Of Integer)
            For i = 0 To flat.Length - 1
                Dim prev = If(order.Count > 0, order(order.Count - 1), -1)
                If prev >= 0 AndAlso Math.Abs(flat(prev).Item1 - flat(i).Item1) < 0.000001 AndAlso Math.Abs(flat(prev).Item2 - flat(i).Item2) < 0.000001 Then Continue For
                order.Add(i)
            Next
            If order.Count > 1 AndAlso Math.Abs(flat(order(0)).Item1 - flat(order.Last()).Item1) < 0.000001 AndAlso
               Math.Abs(flat(order(0)).Item2 - flat(order.Last()).Item2) < 0.000001 Then order.RemoveAt(order.Count - 1)
            If order.Count < 3 Then Return Array.Empty(Of Integer)()
            Dim area = 0.0
            For i = 0 To order.Count - 1
                Dim a = flat(order(i)), b = flat(order((i + 1) Mod order.Count))
                area += a.Item1 * b.Item2 - b.Item1 * a.Item2
            Next
            If Math.Abs(area) < 0.000001 Then Return Array.Empty(Of Integer)()
            If area < 0 Then order.Reverse()
            Dim result As New List(Of Integer)
            Dim cross = Function(a As (Double, Double), b As (Double, Double), c As (Double, Double)) (b.Item1 - a.Item1) * (c.Item2 - a.Item2) - (b.Item2 - a.Item2) * (c.Item1 - a.Item1)
            Dim guard = 0
            While order.Count > 3 AndAlso guard < 100000
                guard += 1
                Dim clipped = False
                For i = 0 To order.Count - 1
                    Dim ip = order((i + order.Count - 1) Mod order.Count), ic = order(i), inx = order((i + 1) Mod order.Count)
                    Dim pa = flat(ip), pb = flat(ic), pc = flat(inx)
                    If cross(pa, pb, pc) <= 0.0000000001 Then Continue For
                    Dim inside = False
                    For Each other In order
                        If other = ip OrElse other = ic OrElse other = inx Then Continue For
                        Dim q = flat(other)
                        If cross(pa, pb, q) >= 0 AndAlso cross(pb, pc, q) >= 0 AndAlso cross(pc, pa, q) >= 0 Then
                            inside = True
                            Exit For
                        End If
                    Next
                    If inside Then Continue For
                    result.AddRange({ip, ic, inx})
                    order.RemoveAt(i)
                    clipped = True
                    Exit For
                Next
                If Not clipped Then
                    ' Vigane (iselõikuv) kontuur: ülejäänu lehvikuna.
                    For i = 1 To order.Count - 2
                        result.AddRange({order(0), order(i), order(i + 1)})
                    Next
                    order.Clear()
                End If
            End While
            If order.Count = 3 Then result.AddRange({order(0), order(1), order(2)})
            Return result.ToArray()
        End Function

        ' Servad, kus kaks tahku kohtuvad nurga all (üle 25°) või serval on üks tahk. Kaarte tükkide vahelised servad jäävad välja.
        Friend Function FeatureEdges(model As PressSceneModel) As List(Of (A As Vec3, B As Vec3))
            Return edgeCache.GetValue(model, Function(m)
                                                 Dim map As New Dictionary(Of String, (A As Vec3, B As Vec3, Normals As List(Of Vec3)))
                                                 For Each face In m.Faces
                                                     If face.Points.Length < 3 Then Continue For
                                                     Dim n = Normal3(face.Points)
                                                     For i = 0 To face.Points.Length - 1
                                                         Dim a = face.Points(i), b = face.Points((i + 1) Mod face.Points.Length)
                                                         If Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y) + Math.Abs(a.Z - b.Z) < 0.000001 Then Continue For
                                                         Dim ka = Key(a), kb = Key(b)
                                                         Dim k = If(String.CompareOrdinal(ka, kb) < 0, ka & "|" & kb, kb & "|" & ka)
                                                         Dim entry As (A As Vec3, B As Vec3, Normals As List(Of Vec3)) = Nothing
                                                         If Not map.TryGetValue(k, entry) Then
                                                             entry = (a, b, New List(Of Vec3))
                                                             map(k) = entry
                                                         End If
                                                         entry.Normals.Add(n)
                                                     Next
                                                 Next
                                                 Dim limit = Math.Cos(25 * Math.PI / 180)
                                                 Dim edges As New List(Of (A As Vec3, B As Vec3))
                                                 For Each entry In map.Values
                                                     Dim feature = entry.Normals.Count <> 2
                                                     If Not feature Then
                                                         Dim p = entry.Normals(0), q = entry.Normals(1)
                                                         feature = Math.Abs(p.X * q.X + p.Y * q.Y + p.Z * q.Z) < limit
                                                     End If
                                                     If feature Then edges.Add((entry.A, entry.B))
                                                 Next
                                                 Return edges
                                             End Function)
        End Function

        Private Function Key(p As Vec3) As String
            Return Math.Round(p.X, 3).ToString("R", Globalization.CultureInfo.InvariantCulture) & "," &
                Math.Round(p.Y, 3).ToString("R", Globalization.CultureInfo.InvariantCulture) & "," &
                Math.Round(p.Z, 3).ToString("R", Globalization.CultureInfo.InvariantCulture)
        End Function

        ' Kolmnurk sügavuspuhvriga (suurem Z = vaatajale lähemal). Läbipaistval: segab, sügavust ei kirjuta.
        Private Sub FillTriangle(a As ScreenPoint, b As ScreenPoint, c As ScreenPoint, color As Integer, alpha As Integer, writeDepth As Boolean,
                                 pixels As Integer(), depth As Single(), w As Integer, h As Integer)
            Dim area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X)
            If Math.Abs(area) < 0.0000001 Then Return
            Dim x0 = Math.Max(0, CInt(Math.Floor(Math.Min(a.X, Math.Min(b.X, c.X)))))
            Dim x1 = Math.Min(w - 1, CInt(Math.Ceiling(Math.Max(a.X, Math.Max(b.X, c.X)))))
            Dim y0 = Math.Max(0, CInt(Math.Floor(Math.Min(a.Y, Math.Min(b.Y, c.Y)))))
            Dim y1 = Math.Min(h - 1, CInt(Math.Ceiling(Math.Max(a.Y, Math.Max(b.Y, c.Y)))))
            If x0 > x1 OrElse y0 > y1 Then Return
            ' Barütsentrilised kaalud lineaarsete funktsioonidena: w = Ax·px + Ay·py + C.
            Dim inv = 1 / area
            Dim a0x = (b.Y - c.Y) * inv, a0y = (c.X - b.X) * inv, a0c = (b.X * c.Y - c.X * b.Y) * inv
            Dim a1x = (c.Y - a.Y) * inv, a1y = (a.X - c.X) * inv, a1c = (c.X * a.Y - a.X * c.Y) * inv
            Dim cr = (color >> 16) And 255, cg = (color >> 8) And 255, cb = color And 255
            Const eps As Double = -0.000001
            For y = y0 To y1
                Dim py = y + 0.5
                Dim row = y * w
                For x = x0 To x1
                    Dim px = x + 0.5
                    Dim w0 = a0x * px + a0y * py + a0c
                    If w0 < eps Then Continue For
                    Dim w1 = a1x * px + a1y * py + a1c
                    If w1 < eps Then Continue For
                    Dim w2 = 1 - w0 - w1
                    If w2 < eps Then Continue For
                    Dim z = CSng(w0 * a.Z + w1 * b.Z + w2 * c.Z)
                    Dim index = row + x
                    If z <= depth(index) Then Continue For
                    If writeDepth Then
                        depth(index) = z
                        pixels(index) = color
                    Else
                        Dim old = pixels(index)
                        Dim r = (((old >> 16) And 255) * (255 - alpha) + cr * alpha) \ 255
                        Dim g = (((old >> 8) And 255) * (255 - alpha) + cg * alpha) \ 255
                        Dim bl = ((old And 255) * (255 - alpha) + cb * alpha) \ 255
                        pixels(index) = Rgb(r, g, bl)
                    End If
                Next
            Next
        End Sub

        Private Sub DrawEdge(a As ScreenPoint, b As ScreenPoint, bias As Single, pixels As Integer(), depth As Single(), w As Integer, h As Integer, ss As Integer,
                             Optional color As Integer = 0)
            Dim steps = CInt(Math.Ceiling(Math.Max(Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y))))
            If steps > 20000 Then Return
            Dim width = Math.Max(1, ss - 1)
            For i = 0 To Math.Max(steps, 1)
                Dim t = If(steps = 0, 0.0, i / steps)
                Dim x = CInt(Math.Floor(a.X + (b.X - a.X) * t)), y = CInt(Math.Floor(a.Y + (b.Y - a.Y) * t))
                Dim z = CSng(a.Z + (b.Z - a.Z) * t)
                For dy = 0 To width - 1
                    For dx = 0 To width - 1
                        Dim px = x + dx, py = y + dy
                        If px < 0 OrElse py < 0 OrElse px >= w OrElse py >= h Then Continue For
                        Dim index = py * w + px
                        If z + bias < depth(index) Then Continue For
                        Dim old = pixels(index)
                        Dim r = (((old >> 16) And 255) * 45 + 30 * 55) \ 100
                        Dim g = (((old >> 8) And 255) * 45 + 40 * 55) \ 100
                        Dim bl = ((old And 255) * 45 + 55 * 55) \ 100
                        pixels(index) = If(color = 0, Rgb(r, g, bl), color)
                    Next
                Next
            Next
        End Sub

        Private Function Downsample(pixels As Integer(), w As Integer, h As Integer, ss As Integer) As Integer()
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
                    result(y * width + x) = Rgb(r \ count, g \ count, b \ count)
                Next
            Next
            Return result
        End Function
    End Module
End Namespace
